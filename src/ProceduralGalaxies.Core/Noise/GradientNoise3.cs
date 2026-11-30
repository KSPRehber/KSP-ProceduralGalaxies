using System;
using ProceduralGalaxies.Core.Determinism;

namespace ProceduralGalaxies.Core.Noise
{
    /// <summary>
    /// Seeded 3D gradient noise: a lattice with a hashed gradient at each corner and quintic interpolation, after the
    /// construction Perlin published in "Improving Noise" (2002). Written for this project.
    /// <para>Pure and thread-safe after construction: one immutable permutation table per instance and only
    /// <c>+ − ×</c> and <c>Math.Floor</c>, so every IEEE-754 runtime gives the same bits (docs/determinism.md).</para>
    /// </summary>
    public sealed class GradientNoise3
    {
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

            double x1 = x - 1, y1 = y - 1, z1 = z - 1;
            double g000 = Grad(p[aa], x, y, z), g100 = Grad(p[ba], x1, y, z);
            double g010 = Grad(p[ab], x, y1, z), g110 = Grad(p[bb], x1, y1, z);
            double g001 = Grad(p[aa + 1], x, y, z1), g101 = Grad(p[ba + 1], x1, y, z1);
            double g011 = Grad(p[ab + 1], x, y1, z1), g111 = Grad(p[bb + 1], x1, y1, z1);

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
        /// Ridged multifractal: sharp crests where the noise crosses zero, each octave weighted by the one before so
        /// detail gathers on the ridges. Normalised to [0, 1].
        /// </summary>
        public double Ridged(double x, double y, double z, int octaves, double lacunarity, double gain)
        {
            double sum = 0, amp = 1, norm = 0, f = 1, off = 0, weight = 1;
            for (int i = 0; i < octaves; i++)
            {
                double n = Sample(x * f + off, y * f + off, z * f + off);
                n = 1 - (n < 0 ? -n : n);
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

        private static double Grad(int hash, double x, double y, double z)
        {
            int h = hash & 15;
            return GX[h] * x + GY[h] * y + GZ[h] * z;
        }
    }
}
