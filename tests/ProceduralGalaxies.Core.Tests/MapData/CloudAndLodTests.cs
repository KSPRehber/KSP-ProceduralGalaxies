using System;
using System.Diagnostics;
using System.Linq;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.MapData;
using ProceduralGalaxies.Core.Model;
using Xunit;
using Xunit.Abstractions;

namespace ProceduralGalaxies.Core.Tests.MapData
{
    public class CloudGridTests
    {
        private static readonly CloudGrid Grid = new CloudGrid(GalaxyParameters.Default, 4);

        [Fact]
        public void CellOf_FloorsNegativeSectors()
        {
            Assert.Equal(new CellCoord(0, 0, 0), Grid.CellOf(new SectorCoord(3, 0, 1)));
            Assert.Equal(new CellCoord(-1, -1, 1), Grid.CellOf(new SectorCoord(-1, -4, 4)));
            Assert.Equal(new CellCoord(-2, 0, 0), Grid.CellOf(new SectorCoord(-5, 0, 0)));
        }

        [Fact]
        public void Sectors_AreTheCellsN3Sectors()
        {
            var c = new CellCoord(-3, 2, 0);
            var sectors = Grid.Sectors(c).ToList();
            Assert.Equal(64, sectors.Count);
            Assert.Equal(64, sectors.Distinct().Count());
            Assert.All(sectors, s => Assert.Equal(c, Grid.CellOf(s)));
        }

        [Fact]
        public void Distance_IsZeroInsideAndToNearestFaceOutside()
        {
            var c = new CellCoord(0, 0, 0); // 0..256 ly on each axis
            var p = GalaxyParameters.Default;
            Assert.Equal(0, Grid.DistanceToCellLy(new GalaxyPosition(new SectorCoord(1, 2, 3), 5, 5, 5), c));
            var outside = new GalaxyPosition(new SectorCoord(5, 0, 0), 4, 10, 10); // x = 324 ly
            Assert.Equal(68, Grid.DistanceToCellLy(outside, c), 9);
            var within = Grid.CellsWithin(new GalaxyPosition(new SectorCoord(2, 2, 2), 0, 0, 0), 300);
            Assert.Contains(c, within);
            Assert.All(within, w => Assert.True(Grid.DistanceToCellLy(new GalaxyPosition(new SectorCoord(2, 2, 2), 0, 0, 0), w) <= 300));
            Assert.Equal(p.SectorSizeLy * 4, Grid.CellSizeLy);
            Assert.All(Grid.CellsWithinLayer(outside, 600, 0), w => Assert.Equal(0, w.Z));
        }
    }

    public class CloudAggregatorTests
    {
        private readonly ITestOutputHelper _out;
        private static readonly GalaxyParameters P = GalaxyParameters.Default;
        private static readonly SectorGenerator Gen = new SectorGenerator(0xC0FFEE, P);
        private static readonly RegionMap Regions = new RegionMap(0xC0FFEE, P);

        public CloudAggregatorTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void ExpectedCount_IsTheSumOfSectorExpectations()
        {
            var grid = new CloudGrid(P, 4);
            var agg = new CloudAggregator(Gen, Regions, grid);
            var cell = grid.CellOf(new SectorCoord(132, 0, 0));
            CloudCellInfo info = agg.Get(cell);
            double sum = grid.Sectors(cell).Sum(s => Gen.ExpectedStarCountQ16(s) / 65536.0);
            Assert.Equal(sum, info.ExpectedStarCount, 6);
            Assert.True(info.ExpectedStarCount > 1000);
            Assert.True(info.IntegratedLuminositySolar > info.ExpectedStarCount * 0.01);
            Assert.False(double.IsInfinity(info.AbsoluteMagnitudeV));
            Assert.InRange(info.DominantRegionShare, 0.25, 1.0);
            Assert.NotNull(info.DominantRegion);
            Assert.Same(info, agg.Get(cell));
            _out.WriteLine($"cell {cell}: {info.ExpectedStarCount:0} stars, {info.IntegratedLuminositySolar:0} Lsun, M_V {info.AbsoluteMagnitudeV:0.00}, {info.Color}, {info.DominantRegion.FullName} ({info.DominantRegionShare:P0})");
        }

        [Fact]
        public void PopulationColours_AreWarmWhiteForTheDiscAndRedderForTheHalo()
        {
            SrgbColor disc = PopulationAverage.Disc.Color, halo = PopulationAverage.Halo.Color;
            _out.WriteLine($"disc {disc} mean L {PopulationAverage.Disc.MeanLuminositySolar:0.000}; halo {halo} mean L {PopulationAverage.Halo.MeanLuminositySolar:0.000}");
            Assert.True(disc.MaxChannel > 0.99f && Math.Min(disc.R, Math.Min(disc.G, disc.B)) > 0.5f, "disc light is near white: " + disc);
            Assert.True(halo.B / halo.R < disc.B / disc.R, "old halo population is redder");
            Assert.True(PopulationAverage.Disc.MeanLuminositySolar > 0.05 && PopulationAverage.Disc.MeanLuminositySolar < 100);
        }

        [Fact]
        public void EmptyCell_HasNoLight()
        {
            var grid = new CloudGrid(P, 2);
            var agg = new CloudAggregator(Gen, Regions, grid);
            CloudCellInfo info = agg.Get(new CellCoord(2000, 0, 0)); // far outside the disc
            Assert.True(info.IsEmpty);
            Assert.Equal(0, info.IntegratedLuminositySolar);
            Assert.True(double.IsPositiveInfinity(info.AbsoluteMagnitudeV));
            Assert.NotNull(info.DominantRegion);
        }

        [Fact]
        public void Perf_Cell8()
        {
            var grid = new CloudGrid(P, 8);
            var agg = new CloudAggregator(Gen, Regions, grid);
            agg.Compute(new CellCoord(0, 0, 0));
            var sw = Stopwatch.StartNew();
            int cells = 0;
            for (int x = 10; x < 20; x++) { agg.Compute(new CellCoord(x, 3, 0)); cells++; }
            sw.Stop();
            double per = sw.Elapsed.TotalMilliseconds / cells;
            _out.WriteLine($"8x8x8 cell: {per:0.00} ms each");
            Assert.True(per < 200, per + " ms");
        }
    }

    public class LodSelectorTests
    {
        private static readonly GalaxyParameters P = GalaxyParameters.Default;
        private static readonly CloudGrid Grid = new CloudGrid(P, 1);
        private static readonly LodSettings S = new LodSettings(cloudBeyondLy: 2048, resolveWithinLy: 256, resolveMaxViewWidthLy: 400,
            currentSystemMaxViewWidthLy: 0.05, hysteresis: 0.15);

        [Fact]
        public void Select_Thresholds()
        {
            var lod = new LodSelector(Grid, S);
            Assert.Equal(LodTier.Galaxy, lod.Select(LodTier.Galaxy, 3000, 100, false));
            Assert.Equal(LodTier.Galaxy, lod.Select(LodTier.Galaxy, 10, 3000, false)); // zoomed out: galaxy clouds
            Assert.Equal(LodTier.Cloud, lod.Select(LodTier.Galaxy, 1000, 100, false));
            Assert.Equal(LodTier.Cloud, lod.Select(LodTier.Galaxy, 100, 1000, false)); // too wide a view to resolve
            Assert.Equal(LodTier.Stars, lod.Select(LodTier.Galaxy, 100, 100, false));
            Assert.Equal(LodTier.Stars, lod.Select(LodTier.Galaxy, 100, 100, true));
            Assert.Equal(LodTier.CurrentSystem, lod.Select(LodTier.Stars, 0, 0.001, true));
            Assert.Equal(LodTier.Stars, lod.Select(LodTier.Stars, 0, 0.001, false));
        }

        [Fact]
        public void Hysteresis_HoldsTheTierInsideTheBand()
        {
            var lod = new LodSelector(Grid, S);
            double atEdge = 256 * 1.05; // inside the ±15 % band
            Assert.Equal(LodTier.Stars, lod.Select(LodTier.Stars, atEdge, 100, false));
            Assert.Equal(LodTier.Cloud, lod.Select(LodTier.Cloud, atEdge, 100, false));
            Assert.Equal(LodTier.Cloud, lod.Select(LodTier.Stars, 256 * 1.2, 100, false));
            Assert.Equal(LodTier.Stars, lod.Select(LodTier.Cloud, 256 * 0.8, 100, false));

            // A camera jittering ±10 % around the threshold never flips the tier once settled.
            LodTier t = lod.Select(LodTier.Galaxy, 200, 100, false);
            int flips = 0;
            for (int i = 0; i < 100; i++)
            {
                double d = 256 * (1 + 0.1 * Math.Sin(i * 0.7));
                LodTier n = lod.Select(t, d, 100, false);
                if (n != t) flips++;
                t = n;
            }
            Assert.Equal(0, flips);
        }

        [Fact]
        public void Update_ResolvesNearSectorsAndReportsChanges()
        {
            var lod = new LodSelector(Grid, S);
            var focus = new GalaxyPosition(new SectorCoord(132, 0, 0), 32, 32, 32);
            var candidates = lod.CandidateCells(focus).Where(c => c.Z == 0).ToList(); // one layer keeps the test fast
            LodFrame f1 = lod.Update(focus, 150, candidates, focus);
            Assert.True(f1.Changed);
            Assert.Contains(f1.Cells, c => c.Tier == LodTier.Cloud);
            Assert.Contains(f1.Cells, c => c.Tier == LodTier.Stars);
            Assert.DoesNotContain(f1.Cells, c => c.Tier == LodTier.CurrentSystem); // view too wide
            Assert.All(f1.Cells.Where(c => c.Tier == LodTier.Stars), c => Assert.True(Grid.DistanceToCellLy(focus, c.Cell) <= 256 * 0.85));
            Assert.Equal(f1.Cells.Count(c => c.Tier >= LodTier.Stars), f1.ResolvedSectors.Count);
            Assert.Contains(new SectorCoord(132, 0, 0), f1.ResolvedSectors);

            LodFrame f2 = lod.Update(focus, 150, candidates, focus);
            Assert.False(f2.Changed);

            LodFrame f3 = lod.Update(focus, 0.01, candidates, focus);
            Assert.True(f3.Changed);
            Assert.Single(f3.Cells, c => c.Tier == LodTier.CurrentSystem);
        }
    }
}
