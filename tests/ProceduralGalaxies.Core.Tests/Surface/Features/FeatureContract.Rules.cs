using System.Collections.Generic;
using ProceduralGalaxies.Core.Surface.Features;
using ProceduralGalaxies.Core.Surface.State;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Surface.Features
{
    /// <summary>
    /// The feature contract's F-rule part (surface features W8): the research rules a feature touches (its "Needs" line, the
    /// forbidden combinations F1-F30 of §5.8 and its §6.1 row), restated over the planet state as
    /// <see cref="FeatureRules.RecordRule"/>s, hold on every sampled body where the feature is eligible. Eligibility is the
    /// hard veto of selection, so a rule that holds wherever the feature is eligible holds on every body that can hold it,
    /// whichever path (roll, theme, redraw, forced signature) places it there.
    /// </summary>
    public abstract partial class FeatureContract<T>
    {
        /// <summary>
        /// The rules checked: the feature's own (<see cref="FeatureDef.Rules"/>) unless a registry outside the Core keeps
        /// them elsewhere (the stubs: <c>FeatureStubs.Rules</c>).
        /// </summary>
        protected virtual IReadOnlyList<FeatureRules.RecordRule> RecordRules => Def.Rules;

        /// <summary>
        /// Every rule of <see cref="RecordRules"/> names this feature, has an id and text, and holds on every eligible sampled
        /// body; a feature of the Core registry declares at least one (its "Needs" line restated).
        /// </summary>
        [Fact]
        public void Rules_HoldWhereverEligible()
        {
            FeatureDef d = Def;
            IReadOnlyList<FeatureRules.RecordRule> rules = RecordRules;
            if (d.Number < FeatureAttribute.FirstStubNumber)
                Assert.True(rules.Count > 0, d + " declares no rules: restate its Needs line, the F rules it touches and its §6.1 row (FeatureDef.Rules)");
            if (rules.Count == 0) return;
            foreach (FeatureRules.RecordRule rule in rules)
            {
                Assert.Equal(d.Number, rule.Number);
                Assert.False(string.IsNullOrEmpty(rule.Id), d + ": a rule without an id");
                Assert.False(string.IsNullOrEmpty(rule.Text), d + ": rule " + rule.Id + " has no text");
            }
            int eligible = 0;
            foreach (PlanetState s in FeatureSample.SolidBodies)
            {
                if (d.Needs(s) == Eligibility.No) continue;
                eligible++;
                foreach (FeatureRules.RecordRule rule in rules)
                    Assert.True(rule.Holds(s), d + " is eligible on " + s.Id + " (" + s.Kind + ", " + s.Regime + "), which breaks " + rule.Id + ": " + rule.Text);
            }
            if (ExpectEligibleInSample) Assert.True(eligible > 0, d + " is eligible on no sampled body, so its rules were never tried");
        }
    }
}
