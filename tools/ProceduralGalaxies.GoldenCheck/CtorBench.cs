using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Surface.Composition;
using ProceduralGalaxies.Core.Surface.Features;
using ProceduralGalaxies.Core.Surface.State;
using ProceduralGalaxies.GoldenCheck.Terms;

namespace ProceduralGalaxies.GoldenCheck
{
    /// <summary>
    /// <c>--bench-ctor [reps]</c> (surface features W6): the <see cref="TerrainField"/> constructor per golden body, grouped by
    /// the body's lava lakes (where the levels work), by arm: today's field; one identity term; every term stub; one identity
    /// term with no cap at stage 3 (what review round 5's "width term" was: a capless term the levels must account for); the
    /// provinces' site sets (a substrate shift); site sets with the capless term; three capless terms; every stub with the
    /// capless term. Per arm the mean over the bodies of each body's best of <c>reps</c> constructions, and the slowest body.
    /// The plan's budget: 1 ms per body under Mono for everything. Environment: <c>PG_CTOR_FROM</c> (least lake count, 0-4;
    /// default 1), <c>PG_CTOR_TAKE</c> (bodies per group; default 40).
    /// </summary>
    public static class CtorBench
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private static double _sink;

        /// <summary>The capless identity terms' features (SF 968 and 969; 967 is the one-term stub).</summary>
        private const int Capless = 968, Capless2 = 969;

        /// <summary>The bench's own features (registered beside the term stubs, only here).</summary>
        public static IEnumerable<Type> Types() => new[] { typeof(CaplessTerm), typeof(CaplessTerm2) };

        private static SurfaceSpec With(SurfaceSpec s, int[] stubs, params int[] extra)
        {
            var list = new List<FeatureRecord>();
            foreach (int n in stubs) list.Add(TermStubs.Record(n, s.Seed));
            foreach (int n in extra) list.Add(FeatureWriter.ForTest(n).ToRecord());
            list.Sort((a, b) => a.Number.CompareTo(b.Number));
            return PipelineSpecs.WithVersion(s, FeatureSet.FirstVersion, new FeatureSet(TermStubs.Character, list));
        }

        public static int Run(string[] args)
        {
            var types = new List<Type>(TermStubs.Types());
            types.AddRange(Types());
            FeatureRegistry reg = FeatureRegistry.Build(types, allowStubs: true);
            Console.WriteLine("runtime: " + Program.RuntimeName());
            var byLakes = new List<(string Id, SurfaceSpec Spec)>[5];
            for (int i = 0; i < 5; i++) byLakes[i] = new List<(string, SurfaceSpec)>();
            int all = 0;
            foreach (var (_, spec) in Golden.SystemsForSurfaces())
                foreach (var (kb, s) in SurfaceDigest.Surfaces(spec))
                {
                    all++;
                    byLakes[Math.Min(4, Math.Min(s.Landforms.LavaLakeCount, s.Features.VolcanoCount))].Add((kb.Id.ToString(), s));
                }
            Console.WriteLine("golden surfaces " + all + "; by lava lakes: " + string.Join(", ", Array.ConvertAll(byLakes, l => l.Count.ToString(Inv))));
            int[] none = Array.Empty<int>();
            int[] allStubs = { TermStubs.NoOp, TermStubs.Dome, TermStubs.FillPlain, TermStubs.Plateau, TermStubs.Provinces, TermStubs.CraterSwap, TermStubs.PaletteSwap };
            var arms = new (string Name, Func<SurfaceSpec, TerrainField> Make)[]
            {
                ("v4 today", s => new TerrainField(s)),
                ("v5 one term", s => new TerrainField(TermStubs.Spec(s, TermStubs.OneTerm), reg)),
                ("v5 identity terms", s => new TerrainField(TermStubs.Spec(s, TermStubs.NoOp), reg)),
                ("v5 all stubs", s => new TerrainField(TermStubs.Spec(s, allStubs), reg)),
                ("v5 one capless term", s => new TerrainField(With(s, none, Capless), reg)),
                ("v5 site sets", s => new TerrainField(TermStubs.Spec(s, TermStubs.Provinces), reg)),
                ("v5 sites+capless", s => new TerrainField(With(s, new[] { TermStubs.Provinces }, Capless), reg)),
                ("v5 three capless", s => new TerrainField(With(s, new[] { TermStubs.OneTerm }, Capless, Capless2), reg)),
                ("v5 allstubs+capless", s => new TerrainField(With(s, allStubs, Capless), reg)),
            };
            int reps = args.Length > 1 ? int.Parse(args[1], Inv) : 7;
            int from = int.Parse(Environment.GetEnvironmentVariable("PG_CTOR_FROM") ?? "1", Inv);
            int most = int.Parse(Environment.GetEnvironmentVariable("PG_CTOR_TAKE") ?? "40", Inv);
            for (int lakes = from; lakes < 5; lakes++)
            {
                var list = byLakes[lakes];
                if (list.Count == 0) continue;
                int take = Math.Min(list.Count, most);
                Console.WriteLine();
                Console.WriteLine(lakes + " lava lakes (" + take + " of " + list.Count + " bodies), ms per constructor: mean of each body's best of " + reps +
                                  ", the slowest body");
                foreach (var (name, make) in arms)
                {
                    for (int b = 0; b < take; b++) _sink += make(list[b].Spec).RawMaxM; // warm-up
                    double sum = 0, max = 0;
                    string worst = "";
                    for (int b = 0; b < take; b++)
                    {
                        double best = double.MaxValue;
                        for (int r = 0; r < reps; r++)
                        {
                            var sw = Stopwatch.StartNew();
                            _sink += make(list[b].Spec).RawMaxM;
                            best = Math.Min(best, sw.Elapsed.TotalMilliseconds);
                        }
                        sum += best;
                        if (best > max)
                        {
                            max = best;
                            worst = list[b].Id;
                        }
                    }
                    Console.WriteLine("  " + name.PadRight(22) + (sum / take).ToString("0.000", Inv) + "  max " + max.ToString("0.000", Inv) + " " + worst);
                }
            }
            Console.WriteLine("sink " + _sink.ToString("G4", Inv));
            return 0;
        }
    }

    /// <summary>A capless identity height term at stage 3 (the bench's stand-in for any term with no cap).</summary>
    [Feature(968, "Bench capless term", Stage = Stage.Craters, Tier = Tier.Rare, Cost = CostClass.Field, Channels = Channels.Height)]
    public sealed class CaplessTerm : TermStub
    {
        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w) { }

        public override void Compose(FeatureRecord record, ComposeContext context) => context.Add(new Term());

        private sealed class Term : HeightTerm
        {
            public Term() : base(Stage.Craters, HeightBounds.Add(0, 0)) { }

            public override double Apply(ref FieldContext c, double h) => h;

            public override HeightChange Change(in TermRegion region, double low, double high) => HeightChange.None;
        }
    }

    /// <summary>A second capless identity height term, at stage 5.</summary>
    [Feature(969, "Bench capless term 2", Stage = Stage.Overprints, Tier = Tier.Rare, Cost = CostClass.Field, Channels = Channels.Height)]
    public sealed class CaplessTerm2 : TermStub
    {
        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w) { }

        public override void Compose(FeatureRecord record, ComposeContext context) => context.Add(new Term());

        private sealed class Term : HeightTerm
        {
            public Term() : base(Stage.Overprints, HeightBounds.Add(0, 0)) { }

            public override double Apply(ref FieldContext c, double h) => h;

            public override HeightChange Change(in TermRegion region, double low, double high) => HeightChange.None;
        }
    }
}
