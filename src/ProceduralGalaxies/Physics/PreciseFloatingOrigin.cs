using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace ProceduralGalaxies.PhysicsFixes
{
    /// <summary>
    /// Double-precision floating-origin resets.
    ///
    /// Why (research 02 Q1, 00-SUMMARY §5 #3): stock resets the origin with <c>FloatingOrigin.SetOffset(Vector3d)</c>
    /// fed from a float <c>transform.position</c>: of the KSC in <c>PSystemSetup.SetMainMenu/SetSpaceCentre/
    /// SetTrackingStation/SetEditor</c>, and of the focus vessel in <c>FlightDriver.Start</c>. When the previous origin
    /// was far away the float is off by tens to hundreds of km ("garbled KSC", 50–250 km for KSC → Eeloo orbit).
    /// Our systems sit around 1e13 m from Kerbol, which makes it far worse.
    ///
    /// Fix: the patches below redirect those SetOffset calls to methods that recompute the target from double
    /// state (the body's <c>position</c>/<c>rotation</c> plus the KSC's planet-relative position; the vessel's
    /// orbit driver). Behaviour follows Kopernicus PreciseFloatingOrigin (LGPL; studied, not copied).
    /// Gated by <see cref="PhysicsSettings.PreciseFloatingOrigin"/> at call time; when off, or when the precise
    /// position cannot be computed, the stock float-derived position is used unchanged.
    /// </summary>
    public static class PreciseFloatingOrigin
    {
        private static readonly AccessTools.FieldRef<PQSCity, Vector3d> PlanetRelativePosition =
            AccessTools.FieldRefAccess<PQSCity, Vector3d>("planetRelativePosition"); // protected; confirmed in 1.12.5 metadata

        /// <summary>KSC world position from double body state. False if the home body, its PQS or the "KSC" PQSCity is missing.</summary>
        public static bool TryGetKscWorldPosition(out Vector3d position)
        {
            position = Vector3d.zero;
            CelestialBody home = FlightGlobals.GetHomeBody();
            if (home == null || home.pqsController == null) return false;
            // Verified in M1: the KSC PQSCity is a direct child of the home PQS named "KSC".
            Transform kscTransform = home.pqsController.transform.Find("KSC");
            PQSCity ksc = kscTransform != null ? kscTransform.GetComponent<PQSCity>() : null;
            if (ksc == null) return false;
            // Verified in M1: planetRelativePosition is in the body's local (unrotated) frame, in metres, and already set
            // when PSystemSetup.Set* runs; world = body.position + body.rotation * local. The KSC renders correctly after
            // corrections of 260-390 km.
            position = home.position + home.rotation * PlanetRelativePosition(ksc);
            return IsFinite(position);
        }

        /// <summary>
        /// Vessel world position from double state: the same formula stock OrbitDriver.updateFromParameters uses to
        /// place the vessel (reference body position + orbit-driver pos − CoM offset).
        /// </summary>
        public static bool TryGetVesselWorldPosition(Vessel vessel, out Vector3d position)
        {
            position = Vector3d.zero;
            if (vessel == null) return false;
            OrbitDriver od = vessel.orbitDriver;
            if (od == null || od.referenceBody == null || od.driverTransform == null) return false;
            // od.pos is current for orbiting vessels and right after OrbitDriver.updateFromParameters (PostOrbitSet). It is
            // stale for landed vessels at FlightDriver.Start (600 km off for a rover on Kerbin's runway in M1); use
            // TryGetSurfaceWorldPosition for those.
            Vector3d comOffset = (QuaternionD)od.driverTransform.rotation * (Vector3d)vessel.localCoM;
            position = od.referenceBody.position + od.pos - comOffset;
            return IsFinite(position);
        }

        /// <summary>
        /// World position of a landed, splashed or pre-launch vessel from its saved latitude, longitude and altitude on its
        /// body, in double precision. Landed vessels ride the rotating body, so their orbit position is stale at load.
        /// </summary>
        public static bool TryGetSurfaceWorldPosition(ProtoVessel pv, out Vector3d position)
        {
            position = Vector3d.zero;
            if (pv == null || !IsOnSurface(pv.situation)) return false;
            int index = pv.orbitSnapShot != null ? pv.orbitSnapShot.ReferenceBodyIndex : -1;
            List<CelestialBody> bodies = FlightGlobals.Bodies;
            if (bodies == null || index < 0 || index >= bodies.Count || bodies[index] == null) return false;
            position = bodies[index].GetWorldSurfacePosition(pv.latitude, pv.longitude, pv.altitude);
            return IsFinite(position);
        }

        internal static bool IsOnSurface(Vessel.Situations s) =>
            s == Vessel.Situations.LANDED || s == Vessel.Situations.SPLASHED || s == Vessel.Situations.PRELAUNCH;

        /// <summary>Replacement for the SetOffset call in PSystemSetup.Set*. Signature must stay (Vector3d).</summary>
        internal static void SetOffsetToKsc(Vector3d stockPosition)
        {
            Vector3d target = stockPosition;
            try
            {
                if (PhysicsSettings.PreciseFloatingOrigin && TryGetKscWorldPosition(out Vector3d precise))
                {
                    double delta = (precise - stockPosition).magnitude;
                    // Large deltas are expected after a far origin (260-390 km in M1); the double result is always trusted here.
                    if (delta > 1000.0)
                        Log.Info("PreciseFloatingOrigin: KSC origin corrected by " + delta.ToString("F0") + " m.");
                    target = precise;
                }
            }
            catch (Exception e)
            {
                Log.Warn("PreciseFloatingOrigin: KSC position failed, using stock value: " + e.Message);
                target = stockPosition;
            }
            SetOffsetAndResetTerrainShader(target);
        }

        /// <summary>Replacement for the SetOffset call(s) in FlightDriver.Start. Signature must stay (Vector3d).</summary>
        internal static void SetOffsetToFocusVessel(Vector3d stockPosition)
        {
            Vector3d target = stockPosition;
            try
            {
                // FocusVesselAfterLoad indexes the save's protoVessels, not FlightGlobals.Vessels (their orders can differ).
                int index = FlightDriver.FocusVesselAfterLoad;
                List<ProtoVessel> protos = HighLogic.CurrentGame?.flightState?.protoVessels;
                ProtoVessel proto = protos != null && index >= 0 && index < protos.Count ? protos[index] : null;
                Vessel focus = proto?.vesselRef;
                Vector3d precise = Vector3d.zero;
                bool havePrecise = PhysicsSettings.PreciseFloatingOrigin && focus != null &&
                                   (TryGetSurfaceWorldPosition(proto, out precise) || TryGetVesselWorldPosition(focus, out precise));
                if (havePrecise)
                {
                    // Stock's float error is a few ULPs of |stockPosition|; anything far beyond that means we picked the
                    // wrong vessel (e.g. a new-launch path with a stale FocusVesselAfterLoad), so keep stock.
                    // M1-VERIFY: this tolerance (100 km + 1e-4·|pos|) vs the 50–250 km errors Kopernicus measured. M1 measured
                    // 250-570 km corrections near the ProxyStar; there |pos| ~ 1e13 m makes the tolerance ~1e9 m, so it only
                    // catches gross mistakes.
                    double delta = (precise - stockPosition).magnitude;
                    double tolerance = 1e5 + stockPosition.magnitude * 1e-4;
                    if (delta <= tolerance)
                    {
                        if (delta > 1000.0)
                            Log.Info("PreciseFloatingOrigin: flight origin corrected by " + delta.ToString("F0") + " m (focus '" +
                                     focus.vesselName + "', " + focus.situation + ").");
                        target = precise;
                    }
                    else
                    {
                        Log.Warn("PreciseFloatingOrigin: precise focus-vessel position differs from stock by " +
                                 delta.ToString("F0") + " m (> " + tolerance.ToString("F0") + "); using stock.");
                    }
                }
            }
            catch (Exception e)
            {
                Log.Warn("PreciseFloatingOrigin: vessel position failed, using stock value: " + e.Message);
                target = stockPosition;
            }
            SetOffsetAndResetTerrainShader(target);
        }

        /// <summary>
        /// Replacement for the SetOffset call in FlightGlobals.PostOrbitSet, which ends stock's in-scene teleports
        /// (SetShipOrbit and SetVesselPosition, the Alt+F12 cheat menu's Set Orbit and Set Position). Stock passes the
        /// active vessel's float transform.position; right before, PostOrbitSet ran orbitDriver.updateFromParameters, so
        /// the double position from the orbit driver is current. Measured in M1: after Set Position onto a pool body
        /// 1e13 m from Kerbol the vessel sat 267 km from the world origin, and near the ground Krakensbane does not let
        /// the floating origin re-centre, so it stayed there: meshes snapped to a ~3 cm grid ("jagged") and wheels broke
        /// on unpack. Signature must stay (Vector3d).
        /// </summary>
        internal static void SetOffsetToActiveVessel(Vector3d stockPosition)
        {
            Vector3d target = stockPosition;
            try
            {
                Vessel v = FlightGlobals.ActiveVessel;
                if (PhysicsSettings.PreciseFloatingOrigin && v != null && TryGetVesselWorldPosition(v, out Vector3d precise))
                {
                    double delta = (precise - stockPosition).magnitude;
                    double tolerance = 1e5 + stockPosition.magnitude * 1e-4;
                    if (delta <= tolerance)
                    {
                        if (delta > 1000.0)
                            Log.Info("PreciseFloatingOrigin: orbit-set origin corrected by " + delta.ToString("F0") + " m (" + v.vesselName + ").");
                        target = precise;
                    }
                    else
                    {
                        Log.Warn("PreciseFloatingOrigin: precise active-vessel position differs from stock by " +
                                 delta.ToString("F0") + " m (> " + tolerance.ToString("F0") + "); using stock.");
                    }
                }
            }
            catch (Exception e)
            {
                Log.Warn("PreciseFloatingOrigin: active-vessel position failed, using stock value: " + e.Message);
                target = stockPosition;
            }
            SetOffsetAndResetTerrainShader(target);
        }

        /// <summary>
        /// FloatingOrigin.SetOffset adds every shift to FloatingOrigin.TerrainShaderOffset, which the terrain shader reads
        /// as a float (_floatingOriginOffset) for its texture coordinates. Stock zeroes it only on level load, camera
        /// change and map exit. After a jump of hundreds of km near the ProxyStar (flight start or a teleport after the
        /// level reset), it stayed huge and the terrain texture smeared into radial streaks until the player toggled map
        /// view (seen in M1). Big jumps reset it as map exit does; normal small shifts keep accumulating so the texture
        /// stays continuous.
        /// </summary>
        private static void SetOffsetAndResetTerrainShader(Vector3d target)
        {
            FloatingOrigin.SetOffset(target);
            if (target.magnitude <= TerrainShaderResetShiftM) return;
            try
            {
                FloatingOrigin.ResetTerrainShaderOffset();
            }
            catch (Exception e)
            {
                Log.Warn("PreciseFloatingOrigin: terrain shader offset reset failed: " + e.Message);
            }
        }

        /// <summary>Origin shifts above this (m) reset the terrain shader offset; stock's own shifts are 0.5-6 km.</summary>
        internal const double TerrainShaderResetShiftM = 1e5;

        internal static bool IsFinite(Vector3d v) =>
            !double.IsNaN(v.x) && !double.IsNaN(v.y) && !double.IsNaN(v.z) &&
            !double.IsInfinity(v.x) && !double.IsInfinity(v.y) && !double.IsInfinity(v.z);

        /// <summary>Rewrites every <c>call FloatingOrigin.SetOffset(Vector3d)</c> in <paramref name="original"/> to <paramref name="replacement"/>.</summary>
        internal static IEnumerable<CodeInstruction> RedirectSetOffset(
            IEnumerable<CodeInstruction> instructions, MethodBase original, MethodInfo replacement)
        {
            MethodInfo setOffset = AccessTools.Method(typeof(FloatingOrigin), nameof(FloatingOrigin.SetOffset), new[] { typeof(Vector3d) });
            int count = 0;
            foreach (CodeInstruction ins in instructions)
            {
                if (setOffset != null && ins.Calls(setOffset))
                {
                    ins.opcode = System.Reflection.Emit.OpCodes.Call;
                    ins.operand = replacement;
                    count++;
                }
                yield return ins;
            }
            string name = original != null ? original.DeclaringType?.Name + "." + original.Name : "?";
            // Verified in M1: each target has exactly one SetOffset call; a 0 count means the patch missed (warned below).
            if (count == 0)
                Log.Warn("PreciseFloatingOrigin: no FloatingOrigin.SetOffset call found in " + name + "; stock behaviour kept.");
            else
                Log.Info("PreciseFloatingOrigin: redirected " + count + " SetOffset call(s) in " + name + ".");
        }
    }

    /// <summary>Harmony transpiler on the private PSystemSetup scene setters (names confirmed in 1.12.5 metadata).</summary>
    [HarmonyPatch]
    internal static class PreciseFloatingOrigin_PSystemSetup
    {
        private static readonly string[] Targets = { "SetMainMenu", "SetSpaceCentre", "SetTrackingStation", "SetEditor" };

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods()
        {
            foreach (string name in Targets)
            {
                MethodInfo m = AccessTools.Method(typeof(PSystemSetup), name, Type.EmptyTypes);
                if (m != null) yield return m;
                else Log.Warn("PreciseFloatingOrigin: PSystemSetup." + name + " not found; not patched.");
            }
        }

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original) =>
            PreciseFloatingOrigin.RedirectSetOffset(instructions, original,
                AccessTools.Method(typeof(PreciseFloatingOrigin), nameof(PreciseFloatingOrigin.SetOffsetToKsc)));
    }

    /// <summary>Harmony transpiler on the private FlightDriver.Start() (confirmed in 1.12.5 metadata).</summary>
    [HarmonyPatch(typeof(FlightDriver), "Start")]
    internal static class PreciseFloatingOrigin_FlightDriverStart
    {
        // Verified in M1 (decompile and log): FlightDriver.Start has one SetOffset call, aimed at the focus vessel; new
        // launches set the origin in setStartupNewVessel, which is not patched.
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original) =>
            PreciseFloatingOrigin.RedirectSetOffset(instructions, original,
                AccessTools.Method(typeof(PreciseFloatingOrigin), nameof(PreciseFloatingOrigin.SetOffsetToFocusVessel)));
    }

    /// <summary>Harmony transpiler on the protected FlightGlobals.PostOrbitSet(CelestialBody) (1.12.5).</summary>
    [HarmonyPatch(typeof(FlightGlobals), "PostOrbitSet")]
    internal static class PreciseFloatingOrigin_PostOrbitSet
    {
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original) =>
            PreciseFloatingOrigin.RedirectSetOffset(instructions, original,
                AccessTools.Method(typeof(PreciseFloatingOrigin), nameof(PreciseFloatingOrigin.SetOffsetToActiveVessel)));
    }
}
