// Surface features W5: before-and-after preview sheets.
//   --feature SF-nnn[,SF-mmm] [--stubs] [--version N]: bodies whose selection holds the feature; each row is the body
//     without that feature's record (before), with it (after), and the difference. Pixels and heights are compared, so a
//     wave-0 sheet proves "no visible change" and a later unit's sheet shows exactly what its feature adds.
//   --compare A,B: random bodies per kind at surface versions A and B, side by side with the difference (the per-wave
//     "old and new version" sheets of the plan).
// Writes PNGs and index.txt into the output folder.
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
using ProceduralGalaxies.Core.Surface.Features;
using ProceduralGalaxies.Core.Surface.State;
using ProceduralGalaxies.Core.Systems;
using ProceduralGalaxies.GoldenCheck.Stubs;

internal static class FeatureSheets
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    /// <summary>Directions for the height comparison (Fibonacci sphere).</summary>
    private const int HeightProbes = 20_000;

    /// <summary>One body found for a feature, with the selection it came from.</summary>
    private sealed class Found
    {
        public Found(Program.Candidate c, BodySelection selection)
        {
            Candidate = c;
            Selection = selection;
        }

        public Program.Candidate Candidate { get; }
        public BodySelection Selection { get; }
    }

    /// <summary>How two surfaces of one body differ.</summary>
    internal readonly struct Difference
    {
        public Difference(double changedPixels, double maxHeightM, double meanHeightM)
        {
            ChangedPixels = changedPixels;
            MaxHeightM = maxHeightM;
            MeanHeightM = meanHeightM;
        }

        /// <summary>Share of globe pixels whose colour changed.</summary>
        public double ChangedPixels { get; }
        public double MaxHeightM { get; }
        public double MeanHeightM { get; }
        public bool None => ChangedPixels == 0 && MaxHeightM == 0;
    }

    public static void WriteFeatures(Program.Options o, StringBuilder index)
    {
        FeatureRegistry registry = o.Stubs ? FeatureStubs.Registry : FeatureRegistry.Default;
        int version = o.FeatureVersion;
        var numbers = new List<int>();
        foreach (string t in o.Features)
        {
            string s = t.Trim().ToUpperInvariant();
            if (s.StartsWith("SF-", StringComparison.Ordinal)) s = s.Substring(3);
            int n = int.Parse(s, Inv);
            if (registry.Find(n) == null)
                throw new ArgumentException("SF-" + n.ToString("000", Inv) + " is not in the " + (o.Stubs ? "stub" : "core") + " registry (" +
                                            registry.Count.ToString(Inv) + " features)");
            numbers.Add(n);
        }

        index.AppendLine("Feature sheets (surface features W5): registry " + (o.Stubs ? "stubs" : "core") + " (" + registry.Count + " features, digest 0x" +
                         registry.Digest().ToString("X16", Inv) + "), selection at surface version " + version + "; terrain from SurfaceGenerator.Version " +
                         SurfaceGenerator.Version + ".");
        index.AppendLine("Each row: before (the body's feature set without the feature's record), after (with it), difference (changed pixels");
        index.AppendLine("in red, brighter = larger). Until a unit makes TerrainField read its feature, after equals before.");
        index.AppendLine();

        var found = numbers.ToDictionary(n => n, _ => new List<Found>());
        int stars = ScanForFeatures(o, registry, version, found);
        index.AppendLine($"scanned {stars} stars from sector {o.Sector} (seed 0x{o.Seed:X16})");
        index.AppendLine();

        foreach (int n in numbers)
        {
            FeatureDef def = registry.Find(n)!;
            List<Found> list = found[n];
            string tag = "sf-" + n.ToString("000", Inv);
            index.AppendLine($"== {def}: {list.Count} bodies, {tag}-pairs.png ==");
            if (list.Count == 0)
            {
                index.AppendLine("no body in the scanned stars holds it");
                index.AppendLine();
                continue;
            }
            var rows = new List<Image[]>();
            int unchanged = 0;
            for (int i = 0; i < list.Count; i++)
            {
                Found f = list[i];
                SurfaceSpec? spec = SurfaceGenerator.Generate(f.Candidate.Body, f.Candidate.Ksp);
                if (spec == null)
                {
                    index.AppendLine($"{i + 1}: {f.Candidate.Body.Id} no surface");
                    continue;
                }
                FeatureSet after = f.Selection.Features;
                var without = new List<FeatureRecord>();
                foreach (FeatureRecord r in after.Records)
                    if (r.Number != n) without.Add(r);
                FeatureSet before = new FeatureSet(after.Character, without);
                Image[] row = Pair(o, FeatureSpecs.With(spec, before), FeatureSpecs.With(spec, after), out Difference d);
                rows.Add(row);
                if (d.None) unchanged++;
                FeatureRecord rec = after.Find(n)!;
                index.AppendLine(string.Format(Inv, "{0}: {1} {2} ({3}, r {4:0} km) {5} {6}; changed pixels {7:0.00%}, height max {8:0.#} m mean {9:0.###} m",
                    rows.Count, f.Candidate.Body.Id, f.Candidate.SystemName, f.Selection.State.Regime, f.Candidate.Ksp.RadiusM / 1000, after.Character,
                    rec, d.ChangedPixels, d.MaxHeightM, d.MeanHeightM));
            }
            if (rows.Count > 0) Png.Write(Path.Combine(o.OutDir, tag + "-pairs.png"), Sheet(rows));
            index.AppendLine($"unchanged: {unchanged} of {rows.Count}");
            index.AppendLine();
            Console.WriteLine($"{tag}: {rows.Count} bodies, {unchanged} unchanged");
        }
    }

    public static void WriteCompare(Program.Options o, Dictionary<BodyKind, List<Program.Candidate>> found, StringBuilder index)
    {
        int a = o.CompareVersions[0], b = o.CompareVersions[1];
        index.AppendLine($"Version sheets: surface version {a} (left) against {b} (middle), difference (right). Bodies: up to {o.PerKind} per kind,");
        index.AppendLine("spread over the candidates found (same picks as the per-kind sheets).");
        index.AppendLine();
        foreach (BodyKind kind in o.Kinds)
        {
            List<Program.Candidate> picked = Program.Pick(found[kind], o.PerKind);
            string kindName = kind.ToString().ToLowerInvariant();
            index.AppendLine($"== {kind}: {picked.Count} bodies, compare-{a}-{b}-{kindName}.png ==");
            var rows = new List<Image[]>();
            int unchanged = 0;
            foreach (Program.Candidate c in picked)
            {
                SurfaceContext? context = c.System != null ? new SurfaceContext(c.System) : null;
                SurfaceSpec? sa = Generate(c, a, context), sb = Generate(c, b, context);
                if (sa == null || sb == null)
                {
                    index.AppendLine($"{c.Body.Id}: no surface at version {(sa == null ? a : b)}");
                    continue;
                }
                rows.Add(Pair(o, sa, sb, out Difference d));
                if (d.None) unchanged++;
                index.AppendLine(string.Format(Inv, "{0}: {1} {2} r {3:0} km {4}->{5}; changed pixels {6:0.00%}, height max {7:0.#} m mean {8:0.###} m",
                    rows.Count, c.Body.Id, c.SystemName, c.Ksp.RadiusM / 1000, sa.Style, sb.Style, d.ChangedPixels, d.MaxHeightM, d.MeanHeightM));
            }
            if (rows.Count > 0) Png.Write(Path.Combine(o.OutDir, $"compare-{a}-{b}-{kindName}.png"), Sheet(rows));
            index.AppendLine($"unchanged: {unchanged} of {rows.Count}");
            index.AppendLine();
            Console.WriteLine($"{kindName}: {rows.Count} bodies, {unchanged} unchanged");
        }
    }

    private static SurfaceSpec? Generate(Program.Candidate c, int version, SurfaceContext? context) =>
        SurfaceGenerator.Generate(c.Body, c.Ksp, version: version, context: version >= PlanetState.FirstReadingVersion ? context : null);

    /// <summary>Before, after and their difference as three globes.</summary>
    internal static Image[] Pair(Program.Options o, SurfaceSpec before, SurfaceSpec after, out Difference d)
    {
        var fb = new TerrainField(before);
        var fa = new TerrainField(after);
        double k = Program.SlopeScale(o.Exaggeration, before.RadiusM);
        Image gb = Program.RenderGlobe(fb, o.GlobeSize, k), ga = Program.RenderGlobe(fa, o.GlobeSize, k);
        var diff = new Image(gb.Width, gb.Height);
        long changed = 0;
        for (int y = 0; y < gb.Height; y++)
            for (int x = 0; x < gb.Width; x++)
            {
                int i = (y * gb.Width + x) * 3;
                int delta = Math.Abs(gb.Rgb[i] - ga.Rgb[i]) + Math.Abs(gb.Rgb[i + 1] - ga.Rgb[i + 1]) + Math.Abs(gb.Rgb[i + 2] - ga.Rgb[i + 2]);
                if (delta > 0) changed++;
                byte grey = (byte)(gb.Rgb[i] / 4 + gb.Rgb[i + 1] / 4 + gb.Rgb[i + 2] / 4);
                diff.Set(x, y, delta > 0 ? (byte)Math.Min(255, 96 + delta * 2) : grey, grey, grey);
            }
        double maxH = 0, sumH = 0;
        for (int i = 0; i < HeightProbes; i++)
        {
            SurfaceGenerator.FibonacciDirection(i, HeightProbes, out double x, out double y, out double z);
            double h = Math.Abs(fa.Sample(x, y, z).Height - fb.Sample(x, y, z).Height);
            if (h > maxH) maxH = h;
            sumH += h;
        }
        d = new Difference(changed / (double)(gb.Width * gb.Height), maxH, sumH / HeightProbes);
        return new[] { gb, ga, diff };
    }

    private static Image Sheet(List<Image[]> rows)
    {
        int tile = rows[0][0].Width, cols = rows[0].Length;
        var sheet = new Image(cols * tile, rows.Count * tile);
        for (int r = 0; r < rows.Count; r++)
        {
            for (int c = 0; c < cols; c++) sheet.Blit(rows[r][c], c * tile, r * tile);
            sheet.DrawNumber(4, r * tile + 4, r + 1, 4);
        }
        return sheet;
    }

    /// <summary>Stars around the start sector until every feature has <see cref="Program.Options.PerKind"/> bodies (mapped ones only).</summary>
    private static int ScanForFeatures(Program.Options o, FeatureRegistry registry, int version, Dictionary<int, List<Found>> found)
    {
        GalaxyParameters p = GalaxyParameters.Default;
        var sectors = new SectorGenerator(o.Seed, p);
        var systems = new SystemGenerator(p);
        var mapper = new KspMapper(ScaleProfile.Stock, PoolLimits.Default);
        int stars = 0;
        foreach (SectorCoord sc in Program.SectorsAround(o.Sector, 40))
        {
            int count = sectors.StarCount(sc);
            for (int i = 0; i < count; i++)
            {
                if (stars >= o.MaxStars || found.Values.All(l => l.Count >= o.PerKind)) return stars;
                stars++;
                StarSystemData sys = systems.Generate(sectors.GenerateStar(sc, i));
                SystemSelection sel = SystemSelection.Compute(SystemState.Compute(sys, version), registry);
                MaterializeSpec spec = null!;
                foreach (BodySelection b in sel.Bodies)
                {
                    if (!b.Features.Any) continue;
                    foreach (KeyValuePair<int, List<Found>> kv in found)
                    {
                        if (kv.Value.Count >= o.PerKind || !b.Features.Contains(kv.Key)) continue;
                        spec ??= mapper.Map(sys);
                        KspBodySpec? ksp = spec.Bodies.FirstOrDefault(x => x.Id.Equals(b.Id));
                        BodyData? body = FindBody(sys, b.Id);
                        if (ksp == null || body == null) continue; // not mapped: KSP would not show it
                        kv.Value.Add(new Found(new Program.Candidate(body, ksp, sys.DisplayName, sys), b));
                    }
                }
            }
        }
        return stars;
    }

    private static BodyData? FindBody(StarSystemData sys, Vbid id)
    {
        foreach (BodyData planet in sys.Planets)
        {
            if (planet.Id.Equals(id)) return planet;
            foreach (BodyData moon in planet.Moons)
                if (moon.Id.Equals(id)) return moon;
        }
        return null;
    }
}
