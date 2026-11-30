using System;
using System.Globalization;
using System.IO;
using ProceduralGalaxies.Core.Browse;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Model;
using UnityEngine;

namespace ProceduralGalaxies.UI
{
    /// <summary>
    /// The Settings tab (ui-design §6.6). Galaxy card: seed and density, read-only, because both are locked at
    /// save creation (§12). Lists card: live update rate and "Favorites first", kept per install in
    /// <see cref="NavigatorSettings"/>. About card: versions.
    ///
    /// Omitted on purpose: the "Map detail" steppers and "Open the galaxy map with this window" have no backing
    /// value until the galaxy map exists, and a control that changes nothing is worse than none.
    /// </summary>
    internal sealed class SettingsPanel : SidebarPanel
    {
        private static readonly int[] Rates = { 4, 5, 8, 10 };

        private bool builtWithGalaxy;

        public override string Title => "Settings";

        protected override void Rebuild()
        {
            var ctx = GalaxyContext.Get();
            builtWithGalaxy = ctx != null;
            if (ctx == null)
            {
                GalaxyContext.BuildNoGalaxy(Host);
                return;
            }

            UIF.PanelHeader(Host, "Settings", null);
            UIF.ScrollView(Host, out El col, "settings").Flex(1f, 1f);

            BuildGalaxyCard(col, ctx);
            BuildListsCard(col);
            BuildAboutCard(col);
        }

        protected override void Poll()
        {
            if ((GalaxyContext.Get() != null) != builtWithGalaxy) MarkDirty();
        }

        private void BuildGalaxyCard(El parent, GalaxyContext ctx)
        {
            var card = UIF.Card(parent, "Galaxy").Column(Theme.Space2).Pad(Theme.Space3);
            UIF.Label(card, "Galaxy", Theme.FontSm).Bold();

            string seed = GalaxySeed.Format(ctx.Seed);
            UIF.Muted(card, "SEED");
            var seedRow = UIF.Box(card, "Seed").Row(Theme.Space2).H(30);
            UIF.TextField(seedRow, seed, null, 30).Interactable(false).E.PrefW(0).Flex(1f);
            UIF.Button(seedRow, "Copy", () =>
            {
                GUIUtility.systemCopyBuffer = seed;
                Owner?.Toast("Copied", "Seed " + seed);
            }, BtnStyle.Ghost, 30).E.W(64);

            var locked = UIF.Box(card, "Locked").Row(Theme.Space2).ChildAlign(TextAnchor.UpperLeft);
            UIF.Badge(locked, "Locked", Theme.Status("warning"));
            UIF.Muted(locked, "This save already has a galaxy. Start a new save to use another seed.").Body().E.PrefW(0).Flex(1f);

            UIF.Muted(card, "STAR DENSITY");
            var densRow = UIF.Box(card, "Density").Row(Theme.Space2).H(30);
            UIF.TextField(densRow, BrowseFormat.Number(ctx.DensityPerMille / 10.0, ctx.DensityPerMille % 10 == 0 ? 0 : 1) + "%", null, 30)
               .Interactable(false).E.PrefW(0).Flex(1f);

            // "Current sector" is the sector the origin is in: the current system's, or the fallback sector when
            // nothing is materialized (see GalaxyContext.FallbackSector). StarCount is a few hashes, not a
            // generation, so it is fine on the main thread.
            SectorCoord sector = ctx.HomeSector;
            int stars = ctx.Stars.StarCount(sector);
            UIF.Muted(card, "Set when this save was created, together with the seed. " +
                            BrowseFormat.Count(stars, "star", "stars") + " in sector " + sector + ".").Body();
        }

        private void BuildListsCard(El parent)
        {
            var card = UIF.Card(parent, "Lists").Column(Theme.Space2).Pad(Theme.Space3);
            UIF.Label(card, "Lists", Theme.FontSm).Bold();

            var rate = UIF.Box(card, "Rate").Column(Theme.Space1).Pad(Theme.Space2);
            UIF.Label(rate, "Live update rate", Theme.FontSm);
            UIF.Muted(rate, "How often visible rows refresh their numbers. Lower is cheaper.").Body();
            var chips = UIF.Box(rate, "Chips").Row(Theme.Space1).H(24);
            foreach (int hz in Rates)
            {
                int value = hz;
                bool on = NavigatorSettings.LiveHz == hz;
                var b = UIF.Button(chips, hz.ToString(CultureInfo.InvariantCulture) + " Hz", () =>
                {
                    NavigatorSettings.LiveHz = value;
                    MarkDirty();
                }, on ? BtnStyle.Selected : BtnStyle.Ghost, 24, Theme.Space1);
                b.Label.Size(Theme.FontXs);
                if (!on) b.Label.Color(Theme.MutedForeground);
                b.E.PrefW(0).Flex(1f);
            }

            UIF.Switch(card, "Favorites first", "Favorites sort above everything else in the star list.",
                       NavigatorSettings.FavoritesFirst, on =>
                       {
                           NavigatorSettings.FavoritesFirst = on;
                           MarkDirty();
                       });
        }

        private static void BuildAboutCard(El parent)
        {
            var card = UIF.Card(parent, "About").Column(Theme.Space1).Pad(Theme.Space3);
            var sc = GalaxyScenario.Instance;
            AboutRow(card, "MOD VERSION", typeof(GalaxyScenario).Assembly.GetName().Version.ToString());
            string gen = GeneratorVersion.Current.ToString(CultureInfo.InvariantCulture);
            if (sc != null && sc.SaveGeneratorVersion != GeneratorVersion.Current)
                gen += " (save: " + sc.SaveGeneratorVersion.ToString(CultureInfo.InvariantCulture) + ")";
            AboutRow(card, "GENERATOR VERSION", gen);
            AboutRow(card, "POOL LAYOUT", Pool.PoolLayout.Version.ToString(CultureInfo.InvariantCulture));
        }

        private static void AboutRow(El card, string label, string value)
        {
            var row = UIF.Box(card, "Row").Row(Theme.Space2).H(20);
            UIF.Muted(row, label);
            UIF.Grow(row);
            UIF.Label(row, value, Theme.FontSm);
        }
    }

    /// <summary>
    /// Presentation settings, per install rather than per save (ui-design §6.6): a two-value ConfigNode in
    /// GameData/ProceduralGalaxies/PluginData/Settings.cfg, read on first use and written on every change.
    /// Main thread only (ConfigNode and KSPUtil are KSP API). <see cref="Revision"/> lets panels notice a change
    /// without subscribing to anything.
    /// </summary>
    internal static class NavigatorSettings
    {
        private const string NodeName = "PG_NAVIGATOR";
        private const int DefaultHz = 5;

        private static bool loaded;
        private static int liveHz = DefaultHz;
        private static bool favoritesFirst;

        /// <summary>Bumped on every change.</summary>
        public static int Revision { get; private set; }

        /// <summary>Live update rate of visible list rows and detail fields: 4, 5, 8 or 10 Hz.</summary>
        public static int LiveHz
        {
            get
            {
                Load();
                return liveHz;
            }
            set
            {
                Load();
                int v = Clamp(value);
                if (v == liveHz) return;
                liveHz = v;
                Changed();
            }
        }

        /// <summary>Favourites sort above everything else in the star list.</summary>
        public static bool FavoritesFirst
        {
            get
            {
                Load();
                return favoritesFirst;
            }
            set
            {
                Load();
                if (value == favoritesFirst) return;
                favoritesFirst = value;
                Changed();
            }
        }

        private static string FilePath =>
            Path.Combine(KSPUtil.ApplicationRootPath, "GameData", "ProceduralGalaxies", "PluginData", "Settings.cfg");

        private static int Clamp(int hz) => hz <= 4 ? 4 : hz <= 5 ? 5 : hz <= 8 ? 8 : 10;

        private static void Load()
        {
            if (loaded) return;
            loaded = true;
            try
            {
                string path = FilePath;
                if (!File.Exists(path)) return;
                ConfigNode node = ConfigNode.Load(path)?.GetNode(NodeName);
                if (node == null) return;
                int hz = DefaultHz;
                if (node.TryGetValue("liveHz", ref hz)) liveHz = Clamp(hz);
                bool fav = false;
                if (node.TryGetValue("favoritesFirst", ref fav)) favoritesFirst = fav;
            }
            catch (Exception e)
            {
                Log.Warn("Could not read navigator settings: " + e.Message);
            }
        }

        private static void Changed()
        {
            Revision++;
            try
            {
                string path = FilePath;
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                var root = new ConfigNode();
                ConfigNode node = root.AddNode(NodeName);
                node.AddValue("liveHz", liveHz);
                node.AddValue("favoritesFirst", favoritesFirst);
                root.Save(path);
            }
            catch (Exception e)
            {
                Log.Warn("Could not save navigator settings: " + e.Message);
            }
        }
    }
}
