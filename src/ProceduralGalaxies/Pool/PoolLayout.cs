using System;
using System.Collections.Generic;
using System.Globalization;
using ProceduralGalaxies.Core.Ksp;

namespace ProceduralGalaxies.Pool
{
    /// <summary>
    /// The body pool appended after the stock bodies (docs/research/00-SUMMARY.md §4; docs/double-pool-plan.md §2). Saves
    /// record <see cref="Version"/>; any change to slot count, order or roles must bump it, because vessel ORBIT nodes
    /// reference bodies by flightGlobalsIndex. The slot table itself is <see cref="PoolTable"/> (Core, unit-tested); this
    /// class adds the ProxyStar placement and the test overrides read from the environment.
    /// <para>Layout v3 has two groups of 40 slots. Group 0 (<c>PGSlot00</c>-<c>39</c>) is v2's pool, unchanged; group 1
    /// (<c>PGSlot40</c>-<c>79</c>) repeats it under a second ProxyStar on the far side of Kerbol.</para>
    /// </summary>
    public static class PoolLayout
    {
        /// <summary>Defined in <see cref="PoolTable.Version"/>, next to the table it describes; bump it there.</summary>
        public const int Version = PoolTable.Version;

        /// <summary>Default distance of a ProxyStar from Kerbol (research 09 §5).</summary>
        public const double DefaultProxyDistanceM = 1e13;

        /// <summary>
        /// Mean anomaly at epoch of group 1's ProxyStar on the ProxyStar orbit around Kerbol. Group 0's is 0. Both stars share
        /// one circular orbit, so equal periods keep them this far apart for ever: π puts them opposite, 2D apart
        /// (docs/double-pool-plan.md DP3, Q2). If map view from one system into the other jitters at 2D (risk R1), Math.PI / 2
        /// here is the fallback (1.41 D apart). Changing it moves group 1's star, and every body and vessel in its SOI with
        /// it: their saved orbits are relative to the star or its planets, not to Kerbol, so no layout version bump is needed.
        /// The two stars have the same semi-major axis around Kerbol. Stock's <c>SentinelUtilities.FindInnerAndOuterBodies</c>
        /// keys Kerbol's children by it and would throw on the duplicate; <c>HomeGuard_SentinelBodies</c> leaves pool bodies
        /// out, so this only matters with the home guards off (dev switch) or unpatched.
        /// M1-VERIFY: no other stock code keys or sorts Kerbol's children by SMA in a way that fails on two equal values
        /// (startup and every scene with 97 bodies log no new exceptions).
        /// </summary>
        public const double SecondProxyPhaseRad = Math.PI;

        /// <summary>
        /// Distance of each ProxyStar from Kerbol. The environment variable <c>PG_PROXY_DISTANCE</c> (metres) overrides it
        /// for the M2 distance sweep (1e12–1e14 m) and the far-precision experiment (up to 1e21 m, branch exp-far-precision); it is read once, before the pool is injected. Saves made with an
        /// override are only for that test: vessels around a ProxyStar would sit elsewhere with another distance.
        /// </summary>
        public static readonly double ProxyDistanceM = ReadProxyDistance();

        /// <summary>
        /// Explicit ProxyStar SOI: 4e12 m, and never above 0.4 × the distance (so it cannot reach Kerbol). The two stars are
        /// 2 × the distance apart (opposite), so their SOIs, 0.8 × the distance together, never touch.
        /// </summary>
        public static readonly double ProxySphereOfInfluenceM = Math.Min(4e12, 0.4 * ProxyDistanceM);

        /// <summary>
        /// Slots kept per group: <see cref="PoolTable.GroupSize"/>, or N with <c>PG_POOL_SLOTS=N</c> (test builds measuring
        /// startup cost; saves made that way are test saves). Group 1 then starts at slot N, so its names differ.
        /// </summary>
        public static readonly int SlotsPerGroup = ReadSlotsPerGroup();

        /// <summary>
        /// Groups injected: <see cref="PoolTable.MaxGroups"/>, or 1 with <c>PG_POOL_GROUPS=1</c> (test only: measures what
        /// group 1 costs, docs/double-pool-plan.md §6). A save with vessels in group 1 loses them under this override.
        /// </summary>
        public static readonly int GroupCount = ReadGroupCount();

        /// <summary>The slots of this build, in index order (a slot's number is its index here).</summary>
        public static readonly IReadOnlyList<SlotDefinition> Slots = PoolTable.Build(SlotsPerGroup, GroupCount);

        /// <summary>
        /// Free slots per archetype for the mapper: one group (group 0), never the whole pool, so systems map exactly as with
        /// layout v2 (see <see cref="PoolTable.Limits"/>). Every group has the same counts.
        /// </summary>
        public static PoolLimits Limits => PoolTable.Limits(Slots, 0, ProxySphereOfInfluenceM);

        /// <summary>
        /// Whether a save made with layout <paramref name="savedVersion"/> uses the same slots, in the same order, as the
        /// first slots of this one: its vessel references then still point at the right bodies (v1 and v2 saves under v3).
        /// </summary>
        public static bool IsPrefix(int savedVersion) => PoolTable.IsPrefix(savedVersion);

        /// <summary>Mean anomaly at epoch of <paramref name="group"/>'s ProxyStar on the shared orbit around Kerbol.</summary>
        public static double ProxyPhaseRad(int group) => group == 0 ? 0.0 : SecondProxyPhaseRad;

        private static double ReadProxyDistance()
        {
            string text = Environment.GetEnvironmentVariable("PG_PROXY_DISTANCE");
            if (string.IsNullOrEmpty(text)) return DefaultProxyDistanceM;
            if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) &&
                d >= 1e11 && d <= 1e21)
            {
                Log.Warn("Pool: ProxyStar distance overridden to " + d.ToString("G4") + " m by PG_PROXY_DISTANCE (test only; saves made " +
                         "this way are not compatible with the default " + DefaultProxyDistanceM.ToString("G4") + " m).");
                return d;
            }
            Log.Error("Pool: PG_PROXY_DISTANCE '" + text + "' is not a distance between 1e11 and 1e21 m; using " + DefaultProxyDistanceM.ToString("G4"));
            return DefaultProxyDistanceM;
        }

        private static int ReadSlotsPerGroup()
        {
            int full = PoolTable.GroupSize;
            string text = Environment.GetEnvironmentVariable("PG_POOL_SLOTS");
            if (string.IsNullOrEmpty(text)) return full;
            if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) && n >= 2 && n < full)
            {
                Log.Warn("Pool: each group truncated to " + n + " of " + full + " slots by PG_POOL_SLOTS (test only; saves made this way are test saves).");
                return n;
            }
            Log.Error("Pool: PG_POOL_SLOTS '" + text + "' is not a slot count between 2 and " + (full - 1) + "; ignored.");
            return full;
        }

        private static int ReadGroupCount()
        {
            string text = Environment.GetEnvironmentVariable("PG_POOL_GROUPS");
            if (string.IsNullOrEmpty(text)) return PoolTable.MaxGroups;
            if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) && n >= 1 && n <= PoolTable.MaxGroups)
            {
                if (n != PoolTable.MaxGroups)
                    Log.Warn("Pool: " + n + " of " + PoolTable.MaxGroups + " slot group(s) injected by PG_POOL_GROUPS (test only; vessels in the " +
                             "missing groups are lost from saves made this way).");
                return n;
            }
            Log.Error("Pool: PG_POOL_GROUPS '" + text + "' is not a group count between 1 and " + PoolTable.MaxGroups + "; ignored.");
            return PoolTable.MaxGroups;
        }
    }
}
