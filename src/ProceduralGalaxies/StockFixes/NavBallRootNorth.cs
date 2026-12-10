using System;
using HarmonyLib;
using KSP.UI.Screens.Flight;
using ProceduralGalaxies.Pool;
using UnityEngine;

namespace ProceduralGalaxies.StockFixes
{
    /// <summary>
    /// R36: the navball turns at every physics step at drive speed in the gap. Stock's <c>NavBall.Update</c> takes north as
    /// <c>ProjectOnPlane(body.position + body.up × Radius − ship.position, up)</c> in float. Around the root (PGOrigin, 1,000 m
    /// in radius) the ship is 1e14 to 5e17 m away, where float rounding is 1e7 to 3e10 m, so the radius term is lost and north
    /// is rounding noise: it turned by more than 10 degrees on 36 to 52 of 52 steps in the traces (docs/flying-plan.md R36).
    /// <para>In exact arithmetic that vector projects to the body's axis on the plane under the ship (the body-to-ship part is
    /// removed by the projection), so this postfix works the same north out in double precision, from the root's axis alone,
    /// and rebuilds the ball's rotation and the heading from it. Only for the active vessel while its main body is the root;
    /// everywhere else stock's numbers stand. Attitude, the prograde, retrograde, normal, radial and target markers do not use
    /// north (stock places them by <c>attitudeGymbal</c>), so they are unchanged.</para>
    /// </summary>
    [HarmonyPatch(typeof(NavBall), "Update")]
    internal static class NavBallRootNorth
    {
        // Made at first use, inside the postfix's try: a missing setter turns the fix off instead of breaking stock's Update.
        private static Action<NavBall, Quaternion> setRelativeGymbal;

        private static bool failed;

        /// <summary>For the dev routes: frames the ball was turned by this north, and the last north (world axes) and frame.</summary>
        internal static int Applied { get; private set; }

        internal static Vector3d LastNorth { get; private set; }

        internal static int LastFrame { get; private set; } = -1;

        /// <summary>Dev only (the before pictures): stock's north stands.</summary>
        internal static bool DevOff;

        private static void Postfix(NavBall __instance)
        {
            if (failed || DevOff || __instance == null || !FlightGlobals.ready) return;
            // M1-VERIFY: stock reads FlightGlobals.currentMainBody here (decompile 1.12.5, NavBall.Update), which is the active
            // vessel's main body in flight.
            CelestialBody root = FlightGlobals.currentMainBody;
            if (!OriginRoot.IsOrigin(root)) return;
            try
            {
                Vessel v = FlightGlobals.ActiveVessel;
                Transform ship = __instance.target;
                if (v == null || ship == null || __instance.navBall == null) return;
                // M1-VERIFY: stock's Update has just set target (the active vessel's reference transform), attitudeGymbal (the
                // ship's attitude, or the camera's in map view on EVA) and navBall.rotation = attitudeGymbal *
                // LookRotation(north, up), with up = (ship - body).normalized; only north is replaced here.
                Vector3d up = (Vector3d)ship.position - root.position;
                double r = up.magnitude;
                if (!(r > 0) || double.IsInfinity(r)) return;
                up /= r;
                Vector3d axis = root.transform.up;
                Vector3d north = axis - up * Vector3d.Dot(axis, up);
                double n = north.magnitude;
                if (!(n > 1e-9)) return;   // over a pole: no north to give; stock's stands
                north /= n;
                Quaternion relative = __instance.attitudeGymbal * Quaternion.LookRotation((Vector3)north, (Vector3)up);
                if (setRelativeGymbal == null)
                    setRelativeGymbal = AccessTools.MethodDelegate<Action<NavBall, Quaternion>>(
                        AccessTools.PropertySetter(typeof(NavBall), nameof(NavBall.relativeGymbal)));
                setRelativeGymbal(__instance, relative);
                __instance.navBall.rotation = relative;
                // M1-VERIFY: stock writes the heading from Inverse(relativeGymbal).eulerAngles.y after the ball, except before
                // launch (never in the gap); the same text again from the corrected rotation.
                if (v.situation != Vessel.Situations.PRELAUNCH && __instance.headingText != null)
                    __instance.headingText.text = KSPUtil.LocalizeNumber(Quaternion.Inverse(relative).eulerAngles.y, "000") + "°";
                LastNorth = north;
                LastFrame = Time.frameCount;
                Applied++;
            }
            catch (Exception e)
            {
                failed = true;
                Log.Error("NavBall north about the root failed; stock's navball stands from now on: " + e);
            }
        }
    }
}
