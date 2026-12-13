using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Surface.Composition;
using ProceduralGalaxies.Core.Surface.Features;
using ProceduralGalaxies.Core.Surface.State;
using ProceduralGalaxies.GoldenCheck.Terms;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Surface.Composition
{
    /// <summary>
    /// The lean height path (surface features W6, cost review: the composed path's fixed cost). A pipeline that replaces nothing
    /// and has no substrate evaluates its heights through <c>RawHooked</c>, today's <c>Raw</c> with the stages' terms out of line
    /// and the context filled only at a stage with terms; one whose features only move heights samples through today's
    /// <c>Evaluate</c> over those heights. Both must give exactly what the general path gives (<c>RawGeneral</c> and the
    /// composed evaluation), every output, bit for bit, whatever the terms read and write; and identity terms on the lean path
    /// must evaluate exactly as version 4.
    /// </summary>
    public class LeanPathTests
    {
        private static readonly FeatureRegistry Readers =
            FeatureRegistry.Build(new[] { typeof(EveryHook982), typeof(Reader983), typeof(LateReader984), typeof(ColourReader985), typeof(CraterReader986) });

        private static SurfaceSpec With(SurfaceSpec s, params int[] numbers)
        {
            var records = new List<FeatureRecord>();
            foreach (int n in numbers) records.Add(FeatureWriter.ForTest(n).ToRecord());
            return PipelineSpecs.WithVersion(s, FeatureSet.FirstVersion, new FeatureSet(TermStubs.Character, records));
        }

        [Fact]
        public void OneTerm_TakesTheLeanPath_AndEvaluatesAsVersion4()
        {
            var specs = GoldenSurfaces.Specs;
            Parallel.For(0, specs.Count, i =>
            {
                SurfaceSpec s = specs[i];
                var v4 = new TerrainField(s);
                var v5 = new TerrainField(TermStubs.Spec(s, TermStubs.OneTerm), TermStubs.Registry);
                TerrainPipeline p = v5.Pipeline!;
                Assert.Empty(v5.CompositionProblems);
                Assert.True(p.Lean && !p.ColourSide && p.MovesHeights, "golden body " + i + ": one height term takes the lean path");
                GoldenSurfaces.Same(v4, v5, 600, "golden body " + i + " (" + s.Kind + "/" + s.Style + ")", exactBounds: false);
            });
        }

        [Fact]
        public void IdentityAtEveryHookWithoutSubstrate_TakesTheLeanPath_AndEvaluatesAsVersion4()
        {
            var specs = GoldenSurfaces.Specs;
            Parallel.For(0, specs.Count, i =>
            {
                SurfaceSpec s = specs[i];
                var v4 = new TerrainField(s);
                var v5 = new TerrainField(With(s, 982), Readers);
                TerrainPipeline p = v5.Pipeline!;
                Assert.Empty(v5.CompositionProblems);
                Assert.True(p.Lean && p.ColourSide, "golden body " + i);
                Assert.Equal(5, p.HeightCount);
                GoldenSurfaces.Same(v4, v5, 600, "golden body " + i + " (" + s.Kind + "/" + s.Style + ")", exactBounds: false);
            });
        }

        /// <summary>
        /// The lean path against the general one on the same composition, every output bit for bit (the thread's context and a
        /// fresh one), on every 3rd golden body: the stubs that take it (a dome, a fill, a plateau, one term), terms that read
        /// every part of the context at every stage and write some of it inside caps (marks, the ranges, the bowls), terms at
        /// the late stages only (on bodies with dune seas the fills run between the sand and the dunes), colour terms only (no
        /// height hook fills the context), and crater-stage terms only.
        /// </summary>
        [Fact]
        public void LeanPath_EqualsTheGeneralPath()
        {
            var specs = GoldenSurfaces.Specs;
            var compositions = new List<(string Name, Func<SurfaceSpec, SurfaceSpec> Spec, FeatureRegistry Registry)>
            {
                ("dome", s => TermStubs.Spec(s, TermStubs.Dome), TermStubs.Registry),
                ("fill plain", s => TermStubs.Spec(s, TermStubs.FillPlain), TermStubs.Registry),
                ("plateau", s => TermStubs.Spec(s, TermStubs.Plateau), TermStubs.Registry),
                ("one term", s => TermStubs.Spec(s, TermStubs.OneTerm), TermStubs.Registry),
                ("dome, fill, plateau, one term", s => TermStubs.Spec(s, TermStubs.Dome, TermStubs.FillPlain, TermStubs.Plateau, TermStubs.OneTerm), TermStubs.Registry),
                ("identity at every hook", s => With(s, 982), Readers),
                ("readers and writers", s => With(s, 983), Readers),
                ("late readers", s => With(s, 984), Readers),
                ("colour readers", s => With(s, 985), Readers),
                ("crater readers", s => With(s, 986), Readers),
                ("every reader", s => With(s, 982, 983, 984, 985, 986), Readers),
            };
            int lean = 0, dunes = 0;
            Parallel.For(0, (specs.Count + 2) / 3, k =>
            {
                SurfaceSpec s = specs[3 * k];
                bool erg = false;
                foreach (LandformInfo l in new TerrainField(s).PlacedLandforms) erg |= l.Kind == LandformKinds.DuneSeas;
                if (erg) System.Threading.Interlocked.Increment(ref dunes);
                foreach (var (name, spec, registry) in compositions)
                {
                    SurfaceSpec c = spec(s);
                    var a = new TerrainField(c, registry);
                    var b = new TerrainField(c, registry);
                    Assert.Empty(a.CompositionProblems);
                    Assert.True(a.Pipeline!.Lean, name + " takes the lean path");
                    b.Pipeline!.UseGeneralPath();
                    System.Threading.Interlocked.Increment(ref lean);
                    string label = "golden body " + 3 * k + " (" + s.Kind + "/" + s.Style + "), " + name;
                    GoldenSurfaces.Same(a, b, 300, label);
                    // The fresh context (the composed evaluation, general path) against the thread's (lean path).
                    for (int i = 0; i < 64; i++)
                    {
                        SurfaceGenerator.FibonacciDirection(i, 64, out double x, out double y, out double z);
                        SurfaceSample fa = a.SampleFresh(x, y, z, out GroundMaterial ma), sb = b.Sample(x, y, z, out GroundMaterial mb);
                        Assert.True(GoldenSurfaces.Bits(fa.Height) == GoldenSurfaces.Bits(sb.Height) && GoldenSurfaces.Bits(fa.R) == GoldenSurfaces.Bits(sb.R) &&
                                    GoldenSurfaces.Bits(fa.G) == GoldenSurfaces.Bits(sb.G) && GoldenSurfaces.Bits(fa.B) == GoldenSurfaces.Bits(sb.B) &&
                                    fa.Biome == sb.Biome && GoldenSurfaces.Bits(fa.Glow) == GoldenSurfaces.Bits(sb.Glow) &&
                                    GoldenSurfaces.Bits(ma.Rock) == GoldenSurfaces.Bits(mb.Rock) && GoldenSurfaces.Bits(ma.StrataM) == GoldenSurfaces.Bits(mb.StrataM),
                            label + ": the fresh context differs at direction " + i);
                        Assert.True(GoldenSurfaces.Bits(a.RawHeightFresh(x, y, z)) == GoldenSurfaces.Bits(b.RawHeightM(x, y, z)), label + ": fresh raw height at direction " + i);
                    }
                }
            });
            Assert.True(lean > 3000, lean + " compositions compared");
            Assert.True(dunes > 10, dunes + " bodies with dune seas (the fills between the sand and the dunes)");
        }

        // The test's features (SF 982-986: stubs, never eligible; tests put their records on specs).

        private abstract class LocalFeature : FeatureDef
        {
            public override Eligibility Needs(PlanetState s) => Eligibility.No;

            public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w) { }
        }

        /// <summary>Every part of the context a term can read, mixed into one number (marks from the slot given).</summary>
        private static double Mix(ref FieldContext c, int slot) =>
            c.X + 2 * c.Y + 3 * c.Z + 5 * c.C + 7 * c.Ridge + 11 * c.Bowl + 13 * c.BigBowl + 1e-4 * c.Height + 17 * c.Band + 19 * c.Noise + 23 * c.Pattern +
            29 * c.Cap + 31 * c.Marks.Get(slot) + 37 * c.Provinces.Count + 41 * c.Units.Count + 43 * c.Plates.Count;

        private sealed class AddMix : HeightTerm
        {
            private readonly int _slot, _write;

            /// <param name="write">0 none, 1 the ranges, 2 the bowls, 3 the big bowls, 4 the mark (inside the term's cap)</param>
            public AddMix(Stage stage, int slot, int write, bool cap) : base(stage, HeightBounds.Add(-1, 1))
            {
                _slot = slot;
                _write = write;
                if (cap) SetCap(0, 0.6, 0.8, 0.2);
            }

            public override double Apply(ref FieldContext c, double h)
            {
                double v = h + 1e-3 * Mix(ref c, _slot);
                switch (_write)
                {
                    case 1: c.Ridge += 0.25; break;
                    case 2: c.Bowl = 0.5; break;
                    case 3: c.BigBowl = 0.75; break;
                    case 4: c.Marks.Max(_slot, 0.5 + 0.25 * c.X); break;
                }
                return v;
            }

            public override HeightChange Change(in TermRegion region, double low, double high) => ChangeFromBounds(low, high);
        }

        private sealed class TintMix : ColourTerm
        {
            private readonly int _slot;

            public TintMix(Stage stage, int slot) : base(stage) => _slot = slot;

            public override SurfaceColor Apply(ref FieldContext c, SurfaceColor col) => col.Scaled(1 + 1e-4 * Mix(ref c, _slot));
        }

        private sealed class ClaimMix : BiomeTerm
        {
            private readonly int _slot;

            public ClaimMix(int slot) : base(Stage.Constructs, BiomeCategory.Mesas, 450) => _slot = slot;

            public override bool Claims(ref FieldContext c) => Mix(ref c, _slot) > 30;
        }

        private sealed class GlowMix : GlowTerm
        {
            private readonly int _slot;

            public GlowMix(int slot) : base(Stage.Glow) => _slot = slot;

            public override double Apply(ref FieldContext c, double glow) => Math.Max(glow, 1e-3 * Math.Abs(Mix(ref c, _slot)));
        }

        private sealed class MaterialMix : MaterialTerm
        {
            private readonly int _slot;

            public MaterialMix(int slot) : base(Stage.Constructs) => _slot = slot;

            public override void Apply(ref FieldContext c, ref GroundMaterial m) => m.Fines = (float)Math.Min(1, Math.Abs(m.Fines + 1e-3 * Mix(ref c, _slot)));
        }

        /// <summary>Identity terms at every height and colour stage, a biome claim that never claims, material and glow: no substrate.</summary>
        [Feature(982, "Test identity hooks without substrate")]
        private sealed class EveryHook982 : LocalFeature
        {
            public override void Compose(FeatureRecord record, ComposeContext context)
            {
                for (Stage st = Stage.Base; st <= Stage.Overprints; st++) context.Add(new Same(st));
                for (Stage st = Stage.Base; st <= Stage.Glow; st++) context.Add(new Keep(st));
                context.Add(new Never());
                context.Add(new NoMaterial());
                context.Add(new NoGlow());
            }

            private sealed class Same : HeightTerm
            {
                public Same(Stage s) : base(s, HeightBounds.Add(0, 0)) { }

                public override double Apply(ref FieldContext c, double h) => h;

                public override HeightChange Change(in TermRegion region, double low, double high) => HeightChange.None;
            }

            private sealed class Keep : ColourTerm
            {
                public Keep(Stage s) : base(s) { }

                public override SurfaceColor Apply(ref FieldContext c, SurfaceColor col) => col;
            }

            private sealed class Never : BiomeTerm
            {
                public Never() : base(Stage.Base, BiomeCategory.Midlands, 500) { }

                public override bool Claims(ref FieldContext c) => false;
            }

            private sealed class NoMaterial : MaterialTerm
            {
                public NoMaterial() : base(Stage.Base) { }

                public override void Apply(ref FieldContext c, ref GroundMaterial m) { }
            }

            private sealed class NoGlow : GlowTerm
            {
                public NoGlow() : base(Stage.Glow) { }

                public override double Apply(ref FieldContext c, double glow) => glow;
            }
        }

        /// <summary>
        /// A reader at every height stage, writers inside caps (the mark at the base, the ranges at the base, the bowls before
        /// the craters, the big bowls at the craters), and colour, biome, glow and material readers.
        /// </summary>
        [Feature(983, "Test readers and writers")]
        private sealed class Reader983 : LocalFeature
        {
            public override void Compose(FeatureRecord record, ComposeContext context)
            {
                int slot = context.Mark();
                context.Add(new AddMix(Stage.Base, slot, 4, false));
                context.Add(new AddMix(Stage.Base, slot, 1, true));
                context.Add(new AddMix(Stage.Constructs, slot, 2, true));
                context.Add(new AddMix(Stage.Craters, slot, 3, true));
                context.Add(new AddMix(Stage.Craters, slot, 0, false));
                context.Add(new AddMix(Stage.Fills, slot, 0, false));
                context.Add(new AddMix(Stage.Overprints, slot, 0, false));
                for (Stage st = Stage.Base; st <= Stage.Glow; st++) context.Add(new TintMix(st, slot));
                context.Add(new ClaimMix(slot));
                context.Add(new GlowMix(slot));
                context.Add(new MaterialMix(slot));
            }
        }

        /// <summary>Readers at the fills and overprints only (with a mark written at the fills), and colour readers.</summary>
        [Feature(984, "Test late readers")]
        private sealed class LateReader984 : LocalFeature
        {
            public override void Compose(FeatureRecord record, ComposeContext context)
            {
                int slot = context.Mark();
                context.Add(new AddMix(Stage.Fills, slot, 4, false));
                context.Add(new AddMix(Stage.Overprints, slot, 0, false));
                context.Add(new TintMix(Stage.Overprints, slot));
            }
        }

        /// <summary>Colour, biome, glow and material readers only: no height hook fills the context.</summary>
        [Feature(985, "Test colour readers")]
        private sealed class ColourReader985 : LocalFeature
        {
            public override void Compose(FeatureRecord record, ComposeContext context)
            {
                for (Stage st = Stage.Base; st <= Stage.Glow; st++) context.Add(new TintMix(st, -1));
                context.Add(new ClaimMix(-1));
                context.Add(new GlowMix(-1));
                context.Add(new MaterialMix(-1));
            }
        }

        /// <summary>Readers at the craters only (one writing the big bowls inside a cap), and a colour reader.</summary>
        [Feature(986, "Test crater readers")]
        private sealed class CraterReader986 : LocalFeature
        {
            public override void Compose(FeatureRecord record, ComposeContext context)
            {
                context.Add(new AddMix(Stage.Craters, -1, 3, true));
                context.Add(new AddMix(Stage.Craters, -1, 0, false));
                context.Add(new TintMix(Stage.Constructs, -1));
            }
        }
    }
}
