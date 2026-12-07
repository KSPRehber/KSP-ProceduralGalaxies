// Looks phase B6: preview sheets of the six landforms (SurfaceLandforms; terrain version 3 places three of them, version 4
// all six). One sheet per landform, one row per body, each body as the current version generates it:
// globe (landform side), globe (other side), colour map with the landform's biome outlined, a regional top-down close-up
// (low orbit), a local top-down close-up and an oblique view from a few km up.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Surface;

internal static partial class LandformSheets
{
    private sealed class Def
    {
        public Def(LandformKinds kind, string name, string biome, double obliqueExag, double localSpan, double regionalSpan, double closeExag,
            double obliqueDist)
        {
            ObliqueDist = obliqueDist;
            Kind = kind;
            Name = name;
            Biome = biome;
            ObliqueExag = obliqueExag;
            LocalSpan = localSpan;
            RegionalSpan = regionalSpan;
            CloseExag = closeExag;
        }

        public LandformKinds Kind { get; }
        public string Name { get; }
        public string Biome { get; }
        /// <summary>Vertical exaggeration of the oblique view.</summary>
        public double ObliqueExag { get; }
        /// <summary>Width of the local close-up, in multiples of <see cref="LandformInfo.ScaleM"/>.</summary>
        public double LocalSpan { get; }
        /// <summary>Width of the regional close-up, in multiples of <see cref="LandformInfo.RadiusM"/>.</summary>
        public double RegionalSpan { get; }
        /// <summary>Slope exaggeration of the top-down close-ups.</summary>
        public double CloseExag { get; }
        /// <summary>How far back the oblique camera stands, in multiples of <see cref="LandformInfo.ScaleM"/>; it stands 0.42 of that up.</summary>
        public double ObliqueDist { get; }
    }

    private static readonly Def[] Defs =
    {
        new Def(LandformKinds.DuneSeas, "dunes", "Dune Fields", 3, 12, 2.4, 2, 6),
        new Def(LandformKinds.Mesas, "mesas", "Mesas", 2, 7, 2.4, 1.5, 2.2),
        new Def(LandformKinds.RiftValleys, "rifts", "Rift Floor", 2, 9, 2.3, 1.5, 2.5),
        new Def(LandformKinds.RayedCraters, "rays", "Crater Rays", 1.5, 9, 2.2, 1.5, 4.5),
        new Def(LandformKinds.FrostVents, "vents", "Vent Fields", 3, 2.2, 2.6, 2, 1.1),
        new Def(LandformKinds.LavaLakes, "lavalakes", "Lava Lake", 2, 3.2, 24, 1.5, 1.8),
    };

    private const int RowsPerSheet = 3;

    public static void Write(Program.Options o, List<Program.Candidate> all, StringBuilder index)
    {
        int g = o.GlobeSize;
        var watch = Stopwatch.StartNew();
        var rules = new SurfaceSpec?[all.Count];
        var v3 = new SurfaceSpec?[all.Count];
        var every = new SurfaceSpec?[all.Count];
        Parallel.For(0, all.Count, i =>
        {
            rules[i] = SurfaceGenerator.Generate(all[i].Body, all[i].Ksp); // the current version's default picks
            v3[i] = SurfaceGenerator.Generate(all[i].Body, all[i].Ksp, version: 3);
            every[i] = SurfaceGenerator.Generate(all[i].Body, all[i].Ksp, landforms: LandformKinds.All, forceLandforms: true);
        });
        Console.WriteLine($"rules over {all.Count} candidates: {watch.Elapsed.TotalSeconds:0.0} s");

        index.AppendLine($"== Landforms (looks phase B6): default picks of SurfaceGenerator.Version {SurfaceGenerator.Version} ==");
        index.AppendLine($"Over {all.Count} candidate bodies (all kinds), bodies with each landform: version {SurfaceGenerator.Version} default " +
                         "(by kind or style) | version 3 default | every body that suits it (draw forced):");
        foreach (Def d in Defs)
        {
            var with = Enumerable.Range(0, all.Count).Where(i => rules[i] != null && (rules[i]!.Landforms.Kinds & d.Kind) != 0).ToList();
            string by = string.Join(", ", with.GroupBy(i => rules[i]!.Style == SurfaceStyle.Classic ? all[i].Body.Kind.ToString() : rules[i]!.Style.ToString())
                .OrderByDescending(x => x.Count()).Select(x => x.Key + " " + x.Count()));
            int old = v3.Count(s => s != null && (s.Landforms.Kinds & d.Kind) != 0), suits = every.Count(s => s != null && (s.Landforms.Kinds & d.Kind) != 0);
            index.AppendLine($"  {d.Kind}: {with.Count} bodies ({by}) | {old} | {suits}");
        }
        index.AppendLine($"  none: {rules.Count(s => s != null && !s.Landforms.Any)} of {rules.Count(s => s != null)} solid bodies " +
                         $"(version 3: {v3.Count(s => s != null && !s.Landforms.Any)})");
        index.AppendLine("  bodies by number of landform kinds: " + string.Join(", ", rules.Where(s => s != null).GroupBy(s => Kinds(s!.Landforms.Kinds))
            .OrderBy(g => g.Key).Select(g => g.Key + " kinds " + g.Count())));
        index.AppendLine();
        index.AppendLine("Each sheet landform-<name>.png has one row per body (number at the top left of the row); panels left to right:");
        index.AppendLine($"  1. globe ({g} px), centred on the landform, lit from the upper left, slopes x{o.Exaggeration:0.#} at a 600 km radius;");
        index.AppendLine("  2. globe of the other side (longitude + 180);");
        index.AppendLine($"  3. colour map ({2 * g} x {g}, equirectangular, east right, north up), the landform's biome outlined in magenta,");
        index.AppendLine("     yellow rings around each placed landform of this kind;");
        index.AppendLine("  4. regional close-up, top-down, about what low orbit shows (span in the row notes);");
        index.AppendLine("  5. local close-up, top-down, individual dunes / terraces / scarps / craterlets / vents / the lake;");
        index.AppendLine("  6. oblique view from a few km up with vertical exaggeration (camera notes per row), sun low from the left.");
        index.AppendLine("Every panel is also written on its own: landform-<name>-<row>-<globe-a|globe-b|map|regional|local|oblique>.png.");
        index.AppendLine("Timing: microseconds per TerrainField.Sample on the body with and without the landform, 20 000 directions");
        index.AppendLine("inside the landform's cap (where the extra work is) and 20 000 over the whole sphere.");
        index.AppendLine();

        foreach (Def d in Defs)
        {
            if (o.LandformOnly.Count > 0 && !o.LandformOnly.Contains(d.Name)) continue;
            watch.Restart();
            var rows = new List<(Program.Candidate C, SurfaceSpec Spec, bool Forced)>();
            List<int> ids = Enumerable.Range(0, all.Count).Where(i => rules[i] != null && (rules[i]!.Landforms.Kinds & d.Kind) != 0).ToList();
            foreach (int i in Spread(ids, all, RowsPerSheet))
                rows.Add((all[i], rules[i]!, false)); // the body as the current version makes it, with all its landforms
            if (rows.Count < 2)
            {
                var forced = new SurfaceSpec?[all.Count];
                Parallel.For(0, all.Count, i => forced[i] = SurfaceGenerator.Generate(all[i].Body, all[i].Ksp, landforms: d.Kind, forceLandforms: true));
                List<int> fids = Enumerable.Range(0, all.Count).Where(i => forced[i] != null && (forced[i]!.Landforms.Kinds & d.Kind) != 0 &&
                                                                         rows.All(r => r.C != all[i])).ToList();
                foreach (int i in Spread(fids, all, RowsPerSheet - rows.Count)) rows.Add((all[i], forced[i]!, true));
            }
            index.AppendLine($"== {d.Kind}: landform-{d.Name}.png, {rows.Count} bodies ==");
            if (rows.Count == 0)
            {
                index.AppendLine("  no suitable body among the candidates");
                index.AppendLine();
                continue;
            }
            var panels = new List<Image[]>();
            for (int r = 0; r < rows.Count; r++)
            {
                var (c, spec, forced) = rows[r];
                panels.Add(o.Realism ? RealismRow(o, d, r + 1, c, spec, forced, index) : Row(o, d, r + 1, c, spec, forced, index));
                Console.WriteLine($"{d.Name} row {r + 1}: {c.Body.Id}{(forced ? " (forced)" : "")}");
            }
            Png.Write(Path.Combine(o.OutDir, $"{(o.Realism ? "realism" : "landform")}-{d.Name}.png"), Sheet(panels));
            index.AppendLine();
            Console.WriteLine($"{d.Name}: {rows.Count} rows in {watch.Elapsed.TotalSeconds:0.0} s");
        }
    }

    /// <summary>Up to <paramref name="n"/> of <paramref name="ids"/>, different kinds and styles first, spread over the radii.</summary>
    private static IEnumerable<int> Spread(List<int> ids, List<Program.Candidate> all, int n)
    {
        if (n <= 0 || ids.Count == 0) yield break;
        var sorted = ids.OrderBy(i => all[i].Ksp.RadiusM).ToList();
        var picked = new List<int>();
        var seen = new HashSet<string>();
        // First pass: one per kind, style and variant, styled bodies first, from the middle of the radius range outward.
        foreach (int i in sorted.OrderBy(i => SurfaceGenerator.Generate(all[i].Body, all[i].Ksp)?.Style == SurfaceStyle.Classic ? 1 : 0)
                     .ThenBy(i => Math.Abs(sorted.IndexOf(i) - sorted.Count / 2)))
        {
            if (picked.Count >= n) break;
            string style = SurfaceGenerator.Generate(all[i].Body, all[i].Ksp)?.Style.ToString() ?? "";
            if (seen.Add(style) && seen.Add(all[i].Body.Kind + "/" + all[i].Variant + "/" + style)) picked.Add(i);
        }
        for (int k = 0; picked.Count < n && k < sorted.Count; k++)
        {
            int i = sorted[(int)Math.Round(k * (sorted.Count - 1) / Math.Max(1.0, n - 1)) % sorted.Count];
            if (!picked.Contains(i)) picked.Add(i);
        }
        foreach (int i in picked.Take(n)) yield return i;
    }

    private static Image[] Row(Program.Options o, Def d, int row, Program.Candidate c, SurfaceSpec spec, bool forced, StringBuilder index)
    {
        var field = new TerrainField(spec);
        int g = o.GlobeSize;
        double R = spec.RadiusM, exag = Program.SlopeScale(o.Exaggeration, R);
        List<LandformInfo> mine = field.PlacedLandforms.Where(k => k.Kind == d.Kind).ToList();
        LandformInfo info = mine[0];
        var centre = new Vec(info.X, info.Y, info.Z);
        var tangent = new Vec(info.Tx, info.Ty, info.Tz);
        double lat = Math.Asin(Math.Clamp(info.Y, -1, 1)), lon = Math.Atan2(info.Z, info.X);

        Image globeA = Program.RenderGlobe(field, g, exag, centre);
        Image globeB = Program.RenderGlobe(field, g, exag, Program.Dir(lat, lon + Math.PI));
        Image map = Map(field, 2 * g, exag, d.Biome, mine.Select(k => new Vec(k.X, k.Y, k.Z)).ToList(), out double share);
        double regional = Math.Min(Math.PI * 0.9, d.RegionalSpan * info.RadiusM / R); // radians across
        Image regionalImg = Program.RenderGlobe(field, g, d.CloseExag, centre, 2 / (0.94 * regional));
        Vec target = LocalTarget(field, d, info, centre, tangent);
        double local = d.LocalSpan * info.ScaleM / R;
        Image localImg = Program.RenderGlobe(field, g, d.CloseExag, target, 2 / (0.94 * local));
        Vec fwd = ViewDirection(d, target, tangent);
        double dist = d.ObliqueDist * info.ScaleM, alt = dist * 0.42;
        Image oblique = Oblique(field, target, fwd, dist, alt, d.ObliqueExag, g * 3 / 2, g, c.Ksp.Atmosphere != null);

        string name = $"landform-{d.Name}-{row}";
        Png.Write(Path.Combine(o.OutDir, name + "-globe-a.png"), globeA);
        Png.Write(Path.Combine(o.OutDir, name + "-globe-b.png"), globeB);
        Png.Write(Path.Combine(o.OutDir, name + "-map.png"), map);
        Png.Write(Path.Combine(o.OutDir, name + "-regional.png"), regionalImg);
        Png.Write(Path.Combine(o.OutDir, name + "-local.png"), localImg);
        Png.Write(Path.Combine(o.OutDir, name + "-oblique.png"), oblique);

        var k = c.Ksp;
        string atm = k.Atmosphere == null ? "airless" : $"{k.Atmosphere.PressureSeaLevelKPa.ToString("0.##", CultureInfo.InvariantCulture)} kPa air";
        index.AppendLine($"row {row}: {c.Body.Kind} {spec.Style}{(forced ? " (FORCED, this landform only: the rules' draw said no; the body suits it)" : " (default picks of this version)")}, " +
                         $"\"{c.Body.DisplayName}\" in {c.SystemName}, {c.Body.Id}");
        index.AppendLine($"  radius {R / 1000:0} km, {atm}, T_eq {c.Body.EquilibriumTempK:0} K; heights {spec.MinHeightM:0} .. {spec.MaxHeightM:0} m");
        index.AppendLine($"  landforms: {spec.Landforms}");
        foreach (LandformInfo m in mine)
            index.AppendLine($"  placed at lat {Math.Asin(Math.Clamp(m.Y, -1, 1)) * 180 / Math.PI:0.0}, lon {Math.Atan2(m.Z, m.X) * 180 / Math.PI:0.0}: {m.Detail}");
        index.AppendLine($"  biome \"{d.Biome}\": {share * 100:0.00} % of the map; biomes: {string.Join(", ", field.Biomes)}");
        index.AppendLine($"  regional close-up {regional * R / 1000:0} km across (slopes x{d.CloseExag:0.#}); local close-up {local * R / 1000:0.#} km across " +
                         $"(x{d.CloseExag:0.#}); oblique: camera {dist / 1000:0.#} km back, {alt / 1000:0.#} km up, vertical x{d.ObliqueExag:0.#}, 60 deg wide");
        index.AppendLine("  " + Timing(field, spec, centre, info.RadiusM / R));
        return new[] { globeA, globeB, map, regionalImg, localImg, oblique };
    }

    /// <summary>Where the local close-up and the oblique view look: the lowest point across a rift or fracture set, a plateau top, else the centre.</summary>
    private static Vec LocalTarget(TerrainField f, Def d, LandformInfo info, Vec centre, Vec tangent)
    {
        double R = f.Spec.RadiusM;
        Vec across = Cross(centre, tangent);
        switch (d.Kind)
        {
            case LandformKinds.RiftValleys:
            {
                // The floor point nearest the centre (the lowest point across can be an old crater).
                for (int i = 0; i <= 600; i++)
                {
                    double a = (i % 2 == 0 ? 1 : -1) * (i / 2) * 0.0002;
                    Vec p = (centre + across * a).Normalized();
                    if (f.Biomes[f.Sample(p.X, p.Y, p.Z).Biome] == "Rift Floor") return p;
                }
                return Seek(f, centre, across, 0.06, true);
            }
            case LandformKinds.FrostVents:
                return Seek(f, centre, across, 0.6 * info.ScaleM / R, true);
            case LandformKinds.Mesas:
            {
                // The highest point near the centre, so the view sits among plateaus.
                Vec best = centre;
                double top = double.MinValue, span = 0.35 * info.RadiusM / R;
                for (int i = 0; i < 24; i++)
                    for (int j = 0; j < 24; j++)
                    {
                        Vec p = (centre + tangent * ((i / 23.0 - 0.5) * 2 * span) + across * ((j / 23.0 - 0.5) * 2 * span)).Normalized();
                        double h = f.Height(p.X, p.Y, p.Z);
                        if (h > top) { top = h; best = p; }
                    }
                return best;
            }
            default:
                return centre;
        }
    }

    private static Vec Seek(TerrainField f, Vec centre, Vec dir, double range, bool lowest)
    {
        Vec best = centre;
        double bestH = lowest ? double.MaxValue : double.MinValue;
        for (int i = 0; i <= 400; i++)
        {
            Vec p = (centre + dir * ((i / 400.0 - 0.5) * 2 * range)).Normalized();
            double h = f.Height(p.X, p.Y, p.Z);
            if (lowest ? h < bestH : h > bestH) { bestH = h; best = p; }
        }
        return best;
    }

    /// <summary>The oblique camera's heading: across the wind at 45° for dunes, along a rift at 30°, across fractures, else the tangent.</summary>
    private static Vec ViewDirection(Def d, Vec target, Vec tangent)
    {
        Vec t = (tangent - target * tangent.Dot(target)).Normalized();
        Vec s = Cross(target, t);
        double a = d.Kind switch
        {
            LandformKinds.DuneSeas => 45,
            LandformKinds.RiftValleys => 65,
            LandformKinds.FrostVents => 25,
            _ => 30,
        } * Math.PI / 180;
        return (t * Math.Cos(a) + s * Math.Sin(a)).Normalized();
    }

    private static string Timing(TerrainField field, SurfaceSpec spec, Vec centre, double capRad)
    {
        var plain = new TerrainField(WithoutLandforms(spec));
        var rnd = new Random(7);
        const int n = 20_000;
        var near = new Vec[n];
        var any = new Vec[n];
        Program.Frame(centre, out Vec e, out Vec nn);
        for (int i = 0; i < n; i++)
        {
            double r = capRad * Math.Sqrt(rnd.NextDouble()), a = rnd.NextDouble() * 2 * Math.PI;
            near[i] = (centre * Math.Cos(r) + (e * Math.Cos(a) + nn * Math.Sin(a)) * Math.Sin(r)).Normalized();
            double y = rnd.NextDouble() * 2 - 1, b = rnd.NextDouble() * 2 * Math.PI, q = Math.Sqrt(1 - y * y);
            any[i] = new Vec(q * Math.Cos(b), y, q * Math.Sin(b));
        }
        double T(TerrainField f, Vec[] dirs)
        {
            double sink = 0;
            for (int i = 0; i < 2000; i++) sink += f.Sample(dirs[i].X, dirs[i].Y, dirs[i].Z).R; // warm up
            var sw = Stopwatch.StartNew();
            foreach (Vec v in dirs) sink += f.Sample(v.X, v.Y, v.Z).R;
            return sw.Elapsed.TotalMilliseconds * 1000 / dirs.Length + (sink < -1 ? 1 : 0);
        }
        return $"Sample: {T(plain, near):0.00} -> {T(field, near):0.00} us inside the landform cap, {T(plain, any):0.00} -> {T(field, any):0.00} us over the sphere";
    }

    private static SurfaceSpec WithoutLandforms(SurfaceSpec s) =>
        new SurfaceSpec(s.Version, s.Kind, s.Seed, s.RadiusM, s.ContinentFrequency, s.ContinentOctaves, s.ContinentGain, s.ContinentAmplitudeM,
            s.MountainFrequency, s.MountainOctaves, s.MountainAmplitudeM, s.MountainThreshold, s.CraterFrequency, s.CraterScales,
            s.CraterPresence, s.CraterDepthScale, s.SeaLevelOffsetM, s.HasOcean, s.PolarCapStart, s.LowColor, s.MidColor, s.HighColor,
            s.AccentColor, s.PolarColor, s.SeabedColor, s.AccentAmount, s.MinHeightM, s.MaxHeightM, s.BandLowM, s.BandHighM,
            s.BiomeMask, s.Style, s.Features);

    /// <summary>Hill-shaded colour map with the biome <paramref name="biome"/> outlined and rings around <paramref name="centres"/>.</summary>
    private static Image Map(TerrainField field, int w, double exaggeration, string biome, List<Vec> centres, out double share)
    {
        int h = w / 2;
        var img = new Image(w, h);
        int target = -1;
        for (int b = 0; b < field.Biomes.Count; b++) if (field.Biomes[b] == biome) target = b;
        var ids = new int[w * h];
        double eps = Math.PI / h;
        var light = new Vec(-0.5, 0.5, Math.Sqrt(0.5));
        var rowArea = new double[h];
        var rowHit = new double[h];
        Parallel.For(0, h, j =>
        {
            double la = Math.PI / 2 - (j + 0.5) * Math.PI / h, cl = Math.Cos(la), sl = Math.Sin(la);
            for (int i = 0; i < w; i++)
            {
                double lo = -Math.PI + (i + 0.5) * 2 * Math.PI / w;
                var d = new Vec(cl * Math.Cos(lo), sl, cl * Math.Sin(lo));
                SurfaceSample s = field.Sample(d.X, d.Y, d.Z);
                var c = new Vec(s.R, s.G, s.B);
                if (field.Spec.HasOcean && s.Height < 0) c = Vec.Lerp(c, Program.Water, Program.WaterTint);
                else
                {
                    Vec n = Program.Normal(field, d, eps, exaggeration, out Vec east, out Vec north);
                    double shade = (n.Dot(east) * light.X + n.Dot(north) * light.Y + n.Dot(d) * light.Z) / light.Z;
                    c *= 0.25 + 0.75 * Math.Clamp(shade, 0, 2);
                }
                img.Set(i, j, c.X, c.Y, c.Z);
                ids[j * w + i] = s.Biome;
                rowArea[j] += cl;
                if (s.Biome == target) rowHit[j] += cl;
            }
        });
        share = rowHit.Sum() / rowArea.Sum();
        if (target >= 0)
        {
            var edge = new bool[w * h];
            for (int j = 0; j < h; j++)
                for (int i = 0; i < w; i++)
                {
                    if (ids[j * w + i] != target) continue;
                    bool e = (j > 0 && ids[(j - 1) * w + i] != target) || (j < h - 1 && ids[(j + 1) * w + i] != target) ||
                             ids[j * w + (i + 1) % w] != target || ids[j * w + (i + w - 1) % w] != target;
                    if (e) edge[j * w + i] = true;
                }
            for (int j = 0; j < h; j++)
                for (int i = 0; i < w; i++)
                    if (edge[j * w + i])
                        for (int dj = -1; dj <= 1; dj++)
                            for (int di = -1; di <= 1; di++)
                            {
                                int y = j + dj;
                                if (y < 0 || y >= h) continue;
                                img.Set((i + di + w) % w, y, 1.0, 0.1, 0.9);
                            }
        }
        foreach (Vec c in centres)
        {
            double la = Math.Asin(Math.Clamp(c.Y, -1, 1)), lo = Math.Atan2(c.Z, c.X);
            double cx = (lo + Math.PI) / (2 * Math.PI) * w, cy = (Math.PI / 2 - la) / Math.PI * h;
            for (int a = 0; a < 720; a++)
                for (int rr = 10; rr <= 12; rr++)
                {
                    double t = a * Math.PI / 360;
                    int x = (int)Math.Round(cx + rr * Math.Cos(t)), y = (int)Math.Round(cy + rr * Math.Sin(t));
                    if (y < 0 || y >= h) continue;
                    img.Set((x % w + w) % w, y, 1.0, 0.92, 0.1);
                }
        }
        return img;
    }

    /// <summary>
    /// Oblique view (painter's column marching, near to far): the camera stands <paramref name="dist"/> metres back from
    /// <paramref name="target"/> along <paramref name="fwd"/> and <paramref name="alt"/> metres above it, heights times
    /// <paramref name="exag"/>; the body's curvature is real. Sun 25° up from the left-front. Lava glows.
    /// </summary>
    private static Image Oblique(TerrainField f, Vec target, Vec fwd, double dist, double alt, double exag, int W, int H, bool air)
    {
        var img = new Image(W, H);
        double R = f.Spec.RadiusM;
        Vec up = target;
        fwd = (fwd - up * fwd.Dot(up)).Normalized();
        Vec right = Cross(fwd, up);
        double hT = f.Height(target.X, target.Y, target.Z) * exag;
        double camH = hT + alt;
        double focal = W / (2 * Math.Tan(30 * Math.PI / 180));
        double horizon = 0.55 * H - (camH - hT) / dist * focal;
        double el = 25 * Math.PI / 180, az = -55 * Math.PI / 180;
        Vec sunLocal = new Vec(Math.Sin(az) * Math.Cos(el), Math.Cos(az) * Math.Cos(el), Math.Sin(el)); // right, forward, up
        var sky = new Vec(0.02, 0.02, 0.03);
        var haze = new Vec(0.55, 0.6, 0.68);
        double vis = dist * 6;
        Parallel.For(0, W, i =>
        {
            double tanPhi = (i + 0.5 - W / 2.0) / focal;
            int ybuf = H;
            double zNear = dist * 0.06, zFar = dist * 5;
            for (double z = zNear; z < zFar && ybuf > 0;)
            {
                double step = Math.Max(z * 0.0035, 5);
                Vec off = right * (z * tanPhi) + fwd * (z - dist);
                Vec p = (target + off * (1 / R)).Normalized();
                SurfaceSample s = f.Sample(p.X, p.Y, p.Z);
                bool water = f.Spec.HasOcean && s.Height < 0;
                double hY = (water ? 0 : s.Height) * exag - z * z * (1 + tanPhi * tanPhi) / (2 * R);
                double y = horizon + (camH - hY) / z * focal;
                int yi = (int)Math.Ceiling(y);
                if (yi < ybuf)
                {
                    var c = new Vec(s.R, s.G, s.B);
                    Vec n = water ? p : Program.Normal(f, p, Math.Max(step, 15) / R, exag, out _, out _);
                    Vec sun = (right * sunLocal.X + fwd * sunLocal.Y + p * sunLocal.Z).Normalized();
                    double lambert = Math.Max(0, n.Dot(sun));
                    double k = 0.12 + 1.05 * lambert / Math.Sin(el) * 0.75;
                    if (water) c = Vec.Lerp(c, Program.Water, Program.WaterTint);
                    var lit = new Vec(Program.ToSrgb(Program.ToLinear(c.X) * k), Program.ToSrgb(Program.ToLinear(c.Y) * k), Program.ToSrgb(Program.ToLinear(c.Z) * k));
                    if (s.Glow > 0) lit = lit + new Vec(1.0, 0.45, 0.1) * (0.9 * s.Glow);
                    double fog = 1 - Math.Exp(-z / vis);
                    lit = Vec.Lerp(lit, air ? haze : sky, air ? fog : 0.25 * fog);
                    for (int yy = Math.Max(0, yi); yy < ybuf; yy++) img.Set(i, yy, lit.X, lit.Y, lit.Z);
                    ybuf = Math.Max(0, yi);
                }
                z += step;
            }
            for (int yy = 0; yy < ybuf; yy++) img.Set(i, yy, sky.X, sky.Y, sky.Z);
        });
        return img;
    }

    private static Image Sheet(List<Image[]> rows)
    {
        int w = rows[0].Sum(p => p.Width), h = rows[0].Max(p => p.Height);
        var sheet = new Image(w, h * rows.Count);
        for (int r = 0; r < rows.Count; r++)
        {
            int x = 0;
            foreach (Image p in rows[r])
            {
                sheet.Blit(p, x, r * h);
                x += p.Width;
            }
            sheet.DrawNumber(4, r * h + 4, r + 1, 4);
        }
        return sheet;
    }

    private static int Kinds(LandformKinds k)
    {
        int n = 0;
        for (int v = (int)k; v != 0; v &= v - 1) n++;
        return n;
    }

    private static Vec Cross(Vec a, Vec b) => new Vec(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
}
