using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Flight;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Orbits;
using ProceduralGalaxies.Pool;
using UnityEngine;

namespace ProceduralGalaxies.Flight
{
    /// <summary>
    /// The star a ship in deep space is near (docs/flying-plan.md step 4, "Drifters listed as Near Ilos"): the nearest star
    /// of any kind, loaded or not. The shown stars are checked on the spot; the generated ones within
    /// <see cref="SearchLy"/> by <see cref="StarQuery.Nearest"/> on a worker, kept per vessel until it moves a hundredth of a
    /// light year or the root moves. Until a worker answers, the nearest shown star stands in. Main thread (the query on a
    /// worker uses Core only).
    /// </summary>
    internal static class Drifters
    {
        internal const double SearchLy = 6;
        private const double MovedLy = 0.01;

        internal struct Near
        {
            public Vbid Star;
            public double DistanceM;
            public bool Known => Star != null;
        }

        private sealed class Entry
        {
            public Double3 At;
            public int Moves;
            public Task<FoundStar?> Query;
            public Vbid Found;
            public double FoundM = double.NaN;
            public bool Announced;
        }

        private static readonly Dictionary<Guid, Entry> cache = new Dictionary<Guid, Entry>();

        /// <summary>Queries started (dev readout: the list does not query again every refresh).</summary>
        internal static int Queries { get; private set; }

        /// <summary>The nearest star to <paramref name="v"/> (in the gap); not known when the vessel is not about the root.</summary>
        internal static Near For(Vessel v)
        {
            var near = new Near { DistanceM = double.NaN };
            if (v == null || v.orbit == null || !OriginRoot.IsOrigin(v.mainBody)) return near;
            double ut = Planetarium.GetUniversalTime();
            Vector3d world = v.GetWorldPos3D();
            CelestialBody shown = OriginRoot.NearestShownStar(world);
            if (shown != null)
            {
                near.Star = OriginRoot.IdOf(shown);
                near.DistanceM = (shown.position - world).magnitude;
            }
            Vector3d p = OriginRoot.ReadPos(v.orbit, ut);
            var at = new Double3(p.x, p.y, p.z);
            if (!cache.TryGetValue(v.id, out Entry e) || e.Moves != OriginRoot.Moves || (e.At - at).Length > MovedLy * FlightConstants.MetresPerLy)
            {
                e = new Entry { At = at, Moves = OriginRoot.Moves };
                cache[v.id] = e;
                UI.GalaxyContext ctx = UI.GalaxyContext.Get();
                if (ctx != null && OriginRoot.GalacticOfLayout(at, out GalaxyPosition galactic))
                {
                    Core.Generation.SectorGenerator stars = ctx.Stars;
                    e.Query = Task.Run(() => StarQuery.Nearest(stars, galactic, SearchLy));
                    Queries++;
                }
            }
            if (e.Query != null && e.Query.IsCompleted)
            {
                if (!e.Query.IsFaulted && e.Query.Result.HasValue)
                {
                    e.Found = e.Query.Result.Value.Star.Id;
                    e.FoundM = e.Query.Result.Value.DistanceLy * FlightConstants.MetresPerLy;
                }
                else if (e.Query.IsFaulted) Log.Warn("Drifters: the star query failed: " + e.Query.Exception?.GetBaseException().Message);
                e.Query = null;
            }
            if (e.Found != null && (near.Star == null || e.FoundM < near.DistanceM))
            {
                near.Star = e.Found;
                near.DistanceM = e.FoundM;
            }
            return near;
        }

        /// <summary>True once when a query has ended since the last call (the Tracking Station list then refreshes).</summary>
        internal static bool Poll()
        {
            bool any = false;
            foreach (Entry e in cache.Values)
                if (e.Query != null && e.Query.IsCompleted && !e.Announced)
                {
                    e.Announced = true;
                    any = true;
                }
            return any;
        }
    }
}
