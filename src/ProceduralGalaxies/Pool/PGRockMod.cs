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
    /// Rock fields on a pool slot (looks phase B5 step 7): rocks from fist-sized cobbles to 3 m boulders in clustered
    /// fields (<see cref="Rocks"/>, <see cref="RockField"/>), drawn instanced around the camera on the finest terrain with
    /// our rock shader. Built like the pebbles (<see cref="PGPebbleMod"/>):
    /// <list type="bullet">
    /// <item>Only on max-level quads. Each class has its own build cells (12, 32, 64 m: sub-cells of the quad's grid
    /// cells) within its range (80, 250, 600 m); cells are built within a time budget per frame and dropped once well
    /// out of range. Each class's cells split into a smaller and a larger half, each drawn to the range of its largest
    /// rock; the shader dithers every rock out over the last 30 % of its own range, so nothing pops.</item>
    /// <item>A cell's rocks come from a hash of the quad's position, the cell and the surface seed. They stand on the
    /// triangle PQS draws there (read from the quad's own index buffer), anchored to the quad's transform; each turns at
    /// random, leans most of the way to the ground's slope, and sinks by what its lean lifts off the ground.</item>
    /// <item>Density: the ground family the shader blends there (vertex alpha and slope), the slope and the bulge (rims
    /// and crests) from the quad's vertices, the field at the cell, and the biome from one terrain-field sample per quad
    /// corner (shared with the neighbours, blended across the quad): none on dune fields, lava lakes, glowing lava or
    /// under the sea. Colour: the terrain palette under each rock, each rock its own brightness.</item>
    /// <item>Drawing: world matrices are kept per cell and remade only when the quad's transform changes (just the
    /// translation when only that moved); the per-mesh batches are remade only for a class whose drawn cells changed.
    /// At most <see cref="MaxInstances"/> are drawn. Rocks and boulders cast shadows when the body-shadows setting is on;
    /// cobbles only receive them.</item>
    /// <item>Follows Planet Scatter and its factor like <see cref="PGScatterMod"/> and the pebbles; slots with rock
    /// fields leave the stock-boulder scatter off (<see cref="Covers"/>). Without the rock shader (an older bundle) the
    /// rocks draw in plain colour with the pebble shader; without either, none.</item>
    /// <item>Colliders (the Settings tab's "Rock collisions"): rocks and boulders near loaded vessels get convex
    /// colliders, built beside the drawing in <c>PGRockMod.Colliders.cs</c>.</item>
    /// </list>
    /// </summary>
    public sealed partial class PGRockMod : PQSMod
    {
        /// <summary>After the pebbles (52); it only reads built quads.</summary>
        public const int ModOrder = 53;

        internal const string ShaderName = "ProceduralGalaxies/Rocks";

        /// <summary>Plain colour, instanced, dithered: what draws the rocks when the bundle has no rock shader.</summary>
        private const string FallbackShaderName = "ProceduralGalaxies/Pebbles";

        /// <summary>Most rocks drawn at once, all classes (a field covering every range on rocky ground draws about 6 500).</summary>
        internal const int MaxInstances = 8000;

        /// <summary>Main-thread time spent building per frame, at most (milliseconds).</summary>
        private const double BudgetMs = 0.8;

        /// <summary>Cells farther than their class range plus this are dropped (hysteresis).</summary>
        private const double DropExtraM = 60;

        /// <summary>A quad's cells are walked again once the camera has moved this far in it (metres).</summary>
        private const float RescanM = 2;

        /// <summary>Quads whose cells are walked per frame, at most (each walk is a few hundred grid cells per class).</summary>
        private const int MaxScansPerFrame = 2;

        /// <summary>Most rocks in one cell, whatever the density scale.</summary>
        private const int MaxPerCell = 2048;

        /// <summary>Largest random lean beyond the ground's slope, degrees.</summary>
        private const float MaxLeanDeg = 6;

        private const int Classes = Rocks.Classes;
        private const int Meshes = Rocks.MeshesPerClass;
        private const int Bins = 2;
        private const int Groups = Bins * Meshes;
        private const int PageSize = 1023;

        // Dev (agent bridge): scale every density; put the stock boulders back for comparison.
        internal static float DebugDensity = 1;
        internal static bool ReplaceStockBoulders = true;

        private sealed class Cell
        {
            public Vector3 Centre; // in the quad's space
            public float Half;
            public int Count;
            public Matrix4x4[] Local, World;
            public Vector4[] Tint, Fade;
            public int[] Start; // per group (bin × mesh), offsets into the arrays; Groups + 1 entries
            public Matrix4x4 WorldFor;
            public bool HasWorld;
            public int Shown; // bit per bin: drawn this frame
            public int ColStamp; // the last collider walk that wanted this cell
        }

        private sealed class QuadData
        {
            public readonly Dictionary<int, Cell> Cells = new Dictionary<int, Cell>();
            public readonly List<Cell>[] Live = { new List<Cell>(), new List<Cell>(), new List<Cell>() };
            public bool Prepared, BiomeDone, ScanDone;
            public Color32[] Colors;   // the quad mesh's vertex colours: palette, alpha = height band
            public float[] Bulge;      // per vertex: height above the mean of its neighbours, per metre of grid spacing
            public byte[] Diagonal;    // per grid cell: 1 = the a–e diagonal, 2 = b–c, 0 = unknown (a–e assumed)
            public float[] Glow;       // per vertex, UV4.x (glowing worlds only)
            public readonly float[] Biome = { float.NaN, float.NaN, float.NaN, float.NaN }; // corners (0,0) (res,0) (0,res) (res,res)
            public Vector3 ScanAt, CamLocal;
            public Matrix4x4 L2W;
            public bool HasL2W;
            public PQ Quad;
            public int ScannedFrame = -1;
            // Colliders (PGRockMod.Colliders.cs): the cells near vessels, by the same keys as Cells (the drawn cell when
            // there is one), how many live colliders stand on this quad, and the quad's part of every rock's key.
            public readonly Dictionary<int, Cell> ColCells = new Dictionary<int, Cell>();
            public int Colliders;
            public ulong OriginKey;
            public bool HasOriginKey;
        }

        private sealed class Page
        {
            public readonly Matrix4x4[] M = new Matrix4x4[PageSize];
            public readonly Vector4[] Tint = new Vector4[PageSize];
            public readonly Vector4[] Fade = new Vector4[PageSize];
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

            public void Append(Cell c, int start, int n)
            {
                while (n > 0)
                {
                    int at = Count / PageSize;
                    if (at == Pages.Count) Pages.Add(new Page());
                    Page p = Pages[at];
                    int k = Math.Min(n, PageSize - p.Count);
                    Array.Copy(c.World, start, p.M, p.Count, k);
                    Array.Copy(c.Tint, start, p.Tint, p.Count, k);
                    Array.Copy(c.Fade, start, p.Fade, p.Count, k);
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
        [NonSerialized] private RockField rockField;
        [NonSerialized] private string slotName;
        [NonSerialized] private GroundFamily rockFamily, dustFamily;
        [NonSerialized] private Texture2D rockTex, rockNrm, dustTex;

        private static Mesh[][] meshes; // [class][mesh], shared by every slot
        private static Material material;

        /// <summary>Ground dust on the rocks' upward faces, 0–1 (taste).</summary>
        internal const float DustCover = 0.3f;
        private static bool fallback, assetsFailed;
        private static int[] decodeI, decodeJ; // vertex index -> grid (i, j), for PQS.cacheRes
        private static int decodeRes = -1;

        private static readonly int TintId = Shader.PropertyToID("_Tint"), FadeId = Shader.PropertyToID("_Fade"), CamId = Shader.PropertyToID("_PGCamPos");
        private static readonly int RockTexId = Shader.PropertyToID("_RockTex"), RockNrmId = Shader.PropertyToID("_RockNrm"), DustTexId = Shader.PropertyToID("_DustTex");
        private static readonly int GroundTileId = Shader.PropertyToID("_GroundTileM"), ContrastId = Shader.PropertyToID("_Contrast"), GrainId = Shader.PropertyToID("_Grain");
        private static readonly int FadeStartId = Shader.PropertyToID("_FadeStartM"), FadeEndId = Shader.PropertyToID("_FadeEndM");

        private readonly Dictionary<PQ, QuadData> quads = new Dictionary<PQ, QuadData>();
        private readonly Dictionary<(long, long, long), float> corners = new Dictionary<(long, long, long), float>();
        private readonly Batch[][] batches = NewBatches();
        private readonly bool[] dirty = { true, true, true };
        private readonly int[] cappedBy = new int[Classes];
        private readonly List<QuadData> drawable = new List<QuadData>();
        private List<Cell> scratchLive = new List<Cell>();
        private readonly List<int> gone = new List<int>();
        private readonly List<int> triScratch = new List<int>(2048);
        private readonly List<Vector4> uvScratch = new List<Vector4>(400);
        private readonly List<Matrix4x4>[] groupM = NewLists<Matrix4x4>();
        private readonly List<Vector4>[] groupTint = NewLists<Vector4>(), groupFade = NewLists<Vector4>();
        private readonly Stopwatch build = new Stopwatch();
        private int drawSignature, drawCount;
        private bool allowed, shadows, texturesSet;
        private float factor;
        private EventVoid.OnEvent settingsHandler;
        private EventData<GameScenes>.OnEvent sceneHandler;

        // Readouts for dev tools.
        [NonSerialized] public long CellsBuilt, RocksBuilt, BiomeSamples;

        /// <summary>Dev readout: the range of each density input over the cells built so far (GET /scatter).</summary>
        internal sealed class InputStats
        {
            public readonly double[] Min = new double[7], Max = new double[7];
            public long N, NaN;
            public static readonly string[] Names = { "ground", "biome", "field", "slope", "bulge", "areaM2", "mean" };

            public InputStats() => Reset();

            public void Reset()
            {
                N = NaN = 0;
                for (int i = 0; i < 7; i++) { Min[i] = double.MaxValue; Max[i] = double.MinValue; }
            }

            public void Add(params double[] v)
            {
                N++;
                for (int i = 0; i < v.Length; i++)
                {
                    if (double.IsNaN(v[i])) { NaN++; continue; }
                    if (v[i] < Min[i]) Min[i] = v[i];
                    if (v[i] > Max[i]) Max[i] = v[i];
                }
            }
        }

        [NonSerialized] internal readonly InputStats Inputs = new InputStats();
        [NonSerialized] public double BuildMs, FrameMs;
        [NonSerialized] public readonly int[] Drawn = new int[Classes];
        [NonSerialized] public int CellsLive, Batches;

        /// <summary>Rocks left out of the last batches by <see cref="MaxInstances"/>.</summary>
        public int Capped => cappedBy[0] + cappedBy[1] + cappedBy[2];
        public bool UsingFallback => fallback;
        public string RockFamily => look != null ? rockFamily.ToString() : null;
        public string DustFamily => look != null ? dustFamily.ToString() : null;
        public bool TexturesReady => rockTex != null;
        public int TrackedQuads => quads.Count;

        public override void OnSetup()
        {
            base.OnSetup();
            ReadSettings();
        }

        private void OnEnable()
        {
            settingsHandler = OnSettingsApplied;
            GameEvents.OnGameSettingsApplied.Add(settingsHandler);
            sceneHandler = OnSceneLoadRequested;
            GameEvents.onGameSceneLoadRequested.Add(sceneHandler);
        }

        private void OnDisable()
        {
            if (settingsHandler != null) GameEvents.OnGameSettingsApplied.Remove(settingsHandler);
            if (sceneHandler != null) GameEvents.onGameSceneLoadRequested.Remove(sceneHandler);
            ReleaseAllColliders(); // parked, or the body's objects switched off
        }

        private void OnDestroy() => ReleaseAllColliders();

        /// <summary>
        /// Whether rock fields will draw on <paramref name="f"/>'s slot, so its stock-boulder scatter can stay off: an
        /// instancing GPU and either rock shader (Planet Scatter off hides both alike).
        /// </summary>
        internal static bool Covers(TerrainField f) =>
            f != null && ReplaceStockBoulders && SystemInfo.supportsInstancing &&
            (ShaderLibrary.Get(ShaderName) != null || ShaderLibrary.Get(FallbackShaderName) != null);

        /// <summary>The surface to scatter on (null: none). Called by the re-skinner before the sphere is rebuilt.</summary>
        internal void Configure(TerrainField f, string name)
        {
            ClearAll();
            ForgetSkips(); // a new surface: none of its rocks has met a vessel yet
            field = f;
            slotName = name;
            look = f != null ? GroundLook.For(f.Spec) : null;
            rockField = f != null ? new RockField(f.Spec.Seed) : null;
            if (look != null)
            {
                // Rock faces wear the body's steep-ground family (cliff, scree or basalt); the dust on them is the flat
                // family that carries the most rocks.
                rockFamily = look.Steep;
                dustFamily = look.Mid;
                if (Rocks.FamilyWeight(look.High) > Rocks.FamilyWeight(dustFamily)) dustFamily = look.High;
                if (Rocks.FamilyWeight(look.Low) > Rocks.FamilyWeight(dustFamily)) dustFamily = look.Low;
            }
            rockTex = rockNrm = dustTex = null;
            texturesSet = false;
            ReadSettings();
            if (look != null)
                Log.Info("Rocks: " + name + " has rock fields (families " + look.Low + "/" + look.Mid + "/" + look.High + "/" + look.Steep +
                         ", rocks wear " + rockFamily + ", dust " + dustFamily + "; scatter " + (allowed ? "on" : "off") + ")");
        }

        /// <summary>Forgets every rock and collider but keeps the quads (dev: after a density change).</summary>
        internal void Reset() => ForgetRocks();

        private void ReadSettings()
        {
            allowed = GameSettings.PLANET_SCATTER;
            factor = GameSettings.PLANET_SCATTER_FACTOR;
            shadows = GameSettings.CELESTIAL_BODIES_CAST_SHADOWS;
        }

        private void OnSettingsApplied()
        {
            float was = factor;
            bool wasAllowed = allowed;
            ReadSettings();
            if (allowed != wasAllowed || Math.Abs(factor - was) > 1e-4f) ForgetRocks();
        }

        public override void OnQuadBuilt(PQ quad)
        {
            if (field == null || quad == null || quad.subdivision < sphere.maxLevel) return;
            ColliderQuadBuilt(quad);
            quads[quad] = new QuadData(); // (re)built: its cells start over
            MarkAllDirty();
        }

        public override void OnQuadDestroy(PQ quad)
        {
            // The quad goes back to PQS's pool and may come back anywhere: its colliders leave it first.
            if (quad != null && quads.TryGetValue(quad, out QuadData qd)) ReleaseQuadColliders(qd);
            if (quad != null && quads.Remove(quad)) MarkAllDirty();
        }

        public override void OnSphereReset() => ClearAll();

        public override void OnSphereInactive() => ClearAll();

        private void ClearAll()
        {
            ReleaseAllColliders();
            quads.Clear();
            corners.Clear();
            foreach (Batch[] bs in batches) foreach (Batch b in bs) b.Clear();
            for (int c = 0; c < Classes; c++) cappedBy[c] = 0;
            drawable.Clear();
            drawSignature = drawCount = 0;
            MarkAllDirty();
        }

        /// <summary>
        /// Forgets every built rock cell and collider but keeps the quads the PQS has built, so the rocks come back at once
        /// with the new settings. ClearAll also forgets the quads, which only come back when the PQS rebuilds them (when
        /// the vessel moves well away): a density or scatter-factor change in flight used to leave the ground bare.
        /// </summary>
        private void ForgetRocks()
        {
            ReleaseAllColliders();
            foreach (QuadData qd in quads.Values) if (qd != null) Forget(qd);
            foreach (Batch[] bs in batches) foreach (Batch b in bs) b.Clear();
            for (int c = 0; c < Classes; c++) cappedBy[c] = 0;
            drawable.Clear();
            drawSignature = drawCount = 0;
            MarkAllDirty();
        }

        private void MarkAllDirty()
        {
            for (int c = 0; c < Classes; c++) dirty[c] = true;
        }

        // ---- the frame ----

        private void LateUpdate()
        {
            UpdateColliders(); // around vessels, not the camera, and in map view too
            DrawColliderShapes();
            for (int c = 0; c < Classes; c++) Drawn[c] = 0;
            CellsLive = 0;
            Batches = 0;
            if (!allowed || field == null || look == null || quads.Count == 0 || !HighLogic.LoadedSceneIsFlight || MapView.MapIsEnabled) return;
            Camera cam = FlightCamera.fetch != null ? FlightCamera.fetch.mainCamera : Camera.main;
            if (cam == null || !EnsureAssets()) return;
            var sw = Stopwatch.StartNew();
            Vector3 camWorld = cam.transform.position;
            int res = PQS.cacheRes;
            float reach = (float)(Rocks.RangeM(RockClass.Boulder) + DropExtraM);

            drawable.Clear();
            int signature = 0;
            foreach (KeyValuePair<PQ, QuadData> kv in quads)
            {
                PQ q = kv.Key;
                QuadData qd = kv.Value;
                if (q == null || !q.isBuilt || q.isSubdivided || !q.isVisible || !q.gameObject.activeInHierarchy) continue;
                Vector3[] verts = q.verts;
                if (verts == null || verts.Length < PQS.cacheVertCount) continue;
                Transform qt = q.transform;
                Vector3 camLocal = qt.InverseTransformPoint(camWorld);
                // Cheap reject: the whole quad far away. Its cells go.
                float span = (verts[PQS.vi(0, 0)] - verts[PQS.vi(res, res)]).magnitude;
                if ((verts[PQS.vi(res / 2, res / 2)] - camLocal).magnitude > span + reach)
                {
                    if (qd.Cells.Count > 0) Forget(qd);
                    continue;
                }
                if (!qd.Prepared)
                {
                    if (sw.Elapsed.TotalMilliseconds > BudgetMs) continue;
                    build.Start();
                    bool ok = Prepare(q, qd);
                    build.Stop();
                    if (!ok) continue;
                }
                if (!BiomeReady(q, qd, sw)) continue;
                // M1-VERIFY: near the ground KSP's frame turns with the planet, so a max-level quad's transform changes only
                // on a floating-origin shift (translation only: cheap). If it turned every frame, every class would be
                // remade every frame (about 5 000 matrix products); GET /scatter's frameMs shows it.
                Matrix4x4 l2w = qt.localToWorldMatrix;
                if (!qd.HasL2W || !Same(ref l2w, ref qd.L2W))
                {
                    qd.L2W = l2w;
                    qd.HasL2W = true;
                    MarkAllDirty();
                }
                qd.CamLocal = camLocal;
                qd.Quad = q;
                drawable.Add(qd);
                signature += q.GetInstanceID() * 7919 ^ 0x5bd1e995;
            }
            // Walk the cells of at most a few quads a frame: those never walked (or cut short by the budget) first, then
            // those the camera has moved farthest in. Walking every quad at once each time the camera moves would spike.
            for (int s = 0; s < MaxScansPerFrame; s++)
            {
                QuadData next = null;
                float best = RescanM * RescanM;
                foreach (QuadData qd in drawable)
                {
                    if (qd.ScannedFrame == Time.frameCount) continue;
                    float moved = qd.ScanDone ? (qd.CamLocal - qd.ScanAt).sqrMagnitude : float.MaxValue;
                    if (moved > best) { best = moved; next = qd; }
                }
                if (next == null) break;
                next.ScannedFrame = Time.frameCount;
                Scan(next.Quad, next, next.CamLocal, sw);
            }
            foreach (QuadData qd in drawable) Visibility(qd);
            if (signature != drawSignature || drawable.Count != drawCount)
            {
                drawSignature = signature;
                drawCount = drawable.Count;
                MarkAllDirty();
            }
            for (int c = 0; c < Classes; c++)
                if (dirty[c]) Rebuild(c);
            Flush(camWorld);
            BuildMs += build.Elapsed.TotalMilliseconds;
            build.Reset();
            FrameMs = sw.Elapsed.TotalMilliseconds;
        }

        /// <summary>Which half-classes of each live cell are within their range (bit per bin); a change rebuilds the class.</summary>
        private void Visibility(QuadData qd)
        {
            for (int c = 0; c < Classes; c++)
            {
                var rc = (RockClass)c;
                float small = fallback ? (float)Rocks.RangeM(rc) : (float)Rocks.DrawRangeM(rc, Rocks.ClassSplitM(rc));
                float large = (float)Rocks.RangeM(rc);
                List<Cell> live = qd.Live[c];
                for (int k = 0; k < live.Count; k++)
                {
                    Cell cell = live[k];
                    float dist = (cell.Centre - qd.CamLocal).magnitude - cell.Half;
                    int shown = (dist <= small ? 1 : 0) | (dist <= large ? 2 : 0);
                    if (shown != cell.Shown)
                    {
                        cell.Shown = shown;
                        dirty[c] = true;
                    }
                }
                CellsLive += live.Count;
            }
        }

        private void Forget(QuadData qd)
        {
            qd.Cells.Clear();
            foreach (List<Cell> l in qd.Live) l.Clear();
            qd.ScanDone = false;
            MarkAllDirty();
        }

        // ---- preparing a quad ----

        /// <summary>
        /// Reads what every cell of a quad needs once: vertex colours, each vertex's bulge, which diagonal each grid cell's
        /// triangles take (from the quad's own index buffer), and the glow channel on glowing worlds.
        /// </summary>
        private bool Prepare(PQ q, QuadData qd)
        {
            Mesh mesh = q.mesh;
            Color32[] cols = mesh != null ? mesh.colors32 : null;
            if (cols == null || cols.Length < PQS.cacheVertCount) return false;
            int res = PQS.cacheRes;
            EnsureDecode(res, q.verts.Length);
            Vector3[] verts = q.verts;
            Vector3d origin = q.positionPlanet;
            double r0 = sphere.radius;
            var h = new float[verts.Length];
            for (int j = 0; j <= res; j++)
                for (int i = 0; i <= res; i++)
                {
                    int k = PQS.vi(i, j);
                    h[k] = (float)((origin + (Vector3d)verts[k]).magnitude - r0);
                }
            // Bulge: how far a vertex stands above the mean of its (up to four) neighbours, per metre of grid spacing.
            float spacing = Math.Max(0.01f, (verts[PQS.vi(1, 0)] - verts[PQS.vi(0, 0)]).magnitude);
            var bulge = new float[verts.Length];
            for (int j = 0; j <= res; j++)
                for (int i = 0; i <= res; i++)
                {
                    float sum = 0;
                    int n = 0;
                    if (i > 0) { sum += h[PQS.vi(i - 1, j)]; n++; }
                    if (i < res) { sum += h[PQS.vi(i + 1, j)]; n++; }
                    if (j > 0) { sum += h[PQS.vi(i, j - 1)]; n++; }
                    if (j < res) { sum += h[PQS.vi(i, j + 1)]; n++; }
                    int k = PQS.vi(i, j);
                    bulge[k] = n > 0 ? (h[k] - sum / n) / spacing : 0;
                }
            // Each grid cell's diagonal, from the triangles PQS draws.
            // M1-VERIFY: PQ meshes index their vertices as PQS.vi(i, j) (as q.verts and the vertex colours do), and an
            // interior grid cell is two triangles sharing one diagonal. Edge cells stitched to a coarser neighbour may have
            // neither; they keep 0 and use the a–e split.
            var diag = new byte[res * res];
            triScratch.Clear();
            mesh.GetTriangles(triScratch, 0);
            for (int t = 0; t + 2 < triScratch.Count; t += 3)
                for (int k = 0; k < 3; k++)
                {
                    int u = triScratch[t + k], w = triScratch[t + (k + 1) % 3];
                    if (u >= decodeI.Length || w >= decodeI.Length || decodeI[u] < 0 || decodeI[w] < 0) continue;
                    int di = decodeI[u] - decodeI[w], dj = decodeJ[u] - decodeJ[w];
                    if ((di != 1 && di != -1) || (dj != 1 && dj != -1)) continue;
                    int ci = Math.Min(decodeI[u], decodeI[w]), cj = Math.Min(decodeJ[u], decodeJ[w]);
                    diag[cj * res + ci] = (byte)(di == dj ? 1 : 2);
                }
            float[] glow = null;
            if (field.Spec.Glows)
            {
                uvScratch.Clear();
                mesh.GetUVs(3, uvScratch);
                if (uvScratch.Count >= PQS.cacheVertCount)
                {
                    glow = new float[uvScratch.Count];
                    for (int k = 0; k < glow.Length; k++) glow[k] = uvScratch[k].x;
                }
            }
            qd.Colors = cols;
            qd.Bulge = bulge;
            qd.Diagonal = diag;
            qd.Glow = glow;
            qd.Prepared = true;
            return true;
        }

        private static void EnsureDecode(int res, int count)
        {
            if (decodeRes == res && decodeI != null && decodeI.Length >= count) return;
            int n = Math.Max(count, PQS.cacheVertCount);
            decodeI = new int[n];
            decodeJ = new int[n];
            for (int k = 0; k < n; k++) decodeI[k] = decodeJ[k] = -1;
            for (int j = 0; j <= res; j++)
                for (int i = 0; i <= res; i++)
                {
                    int k = PQS.vi(i, j);
                    if (k < 0 || k >= n) continue;
                    decodeI[k] = i;
                    decodeJ[k] = j;
                }
            decodeRes = res;
        }

        /// <summary>
        /// The biome weight at the quad's four corners: one terrain-field sample each, shared with the neighbouring quads,
        /// taken within the frame's budget. False until all four are known.
        /// </summary>
        private bool BiomeReady(PQ q, QuadData qd, Stopwatch sw)
        {
            if (qd.BiomeDone) return true;
            int res = PQS.cacheRes;
            Vector3[] verts = q.verts;
            Vector3d origin = q.positionPlanet;
            for (int k = 0; k < 4; k++)
            {
                if (!float.IsNaN(qd.Biome[k])) continue;
                Vector3d at = origin + (Vector3d)verts[PQS.vi((k & 1) != 0 ? res : 0, (k & 2) != 0 ? res : 0)];
                var key = ((long)Math.Round(at.x), (long)Math.Round(at.y), (long)Math.Round(at.z));
                if (!corners.TryGetValue(key, out float w))
                {
                    if (sw.Elapsed.TotalMilliseconds > BudgetMs) return false;
                    build.Start();
                    Vector3d dir = at.normalized;
                    SurfaceSample s = field.Sample(dir.x, dir.y, dir.z);
                    w = (float)Rocks.BiomeWeight(field.CategoryOf(s.Biome));
                    build.Stop();
                    BiomeSamples++;
                    if (corners.Count > 20000) corners.Clear();
                    corners[key] = w;
                }
                qd.Biome[k] = w;
            }
            qd.BiomeDone = true;
            return true;
        }

        // ---- walking a quad's cells ----

        /// <summary>
        /// Finds each class's cells within its range on the quad, building missing ones within the budget, and drops cells
        /// left well behind. A class whose live cells changed is rebuilt for drawing.
        /// </summary>
        private void Scan(PQ q, QuadData qd, Vector3 camLocal, Stopwatch sw)
        {
            int res = PQS.cacheRes;
            Vector3[] verts = q.verts;
            bool done = true;
            for (int c = 0; c < Classes; c++)
            {
                var rc = (RockClass)c;
                float range = (float)Rocks.RangeM(rc), cellM = (float)Rocks.CellM(rc);
                scratchLive.Clear();
                for (int j = 0; j < res; j++)
                    for (int i = 0; i < res; i++)
                    {
                        Vector3 a = verts[PQS.vi(i, j)], b = verts[PQS.vi(i + 1, j)], cc = verts[PQS.vi(i, j + 1)], e = verts[PQS.vi(i + 1, j + 1)];
                        Vector3 centre = (a + e) * 0.5f;
                        float half = 0.5f * (a - e).magnitude;
                        if ((centre - camLocal).magnitude - half > range) continue;
                        int n = Mathf.Clamp(Mathf.CeilToInt((b - a).magnitude / cellM), 1, 16);
                        for (int sj = 0; sj < n; sj++)
                            for (int si = 0; si < n; si++)
                            {
                                Vector3 sub = Bilinear(a, b, cc, e, (si + 0.5f) / n, (sj + 0.5f) / n);
                                if ((sub - camLocal).magnitude - half / n > range) continue;
                                int key = (((c * res + j) * res + i) << 8) | (sj << 4) | si;
                                if (!qd.Cells.TryGetValue(key, out Cell cell))
                                {
                                    if (sw.Elapsed.TotalMilliseconds > BudgetMs) { done = false; continue; }
                                    build.Start();
                                    cell = Build(q, qd, rc, i, j, si, sj, n, a, b, cc, e);
                                    build.Stop();
                                    qd.Cells[key] = cell;
                                }
                                if (cell.Count > 0) scratchLive.Add(cell);
                            }
                    }
                if (!SameCells(scratchLive, qd.Live[c]))
                {
                    List<Cell> old = qd.Live[c];
                    qd.Live[c] = scratchLive;
                    scratchLive = old;
                    dirty[c] = true;
                }
            }
            // Forget cells left well behind.
            gone.Clear();
            foreach (KeyValuePair<int, Cell> kv in qd.Cells)
            {
                int c = (kv.Key >> 8) / (res * res);
                if ((kv.Value.Centre - camLocal).magnitude - kv.Value.Half > Rocks.RangeM((RockClass)c) + DropExtraM) gone.Add(kv.Key);
            }
            foreach (int k in gone) qd.Cells.Remove(k);
            qd.ScanAt = camLocal;
            qd.ScanDone = done;
        }

        private static bool SameCells(List<Cell> a, List<Cell> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++) if (!ReferenceEquals(a[i], b[i])) return false;
            return true;
        }

        // ---- building a cell ----

        private static Vector3 Bilinear(Vector3 a, Vector3 b, Vector3 c, Vector3 e, float fx, float fz) =>
            Vector3.Lerp(Vector3.Lerp(a, b, fx), Vector3.Lerp(c, e, fx), fz);

        /// <summary>
        /// The triangle PQS draws at (fx, fz) of a grid cell with corners a (i, j), b (i+1, j), c (i, j+1), e (i+1, j+1),
        /// split along <paramref name="diag"/>: its vertex indices and the point's weights on them.
        /// </summary>
        private static void OnTriangle(byte diag, float fx, float fz, int a, int b, int c, int e,
                                       out int v0, out int v1, out int v2, out float w0, out float w1, out float w2)
        {
            if (diag == 2)
            {
                if (fx + fz <= 1) { v0 = a; v1 = b; v2 = c; w0 = 1 - fx - fz; w1 = fx; w2 = fz; }
                else { v0 = e; v1 = c; v2 = b; w0 = fx + fz - 1; w1 = 1 - fx; w2 = 1 - fz; }
                return;
            }
            if (fx >= fz) { v0 = a; v1 = b; v2 = e; w0 = 1 - fx; w1 = fx - fz; w2 = fz; }
            else { v0 = a; v1 = c; v2 = e; w0 = 1 - fz; w1 = fz - fx; w2 = fx; }
        }

        /// <summary>A triangle's normal, turned to face away from the planet centre.</summary>
        private static Vector3 FaceNormal(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 outward)
        {
            Vector3 n = Vector3.Cross(p1 - p0, p2 - p0).normalized;
            return Vector3.Dot(n, outward) < 0 ? -n : n;
        }

        /// <summary>
        /// The rocks of class <paramref name="rc"/> in sub-cell (si, sj) of n × n in grid cell (i, j), grouped by half-class
        /// and mesh. Density from the ground at the sub-cell's centre; each rock on the triangle drawn under it. The
        /// colliders build the same cells (the same rocks) without counting them in the drawing's readouts.
        /// </summary>
        private Cell Build(PQ q, QuadData qd, RockClass rc, int i, int j, int si, int sj, int n, Vector3 a, Vector3 b, Vector3 c3, Vector3 e, bool stats = true)
        {
            var cell = new Cell();
            int res = PQS.cacheRes;
            float du = 1f / n, u0 = si * du, v0 = sj * du, uc = u0 + 0.5f * du, vc = v0 + 0.5f * du;
            cell.Centre = Bilinear(a, b, c3, e, uc, vc);
            cell.Half = 0.5f * (a - e).magnitude / n;
            Vector3[] verts = q.verts;
            Color32[] cols = qd.Colors;
            Vector3d origin = q.positionPlanet;
            int vA = PQS.vi(i, j), vB = PQS.vi(i + 1, j), vC = PQS.vi(i, j + 1), vE = PQS.vi(i + 1, j + 1);
            byte diag = qd.Diagonal[j * res + i];

            // The ground at the centre: slope and band on its triangle, bulge from the corners, biome across the quad.
            OnTriangle(diag, uc, vc, vA, vB, vC, vE, out int t0, out int t1, out int t2, out float w0, out float w1, out float w2);
            Vector3 centreP = verts[t0] * w0 + verts[t1] * w1 + verts[t2] * w2;
            Vector3d centreAt = origin + (Vector3d)centreP;
            Vector3 radial = (Vector3)centreAt.normalized;
            Vector3 normal = FaceNormal(verts[t0], verts[t1], verts[t2], radial);
            double slope = 1 - Vector3.Dot(normal, radial);
            double band = (cols[t0].a * w0 + cols[t1].a * w1 + cols[t2].a * w2) / 255.0;
            double bulge = 0.25 * (qd.Bulge[vA] + qd.Bulge[vB] + qd.Bulge[vC] + qd.Bulge[vE]);
            double gu = (i + uc) / res, gv = (j + vc) / res;
            double biome = (qd.Biome[0] * (1 - gu) + qd.Biome[1] * gu) * (1 - gv) + (qd.Biome[2] * (1 - gu) + qd.Biome[3] * gu) * gv;
            if (qd.Glow != null && Math.Max(Math.Max(qd.Glow[vA], qd.Glow[vB]), Math.Max(qd.Glow[vC], qd.Glow[vE])) > 0.05f) biome = 0;
            double ground = Rocks.GroundWeight(look, band, slope);
            double fieldAt = rockField.At(centreAt.x, centreAt.y, centreAt.z);
            double area = 0.5 * (Vector3.Cross(b - a, c3 - a).magnitude + Vector3.Cross(b - e, c3 - e).magnitude) / (n * n);
            double mean = Rocks.Density(rc, ground, biome, fieldAt, slope, bulge) * area * factor * DebugDensity;
            if (stats) Inputs.Add(ground, biome, fieldAt, slope, bulge, area, mean);

            ulong key = AddressHash.Combine(AddressHash.Combine(AddressHash.Combine(AddressHash.Combine(field.Spec.Seed, (long)Math.Round(origin.x)),
                (long)Math.Round(origin.y)), (long)Math.Round(origin.z)), ((((long)rc * 4096 + j) * 4096 + i) << 8) | (long)(sj << 4) | (long)si);
            var d = new Draw(AddressHash.Combine(key, Rocks.Version));
            int count = Math.Min(MaxPerCell, CountOf(ref d, mean));
            for (int g = 0; g < Groups; g++) { groupM[g].Clear(); groupTint[g].Clear(); groupFade[g].Clear(); }
            bool ocean = field.Spec.HasOcean;
            double sea = sphere.radius;
            double split = Rocks.ClassSplitM(rc);
            for (int m = 0; m < count; m++)
            {
                // Fixed draw order: position, size, yaw, lean, stretch, brightness, mesh, texture offset.
                double fx = d.Uniform(), fz = d.Uniform(), us = d.Uniform(), yaw = d.Uniform() * 360, leanDir = d.Uniform() * 360, lean = d.Uniform();
                double sx = d.Range(0.85, 1.2), sy = d.Range(0.8, 1.15), sz = d.Range(0.85, 1.2), bright = d.Uniform(), pick = d.Uniform(), seed = d.Uniform();
                float px = u0 + du * (float)fx, pz = v0 + du * (float)fz;
                OnTriangle(diag, px, pz, vA, vB, vC, vE, out t0, out t1, out t2, out w0, out w1, out w2);
                Vector3 p = verts[t0] * w0 + verts[t1] * w1 + verts[t2] * w2;
                Vector3d at = origin + (Vector3d)p;
                if (ocean && at.magnitude < sea) continue; // under the sea
                Vector3 radialP = (Vector3)at.normalized;
                Vector3 tn = FaceNormal(verts[t0], verts[t1], verts[t2], radialP);
                double size = Rocks.Size(rc, us);
                // Up: most of the way to the slope, then a small random lean.
                Vector3 up = Vector3.Slerp(radialP, tn, 0.75f).normalized;
                Vector3 across = Vector3.Cross(up, Mathf.Abs(up.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
                Vector3 axis = Quaternion.AngleAxis((float)leanDir, up) * across;
                up = Quaternion.AngleAxis((float)lean * MaxLeanDeg, axis) * up;
                Quaternion rot = Quaternion.FromToRotation(Vector3.up, up) * Quaternion.AngleAxis((float)yaw, Vector3.up);
                // Sunk by what the lean lifts off the ground at the rim, so no side floats.
                float cosA = Mathf.Clamp(Vector3.Dot(up, tn), 0.5f, 1f);
                float tanA = Mathf.Sqrt(1 - cosA * cosA) / cosA;
                float rim = 0.5f * (float)(size * Math.Max(sx, sz));
                Vector3 pos = p - up * (rim * tanA);
                var scale = new Vector3((float)(size * sx), (float)(size * sy), (float)(size * sz));
                // Colour: the palette under the rock, at this rock's brightness (the shader recovers the ground's from a).
                float br = (float)(0.62 + 0.5 * bright);
                float r = (cols[t0].r * w0 + cols[t1].r * w1 + cols[t2].r * w2) / 255f;
                float gr = (cols[t0].g * w0 + cols[t1].g * w1 + cols[t2].g * w2) / 255f;
                float bl = (cols[t0].b * w0 + cols[t1].b * w1 + cols[t2].b * w2) / 255f;
                float range = (float)Rocks.DrawRangeM(rc, size);
                int group = (size >= split ? Meshes : 0) + Rocks.PickMesh(rc, pick);
                groupM[group].Add(Matrix4x4.TRS(pos, rot, scale));
                groupTint[group].Add(new Vector4(r * br, gr * br, bl * br, br));
                groupFade[group].Add(new Vector4(0.7f * range, range, (float)size, (float)seed));
            }
            int total = 0;
            for (int g = 0; g < Groups; g++) total += groupM[g].Count;
            cell.Count = total;
            cell.Start = new int[Groups + 1];
            cell.Local = new Matrix4x4[total];
            cell.World = new Matrix4x4[total];
            cell.Tint = new Vector4[total];
            cell.Fade = new Vector4[total];
            int k = 0;
            for (int g = 0; g < Groups; g++)
            {
                cell.Start[g] = k;
                groupM[g].CopyTo(cell.Local, k);
                groupTint[g].CopyTo(cell.Tint, k);
                groupFade[g].CopyTo(cell.Fade, k);
                k += groupM[g].Count;
            }
            cell.Start[Groups] = k;
            if (stats)
            {
                CellsBuilt++;
                RocksBuilt += total;
            }
            return cell;
        }

        /// <summary>A whole number of rocks with the expected value <paramref name="mean"/>.</summary>
        private static int CountOf(ref Draw d, double mean)
        {
            if (!(mean > 0)) { d.Uniform(); return 0; }
            int n = (int)Math.Floor(mean);
            return n + (d.Uniform() < mean - n ? 1 : 0);
        }

        // ---- drawing ----

        private static Batch[][] NewBatches()
        {
            var b = new Batch[Classes][];
            for (int c = 0; c < Classes; c++)
            {
                b[c] = new Batch[Meshes];
                for (int m = 0; m < Meshes; m++) b[c][m] = new Batch();
            }
            return b;
        }

        private static List<T>[] NewLists<T>()
        {
            var l = new List<T>[Groups];
            for (int i = 0; i < l.Length; i++) l[i] = new List<T>(64);
            return l;
        }

        /// <summary>Remakes a class's batches from the drawn half-classes of every drawable quad's live cells.</summary>
        private void Rebuild(int c)
        {
            Batch[] bs = batches[c];
            foreach (Batch b in bs) b.Clear();
            int others = 0;
            for (int o = 0; o < Classes; o++)
                if (o != c) foreach (Batch b in batches[o]) others += b.Count;
            int room = Math.Max(0, MaxInstances - others), added = 0, capped = 0;
            foreach (QuadData qd in drawable)
            {
                List<Cell> live = qd.Live[c];
                for (int k = 0; k < live.Count; k++)
                {
                    Cell cell = live[k];
                    if (cell.Shown == 0) continue;
                    EnsureWorld(cell, ref qd.L2W);
                    for (int bin = 0; bin < Bins; bin++)
                    {
                        if ((cell.Shown & (1 << bin)) == 0) continue;
                        for (int m = 0; m < Meshes; m++)
                        {
                            int g = bin * Meshes + m, s = cell.Start[g], n = cell.Start[g + 1] - s;
                            if (n == 0) continue;
                            if (added + n > room) { capped += n; continue; }
                            bs[m].Append(cell, s, n);
                            added += n;
                        }
                    }
                }
            }
            dirty[c] = false;
            cappedBy[c] = capped;
        }

        /// <summary>The cell's world matrices for the quad's transform: just the translations when only that moved.</summary>
        private static void EnsureWorld(Cell cell, ref Matrix4x4 l2w)
        {
            if (cell.HasWorld && Same(ref cell.WorldFor, ref l2w)) return;
            bool turned = !cell.HasWorld || !SameTurn(ref cell.WorldFor, ref l2w);
            for (int k = 0; k < cell.Count; k++)
            {
                if (turned)
                {
                    cell.World[k] = l2w * cell.Local[k];
                    continue;
                }
                Matrix4x4 local = cell.Local[k];
                Vector3 t = l2w.MultiplyPoint3x4(new Vector3(local.m03, local.m13, local.m23));
                cell.World[k].m03 = t.x;
                cell.World[k].m13 = t.y;
                cell.World[k].m23 = t.z;
            }
            cell.WorldFor = l2w;
            cell.HasWorld = true;
        }

        private static bool Same(ref Matrix4x4 a, ref Matrix4x4 b) =>
            a.m03 == b.m03 && a.m13 == b.m13 && a.m23 == b.m23 && SameTurn(ref a, ref b) &&
            a.m30 == b.m30 && a.m31 == b.m31 && a.m32 == b.m32 && a.m33 == b.m33;

        private static bool SameTurn(ref Matrix4x4 a, ref Matrix4x4 b) =>
            a.m00 == b.m00 && a.m01 == b.m01 && a.m02 == b.m02 && a.m10 == b.m10 && a.m11 == b.m11 && a.m12 == b.m12 &&
            a.m20 == b.m20 && a.m21 == b.m21 && a.m22 == b.m22;

        private void Flush(Vector3 camWorld)
        {
            if (!fallback && !texturesSet)
            {
                // The slot's ground textures arrive from the texture worker; until then the shader's grey defaults show.
                bool r = GroundMaterials.TryGetFamily(rockFamily, out rockTex, out rockNrm);
                bool g = GroundMaterials.TryGetFamily(dustFamily, out dustTex, out _);
                if (r && g)
                {
                    texturesSet = true;
                    foreach (Batch[] bs in batches) foreach (Batch b in bs) foreach (Page p in b.Pages) p.Stale = true;
                }
            }
            for (int c = 0; c < Classes; c++)
            {
                var rc = (RockClass)c;
                // Cobbles only receive shadows: there are many, and their shadows are a few centimetres.
                ShadowCastingMode cast = shadows && !fallback && rc != RockClass.Cobble ? ShadowCastingMode.On : ShadowCastingMode.Off;
                for (int m = 0; m < Meshes; m++)
                {
                    Batch b = batches[c][m];
                    for (int pi = 0; pi < b.Pages.Count; pi++)
                    {
                        Page p = b.Pages[pi];
                        if (p.Count == 0) break;
                        if (p.Block == null) p.Block = new MaterialPropertyBlock();
                        if (p.Stale)
                        {
                            p.Block.Clear();
                            p.Block.SetVectorArray(TintId, p.Tint);
                            p.Block.SetVectorArray(FadeId, p.Fade);
                            if (fallback)
                            {
                                float range = (float)Rocks.RangeM(rc);
                                p.Block.SetFloat(FadeStartId, 0.75f * range);
                                p.Block.SetFloat(FadeEndId, range);
                            }
                            else
                            {
                                if (rockTex != null) p.Block.SetTexture(RockTexId, rockTex);
                                if (rockNrm != null) p.Block.SetTexture(RockNrmId, rockNrm);
                                if (dustTex != null) p.Block.SetTexture(DustTexId, dustTex);
                                p.Block.SetFloat(GroundTileId, (float)look.TileM);
                                p.Block.SetFloat(ContrastId, (float)look.Contrast);
                                p.Block.SetFloat(GrainId, (float)look.Grain);
                            }
                            p.Stale = false;
                        }
                        p.Block.SetVector(CamId, camWorld);
                        Graphics.DrawMeshInstanced(meshes[c][m], 0, material, p.M, p.Count, p.Block, cast, true, 15);
                        Drawn[c] += p.Count;
                        Batches++;
                    }
                }
            }
        }

        private static bool EnsureAssets()
        {
            if (material != null && meshes != null) return true;
            if (assetsFailed) return false;
            // The bundle must keep the shaders' instancing variants (unity/PGShaders GraphicsSettings: Instancing Variants =
            // Keep All); stripped, every draw silently renders nothing.
            Shader shader = ShaderLibrary.Get(ShaderName);
            fallback = shader == null;
            if (shader == null) shader = ShaderLibrary.Get(FallbackShaderName);
            if (shader == null || !SystemInfo.supportsInstancing)
            {
                assetsFailed = true;
                Log.Warn("Rocks: no " + ShaderName + " or " + FallbackShaderName + " shader, or no GPU instancing; no rock fields.");
                return false;
            }
            if (fallback) Log.Warn("Rocks: no " + ShaderName + " in the shader bundle; rocks drawn in plain colour.");
            material = new Material(shader) { name = "PG rocks", enableInstancing = true };
            // Less dust on top than the shader's default (0.55): rocks of half a metre read as ground under it, and the owner
            // hit them "like invisible things" (2026-12-05).
            if (material.HasProperty("_DustCover")) material.SetFloat("_DustCover", DustCover);
            // Cobbles use the coarser meshes; rocks and boulders share the finer ones.
            var made = new Dictionary<int, Mesh[]>();
            meshes = new Mesh[Classes][];
            for (int c = 0; c < Classes; c++)
            {
                int detail = Rocks.MeshDetail((RockClass)c);
                if (!made.TryGetValue(detail, out Mesh[] set))
                {
                    set = new Mesh[Meshes];
                    for (int s = 0; s < Rocks.Shapes; s++)
                        for (int v = 0; v < Rocks.VariantsPerShape; v++)
                            set[s * Rocks.VariantsPerShape + v] = ToMesh(Rocks.Build((RockShape)s, v, detail), "PG rock " + (RockShape)s + " " + v + " f" + detail);
                    made[detail] = set;
                }
                meshes[c] = set;
            }
            return true;
        }

        private static Mesh ToMesh(RockMesh rm, string name)
        {
            int n = rm.VertexCount;
            var pos = new Vector3[n];
            var nrm = new Vector3[n];
            var col = new Color32[n];
            for (int i = 0; i < n; i++)
            {
                pos[i] = new Vector3(rm.Positions[3 * i], rm.Positions[3 * i + 1], rm.Positions[3 * i + 2]);
                nrm[i] = new Vector3(rm.Normals[3 * i], rm.Normals[3 * i + 1], rm.Normals[3 * i + 2]);
                byte g = (byte)Mathf.Clamp(rm.Shades[i] * 200f, 0, 255); // both shaders read r × 255/200
                col[i] = new Color32(g, g, g, 255);
            }
            var mesh = new Mesh { name = name, vertices = pos, normals = nrm, colors32 = col, triangles = rm.Triangles };
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
