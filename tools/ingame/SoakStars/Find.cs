using System;
using System.Linq;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Systems;
static class Find
{
    public static void RockyWithAir()
    {
        var gen = new SectorGenerator(0x92678FBC1719A9CBUL, GalaxyParameters.Default);
        var sysGen = new SystemGenerator(GalaxyParameters.Default);
        var mapper = new KspMapper(ScaleProfile.Stock, PoolLimits.Default);
        var sector = new SectorCoord(420, 0, 0);
        for (int i = 0; i < 400; i++)
        {
            var sys = sysGen.Generate(gen.GenerateStar(sector, i));
            var spec = mapper.Map(sys);
            var hit = spec.Bodies.FirstOrDefault(b => b.Role == KspBodyRole.Planet && b.BodyKind == BodyKind.Rocky && b.Atmosphere != null && b.Atmosphere.PressureSeaLevelKPa < 300);
            if (hit != null) { Console.WriteLine($"{sys.Star.Id} {hit.DisplayName} R {hit.RadiusM/1000:F0} km P {hit.Atmosphere!.PressureSeaLevelKPa:F1} kPa depth {hit.Atmosphere.DepthM/1000:F0} km bodies {spec.Bodies.Count}"); return; }
        }
    }
}
