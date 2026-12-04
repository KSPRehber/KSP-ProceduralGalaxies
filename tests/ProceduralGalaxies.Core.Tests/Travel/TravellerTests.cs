using System;
using System.Globalization;
using System.Threading;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Orbits;
using ProceduralGalaxies.Core.Tests.Orbits;
using ProceduralGalaxies.Core.Travel;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Travel
{
    public class TravellerTests
    {
        private static Traveller Sample(TravelMode mode = TravelMode.Cruise)
        {
            var origin = new GalaxyPosition(new SectorCoord(0, 0, 0), 10, 10, 10);
            var dest = new TripStar(TripPlannerTests.DestId, origin.Offset(3.754, 0.1, -0.2, GalaxyParameters.Default), OrbitTestUtil.KerbolMu,
                2.6e8, 4e12);
            TripPlan plan = new TripPlanner(TravelSettings.Default, GalaxyParameters.Default).Plan(mode, TripPlannerTests.OriginId, origin, dest, 1234.5678);
            return Traveller.Start("0f8fad5bd9cb469fa165708167b0d7b0", plan);
        }

        [Fact]
        public void Start_CopiesThePlan()
        {
            Traveller t = Sample();
            Assert.Equal(TravelPhase.Departing, t.Phase);
            Assert.Equal(TripPlannerTests.OriginId, t.Origin);
            Assert.Equal(TripPlannerTests.DestId, t.Destination);
            Assert.Equal(1234.5678, t.DepartureUt);
            Assert.True(t.DurationS > 7e8);
            Assert.Equal(TravelPhase.Cruising, t.TransitPhase);
        }

        [Fact]
        public void Phases_FollowTheLifecycle()
        {
            Traveller t = Sample();
            Assert.False(t.CanMoveTo(TravelPhase.Jumping));
            Assert.False(t.CanMoveTo(TravelPhase.Arriving));
            Assert.Throws<InvalidOperationException>(() => t.MoveTo(TravelPhase.Arrived));
            t = t.MoveTo(TravelPhase.Cruising).MoveTo(TravelPhase.Arriving).MoveTo(TravelPhase.Arrived);
            Assert.True(t.IsTerminal);
            Assert.False(t.CanMoveTo(TravelPhase.Aborted));

            Traveller j = Sample(TravelMode.Jump);
            Assert.True(j.CanMoveTo(TravelPhase.Jumping));
            Assert.False(j.CanMoveTo(TravelPhase.Cruising));
            Assert.Equal(TravelPhase.Aborted, j.MoveTo(TravelPhase.Jumping).MoveTo(TravelPhase.Aborted).Phase);
            Assert.Equal(TravelPhase.Aborted, Sample().MoveTo(TravelPhase.Aborted).Phase);
        }

        [Fact]
        public void Progress_IsClampedAndLinear()
        {
            Traveller t = Sample();
            Assert.Equal(0, t.Progress(0));
            Assert.Equal(0.5, t.Progress(t.DepartureUt + t.DurationS / 2), 12);
            Assert.Equal(1, t.Progress(t.ArrivalUt + 1e6));
            Assert.Equal(t.DurationS, t.RemainingS(0));
            Assert.Equal(0, t.RemainingS(t.ArrivalUt + 5));
            Assert.Equal(t.DurationS, t.ElapsedS(1e12));

            var zero = new Traveller("p", TripPlannerTests.OriginId, TripPlannerTests.DestId, TravelMode.Jump, TravelPhase.Jumping, 10, 10, 1,
                default);
            Assert.Equal(0, zero.Progress(9));
            Assert.Equal(1, zero.Progress(10));
        }

        [Fact]
        public void ConfigText_RoundTripsBitExactUnderAnyCulture()
        {
            CultureInfo saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                var odd = new StateVector(new Double3(0.1 + 0.2, -0.0, double.Epsilon), new Double3(-1e308, 5e-324, Math.PI));
                var t = new Traveller("pid-1", TripPlannerTests.OriginId, TripPlannerTests.DestId, TravelMode.Cruise, TravelPhase.Cruising,
                    1.0 / 3.0, 2e11 + 1.0 / 7.0, 3.754, odd);
                string text = t.ToConfigText();
                Assert.Contains("departureUT = 0x", text);
                Traveller back = Traveller.FromConfigText(text);
                Assert.Equal(t.VesselPid, back.VesselPid);
                Assert.Equal(t.Origin, back.Origin);
                Assert.Equal(t.Destination, back.Destination);
                Assert.Equal(t.Mode, back.Mode);
                Assert.Equal(t.Phase, back.Phase);
                AssertBits(t.DepartureUt, back.DepartureUt);
                AssertBits(t.ArrivalUt, back.ArrivalUt);
                AssertBits(t.DistanceLy, back.DistanceLy);
                AssertBits(odd.Position.X, back.EntryState.Position.X);
                AssertBits(odd.Position.Y, back.EntryState.Position.Y);
                AssertBits(odd.Position.Z, back.EntryState.Position.Z);
                AssertBits(odd.Velocity.X, back.EntryState.Velocity.X);
                AssertBits(odd.Velocity.Y, back.EntryState.Velocity.Y);
                AssertBits(odd.Velocity.Z, back.EntryState.Velocity.Z);
                Assert.Equal(text, back.ToConfigText());
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }

        [Fact]
        public void ConfigText_ToleratesCommentsAndUnknownKeys()
        {
            string text = "// traveller\n\n" + Sample().ToConfigText().Replace("\n", "\r\n") + "futureKey = 42\n";
            Assert.True(Traveller.TryFromConfigText(text, out Traveller? t, out string error), error);
            Assert.Equal(TravelPhase.Departing, t!.Phase);
        }

        [Theory]
        [InlineData("version = 2", "version = 3")]
        [InlineData("phase = Departing", "phase = 0")]
        [InlineData("phase = Departing", "phase = Jumping")]
        [InlineData("mode = Cruise", "mode = cruise")]
        [InlineData("vesselPid = 0f8fad5bd9cb469fa165708167b0d7b0\n", "")]
        [InlineData("origin = G", "origin = g")]
        [InlineData("arrivalUT = 0x", "arrivalUT = zz")]
        [InlineData("version = 2", "version = 2\nversion = 2")]
        [InlineData("version = 2", "version 2")]
        public void ConfigText_RejectsBadInput(string find, string replace)
        {
            string text = Sample().ToConfigText();
            Assert.Contains(find, text);
            text = text.Replace(find, replace);
            Assert.False(Traveller.TryFromConfigText(text, out Traveller? t, out string error));
            Assert.Null(t);
            Assert.NotEmpty(error);
        }

        [Fact]
        public void Start_RejectsInvalidPlans()
        {
            var origin = new GalaxyPosition(new SectorCoord(0, 0, 0), 10, 10, 10);
            var dest = new TripStar(TripPlannerTests.DestId, origin.Offset(30_000, 0, 0, GalaxyParameters.Default), OrbitTestUtil.KerbolMu, 2.6e8, 4e12);
            TripPlan plan = new TripPlanner(TravelSettings.Default, GalaxyParameters.Default).Plan(TravelMode.Cruise, TripPlannerTests.OriginId, origin, dest, 0);
            Assert.Throws<ArgumentException>(() => Traveller.Start("pid", plan));
            Assert.Throws<ArgumentException>(() => Traveller.Start("", ValidPlan()));
            Assert.Throws<ArgumentException>(() => Traveller.Start("a=b", ValidPlan()));
        }

        private static TripPlan ValidPlan()
        {
            var origin = new GalaxyPosition(new SectorCoord(0, 0, 0), 10, 10, 10);
            var dest = new TripStar(TripPlannerTests.DestId, origin.Offset(3, 0, 0, GalaxyParameters.Default), OrbitTestUtil.KerbolMu, 2.6e8, 4e12);
            return new TripPlanner(TravelSettings.Default, GalaxyParameters.Default).Plan(TravelMode.Jump, TripPlannerTests.OriginId, origin, dest, 0);
        }

        private static void AssertBits(double expected, double actual) =>
            Assert.Equal(BitConverter.DoubleToInt64Bits(expected), BitConverter.DoubleToInt64Bits(actual));
    }
}
