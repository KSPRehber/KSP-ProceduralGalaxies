using System;
using System.Collections.Generic;
using System.Linq;
using ProceduralGalaxies.Core.Surface.State;
using ProceduralGalaxies.Core.Surface.Variety;
using ProceduralGalaxies.Core.Tests.Surface.Variety;
using Xunit;
using Xunit.Abstractions;

namespace ProceduralGalaxies.Core.Tests.Surface.State
{
    /// <summary>
    /// The wave-0 state census on the variety audit's sample (5,000 systems per seed, about 71,000 solid bodies): regime
    /// shares within research 30 §3.3, Table A covering every solid body, named analogues at most 10 %, the rarer themes and
    /// life rates near their targets, and a result that does not depend on the thread count.
    /// </summary>
    public class StateCensusTests
    {
        private readonly ITestOutputHelper _out;

        public StateCensusTests(ITestOutputHelper output) => _out = output;

        private static readonly Lazy<StateCensus> Audit = new Lazy<StateCensus>(() =>
            StateCensus.Run(VarietyRegressionTests.Sampler, VarietySampler.AuditSystemsPerSeed, PlanetState.FirstReadingVersion, Environment.ProcessorCount));

        [Fact]
        public void RegimeShares_WithinResearchTargets()
        {
            // Every §3.3 row within its band, except the owner-decision rows (StateCensus.OwnerDecisionRows), which the
            // research's own rules leave outside it: those are pinned near their measured value so they cannot drift unseen.
            StateCensus c = Audit.Value;
            foreach (StateCensus.Population pop in new[] { c.All, c.Mapped })
                foreach (var (key, low, high) in StateCensus.RegimeTargets)
                {
                    double share = pop.TargetShare(key);
                    _out.WriteLine(key + " " + share.ToString("0.0000"));
                    if (Array.IndexOf(StateCensus.OwnerDecisionRows, key) < 0) Assert.InRange(share, low, high);
                }
            // DL with the research's size-free threshold: about 35 % (33.5 % mapped), below the 40-60 % band (owner decision).
            Assert.InRange(c.All.TargetShare("DL"), 0.33, 0.37);
            Assert.InRange(c.Mapped.TargetShare("DL"), 0.32, 0.36);
            Assert.True(c.All.Count > 60_000, "sample too small: " + c.All.Count);
        }

        [Fact]
        public void RegimeTree_PlatesNeedWaterAtWork()
        {
            // Research 30 §3.3: the wet draw (p_m about 0.6) only with water at work at the surface (PlanetState.PlateWater);
            // the dry draw gives plates about 1 % (0-2 %), the hot draw none. Every mobile lid is one of the two.
            StateCensus c = Audit.Value;
            foreach (StateCensus.Population pop in new[] { c.All, c.Mapped })
            {
                Assert.InRange(pop.BranchMobileShare("wet"), 0.5, 0.65);
                Assert.InRange(pop.BranchMobileShare("dry"), 0.005, StateCensus.DryBranchMobileMax);
                Assert.Equal(0, pop.BranchMobileShare("hot"));
                Assert.Equal(pop["regime." + TectonicRegime.MobileLid], pop["mobileLid.withPlateWater"] + pop["mobileLid.dryDraw"]);
                Assert.True(pop["branch.wet"] > 1000 && pop["branch.dry"] > 5000 && pop["branch.hot"] > 1000);
                _out.WriteLine("ML " + pop.TargetShare("ML").ToString("0.0000") + " with water " + pop.ShareOf("mobileLid.withPlateWater").ToString("0.0000"));
            }
        }

        [Fact]
        public void TableA_CoversEverySolidBody()
        {
            StateCensus c = Audit.Value;
            Assert.Equal(0, c.All["row.uncovered"]);
            Assert.Equal(0, c.All["row." + AirRow.None]);
            long rows = 0;
            foreach (AirRow row in Enum.GetValues(typeof(AirRow)).Cast<AirRow>().Where(r => r != AirRow.None)) rows += c.All["row." + row];
            Assert.Equal(c.All.Count, rows);
        }

        [Fact]
        public void ConsistencyChecks_HoldOnEveryBody()
        {
            // F26 (no water or oxygen in carbon systems), F2 (no liquid water on steam or Venus-like bodies), tidal Venuses
            // with their tide, temperate Ocean kinds in A8 with liquid water (research 30 §5).
            StateCensus c = Audit.Value;
            foreach (string check in StateCensus.ConsistencyChecks)
            {
                _out.WriteLine(check + " " + c.All[check]);
                Assert.Equal(0, c.All[check]);
            }
            // The checks see the bodies they guard: carbon systems with rocky bodies, steam rows, temperate oceans, collapse
            // worlds with CO2 and N2 seas, Titan-like and Venus-like rows.
            Assert.True(c.SystemShare("theme.CarbonRich") > 0);
            Assert.True(c.All["row." + AirRow.A11] > 0);
            Assert.True(c.All["ocean.temperate"] > 0);
            foreach (AirRow row in new[] { AirRow.A4, AirRow.A5, AirRow.A6, AirRow.A12 }) Assert.True(c.All["row." + row] > 0, row.ToString());
            Assert.True(c.All["liquid." + LiquidKind.CO2] > 0);
            Assert.True(c.All["liquid." + LiquidKind.N2] > 0);
            // F15 on collapse worlds: every one cycles its own main gas.
            Assert.Equal(c.All["collapse.main"],
                c.All["collapse.cycle.CO2.Rain"] + c.All["collapse.cycle.CO2.Snow"] + c.All["collapse.cycle.N2.Rain"] + c.All["collapse.cycle.N2.Snow"]);
        }

        private static readonly Lazy<StateCensus> Reduced = new Lazy<StateCensus>(() =>
            StateCensus.Run(VarietyRegressionTests.Sampler, VarietySampler.ReducedSystemsPerSeed, PlanetState.FirstReadingVersion, Environment.ProcessorCount));

        /// <summary>
        /// Research 30 §5: every forbidden combination (F1-F30), every Table A row and every §5.2 rule the state can express
        /// (<see cref="StateRules.All"/>) holds on every body; the rest are listed with a reason (<see cref="StateRules.NotExpressed"/>).
        /// </summary>
        private void RulesHoldOn(StateCensus c)
        {
            var broken = new List<string>();
            foreach (StateCensus.Population pop in new[] { c.All, c.Mapped })
                foreach (StateRules.Rule rule in StateRules.All)
                {
                    long n = pop.RuleBroken(rule.Id);
                    if (n == 0) continue;
                    broken.Add(rule.Id + " broken " + n + " of " + pop.RuleChecked(rule.Id) + ": " + string.Join(" | ", pop.RuleExamples(rule.Id)));
                }
            foreach (string line in broken) _out.WriteLine(line);
            Assert.Empty(broken);
        }

        [Fact]
        public void Rules_HoldOnTheReducedSample()
        {
            StateCensus c = Reduced.Value;
            RulesHoldOn(c);
            Assert.Equal(4 * VarietySampler.ReducedSystemsPerSeed, c.Systems);
            // Every rule id is unique, and no rule is both checked and listed as not expressed.
            Assert.Equal(StateRules.All.Count, StateRules.All.Select(r => r.Id).Distinct().Count());
            Assert.Empty(StateRules.All.Select(r => r.Id).Intersect(StateRules.NotExpressed.Select(n => n.Id)));
        }

        [Fact]
        public void Rules_HoldOnTheAuditSample()
        {
            StateCensus c = Audit.Value;
            RulesHoldOn(c);
            // The rules see the bodies they guard (the census applies each to thousands of bodies, not to none).
            foreach (string id in new[] { "F1.water", "F7", "F17", "F18.H2O", "F19", "F21", "PS-13", "A12", "A17", "5.2.1" })
                Assert.True(c.All.RuleChecked(id) > 0, id);
        }

        [Fact]
        public void OwnerDecisions_AreDisclosed()
        {
            // The dead-lid share with the research's size-free threshold is an owner decision (Regimes.DeadLidFlowWm2): the
            // census reports it, and beside it the gravity-scaled option and its extra dead lids by heat flow. The mobile-lid
            // share near its floor is reported with the dry draw's part.
            StateCensus c = Audit.Value;
            List<string> lines = c.Lines();
            foreach (string pop in new[] { "all", "mapped" })
                foreach (string key in new[] { "owner.target.DL", "owner.deadLid.gravityScaledOption", "owner.deadLid.gravityScaled.extra.q>=0.03",
                             "owner.deadLid.gravityScaled.extra.q>=0.06", "owner.deadLid.gravityScaled.extra.q>=Earth", "owner.target.ML",
                             "consistency.share.dryBranchMobileLid", "consistency.share.hotBranchMobileLid" })
                    Assert.Contains(lines, l => l.StartsWith(pop + "." + key + " ", StringComparison.Ordinal));
            Assert.DoesNotContain(lines, l => l.Contains(".consistency.share.") && l.EndsWith(" FAIL", StringComparison.Ordinal));
            foreach (StateCensus.Population pop in new[] { c.All, c.Mapped })
            {
                // Every dead lid is dead by the research's rule (no dead lid at or above 0.027 W/m²).
                Assert.Equal((double)(pop["regime." + TectonicRegime.DeadLid] + pop["deadLid.gravityScaled.extra"]) / pop.Count, pop.GravityScaledDeadLidShare, 12);
                Assert.True(pop.GravityScaledDeadLidShare > pop.TargetShare("DL"));
                Assert.True(pop["deadLid.gravityScaled.extra.q>=Earth"] <= pop["deadLid.gravityScaled.extra.q>=0.06"] &&
                            pop["deadLid.gravityScaled.extra.q>=0.06"] <= pop["deadLid.gravityScaled.extra.q>=0.03"] &&
                            pop["deadLid.gravityScaled.extra.q>=0.03"] <= pop["deadLid.gravityScaled.extra"]);
                _out.WriteLine("DL " + pop.TargetShare("DL").ToString("0.0000") + " gravity-scaled option " + pop.GravityScaledDeadLidShare.ToString("0.0000"));
            }
        }

        [Fact]
        public void NamedAnalogues_AtMostTenPercent()
        {
            StateCensus c = Audit.Value;
            foreach (Archetype a in Archetypes.NamedAnalogues)
            {
                Assert.InRange(c.All.ShareOf("archetype.any>=0.5." + a), 0, 0.10);
                Assert.InRange(c.Mapped.ShareOf("archetype.any>=0.5." + a), 0, 0.10);
            }
            // Every named analogue occurs in the sample.
            foreach (Archetype a in Archetypes.NamedAnalogues) Assert.True(c.All["archetype.any>=0.5." + a] > 0, a.ToString());
        }

        [Fact]
        public void ThemesAndLife_NearTargets()
        {
            StateCensus c = Audit.Value;
            foreach (string line in c.Lines().Where(l => l.StartsWith("system.", StringComparison.Ordinal) || l.StartsWith("life.", StringComparison.Ordinal)))
                _out.WriteLine(line);
            // Carbon-rich systems: at most about 1 in 1,000.
            Assert.InRange(c.SystemShare("theme.CarbonRich"), 0.0003, 0.002);
            Assert.InRange(c.SystemShare("theme.Young"), 0.04, 0.15);
            Assert.InRange(c.SystemShare("theme.IronRich"), 0.05, 0.25);
            Assert.InRange(c.SystemShare("theme.OldHalo"), 0.02, 0.15);
            // Life per system against SQ2's targets (the 1 M census tunes the rare tiers; 20,000 systems hold only a few).
            Assert.InRange(c.ExpectedLifePerSystem(LifeTier.L1) * 500, 0.7, 1.4);
            Assert.InRange(c.ExpectedLifePerSystem(LifeTier.L2) * 3000, 0.6, 1.6);
            Assert.InRange(c.ExpectedLifePerSystem(LifeTier.L3) * 1000, 0.6, 1.6);
            Assert.InRange(c.ExpectedLifePerSystem(LifeTier.L4) * 7000, 0.2, 3);
            Assert.InRange(c.ExpectedLifePerSystem(LifeTier.L5) * 25000, 0.1, 4);
            // Oxygen is always explained: abiotic or an oxygen biosphere.
            Assert.Equal(c.All["o2"], c.All["o2.abiotic"] + c.All["life.gate.L3"] + c.All["life.gate.L4"] + c.All["life.gate.L5"]);
        }

        [Fact]
        public void Census_SameForAnyThreadCount()
        {
            VarietySampler sampler = VarietyRegressionTests.Sampler;
            StateCensus one = StateCensus.Run(sampler, 60, PlanetState.FirstReadingVersion, 1);
            StateCensus many = StateCensus.Run(sampler, 60, PlanetState.FirstReadingVersion, Math.Max(2, Environment.ProcessorCount));
            Assert.Equal(one.Digest, many.Digest);
            Assert.Equal(one.Lines(), many.Lines());
            Assert.Equal(4 * 60, one.Systems);
        }
    }
}
