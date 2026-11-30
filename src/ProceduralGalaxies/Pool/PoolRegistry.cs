using System.Collections.Generic;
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
    /// Main thread only.
    /// </summary>
    public static class PoolRegistry
    {
        private static readonly List<PoolSlot> slots = new List<PoolSlot>();

        static PoolRegistry()
        {
            foreach (var d in PoolLayout.Slots) slots.Add(new PoolSlot(d));
        }

        public static IReadOnlyList<PoolSlot> Slots => slots;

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

        public static bool IsPoolBody(CelestialBody body) => Find(body) != null;
    }
}
