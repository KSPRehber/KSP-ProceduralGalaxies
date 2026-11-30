// Orbit math (display and physics), NOT seeded generation.
//
// docs/determinism.md forbids transcendental Math calls in generation paths because they can differ in
// the last bit between platforms. This namespace is display/physics math, so those rules do not apply
// here and Math.Sin/Cos/Sqrt/Exp/Log/Atan2 are used freely. The flip side: nothing that feeds seeded
// generation (anything that ends up in a golden digest or a stored generated value) may call into
// ProceduralGalaxies.Core.Orbits.
using System;

namespace ProceduralGalaxies.Core.Orbits
{
    /// <summary>
    /// Immutable osculating Kepler elements, parametrised by periapsis radius so that circular,
    /// elliptic, parabolic (e = 1) and hyperbolic orbits share one representation with no infinities.
    /// <para><b>Units:</b> metres, seconds, radians, m³/s².</para>
    /// <para><b>Frame:</b> right-handed inertial frame centred on the reference body. The x-y plane is the
    /// reference plane (the parent's equator or the system ecliptic), +z is reference north, +x is the
    /// reference direction from which the longitude of the ascending node is measured. A prograde
    /// equatorial orbit has angular momentum along +z and inclination 0.</para>
    /// <para><b>KSP is different.</b> Stock <c>Orbit</c>/<c>Vector3d</c> use a y-up, left-handed world
    /// frame; stock code converts orbit-frame vectors with a <c>.xzy</c> swizzle, and that plain swizzle
    /// is only valid while the frame is not rotating (inverse rotation adds
    /// <c>Planetarium.InverseRotAngle</c>; see docs/research/02-physics-quirks.md §2b.10 and
    /// docs/research/09-interstellar-handoff.md). This type deliberately does not imitate KSP. The plugin
    /// converts at the boundary, preferably through state vectors (<c>pos.xzy</c>, <c>vel.xzy</c> into
    /// <c>Orbit.UpdateFromStateVectors</c> with the frame inertial), not by copying angles: KSP stores
    /// inclination/LAN/argPe in degrees and its ascending-node convention follows its own frame.</para>
    /// <para><b>Mean anomaly:</b> M = n·(t − tp). For e &lt; 1, n = √(μ/a³) and M is reported in [−π, π];
    /// for e &gt; 1, n = √(μ/|a|³) and M = e·sinh H − H is unbounded; for e exactly 1, n = √(μ/(2q³)) and M
    /// is Barker's D + D³/3 with D = tan(ν/2). Negative M means before periapsis.</para>
    /// <para><b>Degenerate orbits:</b> if sin i &lt; <see cref="EquatorialTolerance"/>, Ω = 0 and ω is measured
    /// from +x; if e &lt; <see cref="CircularTolerance"/>, ω = 0 and the periapsis is placed at the node, so
    /// M (and ν) are measured from the node.</para>
    /// <para>Interstellar travellers: keep |t − epoch| moderate and re-epoch (<see cref="WithEpoch"/>) at each
    /// system swap; UT should stay below about 1e12 s (docs/research/09-interstellar-handoff.md).</para>
    /// </summary>
    public readonly struct KeplerElements : IEquatable<KeplerElements>
    {
        public const double CircularTolerance = 1e-12;
        public const double EquatorialTolerance = 1e-12;

        /// <summary>Periapsis radius q (m), from the body centre. Always &gt; 0.</summary>
        public readonly double PeriapsisRadius;
        /// <summary>Eccentricity e ≥ 0.</summary>
        public readonly double Eccentricity;
        /// <summary>Inclination i (rad), angle between +z and the angular momentum, in [0, π].</summary>
        public readonly double Inclination;
        /// <summary>Longitude of the ascending node Ω (rad), from +x in the reference plane.</summary>
        public readonly double LongitudeOfAscendingNode;
        /// <summary>Argument of periapsis ω (rad), from the ascending node in the direction of motion.</summary>
        public readonly double ArgumentOfPeriapsis;
        /// <summary>Mean anomaly at <see cref="Epoch"/> (rad); see the type remarks for the convention.</summary>
        public readonly double MeanAnomalyAtEpoch;
        /// <summary>Epoch (s, universal time).</summary>
        public readonly double Epoch;
        /// <summary>Gravitational parameter μ = G·M of the reference body (m³/s²).</summary>
        public readonly double GravitationalParameter;

        public KeplerElements(double periapsisRadius, double eccentricity, double inclination, double longitudeOfAscendingNode,
            double argumentOfPeriapsis, double meanAnomalyAtEpoch, double epoch, double gravitationalParameter)
        {
            if (!(periapsisRadius > 0) || double.IsInfinity(periapsisRadius)) throw new ArgumentOutOfRangeException(nameof(periapsisRadius));
            if (!(eccentricity >= 0) || double.IsInfinity(eccentricity)) throw new ArgumentOutOfRangeException(nameof(eccentricity));
            if (!(gravitationalParameter > 0) || double.IsInfinity(gravitationalParameter)) throw new ArgumentOutOfRangeException(nameof(gravitationalParameter));
            CheckFinite(inclination, nameof(inclination));
            CheckFinite(longitudeOfAscendingNode, nameof(longitudeOfAscendingNode));
            CheckFinite(argumentOfPeriapsis, nameof(argumentOfPeriapsis));
            CheckFinite(meanAnomalyAtEpoch, nameof(meanAnomalyAtEpoch));
            CheckFinite(epoch, nameof(epoch));
            PeriapsisRadius = periapsisRadius;
            Eccentricity = eccentricity;
            Inclination = inclination;
            LongitudeOfAscendingNode = longitudeOfAscendingNode;
            ArgumentOfPeriapsis = argumentOfPeriapsis;
            MeanAnomalyAtEpoch = meanAnomalyAtEpoch;
            Epoch = epoch;
            GravitationalParameter = gravitationalParameter;
        }

        /// <summary>Builds elements from a semi-major axis (negative for hyperbolic orbits, as in KSP).</summary>
        public static KeplerElements FromSemiMajorAxis(double semiMajorAxis, double eccentricity, double inclination,
            double longitudeOfAscendingNode, double argumentOfPeriapsis, double meanAnomalyAtEpoch, double epoch, double gravitationalParameter)
        {
            double q = semiMajorAxis * (1.0 - eccentricity);
            if (eccentricity == 1.0 || !(q > 0)) throw new ArgumentOutOfRangeException(nameof(semiMajorAxis), "a must be > 0 for e < 1 and < 0 for e > 1.");
            return new KeplerElements(q, eccentricity, inclination, longitudeOfAscendingNode, argumentOfPeriapsis, meanAnomalyAtEpoch, epoch, gravitationalParameter);
        }

        private static void CheckFinite(double v, string name)
        {
            if (double.IsNaN(v) || double.IsInfinity(v)) throw new ArgumentOutOfRangeException(name);
        }

        public bool IsElliptic => Eccentricity < 1.0;
        public bool IsParabolic => Eccentricity == 1.0;
        public bool IsHyperbolic => Eccentricity > 1.0;

        /// <summary>Semi-major axis a = q/(1 − e) (m): negative for hyperbolic, ±∞ for parabolic.</summary>
        public double SemiMajorAxis => IsParabolic ? double.PositiveInfinity : PeriapsisRadius / (1.0 - Eccentricity);

        /// <summary>1/a, finite for every orbit (0 for parabolic).</summary>
        public double InverseSemiMajorAxis => (1.0 - Eccentricity) / PeriapsisRadius;

        /// <summary>Semi-latus rectum p = q(1 + e) (m).</summary>
        public double SemiLatusRectum => PeriapsisRadius * (1.0 + Eccentricity);

        /// <summary>Apoapsis radius (m); +∞ for open orbits.</summary>
        public double ApoapsisRadius => IsElliptic ? PeriapsisRadius * (1.0 + Eccentricity) / (1.0 - Eccentricity) : double.PositiveInfinity;

        /// <summary>Mean motion n (rad/s), see the type remarks for the parabolic convention.</summary>
        public double MeanMotion
        {
            get
            {
                if (IsParabolic) return Math.Sqrt(GravitationalParameter / (2.0 * PeriapsisRadius)) / PeriapsisRadius;
                double a = Math.Abs(SemiMajorAxis);
                return Math.Sqrt(GravitationalParameter / a) / a;
            }
        }

        /// <summary>Orbital period (s); +∞ for open orbits.</summary>
        public double Period => IsElliptic ? OrbitMath.TwoPi / MeanMotion : double.PositiveInfinity;

        /// <summary>Specific orbital energy −μ/(2a) (J/kg).</summary>
        public double SpecificEnergy => -0.5 * GravitationalParameter * InverseSemiMajorAxis;

        /// <summary>|h| = √(μp) (m²/s).</summary>
        public double SpecificAngularMomentum => Math.Sqrt(GravitationalParameter * SemiLatusRectum);

        /// <summary>Hyperbolic excess speed √(−μ/a) (m/s); 0 for closed and parabolic orbits.</summary>
        public double ExcessVelocity => IsHyperbolic ? Math.Sqrt(-GravitationalParameter * InverseSemiMajorAxis) : 0.0;

        /// <summary>Mean anomaly at time t (elliptic orbits wrapped into [−π, π]).</summary>
        public double MeanAnomalyAt(double ut)
        {
            double m = MeanAnomalyAtEpoch + MeanMotion * (ut - Epoch);
            return IsElliptic ? OrbitMath.WrapPi(m) : m;
        }

        /// <summary>
        /// Time since the nearest periapsis passage (s). For elliptic orbits in [−P/2, P/2]; for open
        /// orbits negative before periapsis and positive after.
        /// </summary>
        public double TimeSincePeriapsis(double ut) => MeanAnomalyAt(ut) / MeanMotion;

        /// <summary>The same orbit with its epoch moved to <paramref name="newEpoch"/> (mean anomaly updated).</summary>
        public KeplerElements WithEpoch(double newEpoch) =>
            new KeplerElements(PeriapsisRadius, Eccentricity, Inclination, LongitudeOfAscendingNode, ArgumentOfPeriapsis,
                MeanAnomalyAt(newEpoch), newEpoch, GravitationalParameter);

        /// <summary>
        /// Perifocal basis in the orbit frame: P towards periapsis, Q 90° ahead in the direction of motion,
        /// W along the angular momentum. Columns of Rz(Ω)·Rx(i)·Rz(ω).
        /// </summary>
        public void GetPerifocalBasis(out Double3 p, out Double3 q, out Double3 w)
        {
            double cO = Math.Cos(LongitudeOfAscendingNode), sO = Math.Sin(LongitudeOfAscendingNode);
            double ci = Math.Cos(Inclination), si = Math.Sin(Inclination);
            double cw = Math.Cos(ArgumentOfPeriapsis), sw = Math.Sin(ArgumentOfPeriapsis);
            p = new Double3(cO * cw - sO * ci * sw, sO * cw + cO * ci * sw, si * sw);
            q = new Double3(-cO * sw - sO * ci * cw, -sO * sw + cO * ci * cw, si * cw);
            w = new Double3(sO * si, -cO * si, ci);
        }

        /// <summary>State at periapsis: r = q·P, v = √(μ(1 + e)/q)·Q.</summary>
        public StateVector PeriapsisState()
        {
            GetPerifocalBasis(out Double3 p, out Double3 q, out _);
            double vp = Math.Sqrt(GravitationalParameter * (1.0 + Eccentricity) / PeriapsisRadius);
            return new StateVector(PeriapsisRadius * p, vp * q);
        }

        /// <summary>
        /// Position and velocity at time t, propagated from the periapsis state with the universal-variable
        /// solver (one path for every e; stable for near-parabolic and e ≥ 1e6).
        /// </summary>
        public StateVector StateAt(double ut)
        {
            StateVector peri = PeriapsisState();
            return UniversalPropagator.PropagateCore(peri.Position, peri.Velocity, PeriapsisRadius, 0.0,
                InverseSemiMajorAxis, GravitationalParameter, TimeSincePeriapsis(ut));
        }

        /// <summary>True anomaly ν at time t (rad), from the classical Kepler solvers.</summary>
        public double TrueAnomalyAt(double ut)
        {
            double m = MeanAnomalyAt(ut);
            double e = Eccentricity;
            if (e < 1.0) return KeplerSolver.TrueFromEccentric(KeplerSolver.SolveElliptic(m, e), e);
            if (e > 1.0) return KeplerSolver.TrueFromHyperbolic(KeplerSolver.SolveHyperbolic(m, e), e);
            return KeplerSolver.TrueFromParabolic(KeplerSolver.SolveParabolic(m));
        }

        /// <summary>Distance from the body centre at time t (m), from the classical Kepler solvers.</summary>
        public double RadiusAt(double ut)
        {
            double m = MeanAnomalyAt(ut);
            double e = Eccentricity, q = PeriapsisRadius;
            if (e < 1.0)
            {
                double s = Math.Sin(0.5 * KeplerSolver.SolveElliptic(m, e));
                return q + 2.0 * SemiMajorAxis * e * s * s;           // a(1 − e cos E) without cancellation
            }
            if (e > 1.0)
            {
                double s = Math.Sinh(0.5 * KeplerSolver.SolveHyperbolic(m, e));
                return q - 2.0 * SemiMajorAxis * e * s * s;           // |a|(e cosh H − 1)
            }
            double d = KeplerSolver.SolveParabolic(m);
            return q * (1.0 + d * d);
        }

        /// <summary>Radius at true anomaly ν: p/(1 + e cos ν).</summary>
        public double RadiusAtTrueAnomaly(double trueAnomaly) => SemiLatusRectum / (1.0 + Eccentricity * Math.Cos(trueAnomaly));

        /// <summary>
        /// Osculating elements of a state vector about a body with parameter μ, at epoch
        /// <paramref name="epoch"/>. Handles circular (e &lt; 1e-12) and equatorial (sin i &lt; 1e-12) orbits
        /// with the conventions in the type remarks. The hyperbolic anomaly is taken from
        /// e·sinh H = r·v/√(μ|a|), which stays accurate near the asymptote of extreme hyperbolas.
        /// </summary>
        public static KeplerElements FromState(StateVector state, double mu, double epoch)
        {
            if (!(mu > 0) || double.IsInfinity(mu)) throw new ArgumentOutOfRangeException(nameof(mu));
            Double3 r = state.Position, v = state.Velocity;
            double rMag = r.Length;
            if (!(rMag > 0) || double.IsInfinity(rMag)) throw new ArgumentOutOfRangeException(nameof(state), "Position must be non-zero and finite.");
            Double3 h = Double3.Cross(r, v);
            double hMag = h.Length;
            if (!(hMag > 0)) throw new ArgumentOutOfRangeException(nameof(state), "Rectilinear (zero angular momentum) orbits are not supported.");

            Double3 eVec = Double3.Cross(v, h) / mu - r / rMag;
            double e = eVec.Length;
            double p = hMag / mu * hMag;
            double q = p / (1.0 + e);

            Double3 w = h / hMag;
            double hxy = Math.Sqrt(h.X * h.X + h.Y * h.Y);
            double inc = Math.Atan2(hxy, h.Z);
            double raan;
            Double3 node;
            if (hxy < EquatorialTolerance * hMag)
            {
                raan = 0;
                node = Double3.UnitX;
            }
            else
            {
                raan = OrbitMath.Wrap2Pi(Math.Atan2(h.X, -h.Y));
                node = new Double3(Math.Cos(raan), Math.Sin(raan), 0);
            }
            Double3 nodePerp = Double3.Cross(w, node);

            double argPe;
            Double3 pHat;
            if (e < CircularTolerance)
            {
                argPe = 0;
                pHat = node;
            }
            else
            {
                argPe = OrbitMath.Wrap2Pi(Math.Atan2(Double3.Dot(eVec, nodePerp), Double3.Dot(eVec, node)));
                pHat = Math.Cos(argPe) * node + Math.Sin(argPe) * nodePerp;
            }
            Double3 qHat = Double3.Cross(w, pHat);
            double nu = Math.Atan2(Double3.Dot(r, qHat), Double3.Dot(r, pHat));

            double m;
            if (e < 1.0)
            {
                m = KeplerSolver.EllipticMeanAnomaly(KeplerSolver.EccentricFromTrue(nu, e), e);
            }
            else if (e > 1.0)
            {
                double absA = q / (e - 1.0);
                double sinhH = Double3.Dot(r, v) / (e * Math.Sqrt(mu * absA));
                m = KeplerSolver.HyperbolicMeanAnomaly(OrbitMath.Asinh(sinhH), e);
            }
            else
            {
                double d = Math.Tan(0.5 * nu);
                m = d + d * d * d / 3.0;
            }
            return new KeplerElements(q, e, inc, raan, argPe, m, epoch, mu);
        }

        public bool Equals(KeplerElements o) =>
            PeriapsisRadius.Equals(o.PeriapsisRadius) && Eccentricity.Equals(o.Eccentricity) && Inclination.Equals(o.Inclination)
            && LongitudeOfAscendingNode.Equals(o.LongitudeOfAscendingNode) && ArgumentOfPeriapsis.Equals(o.ArgumentOfPeriapsis)
            && MeanAnomalyAtEpoch.Equals(o.MeanAnomalyAtEpoch) && Epoch.Equals(o.Epoch) && GravitationalParameter.Equals(o.GravitationalParameter);

        public override bool Equals(object? obj) => obj is KeplerElements o && Equals(o);

        public override int GetHashCode()
        {
            unchecked
            {
                int hc = PeriapsisRadius.GetHashCode();
                hc = hc * 397 ^ Eccentricity.GetHashCode();
                hc = hc * 397 ^ Inclination.GetHashCode();
                hc = hc * 397 ^ LongitudeOfAscendingNode.GetHashCode();
                hc = hc * 397 ^ ArgumentOfPeriapsis.GetHashCode();
                hc = hc * 397 ^ MeanAnomalyAtEpoch.GetHashCode();
                hc = hc * 397 ^ Epoch.GetHashCode();
                return hc * 397 ^ GravitationalParameter.GetHashCode();
            }
        }

        public static bool operator ==(KeplerElements a, KeplerElements b) => a.Equals(b);
        public static bool operator !=(KeplerElements a, KeplerElements b) => !a.Equals(b);

        public override string ToString() => string.Format(System.Globalization.CultureInfo.InvariantCulture,
            "q={0:R} m e={1:R} i={2:R} Ω={3:R} ω={4:R} M0={5:R} epoch={6:R} μ={7:R}",
            PeriapsisRadius, Eccentricity, Inclination, LongitudeOfAscendingNode, ArgumentOfPeriapsis, MeanAnomalyAtEpoch, Epoch, GravitationalParameter);
    }
}
