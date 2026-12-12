using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Surface.State;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.Surface.Features
{
    /// <summary>
    /// The consistency rules of research 30 that the body character can express (W5's part of the sweep W4 did for the
    /// state in <see cref="StateRules"/>), as predicates over one body's state and character:
    /// <list type="bullet">
    /// <item>every forbidden combination of §5.8 (F1-F30), Table A row (§5.1) and §5.2 rule that a dial touches;</item>
    /// <item>every clause of the "Needs" and "With" lines of the research entries each dominant theme, palette family, mare
    /// class and relief character stands for (§4, §6.2);</item>
    /// <item>every required (R), one-of (r) and excluded (X) cell of the §6.1 row each theme and palette family stands for
    /// (<c>6.1.&lt;row&gt;.&lt;column&gt;</c>).</item>
    /// </list>
    /// The census (<see cref="FeatureCensus"/>) counts, per rule, the bodies it applies to and the bodies that break it;
    /// the tests and <c>GoldenCheck --feature-census</c> require 0 breaks on the reduced and the audit samples, for the
    /// stored character and for every theme (<see cref="Themes.Of(PlanetState)"/>) and palette
    /// (<see cref="Palettes.Allowed"/>) the body could take through a redraw or the system pass's exhaustive step.
    /// <para><b>The §6.1 columns</b>, read from the state: <b>Air0</b> (<see cref="Airless"/>) no stored air and an effective
    /// volatile atmosphere under about 0.1 Pa; <b>Thin</b> 0.1 Pa-10 kPa, stored or effective; <b>Thick</b>
    /// (<see cref="ThickAir"/>) 1 MPa or more; <b>Liq</b> (<see cref="Sea"/>) a sea or lake of water, hydrocarbons, CO2 or N2
    /// now, as Table A's liquid column has them (A4, A5, A6, A7, A8 and the stored sea of A10; not A3's "dark brine seeps",
    /// <see cref="BrineSeeps"/>, and not the magma ponds of the melt rule and sulfur pools, local melts, §5.2 rule 6, which the
    /// heat-pipe and magma rules and F22 govern: a reading listed in <see cref="NotEnforced"/>; the census checks the column
    /// against Table A's, <c>check.liqNotTableA</c>); <b>Young</b> a unit under 1 Gyr and <b>Old</b> a unit
    /// over 3 Gyr: each body has 2-5 age units (PS-11), so a feature that requires young (old) ground needs one such unit
    /// (<see cref="HasYoungUnit"/>, <see cref="OldSurface"/>) and one that excludes young (old) ground needs one that is not
    /// (<see cref="YoungSurface"/> and <see cref="AllUnitsOld"/> break it). The regime columns are ML, SL, DL, HP, EP/SQ
    /// and IA; the magma surface, the sluggish lid and dead ice have none, and there the themes follow the §3.3 regime table
    /// and their entries' "Needs" lines (readings listed in <see cref="NotEnforced"/>).</para>
    /// <para><b>Documented fallbacks.</b> Where a body's state excludes every theme of its regime, it leads with the
    /// regime's fallback (<see cref="FallbackOf"/>: the theme whose own "Needs" line the regime always meets): impact on
    /// dead lids and dead ice (SF-53, crater populations on every body), block mountains on heat-pipe bodies (SF-23,
    /// "every HP world"), hotspot chains on mobile lids (SF-37, "Needs ML"). Only the §6.1 cells marked
    /// <see cref="Rule.Waivable"/> are waived there, and only when the fallback is needed (<see cref="FallbackNeeded"/>);
    /// the census counts each waiver as <c>owner.fallback.*</c> (owner decisions, <see cref="NotEnforced"/>).</para>
    /// <para>The predicates restate the research's text from the state's fields, not from the code that draws the
    /// character (<see cref="Themes"/>, <see cref="Palettes"/>, <see cref="BodyCharacter"/>), so a draw that drifts from
    /// the text shows up here. The rules no dial can express are listed in <see cref="NotExpressed"/> with the reason.</para>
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
            internal Rule(string id, Dial dial, string text, Func<PlanetState, BodyCharacter, bool> applies, Func<PlanetState, BodyCharacter, bool> holds,
                bool waivable = false)
            {
                Id = id;
                Dial = dial;
                Text = text;
                Applies = applies;
                Holds = holds;
                Waivable = waivable;
            }

            /// <summary>The research's id ("F22", "SF-44", "PS-10", "6.1.craters.old"); a suffix names one part ("F22.craters").</summary>
            public string Id { get; }
            public Dial Dial { get; }
            /// <summary>The rule in a line.</summary>
            public string Text { get; }
            public Func<PlanetState, BodyCharacter, bool> Applies { get; }
            public Func<PlanetState, BodyCharacter, bool> Holds { get; }
            /// <summary>A §6.1 cell the regime's documented fallback may break when it is needed (<see cref="Waived"/>).</summary>
            public bool Waivable { get; }

            /// <summary>True when the rule applies to the body and its character breaks it, before any waiver.</summary>
            public bool RawBreaks(PlanetState s, BodyCharacter c) => s.HasSolidSurface && c.IsSet && Applies(s, c) && !Holds(s, c);

            /// <summary>True when the body breaks the rule and no documented fallback waives it.</summary>
            public bool Breaks(PlanetState s, BodyCharacter c) => RawBreaks(s, c) && !(Waivable && Waived(s, c));
        }

        /// <summary>
        /// A rule on one registered feature (stubs in tests and tools; real features in later waves): every body on which
        /// feature <see cref="Number"/> is eligible must keep it (the census checks eligibility, so every selection path is
        /// covered).
        /// </summary>
        public sealed class RecordRule
        {
            public RecordRule(int number, string id, string text, Func<PlanetState, bool> holds)
            {
                Number = number;
                Id = id ?? throw new ArgumentNullException(nameof(id));
                Text = text ?? throw new ArgumentNullException(nameof(text));
                Holds = holds ?? throw new ArgumentNullException(nameof(holds));
            }

            public int Number { get; }
            /// <summary>The research's id of the rule ("SF-55", "F22", "6.1.dunes.HP").</summary>
            public string Id { get; }
            public string Text { get; }
            public Func<PlanetState, bool> Holds { get; }
        }

        /// <summary>Rays fade under air above about this pressure (SF-56 "under about 1 kPa"; §6.2; F29), kPa.</summary>
        public const double RayMaxKPa = 1;
        /// <summary>An old surface: a unit resurfaced more than this long ago (§6.1 "Old: over 3 Gyr"; SF-21, SF-55, SF-58), Gyr.</summary>
        public const double OldSurfaceGyr = 3;
        /// <summary>A young unit: resurfaced less than this long ago (§6.1 "Young: unit age under 1 Gyr"), Gyr.</summary>
        public const double YoungUnitGyr = 1;
        /// <summary>The top of the §6.1 "Thin" column: about 0.1 Pa-10 kPa, stored or effective, kPa.</summary>
        public const double ThinMaxKPa = 10;
        /// <summary>A small moon or body: real radius under about this (SF-191); "a large icy body" (SF-104) is not small, km.</summary>
        public const double SmallBodyMaxKm = 600;
        /// <summary>The §6.1 "Air0" limit: an effective volatile atmosphere below about this is airless (§5.2), Pa.</summary>
        public const double AirlessMaxPa = 0.1;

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

        /// <summary>The age of the body's oldest unit (PS-11), or its resurfacing age when it has none, Gyr.</summary>
        public static double OldestUnitGyr(PlanetState s)
        {
            if (s.UnitAgesGyr.Count == 0) return s.ResurfacingAgeGyr;
            double a = s.UnitAgesGyr[0];
            for (int i = 1; i < s.UnitAgesGyr.Count; i++) a = Math.Max(a, s.UnitAgesGyr[i]);
            return a;
        }

        /// <summary>The age of the body's youngest unit (PS-11), or its resurfacing age when it has none, Gyr.</summary>
        public static double YoungestUnitGyr(PlanetState s)
        {
            if (s.UnitAgesGyr.Count == 0) return s.ResurfacingAgeGyr;
            double a = s.UnitAgesGyr[0];
            for (int i = 1; i < s.UnitAgesGyr.Count; i++) a = Math.Min(a, s.UnitAgesGyr[i]);
            return a;
        }

        /// <summary>"An old surface" (SF-21, SF-55, SF-58; §6.1 "Old"): a unit older than 3 Gyr.</summary>
        public static bool OldSurface(PlanetState s) => OldestUnitGyr(s) > OldSurfaceGyr;

        /// <summary>§6.1 "Young" everywhere: every unit under 1 Gyr (a Young-X feature has no unit to sit on).</summary>
        public static bool YoungSurface(PlanetState s) => OldestUnitGyr(s) < YoungUnitGyr;

        /// <summary>§6.1 "Young R": a unit under 1 Gyr.</summary>
        public static bool HasYoungUnit(PlanetState s) => YoungestUnitGyr(s) < YoungUnitGyr;

        /// <summary>§6.1 "Old" everywhere: every unit over 3 Gyr (an Old-X feature has no unit to sit on).</summary>
        public static bool AllUnitsOld(PlanetState s) => YoungestUnitGyr(s) > OldSurfaceGyr;

        /// <summary>§6.1 "Air0": no stored air and an effective volatile atmosphere under about 0.1 Pa (§5.2).</summary>
        public static bool Airless(PlanetState s) => !s.HasAir && s.EffectiveVolatilePressurePa < AirlessMaxPa;

        /// <summary>§6.1 "Thick": 1 MPa of air or more.</summary>
        public static bool ThickAir(PlanetState s) => s.HasAir && s.PressureKPa >= AirTable.ThickKPa;

        /// <summary>
        /// §6.1 "Liq": a sea or lake of water (the brines, ammonia-water and ice-lidded seas of Table A A7 included),
        /// hydrocarbons, CO2 or N2 at the surface now (PS-14); Table A A3's brine seeps are not one (<see cref="BrineSeeps"/>).
        /// </summary>
        public static bool Sea(PlanetState s) =>
            (s.Liquid == LiquidKind.Water || s.Liquid == LiquidKind.Hydrocarbon || s.Liquid == LiquidKind.CO2 || s.Liquid == LiquidKind.N2) && !BrineSeeps(s);

        /// <summary>
        /// Table A A3 (tenuous warm air, Mars): its liquid is "dark brine seeps at 200-273 K" over frozen ground, not a sea or
        /// lake. SF-29's "dry or once wet" and the §6.1 Liq cells read such a body as dry; the Ocean kind's stored sea is
        /// never seeps.
        /// </summary>
        public static bool BrineSeeps(PlanetState s) =>
            s.Liquid == LiquidKind.Water && s.LiquidIsBrine && s.Kind != BodyKind.Ocean && s.AirRow == AirRow.A3;

        /// <summary>
        /// §5.3 "erosion by thick or wet air": air that is thick (1 MPa or more), or wet (a sea or lake, or a rain or snow cycle,
        /// PS-16). Airless bodies keep their craters. A cycle of N2 or CO2 frost alone counts as wet (SF-02 cites PS-16 as a
        /// fluid history): an owner reading counted as <c>owner.reading.erodedFrost*</c>.
        /// </summary>
        public static bool ErodingAir(PlanetState s) => s.HasAir && (ThickAir(s) || Sea(s) || s.HasCycle);

        /// <summary>
        /// The air erodes only through a frost cycle of N2 or CO2 (no thick air, no sea or lake, no water or hydrocarbon
        /// cycle): the case of <see cref="ErodingAir"/> the owner reading <c>reading.erodedFrost</c> covers.
        /// </summary>
        public static bool FrostOnlyErosion(PlanetState s) =>
            s.HasAir && !ThickAir(s) && !Sea(s) && s.HasCycle && (s.CycleSpecies == Volatile.N2 || s.CycleSpecies == Volatile.CO2);

        /// <summary>§5.2 sulfur row, Table A A1 and A13: sulfur lies at the surface as a solid, a pool, or vent-fed ponds.</summary>
        public static bool SulfurLies(PlanetState s) =>
            s.PhaseOf(Volatile.S) == Phase.Ice || s.PhaseOf(Volatile.S) == Phase.Liquid || s.Liquid == LiquidKind.Sulfur;

        /// <summary>SF-104 "a large icy body": not a small body (real radius at least about 600 km, SF-191).</summary>
        public static bool LargeBody(PlanetState s) => s.RadiusKm >= SmallBodyMaxKm;

        /// <summary>
        /// SF-44 "volcanism now or in the past": rock with an active regime now or as its past regime (PS-10), or a volcanic or
        /// molten age unit (PS-11). A dead lid qualifies only when it was a stagnant lid before.
        /// </summary>
        public static bool VolcanismNowOrBefore(PlanetState s) =>
            !s.IsIcy && (ActiveRock(s.Regime) || ActiveRock(s.PastRegime) || HasUnit(s, ResurfacingType.Volcanic) || HasUnit(s, ResurfacingType.Molten));

        /// <summary>SF-104, SF-58: a dead ice shell that convected before (PS-10 "ID with past heating").</summary>
        public static bool PastIceHeat(PlanetState s) => Is(s, TectonicRegime.DeadIce) && IceShell(s.PastRegime);

        /// <summary>
        /// F23, SF-10 to SF-12 "plus water": water at work at the surface (the regime tree's wet branch, or a sea or lake of water
        /// now; Table A A3's brine seeps are neither, as the regime tree reads Mars).
        /// </summary>
        public static bool WaterAtWork(PlanetState s) => s.PlateWater || (s.Liquid == LiquidKind.Water && Sea(s));

        /// <summary>F22: crater populations are not on heat-pipe or magma units, nor dense on active ice shells.</summary>
        public static bool CratersCanLead(PlanetState s) =>
            s.Regime != TectonicRegime.HeatPipe && s.Regime != TectonicRegime.MagmaSurface && !IceShell(s.Regime);

        /// <summary>SF-56: rays survive only under about 1 kPa of air (or none).</summary>
        public static bool ThinEnoughForRays(PlanetState s) => !s.HasAir || s.PressureKPa <= RayMaxKPa;

        /// <summary>F29 and the §6.1 rays row's "Air0 r, Thin r": airless, or air of 10 kPa or less (small craters and secondaries).</summary>
        public static bool AirlessOrThin(PlanetState s) => !s.HasAir || s.PressureKPa <= ThinMaxKPa;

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

        /// <summary>The heat-pipe set of §6.1 (blocks, paterae, plume rings: SF-23, SF-40, SF-48) as themes of a heat-pipe body.</summary>
        private static bool HeatPipeSet(PlanetState s, BodyCharacter c) =>
            Is(s, TectonicRegime.HeatPipe) && OneOf(c.Theme, Theme.Paterae, Theme.Plumes, Theme.Blocks);

        /// <summary>The ice-shell row of §6.1 (SF-99 to SF-103, SF-105 to SF-108) as themes.</summary>
        private static bool IceShellSet(PlanetState s, BodyCharacter c) =>
            OneOf(c.Theme, Theme.Lineae, Theme.Chaos, Theme.Ridges, Theme.Cryovolcanic) || (c.Theme == Theme.Plumes && Icy(s));

        /// <summary>The plates row of §6.1 (SF-09 to SF-15, SF-27, SF-28, SF-37, SF-38, SF-187) as themes of a mobile lid.</summary>
        private static bool PlateSet(PlanetState s, BodyCharacter c) =>
            OneOf(c.Theme, Theme.Continents, Theme.Arcs, Theme.Hotspots) || (c.Theme == Theme.Belts && Is(s, TectonicRegime.MobileLid));

        // ------------------------------------------------------------------ fallbacks

        /// <summary>
        /// The theme a body of <paramref name="r"/> leads with when its state excludes every theme of its regime: the theme
        /// whose own "Needs" line the regime always meets (impact on dead bodies, SF-53; blocks on HP, SF-23; hotspots on ML,
        /// SF-37; erosion on the ice shells, which only thick air or a sea empties, §5.3).
        /// </summary>
        public static Theme FallbackOf(TectonicRegime r)
        {
            switch (r)
            {
                case TectonicRegime.MagmaSurface: return Theme.Melt;
                case TectonicRegime.HeatPipe: return Theme.Blocks;
                case TectonicRegime.MobileLid: return Theme.Hotspots;
                case TectonicRegime.Episodic:
                case TectonicRegime.Squishy:
                case TectonicRegime.Sluggish: return Theme.Plains;
                case TectonicRegime.StagnantLid: return Theme.Volcanic;
                case TectonicRegime.IceShellTidal:
                case TectonicRegime.IceShellConvective: return Theme.Eroded;
                default: return Theme.Impact;
            }
        }

        /// <summary>
        /// Whether every theme of the body's regime (<see cref="Themes.Of(TectonicRegime)"/>) breaks a theme rule before any
        /// waiver, so the body needs its regime's fallback.
        /// </summary>
        public static bool FallbackNeeded(PlanetState s)
        {
            foreach (Theme t in Themes.Of(s.Regime))
                if (!ThemeBreaksARule(s, t)) return false;
            return true;
        }

        /// <summary>Whether leading with <paramref name="t"/> breaks a theme rule on body <paramref name="s"/>, before any waiver.</summary>
        public static bool ThemeBreaksARule(PlanetState s, Theme t)
        {
            var c = new BodyCharacter(Busyness.Quiet, t, Contrast.Normal, ReliefCharacter.Rounded, PaletteFamily.Basaltic, MareClass.None, 0);
            foreach (Rule r in All)
                if (r.Dial == Dial.Theme && r.Applies(s, c) && !r.Holds(s, c)) return true;
            return false;
        }

        /// <summary>Whether <paramref name="t"/> is the one theme of the body's regime that breaks no theme rule.</summary>
        private static bool OnlyTheme(PlanetState s, Theme t)
        {
            if (ThemeBreaksARule(s, t)) return false;
            foreach (Theme other in Themes.Of(s.Regime))
                if (other != t && !ThemeBreaksARule(s, other)) return false;
            return true;
        }

        /// <summary>True when the body leads with its regime's fallback and needs it: its waivable rules are waived.</summary>
        public static bool Waived(PlanetState s, BodyCharacter c) => c.Theme == FallbackOf(s.Regime) && FallbackNeeded(s);

        // ------------------------------------------------------------------ the rules

        /// <summary>Every rule, by dial: themes, mare, palettes, relief.</summary>
        public static readonly IReadOnlyList<Rule> All = Array.AsReadOnly(new[]
        {
            // ---------------------------------------------------------------- dominant theme (§8.2): "Needs" lines and F rules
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
            new Rule("SF-37", Dial.Theme, "hotspot chains need a mobile lid (SF-09: the track is the plate's motion)",
                (s, c) => c.Theme == Theme.Hotspots, (s, c) => Is(s, TectonicRegime.MobileLid)),
            new Rule("SF-44.theme", Dial.Theme, "maria lead only where there was volcanism now or in the past (never on HP, where everything is lava)",
                (s, c) => c.Theme == Theme.Mare, (s, c) => VolcanismNowOrBefore(s) && !Is(s, TectonicRegime.HeatPipe)),
            new Rule("SF-104", Dial.Theme, "grooved terrain needs a large icy body: IA-convective today, or ID with past heating (PS-10)",
                (s, c) => c.Theme == Theme.Grooves,
                (s, c) => Icy(s) && LargeBody(s) && (Is(s, TectonicRegime.IceShellConvective) || PastIceHeat(s))),
            new Rule("SF-58", Dial.Theme, "palimpsests need an icy crust, an old surface (a unit over 3 Gyr) and once-high heat flow (IA, or ID with PS-10)",
                (s, c) => c.Theme == Theme.Palimpsest, (s, c) => Icy(s) && OldSurface(s) && (IceShell(s.Regime) || PastIceHeat(s))),
            new Rule("PS-10", Dial.Theme, "old relic terrain needs a past regime other than today's (§5.6: past regimes leave relics)",
                (s, c) => c.Theme == Theme.OldRelic, (s, c) => s.PastRegime != TectonicRegime.None && s.PastRegime != s.Regime),
            new Rule("SF-56", Dial.Theme, "rays lead only under about 1 kPa of air or none (§6.2, F29)",
                (s, c) => c.Theme == Theme.Ray, (s, c) => ThinEnoughForRays(s)),
            new Rule("SF-21", Dial.Theme, "lobate scarps lead on old rock surfaces (a unit over 3 Gyr) of SL or DL bodies (excludes young units)",
                (s, c) => c.Theme == Theme.Scarp,
                (s, c) => !Icy(s) && (Is(s, TectonicRegime.DeadLid) || Is(s, TectonicRegime.StagnantLid)) && OldSurface(s)),
            new Rule("SF-29", Dial.Theme, "a hemispheric dichotomy needs SL now or in the past",
                (s, c) => c.Theme == Theme.Dichotomy, (s, c) => !Icy(s) && (Is(s, TectonicRegime.StagnantLid) || s.PastRegime == TectonicRegime.StagnantLid)),
            new Rule("SF-29.dry", Dial.Theme, "a hemispheric dichotomy needs a dry or once-wet body: no sea or lake now (Table A A3's brine seeps are neither)",
                (s, c) => c.Theme == Theme.Dichotomy, (s, c) => !Sea(s)),
            new Rule("SF-16.17", Dial.Theme, "rifts, chasmata and graben lead where SF-16 (ML, SL, DL, ID), SF-17 (SL, ID with past heat) or §3.3 (SQ rifts, SG) put them; never on MO, HP, EP or IA",
                (s, c) => c.Theme == Theme.Rift,
                (s, c) => Is(s, TectonicRegime.MobileLid) || Is(s, TectonicRegime.StagnantLid) || Is(s, TectonicRegime.Sluggish) || Is(s, TectonicRegime.Squishy) ||
                          Is(s, TectonicRegime.DeadLid) || Is(s, TectonicRegime.DeadIce)),
            new Rule("SF-149", Dial.Theme, "melt seas and crusts need the Lava kind or a melt pond by the melt rule (SF-149, SF-150)",
                (s, c) => c.Theme == Theme.Melt, (s, c) => s.Kind == BodyKind.Lava || s.Liquid == LiquidKind.Magma || s.MeltDayShare > 0),
            new Rule("SF-22.45", Dial.Theme, "tesserae and coronae lead on EP or SQ worlds",
                (s, c) => c.Theme == Theme.Tessera || c.Theme == Theme.Corona,
                (s, c) => Is(s, TectonicRegime.Episodic) || Is(s, TectonicRegime.Squishy)),
            new Rule("SF-23", Dial.Theme, "block mountains need a heat-pipe body",
                (s, c) => c.Theme == Theme.Blocks, (s, c) => Is(s, TectonicRegime.HeatPipe)),
            new Rule("SF-35.MO", Dial.Theme, "shields, rises and calderas never lead on a magma surface (SF-35 'excludes MO'; §3.3 MO: SF-149, SF-150 only)",
                (s, c) => c.Theme == Theme.Volcanic, (s, c) => !Is(s, TectonicRegime.MagmaSurface)),
            new Rule("5.5.heat", Dial.Theme, "no volcanic family leads without heat behind it now (shields, plains, paterae, plumes, blocks, melt, hotspots, coronae)",
                (s, c) => OneOf(c.Theme, Theme.Volcanic, Theme.Plains, Theme.Paterae, Theme.Plumes, Theme.Blocks, Theme.Melt, Theme.Hotspots, Theme.Corona),
                (s, c) => Icy(s) ? Is(s, TectonicRegime.IceShellTidal) : ActiveRock(s.Regime)),
            new Rule("F20.vents", Dial.Theme, "paterae, lava lakes and rock plumes need a heat-pipe body, and tidal heat on a moon",
                (s, c) => c.Theme == Theme.Paterae || (c.Theme == Theme.Plumes && !Icy(s)),
                (s, c) => Is(s, TectonicRegime.HeatPipe) && MoonVolcanismHeated(s)),
            new Rule("F24", Dial.Theme, "cryovolcanism only on icy kinds with an active shell",
                (s, c) => c.Theme == Theme.Cryovolcanic, (s, c) => Icy(s) && IceShell(s.Regime)),
            new Rule("5.3.eroded", Dial.Theme, "smoothed, crater-poor relief needs erosion by thick or wet air (a sea, a lake or a rain or snow cycle); airless bodies keep their craters",
                (s, c) => c.Theme == Theme.Eroded, (s, c) => ErodingAir(s)),

            // ---------------------------------------------------------------- dominant theme: the §6.1 cells of each theme's row
            new Rule("6.1.craters.thick", Dial.Theme, "dense craters and multi-ring basins (impact) excluded under thick air (Thick X; SF-59 screening)",
                (s, c) => c.Theme == Theme.Impact, (s, c) => !ThickAir(s), waivable: true),
            new Rule("6.1.craters.liq", Dial.Theme, "dense craters and multi-ring basins (impact) excluded with a sea or lake (Liq X)",
                (s, c) => c.Theme == Theme.Impact, (s, c) => !Sea(s), waivable: true),
            new Rule("6.1.craters.old", Dial.Theme, "dense craters and multi-ring basins (impact) need an old unit (Old R, Young X; SF-55 'an old surface')",
                (s, c) => c.Theme == Theme.Impact, (s, c) => OldSurface(s), waivable: true),
            new Rule("6.1.scarps.liq", Dial.Theme, "lobate scarps excluded with a sea or lake (Liq X)",
                (s, c) => c.Theme == Theme.Scarp, (s, c) => !Sea(s)),
            new Rule("6.1.rays.liq", Dial.Theme, "rays excluded with a sea or lake (Liq X)",
                (s, c) => c.Theme == Theme.Ray, (s, c) => !Sea(s)),
            new Rule("6.1.rays.air", Dial.Theme, "rays need airless or thin air (Air0 r, Thin r; Thick X)",
                (s, c) => c.Theme == Theme.Ray, (s, c) => AirlessOrThin(s)),
            new Rule("6.1.tesserae.liq", Dial.Theme, "tesserae and coronae excluded with a sea or lake (Liq X)",
                (s, c) => c.Theme == Theme.Tessera || c.Theme == Theme.Corona, (s, c) => !Sea(s)),
            new Rule("6.1.tesserae.icy", Dial.Theme, "tesserae and coronae excluded on icy kinds (Icy X)",
                (s, c) => c.Theme == Theme.Tessera || c.Theme == Theme.Corona, (s, c) => !Icy(s)),
            new Rule("6.1.hpSet.thick", Dial.Theme, "the heat-pipe set (paterae, plume rings, blocks) excluded under thick air (Thick X)",
                HeatPipeSet, (s, c) => !ThickAir(s), waivable: true),
            new Rule("6.1.hpSet.liq", Dial.Theme, "the heat-pipe set excluded with a sea or lake (Liq X)",
                HeatPipeSet, (s, c) => !Sea(s), waivable: true),
            new Rule("6.1.hpSet.young", Dial.Theme, "the heat-pipe set needs young units (Young R, Old X)",
                HeatPipeSet, (s, c) => HasYoungUnit(s) && !AllUnitsOld(s)),
            new Rule("6.1.iceShell.thick", Dial.Theme, "ice-shell tectonics and cryovolcanism excluded under thick air (Thick X)",
                IceShellSet, (s, c) => !ThickAir(s)),
            new Rule("6.1.iceShell.liq", Dial.Theme, "ice-shell tectonics and cryovolcanism excluded with a sea or lake (Liq X)",
                IceShellSet, (s, c) => !Sea(s)),
            new Rule("6.1.iceShell.young", Dial.Theme, "ice-shell tectonics and cryovolcanism need a young unit (Young R, Old X)",
                IceShellSet, (s, c) => HasYoungUnit(s) && !AllUnitsOld(s)),
            new Rule("6.1.grooves.thick", Dial.Theme, "palimpsests and grooved terrain excluded under thick air (Thick X)",
                (s, c) => c.Theme == Theme.Grooves || c.Theme == Theme.Palimpsest, (s, c) => !ThickAir(s)),
            new Rule("6.1.grooves.liq", Dial.Theme, "palimpsests and grooved terrain excluded with a sea or lake (Liq X)",
                (s, c) => c.Theme == Theme.Grooves || c.Theme == Theme.Palimpsest, (s, c) => !Sea(s)),
            new Rule("6.1.grooves.young", Dial.Theme, "palimpsests and grooved terrain excluded on young ground (Young X: a unit of 1 Gyr or more)",
                (s, c) => c.Theme == Theme.Grooves || c.Theme == Theme.Palimpsest, (s, c) => !YoungSurface(s)),
            new Rule("6.1.plates.air0", Dial.Theme, "plates, belts, arcs, continents and chains excluded on airless bodies (Air0 X)",
                PlateSet, (s, c) => !Airless(s), waivable: true),
            new Rule("6.1.plates.liq", Dial.Theme, "plates, belts, arcs, continents and chains need water at work (Liq R, F23)",
                PlateSet, (s, c) => WaterAtWork(s), waivable: true),
            new Rule("6.1.plates.icy", Dial.Theme, "plates, belts, arcs, continents and chains excluded on icy kinds (Icy X)",
                PlateSet, (s, c) => !Icy(s)),
            new Rule("6.1.shields.icy", Dial.Theme, "shields, rises, the dichotomy and chasmata excluded on icy kinds (Icy X)",
                (s, c) => c.Theme == Theme.Volcanic || c.Theme == Theme.Dichotomy, (s, c) => !Icy(s)),
            new Rule("6.1.shields.regime", Dial.Theme, "shields, rises and the dichotomy excluded on ML, HP, EP/SQ and IA (X cells; SL r, DL r)",
                (s, c) => c.Theme == Theme.Volcanic || c.Theme == Theme.Dichotomy,
                (s, c) => !Is(s, TectonicRegime.MobileLid) && !Is(s, TectonicRegime.HeatPipe) && !Is(s, TectonicRegime.Episodic) && !Is(s, TectonicRegime.Squishy) &&
                          !IceShell(s.Regime)),
            new Rule("6.1.maria.regime", Dial.Theme, "maria excluded on icy kinds, HP and IA (Icy X, HP X, IA X)",
                (s, c) => c.Theme == Theme.Mare, (s, c) => !Icy(s) && !Is(s, TectonicRegime.HeatPipe) && !IceShell(s.Regime)),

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
            new Rule("5.2.sulfur", Dial.Palette, "the sulfur palette needs sulfur that lies at the surface: solid below its melting point, A13 pools at 390-700 K or vent-fed ponds (§5.2 sulfur row; boils at 718 K)",
                (s, c) => Pal(c, PaletteFamily.Sulfurous), (s, c) => SulfurLies(s) && s.SurfaceTemperatureK <= StateRules.SulfurPoolMaxK),
            new Rule("6.1.hpSet.sulfur", Dial.Palette, "the sulfur palette (heat-pipe set, SF-115) excluded under thick air or with a sea, and needs young ground (Thick X, Liq X, Young R, Old X)",
                (s, c) => Pal(c, PaletteFamily.Sulfurous), (s, c) => !ThickAir(s) && !Sea(s) && HasYoungUnit(s) && !AllUnitsOld(s)),
            // Surface features W7 (carried from the W5 physics review): Table A A3's brine seeps are water at the surface too.
            new Rule("SF-115.water", Dial.Palette, "no S8 yellows beside surface water, brine seeps included (PS-17: SO2 and water make sulfates; Table A A3's seeps, not only §6.1's seas)",
                (s, c) => Pal(c, PaletteFamily.Sulfurous), (s, c) => s.Liquid != LiquidKind.Water),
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
            new Rule("6.1.evaporites", Dial.Palette, "evaporites excluded on airless bodies, HP and IA (Air0 X, HP X, IA X)",
                (s, c) => Pal(c, PaletteFamily.Evaporite), (s, c) => !Airless(s) && !Is(s, TectonicRegime.HeatPipe) && !IceShell(s.Regime)),

            // ---------------------------------------------------------------- relief character (SF-188)
            new Rule("5.5.relief", Dial.Relief, "volcanic relief only with volcanism now (active rock regimes)",
                (s, c) => c.Relief == ReliefCharacter.Volcanic, (s, c) => !Icy(s) && ActiveRock(s.Regime)),
            new Rule("SF-35.MO.relief", Dial.Relief, "no volcanic (shield) relief on a magma surface (SF-35 'excludes MO'; SF-188 lists no MO source)",
                (s, c) => c.Relief == ReliefCharacter.Volcanic, (s, c) => !Is(s, TectonicRegime.MagmaSurface)),
            new Rule("SF-188.HP", Dial.Relief, "heat-pipe relief is block mountains or volcanic (SF-23)",
                (s, c) => Is(s, TectonicRegime.HeatPipe), (s, c) => c.Relief == ReliefCharacter.Blocky || c.Relief == ReliefCharacter.Volcanic),
        });

        /// <summary>The rules no dial of the character can express, with the reason.</summary>
        public static readonly IReadOnlyList<(string Id, string Reason)> NotExpressed = Array.AsReadOnly(new[]
        {
            ("F1-F3, F5, F6, F27, §5.2 rules 1-5", "liquids, phases and collapse are the state's (StateRules); no dial paints a liquid"),
            ("F4, F9, F11, F12, F15, F16, F19, F21", "clouds, rain, rivers, dunes, cyclones and caps are features of waves 1-5, not character dials (the stubs' dunes and caps keep F4, F9 and F19: FeatureStubs.Rules)"),
            ("F8, F13, F14, F17", "sky colour, giants, aurorae and acid decks are not in the character (wave 3)"),
            ("F10", "seasons are not a dial"),
            ("F28", "life is the state's (PS-26); no dial tints life"),
            ("F29 (small craters)", "crater sizes are SF-53 and SF-59's (wave 1); the character's part is the ray theme (SF-56, 6.1.rays.air); the stubs' small craters keep it"),
            ("F30", "holds by construction: the character takes no time input"),
            ("Table A clouds, liquids, sky", "the character holds no air or liquid; its palette rows are F7, F18, F25, SF-115 and 5.2.sulfur (A1, A13)"),
            ("§6.1 rows without a theme or palette", "screening, dunes, rivers, karst, glaciers, seasonal frost, polygons, volatile ices, hollows, two-tone, rain belts, eyeball, acid deck, tholin haze, dust storms, plumes, geysers and life are features of waves 1-5 (the stubs' dunes keep the dunes row)"),
            ("§6.1 F cells", "favoured cells weight features in selection (Eligibility.Favoured); the character's dials have no weight to favour"),
        });

        /// <summary>
        /// The owner decisions the character takes (each with its census count, <c>owner.&lt;id&gt;</c>): the documented
        /// fallbacks, which break a §6.1 cell when the state leaves the regime no other theme, and the readings of cells and
        /// lists the research leaves open.
        /// </summary>
        public static readonly IReadOnlyList<(string Id, string Reason)> NotEnforced = Array.AsReadOnly(new[]
        {
            ("fallback.DeadLid.Impact", "a dead lid whose state excludes every theme leads with impact (SF-53: crater populations on every body), breaking a 6.1.craters cell"),
            ("fallback.DeadIce.Impact", "a dead ice shell whose state excludes every theme (never heated, under dry air above 1 kPa, no unit over 3 Gyr) leads with impact (SF-53), breaking 6.1.craters.old"),
            ("fallback.HeatPipe.Blocks", "a heat-pipe body under thick air or with a sea leads with block mountains (SF-23: every HP world), breaking 6.1.hpSet.thick or .liq"),
            ("fallback.MobileLid.Hotspots", "a mobile lid without water at work or without air leads with hotspot chains (SF-37: Needs ML), breaking 6.1.plates.liq or .air0"),
            ("reading.erodedTheme", "§8.2 lists the DL themes as impact, mare, scarp, ray or old-relic; Eroded (§5.3 smoothed, crater-poor relief under thick or wet air) joins the dead bodies and the ice shells, so a body whose air or seas exclude the crater themes keeps a physical theme"),
            ("reading.meltNotLiq", "the magma ponds of the melt rule and sulfur pools are not a §6.1 'Liq' cell (local melts, §5.2 rule 6; F22 and the regimes govern them)"),
            ("reading.platesLiq", "the plates row's 'Liq R' is water at work: open water or an ice-lidded sea (PS-09), the right liquid for plates"),
            ("reading.sluggishBelts", "a sluggish lid's belts are §3.3's 'blurred belts', not SF-10's fold belts; the plates row's Liq R does not apply"),
            ("reading.sluggishVolcanic", "a sluggish lid has no §6.1 column: shields and plains follow SF-35 and SF-44 ('PS-09 active', 'volcanism now'), not the giant-shield row's SL r"),
            ("reading.plainsEPSQ", "volcanic plains on EP and SQ are §3.3's EP plains (the maria row favours EP/SQ); the maria row's SL r, DL r cells are read for the mare theme and dial"),
            ("reading.riftSQ", "rifts on SQ are §3.3's SQ rifts and SF-18's graben around coronae, not SF-17's chasma (EP/SQ X)"),
            ("reading.sulfurSL", "SF-115's Needs line adds a volcanic SL with sulfur to the heat-pipe set row's HP R"),
            ("reading.sulfurSLPlanet", "SF-115 and §5.5 gate sulfur on planets by 'lava temperatures (or a heat-pipe regime)': read as the stagnant lid's volcanism now, with no floor on the surface temperature or heat flow (counted: SL planets on the sulfur palette)"),
            ("reading.erodedFrost", "§5.3's 'thick or wet air' read to include a frost cycle of N2 or CO2 alone (SF-02 cites PS-16 as a fluid history): Eroded leads under dry, non-thick air without a sea or a water or hydrocarbon cycle"),
            ("reading.erodedFrostThin", "the erodedFrost reading under the §6.1 Thin top (under 10 kPa), the sub-case a 10 kPa floor for frost-only erosion would remove"),
            ("reading.erodedFrostThinOnly", "the erodedFrostThin bodies on which Eroded is the regime's only theme: without the reading they would lead with the documented impact fallback"),
        });

        /// <summary>Whether the owner decision <paramref name="id"/> of <see cref="NotEnforced"/> takes effect on the body.</summary>
        public static bool OwnerCase(string id, PlanetState s, BodyCharacter c)
        {
            switch (id)
            {
                case "fallback.DeadLid.Impact":
                case "fallback.DeadIce.Impact":
                case "fallback.HeatPipe.Blocks":
                case "fallback.MobileLid.Hotspots":
                    return "fallback." + s.Regime + "." + c.Theme == id && Waived(s, c);
                case "reading.erodedTheme": return c.Theme == Theme.Eroded;
                case "reading.meltNotLiq": return s.Liquid == LiquidKind.Magma || s.Liquid == LiquidKind.Sulfur;
                case "reading.platesLiq": return PlateSet(s, c) && s.PlateWater && s.Liquid != LiquidKind.Water;
                case "reading.sluggishBelts": return c.Theme == Theme.Belts && Is(s, TectonicRegime.Sluggish);
                case "reading.sluggishVolcanic": return (c.Theme == Theme.Volcanic || c.Theme == Theme.Plains) && Is(s, TectonicRegime.Sluggish);
                case "reading.plainsEPSQ": return c.Theme == Theme.Plains && (Is(s, TectonicRegime.Episodic) || Is(s, TectonicRegime.Squishy));
                case "reading.riftSQ": return c.Theme == Theme.Rift && Is(s, TectonicRegime.Squishy);
                case "reading.sulfurSL": return c.Palette == PaletteFamily.Sulfurous && Is(s, TectonicRegime.StagnantLid);
                case "reading.sulfurSLPlanet": return c.Palette == PaletteFamily.Sulfurous && Is(s, TectonicRegime.StagnantLid) && !s.IsMoon;
                case "reading.erodedFrost": return c.Theme == Theme.Eroded && FrostOnlyErosion(s);
                case "reading.erodedFrostThin": return c.Theme == Theme.Eroded && FrostOnlyErosion(s) && s.PressureKPa < ThinMaxKPa;
                case "reading.erodedFrostThinOnly":
                    return c.Theme == Theme.Eroded && FrostOnlyErosion(s) && s.PressureKPa < ThinMaxKPa && OnlyTheme(s, Theme.Eroded);
                default: return false;
            }
        }
    }
}
