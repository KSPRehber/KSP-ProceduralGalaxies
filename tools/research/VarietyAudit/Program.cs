// Variety audit (surface features plan, wave 0 unit W1): samples solid bodies, writes analysis.txt, bodies.csv,
// descriptors.csv and optional contact sheets, and writes or checks the variety scorecard. Usage in README.md.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Surface.Variety;

internal static class Program
{
    private const string Usage =
        "usage: VarietyAudit <outDir> [--sample reduced|audit|1m | --systems-per-seed N] [--surface-version V]\n" +
        "         [--descriptors-below K] [--directions N] [--no-descriptors] [--csv | --no-csv] [--sheets] [--threads N]\n" +
        "         [--scorecard <file>] [--check <file>] [--v5 [--v5-report <file>]]";

    private static int Main(string[] args)
    {
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        if (args.Length < 1 || args[0].StartsWith("--", StringComparison.Ordinal))
        {
            Console.Error.WriteLine(Usage);
            return 2;
        }
        string outDir = args[0];
        int perSeed = VarietySampler.AuditSystemsPerSeed;
        int version = SurfaceGenerator.Version;
        int descriptorsBelow = VarietySampler.AuditSystemsPerSeed;
        int directions = SurfaceDescriptor.DefaultDirections;
        bool? csv = null;
        bool sheets = false;
        int threads = 0;
        string? scorecard = null, check = null, v5Report = null;
        bool v5 = false;
        for (int i = 1; i < args.Length; i++)
        {
            string a = args[i];
            string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException("missing value after " + a);
            switch (a)
            {
                case "--sample":
                    string s = Next();
                    perSeed = s == "reduced" ? VarietySampler.ReducedSystemsPerSeed : s == "audit" ? VarietySampler.AuditSystemsPerSeed :
                        s == "1m" ? VarietySampler.MillionSystemsPerSeed : throw new ArgumentException("unknown sample " + s);
                    break;
                case "--systems-per-seed": perSeed = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                case "--surface-version": version = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                case "--descriptors-below": descriptorsBelow = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                case "--directions": directions = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                case "--no-descriptors": descriptorsBelow = 0; break;
                case "--csv": csv = true; break;
                case "--no-csv": csv = false; break;
                case "--sheets": sheets = true; break;
                case "--threads": threads = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                case "--scorecard": scorecard = Next(); break;
                case "--check": check = Next(); break;
                case "--v5": v5 = true; break;
                case "--v5-report": v5Report = Next(); break;
                default:
                    Console.Error.WriteLine("unknown option " + a + "\n" + Usage);
                    return 2;
            }
        }
        Directory.CreateDirectory(outDir);
        string versions = $"SurfaceGenerator.Version {SurfaceGenerator.Version} (sampled at {version}), KspMapper.Version {KspMapper.Version}, " +
                          $"GroundLook.Version {GroundLook.Version}, CloudLook.Version {CloudLook.Version}, AtmosphereLook.Rules {AtmosphereLook.Rules}, " +
                          $"GeneratorVersion {GeneratorVersion.Current}";
        Console.WriteLine(versions);

        var watch = Stopwatch.StartNew();
        var sampler = new VarietySampler();
        Console.WriteLine($"column table: {sampler.ExpectedStars:N0} expected stars (Q16 total {sampler.TotalQ16}), {watch.Elapsed.TotalSeconds:0.0} s");
        if (v5) V5.SelfTest();
        List<Body> bodies = Sampler.Run(sampler, perSeed, version, descriptorsBelow, directions, threads, out int withSolid, v5);
        int systems = VarietySampler.Seeds.Count * perSeed;
        Console.WriteLine($"sampled {systems:N0} systems ({withSolid:N0} with solid bodies), {bodies.Count:N0} solid bodies in {watch.Elapsed.TotalSeconds:0} s");

        // Prefix samples: the reduced and audit samples are the first sample numbers of every seed.
        var blocks = new List<(string Name, int PerSeed)>();
        foreach (var (name, k) in new[] { ("reduced", VarietySampler.ReducedSystemsPerSeed), ("audit", VarietySampler.AuditSystemsPerSeed), ("1m", VarietySampler.MillionSystemsPerSeed) })
            if (k <= perSeed) blocks.Add((name, k));
        if (blocks.Count == 0 || blocks[blocks.Count - 1].PerSeed != perSeed) blocks.Add(("custom" + perSeed.ToString(CultureInfo.InvariantCulture), perSeed));

        // Clusters over each block whose bodies all have descriptors; the largest such block labels the bodies.
        var clusterOf = new Dictionary<string, DescriptorClusters>();
        var orbitClusterOf = new Dictionary<string, DescriptorClusters>();
        var orbitK8Of = new Dictionary<string, DescriptorClusters>();
        List<Body>? described = null;
        DescriptorClusters? describedClusters = null, describedOrbitClusters = null;
        foreach (var (name, k) in blocks)
        {
            List<Body> sub = bodies.Where(b => b.SystemNo % 1_000_000 < k).ToList();
            if (sub.Count == 0 || sub.Any(b => b.Descriptor == null)) continue;
            var t = Stopwatch.StartNew();
            DescriptorClusters c = DescriptorClusters.Run(sub.Select(b => b.Descriptor!.Vector()).ToArray(),
                DescriptorClusters.BlockWeights(SurfaceDescriptor.VectorBlocks), parallel: true);
            Console.WriteLine($"clusters [{name}]: {sub.Count:N0} bodies, {c.Iterations} iterations, {t.Elapsed.TotalSeconds:0.0} s");
            // The same k-means over the blocks seen from orbit only (SurfaceDescriptor.OrbitVisibleBlocks).
            t.Restart();
            DescriptorClusters o = DescriptorClusters.Run(sub.Select(b => b.Descriptor!.Vector()).ToArray(),
                DescriptorClusters.BlockWeights(SurfaceDescriptor.VectorBlocks, SurfaceDescriptor.OrbitVisibleBlocks), parallel: true);
            // And with k = 8: few enough clusters that one dominant look (the grey cratered ball) shows as one cluster.
            DescriptorClusters o8 = DescriptorClusters.Run(sub.Select(b => b.Descriptor!.Vector()).ToArray(),
                DescriptorClusters.BlockWeights(SurfaceDescriptor.VectorBlocks, SurfaceDescriptor.OrbitVisibleBlocks), k: 8, parallel: true);
            orbitK8Of[name] = o8;
            Console.WriteLine($"orbit-only clusters [{name}]: {o.Iterations} iterations (k = 8: {o8.Iterations}), {t.Elapsed.TotalSeconds:0.0} s");
            clusterOf[name] = c;
            orbitClusterOf[name] = o;
            for (int i = 0; i < sub.Count; i++)
            {
                sub[i].Cluster = c.Assignment[i];
                sub[i].OrbitCluster = o.Assignment[i];
            }
            described = sub;
            describedClusters = c;
            describedOrbitClusters = o;
        }

        string header = $"{versions}\nsample: {VarietySampler.Seeds.Count} seeds x {perSeed:N0} systems; descriptors on systems with sample number < {descriptorsBelow:N0}, {directions:N0} directions\n";
        string report = Analysis.Run(bodies, systems, withSolid, sampler.ExpectedStars, header);
        var sb = new StringBuilder(report);
        Extras.Run(sb, bodies, describedClusters, describedOrbitClusters, described);
        File.WriteAllText(Path.Combine(outDir, "analysis.txt"), sb.ToString());
        Console.WriteLine($"wrote analysis.txt, {watch.Elapsed.TotalSeconds:0} s");

        if (csv ?? bodies.Count <= 200_000)
        {
            using (var w = new StreamWriter(Path.Combine(outDir, "bodies.csv")))
            {
                w.WriteLine(Body.Header);
                foreach (Body b in bodies) w.WriteLine(b.Csv());
            }
            if (described != null)
                using (var w = new StreamWriter(Path.Combine(outDir, "descriptors.csv")))
                {
                    w.WriteLine(Body.DescriptorHeader);
                    foreach (Body b in described) w.WriteLine(b.DescriptorCsv());
                }
            Console.WriteLine("wrote bodies.csv" + (described != null ? " and descriptors.csv" : ""));
        }

        var results = new List<Scorecard.BlockResult>();
        var v5Text = v5 ? new StringBuilder("W8 projection: planet state at surface version " + V5.StateVersion + " on surfaces sampled at version " + version + "\n" + versions + "\n") : null;
        if (scorecard != null || check != null || v5)
        {
            foreach (var (name, k) in blocks)
            {
                List<Body> sub = bodies.Where(b => b.SystemNo % 1_000_000 < k).ToList();
                int subSystems = VarietySampler.Seeds.Count * k;
                string comment = $"{VarietySampler.Seeds.Count} seeds x {k:N0} systems ({subSystems:N0}), surface version {version}; " +
                                 (clusterOf.ContainsKey(name) ? $"descriptors on every body ({directions:N0} directions)" : "no desc.* lines (descriptors cover only the audit prefix)");
                Scorecard.BlockResult block = Scorecard.Block(name, comment, sub, subSystems, clusterOf.TryGetValue(name, out var c) ? c : null,
                    orbitClusterOf.TryGetValue(name, out var o) ? o : null, orbitK8Of.TryGetValue(name, out var o8) ? o8 : null);
                if (v5) block.Lines.AddRange(V5.Lines(sub, subSystems, v5Text, name));
                results.Add(block);
                Console.WriteLine($"scorecard block [{name}]: {sub.Count:N0} bodies, {watch.Elapsed.TotalSeconds:0} s");
            }
        }
        if (scorecard != null)
        {
            string head =
                $"# Variety scorecard, surface version {version} (research 30 §8.6; docs/surface-features-plan.md, Test strategy).\n" +
                "# Written by tools/research/VarietyAudit (README.md there); do not edit by hand. Blocks: [reduced] = sample numbers\n" +
                "# 0-249 of each seed (1,000 systems; VarietyRegressionTests pins its keys.* lines), [audit] = 0-4,999 (the 2026-12-09\n" +
                "# audit's 20,000 systems), [1m] = 0-74,249 (about a million bodies). keys.* lines use the frozen L3-v4 key\n" +
                "# (Core LookKeyV4); look.* the audit's 384-direction measurement; desc.* the descriptors (SurfaceDescriptor vector\n" +
                "# version 1) and their k-means clusters; nmi.* MI / min(H). sample.* lines: what the sample depends on besides the\n" +
                "# surface generator (mapper, cloud look, pool limits); when they differ, regenerate this file. Class rows: bodies,\n" +
                "# share, collision-effective looks, entropy-effective looks (plug-in), plug-in entropy (bits), entropy-effective\n" +
                "# looks (Miller-Madow, Chao-Shen), same-look pairs. keys.class.smallestLarge counts classes with at least\n" +
                $"# {VarietyScorecard.MinClassPairs} same-look pairs. desc.clusterTop7Share / Top20Share (k = 64, all blocks) are\n" +
                "# research 30's metric; at version 4 top 7 is well under its 25 % target and top 20 near its 45 %, although the grey\n" +
                "# cratered ball is 31.8 % of bodies: relief and hypsometry split that look. desc.orbitCluster* (the same k-means over\n" +
                "# the blocks seen from orbit) and desc.orbitK8Top1Share (the largest of 8 orbit-only clusters) do show it; which one\n" +
                "# the floors use is for the owner's wave 0 review.\n" +
                $"# {versions}\n\n";
            Scorecard.Write(scorecard, head, results);
            Console.WriteLine("wrote " + scorecard);
        }
        int diffs = check != null ? Scorecard.Check(check, results) : 0;
        if (v5Text != null)
        {
            string path = v5Report ?? Path.Combine(outDir, "v5-projection.txt");
            File.WriteAllText(path, v5Text.ToString());
            Console.WriteLine("wrote " + path);
        }

        if (sheets) Sheets.Write(outDir, bodies, described, version);
        Console.WriteLine("done in " + watch.Elapsed.TotalSeconds.ToString("0") + " s");
        return diffs == 0 ? 0 : 1;
    }
}
