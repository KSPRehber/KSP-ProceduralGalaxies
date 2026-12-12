using ProceduralGalaxies.Core.Surface.Hooks;

namespace ProceduralGalaxies.Core.Surface.Features
{
    public abstract partial class FeatureDef
    {
        /// <summary>
        /// Hands in this feature's cosmetic hooks (surface features W7) through <paramref name="context"/>: ground-map terms
        /// (<see cref="IGroundTerm"/>), scatter rules (<see cref="IScatterRule"/>), air contributions
        /// (<see cref="IAirContribution"/>) and glow contributions (<see cref="IGlowContribution"/>). Called once per body
        /// (and cached per stored surface) for features whose <paramref name="record"/> is in the body's
        /// <see cref="FeatureSet"/> and whose <see cref="FeatureAttribute.Since"/> is at most the spec's version, in registry
        /// order. Hooks are cosmetic: they never change heights, biomes or anything stored, and they read only the record,
        /// the spec and their own arguments. The default adds nothing.
        /// </summary>
        public virtual void Cosmetics(FeatureRecord record, CosmeticContext context) { }
    }
}
