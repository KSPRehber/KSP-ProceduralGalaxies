using System.Collections.Generic;
using System.Globalization;
using ProceduralGalaxies.Core.Delta;
using ProceduralGalaxies.Core.Determinism;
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
    /// <para>Pool state (M1): the slot→VBID map (<c>SLOTMAP</c>), the current system, the materialized system's exact
    /// body values (<c>MATERIALIZED</c>, re-applied on load), parked vessels per system (<c>PARKED</c>), the swap
    /// journal (<c>SWAP</c>), the last trip (<c>TRAVELLER</c>) and the revert block. See Persistence/ and Swap/.</para>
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
        private const string SwapNode = "SWAP";
        private const string TravellerNode = "TRAVELLER";
        private readonly Dictionary<int, Vbid> slotMap = new Dictionary<int, Vbid>();

        /// <summary>
        /// Which virtual body each pool slot shows in this save (absent = parked). Group 0's slots only: nothing loads into
        /// group 1 yet (docs/double-pool-plan.md step 1).
        /// </summary>
        public IReadOnlyDictionary<int, Vbid> SlotMap => slotMap;
        /// <summary>Star VBID of the materialized system, or null when the pool is parked.</summary>
        public Vbid CurrentSystem => Materialized?.SystemId;
        /// <summary>Exact values of the system the pool shows; null when parked.</summary>
        public MaterializedSystem Materialized { get; private set; }
        public ParkedVesselStore Parked { get; } = new ParkedVesselStore();
        /// <summary>Set by a swap; blocks revert in the flight that follows it, cleared by the next rollout.</summary>
        public bool RevertBlocked { get; set; }
        /// <summary>The travel destination (a star), set through <see cref="Navigation"/>; null when none (P5 step 6).</summary>
        public Vbid Destination { get; set; }
        /// <summary>Swap transaction journal (<c>SWAP</c> node), or null when no swap is in progress.</summary>
        public ConfigNode SwapJournal { get; set; }

        /// <summary>
        /// The last trip (<c>TRAVELLER</c> node: the Core <see cref="Traveller"/> values, format 2), written by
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

        public Vbid SlotVbid(int slot) => slotMap.TryGetValue(slot, out Vbid id) ? id : null;

        /// <summary>Records what the pool now shows (called by the swap code after re-skinning).</summary>
        public void SetMaterialized(MaterializedSystem system)
        {
            Materialized = system;
            rawMaterialized = null;
            slotMap.Clear();
            if (system == null) return;
            foreach (SlotAssignment a in system.Bodies) slotMap[a.Slot] = a.Spec.Id;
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
        }

        private void LoadPoolState(ConfigNode node)
        {
            slotMap.Clear();
            Materialized = null;
            ConfigNode map = node.GetNode(SlotMapNode);
            if (map != null)
            {
                foreach (ConfigNode slot in map.GetNodes("SLOT"))
                {
                    int index = -1;
                    if (slot.TryGetValue("index", ref index) && Vbid.TryParse(slot.GetValue("vbid"), out Vbid id)) slotMap[index] = id;
                    else Log.Error("SLOTMAP: unreadable entry " + slot.GetValue("index") + " = " + slot.GetValue("vbid"));
                }
            }

            ConfigNode mat = node.GetNode(MaterializedSystem.NodeName);
            if (mat != null)
            {
                Materialized = MaterializedSystem.Load(mat);
                if (Materialized == null)
                {
                    // Keep the raw node so a bad decode never erases the stored skin from the save.
                    rawMaterialized = mat.CreateCopy();
                    Log.Error("Stored system could not be decoded; the pool will not be re-skinned from this save");
                }
                else
                {
                    rawMaterialized = null;
                    string current = node.GetValue("currentSystem");
                    if (current != null && current != Materialized.SystemId.ToString())
                        Log.Error("currentSystem " + current + " differs from MATERIALIZED system " + Materialized.SystemId);
                    foreach (SlotAssignment a in Materialized.Bodies)
                        if (!a.Spec.Id.Equals(SlotVbid(a.Slot)))
                            Log.Error("SLOTMAP slot " + a.Slot + " = " + SlotVbid(a.Slot) + " disagrees with MATERIALIZED body " + a.Spec.Id);
                }
            }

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

            Log.Info("Pool state loaded: poolVersion " + SavePoolVersion + ", system " + (CurrentSystem?.ToString() ?? "<none>") +
                     ", " + slotMap.Count + " slots mapped, " + Parked.Count + " vessels parked" +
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
                Materialized = null;
                rawMaterialized = null;
                slotMap.Clear();
                SavePoolVersion = Pool.PoolLayout.Version;
                return;
            }
            Swap.SkinApplier.EnsureApplied(this);
            VbidStamping.Reconcile(this);
            // (a) A prefix layout (a v1 or v2 save under v3): its slots are this build's group 0, group 1 holds nothing, and
            // from now on it is written as this build's layout. Double pool step 2: group 1's state (a GROUP node) loads here.
            SavePoolVersion = Pool.PoolLayout.Version;
        }

        private ConfigNode rawMaterialized;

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
        }

        private void SavePoolState(ConfigNode node)
        {
            if (Materialized != null) node.AddValue("currentSystem", Materialized.SystemId.ToString());
            if (slotMap.Count > 0)
            {
                ConfigNode map = node.AddNode(SlotMapNode);
                var keys = new List<int>(slotMap.Keys);
                keys.Sort();
                foreach (int k in keys)
                {
                    ConfigNode slot = map.AddNode("SLOT");
                    slot.AddValue("index", k);
                    slot.AddValue("name", Pool.PoolRegistry.Get(k)?.Definition.InternalName ?? "?");
                    slot.AddValue("vbid", slotMap[k].ToString());
                }
            }
            if (Materialized != null) node.AddNode(Materialized.Save());
            else if (rawMaterialized != null) node.AddNode(rawMaterialized.CreateCopy());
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
