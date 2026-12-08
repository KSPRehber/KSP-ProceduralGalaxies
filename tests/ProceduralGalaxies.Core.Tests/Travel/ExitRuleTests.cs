using System;
using System.Linq;
using ProceduralGalaxies.Core.Astro;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Orbits;
using ProceduralGalaxies.Core.Tests.Orbits;
using ProceduralGalaxies.Core.Travel;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Travel
{
    /// <summary>O9: a cruise may begin on any escape orbit from the star; the coast to the exit radius is added to the trip.</summary>
    public class ExitRuleTests
    {
        private const double Mu = OrbitTestUtil.KerbolMu;
        private static readonly TravelSettings RuleOn = TravelSettings.Default;
        private static readonly TravelSettings RuleOff = new TravelSettings(cruiseFromEscapeOrbit: false);
        private static readonly GalaxyParameters Gp = GalaxyParameters.Default;
        private static readonly GalaxyPosition Origin = new GalaxyPosition(new SectorCoord(0, 0, 0), 10, 10, 10);

        private static TravelGateInput Cruise(double distanceM, bool escaping, double timeToExitS) => new TravelGateInput
        {
            Mode = TravelMode.Cruise,
            HasDestination = true,
            CurrentStarName = "Kerbol",
            OrbitsCurrentStar = true,
            DistanceFromStarM = distanceM,
            IsEscaping = escaping,
            TimeToExitS = timeToExitS,
        };

        private static TravelCheck Row(TravelGateResult r) => r.Checks.Single(c => c.Id == TravelCheckId.BeyondExitRadius);

        /// <summary>The escape hyperbola from Kerbin's orbit radius with excess speed v∞, at periapsis.</summary>
        private static ExitStatus EscapeFromKerbinOrbit(double vInf)
        {
            double r = OrbitTestUtil.KerbinSma;
            double v = Math.Sqrt(vInf * vInf + 2 * Mu / r);
            return ExitDetector.Evaluate(new Double3(r, 0, 0), new Double3(0, v, 0), Mu, 1e6, RuleOn);
        }

        [Fact]
        public void EscapeOrbitInsideTheExitRadius_PassesWithTheCoast()
        {
            TravelGateResult r = TravelGate.Evaluate(Cruise(2e10, true, 1.8e8), RuleOn);
            Assert.True(r.CanTravel, string.Join(" ", r.BlockingReasons));
            TravelCheck row = Row(r);
            Assert.True(row.Passed);
            Assert.Equal("On an escape orbit or beyond the exit radius", row.Label);
            Assert.Equal("On an escape orbit, 20.0000 Gm from Kerbol. Reaching the exit radius takes " + TravelFormat.Duration(1.8e8) +
                         ", added to the travel time.", row.Detail);
            Assert.Null(row.FixLabel);
            Assert.Equal(1.8e8, r.ExitCoastS);
        }

        [Fact]
        public void EscapeOrbit_WithTheRuleOff_StillNeedsTheExitRadius()
        {
            TravelGateResult r = TravelGate.Evaluate(Cruise(2e10, true, 1.8e8), RuleOff);
            Assert.False(r.CanTravel);
            Assert.Equal("Beyond the exit radius", Row(r).Label);
            Assert.Equal("20.0000 Gm from Kerbol; the exit radius is 1,000.0000 Gm.", Row(r).Detail);
            Assert.True(double.IsNaN(r.ExitCoastS));
            Assert.Equal(TravelGate.WarpToExitLabel, Row(r).FixLabel); // it crosses the exit radius later: warp there
        }

        [Fact]
        public void ClosedOrbitInside_IsBlocked_EvenWhenItReachesTheExitRadiusLater()
        {
            // A long ellipse with apoapsis beyond R_exit: it will cross, but it is not an escape orbit.
            double q = 1e10, a = (q + 2e12) / 2;
            double vp = Math.Sqrt(Mu * (2 / q - 1 / a));
            ExitStatus s = ExitDetector.Evaluate(new Double3(q, 0, 0), new Double3(0, vp, 0), Mu, 0, RuleOn);
            Assert.Equal(ExitState.WillExit, s.State);
            Assert.False(s.IsEscaping);
            Assert.True(double.IsNaN(ExitDetector.CruiseCoastS(s, RuleOn)));

            TravelGateInput input = Cruise(0, false, double.NaN);
            input.ApplyExitStatus(s);
            TravelGateResult r = TravelGate.Evaluate(input, RuleOn);
            Assert.False(Row(r).Passed);
            Assert.Equal("10.0000 Gm from Kerbol; the exit radius is 1,000.0000 Gm.", Row(r).Detail);
            Assert.Equal("On an escape orbit or beyond the exit radius", Row(r).Label);
            Assert.Equal(TravelGate.WarpToExitLabel, Row(r).FixLabel);

            // An orbit that never reaches the exit radius has nothing to warp to.
            TravelGateResult bound = TravelGate.Evaluate(Cruise(2e10, false, double.PositiveInfinity), RuleOn);
            Assert.False(Row(bound).Passed);
            Assert.Null(Row(bound).FixLabel);
        }

        [Fact]
        public void BeyondTheExitRadius_PassesWithNoCoast_WhateverTheOrbit()
        {
            foreach (TravelSettings s in new[] { RuleOn, RuleOff })
            foreach (bool escaping in new[] { true, false })
            {
                TravelGateResult r = TravelGate.Evaluate(Cruise(1.2e12, escaping, escaping ? 0 : double.NaN), s);
                Assert.True(Row(r).Passed);
                Assert.Equal(0, r.ExitCoastS);
                Assert.Equal("1,200.0000 Gm from Kerbol, beyond the exit radius.", Row(r).Detail);
            }
        }

        [Fact]
        public void EscapeOrbitWithAnUnknownCrossingTime_IsBlocked()
        {
            foreach (double t in new[] { double.NaN, double.PositiveInfinity, -5.0 })
            {
                TravelGateResult r = TravelGate.Evaluate(Cruise(2e10, true, t), RuleOn);
                Assert.False(Row(r).Passed);
                Assert.Equal("On an escape orbit, but the time to reach the exit radius is not known.", Row(r).Detail);
                Assert.True(double.IsNaN(r.ExitCoastS));
            }
        }

        [Fact]
        public void NotOrbitingTheStar_IsBlockedWithEitherRule()
        {
            TravelGateInput input = Cruise(2e10, true, 1e8);
            input.OrbitsCurrentStar = false;
            input.ReferenceBodyName = "Kerbin";
            TravelGateResult r = TravelGate.Evaluate(input, RuleOn);
            Assert.False(Row(r).Passed);
            Assert.StartsWith("Leave Kerbin's sphere of influence first", Row(r).Detail);
            Assert.True(double.IsNaN(r.ExitCoastS));
        }

        [Fact]
        public void Signature_FlipsWithTheEscapeOnlyWhenTheRuleIsOn()
        {
            int bound = TravelGate.Evaluate(Cruise(2e10, false, double.NaN), RuleOn).Signature;
            int escaping = TravelGate.Evaluate(Cruise(2e10, true, 1e8), RuleOn).Signature;
            int escapingLater = TravelGate.Evaluate(Cruise(3e10, true, 9e7), RuleOn).Signature;
            Assert.NotEqual(bound, escaping);
            Assert.Equal(escaping, escapingLater);
            Assert.Equal(TravelGate.Evaluate(Cruise(2e10, false, double.NaN), RuleOff).Signature,
                TravelGate.Evaluate(Cruise(2e10, true, 1e8), RuleOff).Signature);
            // The jump has no such row: the escape changes nothing.
            TravelGateInput jump = Cruise(2e10, false, double.NaN);
            jump.Mode = TravelMode.Jump;
            int j1 = TravelGate.Evaluate(jump, RuleOn).Signature;
            jump.IsEscaping = true;
            Assert.Equal(j1, TravelGate.Evaluate(jump, RuleOn).Signature);
            Assert.Equal(0, TravelGate.Evaluate(jump, RuleOn).ExitCoastS);
        }

        [Theory]
        [InlineData(5_000, 15, 25)]
        [InlineData(1_000, 35, 50)]
        public void EscapeFromKerbinsOrbit_CoastsForDecades(double vInf, double minYears, double maxYears)
        {
            // The plan's table: 19-43 KSP years out to 1e12 m for v∞ 5-1 km/s.
            ExitStatus s = EscapeFromKerbinOrbit(vInf);
            Assert.True(s.IsEscaping);
            double coast = ExitDetector.CruiseCoastS(s, RuleOn);
            Assert.Equal(s.TimeToExitS, coast);
            Assert.InRange(coast / TravelSettings.KspYearS, minYears, maxYears);

            TravelGateInput input = Cruise(0, false, double.NaN);
            input.ApplyExitStatus(s);
            TravelGateResult r = TravelGate.Evaluate(input, RuleOn);
            Assert.True(r.CanTravel, string.Join(" ", r.BlockingReasons));
            Assert.Equal(coast, r.ExitCoastS);
        }

        [Fact]
        public void BarelyEscaping_Counts()
        {
            // Just above the escape speed (exactly √(2μ/r) rounds either way in floating point).
            double r = OrbitTestUtil.KerbinSma;
            ExitStatus s = ExitDetector.Evaluate(new Double3(r, 0, 0), new Double3(0, Math.Sqrt(2 * Mu / r) * (1 + 1e-12), 0), Mu, 0, RuleOn);
            Assert.True(s.IsEscaping);
            double coast = ExitDetector.CruiseCoastS(s, RuleOn);
            Assert.True(coast > 0 && !double.IsInfinity(coast));
            Assert.True(double.IsNaN(ExitDetector.CruiseCoastS(s, RuleOff)));
        }

        [Fact]
        public void InboundEscapeOrbit_CoastsThroughPeriapsisFirst()
        {
            // Falling in on a hyperbola inside R_exit: still an escape orbit; the coast includes the periapsis pass.
            var pos = new Double3(5e11, 1e11, 0);
            var vel = new Double3(-8_000, 0, 200);
            ExitStatus s = ExitDetector.Evaluate(pos, vel, Mu, 0, RuleOn);
            Assert.True(s.IsEscaping);
            Assert.True(s.RadialSpeedMps < 0);
            double coast = ExitDetector.CruiseCoastS(s, RuleOn);
            StateVector at = UniversalPropagator.Propagate(new StateVector(pos, vel), Mu, coast);
            Assert.True(Math.Abs(at.Position.Length / RuleOn.ExitRadiusM - 1) < 1e-9);
            Assert.True(Double3.Dot(at.Position, at.Velocity) > 0);
        }

        // ------------------------------------------------------------------ the planner

        private static TripStar Dest(double dxLy) =>
            new TripStar(TripPlannerTests.DestId, Origin.Offset(dxLy, 0, 0, Gp), Mu, 2.6e8, 4e12, 0, 0, "Hjalmar's Star");

        [Fact]
        public void Cruise_AddsTheCoastToTheDurationAndTheArrival()
        {
            var planner = new TripPlanner(RuleOn, Gp);
            TripPlan without = planner.Plan(TravelMode.Cruise, TripPlannerTests.OriginId, Origin, Dest(3.754), 1e6);
            TripPlan with = planner.Plan(TravelMode.Cruise, TripPlannerTests.OriginId, Origin, Dest(3.754), 1e6, exitCoastS: 1.8e8);
            Assert.True(with.IsValid, string.Join(" ", with.Issues));
            Assert.Equal(0, without.ExitCoastS);
            Assert.Equal(without.DurationS, without.InterstellarDurationS);
            Assert.Equal(1.8e8, with.ExitCoastS);
            Assert.Equal(without.InterstellarDurationS, with.InterstellarDurationS);
            Assert.Equal(1.8e8 + without.DurationS, with.DurationS);
            Assert.Equal(1e6 + with.DurationS, with.ArrivalUt);
            Assert.Equal(with.ArrivalUt, with.Arrival!.EntryUt);
            Assert.Equal(3.754 * Units.LightYear / RuleOn.CruiseSpeedMps, with.InterstellarDurationS, 6);
        }

        [Fact]
        public void Jump_IgnoresTheCoast()
        {
            var planner = new TripPlanner(RuleOn, Gp);
            foreach (double coast in new[] { 0, 1.8e8, double.NaN, double.PositiveInfinity })
            {
                TripPlan p = planner.Plan(TravelMode.Jump, TripPlannerTests.OriginId, Origin, Dest(3.754), 1e6, exitCoastS: coast);
                Assert.True(p.IsValid);
                Assert.Equal(0, p.ExitCoastS);
                Assert.Equal(TravelSettings.KspDayS, p.DurationS);
            }
        }

        [Fact]
        public void Cruise_WithoutAKnownCoast_IsBlocked()
        {
            var planner = new TripPlanner(RuleOn, Gp);
            TripPlan nan = planner.Plan(TravelMode.Cruise, TripPlannerTests.OriginId, Origin, Dest(3.754), 1e6, exitCoastS: double.NaN);
            Assert.False(nan.IsValid);
            Assert.Contains("The time to reach the exit radius is not known.", nan.Issues);
            Assert.Equal(0, nan.ExitCoastS);
            TripPlan never = planner.Plan(TravelMode.Cruise, TripPlannerTests.OriginId, Origin, Dest(3.754), 1e6,
                exitCoastS: double.PositiveInfinity);
            Assert.Contains("The vessel's orbit never reaches the exit radius.", never.Issues);
            Assert.False(planner.Plan(TravelMode.Cruise, TripPlannerTests.OriginId, Origin, Dest(3.754), 1e6, exitCoastS: -1).IsValid);
        }

        [Fact]
        public void TheCoast_CountsAgainstTheTripAndUtLimits()
        {
            // 3.754 ly at 0.15 c is about 7.9e8 s: under a 1e9 s trip limit alone, over it with a 3e8 s coast.
            var s = new TravelSettings(maxTripDurationS: 1e9);
            var planner = new TripPlanner(s, Gp);
            Assert.True(planner.Plan(TravelMode.Cruise, TripPlannerTests.OriginId, Origin, Dest(3.754), 0).IsValid);
            TripPlan over = planner.Plan(TravelMode.Cruise, TripPlannerTests.OriginId, Origin, Dest(3.754), 0, exitCoastS: 3e8);
            Assert.False(over.IsValid);
            Assert.Contains(over.Issues, i => i.StartsWith("The trip would skip", StringComparison.Ordinal));

            // The UT ceiling: departing at 9.99e11 s, the coast alone crosses 1e12 s.
            TripPlan late = new TripPlanner(RuleOn, Gp).Plan(TravelMode.Cruise, TripPlannerTests.OriginId, Origin, Dest(0.001), 9.99e11,
                exitCoastS: 2e9);
            Assert.Contains(late.Issues, i => i.StartsWith("Arrival would be at", StringComparison.Ordinal));
            Assert.True(new TripPlanner(RuleOn, Gp).Plan(TravelMode.Cruise, TripPlannerTests.OriginId, Origin, Dest(0.001), 9.99e11,
                exitCoastS: 2e8).IsValid);
        }

        [Fact]
        public void VeryLongTrips_AreRefusedAtTheDefaultLimit()
        {
            // The default limit is 1e10 s (about 1 090 KSP years, O8): about 47.5 ly at 0.15 c.
            var planner = new TripPlanner(RuleOn, Gp);
            double limitLy = RuleOn.MaxTripDurationS * RuleOn.CruiseSpeedMps / Units.LightYear;
            Assert.True(planner.Plan(TravelMode.Cruise, TripPlannerTests.OriginId, Origin, Dest(0.99 * limitLy), 0).IsValid);
            TripPlan p = planner.Plan(TravelMode.Cruise, TripPlannerTests.OriginId, Origin, Dest(1.01 * limitLy), 0);
            Assert.False(p.IsValid);
            Assert.Equal("The trip would skip " + TravelFormat.Duration(p.DurationS) + "; the limit is " +
                         TravelFormat.Duration(RuleOn.MaxTripDurationS) + ".", p.Issues.Single());
            // Exactly at the limit with the coast making up the rest is still allowed.
            TripPlan edge = planner.Plan(TravelMode.Cruise, TripPlannerTests.OriginId, Origin, Dest(0.5 * limitLy), 0,
                exitCoastS: RuleOn.MaxTripDurationS - planner.DurationFor(TravelMode.Cruise, 0.5 * limitLy));
            Assert.True(Math.Abs(edge.DurationS / RuleOn.MaxTripDurationS - 1) < 1e-15);
            Assert.Equal(edge.DurationS <= RuleOn.MaxTripDurationS, edge.IsValid);
        }
    }
}
