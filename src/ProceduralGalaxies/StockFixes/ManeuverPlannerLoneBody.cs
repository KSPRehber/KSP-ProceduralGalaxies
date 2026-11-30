using System;
using System.Collections.Generic;
using HarmonyLib;
using KSP.UI.Screens;

namespace ProceduralGalaxies.StockFixes
{
    /// <summary>
    /// Stock's Maneuver Planner ("simple transfer") offers as targets the moons of the vessel's body, its parent unless
    /// that is a star, and its sibling planets (<c>TransferTypeSimple.ValidCelestialBodies</c>). Around a moonless planet
    /// that is its star's only child the list is empty, and <c>SetupCBNames</c> then reads <c>cbItems[0]</c> and throws
    /// <c>ArgumentOutOfRangeException</c>: on flight start, on every source-body change and on hovering the app button
    /// (seen in the first M1 run, whose test systems are exactly that). Generated systems with one planet will hit it too.
    /// <para>
    /// The prefix leaves stock alone whenever there is a target. With none, it gives the planner an empty target list and
    /// no target body, which the rest of <c>TransferTypeSimple</c> already checks for (<c>TargetBody != null</c>,
    /// <c>cbItems.Count</c>), instead of throwing. The one reader that does not check is <c>CalculationComplete</c>: a
    /// calculation already running when the vessel switches to such a planet would finish with no target, so
    /// <see cref="ManeuverPlannerLoneBodyResult"/> sends that case down stock's own "calculation failed" branch.
    /// </para>
    /// </summary>
    [HarmonyPatch(typeof(TransferTypeSimple), "SetupCBNames")]
    internal static class ManeuverPlannerLoneBody
    {
        private static Func<TransferTypeSimple, List<CelestialBody>> validCelestialBodies;

        /// <summary>Skips the patch (with a warning) if the private method it relies on is not there.</summary>
        private static bool Prepare()
        {
            if (validCelestialBodies != null) return true;
            var m = AccessTools.Method(typeof(TransferTypeSimple), "ValidCelestialBodies");
            if (m == null || m.ReturnType != typeof(List<CelestialBody>) || m.GetParameters().Length != 0)
            {
                Log.Warn("Maneuver planner guard not applied: TransferTypeSimple.ValidCelestialBodies() not found");
                return false;
            }
            validCelestialBodies = AccessTools.MethodDelegate<Func<TransferTypeSimple, List<CelestialBody>>>(m);
            return true;
        }

        private static bool Prefix(TransferTypeSimple __instance)
        {
            try
            {
                List<CelestialBody> valid = validCelestialBodies(__instance);
                if (valid != null && valid.Count > 0) return true;
                TransferDataSimple data = __instance.currentSelectedTransfer;
                if (data == null) return true;
                data.cbItems = new List<AppUIMemberDropdown.AppUIDropdownItem>();
                data.TargetBody = null;
                return false;
            }
            catch (Exception e)
            {
                Log.Warn("Maneuver planner guard failed, stock code runs: " + e.Message);
                return true;
            }
        }
    }

    /// <summary>
    /// Companion to <see cref="ManeuverPlannerLoneBody"/>: <c>TransferTypeSimple.CalculationComplete</c> dereferences
    /// <c>TargetBody</c> when the state is <c>complete</c>. With no target it is marked <c>failed</c> first, which makes
    /// stock clear the result, show its "calculation failed" help and set the state to complete itself.
    /// </summary>
    [HarmonyPatch(typeof(TransferTypeSimple), "CalculationComplete")]
    internal static class ManeuverPlannerLoneBodyResult
    {
        private static void Prefix(TransferTypeSimple __instance)
        {
            try
            {
                TransferDataSimple data = __instance.currentSelectedTransfer;
                if (data != null && data.TargetBody == null && data.CalculationState == TransferDataBase.ManeuverCalculationState.complete)
                    data.CalculationState = TransferDataBase.ManeuverCalculationState.failed;
            }
            catch (Exception e)
            {
                Log.Warn("Maneuver planner result guard failed, stock code runs: " + e.Message);
            }
        }
    }
}
