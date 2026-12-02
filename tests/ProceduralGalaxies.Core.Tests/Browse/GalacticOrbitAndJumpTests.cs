using System;
using ProceduralGalaxies.Core.Browse;
using ProceduralGalaxies.Core.Model;
using Xunit;
using static ProceduralGalaxies.Core.Tests.Browse.BrowseFixture;

namespace ProceduralGalaxies.Core.Tests.Browse
{
    public class GalacticOrbitAndJumpTests
    {
        private static readonly GalacticOrbitModel M = GalacticOrbitModel.Default;

        [Fact]
        public void RotationCurve_IsFlatAt220BeyondTheCore()
        {
            Assert.Equal(220, M.CircularSpeedKms(26_000), 3);
            Assert.InRange(M.CircularSpeedKms(100), 13, 15);
            Assert.True(M.AngularRate(0) > 0 && !double.IsInfinity(M.AngularRate(0)));
            // Sun-like orbit: ~26 000 ly at 220 km/s is a galactic year of roughly 220 Myr.
            Assert.InRange(M.GalacticYearMyr(26_000), 200, 240);
            Assert.Equal(220, new GalacticOrbitModel(220, 0).CircularSpeedKms(10), 9);
        }

        [Fact]
        public void StarAngle_AdvancesWithUt_RadiusAndHeightStay()
        {
            double r = 26_000;
            double quarter = M.GalacticYearMyr(r) * 1e6 * Astro.Units.Year / 4;
            GalacticState s0 = M.StateAt(r, 0, 12, 0);
            GalacticState s1 = M.StateAt(r, 0, 12, quarter);
            Assert.Equal(0, s0.LongitudeDeg, 9);
            Assert.Equal(270, s1.LongitudeDeg, 6); // clockwise from +Z: (r, 0) goes to (0, −r)
            Assert.Equal(r, Math.Sqrt(s1.X * s1.X + s1.Y * s1.Y), 6);
            Assert.Equal(12, s1.Z);
            Assert.Equal(220, s1.SpeedKms, 4);
            Assert.True(s1.Vx < 0 && Math.Abs(s1.Vy) < 1e-6); // moving toward −X at (0, −r)
        }

        [Fact]
        public void Motion_AtStarOrigin_IsZeroForItself_AndSmallForNeighbours()
        {
            var s = Sector(Outer);
            var origin = BrowseOrigin.AtStar(s[0], P);
            Assert.Equal(s[0].Id, origin.StarId);
            double ut = 3e9;
            GalacticState o = origin.StateAt(M, ut);
            var (x, y, z) = GalaxyPosition.Of(s[0]).Galactocentric(P);
            StarMotion self = StarMotion.Compute(M, o, x, y, z, ut);
            Assert.Equal(0, self.DistanceLy, 12);
            Assert.Equal(0, self.RelativeSpeedKms, 9);

            var (x1, y1, z1) = GalaxyPosition.Of(s[1]).Galactocentric(P);
            StarMotion n = StarMotion.Compute(M, o, x1, y1, z1, ut);
            Assert.InRange(n.RelativeSpeedKms, 0, 5);                 // differential rotation across one sector is slow
            Assert.InRange(Math.Abs(n.RangeRateKms), 0, n.RelativeSpeedKms + 1e-12);
            Assert.Equal(GalaxyPosition.Of(s[0]).DistanceLy(GalaxyPosition.Of(s[1]), P), StarMotion.Compute(M, origin.StateAt(M, 0), x1, y1, z1, 0).DistanceLy, 9);
        }

        [Fact]
        public void LinearOrigin_MovesAndGivesRangeRate()
        {
            var start = new GalaxyPosition(new SectorCoord(100, 0, 0), 0, 0, 0);
            var target = new GalaxyPosition(new SectorCoord(101, 0, 0), 0, 0, 0); // 64 ly along +X
            double c = 299_792.458;
            var vessel = BrowseOrigin.Linear(start, 1000, 0.15 * c, 0, 0, P);
            var fixedModel = new GalacticOrbitModel(0, 0); // no rotation, isolate the vessel's motion
            var (tx, ty, tz) = target.Galactocentric(P);
            StarMotion m0 = StarMotion.Compute(fixedModel, vessel.StateAt(fixedModel, 1000), tx, ty, tz, 1000);
            Assert.Equal(64, m0.DistanceLy, 9);
            Assert.Equal(-0.15 * c, m0.RangeRateKms, 6);             // closing
            double oneYear = Astro.Units.Year;
            StarMotion m1 = StarMotion.Compute(fixedModel, vessel.StateAt(fixedModel, 1000 + oneYear), tx, ty, tz, 1000 + oneYear);
            Assert.InRange(m1.DistanceLy, 63.84, 63.86);
            var still = BrowseOrigin.Fixed(start, P);
            Assert.Equal(0, still.StateAt(M, 1e12).SpeedKms);
        }

        [Fact]
        public void Jump_RecognisesVbidsSectorsAndCatalogueNames()
        {
            var star = new Vbid(Seed, new SectorCoord(12, -3, 0), 17);
            Assert.True(JumpTarget.TryParse("  " + star + " ", Seed, out var t));
            Assert.Equal(JumpKind.Star, t!.Kind);
            Assert.Equal(star, t.Id);

            var moon = star.Child(2).Child(1);
            Assert.True(JumpTarget.TryParse(moon.ToString(), Seed, out t));
            Assert.Equal(JumpKind.Body, t!.Kind);
            Assert.Equal(star, t.StarId);

            Assert.True(JumpTarget.TryParse(new Vbid(Seed + 1, new SectorCoord(1, 2, 3), 4).ToString(), Seed, out t));
            Assert.Equal(JumpKind.OtherGalaxy, t!.Kind);

            foreach (string text in new[] { "12.-3.0", "S12.-3.0", "Sector 12.-3.0", "sector 12.-3.0" })
            {
                Assert.True(JumpTarget.TryParse(text, Seed, out t), text);
                Assert.Equal(JumpKind.Sector, t!.Kind);
                Assert.Equal(new SectorCoord(12, -3, 0), t.Sector);
                Assert.Null(t.Id);
            }

            foreach (string text in new[] { "PG 12.-3.0-17", "pg 12.-3.0-17", "12.-3.0-17" })
            {
                Assert.True(JumpTarget.TryParse(text, Seed, out t), text);
                Assert.Equal(JumpKind.Star, t!.Kind);
                Assert.Equal(star, t.Id);
            }
            Assert.True(JumpTarget.TryParse("PG 1.2.-3-4", Seed, out t));
            Assert.Equal(new Vbid(Seed, new SectorCoord(1, 2, -3), 4), t!.Id);

            foreach (string text in new[] { "", "  ", "Lantern", "17", "12.-3", "12.-3.0.1", "PG 12.-3.0-", "12.-3.0-01", "Sirius" })
                Assert.False(JumpTarget.TryParse(text, Seed, out _), text);
        }
    }
}
