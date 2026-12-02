using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Map;
using ProceduralGalaxies.Core.MapData;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Sky;
using Xunit;
using Xunit.Abstractions;

namespace ProceduralGalaxies.Core.Tests.Map
{
    /// <summary>The resolved stars around home for a 400 ly view (~250 k), built once for the picker tests.</summary>
    public sealed class HomeResolvedStars
    {
        public static readonly GalaxyParameters P = GalaxyParameters.Default;
        public static readonly SectorGenerator Gen = new SectorGenerator(0xC0FFEE, P);
        public static readonly GalaxyPosition Home = HomeSystem.Position(P);

        public HomeResolvedStars()
        {
            var sw = Stopwatch.StartNew();
            Set = ResolveBudget.Select(Gen, Home, 400);
            Sectors = new VisibleStarQuery(Gen).GetSectors(Set.Sectors);
            BuildMs = sw.Elapsed.TotalMilliseconds;
            StarCount = Sectors.Sum(s => (long)s.Count);
        }

        public ResolveSet Set { get; }
        public IReadOnlyList<SectorPhotometry> Sectors { get; }
        public long StarCount { get; }
        public double BuildMs { get; }
    }

    public class MapScreenPickerTests : IClassFixture<HomeResolvedStars>
    {
        private const double Deg = Math.PI / 180;
        private static readonly GalaxyParameters P = HomeResolvedStars.P;
        private static readonly GalaxyPosition Home = HomeResolvedStars.Home;
        private readonly ITestOutputHelper _out;
        private readonly HomeResolvedStars _stars;

        public MapScreenPickerTests(HomeResolvedStars stars, ITestOutputHelper output)
        {
            _stars = stars;
            _out = output;
        }

        private static void AssertSame(MapStarPick expected, MapStarPick actual)
        {
            Assert.Equal(expected.Found, actual.Found);
            Assert.Same(expected.Sector, actual.Sector);
            Assert.Equal(expected.Index, actual.Index);
            Assert.Equal(expected.Id, actual.Id);
            Assert.Equal(expected.ApparentMagnitude, actual.ApparentMagnitude);
            Assert.Equal(expected.DistancePx, actual.DistancePx);
            Assert.Equal(expected.DepthLy, actual.DepthLy);
        }

        /// <summary>Step-10 exit test: 100 picks over real sectors around home match a brute-force check.</summary>
        [Fact]
        public void HundredPicks_MatchBruteForce()
        {
            IReadOnlyList<SectorPhotometry> sectors = _stars.Sectors;
            _out.WriteLine($"{sectors.Count} sectors, {_stars.StarCount} stars (expected {_stars.Set.ExpectedStars}), built in {_stars.BuildMs:0} ms");
            Assert.InRange(_stars.StarCount, 150_000, 400_000);

            var rng = new Random(21);
            double[] limits = { 6, 9, 12, 16, 40 };
            int found = 0, onStar = 0, inside = 0;
            int picks = int.TryParse(Environment.GetEnvironmentVariable("PG_MAP_PICKS"), out int n) ? n : 100;
            for (int k = 0; k < picks; k++)
            {
                var focus = Home.Offset(rng.NextDouble() * 300 - 150, rng.NextDouble() * 300 - 150, rng.NextDouble() * 120 - 60, P);
                var cam = new GalaxyMapCamera(P, focus, Math.Pow(10, rng.NextDouble() * 3.8 - 0.5)) // 0.3 to 2 000 ly
                {
                    HeadingRad = rng.NextDouble() * 2 * Math.PI,
                    PitchRad = (rng.NextDouble() * 180 - 90) * Deg,
                };
                if (k % 4 == 3) cam.SetScreen(1280 + rng.Next(2000), 720 + rng.Next(1000));
                MapCameraSnapshot s = cam.Snapshot();
                if (s.DistanceLy < 150) inside++; // the eye is inside the resolved stars: the near plane cuts through sectors

                double x = rng.NextDouble() * s.ScreenWidthPx, y = rng.NextDouble() * s.ScreenHeightPx;
                // Two picks in three aim near a bright star on screen, so many hit something.
                for (int attempt = 0; k % 3 != 2 && attempt < 200; attempt++)
                {
                    SectorPhotometry sp = sectors[rng.Next(sectors.Count)];
                    if (sp.Count > 0 && s.Project(sp.Position(rng.Next(Math.Min(sp.Count, 50))), out double sx, out double sy, out _) &&
                        sx >= 0 && sx <= s.ScreenWidthPx && sy >= 0 && sy <= s.ScreenHeightPx)
                    {
                        x = sx + rng.NextDouble() * 10 - 5;
                        y = sy + rng.NextDouble() * 10 - 5;
                        onStar++;
                        break;
                    }
                }
                double limit = limits[rng.Next(limits.Length)];
                double radius = k % 5 == 4 ? 20 : 8;

                MapStarPick expected = MapScreenPicker.PickBruteForce(s, sectors, x, y, limit, radius);
                MapStarPick actual = MapScreenPicker.Pick(s, sectors, x, y, limit, radius);
                AssertSame(expected, actual);
                if (!actual.Found) continue;
                found++;
                Assert.True(actual.ApparentMagnitude <= limit);
                Assert.True(actual.DistancePx <= radius);
                // The reported numbers agree with the public projection of the star.
                Assert.True(s.Project(actual.Position, out double px, out double py, out double depth));
                Assert.Equal(px, actual.XPx, 6);
                Assert.Equal(py, actual.YPx, 6);
                Assert.Equal(depth, actual.DepthLy, 6);
                double m = Photometry.ApparentMagnitude(actual.Sector!.AbsoluteMagnitude(actual.Index), s.Eye.DistanceLy(actual.Position, P));
                Assert.Equal(m, actual.ApparentMagnitude, 9);
                Assert.Equal(actual.Sector.IdOf(actual.Index), actual.Id);
            }
            _out.WriteLine($"{picks} picks: {found} found, {onStar} aimed at a star, {inside} with the eye inside the resolved stars");
            Assert.True(found >= picks * 4 / 10, "found " + found);
            Assert.True(inside >= picks / 10, "inside " + inside);
        }

        [Fact]
        public void PicksTheBrightest_TiesToTheNearerOnScreen()
        {
            // The home sector seen top-down, 64 ly wide: pick around its brightest star.
            SectorPhotometry sp = SectorPhotometry.Build(HomeResolvedStars.Gen, HomeSystem.Sector);
            var list = new[] { sp };
            MapCameraSnapshot s = new GalaxyMapCamera(P, Home, 64).Snapshot();
            Assert.True(s.Project(sp.Position(0), out double x0, out double y0, out _));
            MapStarPick pick = MapScreenPicker.Pick(s, list, x0 + 3, y0 - 2, 30, 8);
            Assert.True(pick.Found);
            // Brightest within 8 px: no star within the radius is brighter.
            for (int i = 0; i < sp.Count; i++)
            {
                if (!s.Project(sp.Position(i), out double x, out double y, out _)) continue;
                if (Math.Sqrt((x - x0 - 3) * (x - x0 - 3) + (y - y0 + 2) * (y - y0 + 2)) > 8) continue;
                double m = Photometry.ApparentMagnitude(sp.AbsoluteMagnitude(i), s.Eye.DistanceLy(sp.Position(i), P));
                Assert.True(m >= pick.ApparentMagnitude - 1e-9);
            }
            Assert.False(MapScreenPicker.Pick(s, list, x0 + 3, y0 - 2, pick.ApparentMagnitude - 0.001, 8).Index == pick.Index);
            Assert.False(MapScreenPicker.Pick(s, list, -1000, -1000, 30, 8).Found);
            Assert.False(MapScreenPicker.Pick(s, new SectorPhotometry[0], x0, y0, 30, 8).Found);
            Assert.False(MapScreenPicker.Pick(s, list, x0, y0, 30, -1).Found);
            Assert.Equal(-1, MapStarPick.None.Index);
            Assert.Null(MapStarPick.None.Id);

            // Two copies of the same sector: equal magnitudes and distances, so the first in the list wins.
            SectorPhotometry twin = SectorPhotometry.Build(HomeResolvedStars.Gen, HomeSystem.Sector);
            MapStarPick a = MapScreenPicker.Pick(s, new[] { sp, twin }, x0 + 3, y0 - 2, 30, 8);
            Assert.Same(sp, a.Sector);
            MapStarPick b = MapScreenPicker.Pick(s, new[] { twin, sp }, x0 + 3, y0 - 2, 30, 8);
            Assert.Same(twin, b.Sector);
        }

        [Fact]
        public void SectorsBehindTheCamera_AreNeverPicked()
        {
            SectorPhotometry sp = SectorPhotometry.Build(HomeResolvedStars.Gen, HomeSystem.Sector);
            // Top-down from just below the home sector, looking down: the sector is behind the eye.
            var below = new GalaxyPosition(HomeSystem.Sector, 32, 32, -100);
            MapCameraSnapshot s = new GalaxyMapCamera(P, below, 10).Snapshot();
            for (int k = 0; k < 20; k++)
            {
                double x = 96 * k, y = 54 * k;
                Assert.False(MapScreenPicker.Pick(s, new[] { sp }, x, y, 99, 50).Found);
                Assert.False(MapScreenPicker.PickBruteForce(s, new[] { sp }, x, y, 99, 50).Found);
            }
        }

        [Fact]
        public void Perf_PickOverTheResolvedStarsAroundHome()
        {
            IReadOnlyList<SectorPhotometry> sectors = _stars.Sectors;
            var rng = new Random(22);
            var cameras = new (string name, MapCameraSnapshot snap)[]
            {
                ("top-down 400 ly", new GalaxyMapCamera(P, Home, 400).Snapshot()),
                ("tilted 40° 400 ly", new GalaxyMapCamera(P, Home, 400) { PitchRad = 40 * Deg, HeadingRad = 1 }.Snapshot()),
                ("edge-on 10° 200 ly", new GalaxyMapCamera(P, Home, 200) { PitchRad = 10 * Deg, HeadingRad = 2 }.Snapshot()),
                ("inside, 20 ly", new GalaxyMapCamera(P, Home, 20) { PitchRad = 30 * Deg }.Snapshot()),
            };
            // Warm up the JIT.
            for (int i = 0; i < 20; i++) MapScreenPicker.Pick(cameras[0].snap, sectors, 960, 540, 12);
            MapScreenPicker.PickBruteForce(cameras[0].snap, sectors, 960, 540, 12);

            // A typical spot: a map limit around 12, or any limit from outside the resolved stars. The eye inside the cloud
            // with no magnitude limit at all is the worst case.
            double worstTypical = 0, worstAll = 0;
            foreach (var (name, s) in cameras)
                foreach (double limit in new[] { 12.0, 40.0 })
                {
                    const int picks = 200;
                    var times = new double[picks];
                    int found = 0;
                    var sw = new Stopwatch();
                    for (int i = 0; i < picks; i++)
                    {
                        double x = rng.NextDouble() * 1920, y = rng.NextDouble() * 1080;
                        sw.Restart();
                        if (MapScreenPicker.Pick(s, sectors, x, y, limit).Found) found++;
                        times[i] = sw.Elapsed.TotalMilliseconds;
                    }
                    Array.Sort(times);
                    double mean = times.Average();
                    sw.Restart();
                    MapScreenPicker.PickBruteForce(s, sectors, 960, 540, limit);
                    double bruteMs = sw.Elapsed.TotalMilliseconds;
                    _out.WriteLine($"{name}, m <= {limit}: mean {mean:0.000} ms, median {times[picks / 2]:0.000} ms, " +
                                   $"max {times[picks - 1]:0.000} ms ({found}/{picks} found); brute force {bruteMs:0.0} ms");
                    bool typical = limit <= 12 || s.DistanceLy > 100;
                    if (typical) worstTypical = Math.Max(worstTypical, mean);
                    worstAll = Math.Max(worstAll, mean);
                }
            _out.WriteLine($"{sectors.Count} sectors, {_stars.StarCount} stars; worst mean {worstTypical:0.000} ms typical, {worstAll:0.000} ms overall");
            Assert.True(worstTypical < 2, "mean pick " + worstTypical + " ms");
            Assert.True(worstAll < 10, "mean pick " + worstAll + " ms");
        }
    }
}
