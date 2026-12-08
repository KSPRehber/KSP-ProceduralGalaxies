using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Ksp;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Systems
{
    /// <summary>Layout v3 (docs/double-pool-plan.md §2): group 0 is v2 unchanged, group 1 mirrors it 40 slots on.</summary>
    public class PoolTableTests
    {
        /// <summary>Layout v2 as it shipped (PoolLayout.cs before v3): role per slot. Group 0 must stay exactly this.</summary>
        private static readonly SlotRole[] V2 = BuildV2();

        private static SlotRole[] BuildV2()
        {
            var r = new List<SlotRole> { SlotRole.ProxyStar, SlotRole.Planet, SlotRole.CompanionStar };
            for (int i = 0; i < 7; i++) r.Add(SlotRole.Planet);
            for (int i = 0; i < 2; i++) r.Add(SlotRole.OceanPlanet);
            for (int i = 0; i < 8; i++) r.Add(SlotRole.GiantPlanet);
            for (int i = 0; i < 20; i++) r.Add(SlotRole.Moon);
            return r.ToArray();
        }

        [Fact]
        public void Full_IsEightySlots_InTwoGroupsOfForty()
        {
            Assert.Equal(4, PoolTable.Version);
            Assert.Equal(40, PoolTable.GroupSize);
            Assert.Equal(80, PoolTable.Full.Count);
            for (int i = 0; i < PoolTable.Full.Count; i++)
            {
                SlotDefinition d = PoolTable.Full[i];
                Assert.Equal(i, d.Slot); // PoolRegistry.Get(slot) indexes the list by slot number
                Assert.Equal(i / 40, d.Group);
                Assert.Equal(i % 40, d.GroupSlot);
            }
        }

        [Fact]
        public void GroupZero_IsLayoutV2_Unchanged()
        {
            for (int i = 0; i < 40; i++)
            {
                SlotDefinition d = PoolTable.Full[i];
                Assert.Equal(V2[i], d.Role);
                Assert.Equal(i == 0 ? -1 : 0, d.ParentSlot);
                Assert.Equal("PGSlot" + i.ToString("00"), d.InternalName);
            }
            // v1 (ProxyStar, Planet) is still the first two slots.
            Assert.Equal(SlotRole.ProxyStar, PoolTable.Full[0].Role);
            Assert.Equal(SlotRole.Planet, PoolTable.Full[1].Role);
        }

        [Fact]
        public void GroupOne_MirrorsGroupZero_OffsetByForty()
        {
            for (int i = 0; i < 40; i++)
            {
                SlotDefinition a = PoolTable.Full[i], b = PoolTable.Full[i + 40];
                Assert.Equal(1, b.Group);
                Assert.Equal(a.GroupSlot, b.GroupSlot);
                Assert.Equal(a.Role, b.Role);
                Assert.Equal(a.IsStar, b.IsStar);
                Assert.Equal(a.ParentSlot < 0 ? -1 : a.ParentSlot + 40, b.ParentSlot);
                Assert.Equal("PGSlot" + (i + 40).ToString("00"), b.InternalName);
            }
            // The plan's table: 40 ProxyStar, 42 companion, 50-51 ocean, 52-59 giants, 60-79 moons, the rest planets.
            Assert.Equal(SlotRole.ProxyStar, PoolTable.Full[40].Role);
            Assert.Equal(-1, PoolTable.Full[40].ParentSlot);
            Assert.Equal(SlotRole.CompanionStar, PoolTable.Full[42].Role);
            Assert.Equal(SlotRole.OceanPlanet, PoolTable.Full[50].Role);
            Assert.Equal(SlotRole.GiantPlanet, PoolTable.Full[59].Role);
            Assert.Equal(SlotRole.Moon, PoolTable.Full[60].Role);
            Assert.Equal(SlotRole.Moon, PoolTable.Full[79].Role);
        }

        [Fact]
        public void InEachGroup_PlanetsComeBeforeMoons_AndParentsBeforeChildren()
        {
            foreach (SlotDefinition d in PoolTable.Full)
            {
                if (d.ParentSlot >= 0) Assert.True(d.ParentSlot < d.Slot);
                if (d.Role != SlotRole.Moon) continue;
                foreach (SlotDefinition o in PoolTable.Full)
                    if (o.Group == d.Group && o.Role != SlotRole.Moon) Assert.True(o.Slot < d.Slot);
            }
        }

        [Fact]
        public void LimitsPerGroup_AreTheDefault_NotTheWholePool()
        {
            PoolLimits want = PoolLimits.Default;
            for (int g = 0; g < PoolTable.MaxGroups; g++)
            {
                PoolLimits l = PoolTable.Limits(PoolTable.Full, g, 4e12);
                Assert.Equal(want.MaxGiantPlanets, l.MaxGiantPlanets);
                Assert.Equal(want.MaxSolidPlanets, l.MaxSolidPlanets);
                Assert.Equal(want.MaxOceanPlanets, l.MaxOceanPlanets);
                Assert.Equal(want.MaxMoons, l.MaxMoons);
                Assert.Equal(want.MaxCompanions, l.MaxCompanions);
                Assert.Equal(want.ProxySphereOfInfluenceM, l.ProxySphereOfInfluenceM);
            }
            // A one-group pool (PG_POOL_GROUPS=1) maps the same way.
            PoolLimits one = PoolTable.Limits(PoolTable.Build(40, 1), 0, 4e12);
            Assert.Equal(want.MaxMoons, one.MaxMoons);
            Assert.Equal(want.MaxPlanets, one.MaxPlanets);
        }

        [Fact]
        public void IsPrefix_AcceptsVersionsOneToThree()
        {
            Assert.False(PoolTable.IsPrefix(0));
            Assert.False(PoolTable.IsPrefix(-1));
            Assert.True(PoolTable.IsPrefix(1));
            Assert.True(PoolTable.IsPrefix(2));
            Assert.True(PoolTable.IsPrefix(3));
            Assert.True(PoolTable.IsPrefix(4));
            Assert.False(PoolTable.IsPrefix(5));
        }

        [Fact]
        public void Truncated_KeepsNSlotsPerGroup_AndGroupOneStartsAtN()
        {
            IReadOnlyList<SlotDefinition> t = PoolTable.Build(12, 2);
            Assert.Equal(24, t.Count);
            for (int i = 0; i < 12; i++)
            {
                Assert.Equal(PoolTable.Full[i].Role, t[i].Role);
                Assert.Equal(PoolTable.Full[i].Role, t[i + 12].Role);
                Assert.Equal(i, t[i + 12].GroupSlot);
                Assert.Equal(i + 12, t[i + 12].Slot);
                Assert.Equal(i == 0 ? -1 : 12, t[i + 12].ParentSlot);
            }
            Assert.Equal("PGSlot12", t[12].InternalName); // names differ from the full layout's group 1
            Assert.Equal(SlotRole.ProxyStar, t[12].Role);

            PoolLimits l = PoolTable.Limits(t, 0, 4e12);
            Assert.Equal(1, l.MaxCompanions);
            Assert.Equal(2, l.MaxOceanPlanets);
            Assert.Equal(0, l.MaxMoons);
            Assert.Equal(8, l.MaxSolidPlanets);

            IReadOnlyList<SlotDefinition> one = PoolTable.Build(40, 1);
            Assert.Equal(40, one.Count);
            foreach (SlotDefinition d in one) Assert.Equal(0, d.Group);
        }

        [Fact]
        public void Build_RefusesSizesOutsideTheTable()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => PoolTable.Build(1, 2));
            Assert.Throws<ArgumentOutOfRangeException>(() => PoolTable.Build(41, 2));
            Assert.Throws<ArgumentOutOfRangeException>(() => PoolTable.Build(40, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => PoolTable.Build(40, 3));
        }
    }
}
