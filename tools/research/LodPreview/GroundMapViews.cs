// Texture plan step 2 previews (docs/texture-plan.md §5): the Core ground map (GroundMap, GroundMapWindows) baked around
// the in-game test spots of four world types and drawn per pixel over today's PQS geometry, from the in-game test's
// camera place, next to today's look and the per-pixel reference; plus a top-down map of the material weights. Also
// times the bake per level on this machine's .NET (GoldenCheck --bench-groundmap does the same under Mono).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Surface;

internal static class GroundMapViews
{
    private sealed class Target
    {
        public Target(string tag, int star, string body, double lat, double lon)
        {
            Tag = tag;
            Star = star;
            Body = body;
            Lat = lat;
            Lon = lon;
        }

        public readonly string Tag, Body;
        public readonly int Star;
        public readonly double Lat, Lon;
    }

    // The in-game spots of tools/ingame/texbaseline.py (the lava world's day side, its lake being on the night side).
    private static readonly Target[] Targets =
    {
        new Target("mesa", 6, "PG 420.0.0-6 b", -24.7891, 161.1907),
        new Target("crater", 6, "PG 420.0.0-6 d II", 13.86, -10.79),
        new Target("ice", 8, "Jeivon", -42.4523, 9.2341),
        new Target("lava", 31, "PG 420.0.0-31 b", 51.0, -10.6166),
    };

    private static readonly (string Name, GroundMapSettings S)[] Configs =
    {
        ("512x8m", new GroundMapSettings(512, 8, 8, 2)),
        ("1024x16m", new GroundMapSettings(1024, 16, 7, 2)),
        ("1024x8m", new GroundMapSettings(1024, 8, 8, 2)),
        ("512x8m-point", new GroundMapSettings(512, 8, 8, 99)),
    };

    /// <summary>A baked set of windows around one spot, as the shader would hold them.</summary>
    private sealed class Baked
    {
        public GroundMapSettings S = null!;
        public int Face;
        public double R;
        public int[] I0 = Array.Empty<int>(), J0 = Array.Empty<int>();
        public byte[][] Colour = Array.Empty<byte[]>(), Normal = Array.Empty<byte[]>(), Weights = Array.Empty<byte[]>();
        public double[] LevelMs = Array.Empty<double>();
        public long[] LevelSamples = Array.Empty<long>();

        /// <summary>Colour (0-1), planet-axes normal and weights at direction d from the finest level holding it; false outside.</summary>
        public bool Lookup(Vec d, out double r, out double g, out double b, out Vec n, out double[] w)
        {
            r = g = b = 0;
            n = d;
            w = new double[4];
            if (!GroundMap.ToFace(Face, d.X, d.Y, d.Z, out double u, out double v)) return false;
            int size = S.Size;
            for (int k = 0; k < S.Levels; k++)
            {
                double t = GroundMap.TexelFace(S, R, k);
                double x = u / t - 0.5 - I0[k], y = v / t - 0.5 - J0[k];
                if (x < 1 || y < 1 || x >= size - 2 || y >= size - 2) continue;
                int i = (int)Math.Floor(x), j = (int)Math.Floor(y);
                double fx = x - i, fy = y - j;
                double nx = 0, ny = 0;
                for (int q = 0; q < 4; q++)
                {
                    int ii = i + (q & 1), jj = j + (q >> 1);
                    double wq = ((q & 1) == 1 ? fx : 1 - fx) * ((q >> 1) == 1 ? fy : 1 - fy);
                    int o = (jj * size + ii) * 4;
                    r += wq * Colour[k][o] / 255.0;
                    g += wq * Colour[k][o + 1] / 255.0;
                    b += wq * Colour[k][o + 2] / 255.0;
                    nx += wq * (Normal[k][o + 3] / 255.0 * 2 - 1);
                    ny += wq * (Normal[k][o + 1] / 255.0 * 2 - 1);
                    for (int c = 0; c < 4; c++) w[c] += wq * Weights[k][o + c] / 255.0;
                }
                // Back to planet axes: the face's U made perpendicular to up, and up × that.
                GroundMap.Basis(Face, out _, out _, out _, out double ux, out double uy, out double uz, out _, out _, out _);
                Vec U = new Vec(ux, uy, uz);
                Vec tu = (U - d * U.Dot(d)).Normalized(), tv = Program.Cross(d, tu);
                double nz = Math.Sqrt(Math.Max(0, 1 - nx * nx - ny * ny));
                n = (tu * nx + tv * ny + d * nz).Normalized();
                return true;
            }
            return false;
        }
    }

    private static Baked Bake(TerrainField f, GroundMapSettings s, Vec at)
    {
        var win = new GroundMapWindows(s, f.Spec.RadiusM);
        List<GroundMapRect> rects = win.Update(at.X, at.Y, at.Z);
        var bk = new Baked
        {
            S = s, Face = win.Face, R = f.Spec.RadiusM, I0 = new int[s.Levels], J0 = new int[s.Levels],
            Colour = new byte[s.Levels][], Normal = new byte[s.Levels][], Weights = new byte[s.Levels][],
            LevelMs = new double[s.Levels], LevelSamples = new long[s.Levels],
        };
        foreach (GroundMapRect rect in rects)
        {
            int k = rect.Level, n = s.Size;
            bk.I0[k] = rect.I0;
            bk.J0[k] = rect.J0;
            bk.Colour[k] = new byte[n * n * 4];
            bk.Normal[k] = new byte[n * n * 4];
            bk.Weights[k] = new byte[n * n * 4];
            int strip = s.Stride;
            var sw = Stopwatch.StartNew();
            long samples = 0;
            object gate = new object();
            // Strips of Stride rows, as the plugin would bake them, on every core.
            Parallel.For(0, n / strip, si =>
            {
                GroundMapTile t = GroundMap.Bake(f, s, new GroundMapRect(rect.Face, k, rect.I0, rect.J0 + si * strip, n, strip));
                Buffer.BlockCopy(t.ColourStrata, 0, bk.Colour[k], si * strip * n * 4, t.ColourStrata.Length);
                Buffer.BlockCopy(t.Normal, 0, bk.Normal[k], si * strip * n * 4, t.Normal.Length);
                Buffer.BlockCopy(t.Weights, 0, bk.Weights[k], si * strip * n * 4, t.Weights.Length);
                lock (gate) samples += t.Samples;
            });
            bk.LevelMs[k] = sw.Elapsed.TotalMilliseconds;
            bk.LevelSamples[k] = samples;
        }
        return bk;
    }

    public static int Run(string outDir, string? only = null)
    {
        Directory.CreateDirectory(outDir);
        var log = new StringBuilder();
        void Say(string s)
        {
            Console.WriteLine(s);
            log.AppendLine(s);
        }
        Say($"ground map previews (GroundMap.Version {GroundMap.Version}), {Environment.ProcessorCount} threads; oblique views from the in-game test's camera (20 km from the landed vessel, 35 deg down)");
        foreach (Target tg in Targets)
        {
            if (only != null && tg.Tag != only) continue;
            SurfaceSpec spec = Program.FindBody(new SectorCoord(420, 0, 0), tg.Star, tg.Body, Say);
            var field = new TerrainField(spec);
            double R = spec.RadiusM;
            int maxLevel = 9 + (int)Math.Round(Math.Log(R / 320_000, 2));
            Vec c = Program.Dir(tg.Lat * Math.PI / 180, tg.Lon * Math.PI / 180);
            Say($"{tg.Tag}: {tg.Body}, {spec.Kind} {spec.Style}, radius {R / 1000:0} km, max level {maxLevel}, strata top {field.StrataTopM:0} m");
            var maps = new List<(string Name, Baked B)>();
            foreach (var (name, s) in Configs)
            {
                var sw = Stopwatch.StartNew();
                Baked b = Bake(field, s, c);
                long total = b.LevelSamples.Sum();
                Say($"  {name}: {s.Levels} levels, level 0 texel {s.TexelM} m covering +-{s.TexelM * s.Size / 2000:0.#} km, last level texel {s.TexelM * (1 << (s.Levels - 1)):0} m; " +
                    $"{total / 1e6:0.00} M samples in {sw.Elapsed.TotalSeconds:0.0} s on {Environment.ProcessorCount} threads " +
                    $"({sw.Elapsed.TotalMilliseconds * 1000 * Environment.ProcessorCount / total:0.0} thread-us per sample); per level ms: " +
                    string.Join(", ", b.LevelMs.Select(x => x.ToString("0"))));
                maps.Add((name, b));
            }
            Frame(c, out Vec east, out Vec north);
            double phi = 17 * Math.PI / 180;
            Vec A = east * Math.Cos(phi) + north * Math.Sin(phi), B = north * Math.Cos(phi) - east * Math.Sin(phi);
            var images = new List<Image>
            {
                Render(field, c, A, B, maxLevel, null),
            };
            foreach (var m in maps) images.Add(Render(field, c, A, B, maxLevel, m.B));
            images.Add(Render(field, c, A, B, maxLevel, null, reference: true));
            images.Insert(4, Materials(maps[0].B, 1));
            for (int i = 0; i < images.Count; i++) Png.Write(Path.Combine(outDir, $"{tg.Tag}-{i + 1}.png"), images[i]);
            // 1 today, 2 512x8m, 3 1024x16m, 4 1024x8m, 5 materials (top-down, level 1 of 512x8m), 6 512x8m with one sample a
            // texel at every level, 7 reference.
            Png.Write(Path.Combine(outDir, $"sheet-{tg.Tag}.png"), Program.Sheet(images.ToArray(), 3, 640));
        }
        File.WriteAllText(Path.Combine(outDir, "groundmap.txt"), log.ToString());
        Console.WriteLine("wrote " + Path.GetFullPath(outDir));
        return 0;
    }

    private static void Frame(Vec d, out Vec east, out Vec north) => Program.Frame(d, out east, out north);

    /// <summary>
    /// The oblique view: today's PQS geometry (point-sampled vertices, the level stock picks for a landed vessel) with the
    /// vertex colour and normal (map null), with the ground map's colour and normal per pixel, or the field per pixel.
    /// </summary>
    private static Image Render(TerrainField f, Vec target, Vec A, Vec B, int maxLevel, Baked? map, bool reference = false)
    {
        const int W = 1280, H = 720;
        double R = f.Spec.RadiusM;
        double pitch = 35 * Math.PI / 180, alt = 20_000 * Math.Sin(pitch), back = 20_000 * Math.Cos(pitch);
        Program.Frame(target, out Vec e, out Vec n);
        double heading = 40 * Math.PI / 180;
        Vec fwd = (n * Math.Cos(heading) + e * Math.Sin(heading)).Normalized(), up = target, right = Program.Cross(fwd, up);
        var levels = new Dictionary<int, Program.LazyLevel>();
        for (int L = 0; L <= maxLevel; L++) levels[L] = new Program.LazyLevel(f, target, A, B, Program.Spacing(R, L), false);
        double hT = f.Height(target.X, target.Y, target.Z), camH = hT + alt;
        double focal = H / (2 * Math.Tan(30 * Math.PI / 180)), cp = Math.Cos(pitch), sp = Math.Sin(pitch);
        Vec sunLocal = new Vec(Math.Sin(-50 * Math.PI / 180) * Math.Cos(30 * Math.PI / 180), Math.Cos(-50 * Math.PI / 180) * Math.Cos(30 * Math.PI / 180), Math.Sin(30 * Math.PI / 180));
        Vec sunW = (right * sunLocal.X + fwd * sunLocal.Y + up * sunLocal.Z).Normalized();
        Vec sunT = new Vec(sunW.Dot(A), sunW.Dot(B), sunW.Dot(up));
        var img = new Image(W, H);
        Parallel.For(0, W, col =>
        {
            double tx = (col + 0.5 - W / 2.0) / focal;
            int ybuf = H;
            for (double z = 200; z < 90_000 && ybuf > 0;)
            {
                double step = Math.Max(z * 0.002, 4);
                double side = tx * (z * cp + (camH - hT) * sp);
                Vec off = right * side + fwd * (z - back);
                double u = off.Dot(A), v = off.Dot(B);
                double h, cr, cg, cb;
                Vec nrm;
                Vec d = (target + off * (1 / R)).Normalized();
                if (reference)
                {
                    SurfaceSample s = f.Sample(d.X, d.Y, d.Z);
                    h = s.Height; cr = s.R; cg = s.G; cb = s.B;
                    nrm = Program.FieldNormal(f, target, A, B, u, v, Math.Max(step, 8));
                }
                else
                {
                    int L = Program.LevelAt(u, v, R, maxLevel, 0);
                    levels[L].At(u, v, out h, out cr, out cg, out cb, out nrm);
                    if (map != null && map.Lookup(d, out double mr, out double mg, out double mb, out Vec np, out _))
                    {
                        cr = mr; cg = mg; cb = mb;
                        nrm = new Vec(np.Dot(A), np.Dot(B), np.Dot(d)).Normalized();
                    }
                }
                double drop = (z * z + side * side) / (2 * R);
                double dy = h - drop - camH, zc = z * cp - dy * sp, yc = z * sp + dy * cp;
                if (zc > 1)
                {
                    int yi = (int)Math.Ceiling(H / 2.0 - yc / zc * focal);
                    if (yi < ybuf)
                    {
                        Program.Shade(cr, cg, cb, nrm, sunT, out double r, out double g, out double b);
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

    /// <summary>
    /// A level's window top-down (north of the face's V up), the material weights in false colour over the map's grey:
    /// rock red, fines yellow, crust blue, frost white; the strata height as faint bands where there is rock.
    /// </summary>
    private static Image Materials(Baked b, int level)
    {
        int n = b.S.Size, px = 720;
        var img = new Image(px, px);
        for (int y = 0; y < px; y++)
            for (int x = 0; x < px; x++)
            {
                int i = x * n / px, j = (px - 1 - y) * n / px, o = (j * n + i) * 4;
                double grey = 0.3 + 0.4 * (b.Colour[level][o] + b.Colour[level][o + 1] + b.Colour[level][o + 2]) / (3 * 255.0);
                double rock = b.Weights[level][o] / 255.0, fines = b.Weights[level][o + 1] / 255.0;
                double crust = b.Weights[level][o + 2] / 255.0, frost = b.Weights[level][o + 3] / 255.0;
                double band = 0.85 + 0.15 * Math.Sin(b.Colour[level][o + 3] / 255.0 * 60);
                Vec c = new Vec(grey, grey, grey);
                c = Lerp(c, new Vec(0.85, 0.25, 0.15) * band, rock);
                c = Lerp(c, new Vec(0.9, 0.8, 0.3), fines);
                c = Lerp(c, new Vec(0.2, 0.35, 0.85), crust);
                c = Lerp(c, new Vec(0.97, 0.97, 1.0), frost);
                img.Set(x, y, c.X, c.Y, c.Z);
            }
        return img;
    }

    private static Vec Lerp(Vec a, Vec b, double t) => a + (b - a) * Math.Clamp(t, 0, 1);
}
