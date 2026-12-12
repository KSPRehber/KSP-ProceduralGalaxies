using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Surface.Features;
using ProceduralGalaxies.Core.Surface.State;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.Surface.Rules
{
    /// <summary>
    /// One flag of the 2026-12-09 variety audit (test-output/surface-features-2026-12-09, notes-variety-audit.md and
    /// <c>flags.py</c>), frozen as data: its test on what a body shows, exactly as the audit wrote it, the count it gave on
    /// the audit's sample at surface version 4, the look rules that remove it (research 30 §5.8 "Audit flag removed"), and
    /// the named exemptions: physical reasons why a flagged body is not a contradiction.
    /// </summary>
    public sealed class AuditFlag
    {
        internal AuditFlag(string id, string text, bool inUnion, bool strict, int v4Count, Func<LookFacts, bool> test, string[] rules,
            (string Id, string Text, Func<LookFacts, PlanetState, bool> Holds)[] exemptions)
        {
            Id = id;
            Text = text;
            InUnion = inUnion;
            Strict = strict;
            V4Count = v4Count;
            Test = test;
            Rules = Array.AsReadOnly(rules);
            Exemptions = Array.AsReadOnly(exemptions);
        }

        /// <summary>The audit's name for the flag.</summary>
        public string Id { get; }
        public string Text { get; }
        /// <summary>Counted in the audit's union of flags (15.5 % of bodies at version 4).</summary>
        public bool InUnion { get; }
        /// <summary>One of the audit's strict flags (frost, decks, caps, cold glowing moons, oceans out of range).</summary>
        public bool Strict { get; }
        /// <summary>The audit's count on its sample (20,000 systems, 67,454 bodies) at surface version 4.</summary>
        public int V4Count { get; }
        /// <summary>The audit's test, on what the body shows.</summary>
        public Func<LookFacts, bool> Test { get; }
        /// <summary>The look rules (<see cref="LookRules"/>) that judge the flagged combination, in the order they are asked.</summary>
        public IReadOnlyList<string> Rules { get; }
        /// <summary>Why a flagged body that breaks none of <see cref="Rules"/> is not a contradiction, in the order they are asked.</summary>
        public IReadOnlyList<(string Id, string Text, Func<LookFacts, PlanetState, bool> Holds)> Exemptions { get; }

        /// <summary>
        /// Why a flagged body is flagged: <c>rule:&lt;id&gt;</c> for the first of <see cref="Rules"/> it breaks,
        /// <c>exempt:&lt;id&gt;</c> for the first exemption that holds, or <c>unexplained</c>. Null when the flag is not raised.
        /// </summary>
        public string? Explain(LookFacts f, PlanetState s)
        {
            if (!Test(f)) return null;
            foreach (string id in Rules)
            {
                LookRules.Rule rule = LookRules.Find(id) ?? throw new InvalidOperationException("No look rule " + id);
                if (rule.Breaks(f, s)) return "rule:" + id;
            }
            foreach (var e in Exemptions)
                if (e.Holds(f, s)) return "exempt:" + e.Id;
            return "unexplained";
        }

        public override string ToString() => Id + ": " + Text;
    }

    /// <summary>
    /// The audit's flags (surface features W7, plan: "the v4 sample reproduces the audit's flags by rule"). The checker
    /// (<see cref="RuleCheck"/>) counts each on the same sample (<see cref="Variety.VarietySampler"/>, 5,000 systems per
    /// seed) and must give <see cref="AuditFlag.V4Count"/> at version 4, every flagged body breaking one of the flag's look
    /// rules or meeting a named exemption.
    /// </summary>
    public static class AuditFlags
    {
        /// <summary>The audit's mapped solid bodies at version 4 (5,000 systems of each of 4 seeds).</summary>
        public const int V4Bodies = 67_454;
        /// <summary>The audit's union of all flags but the last two (15.5 %; its scorecard's look.flaggedShare 0.155202).</summary>
        public const int V4Union = 10_469;
        /// <summary>The audit's frost flag on the Sulfur style alone (4.60 %).</summary>
        public const int V4FrostOnSulfur = 3_106;

        /// <summary>
        /// The audit's surface temperature: KSP's sea-level temperature with air, T_eq without
        /// (<see cref="LookFacts.SurfaceTemperatureK"/>).
        /// </summary>
        private static double Ts(LookFacts f) => f.SurfaceTemperatureK;

        private static bool Row(PlanetState s, params AirRow[] rows)
        {
            foreach (AirRow r in rows)
                if (s.AirRow == r) return true;
            return false;
        }

        private static (string, string, Func<LookFacts, PlanetState, bool>) E(string id, string text, Func<LookFacts, PlanetState, bool> holds) => (id, text, holds);

        private static bool Overcast(LookFacts f) =>
            f.Cloud == CloudKind.Deck || (f.Cloud == CloudKind.Wet && f.CloudCover >= LookRules.OvercastMinCover);

        /// <summary>The audit's flags, in its order (the strict ones first, then the rest; the last two outside the union).</summary>
        public static readonly IReadOnlyList<AuditFlag> All = Array.AsReadOnly(new[]
        {
            new AuditFlag("frost>63K", "nitrogen frost in the low, mid or high ground band and Ts above 63 K", true, true, 5_099,
                f => f.Shows(GroundFamily.NitrogenFrost) && Ts(f) > 63,
                new[] { "F18.nitrogenFrost" },
                new[]
                {
                    E("stateIce", "the state holds N2 or CH4 ice (T_eq of 60 K or less, N2 retained): the KSP sea-level temperature is not the ice's",
                        (f, s) => FeatureRules.VolatileIceStable(s)),
                }),
            new AuditFlag("deck<200K", "a cloud deck and Ts under 200 K", true, true, 4_192,
                f => f.Cloud == CloudKind.Deck && Ts(f) < 200,
                new[] { "F17.deck", "TA.clouds" },
                new[]
                {
                    E("deckRow", "Table A puts a deck here (A10, A11 or A12)", (f, s) => Row(s, AirRow.A10, AirRow.A11, AirRow.A12)),
                }),
            new AuditFlag("caps>300K", "polar caps and Ts above 300 K", true, true, 709,
                f => f.PolarCaps && Ts(f) > 300,
                new[] { "F19.caps" },
                new[]
                {
                    E("coldPole", "cap ice is stable at the body's cold pole (F19 reads the cold pole, not the mean)", (f, s) => LookRules.CapIceStable(s)),
                }),
            new AuditFlag("cold glow moon", "a glowing airless moon with T_eq under 100 K", true, true, 463,
                f => f.Glows && f.IsMoon && !f.HasAir && f.EquilibriumTempK < 100,
                new[] { "F20.glow" },
                new[]
                {
                    E("tidalHeat", "tidal heat drives the volcanism, whatever T_eq (Io: about 110 K)", (f, s) => LookRules.VolcanicHeat(s)),
                }),
            new AuditFlag("ocean T out", "a KSP ocean and Ts under 273 K or above 373 K", true, true, 109,
                f => f.Ocean && (Ts(f) < 273 || Ts(f) > 373),
                new[] { "F1.ocean", "F2.overcast" },
                new[]
                {
                    E("a10Overcast", "a stored hot ocean (A10, the KSP-ocean compromise) under its overcast",
                        (f, s) => Row(s, AirRow.A10) && Overcast(f)),
                    E("a8Window", "the state's water is in its open-water window (A8); the KSP sea-level temperature differs", (f, s) => Row(s, AirRow.A8)),
                }),
            new AuditFlag("ocean hidden", "a KSP ocean under a deck or haze", true, false, 319,
                f => f.Ocean && (f.Cloud == CloudKind.Deck || f.Cloud == CloudKind.Haze),
                new[] { "TA.clouds", "F1.ocean", "F2.overcast" },
                new[]
                {
                    E("a10Overcast", "a stored hot ocean (A10) under its overcast: hidden as Table A says", (f, s) => Row(s, AirRow.A10) && Overcast(f)),
                }),
            new AuditFlag("temperate dry", "air, 250 K ≤ Ts ≤ 330 K, 10 kPa ≤ P < 300 kPa, and no wet cloud", true, false, 957,
                f => f.HasAir && Ts(f) >= 250 && Ts(f) <= 330 && f.PressureKPa >= 10 && f.PressureKPa < 300 && f.Cloud != CloudKind.Wet,
                new[] { "F21.wet", "TA.clouds" },
                new[]
                {
                    E("rowAllows", "the body's Table A row is not temperate wet and allows the cloud shown (dry, cold, icy, collapsed or hot air)",
                        (f, s) => !Row(s, AirRow.A8) && TableA.Of(s.AirRow)?.AllowsCloud(f.Cloud) == true),
                }),
            new AuditFlag("dunes<1kPa", "dune fields and P under 1 kPa", true, false, 188,
                f => f.DuneFields > 0 && f.PressureKPa < 1,
                new[] { "SF-63.dunes", "F4.dunes", "F9.dunes" },
                new[]
                {
                    E("sandMoves", "the air moves sand (Mars's dunes at about 0.6 kPa; SF-63, SF-64)", (f, s) => f.HasAir && f.PressureKPa >= LookRules.SandMinKPa),
                    E("sublimation", "sublimation dunes over stable N2 or CH4 ice (Pluto's at about 1 Pa)", (f, s) => FeatureRules.VolatileIceStable(s)),
                }),
            new AuditFlag("Moon haze/deck", "the Moon kind under a haze or deck (outside the union)", false, false, 1_334,
                f => f.Kind == BodyKind.Moon && (f.Cloud == CloudKind.Haze || f.Cloud == CloudKind.Deck),
                new[] { "TA.clouds", "F17.deck", "F7.haze" },
                new[]
                {
                    E("rowAllows", "the body's Table A row allows the haze or deck (Titan's A5 haze, A10-A12 decks)",
                        (f, s) => TableA.Of(s.AirRow)?.AllowsCloud(f.Cloud) == true),
                }),
            new AuditFlag("hot Moon/Classic", "the Moon kind of the Classic style above 500 K, looking like a cold one (outside the union)", false, false, 678,
                f => f.Kind == BodyKind.Moon && f.Style == SurfaceStyle.Classic && Ts(f) > 500,
                Array.Empty<string>(),
                new[]
                {
                    E("temperaturePalette", "not a contradiction: temperature-driven palettes and features (SF-133, SF-148) tell it apart from wave 1",
                        (f, s) => true),
                }),
        });

        /// <summary>Whether <paramref name="f"/> raises any flag of the audit's union.</summary>
        public static bool InUnion(LookFacts f)
        {
            foreach (AuditFlag a in All)
                if (a.InUnion && a.Test(f)) return true;
            return false;
        }

        /// <summary>Whether <paramref name="f"/> raises one of the audit's strict flags.</summary>
        public static bool InStrictUnion(LookFacts f)
        {
            foreach (AuditFlag a in All)
                if (a.Strict && a.Test(f)) return true;
            return false;
        }

        /// <summary>The flag <paramref name="id"/>, or null.</summary>
        public static AuditFlag? Find(string id)
        {
            foreach (AuditFlag a in All)
                if (a.Id == id) return a;
            return null;
        }
    }
}
