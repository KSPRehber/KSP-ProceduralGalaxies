using System;
using System.Collections.Generic;
using System.Globalization;
using ProceduralGalaxies.Core.Flight;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Orbits;
using ProceduralGalaxies.Core.Sky;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Flight
{
    public class GalaxyLayoutTests
    {
        private const ulong Seed = 0x92678FBC1719A9CBUL;
        private static readonly GalaxyParameters P = new GalaxyParameters();
        private static readonly GalaxyPosition HomePos = HomeSystem.Position(P);
        private static readonly Vbid HomeId = HomeSystem.Id(Seed);

        /// <summary>A position about 8e20 m from home: the galaxy's far rim, opposite home.</summary>
        private static readonly GalaxyPosition FarRim = new GalaxyPosition(new SectorCoord(-936, 7, 3), 12.25, 40.5, 3.125);

        private static readonly GalaxyPosition LPos = new GalaxyPosition(new SectorCoord(420, 0, -2), 17.123, 51.877, 9.031);

        private static double Ulp(double x)
        {
            double a = Math.Abs(x);
            long bits = BitConverter.DoubleToInt64Bits(a);
            return BitConverter.Int64BitsToDouble(bits + 1) - a;
        }

        private static decimal Dec(double v) => decimal.Parse(v.ToString("G17", CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture);

        /// <summary>The same position computed in decimal (28 digits) from the same inputs: the reference for the double path.</summary>
        private static (decimal x, decimal y, decimal z) DecimalPosition(GalaxyLayout layout, GalaxyPosition g)
        {
            decimal s = P.SectorSizeLy;
            GalaxyPosition a = layout.Anchor.Position;
            decimal dx = (g.Sector.X - a.Sector.X) * s + (Dec(g.LocalXLy) - Dec(a.LocalXLy));
            decimal dy = (g.Sector.Y - a.Sector.Y) * s + (Dec(g.LocalYLy) - Dec(a.LocalYLy));
            decimal dz = (g.Sector.Z - a.Sector.Z) * s + (Dec(g.LocalZLy) - Dec(a.LocalZLy));
            SkyRotation r = layout.Frame;
            decimal qx = Dec(r.X), qy = Dec(r.Y), qz = Dec(r.Z), qw = Dec(r.W);
            // v' = v + 2w(q × v) + 2 q × (q × v), as SkyRotation.Apply
            decimal tx = 2 * (qy * dz - qz * dy), ty = 2 * (qz * dx - qx * dz), tz = 2 * (qx * dy - qy * dx);
            decimal rx = dx + qw * tx + (qy * tz - qz * ty);
            decimal ry = dy + qw * ty + (qz * tx - qx * tz);
            decimal rz = dz + qw * tz + (qx * ty - qy * tx);
            decimal m = Dec(FlightConstants.MetresPerLy);
            return (rx * m, ry * m + Dec(FlightConstants.RingRadiusM), rz * m);
        }

        [Fact]
        public void Positions_MatchGalacticPositions_ToTheDoubleStep_At8e20m()
        {
            var layout = new GalaxyLayout(P, LayoutAnchor.OnStar(HomeId, HomePos));
            Double3 got = layout.PositionM(FarRim);
            Assert.InRange(got.Length, 7.5e20, 8.5e20);
            var (x, y, z) = DecimalPosition(layout, FarRim);
            double ulp = Ulp(got.Length);
            // The double path rounds a few times (the sector-first delta, the rotation, the scale); each axis stays within a
            // few double steps of the 28-digit reference at the magnitude of the whole position.
            Assert.True(Math.Abs((double)(Dec(got.X) - x)) <= 4 * ulp, "x off by " + (double)(Dec(got.X) - x));
            Assert.True(Math.Abs((double)(Dec(got.Y) - y)) <= 4 * ulp, "y off by " + (double)(Dec(got.Y) - y));
            Assert.True(Math.Abs((double)(Dec(got.Z) - z)) <= 4 * ulp, "z off by " + (double)(Dec(got.Z) - z));
        }

        [Fact]
        public void NearStars_StayExact_WhenTheAnchorIsFarFromTheGalacticCentre()
        {
            // Anchored on the far rim, a star 3 ly away is placed to its own double step, not the rim's.
            var layout = new GalaxyLayout(P, LayoutAnchor.AtPoint(FarRim));
            GalaxyPosition near = FarRim.Offset(1.5, -2.25, 0.75, P);
            Double3 got = layout.PositionM(near);
            var (x, y, z) = DecimalPosition(layout, near);
            double ulp = Ulp(got.Length);
            Assert.True(Math.Abs((double)(Dec(got.X) - x)) <= 4 * ulp);
            Assert.True(Math.Abs((double)(Dec(got.Y) - y)) <= 4 * ulp);
            Assert.True(Math.Abs((double)(Dec(got.Z) - z)) <= 4 * ulp);
            // Set by its own distance from the root (about 2.8e16 m: 4 m), not by the rim's 8e20 m (131 km).
            Assert.True(ulp <= 8, "a star 3 ly from the anchor is exact to " + ulp + " m");
        }

        [Fact]
        public void Anchor_SitsAtTheRingRadius()
        {
            var layout = new GalaxyLayout(P, LayoutAnchor.OnStar(HomeId, HomePos));
            Assert.Equal(new Double3(0, FlightConstants.RingRadiusM, 0), layout.PositionM(HomePos));
            Assert.Equal(FlightConstants.RingRadiusM, layout.PositionM(HomePos).Length);
            var point = new GalaxyLayout(P, LayoutAnchor.AtPoint(FarRim));
            Assert.Equal(GalaxyLayout.AnchorPositionM, point.PositionM(FarRim));
        }

        [Fact]
        public void Kerbol_SitsAtHomesGalacticOffset_FromTheAnchor()
        {
            var layout = new GalaxyLayout(P, LayoutAnchor.AtPoint(LPos));
            var (dx, dy, dz) = LPos.DeltaTo(HomePos, P);
            Double3 expected = GalaxyLayout.AnchorPositionM + SkyFrame.Home.Apply(new Double3(dx, dy, dz)) * FlightConstants.MetresPerLy;
            Assert.Equal(expected, layout.PositionM(HomePos));
            // The distance between L and Kerbol is the galactic one, in metres.
            double d = Double3.Distance(layout.PositionM(HomePos), layout.PositionM(LPos));
            Assert.True(Math.Abs(LPos.DistanceLy(HomePos, P) * FlightConstants.MetresPerLy - d) <= 4 * Ulp(d), "distance off by " + (LPos.DistanceLy(HomePos, P) * FlightConstants.MetresPerLy - d) + " m");
        }

        [Fact]
        public void Layout_TurnsByHomesFrame()
        {
            var layout = new GalaxyLayout(P, LayoutAnchor.AtPoint(HomePos));
            GalaxyPosition galNorth = HomePos.Offset(0, 0, 10, P);
            Double3 dir = (layout.PositionM(galNorth) - GalaxyLayout.AnchorPositionM).Normalized();
            Double3 want = SkyFrame.Home.Apply(Double3.UnitZ);
            Assert.True(Double3.Distance(dir, want) < 1e-12);
        }

        [Fact]
        public void Inverse_GivesTheGalacticPositionBack()
        {
            var layout = new GalaxyLayout(P, LayoutAnchor.OnStar(HomeId, HomePos));
            foreach (GalaxyPosition g in new[] { LPos, FarRim, HomePos.Offset(0.001, 0.002, -0.003, P) })
            {
                GalaxyPosition back = layout.GalacticOf(layout.PositionM(g));
                Assert.True(back.DistanceLy(g, P) < 1e-9, g + " came back as " + back);
            }
        }

        [Fact]
        public void Anchor_RoundTripsBitExactly_AndSoDoesTheLayout()
        {
            var anchors = new[]
            {
                LayoutAnchor.OnStar(new Vbid(Seed, new SectorCoord(420, 0, -2), 300), LPos),
                LayoutAnchor.AtPoint(FarRim.Offset(0.1 / 3, Math.PI, -1.0 / 7, P)),
                LayoutAnchor.AtPoint(LPos, new Double3(1.0 / 3 * 1e16, -Math.E * 1e15, 7.000000000000001e12)),
            };
            foreach (LayoutAnchor a in anchors)
            {
                Assert.True(LayoutAnchor.TryParse(a.ToText(), out LayoutAnchor? back));
                Assert.Equal(a, back);
                Assert.Equal(BitConverter.DoubleToInt64Bits(a.Position.LocalXLy), BitConverter.DoubleToInt64Bits(back!.Position.LocalXLy));
                Assert.Equal(BitConverter.DoubleToInt64Bits(a.Position.LocalYLy), BitConverter.DoubleToInt64Bits(back.Position.LocalYLy));
                Assert.Equal(BitConverter.DoubleToInt64Bits(a.Position.LocalZLy), BitConverter.DoubleToInt64Bits(back.Position.LocalZLy));
                var before = new GalaxyLayout(P, a);
                var after = new GalaxyLayout(P, back);
                foreach (GalaxyPosition g in new[] { HomePos, LPos, FarRim })
                    Assert.Equal(before.PositionM(g), after.PositionM(g));
            }
            Assert.False(LayoutAnchor.TryParse("star nonsense 1 2 3 4 5 6", out _));
            Assert.False(LayoutAnchor.TryParse("point 1 2 3", out _));
        }

        [Fact]
        public void StarSoi_IsTheMappersProxySoi()
        {
            Assert.Equal(FlightConstants.StarSoiM, PoolLimits.Default.ProxySphereOfInfluenceM);
        }

        [Fact]
        public void Place_KeepsIdsAndSois()
        {
            var layout = new GalaxyLayout(P, LayoutAnchor.OnStar(HomeId, HomePos));
            var lId = new Vbid(Seed, new SectorCoord(420, 0, -2), 300);
            IReadOnlyList<LayoutStar> placed = layout.Place(new[]
            {
                new ShownStar(HomeId, HomePos, FlightConstants.KerbolSoiM),
                new ShownStar(lId, LPos),
            });
            Assert.Equal(2, placed.Count);
            Assert.Equal(HomeId, placed[0].Id);
            Assert.Equal(GalaxyLayout.AnchorPositionM, placed[0].PositionM);
            Assert.Equal(FlightConstants.StarSoiM, placed[1].SphereOfInfluenceM);
            Assert.Equal(layout.PositionM(LPos), placed[1].PositionM);
        }
    }
}
