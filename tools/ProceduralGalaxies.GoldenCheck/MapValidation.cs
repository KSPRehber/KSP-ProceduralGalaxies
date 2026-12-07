using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.GoldenCheck
{
    /// <summary>
    /// Maps many generated systems with the default pool and counts the problems <see cref="KspValidator"/> reports
    /// (docs/p3-plan.md step 2: zero is the bar). Systems come from the golden seeds, sector by sector.
    /// </summary>
    public static class MapValidation
    {
        private static readonly SectorCoord[] Sectors =
        {
            new SectorCoord(420, 0, 0), new SectorCoord(100, -50, 3), new SectorCoord(30, 20, 0), new SectorCoord(-300, 200, -1),
        };

        public static int Run(int systems)
        {
            var work = new List<(ulong Seed, SectorCoord Sector, int Index)>();
            foreach (ulong seed in Golden.Seeds)
                foreach (SectorCoord s in Sectors)
                {
                    int n = new SectorGenerator(seed, GalaxyParameters.Default).StarCount(s);
                    for (int i = 0; i < n && work.Count < systems; i++) work.Add((seed, s, i));
                }
            var problems = new ConcurrentDictionary<string, int>();
            var example = new ConcurrentDictionary<string, string>();
            long bodies = 0;
            var sw = Stopwatch.StartNew();
            Parallel.ForEach(work, w =>
            {
                StarSystemData sys = new SystemGenerator(GalaxyParameters.Default)
                    .Generate(new SectorGenerator(w.Seed, GalaxyParameters.Default).GenerateStar(w.Sector, w.Index));
                MaterializeSpec spec = new KspMapper(ScaleProfile.Stock, PoolLimits.Default).Map(sys);
                Interlocked.Add(ref bodies, spec.Bodies.Count);
                foreach (MaterializeIssue i in spec.Issues.Where(i => i.Severity == IssueSeverity.Invalid))
                {
                    string key = i.Message.Substring(i.Message.IndexOf(':') + 1).Trim();
                    problems.AddOrUpdate(key, 1, (_, c) => c + 1);
                    example.TryAdd(key, i.Id + ": " + i.Message);
                }
            });
            Console.WriteLine(work.Count.ToString(CultureInfo.InvariantCulture) + " systems, " + bodies.ToString(CultureInfo.InvariantCulture) +
                              " bodies mapped in " + sw.Elapsed.TotalSeconds.ToString("0", CultureInfo.InvariantCulture) + " s");
            foreach (var kv in problems.OrderByDescending(k => k.Value))
                Console.WriteLine("  " + kv.Value.ToString(CultureInfo.InvariantCulture) + " × " + kv.Key + "   e.g. " + example[kv.Key]);
            Console.WriteLine(problems.IsEmpty ? "validation OK" : "VALIDATION FAILED");
            return problems.IsEmpty ? 0 : 1;
        }
    }
}
