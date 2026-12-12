using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Surface.Features;
using ProceduralGalaxies.Core.Surface.State;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.Surface.Rules
{
    /// <summary>
    /// The forbidden combinations of research 30 §5.8 at the look level (surface features W7): what a body shows
    /// (<see cref="LookFacts"/>: its stored surface, cloud layer, ground families and sky) judged against what it is (the
    /// planet state). The state's own rules are <see cref="StateRules"/> and the character's are <see cref="FeatureRules"/>;
    /// these are the third layer, and the one the 2026-12-09 audit measured. Versions 1-4 never read the state, so they
    /// break these rules at the rates <see cref="RuleCheck"/> records as the version 4 baseline; from version 5 each rule's
    /// count is a target (W9: F18, F20 and F25 at 0). Thresholds come from the research unless marked as a reading.
    /// </summary>
    public static class LookRules
    {
        /// <summary>One look rule: where it applies and what must hold there.</summary>
        public sealed class Rule
        {
            internal Rule(string id, string text, Func<LookFacts, PlanetState, bool> applies, Func<LookFacts, PlanetState, bool> holds)
            {
                Id = id;
                Text = text;
                Applies = applies;
                Holds = holds;
            }

            /// <summary>The rule's id: the §5.8 F number (or TA for Table A), a dot and the look it judges.</summary>
            public string Id { get; }
            public string Text { get; }
            public Func<LookFacts, PlanetState, bool> Applies { get; }
            public Func<LookFacts, PlanetState, bool> Holds { get; }

            /// <summary>The F number or table the rule belongs to ("F18", "TA").</summary>
            public string Group => Id.IndexOf('.') < 0 ? Id : Id.Substring(0, Id.IndexOf('.'));

            /// <summary>Whether a solid body breaks the rule.</summary>
            public bool Breaks(LookFacts f, PlanetState s) => s.HasSolidSurface && Applies(f, s) && !Holds(f, s);

            public override string ToString() => Id + ": " + Text;
        }

        /// <summary>
        /// The air at which wind moves sand: Mars's dunes move at about 0.6 kPa (research 30 SF-63, SF-64: the impact
        /// threshold is about 0.1 of the fluid one on Mars). Reading: the research names Mars, not a number; owner decision
        /// <c>owner.duneThreshold</c> (the audit flagged dunes under 1 kPa).
        /// </summary>
        public const double SandMinKPa = 0.6;

        /// <summary>F6: liquid-droplet clouds need part of the column at or above about 233 K.</summary>
        public const double DropletMinK = 233;

        /// <summary>
        /// F12 reading: "many narrow bands" is a cloud layer whose latitude belts weigh 0.5 or more (<see cref="CloudLook.Banding"/>;
        /// today's belts are fixed at about three per hemisphere). Taste.
        /// </summary>
        public const double StrongBanding = 0.5;

        /// <summary>F2, Table A A10: the hot-wet overcast covers 70-100 %.</summary>
        public const double OvercastMinCover = 0.7;

        /// <summary>F8 reading: a sky is a blue Rayleigh sky when blue leads red by 15 % and leads green.</summary>
        public static bool BlueSky(SurfaceColor c) => c.B > 1.15 * c.R && c.B > c.G;

        private static bool Row(PlanetState s, AirRow r) => s.AirRow == r;
        private static bool IceShell(TectonicRegime r) => r == TectonicRegime.IceShellTidal || r == TectonicRegime.IceShellConvective;
        private static bool Carbon(PlanetState s) => (s.Theme & SystemTheme.CarbonRich) != 0;
        private static bool IceOrLag(PlanetState s, Volatile v) => s.PhaseOf(v) == Phase.Ice || s.PhaseOf(v) == Phase.Lag;

        /// <summary>
        /// F18, F19: water ice can lie on the ground: water ice or its lag (§5.2's stability table), a cold trap, or water at
        /// the surface whose winter cold pole freezes (mountain snow and caps on a wet world).
        /// <para>Owner reading <c>owner.reading.waterIceLag</c> (surface features W7 default): the ground families are untinted
        /// textures, so water-ice and snow ground pass on a sublimation lag (airless 110-160 K, Callisto's dark lag with bright
        /// ice on its peaks); the colour is the palette's, and the character layer keeps clean ice to stable ice
        /// (FeatureRules F18.cleanIce). This is looser than the character layer: snow ("wind-cut ridges") on an airless lag
        /// has neither fresh ice nor wind. <see cref="RuleCheck"/> reports what the stricter reading (snow and fresh ice only on
        /// stable ice) would add as <c>info.waterIceOnLag</c> (<see cref="WaterIceOnLagOnly"/>).</para>
        /// </summary>
        public static bool WaterIceCanLie(PlanetState s) =>
            IceOrLag(s, Volatile.H2O) || s.ColdTrapIce || (s.PhaseOf(Volatile.H2O) == Phase.Liquid && s.ColdPoleK < Saturation.TripleK(Volatile.H2O));

        /// <summary>
        /// A body showing water-ice or snow ground that <see cref="WaterIceCanLie"/> allows only through a sublimation lag (no
        /// stable water ice, no cold trap, no freezing pole): the bodies <c>owner.reading.waterIceLag</c> lets through.
        /// </summary>
        public static bool WaterIceOnLagOnly(LookFacts f, PlanetState s) =>
            (f.Shows(GroundFamily.WaterIce) || f.Shows(GroundFamily.Snow)) && s.PhaseOf(Volatile.H2O) == Phase.Lag && !s.ColdTrapIce;

        /// <summary>F19: some cap-forming ice is stable at the cold pole (water as <see cref="WaterIceCanLie"/>; CO2, N2, CH4, NH3 or SO2 ice).</summary>
        public static bool CapIceStable(PlanetState s) =>
            WaterIceCanLie(s) || IceOrLag(s, Volatile.CO2) || IceOrLag(s, Volatile.N2) || IceOrLag(s, Volatile.CH4) || IceOrLag(s, Volatile.NH3) ||
            IceOrLag(s, Volatile.SO2);

        /// <summary>
        /// F20, §5.5: heat for lava and sulfur volcanism: rock (not icy) with an active regime, tidally heated if a moon. Heat
        /// only: §5.5 rule 1's sulfur gate on planets (lava temperatures or a heat-pipe regime) is F20.sulfurStyle's.
        /// </summary>
        public static bool VolcanicHeat(PlanetState s) => !s.IsIcy && FeatureRules.MoonVolcanismHeated(s) && FeatureRules.ActiveRock(s.Regime);

        /// <summary>F12: a slow rotator (Hadley cell past 60 degrees, or under 1.25 jets), as <see cref="StateRules"/> reads it.</summary>
        public static bool SlowRotator(PlanetState s) => s.HasAir && (s.HadleyEdgeDeg >= 60 || s.JetNumber < 1.25);

        /// <summary>The look rules, in §5.8 order, then Table A.</summary>
        public static readonly IReadOnlyList<Rule> All = Array.AsReadOnly(new[]
        {
            // The version 4 count (109, the audit's "ocean T out") is a baseline, not a target, until W33 draws the A7 ice lid
            // (LookFacts.OceanIceLid): §5.2 rule 3 keeps a cold stored sea's KSP ocean, so the count falls through the lid,
            // never by dropping the ocean.
            new Rule("F1.ocean", "a KSP ocean shows open water only where the state has liquid water in an open-water row (A8, or A10's stored hot ocean); a cold stored sea (A7) keeps its KSP ocean under an ice lid (§5.2 rule 3); other liquids and dry bodies show none. The version 4 count is a baseline until a wave draws the lid (W33)",
                (f, s) => f.Ocean,
                (f, s) => s.Liquid == LiquidKind.Water && (Row(s, AirRow.A8) || Row(s, AirRow.A10) || (Row(s, AirRow.A7) && f.OceanIceLid))),
            new Rule("F2.overcast", "a stored ocean past the runaway or at 330-647 K (A10, the KSP-ocean compromise) shows only under its 70-100 % overcast",
                (f, s) => f.Ocean && Row(s, AirRow.A10), (f, s) => f.Cloud == CloudKind.Deck || (f.Cloud == CloudKind.Wet && f.CloudCover >= OvercastMinCover)),
            new Rule("F4.clouds", "no cloud layer on airless bodies",
                (f, s) => !f.HasAir, (f, s) => f.Cloud == null),
            new Rule("F4.dunes", "dune fields on bodies without stored air only as sublimation dunes, with effective volatile air of 0.1 Pa or more",
                (f, s) => f.DuneFields > 0 && !f.HasAir, (f, s) => s.EffectiveVolatilePressurePa >= Volatiles.EffectiveAirThresholdPa),
            new Rule("SF-63.dunes", "dune fields need air that moves sand (Mars's, about 0.6 kPa) or are sublimation dunes over stable N2 or CH4 ice",
                (f, s) => f.DuneFields > 0 && f.HasAir, (f, s) => f.PressureKPa >= SandMinKPa || FeatureRules.VolatileIceStable(s)),
            new Rule("F5", "no opaque deck or haze under 3 kPa",
                (f, s) => f.Cloud == CloudKind.Deck || f.Cloud == CloudKind.Haze, (f, s) => f.PressureKPa >= StateRules.DeckMinKPa),
            new Rule("F6.wet", "no liquid-droplet (wet) clouds where the surface is below about 233 K",
                (f, s) => f.Cloud == CloudKind.Wet, (f, s) => s.SurfaceTemperatureK >= DropletMinK),
            new Rule("F7.haze", "the orange tholin haze only with tholin in the air (a methane source) and no oxygen (PS-17)",
                (f, s) => f.Cloud == CloudKind.Haze, (f, s) => !s.HasOxygen && !f.Oxygen && (s.Aerosols & Aerosols.Tholin) != 0),
            new Rule("F8.sky", "no blue Rayleigh sky under a full deck or haze",
                (f, s) => f.CloudFullCover && f.Sky.HasValue, (f, s) => !BlueSky(f.Sky!.Value)),
            new Rule("F9.dunes", "no dunes on a body without dry ground: a KSP ocean, or the Ocean kind's sea (open, overcast or ice-lidded). Reading: lakes, seeps and partial seas leave dry ground (Titan's dunes lie beside its lakes, Earth's beside its oceans)",
                (f, s) => f.DuneFields > 0, (f, s) => !f.Ocean && s.Kind != BodyKind.Ocean),
            new Rule("F12.belts", "no strong latitude belts of cloud on slow rotators (Hadley cell past 60 degrees, or under 1.25 jets)",
                (f, s) => f.Cloud != null && SlowRotator(s), (f, s) => f.CloudBanding < StrongBanding),
            new Rule("F15.water", "no water ocean or wet clouds on Titan-like, collapse or Venus-like worlds (A4, A5, A6, A12)",
                (f, s) => f.Ocean || f.Cloud == CloudKind.Wet,
                (f, s) => !Row(s, AirRow.A4) && !Row(s, AirRow.A5) && !Row(s, AirRow.A6) && !Row(s, AirRow.A12)),
            new Rule("F17.deck", "a full deck only where Table A puts one: steam (A11), the acid deck (A12) or the hot-wet overcast (A10)",
                (f, s) => f.Cloud == CloudKind.Deck, (f, s) => Row(s, AirRow.A10) || Row(s, AirRow.A11) || Row(s, AirRow.A12)),
            new Rule("F18.nitrogenFrost", "nitrogen-frost ground only where N2 or CH4 ice is stable (T_eq of 60 K or less, N2 retained)",
                (f, s) => f.Shows(GroundFamily.NitrogenFrost), (f, s) => FeatureRules.VolatileIceStable(s)),
            new Rule("F18.waterIce", "water-ice or snow ground only where water ice can lie (ice or lag, a cold trap, or a freezing cold pole on a wet world). Owner reading owner.reading.waterIceLag: a lag passes (untinted textures; clean ice is the character layer's F18.cleanIce); info.waterIceOnLag counts what a stricter rule would add",
                (f, s) => f.Shows(GroundFamily.WaterIce) || f.Shows(GroundFamily.Snow), (f, s) => WaterIceCanLie(s)),
            new Rule("F19.caps", "polar caps only where some cap-forming ice is stable at the cold pole",
                (f, s) => f.PolarCaps, (f, s) => CapIceStable(s)),
            new Rule("F20.glow", "glow (lava, sulfur volcanism, lava lakes) only with heat for it: rock with an active regime, tidally heated if a moon. Judges heat only: the sulfur gate (§5.5 rule 1, lava temperatures or a heat-pipe regime) is F20.sulfurStyle's, so a glowing Sulfur-style planet on an active lid without the gate passes here and breaks there",
                (f, s) => f.Glows, (f, s) => VolcanicHeat(s)),
            new Rule("F20.sulfurStyle", "the Sulfur look (Io's) only where the Sulfurous palette may go: a sulfur supply on a young HP or SL body, no oxygen, thick air or sea",
                (f, s) => f.Style == SurfaceStyle.Sulfur, (f, s) => Palettes.SulfurAllowed(s) && FeatureRules.MoonVolcanismHeated(s)),
            new Rule("F21.wet", "a temperate wet world (A8) shows its water: an ocean or wet clouds",
                (f, s) => Row(s, AirRow.A8), (f, s) => f.Ocean || f.Cloud == CloudKind.Wet),
            new Rule("F22.craters", "no craters on heat-pipe or magma bodies (all units younger than 10 Myr)",
                (f, s) => f.Craters, (f, s) => s.Regime != TectonicRegime.HeatPipe && s.Regime != TectonicRegime.MagmaSurface),
            new Rule("F22.denseIA", "no dense craters on active ice shells (all units under 1 Gyr)",
                (f, s) => f.DenseCraters, (f, s) => !IceShell(s.Regime)),
            new Rule("F22.flexing", "tiger stripes (tidal flexing) only on IA-tidal shells",
                (f, s) => f.Style == SurfaceStyle.TigerStripes, (f, s) => s.Regime == TectonicRegime.IceShellTidal),
            new Rule("F24.vents", "icy vent fields only with heat now (an active ice shell) or over stable N2 or CH4 ice (solar-driven geysers, F25)",
                (f, s) => f.VentFields > 0, (f, s) => s.IsIcy && (IceShell(s.Regime) || FeatureRules.VolatileIceStable(s))),
            new Rule("F25.nitrogenStyle", "the Nitrogen look only where N2 or CH4 ice is stable (T_eq of 60 K or less, N2 retained)",
                (f, s) => f.Style == SurfaceStyle.Nitrogen, (f, s) => FeatureRules.VolatileIceStable(s)),
            new Rule("F26.look", "a carbon-rich system shows no ocean, wet clouds, water-ice or snow ground, and caps only of CO2, N2 or CH4 ice",
                (f, s) => Carbon(s),
                (f, s) => !f.Ocean && f.Cloud != CloudKind.Wet && !f.Shows(GroundFamily.WaterIce) && !f.Shows(GroundFamily.Snow) &&
                          (!f.PolarCaps || IceOrLag(s, Volatile.CO2) || IceOrLag(s, Volatile.N2) || IceOrLag(s, Volatile.CH4))),
            new Rule("F27.look", "one dominant liquid: no ocean beside lava lakes or on a lava world",
                (f, s) => f.Ocean, (f, s) => f.LavaLakes == 0 && f.Kind != BodyKind.Lava),
            new Rule("F28.green", "green land (the oxygen palette's plant colour) only with land life (L4 and up; L3 is ocean blooms)",
                (f, s) => f.GreenTint, (f, s) => s.Life >= LifeTier.L4),
            new Rule("F28.soil", "soil ground (plants as a texture) only with land life (L4 and up)",
                (f, s) => f.Shows(GroundFamily.Soil), (f, s) => s.Life >= LifeTier.L4),
            new Rule("F29.rays", "rayed craters only under 1 kPa of air or none (SF-56)",
                (f, s) => f.RayCraters > 0, (f, s) => FeatureRules.ThinEnoughForRays(s)),
            new Rule("TA.clouds", "the cloud layer is one the body's Table A row allows (TableA.Rows)",
                (f, s) => true, (f, s) => TableA.Of(s.AirRow)?.AllowsCloud(f.Cloud) == true),
            new Rule("TA.liquids", "a shown sea is a liquid the body's Table A row allows",
                (f, s) => f.Ocean, (f, s) => s.Liquid != LiquidKind.None && TableA.Of(s.AirRow)?.AllowsLiquid(s.Liquid) == true),
            new Rule("TA.stateLiquid", "the state's surface liquid is one its Table A row allows (the table's data agrees with the state)",
                (f, s) => true, (f, s) => TableA.Of(s.AirRow)?.AllowsLiquid(s.Liquid) == true),
        });

        /// <summary>The rule <paramref name="id"/>, or null.</summary>
        public static Rule? Find(string id)
        {
            foreach (Rule r in All)
                if (r.Id == id) return r;
            return null;
        }

        /// <summary>
        /// The parts of §5.8 today's looks cannot show, so no look rule can judge them yet (they become look rules in the wave
        /// that draws them).
        /// </summary>
        public static readonly IReadOnlyList<(string Id, string Reason)> NotExpressed = Array.AsReadOnly(new[]
        {
            ("F3", "collapse features (A4, A6) are not drawn at version 4; the state holds the rule (StateRules F3)"),
            ("F10", "seasons are not drawn (wave 3, seasonal frost and caps)"),
            ("F11", "cyclones are not drawn (wave 4, SF-183)"),
            ("F13", "giants have no surface look here (Table B, GiantLook)"),
            ("F14", "aurorae are not drawn"),
            ("F16", "rain-cut channels are not drawn (wave 2, rivers)"),
            ("F23", "continents are a height field, not a look fact at version 4; the character holds the rule (FeatureRules F23)"),
            ("F29 (small craters)", "crater sizes are not a look fact at version 4 (SF-53, SF-59)"),
            ("F30", "holds by construction: no height depends on time (the terrain field takes no time input)"),
        });

        /// <summary>
        /// The owner readings the look rules take (surface features W7 defaults, for the owner's review of wave 0): where the
        /// research leaves a threshold or a reading open, the rule's choice and what it costs.
        /// </summary>
        public static readonly IReadOnlyList<(string Id, string Reason)> OwnerReadings = Array.AsReadOnly(new[]
        {
            ("owner.duneThreshold", "SF-63.dunes: sand moves from 0.6 kPa (Mars's, SandMinKPa); the research names Mars, not a number, and the audit flagged dunes under 1 kPa"),
            ("owner.reading.waterIceLag", "F18.waterIce: water-ice and snow ground pass on a sublimation lag (airless 110-160 K), as untinted textures under the palette's colour; the character layer keeps clean ice to stable ice (F18.cleanIce). The stricter reading (snow and fresh ice only on stable ice) would add the bodies RuleCheck reports as info.waterIceOnLag"),
            ("owner.reading.skyBlue", "F8.sky: a blue Rayleigh sky is blue leading red by 15 % and leading green (BlueSky)"),
            ("owner.reading.strongBanding", "F12.belts: strong belts are a cloud layer whose banding weighs 0.5 or more (StrongBanding; taste)"),
        });
    }
}
