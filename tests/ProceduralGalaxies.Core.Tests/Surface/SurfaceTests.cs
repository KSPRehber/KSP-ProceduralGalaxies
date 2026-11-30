using System;
using System.Collections.Generic;
using System.Linq;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Noise;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Systems;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Surface
{
    /// <summary>Generated solid bodies, a few of each kind, found by walking one populated sector of the "Kerbal" seed.</summary>
    internal static class SurfaceBodies
    {
        private static readonly Lazy<List<(BodyData Body, KspBodySpec Ksp)>> Cache = new Lazy<List<(BodyData, KspBodySpec)>>(Find);

        public static readonly BodyKind[] SolidKinds =
            { BodyKind.Rocky, BodyKind.Lava, BodyKind.Ocean, BodyKind.Ice, BodyKind.Moon, BodyKind.IcyMoon };

        public static IReadOnlyList<(BodyData Body, KspBodySpec Ksp)> All => Cache.Value;

        public static IEnumerable<object[]> Kinds() => SolidKinds.Select(k => new object[] { k });

        private static List<(BodyData, KspBodySpec)> Find()
        {
            const int perKind = 5;
            var stars = new SectorGenerator(0x92678FBC1719A9CBUL, GalaxyParameters.Default);
            var systems = new SystemGenerator(GalaxyParameters.Default);
            var mapper = new KspMapper(ScaleProfile.Stock, PoolLimits.Default);
            var found = new List<(BodyData, KspBodySpec)>();
            var count = SolidKinds.ToDictionary(k => k, _ => 0);
            var sector = new SectorCoord(420, 0, 0);
            int n = stars.Generate(sector).Count;
            for (int i = 0; i < n && count.Values.Any(c => c < perKind); i++)
            {
                StarSystemData sys = systems.Generate(stars.GenerateStar(sector, i));
                var byId = new Dictionary<string, BodyData>();
                foreach (BodyData p in sys.Planets)
                {
                    byId[p.Id.ToString()] = p;
                    foreach (BodyData m in p.Moons) byId[m.Id.ToString()] = m;
                }
                foreach (KspBodySpec k in mapper.Map(sys).Bodies)
                    if (byId.TryGetValue(k.Id.ToString(), out BodyData? b) && b.HasSolidSurface && count[b.Kind] < perKind)
                    {
                        count[b.Kind]++;
                        found.Add((b, k));
                    }
            }
            return found;
        }
    }

    public class NoiseTests
    {
        [Fact]
        public void GradientNoise_IsBoundedRepeatableAndSeeded()
        {
            var a = new GradientNoise3(1);
            var a2 = new GradientNoise3(1);
            var b = new GradientNoise3(2);
            var rnd = new Random(7);
            int differ = 0;
            for (int i = 0; i < 100_000; i++)
            {
                double x = rnd.NextDouble() * 200 - 100, y = rnd.NextDouble() * 200 - 100, z = rnd.NextDouble() * 200 - 100;
                double n = a.Sample(x, y, z);
                Assert.InRange(n, -1, 1);
                Assert.Equal(n, a2.Sample(x, y, z));
                if (n != b.Sample(x, y, z)) differ++;
            }
            Assert.True(differ > 99_000);
            Assert.Equal(0, a.Sample(3, -7, 12));          // zero on every lattice point
        }

        [Fact]
        public void GradientNoise_IsContinuous()
        {
            var n = new GradientNoise3(42);
            var rnd = new Random(3);
            for (int i = 0; i < 20_000; i++)
            {
                double x = rnd.NextDouble() * 50, y = rnd.NextDouble() * 50, z = rnd.NextDouble() * 50;
                Assert.True(Math.Abs(n.Sample(x, y, z) - n.Sample(x + 1e-7, y, z)) < 1e-5);
            }
        }

        [Fact]
        public void FractalSums_StayInRange()
        {
            var n = new GradientNoise3(9);
            var rnd = new Random(5);
            for (int i = 0; i < 20_000; i++)
            {
                double x = rnd.NextDouble() * 10, y = rnd.NextDouble() * 10, z = rnd.NextDouble() * 10;
                Assert.InRange(n.Fbm(x, y, z, 8, 2, 0.5), -1, 1);
                Assert.InRange(n.Ridged(x, y, z, 6, 2, 0.5), 0, 1);
            }
        }

        [Fact]
        public void CraterProfile_HasFloorRimAndEnds()
        {
            Assert.Equal(-CraterField.FloorDepth, CraterField.Profile(0), 9);
            Assert.Equal(0, CraterField.Profile(1 + CraterField.RimWidth), 9);
            Assert.Equal(0, CraterField.Profile(2));
            double rim = Enumerable.Range(0, 200).Select(i => CraterField.Profile(1 + i * 0.002)).Max();
            Assert.InRange(rim, 0.05, CraterField.RimHeight);
        }

        [Fact]
        public void CraterField_StaysInBoundsAndRejectsOversizedCraters()
        {
            var f = new CraterField(11, 6, 0.9, 0.08, 0.37, 0.1);
            var rnd = new Random(2);
            for (int i = 0; i < 50_000; i++)
            {
                UnitVector(rnd, out double x, out double y, out double z);
                double h = f.Evaluate(x, y, z, out double bowl);
                Assert.InRange(h, -CraterField.FloorDepth * f.MaxDepth, CraterField.RimHeight * f.MaxDepth);
                Assert.InRange(bowl, 0, 1);
            }
            Assert.Throws<ArgumentOutOfRangeException>(() => new CraterField(1, 6, 0.5, 0.1, 0.4, 0.1));
        }

        internal static void UnitVector(Random rnd, out double x, out double y, out double z)
        {
            double l;
            do
            {
                x = rnd.NextDouble() * 2 - 1;
                y = rnd.NextDouble() * 2 - 1;
                z = rnd.NextDouble() * 2 - 1;
                l = Math.Sqrt(x * x + y * y + z * z);
            } while (l < 1e-3 || l > 1);
            x /= l;
            y /= l;
            z /= l;
        }
    }

    public class SurfaceTests
    {
        [Fact]
        public void EveryKindIsFound()
        {
            foreach (BodyKind k in SurfaceBodies.SolidKinds)
                Assert.Contains(SurfaceBodies.All, b => b.Body.Kind == k);
        }

        [Theory]
        [MemberData(nameof(SurfaceBodies.Kinds), MemberType = typeof(SurfaceBodies))]
        public void Heights_StayInBoundsAndClampRarely(BodyKind kind)
        {
            var rnd = new Random((int)kind + 1);
            foreach (var (body, ksp) in SurfaceBodies.All.Where(b => b.Body.Kind == kind))
            {
                SurfaceSpec spec = SurfaceGenerator.Generate(body, ksp)!;
                var field = new TerrainField(spec);
                int atBound = 0;
                const int n = 40_000;
                for (int i = 0; i < n; i++)
                {
                    NoiseTests.UnitVector(rnd, out double x, out double y, out double z);
                    double h = field.Height(x, y, z);
                    Assert.InRange(h, spec.MinHeightM, spec.MaxHeightM);
                    if (h == spec.MinHeightM || h == spec.MaxHeightM) atBound++;
                }
                Assert.True(atBound < n / 200, body.Id + ": " + atBound + " samples clamped");
                Assert.True(spec.MinHeightM < spec.BandLowM + 1e-9 && spec.BandLowM < spec.BandHighM && spec.BandHighM <= spec.MaxHeightM,
                    body.Id + ": bands " + spec.BandLowM + ".." + spec.BandHighM + " outside " + spec.MinHeightM + ".." + spec.MaxHeightM);
            }
        }

        [Theory]
        [MemberData(nameof(SurfaceBodies.Kinds), MemberType = typeof(SurfaceBodies))]
        public void Samples_AreConsistentAndValid(BodyKind kind)
        {
            var rnd = new Random((int)kind + 100);
            foreach (var (body, ksp) in SurfaceBodies.All.Where(b => b.Body.Kind == kind))
            {
                var field = new TerrainField(SurfaceGenerator.Generate(body, ksp)!);
                Assert.NotEmpty(field.Biomes);
                Assert.All(field.Biomes, name => Assert.Matches("^[A-Z][a-z]+( [A-Z][a-z]+)*$", name));
                Assert.Equal(field.Biomes.Count, field.Biomes.Distinct().Count());
                for (int i = 0; i < 5_000; i++)
                {
                    NoiseTests.UnitVector(rnd, out double x, out double y, out double z);
                    SurfaceSample s = field.Sample(x, y, z);
                    Assert.Equal(field.Height(x, y, z), s.Height);
                    Assert.InRange(s.Biome, 0, field.Biomes.Count - 1);
                    Assert.InRange(s.R, 0f, 1f);
                    Assert.InRange(s.G, 0f, 1f);
                    Assert.InRange(s.B, 0f, 1f);
                    Assert.InRange(s.A, 0f, 1f);
                    // Continuity: a step of ~0.1 mm on a 100 km body moves the ground by far less than a metre.
                    Assert.True(Math.Abs(field.Height(x, y, z) - field.Height(x + 1e-9, y, z)) < 1, body.Id + " jumps");
                }
            }
        }

        [Fact]
        public void Generation_IsRepeatable()
        {
            foreach (var (body, ksp) in SurfaceBodies.All)
            {
                SurfaceSpec a = SurfaceGenerator.Generate(body, ksp)!, b = SurfaceGenerator.Generate(body, ksp)!;
                Assert.Equal(a.Seed, b.Seed);
                Assert.Equal(a.SeaLevelOffsetM, b.SeaLevelOffsetM);
                Assert.Equal(a.MaxHeightM, b.MaxHeightM);
                Assert.Equal(a.LowColor, b.LowColor);
                var fa = new TerrainField(a);
                var fb = new TerrainField(b);
                for (int i = 0; i < 64; i++)
                {
                    SurfaceGenerator.FibonacciDirection(i, 64, out double x, out double y, out double z);
                    Assert.Equal(fa.Height(x, y, z), fb.Height(x, y, z));
                }
            }
        }

        [Fact]
        public void Oceans_CoverAboutTheDrawnShare_AndDryBodiesSitAboveSeaLevel()
        {
            foreach (var (body, ksp) in SurfaceBodies.All)
            {
                SurfaceSpec spec = SurfaceGenerator.Generate(body, ksp)!;
                var field = new TerrainField(spec);
                double below = SurfaceGenerator.SampleHeights(field).Count(h => h < 0) / (double)SurfaceGenerator.SampleCount;
                Assert.Equal(body.Kind == BodyKind.Ocean, spec.HasOcean);
                if (spec.HasOcean) Assert.InRange(below, 0.44, 0.81);
                else Assert.InRange(below, 0, 0.03);
                Assert.Equal(spec.HasOcean, field.Biomes.Contains("Water"));
            }
        }

        [Fact]
        public void Terrain_FitsUnderTheAtmosphere()
        {
            foreach (var (body, ksp) in SurfaceBodies.All.Where(b => b.Ksp.Atmosphere != null))
            {
                SurfaceSpec spec = SurfaceGenerator.Generate(body, ksp)!;
                Assert.True(spec.MaxHeightM <= 0.6 * ksp.Atmosphere!.DepthM + 1e-6,
                    body.Id + ": peaks " + spec.MaxHeightM + " m under a " + ksp.Atmosphere.DepthM + " m atmosphere");
            }
        }

        [Fact]
        public void GeneratedSpecs_AreValid_AndBrokenOnesAreCaught()
        {
            foreach (var (body, ksp) in SurfaceBodies.All)
                Assert.True(SurfaceGenerator.Generate(body, ksp)!.IsValid(out string reason), body.Id + ": " + reason);
            var (b0, k0) = SurfaceBodies.All[0];
            SurfaceSpec g = SurfaceGenerator.Generate(b0, k0)!;
            var broken = new SurfaceSpec(g.Version, g.Kind, g.Seed, g.RadiusM, double.NaN, g.ContinentOctaves, g.ContinentGain,
                g.ContinentAmplitudeM, g.MountainFrequency, g.MountainOctaves, g.MountainAmplitudeM, g.MountainThreshold, g.CraterFrequency,
                g.CraterScales, g.CraterPresence, g.CraterDepthScale, g.SeaLevelOffsetM, g.HasOcean, g.PolarCapStart, g.LowColor, g.MidColor,
                g.HighColor, g.AccentColor, g.PolarColor, g.SeabedColor, g.AccentAmount, g.MinHeightM, g.MaxHeightM, g.BandLowM, g.BandHighM);
            Assert.False(broken.IsValid(out string why));
            Assert.Equal("continents", why);
        }

        [Fact]
        public void Giants_HaveNoSurface()
        {
            var stars = new SectorGenerator(0x92678FBC1719A9CBUL, GalaxyParameters.Default);
            var systems = new SystemGenerator(GalaxyParameters.Default);
            var mapper = new KspMapper(ScaleProfile.Stock, PoolLimits.Default);
            var sector = new SectorCoord(420, 0, 0);
            for (int i = 0; i < 200; i++)
            {
                StarSystemData sys = systems.Generate(stars.GenerateStar(sector, i));
                MaterializeSpec spec = mapper.Map(sys);
                foreach (BodyData giant in sys.Planets.Where(p => p.IsGiant))
                {
                    KspBodySpec? k = spec.Bodies.FirstOrDefault(b => b.Id.Equals(giant.Id));
                    if (k != null)
                    {
                        Assert.Null(SurfaceGenerator.Generate(giant, k));
                        return;
                    }
                }
            }
            Assert.Fail("no mapped giant found");
        }

        [Fact]
        public void FibonacciDirections_AreUnitVectors()
        {
            for (int i = 0; i < SurfaceGenerator.SampleCount; i += 7)
            {
                SurfaceGenerator.FibonacciDirection(i, SurfaceGenerator.SampleCount, out double x, out double y, out double z);
                Assert.Equal(1, x * x + y * y + z * z, 12);
            }
        }
    }
}
