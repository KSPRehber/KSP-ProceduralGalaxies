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
    /// <item>Cost: a quad's cells are walked again only once the camera has moved as far as the nearest range decision
    /// on it could change (every sub-cell's distance to its range, kept from the last walk), so a still camera walks
    /// nothing. World matrices are kept per cell and remade only when the quad's transform changes; the draw pages are
    /// remade only when the drawn cells or a transform change. A still camera costs the draw calls alone.</item>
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

        /// <summary>Clump meshes: kind × variant, gravel first.</summary>
        private const int Slots = 2 * Variants;

        /// <summary>
        /// Taken off the camera's distance to the nearest range decision before a walk is skipped (metres): far more than
        /// a float's rounding at a hundred metres, far less than anything visible.
        /// </summary>
        private const double SlackEpsM = 0.001;

        private sealed class Cell
        {
            public Matrix4x4[] Local, World;
            public Vector4[] Tint;
            public int[] Start;     // per slot, offsets into the arrays; Slots + 1 entries
            public Vector3 Centre;  // in the quad's space
            public int Clumps;
            public Matrix4x4 WorldFor;
            public float WorldScale; // DebugScale the world matrices were made with
            public bool HasWorld;
        }

        /// <summary>A cell drawn this frame, and whether its gravel is.</summary>
        private struct Shown
        {
            public Cell Cell;
            public bool Gravel;
        }

        private sealed class QuadCells
        {
            public readonly Dictionary<int, Cell> Cells = new Dictionary<int, Cell>();
            public Color32[] Colors; // the quad mesh's vertex colours (palette, alpha = height band), read once
            // The quad's grid, read once: each grid cell's centre and half diagonal and its sub-cell count; its sub-cells'
            // centres when it is first near the camera. Index j × res + i.
            public Vector3[] GridCentre;
            public float[] GridHalf;
            public int[] GridN;
            public Vector3[][] SubCentre;
            // The last walk: what it drew, how many built sub-cells were in range, where the camera was, and how far the
            // camera may move from there before any of its decisions could change.
            public List<Shown> Shown = new List<Shown>();
            public int Live;
            public Vector3 ScanAt;
            public double Slack;
            public bool Scanned;
            public Matrix4x4 L2W;
            public bool HasL2W;
        }

        private sealed class Page
        {
            public readonly Matrix4x4[] M = new Matrix4x4[InstancedDraw.PageSize];
            public readonly Vector4[] Tint = new Vector4[InstancedDraw.PageSize];
            public MaterialPropertyBlock Block;
            public int Count;
            public bool Stale = true;
        }

        private sealed class Batch
        {
            public readonly List<Page> Pages = new List<Page>();
            public int Count;

            public void Clear()
            {
                foreach (Page p in Pages) { p.Count = 0; p.Stale = true; }
                Count = 0;
            }

            public void Append(Cell c, int start, int n, Vector4? tint)
            {
                while (n > 0)
                {
                    int at = Count / InstancedDraw.PageSize;
                    if (at == Pages.Count) Pages.Add(new Page());
                    Page p = Pages[at];
                    int k = Math.Min(n, InstancedDraw.PageSize - p.Count);
                    if (k <= 16)
                    {
                        // A cell holds a few clumps per mesh: element by element is cheaper than Array.Copy's checks.
                        for (int i = 0; i < k; i++)
                        {
                            p.M[p.Count + i] = c.World[start + i];
                            p.Tint[p.Count + i] = tint ?? c.Tint[start + i];
                        }
                    }
                    else
                    {
                        Array.Copy(c.World, start, p.M, p.Count, k);
                        if (tint.HasValue)
                            for (int i = 0; i < k; i++) p.Tint[p.Count + i] = tint.Value;
                        else Array.Copy(c.Tint, start, p.Tint, p.Count, k);
                    }
                    p.Count += k;
                    p.Stale = true;
                    Count += k;
                    start += k;
                    n -= k;
                }
            }
        }

        [NonSerialized] private TerrainField field;
        [NonSerialized] private GroundLook look;
        [NonSerialized] private string slotName;

        private static Mesh[] meshes;          // [kind * Variants + variant], shared by every slot
        private static Material material, gravelMaterial;
        private static readonly int TintId = Shader.PropertyToID("_Tint");

        private readonly Dictionary<PQ, QuadCells> quads = new Dictionary<PQ, QuadCells>();
        private bool allowed;
        private float factor;
        private EventVoid.OnEvent settingsHandler;

        // Drawing: the quads drawn last frame (in the dictionary's order), the pages made from them, and what they were made with.
        private readonly Batch[] batches = NewBatches();
        private List<QuadCells> drawn = new List<QuadCells>(), drawnNow = new List<QuadCells>();
        private bool pagesValid;
        private float pagesScale = 1;
        private Vector4? pagesTint;
        private readonly Stopwatch frame = new Stopwatch();

        // Scratch, reused.
        private List<Shown> shownScratch = new List<Shown>();
        private readonly List<int> gone = new List<int>();
        private readonly List<Matrix4x4>[] groupM = NewLists<Matrix4x4>();
        private readonly List<Vector4>[] groupTint = NewLists<Vector4>();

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

        private void ClearAll()
        {
            quads.Clear();
            drawn.Clear();
            foreach (Batch b in batches) b.Clear();
            pagesValid = false;
        }

        private void LateUpdate()
        {
            ClumpsDrawn = 0;
            CellsLive = 0;
            if (!allowed || field == null || look == null || quads.Count == 0 || !HighLogic.LoadedSceneIsFlight || MapView.MapIsEnabled)
            {
                pagesValid = false;
                return;
            }
            Camera cam = FlightCamera.fetch != null ? FlightCamera.fetch.mainCamera : Camera.main;
            if (cam == null || !EnsureAssets())
            {
                pagesValid = false;
                return;
            }
            Vector3 camWorld = cam.transform.position;
            CameraWorld = camWorld;
            frame.Reset();
            frame.Start();
            int res = PQS.cacheRes;
            bool changed = !pagesValid || DebugScale != pagesScale || !SameTint(DebugTint, pagesTint);
            drawnNow.Clear();
            foreach (KeyValuePair<PQ, QuadCells> kv in quads)
            {
                PQ q = kv.Key;
                QuadCells qc = kv.Value;
                if (q == null || !q.isBuilt || q.isSubdivided || !q.isVisible || !q.gameObject.activeInHierarchy) continue;
                Vector3[] verts = q.verts;
                if (verts == null || verts.Length < PQS.cacheVertCount) continue;
                Transform qt = q.transform;
                Vector3 camLocal = qt.InverseTransformPoint(camWorld);
                // Cheap reject: the quad's corners all far away.
                float span = (verts[PQS.vi(0, 0)] - verts[PQS.vi(res, res)]).magnitude;
                Vector3 mid = verts[PQS.vi(res / 2, res / 2)];
                if ((mid - camLocal).magnitude > span + DropM)
                {
                    Forget(qc);
                    continue;
                }
                if (qc.Colors == null)
                {
                    Color32[] cols = q.mesh != null ? q.mesh.colors32 : null;
                    if (cols == null || cols.Length < PQS.cacheVertCount) continue;
                    qc.Colors = cols;
                }
                Matrix4x4 l2w = qt.localToWorldMatrix;
                if (!qc.HasL2W || !InstancedDraw.Same(ref l2w, ref qc.L2W))
                {
                    qc.L2W = l2w;
                    qc.HasL2W = true;
                    changed = true;
                }
                // Walk the quad's cells again only if the camera has moved far enough in it to change what the last walk drew.
                if (!qc.Scanned || (camLocal - qc.ScanAt).magnitude >= qc.Slack)
                    if (Scan(q, qc, verts, camLocal)) changed = true;
                CellsLive += qc.Live;
                // Now and then, forget sub-cells left far behind.
                if ((Time.frameCount + q.GetInstanceID()) % 60 == 0 && qc.Cells.Count > 0) Drop(qc, camLocal);
                if (qc.Shown.Count > 0) drawnNow.Add(qc);
            }
            if (!changed && !SameQuads(drawnNow, drawn)) changed = true;
            List<QuadCells> t = drawn;
            drawn = drawnNow;
            drawnNow = t;
            if (changed) Rebuild();
            BuildMs += frame.Elapsed.TotalMilliseconds;
            frame.Stop();
            Flush();
        }

        private static bool SameTint(Vector4? a, Vector4? b) => a.HasValue == b.HasValue && (!a.HasValue || a.Value == b.Value);

        private static bool SameQuads(List<QuadCells> a, List<QuadCells> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++) if (!ReferenceEquals(a[i], b[i])) return false;
            return true;
        }

        private static void Forget(QuadCells qc)
        {
            if (qc.Cells.Count > 0) qc.Cells.Clear();
            qc.Shown.Clear();
            qc.Live = 0;
            qc.Scanned = false;
        }

        // ---- walking a quad's cells ----

        /// <summary>
        /// Finds the quad's sub-cells within <see cref="RangeM"/> of the camera (building missing ones within the frame's
        /// budget) and which of them draw their gravel, and how far the camera may move before any of these decisions could
        /// change: the least distance between a decision's value and its limit. True if what it draws changed.
        /// </summary>
        private bool Scan(PQ q, QuadCells qc, Vector3[] verts, Vector3 camLocal)
        {
            int res = PQS.cacheRes;
            if (qc.GridCentre == null) ReadGrid(qc, verts, res);
            double slack = double.MaxValue;
            bool complete = true;
            int live = 0;
            List<Shown> now = shownScratch;
            now.Clear();
            for (int j = 0; j < res; j++)
                for (int i = 0; i < res; i++)
                {
                    int g = j * res + i;
                    float half = qc.GridHalf[g];
                    float dGrid = (qc.GridCentre[g] - camLocal).magnitude - half;
                    slack = Math.Min(slack, Math.Abs(dGrid - RangeM));
                    if (dGrid > RangeM) continue;
                    int n = qc.GridN[g];
                    Vector3[] subs = qc.SubCentre[g] ?? (qc.SubCentre[g] = SubCentres(verts, i, j, n));
                    float subHalf = half / n;
                    for (int sj = 0; sj < n; sj++)
                        for (int si = 0; si < n; si++)
                        {
                            float dSub = (subs[sj * n + si] - camLocal).magnitude - subHalf;
                            slack = Math.Min(slack, Math.Abs(dSub - RangeM));
                            if (dSub > RangeM) continue;
                            int key = (g << 8) | (sj << 4) | si;
                            if (!qc.Cells.TryGetValue(key, out Cell cell))
                            {
                                if (frame.Elapsed.TotalMilliseconds > BudgetMs)
                                {
                                    complete = false;
                                    continue;
                                }
                                Vector3 a = verts[PQS.vi(i, j)], b = verts[PQS.vi(i + 1, j)], c = verts[PQS.vi(i, j + 1)], e = verts[PQS.vi(i + 1, j + 1)];
                                cell = Build(q, qc.Colors, a, b, c, e, i, j, si, sj, n);
                                qc.Cells[key] = cell;
                            }
                            live++;
                            if (cell.Clumps == 0) continue;
                            float dGravel = (cell.Centre - camLocal).magnitude - subHalf;
                            slack = Math.Min(slack, Math.Abs(dGravel - GravelRangeM));
                            now.Add(new Shown { Cell = cell, Gravel = dGravel <= GravelRangeM });
                        }
                }
            qc.Live = live;
            qc.ScanAt = camLocal;
            qc.Scanned = true;
            qc.Slack = complete ? slack - SlackEpsM : 0; // cut short by the budget: walk again next frame
            if (SameShown(now, qc.Shown)) return false;
            shownScratch = qc.Shown;
            qc.Shown = now;
            return true;
        }

        private static bool SameShown(List<Shown> a, List<Shown> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
                if (!ReferenceEquals(a[i].Cell, b[i].Cell) || a[i].Gravel != b[i].Gravel) return false;
            return true;
        }

        /// <summary>Each grid cell's centre, half diagonal and sub-cell count (the quad's vertices do not change until it is rebuilt).</summary>
        private static void ReadGrid(QuadCells qc, Vector3[] verts, int res)
        {
            qc.GridCentre = new Vector3[res * res];
            qc.GridHalf = new float[res * res];
            qc.GridN = new int[res * res];
            qc.SubCentre = new Vector3[res * res][];
            for (int j = 0; j < res; j++)
                for (int i = 0; i < res; i++)
                {
                    Vector3 a = verts[PQS.vi(i, j)], b = verts[PQS.vi(i + 1, j)], e = verts[PQS.vi(i + 1, j + 1)];
                    int g = j * res + i;
                    qc.GridCentre[g] = (a + e) * 0.5f;
                    qc.GridHalf[g] = 0.5f * (a - e).magnitude;
                    qc.GridN[g] = Mathf.Clamp(Mathf.CeilToInt((float)((b - a).magnitude / SubM)), 1, 16);
                }
        }

        private static Vector3[] SubCentres(Vector3[] verts, int i, int j, int n)
        {
            Vector3 a = verts[PQS.vi(i, j)], b = verts[PQS.vi(i + 1, j)], c = verts[PQS.vi(i, j + 1)], e = verts[PQS.vi(i + 1, j + 1)];
            var subs = new Vector3[n * n];
            for (int sj = 0; sj < n; sj++)
                for (int si = 0; si < n; si++)
                {
                    float u0 = (si + 0.5f) / n, v0 = (sj + 0.5f) / n;
                    subs[sj * n + si] = Bilinear(a, b, c, e, u0, v0);
                }
            return subs;
        }

        private void Drop(QuadCells qc, Vector3 camLocal)
        {
            gone.Clear();
            foreach (KeyValuePair<int, Cell> kv in qc.Cells)
                if ((kv.Value.Centre - camLocal).magnitude > DropM) gone.Add(kv.Key);
            foreach (int k in gone) qc.Cells.Remove(k);
        }

        // ---- building a cell ----

        private static Vector3 Bilinear(Vector3 a, Vector3 b, Vector3 c, Vector3 e, float fx, float fz) =>
            Vector3.Lerp(Vector3.Lerp(a, b, fx), Vector3.Lerp(c, e, fx), fz);

        private static Color32 Bilinear(Color32 a, Color32 b, Color32 c, Color32 e, float fx, float fz) =>
            Color32.Lerp(Color32.Lerp(a, b, fx), Color32.Lerp(c, e, fx), fz);

        /// <summary>
        /// The clumps of sub-cell (si, sj) of n × n in grid cell (i, j): positions on the quad's own surface, colour and height
        /// band from its vertex colours (what the ground shader draws there), density from the family that band and the
        /// cell's slope give. No terrain-field samples: they cost about half a millisecond each.
        /// </summary>
        private Cell Build(PQ q, Color32[] cols, Vector3 a, Vector3 b, Vector3 c, Vector3 e, int i, int j, int si, int sj, int n)
        {
            var cell = new Cell();
            for (int k = 0; k < Slots; k++) { groupM[k].Clear(); groupTint[k].Clear(); }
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
                groupM[slot].Add(Matrix4x4.TRS(p, rot, Vector3.one * (float)size));
                // Stones a little darker than the dust around them, each clump a little different.
                Color32 g = Bilinear(ca, cb, cc, ce, px, pz);
                float shade = (float)(0.55 + 0.5 * var) / 255f;
                groupTint[slot].Add(new Vector4(g.r * shade, g.g * shade, g.b * shade, 1));
                cell.Clumps++;
            }
            // Packed by slot, each slot's clumps in the order they were made.
            cell.Start = new int[Slots + 1];
            cell.Local = new Matrix4x4[cell.Clumps];
            cell.Tint = new Vector4[cell.Clumps];
            int at0 = 0;
            for (int k = 0; k < Slots; k++)
            {
                cell.Start[k] = at0;
                groupM[k].CopyTo(cell.Local, at0);
                groupTint[k].CopyTo(cell.Tint, at0);
                at0 += groupM[k].Count;
            }
            cell.Start[Slots] = at0;
            CellsBuilt++;
            ClumpsBuilt += cell.Clumps;
            return cell;
        }

        /// <summary>A whole number of clumps with the expected value <paramref name="mean"/>.</summary>
        private static int Count(Draw d, double mean)
        {
            // The draw is taken by value (a copy), as it always was: the clumps depend on it.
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

        private static Batch[] NewBatches()
        {
            var b = new Batch[Slots];
            for (int i = 0; i < b.Length; i++) b[i] = new Batch();
            return b;
        }

        private static List<T>[] NewLists<T>()
        {
            var l = new List<T>[Slots];
            for (int i = 0; i < l.Length; i++) l[i] = new List<T>(64);
            return l;
        }

        /// <summary>
        /// Remakes the draw pages from the drawn quads' cells, in the order the frame walked them: per slot, every cell's
        /// clumps (gravel only where the cell draws its gravel).
        /// </summary>
        private void Rebuild()
        {
            foreach (Batch b in batches) b.Clear();
            float scale = DebugScale;
            Vector4? tint = DebugTint;
            foreach (QuadCells qc in drawn)
            {
                List<Shown> shown = qc.Shown;
                for (int s = 0; s < shown.Count; s++)
                {
                    Cell c = shown[s].Cell;
                    EnsureWorld(c, ref qc.L2W, scale);
                    for (int k = shown[s].Gravel ? 0 : Variants; k < Slots; k++)
                    {
                        int start = c.Start[k], n = c.Start[k + 1] - start;
                        if (n > 0) batches[k].Append(c, start, n, tint);
                    }
                }
            }
            if (batches[0].Count > 0) FirstClumpWorld = batches[0].Pages[0].M[0].GetColumn(3);
            pagesValid = true;
            pagesScale = scale;
            pagesTint = tint;
        }

        /// <summary>The cell's world matrices for the quad's transform: just the translations when only that moved.</summary>
        private static void EnsureWorld(Cell cell, ref Matrix4x4 l2w, float scale)
        {
            if (cell.HasWorld && cell.WorldScale == scale && InstancedDraw.Same(ref cell.WorldFor, ref l2w)) return;
            bool turned = !cell.HasWorld || cell.WorldScale != scale || !InstancedDraw.SameTurn(ref cell.WorldFor, ref l2w);
            if (cell.World == null) cell.World = new Matrix4x4[cell.Local.Length];
            for (int m = 0; m < cell.Local.Length; m++)
            {
                if (turned)
                {
                    Matrix4x4 w = l2w * cell.Local[m];
                    if (scale != 1) w = w * Matrix4x4.Scale(Vector3.one * scale);
                    cell.World[m] = w;
                    continue;
                }
                // The same as the full product's translation (a scale adds none).
                Matrix4x4 local = cell.Local[m];
                Vector3 t = l2w.MultiplyPoint3x4(new Vector3(local.m03, local.m13, local.m23));
                cell.World[m].m03 = t.x;
                cell.World[m].m13 = t.y;
                cell.World[m].m23 = t.z;
            }
            cell.WorldFor = l2w;
            cell.WorldScale = scale;
            cell.HasWorld = true;
        }

        private void Flush()
        {
            for (int k = 0; k < Slots; k++)
            {
                Batch b = batches[k];
                Material mat = k < Variants ? gravelMaterial : material;
                for (int pi = 0; pi < b.Pages.Count; pi++)
                {
                    Page p = b.Pages[pi];
                    if (p.Count == 0) break;
                    if (p.Block == null) p.Block = new MaterialPropertyBlock();
                    if (p.Stale)
                    {
                        p.Block.Clear();
                        InstancedDraw.SetVectorArray(p.Block, TintId, p.Tint, p.Count);
                        p.Stale = false;
                    }
                    Graphics.DrawMeshInstanced(meshes[k], 0, mat, p.M, p.Count, p.Block, ShadowCastingMode.Off, true, 15);
                    ClumpsDrawn += p.Count;
                }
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
