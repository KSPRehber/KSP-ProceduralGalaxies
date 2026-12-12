using System;
using System.Collections.Generic;
using System.Linq;
using ProceduralGalaxies.Core.Flight;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Sky;
using ProceduralGalaxies.Core.Surface.Features;
using ProceduralGalaxies.Core.Surface.State;
using ProceduralGalaxies.Core.Surface.Variety;
using ProceduralGalaxies.Core.Tests.Surface.Variety;
using ProceduralGalaxies.GoldenCheck.Stubs;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Surface.Features
{
    /// <summary>SF-901 with an expected share far from its real one (about 10 %), registered alone, for the contract's self-test.</summary>
    [Feature(901, "Stub impact basin", Stage = Stage.Craters, Band = Band.Province, Tier = Tier.Uncommon, Signature = true, Themes = Theme.Impact,
        Channels = Channels.Height | Channels.Colour, Cost = CostClass.Points)]
    internal sealed class StubWrongShare : FeatureDef
    {
        private static readonly StubImpactBasin Real = new StubImpactBasin();

        public override Eligibility Needs(PlanetState s) => Real.Needs(s);

        public override double Chance(PlanetState s) => Real.Chance(s);

        public override ShareRange ExpectedShare => new ShareRange(0.3, 0.4);

        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w) => Real.Draw(s, c, ref r, w);
    }

    /// <summary>The rarity ledger (surface features W8; research 30 §8.4): its tolerance, its counts and its determinism.</summary>
    public class RarityLedgerTests
    {
        [Fact]
        public void ShareVerdict_UsesTheBinomialTolerance()
        {
            var r = new ShareRange(0.1, 0.2);
            Assert.Equal(0, RarityLedger.ShareVerdict(r, 10_000, 1500));
            Assert.Equal(0, RarityLedger.ShareVerdict(r, 10_000, 1000));
            Assert.Equal(0, RarityLedger.ShareVerdict(r, 10_000, 2100));   // 3 sigma (120) plus one body above 2,000
            Assert.Equal(1, RarityLedger.ShareVerdict(r, 10_000, 2200));
            Assert.Equal(-1, RarityLedger.ShareVerdict(r, 10_000, 850));
            Assert.Equal(0, RarityLedger.ShareVerdict(ShareRange.Undeclared, 10_000, 9999));
            Assert.Equal(0, RarityLedger.ShareVerdict(r, 0, 0));
            ShareRange oneIn = ShareRange.OneIn(1000, 2);
            Assert.Equal(0.0005, oneIn.Low, 12);
            Assert.Equal(0.002, oneIn.High, 12);
            Assert.Throws<ArgumentOutOfRangeException>(() => new ShareRange(0.3, 0.2));
            Assert.Throws<ArgumentOutOfRangeException>(() => new ShareRange(-0.1, 0.2));
            Assert.False(ShareRange.Undeclared.IsDeclared);
            Assert.Equal("undeclared", ShareRange.Undeclared.ToString());
        }

        [Fact]
        public void ExpectedDistinctMet_AndTiers()
        {
            Assert.Equal(0, RarityLedger.ExpectedDistinctMet(0, 300));
            Assert.Equal(1, RarityLedger.ExpectedDistinctMet(1, 300));
            Assert.Equal(1 - Math.Pow(0.99, 300), RarityLedger.ExpectedDistinctMet(0.01, 300), 9);
            Assert.Equal(Tier.Common, RarityLedger.TierOf(0.5));
            Assert.Equal(Tier.Uncommon, RarityLedger.TierOf(0.1));
            Assert.Equal(Tier.Rare, RarityLedger.TierOf(0.01));
            Assert.Equal(Tier.VeryRare, RarityLedger.TierOf(0.001));
            Assert.Equal(Tier.Anomaly, RarityLedger.TierOf(0.00001));
        }

        /// <summary>The anomaly table's design rates: combined 1 in 1,000-5,000 solid bodies (research 30 §8.4), each rate inside its class.</summary>
        [Fact]
        public void AnomalyTable_RatesMeetTheBudget()
        {
            double combined = RarityLedger.Anomalies.Sum(a => 1 / a.OneIn);
            Assert.InRange(combined, 0.0002, 0.001);
            Assert.Equal(12, RarityLedger.Anomalies.Count);
            Assert.Equal(RarityLedger.Anomalies.Count, RarityLedger.Anomalies.Select(a => a.Name).Distinct().Count());
            // The two classes the state can only approximate from above are marked as supersets.
            Assert.Equal(new[] { "RingDebrisImpactBelt", "EquatorialRidge" }, RarityLedger.Anomalies.Where(a => a.Superset.Length > 0).Select(a => a.Name));
        }

        /// <summary>The nearest systems to the start are the nearest generated stars around Kerbol's place, nearest first.</summary>
        [Fact]
        public void NearestToStart_IsSortedAndComplete()
        {
            SectorGenerator sectors = VarietyRegressionTests.Sampler.Sectors(0);
            List<Vbid> near = RarityLedger.NearestToStart(sectors, 100);
            Assert.Equal(100, near.Count);
            Assert.Equal(100, near.Distinct().Count());
            GalaxyPosition home = HomeSystem.Position(sectors.Parameters);
            // One query (about 0.4 s), then each id looked up in it.
            var distance = new Dictionary<Vbid, double>();
            foreach (FoundStar f in StarQuery.Within(sectors, home, 200)) distance[f.Star.Id] = f.DistanceLy;
            double last = -1;
            foreach (Vbid id in near)
            {
                Assert.True(distance.TryGetValue(id, out double d), id + " is not within 200 ly of home");
                Assert.True(d >= last);
                last = d;
            }
        }

        /// <summary>
        /// The ledger on the stubs: the same lines on one thread and many; rows in registry order; the held counts agree with
        /// the census's; declared shares inside; the Core registry gives no rows (wave 0 registers no features).
        /// </summary>
        [Fact]
        public void Ledger_IsDeterministic_AndAgreesWithTheCensus()
        {
            VarietySampler sampler = VarietyRegressionTests.Sampler;
            RarityLedger one = RarityLedger.Run(sampler, 60, FeatureSet.FirstVersion, FeatureStubs.Registry, 1, nearestSystems: 20);
            RarityLedger many = RarityLedger.Run(sampler, 60, FeatureSet.FirstVersion, FeatureStubs.Registry, 8, nearestSystems: 20);
            List<string> lines = one.Lines();
            Assert.Equal(lines, many.Lines());
            Assert.Equal(240, one.Systems);
            Assert.True(one.Bodies > 600 && one.MappedBodies <= one.Bodies, one.Bodies + " bodies");

            var census = FeatureCensus.Run(sampler, 60, FeatureSet.FirstVersion, FeatureStubs.Registry, 4);
            List<string> censusLines = census.Lines(FeatureStubs.Registry);
            foreach (FeatureDef d in FeatureStubs.Registry.Features)
            {
                // The census prints each feature's share of solid bodies: "SF-901 eligible 0.6015 selected 0.10317 ...".
                string[] c = censusLines.Single(l => l.StartsWith("SF-" + d.Number.ToString("000") + " eligible ", StringComparison.Ordinal)).Split(' ');
                double eligible = double.Parse(c[2], System.Globalization.CultureInfo.InvariantCulture);
                double selected = double.Parse(c[4], System.Globalization.CultureInfo.InvariantCulture);
                Assert.Equal(selected, (double)one.Held(d.Number) / one.Bodies, 5);
                Assert.Equal(eligible, (double)one.Eligible(d.Number) / one.Bodies, 4);
                Assert.True(one.Held(d.Number) <= one.Eligible(d.Number), d.ToString());
                Assert.Equal(0, RarityLedger.ShareVerdict(d.ExpectedShare, one.Bodies, one.Held(d.Number)));
            }
            var rows = lines.Where(l => l.StartsWith("ledger.SF-", StringComparison.Ordinal) && l.Contains(" | tier ")).ToList();
            Assert.Equal(FeatureStubs.Registry.Count, rows.Count);
            for (int i = 0; i < rows.Count; i++) Assert.StartsWith("ledger.SF-" + FeatureStubs.Registry.Features[i].Number + " ", rows[i]);
            Assert.Contains(lines, l => l.StartsWith("anomaly.combined ", StringComparison.Ordinal) && l.Contains(" inside "));
            Assert.Contains(lines, l => l.StartsWith("anomaly.EquatorialRidge ", StringComparison.Ordinal) && l.Contains("the class is a superset, not checked: past fast spin"));
            // Per 100k systems on the mapped bodies first (research 30 §8.4's 3.37 per system), then on every solid body.
            string giant = lines.Single(l => l.StartsWith("anomaly.GiantImpactAftermath ", StringComparison.Ordinal));
            double mappedRate = (double)one.MappedBodies / one.Systems / 50_000 * 100_000, allRate = (double)one.Bodies / one.Systems / 50_000 * 100_000;
            Assert.Contains(string.Format(System.Globalization.CultureInfo.InvariantCulture, "per 100k systems {0:0.0} mapped, {1:0.0} all solid", mappedRate, allRate), giant);
            Assert.Equal(-1, one.Held(1));

            RarityLedger core = RarityLedger.Run(sampler, 20, FeatureSet.FirstVersion, FeatureRegistry.Default, 4, nearestSystems: 0);
            Assert.DoesNotContain(core.Lines(), l => l.StartsWith("ledger.SF-", StringComparison.Ordinal));
            Assert.Contains("ledger.summary features 0 flagged 0 outsideExpected 0 undeclared 0", core.Lines());
        }

        /// <summary>The contract's W8 facts bite: a rule the feature's needs break, a band claim the share contradicts and an expected share it misses all fail.</summary>
        [Fact]
        public void ContractPartials_FailOnBrokenDeclarations()
        {
            var broken = new BrokenContract();
            Assert.Contains("test.never", Assert.ThrowsAny<Exception>(() => broken.Rules_HoldWhereverEligible()).Message);
            Assert.Contains("on purpose but sits inside it", Assert.ThrowsAny<Exception>(() => broken.Ledger_ShareInsideItsTierBand()).Message);
            var wrongShare = new WrongShareContract();
            Assert.Contains("below its expected share 0.3-0.4", Assert.ThrowsAny<Exception>(() => wrongShare.Ledger_ExpectedShareDeclaredAndMet()).Message);
            wrongShare.Ledger_ShareInsideItsTierBand();   // the same selection as SF-901: inside its band
            Assert.Contains("too small to count as a signature from orbit",
                Assert.ThrowsAny<Exception>(() => new SmallDomeContract().Signature_VisibleFromOrbit()).Message);
        }

        /// <summary>
        /// The visibility part covers every real ground signature, with or without the air (on bodies whose ground is seen),
        /// and the sample holds bodies on both sides of today's full-cover clouds.
        /// </summary>
        [Fact]
        public void VisibilityPart_CoversGroundAndAirSignatures()
        {
            Assert.True(FeatureVisibility.GroundProofApplies(new FeatureAttribute(55, "basin") { Signature = true, Channels = Channels.Height | Channels.Colour }));
            Assert.True(FeatureVisibility.GroundProofApplies(new FeatureAttribute(56, "plume") { Signature = true, Channels = Channels.Height | Channels.Air }));
            Assert.False(FeatureVisibility.GroundProofApplies(new FeatureAttribute(57, "haze") { Signature = true, Channels = Channels.Air }));
            Assert.False(FeatureVisibility.GroundProofApplies(new FeatureAttribute(58, "basin") { Channels = Channels.Height }));
            Assert.False(FeatureVisibility.GroundProofApplies(new FeatureAttribute(901, "stub") { Signature = true, Channels = Channels.Height }));
            int hidden = 0, seen = 0;
            foreach (PlanetState s in FeatureSample.SolidBodies.Take(200))
                if (FeatureVisibility.HiddenFromOrbit(s)) hidden++;
                else seen++;
            Assert.True(hidden > 0 && seen > 0, hidden + " hidden, " + seen + " seen");
        }

        /// <summary>Not public: xunit does not run its facts on their own.</summary>
        private sealed class BrokenContract : StubContract<StubImpactBasin>
        {
            protected override IReadOnlyList<FeatureRules.RecordRule> RecordRules =>
                new[] { new FeatureRules.RecordRule(901, "test.never", "no body may hold it", s => s.Regime != TectonicRegime.DeadLid) };

            /// <summary>SF-901 sits inside its band, so claiming otherwise must fail.</summary>
            protected override bool ExpectInsideTierBand => false;
        }

        /// <summary>The dome stub changes under 0.2 % of the sphere on some bodies: claimed as a visible signature, it must fail.</summary>
        private sealed class SmallDomeContract : TermStubContract<ProceduralGalaxies.GoldenCheck.Terms.StubDome>
        {
            protected override bool ExpectVisibleFromOrbit => true;
        }

        private sealed class WrongShareContract : FeatureContract<StubWrongShare>
        {
            private static readonly FeatureRegistry Alone = FeatureRegistry.Build(new[] { typeof(StubWrongShare) });

            protected override FeatureRegistry Registry => Alone;
        }
    }
}
