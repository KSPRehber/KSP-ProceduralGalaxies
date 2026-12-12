using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Pool;
using ProceduralGalaxies.Swap;
using UnityEngine;

namespace ProceduralGalaxies.Flight
{
    /// <summary>
    /// Reloads flight on the active vessel so the root can move (docs/flying-plan.md FD17: the root moves only at a scene
    /// change; step 4: the approach load, the overshoot, "Re-anchor here"). The trips' reload path (TravelTransaction,
    /// P0.13): the drives off (FD13), time warp 1×, <c>Game.Updated()</c> (every scenario and live vessel captured), an
    /// optional edit of the vessel's proto, the persistent save written, <c>FlightDriver.StartAndFocusVessel</c>. The new
    /// flight's start (<see cref="OriginRoot.FlightStateLoadPrefix"/>) anchors the root by the usual rule, or on the vessel
    /// itself when asked (FD18). Revert is blocked afterwards, as after a trip or an in-flight load (D8). Main thread.
    /// </summary>
    internal static class FlightReload
    {
        private const string SaveName = "persistent";
        private static float startedAt = -1;

        /// <summary>True from a reload's start until the next flight scene starts (or 60 s pass).</summary>
        internal static bool Busy => startedAt >= 0 && Time.realtimeSinceStartup - startedAt < 60f;

        /// <summary>Reloads started this session, and the last one's reason (dev readout).</summary>
        internal static int Count { get; private set; }
        internal static string Last { get; private set; }
        internal static double LastStartedUt { get; private set; } = double.NaN;

        /// <summary>Real seconds from the last reload's start to the new flight scene's start; NaN before one.</summary>
        internal static double LastSeconds { get; private set; } = double.NaN;

        /// <summary>Called when a flight scene starts.</summary>
        internal static void SceneStarted()
        {
            if (startedAt >= 0) LastSeconds = Time.realtimeSinceStartup - startedAt;
            startedAt = -1;
        }

        /// <summary>Why a reload cannot start now, or null.</summary>
        internal static string WhyNot(Vessel v)
        {
            if (!HighLogic.LoadedSceneIsFlight || v == null) return "Only in flight.";
            if (!FlightGlobals.ready) return "The flight is not ready yet.";
            if (Busy) return "A reload is already running.";
            if (GalaxyScenario.Instance == null) return "No galaxy in this save.";
            if (TravelTransaction.Instance != null && TravelTransaction.Instance.Busy) return "A trip is in progress.";
            if (SwapTransaction.Instance != null && SwapTransaction.Instance.Busy) return "A swap is running.";
            if (SplitLoad.Busy) return SplitLoad.BusyMessage;
            if (v != FlightGlobals.ActiveVessel) return "Only the active vessel.";
            return null;
        }

        /// <summary>
        /// Starts the reload on <paramref name="v"/>; null when it started, else why not. <paramref name="edit"/> may change the
        /// vessel's proto in the updated game (returns null, or why it could not). With <paramref name="selfAnchor"/>, the new
        /// flight anchors the root on the vessel (FD18).
        /// </summary>
        internal static string Start(Vessel v, string why, Func<ProtoVessel, string> edit = null, bool selfAnchor = false)
        {
            string no = WhyNot(v);
            if (no != null) return no;
            GalaxyScenario sc = GalaxyScenario.Instance;
            if (TimeWarp.CurrentRateIndex != 0) TimeWarp.SetRate(0, true, false);
            WarpDrives.DisengageAll(v, why); // FD13
            Guid id = v.id;
            double ut = Planetarium.GetUniversalTime();
            // Game.Updated() captures every scenario: the revert block (and the flight records) must be set before it.
            sc.RevertBlocked = true;
            // M1-VERIFY (P0.13 passed): Game.Updated() in flight rebuilds the flight state from the live vessels and captures every
            // scenario (Assembly-CSharp:Game.cs:1450-1515); the trips reload the same way.
            Game game = HighLogic.CurrentGame.Updated();
            int index = game.flightState.protoVessels.FindIndex(p => p.vesselID == id);
            if (index < 0) return "The vessel is not in the flight state.";
            if (edit != null)
            {
                string err;
                try
                {
                    err = edit(game.flightState.protoVessels[index]);
                }
                catch (Exception e)
                {
                    Log.Error("Flight reload: the edit for '" + v.vesselName + "' threw: " + e);
                    err = "The vessel could not be prepared; see the log.";
                }
                if (err != null) return err;
            }
            string file = GamePersistence.SaveGame(game, SaveName, HighLogic.SaveFolder, SaveMode.OVERWRITE);
            // SaveGame returns "" when the game's parameters forbid saving to persistent.
            if (string.IsNullOrEmpty(file)) return "The flight could not be saved.";
            if (selfAnchor) OriginRoot.RequestSelfAnchor(id);
            startedAt = Time.realtimeSinceStartup;
            Count++;
            Last = why;
            LastStartedUt = ut;
            Log.Info("Flight reload: " + why + "; '" + v.vesselName + "' (vessel index " + index + ") at UT " +
                     ut.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + (selfAnchor ? ", anchored on the vessel" : "") +
                     (edit != null ? ", proto edited" : ""));
            FlightDriver.StartAndFocusVessel(game, index);
            return null;
        }

        /// <summary>
        /// A proto edit for the overshoot (step 4): the vessel's orbit about the root rewritten about <paramref name="star"/>
        /// (its loaded body), with the same position and velocity at <paramref name="ut"/>. The world attitude is kept (rot
        /// is relative to the main body's transform, KSPCF #166). Null when done, else why not.
        /// </summary>
        internal static Func<ProtoVessel, string> IntoStarFrame(Vessel v, CelestialBody star, double ut)
        {
            CelestialBody root = OriginRoot.Body;
            if (v == null || star == null || root == null || star.orbit == null || star.referenceBody != root) return _ => "The star is not placed about the root.";
            Quaternion world = v.transform.rotation;
            return pv =>
            {
                OrbitSnapshot o = pv.orbitSnapShot;
                if (o == null || o.ReferenceBodyIndex != root.flightGlobalsIndex) return null; // already in a system: nothing to convert
                Orbit from = o.Load();
                Vector3d p = OriginRoot.ReadPos(from, ut) - OriginRoot.ReadPos(star.orbit, ut);
                Vector3d vel = OriginRoot.ReadVel(from, ut) - OriginRoot.ReadVel(star.orbit, ut);
                var n = new Orbit();
                n.UpdateFromFixedVectors(p, vel, star, ut);
                if (double.IsNaN(n.semiMajorAxis) || double.IsNaN(n.eccentricity) || n.semiMajorAxis == 0)
                    return "The vessel's orbit about " + star.bodyName + " is not finite (sma " + n.semiMajorAxis + ", ecc " + n.eccentricity + ").";
                o.semiMajorAxis = n.semiMajorAxis;
                o.eccentricity = n.eccentricity;
                o.inclination = n.inclination;
                o.argOfPeriapsis = n.argumentOfPeriapsis;
                o.LAN = n.LAN;
                o.meanAnomalyAtEpoch = n.meanAnomalyAtEpoch;
                o.epoch = n.epoch;
                o.ReferenceBodyIndex = star.flightGlobalsIndex;
                pv.situation = n.eccentricity >= 1 ? Vessel.Situations.ESCAPING : Vessel.Situations.ORBITING;
                pv.rotation = Quaternion.Inverse(star.bodyTransform.rotation) * world;
                Log.Info("Flight reload: '" + pv.vesselName + "' converted into " + star.bodyName + "'s frame: " + p.magnitude.ToString("E4") +
                         " m out at " + vel.magnitude.ToString("F1") + " m/s (sma " + n.semiMajorAxis.ToString("E4") + ", ecc " +
                         n.eccentricity.ToString("F4") + ")");
                return null;
            };
        }
    }
}
