using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Surface.State;
using ProceduralGalaxies.Core.Surface.Variety;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.GoldenCheck
{
    /// <summary>
    /// <c>--state-census [systems per seed] [-threads N] [-version N] [-time N] [-examples] [-out file]</c> (surface features W4): the planet
    /// state over the variety audit's sample (<see cref="VarietySampler"/>; 5,000 systems per seed, 20,000 in all, by default),
    /// with regime, Table A, liquid, lock, archetype, theme and life shares against research 30's targets, a digest of every
    /// state (equal under .NET and Mono when the state is bit-identical), and the system pass's cost on one thread.
    /// Systems are generated in parallel but counted in sample order, so the output never depends on the thread count.
    /// </summary>
    internal static class StateCensusCommand
    {
        public static int Run(string[] args)
        {
            CultureInfo ci = CultureInfo.InvariantCulture;
            int per = VarietySampler.AuditSystemsPerSeed, threads = Environment.ProcessorCount, version = SurfaceGenerator.Version, timed = 2000;
            string? outPath = null;
            bool examples = false;
            for (int a = 1; a < args.Length; a++)
            {
                switch (args[a])
                {
                    case "-examples": examples = true; break;
                    case "-threads": threads = int.Parse(args[++a], ci); break;
                    case "-version": version = int.Parse(args[++a], ci); break;
                    case "-time": timed = int.Parse(args[++a], ci); break;
                    case "-out": outPath = args[++a]; break;
                    default: per = int.Parse(args[a], ci); break;
                }
            }

            var clock = Stopwatch.StartNew();
            var sampler = new VarietySampler();
            int seeds = VarietySampler.Seeds.Count, total = seeds * per;
            int n = Math.Min(timed, total);
            var timedSystems = new StarSystemData[n];
            StateCensus census = StateCensus.Run(sampler, per, version, threads, (i, sys) =>
            {
                if (i < n) timedSystems[i] = sys;
            });
            double wall = clock.Elapsed.TotalSeconds;

            // The system pass on one thread: every body of each system, as the mapper's context computes it.
            StarSystemData[] systems = timedSystems;
            for (int i = 0; i < Math.Min(n, 200); i++) SystemState.Compute(systems[i], version);   // warm up
            var times = new double[n];
            var one = new Stopwatch();
            for (int i = 0; i < n; i++)
            {
                one.Restart();
                SystemState.Compute(systems[i], version);
                times[i] = one.Elapsed.TotalMilliseconds;
            }
            Array.Sort(times);
            double mean = 0;
            foreach (double t in times) mean += t;
            mean /= Math.Max(1, n);

            var lines = new List<string>
            {
                "runtime " + Program.RuntimeName(),
                string.Format(ci, "sample.systemsPerSeed {0} seeds {1} surfaceVersion {2} pool Default mapper {3}", per, seeds, version, KspMapper.Version),
            };
            lines.AddRange(census.Lines());
            lines.Add(string.Format(ci, "cost.systemPass.ms mean {0:0.0000} p50 {1:0.0000} p99 {2:0.0000} max {3:0.0000} over {4} systems (one thread)",
                mean, n > 0 ? times[n / 2] : 0, n > 0 ? times[Math.Min(n - 1, (int)(0.99 * n))] : 0, n > 0 ? times[n - 1] : 0, n));
            lines.Add(string.Format(ci, "cost.census.wallSeconds {0:0.0}", wall));
            if (examples) lines.AddRange(census.ExampleLines());
            foreach (string line in lines) Console.WriteLine(line);
            if (outPath != null)
            {
                File.WriteAllText(outPath, string.Join("\n", lines) + "\n");
                Console.Error.WriteLine("wrote " + outPath);
            }
            return 0;
        }
    }
}
