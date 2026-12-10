// Orbit math (display and physics), NOT seeded generation. See docs/determinism.md: the generation
// determinism rules do not apply here. Nothing that feeds galaxy generation may use this namespace.
using System;

namespace ProceduralGalaxies.Core.Orbits
{
    /// <summary>
    /// Whether an orbit drawn for a spawned object (Blueshift's space anomalies, R24) can hold it about its host: closed,
    /// and with its periapsis above the host's terrain and atmosphere. Found in game (R36's regressions): Blueshift drew an
    /// anomaly at an 89.5 km semi-major axis about a generated moon 161 km in radius, and stock destroyed it at the next
    /// load ("crashed through terrain").
    /// </summary>
    public static class HostClearance
    {
        /// <summary>
        /// Height kept above the higher of the host's atmosphere top and its highest terrain: 10 km, about the Mun's tallest
        /// peaks, so a periapsis can sit no lower than a low orbit a player would fly there.
        /// </summary>
        public const double MarginM = 10_000;

        public enum Problem
        {
            None,
            NotFinite,
            NotClosed,
            BelowSurface,
        }

        /// <summary>
        /// The lowest periapsis (from the host's centre) allowed: its radius plus the higher of its atmosphere's depth and
        /// its highest terrain above the radius (each 0 when it has none), plus <see cref="MarginM"/>.
        /// </summary>
        public static double LowestPeriapsisM(double radiusM, double atmosphereDepthM, double highestTerrainM)
        {
            double above = Math.Max(Positive(atmosphereDepthM), Positive(highestTerrainM));
            return Positive(radiusM) + above + MarginM;
        }

        /// <summary>
        /// What is wrong with an orbit of <paramref name="semiMajorAxisM"/> and <paramref name="eccentricity"/> about a host
        /// whose lowest allowed periapsis is <paramref name="lowestPeriapsisM"/>; <see cref="Problem.None"/> when nothing.
        /// Hyperbolic and parabolic orbits (e ≥ 1, or a semi-major axis not above 0) are not closed: the object would leave.
        /// </summary>
        public static Problem Check(double semiMajorAxisM, double eccentricity, double lowestPeriapsisM)
        {
            if (!Finite(semiMajorAxisM) || !Finite(eccentricity) || !Finite(lowestPeriapsisM)) return Problem.NotFinite;
            if (eccentricity < 0 || eccentricity >= 1 || semiMajorAxisM <= 0) return Problem.NotClosed;
            return semiMajorAxisM * (1 - eccentricity) < lowestPeriapsisM ? Problem.BelowSurface : Problem.None;
        }

        private static double Positive(double v) => Finite(v) && v > 0 ? v : 0;

        private static bool Finite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);
    }
}
