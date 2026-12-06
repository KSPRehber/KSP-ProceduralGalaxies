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
    /// <summary>
    /// D4: the traveller record's format 2 keys (vessel name, trip kind, loaded system at departure), as the current format
    /// writes them (format 3 adds the group and the other loaded system: <see cref="TravellerFormat3Tests"/>). Samples use one
    /// slot group, as format 2 did.
    /// </summary>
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
            TripRoute route = TripRoute.Classify(Home, TripPlannerTests.DestId, One(loaded ?? Loaded), 0);
            return Traveller.Start(Pid, name, Plan(Home), route);
        }

        private static Vbid?[] One(Vbid? system) => new[] { system };

        [Fact]
        public void Start_TakesTheNameKindAndLoadedSystem()
        {
            Traveller t = Sample();
            Assert.Equal("Kerbal X", t.VesselName);
            Assert.Equal(TripKind.ReskinInsert, t.Kind);
            Assert.Equal(Loaded, t.LoadedAtDeparture);
            Assert.Equal(Home, t.Origin);
            Assert.Equal(TravelPhase.Departing, t.Phase);

            Traveller insert = Traveller.Start(Pid, "Probe", Plan(Home), TripRoute.Classify(Home, TripPlannerTests.DestId, One(TripPlannerTests.DestId), -1));
            Assert.Equal(TripKind.Insert, insert.Kind);
            Assert.Equal(TripPlannerTests.DestId, insert.LoadedAtDeparture);

            Traveller nothingLoaded = Traveller.Start(Pid, "Probe", Plan(Home), TripRoute.Classify(Home, TripPlannerTests.DestId, One(null), 0));
            Assert.Null(nothingLoaded.LoadedAtDeparture);
        }

        [Fact]
        public void Start_RejectsRefusedOrForeignRoutes()
        {
            TripPlan plan = Plan(Home);
            Assert.Throws<ArgumentException>(() => Traveller.Start(Pid, "x", plan, TripRoute.Classify(Home, Home, One(Loaded), 0)));
            // A route for another destination, or from another origin.
            Assert.Throws<ArgumentException>(() => Traveller.Start(Pid, "x", plan, TripRoute.Classify(Home, Loaded, One(Loaded), 0)));
            Assert.Throws<ArgumentException>(() => Traveller.Start(Pid, "x", plan, TripRoute.Classify(Loaded, TripPlannerTests.DestId, One(Loaded), 0)));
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
                    "version", "vesselPid", "vesselName", "origin", "destination", "mode", "phase", "kind", "loadedAtDeparture", "group",
                    "departureUT", "arrivalUT", "distanceLy", "entryPosition", "entryVelocity",
                }, values.Select(kv => kv.Key));
                Assert.Equal("3", values[0].Value);
                Assert.Equal("ReskinInsert", values.Single(kv => kv.Key == "kind").Value);
                Assert.Equal("0", values.Single(kv => kv.Key == "group").Value);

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
            Assert.DoesNotContain(values, kv => kv.Key == "kind" || kv.Key == "loadedAtDeparture" || kv.Key == "otherAtDeparture" || kv.Key == "group");
            Assert.Equal("", values.Single(kv => kv.Key == "vesselName").Value);
            Traveller back = Traveller.FromConfigText(t.ToConfigText());
            Assert.Null(back.Kind);
            Assert.Null(back.LoadedAtDeparture);
            Assert.Null(back.OtherAtDeparture);
            Assert.Equal(-1, back.Group);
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
            // Saved again, it becomes the current format and keeps everything.
            Traveller again = Traveller.FromConfigText(t.ToConfigText());
            Assert.Contains("version = 3", t.ToConfigText());
            AssertSame(t, again);
        }

        [Fact]
        public void Format2Records_StayReadable_WithTheOldNameOfTheReskinKind()
        {
            // Written by format 2 (P4 step 2, one loaded system): a re-skin trip from home with L loaded.
            string v2 =
                "version = 2\n" +
                "vesselPid = " + Pid + "\n" +
                "vesselName = P4T2-trav\n" +
                "origin = " + Home + "\n" +
                "destination = " + TripPlannerTests.DestId + "\n" +
                "mode = Jump\n" +
                "phase = Arrived\n" +
                "kind = ParkReskinInsert\n" +
                "loadedAtDeparture = " + Loaded + "\n" +
                "departureUT = 0x40934A456D5CFAAD\n" +
                "arrivalUT = 0x40D5A0F40000000A\n" +
                "distanceLy = 0x400E07AE147AE148\n" +
                "entryPosition = 0x426D1A94A2000000,0xC25D1A94A2000000,0x0000000000000000\n" +
                "entryVelocity = 0xC0B3880000000000,0x40A3880000000000,0x8000000000000000\n" +
                "group = 1\n" +                      // keys format 2 never wrote: ignored, as any unknown key
                "otherAtDeparture = nonsense\n";
            Assert.True(Traveller.TryFromConfigText(v2, out Traveller? t, out string error), error);
            Assert.Equal(TripKind.ReskinInsert, t!.Kind);
            Assert.Equal(Loaded, t.LoadedAtDeparture);
            Assert.Null(t.OtherAtDeparture);
            Assert.Equal(-1, t.Group);
            Assert.Equal("P4T2-trav", t.VesselName);
            // Saved again, it is format 3 with the kind's new name, and reads back the same.
            string v3 = t.ToConfigText();
            Assert.Contains("version = 3", v3);
            Assert.Contains("kind = ReskinInsert\n", v3);
            Assert.DoesNotContain("group", v3);
            AssertSame(t, Traveller.FromConfigText(v3));
            // Format 2 knew the Insert kind under the same name; format 3's name of the re-skin kind is not format 2's.
            Assert.Equal(TripKind.Insert, Traveller.FromConfigText(v2.Replace("kind = ParkReskinInsert", "kind = Insert")).Kind);
            Assert.False(Traveller.TryFromConfigText(v2.Replace("kind = ParkReskinInsert", "kind = ReskinInsert"), out _, out error));
            Assert.Contains("kind", error);
        }

        [Theory]
        [InlineData("vesselName = Kerbal X\n", "")]
        [InlineData("kind = ReskinInsert", "kind = Refused")]
        [InlineData("kind = ReskinInsert", "kind = 2")]
        [InlineData("kind = ReskinInsert", "kind = reskininsert")]
        [InlineData("kind = ReskinInsert", "kind = ParkReskinInsert")] // format 2's name, in a format 3 record
        [InlineData("kind = ReskinInsert", "kind = ")]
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
                TripKind.ReskinInsert, Home).LoadedAtDeparture);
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
            Assert.Equal(TripKind.ReskinInsert, t.Kind);
            Assert.Equal(Loaded, t.LoadedAtDeparture);
            Assert.Equal(0, t.Group);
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

        internal static void AssertSame(Traveller a, Traveller b)
        {
            Assert.Equal(a.OtherAtDeparture, b.OtherAtDeparture);
            Assert.Equal(a.Group, b.Group);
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
