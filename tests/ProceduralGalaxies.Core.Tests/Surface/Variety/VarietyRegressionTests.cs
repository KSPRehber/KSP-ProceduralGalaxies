using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Surface.Variety;
using ProceduralGalaxies.Core.Systems;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Surface.Variety
{
    /// <summary>
    /// The reduced variety regression test (research 30 §8.6): the first 250 sampled systems of each of the four audit seeds
    /// (1,000 systems, about 3,400 solid bodies). At surface version 4 every <c>keys.*</c> line must equal the
    /// <c>[reduced]</c> block of <c>tests/variety/scorecard-v4.txt</c>, which <c>tools/research/VarietyAudit</c> wrote with the
    /// same Core code; at the current version the headline numbers may not fall below version 4. A change that moves the
    /// pin on purpose (a new cloud kind, a mapping change) regenerates the scorecard with the tool, never by hand. The
    /// block's <c>sample.*</c> lines (KspMapper and CloudLook versions, pool limits) are checked first, so such a change
    /// reads as "regenerate", not as a variety regression.
    /// </summary>
    public class VarietyRegressionTests
    {
        private static readonly Lazy<VarietySampler> SharedSampler = new Lazy<VarietySampler>(() => new VarietySampler());
        private static readonly Dictionary<int, IReadOnlyList<KeyValuePair<string, string>>> ReducedCache =
            new Dictionary<int, IReadOnlyList<KeyValuePair<string, string>>>();

        /// <summary>One sampler (its column table takes about half a second) for every variety test.</summary>
        internal static VarietySampler Sampler => SharedSampler.Value;

        /// <summary>The frozen scorecard of surface version 4: found by walking up from the test binaries to the repository.</summary>
        internal static Dictionary<string, List<KeyValuePair<string, string>>> ScorecardV4()
        {
            for (DirectoryInfo? d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            {
                string path = Path.Combine(d.FullName, "tests", "variety", "scorecard-v4.txt");
                if (File.Exists(path)) return VarietyScorecard.Parse(File.ReadAllText(path));
            }
            throw new FileNotFoundException("tests/variety/scorecard-v4.txt not found above " + AppContext.BaseDirectory);
        }

        /// <summary>The keys.* lines of the reduced sample at <paramref name="surfaceVersion"/>, as the audit tool computes them.</summary>
        internal static IReadOnlyList<KeyValuePair<string, string>> ReducedKeyLines(int surfaceVersion)
        {
            lock (ReducedCache)
            {
                if (ReducedCache.TryGetValue(surfaceVersion, out var cached)) return cached;
                VarietySampler sampler = Sampler;
                var systems = new SystemGenerator(sampler.Parameters);
                var mapper = new KspMapper(ScaleProfile.Stock, PoolLimits.Default, appearance: true, surfaceVersion: surfaceVersion);
                int per = VarietySampler.ReducedSystemsPerSeed, total = VarietySampler.Seeds.Count * per;
                var slots = new IReadOnlyList<VarietyBody>[total];
                Parallel.For(0, total, i => slots[i] = sampler.Build(i / per, i % per, systems, mapper).Bodies);
                var systemOf = new List<int>();
                var classOf = new List<string>();
                var l2Of = new List<string>();
                var l3Of = new List<string>();
                for (int i = 0; i < total; i++)
                    foreach (VarietyBody b in slots[i])
                    {
                        systemOf.Add(i / per * 1_000_000 + i % per); // the tool's system number: seed × 1,000,000 + sample
                        classOf.Add(LookKeyV4.Class(b.Surface));
                        l2Of.Add(LookKeyV4.L2(b.Surface, b.Cloud));
                        l3Of.Add(LookKeyV4.L3(b.Surface, b.Cloud));
                    }
                var lines = VarietyScorecard.KeyLines(total, systemOf, classOf, l2Of, l3Of);
                ReducedCache[surfaceVersion] = lines;
                return lines;
            }
        }

        private static string[] Text(IEnumerable<KeyValuePair<string, string>> lines) => lines.Select(kv => kv.Key + " " + kv.Value).ToArray();

        [Fact]
        public void ReducedSampleReproducesTheV4Scorecard()
        {
            var block = ScorecardV4()["reduced"];
            // What the sample depends on besides the surface: when this differs, the committed file is out of date.
            string[] pins = Text(block.Where(kv => kv.Key.StartsWith("sample.", StringComparison.Ordinal)));
            string[] now = Text(VarietyScorecard.SampleLines(PoolLimits.Default));
            Assert.True(pins.SequenceEqual(now),
                "tests/variety/scorecard-v4.txt was written with other mapper, cloud-look or pool settings (committed: " +
                string.Join("; ", pins) + "; now: " + string.Join("; ", now) + "). This is not a variety regression: regenerate " +
                "the file with tools/research/VarietyAudit (--sample 1m --surface-version 4 --scorecard tests/variety/scorecard-v4.txt).");
            string[] expected = Text(block.Where(kv => kv.Key.StartsWith("keys.", StringComparison.Ordinal)));
            Assert.True(expected.Length > 40, "the [reduced] block has " + expected.Length + " keys.* lines");
            Assert.Equal(expected, Text(ReducedKeyLines(4)));
        }

        [Fact]
        public void CurrentVersionIsNoLessVariedThanVersion4()
        {
            var v4 = ScorecardV4()["reduced"];
            var now = ReducedKeyLines(SurfaceGenerator.Version);
            double V(IReadOnlyList<KeyValuePair<string, string>> lines, string name) =>
                double.Parse(VarietyScorecard.Value(lines, name)!.Split(' ')[0], CultureInfo.InvariantCulture);
            Assert.True(V(now, "keys.l3.collisionEffective") >= V(v4, "keys.l3.collisionEffective"), "fewer collision-effective looks than v4");
            Assert.True(V(now, "keys.l3.pairsPer1000") <= V(v4, "keys.l3.pairsPer1000"), "more same-look pairs per 1,000 bodies than v4");
            Assert.True(V(now, "keys.system.repeatShare") <= V(v4, "keys.system.repeatShare"), "more systems repeat a look than in v4");
            Assert.True(V(now, "keys.l3.effective") >= V(v4, "keys.l3.effective"), "fewer entropy-effective looks than v4");
            // The smallest large class (plan, Test strategy: "Smallest class >= 2 % of bodies"), among classes with at least
            // VarietyScorecard.MinClassPairs same-look pairs. "-" means no large class repeats a look that often in the
            // reduced sample: each then has at least 2 % of the bodies and fewer than MinClassPairs pairs, so more than
            // C(n, 2) / MinClassPairs collision-effective looks for its n bodies. The wave audit checks the class floors on
            // [audit] and [1m], where every large class has pairs enough.
            string Smallest(IReadOnlyList<KeyValuePair<string, string>> lines) => VarietyScorecard.Value(lines, "keys.class.smallestLarge")!;
            double v4Smallest = double.Parse(Smallest(v4).Split(' ')[1], CultureInfo.InvariantCulture);
            double nowSmallest;
            if (Smallest(now) != "-") nowSmallest = double.Parse(Smallest(now).Split(' ')[1], CultureInfo.InvariantCulture);
            else
            {
                double least = Math.Ceiling(VarietyScorecard.LargeClassShare * V(now, "keys.bodies"));
                nowSmallest = least * (least - 1) / 2 / VarietyScorecard.MinClassPairs;
            }
            Assert.True(nowSmallest >= v4Smallest, "a large class has fewer collision-effective looks than v4's smallest (" +
                Smallest(now) + " against " + Smallest(v4) + ")");
            // The flagged-bodies floor (the F1-F30 checker of surface features W7): RuleCheckTests.CurrentVersion_FlagsNoMoreThanVersion4.
        }

        [Fact]
        public void ScorecardBlocksAreNestedPrefixSamples()
        {
            var card = ScorecardV4();
            int Systems(string block) => int.Parse(VarietyScorecard.Value(card[block], "keys.systems")!, CultureInfo.InvariantCulture);
            Assert.Equal(VarietySampler.Seeds.Count * VarietySampler.ReducedSystemsPerSeed, Systems("reduced"));
            Assert.Equal(VarietySampler.Seeds.Count * VarietySampler.AuditSystemsPerSeed, Systems("audit"));
            Assert.Equal(VarietySampler.Seeds.Count * VarietySampler.MillionSystemsPerSeed, Systems("1m"));
            // The audit block is the 2026-12-09 audit (research 30 §8.5): 836 / 292 / 1,710 / 7.0 %.
            Assert.Equal("835.8", VarietyScorecard.Value(card["audit"], "keys.l3.effective"));
            Assert.Equal("292.0", VarietyScorecard.Value(card["audit"], "keys.l3.collisionEffective"));
            Assert.Equal("1710.3", VarietyScorecard.Value(card["audit"], "keys.l3.pairsPer1000"));
            Assert.Equal("0.070031", VarietyScorecard.Value(card["audit"], "keys.system.repeatShare"));
            Assert.True(int.Parse(VarietyScorecard.Value(card["1m"], "keys.bodies")!, CultureInfo.InvariantCulture) >= 1_000_000);
        }
    }
}
