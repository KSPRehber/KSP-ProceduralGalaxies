using System;

namespace ProceduralGalaxies.Core.Determinism
{
    /// <summary>
    /// Deterministic elementary functions for generation code.
    /// <para>
    /// <see cref="Math.Exp(double)"/>, <see cref="Math.Log(double)"/>, <see cref="Math.Pow(double, double)"/> and friends
    /// call the platform C library, whose last bits differ between Windows, Linux and macOS. These versions use only
    /// IEEE 754 addition, subtraction, multiplication, division and square root, which every x64 .NET and Mono runtime
    /// computes bit-identically (SSE2, no automatic FMA contraction). Accuracy is about 1e-15 relative, which is far
    /// beyond what generation needs; the point is reproducibility, not the last ulp.
    /// </para>
    /// Rules: see docs/determinism.md. Keep the operation order of these functions fixed: changing it changes galaxies.
    /// </summary>
    public static class DetMath
    {
        private const double Ln2Hi = 6.93147180369123816490e-01; // fdlibm split of ln 2
        private const double Ln2Lo = 1.90821492927058770002e-10;
        private const double InvLn2 = 1.44269504088896338700e+00;
        private const double Sqrt2 = 1.41421356237309504880;
        private const double Ln10 = 2.30258509299404568402;

        public const double Pi = 3.14159265358979323846;
        public const double TwoPi = 2 * Pi;

        /// <summary>Natural logarithm. Returns NaN for x &lt; 0 or NaN, -Infinity for 0.</summary>
        public static double Log(double x)
        {
            if (double.IsNaN(x) || x < 0) return double.NaN;
            if (x == 0) return double.NegativeInfinity;
            if (double.IsPositiveInfinity(x)) return x;

            long bits = BitConverter.DoubleToInt64Bits(x);
            int exponent = (int)((bits >> 52) & 0x7FF);
            if (exponent == 0)
            {
                // Subnormal: scale into the normal range exactly.
                x *= 18014398509481984.0; // 2^54
                bits = BitConverter.DoubleToInt64Bits(x);
                exponent = (int)((bits >> 52) & 0x7FF) - 54;
            }
            int k = exponent - 1023;
            // Mantissa m in [1, 2).
            double m = BitConverter.Int64BitsToDouble((bits & 0x000FFFFFFFFFFFFFL) | 0x3FF0000000000000L);
            if (m > Sqrt2)
            {
                m *= 0.5;
                k++;
            }

            // log(m) = 2 atanh(s), s = (m-1)/(m+1), |s| <= 0.1716.
            double s = (m - 1) / (m + 1);
            double s2 = s * s;
            double sum = 1.0 / 23;
            sum = sum * s2 + 1.0 / 21;
            sum = sum * s2 + 1.0 / 19;
            sum = sum * s2 + 1.0 / 17;
            sum = sum * s2 + 1.0 / 15;
            sum = sum * s2 + 1.0 / 13;
            sum = sum * s2 + 1.0 / 11;
            sum = sum * s2 + 1.0 / 9;
            sum = sum * s2 + 1.0 / 7;
            sum = sum * s2 + 1.0 / 5;
            sum = sum * s2 + 1.0 / 3;
            sum = sum * s2 + 1.0;
            double logM = 2 * s * sum;

            return k * Ln2Hi + (logM + k * Ln2Lo);
        }

        public static double Log10(double x) => Log(x) / Ln10;

        /// <summary>e^x.</summary>
        public static double Exp(double x)
        {
            if (double.IsNaN(x)) return x;
            if (x > 709.78) return double.PositiveInfinity;
            if (x < -745.13) return 0;

            double kd = Floor(x * InvLn2 + 0.5);
            int k = (int)kd;
            double r = (x - kd * Ln2Hi) - kd * Ln2Lo; // |r| <= ~0.347

            // Taylor series of e^r to degree 16 (error < 1e-17 for |r| < 0.35).
            double p = 1.0 / 20922789888000.0;           // 1/16!
            p = p * r + 1.0 / 1307674368000.0;           // 1/15!
            p = p * r + 1.0 / 87178291200.0;
            p = p * r + 1.0 / 6227020800.0;
            p = p * r + 1.0 / 479001600.0;
            p = p * r + 1.0 / 39916800.0;
            p = p * r + 1.0 / 3628800.0;
            p = p * r + 1.0 / 362880.0;
            p = p * r + 1.0 / 40320.0;
            p = p * r + 1.0 / 5040.0;
            p = p * r + 1.0 / 720.0;
            p = p * r + 1.0 / 120.0;
            p = p * r + 1.0 / 24.0;
            p = p * r + 1.0 / 6.0;
            p = p * r + 0.5;
            p = p * r + 1.0;
            p = p * r + 1.0;

            return ScaleByPowerOfTwo(p, k);
        }

        /// <summary>x^y for x &gt; 0 (and x = 0 with y &gt; 0). Negative bases are not needed by generation and return NaN.</summary>
        public static double Pow(double x, double y)
        {
            if (y == 0) return 1;
            if (x == 1) return 1;
            if (x == 0) return y > 0 ? 0 : double.PositiveInfinity;
            if (x < 0 || double.IsNaN(x) || double.IsNaN(y)) return double.NaN;
            return Exp(y * Log(x));
        }

        public static double Pow10(double y) => Exp(y * Ln10);

        /// <summary>Cube root for any sign, refined with one Newton step.</summary>
        public static double Cbrt(double x)
        {
            if (x == 0 || double.IsNaN(x) || double.IsInfinity(x)) return x;
            double a = x < 0 ? -x : x;
            double r = Exp(Log(a) / 3);
            r -= (r * r * r - a) / (3 * r * r);
            return x < 0 ? -r : r;
        }

        /// <summary>IEEE correctly rounded, so deterministic everywhere.</summary>
        public static double Sqrt(double x) => Math.Sqrt(x);

        /// <summary>Exact on every runtime.</summary>
        public static double Floor(double x) => Math.Floor(x);

        public static double Clamp(double x, double min, double max) => x < min ? min : (x > max ? max : x);

        // ---- Trigonometry ------------------------------------------------------------------------
        // Cody-Waite split of pi/2 (fdlibm) so range reduction stays exact for |x| up to ~1e5.
        private const double PioHi = 1.57079632673412561417e+00;
        private const double PioLo = 6.07710050650619224932e-11;

        /// <summary>Sine. Accurate to ~1e-15 for |x| &lt; 1e5 (generation only needs small angles).</summary>
        public static double Sin(double x) => SinCos(x, false);

        /// <summary>Cosine. Accurate to ~1e-15 for |x| &lt; 1e5.</summary>
        public static double Cos(double x) => SinCos(x, true);

        private static double SinCos(double x, bool cosine)
        {
            if (double.IsNaN(x) || double.IsInfinity(x)) return double.NaN;
            double kd = Floor(x / (Pi / 2) + 0.5);
            double r = (x - kd * PioHi) - kd * PioLo; // |r| <= pi/4
            long quadrant = (long)kd + (cosine ? 1 : 0);
            int q = (int)(((quadrant % 4) + 4) % 4);
            double r2 = r * r;
            switch (q)
            {
                case 0: return SinPoly(r, r2);
                case 1: return CosPoly(r2);
                case 2: return -SinPoly(r, r2);
                default: return -CosPoly(r2);
            }
        }

        private static double SinPoly(double r, double r2)
        {
            // Taylor to r^19; error < 1e-17 on |r| <= pi/4.
            double p = -1.0 / 121645100408832000.0;   // -1/19!
            p = p * r2 + 1.0 / 355687428096000.0;     // 1/17!
            p = p * r2 - 1.0 / 1307674368000.0;
            p = p * r2 + 1.0 / 6227020800.0;
            p = p * r2 - 1.0 / 39916800.0;
            p = p * r2 + 1.0 / 362880.0;
            p = p * r2 - 1.0 / 5040.0;
            p = p * r2 + 1.0 / 120.0;
            p = p * r2 - 1.0 / 6.0;
            return r + r * r2 * p;
        }

        private static double CosPoly(double r2)
        {
            double p = 1.0 / 6402373705728000.0;      // 1/18!
            p = p * r2 - 1.0 / 20922789888000.0;      // 1/16!
            p = p * r2 + 1.0 / 87178291200.0;
            p = p * r2 - 1.0 / 479001600.0;
            p = p * r2 + 1.0 / 3628800.0;
            p = p * r2 - 1.0 / 40320.0;
            p = p * r2 + 1.0 / 720.0;
            p = p * r2 - 1.0 / 24.0;
            p = p * r2 + 0.5;
            return 1 - r2 * p;
        }

        /// <summary>Arctangent of y/x in (−π, π], with the usual quadrant rules.</summary>
        public static double Atan2(double y, double x)
        {
            if (double.IsNaN(x) || double.IsNaN(y)) return double.NaN;
            if (x == 0 && y == 0) return 0;
            double ax = x < 0 ? -x : x;
            double ay = y < 0 ? -y : y;
            double a = ay <= ax ? Atan01(ay / ax) : Pi / 2 - Atan01(ax / ay);
            if (x < 0) a = Pi - a;
            return y < 0 ? -a : a;
        }

        public static double Atan(double x) => Atan2(x, 1);

        /// <summary>atan on [0, 1]: shift by π/8 steps so the series argument stays below tan(π/16).</summary>
        private static double Atan01(double t)
        {
            // atan(t) = c + atan((t - tan c)/(1 + t tan c)) with c in {0, π/8, π/4, 3π/8}.
            const double Tan8 = 0.41421356237309504880;   // tan(π/8)
            const double Tan4 = 1.0;
            const double Tan38 = 2.41421356237309504880;  // tan(3π/8)
            double c, tc;
            if (t < 0.19891236737965800691) { c = 0; tc = 0; }                  // tan(π/16)
            else if (t < 0.66817863791929891999) { c = Pi / 8; tc = Tan8; }      // tan(3π/16)
            else if (t <= 1.0) { c = Pi / 4; tc = Tan4; }
            else { c = 3 * Pi / 8; tc = Tan38; }
            double u = c == 0 ? t : (t - tc) / (1 + t * tc);
            // Odd series to u^27, |u| <= tan(π/16) ~ 0.199: error < 1e-19.
            double u2 = u * u;
            double p = 1.0 / 27;
            p = -p * u2 + 1.0 / 25;
            p = -p * u2 + 1.0 / 23;
            p = -p * u2 + 1.0 / 21;
            p = -p * u2 + 1.0 / 19;
            p = -p * u2 + 1.0 / 17;
            p = -p * u2 + 1.0 / 15;
            p = -p * u2 + 1.0 / 13;
            p = -p * u2 + 1.0 / 11;
            p = -p * u2 + 1.0 / 9;
            p = -p * u2 + 1.0 / 7;
            p = -p * u2 + 1.0 / 5;
            p = -p * u2 + 1.0 / 3;
            p = -p * u2 + 1.0;
            return c + u * p;
        }

        private static double ScaleByPowerOfTwo(double value, int k)
        {
            // Apply 2^k in up to three exact steps so intermediate factors stay normal.
            while (k > 1000)
            {
                value *= BitConverter.Int64BitsToDouble((long)(1000 + 1023) << 52);
                k -= 1000;
            }
            while (k < -1000)
            {
                value *= BitConverter.Int64BitsToDouble((long)(-1000 + 1023) << 52);
                k += 1000;
            }
            return value * BitConverter.Int64BitsToDouble((long)(k + 1023) << 52);
        }
    }
}
