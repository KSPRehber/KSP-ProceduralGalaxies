using System;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.MapData;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Orbits;
using ProceduralGalaxies.Core.Sky;
using ProceduralGalaxies.Core.Tests.Orbits;
using ProceduralGalaxies.Core.Travel;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Sky
{
    public class SkyFrameTests
    {
        private const ulong Seed = 0x92678FBC1719A9CBUL;

        private static Vbid Star(int i) => new Vbid(Seed, new SectorCoord(420 + i % 7, i % 3, i % 5), i);

        [Fact]
        public void ForSystem_IsDeterministicProperAndSharedWithinASystem()
        {
            for (int i = 0; i < 200; i++)
            {
                Vbid star = Star(i);
                SkyRotation r = SkyFrame.ForSystem(star);
                Assert.Equal(r, SkyFrame.ForSystem(new Vbid(Seed, star.Sector, star.StarIndex)));
                Assert.Equal(r, SkyFrame.ForSystem(star.Child(3).Child(1))); // a moon shares its star's frame
                Double3 x = r.Apply(Double3.UnitX), y = r.Apply(Double3.UnitY), z = r.Apply(Double3.UnitZ);
                Assert.Equal(1, x.Length, 12);
                Assert.Equal(0, Double3.Dot(x, y), 12);
                // Right-handed: a proper rotation, so the sky is never mirrored against the map.
                Assert.True(Double3.Distance(Double3.Cross(x, y), z) < 1e-12);
            }
        }

        [Fact]
        public void ForSystem_IsUniformOverOrientations()
        {
            const int n = 4000;
            double sx = 0, sy = 0, sz = 0, zz = 0;
            for (int i = 0; i < n; i++)
            {
                Double3 pole = SkyFrame.ForSystem(Star(i)).Apply(Double3.UnitZ);
                sx += pole.X; sy += pole.Y; sz += pole.Z; zz += pole.Z * pole.Z;
            }
            Assert.True(Math.Abs(sx / n) < 0.05 && Math.Abs(sy / n) < 0.05 && Math.Abs(sz / n) < 0.05, $"mean pole {sx / n:F3},{sy / n:F3},{sz / n:F3}");
            Assert.Equal(1.0 / 3, zz / n, 1); // isotropic: <z²> = 1/3
            Assert.NotEqual(SkyFrame.ForSystem(Star(1)), SkyFrame.ForSystem(Star(2)));
        }

        [Fact]
        public void Home_IsAFixedSixtyDegreeTilt()
        {
            Vbid home = HomeSystem.Id(Seed);
            Assert.True(HomeSystem.IsHome(home));
            Assert.False(HomeSystem.IsHome(Star(5)));
            Assert.Equal(SkyFrame.Home, SkyFrame.ForSystem(home));
            double tilt = Math.Acos(Double3.Dot(SkyFrame.Home.Apply(Double3.UnitZ), Double3.UnitZ)) * 180 / Math.PI;
            Assert.Equal(SkyFrame.HomeTiltDegrees, tilt, 9);
            Assert.Equal(new SectorCoord(420, 0, 0), HomeSystem.Position(GalaxyParameters.Default).Sector);
        }

        [Fact]
        public void GalacticAndSystemDirectionsRoundTrip_AndTheCubeSwapsYAndZ()
        {
            SkyRotation r = SkyFrame.ForSystem(Star(9));
            var g = new Double3(0.3, -0.5, 0.81).Normalized();
            Assert.True(Double3.Distance(SkyFrame.SystemToGalactic(SkyFrame.GalacticToSystem(g, r), r), g) < 1e-14);
            Assert.Equal(new Double3(1, 3, 2), SkyFrame.ToCube(new Double3(1, 2, 3)));
            SkyRotation q = SkyRotation.AboutAxis(Double3.UnitZ, Math.PI / 2);
            Assert.True(Double3.Distance(q.Apply(Double3.UnitX), Double3.UnitY) < 1e-15);
            Assert.True(Double3.Distance(q.Then(q).Apply(Double3.UnitX), -Double3.UnitX) < 1e-15);
        }

        [Fact]
        public void ATravellerArrivesFromWhereItsOriginStarAppearsInTheDestinationSky()
        {
            var gp = GalaxyParameters.Default;
            var origin = new GalaxyPosition(new SectorCoord(420, 0, 0), 10, 20, 30);
            Vbid destId = Star(42);
            var dest = new TripStar(destId, origin.Offset(14, -6, 3, gp), OrbitTestUtil.KerbolMu, 2.6e8, 4e12);
            TripPlan plan = new TripPlanner(TravelSettings.Default, gp).Plan(TravelMode.Jump, Star(41), origin, dest, 0);
            Assert.True(plan.IsValid, string.Join("; ", plan.Issues));
            // Where the origin star shows in the destination's sky, in the destination's system frame.
            var (dx, dy, dz) = dest.Position.DeltaTo(origin, gp);
            Double3 originInSky = SkyFrame.GalacticToSystem(new Double3(dx, dy, dz).Normalized(), SkyFrame.ForSystem(destId));
            Double3 entry = plan.Arrival!.Entry.Position.Normalized();
            double angle = Math.Acos(Math.Min(1, Double3.Dot(entry, originInSky))) * 180 / Math.PI;
            Assert.True(angle < 10, $"entry is {angle:F2}° from the origin star's direction");
        }

        [Fact]
        public void Exposure_CountsFullWhitePixelsLinearly()
        {
            SpriteMapping s = SpriteMapping.Default;
            Assert.Equal(5.0, SkyExposure.UnitMagnitude(s), 12);
            Assert.Equal(1, SkyExposure.PointEnergy(5.0, s), 12);
            Assert.Equal(0.01, SkyExposure.PointEnergy(10.0, s), 12);
            Assert.Equal(7.3, SkyExposure.MagnitudeOfEnergy(SkyExposure.PointEnergy(7.3, s), s), 9);
            Assert.Equal(1, SkyExposure.SpriteEnergy(5.0, s), 6);
            Assert.Equal(0, SkyExposure.SpriteEnergy(6.6, s));
            // A texel spreads a source's energy over its footprint: summed over that footprint it gives the energy back.
            double texel = 4 * SkyExposure.ReferencePixelSolidAngle;
            Assert.Equal(2.5, SkyExposure.TexelValue(2.5, texel) * texel / SkyExposure.ReferencePixelSolidAngle, 12);
            Assert.Equal(3.0, SkyExposure.RadianceToPixel(3.0 / SkyExposure.ReferencePixelSolidAngle), 12);
        }
    }
}
