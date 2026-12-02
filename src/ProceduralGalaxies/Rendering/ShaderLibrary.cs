using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace ProceduralGalaxies.Rendering
{
    /// <summary>
    /// Loads the mod's own shaders (docs/p5-plan.md decision 9, research 20 §5.5) from
    /// <c>GameData/ProceduralGalaxies/Shaders/pgshaders-&lt;platform&gt;.unity3d</c>, built from <c>unity/PGShaders</c>
    /// with Unity 2019.4.18f1.
    /// <para>The bundle is picked by <see cref="Application.platform"/>: the Windows bundle carries Direct3D 11 and
    /// OpenGL (so <c>-force-glcore</c> and Proton need nothing else), Linux carries OpenGL and Vulkan, macOS carries
    /// Metal and OpenGL. Each shader is checked with <see cref="Shader.isSupported"/>. A missing bundle or an unsupported
    /// shader is logged once, and <see cref="Get"/> returns null: callers then keep the stock look.</para>
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class ShaderLibrary : MonoBehaviour
    {
        private static readonly Dictionary<string, Shader> Shaders = new Dictionary<string, Shader>(StringComparer.Ordinal);

        /// <summary>The bundle file that was (or would have been) loaded.</summary>
        public static string BundlePath { get; private set; }

        /// <summary>Why no shader is available, or null when the bundle loaded.</summary>
        public static string Problem { get; private set; } = "not loaded yet";

        public static IEnumerable<string> Names => Shaders.Keys;

        private void Awake()
        {
            DontDestroyOnLoad(gameObject);
            Load();
        }

        /// <summary>A loaded, supported shader by its name (e.g. "ProceduralGalaxies/SkyStars"), or null.</summary>
        public static Shader Get(string name)
        {
            return Shaders.TryGetValue(name, out Shader s) && s != null && s.isSupported ? s : null;
        }

        /// <summary>Whether <paramref name="name"/> is in the bundle and supported on this graphics device.</summary>
        public static bool IsSupported(string name) => Get(name) != null;

        private static string Suffix()
        {
            switch (Application.platform)
            {
                case RuntimePlatform.WindowsPlayer: return "windows";
                case RuntimePlatform.OSXPlayer: return "macosx";
                default: return "linux";
            }
        }

        private static void Load()
        {
            BundlePath = Path.Combine(KSPUtil.ApplicationRootPath, "GameData", "ProceduralGalaxies", "Shaders", "pgshaders-" + Suffix() + ".unity3d");
            if (!File.Exists(BundlePath))
            {
                Problem = "missing " + BundlePath;
                Log.Warn("Shaders: " + Problem + "; generated sky and planet effects keep the stock look.");
                return;
            }
            AssetBundle bundle = null;
            try
            {
                bundle = AssetBundle.LoadFromFile(BundlePath);
                if (bundle == null)
                {
                    Problem = "could not load " + BundlePath + " (built with another Unity version?)";
                    Log.Error("Shaders: " + Problem);
                    return;
                }
                var supported = new List<string>();
                var unsupported = new List<string>();
                foreach (Shader s in bundle.LoadAllAssets<Shader>())
                {
                    if (s == null) continue;
                    Shaders[s.name] = s;
                    (s.isSupported ? supported : unsupported).Add(s.name);
                }
                Problem = Shaders.Count == 0 ? "the bundle holds no shaders" : null;
                Log.Info("Shaders: " + Path.GetFileName(BundlePath) + " on " + SystemInfo.graphicsDeviceType + ": " + supported.Count + " supported" +
                         (supported.Count > 0 ? " (" + string.Join(", ", supported.ToArray()) + ")" : "") +
                         (unsupported.Count > 0 ? "; not supported: " + string.Join(", ", unsupported.ToArray()) : ""));
            }
            catch (Exception e)
            {
                Problem = "loading failed: " + e.Message;
                Log.Error("Shaders: " + Problem);
            }
            finally
            {
                // Shaders stay loaded after the bundle is unloaded with false (only the bundle's file handle goes).
                if (bundle != null) bundle.Unload(false);
            }
        }
    }
}
