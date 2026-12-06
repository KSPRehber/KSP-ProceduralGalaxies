using System;
using System.Collections.Generic;
using ProceduralGalaxies.Pool;
using UnityEngine;

namespace ProceduralGalaxies.PhysicsFixes
{
    /// <summary>
    /// Disables the colliders of celestial bodies (stock and pool) that are far from the floating origin, and
    /// re-enables them when the body comes back.
    ///
    /// Why (research 02 Q6, 00-SUMMARY §5 #2): PhysX raycasts start failing once any enabled collider is
    /// more than about 1e7 m from the world origin. Wheels and legs then sink, drills never touch ground and
    /// solar occlusion is wrong. Almost every body is farther than that in normal play, so placement cannot avoid it.
    ///
    /// Behaviour (clean-room re-implementation of the behaviour of Kopernicus SinkingBugFix, LGPL; no code copied):
    /// <list type="bullet">
    /// <item>A body's local colliders (PQS quads, PQSCity buildings, anything under the body's GameObject) are
    /// disabled when <c>body.position.magnitude</c> exceeds <see cref="DisableDistance"/> (1.1e7 m) and re-enabled
    /// below <see cref="EnableDistance"/> (1e7 m). The gap is hysteresis so a body near the edge does not flap.</item>
    /// <item>Its scaled-space colliders are handled the same way, measured by their world-space transform position.</item>
    /// <item>Only colliders that were enabled when we disabled them are re-enabled, so other code's choices survive.</item>
    /// <item>The cache is rebuilt on every scene load and on demand through <see cref="Rebuild"/>, which the
    /// reskinner must call after any re-skin that adds, removes or replaces colliders or scaled meshes (research 02 §2b.3).</item>
    /// </list>
    ///
    /// Distance is measured from the world origin, not from the vessel: PhysX cares about world coordinates, and the
    /// floating origin follows the active vessel in flight and the camera target / KSC elsewhere.
    ///
    /// Cost: checks run in FixedUpdate at <see cref="CheckIntervalSeconds"/> (4 Hz) and are a few double ops per
    /// body; the expensive GetComponentsInChildren only runs on a threshold crossing, plus one round-robin rescan
    /// of one disabled body per check (see <see cref="Tracker.Rescan"/>). A large origin shift, vessel switch or
    /// <see cref="Rebuild"/> forces an immediate check.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    [DefaultExecutionOrder(-105)] // before stock physics consumers in FixedUpdate (same slot Kopernicus uses)
    public sealed class FarColliderGuard : MonoBehaviour
    {
        public const double EnableDistance = 1e7;
        public const double DisableDistance = 1.1e7;
        public const float CheckIntervalSeconds = 0.25f;

        /// <summary>Origin shifts larger than this force an immediate check (1e5 m: smaller ones cannot cross the 1e6 m hysteresis band in one go).</summary>
        private const double ForceCheckShiftSqr = 1e5 * 1e5;

        private static FarColliderGuard instance;
        private static readonly List<Collider> buffer = new List<Collider>(256);

        private readonly List<Tracker> trackers = new List<Tracker>();
        private float nextCheck;
        private bool dirty;
        private int rescanCursor;
        private int bodyCountAtBuild = -1;
        private GameScenes builtForScene = GameScenes.LOADING;

        /// <summary>Number of bodies whose local colliders are currently disabled (for debug UI and logs).</summary>
        public static int DisabledBodyCount
        {
            get
            {
                if (instance == null) return 0;
                int n = 0;
                foreach (Tracker t in instance.trackers) if (t.LocalDisabled) n++;
                return n;
            }
        }

        /// <summary>
        /// Re-enables everything this guard disabled, rebuilds the per-body cache from <c>FlightGlobals.Bodies</c>
        /// plus the pool slots, and immediately re-applies the distance rule.
        /// Call after every re-skin or park/unpark of a pool body, after any change to a body's collider or scaled mesh
        /// set, and at the end of a swap transaction. Synchronous: no physics step sees the intermediate state.
        /// Contract for the reskinner: hide bodies with GameObject active state, never by toggling
        /// <c>Collider.enabled</c> on colliders this guard may hold (Rebuild would re-enable them).
        /// </summary>
        public static void Rebuild()
        {
            if (batchDepth > 0)
            {
                batchDirty = true;
                return;
            }
            if (instance == null)
            {
                Log.Warn("FarColliderGuard.Rebuild called before the guard exists; ignored.");
                return;
            }
            instance.RebuildInternal();
        }

        private static int batchDepth;
        private static bool batchDirty;

        /// <summary>
        /// Defers <see cref="Rebuild"/> until the returned scope is disposed, then rebuilds once: a whole system re-skins
        /// 40 slots and each slot asked for its own rebuild. The scope must close in the same synchronous main-thread call,
        /// so no physics step sees the bodies before the rebuild.
        /// </summary>
        public static IDisposable Batch()
        {
            batchDepth++;
            return new BatchScope();
        }

        private sealed class BatchScope : IDisposable
        {
            private bool disposed;

            public void Dispose()
            {
                if (disposed) return;
                disposed = true;
                if (--batchDepth > 0 || !batchDirty) return;
                batchDirty = false;
                Rebuild();
            }
        }

        /// <summary>
        /// Re-enables every collider this guard disabled and drops the cache. Call before cloning a body or copying
        /// colliders from one (otherwise the copy inherits our disabled state); follow with <see cref="Rebuild"/>.
        /// </summary>
        public static void RestoreAll()
        {
            if (instance == null) return;
            instance.RestoreAllInternal();
        }

        /// <summary>Applies the distance rule now instead of waiting for the next tick (e.g. right after an origin reset).</summary>
        public static void CheckNow()
        {
            if (instance == null) return;
            instance.EnsureBuilt();
            instance.CheckAll();
        }

        private void Awake()
        {
            if (instance != null)
            {
                Destroy(gameObject);
                return;
            }
            instance = this;
            DontDestroyOnLoad(gameObject);

            GameEvents.onGameSceneLoadRequested.Add(OnSceneLoadRequested);
            GameEvents.onLevelWasLoaded.Add(OnSceneLoaded);
            GameEvents.onFloatingOriginShift.Add(OnFloatingOriginShift);
            GameEvents.onVesselChange.Add(OnVesselChange);
        }

        private void OnDestroy()
        {
            if (instance != this) return;
            GameEvents.onGameSceneLoadRequested.Remove(OnSceneLoadRequested);
            GameEvents.onLevelWasLoaded.Remove(OnSceneLoaded);
            GameEvents.onFloatingOriginShift.Remove(OnFloatingOriginShift);
            GameEvents.onVesselChange.Remove(OnVesselChange);
            RestoreAllInternal();
            instance = null;
        }

        private static bool SceneSupported(GameScenes scene)
        {
            // Same scene set as Kopernicus: the ones with a live planetary system.
            switch (scene)
            {
                case GameScenes.MAINMENU:
                case GameScenes.SPACECENTER:
                case GameScenes.EDITOR:
                case GameScenes.TRACKSTATION:
                case GameScenes.FLIGHT:
                    return true;
                default:
                    return false;
            }
        }

        private void OnSceneLoadRequested(GameScenes next)
        {
            // Hand the scene teardown/setup back the original collider state, like Kopernicus's per-scene OnDestroy.
            // M1-VERIFY: assumes no raycast-dependent physics runs between this event and onLevelWasLoaded.
            RestoreAllInternal();
        }

        // Not named OnLevelWasLoaded: Unity reserves that name for OnLevelWasLoaded(int) and logs a script error otherwise.
        private void OnSceneLoaded(GameScenes scene)
        {
            if (SceneSupported(scene)) RebuildInternal();
            else RestoreAllInternal();
        }

        private void OnFloatingOriginShift(Vector3d offset, Vector3d nonFrame)
        {
            // M1-VERIFY: assumes the first argument is the shift applied this time (KSPCF FloatingOriginPerf mirror),
            // not the cumulative offset. Either way a large value only causes an early, harmless check.
            if (offset.sqrMagnitude > ForceCheckShiftSqr || nonFrame.sqrMagnitude > ForceCheckShiftSqr) dirty = true;
        }

        private void OnVesselChange(Vessel v) => dirty = true;

        private void FixedUpdate()
        {
            if (!dirty && Time.realtimeSinceStartup < nextCheck) return;
            if (!SceneSupported(HighLogic.LoadedScene)) return;
            EnsureBuilt();
            CheckAll();
        }

        private void EnsureBuilt()
        {
            List<CelestialBody> bodies = FlightGlobals.Bodies;
            int count = bodies != null ? bodies.Count : 0;
            if (builtForScene != HighLogic.LoadedScene || count != bodyCountAtBuild) RebuildInternal();
        }

        private void RebuildInternal()
        {
            RestoreAllInternal();
            builtForScene = HighLogic.LoadedScene;
            List<CelestialBody> bodies = FlightGlobals.Bodies;
            bodyCountAtBuild = bodies != null ? bodies.Count : 0;
            if (!SceneSupported(builtForScene) || !PhysicsSettings.DisableFarColliders) return;

            var seen = new HashSet<CelestialBody>();
            if (bodies != null)
                foreach (CelestialBody b in bodies)
                    if (b != null && seen.Add(b)) trackers.Add(new Tracker(b));

            // Pool bodies should already be in FlightGlobals.Bodies (the injector appends them to the system prefab);
            // this only matters if a slot is ever held outside the list.
            foreach (PoolSlot slot in PoolRegistry.Slots)
                if (slot.Body != null && seen.Add(slot.Body)) trackers.Add(new Tracker(slot.Body));

            CheckAll();
            Log.Info("FarColliderGuard rebuilt in " + builtForScene + ": " + trackers.Count + " bodies, " +
                     DisabledBodyCount + " with local colliders disabled.");
        }

        private void RestoreAllInternal()
        {
            foreach (Tracker t in trackers) t.Restore();
            trackers.Clear();
            bodyCountAtBuild = -1;
            builtForScene = GameScenes.LOADING;
        }

        private void CheckAll()
        {
            dirty = false;
            nextCheck = Time.realtimeSinceStartup + CheckIntervalSeconds;
            int n = trackers.Count;
            if (n == 0) return;

            for (int i = 0; i < n; i++) trackers[i].Check();

            // Round-robin: re-scan one disabled body for colliders that appeared after we disabled it.
            for (int k = 0; k < n; k++)
            {
                rescanCursor = (rescanCursor + 1) % n;
                if (trackers[rescanCursor].LocalDisabled)
                {
                    trackers[rescanCursor].Rescan();
                    break;
                }
            }
        }

        private sealed class Tracker
        {
            private readonly CelestialBody body;
            private readonly List<Collider> scaledColliders = new List<Collider>();
            private readonly List<Collider> disabledLocal = new List<Collider>();
            private readonly List<bool> scaledWasDisabledByUs = new List<bool>();

            public Tracker(CelestialBody body)
            {
                this.body = body;
                if (body.scaledBody != null)
                {
                    body.scaledBody.GetComponentsInChildren(true, scaledColliders);
                    for (int i = 0; i < scaledColliders.Count; i++) scaledWasDisabledByUs.Add(false);
                }
            }

            public bool LocalDisabled { get; private set; }

            public void Check()
            {
                if (body == null) return; // destroyed; Restore() still handles its colliders

                // body.position is the double world position relative to the floating origin.
                double d = body.position.magnitude;
                if (!LocalDisabled && d > DisableDistance)
                {
                    LocalDisabled = true;
                    DisableEnabledChildren();
                }
                else if (LocalDisabled && d < EnableDistance)
                {
                    LocalDisabled = false;
                    EnableRecorded();
                }

                for (int i = 0; i < scaledColliders.Count; i++)
                {
                    Collider c = scaledColliders[i];
                    if (c == null) continue;
                    // Scaled space lives in the same Unity world; its colliders are subject to the same PhysX limit.
                    double sd = ((Vector3d)c.transform.position).magnitude;
                    if (!scaledWasDisabledByUs[i] && sd > DisableDistance)
                    {
                        if (c.enabled)
                        {
                            c.enabled = false;
                            scaledWasDisabledByUs[i] = true;
                        }
                    }
                    else if (scaledWasDisabledByUs[i] && sd < EnableDistance)
                    {
                        c.enabled = true;
                        scaledWasDisabledByUs[i] = false;
                    }
                }
            }

            /// <summary>
            /// Disables colliders that became enabled under a far body after we disabled it.
            /// M1-VERIFY: whether PQS ever builds or re-enables quad colliders on a body beyond 1.1e7 m (Kopernicus does
            /// not rescan; if this never finds anything in-game it can be dropped).
            /// </summary>
            public void Rescan()
            {
                if (body == null || !LocalDisabled) return;
                int before = disabledLocal.Count;
                DisableEnabledChildren();
                if (disabledLocal.Count > before)
                    Log.Info("FarColliderGuard: " + (disabledLocal.Count - before) + " new collider(s) under far body " +
                             body.bodyName + " disabled.");
            }

            private void DisableEnabledChildren()
            {
                body.GetComponentsInChildren(true, buffer);
                for (int i = 0; i < buffer.Count; i++)
                {
                    Collider c = buffer[i];
                    if (c != null && c.enabled)
                    {
                        c.enabled = false;
                        disabledLocal.Add(c);
                    }
                }
                buffer.Clear();
            }

            private void EnableRecorded()
            {
                for (int i = 0; i < disabledLocal.Count; i++)
                {
                    Collider c = disabledLocal[i];
                    if (c != null) c.enabled = true; // Unity null check also skips destroyed colliders
                }
                disabledLocal.Clear();
            }

            public void Restore()
            {
                EnableRecorded();
                LocalDisabled = false;
                for (int i = 0; i < scaledColliders.Count; i++)
                {
                    if (!scaledWasDisabledByUs[i]) continue;
                    Collider c = scaledColliders[i];
                    if (c != null) c.enabled = true;
                    scaledWasDisabledByUs[i] = false;
                }
            }
        }
    }
}
