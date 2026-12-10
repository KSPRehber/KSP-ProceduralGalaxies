using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Surface.State;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.Surface.Features
{
    /// <summary>
    /// The dominant themes (research 30 §8.2 "Dominant theme"; the §3.3 regime table and the §8.3 signature table for which
    /// families lead where), in two steps:
    /// <list type="number">
    /// <item>each regime's themes with weights (<see cref="Of(TectonicRegime)"/>, <see cref="Weight"/>): dead lids and dead
    /// ice weighted (impact the most common), the others even;</item>
    /// <item>the body's state then removes every theme whose family it cannot hold (<see cref="Allows"/>; research 30 §8.2
    /// combination rule 5: state, then regime, then intensities), and the theme is drawn from the rest with the weights
    /// renormalised (<see cref="Of(PlanetState)"/>, <see cref="Pick"/>).</item>
    /// </list>
    /// Each gate is every clause of the "Needs" line of the research entry the theme stands for, the F rules that forbid it,
    /// and the required, one-of and excluded cells of its §6.1 row (with the columns read as <see cref="FeatureRules"/>
    /// does):
    /// <list type="bullet">
    /// <item>Impact (dense craters, multi-ring basins; SF-53, SF-55 "an old surface"): an old unit, no thick air, no sea
    /// (§6.1 Old R, Young X, Thick X, Liq X; <see cref="Sea"/>: Table A A3's brine seeps under air too thin for open water
    /// are not a sea or lake, so Mars keeps its craters and its dichotomy at every Wet roll);</item>
    /// <item>Mare: SF-44, volcanism now or in the past (a dead lid that was a stagnant lid, PS-10, with volcanic units, PS-11);</item>
    /// <item>Grooves: SF-104 "a large icy body: IA-convective today, or ID with past heating", not on young ground, thick air
    /// or a sea (§6.1 Young X, Thick X, Liq X);</item>
    /// <item>Palimpsest: SF-58 "an icy crust, an old surface and once-high heat flow", no thick air or sea;</item>
    /// <item>OldRelic: a past regime other than today's (PS-10; §5.6 "past regimes leave relics");</item>
    /// <item>Ray: SF-56, under about 1 kPa of air (§6.2, F29), no sea (Liq X);</item>
    /// <item>Scarp: SF-21, an old surface, no sea (Old R, Young X, Liq X);</item>
    /// <item>Dichotomy: SF-29 "dry or once wet", no sea or lake now (brine seeps are not one);</item>
    /// <item>Eroded: §5.3 "smoothed, crater-poor relief: erosion by thick or wet air" (air that is thick, or holds a sea or
    /// a rain or snow cycle; a frost cycle of N2 or CO2 alone counts, an owner reading the census counts as
    /// <c>owner.reading.erodedFrost*</c>);</item>
    /// <item>Continents, Arcs, Hotspots and the mobile lid's Belts: F23, SF-10 to SF-12, water at work at the surface, and
    /// air (§6.1 plates row: Liq R, Air0 X; brine seeps are not water at work, as the regime tree reads them);</item>
    /// <item>Tessera, Corona: no sea (Liq X);</item>
    /// <item>Paterae and the heat-pipe Plumes: F20 and SF-40/SF-48, vents fed by the body's sulfur supply (tidal heat on a
    /// moon); with Blocks, no thick air or sea (the heat-pipe set's Thick X, Liq X);</item>
    /// <item>the ice-shell families (Lineae, Chaos, Ridges, icy Plumes, Cryovolcanic): a young unit, no thick air or sea
    /// (Young R, Old X, Thick X, Liq X).</item>
    /// </list>
    /// The tables themselves follow F22 and the §3.3 regime table: impact never leads on an active ice shell (no dense craters
    /// on IA units), the tidal-flexing families lead only on IA-tidal shells, SF-35 ("excludes MO") and the MO row (SF-149,
    /// SF-150) leave the magma surface its melt alone, and rifts lead on SQ (§3.3) but not EP (the chasma row's EP X; §3.3
    /// gives EP plains, coronae and tesserae). Eroded joins the dead bodies and the ice shells (§8.2 lists the DL themes as
    /// impact, mare, scarp, ray or old-relic; an owner decision, census line <c>owner.reading.erodedTheme</c>): where thick
    /// or wet air works a surface, the crater themes are excluded and erosion is what leads.
    /// <para>When the state excludes every theme of a regime the body takes the regime's documented fallback
    /// (<see cref="Fallback"/>, <see cref="FeatureRules.FallbackOf"/>): impact on DL and ID (SF-53, crater populations on
    /// every body), blocks on HP (SF-23, every HP world), hotspots on ML (SF-37, "Needs ML"). The census counts each as an
    /// owner decision (<c>owner.fallback.*</c>). <see cref="FeatureRules"/> restates every gate from the research's text, the
    /// census counts breaks, and a test holds the gates equal to the rules. Weights and gates are taste until surface
    /// version 5 ships.</para>
    /// </summary>
    public static class Themes
    {
        /// <summary>Rays fade under air above about this pressure (SF-56), kPa.</summary>
        public const double RayMaxKPa = 1;
        /// <summary>An old surface: a unit resurfaced more than this long ago (SF-21, SF-55, SF-58; §6.1 "Old: over 3 Gyr"), Gyr.</summary>
        public const double OldSurfaceGyr = 3;
        /// <summary>A young unit: resurfaced less than this long ago (§6.1 "Young: unit age under 1 Gyr"), Gyr.</summary>
        public const double YoungUnitGyr = 1;
        /// <summary>"A large icy body" (SF-104): not a small body (SF-191: real radius under about 600 km), km.</summary>
        public const double LargeIcyBodyMinKm = 600;
        /// <summary>The §6.1 "Air0" limit on the effective volatile atmosphere (§5.2), Pa.</summary>
        public const double AirlessMaxPa = 0.1;
        /// <summary>
        /// Brines under less air than this are seeps, not a sea or lake: open water needs about 3 kPa of air
        /// (<see cref="Volatiles.OpenWaterMinKPa"/>), and under it Table A's A3 holds only "dark brine seeps at 200-273 K", kPa.
        /// </summary>
        public const double SeepMaxKPa = Volatiles.OpenWaterMinKPa;

        private static readonly Theme[] DeadLid = { Theme.Impact, Theme.Mare, Theme.Scarp, Theme.Ray, Theme.OldRelic, Theme.Eroded };
        private static readonly double[] DeadLidWeights = { 0.30, 0.20, 0.15, 0.15, 0.20, 0.15 };
        private static readonly Theme[] DeadIce = { Theme.Impact, Theme.Grooves, Theme.Palimpsest, Theme.OldRelic, Theme.Ray, Theme.Eroded };
        private static readonly double[] DeadIceWeights = { 0.30, 0.20, 0.20, 0.15, 0.15, 0.15 };

        /// <summary>The themes a body of <paramref name="regime"/> can lead with, in a fixed order, before its state is read.</summary>
        public static Theme[] Of(TectonicRegime regime)
        {
            switch (regime)
            {
                case TectonicRegime.MagmaSurface: return new[] { Theme.Melt };
                case TectonicRegime.HeatPipe: return new[] { Theme.Paterae, Theme.Plumes, Theme.Blocks };
                case TectonicRegime.MobileLid: return new[] { Theme.Belts, Theme.Continents, Theme.Arcs, Theme.Hotspots };
                case TectonicRegime.Episodic: return new[] { Theme.Tessera, Theme.Corona, Theme.Plains };
                case TectonicRegime.Squishy: return new[] { Theme.Tessera, Theme.Corona, Theme.Plains, Theme.Rift };
                case TectonicRegime.Sluggish: return new[] { Theme.Belts, Theme.Rift, Theme.Volcanic, Theme.Plains };
                case TectonicRegime.StagnantLid: return new[] { Theme.Volcanic, Theme.Rift, Theme.Dichotomy, Theme.Impact };
                case TectonicRegime.DeadLid: return (Theme[])DeadLid.Clone();
                case TectonicRegime.IceShellTidal: return new[] { Theme.Lineae, Theme.Chaos, Theme.Ridges, Theme.Plumes, Theme.Eroded };
                case TectonicRegime.IceShellConvective: return new[] { Theme.Grooves, Theme.Cryovolcanic, Theme.Palimpsest, Theme.Eroded };
                case TectonicRegime.DeadIce: return (Theme[])DeadIce.Clone();
                default: return new[] { Theme.Impact };
            }
        }

        /// <summary>
        /// The theme a body of <paramref name="regime"/> leads with when its state excludes all of the regime's: impact on dead
        /// bodies (SF-53), blocks on HP (SF-23), hotspots on ML (SF-37), erosion on ice shells (§5.3), else the regime's first.
        /// </summary>
        public static Theme Fallback(TectonicRegime regime)
        {
            switch (regime)
            {
                case TectonicRegime.HeatPipe: return Theme.Blocks;
                case TectonicRegime.MobileLid: return Theme.Hotspots;
                case TectonicRegime.Episodic:
                case TectonicRegime.Squishy:
                case TectonicRegime.Sluggish: return Theme.Plains;
                case TectonicRegime.IceShellTidal:
                case TectonicRegime.IceShellConvective: return Theme.Eroded;
                default: return Of(regime)[0];
            }
        }

        /// <summary>
        /// The weight of <paramref name="theme"/> among <paramref name="regime"/>'s themes before the state's gates (0 for a
        /// theme the regime does not have): the dead lid and dead ice tables, even shares elsewhere.
        /// </summary>
        public static double Weight(TectonicRegime regime, Theme theme)
        {
            if (regime == TectonicRegime.DeadLid) return WeightIn(DeadLid, DeadLidWeights, theme);
            if (regime == TectonicRegime.DeadIce) return WeightIn(DeadIce, DeadIceWeights, theme);
            Theme[] all = Of(regime);
            return Array.IndexOf(all, theme) < 0 ? 0 : 1.0 / all.Length;
        }

        private static double WeightIn(Theme[] themes, double[] weights, Theme theme)
        {
            int i = Array.IndexOf(themes, theme);
            return i < 0 ? 0 : weights[i];
        }

        /// <summary>
        /// Whether body <paramref name="s"/> can lead with <paramref name="theme"/>: the theme is one of its regime's and the
        /// state allows the family it stands for (see the class summary for each gate and its source).
        /// </summary>
        public static bool Allows(PlanetState s, Theme theme)
        {
            if (s == null) throw new ArgumentNullException(nameof(s));
            if (Array.IndexOf(Of(s.Regime), theme) < 0) return false;
            bool thick = ThickAir(s), sea = Sea(s);
            switch (theme)
            {
                case Theme.Impact: return OldSurface(s) && !thick && !sea;
                case Theme.Mare: return MareCapable(s);
                case Theme.Grooves:
                    return (s.Regime == TectonicRegime.IceShellConvective || PastIceHeat(s)) && s.RadiusKm >= LargeIcyBodyMinKm && OldestUnitGyr(s) >= YoungUnitGyr &&
                           !thick && !sea;
                case Theme.Palimpsest: return (s.Regime == TectonicRegime.IceShellConvective || PastIceHeat(s)) && OldSurface(s) && !thick && !sea;
                case Theme.OldRelic: return s.PastRegime != TectonicRegime.None && s.PastRegime != s.Regime;
                case Theme.Ray: return (!s.HasAir || s.PressureKPa <= RayMaxKPa) && !sea;
                case Theme.Scarp: return OldSurface(s) && !sea;
                case Theme.Dichotomy: return !sea;
                case Theme.Eroded: return s.HasAir && (thick || sea || s.HasCycle);
                case Theme.Continents:
                case Theme.Arcs:
                case Theme.Hotspots: return WaterAtWork(s) && !Airless(s);
                case Theme.Belts: return s.Regime == TectonicRegime.Sluggish || (WaterAtWork(s) && !Airless(s));
                case Theme.Tessera:
                case Theme.Corona: return !sea;
                case Theme.Paterae: return s.VentPonds && !thick && !sea;
                case Theme.Plumes:
                    return s.Regime == TectonicRegime.HeatPipe ? s.VentPonds && !thick && !sea : ActiveShellGround(s) && !thick && !sea;
                case Theme.Blocks: return !thick && !sea;
                case Theme.Lineae:
                case Theme.Chaos:
                case Theme.Ridges:
                case Theme.Cryovolcanic: return ActiveShellGround(s) && !thick && !sea;
                default: return true;
            }
        }

        /// <summary>The ice-shell families' ground (§6.1 Young R, Old X): a unit under 1 Gyr.</summary>
        private static bool ActiveShellGround(PlanetState s) => YoungestUnitGyr(s) < YoungUnitGyr;

        /// <summary>The oldest age unit (PS-11), or the resurfacing age without units, Gyr.</summary>
        internal static double OldestUnitGyr(PlanetState s)
        {
            if (s.UnitAgesGyr.Count == 0) return s.ResurfacingAgeGyr;
            double a = s.UnitAgesGyr[0];
            for (int i = 1; i < s.UnitAgesGyr.Count; i++) a = Math.Max(a, s.UnitAgesGyr[i]);
            return a;
        }

        /// <summary>The youngest age unit (PS-11), or the resurfacing age without units, Gyr.</summary>
        internal static double YoungestUnitGyr(PlanetState s)
        {
            if (s.UnitAgesGyr.Count == 0) return s.ResurfacingAgeGyr;
            double a = s.UnitAgesGyr[0];
            for (int i = 1; i < s.UnitAgesGyr.Count; i++) a = Math.Min(a, s.UnitAgesGyr[i]);
            return a;
        }

        /// <summary>An old surface (SF-21, SF-55, SF-58; §6.1 "Old"): a unit over 3 Gyr.</summary>
        internal static bool OldSurface(PlanetState s) => OldestUnitGyr(s) > OldSurfaceGyr;

        /// <summary>A young unit (§6.1 "Young"): one under 1 Gyr.</summary>
        internal static bool HasYoungUnit(PlanetState s) => YoungestUnitGyr(s) < YoungUnitGyr;

        /// <summary>§6.1 "Thick": 1 MPa of air or more.</summary>
        internal static bool ThickAir(PlanetState s) => s.HasAir && s.PressureKPa >= AirTable.ThickKPa;

        /// <summary>
        /// §6.1 "Liq": a sea or lake of water, hydrocarbons, CO2 or N2 (the melts of §5.2 rule 6 are local ponds). Brines
        /// under less than <see cref="SeepMaxKPa"/> of air are seeps (<see cref="BrineSeeps"/>), not a sea or lake; brines,
        /// ammonia-water and ice-lidded seas under thicker air (Table A A7) are, and so is the Ocean kind's stored sea.
        /// </summary>
        internal static bool Sea(PlanetState s) =>
            (s.Liquid == LiquidKind.Water || s.Liquid == LiquidKind.Hydrocarbon || s.Liquid == LiquidKind.CO2 || s.Liquid == LiquidKind.N2) && !BrineSeeps(s);

        /// <summary>
        /// The body's water is brine seeping over frozen ground under air too thin for open water (Table A A3, Mars), not a
        /// sea or lake; the Ocean kind's stored sea is never seeps.
        /// </summary>
        public static bool BrineSeeps(PlanetState s) =>
            s.Liquid == LiquidKind.Water && s.LiquidIsBrine && s.Kind != BodyKind.Ocean && s.PressureKPa < SeepMaxKPa;

        /// <summary>§6.1 "Air0": no stored air and an effective volatile atmosphere under about 0.1 Pa.</summary>
        internal static bool Airless(PlanetState s) => !s.HasAir && s.EffectiveVolatilePressurePa < AirlessMaxPa;

        /// <summary>
        /// SF-44 "volcanism now or in the past": rock that is volcanically active now (the stagnant lid is the mare dial's
        /// active regime), was in its past regime (PS-10), or carries a volcanic or molten unit (PS-11). A dead lid that never left the dead
        /// lid has impact units only and no maria.
        /// </summary>
        public static bool MareCapable(PlanetState s)
        {
            if (s == null) throw new ArgumentNullException(nameof(s));
            if (s.IsIcy) return false;
            if (ActiveRock(s.Regime) || ActiveRock(s.PastRegime)) return true;
            foreach (ResurfacingType t in s.UnitTypes)
                if (t == ResurfacingType.Volcanic || t == ResurfacingType.Molten) return true;
            return false;
        }

        /// <summary>Rock regimes with volcanism (everything from the magma surface to the stagnant lid, §3.3).</summary>
        private static bool ActiveRock(TectonicRegime r) => r >= TectonicRegime.MagmaSurface && r <= TectonicRegime.StagnantLid;

        /// <summary>SF-104, SF-58: a dead ice shell that convected in the past (PS-10).</summary>
        public static bool PastIceHeat(PlanetState s) =>
            s.Regime == TectonicRegime.DeadIce && (s.PastRegime == TectonicRegime.IceShellConvective || s.PastRegime == TectonicRegime.IceShellTidal);

        /// <summary>
        /// F23, SF-10 to SF-12 "plus water": the regime tree's wet branch (PS-09), or a sea or lake of water now (brine seeps
        /// are not water at work: the regime tree reads Mars's the same way).
        /// </summary>
        public static bool WaterAtWork(PlanetState s) => s.PlateWater || (s.Liquid == LiquidKind.Water && Sea(s));

        /// <summary>
        /// The themes body <paramref name="s"/> can lead with (<see cref="Allows"/>), in the regime's order; the regime's
        /// <see cref="Fallback"/> alone when the state allows none (never empty).
        /// </summary>
        public static Theme[] Of(PlanetState s)
        {
            if (s == null) throw new ArgumentNullException(nameof(s));
            Theme[] all = Of(s.Regime);
            var list = new List<Theme>(all.Length);
            foreach (Theme t in all)
                if (Allows(s, t)) list.Add(t);
            if (list.Count == 0) list.Add(Fallback(s.Regime));
            return list.ToArray();
        }

        /// <summary>True when the state allows none of the regime's themes, so the body leads with <see cref="Fallback"/>.</summary>
        public static bool UsesFallback(PlanetState s)
        {
            foreach (Theme t in Of(s.Regime))
                if (Allows(s, t)) return false;
            return true;
        }

        /// <summary>The share of <paramref name="theme"/> among the themes body <paramref name="s"/> can lead with (0 when it cannot).</summary>
        public static double Share(PlanetState s, Theme theme)
        {
            Theme[] allowed = Of(s);
            double total = 0, mine = 0;
            foreach (Theme t in allowed)
            {
                double w = Weight(s.Regime, t);
                total += w;
                if (t == theme) mine = w;
            }
            return total <= 0 ? 0 : mine / total;
        }

        /// <summary>The theme of body <paramref name="s"/> for a uniform <paramref name="roll"/> in [0, 1): weighted over <see cref="Of(PlanetState)"/>.</summary>
        public static Theme Pick(PlanetState s, double roll)
        {
            Theme[] allowed = Of(s);
            double total = 0;
            foreach (Theme t in allowed) total += Weight(s.Regime, t);
            double u = roll * total;
            for (int i = 0; i < allowed.Length; i++)
            {
                double w = Weight(s.Regime, allowed[i]);
                if (u < w) return allowed[i];
                u -= w;
            }
            return allowed[allowed.Length - 1];
        }
    }
}
