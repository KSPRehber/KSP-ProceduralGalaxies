// Cosmetic sky code, NOT seeded generation: Math.* is fine (docs/determinism.md applies to generated output only).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Imaging;
using ProceduralGalaxies.Core.Orbits;

namespace ProceduralGalaxies.Core.Sky
{
    /// <summary>Timings and counts of one bake.</summary>
    public sealed class FarSkyStats
    {
        internal FarSkyStats() { }

        public double ModelMs { get; internal set; }
        public double DiffuseMs { get; internal set; }
        public double PointsMs { get; internal set; }
        public double SplatMs { get; internal set; }
        public double ComposeMs { get; internal set; }

        /// <summary>Thread time summed over faces: composing and sRGB encoding, and BC1 encoding with mips.</summary>
        public double ComposeCpuMs { get; internal set; }
        public double EncodeCpuMs { get; internal set; }
        public double TotalMs { get; internal set; }

        /// <summary>Rays integrated for the diffuse light (cell corners of all faces).</summary>
        public int DiffuseRays { get; internal set; }

        /// <summary>Stars baked as points, and candidate positions tested to place them.</summary>
        public int Points { get; internal set; }
        public long PointCandidates { get; internal set; }

        /// <summary>Points brighter than the sprite limit (the visible stars past the resolve radius).</summary>
        public int VisiblePoints { get; internal set; }

        /// <summary>The point limit used (<see cref="FarSkySettings.PointLimitMagnitude"/>, or lower under the work cap).</summary>
        public double PointLimitMagnitude { get; internal set; }

        public int Clouds { get; internal set; }
    }

    /// <summary>
    /// The far tier as six BC1 cube faces. See <see cref="FarSkyBaker"/> for what they hold and
    /// <see cref="FarSkyFaces"/> for their order and orientation.
    /// </summary>
    public sealed class FarSkyBake
    {
        internal FarSkyBake(FarSkyKey key, int resolution, byte[][] faces, FarSkyStats stats)
        {
            Key = key;
            FaceResolution = resolution;
            Faces = faces;
            Stats = stats;
        }

        public FarSkyKey Key { get; }
        public int FaceResolution { get; }

        /// <summary>Mip levels per face (a full chain to 1 × 1).</summary>
        public int MipCount => Dxt.MipCount(FaceResolution, FaceResolution);

        /// <summary>
        /// Six BC1 mip chains indexed by <see cref="FarSkyFace"/> (+X, −X, +Y, −Y, +Z, −Z), each in
        /// <c>LoadRawTextureData</c> layout (level 0 first; blocks row by row from memory row 0, which is tc = −1).
        /// </summary>
        public IReadOnlyList<byte[]> Faces { get; }

        public FarSkyStats Stats { get; }
    }

    /// <summary>
    /// Bakes the far tier of the generated sky (docs/p5-plan.md decision 4; research 18 §5.3 items 2–5) on worker
    /// threads, with no Unity:
    /// <list type="number">
    /// <item><b>Diffuse light</b> (<see cref="FarSkyDiffuse"/>): starlight integrated along each line of sight from the
    /// resolve radius outward, with disc dust and the optional dark clouds, at the corners of a
    /// <see cref="FarSkySettings.DiffuseResolution"/> grid per face and upsampled bilinearly. Shared corners make the
    /// faces join without seams. Scaled by <see cref="FarSkySettings.DiffuseGain"/>.</item>
    /// <item><b>Points</b> (<see cref="FarSkyPoints"/>): statistical stars at full face resolution, each carrying the
    /// energy a drawn sprite of its magnitude shows (<see cref="SkyExposure.SpriteEnergy"/>) or, below the sprite
    /// limit, its linear <see cref="SkyExposure.PointEnergy"/>.</item>
    /// <item><b>Encoding:</b> linear sums, sRGB at the end (KSP renders in gamma space), optional ±½ LSB dither, then BC1
    /// with full mips through <see cref="Dxt"/>.</item>
    /// </list>
    /// Output is deterministic for a request on one runtime and independent of the thread count. Transient memory at the
    /// defaults (2048² faces, about 3 million points from home) is roughly 90 MB of points, 55 MB of texel deposits and
    /// 25 MB per face being encoded (RGBA, mips, BC1); lower <see cref="FarSkySettings.PointLimitMagnitude"/> or
    /// <see cref="FarSkySettings.MaxDegreeOfParallelism"/> to reduce it. The output is 2.8 MB per face. The RGBA and mips
    /// are <see cref="Buffers"/> scratch, and the points and deposits are kept in pieces of 1 MB or less (P4-1).
    /// </summary>
    public static class FarSkyBaker
    {
        /// <summary>Runs <see cref="Bake"/> on a thread-pool thread.</summary>
        public static Task<FarSkyBake> BakeAsync(FarSkyRequest request, CancellationToken cancellation = default) =>
            Task.Factory.StartNew(() => Bake(request, cancellation), cancellation, TaskCreationOptions.DenyChildAttach, TaskScheduler.Default);

        public static FarSkyBake Bake(FarSkyRequest request, CancellationToken cancellation = default)
        {
            var total = Stopwatch.StartNew();
            Prepared p = Prepare(request, cancellation);
            int n = request.Settings.FaceResolution;
            var sw = Stopwatch.StartNew();
            var faces = new byte[FarSkyFaces.Count][];
            long composeTicks = 0, encodeTicks = 0;
            Parallel.For(0, FarSkyFaces.Count, p.Options, f =>
            {
                // Scratch from Buffers (P4-1): a 2048² face is 16 MB, six per bake, once per system. Every byte is written
                // below (EncodeRow fills each row).
                byte[] rgba = Buffers.Bytes(n * n * 4);
                try
                {
                    var row = new float[n * 3];
                    var watch = Stopwatch.StartNew();
                    for (int j = 0; j < n; j++)
                    {
                        p.ComposeRow(f, j, row);
                        EncodeRow(row, rgba, f, j, n, request.Settings.Dither);
                    }
                    Interlocked.Add(ref composeTicks, watch.Elapsed.Ticks);
                    watch.Restart();
                    faces[f] = Dxt.EncodeWithMips(rgba, n, n, false);
                    Interlocked.Add(ref encodeTicks, watch.Elapsed.Ticks);
                }
                finally { Buffers.Return(rgba); }
            });
            p.Stats.ComposeMs = sw.Elapsed.TotalMilliseconds;
            p.Stats.ComposeCpuMs = composeTicks / (double)TimeSpan.TicksPerMillisecond;
            p.Stats.EncodeCpuMs = encodeTicks / (double)TimeSpan.TicksPerMillisecond;
            p.Stats.TotalMs = total.Elapsed.TotalMilliseconds;
            return new FarSkyBake(request.Key, n, faces, p.Stats);
        }

        /// <summary>The faces before encoding: linear RGB floats per texel (memory row order), for tests and previews.</summary>
        internal static float[][] RenderLinear(FarSkyRequest request, out FarSkyStats stats)
        {
            Prepared p = Prepare(request, CancellationToken.None);
            int n = request.Settings.FaceResolution;
            var faces = new float[FarSkyFaces.Count][];
            Parallel.For(0, FarSkyFaces.Count, p.Options, f =>
            {
                var img = new float[n * n * 3];
                var row = new float[n * 3];
                for (int j = 0; j < n; j++)
                {
                    p.ComposeRow(f, j, row);
                    Array.Copy(row, 0, img, j * n * 3, n * 3);
                }
                faces[f] = img;
            });
            stats = p.Stats;
            return faces;
        }

        /// <summary>The line integrator for a request at its configured point limit (tests and tools).</summary>
        internal static FarSkyDiffuse DiffuseFor(FarSkyRequest request, double stepFraction = 0.04)
        {
            FarSkyModel model = FarSkyModel.Get(request.Seed, request.Galaxy, request.Settings);
            return new FarSkyDiffuse(model, request.Viewer, request.ResolveRadiusLy, request.Settings.PointLimitMagnitude, request.Sprites,
                Clouds(request), stepFraction);
        }

        private static CloudScreens? Clouds(FarSkyRequest request)
        {
            if (request.Clouds == null) return null;
            var list = request.Clouds.CloudsNear(request.Viewer, request.Settings.CloudSearchRadiusLy);
            return list == null || list.Count == 0 ? null : new CloudScreens(list, request.Viewer, request.Galaxy);
        }

        private static Prepared Prepare(FarSkyRequest request, CancellationToken cancellation)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            FarSkySettings settings = request.Settings;
            var options = new ParallelOptions { MaxDegreeOfParallelism = settings.MaxDegreeOfParallelism, CancellationToken = cancellation };
            var stats = new FarSkyStats();
            var sw = Stopwatch.StartNew();
            FarSkyModel model = FarSkyModel.Get(request.Seed, request.Galaxy, settings);
            CloudScreens? clouds = Clouds(request);
            stats.Clouds = clouds?.Count ?? 0;
            double pointLimit = settings.IncludePoints ? FarSkyPoints.EffectiveLimit(request, model, options) : settings.PointLimitMagnitude;
            stats.PointLimitMagnitude = pointLimit;
            var integrator = new FarSkyDiffuse(model, request.Viewer, request.ResolveRadiusLy, pointLimit, request.Sprites, clouds);
            stats.ModelMs = sw.Elapsed.TotalMilliseconds;

            // Diffuse light at the cell corners of every face, as linear pixel values.
            sw.Restart();
            int d = settings.DiffuseResolution, nodes = d + 1;
            var diffuse = new float[FarSkyFaces.Count][];
            for (int f = 0; f < diffuse.Length; f++) diffuse[f] = new float[nodes * nodes * 3];
            if (settings.IncludeDiffuse)
            {
                double scale = SkyExposure.RadianceToPixel(1) * settings.DiffuseGain;
                SkyRotation inverse = request.Rotation.Inverse;
                Parallel.For(0, FarSkyFaces.Count * nodes, options, row =>
                {
                    int f = row / nodes, j = row % nodes;
                    float[] grid = diffuse[f];
                    double tc = -1 + 2.0 * j / d;
                    for (int i = 0; i < nodes; i++)
                    {
                        FarSkyFaces.Direction(f, -1 + 2.0 * i / d, tc, out double cx, out double cy, out double cz);
                        Double3 g = inverse.Apply(new Double3(cx, cz, cy).Normalized()); // un-swizzle, then R⁻¹
                        integrator.Radiance(g.X, g.Y, g.Z, out double r, out double gg, out double b);
                        int o = (j * nodes + i) * 3;
                        grid[o] = (float)(r * scale);
                        grid[o + 1] = (float)(gg * scale);
                        grid[o + 2] = (float)(b * scale);
                    }
                });
                stats.DiffuseRays = FarSkyFaces.Count * nodes * nodes;
            }
            stats.DiffuseMs = sw.Elapsed.TotalMilliseconds;

            sw.Restart();
            var deposits = new Deposits[FarSkyFaces.Count];
            long candidates = 0;
            List<List<FarSkyPoint>> points = settings.IncludePoints
                ? FarSkyPoints.Generate(request, model, integrator, pointLimit, options, out candidates)
                : new List<List<FarSkyPoint>>();
            stats.PointCandidates = candidates;
            int pointCount = 0, visible = 0;
            foreach (List<FarSkyPoint> chunk in points)
            {
                pointCount += chunk.Count;
                foreach (FarSkyPoint pt in chunk)
                    if (pt.Visible) visible++;
            }
            stats.Points = pointCount;
            stats.VisiblePoints = visible;
            stats.PointsMs = sw.Elapsed.TotalMilliseconds;
            sw.Restart();
            Parallel.For(0, FarSkyFaces.Count, options, f => deposits[f] = Deposits.Build(points, f, settings.FaceResolution));
            stats.SplatMs = sw.Elapsed.TotalMilliseconds;
            return new Prepared(settings, diffuse, deposits, options, stats);
        }

        /// <summary>
        /// Spreads a point's energy over texels of an <paramref name="n"/>-texel face, conserving it exactly (up to the
        /// face edge). A point that fits in one texel without exceeding full white goes into its texel, so faint stars
        /// stay sharp. Brighter ones cover a square the size of their sprite (at least the area that keeps a texel at or
        /// below 1), weighted by overlap.
        /// </summary>
        internal static void Splat<TSink>(in FarSkyPoint p, int n, ref TSink output) where TSink : struct, IDepositSink
        {
            double px = p.S * n, py = p.T * n;
            double sc = 2.0 * p.S - 1, tc = 2.0 * p.T - 1;
            double ratio = SkyExposure.ReferencePixelSolidAngle / FarSkyFaces.TexelSolidAngle(sc, tc, n); // texel value of unit energy
            double peak = Math.Max(p.R, Math.Max(p.G, p.B)) * ratio;
            if (peak <= 1)
            {
                int i = Math.Min(n - 1, Math.Max(0, (int)px)), j = Math.Min(n - 1, Math.Max(0, (int)py));
                output.Add(j * n + i, (float)(p.R * ratio), (float)(p.G * ratio), (float)(p.B * ratio));
                return;
            }
            double w = Math.Max(p.SizePx * Math.Sqrt(ratio), Math.Sqrt(peak)); // footprint width in texels
            double x0 = px - w / 2, x1 = px + w / 2, y0 = py - w / 2, y1 = py + w / 2, inv = ratio / (w * w);
            int ia = Math.Max(0, (int)Math.Floor(x0)), ib = Math.Min(n - 1, (int)Math.Ceiling(x1) - 1);
            int ja = Math.Max(0, (int)Math.Floor(y0)), jb = Math.Min(n - 1, (int)Math.Ceiling(y1) - 1);
            for (int j = ja; j <= jb; j++)
            {
                double oy = Math.Min(y1, j + 1) - Math.Max(y0, j);
                if (oy <= 0) continue;
                for (int i = ia; i <= ib; i++)
                {
                    double ox = Math.Min(x1, i + 1) - Math.Max(x0, i);
                    if (ox <= 0) continue;
                    double k = ox * oy * inv;
                    output.Add(j * n + i, (float)(p.R * k), (float)(p.G * k), (float)(p.B * k));
                }
            }
        }

        /// <summary>Where <see cref="Splat"/> puts a point's texel deposits (texel index and linear RGB), in order.</summary>
        internal interface IDepositSink
        {
            void Add(int texel, float r, float g, float b);
        }

        /// <summary>
        /// Point deposits of one face, grouped by row (order within a row is the points' order), kept in bands of
        /// <see cref="BandRows"/> rows.
        /// <para>Built in two passes over the points, counting each row's deposits and then writing them in place (P4-1):
        /// one growing buffer per face, sorted into a second pair of arrays, allocated and dropped about 150 MB per face
        /// for every system's sky. In KSP's conservative collector such large dropped arrays are often kept for good by
        /// stray words that happen to point into them, so the bands keep every array small (about 1 MB at most); the
        /// values and their order are the same.</para>
        /// </summary>
        private sealed class Deposits
        {
            /// <summary>Rows per band.</summary>
            public const int BandRows = 16;

            /// <summary>Row r's deposits are numbers RowStart[r] to RowStart[r + 1] - 1, counted over the whole face.</summary>
            public int[] RowStart = Array.Empty<int>();

            /// <summary>Per band: each deposit's column, and its linear RGB (three per deposit), from the band's first deposit.</summary>
            public int[][] Column = Array.Empty<int[]>();
            public float[][] Rgb = Array.Empty<float[]>();

            public static Deposits Build(List<List<FarSkyPoint>> points, int face, int n)
            {
                var d = new Deposits { RowStart = new int[n + 1] };
                var count = new RowCounter { Counts = d.RowStart, N = n };
                foreach (List<FarSkyPoint> chunk in points)
                    for (int k = 0; k < chunk.Count; k++)
                        if (chunk[k].Face == face) Splat(chunk[k], n, ref count);
                for (int r = 0; r < n; r++) d.RowStart[r + 1] += d.RowStart[r];
                int bands = (n + BandRows - 1) / BandRows;
                d.Column = new int[bands][];
                d.Rgb = new float[bands][];
                for (int b = 0; b < bands; b++)
                {
                    int size = d.RowStart[Math.Min(n, (b + 1) * BandRows)] - d.RowStart[b * BandRows];
                    d.Column[b] = new int[size];
                    d.Rgb[b] = new float[size * 3];
                }
                var write = new RowWriter { D = d, N = n, Fill = new int[n] };
                foreach (List<FarSkyPoint> chunk in points)
                    for (int k = 0; k < chunk.Count; k++)
                        if (chunk[k].Face == face) Splat(chunk[k], n, ref write);
                return d;
            }

            /// <summary>Pass 1: deposits per row, into RowStart[r + 1].</summary>
            private struct RowCounter : IDepositSink
            {
                public int[] Counts;
                public int N;

                public void Add(int texel, float r, float g, float b) => Counts[texel / N + 1]++;
            }

            /// <summary>Pass 2: each deposit at its row's next place, in the order they come (the points' order).</summary>
            private struct RowWriter : IDepositSink
            {
                public Deposits D;
                public int N;
                public int[] Fill;

                public void Add(int texel, float r, float g, float b)
                {
                    int row = texel / N, band = row / BandRows;
                    int o = D.RowStart[row] + Fill[row]++ - D.RowStart[band * BandRows];
                    D.Column[band][o] = texel - row * N;
                    float[] rgb = D.Rgb[band];
                    rgb[3 * o] = r;
                    rgb[3 * o + 1] = g;
                    rgb[3 * o + 2] = b;
                }
            }
        }

        private sealed class Prepared
        {
            private readonly float[][] _diffuse;
            private readonly Deposits[] _deposits;
            private readonly int _n, _d;
            private readonly int[] _col0;
            private readonly float[] _colT;

            public Prepared(FarSkySettings settings, float[][] diffuse, Deposits[] deposits, ParallelOptions options, FarSkyStats stats)
            {
                _diffuse = diffuse;
                _deposits = deposits;
                _n = settings.FaceResolution;
                _d = settings.DiffuseResolution;
                Options = options;
                Stats = stats;
                _col0 = new int[_n];
                _colT = new float[_n];
                for (int i = 0; i < _n; i++) Corner(i, out _col0[i], out _colT[i]);
            }

            public ParallelOptions Options { get; }
            public FarSkyStats Stats { get; }

            /// <summary>Texel i's position between cell corners: lower corner and weight of the upper one.</summary>
            private void Corner(int i, out int c0, out float t)
            {
                double u = (i + 0.5) * _d / _n;
                c0 = Math.Min(_d - 1, (int)u);
                t = (float)(u - c0);
            }

            /// <summary>One row of linear RGB: upsampled diffuse light plus the points on it.</summary>
            public void ComposeRow(int face, int j, float[] row)
            {
                float[] g = _diffuse[face];
                int nodes = _d + 1;
                Corner(j, out int r0, out float ty);
                int a = r0 * nodes * 3, b = a + nodes * 3;
                float sy = 1 - ty;
                for (int i = 0, o = 0; i < _n; i++, o += 3)
                {
                    int c = _col0[i] * 3, pa = a + c, pb = b + c;
                    float tx = _colT[i], sx = 1 - tx;
                    float w00 = sx * sy, w10 = tx * sy, w01 = sx * ty, w11 = tx * ty;
                    row[o] = g[pa] * w00 + g[pa + 3] * w10 + g[pb] * w01 + g[pb + 3] * w11;
                    row[o + 1] = g[pa + 1] * w00 + g[pa + 4] * w10 + g[pb + 1] * w01 + g[pb + 4] * w11;
                    row[o + 2] = g[pa + 2] * w00 + g[pa + 5] * w10 + g[pb + 2] * w01 + g[pb + 5] * w11;
                }
                Deposits dep = _deposits[face];
                int band = j / Deposits.BandRows, first = dep.RowStart[band * Deposits.BandRows];
                int[] column = dep.Column[band];
                float[] rgb = dep.Rgb[band];
                for (int k = dep.RowStart[j] - first, end = dep.RowStart[j + 1] - first; k < end; k++)
                {
                    int o = 3 * column[k];
                    row[o] += rgb[3 * k];
                    row[o + 1] += rgb[3 * k + 1];
                    row[o + 2] += rgb[3 * k + 2];
                }
            }
        }

        // ---- sRGB encoding ----

        private const int LutSize = 65536;

        /// <summary>sRGB-encoded value × 255 × 256 (8.8 fixed point) of linear i / 65535.</summary>
        private static readonly ushort[] SrgbLut = BuildLut();

        private static ushort[] BuildLut()
        {
            var t = new ushort[LutSize];
            for (int i = 0; i < LutSize; i++)
            {
                double c = (double)i / (LutSize - 1);
                double e = c <= 0.0031308 ? 12.92 * c : 1.055 * Math.Pow(c, 1 / 2.4) - 0.055;
                t[i] = (ushort)Math.Round(e * 255 * 256);
            }
            return t;
        }

        /// <summary>The sRGB 8.8 fixed-point value of a linear value (0 at or below 0, 255 × 256 at or above 1).</summary>
        private static int Srgb88(float linear)
        {
            if (!(linear > 0)) return 0;
            if (linear >= 1) return 255 * 256;
            return SrgbLut[(int)(linear * (LutSize - 1) + 0.5f)];
        }

        /// <summary>
        /// Encodes a row of linear RGB to sRGB bytes (alpha 255). With <paramref name="dither"/>, each channel gets a
        /// hash-based offset in [−½, ½) LSB before rounding.
        /// </summary>
        private static void EncodeRow(float[] row, byte[] rgba, int face, int j, int n, bool dither)
        {
            uint rowHash = (uint)j * 0x85EBCA77u ^ (uint)face * 0xC2B2AE3Du;
            for (int i = 0, o = j * n * 4, p = 0; i < n; i++, o += 4, p += 3)
            {
                int dr = 128, dg = 128, db = 128;
                if (dither)
                {
                    uint h = (uint)i * 0x9E3779B1u ^ rowHash;
                    h ^= h >> 15;
                    h *= 0x2C1B3C6Du;
                    h ^= h >> 12;
                    h *= 0x297A2D39u;
                    h ^= h >> 15;
                    dr = (int)(h & 255);
                    dg = (int)((h >> 8) & 255);
                    db = (int)((h >> 16) & 255);
                }
                // (v + ½ + d) with d in [−½, ½): q = (v88 + 256·(½ + d)) >> 8, never outside 0–255.
                rgba[o] = (byte)((Srgb88(row[p]) + dr) >> 8);
                rgba[o + 1] = (byte)((Srgb88(row[p + 1]) + dg) >> 8);
                rgba[o + 2] = (byte)((Srgb88(row[p + 2]) + db) >> 8);
                rgba[o + 3] = 255;
            }
        }
    }
}
