using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Surface.Composition;
using ProceduralGalaxies.Core.Surface.Features;
using Xunit;
using Xunit.Abstractions;

namespace ProceduralGalaxies.Core.Tests.Surface.Composition
{
    /// <summary>
    /// Surface features W6 row: "cube map against brute force over 100,000 directions per golden body". Wave 0 has no feature
    /// making site sets yet, so every golden body gets test sets drawn from its seed, over the range the province, unit and
    /// plate features will use (1 to 255 seeds, bands from tight to wide, with and without offsets, every map resolution),
    /// and the lookup through the map must equal the search over every seed bit for bit, at random directions and at the
    /// map's own edges and corners where rounding would show.
    /// </summary>
    public class SiteSetTests
    {
        private const int DirectionsPerBody = 100_000;
        private readonly ITestOutputHelper _out;

        public SiteSetTests(ITestOutputHelper output) => _out = output;

        /// <summary>The test set of golden body <paramref name="body"/>: its seed draws the count, band, offsets and resolution.</summary>
        internal static SiteSet SetFor(ulong seed, int body)
        {
            var r = new FeatureStream(AddressHash.Combine(seed, 0x5349_5445_5345_5400UL)); // "SITESET"
            int pick = body % 10;
            int count = pick < 2 ? r.Int(1, 4) : pick < 5 ? r.Int(5, 16) : pick < 8 ? r.Int(17, 64) : pick < 9 ? r.Int(65, 255) : r.Int(2, 40);
            double band = pick == 9 ? r.LogRange(0.5, 2) : r.LogRange(0.005, 0.4);
            bool offsets = r.Chance(0.4);
            int resolution = r.Chance(0.3) ? r.Int(1, SiteSet.MaxResolution) : 0;
            var xyz = new double[3 * count];
            var o = new double[count];
            for (int k = 0; k < count; k++)
            {
                r.UnitVector(out xyz[3 * k], out xyz[3 * k + 1], out xyz[3 * k + 2]);
                o[k] = offsets ? r.Range(-0.15, 0.15) : 0;
            }
            // Some sets with exact duplicate seeds (ties go by index in both searches).
            if (count > 3 && r.Chance(0.2))
                for (int c = 0; c < 3; c++) xyz[3 * (count - 1) + c] = xyz[c];
            return new SiteSet(xyz, band, offsets ? o : null, resolution);
        }

        [Fact]
        public void CubeMap_EqualsBruteForce_OnEveryGoldenBody()
        {
            IReadOnlyList<SurfaceSpec> specs = GoldenSurfaces.Specs;
            Assert.Equal(970, specs.Count);
            long lookups = 0, truncated = 0, multi = 0, noMap = 0, bytes = 0, candidates = 0, texels = 0;
            int maxCandidates = 0;
            var fail = new string?[specs.Count];
            Parallel.For(0, specs.Count, b =>
            {
                SiteSet set = SetFor(specs[b].Seed, b);
                var r = new FeatureStream(AddressHash.Combine(specs[b].Seed, 0x4449_5245_4354_0000UL));
                long local = 0, localTrunc = 0, localMulti = 0;
                var hm = default(SiteHits);
                var hb = default(SiteHits);
                for (int i = 0; i < DirectionsPerBody && fail[b] == null; i++)
                {
                    double x, y, z;
                    if (i < DirectionsPerBody / 2) SurfaceGenerator.FibonacciDirection(i, DirectionsPerBody / 2, out x, out y, out z);
                    else r.UnitVector(out x, out y, out z);
                    if (!Check(set, x, y, z, ref hm, ref hb, out string? why)) fail[b] = why;
                    local++;
                    if (hm.Truncated) localTrunc++;
                    if (hm.Truncated && !set.MayTruncate) fail[b] = "truncated where the map says it cannot be";
                    if (hm.Count > 1) localMulti++;
                }
                // The map's own seams: every texel corner and edge midpoint on every face, and a hair to either side.
                foreach (var (x, y, z) in Seams(set.Resolution))
                {
                    if (fail[b] != null) break;
                    if (!Check(set, x, y, z, ref hm, ref hb, out string? why)) fail[b] = why;
                    local++;
                }
                Interlocked.Add(ref lookups, local);
                Interlocked.Add(ref truncated, localTrunc);
                Interlocked.Add(ref multi, localMulti);
                Interlocked.Add(ref bytes, set.Bytes);
                if (!set.HasMap) Interlocked.Increment(ref noMap);
                else
                {
                    long c = 0;
                    int max = 0;
                    for (int t = 0; t < set.Texels; t++)
                    {
                        c += set.CandidatesAt(t);
                        max = Math.Max(max, set.CandidatesAt(t));
                    }
                    Interlocked.Add(ref candidates, c);
                    Interlocked.Add(ref texels, set.Texels);
                    lock (fail) maxCandidates = Math.Max(maxCandidates, max);
                }
            });
            for (int b = 0; b < fail.Length; b++) Assert.True(fail[b] == null, "golden body " + b + ": " + fail[b]);
            _out.WriteLine("lookups " + lookups + " (blended " + multi + ", truncated " + truncated + "), sets without a map " + noMap +
                           ", candidates per texel mean " + ((double)candidates / texels).ToString("F2") + " max " + maxCandidates +
                           ", bytes mean " + bytes / specs.Count);
            Assert.True(lookups >= 970L * DirectionsPerBody);
        }

        private static bool Check(SiteSet set, double x, double y, double z, ref SiteHits hm, ref SiteHits hb, out string? why)
        {
            set.Find(x, y, z, ref hm);
            set.FindAll(x, y, z, ref hb);
            why = null;
            if (hm.SameAs(hb)) return true;
            why = "(" + x.ToString("R") + ", " + y.ToString("R") + ", " + z.ToString("R") + ") map " + hm + " brute " + hb + " (texel " + set.TexelOf(x, y, z) +
                  ", " + set.Count + " seeds, band " + set.Band + ", resolution " + set.Resolution + ")";
            return false;
        }

        /// <summary>Directions on the map's texel corners and edges, on every face and on the faces' shared edges and corners, with neighbours a hair away.</summary>
        internal static IEnumerable<(double, double, double)> Seams(int n)
        {
            double h = 2.0 / n;
            double[] hair = { 0, 1e-15, -1e-15, 1e-9, -1e-9 };
            for (int face = 0; face < 6; face++)
                for (int i = 0; i <= n; i++)
                    for (int j = 0; j <= 2 * n; j++)
                    {
                        double u = -1 + i * h, v = -1 + j * 0.5 * h;
                        foreach (double e in hair)
                        {
                            yield return Unit(face, u + e, v);
                            yield return Unit(face, v, u - e);
                        }
                    }
        }

        private static (double, double, double) Unit(int face, double u, double v)
        {
            double x, y, z;
            switch (face)
            {
                case 0: x = 1; y = u; z = v; break;
                case 1: x = -1; y = u; z = v; break;
                case 2: x = u; y = 1; z = v; break;
                case 3: x = u; y = -1; z = v; break;
                case 4: x = u; y = v; z = 1; break;
                default: x = u; y = v; z = -1; break;
            }
            double l = Math.Sqrt(x * x + y * y + z * z);
            return (x / l, y / l, z / l);
        }

        [Fact]
        public void Hits_ArePartitionOfUnity_NearestFirst()
        {
            // Tight and wide sets: the wide ones put more than Capacity sites inside the band, so the taper is tested too.
            int truncated = 0;
            var values = new double[SiteSet.MaxSites];
            for (int k = 0; k < values.Length; k++) values[k] = k;
            foreach (SiteSet set in new[] { SetFor(12345, 3), SetFor(777, 8), WideSet(60, 0.6) })
            {
                var h = default(SiteHits);
                for (int i = 0; i < 20000; i++)
                {
                    SurfaceGenerator.FibonacciDirection(i, 20000, out double x, out double y, out double z);
                    set.Find(x, y, z, ref h);
                    Assert.InRange(h.Count, 1, SiteHits.Capacity);
                    if (h.Truncated) truncated++;
                    double sum = 0, blend = 0;
                    for (int k = 0; k < h.Count; k++)
                    {
                        sum += h.Weight(k);
                        blend += h.Weight(k) * values[h.Site(k)];
                        Assert.True(h.Weight(k) >= 0 && h.Weight(k) <= 1);
                        Assert.True(h.Weight(k) > 0 || h.Truncated, "a zero weight without the taper");
                        Assert.Equal(set.Distance(h.Site(k), x, y, z), h.Distance(k));
                        if (k > 0)
                        {
                            Assert.True(h.Distance(k) >= h.Distance(k - 1));
                            Assert.True(h.Distance(k) - h.Distance0 < set.Band);
                            Assert.True(h.Weight(k) <= h.Weight(k - 1));
                        }
                    }
                    for (int k = h.Count; k < SiteHits.Capacity; k++)
                    {
                        Assert.Equal(-1, h.Site(k));
                        Assert.Equal(double.PositiveInfinity, h.Distance(k));
                        Assert.Equal(0.0, h.Weight(k));
                    }
                    Assert.Equal(1, sum, 12);
                    Assert.Equal(blend, h.Blend(values));
                    Assert.Equal(h.Count == SiteHits.Capacity && h.Truncated, h.Truncated);
                    Assert.True(h.Second - h.Distance0 <= set.Band * (1 + 1e-12));
                    if (h.Count == 1) Assert.Equal(h.Distance0 + set.Band, h.Second);
                    for (int k = 0; k < set.Count; k++) Assert.True(set.Distance(k, x, y, z) >= h.Distance0);
                    // Within the band: exactly the sites a search over every seed finds there, up to Capacity of them.
                    int inside = 0;
                    for (int k = 0; k < set.Count; k++)
                        if (set.Distance(k, x, y, z) - h.Distance0 < set.Band) inside++;
                    Assert.Equal(Math.Min(inside, SiteHits.Capacity), h.Count);
                    Assert.Equal(inside > SiteHits.Capacity, h.Truncated);
                    if (h.Truncated) Assert.True(set.MayTruncate);
                }
            }
            Assert.True(truncated > 100, truncated + " tapered lookups");
        }

        /// <summary><paramref name="count"/> seeds spread at random, blended over <paramref name="band"/>.</summary>
        private static SiteSet WideSet(int count, double band)
        {
            var r = new FeatureStream((ulong)count * 7919);
            var xyz = new double[3 * count];
            for (int k = 0; k < count; k++) r.UnitVector(out xyz[3 * k], out xyz[3 * k + 1], out xyz[3 * k + 2]);
            return new SiteSet(xyz, band);
        }

        /// <summary><paramref name="n"/> seeds on a small circle <paramref name="degrees"/> from +y, evenly spaced: all n tie at +y.</summary>
        private static SiteSet Ring(int n, double degrees, double band)
        {
            double th = degrees * Math.PI / 180;
            var xyz = new double[3 * n];
            for (int k = 0; k < n; k++)
            {
                double a = 2 * Math.PI * k / n;
                xyz[3 * k] = Math.Sin(th) * Math.Cos(a);
                xyz[3 * k + 1] = Math.Cos(th);
                xyz[3 * k + 2] = Math.Sin(th) * Math.Sin(a);
            }
            return new SiteSet(xyz, band);
        }

        /// <summary>
        /// The largest change of a per-site value blended with the weights between neighbouring points along a line through
        /// (or <paramref name="miss"/> beside) +y, <paramref name="step"/> radians apart over ±0.02 rad.
        /// </summary>
        private static double LargestStep(SiteSet set, double step, double miss, out int truncated)
        {
            var values = new double[set.Count];
            for (int k = 0; k < set.Count; k++) values[k] = k;
            var h = default(SiteHits);
            double prev = double.NaN, worst = 0;
            truncated = 0;
            int n = (int)Math.Round(0.02 / step);
            for (int i = -n; i <= n; i++)
            {
                double e = i * step, x = e, y = 1, z = 0.3 * e + miss, m = Math.Sqrt(x * x + y * y + z * z);
                set.Find(x / m, y / m, z / m, ref h);
                if (h.Truncated) truncated++;
                double v = h.Blend(values);
                if (!double.IsNaN(prev)) worst = Math.Max(worst, Math.Abs(v - prev));
                prev = v;
            }
            return worst;
        }

        [Fact]
        public void CocircularSeeds_BlendWithoutSeams()
        {
            // Five seeds on a regular pentagon 20 degrees from +y (pairwise chord 0.40, eight bands): all five are within the
            // band at the centre. Every one is kept (no truncation), and a blended per-site value changes smoothly: a tenth of
            // the step gives about a tenth of the largest change (a seam would not shrink).
            SiteSet pentagon = Ring(5, 20, 0.05);
            Assert.False(pentagon.MayTruncate);
            double coarse = LargestStep(pentagon, 1e-5, 0, out int t1), fine = LargestStep(pentagon, 1e-6, 0, out int t2);
            Assert.Equal(0, t1 + t2);
            Assert.True(coarse < 0.01, "largest change " + coarse + " per 1e-5 rad");
            Assert.True(fine < 0.2 * coarse, "largest change " + fine + " per 1e-6 rad against " + coarse + " per 1e-5 rad: a seam");
            // Capacity + 4 on a ring: more than Capacity inside the band near the centre, so the weights are tapered there, and
            // still continuous (a line passing just beside the many-fold point, which is the one place they cannot be).
            SiteSet ring = Ring(SiteHits.Capacity + 4, 20, 0.05);
            Assert.True(ring.MayTruncate);
            coarse = LargestStep(ring, 1e-5, 1e-3, out t1);
            fine = LargestStep(ring, 1e-6, 1e-3, out t2);
            Assert.True(t1 > 0 && t2 > 0, "the taper is on near the centre");
            Assert.True(coarse < 0.05, "largest change " + coarse + " per 1e-5 rad");
            Assert.True(fine < 0.2 * coarse, "largest change " + fine + " per 1e-6 rad against " + coarse + " per 1e-5 rad: a seam");
            // At the many-fold point itself (ties up to rounding; exact ties share equally, see the ties test) the weights still
            // sum to 1.
            var h = default(SiteHits);
            ring.Find(0, 1, 0, ref h);
            Assert.Equal(SiteHits.Capacity, h.Count);
            Assert.True(h.Truncated);
            double sum = 0;
            for (int k = 0; k < h.Count; k++) sum += h.Weight(k);
            Assert.Equal(1, sum, 12);
        }

        [Fact]
        public void InSpecSets_NeverTruncate()
        {
            // The parameters the site features use (research 30: provinces up to about 40 with border bands to 0.1 chord;
            // surface-age units 2-5; plates 6-60 with narrow bands): the map proves no direction has more than Capacity sites
            // inside the band (every site within the band anywhere in a texel is on its list), so the weights are research 30's
            // partition of unity everywhere, never tapered. Checked on a set of each kind per golden body, and by lookups.
            IReadOnlyList<SurfaceSpec> specs = GoldenSurfaces.Specs;
            var fail = new string?[specs.Count];
            int most = 0;
            Parallel.For(0, specs.Count, b =>
            {
                var r = new FeatureStream(AddressHash.Combine(specs[b].Seed, 0x494E_5350_4543_0000UL)); // "INSPEC"
                foreach (var (count, band) in new[] { (r.Int(3, 40), r.Range(0.03, 0.1)), (r.Int(2, 5), r.Range(0.1, 0.4)), (r.Int(6, 60), r.Range(0.02, 0.08)) })
                {
                    var xyz = new double[3 * count];
                    for (int k = 0; k < count; k++) r.UnitVector(out xyz[3 * k], out xyz[3 * k + 1], out xyz[3 * k + 2]);
                    var set = new SiteSet(xyz, band);
                    lock (fail) most = Math.Max(most, set.MostCandidates);
                    if (set.MayTruncate)
                    {
                        fail[b] = count + " seeds, band " + band + ": a texel lists " + set.MostCandidates + " seeds";
                        return;
                    }
                    var h = default(SiteHits);
                    for (int i = 0; i < 4000; i++)
                    {
                        SurfaceGenerator.FibonacciDirection(i, 4000, out double x, out double y, out double z);
                        set.Find(x, y, z, ref h);
                        if (h.Truncated)
                        {
                            fail[b] = count + " seeds, band " + band + ": truncated at direction " + i;
                            return;
                        }
                    }
                }
            });
            for (int b = 0; b < fail.Length; b++) Assert.True(fail[b] == null, "golden body " + b + ": " + fail[b]);
            _out.WriteLine("longest texel list " + most + " (Capacity " + SiteHits.Capacity + ")");
        }

        [Fact]
        public void Weights_AreContinuousAcrossBorders()
        {
            // Two seeds: walking across their bisector, the weights change smoothly (no seam) and are 1/2 each on it.
            var set = new SiteSet(new[] { 1.0, 0, 0, 0, 1, 0 }, 0.2);
            var h = default(SiteHits);
            double prev = double.NaN;
            for (int i = 0; i <= 2000; i++)
            {
                double a = Math.PI / 4 * (0.8 + 0.4 * i / 2000.0);
                set.Find(Math.Cos(a), Math.Sin(a), 0, ref h);
                double w = h.Nearest == 0 ? h.Weight0 : 1 - h.Weight0;
                if (!double.IsNaN(prev)) Assert.True(Math.Abs(w - prev) < 0.01, "jump at step " + i);
                prev = w;
            }
            set.Find(Math.Sqrt(0.5), Math.Sqrt(0.5), 0, ref h);
            Assert.Equal(2, h.Count);
            Assert.Equal(0.5, h.Weight0, 12);
        }

        [Fact]
        public void Ties_GoByIndex_AndTruncationIsReported()
        {
            // Capacity + 2 copies of one seed: all tie; the first Capacity by index are kept, the set says it is truncated, and
            // with every tapered weight 0 they share equally.
            var xyz = new List<double>();
            for (int k = 0; k < SiteHits.Capacity + 2; k++) xyz.AddRange(new[] { 0.0, 0, 1 });
            var set = new SiteSet(xyz, 0.1);
            Assert.True(set.MayTruncate);
            var h = default(SiteHits);
            set.Find(0, 0.1, Math.Sqrt(0.99), ref h);
            Assert.Equal(SiteHits.Capacity, h.Count);
            Assert.True(h.Truncated);
            for (int k = 0; k < SiteHits.Capacity; k++)
            {
                Assert.Equal(k, h.Site(k));
                Assert.Equal(1.0 / SiteHits.Capacity, h.Weight(k), 12);
            }
            // Six copies: all kept, equal weights, no taper.
            var six = new SiteSet(xyz.GetRange(0, 18), 0.1);
            Assert.False(six.MayTruncate);
            six.Find(0, 0.1, Math.Sqrt(0.99), ref h);
            Assert.Equal(6, h.Count);
            Assert.False(h.Truncated);
            Assert.Equal(1.0 / 6, h.Weight(5), 12);
            Assert.Equal(-1, h.Site(6));
        }

        [Fact]
        public void Offsets_MoveBorders()
        {
            // A negative offset grows a seed's region: the bisector moves toward the other seed.
            var plain = new SiteSet(new[] { 1.0, 0, 0, 0, 1, 0 }, 0.01);
            var grown = new SiteSet(new[] { 1.0, 0, 0, 0, 1, 0 }, 0.01, new[] { -0.2, 0 });
            var h = default(SiteHits);
            double a = Math.PI / 4 + 0.1;
            plain.Find(Math.Cos(a), Math.Sin(a), 0, ref h);
            Assert.Equal(1, h.Nearest);
            grown.Find(Math.Cos(a), Math.Sin(a), 0, ref h);
            Assert.Equal(0, h.Nearest);
        }

        [Fact]
        public void LargeWideSet_FallsBackToSearch()
        {
            // 255 seeds with a band wider than the sphere: every texel lists every seed, over 65,535 entries, so no map.
            var r = new FeatureStream(99);
            var xyz = new double[3 * SiteSet.MaxSites];
            for (int k = 0; k < SiteSet.MaxSites; k++) r.UnitVector(out xyz[3 * k], out xyz[3 * k + 1], out xyz[3 * k + 2]);
            var set = new SiteSet(xyz, 8, resolution: SiteSet.MaxResolution);
            Assert.False(set.HasMap);
            var hm = default(SiteHits);
            var hb = default(SiteHits);
            for (int i = 0; i < 1000; i++)
            {
                SurfaceGenerator.FibonacciDirection(i, 1000, out double x, out double y, out double z);
                Assert.True(Check(set, x, y, z, ref hm, ref hb, out string? why), why);
            }
        }

        [Fact]
        public void NaNDirection_GivesOneSite()
        {
            var set = new SiteSet(new[] { 1.0, 0, 0, 0, 1, 0 }, 0.1);
            var h = default(SiteHits);
            set.Find(double.NaN, 0, 0, ref h);
            Assert.Equal(1, h.Count);
            Assert.Equal(1, h.Weight0);
            Assert.InRange(h.Nearest, 0, 1);
        }

        [Fact]
        public void Constructor_RejectsBadInput()
        {
            Assert.Throws<ArgumentException>(() => new SiteSet(new double[0], 0.1));
            Assert.Throws<ArgumentException>(() => new SiteSet(new[] { 1.0, 0 }, 0.1));
            Assert.Throws<ArgumentException>(() => new SiteSet(new[] { 2.0, 0, 0 }, 0.1));
            Assert.Throws<ArgumentOutOfRangeException>(() => new SiteSet(new[] { 1.0, 0, 0 }, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => new SiteSet(new[] { 1.0, 0, 0 }, double.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(() => new SiteSet(new[] { 1.0, 0, 0 }, 0.1, new[] { 5.0 }));
            Assert.Throws<ArgumentException>(() => new SiteSet(new[] { 1.0, 0, 0 }, 0.1, new[] { 0.0, 0 }));
            Assert.Throws<ArgumentOutOfRangeException>(() => new SiteSet(new[] { 1.0, 0, 0 }, 0.1, resolution: SiteSet.MaxResolution + 1));
            var tooMany = new double[3 * (SiteSet.MaxSites + 1)];
            for (int k = 0; k <= SiteSet.MaxSites; k++) tooMany[3 * k] = 1;
            Assert.Throws<ArgumentException>(() => new SiteSet(tooMany, 0.1));
        }

        [Fact]
        public void Resolution_FollowsSeedCount()
        {
            Assert.Equal(8, SetOf(4).Resolution);
            Assert.Equal(16, SetOf(16).Resolution);
            Assert.Equal(SiteSet.MaxResolution, SetOf(17).Resolution);
            Assert.Equal(5, new SiteSet(new[] { 1.0, 0, 0 }, 0.1, resolution: 5).Resolution);
        }

        private static SiteSet SetOf(int count)
        {
            var r = new FeatureStream((ulong)count);
            var xyz = new double[3 * count];
            for (int k = 0; k < count; k++) r.UnitVector(out xyz[3 * k], out xyz[3 * k + 1], out xyz[3 * k + 2]);
            return new SiteSet(xyz, 0.05);
        }
    }
}
