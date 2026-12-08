using System;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.MapData;

namespace ProceduralGalaxies.Core.Sky
{
    /// <summary>
    /// The optional accretion disc drawn around a lensed black hole (docs/deep-sky-plan.md step 4, owner question Q3: off by
    /// default, a dim generated disc when on). An RGBA image for Singularity's radial disc mapping: x runs once around the
    /// disc (u = angle), y from the inner edge (row 0) to the outer edge (v = radius). Singularity shows rgb × alpha.
    /// <para>A thin disc's temperature falls as r^-3/4 and its surface brightness, near enough, as r^-3; the colour is the
    /// blackbody colour of that temperature. Faint streaks along the orbit (a few per turn, seeded by angle only) show the
    /// rotation. Cosmetic: not part of the golden check. Pure and thread-safe.</para>
    /// <para>The first and last <see cref="ClearRows"/> rows are fully transparent (deep-sky plan B-5). Singularity's ray
    /// tracer tests the disc against its whole plane, not the ring, and clamps the radius into v ∈ [0, 1]; with the
    /// repeat wrap it sets for radial mapping, the bilinear sample at either clamped end mixes the outermost and innermost
    /// rows. Every ray crossing the disc plane inside the lensing sphere, outside the disc or inside its inner edge, takes
    /// that mix: with a visible inner row it showed as a faint band out to the sphere's edge.</para>
    /// </summary>
    public static class AccretionDiscTexture
    {
        /// <summary>Temperature at the inner edge, kelvin (a stellar-mass disc's inner region is far hotter; this is display only).</summary>
        public const double InnerTemperatureK = 9000;

        /// <summary>Outer radius over inner radius that the image spans (Singularity's v from 0 to 1).</summary>
        public const double RadiusRatio = 5;

        /// <summary>Overall brightness: "dim" (Q3).</summary>
        public const double Gain = 0.45;

        /// <summary>Transparent rows at each radial end (see the class remarks).</summary>
        public const int ClearRows = 2;

        /// <summary>Changes whenever the image does, so an image written by an older build is never reused (it is part of the file name).</summary>
        public const int Version = 2;

        /// <summary>
        /// The image, <paramref name="width"/> × <paramref name="height"/> RGBA bytes, rows from the inner edge outward (the
        /// order of <c>Texture2D.SetPixels32</c> / <c>LoadRawTextureData</c>: row 0 is v = 0).
        /// </summary>
        public static byte[] Build(int width = 256, int height = 64)
        {
            if (width < 2 || height < 2 * ClearRows + 1) throw new ArgumentOutOfRangeException(nameof(width), "At least 2 × " + (2 * ClearRows + 1) + ".");
            var rgba = new byte[width * height * 4];
            var streak = new double[width];
            for (int x = 0; x < width; x++) streak[x] = Streak((double)x / width);
            for (int y = 0; y < height; y++)
            {
                double v = (y + 0.5) / height;
                double r = 1 + v * (RadiusRatio - 1);                      // in inner radii
                double t = InnerTemperatureK * DetMath.Pow(r, -0.75);
                SrgbColor c = StarColor.FromTemperature(t);
                bool clear = y < ClearRows || y >= height - ClearRows;
                double brightness = clear ? 0 : Gain * DetMath.Pow(r, -3) * EdgeFade(v);
                for (int x = 0; x < width; x++)
                {
                    double a = DetMath.Clamp(brightness * streak[x], 0, 1);
                    int i = (y * width + x) * 4;
                    rgba[i] = ToByte(c.R);
                    rgba[i + 1] = ToByte(c.G);
                    rgba[i + 2] = ToByte(c.B);
                    rgba[i + 3] = ToByte(a);
                }
            }
            return rgba;
        }

        /// <summary>Soft inner and outer edges, so the disc does not end in a hard ring.</summary>
        private static double EdgeFade(double v)
        {
            double inner = DetMath.Clamp(v / 0.06, 0, 1), outer = DetMath.Clamp((1 - v) / 0.35, 0, 1);
            return inner * outer;
        }

        /// <summary>Brightness along the orbit: 1 ± 0.25 from three waves with fixed phases (periodic in u).</summary>
        private static double Streak(double u)
        {
            const double TwoPi = 2 * Math.PI;
            return 1 + 0.12 * DetMath.Sin(TwoPi * 3 * u + 0.7) + 0.08 * DetMath.Sin(TwoPi * 7 * u + 2.1) + 0.05 * DetMath.Sin(TwoPi * 13 * u + 4.4);
        }

        private static byte ToByte(double x) => (byte)Math.Round(DetMath.Clamp(x, 0, 1) * 255);
    }
}
