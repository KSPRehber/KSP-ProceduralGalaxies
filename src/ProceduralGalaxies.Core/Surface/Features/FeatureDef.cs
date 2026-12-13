using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Surface.State;

namespace ProceduralGalaxies.Core.Surface.Features
{
    /// <summary>
    /// One feature generator (plan SFD3): one class per research 30 SF entry, in its own file, with a
    /// <see cref="FeatureAttribute"/>. It declares what it needs (<see cref="Needs"/>, the "Needs" line and the R/X cells of
    /// research 30 §6.1), what it excludes and requires (§6.2), how rare it is (<see cref="Rarity"/>, <see cref="Chance"/>),
    /// what favours it (<see cref="Weight"/>) and its seeded parameters (<see cref="Draw"/>). Selection
    /// (<see cref="FeatureSelection"/>) decides; the feature never draws outside its own stream and never reads another
    /// feature's draws.
    /// <para>Everything here must be a pure function of its arguments (planet state, character, stream): no statics that
    /// change, no allocation-order or dictionary-order dependence, <c>DetMath</c> only. Contributions to terrain, colour,
    /// biomes, air and activity are added by later units in partial files of this class (W6 composition terms, W7 hooks),
    /// so this file stays the one place that defines what a feature is.</para>
    /// <para>Instances are made once by the registry (<see cref="FeatureRegistry"/>) with a parameterless constructor and
    /// shared across threads: keep them stateless.</para>
    /// </summary>
    public abstract partial class FeatureDef
    {
        private static readonly int[] NoNumbers = Array.Empty<int>();

        private FeatureAttribute? _info;

        /// <summary>The declaration (set by the registry).</summary>
        public FeatureAttribute Info => _info ?? throw new InvalidOperationException(GetType().Name + " is not registered (no [Feature] or not bound).");

        /// <summary>The SF number.</summary>
        public int Number => Info.Number;

        internal void Bind(FeatureAttribute info) => _info = info;

        /// <summary>Whether the body meets the feature's needs: <see cref="Eligibility.No"/> is a hard veto.</summary>
        public abstract Eligibility Needs(PlanetState s);

        /// <summary>The rarity tier among eligible bodies; the attribute's <see cref="FeatureAttribute.Tier"/> unless refined per body.</summary>
        public virtual Tier Rarity(PlanetState s) => Info.Tier;

        /// <summary>
        /// The chance that an eligible body rolls the feature before weights, 0 to 1. The tier's representative chance
        /// (<see cref="FeatureSelection.TierChance"/>) unless the feature sets its own; the rarity ledger checks the result.
        /// </summary>
        public virtual double Chance(PlanetState s) => FeatureSelection.TierChance(Rarity(s));

        /// <summary>
        /// Favours and archetype priors (research 30 §6.1 F cells, PS-27 soft priors), 1 by default: multiplies the chance and
        /// the keep score. Must be finite and non-negative; <see cref="Eligibility.Favoured"/> and the dominant theme are
        /// applied by selection on top.
        /// </summary>
        public virtual double Weight(PlanetState s, BodyCharacter c) => 1;

        /// <summary>SF numbers this feature cannot share a body with (made symmetric by the registry).</summary>
        public virtual IReadOnlyList<int> Excludes => NoNumbers;

        /// <summary>
        /// SF numbers of which at least one must be on the body ("requires" in research 30 §6.2, the r cells of §6.1);
        /// empty means none.
        /// </summary>
        public virtual IReadOnlyList<int> Requires => NoNumbers;

        /// <summary>
        /// Writes the feature's parameters for this body (research 30 §4.0: geometry on the real body with real gravity,
        /// lengths in real metres, heights in KSP metres). Draw only from <paramref name="r"/>, in a fixed order; append new
        /// draws at the end. <paramref name="w"/> says whether the record is a signature.
        /// </summary>
        public abstract void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w);

        public override string ToString() => _info == null ? GetType().Name : "SF-" + _info.Number.ToString("000", System.Globalization.CultureInfo.InvariantCulture) + " " + _info.Name;
    }
}
