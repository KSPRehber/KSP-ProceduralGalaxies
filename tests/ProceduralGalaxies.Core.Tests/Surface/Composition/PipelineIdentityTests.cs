using System.Threading.Tasks;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Surface.Composition;
using ProceduralGalaxies.Core.Surface.Features;
using ProceduralGalaxies.GoldenCheck;
using ProceduralGalaxies.GoldenCheck.Terms;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Surface.Composition
{
    /// <summary>
    /// Surface features W6 row: "versions 1-4 bit-identical". Versions 1-4 never compose (their fields run today's code), a
    /// version-5 field with nothing composed evaluates exactly as version 4, and so does one with an identity term at every
    /// hook of the pipeline (so the hooks sit where they do no harm; its raw bounds are summed through the stages, so they
    /// match up to rounding).
    /// </summary>
    public class PipelineIdentityTests
    {
        private const int Directions = 1000;

        /// <summary>
        /// The dense digest of the shipped versions over the golden bodies, 4,096 directions each (GoldenCheck
        /// <c>--legacy-digest</c>), recorded on sf-integration 09392b8 before the pipeline existed, under .NET 10 and Mono 6.12
        /// (test-output/surface-features/wave0/W6/legacy-digest-base-*.txt).
        /// </summary>
        private static readonly ulong[] BaseDigests = { 0x7617B673AB109F0BUL, 0x0908049312A4D31EUL, 0xAB860D8B627C3618UL, 0xD623EC9197E205C0UL };

        [Fact]
        public void ShippedVersions_DenseDigestUnchanged()
        {
            for (int v = SurfaceGenerator.MinSupportedVersion; v <= 4; v++)
            {
                ulong d = PipelineCheck.VersionDigest(v, 4096, out int bodies);
                Assert.Equal(970, bodies);
                Assert.True(d == BaseDigests[v - 1], "surface version " + v + ": dense digest " + d.ToString("X16") + ", before the pipeline " + BaseDigests[v - 1].ToString("X16"));
            }
        }

        [Fact]
        public void Versions1To4_NeverCompose_EvenHoldingFeatures()
        {
            var specs = GoldenSurfaces.Specs;
            int[] all = { TermStubs.NoOp, TermStubs.Dome, TermStubs.FillPlain, TermStubs.Plateau, TermStubs.Provinces, TermStubs.CraterSwap, TermStubs.PaletteSwap };
            Parallel.For(0, specs.Count / 7, k =>
            {
                SurfaceSpec s = specs[7 * k];
                for (int v = 1; v <= 4; v++)
                {
                    var plain = new TerrainField(PipelineSpecs.WithVersion(s, v), TermStubs.Registry);
                    var held = new TerrainField(PipelineSpecs.WithVersion(s, v, TermStubs.Set(s.Seed, all)), TermStubs.Registry);
                    Assert.Null(plain.Pipeline);
                    Assert.Null(held.Pipeline);
                    Assert.Empty(held.CompositionProblems);
                    GoldenSurfaces.Same(plain, held, 300, "body " + 7 * k + " at version " + v);
                }
            });
        }

        [Fact]
        public void EmptyPipeline_EvaluatesAsVersion4()
        {
            var specs = GoldenSurfaces.Specs;
            Parallel.For(0, specs.Count, i =>
            {
                SurfaceSpec s = specs[i];
                Assert.Equal(4, s.Version);
                var v4 = new TerrainField(s);
                var v5 = new TerrainField(TermStubs.Spec(s));
                Assert.NotNull(v5.Pipeline);
                Assert.Equal(0, v5.Pipeline!.FeatureCount);
                Assert.Equal(Legacy.None, v5.Pipeline.ReplacedTerms);
                GoldenSurfaces.Same(v4, v5, Directions, "golden body " + i + " (" + s.Kind + "/" + s.Style + ")");
            });
        }

        [Fact]
        public void IdentityTermAtEveryHook_EvaluatesAsVersion4()
        {
            var specs = GoldenSurfaces.Specs;
            Parallel.For(0, specs.Count, i =>
            {
                SurfaceSpec s = specs[i];
                var v4 = new TerrainField(s);
                var v5 = new TerrainField(TermStubs.Spec(s, TermStubs.NoOp), TermStubs.Registry);
                TerrainPipeline p = v5.Pipeline!;
                Assert.Empty(v5.CompositionProblems);
                Assert.Equal(1, p.FeatureCount);
                Assert.Equal(1, p.SubstrateCount);
                Assert.Equal(5, p.HeightCount);
                Assert.Equal(7, p.ColourCount);
                Assert.Equal(1, p.BiomeCount);
                Assert.Equal(1, p.MaterialCount);
                Assert.Equal(1, p.GlowCount);
                // The raw bounds go through the composed stages (another summation order): equal up to rounding.
                GoldenSurfaces.Same(v4, v5, Directions, "golden body " + i + " (" + s.Kind + "/" + s.Style + ")", exactBounds: false);
            });
        }
    }
}
