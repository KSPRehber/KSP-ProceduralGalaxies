using System;
using System.Collections.Generic;
using System.Linq;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Map;
using ProceduralGalaxies.Core.MapData;
using ProceduralGalaxies.Core.Model;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Map
{
    public class MapCloudPointsTests
    {
        private static (List<CloudCellInfo> cells, CloudGrid grid) HomeCells(int sectorsPerCell)
        {
            var p = GalaxyParameters.Default;
            var gen = new SectorGenerator(42, p);
            var grid = new CloudGrid(p, sectorsPerCell);
            var agg = new CloudAggregator(gen, new RegionMap(42, p), grid);
            var focus = GalaxyPosition.CentreOf(new SectorCoord(420, 0, 0), p);
            var cells = grid.CellsWithin(focus, 3 * grid.CellSizeLy).Select(agg.Get).ToList();
            return (cells, grid);
        }

        [Fact]
        public void PointsLieInsideTheirCellAndAreDeterministic()
        {
            var (cells, grid) = HomeCells(8);
            var origin = new SectorCoord(416, -4, -4);
            MapCloudPoints a = MapCloudPoints.Build(cells, grid, origin, 7);
            MapCloudPoints b = MapCloudPoints.Build(cells, grid, origin, 7);
            Assert.Equal(a.Positions, b.Positions);
            Assert.Equal(a.Colors, b.Colors);
            Assert.NotEqual(a.Positions, MapCloudPoints.Build(cells, grid, origin, 8).Positions);

            int k = 0;
            double size = grid.Galaxy.SectorSizeLy;
            foreach (CloudCellInfo c in cells)
            {
                int n = c.IsEmpty ? 0 : MapCloudPoints.PointsFor(c.ExpectedStarCount);
                SectorCoord first = grid.FirstSector(c.Cell);
                double x0 = (first.X - origin.X) * size, y0 = (first.Y - origin.Y) * size, z0 = (first.Z - origin.Z) * size;
                for (int p = 0; p < n; p++, k++)
                {
                    int vi = k * 4;
                    Assert.InRange(a.Positions[3 * vi], x0 - 1e-3, x0 + grid.CellSizeLy + 1e-3);
                    Assert.InRange(a.Positions[3 * vi + 1], y0 - 1e-3, y0 + grid.CellSizeLy + 1e-3);
                    Assert.InRange(a.Positions[3 * vi + 2], z0 - 1e-3, z0 + grid.CellSizeLy + 1e-3);
                    // Each point carries its share of the cell's light.
                    Assert.Equal(c.AbsoluteMagnitudeV + 2.5 * Math.Log10(n), a.Uv0[4 * vi + 2], 3);
                    Assert.Equal(MapSprites.FromCloud(c, grid).Intensity, a.Uv0[4 * vi + 3], 4);
                }
            }
            Assert.Equal(k, a.PointCount);
            Assert.True(a.PointCount > 0);
            Assert.All(a.Indices, i => Assert.InRange(i, 0, a.PointCount * 4 - 1));
        }

        [Fact]
        public void PointCountGrowsWithStarsAndIsCapped()
        {
            Assert.Equal(0, MapCloudPoints.PointsFor(0));
            Assert.Equal(1, MapCloudPoints.PointsFor(3));
            Assert.True(MapCloudPoints.PointsFor(10_000) > MapCloudPoints.PointsFor(100));
            Assert.Equal(MapCloudPoints.DefaultMaxPointsPerCell, MapCloudPoints.PointsFor(1e9));
        }
    }
}
