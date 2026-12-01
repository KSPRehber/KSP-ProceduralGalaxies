using System.Collections.Generic;
using System.Linq;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Systems;
using ProceduralGalaxies.GoldenCheck;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Systems
{
    public class PoolTreeTests
    {
        [Fact]
        public void StandardTree_HasTheAgreedShape()
        {
            var t = PoolTree.Standard;
            Assert.Equal(2, t.Version);
            Assert.Equal(44, t.Count);
            Assert.Equal(PoolSlotKind.ProxyStar, t.Slots[0].Kind);
            Assert.Equal(-1, t.Slots[0].Parent);
            Assert.Single(t.Slots, s => s.Kind == PoolSlotKind.CompanionStar);
            Assert.Equal(12, t.Slots.Count(s => s.Kind == PoolSlotKind.Planet));
            Assert.Equal(30, t.Slots.Count(s => s.Kind == PoolSlotKind.Moon));
            for (int i = 0; i < t.Count; i++)
            {
                Assert.Equal(i, t.Slots[i].Index);
                if (i > 0) Assert.InRange(t.Slots[i].Parent, 0, i - 1); // parents first
                if (t.Slots[i].Kind == PoolSlotKind.Moon) Assert.Equal(PoolSlotKind.Planet, t.Slots[t.Slots[i].Parent].Kind);
                if (t.Slots[i].Kind == PoolSlotKind.Planet)
                    Assert.Equal(t.MoonCapacity(i), t.Slots.Count(s => s.Parent == i && s.Kind == PoolSlotKind.Moon));
            }
            var limits = t.Limits(4e12);
            Assert.Equal(12, limits.MaxPlanets);
            Assert.Equal(30, limits.MaxMoons);
            Assert.Equal(8, limits.MaxMoonsPerPlanet);
        }

        [Fact]
        public void Assign_KeepsTheTreeConsistentAndAlmostEveryBody()
        {
            var tree = PoolTree.Standard;
            var systems = new SystemGenerator(GalaxyParameters.Default);
            var mapper = new KspMapper(ScaleProfile.Stock, tree.Limits(4e12));
            int bodies = 0, placedTotal = 0;
            foreach (var star in Validate.SampleStars(0xDEADBEEF, 3000))
            {
                var spec = mapper.Map(systems.Generate(star));
                var plan = SlotAssigner.Assign(spec, tree);
                bodies += spec.Bodies.Count;
                placedTotal += plan.Placements.Count;
                Assert.Equal(spec.Bodies.Count, plan.Placements.Count + plan.Dropped.Count);
                Assert.Equal(plan.Placements.Count, plan.Placements.Select(p => p.Slot).Distinct().Count());
                Assert.Equal(0, plan.Placements[0].Slot);
                Assert.Equal(KspBodyRole.Star, plan.Placements[0].Body.Role);
                var bySlot = plan.Placements.ToDictionary(p => p.Slot, p => p.Body);
                for (int i = 1; i < plan.Placements.Count; i++) Assert.True(plan.Placements[i - 1].Slot < plan.Placements[i].Slot);
                foreach (var p in plan.Placements.Skip(1))
                {
                    var def = tree.Slots[p.Slot];
                    var kind = p.Body.Role switch
                    {
                        KspBodyRole.Planet => PoolSlotKind.Planet,
                        KspBodyRole.Moon => PoolSlotKind.Moon,
                        _ => PoolSlotKind.CompanionStar,
                    };
                    Assert.Equal(kind, def.Kind);
                    // The slot's parent holds the body's parent.
                    Assert.Equal(p.Body.Parent, bySlot[def.Parent].Id);
                }
            }
            Assert.True(placedTotal >= 0.999 * bodies, placedTotal + " of " + bodies);
        }

        [Fact]
        public void Assign_GivesTheBiggestMoonSystemsTheBiggestSlots_AndReportsWhatDoesNotFit()
        {
            var systems = new SystemGenerator(GalaxyParameters.Default);
            var mapper = new KspMapper(ScaleProfile.Stock, PoolLimits.Default);
            // A tiny tree: two planet slots with 1 and 3 moon slots, no companion slot.
            var tiny = new PoolTree(99, false, new[] { 1, 3 });
            foreach (var star in Validate.SampleStars(7, 2000))
            {
                var spec = mapper.Map(systems.Generate(star));
                var planets = spec.Bodies.Where(b => b.Role == KspBodyRole.Planet).ToList();
                if (planets.Count < 3) continue;
                var moonsOf = planets.ToDictionary(p => p.Id, p => spec.Bodies.Count(m => m.Role == KspBodyRole.Moon && m.Parent!.Equals(p.Id)));
                if (moonsOf.Values.Max() < 2) continue;
                var plan = SlotAssigner.Assign(spec, tiny);
                var onBig = plan.Placements.Single(p => p.Slot == 2).Body; // slot 1 has 1 moon slot, slot 2 has 3
                Assert.Equal(moonsOf.Values.Max(), moonsOf[onBig.Id]);
                Assert.Contains(plan.Dropped, d => d.Message.Contains("planet slot"));
                if (spec.Bodies.Any(b => b.Role == KspBodyRole.CompanionStar))
                    Assert.Contains(plan.Dropped, d => d.Message.Contains("companion-star slot"));
                return;
            }
            Assert.Fail("no suitable system in the sample");
        }
    }
}
