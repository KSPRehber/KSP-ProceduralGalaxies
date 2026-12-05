using System;
using HarmonyLib;

namespace ProceduralGalaxies.StockFixes
{
    /// <summary>
    /// <c>Vessel.SetStaticPressureAndExternalTemp</c> (run once, from <c>Awake</c> and <c>Start</c>) reads the static pressure
    /// at the vessel's float transform position. When a flight scene starts in a generated system, the floating origin is
    /// about 1e13 m from Kerbol's system, where a float is only good to about a megametre, so an unloaded vessel in a 150 km
    /// Kerbin orbit can read as inside the atmosphere. <c>updateSituation</c> then calls it FLYING for the whole scene, and a
    /// save records it (found 2026-12-05 by P4 step 2's trips: three of nine Kerbin orbiters, every flight load in L).
    /// Stock's kill checks use the orbit's double altitude, so nothing is destroyed; but the situation, its change events
    /// (contracts, progress, other mods) and the Tracking Station's text are wrong.
    /// <para>
    /// The postfix recomputes the altitude of an unloaded vessel off the ground from its orbit, in doubles, and if that is
    /// above the atmosphere sets what stock would have set there: no pressure and space temperature. Inside the atmosphere
    /// stock's values stand.
    /// </para>
    /// </summary>
    [HarmonyPatch(typeof(Vessel), "SetStaticPressureAndExternalTemp")]
    internal static class FarVesselPressure
    {
        private static void Postfix(Vessel __instance)
        {
            try
            {
                Vessel v = __instance;
                // From Awake the vessel has no orbit driver yet (Vessel.orbit reads through it); the call from Start counts.
                if (v == null || v.orbitDriver == null || v.loaded || v.LandedOrSplashed || v.staticPressurekPa <= 0) return;
                Orbit o = v.orbitDriver.orbit;
                CelestialBody body = o?.referenceBody;
                if (body == null) return;
                double altitude = o.getRelativePositionAtUT(Planetarium.GetUniversalTime()).magnitude - body.Radius;
                if (double.IsNaN(altitude) || double.IsInfinity(altitude)) return;
                if (body.atmosphere && altitude <= body.atmosphereDepth) return;
                v.staticPressurekPa = 0;
                v.externalTemperature = v.atmosphericTemperature = PhysicsGlobals.SpaceTemperature;
            }
            catch (Exception e)
            {
                Log.Warn("Far vessel pressure fix failed for one vessel: " + e.Message);
            }
        }
    }
}
