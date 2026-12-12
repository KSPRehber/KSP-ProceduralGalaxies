using System.Collections.Generic;
using System.Threading;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Surface.Composition;
using ProceduralGalaxies.Core.Surface.Features;
using ProceduralGalaxies.Core.Surface.State;
using ProceduralGalaxies.GoldenCheck.Terms;
using Xunit;
using Xunit.Abstractions;

namespace ProceduralGalaxies.Core.Tests.Surface.Composition
{
    public class ReviewSlotLeakTests
    {
        private readonly ITestOutputHelper _out;
        public ReviewSlotLeakTests(ITestOutputHelper o) => _out = o;

        private static readonly FeatureRegistry Reg = FeatureRegistry.Build(new[] { typeof(SelfLookup976) });

        [Fact]
        public void HeightAtADirection_DoesNotDependOnThePreviousSample()
        {
            var records = new List<FeatureRecord> { FeatureWriter.ForTest(976).ToRecord() };
            SurfaceSpec spec = PipelineSpecs.WithVersion(GoldenSurfaces.Specs[0], FeatureSet.FirstVersion, new FeatureSet(TermStubs.Character, records));
            var f = new TerrainField(spec, Reg);
            Assert.Empty(f.CompositionProblems);
            double h1 = 0, h2 = 0, h3 = 0;
            var t = new Thread(() =>
            {
                h1 = f.RawHeightM(0, 1, 0);   // outside the cap, fresh slot
                f.RawHeightM(1, 0, 0);        // inside the cap: the substrate term looks the provinces up
                h2 = f.RawHeightM(0, 1, 0);   // outside again
            });
            t.Start(); t.Join();
            var t2 = new Thread(() => { h3 = f.Sample(0, 1, 0).Height; f.Sample(1, 0, 0); h3 = f.Sample(0, 1, 0).Height - h3; });
            t2.Start(); t2.Join();
            _out.WriteLine("outside fresh " + h1.ToString("R") + ", outside after inside " + h2.ToString("R") + ", sample delta " + h3.ToString("R"));
            Assert.Equal(h1, h2);
            Assert.Equal(0.0, h3);
        }

        [Feature(976, "Review self lookup")]
        private sealed class SelfLookup976 : FeatureDef
        {
            public override Eligibility Needs(PlanetState s) => Eligibility.No;
            public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w) { }

            public override void Compose(FeatureRecord record, ComposeContext context)
            {
                var set = new SiteSet(new[] { 1.0, 0, 0, 0, 0, 1.0 }, 0.1);
                // Documented path: lookUp false, "the registering feature's substrate term looks them up itself".
                context.Sites(SiteRole.Provinces, set, lookUp: false);
                context.Add(new Look(set));
                context.Add(new ByProvince());
            }

            private sealed class Look : SubstrateTerm
            {
                private readonly SiteSet _set;
                // A capped term: the identity outside its cap, as Term.SetCap requires.
                public Look(SiteSet set) { _set = set; SetCap(1, 0, 0, 0.9); }
                public override void Apply(ref FieldContext c) => _set.Find(c.X, c.Y, c.Z, ref c.Provinces);
                public override double MaxShift(in TermRegion region) => 0; // looks up sites only
            }

            private sealed class ByProvince : HeightTerm
            {
                public ByProvince() : base(Stage.Base, HeightBounds.Add(0, 1000)) { }
                // Outside the lookup's cap the hits are "not yet filled" and read 0 (FieldContext's contract).
                public override double Apply(ref FieldContext c, double h) => h + 1000 * c.Provinces.Count;
                public override HeightChange Change(in TermRegion region, double low, double high) => ChangeFromBounds(low, high);
            }
        }
    }
}
