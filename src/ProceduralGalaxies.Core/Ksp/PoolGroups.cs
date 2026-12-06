using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Model;

namespace ProceduralGalaxies.Core.Ksp
{
    /// <summary>
    /// One group's pool state as a save holds it (docs/double-pool-plan.md §2, "The save node"): the values of the top-level
    /// keys for group 0, or of a <c>GROUP</c> node for the others, before any check.
    /// </summary>
    public sealed class SavedGroup
    {
        public SavedGroup(int group) => Group = group;

        public int Group { get; }
        /// <summary><c>currentSystem</c>, or null when absent or unreadable.</summary>
        public Vbid? CurrentSystem { get; set; }
        /// <summary><c>loadOrder</c>; 0 when absent (saves before the double pool).</summary>
        public long LoadOrder { get; set; }
        /// <summary>The <c>SLOTMAP</c> entries that could be read: (slot, body shown).</summary>
        public List<KeyValuePair<int, Vbid>> SlotMap { get; } = new List<KeyValuePair<int, Vbid>>();
        /// <summary>The <c>MATERIALIZED</c> system, or null when there is none or it could not be decoded.</summary>
        public Vbid? StoredSystem { get; set; }
        /// <summary>The <c>MATERIALIZED</c> bodies: (slot, body id), in apply order.</summary>
        public List<KeyValuePair<int, Vbid>> StoredBodies { get; } = new List<KeyValuePair<int, Vbid>>();
    }

    /// <summary>The outcome of <see cref="PoolGroups.Check"/>: what of a saved group can be used, and every problem found.</summary>
    public sealed class SavedGroupCheck
    {
        /// <summary>The slot map entries to keep: those inside the group.</summary>
        public Dictionary<int, Vbid> SlotMap { get; } = new Dictionary<int, Vbid>();
        /// <summary>False when the stored system names a slot outside the group: it must not be applied.</summary>
        public bool StoredUsable { get; set; } = true;
        /// <summary>One line per problem, for the log.</summary>
        public List<string> Problems { get; } = new List<string>();
    }

    /// <summary>Where "where you are" comes from in a scene (docs/double-pool-plan.md §1, DP11; P4's D3).</summary>
    public enum HereSource
    {
        /// <summary>Kerbol's system: the Space Center, the editors, the main menu.</summary>
        Home,
        /// <summary>Flight outside map view: the active vessel's star.</summary>
        ActiveVessel,
        /// <summary>The Tracking Station, and map view in flight: the star of the map's target.</summary>
        MapTarget,
    }

    /// <summary>
    /// The double pool's rules about groups, without KSP (docs/double-pool-plan.md §1, §2, DP4-DP6, Q3): which group shows a
    /// system, whether a group may show one, which group a new system goes into, and the checks on a group's saved state.
    /// Systems are given per group, index = group, null = the group shows nothing.
    /// </summary>
    public static class PoolGroups
    {
        /// <summary>
        /// Where "where you are" comes from (DP11): in flight the active vessel's star, or the map target's in map view; in the
        /// Tracking Station the map target's; anywhere else home.
        /// </summary>
        public static HereSource HereSourceFor(bool flight, bool mapView, bool trackingStation)
        {
            if (flight) return mapView ? HereSource.MapTarget : HereSource.ActiveVessel;
            return trackingStation ? HereSource.MapTarget : HereSource.Home;
        }

        /// <summary>
        /// The there group (DP2): with the player in <paramref name="here"/>, the one other group when there is exactly one;
        /// -1 at home (<paramref name="here"/> -1: every group is "there") or when no single other group exists.
        /// </summary>
        public static int There(int here, int groupCount)
        {
            if (here < 0 || here >= groupCount || groupCount != 2) return -1;
            return 1 - here;
        }

        /// <summary>
        /// The group a load of <paramref name="star"/>'s system goes into: the group already showing it (nothing to load), else
        /// <see cref="Choose"/> (never <paramref name="here"/>; Q7's <paramref name="preferred"/> group when it is empty).
        /// -1 when no group may take it.
        /// </summary>
        public static int LoadGroupFor(Vbid? star, IReadOnlyList<Vbid?> systems, IReadOnlyList<long> loadOrders, IReadOnlyList<bool> holdsVessels,
            int here, int preferred = -1)
        {
            int showing = GroupShowing(systems, star);
            return showing >= 0 ? showing : Choose(systems, loadOrders, holdsVessels, here, preferred);
        }

        /// <summary>
        /// The notice after a load took a system out of KSP (Q3 as changed by the owner, 2026-12-06: no confirm, a notice that
        /// blocks nothing): "X left KSP; its N vessels are parked and come back when you load it again."
        /// </summary>
        public static string LeftKspNotice(string? name, int parkedVessels)
        {
            if (name == null || name.Length == 0) name = "The other system";
            if (parkedVessels <= 0) return name + " left KSP.";
            if (parkedVessels == 1) return name + " left KSP; its vessel is parked and comes back when you load it again.";
            return name + " left KSP; its " + parkedVessels.ToString(System.Globalization.CultureInfo.InvariantCulture) +
                   " vessels are parked and come back when you load it again.";
        }

        /// <summary>The group showing <paramref name="star"/>'s system, or -1 (also for a null star).</summary>
        public static int GroupShowing(IReadOnlyList<Vbid?> systems, Vbid? star)
        {
            if (systems == null) throw new ArgumentNullException(nameof(systems));
            if (star == null) return -1;
            for (int g = 0; g < systems.Count; g++)
                if (star.Equals(systems[g])) return g;
            return -1;
        }

        /// <summary>
        /// Why <paramref name="group"/> may not show <paramref name="star"/>'s system, or null when it may. DP4: a system is shown
        /// by at most one group, so a system the other group shows is refused (it would make "the slot showing this body"
        /// ambiguous, and vessel stamps resolve through it). Showing again the system the group already shows is allowed.
        /// </summary>
        public static string? WhyNotShow(IReadOnlyList<Vbid?> systems, int group, Vbid? star)
        {
            if (systems == null) throw new ArgumentNullException(nameof(systems));
            if (group < 0 || group >= systems.Count) return "There is no slot group " + group + ".";
            if (star == null) return "No system given.";
            int showing = GroupShowing(systems, star);
            if (showing >= 0 && showing != group) return star + " is already shown by group " + showing + ".";
            return null;
        }

        /// <summary>The load sequence number for the next load: one more than any group's (1 for the first).</summary>
        public static long NextLoadOrder(IReadOnlyList<long> loadOrders)
        {
            if (loadOrders == null) throw new ArgumentNullException(nameof(loadOrders));
            long max = 0;
            foreach (long n in loadOrders) if (n > max) max = n;
            return max + 1;
        }

        /// <summary>
        /// Which group a new system goes into (DP6, Q3): never <paramref name="here"/> (the group the player is in, or -1);
        /// <paramref name="preferred"/> when it is empty (Q7's "sticky group": the group the system last used); else an empty
        /// group; else one holding no vessels; else the one loaded longer ago (smallest load order). Ties go to the lower
        /// group. Returns -1 when no group can take it (only the here group exists).
        /// </summary>
        public static int Choose(IReadOnlyList<Vbid?> systems, IReadOnlyList<long> loadOrders, IReadOnlyList<bool> holdsVessels, int here,
            int preferred = -1)
        {
            if (systems == null) throw new ArgumentNullException(nameof(systems));
            if (loadOrders == null || loadOrders.Count != systems.Count) throw new ArgumentException("One load order per group.", nameof(loadOrders));
            if (holdsVessels == null || holdsVessels.Count != systems.Count) throw new ArgumentException("One vessel flag per group.", nameof(holdsVessels));
            if (preferred >= 0 && preferred < systems.Count && preferred != here && systems[preferred] == null) return preferred;
            for (int g = 0; g < systems.Count; g++)
                if (g != here && systems[g] == null) return g;
            for (int g = 0; g < systems.Count; g++)
                if (g != here && !holdsVessels[g]) return g;
            int best = -1;
            for (int g = 0; g < systems.Count; g++)
                if (g != here && (best < 0 || loadOrders[g] < loadOrders[best])) best = g;
            return best;
        }

        /// <summary>
        /// The groups whose system an earlier group already shows (a save that breaks DP4, by hand edit or a bug). The caller
        /// empties them: the first group keeps the system, and vessels stamped in the others' slots are parked by the
        /// vessel check, never re-homed.
        /// </summary>
        public static List<int> Duplicates(IReadOnlyList<Vbid?> systems)
        {
            if (systems == null) throw new ArgumentNullException(nameof(systems));
            var result = new List<int>();
            for (int g = 1; g < systems.Count; g++)
            {
                Vbid? s = systems[g];
                if (s != null && GroupShowing(systems, s) < g) result.Add(g);
            }
            return result;
        }

        /// <summary>
        /// Checks one group's saved state against the layout (<paramref name="slotsPerGroup"/> slots per group): slot map entries
        /// outside the group are dropped; a stored system naming a slot outside the group is unusable (applying it would put a
        /// body on the other group's slots); and the disagreements a v2 save could already have are reported (the current
        /// system against the stored one, the slot map against the stored bodies) without changing anything.
        /// </summary>
        public static SavedGroupCheck Check(SavedGroup saved, int slotsPerGroup)
        {
            if (saved == null) throw new ArgumentNullException(nameof(saved));
            var result = new SavedGroupCheck();
            string where = saved.Group == 0 ? "" : "GROUP " + saved.Group + " ";
            foreach (KeyValuePair<int, Vbid> e in saved.SlotMap)
            {
                if (PoolTable.GroupOfSlot(e.Key, slotsPerGroup) != saved.Group)
                {
                    result.Problems.Add(where + "SLOTMAP: slot " + e.Key + " = " + e.Value + " is not a slot of group " + saved.Group + "; dropped.");
                    continue;
                }
                if (result.SlotMap.ContainsKey(e.Key))
                    result.Problems.Add(where + "SLOTMAP: slot " + e.Key + " is listed twice; the last entry is kept.");
                result.SlotMap[e.Key] = e.Value;
            }
            if (saved.StoredSystem == null) return result;
            foreach (KeyValuePair<int, Vbid> b in saved.StoredBodies)
                if (PoolTable.GroupOfSlot(b.Key, slotsPerGroup) != saved.Group)
                {
                    result.StoredUsable = false;
                    result.Problems.Add(where + "MATERIALIZED " + saved.StoredSystem + ": body " + b.Value + " is in slot " + b.Key +
                                        ", outside group " + saved.Group + "; the stored system is kept in the save but not applied.");
                }
            if (saved.CurrentSystem != null && !saved.CurrentSystem.Equals(saved.StoredSystem))
                result.Problems.Add(where + "currentSystem " + saved.CurrentSystem + " differs from MATERIALIZED system " + saved.StoredSystem + ".");
            foreach (KeyValuePair<int, Vbid> b in saved.StoredBodies)
            {
                result.SlotMap.TryGetValue(b.Key, out Vbid? mapped);
                if (!b.Value.Equals(mapped))
                    result.Problems.Add(where + "SLOTMAP slot " + b.Key + " = " + (mapped?.ToString() ?? "<none>") + " disagrees with MATERIALIZED body " + b.Value + ".");
            }
            return result;
        }
    }
}
