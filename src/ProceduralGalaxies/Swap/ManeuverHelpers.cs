using System;
using System.Collections.Generic;
using System.Globalization;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Orbits;
using ProceduralGalaxies.Core.Sky;
using ProceduralGalaxies.Core.Travel;
using ProceduralGalaxies.Stars;

namespace ProceduralGalaxies.Swap
{
    /// <summary>
    /// The maneuver helpers' KSP side (docs/p4-plan.md step 6): the active vessel's orbits as Core elements, the escape burn
    /// before a cruise and the capture burn after a trip (<see cref="DepartureBurns"/>), and the stock maneuver nodes for
    /// them. A node is what stock's own gizmo makes (<c>AddManeuverNode</c>, set <c>DeltaV</c>, <c>UpdateFlightPlan</c>), so
    /// the player flies it with the navball or any mod that executes nodes.
    /// </summary>
    internal static class ManeuverHelpers
    {
        /// <summary>
        /// Excess speed the departure aims for once out of the star's pull (m/s): a margin over just escaping, so a burn flown
        /// a little short still leaves the star. A placeholder the owner may tune; about 26 m/s more than just escaping from
        /// low Kerbin orbit.
        /// </summary>
        internal const double StarExcessMps = 1000;

        /// <summary>The departure advice for the active vessel: a burn, or why there is none.</summary>
        internal sealed class Departure
        {
            public ManeuverBurn Burn;
            /// <summary>Why no burn is offered (moon, landed, already escaping...), or null.</summary>
            public string Problem;
            /// <summary>True when the vessel already leaves the star or its planet; no burn is needed.</summary>
            public bool Escaping;
            public string BodyName;
            public bool FromPlanet;
        }

        /// <summary>
        /// Core elements of a KSP orbit (KSP's orbit frame is Core's, ArrivalOrbit's note). M1-VERIFY: stock's
        /// <c>meanAnomalyAtEpoch</c> and <c>epoch</c> mean what Core's do; the dev route reports Core's position against
        /// <c>getRelativePositionAtUT</c>.
        /// </summary>
        internal static KeplerElements ElementsOf(Orbit o) =>
            new KspOrbitValues(o.semiMajorAxis, o.eccentricity, o.inclination, o.argumentOfPeriapsis, o.LAN, o.meanAnomalyAtEpoch, o.epoch)
                .ToElements(o.referenceBody.gravParameter);

        /// <summary>The escape burn for the active vessel toward <paramref name="destination"/> (the aim matters only about the star).</summary>
        internal static Departure PlanDeparture(Vessel v, Vbid origin, Vbid destination)
        {
            var d = new Departure();
            if (v == null || v.orbit == null || v.mainBody == null)
            {
                d.Problem = "The vessel's orbit cannot be read.";
                return d;
            }
            CelestialBody body = v.mainBody, star = ActiveStar.ForVessel(v);
            d.BodyName = TripCheck.Clean(body.displayName);
            if (v.LandedOrSplashed)
            {
                d.Problem = "Get into orbit first.";
                return d;
            }
            double now = Planetarium.GetUniversalTime();
            try
            {
                if (body == star)
                {
                    if (v.orbit.eccentricity >= 1)
                    {
                        d.Escaping = true;
                        return d;
                    }
                    KeplerElements el = ElementsOf(v.orbit);
                    // Near-circular: every point costs about the same, so the asymptote points toward the destination (O18: for the
                    // look of it). Otherwise the cheapest point, periapsis.
                    Double3? aim = el.Eccentricity < 0.05 ? AimAt(origin, destination) : null;
                    d.Burn = DepartureBurns.Escape(el, now, StarExcessMps, aim);
                }
                else if (body.referenceBody == star)
                {
                    d.FromPlanet = true;
                    if (v.orbit.eccentricity >= 1)
                    {
                        d.Escaping = true;
                        return d;
                    }
                    d.Burn = DepartureBurns.EscapeFromPlanet(ElementsOf(v.orbit), ElementsOf(body.orbit), now, StarExcessMps);
                }
                else
                    d.Problem = "Leave " + d.BodyName + " first: the helper plans an escape from a planet's orbit or the star's.";
            }
            catch (Exception e)
            {
                Log.Warn("Departure helper: " + e.Message);
                d.Problem = "The escape burn could not be worked out from this orbit.";
            }
            if (d.Burn == null && d.Problem == null && !d.Escaping) d.Problem = "The escape burn could not be worked out from this orbit.";
            return d;
        }

        /// <summary>
        /// The capture burn after an arrival, or null: at the closest approach to a planet when stock's prediction shows an
        /// encounter with one ahead (an arrival aimed at a planet), else at the next periapsis of an open orbit about the star.
        /// <paramref name="bodyName"/> is where it captures (display name).
        /// </summary>
        internal static ManeuverBurn PlanCapture(Vessel v, out string bodyName)
        {
            bodyName = null;
            if (v == null || v.orbit == null || v.mainBody == null || v.LandedOrSplashed) return null;
            if (v.mainBody != ActiveStar.ForVessel(v)) return null;
            try
            {
                double now = Planetarium.GetUniversalTime();
                Orbit next = v.orbit.patchEndTransition == Orbit.PatchTransitionType.ENCOUNTER ? v.orbit.nextPatch : null;
                if (next != null && next.referenceBody != null && next.eccentricity >= 1)
                {
                    ManeuverBurn atPlanet = DepartureBurns.Capture(ElementsOf(next), now, 60);
                    if (atPlanet != null)
                    {
                        bodyName = TripCheck.Clean(next.referenceBody.displayName);
                        return atPlanet;
                    }
                }
                if (v.orbit.eccentricity < 1) return null; // an arrival is open about the star
                bodyName = TripCheck.Clean(v.mainBody.displayName);
                return DepartureBurns.Capture(ElementsOf(v.orbit), now, 60);
            }
            catch (Exception e)
            {
                Log.Warn("Capture helper: " + e.Message);
                return null;
            }
        }

        internal static ManeuverBurn PlanCapture(Vessel v) => PlanCapture(v, out _);

        /// <summary>The destination's direction in the origin system's frame (galactic direction turned as TripPlanner turns arrivals).</summary>
        private static Double3? AimAt(Vbid origin, Vbid destination)
        {
            GalaxyScenario sc = GalaxyScenario.Instance;
            if (sc == null || origin == null || destination == null || origin.Equals(destination)) return null;
            var galaxy = new GalaxyParameters(densityPerMille: sc.DensityPerMille);
            var (dx, dy, dz) = TripCheck.PositionOf(sc, origin, galaxy).DeltaTo(TripCheck.PositionOf(sc, destination, galaxy), galaxy);
            var g = new Double3(dx, dy, dz);
            double len = g.Length;
            return len > 0 ? SkyFrame.GalacticToSystem(g / len, SkyFrame.ForSystem(origin)) : (Double3?)null;
        }

        /// <summary>
        /// Adds a stock maneuver node at <paramref name="ut"/> burning <paramref name="progradeMps"/> along the velocity
        /// (negative: retrograde), as stock's gizmo does (Assembly-CSharp:ManeuverNode.cs:40-46). Returns why not, or null.
        /// </summary>
        internal static string AddNode(Vessel v, double ut, double progradeMps)
        {
            if (v == null) return "No active vessel.";
            PatchedConicSolver solver = v.patchedConicSolver;
            // M1-VERIFY: in a career the solver exists only once flight planning is unlocked (Mission Control / Tracking Station).
            if (solver == null) return "This vessel cannot plan maneuvers yet (flight planning is not unlocked).";
            if (double.IsNaN(ut) || double.IsInfinity(ut) || double.IsNaN(progradeMps)) return "The burn is not valid.";
            ManeuverNode node = solver.AddManeuverNode(ut);
            node.DeltaV = new Vector3d(0, 0, progradeMps);
            solver.UpdateFlightPlan();
            Log.Info("Maneuver helper: node at UT " + ut.ToString("R", CultureInfo.InvariantCulture) + ", " +
                     progradeMps.ToString("0.0", CultureInfo.InvariantCulture) + " m/s " + (progradeMps >= 0 ? "prograde" : "retrograde"));
            return null;
        }

        private static double AngleDeg(Double3 a, Double3 b)
        {
            double c = Double3.Dot(a, b) / (a.Length * b.Length);
            return Math.Acos(Math.Max(-1.0, Math.Min(1.0, c))) * 180.0 / Math.PI;
        }

        /// <summary>The vessel's own patches as stock predicts them (body, display name, e, periapsis, transition), first four.</summary>
        internal static List<object> DescribePatches(Vessel v)
        {
            var list = new List<object>();
            Orbit o = v?.orbit;
            for (int i = 0; o != null && i < 4; i++, o = o.nextPatch)
            {
                list.Add(new Dictionary<string, object>
                {
                    { "body", o.referenceBody != null ? o.referenceBody.bodyName : null },
                    { "name", o.referenceBody != null ? TripCheck.Clean(o.referenceBody.displayName) : null },
                    { "ecc", o.eccentricity }, { "peR", o.PeR }, { "radius", o.referenceBody != null ? o.referenceBody.Radius : double.NaN },
                    { "startUt", o.StartUT }, { "transition", o.patchEndTransition.ToString() },
                });
                if (o.patchEndTransition == Orbit.PatchTransitionType.FINAL || o.patchEndTransition == Orbit.PatchTransitionType.INITIAL) break;
            }
            return list;
        }

        /// <summary>The active vessel's nodes with stock's own prediction after each (dev routes: P4 step 6's test).</summary>
        internal static List<object> DescribeNodes(Vessel v)
        {
            var list = new List<object>();
            if (v?.patchedConicSolver?.maneuverNodes == null) return list;
            foreach (ManeuverNode n in v.patchedConicSolver.maneuverNodes)
            {
                var row = new Dictionary<string, object>
                {
                    { "ut", n.UT }, { "dv", new List<object> { n.DeltaV.x, n.DeltaV.y, n.DeltaV.z } }, { "dvMag", n.DeltaV.magnitude },
                };
                Orbit next = n.nextPatch;
                var patches = new List<object>();
                for (int i = 0; next != null && i < 4; i++, next = next.nextPatch)
                {
                    patches.Add(new Dictionary<string, object>
                    {
                        { "body", next.referenceBody != null ? next.referenceBody.bodyName : null },
                        { "name", next.referenceBody != null ? TripCheck.Clean(next.referenceBody.displayName) : null },
                        { "ecc", next.eccentricity }, { "sma", next.semiMajorAxis },
                        { "peR", next.PeR }, { "transition", next.patchEndTransition.ToString() },
                    });
                    if (next.patchEndTransition == Orbit.PatchTransitionType.FINAL || next.patchEndTransition == Orbit.PatchTransitionType.INITIAL) break;
                }
                row["after"] = patches;
                list.Add(row);
            }
            return list;
        }

        /// <summary>
        /// Core's position of the vessel now against stock's (m), as stock's vector reads and with its y and z swapped: how
        /// well <see cref="ElementsOf"/> reads KSP's orbit, and in which axes <c>getRelativePositionAtUT</c> answers.
        /// </summary>
        internal static Dictionary<string, object> ElementsCheck(Vessel v)
        {
            if (v?.orbit == null) return null;
            double now = Planetarium.GetUniversalTime();
            Double3 core = ElementsOf(v.orbit).StateAt(now).Position;
            Vector3d ksp = v.orbit.getRelativePositionAtUT(now);
            var d = new Dictionary<string, object>
            {
                { "directM", (new Double3(ksp.x, ksp.y, ksp.z) - core).Length },
                { "swappedM", (new Double3(ksp.x, ksp.z, ksp.y) - core).Length },
                { "radiusM", core.Length },
            };
            // What the departure's aim depends on, whatever way stock's axes are turned (below a body's rotating-frame altitude
            // stock turns them with the body): the angle between the vessel's position about its planet and the planet's motion
            // about the star, from Core's elements and from stock's vectors.
            Orbit planet = v.mainBody != null ? v.mainBody.orbit : null;
            if (planet != null)
            {
                Double3 corePlanetV = ElementsOf(planet).StateAt(now).Velocity;
                Vector3d kspPlanetV = planet.getOrbitalVelocityAtUT(now);
                double coreAngle = AngleDeg(core, corePlanetV);
                double kspAngle = AngleDeg(new Double3(ksp.x, ksp.y, ksp.z), new Double3(kspPlanetV.x, kspPlanetV.y, kspPlanetV.z));
                d["phaseCoreDeg"] = coreAngle;
                d["phaseStockDeg"] = kspAngle;
                d["phaseErrorDeg"] = Math.Abs(coreAngle - kspAngle);
            }
            return d;
        }
    }
}
