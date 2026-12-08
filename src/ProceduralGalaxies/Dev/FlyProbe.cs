#if PG_AGENT_BRIDGE
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using ProceduralGalaxies.Experimental;
using ProceduralGalaxies.Pool;
using ProceduralGalaxies.Stars;
using UnityEngine;

namespace ProceduralGalaxies.Dev
{
    /// <summary>
    /// Dev only: the flying plan's step 0b probes (docs/flying-plan.md, <c>tools/ingame/fly0.py</c>), on exp-root's build.
    /// <list type="bullet">
    /// <item>POST /fly/target {body, x, y, z} (world-axis offset in metres from the body; body "root" = the placeholder root):
    /// an empty point as the active vessel's target (F0.9). {clear: true} removes it. GET /fly/target: what stock holds.</item>
    /// <item>POST /fly/sas {mode}: the active vessel's SAS mode (Target, Prograde, StabilityAssist...); GET /fly/sas: mode and
    /// the angle between the vessel's forward axis and the target direction.</item>
    /// <item>POST /fly/state {ref, px, py, pz, vx, vy, vz}: the active vessel's orbit from a state relative to the reference
    /// body ("root", "kerbol" or a body name), in KSP's orbit frame.</item>
    /// <item>POST /fly/sample {frames}: frame times and the error lines logged while sampling.</item>
    /// <item>POST /fly/warp {index, instant}; GET /fly/warp: rate, UT step and the active vessel's movement per frame.</item>
    /// <item>POST /fly/spawn {kind: asteroid | comet}: stock's discoverable-object spawner; POST /fly/sentinel: stock's
    /// Sentinel body walk and scan check for every vessel orbiting Kerbol.</item>
    /// <item>GET /fly/heat: the active vessel's sun, distances, flux and temperatures, flagging non-finite values (R7).</item>
    /// <item>GET /fly/blueshift: what Blueshift (if installed) exposes on its scenario, and its verdict for the active vessel.</item>
    /// </list>
    /// </summary>
    internal static class FlyProbe
    {
        public static object Dispatch(string method, string path, IDictionary<string, object> body)
        {
            switch (method + " " + path)
            {
                case "POST /fly/target": return SetTarget(body);
                case "GET /fly/target": return TargetState();
                case "POST /fly/sas": return SetSas(body);
                case "GET /fly/sas": return SasState();
                case "POST /fly/state": return SetState(body);
                case "POST /fly/sample": return FlySampler.Start(Int(body, "frames", 300));
                case "GET /fly/sample": return FlySampler.Report();
                case "POST /fly/warp": return SetWarp(body);
                case "GET /fly/warp": return FlySampler.WarpReport();
                case "POST /fly/spawn": return Spawn(body);
                case "POST /fly/sentinel": return Sentinel();
                case "GET /fly/heat": return Heat();
                case "GET /fly/blueshift": return Blueshift();
                default: return null;
            }
        }

        private static CelestialBody Body(string name)
        {
            if (string.IsNullOrEmpty(name) || name == "root") return OriginRoot.Body ?? FlightGlobals.Bodies[0];
            if (name == "kerbol") return FlightGlobals.Bodies[0];
            if (int.TryParse(name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int g)) return PoolRegistry.ProxyOf(g)?.Body;
            return FlightGlobals.Bodies.FirstOrDefault(b => b != null && (b.bodyName == name || b.name == name));
        }

        // F0.9: an empty point as a target.
        private static object SetTarget(IDictionary<string, object> body)
        {
            if (!HighLogic.LoadedSceneIsFlight || FlightGlobals.ActiveVessel == null) return Refuse("Only in flight.");
            if (Str(body, "clear") == "true")
            {
                FlightGlobals.fetch.SetVesselTarget(null, true);
                EmptyTarget.Remove();
                return Ok("cleared");
            }
            CelestialBody b = Body(Str(body, "body"));
            if (b == null) return Refuse("No such body.");
            var offset = new Vector3d(Dbl(body, "x", 0), Dbl(body, "y", 0), Dbl(body, "z", 0));
            EmptyTarget t = EmptyTarget.Place(b, offset);
            FlightGlobals.fetch.SetVesselTarget(t, true);
            return TargetState();
        }

        private static Dictionary<string, object> TargetState()
        {
            Vessel v = FlightGlobals.ActiveVessel;
            var d = new Dictionary<string, object> { { "ok", true } };
            ITargetable t = FlightGlobals.fetch != null ? FlightGlobals.fetch.VesselTarget : null;
            d["stockTarget"] = t == null ? null : t.GetType().Name + " " + t.GetName();
            d["vesselTarget"] = v != null && v.targetObject != null ? v.targetObject.GetType().Name + " " + v.targetObject.GetName() : null;
            EmptyTarget e = EmptyTarget.Current;
            if (e != null && v != null)
            {
                Vector3d to = e.WorldPosition - v.GetWorldPos3D();
                d["empty"] = new Dictionary<string, object> { { "body", e.Anchor?.bodyName }, { "distanceM", to.magnitude }, { "transformOk", e.GetTransform() != null } };
            }
            return d;
        }

        private static object SetSas(IDictionary<string, object> body)
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null) return Refuse("No active vessel.");
            string mode = Str(body, "mode") ?? "Target";
            if (!Enum.TryParse(mode, out VesselAutopilot.AutopilotMode m)) return Refuse("Unknown mode " + mode);
            v.ActionGroups.SetGroup(KSPActionGroup.SAS, true);
            bool can = v.Autopilot.CanSetMode(m);
            bool set = can && v.Autopilot.SetMode(m);
            var d = SasState();
            d["canSet"] = can;
            d["set"] = set;
            return d;
        }

        private static Dictionary<string, object> SasState()
        {
            Vessel v = FlightGlobals.ActiveVessel;
            var d = new Dictionary<string, object> { { "ok", v != null } };
            if (v == null) return d;
            d["sas"] = v.ActionGroups[KSPActionGroup.SAS];
            d["mode"] = v.Autopilot.Mode.ToString();
            ITargetable t = v.targetObject;
            if (t != null && t.GetTransform() != null)
            {
                Vector3 dir = (t.GetTransform().position - v.transform.position).normalized;
                d["angleToTargetDeg"] = Vector3.Angle(v.transform.up, dir);
            }
            return d;
        }

        // A state relative to a reference body, for straight drive paths and far placements.
        private static object SetState(IDictionary<string, object> body)
        {
            if (!HighLogic.LoadedSceneIsFlight || FlightGlobals.ActiveVessel == null) return Refuse("Only in flight.");
            CelestialBody b = Body(Str(body, "ref") ?? "root");
            if (b == null) return Refuse("No such body.");
            double ut = Planetarium.GetUniversalTime();
            var pos = new Vector3d(Dbl(body, "px", 0), Dbl(body, "py", 0), Dbl(body, "pz", 0));
            var vel = new Vector3d(Dbl(body, "vx", 0), Dbl(body, "vy", 0), Dbl(body, "vz", 0));
            if (Str(body, "fromStar") != null)
            {
                // Position and velocity relative to a star that orbits b: add the star's own state about b.
                CelestialBody s = Body(Str(body, "fromStar"));
                if (s == null || s.orbit == null || s.referenceBody != b) return Refuse("fromStar must orbit the reference body.");
                pos += s.orbit.getRelativePositionAtUT(ut);
                vel += s.orbit.getOrbitalVelocityAtUT(ut);
            }
            var o = new Orbit();
            o.UpdateFromStateVectors(pos, vel, b, ut);
            if (!(o.semiMajorAxis != 0 && !double.IsNaN(o.eccentricity))) return Refuse("Orbit not finite: sma " + o.semiMajorAxis + " ecc " + o.eccentricity);
            TimeWarp.SetRate(0, true);
            FlightGlobals.fetch.SetShipOrbit(b.flightGlobalsIndex, o.eccentricity, o.semiMajorAxis, o.inclination, o.LAN, o.meanAnomalyAtEpoch, o.argumentOfPeriapsis, 0);
            PhysicsFixes.FrameSafety.AfterSwap();
            Vessel v = FlightGlobals.ActiveVessel;
            return new Dictionary<string, object>
            {
                { "ok", true }, { "ref", b.bodyName }, { "sma", v.orbit.semiMajorAxis }, { "ecc", v.orbit.eccentricity },
                { "speedMps", v.orbit.getOrbitalVelocityAtUT(ut).magnitude }, { "fromRefM", v.orbit.getRelativePositionAtUT(ut).magnitude },
                { "mainBody", v.mainBody?.bodyName },
            };
        }

        private static object SetWarp(IDictionary<string, object> body)
        {
            int index = Int(body, "index", 0);
            bool instant = Str(body, "instant") != "false";
            TimeWarp.SetRate(index, instant);
            FlySampler.ResetWarp();
            return new Dictionary<string, object> { { "ok", true }, { "asked", index }, { "instant", instant }, { "rate", TimeWarp.CurrentRate }, { "index", TimeWarp.CurrentRateIndex } };
        }

        // R5: stock spawners and Sentinel's body walk with the root present.
        private static object Spawn(IDictionary<string, object> body)
        {
            var s = UnityEngine.Object.FindObjectOfType<ScenarioDiscoverableObjects>();
            if (s == null) return Refuse("No ScenarioDiscoverableObjects in this scene.");
            int before = FlightGlobals.Vessels.Count;
            string kind = Str(body, "kind") ?? "asteroid";
            try
            {
                if (kind == "comet") s.SpawnComet();
                else s.SpawnAsteroid();
            }
            catch (Exception e)
            {
                return Refuse(kind + " spawn threw " + e.GetType().Name + ": " + e.Message);
            }
            var added = new List<object>();
            for (int i = before; i < FlightGlobals.Vessels.Count; i++)
            {
                Vessel v = FlightGlobals.Vessels[i];
                added.Add(new Dictionary<string, object> { { "name", v.vesselName }, { "type", v.vesselType.ToString() }, { "ref", v.orbit?.referenceBody?.bodyName }, { "sma", v.orbit?.semiMajorAxis } });
            }
            return new Dictionary<string, object> { { "ok", true }, { "kind", kind }, { "added", added } };
        }

        private static object Sentinel()
        {
            var rows = new List<object>();
            int threw = 0;
            foreach (Vessel v in FlightGlobals.Vessels)
            {
                if (v?.orbit == null || v.orbit.referenceBody != Planetarium.fetch.Sun) continue;
                var row = new Dictionary<string, object> { { "vessel", v.vesselName } };
                try
                {
                    bool found = SentinelMission.SentinelUtilities.FindInnerAndOuterBodies(v.orbit.semiMajorAxis, out CelestialBody inner, out CelestialBody outer);
                    row["found"] = found;
                    row["inner"] = inner?.bodyName;
                    row["outer"] = outer?.bodyName;
                    row["canScan"] = SentinelMission.SentinelUtilities.SentinelCanScan(v, inner, outer);
                }
                catch (Exception e)
                {
                    threw++;
                    row["error"] = e.GetType().Name + ": " + e.Message;
                }
                rows.Add(row);
            }
            return new Dictionary<string, object> { { "ok", true }, { "checked", rows.Count }, { "threw", threw }, { "rows", rows.Take(12).ToList() } };
        }

        // R7: what the active vessel reads for its sun far from home.
        private static object Heat()
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null) return Refuse("No active vessel.");
            var values = new Dictionary<string, object>();
            var bad = new List<string>();
            void Put(string k, double x)
            {
                values[k] = double.IsNaN(x) ? "NaN" : double.IsInfinity(x) ? (x > 0 ? "Infinity" : "-Infinity") : (object)x;
                if (double.IsNaN(x) || double.IsInfinity(x)) bad.Add(k);
            }
            Put("distanceToSun", v.distanceToSun);
            Put("solarFlux", v.solarFlux);
            Put("externalTemperature", v.externalTemperature);
            Put("fromKerbolM", (v.GetWorldPos3D() - FlightGlobals.Bodies[0].position).magnitude);
            CelestialBody sun = Sun.Instance != null ? Sun.Instance.sun : null;
            if (sun != null) Put("fromSunInstanceM", (v.GetWorldPos3D() - sun.position).magnitude);
            double maxTemp = 0, maxSkin = 0;
            foreach (Part p in v.parts)
            {
                maxTemp = Math.Max(maxTemp, p.temperature);
                maxSkin = Math.Max(maxSkin, p.skinTemperature);
                if (double.IsNaN(p.temperature) || double.IsInfinity(p.temperature)) bad.Add("part " + p.partInfo?.name + " temperature");
            }
            Put("maxPartTemp", maxTemp);
            Put("maxSkinTemp", maxSkin);
            return new Dictionary<string, object>
            {
                { "ok", true }, { "mainBody", v.mainBody?.bodyName }, { "activeStar", ActiveStar.ForVessel(v)?.bodyName },
                { "sunInstance", sun?.bodyName }, { "values", values }, { "nonFinite", bad },
            };
        }

        // F0.8: Blueshift's view of where the vessel is (read for behaviour only, by reflection; no code copied).
        private static object Blueshift()
        {
            Type t = AccessTools.TypeByName("Blueshift.BlueshiftScenario");
            if (t == null) return new Dictionary<string, object> { { "ok", true }, { "installed", false } };
            var d = new Dictionary<string, object> { { "ok", true }, { "installed", true } };
            object inst = null;
            foreach (FieldInfo f in t.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
                if (t.IsAssignableFrom(f.FieldType)) inst = f.GetValue(null);
            if (inst == null) inst = UnityEngine.Object.FindObjectOfType(t);
            d["instance"] = inst != null;
            var fields = new Dictionary<string, object>();
            foreach (FieldInfo f in t.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static))
            {
                if (f.IsStatic == false && inst == null) continue;
                object val;
                try { val = f.GetValue(f.IsStatic ? null : inst); }
                catch { continue; }
                fields[f.Name] = Describe(val);
            }
            d["fields"] = fields;
            var verdicts = new Dictionary<string, object>();
            Vessel v = FlightGlobals.ActiveVessel;
            if (inst != null && v != null)
                foreach (MethodInfo m in t.GetMethods(BindingFlags.Public | BindingFlags.Instance))
                {
                    ParameterInfo[] ps = m.GetParameters();
                    if (ps.Length != 1 || ps[0].ParameterType != typeof(Vessel) || m.ReturnType == typeof(void)) continue;
                    try { verdicts[m.Name] = Describe(m.Invoke(inst, new object[] { v })); }
                    catch (Exception e) { verdicts[m.Name] = "threw " + (e.InnerException ?? e).GetType().Name; }
                }
            d["vesselVerdicts"] = verdicts;
            return d;
        }

        private static object Describe(object val)
        {
            if (val == null) return null;
            if (val is double dv) return double.IsInfinity(dv) || double.IsNaN(dv) ? dv.ToString(CultureInfo.InvariantCulture) : (object)dv;
            if (val is float || val is int || val is bool || val is string || val is long) return val;
            if (val is Enum) return val.ToString();
            if (val is CelestialBody cb) return "body " + cb.bodyName;
            if (val is System.Collections.IDictionary dict)
            {
                var items = new List<string>();
                foreach (System.Collections.DictionaryEntry e in dict)
                {
                    if (items.Count >= 12) break;
                    items.Add(Describe(e.Key) + " = " + Describe(e.Value));
                }
                return "dict(" + dict.Count + "): " + string.Join("; ", items.ToArray());
            }
            if (val is System.Collections.ICollection col) return col.GetType().Name + "(" + col.Count + ")";
            return val.GetType().Name;
        }

        private static Dictionary<string, object> Ok(string message) => new Dictionary<string, object> { { "ok", true }, { "message", message } };
        private static Dictionary<string, object> Refuse(string reason) => new Dictionary<string, object> { { "ok", false }, { "reason", reason } };
        private static string Str(IDictionary<string, object> body, string key) =>
            body != null && body.TryGetValue(key, out object v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : null;
        private static double Dbl(IDictionary<string, object> body, string key, double fallback) =>
            double.TryParse(Str(body, key), NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? d : fallback;
        private static int Int(IDictionary<string, object> body, string key, int fallback) =>
            int.TryParse(Str(body, key), NumberStyles.Integer, CultureInfo.InvariantCulture, out int i) ? i : fallback;
    }

    /// <summary>An empty point in space as a stock target (F0.9): a transform kept at body position + offset every frame.</summary>
    internal sealed class EmptyTarget : MonoBehaviour, ITargetable
    {
        internal static EmptyTarget Current { get; private set; }
        internal CelestialBody Anchor { get; private set; }
        private Vector3d offset;

        internal Vector3d WorldPosition => Anchor != null ? Anchor.position + offset : Vector3d.zero;

        internal static EmptyTarget Place(CelestialBody anchor, Vector3d offset)
        {
            if (Current == null)
            {
                var go = new GameObject("PGEmptyTarget");
                Current = go.AddComponent<EmptyTarget>();
            }
            Current.Anchor = anchor;
            Current.offset = offset;
            Current.transform.position = Current.WorldPosition;
            return Current;
        }

        internal static void Remove()
        {
            if (Current != null) Destroy(Current.gameObject);
            Current = null;
        }

        private void LateUpdate()
        {
            if (Anchor != null) transform.position = WorldPosition;
        }

        private void OnDestroy()
        {
            if (Current == this) Current = null;
        }

        public Transform GetTransform() => transform;
        public Vector3 GetObtVelocity() => Anchor != null ? (Vector3)Anchor.getRFrmVel(WorldPosition) : Vector3.zero;
        public Vector3 GetSrfVelocity() => Vector3.zero;
        public Vector3 GetFwdVector() => Vector3.forward;
        public Vessel GetVessel() => null;
        public string GetName() => "Empty point";
        public string GetDisplayName() => "Empty point near " + (Anchor != null ? Anchor.bodyDisplayName : "nothing");
        public Orbit GetOrbit() => null;
        public OrbitDriver GetOrbitDriver() => null;
        public VesselTargetModes GetTargetingMode() => VesselTargetModes.Direction;
        public bool GetActiveTargetable() => false;
    }

    /// <summary>Frame times, logged errors and per-frame movement while sampling.</summary>
    internal sealed class FlySampler : MonoBehaviour
    {
        private static FlySampler instance;
        private static readonly List<double> frames = new List<double>();
        private static readonly List<string> errors = new List<string>();
        private static int errorCount, want;
        private static bool running;
        private static readonly List<double> moves = new List<double>(), utSteps = new List<double>();
        private static Vector3d lastPos;
        private static double lastUt;
        private static bool hasLast;

        private static FlySampler Ensure()
        {
            if (instance == null)
            {
                var go = new GameObject("PGFlySampler");
                DontDestroyOnLoad(go);
                instance = go.AddComponent<FlySampler>();
                Application.logMessageReceived += instance.OnLog;
            }
            return instance;
        }

        internal static object Start(int count)
        {
            Ensure();
            frames.Clear();
            errors.Clear();
            errorCount = 0;
            want = Math.Max(1, count);
            running = true;
            return new Dictionary<string, object> { { "ok", true }, { "frames", want } };
        }

        internal static void ResetWarp()
        {
            Ensure();
            moves.Clear();
            utSteps.Clear();
            hasLast = false;
        }

        private void OnLog(string condition, string stackTrace, LogType type)
        {
            if (!running || (type != LogType.Exception && type != LogType.Error)) return;
            errorCount++;
            if (errors.Count < 8) errors.Add(type + ": " + (condition.Length > 300 ? condition.Substring(0, 300) : condition));
        }

        private void Update()
        {
            if (running)
            {
                frames.Add(Time.unscaledDeltaTime * 1000.0);
                if (frames.Count >= want) running = false;
            }
            Vessel v = FlightGlobals.ActiveVessel;
            if (v != null && v.orbit != null)
            {
                double ut = Planetarium.GetUniversalTime();
                Vector3d p = v.orbit.getRelativePositionAtUT(ut);
                if (hasLast && moves.Count < 600)
                {
                    moves.Add((p - lastPos).magnitude);
                    utSteps.Add(ut - lastUt);
                }
                lastPos = p;
                lastUt = ut;
                hasLast = true;
            }
        }

        internal static object Report()
        {
            var sorted = frames.OrderBy(x => x).ToList();
            double P(double q) => sorted.Count == 0 ? 0 : sorted[Math.Min(sorted.Count - 1, (int)(q * sorted.Count))];
            return new Dictionary<string, object>
            {
                { "ok", true }, { "running", running }, { "frames", frames.Count },
                { "meanMs", frames.Count == 0 ? 0 : frames.Average() }, { "p95Ms", P(0.95) }, { "maxMs", P(1.0) - 0 },
                { "errorCount", errorCount }, { "errors", errors.ToList() },
            };
        }

        internal static object WarpReport()
        {
            var m = moves.Skip(2).ToList();
            var u = utSteps.Skip(2).ToList();
            return new Dictionary<string, object>
            {
                { "ok", true }, { "rate", TimeWarp.CurrentRate }, { "index", TimeWarp.CurrentRateIndex }, { "samples", m.Count },
                { "meanMoveM", m.Count == 0 ? 0 : m.Average() }, { "maxMoveM", m.Count == 0 ? 0 : m.Max() },
                { "meanUtStepS", u.Count == 0 ? 0 : u.Average() },
                { "rates", TimeWarp.fetch != null ? TimeWarp.fetch.warpRates.Select(r => (object)(double)r).ToList() : null },
            };
        }
    }
}
#endif
