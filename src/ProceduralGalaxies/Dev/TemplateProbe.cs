#if PG_AGENT_BRIDGE
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;

namespace ProceduralGalaxies.Dev
{
    /// <summary>
    /// P3 step 0 probes (docs/p3-plan.md): facts about the stock templates that only the running game shows: PQS mod
    /// stacks, shader properties, the scaled-mesh UV layout, the gas-giant shader's inputs and the AFG shader values.
    /// Dev only, read-only except <c>/probe-gasgiant</c> (visual, restorable) and <c>/probe-afg</c> with update.
    /// </summary>
    internal static class TemplateProbe
    {
        private static readonly Dictionary<string, Dictionary<string, Texture>> SavedGasGiantTextures =
            new Dictionary<string, Dictionary<string, Texture>>();
        private static readonly List<Texture2D> OurTextures = new List<Texture2D>();

        private static readonly string[] GasGiantTextureProps =
            { "_CloudPatternTexture", "_CloudColorMap", "_CloudColorMap2", "_DetailCloudColorMap", "_MovementTexture" };

        internal static object Dispatch(string method, string path, IDictionary<string, object> body)
        {
            switch (method + " " + path)
            {
                case "POST /probe-templates": return Templates(body);
                case "POST /probe-afg": return Afg(body);
                case "POST /probe-gasgiant": return GasGiant(body);
                case "POST /probe-focus": return Focus(body);
                case "POST /terrain-at": return TerrainAt(body);
                case "GET /verify-applied": return VerifyApplied();
                case "GET /atmo-check": return AtmoCheck();
                default: return null;
            }
        }

        // ------------------------------------------------------------------ /probe-templates

        private static object Templates(IDictionary<string, object> body)
        {
            string only = Str(body, "bodies");
            string parts = Str(body, "parts") ?? "pqs,materials,scaled,uv,afg,frame";
            var want = new HashSet<string>(parts.Split(','));
            var names = only == null ? null : new HashSet<string>(only.Split(','));
            var list = new List<object>();
            foreach (CelestialBody cb in FlightGlobals.Bodies)
            {
                if (cb == null || (names != null && !names.Contains(cb.bodyName))) continue;
                var d = new Dictionary<string, object>
                {
                    { "body", cb.bodyName },
                    { "radius", cb.Radius },
                    { "atmosphere", cb.atmosphere },
                    { "ocean", cb.ocean },
                };
                try
                {
                    if (cb.pqsController != null && want.Contains("pqs")) d["pqs"] = Pqs(cb.pqsController, cb, want.Contains("materials"), true);
                    if (cb.scaledBody != null && want.Contains("scaled")) d["scaled"] = Scaled(cb, want.Contains("uv"));
                    if (want.Contains("afg"))
                    {
                        AtmosphereFromGround afg = cb.scaledBody != null ? cb.scaledBody.GetComponentInChildren<AtmosphereFromGround>(true) : null;
                        if (afg != null) d["afg"] = AfgInfo(afg, cb);
                    }
                    if (want.Contains("frame")) d["frame"] = Frame(cb);
                }
                catch (Exception e)
                {
                    d["error"] = e.GetType().Name + ": " + e.Message;
                }
                list.Add(d);
            }
            return new Dictionary<string, object>
            {
                { "ok", true },
                { "cacheSideVertCount", PQS.cacheSideVertCount },
                { "cacheVertCount", PQS.cacheVertCount },
                { "terrainShaderQuality", GameSettings.TERRAIN_SHADER_QUALITY },
                { "graphicsShaderLevel", SystemInfo.graphicsShaderLevel },
                { "bodies", list },
            };
        }

        private static Dictionary<string, object> Pqs(PQS pqs, CelestialBody cb, bool materials, bool children)
        {
            var p = new Dictionary<string, object>
            {
                { "name", pqs.name },
                { "radius", pqs.radius },
                { "minLevel", pqs.minLevel },
                { "maxLevel", pqs.maxLevel },
                { "maxFrameTime", pqs.maxFrameTime },
                { "savemaxFrameTime", Field(pqs, "savemaxFrameTime") },
                { "minDetailDistance", pqs.minDetailDistance },
                { "maxDetailDistance", pqs.maxDetailDistance },
                { "mapOcean", pqs.mapOcean },
                { "isAlive", pqs.isAlive },
                { "activeInHierarchy", pqs.gameObject.activeInHierarchy },
                { "layer", pqs.gameObject.layer },
                { "localRotation", V(pqs.transform.localRotation.eulerAngles) },
                { "angleToBody", Quaternion.Angle(pqs.transform.rotation, cb.transform.rotation) },
                { "mods", Mods(pqs) },
            };
            if (materials)
            {
                var m = new Dictionary<string, object>();
                foreach (string f in new[] { "surfaceMaterial", "lowQualitySurfaceMaterial", "mediumQualitySurfaceMaterial",
                                             "highQualitySurfaceMaterial", "ultraQualitySurfaceMaterial", "fallbackMaterial" })
                    m[f] = MaterialInfo(Field(pqs, f) as Material);
                p["materials"] = m;
            }
            if (children)
            {
                var kids = new List<object>();
                foreach (PQS c in pqs.GetComponentsInChildren<PQS>(true))
                    if (c != pqs) kids.Add(Pqs(c, cb, materials, false));
                p["childSpheres"] = kids;
            }
            return p;
        }

        /// <summary>Mods owned by this sphere: the nearest PQS above the mod is this one (so an ocean's mods are listed under the ocean).</summary>
        private static List<object> Mods(PQS pqs)
        {
            var list = new List<object>();
            foreach (PQSMod mod in pqs.GetComponentsInChildren<PQSMod>(true))
            {
                if (mod == null || OwnerSphere(mod) != pqs) continue;
                var d = new Dictionary<string, object>
                {
                    { "type", mod.GetType().Name },
                    { "gameObject", mod.gameObject.name },
                    { "onSphereObject", mod.gameObject == pqs.gameObject },
                    { "order", mod.order },
                    { "modEnabled", mod.modEnabled },
                    { "activeSelf", mod.gameObject.activeSelf },
                    { "requirements", mod.requirements.ToString() },
                    { "fields", PublicFields(mod, typeof(PQSMod)) },
                };
                list.Add(d);
            }
            return list;
        }

        private static PQS OwnerSphere(PQSMod mod)
        {
            for (Transform t = mod.transform; t != null; t = t.parent)
            {
                PQS q = t.GetComponent<PQS>();
                if (q != null) return q;
            }
            return null;
        }

        private static Dictionary<string, object> Scaled(CelestialBody cb, bool uv)
        {
            GameObject so = cb.scaledBody;
            var d = new Dictionary<string, object>
            {
                { "localScale", so.transform.localScale.x },
                { "angleToBody", Quaternion.Angle(so.transform.rotation, cb.transform.rotation) },
                { "components", ComponentNames(so) },
            };
            var children = new List<object>();
            foreach (Transform c in so.transform) children.Add(c.name + " [" + string.Join(",", ComponentNames(c.gameObject).ConvertAll(x => (string)x).ToArray()) + "]");
            d["children"] = children;
            MeshFilter mf = so.GetComponent<MeshFilter>();
            Mesh mesh = mf != null ? mf.sharedMesh : null;
            if (mesh != null)
            {
                d["mesh"] = mesh.name;
                d["vertexCount"] = mesh.vertexCount;
                d["isReadable"] = mesh.isReadable;
                d["boundsExtent"] = mesh.bounds.extents.x;
                if (uv && mesh.isReadable) d["uvFit"] = UvFit(mesh);
            }
            Renderer r = so.GetComponent<Renderer>();
            if (r != null)
            {
                var mats = new List<object>();
                foreach (Material m in r.sharedMaterials) mats.Add(MaterialInfo(m));
                d["materials"] = mats;
            }
            return d;
        }

        /// <summary>
        /// Fits the scaled mesh's UVs to its vertex directions (mesh-local): which axis is the pole and how v follows
        /// latitude, then which atan2 form, sign and offset u follows. R is the mean resultant length (1 = exact).
        /// </summary>
        private static Dictionary<string, object> UvFit(Mesh mesh)
        {
            Vector3[] vs = mesh.vertices;
            Vector2[] uvs = mesh.uv;
            var d = new Dictionary<string, object>();
            if (uvs == null || uvs.Length != vs.Length) { d["error"] = "no uv per vertex"; return d; }
            string[] axis = { "x", "y", "z" };
            int bestPole = 0, bestSign = 1;
            double bestErr = double.MaxValue;
            for (int p = 0; p < 3; p++)
                for (int s = -1; s <= 1; s += 2)
                {
                    double err = 0;
                    for (int i = 0; i < vs.Length; i++)
                    {
                        Vector3 n = vs[i].normalized;
                        double lat = Math.Asin(Mathf.Clamp(n[p], -1f, 1f));
                        err += Math.Abs(uvs[i].y - (0.5 + s * lat / Math.PI));
                    }
                    err /= vs.Length;
                    if (err < bestErr) { bestErr = err; bestPole = p; bestSign = s; }
                }
            d["pole"] = axis[bestPole];
            d["vSign"] = bestSign;
            d["vMeanAbsErr"] = bestErr;

            int a1 = (bestPole + 1) % 3, a2 = (bestPole + 2) % 3;
            var fits = new List<object>();
            foreach (int[] pair in new[] { new[] { a1, a2 }, new[] { a2, a1 } })
                for (int s = -1; s <= 1; s += 2)
                {
                    double sc = 0, ss = 0;
                    int n = 0;
                    for (int i = 0; i < vs.Length; i++)
                    {
                        Vector3 v = vs[i].normalized;
                        if (Math.Abs(v[bestPole]) > 0.85f || uvs[i].x < 0.02f || uvs[i].x > 0.98f) continue;
                        double lon = Math.Atan2(v[pair[0]], v[pair[1]]);
                        double diff = uvs[i].x * 2 * Math.PI - s * lon;
                        sc += Math.Cos(diff);
                        ss += Math.Sin(diff);
                        n++;
                    }
                    if (n == 0) continue;
                    double rlen = Math.Sqrt(sc * sc + ss * ss) / n;
                    fits.Add(new Dictionary<string, object>
                    {
                        { "lon", "atan2(" + axis[pair[0]] + "," + axis[pair[1]] + ")" },
                        { "uSign", s },
                        { "offsetDeg", Math.Atan2(ss, sc) * 180 / Math.PI },
                        { "R", rlen },
                        { "n", n },
                    });
                }
            d["uFits"] = fits;
            return d;
        }

        /// <summary>Where stock latitude/longitude points in the body's local frame (the frame PQS and the scaled mesh share).</summary>
        private static Dictionary<string, object> Frame(CelestialBody cb)
        {
            var d = new Dictionary<string, object>();
            double[,] pts = { { 0, 0 }, { 0, 90 }, { 0, 180 }, { 0, -90 }, { 45, 0 }, { 90, 0 }, { -90, 0 } };
            for (int i = 0; i < pts.GetLength(0); i++)
            {
                Vector3 w = (Vector3)cb.GetSurfaceNVector(pts[i, 0], pts[i, 1]);
                Vector3 local = cb.transform.InverseTransformDirection(w);
                Vector3 scaledLocal = cb.scaledBody != null ? cb.scaledBody.transform.InverseTransformDirection(w) : Vector3.zero;
                d["lat" + pts[i, 0] + "_lon" + pts[i, 1]] = V(local) + " | scaled " + V(scaledLocal);
            }
            return d;
        }

        // ------------------------------------------------------------------ /probe-afg

        private static object Afg(IDictionary<string, object> body)
        {
            CelestialBody cb = Body(Str(body, "body"));
            if (cb == null) return Refuse("Unknown body.");
            AtmosphereFromGround afg = cb.scaledBody != null ? cb.scaledBody.GetComponentInChildren<AtmosphereFromGround>(true) : null;
            if (afg == null) return Refuse("No AFG on " + cb.bodyName + ".");
            var d = new Dictionary<string, object> { { "ok", true }, { "before", AfgInfo(afg, cb) } };
            if (Str(body, "update") == "true")
            {
                afg.UpdateAtmosphere(true);
                d["after"] = AfgInfo(afg, cb);
            }
            return d;
        }

        private static Dictionary<string, object> AfgInfo(AtmosphereFromGround afg, CelestialBody cb)
        {
            var d = new Dictionary<string, object>
            {
                { "activeSelf", afg.gameObject.activeSelf },
                { "isCbAfg", cb.afg == afg },
                { "localScale", afg.transform.localScale.x },
                { "expectedOuterRadius", cb.Radius * (afg.scaleToApply > 0 ? afg.scaleToApply : 1.025f) / 6000.0 },
                { "expectedPRadius", cb.Radius / 6000.0 },
                { "fields", PublicFields(afg, typeof(MonoBehaviour)) },
            };
            Renderer r = afg.GetComponent<Renderer>();
            if (r != null)
            {
                var blk = new MaterialPropertyBlock();
                r.GetPropertyBlock(blk);
                var mpb = new Dictionary<string, object>();
                foreach (string f in new[] { "_fOuterRadius", "_fInnerRadius", "_fScale", "_fScaleDepth", "_fScaleOverScaleDepth",
                                             "_fKrESun", "_fKmESun", "_fKr4PI", "_fKm4PI", "_G", "_fExposure", "_lightDot" })
                    mpb[f] = blk.GetFloat(f);
                mpb["_cInvWaveLength"] = C(blk.GetColor("_cInvWaveLength"));
                d["propertyBlock"] = mpb;
                d["material"] = r.sharedMaterial != null ? r.sharedMaterial.name + " / " + r.sharedMaterial.shader.name : null;
            }
            return d;
        }

        // ------------------------------------------------------------------ /probe-gasgiant

        /// <summary>
        /// mode=test: a pattern whose R, G, B and A channels each carry a different shape (R latitude stripes, G longitude
        /// stripes, B a coarse checker, A left half bright), and rainbow ramps that vary along v only.
        /// mode=channel&amp;channel=r|g|b|a: latitude stripes in that channel only, 0.5 elsewhere, rainbow ramps.
        /// mode=restore: puts the original textures back.
        /// </summary>
        private static object GasGiant(IDictionary<string, object> body)
        {
            CelestialBody cb = Body(Str(body, "body") ?? "Jool");
            if (cb == null || cb.scaledBody == null) return Refuse("Unknown body.");
            MeshRenderer r = cb.scaledBody.GetComponent<MeshRenderer>();
            if (r == null) return Refuse("No renderer.");
            Material m = r.material;
            string mode = Str(body, "mode") ?? "info";
            var d = new Dictionary<string, object> { { "ok", true }, { "shader", m.shader.name } };
            if (mode == "restore")
            {
                if (SavedGasGiantTextures.TryGetValue(cb.bodyName, out var saved))
                {
                    foreach (var kv in saved) m.SetTexture(kv.Key, kv.Value);
                    SavedGasGiantTextures.Remove(cb.bodyName);
                }
                foreach (Texture2D t in OurTextures) if (t != null) UnityEngine.Object.Destroy(t);
                OurTextures.Clear();
            }
            else if (mode == "test" || mode == "channel")
            {
                if (!SavedGasGiantTextures.ContainsKey(cb.bodyName))
                {
                    var saved = new Dictionary<string, Texture>();
                    foreach (string p in GasGiantTextureProps) if (m.HasProperty(p)) saved[p] = m.GetTexture(p);
                    SavedGasGiantTextures[cb.bodyName] = saved;
                }
                string channel = mode == "channel" ? (Str(body, "channel") ?? "r") : null;
                m.SetTexture("_CloudPatternTexture", Pattern(channel));
                Texture2D ramp = Ramp();
                foreach (string p in new[] { "_CloudColorMap", "_CloudColorMap2", "_DetailCloudColorMap" })
                    if (m.HasProperty(p)) m.SetTexture(p, ramp);
            }
            var tex = new Dictionary<string, object>();
            foreach (string p in GasGiantTextureProps) tex[p] = m.HasProperty(p) ? TextureInfo(m.GetTexture(p)) : "no such property";
            d["textures"] = tex;
            return d;
        }

        private static Texture2D Pattern(string channel)
        {
            const int w = 512, h = 256;
            var t = new Texture2D(w, h, TextureFormat.RGBA32, true, true) { name = "PGProbePattern", wrapMode = TextureWrapMode.Repeat };
            var px = new Color32[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    byte latStripes = (byte)(((y / 32) % 2) == 0 ? 255 : 0);
                    byte lonStripes = (byte)(((x / 32) % 2) == 0 ? 255 : 0);
                    byte checker = (byte)((((x / 128) + (y / 128)) % 2) == 0 ? 255 : 0);
                    byte half = (byte)(x < w / 2 ? 255 : 0);
                    Color32 c;
                    switch (channel)
                    {
                        case null: c = new Color32(latStripes, lonStripes, checker, half); break;
                        case "r": c = new Color32(latStripes, 128, 128, 128); break;
                        case "g": c = new Color32(128, latStripes, 128, 128); break;
                        case "b": c = new Color32(128, 128, latStripes, 128); break;
                        default: c = new Color32(128, 128, 128, latStripes); break;
                    }
                    px[y * w + x] = c;
                }
            t.SetPixels32(px);
            t.Apply(true, false);
            OurTextures.Add(t);
            return t;
        }

        /// <summary>2×256: the same rainbow in both columns, varying with v only. Rainbow on screen = the shader looks the ramp up along v.</summary>
        private static Texture2D Ramp()
        {
            const int w = 2, h = 256;
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false, true) { name = "PGProbeRamp", wrapMode = TextureWrapMode.Clamp };
            var px = new Color[w * h];
            for (int y = 0; y < h; y++)
            {
                Color c = Color.HSVToRGB(y / (float)h * 0.85f, 1f, 1f);
                for (int x = 0; x < w; x++) px[y * w + x] = c;
            }
            t.SetPixels(px);
            t.Apply(false, false);
            OurTextures.Add(t);
            return t;
        }

        // ------------------------------------------------------------------ /probe-focus

        private static object Focus(IDictionary<string, object> body)
        {
            CelestialBody cb = Body(Str(body, "body"));
            if (cb == null || cb.MapObject == null) return Refuse("Unknown body.");
            if (PlanetariumCamera.fetch == null) return Refuse("No map camera in this scene.");
            PlanetariumCamera.fetch.SetTarget(cb.MapObject);
            if (Num(body, "distance", out double dist)) PlanetariumCamera.fetch.SetDistance((float)dist);
            return new Dictionary<string, object> { { "ok", true }, { "message", "Focused " + cb.bodyName } };
        }

        // ------------------------------------------------------------------ /terrain-at

        /// <summary>
        /// Body: slot, and lat/lon (degrees) or "grid": n (an n × 2n grid). For each point: stock's
        /// <c>TerrainAltitude</c> (through PQS and the terrain mod) beside the field's own height and biome at the direction
        /// built from the step 0 convention (x = cos lat cos lon, y = sin lat, z = cos lat sin lon). They must agree.
        /// </summary>
        private static object TerrainAt(IDictionary<string, object> body)
        {
            if (!Num(body, "slot", out double slotNum)) return Refuse("slot required");
            Pool.PoolSlot slot = Pool.PoolRegistry.Get((int)slotNum);
            CelestialBody cb = slot?.Body;
            if (cb == null || cb.pqsController == null) return Refuse("No PQS on that slot.");
            Pool.PGTerrainMod mod = cb.pqsController.GetComponentInChildren<Pool.PGTerrainMod>(true);
            if (mod?.Field == null) return Refuse("Slot has no terrain field.");
            var points = new List<object>();
            var latLon = new List<double[]>();
            if (Num(body, "grid", out double gridN))
            {
                int n = Math.Max(2, Math.Min(90, (int)gridN));
                for (int i = 0; i < n; i++)
                    for (int j = 0; j < 2 * n; j++)
                        latLon.Add(new[] { -90 + 180.0 * (i + 0.5) / n, -180 + 360.0 * (j + 0.5) / (2 * n) });
            }
            else if (Num(body, "lat", out double la) && Num(body, "lon", out double lo)) latLon.Add(new[] { la, lo });
            else return Refuse("lat and lon, or grid, required.");
            double worst = 0;
            int biomeMismatches = 0;
            foreach (double[] p in latLon)
            {
                double lat = p[0] * Math.PI / 180, lon = p[1] * Math.PI / 180;
                double x = Math.Cos(lat) * Math.Cos(lon), y = Math.Sin(lat), z = Math.Cos(lat) * Math.Sin(lon);
                Core.Surface.SurfaceSample s = mod.Field.Sample(x, y, z);
                double stock = cb.TerrainAltitude(p[0], p[1], true);
                worst = Math.Max(worst, Math.Abs(stock - s.Height));
                string stockBiome = ScienceUtil.GetExperimentBiome(cb, p[0], p[1]); // science's path: degrees in, the biome map's GetAtt
                if (stockBiome != mod.Field.Biomes[s.Biome]) biomeMismatches++;
                points.Add(new Dictionary<string, object>
                {
                    { "lat", p[0] }, { "lon", p[1] }, { "stockAltitude", stock }, { "fieldHeight", s.Height },
                    { "biome", mod.Field.Biomes[s.Biome] }, { "stockBiome", stockBiome },
                });
            }
            return new Dictionary<string, object>
            {
                { "ok", true }, { "body", cb.bodyName }, { "worstDifference", worst }, { "biomeMismatches", biomeMismatches },
                { "biomeMap", cb.BiomeMap != null ? cb.BiomeMap.GetType().Name + " " + cb.BiomeMap.Width + "x" + cb.BiomeMap.Height : null },
                { "attributes", cb.BiomeMap?.Attributes != null ? string.Join(",", Array.ConvertAll(cb.BiomeMap.Attributes, a => a.displayname)) : null },
                { "points", points },
            };
        }

        // ------------------------------------------------------------------ /verify-applied

        /// <summary>
        /// P3 step 7: every slot of each group's materialized system against its stored spec (radius, GM, SOI, atmosphere,
        /// ocean, parent, orbit, terrain field, biome map, generated textures), and every other slot parked. The top-level
        /// <c>system</c>, <c>bodies</c>, <c>solids</c>, <c>textured</c> and <c>biomePixels</c> are group 0's (as before the
        /// double pool); <c>problems</c> covers every group; <c>groups</c> has each group's own figures.
        /// </summary>
        private static object VerifyApplied()
        {
            GalaxyScenario sc = GalaxyScenario.Instance;
            if (sc == null) return Refuse("No materialized system.");
            bool any = false;
            for (int g = 0; g < sc.GroupCount; g++) any |= sc.MaterializedIn(g) != null;
            if (!any) return Refuse("No materialized system.");
            var problems = new List<object>();
            var shown = new HashSet<int>();
            var groups = new List<object>();
            Dictionary<string, object> first = null;
            for (int g = 0; g < sc.GroupCount; g++)
            {
                Persistence.MaterializedSystem sys = sc.MaterializedIn(g);
                if (sys == null) continue;
                Dictionary<string, object> r = VerifyGroup(sys, problems, shown);
                r["group"] = g;
                groups.Add(r);
                if (g == 0) first = r;
            }
            foreach (Pool.PoolSlot slot in Pool.PoolRegistry.Slots)
                if (!shown.Contains(slot.Definition.Slot) && !slot.IsParked) problems.Add(slot.Definition.InternalName + ": shown but not in any group's system");
            var d = new Dictionary<string, object> { { "ok", true }, { "problems", problems }, { "groups", groups } };
            if (first != null)
                foreach (string k in new[] { "system", "bodies", "solids", "textured", "biomePixels" }) d[k] = first[k];
            return d;
        }

        private static Dictionary<string, object> VerifyGroup(Persistence.MaterializedSystem sys, List<object> problems, HashSet<int> shown)
        {
            int textured = 0, solids = 0, biomePixels = 0, before = problems.Count;
            foreach (var a in sys.Bodies)
            {
                shown.Add(a.Slot);
                Pool.PoolSlot slot = Pool.PoolRegistry.Get(a.Slot);
                CelestialBody b = slot?.Body;
                Core.Ksp.KspBodySpec spec = a.Spec;
                string n = slot != null ? slot.Definition.InternalName : "slot " + a.Slot;
                void Bad(string what) => problems.Add(n + " (" + spec.Id + "): " + what);
                if (b == null) { Bad("no live body"); continue; }
                if (slot.IsParked || !spec.Id.Equals(slot.CurrentId)) Bad("slot shows " + (slot.CurrentId?.ToString() ?? "nothing"));
                if (!Near(b.Radius, spec.RadiusM, 1e-9)) Bad("radius " + b.Radius + " vs " + spec.RadiusM);
                if (!Near(b.gravParameter, spec.GravParameter, 1e-9)) Bad("GM " + b.gravParameter + " vs " + spec.GravParameter);
                if (!Near(b.sphereOfInfluence, spec.SphereOfInfluenceM, 1e-6)) Bad("SOI " + b.sphereOfInfluence + " vs " + spec.SphereOfInfluenceM);
                if (b.atmosphere != (spec.Atmosphere != null)) Bad("atmosphere " + b.atmosphere);
                else if (spec.Atmosphere != null && !Near(b.atmosphereDepth, spec.Atmosphere.DepthM, 1e-9)) Bad("atmosphere depth " + b.atmosphereDepth);
                if (spec.Atmosphere == null && b.afg != null) Bad("AFG set without air");
                Core.Surface.SurfaceSpec surface = spec.Appearance?.Surface;
                if (b.ocean != (surface != null && surface.HasOcean && slot.Definition.Role == Core.Ksp.SlotRole.OceanPlanet)) Bad("ocean flag " + b.ocean);
                if (spec.Orbit != null && b.orbit != null)
                {
                    if (!Near(b.orbit.semiMajorAxis, spec.Orbit.SemiMajorAxisM, 1e-9)) Bad("sma " + b.orbit.semiMajorAxis + " vs " + spec.Orbit.SemiMajorAxisM);
                    if (Math.Abs(b.orbit.eccentricity - spec.Orbit.Eccentricity) > 1e-9) Bad("ecc " + b.orbit.eccentricity);
                    if (Math.Abs(b.orbit.inclination - spec.Orbit.InclinationDeg) > 1e-6) Bad("inc " + b.orbit.inclination);
                    Pool.PoolSlot parent = spec.Parent != null ? Pool.PoolRegistry.FindShowing(spec.Parent, slot.Definition.Group) : null;
                    if (spec.Role != Core.Ksp.KspBodyRole.Star && (parent == null || b.referenceBody != parent.Body))
                        Bad("orbits " + (b.referenceBody != null ? b.referenceBody.bodyName : "null") + ", spec parent " + spec.Parent);
                }
                if (spec.HasSolidSurface && !spec.IsStar)
                {
                    solids++;
                    Pool.PGTerrainMod mod = b.pqsController != null ? b.pqsController.GetComponentInChildren<Pool.PGTerrainMod>(true) : null;
                    if (mod?.Field == null) Bad("no terrain field");
                    if (!(b.BiomeMap is Pool.PGBiomeMap bm)) Bad("biome map is " + (b.BiomeMap != null ? b.BiomeMap.GetType().Name : "null"));
                    else if (bm.PixelsReady) biomePixels++;
                    Renderer r = b.scaledBody != null ? b.scaledBody.GetComponent<Renderer>() : null;
                    Texture main = r != null && r.sharedMaterial != null && r.sharedMaterial.HasProperty("_MainTex") ? r.sharedMaterial.GetTexture("_MainTex") : null;
                    if (main != null && main.name == n + "_color") textured++;
                }
            }
            return new Dictionary<string, object>
            {
                { "system", sys.SystemId.ToString() }, { "bodies", sys.Bodies.Count },
                { "solids", solids }, { "textured", textured }, { "biomePixels", biomePixels }, { "problems", problems.Count - before },
            };
        }

        /// <summary>
        /// The air the active vessel feels against the stored spec's curves at its altitude: pressure (the spec's key list
        /// through a fresh FloatCurve) and base temperature, plus stock's full temperature with the generated offsets.
        /// </summary>
        private static object AtmoCheck()
        {
            Vessel v = FlightGlobals.ActiveVessel;
            GalaxyScenario sc = GalaxyScenario.Instance;
            if (v == null || sc == null) return Refuse("Needs an active vessel and a materialized system.");
            Pool.PoolSlot slot = Pool.PoolRegistry.Find(v.mainBody);
            Core.Ksp.KspBodySpec spec = slot != null ? sc.SpecAt(slot.Definition.Slot) : null; // the slot's own group
            if (spec?.Atmosphere == null) return Refuse("The vessel's body has no generated atmosphere.");
            var pressure = new FloatCurve();
            foreach (var k in spec.Atmosphere.PressureCurve) pressure.Add((float)k.Time, (float)k.Value, (float)k.InTangent, (float)k.OutTangent);
            var temperature = new FloatCurve();
            foreach (var k in spec.Atmosphere.TemperatureCurve) temperature.Add((float)k.Time, (float)k.Value, (float)k.InTangent, (float)k.OutTangent);
            double alt = v.altitude;
            return new Dictionary<string, object>
            {
                { "ok", true }, { "body", v.mainBody.bodyName }, { "altitude", alt }, { "atmosphereDepth", spec.Atmosphere.DepthM },
                { "vesselPressureKPa", v.staticPressurekPa }, { "specPressureKPa", (double)pressure.Evaluate((float)alt) },
                { "vesselAirTemperatureK", v.atmosphericTemperature }, { "specBaseTemperatureK", (double)temperature.Evaluate((float)alt) },
                { "bodyBaseTemperatureK", v.mainBody.GetTemperature(alt) },
                { "offsetsGenerated", spec.Atmosphere.TemperatureOffsets != null }, { "speed", v.srfSpeed }, { "situation", v.situation.ToString() },
            };
        }

        private static bool Near(double a, double b, double rel) => Math.Abs(a - b) <= rel * Math.Max(Math.Abs(a), Math.Abs(b)) + 1e-12;

        // ------------------------------------------------------------------ helpers

        private static Dictionary<string, object> MaterialInfo(Material m)
        {
            if (m == null) return null;
            var d = new Dictionary<string, object>
            {
                { "name", m.name },
                { "shader", m.shader != null ? m.shader.name : null },
                { "keywords", string.Join(" ", m.shaderKeywords) },
                { "renderQueue", m.renderQueue },
            };
            if (m.shader == null) return d;
            var props = new Dictionary<string, object>();
            Shader s = m.shader;
            int n = s.GetPropertyCount();
            for (int i = 0; i < n; i++)
            {
                string name = s.GetPropertyName(i);
                ShaderPropertyType type = s.GetPropertyType(i);
                switch (type)
                {
                    case ShaderPropertyType.Color: props[name] = "color " + C(m.GetColor(name)); break;
                    case ShaderPropertyType.Vector: props[name] = "vector " + m.GetVector(name).ToString("G4"); break;
                    case ShaderPropertyType.Float:
                    case ShaderPropertyType.Range: props[name] = m.GetFloat(name); break;
                    case ShaderPropertyType.Texture:
                        props[name] = "texture " + TextureInfo(m.GetTexture(name)) + " scale " + m.GetTextureScale(name).ToString("G4") +
                                      " offset " + m.GetTextureOffset(name).ToString("G4");
                        break;
                    default: props[name] = type.ToString(); break;
                }
            }
            d["properties"] = props;
            return d;
        }

        private static string TextureInfo(Texture t)
        {
            if (t == null) return "null";
            string fmt = t is Texture2D t2 ? t2.format.ToString() : t.GetType().Name;
            return t.name + " " + t.width + "x" + t.height + " " + fmt + " mips " + (t is Texture2D t3 ? t3.mipmapCount : 0) +
                   " wrap " + t.wrapMode;
        }

        private static Dictionary<string, object> PublicFields(object o, Type stopAt)
        {
            var d = new Dictionary<string, object>();
            for (Type t = o.GetType(); t != null && t != stopAt; t = t.BaseType)
                foreach (FieldInfo f in t.GetFields(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                {
                    object v;
                    try { v = f.GetValue(o); }
                    catch (Exception e) { v = "<" + e.GetType().Name + ">"; }
                    d[f.Name] = Repr(v);
                }
            return d;
        }

        private static object Repr(object v)
        {
            switch (v)
            {
                case null: return null;
                case bool _:
                case int _:
                case float _:
                case double _:
                case long _:
                case string _: return v;
                case Enum e: return e.ToString();
                case Color c: return C(c);
                case Vector3 v3: return V(v3);
                case Vector3d v3d: return v3d.x.ToString("G6", CultureInfo.InvariantCulture) + "," + v3d.y.ToString("G6", CultureInfo.InvariantCulture) + "," + v3d.z.ToString("G6", CultureInfo.InvariantCulture);
                case Vector2 v2: return v2.ToString("G4");
                case AnimationCurve ac: return "curve " + CurveText(ac);
                case Gradient g: return "gradient " + g.colorKeys.Length + " colour keys";
                case UnityEngine.Object uo: return uo == null ? "destroyed" : uo.name + " (" + uo.GetType().Name + ")";
                case Array a: return a.GetType().GetElementType().Name + "[" + a.Length + "]";
                case ICollection col: return v.GetType().Name + " count " + col.Count;
                default:
                    string text = v.ToString();
                    return text.Length > 120 ? text.Substring(0, 120) : text;
            }
        }

        private static string CurveText(AnimationCurve ac)
        {
            var parts = new List<string>();
            foreach (Keyframe k in ac.keys) parts.Add(k.time.ToString("G4", CultureInfo.InvariantCulture) + ":" + k.value.ToString("G4", CultureInfo.InvariantCulture));
            return string.Join(" ", parts.ToArray());
        }

        private static List<object> ComponentNames(GameObject go)
        {
            var list = new List<object>();
            foreach (Component c in go.GetComponents<Component>()) list.Add(c == null ? "missing" : c.GetType().Name);
            return list;
        }

        private static object Field(object o, string name)
        {
            FieldInfo f = o.GetType().GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            return f?.GetValue(o);
        }

        private static CelestialBody Body(string name) =>
            name == null ? null : FlightGlobals.Bodies.Find(b => b != null && (b.bodyName == name || b.name == name));

        private static string V(Vector3 v) =>
            v.x.ToString("G5", CultureInfo.InvariantCulture) + "," + v.y.ToString("G5", CultureInfo.InvariantCulture) + "," + v.z.ToString("G5", CultureInfo.InvariantCulture);

        private static string C(Color c) =>
            c.r.ToString("G4", CultureInfo.InvariantCulture) + "," + c.g.ToString("G4", CultureInfo.InvariantCulture) + "," +
            c.b.ToString("G4", CultureInfo.InvariantCulture) + "," + c.a.ToString("G4", CultureInfo.InvariantCulture);

        private static string Str(IDictionary<string, object> body, string key) =>
            body != null && body.TryGetValue(key, out object v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : null;

        private static bool Num(IDictionary<string, object> body, string key, out double value)
        {
            value = 0;
            string s = Str(body, key);
            return s != null && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        private static Dictionary<string, object> Refuse(string reason) =>
            new Dictionary<string, object> { { "ok", false }, { "reason", reason } };
    }
}
#endif
