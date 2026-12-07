using System;

namespace ProceduralGalaxies.Core.MapData
{
    /// <summary>
    /// Magnitudes from luminosity and distance. Pure functions, thread-safe. Display code: Math.* is used.
    /// </summary>
    public static class Photometry
    {
        /// <summary>Absolute bolometric magnitude of the Sun (IAU 2015 B2).</summary>
        public const double SolarAbsoluteBolometric = 4.74;

        /// <summary>Light-years per parsec.</summary>
        public const double LyPerParsec = 3.261563777;

        /// <summary>Distances below this (about 10 km) are clamped so a magnitude never becomes −∞.</summary>
        public const double MinDistanceLy = 1e-12;

        // m = M + 5 log10(d_pc) - 5 = M + 2.5 log10(d_ly^2) - 5 - 5 log10(ly per pc)
        private static readonly double LyModulusOffset = -5 - 5 * Math.Log10(LyPerParsec);

        /// <summary>Absolute bolometric magnitude; +∞ for zero luminosity.</summary>
        public static double AbsoluteBolometricMagnitude(double luminositySolar) =>
            luminositySolar > 0 ? SolarAbsoluteBolometric - 2.5 * Math.Log10(luminositySolar) : double.PositiveInfinity;

        /// <summary>
        /// V-band bolometric correction BC_V(Teff) from Flower (1996) as corrected by Torres (2010, AJ 140, 1158).
        /// Temperatures are clamped to 3000–50 000 K, where the polynomial is still sensible (BC ≈ −5 at 3000 K).
        /// </summary>
        public static double BolometricCorrectionV(double temperatureK)
        {
            if (double.IsNaN(temperatureK)) return 0;
            double lt = Math.Log10(Math.Max(3000, Math.Min(50_000, temperatureK)));
            if (lt < 3.70) return Poly(lt, BcCool);
            if (lt < 3.90) return Poly(lt, BcWarm);
            return Poly(lt, BcHot);
        }

        // Flower (1996) / Torres (2010) BC_V coefficients, lowest order first. Static so a call allocates nothing.
        private static readonly double[] BcCool =
            { -0.190537291496456E+05, 0.155144866764412E+05, -0.421278819301717E+04, 0.381476328422343E+03 };
        private static readonly double[] BcWarm =
            { -0.370510203809015E+05, 0.385672629965804E+05, -0.150651486316025E+05, 0.261724637119416E+04, -0.170623810323864E+03 };
        private static readonly double[] BcHot =
        {
            -0.118115450538963E+06, 0.137145973583929E+06, -0.636233812100225E+05, 0.147412923562646E+05, -0.170587278406872E+04,
            0.788731721804990E+02,
        };

        /// <summary>Absolute visual magnitude M_V = M_bol − BC_V; +∞ for zero luminosity.</summary>
        public static double AbsoluteVisualMagnitude(double luminositySolar, double temperatureK) =>
            AbsoluteBolometricMagnitude(luminositySolar) - BolometricCorrectionV(temperatureK);

        /// <summary>Distance modulus m − M for a distance in light-years.</summary>
        public static double DistanceModulus(double distanceLy)
        {
            double d = Math.Max(MinDistanceLy, distanceLy);
            return 5 * Math.Log10(d) + LyModulusOffset;
        }

        /// <summary>Apparent magnitude from an absolute magnitude and a distance in light-years.</summary>
        public static double ApparentMagnitude(double absoluteMagnitude, double distanceLy) =>
            absoluteMagnitude + DistanceModulus(distanceLy);

        /// <summary>Same as <see cref="ApparentMagnitude"/> but from the squared distance (no square root in hot loops).</summary>
        public static double ApparentMagnitudeFromDistanceSquared(double absoluteMagnitude, double distanceSquaredLy2)
        {
            double d2 = Math.Max(MinDistanceLy * MinDistanceLy, distanceSquaredLy2);
            return absoluteMagnitude + 2.5 * Math.Log10(d2) + LyModulusOffset;
        }

        /// <summary>Largest distance (ly) at which a star of this absolute magnitude is at or brighter than <paramref name="limitingMagnitude"/>.</summary>
        public static double MaxVisibleDistanceLy(double absoluteMagnitude, double limitingMagnitude) =>
            Math.Pow(10, (limitingMagnitude - absoluteMagnitude - LyModulusOffset) / 5);

        /// <summary>Flux ratio of magnitude <paramref name="m"/> relative to magnitude <paramref name="reference"/> (10^(−0.4 Δm)).</summary>
        public static double FluxRatio(double m, double reference) => Math.Pow(10, -0.4 * (m - reference));

        private static double Poly(double x, double[] c)
        {
            double r = 0;
            for (int i = c.Length - 1; i >= 0; i--) r = r * x + c[i];
            return r;
        }
    }
}
