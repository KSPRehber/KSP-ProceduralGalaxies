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

        private static readonly StarPhysics OrangeDwarf = new StarPhysics(StarKind.MainSequence, 0.6, 0.6, 0.12, 3900);

        /// <summary>A wet 2 Earth-mass rocky planet of a K star under thick CO2 (the review's hand-built repro).</summary>
        private static PlanetState WetCarbonDioxideWorld(double pressureKPa, double surfaceK)
        {
            StarRecord star = Star(7, SpectralClass.K, 600_000);
            double radiusEarth = Math.Pow(2.0, 0.279);
            BodyData p = Planet(star.Id.Child(0), BodyKind.Rocky, 2, radiusEarth, 0.3, 0.75, 0.01,
                new AtmosphereData(pressureKPa, surfaceK, 0.044, 1.3, 8000, false), rotationDays: 20.0 / 24);
            StateRolls Wet(BodyData _)
            {
                StateRolls r = StateRolls.Median();
                r.Wet = 0.1;
                return r;
            }
            return StateOf(System(star, OrangeDwarf, 5, p), p, Wet);
        }

        [Theory]
        [InlineData(4216, 273.3, true)]
        [InlineData(3000, 250, true)]
        [InlineData(1301, 188, false)]
        public void CarbonDioxideCollapse_TheCondensingGasDecidesLiquidAndCycle(double pressureKPa, double surfaceK, bool seas)
        {
            // §5.2 rule 1, Table A A6, F15, F27: colder than CO2's saturation at its pressure (280 K at 4.2 MPa, 267 K at
            // 3 MPa, 238 K at 1.3 MPa) a wet body's dominant liquid is CO2 above its triple point (216.6 K) and none below;
            // its water is frozen, and the cycle is CO2 (rain over the CO2 seas, snow below the triple point), never H2O.
            PlanetState s = WetCarbonDioxideWorld(pressureKPa, surfaceK);
            Is(WaterInventory.Wet, s.Water, s);
            Assert.True(s.MainGasCollapsed, s.Describe());
            Is(AirRow.A6, s.AirRow, s);
            Is(Phase.Ice, s.PhaseOf(Volatile.H2O), s);
            Is(seas ? Phase.Liquid : Phase.Ice, s.PhaseOf(Volatile.CO2), s);
            Is(seas ? LiquidKind.CO2 : LiquidKind.None, s.Liquid, s);
            Assert.False(s.LiquidIsBrine, s.Describe());
            Assert.True(s.HasCycle, s.Describe());
            Is(Volatile.CO2, s.CycleSpecies, s);
            Is(seas ? Precipitation.Rain : Precipitation.Snow, s.Precipitation, s);
            Is(LifeTier.L0, s.LifeGate, s);
        }

        [Fact]
        public void CarbonDioxideAboveSaturation_KeepsItsWaterSeas()
        {
            // The same wet world at 290 K, above CO2's 280 K saturation at 4.2 MPa: not a collapse world, water seas and rain.
            PlanetState s = WetCarbonDioxideWorld(4216, 290);
            Assert.False(s.MainGasCollapsed, s.Describe());
            Is(AirRow.A8, s.AirRow, s);
            Is(LiquidKind.Water, s.Liquid, s);
            Is(Volatile.H2O, s.CycleSpecies, s);
            Is(Precipitation.Rain, s.Precipitation, s);
        }

        [Fact]
        public void NitrogenCollapse_TheCondensingGasDecidesTheCycleOverMethane()
        {
            // An Ice kind under 200 kPa of N2 with 10 % methane at 80 K: N2 saturates at about 84 K there, so N2 seas (A4).
            // Methane is saturated too, but it dissolves in the N2 sea: the cycle is N2 rain, and there is one liquid (F27).
            StarRecord star = Star(8, SpectralClass.G);
            BodyData ice = Planet(star.Id.Child(0), BodyKind.Ice, 0.5, 0.9, 0.6, 30, 0.01, new AtmosphereData(200, 80, 0.028, 1.4, 20000, false));
            StateRolls Methane(BodyData _)
            {
                StateRolls r = StateRolls.Median();
                r.MethanePresent = 0;
                r.MethaneAmount = 1;
                return r;
            }
            PlanetState s = StateOf(System(star, Sun, 5, ice), ice, Methane);
            Assert.True(s.MethaneSaturated, s.Describe());
            Assert.True(s.MainGasCollapsed, s.Describe());
            Is(AirRow.A4, s.AirRow, s);
            Is(LiquidKind.N2, s.Liquid, s);
            Is(Volatile.N2, s.CycleSpecies, s);
            Is(Precipitation.Rain, s.Precipitation, s);
        }

        [Fact]
        public void CycleSpecies_RainsOnlyIntoItsOwnLiquid()
        {
            // Rain needs the cycle species' own liquid (a dry CO2 world with vent-fed sulfur ponds has CO2 frost, not CO2 rain).
            foreach (Volatile v in new[] { Volatile.H2O, Volatile.CO2, Volatile.N2, Volatile.CH4 })
                Assert.NotEqual(LiquidKind.None, AirTable.LiquidOf(v));
            Assert.Equal(LiquidKind.None, AirTable.LiquidOf(Volatile.S));
            Assert.Equal(LiquidKind.Hydrocarbon, AirTable.LiquidOf(Volatile.C2H6));
        }

        /// <summary>Every <see cref="StateRules"/> rule holds on a hand-built body (the census assertion, one body at a time).</summary>
        private static void RulesHold(PlanetState s)
        {
            foreach (StateRules.Rule rule in StateRules.All)
                if (rule.Breaks(s)) Assert.Fail(rule.Id + " (" + rule.Text + ") broken by " + s.Id + "\n" + s.Describe());
        }

        [Fact]
        public void StoredOxygen_UnderThickCarbonDioxide_KeepsO2InItsMix()
        {
            // Review finding 1 (census example G92678FBC1719A9CB/S230.-233.-28/554/0): a young 1.6 Earth-mass Ocean kind at 1 AU
            // of a G star with stored oxygen under 12 bar, where the generator stores μ 0.044. The CO2 branch used to come
            // first and gave the mix no O2, so the aerosol gate read "no O2" and put S8 haze in an oxygen sky (F7, §3.1
            // rule 5). Now the mix carries a few % O2, and no reducing haze (S8, tholin) forms with oxygen.
            StarRecord star = Star(9, SpectralClass.G);
            BodyData p = Planet(star.Id.Child(0), BodyKind.Ocean, 1.6, Math.Pow(1.6, 0.279), 0.3, 1, 0.01,
                new AtmosphereData(1221, 282, 0.044, 1.3, 8000, true));
            PlanetState s = StateOf(System(star, Sun, 0.5, p), p);
            Is(TectonicRegime.HeatPipe, s.Regime, s);
            Assert.True(s.SulfurSupply, s.Describe());
            Assert.True(s.HasOxygen, s.Describe());
            Assert.InRange(s.MixOf(Gas.O2), 0.01, 0.1);
            Assert.True(s.MixOf(Gas.CO2) > 0.9, s.Describe());
            Assert.Equal(0, (int)(s.Aerosols & (Aerosols.S8 | Aerosols.Tholin)));
            Assert.InRange(StateRules.MixMolarMass(s) / s.MolarMass, 1 - StateRules.MolarMassTolerance, 1 + StateRules.MolarMassTolerance);
            RulesHold(s);
        }

        [Fact]
        public void StoredOxygen_UnderColdAir_KeepsAnEarthMix()
        {
            // The generator stores μ 0.028 for oxygen air when T_eq is under 200 K: the oxygen mix wins over the methane
            // branch, so there is O2 and no tholin.
            StarRecord star = Star(10, SpectralClass.G);
            BodyData p = Planet(star.Id.Child(0), BodyKind.Ocean, 1, 1, 0.3, 1.9, 0.01, new AtmosphereData(150, 260, 0.028, 1.4, 8500, true));
            PlanetState s = StateOf(System(star, Sun, 4.5, p), p);
            Assert.True(s.HasOxygen, s.Describe());
            Assert.InRange(s.MixOf(Gas.O2), 0.2, 0.22);
            Is(0.0, s.MixOf(Gas.CH4), s);
            Assert.Equal(0, (int)(s.Aerosols & (Aerosols.S8 | Aerosols.Tholin)));
            RulesHold(s);
        }

        [Fact]
        public void TraceWaterThickOxidisingVolcanicAir_IsVenusLike()
        {
            // Review finding 2 (census example G92678FBC1719A9CB/S-140.-81.-31/524/6): an Earth-mass rocky planet at 1.3 AU of
            // a G star under 30 bar of CO2 at 300 K, with a trace of water, a stagnant lid, volcanic sulfur and oxidising air.
            // A12's "zero water" used to read only Dry while A17 read "no water at work" (Trace counts), so it fell through
            // to A17 with the Venus gate met. Both rows now read "no water" alike: A12, with its acid deck.
            StarRecord star = Star(11, SpectralClass.G);
            BodyData p = Planet(star.Id.Child(0), BodyKind.Rocky, 1, 1, 0.3, 1.3, 0.01, new AtmosphereData(3000, 300, 0.044, 1.3, 8000, false));
            PlanetState s = StateOf(System(star, Sun, 4.5, p), p);
            Is(WaterInventory.Trace, s.Water, s);
            Is(TectonicRegime.StagnantLid, s.Regime, s);
            Assert.True(s.SulfurSupply, s.Describe());
            Assert.True(s.Oxidising, s.Describe());
            Assert.False(s.PastRunaway, s.Describe());
            Is(AirRow.A12, s.AirRow, s);
            Assert.True(AirTable.Matches(AirRow.A12, s), s.Describe());
            Assert.False(AirTable.Matches(AirRow.A17, s), s.Describe());
            Assert.True((s.Aerosols & Aerosols.Sulfate) != 0, s.Describe());
            Assert.Equal(0, (int)(s.Aerosols & Aerosols.S8));
            RulesHold(s);
        }

        [Fact]
        public void ThinAirWetWorld_HasAWaterCycleButNoOpenWater()
        {
            // F5 and F21: open water needs 3 kPa or more (§5.2 rule 3). A wet temperate planet under 1.5 kPa holds its water as
            // vapour and ice (Trace inventory at the surface), with a water cycle (A3's water-ice clouds), not boiling seas.
            StarRecord star = Star(12, SpectralClass.G);
            BodyData p = Planet(star.Id.Child(0), BodyKind.Rocky, 0.3, Math.Pow(0.3, 0.279), 0.3, 1.1, 0.01, new AtmosphereData(1.5, 280, 0.029, 1.4, 11000, false));
            StateRolls Wet(BodyData _)
            {
                StateRolls r = StateRolls.Median();
                r.Wet = 0.1;
                return r;
            }
            PlanetState s = StateOf(System(star, Sun, 4.5, p), p, Wet);
            Assert.NotEqual(LiquidKind.Water, s.Liquid);
            Assert.NotEqual(AirRow.A11, s.AirRow);
            RulesHold(s);
        }

        [Fact]
        public void PlateWater_OnlyWhereWaterIsAtWork()
        {
            // Research 30 §3.3: the wet draw (plates about 60 %) needs water at work; everything else takes the dry draw (plates
            // about 1 %). The regime roll 0.3 is plates on the wet draw and a stagnant lid on the dry one. Every case draws a
            // Wet inventory (Wet roll 0).
            StateRolls Rolls(BodyData _)
            {
                StateRolls r = StateRolls.Median();
                r.Wet = 0;
                r.Regime = 0.3;
                return r;
            }
            StarRecord star = Star(14, SpectralClass.G);
            (double MassE, double AAu, double KPa, double K, double Mu, AirRow Row, bool Water)[] cases =
            {
                (0.107, 1.52, 0.636, 210, 0.044, AirRow.A3, false),    // Mars: A3 brine seeps under thin air, not water at work
                (0.3, 1.1, 1.5, 280, 0.029, AirRow.A3, false),          // temperate but under 3 kPa (A3): no open water
                (1, 1.0, 101.325, 288, 0.029, AirRow.A8, true),         // Earth twin: open water (A8)
                (1, 1.0, 50, 240, 0.029, AirRow.A7, true),              // cold wet: a brine sea (A7)
                (1, 1.0, 50, 190, 0.029, AirRow.A7, true),              // snowball below the brine eutectic: an ice-lidded sea (A7)
                (1, 0.85, 50, 300, 0.029, AirRow.A11, false),           // past the runaway limit: steam (A11)
            };
            foreach (var c in cases)
            {
                BodyData p = Planet(star.Id.Child(0), BodyKind.Rocky, c.MassE, Math.Pow(c.MassE, 0.279), 0.3, c.AAu, 0.01,
                    new AtmosphereData(c.KPa, c.K, c.Mu, 1.3, 9000, false));
                PlanetState s = StateOf(System(star, Sun, 4.5, p), p, Rolls);
                Is(WaterInventory.Wet, s.Water, s);
                Is(c.Row, s.AirRow, s);
                Assert.True(c.Water == s.PlateWater, s.Describe());
                Assert.True(s.HeatFlowWm2 >= Regimes.DeadLidFlowWm2 || s.Regime == TectonicRegime.DeadLid, s.Describe());
                if (s.Regime != TectonicRegime.DeadLid) Is(c.Water ? TectonicRegime.MobileLid : TectonicRegime.StagnantLid, s.Regime, s);
                RulesHold(s);
            }
        }

        [Fact]
        public void PastWet_OnlyWhereThickerAirCouldHaveHeldWater()
        {
            // PS-12: past water on old dry rocky bodies (roll 0), only inside the habitable zone's edges: Mars's insolation is
            // inside the maximum-greenhouse edge, a body at 0.05 S⊕ is outside it (no thicker air warms it to liquid water),
            // and past the runaway limit thicker air makes the body hotter, not wetter.
            StateRolls Rolls(BodyData _)
            {
                StateRolls r = StateRolls.Median();
                r.Wet = 0.99;
                r.PastWet = 0;
                return r;
            }
            StarRecord star = Star(15, SpectralClass.G);
            foreach (var (aAu, kelvin, pastWet) in new[] { (1.52, 210.0, true), (4.5, 120.0, false), (0.6, 420.0, false) })
            {
                BodyData p = Planet(star.Id.Child(0), BodyKind.Rocky, 0.5, Math.Pow(0.5, 0.279), 0.3, aAu, 0.01, new AtmosphereData(2, kelvin, 0.044, 1.3, 9000, false));
                PlanetState s = StateOf(System(star, Sun, 4.5, p), p, Rolls);
                Assert.NotEqual(WaterInventory.Wet, s.Water);
                Assert.True(pastWet == s.PastWet, s.Describe());
                Assert.Equal(pastWet, s.InsolationEarth >= Volatiles.MaxGreenhouseLimitEarth(s.HostTemperatureK) && !s.PastRunaway);
                RulesHold(s);
            }
        }

        [Fact]
        public void PastTheRunawayLimit_WaterIsVapour()
        {
            // §5.1: past the runaway limit water worlds go to steam; a thin-air body there keeps no ground ice or snow cycle even
            // if its stored temperature is under 273 K (the census found this on K-dwarf planets just past the limit).
            StarRecord star = Star(16, SpectralClass.G);
            BodyData p = Planet(star.Id.Child(0), BodyKind.Rocky, 0.47, Math.Pow(0.47, 0.279), 0.3, Math.Sqrt(1 / 1.2), 0.02,
                new AtmosphereData(3.6, 267, 0.029, 1.4, 9000, false));
            PlanetState s = StateOf(System(star, Sun, 7, p), p);
            Assert.True(s.PastRunaway, s.Describe());
            Assert.NotEqual(Phase.Ice, s.PhaseOf(Volatile.H2O));
            Assert.NotEqual(Phase.Liquid, s.PhaseOf(Volatile.H2O));
            Assert.False(s.HasCycle && s.CycleSpecies == Volatile.H2O, s.Describe());
            RulesHold(s);
        }

        [Fact]
        public void ColdClearNitrogen_HasNoDust()
        {
            // Table A A15 (cold clear N2, below 176 K): no clouds or dust; dust appears only in the rows that name it (A3, A9, A16, A17).
            StarRecord star = Star(17, SpectralClass.G);
            BodyData p = Planet(star.Id.Child(0), BodyKind.Rocky, 0.8, Math.Pow(0.8, 0.279), 0.3, 2.2, 0.01, new AtmosphereData(50, 165, 0.028, 1.4, 9000, false));
            PlanetState s = StateOf(System(star, Sun, 4.5, p), p);
            Is(AirRow.A15, s.AirRow, s);
            Assert.Equal(0, (int)(s.Aerosols & Aerosols.Dust));
            RulesHold(s);
        }

        [Fact]
        public void DeadLidThreshold_IsSizeFree()
        {
            // Research 30 §3.3: dead below about 0.02-0.03 W/m², at any size ("dead" is decided by heat flow, never by size).
            // The gravity-scaled threshold an earlier round used is only measured by the census, as the owner's option; this
            // pins its numbers (about 0.078 at Earth gravity, 0.107 at 13 m/s², 0.17 at 20 m/s²) so the report stays true.
            Assert.InRange(Regimes.DeadLidFlowWm2, 0.02, 0.03);
            PlanetState Body(double g, bool plateWater)
            {
                var s = new PlanetState(new Vbid(1, new SectorCoord(0, 0, 0), 0), BodyKind.Rocky, null, PlanetState.FirstReadingVersion);
                s.GravityMs2 = g;
                s.PlateWater = plateWater;
                return s;
            }
            foreach (double g in new[] { 0.5, 1.6, 3.0, Regimes.DeadLidReferenceGravityMs2 })
                Assert.Equal(Regimes.DeadLidFlowWm2, Regimes.GravityScaledDeadLidFlow(Body(g, false)));
            foreach (double g in new[] { 9.81, 13, 20 })
                Assert.Equal(Regimes.DeadLidFlowWm2, Regimes.GravityScaledDeadLidFlow(Body(g, true)));
            Assert.InRange(Regimes.GravityScaledDeadLidFlow(Body(9.81, false)), 0.076, 0.080);
            Assert.InRange(Regimes.GravityScaledDeadLidFlow(Body(13, false)), 0.105, 0.109);
            Assert.InRange(Regimes.GravityScaledDeadLidFlow(Body(20, false)), 0.16, 0.18);

            // A dry super-Earth at 0.05 W/m² (more than half Earth's flow) is active, whatever its gravity.
            StarRecord star = Star(13, SpectralClass.G);
            BodyData p = Planet(star.Id.Child(0), BodyKind.Rocky, 4, Math.Pow(4, 0.279), 0.3, 1.6, 0.01, new AtmosphereData(50, 230, 0.029, 1.4, 8000, false));
            PlanetState st = StateOf(System(star, Sun, 6, p), p);
            Assert.True(st.GravityMs2 > 13, st.Describe());
            if (st.HeatFlowWm2 >= Regimes.DeadLidFlowWm2) Assert.NotEqual(TectonicRegime.DeadLid, st.Regime);
            else Is(TectonicRegime.DeadLid, st.Regime, st);
            RulesHold(st);
        }
    }
}
