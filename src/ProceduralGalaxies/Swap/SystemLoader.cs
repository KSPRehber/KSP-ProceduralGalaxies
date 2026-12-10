using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Sky;
using ProceduralGalaxies.Persistence;
using ProceduralGalaxies.Pool;
using UnityEngine;

namespace ProceduralGalaxies.Swap
{
    /// <summary>
    /// Loads a generated system into KSP without a vessel travelling there (docs/p5-plan.md step 7c; double pool step 4,
    /// docs/double-pool-plan.md §1, §5 "Preloading"). KSP holds Kerbol's system and up to two generated systems, one per slot
    /// group; a load re-skins one group, so the vessels in the system that group showed are parked (kept in the save) until
    /// that system is loaded again, as travel does (P4).
    /// <list type="bullet">
    /// <item>Which group (<see cref="GroupFor"/>, Q3 and Q7): the group already showing the system (nothing to do); never the
    /// here group (in flight the active vessel's, in the Tracking Station the map target's); the group the system last used
    /// when it is empty; else an empty group, else one holding no vessels, else the one loaded longer ago.</item>
    /// <item><see cref="Prepare"/> generates and maps the system on a worker (pure Core); <see cref="Load(MaterializeSpec)"/>
    /// applies it on the main thread. Since double pool step 7 that is a split load (<see cref="SplitLoad"/>): a little each
    /// frame, nothing packed, saving and scene changes locked until it ends; the outcome comes back
    /// <see cref="LoadOutcome.Pending"/>. The one-frame path below (about 300 ms in one frame for a full system) stays for the
    /// dev switch and when the split load refuses. In the Tracking Station every vessel is a ProtoVessel, which is what parking
    /// works on. In flight it is the in-flight re-skin of P4 step 2 (<see cref="InFlightReskin"/>) on the there group, allowed
    /// wherever the vessel is (in a generated system too, since step 4); the one-frame path also needs the preload gate
    /// (<see cref="InFlightReskin.WhyNotNow"/>).</item>
    /// <item>Nothing is asked first (owner, 2026-12-06): when the load parked vessels, a notice that blocks nothing says what
    /// left KSP (<see cref="PoolGroups.LeftKspNotice"/>).</item>
    /// <item><see cref="LoadInTrackingStation"/> is the one-call entry for the Tracking Station's vessel list (step 4b).</item>
    /// </list>
    /// </summary>
    internal static class SystemLoader
    {
        /// <summary>
        /// Dev (POST /gmap/load-group): the group every load goes into instead of the rule's choice, or -1 for the rule. The
        /// other rules still hold (in flight the vessel's own group is refused).
        /// </summary>
        internal static int GroupOverride = -1;

        /// <summary>The last notice shown after a load (dev readout), and when (<c>Time.unscaledTime</c>).</summary>
        internal static string LastNotice { get; private set; }
        internal static float LastNoticeAt { get; private set; }

        /// <summary>What a load did, or why it did not (<see cref="Error"/>).</summary>
        internal sealed class LoadOutcome
        {
            /// <summary>The system asked for, and its name.</summary>
            public Vbid Star;
            public string Name;
            /// <summary>Why the load was refused or failed, as a sentence for the player; null when it worked.</summary>
            public string Error;
            public bool Ok => Error == null;
            /// <summary>True when the system was already loaded: nothing was done.</summary>
            public bool AlreadyLoaded;
            /// <summary>The slot group it went into (or already was in); -1 when refused before one was chosen.</summary>
            public int Group = -1;
            /// <summary>The system that left KSP (the group's previous one), or null when the group was empty.</summary>
            public Vbid Replaced;
            public string ReplacedName;
            /// <summary>Vessels of <see cref="Replaced"/> parked, of how many found.</summary>
            public int Parked, ExpectedToPark;
            /// <summary>Vessels of <see cref="Star"/> restored from the save, of how many were parked there.</summary>
            public int Restored, ExpectedToRestore;
            /// <summary>Flight only: vessels put on rails for the apply, PQS spheres reset, targets cleared (or null).</summary>
            public int Packed, SpheresReset;
            public string TargetsCleared;
            /// <summary>The notice shown (vessels were parked), or null.</summary>
            public string Notice;
            /// <summary>Main-thread time of the load, in milliseconds.</summary>
            public double Ms;
            /// <summary>Flight only: the time warp rate when the load started, and whether physics warp was stopped for it.</summary>
            public float WarpRate = 1f;
            public bool WarpStopped;
            /// <summary>
            /// True while a split load (double pool step 7, <see cref="SplitLoad"/>) still runs: the other fields fill in as it
            /// goes, and <see cref="Error"/> is final only once this is false. Callers poll it once a frame.
            /// </summary>
            public bool Pending;
            /// <summary>True when the load ran as a split load, false for the one-frame path.</summary>
            public bool Split;
            /// <summary>Split loads: frames with work, the longest frame of work and the wall time from start to end (ms).</summary>
            public int Frames;
            public double LongestWorkMs, WallMs;

            internal static LoadOutcome Refused(Vbid star, string why) => new LoadOutcome { Star = star, Name = NameOf(star), Error = why };
        }

        private static int whyFrame = -1;
        private static Vbid whyStar;
        private static string whyCached;

        /// <summary>
        /// Why <paramref name="star"/>'s system cannot be loaded now, or null when it can (or is loaded already: nothing to do).
        /// The galaxy map asks every frame; the answer is kept for the frame.
        /// </summary>
        internal static string WhyNot(Vbid star)
        {
            if (whyFrame == Time.frameCount && Equals(star, whyStar)) return whyCached;
            whyCached = WhyNotNow(star);
            whyStar = star;
            whyFrame = Time.frameCount;
            return whyCached;
        }

        private static string WhyNotNow(Vbid star) => WhyNotNow(star, UsesSplit());

        /// <summary>True when a load now would run as a split load (double pool step 7), false for the one-frame path.</summary>
        private static bool UsesSplit() => SplitLoad.WhyNot() == null;

        /// <summary>
        /// As <see cref="WhyNot"/> for the path a load would take. The preload gate (<see cref="InFlightReskin.WhyNotNow"/>:
        /// not flying in an atmosphere, stock's clear-to-save) belongs to the one-frame path only: its rows guard the pack and
        /// unpack hold that path puts every loaded vessel through. A split load packs nothing and never touches the vessel's own
        /// group, so it needs only <see cref="InFlightReskin.WhyNot"/> (the target group holds no loaded vessel).
        /// </summary>
        private static string WhyNotNow(Vbid star, bool split)
        {
            GalaxyScenario sc = GalaxyScenario.Instance;
            if (star == null || sc == null || !sc.IsInitialized) return "No galaxy in this save.";
            if (HomeSystem.IsHome(star)) return "Kerbol is always loaded.";
            if (star.Depth != 0) return "Only a star's system can be loaded.";
            if (sc.IsLoaded(star)) return null; // already loaded: nothing to do
            if (SplitLoad.Busy) return SplitLoad.BusyMessage;
            if (SwapTransaction.Instance != null && SwapTransaction.Instance.Busy) return "A swap is running.";
            if (TravelTransaction.Instance != null && TravelTransaction.Instance.Busy) return "A trip is in progress.";
            bool flight = HighLogic.LoadedSceneIsFlight;
            if (!flight && HighLogic.LoadedScene != GameScenes.TRACKSTATION) return "Load it from the Tracking Station or from flight.";
            if (!PoolRegistry.IsReady) return "The body pool is not ready.";
            int group = GroupFor(star, out string why);
            if (group < 0) return why;
            if ((why = SoiGate.WhyNot(sc, star, group)) != null) return why; // FD20: no two shown SOIs meet (the centre's 5e13 m)
            if (flight)
            {
                Vessel active = FlightGlobals.ActiveVessel;
                why = InFlightReskin.WhyNot(active, group) ?? (split ? null : InFlightReskin.WhyNotNow(active));
                if (why != null) return why;
            }
            // DP4, asked before anything is parked: a refused apply changes nothing. The rule never picks a group that would
            // break it, so this only fires when the live slots and the save disagree (see the log).
            if (SkinApplier.WhyNotLoad(sc, group, star) != null) return "KSP's slots do not match this save; see the log.";
            return null;
        }

        /// <summary>
        /// The group a load of <paramref name="star"/> goes into now (<see cref="PoolGroups.LoadGroupFor"/>), or -1 with
        /// <paramref name="why"/>. Only groups this build injected count.
        /// </summary>
        internal static int GroupFor(Vbid star, out string why) => GroupFor(star, false, out why);

        /// <summary>
        /// The group a trip's re-skin of <paramref name="star"/> goes into (double pool step 5): <see cref="GroupFor"/>'s choice
        /// (never the traveller's group; Q7's sticky group; the dev override), else, when only the traveller's own group could
        /// take it (a single slot group: <c>PG_POOL_GROUPS=1</c>), that group. A trip that re-skins its own group hops out of
        /// it first and reloads flight, as trips did before the double pool. -1 with <paramref name="why"/> otherwise.
        /// </summary>
        internal static int GroupForTrip(Vbid star, out string why) => GroupFor(star, true, out why);

        private static int GroupFor(Vbid star, bool trip, out string why)
        {
            why = null;
            GalaxyScenario sc = GalaxyScenario.Instance;
            if (sc == null) { why = "No galaxy in this save."; return -1; }
            int n = Math.Min(sc.GroupCount, PoolRegistry.GroupCount);
            int showing = sc.GroupShowing(star);
            if (showing >= 0) return showing;
            int here = HereGroupForLoad();
            if (GroupOverride >= 0)
            {
                if (GroupOverride < n) return GroupOverride;
                why = "There is no slot group " + GroupOverride + ".";
                return -1;
            }
            var systems = new Vbid[n];
            var orders = new long[n];
            var holds = new bool[n];
            for (int g = 0; g < n; g++)
            {
                systems[g] = sc.SystemIn(g);
                orders[g] = sc.LoadOrderOf(g);
                holds[g] = systems[g] != null && GroupHoldsVessels(g);
            }
            int preferred = sc.LastGroupOf(star);
            int group = PoolGroups.LoadGroupFor(star, systems, orders, holds, here, preferred);
            // In the Tracking Station "here" is only what the map looks at: with a single group (PG_POOL_GROUPS=1) it may go. A
            // trip may re-skin the traveller's own group too, after its hop out of it.
            if (group < 0 && (trip || !HighLogic.LoadedSceneIsFlight)) group = PoolGroups.LoadGroupFor(star, systems, orders, holds, -1, preferred);
            if (group < 0)
                why = "Your vessel is in " + NameOf(sc.SystemIn(here)) + ", and KSP has no other slot group to load a system into.";
            return group;
        }

        /// <summary>
        /// The group a load must not replace: in flight the active vessel's (whatever map view looks at; its system cannot be
        /// re-skinned under it); in the Tracking Station the group of the map's target (<see cref="WhereYouAre"/>); -1 elsewhere.
        /// </summary>
        internal static int HereGroupForLoad()
        {
            if (HighLogic.LoadedSceneIsFlight)
            {
                Vessel v = FlightGlobals.ActiveVessel;
                return v != null ? PoolRegistry.GroupOf(Stars.ActiveStar.ForVessel(v)) : -1;
            }
            return HighLogic.LoadedScene == GameScenes.TRACKSTATION ? WhereYouAre.Group() : -1;
        }

        /// <summary>True when vessels are in the system <paramref name="group"/> shows (<see cref="VesselsIn"/>).</summary>
        internal static bool GroupHoldsVessels(int group) => VesselsIn(group, null);

        /// <summary>
        /// The vessels a load into <paramref name="group"/> would park: every vessel in the system it shows (in flight the live
        /// ones by main body, since protos go stale, research 25 §1.3; elsewhere the protos by REF). Shown names.
        /// </summary>
        internal static List<string> VesselsToPark(int group)
        {
            var names = new List<string>();
            VesselsIn(group, names);
            return names;
        }

        /// <summary>
        /// True when the system <paramref name="group"/> shows holds vessels; with <paramref name="names"/>, every one's shown name
        /// is added (stock craft names are #autoLOC tags). Without it, stops at the first.
        /// </summary>
        private static bool VesselsIn(int group, List<string> names)
        {
            bool any = false;
            if (HighLogic.LoadedSceneIsFlight)
            {
                if (FlightGlobals.Vessels == null) return false;
                foreach (Vessel v in FlightGlobals.Vessels)
                {
                    if (!VesselParking.InGroup(v, group)) continue;
                    any = true;
                    if (names == null) return true;
                    names.Add(KSP.Localization.Localizer.Format(v.vesselName));
                }
                return any;
            }
            FlightState state = HighLogic.CurrentGame?.flightState;
            if (state?.protoVessels == null) return false;
            var pool = new HashSet<int>();
            foreach (PoolSlot s in PoolRegistry.SlotsOf(group)) if (s.Body != null) pool.Add(s.Body.flightGlobalsIndex);
            foreach (ProtoVessel pv in state.protoVessels)
            {
                if (pv?.orbitSnapShot == null || !pool.Contains(pv.orbitSnapShot.ReferenceBodyIndex)) continue;
                any = true;
                if (names == null) return true;
                names.Add(KSP.Localization.Localizer.Format(pv.vesselName));
            }
            return any;
        }

        /// <summary>
        /// What loading <paramref name="star"/> now would take the place of ("Loading it replaces X; its N vessels will be
        /// parked."), or null when it replaces nothing or cannot be loaded. Said before a load, never asked (owner, 2026-12-06).
        /// </summary>
        internal static string ReplacesText(Vbid star)
        {
            if (replacesFrame == Time.frameCount && Equals(star, replacesStar)) return replacesCached;
            replacesFrame = Time.frameCount;
            replacesStar = star;
            replacesCached = null;
            GalaxyScenario sc = GalaxyScenario.Instance;
            if (sc == null || star == null || sc.IsLoaded(star)) return null;
            int group = GroupFor(star, out _);
            Vbid replaced = group >= 0 ? sc.SystemIn(group) : null;
            if (replaced == null) return null;
            int n = VesselsToPark(group).Count;
            replacesCached = "Loading it replaces " + NameOf(replaced) +
                             (n == 0 ? "." : n == 1 ? "; its vessel will be parked." : "; its " + n + " vessels will be parked.");
            // Flying plan FD8: a warning, never a refusal, when ships fly to the system that would leave.
            string kept = Flight.FlightRecords.KeptWarning(replaced);
            if (kept != null) replacesCached += " " + kept;
            return replacesCached;
        }

        private static int replacesFrame = -1;
        private static Vbid replacesStar;
        private static string replacesCached;

        /// <summary>Generates and maps <paramref name="star"/>'s system on a worker.</summary>
        internal static Task<MaterializeSpec> Prepare(Vbid star)
        {
            int density = GalaxyScenario.Instance != null ? GalaxyScenario.Instance.DensityPerMille : 1000;
            int surfaceVersion = SurfacePins.For(GalaxyScenario.Instance, star); // vessels parked there keep their ground
            return Task.Run(() => TestSystems.Regenerate(star, density, surfaceVersion));
        }

        /// <summary>
        /// The Tracking Station's one-call entry (double pool step 4b): loads <paramref name="star"/>'s system now, by the group
        /// rule, without asking, in one frame (<see cref="LoadNow"/>), generated on the calling (main) thread. The Tracking
        /// Station list itself generates on a worker and loads through <see cref="Load"/> (a split load since step 7).
        /// </summary>
        internal static LoadOutcome LoadInTrackingStation(Vbid star)
        {
            if (HighLogic.LoadedScene != GameScenes.TRACKSTATION) return LoadOutcome.Refused(star, "Only in the Tracking Station.");
            return LoadNow(star);
        }

        /// <summary>
        /// Loads <paramref name="star"/>'s system now in the Tracking Station or in flight. The dev route POST /gmap/load uses
        /// it. Without <paramref name="split"/>: the one-frame path (<see cref="Load(MaterializeSpec, bool)"/>), the system
        /// generated on the calling (main) thread, the outcome final on return (the step 4-6 scripts read it from the route's
        /// reply). With it: a split load (double pool step 7) that generates the system on a worker; the outcome is
        /// <see cref="LoadOutcome.Pending"/> until the job ends (GET /split-load).
        /// </summary>
        internal static LoadOutcome LoadNow(Vbid star, bool split = false)
        {
            GalaxyScenario sc = GalaxyScenario.Instance;
            if (split)
            {
                string refused = SplitLoad.WhyNot();
                if (refused != null) return LoadOutcome.Refused(star, "The split load cannot run: " + refused + ".");
            }
            string why = WhyNotNow(star, split);
            if (why != null) return LoadOutcome.Refused(star, why);
            if (sc.IsLoaded(star)) return new LoadOutcome { Star = star, Name = NameOf(star), AlreadyLoaded = true, Group = sc.GroupShowing(star) };
            DrivesOff(star);
            if (split)
            {
                int group = GroupFor(star, out why);
                if (group < 0) return LoadOutcome.Refused(star, why);
                return SplitLoad.StartGenerating(Prepare(star), NewOutcome(sc, star, NameOf(star), group));
            }
            MaterializeSpec spec;
            try
            {
                spec = TestSystems.Regenerate(star, sc.DensityPerMille, SurfacePins.For(sc, star));
            }
            catch (Exception e)
            {
                Log.Error("Load: generating " + star + " failed: " + e);
                return LoadOutcome.Refused(star, "The system could not be generated; see the log.");
            }
            return Load(spec, false);
        }

        /// <summary>Raised on the main thread when a load succeeded, in flight or the Tracking Station (Blueshift's zones are rebuilt).</summary>
        internal static event Action<LoadOutcome> Loaded;

        /// <summary>Flying plan FD13: a load in flight stops the active vessel's warp drive first.</summary>
        private static void DrivesOff(Vbid star)
        {
            if (!HighLogic.LoadedSceneIsFlight) return;
            Flight.WarpDrives.DisengageAll(FlightGlobals.ActiveVessel, "loading " + NameOf(star) + " (FD13)");
        }

        private static LoadOutcome NewOutcome(GalaxyScenario sc, Vbid star, string name, int group)
        {
            var o = new LoadOutcome { Star = star, Name = name, Group = group, Replaced = sc.SystemIn(group) };
            o.ReplacedName = o.Replaced != null ? NameOf(o.Replaced) : null;
            return o;
        }

        /// <summary>
        /// Loads a prepared system (main thread, Tracking Station or flight) into the group <see cref="GroupFor"/> chooses:
        /// parks the vessels of the system that group showed, re-skins the group, restores the vessels parked in this one
        /// earlier, and shows the notice when vessels were parked. The other group is not touched. Since double pool step 7 this
        /// is a split load (<see cref="SplitLoad"/>): the outcome comes back <see cref="LoadOutcome.Pending"/> and fills in over
        /// the next frames. The one-frame path runs when the split load is switched off (dev) or refuses.
        /// </summary>
        internal static LoadOutcome Load(MaterializeSpec spec) => Load(spec, SplitLoad.Enabled);

        /// <summary>As <see cref="Load(MaterializeSpec)"/>; <paramref name="split"/> false loads in one frame.</summary>
        internal static LoadOutcome Load(MaterializeSpec spec, bool split)
        {
            Vbid star = spec?.Source?.Star?.Id;
            string name = spec?.Source?.DisplayName ?? NameOf(star);
            if (split)
            {
                string refused = SplitLoad.WhyNot();
                if (refused != null)
                {
                    Log.Warn("Load: the split load cannot take " + name + " (" + refused + "); loading it in one frame");
                    split = false;
                }
            }
            string why = WhyNotNow(star, split);
            if (why != null) return new LoadOutcome { Star = star, Name = name, Error = why };
            GalaxyScenario sc = GalaxyScenario.Instance;
            if (sc.IsLoaded(star)) return new LoadOutcome { Star = star, Name = name, AlreadyLoaded = true, Group = sc.GroupShowing(star) };
            foreach (MaterializeIssue i in spec.Issues)
                if (i.Severity == IssueSeverity.Invalid) return new LoadOutcome { Star = star, Name = name, Error = name + " maps with an invalid value: " + i.Message };
            int group = GroupFor(star, out why);
            if (group < 0) return new LoadOutcome { Star = star, Name = name, Error = why };
            LoadOutcome o = NewOutcome(sc, star, name, group);
            DrivesOff(star);
            if (split) return SplitLoad.Start(sc, spec, o);
            var sw = Stopwatch.StartNew();
            if (HighLogic.LoadedSceneIsFlight) ApplyInFlight(sc, spec, o);
            else ApplyInTrackingStation(sc, spec, o);
            o.Ms = sw.Elapsed.TotalMilliseconds;
            if (o.Ok) Notify(o);
            return o;
        }

        /// <summary>The Tracking Station's load: every vessel is a ProtoVessel fresh from the save, so parking works on the protos.</summary>
        private static void ApplyInTrackingStation(GalaxyScenario sc, MaterializeSpec spec, LoadOutcome o)
        {
            var sw = Stopwatch.StartNew();
            // Assigned first: a system that gets no slots leaves everything as it was, its vessels included.
            MaterializedSystem sys = SkinApplier.Build(o.Star, spec.Bodies, spec.Profile.Name, o.Group);
            if (sys == null) { o.Error = "The system could not be assigned to the body pool."; return; }
            o.ExpectedToPark = VesselsToPark(o.Group).Count;
            o.Parked = VesselParking.ParkPoolVessels(sc, o.Group);
            bool ok = SkinApplier.Apply(sc, o.Group, sys, "map");
            if (ok)
            {
                o.ExpectedToRestore = sc.Parked.Get(o.Star).Count;
                o.Restored = o.ExpectedToRestore > 0 ? VesselParking.RestoreSystem(o.Star, sc) : 0;
            }
            Log.Info("Load: " + o.Name + " (" + o.Star + ") " + (ok ? "loaded" : "FAILED") + " into slot group " + o.Group + " in the Tracking Station in " +
                     sw.ElapsedMilliseconds + " ms (main thread); was " + (o.Replaced?.ToString() ?? "none") + "; parked " + o.Parked + " of " +
                     o.ExpectedToPark + ", restored " + o.Restored + " of " + o.ExpectedToRestore);
            // The apply hid the group's slots on failure; the parked vessels wait in the save.
            if (!ok) o.Error = "Loading " + o.Name + " failed; see the log.";
        }

        /// <summary>
        /// The one-frame load in flight (the split load's fallback since double pool step 7; <see cref="SplitLoad"/> does the
        /// same steps over many frames without the pack), into the there group (research 25 §1, P0.9, P0.10, P0.16; double pool
        /// §5 "Preloading"): physics
        /// warp stopped (rails warp goes on), every loaded vessel packed, targets and map focus off the group being replaced, its vessels parked
        /// (<c>BackupVessel</c> first), the apply, <c>ResetAndWait</c> on that group's spheres, the restore, the CommNet reset.
        /// The vessel's own group, its vessels, targets and terrain are not touched. Revert is blocked afterwards, as after a
        /// trip (Q6: until a test shows revert restores both groups; 00-SUMMARY cheat sheet #34). Nothing is saved; the next
        /// save writes the new state.
        /// </summary>
        private static void ApplyInFlight(GalaxyScenario sc, MaterializeSpec spec, LoadOutcome o)
        {
            var sw = Stopwatch.StartNew();
            Vessel active = FlightGlobals.ActiveVessel;
            int group = o.Group;
            MaterializedSystem sys = SkinApplier.Build(o.Star, spec.Bodies, spec.Profile.Name, group);
            if (sys == null) { o.Error = "The system could not be assigned to the body pool."; return; }
            // The apply is one long frame and must land on rails. Rails warp: every vessel is on rails already and the load
            // touches only the other group, so warp goes on (owner, 2026-12-06: "Why do we have to get TW to 1x on load").
            // Physics warp: vessels are under physics, so warp drops to 1× first, as the load at home always did (M1).
            o.WarpRate = TimeWarp.fetch != null ? TimeWarp.CurrentRate : 1f;
            if (TimeWarp.fetch != null && TimeWarp.WarpMode == TimeWarp.Modes.LOW && TimeWarp.CurrentRateIndex > 0)
            {
                TimeWarp.SetRate(0, true);
                o.WarpStopped = true;
            }
            // M1-VERIFY: a load during rails warp: Pack skips the vessels already packed, and stock's unpack when warp ends
            // later does not clash with FrameSafety's unpack hold (dpool.py load, "warp" variant).
            o.Packed = InFlightReskin.Pack();
            o.TargetsCleared = InFlightReskin.ClearPoolTargets(active, false, group);
            bool commNet = false;
            try
            {
                o.Parked = InFlightReskin.Park(sc, active, group, out o.ExpectedToPark);
            }
            catch (Exception e)
            {
                // Put back what was parked: the replaced system stays loaded, with all its vessels.
                Log.Error("Load in flight: parking failed (" + e.Message + "); restoring what was parked");
                if (o.Replaced != null) VesselParking.RestoreSystem(o.Replaced, sc);
                o.Error = "Loading " + o.Name + " failed: a vessel in " + (o.ReplacedName ?? "the other system") + " could not be parked.";
                return;
            }
            try
            {
                InFlightReskin.Apply(sc, group, sys, "map (flight)");
                o.SpheresReset = InFlightReskin.ResetTerrain(group);
                o.Restored = InFlightReskin.Restore(sc, o.Star, out o.ExpectedToRestore);
                commNet = InFlightReskin.ResetCommNet();
            }
            catch (Exception e)
            {
                // The apply hid the group's slots on failure; the parked vessels wait in the save, as after a failed Tracking
                // Station load. The vessel's own group was never touched.
                Log.Error("Load in flight: " + o.Name + " (" + o.Star + ") failed after " + sw.ElapsedMilliseconds + " ms: " + e);
                o.Error = "Loading " + o.Name + " failed; see the log.";
                return;
            }
            sc.RevertBlocked = true;
            FlightDriver.CanRevertToPostInit = false;
            FlightDriver.CanRevertToPrelaunch = false;
            Log.Info("Load: " + o.Name + " (" + o.Star + ") loaded into slot group " + group + " in flight in " + sw.ElapsedMilliseconds +
                     " ms; the vessel is in group " + HereGroupForLoad() + "; was " + (o.Replaced?.ToString() ?? "none") + "; packed " + o.Packed +
                     ", parked " + o.Parked + " of " + o.ExpectedToPark + ", restored " + o.Restored + " of " + o.ExpectedToRestore + ", " +
                     o.SpheresReset + " spheres reset, CommNet reset " + commNet + (o.TargetsCleared != null ? ", cleared " + o.TargetsCleared : ""));
        }

        /// <summary>
        /// The notice after a load that parked vessels (owner, 2026-12-06: no confirm before, a notice after that blocks
        /// nothing): a toast in the navigator's corner, or KSP's screen message where the navigator is not up.
        /// </summary>
        internal static void Notify(LoadOutcome o)
        {
            try
            {
                Loaded?.Invoke(o);
            }
            catch (Exception e)
            {
                Log.Warn("Load: a load listener threw: " + e);
            }
            // Flying plan FD8: the ships flying to the system that left are named too (it loads again when one gets near).
            string kept = o.Replaced != null ? Flight.FlightRecords.KeptWarning(o.Replaced) : null;
            if (o.Replaced == null || (o.Parked <= 0 && kept == null)) return;
            o.Notice = o.Parked > 0 ? PoolGroups.LeftKspNotice(o.ReplacedName, o.Parked) : null;
            if (kept != null) o.Notice = o.Notice == null ? kept : o.Notice + " " + kept;
            LastNotice = o.Notice;
            LastNoticeAt = Time.unscaledTime;
            Log.Info("Load: notice: " + o.Notice);
            try
            {
                UI.NavigatorController nav = UI.NavigatorController.Current;
                if (nav != null) nav.Toast(o.Name + " is loaded in KSP", o.Notice);
                else ScreenMessages.PostScreenMessage(o.Notice, 8f, ScreenMessageStyle.UPPER_CENTER);
            }
            catch (Exception e)
            {
                Log.Warn("Load: the notice could not be shown: " + e.Message);
            }
        }

        /// <summary>A loaded system's name (its star's shown name), else the VBID; "a generated system" for null.</summary>
        internal static string NameOf(Vbid star)
        {
            if (star == null) return "a generated system";
            GalaxyScenario sc = GalaxyScenario.Instance;
            MaterializedSystem shown = sc?.MaterializedIn(sc.GroupShowing(star));
            return shown != null && shown.Bodies.Count > 0 ? Clean(shown.Bodies[0].Spec.DisplayName) : star.ToString();
        }

        private static string Clean(string name) => name != null && name.EndsWith("^N", StringComparison.Ordinal) ? name.Substring(0, name.Length - 2) : name;
    }
}
