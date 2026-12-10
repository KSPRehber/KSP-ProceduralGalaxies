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
    /// <item>its space anomalies' orbit draw refuses the root and parked slots as hosts (R24, <see cref="PatchAnomalyHosts"/>).</item>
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
                PatchAnomalyHosts(h);
            }
            catch (Exception e)
            {
                Failure = e.Message;
                Log.Warn("Blueshift: filtering its body lists failed, left as it is: " + e);
            }
        }

        // ------------------------------------------------------------------ R24: space anomalies

        /// <summary>Blueshift's <c>WBISpaceAnomaly.generateOrbit</c>, when found and patched (the dev route samples it).</summary>
        internal static MethodInfo AnomalyOrbit { get; private set; }
        internal static Type AnomalyType { get; private set; }
        internal static string AnomalyFailure { get; private set; }

        /// <summary>Hosts refused (a parked pool slot or the root picked, or an orbit that is not finite) and spawns given up.</summary>
        internal static int HostsRefused { get; private set; }
        internal static int SpawnsSkipped { get; private set; }
        internal static string LastRefused { get; private set; }

        /// <summary>How many times a refused pick is drawn again before the spawn is skipped.</summary>
        internal const int AnomalyRetries = 40;

        [ThreadStatic] private static bool drawingAgain;

        /// <summary>
        /// R24: Blueshift spawns its space anomalies (<c>SPACE_ANOMALY</c>, e.g. the "tetrahedon" with
        /// <c>spawnMode = randomOrbit</c>) about a body drawn from the whole of <c>FlightGlobals.Bodies</c>, pool slots
        /// included. About a parked slot the orbit is not finite, stock removes the vessel ("had a NaN Orbit and was
        /// removed"), and Blueshift spawns one again at its next check. Its <c>celestialBlacklist</c> setting would hide our
        /// stars from its zones too, so instead a postfix on its orbit draw (<c>WBISpaceAnomaly.generateOrbit</c>, read for
        /// behaviour only) refuses a parked slot or the root as host, and an orbit that is not finite: the draw runs again
        /// (Blueshift's own choice, up to <see cref="AnomalyRetries"/> times); if every draw is refused it returns no orbit,
        /// which Blueshift takes as "no spawn this time". Anomalies about Kerbol's bodies and live generated ones are left
        /// alone. A failure to find the method logs once and leaves the spawner as it is.
        /// </summary>
        private static void PatchAnomalyHosts(Harmony h)
        {
            try
            {
                foreach (AssemblyLoader.LoadedAssembly a in AssemblyLoader.loadedAssemblies)
                    if (a?.assembly != null && a.name == "Blueshift") AnomalyType = a.assembly.GetType("Blueshift.WBISpaceAnomaly");
                MethodInfo m = AnomalyType != null ? AccessTools.Method(AnomalyType, "generateOrbit", new[] { AnomalyType }) : null;
                if (m == null || m.ReturnType != typeof(Orbit))
                {
                    AnomalyFailure = "Blueshift's WBISpaceAnomaly.generateOrbit not found as expected; its anomalies may still spawn about parked pool slots.";
                    Log.Warn("Blueshift: " + AnomalyFailure);
                    return;
                }
                h.Patch(m, postfix: new HarmonyMethod(typeof(BlueshiftBodies), nameof(AnomalyOrbitPostfix)));
                AnomalyOrbit = m;
                Log.Info("Blueshift: its space anomalies are kept off the root and unused pool slots (R24).");
            }
            catch (Exception e)
            {
                AnomalyFailure = e.Message;
                Log.Warn("Blueshift: keeping its anomalies off pool slots failed, left as it is: " + e);
            }
        }

        /// <summary>A host and orbit Blueshift may spawn an anomaly with: a travel body and a finite orbit.</summary>
        internal static bool GoodAnomalyOrbit(Orbit o) =>
            o != null && o.referenceBody != null && !NonTravelBodies.Is(o.referenceBody) && Finite(o.semiMajorAxis) && Finite(o.eccentricity) && Finite(o.inclination) &&
            (!DevGeneratedHostsOnly || Pool.PoolRegistry.Find(o.referenceBody) != null);

        /// <summary>
        /// Dev routes only (<c>/fly5fix/anomalies</c>): also refuse hosts that are not live generated bodies, so Blueshift's own
        /// spawner puts an anomaly about one (the test checks such anomalies work). Never set in play.
        /// </summary>
        internal static bool DevGeneratedHostsOnly;

        private static bool Finite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);

        private static void AnomalyOrbitPostfix(object __instance, object[] __args, ref Orbit __result)
        {
            if (!Enabled || drawingAgain || __result == null || GoodAnomalyOrbit(__result)) return;
            string first = __result.referenceBody != null ? __result.referenceBody.bodyName : "no body";
            Orbit found = null;
            int draws = 0;
            try
            {
                drawingAgain = true;
                for (; draws < AnomalyRetries && found == null; draws++)
                {
                    Orbit o = (Orbit)AnomalyOrbit.Invoke(__instance, __args);
                    if (o == null) break;
                    if (GoodAnomalyOrbit(o)) found = o;
                }
            }
            catch (Exception e)
            {
                Log.Warn("Blueshift: drawing an anomaly's host again failed; that spawn is skipped: " + (e.InnerException ?? e).Message);
            }
            finally
            {
                drawingAgain = false;
            }
            HostsRefused++;
            LastRefused = first + " -> " + (found != null ? found.referenceBody.bodyName : "none") + " after " + draws + " draw(s)";
            if (found == null) SpawnsSkipped++;
            Log.Info("Blueshift: an anomaly's host " + first + " refused (a parked pool slot, the root or no finite orbit); " +
                     (found != null ? "drawn again: " + found.referenceBody.bodyName + "." : "no host found, this spawn is skipped."));
            __result = found;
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
