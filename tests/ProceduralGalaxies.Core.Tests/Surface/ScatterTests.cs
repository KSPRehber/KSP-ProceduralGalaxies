using System;
using System.Linq;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Systems;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Surface
{
    /// <summary>P5 step 8: scatter rules (taste, but with hard edges: none under water, none on cliffs).</summary>
    public class ScatterTests
    {
        [Fact]
        public void EverySolidKind_GetsAStyle_WithATintInRange()
        {
            foreach (var (body, ksp) in SurfaceBodies.All)
            {
                SurfaceSpec spec = SurfaceGenerator.Generate(body, ksp)!;
                ScatterStyle? style = ScatterRules.For(spec);
                Assert.NotNull(style);
                Assert.InRange(style!.Density, 0.05, 1);
                foreach (double c in new[] { style.Tint.R, style.Tint.G, style.Tint.B }) Assert.InRange(c, 0, 1);
                bool dark = spec.Kind == BodyKind.Lava || spec.Style == SurfaceStyle.Carbon || spec.Style == SurfaceStyle.DarkRubble ||
                            spec.Style == SurfaceStyle.Sulfur;
                ScatterAsset expected = spec.Kind == BodyKind.Ice || spec.Kind == BodyKind.IcyMoon ? ScatterAsset.IceRock
                    : dark ? ScatterAsset.DarkRock : ScatterAsset.Rock;
                Assert.Equal(expected, style.Asset);
            }
        }

        [Fact]
        public void Weight_NoneUnderWater_FewOnCliffs_MostInCraters()
        {
            foreach (BiomeCategory c in Enum.GetValues(typeof(BiomeCategory)))
            {
                Assert.Equal(0, ScatterRules.Weight(c, 5, underwater: true));
                for (double slope = 0; slope <= 90; slope += 5)
                    Assert.InRange(ScatterRules.Weight(c, slope, false), 0, 1);
                Assert.True(ScatterRules.Weight(c, 60, false) < 0.15, c + " on a 60° cliff");
                Assert.Equal(0, ScatterRules.Weight(c, 75, false));
            }
            Assert.Equal(0, ScatterRules.Weight(BiomeCategory.Water, 5, false));
            Assert.True(ScatterRules.Weight(BiomeCategory.Craters, 5, false) > ScatterRules.Weight(BiomeCategory.Lowlands, 5, false));
            Assert.True(ScatterRules.Weight(BiomeCategory.Mountains, 12, false) > ScatterRules.Weight(BiomeCategory.Shores, 12, false));
            Assert.Equal(0, ScatterRules.SizeShare(0));
            Assert.Equal(1, ScatterRules.SizeShare(1));
            Assert.Equal(0.125, ScatterRules.SizeShare(0.25), 12);
        }

        [Fact]
        public void TerrainField_CategoryOf_MapsEachBiomeToItsOwnCategory()
        {
            foreach (var (body, ksp) in SurfaceBodies.All.Take(12))
            {
                var field = new TerrainField(SurfaceGenerator.Generate(body, ksp)!);
                var cats = Enumerable.Range(0, field.Biomes.Count).Select(field.CategoryOf).ToArray();
                Assert.Equal(cats.Length, cats.Distinct().Count());
                // Sampled biomes land on categories the field has.
                for (int k = 0; k < 200; k++)
                {
                    double a = k * 0.731, b = k * 0.377;
                    double x = Math.Cos(a) * Math.Cos(b), y = Math.Sin(b), z = Math.Sin(a) * Math.Cos(b);
                    SurfaceSample s = field.Sample(x, y, z);
                    Assert.InRange(s.Biome, 0, field.Biomes.Count - 1);
                    Assert.Contains(field.CategoryOf(s.Biome), cats);
                }
            }
        }
    }
}
