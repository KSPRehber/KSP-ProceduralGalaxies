namespace ProceduralGalaxies.Rendering
{
    /// <summary>
    /// Settings of the generated sky (docs/p5-plan.md step 4). Override with a node anywhere in GameData:
    /// <code>PG_SKY { enabled = true  constellations = false  stockBackground = false  nebulae = false }</code>
    /// The dev routes change them at runtime. A settings screen comes with the UI work (P6).
    /// </summary>
    internal static class SkySettings
    {
        public const string NodeName = "PG_SKY";

        private static bool loaded;
        private static bool enabled = true;
        private static bool constellations;
        private static bool stockBackground;
        private static bool nebulae;

        /// <summary>Draw the generated sky at all. Off: the stock sky, untouched.</summary>
        public static bool Enabled { get { EnsureLoaded(); return enabled; } set { enabled = value; } }

        /// <summary>Constellation lines (seeded figures from the visible stars). Default off.</summary>
        public static bool Constellations { get { EnsureLoaded(); return constellations; } set { constellations = value; } }

        /// <summary>Keep the stock Milky Way background (for skybox packs) and draw only our stars (and nebulae, when on) over it.</summary>
        public static bool StockBackground { get { EnsureLoaded(); return stockBackground; } set { stockBackground = value; } }

        /// <summary>
        /// Draw the glow of nebulae, supernova remnants and star clusters. Default off (owner, 2026-12-08: only the generated
        /// stars): to the eye nearly all of them are too faint to see, and their colours are those of long-exposure photos.
        /// Off or on, dark clouds stay in the far tier and still dim the stars behind them. A change rebuilds the skies.
        /// </summary>
        public static bool Nebulae { get { EnsureLoaded(); return nebulae; } set { nebulae = value; } }

        /// <summary>Stars brighter than the sprite limit within this distance are drawn as points; the far tier bakes the rest.</summary>
        public const double ResolveRadiusLy = 256;

        /// <summary>Far-tier face size (2048² BC1 with mips: 16.8 MB).</summary>
        public const int FaceResolution = 2048;

        /// <summary>The most resolved stars drawn.</summary>
        public const int MaxStars = 40000;

        private static void EnsureLoaded()
        {
            if (loaded) return;
            GameDatabase db = GameDatabase.Instance;
            if (db == null || !db.IsReady()) return;
            loaded = true;
            foreach (ConfigNode node in db.GetConfigNodes(NodeName))
            {
                node.TryGetValue("enabled", ref enabled);
                node.TryGetValue("constellations", ref constellations);
                node.TryGetValue("stockBackground", ref stockBackground);
                node.TryGetValue("nebulae", ref nebulae);
            }
            Log.Info("Sky settings: enabled=" + enabled + ", constellations=" + constellations + ", stockBackground=" + stockBackground + ", nebulae=" + nebulae);
        }
    }
}
