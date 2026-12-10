using System.Text.RegularExpressions;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Surface.Variety;
using ProceduralGalaxies.Core.Systems;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Surface.Variety
{
    /// <summary>The frozen L3-v4 key (research 30 §8.5): its grammar and how its levels nest. VarietyRegressionTests pins its text.</summary>
    public class LookKeyV4Tests
    {
        private static readonly Regex L3Grammar = new Regex(
            @"^(Lava|Rocky|Ocean|Ice|Moon|IcyMoon)/(Classic|IronRed|Desert|Carbon|Sulfur|Nitrogen|TigerStripes|Archipelago|DarkRubble) " +
            @"ocean=[01] caps=[01] cloud=(None|Wet|Deck|Haze|Wisps|Scattered) glow=[01] mtn=[01] craters=(none|sparse|moderate|heavy) " +
            @"feat=[V-][B-][C-] land=[D-][M-][R-][Y-][N-][L-]$");

        [Fact]
        public void EveryStyledBodyHasAWellFormedNestedKey()
        {
            foreach (var kv in StyledBodies.ByStyle)
            {
                KspBodySpec ks = kv.Value.Ksp;
                SurfaceSpec s = ks.Appearance!.Surface!;
                CloudLook? cloud = CloudLook.For(ks);
                string l1 = LookKeyV4.L1(s), l2 = LookKeyV4.L2(s, cloud), l3 = LookKeyV4.L3(s, cloud);
                Assert.Matches(L3Grammar, l3);
                Assert.StartsWith(l1 + " ", l2);
                Assert.StartsWith(l2 + " ", l3);
                Assert.Equal(l3, LookKeyV4.L3(ks));
                Assert.Equal(s.Kind + "/" + s.Style, l1); // version-4 names are the enum names
                Assert.Contains(" cloud=" + (cloud == null ? "None" : cloud.Kind.ToString()) + " ", l3);
                Assert.Contains(" craters=" + LookKeyV4.CraterRegime(s) + " ", l3);
            }
        }

        [Fact]
        public void CraterRegimeUsesTheAuditThresholds()
        {
            foreach (var kv in StyledBodies.ByStyle)
            {
                SurfaceSpec s = kv.Value.Ksp.Appearance!.Surface!;
                string expected = !s.HasCraters ? "none" : s.CraterPresence < 0.15 ? "sparse" : s.CraterPresence < 0.4 ? "moderate" : "heavy";
                Assert.Equal(expected, LookKeyV4.CraterRegime(s));
                Assert.Equal((s.Features.VolcanoCount > 0 ? "V" : "-") + (s.Features.BasinCount > 0 ? "B" : "-") + (s.Features.CanyonCount > 0 ? "C" : "-"),
                    LookKeyV4.FeatureFlags(s));
            }
        }

        [Fact]
        public void BodiesWithoutASurfaceHaveNoKey()
        {
            VarietySampler sampler = VarietyRegressionTests.Sampler;
            var systems = new SystemGenerator(sampler.Parameters);
            var mapper = new KspMapper(ScaleProfile.Stock, PoolLimits.Default);
            int without = 0, with = 0;
            for (int k = 0; k < 40 && (without == 0 || with == 0); k++)
                foreach (KspBodySpec ks in sampler.Build(0, k, systems, mapper).Mapped.Bodies)
                {
                    if (ks.Appearance?.Surface == null) { Assert.Null(LookKeyV4.L3(ks)); without++; }
                    else { Assert.NotNull(LookKeyV4.L3(ks)); with++; }
                }
            Assert.True(without > 0 && with > 0, $"{without} bodies without a surface, {with} with one");
        }
    }
}
