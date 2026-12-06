using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Tracking;
using ProceduralGalaxies.Persistence;
using ProceduralGalaxies.Pool;
using UnityEngine;

namespace ProceduralGalaxies.TrackingStation
{
    /// <summary>
    /// How many vessels each star's system holds, live and parked, keyed by the star's VBID text (Kerbol's is
    /// <c>HomeSystem.Id(seed)</c>), for the galaxy map's vessel counts (docs/double-pool-plan.md step 4b). Counts craft, EVAs,
    /// flags and unknown objects, not debris or space objects (<see cref="TrackingTypes.CountsOnMap"/>). Recounted at most
    /// every two seconds; <see cref="Revision"/> changes when a count does. Main thread.
    /// </summary>
    internal static class VesselCensus
    {
        private const float RecountSeconds = 2;

        private static Dictionary<string, int> counts = new Dictionary<string, int>(StringComparer.Ordinal);
        private static float nextAt;

        internal static int Revision { get; private set; }

        internal static IReadOnlyDictionary<string, int> Counts()
        {
            if (Time.unscaledTime >= nextAt) Recount();
            return counts;
        }

        private static void Recount()
        {
            nextAt = Time.unscaledTime + RecountSeconds;
            GalaxyScenario sc = GalaxyScenario.Instance;
            var now = new Dictionary<string, int>(StringComparer.Ordinal);
            if (sc == null || !sc.IsInitialized)
            {
                Swap(now);
                return;
            }
            string home = TrackingSource.HomeKeyFor(sc);
            if (FlightGlobals.Vessels != null)
                foreach (Vessel v in FlightGlobals.Vessels)
                {
                    if (v == null || v.mainBody == null || !TrackingTypes.CountsOnMap((int)v.vesselType)) continue;
                    string key = StarKeyOf(v.mainBody, home);
                    if (key != null) Add(now, key);
                }
            foreach (string system in sc.Parked.Systems)
            {
                if (!Vbid.TryParse(system, out Vbid id)) continue;
                foreach (ConfigNode node in sc.Parked.Get(id))
                    if (TrackingTypes.CountsOnMap(TrackingTypes.ParseVesselType(node.GetValue("type")))) Add(now, system);
            }
            Swap(now);
        }

        private static void Add(Dictionary<string, int> d, string key) => d[key] = d.TryGetValue(key, out int n) ? n + 1 : 1;

        private static void Swap(Dictionary<string, int> now)
        {
            bool same = now.Count == counts.Count;
            if (same)
                foreach (var kv in now)
                    if (!counts.TryGetValue(kv.Key, out int n) || n != kv.Value) { same = false; break; }
            if (same) return;
            counts = now;
            Revision++;
        }

        /// <summary>The star key of a live body: its system's star VBID for a pool body, Kerbol's key for a stock one; null for a hidden slot.</summary>
        internal static string StarKeyOf(CelestialBody body, string homeKey)
        {
            PoolSlot slot = PoolRegistry.Find(body);
            if (slot == null) return homeKey;
            return slot.CurrentId != null ? VbidStamping.SystemOf(slot.CurrentId).ToString() : null;
        }
    }
}
