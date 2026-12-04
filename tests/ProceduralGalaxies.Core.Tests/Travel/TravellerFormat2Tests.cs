using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Orbits;
using ProceduralGalaxies.Core.Sky;
using ProceduralGalaxies.Core.Tests.Orbits;
using ProceduralGalaxies.Core.Travel;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Travel
{
    /// <summary>D4: the traveller record, format 2 (vessel name, trip kind, loaded system at departure).</summary>
    public class TravellerFormat2Tests
    {
        private const string Pid = "0f8fad5bd9cb469fa165708167b0d7b0";
        private static readonly Vbid Home = HomeSystem.Id(0xC0FFEE);
        private static readonly Vbid Loaded = new Vbid(0xC0FFEE, new SectorCoord(0, 0, 0), 3);

        private static TripPlan Plan(Vbid origin, TravelMode mode = TravelMode.Cruise)
        {
            var from = new GalaxyPosition(new SectorCoord(0, 0, 0), 10, 10, 10);
            var dest = new TripStar(TripPlannerTests.DestId, from.Offset(3.754, 0.1, -0.2, GalaxyParameters.Default), OrbitTestUtil.KerbolMu,
                2.6e8, 4e12);
            return new TripPlanner(TravelSettings.Default, GalaxyParameters.Default).Plan(mode, origin, from, dest, 1234.5678, exitCoastS: 5e7);
        }

        private static Traveller Sample(string name = "Kerbal X", Vbid? loaded = null)
        {
            TripRoute route = TripRoute.Classify(Home, TripPlannerTests.DestId, loaded ?? Loaded);
            return Traveller.Start(Pid, name, Plan(Home), route);
        }

        [Fact]
        public void Start_TakesTheNameKindAndLoadedSystem()
        {
            Traveller t = Sample();
            Assert.Equal("Kerbal X", t.VesselName);
            Assert.Equal(TripKind.ParkReskinInsert, t.Kind);
            Assert.Equal(Loaded, t.LoadedAtDeparture);
            Assert.Equal(Home, t.Origin);
            Assert.Equal(TravelPhase.Departing, t.Phase);

            Traveller insert = Traveller.Start(Pid, "Probe", Plan(Home), TripRoute.Classify(Home, TripPlannerTests.DestId, TripPlannerTests.DestId));
            Assert.Equal(TripKind.Insert, insert.Kind);
            Assert.Equal(TripPlannerTests.DestId, insert.LoadedAtDeparture);

            Traveller nothingLoaded = Traveller.Start(Pid, "Probe", Plan(Home), TripRoute.Classify(Home, TripPlannerTests.DestId, null));
            Assert.Null(nothingLoaded.LoadedAtDeparture);
        }

        [Fact]
        public void Start_RejectsRefusedOrForeignRoutes()
        {
            TripPlan plan = Plan(Home);
            Assert.Throws<ArgumentException>(() => Traveller.Start(Pid, "x", plan, TripRoute.Classify(Home, Home, Loaded)));
            // A route for another destination, or from another origin.
            Assert.Throws<ArgumentException>(() => Traveller.Start(Pid, "x", plan, TripRoute.Classify(Home, Loaded, Loaded)));
            Assert.Throws<ArgumentException>(() => Traveller.Start(Pid, "x", plan, TripRoute.Classify(Loaded, TripPlannerTests.DestId, Loaded)));
            Assert.Throws<ArgumentNullException>(() => Traveller.Start(Pid, "x", plan, null!));
        }

        [Fact]
        public void Values_AreInTheD4OrderAndRoundTripBitExactUnderAnyCulture()
        {
            CultureInfo saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("tr-TR");
                Traveller t = Sample("Jeb's = Ship // Ünïcode").MoveTo(TravelPhase.Cruising);
                IReadOnlyList<KeyValuePair<string, string>> values = t.ToValues();
                Assert.Equal(new[]
                {
                    "version", "vesselPid", "vesselName", "origin", "destination", "mode", "phase", "kind", "loadedAtDeparture",
                    "departureUT", "arrivalUT", "distanceLy", "entryPosition", "entryVelocity",
                }, values.Select(kv => kv.Key));
                Assert.Equal("2", values[0].Value);
                Assert.Equal("ParkReskinInsert", values.Single(kv => kv.Key == "kind").Value);

                Assert.True(Traveller.TryFromValues(values, out Traveller? back, out string error), error);
                AssertSame(t, back!);
                Traveller fromText = Traveller.FromConfigText(t.ToConfigText());
                AssertSame(t, fromText);
                Assert.Equal(t.ToConfigText(), fromText.ToConfigText());
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }

        [Fact]
        public void UnknownKindAndNoLoadedSystem_AreLeftOut()
        {
            var t = new Traveller(Pid, Home, TripPlannerTests.DestId, TravelMode.Jump, TravelPhase.Jumping, 10, 20, 1, default);
            IReadOnlyList<KeyValuePair<string, string>> values = t.ToValues();
            Assert.DoesNotContain(values, kv => kv.Key == "kind" || kv.Key == "loadedAtDeparture");
            Assert.Equal("", values.Single(kv => kv.Key == "vesselName").Value);
            Traveller back = Traveller.FromConfigText(t.ToConfigText());
            Assert.Null(back.Kind);
            Assert.Null(back.LoadedAtDeparture);
            Assert.Equal("", back.VesselName);
        }

        [Fact]
        public void Format1Records_StayReadable()
        {
            // Written by format 1 (no vesselName, kind or loadedAtDeparture).
            string v1 =
                "version = 1\n" +
                "vesselPid = " + Pid + "\n" +
                "origin = " + Home + "\n" +
                "destination = " + TripPlannerTests.DestId + "\n" +
                "mode = Jump\n" +
                "phase = Jumping\n" +
                "departureUT = 0x40934A456D5CFAAD\n" +
                "arrivalUT = 0x40D5A0F40000000A\n" +
                "distanceLy = 0x400E07AE147AE148\n" +
                "entryPosition = 0x426D1A94A2000000,0xC25D1A94A2000000,0x0000000000000000\n" +
                "entryVelocity = 0xC0B3880000000000,0x40A3880000000000,0x8000000000000000\n" +
                "kind = Insert\n"; // a key format 1 never wrote: ignored, as any unknown key
            Assert.True(Traveller.TryFromConfigText(v1, out Traveller? t, out string error), error);
            Assert.Equal("", t!.VesselName);
            Assert.Null(t.Kind);
            Assert.Null(t.LoadedAtDeparture);
            Assert.Equal(TravelPhase.Jumping, t.Phase);
            Assert.Equal(BitConverter.Int64BitsToDouble(unchecked((long)0x40934A456D5CFAADUL)), t.DepartureUt);
            Assert.Equal(-0.0, t.EntryState.Velocity.Z);
            Assert.True(double.IsNegative(t.EntryState.Velocity.Z));
            // Saved again, it becomes format 2 and keeps everything.
            Traveller again = Traveller.FromConfigText(t.ToConfigText());
            Assert.Contains("version = 2", t.ToConfigText());
            AssertSame(t, again);
        }

        [Theory]
        [InlineData("vesselName = Kerbal X\n", "")]
        [InlineData("kind = ParkReskinInsert", "kind = Refused")]
        [InlineData("kind = ParkReskinInsert", "kind = 2")]
        [InlineData("kind = ParkReskinInsert", "kind = parkreskininsert")]
        [InlineData("kind = ParkReskinInsert", "kind = ")]
        [InlineData("loadedAtDeparture = G", "loadedAtDeparture = nonsense")]
        public void Format2_RejectsBadNewKeys(string find, string replace)
        {
            string text = Sample().ToConfigText();
            Assert.Contains(find, text);
            text = text.Replace(find, replace);
            Assert.False(Traveller.TryFromConfigText(text, out Traveller? t, out string error));
            Assert.Null(t);
            Assert.NotEmpty(error);
        }

        [Fact]
        public void LoadedSystemMustBeAStar()
        {
            string text = Sample().ToConfigText().Replace("loadedAtDeparture = " + Loaded, "loadedAtDeparture = " + Loaded.Child(1));
            Assert.False(Traveller.TryFromConfigText(text, out _, out string error));
            Assert.Contains("loadedAtDeparture", error);
            Assert.Throws<ArgumentException>(() => new Traveller(Pid, Home, TripPlannerTests.DestId, TravelMode.Jump, TravelPhase.Jumping, 0, 1, 1,
                default, "x", TripKind.Insert, Loaded.Child(1)));
            Assert.Throws<ArgumentException>(() => new Traveller(Pid, Home, TripPlannerTests.DestId, TravelMode.Jump, TravelPhase.Jumping, 0, 1, 1,
                default, "x", TripKind.Refused));
            // Home is never "loaded": it reads as nothing.
            Assert.Null(new Traveller(Pid, Home, TripPlannerTests.DestId, TravelMode.Jump, TravelPhase.Jumping, 0, 1, 1, default, "x",
                TripKind.ParkReskinInsert, Home).LoadedAtDeparture);
        }

        [Fact]
        public void VesselName_IsOneTrimmedLine()
        {
            Traveller t = Sample("  Kerbal\nX\t2\r ");
            Assert.Equal("Kerbal X 2", t.VesselName);
            Assert.Equal("Kerbal X 2", Traveller.FromConfigText(t.ToConfigText()).VesselName);
            Assert.Equal("", Sample(null!).VesselName);
        }

        [Fact]
        public void PhaseChanges_KeepTheNewFields()
        {
            Traveller t = Sample().MoveTo(TravelPhase.Cruising).MoveTo(TravelPhase.Arriving);
            Assert.Equal("Kerbal X", t.VesselName);
            Assert.Equal(TripKind.ParkReskinInsert, t.Kind);
            Assert.Equal(Loaded, t.LoadedAtDeparture);
            Assert.Equal(TravelPhase.Aborted, t.MoveTo(TravelPhase.Aborted).Phase);
            Assert.Equal(Loaded, t.MoveTo(TravelPhase.Aborted).LoadedAtDeparture);
        }

        [Fact]
        public void TheCoastIsPartOfTheRecordedTrip()
        {
            TripPlan plan = Plan(Home);
            Traveller t = Sample();
            Assert.Equal(plan.ArrivalUt, t.ArrivalUt);
            Assert.Equal(plan.DurationS, t.DurationS);
            Assert.Equal(5e7 + plan.InterstellarDurationS, t.DurationS);
        }

        private static void AssertSame(Traveller a, Traveller b)
        {
            Assert.Equal(a.VesselPid, b.VesselPid);
            Assert.Equal(a.VesselName, b.VesselName);
            Assert.Equal(a.Origin, b.Origin);
            Assert.Equal(a.Destination, b.Destination);
            Assert.Equal(a.Mode, b.Mode);
            Assert.Equal(a.Phase, b.Phase);
            Assert.Equal(a.Kind, b.Kind);
            Assert.Equal(a.LoadedAtDeparture, b.LoadedAtDeparture);
            Assert.Equal(BitConverter.DoubleToInt64Bits(a.DepartureUt), BitConverter.DoubleToInt64Bits(b.DepartureUt));
            Assert.Equal(BitConverter.DoubleToInt64Bits(a.ArrivalUt), BitConverter.DoubleToInt64Bits(b.ArrivalUt));
            Assert.Equal(BitConverter.DoubleToInt64Bits(a.DistanceLy), BitConverter.DoubleToInt64Bits(b.DistanceLy));
            foreach ((double x, double y) in new[]
            {
                (a.EntryState.Position.X, b.EntryState.Position.X), (a.EntryState.Position.Y, b.EntryState.Position.Y),
                (a.EntryState.Position.Z, b.EntryState.Position.Z), (a.EntryState.Velocity.X, b.EntryState.Velocity.X),
                (a.EntryState.Velocity.Y, b.EntryState.Velocity.Y), (a.EntryState.Velocity.Z, b.EntryState.Velocity.Z),
            })
                Assert.Equal(BitConverter.DoubleToInt64Bits(x), BitConverter.DoubleToInt64Bits(y));
        }
    }
}
