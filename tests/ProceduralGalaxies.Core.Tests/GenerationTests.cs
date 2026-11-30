using System.Linq;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Model;
using Xunit;

namespace ProceduralGalaxies.Core.Tests
{
    public class GenerationTests
    {
        private static readonly SectorGenerator Gen = new SectorGenerator(0xC0FFEE, GalaxyParameters.Default);

        [Fact]
        public void SameInputs_SameStars()
        {
            var a = Gen.Generate(new SectorCoord(420, 1, 0));
            var b = new SectorGenerator(0xC0FFEE, GalaxyParameters.Default).Generate(new SectorCoord(420, 1, 0));
            Assert.Equal(a.Count, b.Count);
            for (int i = 0; i < a.Count; i++)
            {
                Assert.Equal(a[i].Id, b[i].Id);
                Assert.Equal(a[i].MassMicroSolar, b[i].MassMicroSolar);
                Assert.Equal(a[i].LocalMilliLyX, b[i].LocalMilliLyX);
            }
        }

        [Fact]
        public void SingleStar_MatchesFullSector()
        {
            var sector = new SectorCoord(300, -20, 1);
            var all = Gen.Generate(sector);
            Assert.NotEmpty(all);
            var one = Gen.GenerateStar(sector, all.Count / 2);
            Assert.Equal(all[all.Count / 2].SystemSeed, one.SystemSeed);
        }

        [Fact]
        public void LowerDensity_KeepsExistingStars()
        {
            // Changing star counts must not reshuffle the stars that remain.
            var sparse = new SectorGenerator(0xC0FFEE, new GalaxyParameters(densityPerMille: 100));
            var sector = new SectorCoord(420, 0, 0);
            var dense = Gen.Generate(sector);
            var few = sparse.Generate(sector);
            Assert.True(few.Count < dense.Count);
            for (int i = 0; i < few.Count; i++) Assert.Equal(dense[i].SystemSeed, few[i].SystemSeed);
        }

        [Fact]
        public void DifferentSeeds_DifferentGalaxies()
        {
            var other = new SectorGenerator(0xC0FFEF, GalaxyParameters.Default);
            var s = new SectorCoord(420, 0, 0);
            Assert.NotEqual(Gen.GenerateStar(s, 0).SystemSeed, other.GenerateStar(s, 0).SystemSeed);
        }

        [Fact]
        public void Density_FallsWithRadiusAndHeight()
        {
            long centre = Gen.ExpectedStarCountQ16(new SectorCoord(0, 0, 0));
            long solar = Gen.ExpectedStarCountQ16(new SectorCoord(420, 0, 0));
            long high = Gen.ExpectedStarCountQ16(new SectorCoord(420, 0, 30));
            Assert.True(centre > solar && solar > high && high > 0);
            Assert.Equal(0, Gen.ExpectedStarCountQ16(new SectorCoord(2000, 0, 0)));
            Assert.Equal(0, Gen.ExpectedStarCountQ16(new SectorCoord(long.MinValue, long.MaxValue, 0)));
        }

        [Fact]
        public void SolarNeighbourhood_HasRealisticDensity()
        {
            // ~0.004 stars per cubic light-year near the Sun -> ~1000 per 64^3 ly sector (factor-2 tolerance).
            double expected = Gen.ExpectedStarCountQ16(new SectorCoord(420, 0, 0)) / 65536.0;
            Assert.InRange(expected, 500, 2000);
        }

        [Fact]
        public void Stars_LieInsideTheirSector()
        {
            int extent = GalaxyParameters.Default.SectorSizeLy * 1000;
            foreach (var s in Gen.Generate(new SectorCoord(-5, 7, 0)))
            {
                Assert.InRange(s.LocalMilliLyX, 0, extent - 1);
                Assert.InRange(s.LocalMilliLyY, 0, extent - 1);
                Assert.InRange(s.LocalMilliLyZ, 0, extent - 1);
            }
        }

        [Fact]
        public void Imf_IsDominatedByRedDwarfs()
        {
            var stars = Gen.Generate(new SectorCoord(0, 0, 0));
            Assert.True(stars.Count > 10_000);
            double mFraction = stars.Count(s => s.SpectralClass == SpectralClass.M) / (double)stars.Count;
            double massive = stars.Count(s => s.SpectralClass >= SpectralClass.B) / (double)stars.Count;
            Assert.InRange(mFraction, 0.35, 0.8);
            // Initial mass function: ~2 % of stars start above 2.1 solar masses. The present-day share is
            // far lower because massive stars die young; stellar ages arrive with the P3 generator.
            Assert.InRange(massive, 0.005, 0.05);
            Assert.All(stars, s => Assert.InRange(s.MassMicroSolar, 10_000, 120_000_000));
        }
    }
}
