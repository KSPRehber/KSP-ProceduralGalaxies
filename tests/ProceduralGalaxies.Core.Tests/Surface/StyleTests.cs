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
    /// <summary>One generated body per surface style (looks phase B2), from sector 420.0.0 of the "Kerbal" seed.</summary>
    internal static class StyledBodies
    {
        private static readonly Lazy<Dictionary<SurfaceStyle, (BodyData Body, KspBodySpec Ksp)>> Cache =
            new Lazy<Dictionary<SurfaceStyle, (BodyData, KspBodySpec)>>(Find);

        public static IReadOnlyDictionary<SurfaceStyle, (BodyData Body, KspBodySpec Ksp)> ByStyle => Cache.Value;

        private static Dictionary<SurfaceStyle, (BodyData, KspBodySpec)> Find()
        {
            var stars = new SectorGenerator(0x92678FBC1719A9CBUL, GalaxyParameters.Default);
            var systems = new SystemGenerator(GalaxyParameters.Default);
            var mapper = new KspMapper(ScaleProfile.Stock, PoolLimits.Default);
            var found = new Dictionary<SurfaceStyle, (BodyData, KspBodySpec)>();
            var sector = new SectorCoord(420, 0, 0);
            int n = stars.Generate(sector).Count;
            int all = Enum.GetValues(typeof(SurfaceStyle)).Length;
            for (int i = 0; i < n && found.Count < all; i++)
            {
                StarSystemData sys = systems.Generate(stars.GenerateStar(sector, i));
                var byId = new Dictionary<string, BodyData>();
                foreach (BodyData p in sys.Planets)
                {
                    byId[p.Id.ToString()] = p;
                    foreach (BodyData m in p.Moons) byId[m.Id.ToString()] = m;
                }
                foreach (KspBodySpec k in mapper.Map(sys).Bodies)
                {
                    SurfaceSpec? s = k.Appearance?.Surface;
                    if (s != null && !found.ContainsKey(s.Style) && byId.TryGetValue(k.Id.ToString(), out BodyData? b)) found[s.Style] = (b, k);
                }
            }
            return found;
        }
    }

    public class StyleTests
    {
        [Fact]
        public void EveryStyleOccursNearHome()
        {
            foreach (SurfaceStyle s in Enum.GetValues(typeof(SurfaceStyle)))
                Assert.True(StyledBodies.ByStyle.ContainsKey(s), s + " not found in sector 420.0.0");
        }

        [Fact]
        public void Version1_IsTheClassicSurface_AndClassicVersion2DiffersOnlyInVersion()
        {
            int classic = 0;
            foreach (var (body, ksp) in SurfaceBodies.All)
            {
                SurfaceSpec v1 = SurfaceGenerator.Generate(body, ksp, version: 1)!;
                Assert.Equal(1, v1.Version);
                Assert.Equal(SurfaceStyle.Classic, v1.Style);
                Assert.True(v1.IsValid(out string why), body.Id + ": " + why);

                SurfaceSpec v2 = SurfaceGenerator.Generate(body, ksp)!;
                Assert.Equal(SurfaceGenerator.Version, v2.Version);
                if (v2.Style != SurfaceStyle.Classic || v2.Features.Any) continue;
                classic++;
                Assert.Equal(v1.ContinentAmplitudeM, v2.ContinentAmplitudeM);
                Assert.Equal(v1.MountainAmplitudeM, v2.MountainAmplitudeM);
                Assert.Equal(v1.CraterPresence, v2.CraterPresence);
                Assert.Equal(v1.SeaLevelOffsetM, v2.SeaLevelOffsetM);
                Assert.Equal(v1.MaxHeightM, v2.MaxHeightM);
                Assert.Equal(v1.LowColor, v2.LowColor);
                Assert.Equal(v1.AccentColor, v2.AccentColor);
                Assert.Equal(v1.BiomeMask, v2.BiomeMask);
                TerrainField a = new TerrainField(v1), b = new TerrainField(v2);
                Assert.Equal(a.Biomes, b.Biomes);
                for (int i = 0; i < 256; i++)
                {
                    SurfaceGenerator.FibonacciDirection(i, 256, out double x, out double y, out double z);
                    SurfaceSample p = a.Sample(x, y, z), q = b.Sample(x, y, z);
                    Assert.Equal(p.Height, q.Height);
                    Assert.Equal(p.R, q.R);
                    Assert.Equal(p.Biome, q.Biome);
                    Assert.Equal(p.Glow, q.Glow);
                }
            }
            Assert.True(classic > 5, "only " + classic + " classic bodies to compare");
        }

        [Fact]
        public void MapperAtVersion1_MakesOnlyClassicSurfaces()
        {
            var stars = new SectorGenerator(0x92678FBC1719A9CBUL, GalaxyParameters.Default);
            var systems = new SystemGenerator(GalaxyParameters.Default);
            var old = new KspMapper(ScaleProfile.Stock, PoolLimits.Default, surfaceVersion: 1);
            var sector = new SectorCoord(420, 0, 0);
            for (int i = 0; i < 20; i++)
                foreach (KspBodySpec k in old.Map(systems.Generate(stars.GenerateStar(sector, i))).Bodies)
                {
                    SurfaceSpec? s = k.Appearance?.Surface;
                    if (s == null) continue;
                    Assert.Equal(1, s.Version);
                    Assert.Equal(SurfaceStyle.Classic, s.Style);
                }
            Assert.Throws<ArgumentOutOfRangeException>(() => new KspMapper(ScaleProfile.Stock, PoolLimits.Default, surfaceVersion: SurfaceGenerator.Version + 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => new KspMapper(ScaleProfile.Stock, PoolLimits.Default, surfaceVersion: 0));
        }

        [Fact]
        public void IsValid_ReadsEverySupportedVersion_AndCatchesStylesOutsideTheirVersion()
        {
            var (body, ksp) = StyledBodies.ByStyle[SurfaceStyle.IronRed];
            SurfaceSpec g = SurfaceGenerator.Generate(body, ksp)!;
            Assert.True(g.IsValid(out string why), why);
            Assert.True(With(g, 1, SurfaceStyle.Classic, SurfaceFeatures.None).IsValid(out why), why);
            if (g.Features.Any) Assert.False(With(g, 1, SurfaceStyle.Classic).IsValid(out why));
            Assert.False(With(g, 1, SurfaceStyle.IronRed, SurfaceFeatures.None).IsValid(out why));
            Assert.Equal("style", why);
            Assert.False(With(g, SurfaceGenerator.Version + 1, g.Style).IsValid(out why));
            Assert.Contains("terrain version", why);
            Assert.False(With(g, 0, SurfaceStyle.Classic, SurfaceFeatures.None).IsValid(out why));
            Assert.False(With(g, 2, (SurfaceStyle)99).IsValid(out why));
        }

        [Fact]
        public void EveryStyle_IsValid_NamedAndBounded()
        {
            var rnd = new Random(7);
            foreach (var kv in StyledBodies.ByStyle)
            {
                var (body, ksp) = kv.Value;
                SurfaceSpec spec = SurfaceGenerator.Generate(body, ksp)!;
                Assert.Equal(kv.Key, spec.Style);
                Assert.True(spec.IsValid(out string why), kv.Key + " " + body.Id + ": " + why);
                var field = new TerrainField(spec);
                Assert.NotEmpty(field.Biomes);
                Assert.All(field.Biomes, name => Assert.Matches("^[A-Z][a-z]+( [A-Z][a-z]+)*$", name));
                Assert.Equal(field.Biomes.Count, field.Biomes.Distinct().Count());
                for (int i = 0; i < 3_000; i++)
                {
                    NoiseTests.UnitVector(rnd, out double x, out double y, out double z);
                    SurfaceSample s = field.Sample(x, y, z);
                    Assert.InRange(s.Height, spec.MinHeightM, spec.MaxHeightM);
                    Assert.InRange(s.R, 0f, 1f);
                    Assert.InRange(s.G, 0f, 1f);
                    Assert.InRange(s.B, 0f, 1f);
                    Assert.InRange(s.Glow, 0f, 1f);
                    if (!spec.Glows) Assert.Equal(0f, s.Glow);
                }
            }
        }

        [Fact]
        public void Styles_LookDifferentFromTheirKindsClassicColours()
        {
            foreach (var kv in StyledBodies.ByStyle.Where(s => s.Key != SurfaceStyle.Classic && s.Key != SurfaceStyle.Archipelago))
            {
                var (body, ksp) = kv.Value;
                SurfaceSpec styled = SurfaceGenerator.Generate(body, ksp)!, classic = SurfaceGenerator.Generate(body, ksp, version: 1)!;
                double[] a = Mean(new TerrainField(styled)), b = Mean(new TerrainField(classic));
                double d = Math.Abs(a[0] - b[0]) + Math.Abs(a[1] - b[1]) + Math.Abs(a[2] - b[2]);
                Assert.True(d > 0.08, kv.Key + " " + body.Id + ": mean colour moved only " + d.ToString("F3"));
            }
        }

        [Fact]
        public void SulfurCalderas_Glow_OnASmallShare()
        {
            var (body, ksp) = StyledBodies.ByStyle[SurfaceStyle.Sulfur];
            var field = new TerrainField(SurfaceGenerator.Generate(body, ksp)!);
            Assert.True(field.Spec.Glows);
            int lit = 0;
            const int n = 20_000;
            for (int i = 0; i < n; i++)
            {
                SurfaceGenerator.FibonacciDirection(i, n, out double x, out double y, out double z);
                if (field.Sample(x, y, z).Glow > 0.05f) lit++;
            }
            Assert.InRange(lit / (double)n, 0.002, 0.08);
            Assert.NotNull(SurfaceTextures.BuildGlow(field, 64));
        }

        [Fact]
        public void Archipelagos_AreMostlySea()
        {
            var (body, ksp) = StyledBodies.ByStyle[SurfaceStyle.Archipelago];
            SurfaceSpec spec = SurfaceGenerator.Generate(body, ksp)!;
            Assert.True(spec.HasOcean);
            var field = new TerrainField(spec);
            int under = 0;
            const int n = 20_000;
            for (int i = 0; i < n; i++)
            {
                SurfaceGenerator.FibonacciDirection(i, n, out double x, out double y, out double z);
                if (field.Height(x, y, z) < 0) under++;
            }
            Assert.InRange(under / (double)n, 0.82, 0.95);
        }

        [Fact]
        public void StyleRules_FollowKindAndTemperature()
        {
            for (double roll = 0; roll < 1; roll += 0.01)
            {
                Assert.Equal(SurfaceStyle.Classic, SurfaceGenerator.PickStyle(BodyKind.Lava, 1500, false, false, roll));
                Assert.NotEqual(SurfaceStyle.Archipelago, SurfaceGenerator.PickStyle(BodyKind.Ocean, 290, true, false, roll));
                Assert.NotEqual(SurfaceStyle.Nitrogen, SurfaceGenerator.PickStyle(BodyKind.Ice, 120, false, false, roll));
                Assert.DoesNotContain(SurfaceGenerator.PickStyle(BodyKind.Rocky, 300, true, false, roll), new[] { SurfaceStyle.Sulfur, SurfaceStyle.Nitrogen });
            }
        }

        private static double[] Mean(TerrainField f)
        {
            var m = new double[3];
            const int n = 2_000;
            for (int i = 0; i < n; i++)
            {
                SurfaceGenerator.FibonacciDirection(i, n, out double x, out double y, out double z);
                SurfaceSample s = f.Sample(x, y, z);
                m[0] += s.R / n;
                m[1] += s.G / n;
                m[2] += s.B / n;
            }
            return m;
        }

        private static SurfaceSpec With(SurfaceSpec s, int version, SurfaceStyle style, SurfaceFeatures? features = null) =>
            new SurfaceSpec(version, s.Kind, s.Seed, s.RadiusM, s.ContinentFrequency, s.ContinentOctaves, s.ContinentGain, s.ContinentAmplitudeM,
                s.MountainFrequency, s.MountainOctaves, s.MountainAmplitudeM, s.MountainThreshold, s.CraterFrequency, s.CraterScales,
                s.CraterPresence, s.CraterDepthScale, s.SeaLevelOffsetM, s.HasOcean, s.PolarCapStart, s.LowColor, s.MidColor, s.HighColor,
                s.AccentColor, s.PolarColor, s.SeabedColor, s.AccentAmount, s.MinHeightM, s.MaxHeightM, s.BandLowM, s.BandHighM,
                s.BiomeMask, style, features ?? s.Features);
    }
}
