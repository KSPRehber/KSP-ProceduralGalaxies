using System;
using System.Collections.Generic;
using System.Linq;
using ProceduralGalaxies.Core.Astro;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Surface.State;
using ProceduralGalaxies.Core.Systems;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Surface.State
{
    /// <summary>
    /// Research 30 §3.3 and §5.9 probes: the Solar System built as the generator stores it, at median rolls, lands each body
    /// in its regime, its Table A row, its lock and its archetype; partial pressures, damped eccentricities and saturation
    /// curves match the real values.
    /// </summary>
    public class PlanetStateProbeTests
    {
        private static readonly Lazy<SystemState> Sol = new Lazy<SystemState>(() => SolarProbe.State());

        private static PlanetState Of(Vbid id) => Sol.Value.For(id) ?? throw new InvalidOperationException("no state for " + id);

        private static void Is<T>(T expected, T actual, PlanetState s) where T : struct
        {
            if (!expected.Equals(actual)) Assert.Fail("expected " + expected + ", got " + actual + " for " + s.Id + "\n" + s.Describe());
        }

        [Fact]
        public void Probes_LandInTheirRegimes()
        {
            Is(TectonicRegime.DeadLid, Of(SolarProbe.MercuryId).Regime, Of(SolarProbe.MercuryId));
            Is(TectonicRegime.DeadLid, Of(SolarProbe.MoonId).Regime, Of(SolarProbe.MoonId));
            Is(TectonicRegime.StagnantLid, Of(SolarProbe.MarsId).Regime, Of(SolarProbe.MarsId));
            Is(TectonicRegime.HeatPipe, Of(SolarProbe.IoId).Regime, Of(SolarProbe.IoId));
            Is(TectonicRegime.IceShellTidal, Of(SolarProbe.EuropaId).Regime, Of(SolarProbe.EuropaId));
            Is(TectonicRegime.IceShellTidal, Of(SolarProbe.EnceladusId).Regime, Of(SolarProbe.EnceladusId));
            Is(TectonicRegime.DeadIce, Of(SolarProbe.CallistoId).Regime, Of(SolarProbe.CallistoId));
            Is(TectonicRegime.MobileLid, Of(SolarProbe.EarthId).Regime, Of(SolarProbe.EarthId));
            // Ganymede: convecting in its past (PS-10), dead today.
            Is(TectonicRegime.DeadIce, Of(SolarProbe.GanymedeId).Regime, Of(SolarProbe.GanymedeId));
            Is(TectonicRegime.IceShellConvective, Of(SolarProbe.GanymedeId).PastRegime, Of(SolarProbe.GanymedeId));
            // Venus is active (hot draw), never a dead lid.
            Assert.NotEqual(TectonicRegime.DeadLid, Of(SolarProbe.VenusId).Regime);
        }

        /// <summary>The core-fraction roll that gives Mars's core mass fraction of about 0.24 (InSight): 0.15 + 0.55 r² at solar [Fe/H].</summary>
        private const double MarsCoreFractionRoll = 0.4045;

        /// <summary>Roll vectors for the robustness probes: the per-body state streams of made-up bodies (fixed, so the counts are exact).</summary>
        private static StateRolls Vector(int k) => StateRolls.Draw(SystemGenerator.BodyHash(new Vbid(7, new SectorCoord(k, 3, -5), k)));

        private static PlanetState With(Vbid id, StateRolls r) =>
            SystemState.Compute(SolarProbe.System, PlanetState.FirstReadingVersion, b => b.Id.Equals(id) ? r : SolarProbe.RollsFor(b), SystemRolls.Median())
                .For(id) ?? throw new InvalidOperationException("no state for " + id);

        private static string Shares(Dictionary<TectonicRegime, int> counts, int n) =>
            string.Join(", ", counts.OrderBy(kv => kv.Key).Select(kv => kv.Key + " " + (100.0 * kv.Value / n).ToString("0.0") + "%"));

        /// <summary>
        /// Mars over many roll vectors (review: a Wet draw under 0.5 sent it to the wet branch, plates 60 %, at its 0.6 kPa and
        /// 210 K). Its thin air is Table A's A3 (brine seeps over frozen ground), never water at work, so Mars always takes the
        /// dry draw: dead or stagnant wherever the regime roll falls in the stagnant-lid slice, a mobile lid only in the dry
        /// draw's 1 % slice (research 30 §3.3), stagnant lid at every Wet roll, and stagnant lid the most common outcome with
        /// its own core fraction. Over all rolls dead lids are about as common: Mars's 0.028 W/m² sits just above the dead-lid
        /// line at the median core fraction, and iron-rich draws fall under it (measured: DL 43.0 %, SL 40.1 %, SG 6.8 %,
        /// SQ 5.7 %, EP 4.1 %, ML 0.4 %; with Mars's core fraction SL 69.3 %, SG 12.3 %, SQ 10.2 %, EP 7.5 %, ML 0.7 %).
        /// </summary>
        [Fact]
        public void Mars_DryDrawOverRollVectors_StagnantNeverWetPlates()
        {
            const int n = 2000;
            var all = new Dictionary<TectonicRegime, int>();
            var ownCore = new Dictionary<TectonicRegime, int>();
            int wet = 0;
            for (int k = 0; k < n; k++)
            {
                StateRolls r = Vector(k);
                PlanetState m = With(SolarProbe.MarsId, r);
                Is(AirRow.A3, m.AirRow, m);
                Assert.False(m.PlateWater, m.Describe());
                if (m.Water == WaterInventory.Wet) wet++;
                if (r.Regime < 0.70)
                    Assert.True(m.Regime == TectonicRegime.StagnantLid || m.Regime == TectonicRegime.DeadLid, m.Describe());
                if (m.Regime == TectonicRegime.MobileLid) Assert.True(r.Regime >= 0.989, "Mars took plates outside the dry draw's 1 % slice\n" + m.Describe());
                all[m.Regime] = all.TryGetValue(m.Regime, out int a) ? a + 1 : 1;

                r.CoreFraction = MarsCoreFractionRoll;
                PlanetState own = With(SolarProbe.MarsId, r);
                Assert.False(own.PlateWater, own.Describe());
                ownCore[own.Regime] = ownCore.TryGetValue(own.Regime, out int o) ? o + 1 : 1;
            }
            // The Wet inventory really is drawn about half the time (the case the review found), and never makes plates.
            Assert.InRange(wet, n / 3, 2 * n / 3);
            int Count(Dictionary<TectonicRegime, int> c, TectonicRegime regime) => c.TryGetValue(regime, out int v) ? v : 0;
            string shares = Shares(all, n), ownShares = Shares(ownCore, n);
            Assert.True(Count(all, TectonicRegime.MobileLid) <= n / 100, shares);
            Assert.True(Count(all, TectonicRegime.StagnantLid) + Count(all, TectonicRegime.DeadLid) >= 0.8 * n, shares);
            foreach (var kv in all)
                if (kv.Key != TectonicRegime.StagnantLid && kv.Key != TectonicRegime.DeadLid)
                    Assert.True(Count(all, TectonicRegime.StagnantLid) > 4 * kv.Value, shares);
            foreach (var kv in ownCore)
                if (kv.Key != TectonicRegime.StagnantLid) Assert.True(Count(ownCore, TectonicRegime.StagnantLid) > 4 * kv.Value, ownShares);
            Assert.True(Count(ownCore, TectonicRegime.StagnantLid) >= 0.6 * n, ownShares);
            Assert.True(Count(ownCore, TectonicRegime.MobileLid) <= n / 50, ownShares);

            // Wet just below 0.5 (the review's case) and across the whole draw, median rolls otherwise: a stagnant lid.
            foreach (double w in new[] { 0, 0.2, 0.35, 0.49, 0.4999, 0.5, 0.8, 0.99 })
            {
                StateRolls r = StateRolls.Median();
                r.Wet = w;
                PlanetState m = With(SolarProbe.MarsId, r);
                Is(TectonicRegime.StagnantLid, m.Regime, m);
                Assert.False(m.PlateWater, m.Describe());
                if (w < 0.5) Is(WaterInventory.Wet, m.Water, m);
            }
        }

        /// <summary>
        /// Venus and Earth over many roll vectors: Venus is always the A12 acid deck on the hot draw (episodic, squishy or
        /// stagnant; never dead, never plates); Earth always has water at work in A8 and takes plates at about the wet draw's
        /// 60 % (measured: Venus EP 41.1 %, SQ 34.2 %, SL 24.8 %; Earth ML 60.5 %, SL 19.6 %, SQ 12.2 %, EP 7.7 %).
        /// </summary>
        [Fact]
        public void VenusAndEarth_OverRollVectors()
        {
            const int n = 2000;
            int earthPlates = 0;
            for (int k = 0; k < n; k++)
            {
                StateRolls r = Vector(k);
                PlanetState venus = With(SolarProbe.VenusId, r);
                Is(AirRow.A12, venus.AirRow, venus);
                Assert.False(venus.PlateWater, venus.Describe());
                Assert.True(venus.Regime == TectonicRegime.Episodic || venus.Regime == TectonicRegime.Squishy ||
                            venus.Regime == TectonicRegime.StagnantLid, venus.Describe());

                PlanetState earth = With(SolarProbe.EarthId, r);
                Is(AirRow.A8, earth.AirRow, earth);
                Assert.True(earth.PlateWater, earth.Describe());
                Assert.NotEqual(TectonicRegime.Sluggish, earth.Regime);
                if (earth.Regime == TectonicRegime.MobileLid) earthPlates++;
            }
            Assert.InRange(earthPlates, 0.55 * n, 0.65 * n);
        }

        [Fact]
        public void Probes_LandInTheirAirRows()
        {
            Is(AirRow.A5, Of(SolarProbe.TitanId).AirRow, Of(SolarProbe.TitanId));
            Is(AirRow.A2, Of(SolarProbe.PlutoId).AirRow, Of(SolarProbe.PlutoId));
            Is(AirRow.A2, Of(SolarProbe.TritonId).AirRow, Of(SolarProbe.TritonId));
            Is(AirRow.A12, Of(SolarProbe.VenusId).AirRow, Of(SolarProbe.VenusId));
            Is(AirRow.A3, Of(SolarProbe.MarsId).AirRow, Of(SolarProbe.MarsId));
            Is(AirRow.A8, Of(SolarProbe.EarthId).AirRow, Of(SolarProbe.EarthId));
            Is(AirRow.A1, Of(SolarProbe.MoonId).AirRow, Of(SolarProbe.MoonId));
            Is(AirRow.A1, Of(SolarProbe.CallistoId).AirRow, Of(SolarProbe.CallistoId));
            foreach (PlanetState s in Sol.Value.Bodies.Where(b => b.HasSolidSurface))
                Assert.True(s.AirRowsMatched.Contains(s.AirRow), s.Id + " " + s.AirRow + " not in " + s.AirRowsMatched);
        }

        [Fact]
        public void Probes_TopArchetypes()
        {
            Is(Archetype.HotBareRock, Of(SolarProbe.MercuryId).TopArchetype, Of(SolarProbe.MercuryId));
            Is(Archetype.DeadLidRock, Of(SolarProbe.MoonId).TopArchetype, Of(SolarProbe.MoonId));
            Is(Archetype.VenusLike, Of(SolarProbe.VenusId).TopArchetype, Of(SolarProbe.VenusId));
            Is(Archetype.MarsLike, Of(SolarProbe.MarsId).TopArchetype, Of(SolarProbe.MarsId));
            Is(Archetype.IoLike, Of(SolarProbe.IoId).TopArchetype, Of(SolarProbe.IoId));
            Is(Archetype.ActiveShell, Of(SolarProbe.EuropaId).TopArchetype, Of(SolarProbe.EuropaId));
            Is(Archetype.CallistoLike, Of(SolarProbe.CallistoId).TopArchetype, Of(SolarProbe.CallistoId));
            Is(Archetype.TitanLike, Of(SolarProbe.TitanId).TopArchetype, Of(SolarProbe.TitanId));
            Is(Archetype.PlutoLike, Of(SolarProbe.PlutoId).TopArchetype, Of(SolarProbe.PlutoId));
            Is(Archetype.TritonLike, Of(SolarProbe.TritonId).TopArchetype, Of(SolarProbe.TritonId));
            foreach (PlanetState s in Sol.Value.Bodies)
            {
                Assert.True(s.Archetypes.Count <= Archetypes.MaxKept);
                for (int k = 1; k < s.ArchetypeWeights.Count; k++) Assert.True(s.ArchetypeWeights[k] <= s.ArchetypeWeights[k - 1]);
                Assert.All(s.ArchetypeWeights, w => Assert.InRange(w, Archetypes.MinWeight, 1));
            }
        }

        [Fact]
        public void Titan_TracesMethaneByPartialPressure()
        {
            PlanetState titan = Of(SolarProbe.TitanId);
            Assert.InRange(titan.MixOf(Gas.CH4), 0.0565, 0.0575);
            Assert.InRange(titan.MixOf(Gas.N2), 0.9425, 0.9435);
            double pCh4 = titan.MixOf(Gas.CH4) * titan.PressureKPa;
            Assert.InRange(pCh4, 8.2, 8.5);
            // About 50 % methane humidity at the mean temperature (§5.2), saturated (with Raoult's law) at the colder poles.
            double humidity = pCh4 / Saturation.VapourPressureKPa(Volatile.CH4, titan.SurfaceTemperatureK);
            Assert.InRange(humidity, 0.4, 0.6);
            Assert.True(titan.MethaneSaturated);
            Is(LiquidKind.Hydrocarbon, titan.Liquid, titan);
            Is(Phase.Gas, titan.PhaseOf(Volatile.N2), titan);
            Is(Phase.Ice, titan.PhaseOf(Volatile.H2O), titan);
            Assert.True((titan.Aerosols & Aerosols.Tholin) != 0);
            Assert.InRange(titan.HazeOpticalDepth, 2, 8);   // research: Titan's inputs give about 4
            Assert.False(titan.MainGasCollapsed);
        }

        [Fact]
        public void Mars_ThinCarbonDioxideAir()
        {
            PlanetState mars = Of(SolarProbe.MarsId);
            Assert.True(mars.MixOf(Gas.CO2) > 0.9);
            Is(Phase.Gas, mars.PhaseOf(Volatile.CO2), mars);
            Is(Phase.Ice, mars.PhaseOf(Volatile.H2O), mars);
            Is(Volatile.CO2, mars.CycleSpecies, mars);
            Assert.True(mars.HasCycle);
            Assert.False(mars.MainGasCollapsed);
            Is(LiquidKind.None, mars.Liquid, mars);
        }

        [Fact]
        public void PlutoAndTriton_EffectiveNitrogenAir()
        {
            foreach (Vbid id in new[] { SolarProbe.PlutoId, SolarProbe.TritonId })
            {
                PlanetState s = Of(id);
                Assert.False(s.HasAir);
                Assert.True(s.NitrogenRetained, s.Describe());
                Is(Phase.Ice, s.PhaseOf(Volatile.N2), s);
                double expectedPa = 1000 * Saturation.VapourPressureKPa(Volatile.N2, s.SurfaceTemperatureK);
                Assert.Equal(expectedPa, s.EffectiveVolatilePressurePa, 9);
                Assert.InRange(s.EffectiveVolatilePressurePa, Volatiles.EffectiveAirThresholdPa, 1000 * Volatiles.MaxRetainedPressureKPa);
                Is(Volatile.N2, s.CycleSpecies, s);
            }
            // Triton at 38 K: about 1-3 Pa (measured 1.4 Pa).
            Assert.InRange(Of(SolarProbe.TritonId).EffectiveVolatilePressurePa, 0.5, 5);
            // Callisto keeps no volatile air.
            Assert.Equal(0, Of(SolarProbe.CallistoId).EffectiveVolatilePressurePa);
        }

        [Fact]
        public void Io_SulfurAndHeat()
        {
            PlanetState io = Of(SolarProbe.IoId);
            Assert.InRange(io.TidalFluxWm2, 1.5, 5);   // measured about 2-2.5 W/m²
            Is(TidalBranch.Molten, io.TidalBranch, io);
            Assert.True(io.SulfurSupply);
            Assert.True(io.VentPonds);
            Is(LiquidKind.Sulfur, io.Liquid, io);
            Is(Phase.Ice, io.PhaseOf(Volatile.SO2), io);
        }

        [Fact]
        public void Eccentricity_IsDampedUnlessForced()
        {
            // No resonance: the free eccentricity decays with τ_e; Callisto's has (τ_e under 1 Gyr).
            PlanetState callisto = Of(SolarProbe.CallistoId);
            Assert.Equal(0, callisto.ResonanceCount);
            Assert.Equal(0, callisto.ForcedEccentricity);
            Assert.True(callisto.EccentricityDampingGyr < 1);
            Assert.True(callisto.EffectiveEccentricity < 0.01 * callisto.StoredEccentricity);
            // Io, Europa, Ganymede: the Laplace chain forces e, which keeps the heat.
            foreach (Vbid id in new[] { SolarProbe.IoId, SolarProbe.EuropaId, SolarProbe.GanymedeId })
            {
                PlanetState s = Of(id);
                Assert.True(s.ResonanceCount > 0, s.Id.ToString());
                Assert.InRange(s.ForcedEccentricity, 1e-4, 2 * HeatAndTides.MaxForcedEccentricity);
                Assert.True(s.EffectiveEccentricity >= s.ForcedEccentricity);
            }
            Assert.Equal(2, Of(SolarProbe.EuropaId).ResonanceCount);
            // Mercury: τ_e far beyond the age, so the stored e stays.
            PlanetState mercury = Of(SolarProbe.MercuryId);
            Assert.True(mercury.EccentricityDampingGyr > 1000);
            Assert.Equal(mercury.StoredEccentricity, mercury.EffectiveEccentricity, 4);
            // The Moon: τ_e about 30 Gyr, so e drops a little.
            PlanetState moon = Of(SolarProbe.MoonId);
            Assert.InRange(moon.EffectiveEccentricity, 0.5 * moon.StoredEccentricity, moon.StoredEccentricity);
            // Pluto sits in Neptune's 3:2.
            Assert.True(Of(SolarProbe.PlutoId).ResonanceCount > 0);
            Assert.Equal(0, Of(SolarProbe.EarthId).ResonanceCount);
        }

        [Fact]
        public void Locks_StarAndParent()
        {
            foreach (Vbid id in new[] { SolarProbe.MoonId, SolarProbe.IoId, SolarProbe.EuropaId, SolarProbe.TitanId, SolarProbe.TritonId })
                Is(LockKind.Parent, Of(id).Lock, Of(id));
            foreach (Vbid id in new[] { SolarProbe.MercuryId, SolarProbe.EarthId, SolarProbe.MarsId, SolarProbe.PlutoId })
                Is(LockKind.None, Of(id).Lock, Of(id));
            // A parent-locked moon's obliquity is the parent's tilt plus its inclination.
            BodyData jupiter = SolarProbe.System.Planets[4];
            Assert.Equal(jupiter.AxialTiltRad + jupiter.Moons[0].Orbit.InclinationRad, Of(SolarProbe.IoId).EffectiveObliquityRad, 12);
            // Mars keeps its stored tilt.
            Assert.Equal(SolarProbe.System.Planets[3].AxialTiltRad, Of(SolarProbe.MarsId).EffectiveObliquityRad, 12);
            // SF-168: Pluto and Charon are mutually locked; the Moon has not despun Earth.
            Assert.True(Of(SolarProbe.PlutoId).PartnerLocked);
            Assert.True(Of(SolarProbe.PlutoId).PartnerFacingFixed);
            Assert.False(Of(SolarProbe.EarthId).PartnerLocked, Of(SolarProbe.EarthId).Describe());
            Assert.True(Of(SolarProbe.EarthId).PartnerDespinGyr > SolarProbe.System.AgeGyr);
            Assert.InRange(Of(SolarProbe.EarthId).TidalRangeEarth, 0.9, 1.1);
        }

        [Fact]
        public void Locks_StarLockedPlanet()
        {
            // A temperate rocky planet close to an M dwarf, stored tidally locked: star lock, obliquity 0 in Cassini state 1.
            var star = new StarRecord(new Vbid(1, new SectorCoord(421, 0, 0), 0), 0, 0, 0, 200_000, SpectralClass.M, 11);
            var host = new StarPhysics(StarKind.MainSequence, 0.2, 0.22, 0.005, 3100);
            var planet = new BodyData(star.Id.Child(0), "b", null, BodyKind.Rocky, 1.2 * Units.EarthMass, 1.05 * Units.EarthRadius, 0.3, 250,
                9 * Units.Day, 0.3, true, new OrbitData(0.06 * Units.AU, 0.01, 0, 0, 0, 0),
                new AtmosphereData(80, 260, 0.028, 1.4, 8000, false), null, Array.Empty<BodyData>());
            var sys = new StarSystemData(star, null, 5, 0, host, null, new[] { planet }, Array.Empty<BeltData>(), 0.3 * Units.AU, 0.05 * Units.AU, 0.1 * Units.AU);
            PlanetState s = SystemState.Compute(sys, PlanetState.FirstReadingVersion, _ => StateRolls.Median(), SystemRolls.Median()).For(planet.Id)!;
            Is(LockKind.Star, s.Lock, s);
            Assert.False(s.CassiniState2);
            Assert.Equal(0, s.EffectiveObliquityRad);
            Assert.True(s.DayNightZones);
            Is(WindPattern.One, s.Winds, s);
        }

        [Fact]
        public void Life_GatesOnProbes()
        {
            // Earth: an old oxygen world around a G host, biotic at median rolls.
            PlanetState earth = Of(SolarProbe.EarthId);
            Is(LifeTier.L5, earth.LifeGate, earth);
            Assert.True(earth.Life >= LifeTier.L3);
            Assert.False(earth.AbioticOxygen);
            Assert.True(earth.OxygenBiosphereAllowed);
            // Subsurface oceans allow microbes only.
            Is(LifeTier.L1, Of(SolarProbe.EuropaId).LifeGate, Of(SolarProbe.EuropaId));
            Is(LifeTier.L0, Of(SolarProbe.VenusId).LifeGate, Of(SolarProbe.VenusId));
            Is(LifeTier.L0, Of(SolarProbe.MarsId).LifeGate, Of(SolarProbe.MarsId));
            Is(LifeTier.L0, Of(SolarProbe.MoonId).LifeGate, Of(SolarProbe.MoonId));
            // Tier chances sum to at most one, and to exactly one on a biotic oxygen world.
            foreach (PlanetState s in Sol.Value.Bodies)
            {
                double sum = Life.TierChances(s).Sum();
                Assert.InRange(sum, 0, 1 + 1e-12);
                if (s.LifeGate >= LifeTier.L3) Assert.Equal(1, sum, 12);
            }
        }

        [Fact]
        public void Saturation_ReferencePoints()
        {
            Assert.InRange(Saturation.WaterBoilingK(101.325), 371, 375);
            Assert.InRange(Saturation.SaturationK(Volatile.N2, 101.325), 76, 79);
            Assert.InRange(Saturation.SaturationK(Volatile.CH4, 101.325), 110, 114);
            Assert.InRange(Saturation.SaturationK(Volatile.CO2, 101.325), 192, 198);
            Assert.InRange(Saturation.SaturationK(Volatile.CO2, 1000), 230, 236);   // research: about 233 K at 10 bar
            Assert.InRange(Saturation.SaturationK(Volatile.CO2, 3000), 265, 271);   // and 268 K at 30 bar
            Assert.InRange(Saturation.SaturationK(Volatile.N2, 30), 66, 70);        // N2 68 K at 0.3 bar
            Assert.InRange(Saturation.WaterBoilingK(1000), 449, 459);               // water about 453 K at 10 bar
            Assert.InRange(Saturation.WaterBoilingK(10_000), 575, 592);             // and 584 K at 100 bar
            Assert.InRange(1000 * Saturation.VapourPressureKPa(Volatile.N2, 37), 0.5, 2);   // N2 ice about 1 Pa at 37 K (Pluto)
            foreach (Volatile v in new[] { Volatile.H2O, Volatile.CO2, Volatile.CH4, Volatile.C2H6, Volatile.NH3, Volatile.N2, Volatile.SO2, Volatile.S })
            {
                double tp = Saturation.TripleK(v), pp = Saturation.TriplePressureKPa(v);
                Assert.Equal(1, Saturation.VapourPressureKPa(v, tp) / pp, 6);
                double last = 0;
                for (double t = 0.5 * tp; t < Saturation.CriticalK(v); t += 0.05 * tp)
                {
                    double p = Saturation.VapourPressureKPa(v, t);
                    Assert.True(p > last, v + " at " + t);
                    last = p;
                    Assert.Equal(t, Saturation.SaturationK(v, p), 6);
                }
                Assert.True(double.IsPositiveInfinity(Saturation.VapourPressureKPa(v, Saturation.CriticalK(v) + 1)));
            }
        }

        [Fact]
        public void State_IsStableAcrossCalls()
        {
            SystemState a = SolarProbe.State(), b = SolarProbe.State();
            Assert.Equal(a.Bodies.Count, b.Bodies.Count);
            for (int k = 0; k < a.Bodies.Count; k++)
            {
                Assert.Equal(a.Bodies[k].Describe(), b.Bodies[k].Describe());
                Assert.Equal(a.Bodies[k].Digest(), b.Bodies[k].Digest());
            }
            // Every body of the system has a state, planets then their moons, in id order.
            Assert.Equal(18, a.Bodies.Count);
            Assert.Equal(SolarProbe.MercuryId, a.Bodies[0].Id);
            Assert.Equal(SolarProbe.MoonId, a.Bodies[3].Id);
            Assert.Equal(SolarProbe.CharonId, a.Bodies[17].Id);
        }
    }
}
