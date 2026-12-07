using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.MapData;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Orbits;
using ProceduralGalaxies.Core.Sky;
using Xunit;
using Xunit.Abstractions;

namespace ProceduralGalaxies.Core.Tests.MapData
{
    /// <summary>
    /// The parallel, buffer-reusing <see cref="VisibleStarQuery"/> and the public <see cref="SectorPhotometry"/> against
    /// <see cref="Legacy"/>, a verbatim copy of the single-threaded implementation they replaced: same stars, same order,
    /// same ties, whatever the thread count or cache budget.
    /// </summary>
    public class SectorPhotometryTests
    {
        private readonly ITestOutputHelper _out;
        private static readonly GalaxyParameters P = GalaxyParameters.Default;
        private static readonly SectorGenerator Gen = new SectorGenerator(0xC0FFEE, P);

        public SectorPhotometryTests(ITestOutputHelper output) => _out = output;

        private static List<SectorCoord> Around(SectorCoord c, int r)
        {
            var list = new List<SectorCoord>();
            for (int z = -r; z <= r; z++)
            for (int y = -r; y <= r; y++)
            for (int x = -r; x <= r; x++)
                list.Add(new SectorCoord(c.X + x, c.Y + y, c.Z + z));
            return list;
        }

        /// <summary>Origins: home, a generated star, a sector corner, the inner disc, high above the disc (empty sectors).</summary>
        private static IEnumerable<(GalaxyPosition origin, List<SectorCoord> sectors)> Cases()
        {
            yield return (HomeSystem.Position(P), Around(HomeSystem.Sector, 2));
            StarRecord star = Gen.GenerateStar(new SectorCoord(132, 0, 0), 7);
            yield return (GalaxyPosition.Of(star), Around(star.Id.Sector, 1));
            yield return (new GalaxyPosition(new SectorCoord(-300, 200, -1), 0, 0, 0), Around(new SectorCoord(-300, 200, -1), 1));
            yield return (new GalaxyPosition(new SectorCoord(200, -100, 1), 10.5, 63.9, 0.25), Around(new SectorCoord(200, -100, 1), 1));
            yield return (new GalaxyPosition(new SectorCoord(420, 0, 240), 32, 32, 32), Around(new SectorCoord(420, 0, 240), 2));
        }

        private static void AssertSame(VisibleStarList expected, VisibleStarList actual)
        {
            Assert.Equal(expected.Stars.Count, actual.Stars.Count);
            Assert.Equal(expected.StarsTested, actual.StarsTested);
            Assert.Equal(expected.SectorsSkipped, actual.SectorsSkipped);
            for (int i = 0; i < expected.Stars.Count; i++)
            {
                VisibleStar e = expected.Stars[i], a = actual.Stars[i];
                Assert.Equal(e.Id, a.Id);
                Assert.Equal(e.ApparentMagnitude, a.ApparentMagnitude);
                Assert.Equal(e.DistanceLy, a.DistanceLy);
                Assert.Equal(e.Direction, a.Direction);
                Assert.Equal(e.Color, a.Color);
            }
        }

        [Fact]
        public void Parallel_MatchesOneThread_AndTheOldImplementation_OnSeveralOrigins()
        {
            int total = 0;
            foreach (var (origin, sectors) in Cases())
                foreach (var (limit, max) in new[] { (6.5, 100_000), (9.0, 200), (30.0, 1) })
                {
                    var request = new VisibleStarRequest(origin, sectors, limit, max);
                    VisibleStarList old = Legacy.Run(Gen, StarEstimateMode.Evolved, request);
                    VisibleStarList one = new VisibleStarQuery(Gen, new VisibleStarQueryOptions { MaxDegreeOfParallelism = 1 }).Run(request);
                    // Eight threads with a cache far smaller than the request: every batch is built in parallel and evicted.
                    VisibleStarList many = new VisibleStarQuery(Gen, new VisibleStarQueryOptions { MaxDegreeOfParallelism = 8, MaxCacheBytes = 200_000 }).Run(request);
                    AssertSame(old, one);
                    AssertSame(one, many);
                    total += one.Stars.Count;
                }
            Assert.True(total > 1000, "total " + total);
        }

        [Fact]
        public void MainSequenceMode_MatchesTheOldImplementation()
        {
            var origin = new GalaxyPosition(new SectorCoord(132, 0, 0), 20, 40, 5);
            var request = new VisibleStarRequest(origin, Around(origin.Sector, 1), 8, 5000);
            var q = new VisibleStarQuery(Gen, new VisibleStarQueryOptions { Mode = StarEstimateMode.MainSequence, MaxDegreeOfParallelism = 4 });
            AssertSame(Legacy.Run(Gen, StarEstimateMode.MainSequence, request), q.Run(request));
        }

        [Fact]
        public void Build_MatchesTheOldBuild_StarForStar()
        {
            var sectors = new List<SectorCoord>(Around(HomeSystem.Sector, 1))
            {
                new SectorCoord(0, 0, 0), new SectorCoord(-1, -1, -1), new SectorCoord(100, -50, 3), new SectorCoord(2000, 0, 0),
            };
            foreach (StarEstimateMode mode in new[] { StarEstimateMode.Evolved, StarEstimateMode.MainSequence })
            {
                // One query reuses its buffers across sectors of different sizes; Build makes fresh ones.
                var q = new VisibleStarQuery(Gen, new VisibleStarQueryOptions { Mode = mode, MaxDegreeOfParallelism = 1 });
                foreach (SectorCoord s in sectors)
                {
                    Legacy.Photometry old = Legacy.Photometry.Build(Gen, s, mode);
                    foreach (SectorPhotometry sp in new[] { SectorPhotometry.Build(Gen, s, mode), q.GetSector(s) })
                    {
                        Assert.Equal(s, sp.Sector);
                        Assert.Equal(old.Count, sp.Count);
                        Assert.Equal(old.MinAbsMag, sp.MinAbsoluteMagnitude);
                        for (int i = 0; i < sp.Count; i++)
                        {
                            Assert.Equal(old.Index[i], sp.StarIndex(i));
                            Assert.Equal(old.X[i], sp.LocalMilliLyX(i));
                            Assert.Equal(old.Y[i], sp.LocalMilliLyY(i));
                            Assert.Equal(old.Z[i], sp.LocalMilliLyZ(i));
                            Assert.Equal(old.AbsMag[i], sp.AbsoluteMagnitude(i));
                            Assert.Equal(old.Rgb[i], sp.PackedRgb(i));
                        }
                    }
                }
            }
        }

        [Fact]
        public void PublicAccessors_DescribeTheGeneratedStars()
        {
            SectorPhotometry sp = SectorPhotometry.Build(Gen, HomeSystem.Sector);
            IReadOnlyList<StarRecord> stars = Gen.Generate(HomeSystem.Sector);
            int emitting = stars.Count(s => !double.IsPositiveInfinity(StarEstimate.Evolved(s, P).AbsoluteMagnitudeV));
            Assert.Equal(emitting, sp.Count);
            Assert.True(sp.Count > 500);
            Assert.Equal(Gen.Seed, sp.Seed);
            Assert.Equal((long)sp.Count * SectorPhotometry.BytesPerStar + 256, sp.SizeBytes);
            var seen = new HashSet<int>();
            for (int i = 0; i < sp.Count; i++)
            {
                StarRecord star = stars[sp.StarIndex(i)];
                Assert.True(seen.Add(sp.StarIndex(i)));
                Assert.Equal(star.Id, sp.IdOf(i));
                Assert.Equal(GalaxyPosition.Of(star), sp.Position(i));
                StarEstimate e = StarEstimate.Evolved(star, P);
                Assert.Equal((float)e.AbsoluteMagnitudeV, sp.AbsoluteMagnitude(i));
                SrgbColor c = sp.ColorOf(i);
                Assert.InRange(Math.Abs(Clamp(e.Color.R) - c.R), 0, 0.5 / 255 + 1e-6);
                Assert.InRange(Math.Abs(Clamp(e.Color.G) - c.G), 0, 0.5 / 255 + 1e-6);
                Assert.InRange(Math.Abs(Clamp(e.Color.B) - c.B), 0, 0.5 / 255 + 1e-6);
                Assert.Equal(c, SectorPhotometry.Unpack(sp.PackedRgb(i)));
                if (i > 0) Assert.True(sp.AbsoluteMagnitude(i) >= sp.AbsoluteMagnitude(i - 1));
            }
            Assert.Equal(sp.AbsoluteMagnitude(0), sp.MinAbsoluteMagnitude);
            Assert.Equal(0, SectorPhotometry.Build(Gen, new SectorCoord(2000, 0, 0)).Count);
            Assert.Equal(double.PositiveInfinity, SectorPhotometry.Build(Gen, new SectorCoord(2000, 0, 0)).MinAbsoluteMagnitude);
        }

        private static double Clamp(float v) => Math.Max(0, Math.Min(1, v));

        [Fact]
        public void GetSectors_KeepsTheInputOrder_AndFillsTheCache()
        {
            var sectors = Around(new SectorCoord(132, 0, 0), 1);
            sectors.Reverse();
            var q = new VisibleStarQuery(Gen, new VisibleStarQueryOptions { MaxDegreeOfParallelism = 6 });
            SectorPhotometry[] all = q.GetSectors(sectors);
            Assert.Equal(sectors.Count, all.Length);
            for (int i = 0; i < sectors.Count; i++)
            {
                Assert.Equal(sectors[i], all[i].Sector);
                Assert.Same(all[i], q.GetSector(sectors[i])); // cached
            }
            Assert.Equal(sectors.Count, q.CachedSectors);
            Assert.Equal(all.Sum(s => s.SizeBytes), q.CachedBytes);
            Assert.Empty(q.GetSectors(new SectorCoord[0]));
        }

        [Fact]
        public void Cache_IsBoundedByBytes_LeastRecentlyUsedFirst()
        {
            var sectors = Around(new SectorCoord(132, 0, 0), 1);
            long one = SectorPhotometry.Build(Gen, sectors[0]).SizeBytes;
            long budget = one * 6; // about five or six sectors
            var q = new VisibleStarQuery(Gen, new VisibleStarQueryOptions { MaxCacheBytes = budget, MaxDegreeOfParallelism = 4 });
            Assert.Equal(budget, q.MaxCacheBytes);
            var request = new VisibleStarRequest(new GalaxyPosition(sectors[13], 1, 2, 3), sectors, 9, 1000);
            VisibleStarList first = q.Run(request);
            Assert.InRange(q.CachedBytes, 1, budget);
            Assert.InRange(q.CachedSectors, 1, 12);

            // A sector touched after every insertion stays; one left alone is pushed out and rebuilt.
            SectorPhotometry kept = q.GetSector(sectors[0]);
            SectorPhotometry early = q.GetSector(sectors[1]);
            foreach (SectorCoord s in sectors.Skip(2).Take(14))
            {
                q.GetSector(s);
                q.GetSector(sectors[0]);
            }
            Assert.Same(kept, q.GetSector(sectors[0]));
            Assert.NotSame(early, q.GetSector(sectors[1]));
            Assert.InRange(q.CachedBytes, 1, budget);

            // Any budget, including none, gives the same list.
            var none = new VisibleStarQuery(Gen, new VisibleStarQueryOptions { MaxCacheBytes = 0 });
            AssertSame(first, none.Run(request));
            Assert.Equal(0, none.CachedSectors);
            Assert.Equal(0, none.CachedBytes);
            AssertSame(first, q.Run(request));

            q.ClearCache();
            Assert.Equal(0, q.CachedSectors);
            Assert.Equal(0, q.CachedBytes);
        }

        [Fact]
        public void Options_AreValidated_AndTheOldConstructorStillWorks()
        {
            Assert.Throws<ArgumentNullException>(() => new VisibleStarQuery(Gen, (VisibleStarQueryOptions)null!));
            Assert.Throws<ArgumentOutOfRangeException>(() => new VisibleStarQuery(Gen, new VisibleStarQueryOptions { MaxCacheBytes = -1 }));
            Assert.Throws<ArgumentOutOfRangeException>(() => new VisibleStarQuery(Gen, new VisibleStarQueryOptions { MaxCachedSectors = 0 }));
            Assert.Throws<ArgumentOutOfRangeException>(() => new VisibleStarQuery(Gen, new VisibleStarQueryOptions { MaxDegreeOfParallelism = -1 }));
            Assert.Throws<ArgumentOutOfRangeException>(() => new VisibleStarQuery(Gen, StarEstimateMode.Evolved, 0));

            var q = new VisibleStarQuery(Gen);
            Assert.Equal(VisibleStarQueryOptions.DefaultMaxCacheBytes, q.MaxCacheBytes);
            Assert.Equal(VisibleStarQueryOptions.DefaultDegreeOfParallelism, q.MaxDegreeOfParallelism);
            Assert.Equal(StarEstimateMode.Evolved, q.Mode);
            Assert.Same(Gen, q.Generator);
            Assert.Equal(3, new VisibleStarQuery(Gen, new VisibleStarQueryOptions { MaxDegreeOfParallelism = 3 }).MaxDegreeOfParallelism);
            Assert.True(VisibleStarQueryOptions.DefaultDegreeOfParallelism >= 1);
        }

        [Fact]
        public void Cancellation_StopsTheParallelBuild()
        {
            var q = new VisibleStarQuery(Gen, new VisibleStarQueryOptions { MaxDegreeOfParallelism = 4 });
            var sectors = Around(new SectorCoord(132, 0, 0), 1);
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            Assert.ThrowsAny<OperationCanceledException>(() => q.GetSectors(sectors, cts.Token));
            Assert.ThrowsAny<OperationCanceledException>(() => q.Run(new VisibleStarRequest(new GalaxyPosition(sectors[13], 1, 1, 1), sectors, 6, 10), cts.Token));
            Assert.ThrowsAny<OperationCanceledException>(() =>
                q.Run(new VisibleStarRequest(new GalaxyPosition(sectors[13], 1, 1, 1), new[] { new SectorCoord(5000, 0, 0) }, 6, 10), cts.Token));
        }

        [Fact]
        public async System.Threading.Tasks.Task ConcurrentRuns_ShareTheCache_AndAgree()
        {
            var sectors = Around(new SectorCoord(132, 0, 0), 1);
            var q = new VisibleStarQuery(Gen, new VisibleStarQueryOptions { MaxDegreeOfParallelism = 4, MaxCacheBytes = 4_000_000 });
            var request = new VisibleStarRequest(new GalaxyPosition(sectors[13], 5, 6, 7), sectors, 8, 3000);
            VisibleStarList expected = Legacy.Run(Gen, StarEstimateMode.Evolved, request);
            VisibleStarList[] runs = await System.Threading.Tasks.Task.WhenAll(Enumerable.Range(0, 4).Select(_ => q.RunAsync(request)));
            foreach (VisibleStarList run in runs) AssertSame(expected, run);
            _out.WriteLine($"{expected.Stars.Count} stars, cache {q.CachedSectors} sectors / {q.CachedBytes} bytes");
        }

        /// <summary>The implementation before P5 step 2, copied verbatim (single thread, unbounded cache) as the reference.</summary>
        private static class Legacy
        {
            public static VisibleStarList Run(SectorGenerator generator, StarEstimateMode mode, VisibleStarRequest request)
            {
                GalaxyParameters p = generator.Parameters;
                double size = p.SectorSizeLy;
                GalaxyPosition o = request.Origin;
                int n = request.MaxCount;
                double minD2 = request.MinDistanceLy * request.MinDistanceLy;

                var order = new List<(double dmin, SectorCoord s)>(request.Sectors.Count);
                foreach (SectorCoord s in request.Sectors)
                {
                    var (cx, cy, cz) = o.DeltaTo(new GalaxyPosition(s, 0, 0, 0), p);
                    double ox = Outside(-cx, size), oy = Outside(-cy, size), oz = Outside(-cz, size);
                    order.Add((Math.Sqrt(ox * ox + oy * oy + oz * oz), s));
                }
                order.Sort((a, b) => a.dmin.CompareTo(b.dmin));

                var heap = new List<(double m, int slot, int i)>();
                var used = new List<Photometry>();
                long tested = 0;
                int skipped = 0;
                if (n > 0)
                {
                    foreach (var (dmin, s) in order)
                    {
                        if (generator.ExpectedStarCountQ16(s) <= 0) continue;
                        Photometry sp = Photometry.Build(generator, s, mode);
                        if (sp.Count == 0) continue;
                        double best = ProceduralGalaxies.Core.MapData.Photometry.ApparentMagnitude(sp.MinAbsMag, dmin);
                        if (best > request.LimitingMagnitude || (heap.Count >= n && best >= heap[0].m))
                        {
                            skipped++;
                            continue;
                        }

                        int slot = used.Count;
                        used.Add(sp);
                        var (bx, by, bz) = o.DeltaTo(new GalaxyPosition(s, 0, 0, 0), p);
                        double modulusMin = ProceduralGalaxies.Core.MapData.Photometry.DistanceModulus(dmin);
                        for (int i = 0; i < sp.Count; i++)
                        {
                            double bound = sp.AbsMag[i] + modulusMin;
                            if (bound > request.LimitingMagnitude || (heap.Count >= n && bound >= heap[0].m)) break;
                            double dx = bx + sp.X[i] * 0.001, dy = by + sp.Y[i] * 0.001, dz = bz + sp.Z[i] * 0.001;
                            double d2 = dx * dx + dy * dy + dz * dz;
                            if (d2 < minD2) continue;
                            tested++;
                            double m = ProceduralGalaxies.Core.MapData.Photometry.ApparentMagnitudeFromDistanceSquared(sp.AbsMag[i], d2);
                            if (m > request.LimitingMagnitude) continue;
                            Offer(heap, n, m, slot, i);
                        }
                    }
                }

                var entries = heap.ToArray();
                Array.Sort(entries, (x, y) =>
                {
                    int c = x.m.CompareTo(y.m);
                    if (c != 0) return c;
                    c = x.slot.CompareTo(y.slot);
                    return c != 0 ? c : x.i.CompareTo(y.i);
                });
                var stars = new VisibleStar[entries.Length];
                for (int k = 0; k < entries.Length; k++)
                {
                    var (m, slot, i) = entries[k];
                    Photometry sp = used[slot];
                    var (bx, by, bz) = o.DeltaTo(new GalaxyPosition(sp.Sector, 0, 0, 0), p);
                    var v = new Double3(bx + sp.X[i] * 0.001, by + sp.Y[i] * 0.001, bz + sp.Z[i] * 0.001);
                    double d = v.Length;
                    uint c = sp.Rgb[i];
                    var color = new SrgbColor(((c >> 16) & 0xFF) / 255f, ((c >> 8) & 0xFF) / 255f, (c & 0xFF) / 255f);
                    stars[k] = new VisibleStar(v / d, (float)m, color, new Vbid(generator.Seed, sp.Sector, sp.Index[i]), d);
                }
                return new VisibleStarList(o, stars, tested, skipped);
            }

            private static void Offer(List<(double m, int slot, int i)> h, int capacity, double m, int slot, int i)
            {
                if (h.Count < capacity)
                {
                    h.Add((m, slot, i));
                    int k = h.Count - 1;
                    while (k > 0)
                    {
                        int parent = (k - 1) >> 1;
                        if (h[parent].m >= h[k].m) break;
                        (h[parent], h[k]) = (h[k], h[parent]);
                        k = parent;
                    }
                }
                else if (m < h[0].m)
                {
                    h[0] = (m, slot, i);
                    int k = 0, count = h.Count;
                    while (true)
                    {
                        int l = 2 * k + 1, r = l + 1, big = k;
                        if (l < count && h[l].m > h[big].m) big = l;
                        if (r < count && h[r].m > h[big].m) big = r;
                        if (big == k) break;
                        (h[big], h[k]) = (h[k], h[big]);
                        k = big;
                    }
                }
            }

            private static double Outside(double v, double size) => v < 0 ? -v : v > size ? v - size : 0;

            public sealed class Photometry
            {
                private Photometry(SectorCoord sector, int[] index, int[] x, int[] y, int[] z, float[] absMag, uint[] rgb)
                {
                    Sector = sector;
                    Index = index;
                    X = x;
                    Y = y;
                    Z = z;
                    AbsMag = absMag;
                    Rgb = rgb;
                    Count = index.Length;
                    MinAbsMag = Count > 0 ? absMag[0] : double.PositiveInfinity;
                }

                public SectorCoord Sector { get; }
                public int Count { get; }
                public int[] Index { get; }
                public int[] X { get; }
                public int[] Y { get; }
                public int[] Z { get; }
                public float[] AbsMag { get; }
                public uint[] Rgb { get; }
                public double MinAbsMag { get; }

                public static Photometry Build(SectorGenerator generator, SectorCoord sector, StarEstimateMode mode)
                {
                    int count = generator.StarCount(sector);
                    GalaxyParameters p = generator.Parameters;
                    var stars = new StarRecord[count];
                    var mags = new float[count];
                    var colours = new uint[count];
                    var perm = new int[count];
                    int k = 0;
                    for (int i = 0; i < count; i++)
                    {
                        StarRecord star = generator.GenerateStar(sector, i);
                        StarEstimate e = mode == StarEstimateMode.Evolved ? StarEstimate.Evolved(star, p) : StarEstimate.MainSequence(star);
                        if (double.IsPositiveInfinity(e.AbsoluteMagnitudeV)) continue;
                        SrgbColor c = e.Color;
                        stars[k] = star;
                        mags[k] = (float)e.AbsoluteMagnitudeV;
                        colours[k] = (uint)(Byte(c.R) << 16 | Byte(c.G) << 8 | Byte(c.B));
                        perm[k] = k;
                        k++;
                    }
                    var keys = new float[k];
                    Array.Copy(mags, keys, k);
                    Array.Resize(ref perm, k);
                    Array.Sort(keys, perm);

                    var index = new int[k];
                    var x = new int[k];
                    var y = new int[k];
                    var z = new int[k];
                    var rgb = new uint[k];
                    for (int j = 0; j < k; j++)
                    {
                        StarRecord star = stars[perm[j]];
                        index[j] = star.Id.StarIndex;
                        x[j] = star.LocalMilliLyX;
                        y[j] = star.LocalMilliLyY;
                        z[j] = star.LocalMilliLyZ;
                        rgb[j] = colours[perm[j]];
                    }
                    return new Photometry(sector, index, x, y, z, keys, rgb);
                }

                private static int Byte(float c) => (int)Math.Round(Math.Max(0, Math.Min(1, c)) * 255);
            }
        }
    }
}
