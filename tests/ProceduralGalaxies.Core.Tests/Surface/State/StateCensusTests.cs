using System;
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
            StateCensus c = Audit.Value;
            foreach (StateCensus.Population pop in new[] { c.All, c.Mapped })
                foreach (var (key, low, high) in StateCensus.RegimeTargets)
                {
                    double share = pop.TargetShare(key);
                    _out.WriteLine(key + " " + share.ToString("0.0000"));
                    Assert.InRange(share, low, high);
                }
            Assert.True(c.All.Count > 60_000, "sample too small: " + c.All.Count);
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
            // The checks see the bodies they guard: carbon systems with rocky bodies, steam rows, temperate oceans.
            Assert.True(c.SystemShare("theme.CarbonRich") > 0);
            Assert.True(c.All["row." + AirRow.A11] > 0);
            Assert.True(c.All["ocean.temperate"] > 0);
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
