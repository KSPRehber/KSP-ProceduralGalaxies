using System;
using HarmonyLib;
using ProceduralGalaxies.Pool;
using ProceduralGalaxies.Stars;
using UnityEngine;

namespace ProceduralGalaxies.StockFixes
{
    /// <summary>
    /// The map camera could not get close to a black hole after some loads (deep-sky plan, open problem B-2, 2026-12-08).
    /// <para><c>PlanetariumCamera</c> keeps its camera under a pivot that it parents to the target's map transform, which for
    /// a body is its scaled body. Unity keeps the pivot's world scale through the re-parenting, so in stock it is always 1
    /// and the camera's local distance is its distance in scaled space. A re-skin changes a star slot's scaled-body scale
    /// by the ratio of the radii (<c>BodyReskinner.ApplyScaled</c>) while the pivot may still hang under it: going from our
    /// 10 km black hole to L's star in the same slot multiplied the pivot's world scale by about 28 000. It keeps that scale
    /// through every later target, so the camera sat 28 000 times farther than asked (13 scaled units asked, 279 764 read
    /// in game), and the black hole was a dot.</para>
    /// <para>Before the camera moves each frame, the pivot's local scale is set back so its world scale is 1, as stock
    /// leaves it. Also, stock's floor of 10 scaled units (60 km) keeps the camera out at six radii of a 10 km black hole;
    /// while a black-hole pool star is the target the floor is three of its radii instead, and stock's floor comes back
    /// with any other target.</para>
    /// </summary>
    [HarmonyPatch(typeof(PlanetariumCamera), "LateUpdate")]
    internal static class MapPivotScale
    {
        private const float BlackHoleFloorRadii = 3f;
        private static float stockMinDistance = -1;
        private static bool failed;

        /// <summary>For the dev routes: how often the pivot's scale was put back.</summary>
        internal static int Corrections { get; private set; }

        private static void Prefix(PlanetariumCamera __instance)
        {
            if (failed || __instance == null) return;
            try
            {
                Transform pivot = __instance.GetPivot();
                if (pivot != null && pivot.parent != null)
                {
                    Vector3 world = pivot.lossyScale;
                    if (Mathf.Abs(world.x - 1f) > 1e-3f || Mathf.Abs(world.y - 1f) > 1e-3f || Mathf.Abs(world.z - 1f) > 1e-3f)
                    {
                        Vector3 p = pivot.parent.lossyScale;
                        // M1-VERIFY: the pivot's world scale is 1 in stock (it is created unscaled and only ever re-parented
                        // with its world scale kept), so putting it back changes nothing stock relies on.
                        if (p.x > 1e-12f && p.y > 1e-12f && p.z > 1e-12f)
                        {
                            if (Corrections++ < 20)
                                Log.Info("Map camera: its pivot under " + pivot.parent.name + " had world scale " + world.x.ToString("G4") +
                                         "; put back to 1 (a re-skin changed the parent's scale under it).");
                            pivot.localScale = new Vector3(1f / p.x, 1f / p.y, 1f / p.z);
                        }
                    }
                }
                Floor(__instance);
            }
            catch (Exception e)
            {
                failed = true;
                Log.Warn("Map camera scale guard switched off for this session: " + e.Message);
            }
        }

        /// <summary>The floor follows a new target at once, so a distance set in the same frame is clamped to the right one.</summary>
        [HarmonyPatch(typeof(PlanetariumCamera), nameof(PlanetariumCamera.SetTarget), typeof(MapObject))]
        private static class OnSetTarget
        {
            private static void Postfix(PlanetariumCamera __instance)
            {
                if (failed || __instance == null) return;
                try { Floor(__instance); }
                catch (Exception e)
                {
                    failed = true;
                    Log.Warn("Map camera scale guard switched off for this session: " + e.Message);
                }
            }
        }

        private static void Floor(PlanetariumCamera pc)
        {
            CelestialBody body = pc.target != null ? pc.target.celestialBody : null;
            bool blackHole = body != null && PoolRegistry.IsPoolBody(body) && ActiveStar.SpecOf(body)?.Kind == Core.Systems.StarKind.BlackHole;
            if (blackHole)
            {
                if (stockMinDistance < 0) stockMinDistance = pc.minDistance;
                float floor = (float)(BlackHoleFloorRadii * body.Radius * ScaledSpace.InverseScaleFactor);
                pc.minDistance = Mathf.Min(stockMinDistance, floor);
            }
            else if (stockMinDistance >= 0)
            {
                pc.minDistance = stockMinDistance;
                stockMinDistance = -1;
            }
        }
    }
}
