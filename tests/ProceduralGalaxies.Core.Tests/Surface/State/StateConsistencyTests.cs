using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Astro;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Surface.State;
using ProceduralGalaxies.Core.Systems;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Surface.State
{
    /// <summary>
    /// Research 30 §5 consistency on hand-built bodies: the runaway and the tidal Venus are judged in insolation, never on the
    /// stored albedo (§5.1); a carbon-rich system holds no water or oxygen (F26, SF-152); brines obey the open-water window
    /// (§5.2 rule 3, F2), so a steam or Venus-like body never holds liquid water.
    /// </summary>
    public class StateConsistencyTests
    {
        private static readonly StarPhysics Sun = new StarPhysics(StarKind.MainSequence, 1, 1, 1, 5772);
        private static readonly StarPhysics RedDwarf = new StarPhysics(StarKind.MainSequence, 0.2, 0.22, 0.005, 3100);

        private static StarRecord Star(int x, SpectralClass cls, long massMicroSolar = 1_000_000) =>
            new StarRecord(new Vbid(1, new SectorCoord(430 + x, 0, 0), 0), 0, 0, 0, massMicroSolar, cls, 7);

        private static StarSystemData System(StarRecord star, StarPhysics host, double ageGyr, params BodyData[] planets) =>
            new StarSystemData(star, null, ageGyr, 0, host, null, new List<BodyData>(planets), Array.Empty<BeltData>(), 2.7 * Units.AU, 0.95 * Units.AU, 1.68 * Units.AU);

        private static BodyData Planet(Vbid id, BodyKind kind, double massEarth, double radiusEarth, double albedo, double aAu, double e,
            AtmosphereData? air, bool locked = false, double rotationDays = 1, double tiltRad = 0.409) =>
            new BodyData(id, "p", null, kind, massEarth * Units.EarthMass, radiusEarth * Units.EarthRadius, albedo, 255, rotationDays * Units.Day, tiltRad,
                locked, new OrbitData(aAu * Units.AU, e, 0, 0, 0, 0), air, null, Array.Empty<BodyData>());

        private static AtmosphereData EarthAir(bool oxygen) => new AtmosphereData(101.325, 288, 0.029, 1.4, 8500, oxygen);

        private static PlanetState StateOf(StarSystemData sys, BodyData body, Func<BodyData, StateRolls>? rolls = null, SystemRolls? systemRolls = null) =>
            SystemState.Compute(sys, PlanetState.FirstReadingVersion, rolls ?? (_ => StateRolls.Median()), systemRolls ?? SystemRolls.Median()).For(body.Id)
            ?? throw new InvalidOperationException("no state for " + body.Id);

        private static void Is<T>(T expected, T actual, PlanetState s) where T : struct
        {
            if (!expected.Equals(actual)) Assert.Fail("expected " + expected + ", got " + actual + " for " + s.Id + "\n" + s.Describe());
        }

        [Theory]
        [InlineData(0.10)]
        [InlineData(0.15)]
        [InlineData(0.306)]
        [InlineData(0.40)]
        public void EarthTwin_AnyStoredAlbedo_StaysTemperateWet(double albedo)
        {
            // The stored albedo is a random 0.1-0.4 not tied to clouds or oceans: it never decides the runaway (§5.1).
            StarRecord star = Star(0, SpectralClass.G);
            BodyData earth = Planet(star.Id.Child(0), BodyKind.Ocean, 1, 1, albedo, 1, 0.0167, EarthAir(true));
            PlanetState s = StateOf(System(star, Sun, 4.57, earth), earth);
            Assert.False(s.PastRunaway, s.Describe());
            Assert.False(s.TidalVenus, s.Describe());
            Is(AirRow.A8, s.AirRow, s);
            Is(LiquidKind.Water, s.Liquid, s);
            Is(Phase.Liquid, s.PhaseOf(Volatile.H2O), s);
            Is(LifeTier.L5, s.LifeGate, s);
            Assert.False(s.AbioticOxygen, s.Describe());
        }

        [Fact]
        public void TidalVenus_NeedsAMaterialTideThatCrossesTheLimit()
        {
            const double limit = 0.92;
            // No tide behind it: never, however close to the limit.
            Assert.False(Volatiles.IsTidalVenus(0.9999 * limit, limit, 1e-4));
            Assert.False(Volatiles.IsTidalVenus(0.999 * limit, limit, 0.99 * Volatiles.TidalVenusMinTideWm2));
            // A material tide that carries the body over the limit.
            Assert.True(Volatiles.IsTidalVenus(0.97 * limit, limit, 15));
            Assert.True(Volatiles.IsTidalVenus(limit, limit, Volatiles.TidalVenusMinTideWm2));
            // A material tide that is not enough: 0.9 + 20 / 300 < 1.
            Assert.False(Volatiles.IsTidalVenus(0.9 * limit, limit, 20));
            // Past the limit it is a plain runaway, not a tidal Venus.
            Assert.False(Volatiles.IsTidalVenus(1.01 * limit, limit, 20));
        }

        [Fact]
        public void TidalVenus_NoneInTheSolarSystem()
        {
            // Io's tide is a few W/m² on a moon far outside the runaway limit; nothing else has a material tide.
            Assert.DoesNotContain(SolarProbe.State().Bodies, b => b.TidalVenus);
        }

        [Fact]
        public void TidalVenus_AYoungEccentricPlanetOfARedDwarf()
        {
            // An Earth-mass planet of a 0.1 M☉ star at 96 % of the runaway insolation, 20 Myr old: with a free e of 0.1 the
            // undamped tide (capped at 20 W/m²) carries it over the limit; its circular twin stays temperate and wet.
            var host = new StarPhysics(StarKind.MainSequence, 0.1, 0.12, 0.0008, 2900);
            StarRecord star = Star(4, SpectralClass.M, 100_000);
            double aAu = Math.Sqrt(host.LuminositySolar / (0.96 * Volatiles.RunawayLimitEarth(host.TemperatureK)));
            StateRolls Wet(BodyData _)
            {
                StateRolls r = StateRolls.Median();
                r.Wet = 0;
                return r;
            }
            foreach (double e in new[] { 0.1, 0 })
            {
                BodyData p = Planet(star.Id.Child(0), BodyKind.Rocky, 1, 1, 0.3, aAu, e, new AtmosphereData(100, 300, 0.044, 1.29, 9000, false));
                PlanetState s = StateOf(System(star, host, 0.02, p), p, Wet);
                Assert.False(s.PastRunaway, s.Describe());
                Is(WaterInventory.Wet, s.Water, s);
                if (e > 0)
                {
                    Assert.True(s.TidalVenus, s.Describe());
                    Assert.True(s.TidalFluxWm2 >= Volatiles.TidalVenusMinTideWm2);
                    // Steam, no liquid water (the heat-pipe vents may pond sulfur).
                    Assert.NotEqual(LiquidKind.Water, s.Liquid);
                    Is(AirRow.A11, s.AirRow, s);
                }
                else
                {
                    Assert.False(s.TidalVenus, s.Describe());
                    Is(LiquidKind.Water, s.Liquid, s);
                    Is(AirRow.A8, s.AirRow, s);
                }
            }
        }

        [Fact]
        public void CarbonTheme_VetoedBySystemsWithOceansOrOxygen()
        {
            var carbonRoll = new SystemRolls { CarbonTheme = 0, CarbonToOxygen = 0, CarbonRichRatio = 0.5 };
            StarRecord star = Star(1, SpectralClass.G);
            BodyData ocean = Planet(star.Id.Child(0), BodyKind.Ocean, 1, 1, 0.3, 1, 0.01, EarthAir(false));
            BodyData rocky = Planet(star.Id.Child(1), BodyKind.Rocky, 0.8, 0.93, 0.3, 1.2, 0.01, new AtmosphereData(80, 290, 0.029, 1.4, 8000, false));
            SystemState vetoed = SystemState.Compute(System(star, Sun, 4, ocean, rocky), PlanetState.FirstReadingVersion, _ => StateRolls.Median(), carbonRoll);
            Assert.Equal(SystemTheme.None, vetoed.Theme & SystemTheme.CarbonRich);
            Assert.True(vetoed.CarbonToOxygen < 0.8);

            // The same roll in a system without an Ocean kind or oxygen is carbon-rich.
            BodyData rockyOnly = Planet(star.Id.Child(0), BodyKind.Rocky, 0.8, 0.93, 0.3, 1.2, 0.01, new AtmosphereData(80, 290, 0.029, 1.4, 8000, false));
            SystemState carbon = SystemState.Compute(System(star, Sun, 4, rockyOnly), PlanetState.FirstReadingVersion, _ => StateRolls.Median(), carbonRoll);
            Assert.Equal(SystemTheme.CarbonRich, carbon.Theme & SystemTheme.CarbonRich);
            Assert.InRange(carbon.CarbonToOxygen, 0.8, 1.2);
        }

        [Fact]
        public void CarbonTheme_RockyBodiesHoldNoWater()
        {
            // A temperate rocky planet with air whose rolls would make it wet (and wet in the past) anywhere else.
            var carbonRoll = new SystemRolls { CarbonTheme = 0, CarbonToOxygen = 0, CarbonRichRatio = 0.5 };
            StateRolls Wet(BodyData _)
            {
                StateRolls r = StateRolls.Median();
                r.Wet = 0;
                r.PastWet = 0;
                return r;
            }
            StarRecord star = Star(2, SpectralClass.G);
            foreach (double t in new[] { 220.0, 290.0 })
            {
                BodyData rocky = Planet(star.Id.Child(0), BodyKind.Rocky, 0.8, 0.93, 0.3, 1.2, 0.01, new AtmosphereData(80, t, 0.029, 1.4, 8000, false));
                StarSystemData sys = System(star, Sun, 4, rocky);
                PlanetState plain = StateOf(sys, rocky, Wet);
                Is(WaterInventory.Wet, plain.Water, plain);
                Is(LiquidKind.Water, plain.Liquid, plain);

                PlanetState s = StateOf(sys, rocky, Wet, carbonRoll);
                Assert.True((s.Theme & SystemTheme.CarbonRich) != 0);
                Assert.NotEqual(WaterInventory.Wet, s.Water);
                Assert.NotEqual(WaterInventory.IceRich, s.Water);
                Assert.False(s.PastWet, s.Describe());
                Assert.NotEqual(LiquidKind.Water, s.Liquid);
                Assert.NotEqual(Phase.Liquid, s.PhaseOf(Volatile.H2O));
                Is(LifeTier.L0, s.LifeGate, s);
                Assert.NotEqual(AirRow.A7, s.AirRow);
                Assert.NotEqual(AirRow.A8, s.AirRow);
            }

            // An airless rocky body with no obliquity: polar cold-trap water ice anywhere else (SF-98), none here.
            BodyData airless = Planet(star.Id.Child(0), BodyKind.Rocky, 0.1, 0.5, 0.3, 1, 0.01, null, tiltRad: 0);
            StarSystemData bare = System(star, Sun, 4, airless);
            Assert.True(StateOf(bare, airless).ColdTrapIce);
            PlanetState c = StateOf(bare, airless, null, carbonRoll);
            Assert.False(c.ColdTrapIce, c.Describe());
            Assert.NotEqual(WaterInventory.Wet, c.Water);
        }

        [Fact]
        public void Brine_NeverPastTheRunawayLimit()
        {
            // A cold wet rocky planet of a red dwarf (265 K, 3.6 kPa of CO2): brines below the runaway limit (A7), none
            // past it (A11, whose surface liquid is "none").
            StateRolls Wet(BodyData _)
            {
                StateRolls r = StateRolls.Median();
                r.Wet = 0;
                return r;
            }
            double sRun = Volatiles.RunawayLimitEarth(RedDwarf.TemperatureK);
            StarRecord star = Star(3, SpectralClass.M, 200_000);
            foreach (double share in new[] { 0.8, 1.2 })
            {
                double aAu = Math.Sqrt(RedDwarf.LuminositySolar / (share * sRun));
                BodyData p = Planet(star.Id.Child(0), BodyKind.Rocky, 0.5, 0.8, 0.3, aAu, 0.01, new AtmosphereData(3.6, 265, 0.044, 1.29, 9000, false));
                PlanetState s = StateOf(System(star, RedDwarf, 5, p), p, Wet);
                Is(WaterInventory.Wet, s.Water, s);
                Assert.Equal(share > 1, s.PastRunaway);
                if (share < 1)
                {
                    Is(LiquidKind.Water, s.Liquid, s);
                    Assert.True(s.LiquidIsBrine);
                    Is(AirRow.A7, s.AirRow, s);
                }
                else
                {
                    Is(LiquidKind.None, s.Liquid, s);
                    Assert.False(s.LiquidIsBrine);
                    Is(AirRow.A11, s.AirRow, s);
                }
            }
        }

        [Fact]
        public void CarbonTheme_IcyBodiesKeepTheirIceButNoWaterSky()
        {
            // An Ice kind under 500 kPa of N2 at 190 K: cold wet (A7) with ammonia-water and a water cycle anywhere else; in
            // a carbon-rich system it keeps its ices but has no water clouds, cycle or liquid (F26).
            var carbonRoll = new SystemRolls { CarbonTheme = 0, CarbonToOxygen = 0, CarbonRichRatio = 0.5 };
            StarRecord star = Star(5, SpectralClass.G);
            BodyData ice = Planet(star.Id.Child(0), BodyKind.Ice, 0.7, 1, 0.6, 5, 0.01, new AtmosphereData(500, 190, 0.028, 1.4, 20000, false));
            StarSystemData sys = System(star, Sun, 6, ice);

            PlanetState plain = StateOf(sys, ice);
            Is(AirRow.A7, plain.AirRow, plain);
            Is(LiquidKind.Water, plain.Liquid, plain);
            Assert.True(plain.HasCycle && plain.CycleSpecies == Volatile.H2O, plain.Describe());

            PlanetState s = StateOf(sys, ice, null, carbonRoll);
            Is(WaterInventory.IceRich, s.Water, s);
            Assert.False(s.HasWater);
            Assert.NotEqual(LiquidKind.Water, s.Liquid);
            Assert.False(s.HasCycle && s.CycleSpecies == Volatile.H2O, s.Describe());
            foreach (AirRow wet in new[] { AirRow.A7, AirRow.A8, AirRow.A10, AirRow.A11 }) Assert.False(s.AirRowsMatched.Contains(wet), s.Describe());
            Is(AirRow.A16, s.AirRow, s);
        }

        [Theory]
        [InlineData(290)]
        [InlineData(268)]
        public void StoredOcean_PastTheRunawayLimit_KeepsItsSea(double surfaceK)
        {
            // An Ocean kind of a red dwarf past the Kopparapu edge for its host (the generator's habitable zone uses the flat
            // 1.107 S⊕): the hot-wet compromise (A10) keeps the stored KSP sea, ice-lidded when cold (§5.2 rule 3).
            StarRecord star = Star(6, SpectralClass.M, 200_000);
            double aAu = Math.Sqrt(RedDwarf.LuminositySolar / (1.05 * Volatiles.RunawayLimitEarth(RedDwarf.TemperatureK)));
            BodyData ocean = Planet(star.Id.Child(0), BodyKind.Ocean, 1, 1, 0.3, aAu, 0.01, new AtmosphereData(100, surfaceK, 0.029, 1.4, 8500, false));
            PlanetState s = StateOf(System(star, RedDwarf, 5, ocean), ocean);
            Assert.True(s.PastRunaway, s.Describe());
            Is(AirRow.A10, s.AirRow, s);
            Is(LiquidKind.Water, s.Liquid, s);
            Is(surfaceK >= 273 ? Phase.Liquid : Phase.Ice, s.PhaseOf(Volatile.H2O), s);
            Is(LifeTier.L0, s.LifeGate, s);
        }
    }
}
