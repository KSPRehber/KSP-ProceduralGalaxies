using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Map;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Sky;
using Xunit;
using Xunit.Abstractions;

namespace ProceduralGalaxies.Core.Tests.Map
{
    public class ResolveBudgetTests
    {
        private static readonly GalaxyParameters P = GalaxyParameters.Default;
        private static readonly SectorGenerator Gen = new SectorGenerator(0xC0FFEE, P);
        private readonly ITestOutputHelper _out;

        public ResolveBudgetTests(ITestOutputHelper output) => _out = output;

        // Research 19 §3.2 positions: home (centre of 420.0.0), the inner disc (centre of 132.0.0) and 2 000 ly from the
        // centre, all 32 ly above the plane like home.
        private static readonly GalaxyPosition Home = HomeSystem.Position(P);
        private static readonly GalaxyPosition Inner = GalaxyPosition.CentreOf(new SectorCoord(132, 0, 0), P);
        private static readonly GalaxyPosition Core = new GalaxyPosition(new SectorCoord(31, 0, 0), 16, 32, 32);

        // The radius of a sphere with the volume of the set's sectors.
        private static double EquivalentRadius(ResolveSet set) => Math.Pow(3 * set.Sectors.Count * Math.Pow(64, 3) / (4 * Math.PI), 1 / 3.0);

        private static double NearestLy(GalaxyPosition focus, SectorCoord s)
        {
            var (bx, by, bz) = focus.DeltaTo(new GalaxyPosition(s, 0, 0, 0), P);
            double size = P.SectorSizeLy;
            double Out(double b) => b > 0 ? b : b + size < 0 ? -(b + size) : 0;
            double ox = Out(bx), oy = Out(by), oz = Out(bz);
            return Math.Sqrt(ox * ox + oy * oy + oz * oz);
        }

        [Fact]
        public void Numbers_AtHomeInnerAndCore_MatchResearch19()
        {
            var results = new List<(string name, ResolveSet set)>();
            foreach (var (name, focus) in new[] { ("home 26 880 ly", Home), ("inner 8 448 ly", Inner), ("core 2 000 ly", Core) })
            {
                var sw = Stopwatch.StartNew();
                ResolveSet set = ResolveBudget.Select(Gen, focus, 400);
                double ms = sw.Elapsed.TotalMilliseconds;
                results.Add((name, set));
                _out.WriteLine($"{name}, 400 ly view: radius {set.RadiusLy:0.0} ly ({EquivalentRadius(set):0} ly by volume), " +
                               $"{set.Sectors.Count} sectors, {set.ExpectedStars} stars expected (cap {set.CapLy}, budget reached: " +
                               $"{set.BudgetReached}), {ms:0.00} ms");
                Assert.True(set.ExpectedStars <= ResolveBudget.DefaultBudgetStars);
                Assert.Equal(256, set.CapLy);
            }
            // Research 19 §3.2 estimated 256, ~128 and ~100 ly from a sphere with the arms ignored. The set is whole sectors
            // (its volume is a sphere some 45 ly wider than the radius it guarantees) and home sits on an arm (about ×1.2),
            // so the guaranteed radius comes out smaller: about 189, 96 and 45 ly.
            double home = results[0].set.RadiusLy, inner = results[1].set.RadiusLy, core = results[2].set.RadiusLy;
            Assert.InRange(home, 170, 256);
            Assert.InRange(EquivalentRadius(results[0].set), 220, 256);
            Assert.InRange(inner, 80, 140);
            Assert.InRange(core, 32, 80);
            Assert.True(core < inner && inner < home);
            Assert.True(results[0].set.ExpectedStars > 200_000); // the budget is nearly used up at home too

            // Smaller views cap the radius; a 10 ly view still resolves 32 ly.
            ResolveSet small = ResolveBudget.Select(Gen, Home, 10);
            Assert.Equal(32, small.CapLy);
            Assert.Equal(32, small.RadiusLy);
            Assert.False(small.BudgetReached);
            _out.WriteLine($"home, 10 ly view: {small.Sectors.Count} sectors, {small.ExpectedStars} stars expected");
            ResolveSet mid = ResolveBudget.Select(Gen, Home, 100);
            Assert.Equal(100, mid.CapLy);
            Assert.Equal(100, mid.RadiusLy);
            _out.WriteLine($"home, 100 ly view: {mid.Sectors.Count} sectors, {mid.ExpectedStars} stars expected");

            // At 10 % density the budget stretches to the cap everywhere.
            var thin = new SectorGenerator(0xC0FFEE, new GalaxyParameters(densityPerMille: 100));
            foreach (var (name, focus) in new[] { ("home", Home), ("inner", Inner), ("core", Core) })
            {
                ResolveSet set = ResolveBudget.Select(thin, focus, 400);
                _out.WriteLine($"10 % density, {name}: radius {set.RadiusLy:0.0} ly, {set.Sectors.Count} sectors, {set.ExpectedStars} stars expected");
            }
        }

        [Fact]
        public void Select_IsDeterministic_NearestFirst_AndCoversItsRadius()
        {
            var rng = new Random(31);
            var foci = new List<GalaxyPosition> { Home, Inner, Core, new GalaxyPosition(new SectorCoord(420, 0, 0), 0, 0, 0) };
            for (int i = 0; i < 6; i++)
                foci.Add(new GalaxyPosition(new SectorCoord(rng.Next(-600, 600), rng.Next(-600, 600), rng.Next(-30, 30)),
                    rng.NextDouble() * 64, rng.NextDouble() * 64, rng.NextDouble() * 64));
            foreach (GalaxyPosition focus in foci)
                foreach (double width in new[] { 5.0, 120, 400, 5000 })
                {
                    ResolveSet a = ResolveBudget.Select(Gen, focus, width);
                    ResolveSet b = ResolveBudget.Select(Gen, focus, width);
                    Assert.Equal(a.Sectors, b.Sectors);
                    Assert.Equal(a.RadiusLy, b.RadiusLy);
                    Assert.Equal(a.ExpectedStars, b.ExpectedStars);

                    Assert.Equal(focus.Sector, a.Sectors[0]);
                    double prev = 0;
                    long sumQ16 = 0;
                    foreach (SectorCoord s in a.Sectors)
                    {
                        double d = NearestLy(focus, s);
                        Assert.True(d >= prev);
                        Assert.True(d <= a.CapLy);
                        prev = d;
                        sumQ16 += Gen.ExpectedStarCountQ16(s);
                    }
                    Assert.Equal((sumQ16 + 0x8000) >> 16, a.ExpectedStars);
                    Assert.True(sumQ16 <= ResolveBudget.DefaultBudgetStars << 16 || a.Sectors.Count == 1);

                    // Every sector that comes closer than the radius is in the set.
                    var inSet = new HashSet<SectorCoord>(a.Sectors);
                    long n = (long)Math.Ceiling(a.CapLy / 64) + 1;
                    for (long dz = -n; dz <= n; dz++)
                    for (long dy = -n; dy <= n; dy++)
                    for (long dx = -n; dx <= n; dx++)
                    {
                        var s = new SectorCoord(focus.Sector.X + dx, focus.Sector.Y + dy, focus.Sector.Z + dz);
                        double d = NearestLy(focus, s);
                        if (d < a.RadiusLy) Assert.Contains(s, inSet);
                        if (d > a.CapLy) Assert.DoesNotContain(s, inSet);
                    }
                    Assert.Equal(a.BudgetReached, a.RadiusLy < a.CapLy || inSet.Count < CountWithin(focus, a.CapLy));
                }
        }

        private static int CountWithin(GalaxyPosition focus, double cap)
        {
            int count = 0;
            long n = (long)Math.Ceiling(cap / 64) + 1;
            for (long dz = -n; dz <= n; dz++)
            for (long dy = -n; dy <= n; dy++)
            for (long dx = -n; dx <= n; dx++)
                if (NearestLy(focus, new SectorCoord(focus.Sector.X + dx, focus.Sector.Y + dy, focus.Sector.Z + dz)) <= cap) count++;
            return count;
        }

        [Fact]
        public void Select_KeepsTheFocusSector_AndHonoursItsArguments()
        {
            // No budget: just the focus's own sector, even on a sector corner where neighbours tie with it.
            var corner = new GalaxyPosition(new SectorCoord(30, 2, 0), 0, 0, 0);
            ResolveSet none = ResolveBudget.Select(Gen, corner, 400, budgetStars: 0);
            Assert.Equal(new[] { new SectorCoord(30, 2, 0) }, none.Sectors);
            Assert.True(none.BudgetReached);
            Assert.Equal(0, none.RadiusLy); // the neighbours touch the focus

            // An unnormalised focus is moved into its sector first.
            ResolveSet moved = ResolveBudget.Select(Gen, new GalaxyPosition(new SectorCoord(419, 0, 0), 96, 32, 32), 400);
            Assert.Equal(HomeSystem.Sector, moved.Sectors[0]);
            Assert.Equal(ResolveBudget.Select(Gen, Home, 400).Sectors, moved.Sectors);

            // The view factor and the clamps.
            Assert.Equal(64, ResolveBudget.Select(Gen, Home, 32, viewFactor: 2).CapLy);
            Assert.Equal(50, ResolveBudget.Select(Gen, Home, 10, minRadiusLy: 50).CapLy);
            Assert.Equal(300, ResolveBudget.Select(Gen, Home, 1000, maxRadiusLy: 300, budgetStars: long.MaxValue).CapLy);
            Assert.False(ResolveBudget.Select(Gen, Home, 1000, maxRadiusLy: 300, budgetStars: long.MaxValue).BudgetReached);

            // Far outside the galaxy nothing is expected, and everything fits.
            ResolveSet empty = ResolveBudget.Select(Gen, new GalaxyPosition(new SectorCoord(5000, 0, 0), 1, 1, 1), 400);
            Assert.Equal(0, empty.ExpectedStars);
            Assert.Equal(256, empty.RadiusLy);

            Assert.Throws<ArgumentNullException>(() => ResolveBudget.Select(null!, Home, 400));
            Assert.Throws<ArgumentOutOfRangeException>(() => ResolveBudget.Select(Gen, Home, 400, budgetStars: -1));
            Assert.Throws<ArgumentOutOfRangeException>(() => ResolveBudget.Select(Gen, Home, 400, minRadiusLy: 100, maxRadiusLy: 50));
            Assert.Throws<ArgumentOutOfRangeException>(() => ResolveBudget.Select(Gen, Home, double.NaN));
        }
    }
}
