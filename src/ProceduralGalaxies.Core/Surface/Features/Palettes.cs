using System.Collections.Generic;
using ProceduralGalaxies.Core.Surface.State;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.Surface.Features
{
    /// <summary>
    /// The palette family dial (research 30 §8.2, SF-133): the family composition suggests ("on axis"), and the families the
    /// body's physics allows for the minority off-axis draw and for within-system redraws. A family is never allowed
    /// against the state:
    /// <list type="bullet">
    /// <item>sulfur yellows only on a heat-pipe body or a volcanic stagnant lid with a sulfur supply (SF-115 "HP, or volcanic SL
    /// with sulfur"; the supply already needs tidal heat on a moon, F20), never with oxygen (F7: S8 does not form with O2),
    /// only where sulfur lies at the surface (solid, the A13 pools or the A1 vent-fed ponds, at 700 K or less: §5.2's sulfur
    /// row) and on the heat-pipe set's ground (§6.1: no thick air or sea, a young unit, not all units old), and never beside
    /// surface water, Table A A3's brine seeps included (PS-17: SO2 and water make sulfates; surface features W7). A heat-pipe
    /// body the seeps keep from the yellows reads as rust and sulfates (<see cref="PaletteFamily.Oxidised"/>, Mars's jarosite)
    /// where rust is allowed;</item>
    /// <item>rust only with past water or oxygen (SF-117); salts only where a liquid dried out, never on the Ocean kind's
    /// permanent sea (SF-112, §5.3), and not on airless, heat-pipe or active-ice bodies (§6.1 evaporites row: Air0 X, HP X,
    /// IA X);</item>
    /// <item>tholin only with methane and without oxygen (F7);</item>
    /// <item>clean water ice only where water ice is stable, dirty ice where the ice or its lag lies (F18 and the §5.2
    /// volatile-stability table: on airless bodies 110-160 K is a sublimation lag, Callisto's dark ground);</item>
    /// <item>volatile frosts only on a body that holds N2 or CH4 ice (F25).</item>
    /// </list>
    /// <para>A carbon-rich system (PS-28) narrows the list to the carbon look (SF-152: "every rocky body in such a system
    /// takes this look"; F26: no water or white water caps): a rocky body allows only <see cref="PaletteFamily.Carbonaceous"/>,
    /// an icy body only Carbonaceous, Tholin and VolatileIce (the tinted CO, CH4 and N2 frosts) where their own gates allow
    /// them, never CleanIce or DirtyIce. The off-axis draw, the system pass's redraws and its exhaustive step all choose
    /// from this list, so siblings of a carbon system are told apart by busyness, signatures or the icy families, never by
    /// leaving the carbon look.</para>
    /// The colours are W13's; the thresholds here are taste until version 5 ships.
    /// </summary>
    public static class Palettes
    {
        /// <summary>Carbon mass fraction above which a rocky body's ground reads as carbonaceous (outer-zone and captured bodies).</summary>
        public const double CarbonaceousFraction = 0.02;
        /// <summary>Core mass fraction at or above which a rocky body reads as iron-rich.</summary>
        public const double IronRichCoreFraction = 0.5;
        /// <summary>Moons with a core fraction under this are giant-impact products (the Moon): anorthositic highlands.</summary>
        public const double ImpactMoonCoreFraction = 0.05;

        /// <summary>The family composition suggests.</summary>
        public static PaletteFamily OnAxis(PlanetState s)
        {
            bool carbonSystem = (s.Theme & SystemTheme.CarbonRich) != 0;
            if (BodyCharacter.IcyKind(s.Kind))
            {
                if (VolatileIceAllowed(s)) return PaletteFamily.VolatileIce;
                if (TholinAllowed(s) && (s.HasAir || s.MethaneRetained)) return PaletteFamily.Tholin;
                if (carbonSystem) return PaletteFamily.Carbonaceous;
                if (CleanIceAllowed(s) &&
                    (s.Regime == TectonicRegime.IceShellTidal || s.Regime == TectonicRegime.IceShellConvective || s.ResurfacingAgeGyr < 1))
                    return PaletteFamily.CleanIce;
                return DirtyIceAllowed(s) ? PaletteFamily.DirtyIce : PaletteFamily.Carbonaceous;
            }
            if (carbonSystem) return PaletteFamily.Carbonaceous; // SF-152: every rocky body of a carbon-rich system
            if (SulfurAllowed(s) && s.Regime == TectonicRegime.HeatPipe) return PaletteFamily.Sulfurous;
            if (SulfateGround(s)) return PaletteFamily.Oxidised;
            if (s.CarbonFraction > CarbonaceousFraction) return PaletteFamily.Carbonaceous;
            if (s.HasOxygen || (s.PastWet && s.Liquid == LiquidKind.None && s.Kind == BodyKind.Rocky)) return PaletteFamily.Oxidised;
            if ((s.Theme & SystemTheme.IronRich) != 0 || s.CoreMassFraction >= IronRichCoreFraction) return PaletteFamily.IronRich;
            if (s.IsMoon && s.CoreMassFraction < ImpactMoonCoreFraction && s.Kind != BodyKind.Lava) return PaletteFamily.Anorthositic;
            return PaletteFamily.Basaltic;
        }

        /// <summary>
        /// Every family the body's physics allows, in enum order; in a carbon-rich system only the carbon look's families
        /// (Carbonaceous; on icy bodies also Tholin and VolatileIce where allowed). Never empty, and always holds
        /// <see cref="OnAxis"/>.
        /// </summary>
        public static List<PaletteFamily> Allowed(PlanetState s)
        {
            var list = new List<PaletteFamily>(8);
            bool carbonSystem = (s.Theme & SystemTheme.CarbonRich) != 0;
            if (BodyCharacter.IcyKind(s.Kind))
            {
                list.Add(PaletteFamily.Carbonaceous);
                if (!carbonSystem)
                {
                    // Water ice: never in a carbon-rich system (F26); clean only where the ice is stable, dirty where it or its lag lies (F18).
                    if (CleanIceAllowed(s)) list.Add(PaletteFamily.CleanIce);
                    if (DirtyIceAllowed(s)) list.Add(PaletteFamily.DirtyIce);
                }
                if (TholinAllowed(s)) list.Add(PaletteFamily.Tholin);
                if (VolatileIceAllowed(s)) list.Add(PaletteFamily.VolatileIce);
                return list;
            }
            if (carbonSystem)
            {
                list.Add(PaletteFamily.Carbonaceous); // SF-152: graphite and tar on every rocky body
                return list;
            }
            bool water = RustWater(s);
            list.Add(PaletteFamily.Basaltic);
            if (s.Kind != BodyKind.Lava) list.Add(PaletteFamily.Anorthositic);
            list.Add(PaletteFamily.IronRich);
            list.Add(PaletteFamily.Carbonaceous);
            if (water) list.Add(PaletteFamily.Oxidised);
            if (SulfurAllowed(s)) list.Add(PaletteFamily.Sulfurous);
            if (water && s.Kind != BodyKind.Lava && s.Kind != BodyKind.Ocean && (s.PastWet || s.Liquid == LiquidKind.Water) && !Themes.Airless(s) &&
                s.Regime != TectonicRegime.HeatPipe && s.Regime != TectonicRegime.IceShellTidal && s.Regime != TectonicRegime.IceShellConvective)
                list.Add(PaletteFamily.Evaporite);
            return list;
        }

        /// <summary>The minority off-axis draw: any allowed family (the on-axis one included) for a uniform <paramref name="roll"/>.</summary>
        public static PaletteFamily OffAxis(PlanetState s, double roll) => PickOf(Allowed(s), roll, OnAxis(s));

        /// <summary>A redraw: any allowed family other than <paramref name="current"/> (the current one when it is the only one).</summary>
        public static PaletteFamily Other(PlanetState s, PaletteFamily current, double roll)
        {
            List<PaletteFamily> all = Allowed(s);
            all.Remove(current);
            return PickOf(all, roll, current);
        }

        private static PaletteFamily PickOf(List<PaletteFamily> list, double roll, PaletteFamily fallback)
        {
            if (list.Count == 0) return fallback;
            int k = (int)(roll * list.Count);
            return list[k < list.Count ? k : list.Count - 1];
        }

        /// <summary>
        /// SF-115: the sulfur palette on a heat-pipe body or a volcanic stagnant lid with a sulfur supply (the supply needs tidal
        /// heat on a moon, F20), never with oxygen (F7). The sulfur-free regimes include the other active lids (plates, episodic,
        /// squishy, sluggish) and the magma surface, which SF-115 does not list. The sulfur must lie at the surface (§5.2's
        /// sulfur row and Table A): solid sulfur, the A13 pools or the A1 vent-fed ponds, at <see cref="SulfurMaxK"/> or less
        /// (the pools' top; it boils at 718 K at 1 bar), and the ground is the heat-pipe set's (§6.1: no thick air or sea, a
        /// unit under 1 Gyr and not every unit over 3 Gyr).
        /// </summary>
        public static bool SulfurAllowed(PlanetState s) => SulfurGate(s) && s.Liquid != LiquidKind.Water;

        /// <summary>
        /// Surface features W7 (the W5 physics review's case 1): a heat-pipe body that passes the sulfur gate but has water at
        /// the surface (Table A A3's brine seeps; seas already fail the gate) where rust is allowed: its sulfur and water make
        /// sulfates and rust (PS-17, SF-117), so its on-axis family is <see cref="PaletteFamily.Oxidised"/>. Owner reading
        /// <c>owner.reading.sulfurWithSeeps</c>.
        /// </summary>
        public static bool SulfateGround(PlanetState s) =>
            s.Regime == TectonicRegime.HeatPipe && s.Liquid == LiquidKind.Water && SulfurGate(s) && RustWater(s) && !BodyCharacter.IcyKind(s.Kind) &&
            (s.Theme & SystemTheme.CarbonRich) == 0;

        /// <summary>SF-117: rust needs water now or before, or oxygen (the rock families' <see cref="PaletteFamily.Oxidised"/> gate).</summary>
        private static bool RustWater(PlanetState s) => s.HasOxygen || s.PastWet || s.Water == WaterInventory.Wet;

        /// <summary>The sulfur gate of <see cref="SulfurAllowed"/> before its water clause.</summary>
        private static bool SulfurGate(PlanetState s) =>
            s.SulfurSupply && (s.Regime == TectonicRegime.HeatPipe || s.Regime == TectonicRegime.StagnantLid) && !s.HasOxygen && s.MixOf(Gas.O2) <= 0 &&
            (s.PhaseOf(Volatile.S) == Phase.Ice || s.PhaseOf(Volatile.S) == Phase.Liquid || s.Liquid == LiquidKind.Sulfur) && s.SurfaceTemperatureK <= SulfurMaxK &&
            !Themes.ThickAir(s) && !Themes.Sea(s) && Themes.HasYoungUnit(s); // a unit under 1 Gyr: Young R, and so not every unit old (Old X)

        /// <summary>The top of the sulfur pools (SF-115, Table A A13: 390-700 K), K.</summary>
        public const double SulfurMaxK = 700;

        /// <summary>F18, §5.2: clean water ice where water ice is stable at the surface.</summary>
        private static bool CleanIceAllowed(PlanetState s) => s.PhaseOf(Volatile.H2O) == Phase.Ice;

        /// <summary>F18, §5.2: dirty water ice where the ice is stable or sublimating to its lag.</summary>
        private static bool DirtyIceAllowed(PlanetState s) => s.PhaseOf(Volatile.H2O) == Phase.Ice || s.PhaseOf(Volatile.H2O) == Phase.Lag;

        private static bool TholinAllowed(PlanetState s) =>
            !s.HasOxygen && (s.MixOf(Gas.CH4) > 0 || s.MethaneRetained || s.PhaseOf(Volatile.CH4) != Phase.Absent);

        private static bool VolatileIceAllowed(PlanetState s) => s.NitrogenRetained || s.MethaneRetained || s.PhaseOf(Volatile.N2) == Phase.Ice;
    }
}
