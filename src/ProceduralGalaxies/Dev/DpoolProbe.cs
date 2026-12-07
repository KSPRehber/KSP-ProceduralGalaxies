#if PG_AGENT_BRIDGE
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.MapData;
using ProceduralGalaxies.Pool;
using UnityEngine;
using UnityEngine.Profiling;

namespace ProceduralGalaxies.Dev
{
    /// <summary>
    /// Dev routes for double pool step 6 (docs/double-pool-plan.md §6 measurements 3-5 and §7 `mem`, `career`, `mods`; driven by
    /// tools/ingame/dpool.py). Dev only (agent-bridge build). Refusals are <c>{ok:false, reason}</c>.
    /// <list type="bullet">
    /// <item>POST /perf/start {}: starts a sample (replacing a running one): every frame's interval, the script time of every
    /// physics step (TimingManager's FixedUpdate, from its first stage to its last), the time from each frame's first Update
    /// stage to its last LateUpdate stage (scripts and the engine work between them, no rendering), and Mono's collection
    /// count. GET /perf: the sample so far. POST /perf/stop {}: the same, then stops. Both also give the 12 longest frames
    /// (ms, frame number, whether a Mono collection fell into it), how many frames had a collection, and the longest frame
    /// without one.</item>
    /// <item>POST /perf/gc {}: one forced full collection, timed, then the finalizers, timed apart; memory after.</item>
    /// <item>POST /career/subject {body, experiment?, situation?, biome?, submit?}: the science subject KSP keys that experiment
    /// on for that body (default crewReport, InSpaceLow, no biome), as R&amp;D holds it: id, title, science, cap. Asking adds
    /// the subject to R&amp;D if it is new, as stock does when an experiment runs; submit &gt; 0 then adds that much data to it
    /// (career and science games).</item>
    /// <item>GET /compat/eve: EVE Redux's live cloud layers (its clouds manager's object list, by reflection): body, name,
    /// altitude, the body the layer resolved to, its main texture's name and whether it is alive, the shell radius; and the
    /// bodies of the layers in our stub.</item>
    /// <item>GET /compat/scatterer: for every non-star pool slot, Scatterer's planets-list entry as configured and as live (main
    /// sun, load distance, sun colour), the sun and colour our emitter should have given it, and the live sky manager (its
    /// sun and parent body) when the planet's effects are loaded.</item>
    /// </list>
    /// </summary>
    internal static class DpoolProbe
    {
        public static object Dispatch(string method, string path, IDictionary<string, object> body)
        {
            string key = method + " " + path;
            try
            {
                switch (key)
                {
                    case "POST /perf/start": return PerfSampler.Start();
                    case "GET /perf": return PerfSampler.Report(false);
                    case "POST /perf/stop": return PerfSampler.Report(true);
                    case "POST /perf/gc": return TimedGc();
                    case "POST /career/subject": return Subject(body);
                    case "GET /compat/eve": return Eve();
                    case "GET /compat/scatterer": return Scatterer();
                    default: return null;
                }
            }
            catch (Exception e)
            {
                Log.Error("Double pool probe " + key + " threw: " + e);
                return Refuse(e.GetType().Name + ": " + e.Message);
            }
        }

        // ------------------------------------------------------------------ GC

        private static object TimedGc()
        {
            long before = GC.GetTotalMemory(false);
            var sw = Stopwatch.StartNew();
            GC.Collect();
            double collectMs = sw.Elapsed.TotalMilliseconds;
            sw.Restart();
            GC.WaitForPendingFinalizers();
            double finalizersMs = sw.Elapsed.TotalMilliseconds;
            var d = Ok("Collected");
            d["collectMs"] = collectMs;
            d["finalizersMs"] = finalizersMs;
            d["gcBefore"] = before;
            d["gcAfter"] = GC.GetTotalMemory(false);
            d["monoUsed"] = Profiler.GetMonoUsedSizeLong();
            d["monoHeap"] = Profiler.GetMonoHeapSizeLong();
            d["unityAllocated"] = Profiler.GetTotalAllocatedMemoryLong();
            d["unityReserved"] = Profiler.GetTotalReservedMemoryLong();
            return d;
        }

        // ------------------------------------------------------------------ career

        private static object Subject(IDictionary<string, object> body)
        {
            string name = Str(body, "body");
            CelestialBody b = string.IsNullOrEmpty(name) ? null : FlightGlobals.GetBodyByName(name);
            if (b == null) return Refuse("No body named '" + name + "'.");
            string expId = Str(body, "experiment") ?? "crewReport";
            ScienceExperiment exp = ResearchAndDevelopment.GetExperiment(expId);
            if (exp == null) return Refuse("No experiment '" + expId + "'.");
            string sitText = Str(body, "situation") ?? "InSpaceLow";
            ExperimentSituations sit;
            try
            {
                sit = (ExperimentSituations)Enum.Parse(typeof(ExperimentSituations), sitText, true);
            }
            catch (ArgumentException)
            {
                return Refuse("situation must be SrfLanded, SrfSplashed, FlyingLow, FlyingHigh, InSpaceLow or InSpaceHigh.");
            }
            string biome = Str(body, "biome") ?? "";
            ScienceSubject s = ResearchAndDevelopment.GetExperimentSubject(exp, sit, b, biome, biome);
            double submit = Num(body, "submit", 0);
            float added = 0;
            if (submit > 0)
            {
                if (ResearchAndDevelopment.Instance == null) return Refuse("No R&D in this game or scene (career and science games).");
                added = ResearchAndDevelopment.Instance.SubmitScienceData((float)submit, s);
                Log.Info("Double pool probe: " + submit + " data submitted to " + s.id + " (+" + added + " science)");
            }
            PoolSlot slot = PoolRegistry.Find(b);
            var d = Ok(s.id);
            d["id"] = s.id;
            d["title"] = s.title;
            d["science"] = s.science;
            d["scienceCap"] = s.scienceCap;
            d["subjectValue"] = s.subjectValue;
            d["added"] = added;
            d["body"] = b.bodyName;
            d["displayName"] = b.displayName;
            d["slot"] = slot != null ? (object)slot.Definition.Slot : null;
            d["group"] = slot != null ? (object)slot.Definition.Group : null;
            d["live"] = slot?.CurrentId?.ToString();
            d["rndScience"] = ResearchAndDevelopment.Instance != null ? (object)ResearchAndDevelopment.Instance.Science : null;
            return d;
        }

        // ------------------------------------------------------------------ EVE (R3)

        private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

        private static object Eve()
        {
            var d = Ok("eve");
            d["present"] = Compat.EveClouds.Present;
            d["active"] = Compat.EveClouds.Active;
            d["emitted"] = Compat.EveClouds.LayerCount;
            d["setupMs"] = Compat.EveClouds.LastSetupMs;
            d["failure"] = Compat.EveClouds.Failure;
            var stub = new List<object>();
            foreach (UrlDir.UrlConfig c in GameDatabase.Instance.GetConfigs("EVE_CLOUDS"))
                if (c?.parent != null && c.parent.url == "ProceduralGalaxies/Compat/EVE")
                    foreach (ConfigNode n in c.config.GetNodes("OBJECT")) stub.Add(n.GetValue("body"));
            d["stubBodies"] = stub;
            Type manager = FindType("Atmosphere", "Atmosphere.CloudsManager");
            if (manager == null)
            {
                d["objects"] = new List<object>();
                d["reason"] = "EVE's clouds manager is not loaded.";
                return d;
            }
            FieldInfo listField = manager.BaseType?.GetField("ObjectList", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            var rows = new List<object>();
            if (!(listField?.GetValue(null) is IList objects))
            {
                d["objects"] = rows;
                d["reason"] = "No ObjectList on EVE's clouds manager (another EVE build?).";
                return d;
            }
            foreach (object o in objects)
            {
                var row = new Dictionary<string, object>();
                rows.Add(row);
                if (!(o is UnityEngine.Object uo) || uo == null)
                {
                    row["alive"] = false;
                    continue;
                }
                Type t = o.GetType();
                string bodyName = t.GetProperty("Body")?.GetValue(o, null) as string;
                CelestialBody resolved = Field(o, "celestialBody") as CelestialBody;
                object layer = Field(o, "layer2D");
                Material mat = layer != null ? Field(layer, "CloudMaterial") as Material : null;
                Texture tex = mat != null && mat.HasProperty("_MainTex") ? mat.GetTexture("_MainTex") : null;
                GameObject mesh = layer != null ? Field(layer, "CloudMesh") as GameObject : null;
                PoolSlot slot = PoolRegistry.FindByName(bodyName ?? "");
                row["alive"] = true;
                row["body"] = bodyName;
                row["name"] = t.GetProperty("Name")?.GetValue(o, null) as string;
                row["group"] = slot != null ? (object)slot.Definition.Group : null;
                row["altitude"] = Field(o, "altitude");
                row["resolved"] = resolved != null ? resolved.bodyName : null;
                row["bodyRadius"] = resolved != null ? (object)resolved.Radius : null;
                row["layer2D"] = layer != null;
                row["shellRadius"] = layer != null ? Field(layer, "radius") : null;
                row["material"] = mat != null;
                row["texture"] = tex != null ? tex.name : null;
                row["textureAlive"] = tex != null;
                row["textureSize"] = tex != null ? tex.width + "x" + tex.height : null;
                row["mesh"] = mesh != null;
                row["meshActive"] = mesh != null && mesh.activeInHierarchy;
            }
            d["objects"] = rows;
            return d;
        }

        // ------------------------------------------------------------------ Scatterer (R4)

        private static object Scatterer()
        {
            var d = Ok("scatterer");
            d["present"] = Compat.ScattererAtmo.Present;
            d["active"] = Compat.ScattererAtmo.Active;
            d["failure"] = Compat.ScattererAtmo.Failure;
            d["atmoNodes"] = Compat.ScattererAtmo.AtmoCount;
            d["scene"] = HighLogic.LoadedScene.ToString();

            var config = new Dictionary<string, ConfigNode>();
            ConfigNode[] lists = GameDatabase.Instance.GetConfigNodes("Scatterer_planetsList");
            ConfigNode bodies = lists.Length > 0 ? lists[0].GetNode("scattererCelestialBodies") : null;
            if (bodies != null)
                foreach (ConfigNode i in bodies.GetNodes("Item"))
                {
                    string n = i.GetValue("celestialBodyName");
                    if (n != null && !config.ContainsKey(n)) config[n] = i;
                }

            var live = new Dictionary<string, object>();
            Type st = FindType("Scatterer", "Scatterer.Scatterer");
            object instance = st?.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null, null);
            object reader = instance?.GetType().GetField("planetsConfigsReader")?.GetValue(instance);
            if (reader?.GetType().GetField("scattererCelestialBodies")?.GetValue(reader) is IList entries)
                foreach (object e in entries)
                {
                    string n = e?.GetType().GetField("celestialBodyName")?.GetValue(e) as string;
                    if (n != null && !live.ContainsKey(n)) live[n] = e;
                }
            d["instance"] = instance != null;
            d["liveEntries"] = live.Count;

            var colour = new Dictionary<int, string>();
            var rows = new List<object>();
            foreach (PoolSlot s in PoolRegistry.Slots)
            {
                if (s.Definition.IsStar) continue;
                int g = s.Definition.Group;
                if (!colour.ContainsKey(g)) colour[g] = SunColour(g);
                string name = s.Definition.InternalName;
                var row = new Dictionary<string, object>
                {
                    { "slot", s.Definition.Slot }, { "name", name }, { "group", g }, { "parked", s.IsParked },
                    { "atmosphere", s.Body != null && !s.IsParked && s.Body.atmosphere },
                    { "wantSun", PoolRegistry.ProxyOf(g)?.Definition.InternalName }, { "wantSunColor", colour[g] },
                };
                if (config.TryGetValue(name, out ConfigNode item))
                {
                    row["configSun"] = item.GetValue("mainSunCelestialBody");
                    row["configLoadDistance"] = item.GetValue("loadDistance");
                    row["configSunColor"] = item.GetValue("sunColor");
                }
                if (live.TryGetValue(name, out object e))
                {
                    Type t = e.GetType();
                    row["liveSun"] = t.GetField("mainSunCelestialBody")?.GetValue(e) as string;
                    row["liveLoadDistance"] = t.GetField("loadDistance")?.GetValue(e);
                    row["liveSunColor"] = t.GetField("sunColor")?.GetValue(e) is Color c ? C(c) : null;
                    row["liveActive"] = t.GetField("active")?.GetValue(e);
                    row["liveFound"] = t.GetField("isFound")?.GetValue(e);
                    object pm = t.GetField("prolandManager")?.GetValue(e);
                    if (pm != null)
                    {
                        Type pt = pm.GetType();
                        row["managerSun"] = (pt.GetField("sunCelestialBody")?.GetValue(pm) as CelestialBody)?.bodyName;
                        row["managerParent"] = (pt.GetField("parentCelestialBody")?.GetValue(pm) as CelestialBody)?.bodyName;
                        row["managerSunColor"] = pt.GetField("sunColor")?.GetValue(pm) is Color mc ? C(mc) : null;
                        row["managerSky"] = pt.GetField("skyNode")?.GetValue(pm) != null;
                    }
                }
                rows.Add(row);
            }
            d["slots"] = rows;
            return d;
        }

        /// <summary>The sun colour our Scatterer emitter gives a group's planets (as <c>ScattererAtmo.SunColor</c>), "r,g,b".</summary>
        private static string SunColour(int group)
        {
            KspBodySpec star = Swap.SkinApplier.StarSpecOf(group);
            if (star?.Star == null) return "1,1,1";
            SrgbColor c = StarColor.FromTemperature(star.Star.TemperatureK);
            double m = Math.Max(c.R, Math.Max(c.G, c.B));
            return m > 0 ? R(c.R / m) + "," + R(c.G / m) + "," + R(c.B / m) : "1,1,1";
        }

        // ------------------------------------------------------------------ helpers

        private static Type FindType(string assembly, string name)
        {
            foreach (AssemblyLoader.LoadedAssembly a in AssemblyLoader.loadedAssemblies)
                if (a?.assembly != null && a.name == assembly)
                {
                    Type t = a.assembly.GetType(name);
                    if (t != null) return t;
                }
            return null;
        }

        private static object Field(object o, string name)
        {
            for (Type t = o?.GetType(); t != null; t = t.BaseType)
            {
                FieldInfo f = t.GetField(name, Any | BindingFlags.DeclaredOnly);
                if (f != null) return f.GetValue(o);
            }
            return null;
        }

        private static string C(Color c) => R(c.r) + "," + R(c.g) + "," + R(c.b);

        private static string R(double v) => v.ToString("R", CultureInfo.InvariantCulture);

        private static string Str(IDictionary<string, object> body, string key) =>
            body != null && body.TryGetValue(key, out object v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : null;

        private static double Num(IDictionary<string, object> body, string key, double fallback) =>
            double.TryParse(Str(body, key), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : fallback;

        internal static Dictionary<string, object> Ok(string message) => new Dictionary<string, object> { { "ok", true }, { "message", message } };

        private static Dictionary<string, object> Refuse(string reason) => new Dictionary<string, object> { { "ok", false }, { "reason", reason } };
    }

    /// <summary>
    /// Frame and physics-step timing for POST /perf/start (dev only). The frame interval comes from this object's own Update;
    /// the step and update times from handlers on TimingManager's first and last stages (M1-VERIFY: Timing0 runs before every
    /// default-order script and Timing5 after, as their stage names say; the script execution order is set in KSP's project
    /// settings, not in code). Lives across scene changes, but a sample is meant to stay in one scene.
    /// </summary>
    internal sealed class PerfSampler : MonoBehaviour
    {
        private static PerfSampler instance;
        private readonly List<float> frames = new List<float>(1 << 16);
        private readonly List<float> steps = new List<float>(1 << 15);
        private readonly List<float> updates = new List<float>(1 << 16);
        private readonly Stopwatch step = new Stopwatch(), update = new Stopwatch();
        private float started;
        private int gcStart, gcLast;
        private bool first = true;
        // Every frame interval with the frame number and whether a Mono collection fell into it (a collection stops every
        // thread: those frames are the collector's, whatever else ran), to split long frames into the two kinds.
        private readonly List<int> frameNumbers = new List<int>(1 << 16);
        private readonly List<bool> frameCollected = new List<bool>(1 << 16);
        // Per frame number: the Update-to-LateUpdate time and the physics steps' time, so a long frame shows whether its time was
        // in scripts or elsewhere (rendering, the end of the frame, a collection).
        private readonly Dictionary<int, float> updateByFrame = new Dictionary<int, float>(1 << 12);
        private readonly Dictionary<int, float> stepsByFrame = new Dictionary<int, float>(1 << 12);

        internal static object Start()
        {
            if (instance != null) instance.Stop();
            var go = new GameObject("PG PerfSampler");
            DontDestroyOnLoad(go);
            instance = go.AddComponent<PerfSampler>();
            instance.started = Time.realtimeSinceStartup;
            instance.gcStart = GC.CollectionCount(0);
            instance.gcLast = instance.gcStart;
            TimingManager.FixedUpdateAdd(TimingManager.TimingStage.ObscenelyEarly, instance.StepStart);
            TimingManager.FixedUpdateAdd(TimingManager.TimingStage.BetterLateThanNever, instance.StepEnd);
            TimingManager.UpdateAdd(TimingManager.TimingStage.ObscenelyEarly, instance.UpdateStart);
            TimingManager.LateUpdateAdd(TimingManager.TimingStage.BetterLateThanNever, instance.LateEnd);
            Log.Info("Perf sample started in " + HighLogic.LoadedScene);
            return DpoolProbe.Ok("Sampling; GET /perf for the numbers so far, POST /perf/stop to end.");
        }

        internal static object Report(bool stop)
        {
            if (instance == null)
            {
                var none = DpoolProbe.Ok("No sample; POST /perf/start first.");
                none["running"] = false;
                return none;
            }
            PerfSampler s = instance;
            var d = DpoolProbe.Ok(stop ? "Stopped" : "Sampling");
            d["running"] = !stop;
            d["seconds"] = Time.realtimeSinceStartup - s.started;
            d["scene"] = HighLogic.LoadedScene.ToString();
            d["frames"] = Stats(s.frames, true);
            d["fixed"] = Stats(s.steps, false);
            d["update"] = Stats(s.updates, false);
            d["gcCollections"] = GC.CollectionCount(0) - s.gcStart;
            d["longest"] = s.Longest(12);
            d["framesWithCollection"] = s.frameCollected.FindAll(c => c).Count;
            d["maxMsWithoutCollection"] = s.MaxWithout();
            d["targetFrameRate"] = Application.targetFrameRate;
            d["vSyncCount"] = QualitySettings.vSyncCount;
            d["fixedDeltaTime"] = Time.fixedDeltaTime;
            d["maximumDeltaTime"] = Time.maximumDeltaTime;
            d["timeScale"] = Time.timeScale;
            d["loadedVessels"] = FlightGlobals.VesselsLoaded != null ? FlightGlobals.VesselsLoaded.Count : 0;
            if (stop) s.Stop();
            return d;
        }

        private void Stop()
        {
            TimingManager.FixedUpdateRemove(TimingManager.TimingStage.ObscenelyEarly, StepStart);
            TimingManager.FixedUpdateRemove(TimingManager.TimingStage.BetterLateThanNever, StepEnd);
            TimingManager.UpdateRemove(TimingManager.TimingStage.ObscenelyEarly, UpdateStart);
            TimingManager.LateUpdateRemove(TimingManager.TimingStage.BetterLateThanNever, LateEnd);
            if (instance == this) instance = null;
            Destroy(gameObject);
        }

        private void Update()
        {
            int gc = GC.CollectionCount(0);
            bool collected = gc != gcLast;
            gcLast = gc;
            if (first) first = false; // the first interval spans the start
            else
            {
                frames.Add(Time.unscaledDeltaTime * 1000f);
                frameNumbers.Add(Time.frameCount);
                frameCollected.Add(collected);
            }
        }

        private void StepStart() => step.Restart();

        private void StepEnd()
        {
            if (step.IsRunning)
            {
                float ms = (float)step.Elapsed.TotalMilliseconds;
                steps.Add(ms);
                stepsByFrame[Time.frameCount] = (stepsByFrame.TryGetValue(Time.frameCount, out float sum) ? sum : 0) + ms;
            }
            step.Reset();
        }

        private void UpdateStart() => update.Restart();

        private void LateEnd()
        {
            if (update.IsRunning)
            {
                float ms = (float)update.Elapsed.TotalMilliseconds;
                updates.Add(ms);
                updateByFrame[Time.frameCount] = ms;
            }
            update.Reset();
        }

        private void OnDestroy()
        {
            if (instance == this) instance = null;
        }

        /// <summary>The <paramref name="n"/> longest frame intervals: ms, frame number, whether a collection fell into it.</summary>
        private List<object> Longest(int n)
        {
            var idx = new List<int>(frames.Count);
            for (int i = 0; i < frames.Count; i++) idx.Add(i);
            idx.Sort((a, b) => frames[b].CompareTo(frames[a]));
            var list = new List<object>();
            for (int k = 0; k < Math.Min(n, idx.Count); k++)
            {
                int i = idx[k];
                // The interval read at frame N is frame N-1's: its scripts and physics steps.
                int f = frameNumbers[i] - 1;
                list.Add(new Dictionary<string, object>
                {
                    { "ms", frames[i] }, { "frame", frameNumbers[i] }, { "collection", frameCollected[i] },
                    { "updateMs", updateByFrame.TryGetValue(f, out float u) ? (object)u : null },
                    { "stepsMs", stepsByFrame.TryGetValue(f, out float st) ? (object)st : null },
                });
            }
            return list;
        }

        private double MaxWithout()
        {
            double max = 0;
            for (int i = 0; i < frames.Count; i++)
                if (!frameCollected[i] && frames[i] > max) max = frames[i];
            return max;
        }

        /// <summary>Count, mean, p50, p95, p99 and max in ms; for frames also the count over 33, 50 and 100 ms.</summary>
        private static Dictionary<string, object> Stats(List<float> values, bool spikes)
        {
            var a = values.ToArray();
            Array.Sort(a);
            int n = a.Length;
            double sum = 0;
            int over33 = 0, over50 = 0, over100 = 0;
            foreach (float v in a)
            {
                sum += v;
                if (v > 33.3f) over33++;
                if (v > 50f) over50++;
                if (v > 100f) over100++;
            }
            Func<double, object> q = f => n == 0 ? null : (object)(double)a[Math.Min(n - 1, (int)(f * n))];
            var d = new Dictionary<string, object>
            {
                { "count", n }, { "meanMs", n == 0 ? null : (object)(sum / n) }, { "totalMs", sum },
                { "p50Ms", q(0.5) }, { "p95Ms", q(0.95) }, { "p99Ms", q(0.99) }, { "maxMs", n == 0 ? null : (object)(double)a[n - 1] },
            };
            if (spikes)
            {
                d["over33"] = over33;
                d["over50"] = over50;
                d["over100"] = over100;
            }
            return d;
        }
    }
}
#endif
