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

    /// <summary>Size of the KSP body pool a system must fit into (docs/research/00-SUMMARY.md §4).</summary>
    public sealed class PoolLimits
    {
        public PoolLimits(int maxPlanets = 12, int maxMoons = 30, int maxMoonsPerPlanet = 8, double proxySphereOfInfluenceM = 4e12)
        {
            MaxPlanets = maxPlanets;
            MaxMoons = maxMoons;
            MaxMoonsPerPlanet = maxMoonsPerPlanet;
            ProxySphereOfInfluenceM = proxySphereOfInfluenceM;
        }

        public int MaxPlanets { get; }
        public int MaxMoons { get; }
        public int MaxMoonsPerPlanet { get; }
        /// <summary>Explicit SOI of the ProxyStar slot (≤ 0.4 × its distance from Kerbol; default for D = 1e13 m).</summary>
        public double ProxySphereOfInfluenceM { get; }

        public static PoolLimits Default { get; } = new PoolLimits();
    }
}
