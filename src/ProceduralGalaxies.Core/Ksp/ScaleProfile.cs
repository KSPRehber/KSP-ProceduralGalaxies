using System;

namespace ProceduralGalaxies.Core.Ksp
{
    /// <summary>
    /// How real astrophysical values map onto KSP. Defaults follow Squad's own stock scaling
    /// (docs/research/10-astro-generation.md §7): planets ~1/10 real size with real surface gravity,
    /// orbits ×0.0909 (1 AU → 13.6 Gm, Kerbin's orbit), stars ×0.376 radius and GM/113.
    /// Height and pressure of atmospheres are separate knobs, as in Sigma Dimensions.
    /// </summary>
    public sealed class ScaleProfile
    {
        public ScaleProfile(string name, double orbitScale = 0.0909, double planetRadiusScale = 0.1, double starRadiusScale = 0.376,
            double starGmDivisor = 113, double dayLengthMultiplier = 0.25, double atmosphereHeightMultiplier = 0.6,
            double atmospherePressureMultiplier = 1.0)
        {
            if (orbitScale <= 0 || planetRadiusScale <= 0 || starRadiusScale <= 0 || starGmDivisor <= 0 || dayLengthMultiplier <= 0
                || atmosphereHeightMultiplier <= 0 || atmospherePressureMultiplier <= 0)
                throw new ArgumentOutOfRangeException(nameof(name), "Scale factors must be positive.");
            Name = name;
            OrbitScale = orbitScale;
            PlanetRadiusScale = planetRadiusScale;
            StarRadiusScale = starRadiusScale;
            StarGmDivisor = starGmDivisor;
            DayLengthMultiplier = dayLengthMultiplier;
            AtmosphereHeightMultiplier = atmosphereHeightMultiplier;
            AtmospherePressureMultiplier = atmospherePressureMultiplier;
        }

        public string Name { get; }
        /// <summary>Multiplier on planet semi-major axes (real → KSP).</summary>
        public double OrbitScale { get; }
        /// <summary>Multiplier on planet and moon radii. Surface gravity is kept, so density rises by 1/scale.</summary>
        public double PlanetRadiusScale { get; }
        public double StarRadiusScale { get; }
        /// <summary>Real stellar GM is divided by this (Kerbol ≈ Sun / 113).</summary>
        public double StarGmDivisor { get; }
        /// <summary>Multiplier on non-locked rotation periods (Kerbin's 6 h day vs Earth's 24 h → 0.25).</summary>
        public double DayLengthMultiplier { get; }
        /// <summary>Multiplier on the 13.8-scale-height atmosphere depth (0.6 turns Earth's ~117 km into Kerbin-like ~70 km).</summary>
        public double AtmosphereHeightMultiplier { get; }
        public double AtmospherePressureMultiplier { get; }

        public static ScaleProfile Stock { get; } = new ScaleProfile("Stock");

        /// <summary>Common community rescales: radii and orbits ×k, stellar GM raised by k² so planets keep surface gravity.</summary>
        public static ScaleProfile Rescaled(double k) =>
            new ScaleProfile("x" + k.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture),
                orbitScale: 0.0909 * k, planetRadiusScale: Math.Min(1, 0.1 * k), starRadiusScale: Math.Min(1, 0.376 * k),
                starGmDivisor: 113 / (k * k), dayLengthMultiplier: Math.Min(1, 0.25 * Math.Sqrt(k)), atmosphereHeightMultiplier: Math.Min(1, 0.6 * Math.Sqrt(k)));
    }

    /// <summary>
    /// Free slots per archetype in the KSP body pool (docs/p3-plan.md decision 1, research 17). A planet takes a slot of
    /// its archetype: giants a giant slot, Ocean-kind planets an ocean slot (or, when none is left, a solid slot without
    /// their ocean), every other solid planet a solid slot. Moons take moon slots and can belong to any planet.
    /// </summary>
    public sealed class PoolLimits
    {
        public PoolLimits(int maxGiantPlanets = 8, int maxSolidPlanets = 8, int maxOceanPlanets = 2, int maxMoons = 20,
            int maxCompanions = 1, double proxySphereOfInfluenceM = 4e12)
        {
            MaxGiantPlanets = maxGiantPlanets;
            MaxSolidPlanets = maxSolidPlanets;
            MaxOceanPlanets = maxOceanPlanets;
            MaxMoons = maxMoons;
            MaxCompanions = maxCompanions;
            ProxySphereOfInfluenceM = proxySphereOfInfluenceM;
        }

        public int MaxGiantPlanets { get; }
        public int MaxSolidPlanets { get; }
        public int MaxOceanPlanets { get; }
        public int MaxMoons { get; }
        public int MaxCompanions { get; }
        public int MaxPlanets => MaxGiantPlanets + MaxSolidPlanets + MaxOceanPlanets;
        /// <summary>Explicit SOI of the ProxyStar slot (≤ 0.4 × its distance from Kerbol; default for D = 1e13 m).</summary>
        public double ProxySphereOfInfluenceM { get; }

        /// <summary>One group of the pool (layout v2, and each group of v3): 8 giant, 8 solid and 2 ocean planet slots, 20 moon slots, 1 companion.</summary>
        public static PoolLimits Default { get; } = new PoolLimits();
    }
}
