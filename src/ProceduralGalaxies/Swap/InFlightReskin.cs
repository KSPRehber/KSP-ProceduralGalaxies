using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Persistence;
using ProceduralGalaxies.PhysicsFixes;
using ProceduralGalaxies.Pool;
using ProceduralGalaxies.Stars;

namespace ProceduralGalaxies.Swap
{
    /// <summary>
    /// The steps of a re-skin in flight while the active vessel is outside the loaded system (research 25 §1, §3.1 A2; P4
    /// step 0 results P0.9, P0.10, P0.14, P0.16). Used by <see cref="TravelTransaction"/> (re-skin trips, one step at a
    /// time so a failure can be injected between them) and by <see cref="SystemLoader.Load"/> (the galaxy map in flight).
    /// Order: <see cref="Pack"/>, <see cref="ClearPoolTargets"/>, <see cref="Park"/>, <see cref="Apply"/>,
    /// <see cref="ResetTerrain"/>, <see cref="Restore"/>, <see cref="ResetCommNet"/>, all in one frame (no physics tick may
    /// run between parking and the apply, research 25 §1.4). Main thread, flight only.
    /// </summary>
    internal static class InFlightReskin
    {
        /// <summary>Why a re-skin cannot run in flight now, or null.</summary>
        internal static string WhyNot(Vessel active)
        {
            if (!HighLogic.LoadedSceneIsFlight) return "Not in flight.";
            if (active == null) return "No active vessel.";
            if (!PoolRegistry.IsReady) return "The body pool is not ready.";
            if (SwapTransaction.Reskinner == null) return "The body pool cannot be changed (no re-skinner).";
            // BodyReskinner.CheckQuiet refuses a slot with any vessel in its SOI; parking empties the loaded system, but a
            // loaded vessel cannot be parked, and the active vessel never is.
            if (VesselParking.InPoolSystem(active)) return "The vessel is in the loaded system.";
            if (FlightGlobals.VesselsLoaded != null)
                foreach (Vessel v in FlightGlobals.VesselsLoaded)
                    if (v != null && v != active && VesselParking.InPoolSystem(v))
                        return "'" + v.vesselName + "' is loaded near you and is in the loaded system.";
            return null;
        }

        /// <summary>
        /// Every loaded vessel on rails, then the unpack hold, so the long apply frame lands on rails (research 25 §3.1).
        /// A vessel on the ground in <paramref name="leaveOnGround"/> is left unpacked: packing it before a
        /// <c>SetShipOrbit</c> leaves its OrbitDriver IDLE, which rebuilt radial NaN orbits in the first step 0 runs (P0.3).
        /// M1-VERIFY: <c>Vessel.GoOnRails()</c> on loaded vessels at 1× is what <c>FlightGlobals.PrepForOrbitSet</c> does
        /// (decompile, research 25 §2.2); verified in the step 0 probes, not yet in this class.
        /// </summary>
        internal static int Pack(Vessel leaveOnGround = null)
        {
            int packed = 0;
            if (FlightGlobals.VesselsLoaded != null)
                foreach (Vessel v in FlightGlobals.VesselsLoaded.ToArray())
                {
                    if (v == null || v.packed) continue;
                    if (v == leaveOnGround && OnGround(v)) continue;
                    v.GoOnRails();
                    packed++;
                }
            FrameSafety.HoldVesselUnpack();
            return packed;
        }

        /// <summary>Landed, splashed or on the launch site.</summary>
        internal static bool OnGround(Vessel v) => v.LandedOrSplashed || v.situation == Vessel.Situations.PRELAUNCH;

        /// <summary>
        /// Clears the active vessel's target and the map view's focus when they point into the loaded system (a pool body
        /// or a vessel there), which parking or the re-skin is about to remove or change (research 25 §1.3). With
        /// <paramref name="always"/> the target is cleared wherever it points (a trip leaves its system).
        /// Returns what was cleared, for the log.
        /// </summary>
        internal static string ClearPoolTargets(Vessel active, bool always)
        {
            var cleared = new List<string>();
            ITargetable t = FlightGlobals.fetch != null ? FlightGlobals.fetch.VesselTarget : null;
            if (t != null && (always || InPoolSystem(t)))
            {
                cleared.Add("target " + t.GetName());
                FlightGlobals.fetch.SetVesselTarget(null, true);
            }
            PlanetariumCamera cam = PlanetariumCamera.fetch;
            MapObject focus = cam != null ? cam.target : null;
            if (focus != null && active != null && active.mapObject != null && focus != active.mapObject)
            {
                bool pool = focus.celestialBody != null ? PoolRegistry.IsPoolBody(focus.celestialBody)
                    : focus.vessel != null && VesselParking.InPoolSystem(focus.vessel);
                if (pool)
                {
                    cleared.Add("map focus " + (focus.celestialBody != null ? focus.celestialBody.bodyName : focus.vessel.vesselName));
                    cam.SetTarget(active.mapObject);
                }
            }
            return cleared.Count > 0 ? string.Join(", ", cleared.ToArray()) : null;
        }

        private static bool InPoolSystem(ITargetable t)
        {
            CelestialBody b = t as CelestialBody;
            if (b != null) return PoolRegistry.IsPoolBody(b);
            Vessel v = t.GetVessel();
            return v != null && VesselParking.InPoolSystem(v);
        }

        /// <summary>
        /// Parks every vessel of the loaded system except <paramref name="except"/> (<see cref="VesselParking.ParkPoolVesselsInFlight"/>,
        /// <c>BackupVessel</c> first). Throws when one could not be parked: a vessel left in a slot's SOI would make the apply
        /// refuse, or re-reference it to whatever body the new skin puts there.
        /// </summary>
        internal static int Park(GalaxyScenario sc, Vessel except, out int expected)
        {
            int parked = VesselParking.ParkPoolVesselsInFlight(sc, except, out expected);
            if (parked != expected) throw new InvalidOperationException("Parked " + parked + " of " + expected + " vessels in the loaded system.");
            return parked;
        }

        /// <summary>
        /// <see cref="SkinApplier.Build"/> and <see cref="SkinApplier.Apply"/> (the one entry for a re-skin). Throws when the
        /// apply fails: <c>Apply</c> has then hidden every slot (its rollback), and the caller must not carry on as if the
        /// system were loaded (a trip reloads its backup, research 25 §3.5).
        /// </summary>
        internal static MaterializedSystem Apply(GalaxyScenario sc, Vbid star, MaterializeSpec spec, string why)
        {
            MaterializedSystem sys = SkinApplier.Build(star, spec.Bodies, spec.Profile.Name);
            if (sys == null) throw new InvalidOperationException("The system could not be assigned to the body pool.");
            if (!SkinApplier.Apply(sc, sys, why))
                throw new InvalidOperationException("The re-skin failed and every pool slot was hidden; see the log.");
            return sys;
        }

        /// <summary>
        /// <c>PQS.ResetAndWait()</c> on every shown slot's sphere, as stock does at every flight start: without it a sphere
        /// rebuilt in flight far from the vessel never comes alive, has no quads, and a vessel landed or restored on it falls
        /// through (research 25 §1.2 item 4; P0.10: required). Returns the number reset.
        /// </summary>
        internal static int ResetTerrain()
        {
            int n = 0;
            foreach (PoolSlot s in PoolRegistry.Slots)
            {
                if (s.IsParked || s.Body == null) continue;
                PQS pqs = s.Body.pqsController;
                if (pqs == null || !pqs.gameObject.activeInHierarchy) continue;
                pqs.ResetAndWait();
                n++;
            }
            return n;
        }

        /// <summary>Restores the vessels parked in <paramref name="star"/>'s system. Returns how many came back.</summary>
        internal static int Restore(GalaxyScenario sc, Vbid star, out int expected)
        {
            expected = sc.Parked.Get(star).Count;
            return expected == 0 ? 0 : VesselParking.RestoreSystem(star, sc);
        }

        /// <summary>
        /// <c>CommNetNetwork.Reset()</c>: CommNet builds each body's occluder once, from its radius at network start, so after
        /// a re-skin in flight the pool bodies occlude with their old radii until a reset or the next scene (research 25
        /// §1.5). M1-VERIFY: P0.16 (the occluder radii after the reset) has not run with CommNet on yet. Mods that subclass
        /// the network (RealAntennas) are not handled. Returns false when CommNet is not running.
        /// </summary>
        internal static bool ResetCommNet()
        {
            if (!CommNet.CommNetNetwork.Initialized) return false;
            CommNet.CommNetNetwork.Reset();
            // The scene's first network is tracked at GUI ready (Diagnostics.LeakScanDriver); each reset makes a new one.
            Diagnostics.LeakWatch.Track(CommNet.CommNetNetwork.Instance.CommNet, "commnet.network");
            return true;
        }

        /// <summary>
        /// The ProxyStar slot's body (it shows the loaded system's star), or null when it is hidden. Group 0's: systems load
        /// only there (<see cref="SkinApplier.Group"/>), and group 1's star (<c>PGSlot40</c>) is always parked. Double pool
        /// step 2: the proxy of the group showing the destination (<see cref="PoolRegistry.ProxyOf"/>).
        /// </summary>
        internal static CelestialBody ProxyStar
        {
            get
            {
                PoolSlot s = PoolRegistry.ProxyOf(SkinApplier.Group);
                return s == null || s.IsParked ? null : s.Body;
            }
        }

        /// <summary>What group 0's ProxyStar slot shows now (the loaded system's star), or null. Double pool step 2: per group.</summary>
        internal static Vbid ProxyStarShows => PoolRegistry.ProxyOf(SkinApplier.Group)?.CurrentId;

        /// <summary>True when the active vessel's star is Kerbol (it is outside the loaded system).</summary>
        internal static bool AtHome(Vessel v) => v != null && ActiveStar.IsKerbol(ActiveStar.ForVessel(v));
    }
}
