// Variety audit: contact sheets (--sheets). The globe renderer follows tools/research/TerrainPreview (orthographic globe,
// lat 20 N, lon 0, lit from the upper left, slopes exaggerated 8x at a 600 km radius, water tinted, cloud cover map on top).
// Sheets: 48 random bodies, 24 of the most common L3 look, and 8 bodies of each of the 7 largest descriptor clusters.
using System;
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
using ProceduralGalaxies.Core.Surface.Variety;
using ProceduralGalaxies.Core.Systems;

internal static class Sheets
{
    private const int Tile = 256;
    private static readonly double[] Water = { 0.09, 0.22, 0.42 };
    private const double WaterTint = 0.7;
    private static readonly double[] Bg = { 0.03, 0.03, 0.04 };

    private static readonly SystemGenerator Systems = new SystemGenerator(GalaxyParameters.Default);
    private static int _version = SurfaceGenerator.Version;

    public static (SurfaceSpec Spec, KspBodySpec Ksp) Regenerate(Body b)
    {
        long[] s = b.Sector.Split(',').Select(t => long.Parse(t, CultureInfo.InvariantCulture)).ToArray();
        var gen = new SectorGenerator(VarietySampler.Seeds[b.SeedIdx], GalaxyParameters.Default);
        StarSystemData sys = Systems.Generate(gen.GenerateStar(new SectorCoord(s[0], s[1], s[2]), b.StarIndex));
        var mapper = new KspMapper(ScaleProfile.Stock, PoolLimits.Default, appearance: true, surfaceVersion: _version);
        KspBodySpec ks = mapper.Map(sys).Bodies.First(k => k.Id.ToString() == b.Id);
        return (ks.Appearance!.Surface!, ks);
    }

    public static void Write(string outDir, List<Body> bodies, List<Body>? described, int version)
    {
        _version = version;
        int n = bodies.Count;
        int[] order = Analysis.Shuffled(n, 20261209);

        List<Body> pick = order.Take(48).Select(i => bodies[i]).ToList();
        Sheet(outDir, "sheet-random48", pick, clouds: true, 8, "48 bodies drawn at random from the sample (each body equally likely), clouds on");

        var top = bodies.GroupBy(Analysis.L3).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).First();
        var inTop = top.ToList();
        List<Body> topPick = Analysis.Shuffled(inTop.Count, 7).Take(24).Select(i => inTop[i]).ToList();
        Sheet(outDir, "sheet-top-look", topPick, clouds: true, 8, $"24 bodies of the most common L3 look ({top.Count()} of {n}): {top.Key}");

        if (described != null && described.Count > 0)
        {
            var clusters = described.GroupBy(b => b.Cluster).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).Take(7).ToList();
            var cells = new List<Body>();
            foreach (var g in clusters)
            {
                var members = g.ToList();
                cells.AddRange(Analysis.Shuffled(members.Count, 11 + (ulong)g.Key).Take(8).Select(i => members[i]));
                while (cells.Count % 8 != 0) cells.Add(members[0]);
            }
            Sheet(outDir, "sheet-clusters-top7", cells, clouds: true, 8,
                "the 7 largest descriptor clusters (k-means, k = 64), one row each, 8 random members per row; rows: " +
                string.Join("; ", clusters.Select(g => $"cluster {g.Key} ({100.0 * g.Count() / described.Count:0.0}% of described bodies)")));
        }
    }

    private static void Sheet(string outDir, string name, List<Body> list, bool clouds, int cols, string caption)
    {
        var globes = new Image[list.Count];
        var text = new StringBuilder();
        text.AppendLine(name + ".png: " + caption);
        text.AppendLine("Globes: orthographic, centred on latitude 20 N, longitude 0, lit from the upper left; slopes exaggerated 8x at a 600 km radius");
        text.AppendLine("(scaled with radius, never below 1x); water tinted blue; clouds drawn from CloudLook.Build at coverage x opacity.");
        text.AppendLine();
        Parallel.For(0, list.Count, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i =>
        {
            var (spec, ks) = Regenerate(list[i]);
            CloudLook? cl = clouds ? CloudLook.For(ks) : null;
            globes[i] = Globe(new TerrainField(spec), Tile, Math.Max(1, 8 * spec.RadiusM / 600_000), cl);
        });
        for (int i = 0; i < list.Count; i++)
        {
            Body b = list[i];
            text.AppendLine($"{i + 1,2}. {b.Role} {b.Kind}/{b.Style}, r {b.RadiusKm:0} km, {Analysis.AtmClass(b)}, T_eq {b.TeqK:0} K, cloud {b.Cloud}, " +
                            $"ocean {(b.HasOcean ? "yes" : "no")}, mtn {(b.HasMountains ? 1 : 0)}, craters {Analysis.CraterRegime(b)}, features {Analysis.FeatureFlags(b)} {Analysis.LandformFlags(b)}, " +
                            $"relief {b.SpanM / 1000:0.0} km, orbit colour {Color.Bucket(b.OrbitL, b.OrbitA, b.OrbitB)}  [{b.Id}]");
        }
        int rows = (list.Count + cols - 1) / cols;
        var sheet = new Image(cols * Tile, rows * Tile);
        for (int i = 0; i < list.Count; i++)
        {
            sheet.Blit(globes[i], i % cols * Tile, i / cols * Tile);
            sheet.DrawNumber(i % cols * Tile + 3, i / cols * Tile + 3, i + 1, 3);
        }
        Png.Write(Path.Combine(outDir, name + ".png"), sheet);
        File.WriteAllText(Path.Combine(outDir, name + ".txt"), text.ToString());
        Console.WriteLine("wrote " + name + ".png");
    }

    private static Image Globe(TerrainField field, int size, double exaggeration, CloudLook? cloud)
    {
        var img = new Image(size, size);
        SurfaceSpec spec = field.Spec;
        byte[]? map = null;
        int cw = 512, ch = 256;
        if (cloud != null) map = CloudLook.Build(cloud, cw);
        double half = size / 2.0, rad = half * 0.94;
        double clat = 20 * Math.PI / 180;
        double[] centre = { Math.Cos(clat), Math.Sin(clat), 0 };
        Frame(centre, out double[] e0, out double[] n0);
        double[] light = Norm(new[] { -0.62, 0.34, 0.71 });
        double eps = 1 / rad;
        for (int py = 0; py < size; py++)
            for (int px = 0; px < size; px++)
            {
                double u = (px + 0.5 - half) / rad, v = (half - py - 0.5) / rad;
                double dist = Math.Sqrt(u * u + v * v);
                double cover = Math.Clamp((1 - dist) * rad + 0.5, 0, 1);
                if (cover <= 0)
                {
                    img.Set(px, py, Bg[0], Bg[1], Bg[2]);
                    continue;
                }
                if (dist > 0.999)
                {
                    u *= 0.999 / dist;
                    v *= 0.999 / dist;
                }
                double wz = Math.Sqrt(Math.Max(0, 1 - u * u - v * v));
                double[] d = Norm(new[] { e0[0] * u + n0[0] * v + centre[0] * wz, e0[1] * u + n0[1] * v + centre[1] * wz, e0[2] * u + n0[2] * v + centre[2] * wz });
                SurfaceSample s = field.Sample(d[0], d[1], d[2]);
                bool water = spec.HasOcean && s.Height < 0;
                double cr = s.R, cg = s.G, cb = s.B;
                double[] nrm = d;
                if (water)
                {
                    cr += (Water[0] - cr) * WaterTint;
                    cg += (Water[1] - cg) * WaterTint;
                    cb += (Water[2] - cb) * WaterTint;
                }
                else nrm = Normal(field, d, eps, exaggeration);
                double sphere = u * light[0] + v * light[1] + wz * light[2];
                double lambert = Math.Max(0, Dot(nrm, e0) * light[0] + Dot(nrm, n0) * light[1] + Dot(nrm, centre) * light[2]);
                lambert *= Math.Clamp(sphere * 10, 0, 1);
                double k = 0.03 + 1.1 * lambert;
                double lr = Color.Srgb(Color.Lin(cr) * k), lg = Color.Srgb(Color.Lin(cg) * k), lb = Color.Srgb(Color.Lin(cb) * k);
                if (s.Glow > 0)
                {
                    double gl = s.Glow;
                    lr = Math.Min(1, lr + 0.9 * gl);
                    lg = Math.Min(1, lg + 0.35 * gl);
                    lb = Math.Min(1, lb + 0.05 * gl);
                }
                if (map != null)
                {
                    double theta = Math.Atan2(d[0], d[2]);
                    if (theta < 0) theta += 2 * Math.PI;
                    int ci = Math.Min(cw - 1, (int)(theta / (2 * Math.PI) * cw));
                    int cj = Math.Min(ch - 1, Math.Max(0, (int)((Math.Asin(Math.Clamp(d[1], -1, 1)) / Math.PI + 0.5) * ch)));
                    double a = map[cj * cw + ci] / 255.0 * cloud!.Opacity;
                    double ks = 0.03 + 1.1 * Math.Max(0, (sphere + 0.1) / 1.1);
                    lr += (Color.Srgb(Color.Lin(cloud.Color.R) * ks) - lr) * a;
                    lg += (Color.Srgb(Color.Lin(cloud.Color.G) * ks) - lg) * a;
                    lb += (Color.Srgb(Color.Lin(cloud.Color.B) * ks) - lb) * a;
                }
                img.Set(px, py, Bg[0] + (lr - Bg[0]) * cover, Bg[1] + (lg - Bg[1]) * cover, Bg[2] + (lb - Bg[2]) * cover);
            }
        return img;
    }

    private static double[] Normal(TerrainField f, double[] d, double eps, double ex)
    {
        Frame(d, out double[] east, out double[] north);
        double step = 2 * eps * f.Spec.RadiusM;
        double H(double[] a, double[] b, double sgn)
        {
            double[] v = Norm(new[] { a[0] + sgn * b[0] * eps, a[1] + sgn * b[1] * eps, a[2] + sgn * b[2] * eps });
            return f.Height(v[0], v[1], v[2]);
        }
        double gE = (H(d, east, 1) - H(d, east, -1)) / step;
        double gN = (H(d, north, 1) - H(d, north, -1)) / step;
        return Norm(new[] { d[0] - (east[0] * gE + north[0] * gN) * ex, d[1] - (east[1] * gE + north[1] * gN) * ex, d[2] - (east[2] * gE + north[2] * gN) * ex });
    }

    private static void Frame(double[] d, out double[] east, out double[] north)
    {
        double r = Math.Sqrt(d[0] * d[0] + d[2] * d[2]);
        if (r < 1e-9)
        {
            east = new double[] { 0, 0, 1 };
            north = new double[] { -Math.Sign(d[1]), 0, 0 };
            return;
        }
        east = new[] { -d[2] / r, 0, d[0] / r };
        north = new[] { -d[1] * d[0] / r, r, -d[1] * d[2] / r };
    }

    private static double Dot(double[] a, double[] b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];

    private static double[] Norm(double[] a)
    {
        double l = Math.Sqrt(Dot(a, a));
        return new[] { a[0] / l, a[1] / l, a[2] / l };
    }
}
