using System.Collections.Generic;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Surface;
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

    /// <summary>
    /// The curves KSP adds to the base air temperature (research 12 §5): offset = latitudeBias(lat) +
    /// latitudeSunMult(lat) · day factor + axialSunBias(season) · axialSunMult(lat) + eccentricityBias(orbit position),
    /// scaled by altitudeSunMult(altitude). Latitude in degrees, −90…90; season = true anomaly in degrees.
    /// </summary>
    public sealed class KspTemperatureOffsets
    {
        public KspTemperatureOffsets(IReadOnlyList<CurveKey> latitudeBias, IReadOnlyList<CurveKey> latitudeSunMult,
            IReadOnlyList<CurveKey> axialSunBias, IReadOnlyList<CurveKey> axialSunMult, IReadOnlyList<CurveKey> altitudeSunMult,
            IReadOnlyList<CurveKey> eccentricityBias)
        {
            LatitudeBias = latitudeBias;
            LatitudeSunMult = latitudeSunMult;
            AxialSunBias = axialSunBias;
            AxialSunMult = axialSunMult;
            AltitudeSunMult = altitudeSunMult;
            EccentricityBias = eccentricityBias;
        }

        /// <summary>KSP's <c>latitudeTemperatureBiasCurve</c>: latitude → K.</summary>
        public IReadOnlyList<CurveKey> LatitudeBias { get; }
        /// <summary><c>latitudeTemperatureSunMultCurve</c>: latitude → K at full day.</summary>
        public IReadOnlyList<CurveKey> LatitudeSunMult { get; }
        /// <summary><c>axialTemperatureSunBiasCurve</c>: season (true anomaly, degrees) → −1…1.</summary>
        public IReadOnlyList<CurveKey> AxialSunBias { get; }
        /// <summary><c>axialTemperatureSunMultCurve</c>: latitude → K of seasonal swing.</summary>
        public IReadOnlyList<CurveKey> AxialSunMult { get; }
        /// <summary><c>atmosphereTemperatureSunMultCurve</c>: altitude (m) → share of the offset that applies.</summary>
        public IReadOnlyList<CurveKey> AltitudeSunMult { get; }
        /// <summary><c>eccentricityTemperatureBiasCurve</c>: 0 at periapsis … 1 at apoapsis → K.</summary>
        public IReadOnlyList<CurveKey> EccentricityBias { get; }
    }

    public sealed class KspAtmosphereSpec
    {
        public KspAtmosphereSpec(double depthM, double pressureSeaLevelKPa, double temperatureSeaLevelK, double molarMass,
            double adiabaticIndex, bool containsOxygen, IReadOnlyList<CurveKey> pressureCurve, IReadOnlyList<CurveKey> temperatureCurve,
            KspTemperatureOffsets? temperatureOffsets = null)
        {
            TemperatureOffsets = temperatureOffsets;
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
        /// <summary>Latitude, day, season and orbit offsets; null keeps the template body's curves.</summary>
        public KspTemperatureOffsets? TemperatureOffsets { get; }
    }

    /// <summary>Everything the main thread needs to re-skin one pool slot. All values in KSP units.</summary>
    public sealed class KspBodySpec
    {
        /// <summary>Normally built by <see cref="KspMapper"/>; public so the plugin can rebuild stored specs from a save.</summary>
        public KspBodySpec(Vbid id, Vbid? parent, KspBodyRole role, string displayName, BodyKind? bodyKind, bool hasSolidSurface,
            double radiusM, double gravParameter, double rotationPeriodS, bool tidallyLocked, double axialTiltDeg, KspOrbitSpec? orbit,
            double sphereOfInfluenceM, double hillSphereM, KspAtmosphereSpec? atmosphere, double[] timeWarpAltitudeLimits,
            double inverseRotThresholdAltitudeM, double flyingAltitudeThresholdM, double spaceAltitudeThresholdM, KspStarSpec? star,
            BodyAppearance? appearance = null)
        {
            Appearance = appearance;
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
        /// <summary>Surface and sky looks (terrain is physical too: it is the ground vessels land on). Null for stars.</summary>
        public BodyAppearance? Appearance { get; }

        /// <summary>A copy with <paramref name="appearance"/> and the same altitude thresholds.</summary>
        internal KspBodySpec With(BodyAppearance? appearance) => With(appearance, InverseRotThresholdAltitudeM, SpaceAltitudeThresholdM);

        /// <summary>A copy with <paramref name="appearance"/> and the altitude thresholds the terrain needs.</summary>
        internal KspBodySpec With(BodyAppearance? appearance, double inverseRotThresholdAltitudeM, double spaceAltitudeThresholdM) =>
            new KspBodySpec(Id, Parent, Role, DisplayName, BodyKind, HasSolidSurface, RadiusM, GravParameter, RotationPeriodS, TidallyLocked,
                AxialTiltDeg, Orbit, SphereOfInfluenceM, HillSphereM, Atmosphere, TimeWarpAltitudeLimits, inverseRotThresholdAltitudeM,
                FlyingAltitudeThresholdM, spaceAltitudeThresholdM, Star, appearance);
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
        /// <summary>A value breaks a rule KSP relies on (<see cref="KspValidator"/>); do not materialize the system.</summary>
        Invalid,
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

    /// <summary>A system ready to apply to the pool: star first, then planets, then moons (pool slot order).</summary>
    public sealed class MaterializeSpec
    {
        public MaterializeSpec(StarSystemData source, ScaleProfile profile, IReadOnlyList<KspBodySpec> bodies, IReadOnlyList<MaterializeIssue> issues,
            bool companionIsVisualOnly, int mapperVersion = KspMapper.Version)
        {
            Source = source;
            Profile = profile;
            Bodies = bodies;
            Issues = issues;
            CompanionIsVisualOnly = companionIsVisualOnly;
            MapperVersion = mapperVersion;
        }

        public StarSystemData Source { get; }
        public ScaleProfile Profile { get; }
        public IReadOnlyList<KspBodySpec> Bodies { get; }
        public IReadOnlyList<MaterializeIssue> Issues { get; }
        /// <summary>True for a contact binary: one physical star, the companion is drawn but not a body.</summary>
        public bool CompanionIsVisualOnly { get; }
        /// <summary>
        /// The mapping rules (<see cref="KspMapper.Version"/>) it was mapped with. A materialized system keeps it, so vessels
        /// parked there later are pinned to it (<see cref="SystemPin"/>).
        /// </summary>
        public int MapperVersion { get; }
    }
}
