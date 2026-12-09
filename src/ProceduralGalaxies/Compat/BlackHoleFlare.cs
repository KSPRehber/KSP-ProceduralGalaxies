using System;
using System.Collections.Generic;
using HarmonyLib;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Systems;
using ProceduralGalaxies.Pool;
using UnityEngine;

namespace ProceduralGalaxies.Compat
{
    /// <summary>
    /// KSP's lens flare against the black holes (deep-sky step 8; owner, 2026-12-09: "sunflare not affected here").
    /// <para>Stock hides the light star's flare (<c>SunFlare.LateUpdate</c>) in map view only when a ray from the camera hits a
    /// body whose scaled size is between 1 and 3 (so never a star-sized body), and outside map view through Unity's collider
    /// test, which sees a black hole's horizon (radius R), not the shadow Singularity draws about 2.6 R across. Singularity
    /// does nothing with the flare. So a star behind a black hole kept its flare on top of the shadow.</para>
    /// <para>After stock's LateUpdate, for each shown black hole between the camera and the light star:</para>
    /// <list type="bullet">
    /// <item>With Singularity's lensing drawn: the flare moves to the star's primary lensed image (point lens, theta+ = (beta +
    /// sqrt(beta^2 + 4 thetaE^2)) / 2, thetaE^2 = 2 R D_LS / (D_L D_S) with R the horizon) and its brightness scales with that
    /// image's magnification, capped at <see cref="MaxMagnification"/>; both fade out at the edge of the sphere Singularity
    /// lenses within. No ring of flares at alignment: one flare, at the primary image.</item>
    /// <item>The flare fades across the shadow's edge, the photon ring (2.6 R) with lensing and the black body (R) without, as
    /// seen from the camera, over <see cref="EdgeWidth"/> of the shadow's angular radius either side.</item>
    /// </list>
    /// Flight, map view and the Tracking Station alike: SunFlare's own camera point (<c>target</c>, the scaled-space camera) is
    /// the eye. The scene light is left alone: the vessel's sunlight is stock's ray test against the horizon.
    /// Main thread only; slots are registered by <see cref="ScaledLooks"/> with the star's look.
    /// </summary>
    [HarmonyPatch(typeof(SunFlare), "LateUpdate")]
    internal static class BlackHoleFlare
    {
        /// <summary>The shadow's radius in horizon radii: sqrt(27) GM/c^2 over 2 GM/c^2.</summary>
        internal const double ShadowRadii = 2.598076211353316;

        /// <summary>The fade spans this fraction of the shadow's angular radius on each side of its edge.</summary>
        internal const double EdgeWidth = 0.15;

        /// <summary>The flare is brightened by the lensed image's magnification up to this factor.</summary>
        internal const double MaxMagnification = 3;

        private static readonly HashSet<PoolSlot> holes = new HashSet<PoolSlot>();
        private static bool failed;

        /// <summary>Dev (before/after pictures): off leaves stock's flare as it was. Always true in play.</summary>
        internal static bool Enabled = true;

        /// <summary>Dev: off keeps the fade but not the move to the lensed image. Always true in play.</summary>
        internal static bool FollowImage = true;

        /// <summary>Dev: the last frame's reading for the black hole that changed the flare most (null when none did).</summary>
        internal static Dictionary<string, object> Last;

        /// <summary>A star's look was applied to <paramref name="slot"/>: tracked when it is a black hole.</summary>
        internal static void Set(PoolSlot slot, KspBodySpec spec)
        {
            if (slot == null) return;
            if (spec?.Star != null && spec.Star.Kind == StarKind.BlackHole) holes.Add(slot);
            else holes.Remove(slot);
        }

        /// <summary>The slot's look was restored (parked).</summary>
        internal static void Remove(PoolSlot slot)
        {
            if (slot != null) holes.Remove(slot);
        }

        [HarmonyPostfix]
        private static void Postfix(SunFlare __instance)
        {
            if (!Enabled || holes.Count == 0) { Last = null; return; }
            try
            {
                Apply(__instance);
            }
            catch (Exception e)
            {
                if (failed) return;
                failed = true;
                Log.Error("Black hole flare: " + e);
            }
        }

        private static void Apply(SunFlare f)
        {
            Last = null;
            if (f == null || f.sun == null || f.target == null || f.sunFlare == null) return;
            Vector3d eye = f.target.position;
            Vector3d toStar = ScaledSpace.LocalToScaledSpace(f.sun.position) - eye;
            double dS = toStar.magnitude;
            if (!(dS > 0)) return;
            Vector3d s = toStar / dS;
            double gain = 1;
            Vector3d image = s;
            double strongest = 0;
            foreach (PoolSlot slot in holes)
            {
                CelestialBody b = slot.Body;
                if (b == null || b == f.sun || b.scaledBody == null || !b.scaledBody.activeInHierarchy) continue;
                Vector3d holePos = ScaledSpace.LocalToScaledSpace(b.position);
                Vector3d toHole = holePos - eye;
                double dL = toHole.magnitude;
                if (!(dL > 0) || dL >= dS || Vector3d.Dot(toHole, s) <= 0) continue; // beyond the star, or behind the eye
                Vector3d h = toHole / dL;
                double r = b.Radius * ScaledSpace.InverseScaleFactor;
                bool lensed = SingularityBlackHoles.IsAttached(slot);
                double beta = AngleBetween(s, h);
                double shadow = Math.Asin(Math.Min(1, (lensed ? ShadowRadii : 1) * r / dL));
                double at = beta, magnification = 1, einstein = 0, weight = 0;
                if (lensed && FollowImage)
                {
                    double dLS = (ScaledSpace.LocalToScaledSpace(f.sun.position) - holePos).magnitude;
                    einstein = Math.Sqrt(2 * r * dLS / (dL * dS));
                    double u = beta / einstein, root = Math.Sqrt(u * u + 4);
                    double plus = einstein * (u + root) / 2;
                    double mu = u > 1e-9 ? (u * u + 2) / (2 * u * root) + 0.5 : double.PositiveInfinity;
                    // Singularity lenses within a sphere about the hole: out of it, no shift and no gain.
                    double sphere = SingularityBlackHoles.LensingRadiusScaled(slot);
                    double region = double.IsNaN(sphere) ? Math.PI / 2 : sphere >= dL ? Math.PI / 2 : Math.Asin(sphere / dL);
                    weight = 1 - SmoothStep(0.8 * region, region, plus);
                    at = beta + weight * (plus - beta);
                    magnification = 1 + weight * (Math.Min(mu, MaxMagnification) - 1);
                }
                double fade = SmoothStep(shadow * (1 - EdgeWidth), shadow * (1 + EdgeWidth), at);
                double change = Math.Abs(1 - fade * magnification) + Math.Abs(at - beta);
                if (change <= strongest) continue;
                strongest = change;
                gain = fade * magnification;
                image = Rotate(h, s, at);
                Last = new Dictionary<string, object>
                {
                    { "slot", slot.Definition.InternalName }, { "star", f.sun.bodyName }, { "lensed", lensed }, { "betaDeg", beta * Rad },
                    { "shadowDeg", shadow * Rad }, { "einsteinDeg", einstein * Rad }, { "imageDeg", at * Rad }, { "lensWeight", weight },
                    { "magnification", magnification }, { "fade", fade }, { "distanceToHoleScaled", dL }, { "distanceToStarScaled", dS },
                };
            }
            if (Last == null) return;
            float stock = f.sunFlare.brightness;
            f.sunFlare.brightness = (float)(stock * gain);
            // Stock points the flare object from the star toward the eye; Unity draws a directional flare at -forward.
            f.transform.forward = -image;
            Last["stockBrightness"] = stock;
            Last["brightness"] = f.sunFlare.brightness;
            Last["flareEnabled"] = f.sunFlare.enabled;
            Last["imageOffStarDeg"] = AngleBetween(image, s) * Rad;
        }

        private const double Rad = 180 / Math.PI;

        /// <summary>The angle between two unit vectors, accurate near 0 (atan2 of the cross and dot products).</summary>
        private static double AngleBetween(Vector3d a, Vector3d b) => Math.Atan2(Vector3d.Cross(a, b).magnitude, Vector3d.Dot(a, b));

        /// <summary>The unit vector at <paramref name="angle"/> from <paramref name="h"/>, on the side of <paramref name="s"/>.</summary>
        private static Vector3d Rotate(Vector3d h, Vector3d s, double angle)
        {
            Vector3d p = s - h * Vector3d.Dot(s, h);
            if (p.magnitude < 1e-12)
            {
                p = Vector3d.Cross(h, Math.Abs(h.y) < 0.9 ? Vector3d.up : Vector3d.right);
            }
            p = p.normalized;
            return (h * Math.Cos(angle) + p * Math.Sin(angle)).normalized;
        }

        private static double SmoothStep(double from, double to, double x)
        {
            if (!(to > from)) return x >= to ? 1 : 0;
            double t = Math.Max(0, Math.Min(1, (x - from) / (to - from)));
            return t * t * (3 - 2 * t);
        }
    }
}
