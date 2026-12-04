using System;
using System.Collections.Generic;
using System.Linq;
using ProceduralGalaxies.Core.Browse;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Orbits;
using ProceduralGalaxies.Core.Systems;
using ProceduralGalaxies.Core.Tests.Orbits;
using ProceduralGalaxies.Core.Travel;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Travel
{
    /// <summary>docs/p4-plan.md problem 5: the arrival must not land in, or run straight into, a planet's sphere of influence.</summary>
    public class ArrivalClearanceTests
    {
        private const double Mu = OrbitTestUtil.KerbolMu;
        private const double Q = 1.36e10;
        private const double R = 5e11;
        private const double Ut = 4.2e9;
        private const double Vinf = 5_000;
        private static readonly Double3 Dir = new Double3(0.6, -0.7, 0.3).Normalized();
        private static readonly TravelSettings S = TravelSettings.Default;

        private static ArrivalPlan Default() => ArrivalAiming.Aim(Mu, Vinf, Dir, Q, R, Ut);

        /// <summary>A body on a circular orbit about its parent (μ) that is at <paramref name="relPos"/> (from the parent) at <paramref name="ut"/>.</summary>
        private static ArrivalBody Circular(string name, Double3 relPos, double ut, double soi, double mu = Mu, int parent = -1)
        {
            Double3 r = relPos.Normalized();
            Double3 along = Double3.Cross(Double3.UnitZ, r);
            if (along.Length < 1e-6) along = Double3.Cross(Double3.UnitX, r);
            Double3 v = Math.Sqrt(mu / relPos.Length) * along.Normalized();
            return new ArrivalBody(name, parent, KeplerElements.FromState(new StateVector(relPos, v), mu, ut), soi);
        }

        /// <summary>Smallest distance from body <paramref name="body"/>'s centre over the window, sampled finely.</summary>
        private static double MinDistance(ArrivalPlan plan, IReadOnlyList<ArrivalBody> bodies, int body, double windowS)
        {
            double min = double.PositiveInfinity;
            for (int k = 0; k <= 4000; k++)
            {
                double ut = plan.EntryUt + windowS * k / 4000;
                Double3 p = Double3.Zero;
                for (int i = body; i >= 0; i = bodies[i].ParentIndex) p += bodies[i].Orbit.StateAt(ut).Position;
                min = Math.Min(min, (plan.Elements.StateAt(ut).Position - p).Length);
            }
            return min;
        }

        private static void AssertSameAim(ArrivalPlan before, ArrivalPlan after)
        {
            Assert.Equal(before.IncomingDirection, after.IncomingDirection);
            Assert.Equal(before.PeriapsisRadiusM, after.PeriapsisRadiusM);
            Assert.Equal(before.ExcessSpeedMps, after.ExcessSpeedMps);
            Assert.Equal(before.EntryUt, after.EntryUt);
            Assert.True(Math.Abs(after.EntryRadiusM / R - 1) < 1e-14);
            Assert.True(Math.Abs(after.Elements.PeriapsisRadius / Q - 1) < 1e-10);
            Assert.True(Math.Abs(after.Elements.ExcessVelocity / Vinf - 1) < 1e-10);
            Assert.True(Math.Abs(after.TimeToPeriapsisS / before.TimeToPeriapsisS - 1) < 1e-9);
            // The far-away asymptote is the same: the turned path comes from the same point in the sky.
            Double3 far = after.Elements.StateAt(after.EntryUt - 1e10).Velocity.Normalized();
            Assert.True(Double3.Dot(far, Dir) > 0.999);
        }

        [Fact]
        public void GiantOnTheEntryPoint_IsAvoided_WithTheIncomingDirectionUnchanged()
        {
            ArrivalPlan before = Default();
            var bodies = new[] { Circular("Gaia", before.Entry.Position, Ut, 3e9) };
            Assert.Equal(0, ArrivalClearance.FirstHit(before, bodies, S.ArrivalClearanceS, S.ArrivalClearanceMarginFraction).Index);
            Assert.Equal(0, ArrivalClearance.FirstHit(before, bodies, S.ArrivalClearanceS, S.ArrivalClearanceMarginFraction).TimeS);

            ArrivalPlan after = ArrivalClearance.AimClear(Mu, Vinf, Dir, Q, R, Ut, bodies, S, out ArrivalClearanceReport report);
            Assert.True(report.Checked);
            Assert.True(report.IsClear);
            Assert.Null(report.Warning);
            Assert.NotEqual(0, report.TurnDeg);
            Assert.Equal(0, Math.IEEERemainder(report.TurnDeg, ArrivalClearance.TurnStepDeg));
            Assert.True(report.PlanesTried >= 2);
            Assert.Equal(0, report.DefaultPlaneBlockerIndex);
            Assert.Equal(-1, report.BlockerIndex);
            AssertSameAim(before, after);
            Assert.True(MinDistance(after, bodies, 0, S.ArrivalClearanceS) > 3e9 * (1 + S.ArrivalClearanceMarginFraction) * 0.99);
            Assert.Equal(-1, ArrivalClearance.FirstHit(after, bodies, S.ArrivalClearanceS, S.ArrivalClearanceMarginFraction).Index);
        }

        [Fact]
        public void BodiesOutOfTheWay_LeaveTheArrivalBitForBitUnchanged()
        {
            ArrivalPlan before = Default();
            var bodies = new[]
            {
                Circular("Inner", new Double3(1e10, 0, 0), Ut, 8e7),
                Circular("Giant", new Double3(0, -6e10, 0), Ut, 2.4e9),
                Circular("Far", -before.Entry.Position, Ut, 3e9), // the far side of the star
            };
            ArrivalPlan after = ArrivalClearance.AimClear(Mu, Vinf, Dir, Q, R, Ut, bodies, S, out ArrivalClearanceReport report);
            Assert.True(report.Checked);
            Assert.True(report.IsClear);
            Assert.Equal(0, report.TurnDeg);
            Assert.Equal(1, report.PlanesTried);
            Assert.Equal(-1, report.DefaultPlaneBlockerIndex);
            Assert.Equal(before.Entry, after.Entry);
            Assert.Equal(before.Elements, after.Elements);

            ArrivalPlan none = ArrivalClearance.AimClear(Mu, Vinf, Dir, Q, R, Ut, null, S, out ArrivalClearanceReport nothing);
            Assert.False(nothing.Checked);
            Assert.True(nothing.IsClear);
            Assert.Same(ArrivalClearanceReport.NotChecked, nothing);
            Assert.Equal(before.Entry, none.Entry);
        }

        [Fact]
        public void PlanetCrossingThePathLater_IsFoundAndAvoided()
        {
            ArrivalPlan before = Default();
            // A planet that reaches the vessel's position of 25 KSP days after entry, exactly then. Closing at about 6 km/s,
            // the path enters its enlarged sphere (1.2 Gm) some 9 KSP days earlier.
            double meet = Ut + 25 * TravelSettings.KspDayS;
            const double soi = 1e9;
            var bodies = new[] { Circular("Crosser", before.Elements.StateAt(meet).Position, meet, soi) };
            double pad = soi * (1 + S.ArrivalClearanceMarginFraction);

            ClearanceHit hit = ArrivalClearance.FirstHit(before, bodies, S.ArrivalClearanceS, S.ArrivalClearanceMarginFraction);
            Assert.Equal(0, hit.Index);
            Assert.True(hit.TimeS > 10 * TravelSettings.KspDayS && hit.TimeS < 25 * TravelSettings.KspDayS, "hit at " + hit.TimeS);
            // Found within 1 % of the enlarged sphere's radius after the true crossing, never inside the sphere itself.
            double ut = Ut + hit.TimeS;
            double d = (before.Elements.StateAt(ut).Position - bodies[0].Orbit.StateAt(ut).Position).Length;
            Assert.InRange(d, 0.99 * pad, pad);
            Assert.True(d > soi);

            // A window that ends before it gets there sees nothing.
            Assert.Equal(-1, ArrivalClearance.FirstHit(before, bodies, 5 * TravelSettings.KspDayS, S.ArrivalClearanceMarginFraction).Index);

            ArrivalPlan after = ArrivalClearance.AimClear(Mu, Vinf, Dir, Q, R, Ut, bodies, S, out ArrivalClearanceReport report);
            Assert.True(report.IsClear);
            Assert.NotEqual(0, report.TurnDeg);
            AssertSameAim(before, after);
            Assert.True(MinDistance(after, bodies, 0, S.ArrivalClearanceS) > 0.99 * pad);
        }

        [Fact]
        public void MoonOutsideItsPlanetsSphere_IsCheckedThroughTheParentChain()
        {
            ArrivalPlan before = Default();
            // A small planet 5 Gm off the entry point, and its (far-flung) moon right on it.
            Double3 entry = before.Entry.Position;
            Double3 off = 5e9 * Double3.Cross(entry, Double3.UnitZ).Normalized();
            const double planetMu = 1e17;
            var bodies = new[]
            {
                Circular("Planet", entry + off, Ut, 1e6),
                Circular("Moon", -off, Ut, 1e9, planetMu, parent: 0),
            };
            ClearanceHit hit = ArrivalClearance.FirstHit(before, bodies, S.ArrivalClearanceS, S.ArrivalClearanceMarginFraction);
            Assert.Equal(1, hit.Index);
            Assert.Equal(0, hit.TimeS);

            ArrivalPlan after = ArrivalClearance.AimClear(Mu, Vinf, Dir, Q, R, Ut, bodies, S, out ArrivalClearanceReport report);
            Assert.True(report.IsClear);
            Assert.Equal(1, report.DefaultPlaneBlockerIndex);
            AssertSameAim(before, after);
            Assert.True(MinDistance(after, bodies, 1, S.ArrivalClearanceS) > 0.99 * 1.2e9);
        }

        [Fact]
        public void MoonInsideItsPlanetsSphere_IsCoveredByThePlanet()
        {
            ArrivalPlan before = Default();
            const double planetMu = 3e15;
            var bodies = new[]
            {
                Circular("Giant", before.Entry.Position, Ut, 2.5e9),
                Circular("Moon A", new Double3(2e8, 0, 0), Ut, 2e7, planetMu, parent: 0),
                Circular("Moon B", new Double3(0, -4e8, 1e7), Ut, 5e7, planetMu, parent: 0),
            };
            ClearanceHit hit = ArrivalClearance.FirstHit(before, bodies, S.ArrivalClearanceS, S.ArrivalClearanceMarginFraction);
            Assert.Equal(0, hit.Index);
            ArrivalPlan after = ArrivalClearance.AimClear(Mu, Vinf, Dir, Q, R, Ut, bodies, S, out ArrivalClearanceReport report);
            Assert.True(report.IsClear);
            for (int i = 0; i < bodies.Length; i++)
                Assert.True(MinDistance(after, bodies, i, S.ArrivalClearanceS) > bodies[i].SphereOfInfluenceM, bodies[i].Name);
        }

        [Fact]
        public void NoClearPlane_KeepsTheDefaultAndWarns()
        {
            ArrivalPlan before = Default();
            // A companion whose sphere swallows every possible entry point.
            var bodies = new[] { Circular("Companion", before.Entry.Position, Ut, 2e11) };
            ArrivalPlan after = ArrivalClearance.AimClear(Mu, Vinf, Dir, Q, R, Ut, bodies, S, out ArrivalClearanceReport report);
            Assert.True(report.Checked);
            Assert.False(report.IsClear);
            Assert.Equal(0, report.TurnDeg);
            Assert.Equal(24, report.PlanesTried);
            Assert.Equal(0, report.BlockerIndex);
            Assert.Equal("Companion", report.BlockerName);
            Assert.Equal(0, report.BlockerTimeAfterEntryS);
            Assert.Equal("You arrive inside Companion's sphere of influence.", report.Warning);
            Assert.Equal(before.Entry, after.Entry);
        }

        [Fact]
        public void Warning_SaysWhenThePathEntersLater()
        {
            var r = new ArrivalClearanceReport(true, false, 30, 24, 2, "Jool", 5 * TravelSettings.KspDayS + 3600, 2);
            Assert.Equal("You enter Jool's sphere of influence 5d 1h 0m after you arrive.", r.Warning);
            var unnamed = new ArrivalClearanceReport(true, false, 0, 24, 0, null, 0, 0);
            Assert.Equal("You arrive inside a planet's sphere of influence.", unnamed.Warning);
        }

        [Fact]
        public void Planner_UsesTheDestinationBodies()
        {
            var gp = GalaxyParameters.Default;
            var origin = new GalaxyPosition(new SectorCoord(0, 0, 0), 10, 10, 10);
            GalaxyPosition destPos = origin.Offset(4, 1, -0.5, gp);
            var planner = new TripPlanner(S, gp);
            TripStar bare = new TripStar(TripPlannerTests.DestId, destPos, Mu, 2.6e8, 4e12, 0, 0, "Hjalmar's Star");
            TripPlan p0 = planner.Plan(TravelMode.Jump, TripPlannerTests.OriginId, origin, bare, 1e8);
            Assert.False(p0.Clearance.Checked);

            var bodies = new[] { Circular("Gaia", p0.Arrival!.Entry.Position, p0.ArrivalUt, 3e9) };
            var blocked = new TripStar(TripPlannerTests.DestId, destPos, Mu, 2.6e8, 4e12, 0, 0, "Hjalmar's Star", bodies);
            TripPlan p1 = planner.Plan(TravelMode.Jump, TripPlannerTests.OriginId, origin, blocked, 1e8);
            Assert.True(p1.IsValid);
            Assert.True(p1.Clearance.Checked && p1.Clearance.IsClear);
            Assert.NotEqual(0, p1.Clearance.TurnDeg);
            Assert.Equal(p0.Arrival.IncomingDirection, p1.Arrival!.IncomingDirection);
            Assert.True(Double3.Distance(p0.Arrival.Entry.Position, p1.Arrival.Entry.Position) > 3e9);
            Assert.Empty(p1.Warnings);

            var swallowed = new TripStar(TripPlannerTests.DestId, destPos, Mu, 2.6e8, 4e12, 0, 0, "Hjalmar's Star",
                new[] { Circular("Companion", p0.Arrival.Entry.Position, p0.ArrivalUt, 2e11) });
            TripPlan p2 = planner.Plan(TravelMode.Jump, TripPlannerTests.OriginId, origin, swallowed, 1e8);
            Assert.True(p2.IsValid); // a warning, not a block
            Assert.Contains("You arrive inside Companion's sphere of influence.", p2.Warnings);
        }

        [Fact]
        public void FromSpecs_BuildsTheBodiesWithKspsPeriodConvention()
        {
            Vbid star = TripPlannerTests.DestId;
            KspBodySpec s = Body(star, null, KspBodyRole.Star, "S", 2.6e8, 1.17e18, null, 4e12);
            var o1 = new KspOrbitSpec(1e10, 0.1, 3, 40, 50, 0.5, 1e6);
            var o2 = new KspOrbitSpec(1e11, 0.2, 1, 10, 20, -1, 1e7);
            var om = new KspOrbitSpec(5e8, 0.01, 2, 0, 0, 2, 1e5);
            KspBodySpec p1 = Body(star.Child(0), star, KspBodyRole.Planet, "B0", 6e5, 3.5e12, o1, 8e7);
            KspBodySpec p2 = Body(star.Child(1), star, KspBodyRole.Planet, "B1", 6e6, 3.5e15, o2, 2e9);
            KspBodySpec moon = Body(star.Child(1).Child(0), star.Child(1), KspBodyRole.Moon, "B2", 2e5, 1e11, om, 1e6);
            KspBodySpec orphan = Body(star.Child(5).Child(0), star.Child(5), KspBodyRole.Moon, "B3", 2e5, 1e11, om, 1e6);
            IReadOnlyList<ArrivalBody> bodies = ArrivalBody.FromSpecs(s, new[] { s, p1, p2, moon, orphan });
            Assert.Equal(3, bodies.Count);
            Assert.Equal(new[] { -1, -1, 1 }, bodies.Select(b => b.ParentIndex));
            Assert.Equal(new[] { "B0", "B1", "B2" }, bodies.Select(b => b.Name));
            Assert.Equal(star.Child(1).Child(0), bodies[2].Id);
            Assert.Equal(1.17e18, bodies[0].Orbit.GravitationalParameter);
            Assert.Equal(3.5e15, bodies[2].Orbit.GravitationalParameter);
            Assert.Equal(2e9, bodies[1].SphereOfInfluenceM);
            // The same elements the Browse readout (and KSP) use for that orbit.
            Assert.Equal(BodyOrbit.From(o1, 1.17e18, 2.6e8)!.Elements, bodies[0].Orbit);
            Assert.Equal(BodyOrbit.From(om, 3.5e15, 6e6)!.Elements, bodies[2].Orbit);

            TripStar t = TripStar.FromSpecs(s, new GalaxyPosition(new SectorCoord(0, 0, 0), 1, 1, 1), new[] { s, p1, p2, moon });
            Assert.Equal(3, t.Bodies.Count);
            Assert.Empty(TripStar.FromSpecs(s, new GalaxyPosition(new SectorCoord(0, 0, 0), 1, 1, 1)).Bodies);
        }

        [Fact]
        public void GeneratedSystems_ArriveClear_AndQuickly()
        {
            var gp = GalaxyParameters.Default;
            var stars = new SectorGenerator(0x92678FBC1719A9CBUL, gp);
            var gen = new SystemGenerator(gp);
            var mapper = new KspMapper(ScaleProfile.Stock, PoolLimits.Default);
            var planner = new TripPlanner(S, gp);
            var sector = new SectorCoord(100, -50, 3);
            int n = Math.Min(40, stars.StarCount(sector)), checkedSystems = 0, bodies = 0;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            double planning = 0;
            for (int i = 0; i < n; i++)
            {
                var star = stars.GenerateStar(sector, i);
                MaterializeSpec spec = mapper.Map(gen.Generate(star));
                GalaxyPosition pos = GalaxyPosition.Of(star);
                TripStar dest = TripStar.FromSpecs(spec.Bodies[0], pos, spec.Bodies, 4e12);
                double t0 = watch.Elapsed.TotalMilliseconds;
                TripPlan p = planner.Plan(TravelMode.Jump, TripPlannerTests.OriginId, pos.Offset(3, -1, 0.5, gp), dest, 1e8 + i * 1e6);
                planning += watch.Elapsed.TotalMilliseconds - t0;
                if (!p.IsValid || dest.Bodies.Count == 0) continue;
                checkedSystems++;
                bodies += dest.Bodies.Count;
                Assert.True(p.Clearance.Checked);
                Assert.True(p.Clearance.IsClear, p.Clearance.Warning);
                Assert.Equal(-1, ArrivalClearance.FirstHit(p.Arrival!, dest.Bodies, S.ArrivalClearanceS, S.ArrivalClearanceMarginFraction).Index);
            }
            Assert.True(checkedSystems >= 10, checkedSystems + " systems with bodies");
            Assert.True(planning / n < 100, $"{planning / n:F1} ms per plan for {bodies} bodies in {checkedSystems} systems");
        }

        [Fact]
        public void BadBodyLists_Throw()
        {
            ArrivalPlan plan = Default();
            ArrivalBody a = Circular("A", new Double3(1e10, 0, 0), Ut, 1e8);
            ArrivalBody child = Circular("Child", new Double3(1e7, 0, 0), Ut, 1e5, 1e12, parent: 0);
            Assert.Throws<ArgumentException>(() => ArrivalClearance.FirstHit(plan, new[] { child, a }, 1e6, 0.2));
            Assert.Throws<ArgumentException>(() => ArrivalClearance.FirstHit(plan, new ArrivalBody[] { null! }, 1e6, 0.2));
            Assert.Throws<ArgumentOutOfRangeException>(() => ArrivalClearance.FirstHit(plan, new[] { a }, -1, 0.2));
            Assert.Throws<ArgumentOutOfRangeException>(() => ArrivalClearance.FirstHit(plan, new[] { a }, 1e6, double.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(() => new ArrivalBody("x", -2, a.Orbit, 1e8));
            Assert.Throws<ArgumentOutOfRangeException>(() => new ArrivalBody("x", -1, a.Orbit, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => new ArrivalBody("x", -1, default, 1e8));
            Assert.Throws<ArgumentOutOfRangeException>(() => new TravelSettings(arrivalClearanceS: -1));
            Assert.Throws<ArgumentOutOfRangeException>(() => new TravelSettings(arrivalClearanceMarginFraction: double.PositiveInfinity));
        }

        private static KspBodySpec Body(Vbid id, Vbid? parent, KspBodyRole role, string name, double radius, double mu, KspOrbitSpec? orbit,
            double soi) =>
            new KspBodySpec(id, parent, role, name, null, role != KspBodyRole.Star, radius, mu, 1e4, false, 0, orbit, soi, soi, null,
                new double[8], 0, 0, 0, null);
    }
}
