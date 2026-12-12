using ProceduralGalaxies.Core.Surface.Composition;

namespace ProceduralGalaxies.Core.Surface.Features
{
    public abstract partial class FeatureDef
    {
        /// <summary>
        /// Adds this feature's terms to a body's terrain field (surface features W6, the composition pipeline): height terms at
        /// their stages, colour, biome, material and glow terms, substrate terms and site sets, through
        /// <paramref name="context"/>. Called once per body when a <see cref="TerrainField"/> of surface version 5 or later
        /// is built, in registry order (stage, then SF number), only for features whose <paramref name="record"/> is in the
        /// body's <see cref="FeatureSet"/> and whose <see cref="FeatureAttribute.Since"/> is at most the spec's version.
        /// <para>Everything the terms need must come from the record (its values and <see cref="FeatureRecord.Seed"/>), the
        /// spec and <paramref name="context"/>'s helpers: never another feature's record or draws. Terms draw in KSP metres on
        /// the KSP radius (<see cref="ComposeContext.RadiusM"/>); a record's lengths are whatever its stored form says
        /// (<see cref="Draw"/> and <see cref="FeatureSet.Scaled"/>). The default adds nothing (a spec-only or cosmetic
        /// feature).</para>
        /// <para>A feature that declares <see cref="FeatureAttribute.Replaces"/> has those legacy terms skipped on the body
        /// once it composes without throwing.</para>
        /// </summary>
        public virtual void Compose(FeatureRecord record, ComposeContext context) { }
    }
}
