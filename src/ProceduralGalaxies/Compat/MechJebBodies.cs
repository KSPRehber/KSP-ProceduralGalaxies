using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using KSP.Localization;
using ProceduralGalaxies.Pool;
using UnityEngine;

namespace ProceduralGalaxies.Compat
{
    /// <summary>
    /// MechJeb2 (GPL-3; its 2.15.4.0 build read for behaviour only, nothing copied). The one body list it offers the player is
    /// the stage-stats window's TWR body picker in the editor: <c>MechJebStageStatsHelper.AllStageStats</c> draws
    /// <c>GuiUtils.ComboBox.Box(TWRBody, bodies, this, false)</c>, where <c>bodies</c> is every <c>FlightGlobals.Bodies</c>
    /// entry's name and <c>TWRBody</c> an index into that list. A transpiler swaps that one call for <see cref="TravelBox"/>,
    /// which shows only bodies that are places to go (<see cref="NonTravelBodies"/>), with pool slots under their display
    /// names, and maps the choice back to the body list's index, so MechJeb's own index stays valid. Targets elsewhere in
    /// MechJeb come from stock's target, which never offers hidden bodies. Applied only when MechJeb2 is loaded; any mismatch
    /// logs once and leaves MechJeb alone.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    internal sealed class MechJebBodies : MonoBehaviour
    {
        internal static bool Present { get; private set; }
        internal static bool Patched { get; private set; }
        internal static string Failure { get; private set; }
        internal static int LastShown { get; private set; } = -1;

        private static MethodInfo box;
        private static Func<int, string[], object, bool, int> original;

        private void Start()
        {
            try
            {
                Assembly mj = null;
                foreach (AssemblyLoader.LoadedAssembly a in AssemblyLoader.loadedAssemblies)
                    if (a?.assembly != null && a.name == "MechJeb2") mj = a.assembly;
                Present = mj != null;
                if (!Present) return;
                Type helper = mj.GetType("MuMech.MechJebStageStatsHelper");
                Type combo = mj.GetType("MuMech.GuiUtils+ComboBox");
                MethodInfo draw = helper != null ? AccessTools.Method(helper, "AllStageStats") : null;
                box = combo != null ? AccessTools.Method(combo, "Box", new[] { typeof(int), typeof(string[]), typeof(object), typeof(bool) }) : null;
                if (draw == null || box == null || box.ReturnType != typeof(int) || !box.IsStatic)
                {
                    Fail("MechJeb's stage stats or combo box not found as expected");
                    return;
                }
                original = (Func<int, string[], object, bool, int>)Delegate.CreateDelegate(typeof(Func<int, string[], object, bool, int>), box);
                new Harmony("ProceduralGalaxies.Compat.MechJeb").Patch(draw, transpiler: new HarmonyMethod(typeof(MechJebBodies), nameof(Transpiler)));
                if (!Patched) Fail("the TWR body picker's call was not found in AllStageStats");
                else Log.Info("MechJeb: found; its TWR body picker lists only places to go.");
            }
            catch (Exception e)
            {
                Fail(e.Message);
            }
        }

        private static void Fail(string why)
        {
            Failure = why;
            Log.Warn("MechJeb: " + why + "; its body lists are left as they are.");
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo travel = AccessTools.Method(typeof(MechJebBodies), nameof(TravelBox));
            int replaced = 0;
            foreach (CodeInstruction ci in instructions)
            {
                if ((ci.opcode == System.Reflection.Emit.OpCodes.Call || ci.opcode == System.Reflection.Emit.OpCodes.Callvirt) &&
                    ci.operand is MethodInfo m && m == box)
                {
                    ci.opcode = System.Reflection.Emit.OpCodes.Call;
                    ci.operand = travel;
                    replaced++;
                }
                yield return ci;
            }
            Patched = replaced == 1;
            if (replaced > 1) Log.Warn("MechJeb: " + replaced + " combo boxes in AllStageStats now list only places to go (expected 1).");
        }

        private static readonly List<int> Index = new List<int>();
        private static readonly List<string> Names = new List<string>();
        private static string[] shown = new string[0];
        private static int builtFrame = -1;

        /// <summary>The picker's rows for <paramref name="entries"/> (one name per body, as MechJeb builds them): body indices and names.</summary>
        internal static void Build(string[] entries)
        {
            List<CelestialBody> bodies = FlightGlobals.Bodies;
            Index.Clear();
            Names.Clear();
            if (bodies == null || entries == null) return;
            for (int i = 0; i < bodies.Count && i < entries.Length; i++)
            {
                CelestialBody b = bodies[i];
                if (b == null || NonTravelBodies.Is(b)) continue;
                Index.Add(i);
                Names.Add(PoolRegistry.Find(b) != null ? b.displayName.LocalizeRemoveGender() : entries[i]);
            }
            if (shown.Length != Names.Count) shown = new string[Names.Count];
            Names.CopyTo(shown);
            LastShown = Names.Count;
        }

        /// <summary>For the dev route: what the picker would list now, built as <see cref="TravelBox"/> builds it.</summary>
        internal static List<string> Preview()
        {
            List<CelestialBody> bodies = FlightGlobals.Bodies;
            if (bodies == null) return new List<string>();
            var entries = new string[bodies.Count];
            for (int i = 0; i < bodies.Count; i++) entries[i] = bodies[i] != null ? bodies[i].GetName() : "";
            Build(entries);
            builtFrame = -1;
            return new List<string>(Names);
        }

        /// <summary>Same signature as MechJeb's <c>ComboBox.Box</c>; <paramref name="selectedItem"/> and the result are body indices.</summary>
        public static int TravelBox(int selectedItem, string[] entries, object caller, bool expandWidth)
        {
            List<CelestialBody> bodies = FlightGlobals.Bodies;
            if (bodies == null || entries == null || entries.Length != bodies.Count) return original(selectedItem, entries, caller, expandWidth);
            if (builtFrame != Time.frameCount)
            {
                builtFrame = Time.frameCount;
                Build(entries);
            }
            if (Index.Count == 0) return original(selectedItem, entries, caller, expandWidth);
            int at = Index.IndexOf(selectedItem);
            if (at < 0)
            {
                int home = FlightGlobals.GetHomeBodyIndex();
                at = Math.Max(0, Index.IndexOf(home));
            }
            int chosen = original(at, shown, caller, expandWidth);
            return chosen >= 0 && chosen < Index.Count ? Index[chosen] : Index[at];
        }
    }
}
