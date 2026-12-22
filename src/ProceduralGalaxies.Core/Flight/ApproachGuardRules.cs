using System;
using System.Collections.Generic;

namespace ProceduralGalaxies.Core.Flight
{
    /// <summary>What the approach guard does for the active ship this physics step (docs/flying-plan.md step 4).</summary>
    public enum GuardStage
    {
        /// <summary>Nothing to guard: no data, or a loaded star approached without a drive (stock flies the SOI entry).</summary>
        Idle,

        /// <summary>The ship is far enough that the current warp rate is safe: nothing changes.</summary>
        Watching,

        /// <summary>The warp rate must come down to <see cref="GuardDecision.SetRateIndex"/> (FD22).</summary>
        Throttling,

        /// <summary>
        /// The ship reached the star's approach radius while the root is anchored elsewhere: 1×, drive off, load the star if it is
        /// not loaded, and move the root to it by reload (FD7, FD17).
        /// </summary>
        LoadStar,

        /// <summary>A drive brought the ship to a loaded star's SOI edge: 1×, drive off; stock takes the SOI entry (FD12).</summary>
        StopAtSoi,

        /// <summary>
        /// The drive was stopped at this star's SOI edge once already and is on again: the player flies it in at 1× (step 5;
        /// a drive that moves the ship by position crosses the edge as stock's own SOI change, one frame at a time). Warp
        /// stays at 1× until the ship is in; the drive is left alone.
        /// </summary>
        FlyingIn,

        /// <summary>The ship is already inside the star's SOI while orbiting the root: its orbit goes to the star's frame.</summary>
        Overshoot,

        /// <summary>The ship is in the star's system: the flight record is done.</summary>
        Arrived,
    }

    /// <summary>One physics step's inputs: where the ship is against its recorded star, and the warp it runs at.</summary>
    public readonly struct GuardInput
    {
        public GuardInput(double distanceM, double speedMps, bool starLoaded, bool inStarSystem, double sphereOfInfluenceM, bool driveEngaged,
            int currentRateIndex, IReadOnlyList<double>? warpRates = null, double frameSeconds = ApproachRules.FrameSeconds, bool rootOnStar = true,
            bool soiStopDone = false, double dropOutMarginM = 0, double rateInEffect = double.NaN)
        {
            SoiStopDone = soiStopDone;
            DropOutMarginM = dropOutMarginM;
            DistanceM = distanceM;
            SpeedMps = speedMps;
            StarLoaded = starLoaded;
            RootOnStar = rootOnStar;
            InStarSystem = inStarSystem;
            SphereOfInfluenceM = sphereOfInfluenceM;
            DriveEngaged = driveEngaged;
            CurrentRateIndex = currentRateIndex;
            WarpRates = warpRates ?? ApproachRules.StockWarpRates;
            FrameSeconds = frameSeconds;
            double listed = WarpRates.Count > 0 ? WarpRates[Math.Max(0, Math.Min(currentRateIndex, WarpRates.Count - 1))] : 1;
            RateInEffect = double.IsNaN(rateInEffect) || double.IsInfinity(rateInEffect) ? listed : Math.Max(listed, rateInEffect);
        }

        /// <summary>From the ship to the star's centre (its real position, loaded or not), metres.</summary>
        public double DistanceM { get; }

        /// <summary>The ship's speed relative to the star (a drive's speed when one is engaged), m/s.</summary>
        public double SpeedMps { get; }

        /// <summary>The star is a body in KSP now.</summary>
        public bool StarLoaded { get; }

        /// <summary>
        /// The root is anchored on the star (or close enough that its positions are exact). A loaded star the root is not on
        /// is approached as an unloaded one: at the approach radius the root moves to it by reload.
        /// </summary>
        public bool RootOnStar { get; }

        /// <summary>The star is loaded and the root is on it: the ship flies to the SOI edge (FD12).</summary>
        public bool StarReady => StarLoaded && RootOnStar;

        /// <summary>The ship's main body is the star or one of its planets.</summary>
        public bool InStarSystem { get; }

        public double SphereOfInfluenceM { get; }

        /// <summary>A warp drive is engaged on the ship (step 5's adapters; a dev drive until then).</summary>
        public bool DriveEngaged { get; }

        /// <summary>
        /// The guard already stopped a drive at this star's SOI edge on this approach (FD12 stops it once): a drive engaged
        /// again there is the player flying in (<see cref="GuardStage.FlyingIn"/>), not a new stop.
        /// </summary>
        public bool SoiStopDone { get; }

        /// <summary>
        /// How far short of the approach radius a drive that dropped out by itself still counts as there (R18): Blueshift
        /// leaves warp when time warp reaches 1×, about a second at its speed before the guard's stop. 0 when no drive was
        /// throttled down for this approach. Capped by <see cref="ApproachGuardRules.DropOutMarginCapShare"/>.
        /// </summary>
        public double DropOutMarginM { get; }

        /// <summary>The warp rate in use, as an index into <see cref="WarpRates"/>.</summary>
        public int CurrentRateIndex { get; }

        public IReadOnlyList<double> WarpRates { get; }

        /// <summary>
        /// The rate to judge this step by: the listed rate at <see cref="CurrentRateIndex"/>, or the rate in effect when that is
        /// higher (a glide, or a BetterTimeWarp set switched to a slower one while warping: stock keeps the old rate under the
        /// same index until the next key).
        /// </summary>
        public double RateInEffect { get; }

        /// <summary>Game seconds per rate unit covered by one guard check (one physics step: 0.02 s).</summary>
        public double FrameSeconds { get; }
    }

    /// <summary>The guard's choice for one physics step.</summary>
    public readonly struct GuardDecision
    {
        public GuardDecision(GuardStage stage, int setRateIndex, bool disengage, bool load, bool convert, double stopRadiusM, double leftM, double allowedRate)
        {
            Stage = stage;
            SetRateIndex = setRateIndex;
            Disengage = disengage;
            Load = load;
            Convert = convert;
            StopRadiusM = stopRadiusM;
            LeftM = leftM;
            AllowedRate = allowedRate;
        }

        public GuardStage Stage { get; }

        /// <summary>The warp rate index to set now (instantly), or -1 to leave warp alone.</summary>
        public int SetRateIndex { get; }

        /// <summary>Disengage the drive now (FD12, FD13).</summary>
        public bool Disengage { get; }

        /// <summary>Load the star now (in flight), then move the root by reload (FD7, FD17).</summary>
        public bool Load { get; }

        /// <summary>Write the ship's orbit in the star's frame (at the reload).</summary>
        public bool Convert { get; }

        /// <summary>Where the guard stops the ship: the approach radius (unloaded), the SOI (loaded, drive on); NaN for none.</summary>
        public double StopRadiusM { get; }

        /// <summary>Distance left to <see cref="StopRadiusM"/>; NaN when there is no stop.</summary>
        public double LeftM { get; }

        /// <summary>The highest warp rate the throttle allows now (1 at a stop); NaN when there is no stop.</summary>
        public double AllowedRate { get; }

        public override string ToString() => Stage + (SetRateIndex >= 0 ? " rate#" + SetRateIndex : "") + (Disengage ? " disengage" : "") +
                                             (Load ? " load" : "") + (Convert ? " convert" : "");
    }

    /// <summary>
    /// The approach guard's rules (docs/flying-plan.md FD7, FD9, FD12, FD22, step 4), for the active ship and the star its
    /// flight record names. Pure; the plugin's <c>ApproachGuard</c> feeds it once per physics step and acts on the answer.
    /// <list type="bullet">
    /// <item><b>Unloaded star, or a loaded one the root is not on:</b> the throttle keeps each step under a tenth of what is
    /// left to the approach radius (10 SOIs); there, or when even 1× would step too far, the ship drops to 1×, the drive
    /// disengages, the star loads if it is not loaded, and the root moves to it by reload (FD7, FD17).</item>
    /// <item><b>Loaded star with the root on it, drive engaged:</b> the throttle stops the ship at the SOI edge, where the drive
    /// disengages (FD12); stock then flies the SOI entry with whatever velocity the ship has of its own.</item>
    /// <item><b>Loaded star with the root on it, no drive:</b> nothing: stock's own SOI handling works at ordinary speeds.</item>
    /// <item><b>Overshoot:</b> the ship orbits the root but is inside the star's SOI (it was there when the star appeared): its
    /// orbit is converted to the star's frame. For a loaded star the ship must be clearly inside
    /// (<see cref="OvershootShare"/>), so stock's own SOI change, which lands on the step it computed, is not raced.</item>
    /// </list>
    /// </summary>
    public static class ApproachGuardRules
    {
        /// <summary>A loaded star's overshoot needs the ship this share of the SOI inside the edge.</summary>
        public const double OvershootShare = 0.02;

        /// <summary>The guard sleeps for at most this share of the time the ship needs to reach its watch radius at top warp.</summary>
        public const double SleepShare = 0.5;

        /// <summary>
        /// Where the guard stops the ship: the approach radius unless the star is ready (loaded, the root on it); for a ready
        /// star the SOI with a drive, NaN (no stop) without.
        /// </summary>
        public static double StopRadiusM(bool starReady, bool driveEngaged, double sphereOfInfluenceM)
        {
            if (!starReady) return ApproachRules.ApproachRadiusM(sphereOfInfluenceM);
            return driveEngaged ? sphereOfInfluenceM : double.NaN;
        }

        public static GuardDecision Decide(GuardInput i)
        {
            if (i.InStarSystem) return new GuardDecision(GuardStage.Arrived, -1, false, false, false, double.NaN, double.NaN, double.NaN);
            if (double.IsNaN(i.DistanceM) || double.IsNaN(i.SpeedMps) || !(i.SphereOfInfluenceM > 0))
                return new GuardDecision(GuardStage.Idle, -1, false, false, false, double.NaN, double.NaN, double.NaN);
            double soi = i.SphereOfInfluenceM;
            double stop = StopRadiusM(i.StarReady, i.DriveEngaged, soi);
            double left = double.IsNaN(stop) ? double.NaN : i.DistanceM - stop;
            bool inside = i.StarLoaded ? i.DistanceM < soi * (1 - OvershootShare) : i.DistanceM <= soi;
            if (inside)
                return new GuardDecision(GuardStage.Overshoot, Drop(i), i.DriveEngaged, !i.StarLoaded, true, stop, left, 1);
            if (double.IsNaN(stop)) return new GuardDecision(GuardStage.Idle, -1, false, false, false, stop, left, double.NaN);
            // A drive that dropped out by itself just short of the approach radius (R18): load as if the ship were there.
            if (!i.StarReady && left > 0 && left <= DropOutMarginM(i.DropOutMarginM, stop, soi))
                return new GuardDecision(GuardStage.LoadStar, Drop(i), i.DriveEngaged, !i.StarLoaded, false, stop, left, 1);
            ThrottleDecision t = ApproachRules.Throttle(i.DistanceM, stop, i.SpeedMps, i.WarpRates, i.FrameSeconds);
            if (t.Action != ThrottleAction.Warp)
            {
                // Stopped here once already, and the player engaged the drive again: fly in at 1×, the drive left on.
                if (i.StarReady && i.SoiStopDone)
                    return new GuardDecision(GuardStage.FlyingIn, Drop(i), false, false, false, stop, left, 1);
                // At the stop, or so close that even 1× would step past a tenth of what is left: stop here.
                GuardStage stage = i.StarReady ? GuardStage.StopAtSoi : GuardStage.LoadStar;
                return new GuardDecision(stage, Drop(i), i.DriveEngaged, !i.StarLoaded, false, stop, left, 1);
            }
            if (i.RateInEffect > t.Rate * (1 + 1e-6))
                return new GuardDecision(GuardStage.Throttling, t.RateIndex, false, false, false, stop, left, t.Rate);
            return new GuardDecision(GuardStage.Watching, -1, false, false, false, stop, left, t.Rate);
        }

        /// <summary>To 1× when warping above it; a slow-motion rate (below 1×, BetterTimeWarp's "Slow-Mo") is left alone.</summary>
        private static int Drop(GuardInput i) => i.RateInEffect > 1.001 ? ApproachRules.NormalIndex(i.WarpRates) : -1;

        /// <summary>
        /// While the guard sleeps it holds no limit, and the sleep was computed for the top rate listed then. A rate in effect
        /// above that top (a BetterTimeWarp set switched to a faster one and a warp key, or physics warp left for rails warp)
        /// must wake it at once: Hyper Warp's 10,000,000× covers about 4.8 ly in its one-second glide at 30 c.
        /// </summary>
        public static bool WakeForRate(double rateInEffect, double sleptForTopRate) =>
            !double.IsNaN(rateInEffect) && (double.IsNaN(sleptForTopRate) || rateInEffect > sleptForTopRate * 1.001);

        /// <summary>
        /// The speed rise <see cref="RecheckBeforeStep"/> lets pass without a new decision: a step at the old rate then covers at
        /// most this share more than the throttle allowed (0.101 of what is left instead of 0.1).
        /// </summary>
        public const double RecheckRise = 0.01;

        /// <summary>
        /// R40: whether the guard must decide again before the next physics step advances the clock. Its last decision (the
        /// warp limit, or a sleep) holds for the speed it was made at; a drive whose speed is raised between two physics steps
        /// (a button's handler, in Update) would otherwise make one whole step at the new speed under the rate chosen for the
        /// old one, which passes a star for a raise above about ten times at the worst moment, at any rate set. Checked in
        /// KSP's earliest physics stage, before the clock advances: with the decision taken again at the speed the ship has
        /// then, every step is judged at the speed it is flown at. <paramref name="judgedSpeedMps"/> is the speed of the last
        /// decision (NaN for none: nothing to protect). A fall needs nothing: the old limit is stricter than the new one.
        /// </summary>
        public static bool RecheckBeforeStep(double speedNowMps, double judgedSpeedMps)
        {
            if (double.IsNaN(speedNowMps) || double.IsNaN(judgedSpeedMps)) return false;
            return Math.Abs(speedNowMps) > Math.Abs(judgedSpeedMps) * (1 + RecheckRise);
        }

        /// <summary>Real seconds at 1× a drive may stop short of the approach radius and still count as there (R18).</summary>
        public const double DropOutSeconds = 3;

        /// <summary>The drop-out margin never reaches more than this share of the way from the approach radius to the SOI.</summary>
        public const double DropOutMarginCapShare = 0.5;

        /// <summary>The margin for a drive that was moving at <paramref name="driveSpeedMps"/> when the guard brought warp to 1×.</summary>
        public static double DropOutMarginFor(double driveSpeedMps) =>
            double.IsNaN(driveSpeedMps) || driveSpeedMps <= 0 || double.IsInfinity(driveSpeedMps) ? 0 : driveSpeedMps * DropOutSeconds;

        /// <summary>The margin in effect: never negative, never more than half the way from the approach radius to the SOI.</summary>
        public static double DropOutMarginM(double marginM, double stopRadiusM, double sphereOfInfluenceM)
        {
            if (!(marginM > 0) || double.IsNaN(stopRadiusM)) return 0;
            return Math.Min(marginM, Math.Max(0, (stopRadiusM - sphereOfInfluenceM) * DropOutMarginCapShare));
        }

        /// <summary>
        /// Real seconds the guard may skip its checks (FD22's budget: nothing per frame when no star is near). At the top warp
        /// rate the ship covers <c>v · rate</c> metres per real second; the throttle first lowers the top rate at
        /// <c>stop + 10 · v · rate · Δt</c>. The guard sleeps <see cref="SleepShare"/> of the time to that radius, and not
        /// at all inside it. Infinity when the ship does not move; 0 when it should check every step.
        /// </summary>
        public static double SleepSeconds(double distanceM, double stopRadiusM, double speedMps, double topRate,
            double frameSeconds = ApproachRules.FrameSeconds)
        {
            if (double.IsNaN(distanceM) || double.IsNaN(stopRadiusM) || double.IsNaN(speedMps) || !(topRate >= 1)) return 0;
            double v = Math.Abs(speedMps);
            if (v == 0) return double.PositiveInfinity;
            double watch = WatchRadiusM(stopRadiusM, v, topRate, frameSeconds);
            if (distanceM <= watch) return 0;
            return SleepShare * (distanceM - watch) / (v * topRate);
        }

        /// <summary>The distance inside which the top warp rate's step is more than a tenth of what is left.</summary>
        public static double WatchRadiusM(double stopRadiusM, double speedMps, double topRate, double frameSeconds = ApproachRules.FrameSeconds) =>
            stopRadiusM + Math.Abs(speedMps) * topRate * frameSeconds / ApproachRules.StepShare;
    }

    /// <summary>
    /// FD18 in flight: when a ship in deep space should be re-anchored (the root moved to it by a reload). Positions about the
    /// root coarsen with distance (2 m at 1e16 m), which a lone ship does not notice but two ships close together do. Pure.
    /// </summary>
    public static class ReanchorRules
    {
        /// <summary>
        /// "Re-anchor here" is offered when the active ship orbits the root (the gap) and is farther from it than
        /// <see cref="FlightConstants.DeepSpaceReanchorM"/>.
        /// </summary>
        public static bool Offer(bool inGap, double fromRootM) => inGap && fromRootM > FlightConstants.DeepSpaceReanchorM;

        /// <summary>
        /// The automatic re-anchor: before a docking port undocks, or once another vessel (not debris) is loaded near the
        /// active one, while the active ship is where <see cref="Offer"/> holds.
        /// </summary>
        public static bool Auto(bool inGap, double fromRootM, int otherVesselsLoaded) => Offer(inGap, fromRootM) && otherVesselsLoaded > 0;

        /// <summary>The double step of a position this far from the root, metres (what a re-anchor wins back).</summary>
        public static double StepAtM(double fromRootM)
        {
            if (!(fromRootM > 0) || double.IsInfinity(fromRootM)) return 0;
            long bits = BitConverter.DoubleToInt64Bits(fromRootM);
            return BitConverter.Int64BitsToDouble(bits + 1) - fromRootM;
        }
    }
}
