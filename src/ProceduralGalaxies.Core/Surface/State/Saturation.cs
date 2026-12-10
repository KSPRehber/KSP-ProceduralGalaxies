using System;
using ProceduralGalaxies.Core.Astro;
using ProceduralGalaxies.Core.Determinism;

namespace ProceduralGalaxies.Core.Surface.State
{
    /// <summary>
    /// Phase data of the volatiles the state tracks (research 30 §5.2): triple and critical points, and Clausius-Clapeyron
    /// curves 1/T = 1/T_ref − (R/L) ln(P / P_ref) in three pieces that meet: the ice from the triple point down, the liquid
    /// from the triple point to the 1-bar boiling point, and the liquid from there to the critical point, each liquid piece's
    /// heat taken from its two end points so the triple, boiling and critical points are all exact. The curves give the
    /// reference points the research quotes (N2 77 K at 1 bar and 68 K at 0.3 bar; CO2 233 K at 10 bar and 268 K at 30 bar;
    /// water about 455 K at 10 bar and 585 K at 100 bar; N2 about 1 Pa at 37 K, Pluto). Continuous and increasing. Only
    /// <see cref="DetMath"/>.
    /// </summary>
    public static class Saturation
    {
        private readonly struct Species
        {
            public Species(double tripleK, double triplePressureKPa, double liquidRefK, double liquidRefKPa, double solidRefK,
                double solidRefKPa, double sublimationJ, double criticalK, double criticalKPa)
            {
                TripleK = tripleK;
                TriplePressureKPa = triplePressureKPa;
                LiquidRefK = liquidRefK;
                LiquidRefKPa = liquidRefKPa;
                CriticalK = criticalK;
                CriticalKPa = criticalKPa;
                // The lower liquid piece joins the triple point to the boiling point (empty for CO2, whose reference is its
                // triple point), the upper piece the boiling point to the critical point, so both ends are exact.
                LowerVaporisationJ = liquidRefK > tripleK ? Heat(tripleK, triplePressureKPa, liquidRefK, liquidRefKPa) : 0;
                UpperVaporisationJ = Heat(liquidRefK, liquidRefKPa, criticalK, criticalKPa);
                // The ice piece joins its reference point to the triple point (CO2's reference is its 1-bar frost point),
                // or takes the quoted heat of sublimation through the triple point.
                IceSublimationJ = solidRefK < tripleK ? Heat(solidRefK, solidRefKPa, tripleK, triplePressureKPa) : sublimationJ;
            }

            public readonly double TripleK, TriplePressureKPa, LiquidRefK, LiquidRefKPa, CriticalK, CriticalKPa, LowerVaporisationJ,
                UpperVaporisationJ, IceSublimationJ;

            /// <summary>The latent heat of the Clausius-Clapeyron line through two points, J/mol.</summary>
            private static double Heat(double t1, double p1, double t2, double p2) =>
                Units.GasConstant * DetMath.Log(p2 / p1) / (1 / t1 - 1 / t2);
        }

        // Indexed by Volatile: H2O, CO2, CH4, C2H6, NH3, N2, SO2, S. Triple point, 1-bar boiling point (CO2: the triple
        // point), ice reference and heat of sublimation, critical point.
        private static readonly Species[] Data =
        {
            new Species(273.16, 0.6117, 373.15, 101.325, 273.16, 0.6117, 51_060, 647.1, 22_064),
            new Species(216.58, 518.0, 216.58, 518.0, 194.68, 101.325, 26_100, 304.13, 7_377),
            new Species(90.69, 11.70, 111.66, 101.325, 90.69, 11.70, 9_700, 190.56, 4_599),
            new Species(90.37, 0.0011, 184.6, 101.325, 90.37, 0.0011, 20_500, 305.32, 4_872),
            new Species(195.4, 6.06, 239.8, 101.325, 195.4, 6.06, 31_000, 405.4, 11_333),
            new Species(63.15, 12.52, 77.36, 101.325, 63.15, 12.52, 6_900, 126.2, 3_398),
            new Species(197.7, 1.67, 263.1, 101.325, 197.7, 1.67, 33_000, 430.7, 7_884),
            // Sulfur: "triple" is the melting point (vapour about 0.4 Pa there), boiling 718 K at 1 bar.
            new Species(388.36, 0.0004, 717.8, 101.325, 388.36, 0.0004, 95_000, 1_314, 20_700),
        };

        /// <summary>Triple point (melting point for sulfur), K.</summary>
        public static double TripleK(Volatile v) => Data[(int)v].TripleK;

        /// <summary>Pressure at the triple point, kPa.</summary>
        public static double TriplePressureKPa(Volatile v) => Data[(int)v].TriplePressureKPa;

        /// <summary>Critical temperature, K.</summary>
        public static double CriticalK(Volatile v) => Data[(int)v].CriticalK;

        /// <summary>Critical pressure, kPa.</summary>
        public static double CriticalPressureKPa(Volatile v) => Data[(int)v].CriticalKPa;

        /// <summary>
        /// Saturation vapour pressure over the liquid (at or above the triple point) or the ice (below it), kPa. Infinite at or
        /// above the critical temperature: nothing condenses there.
        /// </summary>
        public static double VapourPressureKPa(Volatile v, double temperatureK)
        {
            Species s = Data[(int)v];
            if (temperatureK <= 0) return 0;
            if (temperatureK >= s.CriticalK) return double.PositiveInfinity;
            double refK, refKPa, heat;
            if (temperatureK < s.TripleK) { refK = s.TripleK; refKPa = s.TriplePressureKPa; heat = s.IceSublimationJ; }
            else if (temperatureK < s.LiquidRefK) { refK = s.TripleK; refKPa = s.TriplePressureKPa; heat = s.LowerVaporisationJ; }
            else { refK = s.LiquidRefK; refKPa = s.LiquidRefKPa; heat = s.UpperVaporisationJ; }
            double x = -(heat / Units.GasConstant) * (1 / temperatureK - 1 / refK);
            if (x < -700) return 0;
            return refKPa * DetMath.Exp(x);
        }

        /// <summary>
        /// The temperature at which <paramref name="v"/> condenses at partial pressure <paramref name="pressureKPa"/>, K: the
        /// boiling (or frost) point. At or above the critical pressure it is the critical temperature.
        /// </summary>
        public static double SaturationK(Volatile v, double pressureKPa)
        {
            Species s = Data[(int)v];
            if (pressureKPa <= 0) return 0;
            if (pressureKPa >= s.CriticalKPa) return s.CriticalK;
            double refK, refKPa, heat;
            if (pressureKPa < s.TriplePressureKPa) { refK = s.TripleK; refKPa = s.TriplePressureKPa; heat = s.IceSublimationJ; }
            else if (pressureKPa < s.LiquidRefKPa) { refK = s.TripleK; refKPa = s.TriplePressureKPa; heat = s.LowerVaporisationJ; }
            else { refK = s.LiquidRefK; refKPa = s.LiquidRefKPa; heat = s.UpperVaporisationJ; }
            double inv = 1 / refK - Units.GasConstant / heat * DetMath.Log(pressureKPa / refKPa);
            if (inv <= 0) return s.CriticalK;
            return Math.Min(1 / inv, s.CriticalK);
        }

        /// <summary>Water's boiling point at total pressure <paramref name="pressureKPa"/>, K (research 30 §5.2).</summary>
        public static double WaterBoilingK(double pressureKPa) => SaturationK(Volatile.H2O, pressureKPa);
    }
}
