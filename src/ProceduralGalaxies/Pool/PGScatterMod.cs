using System;
using System.Collections.Generic;
using System.Diagnostics;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Surface;
using UnityEngine;
using UnityEngine.Rendering;

namespace ProceduralGalaxies.Pool
{
    /// <summary>
    /// Rocks on a pool slot's surface (docs/p5-plan.md step 8, research 20 §4.4 option B), instead of the template's
    /// <c>PQSLandControl</c> scatter, which stays off: that one follows its own latitude and altitude ranges, writes
    /// colours and heights, and clobbers Unity's global <c>Random</c>.
    /// <list type="bullet">
    /// <item>One combined mesh per visible max-level quad, a child of the sphere at the quad's position (layer 15, as
    /// stock's), copies of a stock boulder (<see cref="ScatterAssets"/>) in a tinted copy of its material.</item>
    /// <item>Rocks sit between the quad's own vertices, so on the drawn surface; where they go follows the
    /// <see cref="TerrainField"/> biome and the local slope (<see cref="ScatterRules"/>), drawn from a hash of the quad's
    /// position and the surface seed, so the same quad always gets the same rocks. No global state.</item>
    /// <item>Lazy: built only for visible quads, within a time budget per frame; objects are pooled; everything is freed
    /// on sphere reset, on re-skin and on park.</item>
    /// <item>Follows the player's settings live: Planet Scatter on or off, its factor, and body shadows.</item>
    /// <item>No colliders, so a landed vessel never finds a rock under it after a reload (owner default).</item>
    /// </list>
    /// </summary>
    public sealed class PGScatterMod : PQSMod
    {
        /// <summary>After the terrain mod (50); it only reads built quads.</summary>
        public const int ModOrder = 51;

        /// <summary>Main-thread time spent building rocks per frame, at most (milliseconds).</summary>
        private const double BudgetMs = 1.0;

        private sealed class Entry
        {
            public GameObject Go;
            public Mesh Mesh;
            public MeshRenderer Renderer;
            public int Rocks;
        }

        [NonSerialized] private TerrainField field;
        [NonSerialized] private ScatterStyle style;
        [NonSerialized] private ScatterAssets.Asset asset;
        [NonSerialized] private Material material;
        [NonSerialized] private string slotName;

        // Every max-level quad built (value: its rocks, or null until built), and those still waiting for rocks.
        private readonly Dictionary<PQ, Entry> quads = new Dictionary<PQ, Entry>();
        private readonly List<PQ> pending = new List<PQ>();
        private readonly Stack<Entry> spare = new Stack<Entry>();

        // Scratch for one quad's mesh.
        private readonly List<Vector3> v = new List<Vector3>(4096);
        private readonly List<Vector3> n = new List<Vector3>(4096);
        private readonly List<Vector4> t = new List<Vector4>(4096);
        private readonly List<Vector2> uv = new List<Vector2>(4096);

        private bool allowed;
        private float factor;
        private bool shadows;
        private EventVoid.OnEvent settingsHandler;

        // Readouts for dev tools.
        [NonSerialized] public long QuadsBuilt, RocksBuilt;
        [NonSerialized] public double BuildMs;
        public int TrackedQuads => quads.Count;
        public int PendingQuads => pending.Count;
        public int LiveObjects { get { int c = 0; foreach (Entry e in quads.Values) if (e != null) c++; return c; } }
        public int LiveRocks { get { int c = 0; foreach (Entry e in quads.Values) if (e != null) c += e.Rocks; return c; } }
        public string AssetName => asset?.Source;
        public ScatterStyle Style => style;

        public override void OnSetup()
        {
            base.OnSetup();
            ReadSettings();
        }

        private void OnEnable()
        {
            settingsHandler = OnSettingsApplied;
            GameEvents.OnGameSettingsApplied.Add(settingsHandler);
        }

        private void OnDisable()
        {
            if (settingsHandler != null) GameEvents.OnGameSettingsApplied.Remove(settingsHandler);
        }

        /// <summary>The surface to scatter on (null: none). Called by the re-skinner before the sphere is rebuilt.</summary>
        internal void Configure(TerrainField f, string name)
        {
            ClearAll();
            field = f;
            slotName = name;
            style = f != null ? ScatterRules.For(f.Spec) : null;
            if (material != null) UnityEngine.Object.Destroy(material);
            material = null;
            asset = style != null ? ScatterAssets.Get(style.Asset) : null;
            if (asset != null)
            {
                material = new Material(asset.Material) { name = name + " scatter" };
                Color baseColor = material.HasProperty("_Color") ? material.color : Color.white;
                if (material.HasProperty("_Color"))
                    material.color = new Color(baseColor.r * (float)style.Tint.R, baseColor.g * (float)style.Tint.G, baseColor.b * (float)style.Tint.B, baseColor.a);
            }
            ReadSettings();
        }

        private void ReadSettings()
        {
            allowed = GameSettings.PLANET_SCATTER;
            factor = GameSettings.PLANET_SCATTER_FACTOR;
            shadows = GameSettings.CELESTIAL_BODIES_CAST_SHADOWS;
        }

        /// <summary>The player changed the settings: rocks follow at once (off, a new density, shadows).</summary>
        private void OnSettingsApplied()
        {
            bool wasAllowed = allowed;
            float wasFactor = factor;
            ReadSettings();
            if (!allowed || allowed != wasAllowed || Math.Abs(factor - wasFactor) > 1e-4f)
            {
                var all = new List<PQ>(quads.Keys);
                foreach (PQ q in all) { Release(quads[q]); quads[q] = null; }
                pending.Clear();
                if (allowed) pending.AddRange(all);
            }
            foreach (Entry e in quads.Values)
                if (e != null) e.Renderer.shadowCastingMode = shadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
        }

        public override void OnQuadBuilt(PQ quad)
        {
            if (field == null || asset == null || quad == null || quad.subdivision < sphere.maxLevel) return;
            if (quads.TryGetValue(quad, out Entry e) && e != null) { Release(e); quads[quad] = null; } // rebuilt: new rocks
            else if (e == null) quads[quad] = null;
            if (allowed && !pending.Contains(quad)) pending.Add(quad);
        }

        public override void OnQuadDestroy(PQ quad)
        {
            if (quad == null || !quads.TryGetValue(quad, out Entry e)) return;
            Release(e);
            quads.Remove(quad);
            pending.Remove(quad);
        }

        public override void OnSphereReset() => ClearAll();

        public override void OnSphereInactive() => ClearAll();

        private void LateUpdate()
        {
            if (quads.Count == 0) return;
            // Rocks show with their quad.
            foreach (var kv in quads)
                if (kv.Value != null)
                {
                    bool show = kv.Key != null && kv.Key.isVisible && kv.Key.gameObject.activeInHierarchy && !kv.Key.isSubdivided;
                    if (kv.Value.Go.activeSelf != show) kv.Value.Go.SetActive(show);
                }
            if (!allowed || pending.Count == 0) return;
            var sw = Stopwatch.StartNew();
            for (int i = 0; i < pending.Count && sw.Elapsed.TotalMilliseconds < BudgetMs;)
            {
                PQ q = pending[i];
                if (q == null || !quads.ContainsKey(q) || !q.isBuilt || q.isSubdivided) { pending.RemoveAt(i); continue; }
                if (!q.isVisible) { i++; continue; } // lazy: wait until it is seen
                pending.RemoveAt(i);
                quads[q] = Build(q);
            }
            BuildMs += sw.Elapsed.TotalMilliseconds;
        }

        private Entry Build(PQ q)
        {
            Vector3[] verts = q.verts;
            if (verts == null || verts.Length < PQS.cacheVertCount) return null;
            int res = PQS.cacheRes;
            Vector3d origin = q.positionPlanet;
            ulong key = AddressHash.Combine(AddressHash.Combine(AddressHash.Combine(field.Spec.Seed, (long)Math.Round(origin.x)),
                (long)Math.Round(origin.y)), (long)Math.Round(origin.z));
            var d = new Draw(key);
            v.Clear(); n.Clear(); t.Clear(); uv.Clear();
            int rocks = 0;
            double keep = style.Density * factor;
            for (int k = 0; k < ScatterRules.MaxPerQuad; k++)
            {
                // Fixed draw order per candidate: cell, position in it, keep, size, yaw.
                int i = d.Int(0, res - 1), j = d.Int(0, res - 1);
                double fx = d.Uniform(), fz = d.Uniform(), u = d.Uniform(), s = d.Uniform(), yaw = d.Uniform() * 360;
                Vector3 a = verts[PQS.vi(i, j)], b = verts[PQS.vi(i + 1, j)], c = verts[PQS.vi(i, j + 1)], e = verts[PQS.vi(i + 1, j + 1)];
                Vector3 p = Vector3.Lerp(Vector3.Lerp(a, b, (float)fx), Vector3.Lerp(c, e, (float)fx), (float)fz);
                Vector3d dir = (origin + (Vector3d)p).normalized;
                SurfaceSample sample = field.Sample(dir.x, dir.y, dir.z);
                Vector3 normal = Vector3.Cross(c - a, b - a).normalized;
                Vector3 up = (Vector3)dir;
                if (Vector3.Dot(normal, up) < 0) normal = -normal;
                double slope = Math.Acos(Math.Max(-1, Math.Min(1, Vector3.Dot(normal, up)))) * 180 / Math.PI;
                bool underwater = field.Spec.HasOcean && sample.Height < 0;
                double w = ScatterRules.Weight(field.CategoryOf(sample.Biome), slope, underwater) * keep;
                if (u >= w) continue;
                float scale = Mathf.Lerp(asset.MinScale, asset.MaxScale, (float)ScatterRules.SizeShare(s));
                Quaternion rot = Quaternion.FromToRotation(Vector3.up, up) * Quaternion.AngleAxis((float)yaw, Vector3.up);
                Vector3 at = p + up * (asset.VerticalOffset - 0.15f * scale); // sunk a little: no gap under it on the facets
                for (int m = 0; m < asset.Vertices.Length; m++)
                {
                    v.Add(at + rot * (asset.Vertices[m] * scale));
                    n.Add(asset.Normals != null ? rot * asset.Normals[m] : up);
                    if (asset.Tangents != null)
                    {
                        Vector4 tg = asset.Tangents[m];
                        Vector3 r = rot * new Vector3(tg.x, tg.y, tg.z);
                        t.Add(new Vector4(r.x, r.y, r.z, tg.w));
                    }
                    uv.Add(asset.Uv[m]);
                }
                rocks++;
            }
            QuadsBuilt++;
            if (rocks == 0) return null;
            Entry entry = spare.Count > 0 ? spare.Pop() : NewEntry();
            entry.Go.transform.localPosition = (Vector3)origin;
            entry.Go.transform.localRotation = Quaternion.identity;
            Mesh mesh = entry.Mesh;
            mesh.Clear(false);
            mesh.SetVertices(v);
            mesh.SetNormals(n);
            if (t.Count == v.Count) mesh.SetTangents(t);
            mesh.SetUVs(0, uv);
            mesh.SetTriangles(asset.Batched, 0, asset.Triangles.Length * rocks, 0, true);
            entry.Renderer.sharedMaterial = material;
            entry.Renderer.shadowCastingMode = shadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
            entry.Rocks = rocks;
            entry.Go.SetActive(q.isVisible);
            RocksBuilt += rocks;
            return entry;
        }

        private Entry NewEntry()
        {
            var go = new GameObject("PGScatter " + slotName) { layer = 15 };
            go.transform.SetParent(sphere.transform, false);
            var mesh = new Mesh { name = "PGScatter " + slotName };
            mesh.MarkDynamic();
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.receiveShadows = true;
            r.lightProbeUsage = LightProbeUsage.Off;
            r.reflectionProbeUsage = ReflectionProbeUsage.Off;
            return new Entry { Go = go, Mesh = mesh, Renderer = r };
        }

        private void Release(Entry e)
        {
            if (e == null || e.Go == null) return;
            e.Go.SetActive(false);
            e.Rocks = 0;
            spare.Push(e);
        }

        /// <summary>Frees every object (sphere reset, re-skin, park, sphere inactive).</summary>
        private void ClearAll()
        {
            foreach (Entry e in quads.Values) if (e != null) Free(e);
            quads.Clear();
            pending.Clear();
            while (spare.Count > 0) Free(spare.Pop());
        }

        private static void Free(Entry e)
        {
            if (e?.Go == null) return;
            if (e.Mesh != null) UnityEngine.Object.Destroy(e.Mesh);
            UnityEngine.Object.Destroy(e.Go);
        }

        private void OnDestroy()
        {
            ClearAll();
            if (material != null) UnityEngine.Object.Destroy(material);
        }
    }
}
