// The volumetric galaxy map (docs/deep-sky-plan.md step 5) is display data, not seeded generation, and stays out of the
// golden check. The bake still follows docs/determinism.md (DetMath, the image's own hash streams), so a seed gives the
// same layers on every runtime and at any thread count; the reference renderer is cosmetic maths (Math.* is fine there).
using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Sky;

namespace ProceduralGalaxies.Core.Map
{
    /// <summary>
    /// The galaxy as a volume for the galaxy map: two face-on layers and a vertical profile, ray-marched by the
    /// <c>ProceduralGalaxies/MapVolume</c> shader and by <see cref="GalaxyVolumeRenderer"/> (its CPU reference).
    /// <list type="bullet">
    /// <item><b>Disc layer</b> (<see cref="Disc"/>, 4 floats per texel): the image's disc light, density × hue, linear, in
    /// units of the centre's column density; its fourth value is the dust lanes' absorbed fraction <c>d</c>
    /// (<see cref="GalaxyImageBaker.LaneDepth"/> at most).</item>
    /// <item><b>Young layer</b> (<see cref="Young"/>): the young ridge and knots; its fourth value is the diffuse dust's
    /// V optical depth per light-year at z = 0 (<see cref="FarSkyModel.DustOpacity"/>), the same dust the sky uses.</item>
    /// </list>
    /// Light at height z is the column light spread vertically, so a face-on column gives back exactly the image's light:
    /// a share <c>f(R)</c> of it (<see cref="BulgeFraction"/>) as a round bulge, <c>e^(−(z/h_b)²) / (√π·h_b)</c>, the rest
    /// as the disc, <c>e^(−|z|/h) / 2h</c>. Young light and dust lie thinner. Lane dust per channel is the image's transmission
    /// <c>1 − k·d</c> (k = <see cref="LaneReddening"/>) turned into an optical depth and spread like the dust.
    /// </summary>
    public sealed class GalaxyVolumeData
    {
        /// <summary>Bumped whenever the bake changes, so cached layers are rebaked.</summary>
        public const int Version = 1;

        /// <summary>Lane absorption per channel, as the image applies it (red, green, blue).</summary>
        public static readonly float[] LaneReddening = { 0.8f, 0.9f, 1.0f };

        internal GalaxyVolumeData(ulong seed, int size, double halfWidthLy, float[] disc, float[] young, double discHeightLy,
            double youngHeightLy, double dustHeightLy, double bulgeRadiusLy, double bulgeHeightLy, double bulgeShare)
        {
            Seed = seed;
            Size = size;
            HalfWidthLy = halfWidthLy;
            Disc = disc;
            Young = young;
            DiscHeightLy = discHeightLy;
            YoungHeightLy = youngHeightLy;
            DustHeightLy = dustHeightLy;
            BulgeRadiusLy = bulgeRadiusLy;
            BulgeHeightLy = bulgeHeightLy;
            BulgeShare = bulgeShare;
        }

        public ulong Seed { get; }

        /// <summary>Texels per side (a power of two).</summary>
        public int Size { get; }

        /// <summary>Half the layers' width: the galaxy's radius. Texel (i, j) is centred on x = −h + (i + ½)·2h/size.</summary>
        public double HalfWidthLy { get; }

        /// <summary>Disc light RGB and the lane fraction d, row-major, 4 floats per texel.</summary>
        public float[] Disc { get; }

        /// <summary>Young light RGB and the diffuse dust per light-year at z = 0, row-major, 4 floats per texel.</summary>
        public float[] Young { get; }

        /// <summary>The disc's vertical scale height (the generator's).</summary>
        public double DiscHeightLy { get; }

        /// <summary>Young light's scale height (thin: young stars stay near the plane).</summary>
        public double YoungHeightLy { get; }

        /// <summary>Dust's scale height (the sky's).</summary>
        public double DustHeightLy { get; }

        /// <summary>The bulge's radius: its share of the light falls as a Gaussian in R over it (the image's gold core).</summary>
        public double BulgeRadiusLy { get; }

        /// <summary>The bulge's vertical half-width: its light falls as <c>e^(−(z/h_b)²)</c>.</summary>
        public double BulgeHeightLy { get; }

        /// <summary>The bulge's share of the light at the very centre.</summary>
        public double BulgeShare { get; }

        /// <summary>The bulge's share of the column light at radius <paramref name="rLy"/>: <c>s·e^(−(R/R_b)²)</c>.</summary>
        public double BulgeFraction(double rLy)
        {
            double q = rLy / BulgeRadiusLy;
            return BulgeShare * Math.Exp(-q * q);
        }

        /// <summary>The vertical profile of the old light at radius R and height z, per light-year (integrates to 1 over z).</summary>
        public double DiscProfile(double rLy, double zLy)
        {
            double f = BulgeFraction(rLy), az = Math.Abs(zLy), q = zLy / BulgeHeightLy;
            return (1 - f) * Math.Exp(-az / DiscHeightLy) / (2 * DiscHeightLy) + f * Math.Exp(-q * q) / (1.7724538509055159 * BulgeHeightLy);
        }

        /// <summary>Lowest and highest z worth marching: 8 disc scale heights or 3 bulge half-widths.</summary>
        public double SlabHalfHeightLy => Math.Max(8 * DiscHeightLy, 3 * BulgeHeightLy);

        /// <summary>The disc layer as IEEE half floats (for an RGBAHalf texture).</summary>
        public ushort[] DiscHalves() => HalfFloat.Pack(Disc);

        /// <summary>The young layer as IEEE half floats.</summary>
        public ushort[] YoungHalves() => HalfFloat.Pack(Young);

        /// <summary>
        /// A layer's full mip chain as half floats, level 0 first, each level a 2 × 2 box filter of the one above (4 values
        /// per texel). For <c>SetPixelData(level, mip)</c> on an RGBAHalf texture.
        /// </summary>
        public static ushort[][] HalfMips(float[] layer, int size)
        {
            if (layer == null) throw new ArgumentNullException(nameof(layer));
            if (layer.Length != 4 * size * size) throw new ArgumentException("Layer size does not match.", nameof(layer));
            int levels = 1;
            for (int n = size; n > 1; n >>= 1) levels++;
            var mips = new ushort[levels][];
            float[] src = layer;
            int s = size;
            for (int l = 0; l < levels; l++)
            {
                mips[l] = HalfFloat.Pack(src);
                if (s == 1) break;
                int m = s / 2;
                var dst = new float[4 * m * m];
                for (int y = 0; y < m; y++)
                    for (int x = 0; x < m; x++)
                        for (int c = 0; c < 4; c++)
                            dst[4 * (y * m + x) + c] = 0.25f * (src[4 * (2 * y * s + 2 * x) + c] + src[4 * (2 * y * s + 2 * x + 1) + c] +
                                                                src[4 * ((2 * y + 1) * s + 2 * x) + c] + src[4 * ((2 * y + 1) * s + 2 * x + 1) + c]);
                src = dst;
                s = m;
            }
            return mips;
        }

        /// <summary>Bilinear sample of a layer at galactocentric (x, y) (clamped to the edge; zero outside the disc's square).</summary>
        public void Sample(float[] layer, double x, double y, out double r, out double g, out double b, out double a)
        {
            double fx = (x + HalfWidthLy) / (2 * HalfWidthLy) * Size - 0.5;
            double fy = (y + HalfWidthLy) / (2 * HalfWidthLy) * Size - 0.5;
            r = g = b = a = 0;
            if (fx < -0.5 || fy < -0.5 || fx > Size - 0.5 || fy > Size - 0.5) return;
            fx = Math.Max(0, Math.Min(Size - 1.000001, fx));
            fy = Math.Max(0, Math.Min(Size - 1.000001, fy));
            int ix = (int)fx, iy = (int)fy;
            int ix1 = Math.Min(ix + 1, Size - 1), iy1 = Math.Min(iy + 1, Size - 1);
            double tx = fx - ix, ty = fy - iy;
            int p00 = 4 * (iy * Size + ix), p10 = 4 * (iy * Size + ix1), p01 = 4 * (iy1 * Size + ix), p11 = 4 * (iy1 * Size + ix1);
            double w00 = (1 - tx) * (1 - ty), w10 = tx * (1 - ty), w01 = (1 - tx) * ty, w11 = tx * ty;
            r = layer[p00] * w00 + layer[p10] * w10 + layer[p01] * w01 + layer[p11] * w11;
            g = layer[p00 + 1] * w00 + layer[p10 + 1] * w10 + layer[p01 + 1] * w01 + layer[p11 + 1] * w11;
            b = layer[p00 + 2] * w00 + layer[p10 + 2] * w10 + layer[p01 + 2] * w01 + layer[p11 + 2] * w11;
            a = layer[p00 + 3] * w00 + layer[p10 + 3] * w10 + layer[p01 + 3] * w01 + layer[p11 + 3] * w11;
        }
    }

    /// <summary>Bakes <see cref="GalaxyVolumeData"/> from the galaxy image's look and the sky's dust. Pure; run it on a worker.</summary>
    public static class GalaxyVolumeBaker
    {
        /// <summary>Young light's scale height as a fraction of the disc's.</summary>
        public const double YoungHeightFraction = 0.3;

        /// <summary>The bulge's radius over the generator's bulge radius (the image's gold core uses 1.3).</summary>
        public const double BulgeRadiusFactor = 1.3;

        /// <summary>The bulge's vertical half-width over its radius (slightly flattened).</summary>
        public const double BulgeFlattening = 0.6;

        /// <summary>The bulge's share of the light at the centre.</summary>
        public const double BulgeShare = 0.85;

        private const int RowsPerBlock = 8;

        public static Task<GalaxyVolumeData> BakeAsync(ulong seed, GalaxyParameters parameters, int size = 1024, CancellationToken cancellation = default) =>
            Task.Factory.StartNew(() => Bake(seed, parameters, size, -1, cancellation), cancellation, TaskCreationOptions.DenyChildAttach, TaskScheduler.Default);

        /// <summary>Bakes <paramref name="size"/>² texels (a power of two up to <see cref="GalaxyImageBaker.MaxSize"/>).</summary>
        public static GalaxyVolumeData Bake(ulong seed, GalaxyParameters parameters, int size = 1024, int maxDegreeOfParallelism = -1,
            CancellationToken cancellation = default)
        {
            if (parameters == null) throw new ArgumentNullException(nameof(parameters));
            if (size < 8 || size > GalaxyImageBaker.MaxSize || (size & (size - 1)) != 0) throw new ArgumentOutOfRangeException(nameof(size));
            if (maxDegreeOfParallelism == 0 || maxDegreeOfParallelism < -1) throw new ArgumentOutOfRangeException(nameof(maxDegreeOfParallelism));
            cancellation.ThrowIfCancellationRequested();

            var look = new GalaxyLook(seed, parameters);
            double half = parameters.MaxRadiusLy;
            KnotBins knots = look.BinKnots(size, half);
            var disc = new float[4 * size * size];
            var young = new float[4 * size * size];
            FarSkySettings sky = FarSkySettings.Default;
            FarSkyModel dust = FarSkyModel.Get(seed, parameters, sky);
            double texel = 2 * half / size;

            int blocks = (size + RowsPerBlock - 1) / RowsPerBlock;
            Action<int> block = b =>
            {
                int row0 = b * RowsPerBlock, row1 = Math.Min(size, (b + 1) * RowsPerBlock);
                look.LayerRows(row0, row1, size, half, knots, disc, young);
                for (int row = row0; row < row1; row++)
                {
                    double y = -half + (row + 0.5) * texel;
                    for (int col = 0; col < size; col++)
                    {
                        double x = -half + (col + 0.5) * texel;
                        young[4 * (row * size + col) + 3] = (float)dust.DustOpacity(x, y, 0);
                    }
                }
            };
            if (maxDegreeOfParallelism == 1)
            {
                for (int b = 0; b < blocks; b++)
                {
                    cancellation.ThrowIfCancellationRequested();
                    block(b);
                }
            }
            else
            {
                var options = new ParallelOptions { MaxDegreeOfParallelism = maxDegreeOfParallelism, CancellationToken = cancellation };
                Parallel.For(0, blocks, options, block);
            }
            cancellation.ThrowIfCancellationRequested();

            double h = parameters.DiscScaleHeightLy;
            double rb = BulgeRadiusFactor * parameters.BulgeRadiusLy;
            return new GalaxyVolumeData(seed, size, half, disc, young, h, h * YoungHeightFraction, dust.DustScaleHeightLy,
                rb, rb * BulgeFlattening, BulgeShare);
        }
    }

    /// <summary>A small tileable 3D value noise (0–255 bytes) that breaks up the dust in depth. Deterministic; cosmetic.</summary>
    public static class GalaxyVolumeNoise
    {
        private const ulong Stream = 0x4D41_5056_4F4C_0001UL; // "MAPVOL"

        /// <summary>
        /// <paramref name="size"/>³ bytes, x fastest, tiling in all three axes: two octaves of value noise on lattices of
        /// 4 and 8 cells per tile, smoothstep-interpolated, mean about 128.
        /// </summary>
        public static byte[] Bake(ulong seed, int size = 32)
        {
            if (size < 8 || size > 128 || (size & (size - 1)) != 0) throw new ArgumentOutOfRangeException(nameof(size));
            var bytes = new byte[size * size * size];
            int[] lattices = { 4, 8 };
            double[] weights = { 0.65, 0.35 };
            var values = new double[lattices.Length][];
            for (int o = 0; o < lattices.Length; o++)
            {
                int n = lattices[o];
                values[o] = new double[n * n * n];
                for (int i = 0; i < values[o].Length; i++)
                    values[o][i] = AddressHash.High32(AddressHash.Of(seed, Stream, (ulong)o, (ulong)i)) / 4294967296.0;
            }
            for (int z = 0; z < size; z++)
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                    {
                        double v = 0;
                        for (int o = 0; o < lattices.Length; o++)
                            v += weights[o] * Lattice(values[o], lattices[o], (x + 0.5) / size, (y + 0.5) / size, (z + 0.5) / size);
                        int b = (int)Math.Round(v * 255);
                        bytes[(z * size + y) * size + x] = (byte)(b < 0 ? 0 : b > 255 ? 255 : b);
                    }
            return bytes;
        }

        private static double Lattice(double[] v, int n, double u, double w, double s)
        {
            double fx = u * n, fy = w * n, fz = s * n;
            int x0 = (int)Math.Floor(fx), y0 = (int)Math.Floor(fy), z0 = (int)Math.Floor(fz);
            double tx = Smooth(fx - x0), ty = Smooth(fy - y0), tz = Smooth(fz - z0);
            double c = 0;
            for (int dz = 0; dz < 2; dz++)
                for (int dy = 0; dy < 2; dy++)
                    for (int dx = 0; dx < 2; dx++)
                    {
                        int xi = (x0 + dx) % n, yi = (y0 + dy) % n, zi = (z0 + dz) % n;
                        double wgt = (dx == 0 ? 1 - tx : tx) * (dy == 0 ? 1 - ty : ty) * (dz == 0 ? 1 - tz : tz);
                        c += wgt * v[(zi * n + yi) * n + xi];
                    }
            return c;
        }

        private static double Smooth(double t) => t * t * (3 - 2 * t);
    }

    /// <summary>
    /// Settings of the volume march, shared by the shader and the CPU reference. Cosmetic; the defaults are a first look for
    /// the owner's review.
    /// </summary>
    public sealed class GalaxyVolumeLook
    {
        public static GalaxyVolumeLook Default { get; } = new GalaxyVolumeLook();

        public GalaxyVolumeLook(int steps = 64, double laneDust = 1.0, double diffuseDust = 0.5, double noiseAmount = 0.35,
            double noiseScaleLy = 4000)
        {
            if (steps < 4 || steps > 512) throw new ArgumentOutOfRangeException(nameof(steps));
            if (!(laneDust >= 0) || !(diffuseDust >= 0) || !(noiseAmount >= 0 && noiseAmount <= 1) || !(noiseScaleLy > 0))
                throw new ArgumentOutOfRangeException(nameof(laneDust));
            Steps = steps;
            LaneDust = laneDust;
            DiffuseDust = diffuseDust;
            NoiseAmount = noiseAmount;
            NoiseScaleLy = noiseScaleLy;
        }

        /// <summary>March steps per ray through the slab.</summary>
        public int Steps { get; }

        /// <summary>Strength of the arms' dust lanes (1 = the image's face-on absorption).</summary>
        public double LaneDust { get; }

        /// <summary>Strength of the sky's diffuse dust (1 = the sky's; it makes the dark band seen edge-on).</summary>
        public double DiffuseDust { get; }

        /// <summary>How much the 3D noise varies the dust (0 = none, 1 = from 0 to twice).</summary>
        public double NoiseAmount { get; }

        /// <summary>The 3D noise tile's size, light-years.</summary>
        public double NoiseScaleLy { get; }
    }

    /// <summary>
    /// The CPU reference of the <c>MapVolume</c> shader: the same march and tone map in double precision, slow, for tests
    /// and offline pictures. The shader must match it (same image on screen, up to its half-resolution and dither).
    /// </summary>
    public static class GalaxyVolumeRenderer
    {
        /// <summary>
        /// Linear light along a ray from galactocentric <paramref name="ox"/>, <paramref name="oy"/>, <paramref name="oz"/>
        /// in unit direction (<paramref name="dx"/>, <paramref name="dy"/>, <paramref name="dz"/>), starting
        /// <paramref name="nearLy"/> out. <paramref name="noise"/> (size³ bytes) may be null. No hole.
        /// </summary>
        public static void Trace(GalaxyVolumeData v, GalaxyVolumeLook look, byte[]? noise, int noiseSize, double ox, double oy, double oz,
            double dx, double dy, double dz, double nearLy, double jitter, out double r, out double g, out double b) =>
            Trace(v, look, noise, noiseSize, ox, oy, oz, dx, dy, dz, nearLy, jitter, (0, 0, 0, 0), out r, out g, out b);

        /// <summary>
        /// As the other overload, with a hole: inside the sphere at galactocentric <paramref name="hole"/> (radius
        /// <c>hole.r</c>; 0 for none) the light fades out over its outer 30 %, since the map's own stars and stand-ins draw that
        /// region. Dust stays, so near dust still dims the far light.
        /// </summary>
        public static void Trace(GalaxyVolumeData v, GalaxyVolumeLook look, byte[]? noise, int noiseSize, double ox, double oy, double oz,
            double dx, double dy, double dz, double nearLy, double jitter, (double x, double y, double z, double r) hole,
            out double r, out double g, out double b)
        {
            r = g = b = 0;
            if (!Segment(v, ox, oy, oz, dx, dy, dz, nearLy, out double t0, out double t1)) return;
            int n = look.Steps;
            double dt = (t1 - t0) / n;
            double tr = 1, tg = 1, tb = 1;
            float[] k = GalaxyVolumeData.LaneReddening;
            for (int i = 0; i < n; i++)
            {
                double t = t0 + (i + jitter) * dt;
                double x = ox + dx * t, y = oy + dy * t, z = oz + dz * t;
                double az = Math.Abs(z), rr = Math.Sqrt(x * x + y * y);
                v.Sample(v.Disc, x, y, out double lr, out double lg, out double lb, out double lane);
                v.Sample(v.Young, x, y, out double yr, out double yg, out double yb, out double kappa0);
                double hy = v.YoungHeightLy, hd = v.DustHeightLy;
                double ez = v.DiscProfile(rr, z), ey = Math.Exp(-az / hy) / (2 * hy), ed = Math.Exp(-az / hd);
                double keep = HoleWeight(x - hole.x, y - hole.y, z - hole.z, hole.r);
                double jr = (lr * ez + yr * ey) * keep, jg = (lg * ez + yg * ey) * keep, jb = (lb * ez + yb * ey) * keep;
                double nf = 1;
                if (noise != null && look.NoiseAmount > 0)
                    nf = 1 + look.NoiseAmount * (2 * Noise(noise, noiseSize, x / look.NoiseScaleLy, y / look.NoiseScaleLy, z / look.NoiseScaleLy) - 1);
                double diffuse = kappa0 * ed * look.DiffuseDust;
                double laneR = LaneKappa(lane, k[0], hd) * ed * look.LaneDust, laneG = LaneKappa(lane, k[1], hd) * ed * look.LaneDust,
                    laneB = LaneKappa(lane, k[2], hd) * ed * look.LaneDust;
                double kr = (diffuse * k[0] + laneR) * nf, kg = (diffuse * k[1] + laneG) * nf, kb = (diffuse * k[2] + laneB) * nf;
                Step(ref r, ref tr, jr, kr, dt);
                Step(ref g, ref tg, jg, kg, dt);
                Step(ref b, ref tb, jb, kb, dt);
            }
        }

        /// <summary>0 inside 70 % of the hole's radius, 1 outside it, smoothstep between (1 everywhere for radius 0).</summary>
        public static double HoleWeight(double dx, double dy, double dz, double radius)
        {
            if (!(radius > 0)) return 1;
            double d = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            double t = (d - 0.7 * radius) / (0.3 * radius);
            if (t <= 0) return 0;
            if (t >= 1) return 1;
            return t * t * (3 - 2 * t);
        }

        /// <summary>Lane optical depth per light-year at z = 0 for a lane fraction d and channel factor k: the column τ = −ln(1 − k·d) over 2·h_d.</summary>
        public static double LaneKappa(double d, double k, double dustHeightLy)
        {
            double t = 1 - k * d;
            if (!(t > 1e-4)) t = 1e-4;
            return -Math.Log(t) / (2 * dustHeightLy);
        }

        private static void Step(ref double light, ref double transmission, double emission, double kappa, double dt)
        {
            double tau = kappa * dt;
            double absorbed = tau > 1e-6 ? (1 - Math.Exp(-tau)) / kappa : dt;
            light += transmission * emission * absorbed;
            transmission *= Math.Exp(-tau);
        }

        /// <summary>The part of a ray inside the slab |z| ≤ 8 bulge heights and the cylinder R ≤ the galaxy's radius, beyond <paramref name="nearLy"/>.</summary>
        public static bool Segment(GalaxyVolumeData v, double ox, double oy, double oz, double dx, double dy, double dz, double nearLy,
            out double t0, out double t1)
        {
            t0 = Math.Max(0, nearLy);
            t1 = double.PositiveInfinity;
            double zMax = v.SlabHalfHeightLy;
            if (Math.Abs(dz) < 1e-12)
            {
                if (Math.Abs(oz) > zMax) return false;
            }
            else
            {
                double ta = (-zMax - oz) / dz, tb = (zMax - oz) / dz;
                t0 = Math.Max(t0, Math.Min(ta, tb));
                t1 = Math.Min(t1, Math.Max(ta, tb));
            }
            double rMax = v.HalfWidthLy;
            double a = dx * dx + dy * dy, bq = 2 * (ox * dx + oy * dy), c = ox * ox + oy * oy - rMax * rMax;
            if (a < 1e-18)
            {
                if (c > 0) return false;
            }
            else
            {
                double disc = bq * bq - 4 * a * c;
                if (disc <= 0) return false;
                double s = Math.Sqrt(disc);
                t0 = Math.Max(t0, (-bq - s) / (2 * a));
                t1 = Math.Min(t1, (-bq + s) / (2 * a));
            }
            return t1 > t0;
        }

        private static double Noise(byte[] noise, int n, double u, double w, double s)
        {
            double fx = (u - Math.Floor(u)) * n - 0.5, fy = (w - Math.Floor(w)) * n - 0.5, fz = (s - Math.Floor(s)) * n - 0.5;
            int x0 = (int)Math.Floor(fx), y0 = (int)Math.Floor(fy), z0 = (int)Math.Floor(fz);
            double tx = fx - x0, ty = fy - y0, tz = fz - z0;
            double c = 0;
            for (int dz = 0; dz < 2; dz++)
                for (int dy = 0; dy < 2; dy++)
                    for (int dx = 0; dx < 2; dx++)
                    {
                        int xi = ((x0 + dx) % n + n) % n, yi = ((y0 + dy) % n + n) % n, zi = ((z0 + dz) % n + n) % n;
                        double wgt = (dx == 0 ? 1 - tx : tx) * (dy == 0 ? 1 - ty : ty) * (dz == 0 ? 1 - tz : tz);
                        c += wgt * noise[(zi * n + yi) * n + xi] / 255.0;
                    }
            return c;
        }

        /// <summary>
        /// The image's tone map applied to linear light (units of the centre's column density): asinh stretch, shoulder,
        /// saturation, mean-channel scaling and white spill, as <see cref="GalaxyImageBaker"/> does per texel. sRGB 0–1.
        /// </summary>
        public static void ToneMap(double r, double g, double b, out double er, out double eg, out double eb)
        {
            er = eg = eb = 0;
            double max = Math.Max(r, Math.Max(g, b));
            if (!(max > 0)) return;
            double beta = GalaxyImageBaker.StretchSoftening;
            double v = Asinh(max / beta) / Asinh(GalaxyImageBaker.StretchSaturation / beta);
            double knee = GalaxyImageBaker.ShoulderKnee, white = 0;
            if (v > knee)
            {
                double t = (v - knee) / (1 - knee);
                white = 0.85 * t * t / (1 + t * t);
                v = knee + (1 - knee) * Math.Tanh(t);
            }
            double sat = GalaxyImageBaker.ColourSaturation;
            er = Saturate(Encode(r / max), sat);
            eg = Saturate(Encode(g / max), sat);
            eb = Saturate(Encode(b / max), sat);
            double sum = er + eg + eb;
            if (!(sum > 0)) { er = eg = eb = 0; return; }
            double scale = v * 3 / sum;
            er *= scale;
            eg *= scale;
            eb *= scale;
            double top = Math.Max(er, Math.Max(eg, eb));
            if (top > 1)
            {
                double spill = 1 - 1 / top;
                er = er / top + (1 - er / top) * spill;
                eg = eg / top + (1 - eg / top) * spill;
                eb = eb / top + (1 - eb / top) * spill;
            }
            er += (1 - er) * white;
            eg += (1 - eg) * white;
            eb += (1 - eb) * white;
        }

        private static double Saturate(double e, double gain)
        {
            double s = 1 - gain * (1 - e);
            return s < 0 ? 0 : s;
        }

        /// <summary>Linear 0–1 to sRGB 0–1.</summary>
        public static double Encode(double x)
        {
            if (!(x > 0)) return 0;
            if (x >= 1) return 1;
            return x <= 0.0031308 ? 12.92 * x : 1.055 * Math.Pow(x, 1 / 2.4) - 0.055;
        }

        private static double Asinh(double x) => Math.Log(x + Math.Sqrt(x * x + 1));

        /// <summary>
        /// Renders a picture (RGB bytes, rows top to bottom) as the map camera would see it: eye galactocentric, axes as in
        /// <see cref="MapCameraSnapshot"/> (right, up, forward), tangents of the half field of view.
        /// </summary>
        public static byte[] Render(GalaxyVolumeData v, GalaxyVolumeLook look, byte[]? noise, int noiseSize, (double x, double y, double z) eye,
            (double x, double y, double z) right, (double x, double y, double z) up, (double x, double y, double z) forward,
            double tanHalfH, double tanHalfV, int width, int height, double nearLy, int maxDegreeOfParallelism = -1) =>
            Render(v, look, noise, noiseSize, eye, right, up, forward, tanHalfH, tanHalfV, width, height, nearLy, (0, 0, 0, 0), maxDegreeOfParallelism);

        /// <summary><see cref="Render(GalaxyVolumeData, GalaxyVolumeLook, byte[], int, ValueTuple{double, double, double}, ValueTuple{double, double, double}, ValueTuple{double, double, double}, ValueTuple{double, double, double}, double, double, int, int, double, int)"/> with a hole (galactocentric centre and radius).</summary>
        public static byte[] Render(GalaxyVolumeData v, GalaxyVolumeLook look, byte[]? noise, int noiseSize, (double x, double y, double z) eye,
            (double x, double y, double z) right, (double x, double y, double z) up, (double x, double y, double z) forward,
            double tanHalfH, double tanHalfV, int width, int height, double nearLy, (double x, double y, double z, double r) hole,
            int maxDegreeOfParallelism = -1, double exposure = 1)
        {
            var rgb = new byte[3 * width * height];
            var options = new ParallelOptions { MaxDegreeOfParallelism = maxDegreeOfParallelism };
            Parallel.For(0, height, options, row =>
            {
                double ny = 1 - 2 * (row + 0.5) / height;
                for (int col = 0; col < width; col++)
                {
                    double nx = 2 * (col + 0.5) / width - 1;
                    double dx = forward.x + nx * tanHalfH * right.x + ny * tanHalfV * up.x;
                    double dy = forward.y + nx * tanHalfH * right.y + ny * tanHalfV * up.y;
                    double dz = forward.z + nx * tanHalfH * right.z + ny * tanHalfV * up.z;
                    double len = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                    Trace(v, look, noise, noiseSize, eye.x, eye.y, eye.z, dx / len, dy / len, dz / len, nearLy, 0.5, hole,
                        out double r, out double g, out double b);
                    ToneMap(r * exposure, g * exposure, b * exposure, out double er, out double eg, out double eb);
                    int o = 3 * (row * width + col);
                    rgb[o] = (byte)Math.Round(Math.Max(0, Math.Min(1, er)) * 255);
                    rgb[o + 1] = (byte)Math.Round(Math.Max(0, Math.Min(1, eg)) * 255);
                    rgb[o + 2] = (byte)Math.Round(Math.Max(0, Math.Min(1, eb)) * 255);
                }
            });
            return rgb;
        }
    }

    /// <summary>IEEE 754 half floats (round to nearest even), for RGBAHalf textures. Core has no System.Half on net48.</summary>
    public static class HalfFloat
    {
        [StructLayout(LayoutKind.Explicit)]
        private struct Bits
        {
            [FieldOffset(0)] public float F;
            [FieldOffset(0)] public uint U;
        }

        public static ushort[] Pack(float[] values)
        {
            var h = new ushort[values.Length];
            for (int i = 0; i < values.Length; i++) h[i] = FromFloat(values[i]);
            return h;
        }

        public static ushort FromFloat(float f)
        {
            uint x = new Bits { F = f }.U;
            uint sign = (x >> 16) & 0x8000;
            int exp = (int)((x >> 23) & 0xFF) - 127 + 15;
            uint mant = x & 0x7FFFFF;
            if (((x >> 23) & 0xFF) == 0xFF) return (ushort)(sign | 0x7C00 | (mant != 0 ? 0x200u : 0)); // inf, NaN
            if (exp >= 31) return (ushort)(sign | 0x7C00); // overflow: infinity
            if (exp <= 0)
            {
                if (exp < -10) return (ushort)sign; // underflow: zero
                mant |= 0x800000;
                int shift = 14 - exp;
                uint halfMant = mant >> shift;
                uint rem = mant & ((1u << shift) - 1), mid = 1u << (shift - 1);
                if (rem > mid || (rem == mid && (halfMant & 1) != 0)) halfMant++;
                return (ushort)(sign | halfMant);
            }
            uint hm = mant >> 13, r = mant & 0x1FFF;
            uint result = sign | ((uint)exp << 10) | hm;
            if (r > 0x1000 || (r == 0x1000 && (hm & 1) != 0)) result++; // may carry into the exponent: correct
            return (ushort)result;
        }

        public static float ToFloat(ushort h)
        {
            uint sign = (uint)(h & 0x8000) << 16;
            int exp = (h >> 10) & 0x1F;
            uint mant = (uint)(h & 0x3FF);
            uint bits;
            if (exp == 0)
            {
                if (mant == 0) bits = sign;
                else
                {
                    int e = -1;
                    do { e++; mant <<= 1; } while ((mant & 0x400) == 0);
                    bits = sign | (uint)(127 - 15 - e) << 23 | (mant & 0x3FF) << 13;
                }
            }
            else if (exp == 31) bits = sign | 0x7F800000 | mant << 13;
            else bits = sign | (uint)(exp - 15 + 127) << 23 | mant << 13;
            return new Bits { U = bits }.F;
        }
    }
}
