using System.Collections.Generic;
using System.Globalization;
using ProceduralGalaxies.Core.Delta;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Model;
using UnityEngine;

namespace ProceduralGalaxies
{
    /// <summary>
    /// Per-save galaxy state: seed, density, versions and the player's edits. The galaxy itself is never
    /// saved; it is regenerated from the seed. A new save starts uninitialized; the galaxy is created once,
    /// either automatically (random seed) or from the setup window, and its seed and density never change after.
    /// Later milestones add the slot map, parked vessels and the materialized system's stored values here.
    /// </summary>
    [KSPScenario(ScenarioCreationOptions.AddToAllGames,
        GameScenes.SPACECENTER, GameScenes.TRACKSTATION, GameScenes.FLIGHT, GameScenes.EDITOR)]
    public sealed class GalaxyScenario : ScenarioModule
    {
        private const string EditNode = "EDIT";

        public static GalaxyScenario Instance { get; private set; }

        /// <summary>False for a brand-new save until a seed has been chosen.</summary>
        public bool IsInitialized { get; private set; }
        public ulong Seed { get; private set; }
        /// <summary>Star density, per mille of realistic (1000 = 100 %). Locked with the seed.</summary>
        public int DensityPerMille { get; private set; } = 1000;
        public int SaveGeneratorVersion { get; private set; } = GeneratorVersion.Current;
        public int SavePoolVersion { get; private set; } = Pool.PoolLayout.Version;
        public DeltaLayer Edits { get; } = new DeltaLayer();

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
                Log.Error("Save was made with poolVersion " + SavePoolVersion + ", running " + Pool.PoolLayout.Version +
                          ". Vessel body references may be wrong.");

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
        }

        private static int ReadInt(ConfigNode node, string key, int fallback)
        {
            int value = fallback;
            return node.TryGetValue(key, ref value) ? value : fallback;
        }
    }
}
