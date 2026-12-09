#if PG_AGENT_BRIDGE
using System;
using System.Collections.Generic;
using System.Globalization;
using ProceduralGalaxies.Compat;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Pool;
using ProceduralGalaxies.Rendering;
using ProceduralGalaxies.Stars;
using UnityEngine;
using UnityEngine.Profiling;

namespace ProceduralGalaxies.Dev
{
    /// <summary>
    /// Deep-sky plan step 0 and 4 routes (docs/deep-sky-plan.md): black-hole stars and Singularity. Dev only.
    /// <list type="bullet">
    /// <item>GET /deepsky/blackholes: Singularity's state (<see cref="SingularityBlackHoles.Status"/>) and every shown star
    /// slot's look: kind, radius, the scaled mesh's state, its surface colours and its coronas' tint.</item>
    /// <item>POST /deepsky/blackholes/settings {lensing, discs}: the two sky settings; black holes are attached again with
    /// the new ones.</item>
    /// <item>POST /deepsky/blackholes/recapture: Singularity's sky copy is captured again on the next frame.</item>
    /// <item>GET /deepsky/memory: Mono, and every render texture and cubemap alive with an estimate of its size.</item>
    /// </list>
    /// </summary>
    internal static class DeepSkyProbe
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        internal static object Dispatch(string method, string path, IDictionary<string, object> body)
        {
            switch (method + " " + path)
            {
                case "GET /deepsky/blackholes": return BlackHoles();
                case "POST /deepsky/blackholes/settings":
                    if (Str(body, "lensing") != null) SkySettings.BlackHoleLensing = Str(body, "lensing") == "true";
                    if (Str(body, "discs") != null) SkySettings.AccretionDiscs = Str(body, "discs") == "true";
                    if (Str(body, "photoLook") != null) SkySettings.PhotoLook = Str(body, "photoLook") == "true";
                    if (Str(body, "autoCapture") != null) SingularityBlackHoles.AutoCapture = Str(body, "autoCapture") == "true";
                    if (Str(body, "captureGain") != null) SingularityBlackHoles.CaptureGain = (float)Num(body, "captureGain", 1);
                    if (Str(body, "discPath") != null) SingularityBlackHoles.DiscPathOverride = Str(body, "discPath") == "ours" ? null : Str(body, "discPath");
                    SingularityBlackHoles.ReattachAll();
                    return BlackHoles();
                case "POST /deepsky/blackholes/recapture":
                    SingularityBlackHoles.RequestCapture();
                    return new Dictionary<string, object> { { "ok", true } };
                case "GET /deepsky/memory": return Memory();
                case "POST /deepsky/blackholes/old-look": return OldLook(body);
                case "POST /deepsky/singularity-config": return SingularityConfig(body);
                case "GET /deepsky/camera": return CameraState();
                case "GET /deepsky/gee": return GeeState();
                default: return null;
            }
        }

        /// <summary>B-2: where KSP's map camera really is, against its target and the distance it was asked for.</summary>
        private static Dictionary<string, object> CameraState()
        {
            PlanetariumCamera pc = PlanetariumCamera.fetch;
            if (pc == null) return new Dictionary<string, object> { { "ok", false }, { "reason", "no map camera" } };
            Transform pivot = pc.GetPivot();
            MapObject t = pc.target;
            Transform tt = t != null ? t.transform : null;
            Camera cam = pc.GetComponent<Camera>();
            var chain = new List<object>();
            for (Transform x = pivot; x != null; x = x.parent)
                chain.Add(new Dictionary<string, object> { { "name", x.name }, { "localScale", V(x.localScale) }, { "lossyScale", V(x.lossyScale) }, { "localPos", V(x.localPosition) } });
            CelestialBody cb = t != null ? t.celestialBody : null;
            return new Dictionary<string, object>
            {
                { "ok", true }, { "scene", HighLogic.LoadedScene.ToString() }, { "mapView", MapView.MapIsEnabled },
                { "target", t != null ? t.name : null }, { "targetType", t != null ? t.type.ToString() : null },
                { "targetBody", cb != null ? cb.bodyName : null },
                { "targetScaledBody", cb != null && cb.scaledBody != null ? V(cb.scaledBody.transform.position) : null },
                { "targetTransform", tt != null ? V(tt.position) : null }, { "targetTransformName", tt != null ? tt.name : null },
                { "distance", pc.Distance }, { "minDistance", pc.minDistance }, { "maxDistance", pc.maxDistance },
                { "pivotCorrections", StockFixes.MapPivotScale.Corrections },
                { "camPos", V(pc.transform.position) }, { "camLocalPos", V(pc.transform.localPosition) },
                { "pivotPos", pivot != null ? V(pivot.position) : null }, { "pivotLocalPos", pivot != null ? V(pivot.localPosition) : null },
                { "camToPivot", pivot != null ? (pc.transform.position - pivot.position).magnitude : -1f },
                { "camToTarget", tt != null ? (pc.transform.position - tt.position).magnitude : -1f },
                { "pivotToTarget", tt != null && pivot != null ? (pivot.position - tt.position).magnitude : -1f },
                { "near", cam != null ? cam.nearClipPlane : -1f }, { "far", cam != null ? cam.farClipPlane : -1f },
                { "fov", cam != null ? cam.fieldOfView : -1f },
                { "pivotChain", chain },
            };
        }

        /// <summary>B-1: the active vessel's g readings and whether stock would save.</summary>
        private static Dictionary<string, object> GeeState()
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null) return new Dictionary<string, object> { { "ok", false }, { "reason", "no active vessel" } };
            return new Dictionary<string, object>
            {
                { "ok", true }, { "vessel", v.vesselName }, { "body", v.mainBody != null ? v.mainBody.bodyName : null },
                { "situation", v.situation.ToString() }, { "geeForce", v.geeForce }, { "geeForceImmediate", v.geeForce_immediate },
                { "gravity", v.graviticAcceleration.magnitude }, { "altitude", v.altitude }, { "speed", v.obt_speed },
                { "period", v.orbit != null ? v.orbit.period : -1 }, { "sma", v.orbit != null ? v.orbit.semiMajorAxis : -1 },
                { "ecc", v.orbit != null ? v.orbit.eccentricity : -1 },
                { "clearToSave", FlightGlobals.ClearToSave(logMsg: false).ToString() },
                { "fixApplied", StockFixes.FreeFallGeeLag.Applied },
            };
        }

        private static string V(Vector3 v) => v.x.ToString("G6", Inv) + "," + v.y.ToString("G6", Inv) + "," + v.z.ToString("G6", Inv);

        private static Dictionary<string, object> BlackHoles()
        {
            var stars = new List<object>();
            foreach (PoolSlot slot in PoolRegistry.Slots)
            {
                if (!slot.Definition.IsStar || slot.IsParked || slot.Body == null) continue;
                CelestialBody b = slot.Body;
                KspStarSpec spec = ActiveStar.SpecOf(b);
                GameObject scaled = b.scaledBody;
                MeshRenderer mr = scaled != null ? scaled.GetComponent<MeshRenderer>() : null;
                Material m = mr != null ? mr.sharedMaterial : null;
                var colours = new Dictionary<string, object>();
                if (m != null)
                    foreach (string p in new[] { "_EmitColor0", "_EmitColor1", "_RimColor", "_SunspotColor", "_Color" })
                        if (m.HasProperty(p)) colours[p] = C(m.GetColor(p));
                var coronas = new List<object>();
                if (scaled != null)
                    foreach (Renderer r in scaled.GetComponentsInChildren<Renderer>(true))
                    {
                        if (r.gameObject == scaled) continue;
                        MeshFilter f = r.GetComponent<MeshFilter>();
                        Color32[] vc = f != null && f.sharedMesh != null ? f.sharedMesh.colors32 : null;
                        coronas.Add(new Dictionary<string, object>
                        {
                            { "name", r.gameObject.name }, { "enabled", r.enabled && r.gameObject.activeInHierarchy },
                            { "vertexTint", vc != null && vc.Length > 0 ? vc[0].r + "," + vc[0].g + "," + vc[0].b : null },
                        });
                    }
                stars.Add(new Dictionary<string, object>
                {
                    { "slot", slot.Definition.InternalName }, { "group", slot.Definition.Group }, { "name", b.bodyDisplayName },
                    { "kind", spec?.Kind.ToString() }, { "temperatureK", spec?.TemperatureK }, { "radiusM", b.Radius },
                    { "scaledActive", scaled != null && scaled.activeInHierarchy }, { "meshShown", mr != null ? (object)mr.enabled : null },
                    { "shader", m != null && m.shader != null ? m.shader.name : null }, { "colours", colours }, { "coronas", coronas },
                    { "scaledScale", scaled != null ? scaled.transform.localScale.x : 0f },
                    // Why a body may not be drawn: its layer, whether Unity saw it last frame, its distance from the scaled
                    // camera (scaled units), the fade floats stock's ScaledSpaceFader writes, and its components.
                    { "layer", scaled != null ? scaled.layer : -1 }, { "visible", mr != null && mr.isVisible },
                    { "camDistance", scaled != null && ScaledCamera.Instance != null && ScaledCamera.Instance.cam != null
                        ? (object)(scaled.transform.position - ScaledCamera.Instance.cam.transform.position).magnitude : null },
                    { "fade", Floats(m, "_Opacity", "_FadeAltitude", "_Brightness") }, { "components", Components(scaled) },
                });
            }
            return new Dictionary<string, object>
            {
                { "ok", true }, { "scene", HighLogic.LoadedScene.ToString() }, { "singularity", SingularityBlackHoles.Status() }, { "stars", stars },
            };
        }

        /// <summary>Probe D0.6: black holes coloured as before the step 4 fix (on) or as now (off), for every shown star slot.</summary>
        private static Dictionary<string, object> OldLook(IDictionary<string, object> body)
        {
            ScaledLooks.ProbeOldBlackHoleLook = Str(body, "on") == "true";
            int n = 0;
            foreach (PoolSlot slot in PoolRegistry.Slots)
            {
                if (!slot.Definition.IsStar || slot.IsParked || slot.Body == null) continue;
                KspBodySpec spec = ActiveStar.BodySpecOf(slot.Body);
                if (spec?.Star == null) continue;
                ScaledLooks.RecolorStar(slot, spec);
                n++;
            }
            Dictionary<string, object> d = BlackHoles();
            d["oldLook"] = ScaledLooks.ProbeOldBlackHoleLook;
            d["recoloured"] = n;
            return d;
        }

        /// <summary>
        /// Probe D0.3: Singularity's cubemap sizes, written into the loaded game database (not the file); Singularity reads
        /// them at its next scene start.
        /// </summary>
        private static Dictionary<string, object> SingularityConfig(IDictionary<string, object> body)
        {
            var seen = new List<object>();
            foreach (UrlDir.UrlConfig c in GameDatabase.Instance.GetConfigs("Singularity"))
            {
                ConfigNode n = c.config.GetNode("Singularity_config");
                if (n == null) continue;
                foreach (string key in new[] { "galaxyCubemapResolution", "objectCubemapResolution" })
                    if (Str(body, key) != null) n.SetValue(key, Str(body, key), true);
                seen.Add(c.url + ": galaxy " + n.GetValue("galaxyCubemapResolution") + ", object " + n.GetValue("objectCubemapResolution"));
            }
            return new Dictionary<string, object> { { "ok", seen.Count > 0 }, { "configs", seen }, { "note", "applies at the next scene" } };
        }

        private static Dictionary<string, object> Floats(Material m, params string[] names)
        {
            var d = new Dictionary<string, object>();
            if (m != null) foreach (string n in names) if (m.HasProperty(n)) d[n] = m.GetFloat(n);
            return d;
        }

        private static List<object> Components(GameObject go)
        {
            var list = new List<object>();
            if (go == null) return list;
            foreach (Component c in go.GetComponents<Component>())
            {
                if (c == null) continue;
                var b = c as Behaviour;
                list.Add(c.GetType().Name + (b != null && !b.enabled ? " (off)" : ""));
            }
            return list;
        }

        private static Dictionary<string, object> Memory()
        {
            long rtBytes = 0, cubeBytes = 0;
            int rtCount = 0, cubeCount = 0;
            var big = new List<object>();
            foreach (RenderTexture rt in Resources.FindObjectsOfTypeAll<RenderTexture>())
            {
                long bytes = Estimate(rt);
                rtBytes += bytes;
                rtCount++;
                if (bytes >= 16L << 20)
                    big.Add(new Dictionary<string, object>
                    {
                        { "name", rt.name }, { "w", rt.width }, { "h", rt.height }, { "dim", rt.dimension.ToString() }, { "format", rt.format.ToString() },
                        { "depth", rt.depth }, { "mips", rt.useMipMap }, { "created", rt.IsCreated() }, { "mb", bytes / 1048576.0 },
                    });
            }
            foreach (Cubemap c in Resources.FindObjectsOfTypeAll<Cubemap>())
            {
                long bytes = (long)c.width * c.width * 6 * BytesPerPixel(c.format) * (c.mipmapCount > 1 ? 4 : 3) / 3;
                cubeBytes += bytes;
                cubeCount++;
                if (bytes >= 16L << 20)
                    big.Add(new Dictionary<string, object> { { "name", c.name }, { "w", c.width }, { "cubemap", true }, { "format", c.format.ToString() }, { "mb", bytes / 1048576.0 } });
            }
            return new Dictionary<string, object>
            {
                { "ok", true }, { "monoUsedMb", Profiler.GetMonoUsedSizeLong() / 1048576.0 }, { "monoHeapMb", Profiler.GetMonoHeapSizeLong() / 1048576.0 },
                { "renderTextures", rtCount }, { "renderTextureMb", rtBytes / 1048576.0 }, { "cubemaps", cubeCount }, { "cubemapMb", cubeBytes / 1048576.0 },
                { "big", big },
            };
        }

        /// <summary>Colour bytes (and a 4-byte depth buffer when it has one), ×6 for cubes, ×4/3 for mips: an estimate.</summary>
        private static long Estimate(RenderTexture rt)
        {
            long px = (long)rt.width * rt.height * (rt.dimension == UnityEngine.Rendering.TextureDimension.Cube ? 6 : 1);
            int bpp;
            switch (rt.format)
            {
                case RenderTextureFormat.ARGBHalf: bpp = 8; break;
                case RenderTextureFormat.ARGBFloat: bpp = 16; break;
                case RenderTextureFormat.Depth: bpp = 4; break;
                default: bpp = 4; break;
            }
            long bytes = px * bpp * (rt.useMipMap ? 4 : 3) / 3;
            if (rt.depth > 0 && rt.format != RenderTextureFormat.Depth) bytes += px * 4;
            return bytes;
        }

        private static int BytesPerPixel(TextureFormat f)
        {
            switch (f)
            {
                case TextureFormat.RGBAHalf: return 8;
                case TextureFormat.RGBAFloat: return 16;
                case TextureFormat.DXT1: return 1; // 0.5 rounded up
                case TextureFormat.DXT5: return 1;
                default: return 4;
            }
        }

        private static string C(Color c) =>
            c.r.ToString("G3", Inv) + "," + c.g.ToString("G3", Inv) + "," + c.b.ToString("G3", Inv) + "," + c.a.ToString("G3", Inv);

        private static double Num(IDictionary<string, object> body, string key, double fallback)
        {
            string v = Str(body, key);
            return v != null && double.TryParse(v, NumberStyles.Float, Inv, out double d) ? d : fallback;
        }

        private static string Str(IDictionary<string, object> body, string key) =>
            body != null && body.TryGetValue(key, out object v) && v != null ? Convert.ToString(v, Inv) : null;
    }
}
#endif
