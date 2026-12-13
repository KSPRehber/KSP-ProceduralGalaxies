using System;
using System.IO;

namespace ProceduralGalaxies.GoldenCheck
{
    public static class Program
    {
        public static int Main(string[] args)
        {
            if (args.Length >= 4 && args[0] == "--system") return SystemDump.Run(args);
            if (args.Length >= 3 && args[0] == "--deepsky") return SystemDump.DeepSky(args);
            if (args.Length >= 3 && args[0] == "--constellations") return SystemDump.Constellations(args);
            if (args.Length >= 2 && args[0] == "--regions") return SystemDump.Regions(args[1]);
            if (args.Length >= 1 && args[0] == "--validate")
                return MapValidation.Run(args.Length > 1 ? int.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture) : 100_000);
            if (args.Length >= 1 && args[0] == "--census") return Census.Run(args);
            if (args.Length >= 1 && args[0] == "--bench-ctor") return CtorBench.Run(args);
            if (args.Length >= 1 && args[0] == "--layout") return LayoutReport.Run(args);
            if (args.Length >= 1 && args[0] == "--bench-farsky") return FarSkyBench.Run(args);
            if (args.Length >= 1 && args[0] == "--bench-centre") return CentreSkyBench.Run(args);
            if (args.Length >= 1 && args[0] == "--bench-terrain")
                return SurfaceDigest.Bench(args.Length > 1 ? int.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture) : 2000);
            if (args.Length >= 1 && args[0] == "--bench-sky") return SkyBench.Run(args);
            if (args.Length >= 1 && args[0] == "--bench-groundmap") return GroundMapBench.Run(args);
            if (args.Length >= 1 && args[0] == "--bench-scaled") return ScaledBench.Run(args);
            if (args.Length >= 1 && args[0] == "--landform-digest") return SurfaceDigest.Landforms();
            // Surface features W2: the cost harness (CostAB, CostServe, CostSet, CostBench, CostWalk; usage in tests/variety/cost-v4.txt).
            if (args.Length >= 1 && args[0] == "--cost-ab")
            {
                try
                {
                    return CostAB.Run(args);
                }
                catch (Exception failure) when (failure is InvalidOperationException || failure is ArgumentException)
                {
                    // A child that refused or stopped, or a bad option: the message says which, no stack trace needed.
                    Console.Error.WriteLine("--cost-ab: " + failure.Message);
                    return 1;
                }
            }
            if (args.Length >= 1 && args[0] == "--cost-cmd") return CostAB.Command(args);
            if (args.Length >= 1 && args[0] == "--cost-serve") return CostServe.Run(args);
            if (args.Length >= 1 && args[0] == "--cost-set") return CostSet.Run(args);
            // Surface features W3: frozen KSP mapping pins (tests/pins/mapper-v<N>.txt).
            if (args.Length >= 1 && args[0] == "--mapper-pins") return MapperPins.Run(args);
            // Surface features W4: the planet state census (regimes, Table A rows, liquids, archetypes, life) and the system pass cost.
            if (args.Length >= 1 && args[0] == "--state-census") return StateCensusCommand.Run(args);
            // Surface features W5: the feature manifest (tests/golden/features.txt) and the selection census.
            if (args.Length >= 2 && args[0] == "--features-manifest") return FeatureCommand.Manifest(args);
            if (args.Length >= 1 && args[0] == "--feature-census") return FeatureCommand.Census(args);
            if (args.Length >= 1 && args[0] == "--feature-dump") return FeatureCommand.Dump(args);
            // Surface features W6: the composition pipeline's dense digest of the shipped versions and its cost bench.
            if (args.Length >= 1 && args[0] == "--legacy-digest") return PipelineCheck.LegacyDigest(args);
            if (args.Length >= 1 && args[0] == "--bench-pipeline") return PipelineBench.Run(args);
            // Surface features W7: F1-F30 and Table A over the variety audit's sample, and the audit's flags by rule.
            if (args.Length >= 1 && args[0] == "--rule-check") return RuleCheckCommand.Run(args);
            // Surface features W8: the rarity ledger (research 30 §8.4).
            if (args.Length >= 1 && args[0] == "--rarity-ledger") return LedgerCommand.Run(args);
            if (args.Length < 1)
            {
                Console.Error.WriteLine("usage: GoldenCheck <golden file> [-write] | --system <seed hex> <x.y.z> <index> [count] | --regions <seed text> | --bench-terrain [directions] | --landform-digest | --bench-sky [half-width ly ...] | --bench-groundmap [size] [texel m] [levels] [supersample from level] | --bench-scaled [samples per axis ...] | --bench-farsky [face resolution] [threads] [png dir|-] [point limit] [gain] | --validate [systems] | --census [seed hex|-] [sample systems] [threads] [density per mille] | --constellations <seed hex> <x.y.z> [radius] | --deepsky <seed hex> <x.y.z> [radius] | --layout [seed hex|-] [neighbour radius ly] | --cost-ab [b build|none] [--a build] [--rounds N] [--restarts N] [--cpu c|none] [--version N] [--version-a N] [--version-b N] [--set golden|<file>[:block]] [--measure sample,height,ctor,gen,map,globe,walk|all] [--directions N] [--reps N] [--every K] [--tag name] [--out file] | --cost-cmd [b build|none] [--a build] [--rounds N] [--cpu c|none] [--tag name] [--out file] -- <command> | --cost-set [out file|-] [--version N] [--count N] [--systems-per-seed N] [--walk N] | --cost-serve (child of --cost-ab) | --mapper-pins <file> [-write [mapperVersion] | -systems <pool> <surfaceVersion>] | --state-census [systems per seed] [-threads N] [-version N] [-time N] [-examples] [-out file] | --features-manifest <file> [-write] [-stubs] | --feature-census [systems per seed] [-stubs] [-version N] [-threads N] [-time N] [-out file] | --feature-dump [-stubs] [-version N] | --legacy-digest [directions] | --bench-pipeline [--directions N] [--rounds N] [--every K] [--arms 0,2,...] | --bench-ctor [reps] | --rule-check [systems per seed] [-version N] [-threads N] [-examples] [-out file] | --rarity-ledger [systems per seed] [-stubs] [-version N] [-threads N] [-nearest N] [-out file]");
                return 2;
            }

            string path = args[0];
            string actual = Golden.Render();
            Console.WriteLine("runtime: " + RuntimeName());

            if (args.Length > 1 && args[1] == "-write")
            {
                File.WriteAllText(path, actual);
                Console.WriteLine("wrote " + path);
                return 0;
            }

            string expected = File.ReadAllText(path).Replace("\r\n", "\n");
            if (expected == actual)
            {
                Console.WriteLine("golden OK");
                return 0;
            }

            Console.Error.WriteLine("GOLDEN MISMATCH: generation differs from " + path);
            string[] e = expected.Split('\n');
            string[] a = actual.Split('\n');
            for (int i = 0; i < Math.Max(e.Length, a.Length); i++)
            {
                string el = i < e.Length ? e[i] : "<missing>";
                string al = i < a.Length ? a[i] : "<missing>";
                if (el != al) Console.Error.WriteLine("  expected: " + el + "\n  actual:   " + al);
            }
            return 1;
        }

        internal static string RuntimeName() =>
            Type.GetType("Mono.Runtime") != null ? "Mono " + Environment.Version : ".NET " + Environment.Version;
    }
}
