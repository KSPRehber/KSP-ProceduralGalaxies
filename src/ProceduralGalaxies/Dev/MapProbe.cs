using System;
using System.Collections.Generic;
using System.Globalization;
using ProceduralGalaxies.Core.Map;
using ProceduralGalaxies.Core.MapData;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.GalaxyMap;
using UnityEngine;

namespace ProceduralGalaxies.Dev
{
    /// <summary>
    /// Dev routes for the galaxy map (docs/p5-plan.md step 5), on the agent bridge:
    /// <list type="bullet">
    /// <item>GET /gmap: state, tiers, timings, locks.</item>
    /// <item>POST /gmap {action: open | close | toggle | loadShown | cancelLoad}: the HUD's Load into KSP button, and dropping a
    /// load not applied yet (nothing is asked before a load since double pool step 4).</item>
    /// <item>POST /gmap/load {star, group, split}: loads a star's system into KSP now through <see cref="Swap.SystemLoader"/> (the
    /// group rule, parking, the notice); <c>group</c> (a number) overrides the rule for this load. Without <c>split</c>: the
    /// one-frame path (the gate in flight), generated on the main thread; returns what the load did. With <c>split: true</c>:
    /// the split load the galaxy map and the Tracking Station list use since double pool step 7, generated on a worker; the
    /// reply is <c>pending</c>, GET /split-load follows the job and gives the outcome.</item>
    /// <item>POST /gmap/load-group {group: 0 | 1 | auto}: every later load (the map's too) goes into that group instead of
    /// the rule's choice, until "auto" (regression scripts written for one group, such as p4step2.py's map load).</item>
    /// <item>POST /gmap/unload {group}: Tracking Station only; parks the group's vessels and hides the group, so a test can
    /// start from an empty group (players have no such action).</item>
    /// <item>GET /target; POST /target {vessel (name or pid) | body | clear}: the active vessel's target, in flight.</item>
    /// <item>POST /focus-vessel {name (or pid), distance}: the map camera on a vessel (Tracking Station, or map view in
    /// flight), at a distance in scaled-space units when given.</item>
    /// <item>POST /gmap/view {width, headingDeg, pitchDeg, star (VBID), sector "x,y,z", home, current, fly, constellations}: move the
    /// camera (and switch the constellation figures).</item>
    /// <item>POST /gmap/click {x, y, double}: a click at a screen point, as the mouse would.</item>
    /// <item>POST /gmap/pick-check {count}: the screen picker against brute force at random points and at stars.</item>
    /// <item>GET /nav; POST /nav {select, open, destination, clear, showOnMap, check}: the navigation service; GET also gives
    /// where you are and the panels' origin (double pool step 3), and <c>check</c> (a star) answers CannotTarget for it.</item>
    /// <item>POST /sky-click {x, y}: a click in the sky at a screen point.</item>
    /// <item>GET /gmap/system-check: the map's orbit geometry against KSP's own body positions (current system and home).</item>
    /// <item>POST /gmap/handoff {direction: out | in, enabled}: the hand-off with KSP's map view, and the view direction on both
    /// sides (KSP world axes) to compare.</item>
    /// </list>
    /// </summary>
    internal static class MapProbe
    {
        public static object Dispatch(string method, string path, IDictionary<string, object> body)
        {
            switch (method + " " + path)
            {
                case "GET /gmap": return GalaxyMapMode.Status();
                case "POST /gmap": return Action(body);
                case "POST /gmap/view": return View(body);
                case "POST /gmap/click": return Click(body);
                case "POST /gmap/pick-check": return PickCheck(body);
                case "POST /gmap/load": return LoadNow(body);
                case "POST /gmap/load-group": return LoadGroup(body);
                case "POST /gmap/unload": return Unload(body);
                case "GET /target": return Target(null);
                case "POST /target": return Target(body);
                case "POST /focus-vessel": return FocusVessel(body);
                case "GET /nav": return NavState();
                case "POST /nav": return Nav(body);
                case "POST /sky-click": return SkyClick(body);
                case "GET /gmap/system-check": return SystemCheck();
                case "POST /gmap/handoff": return Handoff(body);
                case "GET /gmap/forward": return ForwardNow();
                case "POST /gmap/volume": return Volume(body);
                case "POST /gmap/volume-bench": return VolumeBench(body);
                case "POST /gmap/dark-marker": return DarkMarker(body);
                default: return null;
            }
        }

        /// <summary>
        /// POST /gmap/volume-bench {width, height, repeats}: GPU time of the volume's march for the current view into a
        /// target of that size (half of 1920 x 1080 by default), by a blocking readback around many marches.
        /// </summary>
        /// <summary>
        /// POST /gmap/dark-marker {on}: the shown system's black-hole marker at the system view's exact star position (owner,
        /// 2026-12-08). Off reproduces the old behaviour for before/after pictures.
        /// </summary>
        private static object DarkMarker(IDictionary<string, object> body)
        {
            if (body != null && body.TryGetValue("on", out object v) && v != null)
                GalaxyMapMode.SystemDarkMarker = !"false".Equals(v.ToString(), StringComparison.OrdinalIgnoreCase);
            return new Dictionary<string, object> { { "ok", true }, { "on", GalaxyMapMode.SystemDarkMarker } };
        }

        private static object VolumeBench(IDictionary<string, object> body)
        {
            GalaxyMapMode m = GalaxyMapMode.Instance;
            if (!GalaxyMapMode.IsOpen) return Refuse("The map is not open.");
            var r = m.BenchVolume((int)Num(body, "width", 960), (int)Num(body, "height", 540), (int)Num(body, "repeats", 20));
            if (r == null) return Refuse("The volume is not ready.");
            r["ok"] = true;
            r["graphics"] = UnityEngine.SystemInfo.graphicsDeviceType.ToString();
            r["gpu"] = UnityEngine.SystemInfo.graphicsDeviceName;
            return r;
        }

        /// <summary>POST /gmap/volume {on, steps, lane, diffuse, noise, nearExposure}: the volumetric map's settings (deep-sky plan step 5).</summary>
        private static object Volume(IDictionary<string, object> body)
        {
            if (Str(body, "on") != null) MapSettings.Volume = Str(body, "on") == "true";
            if (Str(body, "steps") != null) MapSettings.VolumeSteps = (int)Num(body, "steps", 64);
            if (Str(body, "lane") != null) MapSettings.VolumeLaneDust = Num(body, "lane", 1);
            if (Str(body, "diffuse") != null) MapSettings.VolumeDiffuseDust = Num(body, "diffuse", 0.5);
            if (Str(body, "noise") != null) MapSettings.VolumeNoise = Num(body, "noise", 0.35);
            if (Str(body, "nearExposure") != null) MapSettings.VolumeNearExposure = Num(body, "nearExposure", 0.04);
            return GalaxyMapMode.Status();
        }

        private static object Action(IDictionary<string, object> body)
        {
            GalaxyMapMode m = GalaxyMapMode.Instance;
            if (m == null) return Refuse("No map addon.");
            string a = Str(body, "action");
            string why = null;
            if (a == "open") why = m.Open();
            else if (a == "close") m.Close(true);
            else if (a == "toggle") GalaxyMapMode.Toggle();
            else if (a == "cancelLoad") m.CancelLoad();
            else if (a == "loadShown") m.LoadShown();
            else return Refuse("action must be open, close, toggle, loadShown or cancelLoad.");
            var d = GalaxyMapMode.Status();
            if (why != null) { d["ok"] = false; d["reason"] = why; }
            return d;
        }

        private static object View(IDictionary<string, object> body)
        {
            GalaxyMapMode m = GalaxyMapMode.Instance;
            if (!GalaxyMapMode.IsOpen) return Refuse("The map is not open.");
            GalaxyMapCamera v = m.View;
            double width = Num(body, "width", v.ViewWidthLy);
            GalaxyPosition? target = null;
            if (Str(body, "star") != null)
            {
                if (!Vbid.TryParse(Str(body, "star"), out Vbid id) || id == null) return Refuse("Bad VBID.");
                target = m.Describe(id).Position;
            }
            else if (Str(body, "sector") != null)
            {
                string[] p = Str(body, "sector").Split(',');
                target = new GalaxyPosition(new SectorCoord(long.Parse(p[0], CultureInfo.InvariantCulture), long.Parse(p[1], CultureInfo.InvariantCulture),
                    long.Parse(p[2], CultureInfo.InvariantCulture)), 32, 32, 32);
            }
            else if (Str(body, "home") == "true") target = Core.Sky.HomeSystem.Position(v.Parameters);
            else if (Str(body, "current") == "true") target = m.HerePosition(); // where you are (double pool step 3)
            if (Str(body, "constellations") != null) m.ShowConstellations = Str(body, "constellations") == "true";
            if (Str(body, "bodyIndex") != null)
            {
                m.FlyToBody((int)Num(body, "bodyIndex", 0));
                var r = GalaxyMapMode.Status();
                r["bodies"] = m.SystemBodies();
                return r;
            }
            // At a system's scale the camera orbits the system's north (step 6d): roll now, so heading and pitch are measured from it.
            Vbid rollStar = null;
            if (Str(body, "star") != null) Vbid.TryParse(Str(body, "star"), out rollStar);
            else if (Str(body, "current") == "true")
            {
                rollStar = Pool.WhereYouAre.System();
                if (rollStar != null && Core.Sky.HomeSystem.IsHome(rollStar)) rollStar = null;
            }
            if (target != null)
                m.RollForJump(Str(body, "home") == "true" ? Core.Sky.SkyFrame.Home : rollStar != null ? Core.Sky.SkyFrame.ForSystem(rollStar) : (Core.Sky.SkyRotation?)null,
                    width, keepView: Str(body, "headingDeg") == null && Str(body, "pitchDeg") == null);
            if (Str(body, "headingDeg") != null) v.HeadingRad = Num(body, "headingDeg", 0) * Math.PI / 180;
            if (Str(body, "pitchDeg") != null) v.PitchRad = Num(body, "pitchDeg", 90) * Math.PI / 180;
            if (target != null) m.Unlock(); // a moved camera is no longer locked on the old target
            if (Str(body, "fly") == "true") v.FlyTo(target ?? v.Focus, width);
            else
            {
                v.StopFlying();
                if (target != null) v.Focus = target.Value;
                v.ViewWidthLy = width;
            }
            return GalaxyMapMode.Status();
        }

        /// <summary>POST /gmap/load: see the class summary.</summary>
        private static object LoadNow(IDictionary<string, object> body)
        {
            if (!Vbid.TryParse(Str(body, "star"), out Vbid star) || star == null) return Refuse("star must be a star VBID.");
            int previous = Swap.SystemLoader.GroupOverride;
            if (Str(body, "group") != null)
            {
                if (!int.TryParse(Str(body, "group"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int g) || g < 0 || g >= Pool.PoolRegistry.GroupCount)
                    return Refuse("group must be a slot group of this build (0 to " + (Pool.PoolRegistry.GroupCount - 1) + ").");
                Swap.SystemLoader.GroupOverride = g;
            }
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Swap.SystemLoader.LoadOutcome o;
            try
            {
                // split: true is double pool step 7's split load (the reply is pending; GET /split-load follows it). Without it the
                // one-frame path, whose outcome the step 4-6 scripts read from this reply.
                o = Swap.SystemLoader.LoadNow(star, Str(body, "split") == "true");
            }
            finally
            {
                Swap.SystemLoader.GroupOverride = previous;
            }
            Dictionary<string, object> d = Outcome(o);
            d["seconds"] = sw.Elapsed.TotalSeconds;
            return d;
        }

        /// <summary>A load's outcome as a route reply (ok false with the reason when it was refused or failed).</summary>
        internal static Dictionary<string, object> Outcome(Swap.SystemLoader.LoadOutcome o) => new Dictionary<string, object>
        {
            { "ok", o.Ok }, { "reason", o.Error }, { "star", o.Star?.ToString() }, { "name", o.Name }, { "alreadyLoaded", o.AlreadyLoaded },
            { "group", o.Group }, { "replaced", o.Replaced?.ToString() }, { "replacedName", o.ReplacedName }, { "parked", o.Parked },
            { "expectedToPark", o.ExpectedToPark }, { "restored", o.Restored }, { "expectedToRestore", o.ExpectedToRestore },
            { "packed", o.Packed }, { "spheresReset", o.SpheresReset }, { "targetsCleared", o.TargetsCleared }, { "notice", o.Notice },
            { "ms", o.Ms }, { "warpRate", o.WarpRate }, { "warpStopped", o.WarpStopped }, { "scene", HighLogic.LoadedScene.ToString() },
            { "pending", o.Pending }, { "split", o.Split }, { "frames", o.Frames }, { "longestWorkMs", o.LongestWorkMs }, { "wallMs", o.WallMs },
        };

        /// <summary>POST /gmap/load-group: see the class summary.</summary>
        private static object LoadGroup(IDictionary<string, object> body)
        {
            string text = Str(body, "group");
            if (text == "auto") Swap.SystemLoader.GroupOverride = -1;
            else if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int g) && g >= 0 && g < Pool.PoolRegistry.GroupCount)
                Swap.SystemLoader.GroupOverride = g;
            else return Refuse("group must be auto or a slot group of this build (0 to " + (Pool.PoolRegistry.GroupCount - 1) + ").");
            return new Dictionary<string, object> { { "ok", true }, { "groupOverride", Swap.SystemLoader.GroupOverride } };
        }

        /// <summary>POST /gmap/unload: see the class summary.</summary>
        private static object Unload(IDictionary<string, object> body)
        {
            if (HighLogic.LoadedScene != GameScenes.TRACKSTATION) return Refuse("Only in the Tracking Station.");
            GalaxyScenario sc = GalaxyScenario.Instance;
            if (sc == null) return Refuse("No galaxy.");
            if (!int.TryParse(Str(body, "group"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int g) || g < 0 || g >= Pool.PoolRegistry.GroupCount)
                return Refuse("group must be a slot group of this build (0 to " + (Pool.PoolRegistry.GroupCount - 1) + ").");
            Vbid was = sc.SystemIn(g);
            int parked = Persistence.VesselParking.ParkPoolVessels(sc, g);
            bool ok = Swap.SkinApplier.ParkGroup(sc, g, "dev unload");
            Log.Info("Dev: slot group " + g + " unloaded (was " + (was?.ToString() ?? "none") + "; " + parked + " vessels parked)");
            return new Dictionary<string, object> { { "ok", ok }, { "group", g }, { "was", was?.ToString() }, { "parked", parked } };
        }

        private static Vessel FindVessel(string nameOrPid)
        {
            if (string.IsNullOrEmpty(nameOrPid) || FlightGlobals.Vessels == null) return null;
            foreach (Vessel v in FlightGlobals.Vessels)
                if (v != null && (v.id.ToString("N") == nameOrPid || v.vesselName == nameOrPid || KSP.Localization.Localizer.Format(v.vesselName) == nameOrPid))
                    return v;
            return null;
        }

        /// <summary>GET and POST /target: see the class summary.</summary>
        private static object Target(IDictionary<string, object> body)
        {
            if (!HighLogic.LoadedSceneIsFlight || FlightGlobals.fetch == null) return Refuse("Only in flight.");
            if (body != null)
            {
                if (Str(body, "clear") == "true") FlightGlobals.fetch.SetVesselTarget(null, true);
                else if (Str(body, "vessel") != null)
                {
                    Vessel v = FindVessel(Str(body, "vessel"));
                    if (v == null) return Refuse("No vessel '" + Str(body, "vessel") + "'.");
                    FlightGlobals.fetch.SetVesselTarget(v, true);
                }
                else if (Str(body, "body") != null)
                {
                    CelestialBody b = FlightGlobals.GetBodyByName(Str(body, "body"));
                    if (b == null) return Refuse("No body '" + Str(body, "body") + "'.");
                    FlightGlobals.fetch.SetVesselTarget(b, true);
                }
                else return Refuse("Give vessel, body or clear.");
            }
            ITargetable t = FlightGlobals.fetch.VesselTarget;
            Vessel tv = t?.GetVessel();
            return new Dictionary<string, object>
            {
                { "ok", true }, { "target", t != null ? t.GetName() : null }, { "targetPid", tv != null ? tv.id.ToString("N") : null },
                { "targetGroup", t is CelestialBody cb ? Pool.PoolRegistry.GroupOf(cb) : tv != null ? Pool.PoolRegistry.GroupOf(tv.mainBody) : -1 },
            };
        }

        /// <summary>POST /focus-vessel: see the class summary.</summary>
        private static object FocusVessel(IDictionary<string, object> body)
        {
            PlanetariumCamera pc = PlanetariumCamera.fetch;
            if (pc == null) return Refuse("No map camera in this scene.");
            Vessel v = FindVessel(Str(body, "name") ?? Str(body, "pid"));
            if (v == null || v.mapObject == null) return Refuse("No such vessel with a map object.");
            pc.SetTarget(v.mapObject);
            if (Str(body, "distance") != null) pc.SetDistance((float)Num(body, "distance", pc.Distance));
            return new Dictionary<string, object>
            {
                { "ok", true }, { "target", pc.target != null ? pc.target.name : null }, { "distance", pc.Distance },
                { "group", Pool.PoolRegistry.GroupOf(v.mainBody) }, { "mainBody", v.mainBody != null ? v.mainBody.bodyName : null },
            };
        }

        private static object Click(IDictionary<string, object> body)
        {
            GalaxyMapMode m = GalaxyMapMode.Instance;
            if (!GalaxyMapMode.IsOpen) return Refuse("The map is not open.");
            m.ClickAt(new Vector2((float)Num(body, "x", Screen.width / 2.0), (float)Num(body, "y", Screen.height / 2.0)), Str(body, "double") == "true");
            return GalaxyMapMode.Status();
        }

        /// <summary>The step-5 exit check: the culling picker agrees with brute force. Half the points sit on drawn stars.</summary>
        private static object PickCheck(IDictionary<string, object> body)
        {
            GalaxyMapMode m = GalaxyMapMode.Instance;
            if (!GalaxyMapMode.IsOpen) return Refuse("The map is not open.");
            List<SectorPhotometry> sectors = m.Resolved;
            if (sectors.Count == 0) return Refuse("No resolved stars at this zoom.");
            int count = (int)Num(body, "count", 100);
            MapCameraSnapshot s = m.View.Snapshot();
            double limit = GalaxyMapScene.StarLimit(s.DistanceLy, m.Exposure);
            var rng = new System.Random(12345);
            int matches = 0, found = 0;
            double fastMs = 0, bruteMs = 0;
            var mismatches = new List<string>();
            Dictionary<string, object> sample = null;
            var onScreen = new List<(double x, double y)>();
            foreach (SectorPhotometry p in sectors)
                for (int i = 0; i < p.Count && onScreen.Count < 5000; i++)
                    if (s.Project(p.Position(i), out double x, out double y, out _) && x >= 0 && y >= 0 && x < s.ScreenWidthPx && y < s.ScreenHeightPx)
                        onScreen.Add((x, y));
            var sw = new System.Diagnostics.Stopwatch();
            for (int k = 0; k < count; k++)
            {
                double x, y;
                if (k % 2 == 0 && onScreen.Count > 0)
                {
                    var (sx, sy) = onScreen[rng.Next(onScreen.Count)];
                    x = sx + rng.NextDouble() * 6 - 3;
                    y = sy + rng.NextDouble() * 6 - 3;
                }
                else { x = rng.NextDouble() * s.ScreenWidthPx; y = rng.NextDouble() * s.ScreenHeightPx; }
                sw.Restart();
                MapStarPick a = MapScreenPicker.Pick(s, sectors, x, y, limit);
                fastMs += sw.Elapsed.TotalMilliseconds;
                sw.Restart();
                MapStarPick b = MapScreenPicker.PickBruteForce(s, sectors, x, y, limit);
                bruteMs += sw.Elapsed.TotalMilliseconds;
                bool same = a.Found == b.Found && (!a.Found || a.Id.Equals(b.Id));
                if (same) matches++;
                else if (mismatches.Count < 5) mismatches.Add(x.ToString("F0") + "," + y.ToString("F0") + ": " + a.Id + " vs " + b.Id);
                if (b.Found) { found++; if (sample == null) sample = new Dictionary<string, object> { { "x", x }, { "y", y }, { "id", b.Id.ToString() } }; }
            }
            int stars = 0;
            foreach (SectorPhotometry p in sectors) stars += p.Count;
            return new Dictionary<string, object>
            {
                { "ok", true }, { "count", count }, { "matches", matches }, { "found", found }, { "stars", stars }, { "sectors", sectors.Count },
                { "meanPickMs", fastMs / count }, { "meanBruteMs", bruteMs / count }, { "mismatches", mismatches }, { "sample", sample },
            };
        }

        private static Dictionary<string, object> NavState()
        {
            UI.GalaxyContext ctx = UI.GalaxyContext.Get();
            CelestialBody here = Pool.WhereYouAre.Star();
            CelestialBody tripStar = Pool.WhereYouAre.TripStar();
            return new Dictionary<string, object>
            {
                { "ok", true }, { "selected", Navigation.Selected?.ToString() }, { "selectedFrom", Navigation.SelectedFrom },
                { "destination", Navigation.Destination?.ToString() }, { "destinationRevision", Navigation.DestinationRevision },
                { "navigatorOpen", UI.NavigatorController.AnythingOpen },
                // Where you are (double pool step 3): the view star, its group and system, where a trip would start, and what
                // the panels measure from (null and the sector label at home).
                { "hereStar", here != null ? here.bodyName : null }, { "hereGroup", Pool.WhereYouAre.Group() },
                { "there", Pool.WhereYouAre.There() }, { "here", Pool.WhereYouAre.System()?.ToString() },
                { "tripFrom", Pool.WhereYouAre.SystemOf(tripStar)?.ToString() }, { "tripStar", tripStar != null ? tripStar.bodyName : null },
                { "originStar", ctx?.CurrentSystem?.ToString() }, { "originLabel", ctx?.OriginLabel },
                { "originRevision", ctx != null ? (object)ctx.OriginRevision : null },
            };
        }

        private static object Nav(IDictionary<string, object> body)
        {
            string why = null;
            if (Str(body, "select") != null)
            {
                if (!Vbid.TryParse(Str(body, "select"), out Vbid id) || id == null) return Refuse("Bad VBID.");
                Navigation.Select(id, "dev", Str(body, "open") == "true");
            }
            if (Str(body, "destination") != null)
            {
                if (!Vbid.TryParse(Str(body, "destination"), out Vbid id) || id == null) return Refuse("Bad VBID.");
                why = Navigation.SetDestination(id);
            }
            if (Str(body, "clear") == "true") Navigation.ClearDestination();
            string cannot = null;
            if (Str(body, "check") != null)
            {
                if (!Vbid.TryParse(Str(body, "check"), out Vbid id) || id == null) return Refuse("Bad VBID.");
                cannot = Navigation.CannotTarget(id);
            }
            if (Str(body, "showOnMap") != null)
            {
                if (!Vbid.TryParse(Str(body, "showOnMap"), out Vbid id) || id == null) return Refuse("Bad VBID.");
                why = Navigation.ShowOnMap(id);
            }
            var d = NavState();
            if (Str(body, "check") != null) d["cannotTarget"] = cannot;
            if (why != null) { d["ok"] = false; d["reason"] = why; }
            return d;
        }

        /// <summary>
        /// The map's system geometry against KSP: for each body of the materialized system (pool bodies) and of home (stock
        /// bodies), the angle between the map's position relative to the parent (galactic, back into the system frame) and
        /// KSP's, both as Zup.WorldToLocal of the world offset and as Orbit.getRelativePositionAtUT; and the length ratio.
        /// </summary>
        private static object SystemCheck()
        {
            GalaxyScenario sc = GalaxyScenario.Instance;
            if (sc == null || !sc.IsInitialized) return Refuse("No galaxy.");
            double ut = Planetarium.GetUniversalTime();
            var rows = new List<object>();
            var p = new Core.Generation.GalaxyParameters(densityPerMille: sc.DensityPerMille);

            // Each slot group's materialized system, from the same generator and mapper the swap uses.
            for (int group = 0; group < Pool.PoolRegistry.GroupCount; group++)
            {
                Vbid sys = sc.SystemIn(group);
                if (sys == null || Core.Sky.HomeSystem.IsHome(sys)) continue;
                // Generated stars and the galactic centre through the shared resolver, as MapWorker maps them (DS9).
                var gen = new Core.Generation.SectorGenerator(sc.Seed, p);
                if (!Core.Systems.GalaxyObjects.TrySystem(gen, new Core.Systems.SystemGenerator(p), new Core.Generation.RegionMap(sc.Seed, p), sys,
                        out Core.Systems.StarSystemData system) || system == null) continue;
                var spec = new Core.Ksp.KspMapper(Core.Ksp.ScaleProfile.Stock, Core.Systems.GalaxyObjects.PoolFor(sys, Core.Ksp.PoolLimits.Default)).Map(system);
                Core.Sky.SkyRotation frame = Core.Sky.SkyFrame.ForSystem(sys);
                MapSystemGeometry geo = MapWorker.GeometryFor(spec, sys);
                foreach (Pool.PoolSlot slot in Pool.PoolRegistry.SlotsOf(group))
                {
                    if (slot.IsParked || slot.Body == null || slot.Body.orbit == null) continue;
                    Vbid id = sc.SlotVbid(slot.Definition.Slot);
                    int i = -1;
                    for (int k = 0; k < geo.Bodies.Count; k++) if (id != null && id.Equals(geo.Bodies[k].Id)) { i = k; break; }
                    if (i < 0) continue;
                    rows.Add(Compare(slot.Body, geo, i, frame, ut));
                }
            }
            // Home, from KSP's stock bodies.
            CelestialBody sun = Planetarium.fetch.Sun;
            var inputs = new List<MapSystemInput>();
            var bodies = new List<CelestialBody>();
            var queue = new Queue<(CelestialBody b, int parent)>();
            foreach (CelestialBody c in sun.orbitingBodies) queue.Enqueue((c, -1));
            while (queue.Count > 0)
            {
                var (b, parent) = queue.Dequeue();
                if (b == null || b.orbit == null || Pool.PoolRegistry.Find(b) != null) continue;
                Orbit o = b.orbit;
                inputs.Add(new MapSystemInput
                {
                    Name = b.bodyName, ParentIndex = parent, IsStar = b.isStar, RadiusM = b.Radius, SemiMajorAxisM = o.semiMajorAxis,
                    Eccentricity = o.eccentricity, InclinationDeg = o.inclination, AscendingNodeDeg = o.LAN, ArgPeriapsisDeg = o.argumentOfPeriapsis,
                    MeanAnomalyAtEpochRad = o.meanAnomalyAtEpoch, EpochS = o.epoch, PeriodS = o.period,
                });
                bodies.Add(b);
                int index = inputs.Count - 1;
                foreach (CelestialBody c in b.orbitingBodies) queue.Enqueue((c, index));
            }
            MapSystemGeometry home = MapSystemGeometry.Build(inputs, null, "Kerbol", sun.Radius, Core.Sky.SkyFrame.Home);
            for (int i = 0; i < bodies.Count; i++) rows.Add(Compare(bodies[i], home, i, Core.Sky.SkyFrame.Home, ut));
            return new Dictionary<string, object> { { "ok", true }, { "ut", ut }, { "bodies", rows } };
        }

        private static Dictionary<string, object> Compare(CelestialBody b, MapSystemGeometry geo, int i, Core.Sky.SkyRotation frame, double ut)
        {
            var (gx, gy, gz) = geo.RelativePositionLy(i, ut);
            Core.Orbits.Double3 s = Core.Sky.SkyFrame.GalacticToSystem(new Core.Orbits.Double3(gx, gy, gz), frame);
            const double Ly = 9.4607304725808e15;
            var mine = new Vector3d(s.X * Ly, s.Y * Ly, s.Z * Ly);
            // KSP: getRelativePositionAtUT = Zup.WorldToLocal(the orbital-elements-frame vector), and world = that.xzy. The map's
            // system frame is the orbital-elements frame (the sky cube's too), so undo Zup on KSP's side.
            Vector3d rel = b.orbit.getRelativePositionAtUT(ut);
            Vector3d elements = Planetarium.Zup.LocalToWorld(rel);
            Vector3d world = b.position - b.referenceBody.position;
            Vector3d fromWorld = Planetarium.Zup.LocalToWorld(world.xzy);
            return new Dictionary<string, object>
            {
                { "body", b.bodyName }, { "lengthRatio", mine.magnitude / Math.Max(1, elements.magnitude) },
                { "angleDeg", Vector3d.Angle(mine, elements) }, { "angleFromWorldDeg", Vector3d.Angle(mine, fromWorld) },
                { "zupTurnDeg", Vector3d.Angle(rel, elements) },
            };
        }

        private static object Handoff(IDictionary<string, object> body)
        {
            GalaxyMapMode m = GalaxyMapMode.Instance;
            if (m == null) return Refuse("No map addon.");
            if (Str(body, "enabled") != null) MapSettings.Handoff = Str(body, "enabled") == "true";
            GalaxyMapMode.ViewAxesWorld(out Vector3d before, out Vector3d upBefore);
            string why = null;
            string dir = Str(body, "direction");
            if (dir == "out") why = m.HandoffOut();
            else if (dir == "in") why = m.HandoffIn();
            var d = GalaxyMapMode.Status();
            d["forwardBefore"] = before.ToString();
            d["upBefore"] = upBefore.ToString();
            PlanetariumCamera pc = PlanetariumCamera.fetch;
            if (pc != null)
            {
                d["stockDistance"] = pc.Distance;
                d["stockMaxDistance"] = pc.maxDistance;
                d["stockHdg"] = pc.camHdg;
                d["stockTarget"] = pc.target != null ? pc.target.name : null;
                d["stockPitch"] = pc.camPitch;
            }
            d["mapView"] = MapView.MapIsEnabled;
            if (why != null) { d["ok"] = false; d["reason"] = why; }
            return d;
        }

        /// <summary>The view direction and screen up now (galaxy map if open, else KSP's map camera), in KSP world axes.</summary>
        internal static object ForwardNow()
        {
            GalaxyMapMode.ViewAxesWorld(out Vector3d forward, out Vector3d up);
            return new Dictionary<string, object> { { "ok", true }, { "forward", forward.ToString() }, { "up", up.ToString() } };
        }

        private static object SkyClick(IDictionary<string, object> body)
        {
            Vbid id = Rendering.SkyRenderer.ClickAt(new Vector2((float)Num(body, "x", Screen.width / 2.0), (float)Num(body, "y", Screen.height / 2.0)));
            var d = NavState();
            d["picked"] = id?.ToString();
            return d;
        }

        private static string Str(IDictionary<string, object> body, string key) =>
            body != null && body.TryGetValue(key, out object v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : null;

        private static double Num(IDictionary<string, object> body, string key, double fallback) =>
            double.TryParse(Str(body, key), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : fallback;

        private static Dictionary<string, object> Refuse(string reason) => new Dictionary<string, object> { { "ok", false }, { "reason", reason } };
    }
}
