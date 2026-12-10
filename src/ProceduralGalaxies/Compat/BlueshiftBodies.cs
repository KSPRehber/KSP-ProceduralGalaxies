using System;
using System.Reflection;
using HarmonyLib;
using ProceduralGalaxies.Core.Orbits;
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

        /// <summary>Draws refused (<see cref="AnomalyOrbitProblem"/>) and spawns given up.</summary>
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
        /// which Blueshift takes as "no spawn this time". It also refuses an open orbit and one whose periapsis does not clear
        /// the host's atmosphere and terrain by 10 km (<see cref="HostClearance"/>; R36's regressions saw Blueshift draw an
        /// 89.5 km orbit about a 161 km moon, and stock destroyed the anomaly at the next load). Other anomalies about Kerbol's
        /// bodies and live generated ones are left alone. A failure to find the method logs once and leaves the spawner as it is.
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

        /// <summary>
        /// A host and orbit Blueshift may spawn an anomaly with: a travel body, and a finite, closed orbit whose periapsis
        /// clears the host's atmosphere and terrain (<see cref="HostClearance"/>).
        /// </summary>
        internal static bool GoodAnomalyOrbit(Orbit o) => AnomalyOrbitProblem(o, out _) == null;

        /// <summary>Draws refused for an open orbit, and for a periapsis under the host's atmosphere or terrain (dev readouts).</summary>
        internal static int RefusedOpen { get; private set; }
        internal static int RefusedLow { get; private set; }

        /// <summary>Why an anomaly's host or orbit is refused (for the log), or null when it is good.</summary>
        internal static string AnomalyOrbitProblem(Orbit o, out HostClearance.Problem clearance)
        {
            clearance = HostClearance.Problem.None;
            if (o == null || o.referenceBody == null) return "no host";
            CelestialBody b = o.referenceBody;
            if (NonTravelBodies.Is(b)) return "a parked pool slot or the root";
            if (DevGeneratedHostsOnly && Pool.PoolRegistry.Find(b) == null) return "not a live generated body (dev)";
            if (!Finite(o.inclination)) return "no finite orbit";
            double lowest = HostClearance.LowestPeriapsisM(b.Radius, b.atmosphere ? b.atmosphereDepth : 0, HighestTerrainM(b));
            clearance = HostClearance.Check(o.semiMajorAxis, o.eccentricity, lowest);
            switch (clearance)
            {
                case HostClearance.Problem.NotFinite: return "no finite orbit";
                case HostClearance.Problem.NotClosed: return "an open orbit (e " + o.eccentricity.ToString("G4", System.Globalization.CultureInfo.InvariantCulture) + ")";
                case HostClearance.Problem.BelowSurface:
                    return "periapsis " + (o.semiMajorAxis * (1 - o.eccentricity)).ToString("E3", System.Globalization.CultureInfo.InvariantCulture) +
                           " m, under " + lowest.ToString("E3", System.Globalization.CultureInfo.InvariantCulture) + " m";
                default: return null;
            }
        }

        /// <summary>The host's highest terrain above its radius: its sphere's, or a pool slot's terrain field's; 0 with none.</summary>
        private static double HighestTerrainM(CelestialBody b)
        {
            PQS pqs = b.pqsController;
            if (pqs == null) return 0;
            // M1-VERIFY (decompile 1.12.5, PQS.SetupMods): radiusMax = radius + the sum of its mods' GetVertexMaxHeight().
            double h = Finite(pqs.radiusMax) && Finite(pqs.radius) ? pqs.radiusMax - pqs.radius : 0;
            PGTerrainMod mod = pqs.GetComponentInChildren<PGTerrainMod>(true);
            if (mod != null && mod.Field != null) h = Math.Max(h, mod.Field.Spec.MaxHeightM);
            // A value left from another body (above the radius itself) would refuse every orbit: no terrain is that high.
            return h > 0 && h < b.Radius ? h : 0;
        }

        /// <summary>
        /// Dev routes only (<c>/fly5fix/anomalies</c>): also refuse hosts that are not live generated bodies, so Blueshift's own
        /// spawner puts an anomaly about one (the test checks such anomalies work). Never set in play.
        /// </summary>
        internal static bool DevGeneratedHostsOnly;

        private static bool Finite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);

        private static void CountRefusal(HostClearance.Problem c)
        {
            if (c == HostClearance.Problem.NotClosed) RefusedOpen++;
            else if (c == HostClearance.Problem.BelowSurface) RefusedLow++;
        }

        private static void AnomalyOrbitPostfix(object __instance, object[] __args, ref Orbit __result)
        {
            if (!Enabled || drawingAgain || __result == null) return;
            string why = AnomalyOrbitProblem(__result, out HostClearance.Problem clearance);
            if (why == null) return;
            CountRefusal(clearance);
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
                    if (AnomalyOrbitProblem(o, out HostClearance.Problem c) == null) found = o;
                    else CountRefusal(c);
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
            Log.Info("Blueshift: an anomaly's host " + first + " refused (" + why + "); " +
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
