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
            SiteSet set = SetFor(12345, 3);
            var h = default(SiteHits);
            for (int i = 0; i < 20000; i++)
            {
                SurfaceGenerator.FibonacciDirection(i, 20000, out double x, out double y, out double z);
                set.Find(x, y, z, ref h);
                Assert.InRange(h.Count, 1, SiteHits.Capacity);
                double sum = 0;
                for (int k = 0; k < h.Count; k++)
                {
                    sum += h.Weight(k);
                    Assert.True(h.Weight(k) > 0 && h.Weight(k) <= 1);
                    Assert.Equal(set.Distance(h.Site(k), x, y, z), h.Distance(k));
                    if (k > 0)
                    {
                        Assert.True(h.Distance(k) >= h.Distance(k - 1));
                        Assert.True(h.Distance(k) - h.Distance0 < set.Band);
                        Assert.True(h.Weight(k) <= h.Weight(k - 1));
                    }
                }
                Assert.Equal(1, sum, 12);
                Assert.True(h.Second - h.Distance0 <= set.Band * (1 + 1e-12));
                if (h.Count == 1) Assert.Equal(h.Distance0 + set.Band, h.Second);
                for (int k = 0; k < set.Count; k++) Assert.True(set.Distance(k, x, y, z) >= h.Distance0);
            }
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
                double w = h.Site0 == 0 ? h.Weight0 : 1 - h.Weight0;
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
            // Six copies of one seed: the five nearest tie; the first four by index are kept and the set says it is truncated.
            var xyz = new List<double>();
            for (int k = 0; k < 6; k++) xyz.AddRange(new[] { 0.0, 0, 1 });
            var set = new SiteSet(xyz, 0.1);
            var h = default(SiteHits);
            set.Find(0, 0.1, Math.Sqrt(0.99), ref h);
            Assert.Equal(4, h.Count);
            Assert.True(h.Truncated);
            Assert.Equal(new[] { 0, 1, 2, 3 }, new[] { h.Site0, h.Site1, h.Site2, h.Site3 });
            Assert.Equal(0.25, h.Weight3, 12);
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
            Assert.Equal(1, h.Site0);
            grown.Find(Math.Cos(a), Math.Sin(a), 0, ref h);
            Assert.Equal(0, h.Site0);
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
            Assert.InRange(h.Site0, 0, 1);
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
