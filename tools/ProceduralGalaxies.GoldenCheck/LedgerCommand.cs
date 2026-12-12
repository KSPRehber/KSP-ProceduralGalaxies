using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using ProceduralGalaxies.Core.Surface.Features;
using ProceduralGalaxies.Core.Surface.Variety;
using ProceduralGalaxies.GoldenCheck.Stubs;

namespace ProceduralGalaxies.GoldenCheck
{
    /// <summary>
    /// Surface features W8: <c>--rarity-ledger [systems per seed] [-stubs] [-version N] [-threads N] [-nearest N] [-out file]</c>
    /// writes the rarity ledger (<see cref="RarityLedger"/>, research 30 §8.4) of the Core registry, or of the stubs with
    /// <c>-stubs</c>, over the variety audit's sample and the systems nearest the start. Regenerated per wave. Exits 1 when a
    /// feature declares an expected share the sample contradicts.
    /// </summary>
    internal static class LedgerCommand
    {
        public static int Run(string[] args)
        {
            CultureInfo ci = CultureInfo.InvariantCulture;
            int per = VarietySampler.AuditSystemsPerSeed, threads = Environment.ProcessorCount, version = FeatureSet.FirstVersion;
            int nearest = RarityLedger.NearestSystems;
            bool stubs = false;
            string? outPath = null;
            for (int a = 1; a < args.Length; a++)
            {
                switch (args[a])
                {
                    case "-stubs": stubs = true; break;
                    case "-threads": threads = int.Parse(args[++a], ci); break;
                    case "-version": version = int.Parse(args[++a], ci); break;
                    case "-nearest": nearest = int.Parse(args[++a], ci); break;
                    case "-out": outPath = args[++a]; break;
                    default: per = int.Parse(args[a], ci); break;
                }
            }
            FeatureRegistry registry = stubs ? FeatureStubs.Registry : FeatureRegistry.Default;
            var clock = Stopwatch.StartNew();
            RarityLedger ledger = RarityLedger.Run(new VarietySampler(), per, version, registry, threads, nearest);
            var lines = new List<string> { "runtime " + Program.RuntimeName(), "registry " + (stubs ? "stubs" : "core") };
            lines.AddRange(ledger.Lines());
            lines.Add(string.Format(ci, "cost.ledger.wallSeconds {0:0.0}", clock.Elapsed.TotalSeconds));
            foreach (string line in lines) Console.WriteLine(line);
            if (outPath != null)
            {
                File.WriteAllText(outPath, string.Join("\n", lines) + "\n");
                Console.Error.WriteLine("wrote " + outPath);
            }
            bool ok = true;
            foreach (FeatureDef d in registry.Features)
                if (RarityLedger.ShareVerdict(d.ExpectedShare, ledger.Bodies, ledger.Held(d.Number)) != 0)
                {
                    Console.Error.WriteLine("rarity ledger: " + d + " is held on " + ledger.Held(d.Number) + " of " + ledger.Bodies +
                                            " solid bodies, outside its expected share " + d.ExpectedShare);
                    ok = false;
                }
            return ok ? 0 : 1;
        }
    }
}
