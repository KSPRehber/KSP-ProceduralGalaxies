using System;
using System.Collections.Generic;
using System.Threading;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Surface.Composition;
using ProceduralGalaxies.Core.Surface.Features;
using ProceduralGalaxies.Core.Surface.State;
using ProceduralGalaxies.GoldenCheck.Terms;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Surface.Composition
{
    /// <summary>
    /// The field's per-thread context reads exactly as a zeroed one (surface features W6; review finding: a site lookup a term
    /// made itself, outside the pipeline's own lookups, leaked into the next vertex on the same thread). Every output of
    /// fields whose terms write every part of the context, some only inside caps, is compared bit for bit with evaluations in
    /// a fresh, zeroed context, after the thread evaluated the same directions forward, in reverse, and interleaved with
    /// another field (the slot then changes owner).
    /// </summary>
    public class ContextSlotTests
    {
        private static readonly FeatureRegistry Writers = FeatureRegistry.Build(new[] { typeof(SelfLookup980), typeof(Scribbler981) });

        private static SurfaceSpec WritersSpec(SurfaceSpec s)
        {
            var records = new List<FeatureRecord> { FeatureWriter.ForTest(980).ToRecord(), FeatureWriter.ForTest(981).ToRecord() };
            return PipelineSpecs.WithVersion(s, FeatureSet.FirstVersion, new FeatureSet(TermStubs.Character, records));
        }

        /// <summary>Every output at one direction: the sample with and without material, Height and the raw height.</summary>
        private static double[] Outputs(TerrainField f, double x, double y, double z, bool fresh)
        {
            SurfaceSample a;
            GroundMaterial m;
            double raw;
            if (fresh)
            {
                a = f.SampleFresh(x, y, z, out m);
                raw = f.RawHeightFresh(x, y, z);
            }
            else
            {
                a = f.Sample(x, y, z, out m);
                raw = f.RawHeightM(x, y, z);
            }
            SurfaceSample b = fresh ? a : f.Sample(x, y, z);
            double h = fresh ? a.Height : f.Height(x, y, z);
            return new[]
            {
                a.Height, a.R, a.G, a.B, a.A, a.Glow, a.Biome, m.Rock, m.Fines, m.Crust, m.Frost, m.StrataM, b.Height, b.R, b.G, b.B, b.Biome, h, raw,
            };
        }

        [Fact]
        public void SlotReadsAsAZeroedContext_InAnyOrder()
        {
            IReadOnlyList<SurfaceSpec> golden = GoldenSurfaces.Specs;
            int[] all = { TermStubs.NoOp, TermStubs.Dome, TermStubs.FillPlain, TermStubs.Plateau, TermStubs.Provinces, TermStubs.CraterSwap, TermStubs.PaletteSwap };
            string? failure = null;
            int compared = 0;
            var t = new Thread(() =>
            {
                for (int b = 0; b < golden.Count && failure == null; b += 97)
                {
                    // The writers' caps cover a third of the sphere around +x: directions on both sides, in and out.
                    var fields = new[]
                    {
                        new TerrainField(WritersSpec(golden[b]), Writers),
                        new TerrainField(TermStubs.Spec(golden[b], all), TermStubs.Registry),
                        new TerrainField(TermStubs.Spec(golden[b], TermStubs.Provinces), TermStubs.Registry),
                    };
                    const int n = 400;
                    var dirs = new (double X, double Y, double Z)[n];
                    for (int i = 0; i < n; i++) SurfaceGenerator.FibonacciDirection(i, n, out dirs[i].X, out dirs[i].Y, out dirs[i].Z);
                    var expected = new double[fields.Length][][];
                    for (int f = 0; f < fields.Length; f++)
                    {
                        expected[f] = new double[n][];
                        for (int i = 0; i < n; i++) expected[f][i] = Outputs(fields[f], dirs[i].X, dirs[i].Y, dirs[i].Z, true);
                    }
                    // Each field alone forward, then alone in reverse (the slot keeps its owner from call to call), then the fields
                    // interleaved direction by direction (the slot changes owner every call).
                    for (int pass = 0; pass < 3 && failure == null; pass++)
                        for (int k = 0; k < n * fields.Length && failure == null; k++)
                        {
                            int f = pass < 2 ? k / n : k % fields.Length, step = pass < 2 ? k % n : k / fields.Length;
                            int i = pass == 1 ? n - 1 - step : step;
                            double[] got = Outputs(fields[f], dirs[i].X, dirs[i].Y, dirs[i].Z, false);
                            for (int o = 0; o < got.Length; o++)
                                if (BitConverter.DoubleToInt64Bits(got[o]) != BitConverter.DoubleToInt64Bits(expected[f][i][o]))
                                {
                                    failure = "golden body " + b + ", field " + f + ", pass " + pass + ", direction " + i + ", output " + o + ": " +
                                              got[o].ToString("R") + " against a zeroed context's " + expected[f][i][o].ToString("R");
                                    break;
                                }
                            compared++;
                        }
                }
            });
            t.Start();
            t.Join();
            Assert.True(failure == null, failure);
            Assert.True(compared > 10_000, compared + " evaluations compared");
        }

        // The test's features (SF 980-981: stubs, never eligible; tests put their records on specs).

        private abstract class LocalFeature : FeatureDef
        {
            public override Eligibility Needs(PlanetState s) => Eligibility.No;

            public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w) { }
        }

        /// <summary>
        /// Registers provinces without the pipeline's lookup (the documented path: its substrate term looks them up itself, here
        /// only inside a cap) and moves heights and colours by them everywhere: outside the cap the hits must read 0.
        /// </summary>
        [Feature(980, "Test self lookup")]
        private sealed class SelfLookup980 : LocalFeature
        {
            public override void Compose(FeatureRecord record, ComposeContext context)
            {
                var set = new SiteSet(new[] { 1.0, 0, 0, 0, 0, 1.0, 0, 1, 0 }, 0.3);
                context.Sites(SiteRole.Provinces, set, lookUp: false);
                context.Add(new Look(set));
                context.Add(new ByProvince());
                context.Add(new Tint());
            }

            private sealed class Look : SubstrateTerm
            {
                private readonly SiteSet _set;

                public Look(SiteSet set)
                {
                    _set = set;
                    SetCap(1, 0, 0, 0.5);
                }

                public override void Apply(ref FieldContext c) => _set.Find(c.X, c.Y, c.Z, ref c.Provinces);

                public override double MaxShift(in TermRegion region) => 0; // looks up sites only
            }

            private sealed class ByProvince : HeightTerm
            {
                public ByProvince() : base(Stage.Base, HeightBounds.Add(0, 1000)) { }

                public override double Apply(ref FieldContext c, double h) => h + 100 * c.Provinces.Count + 50 * c.Provinces.Weight0;

                public override HeightChange Change(in TermRegion region, double low, double high) => ChangeFromBounds(low, high);
            }

            private sealed class Tint : ColourTerm
            {
                public Tint() : base(Stage.Overprints) { }

                public override SurfaceColor Apply(ref FieldContext c, SurfaceColor col) => col.Scaled(1 - 0.05 * c.Provinces.Count);
            }
        }

        /// <summary>
        /// Writes every other part of the context inside caps (a role no feature registered, marks, the colour-stage values
        /// before they are set) and reads them everywhere: whatever an earlier vertex left must read 0.
        /// </summary>
        [Feature(981, "Test scribbler")]
        private sealed class Scribbler981 : LocalFeature
        {
            public override void Compose(FeatureRecord record, ComposeContext context)
            {
                int slot = context.Mark();
                var plates = new SiteSet(new[] { 0.0, 1, 0, 0, -1, 0 }, 0.5);
                context.Add(new Write(plates, slot));
                context.Add(new Read(slot));
                context.Add(new Paint(slot));
                context.Add(new Claim(slot));
                context.Add(new Shine(slot));
                context.Add(new Rough(slot));
            }

            private sealed class Write : HeightTerm
            {
                private readonly SiteSet _plates;
                private readonly int _slot;

                public Write(SiteSet plates, int slot) : base(Stage.Constructs, HeightBounds.Add(0, 0))
                {
                    _plates = plates;
                    _slot = slot;
                    SetCap(0.6, 0.8, 0, 0.6);
                }

                public override double Apply(ref FieldContext c, double h)
                {
                    _plates.Find(c.X, c.Y, c.Z, ref c.Plates);
                    _plates.Find(-c.X, -c.Y, -c.Z, ref c.Units);
                    c.Marks.Set(_slot, 0.75);
                    c.Height = c.Band = c.Noise = c.Pattern = c.Cap = 123;
                    c.Ridge += 0.5;
                    c.Bowl = c.BigBowl = 0.25;
                    return h;
                }

                public override HeightChange Change(in TermRegion region, double low, double high) => HeightChange.None;
            }

            private sealed class Read : HeightTerm
            {
                private readonly int _slot;

                public Read(int slot) : base(Stage.Craters, HeightBounds.Add(-1e6, 1e6)) => _slot = slot;

                public override double Apply(ref FieldContext c, double h) =>
                    h + 10 * c.Marks.Get(_slot) + c.Plates.Count + 3 * c.Units.Count + 0.001 * (c.Height + c.Band + c.Noise + c.Pattern + c.Cap);

                public override HeightChange Change(in TermRegion region, double low, double high) => ChangeFromBounds(low, high);
            }

            private sealed class Paint : ColourTerm
            {
                private readonly int _slot;

                public Paint(int slot) : base(Stage.Base) => _slot = slot;

                public override SurfaceColor Apply(ref FieldContext c, SurfaceColor col) =>
                    col.Scaled(1 - 0.2 * c.Marks.Get(_slot) - 0.01 * c.Plates.Count - 0.001 * c.Cap);
            }

            private sealed class Claim : BiomeTerm
            {
                private readonly int _slot;

                public Claim(int slot) : base(Stage.Constructs, BiomeCategory.Mesas, 990) => _slot = slot;

                public override bool Claims(ref FieldContext c) => c.Marks.Get(_slot) > 0.5 && c.Plates.Count > 0;
            }

            private sealed class Shine : GlowTerm
            {
                private readonly int _slot;

                public Shine(int slot) : base(Stage.Glow) => _slot = slot;

                public override double Apply(ref FieldContext c, double glow) => Math.Max(glow, 0.3 * c.Marks.Get(_slot) + 0.01 * c.Units.Count);
            }

            private sealed class Rough : MaterialTerm
            {
                private readonly int _slot;

                public Rough(int slot) : base(Stage.Constructs) => _slot = slot;

                public override void Apply(ref FieldContext c, ref GroundMaterial m) => m.Rock = (float)Math.Min(1, m.Rock + c.Marks.Get(_slot) + 0.01 * c.Plates.Count);
            }
        }
    }
}
