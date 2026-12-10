#if PG_AGENT_BRIDGE
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using ProceduralGalaxies.Compat;
using ProceduralGalaxies.Core.Flight;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Flight;
using ProceduralGalaxies.Pool;
using UnityEngine;

namespace ProceduralGalaxies.Dev
{
    /// <summary>
    /// Dev routes for the step 5 fixes (2026-12-10; <c>tools/ingame/fly5.py</c> cases notarget, insystem, anomalies):
    /// <list type="bullet">
    /// <item><c>GET /fly5fix</c>: the course watch (R19), the active vessel's place against Blueshift's zone for its main
    /// body (R26), the anomaly host counters (R24).</item>
    /// <item><c>POST /fly5fix/turn {star, clear}</c>: turns the vessel so its control part's up faces <c>star</c>, without
    /// "Point at target" (no flight record, no target); with <c>clear</c> the vessel's target and flight record go too.</item>
    /// <item><c>POST /fly5fix/anomalies {sample, spawn}</c>: Blueshift's anomaly orbit draw run <c>sample</c> times for its
    /// randomOrbit template (hosts tallied; nothing spawned), and with <c>spawn</c> its anomaly check run once (it may
    /// spawn and saves "persistent"); always the scenario's anomalies with their vessels.</item>
    /// </list>
    /// </summary>
    internal static class Fly5FixProbe
    {
        public static object Dispatch(string method, string path, IDictionary<string, object> body)
        {
            switch (method + " " + path)
            {
                case "GET /fly5fix": return State();
                case "POST /fly5fix/turn": return Turn(body);
                case "POST /fly5fix/anomalies": return Anomalies(body);
                default: return null;
            }
        }

        private static Dictionary<string, object> State()
        {
            var d = new Dictionary<string, object>
            {
                { "ok", true }, { "scene", HighLogic.LoadedScene.ToString() },
                { "course", new Dictionary<string, object>
                    {
                        { "checks", CourseWatch.Checks }, { "queries", CourseWatch.Queries }, { "finds", CourseWatch.Finds }, { "last", CourseWatch.Last },
                        { "lookAheadM", Num(CourseWatch.LastLookAheadM) }, { "entryM", Num(CourseWatch.LastEntryM) }, { "candidates", CourseWatch.LastCandidates },
                        { "events", new List<string>(CourseWatch.Events) },
                    }
                },
                { "guardMessages", new List<string>(ApproachGuard.Messages) },
                { "guardEvents", new List<string>(ApproachGuard.Events) },
                { "guardStage", ApproachGuard.Instance != null ? ApproachGuard.Instance.Stage.ToString() : null },
                { "anomalies", new Dictionary<string, object>
                    {
                        { "patched", BlueshiftBodies.AnomalyOrbit != null }, { "failure", BlueshiftBodies.AnomalyFailure }, { "refused", BlueshiftBodies.HostsRefused },
                        { "skipped", BlueshiftBodies.SpawnsSkipped }, { "lastRefused", BlueshiftBodies.LastRefused },
                    }
                },
            };
            if (!HighLogic.LoadedSceneIsFlight) return d;
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null) return d;
            FlightRecord held = CourseWatch.Held(v);
            var c = (Dictionary<string, object>)d["course"];
            c["held"] = held?.Star?.ToString();
            c["heldName"] = held != null ? StarPlaces.NameOf(held.Star) : null;
            if (held != null && StarPlaces.WorldPosition(held.Star, out Vector3d at))
            {
                c["distanceM"] = (at - v.GetWorldPos3D()).magnitude;
                CelestialBody b = StarPlaces.BodyOf(held.Star);
                c["soi"] = b != null ? b.sphereOfInfluence : Core.Systems.GalaxyObjects.SphereOfInfluenceM(held.Star);
                c["loaded"] = b != null;
                c["rootOn"] = StarPlaces.RootOn(held.Star);
            }
            d["record"] = FlightRecords.For(v)?.Star?.ToString();
            if (turned != null && StarPlaces.WorldPosition(turned, out Vector3d tw))
            {
                // The turned star against the ship's up and its velocity (layout frame): how far the course misses its centre.
                double ut = Planetarium.GetUniversalTime();
                Vector3d to = tw - v.GetWorldPos3D();
                Vector3d vel = v.orbit != null ? OriginRoot.ReadVel(v.orbit, ut) : Vector3d.zero;
                Vector3d toLayout = Planetarium.Zup.LocalToWorld(to.xzy);
                double velDeg = vel.magnitude > 0 ? Vector3d.Angle(vel, toLayout) : double.NaN;
                d["turned"] = new Dictionary<string, object>
                {
                    { "star", turned.ToString() }, { "distanceM", to.magnitude }, { "upDeg", Vector3d.Angle(v.ReferenceTransform.up, to.normalized) },
                    { "velocityDeg", Num(velDeg) }, { "speedMps", vel.magnitude },
                    { "missM", Num(to.magnitude * Math.Sin(velDeg * Math.PI / 180.0)) }, { "packed", v.packed },
                };
            }
            ITargetable t = FlightGlobals.fetch?.VesselTarget;
            d["target"] = t?.GetDisplayName();
            CelestialBody main = v.mainBody;
            var place = new Dictionary<string, object>
            {
                { "mainBody", main?.bodyName }, { "fromMainBodyM", main != null ? (v.GetWorldPos3D() - main.position).magnitude : double.NaN },
                { "mainBodySoi", main != null ? main.sphereOfInfluence : double.NaN }, { "inGap", OriginRoot.IsOrigin(main) },
                { "ut", Planetarium.GetUniversalTime() }, { "warpRate", TimeWarp.CurrentRate }, { "warpIndex", TimeWarp.CurrentRateIndex },
                { "orbitSpeed", v.orbit != null ? v.orbit.getOrbitalVelocityAtUT(Planetarium.GetUniversalTime()).magnitude : double.NaN },
            };
            BlueshiftDrive bs = BlueshiftDrive.Instance;
            if (bs != null && BlueshiftDrive.Working)
            {
                Dictionary<string, object> zones = bs.Zones();
                if (main != null && zones.TryGetValue(main.bodyName, out object z)) place["zoneM"] = z;
                var shown = new Dictionary<string, object>();
                foreach (CelestialBody s in OriginRoot.Stars())
                {
                    Vbid id = OriginRoot.IdOf(s);
                    if (id == null) continue;
                    shown[s.bodyName] = new Dictionary<string, object>
                    {
                        { "id", id.ToString() }, { "soi", s.sphereOfInfluence }, { "zone", zones.TryGetValue(s.bodyName, out object sz) ? sz : null },
                    };
                }
                place["shownStars"] = shown;
                List<Dictionary<string, object>> raw = bs.Raw(v);
                if (raw.Count > 0)
                {
                    place["where"] = raw[0]["where"];
                    place["warpSpeedC"] = raw[0]["warpSpeed"];
                }
            }
            d["place"] = place;
            return d;
        }

        private static object Num(double x) => double.IsNaN(x) || double.IsInfinity(x) ? (object)null : x;

        private static object Turn(IDictionary<string, object> body)
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (!HighLogic.LoadedSceneIsFlight || v == null) return Refuse("Only in flight.");
            string text = Str(body, "star");
            if (text == null || !Vbid.TryParse(text, out Vbid star) || star == null) return Refuse("star must be a star VBID.");
            var d = new Dictionary<string, object> { { "ok", true } };
            if (Str(body, "clear") == "true")
            {
                FlightRecord was = FlightRecords.Remove(v.id, "dev route (no target)");
                if (FlightGlobals.fetch != null && FlightGlobals.fetch.VesselTarget != null) FlightGlobals.fetch.SetVesselTarget(null, true);
                if (StarTarget.Current != null) StarTarget.Remove();
                if (v.Autopilot != null && v.Autopilot.Mode == VesselAutopilot.AutopilotMode.Target) v.Autopilot.SetMode(VesselAutopilot.AutopilotMode.StabilityAssist);
                d["clearedRecord"] = was?.Star?.ToString();
            }
            if (!StarPlaces.WorldPosition(star, out Vector3d at)) return Refuse("The star's place is not known.");
            turned = star;
            Vector3d dir = (at - v.GetWorldPos3D()).normalized;
            Quaternion turn = Quaternion.FromToRotation(v.ReferenceTransform.up, dir);
            v.SetRotation(turn * v.transform.rotation);
            if (v.Autopilot != null && v.Autopilot.SAS != null) v.Autopilot.SAS.LockRotation(v.ReferenceTransform.rotation);
            foreach (Part p in v.parts)
                if (p.rb != null) p.rb.angularVelocity = Vector3.zero;
            d["aimErrorDeg"] = Vector3d.Angle(v.ReferenceTransform.up, dir);
            d["distanceM"] = (at - v.GetWorldPos3D()).magnitude;
            d["target"] = FlightGlobals.fetch?.VesselTarget?.GetDisplayName();
            d["record"] = FlightRecords.For(v)?.Star?.ToString();
            return d;
        }

        private static Vbid turned;

        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static object Anomalies(IDictionary<string, object> body)
        {
            Type scType = BlueshiftBodies.ScenarioType;
            Type an = BlueshiftBodies.AnomalyType;
            if (scType == null || an == null) return Refuse("Blueshift is not loaded.");
            object sc = scType.GetField("shared", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(null);
            if (sc == null) return Refuse("No Blueshift scenario in this scene.");
            var d = new Dictionary<string, object> { { "ok", true } };
            int sample = (int)Number(body, "sample", 0);
            if (sample > 0)
            {
                if (BlueshiftBodies.AnomalyOrbit == null) return Refuse("The anomaly patch is off: " + BlueshiftBodies.AnomalyFailure);
                object template = null;
                if (scType.GetField("anomalyTemplates", Any)?.GetValue(sc) is IList templates)
                    foreach (object t in templates)
                        if (Convert.ToString(an.GetField("spawnMode")?.GetValue(t), CultureInfo.InvariantCulture) == "randomOrbit") { template = t; break; }
                if (template == null) return Refuse("No randomOrbit anomaly template.");
                int refusedBefore = BlueshiftBodies.HostsRefused, skippedBefore = BlueshiftBodies.SpawnsSkipped;
                var hosts = new Dictionary<string, int>();
                int nonTravel = 0, nulls = 0, notFinite = 0, notClear = 0;
                int openBefore = BlueshiftBodies.RefusedOpen, lowBefore = BlueshiftBodies.RefusedLow;
                for (int i = 0; i < sample; i++)
                {
                    object copy = Activator.CreateInstance(an, template);
                    var o = (Orbit)BlueshiftBodies.AnomalyOrbit.Invoke(copy, new[] { copy });
                    if (o == null || o.referenceBody == null) { nulls++; continue; }
                    string name = o.referenceBody.bodyName;
                    hosts[name] = hosts.TryGetValue(name, out int k) ? k + 1 : 1;
                    if (NonTravelBodies.Is(o.referenceBody)) nonTravel++;
                    if (double.IsNaN(o.semiMajorAxis) || double.IsNaN(o.eccentricity)) notFinite++;
                    if (!BlueshiftBodies.GoodAnomalyOrbit(o)) notClear++;
                }
                d["sample"] = new Dictionary<string, object>
                {
                    { "draws", sample }, { "nonTravelHosts", nonTravel }, { "noOrbit", nulls }, { "notFinite", notFinite },
                    { "notClear", notClear }, { "refusedOpen", BlueshiftBodies.RefusedOpen - openBefore }, { "refusedLow", BlueshiftBodies.RefusedLow - lowBefore },
                    { "refusedFirstPicks", BlueshiftBodies.HostsRefused - refusedBefore }, { "skipped", BlueshiftBodies.SpawnsSkipped - skippedBefore },
                    { "hosts", hosts }, { "bodies", FlightGlobals.Bodies.Count },
                };
            }
            if (Str(body, "expire") == "true")
            {
                // Blueshift's own expiry (it runs it after each check): anomalies past their lifetime leave its list.
                MethodInfo expire = scType.GetMethod("removeExpiredAnomalies", Any, null, Type.EmptyTypes, null);
                if (expire == null) return Refuse("Blueshift's removeExpiredAnomalies not found.");
                int before = (scType.GetField("spaceAnomalies", Any)?.GetValue(sc) as IList)?.Count ?? -1;
                expire.Invoke(sc, null);
                expire.Invoke(sc, null); // the first pass dates new ones, the second removes the expired
                d["expired"] = before - ((scType.GetField("spaceAnomalies", Any)?.GetValue(sc) as IList)?.Count ?? -1);
            }
            if (Str(body, "spawn") == "true")
            {
                MethodInfo check = scType.GetMethod("checkForNewAnomalies", Any, null, Type.EmptyTypes, null);
                if (check == null) return Refuse("Blueshift's checkForNewAnomalies not found.");
                int before = (scType.GetField("spaceAnomalies", Any)?.GetValue(sc) as IList)?.Count ?? -1;
                BlueshiftBodies.DevGeneratedHostsOnly = Str(body, "generatedOnly") == "true";
                try { check.Invoke(sc, null); }
                finally { BlueshiftBodies.DevGeneratedHostsOnly = false; }
                d["spawned"] = ((scType.GetField("spaceAnomalies", Any)?.GetValue(sc) as IList)?.Count ?? -1) - before;
            }
            var list = new List<object>();
            if (scType.GetField("spaceAnomalies", Any)?.GetValue(sc) is IList anomalies)
                foreach (object a in anomalies)
                {
                    string id = an.GetField("vesselId")?.GetValue(a) as string;
                    Vessel v = FindVessel(id);
                    list.Add(new Dictionary<string, object>
                    {
                        { "name", an.GetField("name")?.GetValue(a) }, { "vesselName", an.GetField("vesselName")?.GetValue(a) },
                        { "spawnMode", Convert.ToString(an.GetField("spawnMode")?.GetValue(a), CultureInfo.InvariantCulture) },
                        { "fixedBody", an.GetField("fixedBody")?.GetValue(a) }, { "vesselId", id }, { "vessel", v != null },
                        { "mainBody", v?.mainBody?.bodyName }, { "hostNonTravel", v != null && NonTravelBodies.Is(v.mainBody) },
                        { "hostLiveGenerated", v != null && v.mainBody != null && PoolRegistry.Find(v.mainBody) != null && !NonTravelBodies.Is(v.mainBody) },
                        { "sma", v?.orbit != null ? v.orbit.semiMajorAxis : double.NaN }, { "finite", v?.orbit != null && !double.IsNaN(v.orbit.semiMajorAxis) && !double.IsNaN(v.orbit.eccentricity) },
                        { "periapsisM", v?.orbit != null ? v.orbit.PeR : double.NaN },
                        { "orbitProblem", v?.orbit != null ? BlueshiftBodies.AnomalyOrbitProblem(v.orbit, out _) : "no vessel" },
                    });
                }
            d["anomalies"] = list;
            var unk = new List<object>();
            if (FlightGlobals.Vessels != null)
                foreach (Vessel v in FlightGlobals.Vessels)
                    if (v != null && v.vesselName != null && v.vesselName.Contains("UNK-"))
                        unk.Add(new Dictionary<string, object>
                        {
                            { "name", v.vesselName }, { "id", v.id.ToString("N") }, { "mainBody", v.mainBody?.bodyName },
                            { "nonTravel", NonTravelBodies.Is(v.mainBody) }, { "live", v.mainBody != null && PoolRegistry.Find(v.mainBody) != null },
                            { "sma", v.orbit != null ? v.orbit.semiMajorAxis : double.NaN },
                        });
            d["unkVessels"] = unk;
            d["counters"] = new Dictionary<string, object> { { "refused", BlueshiftBodies.HostsRefused }, { "skipped", BlueshiftBodies.SpawnsSkipped }, { "last", BlueshiftBodies.LastRefused } };
            return d;
        }

        private static Vessel FindVessel(string id)
        {
            if (string.IsNullOrEmpty(id) || FlightGlobals.Vessels == null) return null;
            string want = id.Replace("-", "");
            foreach (Vessel v in FlightGlobals.Vessels)
                if (v != null && v.id.ToString("N") == want) return v;
            return null;
        }

        private static string Str(IDictionary<string, object> body, string key) =>
            body != null && body.TryGetValue(key, out object v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : null;

        private static double Number(IDictionary<string, object> body, string key, double fallback) =>
            double.TryParse(Str(body, key), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : fallback;

        private static Dictionary<string, object> Refuse(string reason) => new Dictionary<string, object> { { "ok", false }, { "reason", reason } };
    }
}
#endif
