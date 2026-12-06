// Texture plan research (docs/texture-plan.md §6): how a generated surface looks when PQS meshes it at a coarse
// subdivision level. PQS samples height and colour once per vertex and draws them linearly across triangles, so anything
// narrower than the vertex spacing aliases. This tool samples a patch of a body the same way (a regular grid of the
// level's mean spacing, split into triangles, vertex normals from the vertex heights) and draws it:
//   - "point": vertex values taken at the vertex, as PGTerrainMod does today;
//   - "band": vertex values averaged over a Gaussian footprint of sigma = 0.5 x spacing (band-limited to the level);
//   - "clipmap": colour and normal per pixel from a clipmap baked from the field around the vessel (a ground map);
//   - "ref": every pixel from the field itself (what the level would show if it had no limit).
// Outputs: top-down sheets per level, an attribution sheet (heights against colours), an oblique view from the in-game
// test's camera place with the level chosen like stock PQS (by distance from the vessel), and stats.txt (errors against
// the band-limited ideal, widths of the narrowest features, steep shares per level). Uses only the public Core API.
// Usage: dotnet run -c Release --project tools/research/LodPreview -- <outDir> [--star 6] [--body "PG 420.0.0-6 b"]
//        [--lat -24.79] [--lon 161.19] [--sector 420,0,0] [--oblique-only] [--no-oblique] [--kappa 0.5]
//        [--cam-alt 11472 --cam-back 16383 --cam-pitch 35 --vessel-alt 0 --tag name] [--clip-texel 16 --clip-size 1024]
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Systems;

internal static class Program
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // Duna is every solid planet slot's template (Core/Ksp/PoolTable.cs); research 15 §10: maxLevel 9 at 320 km.
    private const double TemplateRadiusM = 320_000;
    private const int TemplateMaxLevel = 9;
    private const int Segments = 14; // PQS.cacheSideVertCount 15 (research 15 §10)
    /// <summary>Gaussian footprint of a band-limited vertex, in vertex spacings (--kappa).</summary>
    private static double Kappa = 0.5;
    /// <summary>Oblique camera: height and distance back from the target and pitch (default: the in-game test's 20 km at 35 deg).</summary>
    private static double CamAlt = 20_000 * Math.Sin(35 * Math.PI / 180), CamBack = 20_000 * Math.Cos(35 * Math.PI / 180), CamPitchDeg = 35;
    /// <summary>Height of the active vessel above the ground at the target: stock LOD follows it (--vessel-alt).</summary>
    private static double VesselAlt;
    private static string Tag = "";

    private static int Main(string[] args)
    {
        if (args.Length < 1)
        {
            Console.Error.WriteLine("usage: LodPreview <outDir> [--star 6] [--body \"PG 420.0.0-6 b\"] [--lat -24.79] [--lon 161.19] [--sector 420,0,0] [--oblique-only] [--no-oblique]");
            return 2;
        }
        string outDir = args[0];
        int gm = Array.IndexOf(args, "--groundmap");
        if (gm > 0) return GroundMapViews.Run(outDir, gm + 1 < args.Length ? args[gm + 1] : null);
        int star = 6;
        string bodyName = "PG 420.0.0-6 b";
        double lat = -24.79, lon = 161.19;
        var sector = new SectorCoord(420, 0, 0);
        bool obliqueOnly = false, noOblique = false;
        for (int i = 1; i < args.Length; i++)
        {
            string a = args[i];
            string Next() => args[++i];
            switch (a)
            {
                case "--star": star = int.Parse(Next(), Inv); break;
                case "--body": bodyName = Next(); break;
                case "--lat": lat = double.Parse(Next(), Inv); break;
                case "--lon": lon = double.Parse(Next(), Inv); break;
                case "--sector":
                    int[] p = Next().Split(',').Select(s => int.Parse(s, Inv)).ToArray();
                    sector = new SectorCoord(p[0], p[1], p[2]);
                    break;
                case "--oblique-only": obliqueOnly = true; break;
                case "--no-oblique": noOblique = true; break;
                case "--kappa": Kappa = double.Parse(Next(), Inv); break;
                case "--cam-alt": CamAlt = double.Parse(Next(), Inv); break;
                case "--cam-back": CamBack = double.Parse(Next(), Inv); break;
                case "--cam-pitch": CamPitchDeg = double.Parse(Next(), Inv); break;
                case "--vessel-alt": VesselAlt = double.Parse(Next(), Inv); break;
                case "--tag": Tag = "-" + Next(); break;
                case "--clip-texel": Clipmap.T0 = double.Parse(Next(), Inv); break;
                case "--clip-size": Clipmap.Size = int.Parse(Next(), Inv); break;
                default: throw new ArgumentException("unknown option " + a);
            }
        }
        Directory.CreateDirectory(outDir);
        var log = new StringBuilder();
        void Say(string s)
        {
            Console.WriteLine(s);
            log.AppendLine(s);
        }

        SurfaceSpec spec = FindBody(sector, star, bodyName, Say);
        var field = new TerrainField(spec);
        double R = spec.RadiusM;
        int maxLevel = TemplateMaxLevel + (int)Math.Round(Math.Log(R / TemplateRadiusM, 2));
        Say($"body {bodyName}: {spec.Kind} {spec.Style}, radius {R / 1000:0.0} km, surface version {spec.Version}");
        Say($"landforms: {spec.Landforms}");
        foreach (LandformInfo m in field.PlacedLandforms)
            Say($"  {m.Kind} at lat {Deg(Math.Asin(m.Y)):0.00} lon {Deg(Math.Atan2(m.Z, m.X)):0.00}: {m.Detail}");
        Say($"PQS: template Duna (320 km, maxLevel 9) -> maxLevel {maxLevel} (log2 of the radius ratio, BodyReskinner.LevelShiftFor)");
        Say("vertex spacing per level (14 segments per quad; mean over a cube face = pi R / (28 * 2^L); face centre = R / (7 * 2^L), corners about 0.5 of the centre):");
        for (int L = maxLevel; L >= Math.Max(0, maxLevel - 8); L--)
            Say($"  level {L,2}: mean {Spacing(R, L):0.0} m, centre {R / (7 * Math.Pow(2, L)):0.0} m, quad edge about {Segments * Spacing(R, L) / 1000:0.00} km");

        Vec c = Dir(lat * Math.PI / 180, lon * Math.PI / 180);
        Frame(c, out Vec e, out Vec n);
        // The PQS grid follows the cube face, not north: turn the sample grid by an odd angle so nothing lines up by chance.
        double phi = 17 * Math.PI / 180;
        Vec A = e * Math.Cos(phi) + n * Math.Sin(phi), B = n * Math.Cos(phi) - e * Math.Sin(phi);
        var patch = new Patch(field, c, A, B, Spacing(R, maxLevel));

        if (!obliqueOnly)
        {
            TopDown(patch, maxLevel, outDir, Say);
        }
        if (!noOblique)
        {
            Oblique(field, c, A, B, maxLevel, outDir, Say);
        }
        File.WriteAllText(Path.Combine(outDir, $"stats{(obliqueOnly ? Tag : "")}.txt"), log.ToString());
        Console.WriteLine("wrote " + Path.GetFullPath(outDir));
        return 0;
    }

    internal static double Spacing(double radiusM, int level) => Math.PI * radiusM / (2 * Segments * Math.Pow(2, level));

    private static double Deg(double rad) => rad * 180 / Math.PI;

    internal static SurfaceSpec FindBody(SectorCoord sector, int starIndex, string name, Action<string> say)
    {
        GalaxyParameters p = GalaxyParameters.Default;
        var sectors = new SectorGenerator(0x92678FBC1719A9CBUL, p);
        var systems = new SystemGenerator(p);
        var mapper = new KspMapper(ScaleProfile.Stock, PoolLimits.Default);
        StarSystemData sys = systems.Generate(sectors.GenerateStar(sector, starIndex));
        MaterializeSpec ms = mapper.Map(sys);
        foreach (KspBodySpec b in ms.Bodies)
        {
            if (b.IsStar || !b.HasSolidSurface) continue;
            if ((b.DisplayName ?? "").Replace("^N", "") == name && b.Appearance?.Surface != null) return b.Appearance.Surface;
        }
        say("bodies in that system: " + string.Join(", ", ms.Bodies.Select(b => b.DisplayName)));
        throw new InvalidOperationException("no solid body called " + name);
    }

    // ---- the patch: a dense grid of field samples around a point ----

    /// <summary>
    /// A square patch on the tangent plane at <see cref="C"/>: grid axes A and B, dense spacing <see cref="Step"/> (an
    /// eighth of the max-level spacing) and <see cref="N"/> x <see cref="N"/> samples, so every level's vertices are
    /// dense samples.
    /// </summary>
    internal sealed class Patch
    {
        public const int Cells = 2048;
        public readonly int N = Cells + 1;
        public readonly double Step, R;
        public readonly Vec C, A, B;
        public readonly float[] H, Cr, Cg, Cb;

        public Patch(TerrainField f, Vec c, Vec a, Vec b, double maxLevelSpacing)
        {
            C = c;
            A = a;
            B = b;
            R = f.Spec.RadiusM;
            Step = maxLevelSpacing / 8;
            H = new float[N * N];
            Cr = new float[N * N];
            Cg = new float[N * N];
            Cb = new float[N * N];
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Parallel.For(0, N, j =>
            {
                for (int i = 0; i < N; i++)
                {
                    Vec d = DirAt(i, j);
                    SurfaceSample s = f.Sample(d.X, d.Y, d.Z);
                    int k = j * N + i;
                    H[k] = (float)s.Height;
                    Cr[k] = s.R;
                    Cg[k] = s.G;
                    Cb[k] = s.B;
                }
            });
            Console.WriteLine($"patch: {N}x{N} samples at {Step:0.00} m in {sw.Elapsed.TotalSeconds:0.0} s");
        }

        /// <summary>Metres from the centre along A and B of dense index (i, j).</summary>
        public double U(double i) => (i - Cells / 2.0) * Step;

        public Vec DirAt(double i, double j) => (C + (A * U(i) + B * U(j)) * (1 / R)).Normalized();
    }

    /// <summary>Vertex values of one level: heights, colours and normals (in A, B, up), point-sampled or band-limited.</summary>
    private sealed class Level
    {
        public int Stride, M; // dense cells per vertex spacing; vertices per side
        public double S;      // spacing, metres
        public float[] H = Array.Empty<float>(), Cr = Array.Empty<float>(), Cg = Array.Empty<float>(), Cb = Array.Empty<float>();
        public Vec[] Nrm = Array.Empty<Vec>();
    }

    private static Level MakeLevel(Patch p, int stride, bool band)
    {
        int m = Patch.Cells / stride + 1;
        var lv = new Level { Stride = stride, M = m, S = stride * p.Step, H = new float[m * m], Cr = new float[m * m], Cg = new float[m * m], Cb = new float[m * m] };
        double sigma = Kappa * stride; // dense cells
        int rad = (int)Math.Ceiling(2.5 * sigma);
        var w1 = new double[2 * rad + 1];
        for (int d = -rad; d <= rad; d++) w1[d + rad] = Math.Exp(-d * d / (2 * sigma * sigma));
        Parallel.For(0, m, vj =>
        {
            for (int vi = 0; vi < m; vi++)
            {
                int ci = vi * stride, cj = vj * stride, k = vj * m + vi;
                if (!band)
                {
                    int q = cj * p.N + ci;
                    lv.H[k] = p.H[q];
                    lv.Cr[k] = p.Cr[q];
                    lv.Cg[k] = p.Cg[q];
                    lv.Cb[k] = p.Cb[q];
                    continue;
                }
                double sw = 0, sh = 0, sr = 0, sg = 0, sb = 0;
                for (int dj = -rad; dj <= rad; dj++)
                {
                    int jj = Math.Clamp(cj + dj, 0, p.N - 1);
                    double wj = w1[dj + rad];
                    for (int di = -rad; di <= rad; di++)
                    {
                        int ii = Math.Clamp(ci + di, 0, p.N - 1), q = jj * p.N + ii;
                        double w = wj * w1[di + rad];
                        sw += w;
                        sh += w * p.H[q];
                        // Colours average in linear light, as a texture's mips (sRGB) would.
                        sr += w * ToLinear(p.Cr[q]);
                        sg += w * ToLinear(p.Cg[q]);
                        sb += w * ToLinear(p.Cb[q]);
                    }
                }
                lv.H[k] = (float)(sh / sw);
                lv.Cr[k] = (float)ToSrgb(sr / sw);
                lv.Cg[k] = (float)ToSrgb(sg / sw);
                lv.Cb[k] = (float)ToSrgb(sb / sw);
            }
        });
        lv.Nrm = new Vec[m * m];
        for (int vj = 0; vj < m; vj++)
            for (int vi = 0; vi < m; vi++)
            {
                int i0 = Math.Max(vi - 1, 0), i1 = Math.Min(vi + 1, m - 1), j0 = Math.Max(vj - 1, 0), j1 = Math.Min(vj + 1, m - 1);
                double gx = (lv.H[vj * m + i1] - lv.H[vj * m + i0]) / ((i1 - i0) * lv.S);
                double gy = (lv.H[j1 * m + vi] - lv.H[j0 * m + vi]) / ((j1 - j0) * lv.S);
                lv.Nrm[vj * m + vi] = new Vec(-gx, -gy, 1).Normalized();
            }
        return lv;
    }

    /// <summary>Barycentric lookup in the level's triangles at dense coordinates (gx, gy): vertex indices and weights.</summary>
    private static void Tri(Level lv, double gx, double gy, out int k0, out int k1, out int k2, out double w0, out double w1, out double w2)
    {
        double x = gx / lv.Stride, y = gy / lv.Stride;
        int i = Math.Clamp((int)Math.Floor(x), 0, lv.M - 2), j = Math.Clamp((int)Math.Floor(y), 0, lv.M - 2);
        double fx = x - i, fy = y - j;
        int m = lv.M;
        if (fx + fy <= 1)
        {
            k0 = j * m + i; k1 = j * m + i + 1; k2 = (j + 1) * m + i;
            w0 = 1 - fx - fy; w1 = fx; w2 = fy;
        }
        else
        {
            k0 = (j + 1) * m + i + 1; k1 = (j + 1) * m + i; k2 = j * m + i + 1;
            w0 = fx + fy - 1; w1 = 1 - fx; w2 = 1 - fy;
        }
    }

    // ---- lighting ----

    /// <summary>Sun 25 degrees up from the upper left of a top-down picture (A right, B up).</summary>
    private static readonly Vec SunTop = new Vec(-Math.Cos(25 * Math.PI / 180) * 0.7071, Math.Cos(25 * Math.PI / 180) * 0.7071, Math.Sin(25 * Math.PI / 180));

    internal static void Shade(double r, double g, double b, Vec nrm, Vec sun, out double or, out double og, out double ob)
    {
        double lambert = Math.Max(0, nrm.Dot(sun));
        double k = 0.08 + 1.1 * lambert / sun.Z * 0.7;
        or = ToSrgb(ToLinear(r) * k);
        og = ToSrgb(ToLinear(g) * k);
        ob = ToSrgb(ToLinear(b) * k);
    }

    // ---- top-down sheets and stats ----

    private static void TopDown(Patch p, int maxLevel, string outDir, Action<string> say)
    {
        const int Px = 1024; // 2 dense cells per pixel
        int scale = Patch.Cells / Px;
        say($"top-down: {Patch.Cells * p.Step / 1000:0.0} km square, {scale * p.Step:0.0} m per pixel, sun 25 deg up from the upper left");

        // Reference: the field per pixel (2x2 dense samples, shaded each, averaged).
        Image refImg = new Image(Px, Px);
        Parallel.For(0, Px, py =>
        {
            for (int px = 0; px < Px; px++)
            {
                double ar = 0, ag = 0, ab = 0;
                for (int sy = 0; sy < scale; sy++)
                    for (int sx = 0; sx < scale; sx++)
                    {
                        int i = Math.Clamp(px * scale + sx, 1, p.N - 2), j = Math.Clamp(p.N - 1 - (py * scale + sy), 1, p.N - 2);
                        int q = j * p.N + i;
                        double gx = (p.H[q + 1] - p.H[q - 1]) / (2 * p.Step), gy = (p.H[q + p.N] - p.H[q - p.N]) / (2 * p.Step);
                        Shade(p.Cr[q], p.Cg[q], p.Cb[q], new Vec(-gx, -gy, 1).Normalized(), SunTop, out double r, out double g, out double b);
                        ar += ToLinear(r); ag += ToLinear(g); ab += ToLinear(b);
                    }
                double inv = 1.0 / (scale * scale);
                refImg.Set(px, py, ToSrgb(ar * inv), ToSrgb(ag * inv), ToSrgb(ab * inv));
            }
        });
        Png.Write(Path.Combine(outDir, "topdown-ref.png"), refImg);

        // Levels: max level and three coarser ones (stride 8, 16, 32, 64 dense cells).
        var rows = new List<(int level, Image point, Image band)>();
        var widths = FeatureWidths(p);
        say(widths);
        say("dense field (" + p.Step.ToString("0.0", Inv) + " m): " + SteepShares(p, null));
        for (int k = 0; k <= 4; k++)
        {
            int stride = 8 << k;
            Level pt = MakeLevel(p, stride, false), bl = MakeLevel(p, stride, true);
            Image a = RenderLevel(p, pt, pt, Px), b = RenderLevel(p, bl, bl, Px);
            Png.Write(Path.Combine(outDir, $"topdown-L{maxLevel - k}-point.png"), a);
            Png.Write(Path.Combine(outDir, $"topdown-L{maxLevel - k}-band.png"), b);
            rows.Add((maxLevel - k, a, b));
            Errors(p, pt, bl, maxLevel - k, say);
            say($"  level {maxLevel - k} mesh: " + SteepShares(p, pt));
            if (k == 2)
            {
                // Attribution at this level: band-limited heights with point-sampled colours, and the other way round.
                Image hb = RenderLevel(p, bl, pt, Px), cb = RenderLevel(p, pt, bl, Px);
                Png.Write(Path.Combine(outDir, $"topdown-L{maxLevel - k}-bandheight-pointcolour.png"), hb);
                Png.Write(Path.Combine(outDir, $"topdown-L{maxLevel - k}-pointheight-bandcolour.png"), cb);
                Image sheet = Sheet(new[] { a, hb, cb, b }, 2, 512);
                Png.Write(Path.Combine(outDir, $"sheet-attribution-L{maxLevel - k}.png"), sheet);
            }
        }
        // Sheet: reference, then per level point | band (half size).
        var cells = new List<Image> { refImg, refImg };
        foreach (var r in rows) { cells.Add(r.point); cells.Add(r.band); }
        Png.Write(Path.Combine(outDir, "sheet-levels.png"), Sheet(cells.ToArray(), 2, 512));
        // A zoomed crop (the centre quarter) at full resolution for levels max-1..max-3.
        var crops = new List<Image> { Crop(refImg, 4) };
        foreach (var r in rows.Skip(1).Take(3)) { crops.Add(Crop(r.point, 4)); crops.Add(Crop(r.band, 4)); }
        Png.Write(Path.Combine(outDir, "sheet-crop.png"), Sheet(crops.ToArray(), 1 + 0, 512, columns: 7));
    }

    private static Image Crop(Image src, int div)
    {
        int w = src.Width / div * 2, h = src.Height / div * 2, x0 = (src.Width - w) / 2, y0 = (src.Height - h) / 2;
        var img = new Image(w, h);
        for (int y = 0; y < h; y++)
            Buffer.BlockCopy(src.Rgb, ((y0 + y) * src.Width + x0) * 3, img.Rgb, y * w * 3, w * 3);
        return img;
    }

    /// <summary>Pictures in a grid (each scaled to <paramref name="cell"/> pixels wide by sampling), numbered from 1.</summary>
    internal static Image Sheet(Image[] imgs, int columnsIfAuto, int cell, int columns = 0)
    {
        int cols = columns > 0 ? columns : columnsIfAuto;
        int rowsN = (imgs.Length + cols - 1) / cols;
        int ch = (int)Math.Round(cell * (double)imgs[0].Height / imgs[0].Width);
        var sheet = new Image(cols * (cell + 4) + 4, rowsN * (ch + 4) + 4);
        for (int k = 0; k < imgs.Length; k++)
        {
            int x0 = 4 + (k % cols) * (cell + 4), y0 = 4 + (k / cols) * (ch + 4);
            Image s = imgs[k];
            for (int y = 0; y < ch; y++)
                for (int x = 0; x < cell; x++)
                {
                    // Box filter from the source.
                    int sx0 = x * s.Width / cell, sx1 = Math.Max(sx0 + 1, (x + 1) * s.Width / cell);
                    int sy0 = y * s.Height / ch, sy1 = Math.Max(sy0 + 1, (y + 1) * s.Height / ch);
                    double r = 0, g = 0, b = 0;
                    int cnt = 0;
                    for (int yy = sy0; yy < sy1; yy++)
                        for (int xx = sx0; xx < sx1; xx++)
                        {
                            int i = (yy * s.Width + xx) * 3;
                            r += ToLinear(s.Rgb[i] / 255.0); g += ToLinear(s.Rgb[i + 1] / 255.0); b += ToLinear(s.Rgb[i + 2] / 255.0);
                            cnt++;
                        }
                    sheet.Set(x0 + x, y0 + y, ToSrgb(r / cnt), ToSrgb(g / cnt), ToSrgb(b / cnt));
                }
            sheet.DrawNumber(x0 + 4, y0 + 4, k + 1, 3);
        }
        return sheet;
    }

    /// <summary>A top-down picture of a level: heights (normals) from <paramref name="geo"/>, colours from <paramref name="col"/>.</summary>
    private static Image RenderLevel(Patch p, Level geo, Level col, int px)
    {
        var img = new Image(px, px);
        int scale = Patch.Cells / px;
        Parallel.For(0, px, py =>
        {
            for (int x = 0; x < px; x++)
            {
                double ar = 0, ag = 0, ab = 0;
                for (int sy = 0; sy < scale; sy++)
                    for (int sx = 0; sx < scale; sx++)
                    {
                        double gx = x * scale + sx + 0.5, gy = Patch.Cells - (py * scale + sy + 0.5);
                        Tri(geo, gx, gy, out int k0, out int k1, out int k2, out double w0, out double w1, out double w2);
                        Vec nn = (geo.Nrm[k0] * w0 + geo.Nrm[k1] * w1 + geo.Nrm[k2] * w2).Normalized();
                        Tri(col, gx, gy, out k0, out k1, out k2, out w0, out w1, out w2);
                        double r = col.Cr[k0] * w0 + col.Cr[k1] * w1 + col.Cr[k2] * w2;
                        double g = col.Cg[k0] * w0 + col.Cg[k1] * w1 + col.Cg[k2] * w2;
                        double b = col.Cb[k0] * w0 + col.Cb[k1] * w1 + col.Cb[k2] * w2;
                        Shade(r, g, b, nn, SunTop, out r, out g, out b);
                        ar += ToLinear(r); ag += ToLinear(g); ab += ToLinear(b);
                    }
                double inv = 1.0 / (scale * scale);
                img.Set(x, py, ToSrgb(ar * inv), ToSrgb(ag * inv), ToSrgb(ab * inv));
            }
        });
        return img;
    }

    /// <summary>
    /// Share of the patch the ground shader would call steep (its slope input 1 - dot(up, normal) over _SteepStart 0.12
    /// and _SteepEnd 0.3, PGTerrainPQS.shader), from the level's interpolated normals; null level: the dense field.
    /// </summary>
    private static string SteepShares(Patch p, Level? lv)
    {
        long n = 0, over12 = 0, over30 = 0;
        object gate = new object();
        Parallel.For(0, (p.N - 2) / 2, jj =>
        {
            long a = 0, b = 0, c = 0;
            int j = 1 + jj * 2;
            for (int i = 1; i < p.N - 1; i += 2)
            {
                double nz;
                if (lv == null)
                {
                    int q = j * p.N + i;
                    double gx = (p.H[q + 1] - p.H[q - 1]) / (2 * p.Step), gy = (p.H[q + p.N] - p.H[q - p.N]) / (2 * p.Step);
                    nz = 1 / Math.Sqrt(1 + gx * gx + gy * gy);
                }
                else
                {
                    Tri(lv, i, j, out int k0, out int k1, out int k2, out double w0, out double w1, out double w2);
                    nz = (lv.Nrm[k0] * w0 + lv.Nrm[k1] * w1 + lv.Nrm[k2] * w2).Normalized().Z;
                }
                double s = 1 - nz;
                a++;
                if (s > 0.12) b++;
                if (s > 0.3) c++;
            }
            lock (gate) { n += a; over12 += b; over30 += c; }
        });
        return $"steep input over 0.12 on {100.0 * over12 / n:0.00} % of the patch, over 0.3 on {100.0 * over30 / n:0.00} %";
    }

    /// <summary>
    /// Errors of the point-sampled and band-limited meshes against the band-limited ideal (the dense field blurred by the
    /// same Gaussian), over the dense grid away from the edges: heights in metres, colour in 0-255 steps of the largest
    /// channel, slope angle in degrees.
    /// </summary>
    private static void Errors(Patch p, Level pt, Level bl, int level, Action<string> say)
    {
        double sigma = Kappa * pt.Stride;
        int rad = (int)Math.Ceiling(2.5 * sigma), margin = rad + pt.Stride;
        // The ideal: separable blur of the dense grid, on a sub-grid (every 4th cell) to keep it quick.
        int sub = 4;
        var w1 = new double[2 * rad + 1];
        double ws = 0;
        for (int d = -rad; d <= rad; d++) ws += w1[d + rad] = Math.Exp(-d * d / (2 * sigma * sigma));
        for (int d = 0; d < w1.Length; d++) w1[d] /= ws;
        float[] Blur(float[] src)
        {
            var tmp = new float[p.N * p.N];
            Parallel.For(0, p.N, j =>
            {
                for (int i = 0; i < p.N; i++)
                {
                    double s = 0;
                    for (int d = -rad; d <= rad; d++) s += w1[d + rad] * src[j * p.N + Math.Clamp(i + d, 0, p.N - 1)];
                    tmp[j * p.N + i] = (float)s;
                }
            });
            var dst = new float[p.N * p.N];
            Parallel.For(0, p.N, j =>
            {
                for (int i = 0; i < p.N; i++)
                {
                    double s = 0;
                    for (int d = -rad; d <= rad; d++) s += w1[d + rad] * tmp[Math.Clamp(j + d, 0, p.N - 1) * p.N + i];
                    dst[j * p.N + i] = (float)s;
                }
            });
            return dst;
        }
        float[] ih = Blur(p.H), ir = Blur(p.Cr), ig = Blur(p.Cg), ib = Blur(p.Cb);
        double[] sum = new double[6], max = new double[6];
        long count = 0;
        object gate = new object();
        Parallel.For(0, (p.N - 2 * margin) / sub, jj =>
        {
            double[] s = new double[6], mx = new double[6];
            int j = margin + jj * sub;
            for (int i = margin; i < p.N - margin; i += sub)
            {
                int q = j * p.N + i;
                double idealC = Math.Max(ir[q], Math.Max(ig[q], ib[q]));
                double gxI = (ih[q + 1] - ih[q - 1]) / (2 * p.Step), gyI = (ih[q + p.N] - ih[q - p.N]) / (2 * p.Step);
                Vec nI = new Vec(-gxI, -gyI, 1).Normalized();
                for (int m = 0; m < 2; m++)
                {
                    Level lv = m == 0 ? pt : bl;
                    Tri(lv, i, j, out int k0, out int k1, out int k2, out double w0, out double w1b, out double w2);
                    double h = lv.H[k0] * w0 + lv.H[k1] * w1b + lv.H[k2] * w2;
                    double cr = lv.Cr[k0] * w0 + lv.Cr[k1] * w1b + lv.Cr[k2] * w2;
                    double cg = lv.Cg[k0] * w0 + lv.Cg[k1] * w1b + lv.Cg[k2] * w2;
                    double cb = lv.Cb[k0] * w0 + lv.Cb[k1] * w1b + lv.Cb[k2] * w2;
                    Vec nn = (lv.Nrm[k0] * w0 + lv.Nrm[k1] * w1b + lv.Nrm[k2] * w2).Normalized();
                    double eh = Math.Abs(h - ih[q]);
                    double ec = 255 * Math.Max(Math.Abs(cr - ir[q]), Math.Max(Math.Abs(cg - ig[q]), Math.Abs(cb - ib[q])));
                    double en = Math.Acos(Math.Clamp(nn.Dot(nI), -1, 1)) * 180 / Math.PI;
                    s[m * 3] += eh * eh; s[m * 3 + 1] += ec * ec; s[m * 3 + 2] += en * en;
                    mx[m * 3] = Math.Max(mx[m * 3], eh); mx[m * 3 + 1] = Math.Max(mx[m * 3 + 1], ec); mx[m * 3 + 2] = Math.Max(mx[m * 3 + 2], en);
                }
                _ = idealC;
            }
            lock (gate)
            {
                for (int k = 0; k < 6; k++) { sum[k] += s[k]; max[k] = Math.Max(max[k], mx[k]); }
                count += (p.N - 2 * margin + sub - 1) / sub;
            }
        });
        string F(int k) => $"rms {Math.Sqrt(sum[k] / count):0.0}, max {max[k]:0.0}";
        say($"level {level} (spacing {pt.S:0} m) against the band-limited ideal: point-sampled: height {F(0)} m, colour {F(1)} /255, normal {F(2)} deg; " +
            $"band-limited: height {F(3)} m, colour {F(4)} /255, normal {F(5)} deg");
    }

    /// <summary>
    /// Widths of the narrowest features along the grid rows: steep zones (slope over 0.5) and colour edges (luminance
    /// change over 0.08 within the run), as the change across the run over its steepest gradient (a ramp's length).
    /// </summary>
    private static string FeatureWidths(Patch p)
    {
        var steep = new ConcurrentBag<double>();
        var edges = new ConcurrentBag<double>();
        Parallel.For(0, p.N / 4, jj =>
        {
            int j = jj * 4;
            // Heights: runs where the slope is over 0.5.
            int i = 1;
            while (i < p.N - 1)
            {
                double Slope(int x) => Math.Abs(p.H[j * p.N + x + 1] - p.H[j * p.N + x - 1]) / (2 * p.Step);
                if (Slope(i) <= 0.5) { i++; continue; }
                int start = i;
                double peak = 0;
                while (i < p.N - 1 && Slope(i) > 0.25) { peak = Math.Max(peak, Slope(i)); i++; }
                double rise = Math.Abs(p.H[j * p.N + i] - p.H[j * p.N + start]);
                if (rise > 5) steep.Add(rise / peak);
            }
            // Colours: luminance ramps.
            double Lum(int x) { int q = j * p.N + x; return 0.3 * p.Cr[q] + 0.59 * p.Cg[q] + 0.11 * p.Cb[q]; }
            i = 1;
            while (i < p.N - 1)
            {
                double G(int x) => Math.Abs(Lum(x + 1) - Lum(x - 1)) / (2 * p.Step);
                double g0 = G(i);
                if (g0 < 0.0004) { i++; continue; } // under 0.04 per 100 m
                int start = i;
                double peak = 0;
                while (i < p.N - 1 && G(i) > 0.0002) { peak = Math.Max(peak, G(i)); i++; }
                double change = Math.Abs(Lum(i) - Lum(start));
                if (change > 0.08) edges.Add(change / peak);
            }
        });
        string Pct(ConcurrentBag<double> bag)
        {
            if (bag.IsEmpty) return "none";
            double[] a = bag.OrderBy(x => x).ToArray();
            double Q(double f) => a[Math.Min(a.Length - 1, (int)(f * a.Length))];
            return $"{a.Length} found; width 10% {Q(0.1):0} m, 25% {Q(0.25):0} m, median {Q(0.5):0} m, 75% {Q(0.75):0} m";
        }
        return $"feature widths along the patch rows (every 4th): steep zones (slope > 0.5): {Pct(steep)}\n" +
               $"  colour edges (luminance change > 0.08): {Pct(edges)}";
    }

    // ---- oblique view from the in-game camera place ----

    /// <summary>
    /// Vertices of a level on the tangent plane at the target, made on demand: point-sampled or band-limited by a 5 x 5
    /// Gaussian quadrature (sigma = 0.5 spacing).
    /// </summary>
    internal sealed class LazyLevel
    {
        private readonly TerrainField f;
        private readonly Vec c, a, b;
        private readonly double r;
        public readonly double S;
        private readonly bool band;
        private readonly ConcurrentDictionary<long, float[]> cache = new ConcurrentDictionary<long, float[]>();

        public LazyLevel(TerrainField f, Vec c, Vec a, Vec b, double s, bool band)
        {
            this.f = f; this.c = c; this.a = a; this.b = b; r = f.Spec.RadiusM; S = s; this.band = band;
        }

        private static long Key(long i, long j) => (i + (1L << 30)) << 32 | (uint)(j + (1L << 30));

        /// <summary>h, r, g, b of vertex (i, j).</summary>
        public float[] V(long i, long j) => cache.GetOrAdd(Key(i, j), _ => Make(i, j));

        private float[] Make(long i, long j)
        {
            double u = i * S, v = j * S;
            if (!band)
            {
                Vec d = (c + (a * u + b * v) * (1 / r)).Normalized();
                SurfaceSample s = f.Sample(d.X, d.Y, d.Z);
                return new[] { (float)s.Height, s.R, s.G, s.B };
            }
            double sigma = Kappa * S, step = 0.8 * sigma, sw = 0, sh = 0, sr = 0, sg = 0, sb = 0;
            for (int dj = -2; dj <= 2; dj++)
                for (int di = -2; di <= 2; di++)
                {
                    double w = Math.Exp(-(di * di + dj * dj) * step * step / (2 * sigma * sigma));
                    Vec d = (c + (a * (u + di * step) + b * (v + dj * step)) * (1 / r)).Normalized();
                    SurfaceSample s = f.Sample(d.X, d.Y, d.Z);
                    sw += w; sh += w * s.Height; sr += w * ToLinear(s.R); sg += w * ToLinear(s.G); sb += w * ToLinear(s.B);
                }
            return new[] { (float)(sh / sw), (float)ToSrgb(sr / sw), (float)ToSrgb(sg / sw), (float)ToSrgb(sb / sw) };
        }

        public Vec Normal(long i, long j)
        {
            double gx = (V(i + 1, j)[0] - V(i - 1, j)[0]) / (2 * S), gy = (V(i, j + 1)[0] - V(i, j - 1)[0]) / (2 * S);
            return new Vec(-gx, -gy, 1).Normalized();
        }

        /// <summary>Height, colour and normal (in a, b, up) at tangent-plane metres (u, v), linear over the level's triangles.</summary>
        public void At(double u, double v, out double h, out double cr, out double cg, out double cb, out Vec nrm)
        {
            double x = u / S, y = v / S;
            long i = (long)Math.Floor(x), j = (long)Math.Floor(y);
            double fx = x - i, fy = y - j;
            long i0, j0, i1, j1, i2, j2;
            double w0, w1, w2;
            if (fx + fy <= 1) { i0 = i; j0 = j; i1 = i + 1; j1 = j; i2 = i; j2 = j + 1; w0 = 1 - fx - fy; w1 = fx; w2 = fy; }
            else { i0 = i + 1; j0 = j + 1; i1 = i; j1 = j + 1; i2 = i + 1; j2 = j; w0 = fx + fy - 1; w1 = 1 - fx; w2 = 1 - fy; }
            float[] p0 = V(i0, j0), p1 = V(i1, j1), p2 = V(i2, j2);
            h = p0[0] * w0 + p1[0] * w1 + p2[0] * w2;
            cr = p0[1] * w0 + p1[1] * w1 + p2[1] * w2;
            cg = p0[2] * w0 + p1[2] * w1 + p2[2] * w2;
            cb = p0[3] * w0 + p1[3] * w1 + p2[3] * w2;
            nrm = (Normal(i0, j0) * w0 + Normal(i1, j1) * w1 + Normal(i2, j2) * w2).Normalized();
        }
    }

    /// <summary>
    /// A clipmap around the target: level k has <see cref="Size"/> x <see cref="Size"/> texels of <see cref="T0"/> x 2^k
    /// metres centred on the target (--clip-texel, --clip-size);
    /// each texel holds colour and height averaged over 2 x 2 field samples (box filter); normals come from the texel
    /// heights; lookups are bilinear in the finest level that covers the point. Stands for colour, normal and material
    /// maps baked on a worker from the field around the vessel.
    /// </summary>
    private sealed class Clipmap
    {
        public static double T0 = 16;
        public static int Size = 1024;
        private static int Half => Size / 2;
        private readonly TerrainField f;
        private readonly Vec c, a, b;
        private readonly double r;
        private readonly ConcurrentDictionary<(int, long, long), float[]> cache = new ConcurrentDictionary<(int, long, long), float[]>();

        public Clipmap(TerrainField f, Vec c, Vec a, Vec b)
        {
            this.f = f; this.c = c; this.a = a; this.b = b; r = f.Spec.RadiusM;
        }

        private float[] Texel(int k, long i, long j) => cache.GetOrAdd((k, i, j), key =>
        {
            double t = T0 * (1 << key.Item1), u0 = (key.Item2 + 0.5) * t, v0 = (key.Item3 + 0.5) * t;
            double sh = 0, sr = 0, sg = 0, sb = 0;
            for (int q = 0; q < 4; q++)
            {
                double u = u0 + ((q & 1) - 0.5) * 0.5 * t, v = v0 + ((q >> 1) - 0.5) * 0.5 * t;
                Vec d = (c + (a * u + b * v) * (1 / r)).Normalized();
                SurfaceSample s = f.Sample(d.X, d.Y, d.Z);
                sh += s.Height; sr += ToLinear(s.R); sg += ToLinear(s.G); sb += ToLinear(s.B);
            }
            return new[] { (float)(sh / 4), (float)ToSrgb(sr / 4), (float)ToSrgb(sg / 4), (float)ToSrgb(sb / 4) };
        });

        private Vec TexelNormal(int k, long i, long j)
        {
            double t = T0 * (1 << k);
            double gx = (Texel(k, i + 1, j)[0] - Texel(k, i - 1, j)[0]) / (2 * t), gy = (Texel(k, i, j + 1)[0] - Texel(k, i, j - 1)[0]) / (2 * t);
            return new Vec(-gx, -gy, 1).Normalized();
        }

        public void At(double u, double v, out double cr, out double cg, out double cb, out Vec nrm)
        {
            int k = 0;
            while (Math.Max(Math.Abs(u), Math.Abs(v)) > 0.95 * Half * T0 * (1 << k) && k < 12) k++;
            double t = T0 * (1 << k), x = u / t - 0.5, y = v / t - 0.5;
            long i = (long)Math.Floor(x), j = (long)Math.Floor(y);
            double fx = x - i, fy = y - j;
            cr = cg = cb = 0;
            Vec n = new Vec(0, 0, 0);
            for (int q = 0; q < 4; q++)
            {
                long ii = i + (q & 1), jj = j + (q >> 1);
                double w = ((q & 1) == 1 ? fx : 1 - fx) * ((q >> 1) == 1 ? fy : 1 - fy);
                float[] p = Texel(k, ii, jj);
                cr += w * p[1]; cg += w * p[2]; cb += w * p[3];
                n = n + TexelNormal(k, ii, jj) * w;
            }
            nrm = n.Normalized();
        }
    }

    /// <summary>KSP's terrain detail preset "High": minDetailDistance 8 (acs/PQSCache.cs:620-669); subdivisionThreshold 1.</summary>
    private const double MinDetailDistance = 8;

    /// <summary>
    /// The leaf level of the quad holding tangent-plane point (u, v) metres from the target (the active vessel), as stock
    /// PQS picks it (acs/PQ.cs:397-398, 555-590; acs/PQS.cs:1137): a level-L quad subdivides while
    /// 1.3 x (arc distance from the target to the quad centre) + (target height above ground) is under
    /// R x minDetailDistance / 2^L; minLevel 2. Quads are squares of the level's mean edge on a lattice through the target.
    /// </summary>
    internal static int LevelAt(double u, double v, double radius, int maxLevel, double targetHeight)
    {
        for (int L = 2; L < maxLevel; L++)
        {
            double q = Segments * Spacing(radius, L);
            double cu = (Math.Floor(u / q) + 0.5) * q, cv = (Math.Floor(v / q) + 0.5) * q;
            double g = 1.3 * Math.Sqrt(cu * cu + cv * cv) + targetHeight;
            if (g >= radius * MinDetailDistance / Math.Pow(2, L)) return L;
        }
        return maxLevel;
    }

    private static void Oblique(TerrainField f, Vec target, Vec A, Vec B, int maxLevel, string outDir, Action<string> say)
    {
        double R = f.Spec.RadiusM;
        // Default: the in-game camera (tools/ingame/b6landforms4.py), 20 km from the rover, pitched 35 deg down: 11.5 km up,
        // 16.4 km back.
        double pitch = CamPitchDeg * Math.PI / 180, alt = CamAlt, back = CamBack;
        Vec up = target;
        Frame(target, out Vec e, out Vec n);
        double heading = 40 * Math.PI / 180;
        Vec fwd = (n * Math.Cos(heading) + e * Math.Sin(heading)).Normalized();
        int W = 1280, H = 720;
        say($"oblique{Tag}: camera {alt / 1000:0.0} km above the target, {back / 1000:0.0} km back, pitched {CamPitchDeg:0} deg down, heading 40 deg, 60 deg vertical field of view, {W}x{H}; vessel {VesselAlt / 1000:0.0} km above the target (drives the LOD)");
        var levelsPoint = new Dictionary<int, LazyLevel>();
        var levelsBand = new Dictionary<int, LazyLevel>();
        for (int L = 0; L <= maxLevel; L++)
        {
            levelsPoint[L] = new LazyLevel(f, target, A, B, Spacing(R, L), false);
            levelsBand[L] = new LazyLevel(f, target, A, B, Spacing(R, L), true);
        }
        // Which level at which ground distance from the landed rover (stock LOD follows the vessel, not the camera).
        say("  level by ground distance from the landed rover (High preset), and the camera's pixel size there:");
        foreach (double d in new[] { 1000.0, 4000, 7000, 10000, 16400, 25000, 35000, 50000, 70000 })
        {
            int L = LevelAt(d * 0.7071, d * 0.7071, R, maxLevel, 0);
            double camDist = Math.Sqrt(alt * alt + (d - back) * (d - back));
            say($"    {d / 1000:0.#} km: level {L}, vertex spacing {Spacing(R, L):0} m; camera {camDist / 1000:0.0} km away, {camDist * 2 * Math.Tan(30 * Math.PI / 180) / H:0} m per pixel across");
        }
        say("  level directly under a vessel flying at altitude A (the camera near it):");
        foreach (double a in new[] { 1000.0, 2000, 5000, 10000, 20000, 40000 })
        {
            int L = LevelAt(0, 0, R, maxLevel, a);
            say($"    A {a / 1000:0} km: level {L}, vertex spacing {Spacing(R, L):0} m, {a * 2 * Math.Tan(30 * Math.PI / 180) / 1080:0.0} m per pixel at 1080p looking straight down");
        }
        double hT = f.Height(target.X, target.Y, target.Z);
        var clip = new Clipmap(f, target, A, B);
        Image Render(int mode)
        {
            // mode 0: reference (field per sample), 1: point-sampled levels, 2: band-limited levels,
            // 3: band-limited geometry with colour and normal per sample (what per-pixel materials or a baked map add),
            // 4: band-limited geometry with colour and normal from the clipmap, 5: today's geometry with the clipmap.
            var img = new Image(W, H);
            double focal = H / (2 * Math.Tan(30 * Math.PI / 180));
            Vec right = Cross(fwd, up);
            double camH = hT + alt;
            Vec sunLocal = new Vec(Math.Sin(-50 * Math.PI / 180) * Math.Cos(30 * Math.PI / 180), Math.Cos(-50 * Math.PI / 180) * Math.Cos(30 * Math.PI / 180), Math.Sin(30 * Math.PI / 180));
            Vec sunW = (right * sunLocal.X + fwd * sunLocal.Y + up * sunLocal.Z).Normalized();
            // In A, B, up: the sun for normals given in the tangent frame.
            Vec sunT = new Vec(sunW.Dot(A), sunW.Dot(B), sunW.Dot(up));
            double pitchV = pitch; // camera looks at the target
            double cp = Math.Cos(pitchV), sp = Math.Sin(pitchV);
            Parallel.For(0, W, col =>
            {
                double tx = (col + 0.5 - W / 2.0) / focal;
                int ybuf = H;
                double zNear = 200, zFar = 90_000;
                for (double z = zNear; z < zFar && ybuf > 0;)
                {
                    double step = Math.Max(z * 0.002, 4);
                    // Ground point z metres ahead along fwd from the camera's foot; sideways by the column's ray at the
                    // depth a flat ground point there has.
                    double side = tx * (z * cp + (camH - hT) * sp);
                    Vec off = right * side + fwd * (z - back);
                    double u = off.Dot(A), v = off.Dot(B);
                    double h, cr, cg, cb;
                    Vec nrm;
                    if (mode == 0)
                    {
                        Vec d = (target + off * (1 / R)).Normalized();
                        SurfaceSample s = f.Sample(d.X, d.Y, d.Z);
                        h = s.Height; cr = s.R; cg = s.G; cb = s.B;
                        nrm = FieldNormal(f, target, A, B, u, v, Math.Max(step, 8));
                    }
                    else
                    {
                        int L = LevelAt(u, v, R, maxLevel, VesselAlt);
                        LazyLevel lv = mode == 1 || mode == 5 ? levelsPoint[L] : levelsBand[L];
                        lv.At(u, v, out h, out cr, out cg, out cb, out nrm);
                        if (mode >= 4) clip.At(u, v, out cr, out cg, out cb, out nrm);
                        if (mode == 3)
                        {
                            Vec d = (target + off * (1 / R)).Normalized();
                            SurfaceSample s = f.Sample(d.X, d.Y, d.Z);
                            cr = s.R; cg = s.G; cb = s.B;
                            nrm = FieldNormal(f, target, A, B, u, v, Math.Max(step, 8));
                        }
                    }
                    double drop = (z * z + side * side) / (2 * R);
                    // Project: camera at height camH, looking down by pitch toward fwd.
                    double dy = h - drop - camH, dz = z; // relative to the camera (forward z, up dy)
                    double zc = dz * cp - dy * sp;   // depth along the view axis
                    double yc = dz * sp + dy * cp;   // up in the camera frame
                    if (zc > 1)
                    {
                        double y = H / 2.0 - yc / zc * focal;
                        int yi = (int)Math.Ceiling(y);
                        if (yi < ybuf)
                        {
                            Shade(cr, cg, cb, nrm, sunT, out double r, out double g, out double b);
                            for (int yy = Math.Max(0, yi); yy < ybuf; yy++) img.Set(col, yy, r, g, b);
                            ybuf = Math.Max(0, yi);
                        }
                    }
                    z += step;
                }
                for (int yy = 0; yy < ybuf; yy++) img.Set(col, yy, 0.55, 0.5, 0.45);
            });
            return img;
        }
        var names = new[] { "ref", "point", "band", "band-perpixel", "band-clipmap", "point-clipmap" };
        var imgs = new Image[names.Length];
        for (int m = 0; m < names.Length; m++)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            imgs[m] = Render(m);
            Png.Write(Path.Combine(outDir, $"oblique{Tag}-{names[m]}.png"), imgs[m]);
            Console.WriteLine($"oblique {names[m]} in {sw.Elapsed.TotalSeconds:0.0} s");
        }
        // 1 today, 2 band-limited, 3 band-limited + clipmap, 4 today's geometry + clipmap, 5 band-limited + per pixel, 6 reference.
        Png.Write(Path.Combine(outDir, $"sheet-oblique{Tag}.png"), Sheet(new[] { imgs[1], imgs[2], imgs[4], imgs[5], imgs[3], imgs[0] }, 2, 640));
    }

    internal static Vec FieldNormal(TerrainField f, Vec c, Vec A, Vec B, double u, double v, double eps)
    {
        double R = f.Spec.RadiusM;
        double H(double uu, double vv)
        {
            Vec d = (c + (A * uu + B * vv) * (1 / R)).Normalized();
            return f.Height(d.X, d.Y, d.Z);
        }
        double gx = (H(u + eps, v) - H(u - eps, v)) / (2 * eps), gy = (H(u, v + eps) - H(u, v - eps)) / (2 * eps);
        return new Vec(-gx, -gy, 1).Normalized();
    }

    // ---- small maths ----

    internal static Vec Dir(double lat, double lon) => new Vec(Math.Cos(lat) * Math.Cos(lon), Math.Sin(lat), Math.Cos(lat) * Math.Sin(lon));

    internal static void Frame(Vec d, out Vec east, out Vec north)
    {
        double r = Math.Sqrt(d.X * d.X + d.Z * d.Z);
        east = new Vec(-d.Z / r, 0, d.X / r);
        north = new Vec(-d.Y * d.X / r, r, -d.Y * d.Z / r);
    }

    internal static Vec Cross(Vec a, Vec b) => new Vec(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);

    internal static double ToLinear(double c) => Math.Pow(Math.Clamp(c, 0, 1), 2.2);
    internal static double ToSrgb(double c) => Math.Pow(Math.Clamp(c, 0, 1), 1 / 2.2);
}

internal readonly struct Vec
{
    public readonly double X, Y, Z;

    public Vec(double x, double y, double z)
    {
        X = x;
        Y = y;
        Z = z;
    }

    public static Vec operator +(Vec a, Vec b) => new Vec(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static Vec operator -(Vec a, Vec b) => new Vec(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static Vec operator *(Vec a, double k) => new Vec(a.X * k, a.Y * k, a.Z * k);
    public double Dot(Vec b) => X * b.X + Y * b.Y + Z * b.Z;
    public Vec Normalized() => this * (1 / Math.Sqrt(Dot(this)));
}
