using System;
using System.Linq;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Systems;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Surface
{
    public class ScatterSkyTests
    {
        [Fact]
        public void BodiesWithAir_GetASkyThatTopsOutAtTheirAtmosphere_InTheirSkyColour()
        {
            var stars = new SectorGenerator(0x92678FBC1719A9CBUL, GalaxyParameters.Default);
            var systems = new SystemGenerator(GalaxyParameters.Default);
            var mapper = new KspMapper(ScaleProfile.Stock, PoolLimits.Default);
            var sector = new SectorCoord(420, 0, 0);
            int skies = 0;
            for (int i = 0; i < 80; i++)
                foreach (KspBodySpec b in mapper.Map(systems.Generate(stars.GenerateStar(sector, i))).Bodies)
                {
                    ScatterSky? s = ScatterSky.For(b);
                    Assert.Equal(b.Atmosphere != null && b.Appearance?.Atmosphere != null, s != null);
                    if (s == null) continue;
                    skies++;
                    double top = ScatterSky.TopShare * b.Atmosphere!.DepthM / 1000;
                    Assert.InRange(s.TopKm, top * 0.999, top * 1.001);
                    Assert.True(s.RayleighHeightKm > 0 && s.MieHeightKm > 0 && s.MieHeightKm <= s.RayleighHeightKm);
                    Assert.All(s.RayleighPerKm.Concat(s.MiePerKm), v => Assert.True(v > 0 && v < 1 && !double.IsNaN(v)));
                    // The strongest scattering channel is the sky colour's brightest.
                    SurfaceColor sky = b.Appearance!.Atmosphere!.SkyColor;
                    double[] c = { sky.R, sky.G, sky.B };
                    Assert.Equal(Array.IndexOf(c, c.Max()), Array.IndexOf(s.RayleighPerKm, s.RayleighPerKm.Max()));
                }
            Assert.True(skies > 20, skies + " skies");
        }
    }
}
