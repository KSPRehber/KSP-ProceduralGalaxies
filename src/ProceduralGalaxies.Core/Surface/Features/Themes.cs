using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Surface.State;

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
    /// Each gate is the "Needs" line of the research entry the theme stands for, or the F rule that forbids it:
    /// <list type="bullet">
    /// <item>Mare: SF-44, volcanism now or in the past (a dead lid that was a stagnant lid, PS-10, with volcanic units, PS-11);</item>
    /// <item>Grooves and Palimpsest: SF-104 and SF-58, IA-convective, or dead ice with past heating (PS-10);</item>
    /// <item>OldRelic: a past regime other than today's (PS-10; §5.6 "past regimes leave relics");</item>
    /// <item>Ray: SF-56, under about 1 kPa of air (§6.2, F29);</item>
    /// <item>Scarp: SF-21, an old surface (over 3 Gyr, §6.1 "Old"; "excludes young units");</item>
    /// <item>Continents, Arcs and the mobile lid's Belts: F23, SF-10 to SF-12, water at work at the surface;</item>
    /// <item>Paterae and the heat-pipe Plumes: F20 and SF-40/SF-48, vents fed by the body's sulfur supply (tidal heat on a moon).</item>
    /// </list>
    /// F22 shapes the tables themselves: impact never leads on an active ice shell (no dense craters on IA units) and the
    /// tidal-flexing families (lineae, double ridges, chaos) lead only on IA-tidal shells, so the convective shell leads with
    /// grooves, cryovolcanism or palimpsests (the §3.3 row: grooved terrain, cryolava, cryovolcanic domes, relaxed craters).
    /// Rays are a dead-ice theme too (SF-189: "a signature on DL and ID bodies"). Every regime keeps one theme no state can
    /// remove (impact on DL and ID, volcanic on SL, hotspots on ML, the rest ungated), so a body always has one.
    /// <para><see cref="FeatureRules"/> restates every gate from the research's text and the census counts breaks; the §6.1
    /// cells no "Needs" line backs (impact under thick air, with liquids or in young systems) are left to the owner
    /// (<see cref="FeatureRules.NotEnforced"/>). Weights and gates are taste until surface version 5 ships.</para>
    /// </summary>
    public static class Themes
    {
        /// <summary>Rays fade under air above about this pressure (SF-56), kPa.</summary>
        public const double RayMaxKPa = 1;
        /// <summary>Lobate scarps need a surface resurfaced more than this long ago (SF-21; §6.1 "Old: over 3 Gyr"), Gyr.</summary>
        public const double ScarpMinAgeGyr = 3;

        private static readonly Theme[] DeadLid = { Theme.Impact, Theme.Mare, Theme.Scarp, Theme.Ray, Theme.OldRelic };
        private static readonly double[] DeadLidWeights = { 0.30, 0.20, 0.15, 0.15, 0.20 };
        private static readonly Theme[] DeadIce = { Theme.Impact, Theme.Grooves, Theme.Palimpsest, Theme.OldRelic, Theme.Ray };
        private static readonly double[] DeadIceWeights = { 0.30, 0.20, 0.20, 0.15, 0.15 };

        /// <summary>The themes a body of <paramref name="regime"/> can lead with, in a fixed order, before its state is read.</summary>
        public static Theme[] Of(TectonicRegime regime)
        {
            switch (regime)
            {
                case TectonicRegime.MagmaSurface: return new[] { Theme.Melt, Theme.Volcanic };
                case TectonicRegime.HeatPipe: return new[] { Theme.Paterae, Theme.Plumes, Theme.Blocks };
                case TectonicRegime.MobileLid: return new[] { Theme.Belts, Theme.Continents, Theme.Arcs, Theme.Hotspots };
                case TectonicRegime.Episodic:
                case TectonicRegime.Squishy: return new[] { Theme.Tessera, Theme.Corona, Theme.Plains, Theme.Rift };
                case TectonicRegime.Sluggish: return new[] { Theme.Belts, Theme.Rift, Theme.Volcanic, Theme.Plains };
                case TectonicRegime.StagnantLid: return new[] { Theme.Volcanic, Theme.Rift, Theme.Dichotomy, Theme.Impact };
                case TectonicRegime.DeadLid: return (Theme[])DeadLid.Clone();
                case TectonicRegime.IceShellTidal: return new[] { Theme.Lineae, Theme.Chaos, Theme.Ridges, Theme.Plumes };
                case TectonicRegime.IceShellConvective: return new[] { Theme.Grooves, Theme.Cryovolcanic, Theme.Palimpsest };
                case TectonicRegime.DeadIce: return (Theme[])DeadIce.Clone();
                default: return new[] { Theme.Impact };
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
            switch (theme)
            {
                case Theme.Mare: return MareCapable(s);
                case Theme.Grooves:
                case Theme.Palimpsest: return s.Regime == TectonicRegime.IceShellConvective || PastIceHeat(s);
                case Theme.OldRelic: return s.PastRegime != TectonicRegime.None && s.PastRegime != s.Regime;
                case Theme.Ray: return !s.HasAir || s.PressureKPa <= RayMaxKPa;
                case Theme.Scarp: return s.ResurfacingAgeGyr > ScarpMinAgeGyr;
                case Theme.Continents:
                case Theme.Arcs: return WaterAtWork(s);
                case Theme.Belts: return s.Regime != TectonicRegime.MobileLid || WaterAtWork(s);
                case Theme.Paterae: return s.VentPonds;
                case Theme.Plumes: return s.Regime != TectonicRegime.HeatPipe || s.VentPonds;
                default: return true;
            }
        }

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

        /// <summary>F23, SF-10 to SF-12 "plus water": the regime tree's wet branch (PS-09) or open water now.</summary>
        public static bool WaterAtWork(PlanetState s) => s.PlateWater || s.Liquid == LiquidKind.Water;

        /// <summary>The themes body <paramref name="s"/> can lead with (<see cref="Allows"/>), in the regime's order; never empty.</summary>
        public static Theme[] Of(PlanetState s)
        {
            if (s == null) throw new ArgumentNullException(nameof(s));
            Theme[] all = Of(s.Regime);
            var list = new List<Theme>(all.Length);
            foreach (Theme t in all)
                if (Allows(s, t)) list.Add(t);
            if (list.Count == 0) list.Add(all[0]); // never met on the samples (each regime keeps an ungated theme); FeatureRules would flag it
            return list.ToArray();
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
