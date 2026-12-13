using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Surface.Rules;
using ProceduralGalaxies.Core.Surface.Variety;
using ProceduralGalaxies.Core.Tests.Surface.Variety;
using Xunit;
using Xunit.Abstractions;

namespace ProceduralGalaxies.Core.Tests.Surface.Rules
{
    /// <summary>
    /// Surface features W7: the checker over the variety audit's sample (20,000 systems, 67,454 bodies at version 4)
    /// reproduces the 2026-12-09 audit's flags exactly, every flagged body breaks one of its flag's look rules or meets a
    /// named exemption, the state's rules and the carried checks stay at 0, and the version 4 look baseline is pinned.
    /// </summary>
    public class RuleCheckTests
    {
        private readonly ITestOutputHelper _out;

        public RuleCheckTests(ITestOutputHelper output) => _out = output;

        private static readonly Lazy<RuleCheck> Audit = new Lazy<RuleCheck>(() =>
            RuleCheck.Run(VarietyRegressionTests.Sampler, VarietySampler.AuditSystemsPerSeed, 4, Environment.ProcessorCount));

        private static readonly Lazy<RuleCheck> Reduced = new Lazy<RuleCheck>(() =>
            RuleCheck.Run(VarietyRegressionTests.Sampler, VarietySampler.ReducedSystemsPerSeed, 4, Environment.ProcessorCount));

        [Fact]
        public void AuditSample_ReproducesTheAuditsFlags()
        {
            RuleCheck c = Audit.Value;
            foreach (string line in c.Lines().Where(l => l.StartsWith("audit.", StringComparison.Ordinal))) _out.WriteLine(line);
            Assert.Equal(20_000, c.Systems);
            Assert.Equal(AuditFlags.V4Bodies, c.LookBodies);
            foreach (AuditFlag a in AuditFlags.All) Assert.True(a.V4Count == c.Flag(a.Id), a.Id + ": " + c.Flag(a.Id) + ", the audit had " + a.V4Count);
            Assert.Equal(AuditFlags.V4Union, c.Union);
            Assert.Equal(AuditFlags.V4FrostOnSulfur, c.FrostOnSulfur);
            // The scorecard's audit block (tests/variety/scorecard-v4.txt): look.flaggedShare and look.flaggedStrictShare.
            var block = VarietyRegressionTests.ScorecardV4()["audit"];
            Assert.Equal(VarietyScorecard.Value(block, "look.flaggedShare"), (c.Union / (double)c.LookBodies).ToString("0.000000", CultureInfo.InvariantCulture));
            Assert.Equal(VarietyScorecard.Value(block, "look.flaggedStrictShare"), (c.StrictUnion / (double)c.LookBodies).ToString("0.000000", CultureInfo.InvariantCulture));
        }

        [Fact]
        public void EveryFlaggedBody_BreaksItsRuleOrMeetsANamedExemption()
        {
            RuleCheck c = Audit.Value;
            foreach (string e in c.Unexplained) _out.WriteLine(e);
            foreach (AuditFlag a in AuditFlags.All)
            {
                IReadOnlyDictionary<string, int> why = c.Why(a.Id);
                Assert.Equal(c.Flag(a.Id), why.Values.Sum());
                Assert.False(why.ContainsKey("unexplained"), a.Id + ": " + (why.TryGetValue("unexplained", out int n) ? n : 0) + " flagged bodies are unexplained");
                // A flag the research says an F rule removes is caught by that rule (the exemptions explain the rest).
                if (a.Rules.Count > 0)
                    Assert.True(why.Any(kv => kv.Key.StartsWith("rule:", StringComparison.Ordinal)), a.Id + ": no flagged body breaks a rule");
            }
            // The strict flags by rule: the physics contradictions the audit found.
            Assert.Equal(4_718, c.Why("frost>63K")["rule:F18.nitrogenFrost"]);
            Assert.Equal(4_192, c.Why("deck<200K")["rule:F17.deck"]);
            Assert.Equal(706, c.Why("caps>300K")["rule:F19.caps"]);
            Assert.Equal(459, c.Why("cold glow moon")["rule:F20.glow"]);
            Assert.Equal(109, c.Why("ocean T out")["rule:F1.ocean"]);
        }

        [Fact]
        public void StateRulesTableACoverageAndCarriedChecks_StayAtZero()
        {
            RuleCheck c = Audit.Value;
            Assert.Equal(0, c.StateBreaks);
            Assert.Equal(0, c.FeatureBreaks); // versions 1-4 store no character
            foreach (string check in RuleCheck.Checks) Assert.True(c.Check(check) == 0, check + " " + c.Check(check));
            foreach (TableARow r in TableA.Rows) Assert.True(c.RowBodies(r.Row) > 0, r.Row + " has no body in the sample");
            Assert.Equal(0, c.Look("TA.stateLiquid").Breaks);
            Assert.Equal(0, c.Look("TA.liquids").Breaks);
        }

        /// <summary>
        /// The version 4 look baseline (breaks per look rule on the audit sample): versions 1-4 never read the state, so this
        /// is what the state-driven versions start from. W9's targets read off it (F18, F20, F25 at 0 on version 5).
        /// </summary>
        [Fact]
        public void Version4LookBaseline_IsPinned()
        {
            var expected = new Dictionary<string, long>
            {
                ["F1.ocean"] = 109, ["F2.overcast"] = 13, ["F4.clouds"] = 0, ["F4.dunes"] = 0, ["SF-63.dunes"] = 78, ["F5"] = 0, ["F6.wet"] = 0,
                ["F7.haze"] = 3_219, ["F8.sky"] = 1_671, ["F9.dunes"] = 0, ["F12.belts"] = 4_905, ["F15.water"] = 0, ["F17.deck"] = 5_803,
                ["F18.nitrogenFrost"] = 6_408, ["F18.waterIce"] = 0, ["F19.caps"] = 3_616, ["F20.glow"] = 2_889, ["F20.sulfurStyle"] = 3_388,
                ["F21.wet"] = 409, ["F22.craters"] = 1_514, ["F22.denseIA"] = 245, ["F22.flexing"] = 5_219, ["F24.vents"] = 6_301,
                ["F25.nitrogenStyle"] = 3_149, ["F26.look"] = 82, ["F27.look"] = 23, ["F28.green"] = 37, ["F28.soil"] = 510, ["F29.rays"] = 5,
                ["TA.clouds"] = 16_041, ["TA.liquids"] = 0, ["TA.stateLiquid"] = 0,
            };
            RuleCheck c = Audit.Value;
            Assert.Equal(LookRules.All.Count, expected.Count);
            foreach (LookRules.Rule r in LookRules.All)
            {
                var (applies, breaks) = c.Look(r.Id);
                _out.WriteLine(r.Id + " applies " + applies + " breaks " + breaks);
                Assert.True(expected[r.Id] == breaks, r.Id + ": " + breaks + " breaks, pinned " + expected[r.Id]);
            }
            Assert.Equal(31_009, c.LookAny);
            Assert.Equal(12, c.AirDiffers);
            // owner.reading.waterIceLag: what the stricter F18 reading would add (every one of these bodies shows snow ground).
            Assert.Equal(1_888, c.WaterIceOnLag);
            Assert.Equal(1_888, c.SnowOnLag);
        }

        [Fact]
        public void ReducedSample_MatchesTheScorecard_AndTheThreadCountChangesNothing()
        {
            RuleCheck c = Reduced.Value;
            var block = VarietyRegressionTests.ScorecardV4()["reduced"];
            Assert.Equal(VarietyScorecard.Value(block, "look.flaggedShare"), (c.Union / (double)c.LookBodies).ToString("0.000000", CultureInfo.InvariantCulture));
            Assert.Equal(VarietyScorecard.Value(block, "look.flaggedStrictShare"), (c.StrictUnion / (double)c.LookBodies).ToString("0.000000", CultureInfo.InvariantCulture));
            RuleCheck one = RuleCheck.Run(VarietyRegressionTests.Sampler, VarietySampler.ReducedSystemsPerSeed, 4, 1);
            Assert.Equal(c.Digest, one.Digest);
            Assert.Equal(c.Lines(true), one.Lines(true));
        }

        /// <summary>
        /// The variety regression's flagged-bodies floor (plan, Test strategy; VarietyRegressionTests leaves it to this unit):
        /// the current surface version flags no larger share of the reduced sample than version 4 did.
        /// </summary>
        [Fact]
        public void CurrentVersion_FlagsNoMoreThanVersion4()
        {
            RuleCheck now = SurfaceGenerator.Version == 4
                ? Reduced.Value
                : RuleCheck.Run(VarietyRegressionTests.Sampler, VarietySampler.ReducedSystemsPerSeed, SurfaceGenerator.Version, Environment.ProcessorCount);
            double v4 = double.Parse(VarietyScorecard.Value(VarietyRegressionTests.ScorecardV4()["reduced"], "look.flaggedShare")!, CultureInfo.InvariantCulture);
            Assert.True(now.Union / (double)now.LookBodies <= v4 + 5e-7, "more flagged bodies than version 4");
        }
    }
}
