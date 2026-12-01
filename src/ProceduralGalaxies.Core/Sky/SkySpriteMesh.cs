// Sky geometry is display code, not seeded generation: docs/determinism.md does not apply, and nothing here is golden.
using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Orbits;

namespace ProceduralGalaxies.Core.Sky
{
    /// <summary>
    /// Sky sprites packed as billboard quads (docs/p5-plan.md decision 4, research 18 §3.5). Built by <see cref="Pack"/>
    /// on a worker. Immutable by contract: never write to the arrays.
    /// <para><b>Vertex layout.</b> Sprite <c>k</c> (the order of <see cref="SkySpriteSet.Sprites"/>: absorbing first) owns
    /// vertices <c>4k … 4k+3</c>. One tightly packed array per Unity vertex stream:</para>
    /// <list type="table">
    /// <item><term><see cref="Positions"/></term><description>3 floats per vertex: the sprite centre's unit direction in the
    /// sky cube's local axes, <c>SkyFrame.ToCube(R_sys · g)</c>, the same at all four corners. <c>Mesh.SetVertices</c>
    /// (Vector3).</description></item>
    /// <item><term><see cref="Uv0"/></term><description>4 floats per vertex: corner x and y (−1 or +1, in the order (−1, −1),
    /// (+1, −1), (+1, +1), (−1, +1)), the drawn angular radius θ in radians, and the value: the mean linear intensity for
    /// additive sprites, the opacity for absorbing ones. <c>Mesh.SetUVs(0, …)</c> (Vector4).</description></item>
    /// <item><term><see cref="Uv1"/></term><description>2 floats per vertex: the <see cref="DeepSky.DeepSkyKind"/> and the
    /// <see cref="SkySpriteBlend"/> as numbers, for per-kind looks (a grainy cluster, a filamentary remnant).
    /// <c>Mesh.SetUVs(1, …)</c> (Vector2).</description></item>
    /// <item><term><see cref="Colors"/></term><description>4 bytes per vertex: linear R, G, B (0–255) and 255.
    /// <c>Mesh.SetColors</c> (Color32).</description></item>
    /// <item><term><see cref="AbsorbingIndices"/>, <see cref="AdditiveIndices"/></term><description>6 ints per sprite,
    /// triangles (4k, 4k+1, 4k+2) and (4k, 4k+2, 4k+3), one array per submesh: submesh 0 absorbing (multiplicative
    /// material), submesh 1 additive.</description></item>
    /// </list>
    /// <para>40 bytes per vertex; there are hundreds of sprites, not thousands.</para>
    /// <para><b>Shader.</b> The quad lies on the plane tangent to the unit sphere at the centre <c>c</c>:
    /// <c>p = c + tan θ · (corner.x · e1 + corner.y · e2)</c> with <c>up = |c.y| &lt; 0.999 ? (0, 1, 0) : (1, 0, 0)</c>,
    /// <c>e1 = normalize(cross(up, c))</c>, <c>e2 = cross(c, e1)</c> (<see cref="ExpandCorner"/> is the reference). Seen from
    /// the centre, the edge midpoints are exactly θ from <c>c</c>. Pass the corner to the fragment shader and use
    /// <see cref="SkySpriteProfile"/>: <c>r = atan(|corner| · tan θ) / θ</c>; additive output
    /// <c>colour × value × 3 (1 − r²)²</c>; absorbing output <c>1 − value × (1 − r²)²</c> in every channel, blended
    /// <c>Blend Zero SrcColor</c>. ZWrite Off, ZTest Always, Cull Off, <c>ColorMask RGB</c>; values are linear. The expanded
    /// corners reach <see cref="BoundsRadius"/> sky radii: set the mesh bounds to at least that cube around the origin.</para>
    /// </summary>
    public sealed class SkySpriteMesh
    {
        public const int VerticesPerSprite = 4;
        public const int IndicesPerSprite = 6;
        public const int PositionComponents = 3;
        public const int Uv0Components = 4;
        public const int Uv1Components = 2;
        public const int ColorComponents = 4;

        /// <summary>Bytes per vertex across the four streams: 3 + 4 + 2 floats and 4 bytes.</summary>
        public const int BytesPerVertex = 4 * (PositionComponents + Uv0Components + Uv1Components) + ColorComponents;

        private SkySpriteMesh(SkySpriteSet set, SkyRotation rotation, float[] positions, float[] uv0, float[] uv1, byte[] colors,
            int[] absorbing, int[] additive, float boundsRadius)
        {
            Set = set;
            Rotation = rotation;
            Positions = positions;
            Uv0 = uv0;
            Uv1 = uv1;
            Colors = colors;
            AbsorbingIndices = absorbing;
            AdditiveIndices = additive;
            BoundsRadius = boundsRadius;
        }

        public SkySpriteSet Set { get; }
        public SkyRotation Rotation { get; }

        /// <summary>Sprite k of the mesh is <c>Sprites[k]</c>.</summary>
        public IReadOnlyList<SkySprite> Sprites => Set.Sprites;

        public int SpriteCount => Set.Sprites.Count;
        public int VertexCount => VerticesPerSprite * SpriteCount;

        public float[] Positions { get; }
        public float[] Uv0 { get; }
        public float[] Uv1 { get; }
        public byte[] Colors { get; }

        /// <summary>Submesh 0: the absorbing sprites (vertices 0 … 4 · AbsorberCount − 1).</summary>
        public int[] AbsorbingIndices { get; }

        /// <summary>Submesh 1: the additive sprites.</summary>
        public int[] AdditiveIndices { get; }

        /// <summary>Largest distance of an expanded corner from the origin, in sky radii: <c>√(1 + 2 tan² θ)</c>, at least 1.</summary>
        public float BoundsRadius { get; }

        public long VertexBytes => (long)VertexCount * BytesPerVertex;
        public long IndexBytes => (long)(AbsorbingIndices.Length + AdditiveIndices.Length) * sizeof(int);

        /// <summary>Packs the sprites with the galactic-to-system rotation <paramref name="rotation"/>.</summary>
        public static SkySpriteMesh Pack(SkySpriteSet set, SkyRotation rotation)
        {
            if (set == null) throw new ArgumentNullException(nameof(set));
            int n = set.Sprites.Count, nAbs = set.AbsorberCount;
            var positions = new float[n * VerticesPerSprite * PositionComponents];
            var uv0 = new float[n * VerticesPerSprite * Uv0Components];
            var uv1 = new float[n * VerticesPerSprite * Uv1Components];
            var colors = new byte[n * VerticesPerSprite * ColorComponents];
            var absorbing = new int[nAbs * IndicesPerSprite];
            var additive = new int[(n - nAbs) * IndicesPerSprite];
            double bounds = 1;
            for (int k = 0; k < n; k++)
            {
                SkySprite s = set.Sprites[k];
                Double3 c = SkyQuads.ToCubeUnit(s.Direction, rotation);
                bool absorb = s.Blend == SkySpriteBlend.Absorb;
                float value = (float)(absorb ? s.Opacity : s.Intensity);
                double tan = Math.Tan(s.AngularRadiusRad);
                bounds = Math.Max(bounds, Math.Sqrt(1 + 2 * tan * tan));
                byte r = SkyQuads.Byte(s.LinearR), g = SkyQuads.Byte(s.LinearG), b = SkyQuads.Byte(s.LinearB);
                for (int v = 0; v < VerticesPerSprite; v++)
                {
                    int vi = k * VerticesPerSprite + v;
                    positions[3 * vi] = (float)c.X;
                    positions[3 * vi + 1] = (float)c.Y;
                    positions[3 * vi + 2] = (float)c.Z;
                    uv0[4 * vi] = SkyQuads.CornerX(v);
                    uv0[4 * vi + 1] = SkyQuads.CornerY(v);
                    uv0[4 * vi + 2] = (float)s.AngularRadiusRad;
                    uv0[4 * vi + 3] = value;
                    uv1[2 * vi] = (int)s.Kind;
                    uv1[2 * vi + 1] = (int)s.Blend;
                    colors[4 * vi] = r;
                    colors[4 * vi + 1] = g;
                    colors[4 * vi + 2] = b;
                    colors[4 * vi + 3] = 255;
                }
                if (absorb) SkyQuads.WriteQuadIndices(absorbing, k);
                else
                {
                    SkyQuads.WriteQuadIndices(additive, k - nAbs);
                    for (int i = (k - nAbs) * IndicesPerSprite; i < (k - nAbs + 1) * IndicesPerSprite; i++)
                        additive[i] += nAbs * VerticesPerSprite;
                }
            }
            return new SkySpriteMesh(set, rotation, positions, uv0, uv1, colors, absorbing, additive, (float)bounds);
        }

        /// <summary>The cube-local unit direction of sprite <paramref name="sprite"/>'s centre.</summary>
        public Double3 DirectionOf(int sprite)
        {
            int p = sprite * VerticesPerSprite * PositionComponents;
            return new Double3(Positions[p], Positions[p + 1], Positions[p + 2]);
        }

        /// <summary>The basis of the tangent plane at <paramref name="centre"/> the shader must use (see the class remarks).</summary>
        public static void TangentBasis(Double3 centre, out Double3 e1, out Double3 e2)
        {
            Double3 c = centre.Normalized();
            Double3 up = Math.Abs(c.Y) < 0.999 ? Double3.UnitY : Double3.UnitX;
            e1 = Double3.Cross(up, c).Normalized();
            e2 = Double3.Cross(c, e1);
        }

        /// <summary>The shader's expanded position of vertex <paramref name="vertex"/>, on the unit sky (reference for tests and tools).</summary>
        public Double3 ExpandCorner(int vertex)
        {
            Double3 c = DirectionOf(vertex / VerticesPerSprite);
            TangentBasis(c, out Double3 e1, out Double3 e2);
            int u = vertex * Uv0Components;
            double t = Math.Tan(Uv0[u + 2]);
            return c.Normalized() + t * (Uv0[u] * e1 + Uv0[u + 1] * e2);
        }

        /// <summary>
        /// The sprite under a cube-local direction (a hover ray), or −1: of the sprites whose drawn disc contains it, the
        /// smallest, so a small nebula in front of a large cloud can still be named.
        /// </summary>
        public int SpriteAt(Double3 cubeDirection)
        {
            double l = cubeDirection.Length;
            if (!(l > 0) || double.IsInfinity(l)) return -1;
            Double3 d = cubeDirection / l;
            int best = -1;
            double bestTheta = double.PositiveInfinity;
            for (int k = 0; k < SpriteCount; k++)
            {
                double theta = Uv0[k * VerticesPerSprite * Uv0Components + 2];
                if (theta >= bestTheta) continue;
                Double3 c = DirectionOf(k).Normalized();
                double angle = Math.Atan2(Double3.Cross(c, d).Length, Double3.Dot(c, d));
                if (angle <= theta)
                {
                    best = k;
                    bestTheta = theta;
                }
            }
            return best;
        }
    }
}
