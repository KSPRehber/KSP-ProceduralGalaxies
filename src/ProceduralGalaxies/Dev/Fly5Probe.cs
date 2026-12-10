#if PG_AGENT_BRIDGE
using System;
using System.Collections.Generic;
using System.Globalization;
using ProceduralGalaxies.Compat;
using ProceduralGalaxies.Core.Flight;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Flight;
using UnityEngine;

namespace ProceduralGalaxies.Dev
{
    /// <summary>
    /// Dev routes for flying plan step 5a (<c>tools/ingame/fly5.py</c>): the Blueshift drive adapter's readings and the
    /// controls a test needs to fly it without a keyboard.
    /// <list type="bullet">
    /// <item><c>GET /fly5</c>: the drive (as the card and the gate see it), Blueshift's raw engine readings, its zones and
    /// interstellar multiplier, the saved cruises, the guard's stage and the warp.</item>
    /// <item><c>POST /fly5/multiplier {value}</c>: Blueshift's <c>interstellarWarpSpeedMultiplier</c> (until the next scene).</item>
    /// <item><c>POST /fly5/ignite</c>: stages the warp engine parts (activates them).</item>
    /// <item><c>POST /fly5/throttle {value}</c>: the main throttle, 0 to 1.</item>
    /// <item><c>POST /fly5/aim {star, snap}</c>: "Point at target" for <c>star</c> (default: the travel destination); with
    /// <c>snap</c> the vessel is also turned at once so its control part's up faces the star.</item>
    /// <item><c>POST /fly5/zones</c>: Blueshift's zones rebuilt now.</item>
    /// <item><c>POST /fly5/find {minLy, maxLy, max}</c>: generated stars at that distance from home (for picking test
    /// destinations), nearest first.</item>
    /// <item><c>POST /fly5/cheats {propellant, electricity}</c>: stock's infinite propellant and electricity cheats (Blueshift's
    /// generator and coils honour them), so the test craft needs no tanks for a 100 ly flight.</item>
    /// <item><c>POST /fly5/quickload {file}</c>: stock's F9 for a save of this folder made in flight: straight back into
    /// flight, so a load into flight can be tested (the bridge's loads land in the Space Center).</item>
    /// </list>
    /// </summary>
    internal static class Fly5Probe
    {
        public static object Dispatch(string method, string path, IDictionary<string, object> body)
        {
            switch (method + " " + path)
            {
                case "GET /fly5": return State();
                case "POST /fly5/multiplier": return Multiplier(body);
                case "POST /fly5/ignite": return Ignite();
                case "POST /fly5/throttle": return Throttle(body);
                case "POST /fly5/aim": return Aim(body);
                case "POST /fly5/zones": return Zones();
                case "POST /fly5/cheats": return Cheats(body);
                case "POST /fly5/find": return Find(body);
                case "POST /fly5/quickload": return Quickload(body);
                default: return null;
            }
        }

        private static object Quickload(IDictionary<string, object> body)
        {
            string file = body != null && body.TryGetValue("file", out object f) ? f as string : null;
            if (string.IsNullOrEmpty(file) || file.IndexOfAny(new[] { '/', '\\', '.' }) >= 0) return Refuse("file must be a plain save name.");
            if (HighLogic.LoadedScene != GameScenes.FLIGHT) return Refuse("Not in flight.");
            string folder = HighLogic.SaveFolder;
            if (folder == "pgtest" || folder == "pgrings") return Refuse("Not in the owner's saves.");
            string path = System.IO.Path.Combine(System.IO.Path.Combine(System.IO.Path.Combine(KSPUtil.ApplicationRootPath, "saves"), folder), file + ".sfs");
            if (!System.IO.File.Exists(path)) return Refuse("No " + file + ".sfs in " + folder + ".");
            // Stock's quickload (QuickSaveLoad.onQuickloadPipelineFinished), without the upgrade pipeline.
            ConfigNode node = ConfigNode.Load(path);
            Game game = node != null ? GamePersistence.LoadGameCfg(node, file, true, false) : null;
            if (game == null || game.flightState == null || !game.compatible) return Refuse("The save did not load as a flight.");
            GamePersistence.UpdateScenarioModules(game);
            GameEvents.onGameStatePostLoad.Fire(node);
            FlightDriver.StartAndFocusVessel(game, game.flightState.activeVesselIdx);
            return new Dictionary<string, object> { { "ok", true }, { "done", "Loading " + file + " into flight." } };
        }

        private static Dictionary<string, object> State()
        {
            var d = new Dictionary<string, object>
            {
                { "ok", true }, { "scene", HighLogic.LoadedScene.ToString() }, { "found", new Dictionary<string, string>(WarpDriveCompat.Found) },
                { "adapterWorking", BlueshiftDrive.Working }, { "adapterFailure", BlueshiftDrive.Failure }, { "zoneRefreshes", BlueshiftDrive.RefreshCount },
                { "cruisesPending", DriveCruises.Pending.Count }, { "cruisesRestored", DriveCruises.Restored }, { "lastRestore", DriveCruises.LastRestore },
                { "lastRestoreOffMps", double.IsNaN(DriveCruises.LastOffMps) ? (double?)null : DriveCruises.LastOffMps },
                { "wakes", BlueshiftFlight.Wakes }, { "autoRecord", BlueshiftFlight.LastAutoRecord },
                { "drives", WarpDrives.All.Count },
            };
            BlueshiftDrive bs = BlueshiftDrive.Instance;
            if (bs != null && BlueshiftDrive.Working) d["multiplier"] = bs.Multiplier;
            if (!HighLogic.LoadedSceneIsFlight) return d;
            d["ut"] = Planetarium.GetUniversalTime();
            d["warp"] = new Dictionary<string, object> { { "index", TimeWarp.CurrentRateIndex }, { "rate", TimeWarp.CurrentRate } };
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null) return d;
            double ut = Planetarium.GetUniversalTime();
            double orbitSpeed = v.orbit != null ? v.orbit.getOrbitalVelocityAtUT(ut).magnitude : double.NaN;
            d["active"] = new Dictionary<string, object>
            {
                { "name", v.vesselName }, { "id", v.id.ToString("N") }, { "mainBody", v.mainBody?.bodyName }, { "situation", v.situation.ToString() },
                { "packed", v.packed }, { "altitude", v.altitude }, { "obtSpeed", v.obt_speed }, { "orbitSpeed", orbitSpeed },
                { "throttle", FlightInputHandler.state != null ? FlightInputHandler.state.mainThrottle : -1f },
                { "sas", v.ActionGroups[KSPActionGroup.SAS] }, { "autopilot", v.Autopilot?.Mode.ToString() },
                { "target", FlightGlobals.fetch?.VesselTarget?.GetDisplayName() },
            };
            WarpDriveState s = WarpDrives.Describe(v);
            if (s != null)
                d["drive"] = new Dictionary<string, object>
                {
                    { "name", s.Name }, { "engaged", s.Engaged }, { "locked", s.CourseLocked }, { "speedC", s.SpeedC }, { "topSpeedC", s.TopSpeedC },
                    { "problem", s.Problem }, { "translationMps", WarpDrives.TranslationSpeedMps(v) },
                };
            if (bs != null)
            {
                d["engines"] = bs.Raw(v);
                d["zones"] = bs.Zones();
            }
            FlightRecord r = FlightRecords.For(v);
            if (r != null)
            {
                var rec = new Dictionary<string, object>
                {
                    { "star", r.Star.ToString() }, { "name", StarPlaces.NameOf(r.Star) }, { "source", r.Source }, { "loaded", StarPlaces.IsLoaded(r.Star) },
                    { "rootOn", StarPlaces.RootOn(r.Star) }, { "inSystem", StarPlaces.InSystemOf(v, r.Star) },
                };
                if (StarPlaces.WorldPosition(r.Star, out Vector3d at))
                {
                    rec["distanceM"] = (at - v.GetWorldPos3D()).magnitude;
                    rec["aimErrorDeg"] = Vector3d.Angle(v.ReferenceTransform.up, (at - v.GetWorldPos3D()).normalized);
                }
                CelestialBody b = StarPlaces.BodyOf(r.Star);
                if (b != null) rec["soi"] = b.sphereOfInfluence;
                d["record"] = rec;
            }
            ApproachGuard g = ApproachGuard.Instance;
            if (g != null)
            {
                var ev = new List<string>(ApproachGuard.Events);
                d["guard"] = new Dictionary<string, object>
                {
                    { "stage", g.Stage.ToString() }, { "status", g.Status }, { "distanceM", g.DistanceM }, { "speedMps", g.SpeedMps },
                    { "stopRadiusM", g.StopRadiusM }, { "running", g.Running }, { "worstShare", ApproachGuard.WorstShare },
                    { "throttleSeconds", float.IsNaN(ApproachGuard.ThrottleSeconds) ? (float?)null : ApproachGuard.ThrottleSeconds },
                    { "events", ev.Count > 12 ? ev.GetRange(ev.Count - 12, 12) : ev }, { "lastError", ApproachGuard.LastError },
                    { "dropOutMarginM", ApproachGuard.LastDropOutMarginM },
                };
            }
            return d;
        }

        private static object Multiplier(IDictionary<string, object> body)
        {
            BlueshiftDrive bs = BlueshiftDrive.Instance;
            if (bs == null || !BlueshiftDrive.Working) return Refuse("The Blueshift adapter is off: " + BlueshiftDrive.Failure);
            double x = Num(body, "value", double.NaN);
            if (!(x > 0)) return Refuse("value must be above 0.");
            float before = bs.Multiplier;
            bs.Multiplier = (float)x;
            Log.Info("Dev: Blueshift interstellar multiplier " + before + " -> " + x);
            return new Dictionary<string, object> { { "ok", true }, { "before", before }, { "now", bs.Multiplier } };
        }

        private static object Ignite()
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (!HighLogic.LoadedSceneIsFlight || v == null) return Refuse("Only in flight.");
            int n = 0;
            foreach (Part p in v.parts)
                foreach (PartModule m in p.Modules)
                {
                    if (!(m is ModuleEngines e) || m.GetType().FullName != BlueshiftDrive.EngineTypeName) continue;
                    if (p.State != PartStates.ACTIVE) p.force_activate();
                    if (!e.EngineIgnited) e.Activate();
                    n++;
                }
            return n > 0 ? new Dictionary<string, object> { { "ok", true }, { "engines", n } } : Refuse("No Blueshift warp engine on the vessel.");
        }

        private static object Throttle(IDictionary<string, object> body)
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (!HighLogic.LoadedSceneIsFlight || v == null) return Refuse("Only in flight.");
            float t = Mathf.Clamp01((float)Num(body, "value", 0));
            if (FlightInputHandler.state != null) FlightInputHandler.state.mainThrottle = t;
            v.ctrlState.mainThrottle = t;
            return new Dictionary<string, object> { { "ok", true }, { "throttle", t } };
        }

        private static object Aim(IDictionary<string, object> body)
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (!HighLogic.LoadedSceneIsFlight || v == null) return Refuse("Only in flight.");
            string text = Str(body, "star");
            Vbid star = text != null && Vbid.TryParse(text, out Vbid id) ? id : Navigation.Destination ?? FlightRecords.For(v)?.Star;
            if (star == null) return Refuse("No star given and no destination.");
            string why = FlyThere.PointAtTarget(v, star, out string done);
            var d = new Dictionary<string, object> { { "ok", why == null }, { "reason", why }, { "done", done } };
            if (Str(body, "snap") == "true" && StarPlaces.WorldPosition(star, out Vector3d at))
            {
                Vector3d dir = (at - v.GetWorldPos3D()).normalized;
                Quaternion turn = Quaternion.FromToRotation(v.ReferenceTransform.up, dir);
                v.SetRotation(turn * v.transform.rotation);
                if (v.Autopilot != null && v.Autopilot.SAS != null) v.Autopilot.SAS.LockRotation(v.ReferenceTransform.rotation);
                foreach (Part p in v.parts)
                    if (p.rb != null) p.rb.angularVelocity = Vector3.zero;
                d["aimErrorDeg"] = Vector3d.Angle(v.ReferenceTransform.up, dir);
            }
            return d;
        }

        private static object Cheats(IDictionary<string, object> body)
        {
            if (Str(body, "propellant") != null) CheatOptions.InfinitePropellant = Str(body, "propellant") == "true";
            if (Str(body, "electricity") != null) CheatOptions.InfiniteElectricity = Str(body, "electricity") == "true";
            return new Dictionary<string, object>
            {
                { "ok", true }, { "propellant", CheatOptions.InfinitePropellant }, { "electricity", CheatOptions.InfiniteElectricity },
            };
        }

        private static object Find(IDictionary<string, object> body)
        {
            UI.GalaxyContext ctx = UI.GalaxyContext.Get();
            if (ctx == null) return Refuse("No galaxy.");
            double min = Num(body, "minLy", 0), max = Num(body, "maxLy", 10);
            int n = (int)Num(body, "max", 10);
            GalaxyPosition home = Core.Sky.HomeSystem.Position(ctx.Parameters);
            int reach = (int)Math.Ceiling(max / ctx.Parameters.SectorSizeLy);
            var found = new List<KeyValuePair<double, Vbid>>();
            for (int dx = -reach; dx <= reach; dx++)
                for (int dy = -reach; dy <= reach; dy++)
                    for (int dz = -reach; dz <= reach; dz++)
                    {
                        var sector = new SectorCoord(home.Sector.X + dx, home.Sector.Y + dy, home.Sector.Z + dz);
                        foreach (StarRecord r in ctx.Stars.Generate(sector))
                        {
                            var at = new GalaxyPosition(sector, r.LocalMilliLyX / 1000.0, r.LocalMilliLyY / 1000.0, r.LocalMilliLyZ / 1000.0);
                            double ly = home.DistanceLy(at, ctx.Parameters);
                            if (ly >= min && ly <= max) found.Add(new KeyValuePair<double, Vbid>(ly, r.Id));
                        }
                    }
            found.Sort((a, b) => a.Key.CompareTo(b.Key));
            var list = new List<object>();
            for (int i = 0; i < found.Count && i < n; i++)
                list.Add(new Dictionary<string, object> { { "id", found[i].Value.ToString() }, { "ly", found[i].Key } });
            return new Dictionary<string, object> { { "ok", true }, { "stars", list }, { "count", found.Count } };
        }

        private static object Zones()
        {
            BlueshiftDrive bs = BlueshiftDrive.Instance;
            if (bs == null) return Refuse("No Blueshift adapter.");
            string why = bs.RefreshZones("dev route");
            return new Dictionary<string, object> { { "ok", why == null }, { "reason", why }, { "zones", bs.Zones() }, { "refreshes", BlueshiftDrive.RefreshCount } };
        }

        private static string Str(IDictionary<string, object> body, string key) =>
            body != null && body.TryGetValue(key, out object v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : null;

        private static double Num(IDictionary<string, object> body, string key, double fallback) =>
            double.TryParse(Str(body, key), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : fallback;

        private static Dictionary<string, object> Refuse(string reason) => new Dictionary<string, object> { { "ok", false }, { "reason", reason } };
    }
}
#endif
