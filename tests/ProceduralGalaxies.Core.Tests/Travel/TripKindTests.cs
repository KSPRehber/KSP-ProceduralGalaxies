using System;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Sky;
using ProceduralGalaxies.Core.Travel;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Travel
{
    /// <summary>
    /// Trip kinds with two slot groups (docs/double-pool-plan.md §5 "Trip kinds", DP7): Y in group 0, X in group 1, G loaded
    /// nowhere. The single-group cases (one loaded system, p4-plan D2) are the last tests.
    /// </summary>
    public class TripKindTests
    {
        private const ulong Seed = 0xC0FFEE;
        private static readonly Vbid Home = HomeSystem.Id(Seed);
        private static readonly Vbid Y = new Vbid(Seed, new SectorCoord(0, 0, 0), 1);
        private static readonly Vbid X = new Vbid(Seed, new SectorCoord(0, 1, 0), 4);
        private static readonly Vbid G = new Vbid(Seed, new SectorCoord(1, 0, 0), 7);

        private static Vbid?[] Groups(Vbid? g0, Vbid? g1) => new[] { g0, g1 };

        [Fact]
        public void YToX_InsertsIntoTheOtherGroupAndParksNothing()
        {
            TripRoute r = TripRoute.Classify(Y, X, Groups(Y, X), -1);
            Assert.Equal(TripKind.Insert, r.Kind);
            Assert.False(r.IsRefused);
            Assert.Null(r.RefusalReason);
            Assert.False(r.Reskins);
            Assert.False(r.ReplacesOrigin);
            Assert.Equal(0, r.HereGroup);
            Assert.Equal(1, r.DestinationGroup);
            Assert.Equal(1, r.TripGroup);
            Assert.Equal(X, r.TripSystem);
            Assert.Equal(Y, r.OtherSystem);
            Assert.Null(r.ParkedSystem);
            Assert.Null(r.RestoredSystem);
            Assert.Equal(new Vbid?[] { Y, X }, r.LoadedAfter);
            Assert.Equal(ArrivalReference.ProxyStar, r.ArrivalReference);
            // The group a load would use is not read for an Insert.
            Assert.Equal(TripKind.Insert, TripRoute.Classify(Y, X, Groups(Y, X), 0).Kind);
            Assert.Equal(TripKind.Insert, TripRoute.Classify(X, Y, Groups(Y, X), 7).Kind);
            Assert.Equal(1, TripRoute.Classify(X, Y, Groups(Y, X), 7).HereGroup);
            Assert.Equal(0, TripRoute.Classify(X, Y, Groups(Y, X), 7).DestinationGroup);
        }

        [Fact]
        public void XToHome_InsertsAtKerbolAndKeepsBothSystems()
        {
            TripRoute r = TripRoute.Classify(X, Home, Groups(Y, X), -1);
            Assert.Equal(TripKind.Insert, r.Kind);
            Assert.True(r.DestinationIsHome);
            Assert.Equal(ArrivalReference.HomeStar, r.ArrivalReference);
            Assert.Equal(1, r.HereGroup);
            Assert.Equal(-1, r.DestinationGroup);
            Assert.Equal(1, r.TripGroup); // a trip home uses the group it leaves
            Assert.Equal(X, r.TripSystem);
            Assert.Equal(Y, r.OtherSystem);
            Assert.Null(r.ParkedSystem);
            Assert.Equal(new Vbid?[] { Y, X }, r.LoadedAfter);
            // A home id from the plugin's own seed is home, whatever form it takes.
            Assert.Equal(TripKind.Insert, TripRoute.Classify(X, HomeSystem.Id(Seed), Groups(Y, X), -1).Kind);
        }

        [Fact]
        public void HomeToY_InsertsIntoTheGroupShowingIt()
        {
            TripRoute r = TripRoute.Classify(Home, Y, Groups(Y, X), 1);
            Assert.Equal(TripKind.Insert, r.Kind);
            Assert.True(r.OriginIsHome);
            Assert.Equal(-1, r.HereGroup);
            Assert.Equal(0, r.DestinationGroup);
            Assert.Equal(Y, r.TripSystem);
            Assert.Equal(X, r.OtherSystem);
            Assert.Equal(ArrivalReference.ProxyStar, r.ArrivalReference);
            // Group 1's system the same way.
            Assert.Equal(1, TripRoute.Classify(Home, X, Groups(Y, X), 0).DestinationGroup);
        }

        [Fact]
        public void YToG_ReplacesTheOtherGroupWithoutTheHop()
        {
            TripRoute r = TripRoute.Classify(Y, G, Groups(Y, X), 1);
            Assert.Equal(TripKind.ReskinInsert, r.Kind);
            Assert.True(r.Reskins);
            Assert.False(r.ReplacesOrigin); // Y stays loaded, with its vessels: no hop
            Assert.Equal(0, r.HereGroup);
            Assert.Equal(1, r.DestinationGroup);
            Assert.Equal(1, r.TripGroup);
            Assert.Equal(X, r.ParkedSystem);
            Assert.Equal(G, r.RestoredSystem);
            Assert.Equal(X, r.TripSystem);
            Assert.Equal(Y, r.OtherSystem);
            Assert.Equal(new Vbid?[] { Y, G }, r.LoadedAfter);
            Assert.Equal(new Vbid?[] { Y, X }, r.LoadedBefore);
            Assert.Equal(ArrivalReference.ProxyStar, r.ArrivalReference);
            Assert.Contains("into group 1", r.ToString());
        }

        [Fact]
        public void YToG_WithTheOtherGroupEmpty_ParksNothing()
        {
            TripRoute r = TripRoute.Classify(X, G, Groups(null, X), 0);
            Assert.Equal(TripKind.ReskinInsert, r.Kind);
            Assert.Equal(1, r.HereGroup);
            Assert.Equal(0, r.DestinationGroup);
            Assert.Null(r.ParkedSystem);
            Assert.Null(r.TripSystem);
            Assert.Equal(X, r.OtherSystem);
            Assert.Equal(new Vbid?[] { G, X }, r.LoadedAfter);
        }

        [Fact]
        public void HomeToG_UsesTheGroupTheRuleChose()
        {
            // Both groups loaded: the rule chose group 0 (say, the one loaded longer ago).
            TripRoute r = TripRoute.Classify(Home, G, Groups(Y, X), 0);
            Assert.Equal(TripKind.ReskinInsert, r.Kind);
            Assert.False(r.ReplacesOrigin);
            Assert.Equal(-1, r.HereGroup);
            Assert.Equal(0, r.DestinationGroup);
            Assert.Equal(Y, r.ParkedSystem);
            Assert.Equal(X, r.OtherSystem);
            Assert.Equal(new Vbid?[] { G, X }, r.LoadedAfter);
            // An empty group: nothing parked.
            TripRoute empty = TripRoute.Classify(Home, G, Groups(Y, null), 1);
            Assert.Null(empty.ParkedSystem);
            Assert.Equal(Y, empty.OtherSystem);
            Assert.Equal(new Vbid?[] { Y, G }, empty.LoadedAfter);
            // Nothing loaded at all; a home id in the list counts as nothing.
            TripRoute none = TripRoute.Classify(Home, G, Groups(Home, null), 0);
            Assert.Equal(TripKind.ReskinInsert, none.Kind);
            Assert.Null(none.ParkedSystem);
            Assert.Null(none.OtherSystem);
            Assert.Equal(new Vbid?[] { null, null }, none.LoadedBefore);
        }

        [Fact]
        public void ADestinationNeedingALoad_WithNoGroupToTakeIt_IsRefused()
        {
            foreach (int bad in new[] { -1, 2, 99 })
            {
                TripRoute r = TripRoute.Classify(Y, G, Groups(Y, X), bad);
                Assert.True(r.IsRefused);
                Assert.Equal(TripRoute.NoGroupReason, r.RefusalReason);
                Assert.Equal(-1, r.DestinationGroup);
                Assert.Equal(-1, r.TripGroup);
                Assert.Null(r.ParkedSystem);
                Assert.Null(r.OtherSystem);
                Assert.Equal(new Vbid?[] { Y, X }, r.LoadedAfter);
            }
        }

        [Fact]
        public void SameSystem_IsRefused()
        {
            TripRoute home = TripRoute.Classify(Home, Home, Groups(Y, X), 0);
            Assert.Equal(TripKind.Refused, home.Kind);
            Assert.Equal("The destination is the system you are in.", home.RefusalReason);
            Assert.False(home.Reskins);
            Assert.Null(home.ParkedSystem);
            Assert.Equal(new Vbid?[] { Y, X }, home.LoadedAfter);

            foreach (Vbid s in new[] { Y, X })
            {
                TripRoute loaded = TripRoute.Classify(s, s, Groups(Y, X), 0);
                Assert.True(loaded.IsRefused);
                Assert.Equal(TripRoute.SameSystemReason, loaded.RefusalReason);
            }
            // Home with another seed's id is still home.
            Assert.Equal(TripRoute.SameSystemReason, TripRoute.Classify(Home, HomeSystem.Id(1), Groups(null, null), 0).RefusalReason);
        }

        [Fact]
        public void BadDestinationsAndInconsistentOrigins_AreRefusedWithAReason()
        {
            Assert.Equal(TripRoute.NotAStarReason, TripRoute.Classify(Home, G.Child(2), Groups(Y, X), 0).RefusalReason);
            var otherGalaxy = new Vbid(Seed + 1, new SectorCoord(1, 0, 0), 7);
            Assert.Equal(TripRoute.OtherGalaxyReason, TripRoute.Classify(Home, otherGalaxy, Groups(Y, X), 0).RefusalReason);
            // The vessel orbits a generated star no group shows: the inputs disagree.
            Assert.Equal(TripRoute.OriginNotLoadedReason, TripRoute.Classify(G, Home, Groups(Y, X), -1).RefusalReason);
            Assert.Equal(TripRoute.OriginNotLoadedReason, TripRoute.Classify(G, Y, Groups(Y, X), 1).RefusalReason);
            Assert.Equal(TripRoute.OriginNotLoadedReason, TripRoute.Classify(Y, G, Groups(null, null), 0).RefusalReason);
            Assert.All(new[]
            {
                TripRoute.Classify(Home, G.Child(2), Groups(Y, X), 0), TripRoute.Classify(G, Home, Groups(Y, X), 0),
            }, r => Assert.Equal(TripKind.Refused, r.Kind));
        }

        [Fact]
        public void TheListIsCopied()
        {
            var groups = Groups(Y, X);
            TripRoute r = TripRoute.Classify(Y, G, groups, 1);
            groups[1] = G;
            Assert.Equal(X, r.ParkedSystem);
            Assert.Equal(new Vbid?[] { Y, X }, r.LoadedBefore);
        }

        [Fact]
        public void NullsAndBodyOrigins_Throw()
        {
            Assert.Throws<ArgumentNullException>(() => TripRoute.Classify(null!, G, Groups(Y, X), 1));
            Assert.Throws<ArgumentNullException>(() => TripRoute.Classify(Home, null!, Groups(Y, X), 1));
            Assert.Throws<ArgumentNullException>(() => TripRoute.Classify(Home, G, null!, 1));
            Assert.Throws<ArgumentException>(() => TripRoute.Classify(Y.Child(0), G, Groups(Y, X), 1));
        }

        // ------------------------------------------------------------------ one slot group (PG_POOL_GROUPS=1, a pinned group)

        [Fact]
        public void OneGroup_HomeToTheLoadedSystem_Inserts()
        {
            TripRoute r = TripRoute.Classify(Home, Y, new Vbid?[] { Y }, 0);
            Assert.Equal(TripKind.Insert, r.Kind);
            Assert.Equal(0, r.DestinationGroup);
            Assert.Equal(Y, r.TripSystem);
            Assert.Null(r.OtherSystem);
            TripRoute back = TripRoute.Classify(Y, Home, new Vbid?[] { Y }, 0);
            Assert.Equal(TripKind.Insert, back.Kind);
            Assert.Equal(Y, back.TripSystem);
        }

        [Fact]
        public void OneGroup_HomeToOther_ParksTheLoadedSystem()
        {
            TripRoute r = TripRoute.Classify(Home, G, new Vbid?[] { Y }, 0);
            Assert.Equal(TripKind.ReskinInsert, r.Kind);
            Assert.False(r.ReplacesOrigin);
            Assert.Equal(Y, r.ParkedSystem);
            Assert.Equal(new Vbid?[] { G }, r.LoadedAfter);
        }

        [Fact]
        public void OneGroup_LoadedToOther_ReplacesTheTravellersOwnSystem()
        {
            // The only group is the traveller's: the trip must leave it first (the hop) and re-skin it.
            TripRoute r = TripRoute.Classify(Y, G, new Vbid?[] { Y }, 0);
            Assert.Equal(TripKind.ReskinInsert, r.Kind);
            Assert.True(r.ReplacesOrigin);
            Assert.Equal(0, r.HereGroup);
            Assert.Equal(Y, r.ParkedSystem);
            Assert.Equal(Y, r.TripSystem);
            Assert.Equal(G, r.RestoredSystem);
            Assert.Contains("the traveller's own", r.ToString());
            // With two groups the plugin's rule never picks the traveller's, but a test override may.
            Assert.True(TripRoute.Classify(Y, G, Groups(Y, X), 0).ReplacesOrigin);
        }
    }
}
