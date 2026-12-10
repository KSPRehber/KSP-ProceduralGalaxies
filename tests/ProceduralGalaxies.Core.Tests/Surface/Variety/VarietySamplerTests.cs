using System.Collections.Generic;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Surface.Variety;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Surface.Variety
{
    /// <summary>The audit's sampler: its column table is exactly the sector walk, and its draws are fixed.</summary>
    public class VarietySamplerTests
    {
        /// <summary>The column sum by <see cref="SectorGenerator.ExpectedStarCountQ16"/>, walked as GoldenCheck --census walks it.</summary>
        private static long Walk(SectorGenerator gen, long x, long y)
        {
            long sum = 0;
            for (int side = 0; side < 2; side++)
                for (long z = side == 0 ? 0 : -1; ; z += side == 0 ? 1 : -1)
                {
                    long e = gen.ExpectedStarCountQ16(new SectorCoord(x, y, z));
                    if (e == 0) break;
                    sum += e;
                }
            return sum;
        }

        private static IEnumerable<(long X, long Y)> Columns(GalaxyParameters p)
        {
            long limit = p.MaxRadiusLy / p.SectorSizeLy + 2;
            yield return (0, 0);
            yield return (-1, -1);
            yield return (0, -1);
            yield return (limit, 0);
            yield return (limit + 1, 3);
            yield return (-limit, -limit);
            yield return (limit / 2, -limit / 3);
            ulong s = 99;
            for (int i = 0; i < 60; i++)
            {
                s = s * 6364136223846793005UL + 1442695040888963407UL;
                long x = (long)(s >> 40) % (2 * limit + 1) - limit;
                s = s * 6364136223846793005UL + 1442695040888963407UL;
                long y = (long)(s >> 40) % (2 * limit + 1) - limit;
                yield return (x / (1 + i % 4), y / (1 + i % 3)); // more columns near the centre, where most stars are
            }
        }

        [Theory]
        [InlineData(64, 60_000)]  // the default galaxy: the walk is symmetric in z
        [InlineData(63, 60_000)]  // odd sector size: the two halves differ
        [InlineData(64, 5_000)]   // the z limit comes before the height cut-off
        public void ColumnSumIsTheSectorWalk(int sectorSizeLy, int maxRadiusLy)
        {
            var p = new GalaxyParameters(sectorSizeLy: sectorSizeLy, maxRadiusLy: maxRadiusLy);
            var gen = new SectorGenerator(0x1234UL, p);
            var arms = new SpiralArms(p);
            foreach (var (x, y) in Columns(p))
                Assert.Equal(Walk(gen, x, y), VarietySampler.ColumnExpectedStarsQ16(p, arms, x, y));
        }

        [Fact]
        public void TableAndDrawsArePinned()
        {
            VarietySampler s = VarietyRegressionTests.Sampler;
            // The table the 2026-12-09 audit drew from (85,772,144,629 expected stars).
            Assert.Equal(5_621_163_270_417_360L, s.TotalQ16);
            SampledStar a = s.DrawStar(0, 0);
            Assert.Equal(a.Sector, s.DrawStar(0, 0).Sector);
            Assert.Equal(a.Index, s.DrawStar(0, 0).Index);
            Assert.Equal(0x92678FBC1719A9CBUL, a.Seed);
            Assert.True(a.Index < s.Sectors(0).StarCount(a.Sector));
            // Different samples and seeds draw different stars.
            Assert.NotEqual(a.Sector, s.DrawStar(0, 1).Sector);
            Assert.NotEqual(a.Sector, s.DrawStar(1, 0).Sector);
        }

        [Fact]
        public void SequentialAndParallelTablesAgree()
        {
            var p = new GalaxyParameters(maxRadiusLy: 8_000);
            Assert.Equal(new VarietySampler(p, parallel: false).TotalQ16, new VarietySampler(p, parallel: true).TotalQ16);
        }
    }
}
