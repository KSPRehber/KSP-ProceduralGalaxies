// Ground texture scale check (owner review 2026-12-05: zooming out from a rover, the ground "does not just get more
// detailed, it completely changes the surface texture"). Renders a flat ground plane in perspective from several camera
// heights, sampling one family's texture the way the terrain shader does, with mip-mapped (trilinear, anisotropic-ish)
// lookups: top row the old tiling (tile x 2^k picked by distance), bottom row the fixed sizes (GroundLook.Tile2M and the
// GroundMacro layers). A good result keeps the same features under the camera in every column, only losing detail.
using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Surface;

internal static class GroundZoom
{
    /// <summary>A texture's mip pyramid as floats: level l is (Size >> l)², four channels.</summary>
    private sealed class Pyramid
    {
        public readonly int Size;
        public readonly float[][] Levels;

        public Pyramid(byte[] rgba, int size)
        {
            Size = size;
            int count = 0;
            for (int s = size; s >= 1; s >>= 1) count++;
            Levels = new float[count][];
            var l0 = new float[size * size * 4];
            for (int i = 0; i < l0.Length; i++) l0[i] = rgba[i] / 255f;
            Levels[0] = l0;
            for (int l = 1, s = size / 2; l < count; l++, s /= 2)
            {
                var prev = Levels[l - 1];
                var cur = new float[s * s * 4];
                int ps = s * 2;
                for (int y = 0; y < s; y++)
                    for (int x = 0; x < s; x++)
                        for (int c = 0; c < 4; c++)
                            cur[(y * s + x) * 4 + c] = 0.25f * (prev[((2 * y) * ps + 2 * x) * 4 + c] + prev[((2 * y) * ps + 2 * x + 1) * 4 + c] +
                                                                prev[((2 * y + 1) * ps + 2 * x) * 4 + c] + prev[((2 * y + 1) * ps + 2 * x + 1) * 4 + c]);
                Levels[l] = cur;
            }
        }

        /// <summary>Trilinear sample at (u, v) in tiles, footprint in texels of level 0.</summary>
        public void Sample(double u, double v, double footprint, float[] o)
        {
            double lod = Math.Log(Math.Max(footprint, 1), 2);
            int l0 = Math.Min((int)Math.Floor(lod), Levels.Length - 1), l1 = Math.Min(l0 + 1, Levels.Length - 1);
            float f = (float)Math.Min(1, lod - Math.Floor(lod));
            Span<float> a = stackalloc float[4], b = stackalloc float[4];
            Bilinear(l0, u, v, a);
            Bilinear(l1, u, v, b);
            for (int c = 0; c < 4; c++) o[c] = a[c] + (b[c] - a[c]) * f;
        }

        private void Bilinear(int l, double u, double v, Span<float> o)
        {
            int s = Math.Max(1, Size >> l);
            float[] d = Levels[l];
            double x = u * s - 0.5, y = v * s - 0.5;
            double fx = Math.Floor(x), fy = Math.Floor(y);
            float tx = (float)(x - fx), ty = (float)(y - fy);
            int x0 = Mod((long)fx, s), y0 = Mod((long)fy, s), x1 = (x0 + 1) % s, y1 = (y0 + 1) % s;
            for (int c = 0; c < 4; c++)
            {
                float p00 = d[(y0 * s + x0) * 4 + c], p10 = d[(y0 * s + x1) * 4 + c], p01 = d[(y1 * s + x0) * 4 + c], p11 = d[(y1 * s + x1) * 4 + c];
                o[c] = (p00 + (p10 - p00) * tx) + ((p01 + (p11 - p01) * tx) - (p00 + (p10 - p00) * tx)) * ty;
            }
        }

        private static int Mod(long a, int m) => (int)(((a % m) + m) % m);
    }

    private const int W = 480, H = 270;
    private const double FovY = 60 * Math.PI / 180;

    public static void Write(string outDir, int size, StringBuilder index)
    {
        GroundFamily family = GroundFamily.RustDust;
        GroundImage img = GroundTextures.Render(family, size);
        var alb = new Pyramid(img.AlbedoHeight, size);
        var nrm = new Pyramid(img.Normal, size);
        GroundMacroData macro = GroundMacro.Render(GroundMacro.DefaultSize);
        var malb = new Pyramid(macro.AlbedoHeight, macro.Size);
        var mnrm = new Pyramid(macro.Normal, macro.Size);

        const double tile = 2.0;
        double period = WrappedCoords.PeriodFor(tile);
        double tile2 = period / 379, macroNear = period / 8, macroMid = period / 3, macroFar = period;
        double[] heights = { 2.5, 12, 60, 300, 900 };
        double[] pitches = { 20, 25, 30, 35, 55 };
        var sheet = new Image(W * heights.Length, H * 2);
        for (int row = 0; row < 2; row++)
            for (int col = 0; col < heights.Length; col++)
                Render(sheet, col * W, row * H, heights[col], pitches[col], row == 1, alb, nrm, malb, mnrm, tile, tile2, macroNear, macroMid, macroFar);
        Png.Write(Path.Combine(outDir, "ground-zoom.png"), sheet);
        index.AppendLine($"ground-zoom.png: {family}, tile {tile} m; camera at {string.Join(", ", heights)} m (left to right), looking");
        index.AppendLine("down 20-35 deg, 60 deg field of view. Top: the old tiling (tile x 2^k by distance, k from distance / 6 m).");
        index.AppendLine($"Bottom: fixed sizes ({tile} m and {tile2:0.00} m detail, large-scale layers {macroNear:0}, {macroMid:0} and {macroFar:0} m).");
    }

    private static void Render(Image sheet, int ox, int oy, double camH, double pitchDeg, bool fixedSizes, Pyramid alb, Pyramid nrm,
        Pyramid malb, Pyramid mnrm, double tile, double tile2, double macroNear, double macroMid, double macroFar)
    {
        double pitch = pitchDeg * Math.PI / 180;
        double cp = Math.Cos(pitch), sp = Math.Sin(pitch);
        double pixAngle = FovY / H;
        double tanHalf = Math.Tan(FovY / 2), aspect = (double)W / H;
        // Sun low from the left and ahead.
        double lx = -0.55, ly = 0.5, lz = 0.67, ll = Math.Sqrt(lx * lx + ly * ly + lz * lz);
        lx /= ll; ly /= ll; lz /= ll;
        double pr = 0.52, pg = 0.27, pb = 0.17; // an iron-red palette colour
        Parallel.For(0, H, y =>
        {
            var a = new float[4];
            var b = new float[4];
            var n0 = new float[4];
            var n1 = new float[4];
            var m0 = new float[4];
            var m1 = new float[4];
            var mn = new float[4];
            var mm = new float[4];
            for (int x = 0; x < W; x++)
            {
                // Camera at (0, camH, 0) looking along +z, pitched down; ray in world.
                double sx = (2 * (x + 0.5) / W - 1) * tanHalf * aspect, sy = (1 - 2 * (y + 0.5) / H) * tanHalf;
                double dx = sx, dy = sy * cp - sp, dz = sy * sp + cp;
                double len = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                dx /= len; dy /= len; dz /= len;
                if (dy >= -1e-4)
                {
                    sheet.Set(ox + x, oy + y, 0.78, 0.72, 0.66);
                    continue;
                }
                double t = camH / -dy;
                double gx = dx * t + 1000.37, gz = dz * t + 1000.71, dist = t;
                double grazing = -dy;
                double minor = dist * pixAngle, major = minor / Math.Max(grazing, 1e-3);
                double foot = Math.Max(minor, major / 8); // anisotropic x8: mip from the larger of minor and major / 8
                double r, g, bl, nx, nz;
                if (!fixedSizes)
                {
                    double lk = Math.Clamp(Math.Log(Math.Max(dist, 0.01) / 6, 2), 0, 9);
                    double k0 = Math.Floor(lk), kf = lk - k0;
                    double t0 = tile * Math.Pow(2, k0), t1 = t0 * 2;
                    alb.Sample(gx / t0, gz / t0, foot / t0 * alb.Size, a);
                    alb.Sample(gx / t1, gz / t1, foot / t1 * alb.Size, b);
                    nrm.Sample(gx / t0, gz / t0, foot / t0 * nrm.Size, n0);
                    nrm.Sample(gx / t1, gz / t1, foot / t1 * nrm.Size, n1);
                    r = a[0] + (b[0] - a[0]) * kf; g = a[1] + (b[1] - a[1]) * kf; bl = a[2] + (b[2] - a[2]) * kf;
                    nx = (n0[3] + (n1[3] - n0[3]) * kf) * 2 - 1; nz = (n0[1] + (n1[1] - n0[1]) * kf) * 2 - 1;
                    Shade(sheet, ox + x, oy + y, pr * r / 0.5, pg * g / 0.5, pb * bl / 0.5, nx, nz, lx, ly, lz);
                }
                else
                {
                    malb.Sample(gx / macroNear, gz / macroNear, foot / macroNear * malb.Size, m0);
                    malb.Sample(gx / macroFar, gz / macroFar, foot / macroFar * malb.Size, m1);
                    malb.Sample(gz / macroMid, gx / macroMid, foot / macroMid * malb.Size, mm); // axes swapped, as the shader permutes them
                    mnrm.Sample(gx / macroNear, gz / macroNear, foot / macroNear * mnrm.Size, mn);
                    double kf = Math.Clamp(0.5 + (m0[3] - 0.5) * 2.5, 0, 1);
                    alb.Sample(gx / tile, gz / tile, foot / tile * alb.Size, a);
                    alb.Sample(gx / tile2, gz / tile2, foot / tile2 * alb.Size, b);
                    nrm.Sample(gx / tile, gz / tile, foot / tile * nrm.Size, n0);
                    nrm.Sample(gx / tile2, gz / tile2, foot / tile2 * nrm.Size, n1);
                    r = a[0] + (b[0] - a[0]) * kf; g = a[1] + (b[1] - a[1]) * kf; bl = a[2] + (b[2] - a[2]) * kf;
                    const double mc = 0.45;
                    double Dev(int c) => ((m0[c] - 0.5) * 0.85 + (mm[c] - 0.5) * 0.8 + (m1[c] - 0.5) * 0.6) * 2 * mc;
                    double mr = 1 + Dev(0), mg = 1 + Dev(1), mb = 1 + Dev(2);
                    nx = (n0[3] + (n1[3] - n0[3]) * kf) * 2 - 1 + (mn[3] * 2 - 1);
                    nz = (n0[1] + (n1[1] - n0[1]) * kf) * 2 - 1 + (mn[1] * 2 - 1);
                    Shade(sheet, ox + x, oy + y, pr * r / 0.5 * mr, pg * g / 0.5 * mg, pb * bl / 0.5 * mb, nx, nz, lx, ly, lz);
                }
            }
        });
    }

    private static void Shade(Image sheet, int x, int y, double r, double g, double b, double nx, double nz, double lx, double ly, double lz)
    {
        // Normal: the map's slopes added to up (u along x, v along z).
        double ny = 1, l = Math.Sqrt(nx * nx + ny * ny + nz * nz);
        double ndl = Math.Max(0, (nx * lx + ny * ly + nz * lz) / l);
        double k = 0.25 + 0.95 * ndl;
        sheet.Set(x, y, Gamma(r * k), Gamma(g * k), Gamma(b * k));
    }

    private static double Gamma(double v) => v <= 0 ? 0 : Math.Pow(Math.Min(v, 1), 1 / 1.6);
}
