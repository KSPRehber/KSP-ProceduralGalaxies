using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using ProceduralGalaxies.Core.Browse;
using ProceduralGalaxies.Core.Flight;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Sky;
using ProceduralGalaxies.Core.Travel;
using ProceduralGalaxies.Flight;
using ProceduralGalaxies.Swap;
using UnityEngine;

namespace ProceduralGalaxies.UI
{
    /// <summary>
    /// The Travel tab (docs/ui/ui-design.md §6.5, docs/p4-plan.md step 5).
    /// <list type="bullet">
    /// <item>Destination: the one set through <see cref="Navigation"/>, or, when none is set, the favourite stars and the 12
    /// nearest (<see cref="TravelPicks"/>, built on a worker); a click sets it.</item>
    /// <item>Mode: Cruise or Jump (this session's choice; jump first, since it needs no escape orbit).</item>
    /// <item>Estimate: in flight from the trip check of the active vessel (<see cref="TravelTransaction.Check"/>, every half
    /// second); at the Space Center and in the Tracking Station from the distance alone.</item>
    /// <item>Before you go (flight): the gate's rows with their fix buttons ("Set 1×", "Delete nodes", "Warp to the exit radius")
    /// and the other reasons a trip cannot start.</item>
    /// <item>Review trip: opens <see cref="TravelConfirmPanel"/>; disabled with the reason as its caption.</item>
    /// <item>Maneuver helpers (P4 step 6): "Departure" (cruise) plans the escape burn as a stock node; "Capture" (after an
    /// arrival, destination or not) plans the burn to a circular orbit at the arrival's periapsis.</item>
    /// <item>Fly there (flying plan step 4, flight): "Point at target" writes the flight record, targets the star and loads
    /// it when a slot group is free (FD7); "Load now" otherwise, with what it replaces and who flies there (FD8).</item>
    /// <item>Deep space (FD18): "Re-anchor here" far out in the gap.</item>
    /// </list>
    /// The hierarchy is rebuilt only when its shape changes (destination, mode, scene, which rows pass, the fix buttons, the
    /// reasons); the numbers and row details are set in place between rebuilds.
    /// </summary>
    internal sealed class TravelPanel : SidebarPanel
    {
        /// <summary>The live tab, for the dev routes (P4 step 5's in-game test reads what it shows).</summary>
        internal static TravelPanel Instance { get; private set; }

        /// <summary>The last trip check (dev routes).</summary>
        internal TripCheck CurrentCheck => check;

        /// <summary>The mode chosen this session.</summary>
        internal static TravelMode Mode { get; private set; } = TravelMode.Jump;

        /// <summary>P4 step 6, "Arrive at a planet": the planet of the destination to arrive at (its name), or null for the star.</summary>
        internal static string ArriveAt { get; private set; }

        private static ArrivalTarget Target => ArriveAt != null ? new ArrivalTarget(null, ArriveAt) : null;

        private const float CheckIntervalS = 0.5f;

        private TripCheck check;
        private ManeuverHelpers.Departure departure;
        private ManeuverBurn capture;
        private float nextCheck;
        // What one check costs on the main thread (the dev routes report it; P4 step 5 measures it in game).
        private double lastCheckMs, maxCheckMs;
        // What the tab costs per frame (P4 step 8 budget: nothing when nothing changes): rebuilds, polled frames, Poll time.
        private long rebuilds, polls, pollTicks, maxPollTicks;
        private string builtShape;
        private int builtOrigin = -1;

        // Live labels, set in place between rebuilds.
        private readonly Dictionary<string, Lbl> fields = new Dictionary<string, Lbl>();
        private readonly List<KeyValuePair<TravelCheckId, Lbl>> rowDetails = new List<KeyValuePair<TravelCheckId, Lbl>>();
        private Btn review;

        // Destination picks (no destination set).
        private readonly LatestResult<TravelPicks> picksResult = new LatestResult<TravelPicks>();
        private TravelPicks picks;
        private bool picksLoading;
        private int picksOrigin = -1, picksEdits = -1;
        private string picksError;

        public TravelPanel()
        {
            Instance = this;
            Navigation.DestinationChanged += _ =>
            {
                ArriveAt = null;
                check = null;
                nextCheck = 0;
                MarkDirty();
            };
        }

        public override string Title => "Travel";

        private static TravelTransaction Tx => TravelTransaction.Instance;
        private static TravelSettings Settings => Tx != null ? Tx.Settings : TravelSettings.Default;

        internal override void OnShown()
        {
            check = null;
            nextCheck = 0;
        }

        internal void SetArriveAt(string planet)
        {
            string value = string.IsNullOrEmpty(planet) || planet == "star" ? null : planet;
            if (ArriveAt == value) return;
            ArriveAt = value;
            check = null;
            nextCheck = 0;
            MarkDirty();
        }

        internal void SetMode(TravelMode mode)
        {
            if (Mode == mode) return;
            Mode = mode;
            check = null;
            nextCheck = 0;
            MarkDirty();
        }

        // ------------------------------------------------------------------ polling

        protected override void Poll()
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            PollTimed();
            long t = System.Diagnostics.Stopwatch.GetTimestamp() - t0;
            polls++;
            pollTicks += t;
            if (t > maxPollTicks) maxPollTicks = t;
        }

        private void PollTimed()
        {
            var ctx = GalaxyContext.Get();
            if (ctx != null && ctx.OriginRevision != builtOrigin) MarkDirty();

            if (Navigation.Destination == null) PollPicks(ctx);
            if (!HighLogic.LoadedSceneIsFlight || Tx == null) return;
            if (Time.unscaledTime < nextCheck) return;
            nextCheck = Time.unscaledTime + CheckIntervalS;
            if (Tx.Busy) return;
            Vessel v = FlightGlobals.ActiveVessel;
            // P4 step 6: the capture helper after an arrival, with or without a destination (a trip clears it).
            capture = ManeuverHelpers.PlanCapture(v);
            if (Navigation.Destination == null)
            {
                check = null;
                departure = null;
            }
            else
            {
                try
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    check = Tx.Check(Navigation.Destination, Mode, Target);
                    lastCheckMs = sw.Elapsed.TotalMilliseconds;
                    if (lastCheckMs > maxCheckMs) maxCheckMs = lastCheckMs;
                }
                catch (Exception e)
                {
                    Log.Warn("Travel tab: the trip check failed: " + e.Message);
                    check = null;
                }
                departure = Mode == TravelMode.Cruise ? ManeuverHelpers.PlanDeparture(v, check?.Origin, Navigation.Destination) : null;
            }
            if (Shape() != builtShape) MarkDirty();
            else UpdateLive();
        }

        /// <summary>What decides the hierarchy: anything else is a number or a detail line set in place.</summary>
        private string Shape()
        {
            var sb = new StringBuilder();
            sb.Append(HighLogic.LoadedScene).Append('|').Append(Navigation.Destination).Append('|').Append(Mode).Append('|').Append(ArriveAt).Append('|');
            foreach (string planet in Planets()) sb.Append(planet).Append(',');
            sb.Append(check?.Plan?.Target != null).Append('|');
            if (HighLogic.LoadedSceneIsFlight) sb.Append(FlyShape()).Append('|');
            sb.Append(capture != null).Append('|').Append(HasNodeNear(capture)).Append('|');
            if (departure != null)
                sb.Append(departure.Problem).Append('|').Append(departure.Escaping).Append('|').Append(departure.Burn != null).Append('|')
                  .Append(HasNodeNear(departure.Burn)).Append('|');
            if (check == null) return sb.Append("no check").ToString();
            sb.Append(check.Pending).Append('|').Append(check.Route?.Kind).Append('|').Append(check.Plan != null).Append('|')
              .Append(check.Plan != null && check.Plan.Arrival != null).Append('|').Append(check.CanStart).Append('|');
            if (check.Gate != null)
            {
                sb.Append(check.Gate.Signature).Append('|');
                foreach (TravelCheck r in check.Gate.Checks) sb.Append(r.FixLabel).Append(',');
            }
            foreach (string s in OtherReasons()) sb.Append(s).Append(';');
            if (check.Plan != null) foreach (string w in check.Plan.Warnings) sb.Append(w).Append(';');
            return sb.ToString();
        }

        /// <summary>Reasons the trip cannot start that no gate row shows (the route, KSP-side problems, the plan's issues).</summary>
        private List<string> OtherReasons()
        {
            var list = new List<string>();
            if (check == null) return list;
            var rowDetail = new HashSet<string>();
            if (check.Gate != null) foreach (TravelCheck r in check.Gate.Checks) rowDetail.Add(r.Detail);
            foreach (string s in check.Reasons)
                if (!rowDetail.Contains(s) && s != "Choose a destination first.") list.Add(s);
            return list;
        }

        private void PollPicks(GalaxyContext ctx)
        {
            if (ctx == null) return;
            if (picksResult.TryTake(out TravelPicks next) && next != null)
            {
                picks = next;
                picksLoading = false;
                MarkDirty();
            }
            string err = Interlocked.Exchange(ref picksError, null);
            if (err != null)
            {
                picksLoading = false;
                Log.Warn("Travel tab: the nearby stars could not be listed: " + err);
                MarkDirty();
            }
            if (picksLoading || (picks != null && picksOrigin == ctx.OriginRevision && picksEdits == ctx.EditsRevision)) return;
            picksOrigin = ctx.OriginRevision;
            picksEdits = ctx.EditsRevision;
            picksLoading = true;
            long gen = picksResult.Request();
            var edits = ctx.Edits;
            var stars = ctx.Stars;
            var origin = ctx.Origin;
            var model = ctx.Model;
            double ut = GalaxyContext.Ut;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    if (gen != picksResult.Current) return;
                    picksResult.Offer(gen, TravelPicks.Build(edits, stars, ctx.Sector, origin, model, ut));
                }
                catch (Exception e)
                {
                    Interlocked.Exchange(ref picksError, e.Message);
                }
            });
        }

        // ------------------------------------------------------------------ build

        protected override void Rebuild()
        {
            rebuilds++;
            fields.Clear();
            rowDetails.Clear();
            review = null;
            var ctx = GalaxyContext.Get();
            builtOrigin = ctx != null ? ctx.OriginRevision : -1;
            builtShape = Shape();

            UIF.PanelHeader(Host, "Travel", null);
            if (ctx == null)
            {
                GalaxyContext.BuildNoGalaxy(Host);
                return;
            }
            UIF.ScrollView(Host, out El col, "travel").Flex(1f, 1f);

            Vbid dest = Navigation.Destination;
            if (HighLogic.LoadedSceneIsFlight)
            {
                BuildReanchor(col);
                BuildCapture(col);
            }
            if (dest == null)
            {
                if (HighLogic.LoadedSceneIsFlight)
                {
                    BuildFlyThere(col, null);
                    BuildDrive(col, null);
                }
                BuildPicks(col);
                return;
            }
            BuildDestination(col, ctx, dest);
            if (HighLogic.LoadedSceneIsFlight)
            {
                BuildFlyThere(col, dest);
                BuildDrive(col, dest);
            }
            BuildMode(col);
            if (HighLogic.LoadedSceneIsFlight) BuildArriveAt(col);
            if (HighLogic.LoadedSceneIsFlight)
            {
                if (Mode == TravelMode.Cruise) BuildDeparture(col);
                BuildFlightEstimate(col);
                BuildChecks(col);
                BuildReview(col);
            }
            else
                BuildDistanceEstimate(col, ctx, dest);
            DrawStatus(col);
        }

        private void BuildPicks(El col)
        {
            UIF.Notice(col, "No destination yet.",
                "Choose a star below, or pick one in the Galaxy tab, on the galaxy map or in the sky, then choose Set as travel destination.");
            if (picks == null)
            {
                UIF.Muted(col, picksLoading ? "Finding nearby stars..." : "Nearby stars could not be listed.").Body();
                return;
            }
            var host = UIF.Box(col, "Picks").Column(1).Pad(Theme.Space1).Bg(Theme.Alpha(Theme.Muted, 0.35f), Theme.RadiusSm, Theme.Border);
            if (picks.Favorites.Count > 0)
            {
                UIF.Muted(host, "FAVORITES").E.H(20);
                foreach (TravelPick p in picks.Favorites) PickRow(host, p);
            }
            UIF.Muted(host, "NEAREST STARS").E.H(20);
            if (picks.Nearest.Count == 0) UIF.Muted(host, "No stars nearby.");
            foreach (TravelPick p in picks.Nearest) PickRow(host, p);
        }

        private void PickRow(El host, TravelPick p)
        {
            Vbid id = p.Id;
            var row = UIF.ClickableRow(host, () => SetDestination(id), false, Theme.RadiusSm)
                         .Row(Theme.Space2).Pad(Theme.Space2, Theme.Space2, 0, 0).ChildAlign(TextAnchor.MiddleLeft).H(36);
            UIF.Node(row, "Pip").Dot(GalaxyPalette.Star(p.Class), 8).Raycast(false);
            var text = UIF.Box(row, "Text").Column(1).PrefW(0).Flex(1f);
            UIF.Label(text, p.Name, Theme.FontSm).Ellipsis();
            UIF.Muted(text, p.SubLine).Ellipsis();
        }

        private void SetDestination(Vbid id)
        {
            string why = Navigation.SetDestination(id);
            if (why != null) Owner?.Toast("Cannot travel there", why);
        }

        private void BuildDestination(El col, GalaxyContext ctx, Vbid dest)
        {
            // Generated stars and the galactic centre through the shared resolver (deep-sky plan DS9); home is Kerbol.
            bool known = Core.Systems.GalaxyObjects.TryStar(ctx.Stars, dest, out StarRecord star) && star != null;
            string name = known ? Core.Systems.GalaxyObjects.CatalogName(star, ctx.Regions) : HomeSystem.IsHome(dest) ? "Kerbol" : dest.ToString();
            string what = known ? Core.Systems.GalaxyObjects.KindText(star) : HomeSystem.IsHome(dest) ? "Home star" : "Star";
            UIF.Selection(col, "Destination", ctx.Edits.DisplayName(dest, name), Navigation.ClearDestination);
            var row = UIF.Box(col, "Where").Row(Theme.Space2).H(24);
            UIF.Muted(row, what + ", " + GalaxyMap.GalaxyMapHud.Fmt(DistanceLy(ctx, dest)) + " from where you are").Ellipsis().E.PrefW(0).Flex(1f);
            UIF.Button(row, "Show on map", () =>
            {
                string why = Navigation.ShowOnMap(dest);
                if (why != null) Owner?.Toast("Cannot open the map", why);
            }, BtnStyle.Ghost, 24).E.W(104);
        }

        private void BuildMode(El col)
        {
            UIF.Muted(col, "MODE");
            var row = UIF.Box(col, "Mode").Row(Theme.Space2);
            UIF.Choice(row, "Cruise", "Leave the star, then skip time", Mode == TravelMode.Cruise, () => SetMode(TravelMode.Cruise)).PrefW(0).Flex(1f);
            double jump = Settings.JumpDurationS;
            string sub = Math.Abs(jump - TravelSettings.KspDayS) < 1 ? "Arrive after about one day" : "Arrive after " + TravelFormat.Duration(jump);
            UIF.Choice(row, "Jump", sub, Mode == TravelMode.Jump, () => SetMode(TravelMode.Jump)).PrefW(0).Flex(1f);
        }

        /// <summary>The planets of the destination (orbiting its star), from the trip check's plan; empty before it exists.</summary>
        private List<string> Planets()
        {
            var list = new List<string>();
            if (check?.Plan?.Destination?.Bodies == null) return list;
            foreach (KeyValuePair<int, ArrivalBody> kv in ArrivalTargeting.Planets(check.Plan.Destination.Bodies)) list.Add(kv.Value.Name);
            return list;
        }

        /// <summary>"Arrive at": the star, or a planet the arrival is aimed at (P4 step 6), three choices to a row.</summary>
        private void BuildArriveAt(El col)
        {
            List<string> planets = Planets();
            if (planets.Count == 0) return;
            UIF.Muted(col, "ARRIVE AT");
            var options = new List<string> { null };
            options.AddRange(planets);
            El row = null;
            for (int i = 0; i < options.Count; i++)
            {
                if (i % 3 == 0) row = UIF.Box(col, "ArriveAt").Row(Theme.Space1).H(24);
                string planet = options[i];
                bool on = planet == ArriveAt;
                // UI-VERIFY: long planet names in a third of the narrow panel (the caption is cut to fit).
                var b = UIF.Button(row, planet ?? "The star", () => SetArriveAt(planet), on ? BtnStyle.Selected : BtnStyle.Ghost, 24, Theme.Space1);
                b.E.PrefW(0).Flex(1f);
                if (!on) b.Label.Color(Theme.MutedForeground);
            }
            for (int i = options.Count % 3; i != 0 && i < 3; i++) UIF.Box(row, "Empty").PrefW(0).Flex(1f);
            if (ArriveAt != null && check?.Plan != null && check.Plan.Target == null)
                UIF.Label(col, "This arrival cannot be aimed at " + ArriveAt + ": see below.", Theme.FontXs, Theme.Status("warning")).Body();
        }

        // ------------------------------------------------------------------ maneuver helpers (P4 step 6)

        /// <summary>
        /// The escape burn before a cruise: from a planet's orbit along its motion, or from the star's orbit (cheapest at
        /// periapsis; toward the destination from a near-circular orbit), leaving the star with
        /// <see cref="ManeuverHelpers.StarExcessMps"/> to spare.
        /// </summary>
        private void BuildDeparture(El col)
        {
            var card = UIF.Card(col, "Departure").Column(Theme.Space2).Pad(Theme.Space3);
            UIF.Label(card, "Departure", Theme.FontSm).Bold();
            if (departure == null)
            {
                UIF.Muted(card, "Working out the escape burn...").Body();
                return;
            }
            if (departure.Problem != null)
            {
                UIF.Muted(card, departure.Problem).Body();
                return;
            }
            string star = check?.Input?.CurrentStarName ?? "the star";
            if (departure.Escaping)
            {
                UIF.Muted(card, departure.FromPlanet
                    ? "On an escape orbit from " + departure.BodyName + ". Once the vessel orbits " + star + ", the check below shows the time to the exit radius."
                    : "On an escape orbit from " + star + ". No burn is needed.").Body();
                return;
            }
            Grid(card, ("Escape ΔV from here", "depDvHere"), ("Burn", "depBurnIn"));
            UIF.Muted(card, (departure.FromPlanet ? "Leaves " + departure.BodyName + " along its motion, then " + star : "Leaves " + star) +
                            " with " + TravelFormat.Speed(ManeuverHelpers.StarExcessMps) + " to spare. Fly the node, then delete it.").Body();
            bool planned = HasNodeNear(departure.Burn);
            UIF.Button(card, planned ? "Departure planned" : "Plan departure", PlanDepartureNode, BtnStyle.Secondary, 28).Interactable(!planned);
        }

        /// <summary>The capture burn after an arrival: retrograde at the closest point to the star, to a circular orbit there.</summary>
        private void BuildCapture(El col)
        {
            if (capture == null) return;
            var card = UIF.Card(col, "Capture").Column(Theme.Space2).Pad(Theme.Space3);
            UIF.Label(card, "Capture", Theme.FontSm).Bold();
            Grid(card, ("Capture ΔV at periapsis", "capDv"), ("Periapsis in", "capIn"));
            Vessel v = FlightGlobals.ActiveVessel;
            string star = v != null && v.mainBody != null ? TripCheck.Clean(v.mainBody.displayName) : "the star";
            UIF.Muted(card, "A burn against the direction of travel there leaves the vessel on a circular orbit around " + star + ".").Body();
            bool planned = HasNodeNear(capture);
            UIF.Button(card, planned ? "Capture planned" : "Plan capture", PlanCaptureNode, BtnStyle.Secondary, 28).Interactable(!planned);
        }

        /// <summary>True when the active vessel has a node within a minute of <paramref name="burn"/> (already planned).</summary>
        private static bool HasNodeNear(ManeuverBurn burn)
        {
            Vessel v = HighLogic.LoadedSceneIsFlight ? FlightGlobals.ActiveVessel : null;
            if (burn == null || v?.patchedConicSolver?.maneuverNodes == null) return false;
            foreach (ManeuverNode n in v.patchedConicSolver.maneuverNodes)
                if (Math.Abs(n.UT - burn.BurnUt) < 60) return true;
            return false;
        }

        private void PlanDepartureNode()
        {
            ManeuverBurn b = departure?.Burn;
            if (b == null) return;
            string why = ManeuverHelpers.AddNode(FlightGlobals.ActiveVessel, b.BurnUt, b.DeltaVMps);
            if (why != null) Owner?.Toast("No node", why);
            else Owner?.Toast("Departure planned", TravelFormat.DeltaV(b.DeltaVMps) + " prograde in " + TravelFormat.Duration(b.BurnUt - Planetarium.GetUniversalTime()) + ".");
            nextCheck = 0;
            MarkDirty();
        }

        private void PlanCaptureNode()
        {
            ManeuverBurn b = capture;
            if (b == null) return;
            string why = ManeuverHelpers.AddNode(FlightGlobals.ActiveVessel, b.BurnUt, -b.DeltaVMps);
            if (why != null) Owner?.Toast("No node", why);
            else Owner?.Toast("Capture planned", TravelFormat.DeltaV(b.DeltaVMps) + " retrograde in " + TravelFormat.Duration(b.BurnUt - Planetarium.GetUniversalTime()) + ".");
            nextCheck = 0;
            MarkDirty();
        }

        private void BuildFlightEstimate(El col)
        {
            var card = UIF.Card(col, "Estimate").Column(Theme.Space2).Pad(Theme.Space3);
            UIF.Label(card, "Estimate", Theme.FontSm).Bold();
            if (Tx == null)
            {
                UIF.Muted(card, "Travel is not available: the trip service did not start. See KSP.log.").Body();
                return;
            }
            if (check == null)
            {
                UIF.Muted(card, "Checking the trip...").Body();
                return;
            }
            if (check.Pending)
            {
                UIF.Muted(card, "Working out the arrival at " + (check.DestinationName ?? "the destination") + "...").Body();
                return;
            }
            TripPlan p = check.Plan;
            if (p == null)
            {
                UIF.Muted(card, OtherReasons().Count > 0 ? "No estimate: see below." : "No estimate yet.").Body();
                return;
            }
            Grid(card, ("Distance", "distance"), (Mode == TravelMode.Cruise ? "Cruise speed" : "Time skipped", "speed"));
            Grid(card, ("Travel time", "time"), ("Arrival", "arrival"));
            Grid(card, ("Departure ΔV", "depDv"), ("Arrival ΔV", "arrDv"));
            if (p.Arrival != null && p.Target != null)
            {
                UIF.Divider(card);
                UIF.Muted(card, "ARRIVAL AT " + p.Target.PlanetName.ToUpperInvariant());
                Grid(card, ("Wait for the planet", "delay"), ("Flyby altitude", "flyby"));
                Grid(card, ("Meets it in", "coast"), ("Capture ΔV there", "capture"));
            }
            else if (p.Arrival != null)
            {
                UIF.Divider(card);
                UIF.Muted(card, "ARRIVAL");
                Grid(card, ("Entry distance", "entry"), ("Periapsis", "periapsis"));
                Grid(card, ("Coast to periapsis", "coast"), ("Capture ΔV", "capture"));
            }
            foreach (string w in p.Warnings) UIF.Muted(card, w).Body();
            UpdateLive();
        }

        private void Grid(El card, (string label, string key) a, (string label, string key) b)
        {
            var row = UIF.Box(card, "Fields").Row(Theme.Space4).ChildAlign(TextAnchor.UpperLeft);
            Cell(row, a.label, a.key);
            Cell(row, b.label, b.key);
        }

        private void Cell(El row, string label, string key)
        {
            var cell = UIF.Box(row, "Field").Column(1).PrefW(0).Flex(1f);
            UIF.Muted(cell, label.ToUpperInvariant()).Ellipsis();
            fields[key] = UIF.Label(cell, "-", Theme.FontSm).Body();
        }

        private void BuildChecks(El col)
        {
            UIF.Muted(col, "BEFORE YOU GO");
            var card = UIF.Card(col, "Checks").Column(Theme.Space2).Pad(Theme.Space3);
            if (check == null || check.Gate == null)
            {
                UIF.Muted(card, check == null ? "Checking..." : "The checks could not run.").Body();
                foreach (string s in OtherReasons()) ReasonRow(card, s);
                return;
            }
            foreach (TravelCheck r in check.Gate.Checks)
            {
                var item = UIF.Box(card, "Check").Column(1);
                var head = UIF.Box(item, "Head").Row(Theme.Space2).ChildAlign(TextAnchor.MiddleLeft).MinH(24);
                UIF.Node(head, "Pip").Dot(Theme.Status(r.Passed ? "success" : "danger"), 8).Raycast(false);
                UIF.Label(head, r.Label, Theme.FontSm).Ellipsis().E.PrefW(0).Flex(1f);
                if (r.FixLabel != null)
                {
                    string label = r.FixLabel;
                    UIF.Button(head, label, () => Fix(label), BtnStyle.Ghost, 22, Theme.Space2).E.PrefW(label.Length * 7 + 20);
                }
                UIF.Badge(head, r.Passed ? "OK" : "Blocked", Theme.Status(r.Passed ? "success" : "danger"));
                rowDetails.Add(new KeyValuePair<TravelCheckId, Lbl>(r.Id, UIF.Muted(item, r.Detail).Body()));
            }
            foreach (string s in OtherReasons()) ReasonRow(card, s);
        }

        private static void ReasonRow(El card, string reason)
        {
            var head = UIF.Box(card, "Reason").Row(Theme.Space2).ChildAlign(TextAnchor.UpperLeft);
            UIF.Node(head, "Pip").Dot(Theme.Status("danger"), 8).Raycast(false);
            UIF.Label(head, reason, Theme.FontXs).Body().E.PrefW(0).Flex(1f);
        }

        private void BuildReview(El col)
        {
            string caption = ReviewCaption(out bool enabled);
            review = UIF.Button(col, caption, OpenConfirm, BtnStyle.Primary, 28).Interactable(enabled);
        }

        /// <summary>"Review trip", or why it is not offered (ui-design §11: a disabled button says why).</summary>
        internal string ReviewCaption(out bool enabled)
        {
            enabled = false;
            if (Navigation.Destination == null) return TravelGate.ChooseDestinationCaption;
            if (!HighLogic.LoadedSceneIsFlight) return "Trips start in flight";
            if (Tx == null) return "Travel is not available";
            if (Tx.Busy) return "A trip is in progress";
            if (check == null) return "Checking the trip";
            if (check.Pending) return "Preparing " + (check.DestinationName ?? "the destination");
            if (!check.CanStart) return TravelGate.ResolveChecksCaption;
            enabled = true;
            return TravelGate.ReviewCaption;
        }

        private void BuildDistanceEstimate(El col, GalaxyContext ctx, Vbid dest)
        {
            var card = UIF.Card(col, "Estimate").Column(Theme.Space2).Pad(Theme.Space3);
            UIF.Label(card, "Estimate", Theme.FontSm).Bold();
            double ly = DistanceLy(ctx, dest);
            TravelSettings s = Settings;
            var planner = new TripPlanner(s, ctx.Parameters);
            double skip = planner.DurationFor(Mode, ly);
            double now = GalaxyContext.Ut;
            Grid(card, ("Distance", "distance"), (Mode == TravelMode.Cruise ? "Cruise speed" : "Time skipped", "speed"));
            Grid(card, (Mode == TravelMode.Cruise ? "Between the stars" : "Travel time", "time"), ("Arrival", "arrival"));
            Set("distance", TravelFormat.LightYears(ly));
            Set("speed", Mode == TravelMode.Cruise ? TravelFormat.FractionOfC(s.CruiseSpeedFractionOfC) : TravelFormat.Duration(skip));
            Set("time", TravelFormat.Duration(skip));
            Set("arrival", (Mode == TravelMode.Cruise ? "after " : "") + TravelFormat.Date(now + skip));
            if (Mode == TravelMode.Cruise)
                UIF.Muted(card, "Plus the time to leave the star, which depends on the vessel's orbit.").Body();
            if (skip > s.MaxTripDurationS)
                UIF.Label(card, "Longer than the trip limit of " + TravelFormat.Duration(s.MaxTripDurationS) + ": this trip would be refused.",
                    Theme.FontXs, Theme.Status("warning")).Body();
            UIF.Muted(card, "Trips start in flight. Fly a vessel to see the checks and the exact arrival.").Body();
        }

        // ------------------------------------------------------------------ live values

        private void UpdateLive()
        {
            double now = HighLogic.LoadedSceneIsFlight ? Planetarium.GetUniversalTime() : 0;
            if (HighLogic.LoadedSceneIsFlight) UpdateFlyThere();
            if (capture != null)
            {
                Set("capDv", TravelFormat.DeltaV(capture.DeltaVMps));
                Set("capIn", TravelFormat.Duration(capture.BurnUt - now));
            }
            if (departure?.Burn != null)
            {
                Set("depDvHere", TravelFormat.DeltaV(departure.Burn.DeltaVMps));
                Set("depBurnIn", "prograde in " + TravelFormat.Duration(departure.Burn.BurnUt - now));
            }
            if (check == null) return;
            TripPlan p = check.Plan;
            if (p != null)
            {
                Set("distance", TravelFormat.LightYears(p.DistanceLy));
                Set("speed", Mode == TravelMode.Cruise ? TravelFormat.FractionOfC(p.CruiseSpeedMps / TravelSettings.SpeedOfLight) : TravelFormat.Duration(p.DurationS));
                Set("time", TravelFormat.Duration(p.DurationS));
                Set("arrival", TravelFormat.Date(p.ArrivalUt));
                Set("depDv", p.DepartureDeltaVMps > 0 ? TravelFormat.DeltaV(p.DepartureDeltaVMps) : "None");
                Set("arrDv", p.ArrivalDeltaVMps > 0 ? TravelFormat.DeltaV(p.ArrivalDeltaVMps) : "None");
                ArrivalPlan a = p.Arrival;
                if (a != null && p.Target != null)
                {
                    Set("delay", TravelFormat.Duration(p.Target.DelayS));
                    Set("flyby", TravelFormat.Distance(p.Target.AltitudeM));
                    Set("coast", TravelFormat.Duration(p.Target.MeetAfterEntryS));
                    int bi = Target != null ? Target.IndexIn(p.Destination.Bodies) : -1;
                    Set("capture", bi >= 0 ? TravelFormat.DeltaV(p.Target.CaptureDeltaVMps(p.Destination.Bodies[bi].GravParameter)) : "-");
                }
                else if (a != null)
                {
                    Set("entry", TravelFormat.Distance(a.EntryRadiusM));
                    Set("periapsis", TravelFormat.Distance(a.PeriapsisRadiusM));
                    Set("coast", TravelFormat.Duration(a.TimeToPeriapsisS));
                    Set("capture", TravelFormat.DeltaV(a.CaptureDeltaVMps));
                }
            }
            if (check.Gate != null)
                foreach (KeyValuePair<TravelCheckId, Lbl> kv in rowDetails)
                    foreach (TravelCheck r in check.Gate.Checks)
                        if (r.Id == kv.Key && kv.Value.Text != r.Detail) kv.Value.Set(r.Detail);
            if (review != null)
            {
                string caption = ReviewCaption(out bool enabled);
                if (review.Label.Text != caption) review.Label.Set(caption);
                review.Interactable(enabled);
            }
        }

        private void Set(string key, string text)
        {
            if (fields.TryGetValue(key, out Lbl l) && l.Text != text) l.Set(text);
        }

        // ------------------------------------------------------------------ fly there and deep space (flying plan step 4)

        /// <summary>What decides the Fly there and Deep space cards' hierarchy.</summary>
        private static string FlyShape()
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null) return "no vessel";
            FlightRecord r = FlightRecords.For(v);
            Vbid star = Navigation.Destination ?? r?.Star;
            var sb = new StringBuilder();
            sb.Append(r?.Star).Append(',').Append(r?.VesselName).Append(',').Append(Reanchor.Offered(v)).Append(',').Append(FlightReload.WhyNot(v)).Append(',');
            if (star != null)
                sb.Append(StarPlaces.InSystemOf(v, star)).Append(',').Append(StarPlaces.IsLoaded(star)).Append(',').Append(FlyThere.LoadLine(star)).Append(',')
                  .Append(SystemLoader.WhyNot(star) == null).Append(',').Append(FlyThere.Loading != null && FlyThere.Loading.Pending).Append(',')
                  .Append(StarPlaces.RootOn(star));
            WarpDriveState drive = WarpDrives.Describe(v);
            if (drive != null) sb.Append("|drive,").Append(drive.Name).Append(',').Append(drive.Engaged);
            return sb.ToString();
        }

        private void BuildFlyThere(El col, Vbid dest)
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null) return;
            FlightRecord r = FlightRecords.For(v);
            if (r == null && dest == null) return;
            Vbid star = dest ?? r.Star;
            string name = StarPlaces.NameOf(star);
            bool inSystem = StarPlaces.InSystemOf(v, star);
            if (r == null && inSystem) return;
            var card = UIF.Card(col, "FlyThere").Column(Theme.Space2).Pad(Theme.Space3);
            UIF.Label(card, "Fly there", Theme.FontSm).Bold();
            if (r != null)
            {
                UIF.Label(card, FlightText.Flying(r.VesselName, StarPlaces.NameOf(r.Star)), Theme.FontXs).Body();
                Grid(card, ("Distance", "flyDistance"), ("Speed", "flySpeed"));
            }
            if (r == null || !r.Star.Equals(star))
                UIF.Muted(card, "Point at target aims the vessel at " + name + " and records this flight: " + name +
                                " stays in KSP for it, or loads again when the vessel gets near.").Body();
            // With a warp drive fitted the drive card carries the button.
            if (!inSystem && WarpDrives.Describe(v) == null)
                UIF.Button(card, "Point at target", () => PointAtTarget(), BtnStyle.Secondary, 28);
            if (!inSystem && !StarPlaces.IsLoaded(star))
            {
                UIF.Muted(card, FlyThere.LoadLine(star)).Body();
                bool can = SystemLoader.WhyNot(star) == null && !(FlyThere.Loading != null && FlyThere.Loading.Pending);
                UIF.Button(card, "Load now", LoadNowClicked, BtnStyle.Ghost, 28).Interactable(can);
            }
            else if (!inSystem)
                UIF.Muted(card, name + " is loaded in KSP.").Body();
        }

        private void UpdateFlyThere()
        {
            Vessel v = FlightGlobals.ActiveVessel;
            UpdateDrive(v);
            FlightRecord r = FlightRecords.For(v);
            if (r == null) return;
            if (StarPlaces.WorldPosition(r.Star, out Vector3d at)) Set("flyDistance", FlightText.Distance((at - v.GetWorldPos3D()).magnitude));
            double speed = v.obt_speed + WarpDrives.TranslationSpeedMps(v);
            Set("flySpeed", speed >= 0.01 * TravelSettings.SpeedOfLight ? TravelFormat.FractionOfC(speed / TravelSettings.SpeedOfLight) : TravelFormat.Speed(speed));
        }

        // ------------------------------------------------------------------ the warp drive card (flying plan step 5)

        /// <summary>
        /// The drive card, when the vessel carries a warp drive the mod reads (Blueshift): its state, and for the destination
        /// (or the recorded star) the distance, where the drive drops out (FD7, FD12), and the arrival there at the drive's
        /// current and top speed, in game time and in real time at the current warp rate with the guard's slow-down near the
        /// star (R41); "Point at target" and "Disengage".
        /// </summary>
        private void BuildDrive(El col, Vbid dest)
        {
            Vessel v = FlightGlobals.ActiveVessel;
            WarpDriveState drive = WarpDrives.Describe(v);
            if (drive == null) return;
            Vbid star = dest ?? FlightRecords.For(v)?.Star;
            var card = UIF.Card(col, "WarpDrive").Column(Theme.Space2).Pad(Theme.Space3);
            UIF.Label(card, "Warp drive", Theme.FontSm).Bold();
            fields["driveState"] = UIF.Label(card, "-", Theme.FontXs).Body();
            if (star != null && !StarPlaces.InSystemOf(v, star))
            {
                string name = StarPlaces.NameOf(star);
                Grid(card, ("Distance", "driveDistance"), ("Drops out", "driveDropOut"));
                Grid(card, ("Arrival at this speed", "driveNow"), ("At top speed", "driveTop"));
                DriveCard c = DriveCardFor(v, star, drive);
                string stop = DriveText.StopLine(c, name);
                if (stop != null) UIF.Muted(card, stop).Body();
                UIF.Muted(card, "Arrival is at the drop-out point. Real times are at the current time warp and count the slow-down near the star.").Body();
                UIF.Button(card, "Point at target", () => PointAtTarget(), BtnStyle.Secondary, 28);
            }
            if (drive.Engaged) UIF.Button(card, TravelGate.DisengageLabel, () => Fix(TravelGate.DisengageLabel), BtnStyle.Ghost, 28);
        }

        private static DriveCard DriveCardFor(Vessel v, Vbid star, WarpDriveState drive)
        {
            double d = StarPlaces.WorldPosition(star, out Vector3d at) ? (at - v.GetWorldPos3D()).magnitude : double.NaN;
            CelestialBody b = StarPlaces.BodyOf(star);
            double soi = b != null && b.sphereOfInfluence > 0 && !double.IsInfinity(b.sphereOfInfluence) ? b.sphereOfInfluence
                : Core.Systems.GalaxyObjects.SphereOfInfluenceM(star);
            bool ready = b != null && StarPlaces.RootOn(star);
            double rate = TimeWarp.fetch != null ? TimeWarp.CurrentRate : 1;
            return DriveCard.For(d, soi, ready, StarPlaces.InSystemOf(v, star), drive.Engaged ? drive.SpeedC : 0, drive.TopSpeedC, rate, RatesInUse());
        }

        /// <summary>The warp rates the guard slows down through now (the physics list in physics warp; BetterTimeWarp's set when it has one).</summary>
        private static List<double> RatesInUse()
        {
            if (TimeWarp.fetch == null) return null;
            float[] list = TimeWarp.WarpMode == TimeWarp.Modes.LOW ? TimeWarp.fetch.physicsWarpRates : TimeWarp.fetch.warpRates;
            if (list == null || list.Length == 0) return null;
            var rates = new List<double>(list.Length);
            foreach (float f in list) rates.Add(f);
            return rates;
        }

        private void UpdateDrive(Vessel v)
        {
            if (!fields.ContainsKey("driveState")) return;
            WarpDriveState drive = WarpDrives.Describe(v);
            if (drive == null) return;
            string state = DriveText.State(drive.Name, drive.Engaged, drive.CourseLocked, drive.SpeedC, drive.TopSpeedC);
            Set("driveState", drive.Problem != null && drive.Engaged ? state + " " + drive.Problem : state);
            Vbid star = Navigation.Destination ?? FlightRecords.For(v)?.Star;
            if (star == null || !fields.ContainsKey("driveNow")) return;
            DriveCard c = DriveCardFor(v, star, drive);
            Set("driveDistance", FlightText.Distance(c.DistanceM));
            Set("driveDropOut", DriveText.DropOut(c, StarPlaces.NameOf(star)));
            Set("driveNow", DriveText.Arrival(c.GameSecondsNow, c.RealSecondsNow, c.WarpRate, c.SlowDownSecondsNow));
            Set("driveTop", DriveText.Arrival(c.GameSecondsTop, c.RealSecondsTop, c.WarpRate, c.SlowDownSecondsTop));
        }

        private void BuildReanchor(El col)
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (!Reanchor.Offered(v)) return;
            double from = Reanchor.FromRootM(v);
            var card = UIF.Card(col, "DeepSpace").Column(Theme.Space2).Pad(Theme.Space3);
            UIF.Label(card, "Deep space", Theme.FontSm).Bold();
            UIF.Muted(card, "This far out, KSP places vessels only to within " + TravelFormat.Distance(ReanchorRules.StepAtM(from)) +
                            ". Re-anchor here reloads the flight (a few seconds) so places near this vessel are exact again. " +
                            "It happens on its own before you undock, or when another vessel comes near.").Body();
            string why = FlightReload.WhyNot(v);
            UIF.Button(card, why == null ? "Re-anchor here" : why, ReanchorClicked, BtnStyle.Secondary, 28).Interactable(why == null);
        }

        /// <summary>"Point at target": null when done, else why not.</summary>
        internal string PointAtTarget()
        {
            Vessel v = FlightGlobals.ActiveVessel;
            string why = FlyThere.PointAtTarget(v, Navigation.Destination ?? FlightRecords.For(v)?.Star, out string done);
            if (why != null) Owner?.Toast("Cannot point at the target", why);
            else Owner?.Toast("Pointing at the target", done);
            MarkDirty();
            return why;
        }

        private void LoadNowClicked()
        {
            Vessel v = FlightGlobals.ActiveVessel;
            Vbid star = Navigation.Destination ?? FlightRecords.For(v)?.Star;
            string why = FlyThere.LoadNow(star);
            if (why != null) Owner?.Toast("Cannot load", why);
            else Owner?.Toast("Loading", "Loading " + StarPlaces.NameOf(star) + " into KSP.");
            MarkDirty();
        }

        private void ReanchorClicked()
        {
            string why = Reanchor.Now(FlightGlobals.ActiveVessel, "Re-anchor here");
            if (why != null) Owner?.Toast("Cannot re-anchor", why);
            MarkDirty();
        }

        /// <summary>What the Fly there and Deep space cards show, for the dev routes.</summary>
        private static Dictionary<string, object> DescribeFly()
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null) return null;
            FlightRecord r = FlightRecords.For(v);
            Vbid star = Navigation.Destination ?? r?.Star;
            return new Dictionary<string, object>
            {
                { "record", r?.Star?.ToString() }, { "recordShip", r?.VesselName }, { "star", star?.ToString() },
                { "loadLine", star != null ? FlyThere.LoadLine(star) : null }, { "free", star != null && FlyThere.GroupFree(star, v.id) },
                { "reanchorOffered", Reanchor.Offered(v) }, { "fromRootM", Reanchor.FromRootM(v) },
                { "drive", DescribeDrive(v, star) },
            };
        }

        private static Dictionary<string, object> DescribeDrive(Vessel v, Vbid star)
        {
            WarpDriveState drive = WarpDrives.Describe(v);
            if (drive == null) return null;
            var d = new Dictionary<string, object>
            {
                { "name", drive.Name }, { "engaged", drive.Engaged }, { "locked", drive.CourseLocked }, { "speedC", drive.SpeedC },
                { "topSpeedC", drive.TopSpeedC }, { "problem", drive.Problem },
            };
            if (star == null) return d;
            DriveCard c = DriveCardFor(v, star, drive);
            d["kind"] = c.Kind.ToString();
            d["distanceM"] = c.DistanceM;
            d["stopRadiusM"] = c.StopRadiusM;
            d["toDropOutM"] = c.ToDropOutM;
            d["gameSecondsNow"] = c.GameSecondsNow;
            d["gameSecondsTop"] = c.GameSecondsTop;
            d["realSecondsNow"] = c.RealSecondsNow;
            d["realSecondsTop"] = c.RealSecondsTop;
            d["slowDownSecondsNow"] = c.SlowDownSecondsNow;
            d["slowDownSecondsTop"] = c.SlowDownSecondsTop;
            d["warpRate"] = c.WarpRate;
            d["stopLine"] = DriveText.StopLine(c, StarPlaces.NameOf(star));
            return d;
        }

        // ------------------------------------------------------------------ actions

        /// <summary>A row's fix button: "Set 1×", "Delete nodes", "Warp to the exit radius", "Disengage".</summary>
        internal string Fix(string label)
        {
            string done;
            Vessel v = FlightGlobals.ActiveVessel;
            if (label == "Set 1×")
            {
                TimeWarp.SetRate(0, true);
                done = "Time warp set to 1×.";
            }
            else if (label == "Delete nodes")
            {
                int n = 0;
                if (v != null && v.patchedConicSolver != null && v.patchedConicSolver.maneuverNodes != null)
                    foreach (ManeuverNode node in v.patchedConicSolver.maneuverNodes.ToArray())
                    {
                        v.patchedConicSolver.RemoveManeuverNode(node);
                        n++;
                    }
                done = n == 1 ? "Deleted 1 maneuver node." : "Deleted " + n + " maneuver nodes.";
            }
            else if (label == TravelGate.DisengageLabel)
            {
                List<string> stopped = WarpDrives.DisengageAll(v, "Disengage (Travel tab)");
                done = stopped.Count > 0 ? string.Join(", ", stopped.ToArray()) + " disengaged." : "No warp drive was engaged.";
            }
            else if (label == TravelGate.WarpToExitLabel)
            {
                string why = Tx != null ? Tx.WarpToExit() : "Travel is not available.";
                done = why == null ? "Warping to the exit radius." : null;
                if (why != null)
                {
                    Owner?.Toast("Cannot warp", why);
                    return why;
                }
            }
            else
                return "No such fix: " + label;
            Owner?.Toast(label == "Delete nodes" ? "Nodes deleted" : label == "Set 1×" ? "Time warp 1×" : label == TravelGate.DisengageLabel ? "Warp drive off" : "Warping", done);
            check = null;
            nextCheck = 0;
            MarkDirty();
            return null;
        }

        private void OpenConfirm()
        {
            if (Navigation.Destination == null) return;
            TravelConfirmPanel.Current?.Open(Navigation.Destination, Mode, Target);
        }

        // ------------------------------------------------------------------ helpers

        private static double DistanceLy(GalaxyContext ctx, Vbid dest)
        {
            // Home, the galactic centre and generated stars through the shared resolver (deep-sky plan DS9).
            GalaxyPosition here = ctx.CurrentSystem != null ? Core.Systems.GalaxyObjects.PositionOf(ctx.Stars, ctx.CurrentSystem) : HomeSystem.Position(ctx.Parameters);
            return here.DistanceLy(Core.Systems.GalaxyObjects.PositionOf(ctx.Stars, dest), ctx.Parameters);
        }

        /// <summary>For the dev routes (P4 step 8): starts the per-frame cost counters again.</summary>
        internal void ResetStats()
        {
            rebuilds = polls = pollTicks = maxPollTicks = 0;
            maxCheckMs = 0;
        }

        /// <summary>What the tab shows now, for the dev routes (P4 step 5's in-game test).</summary>
        internal Dictionary<string, object> Describe()
        {
            var d = new Dictionary<string, object>
            {
                { "mode", Mode.ToString() }, { "destination", Navigation.Destination?.ToString() }, { "arriveAt", ArriveAt },
                { "planets", Planets() }, { "target", check?.Plan?.Target != null ? check.Plan.Target.PlanetName : null },
                { "review", ReviewCaption(out bool enabled) }, { "reviewEnabled", enabled },
                { "picksFavorites", picks?.Favorites.Count }, { "picksNearest", picks?.Nearest.Count },
            };
            var rows = new List<object>();
            if (check?.Gate != null)
                foreach (TravelCheck r in check.Gate.Checks)
                    rows.Add(new Dictionary<string, object> { { "id", r.Id.ToString() }, { "label", r.Label }, { "passed", r.Passed }, { "detail", r.Detail }, { "fix", r.FixLabel } });
            d["rows"] = rows;
            d["reasons"] = OtherReasons();
            if (HighLogic.LoadedSceneIsFlight) d["fly"] = DescribeFly();
            var shown = new Dictionary<string, object>();
            foreach (var kv in fields) shown[kv.Key] = kv.Value.Text;
            d["fields"] = shown;
            if (picks != null)
            {
                var names = new List<object>();
                foreach (TravelPick p in picks.Favorites) names.Add(new Dictionary<string, object> { { "id", p.Id.ToString() }, { "name", p.Name }, { "favorite", true }, { "ly", p.DistanceLy } });
                foreach (TravelPick p in picks.Nearest) names.Add(new Dictionary<string, object> { { "id", p.Id.ToString() }, { "name", p.Name }, { "favorite", false }, { "ly", p.DistanceLy } });
                d["picks"] = names;
            }
            if (departure != null)
                d["departure"] = new Dictionary<string, object>
                {
                    { "problem", departure.Problem }, { "escaping", departure.Escaping }, { "fromPlanet", departure.FromPlanet }, { "body", departure.BodyName },
                    { "burnUt", departure.Burn?.BurnUt }, { "dvMps", departure.Burn?.DeltaVMps }, { "aimErrorDeg", departure.Burn?.AimErrorDeg },
                    { "excessMps", departure.Burn?.ExcessSpeedMps },
                };
            if (capture != null)
                d["capture"] = new Dictionary<string, object> { { "burnUt", capture.BurnUt }, { "dvMps", capture.DeltaVMps } };
            d["checkMs"] = lastCheckMs;
            d["checkMsMax"] = maxCheckMs;
            double msPerTick = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            d["rebuilds"] = rebuilds;
            d["polls"] = polls;
            d["pollMsTotal"] = pollTicks * msPerTick;
            d["pollMsMax"] = maxPollTicks * msPerTick;
            return d;
        }
    }
}
