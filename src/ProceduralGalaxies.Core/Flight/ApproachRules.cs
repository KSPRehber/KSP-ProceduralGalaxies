using System;
using System.Collections.Generic;

namespace ProceduralGalaxies.Core.Flight
{
    /// <summary>What the approach guard should do this frame (docs/flying-plan.md FD7, FD12, FD22).</summary>
    public enum ThrottleAction
    {
        /// <summary>Keep or set the warp rate at <see cref="ThrottleDecision.RateIndex"/>.</summary>
        Warp,

        /// <summary>Even 1× would step more than a tenth of what is left: drop the drive out now.</summary>
        DropOut,

        /// <summary>Inside the approach radius: drop out and load the star.</summary>
        Arrived,
    }

    /// <summary>The guard's choice for one frame.</summary>
    public readonly struct ThrottleDecision
    {
        public ThrottleDecision(ThrottleAction action, int rateIndex, double rate)
        {
            Action = action;
            RateIndex = rateIndex;
            Rate = rate;
        }

        public ThrottleAction Action { get; }

        /// <summary>Index into the warp rates (0 = 1×); -1 for <see cref="ThrottleAction.DropOut"/> and <see cref="ThrottleAction.Arrived"/>.</summary>
        public int RateIndex { get; }

        /// <summary>The warp rate to use (1 when dropping out).</summary>
        public double Rate { get; }
    }

    /// <summary>
    /// Approach rules for a ship flying at drive speed to a star's position (FD7, FD22). At 30 c a ship covers 9e9 m/s; at
    /// 100 000× and a 0.02 s frame that is 1.8e13 m per frame, four SOIs. Stock's own slow-down before an SOI does not fire
    /// on these near-straight paths, so the guard keeps every frame's step under a tenth of the distance left to the
    /// approach radius: <c>rate · v · Δt ≤ (d − r_approach) / 10</c>. Pure.
    /// </summary>
    public static class ApproachRules
    {
        /// <summary>Stock's rails warp rates (TimeWarp's default <c>warpRates</c>).</summary>
        public static readonly IReadOnlyList<double> StockWarpRates = new double[] { 1, 5, 10, 50, 100, 1000, 10000, 100000 };

        /// <summary>The physics frame at every warp rate, seconds of game time per rate unit (stock's fixed step).</summary>
        public const double FrameSeconds = 0.02;

        /// <summary>The step bound: a frame may cover at most this share of what is left (FD22).</summary>
        public const double StepShare = 0.1;

        /// <summary>
        /// The warp rate index to judge a step by: the listed rate at <paramref name="index"/> when it is at or above the rate
        /// in effect, else the lowest listed rate at or above it (the top rate when none is). Stock lowers warp with a
        /// one-second glide (its "orbit event imminent" drop), during which the index already names the lower rate while the
        /// ship still moves at up to the higher one. The list may be in any order (BetterTimeWarp's sets: its "Slow-Mo"
        /// physics set is 1, 0.5, 0.25, 0.1). A rate in effect above every listed rate (a set switched to a slower one
        /// while warping: stock keeps the old rate until the next key) yields the top index; judge by the rate itself then.
        /// </summary>
        public static int EffectiveRateIndex(int index, double rateInEffect, IReadOnlyList<double> warpRates)
        {
            if (warpRates == null) throw new ArgumentNullException(nameof(warpRates));
            if (warpRates.Count == 0) return 0;
            int k = Math.Max(0, Math.Min(index, warpRates.Count - 1));
            double floor = rateInEffect * 0.999;
            if (warpRates[k] >= floor) return k;
            int best = -1;
            for (int i = 0; i < warpRates.Count; i++)
                if (warpRates[i] >= floor && (best < 0 || warpRates[i] < warpRates[best])) best = i;
            return best >= 0 ? best : TopIndex(warpRates);
        }

        /// <summary>The index of the highest listed rate (the last of equal ones). BetterTimeWarp's sets need not ascend.</summary>
        public static int TopIndex(IReadOnlyList<double> warpRates)
        {
            if (warpRates == null) throw new ArgumentNullException(nameof(warpRates));
            int best = 0;
            for (int i = 1; i < warpRates.Count; i++)
                if (warpRates[i] >= warpRates[best]) best = i;
            return best;
        }

        /// <summary>The highest listed rate (1 for an empty list).</summary>
        public static double TopRate(IReadOnlyList<double> warpRates) =>
            warpRates == null || warpRates.Count == 0 ? 1 : warpRates[TopIndex(warpRates)];

        /// <summary>
        /// The index of the highest listed rate at or below <paramref name="rate"/> (the last of equal ones), or -1 when every
        /// listed rate is above it. In any order.
        /// </summary>
        public static int IndexAtMost(IReadOnlyList<double> warpRates, double rate)
        {
            if (warpRates == null) throw new ArgumentNullException(nameof(warpRates));
            int best = -1;
            for (int i = 0; i < warpRates.Count; i++)
                if (warpRates[i] <= rate && (best < 0 || warpRates[i] >= warpRates[best])) best = i;
            return best;
        }

        /// <summary>
        /// The index of 1× (the lowest listed rate at or above 1; stock and BetterTimeWarp always list 1× first). The guard
        /// drops to it at a stop, and only from above it: a slow-motion rate (below 1×) is left alone.
        /// </summary>
        public static int NormalIndex(IReadOnlyList<double> warpRates)
        {
            if (warpRates == null) throw new ArgumentNullException(nameof(warpRates));
            int best = -1;
            for (int i = 0; i < warpRates.Count; i++)
                if (warpRates[i] >= 0.999 && (best < 0 || warpRates[i] < warpRates[best])) best = i;
            return best >= 0 ? best : 0;
        }

        /// <summary>FD7: the approach radius for a star with SOI <paramref name="sphereOfInfluenceM"/> (10 SOIs: 4e13 m for 4e12 m).</summary>
        public static double ApproachRadiusM(double sphereOfInfluenceM)
        {
            if (!(sphereOfInfluenceM > 0)) throw new ArgumentOutOfRangeException(nameof(sphereOfInfluenceM));
            return FlightConstants.ApproachSoiMultiple * sphereOfInfluenceM;
        }

        /// <summary>
        /// The highest warp rate whose step this frame stays under a tenth of the distance left to the approach radius (the
        /// list in any order; rates below 1× are never picked).
        /// <paramref name="distanceM"/> is the ship's distance to the star's position, <paramref name="speedMps"/> its speed
        /// (towards the star or not: the bound uses the full speed).
        /// </summary>
        public static ThrottleDecision Throttle(double distanceM, double approachRadiusM, double speedMps,
            IReadOnlyList<double>? warpRates = null, double frameSeconds = FrameSeconds)
        {
            IReadOnlyList<double> rates = warpRates ?? StockWarpRates;
            if (rates.Count == 0) throw new ArgumentException("No warp rates.", nameof(warpRates));
            if (!(frameSeconds > 0)) throw new ArgumentOutOfRangeException(nameof(frameSeconds));
            if (double.IsNaN(distanceM) || double.IsNaN(speedMps)) return new ThrottleDecision(ThrottleAction.DropOut, -1, 1);
            double left = distanceM - approachRadiusM;
            if (left <= 0) return new ThrottleDecision(ThrottleAction.Arrived, -1, 1);
            double speed = Math.Abs(speedMps);
            double maxStep = StepShare * left;
            // The highest rate within the bound, wherever it is listed; rates below 1x (slow motion) are never chosen: the
            // guard does not slow time below normal, it stops at 1x.
            int best = -1;
            for (int i = 0; i < rates.Count; i++)
            {
                double r = rates[i];
                if (!(r >= 0.999) || r * speed * frameSeconds > maxStep) continue;
                if (best < 0 || r >= rates[best]) best = i;
            }
            return best >= 0 ? new ThrottleDecision(ThrottleAction.Warp, best, rates[best]) : new ThrottleDecision(ThrottleAction.DropOut, -1, 1);
        }
    }

    /// <summary>Drive arithmetic: arrival times and the drop-out point (FD12). Pure.</summary>
    public static class DriveMath
    {
        /// <summary>Game seconds to cover <paramref name="distanceM"/> at <paramref name="speedFractionOfC"/> × c.</summary>
        public static double ArrivalSeconds(double distanceM, double speedFractionOfC)
        {
            if (!(speedFractionOfC > 0)) throw new ArgumentOutOfRangeException(nameof(speedFractionOfC));
            return Math.Max(0, distanceM) / (speedFractionOfC * FlightConstants.SpeedOfLight);
        }

        /// <summary>Real seconds for <paramref name="gameSeconds"/> at a steady warp rate.</summary>
        public static double RealSeconds(double gameSeconds, double warpRate)
        {
            if (!(warpRate >= 1)) throw new ArgumentOutOfRangeException(nameof(warpRate));
            return gameSeconds / warpRate;
        }

        /// <summary>
        /// Where a ship flying straight from <paramref name="shipM"/> to <paramref name="starM"/> reaches
        /// <paramref name="stopRadiusM"/> from the star (the approach radius, or the SOI edge, FD12). If the ship is already
        /// inside that radius, its own position.
        /// </summary>
        public static Orbits.Double3 DropOutPoint(Orbits.Double3 shipM, Orbits.Double3 starM, double stopRadiusM)
        {
            Orbits.Double3 toShip = shipM - starM;
            double d = toShip.Length;
            if (d <= stopRadiusM || d == 0) return shipM;
            return starM + toShip * (stopRadiusM / d);
        }

        /// <summary>Distance left to fly before the drop-out point (0 when inside the stop radius).</summary>
        public static double DistanceToDropOutM(Orbits.Double3 shipM, Orbits.Double3 starM, double stopRadiusM) =>
            Math.Max(0, Orbits.Double3.Distance(shipM, starM) - stopRadiusM);

        /// <summary>Game seconds to the drop-out point at <paramref name="speedFractionOfC"/> × c.</summary>
        public static double SecondsToDropOut(Orbits.Double3 shipM, Orbits.Double3 starM, double stopRadiusM, double speedFractionOfC) =>
            ArrivalSeconds(DistanceToDropOutM(shipM, starM, stopRadiusM), speedFractionOfC);

        /// <summary>
        /// R41: real seconds to fly <paramref name="toStopM"/> to the guard's stop (the approach radius, or the SOI edge) at a
        /// steady <paramref name="speedMps"/> under time warp at <paramref name="warpRate"/>, the guard's slow-down near the
        /// stop included: FD22 keeps each physics step under a tenth of what is left, so the rate steps down the listed rates
        /// (<paramref name="warpRates"/>, any order; those above the rate in effect and below 1× are never used) to 1×, and the
        /// guard stops the ship when even 1× would step too far. Each rate's share is counted whole, so a 100 ly leg costs as
        /// little as a short one. A physics step is <paramref name="frameSeconds"/> of game time per rate unit and
        /// <paramref name="realFrameSeconds"/> of real time (KSP's 50 steps a second). Infinity when the ship does not move.
        /// The same steps as <see cref="SimulateApproach"/> from the rate in effect, without stepping each one.
        /// </summary>
        public static double RealSecondsToStop(double toStopM, double speedMps, double warpRate, IReadOnlyList<double>? warpRates = null,
            double frameSeconds = ApproachRules.FrameSeconds, double realFrameSeconds = ApproachRules.FrameSeconds)
        {
            if (double.IsNaN(toStopM) || double.IsNaN(speedMps)) return double.NaN;
            if (toStopM <= 0) return 0;
            double v = Math.Abs(speedMps);
            if (!(v > 0)) return double.PositiveInfinity;
            if (!(frameSeconds > 0)) throw new ArgumentOutOfRangeException(nameof(frameSeconds));
            double top = warpRate >= 1 && !double.IsInfinity(warpRate) ? warpRate : 1;
            // The tiers: the rate in effect (listed or not: a set switched while warping), then the listed rates below it.
            var tiers = new List<double> { top };
            foreach (double r in warpRates ?? ApproachRules.StockWarpRates)
                if (r >= 0.999 && r < top * (1 - 1e-9) && !tiers.Contains(r)) tiers.Add(r);
            if (!tiers.Contains(1)) tiers.Add(1);
            tiers.Sort((a, b) => b.CompareTo(a));
            double left = toStopM, real = 0;
            foreach (double r in tiers)
            {
                double step = r * v * frameSeconds;
                double floor = step / ApproachRules.StepShare; // the rate is allowed while a step is at most a tenth of what is left
                if (!(left >= floor)) continue;
                double n = Math.Floor((left - floor) / step) + 1;
                left -= n * step;
                real += n * realFrameSeconds;
            }
            return real;
        }

        /// <summary>
        /// R41: the part of <see cref="RealSecondsToStop"/> the guard's slow-down adds to the plain cruise at the rate in effect
        /// (<paramref name="toStopM"/> over speed times rate), never negative. About 1.8 s a tenfold step of the rates from the
        /// rate in effect to 1× (BetterTimeWarp's Hyper Warp: 10 to 12 s), less on a leg shorter than the slow-down's reach.
        /// </summary>
        public static double SlowDownSeconds(double toStopM, double speedMps, double warpRate, IReadOnlyList<double>? warpRates = null,
            double frameSeconds = ApproachRules.FrameSeconds, double realFrameSeconds = ApproachRules.FrameSeconds)
        {
            double total = RealSecondsToStop(toStopM, speedMps, warpRate, warpRates, frameSeconds, realFrameSeconds);
            if (double.IsNaN(total) || double.IsInfinity(total)) return total;
            double rate = warpRate >= 1 && !double.IsInfinity(warpRate) ? warpRate : 1;
            double plain = toStopM / (Math.Abs(speedMps) * rate) * (realFrameSeconds / frameSeconds);
            return Math.Max(0, total - plain);
        }

        /// <summary>
        /// Real seconds the approach guard's throttle costs from <paramref name="distanceM"/> down to the approach radius at
        /// a steady drive speed, starting at the highest allowed rate (a frame is <paramref name="realFrameSeconds"/> of real
        /// time), and the distance left when it stops (DropOut or Arrived). For the plan's numbers and the tests.
        /// </summary>
        public static (double realSeconds, int frames, double stoppedAtM, ThrottleAction how) SimulateApproach(
            double distanceM, double approachRadiusM, double speedMps, IReadOnlyList<double>? warpRates = null,
            double frameSeconds = ApproachRules.FrameSeconds, double realFrameSeconds = ApproachRules.FrameSeconds, int maxFrames = 10_000_000)
        {
            double d = distanceM;
            for (int frame = 0; frame < maxFrames; frame++)
            {
                ThrottleDecision t = ApproachRules.Throttle(d, approachRadiusM, speedMps, warpRates, frameSeconds);
                if (t.Action != ThrottleAction.Warp) return (frame * realFrameSeconds, frame, d, t.Action);
                d -= t.Rate * speedMps * frameSeconds;
            }
            return (maxFrames * realFrameSeconds, maxFrames, d, ThrottleAction.Warp);
        }
    }
}
