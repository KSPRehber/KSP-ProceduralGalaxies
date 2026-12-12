using ProceduralGalaxies.Core.Surface.Features;
using ProceduralGalaxies.GoldenCheck.Terms;

namespace ProceduralGalaxies.Core.Tests.Surface.Features
{
    /// <summary>The feature contract on the composition pipeline's term stubs (SF 960-967, <see cref="TermStubs"/>), with their own registry.</summary>
    public abstract class TermStubContract<T> : FeatureContract<T> where T : FeatureDef
    {
        protected override FeatureRegistry Registry => TermStubs.Registry;
    }

    public sealed class StubNoOpTermsContract : TermStubContract<StubNoOpTerms> { }

    public sealed class StubDomeContract : TermStubContract<StubDome> { }

    public sealed class StubFillPlainContract : TermStubContract<StubFillPlain> { }

    public sealed class StubPlateauContract : TermStubContract<StubPlateau> { }

    public sealed class StubProvincesContract : TermStubContract<StubProvinces> { }

    public sealed class StubCraterSwapContract : TermStubContract<StubCraterSwap> { }

    public sealed class StubPaletteSwapContract : TermStubContract<StubPaletteSwap> { }

    public sealed class StubOneTermContract : TermStubContract<StubOneTerm> { }
}
