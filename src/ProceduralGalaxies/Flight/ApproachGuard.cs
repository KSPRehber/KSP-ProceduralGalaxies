using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using ProceduralGalaxies.Core.Flight;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Systems;
using ProceduralGalaxies.Pool;
using ProceduralGalaxies.Swap;
using UnityEngine;

namespace ProceduralGalaxies.Flight
{
    /// <summary>
    /// The approach guard (docs/flying-plan.md step 4; FD7, FD9, FD12, FD13, FD22). For the active vessel only (FD9), and only
    /// while it has a flight record, once per physics step:
    /// <list type="bullet">
    /// <item>far from the star it sleeps (<see cref="ApproachGuardRules.SleepSeconds"/>: nothing to do for that many real
    /// seconds even at top warp), so the cost is nil until a star is near;</item>
    /// <item>closer, FD22's throttle lowers stock's warp rate (<c>TimeWarp.SetRate(i, instant)</c>) so each step stays under a
    /// tenth of what is left to the stop;</item>
    /// <item>at the approach radius of a star that is not loaded (or one the root is not on): 1×, the drive off, the star
    /// loaded (a split load), then a flight reload that moves the root to it (FD7, FD17);</item>
    /// <item>at the SOI edge of a loaded star with a drive engaged: 1× and the drive off (FD12); stock's own SOI entry
    /// follows with whatever velocity the ship has;</item>
    /// <item>inside the star's SOI while still about the root (an overshoot): 1×, the drive off, the star loaded if needed,
    /// and a reload with the ship's orbit converted to the star's frame;</item>
    /// <item>in the star's system: the record is cleared (arrival).</item>
    /// </list>
    /// Without a record, a drive or time warp moving the ship through the gap is guarded the same way for the first star whose
    /// SOI its course enters (<see cref="CourseWatch"/>, R19), with lines that say why.
    /// <para>R40: the check runs late in each physics step (after the drives' own), and again before the next step's clock
    /// advance whenever the ship's speed rose since the last decision (<see cref="PreStep"/>): a speed raised between two
    /// steps (a button's handler) is judged before any step is flown at it.</para>
    /// Main thread; one per flight scene.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    [DefaultExecutionOrder(ExecutionOrder)]
    internal sealed class ApproachGuard : MonoBehaviour
    {
        /// <summary>
        /// The guard's FixedUpdate runs after the default-order scripts' (the drives' part modules, stock's orbit updates),
        /// and <c>WarpDriveWatch</c> just before it. A drive that raises its speed in its own FixedUpdate (Blueshift leaving
        /// a zone) is then caught in the same physics step, before the next UT advance; otherwise one step at the old warp
        /// and the new speed can pass a star at 1e7× (R32 at BetterTimeWarp's rates: a raise above about 10×).
        /// M1-VERIFY: Part (whose FixedUpdate calls PartModule.OnFixedUpdate) and Planetarium run at or below this order.
        /// A raise between two physics steps is caught by <see cref="PreStep"/> instead (R40).
        /// </summary>
        internal const int ExecutionOrder = 1000;

        private double lastLeftDistance = double.NaN;

        internal static ApproachGuard Instance { get; private set; }

        // ---- readouts (dev routes and the in-game test)
        internal GuardStage Stage { get; private set; } = GuardStage.Idle;
        internal string Status { get; private set; } = "idle";
        internal double DistanceM { get; private set; } = double.NaN;
        internal double SpeedMps { get; private set; } = double.NaN;
        internal double StopRadiusM { get; private set; } = double.NaN;
        internal double FrameSeconds { get; private set; } = ApproachRules.FrameSeconds;
        // The measures below outlive the scene (a reload replaces the guard), until ResetMeasures.
        internal static int Checks { get; private set; }
        internal static int Sleeps { get; private set; }
        internal static int RateChanges { get; private set; }
        /// <summary>The largest step against what was left to the stop, over consecutive checks (FD22: under 0.1).</summary>
        internal static double WorstShare { get; private set; }
        /// <summary>Real seconds from the throttle's first lowering to the stop (the last approach's).</summary>
        internal static float ThrottleSeconds { get; private set; } = float.NaN;
        internal static string LastError { get; private set; }
        /// <summary>R40: checks run before a physics step because the speed rose since the last decision.</summary>
        internal static int PreStepChecks { get; private set; }
        /// <summary>
        /// R40's order, measured: steps whose pre-step pass saw the clock before this step's advance (it rose between the
        /// pass and the late check), and steps where it had advanced already (the pass ran too late). Dev readouts.
        /// </summary>
        internal static int PreStepBeforeClock { get; private set; }
        internal static int PreStepAfterClock { get; private set; }
        internal static readonly List<string> Events = new List<string>();
        internal float ThrottleStartedAt { get; private set; } = -1;

        private Vessel cachedVessel;
        private int cachedRevision = -1;
        private FlightRecord cachedRecord;
        private FlightRecord cachedCourse;
        private float wakeAt;
        private bool running;          // a load-and-reload sequence is under way
        private float retryAt;
        private double lastUt = double.NaN, lastLeft = double.NaN;
        private bool lastWasCheck;
        private bool? lastLoaded;
        private Vbid lastLoadedStar;
        private float nextSlowTick;
        private float noSleepUntil;
        private int allowedIndex = -1;
        // The rate allowedIndex named when the check set it. The hold compares rates: a step is rate x 0.02 s in rails and
        // physics warp alike, so the limit holds across a mode change, where an index would name another list's rate
        // (slowmo, 2026-12-10: rails #4 read in the physics list as 0.1x).
        private double allowedRate = double.PositiveInfinity;
        private Vessel allowedFor;
        // The top rate a sleep was computed for: a rate in effect above it wakes the guard (a BetterTimeWarp set switch).
        private double sleptForRate = double.PositiveInfinity;
        // R19's look-ahead cap as a warp limit (CourseWatch.RateCap) while the course watch guards the ship; held in LateUpdate.
        private double courseCapRate = double.PositiveInfinity;
        // R40: the speed the last check decided at (the throttle's limit, or a sleep), and for whom; PreStep compares with it.
        private double judgedSpeedMps = double.NaN;
        private Vessel judgedFor;
        // Set while PreStep runs a check: its lines say so.
        private bool preStep;
        // FD12 stops a drive once per approach: the vessel and star the SOI stop was made for (cleared once the ship is
        // clearly away from the edge, or arrives).
        private Guid soiStopVessel;
        private Vbid soiStopStar;
        // R18: a drive the guard brought to 1x short of a star's approach radius, and its speed then (Blueshift drops out by
        // itself at 1x, about a second short): within that margin the star loads as if the ship were there.
        private Guid dropVessel;
        private Vbid dropStar;
        private double dropSpeedMps;
        // R18 at the SOI edge: an engaged drive the guard brought to 1x for the edge. Blueshift then drops out by itself,
        // about a second short, so StopAtSoi never runs: once the drive is seen off, that counts as the SOI stop and the
        // player's next throttle-up flies in. A drive that stays on is stopped at the edge (fly4 arrive and glide).
        private Guid soiDropVessel;
        private Vbid soiDropStar;

        /// <summary>The last drop-out margin used (dev builds read it), metres.</summary>
        internal static double LastDropOutMarginM { get; private set; }

        /// <summary>Beyond this many SOIs from the star a past SOI stop no longer counts: coming back, the drive stops again.</summary>
        internal const double SoiStopForgetMultiple = 1.5;

        private void Start()
        {
            Instance = this;
            FlightReload.SceneStarted();
            WarpDrives.Changed += OnDriveChanged;
            FlightRecords.Changed += Wake;
            GameEvents.onVesselChange.Add(OnVesselChange);
            GameEvents.onFlightReady.Add(OnFlightReady);
            // R40: KSP's earliest physics stage (Timing0, script order -8008), before Planetarium.FixedUpdate (-104) advances
            // the clock and OrbitDriver (-100) places the ship (KSP 1.12.5's script orders, read from its MonoScripts).
            // M1-VERIFY: ObscenelyEarly runs each physics step before Planetarium's (dev readouts PreStepBeforeClock and
            // PreStepAfterClock count it in game).
            TimingManager.FixedUpdateAdd(TimingManager.TimingStage.ObscenelyEarly, PreStep);
        }

        private void OnDestroy()
        {
            WarpDrives.Changed -= OnDriveChanged;
            FlightRecords.Changed -= Wake;
            GameEvents.onVesselChange.Remove(OnVesselChange);
            GameEvents.onFlightReady.Remove(OnFlightReady);
            TimingManager.FixedUpdateRemove(TimingManager.TimingStage.ObscenelyEarly, PreStep);
            if (Instance == this) Instance = null;
        }

        /// <summary>
        /// A drive engaged, stopped or changed speed: check at once, and keep checking every step for a while (the vessel's
        /// speed readouts lag a velocity set by a drive by a frame or more; fly4 2026-12-09: a sleep computed from the old
        /// 10 m/s let a 30 c ship cross a star's SOI unseen).
        /// </summary>
        private void OnDriveChanged(Vessel v)
        {
            Wake();
            CourseWatch.Wake();
            noSleepUntil = Time.unscaledTime + NoSleepAfterChangeSeconds;
        }

        /// <summary>Real seconds without sleeping after a drive change.</summary>
        internal const float NoSleepAfterChangeSeconds = 2f;

        /// <summary>The longest sleep while a drive is engaged (a drive may speed up while the guard sleeps), real seconds.</summary>
        internal const float MaxSleepWithDriveSeconds = 1f;

        private void OnVesselChange(Vessel v)
        {
            Wake();
            // FD9: the guard checks the vessel the player switched to; a target it had set is set again.
            StartCoroutine(SetTargetSoon());
        }

        private void OnFlightReady() => StartCoroutine(SetTargetSoon());

        /// <summary>Checks again at the next physics step.</summary>
        internal void Wake()
        {
            wakeAt = 0;
            cachedRevision = -1;
            lastWasCheck = false;
        }

        private static void AddEvent(string text)
        {
            string line = "UT " + Planetarium.GetUniversalTime().ToString("F1", CultureInfo.InvariantCulture) + ", real " +
                          Time.realtimeSinceStartup.ToString("F2", CultureInfo.InvariantCulture) + ": " + text;
            Events.Add(line);
            if (Events.Count > 40) Events.RemoveAt(0);
            Log.Info("Approach guard: " + text);
        }

        // ------------------------------------------------------------------ the check

        private void FixedUpdate()
        {
            ClockAfterStep();
            Tick();
        }

        /// <summary>
        /// R40, before each physics step's clock advance: when the ship's speed rose since the decision in force (a drive's
        /// speed raised by a button between two steps, or in the step but unseen while the guard slept), check now, at the
        /// speed the ship will fly this step at, so the throttle cuts warp before the step is flown. Nothing at 1× (a step
        /// there is too short to matter); otherwise one speed read per step while a star is guarded or the course watch
        /// looks ahead, and a check only after a rise.
        /// </summary>
        private void PreStep()
        {
            // Inside KSP's Timing0 delegate: a throw would also cut the other mods' callbacks of the stage.
            try
            {
                ClockBeforeStep();
                PreStepCheck();
            }
            catch (Exception e)
            {
                preStep = false;
                if (LastError != e.Message) Log.Error("Approach guard: the check before the physics step threw: " + e);
                LastError = e.Message;
            }
        }

        private void PreStepCheck()
        {
            if (running || !FlightGlobals.ready || TimeWarp.fetch == null || !(TimeWarp.CurrentRate > 1.001f)) return;
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null || v.orbit == null) return;
            double ut = Planetarium.GetUniversalTime();
            double judged, now;
            if (v == cachedVessel && (cachedRecord != null || cachedCourse != null))
            {
                if (judgedFor != v) return;
                judged = judgedSpeedMps;
                now = ShipSpeed(v, ut);
            }
            else
            {
                // No star guarded: the course watch's look-ahead and its warp cap were made for the speed of its last check.
                judged = CourseWatch.CheckedSpeedMps(v);
                if (double.IsNaN(judged)) return;
                now = CourseWatch.CourseVelocity(v, ut).magnitude;
            }
            if (!ApproachGuardRules.RecheckBeforeStep(now, judged)) return;
            PreStepChecks++;
            AddEvent("speed " + judged.ToString("E3", CultureInfo.InvariantCulture) + " -> " + now.ToString("E3", CultureInfo.InvariantCulture) +
                     " m/s since the last check, under warp " + TimeWarp.CurrentRate.ToString("0.#", CultureInfo.InvariantCulture) +
                     "×: checking before this physics step (R40)");
            Wake();
            CourseWatch.Wake();
            preStep = true;
            try
            {
                Tick();
            }
            finally
            {
                preStep = false;
            }
        }

        // R40's order check (dev readouts): the clock read by PreStep against the one read by the late check of the same step.
        private int preStepNo, lateStepNo = -1;
        private double preStepUt = double.NaN, lateUt = double.NaN;

        private void ClockBeforeStep()
        {
            preStepNo++;
            preStepUt = Planetarium.fetch != null ? Planetarium.GetUniversalTime() : double.NaN;
        }

        private void ClockAfterStep()
        {
            if (Planetarium.fetch == null) return;
            double ut = Planetarium.GetUniversalTime();
            // Only for a step whose clock moved since the last late check, PreStep having run in it.
            if (lateStepNo == preStepNo - 1 && !double.IsNaN(lateUt) && ut > lateUt && !double.IsNaN(preStepUt))
            {
                if (ut > preStepUt) PreStepBeforeClock++;
                else PreStepAfterClock++;
            }
            lateStepNo = preStepNo;
            lateUt = ut;
        }

        /// <summary>The ship's speed as the guard judges a step by: its orbit's (current the moment a drive sets it) plus a drive's by position.</summary>
        private static double ShipSpeed(Vessel v, double ut)
        {
            // The orbit's own speed is current the moment a drive sets a velocity; obt_speed follows a frame or more later.
            double orbitSpeed = v.orbit != null ? v.orbit.getOrbitalVelocityAtUT(ut).magnitude : 0;
            return Math.Max(v.obt_speed, double.IsNaN(orbitSpeed) ? 0 : orbitSpeed) + WarpDrives.TranslationSpeedMps(v);
        }

        /// <summary>The guard's work for one physics step (late in it, and from <see cref="PreStep"/> after a speed rise).</summary>
        private void Tick()
        {
            if (running) return;
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null || !FlightGlobals.ready) return;
            if (v != cachedVessel || FlightRecords.Book.Revision != cachedRevision)
            {
                cachedVessel = v;
                cachedRevision = FlightRecords.Book.Revision;
                cachedRecord = FlightRecords.For(v);
                lastWasCheck = false;
                wakeAt = 0;
            }
            FlightRecord r = cachedRecord;
            if (r == null)
            {
                // R19: no record names a star; the first star on the ship's course stands in for one.
                r = CourseWatch.Tick(v);
                if (r != cachedCourse)
                {
                    cachedCourse = r;
                    lastWasCheck = false;
                    wakeAt = 0;
                }
            }
            else if (CourseWatch.Held(v) != null) CourseWatch.Release("a flight record names a star");
            // The course watch's own limit: warp no faster than its capped look-ahead covers (none with a flight record).
            courseCapRate = cachedRecord == null ? CourseWatch.RateCap(v) : double.PositiveInfinity;
            if (!double.IsPositiveInfinity(courseCapRate))
            {
                allowedFor = v;
                Hold("the course look-ahead covers " + courseCapRate.ToString("E2", CultureInfo.InvariantCulture) + "× at most");
            }
            if (r == null)
            {
                allowedIndex = -1;   // no record, no limit: never hold the warp for a flight that ended between checks
                allowedRate = double.PositiveInfinity;
                if (Stage != GuardStage.Idle) SetStage(GuardStage.Idle, "no flight record and no star on the course");
                return;
            }
            if (Time.unscaledTime >= nextSlowTick) SlowTick(v, r);
            if (Time.unscaledTime < wakeAt)
            {
                // Asleep: a rate above the top the sleep assumed (a faster BetterTimeWarp set and a warp key, or rails warp
                // after physics warp) wakes the guard now; the sleep may otherwise last up to 30 s.
                if (!ApproachGuardRules.WakeForRate(TimeWarp.CurrentRate, sleptForRate)) return;
                AddEvent("woke: warp " + TimeWarp.CurrentRate.ToString("0.#", CultureInfo.InvariantCulture) + "× is above the " +
                         sleptForRate.ToString("0.#", CultureInfo.InvariantCulture) + "× the sleep was computed for");
                Wake();
            }
            try
            {
                Check(v, r);
            }
            catch (Exception e)
            {
                LastError = e.Message;
                Log.Error("Approach guard: the check threw: " + e);
                wakeAt = Time.unscaledTime + 5f;
            }
        }

        private void Check(Vessel v, FlightRecord r)
        {
            Checks++;
            bool course = r.Source == FlightRecord.SourceCourse;
            CelestialBody body = StarPlaces.BodyOf(r.Star);
            bool loaded = body != null;
            bool rootOn = StarPlaces.RootOn(r.Star);
            bool inSystem = StarPlaces.InSystemOf(v, r.Star);
            // Not loaded: the SOI it will have (the galactic centre's 5e13 m, DS11), so the approach radius lies outside it.
            double soi = loaded && body.sphereOfInfluence > 0 && !double.IsInfinity(body.sphereOfInfluence) ? body.sphereOfInfluence : GalaxyObjects.SphereOfInfluenceM(r.Star);
            double d = double.NaN;
            if (!inSystem && StarPlaces.WorldPosition(r.Star, out Vector3d starWorld)) d = (starWorld - v.GetWorldPos3D()).magnitude;
            double speed = ShipSpeed(v, Planetarium.GetUniversalTime());
            judgedSpeedMps = speed;
            judgedFor = v;
            bool drive = WarpDrives.EngagedOn(v) != null;
            bool physicsWarp = TimeWarp.WarpMode == TimeWarp.Modes.LOW;
            float[] rates = TimeWarp.fetch != null ? (physicsWarp ? TimeWarp.fetch.physicsWarpRates : TimeWarp.fetch.warpRates) : null;
            int rateIndex = TimeWarp.CurrentRateIndex;
            double ut = Planetarium.GetUniversalTime();

            // The live frame: game seconds per physics step per rate unit. KSP advances UT by Planetarium's own step times the
            // rate (Planetarium.FixedUpdate: time += fixedDeltaTime * timeScale), 0.02 s in rails and physics warp alike.
            // Unity's Time.fixedDeltaTime is 0.02 s times the rate in physics warp: it counted the rate twice (BetterTimeWarp's
            // 12x physics warp: a step judged 12 times too long). Also the UT step between consecutive checks, measured.
            // In game (btw.py physics, 2026-12-10): 0.02 s at 1x to 12x physics warp, UT advancing 0.02 s x rate a step.
            // BetterTimeWarp's optional lossless physics sets it too.
            double frame = Planetarium.fetch != null && Planetarium.fetch.fixedDeltaTime > 0 ? Planetarium.fetch.fixedDeltaTime : ApproachRules.FrameSeconds;
            double rate = TimeWarp.CurrentRate > 0 ? TimeWarp.CurrentRate : 1;
            if (lastWasCheck && !double.IsNaN(lastUt) && ut > lastUt)
            {
                double measured = (ut - lastUt) / rate;
                if (measured > 0 && measured < 1) frame = Math.Max(frame, measured);
            }
            FrameSeconds = frame;
            var rateList = new List<double>();
            if (rates != null) foreach (float f in rates) rateList.Add(f);
            if (rateList.Count == 0) rateList.Add(1);
            // Judge the step by the rate in effect. Stock lowers warp with a one-second glide ("orbit event imminent":
            // setRate without instantChange): the index already names 50x while the ship still moves at up to 100,000x,
            // about 4.5e14 m at 30 c over that second (fly4 arrive after the merge).
            int stepIndex = ApproachRules.EffectiveRateIndex(rateIndex, TimeWarp.CurrentRate, rateList);

            if (soiStopStar != null && (soiStopVessel != v.id || !soiStopStar.Equals(r.Star) || inSystem || !(d < soi * SoiStopForgetMultiple)))
                soiStopStar = null;
            if (soiDropStar != null && (soiDropVessel != v.id || !soiDropStar.Equals(r.Star) || inSystem || !(d < soi * SoiStopForgetMultiple)))
                soiDropStar = null;
            if (soiDropStar != null && !drive)
            {
                soiStopVessel = v.id;
                soiStopStar = r.Star;
                soiDropStar = null;
                AddEvent("the drive dropped out at 1× " + (d - soi).ToString("E3", CultureInfo.InvariantCulture) + " m outside the SOI: counted as the SOI stop (R18)");
                Message(course ? FlightText.CourseStopAtSoi(StarPlaces.NameOf(r.Star)) : "Dropped out of warp at the edge of " + StarPlaces.NameOf(r.Star) + "'s sphere of influence.");
            }
            bool soiStopDone = soiStopStar != null;
            if (dropStar != null && (dropVessel != v.id || !dropStar.Equals(r.Star) || inSystem || (loaded && rootOn)))
                dropStar = null;
            double dropMargin = dropStar != null ? ApproachGuardRules.DropOutMarginFor(dropSpeedMps) : 0;
            LastDropOutMarginM = dropMargin;
            var input = new GuardInput(d, speed, loaded, inSystem, soi, drive, stepIndex, rateList, frame, rootOn, soiStopDone, dropMargin, TimeWarp.CurrentRate);
            GuardDecision g = ApproachGuardRules.Decide(input);
            Trace(ut, d, speed, v.obt_speed, rateIndex, frame, g, v);
            DistanceM = d;
            SpeedMps = speed;
            StopRadiusM = g.StopRadiusM;
            // The highest rate allowed until the next check, held in LateUpdate (a warp raise lands between two checks).
            allowedIndex = double.IsNaN(g.AllowedRate) ? -1 : ApproachRules.IndexAtMost(rateList, g.AllowedRate);
            allowedRate = allowedIndex >= 0 ? rateList[allowedIndex] : double.PositiveInfinity;
            allowedFor = v;

            // FD22's measure: each step against what was left at the step before.
            if (lastWasCheck && !double.IsNaN(lastLeft) && lastLeft > 0 && !double.IsNaN(d) && !double.IsNaN(g.StopRadiusM))
            {
                double moved = Math.Abs(lastLeftDistance - d);
                WorstShare = Math.Max(WorstShare, moved / lastLeft);
            }
            lastUt = ut;
            lastLeft = g.LeftM;
            lastLeftDistance = d;
            lastWasCheck = true;

            switch (g.Stage)
            {
                case GuardStage.Arrived:
                    if (course) CourseWatch.Release("arrived in its system");
                    else FlightRecords.ClearIfArrived(v, "approach guard");
                    SetStage(GuardStage.Arrived, "in " + StarPlaces.NameOf(r.Star) + "'s system");
                    return;
                case GuardStage.Idle:
                    SetStage(GuardStage.Idle, double.IsNaN(d) ? "no position" : "nothing to stop for");
                    Sleep(1f, double.PositiveInfinity);
                    return;
                case GuardStage.Watching:
                {
                    SetStage(GuardStage.Watching, "watching " + FlightText.Distance(g.LeftM) + " out");
                    // The top of the list in use (BetterTimeWarp's sets need not ascend), or the rate in effect when that is
                    // higher (a slower set selected while warping); a higher rate later wakes the guard.
                    double top = Math.Min(Math.Max(ApproachRules.TopRate(rateList), TimeWarp.CurrentRate), courseCapRate);
                    double s = ApproachGuardRules.SleepSeconds(d, g.StopRadiusM, speed, top, frame);
                    if (drive) s = Math.Min(s, MaxSleepWithDriveSeconds);
                    if (s > 0.25 && Time.unscaledTime >= noSleepUntil) Sleep((float)Math.Min(s, 30.0), top);
                    return;
                }
                case GuardStage.Throttling:
                {
                    // Never above stock's own index: while stock glides down to 50x, cut the glide to 50x, don't raise it.
                    int stockIndex = Math.Max(0, Math.Min(rateIndex, rateList.Count - 1));
                    int target = rateList[stockIndex] <= rateList[g.SetRateIndex] ? stockIndex : g.SetRateIndex;
                    if (ThrottleStartedAt < 0)
                    {
                        ThrottleStartedAt = Time.realtimeSinceStartup;
                        Message(course ? FlightText.CourseSlowing(StarPlaces.NameOf(r.Star)) : "Slowing time warp: approaching " + StarPlaces.NameOf(r.Star) + ".");
                    }
                    SetStage(GuardStage.Throttling, "warp " + rateList[target].ToString(CultureInfo.InvariantCulture) + "×, " + FlightText.Distance(g.LeftM) + " to go");
                    AddEvent("warp " + TimeWarp.CurrentRate.ToString("0.#", CultureInfo.InvariantCulture) + "× -> " + rateList[target].ToString(CultureInfo.InvariantCulture) +
                             "×, " + g.LeftM.ToString("E3", CultureInfo.InvariantCulture) + " m to the stop at " + speed.ToString("E3", CultureInfo.InvariantCulture) +
                             " m/s, frame " + frame.ToString("F4", CultureInfo.InvariantCulture) + " s" + (preStep ? ", before the step (R40)" : ""));
                    SetRate(target);
                    // Blueshift drops out by itself at 1x (the course unlocks, the cruise comes off, the throttle reads 0:
                    // fly5 near, 2026-12-09), so StopAtSoi may never run. If the drive is off at a later check, that
                    // counts as the stop (above): the player's next throttle-up flies in instead of being stopped again.
                    if (target == 0 && loaded && rootOn && drive)
                    {
                        soiDropVessel = v.id;
                        soiDropStar = r.Star;
                    }
                    // The same drop short of the approach radius (R18): remember the drive's speed for the margin.
                    if (target == 0 && !(loaded && rootOn) && drive)
                    {
                        dropVessel = v.id;
                        dropStar = r.Star;
                        dropSpeedMps = speed;
                    }
                    return;
                }
                case GuardStage.FlyingIn:
                    if (g.SetRateIndex >= 0)
                    {
                        AddEvent("flying in with the drive on: warp " + TimeWarp.CurrentRate.ToString("0.#", CultureInfo.InvariantCulture) + "× -> 1×, " +
                                 g.LeftM.ToString("E3", CultureInfo.InvariantCulture) + " m to the SOI edge");
                        SetRate(g.SetRateIndex);
                    }
                    SetStage(GuardStage.FlyingIn, "flying in at 1×, " + FlightText.Distance(g.LeftM) + " to the SOI edge");
                    return;
                case GuardStage.StopAtSoi:
                    soiStopVessel = v.id;
                    soiStopStar = r.Star;
                    soiDropStar = null; // stopped here, not dropped out
                    ToNormalRate(rateList);
                    EndThrottleClock();
                    WarpDrives.DisengageAll(v, "the SOI edge of " + StarPlaces.NameOf(r.Star) + " (FD12)");
                    SetStage(GuardStage.StopAtSoi, "dropped out " + FlightText.Distance(d - soi) + " outside the SOI");
                    Message(course ? FlightText.CourseStopAtSoi(StarPlaces.NameOf(r.Star)) : "Dropped out of warp at the edge of " + StarPlaces.NameOf(r.Star) + "'s sphere of influence.");
                    AddEvent("stop at the SOI edge: " + d.ToString("E4", CultureInfo.InvariantCulture) + " m from the star (SOI " +
                             soi.ToString("E3", CultureInfo.InvariantCulture) + "), speed " + speed.ToString("E3", CultureInfo.InvariantCulture) + " m/s");
                    Wake();
                    return;
                case GuardStage.LoadStar:
                case GuardStage.Overshoot:
                    if (Time.unscaledTime < retryAt) return;
                    ToNormalRate(rateList);
                    EndThrottleClock();
                    if (g.Disengage) WarpDrives.DisengageAll(v, "approach to " + StarPlaces.NameOf(r.Star) + " (FD13)");
                    SetStage(g.Stage, g.Stage == GuardStage.Overshoot ? "inside the SOI: converting" : "at the approach radius: loading");
                    AddEvent((g.Stage == GuardStage.Overshoot ? "overshoot" : "approach radius") + ": " + d.ToString("E4", CultureInfo.InvariantCulture) +
                             " m from " + StarPlaces.NameOf(r.Star) + " (" + r.Star + "), loaded " + loaded + ", root on it " + rootOn + ", speed " +
                             speed.ToString("E3", CultureInfo.InvariantCulture) + " m/s, worst step share " + WorstShare.ToString("F4", CultureInfo.InvariantCulture) +
                             (dropMargin > 0 && g.LeftM > 0 ? ", the drive dropped out " + g.LeftM.ToString("E3", CultureInfo.InvariantCulture) + " m short (R18)" : ""));
                    if (course) AddEvent("the star is on the course (no flight record names it, R19)");
                    StartCoroutine(Approach(v, r.Star, g.Stage == GuardStage.Overshoot, course ? (g.Disengage || dropMargin > 0 ? 1 : 0) : -1));
                    return;
            }
        }

        /// <summary>Dev builds: the last checks' inputs and decisions, for the in-game test (empty in other builds).</summary>
        internal static readonly List<string> TraceLines = new List<string>();

        [System.Diagnostics.Conditional("PG_AGENT_BRIDGE")]
        private static void Trace(double ut, double d, double speed, double obtSpeed, int rateIndex, double frame, GuardDecision g, Vessel v)
        {
            Vector3d p = v.orbit != null ? OriginRoot.ReadPos(v.orbit, ut) : Vector3d.zero;
            string line = string.Format(CultureInfo.InvariantCulture,
                "UT {0:F1} real {1:F2}: d {2:E4} speed {3:E3} (obt {4:E3}) rate#{5} rate {6} frame {7:F4} -> {8} left {9:E3} set#{10} body {11} pos ({12:E4}, {13:E4}, {14:E4}) packed {15}",
                ut, Time.realtimeSinceStartup, d, speed, obtSpeed, rateIndex, TimeWarp.CurrentRate, frame, g.Stage, g.LeftM, g.SetRateIndex,
                v.mainBody != null ? v.mainBody.bodyName : "-", p.x, p.y, p.z, v.packed);
            // The first lines after a reset and the latest ones.
            if (TraceLines.Count < 400) TraceLines.Add(line);
            else
            {
                TraceLines.RemoveAt(300);
                TraceLines.Add(line);
            }
        }

        /// <summary>
        /// FD22 between checks: a warp rate raised above what the last check allowed (the player's key, another mod) is
        /// brought back before the next physics step moves the ship at it. Costs a comparison per frame while a check has
        /// set a limit; nothing while the guard sleeps far out (no limit then).
        /// </summary>
        private void LateUpdate()
        {
            if (running || TimeWarp.fetch == null || (double.IsPositiveInfinity(allowedRate) && double.IsPositiveInfinity(courseCapRate))) return;
            if (allowedFor == null || allowedFor != FlightGlobals.ActiveVessel)
            {
                allowedIndex = -1;
                allowedRate = double.PositiveInfinity;
                courseCapRate = double.PositiveInfinity;
                return;
            }
            Hold(null);
        }

        /// <summary>
        /// Brings a rate in effect above the limit (the last check's, and the course watch's cap) back to it: to stock's own
        /// index when that names a rate within the limit (a glide is cut there, never raised to the limit), else to the
        /// highest listed rate within it. By rate, not index: BetterTimeWarp's sets need not ascend ("Slow-Mo" lists 1, 0.5,
        /// 0.25, 0.1, and a slow rate is never "above" 1×), and a set switched while warping leaves a rate in effect that no
        /// listed rate matches.
        /// </summary>
        private void Hold(string why)
        {
            double limit = Math.Min(allowedRate, courseCapRate);
            double now = TimeWarp.CurrentRate;
            if (double.IsPositiveInfinity(limit) || now <= limit * 1.001) return;
            float[] list = TimeWarp.WarpMode == TimeWarp.Modes.LOW ? TimeWarp.fetch.physicsWarpRates : TimeWarp.fetch.warpRates;
            if (list == null || list.Length == 0) return;
            var rates = new List<double>(list.Length);
            foreach (float f in list) rates.Add(f);
            int nowIndex = Math.Max(0, Math.Min(TimeWarp.CurrentRateIndex, rates.Count - 1));
            bool raised = rates[nowIndex] > limit * 1.001;
            int target = raised ? ApproachRules.IndexAtMost(rates, limit) : nowIndex;
            if (target < 0) target = ApproachRules.NormalIndex(rates);
            AddEvent((raised ? "warp raised to #" + nowIndex : "warp gliding down at " + now.ToString("0", CultureInfo.InvariantCulture) + "×") +
                     "; held at #" + target + (why != null ? " (" + why + ")" : ""));
            SetRate(target);
            Wake();
        }

        /// <summary>To 1× at a stop, from above only: a slow-motion rate (BetterTimeWarp's "Slow-Mo") is left as it is.</summary>
        private void ToNormalRate(List<double> rates)
        {
            if (TimeWarp.CurrentRate > 1.001f) SetRate(ApproachRules.NormalIndex(rates));
        }

        private static double RateAt(int index)
        {
            float[] list = TimeWarp.WarpMode == TimeWarp.Modes.LOW ? TimeWarp.fetch.physicsWarpRates : TimeWarp.fetch.warpRates;
            return list == null || list.Length == 0 ? 1 : list[Math.Max(0, Math.Min(index, list.Length - 1))];
        }

        private void Sleep(float seconds, double forTopRate)
        {
            allowedIndex = -1;
            allowedRate = double.PositiveInfinity;
            sleptForRate = forTopRate;
            wakeAt = Time.unscaledTime + seconds;
            lastWasCheck = false;
            Sleeps++;
        }

        private void SetRate(int index)
        {
            if (index < 0 || TimeWarp.fetch == null) return;
            // The same index while stock glides down to it still needs the instant switch: the public SetRate passes
            // forceSwitch, so the rate is assumed at once (Assembly-CSharp:TimeWarp.cs setRate, assumeWarpRate).
            if (TimeWarp.CurrentRateIndex == index && TimeWarp.CurrentRate <= RateAt(index) * 1.001) return;
            // M1-VERIFY: SetRate(i, instant) takes effect at once and leaves rails at index 0 (Assembly-CSharp:TimeWarp.cs SetRate).
            TimeWarp.SetRate(index, true, false);
            RateChanges++;
        }

        private void EndThrottleClock()
        {
            if (ThrottleStartedAt >= 0) ThrottleSeconds = Time.realtimeSinceStartup - ThrottleStartedAt;
            ThrottleStartedAt = -1;
        }

        private void SetStage(GuardStage stage, string status)
        {
            Status = status;
            if (stage == Stage) return;
            bool slowing = (stage == GuardStage.Watching || stage == GuardStage.Throttling) && (Stage == GuardStage.Watching || Stage == GuardStage.Throttling);
            if (!slowing) AddEvent(Stage + " -> " + stage + ": " + status);
            Stage = stage;
        }

        private static void Message(string text)
        {
            ScreenMessages.PostScreenMessage(text, 5f, ScreenMessageStyle.UPPER_CENTER);
            Messages.Add(text);
            if (Messages.Count > 10) Messages.RemoveAt(0);
        }

        /// <summary>The last lines the guard showed the player (dev readout).</summary>
        internal static readonly List<string> Messages = new List<string>();

        // ------------------------------------------------------------------ the load and the reload

        /// <summary>
        /// The approach (FD7) and the overshoot: load the star if needed, then reload flight there. <paramref name="course"/>:
        /// -1 for a recorded star; for a star on the course (R19) 1 when a warp drive was stopped for it, 0 for time warp.
        /// </summary>
        private IEnumerator Approach(Vessel v, Vbid star, bool overshoot, int course)
        {
            running = true;
            string name = StarPlaces.NameOf(star);
            try
            {
                yield return null; // the drop to 1× and the drive's stop take effect
                if (!StarPlaces.IsLoaded(star))
                {
                    Message(course >= 0 && !overshoot ? FlightText.CourseLoading(name, course > 0) : "Approaching " + name + ": loading it into KSP.");
                    SystemLoader.LoadOutcome o = SystemLoader.LoadNow(star, split: true);
                    if (!o.Ok)
                    {
                        Fail("Could not load " + name + ": " + o.Error);
                        yield break;
                    }
                    AddEvent("loading " + name + " into slot group " + o.Group + (o.Replaced != null ? " in place of " + o.ReplacedName : ""));
                    while (o.Pending) yield return null;
                    if (!o.Ok)
                    {
                        Fail("Could not load " + name + ": " + o.Error);
                        yield break;
                    }
                    AddEvent(name + " loaded (" + o.Frames + " frames, " + o.WallMs.ToString("F0", CultureInfo.InvariantCulture) + " ms)");
                }
                // Wait for the reload's own preconditions (a split load's tail, a trip) for a moment.
                float until = Time.realtimeSinceStartup + 10f;
                while (FlightReload.WhyNot(v) != null && Time.realtimeSinceStartup < until) yield return null;
                if (v == null || v != FlightGlobals.ActiveVessel)
                {
                    Fail("The active vessel changed.");
                    yield break;
                }
                CelestialBody body = StarPlaces.BodyOf(star);
                if (body == null)
                {
                    Fail(name + " is not loaded.");
                    yield break;
                }
                double ut = Planetarium.GetUniversalTime();
                double d = (body.position - v.GetWorldPos3D()).magnitude;
                bool inside = v.mainBody == OriginRoot.Body && d < body.sphereOfInfluence;
                Func<ProtoVessel, string> edit = inside ? FlightReload.IntoStarFrame(v, body, ut) : null;
                // A reload for this star that did not put the root on it must not repeat (it would loop); an overshoot may.
                if (!inside && star.Equals(lastReloadStar) && Time.realtimeSinceStartup - lastReloadAt < 60f)
                {
                    Fail("Reloading at " + name + " did not centre KSP on it; see the log.");
                    yield break;
                }
                lastReloadStar = star;
                lastReloadAt = Time.realtimeSinceStartup;
                Message(inside ? "Inside " + name + "'s sphere of influence: reloading flight there." : "Reloading flight at " + name + ".");
                string why = FlightReload.Start(v, (overshoot || inside ? "overshoot into " : "approach to ") + name, edit);
                if (why != null) Fail("Could not reload flight at " + name + ": " + why);
                else AddEvent("reload started " + d.ToString("E4", CultureInfo.InvariantCulture) + " m from " + name + (inside ? ", converted into its frame" : ""));
            }
            finally
            {
                running = false;
            }
        }

        private static Vbid lastReloadStar;
        private static float lastReloadAt = -1000f;

        private void Fail(string why)
        {
            LastError = why;
            retryAt = Time.unscaledTime + 15f;
            AddEvent("failed: " + why);
            Message(why);
            Wake();
        }

        // ------------------------------------------------------------------ the target (F0.9: stock does not keep ours)

        private IEnumerator SetTargetSoon()
        {
            // After the flight is ready and the vessel is placed: a few frames.
            for (int i = 0; i < 10; i++) yield return null;
            Vessel v = FlightGlobals.ActiveVessel;
            FlightRecord r = FlightRecords.For(v);
            if (v == null || r == null) yield break;
            ITargetable t = FlightGlobals.fetch != null ? FlightGlobals.fetch.VesselTarget : null;
            if (t == null || t is StarTarget) FlyThere.SetTarget(v, r.Star, "flight start");
        }

        /// <summary>
        /// Once a second, asleep or not: when the record's star loads or leaves, our target follows (the body, or the empty
        /// point) unless the player has targeted something else, and the guard checks again (the stop radius changes).
        /// </summary>
        private void SlowTick(Vessel v, FlightRecord r)
        {
            nextSlowTick = Time.unscaledTime + 1f;
            bool loaded = StarPlaces.BodyOf(r.Star) != null;
            if (!r.Star.Equals(lastLoadedStar)) lastLoaded = null;
            lastLoadedStar = r.Star;
            bool changed = lastLoaded.HasValue && lastLoaded.Value != loaded;
            lastLoaded = loaded;
            if (!changed) return;
            Wake();
            if (r.Source == FlightRecord.SourceCourse) return; // the player chose no target: none is set for a star on the course
            ITargetable t = FlightGlobals.fetch != null ? FlightGlobals.fetch.VesselTarget : null;
            if (t == null || t is StarTarget) FlyThere.SetTarget(v, r.Star, loaded ? "star loaded" : "star left KSP");
        }

        /// <summary>For the dev routes: forgets the measures (worst share, throttle time, events).</summary>
        internal static void ResetMeasures()
        {
            WorstShare = 0;
            ThrottleSeconds = float.NaN;
            Checks = Sleeps = RateChanges = PreStepChecks = PreStepBeforeClock = PreStepAfterClock = 0;
            Events.Clear();
            TraceLines.Clear();
            LastError = null;
            CourseWatch.ResetMeasures();
            if (Instance == null) return;
            Instance.ThrottleStartedAt = -1;
            Instance.retryAt = 0;
            Instance.Wake();
        }

        internal bool Running => running;

        /// <summary>Dev readouts: real seconds until the next check (0 or less: checking), and the warp index held between checks (-1: none).</summary>
        internal float WakeInSeconds => wakeAt - Time.unscaledTime;
        internal int AllowedIndex => allowedIndex;
    }
}
