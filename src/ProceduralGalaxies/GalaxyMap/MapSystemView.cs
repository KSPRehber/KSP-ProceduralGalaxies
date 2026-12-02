using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Map;
using ProceduralGalaxies.Core.MapData;
using ProceduralGalaxies.Core.Model;
using UnityEngine;
using UnityEngine.Rendering;

namespace ProceduralGalaxies.GalaxyMap
{
    /// <summary>
    /// One star's system on the galaxy map at its real scale (docs/p5-plan.md step 6, owner decision 2026-12-02): orbit
    /// lines, the bodies at the current time and the star, drawn when the view is narrower than <see cref="ShowBelowLy"/>.
    /// The batch's origin is the star itself, its offset from the camera computed in double each frame, and every orbit is
    /// placed at its parent's position (also double), so precision holds down to the map's narrowest view.
    /// </summary>
    internal sealed class MapSystemView : IDisposable
    {
        /// <summary>The map looks for a system to show once the view is this narrow (the system appears later, by its size).</summary>
        public const double FadeStartLy = 0.06;
        /// <summary>The system fades in as the view narrows from this many to <see cref="FullAtExtents"/> times its size.</summary>
        private const double FadeFromExtents = 80, FullAtExtents = 30;

        private readonly MapSystemGeometry geo;
        private readonly GalaxyParameters parameters;
        private readonly Mesh[] orbits;
        private readonly Color[] colors;
        private readonly Mesh bodies, star;
        private readonly Vector3[] bodyPositions;
        private readonly double[] px, py, pz;

        public Vbid StarId { get; }
        public bool IsHome { get; }
        public GalaxyPosition StarPosition { get; }
        public MapSystemGeometry Geometry => geo;

        public MapSystemView(MapSystemGeometry geometry, Vbid starId, bool isHome, GalaxyPosition starPosition, Color starColor, Color[] bodyColors,
            GalaxyParameters parameters)
        {
            geo = geometry;
            this.parameters = parameters;
            StarId = starId;
            IsHome = isHome;
            StarPosition = starPosition;
            colors = bodyColors;
            int n = geo.Bodies.Count;
            px = new double[n];
            py = new double[n];
            pz = new double[n];
            orbits = new Mesh[n];
            for (int i = 0; i < n; i++)
            {
                float[] line = geo.Bodies[i].OrbitLine;
                int m = line == null ? 0 : line.Length / 3;
                if (m < 2) continue;
                var v = new Vector3[m];
                var idx = new int[m + 1];
                for (int k = 0; k < m; k++)
                {
                    v[k] = new Vector3(line[3 * k], line[3 * k + 1], line[3 * k + 2]);
                    idx[k] = k;
                }
                idx[m] = 0;
                var mesh = new Mesh { name = "PG map orbit" };
                mesh.vertices = v;
                mesh.colors32 = Fill(m, Color.white);
                mesh.SetIndices(idx, MeshTopology.LineStrip, 0, false);
                mesh.bounds = Huge;
                mesh.UploadMeshData(true);
                orbits[i] = mesh;
            }

            // Bodies: one point quad each, moved every frame (positions relative to the star).
            bodyPositions = new Vector3[n * 4];
            bodies = new Mesh { name = "PG map system bodies" };
            bodies.MarkDynamic();
            bodies.vertices = bodyPositions;
            var uv = new List<Vector4>(n * 4);
            var col = new Color32[n * 4];
            var tri = new int[n * 6];
            for (int i = 0; i < n; i++)
            {
                for (int k = 0; k < 4; k++)
                {
                    uv.Add(new Vector4(k == 0 || k == 3 ? -1 : 1, k < 2 ? -1 : 1, 0, 1));
                    col[4 * i + k] = (Color32)Linear(colors[i]);
                }
                tri[6 * i] = 4 * i; tri[6 * i + 1] = 4 * i + 1; tri[6 * i + 2] = 4 * i + 2;
                tri[6 * i + 3] = 4 * i; tri[6 * i + 4] = 4 * i + 2; tri[6 * i + 5] = 4 * i + 3;
            }
            bodies.SetUVs(0, uv);
            bodies.colors32 = col;
            bodies.triangles = tri;
            bodies.bounds = Huge;

            star = new Mesh { name = "PG map system star" };
            star.vertices = new Vector3[4];
            star.SetUVs(0, new List<Vector4> { new Vector4(-1, -1, 0, 1), new Vector4(1, -1, 0, 1), new Vector4(1, 1, 0, 1), new Vector4(-1, 1, 0, 1) });
            star.colors32 = Fill(4, Linear(starColor));
            star.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            star.bounds = Huge;
            star.UploadMeshData(true);
        }

        private static readonly Bounds Huge = new Bounds(Vector3.zero, Vector3.one * 1e7f);

        private static Color32[] Fill(int n, Color c)
        {
            var a = new Color32[n];
            for (int i = 0; i < n; i++) a[i] = c;
            return a;
        }

        private static Color Linear(Color c) => new Color(Mathf.GammaToLinearSpace(c.r), Mathf.GammaToLinearSpace(c.g), Mathf.GammaToLinearSpace(c.b), 1);

        /// <summary>
        /// 0 while the view is wider than 80 times the system (its largest orbit around the star), 1 from 30 times: KSP-scale
        /// systems are a few 1e-5 ly across, so a fixed width would show them as a dot.
        /// </summary>
        public float FadeFor(double viewWidthLy)
        {
            double extent = Math.Max(geo.ExtentLy, 1e-9);
            double t = Math.Max(0, Math.Min(1, (FadeFromExtents * extent - viewWidthLy) / ((FadeFromExtents - FullAtExtents) * extent)));
            return (float)(t * t * (3 - 2 * t));
        }

        /// <summary>A view width that frames body <paramref name="i"/> with its moons (or the body alone when it has none).</summary>
        public double FrameWidthLy(int i)
        {
            double moons = 0;
            for (int k = 0; k < geo.Bodies.Count; k++)
                if (geo.Bodies[k].ParentIndex == i) moons = Math.Max(moons, geo.Bodies[k].ApoapsisLy);
            return Math.Max(moons > 0 ? 5 * moons : 60 * geo.Bodies[i].RadiusLy, GalaxyMapCamera_MinViewWidthLy);
        }

        private const double GalaxyMapCamera_MinViewWidthLy = Core.Map.GalaxyMapCamera.MinViewWidthLy;

        /// <summary>Bodies' positions relative to the star at <paramref name="ut"/>, in light-years (double).</summary>
        public void Advance(double ut)
        {
            for (int i = 0; i < geo.Bodies.Count; i++)
            {
                var (x, y, z) = geo.PositionLy(i, ut);
                px[i] = x;
                py[i] = y;
                pz[i] = z;
                var p = new Vector3((float)x, (float)y, (float)z);
                for (int k = 0; k < 4; k++) bodyPositions[4 * i + k] = p;
            }
            bodies.vertices = bodyPositions;
        }

        /// <summary>A body's position in the galaxy (after <see cref="Advance"/>).</summary>
        public GalaxyPosition BodyPosition(int i) => StarPosition.Offset(px[i], py[i], pz[i], parameters);

        public void Record(CommandBuffer cb, MapCameraSnapshot cam, float fade, Material lineMat, Material bodyMat, Material starMat, MaterialPropertyBlock block)
        {
            var (sx, sy, sz) = cam.Eye.DeltaTo(StarPosition, parameters);
            for (int i = 0; i < orbits.Length; i++)
            {
                if (orbits[i] == null) continue;
                int parent = geo.Bodies[i].ParentIndex;
                double ox = sx, oy = sy, oz = sz;
                if (parent >= 0) { ox += px[parent]; oy += py[parent]; oz += pz[parent]; }
                block.Clear();
                block.SetFloat("_PGFade", fade * 0.75f);
                block.SetColor("_Color", colors[i]);
                cb.DrawMesh(orbits[i], Matrix4x4.Translate(new Vector3((float)ox, (float)oy, (float)oz)), lineMat, 0, 0, block);
            }
            Matrix4x4 at = Matrix4x4.Translate(new Vector3((float)sx, (float)sy, (float)sz));
            block.Clear();
            block.SetFloat("_PGFade", fade);
            cb.DrawMesh(bodies, at, bodyMat, 0, 0, block);
            cb.DrawMesh(star, at, starMat, 0, 0, block);
        }

        /// <summary>
        /// Labels worth showing: a body whose orbit spans at least <paramref name="minPx"/> pixels on screen (so moons appear
        /// only once their planet's neighbourhood is zoomed in).
        /// </summary>
        public IEnumerable<(string name, GalaxyPosition at, Color color)> Labels(double lyPerPixel, double minPx)
        {
            for (int i = 0; i < geo.Bodies.Count; i++)
            {
                MapSystemBody b = geo.Bodies[i];
                if (b.SemiMajorAxisLy / lyPerPixel < minPx) continue;
                yield return (b.DisplayName, BodyPosition(i), colors[i]);
            }
        }

        public void Dispose()
        {
            foreach (Mesh m in orbits) if (m != null) UnityEngine.Object.Destroy(m);
            if (bodies != null) UnityEngine.Object.Destroy(bodies);
            if (star != null) UnityEngine.Object.Destroy(star);
        }
    }
}
