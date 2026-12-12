using System;
using System.Collections.Generic;
using System.Globalization;

namespace ProceduralGalaxies.Core.Surface.Features
{
    /// <summary>
    /// The absolute share of generated solid bodies a feature expects to hold (plan "The feature registry": "a tier among
    /// eligible bodies, plus the absolute share it expects, which the rarity ledger checks"), as a range. The tier says how
    /// rare the feature is where it can occur; this says how many bodies a player meets with it (research 30 §8.4).
    /// </summary>
    public readonly struct ShareRange : IEquatable<ShareRange>
    {
        /// <summary>No declaration (the stubs; a real feature must declare one, the contract checks it).</summary>
        public static readonly ShareRange Undeclared = default;

        public ShareRange(double low, double high)
        {
            if (!(low >= 0) || !(high >= low) || !(high <= 1)) throw new ArgumentOutOfRangeException(nameof(low), "a share range inside [0, 1]: " + low + "-" + high);
            Low = low;
            High = high;
            IsDeclared = true;
        }

        /// <summary>A range from <paramref name="oneIn"/>: 1 in N solid bodies, within a factor <paramref name="factor"/> each way.</summary>
        public static ShareRange OneIn(double oneIn, double factor = 2)
        {
            if (!(oneIn >= 1) || !(factor >= 1)) throw new ArgumentOutOfRangeException(nameof(oneIn));
            return new ShareRange(1 / (oneIn * factor), Math.Min(1, factor / oneIn));
        }

        public double Low { get; }
        public double High { get; }
        public bool IsDeclared { get; }

        public bool Equals(ShareRange o) => IsDeclared == o.IsDeclared && Low.Equals(o.Low) && High.Equals(o.High);

        public override bool Equals(object? obj) => obj is ShareRange r && Equals(r);

        public override int GetHashCode() => Low.GetHashCode() ^ High.GetHashCode() * 31;

        public override string ToString() =>
            !IsDeclared ? "undeclared" : Low.ToString("0.######", CultureInfo.InvariantCulture) + "-" + High.ToString("0.######", CultureInfo.InvariantCulture);
    }

    public abstract partial class FeatureDef
    {
        private static readonly FeatureRules.RecordRule[] NoRules = Array.Empty<FeatureRules.RecordRule>();

        /// <summary>
        /// The share of generated solid bodies the feature expects to hold, for the rarity ledger (research 30 §8.4) and the
        /// feature contract's ledger check (surface features W8). Every real feature declares it; the stubs may not.
        /// </summary>
        public virtual ShareRange ExpectedShare => ShareRange.Undeclared;

        /// <summary>
        /// The research's rules this feature touches, restated over the planet state: its "Needs" line, the forbidden
        /// combinations of §5.8 (F1-F30) and the cells of its §6.1 row, each as a <see cref="FeatureRules.RecordRule"/> with
        /// this feature's number. The feature contract (W8) and the census check each on every sampled body where the feature
        /// is eligible, so no selection path can place it where the research forbids it. Empty by default.
        /// </summary>
        public virtual IReadOnlyList<FeatureRules.RecordRule> Rules => NoRules;
    }
}
