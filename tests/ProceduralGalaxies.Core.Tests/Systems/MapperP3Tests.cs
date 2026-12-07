using System;
using System.Collections.Generic;
using System.Linq;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Systems;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Systems
{
    /// <summary>P3 step 2: per-archetype pool limits, moon drop order, validation, temperature offsets, looks.</summary>
    public class MapperP3Tests
    {
        /// <summary>Systems from a few seeds and sectors, generated once.</summary>
        private static readonly Lazy<List<StarSystemData>> Systems = new Lazy<List<StarSystemData>>(() =>
        {
            var list = new List<StarSystemData>();
            var gen = new SystemGenerator(GalaxyParameters.Default);
            foreach (ulong seed in new[] { 0x92678FBC1719A9CBUL, 0xDEADBEEFUL })
                foreach (var sector in new[] { new SectorCoord(420, 0, 0), new SectorCoord(100, -50, 3) })
                {
                    var stars = new SectorGenerator(seed, GalaxyParameters.Default);
                    int n = Math.Min(150, stars.StarCount(sector));
                    for (int i = 0; i < n; i++) list.Add(gen.Generate(stars.GenerateStar(sector, i)));
                }
            return list;
        });

        [Fact]
        public void MappedSystems_PassTheValidator()
        {
            var mapper = new KspMapper(ScaleProfile.Stock, PoolLimits.Default);
            foreach (StarSystemData sys in Systems.Value)
            {
                MaterializeSpec spec = mapper.Map(sys);
                Assert.DoesNotContain(spec.Issues, i => i.Severity == IssueSeverity.Invalid);
                Assert.All(spec.Bodies.Where(b => b.HasSolidSurface && b.Role != KspBodyRole.Star), b => Assert.NotNull(b.Appearance?.Surface));
            }
        }

        [Fact]
        public void TightPool_KeepsEachArchetypeWithinItsSlots()
        {
            var pool = new PoolLimits(maxGiantPlanets: 1, maxSolidPlanets: 2, maxOceanPlanets: 0, maxMoons: 3, maxCompanions: 0);
            var mapper = new KspMapper(ScaleProfile.Stock, pool);
            foreach (StarSystemData sys in Systems.Value)
            {
                MaterializeSpec spec = mapper.Map(sys);
                Assert.Empty(KspValidator.Check(spec.Bodies, pool));
                Assert.True(spec.Bodies.Count(b => b.Role == KspBodyRole.Planet && !b.HasSolidSurface) <= 1);
                Assert.True(spec.Bodies.Count(b => b.Role == KspBodyRole.Planet && b.HasSolidSurface) <= 2);
                Assert.True(spec.Bodies.Count(b => b.Role == KspBodyRole.Moon) <= 3);
                Assert.DoesNotContain(spec.Bodies, b => b.Role == KspBodyRole.CompanionStar);
                Assert.DoesNotContain(spec.Bodies, b => b.Appearance?.Surface?.HasOcean == true);
            }
        }

        [Fact]
        public void FullMoonPool_DropsTheSmallestMoons()
        {
            var roomy = new KspMapper(ScaleProfile.Stock, new PoolLimits(maxMoons: 1000));
            var tight = new KspMapper(ScaleProfile.Stock, new PoolLimits(maxMoons: 3));
            int checkedSystems = 0;
            foreach (StarSystemData sys in Systems.Value)
            {
                var all = roomy.Map(sys).Bodies.Where(b => b.Role == KspBodyRole.Moon).ToList();
                if (all.Count <= 3) continue;
                var kept = tight.Map(sys).Bodies.Where(b => b.Role == KspBodyRole.Moon).ToList();
                Assert.Equal(3, kept.Count);
                double smallestKept = kept.Min(m => m.RadiusM);
                Assert.All(all.Where(m => !kept.Any(k => k.Id.Equals(m.Id))), dropped => Assert.True(dropped.RadiusM <= smallestKept));
                checkedSystems++;
            }
            Assert.True(checkedSystems > 3, "too few systems with more than 3 moons: " + checkedSystems);
        }

        [Fact]
        public void OceanWorld_WithoutAnOceanSlot_KeepsItsPlanetButLosesItsSea()
        {
            var mapper = new KspMapper(ScaleProfile.Stock, new PoolLimits(maxOceanPlanets: 0));
            var withSlots = new KspMapper(ScaleProfile.Stock, PoolLimits.Default);
            int found = 0;
            foreach (StarSystemData sys in Systems.Value)
            {
                foreach (BodyData p in sys.Planets.Where(p => p.Kind == BodyKind.Ocean))
                {
                    KspBodySpec? normal = withSlots.Map(sys).Bodies.FirstOrDefault(b => b.Id.Equals(p.Id));
                    if (normal == null) continue;
                    MaterializeSpec spec = mapper.Map(sys);
                    KspBodySpec dry = spec.Bodies.Single(b => b.Id.Equals(p.Id));
                    Assert.True(normal.Appearance!.Surface!.HasOcean);
                    Assert.False(dry.Appearance!.Surface!.HasOcean);
                    Assert.Contains(spec.Issues, i => i.Id.Equals(p.Id) && i.Message.Contains("without its ocean"));
                    found++;
                }
                if (found >= 2) return;
            }
            Assert.True(found > 0, "no mapped ocean world in the sample");
        }

        [Fact]
        public void TemperatureOffsets_KeepTheMeanAndStayAboveHalfTheBase()
        {
            foreach (var (t0, p, tilt, e) in new[] { (288.0, 101.325, 0.4, 0.02), (210.0, 0.7, 0.44, 0.09), (737.0, 9000.0, 0.05, 0.0), (94.0, 147.0, 0.47, 0.03), (60.0, 0.1, 1.2, 0.3) })
            {
                KspTemperatureOffsets o = TemperatureOffsets.For(t0, p, 86_400, false, tilt, e, 50_000);
                double mean = 0, weight = 0, coldest = double.MaxValue;
                for (int d = -90; d <= 90; d += 5)
                {
                    double w = DetMath.Cos(d * DetMath.Pi / 180);
                    double bias = Eval(o.LatitudeBias, d), day = Eval(o.LatitudeSunMult, d);
                    mean += w * (bias + 0.5 * day);
                    weight += w;
                    coldest = Math.Min(coldest, bias - Math.Abs(Eval(o.AxialSunMult, d)) + Math.Min(0, o.EccentricityBias.Min(k => k.Value)));
                }
                Assert.InRange(mean / weight, -1.5, 1.5);
                Assert.True(t0 + coldest >= 0.5 * t0 - 1, "air too cold at " + t0 + " K, " + p + " kPa: " + (t0 + coldest));
                Assert.Equal(1, o.AltitudeSunMult[0].Value);
                Assert.Equal(0, o.AltitudeSunMult[o.AltitudeSunMult.Count - 1].Value);
            }
        }

        [Fact]
        public void EarthTwin_GetsKerbinsSkyAndGlowShell()
        {
            var starRecord = new StarRecord(new Vbid(1, new SectorCoord(420, 0, 0), 0), 0, 0, 0, 1_000_000, SpectralClass.G, 7);
            var sun = new StarPhysics(StarKind.MainSequence, 1, 1, 1, 5772);
            var earth = new BodyData(starRecord.Id.Child(0), "Earth twin", null, BodyKind.Ocean, Astro.Units.EarthMass, Astro.Units.EarthRadius,
                0.3, 255, Astro.Units.Day, 0.41, false, new OrbitData(Astro.Units.AU, 0.0167, 0, 0, 0, 0),
                new AtmosphereData(101.325, 288, 0.029, 1.4, 8500, true), null, Array.Empty<BodyData>());
            var sys = new StarSystemData(starRecord, null, 4.6, 0, sun, null, new[] { earth }, Array.Empty<BeltData>(),
                2.7 * Astro.Units.AU, 0.95 * Astro.Units.AU, 1.68 * Astro.Units.AU);
            KspBodySpec spec = new KspMapper(ScaleProfile.Stock, PoolLimits.Default).Map(sys).Bodies.Single(b => b.Role == KspBodyRole.Planet);
            AtmosphereLook sky = spec.Appearance!.Atmosphere!;
            Assert.InRange(sky.WaveLengthR, 0.63, 0.67);  // Kerbin's AFG default (0.65, 0.57, 0.475)
            Assert.InRange(sky.WaveLengthG, 0.56, 0.58);
            Assert.InRange(sky.WaveLengthB, 0.47, 0.49);
            Assert.InRange(sky.ScaleToApply, 1.02, 1.03);  // Kerbin 1.025
            Assert.True(spec.Appearance.Surface!.HasOcean);
            Assert.True(spec.InverseRotThresholdAltitudeM > spec.Appearance.Surface.MaxHeightM);
            Assert.True(spec.SpaceAltitudeThresholdM > spec.Appearance.Surface.MaxHeightM);
        }

        /// <summary>Piecewise-linear reading of a key list (the keys' tangents follow the segments).</summary>
        private static double Eval(IReadOnlyList<CurveKey> keys, double t)
        {
            if (t <= keys[0].Time) return keys[0].Value;
            for (int i = 1; i < keys.Count; i++)
                if (t <= keys[i].Time)
                    return keys[i - 1].Value + (keys[i].Value - keys[i - 1].Value) * (t - keys[i - 1].Time) / (keys[i].Time - keys[i - 1].Time);
            return keys[keys.Count - 1].Value;
        }
    }
}
