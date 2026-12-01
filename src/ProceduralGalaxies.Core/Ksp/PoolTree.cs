using System;
using System.Collections.Generic;

namespace ProceduralGalaxies.Core.Ksp
{
    public enum PoolSlotKind
    {
        ProxyStar,
        CompanionStar,
        Planet,
        Moon,
    }

    /// <summary>One placeholder body in the pool. Its parent never changes, so the KSP body tree is fixed.</summary>
    public sealed class PoolSlotDef
    {
        public PoolSlotDef(int index, PoolSlotKind kind, int parent)
        {
            Index = index;
            Kind = kind;
            Parent = parent;
        }

        /// <summary>0-based slot number; the plugin names the body "PGSlot" + two digits.</summary>
        public int Index { get; }
        public PoolSlotKind Kind { get; }
        /// <summary>Parent slot, or -1 for the ProxyStar (which orbits Kerbol).</summary>
        public int Parent { get; }
    }

    /// <summary>
    /// The shape of the body pool: one ProxyStar, an optional companion-star slot, planet slots under the ProxyStar, and
    /// a fixed number of moon slots under each planet slot. Saves reference bodies by index, so any change to this tree
    /// is a new <see cref="Version"/>. Slots are listed parents first.
    /// </summary>
    public sealed class PoolTree
    {
        /// <summary>
        /// Version 2: 1 ProxyStar, 1 companion star, 12 planets, 30 moons. Version 1 was the M1 spike (ProxyStar + one planet).
        /// </summary>
        public const int StandardVersion = 2;

        /// <summary>
        /// Moon slots per planet slot, largest first. Sized from 20 000 mapped systems (GoldenCheck --validate sample):
        /// at most 10 planets, 8 moons on one planet, 24 moons in a system; this keeps 99.99 % of moons.
        /// </summary>
        public static readonly int[] StandardMoonCapacities = { 8, 8, 5, 4, 2, 1, 1, 1, 0, 0, 0, 0 };

        private readonly PoolSlotDef[] _slots;
        private readonly int[] _moonCapacity;

        public PoolTree(int version, bool companionSlot, IReadOnlyList<int> moonCapacities)
        {
            if (moonCapacities == null) throw new ArgumentNullException(nameof(moonCapacities));
            Version = version;
            var slots = new List<PoolSlotDef> { new PoolSlotDef(0, PoolSlotKind.ProxyStar, -1) };
            if (companionSlot) slots.Add(new PoolSlotDef(slots.Count, PoolSlotKind.CompanionStar, 0));
            var planetSlots = new List<int>();
            foreach (int _ in moonCapacities)
            {
                planetSlots.Add(slots.Count);
                slots.Add(new PoolSlotDef(slots.Count, PoolSlotKind.Planet, 0));
            }
            _moonCapacity = new int[slots.Count + Sum(moonCapacities)];
            for (int p = 0; p < moonCapacities.Count; p++)
            {
                if (moonCapacities[p] < 0) throw new ArgumentOutOfRangeException(nameof(moonCapacities));
                _moonCapacity[planetSlots[p]] = moonCapacities[p];
                for (int m = 0; m < moonCapacities[p]; m++) slots.Add(new PoolSlotDef(slots.Count, PoolSlotKind.Moon, planetSlots[p]));
            }
            _slots = slots.ToArray();
            Array.Resize(ref _moonCapacity, _slots.Length);
        }

        public static PoolTree Standard { get; } = new PoolTree(StandardVersion, true, StandardMoonCapacities);

        public int Version { get; }
        public IReadOnlyList<PoolSlotDef> Slots => _slots;
        public int Count => _slots.Length;

        /// <summary>Moon slots under a planet slot (0 for other slots).</summary>
        public int MoonCapacity(int slot) => _moonCapacity[slot];

        /// <summary>Limits the mapper should respect for this tree.</summary>
        public PoolLimits Limits(double proxySphereOfInfluenceM)
        {
            int planets = 0, maxPerPlanet = 0, moons = 0;
            foreach (var s in _slots)
            {
                if (s.Kind == PoolSlotKind.Planet) { planets++; maxPerPlanet = Math.Max(maxPerPlanet, _moonCapacity[s.Index]); }
                if (s.Kind == PoolSlotKind.Moon) moons++;
            }
            return new PoolLimits(planets, moons, maxPerPlanet, proxySphereOfInfluenceM);
        }

        private static int Sum(IReadOnlyList<int> xs)
        {
            int s = 0;
            foreach (int x in xs) s += x;
            return s;
        }
    }

    /// <summary>A body placed on a slot.</summary>
    public readonly struct SlotPlacement
    {
        public SlotPlacement(int slot, KspBodySpec body)
        {
            Slot = slot;
            Body = body;
        }

        public int Slot { get; }
        public KspBodySpec Body { get; }
    }

    /// <summary>Which body goes on which slot, plus what did not fit.</summary>
    public sealed class SlotPlan
    {
        internal SlotPlan(IReadOnlyList<SlotPlacement> placements, IReadOnlyList<MaterializeIssue> dropped)
        {
            Placements = placements;
            Dropped = dropped;
        }

        /// <summary>In slot order, so parents come before their children.</summary>
        public IReadOnlyList<SlotPlacement> Placements { get; }
        public IReadOnlyList<MaterializeIssue> Dropped { get; }
    }

    /// <summary>
    /// Places a <see cref="MaterializeSpec"/> on a <see cref="PoolTree"/>. Pure and deterministic.
    /// <para>Planets with the most moons take the planet slots with the most moon slots (ties keep orbit order), which keeps
    /// the most moons possible on a fixed tree. Moons fill their planet's slots innermost first. Every body that does not
    /// fit is reported, never silently lost.</para>
    /// </summary>
    public static class SlotAssigner
    {
        public static SlotPlan Assign(MaterializeSpec spec, PoolTree tree)
        {
            if (spec == null) throw new ArgumentNullException(nameof(spec));
            if (tree == null) throw new ArgumentNullException(nameof(tree));
            var placed = new SortedDictionary<int, KspBodySpec>();
            var dropped = new List<MaterializeIssue>();
            var bodies = spec.Bodies;

            var star = bodies.Count > 0 && bodies[0].Role == KspBodyRole.Star ? bodies[0] : throw new ArgumentException("The spec has no root star.", nameof(spec));
            placed[0] = star;

            var free = new Queue<int>();
            foreach (var s in tree.Slots) if (s.Kind == PoolSlotKind.CompanionStar) free.Enqueue(s.Index);
            foreach (var b in bodies)
            {
                if (b.Role != KspBodyRole.CompanionStar) continue;
                if (free.Count > 0) placed[free.Dequeue()] = b;
                else dropped.Add(new MaterializeIssue(b.Id, IssueSeverity.Dropped, "The pool has no companion-star slot."));
            }

            // Planets, largest moon count first; a stable sort keeps orbit order among equals.
            var planets = new List<(KspBodySpec body, List<KspBodySpec> moons, int order)>();
            foreach (var b in bodies)
                if (b.Role == KspBodyRole.Planet) planets.Add((b, new List<KspBodySpec>(), planets.Count));
            foreach (var b in bodies)
            {
                if (b.Role != KspBodyRole.Moon) continue;
                int p = planets.FindIndex(x => x.body.Id.Equals(b.Parent));
                if (p >= 0) planets[p].moons.Add(b);
                else dropped.Add(new MaterializeIssue(b.Id, IssueSeverity.Dropped, "Its planet is not in the spec."));
            }
            foreach (var p in planets) p.moons.Sort((a, c) => a.Orbit!.SemiMajorAxisM.CompareTo(c.Orbit!.SemiMajorAxisM));
            var byDemand = new List<(KspBodySpec body, List<KspBodySpec> moons, int order)>(planets);
            byDemand.Sort((a, c) => a.moons.Count != c.moons.Count ? c.moons.Count.CompareTo(a.moons.Count) : a.order.CompareTo(c.order));

            var planetSlots = new List<int>();
            foreach (var s in tree.Slots) if (s.Kind == PoolSlotKind.Planet) planetSlots.Add(s.Index);
            var bySize = new List<int>(planetSlots);
            bySize.Sort((a, c) => tree.MoonCapacity(a) != tree.MoonCapacity(c) ? tree.MoonCapacity(c).CompareTo(tree.MoonCapacity(a)) : a.CompareTo(c));

            for (int i = 0; i < byDemand.Count; i++)
            {
                var (planet, moons, _) = byDemand[i];
                if (i >= bySize.Count)
                {
                    dropped.Add(new MaterializeIssue(planet.Id, IssueSeverity.Dropped, "The pool has no free planet slot."));
                    foreach (var m in moons) dropped.Add(new MaterializeIssue(m.Id, IssueSeverity.Dropped, "Its planet has no slot."));
                    continue;
                }
                int slot = bySize[i];
                placed[slot] = planet;
                var moonSlots = new List<int>();
                foreach (var s in tree.Slots) if (s.Kind == PoolSlotKind.Moon && s.Parent == slot) moonSlots.Add(s.Index);
                for (int m = 0; m < moons.Count; m++)
                {
                    if (m < moonSlots.Count) placed[moonSlots[m]] = moons[m];
                    else dropped.Add(new MaterializeIssue(moons[m].Id, IssueSeverity.Dropped, "Its planet's slot has no free moon slot."));
                }
            }

            var list = new List<SlotPlacement>(placed.Count);
            foreach (var kv in placed) list.Add(new SlotPlacement(kv.Key, kv.Value));
            return new SlotPlan(list, dropped);
        }
    }
}
