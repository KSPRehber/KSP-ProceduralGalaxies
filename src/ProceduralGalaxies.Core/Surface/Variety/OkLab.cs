using ProceduralGalaxies.Core.Determinism;

namespace ProceduralGalaxies.Core.Surface.Variety
{
    /// <summary>
    /// sRGB to OKLab (Björn Ottosson, 2020: a perceptual colour space where Euclidean distance follows perceived difference
    /// better than CIELAB), for the variety descriptors. L is 0 (black) to 1 (white); a and b are about ±0.4.
    /// <see cref="DetMath"/> only, so the same colour gives the same numbers on every runtime.
    /// </summary>
    public static class OkLab
    {
        /// <summary>sRGB-encoded channel (0-1, clamped) to linear light.</summary>
        public static double SrgbToLinear(double c)
        {
            c = c < 0 ? 0 : c > 1 ? 1 : c;
            return c <= 0.04045 ? c / 12.92 : DetMath.Pow((c + 0.055) / 1.055, 2.4);
        }

        /// <summary>Linear sRGB (D65) to OKLab.</summary>
        public static void FromLinear(double r, double g, double b, out double l, out double a, out double bb)
        {
            double lc = DetMath.Cbrt(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b);
            double mc = DetMath.Cbrt(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b);
            double sc = DetMath.Cbrt(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b);
            l = 0.2104542553 * lc + 0.7936177850 * mc - 0.0040720468 * sc;
            a = 1.9779984951 * lc - 2.4285922050 * mc + 0.4505937099 * sc;
            bb = 0.0259040371 * lc + 0.7827717662 * mc - 0.8086757660 * sc;
        }

        /// <summary>sRGB-encoded colour (0-1 per channel) to OKLab.</summary>
        public static void FromSrgb(double r, double g, double b, out double l, out double a, out double bb) =>
            FromLinear(SrgbToLinear(r), SrgbToLinear(g), SrgbToLinear(b), out l, out a, out bb);
    }
}
