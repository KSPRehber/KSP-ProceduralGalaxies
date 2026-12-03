using System;
using System.Collections.Generic;
using System.Linq;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Systems;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Surface
{
    /// <summary>Surfaces with large features (looks phase B3), from sector 420.0.0 of the "Kerbal" seed: a few of each type.</summary>
    internal static class FeatureBodies
    {
        private static readonly Lazy<List<SurfaceSpec>> Cache = new Lazy<List<SurfaceSpec>>(Find);

        public static IReadOnlyList<SurfaceSpec> All => Cache.Value;

        private static List<SurfaceSpec> Find()
        {
            const int perType = 4;
            var stars = new SectorGenerator(0x92678FBC1719A9CBUL, GalaxyParameters.Default);
            var systems = new SystemGenerator(GalaxyParameters.Default);
            var mapper = new KspMapper(ScaleProfile.Stock, PoolLimits.Default);
            var sector = new SectorCoord(420, 0, 0);
            int n = stars.Generate(sector).Count, volcanoes = 0, basins = 0, canyons = 0;
            var found = new List<SurfaceSpec>();
            for (int i = 0; i < n && (volcanoes < perType || basins < perType || canyons < perType); i++)
                foreach (KspBodySpec k in mapper.Map(systems.Generate(stars.GenerateStar(sector, i))).Bodies)
                {
                    SurfaceFeatures? f = k.Appearance?.Surface?.Features;
                    if (f == null || !f.Any) continue;
                    bool want = (f.VolcanoCount > 0 && volcanoes < perType) || (f.BasinCount > 0 && basins < perType) ||
                                (f.CanyonCount > 0 && canyons < perType);
                    if (!want) continue;
                    found.Add(k.Appearance!.Surface!);
                    if (f.VolcanoCount > 0) volcanoes++;
                    if (f.BasinCount > 0) basins++;
                    if (f.CanyonCount > 0) canyons++;
                }
            return found;
        }
    }

    public class FeatureTests
    {
        [Fact]
        public void EveryFeatureTypeOccursNearHome()
        {
            Assert.Contains(FeatureBodies.All, s => s.Features.VolcanoCount > 0);
            Assert.Contains(FeatureBodies.All, s => s.Features.BasinCount > 0);
            Assert.Contains(FeatureBodies.All, s => s.Features.CanyonCount > 0);
        }

        [Fact]
        public void FeaturedSurfaces_AreValid_AndStayInBounds()
        {
            var rnd = new Random(3);
            foreach (SurfaceSpec spec in FeatureBodies.All)
            {
                Assert.True(spec.IsValid(out string why), why);
                var field = new TerrainField(spec);
                int clamped = 0;
                const int n = 20_000;
                for (int i = 0; i < n; i++)
                {
                    NoiseTests.UnitVector(rnd, out double x, out double y, out double z);
                    double h = field.Height(x, y, z);
                    Assert.InRange(h, spec.MinHeightM, spec.MaxHeightM);
                    if (h == spec.MinHeightM || h == spec.MaxHeightM) clamped++;
                }
                Assert.True(clamped < n / 200, spec.Features + ": " + clamped + " samples clamped");
                foreach (var (x, y, z) in field.FeatureProbes())
                {
                    double h = field.Height(x, y, z);
                    Assert.True(h > spec.MinHeightM && h < spec.MaxHeightM, spec.Features + ": a feature extreme sits on the height bound");
                }
            }
        }

        [Fact]
        public void FeatureProbes_LandInTheirBiomes()
        {
            int hits = 0, probes = 0;
            foreach (SurfaceSpec spec in FeatureBodies.All)
            {
                var field = new TerrainField(spec);
                string[] featureNames = { "Canyons", "Rifts", "Volcanoes", "Basins" };
                Assert.Contains(field.Biomes, b => featureNames.Contains(b));
                foreach (var (x, y, z) in field.FeatureProbes())
                {
                    probes++;
                    if (featureNames.Contains(field.Biomes[field.Sample(x, y, z).Biome])) hits++;
                }
            }
            // Basin rims and caldera rims are probes too; water, ice caps and other features can cover a few.
            Assert.True(hits >= probes / 2, hits + " of " + probes + " probes in a feature biome");
        }

        [Fact]
        public void Heights_AreContinuousAcrossFeatures()
        {
            foreach (SurfaceSpec spec in FeatureBodies.All)
            {
                var field = new TerrainField(spec);
                double step = 20 / spec.RadiusM; // 20 m
                foreach (var (px, py, pz) in field.FeatureProbes())
                {
                    // Walk 400 steps through each probe along a fixed tangent.
                    double tx = 0.6 * py - 0.8 * pz, ty = 0.8 * pz * 0 + 0.8 * px - 0.0 * pz, tz = -0.6 * px;
                    double k = tx * px + ty * py + tz * pz;
                    tx -= k * px; ty -= k * py; tz -= k * pz;
                    double l = Math.Sqrt(tx * tx + ty * ty + tz * tz);
                    if (l < 1e-6) continue;
                    tx /= l; ty /= l; tz /= l;
                    double prev = double.NaN;
                    for (int i = -200; i <= 200; i++)
                    {
                        double a = i * step, x = px + a * tx, y = py + a * ty, z = pz + a * tz;
                        double m = Math.Sqrt(x * x + y * y + z * z);
                        double h = field.Height(x / m, y / m, z / m);
                        if (!double.IsNaN(prev))
                            Assert.True(Math.Abs(h - prev) < 0.9 * 20 * 2 + 5, spec.Features + ": jump of " + (h - prev).ToString("F1") + " m over 20 m");
                        prev = h;
                    }
                }
            }
        }

        [Fact]
        public void Version1_HasNoFeatures_AndRulesFollowTheAir()
        {
            foreach (var (body, ksp) in SurfaceBodies.All)
                Assert.False(SurfaceGenerator.Generate(body, ksp, version: 1)!.Features.Any);
            for (double r = 0; r < 1; r += 0.05)
            {
                Assert.Equal(0, SurfaceGenerator.PickFeatures(BodyKind.Moon, SurfaceStyle.Classic, 5, 4000, r, r, r).BasinCount);
                Assert.Equal(0, SurfaceGenerator.PickFeatures(BodyKind.Ocean, SurfaceStyle.Classic, 100, 4000, r, r, r).Any ? 1 : 0);
                SurfaceFeatures f = SurfaceGenerator.PickFeatures(BodyKind.Moon, SurfaceStyle.DarkRubble, 0, 4000, r, r, r);
                Assert.InRange(f.BasinCount, 0, 3);
                Assert.True(f.IsValid(1e6));
            }
        }
    }
}
