using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace PGShaders
{
    /// <summary>
    /// Builds the mod's shader bundles, one per platform (docs/p5-plan.md decision 9, research 20 §5).
    /// <para>Headless: <c>Unity -batchmode -nographics -quit -projectPath unity/PGShaders -executeMethod
    /// PGShaders.BuildBundles.All -logFile -</c>, optionally with <c>-pgOut &lt;dir&gt;</c> (default: the repo's
    /// <c>GameData/ProceduralGalaxies/Shaders</c>). Every shader under <c>Assets/Shaders</c> goes into each bundle. The
    /// graphics APIs are pinned per target, so the variants compiled do not depend on this machine's settings, and the
    /// build is deterministic (same sources, same bytes).</para>
    /// <para>KSP 1.12.5 runs Unity 2019.4.18f1: build with exactly that editor, or the bundles will not load.</para>
    /// </summary>
    public static class BuildBundles
    {
        private struct Target
        {
            public BuildTarget BuildTarget;
            public string Suffix;
            public GraphicsDeviceType[] Apis;
        }

        private static readonly Target[] Targets =
        {
            // Windows KSP (and Proton) runs Direct3D 11; OpenGLCore covers -force-glcore.
            new Target { BuildTarget = BuildTarget.StandaloneWindows64, Suffix = "windows", Apis = new[] { GraphicsDeviceType.Direct3D11, GraphicsDeviceType.OpenGLCore } },
            // Native Linux KSP uses OpenGL by default.
            new Target { BuildTarget = BuildTarget.StandaloneLinux64, Suffix = "linux", Apis = new[] { GraphicsDeviceType.OpenGLCore, GraphicsDeviceType.Vulkan } },
            // Whether KSP on macOS runs Metal or OpenGL is still open (research 04 §7): both are cheap to include.
            new Target { BuildTarget = BuildTarget.StandaloneOSX, Suffix = "macosx", Apis = new[] { GraphicsDeviceType.Metal, GraphicsDeviceType.OpenGLCore } },
        };

        private const BuildAssetBundleOptions Options =
            BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.DeterministicAssetBundle | BuildAssetBundleOptions.ForceRebuildAssetBundle;

        [MenuItem("Procedural Galaxies/Build shader bundles")]
        public static void All()
        {
            try
            {
                string outDir = OutputDirectory();
                Directory.CreateDirectory(outDir);
                string[] shaders = ShaderPaths();
                Debug.Log("PGShaders: " + shaders.Length + " shaders: " + string.Join(", ", shaders));
                foreach (Target t in Targets) Build(t, shaders, outDir);
                Debug.Log("PGShaders: bundles written to " + outDir);
            }
            catch (Exception e)
            {
                Debug.LogError("PGShaders: build failed: " + e);
                if (Application.isBatchMode) EditorApplication.Exit(1);
                throw;
            }
        }

        private static void Build(Target t, string[] shaders, string outDir)
        {
            PlayerSettings.SetUseDefaultGraphicsAPIs(t.BuildTarget, false);
            PlayerSettings.SetGraphicsAPIs(t.BuildTarget, t.Apis);
            string name = "pgshaders-" + t.Suffix + ".unity3d";
            string work = Path.Combine("Build", t.Suffix);
            Directory.CreateDirectory(work);
            var build = new AssetBundleBuild { assetBundleName = name, assetNames = shaders };
            AssetBundleManifest manifest = BuildPipeline.BuildAssetBundles(work, new[] { build }, Options, t.BuildTarget);
            if (manifest == null) throw new InvalidOperationException("BuildAssetBundles returned no manifest for " + t.BuildTarget);
            string target = Path.Combine(outDir, name);
            File.Copy(Path.Combine(work, name), target, true);
            Debug.Log("PGShaders: " + t.BuildTarget + " (" + string.Join(", ", t.Apis) + ") -> " + target + ", " + new FileInfo(target).Length + " bytes");
        }

        private static string[] ShaderPaths()
        {
            string[] guids = AssetDatabase.FindAssets("t:Shader", new[] { "Assets/Shaders" });
            var paths = new string[guids.Length];
            for (int i = 0; i < guids.Length; i++) paths[i] = AssetDatabase.GUIDToAssetPath(guids[i]);
            Array.Sort(paths, StringComparer.Ordinal);
            if (paths.Length == 0) throw new InvalidOperationException("No shaders under Assets/Shaders.");
            return paths;
        }

        private static string OutputDirectory()
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == "-pgOut") return Path.GetFullPath(args[i + 1]);
            // unity/PGShaders -> repo root -> GameData/ProceduralGalaxies/Shaders
            return Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "..", "GameData", "ProceduralGalaxies", "Shaders"));
        }
    }
}
