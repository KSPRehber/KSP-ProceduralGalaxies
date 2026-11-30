// Orbit math (display and physics), NOT seeded generation. See docs/determinism.md: the generation
// determinism rules do not apply here. Nothing that feeds galaxy generation may use this namespace.
using System;

namespace ProceduralGalaxies.Core.Orbits
{
    /// <summary>
    /// Times of flight in closed form from the elements (no iteration): time to a radius (SOI exit,
    /// interstellar cut sphere R_exit / entry radius), to periapsis and to apoapsis. Every formula uses
    /// split, cancellation-free anomaly expressions, so it stays accurate for e ≥ 1e6 and r ≥ 1e13 m.
    /// </summary>
    public static class OrbitTiming
    {
        /// <summary>
        /// Time (s, ≥ 0) from periapsis to the outbound crossing of <paramref name="radius"/>; NaN if the orbit
        /// never reaches it (radius &lt; q, or radius &gt; apoapsis). For a circular orbit returns 0 only when
        /// radius equals q.
        /// </summary>
        public static double TimeFromPeriapsisToRadius(in KeplerElements el, double radius)
        {
            double q = el.PeriapsisRadius, e = el.Eccentricity;
            if (double.IsNaN(radius) || radius < q) return double.NaN;
            if (radius == q) return 0;
            if (double.IsPositiveInfinity(radius)) return el.IsElliptic ? double.NaN : double.PositiveInfinity;
            if (e < 1.0)
            {
                if (radius > el.ApoapsisRadius) return double.NaN;
                if (e == 0) return double.NaN;
                // r = q + 2ae·sin²(E/2)
                double s2 = (radius - q) / (2.0 * el.SemiMajorAxis * e);
                double ecc = 2.0 * Math.Asin(Math.Sqrt(Math.Min(1.0, s2)));
                return KeplerSolver.EllipticMeanAnomaly(ecc, e) / el.MeanMotion;
            }
            if (e > 1.0)
            {
                // cosh H − 1 = (r − q)/(|a|e)
                double absA = -el.SemiMajorAxis;
                double x = (radius - q) / (absA * e);
                double hyp = OrbitMath.Acosh1p(x);
                return KeplerSolver.HyperbolicMeanAnomaly(hyp, e) / el.MeanMotion;
            }
            double d = Math.Sqrt((radius - q) / q);
            return (d + d * d * d / 3.0) / el.MeanMotion;
        }

        /// <summary>
        /// Time (s) from <paramref name="ut"/> until the next crossing of <paramref name="radius"/>, inbound or
        /// outbound, whichever is first; +∞ if it is never crossed again (open orbit already past it, or
        /// radius out of the orbit's range). "Time to SOI exit" is TimeToRadius(el, ut, soiRadius).
        /// </summary>
        public static double TimeToRadius(in KeplerElements el, double ut, double radius)
        {
            double tau = TimeFromPeriapsisToRadius(el, radius);
            if (double.IsNaN(tau)) return double.PositiveInfinity;
            double since = el.TimeSincePeriapsis(ut);
            if (since < -tau) return -tau - since;   // inbound crossing still ahead
            if (since <= tau) return tau - since;    // outbound crossing ahead
            if (!el.IsElliptic) return double.PositiveInfinity;
            return el.Period - tau - since;          // inbound crossing of the next revolution
        }

        /// <summary>Convenience overload: elements are taken from the state at <paramref name="ut"/>.</summary>
        public static double TimeToRadius(StateVector state, double mu, double ut, double radius) =>
            TimeToRadius(KeplerElements.FromState(state, mu, ut), ut, radius);

        /// <summary>
        /// Time (s) to the next periapsis. For open orbits this is negative once periapsis has passed
        /// (it is then minus the time since periapsis), matching the "T−/T+" style of a UI readout.
        /// </summary>
        public static double TimeToPeriapsis(in KeplerElements el, double ut)
        {
            double since = el.TimeSincePeriapsis(ut);
            if (!el.IsElliptic) return -since;
            double t = -since;
            if (t < 0) t += el.Period;
            return t;
        }

        /// <summary>Time (s) to the next apoapsis; NaN for open orbits.</summary>
        public static double TimeToApoapsis(in KeplerElements el, double ut)
        {
            if (!el.IsElliptic) return double.NaN;
            double period = el.Period;
            double t = 0.5 * period - el.TimeSincePeriapsis(ut); // since ∈ [−P/2, P/2] → t ∈ [0, P]
            if (t >= period) t -= period;
            return t;
        }
    }
}
