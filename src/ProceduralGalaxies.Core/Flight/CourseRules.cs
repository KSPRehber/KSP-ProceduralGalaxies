using System;
using System.Collections.Generic;
using System.Globalization;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Orbits;

namespace ProceduralGalaxies.Core.Flight
{
    /// <summary>A star the look-ahead may meet: its place in the layout frame and its sphere of influence.</summary>
    public readonly struct CourseStar
    {
        public CourseStar(Vbid id, Double3 positionM, double sphereOfInfluenceM)
        {
            Id = id ?? throw new ArgumentNullException(nameof(id));
            PositionM = positionM;
            SphereOfInfluenceM = sphereOfInfluenceM;
        }

        public Vbid Id { get; }
        public Double3 PositionM { get; }
        public double SphereOfInfluenceM { get; }
    }

    /// <summary>The first star whose sphere of influence a straight path enters.</summary>
    public readonly struct CourseHit
    {
        public CourseHit(Vbid id, double entryM, double missM, double sphereOfInfluenceM)
        {
            Id = id;
            EntryM = entryM;
            MissM = missM;
            SphereOfInfluenceM = sphereOfInfluenceM;
        }

        public Vbid Id { get; }

        /// <summary>Distance along the path to the SOI edge (0 when the ship is inside already), metres.</summary>
        public double EntryM { get; }

        /// <summary>How far the path passes from the star's centre at its closest, metres.</summary>
        public double MissM { get; }

        public double SphereOfInfluenceM { get; }

        public override string ToString() =>
            Id + " entry " + EntryM.ToString("E3", CultureInfo.InvariantCulture) + " m, miss " + MissM.ToString("E3", CultureInfo.InvariantCulture) + " m";
    }

    /// <summary>
    /// R19: the approach guard without a flight record. When a warp drive (or time warp) moves the active ship through the
    /// gap and no flight record names a star, the guard looks ahead along the ship's straight path for the first star whose
    /// sphere of influence the path enters within <see cref="LookAheadM"/>, loaded or not, and treats that star as the
    /// target: the throttle, the load at the approach radius, the stop at the SOI edge (FD12, FD22). Pure.
    /// </summary>
    public static class CourseRules
    {
        /// <summary>
        /// Real seconds of travel at the top warp rate the look-ahead covers beyond the guard's own watch radius. The course is
        /// checked about once a second, so a star found at the window's far end leaves the guard several seconds to spare.
        /// </summary>
        public const double LookAheadSeconds = 5;

        /// <summary>A star query covers this many look-ahead windows around the ship, so one lasts while the ship flies one.</summary>
        public const double QueryReach = 2;

        /// <summary>A ship inside an SOI but past this share of its radius and moving outward is leaving it, not arriving.</summary>
        public const double LeavingShare = 1 - ApproachGuardRules.OvershootShare;

        /// <summary>The look-ahead never reaches further than this (a 3,000 c ship at 100,000×), light years.</summary>
        public const double MaxLookAheadLy = 60;

        /// <summary>
        /// How far ahead the path is searched for an SOI: the largest approach radius (10 SOIs of the largest sphere, the
        /// galactic centre's), plus the top warp rate's watch margin (<see cref="ApproachGuardRules.WatchRadiusM"/>), plus
        /// <see cref="LookAheadSeconds"/> real seconds at the top warp rate. Capped by <see cref="MaxLookAheadLy"/>.
        /// </summary>
        public static double LookAheadM(double speedMps, double topRate, double frameSeconds = ApproachRules.FrameSeconds,
            double largestSphereOfInfluenceM = FlightConstants.CentralBlackHoleSoiM)
        {
            double v = double.IsNaN(speedMps) || double.IsInfinity(speedMps) ? 0 : Math.Abs(speedMps);
            double rate = topRate >= 1 ? topRate : 1;
            double frame = frameSeconds > 0 ? frameSeconds : ApproachRules.FrameSeconds;
            double reach = FlightConstants.ApproachSoiMultiple * Math.Max(largestSphereOfInfluenceM, FlightConstants.StarSoiM)
                           + v * rate * (frame / ApproachRules.StepShare + LookAheadSeconds);
            return Math.Min(reach, MaxLookAheadLy * FlightConstants.MetresPerLy);
        }

        /// <summary>
        /// The highest warp rate the look-ahead still covers at <paramref name="speedMps"/>: above it <see cref="LookAheadM"/>
        /// is cut short by <see cref="MaxLookAheadLy"/>, and a star beyond the window could be reached within the guard's watch
        /// margin plus <see cref="LookAheadSeconds"/>. About 1.2e7× at 30 c, 1.2e6× at 300 c: BetterTimeWarp's sets reach
        /// 1e7× (and any rate in a set of the player's own). Infinity when the ship does not move.
        /// </summary>
        public static double MaxRateCovered(double speedMps, double frameSeconds = ApproachRules.FrameSeconds,
            double largestSphereOfInfluenceM = FlightConstants.CentralBlackHoleSoiM)
        {
            double v = double.IsNaN(speedMps) || double.IsInfinity(speedMps) ? 0 : Math.Abs(speedMps);
            if (!(v > 0)) return double.PositiveInfinity;
            double frame = frameSeconds > 0 ? frameSeconds : ApproachRules.FrameSeconds;
            double room = MaxLookAheadLy * FlightConstants.MetresPerLy -
                          FlightConstants.ApproachSoiMultiple * Math.Max(largestSphereOfInfluenceM, FlightConstants.StarSoiM);
            return Math.Max(1, room / (v * (frame / ApproachRules.StepShare + LookAheadSeconds)));
        }

        /// <summary>
        /// Where a straight path from <paramref name="fromM"/> along <paramref name="direction"/> enters a sphere: the distance
        /// along the path to its edge, 0 when <paramref name="fromM"/> is inside, NaN when the path misses it or it lies behind.
        /// <paramref name="missM"/> is the path's closest distance to the centre.
        /// </summary>
        public static double EntryDistanceM(Double3 fromM, Double3 direction, Double3 centreM, double radiusM, out double missM)
        {
            missM = double.NaN;
            double len = direction.Length;
            if (!(len > 0) || !(radiusM > 0)) return double.NaN;
            Double3 d = direction / len;
            Double3 m = centreM - fromM;
            double along = Double3.Dot(m, d);
            double d2 = m.LengthSquared;
            double miss2 = Math.Max(0, d2 - along * along);
            missM = along > 0 ? Math.Sqrt(miss2) : Math.Sqrt(d2);
            if (d2 <= radiusM * radiusM)
            {
                // Inside (an overshoot): 0. A ship just out of a star's SOI and moving away (it left that system a moment ago)
                // can read a hair inside by the layout's arithmetic: that is not a star on the course.
                bool leaving = along <= 0 && d2 >= LeavingShare * LeavingShare * radiusM * radiusM;
                return leaving ? double.NaN : 0;
            }
            if (along <= 0) return double.NaN;
            double r2 = radiusM * radiusM;
            if (miss2 > r2) return double.NaN;
            return Math.Max(0, along - Math.Sqrt(r2 - miss2));
        }

        /// <summary>
        /// The first star in <paramref name="stars"/> whose SOI the path enters within <paramref name="lookAheadM"/>, or null.
        /// Ties go to the lower star id (ordinal), so the answer does not depend on the list's order.
        /// </summary>
        public static CourseHit? First(Double3 fromM, Double3 velocityMps, IEnumerable<CourseStar> stars, double lookAheadM)
        {
            if (stars == null) throw new ArgumentNullException(nameof(stars));
            if (!(velocityMps.Length > 0) || !(lookAheadM > 0)) return null;
            CourseHit? best = null;
            foreach (CourseStar s in stars)
            {
                double entry = EntryDistanceM(fromM, velocityMps, s.PositionM, s.SphereOfInfluenceM, out double miss);
                if (double.IsNaN(entry) || entry > lookAheadM) continue;
                if (best.HasValue)
                {
                    int c = entry.CompareTo(best.Value.EntryM);
                    if (c > 0 || (c == 0 && string.CompareOrdinal(s.Id.ToString(), best.Value.Id.ToString()) >= 0)) continue;
                }
                best = new CourseHit(s.Id, entry, miss, s.SphereOfInfluenceM);
            }
            return best;
        }

        /// <summary>
        /// True when a star query made at <paramref name="queryCentreM"/> with radius <paramref name="queryRadiusM"/> still
        /// holds every star within <paramref name="lookAheadM"/> of a ship at <paramref name="shipM"/> (in any direction, so
        /// the ship may turn without a new query).
        /// </summary>
        public static bool QueryCovers(Double3 queryCentreM, double queryRadiusM, Double3 shipM, double lookAheadM) =>
            queryRadiusM > 0 && Double3.Distance(queryCentreM, shipM) + lookAheadM <= queryRadiusM;

        /// <summary>
        /// Whether a course star held from an earlier look-ahead is still kept while the ship is not moving fast (the drive off,
        /// 1×): yes while the ship is within one and a half approach radii of it, so the guard can finish what it started there
        /// (R18's drop-out, the SOI stop, the fly-in).
        /// </summary>
        public static bool KeepWhileStill(double distanceM, double sphereOfInfluenceM) =>
            !double.IsNaN(distanceM) && distanceM <= 1.5 * FlightConstants.ApproachSoiMultiple * sphereOfInfluenceM;
    }
}
