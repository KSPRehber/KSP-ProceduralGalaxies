using System;
using System.Linq;
using ProceduralGalaxies.Core.Astro;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Systems;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Systems
{
    public class KspMapperTests
    {
        private static readonly KspMapper Mapper = new KspMapper(ScaleProfile.Stock, PoolLimits.Default);

        /// <summary>A Sun with an Earth twin and a Moon twin, built by hand.</summary>
        private static StarSystemData SolarTwin()
        {
            var starRecord = new StarRecord(new Vbid(1, new SectorCoord(420, 0, 0), 0), 0, 0, 0, 1_000_000, SpectralClass.G, 7);
            var sun = new StarPhysics(StarKind.MainSequence, 1, 1, 1, 5772);
            var earthId = starRecord.Id.Child(0);
            var moon = new BodyData(earthId.Child(0), "Moon twin", null, BodyKind.Moon, 7.342e22, 1.7374e6, 0.12, 270,
                27.32 * Units.Day, 0.03, true, new OrbitData(3.844e8, 0.0549, 0.09, 0, 0, 0), null, null, Array.Empty<BodyData>());
            var earth = new BodyData(earthId, "Earth twin", null, BodyKind.Ocean, Units.EarthMass, Units.EarthRadius, 0.3, 255,
                Units.Day, 0.41, false, new OrbitData(Units.AU, 0.0167, 0, 0, 0, 0),
                new AtmosphereData(101.325, 288, 0.029, 1.4, 8500, true), null, new[] { moon });
            return new StarSystemData(starRecord, null, 4.6, 0, sun, null, new[] { earth }, Array.Empty<BeltData>(),
                2.7 * Units.AU, 0.95 * Units.AU, 1.68 * Units.AU);
        }

        [Fact]
        public void EarthTwin_MapsToKerbinLikeValues()
        {
            var spec = Mapper.Map(SolarTwin());
            var star = spec.Bodies[0];
            var earth = spec.Bodies.Single(b => b.Role == KspBodyRole.Planet);

            Assert.InRange(star.GravParameter, 1.15e18, 1.20e18);              // Kerbol 1.1723e18
            Assert.InRange(star.RadiusM, 2.55e8, 2.68e8);                       // Kerbol 2.616e8
            Assert.InRange(earth.RadiusM, 6.3e5, 6.4e5);                        // Kerbin 6.0e5 (Earth/10)
            Assert.InRange(earth.GeeAsl, 0.99, 1.01);
            Assert.InRange(earth.Orbit!.SemiMajorAxisM, 1.355e10, 1.365e10);    // Kerbin 1.3599840256e10
            Assert.InRange(earth.SphereOfInfluenceM, 8.0e7, 9.5e7);             // Kerbin 8.4159e7
            Assert.InRange(earth.Atmosphere!.DepthM, 60_000, 80_000);           // Kerbin 70 km
            Assert.InRange(earth.RotationPeriodS, 21_000, 22_000);              // 24 h × 0.25
            Assert.InRange(star.Star!.FluxAtReferenceWm2, 1300, 1420);          // 1360 W/m² at Kerbin's orbit
            Assert.True(earth.Atmosphere.ContainsOxygen);
        }

        [Fact]
        public void PressureCurve_StartsAtSeaLevelAndReachesZero()
        {
            var atm = Mapper.Map(SolarTwin()).Bodies.Single(b => b.Role == KspBodyRole.Planet).Atmosphere!;
            Assert.Equal(atm.PressureSeaLevelKPa, atm.PressureCurve[0].Value, 6);
            var last = atm.PressureCurve[atm.PressureCurve.Count - 1];
            Assert.Equal(atm.DepthM, last.Time);
            Assert.Equal(0, last.Value);
            Assert.Equal(0, last.OutTangent);
            for (int i = 1; i < atm.PressureCurve.Count; i++)
                Assert.True(atm.PressureCurve[i].Value < atm.PressureCurve[i - 1].Value);
        }

        [Fact]
        public void MoonTwin_FitsInsideParentSoi()
        {
            var spec = Mapper.Map(SolarTwin());
            var earth = spec.Bodies.Single(b => b.Role == KspBodyRole.Planet);
            var moon = spec.Bodies.Single(b => b.Role == KspBodyRole.Moon);
            Assert.True(moon.Orbit!.ApoapsisM + moon.SphereOfInfluenceM < KspMapper.MoonSoiFraction * earth.SphereOfInfluenceM);
            Assert.Equal(moon.Orbit.PeriodS, moon.RotationPeriodS, 3); // tidally locked
        }

        [Fact]
        public void GeneratedSystems_AlwaysSatisfyKspConstraints()
        {
            var sectors = new SectorGenerator(0xC0FFEE, GalaxyParameters.Default);
            var systems = new SystemGenerator(GalaxyParameters.Default);
            int checkedBodies = 0;
            foreach (var sector in new[] { new SectorCoord(420, 0, 0), new SectorCoord(100, -50, 3) })
            {
                for (int i = 0; i < 300; i++)
                {
                    var sys = systems.Generate(sectors.GenerateStar(sector, i));
                    var spec = Mapper.Map(sys);
                    Assert.Equal(KspBodyRole.Star, spec.Bodies[0].Role);
                    Assert.True(spec.Bodies.Count(b => b.Role == KspBodyRole.Planet) <= PoolLimits.Default.MaxPlanets);
                    Assert.True(spec.Bodies.Count(b => b.Role == KspBodyRole.Moon) <= PoolLimits.Default.MaxMoons);

                    var byId = spec.Bodies.ToDictionary(b => b.Id);
                    KspBodySpec? previousPlanet = null;
                    foreach (var b in spec.Bodies)
                    {
                        Assert.True(b.RadiusM >= KspMapper.MinRadiusM, b.Id + " radius");
                        Assert.True(double.IsFinite(b.GravParameter) && b.GravParameter > 0, b.Id + " GM");
                        for (int w = 1; w < 8; w++) Assert.True(b.TimeWarpAltitudeLimits[w] >= b.TimeWarpAltitudeLimits[w - 1], b.Id + " warp");
                        if (b.IsStar) continue;
                        checkedBodies++;

                        double depth = b.Atmosphere?.DepthM ?? 0;
                        Assert.InRange(b.GeeAsl, KspMapper.MinGee - 1e-9, KspMapper.MaxGiantGee + 1e-9);
                        Assert.True(b.RadiusM <= (b.HasSolidSurface ? KspMapper.MaxSolidRadiusM : KspMapper.MaxGiantRadiusM));
                        Assert.True(b.RadiusM + depth < b.SphereOfInfluenceM, b.Id + " SOI too small");
                        Assert.True(b.InverseRotThresholdAltitudeM >= depth, b.Id + " frame switch inside atmosphere");
                        double rSync = Math.Cbrt(b.GravParameter * b.RotationPeriodS * b.RotationPeriodS / (4 * Math.PI * Math.PI));
                        Assert.True(rSync > b.RadiusM + depth, b.Id + " synchronous orbit inside atmosphere");

                        var parent = byId[b.Parent!];
                        if (b.Role == KspBodyRole.Moon)
                        {
                            Assert.True(b.Orbit!.ApoapsisM + b.SphereOfInfluenceM < KspMapper.MoonSoiFraction * parent.SphereOfInfluenceM, b.Id + " moon SOI");
                            Assert.True(b.Orbit.PeriapsisM > parent.RadiusM + (parent.Atmosphere?.DepthM ?? 0), b.Id + " moon inside parent");
                        }
                        else if (b.Role == KspBodyRole.Planet)
                        {
                            Assert.True(b.Orbit!.ApoapsisM + b.SphereOfInfluenceM < PoolLimits.Default.ProxySphereOfInfluenceM, b.Id + " outside proxy SOI");
                            if (previousPlanet != null)
                                Assert.True(b.Orbit.PeriapsisM - b.SphereOfInfluenceM > previousPlanet.Orbit!.ApoapsisM + previousPlanet.SphereOfInfluenceM - 1, b.Id + " SOI overlap");
                            previousPlanet = b;
                        }
                    }
                }
            }
            Assert.True(checkedBodies > 500, "too few bodies generated: " + checkedBodies);
        }
    }
}
