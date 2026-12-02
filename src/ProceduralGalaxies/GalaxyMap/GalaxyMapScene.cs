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
        private readonly Material starMat, pointMat, spriteMat, dustMat, imageMat, lineMat;
        private readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
        private Texture2D imageTex;
        private Mesh imageQuad;
        private Batch globulars;
        private readonly Dictionary<long, Batch> stars = new Dictionary<long, Batch>();
        /// <summary>Stand-in blocks by key; the mesh is null for a block with no points.</summary>
        private readonly Dictionary<long, Batch> clouds = new Dictionary<long, Batch>();
        private GalaxyPosition holeCentre;
        private double holeRadius;
        private readonly Dictionary<MapLayer, List<Batch>> layers = new Dictionary<MapLayer, List<Batch>>();
        private readonly Dictionary<MapLayer, List<Batch>> incoming = new Dictionary<MapLayer, List<Batch>>();
        private readonly Queue<object> uploads = new Queue<object>();
        private readonly GalaxyPosition galacticOrigin = new GalaxyPosition(new SectorCoord(0, 0, 0), 0, 0, 0);

        public double LastUploadMs, MaxUploadMs, MaxSingleMeshMs;
        public int ChunkCount => stars.Count;
        public long StarCount;
        public bool ImageReady => imageTex != null;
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
            foreach (MapLayer l in new[] { MapLayer.DeepSky })
            {
                layers[l] = new List<Batch>();
                incoming[l] = new List<Batch>();
            }
        }

        public static bool ShadersReady() =>
            ShaderLibrary.IsSupported("ProceduralGalaxies/MapStars") && ShaderLibrary.IsSupported("ProceduralGalaxies/MapSprites") &&
            ShaderLibrary.IsSupported("ProceduralGalaxies/MapImage") && ShaderLibrary.IsSupported("ProceduralGalaxies/MapLines");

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

        public void Record(CommandBuffer cb, MapCameraSnapshot cam, Fades f, double exposure)
        {
            cb.Clear();
            if (imageQuad != null && f.Image > 0.001f)
                for (int i = 0; i < SliceHeights.Length; i++)
                {
                    block.Clear();
                    block.SetFloat("_PGFade", f.Image * SliceWeights[i]);
                    cb.DrawMesh(imageQuad, Offset(cam, galacticOrigin, SliceHeights[i]), imageMat, 0, 0, block);
                }
            float limit = StarLimit(cam.DistanceLy, exposure);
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
                foreach (Batch b in stars.Values) cb.DrawMesh(b.Mesh, Offset(cam, Corner(b.Origin), 0), starMat, 0, 0, block);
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
            foreach (UnityEngine.Object o in owned) Destroy(o);
            owned.Clear();
            uploads.Clear();
            imageTex = null;
            imageQuad = null;
        }
    }
}
