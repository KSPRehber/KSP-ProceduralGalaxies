using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Surface.Rules;
using ProceduralGalaxies.Core.Surface.Variety;

namespace ProceduralGalaxies.GoldenCheck
{
    /// <summary>
    /// <c>--rule-check [systems per seed] [-version N] [-threads N] [-examples] [-out file]</c> (surface features W7): research
    /// 30 §5.8's F1-F30 and Table A over the variety audit's sample (<see cref="VarietySampler"/>; 5,000 systems per seed,
    /// 20,000 in all, by default) on every layer (state, stored character, look), the audit's flags reproduced with the
    /// reason for each, and a digest that is equal under .NET and Mono. Exits 1 when a check of <see cref="RuleCheck.Checks"/>
    /// or a state rule breaks, or a flagged body of the audit's union is unexplained.
    /// </summary>
    internal static class RuleCheckCommand
    {
        public static int Run(string[] args)
        {
            CultureInfo ci = CultureInfo.InvariantCulture;
            int per = VarietySampler.AuditSystemsPerSeed, threads = Environment.ProcessorCount, version = SurfaceGenerator.Version;
            string? outPath = null;
            bool examples = false;
            for (int a = 1; a < args.Length; a++)
            {
                switch (args[a])
                {
                    case "-examples": examples = true; break;
                    case "-threads": threads = int.Parse(args[++a], ci); break;
                    case "-version": version = int.Parse(args[++a], ci); break;
                    case "-out": outPath = args[++a]; break;
                    default: per = int.Parse(args[a], ci); break;
                }
            }

            var clock = Stopwatch.StartNew();
            RuleCheck check = RuleCheck.Run(new VarietySampler(), per, version, threads);
            double wall = clock.Elapsed.TotalSeconds;
            var lines = new List<string> { "runtime " + Program.RuntimeName() };
            lines.AddRange(check.Lines(examples));
            lines.Add(string.Format(ci, "cost.wallSeconds {0:0.0} threads {1}", wall, threads));
            foreach (string line in lines) Console.WriteLine(line);
            if (outPath != null)
            {
                File.WriteAllText(outPath, string.Join("\n", lines) + "\n");
                Console.Error.WriteLine("wrote " + outPath);
            }

            int problems = 0;
            foreach (string c in RuleCheck.Checks) problems += check.Check(c);
            problems += (int)Math.Min(int.MaxValue, check.StateBreaks);
            foreach (AuditFlag a in AuditFlags.All)
                if (a.InUnion && check.Why(a.Id).TryGetValue("unexplained", out int n)) problems += n;
            if (problems > 0) Console.Error.WriteLine("rule check: " + problems.ToString(ci) + " problems");
            return problems > 0 ? 1 : 0;
        }
    }
}
