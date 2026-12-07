using System;
using System.Linq;
using ProceduralGalaxies.Core.Astro;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Orbits;
using ProceduralGalaxies.Core.Tests.Orbits;
using ProceduralGalaxies.Core.Travel;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Travel
{
    public class TripPlannerTests
    {
        internal static readonly Vbid OriginId = new Vbid(0xC0FFEE, new SectorCoord(0, 0, 0), 1);
        internal static readonly Vbid DestId = new Vbid(0xC0FFEE, new SectorCoord(1, 0, 0), 7);
        internal static readonly GalaxyParameters Gp = GalaxyParameters.Default;
        internal static readonly GalaxyPosition Origin = new GalaxyPosition(new SectorCoord(0, 0, 0), 10, 10, 10);

        internal static TripStar Dest(double dxLy, double dyLy = 0, double dzLy = 0, double soi = 4e12, double radius = 2.6e8,
            double inner = 0, double outer = 0) =>
            new TripStar(DestId, Origin.Offset(dxLy, dyLy, dzLy, Gp), OrbitTestUtil.KerbolMu, radius, soi, inner, outer, "Hjalmar's Star");

        private static TripPlanner Planner(TravelSettings? s = null) => new TripPlanner(s ?? TravelSettings.Default, Gp);

        [Fact]
        public void Cruise_DurationIsDistanceOverCruiseSpeed()
        {
            TripPlan p = Planner().Plan(TravelMode.Cruise, OriginId, Origin, Dest(3.754), 1e6);
            Assert.True(p.IsValid, string.Join(" ", p.Issues));
            Assert.Equal(3.754, p.DistanceLy, 9);
            double expected = 3.754 * Units.LightYear / (0.15 * TravelSettings.SpeedOfLight);
            Assert.True(Math.Abs(p.DurationS / expected - 1) < 1e-13);
            Assert.Equal(1e6 + p.DurationS, p.ArrivalUt);
            Assert.Equal(0.15 * TravelSettings.SpeedOfLight, p.CruiseSpeedMps);
            Assert.StartsWith("85y ", TravelFormat.Duration(p.DurationS)); // matches the ui-design §11 example
            Assert.Equal(0, p.DepartureDeltaVMps);
            Assert.Equal(0, p.ArrivalDeltaVMps);
            Assert.Equal(p.ArrivalUt, p.Arrival!.EntryUt);
            Assert.True(Math.Abs(p.Arrival.EntryRadiusM / TravelSettings.Default.EntryRadiusM - 1) < 1e-14);
        }

        [Fact]
        public void DistanceScale_ShortensTravelButNotDisplayedDistance()
        {
            var s = new TravelSettings(interstellarDistanceScale: 0.01);
            TripPlan p = Planner(s).Plan(TravelMode.Cruise, OriginId, Origin, Dest(3.754), 0);
            Assert.Equal(3.754, p.DistanceLy, 9);
            Assert.True(Math.Abs(p.DurationS / (0.01 * 3.754 * Units.LightYear / s.CruiseSpeedMps) - 1) < 1e-13);
        }

        [Fact]
        public void Jump_TakesTheFixedDuration()
        {
            TripPlan p = Planner().Plan(TravelMode.Jump, OriginId, Origin, Dest(300), 5e7);
            Assert.True(p.IsValid);
            Assert.Equal(TravelSettings.KspDayS, p.DurationS);
            Assert.Equal(5e7 + TravelSettings.KspDayS, p.ArrivalUt);
            Assert.True(double.IsNaN(p.CruiseSpeedMps));
            Assert.NotNull(p.Arrival);

            var limited = new TravelSettings(jumpMaxRangeLy: 10);
            Assert.False(Planner(limited).Plan(TravelMode.Jump, OriginId, Origin, Dest(30), 0).IsValid);
            Assert.True(Planner(limited).Plan(TravelMode.Cruise, OriginId, Origin, Dest(30), 0).IsValid);
        }

        [Fact]
        public void ArrivalIsAimedAlongTheTravelDirectionAcrossSectors()
        {
            // 60 ly along +x crosses into the next sector; plus some y and z.
            TripPlan p = Planner().Plan(TravelMode.Jump, OriginId, Origin, Dest(60, -20, 5), 0);
            // The galactic travel direction, in the destination system's own frame (P5 sky frame).
            Double3 dir = Core.Sky.SkyFrame.GalacticToSystem(new Double3(60, -20, 5).Normalized(), Core.Sky.SkyFrame.ForSystem(DestId));
            ArrivalPlan a = p.Arrival!;
            Assert.True(Double3.Distance(a.IncomingDirection, dir) < 1e-12);
            // The entry is on the far side: it comes from −dir, so the position points roughly against the travel direction.
            Assert.True(Double3.Dot(a.Entry.Position.Normalized(), dir) < -0.9);
            Assert.Equal(TravelSettings.Default.ArrivalExcessSpeedMps, a.Elements.ExcessVelocity, 3);
            Assert.Equal(TravelSettings.Default.PreferredPeriapsisM, a.PeriapsisRadiusM);
        }

        [Fact]
        public void Periapsis_StaysOutsideTheStarAndInsideThePlanetZone()
        {
            TripPlanner planner = Planner();
            // Planet zone 3e10..2e11: preferred 1.36e10 is raised to the inner planet.
            TripPlan p = planner.Plan(TravelMode.Jump, OriginId, Origin, Dest(5, inner: 3e10, outer: 2e11), 0);
            Assert.Equal(3e10, p.Arrival!.PeriapsisRadiusM);
            Assert.True(Math.Abs(p.Arrival.Elements.PeriapsisRadius / 3e10 - 1) < 1e-10);
            // A huge star: q is at least 10 star radii.
            p = planner.Plan(TravelMode.Jump, OriginId, Origin, Dest(5, radius: 3e9), 0);
            Assert.Equal(3e10, p.Arrival!.PeriapsisRadiusM);
            // A requested periapsis is honoured inside the safe range.
            p = planner.Plan(TravelMode.Jump, OriginId, Origin, Dest(5), 0, requestedPeriapsisM: 7e10);
            Assert.Equal(7e10, p.Arrival!.PeriapsisRadiusM);
            // ...and clamped to half the entry radius beyond it, with a warning.
            p = planner.Plan(TravelMode.Jump, OriginId, Origin, Dest(5), 0, requestedPeriapsisM: 4e11);
            Assert.Equal(0.5 * TravelSettings.Default.EntryRadiusM, p.Arrival!.PeriapsisRadiusM);
            Assert.NotEmpty(p.Warnings);
            // A star too large for the entry radius blocks the trip.
            p = planner.Plan(TravelMode.Jump, OriginId, Origin, Dest(5, radius: 3e10), 0);
            Assert.False(p.IsValid);
        }

        [Fact]
        public void Limits_UtBudgetAndSoiAreEnforced()
        {
            TripPlanner planner = Planner();
            // 30 000 ly at 0.15 c is about 6e12 s: over the per-trip budget and the UT ceiling.
            TripPlan far = planner.Plan(TravelMode.Cruise, OriginId, Origin, Dest(30_000), 0);
            Assert.False(far.IsValid);
            Assert.Contains(far.Issues, i => i.StartsWith("The trip would skip", StringComparison.Ordinal));
            Assert.Contains(far.Issues, i => i.StartsWith("Arrival would be at", StringComparison.Ordinal));

            // Short trip, but departing just below the UT ceiling.
            TripPlan late = planner.Plan(TravelMode.Cruise, OriginId, Origin, Dest(1), 9.999e11);
            Assert.False(late.IsValid);
            Assert.Single(late.Issues);

            // Entry radius outside the target SOI (with margin): the SOI 5 % larger than the entry radius, less 10 %.
            TripPlan tiny = planner.Plan(TravelMode.Jump, OriginId, Origin, Dest(1, soi: 1.05 * TravelSettings.Default.EntryRadiusM), 0);
            Assert.False(tiny.IsValid);
            Assert.Contains(tiny.Issues, i => i.Contains("sphere of influence"));

            // Root star (infinite SOI) as destination is fine.
            Assert.True(planner.Plan(TravelMode.Jump, OriginId, Origin, Dest(1, soi: double.PositiveInfinity), 0).IsValid);

            // Arriving inside the planet zone is only a warning.
            TripPlan inside = planner.Plan(TravelMode.Jump, OriginId, Origin, Dest(1, inner: 5e9, outer: 1e12), 0);
            Assert.True(inside.IsValid);
            Assert.Contains(inside.Warnings, w => w.Contains("outermost planet"));
        }

        [Fact]
        public void SameSystemOrPositionIsRejected()
        {
            TripPlanner planner = Planner();
            Assert.False(planner.Plan(TravelMode.Jump, DestId, Origin, Dest(3), 0).IsValid);
            TripPlan p = planner.Plan(TravelMode.Jump, OriginId, Origin, Dest(0), 0);
            Assert.False(p.IsValid);
            Assert.Null(p.Arrival);
            Assert.False(planner.Plan(TravelMode.Jump, OriginId, Origin, Dest(3), double.NaN).IsValid);
        }

        [Fact]
        public void TripStar_FromSpecs_TakesThePlanetZone()
        {
            KspBodySpec star = Body(DestId, null, KspBodyRole.Star, 2.6e8, 1.17e18, null, 4e12);
            KspBodySpec p1 = Body(DestId.Child(0), DestId, KspBodyRole.Planet, 6e5, 3.5e12, new KspOrbitSpec(1e10, 0.1, 0, 0, 0, 0, 1e6), 8e7);
            KspBodySpec p2 = Body(DestId.Child(1), DestId, KspBodyRole.Planet, 6e5, 3.5e12, new KspOrbitSpec(1e11, 0.2, 0, 0, 0, 0, 1e7), 8e8);
            KspBodySpec moon = Body(DestId.Child(1).Child(0), DestId.Child(1), KspBodyRole.Moon, 2e5, 1e11, new KspOrbitSpec(5e12, 0, 0, 0, 0, 0, 1e5), 1e6);
            TripStar t = TripStar.FromSpecs(star, Origin, new[] { star, p1, p2, moon });
            Assert.Equal(9e9, t.PlanetZoneInnerM, 0);
            Assert.Equal(1.2e11, t.PlanetZoneOuterM, 0);
            Assert.Equal(4e12, t.SphereOfInfluenceM);
            Assert.Equal("S", t.Name);
            TripStar root = TripStar.FromSpecs(star, Origin, null, double.PositiveInfinity);
            Assert.False(root.HasPlanetZone);
            Assert.True(double.IsPositiveInfinity(root.SphereOfInfluenceM));
        }

        private static KspBodySpec Body(Vbid id, Vbid? parent, KspBodyRole role, double radius, double mu, KspOrbitSpec? orbit, double soi) =>
            new KspBodySpec(id, parent, role, role == KspBodyRole.Star ? "S" : "B", null, role != KspBodyRole.Star, radius, mu, 1e4, false, 0,
                orbit, soi, soi, null, new double[8], 0, 0, 0, null);
    }
}
