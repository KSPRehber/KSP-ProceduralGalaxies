using System;
using System.Reflection;
using CommNet;
using HarmonyLib;

namespace ProceduralGalaxies.StockFixes
{
    /// <summary>
    /// Stock bug (KSP 1.12.5): <c>CommNetVessel.OnDestroy</c> calls <c>GameEvents.onPlanetariumTargetChanged.Add</c> where it
    /// means <c>Remove</c>, and <c>OnStart</c> adds the same handler in the Tracking Station. So every destroyed vessel's
    /// CommNet module stays subscribed for the rest of the session, and through it the whole vessel (parts, ProtoVessel,
    /// snapshots) can never be collected. Stock destroys vessels rarely; parking destroys and recreates every vessel of a
    /// system on each swap, in the Tracking Station and in flight. Found 2026-12-05 with the leak census
    /// (<see cref="Diagnostics.LeakWatch"/>): every parked vessel stayed alive, about 10 MB of Mono heap per swap in a save
    /// with ten vessels per system (docs/looks-plan.md, "Open: Mono heap size").
    /// <para>
    /// The postfix runs after stock's <c>OnDestroy</c> and removes this module's handler; <c>EventData.Remove</c> takes one
    /// match per call, so it repeats for the Tracking Station subscription and the stray one. Harmless if another mod
    /// already fixed it: a Remove with no match does nothing. KSP Community Fixes fixes it too (its MemoryLeaks patch,
    /// 1.18.0+, a skipping prefix; Harmony still runs our postfix), and RealAntennas' override re-adds it through
    /// base.OnDestroy; research 27.
    /// </para>
    /// </summary>
    [HarmonyPatch(typeof(CommNetVessel), "OnDestroy")]
    internal static class CommNetVesselLeak
    {
        private static MethodInfo onMapFocusChange;

        /// <summary>Skips the patch (with a warning) if the handler it removes is not there.</summary>
        private static bool Prepare()
        {
            if (onMapFocusChange != null) return true;
            onMapFocusChange = AccessTools.Method(typeof(CommNetVessel), "OnMapFocusChange", new[] { typeof(MapObject) });
            if (onMapFocusChange == null)
            {
                Log.Warn("CommNet leak fix not applied: CommNetVessel.OnMapFocusChange(MapObject) not found");
                return false;
            }
            return true;
        }

        private static void Postfix(CommNetVessel __instance)
        {
            try
            {
                // Bound to the instance through its override, as stock's method-group conversion was.
                var handler = AccessTools.MethodDelegate<EventData<MapObject>.OnEvent>(onMapFocusChange, __instance);
                for (int i = 0; i < 3; i++) GameEvents.onPlanetariumTargetChanged.Remove(handler);
            }
            catch (Exception e)
            {
                Log.Warn("CommNet leak fix failed for one vessel: " + e.Message);
            }
        }
    }
}
