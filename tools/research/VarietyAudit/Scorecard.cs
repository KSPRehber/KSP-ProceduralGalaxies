// Variety audit: scorecard blocks (tests/variety/scorecard-v<N>.txt). The keys.* lines come from Core
// (VarietyScorecard.KeyLines, which the reduced regression test recomputes); this adds the measured lines: look.* from the
// 384-direction measurement, desc.* from the descriptors and their clusters, nmi.* from the choice labels.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Surface.Variety;

internal static class Scorecard
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>What may decide a choice: the targets say NMI(regime or archetype, any downstream choice) ≤ 0.6.</summary>
    public static readonly (string Name, Func<Body, string> Sel)[] Upstream =
    {
        ("kind", b => b.Kind),
        ("class", b => b.ClassKey),
        ("style", b => b.Style),
        ("atmosphere", Analysis.AtmClass),
        ("archetype", Metrics.Archetype),
    };

    /// <summary>Downstream choices and looks (the audit's coupling table, research 30 §8.6).</summary>
    public static readonly (string Name, Func<Body, string> Sel)[] Downstream =
    {
        ("groundSet", Analysis.GroundSet),
        ("scatterAsset", b => b.ScatterAsset),
        ("paletteBucket", Analysis.MidBucket),
        ("cloudKind", b => b.Cloud),
        ("skyBucket", Analysis.SkyBucket),
        ("orbitColour", b => Color.Bucket(b.OrbitL, b.OrbitA, b.OrbitB)),
        ("reliefBucket", Analysis.ReliefBucket),
        ("b3Flags", Analysis.FeatureFlags),
        ("b6Flags", Analysis.LandformFlags),
        ("craterRegime", Analysis.CraterRegime),
        ("mountains", b => b.HasMountains ? "1" : "0"),
    };

    public sealed class BlockResult
    {
        public string Name = "";
        public string Comment = "";
        public List<KeyValuePair<string, string>> Lines = new();
    }

    /// <summary>One block: the keys.* lines, then look.*, desc.* (when every body has a descriptor) and nmi.*.</summary>
    public static BlockResult Block(string name, string comment, List<Body> B, int systemsSampled, DescriptorClusters? clusters,
        DescriptorClusters? orbitClusters, DescriptorClusters? orbitK8)
    {
        // sample.* first (what the sample depends on besides the surface: mapper, pool limits, cloud look), then keys.*.
        var lines = new List<KeyValuePair<string, string>>(VarietyScorecard.SampleLines(PoolLimits.Default));
        lines.AddRange(VarietyScorecard.KeyLines(systemsSampled,
            B.Select(b => b.SystemNo).ToArray(), B.Select(b => b.ClassKey).ToArray(), B.Select(b => b.L2Key).ToArray(), B.Select(b => b.L3Key).ToArray()));
        void Add(string k, string v) => lines.Add(new KeyValuePair<string, string>(k, v));
        string Fx(double v, int d) => VarietyScorecard.Fix(v, d);
        int n = B.Count;
        double Share(Func<Body, bool> f) => n > 0 ? (double)B.Count(f) / n : 0;

        // look.*: from the per-body measurement over 384 directions (the 2026-12-09 audit's definitions).
        LookDistribution l5 = LookDistribution.Of(B.Select(Analysis.L5));
        Add("look.l5.distinct", l5.Distinct.ToString(Inv));
        Add("look.l5.effective", Fx(l5.EffectiveLooks, 1));
        Add("look.l5.collisionEffective", Fx(l5.CollisionEffective, 1));
        Add("look.l5.topShare", Fx(l5.TopShare, 6));
        Add("look.jointCoreBits", Fx(Analysis.JointCoreBits(B), 4));
        Add("look.orbitLabCells", B.Select(Metrics.OrbitLabCell).Distinct().Count().ToString(Inv));
        Add("look.archetypeShare", Fx(Share(b => Metrics.Archetype(b) != "other"), 6));
        Add("look.greyBallShare", Fx(Share(Metrics.GreyBall), 6));
        Add("look.hiddenShare", Fx(Share(Metrics.Hidden), 6));
        LookDistribution covered = LookDistribution.Of(B.Where(Metrics.Hidden).Select(b => b.L3Key));
        Add("look.covered.collisionEffective", Fx(covered.CollisionEffective, 1));
        Add("look.visibleLiquidShare", Fx(Share(Metrics.VisibleLiquid), 6));
        LookDistribution clouds = LookDistribution.Of(B.Select(b => b.Cloud));
        Add("look.cloudKinds", clouds.Sorted.Count(kv => kv.Key != "None").ToString(Inv));
        var cloudOnly = clouds.Sorted.Where(kv => kv.Key != "None").ToList();
        Add("look.topCloudLookShare", Fx(cloudOnly.Count > 0 ? (double)cloudOnly[0].Value / n : 0, 6) + " " + (cloudOnly.Count > 0 ? cloudOnly[0].Key : "-"));
        Add("look.groundSets", B.Select(Analysis.GroundSet).Distinct().Count().ToString(Inv));
        Add("look.flaggedShare", Fx(Share(Metrics.Flagged), 6));
        Add("look.flaggedStrictShare", Fx(Share(Metrics.FlaggedStrict), 6));
        var famCounts = B.Select(b => (Analysis.FeatureFlags(b) + Analysis.LandformFlags(b)).Count(c => c != '-')).OrderBy(x => x).ToArray();
        Add("look.featureFamilies", "p10 " + famCounts[(int)(0.1 * (n - 1))] + " p50 " + famCounts[(n - 1) / 2] + " p90 " + famCounts[(int)(0.9 * (n - 1))]);
        var mc = B.Where(b => b.ClassKey == "Moon/Classic").ToList();
        if (mc.Count > 1)
            Add("look.moonClassicAbSd", Fx(Sd(mc.Select(b => b.SurfA)), 2) + " " + Fx(Sd(mc.Select(b => b.SurfB)), 2));
        int probes = Math.Min(4000, n);
        int[] probe = Analysis.Shuffled(n, 12345).Take(probes).ToArray();
        Analysis.Nearest(B, Analysis.Vec, probe, out int[] nnIdx, out double[] nnDist);
        int sameKind = 0;
        for (int p = 0; p < probes; p++)
            if (B[probe[p]].Kind == B[nnIdx[p]].Kind) sameKind++;
        Add("look.kindByNearest", Fx((double)sameKind / probes, 4));
        Add("look.nearTwinShare", Fx((double)nnDist.Count(d => d < 1) / probes, 4));

        // desc.*: descriptors and clusters, when every body of the block has a descriptor.
        if (n > 0 && B.All(b => b.Descriptor != null) && clusters != null)
        {
            Add("desc.bodies", n.ToString(Inv));
            Add("desc.clusters", clusters.Sizes.Length + " k-means, seed 0x" + DescriptorClusters.DefaultSeed.ToString("X16", Inv) + ", " + clusters.Iterations + " iterations");
            Add("desc.clusterTop7Share", Fx(clusters.TopShare(7), 6));
            Add("desc.clusterTop20Share", Fx(clusters.TopShare(20), 6));
            if (orbitClusters != null)
            {
                Add("desc.orbitClusterTop7Share", Fx(orbitClusters.TopShare(7), 6));
                Add("desc.orbitClusterTop20Share", Fx(orbitClusters.TopShare(20), 6));
                Add("desc.orbitClusterTop1Share", Fx(orbitClusters.TopShare(1), 6));
            }
            if (orbitK8 != null) Add("desc.orbitK8Top1Share", Fx(orbitK8.TopShare(1), 6));
            Add("desc.orbitOkCells", B.Select(Metrics.OrbitOkCell).Distinct().Count().ToString(Inv));
            var albedoContrast = B.Select(b => b.Descriptor!.BareSd[0]).ToArray();
            Add("desc.bareLightnessSd", "median " + Fx(Median(albedoContrast), 4) + " sd " + Fx(Sd(albedoContrast), 4));
            double[][] z = Standardised(B);
            Add("desc.siblingDistance", DistanceLine(SiblingDistances(B, z)));
            Add("desc.randomPairDistance", DistanceLine(RandomPairDistances(z, 20_000)));
            Add("desc.nearestDistance", DistanceLine(NearestDistances(z, Math.Min(2000, n))));
        }

        // nmi.*: normalised mutual information MI / min(H) between what decides and what is decided.
        var up = Upstream.Select(u => (u.Name, Col: B.Select(u.Sel).ToArray())).ToList();
        var down = Downstream.Select(d => (d.Name, Col: B.Select(d.Sel).ToArray())).ToList();
        foreach (var (un, uc) in up)
            foreach (var (dn, dc) in down)
                Add("nmi." + un + "." + dn, Fx(LookInformation.Nmi(uc, dc), 3));
        return new BlockResult { Name = name, Comment = comment, Lines = lines };
    }

    /// <summary>Descriptor vectors standardised and block-weighted as the clusters use them.</summary>
    public static double[][] Standardised(List<Body> B)
    {
        double[][] rows = B.Select(b => b.Descriptor!.Vector()).ToArray();
        double[] w = DescriptorClusters.BlockWeights(SurfaceDescriptor.VectorBlocks);
        return DescriptorClusters.Standardise(rows, w);
    }

    private static string DistanceLine(double[] d)
    {
        if (d.Length == 0) return "-";
        Array.Sort(d);
        return "n " + d.Length + " p10 " + VarietyScorecard.Fix(d[(int)(0.1 * (d.Length - 1))], 3) + " median " +
               VarietyScorecard.Fix(d[(d.Length - 1) / 2], 3) + " p90 " + VarietyScorecard.Fix(d[(int)(0.9 * (d.Length - 1))], 3);
    }

    private static double Dist(double[] a, double[] b)
    {
        double s = 0;
        for (int k = 0; k < a.Length; k++)
        {
            double e = a[k] - b[k];
            s += e * e;
        }
        return Math.Sqrt(s);
    }

    private static double[] SiblingDistances(List<Body> B, double[][] z)
    {
        var d = new List<double>();
        int i = 0;
        while (i < B.Count)
        {
            int j = i;
            while (j < B.Count && B[j].SystemNo == B[i].SystemNo) j++;
            for (int a = i; a < j; a++)
                for (int b = a + 1; b < j; b++) d.Add(Dist(z[a], z[b]));
            i = j;
        }
        return d.ToArray();
    }

    private static double[] RandomPairDistances(double[][] z, int pairs)
    {
        int n = z.Length;
        if (n < 2) return Array.Empty<double>();
        int[] a = Analysis.Shuffled(n, 777), b = Analysis.Shuffled(n, 778);
        var d = new List<double>();
        for (int i = 0; i < pairs; i++)
        {
            int x = a[i % n], y = b[(i * 7 + 3) % n];
            if (x != y) d.Add(Dist(z[x], z[y]));
        }
        return d.ToArray();
    }

    private static double[] NearestDistances(double[][] z, int probes)
    {
        int n = z.Length;
        int[] probe = Analysis.Shuffled(n, 999).Take(probes).ToArray();
        var d = new double[probes];
        System.Threading.Tasks.Parallel.For(0, probes, p =>
        {
            int i = probe[p];
            double best = double.MaxValue;
            for (int j = 0; j < n; j++)
                if (j != i)
                {
                    double e = Dist(z[i], z[j]);
                    if (e < best) best = e;
                }
            d[p] = best;
        });
        return d;
    }

    private static double Median(double[] v)
    {
        var s = (double[])v.Clone();
        Array.Sort(s);
        return s.Length == 0 ? 0 : s[(s.Length - 1) / 2];
    }

    private static double Sd(IEnumerable<double> v)
    {
        double[] a = v.ToArray();
        if (a.Length == 0) return 0;
        double m = a.Average();
        return Math.Sqrt(a.Select(x => (x - m) * (x - m)).Average());
    }

    // ---- the file ----

    /// <summary>Writes (or replaces) <paramref name="blocks"/> in the scorecard at <paramref name="path"/>, keeping other blocks.</summary>
    public static void Write(string path, string header, IReadOnlyList<BlockResult> blocks)
    {
        var order = new List<string>();
        var text = new Dictionary<string, string>(StringComparer.Ordinal);
        if (File.Exists(path))
        {
            // Keep blocks this run does not write, as their raw text.
            string name = "";
            var sb = new StringBuilder();
            foreach (string raw in File.ReadAllText(path).Split('\n'))
            {
                string line = raw.TrimEnd('\r');
                if (line.StartsWith("[", StringComparison.Ordinal))
                {
                    if (name.Length > 0) text[name] = sb.ToString();
                    name = line.Substring(1, line.IndexOf(']') - 1);
                    order.Add(name);
                    sb.Clear();
                }
                if (name.Length > 0) sb.Append(line).Append('\n');
            }
            if (name.Length > 0) text[name] = sb.ToString();
        }
        foreach (BlockResult b in blocks)
        {
            var sb = new StringBuilder();
            sb.Append('[').Append(b.Name).Append("]\n");
            foreach (string c in b.Comment.Split('\n')) sb.Append("# ").Append(c).Append('\n');
            foreach (var kv in b.Lines) sb.Append(kv.Key).Append(' ').Append(kv.Value).Append('\n');
            sb.Append('\n');
            if (!order.Contains(b.Name)) order.Add(b.Name);
            text[b.Name] = sb.ToString();
        }
        string[] rank = { "reduced", "audit", "1m" };
        order = order.OrderBy(o => Array.IndexOf(rank, o) < 0 ? rank.Length : Array.IndexOf(rank, o)).ThenBy(o => o, StringComparer.Ordinal).ToList();
        var all = new StringBuilder(header);
        foreach (string o in order) all.Append(text[o].TrimEnd('\n')).Append("\n\n");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path, all.ToString().TrimEnd('\n') + "\n");
    }

    /// <summary>Compares <paramref name="blocks"/> line by line with the committed file; prints and counts differences.</summary>
    public static int Check(string path, IReadOnlyList<BlockResult> blocks)
    {
        var committed = VarietyScorecard.Parse(File.ReadAllText(path));
        int diffs = 0;
        foreach (BlockResult b in blocks)
        {
            if (!committed.TryGetValue(b.Name, out var lines))
            {
                Console.WriteLine($"check: block [{b.Name}] is not in {path}");
                diffs++;
                continue;
            }
            // The opt-in families (--v5: keys5.*, base.*) are compared only where the committed block has them.
            bool Has(string family) => lines.Any(l => l.Key.StartsWith(family, StringComparison.Ordinal));
            bool hasKeys5 = Has("keys5."), hasBase = Has("base.");
            foreach (var kv in b.Lines)
            {
                if (!hasKeys5 && kv.Key.StartsWith("keys5.", StringComparison.Ordinal) || !hasBase && kv.Key.StartsWith("base.", StringComparison.Ordinal)) continue;
                string? v = VarietyScorecard.Value(lines, kv.Key);
                if (v == kv.Value) continue;
                Console.WriteLine($"check [{b.Name}] {kv.Key}: committed {v ?? "(missing)"}, now {kv.Value}");
                diffs++;
            }
        }
        Console.WriteLine(diffs == 0 ? $"check: every line matches {path}" : $"check: {diffs} differences from {path}");
        return diffs;
    }
}
