using System.Collections.Generic;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;

namespace ProceduralGalaxies.Pool
{
    /// <summary>A pool slot at runtime: its definition, the live CelestialBody, and what it currently shows.</summary>
    public sealed class PoolSlot
    {
        internal PoolSlot(SlotDefinition definition) => Definition = definition;

        public SlotDefinition Definition { get; }

        /// <summary>The live body, set in OnPSystemReady. Null before that or if injection failed.</summary>
        public CelestialBody Body { get; internal set; }

        /// <summary>The virtual body currently shown in this slot, or null while parked (hidden).</summary>
        public Vbid CurrentId { get; internal set; }

        public bool IsParked => CurrentId == null;
    }

    /// <summary>
    /// Runtime registry of pool slots. Populated by the injector (Agent A's PoolInjector) at PSystemSpawn and
    /// OnPSystemReady; read by the reskinner, the swap transaction and the persistence hooks.
    /// <para><see cref="Slots"/> holds every group's slots (layout v3: two groups). Code that shows or loads a system works
    /// on one group (<see cref="SlotsOf"/>, <see cref="ProxyOf"/>); code that hides, checks or looks bodies up works on
    /// all of them. <see cref="FindShowing"/> stays global: a system is shown by at most one group (DP4).</para>
    /// Main thread only.
    /// </summary>
    public static class PoolRegistry
    {
        private static readonly List<PoolSlot> slots = new List<PoolSlot>();
        private static readonly List<PoolSlot>[] groups;

        static PoolRegistry()
        {
            groups = new List<PoolSlot>[PoolLayout.GroupCount];
            for (int g = 0; g < groups.Length; g++) groups[g] = new List<PoolSlot>();
            foreach (var d in PoolLayout.Slots)
            {
                var s = new PoolSlot(d);
                slots.Add(s);
                groups[d.Group].Add(s);
            }
        }

        /// <summary>Every slot of every group, in index order (slot number = position in this list).</summary>
        public static IReadOnlyList<PoolSlot> Slots => slots;

        /// <summary>Number of slot groups this build injected (2, or 1 under <c>PG_POOL_GROUPS=1</c>).</summary>
        public static int GroupCount => groups.Length;

        /// <summary>True once every slot has a live body.</summary>
        public static bool IsReady
        {
            get
            {
                foreach (var s in slots) if (s.Body == null) return false;
                return true;
            }
        }

        public static PoolSlot Get(int slot) => slot >= 0 && slot < slots.Count ? slots[slot] : null;

        public static PoolSlot Find(CelestialBody body)
        {
            if (body == null) return null;
            foreach (var s in slots) if (s.Body == body) return s;
            return null;
        }

        public static PoolSlot FindByName(string internalName)
        {
            foreach (var s in slots) if (s.Definition.InternalName == internalName) return s;
            return null;
        }

        public static PoolSlot FindShowing(Vbid id)
        {
            if (id == null) return null;
            foreach (var s in slots) if (id.Equals(s.CurrentId)) return s;
            return null;
        }

        /// <summary>The slot of <paramref name="group"/> showing <paramref name="id"/>, or null.</summary>
        public static PoolSlot FindShowing(Vbid id, int group)
        {
            if (id == null) return null;
            foreach (var s in SlotsOf(group)) if (id.Equals(s.CurrentId)) return s;
            return null;
        }

        public static bool IsPoolBody(CelestialBody body) => Find(body) != null;

        /// <summary>The group of slot number <paramref name="slot"/>, or -1 when there is no such slot.</summary>
        public static int GroupOf(int slot) => Get(slot)?.Definition.Group ?? -1;

        /// <summary>The group of a pool body, or -1 for any other body (stock, or null).</summary>
        public static int GroupOf(CelestialBody body) => Find(body)?.Definition.Group ?? -1;

        /// <summary>The slots of one group in index order; empty for a group this build does not have.</summary>
        public static IReadOnlyList<PoolSlot> SlotsOf(int group) =>
            group >= 0 && group < groups.Length ? groups[group] : (IReadOnlyList<PoolSlot>)System.Array.Empty<PoolSlot>();

        /// <summary>The ProxyStar slot of one group (its first slot), or null for a group this build does not have.</summary>
        public static PoolSlot ProxyOf(int group)
        {
            foreach (PoolSlot s in SlotsOf(group))
                if (s.Definition.Role == SlotRole.ProxyStar) return s;
            return null;
        }
    }
}
