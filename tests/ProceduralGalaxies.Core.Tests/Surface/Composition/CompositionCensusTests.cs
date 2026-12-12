using System;
using System.Globalization;
using System.IO;
using ProceduralGalaxies.Core.Surface.Variety;
using ProceduralGalaxies.Core.Tests.Surface.Variety;
using Xunit;
using Xunit.Abstractions;

namespace ProceduralGalaxies.Core.Tests.Surface.Composition
{
    /// <summary>
    /// The W6 sweep as a census assertion (<see cref="CompositionCensus"/>): on the reduced sample (1,000 systems, about 3,400
    /// solid bodies) no composition breaks any rule research 30 states that the composed field can express, and every rule
    /// meets cases (except F9's dunes under the sea: no dune sea lies on an ocean body, so it is counted and must stay at 0).
    /// <para>The audit sample (20,000 systems) runs the same test with <c>PG_COMPOSITION_CENSUS_SYSTEMS=5000</c>, and
    /// <c>PG_COMPOSITION_CENSUS_OUT</c> names a file for the report.</para>
    /// </summary>
    public class CompositionCensusTests
    {
        private readonly ITestOutputHelper _out;

        public CompositionCensusTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void Census_NoCompositionBreaksARule()
        {
            int perSeed = VarietySampler.ReducedSystemsPerSeed;
            string? env = Environment.GetEnvironmentVariable("PG_COMPOSITION_CENSUS_SYSTEMS");
            if (!string.IsNullOrEmpty(env)) perSeed = int.Parse(env, CultureInfo.InvariantCulture);
            CompositionCensus c = CompositionCensus.Run(VarietyRegressionTests.Sampler, perSeed, Environment.ProcessorCount);
            var lines = c.Lines();
            foreach (string l in lines) _out.WriteLine(l);
            string? path = Environment.GetEnvironmentVariable("PG_COMPOSITION_CENSUS_OUT");
            if (!string.IsNullOrEmpty(path)) File.WriteAllLines(path, lines);
            Assert.Equal(VarietySampler.Seeds.Count * perSeed, c.Systems);
            for (int r = 0; r < CompositionCensus.Rules.Count; r++)
            {
                string id = CompositionCensus.Rules[r].Id;
                Assert.True(c.Breaks(r) == 0, id + ": " + c.Breaks(r) + " breaks, first: " + (c.Examples(r).Count > 0 ? c.Examples(r)[0] : ""));
                if (r == CompositionCensus.DunesSea) Assert.Equal(0, c.Applies(r));
                else Assert.True(c.Applies(r) > 0, id + " applies to no case");
            }
            // Both identity compositions (SF-960, SF-967) on every body, and every lean composition (the dome, the fill plain,
            // the plateau, one term, and the four together) against the general path on every body.
            Assert.Equal(2 * c.Bodies, c.Applies(CompositionCensus.Identity));
            Assert.Equal(5 * c.Bodies, c.Applies(CompositionCensus.Lean));
            // Every probe ran, on enough landforms to mean something.
            Assert.True(c["lakes"] > 100 && c["rayedCraters"] > 1000 && c["duneSeas"] > 300,
                "lakes " + c["lakes"] + ", rayed craters " + c["rayedCraters"] + ", dune seas " + c["duneSeas"]);
            Assert.True(c["probes.trough"] > 100 && c["probes.sink"] > 200 && c["probes.calderaFill"] > 100 && c["selections"] > 1000);
            // The breaches of the rim off its centre and between any fixed rim points (review round 3), on every lake.
            Assert.True(c["probes.rimPit"] == 5 * c["lakes"] && c["probes.rimCrater"] == c["lakes"] && c["probes.graben"] == 2 * c["lakes"] && c["probes.seaBreach"] > 100,
                "rim pits " + c["probes.rimPit"] + ", craters " + c["probes.rimCrater"] + ", grabens " + c["probes.graben"] + ", sea breaches " + c["probes.seaBreach"]);
            // Tilts toward each rim's lowest point (down and up), crater populations across every rim (with probes and
            // without), on (almost) every lake, and review round 4's narrow bowls on the rim between any fixed turns.
            Assert.True(c["probes.tiltToward"] == 2 * c["lakes"] && c["probes.population"] > c["lakes"] && c["probes.narrowBowl"] > 2 * c["lakes"],
                "tilts " + c["probes.tiltToward"] + ", populations " + c["probes.population"] + ", narrow bowls " + c["probes.narrowBowl"]);
            // The levels followed declared bounds: identity compositions read nothing (SF-960 on every body with lakes keeps
            // them unchanged), and the breaches lowered or drained lakes.
            Assert.True(c["levels.unchanged"] > 0 && c["levels.lowered"] + c["levels.dry"] > c["probes.narrowBowl"],
                "unchanged " + c["levels.unchanged"] + ", lowered " + c["levels.lowered"] + ", dry " + c["levels.dry"]);
            // The worst lava over its rim's lowest point beyond today's, on the dense ring: within the tolerance.
            Assert.True(c.Worst("F1.lava-spill.overM") <= LevelsTests.RingToleranceM, "worst " + c.Worst("F1.lava-spill.overM"));
        }
    }
}
