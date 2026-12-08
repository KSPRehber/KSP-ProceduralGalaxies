using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Map;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Sky;
using ProceduralGalaxies.Core.Surface;
using UnityEngine;
using UnityEngine.Rendering;

namespace ProceduralGalaxies.GalaxyMap
{
    /// <summary>
    /// One star's system on the galaxy map at its real scale, in KSP's map style (docs/p5-plan.md steps 6 and 6c): orbit
    /// lines as wide as stock's with its fade along the orbit, the bodies as KSP's map icons while they are small (drawn by
    /// the HUD from <see cref="Icon"/>) and as lit, textured globes once they span a few pixels, and the star. The batch's
    /// origin is the star, its offset from the camera computed in double each frame; every orbit is placed at its
    /// parent's position (also double), so precision holds down to the map's narrowest view.
    /// </summary>
    internal sealed class MapSystemView : IDisposable
    {
        /// <summary>The map looks for a system to show once the view is this narrow (the system appears later, by its size).</summary>
        public const double FadeStartLy = 0.06;
        /// <summary>The system fades in as the view narrows from this many to <see cref="FullAtExtents"/> times its size.</summary>
        private const double FadeFromExtents = 80, FullAtExtents = 30;
        /// <summary>A globe is drawn from this radius in pixels; below <see cref="IconBelowPx"/> its icon shows too.</summary>
        public const float GlobeFromPx = 1.5f, IconBelowPx = 7f;
        private const float OrbitWidthPx = 3f;

        private readonly MapSystemGeometry geo;
        private readonly GalaxyParameters parameters;
        private readonly Mesh[] orbits;
        private readonly Color[] colors;
        private readonly Color starColor;
        private readonly double[] px, py, pz, phase;
        private readonly Texture[] textures;
        private readonly RingLook[] rings;
        private readonly float[] lowerRatio, upperRatio;
        private readonly Texture2D[] ringProfiles;
        private static Mesh ringMesh;
        private readonly Color[] rims;
        private static Mesh sphere;

        public Vbid StarId { get; }
        public bool IsHome { get; }
        /// <summary>For a system KSP has loaded (home, or the current one): its star and bodies in KSP, in body order; else null.</summary>
        public CelestialBody KspStar { get; set; }

        /// <summary>
        /// The star gives no light (a black hole): its globe and point are drawn black, so the HUD keeps its dark marker (a
        /// dark disc in a faint ring) at <see cref="StarPosition"/> while this view is shown (owner, 2026-12-08).
        /// </summary>
        public bool DarkStar { get; set; }
        public CelestialBody[] KspBodies { get; set; }
        public GalaxyPosition StarPosition { get; }
        public MapSystemGeometry Geometry => geo;
        public Color StarColor => starColor;
        public Color BodyColor(int i) => colors[i];

        public MapSystemView(MapSystemGeometry geometry, Vbid starId, bool isHome, GalaxyPosition starPosition, Color starColor, Color[] bodyColors,
            GalaxyParameters parameters)
        {
            geo = geometry;
            this.parameters = parameters;
            StarId = starId;
            IsHome = isHome;
            StarPosition = starPosition;
            this.starColor = starColor;
            colors = bodyColors;
            int n = geo.Bodies.Count;
            px = new double[n];
            py = new double[n];
            pz = new double[n];
            phase = new double[n];
            textures = new Texture[n];
            rims = new Color[n];
            orbits = new Mesh[n];
            for (int i = 0; i < n; i++) orbits[i] = OrbitMesh(geo.Bodies[i].OrbitLine);
            lowerRatio = new float[n];
            upperRatio = new float[n];
            for (int i = 0; i < n; i++) { lowerRatio[i] = StockLowerRatio; upperRatio[i] = StockUpperRatio; }
            rings = new RingLook[n];
            ringProfiles = new Texture2D[n];
            for (int i = 0; i < n; i++)
            {
                KspBodySpec spec = geo.Bodies[i].Spec;
                if (spec?.Appearance?.Ring != null && spec.RadiusM > 0) rings[i] = spec.Appearance.Ring;
            }
        }

        private static readonly Bounds Huge = new Bounds(Vector3.zero, Vector3.one * 1e7f);

        /// <summary>
        /// The orbit as one quad per segment (both endpoints in each vertex, widened in screen pixels by the shader), with
        /// each vertex's place along the orbit for the fade.
        /// </summary>
        private static Mesh OrbitMesh(float[] line)
        {
            int m = line == null ? 0 : line.Length / 3;
            if (m < 2) return null;
            var v = new Vector3[m * 4];
            var other = new List<Vector4>(m * 4);
            var t = new List<Vector2>(m * 4);
            var idx = new int[m * 6];
            for (int k = 0; k < m; k++)
            {
                int k1 = (k + 1) % m;
                var a = new Vector3(line[3 * k], line[3 * k + 1], line[3 * k + 2]);
                var b = new Vector3(line[3 * k1], line[3 * k1 + 1], line[3 * k1 + 2]);
                float ta = (float)k / m, tb = (float)(k + 1) / m; // the closing segment ends at 1, not 0, so the fade does not wrap mid-quad
                v[4 * k] = a; other.Add(new Vector4(b.x, b.y, b.z, -1)); t.Add(new Vector2(ta, 0));
                v[4 * k + 1] = a; other.Add(new Vector4(b.x, b.y, b.z, 1)); t.Add(new Vector2(ta, 0));
                // At B the "other" end is A, so the screen direction is reversed and so is the side: side −1 at B lies on
                // the same edge as side +1 at A. Corners in order: A−, A+, B(+ edge), B(− edge).
                v[4 * k + 2] = b; other.Add(new Vector4(a.x, a.y, a.z, -1)); t.Add(new Vector2(tb, 0));
                v[4 * k + 3] = b; other.Add(new Vector4(a.x, a.y, a.z, 1)); t.Add(new Vector2(tb, 0));
                idx[6 * k] = 4 * k; idx[6 * k + 1] = 4 * k + 1; idx[6 * k + 2] = 4 * k + 2;
                idx[6 * k + 3] = 4 * k; idx[6 * k + 4] = 4 * k + 2; idx[6 * k + 5] = 4 * k + 3;
            }
            var mesh = new Mesh { name = "PG map orbit" };
            mesh.vertices = v;
            mesh.SetUVs(0, other);
            mesh.SetUVs(1, t);
            mesh.triangles = idx;
            mesh.bounds = Huge;
            mesh.UploadMeshData(true);
            return mesh;
        }

        /// <summary>A unit UV sphere, pole along +z, u = longitude from +x, v = latitude (equirectangular maps).</summary>
        private static Mesh Sphere()
        {
            if (sphere != null) return sphere;
            const int lon = 64, lat = 32;
            var v = new List<Vector3>();
            var nrm = new List<Vector3>();
            var uv = new List<Vector2>();
            for (int j = 0; j <= lat; j++)
            {
                double phi = Math.PI * j / lat - Math.PI / 2;
                for (int i = 0; i <= lon; i++)
                {
                    double lam = 2 * Math.PI * i / lon;
                    var p = new Vector3((float)(Math.Cos(phi) * Math.Cos(lam)), (float)(Math.Cos(phi) * Math.Sin(lam)), (float)Math.Sin(phi));
                    v.Add(p);
                    nrm.Add(p);
                    uv.Add(new Vector2((float)i / lon, (float)j / lat));
                }
            }
            var tri = new List<int>();
            for (int j = 0; j < lat; j++)
                for (int i = 0; i < lon; i++)
                {
                    int a = j * (lon + 1) + i, b = a + 1, c = a + lon + 1, d = c + 1;
                    // Winding does not matter: the globe shader discards back-facing pixels itself.
                    tri.Add(a); tri.Add(c); tri.Add(b);
                    tri.Add(b); tri.Add(c); tri.Add(d);
                }
            sphere = new Mesh { name = "PG map globe" };
            sphere.SetVertices(v);
            sphere.SetNormals(nrm);
            sphere.SetUVs(0, uv);
            sphere.SetTriangles(tri, 0);
            sphere.bounds = Huge;
            sphere.UploadMeshData(true);
            return sphere;
        }

        /// <summary>The body's colour map (stock's scaled texture or a generated one) and its atmosphere rim; null texture: tinted.</summary>
        public void SetLook(int i, Texture texture, Color rim)
        {
            textures[i] = texture;
            rims[i] = rim;
        }

        public bool HasTexture(int i) => textures[i] != null;

        /// <summary>The globe's colour map now (a close-up one included), or null.</summary>
        public Texture TextureOf(int i) => textures[i];

        /// <summary>Stock's orbit-line visible range (<c>OrbitRendererBase</c> defaults): camera distance over the semi-major axis.</summary>
        public const float StockLowerRatio = 0.03f, StockUpperRatio = 25f;

        /// <summary>The visible range of body <paramref name="i"/>'s orbit line, from its KSP renderer.</summary>
        public void SetOrbitRange(int i, float lower, float upper)
        {
            lowerRatio[i] = lower;
            upperRatio[i] = upper;
        }

        /// <summary>
        /// How much of body <paramref name="i"/>'s orbit line shows: KSP's rule (shown while the camera distance over the
        /// semi-major axis lies in the line's range), with soft edges instead of stock's fade over time, so the galaxy map
        /// and KSP's map show the same lines across a hand-off.
        /// </summary>
        public float OrbitVisibility(MapCameraSnapshot cam, int i)
        {
            double a = Math.Abs(geo.Bodies[i].SemiMajorAxisLy);
            if (!(a > 0)) return 1;
            double ratio = cam.DistanceLy / a;
            double up = upperRatio[i], low = lowerRatio[i];
            float outer = Smooth((float)((up * 1.15 - ratio) / (up * 0.3)));
            float inner = low > 0 ? Smooth((float)((ratio - low * 0.85) / (low * 0.3))) : 1;
            return outer * inner;
        }

        private static float Smooth(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * (3 - 2 * t);
        }

        /// <summary>Swaps the globe's colour map only (a close-up texture in or out), keeping its rim.</summary>
        public void SetTexture(int i, Texture texture) => textures[i] = texture;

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
            // The body large in the view (about a quarter of its width), or its moons' orbits when it has any.
            double body = 8 * geo.Bodies[i].RadiusLy;
            return Math.Max(Math.Max(moons > 0 ? 5 * moons : body, body), GalaxyMapCamera.MinViewWidthLy);
        }

        /// <summary>Bodies' positions relative to the star and their places along their orbits at <paramref name="ut"/>.</summary>
        public void Advance(double ut)
        {
            for (int i = 0; i < geo.Bodies.Count; i++)
            {
                var (x, y, z) = geo.PositionLy(i, ut);
                px[i] = x;
                py[i] = y;
                pz[i] = z;
                phase[i] = geo.OrbitPhase(i, ut);
            }
        }

        /// <summary>A body's position in the galaxy (after <see cref="Advance"/>).</summary>
        public GalaxyPosition BodyPosition(int i) => StarPosition.Offset(px[i], py[i], pz[i], parameters);

        /// <summary>A body's projected radius in pixels, or 0 behind the camera.</summary>
        public float RadiusPx(MapCameraSnapshot cam, int i) => RadiusPx(cam, BodyPosition(i), geo.Bodies[i].RadiusLy);

        public float StarRadiusPx(MapCameraSnapshot cam) => RadiusPx(cam, StarPosition, geo.StarRadiusLy);

        private static float RadiusPx(MapCameraSnapshot cam, GalaxyPosition at, double radiusLy)
        {
            if (!cam.Project(at, out _, out _, out double depth) || depth <= 0) return 0;
            return (float)(radiusLy / (depth * cam.TanHalfHorizontal) * cam.ScreenWidthPx / 2);
        }

        /// <summary>Whether the HUD should draw body <paramref name="i"/>'s map icon (it is too small to see as a globe).</summary>
        public bool Icon(MapCameraSnapshot cam, int i) => RadiusPx(cam, i) < IconBelowPx;

        public void Record(CommandBuffer cb, MapCameraSnapshot cam, float fade, Material orbitMat, Material planetMat, Material ringMat, Material starPointMat,
            MaterialPropertyBlock block, Texture orbitGradient, float fadeStrength, float fadeDirection)
        {
            var (sx, sy, sz) = cam.Eye.DeltaTo(StarPosition, parameters);
            int n = geo.Bodies.Count;
            for (int i = 0; i < n; i++)
            {
                if (orbits[i] == null || double.IsNaN(phase[i])) continue;
                int parent = geo.Bodies[i].ParentIndex;
                double ox = sx, oy = sy, oz = sz;
                if (parent >= 0) { ox += px[parent]; oy += py[parent]; oz += pz[parent]; }
                block.Clear();
                if (orbitGradient != null) block.SetTexture("_MainTex", orbitGradient);
                block.SetColor("_Color", colors[i]);
                block.SetFloat("_PGPhase", (float)phase[i]);
                block.SetFloat("_PGFadeStrength", fadeStrength);
                block.SetFloat("_PGFadeDirection", fadeDirection);
                block.SetFloat("_PGWidth", OrbitWidthPx);
                float shown = fade * OrbitVisibility(cam, i);
                if (shown < 0.002f) continue;
                block.SetFloat("_PGFade", shown);
                cb.DrawMesh(orbits[i], Matrix4x4.Translate(new Vector3((float)ox, (float)oy, (float)oz)), orbitMat, 0, 0, block);
            }

            // Globes far to near (the star among them), each a unit sphere turned into the system frame and scaled.
            var order = new List<(double depth, int body)>();
            for (int i = 0; i < n; i++)
                if (!double.IsNaN(px[i]) && RadiusPx(cam, i) >= GlobeFromPx && cam.Project(BodyPosition(i), out _, out _, out double d)) order.Add((d, i));
            bool starGlobe = StarRadiusPx(cam) >= GlobeFromPx * 2 && cam.Project(StarPosition, out _, out _, out double starDepth);
            if (starGlobe) { cam.Project(StarPosition, out _, out _, out double sdepth); order.Add((sdepth, -1)); }
            order.Sort((a, b) => b.depth.CompareTo(a.depth));
            Quaternion frame = FrameRotation();
            Mesh globe = Sphere();
            foreach (var (_, i) in order)
            {
                double gx = sx, gy = sy, gz = sz, radius = geo.StarRadiusLy;
                if (i >= 0) { gx += px[i]; gy += py[i]; gz += pz[i]; radius = geo.Bodies[i].RadiusLy; }
                block.Clear();
                block.SetFloat("_PGFade", fade);
                if (i < 0)
                {
                    block.SetFloat("_PGEmissive", 1);
                    block.SetColor("_Color", starColor);
                }
                else
                {
                    if (textures[i] != null) { block.SetTexture("_MainTex", textures[i]); block.SetColor("_Color", Color.white); }
                    else block.SetColor("_Color", colors[i]);
                    // Light from the star: the star sits at (sx, sy, sz) from the camera, the body at (gx, gy, gz).
                    block.SetVector("_PGLight", new Vector4((float)(sx - gx), (float)(sy - gy), (float)(sz - gz), 0));
                    block.SetColor("_PGRim", rims[i]);
                }
                Matrix4x4 m = Matrix4x4.TRS(new Vector3((float)gx, (float)gy, (float)gz), frame, Vector3.one * (float)radius);
                cb.DrawMesh(globe, m, planetMat, 0, 0, block);

                // Its rings, right after it: the near half over the globe, the far half cut where the globe hides it.
                if (i >= 0 && rings[i] != null && ringMat != null)
                {
                    RingLook ring = rings[i];
                    double r = geo.Bodies[i].Spec.RadiusM;
                    block.Clear();
                    block.SetTexture("_MainTex", RingProfile(i));
                    block.SetFloat("_PGInner", (float)(ring.InnerRadiusM / r));
                    block.SetFloat("_PGOuter", (float)(ring.OuterRadiusM / r));
                    block.SetFloat("_PGForward", (float)ring.ForwardScatter);
                    block.SetVector("_PGLight", new Vector4((float)(sx - gx), (float)(sy - gy), (float)(sz - gz), 0));
                    block.SetFloat("_PGFade", fade);
                    cb.DrawMesh(RingMesh(), m, ringMat, 0, 0, block);
                }
            }

            if (!starGlobe && !DarkStar)
            {
                block.Clear();
                block.SetFloat("_PGFade", fade);
                cb.DrawMesh(StarPoint(starColor), Matrix4x4.Translate(new Vector3((float)sx, (float)sy, (float)sz)), starPointMat, 0, 0, block);
            }
        }

        private Mesh starPoint;

        private Texture2D RingProfile(int i)
        {
            if (ringProfiles[i] != null) return ringProfiles[i];
            var tex = new Texture2D(RingLook.ProfileSamples, 1, TextureFormat.RGBA32, false)
            {
                name = "PG map ring " + geo.Bodies[i].DisplayName, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear,
            };
            tex.LoadRawTextureData(rings[i].Profile());
            tex.Apply(false, true);
            return ringProfiles[i] = tex;
        }

        /// <summary>A unit annulus in the XY plane: x, y give the direction, u = 0 inner and 1 outer (the shader sets the radii).</summary>
        private static Mesh RingMesh()
        {
            if (ringMesh != null) return ringMesh;
            const int segments = 256;
            var v = new Vector3[2 * (segments + 1)];
            var uv = new Vector2[v.Length];
            var tri = new int[6 * segments];
            for (int k = 0; k <= segments; k++)
            {
                double a = 2 * Math.PI * k / segments;
                var d = new Vector3((float)Math.Cos(a), (float)Math.Sin(a), 0);
                v[2 * k] = v[2 * k + 1] = d;
                uv[2 * k] = new Vector2(0, (float)k / segments);
                uv[2 * k + 1] = new Vector2(1, (float)k / segments);
            }
            for (int k = 0; k < segments; k++)
            {
                int t = 6 * k, b = 2 * k;
                tri[t] = b; tri[t + 1] = b + 1; tri[t + 2] = b + 2;
                tri[t + 3] = b + 1; tri[t + 4] = b + 3; tri[t + 5] = b + 2;
            }
            ringMesh = new Mesh { name = "PG map ring", vertices = v, uv = uv, triangles = tri, bounds = Huge };
            ringMesh.UploadMeshData(true);
            return ringMesh;
        }

        private Mesh StarPoint(Color c)
        {
            if (starPoint != null) return starPoint;
            starPoint = new Mesh { name = "PG map system star" };
            starPoint.vertices = new Vector3[4];
            starPoint.SetUVs(0, new List<Vector4> { new Vector4(-1, -1, 0, 1), new Vector4(1, -1, 0, 1), new Vector4(1, 1, 0, 1), new Vector4(-1, 1, 0, 1) });
            var lin = new Color(Mathf.GammaToLinearSpace(c.r), Mathf.GammaToLinearSpace(c.g), Mathf.GammaToLinearSpace(c.b), 1);
            starPoint.colors32 = new Color32[] { lin, lin, lin, lin };
            starPoint.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            starPoint.bounds = Huge;
            starPoint.UploadMeshData(true);
            return starPoint;
        }

        /// <summary>The system frame's axes in galactic axes, as a rotation (a globe's pole follows the system's north).</summary>
        private Quaternion FrameRotation()
        {
            var x = SkyFrame.SystemToGalactic(Core.Orbits.Double3.UnitX, geo.SystemFrame);
            var y = SkyFrame.SystemToGalactic(Core.Orbits.Double3.UnitY, geo.SystemFrame);
            var z = SkyFrame.SystemToGalactic(Core.Orbits.Double3.UnitZ, geo.SystemFrame);
            var m = Matrix4x4.identity;
            m.SetColumn(0, new Vector4((float)x.X, (float)x.Y, (float)x.Z, 0));
            m.SetColumn(1, new Vector4((float)y.X, (float)y.Y, (float)y.Z, 0));
            m.SetColumn(2, new Vector4((float)z.X, (float)z.Y, (float)z.Z, 0));
            return m.rotation;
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
            if (starPoint != null) UnityEngine.Object.Destroy(starPoint);
            foreach (Texture2D t in ringProfiles) if (t != null) UnityEngine.Object.Destroy(t);
        }
    }
}
