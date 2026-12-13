using System;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.Surface.State
{
    /// <summary>
    /// PS-26 (research 30 §5.7, SF-164, SF-169, SF-170): the biosphere tier from strict gates applied in order, a rare roll on
    /// the "life" sub-stream, and the pigment class. Tiers are not nested: L2 is anoxic surface life, L3 the oxygen
    /// biosphere.
    /// <para>Oxygen is explained, never contradicted (§3.1 rule 5): a stored oxygen world is either abiotic (SF-164) or
    /// carries an oxygen biosphere (L3 and up). An oxygen world that no oxygen biosphere could live on (too young, too hot,
    /// a gate fails) is abiotic.</para>
    /// <para>Rates (SQ2: the per-system targets win over the oxygen split): the chances are tuned on the wave-0 census
    /// (<c>GoldenCheck --state-census</c>) to L1 1 in 500, L2 1 in 3,000, L3 1 in 1,000, L4 1 in 7,000 and L5 1 in 25,000
    /// systems. The generator makes about 1 oxygen world per 500 systems, most around M dwarfs, so the abiotic split keeps
    /// the research's shape (M dwarfs about five times as likely abiotic as K and G hosts) at a lower level, and complex
    /// life is weighted toward K and G hosts.</para>
    /// </summary>
    internal static class Life
    {
        /// <summary>Chance of microbial life (L1) on a body whose gates allow it (tuned on the census).</summary>
        public const double MicrobeChance = 0.0056;
        /// <summary>Chance of anoxic surface life (L2) where its gates allow it (tuned on the census).</summary>
        public const double SurfaceLifeChance = 0.0071;
        /// <summary>Of oxygen biospheres old enough, around K and G hosts: chance of complex marine life and low ground cover (L4).</summary>
        public const double ComplexChance = 0.46;
        /// <summary>Of oxygen biospheres old enough, around K and G hosts: chance of forests and reefs (L5).</summary>
        public const double ForestChance = 0.13;
        /// <summary>Complex life (L4, L5) around other hosts, as a fraction of the K and G chance (SQ2: mostly K and G).</summary>
        public const double OtherHostComplexFactor = 0.1;
        /// <summary>The "superhabitable" bonus for K dwarfs at 5-8 Gyr on complex life [X34] (taste).</summary>
        public const double SuperhabitableBonus = 1.5;
        /// <summary>P(abiotic oxygen) at and below 0.3 M☉, and for K and G hosts (research: 0.8-0.9 and 0.1-0.2; SQ2 scale).</summary>
        public const double AbioticLowMass = 0.25, AbioticSunLike = 0.05, AbioticMassive = 0.07;

        /// <summary>Microbes, oxygen, marine complex life and forests appear after these ages × f, Gyr [GK].</summary>
        public const double MicrobeAgeGyr = 0.5, OxygenAgeGyr = 2.0, ComplexAgeGyr = 3.9, ForestAgeGyr = 4.2;
        /// <summary>Surface liquid water for life: 260-350 K, above 0.3 bar on rocky planets.</summary>
        public const double MinLifeK = 260, MaxLifeK = 350, MinLifeKPa = 30;
        /// <summary>Stability: free eccentricity below this.</summary>
        public const double MaxEccentricity = 0.2;
        /// <summary>An orbiting companion closer than this (periastron, AU) counts as close (taste).</summary>
        public const double CloseCompanionAu = 3;

        public static void Compute(BodyInputs i, PlanetState s)
        {
            BodyData b = i.Body;
            StateRolls r = i.Rolls;
            s.LifeAgeFactor = 0.5 * DetMath.Pow(4, r.LifeAgeFactor);   // log-uniform in 0.5-2
            if (!b.HasSolidSurface) return;

            // The gates as if any oxygen were biological; then SF-164 explains the oxygen: abiotic by host mass (long
            // pre-main-sequence water loss below about 0.3 M☉), more likely where oxygenic photosynthesis is light-limited
            // (soft penalty below 3,000 K), and always where no oxygen biosphere could live (too young, or a gate fails).
            LifeTier gate = Gate(i, s);
            if (s.HasOxygen)
            {
                double pAbiotic = AbioticChance(i.Facts.HostMassSolar);
                double light = s.HostTemperatureK < 3000 ? (s.HostTemperatureK / 3000) * (s.HostTemperatureK / 3000) : 1;
                pAbiotic = 1 - (1 - pAbiotic) * light;
                s.OxygenBiosphereAllowed = gate >= LifeTier.L3 && i.System.AgeGyr >= OxygenAgeGyr * s.LifeAgeFactor;
                s.AbioticOxygen = !s.OxygenBiosphereAllowed || r.Abiotic < pAbiotic;
                if (s.AbioticOxygen) gate = LifeTier.L0;
            }

            s.LifeGate = gate;
            double[] p = TierChances(s);
            double u = r.Life, acc = 0;
            LifeTier tier = LifeTier.L0;
            for (int t = (int)LifeTier.L5; t >= (int)LifeTier.L1; t--)
            {
                acc += p[t];
                if (u < acc)
                {
                    tier = (LifeTier)t;
                    break;
                }
            }
            s.Life = tier;
            s.Pigment = tier >= LifeTier.L2 ? PigmentOf(i.System, r) : Pigment.None;
        }

        /// <summary>
        /// The chance of each tier (index 1-5) given the body's gate: what the life roll decides. A biotic oxygen world always
        /// carries an oxygen biosphere; the roll only splits L3, L4 and L5. The census sums these for expected rates.
        /// </summary>
        public static double[] TierChances(PlanetState s)
        {
            var p = new double[6];
            if (s.LifeGate >= LifeTier.L3)
            {
                bool sunLike = s.HostClass == SpectralClass.K || s.HostClass == SpectralClass.G;
                double factor = sunLike ? 1 : OtherHostComplexFactor;
                if (s.HostClass == SpectralClass.K && s.AgeGyr >= 5 && s.AgeGyr <= 8) factor *= SuperhabitableBonus;
                p[5] = s.LifeGate >= LifeTier.L5 ? Math.Min(1, ForestChance * factor) : 0;
                p[4] = s.LifeGate >= LifeTier.L4 ? Math.Min(1 - p[5], ComplexChance * factor) : 0;
                p[3] = 1 - p[5] - p[4];
            }
            else if (s.LifeGate == LifeTier.L2)
            {
                p[2] = SurfaceLifeChance;
                p[1] = MicrobeChance;
            }
            else if (s.LifeGate == LifeTier.L1) p[1] = MicrobeChance;
            return p;
        }

        /// <summary>P(abiotic oxygen) by host mass (SF-164's shape at the SQ2 level): highest below 0.3 M☉, falling to K and G hosts.</summary>
        public static double AbioticChance(double hostMassSolar)
        {
            if (hostMassSolar <= 0.3) return AbioticLowMass;
            if (hostMassSolar <= 0.6) return AbioticLowMass - (AbioticLowMass - AbioticSunLike) * (hostMassSolar - 0.3) / 0.3;
            if (hostMassSolar <= 1.1) return AbioticSunLike;
            return AbioticMassive;
        }
        /// <summary>The highest tier the gates of §5.7 allow, in order: water, energy, age, stability, exclusions, oxygen.</summary>
        private static LifeTier Gate(BodyInputs i, PlanetState s)
        {
            StarSystemData sys = i.System;
            // Energy: no brown-dwarf hosts.
            if (sys.Primary.Kind == StarKind.BrownDwarf || sys.Star.SpectralClass == SpectralClass.BrownDwarf) return LifeTier.L0;
            // Exclusions: magma, carbon theme, Venus-like, steam, collapse worlds (abiotic oxygen: in Compute).
            if (s.MeltDayShare > 0 || s.Regime == TectonicRegime.MagmaSurface || (s.Theme & SystemTheme.CarbonRich) != 0)
                return LifeTier.L0;
            if (s.AirRow == AirRow.A12 || s.AirRow == AirRow.A11 || s.AirRow == AirRow.A4 || s.AirRow == AirRow.A6) return LifeTier.L0;
            // Stability: e < 0.2, not a tidal Venus, no runaway, no close companion star.
            BodyData carrier = i.Parent ?? i.Body;
            if (carrier.Orbit.Eccentricity >= MaxEccentricity || s.TidalVenus || s.PastRunaway) return LifeTier.L0;
            CompanionData? c = sys.Companion;
            if (c != null && (c.Layout == CompanionLayout.Contact || (c.Layout == CompanionLayout.Orbiting && c.Orbit.PeriapsisM / Astro.Units.AU < CloseCompanionAu)))
                return LifeTier.L0;

            double age = sys.AgeGyr, f = s.LifeAgeFactor;
            if (age < MicrobeAgeGyr * f) return LifeTier.L0;

            bool surfaceWater = SurfaceWater(i, s, out bool moonOnly);
            if (!surfaceWater) return s.SubsurfaceOcean ? LifeTier.L1 : LifeTier.L0;
            if (moonOnly || !s.HasOxygen) return LifeTier.L2;
            // Oxygen biospheres (the abiotic case returned above).
            if (age >= ForestAgeGyr * f) return LifeTier.L5;
            if (age >= ComplexAgeGyr * f) return LifeTier.L4;
            return LifeTier.L3;
        }

        /// <summary>
        /// Surface liquid water for life: the Ocean kind (thick-CO2 outer-zone oceans included), a wet rocky planet at 260-350 K
        /// above 0.3 bar, the habitable band of a cold star-locked wet planet, or (L2 only) a temperate moon with air and
        /// painted water.
        /// </summary>
        private static bool SurfaceWater(BodyInputs i, PlanetState s, out bool moonOnly)
        {
            moonOnly = false;
            BodyKind k = i.Body.Kind;
            double t = s.SurfaceTemperatureK;
            if (k == BodyKind.Ocean) return t >= MinLifeK && t <= MaxLifeK;
            bool wet = s.Water == WaterInventory.Wet && s.HasAir;
            if (k == BodyKind.Rocky && wet && s.Liquid == LiquidKind.Water && t >= MinLifeK && t <= MaxLifeK && s.PressureKPa > MinLifeKPa) return true;
            if (k == BodyKind.Rocky && wet && s.Lock == LockKind.Star && t >= 200 && t < MinLifeK && s.PressureKPa > MinLifeKPa) return true;
            if (k == BodyKind.Moon && wet && s.Liquid == LiquidKind.Water && t >= MinLifeK && t <= MaxLifeK)
            {
                moonOnly = true;
                return true;
            }
            return false;
        }

        /// <summary>SF-170: 70 % take their star class's photosynthetic colour, 20 % purple (retinal), 10 % halophile pink-red.</summary>
        private static Pigment PigmentOf(StarSystemData sys, StateRolls r)
        {
            if (r.PigmentClass >= 0.9) return Pigment.PinkRed;
            if (r.PigmentClass >= 0.7) return Pigment.Purple;
            bool second = r.PigmentVariant >= 0.5;
            switch (sys.Star.SpectralClass)
            {
                case SpectralClass.F:
                case SpectralClass.A:
                case SpectralClass.B:
                case SpectralClass.O: return second ? Pigment.OrangeOchre : Pigment.TealGreen;
                case SpectralClass.G: return second ? Pigment.Olive : Pigment.Green;
                case SpectralClass.K: return second ? Pigment.RustRed : Pigment.Olive;
                default: return second ? Pigment.Maroon : Pigment.NearBlack;
            }
        }
    }
}
