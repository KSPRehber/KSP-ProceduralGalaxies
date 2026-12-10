using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Determinism;

namespace ProceduralGalaxies.Core.Surface.Variety
{
    /// <summary>
    /// How often each look occurs in a sample of bodies, and the variety numbers of research 30 §8.5 and §8.6: plug-in,
    /// Miller-Madow and Chao-Shen entropy, Chao1, Good-Turing coverage, and the collision view (the unbiased estimate of
    /// Σp², the collision-effective number of looks 1 / Σp², and the expected same-look pairs among 1,000 random bodies).
    /// <para>Deterministic: counts are summed in a fixed order (count descending, then key in ordinal order) with
    /// <see cref="DetMath"/> only, so the same sample gives the same numbers on every runtime.</para>
    /// </summary>
    public sealed class LookDistribution
    {
        internal const double Ln2 = 0.69314718055994530942;
        /// <summary>Pairs among 1,000 bodies: C(1000, 2).</summary>
        public const double PairsOf1000 = 499_500;

        private LookDistribution(int n, List<KeyValuePair<string, int>> sorted)
        {
            N = n;
            Sorted = sorted.AsReadOnly();
            Distinct = sorted.Count;
            double h = 0;
            long pairs = 0;
            foreach (KeyValuePair<string, int> kv in sorted)
            {
                int c = kv.Value;
                if (c == 1) Singletons++;
                if (c == 2) Doubletons++;
                pairs += (long)c * (c - 1) / 2;
                double p = (double)c / n;
                h -= p * Log2(p);
            }
            EntropyBits = h;
            SamePairs = pairs;
            ChaoShenBits = ChaoShen(n, sorted, Singletons);
            Digest = DigestOf(sorted);
        }

        /// <summary>Counts the looks of <paramref name="keys"/> (one key per body).</summary>
        public static LookDistribution Of(IEnumerable<string> keys)
        {
            if (keys == null) throw new ArgumentNullException(nameof(keys));
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            int n = 0;
            foreach (string k in keys)
            {
                if (k == null) throw new ArgumentException("A look key is null.", nameof(keys));
                counts.TryGetValue(k, out int c);
                counts[k] = c + 1;
                n++;
            }
            var sorted = new List<KeyValuePair<string, int>>(counts);
            sorted.Sort((a, b) => a.Value != b.Value ? b.Value.CompareTo(a.Value) : string.CompareOrdinal(a.Key, b.Key));
            return new LookDistribution(n, sorted);
        }

        /// <summary>Bodies counted.</summary>
        public int N { get; }
        /// <summary>Distinct looks seen.</summary>
        public int Distinct { get; }
        /// <summary>Looks seen exactly once (f1).</summary>
        public int Singletons { get; }
        /// <summary>Looks seen exactly twice (f2).</summary>
        public int Doubletons { get; }
        /// <summary>Every look with its count, most common first (ties in ordinal key order).</summary>
        public IReadOnlyList<KeyValuePair<string, int>> Sorted { get; }
        /// <summary>Pairs of bodies in the sample that share a look: Σ c(c − 1) / 2.</summary>
        public long SamePairs { get; }
        /// <summary>Plug-in (maximum-likelihood) entropy, bits.</summary>
        public double EntropyBits { get; }
        /// <summary>Chao-Shen coverage-adjusted entropy (Horvitz-Thompson), bits.</summary>
        public double ChaoShenBits { get; }
        /// <summary>FNV-1a 64 of every (look, count) in <see cref="Sorted"/> order: changes when any body's look changes.</summary>
        public ulong Digest { get; }

        /// <summary>Miller-Madow corrected entropy: plug-in + (K − 1) / (2 N ln 2), bits.</summary>
        public double MillerMadowBits => N > 0 ? EntropyBits + (Distinct - 1) / (2.0 * N * Ln2) : 0;
        /// <summary>Entropy-effective looks, 2^H (plug-in).</summary>
        public double EffectiveLooks => Pow2(EntropyBits);
        /// <summary>Chao1 estimate of all looks, seen and unseen (bias-corrected when no look is seen twice).</summary>
        public double Chao1 => Doubletons > 0 ? Distinct + (double)Singletons * Singletons / (2.0 * Doubletons) : Distinct + Singletons * (Singletons - 1) / 2.0;
        /// <summary>Good-Turing coverage: the chance that the next body's look was already seen.</summary>
        public double Coverage => N > 0 ? 1 - (double)Singletons / N : 0;
        /// <summary>Unbiased estimate of Σp²: Σ c(c − 1) / (N (N − 1)); NaN below two bodies.</summary>
        public double CollisionProbability => N > 1 ? 2.0 * SamePairs / ((double)N * (N - 1)) : double.NaN;
        /// <summary>Collision-effective looks, 1 / Σp²: the number of equally likely looks a player effectively draws from.</summary>
        public double CollisionEffective => 1 / CollisionProbability;
        /// <summary>Rényi-2 entropy, −log2 Σp², bits.</summary>
        public double Renyi2Bits => -Log2(CollisionProbability);
        /// <summary>Expected same-look pairs among 1,000 random bodies: C(1000, 2) × Σp².</summary>
        public double PairsPer1000 => PairsOf1000 * CollisionProbability;
        /// <summary>Share of the most common look.</summary>
        public double TopShare => TopShareOf(1);

        /// <summary>Share of the <paramref name="k"/> most common looks together.</summary>
        public double TopShareOf(int k)
        {
            if (N == 0) return 0;
            long sum = 0;
            for (int i = 0; i < k && i < Sorted.Count; i++) sum += Sorted[i].Value;
            return (double)sum / N;
        }

        /// <summary>The fewest most-common looks that together hold at least <paramref name="share"/> of the bodies.</summary>
        public int LooksCovering(double share)
        {
            long acc = 0;
            for (int i = 0; i < Sorted.Count; i++)
            {
                acc += Sorted[i].Value;
                if (acc >= share * N) return i + 1;
            }
            return Sorted.Count;
        }

        internal static double Log2(double x) => DetMath.Log(x) / Ln2;

        internal static double Pow2(double bits) => DetMath.Exp(bits * Ln2);

        private static double ChaoShen(int n, List<KeyValuePair<string, int>> sorted, int singletons)
        {
            if (n == 0) return 0;
            int f1 = singletons == n ? n - 1 : singletons;
            double coverage = 1 - (double)f1 / n;
            double h = 0;
            foreach (KeyValuePair<string, int> kv in sorted)
            {
                double pa = coverage * kv.Value / n;
                if (pa <= 0) continue;
                double seen = 1 - DetMath.Exp(n * DetMath.Log(1 - pa)); // chance the look shows up at all in n draws
                h -= pa * DetMath.Log(pa) / seen;
            }
            return h / Ln2;
        }

        private static ulong DigestOf(List<KeyValuePair<string, int>> sorted)
        {
            ulong h = 14695981039346656037UL;
            foreach (KeyValuePair<string, int> kv in sorted)
            {
                h = Fnv(h, kv.Key);
                h = Fnv(h, "\t" + kv.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\n");
            }
            return h;
        }

        internal static ulong Fnv(ulong h, string s)
        {
            foreach (char c in s)
            {
                h ^= c;
                h *= 1099511628211UL;
            }
            return h;
        }
    }

    /// <summary>
    /// Same looks inside a system (research 30 §8.3): how many systems hold two bodies with the same look, and how many
    /// sibling pairs share one. Bodies are grouped by a system number; the result does not depend on body order.
    /// </summary>
    public sealed class SystemRepeats
    {
        private SystemRepeats() { }

        /// <summary>Systems with at least one counted body.</summary>
        public int Systems { get; private set; }
        /// <summary>Systems with two or more counted bodies.</summary>
        public int MultiBodySystems { get; private set; }
        /// <summary>Systems holding at least two bodies with the same look.</summary>
        public int SystemsWithRepeat { get; private set; }
        /// <summary>Pairs of bodies in the same system.</summary>
        public long SiblingPairs { get; private set; }
        /// <summary>Pairs of bodies in the same system with the same look.</summary>
        public long SameLookSiblingPairs { get; private set; }

        /// <summary>Share of systems (with at least one counted body) that repeat a look.</summary>
        public double RepeatShare => Systems > 0 ? (double)SystemsWithRepeat / Systems : 0;
        /// <summary>Share of systems with two or more bodies that repeat a look.</summary>
        public double RepeatShareOfMulti => MultiBodySystems > 0 ? (double)SystemsWithRepeat / MultiBodySystems : 0;
        /// <summary>Share of sibling pairs with the same look.</summary>
        public double SiblingPairSameShare => SiblingPairs > 0 ? (double)SameLookSiblingPairs / SiblingPairs : 0;

        /// <summary>Counts repeats; <paramref name="systemOf"/>[i] is body i's system number, <paramref name="keyOf"/>[i] its look.</summary>
        public static SystemRepeats Of(IReadOnlyList<int> systemOf, IReadOnlyList<string> keyOf)
        {
            if (systemOf == null) throw new ArgumentNullException(nameof(systemOf));
            if (keyOf == null) throw new ArgumentNullException(nameof(keyOf));
            if (systemOf.Count != keyOf.Count) throw new ArgumentException("One system number per look key.", nameof(systemOf));
            var order = new int[systemOf.Count];
            for (int i = 0; i < order.Length; i++) order[i] = i;
            Array.Sort(order, (a, b) =>
            {
                int c = systemOf[a].CompareTo(systemOf[b]);
                if (c != 0) return c;
                c = string.CompareOrdinal(keyOf[a], keyOf[b]);
                return c != 0 ? c : a.CompareTo(b);
            });
            var r = new SystemRepeats();
            int start = 0;
            while (start < order.Length)
            {
                int end = start;
                while (end < order.Length && systemOf[order[end]] == systemOf[order[start]]) end++;
                int size = end - start;
                r.Systems++;
                if (size >= 2)
                {
                    r.MultiBodySystems++;
                    r.SiblingPairs += (long)size * (size - 1) / 2;
                    bool repeat = false;
                    int run = 1;
                    for (int i = start + 1; i <= end; i++)
                    {
                        if (i < end && keyOf[order[i]] == keyOf[order[i - 1]])
                        {
                            run++;
                            continue;
                        }
                        if (run >= 2)
                        {
                            repeat = true;
                            r.SameLookSiblingPairs += (long)run * (run - 1) / 2;
                        }
                        run = 1;
                    }
                    if (repeat) r.SystemsWithRepeat++;
                }
                start = end;
            }
            return r;
        }
    }

    /// <summary>The looks inside one class of bodies (kind × style today; kind × regime from version 5).</summary>
    public sealed class ClassLooks
    {
        internal ClassLooks(string name, double share, LookDistribution looks)
        {
            Name = name;
            Share = share;
            Looks = looks;
        }

        /// <summary>The class key (for example "Moon/Classic").</summary>
        public string Name { get; }
        /// <summary>The class's share of all counted bodies.</summary>
        public double Share { get; }
        /// <summary>The looks of the class's bodies.</summary>
        public LookDistribution Looks { get; }

        /// <summary>
        /// One row per class, largest first (ties in ordinal order). <paramref name="classOf"/>[i] is body i's class,
        /// <paramref name="keyOf"/>[i] its look.
        /// </summary>
        public static IReadOnlyList<ClassLooks> Of(IReadOnlyList<string> classOf, IReadOnlyList<string> keyOf)
        {
            if (classOf == null) throw new ArgumentNullException(nameof(classOf));
            if (keyOf == null) throw new ArgumentNullException(nameof(keyOf));
            if (classOf.Count != keyOf.Count) throw new ArgumentException("One class per look key.", nameof(classOf));
            var groups = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            for (int i = 0; i < classOf.Count; i++)
            {
                if (!groups.TryGetValue(classOf[i], out List<string>? list)) groups[classOf[i]] = list = new List<string>();
                list.Add(keyOf[i]);
            }
            var names = new List<string>(groups.Keys);
            names.Sort((a, b) => groups[a].Count != groups[b].Count ? groups[b].Count.CompareTo(groups[a].Count) : string.CompareOrdinal(a, b));
            var rows = new List<ClassLooks>(names.Count);
            foreach (string name in names) rows.Add(new ClassLooks(name, (double)groups[name].Count / classOf.Count, LookDistribution.Of(groups[name])));
            return rows.AsReadOnly();
        }

        /// <summary>Σ share × H(looks | class), bits: the variety inside classes, weighted by class size (plug-in).</summary>
        public static double WeightedEntropyBits(IReadOnlyList<ClassLooks> rows) => Weighted(rows, l => l.EntropyBits);

        /// <summary>
        /// <see cref="WeightedEntropyBits"/> with each class's Miller-Madow entropy: the estimator research 30 §8.6 states
        /// its "weighted mean H(L3 given class)" target in.
        /// </summary>
        public static double WeightedMillerMadowBits(IReadOnlyList<ClassLooks> rows) => Weighted(rows, l => l.MillerMadowBits);

        /// <summary><see cref="WeightedEntropyBits"/> with each class's Chao-Shen entropy.</summary>
        public static double WeightedChaoShenBits(IReadOnlyList<ClassLooks> rows) => Weighted(rows, l => l.ChaoShenBits);

        private static double Weighted(IReadOnlyList<ClassLooks> rows, Func<LookDistribution, double> bits)
        {
            if (rows == null) throw new ArgumentNullException(nameof(rows));
            double h = 0;
            foreach (ClassLooks r in rows) h += r.Share * bits(r.Looks); // rows in their fixed order
            return h;
        }
    }

    /// <summary>Entropy and mutual information between two labelings of the same bodies (the NMI table of §8.6).</summary>
    public static class LookInformation
    {
        /// <summary>Plug-in entropy of a labeling, bits.</summary>
        public static double EntropyBits(IReadOnlyList<string> labels) => LookDistribution.Of(labels).EntropyBits;

        /// <summary>Plug-in mutual information I(a; b) = H(a) + H(b) − H(a, b), bits (never below 0).</summary>
        public static double MutualInformationBits(IReadOnlyList<string> a, IReadOnlyList<string> b)
        {
            double ha = EntropyBits(a), hb = EntropyBits(b);
            double hab = EntropyBits(Joint(a, b));
            double mi = ha + hb - hab;
            return mi > 0 ? mi : 0;
        }

        /// <summary>
        /// Normalised mutual information I / min(H(a), H(b)), as the audit reports it (style → ground textures 0.93): 1 when
        /// one labeling decides the other, 0 when independent or when either is constant.
        /// </summary>
        public static double Nmi(IReadOnlyList<string> a, IReadOnlyList<string> b)
        {
            double ha = EntropyBits(a), hb = EntropyBits(b);
            double min = ha < hb ? ha : hb;
            if (min < 1e-12) return 0;
            double mi = ha + hb - EntropyBits(Joint(a, b));
            return mi > 0 ? mi / min : 0;
        }

        /// <summary>The share of <paramref name="choice"/>'s entropy that <paramref name="upstream"/> explains: I / H(choice).</summary>
        public static double ExplainedShare(IReadOnlyList<string> upstream, IReadOnlyList<string> choice)
        {
            double hc = EntropyBits(choice);
            if (hc < 1e-12) return 0;
            double mi = EntropyBits(upstream) + hc - EntropyBits(Joint(upstream, choice));
            return mi > 0 ? mi / hc : 0;
        }

        private static string[] Joint(IReadOnlyList<string> a, IReadOnlyList<string> b)
        {
            if (a == null) throw new ArgumentNullException(nameof(a));
            if (b == null) throw new ArgumentNullException(nameof(b));
            if (a.Count != b.Count) throw new ArgumentException("Both labelings must cover the same bodies.", nameof(b));
            var j = new string[a.Count];
            for (int i = 0; i < j.Length; i++) j[i] = a[i] + "\u0001" + b[i];
            return j;
        }
    }
}
