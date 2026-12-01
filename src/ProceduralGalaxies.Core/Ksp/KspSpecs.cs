using System.Collections.Generic;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.Ksp
{
    public enum KspBodyRole
    {
        Star,
        CompanionStar,
        Planet,
        Moon,
    }

    /// <summary>
    /// Orbit in the units KSP's <c>Orbit(inc, e, sma, lan, argPe, mEp, t, body)</c> constructor takes:
    /// inclination, LAN and argument of periapsis in degrees, mean anomaly at epoch in radians, epoch in seconds.
    /// (Constructor mapping is UNVERIFIED in research 10 §8; check against the decompiled game in M1.)
    /// </summary>
    public sealed class KspOrbitSpec
    {
        public KspOrbitSpec(double semiMajorAxisM, double eccentricity, double inclinationDeg, double ascendingNodeDeg,
            double argPeriapsisDeg, double meanAnomalyAtEpochRad, double periodS)
        {
            SemiMajorAxisM = semiMajorAxisM;
            Eccentricity = eccentricity;
            InclinationDeg = inclinationDeg;
            AscendingNodeDeg = ascendingNodeDeg;
            ArgPeriapsisDeg = argPeriapsisDeg;
            MeanAnomalyAtEpochRad = meanAnomalyAtEpochRad;
            PeriodS = periodS;
        }

        public double SemiMajorAxisM { get; }
        public double Eccentricity { get; }
        public double InclinationDeg { get; }
        public double AscendingNodeDeg { get; }
        public double ArgPeriapsisDeg { get; }
        public double MeanAnomalyAtEpochRad { get; }
        public double EpochS => 0;
        public double PeriodS { get; }
        public double PeriapsisM => SemiMajorAxisM * (1 - Eccentricity);
        public double ApoapsisM => SemiMajorAxisM * (1 + Eccentricity);
    }

    /// <summary>A FloatCurve key (KSP's <c>FloatCurve.Add(time, value, inTangent, outTangent)</c>).</summary>
    public readonly struct CurveKey
    {
        public CurveKey(double time, double value, double inTangent, double outTangent)
        {
            Time = time;
            Value = value;
            InTangent = inTangent;
            OutTangent = outTangent;
        }

        public double Time { get; }
        public double Value { get; }
        public double InTangent { get; }
        public double OutTangent { get; }
    }

    public sealed class KspAtmosphereSpec
    {
        public KspAtmosphereSpec(double depthM, double pressureSeaLevelKPa, double temperatureSeaLevelK, double molarMass,
            double adiabaticIndex, bool containsOxygen, IReadOnlyList<CurveKey> pressureCurve, IReadOnlyList<CurveKey> temperatureCurve)
        {
            DepthM = depthM;
            PressureSeaLevelKPa = pressureSeaLevelKPa;
            TemperatureSeaLevelK = temperatureSeaLevelK;
            MolarMass = molarMass;
            AdiabaticIndex = adiabaticIndex;
            ContainsOxygen = containsOxygen;
            PressureCurve = pressureCurve;
            TemperatureCurve = temperatureCurve;
        }

        public double DepthM { get; }
        public double PressureSeaLevelKPa { get; }
        public double TemperatureSeaLevelK { get; }
        public double MolarMass { get; }
        public double AdiabaticIndex { get; }
        public bool ContainsOxygen { get; }
        /// <summary>Altitude (m) → pressure (kPa); reaches 0 with zero slope at <see cref="DepthM"/>.</summary>
        public IReadOnlyList<CurveKey> PressureCurve { get; }
        /// <summary>Altitude (m) → temperature (K).</summary>
        public IReadOnlyList<CurveKey> TemperatureCurve { get; }
    }

    /// <summary>Everything the main thread needs to re-skin one pool slot. All values in KSP units.</summary>
    /// <summary>What the terrain and map-view textures of a solid body are built from (see <c>TerrainModel</c>).</summary>
    public sealed class KspSurfaceSpec
    {
        public KspSurfaceSpec(Terrain.TerrainStyle style, double albedo, double temperatureK, bool hasOxygen, bool hasAir)
        {
            Style = style;
            Albedo = albedo;
            TemperatureK = temperatureK;
            HasOxygen = hasOxygen;
            HasAir = hasAir;
        }

        public Terrain.TerrainStyle Style { get; }
        public double Albedo { get; }
        /// <summary>Surface temperature (atmosphere sea level, or equilibrium when airless), kelvin. Sets ice caps and lava glow.</summary>
        public double TemperatureK { get; }
        public bool HasOxygen { get; }
        /// <summary>An atmosphere thick enough to move frost to the poles (5 kPa or more).</summary>
        public bool HasAir { get; }
    }

    public sealed class KspBodySpec
    {
        /// <summary>Normally built by <see cref="KspMapper"/>; public so the plugin can rebuild stored specs from a save.</summary>
        public KspBodySpec(Vbid id, Vbid? parent, KspBodyRole role, string displayName, BodyKind? bodyKind, bool hasSolidSurface,
            double radiusM, double gravParameter, double rotationPeriodS, bool tidallyLocked, double axialTiltDeg, KspOrbitSpec? orbit,
            double sphereOfInfluenceM, double hillSphereM, KspAtmosphereSpec? atmosphere, double[] timeWarpAltitudeLimits,
            double inverseRotThresholdAltitudeM, double flyingAltitudeThresholdM, double spaceAltitudeThresholdM, KspStarSpec? star,
            KspSurfaceSpec? surface = null)
        {
            Surface = surface;
            Id = id;
            Parent = parent;
            Role = role;
            DisplayName = displayName;
            BodyKind = bodyKind;
            HasSolidSurface = hasSolidSurface;
            RadiusM = radiusM;
            GravParameter = gravParameter;
            RotationPeriodS = rotationPeriodS;
            TidallyLocked = tidallyLocked;
            AxialTiltDeg = axialTiltDeg;
            Orbit = orbit;
            SphereOfInfluenceM = sphereOfInfluenceM;
            HillSphereM = hillSphereM;
            Atmosphere = atmosphere;
            TimeWarpAltitudeLimits = timeWarpAltitudeLimits;
            InverseRotThresholdAltitudeM = inverseRotThresholdAltitudeM;
            FlyingAltitudeThresholdM = flyingAltitudeThresholdM;
            SpaceAltitudeThresholdM = spaceAltitudeThresholdM;
            Star = star;
        }

        public Vbid Id { get; }
        public Vbid? Parent { get; }
        public KspBodyRole Role { get; }
        public string DisplayName { get; }
        public BodyKind? BodyKind { get; }
        public bool IsStar => Role == KspBodyRole.Star || Role == KspBodyRole.CompanionStar;
        public bool HasSolidSurface { get; }
        public double RadiusM { get; }
        /// <summary>Authoritative. Mass = GM / G and GeeASL = GM / (R² g0) follow from it.</summary>
        public double GravParameter { get; }
        public double MassKg => GravParameter / Astro.Units.G;
        public double GeeAsl => GravParameter / (RadiusM * RadiusM * Astro.Units.G0);
        public double RotationPeriodS { get; }
        public bool TidallyLocked { get; }
        public double AxialTiltDeg { get; }
        /// <summary>Null for the ProxyStar (its orbit around Kerbol is set by the pool layout, not the system).</summary>
        public KspOrbitSpec? Orbit { get; }
        public double SphereOfInfluenceM { get; }
        public double HillSphereM { get; }
        public KspAtmosphereSpec? Atmosphere { get; }
        /// <summary>Eight ascending values for <c>CelestialBody.timeWarpAltitudeLimits</c>.</summary>
        public double[] TimeWarpAltitudeLimits { get; }
        public double InverseRotThresholdAltitudeM { get; }
        public double FlyingAltitudeThresholdM { get; }
        public double SpaceAltitudeThresholdM { get; }
        public KspStarSpec? Star { get; }
        /// <summary>Terrain inputs for solid planets and moons; null for stars and giants.</summary>
        public KspSurfaceSpec? Surface { get; }
    }

    public sealed class KspStarSpec
    {
        public KspStarSpec(double temperatureK, double luminosityW, double fluxAtReferenceWm2, StarKind kind)
        {
            TemperatureK = temperatureK;
            LuminosityW = luminosityW;
            FluxAtReferenceWm2 = fluxAtReferenceWm2;
            Kind = kind;
        }

        public double TemperatureK { get; }
        /// <summary>KSP-scale luminosity (real L × orbitScale², so flux at scaled distances equals real flux at real distances).</summary>
        public double LuminosityW { get; }
        /// <summary>
        /// Flux in W/m² at the fixed reference distance <see cref="KspMapper.ReferenceDistanceM"/> (Kerbin's orbit), for
        /// display. Never below 1e-13. Not for <c>PhysicsGlobals.SolarLuminosityAtHome</c>: stock solar panels divide by
        /// that, so a per-star value would cancel luminosity out (research 12, 13). The game uses
        /// <see cref="LuminosityW"/> as <c>PhysicsGlobals.solarLuminosity</c> instead (docs/m2-plan.md §3).
        /// </summary>
        public double FluxAtReferenceWm2 { get; }
        public StarKind Kind { get; }
    }

    public enum IssueSeverity
    {
        /// <summary>A value was adjusted to fit KSP.</summary>
        Adjusted,
        /// <summary>Something was left out (pool full, no room in SOI...).</summary>
        Dropped,
    }

    public sealed class MaterializeIssue
    {
        public MaterializeIssue(Vbid id, IssueSeverity severity, string message)
        {
            Id = id;
            Severity = severity;
            Message = message;
        }

        public Vbid Id { get; }
        public IssueSeverity Severity { get; }
        public string Message { get; }
        public override string ToString() => Severity + " " + Id + ": " + Message;
    }

    /// <summary>A system ready to apply to the pool: star first, then planets, then an orbiting companion star, then moons.</summary>
    public sealed class MaterializeSpec
    {
        public MaterializeSpec(StarSystemData source, ScaleProfile profile, IReadOnlyList<KspBodySpec> bodies, IReadOnlyList<MaterializeIssue> issues, bool companionIsVisualOnly)
        {
            Source = source;
            Profile = profile;
            Bodies = bodies;
            Issues = issues;
            CompanionIsVisualOnly = companionIsVisualOnly;
        }

        public StarSystemData Source { get; }
        public ScaleProfile Profile { get; }
        public IReadOnlyList<KspBodySpec> Bodies { get; }
        public IReadOnlyList<MaterializeIssue> Issues { get; }
        /// <summary>True when the companion is drawn but is not a body: a contact binary, or an orbiting companion whose SOI would not fit.</summary>
        public bool CompanionIsVisualOnly { get; }
    }
}
