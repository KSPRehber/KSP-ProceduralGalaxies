using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using ProceduralGalaxies.Core.Determinism;
using UnityEngine;

namespace ProceduralGalaxies
{
    /// <summary>Runs once at game start: logs versions, applies Harmony patches, checks for conflicting mods.</summary>
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class Bootstrap : MonoBehaviour
    {
        public const string HarmonyId = "com.ksprehber.proceduralgalaxies";

        internal static List<string> Conflicts { get; private set; } = new List<string>();

        private void Awake()
        {
            Log.Info("v" + Assembly.GetExecutingAssembly().GetName().Version +
                     ", generatorVersion " + GeneratorVersion.Current +
                     ", poolVersion " + Pool.PoolLayout.Version);

            Conflicts = Compatibility.FindConflicts();
            foreach (string c in Conflicts) Log.Error("Incompatible mod installed. " + c);

            // No patches exist yet; this keeps the patching path exercised from the first build.
            new Harmony(HarmonyId).PatchAll(Assembly.GetExecutingAssembly());
            StockFixes.SceneSwitchLeaks.Register();
        }
    }

    /// <summary>Shows the conflict warning once the main menu (and its UI) exists.</summary>
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public sealed class ConflictWarning : MonoBehaviour
    {
        private void Start()
        {
            if (Bootstrap.Conflicts.Count == 0) return;
            PopupDialog.SpawnPopupDialog(
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                "ProceduralGalaxiesConflict",
                "ProceduralGalaxies: incompatible mods",
                "ProceduralGalaxies will not work correctly with:\n\n" + string.Join("\n", Bootstrap.Conflicts) +
                "\n\nRemove one of them before playing.",
                "OK", false, HighLogic.UISkin);
        }
    }
}
