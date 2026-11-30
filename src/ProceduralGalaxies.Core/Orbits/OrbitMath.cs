// Orbit math (display and physics), NOT seeded generation. See docs/determinism.md: the generation
// determinism rules do not apply here. Nothing that feeds galaxy generation may use this namespace.
using System;

namespace ProceduralGalaxies.Core.Orbits
{
    /// <summary>
    /// Numerically careful elementary functions. net48 has no Math.Asinh/Acosh/Cbrt/Log1p, so they are
    /// written here; the series branches avoid the cancellation in sinh x − x and x − sin x that would
    /// otherwise ruin near-parabolic and small-anomaly results.
    /// </summary>
    internal static class OrbitMath
    {
        public const double TwoPi = 2 * Math.PI;
        public const double Ln2 = 0.69314718055994530942;

        /// <summary>log(1 + x) for x &gt; −1, accurate for tiny x (Goldberg's trick).</summary>
        public static double Log1p(double x)
        {
            double u = 1.0 + x;
            if (u == 1.0) return x;
            if (double.IsInfinity(u)) return Math.Log(u);
            return Math.Log(u) * x / (u - 1.0);
        }

        public static double Asinh(double x)
        {
            double ax = Math.Abs(x);
            double r;
            if (ax > 1e8) r = Math.Log(ax) + Ln2;
            else r = Log1p(ax + ax * ax / (1.0 + Math.Sqrt(1.0 + ax * ax)));
            return x < 0 ? -r : r;
        }

        /// <summary>acosh(1 + x) for x ≥ 0, accurate when x is tiny.</summary>
        public static double Acosh1p(double x)
        {
            if (x <= 0) return 0;
            if (x > 1e8) return Math.Log(1.0 + x) + Ln2;
            return Log1p(x + Math.Sqrt(x * (x + 2.0)));
        }

        public static double Cbrt(double x)
        {
            if (x == 0 || double.IsNaN(x) || double.IsInfinity(x)) return x;
            double ax = Math.Abs(x);
            double y = Math.Pow(ax, 1.0 / 3.0);
            y -= (y * y * y - ax) / (3.0 * y * y); // one Newton polish
            return x < 0 ? -y : y;
        }

        /// <summary>sinh(x) − x without cancellation.</summary>
        public static double SinhMinusX(double x)
        {
            if (Math.Abs(x) >= 1.0) return Math.Sinh(x) - x;
            double x2 = x * x;
            double term = x * x2 / 6.0;
            double sum = term;
            for (int k = 2; k < 20; k++)
            {
                term *= x2 / ((2 * k) * (2 * k + 1));
                double next = sum + term;
                if (next == sum) break;
                sum = next;
            }
            return sum;
        }

        /// <summary>x − sin(x) without cancellation.</summary>
        public static double XMinusSin(double x)
        {
            if (Math.Abs(x) >= 1.0) return x - Math.Sin(x);
            double x2 = x * x;
            double term = x * x2 / 6.0;
            double sum = term;
            for (int k = 2; k < 20; k++)
            {
                term *= -x2 / ((2 * k) * (2 * k + 1));
                double next = sum + term;
                if (next == sum) break;
                sum = next;
            }
            return sum;
        }

        /// <summary>Wraps an angle into [−π, π].</summary>
        public static double WrapPi(double angle) => Math.IEEERemainder(angle, TwoPi);

        /// <summary>Wraps an angle into [0, 2π).</summary>
        public static double Wrap2Pi(double angle)
        {
            double a = Math.IEEERemainder(angle, TwoPi);
            if (a < 0) a += TwoPi;
            return a >= TwoPi ? 0 : a;
        }

        /// <summary>
        /// Stumpff functions c2(ψ) = (1 − cos√ψ)/ψ and c3(ψ) = (√ψ − sin√ψ)/√ψ³, continued analytically
        /// to ψ ≤ 0 (hyperbolic) and evaluated by series for |ψ| ≤ 4 so there is no cancellation.
        /// </summary>
        public static void Stumpff(double psi, out double c2, out double c3)
        {
            if (psi > 4.0)
            {
                double s = Math.Sqrt(psi);
                double h = Math.Sin(0.5 * s);
                c2 = 2.0 * h * h / psi;
                c3 = (s - Math.Sin(s)) / (psi * s);
            }
            else if (psi < -4.0)
            {
                double s = Math.Sqrt(-psi);
                double h = Math.Sinh(0.5 * s);
                c2 = 2.0 * h * h / -psi;
                c3 = (Math.Sinh(s) - s) / (-psi * s);
            }
            else
            {
                // c2 = Σ (−ψ)^k / (2k+2)!, c3 = Σ (−ψ)^k / (2k+3)!
                double t2 = 0.5, t3 = 1.0 / 6.0;
                double s2 = t2, s3 = t3;
                for (int k = 1; k < 30; k++)
                {
                    t2 *= -psi / ((2 * k + 1) * (2 * k + 2));
                    t3 *= -psi / ((2 * k + 2) * (2 * k + 3));
                    double n2 = s2 + t2, n3 = s3 + t3;
                    if (n2 == s2 && n3 == s3) break;
                    s2 = n2;
                    s3 = n3;
                }
                c2 = s2;
                c3 = s3;
            }
        }
    }
}
