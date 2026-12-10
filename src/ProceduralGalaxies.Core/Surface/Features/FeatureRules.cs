using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Surface.State;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.Surface.Features
{
    /// <summary>
    /// The consistency rules of research 30 that the body character can express (W5's part of the sweep W4 did for the
    /// state in <see cref="StateRules"/>): each forbidden combination of §5.8 (F1-F30), Table A row (§5.1) and §5.2 rule that
    /// a dial touches, and the "Needs" and "With" lines of the research entries each dominant theme, palette family, mare
    /// class and relief character stands for (§4, §6.2), as a predicate over one body's state and character. The census
    /// (<see cref="FeatureCensus"/>) counts, per rule, the bodies it applies to and the bodies that break it; the tests and
    /// <c>GoldenCheck --feature-census</c> require 0 breaks on the reduced and the audit samples, for the stored character
    /// and for every theme (<see cref="Themes.Of(PlanetState)"/>) and palette (<see cref="Palettes.Allowed"/>) the body
    /// could take through a redraw or the system pass's exhaustive step.
    /// <para>The predicates restate the research's text from the state's fields, not from the code that draws the
    /// character (<see cref="Themes"/>, <see cref="Palettes"/>, <see cref="BodyCharacter"/>), so a draw that drifts from
    /// the text shows up here. The rules no dial can express are listed in <see cref="NotExpressed"/> with the reason,
    /// and the cells of the §6.1 matrix that no "Needs" line or F rule backs, which the character does not enforce, in
    /// <see cref="NotEnforced"/> (the census counts them as <c>owner.*</c> lines).</para>
    /// <para>Measurement only: nothing in generation reads this class.</para>
    /// </summary>
    public static class FeatureRules
    {
        /// <summary>The character dial a rule judges.</summary>
        public enum Dial : byte
        {
            Theme = 0,
            Palette = 1,
            Mare = 2,
            Relief = 3,
        }

        /// <summary>One rule: where it applies, and whether a body it applies to keeps it.</summary>
        public sealed class Rule
        {
            internal Rule(string id, Dial dial, string text, Func<PlanetState, BodyCharacter, bool> applies, Func<PlanetState, BodyCharacter, bool> holds)
            {
                Id = id;
                Dial = dial;
                Text = text;
                Applies = applies;
                Holds = holds;
            }

            /// <summary>The research's id ("F22", "SF-44", "PS-10"); a suffix names one part ("F22.craters").</summary>
            public string Id { get; }
            public Dial Dial { get; }
            /// <summary>The rule in a line.</summary>
            public string Text { get; }
            public Func<PlanetState, BodyCharacter, bool> Applies { get; }
            public Func<PlanetState, BodyCharacter, bool> Holds { get; }

            /// <summary>True when the rule applies to the body and its character breaks it.</summary>
            public bool Breaks(PlanetState s, BodyCharacter c) => s.HasSolidSurface && c.IsSet && Applies(s, c) && !Holds(s, c);
        }

        /// <summary>Rays fade under air above about this pressure (SF-56 "under about 1 kPa"; §6.2; F29), kPa.</summary>
        public const double RayMaxKPa = 1;
        /// <summary>An old surface: resurfaced more than this long ago (§6.1 "Old: over 3 Gyr"; SF-21), Gyr.</summary>
        public const double OldSurfaceGyr = 3;

        // ------------------------------------------------------------------ the state, restated

        private static bool Is(PlanetState s, TectonicRegime r) => s.Regime == r;

        /// <summary>Rock regimes with volcanism now (§3.3: everything hotter than a dead lid).</summary>
        public static bool ActiveRock(TectonicRegime r) =>
            r == TectonicRegime.MagmaSurface || r == TectonicRegime.HeatPipe || r == TectonicRegime.MobileLid || r == TectonicRegime.Episodic ||
            r == TectonicRegime.Squishy || r == TectonicRegime.Sluggish || r == TectonicRegime.StagnantLid;

        private static bool IceShell(TectonicRegime r) => r == TectonicRegime.IceShellTidal || r == TectonicRegime.IceShellConvective;

        private static bool HasUnit(PlanetState s, ResurfacingType t)
        {
            foreach (ResurfacingType u in s.UnitTypes)
                if (u == t) return true;
            return false;
        }

        /// <summary>
        /// SF-44 "volcanism now or in the past": rock with an active regime now or as its past regime (PS-10), or a volcanic or
        /// molten age unit (PS-11). A dead lid qualifies only when it was a stagnant lid before.
        /// </summary>
        public static bool VolcanismNowOrBefore(PlanetState s) =>
            !s.IsIcy && (ActiveRock(s.Regime) || ActiveRock(s.PastRegime) || HasUnit(s, ResurfacingType.Volcanic) || HasUnit(s, ResurfacingType.Molten));

        /// <summary>SF-104, SF-58: a dead ice shell that convected before (PS-10 "ID with past heating").</summary>
        public static bool PastIceHeat(PlanetState s) => Is(s, TectonicRegime.DeadIce) && IceShell(s.PastRegime);

        /// <summary>F23, SF-10 to SF-12 "plus water": water at work at the surface (the regime tree's wet branch, or open water).</summary>
        public static bool WaterAtWork(PlanetState s) => s.PlateWater || s.Liquid == LiquidKind.Water;

        /// <summary>F22: crater populations are not on heat-pipe or magma units, nor dense on active ice shells.</summary>
        public static bool CratersCanLead(PlanetState s) =>
            s.Regime != TectonicRegime.HeatPipe && s.Regime != TectonicRegime.MagmaSurface && !IceShell(s.Regime);

        /// <summary>SF-56: rays survive only under about 1 kPa of air (or none).</summary>
        public static bool ThinEnoughForRays(PlanetState s) => !s.HasAir || s.PressureKPa <= RayMaxKPa;

        /// <summary>F20, §5.5: volcanism on a moon needs tidal heat (at least the dead-lid flow).</summary>
        public static bool MoonVolcanismHeated(PlanetState s) => !s.IsMoon || s.TidalFluxWm2 >= Regimes.DeadLidFlowWm2;

        /// <summary>F7, PS-17: methane to make tholin (in the air, retained as ice, or present in any phase).</summary>
        public static bool MethaneSource(PlanetState s) => s.MixOf(Gas.CH4) > 0 || s.MethaneRetained || s.PhaseOf(Volatile.CH4) != Phase.Absent;

        /// <summary>F18, F25: N2 ice where it may lie (T_eq of 60 K or less; retained on airless bodies), or CH4 ice.</summary>
        public static bool VolatileIceStable(PlanetState s) =>
            (s.PhaseOf(Volatile.N2) == Phase.Ice && s.EquilibriumTempK <= StateRules.NitrogenIceMaxEquilibriumK && (s.HasAir || s.NitrogenRetained)) ||
            s.PhaseOf(Volatile.CH4) == Phase.Ice;

        private static bool Carbon(PlanetState s) => (s.Theme & SystemTheme.CarbonRich) != 0;

        private static bool Icy(PlanetState s) => s.Kind == BodyKind.Ice || s.Kind == BodyKind.IcyMoon;

        private static bool OneOf(Theme t, params Theme[] set) => Array.IndexOf(set, t) >= 0;

        private static bool Pal(BodyCharacter c, PaletteFamily p) => c.Palette == p;

        // ------------------------------------------------------------------ the rules

        /// <summary>Every rule, by dial: themes, mare, palettes, relief.</summary>
        public static readonly IReadOnlyList<Rule> All = Array.AsReadOnly(new[]
        {
            // ---------------------------------------------------------------- dominant theme (§8.2)
            new Rule("8.2.theme", Dial.Theme, "the dominant theme is one of the regime's themes (§8.2, the §3.3 regime table)",
                (s, c) => true, (s, c) => Array.IndexOf(Themes.Of(s.Regime), c.Theme) >= 0),
            new Rule("F22.craters", Dial.Theme, "impact does not lead on heat-pipe or magma units (no craters) or on active ice shells (no dense craters)",
                (s, c) => c.Theme == Theme.Impact, (s, c) => CratersCanLead(s)),
            new Rule("F22.flexing", Dial.Theme, "tidal-flexing families (lineae, cycloids, double ridges, chaos, icy plumes) lead only on IA-tidal shells",
                (s, c) => OneOf(c.Theme, Theme.Lineae, Theme.Chaos, Theme.Ridges) || (c.Theme == Theme.Plumes && Icy(s)),
                (s, c) => Is(s, TectonicRegime.IceShellTidal)),
            new Rule("F23", Dial.Theme, "continents only on ML or SQ with water at work",
                (s, c) => c.Theme == Theme.Continents,
                (s, c) => (Is(s, TectonicRegime.MobileLid) || Is(s, TectonicRegime.Squishy)) && WaterAtWork(s)),
            new Rule("SF-12", Dial.Theme, "island arcs need ML and water",
                (s, c) => c.Theme == Theme.Arcs, (s, c) => Is(s, TectonicRegime.MobileLid) && WaterAtWork(s)),
            new Rule("SF-10", Dial.Theme, "fold belts: continent-continent collisions on ML (so water, F23), or the blurred belts of a sluggish lid (§3.3)",
                (s, c) => c.Theme == Theme.Belts,
                (s, c) => (Is(s, TectonicRegime.MobileLid) && WaterAtWork(s)) || Is(s, TectonicRegime.Sluggish)),
            new Rule("SF-44.theme", Dial.Theme, "maria lead only where there was volcanism now or in the past (never on HP, where everything is lava)",
                (s, c) => c.Theme == Theme.Mare, (s, c) => VolcanismNowOrBefore(s) && !Is(s, TectonicRegime.HeatPipe)),
            new Rule("SF-104", Dial.Theme, "grooved terrain needs a large icy body: IA-convective today, or ID with past heating (PS-10)",
                (s, c) => c.Theme == Theme.Grooves, (s, c) => Icy(s) && (Is(s, TectonicRegime.IceShellConvective) || PastIceHeat(s))),
            new Rule("SF-58", Dial.Theme, "palimpsests need an icy crust with once-high heat flow (IA, or ID with PS-10)",
                (s, c) => c.Theme == Theme.Palimpsest, (s, c) => Icy(s) && (IceShell(s.Regime) || PastIceHeat(s))),
            new Rule("PS-10", Dial.Theme, "old relic terrain needs a past regime other than today's (§5.6: past regimes leave relics)",
                (s, c) => c.Theme == Theme.OldRelic, (s, c) => s.PastRegime != TectonicRegime.None && s.PastRegime != s.Regime),
            new Rule("SF-56", Dial.Theme, "rays lead only under about 1 kPa of air or none (§6.2, F29)",
                (s, c) => c.Theme == Theme.Ray, (s, c) => ThinEnoughForRays(s)),
            new Rule("SF-21", Dial.Theme, "lobate scarps lead on old rock surfaces of SL or DL bodies (excludes young units)",
                (s, c) => c.Theme == Theme.Scarp,
                (s, c) => !Icy(s) && (Is(s, TectonicRegime.DeadLid) || Is(s, TectonicRegime.StagnantLid)) && s.ResurfacingAgeGyr > OldSurfaceGyr),
            new Rule("SF-29", Dial.Theme, "a hemispheric dichotomy needs SL now or in the past",
                (s, c) => c.Theme == Theme.Dichotomy, (s, c) => !Icy(s) && (Is(s, TectonicRegime.StagnantLid) || s.PastRegime == TectonicRegime.StagnantLid)),
            new Rule("SF-22.45", Dial.Theme, "tesserae and coronae lead on EP or SQ worlds",
                (s, c) => c.Theme == Theme.Tessera || c.Theme == Theme.Corona,
                (s, c) => Is(s, TectonicRegime.Episodic) || Is(s, TectonicRegime.Squishy)),
            new Rule("5.5.heat", Dial.Theme, "no volcanic family leads without heat behind it now (shields, plains, paterae, plumes, blocks, melt, hotspots, coronae)",
                (s, c) => OneOf(c.Theme, Theme.Volcanic, Theme.Plains, Theme.Paterae, Theme.Plumes, Theme.Blocks, Theme.Melt, Theme.Hotspots, Theme.Corona),
                (s, c) => Icy(s) ? Is(s, TectonicRegime.IceShellTidal) : ActiveRock(s.Regime)),
            new Rule("F20.vents", Dial.Theme, "paterae, lava lakes and rock plumes need a heat-pipe body, and tidal heat on a moon",
                (s, c) => c.Theme == Theme.Paterae || (c.Theme == Theme.Plumes && !Icy(s)),
                (s, c) => Is(s, TectonicRegime.HeatPipe) && MoonVolcanismHeated(s)),
            new Rule("F24", Dial.Theme, "cryovolcanism only on icy kinds with an active shell",
                (s, c) => c.Theme == Theme.Cryovolcanic, (s, c) => Icy(s) && IceShell(s.Regime)),

            // ---------------------------------------------------------------- mare fraction (§8.2, SF-44)
            new Rule("8.2.mare", Dial.Mare, "the mare dial is set exactly on dead and stagnant lids",
                (s, c) => true, (s, c) => (c.Mare != MareClass.None) == (Is(s, TectonicRegime.DeadLid) || Is(s, TectonicRegime.StagnantLid))),
            new Rule("SF-44.maria", Dial.Mare, "maria (5-20 % or a mare world) only where there was volcanism now or in the past",
                (s, c) => c.Mare == MareClass.Partial || c.Mare == MareClass.MareWorld, (s, c) => VolcanismNowOrBefore(s)),
            new Rule("6.2.mareScarp", Dial.Mare, "a mare world never leads with a scarp network (strong maria anti-correlate with dense scarps)",
                (s, c) => c.Mare == MareClass.MareWorld, (s, c) => c.Theme != Theme.Scarp),

            // ---------------------------------------------------------------- palette family (§8.2, SF-133)
            new Rule("SF-133.kind", Dial.Palette, "ice families on icy kinds, rock families on rock (carbonaceous on either)",
                (s, c) => true,
                (s, c) => c.Palette == PaletteFamily.Carbonaceous ||
                          (Icy(s) == (c.Palette == PaletteFamily.CleanIce || c.Palette == PaletteFamily.DirtyIce || c.Palette == PaletteFamily.Tholin ||
                                      c.Palette == PaletteFamily.VolatileIce))),
            new Rule("SF-115", Dial.Palette, "the sulfur palette needs HP, or a volcanic SL with a sulfur supply (Table A A1 and A13: vent-fed sulfur on heated bodies)",
                (s, c) => Pal(c, PaletteFamily.Sulfurous),
                (s, c) => (Is(s, TectonicRegime.HeatPipe) || Is(s, TectonicRegime.StagnantLid)) && s.SulfurSupply),
            new Rule("F20.sulfur", Dial.Palette, "sulfur volcanism needs heat now: rock, an active regime, and tidal heat on a moon",
                (s, c) => Pal(c, PaletteFamily.Sulfurous), (s, c) => !Icy(s) && ActiveRock(s.Regime) && MoonVolcanismHeated(s)),
            new Rule("F7.sulfur", Dial.Palette, "no S8 yellows with oxygen (redox)",
                (s, c) => Pal(c, PaletteFamily.Sulfurous), (s, c) => !s.HasOxygen && s.MixOf(Gas.O2) <= 0),
            new Rule("F7.tholin", Dial.Palette, "tholin needs methane and no oxygen (redox)",
                (s, c) => Pal(c, PaletteFamily.Tholin), (s, c) => !s.HasOxygen && s.MixOf(Gas.O2) <= 0 && MethaneSource(s)),
            new Rule("F18.cleanIce", Dial.Palette, "clean water ice only where water ice is stable (airless: under 110 K; 110-160 K is a lag, §5.2)",
                (s, c) => Pal(c, PaletteFamily.CleanIce), (s, c) => s.PhaseOf(Volatile.H2O) == Phase.Ice),
            new Rule("F18.dirtyIce", Dial.Palette, "dirty water ice only where water ice or its lag lies (§5.2 volatile-stability table)",
                (s, c) => Pal(c, PaletteFamily.DirtyIce), (s, c) => s.PhaseOf(Volatile.H2O) == Phase.Ice || s.PhaseOf(Volatile.H2O) == Phase.Lag),
            new Rule("F25", Dial.Palette, "N2, CH4 and CO frosts only where that ice is stable (N2 at T_eq of 60 K or less, retained when airless)",
                (s, c) => Pal(c, PaletteFamily.VolatileIce), (s, c) => VolatileIceStable(s)),
            new Rule("F26", Dial.Palette, "a carbon-rich system keeps the carbon look: rock carbonaceous, ice carbonaceous, tholin or tinted frost, no water ice (SF-152)",
                (s, c) => Carbon(s), (s, c) => FeatureCensus.KeepsCarbonLook(s.Kind, c.Palette)),
            new Rule("SF-117", Dial.Palette, "rust (oxidised units) needs past water or oxygen, never in a carbon-rich system",
                (s, c) => Pal(c, PaletteFamily.Oxidised), (s, c) => !Carbon(s) && (s.HasOxygen || s.PastWet || s.Water == WaterInventory.Wet)),
            new Rule("SF-112", Dial.Palette, "evaporites need a liquid that dried out: past water or water now, never a permanent global sea (the Ocean kind, §5.3) or a carbon system",
                (s, c) => Pal(c, PaletteFamily.Evaporite),
                (s, c) => !Carbon(s) && s.Kind != BodyKind.Ocean && (s.PastWet || s.Liquid == LiquidKind.Water)),

            // ---------------------------------------------------------------- relief character (SF-188)
            new Rule("5.5.relief", Dial.Relief, "volcanic relief only with volcanism now (active rock regimes)",
                (s, c) => c.Relief == ReliefCharacter.Volcanic, (s, c) => !Icy(s) && ActiveRock(s.Regime)),
            new Rule("SF-188.HP", Dial.Relief, "heat-pipe relief is block mountains or volcanic (SF-23)",
                (s, c) => Is(s, TectonicRegime.HeatPipe), (s, c) => c.Relief == ReliefCharacter.Blocky || c.Relief == ReliefCharacter.Volcanic),
        });

        /// <summary>The rules no dial of the character can express, with the reason.</summary>
        public static readonly IReadOnlyList<(string Id, string Reason)> NotExpressed = Array.AsReadOnly(new[]
        {
            ("F1-F3, F5, F6, F27, §5.2 rules 1-3", "liquids, phases and collapse are the state's (StateRules); no dial paints a liquid"),
            ("F4, F9, F11, F12, F15, F16, F19, F21", "clouds, rain, rivers, dunes, cyclones and caps are features of waves 1-5, not character dials"),
            ("F8, F13, F14, F17", "sky colour, giants, aurorae and acid decks are not in the character (wave 3)"),
            ("F10", "seasons are not a dial"),
            ("F28", "life is the state's (PS-26); no dial tints life"),
            ("F29 (small craters)", "crater sizes are SF-53 and SF-59's (wave 1); the character's part is the ray theme (SF-56)"),
            ("F30", "holds by construction: the character takes no time input"),
            ("Table A clouds, liquids, sky", "the character holds no air or liquid; its palette rows are F7, F18, F25 and SF-115 (A1, A13)"),
        });

        /// <summary>
        /// Cells of the §6.1 matrix that neither a "Needs" line nor an F rule backs, which the character does not enforce (owner
        /// decisions, each with its census count <c>owner.matrix.*</c>): impact keeps leading on dead bodies whatever their air,
        /// liquids or age (the matrix's Thick X, Liq X and Young X for dense craters), because on a never-heated dead ice body it
        /// is the only theme the research allows; crater density by age and screening are SF-53 and SF-59's.
        /// </summary>
        public static readonly IReadOnlyList<(string Id, string Reason)> NotEnforced = Array.AsReadOnly(new[]
        {
            ("matrix.impactThick", "Impact under 1 MPa or more of air (Thick X for dense craters; SF-59 screening removes the small ones)"),
            ("matrix.impactLiquid", "Impact with a surface liquid now (Liq X for dense craters)"),
            ("matrix.impactYoung", "Impact in a young system (PS-28 'few craters'; SF-53 sets the density by unit age)"),
            ("matrix.tessCorLiquid", "Tessera or Corona with a surface liquid (Liq X)"),
            ("matrix.scarpLiquid", "Scarp with a surface liquid (Liq X)"),
        });

        /// <summary>Whether <paramref name="s"/> meets the §6.1 condition of the not-enforced cell <paramref name="id"/> with character <paramref name="c"/>.</summary>
        public static bool MatrixCell(string id, PlanetState s, BodyCharacter c)
        {
            bool liquid = s.Liquid != LiquidKind.None;
            switch (id)
            {
                case "matrix.impactThick": return c.Theme == Theme.Impact && s.PressureKPa >= AirTable.ThickKPa;
                case "matrix.impactLiquid": return c.Theme == Theme.Impact && liquid;
                case "matrix.impactYoung": return c.Theme == Theme.Impact && (s.Theme & SystemTheme.Young) != 0;
                case "matrix.tessCorLiquid": return (c.Theme == Theme.Tessera || c.Theme == Theme.Corona) && liquid;
                case "matrix.scarpLiquid": return c.Theme == Theme.Scarp && liquid;
                default: return false;
            }
        }
    }
}
