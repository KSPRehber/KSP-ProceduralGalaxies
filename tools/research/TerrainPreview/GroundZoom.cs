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
        // PG_GROUND_FAMILY picks another family (e.g. Basalt); RustDust by default.
        GroundFamily family = Enum.TryParse(Environment.GetEnvironmentVariable("PG_GROUND_FAMILY"), out GroundFamily f) ? f : GroundFamily.RustDust;
        GroundImage img = GroundTextures.Render(family, size);
        var alb = new Pyramid(img.AlbedoHeight, size);
        var nrm = new Pyramid(img.Normal, size);
        GroundMacroData macro = GroundMacro.Render(GroundMacro.DefaultSize);
        var malb = new Pyramid(macro.AlbedoHeight, macro.Size);
        var mnrm = new Pyramid(macro.Normal, macro.Size);

        const double tile = 2.0;
        double period = WrappedCoords.PeriodFor(tile);
        double tile2 = period / 379, macroNear = period / 8, macroMid = period / 3, macroFar = period;
        double[] heights = { 2.5, 20, 60, 600, 900 };
        double[] pitches = { 20, 50, 30, 12, 55 };
        var sheet = new Image(W * heights.Length, H * 3);
        for (int row = 0; row < 3; row++)
            for (int col = 0; col < heights.Length; col++)
                Render(sheet, col * W, row * H, heights[col], pitches[col], row, alb, nrm, malb, mnrm, tile, tile2, macroNear, macroMid, macroFar);
        Png.Write(Path.Combine(outDir, "ground-zoom-" + family + ".png"), sheet);
        index.AppendLine($"ground-zoom-{family}.png: {family}, tile {tile} m; camera at {string.Join(", ", heights)} m (left to right), looking");
        index.AppendLine("down 20-55 deg, 60 deg field of view. Top: the old tiling (tile x 2^k by distance, k from distance / 6 m).");
        index.AppendLine("Middle: fixed sizes, plain tiling. Bottom: fixed sizes, texture-bombed (as the shader now draws).");
        index.AppendLine($"Bottom: fixed sizes ({tile} m and {tile2:0.00} m detail, large-scale layers {macroNear:0}, {macroMid:0} and {macroFar:0} m).");
    }

    private static void Render(Image sheet, int ox, int oy, double camH, double pitchDeg, int mode, Pyramid alb, Pyramid nrm,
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
            var scratch = new float[4];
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
                if (mode == 0)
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
                    malb.Sample(gx / macroFar, gz / macroFar, foot / macroFar * malb.Size, m1);
                    if (mode == 2)
                    {
                        // As the shader: the near and middle large-scale layers bombed (8 and 3 lattice cells a period).
                        Bombed(malb, mnrm, gx / macroNear, gz / macroNear, foot / macroNear, 8, 7, m0, mn);
                        Bombed(malb, mnrm, gz / macroMid, gx / macroMid, foot / macroMid, 3, 11, mm, scratch);
                    }
                    else
                    {
                        malb.Sample(gx / macroNear, gz / macroNear, foot / macroNear * malb.Size, m0);
                        malb.Sample(gz / macroMid, gx / macroMid, foot / macroMid * malb.Size, mm); // axes swapped, as the shader permutes them
                        mnrm.Sample(gx / macroNear, gz / macroNear, foot / macroNear * mnrm.Size, mn);
                    }
                    double kf = Math.Clamp(0.5 + (m0[3] - 0.5) * 2.5, 0, 1);
                    if (mode == 2)
                    {
                        double period = tile * 1024;
                        Bombed(alb, nrm, gx / tile, gz / tile, foot / tile, Math.Round(period / tile), 0, a, n0);
                        Bombed(alb, nrm, gx / tile2, gz / tile2, foot / tile2, Math.Round(period / tile2), 3, b, n1);
                    }
                    else
                    {
                        alb.Sample(gx / tile, gz / tile, foot / tile * alb.Size, a);
                        alb.Sample(gx / tile2, gz / tile2, foot / tile2 * alb.Size, b);
                        nrm.Sample(gx / tile, gz / tile, foot / tile * nrm.Size, n0);
                        nrm.Sample(gx / tile2, gz / tile2, foot / tile2 * nrm.Size, n1);
                    }
                    r = a[0] + (b[0] - a[0]) * kf; g = a[1] + (b[1] - a[1]) * kf; bl = a[2] + (b[2] - a[2]) * kf;
                    const double mc = 0.45;
                    double wn = mode == 2 ? 0.65 : 0.85, wm = mode == 2 ? 0.9 : 0.8;
                    double Dev(int c) => ((m0[c] - 0.5) * wn + (mm[c] - 0.5) * wm + (m1[c] - 0.5) * 0.6) * 2 * mc;
                    double mr = 1 + Dev(0), mg = 1 + Dev(1), mb = 1 + Dev(2);
                    nx = (n0[3] + (n1[3] - n0[3]) * kf) * 2 - 1 + (mn[3] * 2 - 1);
                    nz = (n0[1] + (n1[1] - n0[1]) * kf) * 2 - 1 + (mn[1] * 2 - 1);
                    Shade(sheet, ox + x, oy + y, pr * r / 0.5 * mr, pg * g / 0.5 * mg, pb * bl / 0.5 * mb, nx, nz, lx, ly, lz);
                }
            }
        });
    }

    /// <summary>
    /// The shader's texture bombing (PGTerrainPQS Bombed), for one plane: g in tiles, foot in tiles. A triangle lattice
    /// with rows of height h = cells / rows (rows the even count nearest cells / (sqrt(3) / 2), so the lattice repeats
    /// exactly once a period), each lattice point taking its own random offset; the three corners of the triangle around
    /// a point blend by barycentric weight raised to Exp, variance kept. PG_BOMB_EXP and PG_BOMB_SQUARE (research only).
    /// </summary>
    private static readonly double Exp = double.TryParse(Environment.GetEnvironmentVariable("PG_BOMB_EXP"), out double e) ? e : 2;
    private static readonly bool Square = Environment.GetEnvironmentVariable("PG_BOMB_SQUARE") == "1";

    private static void Bombed(Pyramid alb, Pyramid nrm, double gu, double gv, double foot, double cells, double salt, float[] ah, float[] nn)
    {
        double rows = Square ? cells : 2 * Math.Round(cells / Math.Sqrt(3)), h = cells / rows;
        // Lattice coordinates: v in rows, u sheared by half a cell per row.
        double lv = gv / h, lu = gu - (Square ? 0 : 0.5 * lv);
        double cu = Math.Floor(lu), cv = Math.Floor(lv), fu = lu - cu, fv = lv - cv;
        double c1u = cu + (fv > fu ? 0 : 1), c1v = cv + (fv > fu ? 1 : 0);
        double b0 = 1 - Math.Max(fu, fv), b1 = Math.Abs(fu - fv), b2 = Math.Min(fu, fv);
        b0 = Math.Pow(b0, Exp); b1 = Math.Pow(b1, Exp); b2 = Math.Pow(b2, Exp);
        double sum = Math.Max(b0 + b1 + b2, 1e-5);
        b0 /= sum; b1 /= sum; b2 /= sum;
        double norm = 1 / Math.Sqrt(Math.Max(b0 * b0 + b1 * b1 + b2 * b2, 1e-4));
        var t = new float[4];
        var tn = new float[4];
        for (int k = 0; k < 4; k++) { ah[k] = 0; nn[k] = 0; }
        void Add(double pu, double pv, double w)
        {
            Offset(pu, pv, cells, rows, salt, out double ou, out double ov);
            alb.Sample(gu + ou, gv + ov, foot * alb.Size, t);
            nrm.Sample(gu + ou, gv + ov, foot * nrm.Size, tn);
            for (int k = 0; k < 4; k++) { ah[k] += (float)((t[k] - 0.5) * w); nn[k] += (float)((tn[k] - 0.5) * w); }
        }
        Add(cu, cv, b0);
        Add(c1u, c1v, b1);
        Add(cu + 1, cv + 1, b2);
        for (int k = 0; k < 4; k++) { ah[k] = (float)(0.5 + ah[k] * norm); nn[k] = (float)(0.5 + nn[k] * norm); }
    }

    private static void Offset(double cu, double cv, double cells, double rows, double salt, out double ou, out double ov)
    {
        // Wrap the lattice point: rows wrap at rows; a whole period of rows shears u by rows / 2 cells (an integer), so
        // u wraps at cells after removing it.
        double wraps = Math.Floor(cv / rows);
        cv -= rows * wraps;
        cu += (Square ? 0 : 0.5 * rows * wraps);
        cu -= cells * Math.Floor(cu / cells);
        double Frac(double x) => x - Math.Floor(x);
        double p0 = Frac(cu * 0.1031 + salt * 0.1371), p1 = Frac(cv * 0.1030 + salt * 0.1371), p2 = Frac(cu * 0.0973 + salt * 0.1371);
        double d = p0 * (p1 + 33.33) + p1 * (p2 + 33.33) + p2 * (p0 + 33.33);
        p0 += d; p1 += d; p2 += d;
        ou = Frac((p0 + p1) * p2);
        ov = Frac((p0 + p2) * p1);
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
