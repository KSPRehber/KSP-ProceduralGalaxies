using System;
using System.Collections.Generic;
using System.Linq;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Surface.Composition;
using ProceduralGalaxies.Core.Surface.Features;
using ProceduralGalaxies.Core.Surface.Hooks;
using ProceduralGalaxies.Core.Surface.State;
using ProceduralGalaxies.Core.Tests.Surface.Composition;
using ProceduralGalaxies.GoldenCheck;
using ProceduralGalaxies.GoldenCheck.Terms;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Surface.Hooks
{
    /// <summary>
    /// Surface features W7: the cosmetic hooks are live. A stub feature's ground term, scatter rule, air contribution and
    /// glow contribution reach the ground map, the scatter style, the cloud layer and the glow; heights and biomes never
    /// move; versions 1-4 and features outside the registry get none; a feature that throws adds nothing.
    /// </summary>
    public class CosmeticHookTests
    {
        private static readonly FeatureRegistry Reg = FeatureRegistry.Build(new[] { typeof(Hooks997), typeof(Thrower998) });

        private static readonly ScatterStyle StubStyle = new ScatterStyle(ScatterAsset.IceRock, new SurfaceColor(0.1, 0.2, 0.3), 0.123);
        private static readonly SurfaceColor Green = new SurfaceColor(0, 1, 0);

        private static SurfaceSpec WithStubs(SurfaceSpec today, params int[] numbers)
        {
            var records = numbers.Select(n => FeatureWriter.ForTest(n).ToRecord()).ToList();
            return PipelineSpecs.WithVersion(today, FeatureSet.FirstVersion, new FeatureSet(TermStubs.Character, records));
        }

        [Fact]
        public void Resolve_CollectsEveryKindOfHook_AndListsAThrowingFeature()
        {
            SurfaceSpec spec = WithStubs(GoldenSurfaces.Specs[3], 997, 998);
            CosmeticHooks hooks = CosmeticHooks.Resolve(spec, Reg);
            Assert.Single(hooks.GroundTerms);
            Assert.Single(hooks.ScatterRules);
            Assert.Single(hooks.AirContributions);
            Assert.Single(hooks.GlowContributions);
            Assert.False(hooks.IsEmpty);
            Assert.Single(hooks.Problems);
            Assert.Contains("failed to add its cosmetic hooks", hooks.Problems[0]);
        }

        [Fact]
        public void VersionsOneToFour_AndFeaturesOutsideTheRegistry_GetNoHooks()
        {
            SurfaceSpec today = GoldenSurfaces.Specs[3];
            Assert.True(today.Version < FeatureSet.FirstVersion);
            Assert.Same(CosmeticHooks.None, CosmeticHooks.Resolve(today, Reg));
            Assert.Same(CosmeticHooks.None, CosmeticHooks.For(today));
            // The Core registry holds no stub: a version 5 body with stub records gets none from it, and None is never cached
            // (a cached spec could outlive its system on a collector that keeps ConditionalWeakTable keys alive).
            SurfaceSpec v5 = WithStubs(today, 997);
            Assert.Same(CosmeticHooks.None, CosmeticHooks.For(v5));
            Assert.Same(CosmeticHooks.None, CosmeticHooks.For(v5));
            Assert.False(CosmeticHooks.IsCached(v5));
            Assert.False(CosmeticHooks.IsCached(today));
            Assert.Same(CosmeticHooks.None, CosmeticHooks.Resolve(WithStubs(today), Reg));
            Assert.True(CosmeticHooks.None.IsEmpty);
        }

        [Fact]
        public void GroundTerms_ReachTheGroundMap_ButNeverHeightsOrNormals()
        {
            SurfaceSpec spec = WithStubs(GoldenSurfaces.Specs[5], 997);
            var field = new TerrainField(spec, Reg);
            var settings = new GroundMapSettings(64, 8, 4, 2);
            foreach (int level in new[] { 0, 3 })
            {
                var rect = new GroundMapRect(2, level, -4, -4, 8, 8);
                GroundMapTile plain = GroundMap.Bake(field, settings, rect);
                GroundMapTile hooked = GroundMap.Bake(field, settings, rect, null, CosmeticHooks.Resolve(spec, Reg));
                Assert.Equal(plain.Heights, hooked.Heights);
                Assert.Equal(plain.Normal, hooked.Normal);
                for (int t = 0; t < plain.Heights.Length; t++)
                {
                    Assert.Equal(255, hooked.ColourStrata[4 * t]);           // the term's red
                    Assert.Equal(plain.ColourStrata[4 * t + 1], hooked.ColourStrata[4 * t + 1]);
                    Assert.Equal(255, hooked.Weights[4 * t + 3]);            // the term's frost
                }
                Assert.Contains(plain.ColourStrata.Where((b, i) => i % 4 == 0), b => b != 255);
            }
        }

        [Fact]
        public void ScatterAirAndGlowHooks_ReachTheirConsumers()
        {
            SurfaceSpec spec = WithStubs(GoldenSurfaces.Specs[5], 997);
            CosmeticHooks hooks = CosmeticHooks.Resolve(spec, Reg);
            Assert.Same(StubStyle, ScatterRules.For(spec, hooks));
            ScatterStyle? plain = ScatterRules.For(spec);
            Assert.NotSame(StubStyle, plain);

            GlowLook glow = GlowLook.For(spec, hooks);
            Assert.True(glow.Glows);
            Assert.Equal(Green, glow.Color);
            Assert.Equal(new GlowLook(spec.Glows, null), GlowLook.For(spec));

            KspBodySpec withAir = CosmeticBaseline.Bodies().Select(b => b.Ksp).First(k => CloudLook.For(k) != null);
            Assert.NotNull(CloudLook.For(withAir, CosmeticHooks.None));
            Assert.Null(CloudLook.For(withAir, hooks)); // the stub clears the sky
        }

        [Feature(997, "Hook stub")]
        private sealed class Hooks997 : FeatureDef
        {
            public override Eligibility Needs(PlanetState s) => Eligibility.No;
            public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w) { }

            public override void Cosmetics(FeatureRecord record, CosmeticContext context)
            {
                context.Add(new Red());
                context.Add(new Rocks());
                context.Add(new Clear());
                context.Add(new GreenGlow());
            }

            private sealed class Red : IGroundTerm
            {
                public void Apply(double x, double y, double z, ref SurfaceSample sample, ref GroundMaterial material)
                {
                    sample.R = 1;
                    sample.Height += 1e6; // never reaches the map
                    sample.Biome = 0;
                    material.Frost = 1;
                }
            }

            private sealed class Rocks : IScatterRule
            {
                public ScatterStyle? Apply(ScatterStyle? style, SurfaceSpec spec) => StubStyle;
            }

            private sealed class Clear : IAirContribution
            {
                public CloudLook? Apply(CloudLook? clouds, KspBodySpec spec) => null;
            }

            private sealed class GreenGlow : IGlowContribution
            {
                public GlowLook Apply(GlowLook glow, SurfaceSpec spec) => new GlowLook(true, Green);
            }
        }

        [Feature(998, "Throwing hook stub")]
        private sealed class Thrower998 : FeatureDef
        {
            public override Eligibility Needs(PlanetState s) => Eligibility.No;
            public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w) { }
            public override void Cosmetics(FeatureRecord record, CosmeticContext context) => throw new InvalidOperationException("stub");
        }
    }
}
