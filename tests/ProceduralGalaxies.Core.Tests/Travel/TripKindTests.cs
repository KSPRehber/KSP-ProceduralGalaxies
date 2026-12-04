using System;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Sky;
using ProceduralGalaxies.Core.Travel;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Travel
{
    public class TripKindTests
    {
        private const ulong Seed = 0xC0FFEE;
        private static readonly Vbid Home = HomeSystem.Id(Seed);
        private static readonly Vbid L = new Vbid(Seed, new SectorCoord(0, 0, 0), 1);
        private static readonly Vbid G = new Vbid(Seed, new SectorCoord(1, 0, 0), 7);

        [Fact]
        public void HomeToLoaded_InsertsWithoutReskin()
        {
            TripRoute r = TripRoute.Classify(Home, L, L);
            Assert.Equal(TripKind.Insert, r.Kind);
            Assert.False(r.IsRefused);
            Assert.Null(r.RefusalReason);
            Assert.False(r.Reskins);
            Assert.Null(r.ParkedSystem);
            Assert.Null(r.RestoredSystem);
            Assert.Equal(L, r.LoadedAfter);
            Assert.True(r.OriginIsHome);
            Assert.False(r.DestinationIsHome);
            Assert.Equal(ArrivalReference.ProxyStar, r.ArrivalReference);
        }

        [Fact]
        public void HomeToOther_ParksTheLoadedSystemAndReskins()
        {
            TripRoute r = TripRoute.Classify(Home, G, L);
            Assert.Equal(TripKind.ParkReskinInsert, r.Kind);
            Assert.True(r.Reskins);
            Assert.Equal(L, r.ParkedSystem);
            Assert.Equal(G, r.RestoredSystem);
            Assert.Equal(G, r.LoadedAfter);
            Assert.Equal(ArrivalReference.ProxyStar, r.ArrivalReference);
        }

        [Fact]
        public void HomeToGenerated_WithNothingLoaded_ReskinsAndParksNothing()
        {
            foreach (Vbid? nothing in new[] { null, Home })
            {
                TripRoute r = TripRoute.Classify(Home, G, nothing);
                Assert.Equal(TripKind.ParkReskinInsert, r.Kind);
                Assert.Null(r.LoadedSystem);
                Assert.Null(r.ParkedSystem);
                Assert.Equal(G, r.LoadedAfter);
            }
        }

        [Fact]
        public void LoadedToHome_InsertsAtKerbolAndKeepsTheLoadedSystem()
        {
            TripRoute r = TripRoute.Classify(L, Home, L);
            Assert.Equal(TripKind.Insert, r.Kind);
            Assert.Null(r.ParkedSystem);
            Assert.Equal(L, r.LoadedAfter);
            Assert.True(r.DestinationIsHome);
            Assert.Equal(ArrivalReference.HomeStar, r.ArrivalReference);
            // A home id from the plugin's own seed is home, whatever form it takes.
            Assert.Equal(TripKind.Insert, TripRoute.Classify(L, HomeSystem.Id(Seed), L).Kind);
        }

        [Fact]
        public void LoadedToOther_ParksTheLoadedSystem()
        {
            TripRoute r = TripRoute.Classify(L, G, L);
            Assert.Equal(TripKind.ParkReskinInsert, r.Kind);
            Assert.Equal(L, r.ParkedSystem);
            Assert.Equal(G, r.RestoredSystem);
            Assert.Equal(G, r.LoadedAfter);
            Assert.False(r.OriginIsHome);
        }

        [Fact]
        public void SameSystem_IsRefused()
        {
            TripRoute home = TripRoute.Classify(Home, Home, L);
            Assert.Equal(TripKind.Refused, home.Kind);
            Assert.Equal("The destination is the system you are in.", home.RefusalReason);
            Assert.False(home.Reskins);
            Assert.Null(home.ParkedSystem);
            Assert.Equal(L, home.LoadedAfter);

            TripRoute loaded = TripRoute.Classify(L, L, L);
            Assert.True(loaded.IsRefused);
            Assert.Equal(TripRoute.SameSystemReason, loaded.RefusalReason);
            // Home with another seed's id is still home.
            Assert.True(TripRoute.Classify(Home, HomeSystem.Id(1), null).IsRefused);
            Assert.Equal(TripRoute.SameSystemReason, TripRoute.Classify(Home, HomeSystem.Id(1), null).RefusalReason);
        }

        [Fact]
        public void BadDestinationsAndInconsistentOrigins_AreRefusedWithAReason()
        {
            Assert.Equal(TripRoute.NotAStarReason, TripRoute.Classify(Home, G.Child(2), L).RefusalReason);
            var otherGalaxy = new Vbid(Seed + 1, new SectorCoord(1, 0, 0), 7);
            Assert.Equal(TripRoute.OtherGalaxyReason, TripRoute.Classify(Home, otherGalaxy, L).RefusalReason);
            // The vessel orbits a generated star that is not the loaded one: the inputs disagree.
            Assert.Equal(TripRoute.OriginNotLoadedReason, TripRoute.Classify(G, Home, L).RefusalReason);
            Assert.Equal(TripRoute.OriginNotLoadedReason, TripRoute.Classify(L, G, null).RefusalReason);
            Assert.All(new[]
            {
                TripRoute.Classify(Home, G.Child(2), L), TripRoute.Classify(G, Home, L),
            }, r => Assert.Equal(TripKind.Refused, r.Kind));
        }

        [Fact]
        public void NullsAndBodyOrigins_Throw()
        {
            Assert.Throws<ArgumentNullException>(() => TripRoute.Classify(null!, G, L));
            Assert.Throws<ArgumentNullException>(() => TripRoute.Classify(Home, null!, L));
            Assert.Throws<ArgumentException>(() => TripRoute.Classify(L.Child(0), G, L));
        }
    }
}
