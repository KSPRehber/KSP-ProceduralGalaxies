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
                case "POST /centre/ui": return SetUi(body);
                case "GET /centre/flare": return Flare(null);
                case "POST /centre/flare": return Flare(body);
                case "POST /centre/behind": return Behind(body);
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
            GalaxyScenario sc = GalaxyScenario.Instance;
            string[] centre = sc != null && sc.IsInitialized ? panel.DevRowOf(GalacticCentre.Id(sc.Seed)) : null;
            var rows = new List<object>();
            foreach (string[] r in panel.DevRows(12)) rows.Add(new Dictionary<string, object> { { "name", r[0] }, { "sub", r[1] }, { "id", r[2] } });
            return new Dictionary<string, object>
            {
                { "ok", true }, { "open", nav.IsOpen }, { "focus", panel.DevFocus.ToString() }, { "selected", panel.DevSelected?.ToString() }, { "rows", rows },
                { "destination", Navigation.Destination?.ToString() },
                { "centreRow", centre == null ? null : new Dictionary<string, object> { { "index", centre[0] }, { "name", centre[1] }, { "sub", centre[2] }, { "of", centre[3] } } },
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
            // offsetDeg: the camera's line turned that far off the target, so the target sits off the screen's centre (the
            // vessel would hide it there).
            double offset = Num(body, "offsetDeg", 0) * Math.PI / 180;
            if (offset != 0) dir = Turn(dir, Perpendicular(dir), offset);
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

        private static double Num(IDictionary<string, object> body, string key, double fallback) =>
            body != null && body.TryGetValue(key, out object o) && o != null &&
            double.TryParse(o.ToString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double x) ? x : fallback;

        private static string Str(IDictionary<string, object> body, string key) =>
            body != null && body.TryGetValue(key, out object o) && o != null ? o.ToString() : null;

        /// <summary>A unit vector perpendicular to <paramref name="d"/>, as level as possible (the turn is then mostly sideways).</summary>
        private static Vector3d Perpendicular(Vector3d d) => Vector3d.Cross(d, Math.Abs(d.y) < 0.9 ? Vector3d.up : Vector3d.right).normalized;

        /// <summary><paramref name="d"/> turned by <paramref name="angle"/> about the unit axis <paramref name="axis"/> (Rodrigues).</summary>
        private static Vector3d Turn(Vector3d d, Vector3d axis, double angle) =>
            (d * Math.Cos(angle) + Vector3d.Cross(axis, d) * Math.Sin(angle) + axis * Vector3d.Dot(axis, d) * (1 - Math.Cos(angle))).normalized;

        /// <summary>{hidden: true|false}: the game's UI hidden or shown, as F2 does (for pictures).</summary>
        private static object SetUi(IDictionary<string, object> body)
        {
            bool hide = Str(body, "hidden") == "true";
            if (hide) GameEvents.onHideUI.Fire();
            else GameEvents.onShowUI.Fire();
            return new Dictionary<string, object> { { "ok", true }, { "hidden", hide } };
        }

        /// <summary>
        /// The light star's flare against the black holes (<see cref="BlackHoleFlare"/>): {enabled, followImage} switch it (dev,
        /// for before/after pictures); answers with its last reading and the flare as drawn.
        /// </summary>
        private static object Flare(IDictionary<string, object> body)
        {
            if (Str(body, "enabled") != null) BlackHoleFlare.Enabled = Str(body, "enabled") == "true";
            if (Str(body, "followImage") != null) BlackHoleFlare.FollowImage = Str(body, "followImage") == "true";
            SunFlare f = SunFlare.Instance;
            return new Dictionary<string, object>
            {
                { "ok", true }, { "enabled", BlackHoleFlare.Enabled }, { "followImage", BlackHoleFlare.FollowImage }, { "last", BlackHoleFlare.Last },
                { "sun", f != null && f.sun != null ? f.sun.bodyName : null }, { "flareEnabled", f != null && f.sunFlare != null && f.sunFlare.enabled },
                { "brightness", f != null && f.sunFlare != null ? (object)f.sunFlare.brightness : null },
                { "mapView", MapView.MapIsEnabled }, { "scene", HighLogic.LoadedScene.ToString() },
            };
        }

        /// <summary>
        /// Puts the eye on the far side of the black hole from S2, <c>distanceM</c> from the hole, with S2 <c>betaDeg</c> off the
        /// hole's centre as seen from there. mode "map" (Tracking Station or map view): KSP's map camera on the hole. mode
        /// "flight": answers the vessel's state there (position and a circular velocity, orbit frame) for POST
        /// /travel/probe/teleport {shape: state}; then POST /centre/look {target: bh, offsetDeg}.
        /// </summary>
        private static object Behind(IDictionary<string, object> body)
        {
            GalaxyScenario sc = GalaxyScenario.Instance;
            if (sc == null || !sc.IsInitialized) return Refuse("No galaxy in this save.");
            PoolSlot hs = PoolRegistry.FindShowing(GalacticCentre.Id(sc.Seed)), ss = PoolRegistry.FindShowing(GalacticCentre.S2Id(sc.Seed));
            CelestialBody hole = hs?.Body, star = ss?.Body;
            if (hole == null || star == null || star.orbit == null) return Refuse("The galactic centre is not loaded.");
            double dL = Num(body, "distanceM", 1e12), beta = Num(body, "betaDeg", 0) * Math.PI / 180;
            double now = Planetarium.GetUniversalTime();
            // The turn of the line of sight off the hole-to-S2 line that puts S2 beta off the hole: D sin(g - beta) = dL sin(beta).
            double D = star.orbit.getRelativePositionAtUT(now).magnitude;
            double gamma = beta + Math.Asin(Math.Max(-1, Math.Min(1, dL * Math.Sin(beta) / D)));
            var d = new Dictionary<string, object> { { "ok", true }, { "gammaDeg", gamma * 180 / Math.PI }, { "holeToStarM", D } };
            if (Str(body, "mode") == "flight")
            {
                Vector3d u = star.orbit.getRelativePositionAtUT(now).normalized;
                Vector3d axis = Perpendicular(u);
                Vector3d look = Turn(u, axis, gamma);
                Vector3d pos = look * -dL;
                Vector3d vel = Vector3d.Cross(axis, pos.normalized).normalized * Math.Sqrt(hole.gravParameter / dL);
                d["body"] = hole.bodyName;
                d["px"] = pos.x; d["py"] = pos.y; d["pz"] = pos.z;
                d["vx"] = vel.x; d["vy"] = vel.y; d["vz"] = vel.z;
                return d;
            }
            PlanetariumCamera pc = PlanetariumCamera.fetch;
            if (pc == null || hole.MapObject == null) return Refuse("No map camera.");
            Vector3d uw = (star.position - hole.position).normalized;
            Vector3d fwd = Turn(uw, Perpendicular(uw), gamma);
            pc.SetTarget(hole.MapObject);
            pc.SetDistance(Mathf.Clamp((float)(dL * ScaledSpace.InverseScaleFactor), pc.minDistance, pc.maxDistance));
            // KSP's map camera looks along (sin h cos p, -sin p, cos h cos p) after InverseRotAngle (as /map-camera's sunRelative).
            pc.camHdg = (float)(Math.Atan2(fwd.x, fwd.z) - Planetarium.InverseRotAngle * Math.PI / 180);
            pc.camPitch = Mathf.Clamp((float)Math.Asin(Math.Max(-1, Math.Min(1, -fwd.y))), pc.minPitch, pc.maxPitch);
            d["target"] = hole.bodyName;
            d["distanceScaled"] = pc.Distance;
            d["hdgDeg"] = pc.camHdg * 180 / Math.PI;
            d["pitchDeg"] = pc.camPitch * 180 / Math.PI;
            return d;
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
