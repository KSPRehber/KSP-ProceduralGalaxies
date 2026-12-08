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
        public void SuborbitalVessels_AreNamedWhenKnown()
        {
            TripRoute r = TripRoute.Classify(L, G, One(L), 0);
            TripWarningCounts c = Counts(park: 3, suborbital: 1);
            c.SuborbitalNames.Add("Hopper");
            Assert.Equal("Hopper is on a suborbital path and will keep falling when you return.", TripConfirm.Warnings(r, c, "Lumen")[1]);
            c = Counts(park: 3, suborbital: 2);
            c.SuborbitalNames.Add("Hopper");
            c.SuborbitalNames.Add("Lander 2");
            Assert.Equal("Hopper and Lander 2 are on a suborbital path and will keep falling when you return.", TripConfirm.Warnings(r, c, "Lumen")[1]);
            c = Counts(park: 4, suborbital: 3);
            foreach (string n in new[] { "A", "B", "C" }) c.SuborbitalNames.Add(n);
            Assert.Equal("A, B and C are on a suborbital path and will keep falling when you return.", TripConfirm.Warnings(r, c, "Lumen")[1]);
            c = Counts(park: 9, suborbital: 5);
            foreach (string n in new[] { "A", "B", "C", "D", "E" }) c.SuborbitalNames.Add(n);
            Assert.Equal("A, B, C and 2 more are on a suborbital path and will keep falling when you return.", TripConfirm.Warnings(r, c, "Lumen")[1]);
            // Fewer names than vessels: the rest are counted. Blank names do not count as names.
            c = Counts(park: 4, suborbital: 2);
            c.SuborbitalNames.Add(" ");
            c.SuborbitalNames.Add("Hopper");
            Assert.Equal("Hopper and 1 more are on a suborbital path and will keep falling when you return.", TripConfirm.Warnings(r, c, "Lumen")[1]);
            c = Counts(park: 4, suborbital: 2);
            c.SuborbitalNames.Add("");
            Assert.Equal("2 of them are on a suborbital path and will keep falling when you return.", TripConfirm.Warnings(r, c, "Lumen")[1]);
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

        private static TripPlan PlanTo(TravelMode mode, double exitCoastS = 0) =>
            new TripPlanner(TravelSettings.Default, TripPlannerTests.Gp).Plan(mode, Home, TripPlannerTests.Origin, TripPlannerTests.Dest(3.754),
                1e6, null, exitCoastS);

        [Fact]
        public void WhatHappens_InsertJump_BackupTimeArrivalSave()
        {
            TripPlan p = PlanTo(TravelMode.Jump);
            Assert.True(p.IsValid);
            IReadOnlyList<string> w = TripConfirm.WhatHappens(p, TripRoute.Classify(Home, L, One(L), 0), "Kerbal X", "Lumen", null, 3, 2, false);
            Assert.Equal(4, w.Count);
            Assert.Equal("The game is saved as pg-before-trip, a backup you can load to undo the trip.", w[0]);
            Assert.Equal("Time advances by 1d 0h 0m.", w[1]);
            Assert.StartsWith("Kerbal X arrives " + TravelFormat.Distance(TravelSettings.Default.EntryRadiusM) + " from Lumen, on a path that passes ", w[2]);
            Assert.Equal("The game is saved.", w[3]);
            Assert.All(w, line => Assert.All(line, c => Assert.InRange(c, ' ', '~')));
        }

        [Fact]
        public void WhatHappens_ReskinCruise_ParksLoadsAndReloads()
        {
            TripPlan p = PlanTo(TravelMode.Cruise, exitCoastS: 1.2e8);
            Assert.True(p.IsValid);
            // From L, G replaces L in the only group: L's other vessels are parked, G's come back, and the flight reloads.
            TripRoute r = TripRoute.Classify(L, G, One(L), 0);
            Assert.True(r.Reskins);
            IReadOnlyList<string> w = TripConfirm.WhatHappens(p, r, "Kerbal X", "Hjalmar's Star", "Lumen", 3, 1, true);
            Assert.Equal(new[]
            {
                "The game is saved as pg-before-trip, a backup you can load to undo the trip.",
                "Lumen leaves KSP. Its 3 vessels are parked in the save and come back when you load it again.",
                "Hjalmar's Star is loaded into KSP. The vessel parked there comes back.",
                "Time advances by " + TravelFormat.Duration(p.DurationS) + ": " + TravelFormat.Duration(1.2e8) + " to reach the exit radius, then " +
                TravelFormat.Duration(p.InterstellarDurationS) + " between the stars at 0.15 c.",
            }, w.Take(4));
            Assert.StartsWith("Kerbal X arrives ", w[4]);
            Assert.Equal("The game is saved, and KSP reloads the flight.", w[5]);
            // One vessel, none to restore, no name for the replaced system.
            w = TripConfirm.WhatHappens(p, r, null, null, null, 1, 0, false);
            Assert.Equal("The loaded system leaves KSP. Its vessel is parked in the save and comes back when you load it again.", w[1]);
            Assert.Equal("The destination is loaded into KSP.", w[2]);
            Assert.StartsWith("The vessel arrives ", w[4]);
        }

        [Fact]
        public void WhatHappens_CruiseWithoutCoast_SaysTheDistance()
        {
            TripPlan p = PlanTo(TravelMode.Cruise);
            IReadOnlyList<string> w = TripConfirm.WhatHappens(p, TripRoute.Classify(Home, L, One(L), 0), "V", "Lumen", null, 0, 0, false);
            Assert.Equal("Time advances by " + TravelFormat.Duration(p.DurationS) + ", 3.754 ly at 0.15 c.", w[1]);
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
