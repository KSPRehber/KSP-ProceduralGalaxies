// Interstellar travel rules and display math (docs/research/09-interstellar-handoff.md §4-7). This is physics and
// UI math, NOT seeded generation: Math.* is used freely, and nothing here may feed galaxy generation.
using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Ksp;

namespace ProceduralGalaxies.Core.Travel
{
    /// <summary>How the traveller gets from one system to the next. Both share one swap service (research 09 §4).</summary>
    public enum TravelMode
    {
        /// <summary>Option B: fly out past the exit radius, then skip UT by distance / cruise speed.</summary>
        Cruise,
        /// <summary>Option C: jump from anywhere the gate allows, with a small fixed UT advance.</summary>
        Jump,
    }

    /// <summary>
    /// Every knob of interstellar travel. The defaults are the recommended values of docs/p4-plan.md's owner tables (O1-O10),
    /// accepted by the owner on 2026-12-07 ("go with the defaults") for now; the owner may tune them later. Immutable;
    /// invalid values throw in the constructor. Use <see cref="Validate"/> to check the radii against the pool layout.
    /// </summary>
    public sealed class TravelSettings
    {
        /// <summary>Speed of light (m/s), used for cruise speed given as a fraction of c.</summary>
        public const double SpeedOfLight = 299_792_458.0;

        /// <summary>
        /// Hard UT ceiling (s). Research 26: nothing in stock breaks below it; the 1× clock already runs 0.098 % fast from
        /// 2.75e11 s (2.3 % from 4.4e12 s) and stops at 2.81e14 s, confirmed in game (T1).
        /// </summary>
        public const double KspUniversalTimeLimitS = 1e12;

        /// <summary>One KSP day (6 h).</summary>
        public const double KspDayS = 6 * 3600;

        /// <summary>One KSP year (426 KSP days).</summary>
        public const double KspYearS = 426 * KspDayS;

        /// <summary>Below this the arrival state would be near-zero velocity, which gives NaN stock orbits (research 09 §11.6).</summary>
        public const double MinimumExcessSpeedMps = 50;

        public TravelSettings(
            double cruiseSpeedFractionOfC = 0.15,
            double jumpDurationS = KspDayS,
            double jumpMaxRangeLy = double.PositiveInfinity,
            double departureDeltaVCostMps = 0,
            double arrivalDeltaVCostMps = 0,
            double arrivalExcessSpeedMps = 5_000,
            double interstellarDistanceScale = 1.0,
            double exitRadiusM = 1e12,
            double entryRadiusM = 2e11,
            double entrySoiMarginFraction = 0.1,
            double minPeriapsisStarRadii = 10,
            double preferredPeriapsisM = KspMapper.ReferenceDistanceM,
            double maxTripDurationS = 1e10,
            double maxUniversalTimeS = KspUniversalTimeLimitS,
            double nearbyVesselRangeM = 2_500,
            bool cruiseFromEscapeOrbit = true,
            double arrivalClearanceS = 30 * KspDayS,
            double arrivalClearanceMarginFraction = 0.2)
        {
            Require(cruiseSpeedFractionOfC > 0 && cruiseSpeedFractionOfC < 1, nameof(cruiseSpeedFractionOfC), "must be in (0, 1)");
            Require(jumpDurationS >= 0 && !double.IsInfinity(jumpDurationS), nameof(jumpDurationS), "must be finite and >= 0");
            Require(jumpMaxRangeLy > 0, nameof(jumpMaxRangeLy), "must be > 0");
            Require(departureDeltaVCostMps >= 0 && !double.IsInfinity(departureDeltaVCostMps), nameof(departureDeltaVCostMps), "must be finite and >= 0");
            Require(arrivalDeltaVCostMps >= 0 && !double.IsInfinity(arrivalDeltaVCostMps), nameof(arrivalDeltaVCostMps), "must be finite and >= 0");
            Require(arrivalExcessSpeedMps >= MinimumExcessSpeedMps && arrivalExcessSpeedMps < SpeedOfLight, nameof(arrivalExcessSpeedMps),
                "must be in [" + MinimumExcessSpeedMps + ", c)");
            Require(interstellarDistanceScale > 0 && !double.IsInfinity(interstellarDistanceScale), nameof(interstellarDistanceScale), "must be finite and > 0");
            Require(exitRadiusM > 0 && !double.IsInfinity(exitRadiusM), nameof(exitRadiusM), "must be finite and > 0");
            Require(entryRadiusM > 0 && !double.IsInfinity(entryRadiusM), nameof(entryRadiusM), "must be finite and > 0");
            Require(entrySoiMarginFraction >= 0 && entrySoiMarginFraction < 1, nameof(entrySoiMarginFraction), "must be in [0, 1)");
            Require(minPeriapsisStarRadii >= 1 && !double.IsInfinity(minPeriapsisStarRadii), nameof(minPeriapsisStarRadii), "must be finite and >= 1");
            Require(preferredPeriapsisM > 0 && preferredPeriapsisM < entryRadiusM, nameof(preferredPeriapsisM), "must be in (0, entry radius)");
            Require(maxTripDurationS > 0, nameof(maxTripDurationS), "must be > 0");
            Require(maxUniversalTimeS > 0 && maxUniversalTimeS <= KspUniversalTimeLimitS, nameof(maxUniversalTimeS), "must be in (0, 1e12]");
            Require(nearbyVesselRangeM >= 0, nameof(nearbyVesselRangeM), "must be >= 0");
            Require(arrivalClearanceS >= 0 && !double.IsInfinity(arrivalClearanceS), nameof(arrivalClearanceS), "must be finite and >= 0");
            Require(arrivalClearanceMarginFraction >= 0 && !double.IsInfinity(arrivalClearanceMarginFraction), nameof(arrivalClearanceMarginFraction),
                "must be finite and >= 0");

            CruiseSpeedFractionOfC = cruiseSpeedFractionOfC;
            JumpDurationS = jumpDurationS;
            JumpMaxRangeLy = jumpMaxRangeLy;
            DepartureDeltaVCostMps = departureDeltaVCostMps;
            ArrivalDeltaVCostMps = arrivalDeltaVCostMps;
            ArrivalExcessSpeedMps = arrivalExcessSpeedMps;
            InterstellarDistanceScale = interstellarDistanceScale;
            ExitRadiusM = exitRadiusM;
            EntryRadiusM = entryRadiusM;
            EntrySoiMarginFraction = entrySoiMarginFraction;
            MinPeriapsisStarRadii = minPeriapsisStarRadii;
            PreferredPeriapsisM = preferredPeriapsisM;
            MaxTripDurationS = maxTripDurationS;
            MaxUniversalTimeS = maxUniversalTimeS;
            NearbyVesselRangeM = nearbyVesselRangeM;
            CruiseFromEscapeOrbit = cruiseFromEscapeOrbit;
            ArrivalClearanceS = arrivalClearanceS;
            ArrivalClearanceMarginFraction = arrivalClearanceMarginFraction;
        }

        /// <summary>The defaults (the recommended values, owner 2026-12-07).</summary>
        public static TravelSettings Default { get; } = new TravelSettings();

        /// <summary>
        /// A copy with the given values changed and every other kept (dev routes and tests: exit-rule variants, a short trip
        /// limit, another cruise speed). Validated like the constructor.
        /// </summary>
        public TravelSettings With(double? cruiseSpeedFractionOfC = null, double? exitRadiusM = null, bool? cruiseFromEscapeOrbit = null,
            double? maxTripDurationS = null, double? maxUniversalTimeS = null) =>
            new TravelSettings(cruiseSpeedFractionOfC ?? CruiseSpeedFractionOfC, JumpDurationS, JumpMaxRangeLy, DepartureDeltaVCostMps,
                ArrivalDeltaVCostMps, ArrivalExcessSpeedMps, InterstellarDistanceScale, exitRadiusM ?? ExitRadiusM, EntryRadiusM,
                EntrySoiMarginFraction, MinPeriapsisStarRadii, PreferredPeriapsisM, maxTripDurationS ?? MaxTripDurationS,
                maxUniversalTimeS ?? MaxUniversalTimeS, NearbyVesselRangeM, cruiseFromEscapeOrbit ?? CruiseFromEscapeOrbit, ArrivalClearanceS,
                ArrivalClearanceMarginFraction);

        /// <summary>Cruise speed as a fraction of c (O1: 0.15 c, about 22.9 KSP years per light-year).</summary>
        public double CruiseSpeedFractionOfC { get; }

        /// <summary>Cruise speed (m/s).</summary>
        public double CruiseSpeedMps => CruiseSpeedFractionOfC * SpeedOfLight;

        /// <summary>UT advanced by a jump (s), whatever the distance (O2: one KSP day).</summary>
        public double JumpDurationS { get; }

        /// <summary>Longest allowed jump (ly) (O3: unlimited).</summary>
        public double JumpMaxRangeLy { get; }

        /// <summary>ΔV the trip costs at departure (m/s), both modes (O4: none; a cost would need a rule for paying it).</summary>
        public double DepartureDeltaVCostMps { get; }

        /// <summary>ΔV the trip costs at arrival (m/s), both modes (O5: none; the capture burn is real physics).</summary>
        public double ArrivalDeltaVCostMps { get; }

        /// <summary>
        /// Hyperbolic excess speed v∞ of the arrival hyperbola (m/s), i.e. the arrival ΔV model's speed relative to the
        /// target star (O6: 5 km/s).
        /// </summary>
        public double ArrivalExcessSpeedMps { get; }

        /// <summary>
        /// Multiplier on real light-years for travel time (e.g. 0.01 for a Galaxies-Unbound-style 1/100 scale).
        /// Display distances stay real (O7: 1, real distances).
        /// </summary>
        public double InterstellarDistanceScale { get; }

        /// <summary>
        /// R_exit (m): distance from the current star beyond which a cruise may start. Must be inside the ProxyStar SOI. With
        /// <see cref="CruiseFromEscapeOrbit"/>, a cruise may also start inside it on an escape orbit.
        /// </summary>
        public double ExitRadiusM { get; }

        /// <summary>R_entry (m): distance from the target star where the traveller is re-inserted (research 09: 1e11-1e12 m; O10: 2e11 m, a coast
        /// to periapsis of about 3 KSP years from 5 km/s instead of 9; the arrival clearance check keeps it clear of planets).</summary>
        public double EntryRadiusM { get; }

        /// <summary>Exit and entry radii must stay below (1 − margin) × the star's SOI.</summary>
        public double EntrySoiMarginFraction { get; }

        /// <summary>Minimum entry periapsis margin: the arrival periapsis is at least this many target-star radii.</summary>
        public double MinPeriapsisStarRadii { get; }

        /// <summary>Arrival periapsis when nothing better is known (m); default Kerbin's orbit radius. Clamped into the planet zone.</summary>
        public double PreferredPeriapsisM { get; }

        /// <summary>Longest UT skip one trip may take (s) (O8: 1e10 s, about 1 090 KSP years, so one trip uses at most 1 % of the UT budget).</summary>
        public double MaxTripDurationS { get; }

        /// <summary>Arrival UT must not exceed this (s); at most <see cref="KspUniversalTimeLimitS"/>.</summary>
        public double MaxUniversalTimeS { get; }

        /// <summary>Range for the "no other loaded vessels" check (m); stock orbit unload range is 2.5 km (research 09 §10).</summary>
        public double NearbyVesselRangeM { get; }

        /// <summary>
        /// The cruise exit rule (O9, owner answer 2026-12-04): a cruise may begin anywhere on an escape orbit from the star,
        /// and the coast out to <see cref="ExitRadiusM"/> (<see cref="ExitDetector"/>'s <c>TimeToExitS</c>) is added to the
        /// trip time. Beyond the exit radius a cruise may begin whatever the orbit. When false, only the exit radius counts.
        /// </summary>
        public bool CruiseFromEscapeOrbit { get; }

        /// <summary>
        /// How long after entry the arrival path must stay clear of every planet, moon and companion sphere of influence (s;
        /// docs/p4-plan.md problem 5). The check stops at periapsis if that comes sooner. Placeholder: 30 KSP days (about
        /// 3.5 Gm of path at the placeholder entry radius and v∞).
        /// </summary>
        public double ArrivalClearanceS { get; }

        /// <summary>Room kept around each sphere of influence by the clearance check, as a fraction of its radius.</summary>
        public double ArrivalClearanceMarginFraction { get; }

        /// <summary>
        /// Checks the radii against the pool layout: R_exit and R_entry must sit inside the ProxyStar SOI with margin,
        /// otherwise a vessel at the exit radius would already belong to Kerbol. Returns problems (empty when fine).
        /// </summary>
        public IReadOnlyList<string> Validate(PoolLimits pool)
        {
            if (pool == null) throw new ArgumentNullException(nameof(pool));
            var issues = new List<string>();
            double limit = (1 - EntrySoiMarginFraction) * pool.ProxySphereOfInfluenceM;
            if (ExitRadiusM >= limit)
                issues.Add("Exit radius " + TravelFormat.Distance(ExitRadiusM) + " is not inside the ProxyStar SOI with margin (" +
                           TravelFormat.Distance(limit) + ").");
            if (EntryRadiusM >= limit)
                issues.Add("Entry radius " + TravelFormat.Distance(EntryRadiusM) + " is not inside the ProxyStar SOI with margin (" +
                           TravelFormat.Distance(limit) + ").");
            if (PreferredPeriapsisM >= EntryRadiusM)
                issues.Add("Preferred periapsis must be below the entry radius.");
            return issues;
        }

        private static void Require(bool ok, string name, string what)
        {
            if (!ok) throw new ArgumentOutOfRangeException(name, name + " " + what + ".");
        }
    }
}
