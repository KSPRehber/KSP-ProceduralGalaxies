using System;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Orbits;
using ProceduralGalaxies.Core.Tests.Orbits;
using ProceduralGalaxies.Core.Travel;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Travel
{
    /// <summary>P4 step 6, "Arrive at a planet": the arrival aimed so its periapsis meets a planet as a flyby.</summary>
    public class ArrivalTargetingTests
    {
        private const double MuS = OrbitTestUtil.KerbolMu, MuP = OrbitTestUtil.KerbinMu, RadiusP = 600_000, SoiP = 84_159_286;
        private const double Entry = 2e11, Altitude = 100_000;

        private static ArrivalBody Planet(double sma, double ecc = 0, double inc = 0, double lan = 0, double argPe = 0, double m0 = 0) =>
            new ArrivalBody("Kerbinish", -1, KeplerElements.FromSemiMajorAxis(sma, ecc, inc, lan, argPe, m0, 0, MuS), SoiP);

        /// <summary>Closest approach between the vessel's hyperbola and the planet near the star periapsis, by sampling (planet gravity ignored).</summary>
        private static double ClosestApproach(TargetedArrival t, ArrivalBody p, out double relSpeed)
        {
            double best = double.MaxValue;
            relSpeed = 0;
            double t0 = t.MeetUt;
            for (int i = -4000; i <= 4000; i++)
            {
                double ut = t0 + i * 10.0;
                StateVector v = t.Plan.Elements.StateAt(ut), pl = p.Orbit.StateAt(ut);
                double d = (v.Position - pl.Position).Length;
                if (d < best)
                {
                    best = d;
                    relSpeed = (v.Velocity - pl.Velocity).Length;
                }
            }
            return best;
        }

        [Theory]
        [InlineData(1, 0.2, 0.1)]
        [InlineData(-0.3, 0.9, -0.4)]
        [InlineData(0.6, -0.7, 0.5)]
        [InlineData(-0.8, -0.2, -0.9)]
        public void MeetsAKerbinLikePlanet_AsAFlyby(double x, double y, double z)
        {
            ArrivalBody p = Planet(OrbitTestUtil.KerbinSma, m0: 1.0);
            TargetedArrival t = ArrivalTargeting.Aim(MuS, new Double3(x, y, z), p, MuP, RadiusP, Altitude, Entry, 5e6, 5_000, 500, out string? why)!;
            Assert.True(t != null, why);
            Assert.InRange(t!.DelayS, 0, p.Orbit.Period);
            Assert.Equal(5e6 + t.DelayS, t.Plan.EntryUt, 3);
            Assert.True(Math.Abs(t.Plan.EntryRadiusM / Entry - 1) < 1e-9);
            double closest = ClosestApproach(t, p, out double vrel);
            Assert.True(closest < SoiP, "closest " + closest + " m");
            Assert.InRange(closest / t.ImpactParameterM, 0.9, 1.1);
            Assert.InRange(vrel / t.RelativeSpeedMps, 0.99, 1.01);
            Assert.InRange(t.ImpactParameterM, RadiusP + Altitude, SoiP);
            Assert.True(t.CaptureDeltaVMps(MuP) > 0);
        }

        [Fact]
        public void EccentricInclinedPlanet_IsMetToo()
        {
            ArrivalBody p = Planet(2e10, ecc: 0.2, inc: 0.3, lan: 1.0, argPe: 2.0, m0: 0.5);
            TargetedArrival t = ArrivalTargeting.Aim(MuS, new Double3(0.2, -1, 0.3), p, MuP, RadiusP, Altitude, Entry, 0, 5_000, 500, out string? why)!;
            Assert.True(t != null, why);
            double closest = ClosestApproach(t, p, out _);
            Assert.True(closest < SoiP, "closest " + closest + " m");
            Assert.InRange(closest / t.ImpactParameterM, 0.8, 1.2);
        }

        [Theory]
        [InlineData(0.5, 0, 0.8660254037844386)]   // 60 degrees out of the planet's plane
        [InlineData(0.05, 0.02, 1)]                 // nearly down the pole
        [InlineData(0, 0, 1)]                       // straight down the pole
        public void SteepDirection_MeetsOnTheWayIn_AtTheUsualSpeed(double x, double y, double z)
        {
            ArrivalBody p = Planet(OrbitTestUtil.KerbinSma, m0: 0.7);
            TargetedArrival t = ArrivalTargeting.Aim(MuS, new Double3(x, y, z), p, MuP, RadiusP, Altitude, Entry, 0, 5_000, 500, out string? why, 2.6e9)!;
            Assert.True(t != null, why);
            Assert.Equal(5_000, t!.Plan.ExcessSpeedMps, 6);
            Assert.True(t.MeetsBeforePeriapsis);
            Assert.True(t.Plan.PeriapsisRadiusM >= 2.6e9 && t.Plan.PeriapsisRadiusM < OrbitTestUtil.KerbinSma);
            double closest = ClosestApproach(t, p, out double vrel);
            Assert.True(closest < SoiP, "closest " + closest + " m");
            Assert.InRange(closest / t.ImpactParameterM, 0.9, 1.1);
            Assert.InRange(vrel / t.RelativeSpeedMps, 0.99, 1.01);
        }

        [Fact]
        public void PlanetInsideTheSafeDistance_IsRefusedWithTheReason()
        {
            // As L's planet b: 870 000 km from a star of radius 280 000 km, whose arrivals keep 10 star radii away.
            ArrivalBody p = Planet(8.7e8, m0: 0.3);
            foreach (var dir in new[] { new Double3(1, 0.2, 0.1), new Double3(0, 0, 1), new Double3(0.3, -0.5, 0.8) })
            {
                Assert.Null(ArrivalTargeting.Aim(MuS, dir, p, MuP, RadiusP, Altitude, Entry, 0, 5_000, 500, out string? why, 2.8e9));
                Assert.Equal("Kerbinish orbits closer to its star than an arrival may pass (2.8000 Gm).", why);
            }
        }

        [Fact]
        public void Planner_CompactSystem_AimsInsideTheUsualDistance_WithAHeatWarning()
        {
            var gp = TripPlannerTests.Gp;
            // L-like: a star of radius 280 000 km whose planet orbits at 870 000 km, inside the usual 10 star radii.
            ArrivalBody planet = new ArrivalBody("Hot", -1, KeplerElements.FromSemiMajorAxis(8.7e8, 0.015, 0.3, 1.0, 0.5, 2.0, 0, MuS), 8e6, null, MuP, RadiusP);
            var star = new TripStar(TripPlannerTests.DestId, TripPlannerTests.Origin.Offset(3.7, 1.2, -0.4, gp), MuS, 2.8e8, 4e12, 5e8, 1e9, "Compact",
                new[] { planet });
            Assert.Equal(5.6e8, TripPlanner.TargetFloorM(star, planet, TravelSettings.Default), 3);
            TripPlan aimed = new TripPlanner(TravelSettings.Default, gp).Plan(TravelMode.Jump, TripPlannerTests.OriginId, TripPlannerTests.Origin, star, 1e6,
                null, 0, new ArrivalTarget(null, "Hot"));
            Assert.True(aimed.IsValid, string.Join("; ", aimed.Issues));
            Assert.True(aimed.Arrival!.PeriapsisRadiusM >= 5.6e8 - 1);
            Assert.Contains(aimed.Warnings, w => w.Contains("where the heat is strong"));
        }

        [Fact]
        public void PeriapsisTooLow_IsRefused()
        {
            // Straight down the pole only works by passing deep inside the planet's orbit; forbid that.
            Assert.Null(ArrivalTargeting.Aim(MuS, new Double3(0, 0, 1), Planet(OrbitTestUtil.KerbinSma), MuP, RadiusP, Altitude, Entry, 0, 5_000, 5_000,
                out string? why, 0.99 * OrbitTestUtil.KerbinSma));
            Assert.Contains("cannot be met from this direction", why);
        }

        [Fact]
        public void Planner_AddsTheDelay_AndRefusesUnknownPlanets()
        {
            var gp = TripPlannerTests.Gp;
            ArrivalBody planet = new ArrivalBody("Kerbinish", -1, KeplerElements.FromSemiMajorAxis(OrbitTestUtil.KerbinSma, 0, 0.05, 0, 0, 2.0, 0, MuS),
                SoiP, null, MuP, RadiusP);
            ArrivalBody moon = new ArrivalBody("Moonish", 0, KeplerElements.FromSemiMajorAxis(1.2e7, 0, 0, 0, 0, 0, 0, MuP), 2.4e6, null, 6.5e10, 2e5);
            var star = new TripStar(TripPlannerTests.DestId, TripPlannerTests.Origin.Offset(3.7, 1.2, -0.4, gp), MuS, 2.6e8, 4e12, 5e9, 1.5e10,
                "Hjalmar's Star", new[] { planet, moon });
            var planner = new TripPlanner(TravelSettings.Default, gp);
            TripPlan plain = planner.Plan(TravelMode.Jump, TripPlannerTests.OriginId, TripPlannerTests.Origin, star, 1e6);
            TripPlan aimed = planner.Plan(TravelMode.Jump, TripPlannerTests.OriginId, TripPlannerTests.Origin, star, 1e6, null, 0,
                new ArrivalTarget(null, "Kerbinish"));
            Assert.True(aimed.IsValid, string.Join("; ", aimed.Issues));
            Assert.NotNull(aimed.Target);
            Assert.Equal(plain.DurationS + aimed.Target!.DelayS, aimed.DurationS, 6);
            Assert.Equal(aimed.ArrivalUt, aimed.Arrival!.EntryUt, 3);
            Assert.Equal(0.5 * RadiusP + RadiusP, aimed.Target.PlanetPeriapsisM, 6);
            Assert.Equal(0.5 * RadiusP, aimed.Target.AltitudeM, 6);
            var steps = TripConfirm.WhatHappens(aimed, TripRoute.Classify(TripPlannerTests.OriginId, TripPlannerTests.DestId,
                new Vbid?[] { TripPlannerTests.DestId }, 0), "V", "Hjalmar's Star", null, 0, 0, false);
            Assert.Contains(steps, l => l.Contains(" is waiting, so Kerbinish is there when the vessel passes.") || aimed.Target.DelayS == 0);
            Assert.Contains(steps, l => l.Contains("on a path that meets Kerbinish ") && l.EndsWith(" passing 300.0 km above it."));
            // The moon goes with its planet: the clearance check does not stop at the planet's own family.
            Assert.DoesNotContain(aimed.Warnings, w => w.Contains("Moonish"));
            TripPlan wrong = planner.Plan(TravelMode.Jump, TripPlannerTests.OriginId, TripPlannerTests.Origin, star, 1e6, null, 0,
                new ArrivalTarget(null, "Moonish"));
            Assert.Contains("Moonish is not a planet of Hjalmar's Star.", wrong.Issues);
        }

        [Fact]
        public void Without_DropsTheBodyAndItsMoons()
        {
            var o = KeplerElements.FromSemiMajorAxis(1e10, 0, 0, 0, 0, 0, 0, MuS);
            var om = KeplerElements.FromSemiMajorAxis(1e7, 0, 0, 0, 0, 0, 0, MuP);
            var list = new[]
            {
                new ArrivalBody("A", -1, o, 1e8), new ArrivalBody("A1", 0, om, 1e6), new ArrivalBody("B", -1, o, 1e8), new ArrivalBody("B1", 2, om, 1e6),
            };
            var rest = ArrivalTargeting.Without(list, 0);
            Assert.Equal(new[] { "B", "B1" }, new[] { rest[0].Name, rest[1].Name });
            Assert.Equal(-1, rest[0].ParentIndex);
            Assert.Equal(0, rest[1].ParentIndex);
        }

        [Fact]
        public void OuterPlanetsAndMoons_AreRefused()
        {
            Assert.Null(ArrivalTargeting.Aim(MuS, new Double3(1, 0, 0), Planet(3e11), MuP, RadiusP, Altitude, Entry, 0, 5_000, 500, out string? why));
            Assert.Contains("beyond the arrival's entry distance", why);
            var moon = new ArrivalBody("Moonish", 0, KeplerElements.FromSemiMajorAxis(1e7, 0, 0, 0, 0, 0, 0, MuP), 1e6);
            Assert.Null(ArrivalTargeting.Aim(MuS, new Double3(1, 0, 0), moon, 1e10, 2e5, 1e4, Entry, 0, 5_000, 500, out why));
            Assert.Equal(ArrivalTargeting.NotAPlanetReason, why);
        }
    }
}
