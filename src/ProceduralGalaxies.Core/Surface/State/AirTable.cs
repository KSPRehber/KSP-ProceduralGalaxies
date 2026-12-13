using System;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.Surface.State
{
    /// <summary>
    /// PS-16 (condensable cycle), PS-17 (aerosols) and research 30 §5.1 Table A as data: each row is a predicate over the
    /// state, rows are evaluated in <see cref="Order"/> (collapse states first) and the first match wins. Every matching row
    /// is also recorded (<see cref="PlanetState.AirRowsMatched"/>) for the coverage test: every solid body matches at least
    /// one row. Giants have no row (they use Table B, out of scope).
    /// <para>Readings where the table's wording leaves a gap, so that the rows cover every stored state:</para>
    /// <list type="bullet">
    /// <item>A15 takes all cold N2 air that is not collapsed and not Titan-like, including methane saturated outside A5's
    /// pressure window (then shown as methane frost).</item>
    /// <item>A2's window (0.1 Pa-1 kPa, below 80 K) is the effective volatile air by construction: an ice is retained on an
    /// airless body only while its vapour pressure stays at or under 1 kPa.</item>
    /// <item>"Water" is a PS-12 inventory of <see cref="WaterInventory.Wet"/> or <see cref="WaterInventory.IceRich"/> outside
    /// carbon-rich systems (<see cref="PlanetState.HasWater"/>, F26); the stored ocean is the Ocean kind, whatever slot it
    /// is mapped into (the state never reads the pool).</item>
    /// </list>
    /// </summary>
    public static class AirTable
    {
        /// <summary>Evaluation order of the rows (research 30 §5.1).</summary>
        public static readonly AirRow[] Order =
        {
            AirRow.A14, AirRow.A4, AirRow.A6, AirRow.A1, AirRow.A2, AirRow.A5, AirRow.A15, AirRow.A3, AirRow.A11, AirRow.A12,
            AirRow.A10, AirRow.A17, AirRow.A8, AirRow.A7, AirRow.A16, AirRow.A9, AirRow.A13,
        };

        /// <summary>Thin-air window of A3, kPa.</summary>
        public const double TenuousMinKPa = 0.1, TenuousMaxKPa = 3;
        /// <summary>Thick air (A12, A17), kPa.</summary>
        public const double ThickKPa = 1000;
        /// <summary>Cold limit of the liquid-water and dry rows, K (ammonia-water eutectic).</summary>
        public const double ColdK = 176;
        /// <summary>Hot wet window of a stored sea, K (A10).</summary>
        public const double HotWetMinK = 330, HotWetMaxK = 647;
        /// <summary>Titan-like air (A5): at least 20 kPa, 75-130 K.</summary>
        public const double TitanMinKPa = 20, TitanMinK = 75, TitanMaxK = 130;

        /// <summary>True when the body meets the conditions of <paramref name="row"/>.</summary>
        public static bool Matches(AirRow row, PlanetState s)
        {
            if (!s.HasSolidSurface) return false;
            double t = s.SurfaceTemperatureK, p = s.PressureKPa;
            bool air = s.HasAir;
            bool water = s.HasWater;
            bool ocean = s.Kind == BodyKind.Ocean;
            bool n2 = air && s.MolarMass <= Volatiles.NitrogenMolarMax;
            bool co2 = air && s.MolarMass >= Volatiles.CarbonDioxideMolarMin;
            bool runaway = s.PastRunaway || s.TidalVenus;
            switch (row)
            {
                case AirRow.A14: return s.MeltDayShare > 0;
                case AirRow.A4: return n2 && s.MainGasCollapsed;
                case AirRow.A6: return co2 && s.MainGasCollapsed;
                case AirRow.A1: return !air && s.EffectiveVolatilePressurePa < Volatiles.EffectiveAirThresholdPa;
                case AirRow.A2:
                    return !air && s.EffectiveVolatilePressurePa >= Volatiles.EffectiveAirThresholdPa &&
                           s.EffectiveVolatilePressurePa <= Volatiles.MaxRetainedPressureKPa * 1000 && t < 80;
                case AirRow.A5: return n2 && !s.MainGasCollapsed && p >= TitanMinKPa && s.MethaneSaturated && t >= TitanMinK && t <= TitanMaxK;
                case AirRow.A15: return n2 && !s.MainGasCollapsed && t < ColdK;
                case AirRow.A3: return air && p >= TenuousMinKPa && p < TenuousMaxKPa && t >= 150 && t <= 300;
                case AirRow.A11:
                    return air && water && !ocean && (t >= Saturation.WaterBoilingK(p) || runaway || t > Volatiles.PaintedWaterMaxK);
                // "Zero water" is the same reading as every other row's "no water" (A9, A13, A16, A17): no water at work on
                // the surface, so a Trace inventory counts as dry here too.
                case AirRow.A12: return air && !ocean && (runaway || !water) && s.SulfurSupply && p >= ThickKPa && s.Oxidising;
                case AirRow.A10: return air && ocean && ((t >= HotWetMinK && t <= HotWetMaxK) || runaway);
                case AirRow.A17: return air && p >= ThickKPa && t >= ColdK && !water && !(s.SulfurSupply && s.Oxidising);
                case AirRow.A8: return air && water && t >= 273 && t < Saturation.WaterBoilingK(p) && !runaway;
                case AirRow.A7: return air && water && t >= ColdK && t < 273 && p >= 1;
                case AirRow.A16: return air && !water && t >= ColdK && t < 273 && p >= 3;
                case AirRow.A9: return air && !water && t >= 273 && t <= 400 && p < ThickKPa;
                case AirRow.A13: return air && !water && t > 400 && p < ThickKPa;
                default: return false;
            }
        }

        /// <summary>The first matching row in <see cref="Order"/>, or <see cref="AirRow.None"/>.</summary>
        public static AirRow Classify(PlanetState s, out AirRowSet matched)
        {
            matched = default;
            AirRow first = AirRow.None;
            foreach (AirRow row in Order)
                if (Matches(row, s))
                {
                    matched = matched.With(row);
                    if (first == AirRow.None) first = row;
                }
            return first;
        }

        /// <summary>PS-16, the Table A row, then PS-17 (the acid deck of A12 is a sulfate aerosol).</summary>
        internal static void Compute(BodyInputs i, PlanetState s)
        {
            if (!i.Body.HasSolidSurface) return;
            Cycle(s);
            s.AirRow = Classify(s, out AirRowSet matched);
            s.AirRowsMatched = matched;
            Aerosols(s);
        }

        /// <summary>
        /// PS-16: the species whose saturation curve the air crosses, rain or snow, and a strength
        /// ~ √S × (0.3 + 0.7 × share of that species' liquid) × warmth above the triple point (taste). A collapsed main gas
        /// decides first (§5.2 rule 1, A4 and A6: CO2 or N2 snow, rain over its own seas), so a collapse world never has a
        /// water cycle (F15). Water cycles wherever water is at work below its boiling point, as liquid, ice or vapour (a
        /// temperate world with air and water has a water cycle or a liquid, F21; under tenuous air the vapour makes the
        /// water-ice clouds of A3). Rain needs the species' own liquid at the surface. Seasonal CO2 frost needs the winter
        /// pole under CO2's frost point (<see cref="PlanetState.ColdPoleK"/>, F19). Airless bodies with an effective volatile
        /// atmosphere move N2 or CH4 frost between cold regions (snow).
        /// </summary>
        private static void Cycle(PlanetState s)
        {
            Volatile? species = null;
            double triple = 0;
            if (s.HasAir)
            {
                double t = s.SurfaceTemperatureK;
                Phase water = s.PhaseOf(Volatile.H2O);
                bool waterVapour = s.HasWater && water == Phase.Gas && t < Saturation.WaterBoilingK(s.PressureKPa) &&
                                   t <= Volatiles.PaintedWaterMaxK && !s.PastRunaway && !s.TidalVenus;
                if (s.MainGasCollapsed) species = s.MolarMass >= Volatiles.CarbonDioxideMolarMin ? Volatile.CO2 : Volatile.N2;
                else if (s.Liquid == LiquidKind.Water || (s.HasWater && water == Phase.Ice && t >= ColdK) || waterVapour)
                    species = Volatile.H2O;
                else if (s.MethaneSaturated) species = Volatile.CH4;
                else if (s.MolarMass >= Volatiles.CarbonDioxideMolarMin && s.ColdPoleK < Saturation.SaturationK(Volatile.CO2, s.PressureKPa))
                    species = Volatile.CO2;  // seasonal CO2 frost at the cold pole (Mars)
            }
            else if (s.EffectiveVolatilePressurePa >= Volatiles.EffectiveAirThresholdPa)
                species = s.NitrogenRetained ? Volatile.N2 : Volatile.CH4;

            s.HasCycle = species.HasValue;
            if (!species.HasValue)
            {
                s.Precipitation = Precipitation.None;
                s.CycleStrength = 0;
                return;
            }
            Volatile v = species.Value;
            triple = Saturation.TripleK(v);
            s.CycleSpecies = v;
            bool ownLiquid = LiquidOf(v) != LiquidKind.None && s.Liquid == LiquidOf(v);
            s.Precipitation = s.HasAir && s.SurfaceTemperatureK >= triple && ownLiquid ? Precipitation.Rain : Precipitation.Snow;
            double warmth = DetMath.Clamp((s.SurfaceTemperatureK - triple) / 50 + 0.5, 0, 1);
            double share = ownLiquid ? Math.Min(1, s.LiquidCoverage) : 0;
            s.CycleStrength = DetMath.Clamp(DetMath.Sqrt(Math.Max(s.InsolationEarth, 0)) * (0.3 + 0.7 * share) * warmth, 0, 1);
        }

        /// <summary>
        /// The Table A rows whose clouds or sky name dust (A3 butterscotch dusty, A9 and A16 dust tint, A17 dusty if windy):
        /// lifted dust appears only there, so cold clear N2 air (A15) stays clear.
        /// </summary>
        public static readonly AirRowSet DustRows = new AirRowSet(0).With(AirRow.A3).With(AirRow.A9).With(AirRow.A16).With(AirRow.A17);

        /// <summary>The surface liquid a cycle species rains into (ethane pools with methane; sulfur and magma have no cycle).</summary>
        public static LiquidKind LiquidOf(Volatile v) => v switch
        {
            Volatile.H2O => LiquidKind.Water,
            Volatile.CO2 => LiquidKind.CO2,
            Volatile.N2 => LiquidKind.N2,
            Volatile.CH4 or Volatile.C2H6 => LiquidKind.Hydrocarbon,
            _ => LiquidKind.None,
        };

        /// <summary>
        /// PS-17: tholin (CH4 with UV, CH4/CO2 above about 0.1, no O2) [A16]; sulfate (SO2 and water in oxidising air, and the
        /// acid deck of A12, which needs only Venus's trace of water vapour); S8 (reducing air or strong volcanism, never with
        /// O2) [A17]; dust (thin to moderate dry air, in the rows that name it, <see cref="DustRows"/>). Oxygen is the stored flag or O2 in the mix, so the redox gates of F7
        /// never read a mix that disagrees with the stored air. Tholin depth is continuous in CH4 × UV / g, calibrated so
        /// Titan's inputs give about 4.
        /// </summary>
        private static void Aerosols(PlanetState s)
        {
            Aerosols a = State.Aerosols.None;
            double ch4 = s.MixOf(Gas.CH4), co2 = s.MixOf(Gas.CO2);
            bool o2 = s.HasOxygen || s.MixOf(Gas.O2) > 0;
            double haze = 0;
            if (s.HasAir && ch4 > 0 && !o2 && (co2 <= 0 || ch4 / co2 > 0.1))
            {
                a |= State.Aerosols.Tholin;
                double uv = DetMath.Clamp(s.HostTemperatureK / 5772, 0.3, 2);
                haze = 4 * (ch4 / 0.057) * DetMath.Sqrt(Math.Max(s.InsolationEarth, 0) / 0.011) * uv * uv * (1.35 / Math.Max(s.GravityMs2, 0.05));
            }
            else if (!s.HasAir && s.MethaneRetained && s.EffectiveVolatilePressurePa >= Volatiles.EffectiveAirThresholdPa)
            {
                a |= State.Aerosols.Tholin;
                haze = 0.01 * DetMath.Sqrt(Math.Max(s.InsolationEarth, 0) / 0.0006);  // thin layered haze (Pluto)
            }
            if (s.HasAir && s.SulfurSupply && s.Oxidising && (s.HasWater || s.AirRow == AirRow.A12)) a |= State.Aerosols.Sulfate;
            if (s.HasAir && s.SulfurSupply && (!s.Oxidising || s.Regime == TectonicRegime.HeatPipe || s.Regime == TectonicRegime.MagmaSurface) && !o2)
                a |= State.Aerosols.S8;
            if (s.HasAir && s.PressureKPa < 100 && s.Water != WaterInventory.Wet && s.Liquid == LiquidKind.None &&
                s.SurfaceTemperatureK >= 150 && s.SurfaceTemperatureK < 1000 && DustRows.Contains(s.AirRow))
                a |= State.Aerosols.Dust;
            s.Aerosols = a;
            s.HazeOpticalDepth = DetMath.Clamp(haze, 0, 10);
        }
    }
}
