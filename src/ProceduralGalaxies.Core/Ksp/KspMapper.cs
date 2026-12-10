using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Astro;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Surface.State;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.Ksp
{
    /// <summary>
    /// Converts a real-unit <see cref="StarSystemData"/> into KSP-unit <see cref="KspBodySpec"/>s and validates every value
    /// against KSP's constraints (docs/research/10-astro-generation.md §9 and §12.6). Invalid values are clamped and
    /// bodies that cannot fit are dropped; every change is reported in <see cref="MaterializeSpec.Issues"/>.
    /// Pure and thread-safe. Uses <see cref="DetMath"/>, so the output is identical on every platform.
    /// </summary>
    public sealed class KspMapper
    {
        /// <summary>
        /// Mapping rules version. Bump it when mapped values change (not <c>GeneratorVersion</c>, which feeds every
        /// sector hash). 1 = M1/M2 mapping; 2 = P3: per-archetype pool limits, smallest moons dropped first, atmospheres
        /// removed instead of moons, temperature offsets, surfaces and looks, altitude thresholds above the terrain;
        /// 3 = P5: rings (edges in parent radii, clear of the atmosphere and the moons; none on hot Jupiters);
        /// 4 = looks phase B1: a giant's sky colour follows its temperature class and colour family;
        /// 5 = looks phase: dusty skies over coloured ground (rocky worlds and moons with version 2 surfaces).
        /// <para>Since surface features wave 0 (W3) the version is pinned like the terrain version: a system with vessels parked on
        /// it is mapped again with the version it was parked with (<see cref="SystemPin"/>; save node <c>PARKED/SYSTEM</c>), so
        /// every change from version 6 on keeps the older rules behind a check of <see cref="MapperVersion"/>, and
        /// <c>tests/pins/mapper-v5.txt</c> (and each later version's file) must still match. That includes pool changes that
        /// alter the limits a parked system is mapped with: the pinned path must keep the old limits' result.</para>
        /// </summary>
        public const int Version = 5;

        /// <summary>
        /// The oldest mapping rules this build still runs. Versions before 5 were never saved with a system and their code is
        /// gone; a record without a mapper version reads as <see cref="SystemPin.UnrecordedMapperVersion"/>.
        /// </summary>
        public const int MinSupportedVersion = 5;

        /// <summary>True when this build can map with <paramref name="version"/>'s rules.</summary>
        public static bool Supports(int version) => version >= MinSupportedVersion && version <= Version;

        /// <summary>A ring's inner edge stays this far above the top of the atmosphere (fraction of the radius).</summary>
        public const double RingAtmosphereClearance = 0.02;
        /// <summary>A ring's outer edge stays this fraction inside the closest a moon's sphere of influence comes.</summary>
        public const double RingMoonClearance = 0.95;
        /// <summary>A ring squeezed narrower than this (outer / inner) is dropped.</summary>
        public const double MinRingWidthRatio = 1.1;

        /// <summary>Clearance between the highest terrain and the frame-switch and space thresholds.</summary>
        private const double TerrainClearanceM = 1000;

        /// <summary>Reference distance for <c>SolarLuminosityAtHome</c>: Kerbin's semi-major axis (research 06).</summary>
        public const double ReferenceDistanceM = 13_599_840_256;

        public const double MinRadiusM = 10_000;
        public const double MaxSolidRadiusM = 3_000_000;
        public const double MaxGiantRadiusM = 8_000_000;
        public const double MinGee = 0.003;   // stock Gilly is ~0.005 g
        public const double MaxSolidGee = 3;
        public const double MaxGiantGee = 4;
        /// <summary>A moon's orbit plus its own SOI must stay inside this fraction of the parent's SOI.</summary>
        public const double MoonSoiFraction = 0.6;
        private const double MinFlux = 1e-13;
        private const int PressureKeys = 20;

        private readonly ScaleProfile _scale;
        private readonly PoolLimits _pool;

        private readonly bool _appearance;
        private readonly int _surfaceVersion;
        private readonly int _mapperVersion;

        /// <param name="scale">Real-to-KSP scaling.</param>
        /// <param name="pool">Free slots per archetype.</param>
        /// <param name="appearance">
        /// False skips surfaces and looks (and the altitude thresholds raised above the terrain): for statistics and
        /// lists that only need which bodies fit and their orbits, at a fraction of the cost. Never materialize such a spec.
        /// </param>
        /// <param name="surfaceVersion">
        /// The terrain rules for surfaces (<see cref="SurfaceGenerator.Version"/> by default): a system with vessels parked on
        /// it is mapped again at the version it was parked with.
        /// </param>
        /// <param name="mapperVersion">
        /// The mapping rules (<see cref="Version"/> by default), pinned the same way (<see cref="SystemPin"/>).
        /// </param>
        public KspMapper(ScaleProfile scale, PoolLimits pool, bool appearance = true, int surfaceVersion = SurfaceGenerator.Version,
            int mapperVersion = Version)
        {
            if (surfaceVersion < SurfaceGenerator.MinSupportedVersion || surfaceVersion > SurfaceGenerator.Version)
                throw new ArgumentOutOfRangeException(nameof(surfaceVersion));
            if (!Supports(mapperVersion)) throw new ArgumentOutOfRangeException(nameof(mapperVersion));
            _appearance = appearance;
            _surfaceVersion = surfaceVersion;
            _mapperVersion = mapperVersion;
            _scale = scale ?? throw new ArgumentNullException(nameof(scale));
            _pool = pool ?? throw new ArgumentNullException(nameof(pool));
        }

        /// <summary>The terrain rules this mapper generates surfaces with.</summary>
        public int SurfaceVersion => _surfaceVersion;

        /// <summary>
        /// The mapping rules this mapper follows. Version 5 is the only one today; a later version's changes are written as
        /// <c>if (_mapperVersion &gt;= 6)</c>, so a system pinned at 5 maps bit-identically (<c>tests/pins/mapper-v5.txt</c>).
        /// </summary>
        public int MapperVersion => _mapperVersion;

        public MaterializeSpec Map(StarSystemData sys)
        {
            var issues = new List<MaterializeIssue>();
            var bodies = new List<KspBodySpec>();
            // The generated system for SurfaceGenerator.Generate (surface features W4): the planet state is computed from it on
            // first use, never from the lists below or the pool. Versions 1-4 never use it.
            SurfaceContext? context = _appearance ? ContextFor(sys) : null;

            // --- Primary star (the ProxyStar slot) ---------------------------------------------------
            bool contact = sys.Companion?.Layout == CompanionLayout.Contact;
            double starMassSolar = sys.Primary.MassSolar + (contact ? sys.Companion!.Physics.MassSolar : 0);
            double starLumSolar = sys.Primary.LuminositySolar + (contact ? sys.Companion!.Physics.LuminositySolar : 0);
            double starGm = Units.G * starMassSolar * Units.SolarMass / _scale.StarGmDivisor;
            double starRadius = ClampRadius(sys.Star.Id, sys.Primary.RadiusSolar * Units.SolarRadius * _scale.StarRadiusScale, MinRadiusM, double.MaxValue, issues);
            var star = StarBody(sys.Star.Id, null, KspBodyRole.Star, sys.DisplayName, starRadius, starGm, null,
                _pool.ProxySphereOfInfluenceM, sys.Primary, starLumSolar);
            bodies.Add(star);

            // --- Orbiting companion star ---------------------------------------------------------------
            // Its SOI band must stay clear of the primary. It is placed after the planets (below), because planets win:
            // a companion that would reach a planet's SOI becomes a background star.
            KspBodySpec? companion = null;
            if (sys.Companion?.Layout == CompanionLayout.Orbiting && _pool.MaxCompanions < 1)
                issues.Add(new MaterializeIssue(sys.Star.Id.Child(99), IssueSeverity.Dropped, "Body pool has no companion star slot; shown as a background star."));
            else if (sys.Companion?.Layout == CompanionLayout.Orbiting)
            {
                var c = sys.Companion;
                var cid = sys.Star.Id.Child(99);
                double cGm = Units.G * c.Physics.MassSolar * Units.SolarMass / _scale.StarGmDivisor;
                double cR = ClampRadius(cid, c.Physics.RadiusSolar * Units.SolarRadius * _scale.StarRadiusScale, MinRadiusM, double.MaxValue, issues);
                var orbit = ScaleOrbit(c.Orbit, c.Orbit.SemiMajorAxisM * _scale.OrbitScale, starGm + cGm);
                double soi = Laplace(orbit.SemiMajorAxisM, cGm, starGm);
                if (orbit.ApoapsisM + soi > 0.9 * _pool.ProxySphereOfInfluenceM)
                    issues.Add(new MaterializeIssue(cid, IssueSeverity.Dropped, "Companion orbit does not fit inside the ProxyStar SOI; shown as a background star."));
                else if (orbit.PeriapsisM - soi < starRadius * 3)
                    issues.Add(new MaterializeIssue(cid, IssueSeverity.Dropped, "Companion's sphere of influence reaches its star; shown as a background star."));
                else
                    companion = StarBody(cid, sys.Star.Id, KspBodyRole.CompanionStar, sys.DisplayName + " B", cR, cGm, orbit, soi, c.Physics, c.Physics.LuminositySolar);
            }

            // --- Planets -------------------------------------------------------------------------------
            var planetSpecs = new List<(BodyData data, KspBodySpec spec)>();
            double prevOuterEdge = starRadius * 3;
            int giants = 0, solids = 0, oceans = 0;
            foreach (BodyData p in sys.Planets)
            {
                // Each planet needs a slot of its archetype; an ocean world may fall back to a solid slot without its ocean.
                bool allowOcean = true;
                if (p.IsGiant ? giants >= _pool.MaxGiantPlanets
                    : p.Kind == BodyKind.Ocean ? oceans >= _pool.MaxOceanPlanets && solids >= _pool.MaxSolidPlanets
                    : solids >= _pool.MaxSolidPlanets)
                {
                    issues.Add(new MaterializeIssue(p.Id, IssueSeverity.Dropped,
                        "Body pool has no free " + (p.IsGiant ? "giant" : p.Kind == BodyKind.Ocean ? "ocean or solid" : "solid") + " planet slot."));
                    continue;
                }
                if (p.Kind == BodyKind.Ocean && oceans >= _pool.MaxOceanPlanets) allowOcean = false;

                double a = p.Orbit.SemiMajorAxisM * _scale.OrbitScale;
                double e = p.Orbit.Eccentricity;
                var firstIssues = new List<MaterializeIssue>();
                var spec = MapBody(p, sys.Star.Id, KspBodyRole.Planet, a, starGm, e, allowOcean, firstIssues, context);
                if (spec == null)
                {
                    issues.AddRange(firstIssues);
                    continue;
                }

                // Keep sibling SOIs apart: push the orbit outward if it overlaps the previous planet's.
                double inner = spec.Orbit!.PeriapsisM - spec.SphereOfInfluenceM;
                if (inner < prevOuterEdge)
                {
                    // SOI grows linearly with a (SOI = c·a), so solve a(1−e) − c·a ≥ edge for a directly.
                    double c = spec.SphereOfInfluenceM / spec.Orbit.SemiMajorAxisM;
                    double denominator = 1 - spec.Orbit.Eccentricity - c;
                    if (denominator <= 0)
                    {
                        issues.Add(new MaterializeIssue(p.Id, IssueSeverity.Dropped, "No orbit keeps its sphere of influence clear of its neighbour."));
                        continue;
                    }
                    double pushed = prevOuterEdge / denominator * 1.001;
                    issues.Add(new MaterializeIssue(p.Id, IssueSeverity.Adjusted, string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        "Moved outward from {0:0} to {1:0} km to keep sphere of influence clear of its neighbour.", a / 1000, pushed / 1000)));
                    var pushedSpec = MapBody(p, sys.Star.Id, KspBodyRole.Planet, pushed, starGm, e, allowOcean, issues, context);
                    if (pushedSpec == null) continue;
                    spec = pushedSpec;
                }
                else
                {
                    issues.AddRange(firstIssues);
                }

                if (spec.Orbit!.ApoapsisM + spec.SphereOfInfluenceM > 0.9 * _pool.ProxySphereOfInfluenceM)
                {
                    issues.Add(new MaterializeIssue(p.Id, IssueSeverity.Dropped, "Orbit lies outside the ProxyStar sphere of influence."));
                    continue;
                }

                prevOuterEdge = spec.Orbit.ApoapsisM + spec.SphereOfInfluenceM;
                if (p.IsGiant) giants++;
                else if (p.Kind == BodyKind.Ocean && allowOcean) oceans++;
                else
                {
                    solids++;
                    if (p.Kind == BodyKind.Ocean)
                        issues.Add(new MaterializeIssue(p.Id, IssueSeverity.Adjusted, "Body pool has no free ocean slot; shown without its ocean."));
                }
                planetSpecs.Add((p, spec));
                bodies.Add(spec);
            }

            if (companion != null)
            {
                if (companion.Orbit!.PeriapsisM - companion.SphereOfInfluenceM < prevOuterEdge)
                    issues.Add(new MaterializeIssue(companion.Id, IssueSeverity.Dropped,
                        "Companion's sphere of influence would reach a planet's; shown as a background star."));
                else bodies.Insert(1, companion);
            }

            // --- Moons ---------------------------------------------------------------------------------
            // Map every moon that fits its parent, then keep the largest ones the pool can hold: a full pool drops the
            // smallest moons system-wide, not every moon of the outer planets.
            var moonCandidates = new List<KspBodySpec>();
            foreach (var (pData, pSpec) in planetSpecs)
            {
                double prevEdge = pSpec.RadiusM + (pSpec.Atmosphere?.DepthM ?? 0) + 10_000;
                foreach (BodyData m in pData.Moons)
                {
                    // Keep the moon at the same distance in parent radii, so clamped planet radii stay consistent.
                    double a = m.Orbit.SemiMajorAxisM / pData.RadiusM * pSpec.RadiusM;
                    var spec = MapBody(m, pData.Id, KspBodyRole.Moon, a, pSpec.GravParameter, pData.Orbit.Eccentricity, false, issues, context);
                    if (spec == null) continue;

                    if (spec.Orbit!.PeriapsisM - spec.SphereOfInfluenceM < prevEdge)
                    {
                        issues.Add(new MaterializeIssue(m.Id, IssueSeverity.Dropped, "Orbit too close to its parent or to the previous moon."));
                        continue;
                    }
                    if (spec.Orbit.ApoapsisM + spec.SphereOfInfluenceM > MoonSoiFraction * pSpec.SphereOfInfluenceM)
                    {
                        issues.Add(new MaterializeIssue(m.Id, IssueSeverity.Dropped, "Orbit does not fit inside the parent's sphere of influence."));
                        continue;
                    }

                    prevEdge = spec.Orbit.ApoapsisM + spec.SphereOfInfluenceM;
                    moonCandidates.Add(spec);
                }
            }
            var keep = new HashSet<KspBodySpec>(moonCandidates);
            if (moonCandidates.Count > _pool.MaxMoons)
            {
                var bySize = new List<KspBodySpec>(moonCandidates);
                bySize.Sort((x, y) =>
                {
                    int c = y.RadiusM.CompareTo(x.RadiusM);
                    return c != 0 ? c : string.CompareOrdinal(x.Id.ToString(), y.Id.ToString());
                });
                for (int i = Math.Max(0, _pool.MaxMoons); i < bySize.Count; i++)
                {
                    keep.Remove(bySize[i]);
                    issues.Add(new MaterializeIssue(bySize[i].Id, IssueSeverity.Dropped, "Body pool has no free moon slot (the smallest moons are left out)."));
                }
            }
            foreach (KspBodySpec m in moonCandidates)
                if (keep.Contains(m)) bodies.Add(m);

            // --- Rings, once the moons are known: the outer edge must stay clear of every moon's sphere of influence -------
            if (_appearance)
                foreach (var (pData, pSpec) in planetSpecs)
                {
                    if (pData.Rings == null) continue;
                    RingLook? ring = MapRing(pData, pSpec, bodies, issues);
                    if (ring == null) continue;
                    int at = bodies.IndexOf(pSpec);
                    bodies[at] = pSpec.With(new BodyAppearance(pSpec.Appearance?.Surface, pSpec.Appearance?.Atmosphere, ring));
                }

            foreach (string problem in KspValidator.Check(bodies, _pool, _appearance))
                issues.Add(new MaterializeIssue(sys.Star.Id, IssueSeverity.Invalid, problem));

            return new MaterializeSpec(sys, _scale, bodies, issues, contact, _mapperVersion);
        }

        /// <summary>
        /// The context every surface of <paramref name="sys"/> is generated with: built from the generated system alone, so it
        /// is the same whatever pool limits or mapping rules this mapper has (tests check it under varied limits).
        /// </summary>
        internal static SurfaceContext ContextFor(StarSystemData sys) => new SurfaceContext(sys);

        // ---------------------------------------------------------------------------------------------

        /// <summary>
        /// A planet's rings in KSP metres: the generated edges in parent radii (as the moons are placed), the inner edge
        /// lifted clear of the atmosphere and the outer edge pulled inside the closest moon's sphere of influence. Null,
        /// with an issue, when the planet is a hot Jupiter (owner default: no rings) or too little ring is left.
        /// </summary>
        private static RingLook? MapRing(BodyData planet, KspBodySpec spec, List<KspBodySpec> bodies, List<MaterializeIssue> issues)
        {
            RingData rings = planet.Rings!;
            if (planet.Kind == BodyKind.HotJupiter)
            {
                issues.Add(new MaterializeIssue(planet.Id, IssueSeverity.Dropped, "Rings left out: hot Jupiters are shown without rings."));
                return null;
            }
            double r = spec.RadiusM;
            double inner = rings.InnerRadiusM / planet.RadiusM * r;
            double outer = rings.OuterRadiusM / planet.RadiusM * r;
            double floor = r + (spec.Atmosphere?.DepthM ?? 0) + RingAtmosphereClearance * r;
            double ceiling = MoonRoom(spec, bodies) * RingMoonClearance;
            if (inner < floor)
            {
                issues.Add(Adjusted(planet.Id, "Ring inner edge raised from {0:0} to {1:0} km, clear of the atmosphere.", inner / 1000, floor / 1000));
                inner = floor;
            }
            if (outer > ceiling)
            {
                issues.Add(Adjusted(planet.Id, "Ring outer edge lowered from {0:0} to {1:0} km, inside the moons.", outer / 1000, ceiling / 1000));
                outer = ceiling;
            }
            if (!(outer >= inner * MinRingWidthRatio))
            {
                issues.Add(new MaterializeIssue(planet.Id, IssueSeverity.Dropped, "Rings left out: no room between the atmosphere and the moons."));
                return null;
            }
            return RingLook.Create(rings, planet, inner, outer);
        }

        /// <summary>How far out a planet's rings may reach: the closest any of its moons' spheres of influence come.</summary>
        internal static double MoonRoom(KspBodySpec planet, IReadOnlyList<KspBodySpec> bodies)
        {
            double room = planet.SphereOfInfluenceM;
            string id = planet.Id.ToString();
            foreach (KspBodySpec m in bodies)
                if (m.Orbit != null && m.Parent != null && m.Parent.ToString() == id)
                    room = Math.Min(room, m.Orbit.PeriapsisM - m.SphereOfInfluenceM);
            return room;
        }

        /// <summary>
        /// Maps one planet or moon. <c>sunOrbitEccentricity</c> is the eccentricity of the orbit around the star that
        /// carries the body (its own for a planet, its parent's for a moon); KSP's temperature reads it.
        /// <c>allowOcean</c> is false when an ocean world is shown in a solid slot, without its ocean.
        /// </summary>
        private KspBodySpec? MapBody(BodyData b, Vbid parent, KspBodyRole role, double semiMajorAxisM, double parentGm,
            double sunOrbitEccentricity, bool allowOcean, List<MaterializeIssue> issues, SurfaceContext? context)
        {
            bool solid = b.HasSolidSurface;
            double realG = Units.G * b.MassKg / (b.RadiusM * b.RadiusM);
            double radius = ClampRadius(b.Id, b.RadiusM * _scale.PlanetRadiusScale, MinRadiusM, solid ? MaxSolidRadiusM : MaxGiantRadiusM, issues);

            double gee = realG / Units.G0;
            double clampedGee = DetMath.Clamp(gee, MinGee, solid ? MaxSolidGee : MaxGiantGee);
            if (clampedGee != gee)
                issues.Add(Adjusted(b.Id, "Surface gravity {0:0.###} g clamped to {1:0.###} g.", gee, clampedGee));
            double gm = clampedGee * Units.G0 * radius * radius;

            var orbit = ScaleOrbit(b.Orbit, semiMajorAxisM, parentGm + gm);
            double soi = Laplace(orbit.SemiMajorAxisM, gm, parentGm);
            double hill = orbit.PeriapsisM * DetMath.Cbrt(gm / (3 * (parentGm + gm)));

            KspAtmosphereSpec? atm = null;
            if (b.Atmosphere != null) atm = MapAtmosphere(b, radius, clampedGee * Units.G0, soi, sunOrbitEccentricity, issues);
            double atmDepth = atm?.DepthM ?? 0;

            if (atm != null && radius + atmDepth + 10_000 > soi)
            {
                // A tiny SOI (a moon deep in a giant's gravity) has no room for air: keep the moon, drop the atmosphere.
                issues.Add(new MaterializeIssue(b.Id, IssueSeverity.Adjusted, "Atmosphere removed: the sphere of influence has no room for it."));
                atm = null;
                atmDepth = 0;
            }
            if (radius + atmDepth + 10_000 > soi)
            {
                issues.Add(new MaterializeIssue(b.Id, IssueSeverity.Dropped, "Sphere of influence is smaller than the body."));
                return null;
            }

            // Rotation: synchronous orbit must lie above the atmosphere (r_sync > R + depth).
            double rotation = b.TidallyLocked ? orbit.PeriodS : b.RotationPeriodS * _scale.DayLengthMultiplier;
            double minRotation = 1.2 * DetMath.TwoPi * DetMath.Sqrt(Cube(radius + atmDepth) / gm);
            if (rotation < minRotation)
            {
                issues.Add(Adjusted(b.Id, "Rotation period {0:0} s slowed to {1:0} s so synchronous orbit clears the atmosphere.", rotation, minRotation));
                rotation = minRotation;
            }

            double[] warp = WarpLimits(radius, atmDepth, soi);
            double desiredSwitch = Math.Max(Math.Max(atmDepth * 1.2, atmDepth + 10_000), 0.05 * radius);
            double frameSwitch = Math.Max(atmDepth, Math.Min(desiredSwitch, 0.9 * (soi - radius)));
            double flying = atm == null ? 0 : 0.257 * atmDepth;               // Kerbin: 18 km of 70 km
            double space = DetMath.Clamp(Math.Max(3.57 * atmDepth, 0.3 * radius), 10_000, Math.Max(10_000, 0.5 * (soi - radius)));

            var spec = new KspBodySpec(b.Id, parent, role, b.DisplayName, b.Kind, solid, radius, gm, rotation, b.TidallyLocked,
                b.AxialTiltRad * 180 / DetMath.Pi, orbit, soi, hill, atm, warp, frameSwitch, flying, space, null);

            // Looks, and altitude thresholds clear of the highest terrain: a vessel parked on a peak must still be
            // in the rotating frame and count as landed, not in space.
            // Peaks need clearance below the space threshold, which must stay within half the SOI's room.
            double maxSpan = Math.Max(1000, (0.5 * (soi - radius) - 3 * TerrainClearanceM) / 1.1);
            if (!_appearance) return spec;
            SurfaceSpec? surface = SurfaceGenerator.Generate(b, spec, allowOcean, maxSpan, _surfaceVersion, context: context);
            AtmosphereLook? sky = AtmosphereLook.For(b, spec, surface);
            if (surface != null)
            {
                double top = surface.MaxHeightM + Math.Max(TerrainClearanceM, 0.1 * surface.MaxHeightM);
                frameSwitch = Math.Min(Math.Max(frameSwitch, top), Math.Max(0.9 * (soi - radius), frameSwitch));
                space = Math.Max(space, Math.Min(top + 2 * TerrainClearanceM, 0.5 * (soi - radius)));
            }
            return surface == null && sky == null ? spec : spec.With(new BodyAppearance(surface, sky), frameSwitch, space);
        }

        private KspAtmosphereSpec MapAtmosphere(BodyData b, double radius, double gravity, double soi, double sunOrbitEccentricity,
            List<MaterializeIssue> issues)
        {
            var a = b.Atmosphere!;
            bool giant = !b.HasSolidSurface;
            double scaleHeight = Units.GasConstant * a.SurfaceTemperatureK / (a.MolarMassKgPerMol * gravity);
            double depth = 13.8 * scaleHeight * _scale.AtmosphereHeightMultiplier;
            double min = giant ? 100_000 : 20_000;
            double max = giant ? 400_000 : 120_000;
            double clamped = DetMath.Clamp(depth, min, max);
            clamped = Math.Min(clamped, 0.5 * (soi - radius));
            if (Math.Abs(clamped - depth) > 1)
                issues.Add(Adjusted(b.Id, "Atmosphere depth {0:0} m clamped to {1:0} m.", depth, clamped));
            depth = Math.Round(clamped);

            double p0 = a.SurfacePressureKPa * _scale.AtmospherePressureMultiplier;
            double h = depth / 13.8; // effective scale height for the curve
            double tail = DetMath.Exp(-depth / h);
            var pressure = new List<CurveKey>(PressureKeys + 1);
            for (int i = 0; i <= PressureKeys; i++)
            {
                double alt = depth * i / PressureKeys;
                double e = DetMath.Exp(-alt / h);
                double value = i == PressureKeys ? 0 : p0 * (e - tail) / (1 - tail);
                double slope = i == PressureKeys ? 0 : -p0 * e / (h * (1 - tail));
                pressure.Add(new CurveKey(alt, value, slope, slope));
            }

            double t0 = a.SurfaceTemperatureK;
            double tTop = t0 * 0.75;
            double tSlope = (tTop - t0) / depth;
            var temperature = new List<CurveKey>
            {
                new CurveKey(0, t0, tSlope, tSlope),
                new CurveKey(depth, tTop, tSlope, tSlope),
            };

            return new KspAtmosphereSpec(depth, p0, t0, a.MolarMassKgPerMol, a.AdiabaticIndex, a.HasOxygen, pressure, temperature,
                TemperatureOffsets.For(t0, p0, b.RotationPeriodS * _scale.DayLengthMultiplier, b.TidallyLocked, b.AxialTiltRad,
                    sunOrbitEccentricity, depth));
        }

        private KspBodySpec StarBody(Vbid id, Vbid? parent, KspBodyRole role, string name, double radius, double gm, KspOrbitSpec? orbit,
            double soi, StarPhysics physics, double luminositySolar)
        {
            double lumW = Math.Max(luminositySolar, 0) * Units.SolarLuminosity * _scale.OrbitScale * _scale.OrbitScale;
            double flux = Math.Max(MinFlux, lumW / (4 * DetMath.Pi * ReferenceDistanceM * ReferenceDistanceM));
            double[] warp = WarpLimits(radius, 0, soi);
            var starSpec = new KspStarSpec(physics.TemperatureK, lumW, flux, physics.Kind);
            return new KspBodySpec(id, parent, role, name, null, false, radius, gm, 432_000, false, 0, orbit, soi, double.PositiveInfinity,
                null, warp, radius * 0.5, 0, Math.Max(radius, 1e9), starSpec);
        }

        private static KspOrbitSpec ScaleOrbit(OrbitData o, double semiMajorAxisM, double totalGm)
        {
            const double toDeg = 180 / DetMath.Pi;
            double period = DetMath.TwoPi * DetMath.Sqrt(Cube(semiMajorAxisM) / totalGm);
            return new KspOrbitSpec(semiMajorAxisM, o.Eccentricity, o.InclinationRad * toDeg, o.AscendingNodeRad * toDeg,
                o.ArgPeriapsisRad * toDeg, o.MeanAnomalyAtEpochRad, period);
        }

        /// <summary>Laplace sphere of influence, a·(m/M)^0.4, as KSP uses.</summary>
        public static double Laplace(double semiMajorAxisM, double gm, double parentGm) => semiMajorAxisM * DetMath.Pow(gm / parentGm, 0.4);

        /// <summary>
        /// Eight ascending warp altitude limits: 0, then a base of max(atmosphere, 5 % of R) multiplied up to ×8,
        /// every value below half the SOI (heuristic from research 02 and 10).
        /// </summary>
        public static double[] WarpLimits(double radius, double atmDepth, double soi)
        {
            double baseAlt = Math.Max(atmDepth, 0.05 * radius);
            double[] factors = { 0, 1, 1.5, 2, 3, 4, 6, 8 };
            var limits = new double[8];
            double cap = Math.Max(baseAlt, 0.5 * (soi - radius));
            for (int i = 0; i < 8; i++)
                limits[i] = Math.Round(Math.Min(baseAlt * factors[i], cap));
            return limits;
        }

        private static double ClampRadius(Vbid id, double radius, double min, double max, List<MaterializeIssue> issues)
        {
            double r = DetMath.Clamp(radius, min, max);
            if (r != radius) issues.Add(Adjusted(id, "Radius {0:0} m clamped to {1:0} m.", radius, r));
            return Math.Round(r);
        }

        private static MaterializeIssue Adjusted(Vbid id, string format, double a, double b) =>
            new MaterializeIssue(id, IssueSeverity.Adjusted, string.Format(System.Globalization.CultureInfo.InvariantCulture, format, a, b));

        private static double Cube(double x) => x * x * x;
    }
}
