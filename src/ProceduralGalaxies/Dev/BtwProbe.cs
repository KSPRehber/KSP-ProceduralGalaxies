#if PG_AGENT_BRIDGE
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using ProceduralGalaxies.Compat;
using ProceduralGalaxies.Core.Flight;
using ProceduralGalaxies.Flight;
using ProceduralGalaxies.Pool;
using UnityEngine;

namespace ProceduralGalaxies.Dev
{
    /// <summary>
    /// The BetterTimeWarp compatibility pass (<c>tools/ingame/btw.py</c>). BetterTimeWarpContinued is GPL: it is read for
    /// behaviour only (a decompile), and these routes reach it by reflection, as its own window would: no code copied.
    /// <list type="bullet">
    /// <item><c>GET /btw</c>: whether BTW is installed, its rate sets (name, rates, physics), the sets in use, stock's live
    /// <c>warpRates</c> and <c>physicsWarpRates</c>, the warp now, the physics step, the guard's sleep and hold, and the
    /// course watch's look-ahead.</item>
    /// <item><c>POST /btw/select {name}</c>: BTW's <c>SetWarpRates</c> for that set, as a click in its window.</item>
    /// <item><c>POST /btw/rate {index, instant, mode}</c>: stock's <c>TimeWarp.SetRate</c>; <c>instant=false</c> glides
    /// over a second as a warp key does; <c>mode=physics|rails</c> first.</item>
    /// <item><c>POST /btw/speed {speedC, inFixedUpdate, inUpdate, atDistanceM}</c>: the dev drive's speed changed with time
    /// warp kept (R32), at once, or inside a physics step (the probe's FixedUpdate, before the guard's), or between physics
    /// steps (its Update, as a button's handler would): the next one, or the first one the ship starts within
    /// <c>atDistanceM</c> of its guarded star. With <c>kspieEvent</c> (and <c>presses</c>) KSPIE's own part action (its
    /// "increase warp speed" button, <c>ToggleWarpSpeedUp</c>) is pressed that many times instead, in Update (R40).</item>
    /// <item><c>POST /btw/sample {steps}</c>, <c>GET /btw/samples</c>: per physics step, the UT, the warp, the distance to the
    /// guarded star and the guard's stage (also while the guard sleeps).</item>
    /// </list>
    /// </summary>
    internal sealed class BtwProbe : MonoBehaviour
    {
        private const string BtwType = "BetterTimeWarp.BetterTimeWarp";
        private static BtwProbe instance;
        private static readonly List<Dictionary<string, object>> samples = new List<Dictionary<string, object>>();
        private static int sampleLeft;
        private static double pendingSpeed = double.NaN, pendingAtM = double.NaN;
        private static bool pendingInUpdate;
        private static string pendingResult;
        private static string pendingEvent;
        private static int pendingPresses;

        public static object Dispatch(string method, string path, IDictionary<string, object> body)
        {
            switch (method + " " + path)
            {
                case "GET /btw": return State();
                case "POST /btw/select": return Select(body);
                case "POST /btw/rate": return Rate(body);
                case "POST /btw/speed": return Speed(body);
                case "POST /btw/sample": return Sample(body);
                case "GET /btw/samples": return new Dictionary<string, object> { { "ok", true }, { "left", sampleLeft }, { "samples", new List<Dictionary<string, object>>(samples) } };
                default: return null;
            }
        }

        private static void Ensure()
        {
            if (instance == null) instance = new GameObject("PG BtwProbe").AddComponent<BtwProbe>();
        }

        // ------------------------------------------------------------------ BTW by reflection

        private static Type FindType()
        {
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type t = a.GetType(BtwType, false);
                if (t != null) return t;
            }
            return null;
        }

        private static object Btw(out Type t)
        {
            t = FindType();
            return t == null ? null : UnityEngine.Object.FindObjectOfType(t);
        }

        private static Dictionary<string, object> Describe(object rates)
        {
            if (rates == null) return null;
            Type rt = rates.GetType();
            var list = new List<object>();
            if (rt.GetField("Rates")?.GetValue(rates) is float[] f) foreach (float x in f) list.Add((double)x);
            return new Dictionary<string, object>
            {
                { "name", rt.GetField("Name")?.GetValue(rates) }, { "rates", list }, { "physics", rt.GetField("Physics")?.GetValue(rates) },
            };
        }

        private static List<object> Floats(float[] f)
        {
            var list = new List<object>();
            if (f != null) foreach (float x in f) list.Add((double)x);
            return list;
        }

        private static object State()
        {
            var d = new Dictionary<string, object> { { "ok", true }, { "scene", HighLogic.LoadedScene.ToString() } };
            object btw = Btw(out Type t);
            d["typeFound"] = t != null;
            d["instance"] = btw != null;
            if (btw != null)
            {
                const BindingFlags all = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                var sets = new List<object>();
                if (t.GetField("customWarps", all)?.GetValue(btw) is IEnumerable e)
                    foreach (object r in e) sets.Add(Describe(r));
                d["sets"] = sets;
                d["currentWarp"] = Describe(t.GetField("CurrentWarp", all)?.GetValue(btw));
                d["currentPhys"] = Describe(t.GetField("CurrentPhysWarp", all)?.GetValue(btw));
                d["lossless"] = t.GetField("UseLosslessPhysics", all)?.GetValue(btw);
            }
            if (TimeWarp.fetch != null)
            {
                d["warpRates"] = Floats(TimeWarp.fetch.warpRates);
                d["physicsWarpRates"] = Floats(TimeWarp.fetch.physicsWarpRates);
                d["mode"] = TimeWarp.fetch.Mode.ToString();
                d["index"] = TimeWarp.CurrentRateIndex;
                d["rate"] = (double)TimeWarp.CurrentRate;
                d["maxRate"] = (double)TimeWarp.MaxRate;
            }
            d["timeScale"] = (double)Time.timeScale;
            d["fixedDeltaTime"] = (double)Time.fixedDeltaTime;
            d["planetariumStep"] = Planetarium.fetch != null ? Planetarium.fetch.fixedDeltaTime : double.NaN;
            d["ut"] =Planetarium.fetch != null ? Planetarium.GetUniversalTime() : double.NaN;
            ApproachGuard g = ApproachGuard.Instance;
            if (g != null)
                d["guard"] = new Dictionary<string, object>
                {
                    { "stage", g.Stage.ToString() }, { "status", g.Status }, { "wakeInS", (double)g.WakeInSeconds }, { "allowedIndex", g.AllowedIndex },
                    { "frameSeconds", g.FrameSeconds }, { "distanceM", g.DistanceM }, { "speedMps", g.SpeedMps }, { "stopRadiusM", g.StopRadiusM },
                    { "worstShare", ApproachGuard.WorstShare }, { "throttleSeconds", float.IsNaN(ApproachGuard.ThrottleSeconds) ? (double?)null : ApproachGuard.ThrottleSeconds },
                    { "preStepChecks", ApproachGuard.PreStepChecks }, { "preStepBeforeClock", ApproachGuard.PreStepBeforeClock },
                    { "preStepAfterClock", ApproachGuard.PreStepAfterClock },
                };
            d["course"] = new Dictionary<string, object>
            {
                { "lookAheadM", CourseWatch.LastLookAheadM }, { "entryM", CourseWatch.LastEntryM }, { "candidates", CourseWatch.LastCandidates },
                { "checks", CourseWatch.Checks }, { "queries", CourseWatch.Queries }, { "finds", CourseWatch.Finds }, { "last", CourseWatch.Last },
                { "rateCap", CapOf(FlightGlobals.ActiveVessel) },
                { "events", new List<string>(CourseWatch.Events) },
            };
            d["pendingSpeedResult"] = pendingResult;
            return d;
        }

        private static object Select(IDictionary<string, object> body)
        {
            string name = Str(body, "name");
            object btw = Btw(out Type t);
            if (btw == null) return Refuse("BetterTimeWarp is not running here.");
            const BindingFlags all = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            object match = null;
            if (t.GetField("customWarps", all)?.GetValue(btw) is IEnumerable e)
                foreach (object r in e)
                    if (string.Equals(r.GetType().GetField("Name")?.GetValue(r) as string, name, StringComparison.Ordinal)) match = r;
            if (match == null) return Refuse("No BTW rate set named '" + name + "'.");
            MethodInfo set = t.GetMethod("SetWarpRates", all);
            if (set == null) return Refuse("BTW has no SetWarpRates.");
            set.Invoke(btw, new[] { match, (object)true });
            return new Dictionary<string, object>
            {
                { "ok", true }, { "set", Describe(match) }, { "warpRates", Floats(TimeWarp.fetch?.warpRates) }, { "physicsWarpRates", Floats(TimeWarp.fetch?.physicsWarpRates) },
                { "index", TimeWarp.CurrentRateIndex }, { "rate", (double)TimeWarp.CurrentRate },
            };
        }

        private static object Rate(IDictionary<string, object> body)
        {
            if (TimeWarp.fetch == null) return Refuse("No time warp here.");
            string mode = Str(body, "mode");
            if (mode == "physics") TimeWarp.fetch.Mode = TimeWarp.Modes.LOW;
            else if (mode == "rails") TimeWarp.fetch.Mode = TimeWarp.Modes.HIGH;
            int index = (int)Num(body, "index", 0);
            TimeWarp.SetRate(index, Str(body, "instant") == "true", false);
            return new Dictionary<string, object> { { "ok", true }, { "index", TimeWarp.CurrentRateIndex }, { "rate", (double)TimeWarp.CurrentRate }, { "mode", TimeWarp.fetch.Mode.ToString() } };
        }

        private static object Speed(IDictionary<string, object> body)
        {
            Vessel v = FlightGlobals.ActiveVessel;
            double speed = Num(body, "speedC", 30) * FlightConstants.SpeedOfLight;
            pendingEvent = Str(body, "kspieEvent");
            pendingPresses = Math.Max(1, Math.Min(20, (int)Num(body, "presses", 1)));
            if (pendingEvent != null && (!KspieDrive.Working || KspieDrive.Instance.MasterOf(v) == null)) return Refuse("No working KSPIE drive on the active vessel.");
            if (pendingEvent != null || Str(body, "inFixedUpdate") == "true" || Str(body, "inUpdate") == "true" || Str(body, "atDistanceM") != null)
            {
                Ensure();
                pendingSpeed = pendingEvent != null ? 0 : speed;
                pendingAtM = Num(body, "atDistanceM", double.NaN);
                pendingInUpdate = Str(body, "inUpdate") == "true";
                pendingResult = "pending";
                return new Dictionary<string, object> { { "ok", true }, { "pending", true } };
            }
            string why = DevDrive.Instance.SetSpeedKeepingWarp(v, speed);
            return why != null ? Refuse(why) : new Dictionary<string, object> { { "ok", true }, { "rate", (double)TimeWarp.CurrentRate }, { "ut", Planetarium.GetUniversalTime() } };
        }

        private static object Sample(IDictionary<string, object> body)
        {
            Ensure();
            samples.Clear();
            sampleLeft = Math.Max(1, Math.Min(5000, (int)Num(body, "steps", 200)));
            return new Dictionary<string, object> { { "ok", true }, { "steps", sampleLeft } };
        }

        private void Update()
        {
            if (pendingInUpdate) ApplyPending(" (Update)");
        }

        private static void ApplyPending(string where)
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (double.IsNaN(pendingSpeed) || !(double.IsNaN(pendingAtM) || GuardedDistance(v) <= pendingAtM)) return;
            double s = pendingSpeed;
            pendingSpeed = double.NaN;
            pendingInUpdate = false;
            if (pendingEvent != null)
            {
                // KSPIE's button, as the player presses it: its handler only picks the next step of its speed table.
                PartModule m = KspieDrive.Working ? KspieDrive.Instance.MasterOf(v) : null;
                BaseEvent e = m != null ? m.Events[pendingEvent] : null;
                string name = pendingEvent;
                pendingEvent = null;
                if (e == null)
                {
                    pendingResult = "no KSPIE part action '" + name + "'";
                    return;
                }
                double before = v.orbit != null ? v.orbit.getOrbitalVelocityAtUT(Planetarium.GetUniversalTime()).magnitude : double.NaN;
                for (int i = 0; i < pendingPresses; i++) e.Invoke();
                double after = v.orbit != null ? v.orbit.getOrbitalVelocityAtUT(Planetarium.GetUniversalTime()).magnitude : double.NaN;
                pendingResult = name + " x" + pendingPresses + " at UT " + Planetarium.GetUniversalTime().ToString("R", CultureInfo.InvariantCulture) + " under " +
                                TimeWarp.CurrentRate.ToString("0", CultureInfo.InvariantCulture) + "×, " + GuardedDistance(v).ToString("E4", CultureInfo.InvariantCulture) +
                                " m from the star" + where + "; orbit speed " + before.ToString("E4", CultureInfo.InvariantCulture) + " -> " +
                                after.ToString("E4", CultureInfo.InvariantCulture) + " m/s in the handler";
                return;
            }
            string why = DevDrive.Instance.SetSpeedKeepingWarp(v, s);
            pendingResult = why ?? ("set at UT " + Planetarium.GetUniversalTime().ToString("R", CultureInfo.InvariantCulture) + " under " +
                                    TimeWarp.CurrentRate.ToString("0", CultureInfo.InvariantCulture) + "×, " +
                                    GuardedDistance(v).ToString("E4", CultureInfo.InvariantCulture) + " m from the star" + where);
        }

        private void FixedUpdate()
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (!pendingInUpdate) ApplyPending("");
            if (sampleLeft <= 0 || v == null || !HighLogic.LoadedSceneIsFlight) return;
            sampleLeft--;
            FlightRecord r = FlightRecords.For(v) ?? CourseWatch.Held(v);
            double d = GuardedDistance(v);
            ApproachGuard g = ApproachGuard.Instance;
            samples.Add(new Dictionary<string, object>
            {
                { "ut", Planetarium.GetUniversalTime() }, { "real", (double)Time.realtimeSinceStartup }, { "index", TimeWarp.CurrentRateIndex },
                { "rate", (double)TimeWarp.CurrentRate }, { "mode", TimeWarp.WarpMode.ToString() }, { "distanceM", d }, { "star", r?.Star?.ToString() },
                { "stage", g?.Stage.ToString() }, { "wakeInS", g != null ? (double)g.WakeInSeconds : double.NaN }, { "allowedIndex", g?.AllowedIndex ?? -1 },
                { "speedMps", v.orbit != null ? v.orbit.getOrbitalVelocityAtUT(Planetarium.GetUniversalTime()).magnitude : double.NaN },
                { "packed", v.packed }, { "fixedDeltaTime", (double)Time.fixedDeltaTime }, { "timeScale", (double)Time.timeScale },
                { "planetariumStep", Planetarium.fetch != null ? Planetarium.fetch.fixedDeltaTime : double.NaN }, { "courseCap", CapOf(v) },
            });
        }

        private static double? CapOf(Vessel v)
        {
            double c = v != null && HighLogic.LoadedSceneIsFlight ? CourseWatch.RateCap(v) : double.PositiveInfinity;
            return double.IsPositiveInfinity(c) ? (double?)null : c;
        }

        /// <summary>The active vessel's distance to the star its flight record (or the course watch) names; NaN without one.</summary>
        private static double GuardedDistance(Vessel v)
        {
            if (v == null) return double.NaN;
            FlightRecord r = FlightRecords.For(v) ?? CourseWatch.Held(v);
            return r != null && StarPlaces.WorldPosition(r.Star, out Vector3d at) ? (at - v.GetWorldPos3D()).magnitude : double.NaN;
        }

        private static string Str(IDictionary<string, object> body, string key) =>
            body != null && body.TryGetValue(key, out object v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : null;

        private static double Num(IDictionary<string, object> body, string key, double fallback) =>
            double.TryParse(Str(body, key), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : fallback;

        private static Dictionary<string, object> Refuse(string reason) => new Dictionary<string, object> { { "ok", false }, { "reason", reason } };
    }
}
#endif
