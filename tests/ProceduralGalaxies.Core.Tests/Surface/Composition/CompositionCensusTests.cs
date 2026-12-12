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
            // Every probe ran, on enough landforms to mean something.
            Assert.True(c["lakes"] > 100 && c["rayedCraters"] > 1000 && c["duneSeas"] > 300,
                "lakes " + c["lakes"] + ", rayed craters " + c["rayedCraters"] + ", dune seas " + c["duneSeas"]);
            Assert.True(c["probes.trough"] > 100 && c["probes.sink"] > 200 && c["probes.calderaFill"] > 100 && c["selections"] > 1000);
        }
    }
}
