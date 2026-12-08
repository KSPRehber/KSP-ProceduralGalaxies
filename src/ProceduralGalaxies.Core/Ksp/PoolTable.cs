using System;
using System.Collections.Generic;
using System.Globalization;

namespace ProceduralGalaxies.Core.Ksp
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
        public SlotDefinition(int slot, SlotRole role, int parentSlot, int group, int groupSlot)
        {
            Slot = slot;
            Role = role;
            ParentSlot = parentSlot;
            Group = group;
            GroupSlot = groupSlot;
        }

        /// <summary>0-based slot number over the whole pool; also the "NN" of the internal name.</summary>
        public int Slot { get; }
        public SlotRole Role { get; }
        /// <summary>
        /// Parent slot at spawn, or -1 for a ProxyStar (which orbits Kerbol). Every other slot starts under its group's
        /// ProxyStar; a moon slot is re-parented to its planet's slot when a system is applied.
        /// </summary>
        public int ParentSlot { get; }
        /// <summary>The block of slots this one belongs to (docs/double-pool-plan.md §2). A slot never changes group.</summary>
        public int Group { get; }
        /// <summary>Position inside the group (0 is the group's ProxyStar). Same role at the same position in every group.</summary>
        public int GroupSlot { get; }

        public bool IsStar => Role == SlotRole.ProxyStar || Role == SlotRole.CompanionStar;

        /// <summary>
        /// Fixed internal name used for CelestialBody.bodyName, the GameObject name and transform name.
        /// ASCII letters and digits only (research 03 quirk 13: '_' is unsafe in science IDs). Never renamed at runtime;
        /// players see <c>bodyDisplayName</c> instead.
        /// </summary>
        public string InternalName => "PGSlot" + Slot.ToString("00", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// The pool's slot table, without anything from KSP so it can be tested (the plugin's <c>PoolLayout</c> adds the test
    /// overrides and the ProxyStar distance). Saves record <see cref="Version"/>; any change to slot count, order or roles
    /// must bump it, because vessel ORBIT nodes reference bodies by flightGlobalsIndex.
    /// </summary>
    public static class PoolTable
    {
        /// <summary>
        /// 1 = M1 spike layout: one ProxyStar and one planet. 2 = P3: 40 slots by archetype (research 17); its first two
        /// slots are v1's. 3 = double pool: v2's 40 slots as group 0, then a copy of them as group 1 (slots 40-79). Each
        /// layout's slots are the first slots of the next, so older saves are prefixes (<see cref="IsPrefix"/>). 4 = the moving
        /// root (docs/flying-plan.md step 2): v3's slots, then one placeholder root body appended after them (Kerbol and the
        /// ProxyStars orbit it); no slot moves, so v1–v3 saves are prefixes and migrate on load (FD14).
        /// </summary>
        public const int Version = 4;

        /// <summary>Groups in the full layout.</summary>
        public const int MaxGroups = 2;

        /// <summary>Slot names have two digits, and <c>BodyReskinner.LevelShiftFor</c> parses exactly two.</summary>
        public const int MaxSlots = 100;

        /// <summary>
        /// One group: v2's table. Planet slots come before moon slots, so stock (which updates bodies in index order)
        /// moves every parent before its moons. The ProxyStar must come first: it is every other slot's spawn parent.
        /// Append only: older saves stay prefixes.
        /// </summary>
        private static readonly (SlotRole Role, int Count)[] GroupRoles =
        {
            (SlotRole.ProxyStar, 1),     // 0
            (SlotRole.Planet, 1),        // 1 (v1 ends here)
            (SlotRole.CompanionStar, 1), // 2
            (SlotRole.Planet, 7),        // 3-9
            (SlotRole.OceanPlanet, 2),   // 10-11
            (SlotRole.GiantPlanet, 8),   // 12-19
            (SlotRole.Moon, 20),         // 20-39
        };

        /// <summary>Slots in one full group (40).</summary>
        public static int GroupSize { get; } = CountGroupRoles();

        /// <summary>The full layout: <see cref="MaxGroups"/> groups of <see cref="GroupSize"/> slots.</summary>
        public static IReadOnlyList<SlotDefinition> Full { get; } = Build(GroupSize, MaxGroups);

        /// <summary>
        /// The slot table with the first <paramref name="slotsPerGroup"/> slots of each group and the first
        /// <paramref name="groups"/> groups (the test overrides <c>PG_POOL_SLOTS</c> and <c>PG_POOL_GROUPS</c>). Group g's
        /// slots are numbered from g × <paramref name="slotsPerGroup"/>, so a slot's number is its index in the list.
        /// </summary>
        public static IReadOnlyList<SlotDefinition> Build(int slotsPerGroup, int groups)
        {
            if (slotsPerGroup < 2 || slotsPerGroup > GroupSize)
                throw new ArgumentOutOfRangeException(nameof(slotsPerGroup), "A group holds 2 to " + GroupSize + " slots.");
            if (groups < 1 || groups > MaxGroups)
                throw new ArgumentOutOfRangeException(nameof(groups), "The pool has 1 to " + MaxGroups + " groups.");
            if (slotsPerGroup * groups > MaxSlots)
                throw new ArgumentOutOfRangeException(nameof(groups), "Slot names have two digits: at most " + MaxSlots + " slots.");
            var list = new List<SlotDefinition>(slotsPerGroup * groups);
            for (int g = 0; g < groups; g++)
            {
                int proxy = g * slotsPerGroup;
                int groupSlot = 0;
                foreach (var (role, count) in GroupRoles)
                    for (int i = 0; i < count && groupSlot < slotsPerGroup; i++, groupSlot++)
                        list.Add(new SlotDefinition(proxy + groupSlot, role, role == SlotRole.ProxyStar ? -1 : proxy, g, groupSlot));
            }
            return list;
        }

        /// <summary>
        /// Free slots per archetype in one group, for the mapper. One group, never the whole pool: a system is shown by one
        /// group, and the mapper fits it to these counts. Counting every group would change how every system maps (more
        /// moons kept, planets placed differently), and parked systems are mapped again when they load, so bodies would
        /// move under parked vessels (docs/double-pool-plan.md §2, "Limits per group").
        /// </summary>
        public static PoolLimits Limits(IReadOnlyList<SlotDefinition> slots, int group, double proxySphereOfInfluenceM)
        {
            if (slots == null) throw new ArgumentNullException(nameof(slots));
            int giants = 0, planets = 0, oceans = 0, moons = 0, companions = 0;
            foreach (SlotDefinition d in slots)
            {
                if (d.Group != group) continue;
                switch (d.Role)
                {
                    case SlotRole.GiantPlanet: giants++; break;
                    case SlotRole.Planet: planets++; break;
                    case SlotRole.OceanPlanet: oceans++; break;
                    case SlotRole.Moon: moons++; break;
                    case SlotRole.CompanionStar: companions++; break;
                }
            }
            return new PoolLimits(giants, planets, oceans, moons, companions, proxySphereOfInfluenceM);
        }

        /// <summary>
        /// Whether a save made with layout <paramref name="savedVersion"/> uses the same slots, in the same order, as the
        /// first slots of this one: its vessel references then still point at the right bodies. v1's two slots are v2's
        /// first two, and v2's 40 are v3's group 0.
        /// </summary>
        public static bool IsPrefix(int savedVersion) => savedVersion >= 1 && savedVersion <= Version;

        /// <summary>
        /// The group of slot number <paramref name="slot"/> in a table built with <paramref name="slotsPerGroup"/> slots per
        /// group (<see cref="Build"/> numbers group g's slots from g × <paramref name="slotsPerGroup"/>), or -1 for a negative
        /// slot. Pure arithmetic: it says nothing about whether this build injected that group.
        /// </summary>
        public static int GroupOfSlot(int slot, int slotsPerGroup)
        {
            if (slotsPerGroup < 1) throw new ArgumentOutOfRangeException(nameof(slotsPerGroup));
            return slot < 0 ? -1 : slot / slotsPerGroup;
        }

        private static int CountGroupRoles()
        {
            int n = 0;
            foreach (var (_, count) in GroupRoles) n += count;
            return n;
        }
    }
}
