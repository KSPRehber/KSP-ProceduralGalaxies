using System;
using System.Globalization;
using System.IO;
using ProceduralGalaxies.Core.Browse;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Surface;
using UnityEngine;

namespace ProceduralGalaxies.UI
{
    /// <summary>
    /// The Settings tab (ui-design §6.6). Galaxy card: seed and density, read-only, because both are locked at
    /// save creation (§12). Ground card: "Rock collisions" (which rock-field rocks vessels can hit). Lists card: live
    /// update rate and "Favorites first". Tracking Station card: "Stock vessel list". Ground, Lists and Tracking Station are
    /// kept per install in <see cref="NavigatorSettings"/>.
    /// About card: versions.
    ///
    /// Omitted on purpose: the "Map detail" steppers and "Open the galaxy map with this window" have no backing
    /// value until the galaxy map exists, and a control that changes nothing is worse than none.
    /// </summary>
    internal sealed class SettingsPanel : SidebarPanel
    {
        private static readonly int[] Rates = { 4, 5, 8, 10 };

        private static readonly (RockColliderLevel Level, string Label)[] RockLevels =
        {
            (RockColliderLevel.Off, "Off"), (RockColliderLevel.Boulders, "Boulders"), (RockColliderLevel.RocksAndBoulders, "Rocks and boulders"),
        };

        private bool builtWithGalaxy;
        private int builtRevision;

        public override string Title => "Settings";

        protected override void Rebuild()
        {
            var ctx = GalaxyContext.Get();
            builtWithGalaxy = ctx != null;
            builtRevision = NavigatorSettings.Revision;
            if (ctx == null)
            {
                GalaxyContext.BuildNoGalaxy(Host);
                return;
            }

            UIF.PanelHeader(Host, "Settings", null);
            UIF.ScrollView(Host, out El col, "settings").Flex(1f, 1f);

            BuildGalaxyCard(col, ctx);
            BuildGroundCard(col);
            BuildListsCard(col);
            BuildTrackingCard(col);
            BuildTravelCard(col);
            BuildAboutCard(col);
        }

        protected override void Poll()
        {
            if ((GalaxyContext.Get() != null) != builtWithGalaxy) MarkDirty();
            if (NavigatorSettings.Revision != builtRevision) MarkDirty(); // changed elsewhere (dev routes)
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

        /// <summary>
        /// Rock collisions: which rocks of the rock fields vessels and kerbals can hit. Takes effect at once, in flight too.
        /// </summary>
        private void BuildGroundCard(El parent)
        {
            var card = UIF.Card(parent, "Ground").Column(Theme.Space2).Pad(Theme.Space3);
            UIF.Label(card, "Ground", Theme.FontSm).Bold();

            var rocks = UIF.Box(card, "RockCollisions").Column(Theme.Space1).Pad(Theme.Space2);
            UIF.Label(rocks, "Rock collisions", Theme.FontSm);
            UIF.Muted(rocks, "Which rocks vessels and kerbals can hit. Boulders are 1.2 m and up. Rocks are 0.4 m and up and " +
                             "stand at least 25 cm out of the ground; with them on, rock fields are rough ground, so drive slowly. " +
                             "Smaller stones never collide.").Body();
            // UI-VERIFY: three chips share the narrow panel's width; "Rocks and boulders" must fit at FontXs.
            var chips = UIF.Box(rocks, "Chips").Row(Theme.Space1).H(24);
            RockColliderLevel current = NavigatorSettings.RockCollisions;
            foreach (var (level, label) in RockLevels)
            {
                RockColliderLevel value = level;
                bool on = current == level;
                var b = UIF.Button(chips, label, () =>
                {
                    NavigatorSettings.RockCollisions = value;
                    MarkDirty();
                }, on ? BtnStyle.Selected : BtnStyle.Ghost, 24, Theme.Space1);
                b.Label.Size(Theme.FontXs);
                if (!on) b.Label.Color(Theme.MutedForeground);
                b.E.PrefW(0).Flex(1f);
            }
            UIF.Muted(rocks, "A rock that appears inside a vessel stays passable until that vessel leaves.").Body();
            UIF.Switch(card, "Show collision shapes", "Draws each rock's collision shape in green, within 80 m. Not saved.",
                       Pool.PGRockMod.ShowColliderShapes, on =>
                       {
                           Pool.PGRockMod.ShowColliderShapes = on;
                           MarkDirty();
                       });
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

        /// <summary>The Tracking Station's vessel list: ours (every vessel, live and parked) or stock's (docs/double-pool-plan.md step 4b).</summary>
        /// <summary>P4 step 6 (O17): the capture node a trip leaves at the arrival's periapsis.</summary>
        private void BuildTravelCard(El parent)
        {
            var card = UIF.Card(parent, "Travel").Column(Theme.Space2).Pad(Theme.Space3);
            UIF.Label(card, "Travel", Theme.FontSm).Bold();
            UIF.Switch(card, "Capture node on arrival", "After a trip, adds a maneuver node at the closest point to the star that " +
                                                        "puts the vessel on a circular orbit there. Fly it, or delete it.",
                       NavigatorSettings.CaptureNodeOnArrival, on =>
                       {
                           NavigatorSettings.CaptureNodeOnArrival = on;
                           MarkDirty();
                       });
        }

        private void BuildTrackingCard(El parent)
        {
            var card = UIF.Card(parent, "TrackingStation").Column(Theme.Space2).Pad(Theme.Space3);
            UIF.Label(card, "Tracking Station", Theme.FontSm).Bold();
            UIF.Switch(card, "Stock vessel list", "Shows KSP's own vessel list in the Tracking Station. It lists only the vessels KSP has " +
                                                  "loaded: vessels parked in other systems are not in it, and Fly cannot load their system.",
                       NavigatorSettings.StockVesselList, on =>
                       {
                           NavigatorSettings.StockVesselList = on;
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
    /// The Settings tab's settings, per install rather than per save (ui-design §6.6): ConfigNodes in
    /// GameData/ProceduralGalaxies/PluginData/Settings.cfg, read on first use and written on every change.
    /// <c>PG_NAVIGATOR</c> holds the list settings, <c>PG_GROUND</c> the rock collisions, <c>PG_TRACKING</c> the Tracking
    /// Station's list, <c>PG_TRAVEL</c> the capture node on arrival. Main thread only (ConfigNode and KSPUtil are KSP API).
    /// <see cref="Revision"/> lets panels, the rock fields and the Tracking Station list notice a change without subscribing
    /// to anything.
    /// </summary>
    internal static class NavigatorSettings
    {
        private const string NodeName = "PG_NAVIGATOR";
        private const string GroundNodeName = "PG_GROUND";
        private const string TrackingNodeName = "PG_TRACKING";
        private const string TravelNodeName = "PG_TRAVEL";
        private const int DefaultHz = 5;

        private static bool loaded;
        private static int liveHz = DefaultHz;
        private static bool favoritesFirst;
        private static RockColliderLevel rockCollisions = RockColliders.DefaultLevel;
        private static bool stockVesselList;
        private static bool captureNodeOnArrival = true;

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

        /// <summary>
        /// Which rocks of the rock fields vessels and kerbals can hit: none, boulders (1.2 m and up), or rocks and boulders
        /// (0.4 m and up, the default). Read every frame by <c>PGRockMod</c>, so a change takes effect at once.
        /// </summary>
        public static RockColliderLevel RockCollisions
        {
            get
            {
                Load();
                return rockCollisions;
            }
            set
            {
                Load();
                if (value == rockCollisions) return;
                rockCollisions = value;
                Changed();
            }
        }

        /// <summary>
        /// The Tracking Station shows stock's vessel list instead of ours (TrackingStation/TrackingList.cs). Off by default;
        /// takes effect at once.
        /// </summary>
        public static bool StockVesselList
        {
            get
            {
                Load();
                return stockVesselList;
            }
            set
            {
                Load();
                if (value == stockVesselList) return;
                stockVesselList = value;
                Changed();
            }
        }

        /// <summary>A trip leaves a capture node at its arrival's periapsis (P4 step 6, O17). On by default.</summary>
        public static bool CaptureNodeOnArrival
        {
            get
            {
                Load();
                return captureNodeOnArrival;
            }
            set
            {
                Load();
                if (value == captureNodeOnArrival) return;
                captureNodeOnArrival = value;
                Changed();
            }
        }

        /// <summary>Dev (agent bridge): sets <see cref="RockCollisions"/> for this session without writing the file.</summary>
        public static void SetRockCollisionsForSession(RockColliderLevel level)
        {
            Load();
            if (level == rockCollisions) return;
            rockCollisions = level;
            Revision++;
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
                ConfigNode root = ConfigNode.Load(path);
                ConfigNode node = root?.GetNode(NodeName);
                if (node != null)
                {
                    int hz = DefaultHz;
                    if (node.TryGetValue("liveHz", ref hz)) liveHz = Clamp(hz);
                    bool fav = false;
                    if (node.TryGetValue("favoritesFirst", ref fav)) favoritesFirst = fav;
                }
                ConfigNode ground = root?.GetNode(GroundNodeName);
                string rocks = null;
                if (ground != null && ground.TryGetValue("rockCollisions", ref rocks) && RockColliders.TryParse(rocks, out RockColliderLevel level))
                    rockCollisions = level;
                ConfigNode tracking = root?.GetNode(TrackingNodeName);
                bool stock = false;
                if (tracking != null && tracking.TryGetValue("stockVesselList", ref stock)) stockVesselList = stock;
                ConfigNode travel = root?.GetNode(TravelNodeName);
                bool capture = true;
                if (travel != null && travel.TryGetValue("captureNodeOnArrival", ref capture)) captureNodeOnArrival = capture;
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
                ConfigNode ground = root.AddNode(GroundNodeName);
                ground.AddValue("rockCollisions", RockColliders.Key(rockCollisions));
                ConfigNode tracking = root.AddNode(TrackingNodeName);
                tracking.AddValue("stockVesselList", stockVesselList);
                ConfigNode travel = root.AddNode(TravelNodeName);
                travel.AddValue("captureNodeOnArrival", captureNodeOnArrival);
                root.Save(path);
            }
            catch (Exception e)
            {
                Log.Warn("Could not save navigator settings: " + e.Message);
            }
        }
    }
}
