using System;
using System.Collections.Generic;
using System.Linq;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.SmallBodies;
using ProceduralGalaxies.Core.Systems;
using ProceduralGalaxies.GoldenCheck;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Systems
{
    public class SmallBodyGeneratorTests
    {
        private static readonly SectorGenerator Sectors = new SectorGenerator(0xC0FFEE, GalaxyParameters.Default);
        private static readonly SystemGenerator Systems = new SystemGenerator(GalaxyParameters.Default);
        private static readonly SmallBodyGenerator Small = new SmallBodyGenerator();

        private static readonly Lazy<List<StarSystemData>> SampleSystems = new Lazy<List<StarSystemData>>(() =>
            Enumerable.Range(0, 150).Select(i => Systems.Generate(Sectors.GenerateStar(new SectorCoord(420, 0, 0), i)))
                .Concat(Enumerable.Range(0, 150).Select(i => Systems.Generate(Sectors.GenerateStar(new SectorCoord(100, -50, 3), i))))
                .ToList());

        private static List<StarSystemData> Sample => SampleSystems.Value;

        [Fact]
        public void SameSystem_SameCatalogAndSpawns()
        {
            foreach (var sys in Sample.Take(40))
            {
                Assert.Equal(SystemDigest.Of(Small.Catalog(sys)), SystemDigest.Of(new SmallBodyGenerator().Catalog(sys)));
                for (int i = 0; i < 5; i++)
                {
                    Assert.Equal(SystemDigest.Of(Small.SpaceObject(sys, i, false)), SystemDigest.Of(Small.SpaceObject(sys, i, false)));
                    Assert.Equal(SystemDigest.Of(Small.SpaceObject(sys, i, true)), SystemDigest.Of(Small.SpaceObject(sys, i, true)));
                }
            }
        }

        [Fact]
        public void Catalog_DoesNotChangeTheSystem()
        {
            var star = Sectors.GenerateStar(new SectorCoord(420, 0, 0), 25);
            ulong before = SystemDigest.Of(Systems.Generate(star));
            Small.Catalog(Systems.Generate(star));
            Assert.Equal(before, SystemDigest.Of(Systems.Generate(star)));
        }

        [Fact]
        public void Sample_HasEveryKindOfSmallBody()
        {
            var cats = Sample.Select(s => Small.Catalog(s)).ToList();
            var asteroids = cats.SelectMany(c => c.Asteroids).ToList();
            var comets = cats.SelectMany(c => c.Comets).ToList();
            foreach (AsteroidGroup g in Enum.GetValues(typeof(AsteroidGroup)))
                Assert.Contains(asteroids, a => a.Group == g);
            Assert.Contains(asteroids, a => a.IsDwarfPlanet);
            Assert.Contains(asteroids, a => !a.IsDwarfPlanet);
            Assert.Contains(comets, c => c.Family == CometFamily.LongPeriod);
            Assert.Contains(comets, c => c.Family == CometFamily.ShortPeriod);
            Assert.Contains(comets, c => c.BecomesActive);
        }

        [Fact]
        public void Asteroids_AreSortedNamedAndUnique()
        {
            foreach (var sys in Sample)
            {
                var cat = Small.Catalog(sys);
                for (int i = 1; i < cat.Asteroids.Count; i++)
                    Assert.True(cat.Asteroids[i - 1].DiameterM >= cat.Asteroids[i].DiameterM);
                for (int i = 0; i < cat.Asteroids.Count; i++)
                {
                    var a = cat.Asteroids[i];
                    if (a.IsDwarfPlanet) Assert.DoesNotContain("(", a.Name);
                    else Assert.StartsWith("(" + (i + 1) + ") ", a.Name);
                    Assert.StartsWith(sys.Star.Id + "#", a.Address);
                }
                var addresses = cat.Asteroids.Select(a => a.Address).Concat(cat.Comets.Select(c => c.Address)).ToList();
                Assert.Equal(addresses.Count, addresses.Distinct().Count());
            }
        }

        [Fact]
        public void BeltAsteroids_StayNearTheirBelt()
        {
            foreach (var sys in Sample)
            {
                foreach (var a in Small.Catalog(sys).Asteroids)
                {
                    Valid(a.Orbit);
                    Assert.True(a.DiameterM > 0 && a.MassKg > 0 && a.Albedo > 0 && a.Albedo < 1 && a.RotationPeriodS > 0);
                    if (a.Group == AsteroidGroup.Trojan) continue;
                    var belt = sys.Belts.Single(b => b.Name == (a.Group == AsteroidGroup.InnerBelt ? BeltData.InnerName : BeltData.OuterName));
                    Assert.InRange(a.Orbit.SemiMajorAxisM, belt.InnerM, belt.OuterM);
                    Assert.True(a.Orbit.PeriapsisM >= 0.85 * belt.InnerM * (1 - 1e-12));
                    Assert.True(a.Orbit.ApoapsisM <= 1.15 * belt.OuterM * (1 + 1e-12));
                    if (a.Group == AsteroidGroup.OuterBelt) Assert.Equal(AsteroidComposition.Icy, a.Composition);
                }
            }
        }

        [Fact]
        public void Trojans_ShareTheGiantsOrbitAboutSixtyDegreesAway()
        {
            int seen = 0;
            foreach (var sys in Sample)
            {
                var giant = sys.Planets.Where(p => p.Kind == BodyKind.GasGiant || p.Kind == BodyKind.IceGiant).OrderByDescending(p => p.MassKg).FirstOrDefault();
                foreach (var a in Small.Catalog(sys).Asteroids.Where(x => x.Group == AsteroidGroup.Trojan))
                {
                    Assert.NotNull(giant);
                    Assert.InRange(a.Orbit.SemiMajorAxisM / giant!.Orbit.SemiMajorAxisM, 0.995, 1.005);
                    double lambdaG = giant.Orbit.AscendingNodeRad + giant.Orbit.ArgPeriapsisRad + giant.Orbit.MeanAnomalyAtEpochRad;
                    double lambdaA = a.Orbit.AscendingNodeRad + a.Orbit.ArgPeriapsisRad + a.Orbit.MeanAnomalyAtEpochRad;
                    double delta = Math.Abs(Angle(lambdaA - lambdaG)) * 180 / Math.PI;
                    Assert.InRange(delta, 10, 110); // 60° ± libration (σ = 12°)
                    seen++;
                }
            }
            Assert.True(seen > 0);
        }

        [Fact]
        public void Comets_HaveBoundOrbitsInsideTheLimits()
        {
            foreach (var sys in Sample)
            {
                bool hasGiant = sys.Planets.Any(p => p.Kind == BodyKind.GasGiant || p.Kind == BodyKind.IceGiant);
                foreach (var c in Small.Catalog(sys).Comets)
                {
                    Valid(c.Orbit);
                    Assert.True(c.Orbit.Eccentricity < 1);
                    Assert.True(c.Orbit.ApoapsisM <= SmallBodyGenerator.MaxCometAphelionM * (1 + 1e-12));
                    Assert.True(c.Orbit.PeriapsisM >= 0.01 * Astro.Units.AU * (1 - 1e-12));
                    Assert.True(c.NucleusDiameterM >= 500 && c.NucleusDiameterM <= 30_000 * (1 + 1e-12));
                    if (c.Family == CometFamily.ShortPeriod) Assert.True(hasGiant);
                }
            }
        }

        [Fact]
        public void SpaceObjects_AreIndexAddressedAndInRange()
        {
            foreach (var sys in Sample.Take(100))
            {
                bool holdsAsteroids = sys.Belts.Count > 0 || sys.Planets.Any(p => p.Kind == BodyKind.GasGiant || p.Kind == BodyKind.IceGiant);
                for (long i = 0; i < 6; i++)
                {
                    var a = Small.SpaceObject(sys, i, comet: false);
                    Assert.Equal(holdsAsteroids, a != null);
                    if (a != null)
                    {
                        Assert.False(a.IsComet);
                        Assert.InRange((int)a.SizeClass, (int)SpaceObjectClass.A, (int)SpaceObjectClass.E);
                        Assert.Equal(sys.Star.Id + "#a" + i, a.Address);
                        Valid(a.Orbit);
                    }
                    var c = Small.SpaceObject(sys, i, comet: true);
                    Assert.NotNull(c);
                    Assert.True(c!.IsComet);
                    Assert.Equal(sys.Star.Id + "#c" + i, c.Address);
                    Valid(c.Orbit);
                }
                // A far index does not need the ones before it and still gives a valid object.
                var far = Small.SpaceObject(sys, long.MaxValue, comet: true);
                Assert.NotNull(far);
                Valid(far!.Orbit);
            }
        }

        [Fact]
        public void SpaceObjects_CoverEverySizeClass()
        {
            var sys = Sample.First(s => s.Belts.Count > 0);
            var asteroidClasses = new HashSet<SpaceObjectClass>();
            var cometClasses = new HashSet<SpaceObjectClass>();
            for (long i = 0; i < 400; i++)
            {
                asteroidClasses.Add(Small.SpaceObject(sys, i, false)!.SizeClass);
                cometClasses.Add(Small.SpaceObject(sys, i, true)!.SizeClass);
            }
            Assert.Equal(5, asteroidClasses.Count);
            Assert.Equal(6, cometClasses.Count);
        }

        [Fact]
        public void NegativeIndex_Throws()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => Small.SpaceObject(Sample[0], -1, false));
        }

        private static void Valid(OrbitData o)
        {
            Assert.True(o.SemiMajorAxisM > 0 && !double.IsNaN(o.SemiMajorAxisM) && !double.IsInfinity(o.SemiMajorAxisM));
            Assert.InRange(o.Eccentricity, 0, 0.9999);
            Assert.InRange(o.InclinationRad, 0, DetMath.Pi);
            Assert.InRange(o.AscendingNodeRad, 0, DetMath.TwoPi);
            Assert.InRange(o.ArgPeriapsisRad, 0, DetMath.TwoPi);
            Assert.InRange(o.MeanAnomalyAtEpochRad, 0, DetMath.TwoPi);
        }

        private static double Angle(double x)
        {
            x %= 2 * Math.PI;
            if (x > Math.PI) x -= 2 * Math.PI;
            if (x < -Math.PI) x += 2 * Math.PI;
            return x;
        }
    }
}
