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
    /// <summary>
    /// R23: ships near a far point anchor carried with the point (not a star light-years away), the FD18 self-anchor based on
    /// the live point or the ship's own record, and records kept for every gap ship but the anchor ship. The scene sequence of
    /// the in-game test (<c>mg01.py</c> d1.5e21: flight start, F9, the Tracking Station focus, the Space Center, a menu reload,
    /// the flight again, home) is replayed in Core with each layout's own double rounding: a ship's state about the root
    /// is what its orbit would hold there.
    /// </summary>
    public class PointAnchorCarryTests
    {
        private const ulong Seed = 0x92678FBC1719A9CBUL;
        private const double RootMu = 1e15;
        private static readonly GalaxyParameters P = new GalaxyParameters();
        private static readonly GalaxyPosition HomePos = HomeSystem.Position(P);
        private static readonly Vbid HomeId = HomeSystem.Id(Seed);
        private static readonly Vbid LId = new Vbid(Seed, new SectorCoord(420, 0, -2), 300);
        private static readonly GalaxyPosition LPos = new GalaxyPosition(new SectorCoord(420, 0, -2), 17.123, 51.877, 9.031);

        private static ShownStar[] Shown() => new[] { new ShownStar(HomeId, HomePos, FlightConstants.KerbolSoiM), new ShownStar(LId, LPos) };

        private static readonly LayoutAnchor Home = LayoutAnchor.OnStar(HomeId, HomePos);

        /// <summary>A point about <paramref name="metres"/> from Kerbol: home's own place moved by whole sectors (as /origin/move-far).</summary>
        private static LayoutAnchor Far(double metres)
        {
            Double3 dir = new Double3(0.25, -0.35, -0.9).Normalized();
            double sectors = metres / FlightConstants.MetresPerLy / P.SectorSizeLy;
            var sector = new SectorCoord(HomePos.Sector.X + (long)Math.Round(dir.X * sectors), HomePos.Sector.Y + (long)Math.Round(dir.Y * sectors),
                HomePos.Sector.Z + (long)Math.Round(dir.Z * sectors));
            return LayoutAnchor.AtPoint(new GalaxyPosition(sector, HomePos.LocalXLy, HomePos.LocalYLy, HomePos.LocalZLy));
        }

        private static GalaxyLayout Layout(LayoutAnchor a) => new GalaxyLayout(P, a);

        private static Double3 Circular(Double3 p)
        {
            double r = p.Length;
            Double3 dir = Double3.Cross(new Double3(0, 0, 1), p / r);
            return dir / dir.Length * Math.Sqrt(RootMu / r);
        }

        private static Dictionary<Vbid, Double3> Velocities(IEnumerable<LayoutStar> stars) => stars.ToDictionary(s => s.Id, s => Circular(s.PositionM));

        /// <summary>What an orbit about the root holds of a position: each coordinate to the double step of the distance.</summary>
        private static Double3 Held(Double3 p)
        {
            double step = Math.BitIncrement(p.Length) - p.Length;
            return new Double3(Math.Round(p.X / step) * step, Math.Round(p.Y / step) * step, Math.Round(p.Z / step) * step);
        }

        // ---------- the layout's point place ----------

        [Fact]
        public void APointOnTheLayoutsOwnBase_IsPlacedExactly_HoweverFarTheBase()
        {
            LayoutAnchor far = Far(1.5e21);
            LayoutAnchor moved = LayoutAnchor.AtPoint(far.Position, far.OffsetM + new Double3(5e12, -3e9, 1234.5678));
            GalaxyLayout onMoved = Layout(moved);
            // The old anchor seen from the new one: exactly minus the move, to the step at 1e13 m (2 mm).
            Double3 back = onMoved.PointM(far) - GalaxyLayout.AnchorPositionM;
            Assert.True(Double3.Distance(back, new Double3(-5e12, 3e9, -1234.5678)) < 0.004, "off by " + Double3.Distance(back, new Double3(-5e12, 3e9, -1234.5678)));
            // A point on the anchor itself sits on the anchor place; a star anchor's point is its star's position.
            Assert.Equal(GalaxyLayout.AnchorPositionM, onMoved.PointM(moved));
            GalaxyLayout home = Layout(Home);
            Assert.Equal(home.PositionM(LPos), home.PointM(LayoutAnchor.AtPoint(LPos)));
        }

        [Fact]
        public void SelfAnchor_NearTheLivePoint_KeepsTheShipsPlace_WhereTheNearestStarWouldRoundIt()
        {
            LayoutAnchor far = Far(1.5e21);
            GalaxyLayout layout = Layout(far);
            IReadOnlyList<LayoutStar> stars = layout.Place(Shown());
            var ship = new RootState(GalaxyLayout.AnchorPositionM + new Double3(5e12, 2e9, -777.25), new Double3(0, 10, 0));
            LayoutAnchor self = GapCarry.SelfAnchor(layout, ship, stars);
            Assert.True(self.IsPoint);
            Assert.Equal(far.Position, self.Position);
            // In the layout on the ship, the old anchor point is exactly where it was seen from the ship.
            Double3 want = GalaxyLayout.AnchorPositionM - (ship.PositionM - GalaxyLayout.AnchorPositionM);
            Assert.True(Double3.Distance(Layout(self).PointM(far), want) < 0.004);

            // As first built (on the nearest star, 1.5e21 m away) the point lands on that distance's step.
            LayoutStar kerbol = stars.Single(s => s.Id.Equals(HomeId));
            LayoutAnchor old = LayoutAnchor.AtPoint(kerbol.Galactic, ship.PositionM - kerbol.PositionM);
            Assert.True(Double3.Distance(Layout(old).PointM(far), want) > 1000);
        }

        [Fact]
        public void SelfAnchor_FromTheShipsRecord_IsTheRecordsPoint()
        {
            LayoutAnchor far = Far(1.5e21);
            var rec = new CarriedShip("s", far, new Double3(5e12, 1e9, 3.5), new Double3(0, 10, 0));
            GalaxyLayout home = Layout(Home);
            IReadOnlyList<LayoutStar> stars = home.Place(Shown());
            // The ship's orbit about the home root holds its place only to 262 km; the record is exact.
            var coarse = new RootState(Held(home.PointM(far, rec.RelativePositionM)), rec.RelativeVelocityMps);
            LayoutAnchor self = GapCarry.SelfAnchor(home, coarse, stars, rec);
            Assert.Equal(LayoutAnchor.AtPoint(far.Position, far.OffsetM + rec.RelativePositionM), self);
            // A star record gives the star plus its offset.
            var onL = new CarriedShip("t", LId, new Double3(2e16, 0, 0), Double3.Zero);
            Assert.Equal(LayoutAnchor.AtPoint(LPos, new Double3(2e16, 0, 0)), GapCarry.PointOf(onL, stars));
            Assert.Null(GapCarry.PointOf(new CarriedShip("u", (Vbid?)null, Double3.Zero, Double3.Zero), stars));
        }

        // ---------- capture and the record rules ----------

        [Fact]
        public void Capture_NearAPointAnchor_IsWithThePoint()
        {
            LayoutAnchor far = Far(1.5e21);
            GalaxyLayout layout = Layout(far);
            IReadOnlyList<LayoutStar> stars = layout.Place(Shown());
            var ship = new RootState(GalaxyLayout.AnchorPositionM + new Double3(5e12, 1e9, 100), new Double3(0, 10, 0));
            CarriedShip c = GapCarry.Capture("a", ship, stars, Velocities(stars), far);
            Assert.Equal(far, c.Point);
            Assert.Null(c.Reference);
            Assert.Equal(new Double3(5e12, 1e9, 100), c.RelativePositionM, new Near(0.002));
            // R28: the velocity relative to the nearest star (FD17), the place from the point.
            LayoutStar nearest = GapCarry.Nearest(stars, ship.PositionM, out double toStar)!;
            Assert.Equal(nearest.Id, c.VelocityStar);
            Assert.Equal(nearest.Galactic, c.VelocityStarAt);
            Assert.Equal(ship.VelocityMps - Velocities(stars)[nearest.Id], c.RelativeVelocityMps);
            Assert.Equal(ship.VelocityMps - layout.StarVelocityMps(nearest.Galactic),
                GapCarry.Capture("a", ship, stars, null, far, layout).RelativeVelocityMps);
            // Without the point (a star anchor, or as first built): the nearest star, light-years away.
            Assert.Equal(nearest.Id, GapCarry.Capture("a", ship, stars, Velocities(stars)).Reference);
            Assert.True(toStar > 1e17);
            // A ship nearer a star than the point keeps the star.
            var nearL = new RootState(stars.Single(s => s.Id.Equals(LId)).PositionM + new Double3(3e12, 0, 0), Double3.Zero);
            Assert.Equal(LId, GapCarry.Capture("b", nearL, stars, Velocities(stars), far).Reference);
        }

        [Fact]
        public void Records_AreUsedForEveryShipButTheAnchorShip_WhileTheyNameTheNearestReference()
        {
            LayoutAnchor far = Far(1.5e21);
            GalaxyLayout farLayout = Layout(far);
            IReadOnlyList<LayoutStar> farStars = farLayout.Place(Shown());
            GalaxyLayout home = Layout(Home);
            IReadOnlyList<LayoutStar> homeStars = home.Place(Shown());

            // The regression: a pair parked in the gap near home, read in the far layout (flight start of a far ship).
            var homeGap = new CarriedShip("g", HomeId, new Double3(1.5e13, 0, 0), Double3.Zero);
            Double3 inFar = Held(farStars.Single(s => s.Id.Equals(HomeId)).PositionM + homeGap.RelativePositionM);
            Assert.True(GapCarry.UseRecord(homeGap, false, inFar, farStars, farLayout));
            Assert.False(GapCarry.UseRecord(homeGap, true, inFar, farStars, farLayout));   // the anchor ship goes to the anchor
            Assert.False(GapCarry.UseRecord(null, false, inFar, farStars, farLayout));

            // A point record near the far point, read at home (coarse) and in the far layout.
            var pair = new CarriedShip("p", far, new Double3(5e12, 1e9, 0), new Double3(0, 10, 0));
            Assert.True(GapCarry.UseRecord(pair, false, Held(home.PointM(far, pair.RelativePositionM)), homeStars, home));
            Assert.True(GapCarry.UseRecord(pair, false, farLayout.PointM(far, pair.RelativePositionM), farStars, farLayout));
            // ... but not once a shown star is nearer than its point (stars move about the root, points do not: R12's reason).
            Double3 lPos = homeStars.Single(s => s.Id.Equals(LId)).PositionM;
            var pointNearL = new CarriedShip("q", far, Double3.Zero, Double3.Zero);
            Assert.False(GapCarry.StillReferenced(pointNearL, lPos + new Double3(1e12, 0, 0), homeStars, home));
            Assert.False(GapCarry.StillReferenced(pair, Double3.Zero, homeStars, null));   // a point needs the layout

            // A star record of a ship near the far point is given up while the root is on that point: captured again with it.
            var onKerbol = new CarriedShip("k", HomeId, new Double3(0, 0, 0), Double3.Zero);
            Assert.False(GapCarry.StillReferenced(onKerbol, GalaxyLayout.AnchorPositionM + new Double3(5e12, 0, 0), farStars, farLayout));
        }

        [Fact]
        public void APairParkedNearHome_KeepsItsSpacing_ThroughFarFlights()
        {
            LayoutAnchor[] farAnchors = { Far(1.5e21), Far(2.4e22), Far(1e24), Far(3e20) };
            GalaxyLayout home = Layout(Home);
            IReadOnlyList<LayoutStar> homeStars = home.Place(Shown());
            Dictionary<Vbid, Double3> homeVel = Velocities(homeStars);
            LayoutStar kerbol = homeStars.Single(s => s.Id.Equals(HomeId));
            var a = new RootState(kerbol.PositionM + new Double3(1.5e13, 0, 0), homeVel[HomeId]);
            var b = new RootState(a.PositionM + new Double3(0, 100, 0), homeVel[HomeId]);
            CarriedShip ra = GapCarry.Capture("a", a, homeStars, homeVel), rb = GapCarry.Capture("b", b, homeStars, homeVel);
            CarriedShip oa = ra, ob = rb;   // as PR #22 did with an anchor ship: captured again from each layout's states
            foreach (LayoutAnchor farAnchor in farAnchors)
            {
                // Home -> far (a far ship's flight start) -> home.
                foreach (LayoutAnchor to in new[] { farAnchor, Home })
                {
                    GalaxyLayout from = Layout(to.Equals(Home) ? farAnchor : Home);
                    IReadOnlyList<LayoutStar> fromStars = from.Place(Shown());
                    Dictionary<Vbid, Double3> fromVel = Velocities(fromStars);
                    RootState heldA = Held(GapCarry.Apply(ra, fromStars, fromVel)), heldB = Held(GapCarry.Apply(rb, fromStars, fromVel));
                    Assert.True(GapCarry.UseRecord(ra, false, heldA.PositionM, fromStars, from));
                    Assert.True(GapCarry.UseRecord(rb, false, heldB.PositionM, fromStars, from));
                    RootState oldA = Held(GapCarry.Apply(oa, fromStars, fromVel)), oldB = Held(GapCarry.Apply(ob, fromStars, fromVel));
                    oa = GapCarry.Capture("a", oldA, fromStars, fromVel);
                    ob = GapCarry.Capture("b", oldB, fromStars, fromVel);
                }
            }
            IReadOnlyList<LayoutStar> end = home.Place(Shown());
            Dictionary<Vbid, Double3> endVel = Velocities(end);
            double kept = Double3.Distance(GapCarry.Apply(ra, end, endVel).PositionM, GapCarry.Apply(rb, end, endVel).PositionM);
            double recaptured = Double3.Distance(GapCarry.Apply(oa, end, endVel).PositionM, GapCarry.Apply(ob, end, endVel).PositionM);
            Assert.True(Math.Abs(kept - 100) < 0.005, "kept " + kept);
            Assert.True(Math.Abs(recaptured - 100) > 1, "recaptured " + recaptured);
        }

        private static RootState Held(RootState s) => new RootState(Held(s.PositionM), s.VelocityMps);

        // ---------- R28: the velocity relative to the nearest star ----------

        /// <summary>
        /// STATUS R28 (the R12 check with ships 1.5e21 m out): a point record keeps the ship's velocity relative to its nearest
        /// star (FD17) in every layout. Kept about the root, as R23 first wrote it, it read the star's own change in speed
        /// about the root instead: 9.97 m/s each way between home and L (10 m/s on the anchor place, 3 cm/s 1.3e18 m out).
        /// </summary>
        [Fact]
        public void AFarPointRecord_KeepsItsVelocityRelativeToItsNearestStar_AsTheRootMovesBetweenHomeAndL()
        {
            LayoutAnchor far = Far(1.5e21);
            GalaxyLayout farLayout = Layout(far);
            IReadOnlyList<LayoutStar> farStars = farLayout.Place(Shown());
            var ship = new RootState(GalaxyLayout.AnchorPositionM + new Double3(5e12, 1e9, 0), Circular(GalaxyLayout.AnchorPositionM));
            CarriedShip rec = GapCarry.Capture("p", ship, farStars, Velocities(farStars), far, farLayout);
            var aboutRoot = new CarriedShip("q", far, rec.RelativePositionM, ship.VelocityMps);
            Vbid star = rec.VelocityStar!;
            LayoutAnchor onL = LayoutAnchor.OnStar(LId, LPos);
            double worst = 0;
            var asFirstBuilt = new List<Double3>();
            foreach (LayoutAnchor a in new[] { Home, onL, Home, onL, far })
            {
                GalaxyLayout l = Layout(a);
                IReadOnlyList<LayoutStar> st = l.Place(Shown());
                Dictionary<Vbid, Double3> vel = Velocities(st);
                // What R12 reads: the ship's velocity about the root less its star's.
                worst = Math.Max(worst, Double3.Distance(GapCarry.Apply(rec, st, vel, l).VelocityMps - vel[star], rec.RelativeVelocityMps));
                asFirstBuilt.Add(GapCarry.Apply(aboutRoot, st, vel, l).VelocityMps - vel[star]);
            }
            Assert.True(worst < 1e-9, "velocity relative to the star off by " + worst + " m/s");
            double jump = Double3.Distance(asFirstBuilt[0], asFirstBuilt[1]);
            Assert.True(jump > 9.9 && jump < 10.1, "about the root: " + jump + " m/s between home and L");
        }

        /// <summary>
        /// R28: ships placed from point records move with their star's speed about the root while the layout lasts, and their
        /// records move on without it (the point does not move). A ship read live against the point, as a flown ship is, has
        /// that drift taken off, so it lands on its own record: the others it flew among keep their places around it.
        /// </summary>
        [Fact]
        public void AShipReadLiveAgainstThePoint_LandsOnItsRecord_WithItsStarsDriftTakenOff()
        {
            LayoutAnchor far = Far(8.56e17);   // the stars 1e18 m out: cm/s about the root
            GalaxyLayout layout = Layout(far);
            IReadOnlyList<LayoutStar> stars = layout.Place(Shown());
            Dictionary<Vbid, Double3> vel = Velocities(stars);
            var placed = new RootState(GalaxyLayout.AnchorPositionM + new Double3(5e12, 1e9, 0), new Double3(1, 2, 0));
            CarriedShip rec = GapCarry.Capture("f", placed, stars, vel, far, layout);
            RootState written = GapCarry.Apply(rec, stars, vel, layout);
            const double hour = 3600;
            var live = new RootState(written.PositionM + written.VelocityMps * hour, written.VelocityMps);
            CarriedShip want = GapCarry.Advance(rec, hour);
            CarriedShip again = GapCarry.Capture("f", live, stars, vel, far, layout, hour);
            Assert.Equal(want.RelativePositionM, again.RelativePositionM, new Near(0.004));
            Assert.Equal(want.RelativeVelocityMps, again.RelativeVelocityMps, new Near(1e-9));
            // Without the time since the ships were placed, the star's speed times an hour off.
            double off = Double3.Distance(GapCarry.Capture("f", live, stars, vel, far, layout).RelativePositionM, want.RelativePositionM);
            Assert.True(off > 50, "off by " + off + " m");
            // The self-anchor on the live point takes it off the same way.
            LayoutAnchor self = GapCarry.SelfAnchor(layout, live, stars, null, hour);
            Assert.Equal(far.Position, self.Position);
            Assert.True(Double3.Distance(self.OffsetM, GapCarry.PointOf(want, stars)!.OffsetM) < 0.004);
        }

        // ---------- the in-game sequence ----------

        /// <summary>
        /// mg01.py's d1.5e21 case, replayed: the root moved to a far point, a ship (F) and a 100 m pair (A, B) placed 5e12 m
        /// from it; flight start on F (self-anchor, F the anchor ship); F flown for a while (its record no longer matches);
        /// F9 (same anchor, F re-anchored on the live point); the Tracking Station focus on F (F the anchor ship again);
        /// the Space Center (home; records kept, saved and read back); the flight on F again (anchored from F's record); home.
        /// The pair must hold its 100 m within a millimetre or two at every step, and the ships near home stay put.
        /// </summary>
        [Theory]
        [InlineData(1.5e21)]
        [InlineData(2.4e22)]
        [InlineData(1e24)]
        [InlineData(8.56e17)]
        public void APairAtAFarPointAnchor_HoldsItsSpacing_ThroughEveryScene(double distance)
        {
            LayoutAnchor anchor = Far(distance);
            var ships = new Dictionary<string, RootState>();
            var records = new Dictionary<string, CarriedShip>();
            Double3 up = GalaxyLayout.AnchorPositionM.Normalized();
            Double3 side = Double3.Cross(new Double3(0, 0, 1), up).Normalized();
            Double3 v0 = Circular(GalaxyLayout.AnchorPositionM);
            ships["F"] = new RootState(GalaxyLayout.AnchorPositionM + up * 5e12, v0);
            ships["A"] = new RootState(GalaxyLayout.AnchorPositionM + up * 5e12 + side * 1e9, v0);
            ships["B"] = new RootState(GalaxyLayout.AnchorPositionM + up * 5e12 + side * (1e9 + 100), v0);
            // Time passes: every ship moves in a straight line (the root's pull is 1e-11 m/s² here), its orbit holding the
            // place to the layout's step; the records move on exactly (relative to their stars, R28).
            double since = 0;
            void Wait(double dt)
            {
                foreach (string k in ships.Keys.ToList())
                    ships[k] = new RootState(Held(ships[k].PositionM + ships[k].VelocityMps * dt), ships[k].VelocityMps);
                foreach (string k in records.Keys.ToList())
                    records[k] = GapCarry.Advance(records[k], dt);
                since += dt;
            }
            // How long the ships placed by the last move have drifted with their stars (OriginRoot.FrameAgeS).
            double Age() => records.Count > 0 ? since : 0;

            // One root move as OriginRoot.Relayout does it (records for all but the anchor ship, else capture). Between two
            // point layouts every ship is read exactly, and the live geometry must survive the move: the flown ship F against
            // the pair carried by their records (R28's drift).
            void Move(LayoutAnchor to, string? anchorShip)
            {
                GalaxyLayout from = Layout(anchor), next = Layout(to);
                IReadOnlyList<LayoutStar> fromStars = from.Place(Shown()), toStars = next.Place(Shown());
                Dictionary<Vbid, Double3> fromVel = Velocities(fromStars), toVel = Velocities(toStars);
                LayoutAnchor? oldPoint = anchor.IsPoint ? anchor : null, newPoint = to.IsPoint ? to : null;
                var moved = new Dictionary<string, CarriedShip>();
                RootState? anchorState = anchorShip != null ? ships[anchorShip] : (RootState?)null;
                double fa = Double3.Distance(ships["F"].PositionM, ships["A"].PositionM);
                foreach (var kv in ships)
                {
                    RootState st = kv.Value;
                    records.TryGetValue(kv.Key, out CarriedShip? rec);
                    bool isAnchor = kv.Key == anchorShip;
                    if (GapCarry.UseRecord(rec, isAnchor, st.PositionM, fromStars, from)) { moved[kv.Key] = rec!; continue; }
                    moved[kv.Key] = isAnchor ? GapCarry.CaptureAsAnchor(kv.Key, st, newPoint, fromStars, fromVel, from)
                        : anchorState.HasValue ? GapCarry.CaptureWithAnchorShip(kv.Key, st, anchorState.Value, fromStars, fromVel, newPoint, oldPoint, from, Age())
                        : GapCarry.Capture(kv.Key, st, fromStars, fromVel, oldPoint, from, Age());
                }
                bool exact = anchor.IsPoint && to.IsPoint;
                anchor = to;
                foreach (var kv in moved)
                {
                    records[kv.Key] = kv.Value;
                    ships[kv.Key] = Held(GapCarry.Apply(kv.Value, toStars, toVel, next));
                }
                since = 0;
                if (exact)
                {
                    double after = Double3.Distance(ships["F"].PositionM, ships["A"].PositionM);
                    Assert.True(Math.Abs(after - fa) < 0.01, "F to A " + fa + " m before the move, " + after + " m after");
                }
            }

            double Pair() => Double3.Distance(ships["A"].PositionM, ships["B"].PositionM);
            double PairFromRecords()
            {
                GalaxyLayout home = Layout(Home);
                IReadOnlyList<LayoutStar> stars = home.Place(Shown());
                LayoutAnchor pa = GapCarry.PointOf(records["A"], stars)!, pb = GapCarry.PointOf(records["B"], stars)!;
                return (Layout(pa).PointM(pb) - GalaxyLayout.AnchorPositionM).Length;
            }
            LayoutAnchor SelfOf(string ship)
            {
                GalaxyLayout live = Layout(anchor);
                IReadOnlyList<LayoutStar> stars = live.Place(Shown());
                records.TryGetValue(ship, out CarriedShip? rec);
                RootState st = ships[ship];
                CarriedShip? own = rec != null && GapCarry.UseRecord(rec, false, st.PositionM, stars, live) ? rec : null;
                return GapCarry.SelfAnchor(live, st, stars, own, Age());
            }

            // Flight start on F; the pair is carried with F (the new point).
            Wait(60);
            Move(SelfOf("F"), "F");
            Assert.Equal(GalaxyLayout.AnchorPositionM, ships["F"].PositionM);
            Assert.InRange(Pair(), 99.998, 100.002);
            // F is flown: it gains 3 m/s sideways (its record no longer matches its orbit).
            records.Remove("F");
            ships["F"] = new RootState(ships["F"].PositionM, ships["F"].VelocityMps + side * 3);
            // F9: the save's layout again, then F re-anchored on the live point.
            Wait(120);
            Move(SelfOf("F"), "F");
            Assert.InRange(Pair(), 99.998, 100.002);
            // The Tracking Station focus on F (the anchor ship passed, as at flight start).
            Wait(600);
            Move(SelfOf("F"), "F");
            Assert.InRange(Pair(), 99.998, 100.002);
            // The Space Center: home. The orbits there are coarse; the records hold the pair (and read back from a save).
            Wait(30);
            Move(Home, null);
            Assert.InRange(PairFromRecords(), 99.998, 100.002);
            foreach (string k in records.Keys.ToList())
            {
                Assert.NotNull(records[k].Point);
                Assert.True(LayoutAnchor.TryParse(records[k].Point!.ToText(), out LayoutAnchor? back));
                Assert.Equal(records[k].Point, back);
            }
            // The flight on F again, from the main menu: anchored from F's record.
            Wait(45);
            Move(SelfOf("F"), "F");
            Assert.InRange(Pair(), 99.998, 100.002);
            Assert.True(anchor.IsPoint && anchor.Position.Equals(Far(distance).Position), "the point keeps its far base");
            // And home again.
            Wait(30);
            Move(Home, null);
            Assert.InRange(PairFromRecords(), 99.998, 100.002);
        }

        private sealed class Near : IEqualityComparer<Double3>
        {
            private readonly double _tolerance;
            public Near(double tolerance) => _tolerance = tolerance;
            public bool Equals(Double3 a, Double3 b) => Double3.Distance(a, b) <= _tolerance;
            public int GetHashCode(Double3 v) => 0;
        }
    }
}
