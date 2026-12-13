using System;
using System.Collections.Generic;
using System.Linq;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Surface.Features;
using ProceduralGalaxies.Core.Surface.Rules;
using ProceduralGalaxies.Core.Surface.State;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Surface.Rules
{
    /// <summary>
    /// Surface features W7: F1-F30 and Table A as data. The tables cannot drift from the rules: every rule id a table names
    /// exists in its layer, every look rule and audit flag is reached from the table, and Table A's rows are the state's.
    /// </summary>
    public class RuleDataTests
    {
        private static HashSet<string> Ids<T>(IEnumerable<T> rules, Func<T, string> id) => new HashSet<string>(rules.Select(id), StringComparer.Ordinal);

        [Fact]
        public void F1ToF30_AllPresentInOrder()
        {
            Assert.Equal(30, ForbiddenCombinations.All.Count);
            for (int i = 0; i < 30; i++)
            {
                ForbiddenCombination f = ForbiddenCombinations.All[i];
                Assert.Equal(i + 1, f.Number);
                Assert.Equal("F" + (i + 1), f.Id);
                Assert.Same(f, ForbiddenCombinations.Of(i + 1));
                Assert.False(string.IsNullOrWhiteSpace(f.Forbidden));
                Assert.False(string.IsNullOrWhiteSpace(f.Reason));
                // Each is tested somewhere, or says why not yet and which wave will.
                Assert.True(f.StateRules.Count + f.FeatureRules.Count + f.LookRules.Count > 0 || !string.IsNullOrWhiteSpace(f.Pending), f.Id);
            }
        }

        [Fact]
        public void EveryRuleIdTheTableNames_ExistsInItsLayer()
        {
            HashSet<string> state = Ids(StateRules.All, r => r.Id), feature = Ids(FeatureRules.All, r => r.Id), look = Ids(LookRules.All, r => r.Id);
            foreach (ForbiddenCombination f in ForbiddenCombinations.All)
            {
                foreach (string id in f.StateRules) Assert.True(state.Contains(id), f.Id + ": no state rule " + id);
                foreach (string id in f.FeatureRules) Assert.True(feature.Contains(id), f.Id + ": no feature rule " + id);
                foreach (string id in f.LookRules) Assert.True(look.Contains(id), f.Id + ": no look rule " + id);
                if (f.AuditFlag != null) Assert.NotNull(AuditFlags.Find(f.AuditFlag));
            }
        }

        [Fact]
        public void EveryLookRule_IsReachedFromTheTable_AndIdsAreUnique()
        {
            var named = new HashSet<string>(ForbiddenCombinations.All.SelectMany(f => f.LookRules), StringComparer.Ordinal);
            foreach (LookRules.Rule r in LookRules.All) Assert.True(named.Contains(r.Id), "look rule " + r.Id + " is in no F entry");
            Assert.Equal(LookRules.All.Count, Ids(LookRules.All, r => r.Id).Count);
            Assert.Equal(AuditFlags.All.Count, Ids(AuditFlags.All, a => a.Id).Count);
            foreach (AuditFlag a in AuditFlags.All)
            {
                foreach (string id in a.Rules) Assert.NotNull(LookRules.Find(id));
                Assert.NotEmpty(a.Exemptions);
            }
        }

        [Fact]
        public void OwnerReadings_AreUniqueAndNamedByTheirRules()
        {
            Assert.Equal(LookRules.OwnerReadings.Count, LookRules.OwnerReadings.Select(r => r.Id).Distinct(StringComparer.Ordinal).Count());
            foreach (var (id, reason) in LookRules.OwnerReadings)
            {
                Assert.StartsWith("owner.", id);
                Assert.False(string.IsNullOrWhiteSpace(reason), id);
            }
            // The lag reading is named where it is taken (F18.waterIce), and the F20.glow text points at the sulfur gate's rule.
            Assert.Contains("owner.reading.waterIceLag", LookRules.Find("F18.waterIce")!.Text);
            Assert.Contains("F20.sulfurStyle", LookRules.Find("F20.glow")!.Text);
            Assert.Contains("baseline", LookRules.Find("F1.ocean")!.Text);
        }

        [Fact]
        public void TheStatesNotExpressedRules_AreCoveredHereOrPending()
        {
            // What StateRules cannot express is either a look rule here or pending with a wave.
            foreach (var (id, _) in StateRules.NotExpressed)
            {
                if (!id.StartsWith("F", StringComparison.Ordinal)) continue;
                ForbiddenCombination f = ForbiddenCombinations.Of(int.Parse(id.Substring(1)));
                Assert.True(f.LookRules.Count + f.FeatureRules.Count > 0 || f.Pending != null, id);
            }
        }

        [Fact]
        public void TableA_HasTheStatesRowsInEvaluationOrder()
        {
            Assert.Equal(AirTable.Order.Length, TableA.Rows.Count);
            for (int i = 0; i < AirTable.Order.Length; i++)
            {
                TableARow r = TableA.Rows[i];
                Assert.Equal(AirTable.Order[i], r.Row);
                Assert.Same(r, TableA.Of(r.Row));
                foreach (string text in new[] { r.Regime, r.Conditions, r.Clouds, r.Liquids, r.Sky, r.CloudReading })
                    Assert.False(string.IsNullOrWhiteSpace(text), r.Row.ToString());
                Assert.True(r.AllowsNoCloud || r.CloudKinds.Count > 0, r.Row + " allows nothing");
                Assert.NotEmpty(r.LiquidKinds);
            }
            Assert.Null(TableA.Of(AirRow.None));
            // Rows read straight from the research.
            Assert.True(TableA.Of(AirRow.A1)!.AllowsCloud(null));
            Assert.False(TableA.Of(AirRow.A1)!.AllowsCloud(CloudKind.Wisps));
            Assert.False(TableA.Of(AirRow.A11)!.AllowsCloud(null));
            Assert.True(TableA.Of(AirRow.A12)!.AllowsCloud(CloudKind.Deck));
            Assert.True(TableA.Of(AirRow.A5)!.AllowsCloud(CloudKind.Haze));
            Assert.False(TableA.Of(AirRow.A8)!.AllowsCloud(CloudKind.Deck));
            Assert.True(TableA.Of(AirRow.A3)!.AllowsLiquid(LiquidKind.Water));
            Assert.False(TableA.Of(AirRow.A9)!.AllowsLiquid(LiquidKind.Water));
        }

        [Fact]
        public void AuditFlags_MatchTheAuditsFrozenCounts()
        {
            // test-output/surface-features-2026-12-09/notes-variety-audit.md and analysis.txt §11 (67,454 bodies at version 4).
            var expected = new Dictionary<string, int>
            {
                ["frost>63K"] = 5_099, ["deck<200K"] = 4_192, ["caps>300K"] = 709, ["cold glow moon"] = 463, ["ocean T out"] = 109,
                ["ocean hidden"] = 319, ["temperate dry"] = 957, ["dunes<1kPa"] = 188, ["Moon haze/deck"] = 1_334, ["hot Moon/Classic"] = 678,
            };
            Assert.Equal(expected.Count, AuditFlags.All.Count);
            foreach (AuditFlag a in AuditFlags.All) Assert.Equal(expected[a.Id], a.V4Count);
            Assert.Equal(8, AuditFlags.All.Count(a => a.InUnion));
            Assert.Equal(5, AuditFlags.All.Count(a => a.Strict));
            Assert.Equal(0.155202, Math.Round(AuditFlags.V4Union / (double)AuditFlags.V4Bodies, 6));
        }
    }
}
