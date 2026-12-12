using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Surface.Composition;
using ProceduralGalaxies.GoldenCheck.Terms;

namespace ProceduralGalaxies.GoldenCheck
{
    /// <summary>
    /// The composition pipeline's cost (surface features W6 row: "empty pipeline ≤ +0.02 µs mean"). W2's <c>--cost-ab</c>
    /// compares builds at a shipped version and cannot map version 5 yet, so this bench compares, in one process and
    /// interleaved body by body, the same golden surfaces as today's version-4 field and relabelled to version 5: with an
    /// empty pipeline (today's code runs), with one identity height term (SF-967: the composed path's fixed cost), with an
    /// identity term at every hook (SF-960), with province and unit site sets only (SF-964), and with the term stubs SF 960-966
    /// together (which replace today's craters, so they come out cheaper than version 4). Per point: <see cref="TerrainField.Sample"/>, <see cref="TerrainField.Height"/>
    /// and the sample with the ground material; per body: the constructor; and the site sets' cube map (build, lookup
    /// through the map, search over every seed). Arms rotate per body and round; the result per arm is the median over
    /// rounds of the mean over bodies, and each difference to version 4 is the median of the per-round differences.
    /// The acceptance figure is the plan's W6 gate, the empty pipeline (the "v5 empty" arm: a version-5 field whose
    /// pipeline is empty, ≤ +0.02 µs mean), printed last. The other arms are the composed path's fixed costs, which every
    /// field with a feature pays (the thread's context, the stage checks, the terms' calls; the general path for substrate
    /// terms, site sets and replaced legacy terms). The main session's ruling of 2026-12-12 books those under wave 1's
    /// allowance, so the bench prints them after the acceptance line as the baseline wave-1 units budget against
    /// (<c>tests/variety/cost-ledger.txt</c>, [W6]).
    /// Pin it to one core (<c>taskset -c 4</c>, a performance core with an idle sibling) on a quiet machine and run it under
    /// .NET and Mono, more than once: a process's code layout moves today's time by about ±0.01 µs.
    /// <para>Usage: <c>GoldenCheck --bench-pipeline [--directions N] [--rounds N] [--every K] [--arms 0,2,...]</c> (defaults 1,000,
    /// 15, 5, every arm; arm 0, today's version 4, always runs, and <c>--arms</c> skips the constructor and cube-map timings).</para>
    /// </summary>
    public static class PipelineBench
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        private static readonly string[] Arms = { "v4 today", "v5 empty", "v5 one term", "v5 identity terms", "v5 site sets", "v5 all stubs" };

        private const int Empty = 1; // the acceptance arm: the plan's W6 gate, the empty pipeline

        /// <summary>What each arm's difference to v4 stands for in the acceptance and baseline lines.</summary>
        private static readonly string[] Meaning =
        {
            "", "the empty pipeline", "one identity height term, lean height path", "identity terms at every hook, general path for the substrate term",
            "province and unit site sets, general path", "the term stubs together, which replace today's craters and can read below v4",
        };

        private static readonly int[] All =
            { TermStubs.NoOp, TermStubs.Dome, TermStubs.FillPlain, TermStubs.Plateau, TermStubs.Provinces, TermStubs.CraterSwap, TermStubs.PaletteSwap };

        private static double _sink;

        public static int Run(string[] args)
        {
            int directions = 1000, rounds = 15, every = 5;
            var on = new bool[Arms.Length];
            for (int a = 0; a < on.Length; a++) on[a] = true;
            bool some = false;
            for (int a = 1; a < args.Length; a++)
            {
                if (args[a] == "--directions") directions = int.Parse(args[++a], Inv);
                else if (args[a] == "--rounds") rounds = int.Parse(args[++a], Inv);
                else if (args[a] == "--every") every = int.Parse(args[++a], Inv);
                else if (args[a] == "--arms")
                {
                    some = true;
                    for (int k = 0; k < on.Length; k++) on[k] = k == 0;
                    foreach (string t in args[++a].Split(',')) on[int.Parse(t, Inv)] = true;
                }
                else throw new ArgumentException("unknown argument " + args[a]);
            }
            Console.WriteLine("runtime: " + Program.RuntimeName());
            var specs = new List<SurfaceSpec>();
            int index = 0;
            foreach (var (_, spec) in Golden.SystemsForSurfaces())
                foreach (var (_, surface) in SurfaceDigest.Surfaces(spec))
                    if (index++ % every == 0) specs.Add(surface);
            Console.WriteLine("pipeline bench: " + specs.Count + " golden surfaces (every " + every + "th of " + index + "), " + directions + " directions, " +
                              rounds + " rounds, " + Arms.Length + " arms interleaved");

            var dirs = new double[3 * directions];
            for (int i = 0; i < directions; i++) SurfaceGenerator.FibonacciDirection(i, directions, out dirs[3 * i], out dirs[3 * i + 1], out dirs[3 * i + 2]);
            // Built body by body, the arms' fields of one body next to each other on the heap, so no arm has a heap region of
            // its own. Layout still moves an arm's time: under .NET the v5-empty arm (today's code on version-5 specs) reads
            // up to about 0.02 µs below v4 on Sample, so read an arm's cost against the run-to-run spread of that arm.
            var fields = new TerrainField[Arms.Length][];
            for (int a = 0; a < Arms.Length; a++) fields[a] = new TerrainField[specs.Count];
            for (int b = 0; b < specs.Count; b++)
                for (int a = 0; a < Arms.Length; a++)
                    if (on[a]) fields[a][b] = Field(a, specs[b]);

            // Warm up every loop on every field.
            for (int a = 0; a < Arms.Length; a++)
                if (on[a])
                for (int b = 0; b < specs.Count; b++)
                    for (int call = 0; call < 3; call++) Time(fields[a][b], call, dirs, Math.Min(64, directions));

            // Per point: [round, arm, call] mean µs over bodies.
            var us = new double[rounds, Arms.Length, 3];
            for (int r = 0; r < rounds; r++)
                for (int b = 0; b < specs.Count; b++)
                    for (int k = 0; k < Arms.Length; k++)
                    {
                        int a = (k + r + b) % Arms.Length;
                        if (!on[a]) continue;
                        for (int call = 0; call < 3; call++) us[r, a, call] += Time(fields[a][b], call, dirs, directions) / specs.Count;
                    }

            string[] calls = { "Sample", "Height", "Sample+material" };
            var delta = new double[Arms.Length, 3];
            for (int call = 0; call < 3; call++)
            {
                Console.WriteLine();
                Console.WriteLine(calls[call] + " (µs per point: median over rounds, min; difference to v4 per round: median, min, max)");
                for (int a = 0; a < Arms.Length; a++)
                {
                    if (!on[a]) continue;
                    var own = new double[rounds];
                    var diff = new double[rounds];
                    for (int r = 0; r < rounds; r++)
                    {
                        own[r] = us[r, a, call];
                        diff[r] = us[r, a, call] - us[r, 0, call];
                    }
                    Array.Sort(own);
                    Array.Sort(diff);
                    delta[a, call] = Median(diff);
                    Console.WriteLine("  " + Arms[a].PadRight(18) + " " + F(Median(own)) + "  min " + F(own[0]) +
                                      (a == 0 ? "" : "   Δ " + Signed(Median(diff)) + "  (" + Signed(diff[0]) + " .. " + Signed(diff[rounds - 1]) + ")"));
                }
            }

            if (some)
            {
                Verdict(delta, on);
                Console.WriteLine("sink " + _sink.ToString("G6", Inv));
                return 0;
            }

            // Constructors: ms per body, the best of three passes.
            Console.WriteLine();
            Console.WriteLine("TerrainField constructor (ms per body, best of 3 passes over the bodies; the slowest body, best of its 3, and its lava lakes)");
            var ctor = new double[Arms.Length];
            var each = new double[Arms.Length, specs.Count];
            for (int a = 0; a < Arms.Length; a++)
            {
                ctor[a] = double.MaxValue;
                for (int b = 0; b < specs.Count; b++) each[a, b] = double.MaxValue;
            }
            for (int pass = 0; pass < 3; pass++)
                for (int a = 0; a < Arms.Length; a++)
                {
                    var sw = Stopwatch.StartNew();
                    for (int b = 0; b < specs.Count; b++)
                    {
                        long t0 = sw.ElapsedTicks;
                        _sink += Field(a, specs[b]).RawMaxM;
                        each[a, b] = Math.Min(each[a, b], (sw.ElapsedTicks - t0) * 1000.0 / Stopwatch.Frequency);
                    }
                    ctor[a] = Math.Min(ctor[a], sw.Elapsed.TotalMilliseconds / specs.Count);
                }
            for (int a = 0; a < Arms.Length; a++)
            {
                int worst = 0;
                for (int b = 1; b < specs.Count; b++)
                    if (each[a, b] > each[a, worst]) worst = b;
                int lakes = 0;
                foreach (LandformInfo i in fields[0][worst].PlacedLandforms)
                    if (i.Kind == LandformKinds.LavaLakes) lakes++;
                Console.WriteLine("  " + Arms[a].PadRight(18) + " " + F(ctor[a], "0.000") + (a == 0 ? "" : "   Δ " + Signed(ctor[a] - ctor[0], "0.000")) +
                                  "   slowest " + F(each[a, worst], "0.000") + " (v4 " + F(each[0, worst], "0.000") + ", " + lakes + " lava lakes)");
            }

            SiteSets();
            Verdict(delta, on);
            Console.WriteLine("sink " + _sink.ToString("G6", Inv));
            return 0;
        }

        /// <summary>
        /// The acceptance line (the plan's W6 gate: the empty pipeline, ≤ +0.02 µs mean) and, under it, the other arms as the
        /// baseline wave 1 budgets against (main-session ruling of 2026-12-12; tests/variety/cost-ledger.txt, [W6]).
        /// </summary>
        private static void Verdict(double[,] delta, bool[] on)
        {
            Console.WriteLine();
            Console.WriteLine("acceptance (plan, W6 row: " + Meaning[Empty] + " ≤ +0.02 µs mean; the \"" + Arms[Empty] + "\" arm): " +
                              (on[Empty] ? Deltas(delta, Empty) + (delta[Empty, 0] <= 0.02 ? "  OK" : "  OVER") : "arm not run"));
            Console.WriteLine("baseline for wave 1 (the composed path's fixed cost a field with features pays, booked under wave 1's allowance):");
            for (int a = Empty + 1; a < Arms.Length; a++)
                if (on[a]) Console.WriteLine("  " + Arms[a].PadRight(18) + " " + Deltas(delta, a) + "  (" + Meaning[a] + ")");
        }

        private static string Deltas(double[,] delta, int arm) =>
            "Sample " + Signed(delta[arm, 0]) + ", Height " + Signed(delta[arm, 1]) + ", Sample+material " + Signed(delta[arm, 2]) + " µs";

        private static TerrainField Field(int arm, SurfaceSpec s)
        {
            switch (arm)
            {
                case 0: return new TerrainField(s);
                case 1: return new TerrainField(TermStubs.Spec(s));
                case 2: return new TerrainField(TermStubs.Spec(s, TermStubs.OneTerm), TermStubs.Registry);
                case 3: return new TerrainField(TermStubs.Spec(s, TermStubs.NoOp), TermStubs.Registry);
                case 4: return new TerrainField(TermStubs.Spec(s, TermStubs.Provinces), TermStubs.Registry);
                default: return new TerrainField(TermStubs.Spec(s, All), TermStubs.Registry);
            }
        }

        /// <summary>µs per point of one call kind over the first <paramref name="n"/> directions.</summary>
        private static double Time(TerrainField f, int call, double[] d, int n)
        {
            double sink = 0;
            var sw = Stopwatch.StartNew();
            switch (call)
            {
                case 0:
                    for (int k = 0; k < n; k++) sink += f.Sample(d[3 * k], d[3 * k + 1], d[3 * k + 2]).R;
                    break;
                case 1:
                    for (int k = 0; k < n; k++) sink += f.Height(d[3 * k], d[3 * k + 1], d[3 * k + 2]);
                    break;
                default:
                    for (int k = 0; k < n; k++) sink += f.Sample(d[3 * k], d[3 * k + 1], d[3 * k + 2], out GroundMaterial m).G + m.Fines;
                    break;
            }
            double t = sw.Elapsed.TotalMilliseconds * 1000 / n;
            _sink += sink;
            return t;
        }

        /// <summary>The cube map at the plan's sizes: build time, bytes, lookups through the map and by search.</summary>
        private static void SiteSets()
        {
            Console.WriteLine();
            Console.WriteLine("site sets (cube map): build ms, bytes, mean candidates per texel, ns per lookup through the map and by search over every seed");
            foreach (var (count, band) in new[] { (4, 0.1), (12, 0.05), (40, 0.05), (40, 0.2), (100, 0.03), (255, 0.02) })
            {
                var r = new Core.Surface.Features.FeatureStream(AddressHash.Combine(0x5349_5445_4245_4E43UL, (ulong)count));
                var xyz = new double[3 * count];
                for (int k = 0; k < count; k++) r.UnitVector(out xyz[3 * k], out xyz[3 * k + 1], out xyz[3 * k + 2]);
                SiteSet set = new SiteSet(xyz, band);
                double build = double.MaxValue;
                for (int pass = 0; pass < 5; pass++)
                {
                    var sw = Stopwatch.StartNew();
                    set = new SiteSet(xyz, band);
                    build = Math.Min(build, sw.Elapsed.TotalMilliseconds);
                }
                long candidates = 0;
                for (int t = 0; t < set.Texels; t++) candidates += set.CandidatesAt(t);
                const int lookups = 200_000;
                var dirs = new double[3 * lookups];
                for (int i = 0; i < lookups; i++) SurfaceGenerator.FibonacciDirection(i, lookups, out dirs[3 * i], out dirs[3 * i + 1], out dirs[3 * i + 2]);
                var h = default(SiteHits);
                double map = double.MaxValue, brute = double.MaxValue;
                for (int pass = 0; pass < 3; pass++)
                {
                    var sw = Stopwatch.StartNew();
                    for (int i = 0; i < lookups; i++)
                    {
                        set.Find(dirs[3 * i], dirs[3 * i + 1], dirs[3 * i + 2], ref h);
                        _sink += h.Weight0;
                    }
                    map = Math.Min(map, sw.Elapsed.TotalMilliseconds * 1e6 / lookups);
                    sw.Restart();
                    for (int i = 0; i < lookups; i++)
                    {
                        set.FindAll(dirs[3 * i], dirs[3 * i + 1], dirs[3 * i + 2], ref h);
                        _sink += h.Weight0;
                    }
                    brute = Math.Min(brute, sw.Elapsed.TotalMilliseconds * 1e6 / lookups);
                }
                Console.WriteLine("  " + count.ToString(Inv).PadLeft(3) + " seeds, band " + band.ToString("0.00", Inv) + ", resolution " + set.Resolution +
                                  (set.HasMap ? "" : " (no map)") + ": build " + F(build, "0.000") + " ms, " + set.Bytes + " bytes, candidates " +
                                  ((double)candidates / set.Texels).ToString("0.00", Inv) + ", map " + F(map, "0.0") + " ns, search " + F(brute, "0.0") + " ns");
            }
        }

        private static double Median(double[] sorted) =>
            sorted.Length % 2 == 1 ? sorted[sorted.Length / 2] : 0.5 * (sorted[sorted.Length / 2 - 1] + sorted[sorted.Length / 2]);

        private static string F(double v, string format = "0.0000") => v.ToString(format, Inv);

        private static string Signed(double v, string format = "0.0000") => (v >= 0 ? "+" : "") + v.ToString(format, Inv);
    }
}
