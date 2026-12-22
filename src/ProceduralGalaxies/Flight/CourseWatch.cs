using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Flight;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Orbits;
using ProceduralGalaxies.Core.Systems;
using ProceduralGalaxies.Pool;
using UnityEngine;

namespace ProceduralGalaxies.Flight
{
    /// <summary>
    /// R19: the approach guard for a ship no flight record guards. While a warp drive or time warp moves the active ship
    /// through the gap, about once a second it looks ahead along the ship's straight path (<see cref="CourseRules"/>) for the
    /// first star whose sphere of influence the path enters: the shown stars by their bodies, the others (and the galactic
    /// centre) by the same star lookup the drifters use (<see cref="StarQuery"/> on a worker, positions from the live layout
    /// as <see cref="OriginRoot.WorldOfStar"/> gives them). The star found is handed to <see cref="ApproachGuard"/> as a
    /// stand-in flight record (<see cref="FlightRecord.SourceCourse"/>: never saved, never in the book), so the guard lowers
    /// warp, loads it at the approach radius and stops the drive at its SOI edge as for a recorded star (FD12, FD22).
    /// <para>Zero cost when nothing is near: nothing at all while the ship is not moving under a drive or time warp, a time
    /// comparison per physics step otherwise, a few vector sums once a second, and a star query only when the ship has
    /// flown out of the last one's reach.</para>
    /// The star stays held while the ship is still (the drive off, 1×) near it, so the guard can finish there (R18's
    /// drop-out, the SOI stop, the fly-in); it is let go when the ship turns off the course, arrives, or another vessel
    /// becomes active. Main thread (the query uses Core only).
    /// </summary>
    internal static class CourseWatch
    {
        /// <summary>Real seconds between course checks while the ship moves (the look-ahead covers five at top warp).</summary>
        internal const float CheckSeconds = 1f;

        private static Guid heldVessel;
        private static FlightRecord held;
        private static double heldSoi;
        private static float nextCheck;
        // The top rate the last check's look-ahead was computed for: a BetterTimeWarp set switch checks again at once.
        private static double checkedTop = double.NaN;
        // The highest rate the capped look-ahead covers at the last check's speed (CourseRules.MaxRateCovered), and for whom.
        private static double capRate = double.PositiveInfinity;
        private static Guid capVessel;
        // The speed the last check's look-ahead and cap were made for (NaN while the ship is not moving in the gap): R40.
        private static double checkedSpeed = double.NaN;

        // The last finished query: the stars near the ship (not shown ones; those are read live), where and how far it reached.
        private static List<CourseStar> found = new List<CourseStar>();
        private static Double3 foundCentre;
        private static double foundRadius;
        private static int foundMoves = -1;
        private static Task<List<CourseStar>> query;
        private static Double3 queryCentre;
        private static double queryRadius;
        private static int queryMoves;

        // ---- readouts (dev routes and the in-game test)
        internal static int Checks { get; private set; }
        internal static int Queries { get; private set; }
        internal static int Finds { get; private set; }
        internal static string Last { get; private set; }
        internal static double LastLookAheadM { get; private set; } = double.NaN;
        internal static double LastEntryM { get; private set; } = double.NaN;
        internal static int LastCandidates { get; private set; }
        internal static readonly List<string> Events = new List<string>();

        /// <summary>The stand-in record for <paramref name="v"/>'s course star, or null.</summary>
        internal static FlightRecord Held(Vessel v) => held != null && v != null && v.id == heldVessel ? held : null;

        /// <summary>Checks at the next physics step (a drive started, stopped or changed speed).</summary>
        internal static void Wake() => nextCheck = 0;

        /// <summary>
        /// The highest warp rate the look-ahead covers for <paramref name="v"/> (its 60 ly cap binds above about 1.2e7× at
        /// 30 c); infinity when it covers any rate the ship may use. The guard holds warp to it while no flight record names a
        /// star (BetterTimeWarp's 1e7×, or a set of the player's own).
        /// </summary>
        internal static double RateCap(Vessel v) => v != null && v.id == capVessel ? capRate : double.PositiveInfinity;

        /// <summary>
        /// R40: the speed (<see cref="CourseVelocity"/>'s) the last check's look-ahead and warp cap were made for, while it
        /// looks ahead for <paramref name="v"/>; NaN otherwise. The guard checks again before a physics step once the speed
        /// is above it.
        /// </summary>
        internal static double CheckedSpeedMps(Vessel v) => v != null && v.id == capVessel ? checkedSpeed : double.NaN;

        internal static void Release(string why)
        {
            if (held == null) return;
            AddEvent("let go of " + StarPlaces.NameOf(held.Star) + " (" + held.Star + "): " + why);
            held = null;
        }

        /// <summary>
        /// Once per physics step from the guard, for the active vessel while no flight record names a star: the stand-in
        /// record for the star on its course, or null.
        /// </summary>
        internal static FlightRecord Tick(Vessel v)
        {
            if (v == null) return null;
            if (held != null && v.id != heldVessel) Release("another vessel is active");
            if (v.id != capVessel)
            {
                capRate = double.PositiveInfinity;
                checkedSpeed = double.NaN;
            }
            double top = TopRate();
            if (top != checkedTop)
            {
                // A faster (or slower) set of rates: the look-ahead and its query follow now, not at the next second.
                if (!double.IsNaN(checkedTop)) AddEvent("the top warp rate is now " + top.ToString("0.#", CultureInfo.InvariantCulture) + "×: checking again");
                checkedTop = top;
                nextCheck = 0;
            }
            if (Time.unscaledTime < nextCheck) return held;
            nextCheck = Time.unscaledTime + CheckSeconds;
            try
            {
                Check(v);
            }
            catch (Exception e)
            {
                Last = "the check threw: " + e.Message;
                Log.Error("Course watch: the check threw: " + e);
                nextCheck = Time.unscaledTime + 5f;
            }
            return held;
        }

        private static void Check(Vessel v)
        {
            CelestialBody root = OriginRoot.Body;
            bool gap = root != null && v.orbit != null && OriginRoot.IsOrigin(v.mainBody);
            if (!gap)
            {
                capRate = double.PositiveInfinity;
                checkedSpeed = double.NaN;
                // In a system: the guard sees an arrival in the held star's own system and lets go there.
                if (held != null && !StarPlaces.InSystemOf(v, held.Star)) Release("the vessel is in another system");
                return;
            }
            bool moving = TimeWarp.CurrentRate > 1.001f || WarpDrives.EngagedOn(v) != null;
            double ut = Planetarium.GetUniversalTime();
            Double3 p = D(OriginRoot.ReadPos(v.orbit, ut));
            if (!moving)
            {
                checkedSpeed = double.NaN;
                if (held != null && !CourseRules.KeepWhileStill(DistanceTo(held.Star, p, ut), heldSoi)) Release("the vessel is still, away from it");
                return;
            }
            Checks++;
            Vector3d vel = CourseVelocity(v, ut);
            double speed = vel.magnitude;
            capVessel = v.id;
            capRate = CourseRules.MaxRateCovered(speed);
            checkedSpeed = speed;
            double look = CourseRules.LookAheadM(speed, Math.Min(TopRate(), capRate));
            LastLookAheadM = look;
            Query(p, look);
            List<CourseStar> stars = Candidates(ut);
            LastCandidates = stars.Count;
            CourseHit? hit = CourseRules.First(p, D(vel), stars, look);
            LastEntryM = hit.HasValue ? hit.Value.EntryM : double.NaN;
            if (hit.HasValue)
            {
                if (held == null || v.id != heldVessel || !held.Star.Equals(hit.Value.Id)) Hold(v, hit.Value, speed);
                return;
            }
            if (held != null) Release("no longer on the course");
        }

        /// <summary>
        /// The ship's velocity along its course about the root, in the layout frame (as <see cref="OriginRoot.ReadVel"/>): its
        /// orbital velocity, plus the speed of an engaged drive that moves it by position. Also R36's course cue.
        /// </summary>
        internal static Vector3d CourseVelocity(Vessel v, double ut)
        {
            Vector3d vel = OriginRoot.ReadVel(v.orbit, ut);
            double drive = WarpDrives.TranslationSpeedMps(v);
            // A drive that moves the ship by position (Blueshift at 1x) does so along the control part's up; USI along its own
            // part's up (IWarpDriveCourse).
            Vector3d? along = drive > 0 ? WarpDrives.TranslationDirection(v) : null;
            if (drive > 0 && (along.HasValue || v.ReferenceTransform != null))
                vel += Planetarium.Zup.LocalToWorld((along ?? (Vector3d)v.ReferenceTransform.up).xzy).normalized * drive;
            return vel;
        }

        private static void Hold(Vessel v, CourseHit hit, double speed)
        {
            heldVessel = v.id;
            heldSoi = hit.SphereOfInfluenceM;
            held = new FlightRecord(FlightRecords.Key(v.id), FlightRecords.ShownName(v), hit.Id, Planetarium.GetUniversalTime(), double.NaN, FlightRecord.SourceCourse);
            Finds++;
            AddEvent("on the course: " + StarPlaces.NameOf(hit.Id) + " (" + hit + ") at " + speed.ToString("E3", CultureInfo.InvariantCulture) +
                     " m/s, looking " + LastLookAheadM.ToString("E3", CultureInfo.InvariantCulture) + " m ahead");
        }

        private static double DistanceTo(Vbid star, Double3 p, double ut)
        {
            CelestialBody b = StarPlaces.BodyOf(star);
            if (b != null && b.orbit != null && OriginRoot.IsOrigin(b.referenceBody)) return Double3.Distance(D(OriginRoot.ReadPos(b.orbit, ut)), p);
            if (!StarPlaces.WorldPosition(star, out Vector3d world)) return double.NaN;
            return Double3.Distance(OriginRoot.LayoutOfWorld(world), p);
        }

        /// <summary>
        /// The highest warp rate listed, rails or physics (the player may raise warp to it between two checks). By value:
        /// BetterTimeWarp's sets need not ascend.
        /// </summary>
        private static double TopRate()
        {
            if (TimeWarp.fetch == null) return ApproachRules.TopRate(ApproachRules.StockWarpRates);
            double top = 1;
            float[] rails = TimeWarp.fetch.warpRates, physics = TimeWarp.fetch.physicsWarpRates;
            if (rails != null) foreach (float f in rails) top = Math.Max(top, f);
            if (physics != null) foreach (float f in physics) top = Math.Max(top, f);
            return top;
        }

        // ------------------------------------------------------------------ the stars near the course

        /// <summary>
        /// Starts a query when the last one does not reach a look-ahead window from the ship in every direction (or the root
        /// moved since); takes in a finished one. The stars of an unfinished query are not used: the last finished one stands.
        /// </summary>
        private static void Query(Double3 p, double look)
        {
            if (query != null && query.IsCompleted)
            {
                if (!query.IsFaulted && query.Result != null && queryMoves == OriginRoot.Moves)
                {
                    found = query.Result;
                    foundCentre = queryCentre;
                    foundRadius = queryRadius;
                    foundMoves = queryMoves;
                }
                else if (query.IsFaulted) Log.Warn("Course watch: the star query failed: " + query.Exception?.GetBaseException().Message);
                query = null;
            }
            bool covered = foundMoves == OriginRoot.Moves && CourseRules.QueryCovers(foundCentre, foundRadius, p, look);
            if (covered || query != null) return;
            UI.GalaxyContext ctx = UI.GalaxyContext.Get();
            LayoutAnchor anchor = OriginRoot.CurrentAnchor;
            if (ctx == null || anchor == null || !OriginRoot.GalacticOfLayout(p, out GalaxyPosition at)) return;
            GalaxyLayout layout = OriginRoot.Layout(anchor);
            SectorGenerator generator = ctx.Stars;
            double radius = CourseRules.QueryReach * look;
            queryCentre = p;
            queryRadius = radius;
            queryMoves = OriginRoot.Moves;
            ulong seed = OriginRoot.GalaxySeed;
            Queries++;
            query = Task.Run(() => Near(generator, layout, at, radius, seed));
        }

        /// <summary>Worker: the generated stars (and the galactic centre) within <paramref name="radiusM"/> of a point, in the layout frame.</summary>
        private static List<CourseStar> Near(SectorGenerator generator, GalaxyLayout layout, GalaxyPosition at, double radiusM, ulong seed)
        {
            var list = new List<CourseStar>();
            foreach (FoundStar f in StarQuery.Within(generator, at, radiusM / FlightConstants.MetresPerLy))
                list.Add(new CourseStar(f.Star.Id, layout.PositionM(f.Position), GalaxyObjects.SphereOfInfluenceM(f.Star.Id)));
            // The centre is no generated star; its place is fixed and its sphere large (DS11).
            Vbid centre = GalacticCentre.Id(seed);
            list.Add(new CourseStar(centre, layout.PositionM(GalacticCentre.Position()), GalaxyObjects.SphereOfInfluenceM(centre)));
            return list;
        }

        /// <summary>The shown stars at their live places, and the queried ones not shown.</summary>
        private static List<CourseStar> Candidates(double ut)
        {
            var list = new List<CourseStar>();
            var shown = new HashSet<string>();
            foreach (CelestialBody s in OriginRoot.Stars())
            {
                Vbid id = OriginRoot.IdOf(s);
                if (id == null || s.orbit == null || !OriginRoot.IsOrigin(s.referenceBody)) continue;
                double soi = s.sphereOfInfluence > 0 && !double.IsInfinity(s.sphereOfInfluence) ? s.sphereOfInfluence : GalaxyObjects.SphereOfInfluenceM(id);
                list.Add(new CourseStar(id, D(OriginRoot.ReadPos(s.orbit, ut)), soi));
                shown.Add(id.ToString());
            }
            if (foundMoves == OriginRoot.Moves)
                foreach (CourseStar c in found)
                    if (!shown.Contains(c.Id.ToString())) list.Add(c);
            return list;
        }

        private static Double3 D(Vector3d v) => new Double3(v.x, v.y, v.z);

        private static void AddEvent(string text)
        {
            string line = "UT " + Planetarium.GetUniversalTime().ToString("F1", CultureInfo.InvariantCulture) + ", real " +
                          Time.realtimeSinceStartup.ToString("F2", CultureInfo.InvariantCulture) + ": " + text;
            Last = text;
            Events.Add(line);
            if (Events.Count > 20) Events.RemoveAt(0);
            Log.Info("Course watch: " + text);
        }

        /// <summary>For the dev routes: forgets the readouts.</summary>
        internal static void ResetMeasures()
        {
            Checks = Queries = Finds = 0;
            Events.Clear();
            Last = null;
            nextCheck = 0;
        }
    }
}
