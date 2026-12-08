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
        public void ForSystem_IsHomesFrameForEverySystem()
        {
            // FD10 (docs/flying-plan.md, owner answer F3): one sky frame for every system.
            for (int i = 0; i < 200; i++)
            {
                Vbid star = Star(i);
                Assert.Equal(SkyFrame.Home, SkyFrame.ForSystem(star));
                Assert.Equal(SkyFrame.Home, SkyFrame.ForSystem(star.Child(3).Child(1))); // a moon shares its star's frame
            }
            SkyRotation r = SkyFrame.Home;
            Double3 x = r.Apply(Double3.UnitX), y = r.Apply(Double3.UnitY), z = r.Apply(Double3.UnitZ);
            Assert.Equal(1, x.Length, 12);
            Assert.Equal(0, Double3.Dot(x, y), 12);
            // Right-handed: a proper rotation, so the sky is never mirrored against the map.
            Assert.True(Double3.Distance(Double3.Cross(x, y), z) < 1e-12);
        }

        [Fact]
        public void EverySkyDrawsAShownStarWhereTheLayoutPutsItsBody()
        {
            // FD11: from home, L and G, whichever of them the root is anchored on, the direction a viewer's sky draws another
            // star in equals the direction from the viewer's star body to that star's body in KSP's frame.
            var gp = GalaxyParameters.Default;
            GalaxyPosition home = HomeSystem.Position(gp);
            var systems = new[]
            {
                (Id: HomeSystem.Id(Seed), Pos: home),
                (Id: Star(101), Pos: home.Offset(120.3, -55.1, 40.7, gp)),
                (Id: Star(102), Pos: home.Offset(-31.6, 24.2, -9.8, gp)),
                (Id: Star(103), Pos: home.Offset(26_000, 3_500, -120, gp)), // as far as the galactic centre
            };
            foreach (var anchor in systems)
            {
                var layout = new Core.Flight.GalaxyLayout(gp, Core.Flight.LayoutAnchor.OnStar(anchor.Id, anchor.Pos));
                foreach (var viewer in systems)
                    foreach (var target in systems)
                    {
                        if (viewer.Id.Equals(target.Id)) continue;
                        Double3 body = (layout.PositionM(target.Pos) - layout.PositionM(viewer.Pos)).Normalized();
                        var (dx, dy, dz) = viewer.Pos.DeltaTo(target.Pos, gp);
                        Double3 sky = SkyFrame.GalacticToSystem(new Double3(dx, dy, dz).Normalized(), SkyFrame.ForSystem(viewer.Id));
                        double deg = Math.Acos(Math.Min(1, Double3.Dot(body, sky))) * 180 / Math.PI;
                        Assert.True(deg < 1e-6, $"anchor {anchor.Id}, viewer {viewer.Id}, target {target.Id}: {deg:G3} deg");
                    }
            }
        }

        [Fact]
        public void Kerbol_IsAStarInOtherSystemsSkies()
        {
            var gp = GalaxyParameters.Default;
            GalaxyPosition home = HomeSystem.Position(gp);
            GalaxyPosition near = home.Offset(30, 0, 0, gp);
            VisibleStar? seen = HomeSystem.SeenFrom(near, Seed, gp, 6.5);
            Assert.True(seen.HasValue);
            VisibleStar k = seen!.Value;
            Assert.True(Double3.Distance(k.Direction, -Double3.UnitX) < 1e-12);
            Assert.Equal(30, k.DistanceLy, 9);
            Assert.Equal(4.83 + 5 * Math.Log10(30 / (10 * Photometry.LyPerParsec)), k.ApparentMagnitude, 4);
            Assert.True(HomeSystem.IsHome(k.Id));
            Assert.Null(HomeSystem.SeenFrom(home, Seed, gp, 6.5)); // home's own sky: Kerbol is the real body
            Assert.Null(HomeSystem.SeenFrom(home.Offset(500, 0, 0, gp), Seed, gp, 6.5)); // too faint (about magnitude 10.8)
        }

        [Fact]
        public void VisibleStarList_With_AddsOnceInBrightnessOrder()
        {
            var gp = GalaxyParameters.Default;
            GalaxyPosition origin = HomeSystem.Position(gp).Offset(20, 5, -3, gp);
            var q = new VisibleStarQuery(new SectorGenerator(Seed, gp));
            var sectors = new System.Collections.Generic.List<SectorCoord>();
            for (long x = -1; x <= 1; x++)
                for (long y = -1; y <= 1; y++)
                    for (long z = -1; z <= 1; z++)
                        sectors.Add(new SectorCoord(origin.Sector.X + x, origin.Sector.Y + y, origin.Sector.Z + z));
            VisibleStarList list = q.Run(new VisibleStarRequest(origin, sectors, 6.5, 2000));
            VisibleStar kerbol = HomeSystem.SeenFrom(origin, Seed, gp, 6.5)!.Value;
            VisibleStarList with = list.With(kerbol);
            Assert.Equal(list.Stars.Count + 1, with.Stars.Count);
            for (int i = 1; i < with.Stars.Count; i++)
                Assert.True(with.Stars[i - 1].ApparentMagnitude <= with.Stars[i].ApparentMagnitude);
            Assert.Single(with.Stars, s => HomeSystem.IsHome(s.Id));
            Assert.Same(with, with.With(kerbol)); // never twice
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
