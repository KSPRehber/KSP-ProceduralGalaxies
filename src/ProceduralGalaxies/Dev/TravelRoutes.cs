#if PG_AGENT_BRIDGE
using System;
using System.Collections.Generic;
using System.Globalization;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Sky;
using ProceduralGalaxies.Core.Travel;
using ProceduralGalaxies.Persistence;
using ProceduralGalaxies.Pool;
using ProceduralGalaxies.Stars;
using ProceduralGalaxies.Swap;

namespace ProceduralGalaxies.Dev
{
    /// <summary>
    /// P4 step 2 routes for the travel transaction (<see cref="TravelTransaction"/>), driven by <c>tools/ingame/p4step2.py</c>
    /// and <c>tools/ingame/dpool.py trips</c>. Dev only (agent-bridge build). Refusals are <c>{ok:false, reason}</c>.
    /// <list type="bullet">
    /// <item>GET /travel: the step, the planned destination and its gate (rows, reasons, trip kind, the groups, exit status),
    /// the plan (skip, departure and arrival UT, arrival orbit values and REF), the active vessel (pid, persistentId, body,
    /// orbit, its slot group, the stamp the next save writes), each slot group's system, the re-skin path, the last trip's
    /// log and the scenario's TRAVELLER record.</item>
    /// <item>POST /travel/plan {star | "kerbol"}: the destination for the next /travel/start; starts generating it on a worker
    /// when the trip re-skins (<c>pending</c> until it is done). Answers as GET /travel.</item>
    /// <item>POST /travel/start {star?}: starts the trip (the planned destination unless <c>star</c> is given). A trip in
    /// scene (an Insert, a re-skin in scene) has arrived when this answers; a re-skin by reload answers "reloading", and a
    /// failed one "recovering": poll GET /travel until <c>last.state</c> is arrived, recovered or failed.</item>
    /// <item>GET /travel/ui, POST /travel/ui {open, mode, arriveAt, click, addNode, clearNodes, captureNodeOnArrival}: the Travel tab and the
    /// confirm window (P4 step 5); click presses an enabled navigator button by its caption; addNode adds a maneuver node that
    /// many seconds ahead; GET also lists the active vessel's nodes with stock's prediction after each (P4 step 6).</item>
    /// <item>GET /travel also returns <c>ledger</c>: the last one-place check (P4 step 4, scene, vessels, duplicates).</item>
    /// <item>POST /travel/fail {step}: the next trip throws once at that step (backup, pack, hop, park, apply, terrain,
    /// restore, skip, insert, commit; "none" clears; "crash" ends the process right after the commit save, P4 step 4). "apply"
    /// also hides the re-skinned group's slots first, as a failed apply does.</item>
    /// <item>POST /travel/reskin-path {path: scene | reload}: how re-skin trips run (double pool step 5, Q5: in scene; the
    /// reload is the fallback). Trips that re-skin the traveller's own group always reload. Not saved; scene by default.</item>
    /// <item>P4 step 6: /travel/plan and /travel/start take {arriveAt: planet name or VBID | star}; plan remembers it.</item>
    /// <item>P4 step 3: /travel/plan and /travel/start take {mode: jump | cruise} (jump by default; plan remembers it).
    /// POST /travel/settings {exitRadiusM, cruiseFromEscapeOrbit, maxTripDurationS, maxUniversalTimeS, cruiseSpeedFractionOfC,
    /// reset}: the values trips use, changed from the current ones (reset: from the defaults first); answers with them.
    /// POST /travel/warp-exit: stock's warp to the active vessel's crossing of the exit radius, or why not.</item>
    /// </list>
    /// </summary>
    internal static class TravelRoutes
    {
        private static readonly string[] Steps = { "backup", "pack", "hop", "park", "apply", "terrain", "restore", "skip", "insert", "commit" };

        private static Vbid planned;
        private static TravelMode plannedMode = TravelMode.Jump;
        /// <summary>P4 step 6: the planet to arrive at ({arriveAt: name} on plan or start; "star" or empty for the star).</summary>
        private static ArrivalTarget plannedTarget;

        private static ArrivalTarget ParseTarget(string text) =>
            string.IsNullOrEmpty(text) || text == "star" ? null : new ArrivalTarget(Vbid.TryParse(text, out Vbid id) ? id : null, text);

        public static object Dispatch(string method, string path, IDictionary<string, object> body)
        {
            string key = method + " " + path;
            try
            {
                switch (key)
                {
                    case "GET /travel": return Get();
                    case "POST /travel/plan": return Plan(body);
                    case "POST /travel/start": return Start(body);
                    case "POST /travel/fail": return Fail(body);
                    case "GET /travel/ui": return UiState();
                    case "POST /travel/ui": return Ui(body);
                    case "POST /travel/reskin-path": return ReskinPath(body);
                    case "POST /travel/settings": return SettingsRoute(body);
                    case "POST /travel/warp-exit": return WarpExit();
                    default: return null;
                }
            }
            catch (Exception e)
            {
                Log.Error("Travel route " + key + " threw: " + e);
                return Refuse(e.GetType().Name + ": " + e.Message);
            }
        }

        private static TravelTransaction Tx => TravelTransaction.Instance;

        private static object Get()
        {
            var d = Ok("travel");
            GalaxyScenario sc = GalaxyScenario.Instance;
            d["scene"] = HighLogic.LoadedScene.ToString();
            d["ut"] = Planetarium.fetch != null ? Planetarium.GetUniversalTime() : (object)null;
            d["step"] = Tx?.Step.ToString();
            d["busy"] = Tx != null && Tx.Busy;
            d["failArmed"] = Tx?.FailAt;
            d["planned"] = planned?.ToString();
            d["plannedMode"] = plannedMode.ToString();
            d["settings"] = Tx != null ? SettingsRow(Tx.Settings) : null;
            d["jumpDurationS"] = TravelSettings.Default.JumpDurationS;
            d["currentSystem"] = sc?.CurrentSystem?.ToString();
            var groups = new List<object>();
            if (sc != null)
                foreach (Vbid s in TripCheck.LoadedSystems(sc)) groups.Add(s?.ToString());
            d["groups"] = groups; // each slot group's system, index = group (null: empty)
            d["reskinPath"] = TravelTransaction.ReskinByReload ? "reload" : "scene";
            d["revertBlocked"] = sc?.RevertBlocked;
            d["canRevertToLaunch"] = HighLogic.LoadedSceneIsFlight ? (object)FlightDriver.CanRevertToPostInit : null;
            var parked = new Dictionary<string, object>();
            if (sc != null)
                foreach (string system in sc.Parked.Systems)
                    if (Vbid.TryParse(system, out Vbid id)) parked[system] = sc.Parked.Get(id).Count;
            d["parkedBySystem"] = parked;
            d["active"] = HighLogic.LoadedSceneIsFlight ? Active(FlightGlobals.ActiveVessel) : null;
            if (Tx != null && planned != null && HighLogic.LoadedSceneIsFlight && FlightGlobals.ActiveVessel != null && !Tx.Busy)
                d["check"] = Check(Tx.Check(planned, plannedMode, plannedTarget));
            d["last"] = Tx?.Last != null ? LogRow(Tx.Last) : null;
            d["record"] = sc?.LastTrip != null ? Values(sc.LastTrip.ToValues()) : null;
            d["ledger"] = Ledger();
            return d;
        }

        // ------------------------------------------------------------------ the Travel tab (P4 step 5)

        /// <summary>What the Travel tab and the confirm window show, and the navigator's buttons with their captions.</summary>
        private static object UiState()
        {
            var d = Ok("travel ui");
            d["navigatorOpen"] = UI.NavigatorController.Current != null && UI.NavigatorController.Current.IsOpen;
            d["panel"] = UI.TravelPanel.Instance?.Describe();
            d["confirm"] = UI.TravelConfirmPanel.Current?.Describe();
            Vessel active = HighLogic.LoadedSceneIsFlight ? FlightGlobals.ActiveVessel : null;
            d["nodes"] = ManeuverHelpers.DescribeNodes(active);
            d["patches"] = ManeuverHelpers.DescribePatches(active);
            d["bodyCheck"] = BodyCheck(UI.TravelPanel.Instance?.CurrentCheck);
            d["elementsCheck"] = active != null ? ManeuverHelpers.ElementsCheck(active) : null;
            d["captureNodeOnArrival"] = UI.NavigatorSettings.CaptureNodeOnArrival;
            var buttons = new List<object>();
            foreach (UnityEngine.UI.Button b in NavigatorButtons())
                buttons.Add(new Dictionary<string, object> { { "caption", Caption(b) }, { "interactable", b.interactable } });
            d["buttons"] = buttons;
            return d;
        }

        /// <summary>
        /// Drives the Travel tab as a player would, without the mouse (the bridge's clicks need ydotool):
        /// {open: true|false} opens the navigator on the Travel tab or closes it; {mode: jump|cruise}; {click: caption} presses
        /// the enabled navigator button with that caption (Button.onClick, so the tab's own handler runs), refused when it
        /// is missing or disabled; {resetStats: true} starts the tab's cost counters again (P4 step 8). Answers as GET /travel/ui.
        /// </summary>
        private static object Ui(IDictionary<string, object> body)
        {
            UI.NavigatorController nav = UI.NavigatorController.Current;
            if (nav == null) return Refuse("The navigator is not built.");
            string open = Str(body, "open");
            if (open == "true")
            {
                nav.SetOpen(true);
                nav.ShowPanel<UI.TravelPanel>();
            }
            else if (open == "false") nav.SetOpen(false);
            string mode = Str(body, "mode");
            if (mode != null)
            {
                if (!ParseMode(mode, TravelMode.Jump, out TravelMode m, out string why)) return Refuse(why);
                UI.TravelPanel.Instance?.SetMode(m);
            }
            if (body != null && body.ContainsKey("arriveAt")) UI.TravelPanel.Instance?.SetArriveAt(Str(body, "arriveAt"));
            if (Str(body, "resetStats") == "true") UI.TravelPanel.Instance?.ResetStats();
            string capture = Str(body, "captureNodeOnArrival");
            if (capture != null) UI.NavigatorSettings.CaptureNodeOnArrival = capture == "true";
            if (Str(body, "clearNodes") == "true")
            {
                Vessel v = FlightGlobals.ActiveVessel;
                if (v?.patchedConicSolver != null)
                    while (v.patchedConicSolver.maneuverNodes.Count > 0) v.patchedConicSolver.RemoveManeuverNode(v.patchedConicSolver.maneuverNodes[0]);
            }
            string approach = Str(body, "approach");
            if (approach != null)
            {
                var r = (Dictionary<string, object>)UiState();
                r["approach"] = Approach(approach, Dbl(body, "aroundUt"), Dbl(body, "spanS"));
                return r;
            }
            string addNode = Str(body, "addNode");
            if (addNode != null)
            {
                Vessel v = FlightGlobals.ActiveVessel;
                if (v == null || v.patchedConicSolver == null) return Refuse("No active vessel with a flight plan.");
                double dt = double.TryParse(addNode, NumberStyles.Float, CultureInfo.InvariantCulture, out double x) ? x : 600;
                v.patchedConicSolver.AddManeuverNode(Planetarium.GetUniversalTime() + dt);
            }
            string click = Str(body, "click");
            string clicked = null;
            if (click != null)
            {
                UnityEngine.UI.Button hit = null, disabled = null;
                foreach (UnityEngine.UI.Button b in NavigatorButtons())
                    if (Caption(b) == click)
                    {
                        if (b.interactable) { hit = b; break; }
                        disabled = b;
                    }
                if (hit == null)
                    return Refuse(disabled != null ? "'" + click + "' is disabled." : "No button '" + click + "' is on screen.");
                hit.onClick.Invoke();
                clicked = click;
                Log.Info("Travel route: pressed '" + click + "'");
            }
            var d = (Dictionary<string, object>)UiState();
            d["clicked"] = clicked;
            return d;
        }

        /// <summary>
        /// The destination's planets as the plan has them (TripStar bodies) against KSP's live bodies of the same name, when
        /// the destination is loaded: position now (about the star, m apart) and mean motion (relative difference).
        /// </summary>
        private static List<object> BodyCheck(TripCheck c)
        {
            var list = new List<object>();
            if (c?.Plan?.Destination?.Bodies == null) return list;
            double now = Planetarium.GetUniversalTime();
            foreach (KeyValuePair<int, ArrivalBody> kv in ArrivalTargeting.Planets(c.Plan.Destination.Bodies))
            {
                ArrivalBody b = kv.Value;
                CelestialBody live = null;
                foreach (CelestialBody cb in FlightGlobals.Bodies)
                    if (cb != null && cb.orbit != null && TripCheck.Clean(cb.displayName) == b.Name) live = cb;
                var row = new Dictionary<string, object> { { "name", b.Name }, { "live", live != null ? live.bodyName : null } };
                if (live != null)
                {
                    Core.Orbits.Double3 core = b.Orbit.StateAt(now).Position;
                    Vector3d ksp = live.orbit.getRelativePositionAtUT(now);
                    row["positionM"] = (new Core.Orbits.Double3(ksp.x, ksp.y, ksp.z) - core).Length;
                    row["meanMotionRel"] = live.orbit.meanMotion / b.Orbit.MeanMotion - 1;
                    row["muRel"] = live.orbit.referenceBody.gravParameter / b.Orbit.GravitationalParameter - 1;
                    row["smaRel"] = live.orbit.semiMajorAxis / b.Orbit.SemiMajorAxis - 1;
                    row["soiM"] = live.sphereOfInfluence;
                    row["periodS"] = live.orbit.period;
                    KspOrbitValues spec = KspOrbitValues.FromElements(b.Orbit);
                    Orbit o = live.orbit;
                    row["ksp"] = new List<object> { o.inclination, o.LAN, o.argumentOfPeriapsis, o.meanAnomalyAtEpoch, o.epoch, o.eccentricity };
                    row["spec"] = new List<object> { spec.InclinationDeg, spec.AscendingNodeDeg, spec.ArgPeriapsisDeg, spec.MeanAnomalyAtEpochRad, spec.EpochS, spec.Eccentricity };
                    row["kspMeanAnomalyNow"] = o.getMeanAnomalyAtUT(now);
                    row["specMeanAnomalyNow"] = OrbitMathMean(b.Orbit, now);
                }
                list.Add(row);
            }
            return list;
        }

        /// <summary>
        /// The closest approach between the active vessel's own orbit (its first patch, as KSP propagates it) and the body named
        /// <paramref name="name"/>'s orbit, sampled every 2 s within <paramref name="spanS"/> of <paramref name="aroundUt"/>; both
        /// relative to the same star, so in the same axes. P4 step 6b: does the arrival meet the planet in KSP's own terms?
        /// </summary>
        private static Dictionary<string, object> Approach(string name, double aroundUt, double spanS)
        {
            Vessel v = FlightGlobals.ActiveVessel;
            CelestialBody target = null;
            foreach (CelestialBody cb in FlightGlobals.Bodies)
                if (cb != null && cb.orbit != null && (TripCheck.Clean(cb.displayName) == name || cb.bodyName == name)) target = cb;
            var d = new Dictionary<string, object> { { "name", name } };
            if (v?.orbit == null || target == null || target.orbit.referenceBody != v.orbit.referenceBody)
            {
                d["error"] = "no vessel orbit, no such body, or not about the same star";
                return d;
            }
            if (!(spanS > 0)) spanS = 2e5;
            double best = double.MaxValue, bestUt = double.NaN;
            for (double t = aroundUt - spanS; t <= aroundUt + spanS; t += 2)
            {
                double dist = (v.orbit.getRelativePositionAtUT(t) - target.orbit.getRelativePositionAtUT(t)).magnitude;
                if (dist < best) { best = dist; bestUt = t; }
            }
            d["closestM"] = best;
            d["atUt"] = bestUt;
            // The same at the asked time, from Core's propagation of KSP's own elements (both bodies), and the radii and the angle
            // between the two (the same in any turn of the axes): does KSP's propagation agree with Core's?
            Core.Orbits.KeplerElements ve = ManeuverHelpers.ElementsOf(v.orbit), pe = ManeuverHelpers.ElementsOf(target.orbit);
            Core.Orbits.Double3 cv = ve.StateAt(aroundUt).Position, cp = pe.StateAt(aroundUt).Position;
            Vector3d kv = v.orbit.getRelativePositionAtUT(aroundUt), kp = target.orbit.getRelativePositionAtUT(aroundUt);
            d["coreDistanceM"] = (cv - cp).Length;
            d["kspDistanceM"] = (kv - kp).magnitude;
            d["coreRadiiM"] = new List<object> { cv.Length, cp.Length };
            d["kspRadiiM"] = new List<object> { kv.magnitude, kp.magnitude };
            d["vesselElements"] = new List<object> { v.orbit.semiMajorAxis, v.orbit.eccentricity, v.orbit.inclination, v.orbit.LAN, v.orbit.argumentOfPeriapsis,
                v.orbit.meanAnomalyAtEpoch, v.orbit.epoch };
            d["soiM"] = target.sphereOfInfluence;
            d["radiusM"] = target.Radius;
            d["planetSpeedMps"] = target.orbit.getOrbitalSpeedAt(bestUt);
            d["relSpeedMps"] = (v.orbit.getOrbitalVelocityAtUT(bestUt) - target.orbit.getOrbitalVelocityAtUT(bestUt)).magnitude;
            return d;
        }

        private static double OrbitMathMean(Core.Orbits.KeplerElements el, double ut) => Math.IEEERemainder(el.MeanAnomalyAt(ut), 2 * Math.PI);

        /// <summary>The active buttons under the navigator's canvas (the sidebar and its windows).</summary>
        private static List<UnityEngine.UI.Button> NavigatorButtons()
        {
            var list = new List<UnityEngine.UI.Button>();
            foreach (UnityEngine.UI.Button b in UnityEngine.Object.FindObjectsOfType<UnityEngine.UI.Button>())
                if (b != null && b.isActiveAndEnabled && UnderNavigator(b.transform)) list.Add(b);
            return list;
        }

        /// <summary>True under the navigator's canvas root (PG_Navigator, itself a child of the host object).</summary>
        private static bool UnderNavigator(UnityEngine.Transform t)
        {
            for (; t != null; t = t.parent)
                if (t.name == "PG_Navigator") return true;
            return false;
        }

        private static string Caption(UnityEngine.UI.Button b)
        {
            TMPro.TMP_Text t = b.GetComponentInChildren<TMPro.TMP_Text>();
            if (t != null) return t.text;
            UnityEngine.UI.Text l = b.GetComponentInChildren<UnityEngine.UI.Text>();
            return l != null ? l.text : "";
        }

        /// <summary>The last one-place check (P4 step 4, Persistence/VesselLedger: run on every scene load).</summary>
        private static object Ledger()
        {
            Persistence.VesselLedger.Result r = Persistence.VesselLedger.Last;
            if (r == null) return null;
            var dups = new List<object>();
            foreach (VesselDuplicate dup in r.Duplicates) dups.Add(new Dictionary<string, object> { { "pid", dup.Pid }, { "places", new List<string>(dup.Places) } });
            return new Dictionary<string, object>
            {
                { "scene", r.Scene }, { "ageS", (DateTime.UtcNow - r.At).TotalSeconds }, { "vessels", r.Vessels }, { "duplicates", dups },
            };
        }

        private static object Plan(IDictionary<string, object> body)
        {
            GalaxyScenario sc = GalaxyScenario.Instance;
            if (sc == null || !sc.IsInitialized) return Refuse("No galaxy in this save.");
            if (Tx == null) return Refuse("The TravelTransaction addon is missing.");
            Vbid star = ParseStar(sc, Str(body, "star"), out string why);
            if (star == null) return Refuse(why);
            if (!ParseMode(Str(body, "mode"), plannedMode, out TravelMode mode, out why)) return Refuse(why);
            planned = star;
            plannedMode = mode;
            plannedTarget = ParseTarget(Str(body, "arriveAt"));
            Tx.Prepared(star, out bool pending, out string error);
            Log.Info("Travel route: planned " + star + (pending ? " (generating)" : ""));
            var d = (Dictionary<string, object>)Get();
            d["pending"] = pending;
            if (error != null) d["prepareError"] = error;
            return d;
        }

        private static object Start(IDictionary<string, object> body)
        {
            GalaxyScenario sc = GalaxyScenario.Instance;
            if (sc == null || !sc.IsInitialized) return Refuse("No galaxy in this save.");
            if (Tx == null) return Refuse("The TravelTransaction addon is missing.");
            Vbid star = planned;
            string text = Str(body, "star");
            if (text != null)
            {
                star = ParseStar(sc, text, out string why);
                if (star == null) return Refuse(why);
            }
            if (star == null) return Refuse("No destination: POST /travel/plan first, or pass star.");
            if (!ParseMode(Str(body, "mode"), plannedMode, out TravelMode mode, out string modeWhy)) return Refuse(modeWhy);
            ArrivalTarget target = body != null && body.ContainsKey("arriveAt") ? ParseTarget(Str(body, "arriveAt")) : plannedTarget;
            if (!Tx.TryStart(star, mode, target, out string reason, out bool pending))
            {
                var r = Refuse(reason);
                r["pending"] = pending;
                if (HighLogic.LoadedSceneIsFlight && FlightGlobals.ActiveVessel != null && !Tx.Busy) r["check"] = Check(Tx.Check(star, mode, target));
                return r;
            }
            var d = Ok("Trip started: " + Tx.Last.State);
            d["state"] = Tx.Last.State;
            d["last"] = LogRow(Tx.Last);
            return d;
        }

        private static object Fail(IDictionary<string, object> body)
        {
            if (Tx == null) return Refuse("The TravelTransaction addon is missing.");
            string step = (Str(body, "step") ?? "").Trim().ToLowerInvariant();
            if (step == "" || step == "none")
            {
                Tx.FailAt = null;
                return Ok("No failure armed");
            }
            if (Array.IndexOf(Steps, step) < 0 && step != "crash")
                return Refuse("step must be one of " + string.Join(", ", Steps) + ", crash (the process ends after the commit save) or none.");
            Tx.FailAt = step;
            Log.Info("Travel route: the next trip fails at " + step);
            return Ok("The next trip fails at " + step);
        }

        private static object ReskinPath(IDictionary<string, object> body)
        {
            string path = (Str(body, "path") ?? "").Trim().ToLowerInvariant();
            if (path != "scene" && path != "reload") return Refuse("path must be scene or reload.");
            TravelTransaction.ReskinByReload = path == "reload";
            Log.Info("Travel route: re-skin trips run " + (path == "reload" ? "by reload (the fallback)" : "in scene"));
            var d = Ok("Re-skin trips run " + (path == "reload" ? "by reload" : "in scene"));
            d["reskinPath"] = path;
            return d;
        }

        private static object SettingsRoute(IDictionary<string, object> body)
        {
            if (Tx == null) return Refuse("The TravelTransaction addon is missing.");
            TravelSettings from = Str(body, "reset") == "true" ? TravelSettings.Default : Tx.Settings;
            double? D(string k)
            {
                string t = Str(body, k);
                return t != null && double.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double x)
                    ? x : (double?)null;
            }
            string esc = Str(body, "cruiseFromEscapeOrbit");
            try
            {
                Tx.Settings = from.With(D("cruiseSpeedFractionOfC"), D("exitRadiusM"), esc != null ? esc == "true" : (bool?)null, D("maxTripDurationS"),
                    D("maxUniversalTimeS"));
            }
            catch (ArgumentException e)
            {
                return Refuse(e.Message);
            }
            Log.Info("Travel route: settings exit " + Tx.Settings.ExitRadiusM + " m, cruise from escape orbit " + Tx.Settings.CruiseFromEscapeOrbit +
                     ", max trip " + Tx.Settings.MaxTripDurationS + " s, max UT " + Tx.Settings.MaxUniversalTimeS + " s, cruise " + Tx.Settings.CruiseSpeedFractionOfC + " c");
            var d = Ok("Travel settings set");
            d["settings"] = SettingsRow(Tx.Settings);
            return d;
        }

        private static object WarpExit()
        {
            if (Tx == null) return Refuse("The TravelTransaction addon is missing.");
            string why = Tx.WarpToExit();
            if (why != null) return Refuse(why);
            var d = Ok("Warping to the exit radius");
            d["warpRate"] = TimeWarp.fetch != null ? TimeWarp.CurrentRate : 1f;
            d["ut"] = Planetarium.GetUniversalTime();
            return d;
        }

        private static bool ParseMode(string text, TravelMode fallback, out TravelMode mode, out string why)
        {
            why = null;
            mode = fallback;
            if (text == null) return true;
            switch (text.Trim().ToLowerInvariant())
            {
                case "jump": mode = TravelMode.Jump; return true;
                case "cruise": mode = TravelMode.Cruise; return true;
                default: why = "mode must be jump or cruise."; return false;
            }
        }

        private static Dictionary<string, object> SettingsRow(TravelSettings t) => new Dictionary<string, object>
        {
            { "exitRadiusM", t.ExitRadiusM }, { "entryRadiusM", t.EntryRadiusM }, { "cruiseFromEscapeOrbit", t.CruiseFromEscapeOrbit },
            { "maxTripDurationS", t.MaxTripDurationS }, { "maxUniversalTimeS", t.MaxUniversalTimeS }, { "cruiseSpeedFractionOfC", t.CruiseSpeedFractionOfC },
            { "cruiseSpeedMps", t.CruiseSpeedMps }, { "jumpDurationS", t.JumpDurationS },
        };

        // ------------------------------------------------------------------ rows

        private static Dictionary<string, object> Check(TripCheck c)
        {
            var rows = new List<object>();
            if (c.Gate != null)
                foreach (TravelCheck r in c.Gate.Checks)
                    rows.Add(new Dictionary<string, object> { { "id", r.Id.ToString() }, { "label", r.Label }, { "passed", r.Passed }, { "detail", r.Detail } });
            var toPark = new List<object>();
            foreach (Vessel v in c.ToPark) toPark.Add(new Dictionary<string, object> { { "pid", v.id.ToString("N") }, { "name", v.vesselName } });
            var d = new Dictionary<string, object>
            {
                { "destination", c.Destination?.ToString() }, { "destinationName", c.DestinationName }, { "origin", c.Origin?.ToString() },
                { "route", c.Route?.ToString() }, { "kind", c.Route?.Kind.ToString() }, { "reskins", c.Route != null && c.Route.Reskins },
                { "canStart", c.CanStart }, { "pending", c.Pending }, { "reasons", new List<object>(c.Reasons) }, { "problems", new List<object>(c.Problems) },
                { "rows", rows }, { "gateWarnings", c.Gate != null ? new List<object>(c.Gate.Warnings) : null }, { "toPark", toPark },
                { "distanceLy", double.IsNaN(c.DistanceLy) ? (object)null : c.DistanceLy }, { "planProblem", c.PlanProblem },
                // Double pool step 5: the traveller's group, the group showing (or re-skinned to) the destination, what leaves KSP.
                { "hereGroup", c.HereGroup }, { "destinationGroup", c.Route?.DestinationGroup }, { "tripGroup", c.Route?.TripGroup },
                { "replaces", c.Route?.ParkedSystem?.ToString() }, { "replacedName", c.ReplacedName },
                { "replacesOrigin", c.Route != null && c.Route.ReplacesOrigin },
                { "path", c.Route == null || !c.Route.Reskins ? "scene" : c.Route.ReplacesOrigin || TravelTransaction.ReskinByReload ? "reload" : "scene" },
            };
            if (c.Exit.HasValue)
            {
                ExitStatus s = c.Exit.Value;
                d["exit"] = new Dictionary<string, object>
                {
                    { "state", s.State.ToString() }, { "distanceM", s.DistanceM }, { "isEscaping", s.IsEscaping }, { "timeToExitS", Num(s.TimeToExitS) },
                };
            }
            if (c.Plan != null)
            {
                TripPlan p = c.Plan;
                var plan = new Dictionary<string, object>
                {
                    { "valid", p.IsValid }, { "issues", new List<object>(p.Issues) }, { "warnings", new List<object>(p.Warnings) },
                    { "mode", p.Mode.ToString() }, { "departureUt", p.DepartureUt }, { "arrivalUt", p.ArrivalUt }, { "durationS", p.DurationS },
                    { "exitCoastS", Num(p.ExitCoastS) }, { "interstellarDurationS", Num(p.InterstellarDurationS) }, { "cruiseSpeedMps", Num(p.CruiseSpeedMps) },
                    { "distanceLy", p.DistanceLy }, { "clearance", p.Clearance.IsClear ? "clear" : p.Clearance.Warning },
                };
                if (p.Target != null)
                    plan["target"] = new Dictionary<string, object>
                    {
                        { "planet", p.Target.PlanetName }, { "delayS", p.Target.DelayS }, { "altitudeM", p.Target.AltitudeM },
                        { "periapsisM", p.Target.PlanetPeriapsisM }, { "impactM", p.Target.ImpactParameterM }, { "relSpeedMps", p.Target.RelativeSpeedMps },
                        { "missM", p.Target.MissM }, { "excessMps", p.Arrival?.ExcessSpeedMps },
                    };
                var planets = new List<object>();
                foreach (KeyValuePair<int, ArrivalBody> kv in ArrivalTargeting.Planets(p.Destination.Bodies)) planets.Add(kv.Value.Name);
                plan["planets"] = planets;
                if (p.Arrival != null && c.Route != null && !c.Route.IsRefused)
                {
                    ArrivalOrbit a = ArrivalOrbit.FromPlan(p.Arrival, c.Route);
                    plan["arrival"] = new Dictionary<string, object>
                    {
                        { "reference", a.Reference.ToString() }, { "referenceBody", a.ReferenceBody.ToString() }, { "values", a.Values.ToString() },
                        { "sma", a.Values.SemiMajorAxisM }, { "ecc", a.Values.Eccentricity }, { "periapsisM", a.Values.PeriapsisM },
                        { "entryRadiusM", p.Arrival.EntryRadiusM }, { "timeToPeriapsisS", p.Arrival.TimeToPeriapsisS }, { "situation", a.SituationName },
                    };
                }
                d["plan"] = plan;
            }
            return d;
        }

        private static Dictionary<string, object> Active(Vessel v)
        {
            if (v == null) return null;
            Orbit o = v.orbit;
            CelestialBody body = v.mainBody;
            int refIndex = body != null ? body.flightGlobalsIndex : -1;
            var d = new Dictionary<string, object>
            {
                { "pid", v.id.ToString("N") }, { "persistentId", v.persistentId }, { "name", v.vesselName }, { "situation", v.situation.ToString() },
                { "packed", v.packed }, { "loaded", v.loaded }, { "mainBody", body != null ? body.bodyName : null }, { "ref", refIndex },
                { "star", body != null ? ActiveStar.StarOf(body).bodyName : null }, { "inPoolSystem", VesselParking.InPoolSystem(v) },
                { "group", body != null ? PoolRegistry.GroupOf(body) : -1 },
                { "altitude", v.altitude }, { "crew", v.GetCrewCount() },
                // What the next save writes as PG_BODY for this REF (VbidStamping on a scratch node; the vessel is not touched).
                { "stampNow", refIndex >= 0 ? VbidStamping.Stamp(new ConfigNode("ORBIT"), refIndex, "'" + v.vesselName + "' (route check)") : null },
            };
            if (o != null) d["orbit"] = Orbit(TravelTransaction.OrbitOf(v));
            return d;
        }

        private static Dictionary<string, object> LogRow(TripLog l)
        {
            var d = new Dictionary<string, object>
            {
                { "state", l.State }, { "destination", l.Destination?.ToString() }, { "destinationName", l.DestinationName }, { "origin", l.Origin?.ToString() },
                { "kind", l.Kind.ToString() }, { "route", l.Route }, { "mode", l.Mode }, { "travel", l.Travel }, { "vessel", l.VesselName }, { "pid", l.Pid.ToString("N") },
                { "alarmsDeleted", new List<object>(l.AlarmsDeleted) },
                { "captureNode", l.CaptureNode }, { "captureNodeUt", l.CaptureNodeUt }, { "captureNodeDvMps", l.CaptureNodeDvMps },
                { "captureBody", l.CaptureBody }, { "target", l.Target }, { "targetPeriapsisM", l.TargetPeriapsisM }, { "targetDelayS", l.TargetDelayS },
                { "targetMeetUt", l.TargetMeetUt },
                { "hereGroup", l.HereGroup }, { "destinationGroup", l.DestinationGroup }, { "reskinGroup", l.ReskinGroup },
                { "arrivalGroup", l.ArrivalGroup }, { "replacesOrigin", l.ReplacesOrigin }, { "replaced", l.Replaced?.ToString() },
                { "replacedName", l.ReplacedName },
                { "persistentId", l.PersistentId }, { "originBody", l.OriginBody }, { "hopBody", l.HopBody }, { "targetsCleared", l.TargetsCleared },
                { "departureUt", l.DepartureUt }, { "plannedArrivalUt", l.PlannedArrivalUt }, { "durationS", l.DurationS },
                { "skippedFrom", Num(l.SkippedFrom) }, { "skippedTo", Num(l.SkippedTo) },
                { "refIndex", l.RefIndex }, { "expectedStamp", l.ExpectedStamp }, { "warnings", new List<object>(l.Warnings) },
                { "backupFile", l.BackupFile }, { "backupIndex", l.BackupIndex }, { "commitFile", l.CommitFile }, { "reloadIndex", l.ReloadIndex },
                { "packed", l.Packed }, { "expectedToPark", l.ExpectedToPark }, { "parked", l.Parked },
                { "parkedInDestinationBefore", l.ParkedInDestinationBefore }, { "restored", l.Restored }, { "expectedToRestore", l.ExpectedToRestore },
                { "pqsReset", l.PqsReset }, { "commNetReset", l.CommNetReset },
                { "failAt", l.FailAt }, { "failedStep", l.FailedStep }, { "failure", l.Failure }, { "injected", l.Injected },
                { "recovering", l.Recovering }, { "recovered", l.Recovered },
                { "totalMs", l.TotalMs }, { "loadMs", Num(l.LoadMs) },
                { "arrivedUt", Num(l.ArrivedUt) }, { "arrivedPid", l.ArrivedPid == Guid.Empty ? null : l.ArrivedPid.ToString("N") },
                { "arrivedPersistentId", l.ArrivedPersistentId }, { "arrivedBody", l.ArrivedBody }, { "arrivedPacked", l.ArrivedPacked },
                { "pidMatches", l.ArrivedPid == l.Pid }, { "persistentIdMatches", l.ArrivedPersistentId == l.PersistentId },
            };
            var ms = new Dictionary<string, object>();
            foreach (KeyValuePair<string, double> kv in l.StepMs) ms[kv.Key] = kv.Value;
            d["stepMs"] = ms;
            if (l.RefIndex >= 0)
                d["values"] = new Dictionary<string, object>
                {
                    { "text", l.Values.ToString() }, { "sma", l.Values.SemiMajorAxisM }, { "ecc", l.Values.Eccentricity },
                    { "periapsisM", l.Values.PeriapsisM }, { "inc", l.Values.InclinationDeg }, { "lan", l.Values.AscendingNodeDeg },
                    { "argPe", l.Values.ArgPeriapsisDeg }, { "mna", l.Values.MeanAnomalyAtEpochRad }, { "epoch", l.Values.EpochS },
                };
            d["arrivalOrbit"] = l.ArrivalAtInsert != null ? Orbit(l.ArrivalAtInsert) : null;
            d["record"] = l.Record != null ? Values(l.Record.ToValues()) : null;
            return d;
        }

        private static Dictionary<string, object> Orbit(TripLog.OrbitRow o) => o == null ? null : new Dictionary<string, object>
        {
            { "body", o.Body }, { "ref", o.Ref }, { "sma", o.Sma }, { "ecc", o.Ecc }, { "peR", o.PeR }, { "inc", o.Inc }, { "lan", o.Lan },
            { "argPe", o.ArgPe }, { "mEp", o.MeanAnomalyAtEpoch }, { "epoch", o.Epoch }, { "packed", o.Packed }, { "ut", o.Ut },
        };

        private static Dictionary<string, object> Values(IReadOnlyList<KeyValuePair<string, string>> values)
        {
            var d = new Dictionary<string, object>();
            foreach (KeyValuePair<string, string> kv in values) d[kv.Key] = kv.Value;
            return d;
        }

        private static Vbid ParseStar(GalaxyScenario sc, string text, out string why)
        {
            why = null;
            if (string.IsNullOrEmpty(text))
            {
                why = "star is required (a star VBID, or kerbol).";
                return null;
            }
            if (text.Equals("kerbol", StringComparison.OrdinalIgnoreCase) || text.Equals("home", StringComparison.OrdinalIgnoreCase))
                return HomeSystem.Id(sc.Seed);
            if (!Vbid.TryParse(text, out Vbid star) || star.Depth != 0)
            {
                why = "Bad star VBID '" + text + "'.";
                return null;
            }
            return star;
        }

        private static object Num(double x) => double.IsNaN(x) || double.IsInfinity(x) ? null : (object)x;

        private static double Dbl(IDictionary<string, object> body, string key) =>
            double.TryParse(Str(body, key), NumberStyles.Float, CultureInfo.InvariantCulture, out double x) ? x : double.NaN;

        private static string Str(IDictionary<string, object> body, string key) =>
            body != null && body.TryGetValue(key, out object v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : null;

        private static Dictionary<string, object> Ok(string message) => new Dictionary<string, object> { { "ok", true }, { "message", message } };

        private static Dictionary<string, object> Refuse(string reason) => new Dictionary<string, object> { { "ok", false }, { "reason", reason } };
    }
}
#endif
