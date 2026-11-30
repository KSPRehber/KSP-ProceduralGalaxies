using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.MapData;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Orbits;
using Xunit;
using Xunit.Abstractions;

namespace ProceduralGalaxies.Core.Tests.MapData
{
    public class VisibleStarQueryTests
    {
        private readonly ITestOutputHelper _out;
        private static readonly GalaxyParameters P = GalaxyParameters.Default;
        private static readonly SectorGenerator Gen = new SectorGenerator(0xC0FFEE, P);

        public VisibleStarQueryTests(ITestOutputHelper output) => _out = output;

        private static List<SectorCoord> Around(SectorCoord c, int r)
        {
            var list = new List<SectorCoord>();
            for (int z = -r; z <= r; z++)
            for (int y = -r; y <= r; y++)
            for (int x = -r; x <= r; x++)
                list.Add(new SectorCoord(c.X + x, c.Y + y, c.Z + z));
            return list;
        }

        [Fact]
        public void MatchesBruteForce_AndExcludesTheOriginStar()
        {
            var home = new SectorCoord(132, 0, 0);
            StarRecord own = Gen.GenerateStar(home, 7);
            GalaxyPosition origin = GalaxyPosition.Of(own);
            var sectors = Around(home, 1);
            const double limit = 7.0;
            const int max = 300;

            var q = new VisibleStarQuery(Gen);
            VisibleStarList list = q.Run(new VisibleStarRequest(origin, sectors, limit, max));

            // Brute force over every star of every sector.
            var all = new List<(double m, Vbid id)>();
            foreach (var s in sectors)
                foreach (var star in Gen.Generate(s))
                {
                    double d = origin.DistanceLy(GalaxyPosition.Of(star), P);
                    if (d < 1e-3) continue;
                    var e = StarEstimate.Evolved(star, P);
                    if (double.IsInfinity(e.AbsoluteMagnitudeV)) continue;
                    double m = Photometry.ApparentMagnitude((float)e.AbsoluteMagnitudeV, d);
                    if (m <= limit) all.Add((m, star.Id));
                }
            all.Sort((a, b) => a.m.CompareTo(b.m));
            var expected = all.Take(max).ToList();

            Assert.Equal(expected.Count, list.Stars.Count);
            Assert.True(list.Stars.Count > 10, "count " + list.Stars.Count);
            for (int i = 0; i < expected.Count; i++)
                Assert.Equal(expected[i].m, list.Stars[i].ApparentMagnitude, 3);
            Assert.DoesNotContain(list.Stars, v => v.Id.Equals(own.Id));

            for (int i = 0; i < list.Stars.Count; i++)
            {
                VisibleStar v = list.Stars[i];
                Assert.Equal(1.0, v.Direction.Length, 9);
                Assert.True(v.ApparentMagnitude <= limit);
                if (i > 0) Assert.True(v.ApparentMagnitude >= list.Stars[i - 1].ApparentMagnitude);
                // Direction and distance agree with the star's real position.
                StarRecord star = Gen.GenerateStar(v.Id.Sector, v.Id.StarIndex);
                var (dx, dy, dz) = origin.DeltaTo(GalaxyPosition.Of(star), P);
                Assert.Equal(v.DistanceLy, Math.Sqrt(dx * dx + dy * dy + dz * dz), 6);
                Assert.Equal(dx / v.DistanceLy, v.Direction.X, 9);
            }
            _out.WriteLine($"{list.Stars.Count} stars, brightest {list.Stars[0].ApparentMagnitude:0.00}, tested {list.StarsTested}, skipped sectors {list.SectorsSkipped}");
        }

        [Fact]
        public void EdgeCases()
        {
            var q = new VisibleStarQuery(Gen, StarEstimateMode.MainSequence, maxCachedSectors: 2);
            var origin = new GalaxyPosition(new SectorCoord(132, 0, 0), 1, 1, 1);
            Assert.Empty(q.Run(new VisibleStarRequest(origin, Around(origin.Sector, 1), 6, 0)).Stars);
            Assert.Empty(q.Run(new VisibleStarRequest(origin, new SectorCoord[0], 6, 100)).Stars);
            Assert.Empty(q.Run(new VisibleStarRequest(origin, new[] { new SectorCoord(5000, 0, 0) }, 30, 100)).Stars);
            var few = q.Run(new VisibleStarRequest(origin, Around(origin.Sector, 1), 30, 5));
            Assert.Equal(5, few.Stars.Count);
            Assert.True(q.CachedSectors <= 2);

            using var cts = new CancellationTokenSource();
            cts.Cancel();
            Assert.ThrowsAny<OperationCanceledException>(() => q.Run(new VisibleStarRequest(origin, Around(origin.Sector, 1), 6, 10), cts.Token));
        }

        [Fact]
        public async System.Threading.Tasks.Task Perf_RunAsync_27Sectors()
        {
            var home = new SectorCoord(132, 0, 0);
            var origin = new GalaxyPosition(home, 32, 32, 32);
            var sectors = Around(home, 1);
            var q = new VisibleStarQuery(Gen);
            var sw = Stopwatch.StartNew();
            VisibleStarList cold = await q.RunAsync(new VisibleStarRequest(origin, sectors, 9, 20_000));
            double coldMs = sw.Elapsed.TotalMilliseconds;
            sw.Restart();
            VisibleStarList warm = q.Run(new VisibleStarRequest(origin.Offset(3, -2, 1, P), sectors, 9, 20_000));
            double warmMs = sw.Elapsed.TotalMilliseconds;
            long total = sectors.Sum(s => (long)Gen.StarCount(s));
            _out.WriteLine($"27 sectors, {total} stars: cold {coldMs:0} ms, warm {warmMs:0.0} ms, {cold.Stars.Count} visible (m<=9), tested {warm.StarsTested}");
            Assert.True(cold.Stars.Count > 0);
            Assert.True(coldMs < 30_000 && warmMs < 5_000);
        }
    }

    public class AngularPickerTests
    {
        private readonly ITestOutputHelper _out;

        public AngularPickerTests(ITestOutputHelper output) => _out = output;

        private static (Double3[] dirs, float[] mags) RandomStars(int n, int seed)
        {
            var rng = new Random(seed);
            var dirs = new Double3[n];
            var mags = new float[n];
            for (int i = 0; i < n; i++)
            {
                // Uniform on the sphere.
                double z = rng.NextDouble() * 2 - 1, phi = rng.NextDouble() * 2 * Math.PI, r = Math.Sqrt(1 - z * z);
                dirs[i] = new Double3(r * Math.Cos(phi), r * Math.Sin(phi), z);
                mags[i] = (float)(rng.NextDouble() * 8 - 1);
            }
            // Stars exactly on cube edges and corners.
            dirs[0] = new Double3(1, 1, 1);
            dirs[1] = new Double3(-1, 1, 0);
            dirs[2] = new Double3(0, 0, -1);
            return (dirs, mags);
        }

        private static int BruteForce(Double3[] dirs, float[] mags, Double3 d, double maxAngle)
        {
            d = d.Normalized();
            int best = -1;
            for (int i = 0; i < dirs.Length; i++)
            {
                double a = 2 * Math.Asin(Math.Min(1, (dirs[i].Normalized() - d).Length / 2));
                if (a > maxAngle) continue;
                if (best < 0 || mags[i] < mags[best]) best = i;
            }
            return best;
        }

        [Fact]
        public void MatchesBruteForce_IncludingEdgesCornersAndWideCones()
        {
            var (dirs, mags) = RandomStars(5000, 1);
            var picker = AngularPicker.Build(dirs, mags);
            var rng = new Random(2);
            var queries = new List<Double3> { new Double3(1, 1, 1), new Double3(-1, 1, 0.001), new Double3(0, 0, -1), new Double3(1, 0, 0) };
            for (int i = 0; i < 400; i++) queries.Add(new Double3(rng.NextDouble() - 0.5, rng.NextDouble() - 0.5, rng.NextDouble() - 0.5));
            foreach (double angle in new[] { 0.002, 0.01, 0.05, 0.3, 2.0, 4.0 })
                foreach (var q in queries)
                {
                    int expected = BruteForce(dirs, mags, q, angle);
                    PickResult r = picker.Pick(q, angle);
                    Assert.Equal(expected, r.Index);
                    if (r.Found) Assert.True(r.AngleRad <= angle + 1e-12);
                }
        }

        [Fact]
        public void PixelThreshold_PicksBrightestWithin()
        {
            var view = new Double3(0.3, -0.8, 0.2).Normalized();
            Double3 side = Double3.Cross(view, Double3.UnitZ).Normalized();
            double radPerPx = AngularPicker.RadiansPerPixel(60 * Math.PI / 180, 1080);
            var dirs = new[] { view + side * (2 * radPerPx), view + side * (6 * radPerPx), view + side * (12 * radPerPx) };
            var mags = new float[] { 5f, 2f, -1f };
            var picker = AngularPicker.Build(dirs, mags);
            Assert.Equal(1, picker.Pick(view, 60 * Math.PI / 180, 1080, 8).Index);   // brightest within 8 px
            Assert.Equal(0, picker.Pick(view, 60 * Math.PI / 180, 1080, 4).Index);
            Assert.Equal(2, picker.Pick(view, 60 * Math.PI / 180, 1080, 13).Index);
            Assert.False(picker.Pick(-view, 60 * Math.PI / 180, 1080, 8).Found);
            Assert.False(picker.Pick(Double3.Zero, 1.0).Found);
            Assert.False(AngularPicker.Build(new Double3[0], new float[0]).Pick(view, 1).Found);
        }

        [Fact]
        public void Perf_20kStars()
        {
            var (dirs, mags) = RandomStars(20_000, 3);
            AngularPicker.Build(dirs, mags); // warm-up (JIT)
            var sw = Stopwatch.StartNew();
            var picker = AngularPicker.Build(dirs, mags);
            double buildMs = sw.Elapsed.TotalMilliseconds;
            var rng = new Random(4);
            double thr = 8 * AngularPicker.RadiansPerPixel(Math.PI / 3, 1080);
            const int picks = 20_000;
            int found = 0;
            sw.Restart();
            for (int i = 0; i < picks; i++)
                if (picker.Pick(new Double3(rng.NextDouble() - 0.5, rng.NextDouble() - 0.5, rng.NextDouble() - 0.5), thr).Found) found++;
            double pickUs = sw.Elapsed.TotalMilliseconds * 1000 / picks;
            _out.WriteLine($"20k stars: build {buildMs:0.0} ms, pick {pickUs:0.0} us ({found} hits)");
            Assert.True(buildMs < 1000, "build " + buildMs);
            Assert.True(pickUs < 1000, "pick " + pickUs);
        }
    }
}
