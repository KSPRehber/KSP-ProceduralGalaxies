using System;
using UnityEngine;

namespace ProceduralGalaxies.Stars
{
    /// <summary>
    /// In the Tracking Station and in flight map view, KSP's scaled-space light comes from the star of the body the map is
    /// looking at (docs/p5-plan.md step 7). Stock points it from <c>Sun.sun</c>, which is Kerbol outside flight and the
    /// active vessel's star in flight (<see cref="ActiveStar"/>), so a materialized system seen on the map was lit from
    /// Kerbol's direction (or another system's star), and a ringed planet's lighting disagreed with its ring's shadow.
    /// Leaving map view in flight puts the active vessel's star back. Off when star physics is off (stock lighting).
    /// </summary>
    [KSPAddon(KSPAddon.Startup.AllGameScenes, false)]
    public sealed class MapStarLight : MonoBehaviour
    {
        private bool wasMap;
        private object lastFlareKey;

        /// <summary>The star the map's light comes from now, or null when the map does not set it.</summary>
        internal static CelestialBody Current { get; private set; }

        /// <summary>What the flare was last set for: the star spec's VBID, or the body's name for Kerbol (dev readout).</summary>
        internal static string FlareFor { get; private set; }

        private void Update()
        {
            try
            {
                bool map = HighLogic.LoadedScene == GameScenes.TRACKSTATION || (HighLogic.LoadedSceneIsFlight && MapView.MapIsEnabled);
                if (!map || !PhysicsFixes.PhysicsSettings.StarPhysics)
                {
                    if (wasMap && HighLogic.LoadedSceneIsFlight) ActiveStar.ApplyScene("map view closed");
                    wasMap = false;
                    lastFlareKey = null;
                    Current = null;
                    FlareFor = null;
                    return;
                }
                wasMap = true;
                PlanetariumCamera pc = PlanetariumCamera.fetch;
                MapObject t = pc != null ? pc.target : null;
                CelestialBody b = t == null ? null : t.celestialBody != null ? t.celestialBody : t.vessel != null ? t.vessel.mainBody : null;
                if (b == null || Sun.Instance == null) return;
                CelestialBody star = ActiveStar.LightOf(ActiveStar.StarOf(b)); // S2 for the galactic centre (deep-sky DS12)
                Current = star;
                if (star == null) return;
                // The flare's brightness and colour follow the map's star too. Keyed on the star's spec, found in the star's
                // own group: a group's star is one slot body whatever system it shows, so a re-skin changes the spec but not
                // Sun.sun; moving the focus to the other group's star changes both.
                Core.Ksp.KspBodySpec starSpec = ActiveStar.BodySpecOf(star);
                object flareKey = (object)starSpec?.Star ?? star;
                if (!ReferenceEquals(flareKey, lastFlareKey))
                {
                    StarLight.ApplyFlare(star);
                    lastFlareKey = flareKey;
                    FlareFor = starSpec != null ? starSpec.Id.ToString() : star.bodyName;
                }
                if (Sun.Instance.sun == star) return;
                Sun.Instance.sun = star;
                if (SunFlare.Instance != null) SunFlare.Instance.sun = star;
                Log.Info("Star: map light from " + star.bodyName + " (map target " + b.bodyName + ")");
            }
            catch (Exception e)
            {
                Log.Error("Star: map light failed: " + e.Message);
                enabled = false;
            }
        }

        private void OnDestroy()
        {
            Current = null;
            FlareFor = null;
        }
    }
}
