using System;
using HarmonyLib;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.MapData;
using ProceduralGalaxies.Core.Systems;
using ProceduralGalaxies.PhysicsFixes;
using UnityEngine;

namespace ProceduralGalaxies.Stars
{
    /// <summary>
    /// Brightness and colour of the scene's light and flare for the active star (docs/m2-plan.md §2, research 11).
    /// <para>
    /// Stock never dims its light with distance: <c>Sun.LateUpdate</c> copies <c>scaledSunLight.intensity</c> into the
    /// local light every frame, and only the flare (<c>brightnessCurve</c> at <c>AU / d</c>) follows distance. So a foreign
    /// star sets <c>scaledSunLight</c>'s intensity from the flux at the vessel relative to Kerbin's, compressed and clamped
    /// (taste values below, open question in the plan), the light colour from the star's temperature, and the flare's
    /// <c>AU</c> scaled by √(L / L_Kerbol) so it looks as bright as that luminosity would at that distance.
    /// Kerbol's values are captured once and restored exactly when the scene star is Kerbol again.
    /// </para>
    /// </summary>
    internal static class StarLight
    {
        /// <summary>Light intensity scale = (flux here / flux at Kerbin)^exponent, clamped. Taste values; owner to tune.</summary>
        internal const double IntensityExponent = 0.25, MinScale = 0.3, MaxScale = 1.5;

        /// <summary>How far the light colour moves from white toward the star's colour (0 = white, 1 = full star colour).</summary>
        internal const float ColorTint = 0.5f;

        /// <summary>How far the lens flare moves from white toward the star's colour (taste; the light uses <see cref="ColorTint"/>).</summary>
        internal const float FlareTint = 0.85f;

        private static readonly AccessTools.FieldRef<Sun, Light> ScaledSunLight = AccessTools.FieldRefAccess<Sun, Light>("scaledSunLight");

        private static bool captured;
        private static float kerbolScaledIntensity;
        private static Color kerbolScaledColor, kerbolLocalColor, kerbolFlareColor;
        private static double kerbolSunAU, kerbolFlareAU;
        private static float kerbolFlareMultiplier = 1;

        /// <summary>Brown dwarfs barely shine in visible light: their flare at this share of Kerbol's (taste, 2026-12-05).</summary>
        internal const float BrownDwarfFlare = 0.2f;

        /// <summary>Last applied scale, for readouts.</summary>
        internal static double LastScale { get; private set; } = 1;

        private static void Capture()
        {
            if (captured || Sun.Instance == null || SunFlare.Instance == null) return;
            Light scaled = ScaledSunLight(Sun.Instance);
            if (scaled == null || Sun.Instance.sunLight == null) return;
            kerbolScaledIntensity = scaled.intensity;
            kerbolScaledColor = scaled.color;
            kerbolLocalColor = Sun.Instance.sunLight.color;
            kerbolSunAU = Sun.Instance.AU;
            kerbolFlareAU = SunFlare.Instance.AU;
            kerbolFlareColor = SunFlare.Instance.sunFlare != null ? SunFlare.Instance.sunFlare.color : Color.white;
            kerbolFlareMultiplier = SunFlare.Instance.brightnessMultiplier;
            captured = true;
            Log.Info("Star light: captured Kerbol's light (scaled intensity " + kerbolScaledIntensity + ", AU " + kerbolSunAU.ToString("G4") +
                     " / " + kerbolFlareAU.ToString("G4") + ")");
        }

        /// <summary>Sets light and flare for <paramref name="star"/> as seen from <paramref name="viewer"/> (the active vessel).</summary>
        internal static void Apply(CelestialBody star, Vessel viewer)
        {
            Capture();
            if (!captured) return;
            KspStarSpec spec = ActiveStar.IsKerbol(star) ? null : ActiveStar.SpecOf(star);
            double kerbolL = ActiveStar.StockLuminosity;
            if (spec == null || viewer == null || double.IsNaN(kerbolL) || kerbolL <= 0)
            {
                Restore();
                return;
            }

            CelestialBody home = Planetarium.fetch != null ? Planetarium.fetch.Home : null;
            double homeD = home != null && home.orbit != null ? home.orbit.semiMajorAxis : 0;
            double d = (viewer.GetWorldPos3D() - star.position).magnitude;
            double scale = 1;
            if (homeD > 0 && d > 0)
            {
                double ratio = (spec.LuminosityW / (d * d)) / (kerbolL / (homeD * homeD));
                scale = Math.Min(MaxScale, Math.Max(MinScale, Math.Pow(Math.Max(ratio, 1e-30), IntensityExponent)));
            }
            LastScale = scale;

            // The physical blackbody colour, not StarColor.For: that one styles brown dwarfs magenta for the map.
            SrgbColor c = StarColor.FromTemperature(spec.TemperatureK);
            float max = Mathf.Max(c.R, Mathf.Max(c.G, c.B), 1e-3f);
            Color tint = Color.Lerp(Color.white, new Color(c.R / max, c.G / max, c.B / max), ColorTint);

            Light scaled = ScaledSunLight(Sun.Instance);
            scaled.intensity = (float)(kerbolScaledIntensity * scale);
            scaled.color = tint;
            Sun.Instance.sunLight.color = tint;

            double auScale = Math.Sqrt(Math.Max(spec.LuminosityW, 1e-30) / kerbolL);
            Sun.Instance.AU = kerbolSunAU * auScale;
            SunFlare.Instance.AU = kerbolFlareAU * auScale;
            // The lens flare follows the star's colour more than the light does: at the light's tint its white core sat in the
            // middle of a red star (owner, 2026-12-05).
            if (SunFlare.Instance.sunFlare != null)
                SunFlare.Instance.sunFlare.color = Color.Lerp(Color.white, new Color(c.R / max, c.G / max, c.B / max), FlareTint);
            SunFlare.Instance.brightnessMultiplier = kerbolFlareMultiplier * FlareFactor(spec.Kind);
        }

        /// <summary>
        /// The flare's strength for a kind of star: dim for brown dwarfs, none for a black hole (deep-sky plan step 4: it gives
        /// no light; its 0 K temperature made a small red flare that showed where the black hole was).
        /// </summary>
        private static float FlareFactor(StarKind kind) =>
            kind == StarKind.BlackHole ? 0f : kind == StarKind.BrownDwarf ? BrownDwarfFlare : 1f;

        /// <summary>
        /// The lens flare alone for <paramref name="star"/>, for the Tracking Station and map view (where <see cref="Apply"/>
        /// does not run): its brightness from the star's luminosity and its colour from its temperature, as in flight; Kerbol's
        /// own values for Kerbol. Without it the map kept Kerbol's white flare at Kerbol's brightness on every star, a big
        /// white glow over a dim brown dwarf (owner, 2026-12-05).
        /// </summary>
        internal static void ApplyFlare(CelestialBody star)
        {
            Capture();
            if (!captured || SunFlare.Instance == null) return;
            KspStarSpec spec = star == null || ActiveStar.IsKerbol(star) ? null : ActiveStar.SpecOf(star);
            double kerbolL = ActiveStar.StockLuminosity;
            if (spec == null || double.IsNaN(kerbolL) || kerbolL <= 0)
            {
                SunFlare.Instance.AU = kerbolFlareAU;
                SunFlare.Instance.brightnessMultiplier = kerbolFlareMultiplier;
                if (SunFlare.Instance.sunFlare != null) SunFlare.Instance.sunFlare.color = kerbolFlareColor;
                return;
            }
            SrgbColor c = StarColor.FromTemperature(spec.TemperatureK);
            float max = Mathf.Max(c.R, Mathf.Max(c.G, c.B), 1e-3f);
            SunFlare.Instance.AU = kerbolFlareAU * Math.Sqrt(Math.Max(spec.LuminosityW, 1e-30) / kerbolL);
            SunFlare.Instance.brightnessMultiplier = kerbolFlareMultiplier * FlareFactor(spec.Kind);
            if (SunFlare.Instance.sunFlare != null)
                SunFlare.Instance.sunFlare.color = Color.Lerp(Color.white, new Color(c.R / max, c.G / max, c.B / max), FlareTint);
        }

        /// <summary>Puts Kerbol's captured values back.</summary>
        internal static void Restore()
        {
            if (!captured || Sun.Instance == null) return;
            Light scaled = ScaledSunLight(Sun.Instance);
            if (scaled != null)
            {
                scaled.intensity = kerbolScaledIntensity;
                scaled.color = kerbolScaledColor;
            }
            if (Sun.Instance.sunLight != null) Sun.Instance.sunLight.color = kerbolLocalColor;
            Sun.Instance.AU = kerbolSunAU;
            if (SunFlare.Instance != null)
            {
                SunFlare.Instance.AU = kerbolFlareAU;
                SunFlare.Instance.brightnessMultiplier = kerbolFlareMultiplier;
                if (SunFlare.Instance.sunFlare != null) SunFlare.Instance.sunFlare.color = kerbolFlareColor;
            }
            LastScale = 1;
        }
    }

    /// <summary>
    /// Sun.GetLocalTimeAtPosition (time of day: warp to next morning) reads <c>Planetarium.fetch.Sun</c>, not
    /// <c>Sun.sun</c>, so in a foreign system it measured the day against Kerbol. The body's own star stands in for the
    /// duration of this pure calculation; the finalizer always puts Kerbol back (it is the root of the body tree).
    /// The lat/lon overloads call this one.
    /// </summary>
    [HarmonyPatch(typeof(Sun), nameof(Sun.GetLocalTimeAtPosition), typeof(Vector3d), typeof(CelestialBody))]
    internal static class StarLight_LocalTime
    {
        private static void Prefix([HarmonyArgument(1)] CelestialBody body, out CelestialBody __state) => __state = RootSwap.Enter(body);

        private static void Finalizer(CelestialBody __state) => RootSwap.Exit(__state);
    }

    /// <summary>AtmosphereFromGround.UpdateAtmosphere computes the dawn glow from Kerbol's scaled position; use the planet's star.</summary>
    [HarmonyPatch(typeof(AtmosphereFromGround), nameof(AtmosphereFromGround.UpdateAtmosphere))]
    internal static class StarLight_AtmosphereGlow
    {
        private static void Prefix(AtmosphereFromGround __instance, out CelestialBody __state) => __state = RootSwap.Enter(__instance.planet);

        private static void Finalizer(CelestialBody __state) => RootSwap.Exit(__state);
    }

    /// <summary>Temporarily points <c>Planetarium.fetch.Sun</c> at a body's own star during a pure stock calculation.</summary>
    internal static class RootSwap
    {
        /// <summary>Returns the value to restore (Kerbol), or null when nothing was swapped.</summary>
        internal static CelestialBody Enter(CelestialBody body)
        {
            try
            {
                if (!PhysicsSettings.StarPhysics || body == null || Planetarium.fetch == null) return null;
                CelestialBody star = ActiveStar.StarOf(body);
                if (ActiveStar.IsKerbol(star)) return null;
                CelestialBody root = Planetarium.fetch.Sun;
                Planetarium.fetch.Sun = star;
                return root;
            }
            catch (Exception e)
            {
                Log.Warn("Star: root swap failed, stock behaviour kept: " + e.Message);
                return null;
            }
        }

        internal static void Exit(CelestialBody root)
        {
            if (root != null && Planetarium.fetch != null) Planetarium.fetch.Sun = root;
        }
    }
}
