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
        /// The warp rate index to judge a step by: the lowest listed rate at or above the rate in effect, never below
        /// <paramref name="index"/>. Stock lowers warp with a one-second glide (its "orbit event imminent" drop), during
        /// which the index already names the lower rate while the ship still moves at up to the higher one.
        /// </summary>
        public static int EffectiveRateIndex(int index, double rateInEffect, IReadOnlyList<double> warpRates)
        {
            if (warpRates == null) throw new ArgumentNullException(nameof(warpRates));
            if (warpRates.Count == 0) return 0;
            int k = Math.Max(0, Math.Min(index, warpRates.Count - 1));
            while (k < warpRates.Count - 1 && warpRates[k] < rateInEffect * 0.999) k++;
            return k;
        }

        /// <summary>FD7: the approach radius for a star with SOI <paramref name="sphereOfInfluenceM"/> (10 SOIs: 4e13 m for 4e12 m).</summary>
        public static double ApproachRadiusM(double sphereOfInfluenceM)
        {
            if (!(sphereOfInfluenceM > 0)) throw new ArgumentOutOfRangeException(nameof(sphereOfInfluenceM));
            return FlightConstants.ApproachSoiMultiple * sphereOfInfluenceM;
        }

        /// <summary>
        /// The highest warp rate whose step this frame stays under a tenth of the distance left to the approach radius.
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
            for (int i = rates.Count - 1; i >= 0; i--)
            {
                if (rates[i] * speed * frameSeconds <= maxStep) return new ThrottleDecision(ThrottleAction.Warp, i, rates[i]);
            }
            return new ThrottleDecision(ThrottleAction.DropOut, -1, 1);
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
