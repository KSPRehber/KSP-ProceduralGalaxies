using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.GoldenCheck
{
    /// <summary>
    /// --validate &lt;systems&gt; [seed hex]: maps random systems from across the disc through <see cref="KspMapper"/>,
    /// checks each with <see cref="SpecValidator"/>, and summarises mapper adjustments, dropped bodies and violations.
    /// </summary>
    public static class Validate
    {
        public sealed class Report
        {
            public int Systems;
            public int Planets, PlanetsKept, Moons, MoonsKept;
            public int SystemsWithViolations;
            public readonly SortedDictionary<string, int> Violations = new SortedDictionary<string, int>(StringComparer.Ordinal);
            public readonly SortedDictionary<string, int> Issues = new SortedDictionary<string, int>(StringComparer.Ordinal);
            public readonly List<string> Examples = new List<string>();
        }

        /// <summary>Picks <paramref name="count"/> stars at random sectors of the disc (by star density) for one seed.</summary>
        public static IEnumerable<StarRecord> SampleStars(ulong seed, int count)
        {
            var p = GalaxyParameters.Default;
            var gen = new SectorGenerator(seed, p);
            int found = 0;
            for (ulong k = 0; found < count && k < (ulong)count * 200; k++)
            {
                var d = new Draw(AddressHash.Of(seed, 0x56414C4944UL, k)); // "VALID"
                double r = d.Range(0, p.MaxRadiusLy), a = d.Range(0, DetMath.TwoPi), z = d.Normal(0, 600);
                var sector = new SectorCoord((long)DetMath.Floor(r * DetMath.Cos(a) / p.SectorSizeLy),
                    (long)DetMath.Floor(r * DetMath.Sin(a) / p.SectorSizeLy), (long)DetMath.Floor(z / p.SectorSizeLy));
                int n = gen.StarCount(sector);
                if (n == 0) continue;
                found++;
                yield return gen.GenerateStar(sector, d.Int(0, n - 1));
            }
        }

        public static Report Run(IEnumerable<ulong> seeds, int perSeed, ScaleProfile scale, PoolLimits pool)
        {
            var report = new Report();
            var systems = new SystemGenerator(GalaxyParameters.Default);
            var mapper = new KspMapper(scale, pool);
            var digits = new Regex(@"-?\d[\d.,eE+-]*");
            foreach (ulong seed in seeds)
                foreach (StarRecord star in SampleStars(seed, perSeed))
                {
                    StarSystemData sys = systems.Generate(star);
                    MaterializeSpec spec = mapper.Map(sys);
                    report.Systems++;
                    report.Planets += sys.Planets.Count;
                    report.Moons += sys.Planets.Sum(x => x.Moons.Count);
                    report.PlanetsKept += spec.Bodies.Count(b => b.Role == KspBodyRole.Planet);
                    report.MoonsKept += spec.Bodies.Count(b => b.Role == KspBodyRole.Moon);
                    foreach (var issue in spec.Issues)
                    {
                        string key = issue.Severity + ": " + digits.Replace(issue.Message, "#");
                        report.Issues[key] = report.Issues.TryGetValue(key, out int n) ? n + 1 : 1;
                    }
                    var violations = SpecValidator.Check(spec, pool);
                    if (violations.Count > 0) report.SystemsWithViolations++;
                    foreach (var v in violations)
                    {
                        report.Violations[v.Rule] = report.Violations.TryGetValue(v.Rule, out int n) ? n + 1 : 1;
                        if (report.Violations[v.Rule] <= 3) report.Examples.Add(v.ToString());
                    }
                }
            return report;
        }

        public static int Command(string[] args)
        {
            var c = CultureInfo.InvariantCulture;
            int count = args.Length > 1 ? int.Parse(args[1], c) : 1000;
            var seeds = args.Length > 2 ? new[] { ulong.Parse(args[2], NumberStyles.AllowHexSpecifier, c) } : new ulong[] { 0, 1, 0xDEADBEEF, 0x0123456789ABCDEF };
            int perSeed = Math.Max(1, count / seeds.Length);
            Report r = Run(seeds, perSeed, ScaleProfile.Stock, PoolLimits.Default);
            Console.WriteLine(string.Format(c, "{0} systems; planets kept {1}/{2} ({3:0.0}%), moons kept {4}/{5} ({6:0.0}%); systems with violations: {7}",
                r.Systems, r.PlanetsKept, r.Planets, 100.0 * r.PlanetsKept / Math.Max(1, r.Planets), r.MoonsKept, r.Moons,
                100.0 * r.MoonsKept / Math.Max(1, r.Moons), r.SystemsWithViolations));
            Console.WriteLine("Mapper adjustments and drops:");
            foreach (var kv in r.Issues.OrderByDescending(x => x.Value)) Console.WriteLine(string.Format(c, "  {0,6}  {1}", kv.Value, kv.Key));
            Console.WriteLine("Validator violations:");
            foreach (var kv in r.Violations.OrderByDescending(x => x.Value)) Console.WriteLine(string.Format(c, "  {0,6}  {1}", kv.Value, kv.Key));
            foreach (var e in r.Examples) Console.WriteLine("    " + e);
            return r.SystemsWithViolations == 0 ? 0 : 1;
        }
    }
}
