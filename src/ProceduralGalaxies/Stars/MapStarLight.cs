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
                    return;
                }
                wasMap = true;
                PlanetariumCamera pc = PlanetariumCamera.fetch;
                MapObject t = pc != null ? pc.target : null;
                CelestialBody b = t == null ? null : t.celestialBody != null ? t.celestialBody : t.vessel != null ? t.vessel.mainBody : null;
                if (b == null || Sun.Instance == null) return;
                CelestialBody star = ActiveStar.StarOf(b);
                Current = star;
                if (star == null) return;
                // The flare's brightness and colour follow the map's star too. Keyed on the star's spec: every generated
                // system's star is the same slot body, so a system switch does not change Sun.sun.
                object flareKey = (object)ActiveStar.SpecOf(star) ?? star;
                if (!ReferenceEquals(flareKey, lastFlareKey))
                {
                    StarLight.ApplyFlare(star);
                    lastFlareKey = flareKey;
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

        private void OnDestroy() => Current = null;
    }
}
