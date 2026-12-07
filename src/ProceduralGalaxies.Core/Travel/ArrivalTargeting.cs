// "Arrive at a planet" (docs/p4-plan.md step 6): the arrival hyperbola aimed so its periapsis meets a planet of the
// destination. Physics, not seeded generation: Math.* is used freely.
using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Orbits;

namespace ProceduralGalaxies.Core.Travel
{
    /// <summary>An arrival aimed at a planet: the plan, the delay added to the trip, and the encounter it should give.</summary>
    public sealed class TargetedArrival
    {
        internal TargetedArrival(ArrivalPlan plan, double delayS, string planetName, double planetPeriapsisM, double impactParameterM,
            double relativeSpeedMps, double missM, double planetRadiusM, double meetAfterEntryS)
        {
            AltitudeM = planetPeriapsisM - planetRadiusM;
            MeetAfterEntryS = meetAfterEntryS;
            Plan = plan;
            DelayS = delayS;
            PlanetName = planetName;
            PlanetPeriapsisM = planetPeriapsisM;
            ImpactParameterM = impactParameterM;
            RelativeSpeedMps = relativeSpeedMps;
            MissM = missM;
        }

        /// <summary>The arrival hyperbola about the star (entry at the trip's arrival UT plus <see cref="DelayS"/>).</summary>
        public ArrivalPlan Plan { get; }

        /// <summary>Time added to the trip so the planet is at the meeting point when the vessel is (s; under one planet period).</summary>
        public double DelayS { get; }

        public string PlanetName { get; }

        /// <summary>The flyby's closest approach above the planet's surface (m).</summary>
        public double AltitudeM { get; }

        /// <summary>Time from entry to the meeting (s): the arrival's periapsis, or earlier when the meeting is on the way in.</summary>
        public double MeetAfterEntryS { get; }

        /// <summary>When the vessel meets the planet (UT).</summary>
        public double MeetUt => Plan.EntryUt + MeetAfterEntryS;

        /// <summary>True when the planet is met on the way in, before the arrival's periapsis.</summary>
        public bool MeetsBeforePeriapsis => MeetAfterEntryS < Plan.TimeToPeriapsisS - 1;

        /// <summary>The closest approach to the planet's centre asked for (m): its radius plus the chosen altitude.</summary>
        public double PlanetPeriapsisM { get; }

        /// <summary>The miss distance that gives <see cref="PlanetPeriapsisM"/> under the planet's pull (m).</summary>
        public double ImpactParameterM { get; }

        /// <summary>Speed relative to the planet at the meeting (m/s).</summary>
        public double RelativeSpeedMps { get; }

        /// <summary>The straight-line miss across the relative velocity at the meeting, the planet's pull ignored (m): <see cref="ImpactParameterM"/>.</summary>
        public double MissM { get; }

        /// <summary>The burn at the closest approach to the planet that leaves the vessel on a circular orbit there (m/s).</summary>
        public double CaptureDeltaVMps(double planetMu) =>
            Math.Sqrt(RelativeSpeedMps * RelativeSpeedMps + 2.0 * planetMu / PlanetPeriapsisM) - Math.Sqrt(planetMu / PlanetPeriapsisM);
    }

    /// <summary>Which planet of the destination to arrive at (P4 step 6): by VBID, else by name; the flyby altitude.</summary>
    public sealed class ArrivalTarget
    {
        /// <summary>The default flyby altitude as a fraction of the planet's radius: above any atmosphere of a stock-like world.</summary>
        public const double DefaultAltitudeFraction = 0.5;

        public ArrivalTarget(Vbid? id, string? name, double? altitudeM = null)
        {
            Id = id;
            Name = name;
            AltitudeM = altitudeM;
        }

        public Vbid? Id { get; }
        public string? Name { get; }

        /// <summary>Closest approach above the surface (m); null for <see cref="DefaultAltitudeFraction"/> of the radius.</summary>
        public double? AltitudeM { get; }

        /// <summary>The index of the planet in <paramref name="bodies"/> (orbiting the star), or −1.</summary>
        public int IndexIn(IReadOnlyList<ArrivalBody> bodies)
        {
            if (bodies == null) return -1;
            for (int i = 0; i < bodies.Count; i++)
            {
                ArrivalBody b = bodies[i];
                if (b.ParentIndex != -1) continue;
                if (Id != null ? Id.Equals(b.Id) : (Name != null && string.Equals(Name, b.Name, StringComparison.Ordinal))) return i;
            }
            return -1;
        }
    }

    /// <summary>
    /// Aims the arrival at a planet (docs/p4-plan.md step 6, "Arrive at a planet"). The periapsis direction of the arrival
    /// hyperbola lies on the cone P̂·û = 1/e about the incoming direction û (<see cref="ArrivalAiming"/>); where that cone cuts
    /// the planet's orbital plane are the points the arrival can meet it, at the planet's distance there. The excess speed is
    /// chosen within a band around the usual one (a faster arrival widens the cone), the hyperbola's plane is turned about û
    /// to contain the point, and the entry is delayed (under one planet period) so the planet is there at periapsis; a further
    /// delay moves the planet off the vessel's path by the impact parameter that gives a flyby at the chosen altitude instead
    /// of a hit. The planet's pull before its sphere of influence is ignored, so a small correction burn may be needed in
    /// flight.
    /// </summary>
    public static class ArrivalTargeting
    {
        /// <summary>The excess speeds tried, as multiples of the usual one, closest first.</summary>
        private static readonly double[] ExcessFactors = { 1.0, 1.15, 0.87, 1.3, 0.75, 1.5, 1.75, 2.0, 2.5, 3.0 };

        public const string NotAPlanetReason = "Only a planet of the destination star can be aimed at.";

        /// <summary>
        /// The arrival at <paramref name="planet"/> (orbiting the star directly), or null with <paramref name="problem"/>.
        /// <paramref name="earliestEntryUt"/> is the trip's arrival without the delay; <paramref name="excessSpeedMps"/> the usual
        /// v∞ (settings, O6), varied between <paramref name="minExcessMps"/> and three times the usual. The meeting is at the
        /// arrival's periapsis when the cone allows it; otherwise on the way in, before a lower periapsis (no lower than
        /// <paramref name="minPeriapsisM"/>), which widens the cone enough for almost any direction.
        /// </summary>
        public static TargetedArrival? Aim(double starMu, Double3 incomingDirection, ArrivalBody planet, double planetMu, double planetRadiusM,
            double periapsisAltitudeM, double entryRadiusM, double earliestEntryUt, double excessSpeedMps, double minExcessMps, out string? problem,
            double minPeriapsisM = 0)
        {
            problem = null;
            if (planet == null) throw new ArgumentNullException(nameof(planet));
            string name = string.IsNullOrEmpty(planet.Name) ? "the planet" : planet.Name;
            KeplerElements po = planet.Orbit;
            if (planet.ParentIndex != -1 || !po.IsElliptic)
            {
                problem = NotAPlanetReason;
                return null;
            }
            if (po.ApoapsisRadius >= entryRadiusM)
            {
                problem = name + " orbits beyond the arrival's entry distance; it cannot be met on the way in.";
                return null;
            }
            Double3 u = incomingDirection.Normalized();
            po.GetPerifocalBasis(out Double3 pp, out Double3 pq, out _);
            double a = Double3.Dot(pp, u), b = Double3.Dot(pq, u);
            double rho = Math.Sqrt(a * a + b * b);
            double phi = rho > 1e-12 ? Math.Atan2(b, a) : 0;
            double rpp = planetRadiusM + Math.Max(0, periapsisAltitudeM);

            foreach (double f in ExcessFactors)
            {
                double vInf = Math.Max(minExcessMps, f * excessSpeedMps);
                TargetedArrival? best = null;
                foreach (int sign in new[] { 1, -1 })
                {
                    // At periapsis: the planet's true anomaly θ where the cone D·û = 1/e cuts its plane (q is its distance there).
                    double q = po.SemiMajorAxis, theta = double.NaN;
                    bool ok = true;
                    for (int i = 0; i < 8 && ok; i++)
                    {
                        double c = 1.0 / (1.0 + q * vInf * vInf / starMu);
                        if (rho < c) { ok = false; break; }
                        theta = phi + sign * Math.Acos(c / rho);
                        q = po.RadiusAtTrueAnomaly(theta);
                    }
                    if (!ok || double.IsNaN(theta) || q < minPeriapsisM) continue;
                    best = Better(best, Solve(starMu, u, po, theta, q, q, vInf, 0, planetMu, rpp, planetRadiusM, entryRadiusM, earliestEntryUt, name));
                }
                if (best == null)
                    foreach (int sign in new[] { 1, -1 })
                    {
                        // On the way in: the meeting point D (in the planet's plane) at cone angle β just inside the plane's reach;
                        // the periapsis lowered until the inbound crossing of D's distance sits at β from û.
                        double cosBeta = Math.Max(0.0, rho - 0.01);
                        double beta = Math.Acos(cosBeta);
                        double theta = rho > 1e-12 ? phi + sign * Math.Acos(Math.Min(1.0, cosBeta / rho)) : (sign > 0 ? 0 : Math.PI);
                        double aD = po.RadiusAtTrueAnomaly(theta);
                        double lo = Math.Max(minPeriapsisM, 1e-4 * aD), hi = aD * (1 - 1e-9);
                        if (!(lo < hi) || InboundAngle(lo, aD, vInf, starMu) < beta) continue;
                        for (int i = 0; i < 80; i++)
                        {
                            double mid = 0.5 * (lo + hi);
                            if (InboundAngle(mid, aD, vInf, starMu) > beta) lo = mid; else hi = mid;
                        }
                        double q = 0.5 * (lo + hi);
                        double nuMeet = -InboundAnomaly(q, aD, vInf, starMu);
                        best = Better(best, Solve(starMu, u, po, theta, aD, q, vInf, nuMeet, planetMu, rpp, planetRadiusM, entryRadiusM, earliestEntryUt, name));
                    }
                if (best != null) return best;
            }
            problem = po.ApoapsisRadius <= minPeriapsisM
                ? name + " orbits closer to its star than an arrival may pass (" + TravelFormat.Distance(minPeriapsisM) + ")."
                : name + " cannot be met from this direction.";
            return null;
        }

        private static TargetedArrival? Better(TargetedArrival? a, TargetedArrival? b) => a == null ? b : b == null ? a : b.DelayS < a.DelayS ? b : a;

        /// <summary>True anomaly (rad, ≥ 0) where a hyperbola of periapsis q and excess v∞ is at radius r.</summary>
        private static double InboundAnomaly(double q, double r, double vInf, double mu)
        {
            double e = 1.0 + q * vInf * vInf / mu;
            double cosNu = (q * (1.0 + e) / r - 1.0) / e;
            return Math.Acos(Math.Max(-1.0, Math.Min(1.0, cosNu)));
        }

        /// <summary>Angle between û and the inbound point at radius r: arccos(1/e) + ν(r).</summary>
        private static double InboundAngle(double q, double r, double vInf, double mu) =>
            Math.Acos(1.0 / (1.0 + q * vInf * vInf / mu)) + InboundAnomaly(q, r, vInf, mu);

        /// <summary>
        /// The arrival with periapsis q meeting the planet at its true anomaly θ (distance aD) at the hyperbola's true anomaly
        /// νMeet (0: periapsis; negative: on the way in), with the delay and the flyby offset.
        /// </summary>
        private static TargetedArrival? Solve(double starMu, Double3 u, KeplerElements po, double theta, double aD, double q, double vInf, double nuMeet,
            double planetMu, double rpp, double planetRadius, double entryRadiusM, double earliestEntryUt, string name)
        {
            if (!(entryRadiusM > aD) || !(entryRadiusM > q)) return null;
            po.GetPerifocalBasis(out Double3 pp, out Double3 pq, out _);
            Double3 d = Math.Cos(theta) * pp + Math.Sin(theta) * pq;
            double e = 1.0 + q * vInf * vInf / starMu, alpha = Math.Acos(1.0 / e);
            // D = cos(ν − α)·û + sin(ν − α)·ŝ in the hyperbola's plane (P̂ = cos α·û − sin α·ŝ, Q̂ = sin α·û + cos α·ŝ).
            double sinGap = Math.Sin(nuMeet - alpha);
            if (Math.Abs(sinGap) < 1e-9) return null;
            Double3 s = (d - Math.Cos(nuMeet - alpha) * u) / sinGap;
            Double3 w = Double3.Cross(u, s.Normalized());

            ArrivalPlan trial = ArrivalAiming.Aim(starMu, vInf, u, q, entryRadiusM, 0, w);
            double beforePe = nuMeet < 0 ? OrbitTiming.TimeFromPeriapsisToRadius(trial.Elements, aD) : 0;
            double meetAfterEntry = trial.TimeToPeriapsisS - beforePe;
            if (!(meetAfterEntry > 0)) return null;

            // When the planet is at θ next, on or after the earliest meeting.
            double period = po.Period, n = po.MeanMotion;
            double eA = KeplerSolver.EccentricFromTrue(theta, po.Eccentricity);
            double mTheta = KeplerSolver.EllipticMeanAnomaly(eA, po.Eccentricity);
            double earliestMeet = earliestEntryUt + meetAfterEntry;
            double dm = mTheta - po.MeanAnomalyAt(earliestMeet);
            dm -= OrbitMath.TwoPi * Math.Floor(dm / OrbitMath.TwoPi);
            double delay = dm / n;

            // Offset in time so the planet is off the vessel's path by the impact parameter: a flyby at rpp, not a hit.
            StateVector planetAt = po.StateAt(earliestMeet + delay);
            Double3 vVessel = trial.Elements.StateAt(meetAfterEntry).Velocity;
            Double3 vRel = vVessel - planetAt.Velocity;
            double vr = vRel.Length;
            double impact = rpp * Math.Sqrt(1.0 + 2.0 * planetMu / (rpp * vr * vr));
            double across = Double3.Cross(planetAt.Velocity, vRel / vr).Length;
            if (!(across > 0)) return null;
            delay += impact / across;
            if (delay >= period) delay -= period;   // the same meeting one planet period earlier, still after the earliest

            ArrivalPlan plan = ArrivalAiming.Aim(starMu, vInf, u, q, entryRadiusM, earliestEntryUt + delay, w);
            double meetUt = plan.EntryUt + meetAfterEntry;
            // The straight-line miss across the relative velocity must be the impact parameter: anything else means the meeting
            // point was not on this path (a check on the geometry above, not a tolerance on the planet's pull).
            StateVector vm = plan.Elements.StateAt(meetUt), pm = po.StateAt(meetUt);
            Double3 off = vm.Position - pm.Position, rel = (vm.Velocity - pm.Velocity).Normalized();
            double miss = (off - Double3.Dot(off, rel) * rel).Length;
            if (Math.Abs(miss - impact) > 0.25 * impact) return null;
            return new TargetedArrival(plan, delay, name, rpp, impact, vr, miss, planetRadius, meetAfterEntry);
        }

        /// <summary><paramref name="bodies"/> without the body at <paramref name="index"/> and its moons (parent indices renumbered).</summary>
        public static IReadOnlyList<ArrivalBody> Without(IReadOnlyList<ArrivalBody> bodies, int index)
        {
            var result = new List<ArrivalBody>();
            if (bodies == null) return result;
            var map = new int[bodies.Count];
            for (int i = 0; i < bodies.Count; i++)
            {
                ArrivalBody b = bodies[i];
                bool dropped = i == index || (b.ParentIndex >= 0 && map[b.ParentIndex] == -2);
                if (dropped)
                {
                    map[i] = -2;
                    continue;
                }
                map[i] = result.Count;
                int parent = b.ParentIndex < 0 ? -1 : map[b.ParentIndex];
                result.Add(new ArrivalBody(b.Name, parent, b.Orbit, b.SphereOfInfluenceM, b.Id, b.GravParameter, b.RadiusM));
            }
            return result;
        }

        /// <summary>The bodies of <paramref name="bodies"/> that orbit the star directly (planets and companions), with their indices.</summary>
        public static IEnumerable<KeyValuePair<int, ArrivalBody>> Planets(IReadOnlyList<ArrivalBody> bodies)
        {
            if (bodies == null) yield break;
            for (int i = 0; i < bodies.Count; i++)
                if (bodies[i].ParentIndex == -1) yield return new KeyValuePair<int, ArrivalBody>(i, bodies[i]);
        }
    }
}
