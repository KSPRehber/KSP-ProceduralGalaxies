using System;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.Surface
{
    /// <summary>
    /// Builds a solid body's <see cref="SurfaceSpec"/> from its generated data and its KSP mapping (radius, gravity,
    /// atmosphere depth are KSP values, because the terrain is drawn in KSP).
    /// <para>Determinism: one <see cref="Draw"/> per body from stream 5 on <see cref="SystemGenerator.BodyHash"/>, drawn in
    /// a fixed order (append, never reorder); noise seeds from stream 6. Only <see cref="DetMath"/>. Terrain changes
    /// bump <see cref="Version"/>, not <c>GeneratorVersion</c>: the generator version feeds every sector hash, so
    /// bumping it would regenerate the whole galaxy.</para>
    /// <para>Values marked "taste" are looks, to be judged in game.</para>
    /// </summary>
    public static class SurfaceGenerator
    {
        /// <summary>
        /// Terrain rules version, stored in every <see cref="SurfaceSpec"/>. 2: surface styles (looks phase B2). 3: landforms
        /// (looks phase B6): <see cref="Version3Landforms"/> placed by default. 4: all six landforms (<see cref="EnabledLandforms"/>),
        /// mesas, rift valleys and vent fields added.
        /// </summary>
        public const int Version = 4;

        /// <summary>
        /// The landforms version 3 places (owner, 2026-12-05: rayed craters, dune seas, caldera lava lakes). A version 3
        /// surface never holds any other kind, so ground parked under version 3 never changes.
        /// </summary>
        public const LandformKinds Version3Landforms = LandformKinds.DuneSeas | LandformKinds.RayedCraters | LandformKinds.LavaLakes;

        /// <summary>
        /// The landforms the current version places by default: version 4 adds mesas, rift valleys and vent fields (owner,
        /// 2026-12-06) to <see cref="Version3Landforms"/>.
        /// </summary>
        public const LandformKinds EnabledLandforms = LandformKinds.All;

        /// <summary>
        /// The landforms a surface of terrain version <paramref name="version"/> places by default and may hold: none before
        /// version 3, <see cref="Version3Landforms"/> at 3, all six from 4. <see cref="SurfaceSpec.IsValid"/> rejects any other.
        /// </summary>
        public static LandformKinds LandformsAt(int version) =>
            version >= 4 ? LandformKinds.All : version >= 3 ? Version3Landforms : LandformKinds.None;

        /// <summary>
        /// The oldest version this build still generates and evaluates. Stored surfaces keep their version, and a system
        /// with vessels parked on it is regenerated at the version it was parked with, so the ground under a landed vessel
        /// never changes. Version 1 is every body in <see cref="SurfaceStyle.Classic"/>.
        /// </summary>
        public const int MinSupportedVersion = 1;

        private const ulong SurfaceStream = 5;
        private const ulong NoiseSeedStream = 6;

        /// <summary>Shortest relief wavelength, in metres: about 4× the max-level vertex spacing (~70 m, research 15 §7).</summary>
        private const double MinFeatureM = 400;
        /// <summary>Highest terrain may reach this share of the atmosphere depth (the rest is sky above the peaks).</summary>
        private const double MaxReliefOfAtmosphere = 0.6;
        private const double CraterFrequency = 2.4;
        /// <summary>Margin added to each side of the sampled height range, as a share of that range.</summary>
        private const double BoundMargin = 0.25;
        /// <summary>Crater scales at most (each 3× finer): the cost per point is about 0.25 µs per scale under Mono.</summary>
        private const int MaxCraterScales = 3;
        /// <summary>
        /// Smallest crater radius: about four max-level vertex spacings (~70 m), so the collider mesh follows the bowl.
        /// At 200 m, the mesh sat up to 27 m off the exact height on crater walls.
        /// </summary>
        private const double MinCraterRadiusM = 300;
        /// <summary>
        /// Rift valleys' share of the candidate rules' chances (looks phase B6): those placed rifts on 189 of 720 bodies around
        /// sector 420.0.0; the owner asked for about one body in twelve.
        /// </summary>
        internal const double RiftShare = 0.33;
        /// <summary>A biome is listed only if at least this share of the sampled points falls in it.</summary>
        private const double MinBiomeShare = 0.005;
        /// <summary>Directions sampled to place sea level and the height bands.</summary>
        internal const int SampleCount = 2048;

        /// <summary>
        /// The surface of <paramref name="body"/>, or null for bodies without one (giants). <paramref name="allowOcean"/>
        /// is false when an ocean world is shown in a slot without an ocean sphere: its basins stay dry.
        /// <paramref name="maxSpanM"/> caps the height range (lowest to highest point), on top of the atmosphere cap;
        /// the mapper uses it to keep peaks under the altitude thresholds a small SOI allows.
        /// </summary>
        /// <remarks>
        /// <c>version</c> picks the terrain rules, <see cref="MinSupportedVersion"/> to <see cref="Version"/>.
        /// <para>Landforms (looks phase B6, version 3 and later): each kind is placed where <see cref="PickLandforms"/> finds the
        /// body suits it and its draw allows it. <paramref name="landforms"/> none means this version's default
        /// (<see cref="LandformsAt"/>); a set picks only those (previews of one kind), never a kind the version does not hold;
        /// <paramref name="forceLandforms"/> skips the draw (previews). Versions 1 and 2 never get landforms, version 3 only
        /// <see cref="Version3Landforms"/>.</para>
        /// <para><paramref name="context"/> (surface features W4): the generated system the body belongs to, through which a
        /// version that reads the planet state gets it (<see cref="State.SurfaceContext.StateOf"/>). <c>KspMapper.Map</c> passes
        /// one per system. Versions 1-4 never read it, so their surfaces are the same with or without it.</para>
        /// </remarks>
        public static SurfaceSpec? Generate(BodyData body, KspBodySpec ksp, bool allowOcean = true, double maxSpanM = double.MaxValue,
            int version = Version, LandformKinds landforms = LandformKinds.None, bool forceLandforms = false, State.SurfaceContext? context = null)
        {
            if (body == null) throw new ArgumentNullException(nameof(body));
            if (ksp == null) throw new ArgumentNullException(nameof(ksp));
            if (version < MinSupportedVersion || version > Version) throw new ArgumentOutOfRangeException(nameof(version));
            if (!body.HasSolidSurface) return null;

            ulong bodyHash = SystemGenerator.BodyHash(body.Id);
            var d = new Draw(AddressHash.Combine(bodyHash, SurfaceStream));
            ulong seed = AddressHash.Combine(bodyHash, NoiseSeedStream);
            BodyKind kind = body.Kind;

            // Fixed draw order. Append new draws at the end.
            double reliefRoll = d.LogRange(0.6, 1.6);
            double continentFrequency = d.Range(1.4, 3.2);
            double continentGain = d.Range(0.44, 0.58);
            double mountainRoll = d.Uniform();
            double mountainThreshold = d.Range(-0.1, 0.35);
            double craterRoll = d.Uniform();
            double oceanFraction = d.Range(0.45, 0.8);
            double toneRoll = d.Uniform();
            double hueRoll = d.Range(-1, 1);
            double brightRoll = d.Range(-1, 1);
            double accentRoll = d.Uniform();
            double capRoll = d.Range(-1, 1);
            // Version 2: surface styles.
            double styleRoll = d.Uniform();
            double archipelagoRoll = d.Uniform();
            // Version 2: large features (looks phase B3).
            double volcanoRoll = d.Uniform();
            double basinRoll = d.Uniform();
            double canyonRoll = d.Uniform();
            // Looks phase B6 landforms: drawn always, used from version 3 (see LandformsAt).
            double duneRoll = d.Uniform();
            double mesaRoll = d.Uniform();
            double riftRoll = d.Uniform();
            double rayRoll = d.Uniform();
            double ventRoll = d.Uniform();
            double lakeRoll = d.Uniform();

            bool ocean = kind == BodyKind.Ocean && allowOcean;
            SurfaceStyle style = version >= 2 ? PickStyle(kind, body.EquilibriumTempK, ksp.Atmosphere != null, ocean, styleRoll) : SurfaceStyle.Classic;
            KindRules k = Styled(Rules(kind), style);
            if (style == SurfaceStyle.Archipelago) oceanFraction = 0.85 + 0.08 * archipelagoRoll;

            double radius = ksp.RadiusM;
            double gravity = ksp.GeeAsl * Astro.Units.G0;
            KspAtmosphereSpec? atm = ksp.Atmosphere;
            double pressureKPa = atm?.PressureSeaLevelKPa ?? 0;

            // Relief: taller on weaker gravity, capped for tiny bodies and under the atmosphere.
            double gravityFactor = DetMath.Clamp(DetMath.Pow(Astro.Units.G0 / Math.Max(gravity, 0.01), 0.35), 0.6, 2.2);
            double relief = DetMath.Clamp(k.ReliefM * gravityFactor * reliefRoll, 300, 0.1 * radius);
            bool mountains = mountainRoll < k.MountainChance;
            double mountainAmp = mountains ? relief * k.MountainShare : 0;
            double continentAmp = relief * k.ContinentShare * (mountains ? 1 - k.MountainShare * 0.5 : 1);
            SurfaceFeatures features = version >= 2
                ? PickFeatures(kind, style, pressureKPa, relief, volcanoRoll, basinRoll, canyonRoll)
                : SurfaceFeatures.None;
            LandformKinds held = LandformsAt(version);
            LandformKinds wanted = (landforms != LandformKinds.None ? landforms : held) & held;
            SurfaceLandforms landformSet = wanted != LandformKinds.None
                ? PickLandforms(wanted, forceLandforms, kind, style, atm != null, pressureKPa, ocean, radius, relief, features,
                    duneRoll, mesaRoll, riftRoll, rayRoll, ventRoll, lakeRoll)
                : SurfaceLandforms.None;

            // Craters: thick air erodes them.
            double erosion = pressureKPa > 10 ? 0.3 : pressureKPa > 1 ? 0.6 : 1;
            double craterPresence = Math.Min(0.95, k.CraterPresence * (0.6 + 0.8 * craterRoll) * erosion);
            double craterDepth = k.CraterDepth * (pressureKPa > 10 ? 0.6 : atm == null ? 1.25 : 1);
            int craterScales = 0;
            if (craterPresence > 0.01)
                for (double f = CraterFrequency; craterScales < MaxCraterScales && TerrainField.CraterMinRadiusCells / f * radius >= MinCraterRadiusM; f *= 3)
                    craterScales++;

            // Band-limit: no octave finer than MinFeatureM (feature size ≈ radius / frequency).
            double maxFrequency = radius / MinFeatureM;
            int continentOctaves = Octaves(continentFrequency, maxFrequency, 3, 7);
            double mountainFrequency = continentFrequency * 4;
            int mountainOctaves = mountains ? Octaves(mountainFrequency, maxFrequency, 2, 5) : 0;

            double capStart = PolarCapStart(kind, body.EquilibriumTempK, atm != null) + 0.05 * capRoll;
            if (capStart > 0.98) capStart = 1.5;

            Palette pal = Colors(kind, style, toneRoll, hueRoll, brightRoll, body.Albedo, body.Atmosphere?.HasOxygen == true, version);
            double accent = k.AccentMin + (k.AccentMax - k.AccentMin) * accentRoll;
            if (ocean && body.Atmosphere?.HasOxygen != true) accent *= 0.4;

            // Fit the relief under the atmosphere and the ceiling, judged on the bounds the spec will carry (sampled range
            // plus margins).
            double ceiling = Math.Min(atm != null ? MaxReliefOfAtmosphere * atm.DepthM : double.MaxValue, maxSpanM);
            var draft = Build(seed, kind, radius, continentFrequency, continentOctaves, continentGain, continentAmp, mountainFrequency,
                mountainOctaves, mountainAmp, mountainThreshold, craterScales, craterPresence, craterDepth, 0, ocean, capStart, pal, accent,
                0, 0, 0, 1, TerrainField.AllBiomes, version, style, features, landformSet);
            var field = new TerrainField(draft);
            double[] heights = SampleHeights(field);
            Array.Sort(heights);
            ProbeRange(field, heights, out double lo, out double hi);
            double span = (hi - lo) * (1 + 2 * BoundMargin);
            if (span > ceiling)
            {
                double s = ceiling / span;
                continentAmp *= s;
                mountainAmp *= s;
                craterDepth *= s;
                features = features.Scaled(s);
                landformSet = landformSet.Scaled(s);
                draft = Build(seed, kind, radius, continentFrequency, continentOctaves, continentGain, continentAmp, mountainFrequency,
                    mountainOctaves, mountainAmp, mountainThreshold, craterScales, craterPresence, craterDepth, 0, ocean, capStart, pal, accent,
                    0, 0, 0, 1, TerrainField.AllBiomes, version, style, features, landformSet);
                field = new TerrainField(draft);
                heights = SampleHeights(field);
                Array.Sort(heights);
                ProbeRange(field, heights, out lo, out hi);
            }

            // Sea level, bounds and height bands from the sampled heights (the bounds also from the feature probes).
            double margin = (hi - lo) * BoundMargin;
            double offset = -Quantile(heights, ocean ? oceanFraction : 0.02);
            double min = Math.Max(field.RawMinM, lo - margin) + offset;
            double max = Math.Min(field.RawMaxM, hi + margin) + offset;
            double bandLow = ocean ? 0 : Quantile(heights, 0.02) + offset;
            double bandHigh = Quantile(heights, 0.98) + offset;
            if (bandHigh < bandLow + 10) bandHigh = bandLow + 10;

            // List only the biomes that occur: classify the sample directions on the finished surface.
            SurfaceSpec unmasked = Build(seed, kind, radius, continentFrequency, continentOctaves, continentGain, continentAmp, mountainFrequency,
                mountainOctaves, mountainAmp, mountainThreshold, craterScales, craterPresence, craterDepth, offset, ocean, capStart, pal, accent,
                min, max, bandLow, bandHigh, TerrainField.AllBiomes, version, style, features, landformSet);
            int mask = TerrainField.SampledBiomes(new TerrainField(unmasked), SampleCount, MinBiomeShare);

            return Build(seed, kind, radius, continentFrequency, continentOctaves, continentGain, continentAmp, mountainFrequency,
                mountainOctaves, mountainAmp, mountainThreshold, craterScales, craterPresence, craterDepth, offset, ocean, capStart, pal, accent,
                min, max, bandLow, bandHigh, mask, version, style, features, landformSet);
        }

        /// <summary>The lowest and highest of the sorted sample heights and the heights at the field's feature probes.</summary>
        private static void ProbeRange(TerrainField field, double[] sorted, out double lo, out double hi)
        {
            lo = sorted[0];
            hi = sorted[sorted.Length - 1];
            foreach (var (x, y, z) in field.FeatureProbes())
            {
                double h = field.Height(x, y, z);
                if (h < lo) lo = h;
                if (h > hi) hi = h;
            }
        }

        /// <summary>Heights at <see cref="SampleCount"/> Fibonacci-sphere directions.</summary>
        internal static double[] SampleHeights(TerrainField field)
        {
            var h = new double[SampleCount];
            for (int i = 0; i < SampleCount; i++)
            {
                FibonacciDirection(i, SampleCount, out double x, out double y, out double z);
                h[i] = field.Height(x, y, z);
            }
            return h;
        }

        /// <summary>Direction <paramref name="i"/> of <paramref name="n"/> near-even points on the unit sphere (Fibonacci lattice), the same on every runtime.</summary>
        public static void FibonacciDirection(int i, int n, out double x, out double y, out double z)
        {
            const double goldenAngle = 2.39996322972865332; // π (3 − √5)
            y = 1 - 2 * (i + 0.5) / n;
            double r = DetMath.Sqrt(1 - y * y);
            double phi = goldenAngle * i;
            x = r * DetMath.Cos(phi);
            z = r * DetMath.Sin(phi);
        }

        private static double Quantile(double[] sorted, double q)
        {
            int i = (int)(q * (sorted.Length - 1));
            if (i < 0) i = 0;
            if (i > sorted.Length - 1) i = sorted.Length - 1;
            return sorted[i];
        }

        private static int Octaves(double baseFrequency, double maxFrequency, int min, int max)
        {
            int n = 1;
            for (double f = baseFrequency * 2; f <= maxFrequency && n < max; f *= 2) n++;
            return n < min ? min : n;
        }

        private static SurfaceSpec Build(ulong seed, BodyKind kind, double radius, double cf, int co, double cg, double ca, double mf, int mo,
            double ma, double mt, int cs, double cp, double cd, double offset, bool ocean, double capStart, Palette p, double accent,
            double min, double max, double bandLow, double bandHigh, int biomeMask, int version, SurfaceStyle style, SurfaceFeatures features,
            SurfaceLandforms landforms) =>
            new SurfaceSpec(version, kind, seed, radius, cf, co, cg, ca, mf, mo, ma, mt, CraterFrequency, cs, cp, cd, offset, ocean, capStart,
                p.Low, p.Mid, p.High, p.Accent, p.Polar, p.Seabed, accent, min, max, bandLow, bandHigh, biomeMask, style, features, landforms);

        /// <summary>|sin latitude| where ice caps start, from the equilibrium temperature; above 1 = none. Taste.</summary>
        private static double PolarCapStart(BodyKind kind, double tempK, bool hasAtmosphere)
        {
            switch (kind)
            {
                case BodyKind.Ice:
                case BodyKind.IcyMoon:
                case BodyKind.Lava:
                    return 1.5; // already icy, or far too hot
                case BodyKind.Moon:
                    return tempK < 150 ? 0.92 : 1.5;
                default:
                    if (tempK < 180) return 0.75;
                    if (tempK < 230) return 0.83;
                    if (tempK < 275 || (hasAtmosphere && tempK < 290)) return 0.90;
                    return 1.5;
            }
        }

        /// <summary>
        /// The style of a version 2 surface, from its kind, temperature and air, and a draw. Shares are taste; the rest of
        /// each kind stays <see cref="SurfaceStyle.Classic"/>.
        /// </summary>
        internal static SurfaceStyle PickStyle(BodyKind kind, double tempK, bool hasAtmosphere, bool ocean, double roll)
        {
            switch (kind)
            {
                case BodyKind.Rocky:
                    if (tempK >= 500) return roll < 0.35 ? SurfaceStyle.Sulfur : roll < 0.5 ? SurfaceStyle.Carbon : SurfaceStyle.Classic;
                    if (hasAtmosphere)
                        return tempK < 240
                            ? (roll < 0.4 ? SurfaceStyle.IronRed : roll < 0.55 ? SurfaceStyle.Desert : SurfaceStyle.Classic)
                            : (roll < 0.25 ? SurfaceStyle.IronRed : roll < 0.55 ? SurfaceStyle.Desert : SurfaceStyle.Classic);
                    return roll < 0.2 ? SurfaceStyle.IronRed : roll < 0.4 ? SurfaceStyle.Carbon : SurfaceStyle.Classic;
                case BodyKind.Moon:
                    return roll < 0.25 ? SurfaceStyle.DarkRubble : roll < 0.37 ? SurfaceStyle.Sulfur : roll < 0.47 ? SurfaceStyle.Carbon : SurfaceStyle.Classic;
                case BodyKind.Ice:
                    if (tempK < 60) return roll < 0.5 ? SurfaceStyle.Nitrogen : roll < 0.6 ? SurfaceStyle.TigerStripes : SurfaceStyle.Classic;
                    return roll < 0.15 ? SurfaceStyle.TigerStripes : SurfaceStyle.Classic;
                case BodyKind.IcyMoon:
                    if (tempK < 60) return roll < 0.35 ? SurfaceStyle.Nitrogen : roll < 0.6 ? SurfaceStyle.TigerStripes : SurfaceStyle.Classic;
                    return roll < 0.3 ? SurfaceStyle.TigerStripes : SurfaceStyle.Classic;
                case BodyKind.Ocean:
                    return ocean && roll < 0.3 ? SurfaceStyle.Archipelago : SurfaceStyle.Classic;
                default: // Lava: its own look already
                    return SurfaceStyle.Classic;
            }
        }

        /// <summary>
        /// Large features of a version 2 surface (looks phase B3), from the kind, style and air, each type by its own draw
        /// (presence, then count from the same draw). Heights are shares of the body's relief. Taste.
        /// <list type="bullet">
        /// <item>Shield volcanoes on volcanic and Mars-like worlds, and as islands on archipelagos.</item>
        /// <item>Impact basins only where the air is thin (under 1 kPa) and the surface old: not on sulfur, lava, desert or ocean worlds.</item>
        /// <item>Canyon systems (rifts on icy bodies) on rocky and icy worlds.</item>
        /// </list>
        /// </summary>
        internal static SurfaceFeatures PickFeatures(BodyKind kind, SurfaceStyle style, double pressureKPa, double relief,
            double volcanoRoll, double basinRoll, double canyonRoll)
        {
            bool icy = kind == BodyKind.Ice || kind == BodyKind.IcyMoon;
            double volcanoChance, basinChance, canyonChance;
            int volcanoMax, basinMax;
            switch (style)
            {
                case SurfaceStyle.Sulfur: volcanoChance = 0.7; volcanoMax = 5; basinChance = 0; basinMax = 0; canyonChance = 0; break;
                case SurfaceStyle.IronRed: volcanoChance = 0.5; volcanoMax = 3; basinChance = 0.35; basinMax = 2; canyonChance = 0.5; break;
                case SurfaceStyle.Desert: volcanoChance = 0.25; volcanoMax = 2; basinChance = 0; basinMax = 0; canyonChance = 0.35; break;
                case SurfaceStyle.Carbon: volcanoChance = 0.15; volcanoMax = 1; basinChance = 0.4; basinMax = 2; canyonChance = 0.2; break;
                case SurfaceStyle.DarkRubble: volcanoChance = 0; volcanoMax = 0; basinChance = 0.6; basinMax = 3; canyonChance = 0.1; break;
                case SurfaceStyle.Nitrogen: volcanoChance = 0; volcanoMax = 0; basinChance = 0.3; basinMax = 1; canyonChance = 0.2; break;
                case SurfaceStyle.TigerStripes: volcanoChance = 0; volcanoMax = 0; basinChance = 0.2; basinMax = 1; canyonChance = 0; break;
                case SurfaceStyle.Archipelago: volcanoChance = 0.5; volcanoMax = 4; basinChance = 0; basinMax = 0; canyonChance = 0; break;
                default:
                    switch (kind)
                    {
                        case BodyKind.Lava: volcanoChance = 0.6; volcanoMax = 3; basinChance = 0; basinMax = 0; canyonChance = 0.15; break;
                        case BodyKind.Rocky: volcanoChance = pressureKPa > 1 ? 0.3 : 0.1; volcanoMax = 2; basinChance = 0.35; basinMax = 2; canyonChance = 0.25; break;
                        case BodyKind.Moon: volcanoChance = 0; volcanoMax = 0; basinChance = 0.5; basinMax = 2; canyonChance = 0.1; break;
                        case BodyKind.Ice:
                        case BodyKind.IcyMoon: volcanoChance = 0; volcanoMax = 0; basinChance = 0.25; basinMax = 1; canyonChance = 0.3; break;
                        default: volcanoChance = 0; volcanoMax = 0; basinChance = 0; basinMax = 0; canyonChance = 0; break; // ocean
                    }
                    break;
            }
            if (pressureKPa >= 1) basinChance = 0; // weather has filled them
            int volcanoes = Count(volcanoRoll, volcanoChance, volcanoMax);
            int basins = Count(basinRoll, basinChance, basinMax);
            int canyons = Count(canyonRoll, canyonChance, icy ? 2 : 1);
            // Shields stand about twice the ordinary relief (Olympus Mons: 22 km on Mars). Sulfur worlds' many volcanoes
            // are lower; archipelago volcanoes rise from the sea floor.
            double volcanoHeight = relief * (style == SurfaceStyle.Sulfur ? 0.9 : style == SurfaceStyle.Archipelago ? 1.5 : 2.0);
            return new SurfaceFeatures(volcanoes, volcanoes > 0 ? volcanoHeight : 0, basins, basins > 0 ? relief * 0.6 : 0,
                canyons, canyons > 0 ? relief * 0.8 : 0);

            static int Count(double roll, double chance, int max) =>
                chance <= 0 || max <= 0 || roll >= chance ? 0 : Math.Min(max, 1 + (int)(roll / chance * max));
        }

        /// <summary>
        /// Landforms (looks phase B6) for a body, from the kinds asked for, the body's kind, style and air, and one
        /// draw per landform (presence, then count from the same draw, as <see cref="PickFeatures"/>). Sizes are shares of
        /// the body's relief. <paramref name="force"/> treats every draw as a hit (previews); the body rules still apply.
        /// Taste.
        /// <list type="bullet">
        /// <item>Dune seas need air and loose grains: deserts most, red and plain rocky worlds, carbon worlds, and icy worlds
        /// with air (Titan's and Pluto's dunes); never on ocean, lava, sulfur or airless worlds.</item>
        /// <item>Mesas need (or once had) air to erode them: deserts most, red and plain rocky worlds with air.</item>
        /// <item>Rift valleys on rocky, lava, ocean and icy worlds (graben on icy moons), few on old moons; about one body in
        /// twelve in all (<see cref="RiftShare"/>), none on icy bodies that already have B3 rift canyons.</item>
        /// <item>Rayed craters only under 1 kPa of air (rays survive no weather), not on young volcanic worlds, and not on
        /// clean bright ice, where rays do not show (fewer on other icy bodies).</item>
        /// <item>Vent fields only on icy bodies: most on tiger-stripe worlds; dark wind-blown fans where there is air.</item>
        /// <item>Lava lakes only in existing volcanoes: most on lava and sulfur worlds.</item>
        /// </list>
        /// </summary>
        internal static SurfaceLandforms PickLandforms(LandformKinds allowed, bool force, BodyKind kind, SurfaceStyle style, bool hasAir,
            double pressureKPa, bool ocean, double radiusM, double relief, SurfaceFeatures features,
            double duneRoll, double mesaRoll, double riftRoll, double rayRoll, double ventRoll, double lakeRoll)
        {
            bool icy = kind == BodyKind.Ice || kind == BodyKind.IcyMoon;
            bool rocky = kind == BodyKind.Rocky;
            bool wet = kind == BodyKind.Ocean || style == SurfaceStyle.Archipelago;

            double duneChance = 0, mesaChance = 0, riftChance, rayChance = 0, ventChance = 0, lakeChance = 0;
            int duneMax = 0, mesaMax = 0;
            if (hasAir && !wet && kind != BodyKind.Lava && style != SurfaceStyle.Sulfur)
            {
                switch (style)
                {
                    case SurfaceStyle.Desert: duneChance = 0.9; duneMax = 3; mesaChance = 0.7; mesaMax = 3; break;
                    case SurfaceStyle.IronRed: duneChance = 0.5; duneMax = 2; mesaChance = 0.5; mesaMax = 2; break;
                    case SurfaceStyle.Carbon: duneChance = 0.3; duneMax = 2; mesaChance = 0.2; mesaMax = 1; break;
                    case SurfaceStyle.Nitrogen: duneChance = 0.4; duneMax = 2; break;
                    default:
                        if (rocky) { duneChance = 0.3; duneMax = 2; mesaChance = 0.3; mesaMax = 2; }
                        else if (icy && style == SurfaceStyle.Classic) { duneChance = 0.3; duneMax = 2; }
                        break;
                }
            }
            riftChance = RiftChance(kind, style, features);
            if (pressureKPa < 1 && kind != BodyKind.Lava && kind != BodyKind.Ocean && style != SurfaceStyle.Sulfur)
            {
                switch (style)
                {
                    case SurfaceStyle.Carbon: rayChance = 0.6; break;
                    case SurfaceStyle.DarkRubble: rayChance = 0.5; break;
                    case SurfaceStyle.TigerStripes: rayChance = 0; break; // bright rays do not show on clean ice
                    case SurfaceStyle.Nitrogen: rayChance = 0.3; break;
                    default: rayChance = kind == BodyKind.Moon ? 0.7 : icy ? 0.25 : 0.5; break; // rays show least on bright ice
                }
            }
            if (icy) ventChance = style == SurfaceStyle.TigerStripes ? 0.85 : style == SurfaceStyle.Nitrogen ? 0.45 : 0.2;
            if (features.VolcanoCount > 0) lakeChance = kind == BodyKind.Lava ? 0.8 : style == SurfaceStyle.Sulfur ? 0.7 : 0.3;

            int dunes = Has(LandformKinds.DuneSeas) ? Count(duneRoll, duneChance, duneMax) : 0;
            int mesas = Has(LandformKinds.Mesas) ? Count(mesaRoll, mesaChance, mesaMax) : 0;
            int rifts = Has(LandformKinds.RiftValleys) ? Count(riftRoll, riftChance, 2) : 0;
            int rays = Has(LandformKinds.RayedCraters) ? Count(rayRoll, rayChance, 3) : 0;
            int vents = Has(LandformKinds.FrostVents) ? Count(ventRoll, ventChance, 1) : 0;
            int lakes = Has(LandformKinds.LavaLakes) ? Math.Min(features.VolcanoCount, Count(lakeRoll, lakeChance, 2)) : 0;
            if (!(dunes > 0 || mesas > 0 || rifts > 0 || rays > 0 || vents > 0 || lakes > 0)) return SurfaceLandforms.None;

            // Sizes: dunes 25–110 m at the crests, mesas 150–600 m, rift floors 0.3–2.5 km down, fresh craters 3–25 km in
            // radius (about 0.18 deep per diameter, shallower on big bodies), fractures 150–400 m deep.
            double craterRadius = DetMath.Clamp(0.035 * radiusM, 3000, 25_000);
            double craterDepth = Math.Min(0.18 * 2 * craterRadius * (craterRadius > 6000 ? 0.6 : 1), 0.6 * relief);
            return new SurfaceLandforms(
                dunes, dunes > 0 ? DetMath.Clamp(0.035 * relief, 25, 110) : 0,
                mesas, mesas > 0 ? DetMath.Clamp(0.12 * relief, 150, 600) : 0,
                rifts, rifts > 0 ? DetMath.Clamp(0.3 * relief, 300, 2500) : 0,
                rays, rays > 0 ? craterRadius : 0, rays > 0 ? Math.Max(300, craterDepth) : 0,
                vents, vents > 0 ? DetMath.Clamp(0.08 * relief, 150, 400) : 0, vents > 0 && hasAir,
                lakes, lakes > 0 ? 0.3 + 0.3 * (lakeRoll < lakeChance && lakeChance > 0 ? lakeRoll / lakeChance : 0.5) : 0);

            bool Has(LandformKinds k) => (allowed & k) != 0;
            int Count(double roll, double chance, int max) =>
                chance <= 0 || max <= 0 ? 0 : force ? Math.Max(1, Math.Min(max, 1 + (int)(roll * max))) :
                roll >= chance ? 0 : Math.Min(max, 1 + (int)(roll / chance * max));
        }

        /// <summary>
        /// The chance that a body gets rift valleys (looks phase B6; half of those get two): the candidate rules' share by
        /// style and kind, cut to <see cref="RiftShare"/> of it for version 4 (owner: about one body in twelve), so the
        /// bodies that keep a rift are a subset of those the candidate rules gave one. Icy bodies whose B3 canyons are
        /// already "Rifts" get none. Taste.
        /// </summary>
        internal static double RiftChance(BodyKind kind, SurfaceStyle style, SurfaceFeatures features)
        {
            bool icy = kind == BodyKind.Ice || kind == BodyKind.IcyMoon;
            if (icy && features.CanyonCount > 0) return 0;
            double chance;
            switch (style)
            {
                case SurfaceStyle.IronRed: chance = 0.45; break;
                case SurfaceStyle.Archipelago: chance = 0; break;
                case SurfaceStyle.DarkRubble: chance = 0.1; break;
                case SurfaceStyle.Sulfur: chance = 0.15; break;
                case SurfaceStyle.TigerStripes: chance = 0.2; break;
                default:
                    chance = kind == BodyKind.Moon ? 0.15 : kind == BodyKind.Ocean ? 0.2 : kind == BodyKind.Lava ? 0.25 : icy ? 0.35 : 0.3;
                    break;
            }
            return chance * RiftShare;
        }

        /// <summary>A style's changes to its kind's relief, craters and accent (taste). Classic returns the rules unchanged.</summary>
        private static KindRules Styled(KindRules k, SurfaceStyle style)
        {
            switch (style)
            {
                case SurfaceStyle.IronRed:
                    k.AccentMin = 0.45; k.AccentMax = 0.8;
                    break;
                case SurfaceStyle.Desert: // wind-worn: low, smooth, few craters
                    k.ReliefM *= 0.55; k.MountainChance *= 0.6; k.CraterPresence *= 0.5;
                    k.AccentMin = 0.45; k.AccentMax = 0.8;
                    break;
                case SurfaceStyle.Carbon:
                    k.AccentMin = 0.35; k.AccentMax = 0.65;
                    break;
                case SurfaceStyle.Sulfur: // young volcanic plains: craters buried
                    k.CraterPresence *= 0.15;
                    k.AccentMin = 0.5; k.AccentMax = 0.9;
                    break;
                case SurfaceStyle.Nitrogen:
                    k.CraterPresence *= 0.5;
                    k.AccentMin = 0.55; k.AccentMax = 0.9;
                    break;
                case SurfaceStyle.TigerStripes:
                    k.CraterPresence *= 0.7;
                    k.AccentMin = 0.5; k.AccentMax = 0.9;
                    break;
                case SurfaceStyle.DarkRubble: // rough captured rock
                    k.ReliefM *= 1.4; k.CraterPresence = Math.Min(0.95, k.CraterPresence * 1.3); k.CraterDepth *= 1.2;
                    k.AccentMin = 0.35; k.AccentMax = 0.65;
                    break;
            }
            return k;
        }

        private struct KindRules
        {
            public double ReliefM, ContinentShare, MountainChance, MountainShare, CraterPresence, CraterDepth, AccentMin, AccentMax;
        }

        /// <summary>Per-kind relief, ranges and craters (taste; stock bodies span about 6–11 km peak to trough).</summary>
        private static KindRules Rules(BodyKind kind)
        {
            switch (kind)
            {
                case BodyKind.Lava: return new KindRules { ReliefM = 2200, ContinentShare = 1, MountainChance = 0.25, MountainShare = 0.4, CraterPresence = 0.25, CraterDepth = 0.6, AccentMin = 0.25, AccentMax = 0.5 };
                case BodyKind.Ice: return new KindRules { ReliefM = 2800, ContinentShare = 1, MountainChance = 0.6, MountainShare = 0.35, CraterPresence = 0.45, CraterDepth = 0.8, AccentMin = 0.2, AccentMax = 0.5 };
                case BodyKind.Ocean: return new KindRules { ReliefM = 4000, ContinentShare = 1, MountainChance = 0.8, MountainShare = 0.6, CraterPresence = 0.1, CraterDepth = 0.4, AccentMin = 0.5, AccentMax = 0.9 };
                case BodyKind.Moon: return new KindRules { ReliefM = 3800, ContinentShare = 0.25, MountainChance = 0.3, MountainShare = 0.3, CraterPresence = 0.75, CraterDepth = 1.8, AccentMin = 0.3, AccentMax = 0.6 };
                case BodyKind.IcyMoon: return new KindRules { ReliefM = 2800, ContinentShare = 0.35, MountainChance = 0.5, MountainShare = 0.3, CraterPresence = 0.6, CraterDepth = 1.4, AccentMin = 0.3, AccentMax = 0.6 };
                default: return new KindRules { ReliefM = 4500, ContinentShare = 1, MountainChance = 0.7, MountainShare = 0.5, CraterPresence = 0.55, CraterDepth = 1.0, AccentMin = 0.1, AccentMax = 0.35 };
            }
        }

        private struct Palette
        {
            public SurfaceColor Low, Mid, High, Accent, Polar, Seabed;
        }

        /// <summary>Base colours per kind or style, mixed by a tone draw, shifted in hue and scaled by albedo. Taste.</summary>
        private static Palette Colors(BodyKind kind, SurfaceStyle style, double tone, double hue, double bright, double albedo, bool oxygen, int version)
        {
            Palette p;
            var polar = new SurfaceColor(0.92, 0.94, 0.97);
            var seabed = new SurfaceColor(0.26, 0.29, 0.28);
            switch (style)
            {
                case SurfaceStyle.IronRed: // rust plains, dark basalt maria
                    p = Mix(tone, C(0.36, 0.20, 0.13), C(0.52, 0.30, 0.18), C(0.66, 0.46, 0.32),
                                  C(0.44, 0.25, 0.15), C(0.60, 0.37, 0.22), C(0.72, 0.55, 0.40), C(0.20, 0.14, 0.11));
                    break;
                case SurfaceStyle.Desert: // sand, dark rock on the uplands
                    p = Mix(tone, C(0.62, 0.50, 0.34), C(0.74, 0.62, 0.44), C(0.80, 0.72, 0.56),
                                  C(0.66, 0.48, 0.30), C(0.78, 0.60, 0.40), C(0.86, 0.72, 0.52), C(0.30, 0.24, 0.19));
                    break;
                case SurfaceStyle.Carbon: // near-black, paler dust in the lowlands
                    p = Mix(tone, C(0.10, 0.10, 0.10), C(0.15, 0.14, 0.13), C(0.22, 0.21, 0.19),
                                  C(0.12, 0.10, 0.09), C(0.18, 0.15, 0.13), C(0.26, 0.22, 0.19), C(0.32, 0.30, 0.27));
                    break;
                case SurfaceStyle.Sulfur: // yellow and orange plains, white frost on the heights, black calderas
                    p = Mix(tone, C(0.70, 0.62, 0.30), C(0.80, 0.72, 0.38), C(0.86, 0.82, 0.58),
                                  C(0.72, 0.50, 0.24), C(0.82, 0.62, 0.30), C(0.88, 0.78, 0.54), C(0.12, 0.09, 0.07));
                    break;
                case SurfaceStyle.Nitrogen: // tholin-red uplands, bright nitrogen ice in the lowlands
                    p = Mix(tone, C(0.55, 0.36, 0.24), C(0.66, 0.48, 0.34), C(0.74, 0.60, 0.48),
                                  C(0.48, 0.30, 0.22), C(0.60, 0.42, 0.30), C(0.70, 0.56, 0.45), C(0.93, 0.91, 0.87));
                    break;
                case SurfaceStyle.TigerStripes: // clean ice, blue-grey fractures (version 4: a muted blue-grey, less saturated)
                    p = Mix(tone, C(0.84, 0.87, 0.90), C(0.90, 0.92, 0.94), C(0.95, 0.96, 0.97),
                                  C(0.80, 0.84, 0.88), C(0.87, 0.90, 0.93), C(0.93, 0.95, 0.97),
                                  version >= 4 ? C(0.53, 0.60, 0.65) : C(0.40, 0.55, 0.66));
                    break;
                case SurfaceStyle.DarkRubble: // dark captured rock
                    p = Mix(tone, C(0.20, 0.19, 0.18), C(0.26, 0.25, 0.23), C(0.33, 0.31, 0.29),
                                  C(0.24, 0.20, 0.17), C(0.30, 0.25, 0.21), C(0.38, 0.32, 0.27), C(0.12, 0.11, 0.10));
                    break;
                default: // Classic and Archipelago: the kind's colours
                    p = KindColors(kind, tone, oxygen);
                    break;
            }
            double b = DetMath.Clamp(0.85 + 0.6 * (albedo - 0.3), 0.7, 1.2) * (1 + 0.08 * bright);
            p.Low = Shift(p.Low, hue, b);
            p.Mid = Shift(p.Mid, hue, b);
            p.High = Shift(p.High, hue, b);
            p.Accent = Shift(p.Accent, hue, 1);
            p.Polar = polar;
            p.Seabed = seabed;
            return p;
        }

        private static Palette KindColors(BodyKind kind, double tone, bool oxygen)
        {
            Palette p;
            switch (kind)
            {
                case BodyKind.Lava:
                    p = Mix(tone, C(0.13, 0.12, 0.12), C(0.24, 0.22, 0.21), C(0.42, 0.38, 0.35),
                                  C(0.18, 0.14, 0.12), C(0.30, 0.25, 0.21), C(0.47, 0.40, 0.34), C(0.52, 0.19, 0.06));
                    break;
                case BodyKind.Ice:
                    p = Mix(tone, C(0.70, 0.76, 0.82), C(0.82, 0.86, 0.90), C(0.93, 0.95, 0.97),
                                  C(0.74, 0.66, 0.56), C(0.84, 0.78, 0.70), C(0.93, 0.90, 0.86), C(0.42, 0.38, 0.36));
                    break;
                case BodyKind.Ocean:
                    p = oxygen
                        ? Mix(tone, C(0.42, 0.38, 0.28), C(0.50, 0.46, 0.38), C(0.60, 0.58, 0.55),
                                    C(0.48, 0.36, 0.25), C(0.56, 0.45, 0.35), C(0.64, 0.60, 0.56), C(0.22, 0.36, 0.16))
                        : Mix(tone, C(0.40, 0.38, 0.35), C(0.50, 0.48, 0.45), C(0.62, 0.60, 0.58),
                                    C(0.46, 0.33, 0.24), C(0.56, 0.42, 0.32), C(0.66, 0.56, 0.48), C(0.30, 0.30, 0.28));
                    break;
                case BodyKind.Moon:
                    p = Mix(tone, C(0.40, 0.40, 0.39), C(0.50, 0.49, 0.47), C(0.62, 0.61, 0.59),
                                  C(0.44, 0.40, 0.36), C(0.54, 0.50, 0.45), C(0.66, 0.62, 0.57), C(0.26, 0.26, 0.26));
                    break;
                case BodyKind.IcyMoon:
                    p = Mix(tone, C(0.62, 0.62, 0.64), C(0.78, 0.78, 0.80), C(0.89, 0.89, 0.91),
                                  C(0.62, 0.56, 0.48), C(0.75, 0.70, 0.62), C(0.86, 0.83, 0.78), C(0.50, 0.40, 0.30));
                    break;
                default: // Rocky: grey basalt to rusty iron oxide
                    p = Mix(tone, C(0.42, 0.41, 0.39), C(0.52, 0.51, 0.49), C(0.63, 0.62, 0.60),
                                  C(0.50, 0.29, 0.19), C(0.61, 0.39, 0.26), C(0.70, 0.53, 0.41), C(0.24, 0.22, 0.21));
                    break;
            }
            return p;
        }

        private static Palette Mix(double t, SurfaceColor lowA, SurfaceColor midA, SurfaceColor highA,
            SurfaceColor lowB, SurfaceColor midB, SurfaceColor highB, SurfaceColor accent) =>
            new Palette
            {
                Low = SurfaceColor.Lerp(lowA, lowB, t),
                Mid = SurfaceColor.Lerp(midA, midB, t),
                High = SurfaceColor.Lerp(highA, highB, t),
                Accent = accent,
            };

        private static SurfaceColor Shift(SurfaceColor c, double hue, double brightness) =>
            new SurfaceColor(c.R * (1 + 0.05 * hue), c.G, c.B * (1 - 0.05 * hue)).Scaled(brightness);

        private static SurfaceColor C(double r, double g, double b) => new SurfaceColor(r, g, b);
    }
}
