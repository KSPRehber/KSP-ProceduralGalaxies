using System;
using ProceduralGalaxies.Core.Determinism;

namespace ProceduralGalaxies.Core.Noise
{
    /// <summary>
    /// Seeded 3D gradient noise: a lattice with a hashed gradient at each corner and quintic interpolation, after the
    /// construction Perlin published in "Improving Noise" (2002). Written for this project.
    /// <para>Pure and thread-safe after construction: one immutable permutation table per instance and only
    /// <c>+ − × ÷</c>, <c>Math.Floor</c> and <c>Math.Sqrt</c>, so every IEEE-754 runtime gives the same bits
    /// (docs/determinism.md).</para>
    /// </summary>
    public sealed class GradientNoise3
    {
        /// <summary>Rounding of ridge crests, in noise units.</summary>
        private const double RidgeRound = 0.08;

        /// <summary>Per-octave input offsets, so octaves do not share lattice points.</summary>
        private const double OctaveOffset = 37.19;

        private readonly int[] _perm = new int[512];

        public GradientNoise3(ulong seed)
        {
            var p = new int[256];
            for (int i = 0; i < 256; i++) p[i] = i;
            var rng = new Pcg32(seed, (seed >> 17) ^ 0x6A09E667F3BCC909UL);
            for (int i = 255; i > 0; i--)
            {
                int j = (int)rng.NextBounded((uint)i + 1);
                int t = p[i];
                p[i] = p[j];
                p[j] = t;
            }
            for (int i = 0; i < 512; i++) _perm[i] = p[i & 255];
        }

        /// <summary>Noise at (x, y, z), clamped to [-1, 1]. One lattice cell is about one feature across.</summary>
        public double Sample(double x, double y, double z)
        {
            double fx = Math.Floor(x), fy = Math.Floor(y), fz = Math.Floor(z);
            int xi = (int)fx & 255, yi = (int)fy & 255, zi = (int)fz & 255;
            x -= fx;
            y -= fy;
            z -= fz;
            double u = x * x * x * (x * (x * 6 - 15) + 10);
            double v = y * y * y * (y * (y * 6 - 15) + 10);
            double w = z * z * z * (z * (z * 6 - 15) + 10);

            int[] p = _perm;
            int a = p[xi] + yi, aa = p[a] + zi, ab = p[a + 1] + zi;
            int b = p[xi + 1] + yi, ba = p[b] + zi, bb = p[b + 1] + zi;

            // Gradients written out (Mono does not inline a helper this size).
            double[] gx = GX, gy = GY, gz = GZ;
            double x1 = x - 1, y1 = y - 1, z1 = z - 1;
            int h0 = p[aa] & 15, h1 = p[ba] & 15, h2 = p[ab] & 15, h3 = p[bb] & 15;
            int h4 = p[aa + 1] & 15, h5 = p[ba + 1] & 15, h6 = p[ab + 1] & 15, h7 = p[bb + 1] & 15;
            double g000 = gx[h0] * x + gy[h0] * y + gz[h0] * z, g100 = gx[h1] * x1 + gy[h1] * y + gz[h1] * z;
            double g010 = gx[h2] * x + gy[h2] * y1 + gz[h2] * z, g110 = gx[h3] * x1 + gy[h3] * y1 + gz[h3] * z;
            double g001 = gx[h4] * x + gy[h4] * y + gz[h4] * z1, g101 = gx[h5] * x1 + gy[h5] * y + gz[h5] * z1;
            double g011 = gx[h6] * x + gy[h6] * y1 + gz[h6] * z1, g111 = gx[h7] * x1 + gy[h7] * y1 + gz[h7] * z1;

            double x00 = g000 + u * (g100 - g000), x10 = g010 + u * (g110 - g010);
            double x01 = g001 + u * (g101 - g001), x11 = g011 + u * (g111 - g011);
            double y0 = x00 + v * (x10 - x00), y1v = x01 + v * (x11 - x01);
            double n = y0 + w * (y1v - y0);
            return n > 1 ? 1 : (n < -1 ? -1 : n);
        }

        /// <summary>
        /// Fractal sum of <paramref name="octaves"/> octaves, each <paramref name="lacunarity"/> times finer and
        /// <paramref name="gain"/> times weaker, normalised to [-1, 1].
        /// </summary>
        public double Fbm(double x, double y, double z, int octaves, double lacunarity, double gain)
        {
            double sum = 0, amp = 1, norm = 0, f = 1, off = 0;
            for (int i = 0; i < octaves; i++)
            {
                sum += amp * Sample(x * f + off, y * f + off, z * f + off);
                norm += amp;
                amp *= gain;
                f *= lacunarity;
                off += OctaveOffset;
            }
            return norm > 0 ? sum / norm : 0;
        }

        /// <summary>
        /// Ridged multifractal: crests where the noise crosses zero, each octave weighted by the one before so detail
        /// gathers on the ridges. Normalised to [0, 1]. The crests are rounded (a smooth |n|), so a terrain mesh of a
        /// few tens of metres follows them; with a true |n| the collider and the exact height part on every crest.
        /// </summary>
        public double Ridged(double x, double y, double z, int octaves, double lacunarity, double gain)
        {
            double sum = 0, amp = 1, norm = 0, f = 1, off = 0, weight = 1;
            for (int i = 0; i < octaves; i++)
            {
                double n = Sample(x * f + off, y * f + off, z * f + off);
                // Smooth |n|: a parabola within RidgeRound of zero, matching |n| and its slope at the joins.
                double an = n < 0 ? -n : n;
                if (an < RidgeRound) an = (n * n / RidgeRound + RidgeRound) * 0.5;
                n = (1 - an) * (1 / (1 - 0.5 * RidgeRound));
                n *= n;
                n *= weight;
                weight = n * 2;
                if (weight > 1) weight = 1;
                sum += amp * n;
                norm += amp;
                amp *= gain;
                f *= lacunarity;
                off += OctaveOffset;
            }
            return norm > 0 ? sum / norm : 0;
        }

        // Perlin's 12 cube-edge gradients, padded to 16 by repeating four (index = hash & 15). Lookups instead of a
        // switch: random hashes defeat branch prediction. Immutable after type initialisation.
        private static readonly double[] GX = { 1, -1, 1, -1, 1, -1, 1, -1, 0, 0, 0, 0, 1, 0, -1, 0 };
        private static readonly double[] GY = { 1, 1, -1, -1, 0, 0, 0, 0, 1, -1, 1, -1, 1, -1, 1, -1 };
        private static readonly double[] GZ = { 0, 0, 0, 0, 1, 1, -1, -1, 1, 1, -1, -1, 0, 1, 0, -1 };
    }
}
