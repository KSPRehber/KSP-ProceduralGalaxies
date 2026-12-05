using System;
using System.Collections.Generic;
using System.Globalization;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Pool;
using UnityEngine;

namespace ProceduralGalaxies.Persistence
{
    /// <summary>
    /// Moves vessels between <c>HighLogic.CurrentGame.flightState.protoVessels</c> and the scenario's
    /// <see cref="ParkedVesselStore"/> (research 03 §6 option 1, research 09 §6 steps 4 and 9). Park and restore are
    /// for unloaded vessels only: never call them on a loaded or unpacked vessel.
    /// <list type="bullet">
    /// <item>Tracking Station and Space Center: <see cref="Park"/> and <see cref="ParkPoolVessels"/> work on the protos,
    /// which are fresh from the save the scene was loaded from.</item>
    /// <item>Flight (P4 step 2, research 25 §1.3): protos go stale between saves (an unloaded vessel that changed SOI on
    /// rails still has its old orbit in its proto), so <see cref="ParkInFlight"/> and <see cref="ParkPoolVesselsInFlight"/>
    /// pick vessels by their live main body and call <c>BackupVessel()</c> before parking each one.</item>
    /// </list>
    /// </summary>
    public static class VesselParking
    {
        /// <summary>
        /// Parks one vessel under the system of <paramref name="body"/> (or of its stamped body when null).
        /// Returns the stored node, or null on failure (the vessel is then left untouched).
        /// </summary>
        public static ConfigNode Park(ProtoVessel pv, GalaxyScenario scenario, Vbid body = null)
        {
            if (pv == null || scenario == null) return null;
            FlightState state = HighLogic.CurrentGame?.flightState;
            if (state == null) return null;
            string label = "'" + pv.vesselName + "' (pid " + pv.vesselID.ToString("N") + ")";

            if (pv.vesselRef != null && pv.vesselRef.loaded)
            {
                Log.Error("Refusing to park loaded vessel " + label + "; leave flight first");
                return null;
            }

            // Verified in M1: ProtoVessel.Save(node) serialises unloaded vessels correctly (hundreds of park/restore cycles). It
            // is never used on a loaded vessel, for which a forum report says it threw.
            var node = new ConfigNode("VESSEL");
            pv.Save(node);
            ConfigNode orbit = node.GetNode("ORBIT");
            if (orbit == null)
            {
                Log.Error("Cannot park " + label + ": ProtoVessel.Save wrote no ORBIT node");
                return null;
            }
            int refIndex = pv.orbitSnapShot != null ? pv.orbitSnapShot.ReferenceBodyIndex : VbidStamping.ReadRef(orbit);
            string stamped = VbidStamping.Stamp(orbit, refIndex, label);
            if (body == null && !Vbid.TryParse(stamped, out body))
            {
                Log.Error("Cannot park " + label + ": REF " + refIndex + " is not a materialized pool body (stamp '" + (stamped ?? "<none>") + "')");
                return null;
            }
            // When the caller names the body (reconcile), it wins over the slot's current content.
            orbit.SetValue(VbidStamping.KeyBody, body.ToString(), true);
            orbit.RemoveValue("REF");
            node.SetValue("PG_PARKED_UT", Planetarium.GetUniversalTime().ToString("R", CultureInfo.InvariantCulture), true);

            if (!state.protoVessels.Remove(pv))
                Log.Warn("Parking " + label + ": it was not in flightState.protoVessels");

            Vessel v = pv.vesselRef;
            Diagnostics.LeakWatch.Track(pv, "parking.parkedProto");
            Diagnostics.LeakWatch.Track(v, "parking.parkedVessel");
            if (v != null)
            {
                // M1-VERIFY: removing an unloaded Vessel without Die() (which would fire destroy events, fail contracts and
                // kill crew). Randomized-KSP-Systems also calls Game.DestroyVessel; its effect on 1.12.5 is unverified, so
                // only the FlightGlobals list and the GameObject are touched here.
                FlightGlobals.RemoveVessel(v);
                v.DestroyVesselComponents();
                UnityEngine.Object.Destroy(v.gameObject);
            }

            // The crew stay Assigned while away; AwayCrew stops stock's roster check from marking them Missing.
            List<string> crew = AwayCrew.CrewOf(node);
            if (crew.Count > 0) Log.Info("Parked vessel " + label + " carries crew, kept Assigned while away: " + string.Join(", ", crew.ToArray()));

            Vbid system = VbidStamping.SystemOf(body);
            scenario.Parked.Add(system, node);
            // The ground under it must not change when the system is generated again (looks phase B2).
            scenario.Parked.PinSurface(system, system.Equals(scenario.CurrentSystem) ? SurfacePins.Of(scenario.Materialized) : Core.Surface.SurfaceGenerator.Version);
            Log.Info("Parked " + label + " (persistentId " + pv.persistentId + ", sit " + pv.situation + ") at " + body + " under system " + system);
            return node;
        }

        /// <summary>Parks every unloaded vessel whose REF is a pool slot. Returns the number parked.</summary>
        public static int ParkPoolVessels(GalaxyScenario scenario)
        {
            FlightState state = HighLogic.CurrentGame?.flightState;
            if (state == null) return 0;
            var poolIndices = new HashSet<int>();
            foreach (PoolSlot s in PoolRegistry.Slots)
                if (s.Body != null) poolIndices.Add(s.Body.flightGlobalsIndex);

            var toPark = new List<ProtoVessel>();
            foreach (ProtoVessel pv in state.protoVessels)
                if (pv.orbitSnapShot != null && poolIndices.Contains(pv.orbitSnapShot.ReferenceBodyIndex)) toPark.Add(pv);

            int parked = 0;
            foreach (ProtoVessel pv in toPark)
                if (Park(pv, scenario) != null) parked++;
            if (parked != toPark.Count) Log.Error("Parked " + parked + " of " + toPark.Count + " pool vessels; the rest still reference pool slots");
            return parked;
        }

        /// <summary>
        /// True when <paramref name="v"/>'s live main body is a pool body, i.e. the vessel is in the loaded generated system
        /// (hidden slots have no vessels: their vessels are parked before they are hidden).
        /// </summary>
        public static bool InPoolSystem(Vessel v) => v != null && v.mainBody != null && PoolRegistry.IsPoolBody(v.mainBody);

        /// <summary>The live vessels in the loaded generated system, by their live main body, except <paramref name="except"/>.</summary>
        public static List<Vessel> PoolSystemVessels(Vessel except = null)
        {
            var list = new List<Vessel>();
            if (FlightGlobals.Vessels == null) return list;
            foreach (Vessel v in FlightGlobals.Vessels)
                if (v != null && v != except && InPoolSystem(v)) list.Add(v);
            return list;
        }

        /// <summary>
        /// Parks one unloaded vessel in flight (P4 step 2, research 25 §1.3): <c>BackupVessel()</c> copies its live orbit into
        /// its proto (an unloaded vessel's proto is the one in the flight state, updated in place), then <see cref="Park"/>.
        /// Returns the stored node, or null (the vessel is left as it is) when it is loaded or parking fails.
        /// </summary>
        public static ConfigNode ParkInFlight(Vessel v, GalaxyScenario scenario)
        {
            if (v == null || scenario == null) return null;
            if (v.loaded)
            {
                Log.Error("Refusing to park loaded vessel '" + v.vesselName + "' in flight; it must be out of physics range");
                return null;
            }
            // Decompile (Assembly-CSharp:Vessel.cs:4398-4422): for an unloaded vessel BackupVessel refreshes the existing proto
            // (orbit snapshot, name, type, flight plan) and returns it, so the proto stays the flight state's own object.
            ProtoVessel pv = v.BackupVessel();
            if (pv == null)
            {
                Log.Error("Cannot park '" + v.vesselName + "' in flight: BackupVessel returned no proto");
                return null;
            }
            List<ProtoVessel> protos = HighLogic.CurrentGame?.flightState?.protoVessels;
            if (protos != null && !protos.Contains(pv))
                Log.Warn("Parking '" + v.vesselName + "' in flight: its proto is not in the flight state (it is parked anyway)");
            return Park(pv, scenario);
        }

        /// <summary>
        /// Parks every live vessel in the loaded generated system except <paramref name="except"/> (flight; the traveller of
        /// a trip). Loaded vessels cannot be parked and are counted as failures (the trip gate refuses loaded neighbours).
        /// Returns the number parked; <paramref name="expected"/> is how many were found.
        /// </summary>
        public static int ParkPoolVesselsInFlight(GalaxyScenario scenario, Vessel except, out int expected)
        {
            List<Vessel> toPark = PoolSystemVessels(except);
            expected = toPark.Count;
            int parked = 0;
            foreach (Vessel v in toPark)
                if (ParkInFlight(v, scenario) != null) parked++;
            if (parked != toPark.Count) Log.Error("Parked " + parked + " of " + toPark.Count + " vessels in the loaded system (flight)");
            return parked;
        }

        /// <summary>
        /// Restores one parked node into the flight state once its body is materialized again. Returns the new
        /// ProtoVessel, or null (the node stays parked) on failure.
        /// </summary>
        public static ProtoVessel Restore(ConfigNode parked, GalaxyScenario scenario)
        {
            FlightState state = HighLogic.CurrentGame?.flightState;
            if (state == null || parked == null) return null;
            string label = VbidStamping.Label(parked);
            ConfigNode node = parked.CreateCopy();
            ConfigNode orbit = node.GetNode("ORBIT");
            if (orbit == null || !Vbid.TryParse(orbit.GetValue(VbidStamping.KeyBody), out Vbid body))
            {
                Log.Error("Cannot restore " + label + ": no readable PG_BODY");
                return null;
            }
            PoolSlot slot = PoolRegistry.FindShowing(body);
            if (slot?.Body == null)
            {
                Log.Error("Cannot restore " + label + ": " + body + " is not materialized in any slot; it stays parked");
                return null;
            }

            // Set REF before constructing; do not rely on onProtoVesselLoad firing for our own ProtoVessels (research 03 §2.2).
            int index = slot.Body.flightGlobalsIndex;
            orbit.SetValue("REF", index.ToString(CultureInfo.InvariantCulture), true);
            orbit.SetValue(VbidStamping.KeySlot, slot.Definition.Slot.ToString(CultureInfo.InvariantCulture), true);
            node.RemoveValue("PG_PARKED_UT");

            Guid pid = VbidStamping.ReadPid(node);
            uint persistentId = 0;
            node.TryGetValue("persistentId", ref persistentId);

            ProtoVessel pv = new ProtoVessel(node, HighLogic.CurrentGame);
            Diagnostics.LeakWatch.Track(pv, "parking.restoredProto");
            VbidStamping.Forget(pid);
            if (pv.orbitSnapShot != null) pv.orbitSnapShot.ReferenceBodyIndex = index;
            // Verified in M1: ProtoVessel.Load(FlightState) spawns the Vessel but does not add the proto to
            // flightState.protoVessels; that is done below.
            pv.Load(state);
            if (!state.protoVessels.Contains(pv))
            {
                Log.Warn("ProtoVessel.Load did not add " + label + " to flightState; adding it");
                state.protoVessels.Add(pv);
            }

            // M1-VERIFY: persistentId may be reassigned on a collision (research 03 quirk 17).
            if (pv.vesselID != pid) Log.Error("Restored " + label + " has a new pid " + pv.vesselID.ToString("N"));
            if (pv.persistentId != persistentId)
                Log.Error("Restored " + label + " has a new persistentId " + pv.persistentId + " (was " + persistentId + ")");

            // Deliberately no onNewVesselCreated: listeners treat it as a fresh launch (contracts, progress, Kerbalism).
            scenario.Parked.Remove(VbidStamping.SystemOf(body), parked);
            Log.Info("Restored " + label + " at " + body + " (slot " + slot.Definition.InternalName + ", REF " + index + ")");
            return pv;
        }

        /// <summary>Restores every parked vessel of a system. Returns how many came back.</summary>
        public static int RestoreSystem(Vbid system, GalaxyScenario scenario)
        {
            var nodes = new List<ConfigNode>(scenario.Parked.Get(system));
            int restored = 0;
            foreach (ConfigNode n in nodes)
                if (Restore(n, scenario) != null) restored++;
            if (restored != nodes.Count) Log.Error("Restored " + restored + " of " + nodes.Count + " parked vessels of " + system);
            return restored;
        }
    }
}
