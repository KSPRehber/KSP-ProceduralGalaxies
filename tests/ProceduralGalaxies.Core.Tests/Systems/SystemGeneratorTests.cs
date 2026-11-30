using System.Collections.Generic;
using System.Linq;
using ProceduralGalaxies.Core.Astro;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Systems;
using ProceduralGalaxies.GoldenCheck;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Systems
{
    public class SystemGeneratorTests
    {
        private static readonly SectorGenerator Sectors = new SectorGenerator(0xC0FFEE, GalaxyParameters.Default);
        private static readonly SystemGenerator Systems = new SystemGenerator(GalaxyParameters.Default);

        private static List<StarSystemData> Sample(int n) =>
            Enumerable.Range(0, n).Select(i => Systems.Generate(Sectors.GenerateStar(new SectorCoord(420, 0, 0), i))).ToList();

        [Fact]
        public void SameStar_SameSystem()
        {
            var star = Sectors.GenerateStar(new SectorCoord(420, 0, 0), 25);
            var a = Systems.Generate(star);
            var b = new SystemGenerator(GalaxyParameters.Default).Generate(star);
            Assert.Equal(SystemDigest.Of(a), SystemDigest.Of(b));
        }

        [Fact]
        public void PlanetIds_AreChildrenOfTheStar()
        {
            foreach (var sys in Sample(50))
                for (int i = 0; i < sys.Planets.Count; i++)
                {
                    Assert.Equal(sys.Star.Id.Child(i), sys.Planets[i].Id);
                    for (int j = 0; j < sys.Planets[i].Moons.Count; j++)
                        Assert.Equal(sys.Planets[i].Id.Child(j), sys.Planets[i].Moons[j].Id);
                }
        }

        [Fact]
        public void Planets_AreOrderedAndHillStable()
        {
            foreach (var sys in Sample(300))
            {
                double hostSolar = sys.Primary.MassSolar + (sys.Companion?.Layout == CompanionLayout.Contact ? sys.Companion.Physics.MassSolar : 0);
                double hostKg = hostSolar * Units.SolarMass;
                for (int i = 1; i < sys.Planets.Count; i++)
                {
                    var inner = sys.Planets[i - 1];
                    var outer = sys.Planets[i];
                    double rh = System.Math.Cbrt((inner.MassKg + outer.MassKg) / (3 * hostKg)) * (inner.Orbit.SemiMajorAxisM + outer.Orbit.SemiMajorAxisM) / 2;
                    Assert.True(outer.Orbit.PeriapsisM - inner.Orbit.ApoapsisM >= 9.99 * rh, sys.Star.Id + " planets " + (i - 1) + "/" + i);
                }
            }
        }

        [Fact]
        public void Population_LooksPlausible()
        {
            var systems = Sample(1500);
            var planets = systems.SelectMany(s => s.Planets).ToList();
            Assert.True(planets.Count > 1500);
            Assert.Contains(planets, p => p.Kind == BodyKind.GasGiant);
            Assert.Contains(planets, p => p.Kind == BodyKind.IceGiant);
            Assert.Contains(planets, p => p.Kind == BodyKind.Rocky);
            Assert.Contains(planets, p => p.Atmosphere != null && p.HasSolidSurface);
            Assert.Contains(systems, s => s.Companion != null);
            Assert.Contains(systems, s => s.Primary.Kind == StarKind.WhiteDwarf);
            Assert.All(planets, p => Assert.InRange(p.Orbit.Eccentricity, 0, 0.6));
            Assert.All(planets, p => Assert.True(p.EquilibriumTempK > 0 && p.EquilibriumTempK < 5000));
            double withMoons = planets.Count(p => p.Moons.Count > 0) / (double)planets.Count;
            Assert.InRange(withMoons, 0.2, 0.8);
        }

        [Fact]
        public void Habitable_OxygenWorlds_AreRareButExist()
        {
            var planets = Sample(3000).SelectMany(s => s.Planets).ToList();
            int oxygen = planets.Count(p => p.Atmosphere?.HasOxygen == true);
            Assert.InRange(oxygen, 1, planets.Count / 50);
            Assert.All(planets.Where(p => p.Atmosphere?.HasOxygen == true), p => Assert.Equal(BodyKind.Ocean, p.Kind));
        }
    }
}
