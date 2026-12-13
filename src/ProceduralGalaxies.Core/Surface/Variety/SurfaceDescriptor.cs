using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Determinism;

namespace ProceduralGalaxies.Core.Surface.Variety
{
    /// <summary>One of a body's dominant colours: an OKLab colour and the share of the surface in its cell.</summary>
    public readonly struct DominantColour
    {
        public DominantColour(double l, double a, double b, double share)
        {
            L = l;
            A = a;
            B = b;
            Share = share;
        }

        public double L { get; }
        public double A { get; }
        public double B { get; }
        public double Share { get; }
    }

    /// <summary>
    /// What a body's surface looks like, as numbers (research 30 §8.7), measured from its <see cref="TerrainField"/> over
    /// <see cref="SurfaceGenerator.FibonacciDirection"/> points: a hypsometric histogram, a slope histogram, the
    /// spherical-harmonic power of height and of albedo per degree up to 32, OKLab colour statistics bare and as seen from
    /// orbit, dominant colours, biome shares, ocean, cap, glow and cloud cover, and the feature inventory. Rotation-invariant
    /// where it matters (spectra, histograms, shares), so it compares patterns, not where they sit.
    /// <para>Deterministic: fixed points in a fixed order, <see cref="DetMath"/> only; the same spec gives the same
    /// descriptor on every runtime. Measurement only: never read by generation. The layout of <see cref="Vector"/> is
    /// descriptor version <see cref="VectorVersion"/>; a change of layout takes a new version.</para>
    /// </summary>
    public sealed class SurfaceDescriptor
    {
        /// <summary>Layout version of <see cref="Vector"/> and <see cref="VectorNames"/>.</summary>
        public const int VectorVersion = 1;
        /// <summary>Default number of directions: about 10,000 resolve degree 32 (wavelength about 2πR / 32).</summary>
        public const int DefaultDirections = 10_000;
        /// <summary>Highest spherical-harmonic degree.</summary>
        public const int MaxDegree = 32;
        /// <summary>Bins of the hypsometric histogram, equal-width between the 1st and 99th height percentiles.</summary>
        public const int HeightBinCount = 16;
        /// <summary>Slopes are measured over this horizontal distance, in metres, at every <see cref="SlopeEvery"/>th point.</summary>
        public const double SlopeBaselineM = 1_000;
        public const int SlopeEvery = 4;
        /// <summary>Upper edges of the slope bins, in degrees (the last bin is everything steeper).</summary>
        public static readonly IReadOnlyList<double> SlopeEdgesDeg = Array.AsReadOnly(new double[] { 1, 2, 4, 8, 16, 24, 32 });
        /// <summary>Dominant colours: the most common OKLab cells (ΔL 0.05, Δa = Δb 0.025).</summary>
        public const int DominantCount = 4;
        /// <summary>Water as TerrainPreview and the audit tint it: sRGB colour and blend.</summary>
        private static readonly double[] WaterTint = { 0.09, 0.22, 0.42 };
        private const double WaterBlend = 0.7;
        private const double CellL = 0.05, CellAb = 0.025;
        private const int CellsL = 21, CellsAb = 33; // L 0..1.05, a and b −0.4125..0.4125
        private static readonly double[] SlopeEdgesTan = TanOf(SlopeEdgesDeg);
        private static readonly int CategoryCount = Enum.GetValues(typeof(BiomeCategory)).Length;

        private SurfaceDescriptor() { }

        public int Directions { get; private set; }
        /// <summary>Share of directions in each height bin (<see cref="HeightBinCount"/> bins from P1 to P99).</summary>
        public double[] Hypsometry { get; private set; } = new double[0];
        public double HeightP1M { get; private set; }
        public double HeightP99M { get; private set; }
        public double HeightMedianM { get; private set; }
        public double HeightStdM { get; private set; }
        /// <summary>Share of slope points in each bin of <see cref="SlopeEdgesDeg"/> (one more bin than edges).</summary>
        public double[] Slopes { get; private set; } = new double[0];
        /// <summary>Spherical-harmonic power of height (m², × 4π) per degree 0..32, after removing the mean.</summary>
        public double[] HeightPower { get; private set; } = new double[0];
        /// <summary>Spherical-harmonic power of albedo (linear luminance seen from orbit without clouds) per degree 0..32, mean removed.</summary>
        public double[] AlbedoPower { get; private set; } = new double[0];
        /// <summary>Mean OKLab (L, a, b) of the bare ground colour: no water tint, no clouds.</summary>
        public double[] BareMean { get; private set; } = new double[0];
        /// <summary>Standard deviation of the bare OKLab colour over the surface (L, a, b).</summary>
        public double[] BareSd { get; private set; } = new double[0];
        /// <summary>OKLab of the disc's mean colour seen from orbit: water tinted, clouds laid over at coverage × opacity.</summary>
        public double[] OrbitMean { get; private set; } = new double[0];
        /// <summary>Up to <see cref="DominantCount"/> dominant bare colours, most common first.</summary>
        public IReadOnlyList<DominantColour> Dominant { get; private set; } = new DominantColour[0];
        /// <summary>Share of directions in each biome category (indexed by <see cref="BiomeCategory"/>).</summary>
        public double[] BiomeShares { get; private set; } = new double[0];
        public double BiomeEntropyBits { get; private set; }
        public double OceanFraction { get; private set; }
        /// <summary>
        /// Share of directions where the polar cap covers the ground more than half (<see cref="GroundMaterial.Frost"/>
        /// above 0.5: the field's ragged cap edge, never over the ocean), the same test that gives the field its Poles biome.
        /// </summary>
        public double CapFraction { get; private set; }
        public double GlowFraction { get; private set; }
        /// <summary>Cloud coverage × opacity (0 without clouds).</summary>
        public double CloudCover { get; private set; }
        /// <summary>Feature inventory, bits as <see cref="FeatureBitNames"/>.</summary>
        public int FeatureBits { get; private set; }

        /// <summary>Names of <see cref="FeatureBits"/>, bit 0 first.</summary>
        public static readonly IReadOnlyList<string> FeatureBitNames = Array.AsReadOnly(new[]
        {
            "mountains", "craters", "ocean", "caps", "glow", "volcanoes", "basins", "canyons",
            "dunes", "mesas", "rifts", "rays", "vents", "lavaLakes",
        });

        /// <summary>Measures <paramref name="spec"/> with cloud layer <paramref name="cloud"/> (null for none).</summary>
        public static SurfaceDescriptor Measure(SurfaceSpec spec, CloudLook? cloud, int directions = DefaultDirections)
        {
            if (spec == null) throw new ArgumentNullException(nameof(spec));
            if (directions < 64) throw new ArgumentOutOfRangeException(nameof(directions));
            var field = new TerrainField(spec);
            var catOf = new int[field.Biomes.Count];
            for (int i = 0; i < catOf.Length; i++) catOf[i] = (int)field.CategoryOf(i);

            var heights = new double[directions];
            var albedo = new double[directions];
            var biomes = new int[CategoryCount];
            var cells = new int[CellsL * CellsAb * CellsAb];
            var cellSum = new double[cells.Length * 3];
            double sL = 0, sA = 0, sB = 0, qL = 0, qA = 0, qB = 0;
            double lr = 0, lg = 0, lb = 0;
            int water = 0, cap = 0, glow = 0;
            var slopeBins = new int[SlopeEdgesTan.Length + 1];
            int slopePoints = 0;
            double radius = spec.RadiusM;
            double step = DetMath.Atan(SlopeBaselineM / radius);
            double run = step * radius;

            for (int i = 0; i < directions; i++)
            {
                SurfaceGenerator.FibonacciDirection(i, directions, out double x, out double y, out double z);
                SurfaceSample p = field.Sample(x, y, z, out GroundMaterial material); // the same sample, plus the cap's cover
                heights[i] = p.Height;
                int cat = p.Biome >= 0 && p.Biome < catOf.Length ? catOf[p.Biome] : (int)BiomeCategory.Midlands;
                biomes[cat]++;
                double cr = p.R, cg = p.G, cb = p.B;
                OkLab.FromSrgb(cr, cg, cb, out double ol, out double oa, out double ob);
                sL += ol;
                sA += oa;
                sB += ob;
                qL += ol * ol;
                qA += oa * oa;
                qB += ob * ob;
                int cell = Cell(ol, oa, ob);
                cells[cell]++;
                cellSum[3 * cell] += ol;
                cellSum[3 * cell + 1] += oa;
                cellSum[3 * cell + 2] += ob;
                if (spec.HasOcean && p.Height < 0)
                {
                    water++;
                    cr += (WaterTint[0] - cr) * WaterBlend;
                    cg += (WaterTint[1] - cg) * WaterBlend;
                    cb += (WaterTint[2] - cb) * WaterBlend;
                }
                double rl = OkLab.SrgbToLinear(cr), gl = OkLab.SrgbToLinear(cg), bl = OkLab.SrgbToLinear(cb);
                lr += rl;
                lg += gl;
                lb += bl;
                albedo[i] = 0.2126 * rl + 0.7152 * gl + 0.0722 * bl;
                if (p.Glow > 0.05f) glow++;
                if (material.Frost > 0.5f) cap++; // where the field draws the cap more than half in (its Poles test)
                if (i % SlopeEvery == 0)
                {
                    Tangents(x, y, z, out double e1x, out double e1y, out double e1z, out double e2x, out double e2y, out double e2z);
                    double h1 = HeightAt(field, x + step * e1x, y + step * e1y, z + step * e1z);
                    double h2 = HeightAt(field, x + step * e2x, y + step * e2y, z + step * e2z);
                    double d1 = h1 - p.Height, d2 = h2 - p.Height;
                    double tan = DetMath.Sqrt(d1 * d1 + d2 * d2) / run;
                    int bin = 0;
                    while (bin < SlopeEdgesTan.Length && tan > SlopeEdgesTan[bin]) bin++;
                    slopeBins[bin]++;
                    slopePoints++;
                }
            }

            var d = new SurfaceDescriptor { Directions = directions };
            double n = directions;
            d.BareMean = new[] { sL / n, sA / n, sB / n };
            d.BareSd = new[] { Sd(sL, qL, n), Sd(sA, qA, n), Sd(sB, qB, n) };
            lr /= n;
            lg /= n;
            lb /= n;
            if (cloud != null)
            {
                double a = cloud.Coverage * cloud.Opacity;
                d.CloudCover = a;
                lr += (OkLab.SrgbToLinear(cloud.Color.R) - lr) * a;
                lg += (OkLab.SrgbToLinear(cloud.Color.G) - lg) * a;
                lb += (OkLab.SrgbToLinear(cloud.Color.B) - lb) * a;
            }
            OkLab.FromLinear(lr, lg, lb, out double ml, out double ma, out double mb);
            d.OrbitMean = new[] { ml, ma, mb };
            d.OceanFraction = water / n;
            d.CapFraction = cap / n;
            d.GlowFraction = glow / n;

            d.BiomeShares = new double[CategoryCount];
            double hb = 0;
            for (int c = 0; c < CategoryCount; c++)
            {
                double s = biomes[c] / n;
                d.BiomeShares[c] = s;
                if (s > 0) hb -= s * LookDistribution.Log2(s);
            }
            d.BiomeEntropyBits = hb;

            d.Slopes = new double[slopeBins.Length];
            for (int b = 0; b < slopeBins.Length; b++) d.Slopes[b] = slopePoints > 0 ? (double)slopeBins[b] / slopePoints : 0;
            d.Dominant = DominantOf(cells, cellSum, directions);
            Heights(d, heights);
            Spectra(d, heights, albedo, directions);
            d.FeatureBits = FeatureBitsOf(spec);
            return d;
        }

        private static double HeightAt(TerrainField field, double x, double y, double z)
        {
            double inv = 1 / DetMath.Sqrt(x * x + y * y + z * z);
            return field.Height(x * inv, y * inv, z * inv);
        }

        /// <summary>Two unit tangents at (x, y, z): east-ish and north-ish (from +x near the poles).</summary>
        private static void Tangents(double x, double y, double z, out double e1x, out double e1y, out double e1z,
            out double e2x, out double e2y, out double e2z)
        {
            double ux = 0, uy = 1, uz = 0;
            if ((y < 0 ? -y : y) > 0.9)
            {
                ux = 1;
                uy = 0;
            }
            // e1 = normalize(d × u), e2 = d × e1
            e1x = y * uz - z * uy;
            e1y = z * ux - x * uz;
            e1z = x * uy - y * ux;
            double inv = 1 / DetMath.Sqrt(e1x * e1x + e1y * e1y + e1z * e1z);
            e1x *= inv;
            e1y *= inv;
            e1z *= inv;
            e2x = y * e1z - z * e1y;
            e2y = z * e1x - x * e1z;
            e2z = x * e1y - y * e1x;
        }

        private static void Heights(SurfaceDescriptor d, double[] heights)
        {
            int n = heights.Length;
            var sorted = (double[])heights.Clone();
            Array.Sort(sorted);
            double p1 = sorted[(int)(0.01 * (n - 1))], p99 = sorted[(int)(0.99 * (n - 1))];
            d.HeightP1M = p1;
            d.HeightP99M = p99;
            d.HeightMedianM = sorted[n / 2];
            var bins = new int[HeightBinCount];
            double span = p99 - p1;
            double sum = 0, sq = 0;
            foreach (double h in heights)
            {
                int b = span > 1e-9 ? (int)DetMath.Floor((h - p1) / span * HeightBinCount) : 0;
                if (b < 0) b = 0;
                if (b >= HeightBinCount) b = HeightBinCount - 1;
                bins[b]++;
                sum += h;
                sq += h * h;
            }
            d.HeightStdM = Sd(sum, sq, n);
            d.Hypsometry = new double[HeightBinCount];
            for (int b = 0; b < HeightBinCount; b++) d.Hypsometry[b] = (double)bins[b] / n;
        }

        private static void Spectra(SurfaceDescriptor d, double[] heights, double[] albedo, int n)
        {
            double mh = 0, ma = 0;
            for (int i = 0; i < n; i++)
            {
                mh += heights[i];
                ma += albedo[i];
            }
            mh /= n;
            ma /= n;
            var sh = new SphericalHarmonicPower(MaxDegree, 2);
            var v = new double[2];
            for (int i = 0; i < n; i++)
            {
                SurfaceGenerator.FibonacciDirection(i, n, out double x, out double y, out double z);
                v[0] = heights[i] - mh;
                v[1] = albedo[i] - ma;
                sh.Add(x, y, z, v);
            }
            d.HeightPower = sh.Power(0);
            d.AlbedoPower = sh.Power(1);
        }

        private static IReadOnlyList<DominantColour> DominantOf(int[] cells, double[] cellSum, int n)
        {
            var top = new List<DominantColour>(DominantCount);
            var taken = new bool[cells.Length];
            for (int k = 0; k < DominantCount; k++)
            {
                int best = -1;
                for (int c = 0; c < cells.Length; c++)
                    if (!taken[c] && cells[c] > 0 && (best < 0 || cells[c] > cells[best])) best = c;
                if (best < 0) break;
                taken[best] = true;
                double m = cells[best];
                top.Add(new DominantColour(cellSum[3 * best] / m, cellSum[3 * best + 1] / m, cellSum[3 * best + 2] / m, m / n));
            }
            return top.AsReadOnly();
        }

        private static int Cell(double l, double a, double b)
        {
            int il = Clamp((int)DetMath.Floor(l / CellL), CellsL);
            int ia = Clamp((int)DetMath.Floor(a / CellAb + CellsAb / 2.0), CellsAb);
            int ib = Clamp((int)DetMath.Floor(b / CellAb + CellsAb / 2.0), CellsAb);
            return (il * CellsAb + ia) * CellsAb + ib;
        }

        private static int Clamp(int i, int n) => i < 0 ? 0 : i >= n ? n - 1 : i;

        private static double Sd(double sum, double sq, double n)
        {
            double m = sum / n;
            double v = sq / n - m * m;
            return v > 0 ? DetMath.Sqrt(v) : 0;
        }

        private static int FeatureBitsOf(SurfaceSpec s)
        {
            bool[] bits =
            {
                s.HasMountains, s.HasCraters, s.HasOcean, s.HasPolarCaps, s.Glows,
                s.Features.VolcanoCount > 0, s.Features.BasinCount > 0, s.Features.CanyonCount > 0,
                s.Landforms.DuneFieldCount > 0, s.Landforms.MesaFieldCount > 0, s.Landforms.RiftCount > 0,
                s.Landforms.RayCraterCount > 0, s.Landforms.VentFieldCount > 0, s.Landforms.LavaLakeCount > 0,
            };
            int v = 0;
            for (int i = 0; i < bits.Length; i++)
                if (bits[i]) v |= 1 << i;
            return v;
        }

        private static double[] TanOf(IReadOnlyList<double> deg)
        {
            var t = new double[deg.Count];
            for (int i = 0; i < t.Length; i++)
            {
                double r = deg[i] * DetMath.Pi / 180;
                t[i] = DetMath.Sin(r) / DetMath.Cos(r);
            }
            return t;
        }

        // ---- the vector the clusters use ----

        /// <summary>Spherical-harmonic degree bands of the vector: l = 1, 2, 3-4, 5-8, 9-16, 17-32.</summary>
        private static readonly int[] BandStart = { 1, 2, 3, 5, 9, 17 };
        private static readonly int[] BandEnd = { 1, 2, 4, 8, 16, 32 };

        /// <summary>Names of <see cref="Vector"/>'s entries, in order (descriptor vector version 1).</summary>
        public static readonly IReadOnlyList<string> VectorNames = Array.AsReadOnly(BuildNames());

        /// <summary>
        /// Block of each <see cref="Vector"/> entry (hypsometry, relief, slopes, height spectrum, albedo spectrum, colour,
        /// cover, features). Clustering weights every block equally, whatever its length.
        /// </summary>
        public static readonly IReadOnlyList<int> VectorBlocks = Array.AsReadOnly(BuildBlocks());

        /// <summary>Number of blocks in <see cref="VectorBlocks"/>.</summary>
        public const int BlockCount = 8;

        /// <summary>
        /// The blocks a player sees from orbit: the albedo spectrum, colour, cover (biome entropy, ocean, caps, glow, clouds)
        /// and the feature bits. Hypsometry, relief, slopes and the height spectrum are left out; they split one look (the
        /// grey cratered ball) into many clusters by relief alone. For the orbit-only clusters (<c>desc.orbitCluster*</c>).
        /// </summary>
        public static readonly IReadOnlyList<int> OrbitVisibleBlocks = Array.AsReadOnly(new[] { 4, 5, 6, 7 });

        /// <summary>
        /// The descriptor as one vector (version 1), for clustering after standardisation: hypsometry (16), log10 relief
        /// span P1-P99 and log10 height sd (2), slope shares (8), the height spectrum's shape as log10 of each band's share
        /// of the power over degrees 1-32 (6) and its total as log10 (1), the same for albedo (7), OKLab bare mean and sd
        /// and orbit mean (9), biome entropy, ocean, caps, glow and cloud cover (5), and the 14 feature bits (14).
        /// </summary>
        public double[] Vector()
        {
            var v = new List<double>(VectorNames.Count);
            v.AddRange(Hypsometry);
            v.Add(DetMath.Log10(Math.Max(1, HeightP99M - HeightP1M)));
            v.Add(DetMath.Log10(Math.Max(1, HeightStdM)));
            v.AddRange(Slopes);
            AddSpectrum(v, HeightPower, 1);
            AddSpectrum(v, AlbedoPower, 1e-12);
            v.AddRange(BareMean);
            v.AddRange(BareSd);
            v.AddRange(OrbitMean);
            v.Add(BiomeEntropyBits);
            v.Add(OceanFraction);
            v.Add(CapFraction);
            v.Add(GlowFraction);
            v.Add(CloudCover);
            for (int i = 0; i < FeatureBitNames.Count; i++) v.Add((FeatureBits >> i & 1) != 0 ? 1 : 0);
            return v.ToArray();
        }

        private static void AddSpectrum(List<double> v, double[] power, double floor)
        {
            double total = 0;
            for (int l = 1; l < power.Length; l++) total += power[l];
            for (int b = 0; b < BandStart.Length; b++)
            {
                double s = 0;
                for (int l = BandStart[b]; l <= BandEnd[b] && l < power.Length; l++) s += power[l];
                v.Add(total > floor ? DetMath.Log10(Math.Max(1e-6, s / total)) : -6);
            }
            v.Add(DetMath.Log10(Math.Max(floor, total)));
        }

        private static string[] BuildNames()
        {
            var n = new List<string>();
            for (int i = 0; i < HeightBinCount; i++) n.Add("hyps" + i.ToString(System.Globalization.CultureInfo.InvariantCulture));
            n.Add("logRelief");
            n.Add("logHeightSd");
            for (int i = 0; i <= SlopeEdgesDeg.Count; i++) n.Add("slope" + i.ToString(System.Globalization.CultureInfo.InvariantCulture));
            foreach (string f in new[] { "hPow", "aPow" })
            {
                for (int b = 0; b < BandStart.Length; b++)
                    n.Add(f + "L" + BandStart[b].ToString(System.Globalization.CultureInfo.InvariantCulture) + "-" + BandEnd[b].ToString(System.Globalization.CultureInfo.InvariantCulture));
                n.Add(f + "Total");
            }
            n.AddRange(new[] { "bareL", "bareA", "bareB", "bareSdL", "bareSdA", "bareSdB", "orbitL", "orbitA", "orbitB" });
            n.AddRange(new[] { "biomeEntropy", "ocean", "caps", "glow", "cloudCover" });
            foreach (string f in FeatureBitNames) n.Add("has_" + f);
            return n.ToArray();
        }

        private static int[] BuildBlocks()
        {
            var b = new List<int>();
            void Add(int block, int count)
            {
                for (int i = 0; i < count; i++) b.Add(block);
            }
            Add(0, HeightBinCount);
            Add(1, 2);
            Add(2, SlopeEdgesDeg.Count + 1);
            Add(3, BandStart.Length + 1);
            Add(4, BandStart.Length + 1);
            Add(5, 9);
            Add(6, 5);
            Add(7, FeatureBitNames.Count);
            return b.ToArray();
        }
    }
}
