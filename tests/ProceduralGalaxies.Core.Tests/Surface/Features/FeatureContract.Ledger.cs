using ProceduralGalaxies.Core.Surface.Features;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Surface.Features
{
    /// <summary>
    /// The feature contract's rarity-ledger part (surface features W8; research 30 §8.4): every feature, signature or not,
    /// is held on a share of its eligible bodies inside its tier's band, per tier when the tier varies by body; a feature of
    /// the Core registry declares the absolute share it expects (<see cref="FeatureDef.ExpectedShare"/>), and the sample's
    /// share lies inside it, within the ledger's binomial tolerance (<see cref="RarityLedger.ShareVerdict"/>). The full
    /// ledger (career and nearest-systems counts) is <c>GoldenCheck --rarity-ledger</c>, regenerated per wave.
    /// </summary>
    public abstract partial class FeatureContract<T>
    {
        /// <summary>
        /// Whether the feature's share must lie in its tier's band. False only for test stubs that sit outside it on purpose
        /// (the anomaly stub above its band, the composition pipeline's term stubs that are never selected).
        /// </summary>
        protected virtual bool ExpectInsideTierBand => true;

        /// <summary>The tier band of research 30 §4.0 holds for every feature, not only signatures.</summary>
        [Fact]
        public void Ledger_ShareInsideItsTierBand()
        {
            FeatureDef d = Def;
            var eligible = new long[(int)Tier.Anomaly + 1];
            var held = new long[eligible.Length];
            foreach (SystemSelection sel in FeatureSample.Selections(Registry))
                foreach (BodySelection b in sel.Bodies)
                {
                    if (!b.State.HasSolidSurface || d.Needs(b.State) == Eligibility.No) continue;
                    int t = (int)d.Rarity(b.State);
                    eligible[t]++;
                    if (b.Features.Contains(d.Number)) held[t]++;
                }
            bool inside = true;
            string detail = "";
            for (Tier t = Tier.Common; t <= Tier.Anomaly; t++)
            {
                if (eligible[(int)t] == 0) continue;
                FeatureSelection.TierBand(t, out double low, out double high);
                int verdict = FeatureCensus.BandVerdict(t, eligible[(int)t], held[(int)t]);
                if (verdict != 0) inside = false;
                detail += " " + t + ": " + held[(int)t] + " of " + eligible[(int)t] + " (band " + low + "-" + high + (verdict == 0 ? "" : verdict > 0 ? ", ABOVE" : ", BELOW") + ")";
            }
            if (ExpectInsideTierBand) Assert.True(inside, d + " is outside its tier band:" + detail);
            else Assert.False(inside, d + " is declared outside its tier band on purpose but sits inside it:" + detail + "; drop the override");
        }

        /// <summary>
        /// The declared absolute share (a share of all generated solid bodies) holds on the sample, and every feature of the
        /// Core registry declares one.
        /// </summary>
        [Fact]
        public void Ledger_ExpectedShareDeclaredAndMet()
        {
            FeatureDef d = Def;
            ShareRange expected = d.ExpectedShare;
            if (d.Number < FeatureAttribute.FirstStubNumber)
                Assert.True(expected.IsDeclared, d + " declares no expected share (FeatureDef.ExpectedShare), which the rarity ledger checks");
            if (!expected.IsDeclared) return;
            long bodies = 0, held = 0;
            foreach (SystemSelection sel in FeatureSample.Selections(Registry))
                foreach (BodySelection b in sel.Bodies)
                {
                    if (!b.State.HasSolidSurface) continue;
                    bodies++;
                    if (b.Features.Contains(d.Number)) held++;
                }
            int verdict = RarityLedger.ShareVerdict(expected, bodies, held);
            Assert.True(verdict == 0, d + " is held on " + held + " of " + bodies + " solid bodies (" + (double)held / bodies + "), " +
                                      (verdict > 0 ? "above" : "below") + " its expected share " + expected);
        }
    }
}
