using System;
using System.Collections.Generic;

namespace ProceduralGalaxies.Core.Surface.Rules
{
    /// <summary>
    /// One forbidden combination of research 30 §5.8 as data (surface features W7): its words, its reason, the audit flag it
    /// removes, and the rules that express it in each layer: the planet state (<see cref="State.StateRules"/>), the body
    /// character (<see cref="Features.FeatureRules"/>) and the look (<see cref="LookRules"/>). What no layer can express yet
    /// is named with the wave that adds it (<see cref="Pending"/>).
    /// </summary>
    public sealed class ForbiddenCombination
    {
        internal ForbiddenCombination(int number, string forbidden, string reason, string? auditFlag, string[] stateRules,
            string[] featureRules, string[] lookRules, string? pending)
        {
            Number = number;
            Forbidden = forbidden;
            Reason = reason;
            AuditFlag = auditFlag;
            StateRules = Array.AsReadOnly(stateRules);
            FeatureRules = Array.AsReadOnly(featureRules);
            LookRules = Array.AsReadOnly(lookRules);
            Pending = pending;
        }

        /// <summary>1 to 30.</summary>
        public int Number { get; }
        /// <summary>"F" and the number.</summary>
        public string Id => "F" + Number.ToString(System.Globalization.CultureInfo.InvariantCulture);
        /// <summary>The "Forbidden" column of §5.8.</summary>
        public string Forbidden { get; }
        /// <summary>The "Reason" column.</summary>
        public string Reason { get; }
        /// <summary>The "Audit flag removed" column (the audit's flag ids, <see cref="AuditFlags"/>), or null.</summary>
        public string? AuditFlag { get; }
        /// <summary>Ids of <see cref="State.StateRules.All"/> that express it on the planet state.</summary>
        public IReadOnlyList<string> StateRules { get; }
        /// <summary>Ids of <see cref="Features.FeatureRules.All"/> that express it on the character.</summary>
        public IReadOnlyList<string> FeatureRules { get; }
        /// <summary>Ids of <see cref="Rules.LookRules.All"/> that express it on the look.</summary>
        public IReadOnlyList<string> LookRules { get; }
        /// <summary>What no layer expresses yet and the wave that will, or null when the rules above cover it.</summary>
        public string? Pending { get; }

        public override string ToString() => Id + ": " + Forbidden;
    }

    /// <summary>
    /// Research 30 §5.8, F1-F30, as data (surface features W7). Each entry lists the rule ids of every layer that tests it;
    /// <see cref="RuleCheck"/> runs them all over the variety audit's sample and the tests check that every id exists, so
    /// the table and the rules cannot drift apart.
    /// </summary>
    public static class ForbiddenCombinations
    {
        private static readonly string[] None = Array.Empty<string>();

        private static string[] S(params string[] ids) => ids;

        private static ForbiddenCombination F(int n, string forbidden, string reason, string? audit, string[] state, string[] feature, string[] look,
            string? pending = null) => new ForbiddenCombination(n, forbidden, reason, audit, state, feature, look, pending);

        public static readonly IReadOnlyList<ForbiddenCombination> All = Array.AsReadOnly(new[]
        {
            F(1, "Any liquid outside its window (partial pressure for trace condensables; the low-volatility-melt exemption applies)",
                "phase physics (§5.2)", "ocean T out",
                S("F1.water", "F1.co2", "F1.n2", "F1.hydrocarbon", "F1.sulfur", "F1.magma", "5.2.pp"), None, S("F1.ocean", "TA.liquids", "TA.stateLiquid")),
            F(2, "Open water oceans past the runaway limit (tested in S_eff), except the stored-ocean compromise (A10)",
                "~282 W/m² limit", null, S("F2", "5.1.runaway"), None, S("F2.overcast")),
            F(3, "A main gas colder than its own saturation, without collapse features", "§5.2", null,
                S("F3", "5.2.1"), None, None, "collapse features are not drawn at version 4 (the look's part comes with the collapse rows' features)"),
            F(4, "Clouds, rivers, dunes or aurora on airless bodies; sublimation dunes, fans, plume drift and penitentes only with an effective volatile atmosphere above about 0.1 Pa",
                "no air", null, S("F4", "5.2.effective"), None, S("F4.clouds", "F4.dunes"),
                "rivers, aurorae, fans, plume drift and penitentes are not drawn at version 4 (waves 2-3)"),
            F(5, "Opaque condensate decks (τ > 3) under 3 kPa; dust storms exempt", "too little condensable (Mars water-ice clouds τ ≤ 1)", null,
                S("F5"), None, S("F5")),
            F(6, "Liquid-droplet cumulus or lightning where the whole column is below ~233 K", "only ice clouds", null,
                S("F6"), None, S("F6.wet"), "lightning is not drawn"),
            F(7, "Tholin haze with O2; H2SO4 decks in H2- or CH4-rich air; S8 haze with O2", "redox", null,
                S("F7", "PS-17.tholin"), S("F7.sulfur", "F7.tholin", "SF-115.water"), S("F7.haze")),
            F(8, "A blue Rayleigh sky under a global haze, dust storm or deck", "the aerosol dominates", null,
                None, None, S("F8.sky"), "dust storms are not drawn (wave 3)"),
            F(9, "Dunes on ocean, ice-lidded or wet surfaces", "no dry grains", "dunes<1kPa",
                S("F9"), None, S("F9.dunes", "SF-63.dunes")),
            F(10, "Seasonal features on bodies whose spin axis is not tilted relative to the star; parent-locked moons keep their parent's seasons",
                "no seasons", null, S("F10"), None, None, "seasonal features are not drawn at version 4 (wave 3)"),
            F(11, "Tropical cyclones within 5° of the equator, on dry worlds, outside the warmest sea-surface quartile, or on slow star-locked worlds without open ocean",
                "no Coriolis or no fuel", null, None, None, None, "no cyclones in the state or the look (wave 4, SF-183)"),
            F(12, "Many narrow bands on slow rotators", "Rhines scale", null,
                S("F12"), None, S("F12.belts")),
            F(13, "Bright white water decks on giants above 350 K", "water evaporates", null,
                None, None, None, "giants have no Table A state or surface look here (Table B, GiantLook: out of scope)"),
            F(14, "Green or red oxygen aurora in pure H2 or N2-CH4 air", "no oxygen", null,
                S("F14"), None, None, "aurorae are not drawn (the state keeps oxygen exact: StateRules F14)"),
            F(15, "Water rain, rivers or blue lakes on Titan-like, collapse or Venus-like worlds", "wrong liquid window", null,
                S("F15"), None, S("F15.water")),
            F(16, "Fresh rain-cut channels where no liquid window exists now (relict channels allowed)", "§5.3", null,
                S("F16", "5.3.sediment"), None, None, "channels are not drawn at version 4 (wave 2, rivers)"),
            F(17, "An acid deck with a surface ocean, without a sulfur supply, or without the A12 gate", "A12 conditions; acid haze needs a dry surface", "deck<200K",
                S("F17", "F17.sulfate", "A12"), None, S("F17.deck")),
            F(18, "Frost or ice ground above that ice's frost point (on airless bodies: outside the volatile-stability table, §5.2)", "stable ices", "frost>63K",
                S("F18.H2O", "F18.CO2", "F18.CH4", "F18.C2H6", "F18.NH3", "F18.N2", "F18.SO2", "F18.S", "5.2.airless"),
                S("F18.cleanIce", "F18.dirtyIce"), S("F18.nitrogenFrost", "F18.waterIce")),
            F(19, "Polar caps where the cold pole is above the species' frost point (airless: the stability table)", "§5.3", "caps>300K",
                S("F19"), None, S("F19.caps")),
            F(20, "Sulfur volcanism, lava lakes or glow without tidal heat (moons) or lava temperatures (planets)", "§5.5", "cold glow moon",
                S("F20", "5.5.volcanic"), S("F20.sulfur", "F20.vents"), S("F20.glow", "F20.sulfurStyle")),
            F(21, "Temperate rocky worlds with air and water but no liquid, wet cloud or lake", "§5.2", "temperate dry",
                S("F21"), None, S("F21.wet", "TA.clouds")),
            F(22, "Craters on HP or MO units; dense craters on IA units; tidal-flexing features on IA-convective or ID bodies", "resurfacing; no daily flexing", null,
                S("F22", "F22.flexing"), S("F22.craters", "F22.flexing"), S("F22.craters", "F22.denseIA", "F22.flexing")),
            F(23, "Continents or bimodal hypsometry without ML or SQ plus water", "no water, no granite", null,
                None, S("F23"), None, "continents are a height field, not a version 4 look fact (wave 4 draws them; the character holds the rule)"),
            F(24, "Ice-shell tectonics or cryovolcanism on rocky kinds, or on icy bodies without heat now or before", "PS-24", null,
                S("F24", "5.3.cryo"), S("F24"), S("F24.vents")),
            F(25, "Nitrogen glaciers, cells or geysers with T_eq above ~50-60 K, or on bodies that cannot retain N2", "N2 ice not stable", "frost>63K",
                S("F25"), S("F25"), S("F25.nitrogenStyle", "F18.nitrogenFrost", "F24.vents")),
            F(26, "Water, oxygen, wet clouds, life or white water caps in a carbon-theme system", "chemistry", null,
                S("F26"), S("F26"), S("F26.look")),
            F(27, "Two dominant liquids on one surface", "§5.2", null,
                S("F27"), None, S("F27.look")),
            F(28, "Any life tier without its gates; L3 or higher without HasOxygen; plants outside the habitable band of a star-locked world", "§5.7", null,
                S("F28", "F28.oxygen"), None, S("F28.green", "F28.soil"), "the star-locked habitable band is a wave 5 life feature"),
            F(29, "Rays or small craters under thick air (below the screening size)", "screening (SF-59)", null,
                None, S("SF-56", "6.1.rays.air"), S("F29.rays"), "small craters are not a version 4 look fact (SF-53, SF-59: wave 1)"),
            F(30, "Any height that depends on time", "landed vessels and pins", null,
                None, None, None, "holds by construction: neither the state, the character nor the terrain field takes a time input"),
        });

        /// <summary>The combination numbered <paramref name="number"/> (1-30).</summary>
        public static ForbiddenCombination Of(int number) =>
            number >= 1 && number <= All.Count ? All[number - 1] : throw new ArgumentOutOfRangeException(nameof(number));
    }
}
