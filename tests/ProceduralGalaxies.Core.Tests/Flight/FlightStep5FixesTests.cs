using System;
using System.Collections.Generic;
using System.Linq;
using ProceduralGalaxies.Core.Flight;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Orbits;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Flight
{
    /// <summary>Flying plan step 5 fixes (2026-12-10): the course look-ahead without a flight record (R19), the cruise kept relative to a star (R25).</summary>
    public class FlightStep5FixesTests
    {
        private const double C = FlightConstants.SpeedOfLight;
        private const double Ly = FlightConstants.MetresPerLy;
        private const double Soi = FlightConstants.StarSoiM;

        private static Vbid Id(int i) => new Vbid(42, new SectorCoord(1, 2, 3), i);

        // ---------- R19: where a straight path enters an SOI

        [Fact]
        public void Entry_StraightAtTheStar_IsTheDistanceLessTheRadius()
        {
            double e = CourseRules.EntryDistanceM(Double3.Zero, Double3.UnitX, new Double3(1e15, 0, 0), Soi, out double miss);
            Assert.InRange(e, 1e15 - Soi - 1, 1e15 - Soi + 1);
            Assert.InRange(miss, 0, 1);
        }

        [Fact]
        public void Entry_Grazing_Missing_Behind_Inside()
        {
            // Passing 0.6 SOI from the centre: enters where the chord starts.
            double e = CourseRules.EntryDistanceM(Double3.Zero, Double3.UnitX, new Double3(1e15, 0.6 * Soi, 0), Soi, out double miss);
            // Doubles at 1e15 m hold about 0.1 m; the chord's square root loses a little more.
            Assert.InRange(e, 1e15 - 0.8 * Soi - 100, 1e15 - 0.8 * Soi + 100);
            Assert.InRange(miss, 0.6 * Soi - 100, 0.6 * Soi + 100);
            // 1.01 SOI off: misses.
            Assert.True(double.IsNaN(CourseRules.EntryDistanceM(Double3.Zero, Double3.UnitX, new Double3(1e15, 1.01 * Soi, 0), Soi, out _)));
            // Behind the ship.
            Assert.True(double.IsNaN(CourseRules.EntryDistanceM(Double3.Zero, Double3.UnitX, new Double3(-1e15, 0, 0), Soi, out _)));
            // Inside already (an overshoot): 0, whichever way the ship moves.
            Assert.Equal(0, CourseRules.EntryDistanceM(Double3.Zero, -Double3.UnitX, new Double3(0.5 * Soi, 0, 0), Soi, out _));
            Assert.Equal(0, CourseRules.EntryDistanceM(Double3.Zero, Double3.UnitX, new Double3(0.999 * Soi, 0, 0), Soi, out _));
            // A hair inside at the edge, moving away: leaving that system, not a star on the course.
            Assert.True(double.IsNaN(CourseRules.EntryDistanceM(Double3.Zero, -Double3.UnitX, new Double3(0.999 * Soi, 0, 0), Soi, out _)));
            // No direction or no sphere: nothing.
            Assert.True(double.IsNaN(CourseRules.EntryDistanceM(Double3.Zero, Double3.Zero, new Double3(1e15, 0, 0), Soi, out _)));
            Assert.True(double.IsNaN(CourseRules.EntryDistanceM(Double3.Zero, Double3.UnitX, new Double3(1e15, 0, 0), 0, out _)));
        }

        [Fact]
        public void First_PicksTheNearestEntry_WithinTheWindow_IgnoringOrder()
        {
            var near = new CourseStar(Id(1), new Double3(2e15, 0, 0), Soi);
            var far = new CourseStar(Id(2), new Double3(4e15, 0, 0), Soi);
            var off = new CourseStar(Id(3), new Double3(1e15, 5 * Soi, 0), Soi);           // beside the path
            var centre = new CourseStar(Id(4), new Double3(3e15, 3e13, 0), FlightConstants.CentralBlackHoleSoiM); // a big sphere just off
            var v = new Double3(30 * C, 0, 0);
            foreach (var list in new[] { new[] { far, near, off, centre }, new[] { off, centre, near, far } })
            {
                CourseHit? h = CourseRules.First(Double3.Zero, v, list, 1e16);
                Assert.True(h.HasValue);
                Assert.Equal(Id(1), h!.Value.Id);
                Assert.InRange(h.Value.EntryM, 2e15 - Soi - 1, 2e15 - Soi + 1);
            }
            // Out of the window: nothing yet.
            Assert.Null(CourseRules.First(Double3.Zero, v, new[] { near, far }, 1e15));
            // Not moving: nothing.
            Assert.Null(CourseRules.First(Double3.Zero, Double3.Zero, new[] { near }, 1e16));
            // The galactic centre's 5e13 m sphere counts with its own radius.
            CourseHit? c = CourseRules.First(Double3.Zero, v, new[] { centre, far }, 1e16);
            Assert.Equal(Id(4), c!.Value.Id);
        }

        [Fact]
        public void First_Ties_GoToTheLowerId()
        {
            var a = new CourseStar(Id(7), new Double3(2e15, 0, Soi * 0.5), Soi);
            var b = new CourseStar(Id(5), new Double3(2e15, 0, -Soi * 0.5), Soi);
            Assert.Equal(Id(5), CourseRules.First(Double3.Zero, Double3.UnitX, new[] { a, b }, 1e16)!.Value.Id);
            Assert.Equal(Id(5), CourseRules.First(Double3.Zero, Double3.UnitX, new[] { b, a }, 1e16)!.Value.Id);
        }

        [Fact]
        public void LookAhead_CoversTheWatchRadiusAndSecondsAtTopWarp()
        {
            // 30 c at 100,000x: the centre's approach radius (5e14 m) + 0.2 s and 5 s of top-warp travel (9e14 m/s): 5.18e15 m.
            double w = CourseRules.LookAheadM(30 * C, 100_000);
            double perSecond = 30 * C * 100_000;
            Assert.Equal(10 * FlightConstants.CentralBlackHoleSoiM + perSecond * (0.02 / 0.1 + CourseRules.LookAheadSeconds), w, 0);
            // It always reaches past the guard's own watch radius for an unloaded star's approach radius at that speed.
            double watch = ApproachGuardRules.WatchRadiusM(ApproachRules.ApproachRadiusM(Soi), 30 * C, 100_000);
            Assert.True(w > watch + 4 * perSecond);
            // A slow ship: about the approach radius; a very fast one: capped.
            Assert.InRange(CourseRules.LookAheadM(10_000, 100_000), 5e14, 5.1e14);
            Assert.Equal(CourseRules.MaxLookAheadLy * Ly, CourseRules.LookAheadM(1e6 * C, 100_000), 0);
            Assert.Equal(10 * FlightConstants.CentralBlackHoleSoiM, CourseRules.LookAheadM(0, 1), 0);
            Assert.False(double.IsNaN(CourseRules.LookAheadM(double.NaN, double.NaN)));
        }

        [Fact]
        public void QueryCovers_TheWindowInAnyDirection()
        {
            Assert.True(CourseRules.QueryCovers(Double3.Zero, 2e15, new Double3(5e14, 0, 0), 1e15));
            Assert.False(CourseRules.QueryCovers(Double3.Zero, 2e15, new Double3(1.1e15, 0, 0), 1e15));
            Assert.False(CourseRules.QueryCovers(Double3.Zero, 0, Double3.Zero, 1));
        }

        [Fact]
        public void KeepWhileStill_WithinOneAndAHalfApproachRadii()
        {
            Assert.True(CourseRules.KeepWhileStill(4.1e13, Soi));
            Assert.True(CourseRules.KeepWhileStill(5.9e13, Soi));
            Assert.False(CourseRules.KeepWhileStill(6.1e13, Soi));
            Assert.False(CourseRules.KeepWhileStill(double.NaN, Soi));
        }

        /// <summary>
        /// A ship flying at 30 c at the top rate meets a star whose SOI lies on its path: the guard checks the course about once a
        /// second, so the first check that sees the star must leave the throttle room (outside its watch radius).
        /// </summary>
        [Fact]
        public void Simulated_OneSecondChecks_FindTheStarBeforeTheWatchRadius()
        {
            var star = new CourseStar(Id(1), new Double3(3 * Ly, 0, 0), Soi);
            double v = 30 * C, rate = 100_000;
            double perCheck = v * rate * 1.0;  // one real second of 50 frames at 0.02 s
            double watch = ApproachGuardRules.WatchRadiusM(ApproachRules.ApproachRadiusM(Soi), v, rate);
            for (double x = 0; x < 3 * Ly; x += perCheck)
            {
                CourseHit? h = CourseRules.First(new Double3(x, 0, 0), new Double3(v, 0, 0), new[] { star }, CourseRules.LookAheadM(v, rate));
                if (!h.HasValue) continue;
                double d = 3 * Ly - x;
                Assert.True(d > watch + 3 * perCheck, "found " + d + " m out, watch " + watch);
                return;
            }
            Assert.Fail("never found");
        }

        // ---------- R19: the player's lines

        [Fact]
        public void CourseText_IsPlain()
        {
            Assert.Equal("Slowing time warp: your course crosses Ilos's sphere of influence.", FlightText.CourseSlowing("Ilos"));
            Assert.Equal("Warp drive stopped: your course crosses Ilos's sphere of influence. Loading Ilos into KSP.", FlightText.CourseLoading("Ilos", true));
            Assert.StartsWith("Time warp stopped: ", FlightText.CourseLoading("Ilos", false));
            Assert.Equal("Warp drive stopped at the edge of Ilos: your course enters its sphere of influence.", FlightText.CourseStopAtSoi("Ilos"));
            Assert.Contains("a star", FlightText.CourseStopAtSoi(""));
            foreach (string s in new[] { FlightText.CourseSlowing("X"), FlightText.CourseLoading("X", true), FlightText.CourseStopAtSoi("X") })
                Assert.All(s, ch => Assert.True(ch < 0x2000, "no symbols or emoji: " + s));
        }

        // ---------- R25: the cruise's own velocity relative to the nearest star

        [Fact]
        public void Cruise_RelativeToAStar_RoundTripsBitExactly()
        {
            var c = new DriveCruise("aa", 7u, 8.99e9, 1, 2, 30, 1745.236767756161, -7464.5577383176751, -3.3752037286753449, "PGOrigin")
                .WithReference("42.1.2.3-17", -2.0123456789012345, 0.33333333333333331, 1e-7);
            Assert.True(c.HasRelative);
            Assert.True(DriveCruise.TryRead(c.ToValues(), out DriveCruise? back));
            Assert.Equal("42.1.2.3-17", back!.ReferenceStar);
            Assert.Equal(c.RelativeX, back.RelativeX);
            Assert.Equal(c.RelativeY, back.RelativeY);
            Assert.Equal(c.RelativeZ, back.RelativeZ);
            Assert.True(back.HasOwn);
            Assert.Equal(c.OwnX, back.OwnX);
            Assert.Equal(c.X, back.X);
        }

        [Fact]
        public void Cruise_WithoutAStar_ReadsAsBefore()
        {
            // A 5a save: no star, no relative velocity.
            var old = new DriveCruise("aa", 7u, 1, 2, 3, 30, 4, 5, 6, "PGOrigin");
            Assert.False(old.HasRelative);
            Assert.DoesNotContain(old.ToValues(), kv => kv.Key == "star" || kv.Key == "rel");
            Assert.True(DriveCruise.TryRead(old.ToValues(), out DriveCruise? back));
            Assert.False(back!.HasRelative);
            Assert.True(back.HasOwn);
            // A star without a readable velocity is ignored, the rest kept.
            var values = old.ToValues();
            values.Add(new KeyValuePair<string, string>("star", "42.1.2.3-17"));
            values.Add(new KeyValuePair<string, string>("rel", "1,NaN,3"));
            Assert.True(DriveCruise.TryRead(values, out back));
            Assert.False(back!.HasRelative);
            Assert.True(back.HasOwn);
            Assert.False(new DriveCruise("aa", 1u, 1, 2, 3, 1).WithReference("", 1, 2, 3).HasRelative);
        }

        /// <summary>
        /// The carry across a root move (GapCarry) and the cruise's relative velocity agree: given back in the new frame, the own
        /// velocity is the star's new velocity plus the saved relative one, the same as the carried orbit's velocity less the
        /// cruise.
        /// </summary>
        [Fact]
        public void Cruise_Relative_AgreesWithTheCarry()
        {
            var starOld = new Double3(3e13, 1e13, 0);
            var starVelOld = new Double3(1.1, -0.7, 0);
            var star = new LayoutStar(Id(1), default, starOld, Soi);
            var own = new Double3(7000, -3000, 12);
            var cruise = new Double3(9e9, 1e8, -2e7);
            var ship = new RootState(starOld + new Double3(2e13, 0, 0), own + cruise);
            CarriedShip carried = GapCarry.Capture("s", ship, new[] { star }, new Dictionary<Vbid, Double3> { { Id(1), starVelOld } });
            var starNew = new LayoutStar(Id(1), default, new Double3(-5e15, 2e15, 0), Soi);
            var starVelNew = new Double3(-0.9, -1.4, 0);
            RootState after = GapCarry.Apply(carried, new[] { starNew }, new Dictionary<Vbid, Double3> { { Id(1), starVelNew } });
            Double3 rel = own - starVelOld;
            Double3 given = starVelNew + rel;
            Assert.True(Double3.Distance(given, after.VelocityMps - cruise) < 1e-5);
            // The old way (the own velocity about the root as saved) is off by the star's change of velocity.
            Assert.True(Math.Abs(Double3.Distance(own, after.VelocityMps - cruise) - Double3.Distance(starVelNew, starVelOld)) < 1e-5);
        }
    }
}
