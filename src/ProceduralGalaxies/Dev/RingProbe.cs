using System;
using System.Collections.Generic;
using System.Globalization;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Pool;
using ProceduralGalaxies.UI;
using UnityEngine;

namespace ProceduralGalaxies.Dev
{
    /// <summary>
    /// Dev routes for rings (docs/p5-plan.md step 7), on the agent bridge:
    /// <list type="bullet">
    /// <item>GET /rings: every pool ring (slot, edges, style, shader, queues, whether it is drawn) and where the star is.</item>
    /// <item>POST /rings {afgQueue}: sets the atmosphere glow's render queue on ringed planets, to compare draw orders.</item>
    /// <item>POST /map-camera {body (bodyName), distanceRadii, headingDeg, pitchDeg}: points KSP's map camera (Tracking
    /// Station, or map view in flight) at a body. Heading and pitch are KSP's own camera angles; with <c>sunRelative</c>
    /// the heading counts from the direction of the body's star.</item>
    /// <item>POST /flight-camera {headingDeg, pitchDeg, distance}: the flight camera's angles (KSP's own) and distance.</item>
    /// <item>GET /orbits: KSP's map focus and, per shown pool body, its orbit line: opacity, the camera-to-orbit ratio
    /// against the line's visible range, whether stock counts the orbit as renderable, draw mode and icons.</item>
    /// <item>GET /scatter: per shown pool body, its rocks (step 8): asset, max-level quads tracked, objects and rocks
    /// live, quads waiting, build time; and the settings. POST /scatter {on, factor, shadows}: changes KSP's settings for
    /// this session and fires the settings-applied event, as the settings screen would. Per slot also the pebbles and
    /// the rock fields (looks B5 step 7: rocks drawn per class, cells, build and frame time, and their colliders: live,
    /// pooled, skipped for overlap, built this session, build time).</item>
    /// <item>POST /rocks {density, stockBoulders, colliders}: scales every rock-field density (0–10) for this session, or
    /// puts the stock boulders back beside the rock fields; rebuilds live slots at once. <c>colliders</c> (off, boulders,
    /// rocks) sets the Settings tab's "Rock collisions" for this session (not written to Settings.cfg).</item>
    /// <item>GET /glow: per shown pool body with lava glow (step 9): quads carrying the close-up overlay, the terrain fade
    /// KSP writes to it, the terrain's own fade, and the far overlay's state.</item>
    /// <item>POST /glow-spot {slot, lat, lon, radiusDeg, min}: the nearest point to (lat, lon) whose terrain glows at
    /// least <c>min</c>, searched on the slot's terrain field.</item>
    /// </list>
    /// </summary>
    internal static class RingProbe
    {
        public static object Dispatch(string method, string path, IDictionary<string, object> body)
        {
            switch (method + " " + path)
            {
                case "GET /rings": return Rings();
                case "POST /rings": return SetRings(body);
                case "POST /map-camera": return MapCamera(body);
                case "POST /flight-camera": return FlightCam(body);
                case "GET /orbits": return Orbits();
                case "GET /scatter": return Scatter();
                case "GET /star-look": return StarLook();
                case "POST /pebbles":
                    PGPebbleMod.DebugScale = (float)(body != null && body.TryGetValue("scale", out object sc) ? System.Convert.ToDouble(sc, System.Globalization.CultureInfo.InvariantCulture) : 1);
                    PGPebbleMod.DebugTint = body != null && body.TryGetValue("magenta", out object mg) && System.Convert.ToString(mg) == "true" ? new Vector4(1, 0, 1, 1) : (Vector4?)null;
                    return new Dictionary<string, object> { { "ok", true }, { "scale", PGPebbleMod.DebugScale }, { "magenta", PGPebbleMod.DebugTint != null } };
                case "POST /scatter": return SetScatter(body);
                case "POST /rocks": return SetRocks(body);
                case "GET /glow": return Glow();
                case "POST /noon-at": return NoonAt(body);
                case "GET /clouds": return Clouds();
                case "POST /glow-spot": return GlowSpot(body);
                default: return null;
            }
        }

        private static object Rings()
        {
            var list = new List<object>();
            foreach (PoolSlot slot in PoolRegistry.Slots)
            {
                PGRing r = PlanetRings.Of(slot);
                if (r == null) continue;
                CelestialBody b = slot.Body;
                var look = r.Look;
                AtmosphereFromGround afg = b.afg;
                Renderer afgR = afg != null ? afg.GetComponent<Renderer>() : null;
                CelestialBody star = b;
                for (int i = 0; star != null && !star.isStar && i < 8; i++) star = star.referenceBody;
                Vector3d toStar = star != null ? (star.position - b.position).normalized : Vector3d.zero;
                Vector3d axis = b.transform.up;
                list.Add(new Dictionary<string, object>
                {
                    { "slot", slot.Definition.InternalName },
                    { "body", b.bodyDisplayName },
                    { "innerKm", look != null ? look.InnerRadiusM / 1000 : (object)null },
                    { "outerKm", look != null ? look.OuterRadiusM / 1000 : (object)null },
                    { "radiusKm", b.Radius / 1000 },
                    { "style", look?.Style.ToString() },
                    { "opacity", look?.Opacity },
                    { "ourShader", r.UsesOurShader },
                    { "shader", r.Material != null ? r.Material.shader.name : null },
                    { "queue", r.Material != null ? r.Material.renderQueue : -1 },
                    { "afgQueue", afgR != null && afgR.sharedMaterial != null ? afgR.sharedMaterial.renderQueue : -1 },
                    { "drawn", r.gameObject.activeInHierarchy },
                    { "layer", r.gameObject.layer },
                    { "worldScale", r.transform.lossyScale.x },
                    // The star's elevation above the ring plane, degrees: KSP bodies have no axial tilt, so it stays small.
                    { "starElevationDeg", star != null ? 90 - Vector3d.Angle(axis, toStar) : (object)null },
                });
            }
            var d = new Dictionary<string, object>
            {
                { "ok", true }, { "rings", list }, { "scene", HighLogic.LoadedScene.ToString() }, { "closeUp", ScaledLooks.CloseUpStatus },
            };
            Vessel v = HighLogic.LoadedSceneIsFlight ? FlightGlobals.ActiveVessel : null;
            if (v != null && v.mainBody != null)
            {
                // The active vessel's height above its body's equatorial (ring) plane, and its distance from the centre.
                Vector3d rel = v.GetWorldPos3D() - v.mainBody.position;
                d["vesselBody"] = v.mainBody.bodyName;
                d["vesselPlaneHeightKm"] = Vector3d.Dot(rel, v.mainBody.transform.up) / 1000;
                d["vesselRadiusKm"] = rel.magnitude / 1000;
            }
            return d;
        }

        private static object SetRings(IDictionary<string, object> body)
        {
            string q = Str(body, "afgQueue");
            int changed = 0;
            if (q != null && int.TryParse(q, NumberStyles.Integer, CultureInfo.InvariantCulture, out int queue))
                foreach (PoolSlot slot in PoolRegistry.Slots)
                {
                    if (PlanetRings.Of(slot) == null || slot.Body?.afg == null) continue;
                    Renderer r = slot.Body.afg.GetComponent<Renderer>();
                    if (r == null || r.sharedMaterial == null) continue;
                    r.sharedMaterial.renderQueue = queue;
                    changed++;
                }
            var d = (Dictionary<string, object>)Rings();
            d["afgChanged"] = changed;
            return d;
        }

        private static object MapCamera(IDictionary<string, object> body)
        {
            PlanetariumCamera pc = PlanetariumCamera.fetch;
            if (pc == null) return Refuse("No map camera.");
            if (HighLogic.LoadedSceneIsFlight && !MapView.MapIsEnabled) return Refuse("Not in map view.");
            string name = Str(body, "body");
            if (name == null && Str(body, "distance") != null)
            {
                // Zoom only (scaled units), keeping the focus: as the player's wheel would.
                pc.SetDistance(Mathf.Clamp((float)Num(body, "distance", pc.Distance), pc.minDistance, pc.maxDistance));
                return new Dictionary<string, object> { { "ok", true }, { "target", pc.target != null ? pc.target.name : null }, { "distance", pc.Distance } };
            }
            CelestialBody b = null;
            foreach (CelestialBody c in FlightGlobals.Bodies) if (c.bodyName == name) { b = c; break; }
            if (b == null || b.MapObject == null) return Refuse("No body '" + name + "' on the map.");
            pc.SetTarget(b.MapObject);
            float distance = (float)(Num(body, "distanceRadii", 6) * b.Radius / ScaledSpace.ScaleFactor);
            pc.SetDistance(Mathf.Clamp(distance, pc.minDistance, pc.maxDistance));
            double hdg = Num(body, "headingDeg", 0) * Math.PI / 180;
            if (Str(body, "sunRelative") == "true")
            {
                // KSP's camera looks along (sin h cos p, −sin p, cos h cos p) after InverseRotAngle; heading 0 then looks
                // from the star toward the body (the lit face toward the camera at heading 180).
                CelestialBody star = b;
                for (int i = 0; star != null && !star.isStar && i < 8; i++) star = star.referenceBody;
                if (star != null)
                {
                    Vector3d d = (b.position - star.position).normalized;
                    hdg += Math.Atan2(d.x, d.z) - Planetarium.InverseRotAngle * Math.PI / 180;
                }
            }
            pc.camHdg = (float)hdg;
            pc.camPitch = Mathf.Clamp((float)(Num(body, "pitchDeg", 20) * Math.PI / 180), pc.minPitch, pc.maxPitch);
            return new Dictionary<string, object>
            {
                { "ok", true }, { "target", pc.target != null ? pc.target.name : null }, { "distance", pc.Distance },
                { "hdgDeg", pc.camHdg * 180 / Math.PI }, { "pitchDeg", pc.camPitch * 180 / Math.PI },
                { "minPitchDeg", pc.minPitch * 180 / Math.PI }, { "maxPitchDeg", pc.maxPitch * 180 / Math.PI },
            };
        }

        private static readonly System.Reflection.FieldInfo LineOpacity =
            typeof(OrbitRendererBase).GetField("lineOpacity", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

        private static object Orbits()
        {
            PlanetariumCamera pc = PlanetariumCamera.fetch;
            MapObject t = pc != null ? pc.target : null;
            CelestialBody tgt = t == null ? null : t.celestialBody != null ? t.celestialBody : t.orbit?.referenceBody;
            var list = new List<object>();
            foreach (PoolSlot slot in PoolRegistry.Slots)
            {
                if (slot.IsParked || slot.Body == null || slot.Body.orbitDriver == null) continue;
                OrbitRendererBase r = slot.Body.orbitDriver.Renderer;
                if (r == null) continue;
                Orbit o = slot.Body.orbit;
                double ratio = MapView.MapCamera != null && o != null ? MapView.MapCamera.Distance / (Math.Abs(o.semiMajorAxis) * ScaledSpace.InverseScaleFactor) : -1;
                list.Add(new Dictionary<string, object>
                {
                    { "slot", slot.Definition.InternalName },
                    { "parent", o?.referenceBody != null ? o.referenceBody.bodyName : null },
                    { "opacity", LineOpacity != null ? LineOpacity.GetValue(r) : null },
                    { "ratio", ratio },
                    { "lower", r.lowerCamVsSmaRatio },
                    { "upper", r.upperCamVsSmaRatio },
                    { "renderable", tgt != null && o != null ? r.IsRenderableOrbit(o, tgt) : (object)null },
                    { "focused", r.isFocused },
                    { "drawMode", r.drawMode.ToString() },
                    { "icons", r.drawIcons.ToString() },
                    { "lineActive", r.OrbitLine != null && r.OrbitLine.active },
                });
            }
            return new Dictionary<string, object>
            {
                { "ok", true }, { "target", t != null ? t.name : null }, { "targetBody", tgt != null ? tgt.bodyName : null },
                { "distance", pc != null ? pc.Distance : -1 }, { "maxDistance", pc != null ? pc.maxDistance : -1 }, { "orbits", list },
            };
        }

        private static object Scatter()
        {
            var list = new List<object>();
            foreach (PoolSlot slot in PoolRegistry.Slots)
            {
                if (slot.IsParked || slot.Body?.pqsController == null) continue;
                PGScatterMod m = slot.Body.pqsController.GetComponentInChildren<PGScatterMod>(true);
                if (m == null) continue;
                list.Add(new Dictionary<string, object>
                {
                    { "slot", slot.Definition.InternalName }, { "asset", m.AssetName }, { "style", m.Style?.Asset.ToString() },
                    { "density", m.Style?.Density }, { "quads", m.TrackedQuads }, { "pending", m.PendingQuads }, { "objects", m.LiveObjects },
                    { "rocks", m.LiveRocks }, { "quadsBuilt", m.QuadsBuilt }, { "rocksBuilt", m.RocksBuilt }, { "buildMs", m.BuildMs },
                    { "pqsActive", slot.Body.pqsController.isActive },
                    { "pebbles", Pebbles(slot) },
                    { "rockFields", RockFields(slot) },
                });
            }
            return new Dictionary<string, object>
            {
                { "ok", true }, { "on", GameSettings.PLANET_SCATTER }, { "factor", GameSettings.PLANET_SCATTER_FACTOR },
                { "shadows", GameSettings.CELESTIAL_BODIES_CAST_SHADOWS }, { "slots", list },
                { "rockDensity", PGRockMod.DebugDensity }, { "stockBoulders", !PGRockMod.ReplaceStockBoulders },
                { "rockColliders", RockColliders.Key(NavigatorSettings.RockCollisions) },
            };
        }

        /// <summary>Rock-field readouts of a slot (looks B5 step 7): rocks drawn per class, cells, build and frame time.</summary>
        private static object RockFields(PoolSlot slot)
        {
            PGRockMod r = slot.Body.pqsController.GetComponentInChildren<PGRockMod>(true);
            if (r == null) return null;
            return new Dictionary<string, object>
            {
                { "cobbles", r.Drawn[0] }, { "rocks", r.Drawn[1] }, { "boulders", r.Drawn[2] },
                { "drawn", r.Drawn[0] + r.Drawn[1] + r.Drawn[2] }, { "capped", r.Capped }, { "max", PGRockMod.MaxInstances },
                { "pastFade", r.Culled },
                { "batches", r.Batches }, { "cellsLive", r.CellsLive }, { "cellsBuilt", r.CellsBuilt }, { "rocksBuilt", r.RocksBuilt },
                { "quads", r.TrackedQuads }, { "biomeSamples", r.BiomeSamples }, { "buildMs", r.BuildMs }, { "frameMs", r.FrameMs },
                { "plainColour", r.UsingFallback }, { "rockFamily", r.RockFamily }, { "dustFamily", r.DustFamily },
                { "textures", r.TexturesReady }, { "inputs", Inputs(r.Inputs) },
                { "colliders", Colliders(r) },
            };
        }

        /// <summary>
        /// A slot's rock colliders: the level it last applied, live colliders, idle ones in the shared pool, rocks skipped
        /// because a vessel was in them (now, and this session), colliders made this session, main-thread ms spent on
        /// colliders (walks and making, this session and the last frame), unpacked vessels they are made around, and whether
        /// every collider the last walk asked for is made (false while filling in).
        /// </summary>
        private static object Colliders(PGRockMod r) => new Dictionary<string, object>
        {
            { "level", RockColliders.Key(r.ColliderLevel) }, { "minExposed", PGRockMod.MinExposedM }, { "live", r.CollidersLive }, { "max", PGRockMod.MaxColliders },
            { "pooled", PGRockMod.CollidersPooled }, { "skipped", r.CollidersSkipped }, { "skippedTotal", r.CollidersSkippedTotal }, { "built", r.CollidersBuilt },
            { "buildMs", r.ColliderBuildMs }, { "frameMs", r.ColliderFrameMs }, { "vessels", r.ColliderVessels },
            { "settled", r.CollidersIdle }, { "hulls", PGRockMod.HullsReady },
        };

        private static object Inputs(PGRockMod.InputStats st)
        {
            var d = new Dictionary<string, object> { { "cells", st.N }, { "nan", st.NaN } };
            for (int i = 0; i < PGRockMod.InputStats.Names.Length; i++)
                d[PGRockMod.InputStats.Names[i]] = st.N == 0 ? null : new[] { st.Min[i], st.Max[i] };
            return d;
        }

        /// <summary>
        /// POST /rocks {density, stockBoulders, colliders}: scales every rock-field density (dev, this session), or puts the
        /// stock boulders back beside the rock fields for comparison; live slots are rebuilt at once. <c>colliders</c>
        /// (off, boulders, rocks) sets the rock collisions for this session; the rock fields apply it on their next frame.
        /// </summary>
        private static object SetRocks(IDictionary<string, object> body)
        {
            if (Str(body, "minExposed") != null)
            {
                PGRockMod.MinExposedM = Mathf.Clamp((float)Num(body, "minExposed", RockColliders.MinExposedM), 0, 3);
                foreach (PoolSlot slot in PoolRegistry.Slots)
                    if (!slot.IsParked && slot.Body?.pqsController != null)
                        slot.Body.pqsController.GetComponentInChildren<PGRockMod>(true)?.RefreshColliders();
                if (Str(body, "colliders") == null && Str(body, "density") == null && Str(body, "stockBoulders") == null) return Scatter();
            }
            string colliders = Str(body, "colliders");
            if (colliders != null)
            {
                if (!RockColliders.TryParse(colliders, out RockColliderLevel level))
                    return new Dictionary<string, object> { { "ok", false }, { "error", "colliders: off, boulders or rocks" } };
                NavigatorSettings.SetRockCollisionsForSession(level);
                // Only the colliders change: the drawn rocks stay as they are unless density or stockBoulders came too.
                if (Str(body, "density") == null && Str(body, "stockBoulders") == null) return Scatter();
            }
            if (Str(body, "density") != null) PGRockMod.DebugDensity = Mathf.Clamp((float)Num(body, "density", 1), 0, 10);
            if (Str(body, "stockBoulders") != null) PGRockMod.ReplaceStockBoulders = Str(body, "stockBoulders") != "true";
            foreach (PoolSlot slot in PoolRegistry.Slots)
            {
                if (slot.IsParked || slot.Body?.pqsController == null) continue;
                PQS pqs = slot.Body.pqsController;
                PGTerrainMod t = pqs.GetComponentInChildren<PGTerrainMod>(true);
                PGRockMod r = pqs.GetComponentInChildren<PGRockMod>(true);
                PGScatterMod s = pqs.GetComponentInChildren<PGScatterMod>(true);
                if (t?.Field == null) continue;
                if (r != null) r.Reset();
                if (s != null) s.Configure(r != null && PGRockMod.Covers(t.Field) ? null : t.Field, slot.Definition.InternalName);
            }
            return Scatter();
        }

        /// <summary>The star slots' scaled renderers: shader and colour properties (corona tinting, 2026-12-05).</summary>
        private static object StarLook()
        {
            var list = new List<object>();
            foreach (PoolSlot slot in PoolRegistry.Slots)
            {
                if (slot.IsParked || slot.Body?.scaledBody == null || !slot.Definition.IsStar) continue;
                var parts = new List<object>();
                foreach (Renderer r in slot.Body.scaledBody.GetComponentsInChildren<Renderer>(true))
                {
                    Material m = r.sharedMaterial;
                    if (m == null) continue;
                    var props = new Dictionary<string, object>();
                    foreach (string p in new[] { "_TintColor", "_Color", "_EmitColor0", "_EmitColor1", "_RimColor", "_SunspotColor", "_MainColor" })
                        if (m.HasProperty(p)) { Color c = m.GetColor(p); props[p] = new[] { c.r, c.g, c.b, c.a }; }
                    parts.Add(new Dictionary<string, object>
                    {
                        { "go", r.gameObject.name }, { "renderer", r.GetType().Name }, { "enabled", r.enabled }, { "shader", m.shader != null ? m.shader.name : null },
                        { "texture", m.mainTexture != null ? m.mainTexture.name : null }, { "props", props },
                    });
                }
                list.Add(new Dictionary<string, object> { { "slot", slot.Definition.InternalName }, { "body", slot.Body.bodyDisplayName }, { "renderers", parts } });
            }
            return new Dictionary<string, object> { { "ok", true }, { "stars", list } };
        }

        /// <summary>Near-scatter readouts of a slot (looks B5 step 6).</summary>
        private static object Pebbles(PoolSlot slot)
        {
            PGPebbleMod p = slot.Body.pqsController.GetComponentInChildren<PGPebbleMod>(true);
            if (p == null) return null;
            return new Dictionary<string, object>
            {
                { "cellsLive", p.CellsLive }, { "clumpsDrawn", p.ClumpsDrawn }, { "cellsBuilt", p.CellsBuilt },
                { "clumpsBuilt", p.ClumpsBuilt }, { "buildMs", p.BuildMs },
                { "firstClump", new[] { p.FirstClumpWorld.x, p.FirstClumpWorld.y, p.FirstClumpWorld.z } },
                { "camera", new[] { p.CameraWorld.x, p.CameraWorld.y, p.CameraWorld.z } },
            };
        }

        private static object Glow()
        {
            var list = new List<object>();
            foreach (PoolSlot slot in PoolRegistry.Slots)
            {
                if (slot.IsParked || slot.Body == null) continue;
                PQS pqs = slot.Body.pqsController;
                PGGlowMod m = pqs != null ? pqs.GetComponentInChildren<PGGlowMod>(true) : null;
                GlowOverlay far = LavaGlowScaled.Of(slot);
                if ((m == null || m.Material == null) && far == null) continue;
                Material surf = pqs != null ? pqs.surfaceMaterial : null;
                list.Add(new Dictionary<string, object>
                {
                    { "slot", slot.Definition.InternalName }, { "quads", m != null ? m.Quads : 0 },
                    { "overlayFade", m?.Material != null && m.Material.HasProperty("_PlanetOpacity") ? m.Material.GetFloat("_PlanetOpacity") : (object)null },
                    { "terrainFade", surf != null && surf.HasProperty("_PlanetOpacity") ? surf.GetFloat("_PlanetOpacity") : (object)null },
                    { "pqsActive", pqs != null && pqs.isActive },
                    { "farShown", far != null && far.Shown }, { "farOpacity", far != null ? far.Opacity : (object)null },
                    // The point facing away from the star (midnight): where to land to see the glow at night.
                    { "midnightLat", Midnight(slot.Body, true) }, { "midnightLon", Midnight(slot.Body, false) },
                });
            }
            Vessel v = HighLogic.LoadedSceneIsFlight ? FlightGlobals.ActiveVessel : null;
            return new Dictionary<string, object>
            {
                { "ok", true }, { "slots", list }, { "altitude", v != null ? v.altitude : (object)null },
                { "body", v?.mainBody != null ? v.mainBody.bodyName : null },
            };
        }

        private static object GlowSpot(IDictionary<string, object> body)
        {
            PoolSlot slot = PoolRegistry.Get((int)Num(body, "slot", 1));
            PGTerrainMod t = slot?.Body?.pqsController != null ? slot.Body.pqsController.GetComponentInChildren<PGTerrainMod>(true) : null;
            if (t?.Field == null) return Refuse("No terrain field on that slot.");
            double lat0 = Num(body, "lat", 0), lon0 = Num(body, "lon", 0), r = Num(body, "radiusDeg", 20), min = Num(body, "min", 0.5);
            double bestD = double.MaxValue, bestLat = 0, bestLon = 0;
            float bestG = 0;
            for (double dlat = -r; dlat <= r; dlat += 0.1)
                for (double dlon = -r; dlon <= r; dlon += 0.1)
                {
                    double la = (lat0 + dlat) * Math.PI / 180, lo = (lon0 + dlon) * Math.PI / 180;
                    double x = Math.Cos(la) * Math.Cos(lo), y = Math.Sin(la), z = Math.Cos(la) * Math.Sin(lo);
                    float g = t.Field.Sample(x, y, z).Glow;
                    double d = dlat * dlat + dlon * dlon * Math.Cos(la) * Math.Cos(la);
                    if (g >= min && d < bestD) { bestD = d; bestLat = lat0 + dlat; bestLon = lon0 + dlon; bestG = g; }
                }
            if (bestD == double.MaxValue) return Refuse("Nothing glows that much within " + r + "°.");
            return new Dictionary<string, object> { { "ok", true }, { "lat", bestLat }, { "lon", bestLon }, { "glow", bestG }, { "offDeg", Math.Sqrt(bestD) } };
        }

        /// <summary>The mod's own cloud layers (looks phase B4) on live slots.</summary>
        private static object Clouds()
        {
            var list = new List<object>();
            foreach (PoolSlot slot in PoolRegistry.Slots)
            {
                if (slot.IsParked || slot.Body == null) continue;
                CloudOverlay c = CloudLayerScaled.Of(slot);
                if (c == null) continue;
                list.Add(new Dictionary<string, object>
                {
                    { "slot", slot.Definition.InternalName }, { "kind", c.Look.Kind.ToString() }, { "coverage", c.Look.Coverage },
                    { "altitude", c.Look.AltitudeM }, { "opacity", c.Look.Opacity }, { "shown", c.Shown }, { "fade", c.Opacity },
                });
            }
            var eve = new Dictionary<string, object>
            {
                { "present", Compat.EveClouds.Present }, { "active", Compat.EveClouds.Active }, { "volumetricBuild", Compat.EveClouds.VolumetricBuild },
                { "layers", Compat.EveClouds.LayerCount }, { "setupMs", Compat.EveClouds.LastSetupMs }, { "failure", Compat.EveClouds.Failure },
            };
            var scatterer = new Dictionary<string, object>
            {
                { "present", Compat.ScattererAtmo.Present }, { "active", Compat.ScattererAtmo.Active }, { "atmos", Compat.ScattererAtmo.AtmoCount },
                { "failure", Compat.ScattererAtmo.Failure },
            };
            return new Dictionary<string, object> { { "ok", true }, { "wanted", CloudLayerScaled.Wanted }, { "layers", list }, { "eve", eve }, { "scatterer", scatterer } };
        }

        /// <summary>
        /// Moves the clock forward so that longitude <c>lon</c> of slot <c>slot</c> comes to noon (in-game shots in daylight).
        /// One jump per call: bodies turn to the new time only on the next frame, so callers repeat until <c>offDeg</c>
        /// (measured before the jump) is small. Tracking Station or Space Center only: every orbit jumps with the clock.
        /// </summary>
        private static object NoonAt(IDictionary<string, object> body)
        {
            if (HighLogic.LoadedSceneIsFlight) return Refuse("Not in flight: the clock jump would move loaded vessels.");
            PoolSlot slot = PoolRegistry.Get((int)Num(body, "slot", 1));
            CelestialBody b = slot?.Body;
            if (b == null || slot.IsParked) return Refuse("No live body in that slot.");
            double target = Num(body, "lon", 0);
            // Solar day from the rotation and the year of the body (or of the planet it circles).
            CelestialBody planet = b;
            CelestialBody star = Stars.ActiveStar.StarOf(b);
            while (planet.referenceBody != null && planet.referenceBody != star && planet.referenceBody != planet) planet = planet.referenceBody;
            double year = planet.orbit != null ? planet.orbit.period : double.PositiveInfinity, rot = b.rotationPeriod;
            double day = rot > 0 && year > rot ? 1 / (1 / rot - 1 / year) : rot;
            double noon = Midnight(b, false) + 180;
            double ahead = ((noon - target) % 360 + 360) % 360; // the noon longitude moves west as the body turns
            double off = ahead > 180 ? 360 - ahead : ahead;
            bool jump = off >= 0.5 && day > 0 && !b.tidallyLocked;
            if (jump) Planetarium.SetUniversalTime(Planetarium.GetUniversalTime() + ahead / 360 * day);
            return new Dictionary<string, object>
            {
                { "ok", true }, { "offDeg", off }, { "jumpedS", jump ? ahead / 360 * day : 0 }, { "solarDayS", day },
                { "tidallyLocked", b.tidallyLocked }, { "noonLonBefore", noon },
            };
        }

        private static double Midnight(CelestialBody b, bool lat)
        {
            CelestialBody star = Stars.ActiveStar.StarOf(b);
            if (star == null || star == b) return 0;
            Vector3d away = b.position - (star.position - b.position).normalized * b.Radius;
            return lat ? b.GetLatitude(away) : b.GetLongitude(away);
        }

        private static object SetScatter(IDictionary<string, object> body)
        {
            if (Str(body, "on") != null) GameSettings.PLANET_SCATTER = Str(body, "on") == "true";
            if (Str(body, "factor") != null) GameSettings.PLANET_SCATTER_FACTOR = (float)Num(body, "factor", 1);
            if (Str(body, "shadows") != null) GameSettings.CELESTIAL_BODIES_CAST_SHADOWS = Str(body, "shadows") == "true";
            GameEvents.OnGameSettingsApplied.Fire();
            return Scatter();
        }

        private static object FlightCam(IDictionary<string, object> body)
        {
            FlightCamera fc = FlightCamera.fetch;
            if (fc == null || !HighLogic.LoadedSceneIsFlight) return Refuse("Not in flight.");
            if (Str(body, "headingDeg") != null) fc.camHdg = (float)(Num(body, "headingDeg", 0) * Math.PI / 180);
            if (Str(body, "pitchDeg") != null) fc.camPitch = (float)(Num(body, "pitchDeg", 0) * Math.PI / 180);
            if (Str(body, "distance") != null) fc.SetDistance((float)Num(body, "distance", 50));
            return new Dictionary<string, object>
            {
                { "ok", true }, { "hdgDeg", fc.camHdg * 180 / Math.PI }, { "pitchDeg", fc.camPitch * 180 / Math.PI }, { "distance", fc.Distance },
                { "mode", fc.mode.ToString() },
            };
        }

        private static string Str(IDictionary<string, object> body, string key) =>
            body != null && body.TryGetValue(key, out object v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : null;

        private static double Num(IDictionary<string, object> body, string key, double fallback) =>
            double.TryParse(Str(body, key), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : fallback;

        private static Dictionary<string, object> Refuse(string reason) => new Dictionary<string, object> { { "ok", false }, { "reason", reason } };
    }
}
