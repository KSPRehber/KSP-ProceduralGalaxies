using ProceduralGalaxies.Core.Determinism;

namespace ProceduralGalaxies.Core.Terrain
{
    /// <summary>
    /// Seeded 3D gradient noise (Perlin's improved gradients, quintic fade) built only from integer hashing,
    /// <c>Math.Floor</c> and IEEE + − × ÷, so it returns the same bits on every runtime (docs/determinism.md).
    /// Terrain height feeds physics, so no platform maths here.
    /// </summary>
    public static class Noise
    {
        /// <summary>Gradient noise in about [-1, 1].</summary>
        public static double Gradient(ulong seed, double x, double y, double z)
        {
            double fx = DetMath.Floor(x), fy = DetMath.Floor(y), fz = DetMath.Floor(z);
            long ix = (long)fx, iy = (long)fy, iz = (long)fz;
            double dx = x - fx, dy = y - fy, dz = z - fz;
            double u = Fade(dx), v = Fade(dy), w = Fade(dz);

            double n000 = Grad(Hash(seed, ix, iy, iz), dx, dy, dz);
            double n100 = Grad(Hash(seed, ix + 1, iy, iz), dx - 1, dy, dz);
            double n010 = Grad(Hash(seed, ix, iy + 1, iz), dx, dy - 1, dz);
            double n110 = Grad(Hash(seed, ix + 1, iy + 1, iz), dx - 1, dy - 1, dz);
            double n001 = Grad(Hash(seed, ix, iy, iz + 1), dx, dy, dz - 1);
            double n101 = Grad(Hash(seed, ix + 1, iy, iz + 1), dx - 1, dy, dz - 1);
            double n011 = Grad(Hash(seed, ix, iy + 1, iz + 1), dx, dy - 1, dz - 1);
            double n111 = Grad(Hash(seed, ix + 1, iy + 1, iz + 1), dx - 1, dy - 1, dz - 1);

            double x00 = n000 + u * (n100 - n000);
            double x10 = n010 + u * (n110 - n010);
            double x01 = n001 + u * (n101 - n001);
            double x11 = n011 + u * (n111 - n011);
            double y0 = x00 + v * (x10 - x00);
            double y1 = x01 + v * (x11 - x01);
            return y0 + w * (y1 - y0);
        }

        /// <summary>Fractal sum of <paramref name="octaves"/> layers, each at double frequency and <paramref name="gain"/> times the amplitude. About [-1, 1].</summary>
        public static double Fbm(ulong seed, double x, double y, double z, int octaves, double gain = 0.5)
        {
            double sum = 0, amp = 1, norm = 0;
            for (int i = 0; i < octaves; i++)
            {
                sum += amp * Gradient(seed + (ulong)i * 0x9E3779B97F4A7C15UL, x, y, z);
                norm += amp;
                amp *= gain;
                x *= 2.0; y *= 2.0; z *= 2.0;
            }
            return sum / norm;
        }

        /// <summary>Ridged fractal: sharp crests where the noise crosses zero. About [0, 1].</summary>
        public static double Ridged(ulong seed, double x, double y, double z, int octaves, double gain = 0.5)
        {
            double sum = 0, amp = 1, norm = 0;
            for (int i = 0; i < octaves; i++)
            {
                double n = Gradient(seed + (ulong)i * 0x9E3779B97F4A7C15UL, x, y, z);
                double r = 1 - (n < 0 ? -n : n);
                sum += amp * r * r;
                norm += amp;
                amp *= gain;
                x *= 2.0; y *= 2.0; z *= 2.0;
            }
            return sum / norm;
        }

        /// <summary>Integer lattice hash. Public for the crater cells, which use the same lattice idea.</summary>
        public static ulong Hash(ulong seed, long x, long y, long z)
        {
            ulong h = AddressHash.Combine(seed, x);
            h = AddressHash.Combine(h, y);
            return AddressHash.Combine(h, z);
        }

        /// <summary>A hash mapped to [0, 1).</summary>
        public static double Unit(ulong h) => (h >> 11) * (1.0 / 9007199254740992.0);

        private static double Fade(double t) => t * t * t * (t * (t * 6 - 15) + 10);

        private static double Grad(ulong hash, double x, double y, double z)
        {
            int h = (int)(hash >> 60);
            double u = h < 8 ? x : y;
            double v = h < 4 ? y : (h == 12 || h == 14 ? x : z);
            return ((h & 1) == 0 ? u : -u) + ((h & 2) == 0 ? v : -v);
        }
    }
}
