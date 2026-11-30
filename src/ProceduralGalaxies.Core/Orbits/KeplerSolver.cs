// Orbit math (display and physics), NOT seeded generation. See docs/determinism.md: the generation
// determinism rules do not apply here. Nothing that feeds galaxy generation may use this namespace.
using System;

namespace ProceduralGalaxies.Core.Orbits
{
    /// <summary>
    /// Classical Kepler-equation solvers. All of them are safeguarded Newton iterations (Newton inside a
    /// bracket that always contains the root, bisection when a step leaves it), so they terminate after a
    /// bounded number of iterations for every finite input. The residuals are evaluated in split form,
    /// (E − sin E) + (1 − e)·sin E and (e − 1)·sinh H + (sinh H − H), which removes the catastrophic
    /// cancellation that makes the textbook forms fail for e near 1.
    /// </summary>
    public static class KeplerSolver
    {
        private const int MaxIterations = 100;

        /// <summary>
        /// Solves M = E − e·sin E for 0 ≤ e &lt; 1. M may be any finite angle (it is wrapped); the result
        /// is in [−π, π]. Starter: E = M + e·sin M for e &lt; 0.5, otherwise the root of the cubic
        /// (1 − e)E + eE³/6 = M, which is the leading-order solution near e = 1 and small M
        /// (the same idea as Markley's 1995 starter).
        /// </summary>
        public static double SolveElliptic(double meanAnomaly, double eccentricity)
        {
            if (!(eccentricity >= 0 && eccentricity < 1)) throw new ArgumentOutOfRangeException(nameof(eccentricity));
            if (double.IsNaN(meanAnomaly) || double.IsInfinity(meanAnomaly)) throw new ArgumentOutOfRangeException(nameof(meanAnomaly));
            double m = OrbitMath.WrapPi(meanAnomaly);
            bool neg = m < 0;
            m = Math.Abs(m);
            if (m == 0 || eccentricity == 0) return neg ? -m : m;
            double e = eccentricity, oneMinusE = 1.0 - e;

            double x;
            if (e < 0.5) x = m + e * Math.Sin(m);
            else x = CubicRoot(6.0 * oneMinusE / e, 6.0 * m / e);
            double lo = 0, hi = Math.PI;
            if (!(x > lo && x < hi)) x = 0.5 * (lo + hi);

            for (int i = 0; i < MaxIterations; i++)
            {
                double s = Math.Sin(x);
                double f = OrbitMath.XMinusSin(x) + oneMinusE * s - m;
                if (f == 0) break;
                if (f > 0) hi = x; else lo = x;
                double half = Math.Sin(0.5 * x);
                double df = 2.0 * half * half + oneMinusE * Math.Cos(x); // 1 − e·cos E, split
                double next = x - f / df;
                if (!(next > lo && next < hi)) next = 0.5 * (lo + hi);
                if (Math.Abs(next - x) <= 1e-16 * x || next == x) { x = next; break; }
                x = next;
            }
            return neg ? -x : x;
        }

        /// <summary>
        /// Solves M = e·sinh H − H for e &gt; 1 and any finite M (no wrapping: hyperbolic M is unbounded).
        /// The iteration starts at an upper bound, min(asinh(M/(e − 1)), cubic root of
        /// (e − 1)H + eH³/6 = M); the residual is convex for H &gt; 0, so Newton decreases monotonically
        /// onto the root with no overshoot and no overflow. Robust for e ≥ 1e9 and M ≥ 1e12.
        /// </summary>
        public static double SolveHyperbolic(double meanAnomaly, double eccentricity)
        {
            if (!(eccentricity > 1) || double.IsInfinity(eccentricity)) throw new ArgumentOutOfRangeException(nameof(eccentricity));
            if (double.IsNaN(meanAnomaly) || double.IsInfinity(meanAnomaly)) throw new ArgumentOutOfRangeException(nameof(meanAnomaly));
            bool neg = meanAnomaly < 0;
            double m = Math.Abs(meanAnomaly);
            if (m == 0) return 0;
            double e = eccentricity, eMinus1 = e - 1.0;

            double lo = OrbitMath.Asinh(m / e);
            double hi = Math.Min(OrbitMath.Asinh(m / eMinus1), CubicRoot(6.0 * eMinus1 / e, 6.0 * m / e));
            if (hi < lo) hi = lo;
            double x = hi;
            for (int i = 0; i < MaxIterations; i++)
            {
                double f = eMinus1 * Math.Sinh(x) + OrbitMath.SinhMinusX(x) - m;
                if (f == 0) break;
                if (f > 0) hi = x; else lo = x;
                double half = Math.Sinh(0.5 * x);
                double df = eMinus1 * Math.Cosh(x) + 2.0 * half * half; // e·cosh H − 1, split
                double next = x - f / df;
                if (!(next >= lo && next <= hi)) next = 0.5 * (lo + hi);
                if (Math.Abs(next - x) <= 1e-16 * x || next == x) { x = next; break; }
                x = next;
            }
            return neg ? -x : x;
        }

        /// <summary>
        /// Solves Barker's equation D + D³/3 = Mp for the parabolic anomaly D = tan(ν/2), in closed form
        /// D = 2·sinh(asinh(1.5·Mp)/3) (no cancellation for small Mp, no overflow for large Mp).
        /// </summary>
        public static double SolveParabolic(double parabolicMeanAnomaly)
        {
            if (double.IsNaN(parabolicMeanAnomaly) || double.IsInfinity(parabolicMeanAnomaly)) throw new ArgumentOutOfRangeException(nameof(parabolicMeanAnomaly));
            return 2.0 * Math.Sinh(OrbitMath.Asinh(1.5 * parabolicMeanAnomaly) / 3.0);
        }

        /// <summary>Mean anomaly from eccentric anomaly, split form (accurate for e near 1).</summary>
        public static double EllipticMeanAnomaly(double eccentricAnomaly, double eccentricity) =>
            OrbitMath.XMinusSin(eccentricAnomaly) + (1.0 - eccentricity) * Math.Sin(eccentricAnomaly);

        /// <summary>Mean anomaly from hyperbolic anomaly, split form (accurate for e near 1).</summary>
        public static double HyperbolicMeanAnomaly(double hyperbolicAnomaly, double eccentricity) =>
            (eccentricity - 1.0) * Math.Sinh(hyperbolicAnomaly) + OrbitMath.SinhMinusX(hyperbolicAnomaly);

        public static double TrueFromEccentric(double eccentricAnomaly, double eccentricity) =>
            2.0 * Math.Atan2(Math.Sqrt(1.0 + eccentricity) * Math.Sin(0.5 * eccentricAnomaly),
                             Math.Sqrt(1.0 - eccentricity) * Math.Cos(0.5 * eccentricAnomaly));

        public static double TrueFromHyperbolic(double hyperbolicAnomaly, double eccentricity) =>
            2.0 * Math.Atan(Math.Sqrt((eccentricity + 1.0) / (eccentricity - 1.0)) * Math.Tanh(0.5 * hyperbolicAnomaly));

        public static double TrueFromParabolic(double parabolicAnomaly) => 2.0 * Math.Atan(parabolicAnomaly);

        public static double EccentricFromTrue(double trueAnomaly, double eccentricity) =>
            2.0 * Math.Atan2(Math.Sqrt(1.0 - eccentricity) * Math.Sin(0.5 * trueAnomaly),
                             Math.Sqrt(1.0 + eccentricity) * Math.Cos(0.5 * trueAnomaly));

        /// <summary>Real root of x³ + p·x = q for p ≥ 0 (single real root), without cancellation.</summary>
        internal static double CubicRoot(double p, double q)
        {
            if (q == 0) return 0;
            if (p == 0) return OrbitMath.Cbrt(q);
            // x = 2·sqrt(p/3)·sinh(asinh((q/2)/(p/3)^(3/2))/3)
            double k = Math.Sqrt(p / 3.0);
            double arg = 0.5 * q / (k * k * k);
            if (double.IsInfinity(arg)) return OrbitMath.Cbrt(q);
            return 2.0 * k * Math.Sinh(OrbitMath.Asinh(arg) / 3.0);
        }
    }
}
