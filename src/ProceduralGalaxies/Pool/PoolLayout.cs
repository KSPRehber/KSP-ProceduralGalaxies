using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Ksp;

namespace ProceduralGalaxies.Pool
{
    /// <summary>A slot's archetype: what it can show and which stock body it is cloned from (docs/p3-plan.md decision 1).</summary>
    public enum SlotRole
    {
        /// <summary>The system's star. Clone of the Sun.</summary>
        ProxyStar,
        /// <summary>A solid planet, with or without air. Clone of Duna.</summary>
        Planet,
        /// <summary>A moon of any planet slot (re-parented at re-skin). Clone of Duna, so it can have air.</summary>
        Moon,
        /// <summary>An orbiting companion star (visual: no light of its own). Clone of the Sun.</summary>
        CompanionStar,
        /// <summary>An ocean world. Clone of Laythe (ocean sphere, air, no KSC).</summary>
        OceanPlanet,
        /// <summary>A gas or ice giant. Clone of Jool.</summary>
        GiantPlanet,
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
        /// <summary>
        /// Parent slot at spawn, or -1 for the ProxyStar (which orbits Kerbol). Every other slot starts under the ProxyStar;
        /// a moon slot is re-parented to its planet's slot when a system is applied.
        /// </summary>
        public int ParentSlot { get; }

        public bool IsStar => Role == SlotRole.ProxyStar || Role == SlotRole.CompanionStar;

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
        /// 1 = M1 spike layout: one ProxyStar and one planet. 2 = P3: 40 slots by archetype (research 17); its first two
        /// slots are v1's, so a v1 save is a prefix of v2 (<see cref="IsPrefix"/>).
        /// </summary>
        public const int Version = 2;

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

        /// <summary>
        /// Slot counts of layout v2. Planet slots come before moon slots, so stock (which updates bodies in index order)
        /// moves every parent before its moons. Append only: a v1 save stays a prefix.
        /// </summary>
        private static readonly (SlotRole Role, int Count)[] V2 =
        {
            (SlotRole.ProxyStar, 1),     // 0
            (SlotRole.Planet, 1),        // 1 (v1 ends here)
            (SlotRole.CompanionStar, 1), // 2
            (SlotRole.Planet, 7),        // 3-9
            (SlotRole.OceanPlanet, 2),   // 10-11
            (SlotRole.GiantPlanet, 8),   // 12-19
            (SlotRole.Moon, 20),         // 20-39
        };

        /// <summary>
        /// The slots of this build. <c>PG_POOL_SLOTS=N</c> keeps only the first N (test builds measuring startup cost;
        /// saves made that way are test saves).
        /// </summary>
        public static readonly IReadOnlyList<SlotDefinition> Slots = BuildSlots();

        /// <summary>Free slots per archetype, for the mapper.</summary>
        public static PoolLimits Limits => new PoolLimits(Count(SlotRole.GiantPlanet), Count(SlotRole.Planet), Count(SlotRole.OceanPlanet),
            Count(SlotRole.Moon), Count(SlotRole.CompanionStar), ProxySphereOfInfluenceM);

        /// <summary>
        /// Whether a save made with layout <paramref name="savedVersion"/> uses the same slots, in the same order, as the
        /// first slots of this one: its vessel references then still point at the right bodies.
        /// </summary>
        public static bool IsPrefix(int savedVersion) => savedVersion == Version || (savedVersion == 1 && Version == 2);

        private static int Count(SlotRole role)
        {
            int n = 0;
            foreach (SlotDefinition d in Slots) if (d.Role == role) n++;
            return n;
        }

        private static IReadOnlyList<SlotDefinition> BuildSlots()
        {
            var list = new List<SlotDefinition>();
            foreach (var (role, count) in V2)
                for (int i = 0; i < count; i++)
                    list.Add(new SlotDefinition(list.Count, role, role == SlotRole.ProxyStar ? -1 : 0));
            string text = Environment.GetEnvironmentVariable("PG_POOL_SLOTS");
            if (!string.IsNullOrEmpty(text))
            {
                if (int.TryParse(text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int n) &&
                    n >= 2 && n < list.Count)
                {
                    Log.Warn("Pool: layout truncated to " + n + " of " + list.Count + " slots by PG_POOL_SLOTS (test only; saves made this way are test saves).");
                    list.RemoveRange(n, list.Count - n);
                }
                else Log.Error("Pool: PG_POOL_SLOTS '" + text + "' is not a slot count between 2 and " + (list.Count - 1) + "; ignored.");
            }
            return list;
        }
    }
}
