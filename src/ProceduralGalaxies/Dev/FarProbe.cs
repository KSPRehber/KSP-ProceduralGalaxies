#if PG_AGENT_BRIDGE
using System;
using System.Collections.Generic;
using System.Globalization;
using ProceduralGalaxies.Pool;
using ProceduralGalaxies.Stars;
using UnityEngine;

namespace ProceduralGalaxies.Dev
{
    /// <summary>
    /// Dev routes for the far-precision experiment (2026-12-08, branch exp-far-precision; docs/research/29-full-scale-galaxy.md):
    /// how far from Kerbol a generated system can sit before something breaks. Driven by tools/ingame/farsweep.py with
    /// <c>PG_PROXY_DISTANCE</c> set at launch.
    /// <list type="bullet">
    /// <item>GET /far/state: the active vessel (body, star, situation, latitude/longitude/altitude, height above the terrain,
    /// surface speed, orbit), its star's distance from Kerbol, the floating origin, Krakensbane, the layout's distance and SOI,
    /// and the other loaded vessels with their distance from the active one.</item>
    /// <item>POST /far/sample {frames=250}: samples every physics frame (FixedUpdate) of the active vessel and every other loaded
    /// vessel within 2.5 km. GET /far/sample: the statistics once done (see <see cref="FarSampler"/>).</item>
    /// <item>POST /far/rendezvous {pid, alongM=-100, radialM=0, normalM=0}: stock <c>SetShipOrbitRendezvous</c>: the active
    /// vessel on the other vessel's orbit, offset in its frame (along its velocity; negative is behind), same velocity.</item>
    /// <item>POST /far/approach {group=0, soiFactor=1.05, speedMps=1e5}: the active vessel on a Kerbol orbit just outside that
    /// group's star's SOI, coming straight in from farther out at that speed relative to the star.</item>
    /// </list>
    /// </summary>
    internal static class FarProbe
    {
        public static object Dispatch(string method, string path, IDictionary<string, object> body)
        {
            string key = method + " " + path;
            try
            {
                switch (key)
                {
                    case "GET /far/state": return State();
                    case "POST /far/sample": return FarSampler.Start(Num(body, "frames", 250));
                    case "GET /far/sample": return FarSampler.Report();
                    case "POST /far/rendezvous": return Rendezvous(body);
                    case "POST /far/approach": return Approach(body);
                    default: return null;
                }
            }
            catch (Exception e)
            {
                Log.Error("Far probe " + key + " threw: " + e);
                return new Dictionary<string, object> { { "ok", false }, { "reason", e.GetType().Name + ": " + e.Message } };
            }
        }

        private static Dictionary<string, object> State()
        {
            var d = new Dictionary<string, object> { { "ok", true } };
            d["scene"] = HighLogic.LoadedScene.ToString();
            d["ut"] = Planetarium.GetUniversalTime();
            d["proxyDistanceSetting"] = PoolLayout.ProxyDistanceM;
            d["proxySoiSetting"] = PoolLayout.ProxySphereOfInfluenceM;
            CelestialBody kerbol = ActiveStar.Kerbol;
            if (kerbol != null) d["kerbolWorldDistance"] = kerbol.position.magnitude;
            var stars = new List<object>();
            for (int g = 0; g < 2; g++)
            {
                PoolSlot proxy = PoolRegistry.ProxyOf(g);
                CelestialBody s = proxy?.Body;
                if (s == null) continue;
                stars.Add(new Dictionary<string, object>
                {
                    { "group", g }, { "name", s.bodyName }, { "parked", proxy.IsParked }, { "soi", s.sphereOfInfluence },
                    { "fromKerbolM", kerbol != null ? (s.position - kerbol.position).magnitude : double.NaN },
                    { "sma", s.orbit?.semiMajorAxis }, { "meanAnomalyRad", s.orbit?.meanAnomaly }, { "inc", s.orbit?.inclination },
                    { "lan", s.orbit?.LAN }, { "argPe", s.orbit?.argumentOfPeriapsis }, { "ecc", s.orbit?.eccentricity },
                    { "worldDistance", s.position.magnitude },
                });
            }
            d["stars"] = stars;
            d["floatingOriginOffset"] = FloatingOrigin.fetch != null ? FloatingOrigin.Offset.magnitude : double.NaN;
            d["terrainShaderOffset"] = FloatingOrigin.fetch != null ? FloatingOrigin.TerrainShaderOffset.magnitude : double.NaN;
            d["frameVelocity"] = HighLogic.LoadedSceneIsFlight ? Krakensbane.GetFrameVelocity().magnitude : double.NaN;
            if (kerbol != null && kerbol.bodyTransform != null) d["kerbolTransformMagnitude"] = (double)kerbol.bodyTransform.position.magnitude;
            OrbitPhysicsManager opm = UnityEngine.Object.FindObjectOfType<OrbitPhysicsManager>();
            d["dominantBody"] = opm != null && opm.dominantBody != null ? opm.dominantBody.bodyName : null;
            Vessel v = FlightGlobals.ActiveVessel;
            if (HighLogic.LoadedSceneIsFlight && v != null)
            {
                var chain = new List<object>();
                for (CelestialBody b = v.mainBody; b != null; b = b.orbitDriver != null ? b.orbitDriver.referenceBody : null)
                    chain.Add(b.bodyName + (b.orbitDriver != null ? (b.orbitDriver.reverse ? " reverse" : " forward") : " root"));
                d["chain"] = chain;
                d["active"] = Row(v, null);
                var others = new List<object>();
                foreach (Vessel o in FlightGlobals.VesselsLoaded)
                    if (o != null && o != v) others.Add(Row(o, v));
                d["loaded"] = others;
            }
            return d;
        }

        internal static Dictionary<string, object> Row(Vessel v, Vessel relativeTo)
        {
            CelestialBody body = v.mainBody;
            CelestialBody star = ActiveStar.ForVessel(v);
            CelestialBody kerbol = ActiveStar.Kerbol;
            var r = new Dictionary<string, object>
            {
                { "name", v.vesselName }, { "pid", v.id.ToString("N") }, { "situation", v.situation.ToString() }, { "landed", v.Landed },
                { "packed", v.packed }, { "loaded", v.loaded }, { "mainBody", body != null ? body.bodyName : null },
                { "star", star != null ? star.bodyName : null }, { "parts", v.parts != null ? v.parts.Count : 0 },
                { "lat", v.latitude }, { "lon", v.longitude }, { "altitude", v.altitude }, { "heightFromTerrain", v.heightFromTerrain },
                { "terrainAltitude", v.terrainAltitude }, { "srfSpeed", v.srfSpeed }, { "obtSpeed", v.obt_speed },
                { "worldDistance", (double)v.transform.position.magnitude }, { "comDistance", v.CoMD.magnitude },
                { "starFromKerbolM", star != null && kerbol != null ? (star.position - kerbol.position).magnitude : double.NaN },
                { "orbitDriverMode", v.orbitDriver != null ? v.orbitDriver.updateMode.ToString() : null },
                { "reverse", v.orbitDriver != null && v.orbitDriver.reverse },
            };
            if (body != null) r["relToBody"] = (v.CoMD - body.position).magnitude;
            if (body != null && body.orbitDriver != null) r["bodyReverse"] = body.orbitDriver.reverse;
            if (star != null && star.orbitDriver != null) r["starReverse"] = star.orbitDriver.reverse;
            Orbit o = v.orbit;
            if (o != null)
                r["orbit"] = new Dictionary<string, object>
                {
                    { "body", o.referenceBody != null ? o.referenceBody.bodyName : null }, { "sma", o.semiMajorAxis }, { "ecc", o.eccentricity },
                    { "inc", o.inclination }, { "pe", o.PeA }, { "ap", o.ApA },
                };
            if (relativeTo != null) r["distanceFromActive"] = (v.CoMD - relativeTo.CoMD).magnitude;
            r["solarFlux"] = v.solarFlux;
            r["distanceToSun"] = v.distanceToSun;
            r["directSunlight"] = v.directSunlight;
            r["externalTemperature"] = v.externalTemperature;
            double tMax = double.MinValue, skinMax = double.MinValue;
            int bad = 0;
            if (v.parts != null)
                foreach (Part p in v.parts)
                {
                    if (p == null) continue;
                    if (double.IsNaN(p.temperature) || double.IsInfinity(p.temperature) || double.IsNaN(p.skinTemperature) || double.IsInfinity(p.skinTemperature)) bad++;
                    tMax = Math.Max(tMax, p.temperature);
                    skinMax = Math.Max(skinMax, p.skinTemperature);
                }
            r["partTempMax"] = tMax;
            r["skinTempMax"] = skinMax;
            r["partsWithBadTemp"] = bad;
            return r;
        }

        private static object Rendezvous(IDictionary<string, object> body)
        {
            if (!HighLogic.LoadedSceneIsFlight || FlightGlobals.ActiveVessel == null) return Refuse("Only in flight, with an active vessel.");
            string text = body != null && body.TryGetValue("pid", out object p) ? Convert.ToString(p, CultureInfo.InvariantCulture) : null;
            Vessel target = null;
            if (FlightGlobals.Vessels != null)
                foreach (Vessel o in FlightGlobals.Vessels)
                    if (o != null && o.id.ToString("N") == text) target = o;
            if (target == null) return Refuse("No vessel " + text + ".");
            if (target == FlightGlobals.ActiveVessel) return Refuse("The target is the active vessel.");
            TimeWarp.SetRate(0, true);
            var rel = new Vector3d(Dbl(body, "radialM", 0), Dbl(body, "alongM", -100), Dbl(body, "normalM", 0));
            FlightGlobals.fetch.SetShipOrbitRendezvous(target, rel, Vector3d.zero);
            PhysicsFixes.FrameSafety.AfterSwap();
            var d = new Dictionary<string, object> { { "ok", true }, { "message", "on " + target.vesselName + "'s orbit, offset " + rel } };
            d["active"] = Row(FlightGlobals.ActiveVessel, target);
            return d;
        }

        private static object Approach(IDictionary<string, object> body)
        {
            if (!HighLogic.LoadedSceneIsFlight || FlightGlobals.ActiveVessel == null) return Refuse("Only in flight, with an active vessel.");
            PoolSlot proxy = PoolRegistry.ProxyOf((int)Dbl(body, "group", 0));
            CelestialBody star = proxy?.Body;
            CelestialBody kerbol = ActiveStar.Kerbol;
            if (star == null || proxy.IsParked || star.orbit == null || kerbol == null) return Refuse("That group's star is not shown.");
            double ut = Planetarium.GetUniversalTime();
            // Orbit frame (KSP's orbit coordinates, not swizzled): the star's position and velocity about Kerbol now; the ship
            // farther out along the same line, moving inward relative to the star.
            Vector3d sp = star.orbit.getRelativePositionAtUT(ut), sv = star.orbit.getOrbitalVelocityAtUT(ut);
            Vector3d dir = sp.normalized;
            // A line that misses the star's centre by impactFactor × SOI: a straight radial fall has no angular momentum, and
            // stock turns that orbit into NaN and removes the vessel (seen at 1e13 m).
            Vector3d side = Vector3d.Cross(dir, star.orbit.GetOrbitNormal()).normalized;
            double start = Dbl(body, "soiFactor", 1.05) * star.sphereOfInfluence, speed = Dbl(body, "speedMps", 1e5);
            double miss = Dbl(body, "impactFactor", 0.3) * star.sphereOfInfluence;
            Vector3d pos = sp + dir * Math.Sqrt(Math.Max(0, start * start - miss * miss)) + side * miss, vel = sv - dir * speed;
            var o = new Orbit();
            o.UpdateFromStateVectors(pos, vel, kerbol, ut);
            TimeWarp.SetRate(0, true);
            FlightGlobals.fetch.SetShipOrbit(kerbol.flightGlobalsIndex, o.eccentricity, o.semiMajorAxis, o.inclination, o.LAN, o.meanAnomalyAtEpoch, o.argumentOfPeriapsis, 0);
            PhysicsFixes.FrameSafety.AfterSwap();
            Vessel v = FlightGlobals.ActiveVessel;
            var d = new Dictionary<string, object> { { "ok", true }, { "message", "approaching " + star.bodyName } };
            d["want"] = new Dictionary<string, object> { { "fromStarM", start }, { "speedMps", speed }, { "sma", o.semiMajorAxis }, { "ecc", o.eccentricity } };
            d["got"] = new Dictionary<string, object>
            {
                { "fromStarM", (v.orbit.getRelativePositionAtUT(ut) - sp).magnitude }, { "speedRelMps", (v.orbit.getOrbitalVelocityAtUT(ut) - sv).magnitude },
                { "sma", v.orbit.semiMajorAxis }, { "ecc", v.orbit.eccentricity }, { "body", v.orbit.referenceBody.bodyName },
                { "secondsToSoi", (Math.Sqrt(Math.Max(0, start * start - miss * miss)) - Math.Sqrt(Math.Max(0, star.sphereOfInfluence * star.sphereOfInfluence - miss * miss))) / speed },
                { "missM", miss },
            };
            return d;
        }

        private static Dictionary<string, object> Refuse(string reason) => new Dictionary<string, object> { { "ok", false }, { "reason", reason } };

        private static double Dbl(IDictionary<string, object> body, string key, double fallback)
        {
            if (body == null || !body.TryGetValue(key, out object v) || v == null) return fallback;
            return double.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out double n) ? n : fallback;
        }

        private static int Num(IDictionary<string, object> body, string key, int fallback)
        {
            if (body == null || !body.TryGetValue(key, out object v) || v == null) return fallback;
            return int.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : fallback;
        }
    }

    /// <summary>
    /// A hang finder for the far-precision experiment: a background thread watches a frame counter the main thread bumps in
    /// Update; when it has not moved for 8 s it suspends the main thread, logs its managed stack ("Far watchdog: main thread
    /// stuck ..."), resumes it, and does that at most every 30 s. Uses Mono's (obsolete) Thread.Suspend and
    /// StackTrace(Thread, bool); dev build only.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    internal sealed class FarWatchdog : MonoBehaviour
    {
        private static int ticks;
        private static System.Threading.Thread main;
        private static System.Threading.Thread watcher;

        private void Awake()
        {
            DontDestroyOnLoad(gameObject);
            main = System.Threading.Thread.CurrentThread;
            if (watcher != null) return;
            watcher = new System.Threading.Thread(Watch) { IsBackground = true, Name = "PG far watchdog" };
            watcher.Start();
        }

        private void Update() => System.Threading.Interlocked.Increment(ref ticks);

        private static void Watch()
        {
            int last = -1;
            DateTime since = DateTime.UtcNow, lastDump = DateTime.MinValue;
            while (true)
            {
                System.Threading.Thread.Sleep(1000);
                int now = System.Threading.Volatile.Read(ref ticks);
                if (now != last) { last = now; since = DateTime.UtcNow; continue; }
                if ((DateTime.UtcNow - since).TotalSeconds < 8 || (DateTime.UtcNow - lastDump).TotalSeconds < 30) continue;
                lastDump = DateTime.UtcNow;
                string text;
                try
                {
#pragma warning disable 612, 618
                    main.Suspend();
                    try { text = new System.Diagnostics.StackTrace(main, false).ToString(); }
                    finally { main.Resume(); }
#pragma warning restore 612, 618
                }
                catch (Exception e)
                {
                    text = "stack unavailable: " + e.Message;
                }
                UnityEngine.Debug.Log("[ProceduralGalaxies] Far watchdog: main thread stuck for " + (DateTime.UtcNow - since).TotalSeconds.ToString("F0") + " s at frame tick " + now + ":\n" + text);
            }
        }
    }

    /// <summary>
    /// E3 (research 29 §6): logs, for the first physics frames of every flight scene, the reverse flags of the active vessel's
    /// body chain and OrbitPhysicsManager's dominant body each time they change, so KSP.log shows whether the chain is anchored
    /// on the vessel's body before or after vessels are placed and unpacked ("Far: start ..." lines).
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    internal sealed class FarStartLog : MonoBehaviour
    {
        private int frame;
        private string last;

        private void Awake() => Log.Info("Far: start Awake: " + Describe());

        private void Start() => Log.Info("Far: start Start: " + Describe());

        private void FixedUpdate()
        {
            if (++frame > 400) return;
            string now = Describe();
            if (now != last) Log.Info("Far: start frame " + frame + ": " + now);
            last = now;
        }

        private static string Describe()
        {
            try
            {
                Vessel v = FlightGlobals.ActiveVessel;
                OrbitPhysicsManager opm = FindObjectOfType<OrbitPhysicsManager>();
                string dom = opm != null && opm.dominantBody != null ? opm.dominantBody.bodyName : "none";
                if (v == null) return "no active vessel; dominant " + dom;
                var parts = new List<string>();
                for (CelestialBody b = v.mainBody; b != null; b = b.orbitDriver != null ? b.orbitDriver.referenceBody : null)
                    parts.Add(b.bodyName + (b.orbitDriver != null ? (b.orbitDriver.reverse ? "<" : ">") : "#"));
                return v.vesselName + " packed=" + v.packed + " loaded=" + v.loaded + " chain " + string.Join(" ", parts.ToArray()) + "; dominant " + dom +
                       "; ready " + FlightGlobals.ready;
            }
            catch (Exception e)
            {
                return "failed: " + e.Message;
            }
        }
    }

    /// <summary>
    /// Samples every physics frame for the far-precision experiment:
    /// <list type="bullet">
    /// <item>the active vessel's position relative to its main body in double precision, and the second difference of that
    /// position frame to frame ("jitter": what is left once the smooth motion is removed; gravity and rotation add about
    /// 1e-3 m at 0.02 s steps, so metres are placement noise);</item>
    /// <item>altitude, height above the terrain and surface speed (min, max), latitude/longitude/altitude drift from the first
    /// frame as a surface distance in metres, situation changes, orbit size and eccentricity spread;</item>
    /// <item>for every other loaded vessel within 2.5 km: the second difference of its position relative to the active one.</item>
    /// </list>
    /// </summary>
    internal sealed class FarSampler : MonoBehaviour
    {
        private static FarSampler instance;
        private int want, frames;
        private readonly List<Vector3d> rel = new List<Vector3d>();
        private readonly Dictionary<Guid, List<Vector3d>> others = new Dictionary<Guid, List<Vector3d>>();
        private readonly Dictionary<Guid, string> otherNames = new Dictionary<Guid, string>();
        private readonly List<string> situations = new List<string>();
        private double altMin = double.MaxValue, altMax = double.MinValue, hMin = double.MaxValue, hMax = double.MinValue, srfMax, smaMin = double.MaxValue, smaMax = double.MinValue, eccMin = double.MaxValue, eccMax = double.MinValue;
        private double lat0, lon0, alt0, driftMax;
        private CelestialBody body0;
        private Guid pid;
        private string failure;
        private bool done;
        private double startUt;

        internal static object Start(int frames)
        {
            if (!HighLogic.LoadedSceneIsFlight || FlightGlobals.ActiveVessel == null)
                return new Dictionary<string, object> { { "ok", false }, { "reason", "Only in flight, with an active vessel." } };
            if (instance != null) Destroy(instance.gameObject);
            var go = new GameObject("ProceduralGalaxies.FarSampler");
            instance = go.AddComponent<FarSampler>();
            instance.want = Math.Max(3, frames);
            instance.pid = FlightGlobals.ActiveVessel.id;
            instance.startUt = Planetarium.GetUniversalTime();
            return new Dictionary<string, object> { { "ok", true }, { "message", "sampling " + instance.want + " physics frames" } };
        }

        internal static object Report()
        {
            if (instance == null) return new Dictionary<string, object> { { "ok", false }, { "reason", "No sample started." } };
            return instance.Result();
        }

        private void FixedUpdate()
        {
            if (done) return;
            try
            {
                Vessel v = FlightGlobals.ActiveVessel;
                if (v == null || v.id != pid) { Finish("the active vessel changed"); return; }
                CelestialBody body = v.mainBody;
                if (body0 == null) { body0 = body; lat0 = v.latitude; lon0 = v.longitude; alt0 = v.altitude; }
                if (body != body0) { Finish("the main body changed to " + body.bodyName); return; }
                rel.Add(v.CoMD - body.position);
                altMin = Math.Min(altMin, v.altitude); altMax = Math.Max(altMax, v.altitude);
                hMin = Math.Min(hMin, v.heightFromTerrain); hMax = Math.Max(hMax, v.heightFromTerrain);
                srfMax = Math.Max(srfMax, v.srfSpeed);
                if (v.orbit != null)
                {
                    smaMin = Math.Min(smaMin, v.orbit.semiMajorAxis); smaMax = Math.Max(smaMax, v.orbit.semiMajorAxis);
                    eccMin = Math.Min(eccMin, v.orbit.eccentricity); eccMax = Math.Max(eccMax, v.orbit.eccentricity);
                }
                string sit = v.situation.ToString();
                if (situations.Count == 0 || situations[situations.Count - 1] != sit) situations.Add(sit);
                double drift = (body.GetRelSurfacePosition(v.latitude, v.longitude, v.altitude) - body.GetRelSurfacePosition(lat0, lon0, alt0)).magnitude;
                driftMax = Math.Max(driftMax, drift);
                foreach (Vessel o in FlightGlobals.VesselsLoaded)
                {
                    if (o == null || o == v) continue;
                    Vector3d d = o.CoMD - v.CoMD;
                    if (d.magnitude > 2500) continue;
                    if (!others.TryGetValue(o.id, out List<Vector3d> list)) { list = new List<Vector3d>(); others[o.id] = list; otherNames[o.id] = o.vesselName; }
                    list.Add(d);
                }
                if (++frames >= want) Finish(null);
            }
            catch (Exception e)
            {
                Finish("threw: " + e.Message);
            }
        }

        private void Finish(string why)
        {
            done = true;
            failure = why;
        }

        private static Dictionary<string, object> Jitter(List<Vector3d> p)
        {
            var d2 = new List<double>();
            for (int i = 1; i + 1 < p.Count; i++) d2.Add((p[i + 1] - 2 * p[i] + p[i - 1]).magnitude);
            if (d2.Count == 0) return new Dictionary<string, object> { { "n", 0 } };
            var sorted = new List<double>(d2);
            sorted.Sort();
            var step = new List<double>();
            for (int i = 1; i < p.Count; i++) step.Add((p[i] - p[i - 1]).magnitude);
            step.Sort();
            return new Dictionary<string, object>
            {
                { "n", d2.Count }, { "max", sorted[sorted.Count - 1] }, { "median", sorted[sorted.Count / 2] }, { "p95", sorted[(int)(0.95 * (sorted.Count - 1))] },
                { "over1cm", d2.FindAll(x => x > 0.01).Count }, { "over10cm", d2.FindAll(x => x > 0.1).Count }, { "over1m", d2.FindAll(x => x > 1).Count },
                { "stepMedian", step[step.Count / 2] }, { "stepMax", step[step.Count - 1] },
            };
        }

        private Dictionary<string, object> Result()
        {
            var r = new Dictionary<string, object> { { "ok", true }, { "done", done }, { "frames", frames }, { "want", want }, { "failure", failure } };
            r["seconds"] = Planetarium.GetUniversalTime() - startUt;
            r["jitter"] = Jitter(rel);
            r["altitude"] = new Dictionary<string, object> { { "min", altMin }, { "max", altMax }, { "range", altMax - altMin } };
            r["heightFromTerrain"] = new Dictionary<string, object> { { "min", hMin }, { "max", hMax } };
            r["srfSpeedMax"] = srfMax;
            r["surfaceDriftMaxM"] = driftMax;
            r["situations"] = situations;
            r["smaSpreadRel"] = smaMax > smaMin && Math.Abs(smaMin) > 0 ? (smaMax - smaMin) / Math.Abs(smaMin) : 0;
            r["eccSpread"] = eccMax >= eccMin ? eccMax - eccMin : 0;
            var o = new List<object>();
            foreach (KeyValuePair<Guid, List<Vector3d>> kv in others)
            {
                Dictionary<string, object> j = Jitter(kv.Value);
                j["name"] = otherNames[kv.Key];
                j["distance"] = kv.Value[kv.Value.Count - 1].magnitude;
                o.Add(j);
            }
            r["others"] = o;
            return r;
        }
    }
}
#endif
