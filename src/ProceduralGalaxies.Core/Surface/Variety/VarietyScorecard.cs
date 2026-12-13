using System;
using System.Collections.Generic;
using System.Globalization;
using ProceduralGalaxies.Core.Ksp;

namespace ProceduralGalaxies.Core.Surface.Variety
{
    /// <summary>
    /// The variety scorecard files in <c>tests/variety/</c> (research 30 §8.6): blocks of <c>name value</c> lines, one block
    /// per sample (<c>[reduced]</c>, <c>[audit]</c>, <c>[1m]</c>). The <c>keys.*</c> lines depend only on the frozen look keys
    /// and are computed here, so the reduced regression test and the audit tool write and read the same text; the audit
    /// tool puts <see cref="SampleLines"/> first and adds measured lines (<c>look.*</c>, <c>desc.*</c>, <c>nmi.*</c>).
    /// Numbers are formatted with fixed decimals in the invariant culture, from
    /// <see cref="ProceduralGalaxies.Core.Determinism.DetMath"/> arithmetic, so a committed line is reproduced character for
    /// character on every runtime.
    /// </summary>
    public static class VarietyScorecard
    {
        /// <summary>Classes holding at least this share of bodies get a row of their own ("large classes", §8.6).</summary>
        public const double LargeClassShare = 0.02;

        /// <summary>
        /// Same-look pairs a large class needs in a sample before its collision-effective count can stand for the class in
        /// <c>keys.class.smallestLarge</c>: the estimate's relative error is about 1 / √pairs (about 10 % at 100 pairs), and
        /// a class with no pair at all reads "inf" and would pass any floor. At version 4 every large class clears it in
        /// <c>[audit]</c> and <c>[1m]</c>; in <c>[reduced]</c> (3,444 bodies) two small, varied classes do not. Class floors
        /// are meant for <c>[audit]</c> and <c>[1m]</c>; the reduced test only ratchets what the reduced sample can measure.
        /// </summary>
        public const long MinClassPairs = 100;

        /// <summary>
        /// The <c>sample.*</c> lines: what decides which bodies a sample holds and their keys besides the surface generator
        /// (the mapper version and pool limits drop or reclassify bodies; the cloud look's version decides the cloud part of
        /// L2). When one of these differs from a committed scorecard, the scorecard is out of date and is regenerated with
        /// the audit tool; that is not a variety regression.
        /// </summary>
        public static IReadOnlyList<KeyValuePair<string, string>> SampleLines(PoolLimits pool)
        {
            if (pool == null) throw new ArgumentNullException(nameof(pool));
            return new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("sample.kspMapperVersion", Int(KspMapper.Version)),
                new KeyValuePair<string, string>("sample.cloudLookVersion", Int(CloudLook.Version)),
                new KeyValuePair<string, string>("sample.poolLimits", "giants " + Int(pool.MaxGiantPlanets) + " solid " + Int(pool.MaxSolidPlanets) +
                    " ocean " + Int(pool.MaxOceanPlanets) + " moons " + Int(pool.MaxMoons) + " companions " + Int(pool.MaxCompanions)),
            }.AsReadOnly();
        }

        /// <summary>
        /// The <c>keys.*</c> lines of one sample: <paramref name="systemsSampled"/> systems drawn, and per counted body its
        /// system number, class (L1), L2 key and L3 key. L3 is the key the targets name; L2 is reported for reference.
        /// </summary>
        public static IReadOnlyList<KeyValuePair<string, string>> KeyLines(int systemsSampled, IReadOnlyList<int> systemOf,
            IReadOnlyList<string> classOf, IReadOnlyList<string> l2Of, IReadOnlyList<string> l3Of)
        {
            if (systemOf == null || classOf == null || l2Of == null || l3Of == null) throw new ArgumentNullException(nameof(systemOf));
            int n = l3Of.Count;
            if (systemOf.Count != n || classOf.Count != n || l2Of.Count != n) throw new ArgumentException("One value per body in every list.");
            var lines = new List<KeyValuePair<string, string>>();
            void Add(string name, string value) => lines.Add(new KeyValuePair<string, string>(name, value));

            LookDistribution l1 = LookDistribution.Of(classOf);
            LookDistribution l2 = LookDistribution.Of(l2Of);
            LookDistribution l3 = LookDistribution.Of(l3Of);
            SystemRepeats rep = SystemRepeats.Of(systemOf, l3Of);
            IReadOnlyList<ClassLooks> classes = ClassLooks.Of(classOf, l3Of);

            Add("keys.systems", Int(systemsSampled));
            Add("keys.systemsWithBodies", Int(rep.Systems));
            Add("keys.bodies", Int(n));
            Add("keys.l3.digest", "0x" + l3.Digest.ToString("X16", CultureInfo.InvariantCulture));
            Add("keys.l1.distinct", Int(l1.Distinct));
            Add("keys.l1.entropyBits", Fix(l1.EntropyBits, 4));
            Add("keys.l1.collisionEffective", Fix(l1.CollisionEffective, 1));
            Add("keys.l2.distinct", Int(l2.Distinct));
            Add("keys.l2.entropyBits", Fix(l2.EntropyBits, 4));
            Add("keys.l2.collisionEffective", Fix(l2.CollisionEffective, 1));
            Add("keys.l3.distinct", Int(l3.Distinct));
            Add("keys.l3.singletons", Int(l3.Singletons));
            Add("keys.l3.doubletons", Int(l3.Doubletons));
            Add("keys.l3.samePairs", l3.SamePairs.ToString(CultureInfo.InvariantCulture));
            Add("keys.l3.entropyBits", Fix(l3.EntropyBits, 4));
            Add("keys.l3.millerMadowBits", Fix(l3.MillerMadowBits, 4));
            Add("keys.l3.chaoShenBits", Fix(l3.ChaoShenBits, 4));
            Add("keys.l3.effective", Fix(l3.EffectiveLooks, 1));
            Add("keys.l3.effectiveMillerMadow", Fix(LookDistribution.Pow2(l3.MillerMadowBits), 1));
            Add("keys.l3.effectiveChaoShen", Fix(LookDistribution.Pow2(l3.ChaoShenBits), 1));
            Add("keys.l3.chao1", Fix(l3.Chao1, 1));
            Add("keys.l3.coverage", Fix(l3.Coverage, 6));
            Add("keys.l3.collisionEffective", Fix(l3.CollisionEffective, 1));
            Add("keys.l3.renyi2Bits", Fix(l3.Renyi2Bits, 4));
            Add("keys.l3.pairsPer1000", Fix(l3.PairsPer1000, 1));
            Add("keys.l3.topShare", Fix(l3.TopShare, 6));
            Add("keys.l3.top20Share", Fix(l3.TopShareOf(20), 6));
            Add("keys.l3.covering50", Int(l3.LooksCovering(0.5)));
            Add("keys.l3.covering90", Int(l3.LooksCovering(0.9)));
            for (int i = 0; i < 5 && i < l3.Sorted.Count; i++)
                Add("keys.l3.top" + Int(i + 1), Fix((double)l3.Sorted[i].Value / n, 6) + " " + l3.Sorted[i].Key);
            Add("keys.system.multiBody", Int(rep.MultiBodySystems));
            Add("keys.system.withRepeat", Int(rep.SystemsWithRepeat));
            Add("keys.system.repeatShare", Fix(rep.RepeatShare, 6));
            Add("keys.system.repeatShareOfMulti", Fix(rep.RepeatShareOfMulti, 6));
            Add("keys.system.siblingPairs", rep.SiblingPairs.ToString(CultureInfo.InvariantCulture));
            Add("keys.system.sameLookPairs", rep.SameLookSiblingPairs.ToString(CultureInfo.InvariantCulture));
            Add("keys.system.sameLookPairShare", Fix(rep.SiblingPairSameShare, 6));
            Add("keys.class.count", Int(classes.Count));
            Add("keys.class.weightedEntropyBits", Fix(ClassLooks.WeightedEntropyBits(classes), 4));
            Add("keys.class.weightedMillerMadowBits", Fix(ClassLooks.WeightedMillerMadowBits(classes), 4));
            Add("keys.class.weightedChaoShenBits", Fix(ClassLooks.WeightedChaoShenBits(classes), 4));
            // The smallest collision-effective count among large classes with enough same-look pairs to measure it.
            ClassLooks? smallest = null;
            foreach (ClassLooks c in classes)
                if (c.Share >= LargeClassShare && c.Looks.SamePairs >= MinClassPairs &&
                    (smallest == null || c.Looks.CollisionEffective < smallest.Looks.CollisionEffective))
                    smallest = c;
            Add("keys.class.smallestLarge", smallest == null ? "-" : smallest.Name + " " + Fix(smallest.Looks.CollisionEffective, 1));
            // One row per large class: bodies, share, collision-effective looks, entropy-effective looks (plug-in), plug-in
            // entropy (bits), entropy-effective looks (Miller-Madow, Chao-Shen), same-look pairs. The plug-in 2^H is biased
            // low in a small class, so it can read below the collision count there; compare the corrected ones.
            foreach (ClassLooks c in classes)
            {
                if (c.Share < LargeClassShare || c.Looks.N < 2) continue;
                Add("keys.class." + c.Name, Int(c.Looks.N) + " " + Fix(c.Share, 4) + " " + Fix(c.Looks.CollisionEffective, 1) + " " +
                    Fix(c.Looks.EffectiveLooks, 1) + " " + Fix(c.Looks.EntropyBits, 4) + " " +
                    Fix(LookDistribution.Pow2(c.Looks.MillerMadowBits), 1) + " " + Fix(LookDistribution.Pow2(c.Looks.ChaoShenBits), 1) + " " +
                    c.Looks.SamePairs.ToString(CultureInfo.InvariantCulture));
            }
            return lines.AsReadOnly();
        }

        /// <summary>
        /// Reads a scorecard file: block name → its lines in file order (name, value). Lines starting with <c>#</c> and blank
        /// lines are skipped; a value is everything after the first space.
        /// </summary>
        public static Dictionary<string, List<KeyValuePair<string, string>>> Parse(string text)
        {
            if (text == null) throw new ArgumentNullException(nameof(text));
            var blocks = new Dictionary<string, List<KeyValuePair<string, string>>>(StringComparer.Ordinal);
            List<KeyValuePair<string, string>>? current = null;
            foreach (string raw in text.Split('\n'))
            {
                string line = raw.TrimEnd('\r');
                if (line.Length == 0 || line[0] == '#') continue;
                if (line[0] == '[')
                {
                    int close = line.IndexOf(']');
                    if (close < 0) throw new FormatException("Unclosed block name: " + line);
                    current = new List<KeyValuePair<string, string>>();
                    blocks[line.Substring(1, close - 1)] = current;
                    continue;
                }
                if (current == null) throw new FormatException("A line before the first block: " + line);
                int space = line.IndexOf(' ');
                current.Add(space < 0
                    ? new KeyValuePair<string, string>(line, "")
                    : new KeyValuePair<string, string>(line.Substring(0, space), line.Substring(space + 1)));
            }
            return blocks;
        }

        /// <summary>The value of <paramref name="name"/> in <paramref name="lines"/>, or null.</summary>
        public static string? Value(IReadOnlyList<KeyValuePair<string, string>> lines, string name)
        {
            foreach (KeyValuePair<string, string> kv in lines)
                if (kv.Key == name) return kv.Value;
            return null;
        }

        /// <summary><paramref name="v"/> with <paramref name="decimals"/> fixed decimals, invariant culture; "nan" for NaN.</summary>
        public static string Fix(double v, int decimals)
        {
            if (double.IsNaN(v)) return "nan";
            if (double.IsInfinity(v)) return v > 0 ? "inf" : "-inf";
            return v.ToString("F" + decimals.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        }

        private static string Int(int v) => v.ToString(CultureInfo.InvariantCulture);
    }
}
