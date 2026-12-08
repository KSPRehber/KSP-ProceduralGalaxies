using System;

namespace ProceduralGalaxies.GalaxyMap
{
    /// <summary>
    /// Settings of the galaxy map (docs/p5-plan.md step 6b). Override with a node anywhere in GameData:
    /// <code>PG_MAP { handoff = true  volume = true  volumeSteps = 64  volumeLaneDust = 1  volumeDiffuseDust = 0.5  volumeNoise = 0.35  volumeNearExposure = 0.04 }</code>
    /// The dev routes change them at runtime. A settings screen comes with the UI work (P6).
    /// </summary>
    internal static class MapSettings
    {
        public const string NodeName = "PG_MAP";

        private static bool loaded;
        private static bool handoff = true;
        private static bool volume = true;
        private static int volumeSteps = 64;
        private static double volumeLaneDust = 1, volumeDiffuseDust = 0.5, volumeNoise = 0.35, volumeNearExposure = 0.04;

        /// <summary>
        /// Scrolling out past KSP's furthest map zoom opens the galaxy map on the current system, and zooming back into it
        /// returns to KSP's map.
        /// </summary>
        public static bool Handoff { get { EnsureLoaded(); return handoff; } set { handoff = value; } }

        /// <summary>
        /// The galaxy drawn as a ray-marched volume (deep-sky plan step 5), faded out in close views as the flat image was. Off,
        /// or when the shader is missing: the flat galaxy image in five slices, as before.
        /// </summary>
        public static bool Volume { get { EnsureLoaded(); return volume; } set { volume = value; } }

        /// <summary>March steps per ray (4–512).</summary>
        public static int VolumeSteps { get { EnsureLoaded(); return volumeSteps; } set { volumeSteps = Math.Max(4, Math.Min(512, value)); } }

        /// <summary>Strength of the arms' dust lanes (1 = the face-on image's).</summary>
        public static double VolumeLaneDust { get { EnsureLoaded(); return volumeLaneDust; } set { volumeLaneDust = Math.Max(0, value); } }

        /// <summary>Strength of the sky's diffuse dust (the dark band seen edge-on).</summary>
        public static double VolumeDiffuseDust { get { EnsureLoaded(); return volumeDiffuseDust; } set { volumeDiffuseDust = Math.Max(0, value); } }

        /// <summary>
        /// Exposure of the volume in close views (2 000 ly wide and less), rising to 1 for whole-galaxy views (60 000 ly): from
        /// inside the disc a line of sight collects far more light than a face-on column, which the tone map is tuned for.
        /// </summary>
        public static double VolumeNearExposure { get { EnsureLoaded(); return volumeNearExposure; } set { volumeNearExposure = Math.Max(1e-4, Math.Min(1, value)); } }

        /// <summary>How much 3D noise breaks up the dust (0–1).</summary>
        public static double VolumeNoise { get { EnsureLoaded(); return volumeNoise; } set { volumeNoise = Math.Max(0, Math.Min(1, value)); } }

        private static void EnsureLoaded()
        {
            if (loaded) return;
            GameDatabase db = GameDatabase.Instance;
            if (db == null || !db.IsReady()) return;
            loaded = true;
            foreach (ConfigNode node in db.GetConfigNodes(NodeName))
            {
                node.TryGetValue("handoff", ref handoff);
                node.TryGetValue("volume", ref volume);
                node.TryGetValue("volumeSteps", ref volumeSteps);
                node.TryGetValue("volumeLaneDust", ref volumeLaneDust);
                node.TryGetValue("volumeDiffuseDust", ref volumeDiffuseDust);
                node.TryGetValue("volumeNoise", ref volumeNoise);
                node.TryGetValue("volumeNearExposure", ref volumeNearExposure);
            }
            volumeSteps = Math.Max(4, Math.Min(512, volumeSteps));
            Log.Info("Map settings: handoff=" + handoff + ", volume=" + volume + " (" + volumeSteps + " steps, lanes " + volumeLaneDust +
                     ", diffuse dust " + volumeDiffuseDust + ", noise " + volumeNoise + ")");
        }
    }
}
