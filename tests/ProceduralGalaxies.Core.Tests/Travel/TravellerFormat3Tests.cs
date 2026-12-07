using System;
using System.Collections.Generic;
using System.Linq;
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
    /// The traveller record's format 3 (double pool step 5): the slot group the trip used and the system the other group
    /// showed, with <c>loadedAtDeparture</c> still the system the trip used (docs/double-pool-plan.md §2, "The save node").
    /// </summary>
    public class TravellerFormat3Tests
    {
        private const string Pid = "0f8fad5bd9cb469fa165708167b0d7b0";
        private static readonly Vbid Home = HomeSystem.Id(0xC0FFEE);
        private static readonly Vbid Y = new Vbid(0xC0FFEE, new SectorCoord(0, 0, 0), 3);
        private static readonly Vbid G = TripPlannerTests.DestId;

        private static TripPlan Plan(Vbid origin)
        {
            var from = new GalaxyPosition(new SectorCoord(0, 0, 0), 10, 10, 10);
            var dest = new TripStar(G, from.Offset(3.754, 0.1, -0.2, GalaxyParameters.Default), OrbitTestUtil.KerbolMu, 2.6e8, 4e12);
            return new TripPlanner(TravelSettings.Default, GalaxyParameters.Default).Plan(TravelMode.Jump, origin, from, dest, 1234.5678);
        }

        private static Vbid?[] Groups(Vbid? g0, Vbid? g1) => new[] { g0, g1 };

        [Fact]
        public void ReskinFromAGeneratedSystem_RecordsTheReplacedGroupAndKeepsTheTravellersSystemAsTheOther()
        {
            var x = new Vbid(0xC0FFEE, new SectorCoord(0, 1, 0), 4);
            Traveller t = Traveller.Start(Pid, "Kerbal X", Plan(Y), TripRoute.Classify(Y, G, Groups(Y, x), 1));
            Assert.Equal(TripKind.ReskinInsert, t.Kind);
            Assert.Equal(x, t.LoadedAtDeparture); // the system the trip used: what the re-skinned group showed
            Assert.Equal(Y, t.OtherAtDeparture);
            Assert.Equal(1, t.Group);

            IReadOnlyList<KeyValuePair<string, string>> values = t.ToValues();
            Assert.Equal(new[]
            {
                "version", "vesselPid", "vesselName", "origin", "destination", "mode", "phase", "kind", "loadedAtDeparture", "otherAtDeparture",
                "group", "departureUT", "arrivalUT", "distanceLy", "entryPosition", "entryVelocity",
            }, values.Select(kv => kv.Key));
            Assert.Equal("3", values[0].Value);
            Assert.Equal(x.ToString(), values.Single(kv => kv.Key == "loadedAtDeparture").Value);
            Assert.Equal(Y.ToString(), values.Single(kv => kv.Key == "otherAtDeparture").Value);
            Assert.Equal("1", values.Single(kv => kv.Key == "group").Value);
            Traveller back = Traveller.FromConfigText(t.ToConfigText());
            TravellerFormat2Tests.AssertSame(t, back);
            Assert.Equal(t.ToConfigText(), back.ToConfigText());
            Assert.Equal(1, back.MoveTo(TravelPhase.Jumping).MoveTo(TravelPhase.Arriving).MoveTo(TravelPhase.Arrived).Group);
            Assert.Equal(Y, back.MoveTo(TravelPhase.Aborted).OtherAtDeparture);
        }

        [Fact]
        public void ReskinIntoAnEmptyGroup_HasNoLoadedSystemButAGroup()
        {
            Traveller t = Traveller.Start(Pid, "Probe", Plan(Home), TripRoute.Classify(Home, G, Groups(Y, null), 1));
            Assert.Null(t.LoadedAtDeparture);
            Assert.Equal(Y, t.OtherAtDeparture);
            Assert.Equal(1, t.Group);
            string text = t.ToConfigText();
            Assert.DoesNotContain("loadedAtDeparture", text);
            Assert.Contains("group = 1\n", text);
            TravellerFormat2Tests.AssertSame(t, Traveller.FromConfigText(text));
        }

        [Fact]
        public void AnInsertBetweenGroups_RecordsTheDestinationsGroup()
        {
            // Y -> G with G already shown by group 1.
            Traveller t = Traveller.Start(Pid, "Probe", Plan(Y), TripRoute.Classify(Y, G, Groups(Y, G), -1));
            Assert.Equal(TripKind.Insert, t.Kind);
            Assert.Equal(G, t.LoadedAtDeparture);
            Assert.Equal(Y, t.OtherAtDeparture);
            Assert.Equal(1, t.Group);
        }

        [Theory]
        [InlineData("group = 1", "group = -1")]
        [InlineData("group = 1", "group = one")]
        [InlineData("group = 1", "group = ")]
        [InlineData("otherAtDeparture = G", "otherAtDeparture = nonsense")]
        public void Format3_RejectsBadNewKeys(string find, string replace)
        {
            var x = new Vbid(0xC0FFEE, new SectorCoord(0, 1, 0), 4);
            string text = Traveller.Start(Pid, "Kerbal X", Plan(Y), TripRoute.Classify(Y, G, Groups(Y, x), 1)).ToConfigText();
            Assert.Contains(find, text);
            Assert.False(Traveller.TryFromConfigText(text.Replace(find, replace), out Traveller? t, out string error));
            Assert.Null(t);
            Assert.NotEmpty(error);
        }

        [Fact]
        public void TheOtherSystemMustBeAStar_AndHomeReadsAsNothing()
        {
            var x = new Vbid(0xC0FFEE, new SectorCoord(0, 1, 0), 4);
            string text = Traveller.Start(Pid, "Kerbal X", Plan(Y), TripRoute.Classify(Y, G, Groups(Y, x), 1)).ToConfigText()
                .Replace("otherAtDeparture = " + Y, "otherAtDeparture = " + Y.Child(1));
            Assert.False(Traveller.TryFromConfigText(text, out _, out string error));
            Assert.Contains("otherAtDeparture", error);
            Assert.Throws<ArgumentException>(() => new Traveller(Pid, Home, G, TravelMode.Jump, TravelPhase.Jumping, 0, 1, 1, default, "x",
                TripKind.Insert, null, Y.Child(1)));
            Assert.Throws<ArgumentOutOfRangeException>(() => new Traveller(Pid, Home, G, TravelMode.Jump, TravelPhase.Jumping, 0, 1, 1, default, "x",
                TripKind.Insert, null, null, -2));
            Assert.Null(new Traveller(Pid, Home, G, TravelMode.Jump, TravelPhase.Jumping, 0, 1, 1, default, "x", TripKind.Insert, null, Home)
                .OtherAtDeparture);
        }

        [Fact]
        public void NewerFormats_AreRejected()
        {
            string text = Traveller.Start(Pid, "Probe", Plan(Home), TripRoute.Classify(Home, G, Groups(Y, null), 1)).ToConfigText()
                .Replace("version = 3", "version = 4");
            Assert.False(Traveller.TryFromConfigText(text, out _, out string error));
            Assert.Contains("version", error);
        }
    }
}
