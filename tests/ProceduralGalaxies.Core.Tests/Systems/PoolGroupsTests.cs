using System.Collections.Generic;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Systems
{
    /// <summary>The double pool's group rules (docs/double-pool-plan.md DP4-DP6, Q3) and the checks on a saved group.</summary>
    public class PoolGroupsTests
    {
        private const ulong Seed = 0x92678FBC1719A9CBUL;
        private static Vbid Star(int i) => new Vbid(Seed, new SectorCoord(420, 0, 0), i);
        private static Vbid Body(int star, params int[] path) => new Vbid(Seed, new SectorCoord(420, 0, 0), star, path);

        [Fact]
        public void GroupOfSlot_DividesByGroupSize()
        {
            Assert.Equal(0, PoolTable.GroupOfSlot(0, 40));
            Assert.Equal(0, PoolTable.GroupOfSlot(39, 40));
            Assert.Equal(1, PoolTable.GroupOfSlot(40, 40));
            Assert.Equal(1, PoolTable.GroupOfSlot(79, 40));
            Assert.Equal(-1, PoolTable.GroupOfSlot(-1, 40));
            // PG_POOL_SLOTS=12: group 1 starts at slot 12.
            Assert.Equal(1, PoolTable.GroupOfSlot(12, 12));
            // Every slot of the full table agrees with its definition.
            foreach (SlotDefinition d in PoolTable.Full) Assert.Equal(d.Group, PoolTable.GroupOfSlot(d.Slot, PoolTable.GroupSize));
            foreach (SlotDefinition d in PoolTable.Build(7, 2)) Assert.Equal(d.Group, PoolTable.GroupOfSlot(d.Slot, 7));
        }

        [Fact]
        public void GroupShowing_FindsTheGroup_OrMinusOne()
        {
            var systems = new Vbid?[] { Star(1), Star(2) };
            Assert.Equal(0, PoolGroups.GroupShowing(systems, Star(1)));
            Assert.Equal(1, PoolGroups.GroupShowing(systems, Star(2)));
            Assert.Equal(-1, PoolGroups.GroupShowing(systems, Star(3)));
            Assert.Equal(-1, PoolGroups.GroupShowing(systems, null));
            Assert.Equal(-1, PoolGroups.GroupShowing(new Vbid?[] { null, null }, Star(1)));
        }

        [Fact]
        public void WhyNotShow_RefusesTheOtherGroupsSystem_DP4()
        {
            var systems = new Vbid?[] { Star(1), null };
            Assert.Null(PoolGroups.WhyNotShow(systems, 1, Star(2)));
            Assert.Null(PoolGroups.WhyNotShow(systems, 0, Star(1))); // the same group again: a re-apply
            Assert.Null(PoolGroups.WhyNotShow(systems, 0, Star(2)));
            Assert.Contains("group 0", PoolGroups.WhyNotShow(systems, 1, Star(1)));
            Assert.NotNull(PoolGroups.WhyNotShow(systems, 2, Star(2)));
            Assert.NotNull(PoolGroups.WhyNotShow(systems, -1, Star(2)));
            Assert.NotNull(PoolGroups.WhyNotShow(systems, 1, null));
        }

        [Fact]
        public void NextLoadOrder_IsOneMoreThanAny()
        {
            Assert.Equal(1, PoolGroups.NextLoadOrder(new long[] { 0, 0 }));
            Assert.Equal(8, PoolGroups.NextLoadOrder(new long[] { 7, 3 }));
            Assert.Equal(8, PoolGroups.NextLoadOrder(new long[] { 3, 7 }));
        }

        [Fact]
        public void Choose_EmptyGroup_ThenNoVessels_ThenOlder_NeverHere()
        {
            var none = new[] { false, false };
            // Both empty: the lower group.
            Assert.Equal(0, PoolGroups.Choose(new Vbid?[] { null, null }, new long[] { 0, 0 }, none, -1));
            // One empty: that one, wherever it is.
            Assert.Equal(1, PoolGroups.Choose(new Vbid?[] { Star(1), null }, new long[] { 1, 0 }, new[] { false, false }, -1));
            Assert.Equal(0, PoolGroups.Choose(new Vbid?[] { null, Star(1) }, new long[] { 0, 1 }, new[] { false, true }, -1));
            // Both loaded: the one holding no vessels, even if loaded later.
            Assert.Equal(1, PoolGroups.Choose(new Vbid?[] { Star(1), Star(2) }, new long[] { 1, 2 }, new[] { true, false }, -1));
            // Both hold vessels: the one loaded longer ago.
            Assert.Equal(1, PoolGroups.Choose(new Vbid?[] { Star(1), Star(2) }, new long[] { 5, 4 }, new[] { true, true }, -1));
            Assert.Equal(0, PoolGroups.Choose(new Vbid?[] { Star(1), Star(2) }, new long[] { 4, 5 }, new[] { true, true }, -1));
            // Never the here group, even when it is the older or the empty-handed one.
            Assert.Equal(1, PoolGroups.Choose(new Vbid?[] { Star(1), Star(2) }, new long[] { 4, 5 }, new[] { false, true }, 0));
            Assert.Equal(0, PoolGroups.Choose(new Vbid?[] { Star(1), null }, new long[] { 9, 0 }, new[] { true, false }, 1));
            // One group only, and it is here: nothing can take a new system.
            Assert.Equal(-1, PoolGroups.Choose(new Vbid?[] { Star(1) }, new long[] { 1 }, new[] { true }, 0));
        }

        [Fact]
        public void HereSourceFor_VesselInFlight_MapTargetInMapViewAndTrackingStation_ElseHome()
        {
            Assert.Equal(HereSource.ActiveVessel, PoolGroups.HereSourceFor(flight: true, mapView: false, trackingStation: false));
            Assert.Equal(HereSource.MapTarget, PoolGroups.HereSourceFor(flight: true, mapView: true, trackingStation: false));
            Assert.Equal(HereSource.MapTarget, PoolGroups.HereSourceFor(flight: false, mapView: false, trackingStation: true));
            Assert.Equal(HereSource.Home, PoolGroups.HereSourceFor(flight: false, mapView: false, trackingStation: false));
            // Map view is a flight thing: the flag alone does not make the Space Center look at a map target.
            Assert.Equal(HereSource.Home, PoolGroups.HereSourceFor(flight: false, mapView: true, trackingStation: false));
        }

        [Fact]
        public void There_IsTheOtherGroup_NoneAtHome()
        {
            Assert.Equal(1, PoolGroups.There(0, 2));
            Assert.Equal(0, PoolGroups.There(1, 2));
            Assert.Equal(-1, PoolGroups.There(-1, 2)); // home: both groups are "there"
            Assert.Equal(-1, PoolGroups.There(0, 1));  // PG_POOL_GROUPS=1: no other group
            Assert.Equal(-1, PoolGroups.There(2, 2));
        }

        [Fact]
        public void LoadGroupFor_KeepsTheShowingGroup_ElseChooses()
        {
            var systems = new Vbid?[] { Star(1), null };
            var orders = new long[] { 3, 0 };
            var holds = new[] { true, false };
            // Already shown: that group, even when it is here (nothing is loaded).
            Assert.Equal(0, PoolGroups.LoadGroupFor(Star(1), systems, orders, holds, here: 0));
            // A new system with the player in group 0 (flight): the there group.
            Assert.Equal(1, PoolGroups.LoadGroupFor(Star(2), systems, orders, holds, here: 0));
            // At home: the empty group.
            Assert.Equal(1, PoolGroups.LoadGroupFor(Star(2), systems, orders, holds, here: -1));
            // Both loaded, the player in group 1: group 0 whatever its vessels or age (the rule never takes the here group).
            var both = new Vbid?[] { Star(1), Star(3) };
            Assert.Equal(0, PoolGroups.LoadGroupFor(Star(2), both, new long[] { 9, 1 }, new[] { true, false }, here: 1));
            // Sticky (Q7): the group the system last used, when it is empty and not here.
            Assert.Equal(1, PoolGroups.LoadGroupFor(Star(2), new Vbid?[] { null, null }, new long[] { 0, 0 }, new[] { false, false }, -1, preferred: 1));
            // ...but not when the player is in it.
            Assert.Equal(0, PoolGroups.LoadGroupFor(Star(2), new Vbid?[] { null, null }, new long[] { 0, 0 }, new[] { false, false }, 1, preferred: 1));
            // One group only and the player in it (PG_POOL_GROUPS=1 in flight): no group.
            Assert.Equal(-1, PoolGroups.LoadGroupFor(Star(2), new Vbid?[] { Star(1) }, new long[] { 1 }, new[] { true }, here: 0));
        }

        [Fact]
        public void LeftKspNotice_NamesTheSystemAndItsParkedVessels()
        {
            Assert.Equal("Hjalmar's Star left KSP.", PoolGroups.LeftKspNotice("Hjalmar's Star", 0));
            Assert.Equal("Hjalmar's Star left KSP; its vessel is parked and comes back when you load it again.",
                PoolGroups.LeftKspNotice("Hjalmar's Star", 1));
            Assert.Equal("Hjalmar's Star left KSP; its 3 vessels are parked and come back when you load it again.",
                PoolGroups.LeftKspNotice("Hjalmar's Star", 3));
            Assert.Equal("The other system left KSP.", PoolGroups.LeftKspNotice(null, 0));
        }

        [Fact]
        public void Choose_Preferred_WinsOnlyWhenEmptyAndNotHere()
        {
            var none = new[] { false, false };
            Assert.Equal(1, PoolGroups.Choose(new Vbid?[] { null, null }, new long[] { 0, 0 }, none, -1, preferred: 1));
            Assert.Equal(0, PoolGroups.Choose(new Vbid?[] { null, Star(2) }, new long[] { 0, 3 }, none, -1, preferred: 1));
            Assert.Equal(0, PoolGroups.Choose(new Vbid?[] { null, null }, new long[] { 0, 0 }, none, 1, preferred: 1));
        }

        [Fact]
        public void Duplicates_ListsLaterGroupsShowingAnEarlierSystem()
        {
            Assert.Empty(PoolGroups.Duplicates(new Vbid?[] { Star(1), Star(2) }));
            Assert.Empty(PoolGroups.Duplicates(new Vbid?[] { null, null }));
            Assert.Equal(new[] { 1 }, PoolGroups.Duplicates(new Vbid?[] { Star(1), Star(1) }));
            Assert.Equal(new[] { 2 }, PoolGroups.Duplicates(new Vbid?[] { Star(1), null, Star(1) }));
            Assert.Equal(new[] { 1, 2 }, PoolGroups.Duplicates(new Vbid?[] { Star(1), Star(1), Star(1) }));
        }

        private static SavedGroup Group1(Vbid system, params int[] slots)
        {
            var g = new SavedGroup(1) { CurrentSystem = system, StoredSystem = system, LoadOrder = 2 };
            for (int i = 0; i < slots.Length; i++)
            {
                Vbid body = i == 0 ? system : Body(system.StarIndex, i - 1);
                g.SlotMap.Add(new KeyValuePair<int, Vbid>(slots[i], body));
                g.StoredBodies.Add(new KeyValuePair<int, Vbid>(slots[i], body));
            }
            return g;
        }

        [Fact]
        public void Check_AConsistentGroup_HasNoProblems()
        {
            SavedGroupCheck c = PoolGroups.Check(Group1(Star(7), 40, 41, 52), 40);
            Assert.Empty(c.Problems);
            Assert.True(c.StoredUsable);
            Assert.Equal(3, c.SlotMap.Count);
            Assert.Equal(Star(7), c.SlotMap[40]);
        }

        [Fact]
        public void Check_SlotMapEntryOutsideTheGroup_IsDropped()
        {
            SavedGroup g = Group1(Star(7), 40, 41);
            g.SlotMap.Add(new KeyValuePair<int, Vbid>(3, Body(9, 0)));
            SavedGroupCheck c = PoolGroups.Check(g, 40);
            Assert.False(c.SlotMap.ContainsKey(3));
            Assert.Equal(2, c.SlotMap.Count);
            Assert.True(c.StoredUsable);
            Assert.Single(c.Problems);
            Assert.Contains("not a slot of group 1", c.Problems[0]);
        }

        [Fact]
        public void Check_StoredBodyOutsideTheGroup_MakesTheSystemUnusable()
        {
            SavedGroup g = Group1(Star(7), 40, 1); // a body in group 0's slot 1
            SavedGroupCheck c = PoolGroups.Check(g, 40);
            Assert.False(c.StoredUsable);
            Assert.Contains(c.Problems, p => p.Contains("outside group 1"));
        }

        [Fact]
        public void Check_ReportsTheDisagreementsOfAV2Save_WithoutChangingAnything()
        {
            var g = new SavedGroup(0) { CurrentSystem = Star(3), StoredSystem = Star(4) };
            g.SlotMap.Add(new KeyValuePair<int, Vbid>(0, Star(5)));
            g.StoredBodies.Add(new KeyValuePair<int, Vbid>(0, Star(4)));
            SavedGroupCheck c = PoolGroups.Check(g, 40);
            Assert.True(c.StoredUsable);
            Assert.Equal(Star(5), c.SlotMap[0]);
            Assert.Equal(2, c.Problems.Count);
            Assert.Contains(c.Problems, p => p.StartsWith("currentSystem"));
            Assert.Contains(c.Problems, p => p.StartsWith("SLOTMAP slot 0"));
        }

        [Fact]
        public void Check_UnderPoolSlotsOverride_UsesThatGroupSize()
        {
            // PG_POOL_SLOTS=12: group 1 is slots 12-23, so slot 40 is not in it.
            SavedGroupCheck c = PoolGroups.Check(Group1(Star(7), 12, 13), 12);
            Assert.Empty(c.Problems);
            SavedGroupCheck d = PoolGroups.Check(Group1(Star(7), 40, 41), 12);
            Assert.False(d.StoredUsable);
            Assert.Empty(d.SlotMap);
        }
    }
}
