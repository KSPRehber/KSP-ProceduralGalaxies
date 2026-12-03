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
    }

    /// <summary>
    /// A body's surface as one pure function of direction. Every consumer uses it: PQS quads, <c>GetSurfaceHeight</c>
    /// (physics and landed placement), the scaled mesh, scaled textures, the biome map and the tests.
    /// <para>Directions are unit vectors in the body's local frame, +y north, as PQS and the scaled mesh use them
    /// (research 15 §10): stock latitude = asin(y), longitude = atan2(z, x).</para>
    /// <para>Immutable and thread-safe; no allocation per call; only <c>+ − × ÷</c>, floor and sqrt. Heights stay inside
    /// [<see cref="SurfaceSpec.MinHeightM"/>, <see cref="SurfaceSpec.MaxHeightM"/>].</para>
    /// </summary>
    public sealed class TerrainField
    {
        private const double Lacunarity = 2.0;
        private const double MountainGain = 0.5;
        private const double ColorNoiseFrequency = 18;
        /// <summary>Low-frequency noise for colour and biome patterns (lava channels, icy lineae, biome edges).</summary>
        private const double PatternNoiseFrequency = 5;
        /// <summary>Every biome category; the mask of a spec built before its biomes were sampled.</summary>
        public const int AllBiomes = 0xFF;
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
        private readonly int[] _biomeOf = new int[8];

        public TerrainField(SurfaceSpec spec)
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
            double band = spec.BandHighM - spec.BandLowM;
            _bandScale = band > 1 ? 1 / band : 1;
            _shoreM = Math.Max(15, 0.02 * Math.Max(0, spec.BandHighM));
            _clamp = spec.MaxHeightM > spec.MinHeightM;

            var names = new List<string>();
            for (int i = 0; i < _biomeOf.Length; i++)
            {
                var c = (BiomeCategory)i;
                if (!Has(spec, c)) { _biomeOf[i] = -1; continue; }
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

        /// <summary>Lowest raw height (before the sea-level offset) any direction can give, in metres.</summary>
        public double RawMinM
        {
            get
            {
                double m = -_s.ContinentAmplitudeM;
                foreach (CraterField c in _craters) m -= CraterField.FloorDepth * c.MaxDepth * _radius;
                return m;
            }
        }

        /// <summary>Highest raw height (before the sea-level offset) any direction can give, in metres.</summary>
        public double RawMaxM
        {
            get
            {
                double m = _s.ContinentAmplitudeM + (_s.HasMountains ? _s.MountainAmplitudeM : 0);
                foreach (CraterField c in _craters) m += CraterField.RimHeight * c.MaxDepth * _radius;
                return m;
            }
        }

        /// <summary>Height in metres above the body radius at unit direction (x, y, z).</summary>
        public double Height(double x, double y, double z) => Bound(Raw(x, y, z, out _, out _, out _, out _) + _s.SeaLevelOffsetM);

        /// <summary>Height, colour, height band and biome at unit direction (x, y, z).</summary>
        public SurfaceSample Sample(double x, double y, double z)
        {
            SurfaceSample result = Evaluate(x, y, z, out BiomeCategory cat);
            int index = _biomeOf[(int)cat];
            if (index < 0) index = _biomeOf[(int)BandCategory(result.A)];
            result.Biome = index;
            return result;
        }

        /// <summary>
        /// The biome categories that cover at least <paramref name="minShare"/> of <paramref name="n"/> Fibonacci
        /// directions, plus the three height bands, as a <see cref="SurfaceSpec.BiomeMask"/>.
        /// </summary>
        internal static int SampledBiomes(TerrainField field, int n, double minShare)
        {
            var count = new int[8];
            for (int i = 0; i < n; i++)
            {
                SurfaceGenerator.FibonacciDirection(i, n, out double x, out double y, out double z);
                field.Evaluate(x, y, z, out BiomeCategory cat);
                count[(int)cat]++;
            }
            int mask = BandBiomes;
            for (int c = 0; c < count.Length; c++)
                if (count[c] >= minShare * n && count[c] > 0) mask |= 1 << c;
            return mask;
        }

        private SurfaceSample Evaluate(double x, double y, double z, out BiomeCategory cat)
        {
            double h = Bound(Raw(x, y, z, out double c, out double ridge, out double bowl, out double bigBowl) + _s.SeaLevelOffsetM);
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
            col = col.Scaled(1 + 0.07 * v);

            bool polar = false;
            if (_s.HasPolarCaps && !(_s.HasOcean && h < 0))
            {
                // A ragged edge: large-scale relief and finer noise push the cap line around.
                double p = (lat + 0.25 * c + 0.06 * v - _s.PolarCapStart) * 12;
                if (p > 0)
                {
                    if (p > 1) p = 1;
                    col = SurfaceColor.Lerp(col, _s.PolarColor, p * p * (3 - 2 * p));
                    polar = p > 0.5;
                }
            }
            if (_s.HasOcean && h < 0)
            {
                double depth = -h * _bandScale * 2;
                if (depth > 1) depth = 1;
                col = SurfaceColor.Lerp(col, _s.SeabedColor, 0.5 + 0.5 * depth);
            }

            if (_s.HasOcean && h < 0) cat = BiomeCategory.Water;
            else if (_s.HasOcean && h < _shoreM) cat = BiomeCategory.Shores;
            else if (polar) cat = BiomeCategory.Poles;
            else if (_s.HasCraters && bigBowl > 0.15) cat = BiomeCategory.Craters;
            else if (_s.HasMountains && ridge > 0.45) cat = BiomeCategory.Mountains;
            else cat = BandCategory(band + 0.18 * n); // the low-frequency noise breaks up height-contour rings

            return new SurfaceSample
            {
                Height = h,
                R = Channel(col.R),
                G = Channel(col.G),
                B = Channel(col.B),
                A = Channel(band),
                Glow = _s.Kind == BodyKind.Lava ? (float)LavaGlow(band, v, n) : _s.Style == SurfaceStyle.Sulfur ? (float)CalderaGlow(v, n) : 0f,
            };
        }

        private static BiomeCategory BandCategory(double band) =>
            band < 0.33 ? BiomeCategory.Lowlands : band < 0.66 ? BiomeCategory.Midlands : BiomeCategory.Highlands;

        /// <summary>
        /// Raw height (before the sea-level offset), plus what colour and biomes reuse: the large-scale value
        /// <paramref name="c"/>, the ridge strength, and how deep inside a crater the point is (any scale, and the
        /// largest scales only).
        /// </summary>
        private double Raw(double x, double y, double z, out double c, out double ridge, out double bowl, out double bigBowl)
        {
            double cf = _s.ContinentFrequency;
            c = _continents.Fbm(x * cf, y * cf, z * cf, _s.ContinentOctaves, Lacunarity, _s.ContinentGain);
            double h = c * _s.ContinentAmplitudeM;
            ridge = 0;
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
            bowl = 0;
            bigBowl = 0;
            for (int i = 0; i < _craters.Length; i++)
            {
                h += _craters[i].Evaluate(x, y, z, out double b) * _radius;
                if (b > bowl) bowl = b;
                if (i < BiomeCraterScales && b > bigBowl) bigBowl = b;
            }
            return h;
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
                default: return "Highlands";
            }
        }
    }
}
