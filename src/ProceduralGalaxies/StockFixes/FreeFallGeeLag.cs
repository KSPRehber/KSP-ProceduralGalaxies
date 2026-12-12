using System;
using HarmonyLib;
using ProceduralGalaxies.Pool;

namespace ProceduralGalaxies.StockFixes
{
    /// <summary>
    /// Free fall near a compact mass reads as a huge g load (deep-sky plan, open problem B-1, 2026-12-08).
    /// <para><c>Vessel.UpdateAcceleration</c> keeps the last 20 frames of measured acceleration (Δv / Δt) and averages them,
    /// then subtracts one gravity vector: the one of the frame just integrated. Around a planet gravity turns slowly, so
    /// the 9.5-frame lag of the average does not matter. Around our 10 km black hole an orbit at 2 000 km takes 5.8 s:
    /// gravity turns about 1.2° per frame, and the average lags it by about 11°, so a ship in free fall reads about 20 % of
    /// gravity, 49 824 g (0.65 g at 50 000 km, where the orbit takes 12 minutes). <c>FlightGlobals.ClearToSave</c> refuses
    /// anything over 0.1 g ("under acceleration"), so the game cannot be saved there; the G meter shows it too.</para>
    /// <para>The fix keeps, beside stock's buffer, the per-frame perturbation stock already computes (that frame's measured
    /// acceleration minus that frame's gravity, <c>perturbation_immediate</c>) and averages those instead: each frame's
    /// acceleration is matched with its own gravity. Thrust, contact and drag stay in the average, so a ship under thrust
    /// still reads its thrust and still cannot save where stock would refuse. It applies only around pool bodies (stock's
    /// bodies keep stock's numbers) and only once the 20 frames are all from one uninterrupted run, as stock's own buffer
    /// would be.</para>
    /// <para>The samples live on the vessel, in its <see cref="PGFreeFallGee"/> module, and go with it (R42, 2026-12-12). They
    /// were in a <c>ConditionalWeakTable</c> keyed on the vessel, but Unity 2019.4's Mono runs the Boehm collector, which has
    /// no ephemerons: the table held its keys strongly and kept every vessel of the session alive with its parts and proto
    /// (2302 after a long session; 77 MB per re-skin trip).</para>
    /// </summary>
    [HarmonyPatch(typeof(Vessel), nameof(Vessel.UpdateAcceleration))]
    internal static class FreeFallGeeLag
    {
        private static readonly AccessTools.FieldRef<Vessel, int> Cursor = AccessTools.FieldRefAccess<Vessel, int>("accelSmoothingCursor");
        private static readonly AccessTools.FieldRef<Vessel, Vector3d[]> Buffer = AccessTools.FieldRefAccess<Vessel, Vector3d[]>("accelSmoothing");
        private static bool failed;

        /// <summary>For the dev routes: corrected readings since load.</summary>
        internal static int Applied { get; private set; }

        private static void Prefix(Vessel __instance, out int __state)
        {
            __state = -1;
            if (failed || __instance == null) return;
            try { __state = Cursor(__instance); }
            catch (Exception e) { Fail(e); }
        }

        private static void Postfix(Vessel __instance, int __state)
        {
            if (failed || __state < 0 || __instance == null) return;
            try
            {
                Vessel v = __instance;
                PGFreeFallGee s = SamplesOf(v);
                Vector3d[] stock = Buffer(v);
                int length = stock != null ? stock.Length : 0;
                if (length == 0) return;
                if (s.Values.Length != length) { s.Values = new Vector3d[length]; s.Count = 0; }
                // M1-VERIFY: stock writes accelSmoothing[cursor++] (wrapping) exactly when its smoothing branch runs for this
                // vessel (loaded, unpacked, no ignored frames, same body and frame), and perturbation_immediate is then that
                // frame's acceleration minus the gravity integrated over it (VesselPrecalculate assigns graviticAcceleration
                // after UpdateAcceleration). No write means the run was broken: start counting again.
                if (Cursor(v) == __state)
                {
                    s.Count = 0;
                    return;
                }
                s.Values[__state] = v.perturbation_immediate;
                if (s.Count < length) s.Count++;
                if (s.Count < length || !PoolRegistry.IsPoolBody(v.mainBody)) return;

                Vector3d sum = Vector3d.zero;
                for (int i = 0; i < length; i++) sum += s.Values[i];
                Vector3d perturbation = sum * (1.0 / length);
                double gee = perturbation.magnitude * (1.0 / PhysicsGlobals.GravitationalAcceleration);
                if (double.IsNaN(gee) || double.IsInfinity(gee)) return;
                v.perturbation = perturbation;
                v.geeForce = gee;
                if (v.state == Vessel.State.ACTIVE && v.ctrlState != null && v.ctrlState.mainThrottle > 0f)
                    v.specificAcceleration = gee * PhysicsGlobals.GravitationalAcceleration / v.ctrlState.mainThrottle;
                Applied++;
            }
            catch (Exception e) { Fail(e); }
        }

        /// <summary>
        /// <paramref name="v"/>'s module: a scan of its <c>vesselModules</c> list (managed, about 20 entries). KSP adds one of
        /// each module type to every vessel in <c>Vessel.Awake</c> (decompile 1.12.5: <c>VesselModuleManager.AddModulesToVessel</c>,
        /// every type found in the loaded assemblies); a vessel without one (its type switched off in
        /// <c>VesselModuleManager</c>) gets one on its GameObject, so the samples still die with the vessel.
        /// </summary>
        private static PGFreeFallGee SamplesOf(Vessel v)
        {
            PGFreeFallGee s = v.FindVesselModuleImplementing<PGFreeFallGee>();
            if (s != null) return s;
            s = v.GetComponent<PGFreeFallGee>();
            return s != null ? s : v.gameObject.AddComponent<PGFreeFallGee>();
        }

        private static void Fail(Exception e)
        {
            failed = true;
            Log.Warn("Free-fall g fix switched off for this session: " + e.Message);
        }
    }

    /// <summary>
    /// <see cref="FreeFallGeeLag"/>'s samples for one vessel: the last 20 frames' <c>perturbation_immediate</c>, indexed as
    /// stock's own buffer, and how many of them belong to the current uninterrupted run. A vessel module so they live
    /// exactly as long as the vessel. No KSP fields and no callbacks: in saves it is an empty node in VESSELMODULES, which
    /// stock skips once the mod is gone.
    /// </summary>
    internal sealed class PGFreeFallGee : VesselModule
    {
        internal Vector3d[] Values = new Vector3d[0];
        internal int Count;
    }
}
