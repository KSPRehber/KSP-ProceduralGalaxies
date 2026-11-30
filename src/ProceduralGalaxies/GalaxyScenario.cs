using System;
using System.Collections.Generic;
using System.Globalization;
using ProceduralGalaxies.Core.Delta;
using ProceduralGalaxies.Core.Determinism;

namespace ProceduralGalaxies
{
    /// <summary>
    /// Per-save galaxy state: seed, versions and the player's edits. The galaxy itself is never
    /// saved; it is regenerated from the seed. Later milestones add the slot map, parked vessels
    /// and the materialized system's stored values here.
    /// </summary>
    [KSPScenario(ScenarioCreationOptions.AddToAllGames,
        GameScenes.SPACECENTER, GameScenes.TRACKSTATION, GameScenes.FLIGHT, GameScenes.EDITOR)]
    public sealed class GalaxyScenario : ScenarioModule
    {
        private const string EditNode = "EDIT";

        public static GalaxyScenario Instance { get; private set; }

        public ulong Seed { get; private set; }
        public int SaveGeneratorVersion { get; private set; } = GeneratorVersion.Current;
        public int SavePoolVersion { get; private set; } = PoolLayout.Version;
        public DeltaLayer Edits { get; } = new DeltaLayer();

        public override void OnAwake()
        {
            Instance = this;
            Seed = NewSeed();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public override void OnLoad(ConfigNode node)
        {
            string seedText = node.GetValue("seed");
            if (seedText != null && ulong.TryParse(seedText, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ulong seed))
                Seed = seed;
            else
                Log.Warn("Save has no galaxy seed; created " + Seed.ToString("X16", CultureInfo.InvariantCulture));

            SaveGeneratorVersion = ReadInt(node, "generatorVersion", GeneratorVersion.Current);
            SavePoolVersion = ReadInt(node, "poolVersion", PoolLayout.Version);
            if (SaveGeneratorVersion != GeneratorVersion.Current)
                Log.Warn("Save was made with generatorVersion " + SaveGeneratorVersion + ", running " + GeneratorVersion.Current);
            if (SavePoolVersion != PoolLayout.Version)
                Log.Error("Save was made with poolVersion " + SavePoolVersion + ", running " + PoolLayout.Version +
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
            node.AddValue("seed", Seed.ToString("X16", CultureInfo.InvariantCulture));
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

        /// <summary>A fresh galaxy seed for a new save. Not part of generation, so non-determinism is fine here.</summary>
        private static ulong NewSeed() => SplitMix64.Mix((ulong)Guid.NewGuid().GetHashCode() ^ (ulong)DateTime.UtcNow.Ticks);
    }
}
