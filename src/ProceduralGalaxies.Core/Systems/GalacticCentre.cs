using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Astro;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;

namespace ProceduralGalaxies.Core.Systems
{
    /// <summary>
    /// The supermassive black hole at the galactic centre (docs/deep-sky-plan.md "Central black hole", DS8, C1, C4, C7).
    /// <para>Not a generated star: like <see cref="Sky.HomeSystem"/> it has a synthetic VBID whose star index no sector
    /// reaches (sectors hold at most <c>GalaxyParameters.MaxStarsPerSector</c> stars), at galactocentric (0, 0, 0), which is
    /// the minimum corner of sector (0, 0, 0). Its values are fixed (C1), so it draws nothing from any hash stream and no
    /// generated output changes. Its name is the galaxy core's seeded name plus " A*", as Sagittarius A* is.</para>
    /// <para>Its system is the black hole and one star, S2, on the real S2's orbit (C4); nothing else (C7).</para>
    /// Pure and thread-safe.
    /// </summary>
    public static class GalacticCentre
    {
        public static readonly SectorCoord Sector = new SectorCoord(0, 0, 0);

        /// <summary>One below <see cref="Sky.HomeSystem.StarIndex"/>; above any generated index.</summary>
        public const int StarIndex = int.MaxValue - 1;

        /// <summary>Sagittarius A*'s mass (GRAVITY Collaboration 2019: 4.152e6 M☉), fixed per C1.</summary>
        public const double MassSolar = 4.15e6;

        /// <summary>
        /// Its explicit sphere of influence in KSP (DS11, flying plan RQ6). The usual 4e12 m leaves no way to miss the
        /// horizon; 5e13 m gives 2 mm/s² at the edge and room for S2's orbit.
        /// </summary>
        public const double SphereOfInfluenceM = 5e13;

        public const string NameSuffix = " A*";

        /// <summary>Age shown for the system; the black hole is as old as the galaxy (display only).</summary>
        public const double AgeGyr = 10;

        /// <summary>S2's orbit (GRAVITY Collaboration 2020): period 16.046 years, eccentricity 0.884649, argument of periapsis 66.25°.</summary>
        public const double S2PeriodYears = 16.046;
        public const double S2Eccentricity = 0.884649;
        public const double S2ArgPeriapsisDeg = 66.25;

        /// <summary>S2: a young B0–2 V star of about 14 M☉ and about 6.6 Myr (Habibi et al. 2017).</summary>
        public const double S2MassSolar = 14;
        public const double S2AgeGyr = 0.0066;

        /// <summary>Speed of light (m/s), for the horizon.</summary>
        public const double SpeedOfLight = 2.99792458e8;

        public static Vbid Id(ulong seed) => new Vbid(seed, Sector, StarIndex);

        /// <summary>The companion's VBID, as the mapper names an orbiting companion (child 99 of the star).</summary>
        public static Vbid S2Id(ulong seed) => Id(seed).Child(99);

        /// <summary>True for the centre or any of its bodies.</summary>
        public static bool IsCentre(Vbid? id) => id != null && id.StarIndex == StarIndex && id.Sector.Equals(Sector);

        public static GalaxyPosition Position() => new GalaxyPosition(Sector, 0, 0, 0);

        public static string Name(RegionMap regions)
        {
            if (regions == null) throw new ArgumentNullException(nameof(regions));
            return regions.CoreName + NameSuffix;
        }

        /// <summary>Schwarzschild radius, 2GM/c² (m): about 1.226e10 m.</summary>
        public static double HorizonRadiusM => 2 * Units.G * MassSolar * Units.SolarMass / (SpeedOfLight * SpeedOfLight);

        /// <summary>The star record lists and details use. Its spectral class is only a placeholder: the badge says "Black hole".</summary>
        public static StarRecord Record(ulong seed) =>
            new StarRecord(Id(seed), 0, 0, 0, (long)(MassSolar * 1_000_000), SpectralClass.O, 0);

        public static StarPhysics BlackHole() =>
            new StarPhysics(StarKind.BlackHole, MassSolar, HorizonRadiusM / Units.SolarRadius, 0, 0);

        /// <summary>S2 from the stellar model: main sequence, about 17 000 L☉, 4.5 R☉, 31 000 K.</summary>
        public static StarPhysics S2() => StellarModel.Evolve(S2MassSolar, S2AgeGyr, 1, 1);

        /// <summary>
        /// S2's orbit in real units. The semi-major axis follows from Kepler's third law with both masses (about 1 020 AU).
        /// It lies in the black hole's equatorial plane (KSP bodies have no tilt, and the black hole's spin axis is not
        /// known); at epoch 0 S2 is at periapsis.
        /// </summary>
        public static OrbitData S2Orbit()
        {
            double period = S2PeriodYears * Units.Year;
            double gm = Units.G * (MassSolar + S2MassSolar) * Units.SolarMass;
            double a = DetMath.Pow(gm * period * period / (4 * DetMath.Pi * DetMath.Pi), 1.0 / 3);
            return new OrbitData(a, S2Eccentricity, 0, 0, S2ArgPeriapsisDeg * DetMath.Pi / 180, 0);
        }

        /// <summary>The centre's system in real units: the black hole and S2, no planets and no belts.</summary>
        public static StarSystemData System(ulong seed, RegionMap regions)
        {
            StarPhysics s2 = S2();
            var (hzIn, hzOut) = StellarModel.HabitableZoneAu(s2.LuminositySolar);
            return new StarSystemData(Record(seed), Name(regions), AgeGyr, 0, BlackHole(),
                new CompanionData(CompanionLayout.Orbiting, s2, S2Orbit()), Array.Empty<BodyData>(), Array.Empty<BeltData>(),
                StellarModel.FrostLineAu(s2.LuminositySolar) * Units.AU, hzIn * Units.AU, hzOut * Units.AU);
        }

        /// <summary><paramref name="basePool"/> with the centre's sphere of influence (DS11).</summary>
        public static PoolLimits Pool(PoolLimits basePool)
        {
            if (basePool == null) throw new ArgumentNullException(nameof(basePool));
            return new PoolLimits(basePool.MaxGiantPlanets, basePool.MaxSolidPlanets, basePool.MaxOceanPlanets, basePool.MaxMoons,
                basePool.MaxCompanions, SphereOfInfluenceM);
        }
    }
}
