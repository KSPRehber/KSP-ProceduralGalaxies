#if PG_AGENT_BRIDGE
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Threading.Tasks;
using KSP.UI;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.MapData;
using ProceduralGalaxies.Core.Model;
using UnityEngine;
using UnityEngine.Profiling;

namespace ProceduralGalaxies.Dev
{
    /// <summary>
    /// P5 step 0 probes (docs/p5-plan.md; research 18 §8, 19 §8, 20 §7): cameras, canvases, the stock sky cube, test
    /// star quads, Mono timings, terrain materials and a throwaway map-host camera. Dev only. Everything it changes is
    /// restorable through the same route.
    /// </summary>
    internal static class P5Probe
    {
        internal static object Dispatch(string method, string path, IDictionary<string, object> body)
        {
            switch (method + " " + path)
            {
                case "GET /p5/cameras": return Cameras();
                case "GET /p5/sky": return Sky();
                case "POST /p5/sky-markers": Markers.Clear(); return new Dictionary<string, object> { { "ok", true }, { "markers", "cleared" } };
                case "POST /p5/sky-swap": return SkySwap(body);
                case "POST /p5/sky-quads": return SkyQuads(body);
                case "GET /p5/frametime": return FrameSampler.Report();
                case "GET /p5/material-count": return MaterialCount();
                case "POST /p5/shader-test": return ShaderTest(body);
                case "POST /p5/sky-pixels": return SkyPixels(body);
                case "GET /p5/sky-status": return Rendering.SkyRenderer.Status();
                case "POST /p5/sky-rebuild": Rendering.SkyRenderer.Rebuild(); return Rendering.SkyRenderer.Status();
                case "POST /p5/sky-settings":
                    if (Str(body, "enabled") != null) Rendering.SkySettings.Enabled = Str(body, "enabled") == "true";
                    if (Str(body, "constellations") != null) Rendering.SkySettings.Constellations = Str(body, "constellations") == "true";
                    if (Str(body, "stockBackground") != null) Rendering.SkySettings.StockBackground = Str(body, "stockBackground") == "true";
                    // The renderer builds every sky again on its next frame when this changes.
                    if (Str(body, "nebulae") != null) Rendering.SkySettings.Nebulae = Str(body, "nebulae") == "true";
                    return Rendering.SkyRenderer.Status();
                case "POST /p5/planetarium-camera":
                    PlanetariumCamera pc = PlanetariumCamera.fetch;
                    if (pc == null) return Refuse("No planetarium camera here.");
                    pc.camHdg = (float)(Num(body, "heading", pc.camHdg * 180 / Math.PI) * Math.PI / 180);
                    pc.camPitch = Mathf.Clamp((float)(Num(body, "pitch", pc.camPitch * 180 / Math.PI) * Math.PI / 180), pc.minPitch, pc.maxPitch);
                    return new Dictionary<string, object> { { "ok", true }, { "heading", pc.camHdg * 180 / Math.PI }, { "pitch", pc.camPitch * 180 / Math.PI } };
                case "POST /p5/terrain-quality":
                    // As the settings screen's Apply does: set the value, then fire the event stock listens to in SETTINGS.
                    int q = (int)Num(body, "quality", GameSettings.TERRAIN_SHADER_QUALITY);
                    GameSettings.TERRAIN_SHADER_QUALITY = q;
                    GameEvents.OnGameSettingsApplied.Fire();
                    return new Dictionary<string, object> { { "ok", true }, { "quality", GameSettings.TERRAIN_SHADER_QUALITY }, { "scene", HighLogic.LoadedScene.ToString() } };
                case "POST /p5/mono-timing": return MonoTiming(body);
                case "POST /p5/pqs-material": return PqsMaterial(body);
                case "POST /p5/flight-camera": return FlightCam(body);
                case "POST /p5/map-host": return MapHost(body);
                case "GET /p5/map-host": return MapHostState();
                default: return null;
            }
        }

        // ------------------------------------------------------------------ A1, B1: cameras and canvases

        private static object Cameras()
        {
            var cams = new List<object>();
            foreach (Camera c in Camera.allCameras) cams.Add(CameraInfo(c));
            var disabled = new List<object>();
            foreach (Camera c in Resources.FindObjectsOfTypeAll<Camera>())
                if (c != null && c.gameObject.scene.IsValid() && !c.isActiveAndEnabled) disabled.Add(c.name + " (" + Root(c.transform) + ")");
            var sky = new List<object>();
            foreach (Renderer r in UnityEngine.Object.FindObjectsOfType<Renderer>())
                if (r.gameObject.layer == 18)
                    sky.Add(r.name + " [" + Root(r.transform) + "] enabled " + r.enabled + ", " + (r.sharedMaterial != null ? r.sharedMaterial.shader.name + " q" + r.sharedMaterial.renderQueue : "no material"));
            var canvases = new List<object>();
            foreach (Canvas cv in UnityEngine.Object.FindObjectsOfType<Canvas>())
                if (cv.isRootCanvas)
                    canvases.Add(cv.name + " mode " + cv.renderMode + " order " + cv.sortingOrder + " camera " + (cv.worldCamera != null ? cv.worldCamera.name : "-") +
                                 " enabled " + cv.enabled);
            return new Dictionary<string, object>
            {
                { "ok", true }, { "scene", HighLogic.LoadedScene.ToString() }, { "mapView", MapView.MapIsEnabled },
                { "cameras", cams }, { "inactiveCameras", disabled }, { "layer18", sky }, { "canvases", canvases },
                { "uiCamera", UIMasterController.Instance != null && UIMasterController.Instance.uiCamera != null ? UIMasterController.Instance.uiCamera.name + " depth " + UIMasterController.Instance.uiCamera.depth : null },
            };
        }

        private static Dictionary<string, object> CameraInfo(Camera c)
        {
            var comps = new List<string>();
            foreach (Component k in c.GetComponents<Component>()) if (k != null) comps.Add(k.GetType().Name);
            return new Dictionary<string, object>
            {
                { "name", c.name }, { "root", Root(c.transform) }, { "depth", c.depth }, { "clear", c.clearFlags.ToString() },
                { "mask", "0x" + c.cullingMask.ToString("X8") }, { "near", c.nearClipPlane }, { "far", c.farClipPlane }, { "fov", c.fieldOfView },
                { "hdr", c.allowHDR }, { "msaa", c.allowMSAA }, { "target", c.targetTexture != null ? c.targetTexture.name : null },
                { "pos", V(c.transform.position) }, { "components", string.Join(",", comps) },
            };
        }

        // ------------------------------------------------------------------ A2, A3, A6: the stock sky cube

        private static object Sky()
        {
            GalaxyCubeControl g = GalaxyCubeControl.Instance;
            if (g == null) return Refuse("No GalaxyCubeControl in this scene.");
            Transform cube = g.transform;
            var d = new Dictionary<string, object>
            {
                { "ok", true }, { "scene", HighLogic.LoadedScene.ToString() }, { "cube", cube.name }, { "active", cube.gameObject.activeInHierarchy },
                { "scale", V(cube.lossyScale) }, { "rotation", Q(cube.rotation) }, { "up", V(cube.up) },
                { "tgt", g.tgt != null ? g.tgt.name : null },
                { "maxGalaxyColor", C(g.maxGalaxyColor) }, { "minGalaxyColor", C(g.minGalaxyColor) },
                { "atmosFadeLimit", g.atmosFadeLimit }, { "glareFadeLimit", g.glareFadeLimit }, { "daytimeFadeLimit", g.daytimeFadeLimit },
                { "atmosFade", Priv(g, "atmosFade") }, { "dayTimeFade", Priv(g, "dayTimeFade") }, { "glareFade", Priv(g, "glareFade") },
                { "totalFade", Priv(g, "totalFade") }, { "lineOfSightToSun", Priv(g, "lineOfSightToSun") },
                { "sunRef", g.sunRef != null && g.sunRef.sun != null ? g.sunRef.sun.bodyName : null },
            };
            // Fade readback: the colour stock wrote into the faces' property blocks this frame.
            if (Priv(g, "cubeRenderers") is Renderer[] faces && faces.Length > 0 && faces[0] != null)
            {
                var mpb = new MaterialPropertyBlock();
                faces[0].GetPropertyBlock(mpb);
                d["faceColor"] = C(mpb.GetColor("_Color"));
                var names = new List<string>();
                foreach (Renderer r in faces) if (r != null) names.Add(r.name + ":" + (r.sharedMaterial != null ? r.sharedMaterial.name + "/" + r.sharedMaterial.shader.name : "-"));
                d["faces"] = names;
            }
            // Frame check: inertial basis vectors through the cube versus Planetarium.Zup.
            var frame = new Dictionary<string, object>();
            Vector3d[] basis = { new Vector3d(1, 0, 0), new Vector3d(0, 1, 0), new Vector3d(0, 0, 1) };
            string[] axis = { "x", "y", "z" };
            for (int i = 0; i < 3; i++)
            {
                Vector3d c = basis[i];
                Vector3 viaCube = cube.rotation * new Vector3((float)c.x, (float)c.z, (float)c.y);
                Vector3d l2w = Planetarium.Zup.LocalToWorld(c);
                Vector3d w2l = Planetarium.Zup.WorldToLocal(c);
                frame[axis[i]] = new Dictionary<string, object>
                {
                    { "cube", V(viaCube) },
                    { "angleToLocalToWorldXzy", Vector3.Angle(viaCube, new Vector3((float)l2w.x, (float)l2w.z, (float)l2w.y)) },
                    { "angleToWorldToLocalXzy", Vector3.Angle(viaCube, new Vector3((float)w2l.x, (float)w2l.z, (float)w2l.y)) },
                };
            }
            d["frame"] = frame;
            // Marker check (A2): each body's direction is stored once in cube-local space, as a star mesh under the cube
            // would store it; it must stay on the body through time warp and frame switches (only the body's own motion moves it).
            Camera cam = ScaledCamera.Instance != null ? ScaledCamera.Instance.galaxyCamera : null;
            Transform eye = FlightGlobals.ActiveVessel != null && HighLogic.LoadedSceneIsFlight && !MapView.MapIsEnabled ? FlightGlobals.ActiveVessel.transform : null;
            if (eye != null)
            {
                var bodies = new Dictionary<string, object>();
                foreach (CelestialBody b in FlightGlobals.Bodies)
                {
                    if (b == null || b == FlightGlobals.ActiveVessel.mainBody || b.bodyName.StartsWith("PGSlot", StringComparison.Ordinal)) continue;
                    Vector3 world = ((Vector3)(b.position - (Vector3d)eye.position)).normalized;
                    if (!Markers.TryGetValue(b.bodyName, out Vector3 local)) Markers[b.bodyName] = local = Quaternion.Inverse(cube.rotation) * world;
                    bodies[b.bodyName] = Math.Round(Vector3.Angle(cube.rotation * local, world), 5);
                }
                d["markerDriftDeg"] = bodies;
                CelestialBody star = Sun.Instance != null ? Sun.Instance.sun : null;
                if (star != null)
                {
                    Vector3d up = (eye.position - (Vector3)FlightGlobals.ActiveVessel.mainBody.position).normalized;
                    Vector3d toStar = (star.position - (Vector3d)eye.position).normalized;
                    d["sunElevationDeg"] = 90 - Vector3d.Angle(up, toStar);
                    d["sceneStar"] = star.bodyName;
                }
                d["inverseRotation"] = FlightGlobals.ActiveVessel.mainBody.inverseRotation;
                d["ut"] = Planetarium.GetUniversalTime();
            }
            if (cam != null) d["galaxyCamera"] = CameraInfo(cam);
            return d;
        }

        private static readonly Dictionary<string, Vector3> Markers = new Dictionary<string, Vector3>();

        // ------------------------------------------------------------------ A4: swap the cube's face materials

        private static Material[] savedFaces;
        private static Material swapMaterial;

        private static object SkySwap(IDictionary<string, object> body)
        {
            GalaxyCubeControl g = GalaxyCubeControl.Instance;
            if (g == null || !(Priv(g, "cubeRenderers") is Renderer[] faces)) return Refuse("No sky cube here.");
            bool on = Str(body, "on") == "true";
            if (on && savedFaces == null)
            {
                savedFaces = new Material[faces.Length];
                swapMaterial = new Material(faces[0].sharedMaterial) { name = "PG probe sky" };
                var black = new Texture2D(4, 4, TextureFormat.RGB24, false) { name = "PG probe black" };
                var px = new Color32[16];
                for (int i = 0; i < px.Length; i++) px[i] = new Color32(12, 10, 24, 255);
                black.SetPixels32(px);
                black.Apply(false, true);
                swapMaterial.mainTexture = black;
                for (int i = 0; i < faces.Length; i++)
                {
                    savedFaces[i] = faces[i].sharedMaterial;
                    faces[i].sharedMaterial = swapMaterial;
                }
            }
            else if (!on && savedFaces != null)
            {
                for (int i = 0; i < faces.Length && i < savedFaces.Length; i++) faces[i].sharedMaterial = savedFaces[i];
                savedFaces = null;
                if (swapMaterial != null) { UnityEngine.Object.Destroy(swapMaterial.mainTexture); UnityEngine.Object.Destroy(swapMaterial); }
                swapMaterial = null;
            }
            if (Str(body, "unload") == "true") Resources.UnloadUnusedAssets();
            return new Dictionary<string, object> { { "ok", true }, { "swapped", savedFaces != null }, { "galaxyTextures", GalaxyTextures() } };
        }

        private static List<object> GalaxyTextures()
        {
            var list = new List<object>();
            foreach (Texture2D t in Resources.FindObjectsOfTypeAll<Texture2D>())
                if (t != null && t.name.IndexOf("Galaxy", StringComparison.OrdinalIgnoreCase) >= 0)
                    list.Add(t.name + " " + t.width + "x" + t.height + " " + t.format + " " + (Profiler.GetRuntimeMemorySizeLong(t) / 1048576.0).ToString("F1", CultureInfo.InvariantCulture) + " MiB");
            return list;
        }

        // ------------------------------------------------------------------ A5, C6: test star quads in the sky

        private static GameObject quads;

        private static object SkyQuads(IDictionary<string, object> body)
        {
            GalaxyCubeControl g = GalaxyCubeControl.Instance;
            if (g == null) return Refuse("No sky cube here.");
            if (quads != null) { UnityEngine.Object.Destroy(quads.GetComponent<MeshFilter>().sharedMesh); UnityEngine.Object.Destroy(quads); quads = null; }
            int n = (int)Num(body, "count", 0);
            float px = (float)Num(body, "pixels", 2);
            if (n <= 0) return new Dictionary<string, object> { { "ok", true }, { "quads", 0 } };
            Shader shader = Shader.Find("Legacy Shaders/Particles/Additive");
            if (shader == null) return Refuse("Shader 'Legacy Shaders/Particles/Additive' not found.");
            var rng = new System.Random(1701);
            var verts = new Vector3[n * 4];
            var cols = new Color32[n * 4];
            var uv = new Vector2[n * 4];
            var idx = new int[n * 6];
            float half = (float)(4 * Math.Tan(px * Math.PI / 180.0 / 1080.0 * 60.0 / 2)); // about px pixels at 60° FOV, 1080 lines
            for (int i = 0; i < n; i++)
            {
                Vector3 dir;
                do dir = new Vector3((float)(rng.NextDouble() * 2 - 1), (float)(rng.NextDouble() * 2 - 1), (float)(rng.NextDouble() * 2 - 1)); while (dir.sqrMagnitude > 1 || dir.sqrMagnitude < 1e-4);
                dir.Normalize();
                Vector3 u = Vector3.Cross(dir, Mathf.Abs(dir.y) < 0.9f ? Vector3.up : Vector3.right).normalized * half;
                Vector3 v = Vector3.Cross(dir, u).normalized * half;
                Vector3 c = dir * 4f;
                verts[i * 4] = c - u - v; verts[i * 4 + 1] = c - u + v; verts[i * 4 + 2] = c + u + v; verts[i * 4 + 3] = c + u - v;
                byte b = (byte)(80 + rng.Next(175));
                for (int k = 0; k < 4; k++) cols[i * 4 + k] = new Color32(b, b, (byte)Math.Min(255, b + 30), 255);
                uv[i * 4] = new Vector2(0, 0); uv[i * 4 + 1] = new Vector2(0, 1); uv[i * 4 + 2] = new Vector2(1, 1); uv[i * 4 + 3] = new Vector2(1, 0);
                idx[i * 6] = i * 4; idx[i * 6 + 1] = i * 4 + 1; idx[i * 6 + 2] = i * 4 + 2; idx[i * 6 + 3] = i * 4; idx[i * 6 + 4] = i * 4 + 2; idx[i * 6 + 5] = i * 4 + 3;
            }
            var mesh = new Mesh { name = "PG probe stars", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.vertices = verts; mesh.colors32 = cols; mesh.uv = uv; mesh.triangles = idx;
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 10);
            mesh.UploadMeshData(true);
            quads = new GameObject("PGProbeStars") { layer = 18 };
            quads.transform.SetParent(g.transform, false);
            quads.transform.localScale = Vector3.one / Mathf.Max(1e-3f, g.transform.lossyScale.x);
            quads.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = quads.AddComponent<MeshRenderer>();
            var tex = new Texture2D(8, 8, TextureFormat.RGBA32, false);
            var p = new Color32[64];
            for (int y = 0; y < 8; y++) for (int x = 0; x < 8; x++)
            {
                float r = Mathf.Clamp01(1 - new Vector2(x - 3.5f, y - 3.5f).magnitude / 4f);
                byte a = (byte)(255 * r * r);
                p[y * 8 + x] = new Color32(a, a, a, a);
            }
            tex.SetPixels32(p); tex.Apply(false, true);
            mr.sharedMaterial = new Material(shader) { mainTexture = tex, renderQueue = 3000 };
            mr.sharedMaterial.SetColor("_TintColor", new Color(0.5f, 0.5f, 0.5f, 0.5f));
            return new Dictionary<string, object> { { "ok", true }, { "quads", n }, { "halfSize", half } };
        }

        // ------------------------------------------------------------------ C1, C3, C4, C5: Mono timings

        private static Task<object> timing;

        private static object MonoTiming(IDictionary<string, object> body)
        {
            if (Str(body, "result") == "true")
                return timing == null ? Refuse("No timing run.") : timing.IsCompleted ? timing.Result : new Dictionary<string, object> { { "ok", true }, { "running", true } };
            var d = new Dictionary<string, object>
            {
                { "ok", true }, { "colorSpace", QualitySettings.activeColorSpace.ToString() }, { "copyTextureSupport", SystemInfo.copyTextureSupport.ToString() },
                { "graphicsDevice", SystemInfo.graphicsDeviceType + " " + SystemInfo.graphicsDeviceVersion }, { "shaderLevel", SystemInfo.graphicsShaderLevel },
                { "upload", UploadTiming() },
            };
            GalaxyScenario sc = GalaxyScenario.Instance;
            if (sc == null || !sc.IsInitialized) { d["query"] = "no galaxy in this save"; return d; }
            double[] radii = { Num(body, "radius", 256), Num(body, "radius2", 512) };
            double mag = Num(body, "mag", 6.5);
            ulong seed = sc.Seed;
            int density = sc.DensityPerMille;
            timing = Task.Run<object>(() =>
            {
                var parameters = new GalaxyParameters(densityPerMille: density);
                var gen = new SectorGenerator(seed, parameters);
                var origin = GalaxyPosition.CentreOf(new SectorCoord(420, 0, 0), parameters);
                var runs = new List<object>();
                foreach (double radius in radii)
                {
                    int h = (int)Math.Ceiling(radius / parameters.SectorSizeLy);
                    var sectors = new List<SectorCoord>();
                    for (int x = -h; x <= h; x++) for (int y = -h; y <= h; y++) for (int z = -h; z <= h; z++) sectors.Add(new SectorCoord(420 + x, y, z));
                    var query = new VisibleStarQuery(gen, maxCachedSectors: sectors.Count + 16);
                    var request = new VisibleStarRequest(origin, sectors, mag, 100000);
                    for (int pass = 0; pass < 2; pass++)
                    {
                        int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
                        long mem0 = GC.GetTotalMemory(false);
                        var sw = Stopwatch.StartNew();
                        VisibleStarList list = query.Run(request);
                        runs.Add(new Dictionary<string, object>
                        {
                            { "radiusLy", radius }, { "sectors", sectors.Count }, { "pass", pass == 0 ? "cold" : "warm" }, { "ms", sw.Elapsed.TotalMilliseconds },
                            { "stars", list.Stars.Count }, { "tested", list.StarsTested }, { "usPerStar", list.StarsTested > 0 ? sw.Elapsed.TotalMilliseconds * 1000 / list.StarsTested : 0 },
                            { "gc", (GC.CollectionCount(0) - g0) + "/" + (GC.CollectionCount(1) - g1) + "/" + (GC.CollectionCount(2) - g2) },
                            { "allocMB", (GC.GetTotalMemory(false) - mem0) / 1048576.0 },
                        });
                    }
                }
                return new Dictionary<string, object> { { "ok", true }, { "runs", runs } };
            });
            d["query"] = "started; POST again with result=true";
            return d;
        }

        /// <summary>Times one 2048² BC1 face with mips: LoadRawTextureData + Apply, then a copy into a cubemap face.</summary>
        private static Dictionary<string, object> UploadTiming()
        {
            var r = new Dictionary<string, object>();
            int size = 2048, bytes = 0;
            for (int w = size; w >= 1; w /= 2) bytes += Math.Max(1, w / 4) * Math.Max(1, w / 4) * 8;
            var data = new byte[bytes];
            new System.Random(7).NextBytes(data);
            var sw = Stopwatch.StartNew();
            var tex = new Texture2D(size, size, TextureFormat.DXT1, true);
            tex.LoadRawTextureData(data);
            tex.Apply(false, false);
            r["faceUploadMs"] = sw.Elapsed.TotalMilliseconds;
            r["faceBytes"] = bytes;
            try
            {
                var cube = new Cubemap(size, TextureFormat.DXT1, true);
                sw.Restart();
                for (int mip = 0; mip < tex.mipmapCount; mip++) Graphics.CopyTexture(tex, 0, mip, cube, 0, mip);
                r["copyToCubeFaceMs"] = sw.Elapsed.TotalMilliseconds;
                r["cubeMips"] = cube.mipmapCount;
                UnityEngine.Object.Destroy(cube);
            }
            catch (Exception e) { r["copyToCubeFace"] = "failed: " + e.Message; }
            r["cubemapSetPixelData"] = Array.Exists(typeof(Cubemap).GetMethods(), m => m.Name == "SetPixelData");
            UnityEngine.Object.Destroy(tex);
            return r;
        }

        // ------------------------------------------------------------------ D (G1-G4): terrain materials

        private sealed class SavedPqs
        {
            public Material Low, Medium, High, Ultra, Fallback, Surface;
            public readonly List<UnityEngine.Object> Ours = new List<UnityEngine.Object>();
        }

        private static readonly Dictionary<PQS, SavedPqs> savedPqs = new Dictionary<PQS, SavedPqs>();

        private static readonly string[] Floats =
            { "_lowStart", "_lowEnd", "_highStart", "_highEnd", "_saturation", "_contrast", "_albedoBrightness", "_PlanetOpacity", "_globalDensity", "_steepPower", "_steepTexStart", "_steepTexEnd", "_groundTexStart", "_groundTexEnd" };

        private static readonly string[] Textures = { "_lowTex", "_midTex", "_highTex", "_steepTex", "_midBumpMap", "_steepBumpMap", "_fogColorRamp" };

        private static object PqsMaterial(IDictionary<string, object> body)
        {
            Pool.PoolSlot slot = int.TryParse(Str(body, "slot"), out int s) ? Pool.PoolRegistry.Get(s) : null;
            CelestialBody cb = slot != null ? slot.Body : FlightGlobals.GetBodyByName(Str(body, "body") ?? "");
            PQS pqs = cb != null ? cb.pqsController : null;
            if (pqs == null) return Refuse("Give slot (a solid pool slot) or body (a stock body with terrain).");
            var changes = new List<string>();

            if (Str(body, "restore") == "true" && savedPqs.TryGetValue(pqs, out SavedPqs back))
            {
                Material ours = pqs.surfaceMaterial;
                pqs.lowQualitySurfaceMaterial = back.Low; pqs.mediumQualitySurfaceMaterial = back.Medium; pqs.highQualitySurfaceMaterial = back.High;
                pqs.ultraQualitySurfaceMaterial = back.Ultra; pqs.fallbackMaterial = back.Fallback;
                pqs.ApplyTerrainShaderSettings();
                if (ours != null && ours != pqs.surfaceMaterial) UnityEngine.Object.Destroy(ours);
                foreach (UnityEngine.Object o in back.Ours) if (o != null) UnityEngine.Object.Destroy(o);
                savedPqs.Remove(pqs);
                pqs.RebuildSphere();
                changes.Add("restored");
            }

            string donor = Str(body, "donor");
            if (donor != null)
            {
                PQS d = FlightGlobals.GetBodyByName(donor)?.pqsController;
                if (d == null) return Refuse("No stock body '" + donor + "' with terrain.");
                if (!savedPqs.TryGetValue(pqs, out SavedPqs keep))
                    savedPqs[pqs] = keep = new SavedPqs
                    {
                        Low = pqs.lowQualitySurfaceMaterial, Medium = pqs.mediumQualitySurfaceMaterial, High = pqs.highQualitySurfaceMaterial,
                        Ultra = pqs.ultraQualitySurfaceMaterial, Fallback = pqs.fallbackMaterial, Surface = pqs.surfaceMaterial,
                    };
                Material bands = pqs.surfaceMaterial;
                Material Copy(Material m)
                {
                    if (m == null) return null;
                    var c = new Material(m) { name = m.name + " (PG " + cb.bodyName + ")" };
                    c.CopyKeywordsFrom(m);
                    if (Str(body, "keepBands") != "false" && bands != null)
                        foreach (string f in new[] { "_lowStart", "_lowEnd", "_highStart", "_highEnd" })
                            if (c.HasProperty(f) && bands.HasProperty(f)) c.SetFloat(f, bands.GetFloat(f));
                    keep.Ours.Add(c);
                    return c;
                }
                Material old = pqs.surfaceMaterial;
                pqs.lowQualitySurfaceMaterial = Copy(d.lowQualitySurfaceMaterial);
                pqs.mediumQualitySurfaceMaterial = Copy(d.mediumQualitySurfaceMaterial);
                pqs.highQualitySurfaceMaterial = Copy(d.highQualitySurfaceMaterial);
                pqs.ultraQualitySurfaceMaterial = Copy(d.ultraQualitySurfaceMaterial);
                pqs.fallbackMaterial = Copy(d.fallbackMaterial);
                pqs.ApplyTerrainShaderSettings();
                if (old != null && old != keep.Surface && old != pqs.surfaceMaterial) UnityEngine.Object.Destroy(old);
                pqs.RebuildSphere();
                changes.Add("donor " + donor);
            }

            Material sm = pqs.surfaceMaterial;
            if (sm != null)
            {
                string aerial = Str(body, "aerial");
                if (aerial == "on") { sm.DisableKeyword("AERIAL_OFF"); sm.EnableKeyword("AERIAL_ON"); changes.Add("AERIAL_ON"); }
                else if (aerial == "off") { sm.DisableKeyword("AERIAL_ON"); sm.EnableKeyword("AERIAL_OFF"); changes.Add("AERIAL_OFF"); }
                string fill = Str(body, "fill");
                if (fill == "grey" || fill == "white")
                {
                    byte v = fill == "grey" ? (byte)128 : (byte)255;
                    var t = new Texture2D(4, 4, TextureFormat.RGB24, true) { name = "PG probe " + fill };
                    var px = new Color32[16];
                    for (int i = 0; i < px.Length; i++) px[i] = new Color32(v, v, v, 255);
                    t.SetPixels32(px); t.Apply(true, false);
                    foreach (string p in new[] { "_lowTex", "_midTex", "_highTex", "_steepTex" }) if (sm.HasProperty(p)) sm.SetTexture(p, t);
                    changes.Add("detail textures " + fill);
                }
                string fog = Str(body, "fog");
                if (fog != null)
                {
                    string[] c = fog.Split(',');
                    var col = new Color(float.Parse(c[0], CultureInfo.InvariantCulture), float.Parse(c[1], CultureInfo.InvariantCulture), float.Parse(c[2], CultureInfo.InvariantCulture));
                    var ramp = new Texture2D(128, 4, TextureFormat.RGBA32, false) { name = "PG probe fog", wrapMode = TextureWrapMode.Clamp };
                    var px = new Color32[128 * 4];
                    for (int x = 0; x < 128; x++)
                    {
                        Color k = Color.Lerp(col, col * 0.15f, x / 127f);
                        for (int y = 0; y < 4; y++) px[y * 128 + x] = k;
                    }
                    ramp.SetPixels32(px); ramp.Apply(false, false);
                    sm.SetTexture("_fogColorRamp", ramp);
                    changes.Add("fog ramp " + fog);
                }
                string set = Str(body, "set");
                if (set != null)
                    foreach (string kv in set.Split(';'))
                    {
                        string[] p = kv.Split('=');
                        if (p.Length != 2) continue;
                        string[] parts = p[1].Split(',');
                        if (parts.Length == 4)
                            sm.SetColor(p[0], new Color(float.Parse(parts[0], CultureInfo.InvariantCulture), float.Parse(parts[1], CultureInfo.InvariantCulture),
                                float.Parse(parts[2], CultureInfo.InvariantCulture), float.Parse(parts[3], CultureInfo.InvariantCulture)));
                        else sm.SetFloat(p[0], float.Parse(p[1], CultureInfo.InvariantCulture));
                        changes.Add(kv);
                    }
            }

            var rep = new Dictionary<string, object>
            {
                { "ok", true }, { "body", cb.bodyName }, { "changes", changes }, { "surface", MatReport(pqs.surfaceMaterial) },
                { "quality", "low " + N(pqs.lowQualitySurfaceMaterial) + ", medium " + N(pqs.mediumQualitySurfaceMaterial) + ", high " + N(pqs.highQualitySurfaceMaterial) +
                             ", ultra " + N(pqs.ultraQualitySurfaceMaterial) + ", fallback " + N(pqs.fallbackMaterial) },
                { "terrainQuality", GameSettings.TERRAIN_SHADER_QUALITY },
                { "materialsForUpdates", pqs.materialsForUpdates != null ? pqs.materialsForUpdates.Count : -1 },
            };
            // Shared with a stock body? (the quality fields of a clone point at the template's materials)
            foreach (CelestialBody other in FlightGlobals.Bodies)
                if (other != cb && other.pqsController != null && other.pqsController.highQualitySurfaceMaterial == pqs.highQualitySurfaceMaterial)
                    rep["highSharedWith"] = (rep.TryGetValue("highSharedWith", out object prev) ? prev + "," : "") + other.bodyName;
            // G4 queues
            Renderer scaled = cb.scaledBody != null ? cb.scaledBody.GetComponent<Renderer>() : null;
            rep["queues"] = "terrain " + (pqs.surfaceMaterial != null ? pqs.surfaceMaterial.renderQueue : -1) +
                            ", scaled " + (scaled != null && scaled.sharedMaterial != null ? scaled.sharedMaterial.renderQueue : -1) +
                            ", afg " + (cb.afg != null && cb.afg.GetComponent<Renderer>() != null ? cb.afg.GetComponent<Renderer>().sharedMaterial.renderQueue : -1);
            return rep;
        }

        private static Dictionary<string, object> MatReport(Material m)
        {
            if (m == null) return null;
            var d = new Dictionary<string, object> { { "name", m.name }, { "shader", m.shader.name }, { "keywords", string.Join(" ", m.shaderKeywords) }, { "queue", m.renderQueue } };
            foreach (string f in Floats) if (m.HasProperty(f)) d[f] = m.GetFloat(f);
            if (m.HasProperty("_tintColor")) d["_tintColor"] = C(m.GetColor("_tintColor"));
            foreach (string t in Textures)
                if (m.HasProperty(t)) { Texture x = m.GetTexture(t); d[t] = x == null ? null : x.name + " " + x.width + "x" + x.height; }
            return d;
        }

        private static object FlightCam(IDictionary<string, object> body)
        {
            FlightCamera f = FlightCamera.fetch;
            if (f == null || !HighLogic.LoadedSceneIsFlight) return Refuse("Only in flight.");
            float maxWas = f.maxDistance;
            double dist = Num(body, "distance", f.Distance);
            if (dist > f.maxDistance) f.maxDistance = (float)dist;
            f.SetDistanceImmediate((float)dist);
            if (Str(body, "pitch") != null) FlightCamera.CamPitch = (float)(Num(body, "pitch", 0) * Math.PI / 180);
            if (Str(body, "heading") != null) FlightCamera.CamHdg = (float)(Num(body, "heading", 0) * Math.PI / 180);
            return new Dictionary<string, object> { { "ok", true }, { "distance", f.Distance }, { "maxDistanceWas", maxWas } };
        }

        // ------------------------------------------------------------------ B2-B4: a throwaway map-host camera

        private const string MapLock = "PG_GalaxyMapProbe";
        private static GameObject mapCamera;
        private static readonly List<Camera> suspended = new List<Camera>();
        private static bool leftMapView;

        private static object MapHost(IDictionary<string, object> body)
        {
            string action = Str(body, "action");
            var sw = Stopwatch.StartNew();
            if (action == "enter" && mapCamera == null)
            {
                if (HighLogic.LoadedSceneIsFlight && MapView.MapIsEnabled) { MapView.ExitMapView(); leftMapView = true; }
                Camera ui = UIMasterController.Instance != null ? UIMasterController.Instance.uiCamera : null;
                mapCamera = new GameObject("PG Galaxy Map Probe Camera");
                var cam = mapCamera.AddComponent<Camera>();
                cam.depth = (ui != null ? ui.depth : 10) - 1;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.02f, 0.02f, 0.05f, 1);
                cam.cullingMask = 0;
                cam.allowHDR = false;
                cam.allowMSAA = false;
                ControlTypes mask = ControlTypes.CAMERACONTROLS | ControlTypes.CAMERAMODES | ControlTypes.MAP_UI;
                if (HighLogic.LoadedScene == GameScenes.SPACECENTER) mask |= ControlTypes.KSC_UI;
                InputLockManager.SetControlLock(mask, MapLock);
                suspended.Clear();
                foreach (Camera c in Camera.allCameras)
                    if (c != cam && c != ui && c.depth < cam.depth && c.enabled) { c.enabled = false; suspended.Add(c); }
            }
            else if (action == "exit" && mapCamera != null)
            {
                foreach (Camera c in suspended) if (c != null) c.enabled = true;
                suspended.Clear();
                InputLockManager.RemoveControlLock(MapLock);
                UnityEngine.Object.Destroy(mapCamera);
                mapCamera = null;
                if (leftMapView && HighLogic.LoadedSceneIsFlight) MapView.EnterMapView();
                leftMapView = false;
            }
            var state = MapHostState();
            state["ms"] = sw.Elapsed.TotalMilliseconds;
            return state;
        }

        private static Dictionary<string, object> MapHostState()
        {
            var reenabled = new List<string>();
            foreach (Camera c in suspended) if (c != null && c.enabled) reenabled.Add(c.name);
            var names = new List<string>();
            foreach (Camera c in suspended) names.Add(c != null ? c.name : "(destroyed)");
            var locked = new Dictionary<string, object>();
            foreach (ControlTypes t in new[] { ControlTypes.CAMERACONTROLS, ControlTypes.CAMERAMODES, ControlTypes.MAP_UI, ControlTypes.KSC_UI, ControlTypes.PAUSE, ControlTypes.TIMEWARP, ControlTypes.TRACKINGSTATION_UI })
                locked[t.ToString()] = InputLockManager.IsLocked(t);
            return new Dictionary<string, object>
            {
                { "ok", true }, { "open", mapCamera != null }, { "suspended", names }, { "reEnabledByStock", reenabled }, { "locked", locked },
                { "locks", string.Join(",", new List<string>(InputLockManager.lockStack.Keys)) }, { "mapView", MapView.MapIsEnabled }, { "leftMapView", leftMapView },
            };
        }

        /// <summary>Live materials and textures in total, and ours (named "(PG ..." or "_fog"), to catch leaks across swaps.</summary>
        private static object MaterialCount()
        {
            int all = 0, ours = 0, fog = 0, textures = 0;
            foreach (Material m in Resources.FindObjectsOfTypeAll<Material>())
            {
                all++;
                if (m.name.Contains("(PG ")) ours++;
            }
            foreach (Texture2D t in Resources.FindObjectsOfTypeAll<Texture2D>())
            {
                textures++;
                if (t.name.EndsWith("_fog", StringComparison.Ordinal)) fog++;
            }
            var donors = new List<string>();
            foreach (Pool.PoolSlot slot in Pool.PoolRegistry.Slots)
            {
                PQS pqs = slot.Body != null ? slot.Body.pqsController : null;
                if (pqs == null || slot.IsParked) continue;
                Material h = pqs.highQualitySurfaceMaterial;
                donors.Add(slot.Definition.InternalName + ": " + (h != null ? h.name : "null") + " | surface " + (pqs.surfaceMaterial != null ? pqs.surfaceMaterial.name : "null") +
                           " | " + (pqs.surfaceMaterial != null ? string.Join(" ", pqs.surfaceMaterial.shaderKeywords) : ""));
            }
            return new Dictionary<string, object> { { "ok", true }, { "materials", all }, { "ourMaterials", ours }, { "textures", textures }, { "fogRamps", fog }, { "shownSlots", donors } };
        }

        // ------------------------------------------------------------------ G11: our shader bundle in game

        private static GameObject shaderTest;
        private static readonly List<Renderer> hiddenFaces = new List<Renderer>();

        /// <summary>
        /// Shows our far-sky shader on an inside cube under the stock sky cube, with a cubemap whose texels hold their own
        /// direction as colour (Core's <c>FarSkyFaces</c> convention, uploaded with <c>Cubemap.SetPixelData</c>), plus a
        /// ring of test stars with the star shader. The stock faces are hidden meanwhile. <c>/p5/sky-pixels</c> then says
        /// what colour each screen point must show if the convention matches Unity's cube sampling.
        /// </summary>
        private static object ShaderTest(IDictionary<string, object> body)
        {
            var d = new Dictionary<string, object>
            {
                { "ok", true }, { "bundle", Rendering.ShaderLibrary.BundlePath }, { "problem", Rendering.ShaderLibrary.Problem },
                { "device", SystemInfo.graphicsDeviceType + " " + SystemInfo.graphicsDeviceVersion },
            };
            var shaders = new Dictionary<string, object>();
            foreach (string sn in Rendering.ShaderLibrary.Names) shaders[sn] = Rendering.ShaderLibrary.IsSupported(sn);
            d["shaders"] = shaders;
            string action = Str(body, "action");
            if (shaderTest != null && action != null)
            {
                foreach (MeshFilter mf in shaderTest.GetComponentsInChildren<MeshFilter>()) UnityEngine.Object.Destroy(mf.sharedMesh);
                foreach (MeshRenderer mr in shaderTest.GetComponentsInChildren<MeshRenderer>())
                {
                    if (mr.sharedMaterial != null && mr.sharedMaterial.HasProperty("_PGFarSky")) UnityEngine.Object.Destroy(mr.sharedMaterial.GetTexture("_PGFarSky"));
                    UnityEngine.Object.Destroy(mr.sharedMaterial);
                }
                UnityEngine.Object.Destroy(shaderTest);
                shaderTest = null;
                foreach (Renderer r in hiddenFaces) if (r != null) r.enabled = true;
                hiddenFaces.Clear();
            }
            if (action != "on") { d["test"] = "off"; return d; }

            GalaxyCubeControl g = GalaxyCubeControl.Instance;
            Shader far = Rendering.ShaderLibrary.Get("ProceduralGalaxies/SkyFar"), stars = Rendering.ShaderLibrary.Get("ProceduralGalaxies/SkyStars");
            if (g == null || far == null || stars == null) return Refuse("Needs the sky cube and both sky shaders.");
            shaderTest = new GameObject("PGShaderTest") { layer = 18 };
            shaderTest.transform.SetParent(g.transform, false);
            shaderTest.transform.localScale = Vector3.one / Mathf.Max(1e-3f, g.transform.lossyScale.x);

            // Far: an inside cube, the direction-coloured cubemap.
            const int n = 64;
            var cube = new Cubemap(n, TextureFormat.RGBA32, false) { name = "PG probe direction cube", filterMode = FilterMode.Bilinear };
            for (int f = 0; f < 6; f++)
            {
                var px = new byte[n * n * 4];
                for (int j = 0; j < n; j++)
                    for (int i = 0; i < n; i++)
                    {
                        Core.Orbits.Double3 dir = Core.Sky.FarSkyFaces.TexelDirection((Core.Sky.FarSkyFace)f, i, j, n);
                        int k = (j * n + i) * 4;
                        px[k] = (byte)Math.Round((dir.X * 0.5 + 0.5) * 255);
                        px[k + 1] = (byte)Math.Round((dir.Y * 0.5 + 0.5) * 255);
                        px[k + 2] = (byte)Math.Round((dir.Z * 0.5 + 0.5) * 255);
                        px[k + 3] = 255;
                    }
                cube.SetPixelData(px, 0, (CubemapFace)f);
            }
            cube.Apply(false, true);
            var farGo = new GameObject("Far") { layer = 18 };
            farGo.transform.SetParent(shaderTest.transform, false);
            var box = new Mesh { name = "PG probe sky box" };
            box.vertices = new[]
            {
                new Vector3(-1, -1, -1), new Vector3(1, -1, -1), new Vector3(1, 1, -1), new Vector3(-1, 1, -1),
                new Vector3(-1, -1, 1), new Vector3(1, -1, 1), new Vector3(1, 1, 1), new Vector3(-1, 1, 1),
            };
            box.triangles = new[] { 0, 2, 1, 0, 3, 2, 4, 5, 6, 4, 6, 7, 0, 1, 5, 0, 5, 4, 3, 7, 6, 3, 6, 2, 0, 4, 7, 0, 7, 3, 1, 2, 6, 1, 6, 5 };
            box.bounds = new Bounds(Vector3.zero, Vector3.one * 20);
            farGo.AddComponent<MeshFilter>().sharedMesh = box;
            var farMat = new Material(far);
            farMat.SetTexture("_PGFarSky", cube);
            farMat.SetFloat("_PGRadius", 4f);
            farGo.AddComponent<MeshRenderer>().sharedMaterial = farMat;

            // Stars: 24 bright test stars on the cube-local equator and 8 toward +Y, in the SkyStarMesh layout.
            var dirs = new List<Vector3>();
            for (int k = 0; k < 24; k++) dirs.Add(new Vector3(Mathf.Cos(k * Mathf.PI / 12), 0, Mathf.Sin(k * Mathf.PI / 12)));
            for (int k = 0; k < 8; k++) dirs.Add(Quaternion.Euler(0, k * 45, 0) * new Vector3(0.3f, 0.95f, 0).normalized);
            var verts = new List<Vector3>(); var uv = new List<Vector4>(); var col = new List<Color32>(); var idx = new List<int>();
            Vector2[] corners = { new Vector2(-1, -1), new Vector2(1, -1), new Vector2(1, 1), new Vector2(-1, 1) };
            foreach (Vector3 v in dirs)
            {
                int b = verts.Count;
                foreach (Vector2 c in corners) { verts.Add(v); uv.Add(new Vector4(c.x, c.y, 6f, 0f)); col.Add(new Color32(255, 230, 160, 255)); }
                idx.AddRange(new[] { b, b + 1, b + 2, b, b + 2, b + 3 });
            }
            var starMesh = new Mesh { name = "PG probe test stars" };
            starMesh.SetVertices(verts); starMesh.SetUVs(0, uv); starMesh.SetColors(col); starMesh.SetTriangles(idx, 0);
            starMesh.bounds = new Bounds(Vector3.zero, Vector3.one * 20);
            var starGo = new GameObject("Stars") { layer = 18 };
            starGo.transform.SetParent(shaderTest.transform, false);
            starGo.AddComponent<MeshFilter>().sharedMesh = starMesh;
            var starMat = new Material(stars);
            starMat.SetFloat("_PGRadius", 4f);
            starGo.AddComponent<MeshRenderer>().sharedMaterial = starMat;

            if (Priv(g, "cubeRenderers") is Renderer[] faces)
                foreach (Renderer r in faces) if (r != null && r.enabled) { r.enabled = false; hiddenFaces.Add(r); }
            d["test"] = "on";
            d["hiddenStockFaces"] = hiddenFaces.Count;
            return d;
        }

        /// <summary>For screen points "x,y;x,y" (Unity pixels, origin bottom left): the cube-local direction of the galaxy
        /// camera's ray there, and the colour the direction cubemap must show.</summary>
        private static object SkyPixels(IDictionary<string, object> body)
        {
            GalaxyCubeControl g = GalaxyCubeControl.Instance;
            Camera cam = ScaledCamera.Instance != null ? ScaledCamera.Instance.galaxyCamera : null;
            if (g == null || cam == null) return Refuse("No sky here.");
            var points = new List<object>();
            foreach (string p in (Str(body, "points") ?? "").Split(';'))
            {
                string[] xy = p.Split(',');
                if (xy.Length != 2) continue;
                float x = float.Parse(xy[0], CultureInfo.InvariantCulture), y = float.Parse(xy[1], CultureInfo.InvariantCulture);
                Vector3 world = cam.ScreenPointToRay(new Vector3(x, y, 0)).direction;
                Vector3 local = (Quaternion.Inverse(g.transform.rotation) * world).normalized;
                points.Add(new Dictionary<string, object>
                {
                    { "x", x }, { "y", y }, { "dir", V(local) },
                    { "rgb", new[] { (int)Math.Round((local.x * 0.5 + 0.5) * 255), (int)Math.Round((local.y * 0.5 + 0.5) * 255), (int)Math.Round((local.z * 0.5 + 0.5) * 255) } },
                });
            }
            return new Dictionary<string, object> { { "ok", true }, { "screen", new[] { Screen.width, Screen.height } }, { "points", points } };
        }

        // ------------------------------------------------------------------ helpers

        private static object Priv(object o, string field)
        {
            FieldInfo f = o.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            return f != null ? f.GetValue(o) : null;
        }

        private static string Root(Transform t)
        {
            string path = t.name;
            for (Transform p = t.parent; p != null; p = p.parent) path = p.name + "/" + path;
            return path;
        }

        private static string N(Material m) => m == null ? "null" : m.name;
        private static string V(Vector3 v) => v.x.ToString("G4", CultureInfo.InvariantCulture) + "," + v.y.ToString("G4", CultureInfo.InvariantCulture) + "," + v.z.ToString("G4", CultureInfo.InvariantCulture);
        private static string Q(Quaternion q) => q.x.ToString("G4", CultureInfo.InvariantCulture) + "," + q.y.ToString("G4", CultureInfo.InvariantCulture) + "," + q.z.ToString("G4", CultureInfo.InvariantCulture) + "," + q.w.ToString("G4", CultureInfo.InvariantCulture);
        private static string C(Color c) => c.r.ToString("G3", CultureInfo.InvariantCulture) + "," + c.g.ToString("G3", CultureInfo.InvariantCulture) + "," + c.b.ToString("G3", CultureInfo.InvariantCulture) + "," + c.a.ToString("G3", CultureInfo.InvariantCulture);

        private static string Str(IDictionary<string, object> body, string key) =>
            body != null && body.TryGetValue(key, out object v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : null;

        private static double Num(IDictionary<string, object> body, string key, double fallback) =>
            double.TryParse(Str(body, key), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : fallback;

        private static Dictionary<string, object> Refuse(string reason) => new Dictionary<string, object> { { "ok", false }, { "reason", reason } };
    }

    /// <summary>Frame times over the last 240 frames, for the P5 cost probes. Dev only.</summary>
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    internal sealed class FrameSampler : MonoBehaviour
    {
        private static readonly float[] Times = new float[240];
        private static int count, next;

        private void Awake()
        {
            DontDestroyOnLoad(gameObject);
            Application.logMessageReceived += OnLog;
        }

        /// <summary>The managed stack of the first few "out of view frustum" errors, to find their caller (step 6c).</summary>
        private static int frustumStacks;

        private void OnLog(string message, string stack, LogType type)
        {
            if (frustumStacks >= 3 || type != LogType.Error || message == null || !message.Contains("out of view frustum")) return;
            frustumStacks++;
            Log.Warn("Frustum error " + frustumStacks + " stack: " + (string.IsNullOrEmpty(stack) ? "(none)" : stack.Replace("\n", " | ")));
        }

        private void Update()
        {
            Times[next] = Time.unscaledDeltaTime;
            next = (next + 1) % Times.Length;
            if (count < Times.Length) count++;
        }

        internal static Dictionary<string, object> Report()
        {
            var t = new List<float>();
            for (int i = 0; i < count; i++) t.Add(Times[i] * 1000f);
            t.Sort();
            float mean = 0;
            foreach (float x in t) mean += x;
            return new Dictionary<string, object>
            {
                { "ok", true }, { "frames", t.Count }, { "meanMs", t.Count > 0 ? mean / t.Count : 0 },
                { "p50Ms", t.Count > 0 ? t[t.Count / 2] : 0 }, { "p95Ms", t.Count > 0 ? t[(int)(t.Count * 0.95)] : 0 }, { "maxMs", t.Count > 0 ? t[t.Count - 1] : 0 },
            };
        }
    }
}
#endif
