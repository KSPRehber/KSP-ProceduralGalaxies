using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Surface.State;

namespace ProceduralGalaxies.Core.Surface.Rules
{
    /// <summary>
    /// One row of research 30 §5.1 Table A (clouds, hazes and sky follow the air), as data: the row's words, and what the
    /// row allows a body to show in today's terms: the cloud kinds of <see cref="CloudLook"/> (none counts as allowed where
    /// the row has rows without clouds) and the surface liquids of the planet state (PS-14).
    /// </summary>
    public sealed class TableARow
    {
        internal TableARow(AirRow row, string regime, string conditions, string clouds, string liquids, string sky,
            bool allowsNoCloud, CloudKind[] cloudKinds, LiquidKind[] liquidKinds, string cloudReading)
        {
            Row = row;
            Regime = regime;
            Conditions = conditions;
            Clouds = clouds;
            Liquids = liquids;
            Sky = sky;
            AllowsNoCloud = allowsNoCloud;
            CloudKinds = Array.AsReadOnly(cloudKinds);
            LiquidKinds = Array.AsReadOnly(liquidKinds);
            CloudReading = cloudReading;
        }

        public AirRow Row { get; }
        /// <summary>The regime's name (Table A's "Regime" column).</summary>
        public string Regime { get; }
        /// <summary>The row's conditions, as research 30 words them (the predicates are <see cref="AirTable.Matches"/>).</summary>
        public string Conditions { get; }
        /// <summary>The "Clouds" column.</summary>
        public string Clouds { get; }
        /// <summary>The "Liquids" column.</summary>
        public string Liquids { get; }
        /// <summary>The "Sky" column.</summary>
        public string Sky { get; }
        /// <summary>Whether a body of this row may show no cloud layer.</summary>
        public bool AllowsNoCloud { get; }
        /// <summary>Today's cloud kinds that can stand for the row's clouds.</summary>
        public IReadOnlyList<CloudKind> CloudKinds { get; }
        /// <summary>The surface liquids (PS-14) the row allows; <see cref="LiquidKind.None"/> when it allows none.</summary>
        public IReadOnlyList<LiquidKind> LiquidKinds { get; }
        /// <summary>How the row's clouds were read onto today's five cloud kinds (taste where the research names no kind).</summary>
        public string CloudReading { get; }

        /// <summary>Whether the row allows <paramref name="kind"/> (null: no cloud layer).</summary>
        public bool AllowsCloud(CloudKind? kind)
        {
            if (kind == null) return AllowsNoCloud;
            foreach (CloudKind k in CloudKinds)
                if (k == kind.Value) return true;
            return false;
        }

        /// <summary>Whether the row allows <paramref name="liquid"/> at the surface.</summary>
        public bool AllowsLiquid(LiquidKind liquid)
        {
            foreach (LiquidKind l in LiquidKinds)
                if (l == liquid) return true;
            return false;
        }

        public override string ToString() => Row + " " + Regime;
    }

    /// <summary>
    /// Research 30 §5.1 Table A as data (surface features W7), in its evaluation order (<see cref="AirTable.Order"/>): every
    /// solid body's air falls in the first row it matches. The rows' predicates live in <see cref="AirTable"/> (the planet
    /// state); this table adds what each row lets a body show, for the consistency checker (<see cref="LookRules"/>,
    /// <see cref="RuleCheck"/>). Today's cloud layer has five kinds (wet, deck, haze, wisps, scattered); the mapping of
    /// each row's clouds onto them is written in <see cref="TableARow.CloudReading"/>.
    /// </summary>
    public static class TableA
    {
        private static readonly CloudKind[] NoKinds = Array.Empty<CloudKind>();

        private static TableARow R(AirRow row, string regime, string conditions, string clouds, string liquids, string sky, bool none,
            CloudKind[] kinds, LiquidKind[] liquidKinds, string reading) =>
            new TableARow(row, regime, conditions, clouds, liquids, sky, none, kinds, liquidKinds, reading);

        private static CloudKind[] K(params CloudKind[] k) => k;
        private static LiquidKind[] L(params LiquidKind[] l) => l;

        /// <summary>The 17 rows in evaluation order.</summary>
        public static readonly IReadOnlyList<TableARow> Rows = Array.AsReadOnly(new[]
        {
            R(AirRow.A14, "Lava", "local T above the solidus on part of the day side (melt rule, §4.13)",
                "night-side and terminator silicate \"snow\" clouds", "magma ocean or ponds on the day side", "black or dim orange (Na)",
                true, K(CloudKind.Wisps, CloudKind.Scattered), L(LiquidKind.Magma),
                "thin night-side clouds: none, wisps or scattered; never a full deck or haze"),
            R(AirRow.A4, "N2 collapse", "N2-dominated air, T below N2 saturation at P (N2 ice plains below 63 K, N2 seas from 63 to 126 K)",
                "low N2-ice clouds", "N2 seas above 63 K, N2 ice below", "by τ_R; thin tholin if CH4",
                true, K(CloudKind.Wisps, CloudKind.Scattered), L(LiquidKind.N2, LiquidKind.None),
                "low ice clouds: none, wisps or scattered"),
            R(AirRow.A6, "CO2 collapse", "μ 0.044, T below CO2 saturation",
                "CO2-ice clouds, CO2 snow", "CO2 seas at 216.6-304 K, CO2 ice below", "white to pale yellow",
                true, K(CloudKind.Wisps, CloudKind.Scattered), L(LiquidKind.CO2, LiquidKind.None),
                "ice clouds and snow: none, wisps or scattered"),
            R(AirRow.A1, "Airless", "no stored air, and effective volatile air below about 0.1 Pa",
                "none", "none, except vent-fed sulfur or lava ponds (the low-volatility-melt exemption, §5.2) on heated bodies",
                "black; Na glow near hot stars",
                true, NoKinds, L(LiquidKind.None, LiquidKind.Sulfur, LiquidKind.Magma),
                "no cloud layer"),
            R(AirRow.A2, "Tenuous volatile", "effective volatile air of N2, CO or CH4 at about 0.1 Pa-1 kPa, T < 80 K",
                "rare thin N2-ice wisps", "none", "black overhead, blue limb; thin layered tholin if CH4",
                true, K(CloudKind.Wisps), L(LiquidKind.None),
                "none or wisps"),
            R(AirRow.A5, "Titan-like", "N2 air ≥ 20 kPa, CH4 partial pressure at saturation (§5.2), about 75-130 K",
                "CH4 convective clouds at 0.5-1.5 H, under 1-10 %; C2H6 polar hood",
                "CH4 lakes at about 90-100 K, ethane-rich lakes to about 120-130 K, polar or in basins",
                "orange; tholin depth continuous (SF-124), detached layer",
                true, K(CloudKind.Haze, CloudKind.Wisps, CloudKind.Scattered), L(LiquidKind.Hydrocarbon, LiquidKind.None),
                "the orange tholin haze (the sky column) or sparse methane clouds: haze, wisps or scattered"),
            R(AirRow.A15, "Cold clear N2", "N2 air above its saturation, T < 176 K, CH4 below saturation or absent",
                "none, or rare thin N2 or CH4 wisps", "none (frost and ice plains)", "by τ_R; thin tholin if CH4",
                true, K(CloudKind.Wisps), L(LiquidKind.None),
                "none or wisps"),
            R(AirRow.A3, "Tenuous warm", "0.1-3 kPa, 150-300 K (Mars)",
                "high CO2-ice wisps, water-ice belt, polar hoods; ≤ 20 % cover, τ ≤ 1 (dust storms excepted)",
                "dark brine seeps at 200-273 K", "blue-black clean, butterscotch dusty, blue sunsets",
                true, K(CloudKind.Wisps), L(LiquidKind.None, LiquidKind.Water),
                "none or wisps (cover 20 % at most); water only as brine seeps"),
            R(AirRow.A11, "Steam", "water and T ≥ T_boil(P); or water past the runaway limit (no stored ocean); or drawn, non-ocean water above about 340-350 K",
                "steam deck, 100 %", "none", "white-yellow",
                false, K(CloudKind.Deck), L(LiquidKind.None),
                "a full deck"),
            R(AirRow.A12, "Venus-like", "(past the runaway limit, or zero water) + volcanic sulfur supply + P ≥ about 1 MPa + oxidising air",
                "H2SO4 deck at 3-4.5 H, 100 %, pale yellow-white, streaks only faint in visible light; polar collar (SF-201)",
                "none; speculative sulfur ponds at 390 K to T_boil", "dim yellow-orange at the ground; upper acid haze",
                false, K(CloudKind.Deck), L(LiquidKind.None, LiquidKind.Sulfur),
                "a full deck"),
            R(AirRow.A10, "Hot wet", "a stored Ocean-kind sea at 330-647 K or past the runaway limit (the KSP-ocean compromise only)",
                "high H2O overcast, 70-100 %", "the stored KSP ocean", "white",
                false, K(CloudKind.Deck, CloudKind.Wet), L(LiquidKind.Water),
                "an overcast: a deck, or wet clouds of 70 % cover or more (LookRules F2.overcast checks the cover)"),
            R(AirRow.A17, "Warm dry thick", "P ≥ about 1 MPa, T ≥ 176 K, no water, no Venus gate (no sulfur supply or reducing air)",
                "none, or a thin dust or S8 haze", "none", "dim, yellowing with τ_R; dusty if windy",
                true, K(CloudKind.Wisps), L(LiquidKind.None),
                "none or wisps: the thin haze is not today's full-cover haze or deck"),
            R(AirRow.A8, "Temperate wet", "273 K ≤ T < T_boil(P), below the runaway limit, water",
                "H2O, cover from SF-183 within 40-70 %: rain belt, dry belts at φ_H, storm tracks, cyclones; star-locked: substellar dome",
                "water oceans, lakes, brines", "Rayleigh by τ_R, star-weighted; orange haze only if CH4/CO2 > 0.1 and no O2",
                false, K(CloudKind.Wet), L(LiquidKind.Water),
                "wet clouds only (the rain belt and storm tracks are today's wet kind)"),
            R(AirRow.A7, "Cold wet", "176-273 K, ≥ 1 kPa, water",
                "ice clouds and cirrus, cover from SF-183 within 20-50 %", "brines (≥ 198-252 K by salt), NH3-H2O (≥ 176 K), ice-lidded seas",
                "by τ_R and star",
                false, K(CloudKind.Wet, CloudKind.Scattered, CloudKind.Wisps), L(LiquidKind.Water, LiquidKind.None),
                "ice clouds and cirrus at 20-50 %: wet, scattered or wisps"),
            R(AirRow.A16, "Cold dry", "176-273 K, ≥ 3 kPa, no water",
                "none, or thin dust or CO2-ice wisps", "none", "τ_R plus dust tint",
                true, K(CloudKind.Wisps), L(LiquidKind.None),
                "none or wisps"),
            R(AirRow.A9, "Temperate dry", "273-400 K, P < 1 MPa, no water",
                "thin water or ice clouds, 0-20 %", "none (salt flats)", "τ_R plus dust tint",
                true, K(CloudKind.Wisps, CloudKind.Scattered), L(LiquidKind.None),
                "none, wisps or scattered"),
            R(AirRow.A13, "Hot moderate", "T > 400 K, P < 1 MPa, dry",
                "none, or a thin S8 or sulfate haze if volcanic", "sulfur pools at 390-700 K", "by τ_R; yellow if sulfur",
                true, K(CloudKind.Wisps), L(LiquidKind.None, LiquidKind.Sulfur),
                "none or wisps: the thin haze is not today's full-cover haze or deck"),
        });

        private static readonly TableARow?[] ByRow = Index();

        private static TableARow?[] Index()
        {
            var by = new TableARow?[18];
            foreach (TableARow r in Rows) by[(int)r.Row] = r;
            return by;
        }

        /// <summary>The row <paramref name="row"/>, or null for <see cref="AirRow.None"/>.</summary>
        public static TableARow? Of(AirRow row) => (int)row > 0 && (int)row < ByRow.Length ? ByRow[(int)row] : null;
    }
}
