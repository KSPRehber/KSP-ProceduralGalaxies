using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.PhysicsFixes;
using ProceduralGalaxies.UI;
using UnityEngine;

namespace ProceduralGalaxies.Pool
{
    /// <summary>
    /// Rock colliders (looks B5 step 7; the owner asked for "bigger than tiny rocks collideable with a setting"). The
    /// Settings tab's "Rock collisions" (<see cref="NavigatorSettings.RockCollisions"/>, per install) picks Off, Boulders
    /// (1.2 m and up) or Rocks and boulders (0.4 m and up, the default); cobbles and pebbles never collide.
    /// <list type="bullet">
    /// <item>Where: every rock at or above the size within <see cref="RockColliders.CreateRangeM"/> (150 m) of a loaded,
    /// unpacked vessel on this body (an EVA kerbal or a second rover counts, not the camera), released once every loaded
    /// vessel there is beyond <see cref="RockColliders.DropRangeM"/> (180 m). Packed vessels keep the colliders already
    /// around them but get no new ones, so time warp on rails does not release and remake them (a remade rock touching a
    /// vessel would be skipped). The rocks are the drawn ones: the same cells (<c>Build</c>), from the drawing's cache
    /// when it has them. Rocks are drawn only with Planet Scatter on, so only then do they collide. Map view does not
    /// stop them.</item>
    /// <item>Shape: one convex <see cref="MeshCollider"/> per rock from its mesh's coarse hull (Core
    /// <see cref="RockColliders.Hull"/>, at most 48 vertices, unit size; built once on a worker thread), the rock's own
    /// local matrix as its transform, so the hull scales, turns, leans and sinks with the drawn rock.</item>
    /// <item>Like the ground: a child of the quad's transform (it moves with the quad through floating-origin shifts,
    /// as the quad's own collider does), the quad's layer (15, Local Scenery) and the quad collider's physics
    /// material.</item>
    /// <item>Reload safety: before a collider is made, its bounds (plus <see cref="RockColliders.OverlapMarginM"/>) are
    /// tested against the bounds of every loaded vessel's parts on this body, packed or not (colliders, and mesh renderers
    /// for the raycast wheels and legs). On overlap the rock is skipped, and stays skipped while that vessel stays loaded
    /// on this body (the visit), so a rock a vessel was saved in, landed in before the setting was on, or met after a
    /// density change never throws it.</item>
    /// <item>Cost: a walk lists the rocks near the vessels when one has moved <see cref="ColliderRescanM"/> or anything
    /// changed; their colliders are made nearest first within <see cref="ColliderBudgetMs"/> a frame (at least a few), at
    /// most <see cref="MaxColliders"/> live. Colliders are pooled per mesh (no cooking after the first use of a pooled
    /// one, no garbage per frame); idle ones wait under one inactive root outside every body.</item>
    /// <item>FarColliderGuard: idle colliders are under no body, live ones only on a body within its enable distance;
    /// this code never switches a collider's <c>enabled</c> off (it hides them by moving them under the inactive root),
    /// and switches it on when it takes one from the pool, in case the guard switched it off on a far body.</item>
    /// </list>
    /// </summary>
    public sealed partial class PGRockMod
    {
        /// <summary>
        /// Main-thread time spent making colliders per frame, at most (milliseconds), past the first few; and readying
        /// quads and cells during a walk, past the first few.
        /// </summary>
        private const double ColliderBudgetMs = 0.5;

        /// <summary>Colliders made and cells built per frame even past the budget.</summary>
        private const int MinCreatesPerFrame = 4, MinCellBuildsPerFrame = 2;

        /// <summary>A walk runs again once a vessel has moved this far on the body (metres).</summary>
        private const float ColliderRescanM = 4;

        /// <summary>A max-level quad built this close to a vessel (centre to vessel, metres) makes the next frame walk.</summary>
        private const float QuadReachM = 2000;

        /// <summary>A vessel's list of part colliders and renderers is read again after this long (seconds), or when its part count changes.</summary>
        private const float PartBoundsRefreshS = 2;

        /// <summary>A vessel whose root is farther than the create range plus this from every unpacked vessel is not tested (metres).</summary>
        private const float ShapeReachM = 300;

        /// <summary>A loaded vessel with no part colliders holds back rocks around it for this long (seconds), then counts as clear.</summary>
        private const float UnreadyHoldS = 5;

        /// <summary>
        /// Most live colliders on one slot. A dense field on flat rocky ground has about 1 700 rocks and boulders within
        /// 150 m of a vessel; crater rays on rough ground can have 4 700. Past the cap new colliders wait for room, nearest
        /// first, so the farthest rocks go without until the vessel moves on and colliders behind it are released.
        /// </summary>
        internal const int MaxColliders = 4000;

        /// <summary>A pooled collider: its objects and, while live, which rock it stands for.</summary>
        private sealed class RockCollider
        {
            public GameObject Go;
            public Transform T;
            public MeshCollider Col;
            public int Mesh;
            public ulong Key;
            public QuadData Qd;
            public int Stamp;
        }

        /// <summary>A loaded vessel's part bounds (colliders and mesh renderers), read at most once a frame.</summary>
        private sealed class VesselShape
        {
            public Vessel V;
            public readonly List<Collider> Colliders = new List<Collider>();
            public readonly List<Renderer> Renderers = new List<Renderer>();
            public readonly List<Bounds> Boxes = new List<Bounds>();
            public Bounds All;
            public int Parts = -1;
            public float Read, EmptySince = -1;
            public bool Unready;
        }

        private enum Placed { Made, Skipped, Postponed }

        /// <summary>A rock that may get a collider: listed by a walk, made nearest first over the following frames.</summary>
        private struct Candidate
        {
            public float D;
            public ulong Key;
            public PQ Q;
            public QuadData Qd;
            public Matrix4x4 Local;
            public int Mesh;
        }

        private sealed class ByDistance : IComparer<Candidate>
        {
            public static readonly ByDistance Instance = new ByDistance();

            public int Compare(Candidate a, Candidate b) => a.D.CompareTo(b.D);
        }

        // Shared by every slot: the hulls, and idle colliders by mesh.
        private static Task<RockHull[]> hullJob;
        private static Mesh[] hullMeshes;

        /// <summary>Each hull's highest point above the ground, unit mesh (for <see cref="RockColliders.StandsClear"/>).</summary>
        private static float[] hullTop;

        /// <summary>The exposed height a rock needs for a collider, metres (dev: POST /rocks {minExposed}).</summary>
        internal static float MinExposedM = (float)RockColliders.MinExposedM;

        /// <summary>Releases every collider and walks again (after a rule change).</summary>
        internal void RefreshColliders()
        {
            ReleaseAllColliders();
            colDirty = true;
        }

        /// <summary>
        /// Draws every live rock collider within <see cref="ShapeViewM"/> of the camera as a translucent green hull, for
        /// comparing collision shapes with the drawn rocks (Settings, Ground card; this session only, owner 2026-12-05).
        /// </summary>
        internal static bool ShowColliderShapes;

        private const float ShapeViewM = 80;
        private static Material shapeMaterial;

        private void DrawColliderShapes()
        {
            if (!ShowColliderShapes || live.Count == 0 || hullMeshes == null || !HighLogic.LoadedSceneIsFlight || MapView.MapIsEnabled) return;
            Camera cam = FlightCamera.fetch != null ? FlightCamera.fetch.mainCamera : Camera.main;
            if (cam == null) return;
            if (shapeMaterial == null)
            {
                // Unity's own debug shader, always in a build: plain colour with settable blending, culling and depth.
                Shader s = Shader.Find("Hidden/Internal-Colored");
                if (s == null) return;
                shapeMaterial = new Material(s) { name = "PG rock collider shapes", hideFlags = HideFlags.HideAndDontSave };
                shapeMaterial.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                shapeMaterial.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                shapeMaterial.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Off);
                shapeMaterial.SetInt("_ZWrite", 0);
                shapeMaterial.SetInt("_ZTest", (int)UnityEngine.Rendering.CompareFunction.Always);
                shapeMaterial.SetColor("_Color", new Color(0.1f, 1f, 0.35f, 0.35f));
            }
            Vector3 eye = cam.transform.position;
            float r2 = ShapeViewM * ShapeViewM;
            foreach (RockCollider rc in live.Values)
            {
                if (rc == null || rc.T == null || rc.Mesh < 0 || rc.Mesh >= hullMeshes.Length) continue;
                if ((rc.T.position - eye).sqrMagnitude > r2) continue;
                Graphics.DrawMesh(hullMeshes[rc.Mesh], rc.T.localToWorldMatrix, shapeMaterial, 15);
            }
        }
        private static Vector3[][] hullPoints;
        private static bool hullsFailed;
        private static GameObject idleRoot;
        private static readonly Stack<RockCollider>[] idle = NewIdle();
        private static readonly List<Collider> colliderScratch = new List<Collider>(16);
        private static readonly List<Renderer> rendererScratch = new List<Renderer>(16);

        private readonly Dictionary<ulong, RockCollider> live = new Dictionary<ulong, RockCollider>();
        private readonly Dictionary<ulong, Vessel> skipped = new Dictionary<ulong, Vessel>();
        // Vessels the colliders are kept around: the unpacked ones (which also get new colliders) first, then the packed.
        private readonly List<Vessel> colTargets = new List<Vessel>(), scanTargets = new List<Vessel>();
        private readonly List<Vector3> scanAt = new List<Vector3>();
        private readonly Dictionary<Vessel, VesselShape> shapeOf = new Dictionary<Vessel, VesselShape>();
        private readonly List<VesselShape> shapeList = new List<VesselShape>();
        private readonly List<Vessel> shapeGone = new List<Vessel>();
        private readonly List<ulong> keyScratch = new List<ulong>(256);
        private readonly List<Candidate> candidates = new List<Candidate>(256);
        private readonly Stopwatch colWatch = new Stopwatch();
        private Vector3[] targetWorld = new Vector3[4], targetLocal = new Vector3[4];
        private int shapesFrame = -1, colStamp, colBuilds, colMakers, scanMakers = -1, pendingAt;
        private RockColliderLevel colLevel = RockColliderLevel.Off;
        private bool colDirty = true, walked, colComplete;
        [NonSerialized] private CelestialBody body;
        [NonSerialized] private PhysicMaterial groundMaterial;
        [NonSerialized] private bool groundMaterialRead;

        // Readouts for dev tools (GET /scatter).
        [NonSerialized] public long CollidersBuilt, CollidersSkippedTotal;
        [NonSerialized] public double ColliderBuildMs, ColliderFrameMs;

        public RockColliderLevel ColliderLevel => colLevel;
        public int CollidersLive => live.Count;
        public int CollidersSkipped => skipped.Count;
        public int ColliderVessels => colMakers;
        public bool CollidersIdle => colComplete && !colDirty;

        /// <summary>Idle colliders waiting in the shared pool, every slot.</summary>
        public static int CollidersPooled
        {
            get
            {
                int n = 0;
                foreach (Stack<RockCollider> s in idle) n += s.Count;
                return n;
            }
        }

        /// <summary>Whether the hull meshes are made (they are built on first need).</summary>
        public static bool HullsReady => hullMeshes != null;

        private static Stack<RockCollider>[] NewIdle()
        {
            var s = new Stack<RockCollider>[Meshes];
            for (int i = 0; i < Meshes; i++) s[i] = new Stack<RockCollider>();
            return s;
        }

        // ---- the frame ----

        /// <summary>
        /// Makes and releases this slot's rock colliders; called first thing in <c>LateUpdate</c>. A walk lists the rocks
        /// near the vessels (when one has moved, or anything changed); the colliders they need are then made nearest first
        /// over as many frames as the budget takes; once all are made the walk is finished: colliders it did not want are
        /// released.
        /// </summary>
        private void UpdateColliders()
        {
            ColliderFrameMs = 0;
            colTargets.Clear();
            RockColliderLevel level = NavigatorSettings.RockCollisions;
            if (level != colLevel)
            {
                colLevel = level;
                colDirty = true;
            }
            // No rocks drawn, no rocks to hit.
            if (level == RockColliderLevel.Off || !allowed || field == null || look == null || !HighLogic.LoadedSceneIsFlight ||
                assetsFailed || hullsFailed || FlightGlobals.fetch == null)
            {
                if (live.Count > 0 || candidates.Count > 0) ReleaseAllColliders();
                return;
            }
            if (body == null) body = sphere != null ? sphere.GetComponentInParent<CelestialBody>() : null;
            // A body FarColliderGuard holds off (or soon will) has no vessel near its ground.
            if (body == null || body.position.magnitude > FarColliderGuard.EnableDistance)
            {
                if (live.Count > 0 || candidates.Count > 0) ReleaseAllColliders();
                return;
            }
            List<Vessel> loaded = FlightGlobals.VesselsLoaded;
            colMakers = 0;
            if (loaded != null)
            {
                // M1-VERIFY: a vessel near the ground is "loaded" with its parts and colliders in place, and "packed" until
                // it goes off rails (scene start, time warp on rails, beyond the unpack range); a packed vessel does not
                // move under physics, so it needs no new rocks, but its parts count for the overlap test below.
                for (int i = 0; i < loaded.Count; i++)
                {
                    Vessel v = loaded[i];
                    if (v != null && v.loaded && !v.packed && v.mainBody == body) colTargets.Add(v);
                }
                colMakers = colTargets.Count;
                for (int i = 0; i < loaded.Count; i++)
                {
                    Vessel v = loaded[i];
                    if (v != null && v.loaded && v.packed && v.mainBody == body) colTargets.Add(v);
                }
            }
            if (colTargets.Count == 0)
            {
                if (live.Count > 0 || candidates.Count > 0) ReleaseAllColliders();
                ForgetLeftSkips();
                return;
            }
            if (!EnsureHulls() || !EnsureAssets()) return;
            bool walk = NeedWalk();
            if (!walk && pendingAt >= candidates.Count) return; // settled
            colWatch.Reset();
            colWatch.Start();
            if (walk) Walk(level);
            bool postponed = MakePending();
            if (walked && pendingAt >= candidates.Count) Finish();
            if (postponed) walked = false; // a vessel's parts were not readable: walk again next frame
            colWatch.Stop();
            ColliderFrameMs = colWatch.Elapsed.TotalMilliseconds;
            ColliderBuildMs += ColliderFrameMs;
        }

        /// <summary>
        /// Whether a walk is due: something changed, the last walk was cut short (budget, a quad not ready), or a vessel
        /// has moved <see cref="ColliderRescanM"/> since the last full walk.
        /// </summary>
        private bool NeedWalk()
        {
            if (colDirty || !walked || colTargets.Count != scanTargets.Count || colMakers != scanMakers) return true;
            Transform st = sphere.transform;
            for (int t = 0; t < colTargets.Count; t++)
            {
                if (!ReferenceEquals(colTargets[t], scanTargets[t])) return true;
                Vector3 at = st.InverseTransformPoint(colTargets[t].transform.position);
                if ((at - scanAt[t]).sqrMagnitude > ColliderRescanM * ColliderRescanM) return true;
            }
            return false;
        }

        private bool Over() => colWatch.Elapsed.TotalMilliseconds > ColliderBudgetMs;

        /// <summary>Distance from <paramref name="p"/> (quad space) to the nearest of the first <paramref name="nt"/> vessels (makers first).</summary>
        private float Nearest(Vector3 p, int nt)
        {
            float best = float.MaxValue;
            for (int t = 0; t < nt; t++)
            {
                float d = (p - targetLocal[t]).magnitude;
                if (d < best) best = d;
            }
            return best;
        }

        /// <summary>
        /// One walk: every quad near a vessel, every colliding class's cells within the drop range, every rock at or above
        /// the size. Live colliders still wanted are stamped; rocks within the create range of an unpacked vessel that have
        /// none (and are not skipped) become candidates, sorted nearest first. Quads and cells are readied within the
        /// budget; a walk cut short is done again next frame.
        /// </summary>
        private void Walk(RockColliderLevel level)
        {
            colStamp++;
            colBuilds = 0;
            bool complete = true;
            float minSize = (float)RockColliders.MinSizeM(level);
            float create = (float)RockColliders.CreateRangeM, drop = (float)RockColliders.DropRangeM;
            int res = PQS.cacheRes, nt = colTargets.Count, nc = colMakers;
            if (targetWorld.Length < nt)
            {
                targetWorld = new Vector3[nt];
                targetLocal = new Vector3[nt];
            }
            for (int t = 0; t < nt; t++) targetWorld[t] = colTargets[t].transform.position;
            ForgetLeftSkips();
            candidates.Clear();
            pendingAt = 0;

            foreach (KeyValuePair<PQ, QuadData> kv in quads)
            {
                PQ q = kv.Key;
                QuadData qd = kv.Value;
                if (!Usable(q))
                {
                    qd.ColCells.Clear();
                    continue;
                }
                Vector3[] verts = q.verts;
                Transform qt = q.transform;
                float span = (verts[PQS.vi(0, 0)] - verts[PQS.vi(res, res)]).magnitude;
                Vector3 mid = verts[PQS.vi(res / 2, res / 2)];
                bool near = false, nearMaker = false;
                for (int t = 0; t < nt; t++)
                {
                    targetLocal[t] = qt.InverseTransformPoint(targetWorld[t]);
                    float d = (mid - targetLocal[t]).magnitude;
                    if (d <= span + drop) near = true;
                    if (t < nc && d <= span + create) nearMaker = true;
                }
                if (!near)
                {
                    if (qd.ColCells.Count > 0) qd.ColCells.Clear();
                    continue;
                }
                if (!qd.Prepared || !qd.BiomeDone)
                {
                    // No collider stands on a quad before it is ready; only a vessel that gets new ones needs it ready.
                    if (!nearMaker) continue;
                    if (!qd.Prepared)
                    {
                        if (Over() && colBuilds >= MinCellBuildsPerFrame) { complete = false; continue; }
                        colBuilds += MinCellBuildsPerFrame; // heavier than a cell: one a frame past the budget
                        if (!Prepare(q, qd)) { complete = false; continue; }
                    }
                    if (!BiomeReady(q, qd, colWatch)) { complete = false; continue; }
                }
                if (!qd.HasOriginKey)
                {
                    Vector3d o = q.positionPlanet;
                    qd.OriginKey = AddressHash.Combine(AddressHash.Combine(AddressHash.Combine(field.Spec.Seed, (long)Math.Round(o.x)),
                        (long)Math.Round(o.y)), (long)Math.Round(o.z));
                    qd.HasOriginKey = true;
                }
                for (int c = 0; c < Classes; c++)
                {
                    var rc = (RockClass)c;
                    if (!RockColliders.Collides(level, rc)) continue;
                    float cellM = (float)Rocks.CellM(rc);
                    for (int j = 0; j < res; j++)
                        for (int i = 0; i < res; i++)
                        {
                            Vector3 a = verts[PQS.vi(i, j)], b = verts[PQS.vi(i + 1, j)], cc = verts[PQS.vi(i, j + 1)], e = verts[PQS.vi(i + 1, j + 1)];
                            float half = 0.5f * (a - e).magnitude;
                            if (Nearest((a + e) * 0.5f, nt) - half > drop) continue;
                            int n = Mathf.Clamp(Mathf.CeilToInt((b - a).magnitude / cellM), 1, 16);
                            for (int sj = 0; sj < n; sj++)
                                for (int si = 0; si < n; si++)
                                {
                                    Vector3 sub = Bilinear(a, b, cc, e, (si + 0.5f) / n, (sj + 0.5f) / n);
                                    if (Nearest(sub, nt) - half / n > drop) continue;
                                    // The drawing's key for the same cell: the same rocks.
                                    int key = (((c * res + j) * res + i) << 8) | (sj << 4) | si;
                                    if (!qd.ColCells.TryGetValue(key, out Cell cell))
                                    {
                                        if (!qd.Cells.TryGetValue(key, out cell))
                                        {
                                            // A cell not held has no live colliders: built only if a rock in it may get one.
                                            if (Nearest(sub, nc) - half / n > create) continue;
                                            if (Over() && colBuilds >= MinCellBuildsPerFrame) { complete = false; continue; }
                                            colBuilds++;
                                            cell = Build(q, qd, rc, i, j, si, sj, n, a, b, cc, e, false);
                                        }
                                        qd.ColCells[key] = cell;
                                    }
                                    cell.ColStamp = colStamp;
                                    CellRocks(q, qd, cell, minSize, create, drop, nt, nc);
                                }
                        }
                }
                // Cells no vessel is near any more.
                gone.Clear();
                foreach (KeyValuePair<int, Cell> ckv in qd.ColCells)
                    if (ckv.Value.ColStamp != colStamp) gone.Add(ckv.Key);
                foreach (int k in gone) qd.ColCells.Remove(k);
            }
            if (candidates.Count > 1) candidates.Sort(ByDistance.Instance);

            // Where the vessels were, for the next NeedWalk.
            scanTargets.Clear();
            scanAt.Clear();
            Transform st = sphere.transform;
            for (int t = 0; t < nt; t++)
            {
                scanTargets.Add(colTargets[t]);
                scanAt.Add(st.InverseTransformPoint(targetWorld[t]));
            }
            scanMakers = nc;
            colDirty = false;
            walked = complete;
            colComplete = false;
        }

        /// <summary>A max-level quad that is built, a leaf, shown and active: rocks stand on it.</summary>
        private static bool Usable(PQ q) =>
            q != null && q.isBuilt && !q.isSubdivided && q.isVisible && q.gameObject.activeInHierarchy &&
            q.verts != null && q.verts.Length >= PQS.cacheVertCount;

        /// <summary>
        /// A cell's rocks at or above the size: live colliders within the drop range of any vessel stamped, rocks within
        /// the create range of an unpacked vessel (and not skipped) listed as candidates.
        /// </summary>
        private void CellRocks(PQ q, QuadData qd, Cell cell, float minSize, float create, float drop, int nt, int nc)
        {
            for (int g = 0; g < Groups; g++)
            {
                int mesh = g % Meshes;
                for (int k = cell.Start[g]; k < cell.Start[g + 1]; k++)
                {
                    if (cell.Fade[k].z < minSize) continue; // Fade.z is the rock's size
                    Matrix4x4 local = cell.Local[k];
                    // Too low to stop a wheel cleanly: rolled over as ground (the y column's length is the vertical scale).
                    float sy = new Vector3(local.m01, local.m11, local.m21).magnitude;
                    if (!RockColliders.StandsClear(hullTop[mesh], sy, MinExposedM)) continue;
                    var p = new Vector3(local.m03, local.m13, local.m23);
                    float d = Nearest(p, nt);
                    if (d > drop) continue;
                    ulong rk = RockKey(qd, p);
                    if (live.TryGetValue(rk, out RockCollider rc))
                    {
                        rc.Stamp = colStamp;
                        continue;
                    }
                    if (d > create || skipped.ContainsKey(rk)) continue;
                    float dc = Nearest(p, nc);
                    if (dc > create) continue;
                    candidates.Add(new Candidate { D = dc, Key = rk, Q = q, Qd = qd, Local = local, Mesh = mesh });
                }
            }
        }

        /// <summary>
        /// Makes the walk's candidates, nearest first, within the budget (at least a few a frame) and up to
        /// <see cref="MaxColliders"/>. True if a vessel's parts could not be read for one (it waits for the next walk).
        /// </summary>
        private bool MakePending()
        {
            bool postponed = false;
            int made = 0;
            double start = colWatch.Elapsed.TotalMilliseconds;
            for (; pendingAt < candidates.Count; pendingAt++)
            {
                if (live.Count >= MaxColliders)
                {
                    pendingAt = candidates.Count; // the rest go without until the vessels move on
                    break;
                }
                if (made >= MinCreatesPerFrame && colWatch.Elapsed.TotalMilliseconds - start > ColliderBudgetMs) break;
                Candidate cd = candidates[pendingAt];
                // The quad may have gone or been rebuilt since the walk.
                if (live.ContainsKey(cd.Key) || skipped.ContainsKey(cd.Key)) continue;
                if (!quads.TryGetValue(cd.Q, out QuadData now) || !ReferenceEquals(now, cd.Qd) || !Usable(cd.Q)) continue;
                made++;
                if (Place(cd.Key, cd.Q, cd.Qd, ref cd.Local, cd.Mesh) == Placed.Postponed) postponed = true;
            }
            if (pendingAt >= candidates.Count) candidates.Clear();
            return postponed;
        }

        /// <summary>A complete walk whose colliders are all made: the colliders it did not stamp are released.</summary>
        private void Finish()
        {
            keyScratch.Clear();
            foreach (KeyValuePair<ulong, RockCollider> kv in live)
                if (kv.Value.Stamp != colStamp) keyScratch.Add(kv.Key);
            foreach (ulong k in keyScratch) Release(k);
            candidates.Clear();
            pendingAt = 0;
            colComplete = true;
        }

        /// <summary>A rock's identity: its quad's place and the seed, and its own place on the quad to the centimetre.</summary>
        private static ulong RockKey(QuadData qd, Vector3 p) =>
            AddressHash.Combine(AddressHash.Combine(AddressHash.Combine(qd.OriginKey, (long)Math.Round(p.x * 100)),
                (long)Math.Round(p.y * 100)), (long)Math.Round(p.z * 100));

        // ---- one collider ----

        /// <summary>
        /// Makes a rock's collider unless its bounds touch a loaded vessel's parts (then the rock is skipped for the visit)
        /// or a vessel's parts are not readable yet (then it waits).
        /// </summary>
        private Placed Place(ulong key, PQ q, QuadData qd, ref Matrix4x4 local, int mesh)
        {
            Matrix4x4 world = q.transform.localToWorldMatrix * local;
            Vector3[] pts = hullPoints[mesh];
            Vector3 min = world.MultiplyPoint3x4(pts[0]), max = min;
            for (int i = 1; i < pts.Length; i++)
            {
                Vector3 w = world.MultiplyPoint3x4(pts[i]);
                min = Vector3.Min(min, w);
                max = Vector3.Max(max, w);
            }
            var rock = new Bounds();
            rock.SetMinMax(min, max);
            rock.Expand(2f * (float)RockColliders.OverlapMarginM);
            Vessel inside = Overlapping(rock, out bool unready);
            // M1-VERIFY: the part bounds read here (colliders that are not triggers, mesh and skinned renderers) cover what
            // touches the ground: wheel tyres and leg feet (raycast wheels), a kerbal's body. They are boxes, so a rock
            // beside a part can be skipped too.
            if (unready) return Placed.Postponed;
            if (inside != null)
            {
                skipped[key] = inside;
                CollidersSkippedTotal++;
                return Placed.Skipped;
            }

            RockCollider rc = Take(mesh);
            // Placed under the inactive root first, then moved under the quad as it stands: it enters physics once, in place.
            rc.T.localPosition = new Vector3(local.m03, local.m13, local.m23);
            rc.T.localRotation = Turn(ref local, out Vector3 scale);
            rc.T.localScale = scale;
            // M1-VERIFY: like stock's ground, layer 15 (the quad's) and the quad collider's physics material make wheels,
            // landing legs and kerbals treat a rock as ground (ModuleWheelBase checks layer 15; parts crash on it at speed).
            rc.Go.layer = q.gameObject.layer;
            PhysicMaterial mat = q.meshCollider != null && q.meshCollider.sharedMaterial != null ? q.meshCollider.sharedMaterial : GroundMaterial();
            if (rc.Col.sharedMaterial != mat) rc.Col.sharedMaterial = mat;
            if (!rc.Col.enabled) rc.Col.enabled = true; // see the FarColliderGuard note above
            // M1-VERIFY: a convex MeshCollider under a quad transform (scale 1) with this non-uniform local scale collides
            // where the instanced rock is drawn, and follows the quad through floating-origin shifts.
            rc.T.SetParent(q.transform, false);
            rc.Key = key;
            rc.Qd = qd;
            rc.Stamp = colStamp;
            qd.Colliders++;
            live[key] = rc;
            CollidersBuilt++;
            return Placed.Made;
        }

        /// <summary>The rotation and scale of a rock's matrix (a rotation times a positive scale, no shear).</summary>
        private static Quaternion Turn(ref Matrix4x4 m, out Vector3 scale)
        {
            var x = new Vector3(m.m00, m.m10, m.m20);
            var y = new Vector3(m.m01, m.m11, m.m21);
            var z = new Vector3(m.m02, m.m12, m.m22);
            scale = new Vector3(x.magnitude, y.magnitude, z.magnitude);
            return Quaternion.LookRotation(z / scale.z, y / scale.y);
        }

        /// <summary>The ground's physics material on this slot (stock's quad colliders), for quads without a collider of their own.</summary>
        private PhysicMaterial GroundMaterial()
        {
            if (groundMaterialRead) return groundMaterial;
            groundMaterialRead = true;
            PQSMod_QuadMeshColliders qmc = sphere != null ? sphere.GetComponentInChildren<PQSMod_QuadMeshColliders>(true) : null;
            groundMaterial = qmc != null ? qmc.physicsMaterial : null;
            return groundMaterial;
        }

        // ---- vessels in the way ----

        /// <summary>
        /// The loaded vessel on this body whose part bounds touch <paramref name="rock"/>, if any.
        /// <paramref name="unready"/>: a vessel whose parts have nothing to read yet is near it (wait).
        /// </summary>
        private Vessel Overlapping(Bounds rock, out bool unready)
        {
            unready = false;
            ReadShapes(); // once a frame
            for (int s = 0; s < shapeList.Count; s++)
            {
                VesselShape vs = shapeList[s];
                if (!vs.All.Intersects(rock)) continue;
                if (vs.Unready)
                {
                    unready = true;
                    continue;
                }
                List<Bounds> boxes = vs.Boxes;
                for (int i = 0; i < boxes.Count; i++)
                    if (boxes[i].Intersects(rock)) return vs.V;
            }
            return null;
        }

        /// <summary>
        /// The part bounds of every loaded vessel on this body, packed or not, within reach of a rock that may get a
        /// collider: once a frame, when first needed. A part's bounds are its colliders' (not triggers) and its mesh
        /// renderers': KSP's wheels and legs touch the ground with raycast wheels (VehiclePhysics), not colliders, and
        /// their tyre and foot meshes show where.
        /// </summary>
        private void ReadShapes()
        {
            if (shapesFrame == Time.frameCount) return;
            shapesFrame = Time.frameCount;
            shapeList.Clear();
            List<Vessel> loaded = FlightGlobals.VesselsLoaded;
            float now = Time.time;
            float reach = (float)RockColliders.CreateRangeM + ShapeReachM;
            if (loaded != null)
                for (int i = 0; i < loaded.Count; i++)
                {
                    Vessel v = loaded[i];
                    if (v == null || !v.loaded || v.mainBody != body) continue;
                    // Only vessels near one that gets new colliders: no new rock lies farther than the create range from one.
                    Vector3 at = v.transform.position;
                    bool near = false;
                    for (int t = 0; t < colMakers && !near; t++) near = (at - targetWorld[t]).sqrMagnitude < reach * reach;
                    if (!near) continue;
                    if (!shapeOf.TryGetValue(v, out VesselShape vs))
                    {
                        vs = new VesselShape { V = v };
                        shapeOf[v] = vs;
                    }
                    ReadShape(vs, now);
                    shapeList.Add(vs);
                }
            // Forget vessels that left.
            if (shapeOf.Count > shapeList.Count)
            {
                shapeGone.Clear();
                foreach (KeyValuePair<Vessel, VesselShape> kv in shapeOf)
                    if (kv.Key == null || !kv.Key.loaded || kv.Key.mainBody != body) shapeGone.Add(kv.Key);
                foreach (Vessel v in shapeGone) shapeOf.Remove(v);
            }
        }

        private static void ReadShape(VesselShape vs, float now)
        {
            Vessel v = vs.V;
            int parts = v.parts != null ? v.parts.Count : 0;
            if (parts != vs.Parts || now - vs.Read > PartBoundsRefreshS)
            {
                vs.Colliders.Clear();
                vs.Renderers.Clear();
                if (v.parts != null)
                    foreach (Part p in v.parts)
                    {
                        if (p == null) continue;
                        colliderScratch.Clear();
                        p.GetComponentsInChildren(false, colliderScratch);
                        foreach (Collider c in colliderScratch)
                            if (!c.isTrigger) vs.Colliders.Add(c);
                        rendererScratch.Clear();
                        p.GetComponentsInChildren(false, rendererScratch);
                        foreach (Renderer r in rendererScratch)
                            if (r is MeshRenderer || r is SkinnedMeshRenderer) vs.Renderers.Add(r);
                    }
                colliderScratch.Clear();
                rendererScratch.Clear();
                vs.Parts = parts;
                vs.Read = now;
            }
            vs.Boxes.Clear();
            bool any = false;
            Bounds all = default;
            for (int i = 0; i < vs.Colliders.Count + vs.Renderers.Count; i++)
            {
                Bounds b;
                if (i < vs.Colliders.Count)
                {
                    Collider c = vs.Colliders[i];
                    if (c == null || !c.enabled || !c.gameObject.activeInHierarchy) continue;
                    b = c.bounds;
                }
                else
                {
                    Renderer r = vs.Renderers[i - vs.Colliders.Count];
                    if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                    b = r.bounds;
                }
                vs.Boxes.Add(b);
                if (any) all.Encapsulate(b);
                else
                {
                    all = b;
                    any = true;
                }
            }
            if (any)
            {
                vs.All = all;
                vs.EmptySince = -1;
                vs.Unready = false;
                return;
            }
            // Nothing to test against yet: hold back rocks within 50 m of it for a few seconds, then count it as clear.
            if (vs.EmptySince < 0) vs.EmptySince = now;
            vs.All = new Bounds(v.transform.position, Vector3.one * 100f);
            vs.Unready = now - vs.EmptySince < UnreadyHoldS;
        }

        /// <summary>Drops the skips whose vessel has left (unloaded, destroyed, or on another body).</summary>
        private void ForgetLeftSkips()
        {
            if (skipped.Count == 0) return;
            keyScratch.Clear();
            foreach (KeyValuePair<ulong, Vessel> kv in skipped)
            {
                Vessel v = kv.Value;
                if (v == null || !v.loaded || v.mainBody != body) keyScratch.Add(kv.Key);
            }
            foreach (ulong k in keyScratch) skipped.Remove(k);
        }

        private void ForgetSkips()
        {
            skipped.Clear();
            shapeOf.Clear();
            shapeList.Clear();
        }

        private void OnSceneLoadRequested(GameScenes scene)
        {
            ReleaseAllColliders();
            ForgetSkips();
        }

        // ---- the pool ----

        /// <summary>A pooled collider for mesh <paramref name="mesh"/> (made, with its hull, if the pool has none).</summary>
        private static RockCollider Take(int mesh)
        {
            Stack<RockCollider> s = idle[mesh];
            while (s.Count > 0)
            {
                RockCollider r = s.Pop();
                if (r.Go != null) return r;
            }
            var go = new GameObject("PG rock collider");
            Transform t = go.transform;
            t.SetParent(IdleRoot(), false);
            var col = go.AddComponent<MeshCollider>();
            // Convex before the mesh, so it is cooked once as a hull; each pooled collider keeps its mesh for good.
            col.convex = true;
            col.sharedMesh = hullMeshes[mesh];
            return new RockCollider { Go = go, T = t, Col = col, Mesh = mesh };
        }

        /// <summary>
        /// Where idle colliders wait: an inactive object of its own, kept across scenes and under no body, so idle ones are
        /// out of physics and out of FarColliderGuard's sight.
        /// </summary>
        private static Transform IdleRoot()
        {
            if (idleRoot == null)
            {
                foreach (Stack<RockCollider> s in idle) s.Clear(); // went with an earlier root
                idleRoot = new GameObject("PG rock colliders (idle)");
                idleRoot.SetActive(false);
                UnityEngine.Object.DontDestroyOnLoad(idleRoot);
            }
            return idleRoot.transform;
        }

        private void Release(ulong key)
        {
            if (!live.TryGetValue(key, out RockCollider r)) return;
            live.Remove(key);
            Unhook(r);
        }

        private void Unhook(RockCollider r)
        {
            if (r.Qd != null)
            {
                r.Qd.Colliders--;
                r.Qd = null;
            }
            // Gone with its quad, or the game is closing: nothing to keep.
            if (r.Go == null || idleRoot == null) return;
            r.T.SetParent(idleRoot.transform, false);
            idle[r.Mesh].Push(r);
        }

        /// <summary>Every live collider back to the pool (re-skin, sphere reset, park, setting off, scene change).</summary>
        private void ReleaseAllColliders()
        {
            if (live.Count > 0)
            {
                foreach (RockCollider r in live.Values) Unhook(r);
                live.Clear();
            }
            candidates.Clear();
            pendingAt = 0;
            scanTargets.Clear();
            scanAt.Clear();
            scanMakers = -1;
            walked = colComplete = false;
            colDirty = true;
        }

        /// <summary>
        /// A max-level quad is built (or rebuilt): colliders on its old data go back to the pool, and a quad near a vessel
        /// makes the next frame walk, so its rocks get theirs.
        /// </summary>
        private void ColliderQuadBuilt(PQ quad)
        {
            if (quads.TryGetValue(quad, out QuadData old)) ReleaseQuadColliders(old);
            if (colDirty || quad == null) return;
            Vector3 at = quad.transform.position;
            for (int t = 0; t < scanTargets.Count; t++)
            {
                Vessel v = scanTargets[t];
                if (v != null && (v.transform.position - at).sqrMagnitude < QuadReachM * QuadReachM)
                {
                    colDirty = true;
                    return;
                }
            }
        }

        /// <summary>The colliders standing on a quad back to the pool (it is destroyed or rebuilt).</summary>
        private void ReleaseQuadColliders(QuadData qd)
        {
            qd.ColCells.Clear();
            if (qd.Colliders <= 0) return;
            keyScratch.Clear();
            foreach (KeyValuePair<ulong, RockCollider> kv in live)
                if (ReferenceEquals(kv.Value.Qd, qd)) keyScratch.Add(kv.Key);
            foreach (ulong k in keyScratch) Release(k);
            colDirty = true;
        }

        // ---- hulls ----

        /// <summary>
        /// The nine hull meshes, built once: the hulls on a worker thread (pure Core maths, a few tens of milliseconds),
        /// then the meshes here, pre-cooked as convex. False until they are ready.
        /// </summary>
        private static bool EnsureHulls()
        {
            if (hullMeshes != null) return true;
            if (hullsFailed) return false;
            if (hullJob == null) hullJob = Task.Run(() => BuildHulls());
            if (!hullJob.IsCompleted) return false;
            if (hullJob.IsFaulted || hullJob.Result == null)
            {
                hullsFailed = true;
                Log.Error("Rocks: collider hulls failed; no rock colliders. " + hullJob.Exception);
                return false;
            }
            RockHull[] hulls = hullJob.Result;
            var meshes = new Mesh[Meshes];
            var points = new Vector3[Meshes][];
            double worst = 0;
            int most = 0;
            for (int m = 0; m < Meshes; m++)
            {
                RockHull h = hulls[m];
                var v = new Vector3[h.VertexCount];
                for (int i = 0; i < v.Length; i++) v[i] = new Vector3(h.Positions[3 * i], h.Positions[3 * i + 1], h.Positions[3 * i + 2]);
                var mesh = new Mesh { name = "PG rock hull " + m, vertices = v, triangles = h.Triangles };
                mesh.RecalculateBounds();
                // M1-VERIFY: KSP's Unity (2019.4) keeps the cooked hull with the mesh, so a collider given this mesh with
                // the default cooking options does not cook it again.
                Physics.BakeMesh(mesh.GetInstanceID(), true);
                meshes[m] = mesh;
                points[m] = v;
                worst = Math.Max(worst, h.ErrorM);
                most = Math.Max(most, h.VertexCount);
            }
            hullPoints = points;
            hullMeshes = meshes;
            hullTop = new float[Meshes];
            for (int m = 0; m < Meshes; m++)
                foreach (Vector3 p in points[m]) hullTop[m] = Mathf.Max(hullTop[m], p.y);
            Log.Info("Rocks: collider hulls ready (" + Meshes + " meshes, up to " + most + " vertices, drawn surface at most " +
                     (worst * 100).ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + " % of a rock's size outside).");
            return true;
        }

        /// <summary>Worker thread: Core objects only.</summary>
        private static RockHull[] BuildHulls()
        {
            int detail = Rocks.MeshDetail(RockClass.Rock);
            var hulls = new RockHull[Meshes];
            for (int s = 0; s < Rocks.Shapes; s++)
                for (int v = 0; v < Rocks.VariantsPerShape; v++)
                    hulls[s * Rocks.VariantsPerShape + v] = RockColliders.Hull(Rocks.Build((RockShape)s, v, detail));
            return hulls;
        }
    }
}
