#if PG_AGENT_BRIDGE
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Pool;
using ProceduralGalaxies.Rendering;
using UnityEngine;

namespace ProceduralGalaxies.Dev
{
    /// <summary>
    /// Dev routes for the texture plan's step 0 probes (docs/texture-plan.md §5), driven by tools/ingame/texbaseline.py.
    /// Dev only (agent-bridge build). Refusals are <c>{ok:false, reason}</c>.
    /// <list type="bullet">
    /// <item>POST /tex/pqs {slot, reset}: the slot's live PQS level of detail settings (max and min level, the subdivision
    /// threshold, minimum detail distance, collapse values, per-level thresholds, frame time), its leaf quads per level
    /// (visible and built), the active vessel's height above the ground and speed, and PGTerrainMod's quad build time
    /// (mean µs since the last reset; reset: true zeroes it).</item>
    /// <item>POST /tex/field {slot, n, lat, lon, spanDeg}: times the slot's TerrainField.Sample under Mono, on the main
    /// thread and on a worker: n directions spread over the sphere, and n in a square spanDeg wide around (lat, lon).</item>
    /// <item>POST /tex/arrays {}: what the ground map needs from the GPU: copy-texture support flags, 2D array support, and
    /// a render through <c>ProceduralGalaxies/ArrayProbe</c> of two 4-slice arrays (RGBA32 and DXT1) filled slice by slice
    /// with Graphics.CopyTexture (whole slices, then a 32 x 32 region of slice 3), the DXT1 one sampled with the RGBA one's
    /// sampler; each read-back pixel against the colour it should have.</item>
    /// <item>POST /tex/uv5 {slot, op: mark|check}: mark writes a marker into the second UV set past uv4 (mesh channel 4) of
    /// every built quad and remembers each mesh's first vertex; check counts quads whose channel still holds the marker,
    /// split by whether the quad was rebuilt since (first vertex moved), and quads without it.</item>
    /// <item>POST /tex/place {slot, lat, lon, alt}: puts the active vessel alt metres above the terrain at (lat, lon), at
    /// rest, with no easing to the ground (it falls from there): for shots from a flying vessel, which the LOD follows.</item>
    /// <item>GET /tex/frametiming: whether Unity's FrameTimingManager gives CPU and GPU frame times in this build.</item>
    /// <item>GET/POST /tex/far: the far field and hand-over (texture plan step 5), see <see cref="Far"/>.</item>
    /// </list>
    /// </summary>
    internal static class TextureProbe
    {
        private const string ArrayShader = "ProceduralGalaxies/ArrayProbe";

        public static object Dispatch(string method, string path, IDictionary<string, object> body)
        {
            string key = method + " " + path;
            try
            {
                switch (key)
                {
                    case "POST /tex/pqs": return Pqs(body);
                    case "POST /tex/field": return FieldTiming(body);
                    case "POST /tex/arrays": return Arrays();
                    case "POST /tex/uv5": return Uv5(body);
                    case "POST /tex/place": return Place(body);
                    case "GET /tex/frametiming": return Timing();
                    case "POST /tex/material": return MaterialFloats(body);
                    case "POST /tex/noon": return Noon(body);
                    case "GET /tex/groundmap": return GroundMapState(null);
                    case "POST /tex/groundmap": return GroundMapState(body);
                    case "GET /tex/far": return Far(null);
                    case "POST /tex/far": return Far(body);
                    default: return null;
                }
            }
            catch (Exception e)
            {
                Log.Error("Texture probe " + key + " threw: " + e);
                return Refuse(e.GetType().Name + ": " + e.Message);
            }
        }

        // ------------------------------------------------------------------ PQS level of detail

        private static PQS LivePqs(IDictionary<string, object> body, out PoolSlot slot)
        {
            slot = PoolRegistry.Get((int)Num(body, "slot", -1));
            return slot?.Body != null && !slot.IsParked ? slot.Body.pqsController : null;
        }

        private static object Pqs(IDictionary<string, object> body)
        {
            PQS pqs = LivePqs(body, out PoolSlot slot);
            if (pqs == null) return Refuse("No live PQS in that slot.");
            var leaves = new SortedDictionary<int, int[]>(); // level -> { leaves, visible, built }
            int nodes = 0;
            var stack = new Stack<PQ>();
            if (pqs.quads != null) foreach (PQ q in pqs.quads) if (q != null) stack.Push(q);
            while (stack.Count > 0)
            {
                PQ q = stack.Pop();
                nodes++;
                if (q.isSubdivided && q.subNodes != null)
                {
                    foreach (PQ c in q.subNodes) if (c != null) stack.Push(c);
                    continue;
                }
                if (!leaves.TryGetValue(q.subdivision, out int[] c3)) leaves[q.subdivision] = c3 = new int[3];
                c3[0]++;
                if (q.isVisible) c3[1]++;
                if (q.isBuilt) c3[2]++;
            }
            var perLevel = new List<object>();
            int visible = 0;
            foreach (KeyValuePair<int, int[]> kv in leaves)
            {
                perLevel.Add(new Dictionary<string, object> { { "level", kv.Key }, { "leaves", kv.Value[0] }, { "visible", kv.Value[1] }, { "built", kv.Value[2] } });
                visible += kv.Value[1];
            }
            PGTerrainMod mod = pqs.GetComponentInChildren<PGTerrainMod>(true);
            var d = Ok("PQS " + pqs.name);
            d["slot"] = slot.Definition.Slot;
            d["body"] = slot.Body.bodyDisplayName;
            d["radius"] = pqs.radius;
            d["maxLevel"] = pqs.maxLevel;
            d["minLevel"] = pqs.minLevel;
            d["maxLevelAtCurrentTgtSpeed"] = pqs.maxLevelAtCurrentTgtSpeed;
            d["subdivisionThreshold"] = pqs.subdivisionThreshold;
            d["minDetailDistance"] = pqs.minDetailDistance;
            d["maxDetailDistance"] = pqs.maxDetailDistance;
            d["collapseSeaLevelValue"] = pqs.collapseSeaLevelValue;
            d["collapseAltitudeValue"] = pqs.collapseAltitudeValue;
            d["collapseAltitudeMax"] = pqs.collapseAltitudeMax;
            d["collapseThreshold"] = pqs.collapseThreshold;
            d["visRad"] = pqs.visRad;
            d["detailRad"] = pqs.detailRad;
            d["visibleRadius"] = pqs.visibleRadius;
            d["visibleAltitude"] = pqs.visibleAltitude;
            d["maxFrameTime"] = pqs.maxFrameTime;
            d["subdivisionThresholds"] = pqs.subdivisionThresholds;
            d["collapseThresholds"] = pqs.collapseThresholds;
            d["quadNodes"] = nodes;
            d["visibleLeaves"] = visible;
            d["leavesPerLevel"] = perLevel;
            d["terrainQuality"] = GameSettings.TERRAIN_SHADER_QUALITY;
            d["shader"] = pqs.surfaceMaterial != null ? pqs.surfaceMaterial.shader.name : null;
            if (mod != null)
            {
                d["quadsBuilt"] = mod.QuadsBuilt;
                d["quadMeanUs"] = mod.QuadsBuilt > 0 ? mod.QuadMicroseconds / mod.QuadsBuilt : 0;
                if (Str(body, "reset") == "true")
                {
                    mod.QuadsBuilt = 0;
                    mod.QuadMicroseconds = 0;
                }
            }
            Vessel v = FlightGlobals.ActiveVessel;
            if (v != null && v.mainBody == slot.Body)
            {
                d["vesselHeight"] = v.altitude - Math.Max(0, v.terrainAltitude);
                d["vesselAltitude"] = v.altitude;
                d["terrainAltitude"] = v.terrainAltitude;
                d["surfaceSpeed"] = v.srfSpeed;
                d["situation"] = v.situation.ToString();
            }
            return d;
        }

        // ------------------------------------------------------------------ field cost under Mono

        private static object FieldTiming(IDictionary<string, object> body)
        {
            PQS pqs = LivePqs(body, out PoolSlot slot);
            TerrainField field = pqs != null ? pqs.GetComponentInChildren<PGTerrainMod>(true)?.Field : null;
            if (field == null) return Refuse("No terrain field on that slot.");
            int n = Math.Max(100, (int)Num(body, "n", 20000));
            double lat = Num(body, "lat", 0) * Math.PI / 180, lon = Num(body, "lon", 0) * Math.PI / 180, span = Num(body, "spanDeg", 0.5) * Math.PI / 180;
            var sphere = new double[n * 3];
            var local = new double[n * 3];
            int side = (int)Math.Ceiling(Math.Sqrt(n));
            for (int i = 0; i < n; i++)
            {
                SurfaceGenerator.FibonacciDirection(i, n, out sphere[i * 3], out sphere[i * 3 + 1], out sphere[i * 3 + 2]);
                double la = lat + span * ((i % side) / (double)side - 0.5), lo = lon + span * ((i / side) / (double)side - 0.5);
                local[i * 3] = Math.Cos(la) * Math.Cos(lo);
                local[i * 3 + 1] = Math.Sin(la);
                local[i * 3 + 2] = Math.Cos(la) * Math.Sin(lo);
            }
            double Run(double[] dirs)
            {
                double sink = 0;
                var sw = Stopwatch.StartNew();
                for (int i = 0; i < n; i++) sink += field.Sample(dirs[i * 3], dirs[i * 3 + 1], dirs[i * 3 + 2]).Height;
                double us = sw.Elapsed.TotalMilliseconds * 1000 / n;
                return double.IsNaN(sink) ? -us : us;
            }
            Run(local); // warm up the JIT
            double mainSphere = Run(sphere), mainLocal = Run(local);
            double workerSphere = 0, workerLocal = 0;
            Task.Run(() => { workerSphere = Run(sphere); workerLocal = Run(local); }).Wait();
            var d = Ok("TerrainField.Sample timed over " + n + " directions per set");
            d["body"] = slot.Body.bodyDisplayName;
            d["usPerSampleSphereMain"] = mainSphere;
            d["usPerSampleLocalMain"] = mainLocal;
            d["usPerSampleSphereWorker"] = workerSphere;
            d["usPerSampleLocalWorker"] = workerLocal;
            d["runtime"] = Type.GetType("Mono.Runtime") != null ? "Mono" : ".NET";
            return d;
        }

        // ------------------------------------------------------------------ texture arrays, copies, shared samplers

        private static readonly Color32[] SliceColours =
        {
            new Color32(255, 0, 0, 255), new Color32(0, 255, 0, 255), new Color32(0, 0, 255, 255), new Color32(255, 255, 0, 255),
        };

        private static readonly Color32 RegionColour = new Color32(255, 0, 255, 255);

        private static object Arrays()
        {
            var d = Ok("Texture array probe");
            d["device"] = SystemInfo.graphicsDeviceType.ToString();
            d["copyTextureSupport"] = SystemInfo.copyTextureSupport.ToString();
            d["supports2DArrayTextures"] = SystemInfo.supports2DArrayTextures;
            d["maxTextureSize"] = SystemInfo.maxTextureSize;
            Shader shader = ShaderLibrary.Get(ArrayShader);
            d["shader"] = shader != null;
            if (shader == null || !SystemInfo.supports2DArrayTextures) return d;

            var made = new List<UnityEngine.Object>();
            try
            {
                const int size = 64;
                var arrA = new Texture2DArray(size, size, 4, TextureFormat.RGBA32, false, true) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
                var arrB = new Texture2DArray(size, size, 4, TextureFormat.DXT1, false, true) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
                arrA.Apply(false, true);
                arrB.Apply(false, true);
                made.Add(arrA);
                made.Add(arrB);
                for (int s = 0; s < 4; s++)
                {
                    Texture2D a = Solid(size, SliceColours[s], made), b = SolidDxt1(size, SliceColours[s], made);
                    Graphics.CopyTexture(a, 0, 0, arrA, s, 0);
                    Graphics.CopyTexture(b, 0, 0, arrB, s, 0);
                }
                // A strip update: a 32 x 32 region into slice 3, at (32, 32) (block-aligned for DXT1).
                Texture2D ra = Solid(size, RegionColour, made), rb = SolidDxt1(size, RegionColour, made);
                Graphics.CopyTexture(ra, 0, 0, 0, 0, 32, 32, arrA, 3, 0, 32, 32);
                Graphics.CopyTexture(rb, 0, 0, 0, 0, 32, 32, arrB, 3, 0, 32, 32);

                var mat = new Material(shader);
                made.Add(mat);
                mat.SetTexture("_ArrA", arrA);
                mat.SetTexture("_ArrB", arrB);
                var rt = new RenderTexture(16, 1, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
                made.Add(rt);
                Graphics.Blit(null, rt, mat);
                RenderTexture prev = RenderTexture.active;
                RenderTexture.active = rt;
                var read = new Texture2D(16, 1, TextureFormat.RGBA32, false, true);
                made.Add(read);
                read.ReadPixels(new Rect(0, 0, 16, 1), 0, 0);
                read.Apply();
                RenderTexture.active = prev;
                Color32[] px = read.GetPixels32();
                var results = new List<object>();
                int pass = 0;
                for (int i = 0; i < 16; i++)
                {
                    int arr = i / 8, slice = (i / 2) % 4;
                    bool far = i % 2 == 1;
                    Color32 want = slice == 3 && far ? RegionColour : SliceColours[slice];
                    bool ok = Math.Abs(px[i].r - want.r) <= 8 && Math.Abs(px[i].g - want.g) <= 8 && Math.Abs(px[i].b - want.b) <= 8;
                    if (ok) pass++;
                    results.Add(string.Format(CultureInfo.InvariantCulture, "{0} slice {1} {2}: got {3},{4},{5} want {6},{7},{8} {9}",
                        arr == 0 ? "RGBA32" : "DXT1 (shared sampler)", slice, far ? "(0.75,0.75)" : "(0.25,0.25)",
                        px[i].r, px[i].g, px[i].b, want.r, want.g, want.b, ok ? "OK" : "WRONG"));
                }
                d["pixels"] = results;
                d["passed"] = pass;
                d["of"] = 16;
            }
            finally
            {
                foreach (UnityEngine.Object o in made) if (o != null) UnityEngine.Object.Destroy(o);
            }
            return d;
        }

        private static Texture2D Solid(int size, Color32 c, List<UnityEngine.Object> made)
        {
            var t = new Texture2D(size, size, TextureFormat.RGBA32, false, true);
            var px = new Color32[size * size];
            for (int i = 0; i < px.Length; i++) px[i] = c;
            t.SetPixels32(px);
            t.Apply(false, false);
            made.Add(t);
            return t;
        }

        /// <summary>A DXT1 texture of one colour: every 4 x 4 block has both end points equal and all indices 0.</summary>
        private static Texture2D SolidDxt1(int size, Color32 c, List<UnityEngine.Object> made)
        {
            int blocks = (size / 4) * (size / 4);
            var raw = new byte[blocks * 8];
            ushort c565 = (ushort)(((c.r >> 3) << 11) | ((c.g >> 2) << 5) | (c.b >> 3));
            for (int b = 0; b < blocks; b++)
            {
                raw[b * 8] = (byte)(c565 & 0xFF);
                raw[b * 8 + 1] = (byte)(c565 >> 8);
                raw[b * 8 + 2] = (byte)(c565 & 0xFF);
                raw[b * 8 + 3] = (byte)(c565 >> 8);
            }
            var t = new Texture2D(size, size, TextureFormat.DXT1, false, true);
            t.LoadRawTextureData(raw);
            t.Apply(false, false);
            made.Add(t);
            return t;
        }

        // ------------------------------------------------------------------ uv5 on pooled quad meshes

        private static readonly Dictionary<int, Vector3> Marked = new Dictionary<int, Vector3>();
        private static readonly List<Vector2> Uvs = new List<Vector2>(289);

        private static object Uv5(IDictionary<string, object> body)
        {
            PQS pqs = LivePqs(body, out _);
            if (pqs == null) return Refuse("No live PQS in that slot.");
            bool mark = Str(body, "op") == "mark";
            if (mark) Marked.Clear();
            int built = 0, kept = 0, keptRebuilt = 0, lost = 0, lostRebuilt = 0, unknown = 0;
            var stack = new Stack<PQ>();
            if (pqs.quads != null) foreach (PQ q in pqs.quads) if (q != null) stack.Push(q);
            while (stack.Count > 0)
            {
                PQ q = stack.Pop();
                if (q.subNodes != null) foreach (PQ c in q.subNodes) if (c != null) stack.Push(c);
                Mesh m = q.mesh;
                if (!q.isBuilt || m == null || m.vertexCount == 0) continue;
                built++;
                int id = m.GetInstanceID();
                Vector3 v0 = m.vertices[0];
                if (mark)
                {
                    Uvs.Clear();
                    for (int i = 0; i < m.vertexCount; i++) Uvs.Add(new Vector2(7, 11));
                    m.SetUVs(4, Uvs);
                    Marked[id] = v0;
                    continue;
                }
                if (!Marked.TryGetValue(id, out Vector3 was)) { unknown++; continue; }
                bool rebuilt = (was - v0).sqrMagnitude > 1e-6f;
                m.GetUVs(4, Uvs);
                bool has = Uvs.Count == m.vertexCount && Uvs.Count > 0 && Uvs[0].x == 7 && Uvs[0].y == 11;
                if (has) { if (rebuilt) keptRebuilt++; else kept++; }
                else { if (rebuilt) lostRebuilt++; else lost++; }
            }
            var d = Ok(mark ? "Marked channel 4 on every built quad" : "Checked channel 4");
            d["builtQuads"] = built;
            if (!mark)
            {
                d["keptSameQuad"] = kept;
                d["keptRebuiltQuad"] = keptRebuilt;
                d["lostSameQuad"] = lost;
                d["lostRebuiltQuad"] = lostRebuilt;
                d["meshesNotMarked"] = unknown;
            }
            return d;
        }

        // ------------------------------------------------------------------ flying shots

        private static object Place(IDictionary<string, object> body)
        {
            if (!HighLogic.LoadedSceneIsFlight) return Refuse("Only in flight.");
            PQS pqs = LivePqs(body, out PoolSlot slot);
            if (pqs == null || FlightGlobals.ActiveVessel == null) return Refuse("No live slot or no active vessel.");
            double lat = Num(body, "lat", 0), lon = Num(body, "lon", 0), alt = Num(body, "alt", 1000);
            FlightGlobals.fetch.SetVesselPosition(slot.Body.flightGlobalsIndex, lat, lon, alt, 0, 0, false, false);
            return Ok("Placed " + alt.ToString("0", CultureInfo.InvariantCulture) + " m above the terrain at " + lat + ", " + lon + ", no easing");
        }

        // ------------------------------------------------------------------ ground shader values

        /// <summary>
        /// POST /tex/material {slot, set: {name: value}}: float properties on the slot's live terrain material (ours at
        /// Terrain Detail high or ultra), for tuning without a bundle rebuild; returns every float property it has. The next
        /// re-skin puts the shader defaults back.
        /// </summary>
        private static object MaterialFloats(IDictionary<string, object> body)
        {
            PQS pqs = LivePqs(body, out _);
            Material m = pqs?.surfaceMaterial;
            if (m == null) return Refuse("No live terrain material in that slot.");
            if (body != null && body.TryGetValue("set", out object set) && set is IDictionary<string, object> values)
                foreach (KeyValuePair<string, object> kv in values)
                    if (m.HasProperty(kv.Key)) m.SetFloat(kv.Key, (float)Convert.ToDouble(kv.Value, CultureInfo.InvariantCulture));
            var d = Ok(m.shader.name);
            var floats = new Dictionary<string, object>();
            int count = m.shader.GetPropertyCount();
            for (int i = 0; i < count; i++)
                if (m.shader.GetPropertyType(i) == UnityEngine.Rendering.ShaderPropertyType.Float || m.shader.GetPropertyType(i) == UnityEngine.Rendering.ShaderPropertyType.Range)
                {
                    string n = m.shader.GetPropertyName(i);
                    floats[n] = m.GetFloat(n);
                }
            d["floats"] = floats;
            return d;
        }

        // ------------------------------------------------------------------ ground map

        /// <summary>
        /// GET /tex/groundmap: the ground map's state (levels, valid texels, queue, bake and upload times, cold start).
        /// POST {on, size, texel, levels, ssFrom, coldWorkers, steadyWorkers, uploads, reset}: switches and settings (a new
        /// size, texel or level count rebuilds the map), reset zeroes the timings.
        /// </summary>
        private static object GroundMapState(IDictionary<string, object> body)
        {
            if (body != null)
            {
                if (Str(body, "on") != null) GroundMapDriver.Enabled = Str(body, "on") != "false";
                GroundMapSettings s = GroundMapDriver.Settings;
                if (Str(body, "size") != null || Str(body, "texel") != null || Str(body, "levels") != null || Str(body, "ssFrom") != null)
                    GroundMapDriver.Settings = new GroundMapSettings((int)Num(body, "size", s.Size), Num(body, "texel", s.TexelM),
                        (int)Num(body, "levels", s.Levels), (int)Num(body, "ssFrom", s.SupersampleFromLevel));
                GroundMapDriver.ColdWorkers = (int)Num(body, "coldWorkers", GroundMapDriver.ColdWorkers);
                GroundMapDriver.SteadyWorkers = (int)Num(body, "steadyWorkers", GroundMapDriver.SteadyWorkers);
                GroundMapDriver.UploadsPerFrame = (int)Num(body, "uploads", GroundMapDriver.UploadsPerFrame);
                if (Str(body, "reset") == "true") GroundMapDriver.Instance?.ResetStats();
            }
            var d = GroundMapDriver.Instance != null ? GroundMapDriver.Instance.Readout() : new Dictionary<string, object> { { "status", "no driver (not in flight)" } };
            d["ok"] = true;
            return d;
        }

        // ------------------------------------------------------------------ far field and hand-over (step 5)

        /// <summary>
        /// GET /tex/far: for the active vessel's body (or {slot}), what the hand-over is made of: KSP's fade of the ground
        /// (PQSMod_CelestialBodyTransform's planetFade, its value now) and of the scaled body (ScaledSpaceFader, its value now),
        /// the scaled material's shader and lighting values, the maps the ground has from it, the camera's height, and the scene's
        /// lights. POST {slot, on, subsamples, closeUpSubsamples, rebuild}: the far field on or off, samples per axis of the
        /// scaled maps, and rebuild: true builds the slot's scaled maps again with them (the close-up follows by itself).
        /// </summary>
        private static object Far(IDictionary<string, object> body)
        {
            if (body != null)
            {
                if (Str(body, "on") != null)
                {
                    GroundMaterials.FarEnabled = Str(body, "on") != "false";
                    foreach (PoolSlot s in PoolRegistry.Slots) GroundMaterials.FarChanged(s);
                }
                ScaledLooks.Subsamples = (int)Num(body, "subsamples", ScaledLooks.Subsamples);
                ScaledLooks.CloseUpSubsamples = (int)Num(body, "closeUpSubsamples", ScaledLooks.CloseUpSubsamples);
            }
            PoolSlot slot = body != null && Str(body, "slot") != null ? PoolRegistry.Get((int)Num(body, "slot", -1)) :
                FlightGlobals.ActiveVessel != null ? PoolRegistry.Find(FlightGlobals.ActiveVessel.mainBody) : null;
            var d = Ok("Far field");
            d["farEnabled"] = GroundMaterials.FarEnabled;
            d["subsamples"] = ScaledLooks.Subsamples;
            d["closeUpSubsamples"] = ScaledLooks.CloseUpSubsamples;
            d["closeUp"] = ScaledLooks.CloseUpStatus;
            if (slot?.Body == null || slot.IsParked) return d;
            CelestialBody b = slot.Body;
            PQS pqs = b.pqsController;
            if (body != null && Str(body, "rebuild") == "true")
                d["rebuilt"] = ScaledLooks.Rebuild(slot, pqs != null ? pqs.GetComponentInChildren<PGTerrainMod>(true)?.Field : null);
            d["slot"] = slot.Definition.Slot;
            d["body"] = b.bodyDisplayName;
            d["radius"] = b.Radius;
            d["terrainQuality"] = GameSettings.TERRAIN_SHADER_QUALITY;
            Camera cam = FlightCamera.fetch != null ? FlightCamera.fetch.mainCamera : null;
            if (cam != null) d["cameraAltitude"] = b.GetAltitude(cam.transform.position);
            if (FlightGlobals.ActiveVessel != null && FlightGlobals.ActiveVessel.mainBody == b) d["vesselAltitude"] = FlightGlobals.ActiveVessel.altitude;
            if (pqs != null)
            {
                Material m = pqs.surfaceMaterial;
                var g = new Dictionary<string, object>
                {
                    { "active", pqs.isActive }, { "visibleAltitude", pqs.visibleAltitude }, { "shader", m != null ? m.shader.name : null },
                };
                if (m != null)
                {
                    foreach (string f in new[] { "_PlanetOpacity", "_PGFarOn", "_PGHandStart", "_PGHandEnd", "_PGDitherStart", "_PGDitherEnd", "_PGFadeOverride", "_PGFarFromTexels", "_PGFarFullTexels" })
                        if (m.HasProperty(f)) g[f] = m.GetFloat(f);
                    if (m.HasProperty("_PGFarSize")) g["_PGFarSize"] = V(m.GetVector("_PGFarSize"));
                    foreach (string t in new[] { "_PGFarColour", "_PGFarNormal" })
                        if (m.HasProperty(t)) g[t] = TexInfo(m.GetTexture(t));
                }
                d["ground"] = g;
                PQSMod_CelestialBodyTransform cbt = pqs.GetComponentInChildren<PQSMod_CelestialBodyTransform>(true);
                if (cbt != null)
                {
                    var c = new Dictionary<string, object> { { "deactivateAltitude", cbt.deactivateAltitude }, { "hqDeactivateAltitude", cbt.highQualityShaderDeactivateAltitude } };
                    PQSMod_CelestialBodyTransform.AltitudeFade f = cbt.planetFade;
                    if (f != null)
                    {
                        c["floatName"] = f.fadeFloatName;
                        c["fadeStart"] = f.fadeStart;
                        c["fadeEnd"] = f.fadeEnd;
                        c["hqFadeStart"] = f.highQualityShaderFadeStart;
                        c["hqFadeEnd"] = f.highQualityShaderFadeEnd;
                        c["valueStart"] = f.valueStart;
                        c["valueEnd"] = f.valueEnd;
                    }
                    d["groundFade"] = c;
                }
            }
            GameObject scaled = b.scaledBody;
            if (scaled != null)
            {
                Renderer r = scaled.GetComponent<Renderer>();
                ScaledSpaceFader fader = scaled.GetComponent<ScaledSpaceFader>();
                Material sm = ScaledLooks.ScaledMaterial(slot);
                var sc = new Dictionary<string, object> { { "rendererEnabled", r != null && r.enabled }, { "layer", scaled.layer } };
                if (fader != null)
                {
                    sc["floatName"] = fader.floatName;
                    sc["fadeStart"] = fader.fadeStart;
                    sc["fadeEnd"] = fader.fadeEnd;
                    sc["hqFadeStart"] = fader.highQualityShaderFadeStart;
                    sc["hqFadeEnd"] = fader.highQualityShaderFadeEnd;
                    if (sm != null && !string.IsNullOrEmpty(fader.floatName) && sm.HasProperty(fader.floatName)) sc["opacityNow"] = sm.GetFloat(fader.floatName);
                }
                if (sm != null)
                {
                    sc["shader"] = sm.shader.name;
                    sc["renderQueue"] = sm.renderQueue;
                    foreach (string col in new[] { "_Color", "_SpecColor" }) if (sm.HasProperty(col)) sc[col] = V(sm.GetColor(col));
                    foreach (string f in new[] { "_Shininess", "_rimPower", "_rimBlend", "_Opacity" }) if (sm.HasProperty(f)) sc[f] = sm.GetFloat(f);
                    foreach (string t in new[] { "_MainTex", "_BumpMap" }) if (sm.HasProperty(t)) sc[t] = TexInfo(sm.GetTexture(t));
                }
                d["scaled"] = sc;
            }
            var lights = new List<object>();
            foreach (Light l in UnityEngine.Object.FindObjectsOfType<Light>())
                if (l.type == LightType.Directional && l.isActiveAndEnabled)
                    lights.Add(new Dictionary<string, object> { { "name", l.name }, { "intensity", l.intensity }, { "color", V(l.color) }, { "cullingMask", l.cullingMask } });
            d["lights"] = lights;
            d["ambient"] = V(RenderSettings.ambientLight);
            return d;
        }

        private static object TexInfo(Texture t) =>
            t == null ? null : (object)new Dictionary<string, object> { { "name", t.name }, { "width", t.width }, { "height", t.height }, { "id", t.GetInstanceID() } };

        private static float[] V(Vector4 v) => new[] { v.x, v.y, v.z, v.w };

        private static float[] V(Color c) => new[] { c.r, c.g, c.b, c.a };

        // ------------------------------------------------------------------ noon, tidally locked bodies included

        /// <summary>
        /// POST /tex/noon {slot, lon}: like /noon-at (RingProbe), but it also moves the clock for a moon locked to its planet
        /// (its solar day is finite: it turns once per orbit). A body locked to its star has no solar day: then nothing
        /// moves and noonLon says where noon is, so the caller can move its spot there.
        /// </summary>
        private static object Noon(IDictionary<string, object> body)
        {
            if (HighLogic.LoadedSceneIsFlight) return Refuse("Not in flight: the clock jump would move loaded vessels.");
            PoolSlot slot = PoolRegistry.Get((int)Num(body, "slot", 1));
            CelestialBody b = slot?.Body;
            if (b == null || slot.IsParked) return Refuse("No live body in that slot.");
            CelestialBody star = Stars.ActiveStar.StarOf(b);
            CelestialBody planet = b;
            while (planet.referenceBody != null && planet.referenceBody != star && planet.referenceBody != planet) planet = planet.referenceBody;
            double year = planet.orbit != null ? planet.orbit.period : double.PositiveInfinity, rot = b.rotationPeriod;
            double rate = rot > 0 ? 1 / rot - 1 / year : 0;
            double day = Math.Abs(rate) > 1e-12 ? 1 / rate : double.PositiveInfinity;
            double NoonLon()
            {
                if (star == null || star == b) return 0;
                Vector3d toward = b.position + (star.position - b.position).normalized * b.Radius;
                return b.GetLongitude(toward);
            }
            double target = Num(body, "lon", 0), noon = NoonLon();
            double ahead = ((noon - target) % 360 + 360) % 360;
            double off = ahead > 180 ? 360 - ahead : ahead;
            bool jump = off >= 0.5 && day > 0 && !double.IsInfinity(day);
            if (jump) Planetarium.SetUniversalTime(Planetarium.GetUniversalTime() + ahead / 360 * day);
            var d = Ok(jump ? "Clock moved" : double.IsInfinity(day) ? "No solar day (locked to its star): move the spot to noonLon" : "Already noon");
            d["offDeg"] = jump ? Math.Abs(((NoonLon() - target) % 360 + 540) % 360 - 180) : off;
            d["jumpedS"] = jump ? ahead / 360 * day : 0;
            d["solarDayS"] = double.IsInfinity(day) ? -1 : day;
            d["lockedToStar"] = double.IsInfinity(day);
            d["tidallyLocked"] = b.tidallyLocked;
            d["noonLon"] = NoonLon();
            d["noonLat"] = star != null && star != b ? b.GetLatitude(b.position + (star.position - b.position).normalized * b.Radius) : 0;
            return d;
        }

        // ------------------------------------------------------------------ frame timing

        private static object Timing()
        {
            FrameTimingManager.CaptureFrameTimings();
            var t = new FrameTiming[4];
            uint n = FrameTimingManager.GetLatestTimings(4, t);
            var d = Ok("FrameTimingManager");
            d["timings"] = n;
            if (n > 0)
            {
                d["cpuFrameTimeMs"] = t[0].cpuFrameTime;
                d["gpuFrameTimeMs"] = t[0].gpuFrameTime;
            }
            d["gpuTimerFrequency"] = FrameTimingManager.GetGpuTimerFrequency();
            return d;
        }

        // ------------------------------------------------------------------ plumbing

        private static Dictionary<string, object> Ok(string message) => new Dictionary<string, object> { { "ok", true }, { "message", message } };

        private static Dictionary<string, object> Refuse(string reason) => new Dictionary<string, object> { { "ok", false }, { "reason", reason } };

        private static string Str(IDictionary<string, object> body, string key) =>
            body != null && body.TryGetValue(key, out object v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : null;

        private static double Num(IDictionary<string, object> body, string key, double fallback) =>
            double.TryParse(Str(body, key), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : fallback;
    }
}
#endif
