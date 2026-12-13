using ProceduralGalaxies.Core.Surface.Features;
using ProceduralGalaxies.GoldenCheck.Terms;

namespace ProceduralGalaxies.Core.Tests.Surface.Features
{
    /// <summary>The feature contract on the composition pipeline's term stubs (SF 960-967, <see cref="TermStubs"/>), with their own registry.</summary>
    public abstract class TermStubContract<T> : FeatureContract<T> where T : FeatureDef
    {
        protected override FeatureRegistry Registry => TermStubs.Registry;

        /// <summary>Never selected (chance 0): they test the composition pipeline, not rarity.</summary>
        /// <remarks>
        /// The orbit-visibility fact (W8) is opted into by the term stubs that paint a province-sized change (fill plain,
        /// provinces, crater swap, palette swap). The dome, plateau and one-term stubs change under 0.2 % of the sphere on
        /// some bodies (0.13-0.17 %, or nothing): they would not count as signatures from orbit, and are not signatures.
        /// </remarks>
        protected override bool ExpectInsideTierBand => false;
    }

    public sealed class StubNoOpTermsContract : TermStubContract<StubNoOpTerms> { }

    public sealed class StubDomeContract : TermStubContract<StubDome> { }

    public sealed class StubFillPlainContract : TermStubContract<StubFillPlain>
    {
        protected override bool ExpectVisibleFromOrbit => true;
    }

    public sealed class StubPlateauContract : TermStubContract<StubPlateau> { }

    public sealed class StubProvincesContract : TermStubContract<StubProvinces>
    {
        protected override bool ExpectVisibleFromOrbit => true;
    }

    public sealed class StubCraterSwapContract : TermStubContract<StubCraterSwap>
    {
        protected override bool ExpectVisibleFromOrbit => true;
    }

    public sealed class StubPaletteSwapContract : TermStubContract<StubPaletteSwap>
    {
        protected override bool ExpectVisibleFromOrbit => true;
    }

    public sealed class StubOneTermContract : TermStubContract<StubOneTerm> { }
}
