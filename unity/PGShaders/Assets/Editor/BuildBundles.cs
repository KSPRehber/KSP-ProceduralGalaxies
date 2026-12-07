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
                int broken = 0;
                foreach (string path in shaders) if (Report(path)) broken++;
                // A shader with errors ships as a fallback that draws something else (looks B5 step 0): refuse to build.
                if (broken > 0) throw new InvalidOperationException(broken + " shader(s) have compile errors; see the PGShaders lines above.");
                // A single variant or pass can still fail while the bundles compile (texture plan step 3: a sampler that one
                // pass optimised away); Unity only logs it and ships the bundle. Count those errors and refuse too.
                int variantErrors = 0;
                Application.LogCallback onLog = (message, stack, type) =>
                {
                    if (message != null && message.StartsWith("Shader error in", StringComparison.Ordinal)) variantErrors++;
                };
                Application.logMessageReceived += onLog;
                try
                {
                    foreach (Target t in Targets) Build(t, shaders, outDir);
                }
                finally
                {
                    Application.logMessageReceived -= onLog;
                }
                if (variantErrors > 0) throw new InvalidOperationException(variantErrors + " shader variant error(s) while building; see the 'Shader error in' lines above.");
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

        /// <summary>
        /// Logs a shader's compile errors and warnings and its pass count; true when it has errors. Unity prints the error
        /// text itself as "Shader error in '...'" in the log (GetShaderMessages often comes back empty).
        /// </summary>
        private static bool Report(string path)
        {
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
            if (shader == null) return false;
            ShaderMessage[] messages = ShaderUtil.GetShaderMessages(shader);
            var mat = new Material(shader);
            Debug.Log("PGShaders: " + shader.name + " errors=" + ShaderUtil.ShaderHasError(shader) + " supported=" + shader.isSupported +
                      " passes=" + mat.passCount + " messages=" + messages.Length);
            foreach (ShaderMessage m in messages)
                Debug.Log("PGShaders:   " + m.severity + " " + m.platform + " line " + m.line + ": " + m.message);
            UnityEngine.Object.DestroyImmediate(mat);
            return ShaderUtil.ShaderHasError(shader);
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
