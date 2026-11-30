using System.Collections.Generic;

namespace ProceduralGalaxies.Pool
{
    public enum SlotRole
    {
        ProxyStar,
        Planet,
        Moon,
    }

    /// <summary>One placeholder body appended to the stock system at PSystemSpawn.</summary>
    public sealed class SlotDefinition
    {
        public SlotDefinition(int slot, SlotRole role, int parentSlot)
        {
            Slot = slot;
            Role = role;
            ParentSlot = parentSlot;
        }

        /// <summary>0-based slot number; also the "NN" of the internal name.</summary>
        public int Slot { get; }
        public SlotRole Role { get; }
        /// <summary>Parent slot, or -1 for the ProxyStar (which orbits Kerbol).</summary>
        public int ParentSlot { get; }

        /// <summary>
        /// Fixed internal name used for CelestialBody.bodyName, the GameObject name and transform name.
        /// ASCII letters and digits only (research 03 quirk 13: '_' is unsafe in science IDs). Never renamed at runtime;
        /// players see <c>bodyDisplayName</c> instead.
        /// </summary>
        public string InternalName => "PGSlot" + Slot.ToString("00", System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// The body pool appended after the stock bodies (docs/research/00-SUMMARY.md §4). Saves record
    /// <see cref="Version"/>; any change to slot count, order or roles must bump it, because vessel ORBIT nodes
    /// reference bodies by flightGlobalsIndex.
    /// </summary>
    public static class PoolLayout
    {
        /// <summary>1 = M1 spike layout: one ProxyStar and one planet.</summary>
        public const int Version = 1;

        /// <summary>Distance of the ProxyStar from Kerbol (research 09 §5; M2 sweeps 1e12–1e14 m).</summary>
        public const double ProxyDistanceM = 1e13;

        /// <summary>Explicit ProxyStar SOI, ≤ 0.4 × distance (matches Core PoolLimits.Default).</summary>
        public const double ProxySphereOfInfluenceM = 4e12;

        public static readonly IReadOnlyList<SlotDefinition> Slots = new[]
        {
            new SlotDefinition(0, SlotRole.ProxyStar, -1),
            new SlotDefinition(1, SlotRole.Planet, 0),
        };
    }
}
