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
            if (args.Length >= 1 && args[0] == "--layout") return LayoutReport.Run(args);
            if (args.Length >= 1 && args[0] == "--bench-farsky") return FarSkyBench.Run(args);
            if (args.Length >= 1 && args[0] == "--bench-centre") return CentreSkyBench.Run(args);
            if (args.Length >= 1 && args[0] == "--bench-terrain")
                return SurfaceDigest.Bench(args.Length > 1 ? int.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture) : 2000);
            if (args.Length >= 1 && args[0] == "--bench-sky") return SkyBench.Run(args);
            if (args.Length >= 1 && args[0] == "--bench-groundmap") return GroundMapBench.Run(args);
            if (args.Length >= 1 && args[0] == "--bench-scaled") return ScaledBench.Run(args);
            if (args.Length >= 1 && args[0] == "--landform-digest") return SurfaceDigest.Landforms();
            if (args.Length < 1)
            {
                Console.Error.WriteLine("usage: GoldenCheck <golden file> [-write] | --system <seed hex> <x.y.z> <index> [count] | --regions <seed text> | --bench-terrain [directions] | --landform-digest | --bench-sky [half-width ly ...] | --bench-groundmap [size] [texel m] [levels] [supersample from level] | --bench-scaled [samples per axis ...] | --bench-farsky [face resolution] [threads] [png dir|-] [point limit] [gain] | --validate [systems] | --census [seed hex|-] [sample systems] [threads] [density per mille] | --constellations <seed hex> <x.y.z> [radius] | --deepsky <seed hex> <x.y.z> [radius] | --layout [seed hex|-] [neighbour radius ly]");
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
