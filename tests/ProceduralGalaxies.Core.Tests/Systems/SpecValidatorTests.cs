using System;
using System.Collections.Generic;
using System.Linq;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Systems;
using ProceduralGalaxies.GoldenCheck;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Systems
{
    public class SpecValidatorTests
    {
        [Fact]
        public void MappedSystems_FromAcrossTheDisc_HaveNoViolations()
        {
            var r = Validate.Run(new ulong[] { 0, 0xDEADBEEF }, 600, ScaleProfile.Stock, PoolLimits.Default);
            Assert.Equal(1200, r.Systems);
            Assert.True(r.SystemsWithViolations == 0, string.Join("\n", r.Examples));
            // The mapper keeps every planet; moons are dropped only when they cannot hold a sphere of influence.
            Assert.Equal(r.Planets, r.PlanetsKept);
            Assert.True(r.MoonsKept > 0.8 * r.Moons);
        }

        [Fact]
        public void OrbitingCompanion_IsKeptOnlyWhenItsSoiClearsThePrimaryAndPlanets()
        {
            var systems = new SystemGenerator(Generation.GalaxyParameters.Default);
            var mapper = new KspMapper(ScaleProfile.Stock, PoolLimits.Default);
            int kept = 0, dropped = 0;
            foreach (var star in Validate.SampleStars(1, 3000))
            {
                var sys = systems.Generate(star);
                if (sys.Companion?.Layout != CompanionLayout.Orbiting) continue;
                var spec = mapper.Map(sys);
                var comp = spec.Bodies.FirstOrDefault(b => b.Role == KspBodyRole.CompanionStar);
                if (comp == null) { dropped++; continue; }
                kept++;
                double edge = spec.Bodies.Where(b => b.Role == KspBodyRole.Planet).Select(b => b.Orbit!.ApoapsisM + b.SphereOfInfluenceM).DefaultIfEmpty(0).Max();
                Assert.True(comp.Orbit!.PeriapsisM - comp.SphereOfInfluenceM >= edge);
                Assert.Empty(SpecValidator.Check(spec, PoolLimits.Default));
            }
            Assert.True(kept > 0 && dropped > 0, "kept " + kept + ", dropped " + dropped);
        }

        [Fact]
        public void DetectsBrokenSpecs()
        {
            var star = new Vbid(1, new SectorCoord(0, 0, 0), 0);
            KspBodySpec Star() => new KspBodySpec(star, null, KspBodyRole.Star, "S", null, false, 2e8, 1e20, 432000, false, 0, null, 4e12,
                double.PositiveInfinity, null, new double[] { 0, 1e7, 2e7, 3e7, 4e7, 5e7, 6e7, 7e7 }, 1e8, 0, 1e9, new KspStarSpec(5000, 1e24, 1360, StarKind.MainSequence));
            KspBodySpec Planet(int i, double a, double soi, double[]? warp = null) => new KspBodySpec(star.Child(i), star, KspBodyRole.Planet, "P" + i, BodyKind.Rocky, true,
                600_000, 3.5e12, 21600, false, 0, new KspOrbitSpec(a, 0, 0, 0, 0, 0, 1e7), soi, soi, null,
                warp ?? new double[] { 0, 30000, 45000, 60000, 90000, 120000, 180000, 240000 }, 30000, 0, 250000, null);

            var ok = new MaterializeSpec(null!, ScaleProfile.Stock, new[] { Star(), Planet(0, 1e10, 8e7), Planet(1, 2e10, 9e7) }, Array.Empty<MaterializeIssue>(), false);
            Assert.Empty(SpecValidator.Check(ok, PoolLimits.Default));

            var overlap = new MaterializeSpec(null!, ScaleProfile.Stock, new[] { Star(), Planet(0, 1e10, 6e9), Planet(1, 2e10, 6e9) }, Array.Empty<MaterializeIssue>(), false);
            Assert.Contains(SpecValidator.Check(overlap, PoolLimits.Default), v => v.Rule == "soi-overlap");

            var badWarp = new MaterializeSpec(null!, ScaleProfile.Stock, new[] { Star(), Planet(0, 1e10, 8e7, new double[] { 0, 5e4, 4e4, 6e4, 7e4, 8e4, 9e4, 1e5 }) }, Array.Empty<MaterializeIssue>(), false);
            Assert.Contains(SpecValidator.Check(badWarp, PoolLimits.Default), v => v.Rule == "warp");

            var outside = new MaterializeSpec(null!, ScaleProfile.Stock, new[] { Star(), Planet(0, 3.9e12, 8e7) }, Array.Empty<MaterializeIssue>(), false);
            Assert.Contains(SpecValidator.Check(outside, PoolLimits.Default), v => v.Rule == "soi-nesting");

            var orphan = new MaterializeSpec(null!, ScaleProfile.Stock, new[] { Star(), new KspBodySpec(star.Child(0).Child(0), star.Child(0), KspBodyRole.Moon, "M", BodyKind.Moon, true,
                200_000, 1e11, 21600, false, 0, new KspOrbitSpec(1e7, 0, 0, 0, 0, 0, 1e5), 2e6, 2e6, null, new double[] { 0, 10000, 15000, 20000, 30000, 40000, 60000, 80000 }, 10000, 0, 60000, null) },
                Array.Empty<MaterializeIssue>(), false);
            Assert.Contains(SpecValidator.Check(orphan, PoolLimits.Default), v => v.Rule == "parent-order");
        }
    }
}
