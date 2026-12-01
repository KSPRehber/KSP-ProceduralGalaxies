using System.Collections.Generic;
using ProceduralGalaxies.Core.Model;

namespace ProceduralGalaxies.Core.Systems
{
    /// <summary>Keplerian elements in real SI units (metres, radians), epoch 0. Frame: the parent's equatorial plane.</summary>
    public sealed class OrbitData
    {
        public OrbitData(double semiMajorAxisM, double eccentricity, double inclinationRad, double ascendingNodeRad, double argPeriapsisRad, double meanAnomalyAtEpochRad)
        {
            SemiMajorAxisM = semiMajorAxisM;
            Eccentricity = eccentricity;
            InclinationRad = inclinationRad;
            AscendingNodeRad = ascendingNodeRad;
            ArgPeriapsisRad = argPeriapsisRad;
            MeanAnomalyAtEpochRad = meanAnomalyAtEpochRad;
        }

        public double SemiMajorAxisM { get; }
        public double Eccentricity { get; }
        public double InclinationRad { get; }
        public double AscendingNodeRad { get; }
        public double ArgPeriapsisRad { get; }
        public double MeanAnomalyAtEpochRad { get; }

        public double PeriapsisM => SemiMajorAxisM * (1 - Eccentricity);
        public double ApoapsisM => SemiMajorAxisM * (1 + Eccentricity);
    }

    public sealed class AtmosphereData
    {
        public AtmosphereData(double surfacePressureKPa, double surfaceTemperatureK, double molarMassKgPerMol, double adiabaticIndex, double scaleHeightM, bool hasOxygen)
        {
            SurfacePressureKPa = surfacePressureKPa;
            SurfaceTemperatureK = surfaceTemperatureK;
            MolarMassKgPerMol = molarMassKgPerMol;
            AdiabaticIndex = adiabaticIndex;
            ScaleHeightM = scaleHeightM;
            HasOxygen = hasOxygen;
        }

        public double SurfacePressureKPa { get; }
        public double SurfaceTemperatureK { get; }
        public double MolarMassKgPerMol { get; }
        public double AdiabaticIndex { get; }
        public double ScaleHeightM { get; }
        public bool HasOxygen { get; }
    }

    public sealed class RingData
    {
        public RingData(double innerRadiusM, double outerRadiusM, ulong colorSeed)
        {
            InnerRadiusM = innerRadiusM;
            OuterRadiusM = outerRadiusM;
            ColorSeed = colorSeed;
        }

        public double InnerRadiusM { get; }
        public double OuterRadiusM { get; }
        public ulong ColorSeed { get; }
    }

    public sealed class BeltData
    {
        public const string InnerName = "Inner belt";
        public const string OuterName = "Outer belt";

        public BeltData(string name, double innerM, double outerM)
        {
            Name = name;
            InnerM = innerM;
            OuterM = outerM;
        }

        public string Name { get; }
        public double InnerM { get; }
        public double OuterM { get; }
    }

    /// <summary>One planet or moon, in real units.</summary>
    public sealed class BodyData
    {
        public BodyData(Vbid id, string catalogName, string? properName, BodyKind kind, double massKg, double radiusM,
            double albedo, double equilibriumTempK, double rotationPeriodS, double axialTiltRad, bool tidallyLocked,
            OrbitData orbit, AtmosphereData? atmosphere, RingData? rings, IReadOnlyList<BodyData> moons)
        {
            Id = id;
            CatalogName = catalogName;
            ProperName = properName;
            Kind = kind;
            MassKg = massKg;
            RadiusM = radiusM;
            Albedo = albedo;
            EquilibriumTempK = equilibriumTempK;
            RotationPeriodS = rotationPeriodS;
            AxialTiltRad = axialTiltRad;
            TidallyLocked = tidallyLocked;
            Orbit = orbit;
            Atmosphere = atmosphere;
            Rings = rings;
            Moons = moons;
        }

        public Vbid Id { get; }
        public string CatalogName { get; }
        public string? ProperName { get; }
        public BodyKind Kind { get; }
        public double MassKg { get; }
        public double RadiusM { get; }
        public double Albedo { get; }
        public double EquilibriumTempK { get; }
        /// <summary>Sidereal rotation period. Equals the orbital period when tidally locked.</summary>
        public double RotationPeriodS { get; }
        public double AxialTiltRad { get; }
        public bool TidallyLocked { get; }
        public OrbitData Orbit { get; }
        public AtmosphereData? Atmosphere { get; }
        public RingData? Rings { get; }
        public IReadOnlyList<BodyData> Moons { get; }

        public bool IsGiant => Kind == BodyKind.GasGiant || Kind == BodyKind.HotJupiter || Kind == BodyKind.IceGiant || Kind == BodyKind.MiniNeptune;
        public bool HasSolidSurface => !IsGiant;
        public string DisplayName => ProperName ?? CatalogName;
    }

    public sealed class CompanionData
    {
        public CompanionData(CompanionLayout layout, StarPhysics physics, OrbitData orbit)
        {
            Layout = layout;
            Physics = physics;
            Orbit = orbit;
        }

        public CompanionLayout Layout { get; }
        public StarPhysics Physics { get; }
        /// <summary>Companion orbit around the primary.</summary>
        public OrbitData Orbit { get; }
    }

    /// <summary>A whole generated star system in real units. Pure data; safe to build on a worker thread.</summary>
    public sealed class StarSystemData
    {
        public StarSystemData(StarRecord star, string? properName, double ageGyr, double metallicityFeH, StarPhysics primary,
            CompanionData? companion, IReadOnlyList<BodyData> planets, IReadOnlyList<BeltData> belts,
            double frostLineM, double habitableInnerM, double habitableOuterM)
        {
            Star = star;
            ProperName = properName;
            AgeGyr = ageGyr;
            MetallicityFeH = metallicityFeH;
            Primary = primary;
            Companion = companion;
            Planets = planets;
            Belts = belts;
            FrostLineM = frostLineM;
            HabitableInnerM = habitableInnerM;
            HabitableOuterM = habitableOuterM;
        }

        public StarRecord Star { get; }
        public string? ProperName { get; }
        public double AgeGyr { get; }
        public double MetallicityFeH { get; }
        public StarPhysics Primary { get; }
        public CompanionData? Companion { get; }
        public IReadOnlyList<BodyData> Planets { get; }
        public IReadOnlyList<BeltData> Belts { get; }
        public double FrostLineM { get; }
        public double HabitableInnerM { get; }
        public double HabitableOuterM { get; }

        public string DisplayName => ProperName ?? Star.CatalogName;
    }
}
