using System.Collections.Generic;
using System.Diagnostics;
using ProceduralGalaxies.Core.Surface;
using UnityEngine;

namespace ProceduralGalaxies.Pool
{
    /// <summary>
    /// The terrain of a pool slot: height and vertex colour from the slot's <see cref="TerrainField"/> (docs/p3-plan.md
    /// decision 2, research 15 §3). One per slot, on a child GameObject of the slot's root PQS, added at injection; the
    /// template's own height and colour mods are switched off there.
    /// <para>Rules from research 15 §3: height depends only on <c>directionFromCenter</c> (GetSurfaceHeight calls the
    /// height callback alone, for physics and landed placement); nothing here may throw (a throwing mod makes PQS rebuild
    /// the sphere every frame); true height bounds; no static state; no allocation per vertex.</para>
    /// <para><see cref="Field"/> is not serialized: Unity's prefab copy at spawn leaves it null, and the reskinner sets it
    /// on the live mod. With no field the sphere is smooth.</para>
    /// </summary>
    public sealed class PGTerrainMod : PQSMod
    {
        /// <summary>Unique in every template stack: after the body transform (0), before the order-100 group (research 15 §10).</summary>
        public const int ModOrder = 50;

        /// <summary>The surface; null = a smooth sphere at the body radius.</summary>
        [System.NonSerialized] public TerrainField Field;

        // The colour callback runs right after the height callback for the same vertex (PQS.BuildQuad); the sample is kept
        // between the two, checked by direction.
        private SurfaceSample last;
        private double lastX = double.NaN, lastY, lastZ;

        // Instrumentation for the P3 budget (µs per quad), read by dev tools.
        private readonly Stopwatch quadTimer = new Stopwatch();
        [System.NonSerialized] public long QuadsBuilt;
        [System.NonSerialized] public double QuadMicroseconds;

        public override void OnSetup()
        {
            base.OnSetup();
            // Custom normals: without them the terrain is lit as if flat. Colour channel: our vertex colour and height band.
            // No VertexMapCoords: that would add two Asin per vertex and is not needed (research 15 §3.2).
            requirements |= PQS.ModiferRequirements.MeshCustomNormals | PQS.ModiferRequirements.MeshColorChannel;
            // The lava glow mask (P5 step 9) rides in UV4.x for PGGlowMod's overlay; 0 on every other kind.
            requirements |= PQS.ModiferRequirements.MeshUV4;
        }

        public override void OnVertexBuildHeight(PQS.VertexBuildData data)
        {
            TerrainField f = Field;
            if (f == null) return;
            Vector3d d = data.directionFromCenter;
            last = f.Sample(d.x, d.y, d.z);
            lastX = d.x;
            lastY = d.y;
            lastZ = d.z;
            data.vertHeight += last.Height;
        }

        public override void OnVertexBuild(PQS.VertexBuildData data)
        {
            TerrainField f = Field;
            if (f == null) return;
            Vector3d d = data.directionFromCenter;
            SurfaceSample s = d.x == lastX && d.y == lastY && d.z == lastZ ? last : f.Sample(d.x, d.y, d.z);
            data.vertColor = new Color(s.R, s.G, s.B, s.A); // the first colour writer: it must assign, not blend
            data.u4 = s.Glow;
            data.v4 = 0;
        }

        public override double GetVertexMaxHeight() => Field != null ? Field.Spec.MaxHeightM : 0;

        public override double GetVertexMinHeight() => Field != null ? Field.Spec.MinHeightM : 0;

        public override void OnQuadPreBuild(PQ quad) => quadTimer.Restart();

        // The body's wrap period (GroundLook.PeriodM: its finest tile × 2^10), cached per field.
        private TerrainField periodFor;
        private double periodM = 4096;

        /// <summary>
        /// Period of the wrapped planet coordinate (research 24 §2.3), metres: every ground tiling of this body divides
        /// it, so neighbouring quads differ by whole periods, which no texture can see, and the values stay small.
        /// </summary>
        public double WrapPeriodM
        {
            get
            {
                if (Field != null && !ReferenceEquals(Field, periodFor))
                {
                    periodM = GroundLook.For(Field.Spec).PeriodM;
                    periodFor = Field;
                }
                return periodM;
            }
        }

        // Reused per quad (main thread only): the PQS's own UV4 (glow in x) and the four-component channel we write back.
        private static readonly List<Vector2> Uv4In = new List<Vector2>(289);
        private static readonly List<Vector4> Uv4Out = new List<Vector4>(289);

        public override void OnQuadBuilt(PQ quad)
        {
            WriteWrappedCoordinates(quad);
            QuadMicroseconds += quadTimer.Elapsed.TotalMilliseconds * 1000;
            QuadsBuilt++;
        }

        /// <summary>
        /// UV4 = (glow, wrapped planet x, y, z): the quad's planet position wrapped to <see cref="WrapPeriodM"/> in double,
        /// plus each quad-local vertex (quad axes are the planet's). A ground shader tiles textures on it without the
        /// float staircase of KSP's planet-relative UVs (6 cm at 600 km, 25 cm at 3 000 km). The PQS fills its channels
        /// before OnQuadBuilt, so this is the last write.
        /// </summary>
        private void WriteWrappedCoordinates(PQ quad)
        {
            Mesh m = quad != null ? quad.mesh : null;
            if (m == null || Field == null) return;
            Vector3[] v = m.vertices;
            Vector3d qp = quad.positionPlanet;
            double period = WrapPeriodM;
            double ox = WrappedCoords.Wrap(qp.x, period), oy = WrappedCoords.Wrap(qp.y, period), oz = WrappedCoords.Wrap(qp.z, period);
            m.GetUVs(3, Uv4In);
            Uv4Out.Clear();
            for (int i = 0; i < v.Length; i++)
            {
                float glow = i < Uv4In.Count ? Uv4In[i].x : 0f;
                Uv4Out.Add(new Vector4(glow, (float)(ox + v[i].x), (float)(oy + v[i].y), (float)(oz + v[i].z)));
            }
            m.SetUVs(3, Uv4Out);
        }
    }
}
