using System;
using HarmonyLib;
using KSP.UI.Screens;

namespace ProceduralGalaxies.TrackingStation
{
    /// <summary>
    /// Small patches on stock's Tracking Station (<c>SpaceTracking</c>, KSP 1.12.5) for a parked vessel selected in our list
    /// (docs/double-pool-plan.md step 4b). Stock's own selection stays the truth for live vessels: our list calls its
    /// <c>SetVessel</c>, so its Fly, Recover and Terminate act as before. Every patch does nothing unless our list exists
    /// and holds a parked selection; a patch whose method is not found is skipped with a warning (Prepare).
    /// <list type="bullet">
    /// <item><c>SetVessel</c> postfix: a live vessel selected anywhere (our list, a map icon) drops our parked selection; with
    /// one kept, Fly and Terminate are unlocked again (stock locks them when the selection is null).</item>
    /// <item><c>unlockUI</c> postfix: the same after stock re-enables its buttons (a dialog closed, a UI lock lifted).</item>
    /// <item>Fly, Terminate and Recover button prefixes: with a parked selection, our Fly (load its system, then stock's fly),
    /// our Terminate (stock's dialog wording, then the parked store), and nothing for Recover.</item>
    /// </list>
    /// </summary>
    [HarmonyPatch(typeof(SpaceTracking), nameof(SpaceTracking.SetVessel))]
    internal static class SpaceTracking_SetVessel
    {
        private static void Postfix(SpaceTracking __instance)
        {
            try
            {
                TrackingList.Instance?.OnStockSelection(__instance);
            }
            catch (Exception e)
            {
                Log.Error("Tracking Station: after SetVessel: " + e);
            }
        }
    }

    [HarmonyPatch(typeof(SpaceTracking), "unlockUI")]
    internal static class SpaceTracking_UnlockUI
    {
        private static bool Prepare() => Patches.Exists("unlockUI");

        private static void Postfix()
        {
            try
            {
                TrackingList.Instance?.ApplyParkedButtons();
            }
            catch (Exception e)
            {
                Log.Error("Tracking Station: after unlockUI: " + e);
            }
        }
    }

    [HarmonyPatch(typeof(SpaceTracking), "BtnOnClick_FlySelectedVessel")]
    internal static class SpaceTracking_Fly
    {
        private static bool Prepare() => Patches.Exists("BtnOnClick_FlySelectedVessel");

        // M1-VERIFY: stock's Fly button reaches this method through its onClick listener (SpaceTracking.Start adds it), so the
        // patched body runs for a click.
        private static bool Prefix()
        {
            TrackingList list = TrackingList.Instance;
            if (list == null || !list.HasParkedSelection) return true;
            try
            {
                list.FlyParked();
            }
            catch (Exception e)
            {
                Log.Error("Tracking Station: Fly on a parked vessel failed: " + e);
            }
            return false; // stock's would do nothing (no selected vessel)
        }
    }

    /// <summary>
    /// Stock's <c>FlyVessel</c> (its Fly button, a double-click on a map icon or a row) while a split load runs (double pool step
    /// 7): it would save and start flight in the middle of the load, so the vessel is flown once the load is done instead
    /// (<see cref="TrackingList.FlyWhenLoaded"/>). Our own Fly after a load calls it once the load has ended.
    /// </summary>
    [HarmonyPatch(typeof(SpaceTracking), "FlyVessel", new[] { typeof(Vessel) })]
    internal static class SpaceTracking_FlyVessel
    {
        private static bool Prepare()
        {
            if (AccessTools.Method(typeof(SpaceTracking), "FlyVessel", new[] { typeof(Vessel) }) != null) return true;
            Log.Warn("Tracking Station: SpaceTracking.FlyVessel(Vessel) not found; Fly during a split load is not held back.");
            return false;
        }

        // M1-VERIFY: stock's Fly button and the double-click on a map icon both reach FlyVessel(Vessel) (decompile, 1.12.5).
        private static bool Prefix(Vessel v)
        {
            if (!Swap.SplitLoad.Busy) return true;
            try
            {
                TrackingList list = TrackingList.Instance;
                if (list != null) list.FlyWhenLoaded(v);
                else Swap.SplitLoad.Refused("Fly");
            }
            catch (Exception e)
            {
                Log.Error("Tracking Station: Fly during a split load: " + e);
            }
            return false;
        }
    }

    [HarmonyPatch(typeof(SpaceTracking), "BtnOnClick_DeleteSelectedVessel")]
    internal static class SpaceTracking_Terminate
    {
        private static bool Prepare() => Patches.Exists("BtnOnClick_DeleteSelectedVessel");

        private static bool Prefix()
        {
            TrackingList list = TrackingList.Instance;
            if (list == null || !list.HasParkedSelection) return true;
            try
            {
                list.TerminateParked();
            }
            catch (Exception e)
            {
                Log.Error("Tracking Station: Terminate on a parked vessel failed: " + e);
            }
            return false; // stock's would throw on the null selection
        }
    }

    [HarmonyPatch(typeof(SpaceTracking), "BtnOnclick_RecoverSelectedVessel")]
    internal static class SpaceTracking_Recover
    {
        private static bool Prepare() => Patches.Exists("BtnOnclick_RecoverSelectedVessel");

        // Recover is locked for a parked vessel; a click that still arrives (the dev route, a mod) does nothing.
        private static bool Prefix() => TrackingList.Instance == null || !TrackingList.Instance.HasParkedSelection;
    }

    internal static class Patches
    {
        internal static bool Exists(string method)
        {
            if (AccessTools.Method(typeof(SpaceTracking), method) != null) return true;
            Log.Warn("Tracking Station: SpaceTracking." + method + " not found; that patch is not applied.");
            return false;
        }
    }
}
