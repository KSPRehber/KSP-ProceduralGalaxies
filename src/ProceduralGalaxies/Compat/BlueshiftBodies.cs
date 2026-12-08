using System;
using System.Reflection;
using HarmonyLib;
using ProceduralGalaxies.Pool;
using UnityEngine;

namespace ProceduralGalaxies.Compat
{
    /// <summary>
    /// Blueshift (Angel-125, GPL-3; read for behaviour only, nothing copied) builds its star and planet lists from
    /// <c>FlightGlobals.Bodies</c> once per scene (<c>BlueshiftScenario.GetStars</c>/<c>GetPlanets</c>, <c>OnAwake</c>). It took
    /// the invisible root and hidden star slots for stars (flying plan step 0: <c>PGOrigin</c>, <c>PGSlot02</c>, <c>PGSlot40</c>,
    /// <c>PGSlot42</c>), each with its own "interstellar" edge. Two postfixes, applied only when Blueshift is loaded:
    /// <list type="bullet">
    /// <item><c>IsAStar(body)</c> is false for a non-travel body (<see cref="NonTravelBodies"/>), so it is never a star;</item>
    /// <item>its private <c>isOnBlackList(body)</c> is true for one, so it is never a planet either, and a ship orbiting the
    /// root out in the gap reads as interstellar (<c>GetSpatialLocation</c> falls back to the blacklist for a main body with
    /// no star edge), which is what Blueshift's own <c>celestialBlacklist</c> setting does for barycenters.</item>
    /// </list>
    /// Blueshift's lists are built at scene start; a system loaded in flight is seen after the next scene change (flying plan
    /// step 5). Any reflection failure logs once and leaves Blueshift alone.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    internal sealed class BlueshiftBodies : MonoBehaviour
    {
        internal static bool Present { get; private set; }
        internal static bool Patched { get; private set; }
        internal static string Failure { get; private set; }
        internal static Type ScenarioType { get; private set; }
        /// <summary>Dev switch (POST /hide/blueshift): off lets Blueshift see every body again from the next scene.</summary>
        internal static bool Enabled = true;

        private void Start()
        {
            try
            {
                foreach (AssemblyLoader.LoadedAssembly a in AssemblyLoader.loadedAssemblies)
                    if (a?.assembly != null && a.name == "Blueshift") ScenarioType = a.assembly.GetType("Blueshift.BlueshiftScenario");
                Present = ScenarioType != null;
                if (!Present) return;
                MethodInfo isStar = AccessTools.Method(ScenarioType, "IsAStar", new[] { typeof(CelestialBody) });
                MethodInfo blacklist = AccessTools.Method(ScenarioType, "isOnBlackList", new[] { typeof(CelestialBody) });
                if (isStar == null || blacklist == null || isStar.ReturnType != typeof(bool) || blacklist.ReturnType != typeof(bool))
                {
                    Failure = "Blueshift's IsAStar/isOnBlackList not found as expected; its star list is left as it is.";
                    Log.Warn("Blueshift: " + Failure);
                    return;
                }
                var h = new Harmony("ProceduralGalaxies.Compat.Blueshift");
                h.Patch(isStar, postfix: new HarmonyMethod(typeof(BlueshiftBodies), nameof(IsAStarPostfix)));
                h.Patch(blacklist, postfix: new HarmonyMethod(typeof(BlueshiftBodies), nameof(BlackListPostfix)));
                Patched = true;
                Log.Info("Blueshift: found; the root and unused pool slots are kept out of its star and planet lists.");
            }
            catch (Exception e)
            {
                Failure = e.Message;
                Log.Warn("Blueshift: filtering its body lists failed, left as it is: " + e);
            }
        }

        private static void IsAStarPostfix(CelestialBody body, ref bool __result)
        {
            if (Enabled && __result && NonTravelBodies.Is(body)) __result = false;
        }

        private static void BlackListPostfix(CelestialBody body, ref bool __result)
        {
            if (Enabled && !__result && NonTravelBodies.Is(body)) __result = true;
        }
    }
}
