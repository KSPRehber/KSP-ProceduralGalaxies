using System.Collections.Generic;
using ProceduralGalaxies.Core.Surface.State;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.Surface.Features
{
    /// <summary>
    /// The palette family dial (research 30 §8.2, SF-133): the family composition suggests ("on axis"), and the families the
    /// body's physics allows for the minority off-axis draw and for within-system redraws. A family is never allowed
    /// against the state: no sulfur without a sulfur supply (F20, SF-115), no rust or salts without water or oxygen; no
    /// tholin with oxygen (F7) or without methane; no volatile frosts on a body that holds no N2 or CH4 ice (F25).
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
                if (s.Regime == TectonicRegime.IceShellTidal || s.Regime == TectonicRegime.IceShellConvective || s.ResurfacingAgeGyr < 1)
                    return PaletteFamily.CleanIce;
                return PaletteFamily.DirtyIce;
            }
            if (carbonSystem) return PaletteFamily.Carbonaceous; // SF-152: every rocky body of a carbon-rich system
            if (s.SulfurSupply && s.Regime == TectonicRegime.HeatPipe) return PaletteFamily.Sulfurous;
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
                    list.Add(PaletteFamily.CleanIce); // water ice: never in a carbon-rich system (F26)
                    list.Add(PaletteFamily.DirtyIce);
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
            bool water = s.HasOxygen || s.PastWet || s.Water == WaterInventory.Wet;
            list.Add(PaletteFamily.Basaltic);
            if (s.Kind != BodyKind.Lava) list.Add(PaletteFamily.Anorthositic);
            list.Add(PaletteFamily.IronRich);
            list.Add(PaletteFamily.Carbonaceous);
            if (water) list.Add(PaletteFamily.Oxidised);
            if (s.SulfurSupply) list.Add(PaletteFamily.Sulfurous);
            if (water && s.Kind != BodyKind.Lava && (s.PastWet || s.Liquid == LiquidKind.Water)) list.Add(PaletteFamily.Evaporite);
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

        private static bool TholinAllowed(PlanetState s) =>
            !s.HasOxygen && (s.MixOf(Gas.CH4) > 0 || s.MethaneRetained || s.PhaseOf(Volatile.CH4) != Phase.Absent);

        private static bool VolatileIceAllowed(PlanetState s) => s.NitrogenRetained || s.MethaneRetained || s.PhaseOf(Volatile.N2) == Phase.Ice;
    }
}
