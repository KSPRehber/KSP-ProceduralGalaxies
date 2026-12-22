#if PG_AGENT_BRIDGE
using System;
using System.Collections.Generic;
using System.Globalization;
using ProceduralGalaxies.Core.Flight;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Flight;
using ProceduralGalaxies.Persistence;
using ProceduralGalaxies.Pool;
using ProceduralGalaxies.Swap;
using UnityEngine;

namespace ProceduralGalaxies.Dev
{
    /// <summary>
    /// Dev routes for flying plan step 4 (<c>tools/ingame/fly4.py</c>): the flight records, the approach guard's readouts, the
    /// dev drive (a real velocity at drive speed), placing the ship, re-anchor, a second ship for formation checks, and the
    /// target and map marker readouts.
    /// <list type="bullet">
    /// <item><c>GET /fly4</c>: everything the test reads.</item>
    /// <item><c>POST /fly4/record {star | clear}</c>, <c>POST /fly4/point {star}</c> ("Point at target").</item>
    /// <item><c>POST /fly4/drive {on, star, speedC, keepMps, aimOffsetM}</c>.</item>
    /// <item><c>POST /fly4/place {star, distanceM, inboundMps, lateralMps}</c>: the active ship <c>distanceM</c> from the star
    /// on the side it is now, moving with the star plus the given speeds.</item>
    /// <item><c>POST /fly4/warp {index, instant, glideTo}</c>, <c>POST /fly4/reanchor</c>, <c>POST /fly4/reload</c>, <c>POST /fly4/reset</c>.</item>
    /// <item><c>POST /fly4/spawn-copy {dx, dy, dz, name}</c>: a crewless copy of the active vessel at an offset (layout frame);
    /// <c>POST /fly4/pair {name}</c>: its distance from the active vessel.</item>
    /// <item><c>POST /fly4/replaces {star}</c>: what loading it would replace (FD8 warning included) and the card's line.</item>
    /// </list>
    /// </summary>
    internal static class FlightProbe
    {
        public static object Dispatch(string method, string path, IDictionary<string, object> body)
        {
            switch (method + " " + path)
            {
                case "GET /fly4": return State();
                case "POST /fly4/record": return Record(body);
                case "POST /fly4/point": return Point(body);
                case "POST /fly4/drive": return Drive(body);
                case "POST /fly4/place": return Place(body);
                case "POST /fly4/warp": return Warp(body);
                case "POST /fly4/reanchor": return Reanchor_(body);
                case "POST /fly4/reload": return Reload(body);
                case "POST /fly4/reset": return Reset();
                case "POST /fly4/spawn-copy": return SpawnCopy(body);
                case "POST /fly4/pair": return Pair(body);
                case "POST /fly4/replaces": return Replaces(body);
                default: return null;
            }
        }

        private static Dictionary<string, object> State()
        {
            double ut = HighLogic.LoadedSceneIsFlight || HighLogic.LoadedScene == GameScenes.TRACKSTATION ? Planetarium.GetUniversalTime() : double.NaN;
            var d = new Dictionary<string, object>
            {
                { "ok", true }, { "scene", HighLogic.LoadedScene.ToString() }, { "ut", ut },
                { "anchor", OriginRoot.Anchor?.ToString() }, { "anchorStar", OriginRoot.Anchor?.Star?.ToString() }, { "rootMoves", OriginRoot.Moves },
                { "originLast", OriginRoot.Last },
            };
            var records = new List<object>();
            foreach (FlightRecord r in FlightRecords.Book.All)
                records.Add(new Dictionary<string, object>
                {
                    { "vessel", r.VesselId }, { "name", r.VesselName }, { "star", r.Star.ToString() }, { "source", r.Source }, { "drive", r.Drive },
                    { "created", r.CreatedUt },
                });
            d["records"] = records;
            d["cleared"] = new List<string>(FlightRecords.Cleared);
            d["reload"] = new Dictionary<string, object>
            {
                { "busy", FlightReload.Busy }, { "count", FlightReload.Count }, { "last", FlightReload.Last }, { "lastSeconds", FlightReload.LastSeconds },
            };
            d["lastNotice"] = SystemLoader.LastNotice;
            d["lastNoticeAge"] = SystemLoader.LastNotice != null ? Time.unscaledTime - SystemLoader.LastNoticeAt : (float?)null;
            d["drifterQueries"] = Drifters.Queries;
            SystemLoader.LoadOutcome lo = FlyThere.Loading;
            if (lo != null) d["flyLoading"] = new Dictionary<string, object> { { "star", lo.Star?.ToString() }, { "pending", lo.Pending }, { "error", lo.Error }, { "group", lo.Group } };
            GalaxyScenario sc = GalaxyScenario.Instance;
            if (sc != null)
            {
                var groups = new List<object>();
                for (int g = 0; g < sc.GroupCount; g++) groups.Add(sc.SystemIn(g)?.ToString());
                d["groups"] = groups;
                d["destination"] = sc.Destination?.ToString();
            }
            if (!HighLogic.LoadedSceneIsFlight) return d;

            Vessel v = FlightGlobals.ActiveVessel;
            if (v != null)
            {
                d["active"] = new Dictionary<string, object>
                {
                    { "name", v.vesselName }, { "id", v.id.ToString("N") }, { "mainBody", v.mainBody?.bodyName }, { "situation", v.situation.ToString() },
                    { "packed", v.packed }, { "loaded", v.loaded }, { "speedMps", v.obt_speed }, { "fromRootM", Reanchor.FromRootM(v) },
                    { "inGap", OriginRoot.IsOrigin(v.mainBody) }, { "refBody", v.orbit?.referenceBody?.bodyName }, { "ecc", v.orbit?.eccentricity },
                    { "sma", v.orbit?.semiMajorAxis }, { "nearbyLoaded", FlightGlobals.VesselsLoaded?.Count },
                    { "fromMainBodyM", v.mainBody != null ? (v.GetWorldPos3D() - v.mainBody.position).magnitude : double.NaN },
                };
                CelestialBody near = OriginRoot.NearestShownStar(v.GetWorldPos3D());
                if (near != null)
                    d["nearShown"] = new Dictionary<string, object>
                    {
                        { "body", near.bodyName }, { "id", OriginRoot.IdOf(near)?.ToString() }, { "distanceM", (near.position - v.GetWorldPos3D()).magnitude },
                    };
                FlightRecord r = FlightRecords.For(v);
                if (r != null)
                {
                    var rec = new Dictionary<string, object> { { "star", r.Star.ToString() }, { "name", StarPlaces.NameOf(r.Star) }, { "loaded", StarPlaces.IsLoaded(r.Star) },
                        { "rootOn", StarPlaces.RootOn(r.Star) }, { "inSystem", StarPlaces.InSystemOf(v, r.Star) } };
                    if (StarPlaces.WorldPosition(r.Star, out Vector3d at)) rec["distanceM"] = (at - v.GetWorldPos3D()).magnitude;
                    CelestialBody b = StarPlaces.BodyOf(r.Star);
                    if (b != null) rec["soi"] = b.sphereOfInfluence;
                    d["record"] = rec;
                }
            }
            ApproachGuard g0 = ApproachGuard.Instance;
            var guard = new Dictionary<string, object>
            {
                { "checks", ApproachGuard.Checks }, { "sleeps", ApproachGuard.Sleeps }, { "rateChanges", ApproachGuard.RateChanges },
                { "worstShare", ApproachGuard.WorstShare }, { "throttleSeconds", float.IsNaN(ApproachGuard.ThrottleSeconds) ? (float?)null : ApproachGuard.ThrottleSeconds },
                { "lastError", ApproachGuard.LastError }, { "events", new List<string>(ApproachGuard.Events) },
                { "trace", new List<string>(ApproachGuard.TraceLines) },
                { "preStepChecks", ApproachGuard.PreStepChecks }, { "preStepBeforeClock", ApproachGuard.PreStepBeforeClock },
                { "preStepAfterClock", ApproachGuard.PreStepAfterClock },
            };
            if (g0 != null)
            {
                guard["stage"] = g0.Stage.ToString();
                guard["status"] = g0.Status;
                guard["distanceM"] = g0.DistanceM;
                guard["speedMps"] = g0.SpeedMps;
                guard["stopRadiusM"] = g0.StopRadiusM;
                guard["frameSeconds"] = g0.FrameSeconds;
                guard["throttling"] = g0.ThrottleStartedAt >= 0;
                guard["running"] = g0.Running;
            }
            d["guard"] = guard;
            d["warp"] = new Dictionary<string, object>
            {
                { "index", TimeWarp.CurrentRateIndex }, { "rate", TimeWarp.CurrentRate }, { "mode", TimeWarp.WarpMode.ToString() },
            };
            d["drive"] = new Dictionary<string, object>
            {
                { "engaged", DevDrive.Instance.IsEngaged(v) }, { "speedMps", DevDrive.Instance.SpeedMps }, { "keepMps", DevDrive.Instance.KeepMps },
                { "lastJumpM", DevDrive.LastJumpM }, { "engagedName", WarpDrives.EngagedOn(v)?.Name }, { "registered", WarpDrives.All.Count },
            };
            d["reanchor"] = new Dictionary<string, object>
            {
                { "offered", Reanchor.Offered(v) }, { "count", Reanchor.Count }, { "lastWhy", Reanchor.LastWhy }, { "held", Reanchor.Pending?.Action },
                { "lastHeld", Reanchor.LastHeld }, { "lastAuto", ReanchorWatch.LastAuto }, { "stepAtM", ReanchorRules.StepAtM(Reanchor.FromRootM(v)) },
            };
            ITargetable t = FlightGlobals.fetch != null ? FlightGlobals.fetch.VesselTarget : null;
            var target = new Dictionary<string, object>
            {
                { "name", t?.GetDisplayName() }, { "type", t?.GetType().Name }, { "isStarTarget", t is StarTarget }, { "stockClearsRefused", StarTarget_KeepOnStockClear.Refused },
                { "sas", v != null && v.ActionGroups[KSPActionGroup.SAS] }, { "sasMode", v?.Autopilot?.Mode.ToString() },
            };
            if (t is StarTarget st && st.Star != null)
            {
                target["star"] = st.Star.ToString();
                if (OriginRoot.WorldOfStar(st.Star, out Vector3d w)) target["offPlaceM"] = (st.transform.position - (Vector3)w).magnitude;
                if (v != null)
                {
                    // The navball's direction to the target against the star's direction from the vessel (radians).
                    Vector3d toStar = (st.WorldPosition - v.GetWorldPos3D()).normalized;
                    Vector3d toTarget = ((Vector3d)st.GetTransform().position - v.GetWorldPos3D()).normalized;
                    target["directionErrorRad"] = Math.Acos(Math.Min(1, Math.Max(-1, Vector3d.Dot(toStar, toTarget))));
                }
            }
            d["target"] = target;
            d["marker"] = new Dictionary<string, object>
            {
                { "mapEnabled", MapView.MapIsEnabled }, { "drawn", StarTargetMarker.Last.HasValue }, { "star", StarTargetMarker.Last?.star },
                { "x", StarTargetMarker.Last?.x }, { "y", StarTargetMarker.Last?.y }, { "edge", StarTargetMarker.Last?.edge }, { "repaints", StarTargetMarker.Repaints },
            };
            // WorldOfStar (the empty target's place) against each loaded star's body: the formula agrees where both exist.
            var check = new List<object>();
            foreach (CelestialBody s in OriginRoot.Stars())
            {
                Vbid id = OriginRoot.IdOf(s);
                if (id == null || !s.gameObject.activeSelf) continue;
                if (!OriginRoot.WorldOfStar(id, out Vector3d w)) continue;
                check.Add(new Dictionary<string, object> { { "star", s.bodyName }, { "id", id.ToString() }, { "offM", (w - s.position).magnitude },
                    { "driftAllowanceM", OriginRoot.DriftAllowanceM(s, ut) } });
            }
            d["starCheck"] = check;
            return d;
        }

        private static Vbid StarArg(IDictionary<string, object> body, string key = "star")
        {
            string text = Str(body, key);
            if (text == null) return null;
            if (text == "home" && GalaxyScenario.Instance != null) return Core.Sky.HomeSystem.Id(GalaxyScenario.Instance.Seed);
            return Vbid.TryParse(text, out Vbid v) ? v : null;
        }

        private static object Record(IDictionary<string, object> body)
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (!HighLogic.LoadedSceneIsFlight || v == null) return Refuse("Only in flight.");
            if (Str(body, "clear") == "true")
            {
                FlightRecord was = FlightRecords.Remove(v.id, "dev route");
                return new Dictionary<string, object> { { "ok", true }, { "cleared", was?.Star?.ToString() } };
            }
            Vbid star = StarArg(body);
            if (star == null) return Refuse("star must be a star VBID or home.");
            FlightRecord r = FlightRecords.Point(v, star, FlightRecord.SourceDev);
            return new Dictionary<string, object> { { "ok", r != null }, { "star", r?.Star?.ToString() } };
        }

        private static object Point(IDictionary<string, object> body)
        {
            Vessel v = FlightGlobals.ActiveVessel;
            Vbid star = StarArg(body) ?? Navigation.Destination;
            string why = FlyThere.PointAtTarget(v, star, out string done);
            return why != null ? Refuse(why) : new Dictionary<string, object> { { "ok", true }, { "done", done } };
        }

        private static object Drive(IDictionary<string, object> body)
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (!HighLogic.LoadedSceneIsFlight || v == null) return Refuse("Only in flight.");
            if (Str(body, "on") == "false")
            {
                bool off = DevDrive.Instance.Disengage(v, "dev route");
                return new Dictionary<string, object> { { "ok", true }, { "was", off }, { "speedMps", v.obt_speed } };
            }
            Vbid star = StarArg(body) ?? FlightRecords.For(v)?.Star;
            if (star == null) return Refuse("No star: give one or point at a target first.");
            double speed = Num(body, "speedC", 30) * FlightConstants.SpeedOfLight;
            string why = DevDrive.Instance.Engage(v, star, speed, Num(body, "keepMps", 0), Num(body, "aimOffsetM", 0));
            if (why != null) return Refuse(why);
            return new Dictionary<string, object>
            {
                { "ok", true }, { "speedMps", v.obt_speed }, { "lastJumpM", DevDrive.LastJumpM }, { "ecc", v.orbit.eccentricity }, { "mainBody", v.mainBody?.bodyName },
            };
        }

        private static object Place(IDictionary<string, object> body)
        {
            Vessel v = FlightGlobals.ActiveVessel;
            CelestialBody root = OriginRoot.Body;
            if (!HighLogic.LoadedSceneIsFlight || v == null || root == null) return Refuse("Only in flight.");
            Vbid star = StarArg(body);
            if (star == null || !StarPlaces.WorldPosition(star, out Vector3d starWorld)) return Refuse("star must be a star VBID whose place is known.");
            double ut = Planetarium.GetUniversalTime();
            Core.Orbits.Double3 sl = OriginRoot.LayoutOfWorld(starWorld);
            var at = new Vector3d(sl.X, sl.Y, sl.Z);
            CelestialBody sb = StarPlaces.BodyOf(star);
            Vector3d starVel = sb != null && sb.orbit != null && sb.referenceBody == root ? OriginRoot.ReadVel(sb.orbit, ut) : Vector3d.zero;
            Vector3d from = OriginRoot.IsOrigin(v.mainBody) ? OriginRoot.ReadPos(v.orbit, ut) : V(OriginRoot.LayoutOfWorld(v.GetWorldPos3D()));
            Vector3d outward = (from - at).normalized;
            if (double.IsNaN(outward.x) || outward.sqrMagnitude < 0.5) outward = new Vector3d(1, 0, 0);
            Vector3d side = Vector3d.Cross(outward, new Vector3d(0, 0, 1)).normalized;
            double dist = Num(body, "distanceM", 1e13);
            Vector3d pos = at + outward * dist;
            Vector3d vel = starVel - outward * Num(body, "inboundMps", 0) + side * Num(body, "lateralMps", 0);
            string why = DevDrive.SetState(v, pos, vel, root, ut);
            if (why != null) return Refuse(why);
            return new Dictionary<string, object>
            {
                { "ok", true }, { "fromStarM", (OriginRoot.ReadPos(v.orbit, ut) - at).magnitude }, { "fromRootM", OriginRoot.ReadPos(v.orbit, ut).magnitude },
                { "jumpM", DevDrive.LastJumpM }, { "mainBody", v.mainBody?.bodyName },
            };
        }

        private static object Warp(IDictionary<string, object> body)
        {
            if (TimeWarp.fetch == null) return Refuse("No time warp here.");
            int index = (int)Num(body, "index", 0);
            TimeWarp.SetRate(index, Str(body, "instant") != "false", false);
            // glideTo: then lower it the way stock's "orbit event imminent" does, a one-second glide (no instant switch).
            if (Str(body, "glideTo") != null) TimeWarp.SetRate((int)Num(body, "glideTo", 0), false, false);
            return new Dictionary<string, object> { { "ok", true }, { "index", TimeWarp.CurrentRateIndex }, { "rate", TimeWarp.CurrentRate } };
        }

        private static object Reanchor_(IDictionary<string, object> body)
        {
            string why = Reanchor.Now(FlightGlobals.ActiveVessel, Str(body, "why") ?? "dev route");
            return why != null ? Refuse(why) : new Dictionary<string, object> { { "ok", true } };
        }

        private static object Reload(IDictionary<string, object> body)
        {
            string why = FlightReload.Start(FlightGlobals.ActiveVessel, Str(body, "why") ?? "dev route");
            return why != null ? Refuse(why) : new Dictionary<string, object> { { "ok", true } };
        }

        private static object Reset()
        {
            ApproachGuard.ResetMeasures();
            return new Dictionary<string, object> { { "ok", true } };
        }

        /// <summary>A crewless copy of the active vessel at an offset, with the same velocity (a formation partner).</summary>
        private static object SpawnCopy(IDictionary<string, object> body)
        {
            Vessel a = FlightGlobals.ActiveVessel;
            CelestialBody root = OriginRoot.Body;
            if (!HighLogic.LoadedSceneIsFlight || a == null || root == null) return Refuse("Only in flight.");
            if (a.mainBody != root) return Refuse("Only in the gap.");
            double ut = Planetarium.GetUniversalTime();
            ProtoVessel snap = a.BackupVessel();
            var node = new ConfigNode("VESSEL");
            snap.Save(node);
            Guid pid = Guid.NewGuid();
            node.SetValue("pid", pid.ToString("N"));
            node.SetValue("persistentId", FlightGlobals.GetUniquepersistentId().ToString(CultureInfo.InvariantCulture));
            node.SetValue("name", Str(body, "name") ?? "Formation partner");
            node.SetValue("type", "Probe");
            foreach (ConfigNode part in node.GetNodes("PART"))
            {
                part.RemoveValues("crew");
                part.SetValue("uid", ShipConstruction.GetUniqueFlightID(HighLogic.CurrentGame.flightState).ToString(CultureInfo.InvariantCulture));
                part.SetValue("persistentId", FlightGlobals.GetUniquepersistentId().ToString(CultureInfo.InvariantCulture));
            }
            // An empty group list, not none: stock saves a vessel loaded without one with a NullReferenceException.
            node.RemoveNodes("ACTIONGROUPS");
            node.AddNode("ACTIONGROUPS");
            Vector3d pos = OriginRoot.ReadPos(a.orbit, ut) + new Vector3d(Num(body, "dx", 60), Num(body, "dy", 0), Num(body, "dz", 0));
            Vector3d vel = OriginRoot.ReadVel(a.orbit, ut);
            var o = new Orbit();
            o.UpdateFromFixedVectors(pos, vel, root, ut);
            ConfigNode orbit = node.GetNode("ORBIT");
            orbit.SetValue("SMA", o.semiMajorAxis.ToString("R", CultureInfo.InvariantCulture));
            orbit.SetValue("ECC", o.eccentricity.ToString("R", CultureInfo.InvariantCulture));
            orbit.SetValue("INC", o.inclination.ToString("R", CultureInfo.InvariantCulture));
            orbit.SetValue("LPE", o.argumentOfPeriapsis.ToString("R", CultureInfo.InvariantCulture));
            orbit.SetValue("LAN", o.LAN.ToString("R", CultureInfo.InvariantCulture));
            orbit.SetValue("MNA", o.meanAnomalyAtEpoch.ToString("R", CultureInfo.InvariantCulture));
            orbit.SetValue("EPH", o.epoch.ToString("R", CultureInfo.InvariantCulture));
            orbit.SetValue("REF", root.flightGlobalsIndex.ToString(CultureInfo.InvariantCulture));
            FlightState state = HighLogic.CurrentGame.flightState;
            var pv = new ProtoVessel(node, HighLogic.CurrentGame);
            VbidStamping.Forget(pid);
            pv.Load(state);
            if (!state.protoVessels.Contains(pv)) state.protoVessels.Add(pv);
            Log.Info("Fly4 probe: spawned '" + pv.vesselName + "' " + (pos - OriginRoot.ReadPos(a.orbit, ut)).magnitude.ToString("F1", CultureInfo.InvariantCulture) + " m from '" + a.vesselName + "'");
            return new Dictionary<string, object> { { "ok", true }, { "pid", pid.ToString("N") }, { "name", pv.vesselName } };
        }

        private static object Pair(IDictionary<string, object> body)
        {
            Vessel a = FlightGlobals.ActiveVessel;
            string name = Str(body, "name");
            if (a == null || name == null) return Refuse("Only in flight, with a vessel name.");
            Vessel o = null;
            foreach (Vessel x in FlightGlobals.Vessels)
                if (x != null && x != a && (x.vesselName == name || x.id.ToString("N") == name)) { o = x; break; }
            if (o == null) return Refuse("No vessel '" + name + "'.");
            double ut = Planetarium.GetUniversalTime();
            var d = new Dictionary<string, object>
            {
                { "ok", true }, { "worldM", (o.GetWorldPos3D() - a.GetWorldPos3D()).magnitude }, { "loaded", o.loaded }, { "packed", o.packed },
                { "activePacked", a.packed }, { "fromRootM", Reanchor.FromRootM(a) },
            };
            if (a.orbit != null && o.orbit != null && a.orbit.referenceBody == o.orbit.referenceBody)
            {
                Vector3d rp = OriginRoot.ReadPos(o.orbit, ut) - OriginRoot.ReadPos(a.orbit, ut);
                Vector3d rv = OriginRoot.ReadVel(o.orbit, ut) - OriginRoot.ReadVel(a.orbit, ut);
                d["orbitM"] = rp.magnitude;
                d["relPos"] = new[] { rp.x, rp.y, rp.z };
                d["relVelMps"] = rv.magnitude;
            }
            return d;
        }

        private static object Replaces(IDictionary<string, object> body)
        {
            Vbid star = StarArg(body);
            if (star == null) return Refuse("star must be a star VBID.");
            Vessel v = FlightGlobals.ActiveVessel;
            return new Dictionary<string, object>
            {
                { "ok", true }, { "replaces", SystemLoader.ReplacesText(star) }, { "whyNot", SystemLoader.WhyNot(star) }, { "loadLine", FlyThere.LoadLine(star) },
                { "free", v != null && FlyThere.GroupFree(star, v.id) },
            };
        }

        private static Vector3d V(Core.Orbits.Double3 d) => new Vector3d(d.X, d.Y, d.Z);

        private static string Str(IDictionary<string, object> body, string key) =>
            body != null && body.TryGetValue(key, out object v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : null;

        private static double Num(IDictionary<string, object> body, string key, double fallback) =>
            double.TryParse(Str(body, key), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : fallback;

        private static Dictionary<string, object> Refuse(string reason) => new Dictionary<string, object> { { "ok", false }, { "reason", reason } };
    }
}
#endif
