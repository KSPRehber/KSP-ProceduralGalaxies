using System;
using System.Collections.Generic;
using System.Linq;
using ProceduralGalaxies.Core.Flight;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Orbits;
using ProceduralGalaxies.Core.Sky;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Flight
{
    public class FlightRulesTests
    {
        private const ulong Seed = 0x92678FBC1719A9CBUL;
        private static readonly GalaxyParameters P = new GalaxyParameters();
        private static readonly GalaxyPosition HomePos = HomeSystem.Position(P);
        private static readonly Vbid HomeId = HomeSystem.Id(Seed);
        private static readonly Vbid LId = new Vbid(Seed, new SectorCoord(420, 0, -2), 300);
        private static readonly GalaxyPosition LPos = new GalaxyPosition(new SectorCoord(420, 0, -2), 17.123, 51.877, 9.031);
        private static readonly Vbid GId = new Vbid(Seed, new SectorCoord(420, 0, 0), 2);
        private static readonly GalaxyPosition GPos = new GalaxyPosition(new SectorCoord(420, 0, 0), 3.5, 60.25, 11.0);

        private static ShownStar[] Shown() => new[]
        {
            new ShownStar(HomeId, HomePos, FlightConstants.KerbolSoiM),
            new ShownStar(LId, LPos),
            new ShownStar(GId, GPos),
        };

        // ---------- gap carry (FD17, FD18) ----------

        [Fact]
        public void Reanchor_KeepsAGapShipsOffsetAndVelocity_FromItsNearestStar()
        {
            var home = new GalaxyLayout(P, LayoutAnchor.OnStar(HomeId, HomePos));
            IReadOnlyList<LayoutStar> before = home.Place(Shown());
            // A ship 2e13 m from L, drifting away at 40 km/s, and L moving at 7 m/s about the root.
            LayoutStar l = before.Single(s => s.Id.Equals(LId));
            var ship = new RootState(l.PositionM + new Double3(1.2e13, -1.6e13, 0), new Double3(4e4, -1.5e3, 2.25));
            var velBefore = new Dictionary<Vbid, Double3> { [LId] = new Double3(0, 7, 0) };

            CarriedShip carried = GapCarry.Capture("ship-1", ship, before, velBefore);
            Assert.Equal(LId, carried.Reference);
            Assert.Equal(ship.PositionM - l.PositionM, carried.RelativePositionM);
            Assert.Equal(ship.VelocityMps - new Double3(0, 7, 0), carried.RelativeVelocityMps);

            // Re-anchor on L: L now sits at the anchor position, the ship beside it.
            var onL = home.Around(LayoutAnchor.OnStar(LId, LPos));
            IReadOnlyList<LayoutStar> after = onL.Place(Shown());
            var velAfter = new Dictionary<Vbid, Double3> { [LId] = new Double3(-3, 0, 0) };
            RootState moved = GapCarry.Apply(carried, after, velAfter);
            LayoutStar l2 = after.Single(s => s.Id.Equals(LId));
            Assert.Equal(GalaxyLayout.AnchorPositionM, l2.PositionM);
            // L sits at the anchor (1e13 m), so the ship's offset comes back to its own double step there.
            Assert.True(Double3.Distance(moved.PositionM - l2.PositionM, carried.RelativePositionM) <= 2 * Ulp(moved.PositionM.Length));
            Assert.Equal(new Double3(-3, 0, 0) + carried.RelativeVelocityMps, moved.VelocityMps);

            // Capturing again in the new layout gives the same relative state (to the double step at 1e13 m).
            CarriedShip again = GapCarry.Capture("ship-1", moved, after, velAfter);
            Assert.Equal(LId, again.Reference);
            Assert.True(Double3.Distance(again.RelativePositionM, carried.RelativePositionM) <= 2 * Ulp(moved.PositionM.Length));
            Assert.True(Double3.Distance(again.RelativeVelocityMps, carried.RelativeVelocityMps) <= 1e-9);
        }

        /// <summary>The root's gravity (the plugin's <c>OriginRoot.Mu</c>) and a star's circular velocity about it, as placed.</summary>
        private const double RootMu = 1e15;

        private static Double3 Circular(Double3 p)
        {
            double r = p.Length;
            Double3 dir = Double3.Cross(new Double3(0, 0, 1), p / r);
            return dir / dir.Length * Math.Sqrt(RootMu / r);
        }

        private static Dictionary<Vbid, Double3> Velocities(IEnumerable<LayoutStar> stars) => stars.ToDictionary(s => s.Id, s => Circular(s.PositionM));

        private static Double3 RelativeVelocity(RootState ship, IReadOnlyList<LayoutStar> stars, IReadOnlyDictionary<Vbid, Double3> vel, Vbid star) =>
            ship.VelocityMps - vel[star];

        [Fact]
        public void R12_AShipKeptOnKerbol_SwitchesToItsOwnStar_AndKeepsItsVelocityAgainstIt()
        {
            // A ship 5e12 m from L, at rest relative to L. It was captured while L was not shown (group 0 showed another
            // system), so the only shown star, Kerbol, became its reference.
            var home = new GalaxyLayout(P, LayoutAnchor.OnStar(HomeId, HomePos));
            IReadOnlyList<LayoutStar> homeStars = home.Place(Shown());
            Dictionary<Vbid, Double3> homeVel = Velocities(homeStars);
            LayoutStar l = homeStars.Single(s => s.Id.Equals(LId));
            var ship = new RootState(l.PositionM + new Double3(3e12, 4e12, 0), homeVel[LId]);
            IReadOnlyList<LayoutStar> withoutL = homeStars.Where(s => !s.Id.Equals(LId) && !s.Id.Equals(GId)).ToList();
            CarriedShip onKerbol = GapCarry.Capture("ship-r12", ship, withoutL, homeVel);
            Assert.Equal(HomeId, onKerbol.Reference);

            // L is shown again: the record no longer names the ship's nearest star, so it must not be reused.
            Assert.False(GapCarry.StillReferenced(onKerbol, ship.PositionM, homeStars));

            // The old behaviour: the record reused across a re-anchor on L moves the ship with Kerbol's speed about the root.
            IReadOnlyList<LayoutStar> lStars = home.Around(LayoutAnchor.OnStar(LId, LPos)).Place(Shown());
            Dictionary<Vbid, Double3> lVel = Velocities(lStars);
            RootState stale = GapCarry.Apply(onKerbol, lStars, lVel);
            double staleError = Double3.Distance(RelativeVelocity(stale, lStars, lVel, LId), RelativeVelocity(ship, homeStars, homeVel, LId));
            Assert.True(staleError > 15 && staleError < 25, "stale record: " + staleError + " m/s");   // twice the 10 m/s at the anchor

            // The fix: captured again relative to L, the ship keeps its velocity against L through home -> L -> home.
            CarriedShip onL = GapCarry.Capture("ship-r12", ship, homeStars, homeVel);
            Assert.Equal(LId, onL.Reference);
            Assert.True(GapCarry.StillReferenced(onL, ship.PositionM, homeStars));
            RootState atL = GapCarry.Apply(onL, lStars, lVel);
            Assert.True(Double3.Distance(RelativeVelocity(atL, lStars, lVel, LId), Double3.Zero) <= 1e-9);
            Assert.True(GapCarry.StillReferenced(onL, atL.PositionM, lStars));
            RootState back = GapCarry.Apply(onL, homeStars, homeVel);
            Assert.True(Double3.Distance(RelativeVelocity(back, homeStars, homeVel, LId), Double3.Zero) <= 1e-9);
        }

        [Fact]
        public void R12_AKeptRecord_IsAdvancedInAStraightLine_ToTheTimeOfTheMove()
        {
            var c = new CarriedShip("ship-adv", LId, new Double3(1e12, -2e12, 3e9), new Double3(4433.28, -3029.05, 614.73));
            CarriedShip moved = GapCarry.Advance(c, 21600);
            Assert.Equal(LId, moved.Reference);
            Assert.Equal(c.RelativeVelocityMps, moved.RelativeVelocityMps);
            Assert.Equal(c.RelativePositionM + c.RelativeVelocityMps * 21600, moved.RelativePositionM);
            Assert.Same(c, GapCarry.Advance(c, 0));
            // Two steps add up to one: repeated moves accumulate no error beyond the doubles' own.
            CarriedShip twice = GapCarry.Advance(GapCarry.Advance(c, 10800), 10800);
            Assert.True(Double3.Distance(twice.RelativePositionM, moved.RelativePositionM) <= 1e-3);
        }

        [Fact]
        public void DeepSpaceShip_BecomesTheAnchor_AndKeepsItsVelocity()
        {
            var home = new GalaxyLayout(P, LayoutAnchor.OnStar(HomeId, HomePos));
            // A ship 3 ly out from Kerbol in the gap (about 2.8e16 m from the root).
            Double3 pos = GalaxyLayout.AnchorPositionM + new Double3(2.0, -1.5, 1.2) * FlightConstants.MetresPerLy;
            var ship = new RootState(pos, new Double3(9e8, 1e8, -2e7));
            Assert.True(GapCarry.NeedsSelfAnchor(ship.PositionM));
            Assert.False(GapCarry.NeedsSelfAnchor(GalaxyLayout.AnchorPositionM + new Double3(4e12, 0, 0)));

            IReadOnlyList<LayoutStar> before = home.Place(Shown());
            LayoutAnchor self = GapCarry.SelfAnchor(home, ship, before);
            Assert.True(self.IsPoint);
            CarriedShip carried = GapCarry.CaptureAsAnchor("ship-2", ship);
            // A second ship 100 m behind, in formation.
            var mate = new RootState(ship.PositionM + new Double3(-100, 0, 0), ship.VelocityMps + new Double3(0.25, 0, 0));
            CarriedShip mateCarried = GapCarry.CaptureWithAnchorShip("ship-3", mate, ship, before);
            Assert.Null(mateCarried.Reference);

            var onShip = home.Around(self);
            IReadOnlyList<LayoutStar> stars = onShip.Place(Shown());
            RootState moved = GapCarry.Apply(carried, stars);
            Assert.Equal(GalaxyLayout.AnchorPositionM, moved.PositionM);
            Assert.Equal(ship.VelocityMps, moved.VelocityMps);
            Assert.Equal(GalaxyLayout.AnchorPositionM, onShip.PositionM(onShip.GalacticOf(GalaxyLayout.AnchorPositionM)), new Double3Near(200));

            // The formation keeps its 100 m spacing and its relative speed to the double step at 1e13 m (2 mm).
            RootState mateMoved = GapCarry.Apply(mateCarried, stars);
            Assert.True(Math.Abs(Double3.Distance(mateMoved.PositionM, moved.PositionM) - 100) < 0.004, "spacing " + Double3.Distance(mateMoved.PositionM, moved.PositionM));
            Assert.Equal(mate.VelocityMps, mateMoved.VelocityMps);

            // Every star keeps its offset from the ship, to the double step where the ship was (about 4 m at 2.8e16 m).
            for (int i = 0; i < stars.Count; i++)
            {
                Double3 fromShipBefore = before[i].PositionM - ship.PositionM;
                Double3 fromShipAfter = stars[i].PositionM - moved.PositionM;
                Assert.True(Double3.Distance(fromShipBefore, fromShipAfter) <= 4 * Ulp(ship.PositionM.Length),
                    stars[i].Id + " off by " + Double3.Distance(fromShipBefore, fromShipAfter) + " m");
            }
        }

        /// <summary>Compares Double3 values within a distance.</summary>
        private sealed class Double3Near : IEqualityComparer<Double3>
        {
            private readonly double _tolerance;
            public Double3Near(double tolerance) => _tolerance = tolerance;
            public bool Equals(Double3 a, Double3 b) => Double3.Distance(a, b) <= _tolerance;
            public int GetHashCode(Double3 v) => 0;
        }

        [Fact]
        public void Nearest_PicksTheClosestShownStar()
        {
            var layout = new GalaxyLayout(P, LayoutAnchor.OnStar(HomeId, HomePos));
            IReadOnlyList<LayoutStar> stars = layout.Place(Shown());
            LayoutStar? g = GapCarry.Nearest(stars, stars[2].PositionM + new Double3(1e12, 0, 0), out double d);
            Assert.Equal(GId, g!.Id);
            Assert.Equal(1e12, d, 0);
            Assert.Null(GapCarry.Nearest(Array.Empty<LayoutStar>(), Double3.Zero, out _));
        }

        // ---------- approach rules (FD7, FD22) and drive math ----------

        [Fact]
        public void ApproachRadius_IsTenSois()
        {
            Assert.Equal(4e13, ApproachRules.ApproachRadiusM(4e12));
            Assert.Throws<ArgumentOutOfRangeException>(() => ApproachRules.ApproachRadiusM(0));
        }

        [Theory]
        [InlineData(1, 3.5)]
        [InlineData(3, 3.5)]
        [InlineData(10, 100)]
        [InlineData(30, 3.5)]
        [InlineData(30, 100)]
        [InlineData(100, 100)]
        [InlineData(300, 1000)]
        [InlineData(1000, 1000)]
        public void Throttle_KeepsEveryStepUnderATenthOfWhatIsLeft(double speedC, double fromLy)
        {
            double v = speedC * FlightConstants.SpeedOfLight;
            double r = ApproachRules.ApproachRadiusM(FlightConstants.StarSoiM);
            double d = fromLy * FlightConstants.MetresPerLy;
            IReadOnlyList<double> rates = ApproachRules.StockWarpRates;
            int frames = 0;
            while (true)
            {
                ThrottleDecision t = ApproachRules.Throttle(d, r, v);
                if (t.Action != ThrottleAction.Warp)
                {
                    Assert.True(d >= r || t.Action == ThrottleAction.Arrived);
                    break;
                }
                double step = t.Rate * v * ApproachRules.FrameSeconds;
                Assert.True(step <= 0.1 * (d - r), "frame " + frames + ": step " + step + " with " + (d - r) + " left");
                // The highest such rate: the next one up would break the bound.
                if (t.RateIndex + 1 < rates.Count) Assert.True(rates[t.RateIndex + 1] * v * ApproachRules.FrameSeconds > 0.1 * (d - r));
                d -= step;
                Assert.True(d > r, "overshot the approach radius");
                frames++;
                Assert.True(frames < 5_000_000, "never stopped");
            }
            // The drive drops out within one 1× step of the radius' tenth-bound: never closer than r, never far beyond it.
            Assert.InRange(d, r, r + 10 * v * ApproachRules.FrameSeconds + 1);
        }

        [Fact]
        public void Throttle_ArrivesInsideTheRadius_AndDropsOutOnNaN()
        {
            Assert.Equal(ThrottleAction.Arrived, ApproachRules.Throttle(3.9e13, 4e13, 1e9).Action);
            Assert.Equal(ThrottleAction.DropOut, ApproachRules.Throttle(double.NaN, 4e13, 1e9).Action);
            ThrottleDecision far = ApproachRules.Throttle(1e17, 4e13, 1e3);
            Assert.Equal(ThrottleAction.Warp, far.Action);
            Assert.Equal(100000, far.Rate);
        }

        [Fact]
        public void SimulateApproach_From3point5Ly_At30c_CostsSeconds()
        {
            double v = 30 * FlightConstants.SpeedOfLight;
            var (real, frames, stopped, how) = DriveMath.SimulateApproach(3.5 * FlightConstants.MetresPerLy, 4e13, v);
            Assert.Equal(ThrottleAction.DropOut, how);
            Assert.True(stopped >= 4e13);
            // At 100 000×, 30 c covers 1.8e13 m per frame: about 1 800 frames (36 s) to 3.5 ly, then the slow-down.
            Assert.InRange(real, 30, 60);
            Assert.True(frames > 1000);
        }

        [Fact]
        public void DriveMath_ArrivalTimesAndDropOutPoint()
        {
            // One light-year at c is one Julian year.
            Assert.Equal(3.15576e7, DriveMath.ArrivalSeconds(FlightConstants.MetresPerLy, 1), 3);
            Assert.Equal(3.15576e7 / 30, DriveMath.ArrivalSeconds(FlightConstants.MetresPerLy, 30), 3);
            Assert.Equal(3.15576e7 / 1e5, DriveMath.RealSeconds(3.15576e7, 1e5), 9);

            var star = new Double3(1e16, 2e16, -3e15);
            var ship = new Double3(-1e15, 0, 0);
            Double3 drop = DriveMath.DropOutPoint(ship, star, 4e13);
            Assert.True(Math.Abs(Double3.Distance(drop, star) - 4e13) <= 4, "drop-out point " + Double3.Distance(drop, star) + " m from the star");
            Assert.True(Double3.Distance(drop, ship) < Double3.Distance(star, ship));
            Assert.Equal(Double3.Distance(ship, star) - 4e13, DriveMath.DistanceToDropOutM(ship, star, 4e13));
            Assert.Equal(star + new Double3(1e13, 0, 0), DriveMath.DropOutPoint(star + new Double3(1e13, 0, 0), star, 4e13));
        }

        // ---------- the SOI safety check (FD20) ----------

        [Fact]
        public void SoiSafety_RefusesOnlyOverlappingSpheres()
        {
            var a = new LayoutStar(LId, LPos, Double3.Zero, 4e12);
            var b = new LayoutStar(GId, GPos, new Double3(7.9e12, 0, 0), 4e12);
            var c = new LayoutStar(HomeId, HomePos, new Double3(0, 8.1e12, 0), 4e12);
            List<SoiConflict> conflicts = SoiSafety.Conflicts(new[] { a, b, c });
            Assert.Single(conflicts);
            Assert.Equal(LId, conflicts[0].A.Id);
            Assert.Equal(GId, conflicts[0].B.Id);
            Assert.Contains("overlap", conflicts[0].Reason("L", "G"));
            // The central black hole's 5e13 m SOI against a star 5e13 m away.
            var bh = new LayoutStar(new Vbid(Seed, new SectorCoord(0, 0, 0), 0), new GalaxyPosition(), Double3.Zero, FlightConstants.CentralBlackHoleSoiM);
            var near = new LayoutStar(GId, GPos, new Double3(0, 0, 5e13), 4e12);
            Assert.Single(SoiSafety.Conflicts(new[] { bh, near }));
        }

        // ---------- the star query ----------

        [Theory]
        [InlineData(420, 0, 0, 32.0, 32.0, 32.0, 40.0)]   // home, a radius over a sector
        [InlineData(420, 0, -2, 0.5, 63.5, 1.0, 20.0)]    // near a sector corner
        [InlineData(100, -50, 0, 10.0, 10.0, 60.0, 12.0)] // denser, nearer the centre
        public void Query_FindsEveryStar_ABruteForceScanFinds(long sx, long sy, long sz, double lx, double ly, double lz, double radius)
        {
            var gen = new SectorGenerator(Seed, P);
            var centre = new GalaxyPosition(new SectorCoord(sx, sy, sz), lx, ly, lz);
            List<FoundStar> found = StarQuery.Within(gen, centre, radius);

            var brute = new List<(string id, double d)>();
            int span = (int)Math.Ceiling(radius / P.SectorSizeLy) + 1;
            for (long x = sx - span; x <= sx + span; x++)
            for (long y = sy - span; y <= sy + span; y++)
            for (long z = sz - span; z <= sz + span; z++)
            foreach (StarRecord s in gen.Generate(new SectorCoord(x, y, z)))
            {
                double d = centre.DistanceLy(GalaxyPosition.Of(s), P);
                if (d <= radius) brute.Add((s.Id.ToString(), d));
            }
            Assert.NotEmpty(brute);
            Assert.Equal(brute.Select(b => b.id).OrderBy(i => i, StringComparer.Ordinal), found.Select(f => f.Star.Id.ToString()).OrderBy(i => i, StringComparer.Ordinal));
            for (int i = 1; i < found.Count; i++) Assert.True(found[i - 1].DistanceLy <= found[i].DistanceLy);
        }

        [Fact]
        public void Query_OutsideTheGalaxy_FindsNothing_AndNearestWorks()
        {
            var gen = new SectorGenerator(Seed, P);
            var outside = new GalaxyPosition(new SectorCoord(2000, 0, 0), 0, 0, 0);
            Assert.False(StarQuery.TouchesGalaxy(outside, 100, P));
            Assert.Empty(StarQuery.Within(gen, outside, 100));
            FoundStar? n = StarQuery.Nearest(gen, HomePos, 50);
            Assert.NotNull(n);
            List<FoundStar> all = StarQuery.Within(gen, HomePos, n!.Value.DistanceLy + 1);
            Assert.Equal(all[0].Star.Id, n.Value.Star.Id);
        }

        private static double Ulp(double x)
        {
            double a = Math.Abs(x);
            long bits = BitConverter.DoubleToInt64Bits(a);
            return BitConverter.Int64BitsToDouble(bits + 1) - a;
        }
    }
}
