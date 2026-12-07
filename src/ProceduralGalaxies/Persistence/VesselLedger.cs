using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Travel;

namespace ProceduralGalaxies.Persistence
{
    /// <summary>
    /// The one-place rule of P4 step 4 (<see cref="VesselPlaces"/>): after every scene load, each pid must be in the flight state
    /// or parked in one system, once. A duplicate is logged as an error and left as it is: neither copy is dropped, and
    /// <see cref="VesselParking.Restore"/> refuses to restore a pid the flight state already holds, so the save never gains a
    /// second vessel with the same pid.
    /// </summary>
    internal static class VesselLedger
    {
        /// <summary>The last check: when, in which scene, how many pids were looked at, and the duplicates found.</summary>
        internal sealed class Result
        {
            public string Scene;
            public DateTime At;
            public int Vessels;
            public List<VesselDuplicate> Duplicates = new List<VesselDuplicate>();
        }

        internal static Result Last { get; private set; }

        /// <summary>Checks the current game's flight state and the scenario's parked vessels; logs each duplicate. Returns how many.</summary>
        internal static int Check(string scene)
        {
            var places = new List<KeyValuePair<string, string>>();
            List<ProtoVessel> protos = HighLogic.CurrentGame?.flightState?.protoVessels;
            if (protos != null)
                foreach (ProtoVessel pv in protos)
                    if (pv != null) places.Add(new KeyValuePair<string, string>(pv.vesselID.ToString("N"), "the flight state"));
            GalaxyScenario sc = GalaxyScenario.Instance;
            if (sc != null)
                foreach (string system in sc.Parked.Systems)
                    foreach (ConfigNode v in ParkedIn(sc, system))
                        places.Add(new KeyValuePair<string, string>(v.GetValue("pid"), "parked in " + system));
            var result = new Result { Scene = scene, At = DateTime.UtcNow, Vessels = places.Count, Duplicates = VesselPlaces.Duplicates(places) };
            Last = result;
            foreach (VesselDuplicate d in result.Duplicates)
                Log.Error("Vessel " + d.Pid + " is in more than one place: " + string.Join(", ", ToArray(d.Places)) +
                          ". It stays as it is; a parked copy is not restored while the flight state holds the vessel.");
            return result.Duplicates.Count;
        }

        /// <summary>True when the current game's flight state holds a vessel with this pid.</summary>
        internal static bool InFlightState(Guid pid)
        {
            List<ProtoVessel> protos = HighLogic.CurrentGame?.flightState?.protoVessels;
            if (protos == null || pid == Guid.Empty) return false;
            foreach (ProtoVessel pv in protos)
                if (pv != null && pv.vesselID == pid) return true;
            return false;
        }

        private static IEnumerable<ConfigNode> ParkedIn(GalaxyScenario sc, string system)
        {
            // A system kept under an unreadable id (ParkedVesselStore.Load) is never restored, so it cannot make a second copy.
            return Core.Model.Vbid.TryParse(system, out Core.Model.Vbid id) ? sc.Parked.Get(id) : (IEnumerable<ConfigNode>)new ConfigNode[0];
        }

        private static string[] ToArray(IReadOnlyList<string> items)
        {
            var a = new string[items.Count];
            for (int i = 0; i < a.Length; i++) a[i] = items[i];
            return a;
        }
    }
}
