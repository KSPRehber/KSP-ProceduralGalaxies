using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.Surface.State
{
    /// <summary>
    /// The consistency rules of research 30 that the planet state can express, as data: every forbidden combination
    /// (F1-F30, §5.8), every Table A row (§5.1, the clouds, liquids and haze columns as far as the state holds them), every
    /// §5.2 rule, the parts of §5.3, §5.5 and §5.6 the state holds (units, ages, heat), and the regime tree of §3.3 with
    /// PS-10 and PS-12 (water at work for plates, past regimes, past water), each a predicate over one body's state. The census (<see cref="StateCensus"/>) counts, per rule, the bodies
    /// it applies to and the bodies that break it; the tests require 0 breaks on the reduced and the audit samples.
    /// <para>The predicates restate the research's text from the state's fields and the phase data
    /// (<see cref="Saturation"/>), not from the code that derives them, so a derivation that drifts from the text shows up
    /// here. Rules the state cannot express yet (no sky colour, cyclones, continents, craters or heights until later waves)
    /// are listed in <see cref="NotExpressed"/> with the reason.</para>
    /// <para>Measurement only: nothing in generation reads this class.</para>
    /// </summary>
    public static class StateRules
    {
        /// <summary>One rule: where it applies, and whether a body it applies to keeps it.</summary>
        public sealed class Rule
        {
            internal Rule(string id, string text, Func<PlanetState, bool> applies, Func<PlanetState, bool> holds)
            {
                Id = id;
                Text = text;
                Applies = applies;
                Holds = holds;
            }

            /// <summary>The research's id: "F7", "A17", "5.2.1"; a suffix names one part of a rule ("F1.water").</summary>
            public string Id { get; }
            /// <summary>The rule in a line.</summary>
            public string Text { get; }
            public Func<PlanetState, bool> Applies { get; }
            public Func<PlanetState, bool> Holds { get; }

            /// <summary>True when the rule applies to <paramref name="s"/> and <paramref name="s"/> breaks it.</summary>
            public bool Breaks(PlanetState s) => s.HasSolidSurface && Applies(s) && !Holds(s);
        }

        /// <summary>Thin air: no opaque condensate deck below this (F5), kPa.</summary>
        public const double DeckMinKPa = 3;
        /// <summary>N2 ice needs T_eq at or below this (F25: "above ~50-60 K" is forbidden), K.</summary>
        public const double NitrogenIceMaxEquilibriumK = 60;
        /// <summary>Heat-pipe and magma units are crater-free: no unit older than this (F22; heat-pipe resurfacing under 1 Myr), Gyr.</summary>
        public const double CraterFreeMaxGyr = 0.01;
        /// <summary>Active tidal ice shells have few craters: no unit older than this (F22; Europa 20-200 Myr), Gyr.</summary>
        public const double FewCratersMaxGyr = 1.0;
        /// <summary>Sulfur pools of the Table A rows (A13: 390-700 K), K.</summary>
        public const double SulfurPoolMaxK = 700;
        /// <summary>Earth-like temperate band for F21, K (water's triple point to the painted-water limit).</summary>
        public const double TemperateMinK = 273.16;

        private static readonly AirRow[] DeckRows = { AirRow.A8, AirRow.A10, AirRow.A11, AirRow.A12 };

        /// <summary>The main gas: CO2 at μ 0.044, N2 at μ 0.028-0.029 (§5.2 rule 1), none otherwise or without air.</summary>
        public static Volatile? MainGas(PlanetState s) =>
            !s.HasAir ? (Volatile?)null : s.MolarMass >= Volatiles.CarbonDioxideMolarMin ? Volatile.CO2
            : s.MolarMass <= Volatiles.NitrogenMolarMax ? Volatile.N2 : (Volatile?)null;

        /// <summary>The liquid family of a volatile (§5.2 rule 2): ammonia-water counts as water; N2, CH4 and C2H6 mix.</summary>
        public static LiquidKind FamilyOf(Volatile v) => v switch
        {
            Volatile.H2O or Volatile.NH3 => LiquidKind.Water,
            Volatile.CO2 => LiquidKind.CO2,
            Volatile.CH4 or Volatile.C2H6 or Volatile.N2 => LiquidKind.Hydrocarbon,
            Volatile.S => LiquidKind.Sulfur,
            _ => LiquidKind.None,
        };

        /// <summary>The liquid family of a dominant liquid (N2 seas and CH4-C2H6 lakes are one cryogenic mixture).</summary>
        public static LiquidKind FamilyOf(LiquidKind k) => k == LiquidKind.N2 ? LiquidKind.Hydrocarbon : k;

        private static bool Oxygen(PlanetState s) => s.HasOxygen || s.MixOf(Gas.O2) > 0;
        private static bool Has(PlanetState s, Aerosols a) => (s.Aerosols & a) != 0;
        private static bool WaterCycle(PlanetState s) => s.HasCycle && s.CycleSpecies == Volatile.H2O;
        private static bool Runaway(PlanetState s) => s.PastRunaway || s.TidalVenus;
        private static bool Carbon(PlanetState s) => (s.Theme & SystemTheme.CarbonRich) != 0;
        private static double T(PlanetState s) => s.SurfaceTemperatureK;

        private static bool Collapsing(PlanetState s)
        {
            Volatile? main = MainGas(s);
            return main.HasValue && s.Kind != BodyKind.Ocean && T(s) < Saturation.SaturationK(main.Value, s.PressureKPa);
        }

        /// <summary>
        /// F1 for water: painted (non-ocean) water inside its window (§5.2 rule 3): open water at 273 K to boiling and 345 K
        /// under 3 kPa or more; brines and ammonia-water between their eutectic and 273 K. Brines need no more than their own
        /// vapour pressure: below water's saturation temperature at the surface pressure (the frost point under Mars-like air
        /// thinner than water's triple point), so Mars's 0.3-0.6 kPa seeps stay.
        /// </summary>
        private static bool WaterWindow(PlanetState s)
        {
            double t = T(s), p = s.PressureKPa;
            if (!s.HasAir || t >= Saturation.WaterBoilingK(p) || t > Volatiles.PaintedWaterMaxK || Runaway(s)) return false;
            if (!s.LiquidIsBrine) return t >= Saturation.TripleK(Volatile.H2O) && p >= DeckMinKPa;
            double eutectic = s.Water == WaterInventory.IceRich ? Volatiles.AmmoniaWaterMinK : Volatiles.BrineMinK;
            return t < Saturation.TripleK(Volatile.H2O) && t >= eutectic;
        }

        /// <summary>The methane partial-pressure test (§5.2 "which pressure", Raoult's law), judged a few kelvin under the mean.</summary>
        private static bool MethaneAtSaturation(PlanetState s)
        {
            double t = T(s);
            double sat = Saturation.VapourPressureKPa(Volatile.CH4, Math.Max(1, t - Volatiles.PolarColdK));
            return s.MixOf(Gas.CH4) * s.PressureKPa >= Volatiles.MethaneLiquidMoleFraction * sat;
        }

        /// <summary>F18: an ice phase only below that ice's frost point; on airless bodies the volatile-stability table (§5.2).</summary>
        private static bool FrostStable(PlanetState s, Volatile v)
        {
            Phase ph = s.PhaseOf(v);
            double t = T(s), p = s.PressureKPa;
            if (ph == Phase.Lag) return v == Volatile.H2O && !s.HasAir && t >= Volatiles.WaterStableK && t < Volatiles.WaterLostK;
            if (ph != Phase.Ice) return true;
            switch (v)
            {
                case Volatile.H2O:
                    // With air: below the melting point, or as CO2 clathrate hydrate under a collapsing CO2 atmosphere.
                    return s.HasAir
                        ? t < Saturation.TripleK(v) || (s.MainGasCollapsed && MainGas(s) == Volatile.CO2 && t < Volatiles.CarbonDioxideHydrateMaxK)
                        : t < Volatiles.WaterStableK;
                case Volatile.CO2:
                    if (!s.HasAir) return t < Volatiles.CarbonDioxideStableK;
                    return MainGas(s) == Volatile.CO2 ? s.MainGasCollapsed && t < Saturation.TripleK(v)
                        : t < Saturation.SaturationK(v, s.MixOf(Gas.CO2) * p);
                case Volatile.N2:
                    return s.HasAir ? MainGas(s) == Volatile.N2 && s.MainGasCollapsed && t < Saturation.TripleK(v) : s.NitrogenRetained;
                case Volatile.CH4:
                    // Methane frost forms where it is coldest, judged a few kelvin under the mean (Volatiles.PolarColdK).
                    return s.HasAir
                        ? t < Saturation.TripleK(v) && s.MixOf(Gas.CH4) * p >= Saturation.VapourPressureKPa(v, Math.Max(1, t - Volatiles.PolarColdK))
                        : s.MethaneRetained;
                case Volatile.C2H6:
                    return s.HasAir && s.MixOf(Gas.CH4) > 0 && t < Saturation.TripleK(v);
                case Volatile.NH3:
                    return t < Volatiles.AmmoniaStableK;
                case Volatile.SO2:
                    return s.HasAir ? t < Saturation.SaturationK(v, s.MixOf(Gas.SO2) * p) : t < Volatiles.SulfurDioxideFrostK;
                case Volatile.S:
                    return t < Saturation.TripleK(v);
                default:
                    return false;
            }
        }

        /// <summary>§4.13: a kept archetype (weight at or above <see cref="Archetypes.MinWeight"/>) meets its "Needs" line.</summary>
        private static Rule Needs(Archetype a, string needs, Func<PlanetState, bool> holds) =>
            new Rule("4.13." + a, a + " needs " + needs, s => s.ArchetypeWeight(a) >= Archetypes.MinWeight, holds);

        /// <summary>F18 for one ice (its own rule id, so each ice's count shows in the census).</summary>
        private static Rule Frost(Volatile v) =>
            new Rule("F18." + v, "no " + v + " ice or lag above its frost point; airless bodies follow the volatile-stability table",
                s => s.PhaseOf(v) == Phase.Ice || s.PhaseOf(v) == Phase.Lag, s => FrostStable(s, v));

        /// <summary>
        /// F19: the cycling ice's frost point at the winter pole: water ice under 273 K; CO2, N2 and CH4 where the pole's
        /// vapour pressure stays at or under the gas's pressure (the total pressure for the main gas, else its partial pressure).
        /// </summary>
        private static bool ColdPoleUnderFrostPoint(PlanetState s)
        {
            Volatile v = s.CycleSpecies;
            if (v == Volatile.H2O) return s.ColdPoleK < Saturation.TripleK(v);
            // The main gas uses the total pressure (§5.2 "which pressure"), trace gases their partial pressure.
            double x = v == MainGas(s) ? 1 : v == Volatile.CO2 ? s.MixOf(Gas.CO2) : v == Volatile.N2 ? s.MixOf(Gas.N2) : v == Volatile.CH4 ? s.MixOf(Gas.CH4) : 0;
            return x > 0 && Saturation.VapourPressureKPa(v, s.ColdPoleK) <= x * s.PressureKPa;
        }

        /// <summary>Molar masses of the mix's gases, kg/mol, by <see cref="Gas"/>.</summary>
        private static readonly double[] GasMolarMass = { 0.028013, 0.031999, 0.04401, 0.016043, 0.039948, 0.064066 };

        /// <summary>The mix's mean molar mass, kg/mol.</summary>
        public static double MixMolarMass(PlanetState s)
        {
            double mu = 0;
            for (int g = 0; g < GasMolarMass.Length; g++) mu += s.MixOf((Gas)g) * GasMolarMass[g];
            return mu;
        }

        /// <summary>PS-13: the mix explains the stored molar mass within this fraction (10 % methane in N2 is 4 % light).</summary>
        public const double MolarMassTolerance = 0.05;

        /// <summary>F27 and §5.2 rule 2: every liquid phase belongs to the one dominant liquid's family.</summary>
        private static bool OneLiquid(PlanetState s)
        {
            LiquidKind family = FamilyOf(s.Liquid);
            for (int v = 0; v <= (int)Volatile.S; v++)
                if (s.PhaseOf((Volatile)v) == Phase.Liquid && FamilyOf((Volatile)v) != family) return false;
            return true;
        }

        private static bool AnyLiquidPhase(PlanetState s)
        {
            for (int v = 0; v <= (int)Volatile.S; v++)
                if (s.PhaseOf((Volatile)v) == Phase.Liquid) return true;
            return false;
        }

        /// <summary>F28: the surface liquid water life needs (§5.7), as the gate defines it.</summary>
        private static bool LifeWater(PlanetState s)
        {
            double t = T(s);
            if (s.Kind == BodyKind.Ocean) return t >= Life.MinLifeK && t <= Life.MaxLifeK;
            if (s.Water != WaterInventory.Wet || !s.HasAir) return false;
            if (s.Liquid == LiquidKind.Water && t >= Life.MinLifeK && t <= Life.MaxLifeK) return true;
            return s.Lock == LockKind.Star && s.Kind == BodyKind.Rocky && t >= 200 && t < Life.MinLifeK && s.PressureKPa > Life.MinLifeKPa;
        }

        private static bool UnitsYoungerThan(PlanetState s, double maxGyr)
        {
            foreach (double age in s.UnitAgesGyr)
                if (age > maxGyr) return false;
            return s.ResurfacingAgeGyr <= maxGyr;
        }

        private static bool IceShellRegime(TectonicRegime r) => r == TectonicRegime.IceShellTidal || r == TectonicRegime.IceShellConvective;

        private static bool IceRegime(TectonicRegime r) => IceShellRegime(r) || r == TectonicRegime.DeadIce;

        /// <summary>Rock regimes decided by a draw (§3.3): past the melt, heat-pipe and dead-lid tests.</summary>
        private static bool Drawn(TectonicRegime r) =>
            r == TectonicRegime.MobileLid || r == TectonicRegime.Episodic || r == TectonicRegime.Squishy || r == TectonicRegime.Sluggish ||
            r == TectonicRegime.StagnantLid;

        /// <summary>Research 30 §3.3 "q &lt; ~0.02-0.03 W/m² → DeadLid ... at any size": the band's edges.</summary>
        public const double DeadLidBandLowWm2 = 0.02, DeadLidBandHighWm2 = 0.03;

        /// <summary>PS-10: the past regime is the present one or one step hotter.</summary>
        private static bool PastStep(TectonicRegime now, TectonicRegime past)
        {
            if (past == now) return true;
            switch (now)
            {
                case TectonicRegime.DeadLid: return past == TectonicRegime.StagnantLid;
                case TectonicRegime.StagnantLid:
                    return past == TectonicRegime.Squishy || past == TectonicRegime.Episodic || past == TectonicRegime.Sluggish || past == TectonicRegime.MobileLid;
                case TectonicRegime.Sluggish: return past == TectonicRegime.MobileLid;
                case TectonicRegime.Squishy: return past == TectonicRegime.Episodic;
                case TectonicRegime.DeadIce: return past == TectonicRegime.IceShellConvective;
                default: return false;
            }
        }

        /// <summary>PS-11: units oldest first, none older than the system, shares summing to 1, one type per unit.</summary>
        private static bool UnitsWellFormed(PlanetState s)
        {
            double system = Math.Max(s.AgeGyr, 0.01), sum = 0;
            if (s.UnitAgesGyr.Count < 2 || s.UnitAgesGyr.Count > 5 || s.UnitTypes.Count != s.UnitAgesGyr.Count || s.UnitShares.Count != s.UnitAgesGyr.Count)
                return false;
            for (int k = 0; k < s.UnitAgesGyr.Count; k++)
            {
                if (s.UnitAgesGyr[k] > system || s.UnitAgesGyr[k] < 0 || s.UnitShares[k] <= 0) return false;
                if (k > 0 && s.UnitAgesGyr[k] > s.UnitAgesGyr[k - 1]) return false;
                sum += s.UnitShares[k];
            }
            return Math.Abs(sum - 1) < 1e-9;
        }

        private static bool Row(PlanetState s, AirRow row) => s.AirRow == row;

        private static bool Liquid(PlanetState s, params LiquidKind[] allowed)
        {
            foreach (LiquidKind k in allowed)
                if (s.Liquid == k) return true;
            return false;
        }

        /// <summary>Every rule, in the research's order: F1-F30, Table A, the archetype needs of §4.13, §5.2.</summary>
        public static readonly IReadOnlyList<Rule> All = Array.AsReadOnly(new[]
        {
            // ---------------------------------------------------------------- §5.8 forbidden combinations
            new Rule("F1.water", "painted water only inside its window: below boiling and 345 K, below the runaway; open water at 3 kPa or more, brines between their eutectic and 273 K",
                s => s.Liquid == LiquidKind.Water && s.Kind != BodyKind.Ocean, WaterWindow),
            new Rule("F1.co2", "CO2 seas at 216.6-304 K and at least 518 kPa",
                s => s.Liquid == LiquidKind.CO2,
                s => T(s) >= Saturation.TripleK(Volatile.CO2) && T(s) <= Saturation.CriticalK(Volatile.CO2) && s.PressureKPa >= Saturation.TriplePressureKPa(Volatile.CO2)),
            new Rule("F1.n2", "N2 seas at 63.2-126.2 K and at least 12.5 kPa",
                s => s.Liquid == LiquidKind.N2,
                s => T(s) >= Saturation.TripleK(Volatile.N2) && T(s) <= Saturation.CriticalK(Volatile.N2) && s.PressureKPa >= Saturation.TriplePressureKPa(Volatile.N2)),
            new Rule("F1.hydrocarbon", "hydrocarbon lakes at 78-130 K under at least 20 kPa of N2, methane at its partial-pressure saturation",
                s => s.Liquid == LiquidKind.Hydrocarbon,
                s => T(s) >= Volatiles.HydrocarbonFreezeK && T(s) <= Volatiles.EthaneLakeMaxK && s.PressureKPa >= AirTable.TitanMinKPa &&
                     MainGas(s) == Volatile.N2 && MethaneAtSaturation(s)),
            new Rule("F1.sulfur", "sulfur ponds: vent-fed on airless heated bodies (low-volatility-melt exemption), else 388-700 K below its boiling point under less than 1 MPa",
                s => s.Liquid == LiquidKind.Sulfur,
                s => s.SulfurSupply && (!s.HasAir ? s.VentPonds
                    : T(s) >= Saturation.TripleK(Volatile.S) && T(s) <= SulfurPoolMaxK && T(s) < Saturation.SaturationK(Volatile.S, s.PressureKPa) &&
                      s.PressureKPa < Volatiles.ThickAirKPa)),
            new Rule("F1.magma", "magma only above the solidus on part of the day side",
                s => s.Liquid == LiquidKind.Magma, s => s.MeltDayShare > 0),
            new Rule("F2", "no open water past the runaway limit, except the stored-ocean compromise (A10)",
                s => s.Liquid == LiquidKind.Water && Runaway(s), s => s.Kind == BodyKind.Ocean && Row(s, AirRow.A10)),
            new Rule("F3", "a main gas colder than its saturation collapses, with collapse features (A4 or A6); no collapse above it",
                s => MainGas(s).HasValue,
                s => s.MainGasCollapsed == Collapsing(s) &&
                     (!s.MainGasCollapsed || Row(s, MainGas(s) == Volatile.N2 ? AirRow.A4 : AirRow.A6))),
            new Rule("F4", "airless: no rain, liquid of the air, dust or haze; cycles, winds and tholin only with effective volatile air of 0.1 Pa or more",
                s => !s.HasAir,
                s => s.Precipitation != Precipitation.Rain && !Liquid(s, LiquidKind.Water, LiquidKind.CO2, LiquidKind.N2, LiquidKind.Hydrocarbon) &&
                     (s.EffectiveVolatilePressurePa >= Volatiles.EffectiveAirThresholdPa
                         ? (s.Aerosols & ~Aerosols.Tholin) == 0 && (!Has(s, Aerosols.Tholin) || s.MethaneRetained)
                         : !s.HasCycle && s.Winds == WindPattern.None && s.Aerosols == Aerosols.None)),
            new Rule("F5", "no opaque condensate deck (A8, A10, A11, A12) under 3 kPa",
                s => s.HasAir && s.PressureKPa < DeckMinKPa, s => Array.IndexOf(DeckRows, s.AirRow) < 0),
            new Rule("F6", "no liquid water droplets (rain) below 273 K",
                s => s.Precipitation == Precipitation.Rain && s.CycleSpecies == Volatile.H2O, s => T(s) >= Saturation.TripleK(Volatile.H2O)),
            new Rule("F7", "redox: no tholin or S8 with oxygen, no sulfate or acid deck in reducing air",
                s => s.HasAir,
                s => !((Has(s, Aerosols.Tholin) || Has(s, Aerosols.S8)) && Oxygen(s)) &&
                     !((Has(s, Aerosols.Sulfate) || Row(s, AirRow.A12)) && !s.Oxidising)),
            new Rule("F9", "no lifted dust (the state's loose dry grains) on ocean, ice-lidded or wet surfaces, or beside a surface liquid",
                s => Has(s, Aerosols.Dust),
                s => s.HasAir && s.Kind != BodyKind.Ocean && s.Water != WaterInventory.Wet && s.Liquid == LiquidKind.None),
            new Rule("F10", "star-locked planets (Cassini state 1) have no obliquity to the star: no tilt seasons",
                s => s.Lock == LockKind.Star && !s.CassiniState2, s => s.EffectiveObliquityRad == 0 && !s.IsMoon),
            new Rule("F12", "slow rotators (Hadley cell past 60 degrees, or under 1.25 jets) have one wind band, not many",
                s => s.HasAir && (s.HadleyEdgeDeg >= 60 || s.JetNumber < 1.25), s => s.Winds == WindPattern.One && s.WindBands == 1),
            new Rule("F14", "oxygen in the mix exactly when the stored air has oxygen, and never with methane",
                s => s.HasAir, s => (s.MixOf(Gas.O2) > 0) == s.HasOxygen && (s.MixOf(Gas.O2) <= 0 || s.MixOf(Gas.CH4) <= 0)),
            new Rule("PS-13", "the mix's mixing ratios sum to 1 and explain the stored molar mass within 5 %",
                s => s.HasAir,
                s => Math.Abs(SumOfMix(s) - 1) < 1e-9 && Math.Abs(MixMolarMass(s) / s.MolarMass - 1) <= MolarMassTolerance),
            new Rule("F15", "no water rain, rivers or lakes on Titan-like, collapse or Venus-like worlds",
                s => s.MainGasCollapsed || Row(s, AirRow.A4) || Row(s, AirRow.A5) || Row(s, AirRow.A6) || Row(s, AirRow.A12),
                s => s.Liquid != LiquidKind.Water && s.PhaseOf(Volatile.H2O) != Phase.Liquid && !WaterCycle(s)),
            new Rule("F16", "rain only into its own liquid, above its triple point, under air (no channels without a liquid window)",
                s => s.Precipitation == Precipitation.Rain,
                s => s.HasAir && s.HasCycle && AirTable.LiquidOf(s.CycleSpecies) != LiquidKind.None &&
                     FamilyOf(AirTable.LiquidOf(s.CycleSpecies)) == FamilyOf(s.Liquid) && T(s) >= Saturation.TripleK(s.CycleSpecies)),
            new Rule("F17", "an acid deck (A12) only with a sulfur supply, oxidising thick air, no surface water, no stored ocean; and it is a sulfate deck",
                s => Row(s, AirRow.A12),
                s => s.SulfurSupply && s.Oxidising && s.PressureKPa >= AirTable.ThickKPa && s.Kind != BodyKind.Ocean && s.Liquid != LiquidKind.Water &&
                     (Runaway(s) || !s.HasWater) && Has(s, Aerosols.Sulfate)),
            new Rule("F17.sulfate", "sulfate aerosols only with a sulfur supply in oxidising air",
                s => Has(s, Aerosols.Sulfate), s => s.HasAir && s.SulfurSupply && s.Oxidising),
            Frost(Volatile.H2O), Frost(Volatile.CO2), Frost(Volatile.CH4), Frost(Volatile.C2H6), Frost(Volatile.NH3), Frost(Volatile.N2),
            Frost(Volatile.SO2), Frost(Volatile.S),
            new Rule("F19", "a frost cycle (snow) only where the winter cold pole is under that ice's frost point",
                s => s.HasAir && s.HasCycle && s.Precipitation == Precipitation.Snow, ColdPoleUnderFrostPoint),
            new Rule("F20", "sulfur volcanism, lava lakes and glow need tidal heat (moons) or an active rock regime (planets)",
                s => s.SulfurSupply || s.VentPonds,
                s => !s.IsIcy && (!s.IsMoon || s.TidalFluxWm2 >= Regimes.DeadLidFlowWm2) &&
                     s.Regime != TectonicRegime.DeadLid && s.Regime != TectonicRegime.DeadIce &&
                     (!s.VentPonds || s.Regime == TectonicRegime.HeatPipe || s.Regime == TectonicRegime.MagmaSurface)),
            new Rule("F21", "a temperate world with air and water has liquid water or a water cycle",
                s => !s.IsIcy && s.HasAir && s.HasWater && !s.MainGasCollapsed && !Runaway(s) && T(s) >= TemperateMinK &&
                     T(s) < Saturation.WaterBoilingK(s.PressureKPa) && T(s) <= Volatiles.PaintedWaterMaxK,
                s => s.Liquid == LiquidKind.Water || WaterCycle(s)),
            new Rule("F22", "no craters on heat-pipe or magma units (all younger than 10 Myr), few on active tidal ice shells (all under 1 Gyr)",
                s => s.Regime == TectonicRegime.HeatPipe || s.Regime == TectonicRegime.MagmaSurface || s.Regime == TectonicRegime.IceShellTidal,
                s => UnitsYoungerThan(s, s.Regime == TectonicRegime.IceShellTidal ? FewCratersMaxGyr : CraterFreeMaxGyr)),
            new Rule("F22.flexing", "tidal-flexing shells (IA-tidal) only with a tide of 0.015 W/m2 or more over an ocean",
                s => s.Regime == TectonicRegime.IceShellTidal, s => s.TidalFluxWm2 >= Regimes.IceTidalFlowWm2 && s.SubsurfaceOcean),
            new Rule("F24", "ice-shell tectonics and cryovolcanism only on icy kinds with heat now or before",
                s => IceShellRegime(s.Regime) || IceShellRegime(s.PastRegime) || HasUnit(s, ResurfacingType.Cryovolcanic),
                s => s.IsIcy && (IceShellRegime(s.Regime) || IceShellRegime(s.PastRegime))),
            new Rule("F25", "N2 ice only at T_eq of 60 K or less, and on airless bodies only where N2 is retained",
                s => s.PhaseOf(Volatile.N2) == Phase.Ice,
                s => s.EquilibriumTempK <= NitrogenIceMaxEquilibriumK && (s.HasAir || s.NitrogenRetained)),
            new Rule("F26", "a carbon-rich system holds no water, oxygen, wet cloud, water ice deposit or life",
                Carbon,
                s => s.Water != WaterInventory.Wet && !s.PastWet && s.Liquid != LiquidKind.Water && !s.HasOxygen && s.Kind != BodyKind.Ocean &&
                     !WaterCycle(s) && !s.ColdTrapIce && s.Life == LifeTier.L0 && !s.HasWater &&
                     !s.AirRowsMatched.Contains(AirRow.A7) && !s.AirRowsMatched.Contains(AirRow.A8) &&
                     !s.AirRowsMatched.Contains(AirRow.A10) && !s.AirRowsMatched.Contains(AirRow.A11)),
            new Rule("F27", "one dominant liquid: every liquid phase belongs to it (N2, CH4 and C2H6 are one mixture)",
                s => s.Liquid != LiquidKind.None || AnyLiquidPhase(s), OneLiquid),
            new Rule("F28", "life only within its gates (§5.7): L3 and up with oxygen, never on magma, carbon, Venus-like, steam, collapse or runaway worlds",
                s => s.Life >= LifeTier.L1,
                s => s.Life <= s.LifeGate && !Carbon(s) && s.MeltDayShare <= 0 && !s.MainGasCollapsed && !Runaway(s) &&
                     !Row(s, AirRow.A11) && !Row(s, AirRow.A12) && !Row(s, AirRow.A4) && !Row(s, AirRow.A6) &&
                     s.AgeGyr >= Life.MicrobeAgeGyr * s.LifeAgeFactor &&
                     (s.Life < LifeTier.L2 || LifeWater(s)) &&
                     (s.Life < LifeTier.L3 || (s.HasOxygen && s.MixOf(Gas.O2) > 0 && !s.AbioticOxygen))),
            new Rule("F28.oxygen", "stored oxygen is explained: abiotic, or an oxygen biosphere (L3 and up)",
                s => s.HasOxygen, s => s.AbioticOxygen != (s.Life >= LifeTier.L3)),

            // ---------------------------------------------------------------- §5.1 Table A (the chosen row)
            new Rule("TA.coverage", "every solid body matches a Table A row", s => true, s => !s.AirRowsMatched.IsEmpty && s.AirRow != AirRow.None),
            new Rule("A14", "lava: magma ocean or ponds", s => Row(s, AirRow.A14), s => s.MeltDayShare > 0 && s.Liquid == LiquidKind.Magma),
            new Rule("A4", "N2 collapse: N2 seas above 63 K, N2 ice below; N2 snow or rain",
                s => Row(s, AirRow.A4),
                s => MainGas(s) == Volatile.N2 && s.MainGasCollapsed &&
                     s.Liquid == (T(s) >= Saturation.TripleK(Volatile.N2) ? LiquidKind.N2 : LiquidKind.None) &&
                     s.HasCycle && s.CycleSpecies == Volatile.N2 && (!Has(s, Aerosols.Tholin) || s.MixOf(Gas.CH4) > 0)),
            new Rule("A6", "CO2 collapse: CO2 seas at 216.6-304 K, CO2 ice below; CO2 snow or rain",
                s => Row(s, AirRow.A6),
                s => MainGas(s) == Volatile.CO2 && s.MainGasCollapsed &&
                     s.Liquid == (T(s) >= Saturation.TripleK(Volatile.CO2) ? LiquidKind.CO2 : LiquidKind.None) &&
                     s.HasCycle && s.CycleSpecies == Volatile.CO2),
            new Rule("A1", "airless: no clouds, no haze, no liquid except vent-fed sulfur ponds on heated bodies",
                s => Row(s, AirRow.A1),
                s => !s.HasAir && s.EffectiveVolatilePressurePa < Volatiles.EffectiveAirThresholdPa && !s.HasCycle && s.Aerosols == Aerosols.None &&
                     (s.Liquid == LiquidKind.None || (s.Liquid == LiquidKind.Sulfur && s.VentPonds))),
            new Rule("A2", "tenuous volatile air (0.1 Pa-1 kPa, under 80 K): no liquid; thin N2 or CH4 frost cycle; tholin only with CH4",
                s => Row(s, AirRow.A2),
                s => !s.HasAir && s.EffectiveVolatilePressurePa >= Volatiles.EffectiveAirThresholdPa &&
                     s.EffectiveVolatilePressurePa <= Volatiles.MaxRetainedPressureKPa * 1000 && T(s) < 80 && s.Liquid == LiquidKind.None &&
                     (!s.HasCycle || ((s.CycleSpecies == Volatile.N2 || s.CycleSpecies == Volatile.CH4) && s.Precipitation == Precipitation.Snow)) &&
                     (s.Aerosols & ~Aerosols.Tholin) == 0 && (!Has(s, Aerosols.Tholin) || s.MethaneRetained)),
            new Rule("A5", "Titan-like: N2 air of 20 kPa or more, CH4 at saturation, 75-130 K; hydrocarbon lakes, CH4 cycle, tholin",
                s => Row(s, AirRow.A5),
                s => MainGas(s) == Volatile.N2 && s.PressureKPa >= AirTable.TitanMinKPa && T(s) >= AirTable.TitanMinK && T(s) <= AirTable.TitanMaxK &&
                     MethaneAtSaturation(s) && s.Liquid == LiquidKind.Hydrocarbon && s.HasCycle && s.CycleSpecies == Volatile.CH4 &&
                     Has(s, Aerosols.Tholin)),
            new Rule("A15", "cold clear N2 (under 176 K, not collapsed, not Titan-like): no liquid, frost and ice plains",
                s => Row(s, AirRow.A15),
                s => MainGas(s) == Volatile.N2 && !s.MainGasCollapsed && T(s) < AirTable.ColdK && s.Liquid == LiquidKind.None &&
                     !(s.PressureKPa >= AirTable.TitanMinKPa && s.MethaneSaturated && T(s) >= AirTable.TitanMinK && T(s) <= AirTable.TitanMaxK)),
            new Rule("A3", "tenuous warm (0.1-3 kPa, 150-300 K): no liquid but dark brine seeps at 198-273 K",
                s => Row(s, AirRow.A3),
                s => s.PressureKPa >= AirTable.TenuousMinKPa && s.PressureKPa < AirTable.TenuousMaxKPa && T(s) >= 150 && T(s) <= 300 &&
                     (s.Liquid == LiquidKind.None ||
                      (s.Liquid == LiquidKind.Water && s.LiquidIsBrine && T(s) >= Volatiles.BrineMinK && T(s) < Saturation.TripleK(Volatile.H2O)))),
            new Rule("A11", "steam: water above its boiling point, past the runaway or above 345 K; no surface liquid",
                s => Row(s, AirRow.A11),
                s => s.HasWater && s.Kind != BodyKind.Ocean && s.Liquid == LiquidKind.None &&
                     (T(s) >= Saturation.WaterBoilingK(s.PressureKPa) || Runaway(s) || T(s) > Volatiles.PaintedWaterMaxK)),
            new Rule("A12", "Venus-like: past the runaway or no water, a sulfur supply, 1 MPa or more, oxidising; sulfate deck, no surface liquid (thick-air sulfur ponds not shown)",
                s => Row(s, AirRow.A12),
                s => (Runaway(s) || !s.HasWater) && s.SulfurSupply && s.PressureKPa >= AirTable.ThickKPa && s.Oxidising && s.Kind != BodyKind.Ocean &&
                     s.Liquid == LiquidKind.None && Has(s, Aerosols.Sulfate)),
            new Rule("A10", "hot wet: a stored ocean at 330-647 K or past the runaway keeps its sea",
                s => Row(s, AirRow.A10),
                s => s.Kind == BodyKind.Ocean && s.Liquid == LiquidKind.Water &&
                     ((T(s) >= AirTable.HotWetMinK && T(s) <= AirTable.HotWetMaxK) || Runaway(s))),
            new Rule("A17", "warm dry thick (1 MPa or more, 176 K or more, no water, no Venus gate): no liquid",
                s => Row(s, AirRow.A17),
                s => s.PressureKPa >= AirTable.ThickKPa && T(s) >= AirTable.ColdK && !s.HasWater && !(s.SulfurSupply && s.Oxidising) &&
                     s.Liquid == LiquidKind.None && !Has(s, Aerosols.Sulfate)),
            new Rule("A8", "temperate wet (273 K to boiling, below the runaway): water oceans, lakes or brines",
                s => Row(s, AirRow.A8),
                s => s.HasWater && T(s) >= 273 && T(s) < Saturation.WaterBoilingK(s.PressureKPa) && !Runaway(s) && s.Liquid == LiquidKind.Water),
            new Rule("A7", "cold wet (176-273 K, 1 kPa or more): brines, ammonia-water or ice-lidded seas, or none",
                s => Row(s, AirRow.A7),
                s => s.HasWater && T(s) >= AirTable.ColdK && T(s) < 273 && s.PressureKPa >= 1 &&
                     (s.Liquid == LiquidKind.None || (s.Liquid == LiquidKind.Water && (s.Kind == BodyKind.Ocean ||
                         T(s) >= (s.Water == WaterInventory.IceRich ? Volatiles.AmmoniaWaterMinK : Volatiles.BrineMinK))))),
            new Rule("A16", "cold dry (176-273 K, 3 kPa or more, no water): no liquid, no water cycle",
                s => Row(s, AirRow.A16),
                s => !s.HasWater && T(s) >= AirTable.ColdK && T(s) < 273 && s.PressureKPa >= 3 && s.Liquid == LiquidKind.None && !WaterCycle(s)),
            new Rule("A9", "temperate dry (273-400 K, under 1 MPa, no water): no liquid (salt flats)",
                s => Row(s, AirRow.A9),
                s => !s.HasWater && T(s) >= 273 && T(s) <= 400 && s.PressureKPa < AirTable.ThickKPa && s.Liquid == LiquidKind.None),
            new Rule("A13", "hot moderate (over 400 K, under 1 MPa, dry): no liquid but volcanic sulfur pools at 390-700 K",
                s => Row(s, AirRow.A13),
                s => !s.HasWater && T(s) > 400 && s.PressureKPa < AirTable.ThickKPa &&
                     (s.Liquid == LiquidKind.None || (s.Liquid == LiquidKind.Sulfur && s.SulfurSupply && T(s) <= SulfurPoolMaxK))),

            // ---------------------------------------------------------------- §4.13 archetype needs (soft priors read the same state)
            Needs(Archetype.Eyeball, "a star lock, water in a wet row (A7, A8) below the runaway",
                s => s.Lock == LockKind.Star && (s.Kind == BodyKind.Ocean || (s.Kind == BodyKind.Rocky && s.Water == WaterInventory.Wet)) &&
                     (Row(s, AirRow.A7) || Row(s, AirRow.A8)) && !Runaway(s)),
            Needs(Archetype.Terminator, "a star lock, a rocky planet with air, little water",
                s => s.Lock == LockKind.Star && s.Kind == BodyKind.Rocky && s.HasAir && !s.HasWater),
            Needs(Archetype.GlobalOcean, "the Ocean kind", s => s.Kind == BodyKind.Ocean),
            Needs(Archetype.Desert, "a rocky planet with air and no ocean or surface liquid",
                s => s.Kind == BodyKind.Rocky && s.HasAir && s.Liquid == LiquidKind.None),
            Needs(Archetype.HotBareRock, "airless, hot, no point above the solidus", s => !s.HasAir && s.MeltDayShare <= 0),
            Needs(Archetype.LavaWorld, "the Lava kind or a melt pond on part of the day side", s => s.Kind == BodyKind.Lava || s.MeltDayShare > 0),
            Needs(Archetype.MagmaOcean, "melt over most of the day side", s => s.MeltDayShare >= 0.5),
            Needs(Archetype.CarbonWorld, "a carbon-rich system", Carbon),
            Needs(Archetype.VenusLike, "the A12 gate and insolation of about 1.1-25 Earth's",
                s => Row(s, AirRow.A12) && s.InsolationEarth > Archetypes.VenusMinInsolation - Archetypes.VenusInsolationMargin &&
                     s.InsolationEarth < Archetypes.VenusMaxInsolation + Archetypes.VenusInsolationMargin),
            Needs(Archetype.MarsLike, "a rocky body with air under about 1 kPa (3 kPa with the margin)", s => s.HasAir && !s.IsIcy && s.PressureKPa < 3),
            Needs(Archetype.TitanLike, "an icy body in A5", s => s.IsIcy && Row(s, AirRow.A5)),
            Needs(Archetype.NitrogenCollapse, "A4", s => Row(s, AirRow.A4)),
            Needs(Archetype.CO2Collapse, "A6", s => Row(s, AirRow.A6)),
            Needs(Archetype.IoLike, "a heat-pipe body with q_tide of about 1 W/m² or more",
                s => s.Regime == TectonicRegime.HeatPipe && s.TidalFluxWm2 > Archetypes.IoMinTideWm2 - Archetypes.IoTideMarginWm2),
            Needs(Archetype.ActiveShell, "IA-tidal", s => s.Regime == TectonicRegime.IceShellTidal),
            Needs(Archetype.CallistoLike, "ID", s => s.Regime == TectonicRegime.DeadIce),
            Needs(Archetype.TritonLike, "an icy body, T_eq under about 50 K, effective N2 air of 0.1 Pa or more",
                s => s.IsIcy && s.NitrogenRetained && s.EffectiveVolatilePressurePa >= Volatiles.EffectiveAirThresholdPa && s.EquilibriumTempK < 55),
            Needs(Archetype.PlutoLike, "T_eq under about 50 K, N2 retained", s => s.NitrogenRetained && s.EquilibriumTempK < 55),
            Needs(Archetype.DeadLidRock, "DL", s => s.Regime == TectonicRegime.DeadLid),
            Needs(Archetype.AbioticOxygen, "the O2 flag and no biosphere", s => s.HasOxygen && s.Life < LifeTier.L3),

            // ---------------------------------------------------------------- §5.2 liquids follow pressure and temperature
            new Rule("5.2.1", "a collapsed main gas above its triple point is the surface sea; below it, frost",
                s => s.MainGasCollapsed && MainGas(s).HasValue,
                s => T(s) >= Saturation.TripleK(MainGas(s)!.Value)
                    ? s.PhaseOf(MainGas(s)!.Value) == Phase.Liquid && s.Liquid == AirTable.LiquidOf(MainGas(s)!.Value)
                    : s.PhaseOf(MainGas(s)!.Value) == Phase.Ice && s.Liquid == LiquidKind.None),
            new Rule("5.2.3", "a stored ocean keeps its sea: liquid water, A8 when temperate, A10 when hot or past the runaway, ice-lidded (A7) when cold",
                s => s.Kind == BodyKind.Ocean && s.HasAir && T(s) >= Volatiles.BrineMinK,
                s => s.Liquid == LiquidKind.Water && (s.AirRow == AirRow.A8 || s.AirRow == AirRow.A10 || s.AirRow == AirRow.A7)),
            new Rule("5.2.6", "low-volatility melts in near-vacuum only as vent-fed ponds",
                s => !s.HasAir && Liquid(s, LiquidKind.Sulfur, LiquidKind.Magma),
                s => s.Liquid == LiquidKind.Magma ? s.MeltDayShare > 0 : s.VentPonds && s.SulfurSupply),
            new Rule("5.2.pp", "trace condensables use their partial pressure: liquid methane only at its Raoult saturation, CO2 frost in N2 air at its partial pressure",
                s => s.HasAir && (s.PhaseOf(Volatile.CH4) == Phase.Liquid || (MainGas(s) != Volatile.CO2 && s.PhaseOf(Volatile.CO2) == Phase.Ice)),
                s => (s.PhaseOf(Volatile.CH4) != Phase.Liquid || (s.MethaneSaturated && MethaneAtSaturation(s))) &&
                     (s.PhaseOf(Volatile.CO2) != Phase.Ice || MainGas(s) == Volatile.CO2 ||
                      T(s) < Saturation.SaturationK(Volatile.CO2, s.MixOf(Gas.CO2) * s.PressureKPa))),
            new Rule("5.2.airless", "airless ices follow the volatile-stability table: H2O ice under 110 K, a lag to 160 K, lost above (cold traps aside)",
                s => !s.HasAir && s.Water != WaterInventory.Dry,
                s => T(s) < Volatiles.WaterStableK ? s.PhaseOf(Volatile.H2O) == Phase.Ice
                    : T(s) < Volatiles.WaterLostK ? s.PhaseOf(Volatile.H2O) == Phase.Lag : s.PhaseOf(Volatile.H2O) == Phase.Absent),
            new Rule("5.2.effective", "effective volatile air only on airless bodies that retain N2 or CH4",
                s => s.EffectiveVolatilePressurePa > 0, s => !s.HasAir && (s.NitrogenRetained || s.MethaneRetained)),

            // ---------------------------------------------------------------- §5.1 runaway, Table A hazes, PS-17
            new Rule("5.1.runaway", "past the runaway limit (or a tidal Venus) water worlds go to steam: no water ice, liquid or water cycle outside a stored ocean (air, no collapse)",
                s => s.HasAir && Runaway(s) && s.Kind != BodyKind.Ocean && !s.MainGasCollapsed,
                s => s.PhaseOf(Volatile.H2O) != Phase.Ice && s.PhaseOf(Volatile.H2O) != Phase.Liquid && s.Liquid != LiquidKind.Water && !WaterCycle(s)),
            new Rule("TA.dust", "lifted dust only in the rows that name it (A3, A9, A16, A17): cold clear N2 (A15) stays clear",
                s => Has(s, Aerosols.Dust), s => Row(s, AirRow.A3) || Row(s, AirRow.A9) || Row(s, AirRow.A16) || Row(s, AirRow.A17)),
            new Rule("PS-17.tholin", "orange (tholin) haze only with methane, CH4/CO2 above 0.1 and no O2 (A8's rule for every row)",
                s => Has(s, Aerosols.Tholin) && s.HasAir,
                s => s.MixOf(Gas.CH4) > 0 && !Oxygen(s) && (s.MixOf(Gas.CO2) <= 0 || s.MixOf(Gas.CH4) / s.MixOf(Gas.CO2) > 0.1)),

            // ---------------------------------------------------------------- §3.3 the regime tree, PS-10, PS-12
            new Rule("3.3.wet", "the wet draw (plates about 60 %) needs water at work: the Ocean kind, or a Wet inventory in a wet row (A7 brines and ice-lidded seas, A8 open water); never A3's thin air (Mars), steam (A11) or collapse (A4, A6) worlds",
                s => true,
                s => s.PlateWater == (s.Kind == BodyKind.Ocean || (s.Water == WaterInventory.Wet && (Row(s, AirRow.A7) || Row(s, AirRow.A8))))),
            new Rule("3.3.melt", "a magma surface exactly where most of the day side is above the solidus",
                s => true, s => (s.Regime == TectonicRegime.MagmaSurface) == (s.MeltDayShare >= 0.5)),
            new Rule("3.3.ice", "icy kinds take the ice-shell regimes (IA-tidal, IA-convective, ID); rock never does",
                s => s.Regime != TectonicRegime.MagmaSurface, s => s.IsIcy == IceRegime(s.Regime)),
            new Rule("3.3.heatPipe", "rock above 1 W/m2 is a heat-pipe world; a heat pipe needs that, or 0.3 W/m2 while young",
                s => !s.IsIcy && s.Regime != TectonicRegime.MagmaSurface,
                s => (s.HeatFlowWm2 <= Regimes.HeatPipeFlowWm2 || s.Regime == TectonicRegime.HeatPipe) &&
                     (s.Regime != TectonicRegime.HeatPipe || s.HeatFlowWm2 > Regimes.HeatPipeFlowWm2 ||
                      (s.AgeGyr < Regimes.YoungHeatPipeAgeGyr && s.HeatFlowWm2 >= Regimes.YoungHeatPipeFlowWm2))),
            new Rule("3.3.deadLid", "dead is decided by heat flow at any size: rock under 0.02 W/m2 is a dead lid, and no dead lid carries 0.03 W/m2",
                s => !s.IsIcy && s.Regime != TectonicRegime.MagmaSurface && s.Regime != TectonicRegime.HeatPipe,
                s => (s.HeatFlowWm2 >= DeadLidBandLowWm2 || s.Regime == TectonicRegime.DeadLid) &&
                     (s.Regime != TectonicRegime.DeadLid || s.HeatFlowWm2 < DeadLidBandHighWm2)),
            new Rule("3.3.draw", "active rock lids follow their draw: above 500 K episodic, squishy or stagnant (no plates); with water at work never sluggish",
                s => !s.IsIcy && Drawn(s.Regime),
                s => T(s) > Regimes.HotSurfaceK
                    ? s.Regime == TectonicRegime.Episodic || s.Regime == TectonicRegime.Squishy || s.Regime == TectonicRegime.StagnantLid
                    : !s.PlateWater || s.Regime != TectonicRegime.Sluggish),
            new Rule("PS-10", "the past regime is the present one or one step hotter (DL to SL; SL to SQ, EP, SG or ML; SG to ML; SQ to EP; ID to IA-convective)",
                s => true, s => PastStep(s.Regime, s.PastRegime)),
            new Rule("PS-10.plates", "past plates (fossil ocean floors, sutures) need water then: a past mobile lid on a body that is not one now was wet in the past",
                s => s.PastRegime == TectonicRegime.MobileLid && s.Regime != TectonicRegime.MobileLid, s => s.PastWet),
            new Rule("PS-12.pastWet", "past water only where thicker air could have held it: wet now, or an old rocky body of 0.05 Earth masses or more inside the habitable zone's edges",
                s => s.PastWet,
                s => s.Water == WaterInventory.Wet ||
                     (!s.IsIcy && !Carbon(s) && s.Water != WaterInventory.Dry && s.MassEarth >= 0.05 && s.AgeGyr >= 1 &&
                      s.InsolationEarth >= Volatiles.MaxGreenhouseLimitEarth(s.HostTemperatureK) && !Runaway(s))),

            // ---------------------------------------------------------------- §5.3, §5.5, §5.6: units, ages and heat
            new Rule("PS-11", "two to five age units, oldest first, none older than the system, shares summing to 1",
                s => true, UnitsWellFormed),
            new Rule("5.6.dead", "dead bodies (DL, ID) take the system age",
                s => s.Regime == TectonicRegime.DeadLid || s.Regime == TectonicRegime.DeadIce,
                s => s.ResurfacingAgeGyr == Math.Max(s.AgeGyr, 0.01)),
            new Rule("5.6.oceanFloor", "mobile-lid ocean floors are 0.1-0.2 Gyr old (the system's age when younger)",
                s => s.Regime == TectonicRegime.MobileLid,
                s => s.ResurfacingAgeGyr <= 0.2 + 1e-12 && s.ResurfacingAgeGyr >= Math.Min(0.1, Math.Max(s.AgeGyr, 0.01)) - 1e-12),
            new Rule("5.5.volcanic", "volcanic and molten units need heat now or before: rock that is not a dead lid now and then",
                s => HasUnit(s, ResurfacingType.Volcanic) || HasUnit(s, ResurfacingType.Molten),
                s => !s.IsIcy && !(s.Regime == TectonicRegime.DeadLid && s.PastRegime == TectonicRegime.DeadLid)),
            new Rule("5.3.cryo", "cryovolcanic units (NH3-H2O or brine under an ice crust) only on icy bodies below 273 K, never on warm surfaces",
                s => HasUnit(s, ResurfacingType.Cryovolcanic), s => s.IsIcy && T(s) < Saturation.TripleK(Volatile.H2O)),
            new Rule("5.3.sediment", "sedimentary units (lakes and rivers, now or relict) only under air on bodies wet now or before",
                s => HasUnit(s, ResurfacingType.Sedimentary), s => s.HasAir && (s.Water == WaterInventory.Wet || s.PastWet)),
        });

        private static double SumOfMix(PlanetState s)
        {
            double sum = 0;
            foreach (double x in s.Mix) sum += x;
            return sum;
        }

        private static bool HasUnit(PlanetState s, ResurfacingType type)
        {
            foreach (ResurfacingType t in s.UnitTypes)
                if (t == type) return true;
            return false;
        }

        /// <summary>Rules of §5 the state cannot express yet, with the reason (they become tests in the wave that adds the field).</summary>
        public static readonly IReadOnlyList<(string Id, string Reason)> NotExpressed = Array.AsReadOnly(new[]
        {
            ("F8", "no sky colour in the state (wave 3, AtmosphereLook rules 3)"),
            ("F11", "no cyclones in the state (wave 4, SF-183)"),
            ("F13", "giants have no Table A state (Table B, GiantLook, out of scope)"),
            ("F23", "no continents or hypsometry in the state (wave 4); continents may only go where 3.3.wet puts the wet draw's plates, never on the dry draw's 1 %"),
            ("F29", "no craters or rays in the state (SF-53, SF-59)"),
            ("F30", "holds by construction: the state takes no time input"),
            ("5.2.4", "where a liquid is drawn (ocean slot or painted) is terrain work (SF-33, SF-78)"),
            ("5.2.5", "liquid colour is a look (SF-34)"),
        });
    }
}
