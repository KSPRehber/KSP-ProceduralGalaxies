using System.Collections.Generic;
using System.Linq;
using ProceduralGalaxies.Core.Surface.Features;
using ProceduralGalaxies.GoldenCheck.Stubs;

namespace ProceduralGalaxies.Core.Tests.Surface.Features
{
    /// <summary>The contract on the stubs' registry (SF 901+): proves the contract itself before real features exist.</summary>
    public abstract class StubContract<T> : FeatureContract<T> where T : FeatureDef
    {
        protected override FeatureRegistry Registry => FeatureStubs.Registry;

        /// <summary>The stubs keep their rules in one list (the census reads it too): this stub's own.</summary>
        protected override IReadOnlyList<FeatureRules.RecordRule> RecordRules => FeatureStubs.Rules.Where(r => r.Number == Def.Number).ToList();
    }

    public sealed class StubImpactBasinContract : StubContract<StubImpactBasin> { }

    public sealed class StubRayCraterContract : StubContract<StubRayCrater> { }

    public sealed class StubMareFillContract : StubContract<StubMareFill> { }

    public sealed class StubScarpSetContract : StubContract<StubScarpSet> { }

    public sealed class StubGrabenFieldContract : StubContract<StubGrabenField> { }

    public sealed class StubWrinkleRidgesContract : StubContract<StubWrinkleRidges> { }

    public sealed class StubRegolithContract : StubContract<StubRegolith> { }

    public sealed class StubIceCrustContract : StubContract<StubIceCrust> { }

    public sealed class StubShieldVolcanoContract : StubContract<StubShieldVolcano> { }

    public sealed class StubLavaFlowsContract : StubContract<StubLavaFlows> { }

    public sealed class StubPateraeContract : StubContract<StubPaterae> { }

    public sealed class StubPlumeDepositsContract : StubContract<StubPlumeDeposits> { }

    public sealed class StubChaosTerrainContract : StubContract<StubChaosTerrain> { }

    public sealed class StubLineaeContract : StubContract<StubLineae> { }

    public sealed class StubGrooveLanesContract : StubContract<StubGrooveLanes> { }

    public sealed class StubPalimpsestContract : StubContract<StubPalimpsest> { }

    public sealed class StubFoldBeltsContract : StubContract<StubFoldBelts> { }

    public sealed class StubContinentalShelvesContract : StubContract<StubContinentalShelves> { }

    public sealed class StubIslandArcsContract : StubContract<StubIslandArcs> { }

    public sealed class StubTesseraContract : StubContract<StubTessera> { }

    public sealed class StubCoronaeContract : StubContract<StubCoronae> { }

    public sealed class StubDuneSeaContract : StubContract<StubDuneSea> { }

    public sealed class StubGlobalGlazeContract : StubContract<StubGlobalGlaze> { }

    public sealed class StubCrustalDichotomyContract : StubContract<StubCrustalDichotomy> { }

    public sealed class StubMonolithFieldContract : StubContract<StubMonolithField>
    {
        /// <summary>Far above an anomaly's band on purpose (the census's out-of-budget path).</summary>
        protected override bool ExpectInsideTierBand => false;
    }

    public sealed class StubCraterChainsContract : StubContract<StubCraterChains> { }

    public sealed class StubPolarLayeredContract : StubContract<StubPolarLayered> { }

    public sealed class StubGlowingVentsContract : StubContract<StubGlowingVents> { }

    public sealed class StubFrostRingsContract : StubContract<StubFrostRings> { }

    public sealed class StubRelicBasinsContract : StubContract<StubRelicBasins> { }

    public sealed class StubMagmaSeaContract : StubContract<StubMagmaSea> { }

    public sealed class StubSmallPitsContract : StubContract<StubSmallPits> { }

    public sealed class StubBoulderFieldsContract : StubContract<StubBoulderFields> { }

    public sealed class StubSecondaryCratersContract : StubContract<StubSecondaryCraters> { }

    public sealed class StubLobateDebrisContract : StubContract<StubLobateDebris> { }
}
