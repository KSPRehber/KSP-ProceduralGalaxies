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
    public class TripConfirmTests
    {
        private static readonly Vbid Home = HomeSystem.Id(0xC0FFEE);
        private static readonly Vbid L = new Vbid(0xC0FFEE, new SectorCoord(0, 0, 0), 1);
        private static readonly Vbid G = TripPlannerTests.DestId;
        private static readonly Vbid X = new Vbid(0xC0FFEE, new SectorCoord(0, 1, 0), 4);

        /// <summary>One slot group showing <paramref name="system"/> (the layout before the double pool).</summary>
        private static Vbid?[] One(Vbid? system) => new[] { system };

        private static TripWarningCounts Counts(int contracts = 0, int alarms = 0, int park = 0, int suborbital = 0) => new TripWarningCounts
        {
            ContractsFailing = contracts,
            AlarmsInSkip = alarms,
            VesselsToPark = park,
            SuborbitalVesselsToPark = suborbital,
        };

        [Fact]
        public void Title_SaysTheMode()
        {
            Assert.Equal("Confirm cruise", TripConfirm.Title(TravelMode.Cruise));
            Assert.Equal("Confirm jump", TripConfirm.Title(TravelMode.Jump));
        }

        [Fact]
        public void NothingToReport_OnlyTheRevertLine()
        {
            IReadOnlyList<string> w = TripConfirm.Warnings(TripRoute.Classify(Home, L, One(L), 0), Counts(), "Lumen");
            Assert.Equal(new[] { "Revert to launch is not available after this." }, w);
        }

        [Fact]
        public void ContractsAndAlarms_SingularPluralAndThousands()
        {
            TripRoute r = TripRoute.Classify(Home, L, One(L), 0);
            Assert.Equal(new[]
            {
                "1 contract will fail: its deadline falls during the trip.",
                "1 alarm falls during the trip and will go off when you arrive.",
                TripConfirm.RevertWarning,
            }, TripConfirm.Warnings(r, Counts(contracts: 1, alarms: 1), null));
            Assert.Equal(new[]
            {
                "3 contracts will fail: their deadlines fall during the trip.",
                "1,204 alarms fall during the trip and will all go off when you arrive.",
                TripConfirm.RevertWarning,
            }, TripConfirm.Warnings(r, Counts(contracts: 3, alarms: 1204), null));
            Assert.Equal(new[] { TripConfirm.RevertWarning }, TripConfirm.Warnings(r, Counts(contracts: -2, alarms: -1), null));
        }

        [Fact]
        public void InsertTrips_ParkNothing()
        {
            // Home -> loaded system and loaded system -> home: no parking line, whatever the counts (decision D2).
            foreach (TripRoute r in new[] { TripRoute.Classify(Home, L, One(L), 0), TripRoute.Classify(L, Home, One(L), 0) })
                Assert.Equal(new[] { TripConfirm.RevertWarning }, TripConfirm.Warnings(r, Counts(park: 4, suborbital: 1), "Lumen"));
            // A re-skin with nothing loaded parks nothing either.
            Assert.Equal(new[] { TripConfirm.RevertWarning },
                TripConfirm.Warnings(TripRoute.Classify(Home, G, One(null), 0), Counts(park: 4), "Lumen"));
            // Two groups: L -> X and X -> L insert, so nothing is parked (docs/double-pool-plan.md DP7).
            foreach (TripRoute r in new[] { TripRoute.Classify(L, X, new Vbid?[] { L, X }, -1), TripRoute.Classify(X, L, new Vbid?[] { L, X }, -1) })
                Assert.Equal(new[] { TripConfirm.RevertWarning }, TripConfirm.Warnings(r, Counts(park: 4), "Lumen"));
        }

        [Fact]
        public void LeavingALoadedSystemForAnother_ParksTheOtherGroupsVessels_NotYourNeighbours()
        {
            // L -> G with X in the other group: X leaves KSP, L stays loaded; its vessels are not "other vessels" of the traveller's.
            TripRoute r = TripRoute.Classify(L, G, new Vbid?[] { L, X }, 1);
            Assert.Equal(X, r.ParkedSystem);
            Assert.Equal("2 vessels around Xena will be parked in the save.", TripConfirm.Warnings(r, Counts(park: 2), "Xena")[0]);
        }

        [Fact]
        public void LeavingTheLoadedSystem_ParksTheOtherVessels()
        {
            // One group: the traveller's own system leaves KSP (after the hop); the others there are "other vessels".
            TripRoute r = TripRoute.Classify(L, G, One(L), 0);
            Assert.Equal(new[]
            {
                "3 other vessels around Lumen will be parked in the save.",
                "1 of them is on a suborbital path and will keep falling when you return.",
                TripConfirm.RevertWarning,
            }, TripConfirm.Warnings(r, Counts(park: 3, suborbital: 1), "Lumen"));
            Assert.Equal("1 other vessel around Lumen will be parked in the save.", TripConfirm.Warnings(r, Counts(park: 1), "Lumen")[0]);
            Assert.Equal("It is on a suborbital path and will keep falling when you return.",
                TripConfirm.Warnings(r, Counts(park: 1, suborbital: 1), "Lumen")[1]);
            Assert.Equal("Both are on a suborbital path and will keep falling when you return.",
                TripConfirm.Warnings(r, Counts(park: 2, suborbital: 2), "Lumen")[1]);
            Assert.Equal("All 5 are on a suborbital path and will keep falling when you return.",
                TripConfirm.Warnings(r, Counts(park: 5, suborbital: 5), "Lumen")[1]);
            Assert.Equal("2 of them are on a suborbital path and will keep falling when you return.",
                TripConfirm.Warnings(r, Counts(park: 5, suborbital: 2), "Lumen")[1]);
        }

        [Fact]
        public void LeavingHomeForAnotherSystem_ParksTheLoadedSystemsVessels()
        {
            TripRoute r = TripRoute.Classify(Home, G, One(L), 0);
            Assert.Equal("2 vessels around Lumen will be parked in the save.", TripConfirm.Warnings(r, Counts(park: 2), "Lumen")[0]);
            Assert.Equal("1 vessel around the loaded star will be parked in the save.", TripConfirm.Warnings(r, Counts(park: 1), null)[0]);
            // Suborbital vessels are among the parked ones even if the plugin forgot to count them there.
            Assert.Equal("3 vessels around Lumen will be parked in the save.", TripConfirm.Warnings(r, Counts(park: 0, suborbital: 3), "Lumen")[0]);
        }

        [Fact]
        public void PlanWarningsComeFirst_RevertLast()
        {
            var from = new GalaxyPosition(new SectorCoord(0, 0, 0), 10, 10, 10);
            // Arriving inside the outermost planet's orbit is a plan warning.
            var dest = new TripStar(G, from.Offset(5, 0, 0, GalaxyParameters.Default), OrbitTestUtil.KerbolMu, 2.6e8, 4e12, 5e9, 1e12, "Gaia");
            TripPlan plan = new TripPlanner(TravelSettings.Default, GalaxyParameters.Default).Plan(TravelMode.Jump, L, from, dest, 0);
            Assert.True(plan.IsValid);
            IReadOnlyList<string> w = TripConfirm.Warnings(plan, TripRoute.Classify(L, G, One(L), 0), Counts(contracts: 2, park: 1), "Lumen");
            Assert.Equal(plan.Warnings.First(), w[0]);
            Assert.Contains("2 contracts will fail: their deadlines fall during the trip.", w);
            Assert.Contains("1 other vessel around Lumen will be parked in the save.", w);
            Assert.Equal(TripConfirm.RevertWarning, w.Last());
            Assert.All(w, line => Assert.All(line, c => Assert.InRange(c, ' ', '~'))); // plain ASCII text (ui-design §11)
        }

        [Fact]
        public void CountInSkip_UsesTheSkipWindow()
        {
            // (departure, arrival]: due now or earlier is not in the skip; due exactly at arrival is; 0 means no deadline.
            double[] times = { 0, -5, double.NaN, double.PositiveInfinity, 100, 100.5, 250, 300, 300.0000001 };
            Assert.Equal(3, TripConfirm.CountInSkip(times, 100, 300));
            Assert.Equal(0, TripConfirm.CountInSkip(times, 300, 300));
            Assert.Equal(0, TripConfirm.CountInSkip(Array.Empty<double>(), 0, 1e12));
            Assert.Throws<ArgumentNullException>(() => TripConfirm.CountInSkip(null!, 0, 1));
        }

        [Fact]
        public void Gate_ParkingWarningNamesTheParkedSystem()
        {
            var input = new TravelGateInput
            {
                Mode = TravelMode.Jump,
                HasDestination = true,
                CurrentStarName = "Kerbol",
                VesselsToParkCount = 2,
                ParkedSystemName = "Lumen",
            };
            Assert.Contains("2 other vessels around Lumen will be parked in the save.", TravelGate.Evaluate(input, TravelSettings.Default).Warnings);
        }
    }
}
