using System;
using System.Collections.Generic;
using System.Diagnostics;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Rendering;
using UnityEngine;
using UnityEngine.Rendering;

namespace ProceduralGalaxies.Pool
{
    /// <summary>
    /// Near scatter on a pool slot (looks phase B5 step 6, docs/research/24-ground-detail.md §4.1): clumps of small stones
    /// (<see cref="Pebbles"/>) around the camera on the finest terrain, drawn instanced with our pebble shader.
    /// <list type="bullet">
    /// <item>Only on max-level quads, only for the quad's grid cells within <see cref="RangeM"/> of the camera; cells are
    /// built within a time budget per frame and dropped once well out of range.</item>
    /// <item>A cell's clumps come from a hash of the quad's position, the cell and the surface seed (the same cell always
    /// gets the same stones), sit on the quad's own vertices (so on the drawn surface) and are anchored to the quad's
    /// transform, so they move with the ground exactly.</item>
    /// <item>Which ground family a clump stands on (its height band and slope, as the ground shader picks it) sets how
    /// many there are (<see cref="Pebbles.Density"/>); its colour is the terrain palette under it.</item>
    /// <item>Follows Planet Scatter and its factor like the rocks (<see cref="PGScatterMod"/>); needs our ground shader's
    /// look (<see cref="GroundLook"/>), so slots without it get no pebbles. No colliders, no shadows cast.</item>
    /// </list>
    /// </summary>
    public sealed class PGPebbleMod : PQSMod
    {
        /// <summary>After the rocks (51); it only reads built quads.</summary>
        public const int ModOrder = 52;

        /// <summary>Clumps are drawn within this distance of the camera (the shader dithers them out before it).</summary>
        internal const double RangeM = 72;

        /// <summary>Gravel is drawn only this close: its stones are a few centimetres, invisible farther out.</summary>
        internal const double GravelRangeM = 32;

        /// <summary>Cells farther than this are dropped (hysteresis over <see cref="RangeM"/>).</summary>
        private const double DropM = 110;

        /// <summary>Main-thread time spent building cells per frame, at most (milliseconds).</summary>
        private const double BudgetMs = 0.8;

        /// <summary>Size of a build cell (m): a terrain grid cell (tens of metres) is split into sub-cells about this wide.</summary>
        private const double SubM = 8;

        /// <summary>Mesh variants per clump kind.</summary>
        private const int Variants = 3;

        private sealed class Cell
        {
            public readonly List<Matrix4x4>[] Local = new List<Matrix4x4>[2 * Variants];
            public readonly List<Vector4>[] Tint = new List<Vector4>[2 * Variants];
            public Vector3 Centre; // in the quad's space
            public int Clumps;
        }

        private sealed class QuadCells
        {
            public readonly Dictionary<int, Cell> Cells = new Dictionary<int, Cell>();
            public Color32[] Colors; // the quad mesh's vertex colours (palette, alpha = height band), read once
        }

        [NonSerialized] private TerrainField field;
        [NonSerialized] private GroundLook look;
        [NonSerialized] private string slotName;

        private static Mesh[] meshes;          // [kind * Variants + variant], shared by every slot
        private static Material material, gravelMaterial;

        private readonly Dictionary<PQ, QuadCells> quads = new Dictionary<PQ, QuadCells>();
        private bool allowed;
        private float factor;
        private EventVoid.OnEvent settingsHandler;

        // Draw batches, reused.
        private readonly Matrix4x4[] batch = new Matrix4x4[1023];
        private readonly Vector4[] tints = new Vector4[1023];
        private MaterialPropertyBlock block;

        // Dev: scale every clump and override its colour, to find them (agent bridge).
        internal static float DebugScale = 1;
        internal static Vector4? DebugTint;
        [NonSerialized] public Vector3 FirstClumpWorld, CameraWorld;

        // Readouts for dev tools.
        [NonSerialized] public long CellsBuilt, ClumpsBuilt;
        [NonSerialized] public double BuildMs;
        [NonSerialized] public int ClumpsDrawn, CellsLive;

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
            look = f != null ? GroundLook.For(f.Spec) : null;
            ReadSettings();
        }

        private void ReadSettings()
        {
            allowed = GameSettings.PLANET_SCATTER;
            factor = GameSettings.PLANET_SCATTER_FACTOR;
        }

        private void OnSettingsApplied()
        {
            float was = factor;
            bool wasAllowed = allowed;
            ReadSettings();
            if (allowed != wasAllowed || Math.Abs(factor - was) > 1e-4f) ClearAll();
        }

        public override void OnQuadBuilt(PQ quad)
        {
            if (field == null || quad == null || quad.subdivision < sphere.maxLevel) return;
            quads[quad] = new QuadCells(); // (re)built: its cells start over
        }

        public override void OnQuadDestroy(PQ quad)
        {
            if (quad != null) quads.Remove(quad);
        }

        public override void OnSphereReset() => ClearAll();

        public override void OnSphereInactive() => ClearAll();

        private void ClearAll() => quads.Clear();

        private void LateUpdate()
        {
            ClumpsDrawn = 0;
            CellsLive = 0;
            if (!allowed || field == null || look == null || quads.Count == 0 || !HighLogic.LoadedSceneIsFlight || MapView.MapIsEnabled) return;
            Camera cam = FlightCamera.fetch != null ? FlightCamera.fetch.mainCamera : Camera.main;
            if (cam == null || !EnsureAssets()) return;
            Vector3 camWorld = cam.transform.position;
            CameraWorld = camWorld;
            var sw = Stopwatch.StartNew();
            int res = PQS.cacheRes;
            foreach (var kv in quads)
            {
                PQ q = kv.Key;
                
                if (q == null || !q.isBuilt || q.isSubdivided || !q.isVisible || !q.gameObject.activeInHierarchy) continue;
                Vector3[] verts = q.verts;
                if (verts == null || verts.Length < PQS.cacheVertCount) continue;
                Transform qt = q.transform;
                Vector3 camLocal = qt.InverseTransformPoint(camWorld);
                // Cheap reject: the quad's corners all far away.
                float span = (verts[PQS.vi(0, 0)] - verts[PQS.vi(res, res)]).magnitude;
                Vector3 mid = verts[PQS.vi(res / 2, res / 2)];
                if ((mid - camLocal).magnitude > span + DropM) { kv.Value.Cells.Clear(); continue; }
                QuadCells qc = kv.Value;
                if (qc.Colors == null)
                {
                    Color32[] cols = q.mesh != null ? q.mesh.colors32 : null;
                    if (cols == null || cols.Length < PQS.cacheVertCount) continue;
                    qc.Colors = cols;
                }
                for (int j = 0; j < res; j++)
                    for (int i = 0; i < res; i++)
                    {
                        Vector3 a = verts[PQS.vi(i, j)], b = verts[PQS.vi(i + 1, j)], c = verts[PQS.vi(i, j + 1)], e = verts[PQS.vi(i + 1, j + 1)];
                        Vector3 centre = (a + e) * 0.5f;
                        float half = 0.5f * (a - e).magnitude;
                        if ((centre - camLocal).magnitude - half > RangeM) continue;
                        int n = Mathf.Clamp(Mathf.CeilToInt((float)((b - a).magnitude / SubM)), 1, 16);
                        for (int sj = 0; sj < n; sj++)
                            for (int si = 0; si < n; si++)
                            {
                                float u0 = (si + 0.5f) / n, v0 = (sj + 0.5f) / n;
                                Vector3 sub = Bilinear(a, b, c, e, u0, v0);
                                if ((sub - camLocal).magnitude - half / n > RangeM) continue;
                                int key = ((j * res + i) << 8) | (sj << 4) | si;
                                if (!qc.Cells.TryGetValue(key, out Cell cell))
                                {
                                    if (sw.Elapsed.TotalMilliseconds > BudgetMs) continue;
                                    cell = Build(q, qc.Colors, a, b, c, e, i, j, si, sj, n);
                                    qc.Cells[key] = cell;
                                }
                                CellsLive++;
                                if (cell.Clumps > 0) Queue(qt.localToWorldMatrix, cell, (cell.Centre - camLocal).magnitude - half / n <= GravelRangeM);
                            }
                    }
                // Now and then, forget sub-cells left far behind.
                if ((Time.frameCount + kv.Key.GetInstanceID()) % 60 == 0 && qc.Cells.Count > 0) Drop(qc, camLocal);
            }
            BuildMs += sw.Elapsed.TotalMilliseconds;
            Flush();
        }

        // ---- building a cell ----

        private static Vector3 Bilinear(Vector3 a, Vector3 b, Vector3 c, Vector3 e, float fx, float fz) =>
            Vector3.Lerp(Vector3.Lerp(a, b, fx), Vector3.Lerp(c, e, fx), fz);

        private static Color32 Bilinear(Color32 a, Color32 b, Color32 c, Color32 e, float fx, float fz) =>
            Color32.Lerp(Color32.Lerp(a, b, fx), Color32.Lerp(c, e, fx), fz);

        private void Drop(QuadCells qc, Vector3 camLocal)
        {
            var gone = new List<int>();
            foreach (var kv in qc.Cells)
                if ((kv.Value.Centre - camLocal).magnitude > DropM) gone.Add(kv.Key);
            foreach (int k in gone) qc.Cells.Remove(k);
        }

        /// <summary>
        /// The clumps of sub-cell (si, sj) of n × n in grid cell (i, j): positions on the quad's own surface, colour and height
        /// band from its vertex colours (what the ground shader draws there), density from the family that band and the
        /// cell's slope give. No terrain-field samples: they cost about half a millisecond each.
        /// </summary>
        private Cell Build(PQ q, Color32[] cols, Vector3 a, Vector3 b, Vector3 c, Vector3 e, int i, int j, int si, int sj, int n)
        {
            var cell = new Cell();
            for (int k = 0; k < cell.Local.Length; k++) { cell.Local[k] = new List<Matrix4x4>(); cell.Tint[k] = new List<Vector4>(); }
            Color32 ca = cols[PQS.vi(i, j)], cb = cols[PQS.vi(i + 1, j)], cc = cols[PQS.vi(i, j + 1)], ce = cols[PQS.vi(i + 1, j + 1)];
            float u0 = (float)si / n, v0 = (float)sj / n, du = 1f / n;
            cell.Centre = Bilinear(a, b, c, e, u0 + 0.5f * du, v0 + 0.5f * du);
            Vector3d origin = q.positionPlanet;
            ulong key = AddressHash.Combine(AddressHash.Combine(AddressHash.Combine(AddressHash.Combine(field.Spec.Seed, (long)Math.Round(origin.x)),
                (long)Math.Round(origin.y)), (long)Math.Round(origin.z)), ((j * 4096 + i) << 8) | (sj << 4) | si);
            var d = new Draw(AddressHash.Combine(key, Pebbles.Version));
            double area = 0.5 * (Vector3.Cross(b - a, c - a).magnitude + Vector3.Cross(b - e, c - e).magnitude) / (n * n);
            Vector3 normal = Vector3.Cross(c - a, b - a).normalized;
            Vector3 centreDir = (Vector3)(origin + (Vector3d)cell.Centre).normalized;
            if (Vector3.Dot(normal, centreDir) < 0) normal = -normal;
            double slope = 1 - Vector3.Dot(normal, centreDir);
            Color32 c0 = Bilinear(ca, cb, cc, ce, u0 + 0.5f * du, v0 + 0.5f * du);
            GroundFamily fam = FamilyAt(c0.a / 255f, slope);
            (double gravel, double pebbles) = Pebbles.Density(fam);
            int nGravel = Count(d, gravel * area * factor), nPebbles = Count(d, pebbles * area * factor);
            bool ocean = field.Spec.HasOcean;
            double sea = sphere.radius;
            for (int m = 0; m < nGravel + nPebbles; m++)
            {
                int kind = m < nGravel ? 0 : 1;
                double fx = d.Uniform(), fz = d.Uniform(), yaw = d.Uniform() * 360, size = 0.75 + 0.5 * d.Uniform(), var = d.Uniform();
                int variant = d.Int(0, Variants - 1);
                float px = u0 + du * (float)fx, pz = v0 + du * (float)fz;
                Vector3 p = Bilinear(a, b, c, e, px, pz);
                Vector3d at = origin + (Vector3d)p;
                if (ocean && at.magnitude < sea) continue; // under the sea
                Vector3 up = Vector3.Slerp((Vector3)at.normalized, normal, 0.7f).normalized;
                Quaternion rot = Quaternion.FromToRotation(Vector3.up, up) * Quaternion.AngleAxis((float)yaw, Vector3.up);
                int slot = kind * Variants + variant;
                cell.Local[slot].Add(Matrix4x4.TRS(p, rot, Vector3.one * (float)size));
                // Stones a little darker than the dust around them, each clump a little different.
                Color32 g = Bilinear(ca, cb, cc, ce, px, pz);
                float shade = (float)(0.55 + 0.5 * var) / 255f;
                cell.Tint[slot].Add(new Vector4(g.r * shade, g.g * shade, g.b * shade, 1));
                cell.Clumps++;
            }
            CellsBuilt++;
            ClumpsBuilt += cell.Clumps;
            return cell;
        }

        /// <summary>A whole number of clumps with the expected value <paramref name="mean"/>.</summary>
        private static int Count(Draw d, double mean)
        {
            int n = (int)Math.Floor(mean);
            return n + (d.Uniform() < mean - n ? 1 : 0);
        }

        /// <summary>The family the ground shader draws here: steep slopes, else the height band (the shader's default limits).</summary>
        private GroundFamily FamilyAt(float band, double slope)
        {
            if (slope > 0.2) return look.Steep;
            if (band < 0.33f) return look.Low;
            if (band > 0.66f) return look.High;
            return look.Mid;
        }

        // ---- drawing ----

        private readonly List<Matrix4x4>[] queued = NewLists<Matrix4x4>();
        private readonly List<Vector4>[] queuedTint = NewLists<Vector4>();

        private static List<T>[] NewLists<T>()
        {
            var l = new List<T>[2 * Variants];
            for (int i = 0; i < l.Length; i++) l[i] = new List<T>(1024);
            return l;
        }

        private void Queue(Matrix4x4 quadToWorld, Cell c, bool gravel)
        {
            for (int k = gravel ? 0 : Variants; k < c.Local.Length; k++)
            {
                List<Matrix4x4> local = c.Local[k];
                for (int m = 0; m < local.Count; m++)
                {
                    Matrix4x4 w = quadToWorld * local[m];
                    if (DebugScale != 1) w = w * Matrix4x4.Scale(Vector3.one * DebugScale);
                    if (queued[k].Count == 0 && k == 0) FirstClumpWorld = w.GetColumn(3);
                    queued[k].Add(w);
                    queuedTint[k].Add(DebugTint ?? c.Tint[k][m]);
                }
            }
        }

        private void Flush()
        {
            if (block == null) block = new MaterialPropertyBlock();
            for (int k = 0; k < queued.Length; k++)
            {
                List<Matrix4x4> list = queued[k];
                for (int start = 0; start < list.Count; start += batch.Length)
                {
                    int count = Math.Min(batch.Length, list.Count - start);
                    list.CopyTo(start, batch, 0, count);
                    queuedTint[k].CopyTo(start, tints, 0, count);
                    block.Clear();
                    block.SetVectorArray("_Tint", tints);
                    Graphics.DrawMeshInstanced(meshes[k], 0, k < Variants ? gravelMaterial : material, batch, count, block, ShadowCastingMode.Off, true, 15);
                    ClumpsDrawn += count;
                }
                list.Clear();
                queuedTint[k].Clear();
            }
        }

        private static bool EnsureAssets()
        {
            if (material != null && meshes != null) return true;
            Shader shader = ShaderLibrary.Get("ProceduralGalaxies/Pebbles");
            if (shader == null || !SystemInfo.supportsInstancing) return false;
            // The bundle must keep the shader's instancing variant (unity/PGShaders GraphicsSettings: Instancing Variants =
            // Keep All); stripped, every draw silently renders nothing.
            material = new Material(shader) { name = "PG pebbles", enableInstancing = true };
            gravelMaterial = new Material(shader) { name = "PG gravel", enableInstancing = true };
            gravelMaterial.SetFloat("_FadeStartM", (float)GravelRangeM - 12);
            gravelMaterial.SetFloat("_FadeEndM", (float)GravelRangeM);
            meshes = new Mesh[2 * Variants];
            for (int kind = 0; kind < 2; kind++)
                for (int v = 0; v < Variants; v++)
                {
                    PebbleMesh pm = Pebbles.Build((PebbleClump)kind, v);
                    int n = pm.VertexCount;
                    var pos = new Vector3[n];
                    var nrm = new Vector3[n];
                    var col = new Color32[n];
                    for (int i = 0; i < n; i++)
                    {
                        pos[i] = new Vector3(pm.Positions[3 * i], pm.Positions[3 * i + 1], pm.Positions[3 * i + 2]);
                        nrm[i] = new Vector3(pm.Normals[3 * i], pm.Normals[3 * i + 1], pm.Normals[3 * i + 2]);
                        byte g = (byte)Mathf.Clamp(pm.Shades[i] * 200f, 0, 255);
                        col[i] = new Color32(g, g, g, 255);
                    }
                    var mesh = new Mesh { name = "PG pebbles " + (PebbleClump)kind + " " + v, vertices = pos, normals = nrm, colors32 = col, triangles = pm.Triangles };
                    mesh.RecalculateBounds();
                    meshes[kind * Variants + v] = mesh;
                }
            return true;
        }
    }
}
