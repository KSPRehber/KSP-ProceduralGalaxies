using System;
using ProceduralGalaxies.Core.Determinism;

namespace ProceduralGalaxies.Core.Noise
{
    /// <summary>One cellular (Worley) lookup: distances in cell units and the nearest cell's identity.</summary>
    public struct CellSample
    {
        /// <summary>Distance to the nearest and second-nearest feature point.</summary>
        public double F1, F2;
        /// <summary>
        /// Distance to the nearest cell border (the bisector between the nearest point and its closest rival), when asked
        /// for; otherwise +∞. Uniform-width cracks come from it.
        /// </summary>
        public double Edge;
        /// <summary>Hash of the nearest cell (its wrapped lattice index): the key for its random properties.</summary>
        public uint Id;
        /// <summary>Hash of the second-nearest cell.</summary>
        public uint Id2;
        /// <summary>From the nearest feature point to the sample, in cell units.</summary>
        public double Dx, Dy;
    }

    /// <summary>
    /// Noise on a unit square that tiles: every function here has period 1 in u and in v, because its lattice wraps after
    /// a whole number of cells (looks phase B5, the ground textures). Gradient noise, fractal sums and cellular noise
    /// with crack distances. Written for this project.
    /// <para>Pure and thread-safe; integer hashing plus <c>+ − × ÷</c>, floor and sqrt, so it gives the same bits on every
    /// runtime (docs/determinism.md).</para>
    /// </summary>
    public sealed class TileNoise
    {
        private static readonly double[] GradX = new double[16], GradY = new double[16];

        private readonly uint _seed;

        static TileNoise()
        {
            for (int k = 0; k < 16; k++)
            {
                double a = (k + 0.5) * DetMath.TwoPi / 16;
                GradX[k] = DetMath.Cos(a);
                GradY[k] = DetMath.Sin(a);
            }
        }

        public TileNoise(ulong seed) => _seed = unchecked((uint)(seed >> 32) ^ (uint)seed ^ 0x5BD1E995u);

        /// <summary>Hash of lattice cell (x, y) of an <paramref name="n"/>-cell layer; x and y are wrapped first.</summary>
        public uint CellHash(int x, int y, int n, uint salt)
        {
            x %= n;
            if (x < 0) x += n;
            y %= n;
            if (y < 0) y += n;
            return Hash(x, y, salt * 0x632BE5ABu + (uint)n);
        }

        private uint Hash(int x, int y, uint salt)
        {
            unchecked
            {
                uint h = _seed ^ (salt * 0x9E3779B9u);
                h ^= (uint)x * 0x85EBCA6Bu;
                h = ((h << 13) | (h >> 19)) * 0xC2B2AE35u;
                h ^= (uint)y * 0x27D4EB2Fu;
                h = ((h << 15) | (h >> 17)) * 0x165667B1u;
                h ^= h >> 16;
                h *= 0x85EBCA6Bu;
                h ^= h >> 13;
                h *= 0xC2B2AE35u;
                h ^= h >> 16;
                return h;
            }
        }

        /// <summary>The <paramref name="k"/>-th uniform number in [0, 1) drawn from hash <paramref name="h"/>.</summary>
        public static double Unit(uint h, int k)
        {
            unchecked
            {
                uint x = h + (uint)k * 0x9E3779B9u;
                x ^= x >> 16;
                x *= 0x7FEB352Du;
                x ^= x >> 15;
                x *= 0x846CA68Bu;
                x ^= x >> 16;
                return (x >> 8) * (1.0 / 16777216.0);
            }
        }

        /// <summary>
        /// Gradient noise at (u, v) with <paramref name="n"/> cells across the tile, about −1…1. Quintic interpolation,
        /// 16 gradient directions.
        /// </summary>
        public double Gradient(double u, double v, int n, uint salt = 0) => Gradient(u, v, n, n, salt);

        /// <summary>
        /// Gradient noise with <paramref name="nu"/> cells across in u and <paramref name="nv"/> in v (stretched features).
        /// </summary>
        public double Gradient(double u, double v, int nu, int nv, uint salt)
        {
            double x = u * nu, y = v * nv;
            double fx = Math.Floor(x), fy = Math.Floor(y);
            int ix = (int)fx % nu, iy = (int)fy % nv;
            if (ix < 0) ix += nu;
            if (iy < 0) iy += nv;
            int ix1 = ix + 1 == nu ? 0 : ix + 1, iy1 = iy + 1 == nv ? 0 : iy + 1;
            x -= fx;
            y -= fy;
            uint s = unchecked(salt * 0x632BE5ABu + (uint)nu + ((uint)nv << 12));
            int h00 = (int)(Hash(ix, iy, s) & 15), h10 = (int)(Hash(ix1, iy, s) & 15);
            int h01 = (int)(Hash(ix, iy1, s) & 15), h11 = (int)(Hash(ix1, iy1, s) & 15);
            double x1 = x - 1, y1 = y - 1;
            double g00 = GradX[h00] * x + GradY[h00] * y, g10 = GradX[h10] * x1 + GradY[h10] * y;
            double g01 = GradX[h01] * x + GradY[h01] * y1, g11 = GradX[h11] * x1 + GradY[h11] * y1;
            double fu = x * x * x * (x * (x * 6 - 15) + 10), fv = y * y * y * (y * (y * 6 - 15) + 10);
            double a = g00 + fu * (g10 - g00), b = g01 + fu * (g11 - g01);
            return 1.4 * (a + fv * (b - a));
        }

        /// <summary>
        /// Fractal sum of <paramref name="octaves"/> octaves from <paramref name="n"/> cells, each twice as fine and
        /// <paramref name="gain"/> times weaker, normalised to about −1…1.
        /// </summary>
        public double Fbm(double u, double v, int n, int octaves, double gain, uint salt = 0)
        {
            double sum = 0, amp = 1, norm = 0;
            for (int i = 0; i < octaves; i++)
            {
                sum += amp * Gradient(u, v, n << i, salt + (uint)i * 7919u);
                norm += amp;
                amp *= gain;
            }
            return sum / norm;
        }

        /// <summary>
        /// Ridged fractal sum: sharp crests where each octave crosses zero, normalised to about 0…1 (crests near 1).
        /// </summary>
        public double Ridged(double u, double v, int n, int octaves, double gain, uint salt = 0)
        {
            double sum = 0, amp = 1, norm = 0;
            for (int i = 0; i < octaves; i++)
            {
                double g = Gradient(u, v, n << i, salt + (uint)i * 7919u);
                double r = 1 - (g < 0 ? -g : g);
                sum += amp * r * r;
                norm += amp;
                amp *= gain;
            }
            return sum / norm;
        }

        /// <summary>
        /// The feature point of lattice cell (<paramref name="cx"/>, <paramref name="cy"/>) of an <paramref name="n"/>-cell
        /// layer, in cell units (inside the cell when <paramref name="jitter"/> ≤ 1), and the cell's hash.
        /// </summary>
        public void Point(int cx, int cy, int n, uint salt, double jitter, out double px, out double py, out uint id)
        {
            id = CellHash(cx, cy, n, salt);
            px = cx + 0.5 + jitter * (Unit(id, 0) - 0.5);
            py = cy + 0.5 + jitter * (Unit(id, 1) - 0.5);
        }

        /// <summary>
        /// Cellular noise at (u, v) with <paramref name="n"/> cells across, feature points jittered by
        /// <paramref name="jitter"/> (0 = a square grid, 1 = anywhere in the cell). With <paramref name="edge"/>, also the
        /// distance to the nearest cell border (a second pass over 5 × 5 cells).
        /// </summary>
        public CellSample Cellular(double u, double v, int n, double jitter, bool edge, uint salt = 0)
        {
            double x = u * n, y = v * n;
            int cx = (int)Math.Floor(x), cy = (int)Math.Floor(y);
            var c = new CellSample { F1 = double.MaxValue, F2 = double.MaxValue, Edge = double.PositiveInfinity };
            double mx = 0, my = 0; // vector from the sample to the nearest point
            int nx = 0, ny = 0;
            for (int j = -1; j <= 1; j++)
                for (int i = -1; i <= 1; i++)
                {
                    Point(cx + i, cy + j, n, salt, jitter, out double px, out double py, out uint id);
                    double dx = px - x, dy = py - y, d2 = dx * dx + dy * dy;
                    if (d2 < c.F1)
                    {
                        c.F2 = c.F1;
                        c.Id2 = c.Id;
                        c.F1 = d2;
                        c.Id = id;
                        mx = dx;
                        my = dy;
                        nx = i;
                        ny = j;
                    }
                    else if (d2 < c.F2)
                    {
                        c.F2 = d2;
                        c.Id2 = id;
                    }
                }
            c.F1 = Math.Sqrt(c.F1);
            c.F2 = Math.Sqrt(c.F2);
            c.Dx = -mx;
            c.Dy = -my;
            if (!edge) return c;
            for (int j = ny - 2; j <= ny + 2; j++)
                for (int i = nx - 2; i <= nx + 2; i++)
                {
                    if (i == nx && j == ny) continue;
                    Point(cx + i, cy + j, n, salt, jitter, out double px, out double py, out _);
                    double rx = px - x, ry = py - y;
                    double ex = rx - mx, ey = ry - my, el = ex * ex + ey * ey;
                    if (el < 1e-12) continue;
                    // Distance from the sample to the bisector of the nearest point and this one.
                    double dist = ((mx + rx) * 0.5 * ex + (my + ry) * 0.5 * ey) / Math.Sqrt(el);
                    if (dist < c.Edge) c.Edge = dist;
                }
            return c;
        }
    }
}
