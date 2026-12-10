using System;
using System.Linq;
using ProceduralGalaxies.Core.Surface.Variety;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Surface.Variety
{
    /// <summary>The variety estimators (research 30 §8.5) on hand-checked distributions.</summary>
    public class LookStatsTests
    {
        private const double Ln2 = 0.69314718055994530942;

        [Fact]
        public void SmallDistributionMatchesHandValues()
        {
            // a ×3, b ×2, c ×1: p = 1/2, 1/3, 1/6.
            LookDistribution d = LookDistribution.Of(new[] { "a", "b", "a", "c", "b", "a" });
            Assert.Equal(6, d.N);
            Assert.Equal(3, d.Distinct);
            Assert.Equal(1, d.Singletons);
            Assert.Equal(1, d.Doubletons);
            Assert.Equal(new[] { "a", "b", "c" }, d.Sorted.Select(kv => kv.Key).ToArray());
            double h = -(0.5 * Math.Log(0.5) + Math.Log(1 / 3.0) / 3 + Math.Log(1 / 6.0) / 6) / Ln2;
            Assert.Equal(h, d.EntropyBits, 12);
            Assert.Equal(h + 2 / (12 * Ln2), d.MillerMadowBits, 12);
            Assert.Equal(4, d.SamePairs);                          // C(3,2) + C(2,2)
            Assert.Equal(8.0 / 30, d.CollisionProbability, 15);   // Σ c(c−1) / (n(n−1))
            Assert.Equal(3.75, d.CollisionEffective, 12);
            Assert.Equal(499_500 * 8.0 / 30, d.PairsPer1000, 9);
            Assert.Equal(3.5, d.Chao1, 12);                        // 3 + 1² / (2·1)
            Assert.Equal(5 / 6.0, d.Coverage, 15);
            Assert.Equal(0.5, d.TopShare, 15);
            Assert.Equal(1, d.LooksCovering(0.5));
            Assert.Equal(3, d.LooksCovering(0.9));
            Assert.Equal(-Math.Log(8.0 / 30) / Ln2, d.Renyi2Bits, 12);
        }

        [Fact]
        public void ChaoShenCorrectsUpwardAndConvergesWithoutRareLooks()
        {
            // Many singletons: the coverage correction raises the estimate above the plug-in one.
            string[] sparse = Enumerable.Range(0, 200).Select(i => "k" + (i < 100 ? i : i % 10)).ToArray();
            LookDistribution s = LookDistribution.Of(sparse);
            Assert.True(s.ChaoShenBits > s.EntropyBits);
            Assert.True(s.ChaoShenBits > s.MillerMadowBits - 1);
            // Every look seen many times: coverage 1 and (1 − p)^n ≈ 0, so Chao-Shen ≈ plug-in.
            string[] dense = Enumerable.Range(0, 10_000).Select(i => "k" + i % 8).ToArray();
            LookDistribution d = LookDistribution.Of(dense);
            Assert.Equal(3, d.EntropyBits, 9);
            Assert.Equal(d.EntropyBits, d.ChaoShenBits, 9);
            // All distinct: f1 = n is treated as n − 1 so the estimate stays finite.
            LookDistribution all = LookDistribution.Of(Enumerable.Range(0, 50).Select(i => "u" + i));
            Assert.False(double.IsNaN(all.ChaoShenBits) || double.IsInfinity(all.ChaoShenBits));
            Assert.Equal(0, all.SamePairs);
            Assert.True(double.IsInfinity(all.CollisionEffective));
        }

        [Fact]
        public void UniformLooksGiveTheUnbiasedCollisionCount()
        {
            // 100 looks × 10 bodies: Σ c(c−1) / (n(n−1)) = 100·90 / (1000·999), so 111 collision-effective looks.
            string[] keys = Enumerable.Range(0, 1000).Select(i => "L" + i % 100).ToArray();
            LookDistribution d = LookDistribution.Of(keys);
            Assert.Equal(111, d.CollisionEffective, 9);
            Assert.Equal(100, d.EffectiveLooks, 6);
        }

        [Fact]
        public void DigestFollowsTheMultisetNotTheOrder()
        {
            string[] a = { "x", "y", "y", "z" };
            ulong d1 = LookDistribution.Of(a).Digest;
            Assert.Equal(d1, LookDistribution.Of(a.Reverse()).Digest);
            Assert.NotEqual(d1, LookDistribution.Of(new[] { "x", "y", "z", "z" }).Digest);
            Assert.NotEqual(d1, LookDistribution.Of(new[] { "x", "y", "y", "w" }).Digest);
        }

        [Fact]
        public void SystemRepeatsCountsSystemsAndSiblingPairs()
        {
            // System 7: A, A, B (one repeat, one same pair of three); system 3: A, B; system 9: C alone; system 5: D, D, D.
            int[] sys = { 7, 3, 7, 9, 3, 7, 5, 5, 5 };
            string[] key = { "A", "A", "A", "C", "B", "B", "D", "D", "D" };
            SystemRepeats r = SystemRepeats.Of(sys, key);
            Assert.Equal(4, r.Systems);
            Assert.Equal(3, r.MultiBodySystems);
            Assert.Equal(2, r.SystemsWithRepeat);
            Assert.Equal(3 + 1 + 3, r.SiblingPairs);
            Assert.Equal(1 + 3, r.SameLookSiblingPairs);
            Assert.Equal(0.5, r.RepeatShare, 15);
            Assert.Equal(2 / 3.0, r.RepeatShareOfMulti, 15);
        }

        [Fact]
        public void ClassRowsAreLargestFirstAndWeighted()
        {
            string[] cls = { "M", "M", "M", "R", "R", "I" };
            string[] key = { "a", "a", "b", "c", "c", "d" };
            var rows = ClassLooks.Of(cls, key);
            Assert.Equal(new[] { "M", "R", "I" }, rows.Select(r => r.Name).ToArray());
            Assert.Equal(0.5, rows[0].Share, 15);
            double hM = -(2 / 3.0 * Math.Log(2 / 3.0) + Math.Log(1 / 3.0) / 3) / Ln2;
            Assert.Equal(0.5 * hM, ClassLooks.WeightedEntropyBits(rows), 12);
            // Miller-Madow adds (K − 1) / (2 N ln 2) per class: 1 / (6 ln 2) for M (K 2, N 3), 0 for R and I (K 1).
            Assert.Equal(0.5 * (hM + 1 / (6 * Ln2)), ClassLooks.WeightedMillerMadowBits(rows), 12);
            Assert.True(ClassLooks.WeightedChaoShenBits(rows) >= ClassLooks.WeightedEntropyBits(rows));
        }

        [Fact]
        public void NmiIsOneForADecidingLabelAndZeroForIndependentOnes()
        {
            string[] a = Enumerable.Range(0, 400).Select(i => "a" + i % 4).ToArray();
            string[] same = a.Select(x => x.ToUpperInvariant()).ToArray();
            string[] coarse = Enumerable.Range(0, 400).Select(i => "c" + i % 2).ToArray(); // decided by a
            string[] indep = Enumerable.Range(0, 400).Select(i => "b" + i / 4 % 5).ToArray();
            string[] constant = Enumerable.Repeat("k", 400).ToArray();
            Assert.Equal(1, LookInformation.Nmi(a, same), 12);
            Assert.Equal(1, LookInformation.Nmi(a, coarse), 12);
            Assert.Equal(1, LookInformation.ExplainedShare(a, coarse), 12);
            Assert.Equal(0.5, LookInformation.ExplainedShare(coarse, a), 12);
            Assert.Equal(0, LookInformation.Nmi(a, indep), 9);
            Assert.Equal(0, LookInformation.Nmi(a, constant), 15);
        }
    }
}
