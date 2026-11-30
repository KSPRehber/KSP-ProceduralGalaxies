using System;

namespace ProceduralGalaxies.Core.Determinism
{
    /// <summary>
    /// Integer-only math helpers. Gameplay generation must not use Math.Exp/Log/Pow/Sin:
    /// those come from the platform C library and can differ in the last bit between
    /// Windows, Linux and macOS, which would make the same seed produce different galaxies.
    /// </summary>
    public static partial class FixedMath
    {
        public const int Q30One = 1 << 30;

        /// <summary>exp(-x) for x given in Q16 fixed point (x * 65536), result in Q30. Linear interpolation in a 1/64-step table; 0 beyond x = 16.</summary>
        public static long ExpNegQ30(long xQ16)
        {
            if (xQ16 <= 0) return Q30One;
            long index = xQ16 >> 10;
            if (index >= ExpNegTableQ30.Length - 1) return 0;
            long frac = xQ16 & 1023;
            long a = ExpNegTableQ30[index];
            long b = ExpNegTableQ30[index + 1];
            return a + (((b - a) * frac) >> 10);
        }

        /// <summary>Floor of the square root of a non-negative 64-bit integer.</summary>
        public static ulong ISqrt(ulong n)
        {
            if (n < 2) return n;
            ulong x = (ulong)Math.Sqrt(n); // sqrt is IEEE correctly rounded; corrected exactly below
            while (x * x > n) x--;
            while ((x + 1) * (x + 1) <= n) x++;
            return x;
        }
    }
}
