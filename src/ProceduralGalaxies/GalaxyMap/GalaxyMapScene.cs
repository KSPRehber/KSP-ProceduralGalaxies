using System;
using System.Collections.Generic;
using System.Diagnostics;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Map;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Rendering;
using UnityEngine;
using UnityEngine.Rendering;

namespace ProceduralGalaxies.GalaxyMap
{
    /// <summary>
    /// The map's GPU side (docs/p5-plan.md decision 7): the galaxy image, the cloud tier (stand-in star points and haze),
    /// deep-sky sprites, globular clusters and resolved stars (one mesh per sector). Owns every mesh, texture and material
    /// it makes and destroys them in <see cref="Dispose"/>. Worker results are applied under a per-frame time budget; a
    /// layer that arrives in pieces replaces the old one only when its request's last piece is in, so nothing half-drawn
    /// shows. Each frame one command buffer is recorded with every batch translated by its offset from the camera, computed
    /// in double, so one render unit is 1 ly and float precision holds near the camera.
    /// </summary>
    internal sealed class GalaxyMapScene : IDisposable
    {
        private const double UploadBudgetMs = 2.0;
        /// <summary>Heights and weights of the galaxy image copies: the disc's thickness when the view is tilted.</summary>
        private static readonly float[] SliceHeights = { 0, -450, 450, -900, 900 };
        private static readonly float[] SliceWeights = { 0.5f, 0.15f, 0.15f, 0.1f, 0.1f };
        /// <summary>Stand-in point alpha per unit of cell intensity, per level (coarse, fine): fine points are many more.</summary>
        private static readonly float[] PointGain = { 0.16f, 0.1f };

        private static readonly VertexAttributeDescriptor[] Layout =
        {
            new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
            new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 4),
        };
        private const MeshUpdateFlags Quiet = MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontRecalculateBounds |
                                              MeshUpdateFlags.DontNotifyMeshUsers | MeshUpdateFlags.DontResetBoneBounds;
        private static readonly Bounds Huge = new Bounds(Vector3.zero, Vector3.one * 1e7f);

        private struct Batch
        {
            public Mesh Mesh;
            public SectorCoord Origin;
            public int Request;
            public int Level;
        }

        private readonly GalaxyParameters parameters;
        private readonly List<UnityEngine.Object> owned = new List<UnityEngine.Object>();
        private readonly Material starMat, pointMat, spriteMat, dustMat, imageMat, lineMat, bodyMat, systemStarMat, orbitMat, planetMat, ringMat;
        private readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
        private Texture2D imageTex;
        private Mesh imageQuad;
        private Batch globulars;
        private readonly Dictionary<long, Batch> stars = new Dictionary<long, Batch>();
        /// <summary>Stand-in blocks by key; the mesh is null for a block with no points.</summary>
        private readonly Dictionary<long, Batch> clouds = new Dictionary<long, Batch>();
        private GalaxyPosition holeCentre;
        private double holeRadius;
        private Mesh route;
        private GalaxyPosition routeOrigin;
        /// <summary>The destination's colour (ui-design: dashed status-info ring and line).</summary>
        internal static readonly Color RouteColor = new Color(0.38f, 0.62f, 1f, 1f);
        private const int RouteDashes = 96;
        private readonly Dictionary<MapLayer, List<Batch>> layers = new Dictionary<MapLayer, List<Batch>>();
        private readonly Dictionary<MapLayer, List<Batch>> incoming = new Dictionary<MapLayer, List<Batch>>();
        private readonly Queue<object> uploads = new Queue<object>();
        private readonly GalaxyPosition galacticOrigin = new GalaxyPosition(new SectorCoord(0, 0, 0), 0, 0, 0);

        public double LastUploadMs, MaxUploadMs, MaxSingleMeshMs;
        public int ChunkCount => stars.Count;
        public long StarCount;
        public bool ImageReady => imageTex != null;
        public bool VolumeReady => volDisc != null;

        // The volumetric galaxy (deep-sky plan step 5).
        private Texture2D volDisc, volYoung;
        private Texture3D volNoise;
        private Material volMat;
        private Mesh volTriangle;
        private VolumeMessage volume;
        private static readonly int VolRtId = Shader.PropertyToID("_PGVolRT");
        /// <summary>Whether the last recorded frame drew the volume (false: the flat image, or nothing).</summary>
        public bool VolumeDrawn { get; private set; }
        /// <summary>The volume's fade in the last recorded frame (the image's: 0 below 2 500 ly wide, 1 from 10 000 ly).</summary>
        public float VolumeFade { get; private set; }
        /// <summary>The hole radius used in the last recorded frame, ly (0: none).</summary>
        public double VolumeHoleLy { get; private set; }
        public int PendingUploads => uploads.Count;

        public GalaxyMapScene(GalaxyParameters parameters)
        {
            this.parameters = parameters;
            starMat = NewMaterial("ProceduralGalaxies/MapStars");
            pointMat = NewMaterial("ProceduralGalaxies/MapStars");
            pointMat.SetFloat("_PGPointMode", 1);
            pointMat.SetFloat("_PGMinPx", 1.5f);
            spriteMat = NewMaterial("ProceduralGalaxies/MapSprites");
            dustMat = NewMaterial("ProceduralGalaxies/MapSprites");
            dustMat.SetFloat("_SrcBlend", (float)BlendMode.Zero);
            dustMat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            dustMat.SetFloat("_PGAbsorb", 1);
            imageMat = NewMaterial("ProceduralGalaxies/MapImage");
            lineMat = NewMaterial("ProceduralGalaxies/MapLines");
            bodyMat = PointMaterial(6);
            systemStarMat = PointMaterial(11);
            orbitMat = NewMaterial("ProceduralGalaxies/MapOrbit");
            planetMat = NewMaterial("ProceduralGalaxies/MapPlanet");
            // Rings are optional: an older bundle without the shader just leaves them out.
            if (ShaderLibrary.IsSupported("ProceduralGalaxies/MapRing")) ringMat = NewMaterial("ProceduralGalaxies/MapRing");
            // The volume is optional too: without the shader (an older bundle, or an API it does not run on) the image draws.
            if (ShaderLibrary.IsSupported("ProceduralGalaxies/MapVolume")) volMat = NewMaterial("ProceduralGalaxies/MapVolume");
            foreach (MapLayer l in new[] { MapLayer.DeepSky })
            {
                layers[l] = new List<Batch>();
                incoming[l] = new List<Batch>();
            }
        }

        public static bool ShadersReady() =>
            ShaderLibrary.IsSupported("ProceduralGalaxies/MapStars") && ShaderLibrary.IsSupported("ProceduralGalaxies/MapSprites") &&
            ShaderLibrary.IsSupported("ProceduralGalaxies/MapImage") && ShaderLibrary.IsSupported("ProceduralGalaxies/MapLines") &&
            ShaderLibrary.IsSupported("ProceduralGalaxies/MapOrbit") && ShaderLibrary.IsSupported("ProceduralGalaxies/MapPlanet");

        /// <summary>Fixed-size points (system bodies, a system's star): point mode at full alpha.</summary>
        private Material PointMaterial(float px)
        {
            Material m = NewMaterial("ProceduralGalaxies/MapStars");
            m.SetFloat("_PGPointMode", 1);
            m.SetFloat("_PGPointGain", 1);
            m.SetFloat("_PGMinPx", px);
            m.SetFloat("_PGMaxPx", px);
            return m;
        }

        // ------------------------------------------------------------------ home star, constellations, system view

        private Mesh homeStar, constellations;
        private GalaxyPosition homeStarAt;
        private SectorCoord constellationOrigin;
        /// <summary>Constellation figures (owner toggle in the HUD).</summary>
        public bool ShowConstellations { get; set; }
        public bool HasConstellations => constellations != null;
        /// <summary>The system drawn at real scale when zoomed in on a star, or null.</summary>
        public MapSystemView System { get; set; }
        private static readonly Color ConstellationColor = new Color(0.22f, 0.32f, 0.55f, 1f);

        /// <summary>
        /// Kerbol on the map: home is not a generated star, so no sector mesh holds it. A sun-like star (M_V 4.83) at the
        /// home position, drawn like the others.
        /// </summary>
        public void SetHomeStar(GalaxyPosition at, Color srgb)
        {
            if (homeStar != null) return;
            homeStarAt = new GalaxyPosition(at.Sector, 0, 0, 0);
            var (x, y, z) = homeStarAt.DeltaTo(at, parameters);
            var p = new Vector3((float)x, (float)y, (float)z);
            homeStar = new Mesh { name = "PG map home star" };
            homeStar.vertices = new[] { p, p, p, p };
            homeStar.SetUVs(0, new List<Vector4>
            {
                new Vector4(-1, -1, 4.83f, 0), new Vector4(1, -1, 4.83f, 0), new Vector4(1, 1, 4.83f, 0), new Vector4(-1, 1, 4.83f, 0),
            });
            var lin = new Color(Mathf.GammaToLinearSpace(srgb.r), Mathf.GammaToLinearSpace(srgb.g), Mathf.GammaToLinearSpace(srgb.b), 1);
            homeStar.colors32 = new Color32[] { lin, lin, lin, lin };
            homeStar.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            homeStar.bounds = Huge;
            homeStar.UploadMeshData(true);
        }

        public void SetConstellations(MapConstellationLines lines)
        {
            Destroy(constellations);
            constellations = null;
            if (lines == null || lines.SegmentCount == 0) return;
            int n = lines.Positions.Length / 3;
            var v = new Vector3[n];
            var c = new Color32[n];
            var idx = new int[n];
            for (int i = 0; i < n; i++)
            {
                v[i] = new Vector3(lines.Positions[3 * i], lines.Positions[3 * i + 1], lines.Positions[3 * i + 2]);
                c[i] = new Color32(255, 255, 255, 255);
                idx[i] = i;
            }
            constellations = new Mesh { name = "PG map constellations", indexFormat = IndexFormat.UInt32 };
            constellations.vertices = v;
            constellations.colors32 = c;
            constellations.SetIndices(idx, MeshTopology.Lines, 0, false);
            constellations.bounds = Huge;
            constellations.UploadMeshData(true);
            constellationOrigin = lines.Origin;
        }

        private Material NewMaterial(string shader)
        {
            var m = new Material(ShaderLibrary.Get(shader)) { name = shader + " (PG map)" };
            owned.Add(m);
            return m;
        }

        // ------------------------------------------------------------------ uploads

        /// <summary>Queues a worker result; <see cref="Upload"/> applies it within the frame budget.</summary>
        public void Accept(object message) => uploads.Enqueue(message);

        public void SetImage(GalaxyImageData image)
        {
            if (imageTex != null || image == null) return;
            var sw = Stopwatch.StartNew();
            imageTex = new Texture2D(image.Size, image.Size, TextureFormat.RGBA32, true)
            {
                name = "PG galaxy image", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, anisoLevel = 4,
            };
            if (imageTex.mipmapCount != image.MipCount)
                Log.Warn("Galaxy map: image has " + image.MipCount + " mips, the texture " + imageTex.mipmapCount);
            for (int mip = 0; mip < Math.Min(image.MipCount, imageTex.mipmapCount); mip++)
                imageTex.SetPixelData(image.Rgba, mip, image.MipOffset(mip));
            imageTex.Apply(false, true);
            owned.Add(imageTex);
            imageMat.SetTexture("_MainTex", imageTex);
            float h = (float)image.HalfWidthLy;
            imageQuad = new Mesh { name = "PG galaxy image quad" };
            imageQuad.vertices = new[] { new Vector3(-h, -h, 0), new Vector3(h, -h, 0), new Vector3(h, h, 0), new Vector3(-h, h, 0) };
            imageQuad.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) };
            imageQuad.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            imageQuad.bounds = Huge;
            imageQuad.UploadMeshData(true);
            owned.Add(imageQuad);
            Log.Info("Galaxy map: image uploaded in " + sw.Elapsed.TotalMilliseconds.ToString("F1") + " ms");
        }

        public void SetGlobulars(MeshMessage m)
        {
            if (globulars.Mesh != null || m == null) return;
            globulars = new Batch { Mesh = Build(m, "PG map globulars"), Origin = m.Origin };
        }

        /// <summary>Applies queued results until the budget is spent. Returns the frames completed this call.</summary>
        public List<FrameMessage> Upload()
        {
            var done = new List<FrameMessage>();
            var sw = Stopwatch.StartNew();
            while (uploads.Count > 0 && sw.Elapsed.TotalMilliseconds < UploadBudgetMs)
            {
                object o = uploads.Dequeue();
                if (o is MeshMessage m)
                {
                    double before = sw.Elapsed.TotalMilliseconds;
                    if (m.Layer == MapLayer.Stars)
                    {
                        if (!stars.ContainsKey(m.Key)) stars[m.Key] = new Batch { Mesh = Build(m, "PG map stars"), Origin = m.Origin, Request = m.Request };
                    }
                    else if (m.Layer == MapLayer.CloudPoints)
                    {
                        if (!clouds.ContainsKey(m.Key))
                            clouds[m.Key] = new Batch
                            {
                                Mesh = m.Vertices.Length > 0 ? Build(m, "PG map stand-ins") : null, Origin = m.Origin, Request = m.Request, Level = m.Level,
                            };
                    }
                    else incoming[m.Layer].Add(new Batch { Mesh = Build(m, "PG map " + m.Layer), Origin = m.Origin, Request = m.Request });
                    MaxSingleMeshMs = Math.Max(MaxSingleMeshMs, sw.Elapsed.TotalMilliseconds - before);
                }
                else if (o is FrameMessage f)
                {
                    var drop = new List<long>();
                    foreach (long key in stars.Keys) if (!f.NeededSectors.Contains(key)) drop.Add(key);
                    foreach (long key in drop) { Destroy(stars[key].Mesh); stars.Remove(key); }
                    drop.Clear();
                    foreach (long key in clouds.Keys) if (!f.NeededClouds.Contains(key)) drop.Add(key);
                    foreach (long key in drop) { Destroy(clouds[key].Mesh); clouds.Remove(key); }
                    holeCentre = f.ResolveFocus;
                    holeRadius = f.ResolveRadiusLy;
                    foreach (MapLayer l in f.Replaced)
                    {
                        foreach (Batch b in layers[l]) Destroy(b.Mesh);
                        layers[l].Clear();
                        foreach (Batch b in incoming[l])
                            if (b.Request == f.Request) layers[l].Add(b);
                            else Destroy(b.Mesh);
                        incoming[l].Clear();
                    }
                    StarCount = 0;
                    foreach (Batch b in stars.Values) StarCount += b.Mesh.vertexCount / 4;
                    done.Add(f);
                }
            }
            LastUploadMs = sw.Elapsed.TotalMilliseconds;
            if (LastUploadMs > MaxUploadMs) MaxUploadMs = LastUploadMs;
            return done;
        }

        /// <summary>A dashed line from <paramref name="from"/> to <paramref name="to"/> (null clears it).</summary>
        public void SetRoute(GalaxyPosition? from, GalaxyPosition? to)
        {
            Destroy(route);
            route = null;
            if (from == null || to == null) return;
            routeOrigin = new GalaxyPosition(from.Value.Sector, 0, 0, 0);
            var (ax, ay, az) = routeOrigin.DeltaTo(from.Value, parameters);
            var (bx, by, bz) = routeOrigin.DeltaTo(to.Value, parameters);
            var v = new Vector3[RouteDashes * 2];
            var c = new Color32[RouteDashes * 2];
            var idx = new int[RouteDashes * 2];
            for (int i = 0; i < RouteDashes; i++)
            {
                // Each dash covers the first 60 % of its step.
                double t0 = (double)i / RouteDashes, t1 = (i + 0.6) / RouteDashes;
                v[2 * i] = new Vector3((float)(ax + (bx - ax) * t0), (float)(ay + (by - ay) * t0), (float)(az + (bz - az) * t0));
                v[2 * i + 1] = new Vector3((float)(ax + (bx - ax) * t1), (float)(ay + (by - ay) * t1), (float)(az + (bz - az) * t1));
                c[2 * i] = c[2 * i + 1] = new Color32(255, 255, 255, 255);
                idx[2 * i] = 2 * i;
                idx[2 * i + 1] = 2 * i + 1;
            }
            route = new Mesh { name = "PG map route" };
            route.vertices = v;
            route.colors32 = c;
            route.SetIndices(idx, MeshTopology.Lines, 0, false);
            route.bounds = Huge;
            route.UploadMeshData(true);
        }

        public HashSet<long> HeldSectors() => new HashSet<long>(stars.Keys);
        public HashSet<long> HeldClouds() => new HashSet<long>(clouds.Keys);
        public int CloudBlocks => clouds.Count;

        internal static Mesh Build(MeshMessage m, string name)
        {
            var mesh = new Mesh { name = name, indexFormat = IndexFormat.UInt32 };
            mesh.SetVertexBufferParams(m.Vertices.Length, Layout);
            mesh.SetVertexBufferData(m.Vertices, 0, 0, m.Vertices.Length, 0, Quiet);
            mesh.SetIndexBufferParams(m.Indices.Length, IndexFormat.UInt32);
            mesh.SetIndexBufferData(m.Indices, 0, 0, m.Indices.Length, Quiet);
            mesh.subMeshCount = m.SubmeshCounts.Length;
            int start = 0;
            for (int i = 0; i < m.SubmeshCounts.Length; i++)
            {
                mesh.SetSubMesh(i, new SubMeshDescriptor(start, m.SubmeshCounts[i], MeshTopology.Triangles), Quiet);
                start += m.SubmeshCounts[i];
            }
            mesh.bounds = Huge;
            mesh.UploadMeshData(true);
            return mesh;
        }

        /// <summary>Uploads the volume's layers and noise (once; about 22 MB of textures with their mips).</summary>
        public void SetVolume(VolumeMessage v)
        {
            if (volDisc != null || v == null || volMat == null) return;
            var sw = Stopwatch.StartNew();
            volDisc = HalfTexture("PG galaxy volume: disc", v.DiscMips, v.Size);
            volYoung = HalfTexture("PG galaxy volume: young", v.YoungMips, v.Size);
            int n = VolumeMessage.NoiseSize;
            volNoise = new Texture3D(n, n, n, TextureFormat.R8, false)
            {
                name = "PG galaxy volume: noise", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear,
            };
            volNoise.SetPixelData(v.Noise, 0);
            volNoise.Apply(false, true);
            owned.Add(volNoise);
            volMat.SetTexture("_PGVolDisc", volDisc);
            volMat.SetTexture("_PGVolYoung", volYoung);
            volMat.SetTexture("_PGNoise", volNoise);
            volume = v;
            volTriangle = new Mesh { name = "PG galaxy volume triangle" };
            volTriangle.vertices = new[] { new Vector3(-1, -1, 0), new Vector3(3, -1, 0), new Vector3(-1, 3, 0) };
            volTriangle.triangles = new[] { 0, 1, 2 };
            volTriangle.bounds = Huge;
            volTriangle.UploadMeshData(true);
            owned.Add(volTriangle);
            Log.Info("Galaxy map: volume uploaded in " + sw.Elapsed.TotalMilliseconds.ToString("F1") + " ms (" + v.Size + " texels, " +
                     v.DiscMips.Length + " mips)");
        }

        private Texture2D HalfTexture(string name, ushort[][] mips, int size)
        {
            var t = new Texture2D(size, size, TextureFormat.RGBAHalf, true, true)
            {
                name = name, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear,
            };
            for (int mip = 0; mip < Math.Min(mips.Length, t.mipmapCount); mip++) t.SetPixelData(mips[mip], mip);
            t.Apply(false, true);
            owned.Add(t);
            return t;
        }

        /// <summary>
        /// The hole the volume leaves around the focus for the map's own stars and stand-ins (deep-sky plan step 5): at least
        /// 3 000 ly (inside the disc the local disc would otherwise wash out the sky) or the stand-ins' reach, shrinking to
        /// none for whole-galaxy views (12 000 to 30 000 ly wide).
        /// </summary>
        internal static double VolumeHoleRadiusLy(double viewWidthLy, Fades f)
        {
            double r = 3000;
            if (f.Coarse > 0.01) r = Math.Max(r, Math.Min(Math.Max(0.8 * viewWidthLy, 2048), 4096));
            if (f.Fine > 0.01) r = Math.Max(r, Math.Min(Math.Max(viewWidthLy, 512), 1536));
            double t = Math.Max(0, Math.Min(1, (viewWidthLy - 12000) / (30000 - 12000)));
            return r * (1 - t * t * (3 - 2 * t));
        }

        /// <summary>The volume's exposure: <paramref name="near"/> at 2 000 ly wide and less, 1 at 60 000 ly and more, log-smooth between.</summary>
        internal static double VolumeExposure(double viewWidthLy, double near)
        {
            double t = (Math.Log(Math.Max(viewWidthLy, 1)) - Math.Log(2000)) / (Math.Log(60000) - Math.Log(2000));
            t = Math.Max(0, Math.Min(1, t));
            t = t * t * (3 - 2 * t);
            return Math.Exp(Math.Log(near) * (1 - t));
        }

        /// <summary>The volume shader's values for a camera and view width, into <paramref name="mpb"/>.</summary>
        private void SetVolumeValues(MaterialPropertyBlock mpb, MapCameraSnapshot cam, double viewWidthLy, Fades f)
        {
            VolumeMessage v = volume;
            var (ex, ey, ez) = cam.Eye.Galactocentric(parameters);
            var (fx, fy, fz) = cam.Focus.Galactocentric(parameters);
            double hole = VolumeHoleRadiusLy(viewWidthLy, f);
            VolumeHoleLy = hole;
            mpb.Clear();
            mpb.SetVector("_PGEye", new Vector4((float)ex, (float)ey, (float)ez, 0));
            mpb.SetVector("_PGRight", new Vector4((float)(cam.Right.x * cam.TanHalfHorizontal), (float)(cam.Right.y * cam.TanHalfHorizontal),
                (float)(cam.Right.z * cam.TanHalfHorizontal), 0));
            mpb.SetVector("_PGUp", new Vector4((float)(cam.Up.x * cam.TanHalfVertical), (float)(cam.Up.y * cam.TanHalfVertical),
                (float)(cam.Up.z * cam.TanHalfVertical), 0));
            mpb.SetVector("_PGFwd", new Vector4((float)cam.Forward.x, (float)cam.Forward.y, (float)cam.Forward.z, 0));
            mpb.SetVector("_PGShape", new Vector4((float)v.HalfWidthLy, (float)v.DiscHeightLy, (float)v.YoungHeightLy, (float)v.DustHeightLy));
            mpb.SetVector("_PGBulge", new Vector4((float)v.BulgeRadiusLy, (float)v.BulgeHeightLy, (float)v.BulgeShare, (float)v.SlabHalfHeightLy));
            mpb.SetVector("_PGLook", new Vector4(MapSettings.VolumeSteps, (float)MapSettings.VolumeLaneDust, (float)MapSettings.VolumeDiffuseDust,
                (float)MapSettings.VolumeNoise));
            mpb.SetVector("_PGLook2", new Vector4(4000, 0, (float)(2 * v.HalfWidthLy / v.Size), v.DiscMips.Length - 1));
            mpb.SetVector("_PGHole", new Vector4((float)fx, (float)fy, (float)fz, (float)hole));
            float[] k = GalaxyVolumeData.LaneReddening;
            mpb.SetVector("_PGRedden", new Vector4(k[0], k[1], k[2], 0));
            double beta = GalaxyImageBaker.StretchSoftening;
            mpb.SetVector("_PGTone", new Vector4((float)(1 / beta), (float)(1 / Asinh(GalaxyImageBaker.StretchSaturation / beta)),
                (float)GalaxyImageBaker.ShoulderKnee, (float)GalaxyImageBaker.ColourSaturation));
            mpb.SetFloat("_PGFade", f.Image);
            mpb.SetFloat("_PGExposure", (float)VolumeExposure(viewWidthLy, MapSettings.VolumeNearExposure));
        }

        private void RecordVolume(CommandBuffer cb, MapCameraSnapshot cam, double viewWidthLy, Fades f)
        {
            SetVolumeValues(block, cam, viewWidthLy, f);
            // Half resolution, linear light; then upsampled, tone-mapped and added to the camera's target.
            cb.GetTemporaryRT(VolRtId, -2, -2, 0, FilterMode.Bilinear, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            cb.SetRenderTarget(VolRtId);
            cb.ClearRenderTarget(false, true, Color.clear);
            cb.DrawMesh(volTriangle, Matrix4x4.identity, volMat, 0, 0, block);
            cb.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
            cb.SetGlobalTexture(VolRtId, VolRtId);
            cb.DrawMesh(volTriangle, Matrix4x4.identity, volMat, 0, 1, block);
            cb.ReleaseTemporaryRT(VolRtId);
        }

        private static double Asinh(double x) => Math.Log(x + Math.Sqrt(x * x + 1));

        /// <summary>
        /// GPU time of the march (pass 0) for this view at a given target size, by wall clock around a blocking readback:
        /// <paramref name="repeats"/> marches into a <paramref name="width"/> × <paramref name="height"/> ARGBHalf target, minus
        /// the same with none. Dev only (deep-sky plan step 5's budget); null when the volume is not ready.
        /// </summary>
        internal Dictionary<string, object> BenchMarch(MapCameraSnapshot cam, double viewWidthLy, Fades f, int width, int height, int repeats)
        {
            if (volMat == null || volume == null || volTriangle == null) return null;
            var rt = new RenderTexture(width, height, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { name = "PG volume bench" };
            rt.Create();
            var probe = new Texture2D(1, 1, TextureFormat.RGBAHalf, false, true);
            var mpb = new MaterialPropertyBlock();
            SetVolumeValues(mpb, cam, viewWidthLy, f);
            double Run(int n)
            {
                var cb = new CommandBuffer { name = "PG volume bench" };
                cb.SetRenderTarget(rt);
                cb.ClearRenderTarget(false, true, Color.clear);
                for (int i = 0; i < n; i++) cb.DrawMesh(volTriangle, Matrix4x4.identity, volMat, 0, 0, mpb);
                var sw = Stopwatch.StartNew();
                Graphics.ExecuteCommandBuffer(cb);
                RenderTexture prev = RenderTexture.active;
                RenderTexture.active = rt;
                probe.ReadPixels(new Rect(0, 0, 1, 1), 0, 0, false); // waits for the GPU
                RenderTexture.active = prev;
                double ms = sw.Elapsed.TotalMilliseconds;
                cb.Release();
                return ms;
            }
            Run(1); // warm up
            var baseTimes = new List<double>();
            var runTimes = new List<double>();
            for (int k = 0; k < 5; k++)
            {
                baseTimes.Add(Run(0));
                runTimes.Add(Run(repeats));
            }
            baseTimes.Sort();
            runTimes.Sort();
            double perMarch = (runTimes[2] - baseTimes[2]) / Math.Max(1, repeats);
            UnityEngine.Object.Destroy(probe);
            rt.Release();
            UnityEngine.Object.Destroy(rt);
            return new Dictionary<string, object>
            {
                { "width", width }, { "height", height }, { "repeats", repeats }, { "steps", MapSettings.VolumeSteps },
                { "baseMs", baseTimes[2] }, { "runMs", runTimes[2] }, { "perMarchMs", perMarch },
            };
        }

        private static void Destroy(UnityEngine.Object o)
        {
            if (o != null) UnityEngine.Object.Destroy(o);
        }

        // ------------------------------------------------------------------ drawing

        /// <summary>Fades per tier, 0–1, from the view width (cross-fades between the tiers).</summary>
        public struct Fades
        {
            public float Image, Stars, DeepSky;
            /// <summary>Stand-in levels: coarse, fine.</summary>
            public float Coarse, Fine;

            public static Fades For(double viewWidthLy)
            {
                return new Fades
                {
                    Image = Smooth(2500, 10000, viewWidthLy),
                    // Stand-ins: the coarse level for wide views, the fine one closer in. Neither fades out for the real stars:
                    // the shader leaves a hole where those are (see Record).
                    Coarse = Smooth(900, 2500, viewWidthLy) * (1 - Smooth(8000, 20000, viewWidthLy)),
                    Fine = 1 - Smooth(1500, 3200, viewWidthLy),
                    Stars = 1 - Smooth(300, MapWorker.StarsMaxViewLy, viewWidthLy),
                    DeepSky = 1 - Smooth(2000, MapWorker.DeepSkyMaxViewLy, viewWidthLy),
                };
            }

            private static float Smooth(double a, double b, double x)
            {
                double t = Math.Max(0, Math.Min(1, (x - a) / (b - a)));
                return (float)(t * t * (3 - 2 * t));
            }
        }

        /// <summary>Exposure: the limiting magnitude grows with the camera distance, so the map stays a map at every zoom.</summary>
        public static float StarLimit(double distanceLy, double exposure) =>
            (float)(Math.Max(6.5, 6.5 + 5 * Math.Log10(Math.Max(distanceLy, 1e-3) / 10)) + exposure);

        public void Record(CommandBuffer cb, MapCameraSnapshot cam, Fades f, double exposure, double viewWidthLy)
        {
            cb.Clear();
            // The volume takes the image's place and its fade (owner, 2026-12-08: gone or very faint once the stars resolve,
            // as the image was): full from 10 000 ly wide, nothing below 2 500 ly.
            bool volumeOn = volMat != null && volume != null && volTriangle != null && MapSettings.Volume;
            VolumeFade = volumeOn ? f.Image : 0;
            VolumeDrawn = volumeOn && f.Image > 0.001f;
            if (VolumeDrawn) RecordVolume(cb, cam, viewWidthLy, f);
            else VolumeHoleLy = 0;
            if (!volumeOn && imageQuad != null && f.Image > 0.001f)
                for (int i = 0; i < SliceHeights.Length; i++)
                {
                    block.Clear();
                    block.SetFloat("_PGFade", f.Image * SliceWeights[i]);
                    cb.DrawMesh(imageQuad, Offset(cam, galacticOrigin, SliceHeights[i]), imageMat, 0, 0, block);
                }
            float limit = StarLimit(cam.DistanceLy, exposure);
            // The star whose system is drawn: its sector-mesh sprite is hidden (its float position can be a fraction of an
            // AU off at system scale), and the system view draws it at the batch origin instead.
            Vector4 hide = Vector4.zero;
            float systemFade = System != null ? System.FadeFor(cam.ViewWidthLy) : 0;
            if (systemFade > 0.001f)
            {
                var (hx, hy, hz) = cam.Eye.DeltaTo(System.StarPosition, parameters);
                hide = new Vector4((float)hx, (float)hy, (float)hz, 0.01f);
            }
            // The hole: where the real stars are, the stand-ins give way to them over the outer 15 % of the radius.
            Vector4 hole = Vector4.zero;
            if (holeRadius > 0 && f.Stars > 0.001f)
            {
                var (hx, hy, hz) = cam.Eye.DeltaTo(holeCentre, parameters);
                hole = new Vector4((float)hx, (float)hy, (float)hz, (float)holeRadius);
            }
            for (int level = 0; level < 2; level++)
            {
                float fade = level == 0 ? f.Coarse : f.Fine;
                if (fade < 0.001f) continue;
                block.Clear();
                block.SetFloat("_PGFade", fade);
                block.SetFloat("_PGPointGain", PointGain[level]);
                block.SetVector("_PGHole", hole);
                block.SetFloat("_PGHoleMode", 1);
                foreach (Batch b in clouds.Values)
                    if (b.Level == level && b.Mesh != null) cb.DrawMesh(b.Mesh, Offset(cam, Corner(b.Origin), 0), pointMat, 0, 0, block);
            }
            if (f.DeepSky > 0.001f)
            {
                block.Clear();
                block.SetFloat("_PGFade", f.DeepSky);
                foreach (Batch b in layers[MapLayer.DeepSky])
                {
                    Matrix4x4 at = Offset(cam, Corner(b.Origin), 0);
                    cb.DrawMesh(b.Mesh, at, dustMat, 1, 0, block);
                    cb.DrawMesh(b.Mesh, at, spriteMat, 0, 0, block);
                }
            }
            if (globulars.Mesh != null)
            {
                block.Clear();
                block.SetFloat("_PGFade", 1);
                cb.DrawMesh(globulars.Mesh, Offset(cam, Corner(globulars.Origin), 0), spriteMat, 0, 0, block);
            }
            if (f.Stars > 0.001f && stars.Count > 0)
            {
                block.Clear();
                block.SetFloat("_PGFade", f.Stars);
                block.SetFloat("_PGLimit", limit);
                block.SetVector("_PGHole", hole);
                block.SetFloat("_PGHoleMode", 2);
                block.SetVector("_PGHide", hide);
                foreach (Batch b in stars.Values) cb.DrawMesh(b.Mesh, Offset(cam, Corner(b.Origin), 0), starMat, 0, 0, block);
            }
            if (homeStar != null && !(System != null && System.IsHome && systemFade > 0.001f))
            {
                block.Clear();
                block.SetFloat("_PGFade", 1);
                block.SetFloat("_PGLimit", limit);
                cb.DrawMesh(homeStar, Offset(cam, homeStarAt, 0), starMat, 0, 0, block);
            }
            if (constellations != null && ShowConstellations)
            {
                block.Clear();
                block.SetFloat("_PGFade", 0.9f);
                block.SetColor("_Color", ConstellationColor);
                cb.DrawMesh(constellations, Offset(cam, Corner(constellationOrigin), 0), lineMat, 0, 0, block);
            }
            if (systemFade > 0.001f)
            {
                // KSP's own orbit-line gradient and the player's fade settings, so the lines fade as stock's do.
                Material stockLines = MapView.OrbitLinesMaterial;
                Texture gradient = stockLines != null ? stockLines.mainTexture : null;
                float direction = GameSettings.ORBIT_FADE_DIRECTION_INV ? -1f : 1f;
                System.Record(cb, cam, systemFade, orbitMat, planetMat, ringMat, systemStarMat, block, gradient, GameSettings.ORBIT_FADE_STRENGTH, direction);
            }
            if (route != null)
            {
                block.Clear();
                block.SetFloat("_PGFade", 0.8f);
                block.SetColor("_Color", RouteColor);
                cb.DrawMesh(route, Offset(cam, routeOrigin, 0), lineMat, 0, 0, block);
            }
        }

        private GalaxyPosition Corner(SectorCoord s) => new GalaxyPosition(s, 0, 0, 0);

        /// <summary>The batch's translation from the camera, in double, then to float.</summary>
        private Matrix4x4 Offset(MapCameraSnapshot cam, GalaxyPosition corner, float dz)
        {
            var (x, y, z) = cam.Eye.DeltaTo(corner, parameters);
            return Matrix4x4.Translate(new Vector3((float)x, (float)y, (float)(z + dz)));
        }

        public void Dispose()
        {
            foreach (Batch b in stars.Values) Destroy(b.Mesh);
            stars.Clear();
            foreach (Batch b in clouds.Values) Destroy(b.Mesh);
            clouds.Clear();
            foreach (List<Batch> l in layers.Values) { foreach (Batch b in l) Destroy(b.Mesh); l.Clear(); }
            foreach (List<Batch> l in incoming.Values) { foreach (Batch b in l) Destroy(b.Mesh); l.Clear(); }
            Destroy(globulars.Mesh);
            globulars = default;
            Destroy(route);
            route = null;
            Destroy(homeStar);
            Destroy(constellations);
            homeStar = constellations = null;
            System?.Dispose();
            System = null;
            foreach (UnityEngine.Object o in owned) Destroy(o);
            owned.Clear();
            uploads.Clear();
            imageTex = null;
            imageQuad = null;
        }
    }
}
