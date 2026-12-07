using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace ProceduralGalaxies.StockFixes
{
    /// <summary>
    /// Re-seats a pool body's max-level terrain quads on the body before a landed vessel touches them (P3 step 7).
    /// <para>Stock parents max-level quads (the ones with colliders) to a shared <c>LocalSpace/PQStorage</c> object, not to
    /// the sphere. They follow the body only by translation (<c>PQS.FastUpdateQuadsPosition</c>) and, after a floating
    /// origin shift, by <c>CelestialBody.PreciseUpdateQuadPositions</c>; neither turns them. After a flight scene load
    /// the frame stays inertial for a few seconds, so the body turns in world space while its stored quads do not. On a
    /// generated moon turning at 29 m/s at the surface, the colliders under a reloaded landed vessel were off by more than
    /// they were wide, and the vessel fell through the ground once physics resumed (reproduced every time).</para>
    /// <para>The fix runs when the frame switches, and when a landed vessel goes off rails: stock's precise update puts
    /// every stored quad back at its place on the sphere, and its rotation is set to the sphere's (quads are built with an
    /// identity rotation under the sphere). Only pool bodies are touched.</para>
    /// </summary>
    internal static class StoredQuadResync
    {
        /// <summary>Dev switch, to compare with and without the fix in one session.</summary>
        internal static bool Enabled = true;

        internal static int Count { get; private set; }

        /// <summary>Stored quads closer than this to their place are left alone.</summary>
        private const double SettledOffsetM = 0.01;

        private static readonly MethodInfo Precise = AccessTools.Method(typeof(CelestialBody), "PreciseUpdateQuadPositions");
        private static readonly AccessTools.FieldRef<PQS, List<PQ>> Stored = AccessTools.FieldRefAccess<PQS, List<PQ>>("LocalSpacePQList");

        /// <summary>Re-seats the stored quads of <paramref name="body"/>; returns how many quads it moved. Main thread.</summary>
        internal static int Resync(CelestialBody body, string why)
        {
            // M1-VERIFY: stock bodies use the same storage (the Mun's surface turns at ~9 m/s); untested whether their
            // landers drift too, so stock behaviour is left unchanged.
            if (!Enabled || body == null || Pool.PoolRegistry.Find(body) == null) return 0;
            PQS pqs = body.pqsController;
            if (pqs == null || !pqs.isActive || Precise == null) return 0;
            List<PQ> quads = Stored(pqs);
            if (quads == null || quads.Count == 0) return 0;
            double worst = MaxError(pqs, quads);
            if (worst < SettledOffsetM) return 0; // already in place: stock calls GoOffRails every frame while it waits
            Precise.Invoke(body, null);
            Quaternion rotation = pqs.transform.rotation;
            int n = 0;
            foreach (PQ q in quads)
            {
                if (q == null) continue;
                q.transform.rotation = rotation;
                n++;
            }
            Physics.SyncTransforms();
            Count++;
            Log.Info("Terrain " + body.bodyName + ": " + n + " stored quads re-seated (" + why + "), worst offset was " + worst.ToString("F1") + " m");
            return n;
        }

        /// <summary>How far the stored quads of <paramref name="pqs"/> sit from their place on the sphere (dev checks).</summary>
        internal static double MaxError(PQS pqs)
        {
            List<PQ> quads = pqs != null ? Stored(pqs) : null;
            return quads == null ? -1 : MaxError(pqs, quads);
        }

        private static double MaxError(PQS pqs, List<PQ> quads)
        {
            double worst = 0;
            Transform sphere = pqs.transform;
            foreach (PQ q in quads)
            {
                if (q == null) continue;
                double d = ((Vector3d)q.transform.position - (Vector3d)sphere.TransformPoint(q.positionPlanet)).magnitude;
                float a = Quaternion.Angle(q.transform.rotation, sphere.rotation);
                // A turned quad's edge moves by about its half-width (a cube face is a quarter turn wide) times the angle.
                d += a * Mathf.Deg2Rad * (System.Math.PI / 4 * pqs.radius / (1 << q.subdivision));
                if (d > worst) worst = d;
            }
            return worst;
        }
    }

    [HarmonyPatch(typeof(OrbitPhysicsManager), "setRotatingFrame")]
    internal static class StoredQuadResyncOnFrameSwitch
    {
        private static void Postfix(OrbitPhysicsManager __instance, bool rotatingFrameState) =>
            StoredQuadResync.Resync(__instance.dominantBody, rotatingFrameState ? "frame now rotating" : "frame now inertial");
    }

    [HarmonyPatch(typeof(Vessel), nameof(Vessel.GoOffRails))]
    internal static class StoredQuadResyncOnUnpack
    {
        private static void Prefix(Vessel __instance)
        {
            if (__instance.LandedOrSplashed && __instance.packed) StoredQuadResync.Resync(__instance.mainBody, "landed vessel unpacking");
        }
    }
}
