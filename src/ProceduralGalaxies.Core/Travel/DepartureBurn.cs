// Maneuver helpers (docs/p4-plan.md step 6): the escape burn before a cruise and the capture burn after a trip, as numbers
// the plugin turns into ordinary stock maneuver nodes. Physics, not seeded generation: Math.* is used freely.
using System;
using ProceduralGalaxies.Core.Orbits;

namespace ProceduralGalaxies.Core.Travel
{
    /// <summary>One prograde (or, for a capture, retrograde) burn: when, how much, and what it gives.</summary>
    public sealed class ManeuverBurn
    {
        public ManeuverBurn(double burnUt, double deltaVMps, bool retrograde, double radiusM, StateVector before, StateVector after,
            double excessSpeedMps, Double3 asymptote, double aimErrorDeg)
        {
            BurnUt = burnUt;
            DeltaVMps = deltaVMps;
            Retrograde = retrograde;
            RadiusM = radiusM;
            Before = before;
            After = after;
            ExcessSpeedMps = excessSpeedMps;
            Asymptote = asymptote;
            AimErrorDeg = aimErrorDeg;
        }

        /// <summary>When to burn (UT, s).</summary>
        public double BurnUt { get; }

        /// <summary>Size of the burn (m/s), along the velocity: prograde, or against it when <see cref="Retrograde"/>.</summary>
        public double DeltaVMps { get; }

        public bool Retrograde { get; }

        /// <summary>Distance from the body's centre at the burn (m).</summary>
        public double RadiusM { get; }

        /// <summary>The vessel's state about the body just before and just after the burn.</summary>
        public StateVector Before { get; }
        public StateVector After { get; }

        /// <summary>Hyperbolic excess speed about the body after an escape burn (m/s); 0 for a capture.</summary>
        public double ExcessSpeedMps { get; }

        /// <summary>Outgoing asymptote direction after an escape burn (unit, the orbit frame); zero for a capture.</summary>
        public Double3 Asymptote { get; }

        /// <summary>Angle between <see cref="Asymptote"/> and the direction asked for (deg); NaN when none was asked for.</summary>
        public double AimErrorDeg { get; }
    }

    /// <summary>
    /// The escape and capture burns (docs/p4-plan.md step 6). Every burn is along the velocity, so the plugin's node is
    /// <c>DeltaV = (0, 0, ±Δv)</c> (radial, normal, prograde). Orbits are <see cref="KeplerElements"/> in KSP's orbit frame
    /// (ArrivalOrbit's convention, checked in P5 step 6).
    /// </summary>
    public static class DepartureBurns
    {
        /// <summary>The soonest a planned burn may be (s after now), so the player has time to turn the vessel.</summary>
        public const double DefaultMinLeadS = 120;

        /// <summary>
        /// Excess speed about a planet that leaves its star with <paramref name="starExcessMps"/> when it points along the
        /// planet's motion (Oberth from the planet's speed): v∞,p = √(v∞,star² + 2μ_star/r) − v_planet, at least 1 m/s.
        /// </summary>
        public static double PlanetExcessSpeed(StateVector planetAboutStar, double muStar, double starExcessMps)
        {
            double r = planetAboutStar.Position.Length, v = planetAboutStar.Velocity.Length;
            return Math.Max(1.0, Math.Sqrt(starExcessMps * starExcessMps + 2.0 * muStar / r) - v);
        }

        /// <summary>
        /// The prograde burn on the closed orbit <paramref name="orbit"/> that leaves its body with excess speed
        /// <paramref name="excessSpeedMps"/>, the outgoing asymptote as close to <paramref name="direction"/> as the orbit
        /// plane allows (no plane change), no sooner than <paramref name="minLeadS"/> after <paramref name="ut"/>. Without a
        /// direction (null, or one along the orbit normal) the burn is at the next periapsis, the cheapest point. Null for an
        /// open orbit (the vessel is already escaping).
        /// </summary>
        public static ManeuverBurn? Escape(in KeplerElements orbit, double ut, double excessSpeedMps, Double3? direction,
            double minLeadS = DefaultMinLeadS)
        {
            if (!orbit.IsElliptic) return null;
            double mu = orbit.GravitationalParameter;
            double vInf = Math.Max(0.0, excessSpeedMps);
            orbit.GetPerifocalBasis(out Double3 p, out Double3 q, out Double3 w);

            double nuBurn = 0.0;
            if (direction.HasValue)
            {
                Double3 d = direction.Value;
                Double3 inPlane = d - Double3.Dot(d, w) * w;
                if (inPlane.Length > 1e-6 * Math.Max(1e-300, d.Length))
                {
                    double phi = Math.Atan2(Double3.Dot(inPlane, q), Double3.Dot(inPlane, p));
                    // The burn point lies θ∞ behind the asymptote; θ∞ depends on the radius there, so iterate (it settles fast).
                    double r = orbit.SemiMajorAxis;
                    for (int i = 0; i < 6; i++)
                    {
                        double eh = 1.0 + r * vInf * vInf / mu;
                        double thetaInf = Math.Acos(-1.0 / eh);
                        nuBurn = OrbitMath.WrapPi(phi - thetaInf);
                        r = orbit.RadiusAtTrueAnomaly(nuBurn);
                    }
                }
            }

            double burnUt = ut + TimeToTrueAnomaly(orbit, ut, nuBurn, minLeadS);
            StateVector before = orbit.StateAt(burnUt);
            double rb = before.Position.Length, vb = before.Velocity.Length;
            double vNeed = Math.Sqrt(vInf * vInf + 2.0 * mu / rb);
            var after = new StateVector(before.Position, before.Velocity * (vNeed / vb));

            Double3 asymptote = default;
            double err = double.NaN;
            if (vInf > 0)
            {
                KeplerElements h = KeplerElements.FromState(after, mu, burnUt);
                h.GetPerifocalBasis(out Double3 hp, out Double3 hq, out _);
                double th = Math.Acos(-1.0 / h.Eccentricity);
                asymptote = Math.Cos(th) * hp + Math.Sin(th) * hq;
                if (direction.HasValue && direction.Value.Length > 0)
                    err = Angle(asymptote, direction.Value);
            }
            return new ManeuverBurn(burnUt, vNeed - vb, false, rb, before, after, vInf, asymptote, err);
        }

        /// <summary>
        /// The escape from a planet that orbits the star (the usual case): the excess speed about the planet that leaves the
        /// star with <paramref name="starExcessMps"/> (<see cref="PlanetExcessSpeed"/>), aimed along the planet's motion at the
        /// burn. Null when the vessel's orbit about the planet is open.
        /// </summary>
        public static ManeuverBurn? EscapeFromPlanet(in KeplerElements vesselAboutPlanet, in KeplerElements planetAboutStar, double ut,
            double starExcessMps, double minLeadS = DefaultMinLeadS)
        {
            double t = ut;
            ManeuverBurn? burn = null;
            // The planet moves a little while the vessel goes round: aim at its motion at the burn (two passes settle it).
            for (int i = 0; i < 2; i++)
            {
                StateVector planet = planetAboutStar.StateAt(t);
                double vInfP = PlanetExcessSpeed(planet, planetAboutStar.GravitationalParameter, starExcessMps);
                burn = Escape(vesselAboutPlanet, ut, vInfP, planet.Velocity, minLeadS);
                if (burn == null) return null;
                t = burn.BurnUt;
            }
            return burn;
        }

        /// <summary>
        /// The burn at the next periapsis that circularizes there (retrograde, Δv = v_p − √(μ/r_p)), as
        /// <see cref="ArrivalPlan.CaptureDeltaVMps"/> computes it for the arrival. Null when periapsis has passed on an open
        /// orbit, or comes sooner than <paramref name="minLeadS"/> on one.
        /// </summary>
        public static ManeuverBurn? Capture(in KeplerElements orbit, double ut, double minLeadS = 0)
        {
            double ttp = OrbitTiming.TimeToPeriapsis(orbit, ut);
            if (!orbit.IsElliptic && ttp < minLeadS) return null;
            if (orbit.IsElliptic && ttp < minLeadS) ttp += orbit.Period;
            double burnUt = ut + ttp;
            StateVector before = orbit.StateAt(burnUt);
            double r = before.Position.Length, v = before.Velocity.Length;
            double vc = Math.Sqrt(orbit.GravitationalParameter / r);
            var after = new StateVector(before.Position, before.Velocity * (vc / v));
            return new ManeuverBurn(burnUt, v - vc, true, r, before, after, 0, default, double.NaN);
        }

        /// <summary>Time from <paramref name="ut"/> to true anomaly <paramref name="nu"/> on a closed orbit, at least <paramref name="minLeadS"/>.</summary>
        private static double TimeToTrueAnomaly(in KeplerElements orbit, double ut, double nu, double minLeadS)
        {
            double e = orbit.Eccentricity;
            double E = KeplerSolver.EccentricFromTrue(nu, e);
            double mTarget = KeplerSolver.EllipticMeanAnomaly(E, e);
            double dm = mTarget - orbit.MeanAnomalyAt(ut);
            dm -= OrbitMath.TwoPi * Math.Floor(dm / OrbitMath.TwoPi);
            double dt = dm / orbit.MeanMotion;
            double period = orbit.Period;
            while (dt < minLeadS) dt += period;
            return dt;
        }

        private static double Angle(Double3 a, Double3 b)
        {
            double c = Double3.Dot(a, b) / (a.Length * b.Length);
            return Math.Acos(Math.Max(-1.0, Math.Min(1.0, c))) * 180.0 / Math.PI;
        }
    }
}
