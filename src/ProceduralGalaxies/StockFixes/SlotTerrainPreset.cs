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
    [HarmonyPatch(typeof(PQSCache.PQSGlobalPresetList), nameof(PQSCache.PQSGlobalPresetList.GetPreset))]
    internal static class SlotTerrainPreset
    {
        /// <summary>Renamed pool-slot PQS name to the template PQS name it was cloned from (PoolInjector.CloneTemplate).</summary>
        internal static readonly Dictionary<string, string> TemplateByPqsName = new Dictionary<string, string>();

        private static void Prefix(ref string __0)
        {
            if (__0 != null && TemplateByPqsName.TryGetValue(__0, out string template)) __0 = template;
        }
    }
}
