using System.Collections.Generic;
using HarmonyLib;

namespace ProceduralGalaxies.StockFixes
{
    /// <summary>
    /// PQS.StartSphere looks up the player's terrain-detail preset (minDistance and subdivision levels) by the PQS
    /// GameObject's name. Pool slots are clones renamed from their template ("Duna" to "PGSlot01"), so the lookup failed
    /// ("Cannot find preset 'High' for pqs 'PGSlot01'") and the slot kept the prefab's values instead of its template's
    /// preset. The prefix looks the template's name up instead. Not added to PresetList itself: GameSettings saves that
    /// list into settings.cfg.
    /// </summary>
    /// <para>The postfix also scales the subdivision levels with the slot's radius: a slot shown at twice its template's
    /// radius gets one more level, so the vertex spacing (and the collider detail) stays near the template's (~70 m on
    /// Duna; research 15 §7). Relative to the player's preset, so terrain-quality settings still apply.</para>
    [HarmonyPatch(typeof(PQSCache.PQSGlobalPresetList), nameof(PQSCache.PQSGlobalPresetList.GetPreset))]
    internal static class SlotTerrainPreset
    {
        /// <summary>Renamed pool-slot PQS name to the template PQS name it was cloned from (PoolInjector.CloneTemplate).</summary>
        internal static readonly Dictionary<string, string> TemplateByPqsName = new Dictionary<string, string>();

        private static void Prefix(ref string __0, out string __state)
        {
            __state = null;
            if (__0 != null && TemplateByPqsName.TryGetValue(__0, out string template))
            {
                __state = __0;
                __0 = template;
            }
        }

        private static void Postfix(string __state, ref PQSCache.PQSSpherePreset __result)
        {
            if (__state == null || __result == null) return;
            int shift = Pool.BodyReskinner.LevelShiftFor(__state);
            if (shift == 0) return;
            int max = System.Math.Max(3, System.Math.Min(12, __result.maxSubdivision + shift));
            int min = System.Math.Max(1, System.Math.Min(max - 1, __result.minSubdivision));
            __result = new PQSCache.PQSSpherePreset(__result.name, __result.minDistance, min, max);
        }
    }
}
