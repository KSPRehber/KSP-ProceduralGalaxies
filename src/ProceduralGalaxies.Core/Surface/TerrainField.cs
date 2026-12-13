using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Noise;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.Surface
{
    /// <summary>One point of a surface: height, vertex colour (alpha = the shader's height band) and biome.</summary>
    public struct SurfaceSample
    {
        /// <summary>Metres above the body radius.</summary>
        public double Height;
        public float R, G, B;
        /// <summary>Normalised height band for the terrain shader: 0 = low detail band, 1 = high band.</summary>
        public float A;
        /// <summary>Index into <see cref="TerrainField.Biomes"/>.</summary>
        public int Biome;
        /// <summary>
        /// How much the ground glows, 0–1 (P5 step 9): the hot cores of a lava world's channels; 0 elsewhere and on every
        /// other kind. Cosmetic and new: heights, colours and biomes do not depend on it.
        /// </summary>
        public float Glow;
    }

    /// <summary>The biome categories a surface can have. Display names depend on the body kind.</summary>
    public enum BiomeCategory
    {
        Water,
        Shores,
        Poles,
        Craters,
        Mountains,
        Lowlands,
        Midlands,
        Highlands,
        /// <summary>Canyon floors (looks phase B3).</summary>
        Canyons,
        /// <summary>Volcano flanks and calderas (looks phase B3).</summary>
        Volcanoes,
        /// <summary>Impact basin floors (looks phase B3).</summary>
        Basins,
        /// <summary>Dune seas (looks phase B6).</summary>
        Dunes,
        /// <summary>Mesa fields: plateaus, cliffs and their aprons (looks phase B6).</summary>
        Mesas,
        /// <summary>Rift valley floors (looks phase B6).</summary>
        RiftFloor,
        /// <summary>Fresh rayed craters, their ejecta blankets and rays (looks phase B6).</summary>
        Rays,
        /// <summary>Vent fields on icy bodies (looks phase B6).</summary>
        Vents,
        /// <summary>Caldera lava lakes (looks phase B6).</summary>
        LavaLake,
    }

    /// <summary>
    /// A body's surface as one pure function of direction. Every consumer uses it: PQS quads, <c>GetSurfaceHeight</c>
    /// (physics and landed placement), the scaled mesh, scaled textures, the biome map and the tests.
    /// <para>Directions are unit vectors in the body's local frame, +y north, as PQS and the scaled mesh use them
    /// (research 15 §10): stock latitude = asin(y), longitude = atan2(z, x).</para>
    /// <para>Immutable and thread-safe; no allocation per call; only <c>+ − × ÷</c>, floor and sqrt. Heights stay inside
    /// [<see cref="SurfaceSpec.MinHeightM"/>, <see cref="SurfaceSpec.MaxHeightM"/>].</para>
    /// </summary>
    public sealed partial class TerrainField
    {
        private const double Lacunarity = 2.0;
        private const double MountainGain = 0.5;
        private const double ColorNoiseFrequency = 18;
        /// <summary>Low-frequency noise for colour and biome patterns (lava channels, icy lineae, biome edges).</summary>
        private const double PatternNoiseFrequency = 5;
        /// <summary>Every biome category; the mask of a spec built before its biomes were sampled.</summary>
        public const int AllBiomes = (1 << CategoryCount) - 1;
        private const int CategoryCount = (int)BiomeCategory.LavaLake + 1;
        /// <summary>
        /// Feature biomes are listed from this share of the sample directions (the others from the generator's 0.5 %): a
        /// canyon system covers well under 1 % of a body.
        /// </summary>
        private const double FeatureBiomeShare = 0.0015;
        private const ulong FeatureStream = 20;
        private const int BandBiomes = (1 << (int)BiomeCategory.Lowlands) | (1 << (int)BiomeCategory.Midlands) | (1 << (int)BiomeCategory.Highlands);
        /// <summary>Range of crater radii in cells: 0.37 × (1 + RimWidth) stays within half a cell.</summary>
        internal const double CraterMinRadiusCells = 0.08, CraterMaxRadiusCells = 0.37;
        /// <summary>Only craters of the two largest scales count as the "Craters" biome.</summary>
        private const int BiomeCraterScales = 2;

        private readonly SurfaceSpec _s;
        private readonly GradientNoise3 _continents, _mountains, _color, _pattern;
        private readonly CraterField[] _craters;
        private readonly double _radius;
        private readonly double _bandScale;
        private readonly double _shoreM;
        private readonly bool _clamp;
        private readonly int[] _biomeOf = new int[CategoryCount];
        private readonly Dome[] _volcanoes;
        private readonly Bowl[] _basins;
        private readonly Trough[] _troughs;
        /// <summary>Lava and sulfur worlds: every summit caldera glows (B3). Not lava lakes, which glow on their own.</summary>
        private readonly bool _hotCalderas;

        public TerrainField(SurfaceSpec spec) : this(spec, null) { }

        /// <summary>
        /// The field of <paramref name="spec"/>; from surface version 5 its selected features are composed from
        /// <paramref name="registry"/> (null: the Core registry, <see cref="Features.FeatureRegistry.Default"/>; tests and tools
        /// pass stub registries). Versions 1-4 never compose (surface features W6, <c>TerrainComposed.cs</c>).
        /// </summary>
        public TerrainField(SurfaceSpec spec, Features.FeatureRegistry? registry)
        {
            _s = spec ?? throw new ArgumentNullException(nameof(spec));
            _radius = spec.RadiusM;
            _continents = new GradientNoise3(AddressHash.Combine(spec.Seed, 1));
            _mountains = new GradientNoise3(AddressHash.Combine(spec.Seed, 2));
            _color = new GradientNoise3(AddressHash.Combine(spec.Seed, 3));
            _pattern = new GradientNoise3(AddressHash.Combine(spec.Seed, 4));
            int scales = spec.HasCraters ? spec.CraterScales : 0;
            _craters = new CraterField[scales];
            double f = spec.CraterFrequency;
            for (int i = 0; i < scales; i++)
            {
                _craters[i] = new CraterField(AddressHash.Combine(spec.Seed, 10 + (ulong)i), f, CraterPresenceAt(spec.CraterPresence, i),
                    CraterMinRadiusCells, CraterMaxRadiusCells, Math.Min(MaxDepthRatio, CraterDepthRatioAt(i) * spec.CraterDepthScale));
                f *= 3;
            }
            PlaceFeatures(spec, out _volcanoes, out _basins, out _troughs);
            _hotCalderas = spec.Kind == BodyKind.Lava || spec.Style == SurfaceStyle.Sulfur;
            _lf = PlaceLandforms(spec);
            double band = spec.BandHighM - spec.BandLowM;
            _bandScale = band > 1 ? 1 / band : 1;
            _shoreM = Math.Max(15, 0.02 * Math.Max(0, spec.BandHighM));
            _clamp = spec.MaxHeightM > spec.MinHeightM;
            _pipe = ComposePipeline(spec, registry, out _pipeRaw, out _pipeEval); // surface features W6: null before version 5

            var names = new List<string>();
            for (int i = 0; i < _biomeOf.Length; i++)
            {
                var c = (BiomeCategory)i;
                if (!Listed(spec, c)) { _biomeOf[i] = -1; continue; }
                _biomeOf[i] = names.Count;
                names.Add(BiomeName(spec.Kind, spec.Style, c));
            }
            Biomes = Array.AsReadOnly(names.ToArray());
        }

        public SurfaceSpec Spec => _s;

        /// <summary>The category of biome index <paramref name="biome"/> (an index into <see cref="Biomes"/>).</summary>
        public BiomeCategory CategoryOf(int biome)
        {
            for (int c = 0; c < _biomeOf.Length; c++) if (_biomeOf[c] == biome) return (BiomeCategory)c;
            return BiomeCategory.Midlands;
        }

        /// <summary>Biome display names, in a fixed order per spec. <see cref="SurfaceSample.Biome"/> indexes this list.</summary>
        public IReadOnlyList<string> Biomes { get; }

        /// <summary>
        /// Lowest raw height (before the sea-level offset) any direction can give, in metres. From version 5 the composed
        /// stages' bound (<c>TerrainComposed.cs</c>), which equals this one when no feature adds height or replaces a term.
        /// </summary>
        public double RawMinM
        {
            get
            {
                if (_pipe != null) return _pipe.RawMinM; // surface features W6: through the composed stages
                double m = -_s.ContinentAmplitudeM;
                foreach (CraterField c in _craters) m -= CraterField.FloorDepth * c.MaxDepth * _radius;
                foreach (Dome v in _volcanoes) m -= v.Dc;
                foreach (Bowl b in _basins) m -= b.D;
                double canyon = 0;
                foreach (Trough t in _troughs) if (t.D > canyon) canyon = t.D;
                return m - canyon - (_lf != null ? _lf.Down : 0);
            }
        }

        /// <summary>Highest raw height (before the sea-level offset) any direction can give, in metres (from version 5, composed).</summary>
        public double RawMaxM
        {
            get
            {
                if (_pipe != null) return _pipe.RawMaxM; // surface features W6: through the composed stages
                double m = _s.ContinentAmplitudeM + (_s.HasMountains ? _s.MountainAmplitudeM : 0);
                foreach (CraterField c in _craters) m += CraterField.RimHeight * c.MaxDepth * _radius;
                foreach (Dome v in _volcanoes) m += v.H;
                foreach (Bowl b in _basins) m += BasinRing * b.D;
                return m + (_lf != null ? _lf.Up : 0);
            }
        }

        /// <summary>Height in metres above the body radius at unit direction (x, y, z).</summary>
        public double Height(double x, double y, double z)
        {
            double h = _pipeRaw ? RawPipe(x, y, z, out Marks mk) : Raw(x, y, z, out mk); // surface features W6: version 5+ composes
            return Bound(h + _s.SeaLevelOffsetM);
        }

        /// <summary>Height, colour, height band and biome at unit direction (x, y, z).</summary>
        public SurfaceSample Sample(double x, double y, double z)
        {
            SurfaceSample result = _pipeEval ? EvaluatePipe(x, y, z, out BiomeCategory cat, false, out _) : Evaluate(x, y, z, out cat, false, out _); // W6
            result.Biome = BiomeIndex(cat, result.A);
            return result;
        }

        /// <summary>
        /// <see cref="Sample(double, double, double)"/> plus what the ground is made of there (texture plan step 2): the
        /// <see cref="GroundMaterial"/> weights the ground map bakes for the ground shader. The sample is the same, bit for bit.
        /// </summary>
        public SurfaceSample Sample(double x, double y, double z, out GroundMaterial material)
        {
            SurfaceSample result = _pipeEval ? EvaluatePipe(x, y, z, out BiomeCategory cat, true, out material) : Evaluate(x, y, z, out cat, true, out material); // W6
            result.Biome = BiomeIndex(cat, result.A);
            return result;
        }

        private int BiomeIndex(BiomeCategory cat, float band)
        {
            int index = _biomeOf[(int)cat];
            return index >= 0 ? index : _biomeOf[(int)BandCategory(band)];
        }

        /// <summary>
        /// The biome categories that cover at least <paramref name="minShare"/> of <paramref name="n"/> Fibonacci
        /// directions, plus the three height bands, as a <see cref="SurfaceSpec.BiomeMask"/>.
        /// </summary>
        internal static int SampledBiomes(TerrainField field, int n, double minShare)
        {
            var count = new int[CategoryCount];
            for (int i = 0; i < n; i++)
            {
                SurfaceGenerator.FibonacciDirection(i, n, out double x, out double y, out double z);
                field.EvaluateAny(x, y, z, out BiomeCategory cat, false, out _);
                count[(int)cat]++;
            }
            int mask = BandBiomes;
            for (int c = 0; c < count.Length; c++)
                if (count[c] >= (c >= (int)BiomeCategory.Canyons ? FeatureBiomeShare : minShare) * n && count[c] > 0) mask |= 1 << c;
            // A feature too small for the sample still gets its biome where it is plainly there.
            foreach (var (x, y, z) in field.FeatureProbes())
            {
                field.EvaluateAny(x, y, z, out BiomeCategory cat, false, out _);
                if (cat >= BiomeCategory.Canyons) mask |= 1 << (int)cat;
            }
            return mask;
        }

        private SurfaceSample Evaluate(double x, double y, double z, out BiomeCategory cat, bool wantMaterial, out GroundMaterial material)
        {
            // Surface features W6: a field whose features only move heights evaluates here, over the composed heights.
            double h = Bound((_pipeRaw ? RawPipe(x, y, z, out Marks mk) : Raw(x, y, z, out mk)) + _s.SeaLevelOffsetM);
            double c = mk.C, ridge = mk.Ridge, bowl = mk.Bowl, bigBowl = mk.BigBowl;
            double band = (h - _s.BandLowM) * _bandScale;
            if (band < 0) band = 0;
            else if (band > 1) band = 1;
            double v = _color.Sample(x * ColorNoiseFrequency, y * ColorNoiseFrequency, z * ColorNoiseFrequency);
            double n = _pattern.Sample(x * PatternNoiseFrequency, y * PatternNoiseFrequency, z * PatternNoiseFrequency);
            double lat = y < 0 ? -y : y;

            SurfaceColor col = band < 0.5
                ? SurfaceColor.Lerp(_s.LowColor, _s.MidColor, band * 2)
                : SurfaceColor.Lerp(_s.MidColor, _s.HighColor, (band - 0.5) * 2);
            col = _s.Style == SurfaceStyle.Classic ? Accent(col, band, v, n, c, h) : StyleAccent(col, band, v, n, c, h, y);
            if (bowl > 0) col = col.Scaled(1 - 0.12 * bowl);
            if (mk.Basin > 0) col = SurfaceColor.Lerp(col, _s.LowColor.Scaled(0.8), 0.45 * mk.Basin);   // mare-dark floors
            if (mk.Volcano > 0) col = SurfaceColor.Lerp(col, _s.LowColor.Scaled(0.7), 0.4 * mk.Volcano).Scaled(1 - 0.25 * mk.Caldera); // fresh basalt
            if (mk.Canyon > 0) col = col.Scaled(1 - 0.22 * mk.Canyon);                                 // shaded floors
            if (_lf != null) col = LandformColor(col, mk, v);
            col = col.Scaled(1 + 0.07 * v);

            bool polar = false;
            double cap = 0;
            if (_s.HasPolarCaps && !(_s.HasOcean && h < 0))
            {
                // A ragged edge: large-scale relief and finer noise push the cap line around.
                double p = (lat + 0.25 * c + 0.06 * v - _s.PolarCapStart) * 12;
                if (p > 0)
                {
                    if (p > 1) p = 1;
                    cap = p * p * (3 - 2 * p);
                    col = SurfaceColor.Lerp(col, _s.PolarColor, cap);
                    polar = p > 0.5;
                }
            }
            if (_s.HasOcean && h < 0)
            {
                double depth = -h * _bandScale * 2;
                if (depth > 1) depth = 1;
                col = SurfaceColor.Lerp(col, _s.SeabedColor, 0.5 + 0.5 * depth);
            }
            double lakeGlow = 0;
            if (mk.Lake > 0) col = LakeColor(col, mk, x, y, z, out lakeGlow);

            if (_s.HasOcean && h < 0) cat = BiomeCategory.Water;
            else if (_s.HasOcean && h < _shoreM) cat = BiomeCategory.Shores;
            else if (polar) cat = BiomeCategory.Poles;
            else if (mk.Lake > 0.5) cat = BiomeCategory.LavaLake;
            else if (mk.RayCrater > 0.5) cat = BiomeCategory.Rays;
            else if (mk.Canyon > 0.5) cat = BiomeCategory.Canyons;
            else if (mk.Rift > 0.5) cat = BiomeCategory.RiftFloor;
            else if (mk.Volcano > 0.3) cat = BiomeCategory.Volcanoes;
            else if (mk.Basin > 0.35) cat = BiomeCategory.Basins;
            else if (mk.Vent > 0.5) cat = BiomeCategory.Vents;
            else if (mk.Mesa > 0.5) cat = BiomeCategory.Mesas;
            else if (mk.Dune > 0.5) cat = BiomeCategory.Dunes;
            else if (_s.HasCraters && bigBowl > 0.15) cat = BiomeCategory.Craters;
            else if (_s.HasMountains && ridge > 0.45) cat = BiomeCategory.Mountains;
            else if (mk.Ray > 0.45) cat = BiomeCategory.Rays;
            else cat = BandCategory(band + 0.18 * n); // the low-frequency noise breaks up height-contour rings

            double glow = Math.Max(_s.Kind == BodyKind.Lava ? LavaGlow(band, v, n) : _s.Style == SurfaceStyle.Sulfur ? CalderaGlow(v, n) : 0,
                _hotCalderas ? 0.8 * mk.Caldera : 0); // volcanic worlds: lava lakes in the summit calderas
            if (lakeGlow > glow) glow = lakeGlow;
            material = wantMaterial ? Material(mk, cap) : default;
            return new SurfaceSample
            {
                Height = h,
                R = Channel(col.R),
                G = Channel(col.G),
                B = Channel(col.B),
                A = Channel(band),
                Glow = (float)glow,
            };
        }

        private static BiomeCategory BandCategory(double band) =>
            band < 0.33 ? BiomeCategory.Lowlands : band < 0.66 ? BiomeCategory.Midlands : BiomeCategory.Highlands;

        /// <summary>What colour and biomes reuse from <see cref="Raw"/>.</summary>
        private struct Marks
        {
            /// <summary>The large-scale value, the ridge strength, and how deep inside a crater the point is (any scale, and the largest scales only).</summary>
            public double C, Ridge, Bowl, BigBowl;
            /// <summary>Feature presence, 0–1: on a volcano (1 at the summit), in its caldera, on a basin floor, in a canyon.</summary>
            public double Volcano, Caldera, Basin, Canyon;
            /// <summary>
            /// Landforms (B6), 0–1: sand cover and dune crest share; near a mesa, on its walls (and where in the cliff), on
            /// its caprock; on a rift floor or scarp; ray brightness and fresh crater; vent field, fracture, fan; lava lake.
            /// </summary>
            public double Dune, DuneCrest, Mesa, MesaWall, MesaStrata, MesaCap, Rift, RiftScarp, Ray, RayCrater, Vent, Stripe, Fan, Lake;
            /// <summary>Version 4 detail, 0–1: mesa talus and washes, rift shoulders and floor washes; mesa and rift floor tone (−1…1).</summary>
            public double MesaTalus, MesaWash, MesaTone, RiftShoulder, RiftWash, RiftTone;
            /// <summary>Metres above the plain of the strongest mesa field here, everywhere in it (H x cliff): the ground map's strata height.</summary>
            public double MesaLevel;
            /// <summary>Lava depth in metres; share of the detail relief flattened so far, and that relief once computed.</summary>
            public double LakeDepth, Flat, DetailM;
            public bool HasDetail;
        }

        /// <summary>
        /// Raw height (before the sea-level offset), plus what colour and biomes reuse: today's terms. A composed field's heights
        /// come from <c>RawPipe</c>, and the callers that can meet one test <c>_pipeRaw</c> themselves (surface features W6).
        /// </summary>
        private double Raw(double x, double y, double z, out Marks mk)
        {
            mk = default;
            double cf = _s.ContinentFrequency;
            double c = _continents.Fbm(x * cf, y * cf, z * cf, _s.ContinentOctaves, Lacunarity, _s.ContinentGain);
            mk.C = c;
            double h = c * _s.ContinentAmplitudeM;
            double ridge = 0;
            if (_s.HasMountains)
            {
                double m = (c - _s.MountainThreshold) * 4;
                if (m > 0)
                {
                    if (m > 1) m = 1;
                    m = m * m * (3 - 2 * m);
                    double mf = _s.MountainFrequency;
                    ridge = m * _mountains.Ridged(x * mf, y * mf, z * mf, _s.MountainOctaves, Lacunarity, MountainGain);
                    h += ridge * _s.MountainAmplitudeM;
                }
            }
            mk.Ridge = ridge;
            if (_basins.Length > 0) h = Basins(x, y, z, h, ref mk);
            if (_volcanoes.Length > 0) h += Volcanoes(x, y, z, ref mk);
            if (_troughs.Length > 0) h -= Canyons(x, y, z, ref mk);
            if (_lf != null) h = LandformsBeforeCraters(x, y, z, h, ref mk);
            double bowl = 0, bigBowl = 0, craters = 0;
            for (int i = 0; i < _craters.Length; i++)
            {
                double ch = _craters[i].Evaluate(x, y, z, out double b) * _radius;
                h += ch;
                craters += ch;
                if (b > bowl) bowl = b;
                if (i < BiomeCraterScales && b > bigBowl) bigBowl = b;
            }
            mk.Bowl = bowl;
            mk.BigBowl = bigBowl;
            if (_lf != null) h = LandformsAfterCraters(x, y, z, h, craters, ref mk);
            return h;
        }

        // ---- Large features (looks phase B3) ----

        /// <summary>A shield volcano: centre, radius (chord), height, caldera radius and depth.</summary>
        private struct Dome
        {
            public double X, Y, Z, R, H, Rc, Dc, MinDot;
        }

        /// <summary>An impact basin: centre, radius (chord) and floor depth.</summary>
        private struct Bowl
        {
            public double X, Y, Z, R, D, MinDot;
        }

        /// <summary>
        /// One trough of a canyon system along a great circle: centre C, tangent T, normal N = C × T, sin of the half
        /// length, width (chord), depth, wiggle phases. A branch starts at its parent (e = −1) and tapers only at its far end.
        /// </summary>
        private struct Trough
        {
            public double Cx, Cy, Cz, Tx, Ty, Tz, Nx, Ny, Nz, SinL, W, D, P1, P2;
            public bool Branch;
        }

        /// <summary>Outer ring height as a share of the basin depth; an inner ring at 0.55 R is lower.</summary>
        private const double BasinRing = 0.3, BasinInnerRing = 0.12;

        private double Basins(double x, double y, double z, double h, ref Marks mk)
        {
            double floorMax = 0, sum = 0;
            foreach (Bowl b in _basins)
            {
                double dot = x * b.X + y * b.Y + z * b.Z;
                if (dot < b.MinDot) continue;
                double s = DetMath.Sqrt(Math.Max(0, 2 - 2 * dot)) / b.R;
                double floor = 0;
                if (s < 1)
                {
                    floor = 1 - s * s;
                    floor *= floor;
                }
                double u = (s - 1) / 0.12, ring = u > -1 && u < 1 ? (1 - u * u) * (1 - u * u) : 0;
                double w = (s - 0.55) / 0.07, inner = w > -1 && w < 1 ? (1 - w * w) * (1 - w * w) : 0;
                sum += b.D * (BasinRing * ring + BasinInnerRing * inner - floor);
                if (floor > floorMax) floorMax = floor;
            }
            mk.Basin = floorMax;
            return h * (1 - 0.5 * floorMax) + sum; // old relief half buried under the floor
        }

        private double Volcanoes(double x, double y, double z, ref Marks mk)
        {
            double add = 0;
            foreach (Dome v in _volcanoes)
            {
                double dot = x * v.X + y * v.Y + z * v.Z;
                if (dot < v.MinDot) continue;
                double chord2 = Math.Max(0, 2 - 2 * dot);
                double t = 1 - chord2 / (v.R * v.R);
                if (t <= 0) continue;
                add += v.H * t * DetMath.Sqrt(t); // (1 − s²)^1.5: a broad dome, flat at the summit and the foot
                if (t > mk.Volcano) mk.Volcano = t;
                double k = (1 - DetMath.Sqrt(chord2) / v.Rc) * 3;
                if (k <= 0) continue;
                if (k > 1) k = 1;
                k = k * k * (3 - 2 * k);
                add -= v.Dc * k; // steep-walled, flat-floored caldera
                if (k > mk.Caldera) mk.Caldera = k;
            }
            return add;
        }

        private double Canyons(double x, double y, double z, ref Marks mk)
        {
            double deepest = 0, share = 0;
            foreach (Trough t in _troughs)
            {
                double q = x * t.Nx + y * t.Ny + z * t.Nz;
                if (q > 1.6 * t.W || q < -1.6 * t.W) continue;
                if (x * t.Cx + y * t.Cy + z * t.Cz <= 0) continue;
                double e = (x * t.Tx + y * t.Ty + z * t.Tz) / t.SinL;
                if (e <= -1 || e >= 1) continue;
                double wig = t.W * (0.35 * DetMath.Sin(e * 5 + t.P1) + 0.15 * DetMath.Sin(e * 13 + t.P2));
                double u = (q - wig) / t.W;
                if (u < 0) u = -u;
                if (u >= 1) continue;
                double w = (1 - u) * 2.5; // flat floor over the middle 60 %, then the walls
                if (w > 1) w = 1;
                w = w * w * (3 - 2 * w);
                double te = (1 - (t.Branch ? e : (e < 0 ? -e : e))) * 5;
                if (te > 1) te = 1;
                te = te * te * (3 - 2 * te);
                double k = w * te;
                if (t.D * k > deepest) deepest = t.D * k; // where troughs meet, the deeper one wins
                if (k > share) share = k;
            }
            mk.Canyon = share;
            return deepest;
        }

        /// <summary>Places the spec's features from its seed (stream 20, fixed draw order: volcanoes, basins, canyons).</summary>
        private static void PlaceFeatures(SurfaceSpec spec, out Dome[] volcanoes, out Bowl[] basins, out Trough[] troughs)
        {
            SurfaceFeatures f = spec.Features;
            double r = Math.Max(1, spec.RadiusM);
            var d = new Draw(AddressHash.Combine(spec.Seed, FeatureStream));
            double small = spec.Style == SurfaceStyle.Sulfur ? 0.6 : 1; // Io's many volcanoes are small
            volcanoes = new Dome[f.VolcanoCount];
            for (int i = 0; i < volcanoes.Length; i++)
            {
                RandomDirection(ref d, out double x, out double y, out double z);
                double R = Clamp(d.Range(0.05, 0.12) * small, 10_000 / r, 0.3);
                var v = new Dome { X = x, Y = y, Z = z, R = R, H = f.VolcanoHeightM * d.Range(0.6, 1.2) };
                v.Rc = Math.Max(R * d.Range(0.1, 0.18), 2_000 / r);
                v.Dc = v.H * d.Range(0.08, 0.16);
                v.MinDot = 1 - 0.5 * R * R;
                volcanoes[i] = v;
            }
            basins = new Bowl[f.BasinCount];
            for (int i = 0; i < basins.Length; i++)
            {
                RandomDirection(ref d, out double x, out double y, out double z);
                double R = d.Range(0.25, 0.5);
                double reach = 1.15 * R;
                basins[i] = new Bowl { X = x, Y = y, Z = z, R = R, D = f.BasinDepthM * d.Range(0.6, 1.2), MinDot = 1 - 0.5 * reach * reach };
            }
            var list = new List<Trough>();
            for (int i = 0; i < f.CanyonCount; i++)
            {
                RandomDirection(ref d, out double cx, out double cy, out double cz);
                RandomDirection(ref d, out double rx, out double ry, out double rz);
                Perpendicular(cx, cy, cz, rx, ry, rz, out double tx, out double ty, out double tz);
                double L = d.Range(0.3, 0.7);
                double W = Math.Max(d.Range(0.03, 0.07), 4_000 / r);
                double D = f.CanyonDepthM * d.Range(0.6, 1.2);
                list.Add(MakeTrough(cx, cy, cz, tx, ty, tz, L, W, D, d.Range(0, 6.3), d.Range(0, 6.3), false));
                int branches = d.Int(2, 4);
                for (int b = 0; b < branches; b++)
                {
                    double e0 = d.Range(-0.7, 0.7) * L;
                    double turn = d.Range(0.5, 1.2) * (d.Chance(0.5) ? -1 : 1);
                    double lb = L * d.Range(0.25, 0.5);
                    double wb = W * d.Range(0.4, 0.6), db = D * d.Range(0.55, 0.8);
                    double ce = DetMath.Cos(e0), se = DetMath.Sin(e0);
                    // The junction on the main trough, the main tangent there, and the branch's heading.
                    double px = ce * cx + se * tx, py = ce * cy + se * ty, pz = ce * cz + se * tz;
                    double ux = -se * cx + ce * tx, uy = -se * cy + ce * ty, uz = -se * cz + ce * tz;
                    double nx = cy * tz - cz * ty, ny = cz * tx - cx * tz, nz = cx * ty - cy * tx;
                    double ct = DetMath.Cos(turn), st = DetMath.Sin(turn);
                    double hx = ct * ux + st * nx, hy = ct * uy + st * ny, hz = ct * uz + st * nz;
                    // Its centre lies lb along the heading; its tangent there keeps the heading.
                    double cl = DetMath.Cos(lb), sl = DetMath.Sin(lb);
                    list.Add(MakeTrough(cl * px + sl * hx, cl * py + sl * hy, cl * pz + sl * hz,
                        -sl * px + cl * hx, -sl * py + cl * hy, -sl * pz + cl * hz, lb, wb, db, d.Range(0, 6.3), d.Range(0, 6.3), true));
                }
            }
            troughs = list.ToArray();
        }

        private static Trough MakeTrough(double cx, double cy, double cz, double tx, double ty, double tz, double halfLength, double width,
            double depth, double p1, double p2, bool branch)
        {
            Normalize(ref cx, ref cy, ref cz);
            Perpendicular(cx, cy, cz, tx, ty, tz, out tx, out ty, out tz);
            return new Trough
            {
                Cx = cx, Cy = cy, Cz = cz, Tx = tx, Ty = ty, Tz = tz,
                Nx = cy * tz - cz * ty, Ny = cz * tx - cx * tz, Nz = cx * ty - cy * tx,
                SinL = DetMath.Sin(halfLength), W = width, D = depth, P1 = p1, P2 = p2, Branch = branch,
            };
        }

        /// <summary>A uniformly distributed unit vector (two draws).</summary>
        private static void RandomDirection(ref Draw d, out double x, out double y, out double z)
        {
            y = d.Range(-1, 1);
            double a = d.Range(0, 2 * DetMath.Pi), r = DetMath.Sqrt(Math.Max(0, 1 - y * y));
            x = r * DetMath.Cos(a);
            z = r * DetMath.Sin(a);
        }

        /// <summary>The unit vector along (rx, ry, rz) with its component along the unit vector c removed.</summary>
        private static void Perpendicular(double cx, double cy, double cz, double rx, double ry, double rz, out double tx, out double ty, out double tz)
        {
            double k = rx * cx + ry * cy + rz * cz;
            tx = rx - k * cx;
            ty = ry - k * cy;
            tz = rz - k * cz;
            if (tx * tx + ty * ty + tz * tz < 1e-12)
            {
                // Parallel: any perpendicular will do.
                tx = cy * cy + cz * cz > 1e-6 ? 0 : 1;
                ty = cz;
                tz = -cy;
                if (tx == 0 && ty == 0 && tz == 0) ty = 1;
            }
            Normalize(ref tx, ref ty, ref tz);
        }

        private static void Normalize(ref double x, ref double y, ref double z)
        {
            double l = DetMath.Sqrt(x * x + y * y + z * z);
            if (l <= 0) return;
            x /= l;
            y /= l;
            z /= l;
        }

        private static double Clamp(double v, double min, double max) => v < min ? min : v > max ? max : v;

        /// <summary>
        /// Points where the features reach their extremes (volcano summits and caldera rims, basin centres and rims, trough
        /// centres), for the generator's height bounds (a 2 048-point sample can miss a narrow canyon or a summit) and for
        /// tests and previews. Order: two per volcano, two per basin, one per trough; then the landforms' (B6), in placement
        /// order: one per dune sea (its centre), one per mesa field (a plateau top), two per rift (floor, shoulder), one per
        /// vent field (a fracture), two per rayed crater (centre, rim), one per lava lake (its centre). From version 5 the feature
        /// height terms' probes follow, in term order.
        /// </summary>
        public IEnumerable<(double X, double Y, double Z)> FeatureProbes()
        {
            foreach (Dome v in _volcanoes)
            {
                yield return (v.X, v.Y, v.Z);
                yield return Offset(v.X, v.Y, v.Z, 0.95 * v.Rc);
            }
            foreach (Bowl b in _basins)
            {
                yield return (b.X, b.Y, b.Z);
                yield return Offset(b.X, b.Y, b.Z, b.R);
            }
            foreach (Trough t in _troughs) yield return (t.Cx, t.Cy, t.Cz);
            if (_lf != null)
                foreach (var p in _lf.Probes) yield return p;
            if (_pipe != null) // surface features W6: then the height terms' probes, in term order
                foreach (var p in _pipe.Probes) yield return p;
        }

        private static (double, double, double) Offset(double x, double y, double z, double angle)
        {
            Perpendicular(x, y, z, 0.31, 0.83, 0.47, out double tx, out double ty, out double tz);
            double c = DetMath.Cos(angle), s = DetMath.Sin(angle);
            return (c * x + s * tx, c * y + s * ty, c * z + s * tz);
        }

        /// <summary>
        /// Lava glow: the middle of the dark channels <see cref="Accent"/> draws (about half their width), strongest on the
        /// lowest plains and gone by the upper midlands, with the finer colour noise breaking it into hot patches.
        /// </summary>
        private double LavaGlow(double band, double v, double n)
        {
            double a = _s.AccentAmount;
            if (a <= 0) return 0;
            double an = n + 0.25 * v;
            if (an < 0) an = -an;
            double core = 0.11 * a - an, low = 1.0 - 1.4 * band;
            if (core <= 0 || low <= 0) return 0;
            double g = core * 30 * low;
            if (g > 1) g = 1;
            g = g * g * (3 - 2 * g);
            return g * (0.7 + 0.3 * (v * 0.5 + 0.5));
        }

        /// <summary>
        /// The accent pattern of a styled surface (looks phase B2; Classic keeps <see cref="Accent"/>). Taste:
        /// maria in the large-scale lowlands for iron-red and carbon worlds (carbon's are paler dust); dark rocky uplands
        /// on deserts; dark caldera spots where the pattern noise peaks on sulfur worlds; bright nitrogen plains on the
        /// lowest ground of nitrogen worlds; blue fractures along the pattern noise's zero line south of 50° S on
        /// tiger-stripe worlds; ridged dark fields on rubble moons.
        /// </summary>
        private SurfaceColor StyleAccent(SurfaceColor col, double band, double v, double n, double c, double h, double y)
        {
            double a = _s.AccentAmount;
            if (a <= 0) return col;
            double t;
            switch (_s.Style)
            {
                case SurfaceStyle.Desert:
                    t = a * (band - 0.55) * 3.5 + 0.15 * v;
                    break;
                case SurfaceStyle.Sulfur:
                    t = (n + 0.2 * v - CalderaEdge(a)) * 9;
                    break;
                case SurfaceStyle.Nitrogen:
                    t = a * (0.35 - band) * 4 + 0.1 * v;
                    break;
                case SurfaceStyle.TigerStripes:
                {
                    double south = (-y - 0.6) * 6; // only toward the south pole
                    if (south <= 0) return col;
                    if (south > 1) south = 1;
                    double av = n + 0.1 * v;
                    if (av < 0) av = -av;
                    t = (0.05 + 0.05 * a - av) * 30 * south;
                    break;
                }
                case SurfaceStyle.DarkRubble:
                    t = a * (c + 0.15) * 2.5 + 0.2 * v;
                    break;
                case SurfaceStyle.Archipelago:
                    return Accent(col, band, v, n, c, h); // an ocean world's own vegetation tint
                default: // IronRed, Carbon: maria in the large-scale lowlands
                    t = a * (-c - 0.1) * 3;
                    break;
            }
            if (t <= 0) return col;
            if (t > 1) t = 1;
            // Version 4: tiger stripes vary in tone along their length and never cover the ice completely.
            if (_s.Style == SurfaceStyle.TigerStripes && _s.Version >= 4) return SurfaceColor.Lerp(col, _s.AccentColor.Scaled(0.9 + 0.12 * v), 0.8 * t);
            return SurfaceColor.Lerp(col, _s.AccentColor, t);
        }

        /// <summary>
        /// Where a sulfur world's dark calderas start on the pattern noise (plus a fifth of the colour noise): about 3–8 %
        /// of the surface is caldera, more with a stronger accent. Taste.
        /// </summary>
        private static double CalderaEdge(double accent) => 0.58 - 0.25 * accent;

        /// <summary>Sulfur worlds: the cores of the dark calderas glow faintly (hot lava lakes), about 1 % of the surface. 0–0.6.</summary>
        private double CalderaGlow(double v, double n)
        {
            if (_s.AccentAmount <= 0) return 0;
            double g = (n + 0.2 * v - CalderaEdge(_s.AccentAmount) - 0.12) * 14;
            if (g <= 0) return 0;
            if (g > 1) g = 1;
            return 0.6 * g * g * (3 - 2 * g);
        }

        private SurfaceColor Accent(SurfaceColor col, double band, double v, double n, double c, double h)
        {
            double a = _s.AccentAmount;
            if (a <= 0) return col;
            double t;
            switch (_s.Kind)
            {
                case BodyKind.Lava:
                    // Winding channels of darker, redder rock on the lower plains, along the pattern noise's zero line.
                    double an = n + 0.25 * v;
                    if (an < 0) an = -an;
                    t = (0.22 * a - an) * 12 * (1.2 - band);
                    break;
                case BodyKind.Ocean:
                    // Vegetation (or a darker land tint) on low and middle ground above the shore.
                    if (h <= _shoreM) return col;
                    t = a * (1 - band * 1.4) * (0.7 + 0.3 * v);
                    break;
                case BodyKind.Ice:
                case BodyKind.IcyMoon:
                    // Lineae where the pattern noise crosses zero, wiggled by the finer colour noise.
                    double av = n + 0.15 * v;
                    if (av < 0) av = -av;
                    t = (0.1 * a - av) * 25;
                    break;
                default:
                    // Dark maria in the large-scale lowlands.
                    t = a * (-c - 0.1) * 3;
                    break;
            }
            if (t <= 0) return col;
            if (t > 1) t = 1;
            return SurfaceColor.Lerp(col, _s.AccentColor, t);
        }

        /// <summary>
        /// The stored bounds are the sampled range plus a margin (<see cref="SurfaceGenerator"/>); the rare peak or pit
        /// beyond them is clamped, so the bounds hold exactly. A draft spec (bounds not set yet) is not clamped.
        /// </summary>
        private double Bound(double h)
        {
            if (!_clamp) return h;
            if (!(h >= _s.MinHeightM)) return _s.MinHeightM; // also turns NaN (a NaN direction) into a finite height
            if (h > _s.MaxHeightM) return _s.MaxHeightM;
            return h;
        }

        private static float Channel(double v) => v >= 0 ? (v <= 1 ? (float)v : 1f) : 0f; // NaN → 0

        internal static double CraterPresenceAt(double presence, int scale)
        {
            double p = presence * (1 + 0.6 * scale);
            return p > 0.9 ? 0.9 : p;
        }

        /// <summary>Deepest crater, as depth/diameter: fresh simple craters on airless bodies reach about 0.2.</summary>
        private const double MaxDepthRatio = 0.2;

        /// <summary>Depth/diameter per scale: large basins are shallow, small craters deep (0.05 → 0.13).</summary>
        internal static double CraterDepthRatioAt(int scale) => 0.05 + 0.04 * scale;

        private static bool Has(SurfaceSpec s, BiomeCategory c)
        {
            if ((BandBiomes & (1 << (int)c)) != 0) return true;
            if ((s.BiomeMask & (1 << (int)c)) == 0) return false;
            switch (c)
            {
                case BiomeCategory.Water:
                case BiomeCategory.Shores: return s.HasOcean;
                case BiomeCategory.Poles: return s.HasPolarCaps;
                case BiomeCategory.Craters: return s.HasCraters;
                case BiomeCategory.Mountains: return s.HasMountains;
                case BiomeCategory.Canyons: return s.Features.CanyonCount > 0;
                case BiomeCategory.Volcanoes: return s.Features.VolcanoCount > 0;
                case BiomeCategory.Basins: return s.Features.BasinCount > 0;
                case BiomeCategory.Dunes: return s.Landforms.DuneFieldCount > 0;
                case BiomeCategory.Mesas: return s.Landforms.MesaFieldCount > 0;
                case BiomeCategory.RiftFloor: return s.Landforms.RiftCount > 0;
                case BiomeCategory.Rays: return s.Landforms.RayCraterCount > 0;
                case BiomeCategory.Vents: return s.Landforms.VentFieldCount > 0;
                case BiomeCategory.LavaLake: return s.Landforms.LavaLakeCount > 0 && s.Features.VolcanoCount > 0;
                default: return true;
            }
        }

        /// <summary>Plain display names (letters and spaces only: KSP strips spaces into science subject IDs).</summary>
        internal static string BiomeName(BodyKind kind, SurfaceStyle style, BiomeCategory c)
        {
            // Styled names first (looks phase B2); everything else keeps the kind's names.
            switch (style)
            {
                case SurfaceStyle.Sulfur when c == BiomeCategory.Lowlands: return "Sulfur Plains";
                case SurfaceStyle.Sulfur when c == BiomeCategory.Highlands: return "Paterae";
                case SurfaceStyle.Desert when c == BiomeCategory.Lowlands: return "Dune Seas";
                case SurfaceStyle.Desert when c == BiomeCategory.Highlands: return "Rocky Uplands";
                case SurfaceStyle.Nitrogen when c == BiomeCategory.Lowlands: return "Nitrogen Plains";
                case SurfaceStyle.Nitrogen when c == BiomeCategory.Highlands: return "Tholin Uplands";
                case SurfaceStyle.IronRed when c == BiomeCategory.Lowlands: return "Red Plains";
                case SurfaceStyle.DarkRubble when c == BiomeCategory.Highlands: return "Rubble Fields";
            }
            return BiomeName(kind, c);
        }

        internal static string BiomeName(BodyKind kind, BiomeCategory c)
        {
            bool icy = kind == BodyKind.Ice || kind == BodyKind.IcyMoon;
            switch (c)
            {
                case BiomeCategory.Water: return "Water";
                case BiomeCategory.Shores: return "Shores";
                case BiomeCategory.Poles: return kind == BodyKind.Moon ? "Polar Frost" : "Polar Ice";
                case BiomeCategory.Craters: return "Craters";
                case BiomeCategory.Mountains: return icy ? "Ridges" : "Mountains";
                case BiomeCategory.Lowlands:
                    return kind == BodyKind.Lava ? "Lava Plains" : icy ? "Ice Plains" : "Lowlands";
                case BiomeCategory.Midlands: return kind == BodyKind.Lava ? "Basalt Fields" : "Midlands";
                case BiomeCategory.Canyons: return icy ? "Rifts" : "Canyons";
                case BiomeCategory.Volcanoes: return "Volcanoes";
                case BiomeCategory.Basins: return "Basins";
                case BiomeCategory.Dunes: return "Dune Fields";
                case BiomeCategory.Mesas: return "Mesas";
                case BiomeCategory.RiftFloor: return "Rift Floor";
                case BiomeCategory.Rays: return "Crater Rays";
                case BiomeCategory.Vents: return "Vent Fields";
                case BiomeCategory.LavaLake: return "Lava Lake";
                default: return "Highlands";
            }
        }
    }
}
