#if PG_AGENT_BRIDGE
using System;
using System.Collections.Generic;
using ProceduralGalaxies.Compat;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Systems;
using ProceduralGalaxies.Pool;
using ProceduralGalaxies.Stars;
using UnityEngine;

namespace ProceduralGalaxies.Dev
{
    /// <summary>
    /// Dev routes for the galactic centre (docs/deep-sky-plan.md step 8), driven by <c>tools/ingame/dsstep8.py</c>:
    /// <list type="bullet">
    /// <item>GET /centre: the centre's VBIDs and which group shows it; the black hole's and S2's bodies as KSP has them (GM,
    /// radius, SOI, Hill sphere, S2's orbit and where it is now); the light (the body <see cref="ActiveStar.LightOf"/> picks,
    /// <c>Sun.sun</c>, the flare's, <c>FlightIntegrator.sunBody</c>, luminosity, the light's brightness scale, the angle
    /// between the scene light and the direction to S2 and to the black hole); the active vessel (orbit, speed, flux, solar
    /// panel output); the looks (Singularity attached, the non-Singularity disc); every vessel's orbit, to show the
    /// others are unaffected.</item>
    /// <item>POST /centre/soi-gate {star}: the FD20 check for loading <c>star</c> (default: the centre) now, without loading.</item>
    /// </list>
    /// </summary>
    internal static class CentreProbe
    {
        public static object Dispatch(string method, string path, IDictionary<string, object> body)
        {
            switch (method + " " + path)
            {
                case "GET /centre": return State();
                case "POST /centre/soi-gate": return Gate(body);
                case "POST /centre/look": return Look(body);
                case "GET /centre/navigator": return Navigator(null);
                case "POST /centre/navigator": return Navigator(body);
                default: return null;
            }
        }

        /// <summary>
        /// The navigator's Galaxy tab: {search: text, submit: true|false} types into its search field (and presses Enter); with no
        /// body, only reads. Answers with the tab's focus sector, selection and first list rows.
        /// </summary>
        private static object Navigator(IDictionary<string, object> body)
        {
            UI.NavigatorController nav = UI.NavigatorController.Current;
            if (nav == null) return Refuse("The navigator is not built.");
            UI.GalaxyPanel panel;
            if (body != null)
            {
                nav.SetOpen(true);
                panel = nav.ShowPanel<UI.GalaxyPanel>();
                string search = body.TryGetValue("search", out object s) && s != null ? s.ToString() : null;
                bool submit = body.TryGetValue("submit", out object sub) && sub != null && sub.ToString() == "true";
                if (search != null && panel != null) panel.DevSearch(search, submit);
            }
            else panel = nav.ShowPanel<UI.GalaxyPanel>();
            if (panel == null) return Refuse("No Galaxy tab.");
            var rows = new List<object>();
            foreach (string[] r in panel.DevRows(12)) rows.Add(new Dictionary<string, object> { { "name", r[0] }, { "sub", r[1] }, { "id", r[2] } });
            return new Dictionary<string, object>
            {
                { "ok", true }, { "open", nav.IsOpen }, { "focus", panel.DevFocus.ToString() }, { "selected", panel.DevSelected?.ToString() }, { "rows", rows },
                { "destination", Navigation.Destination?.ToString() },
            };
        }

        /// <summary>
        /// Flight: the camera behind the active vessel, looking past it toward the black hole (<c>target</c> bh, default) or S2
        /// (s2), <c>distance</c> metres from the vessel (default 30).
        /// </summary>
        private static object Look(IDictionary<string, object> body)
        {
            FlightCamera fc = FlightCamera.fetch;
            Vessel v = FlightGlobals.ActiveVessel;
            GalaxyScenario sc = GalaxyScenario.Instance;
            if (fc == null || v == null || !HighLogic.LoadedSceneIsFlight || sc == null) return Refuse("Only in flight, with an active vessel.");
            string target = body != null && body.TryGetValue("target", out object t) && t != null ? t.ToString() : "bh";
            Vbid id = target == "s2" ? GalacticCentre.S2Id(sc.Seed) : GalacticCentre.Id(sc.Seed);
            PoolSlot slot = PoolRegistry.FindShowing(id);
            CelestialBody b = slot?.Body;
            if (b == null) return Refuse("The galactic centre is not loaded.");
            double distance = body != null && body.TryGetValue("distance", out object dv) && dv != null &&
                              double.TryParse(dv.ToString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double dd) ? dd : 30;
            Vector3d dir = (b.position - v.GetWorldPos3D()).normalized;
            fc.SetDistance((float)distance);
            // M1-VERIFY: SetCamCoordsFromPosition sets heading and pitch so the camera sits at that world point, looking at the vessel.
            fc.SetCamCoordsFromPosition(v.transform.position - (Vector3)(dir * distance));
            Vector3d look = fc.transform.forward;
            return new Dictionary<string, object>
            {
                { "ok", true }, { "target", b.bodyName }, { "distance", fc.Distance }, { "hdgDeg", fc.camHdg * 180 / Math.PI },
                { "pitchDeg", fc.camPitch * 180 / Math.PI }, { "lookOffTargetDeg", Vector3d.Angle(look, dir) },
                { "targetDistanceM", (b.position - v.GetWorldPos3D()).magnitude },
            };
        }

        private static Dictionary<string, object> Refuse(string reason) => new Dictionary<string, object> { { "ok", false }, { "reason", reason } };

        private static Dictionary<string, object> State()
        {
            var d = new Dictionary<string, object> { { "ok", true }, { "scene", HighLogic.LoadedScene.ToString() } };
            GalaxyScenario sc = GalaxyScenario.Instance;
            if (sc == null || !sc.IsInitialized) { d["ok"] = false; d["error"] = "No galaxy in this save."; return d; }
            Vbid id = GalacticCentre.Id(sc.Seed), s2 = GalacticCentre.S2Id(sc.Seed);
            d["id"] = id.ToString();
            d["s2Id"] = s2.ToString();
            d["expected"] = new Dictionary<string, object>
            {
                { "soiM", GalacticCentre.SphereOfInfluenceM }, { "horizonRadiusM", GalacticCentre.HorizonRadiusM },
                { "proxySoiFor", PoolLayout.ProxySphereOfInfluenceFor(id) }, { "proxySoiDefault", PoolLayout.ProxySphereOfInfluenceM },
            };
            int group = -1;
            for (int g = 0; g < PoolRegistry.GroupCount; g++)
                if (id.Equals(sc.SystemIn(g))) group = g;
            d["group"] = group;
            PoolSlot bhSlot = group >= 0 ? PoolRegistry.FindShowing(id, group) : null;
            PoolSlot s2Slot = group >= 0 ? PoolRegistry.FindShowing(s2, group) : null;
            CelestialBody bh = bhSlot?.Body, star2 = s2Slot?.Body;
            d["blackHole"] = Body(bhSlot);
            d["s2"] = Body(s2Slot);
            if (bh != null && star2 != null)
            {
                d["s2DistanceM"] = (star2.position - bh.position).magnitude;
                d["s2FromOrbitDistanceM"] = star2.orbit != null ? star2.orbit.radius : double.NaN;
            }

            Vessel v = FlightGlobals.ActiveVessel;
            CelestialBody light = bh != null ? ActiveStar.LightOf(bh) : null;
            var l = new Dictionary<string, object>
            {
                { "lightOfBlackHole", light != null ? light.bodyName : null },
                { "sceneStar", HighLogic.LoadedSceneIsFlight && v != null ? ActiveStar.ForScene()?.bodyName : null },
                { "sceneLight", HighLogic.LoadedSceneIsFlight && v != null ? ActiveStar.LightOf(ActiveStar.ForScene())?.bodyName : null },
                { "sunSun", Sun.Instance != null && Sun.Instance.sun != null ? Sun.Instance.sun.bodyName : null },
                { "flareSun", SunFlare.Instance != null && SunFlare.Instance.sun != null ? SunFlare.Instance.sun.bodyName : null },
                { "integratorSunBody", FlightIntegrator.sunBody != null ? FlightIntegrator.sunBody.bodyName : null },
                { "luminosityStar", ActiveStar.LuminosityStar != null ? ActiveStar.LuminosityStar.bodyName : null },
                { "solarLuminosityW", PhysicsGlobals.Instance != null ? (object)PhysicsGlobals.SolarLuminosity : null },
                { "lightScale", StarLight.LastScale },
                { "mapLight", MapStarLight.Current != null ? MapStarLight.Current.bodyName : null },
            };
            // The scene light's direction against the directions to S2 and to the black hole, from the vessel (flight).
            if (v != null && Sun.Instance != null && Sun.Instance.sunLight != null)
            {
                Vector3d at = v.GetWorldPos3D();
                Vector3d toLight = -(Vector3d)Sun.Instance.sunLight.transform.forward;
                if (star2 != null) l["angleToS2Deg"] = Vector3d.Angle(toLight, (star2.position - at).normalized);
                if (bh != null) l["angleToBlackHoleDeg"] = Vector3d.Angle(toLight, (bh.position - at).normalized);
                if (star2 != null) l["vesselToS2M"] = (star2.position - at).magnitude;
                l["sunLightIntensity"] = Sun.Instance.sunLight.intensity;
            }
            d["light"] = l;

            if (v != null)
            {
                Orbit o = v.orbit;
                double ecPerSecond = 0;
                int panels = 0;
                foreach (Part p in v.parts)
                    foreach (PartModule m in p.Modules)
                        if (m is ModuleDeployableSolarPanel sp) { ecPerSecond += sp.flowRate; panels++; }
                d["vessel"] = new Dictionary<string, object>
                {
                    { "name", v.vesselName }, { "mainBody", v.mainBody != null ? v.mainBody.bodyName : null }, { "situation", v.situation.ToString() },
                    { "packed", v.packed }, { "loaded", v.loaded }, { "parts", v.parts.Count },
                    { "sma", o.semiMajorAxis }, { "ecc", o.eccentricity }, { "peR", o.PeR }, { "apR", o.ApR }, { "radius", o.radius },
                    { "speed", o.GetVel().magnitude }, { "srfSpeed", v.srfSpeed }, { "obtSpeed", v.obt_speed },
                    { "trueAnomalyDeg", o.trueAnomaly * 180 / Math.PI }, { "period", o.period }, { "timeToPe", o.timeToPe },
                    { "finite", !(double.IsNaN(o.semiMajorAxis) || double.IsNaN(o.eccentricity) || double.IsNaN(o.radius) || double.IsInfinity(o.radius)) },
                    { "solarFlux", v.solarFlux }, { "directSunlight", v.directSunlight }, { "panels", panels }, { "panelEcPerS", ecPerSecond },
                    { "geeForce", v.geeForce },
                };
            }

            d["looks"] = new Dictionary<string, object>
            {
                { "singularityPresent", SingularityBlackHoles.Present }, { "singularityActive", SingularityBlackHoles.Active },
                { "attached", SingularityBlackHoles.IsAttached(bhSlot) },
                { "disc", CentreDisc.Of(bhSlot) != null ? CentreDisc.Of(bhSlot).LookName : null },
                { "discShader", CentreDisc.Of(bhSlot) != null ? CentreDisc.Of(bhSlot).ShaderName : null },
                { "discShown", CentreDisc.Of(bhSlot) != null && CentreDisc.Of(bhSlot).Shown },
                { "photoLook", Rendering.SkySettings.PhotoLook },
            };

            var vessels = new List<object>();
            foreach (Vessel x in FlightGlobals.Vessels)
            {
                if (x == null || x.orbit == null) continue;
                vessels.Add(new Dictionary<string, object>
                {
                    { "name", x.vesselName }, { "id", x.id.ToString() }, { "mainBody", x.mainBody != null ? x.mainBody.bodyName : null },
                    { "situation", x.situation.ToString() }, { "sma", x.orbit.semiMajorAxis }, { "ecc", x.orbit.eccentricity },
                    { "inc", x.orbit.inclination }, { "lan", x.orbit.LAN }, { "epoch", x.orbit.epoch }, { "meanAnomalyAtEpoch", x.orbit.meanAnomalyAtEpoch },
                });
            }
            d["vessels"] = vessels;
            d["ut"] = Planetarium.GetUniversalTime();
            return d;
        }

        private static Dictionary<string, object> Body(PoolSlot slot)
        {
            CelestialBody b = slot?.Body;
            if (b == null) return null;
            var d = new Dictionary<string, object>
            {
                { "slot", slot.Definition.InternalName }, { "name", b.bodyName }, { "vbid", slot.CurrentId?.ToString() },
                { "gm", b.gravParameter }, { "mass", b.Mass }, { "radius", b.Radius }, { "soi", b.sphereOfInfluence }, { "hill", b.hillSphere },
                { "isStar", b.isStar }, { "referenceBody", b.referenceBody != null ? b.referenceBody.bodyName : null },
                { "atmosphere", b.atmosphere },
            };
            if (b.orbit != null)
            {
                Orbit o = b.orbit;
                d["orbit"] = new Dictionary<string, object>
                {
                    { "sma", o.semiMajorAxis }, { "ecc", o.eccentricity }, { "inc", o.inclination }, { "argPeDeg", o.argumentOfPeriapsis },
                    { "peR", o.PeR }, { "apR", o.ApR }, { "period", o.period }, { "radius", o.radius },
                    { "trueAnomalyDeg", o.trueAnomaly * 180 / Math.PI }, { "speed", o.orbitalSpeed },
                };
            }
            return d;
        }

        private static Dictionary<string, object> Gate(IDictionary<string, object> body)
        {
            GalaxyScenario sc = GalaxyScenario.Instance;
            if (sc == null || !sc.IsInitialized) return new Dictionary<string, object> { { "ok", false }, { "error", "No galaxy in this save." } };
            string s = body != null && body.TryGetValue("star", out object o) && o != null ? o.ToString() : null;
            Vbid star = s == null ? GalacticCentre.Id(sc.Seed) : Vbid.TryParse(s, out Vbid parsed) ? parsed : null;
            if (star == null) return new Dictionary<string, object> { { "ok", false }, { "error", "Not a VBID: " + s } };
            int group = Swap.SystemLoader.GroupFor(star, out string why);
            return new Dictionary<string, object>
            {
                { "ok", true }, { "star", star.ToString() }, { "group", group }, { "groupWhy", why },
                { "soiGate", group >= 0 ? Swap.SoiGate.WhyNot(sc, star, group) : null }, { "whyNot", Swap.SystemLoader.WhyNot(star) },
            };
        }
    }
}
#endif
