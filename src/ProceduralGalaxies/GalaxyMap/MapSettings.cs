namespace ProceduralGalaxies.GalaxyMap
{
    /// <summary>
    /// Settings of the galaxy map (docs/p5-plan.md step 6b). Override with a node anywhere in GameData:
    /// <code>PG_MAP { handoff = true }</code>
    /// The dev routes change them at runtime. A settings screen comes with the UI work (P6).
    /// </summary>
    internal static class MapSettings
    {
        public const string NodeName = "PG_MAP";

        private static bool loaded;
        private static bool handoff = true;

        /// <summary>
        /// Scrolling out past KSP's furthest map zoom opens the galaxy map on the current system, and zooming back into it
        /// returns to KSP's map.
        /// </summary>
        public static bool Handoff { get { EnsureLoaded(); return handoff; } set { handoff = value; } }

        private static void EnsureLoaded()
        {
            if (loaded) return;
            GameDatabase db = GameDatabase.Instance;
            if (db == null || !db.IsReady()) return;
            loaded = true;
            foreach (ConfigNode node in db.GetConfigNodes(NodeName)) node.TryGetValue("handoff", ref handoff);
            Log.Info("Map settings: handoff=" + handoff);
        }
    }
}
