using System;
using System.Collections.Generic;
using System.Globalization;
using ProceduralGalaxies.Core.Delta;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Travel;
using ProceduralGalaxies.Persistence;
using ProceduralGalaxies.PhysicsFixes;
using UnityEngine;

namespace ProceduralGalaxies
{
    /// <summary>
    /// Per-save galaxy state: seed, density, versions and the player's edits. The galaxy itself is never
    /// saved; it is regenerated from the seed. A new save starts uninitialized; the galaxy is created once,
    /// either automatically (random seed) or from the setup window, and its seed and density never change after.
    /// <para>Pool state (M1): per slot group, the slot→VBID map (<c>SLOTMAP</c>), the system it shows, the materialized
    /// system's exact body values (<c>MATERIALIZED</c>, re-applied on load) and its load order; parked vessels per system
    /// (<c>PARKED</c>), the swap journal (<c>SWAP</c>), the last trip (<c>TRAVELLER</c>) and the revert block. See
    /// Persistence/ and Swap/.</para>
    /// <para>Double pool (docs/double-pool-plan.md §2, DP5): group 0's keys stay where layout v2 writes them, at the top
    /// level, so a v2 save is already a valid v3 save; each other group is a <c>GROUP { index = g }</c> node with the same
    /// keys. A system is shown by at most one group (DP4).</para>
    /// </summary>
    [KSPScenario(ScenarioCreationOptions.AddToAllGames,
        GameScenes.SPACECENTER, GameScenes.TRACKSTATION, GameScenes.FLIGHT, GameScenes.EDITOR)]
    public sealed class GalaxyScenario : ScenarioModule
    {
        private const string EditNode = "EDIT";

        public static GalaxyScenario Instance { get; private set; }

        /// <summary>
        /// The game this scenario was loaded for. The pool shows this game's skin only; saves of any other Game object
        /// (stock's main-menu load writes persistent.sfs before Game.Start, F9 saves the quickloaded game, revert backups)
        /// must not take body identities from the pool (VbidStamping).
        /// </summary>
        internal Game LoadedFor { get; private set; }

        /// <summary>False for a brand-new save until a seed has been chosen.</summary>
        public bool IsInitialized { get; private set; }
        public ulong Seed { get; private set; }
        /// <summary>Star density, per mille of realistic (1000 = 100 %). Locked with the seed.</summary>
        public int DensityPerMille { get; private set; } = 1000;
        public int SaveGeneratorVersion { get; private set; } = GeneratorVersion.Current;
        public int SavePoolVersion { get; private set; } = Pool.PoolLayout.Version;
        public DeltaLayer Edits { get; } = new DeltaLayer();

        private const string SlotMapNode = "SLOTMAP";
        private const string GroupNode = "GROUP";
        private const string SwapNode = "SWAP";
        private const string TravellerNode = "TRAVELLER";
        private const string LastGroupNode = "LASTGROUP";

        /// <summary>One slot group's pool state: what its slots show, and when it was loaded.</summary>
        private sealed class GroupState
        {
            /// <summary>Which virtual body each of the group's slots shows (absent = parked).</summary>
            public readonly Dictionary<int, Vbid> SlotMap = new Dictionary<int, Vbid>();
            /// <summary>Exact values of the system the group shows; null when it shows none.</summary>
            public MaterializedSystem Materialized;
            /// <summary>
            /// A stored system this build cannot use (undecodable, or naming slots outside the group), kept as read so a
            /// bad decode never erases it from the save.
            /// </summary>
            public ConfigNode RawMaterialized;
            /// <summary>The group's load sequence number (DP6: "the group loaded longer ago" has the smaller one); 0 when empty.</summary>
            public long LoadOrder;

            public bool HasState => Materialized != null || RawMaterialized != null || SlotMap.Count > 0 || LoadOrder != 0;

            public void Clear()
            {
                SlotMap.Clear();
                Materialized = null;
                RawMaterialized = null;
                LoadOrder = 0;
            }
        }

        /// <summary>
        /// Every group of the full layout, whatever <c>PG_POOL_GROUPS</c> injected: the state of a group this build lacks is
        /// kept and written back, never applied.
        /// </summary>
        private readonly GroupState[] groups = NewGroups();
        /// <summary>Each group's system (index = group), kept in step with <see cref="groups"/> for allocation-free lookups.</summary>
        private readonly Vbid[] systemIds = new Vbid[PoolTable.MaxGroups];
        /// <summary><c>GROUP</c> nodes this build does not read (an unknown index, or a newer layout), written back unchanged.</summary>
        private readonly List<ConfigNode> rawGroupNodes = new List<ConfigNode>();
        /// <summary>
        /// A newer layout's group 0 keys (<c>currentSystem</c>, <c>loadOrder</c>, <c>SLOTMAP</c>, <c>MATERIALIZED</c>) as read,
        /// written back unchanged until this build records something for group 0; null otherwise.
        /// </summary>
        private ConfigNode rawTopLevel;

        private static ConfigNode TopLevelKeys(ConfigNode node)
        {
            var keys = new ConfigNode("TOP");
            foreach (string k in new[] { "currentSystem", "loadOrder" })
                if (node.GetValue(k) != null) keys.AddValue(k, node.GetValue(k));
            foreach (string n in new[] { SlotMapNode, MaterializedSystem.NodeName })
                if (node.GetNode(n) != null) keys.AddNode(node.GetNode(n).CreateCopy());
            return keys;
        }
        private static readonly Dictionary<int, Vbid> EmptyMap = new Dictionary<int, Vbid>();

        private static GroupState[] NewGroups()
        {
            var g = new GroupState[PoolTable.MaxGroups];
            for (int i = 0; i < g.Length; i++) g[i] = new GroupState();
            return g;
        }

        /// <summary>Slot groups the save can hold (the full layout's, <see cref="PoolTable.MaxGroups"/>).</summary>
        public int GroupCount => groups.Length;

        /// <summary>Exact values of the system <paramref name="group"/> shows; null when it shows none (or there is no such group).</summary>
        public MaterializedSystem MaterializedIn(int group) => Group(group)?.Materialized;

        /// <summary>Star VBID of the system <paramref name="group"/> shows, or null.</summary>
        public Vbid SystemIn(int group) => group >= 0 && group < systemIds.Length ? systemIds[group] : null;

        /// <summary><paramref name="group"/>'s load sequence number (0 when it shows nothing or was loaded before the double pool).</summary>
        public long LoadOrderOf(int group) => Group(group)?.LoadOrder ?? 0;

        /// <summary>Which virtual body each slot of <paramref name="group"/> shows in this save (absent = parked).</summary>
        public IReadOnlyDictionary<int, Vbid> SlotMapOf(int group) => Group(group)?.SlotMap ?? EmptyMap;

        /// <summary>The group showing <paramref name="star"/>'s system, or -1.</summary>
        public int GroupShowing(Vbid star) => PoolGroups.GroupShowing(systemIds, star);

        /// <summary>True when some group shows <paramref name="star"/>'s system (it is loaded in KSP).</summary>
        public bool IsLoaded(Vbid star) => GroupShowing(star) >= 0;

        /// <summary>Why <paramref name="group"/> may not show <paramref name="star"/>'s system (DP4), or null.</summary>
        public string WhyNotShow(int group, Vbid star) => PoolGroups.WhyNotShow(systemIds, group, star);

        /// <summary>Every group's system (index = group; null = empty). A copy.</summary>
        public Vbid[] Systems() => (Vbid[])systemIds.Clone();

        /// <summary>Every group's load order (index = group). A copy.</summary>
        public long[] LoadOrders()
        {
            var r = new long[groups.Length];
            for (int g = 0; g < r.Length; g++) r[g] = groups[g].LoadOrder;
            return r;
        }

        /// <summary>
        /// Group 0's system, for the callers that work on group 0 on purpose: the M1 debug swap and its window, P4 step 0's
        /// travel probe, and the dev readouts (<c>currentSystem</c>, which the in-game scripts read). Everything else asks per
        /// group: <see cref="SystemIn"/>, <see cref="IsLoaded"/>, <see cref="GroupShowing"/> (the galaxy map's loads since double
        /// pool step 4, "where you are" since step 3, trips since step 5).
        /// </summary>
        public Vbid CurrentSystem => SystemIn(0);
        /// <summary>Group 0's stored system (see <see cref="CurrentSystem"/>); <see cref="MaterializedIn"/> for any group.</summary>
        public MaterializedSystem Materialized => MaterializedIn(0);

        /// <summary>
        /// The group each system was last shown in (Q7, "sticky group"): star VBID text → group. A system goes back into that
        /// group when it is free (<see cref="PoolGroups.Choose"/>), so its bodies keep their slot names (science subjects,
        /// progress and crew logs key on them; docs/double-pool-plan.md R5). Saved as
        /// <c>LASTGROUP { SYSTEM { id = &lt;star VBID&gt;  group = g } }</c>, one entry per system ever shown.
        /// </summary>
        private readonly Dictionary<string, int> lastGroup = new Dictionary<string, int>();

        /// <summary>The group <paramref name="star"/>'s system was last shown in, or -1 when it never was (in this save).</summary>
        public int LastGroupOf(Vbid star) => star != null && lastGroup.TryGetValue(star.ToString(), out int g) ? g : -1;

        /// <summary>Every recorded sticky group (a copy, for the dev readouts).</summary>
        public Dictionary<string, int> LastGroups() => new Dictionary<string, int>(lastGroup);
        public ParkedVesselStore Parked { get; } = new ParkedVesselStore();
        /// <summary>Set by a swap; blocks revert in the flight that follows it, cleared by the next rollout.</summary>
        public bool RevertBlocked { get; set; }
        /// <summary>The travel destination (a star), set through <see cref="Navigation"/>; null when none (P5 step 6).</summary>
        public Vbid Destination { get; set; }
        /// <summary>Swap transaction journal (<c>SWAP</c> node), or null when no swap is in progress.</summary>
        public ConfigNode SwapJournal { get; set; }

        /// <summary>
        /// The last trip (<c>TRAVELLER</c> node: the Core <see cref="Traveller"/> values, format 3; formats 1 and 2 read), written by
        /// <see cref="Swap.TravelTransaction"/> at the trip's commit with phase Arrived. A log of the trip, not a resume
        /// point: in-flight trips write one commit save and reload the pre-trip backup on any failure (research 25 §3.5).
        /// </summary>
        public Traveller LastTrip
        {
            get => lastTrip;
            set
            {
                lastTrip = value;
                rawLastTrip = null;
            }
        }

        private Traveller lastTrip;
        private ConfigNode rawLastTrip;

        /// <summary>
        /// True when the save's slots are this build's first slots (<see cref="Pool.PoolLayout.IsPrefix"/>): its vessels
        /// still point at the right bodies. Otherwise pool state is not applied (see <see cref="LoadPoolState"/>).
        /// </summary>
        public bool PoolCompatible => Pool.PoolLayout.IsPrefix(SavePoolVersion);

        /// <summary>The virtual body the save says slot <paramref name="slot"/> shows (in its own group's map), or null.</summary>
        public Vbid SlotVbid(int slot)
        {
            GroupState g = Group(GroupOfSlot(slot));
            return g != null && g.SlotMap.TryGetValue(slot, out Vbid id) ? id : null;
        }

        /// <summary>The stored spec of the body slot <paramref name="slot"/> shows, from its own group's system; null when none.</summary>
        public KspBodySpec SpecAt(int slot)
        {
            MaterializedSystem sys = MaterializedIn(GroupOfSlot(slot));
            if (sys == null) return null;
            foreach (SlotAssignment a in sys.Bodies)
                if (a.Slot == slot) return a.Spec;
            return null;
        }

        private static int GroupOfSlot(int slot) => PoolTable.GroupOfSlot(slot, Pool.PoolLayout.SlotsPerGroup);

        private GroupState Group(int group) => group >= 0 && group < groups.Length ? groups[group] : null;

        /// <summary>
        /// Records what <paramref name="group"/> now shows (called by the swap code after re-skinning it; null = parked). Only
        /// that group's slot map changes. A new system takes the next load order; the same system again keeps its order (a
        /// re-apply on load is not a new load). Throws for a system another group shows (DP4: the callers check first).
        /// When the group's system changes, the progress records of its slots go with the old system and the new one's come
        /// back (<see cref="ProgressRecords"/>, P4 step 7).
        /// </summary>
        public void SetMaterialized(int group, MaterializedSystem system)
        {
            GroupState g = Group(group) ?? throw new ArgumentOutOfRangeException(nameof(group), "No slot group " + group + ".");
            if (system != null)
            {
                string why = WhyNotShow(group, system.SystemId);
                if (why != null) throw new InvalidOperationException("Group " + group + " cannot show " + system.SystemId + ": " + why);
            }
            // What this build records replaces anything kept as read for the group (a newer layout's keys).
            if (group == 0) rawTopLevel = null;
            else rawGroupNodes.RemoveAll(n => n.GetValue("index") == group.ToString(CultureInfo.InvariantCulture));
            Vbid before = g.Materialized?.SystemId;
            bool changes = before == null ? system != null : !before.Equals(system?.SystemId);
            Dictionary<int, Vbid> beforeMap = changes ? new Dictionary<int, Vbid>(g.SlotMap) : null;
            g.Materialized = system;
            g.RawMaterialized = null;
            g.SlotMap.Clear();
            if (system == null) g.LoadOrder = 0;
            else
            {
                if (!system.SystemId.Equals(before)) g.LoadOrder = PoolGroups.NextLoadOrder(LoadOrders());
                foreach (SlotAssignment a in system.Bodies) g.SlotMap[a.Slot] = a.Spec.Id;
                lastGroup[system.SystemId.ToString()] = group;
            }
            systemIds[group] = system?.SystemId;
            // P4 step 7 (O12): progress records travel with their system.
            if (changes) Persistence.ProgressRecords.SystemChanged(this, group, before, beforeMap, system);
            // Flying plan FD16: the group's star goes to its real place about the current anchor.
            if (changes) Pool.OriginRoot.PlaceAll("group " + group + " shows " + (system?.SystemId?.ToString() ?? "nothing"));
        }

        /// <summary>
        /// Puts back what <paramref name="group"/> recorded before a split load recorded it empty and then could not park every
        /// vessel (double pool step 7, <c>Swap.SplitLoad</c>): the same system and its load order, as if nothing had happened.
        /// </summary>
        internal void RestoreMaterialized(int group, MaterializedSystem system, long loadOrder)
        {
            SetMaterialized(group, system);
            GroupState g = Group(group);
            if (system != null && g != null && loadOrder > 0) g.LoadOrder = loadOrder;
        }

        public static event System.Action<GalaxyScenario> GalaxyCreated;

        public override void OnAwake()
        {
            Instance = this;
        }

        /// <summary>
        /// Creates this save's galaxy. Only works once per save; returns false if the galaxy already exists.
        /// </summary>
        public bool InitializeGalaxy(ulong seed, int densityPerMille)
        {
            if (IsInitialized) return false;
            Seed = seed;
            DensityPerMille = Mathf.Clamp(densityPerMille, 100, 1000);
            SaveGeneratorVersion = GeneratorVersion.Current;
            SavePoolVersion = Pool.PoolLayout.Version;
            IsInitialized = true;
            Log.Info("Galaxy created: seed " + GalaxySeed.Format(Seed) + ", density " + DensityPerMille / 10 + " %");
            GalaxyCreated?.Invoke(this);
            return true;
        }

        /// <summary>Settings chosen on the new-game page, or defaults when the page was never shown.</summary>
        public static GalaxyGameParameters NewGameSettings() =>
            HighLogic.CurrentGame?.Parameters?.CustomParams<GalaxyGameParameters>();

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public override void OnLoad(ConfigNode node)
        {
            EventOrderProbe.Mark("GalaxyScenario.OnLoad");
            LoadedFor = HighLogic.CurrentGame;
            string seedText = node.GetValue("seed");
            if (seedText != null && ulong.TryParse(seedText, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ulong seed))
            {
                Seed = seed;
                IsInitialized = true;
                DensityPerMille = ReadInt(node, "densityPerMille", 1000);
            }
            else
            {
                // A new save. Without the seed prompt, create the galaxy right away with a random seed.
                IsInitialized = false;
                GalaxyGameParameters settings = NewGameSettings();
                if (settings != null && !settings.askForSeed)
                    InitializeGalaxy(GalaxySeed.Random(), settings.densityPercent * 10);
            }

            SaveGeneratorVersion = ReadInt(node, "generatorVersion", GeneratorVersion.Current);
            SavePoolVersion = ReadInt(node, "poolVersion", Pool.PoolLayout.Version);
            if (SaveGeneratorVersion != GeneratorVersion.Current)
                Log.Warn("Save was made with generatorVersion " + SaveGeneratorVersion + ", running " + GeneratorVersion.Current);
            if (SavePoolVersion != Pool.PoolLayout.Version)
            {
                if (PoolCompatible) Log.Info("Save was made with poolVersion " + SavePoolVersion + ", a prefix of this build's " + Pool.PoolLayout.Version + ".");
                else Log.Error("Save was made with poolVersion " + SavePoolVersion + ", running " + Pool.PoolLayout.Version +
                               ". Vessel body references may be wrong.");
            }

            var entries = new List<KeyValuePair<string, BodyEdit>>();
            foreach (ConfigNode edit in node.GetNodes(EditNode))
            {
                string id = edit.GetValue("id");
                if (id == null) continue;
                bool favorite = false;
                edit.TryGetValue("favorite", ref favorite);
                entries.Add(new KeyValuePair<string, BodyEdit>(id, new BodyEdit(edit.GetValue("name"), favorite)));
            }
            int skipped = Edits.Load(entries);
            if (skipped > 0) Log.Warn("Skipped " + skipped + " unreadable body edits in save");

            LoadPoolState(node);
            // Flying plan FD16/FD14: the save's layout (or the migration of a save made before the root), unless
            // FlightState.Load applied it already for this game.
            Pool.OriginRoot.OnScenarioLoad(node);
            // Flying plan step 4 (FD8): which vessels fly to which stars.
            Flight.FlightRecords.Load(node);
            Compat.DriveCruises.Load(node);
        }

        private void LoadPoolState(ConfigNode node)
        {
            foreach (GroupState g in groups) g.Clear();
            for (int g = 0; g < systemIds.Length; g++) systemIds[g] = null;
            rawGroupNodes.Clear();
            bool newer = SavePoolVersion > Pool.PoolLayout.Version;
            // Case (c) below, a newer layout: group 0's keys are read for the readouts but written back exactly as read, since
            // this layout's checks (slots per group) need not hold for it.
            rawTopLevel = newer ? TopLevelKeys(node) : null;
            ReadGroup(0, node);
            foreach (ConfigNode gn in node.GetNodes(GroupNode))
            {
                int index = -1;
                bool readable = gn.TryGetValue("index", ref index);
                if (!newer && readable && index >= 1 && index < groups.Length && groups[index].HasState)
                {
                    // A hand edit: kept, it would come back as the group's state once the group is empty and not written.
                    Log.Error("GROUP node with index " + index + " is repeated; the repeat is dropped.");
                    continue;
                }
                if (newer || !readable || index < 1 || index >= groups.Length)
                {
                    // A newer layout's groups, or an index with no group in this layout: kept as it is and written back, never applied.
                    if (!newer)
                        Log.Error("GROUP node with index '" + gn.GetValue("index") + "' is not a slot group of this layout; kept unchanged in the save, not applied.");
                    rawGroupNodes.Add(gn.CreateCopy());
                    continue;
                }
                ReadGroup(index, gn);
            }
            foreach (int g in PoolGroups.Duplicates(systemIds))
            {
                // DP4 broken in the save (a hand edit or a bug): the first group keeps the system. Vessels stamped in this
                // group's slots then fail the vessel check and are parked, never re-homed.
                Log.Error("Group " + g + " shows " + systemIds[g] + ", which an earlier group shows too; group " + g + " is emptied.");
                groups[g].Clear();
                systemIds[g] = null;
            }

            LoadLastGroups(node.GetNode(LastGroupNode));
            // The groups this save shows are the groups their systems last used (a v2 save names no LASTGROUP).
            for (int g = 0; g < systemIds.Length; g++)
                if (systemIds[g] != null) lastGroup[systemIds[g].ToString()] = g;

            Parked.Load(node);
            SwapJournal = node.GetNode(SwapNode)?.CreateCopy();
            LoadLastTrip(node.GetNode(TravellerNode));
            bool blocked = false;
            node.TryGetValue("revertBlocked", ref blocked);
            RevertBlocked = blocked;
            string destination = node.GetValue("destination");
            Destination = destination != null && Vbid.TryParse(destination, out Vbid dest) ? dest : null;
            if (destination != null && Destination == null) Log.Error("Unreadable travel destination '" + destination + "'; cleared.");
            Navigation.DestinationLoaded();

            var others = new System.Text.StringBuilder();
            for (int g = 1; g < groups.Length; g++)
                others.Append(", group ").Append(g).Append(' ').Append(systemIds[g]?.ToString() ?? "<none>").Append(" (")
                      .Append(groups[g].SlotMap.Count).Append(" slots)");
            Log.Info("Pool state loaded: poolVersion " + SavePoolVersion + ", system " + (CurrentSystem?.ToString() ?? "<none>") +
                     ", " + groups[0].SlotMap.Count + " slots mapped" + others + ", " + Parked.Count + " vessels parked" +
                     (SwapJournal != null ? ", swap journal step " + SwapJournal.GetValue("step") : ""));

            if (!PoolCompatible)
            {
                if (SavePoolVersion > Pool.PoolLayout.Version)
                {
                    // (c) A newer build's save: leave its pool state alone (it is written back unchanged) and touch nothing.
                    Log.Error("This save was made by a newer build (poolVersion " + SavePoolVersion + " vs " + Pool.PoolLayout.Version +
                              "); its pool state is kept but not applied, and its pool vessels are not checked. Update the mod.");
                    VbidStamping.DiscardPending();
                    return;
                }
                // (b) An older layout that is not a prefix of this one: slot numbers mean other bodies now. Park every pool
                // vessel by its stamped body, so none is left orbiting the wrong (or a hidden) slot, and drop the stored skin.
                Log.Error("Pool layout changed since this save (poolVersion " + SavePoolVersion + " vs " + Pool.PoolLayout.Version +
                          "); parking its pool vessels by their stamps. Travel back to the system (or materialize it) to restore them.");
                VbidStamping.ParkAllPending(this);
                foreach (GroupState g in groups) g.Clear();
                for (int g = 0; g < systemIds.Length; g++) systemIds[g] = null;
                rawGroupNodes.Clear();
                rawTopLevel = null;
                SavePoolVersion = Pool.PoolLayout.Version;
                return;
            }
            Swap.SkinApplier.EnsureApplied(this);
            VbidStamping.Reconcile(this);
            // (a) This layout, or a prefix of it (a v1 or v2 save under v3, which has no GROUP node: its slots are this
            // build's group 0 and the other groups hold nothing). From now on it is written as this build's layout.
            SavePoolVersion = Pool.PoolLayout.Version;
        }

        /// <summary>
        /// Reads one group's keys (<c>currentSystem</c>, <c>loadOrder</c>, <c>SLOTMAP</c>, <c>MATERIALIZED</c>) from
        /// <paramref name="node"/>: the scenario node for group 0, a <c>GROUP</c> node for the others. Every problem is logged
        /// (<see cref="PoolGroups.Check"/>); slot map entries outside the group are dropped, and a stored system that cannot be
        /// applied is kept as read.
        /// </summary>
        private void ReadGroup(int group, ConfigNode node)
        {
            GroupState state = groups[group];
            var saved = new SavedGroup(group);
            string label = group == 0 ? "" : "GROUP " + group + " ";
            string current = node.GetValue("currentSystem");
            if (current != null)
            {
                if (Vbid.TryParse(current, out Vbid c)) saved.CurrentSystem = c;
                else Log.Error(label + "currentSystem '" + current + "' is unreadable.");
            }
            string order = node.GetValue("loadOrder");
            if (order != null && long.TryParse(order, NumberStyles.Integer, CultureInfo.InvariantCulture, out long n)) saved.LoadOrder = n;
            else if (order != null) Log.Error(label + "loadOrder '" + order + "' is unreadable; taken as 0.");

            ConfigNode map = node.GetNode(SlotMapNode);
            if (map != null)
                foreach (ConfigNode slot in map.GetNodes("SLOT"))
                {
                    int index = -1;
                    if (slot.TryGetValue("index", ref index) && Vbid.TryParse(slot.GetValue("vbid"), out Vbid id))
                        saved.SlotMap.Add(new KeyValuePair<int, Vbid>(index, id));
                    else Log.Error(label + "SLOTMAP: unreadable entry " + slot.GetValue("index") + " = " + slot.GetValue("vbid"));
                }

            MaterializedSystem stored = null;
            ConfigNode mat = node.GetNode(MaterializedSystem.NodeName);
            if (mat != null)
            {
                stored = MaterializedSystem.Load(mat);
                if (stored == null)
                {
                    // Keep the raw node so a bad decode never erases the stored skin from the save.
                    state.RawMaterialized = mat.CreateCopy();
                    Log.Error(label + "Stored system could not be decoded; the pool will not be re-skinned from this save");
                }
                else
                {
                    saved.StoredSystem = stored.SystemId;
                    foreach (SlotAssignment a in stored.Bodies) saved.StoredBodies.Add(new KeyValuePair<int, Vbid>(a.Slot, a.Spec.Id));
                }
            }

            SavedGroupCheck check = PoolGroups.Check(saved, Pool.PoolLayout.SlotsPerGroup);
            foreach (string p in check.Problems) Log.Error(p);
            foreach (KeyValuePair<int, Vbid> e in check.SlotMap) state.SlotMap[e.Key] = e.Value;
            if (stored != null)
            {
                if (check.StoredUsable) state.Materialized = stored;
                else state.RawMaterialized = mat.CreateCopy();
            }
            state.LoadOrder = saved.LoadOrder;
            systemIds[group] = state.Materialized?.SystemId;
        }

        public override void OnSave(ConfigNode node)
        {
            if (!IsInitialized) return; // nothing to save until the galaxy exists
            node.AddValue("seed", GalaxySeed.Format(Seed));
            node.AddValue("densityPerMille", DensityPerMille);
            // Saves record the versions they were written with, so a future build can migrate them.
            node.AddValue("generatorVersion", SaveGeneratorVersion);
            node.AddValue("poolVersion", SavePoolVersion);
            foreach (var kv in Edits.Entries())
            {
                ConfigNode edit = node.AddNode(EditNode);
                edit.AddValue("id", kv.Key.ToString());
                if (kv.Value.CustomName != null) edit.AddValue("name", kv.Value.CustomName);
                if (kv.Value.Favorite) edit.AddValue("favorite", true);
            }
            SavePoolState(node);
            Pool.OriginRoot.SaveLayout(node);
            Flight.FlightRecords.Save(node);
            // Flying plan step 5: a warp engine cruising with its velocity in the orbit gets it back on load.
            Compat.DriveCruises.Save(node);
        }

        private void SavePoolState(ConfigNode node)
        {
            WriteGroup(0, node);
            for (int g = 1; g < groups.Length; g++)
            {
                if (!groups[g].HasState) continue; // an empty group writes nothing: the save stays as v2 wrote it
                ConfigNode gn = node.AddNode(GroupNode);
                gn.AddValue("index", g);
                WriteGroup(g, gn);
            }
            foreach (ConfigNode raw in rawGroupNodes) node.AddNode(raw.CreateCopy());
            SaveLastGroups(node);
            Parked.Save(node);
            if (SwapJournal != null) node.AddNode(SwapJournal.CreateCopy());
            if (lastTrip != null)
            {
                ConfigNode t = node.AddNode(TravellerNode);
                foreach (KeyValuePair<string, string> kv in lastTrip.ToValues()) t.AddValue(kv.Key, kv.Value);
            }
            else if (rawLastTrip != null) node.AddNode(rawLastTrip.CreateCopy());
            if (RevertBlocked) node.AddValue("revertBlocked", true);
            if (Destination != null) node.AddValue("destination", Destination.ToString());
        }

        /// <summary>One group's keys, in the order layout v2 wrote group 0's, with <c>loadOrder</c> after <c>currentSystem</c>.</summary>
        private void WriteGroup(int group, ConfigNode node)
        {
            if (group == 0 && rawTopLevel != null)
            {
                foreach (ConfigNode.Value v in rawTopLevel.values) node.AddValue(v.name, v.value);
                foreach (ConfigNode n in rawTopLevel.nodes) node.AddNode(n.CreateCopy());
                return;
            }
            GroupState g = groups[group];
            if (g.Materialized != null) node.AddValue("currentSystem", g.Materialized.SystemId.ToString());
            if (g.LoadOrder != 0) node.AddValue("loadOrder", g.LoadOrder.ToString(CultureInfo.InvariantCulture));
            if (g.SlotMap.Count > 0)
            {
                ConfigNode map = node.AddNode(SlotMapNode);
                var keys = new List<int>(g.SlotMap.Keys);
                keys.Sort();
                foreach (int k in keys)
                {
                    ConfigNode slot = map.AddNode("SLOT");
                    slot.AddValue("index", k);
                    slot.AddValue("name", Pool.PoolRegistry.Get(k)?.Definition.InternalName ?? "?");
                    slot.AddValue("vbid", g.SlotMap[k].ToString());
                }
            }
            if (g.Materialized != null) node.AddNode(g.Materialized.Save());
            else if (g.RawMaterialized != null) node.AddNode(g.RawMaterialized.CreateCopy());
        }

        private void LoadLastGroups(ConfigNode node)
        {
            lastGroup.Clear();
            if (node == null) return;
            foreach (ConfigNode entry in node.GetNodes("SYSTEM"))
            {
                string id = entry.GetValue("id");
                int group = -1;
                if (string.IsNullOrEmpty(id) || !entry.TryGetValue("group", ref group) || group < 0)
                {
                    Log.Error(LastGroupNode + ": unreadable entry " + id + " = " + entry.GetValue("group") + "; dropped.");
                    continue;
                }
                // Kept by its text, readable or not: an id this build cannot parse is written back as it was.
                lastGroup[id] = group;
            }
        }

        private void SaveLastGroups(ConfigNode node)
        {
            if (lastGroup.Count == 0) return;
            ConfigNode root = node.AddNode(LastGroupNode);
            var keys = new List<string>(lastGroup.Keys);
            keys.Sort(StringComparer.Ordinal);
            foreach (string k in keys)
            {
                ConfigNode entry = root.AddNode("SYSTEM");
                entry.AddValue("id", k);
                entry.AddValue("group", lastGroup[k].ToString(CultureInfo.InvariantCulture));
            }
        }

        private void LoadLastTrip(ConfigNode node)
        {
            lastTrip = null;
            rawLastTrip = null;
            if (node == null) return;
            var values = new List<KeyValuePair<string, string>>();
            foreach (ConfigNode.Value v in node.values) values.Add(new KeyValuePair<string, string>(v.name, v.value));
            if (Traveller.TryFromValues(values, out Traveller t, out string error)) lastTrip = t;
            else
            {
                // Kept as it is, so a record this build cannot read is never lost from the save.
                rawLastTrip = node.CreateCopy();
                Log.Warn("The last trip's record could not be read (" + error + "); kept unchanged.");
            }
        }

        private static int ReadInt(ConfigNode node, string key, int fallback)
        {
            int value = fallback;
            return node.TryGetValue(key, ref value) ? value : fallback;
        }
    }
}
