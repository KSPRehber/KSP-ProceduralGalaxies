using System;
using System.Collections.Generic;
using System.Globalization;
using ProceduralGalaxies.Pool;
using ProceduralGalaxies.Rendering;
using UnityEngine;

namespace ProceduralGalaxies.Dev
{
    /// <summary>
    /// Dev routes for the looks phase B5 step 0 probes (docs/research/24-ground-detail.md §5.1), on the agent bridge:
    /// <list type="bullet">
    /// <item>GET /gpu: the graphics device and the capabilities the ground-detail tiers depend on (P1, P6).</item>
    /// <item>GET /terrain-probe: per live pool slot, its terrain material (shader, fade value KSP writes), quality, max level.</item>
    /// <item>POST /terrain-probe {slot, on, mode, tile, fade}: puts the probe shader <c>ProceduralGalaxies/TerrainProbe</c>
    /// into the slot's high and ultra terrain materials (P2-P4), or puts the slot's own back; mode 0 = KSP's float planet
    /// coordinates, 1 = our wrapped coordinates (UV4.yzw); tile = checker size in metres; fade 0/1 = ignore/dither.</item>
    /// <item>POST /terrain-quality {level}: sets KSP's Terrain Detail for this session and re-applies every pool PQS.</item>
    /// <item>POST /frame-cap {fps, vsync}: Application.targetFrameRate (-1 = none) and the vsync count (default 0), for
    /// timing (P1, P5); restore the values GET /gpu reported.</item>
    /// <item>POST /max-level {slot, delta}: raises or lowers a slot's PQS max level and rebuilds it (P9).</item>
    /// <item>POST /fog {slot, aerial, strength}: aerial fog on or off on the slot's live terrain material, our fog strength.</item>
    /// <item>GET /leaks: after a full collection, the tracked objects still alive, by kind and by whether an earlier swap or
    /// an earlier scene made them (<see cref="Diagnostics.LeakWatch"/>).</item>
    /// <item>POST /leak-holders {tags, scope: swaps|scenes|all, depth, gameDepth, system, rootTags, maxSteps}: queues a holder
    /// scan for the next frame; GET /leak-holders returns it (<see cref="Diagnostics.LeakWatch.Holders"/>).</item>
    /// <item>GET/POST /leak-fixes {partSets, commNodes, tripRelease, flightStateCache, activeVesselFI, deadHandlers, alarmManeuvers: on|off, sweep: true,
    /// dropTrip: true}: the leak fixes' dev switches and counters; sweep runs the PartSet sweep and the dead-integrator clear
    /// now (destroyed owners only, safe in any scene), dropTrip frees the finished trip's objects.</item>
    /// </list>
    /// </summary>
    internal static class GroundProbe
    {
        private const string ProbeShader = "ProceduralGalaxies/TerrainProbe";

        // The slot's own high and ultra materials while the probe stands in for them.
        private static readonly Dictionary<int, Material[]> Saved = new Dictionary<int, Material[]>();

        public static object Dispatch(string method, string path, IDictionary<string, object> body)
        {
            switch (method + " " + path)
            {
                case "GET /gpu": return Gpu();
                case "GET /terrain-probe": return Status();
                case "POST /terrain-probe": return SetProbe(body);
                case "POST /terrain-quality": return Quality(body);
                case "POST /frame-cap": return FrameCap(body);
                case "POST /max-level": return MaxLevel(body);
                case "POST /ground": return Ground(body);
                case "POST /fog": return SetFog(body);
                case "GET /leaks": return Diagnostics.LeakWatch.Census();
                case "GET /leak-holders": return Diagnostics.LeakWatch.HoldersResult();
                case "POST /leak-holders": return Diagnostics.LeakWatch.RequestHolders(HolderQuery(body));
                case "GET /leak-fixes": return LeakFixes(null);
                case "POST /leak-fixes": return LeakFixes(body);
                default: return null;
            }
        }

        private static object Gpu() => new Dictionary<string, object>
        {
            { "ok", true },
            { "device", SystemInfo.graphicsDeviceType.ToString() }, { "deviceName", SystemInfo.graphicsDeviceName },
            { "deviceVersion", SystemInfo.graphicsDeviceVersion }, { "shaderLevel", SystemInfo.graphicsShaderLevel },
            { "vramMB", SystemInfo.graphicsMemorySize }, { "instancing", SystemInfo.supportsInstancing },
            { "computeShaders", SystemInfo.supportsComputeShaders }, { "asyncReadback", SystemInfo.supportsAsyncGPUReadback },
            { "bc5", SystemInfo.SupportsTextureFormat(TextureFormat.BC5) }, { "bc7", SystemInfo.SupportsTextureFormat(TextureFormat.BC7) },
            { "dxt5", SystemInfo.SupportsTextureFormat(TextureFormat.DXT5) }, { "r8", SystemInfo.SupportsTextureFormat(TextureFormat.R8) },
            { "probeShader", ShaderLibrary.Get(ProbeShader) != null }, { "terrainQuality", GameSettings.TERRAIN_SHADER_QUALITY },
            { "targetFrameRate", Application.targetFrameRate }, { "vSync", QualitySettings.vSyncCount },
        };

        private static object Status()
        {
            var list = new List<object>();
            foreach (PoolSlot s in PoolRegistry.Slots)
            {
                PQS pqs = s.Body != null && !s.IsParked ? s.Body.pqsController : null;
                if (pqs == null) continue;
                Material m = pqs.surfaceMaterial;
                list.Add(new Dictionary<string, object>
                {
                    { "slot", s.Definition.Slot }, { "name", s.Definition.InternalName }, { "body", s.Body.bodyDisplayName },
                    { "radius", s.Body.Radius }, { "shader", m != null ? m.shader.name : null },
                    { "planetOpacity", m != null && m.HasProperty("_PlanetOpacity") ? m.GetFloat("_PlanetOpacity") : (object)null },
                    { "probe", Saved.ContainsKey(s.Definition.Slot) }, { "maxLevel", pqs.maxLevel }, { "active", pqs.isActive },
                    // Aerial fog inputs (looks B5 step 4): the keyword, the material's density and ramp.
                    { "aerialOn", m != null && m.IsKeywordEnabled("AERIAL_ON") },
                    { "globalDensity", m != null && m.HasProperty("_globalDensity") ? m.GetFloat("_globalDensity") : (object)null },
                    { "fogRamp", m != null && m.HasProperty("_fogColorRamp") && m.GetTexture("_fogColorRamp") != null ? m.GetTexture("_fogColorRamp").name : null },
                    { "aerialMod", pqs.GetComponentsInChildren<PQSMod_AerialPerspectiveMaterial>(true).Length },
                });
            }
            Vector4 sun = Shader.GetGlobalVector("_sunLightDirection");
            var globals = new Dictionary<string, object>
            {
                { "globalDensity", Shader.GetGlobalFloat("_globalDensity") }, { "heightFallOff", Shader.GetGlobalFloat("_heightFallOff") },
                { "atmosphereDepth", Shader.GetGlobalFloat("_atmosphereDepth") }, { "cameraAltitude", Shader.GetGlobalFloat("_cameraAltitude") },
                { "heightDensityAtViewer", Shader.GetGlobalFloat("_heightDensityAtViewer") }, { "sunLightDirection", new[] { sun.x, sun.y, sun.z } },
            };
            return new Dictionary<string, object> { { "ok", true }, { "quality", GameSettings.TERRAIN_SHADER_QUALITY }, { "slots", list }, { "fogGlobals", globals } };
        }

        /// <summary>
        /// POST /fog {slot, aerial: on|off, strength}: switches the aerial fog keyword on the slot's live terrain material
        /// (ours or the donor, whichever the quality setting shows) and sets our shader's _FogStrength, for calibrating
        /// our fog against stock's (looks B5 step 4). The next re-skin puts the normal values back.
        /// </summary>
        private static object SetFog(IDictionary<string, object> body)
        {
            PoolSlot slot = PoolRegistry.Get((int)Num(body, "slot", 1));
            PQS pqs = slot?.Body != null && !slot.IsParked ? slot.Body.pqsController : null;
            Material m = pqs?.surfaceMaterial;
            if (m == null) return Refuse("No live terrain material in that slot.");
            string aerial = Str(body, "aerial");
            if (aerial == "on") { m.DisableKeyword("AERIAL_OFF"); m.EnableKeyword("AERIAL_ON"); }
            else if (aerial == "off") { m.DisableKeyword("AERIAL_ON"); m.EnableKeyword("AERIAL_OFF"); }
            if (Str(body, "strength") != null && m.HasProperty("_FogStrength")) m.SetFloat("_FogStrength", (float)Num(body, "strength", 1));
            return new Dictionary<string, object>
            {
                { "ok", true }, { "shader", m.shader.name }, { "aerialOn", m.IsKeywordEnabled("AERIAL_ON") },
                { "strength", m.HasProperty("_FogStrength") ? m.GetFloat("_FogStrength") : (object)null },
            };
        }

        private static object SetProbe(IDictionary<string, object> body)
        {
            PoolSlot slot = PoolRegistry.Get((int)Num(body, "slot", 1));
            PQS pqs = slot?.Body != null && !slot.IsParked ? slot.Body.pqsController : null;
            if (pqs == null) return Refuse("No live PQS in that slot.");
            int key = slot.Definition.Slot;
            bool on = Str(body, "on") != "false";
            if (!on)
            {
                if (Saved.TryGetValue(key, out Material[] old))
                {
                    Material probe = pqs.highQualitySurfaceMaterial;
                    pqs.highQualitySurfaceMaterial = old[0];
                    pqs.ultraQualitySurfaceMaterial = old[1];
                    Saved.Remove(key);
                    Reapply(pqs);
                    if (probe != null && probe != old[0]) UnityEngine.Object.Destroy(probe);
                }
                return Status();
            }
            Shader shader = ShaderLibrary.Get(ProbeShader);
            if (shader == null) return Refuse("The probe shader is not in the bundle or not supported here.");
            if (!Saved.ContainsKey(key))
            {
                Saved[key] = new[] { pqs.highQualitySurfaceMaterial, pqs.ultraQualitySurfaceMaterial };
                var m = new Material(shader) { name = "PG terrain probe " + slot.Definition.InternalName };
                pqs.highQualitySurfaceMaterial = m;
                pqs.ultraQualitySurfaceMaterial = m;
            }
            foreach (Material m in new[] { pqs.highQualitySurfaceMaterial, pqs.surfaceMaterial })
            {
                if (m == null || m.shader != shader) continue;
                m.SetFloat("_PGMode", (float)Num(body, "mode", m.GetFloat("_PGMode")));
                m.SetFloat("_PGTile", (float)Num(body, "tile", m.GetFloat("_PGTile")));
                m.SetFloat("_PGFade", (float)Num(body, "fade", m.GetFloat("_PGFade")));
            }
            if (pqs.surfaceMaterial == null || pqs.surfaceMaterial.shader != shader) Reapply(pqs);
            return Status();
        }

        /// <summary>Stock's quality pick into surfaceMaterial, then every quad gets it (RebuildSphere, as the re-skinner does).</summary>
        private static void Reapply(PQS pqs)
        {
            pqs.ApplyTerrainShaderSettings();
            if (pqs.isActive) pqs.RebuildSphere();
        }

        private static object Quality(IDictionary<string, object> body)
        {
            GameSettings.TERRAIN_SHADER_QUALITY = (int)Num(body, "level", GameSettings.TERRAIN_SHADER_QUALITY);
            foreach (PoolSlot s in PoolRegistry.Slots)
            {
                PQS pqs = s.Body != null && !s.IsParked ? s.Body.pqsController : null;
                if (pqs != null) Reapply(pqs);
            }
            return Status();
        }

        private static object FrameCap(IDictionary<string, object> body)
        {
            QualitySettings.vSyncCount = (int)Num(body, "vsync", 0);
            Application.targetFrameRate = (int)Num(body, "fps", -1);
            return Gpu();
        }

        /// <summary>Our ground shader on or off for slots re-skinned from now on (the donor otherwise); reports the loaded families.</summary>
        private static object Ground(IDictionary<string, object> body)
        {
            if (Str(body, "on") != null) GroundMaterials.Enabled = Str(body, "on") != "false";
            return new Dictionary<string, object> { { "ok", true }, { "enabled", GroundMaterials.Enabled }, { "available", GroundMaterials.Available },
                { "loadedFamilies", GroundMaterials.LoadedFamilies } };
        }

        private static object MaxLevel(IDictionary<string, object> body)
        {
            PoolSlot slot = PoolRegistry.Get((int)Num(body, "slot", 1));
            PQS pqs = slot?.Body != null && !slot.IsParked ? slot.Body.pqsController : null;
            if (pqs == null) return Refuse("No live PQS in that slot.");
            pqs.maxLevel = Math.Max(1, pqs.maxLevel + (int)Num(body, "delta", 1));
            if (pqs.isActive) pqs.RebuildSphere();
            return Status();
        }

        private static Diagnostics.LeakWatch.HolderQuery HolderQuery(IDictionary<string, object> body)
        {
            var q = new Diagnostics.LeakWatch.HolderQuery
            {
                Tags = new HashSet<string>((Str(body, "tags") ?? "parking.parkedVessel,parking.parkedProto,parking.restoredProto").Split(',')),
                Scope = Str(body, "scope") ?? "swaps",
                Depth = (int)Num(body, "depth", 6),
                GameDepth = (int)Num(body, "gameDepth", 12),
                System = Str(body, "system") == "true",
                MaxSteps = (int)Num(body, "maxSteps", 80000000),
            };
            string roots = Str(body, "rootTags");
            if (!string.IsNullOrEmpty(roots)) q.RootTags = new HashSet<string>(roots.Split(','));
            return q;
        }

        /// <summary>The leak fixes' dev switches (to compare with and without in one session) and what they did.</summary>
        private static object LeakFixes(IDictionary<string, object> body)
        {
            bool? Switch(string key)
            {
                string v = Str(body, key);
                if (v == null) return null;
                return v == "on" || v == "true";
            }
            StockFixes.SceneSwitchLeaks.SweepPartSets = Switch("partSets") ?? StockFixes.SceneSwitchLeaks.SweepPartSets;
            StockFixes.SceneSwitchLeaks.ClearFlightStateCache = Switch("flightStateCache") ?? StockFixes.SceneSwitchLeaks.ClearFlightStateCache;
            StockFixes.CommNetVesselLeak.CutNodeCallbacks = Switch("commNodes") ?? StockFixes.CommNetVesselLeak.CutNodeCallbacks;
            Swap.TravelTransaction.ReleaseAfterTrip = Switch("tripRelease") ?? Swap.TravelTransaction.ReleaseAfterTrip;
            StockFixes.SceneSwitchLeaks.ClearActiveVesselFI = Switch("activeVesselFI") ?? StockFixes.SceneSwitchLeaks.ClearActiveVesselFI;
            StockFixes.SceneSwitchLeaks.SweepDeadHandlers = Switch("deadHandlers") ?? StockFixes.SceneSwitchLeaks.SweepDeadHandlers;
            StockFixes.AlarmManeuverLeak.Enabled = Switch("alarmManeuvers") ?? StockFixes.AlarmManeuverLeak.Enabled;
            // Actions, to free in this session what ran with a switch off: the PartSet sweep and the dead-integrator clear (both
            // touch destroyed owners only), and the finished trip's objects.
            int swept = Str(body, "sweep") == "true" ? StockFixes.SceneSwitchLeaks.Sweep("dev route") : -1;
            bool fiCleared = Str(body, "sweep") == "true" && StockFixes.SceneSwitchLeaks.ClearDeadFlightIntegrator();
            object dropped = Str(body, "dropTrip") == "true" ? (object)(Swap.TravelTransaction.Instance?.DropTripObjects() ?? false) : null;
            return new Dictionary<string, object>
            {
                { "ok", true },
                { "partSets", StockFixes.SceneSwitchLeaks.SweepPartSets }, { "flightStateCache", StockFixes.SceneSwitchLeaks.ClearFlightStateCache },
                { "activeVesselFI", StockFixes.SceneSwitchLeaks.ClearActiveVesselFI }, { "activeVesselFICleared", fiCleared },
                { "deadHandlers", StockFixes.SceneSwitchLeaks.SweepDeadHandlers }, { "deadHandlersRemoved", StockFixes.SceneSwitchLeaks.DeadHandlersRemoved },
                { "activeVesselFISet", !ReferenceEquals(FlightIntegrator.ActiveVesselFI, null) }, { "tripDropped", dropped },
                { "commNodes", StockFixes.CommNetVesselLeak.CutNodeCallbacks }, { "tripRelease", Swap.TravelTransaction.ReleaseAfterTrip },
                { "partSetsRemoved", StockFixes.SceneSwitchLeaks.PartSetsRemoved }, { "lastSweepRemoved", StockFixes.SceneSwitchLeaks.LastSweepRemoved },
                { "lastSweepKept", StockFixes.SceneSwitchLeaks.LastSweepKept }, { "sweptNow", swept },
                { "flightStateCacheSet", FlightDriver.FlightStateCache != null },
                { "partSetSubscribers", SubscriberCount(GameEvents.onPartResourceFlowStateChange) },
                { "alarmManeuvers", StockFixes.AlarmManeuverLeak.Enabled }, { "alarmManeuversRemoved", StockFixes.AlarmManeuverLeak.Removed },
                { "alarmManeuversLastKept", StockFixes.AlarmManeuverLeak.LastKept }, { "maneuverAddedSubscribers", SubscriberCount2(GameEvents.onManeuverAdded) },
            };
        }

        /// <summary>How many handlers an event has (its private events list).</summary>
        private static int SubscriberCount<T>(EventData<T> evt) =>
            typeof(EventData<T>).GetField("events", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(evt) is System.Collections.IList l ? l.Count : -1;

        private static int SubscriberCount2<T1, T2>(EventData<T1, T2> evt) =>
            typeof(EventData<T1, T2>).GetField("events", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(evt) is System.Collections.IList l ? l.Count : -1;

        private static string Str(IDictionary<string, object> body, string key) =>
            body != null && body.TryGetValue(key, out object v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : null;

        private static double Num(IDictionary<string, object> body, string key, double fallback) =>
            double.TryParse(Str(body, key), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : fallback;

        private static Dictionary<string, object> Refuse(string reason) => new Dictionary<string, object> { { "ok", false }, { "reason", reason } };
    }
}
