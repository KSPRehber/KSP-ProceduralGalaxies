using System;
using HarmonyLib;
using KSP.UI.Screens;

namespace ProceduralGalaxies.Swap
{
    /// <summary>
    /// What stock may not do while a split load runs (double pool step 7, <see cref="SplitLoad"/>), each refused with
    /// <see cref="SplitLoad.BusyMessage"/>. Every patch does nothing when no split load runs; a patch whose method is not found
    /// is skipped with a warning (Prepare), as the Tracking Station's patches are.
    /// <list type="bullet">
    /// <item>Quicksave (F5, Alt+F5, <c>QuickSaveLoad.QuickSave</c>) and quickload (F9 and its hold, Alt+F9's list): refused.
    /// Not locked through <c>InputLockManager</c>, which would swallow the key without a word.</item>
    /// <item><c>FlightGlobals.ClearToSave</c> says no (<c>ORBIT_EVENT_IMMINENT</c>, stock's least specific reason) and
    /// <c>GetNotClearToSaveStatusReason</c> gives our sentence. That covers the autosave (stock's coroutine tries again after
    /// its short interval), the pause menu's save-and-exit options, <c>SpaceTracking.GoToAndFocusVessel</c> and the vessel
    /// switcher's unloaded vessels.</item>
    /// <item>Leaving flight from the altimeter (Space Center, Recover) and switching to an unloaded vessel (map view's Switch
    /// To; it saves and reloads flight): refused with the message (stock would refuse the first two without a word).</item>
    /// <item>Any save that still gets written (a path none of the above covers) is counted and logged, not refused: the
    /// scenario holds the loading group empty and both systems' vessels parked, so the file is consistent
    /// (<see cref="SplitLoad.SavedDuring"/>).</item>
    /// </list>
    /// The pause menu (with Revert, Save, Load and the exits) is locked through <c>ControlTypes.PAUSE</c>, and the Tracking
    /// Station's buttons through <c>TRACKINGSTATION_UI</c> (its Fly waits: <c>TrackingStation.SpaceTracking_FlyVessel</c>).
    /// </summary>
    internal static class SplitLoadPatches
    {
        internal static bool Exists(Type type, string method, params Type[] args)
        {
            if ((args.Length == 0 ? AccessTools.Method(type, method) : AccessTools.Method(type, method, args)) != null) return true;
            Log.Warn("Split load: " + type.Name + "." + method + " not found; that lock is not applied.");
            return false;
        }
    }

    // M1-VERIFY: F5 and Alt+F5 reach quickSave(bool) and F9 (and its hold) quickLoad(string, string) in QuickSaveLoad.Update
    // (decompile, KSP 1.12.5); QuickSaveLoad lives in flight only.
    [HarmonyPatch(typeof(QuickSaveLoad), "quickSave", new[] { typeof(bool) })]
    internal static class SplitLoad_QuickSave
    {
        private static bool Prepare() => SplitLoadPatches.Exists(typeof(QuickSaveLoad), "quickSave", typeof(bool));

        private static bool Prefix()
        {
            if (!SplitLoad.Busy) return true;
            SplitLoad.Refused("quicksave");
            return false;
        }
    }

    [HarmonyPatch(typeof(QuickSaveLoad), "quickLoad", new[] { typeof(string), typeof(string) })]
    internal static class SplitLoad_QuickLoad
    {
        private static bool Prepare() => SplitLoadPatches.Exists(typeof(QuickSaveLoad), "quickLoad", typeof(string), typeof(string));

        private static bool Prefix()
        {
            if (!SplitLoad.Busy) return true;
            SplitLoad.Refused("quickload");
            return false;
        }
    }

    [HarmonyPatch(typeof(QuickSaveLoad), "SpawnQuickLoadDialog", new[] { typeof(bool), typeof(QuickSaveLoad.FinishedSaveLoadDialogCallback) })]
    internal static class SplitLoad_QuickLoadDialog
    {
        private static bool Prepare() =>
            SplitLoadPatches.Exists(typeof(QuickSaveLoad), "SpawnQuickLoadDialog", typeof(bool), typeof(QuickSaveLoad.FinishedSaveLoadDialogCallback));

        private static bool Prefix()
        {
            if (!SplitLoad.Busy) return true;
            SplitLoad.Refused("the load dialog");
            return false;
        }
    }

    // M1-VERIFY: FlightAutoSave's coroutine skips its save and tries again after AUTOSAVE_SHORT_INTERVAL for any status but CLEAR
    // (decompile: both branches continue), and no stock caller treats ORBIT_EVENT_IMMINENT specially (only TimeWarp sets it).
    [HarmonyPatch(typeof(FlightGlobals), nameof(FlightGlobals.ClearToSave), new[] { typeof(bool) })]
    internal static class SplitLoad_ClearToSave
    {
        private static void Postfix(ref ClearToSaveStatus __result)
        {
            if (SplitLoad.Busy && __result == ClearToSaveStatus.CLEAR) __result = ClearToSaveStatus.ORBIT_EVENT_IMMINENT;
        }
    }

    [HarmonyPatch(typeof(FlightGlobals), nameof(FlightGlobals.GetNotClearToSaveStatusReason))]
    internal static class SplitLoad_NotClearReason
    {
        private static void Postfix(ref string __result)
        {
            if (SplitLoad.Busy) __result = SplitLoad.BusyMessage;
        }
    }

    // Stock refuses these without a word when it is not clear to save (decompile: returnToSpaceCenter returns unless the status
    // is "on a ladder"); say why instead.
    [HarmonyPatch(typeof(AltimeterSliderButtons), "returnToSpaceCenter")]
    internal static class SplitLoad_ReturnToSpaceCenter
    {
        private static bool Prepare() => SplitLoadPatches.Exists(typeof(AltimeterSliderButtons), "returnToSpaceCenter");

        private static bool Prefix()
        {
            if (!SplitLoad.Busy) return true;
            SplitLoad.Refused("leaving flight");
            return false;
        }
    }

    [HarmonyPatch(typeof(AltimeterSliderButtons), "recoverVessel")]
    internal static class SplitLoad_RecoverVessel
    {
        private static bool Prepare() => SplitLoadPatches.Exists(typeof(AltimeterSliderButtons), "recoverVessel");

        private static bool Prefix()
        {
            if (!SplitLoad.Busy) return true;
            SplitLoad.Refused("recovering the vessel");
            return false;
        }
    }

    // M1-VERIFY: map view's Switch To and the vessel switcher reach FlightGlobals.setActiveVessel; for an unloaded vessel stock
    // saves persistent and reloads flight there (decompile), with force false. Switching to a loaded vessel stays allowed: it is
    // near the active one, so in the same slot group, and nothing is saved.
    [HarmonyPatch(typeof(FlightGlobals), "setActiveVessel", new[] { typeof(Vessel), typeof(bool), typeof(bool) })]
    internal static class SplitLoad_SetActiveVessel
    {
        private static bool Prepare() => SplitLoadPatches.Exists(typeof(FlightGlobals), "setActiveVessel", typeof(Vessel), typeof(bool), typeof(bool));

        private static bool Prefix(Vessel v, bool force, ref bool __result)
        {
            if (!SplitLoad.Busy || v == null || v.loaded || force) return true;
            SplitLoad.Refused("switching to '" + v.vesselName + "'");
            __result = false;
            return false;
        }
    }

    [HarmonyPatch(typeof(GamePersistence), nameof(GamePersistence.SaveGame), new[] { typeof(Game), typeof(string), typeof(string), typeof(SaveMode) })]
    internal static class SplitLoad_SaveGame
    {
        private static void Prefix(string saveFileName)
        {
            if (SplitLoad.Busy) SplitLoad.SavedDuring(saveFileName);
        }
    }
}
