using System;
using HarmonyLib;
using ProceduralGalaxies.Pool;
using UnityEngine;

namespace ProceduralGalaxies.PhysicsFixes
{
    /// <summary>
    /// Reference-frame and kraken-avoidance helpers for the swap transaction (research 02 §4 item 3, 00-SUMMARY §5).
    /// Main thread only. Every method is safe to call outside flight (it then does nothing or only what applies).
    ///
    /// Swap transaction order (research 02 §4.3):
    /// <list type="number">
    /// <item>Before touching bodies: <see cref="HoldVesselUnpack"/>, then <see cref="ClearStaleInverseRotation"/>
    /// (pool bodies), and <see cref="FarColliderGuard.RestoreAll"/> if the reskinner clones or copies colliders.</item>
    /// <item>Re-skin / park, then <see cref="FarColliderGuard.Rebuild"/>.</item>
    /// <item>After re-inserting the arriving vessel: <see cref="AfterSwap"/> (Krakensbane reset, precise origin reset +
    /// terrain shader reset, collider check, dt clamp, unpack hold, g-force/speed ignore).</item>
    /// </list>
    /// </summary>
    public static class FrameSafety
    {
        /// <summary>Frames to hold vessel unpacking after a swap. Over-provisioned because the unit is disputed.</summary>
        public const int DefaultUnpackHoldFrames = 120;

        /// <summary>Frames to keep Time.maximumDeltaTime clamped (KSPCF FlightSceneLoadKraken uses 50).</summary>
        public const int DefaultDeltaTimeClampFrames = 50;

        public const float ClampedMaximumDeltaTime = 0.02f;

        // ---------------------------------------------------------------- inverse rotation

        /// <summary>
        /// Sets <c>inverseRotation = false</c> on the given body.
        /// Why (research 02 Q4, 01 §7.3): only the current dominant body should ever be in the rotating frame. A pool
        /// body that was dominant in the previous system can keep a stale <c>inverseRotation = true</c>; re-skinned, it
        /// would put the next vessel near it into a wrong frame (frame flip, landed vessels destroyed).
        /// </summary>
        public static void ClearInverseRotation(CelestialBody body)
        {
            if (body != null) body.inverseRotation = false;
        }

        /// <summary>
        /// As <see cref="ClearStaleInverseRotation(bool)"/>, for the slots of one pool group only: the one about to be
        /// re-skinned (docs/double-pool-plan.md §3). The other group may hold the vessel's own frame.
        /// </summary>
        public static int ClearStaleInverseRotation(int group) => ClearStaleInverseRotation(false, group);

        /// <summary>
        /// Clears <c>inverseRotation</c> on every pool body (or every body when <paramref name="allBodies"/>; or the slots of
        /// pool group <paramref name="group"/> when it is 0 or more) except the current dominant body while the frame is
        /// rotating. Call before re-skinning (research 02 §4.3 step 5). Returns how many flags were actually cleared.
        /// </summary>
        public static int ClearStaleInverseRotation(bool allBodies = false, int group = -1)
        {
            CelestialBody keep = null;
            if (HighLogic.LoadedSceneIsFlight)
            {
                // M1-VERIFY: OrbitPhysicsManager.DominantBody is valid in flight and FlightGlobals.RefFrameIsRotating
                // reflects dominantBody.inverseRotation. The swap gate should already require an inertial frame.
                CelestialBody dominant = SafeDominantBody();
                if (dominant != null && FlightGlobals.RefFrameIsRotating) keep = dominant;
            }

            int cleared = 0;
            if (allBodies)
            {
                if (FlightGlobals.Bodies != null)
                    foreach (CelestialBody b in FlightGlobals.Bodies)
                        if (b != null && b != keep && b.inverseRotation) { b.inverseRotation = false; cleared++; }
            }
            else
            {
                foreach (PoolSlot slot in group >= 0 ? PoolRegistry.SlotsOf(group) : PoolRegistry.Slots)
                {
                    CelestialBody b = slot.Body;
                    if (b != null && b != keep && b.inverseRotation) { b.inverseRotation = false; cleared++; }
                }
            }
            if (keep != null && (group >= 0 ? PoolRegistry.GroupOf(keep) == group : PoolRegistry.IsPoolBody(keep)))
                Log.Warn("FrameSafety: pool body " + keep.bodyName + " is the dominant body in the rotating frame; " +
                         "its inverseRotation was left set. The swap gate should not allow this.");
            if (cleared > 0) Log.Info("FrameSafety: cleared stale inverseRotation on " + cleared + " body(ies).");
            return cleared;
        }

        private static CelestialBody SafeDominantBody()
        {
            try { return OrbitPhysicsManager.DominantBody; }
            catch (Exception) { return null; }
        }

        // ---------------------------------------------------------------- Krakensbane

        /// <summary>
        /// <c>Krakensbane.ResetVelocityFrame(true)</c>.
        /// Why (research 02 Q3): rigidbody velocities are relative to Krakensbane's moving frame
        /// (world velocity = rb_velocityD + FrameVel). After a swap re-inserts a vessel or writes velocities directly,
        /// a leftover frame velocity would be added on top. The docs say to call this "if setting the worldspace velocity
        /// of vessels directly".
        /// </summary>
        public static void ResetKrakensbane()
        {
            if (!HighLogic.LoadedSceneIsFlight) return;
            try
            {
                // M1-VERIFY: the bool means "also shift objects/vessels" (docs name it resetObjects); true follows research 02.
                // M1-VERIFY: throws (NRE on the private static fetch) before Krakensbane.Start; caught below.
                Krakensbane.ResetVelocityFrame(true);
            }
            catch (Exception e)
            {
                Log.Warn("FrameSafety: Krakensbane.ResetVelocityFrame failed: " + e.Message);
            }
        }

        // ---------------------------------------------------------------- floating origin

        /// <summary>
        /// Moves the floating origin to a double-precision world position, then resets the terrain shader offset and
        /// re-checks far colliders.
        /// Why: (research 02 Q1) never derive an origin from a far float transform; (Q2) <c>TerrainShaderOffset</c> is a
        /// running sum that drifts after big jumps, so HyperEdit calls <c>ResetTerrainShaderOffset()</c> after every teleport;
        /// (Q6) a big origin jump moves bodies across the collider threshold at once.
        /// </summary>
        public static void PreciseOriginReset(Vector3d worldPosition)
        {
            if (!PreciseFloatingOrigin.IsFinite(worldPosition))
            {
                Log.Warn("FrameSafety: refusing origin reset to a non-finite position.");
                return;
            }
            try
            {
                FloatingOrigin.SetOffset(worldPosition);
                FloatingOrigin.ResetTerrainShaderOffset();
            }
            catch (Exception e)
            {
                // M1-VERIFY: both statics dereference FloatingOrigin.fetch; may throw in scenes without one.
                Log.Warn("FrameSafety: origin reset failed: " + e.Message);
            }
            FarColliderGuard.CheckNow();
        }

        /// <summary>
        /// <see cref="PreciseOriginReset"/> onto the active vessel, using its double orbit-driver position
        /// (<see cref="PreciseFloatingOrigin.TryGetVesselWorldPosition"/>). Returns false if there is no usable vessel.
        /// </summary>
        public static bool PreciseOriginResetToActiveVessel()
        {
            if (!HighLogic.LoadedSceneIsFlight) return false;
            Vessel v = FlightGlobals.ActiveVessel;
            if (!PreciseFloatingOrigin.TryGetVesselWorldPosition(v, out Vector3d pos)) return false;
            PreciseOriginReset(pos);
            return true;
        }

        // ---------------------------------------------------------------- dt clamp

        /// <summary>
        /// Clamps <c>Time.maximumDeltaTime</c> to 0.02 s for <paramref name="frames"/> rendered frames, then restores
        /// <c>Clamp(GameSettings.PHYSICS_FRAME_DT_LIMIT, 0.03, 0.12)</c>. Calling again while active extends the hold.
        /// Why (research 02 Q9, 00-SUMMARY §5 #19): a long first frame after a load or swap lets Unity run several
        /// physics steps in one frame against freshly placed parts, which explodes joints. Port of the behaviour of
        /// KSPCommunityFixes FlightSceneLoadKraken (MIT, https://github.com/KSPModdingLibs/KSPCommunityFixes,
        /// BugFixes/FlightSceneLoadKraken.cs): 0.02 for 50 frames, restore clamped to [0.03, 0.12].
        /// </summary>
        public static void ClampMaximumDeltaTime(int frames = DefaultDeltaTimeClampFrames)
        {
            FrameSafetyRunner.Ensure().StartDeltaTimeClamp(frames);
        }

        // ---------------------------------------------------------------- unpack hold

        /// <summary>
        /// <c>OrbitPhysicsManager.HoldVesselUnpack(frames)</c>, flight only.
        /// Why (research 02 Q5, Q13, §2b.9): vessels must stay packed (on rails) while bodies, frames and gravity change
        /// under them; unpacking in the same frame as a swap explodes joints. HyperEdit holds 60 around teleports.
        /// M1-VERIFY: the unit is disputed (docs: physics updates; HyperEdit: display frames), so we default to 120.
        /// </summary>
        public static void HoldVesselUnpack(int frames = DefaultUnpackHoldFrames)
        {
            if (!HighLogic.LoadedSceneIsFlight) return;
            try
            {
                OrbitPhysicsManager.HoldVesselUnpack(Math.Max(1, frames));
            }
            catch (Exception e)
            {
                // M1-VERIFY: the static wrapper dereferences the private static fetch; NRE before OrbitPhysicsManager starts.
                Log.Warn("FrameSafety: HoldVesselUnpack failed: " + e.Message);
            }
        }

        /// <summary>
        /// <c>IgnoreGForces</c>/<c>IgnoreSpeed</c> on the active vessel, so the first physics frames after a swap do not
        /// register a g-force or speed spike (research 02 §2b.9, by analogy with HyperEdit and KSPCF practice).
        /// </summary>
        public static void IgnoreActiveVesselSpikes(int frames = DefaultUnpackHoldFrames)
        {
            if (!HighLogic.LoadedSceneIsFlight) return;
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null) return;
            v.IgnoreGForces(frames);
            v.IgnoreSpeed(frames);
        }

        // ---------------------------------------------------------------- combined

        /// <summary>
        /// The post-swap sequence (research 02 §4.3 steps 6, 10–12, 14), in order:
        /// collider cache rebuild, Krakensbane reset, precise origin reset onto the active vessel + terrain shader reset,
        /// dt clamp, unpack hold, g-force/speed ignore. Call once the arriving vessel has been re-inserted and before
        /// onVesselSOIChanged is fired. Outside flight only the collider rebuild and dt clamp apply.
        /// </summary>
        public static void AfterSwap(int unpackHoldFrames = DefaultUnpackHoldFrames, int dtClampFrames = DefaultDeltaTimeClampFrames)
        {
            FarColliderGuard.Rebuild();
            ResetKrakensbane();
            if (!PreciseOriginResetToActiveVessel() && HighLogic.LoadedSceneIsFlight)
                Log.Warn("FrameSafety.AfterSwap: no active vessel position; origin not reset.");
            ClampMaximumDeltaTime(dtClampFrames);
            HoldVesselUnpack(unpackHoldFrames);
            IgnoreActiveVesselSpikes(unpackHoldFrames);
        }
    }

    /// <summary>
    /// Clears the outgoing dominant body's <c>inverseRotation</c> whenever the dominant body changes, so only the current
    /// dominant body is ever in the rotating frame (research 02 Q4). Same behaviour as Kopernicus's
    /// OrbitPhysicsManager_setDominantBody prefix (LGPL; behaviour only). Target is the private instance method
    /// <c>setDominantBody(CelestialBody)</c> (lowercase; confirmed in 1.12.5 metadata), not the public static
    /// <c>SetDominantBody</c>.
    /// </summary>
    [HarmonyPatch(typeof(OrbitPhysicsManager), "setDominantBody")]
    internal static class InverseRotation_SetDominantBody
    {
        // M1-VERIFY: the public static SetDominantBody and stock SOI changes both route through setDominantBody.
        private static void Prefix(OrbitPhysicsManager __instance, CelestialBody body)
        {
            if (!PhysicsSettings.ClearStaleInverseRotation || __instance == null) return;
            CelestialBody outgoing = __instance.dominantBody;
            if (outgoing != null && outgoing != body) outgoing.inverseRotation = false;
        }
    }

    /// <summary>Persistent host for the multi-frame parts of <see cref="FrameSafety"/>.</summary>
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class FrameSafetyRunner : MonoBehaviour
    {
        private static FrameSafetyRunner instance;
        private int clampFramesLeft;

        internal static FrameSafetyRunner Ensure()
        {
            if (instance == null)
            {
                var go = new GameObject("ProceduralGalaxies.FrameSafetyRunner");
                instance = go.AddComponent<FrameSafetyRunner>(); // Awake sets DontDestroyOnLoad
            }
            return instance;
        }

        private void Awake()
        {
            if (instance != null && instance != this)
            {
                Destroy(gameObject);
                return;
            }
            instance = this;
            DontDestroyOnLoad(gameObject);
        }

        private void OnDestroy()
        {
            if (instance == this) instance = null;
        }

        private float restoreDeltaTime;

        internal void StartDeltaTimeClamp(int frames)
        {
            if (frames <= 0) return;
            if (clampFramesLeft <= 0)
            {
                restoreDeltaTime = Time.maximumDeltaTime;
                Log.Info("FrameSafety: maximumDeltaTime " + Time.maximumDeltaTime + " -> clamp for " + frames + " frames.");
            }
            clampFramesLeft = Math.Max(clampFramesLeft, frames);
            ApplyClamp();
        }

        private static void ApplyClamp()
        {
            // Unity cannot step physics with maximumDeltaTime below fixedDeltaTime; during physics warp fixedDeltaTime
            // is raised, so never clamp below it.
            // M1-VERIFY: swaps happen without physics warp, so this is normally exactly 0.02.
            float target = Mathf.Max(FrameSafety.ClampedMaximumDeltaTime, Time.fixedDeltaTime);
            if (Time.maximumDeltaTime != target) Time.maximumDeltaTime = target;
        }

        private void Update()
        {
            if (clampFramesLeft <= 0) return;
            // Re-asserted every frame: KSPCF's own FlightSceneLoadKraken restore could land inside our window.
            ApplyClamp();
            if (--clampFramesLeft > 0) return;
            // Restore what was set before the clamp (another mod or KSP may own it), not a recomputed default.
            Time.maximumDeltaTime = restoreDeltaTime > 0 ? restoreDeltaTime : Mathf.Clamp(GameSettings.PHYSICS_FRAME_DT_LIMIT, 0.03f, 0.12f);
            Log.Info("FrameSafety: maximumDeltaTime restored to " + Time.maximumDeltaTime + ".");
        }
    }
}
