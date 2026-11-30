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
    /// for unloaded vessels only (Tracking Station / Space Center): never call them on a loaded or unpacked vessel.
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

            // M1-VERIFY: ProtoVessel.Save(node) is the right serializer for an unloaded vessel (research 03 open question 5;
            // a forum report says vessel.protoVessel.Save threw for loaded vessels, which this path never sees).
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
            if (v != null)
            {
                // M1-VERIFY: removing an unloaded Vessel without Die() (which would fire destroy events, fail contracts and
                // kill crew). Randomized-KSP-Systems also calls Game.DestroyVessel; its effect on 1.12.5 is unverified, so
                // only the FlightGlobals list and the GameObject are touched here.
                FlightGlobals.RemoveVessel(v);
                v.DestroyVesselComponents();
                UnityEngine.Object.Destroy(v.gameObject);
            }

            // M1-VERIFY: the crew of a parked vessel stay "Assigned" with no vessel in flightState; stock may mark them
            // missing or respawn them on the next load (research 03 §6, open question 4).
            string crew = CrewNames(node);
            if (crew.Length > 0) Log.Warn("Parked vessel " + label + " carries crew: " + crew);

            Vbid system = VbidStamping.SystemOf(body);
            scenario.Parked.Add(system, node);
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
            VbidStamping.Forget(pid);
            if (pv.orbitSnapShot != null) pv.orbitSnapShot.ReferenceBodyIndex = index;
            // M1-VERIFY: ProtoVessel.Load(FlightState) adds the proto to flightState.protoVessels and spawns the Vessel
            // (Contract Configurator / Kopernicus pattern, research 09 §6 step 9). Checked below.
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

        private static string CrewNames(ConfigNode vessel)
        {
            var names = new List<string>();
            foreach (ConfigNode part in vessel.GetNodes("PART"))
                foreach (string c in part.GetValues("crew")) names.Add(c);
            return string.Join(", ", names.ToArray());
        }
    }
}
