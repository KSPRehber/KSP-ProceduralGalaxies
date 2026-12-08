using System;
using UnityEngine;

namespace ProceduralGalaxies.StockFixes
{
    /// <summary>
    /// Far-precision experiment E3 (2026-12-08, branch exp-far-precision; docs/research/29-full-scale-galaxy.md §6): anchors the
    /// active vessel's body chain at the start of a flight scene.
    /// <para>Stock re-anchors positions on the dominant body only when it changes: <c>OrbitPhysicsManager.checkReferenceFrame</c>
    /// calls <c>setDominantBody</c>, which sets <c>OrbitDriver.reverse</c> up the chain, so the body stays put and its parents
    /// are placed from it (<c>OrbitDriver.updateFromParameters</c>). At a scene start <c>OrbitPhysicsManager.Start</c> only
    /// copies <c>FlightGlobals.currentMainBody</c> into <c>dominantBody</c> (decompile), so when that already is the vessel's
    /// body nothing reverses, and every frame the body is placed from Kerbol: Kerbol's position (about the system's distance
    /// from Kerbol, after the floating origin moved to the vessel) plus the star's and the body's orbit positions. The sum is
    /// good to one double spacing at that distance (2 m at 1e16 m), and the rounding changes every frame.</para>
    /// <para>This addon calls stock's <c>OrbitPhysicsManager.SetDominantBody</c> for the active vessel's body on the first
    /// physics frames of the scene while the chain is not reversed, before vessels unpack. On only with the environment
    /// variable <c>PG_FAR_ANCHOR=1</c> (an experiment, so a sweep can run with and without it).</para>
    /// M1-VERIFY: SetDominantBody at a scene start, with every vessel still packed, changes no velocity (its frame change only
    /// touches unpacked physical objects).
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    internal sealed class FarAnchor : MonoBehaviour
    {
        internal static readonly bool Enabled = Environment.GetEnvironmentVariable("PG_FAR_ANCHOR") == "1";
        private int frames;

        private void Start()
        {
            if (!Enabled) enabled = false;
        }

        private void FixedUpdate()
        {
            if (++frames > 2000) { enabled = false; return; }
            try
            {
                if (!FlightGlobals.ready) return;
                Vessel v = FlightGlobals.ActiveVessel;
                CelestialBody body = v != null ? v.mainBody : null;
                if (body == null || body.orbitDriver == null) return; // Kerbol itself: nothing to reverse
                if (body.orbitDriver.reverse) return;
                OrbitPhysicsManager.SetDominantBody(body);
                Log.Info("Far anchor: frame " + frames + ": " + body.bodyName + "'s chain reversed (vessel packed " + v.packed + ", reverse now " +
                         body.orbitDriver.reverse + ")");
            }
            catch (Exception e)
            {
                Log.Warn("Far anchor failed: " + e.Message);
                enabled = false;
            }
        }
    }
}
