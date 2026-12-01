using System;
using System.Collections.Generic;

namespace ProceduralGalaxies.Pool
{
    public enum SlotRole
    {
        ProxyStar,
        Planet,
        Moon,
        /// <summary>A second star orbiting the ProxyStar (a Sun clone like the ProxyStar).</summary>
        CompanionStar,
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
        /// <summary>
        /// The pool's shape comes from Core's <see cref="Core.Ksp.PoolTree.Standard"/>: version 2 is 1 ProxyStar, 1 companion
        /// star, 12 planets and 30 moons (44 slots). Version 1 was the M1 spike (ProxyStar + one planet); its saves do not
        /// load into version 2.
        /// </summary>
        public const int Version = Core.Ksp.PoolTree.StandardVersion;

        /// <summary>True for the slots that are stars (cloned from the Sun).</summary>
        public static bool IsStar(SlotRole role) => role == SlotRole.ProxyStar || role == SlotRole.CompanionStar;

        /// <summary>Default distance of the ProxyStar from Kerbol (research 09 §5).</summary>
        public const double DefaultProxyDistanceM = 1e13;

        /// <summary>
        /// Distance of the ProxyStar from Kerbol. The environment variable <c>PG_PROXY_DISTANCE</c> (metres) overrides it
        /// for the M2 distance sweep (1e12–1e14 m); it is read once, before the pool is injected. Saves made with an
        /// override are only for that test: vessels around the ProxyStar would sit elsewhere with another distance.
        /// </summary>
        public static readonly double ProxyDistanceM = ReadProxyDistance();

        /// <summary>Explicit ProxyStar SOI: 4e12 m, and never above 0.4 × the distance (so it cannot reach Kerbol).</summary>
        public static readonly double ProxySphereOfInfluenceM = Math.Min(4e12, 0.4 * ProxyDistanceM);

        private static double ReadProxyDistance()
        {
            string text = Environment.GetEnvironmentVariable("PG_PROXY_DISTANCE");
            if (string.IsNullOrEmpty(text)) return DefaultProxyDistanceM;
            if (double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double d) &&
                d >= 1e11 && d <= 1e15)
            {
                Log.Warn("Pool: ProxyStar distance overridden to " + d.ToString("G4") + " m by PG_PROXY_DISTANCE (test only; saves made " +
                         "this way are not compatible with the default " + DefaultProxyDistanceM.ToString("G4") + " m).");
                return d;
            }
            Log.Error("Pool: PG_PROXY_DISTANCE '" + text + "' is not a distance between 1e11 and 1e15 m; using " + DefaultProxyDistanceM.ToString("G4"));
            return DefaultProxyDistanceM;
        }

        public static readonly IReadOnlyList<SlotDefinition> Slots = Build(Core.Ksp.PoolTree.Standard);

        private static IReadOnlyList<SlotDefinition> Build(Core.Ksp.PoolTree tree)
        {
            var list = new List<SlotDefinition>(tree.Count);
            foreach (Core.Ksp.PoolSlotDef d in tree.Slots)
            {
                SlotRole role;
                switch (d.Kind)
                {
                    case Core.Ksp.PoolSlotKind.ProxyStar: role = SlotRole.ProxyStar; break;
                    case Core.Ksp.PoolSlotKind.CompanionStar: role = SlotRole.CompanionStar; break;
                    case Core.Ksp.PoolSlotKind.Planet: role = SlotRole.Planet; break;
                    default: role = SlotRole.Moon; break;
                }
                list.Add(new SlotDefinition(d.Index, role, d.Parent));
            }
            return list;
        }
    }
}
