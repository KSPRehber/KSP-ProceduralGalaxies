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
    /// run between parking and the apply, research 25 §1.4). Main thread, flight only. The split load (double pool step 7,
    /// <see cref="SplitLoad"/>) uses <see cref="WhyNot"/>, <see cref="ClearPoolTargets"/>, <see cref="Park"/> and
    /// <see cref="ResetCommNet"/> as they are, and spreads the apply, the sphere resets and the restore over frames once every
    /// vessel of the group is parked; it never packs.
    /// <para>Each step acts on the target slot group only (docs/double-pool-plan.md §3): the other group's system, its
    /// vessels, targets and terrain are left alone. The galaxy map's loads pass the group <see cref="SystemLoader.GroupFor"/>
    /// chose (double pool step 4); trips pass their route's group (<see cref="SystemLoader.GroupForTrip"/>, step 5).</para>
    /// </summary>
    internal static class InFlightReskin
    {
        /// <summary>
        /// Why <paramref name="group"/> cannot be re-skinned in flight now, or null (double pool step 4: only the target group
        /// matters; the vessel may be in the other generated system). <c>BodyReskinner.CheckQuiet</c> refuses a slot with any
        /// vessel in its SOI; parking empties the group's system, but a loaded vessel cannot be parked, and the active vessel
        /// never is.
        /// </summary>
        internal static string WhyNot(Vessel active, int group)
        {
            if (!HighLogic.LoadedSceneIsFlight) return "Not in flight.";
            if (active == null) return "No active vessel.";
            if (!PoolRegistry.IsReady) return "The body pool is not ready.";
            if (SwapTransaction.Reskinner == null) return "The body pool cannot be changed (no re-skinner).";
            if (PoolRegistry.SlotsOf(group).Count == 0) return "This build has no slot group " + group + ".";
            if (VesselParking.InGroup(active, group)) return "Your vessel is in the system that would leave KSP.";
            if (FlightGlobals.VesselsLoaded != null)
                foreach (Vessel v in FlightGlobals.VesselsLoaded)
                    if (v != null && v != active && VesselParking.InGroup(v, group))
                        return "'" + v.vesselName + "' is loaded near you and is in the system that would leave KSP.";
            return null;
        }

        /// <summary>
        /// The preload gate of the one-frame load (docs/double-pool-plan.md §5, "Gate"; R2): <see cref="Pack"/> puts every
        /// loaded vessel on rails for the unpack hold, the vessel's own included, so a one-frame load in flight needs the trip
        /// gate's rows: no loaded vessel flying in an atmosphere, and a state where stock would save
        /// (<see cref="TripCheck.ClearToSaveProblem"/>: not under acceleration, not moving over the ground, not about to crash, not
        /// on a ladder; every row is a state in which packing a vessel is unsafe). Landed and splashed vessels may stay where
        /// they are: stock packs them on every scene load. Time warp is no reason: rails warp goes on, and physics warp is
        /// stopped by the load itself (<see cref="SystemLoader"/>'s ApplyInFlight). Returns the first reason, as a sentence, or
        /// null. Not asked for a split load (double pool step 7, <see cref="SplitLoad"/>): it packs nothing, holds no unpack and
        /// never touches the vessel's own group, so none of these rows guards anything there.
        /// </summary>
        internal static string WhyNotNow(Vessel active)
        {
            if (active == null) return "No active vessel.";
            if (FlyingInAtmosphere(active)) return "Your vessel is flying in an atmosphere. Climb above it or land first.";
            if (FlightGlobals.VesselsLoaded != null)
                foreach (Vessel v in FlightGlobals.VesselsLoaded)
                    if (v != null && v != active && FlyingInAtmosphere(v))
                        return "'" + v.vesselName + "' is flying in an atmosphere near you. Wait until it has landed or is out of range.";
            return TripCheck.ClearToSaveProblem();
        }

        /// <summary>Off the ground and below its body's atmosphere top (the trip gate's "in an atmosphere" row, for any vessel).</summary>
        internal static bool FlyingInAtmosphere(Vessel v)
        {
            if (v == null || OnGround(v)) return false;
            CelestialBody b = v.mainBody;
            return b != null && b.atmosphere && v.altitude < b.atmosphereDepth;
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
        /// Clears the active vessel's target and the map view's focus when they point into the system <paramref name="group"/>
        /// shows (a pool body or a vessel there), which parking or the re-skin is about to remove or change (research 25
        /// §1.3). With <paramref name="always"/> the target is cleared wherever it points (a trip leaves its system).
        /// Returns what was cleared, for the log.
        /// </summary>
        internal static string ClearPoolTargets(Vessel active, bool always, int group)
        {
            var cleared = new List<string>();
            ITargetable t = FlightGlobals.fetch != null ? FlightGlobals.fetch.VesselTarget : null;
            if (t != null && (always || InGroup(t, group)))
            {
                cleared.Add("target " + t.GetName());
                FlightGlobals.fetch.SetVesselTarget(null, true);
            }
            PlanetariumCamera cam = PlanetariumCamera.fetch;
            MapObject focus = cam != null ? cam.target : null;
            if (focus != null && active != null && active.mapObject != null && focus != active.mapObject)
            {
                bool pool = focus.celestialBody != null ? PoolRegistry.GroupOf(focus.celestialBody) == group
                    : focus.vessel != null && VesselParking.InGroup(focus.vessel, group);
                if (pool)
                {
                    cleared.Add("map focus " + (focus.celestialBody != null ? focus.celestialBody.bodyName : focus.vessel.vesselName));
                    cam.SetTarget(active.mapObject);
                }
            }
            return cleared.Count > 0 ? string.Join(", ", cleared.ToArray()) : null;
        }

        private static bool InGroup(ITargetable t, int group)
        {
            CelestialBody b = t as CelestialBody;
            if (b != null) return PoolRegistry.GroupOf(b) == group;
            Vessel v = t.GetVessel();
            return v != null && VesselParking.InGroup(v, group);
        }

        /// <summary>
        /// Parks every vessel of the system <paramref name="group"/> shows except <paramref name="except"/>
        /// (<see cref="VesselParking.ParkPoolVesselsInFlight"/>, <c>BackupVessel</c> first). Throws when one could not be
        /// parked: a vessel left in a slot's SOI would make the apply refuse, or re-reference it to whatever body the new skin
        /// puts there.
        /// </summary>
        internal static int Park(GalaxyScenario sc, Vessel except, int group, out int expected)
        {
            int parked = VesselParking.ParkPoolVesselsInFlight(sc, except, group, out expected);
            if (parked != expected) throw new InvalidOperationException("Parked " + parked + " of " + expected + " vessels in the loaded system.");
            return parked;
        }

        /// <summary>
        /// <see cref="SkinApplier.Build"/> and <see cref="SkinApplier.Apply"/> into <paramref name="group"/> (the one entry for a
        /// re-skin). Throws when the apply fails: <c>Apply</c> has then hidden the group's slots (its rollback), or refused a
        /// system the other group shows, and the caller must not carry on as if the system were loaded (a trip reloads its
        /// backup, research 25 §3.5).
        /// </summary>
        internal static MaterializedSystem Apply(GalaxyScenario sc, int group, Vbid star, MaterializeSpec spec, string why)
        {
            MaterializedSystem sys = SkinApplier.Build(star, spec.Bodies, spec.Profile.Name, group);
            if (sys == null) throw new InvalidOperationException("The system could not be assigned to the body pool.");
            return Apply(sc, group, sys, why);
        }

        /// <summary>As above, for a system already assigned to <paramref name="group"/>'s slots (<see cref="SkinApplier.Build"/>).</summary>
        internal static MaterializedSystem Apply(GalaxyScenario sc, int group, MaterializedSystem sys, string why)
        {
            if (!SkinApplier.Apply(sc, group, sys, why))
                throw new InvalidOperationException("The re-skin failed or was refused (the target group's slots may be hidden); see the log.");
            return sys;
        }

        /// <summary>
        /// <c>PQS.ResetAndWait()</c> on every shown sphere of <paramref name="group"/>, as stock does at every flight start:
        /// without it a sphere rebuilt in flight far from the vessel never comes alive, has no quads, and a vessel landed or
        /// restored on it falls through (research 25 §1.2 item 4; P0.10: required). The other group's spheres are left alone:
        /// a vessel may be landed there. Returns the number reset.
        /// </summary>
        internal static int ResetTerrain(int group)
        {
            var names = new List<string>();
            foreach (PoolSlot s in PoolRegistry.SlotsOf(group))
            {
                if (s.IsParked || s.Body == null) continue;
                PQS pqs = s.Body.pqsController;
                if (pqs == null || !pqs.gameObject.activeInHierarchy) continue;
                pqs.ResetAndWait();
                names.Add(s.Definition.InternalName);
            }
            // Named, so a test can see that no sphere of the other group (where a vessel may be landed) was touched.
            Log.Info("In-flight re-skin: ResetAndWait on group " + group + "'s spheres: " + (names.Count > 0 ? string.Join(", ", names.ToArray()) : "none"));
            return names.Count;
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
        /// The body of <paramref name="group"/>'s ProxyStar slot (it shows that group's star), or null when it is hidden.
        /// A trip's arrival names the proxy of the group showing its destination (<c>TravelTransaction.RefIndexFor</c>).
        /// </summary>
        internal static CelestialBody ProxyStar(int group)
        {
            PoolSlot s = PoolRegistry.ProxyOf(group);
            return s == null || s.IsParked ? null : s.Body;
        }

        /// <summary>What <paramref name="group"/>'s ProxyStar slot shows now (that group's star), or null.</summary>
        internal static Vbid ProxyStarShows(int group) => PoolRegistry.ProxyOf(group)?.CurrentId;

        /// <summary>True when the active vessel's star is Kerbol (it is outside the loaded system).</summary>
        internal static bool AtHome(Vessel v) => v != null && ActiveStar.IsKerbol(ActiveStar.ForVessel(v));
    }
}
