using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.Astro
{
    /// <summary>
    /// Stellar structure from mass and age. Uses the textbook fallback relations from
    /// docs/research/10-astro-generation.md §3.3 (Eker et al. 2018 coefficients are not extracted yet).
    /// All math goes through <see cref="DetMath"/>.
    /// </summary>
    public static class StellarModel
    {
        /// <summary>Main-sequence luminosity in solar units.</summary>
        public static double MainSequenceLuminosity(double massSolar)
        {
            double m = massSolar;
            if (m < 0.43) return 0.23 * DetMath.Pow(m, 2.3);
            if (m < 2) return DetMath.Pow(m, 4);
            if (m < 55) return 1.4 * DetMath.Pow(m, 3.5);
            return 32000 * m;
        }

        /// <summary>Main-sequence radius in solar units.</summary>
        public static double MainSequenceRadius(double massSolar) =>
            massSolar < 1 ? DetMath.Pow(massSolar, 0.8) : DetMath.Pow(massSolar, 0.57);

        /// <summary>Main-sequence lifetime in Gyr (10 Gyr · M^-2.5).</summary>
        public static double MainSequenceLifetimeGyr(double massSolar) => 10 * DetMath.Pow(massSolar, -2.5);

        /// <summary>Effective temperature from Stefan-Boltzmann, Teff = 5772 K · (L / R²)^(1/4).</summary>
        public static double Temperature(double luminositySolar, double radiusSolar) =>
            Units.SolarTeff * DetMath.Sqrt(DetMath.Sqrt(luminositySolar / (radiusSolar * radiusSolar)));

        /// <summary>
        /// Evolves a star of initial mass to the given age. Remnant thresholds (white dwarf below 8 M☉,
        /// neutron star 8–20 M☉, black hole above) are textbook values, marked UNVERIFIED in the research.
        /// </summary>
        public static StarPhysics Evolve(double initialMassSolar, double ageGyr, double giantRadiusFactor, double giantLuminosityFactor)
        {
            StarKind kind = EvolveValues(initialMassSolar, ageGyr, giantRadiusFactor, giantLuminosityFactor,
                out double massSolar, out double radiusSolar, out double luminositySolar, out double temperatureK);
            return new StarPhysics(kind, massSolar, radiusSolar, luminositySolar, temperatureK);
        }

        /// <summary>
        /// <see cref="Evolve(double, double, double, double)"/> without allocating a <see cref="StarPhysics"/>, for code
        /// that evolves every star of a sector (the map's photometry). Same arithmetic, so the same values.
        /// </summary>
        internal static StarKind EvolveValues(double initialMassSolar, double ageGyr, double giantRadiusFactor, double giantLuminosityFactor,
            out double massSolar, out double radiusSolar, out double luminositySolar, out double temperatureK)
        {
            double m = initialMassSolar;
            if (m < 0.08)
            {
                // Brown dwarf: no hydrogen fusion; dim, Jupiter-sized, cooling with age.
                double r = 0.1;
                double l = 1e-5 * DetMath.Pow(m / 0.05, 2.6) / DetMath.Sqrt(1 + ageGyr);
                return Result(StarKind.BrownDwarf, m, r, l, Temperature(l, r), out massSolar, out radiusSolar, out luminositySolar, out temperatureK);
            }

            double tMs = MainSequenceLifetimeGyr(m);
            if (ageGyr <= 0.95 * tMs)
            {
                double l = MainSequenceLuminosity(m) * (1 + 0.4 * ageGyr / tMs);
                double r = MainSequenceRadius(m);
                return Result(StarKind.MainSequence, m, r, l, Temperature(l, r), out massSolar, out radiusSolar, out luminositySolar, out temperatureK);
            }

            if (ageGyr <= tMs)
            {
                // Short giant phase: rare by number but bright.
                double r = MainSequenceRadius(m) * giantRadiusFactor;
                double l = MainSequenceLuminosity(m) * giantLuminosityFactor;
                return Result(StarKind.Giant, m, r, l, Temperature(l, r), out massSolar, out radiusSolar, out luminositySolar, out temperatureK);
            }

            double cooling = ageGyr - tMs;
            if (m < 8)
            {
                double wdMass = 0.55 + 0.08 * m;               // initial-final mass relation, rough
                double r = 0.0125;                             // ~ Earth-sized
                double l = 0.01 / (1 + 10 * cooling);          // cools over Gyr
                return Result(StarKind.WhiteDwarf, wdMass, r, l, Temperature(l, r), out massSolar, out radiusSolar, out luminositySolar, out temperatureK);
            }
            if (m < 20)
            {
                const double rNs = 1.6e-5;                     // ~11 km
                const double lNs = 1e-6;
                return Result(StarKind.NeutronStar, 1.4, rNs, lNs, Temperature(lNs, rNs), out massSolar, out radiusSolar, out luminositySolar, out temperatureK);
            }
            double bhMass = 0.3 * m;
            double schwarzschild = 2 * Units.G * bhMass * Units.SolarMass / (2.99792458e8 * 2.99792458e8) / Units.SolarRadius;
            return Result(StarKind.BlackHole, bhMass, schwarzschild, 0, 0, out massSolar, out radiusSolar, out luminositySolar, out temperatureK);
        }

        private static StarKind Result(StarKind kind, double m, double r, double l, double t,
            out double massSolar, out double radiusSolar, out double luminositySolar, out double temperatureK)
        {
            massSolar = m;
            radiusSolar = r;
            luminositySolar = l;
            temperatureK = t;
            return kind;
        }

        /// <summary>Frost line, a_snow ≈ 2.7 AU · sqrt(L/L☉) (Hayashi 1981).</summary>
        public static double FrostLineAu(double luminositySolar) => 2.7 * DetMath.Sqrt(luminositySolar);

        /// <summary>Approximate habitable zone [inner, outer] in AU from flux limits 1.1 and 0.36 S⊕ (Kopparapu bounds, without the Teff correction).</summary>
        public static (double inner, double outer) HabitableZoneAu(double luminositySolar) =>
            (DetMath.Sqrt(luminositySolar / 1.107), DetMath.Sqrt(luminositySolar / 0.356));
    }
}
