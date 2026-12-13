// Variety audit: report sections added in wave 0 (unit W1): the collision view per level, within-system repeats and
// per-class rows (research 30 §8.5), descriptors and their clusters, and the NMI table (§8.6).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Surface.Variety;

internal static class Extras
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static string F(double v, string fmt = "0.00") => v.ToString(fmt, Inv);
    private static string P(double part, double whole, string fmt = "0.0") => (whole > 0 ? 100 * part / whole : 0).ToString(fmt, Inv) + "%";

    public static void Run(StringBuilder sb, List<Body> B, DescriptorClusters? clusters, DescriptorClusters? orbitClusters, List<Body>? described)
    {
        int n = B.Count;
        sb.AppendLine("=== 12. Collision view: what a player meets (research 30 §8.5) ===");
        sb.AppendLine("  Expected same-look pairs among 1,000 random bodies = C(1000, 2) x sum p^2; collision-effective looks = 1 / sum p^2");
        sb.AppendLine("  (unbiased estimate sum c(c-1) / (n(n-1))). Entropy: plug-in, Miller-Madow, Chao-Shen (bits; effective = 2^H).");
        sb.AppendLine("  level   distinct   H      MM     CS     2^H     2^MM    2^CS    Chao1   coll.eff  pairs/1000  top     sys.repeat  sib.pairs.same");
        foreach (var (name, sel) in new (string, Func<Body, string>)[] { ("L1", Analysis.L1), ("L2", Analysis.L2), ("L3", Analysis.L3), ("L4", Analysis.L4), ("L5", Analysis.L5) })
        {
            string[] keys = B.Select(sel).ToArray();
            LookDistribution d = LookDistribution.Of(keys);
            SystemRepeats r = SystemRepeats.Of(B.Select(b => b.SystemNo).ToArray(), keys);
            sb.AppendLine($"  {name,-5} {d.Distinct,9}  {F(d.EntropyBits),5}  {F(d.MillerMadowBits),5}  {F(d.ChaoShenBits),5}  {F(d.EffectiveLooks, "0"),6}  " +
                          $"{F(Math.Pow(2, d.MillerMadowBits), "0"),6}  {F(Math.Pow(2, d.ChaoShenBits), "0"),6}  {F(d.Chao1, "0"),6}  " +
                          $"{F(d.CollisionEffective, "0.0"),8}  {F(d.PairsPer1000, "0.0"),10}  {P(d.TopShare * n, n, "0.00"),6}  {P(r.SystemsWithRepeat, r.Systems, "0.00"),9}  {P(r.SameLookSiblingPairs, r.SiblingPairs, "0.00"),9}");
        }
        SystemRepeats r3 = SystemRepeats.Of(B.Select(b => b.SystemNo).ToArray(), B.Select(b => b.L3Key).ToArray());
        sb.AppendLine($"  L3 inside systems: {r3.Systems} systems with solid bodies, {r3.MultiBodySystems} with two or more; {r3.SystemsWithRepeat} repeat an L3 look " +
                      $"({P(r3.SystemsWithRepeat, r3.Systems, "0.00")} of systems, {P(r3.SystemsWithRepeat, r3.MultiBodySystems, "0.00")} of multi-body systems); " +
                      $"{r3.SameLookSiblingPairs} of {r3.SiblingPairs} sibling pairs share one ({P(r3.SameLookSiblingPairs, r3.SiblingPairs, "0.00")})");
        sb.AppendLine();
        sb.AppendLine("  L3 inside each kind x style class (all classes; 'large' = at least 2% of bodies):");
        sb.AppendLine("  class                  n       share   coll.eff  2^H     2^MM    2^CS    pairs      top look in class");
        IReadOnlyList<ClassLooks> rows = ClassLooks.Of(B.Select(b => b.ClassKey).ToArray(), B.Select(b => b.L3Key).ToArray());
        foreach (ClassLooks c in rows)
            sb.AppendLine($"  {c.Name,-22} {c.Looks.N,6}  {P(c.Share * n, n, "0.00"),6}  {F(c.Looks.N > 1 ? c.Looks.CollisionEffective : 1, "0.0"),7}  " +
                          $"{F(c.Looks.EffectiveLooks, "0"),6}  {F(Math.Pow(2, c.Looks.MillerMadowBits), "0"),6}  {F(Math.Pow(2, c.Looks.ChaoShenBits), "0"),6}  {c.Looks.SamePairs,9}  " +
                          $"{P(c.Looks.TopShare * c.Looks.N, c.Looks.N, "0.0")}{(c.Share >= VarietyScorecard.LargeClassShare ? "  large" : "")}");
        sb.AppendLine($"  weighted mean H(L3 | class) {F(ClassLooks.WeightedEntropyBits(rows))} bits plug-in, {F(ClassLooks.WeightedMillerMadowBits(rows))} Miller-Madow, " +
                      $"{F(ClassLooks.WeightedChaoShenBits(rows))} Chao-Shen");
        sb.AppendLine();

        // ===== 13. descriptors =====
        sb.AppendLine("=== 13. Descriptors (Core SurfaceDescriptor, vector version " + SurfaceDescriptor.VectorVersion + ") and clusters ===");
        if (described == null || described.Count == 0 || clusters == null)
        {
            sb.AppendLine("  no descriptors in this run");
        }
        else
        {
            int m = described.Count;
            sb.AppendLine($"  {m} bodies with a descriptor ({described[0].Descriptor!.Directions} directions each); k-means k = {clusters.Sizes.Length}, " +
                          $"seed 0x{DescriptorClusters.DefaultSeed:X16}, {clusters.Iterations} iterations, inertia {F(clusters.Inertia, "0")}");
            sb.AppendLine($"  largest 7 clusters hold {P(clusters.TopShare(7) * m, m)}, largest 20 {P(clusters.TopShare(20) * m, m)} of described bodies");
            if (orbitClusters != null)
                sb.AppendLine($"  orbit-only clusters (blocks {string.Join(", ", SurfaceDescriptor.OrbitVisibleBlocks)}: albedo spectrum, colour, cover, features; " +
                              $"{orbitClusters.Iterations} iterations): largest {P(orbitClusters.TopShare(1) * m, m)}, largest 7 {P(orbitClusters.TopShare(7) * m, m)}, " +
                              $"largest 20 {P(orbitClusters.TopShare(20) * m, m)}");
            sb.AppendLine("  per class (median): relief P1-P99 km, height sd km, share of slopes over 8 deg, height power in l 1-4 / 5-32, albedo power l 1-4 share, bare OKLab L/a/b, OKLab L sd, biome entropy");
            foreach (var g in described.GroupBy(b => b.ClassKey).OrderByDescending(g => g.Count()).Take(20))
            {
                double Med(Func<SurfaceDescriptor, double> f)
                {
                    double[] v = g.Select(b => f(b.Descriptor!)).OrderBy(x => x).ToArray();
                    return v[(v.Length - 1) / 2];
                }
                double LowShare(double[] p)
                {
                    double t = 0, lo = 0;
                    for (int l = 1; l < p.Length; l++)
                    {
                        t += p[l];
                        if (l <= 4) lo += p[l];
                    }
                    return t > 0 ? lo / t : 0;
                }
                sb.AppendLine($"    {g.Key,-22} {g.Count(),6}  relief {F(Med(d => (d.HeightP99M - d.HeightP1M) / 1000), "0.0"),5}  sd {F(Med(d => d.HeightStdM / 1000), "0.00"),5}  " +
                              $"steep {F(Med(d => d.Slopes.Skip(4).Sum()), "0.000")}  hLow {F(Med(d => LowShare(d.HeightPower)), "0.00")}  aLow {F(Med(d => LowShare(d.AlbedoPower)), "0.00")}  " +
                              $"Lab {F(Med(d => d.BareMean[0]), "0.00")}/{F(Med(d => d.BareMean[1]), "0.000")}/{F(Med(d => d.BareMean[2]), "0.000")}  " +
                              $"Lsd {F(Med(d => d.BareSd[0]), "0.000")}  biomeH {F(Med(d => d.BiomeEntropyBits), "0.00")}");
            }
            sb.AppendLine("  the 20 largest clusters: share, the classes in it, median orbit OKLab, median relief");
            var byCluster = described.GroupBy(b => b.Cluster).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).Take(20);
            foreach (var g in byCluster)
            {
                double[] L = g.Select(b => b.Descriptor!.OrbitMean[0]).OrderBy(x => x).ToArray();
                double[] rel = g.Select(b => (b.Descriptor!.HeightP99M - b.Descriptor!.HeightP1M) / 1000).OrderBy(x => x).ToArray();
                sb.AppendLine($"    cluster {g.Key,2}: {P(g.Count(), m),6}  orbit L {F(L[(L.Length - 1) / 2], "0.00")}  relief {F(rel[(rel.Length - 1) / 2], "0.0")} km  " +
                              string.Join(", ", g.GroupBy(b => b.ClassKey).OrderByDescending(x => x.Count()).Take(4).Select(x => x.Key + " " + P(x.Count(), g.Count(), "0"))));
            }
            if (orbitClusters != null)
            {
                sb.AppendLine("  the 10 largest orbit-only clusters: share, grey-ball share inside, the classes in it, median orbit OKLab L");
                foreach (var g in described.GroupBy(b => b.OrbitCluster).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).Take(10))
                {
                    double[] L = g.Select(b => b.Descriptor!.OrbitMean[0]).OrderBy(x => x).ToArray();
                    sb.AppendLine($"    orbit cluster {g.Key,2}: {P(g.Count(), m),6}  grey ball {P(g.Count(Metrics.GreyBall), g.Count(), "0"),4}  orbit L {F(L[(L.Length - 1) / 2], "0.00")}  " +
                                  string.Join(", ", g.GroupBy(b => b.ClassKey).OrderByDescending(x => x.Count()).Take(4).Select(x => x.Key + " " + P(x.Count(), g.Count(), "0"))));
                }
            }
        }
        sb.AppendLine();

        // ===== 14. NMI table =====
        sb.AppendLine("=== 14. NMI table: MI / min(H) between what decides (rows) and each downstream choice (columns); target <= 0.6 for regime and archetype ===");
        var up = Scorecard.Upstream.Select(u => (u.Name, Col: B.Select(u.Sel).ToArray())).ToList();
        var down = Scorecard.Downstream.Select(d => (d.Name, Col: B.Select(d.Sel).ToArray())).ToList();
        sb.AppendLine("  " + "".PadRight(12) + string.Join("", down.Select(d => d.Name.PadLeft(14))));
        foreach (var (un, uc) in up)
            sb.AppendLine("  " + un.PadRight(12) + string.Join("", down.Select(d => F(LookInformation.Nmi(uc, d.Col), "0.00").PadLeft(14))));
        sb.AppendLine("  share of each choice's entropy the row explains, I / H(choice):");
        foreach (var (un, uc) in up)
            sb.AppendLine("  " + un.PadRight(12) + string.Join("", down.Select(d => F(LookInformation.ExplainedShare(uc, d.Col), "0.00").PadLeft(14))));
        if (described != null && described.Count > 0 && clusters != null)
        {
            string[] cl = described.Select(b => b.Cluster.ToString(Inv)).ToArray();
            sb.AppendLine("  descriptor cluster against the labels (described bodies): " + string.Join(", ",
                new (string, Func<Body, string>)[] { ("kind", b => b.Kind), ("class", b => b.ClassKey), ("archetype", Metrics.Archetype), ("L3", b => b.L3Key) }
                    .Select(t => t.Item1 + " " + F(LookInformation.Nmi(cl, described.Select(t.Item2).ToArray()), "0.00"))));
        }
        sb.AppendLine();
    }
}
