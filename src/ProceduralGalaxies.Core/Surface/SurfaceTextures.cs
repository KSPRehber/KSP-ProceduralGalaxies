using System;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Imaging;

namespace ProceduralGalaxies.Core.Surface
{
    /// <summary>A body's scaled-space textures, DXT5-compressed with full mip chains, ready for <c>LoadRawTextureData</c>.</summary>
    public sealed class SurfaceTextureData
    {
        public SurfaceTextureData(int width, int height, byte[] color, byte[]? normal)
        {
            Width = width;
            Height = height;
            Color = color;
            Normal = normal;
        }

        public int Width { get; }
        public int Height { get; }
        /// <summary><c>_MainTex</c>: RGB albedo, alpha = gloss (research 16 §2.2).</summary>
        public byte[] Color { get; }
        /// <summary>
        /// <c>_BumpMap</c>: tangent-space normal packed as (255, y, y, x), as stock's scaled normal maps decode. Null when
        /// built without normals.
        /// </summary>
        public byte[]? Normal { get; }
    }

    /// <summary>
    /// Builds the scaled-space colour and normal maps of a surface from its <see cref="TerrainField"/>
    /// (docs/p3-plan.md step 5). Equirectangular in the scaled mesh's UV layout (research 15 §10, 16 §10):
    /// u = atan2(x, z) / 2π, v = 0.5 + asin(y) / π, row 0 at the bottom. Rows are computed in parallel; nothing here
    /// touches Unity, so it runs off the main thread. Cosmetic: not part of the golden check.
    /// </summary>
    public static class SurfaceTextures
    {
        /// <summary>Normal-map relief exaggeration, so slopes read at the scale a whole planet is seen at. Taste.</summary>
        private const double NormalStrength = 3;

        private static readonly SurfaceColor ShallowWater = new SurfaceColor(0.12, 0.30, 0.38);
        private static readonly SurfaceColor DeepWater = new SurfaceColor(0.03, 0.09, 0.22);

        /// <summary>Map width (height is half): 2048 for large bodies, 1024 for small ones (research 16 §3). Taste.</summary>
        public static int WidthFor(double radiusM) => radiusM >= 450_000 ? 2048 : 1024;

        /// <summary>
        /// The colour map and, with <paramref name="normals"/>, the normal map (<see cref="SurfaceTextureData.Normal"/> is null
        /// without). Close-ups and the galaxy map's globes need only the colour map.
        /// </summary>
        public static SurfaceTextureData Build(TerrainField field, int width, bool normals = true)
        {
            if (field == null) throw new ArgumentNullException(nameof(field));
            if (width < 8 || width % 8 != 0) throw new ArgumentOutOfRangeException(nameof(width), "Width must be a multiple of 8.");
            int w = width, h = width / 2;
            SurfaceSpec spec = field.Spec;
            double radius = spec.RadiusM;
            bool ocean = spec.HasOcean;
            byte landGloss = (byte)(spec.Kind == Systems.BodyKind.Ice || spec.Kind == Systems.BodyKind.IcyMoon ? 90 : 20);

            var sinLat = new double[h];
            var cosLat = new double[h];
            for (int j = 0; j < h; j++)
            {
                double lat = ((j + 0.5) / h - 0.5) * DetMath.Pi;
                sinLat[j] = DetMath.Sin(lat);
                cosLat[j] = DetMath.Cos(lat);
            }
            var sinU = new double[w];
            var cosU = new double[w];
            for (int i = 0; i < w; i++)
            {
                double theta = (i + 0.5) / w * DetMath.TwoPi;
                sinU[i] = DetMath.Sin(theta);
                cosU[i] = DetMath.Cos(theta);
            }

            // Scratch from Buffers (double pool step 7): every texel of rgba, heights and nrm is written below.
            byte[] rgba = Buffers.Bytes(w * h * 4);
            float[] heights = Buffers.Floats(w * h);
            Parallel.For(0, h, j =>
            {
                for (int i = 0; i < w; i++)
                {
                    // atan2(x, z) = θ for x = cos(lat) sin θ, z = cos(lat) cos θ.
                    double x = cosLat[j] * sinU[i], y = sinLat[j], z = cosLat[j] * cosU[i];
                    SurfaceSample s = field.Sample(x, y, z);
                    int p = j * w + i;
                    double r = s.R, g = s.G, b = s.B;
                    byte gloss = landGloss;
                    if (ocean && s.Height < 0)
                    {
                        double t = DetMath.Clamp(-s.Height / 600.0, 0, 1);
                        r = ShallowWater.R + (DeepWater.R - ShallowWater.R) * t;
                        g = ShallowWater.G + (DeepWater.G - ShallowWater.G) * t;
                        b = ShallowWater.B + (DeepWater.B - ShallowWater.B) * t;
                        gloss = 200;
                    }
                    heights[p] = (float)(ocean && s.Height < 0 ? 0 : s.Height);
                    rgba[p * 4] = Byte(r);
                    rgba[p * 4 + 1] = Byte(g);
                    rgba[p * 4 + 2] = Byte(b);
                    rgba[p * 4 + 3] = gloss;
                }
            });

            if (!normals)
            {
                var colorOnly = new SurfaceTextureData(w, h, Dxt.EncodeWithMips(rgba, w, h, true), null);
                Buffers.Return(rgba);
                Buffers.Return(heights);
                return colorOnly;
            }

            byte[] nrm = Buffers.Bytes(w * h * 4);
            double dv = DetMath.Pi * radius / h; // metres per row
            Parallel.For(0, h, j =>
            {
                double du = DetMath.TwoPi * radius * Math.Max(cosLat[j], 0.02) / w; // metres per column at this latitude
                int jn = Math.Min(j + 1, h - 1), js = Math.Max(j - 1, 0);
                double rows = (jn - js) * dv;
                for (int i = 0; i < w; i++)
                {
                    int ie = (i + 1) % w, iw = (i + w - 1) % w;
                    double dhdu = (heights[j * w + ie] - heights[j * w + iw]) / (2 * du);
                    double dhdv = (heights[jn * w + i] - heights[js * w + i]) / rows;
                    double nx = -NormalStrength * dhdu, ny = -NormalStrength * dhdv, nz = 1;
                    double len = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                    int p = (j * w + i) * 4;
                    nrm[p] = 255;
                    nrm[p + 1] = Byte(ny / len * 0.5 + 0.5);
                    nrm[p + 2] = nrm[p + 1];
                    nrm[p + 3] = Byte(nx / len * 0.5 + 0.5);
                }
            });

            byte[] color = null!, normal = null!;
            Parallel.Invoke(() => color = Dxt.EncodeWithMips(rgba, w, h, true), () => normal = Dxt.EncodeWithMips(nrm, w, h, true));
            Buffers.Return(rgba);
            Buffers.Return(nrm);
            Buffers.Return(heights);
            return new SurfaceTextureData(w, h, color, normal);
        }

        /// <summary>
        /// The glow map of a surface (P5 step 9): <see cref="SurfaceSample.Glow"/> as one byte per texel in the same
        /// equirectangular layout as <see cref="Build"/>, with a full mip chain (2 × 2 box filter), level 0 first, ready for
        /// an R8 texture. Null when nothing glows.
        /// </summary>
        public static byte[]? BuildGlow(TerrainField field, int width)
        {
            if (field == null) throw new ArgumentNullException(nameof(field));
            if (width < 8 || width % 8 != 0) throw new ArgumentOutOfRangeException(nameof(width), "Width must be a multiple of 8.");
            if (!field.Spec.Glows) return null;
            int w = width, h = width / 2;
            byte[] level0 = Buffers.Bytes(w * h); // every texel written below
            int lit = 0;
            Parallel.For(0, h, j =>
            {
                double lat = ((j + 0.5) / h - 0.5) * DetMath.Pi;
                double sy = DetMath.Sin(lat), cy = DetMath.Cos(lat);
                int any = 0;
                for (int i = 0; i < w; i++)
                {
                    double theta = (i + 0.5) / w * DetMath.TwoPi;
                    byte g = Byte(field.Sample(cy * DetMath.Sin(theta), sy, cy * DetMath.Cos(theta)).Glow);
                    level0[j * w + i] = g;
                    if (g > 0) any = 1;
                }
                if (any != 0) System.Threading.Interlocked.Exchange(ref lit, 1);
            });
            byte[]? glow = lit == 0 ? null : WithMips(level0, w, h);
            Buffers.Return(level0);
            return glow;
        }

        /// <summary>
        /// <paramref name="level0"/> (one byte per texel, <paramref name="w"/> × <paramref name="h"/>) followed by its full
        /// mip chain (2 × 2 box filter), as an R8 texture with mips loads it.
        /// </summary>
        internal static byte[] WithMips(byte[] level0, int w, int h)
        {
            var levels = new System.Collections.Generic.List<byte[]> { level0 };
            int lw = w, lh = h;
            while (lw > 1 || lh > 1)
            {
                int nw = Math.Max(1, lw / 2), nh = Math.Max(1, lh / 2);
                byte[] prev = levels[levels.Count - 1], next = Buffers.Bytes(nw * nh); // every texel written below
                for (int y = 0; y < nh; y++)
                    for (int x = 0; x < nw; x++)
                    {
                        int x0 = Math.Min(2 * x, lw - 1), x1 = Math.Min(2 * x + 1, lw - 1), y0 = Math.Min(2 * y, lh - 1), y1 = Math.Min(2 * y + 1, lh - 1);
                        next[y * nw + x] = (byte)((prev[y0 * lw + x0] + prev[y0 * lw + x1] + prev[y1 * lw + x0] + prev[y1 * lw + x1] + 2) / 4);
                    }
                levels.Add(next);
                lw = nw;
                lh = nh;
            }
            int total = 0;
            foreach (byte[] l in levels) total += l.Length;
            var all = new byte[total];
            int at = 0;
            foreach (byte[] l in levels) { Buffer.BlockCopy(l, 0, all, at, l.Length); at += l.Length; }
            for (int i = 1; i < levels.Count; i++) Buffers.Return(levels[i]); // level 0 is the caller's
            return all;
        }

        private static byte Byte(double v)
        {
            int b = (int)(v * 255 + 0.5);
            return (byte)(b < 0 ? 0 : b > 255 ? 255 : b);
        }
    }
}
