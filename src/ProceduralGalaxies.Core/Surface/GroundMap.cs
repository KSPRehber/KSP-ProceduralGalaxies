using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Imaging;
using ProceduralGalaxies.Core.Surface.Hooks;

namespace ProceduralGalaxies.Core.Surface
{
    /// <summary>
    /// The ground map's sizes (texture plan step 2, docs/texture-plan.md §3.4): <see cref="Levels"/> nested windows of
    /// <see cref="Size"/> × <see cref="Size"/> texels around the active vessel, <see cref="TexelM"/> metres at level 0 (at a
    /// cube face's centre) and twice as large per level. Taste and budget; the plugin may pick others per machine.
    /// </summary>
    public sealed class GroundMapSettings
    {
        public GroundMapSettings(int size = 512, double texelM = 8, int levels = 8, int supersampleFromLevel = 2)
        {
            if (size < 64 || size % 64 != 0) throw new ArgumentOutOfRangeException(nameof(size), "A multiple of 64 from 64 up.");
            if (!(texelM > 0)) throw new ArgumentOutOfRangeException(nameof(texelM));
            if (levels < 1 || levels > 16) throw new ArgumentOutOfRangeException(nameof(levels));
            Size = size;
            TexelM = texelM;
            Levels = levels;
            SupersampleFromLevel = supersampleFromLevel;
        }

        /// <summary>Texels along a window's side.</summary>
        public int Size { get; }
        /// <summary>Texel size of level 0 at a face's centre, metres.</summary>
        public double TexelM { get; }
        /// <summary>Number of levels; level k has texels of TexelM × 2^k.</summary>
        public int Levels { get; }
        /// <summary>
        /// From this level on, each texel is the mean of 2 × 2 samples (a box filter), so features narrower than a texel
        /// average out instead of aliasing; finer levels take one sample at the texel centre. Costs 4 × the samples there.
        /// </summary>
        public int SupersampleFromLevel { get; }
        /// <summary>Texels the windows move by: a sixteenth of a window, a whole number of 4 × 4 blocks.</summary>
        public int Stride => Size / 16;
    }

    /// <summary>A block of texels of one level of one face, in that level's global lattice (indices may be negative).</summary>
    public readonly struct GroundMapRect : IEquatable<GroundMapRect>
    {
        public GroundMapRect(int face, int level, int i0, int j0, int width, int height)
        {
            Face = face;
            Level = level;
            I0 = i0;
            J0 = j0;
            Width = width;
            Height = height;
        }

        public readonly int Face, Level, I0, J0, Width, Height;

        public int Texels => Width * Height;

        public bool Equals(GroundMapRect o) => Face == o.Face && Level == o.Level && I0 == o.I0 && J0 == o.J0 && Width == o.Width && Height == o.Height;

        public override bool Equals(object? obj) => obj is GroundMapRect r && Equals(r);

        public override int GetHashCode() => ((((Face * 31 + Level) * 31 + I0) * 31 + J0) * 31 + Width) * 31 + Height;

        public override string ToString() => $"face {Face} level {Level} [{I0}, {I0 + Width}) x [{J0}, {J0 + Height})";
    }

    /// <summary>
    /// One baked block (<see cref="GroundMap.Bake(TerrainField, GroundMapSettings, GroundMapRect)"/>): per texel, row 0
    /// first (j = J0), RGBA bytes ready for the textures. <see cref="ColourStrata"/>: the surface colour (as the vertex colour) and in alpha the strata height over
    /// <see cref="StrataScaleM"/>. <see cref="Normal"/>: the ground's normal in the face's local frame, x in alpha and y in
    /// green (DXT5nm, as the ground families). <see cref="Weights"/>: rock, fines, crust, frost. <see cref="Heights"/>: the
    /// texel heights in metres (tests and previews).
    /// </summary>
    public sealed class GroundMapTile
    {
        internal GroundMapTile(GroundMapRect rect, float strataScaleM)
        {
            Rect = rect;
            StrataScaleM = strataScaleM;
            int n = rect.Texels;
            ColourStrata = new byte[n * 4];
            Normal = new byte[n * 4];
            Weights = new byte[n * 4];
            Heights = new float[n];
        }

        /// <summary>The block these arrays hold now (a tile is reused for blocks of as many texels).</summary>
        public GroundMapRect Rect { get; internal set; }
        /// <summary>Metres of strata height that alpha 255 stands for (the body's <see cref="TerrainField.StrataTopM"/>, at least 1).</summary>
        public float StrataScaleM { get; internal set; }
        public byte[] ColourStrata { get; }
        public byte[] Normal { get; }
        public byte[] Weights { get; }
        public float[] Heights { get; }
        /// <summary>Field samples the bake took (colour samples and border heights).</summary>
        public int Samples { get; internal set; }

        /// <summary>The three textures' blocks (BC3, one level each), for a tile whose sides are multiples of 4.</summary>
        public byte[] EncodeColourStrata() => Dxt.EncodeLevel0(ColourStrata, Rect.Width, Rect.Height, true);

        public byte[] EncodeNormal() => Dxt.EncodeLevel0(Normal, Rect.Width, Rect.Height, true);

        public byte[] EncodeWeights() => Dxt.EncodeLevel0(Weights, Rect.Width, Rect.Height, true);

        /// <summary>The three textures' blocks into caller arrays of <see cref="Dxt.Level0Size"/> bytes (no allocation).</summary>
        public void Encode(byte[] colourStrata, byte[] normal, byte[] weights)
        {
            Dxt.EncodeLevel0(ColourStrata, Rect.Width, Rect.Height, true, colourStrata);
            Dxt.EncodeLevel0(Normal, Rect.Width, Rect.Height, true, normal);
            Dxt.EncodeLevel0(Weights, Rect.Width, Rect.Height, true, weights);
        }
    }

    /// <summary>
    /// The ground map (texture plan step 2, docs/texture-plan.md §3.4 and §4): colour, normal and material weights baked
    /// from a body's <see cref="TerrainField"/> on a worker, into nested windows around the active vessel that the ground
    /// shader samples per pixel. Texels sit on a fixed lattice per cube face (a gnomonic projection, the one PQS uses), so a
    /// texel is a pure function of (field, face, level, i, j): moving a window bakes only the texels it gains and never
    /// changes one it keeps, and any block of texels equals the same texels of a larger block.
    /// <para>Cosmetic: nothing here feeds heights, colours, biomes or physics, so it is versioned by <see cref="Version"/>
    /// and not part of the golden file. Pure and allocation-light per texel: runs on worker threads.</para>
    /// </summary>
    public static class GroundMap
    {
        /// <summary>Bump when a baked texel changes for the same field.</summary>
        public const int Version = 1;

        public const int FaceCount = 6;

        // Face bases: normal N, axes U and V with U × V = N (right-handed), faces +X, −X, +Y, −Y, +Z, −Z.
        private static readonly double[,] Bases =
        {
            { 1, 0, 0, 0, 0, -1, 0, 1, 0 },
            { -1, 0, 0, 0, 0, 1, 0, 1, 0 },
            { 0, 1, 0, 1, 0, 0, 0, 0, -1 },
            { 0, -1, 0, 1, 0, 0, 0, 0, 1 },
            { 0, 0, 1, 1, 0, 0, 0, 1, 0 },
            { 0, 0, -1, -1, 0, 0, 0, 1, 0 },
        };

        /// <summary>Face <paramref name="face"/>'s normal and axes (the shader gets the same three vectors).</summary>
        public static void Basis(int face, out double nx, out double ny, out double nz, out double ux, out double uy, out double uz,
            out double vx, out double vy, out double vz)
        {
            nx = Bases[face, 0]; ny = Bases[face, 1]; nz = Bases[face, 2];
            ux = Bases[face, 3]; uy = Bases[face, 4]; uz = Bases[face, 5];
            vx = Bases[face, 6]; vy = Bases[face, 7]; vz = Bases[face, 8];
        }

        /// <summary>The face whose normal is nearest direction (x, y, z): its largest component.</summary>
        public static int FaceOf(double x, double y, double z)
        {
            double ax = Math.Abs(x), ay = Math.Abs(y), az = Math.Abs(z);
            if (ax >= ay && ax >= az) return x >= 0 ? 0 : 1;
            if (ay >= az) return y >= 0 ? 2 : 3;
            return z >= 0 ? 4 : 5;
        }

        /// <summary>Face coordinates (u, v) of direction (x, y, z) on <paramref name="face"/>'s plane; false behind the face's hemisphere.</summary>
        public static bool ToFace(int face, double x, double y, double z, out double u, out double v)
        {
            double w = x * Bases[face, 0] + y * Bases[face, 1] + z * Bases[face, 2];
            if (w <= 1e-9)
            {
                u = v = 0;
                return false;
            }
            u = (x * Bases[face, 3] + y * Bases[face, 4] + z * Bases[face, 5]) / w;
            v = (x * Bases[face, 6] + y * Bases[face, 7] + z * Bases[face, 8]) / w;
            return true;
        }

        /// <summary>The unit direction at face coordinates (u, v).</summary>
        public static void FromFace(int face, double u, double v, out double x, out double y, out double z)
        {
            x = Bases[face, 0] + u * Bases[face, 3] + v * Bases[face, 6];
            y = Bases[face, 1] + u * Bases[face, 4] + v * Bases[face, 7];
            z = Bases[face, 2] + u * Bases[face, 5] + v * Bases[face, 8];
            double inv = 1 / DetMath.Sqrt(x * x + y * y + z * z);
            x *= inv;
            y *= inv;
            z *= inv;
        }

        /// <summary>Size of a level's texel in face units (1 face unit = the radius at the face's centre).</summary>
        public static double TexelFace(GroundMapSettings s, double radiusM, int level) => s.TexelM * (1L << level) / radiusM;

        /// <summary>Rock share of ground this steep (1 − dot(up, normal)): the ground shader's steep thresholds, 0.12 to 0.3.</summary>
        public static double RockFromSlope(double steep)
        {
            double t = (steep - 0.12) / 0.18;
            if (t <= 0) return 0;
            if (t >= 1) return 1;
            return t * t * (3 - 2 * t);
        }

        /// <summary>
        /// Bakes <paramref name="rect"/> from <paramref name="field"/>: per texel the colour, height and material at the
        /// texel's centre (or the mean of 2 × 2 samples from <see cref="GroundMapSettings.SupersampleFromLevel"/> on), the
        /// normal from the neighbouring texels' heights (one ring of heights around the block is sampled for the edges),
        /// and rock raised to <see cref="RockFromSlope"/> of that normal. Single-threaded; callers split the work.
        /// </summary>
        public static GroundMapTile Bake(TerrainField field, GroundMapSettings settings, GroundMapRect rect) => Bake(field, settings, rect, null);

        /// <summary>
        /// The same into <paramref name="reuse"/> when it holds as many texels (a worker's own tile: the bake then allocates
        /// nothing, which keeps Mono's collector, and so the main thread, quiet).
        /// </summary>
        public static GroundMapTile Bake(TerrainField field, GroundMapSettings settings, GroundMapRect rect, GroundMapTile? reuse)
        {
            if (field == null) throw new ArgumentNullException(nameof(field));
            return Bake(field, settings, rect, reuse, CosmeticHooks.For(field.Spec));
        }

        /// <summary>
        /// The same with <paramref name="hooks"/>' ground terms applied to every sample after the field's own colour and
        /// material (surface features W7; the other overloads use the body's hooks from the Core registry, none before
        /// surface version 5). Heights never change, so the normals are the field's.
        /// </summary>
        public static GroundMapTile Bake(TerrainField field, GroundMapSettings settings, GroundMapRect rect, GroundMapTile? reuse, CosmeticHooks hooks)
        {
            if (field == null) throw new ArgumentNullException(nameof(field));
            if (hooks == null) throw new ArgumentNullException(nameof(hooks));
            IGroundTerm[]? ground = hooks.GroundOrNull;
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            if (rect.Width <= 0 || rect.Height <= 0) throw new ArgumentOutOfRangeException(nameof(rect));
            double R = field.Spec.RadiusM;
            double d = TexelFace(settings, R, rect.Level);
            int ss = rect.Level >= settings.SupersampleFromLevel ? 2 : 1;
            float strataScale = (float)Math.Max(1, field.StrataTopM);
            GroundMapTile tile;
            if (reuse != null && reuse.Heights.Length == rect.Texels)
            {
                tile = reuse;
                tile.Rect = rect;
                tile.StrataScaleM = strataScale;
            }
            else tile = new GroundMapTile(rect, strataScale);
            int w = rect.Width, h = rect.Height, bw = w + 2;
            // Heights with a one-texel ring (row-major from (I0 − 1, J0 − 1)), kept per thread between bakes.
            int ringLength = (w + 2) * (h + 2);
            double[]? ring = _ring;
            if (ring == null || ring.Length < ringLength) _ring = ring = new double[ringLength];
            int samples = 0;
            for (int jj = -1; jj <= h; jj++)
                for (int ii = -1; ii <= w; ii++)
                {
                    bool inside = ii >= 0 && ii < w && jj >= 0 && jj < h;
                    double sh = 0, sr = 0, sg = 0, sb = 0, rock = 0, fines = 0, crust = 0, frost = 0, strata = 0;
                    for (int b = 0; b < ss; b++)
                        for (int a = 0; a < ss; a++)
                        {
                            double u = (rect.I0 + ii + (a + 0.5) / ss) * d, v = (rect.J0 + jj + (b + 0.5) / ss) * d;
                            FromFace(rect.Face, u, v, out double x, out double y, out double z);
                            samples++;
                            if (!inside)
                            {
                                sh += field.Height(x, y, z);
                                continue;
                            }
                            SurfaceSample s = field.Sample(x, y, z, out GroundMaterial m);
                            if (ground != null)
                            {
                                // Cosmetic only: the terms may tint and move material, never the height or the biome.
                                double h0 = s.Height;
                                int b0 = s.Biome;
                                for (int g = 0; g < ground.Length; g++) ground[g].Apply(x, y, z, ref s, ref m);
                                s.Height = h0;
                                s.Biome = b0;
                            }
                            sh += s.Height;
                            // Colours average in (about) linear light: squares of the stored values.
                            sr += s.R * s.R;
                            sg += s.G * s.G;
                            sb += s.B * s.B;
                            rock += m.Rock;
                            fines += m.Fines;
                            crust += m.Crust;
                            frost += m.Frost;
                            strata += m.StrataM;
                        }
                    double k = 1.0 / (ss * ss);
                    ring[(jj + 1) * bw + ii + 1] = sh * k;
                    if (!inside) continue;
                    int t = jj * w + ii, o = t * 4;
                    tile.ColourStrata[o] = Byte(DetMath.Sqrt(sr * k));
                    tile.ColourStrata[o + 1] = Byte(DetMath.Sqrt(sg * k));
                    tile.ColourStrata[o + 2] = Byte(DetMath.Sqrt(sb * k));
                    tile.ColourStrata[o + 3] = Byte(strata * k / strataScale);
                    tile.Weights[o] = Byte(rock * k);
                    tile.Weights[o + 1] = Byte(fines * k);
                    tile.Weights[o + 2] = Byte(crust * k);
                    tile.Weights[o + 3] = Byte(frost * k);
                    tile.Heights[t] = (float)(sh * k);
                }
            tile.Samples = samples;

            // Normals from the ring of heights: the texel centres as points on the ground, central differences.
            Basis(rect.Face, out _, out _, out _, out double fux, out double fuy, out double fuz, out _, out _, out _);
            for (int jj = 0; jj < h; jj++)
                for (int ii = 0; ii < w; ii++)
                {
                    double ci = rect.I0 + ii + 0.5, cj = rect.J0 + jj + 0.5;
                    Point(rect.Face, (ci + 1) * d, cj * d, R + ring[(jj + 1) * bw + ii + 2], out double ex, out double ey, out double ez);
                    Point(rect.Face, (ci - 1) * d, cj * d, R + ring[(jj + 1) * bw + ii], out double wx, out double wy, out double wz);
                    Point(rect.Face, ci * d, (cj + 1) * d, R + ring[(jj + 2) * bw + ii + 1], out double nx, out double ny, out double nz);
                    Point(rect.Face, ci * d, (cj - 1) * d, R + ring[jj * bw + ii + 1], out double sx, out double sy, out double sz);
                    double ax = ex - wx, ay = ey - wy, az = ez - wz, bx = nx - sx, by = ny - sy, bz = nz - sz;
                    double gx = ay * bz - az * by, gy = az * bx - ax * bz, gz = ax * by - ay * bx;
                    double gl = DetMath.Sqrt(gx * gx + gy * gy + gz * gz);
                    FromFace(rect.Face, ci * d, cj * d, out double dx, out double dy, out double dz);
                    if (!(gl > 0)) { gx = dx; gy = dy; gz = dz; gl = 1; }
                    gx /= gl; gy /= gl; gz /= gl;
                    // The local frame: Tu = U made perpendicular to the up direction, Tv = up × Tu.
                    double du = fux * dx + fuy * dy + fuz * dz;
                    double tx = fux - du * dx, ty = fuy - du * dy, tz = fuz - du * dz;
                    double tl = 1 / DetMath.Sqrt(tx * tx + ty * ty + tz * tz);
                    tx *= tl; ty *= tl; tz *= tl;
                    double vx = dy * tz - dz * ty, vy = dz * tx - dx * tz, vz = dx * ty - dy * tx;
                    double nxl = gx * tx + gy * ty + gz * tz, nyl = gx * vx + gy * vy + gz * vz;
                    double up = gx * dx + gy * dy + gz * dz;
                    int o = (jj * w + ii) * 4;
                    tile.Normal[o] = 255;
                    tile.Normal[o + 1] = Byte(0.5 + 0.5 * nyl);
                    tile.Normal[o + 2] = Byte(0.5 + 0.5 * nyl);
                    tile.Normal[o + 3] = Byte(0.5 + 0.5 * nxl);
                    double rockSlope = RockFromSlope(1 - up);
                    if (rockSlope * 255 > tile.Weights[o]) tile.Weights[o] = Byte(rockSlope);
                }
            return tile;
        }

        [ThreadStatic] private static double[]? _ring;

        private static void Point(int face, double u, double v, double r, out double x, out double y, out double z)
        {
            FromFace(face, u, v, out x, out y, out z);
            x *= r;
            y *= r;
            z *= r;
        }

        private static byte Byte(double v) => (byte)(v <= 0 ? 0 : v >= 1 ? 255 : (int)(v * 255 + 0.5));
    }

    /// <summary>
    /// The ground map's windows around the vessel (texture plan step 2): per level, the lattice origin of a
    /// <see cref="GroundMapSettings.Size"/>-square window on the vessel's cube face. <see cref="Update"/> moves the windows
    /// by whole strides as the vessel travels and lists the blocks of texels to bake, finest level first; a texel that
    /// stays inside its window is never baked again. A change of face re-bakes everything. Texel (i, j) of a level lives at
    /// (i mod Size, j mod Size) in its texture slice (toroidal), so moving a window only overwrites the strips it gains.
    /// </summary>
    public sealed class GroundMapWindows
    {
        private readonly GroundMapSettings _s;
        private readonly double _radius;
        private readonly int[] _i0, _j0;

        public GroundMapWindows(GroundMapSettings settings, double radiusM)
        {
            _s = settings ?? throw new ArgumentNullException(nameof(settings));
            if (!(radiusM > 0)) throw new ArgumentOutOfRangeException(nameof(radiusM));
            _radius = radiusM;
            _i0 = new int[settings.Levels];
            _j0 = new int[settings.Levels];
            Face = -1;
        }

        /// <summary>The face the windows lie on; −1 before the first update.</summary>
        public int Face { get; private set; }

        /// <summary>Level <paramref name="level"/>'s window: its first texel's lattice indices.</summary>
        public void Origin(int level, out int i0, out int j0)
        {
            i0 = _i0[level];
            j0 = _j0[level];
        }

        /// <summary>
        /// Keeps the windows around the vessel at unit direction (x, y, z); returns the blocks to bake now, finest level first
        /// (empty when nothing moved). A window moves once the vessel is more than an eighth of it off its centre, and then
        /// by whole strides to bring it back to the centre.
        /// </summary>
        public List<GroundMapRect> Update(double x, double y, double z)
        {
            var bake = new List<GroundMapRect>();
            int face = Face;
            if (face < 0 || !GroundMap.ToFace(face, x, y, z, out double u, out double v) || Math.Abs(u) > 1.1 || Math.Abs(v) > 1.1)
            {
                // A new face (or the first update): every window from scratch, on the vessel's own face.
                face = GroundMap.FaceOf(x, y, z);
                GroundMap.ToFace(face, x, y, z, out u, out v);
                Face = face;
                for (int k = 0; k < _s.Levels; k++)
                {
                    Centre(k, u, v, out _i0[k], out _j0[k]);
                    bake.Add(new GroundMapRect(face, k, _i0[k], _j0[k], _s.Size, _s.Size));
                }
                return bake;
            }
            int n = _s.Size, slack = n / 8;
            for (int k = 0; k < _s.Levels; k++)
            {
                double d = GroundMap.TexelFace(_s, _radius, k);
                double ci = u / d, cj = v / d;
                double mi = _i0[k] + n / 2.0, mj = _j0[k] + n / 2.0;
                if (Math.Abs(ci - mi) <= slack && Math.Abs(cj - mj) <= slack) continue;
                Centre(k, u, v, out int ni, out int nj);
                AddGained(bake, face, k, _i0[k], _j0[k], ni, nj, n);
                _i0[k] = ni;
                _j0[k] = nj;
            }
            return bake;
        }

        /// <summary>The window origin that puts (u, v) nearest the window's centre, on whole strides.</summary>
        private void Centre(int level, double u, double v, out int i0, out int j0)
        {
            double d = GroundMap.TexelFace(_s, _radius, level);
            int stride = _s.Stride, half = _s.Size / 2;
            i0 = (int)Math.Round((u / d - half) / stride) * stride;
            j0 = (int)Math.Round((v / d - half) / stride) * stride;
        }

        /// <summary>The texels of the window at (ni, nj) that the window at (oi, oj) did not hold, as at most two blocks.</summary>
        internal static void AddGained(List<GroundMapRect> list, int face, int level, int oi, int oj, int ni, int nj, int n)
        {
            if (Math.Abs(ni - oi) >= n || Math.Abs(nj - oj) >= n)
            {
                list.Add(new GroundMapRect(face, level, ni, nj, n, n));
                return;
            }
            // Columns gained over the full new height, then rows gained over the kept columns.
            int keepI0 = Math.Max(ni, oi), keepI1 = Math.Min(ni + n, oi + n);
            if (ni < oi) list.Add(new GroundMapRect(face, level, ni, nj, oi - ni, n));
            else if (ni > oi) list.Add(new GroundMapRect(face, level, oi + n, nj, ni - oi, n));
            if (keepI1 > keepI0)
            {
                if (nj < oj) list.Add(new GroundMapRect(face, level, keepI0, nj, keepI1 - keepI0, oj - nj));
                else if (nj > oj) list.Add(new GroundMapRect(face, level, keepI0, oj + n, keepI1 - keepI0, nj - oj));
            }
        }
    }
}
