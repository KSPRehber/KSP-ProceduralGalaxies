using System;
using System.Collections.Generic;

namespace ProceduralGalaxies.Core.Travel
{
    /// <summary>
    /// A vessel found in more than one place of a save (docs/p4-plan.md step 4): its pid and every place it was found, in the
    /// order given.
    /// </summary>
    public sealed class VesselDuplicate
    {
        public VesselDuplicate(string pid, IReadOnlyList<string> places)
        {
            Pid = pid;
            Places = places;
        }

        /// <summary>The pid as found (32 hex digits, lower case, no dashes, when <see cref="VesselPlaces.Normalize"/> could read it).</summary>
        public string Pid { get; }

        /// <summary>Each place the pid was found, as many times as it was found there ("flight state", "parked in &lt;system&gt;").</summary>
        public IReadOnlyList<string> Places { get; }

        public override string ToString() => Pid + " in " + string.Join(", ", Places);
    }

    /// <summary>
    /// The rule of step 4: a vessel (pid) is in exactly one place: the flight state or one parked system, once. Trips run in
    /// one frame and save once, so no traveller node holds a vessel between systems; a pid in two places comes from a bug or a
    /// hand edit, and restoring the second copy would make two vessels with one pid.
    /// </summary>
    public static class VesselPlaces
    {
        /// <summary>
        /// The pids found more than once in <paramref name="places"/> (pid, place), in the order each was first seen. Pids are
        /// compared after <see cref="Normalize"/>; an empty or null pid is skipped.
        /// </summary>
        public static List<VesselDuplicate> Duplicates(IEnumerable<KeyValuePair<string?, string?>>? places)
        {
            var order = new List<string>();
            var found = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            if (places == null) return new List<VesselDuplicate>();
            foreach (KeyValuePair<string?, string?> p in places)
            {
                string? pid = Normalize(p.Key);
                if (pid == null) continue;
                if (!found.TryGetValue(pid, out List<string>? where))
                {
                    found[pid] = where = new List<string>();
                    order.Add(pid);
                }
                where.Add(p.Value ?? "?");
            }
            var dups = new List<VesselDuplicate>();
            foreach (string pid in order)
                if (found[pid].Count > 1) dups.Add(new VesselDuplicate(pid, found[pid]));
            return dups;
        }

        /// <summary>A pid as KSP writes it in a save (32 hex digits) or as a GUID with dashes or braces: 32 lower-case hex digits; null when empty.</summary>
        public static string? Normalize(string? pid)
        {
            string t = pid == null ? "" : pid.Trim();
            if (t.Length == 0) return null;
            return Guid.TryParse(t, out Guid g) ? g.ToString("N") : t.ToLowerInvariant();
        }
    }
}
