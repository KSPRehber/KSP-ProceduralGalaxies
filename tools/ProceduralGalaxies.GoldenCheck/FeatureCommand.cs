using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Surface.Features;
using ProceduralGalaxies.Core.Surface.State;
using ProceduralGalaxies.Core.Surface.Variety;
using ProceduralGalaxies.Core.Systems;
using ProceduralGalaxies.GoldenCheck.Stubs;

namespace ProceduralGalaxies.GoldenCheck
{
    /// <summary>
    /// Surface features W5 commands.
    /// <list type="bullet">
    /// <item><c>--features-manifest &lt;file&gt; [-write] [-stubs]</c>: renders the feature manifest
    /// (<see cref="FeatureManifest"/>, the Core registry, or the stubs with <c>-stubs</c>) with the selection digest on the
    /// golden systems, and compares it with the file (or writes it). Run under .NET and Mono: equal text means equal
    /// registry order, constants and selection on both runtimes.</item>
    /// <item><c>--feature-census [systems per seed] [-stubs] [-version N] [-threads N] [-time N] [-out file]</c>: the selection
    /// census (<see cref="FeatureCensus"/>) over the variety audit's sample, with the system pass's cost on one thread.</item>
    /// </list>
    /// </summary>
    internal static class FeatureCommand
    {
        public static int Manifest(string[] args)
        {
            string path = args[1];
            bool write = false, stubs = false;
            for (int a = 2; a < args.Length; a++)
            {
                if (args[a] == "-write") write = true;
                else if (args[a] == "-stubs") stubs = true;
                else throw new ArgumentException("unknown option " + args[a]);
            }
            FeatureRegistry registry = stubs ? FeatureStubs.Registry : FeatureRegistry.Default;
            var systems = new List<StarSystemData>();
            foreach (var (sys, _) in Golden.SystemsForSurfaces()) systems.Add(sys);
            string actual = FeatureManifest.Render(registry, systems);
            Console.WriteLine("runtime: " + Program.RuntimeName());
            if (write)
            {
                File.WriteAllText(path, actual);
                Console.WriteLine("wrote " + path);
                return 0;
            }
            string expected = File.Exists(path) ? File.ReadAllText(path).Replace("\r\n", "\n") : "";
            if (expected == actual)
            {
                Console.WriteLine("feature manifest OK (" + registry.Count.ToString(CultureInfo.InvariantCulture) + " features)");
                return 0;
            }
            string[] e = expected.Split('\n'), x = actual.Split('\n');
            for (int i = 0; i < Math.Max(e.Length, x.Length); i++)
            {
                string el = i < e.Length ? e[i] : "<missing>", xl = i < x.Length ? x[i] : "<missing>";
                if (el == xl) continue;
                Console.WriteLine("feature manifest MISMATCH at line " + (i + 1).ToString(CultureInfo.InvariantCulture));
                Console.WriteLine("  expected: " + el);
                Console.WriteLine("  actual:   " + xl);
                break;
            }
            return 1;
        }

        /// <summary>
        /// <c>--feature-dump [-stubs] [-version N]</c>: every golden body's selection as stored (codec lines, values as bit
        /// patterns), one line each, so two runtimes' outputs can be compared with diff.
        /// </summary>
        public static int Dump(string[] args)
        {
            bool stubs = false;
            int version = FeatureSet.FirstVersion;
            for (int a = 1; a < args.Length; a++)
            {
                if (args[a] == "-stubs") stubs = true;
                else if (args[a] == "-version") version = int.Parse(args[++a], CultureInfo.InvariantCulture);
                else throw new ArgumentException("unknown option " + args[a]);
            }
            FeatureRegistry registry = stubs ? FeatureStubs.Registry : FeatureRegistry.Default;
            foreach (var (sys, _) in Golden.SystemsForSurfaces())
            {
                SystemSelection sel = SystemSelection.Compute(SystemState.Compute(sys, version), registry);
                foreach (BodySelection b in sel.Bodies)
                {
                    if (!b.Features.Any) continue;
                    var parts = new List<string> { b.Id.ToString(), b.LookKey, b.Settle.ToString() };
                    foreach (var (key, value, _) in FeatureSetCodec.Encode(b.Features)) parts.Add(key + "=" + value);
                    Console.WriteLine(string.Join(" ", parts));
                }
            }
            return 0;
        }

        public static int Census(string[] args)
        {
            CultureInfo ci = CultureInfo.InvariantCulture;
            int per = VarietySampler.AuditSystemsPerSeed, threads = Environment.ProcessorCount, version = FeatureSet.FirstVersion, timed = 2000;
            bool stubs = false;
            string? outPath = null;
            for (int a = 1; a < args.Length; a++)
            {
                switch (args[a])
                {
                    case "-stubs": stubs = true; break;
                    case "-threads": threads = int.Parse(args[++a], ci); break;
                    case "-version": version = int.Parse(args[++a], ci); break;
                    case "-time": timed = int.Parse(args[++a], ci); break;
                    case "-out": outPath = args[++a]; break;
                    default: per = int.Parse(args[a], ci); break;
                }
            }
            FeatureRegistry registry = stubs ? FeatureStubs.Registry : FeatureRegistry.Default;

            var clock = Stopwatch.StartNew();
            var sampler = new VarietySampler();
            int seeds = VarietySampler.Seeds.Count, total = seeds * per;
            int n = Math.Min(timed, total);
            var states = new SystemState[n];
            FeatureCensus census = FeatureCensus.Run(sampler, per, version, registry, threads, (i, sel) =>
            {
                if (i < n) states[i] = sel.State;
            }, stubs ? FeatureStubs.Rules : null);
            double wall = clock.Elapsed.TotalSeconds;

            // Selection alone (the state is computed once, as the mapper's context will), on one thread.
            for (int i = 0; i < Math.Min(n, 200); i++) SystemSelection.Compute(states[i], registry);   // warm up
            var times = new double[n];
            var one = new Stopwatch();
            int bodies = 0;
            for (int i = 0; i < n; i++)
            {
                one.Restart();
                SystemSelection sel = SystemSelection.Compute(states[i], registry);
                times[i] = one.Elapsed.TotalMilliseconds;
                bodies += sel.Bodies.Count;
            }
            Array.Sort(times);
            double mean = 0;
            foreach (double t in times) mean += t;
            mean /= Math.Max(1, n);

            var lines = new List<string>
            {
                "runtime " + Program.RuntimeName(),
                string.Format(ci, "sample.systemsPerSeed {0} seeds {1} surfaceVersion {2} registry {3} ({4} features, digest 0x{5:X16})", per, seeds, version,
                    stubs ? "stubs" : "core", registry.Count, registry.Digest()),
            };
            lines.AddRange(census.Lines(registry));
            lines.Add(string.Format(ci, "cost.selection.ms mean {0:0.0000} p50 {1:0.0000} p99 {2:0.0000} max {3:0.0000} per system over {4} systems ({5:0.0} bodies each, one thread)",
                mean, n > 0 ? times[n / 2] : 0, n > 0 ? times[Math.Min(n - 1, (int)(0.99 * n))] : 0, n > 0 ? times[n - 1] : 0, n, n > 0 ? bodies / (double)n : 0));
            lines.Add(string.Format(ci, "cost.census.wallSeconds {0:0.0}", wall));
            foreach (string line in lines) Console.WriteLine(line);
            if (outPath != null)
            {
                File.WriteAllText(outPath, string.Join("\n", lines) + "\n");
                Console.Error.WriteLine("wrote " + outPath);
            }
            bool ok = census.SiblingSignatureRepeats == 0 && census.SystemLookRepeats == census.Repeats && census["check.overBudget"] == 0 &&
                      census["check.badSet"] == 0 && census["check.badCharacter"] == 0 && census["check.lookMismatch"] == 0 &&
                      census["check.paletteNotAllowed"] == 0 && census["check.carbonSystemPalette"] == 0 && census["check.signaturesOverCap"] == 0 &&
                      census.SignatureSharesOutOfBand().Count == 0 && census.RuleBreaks == 0;
            if (!ok) Console.Error.WriteLine("feature census: a check failed (see the check.* lines)");
            return ok ? 0 : 1;
        }
    }
}
