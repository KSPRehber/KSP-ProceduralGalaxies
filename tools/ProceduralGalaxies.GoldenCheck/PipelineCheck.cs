using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.GoldenCheck
{
    /// <summary>
    /// Surface features W6 (the composition pipeline): a dense digest of the shipped surface versions on the golden bodies,
    /// to show that the pipeline leaves them bit-identical. Every solid body of the golden systems
    /// (<see cref="Golden.SystemsForSurfaces"/>) is mapped at each surface version 1 to <see cref="SurfaceGenerator.Version"/>
    /// (the default pool, as the mapper pins' "default" blocks) and digested over many Fibonacci directions: height, colour,
    /// band, biome, glow and the ground material, plus the raw bounds, the feature probes and the biome names. Run it on two
    /// builds (and under .NET and Mono) and compare the printed lines.
    /// <para>Usage: <c>GoldenCheck --legacy-digest [directions]</c> (default 4,096).</para>
    /// </summary>
    public static class PipelineCheck
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static int LegacyDigest(string[] args)
        {
            int directions = args.Length > 1 ? int.Parse(args[1], Inv) : 4096;
            Console.WriteLine("runtime: " + Program.RuntimeName());
            Console.WriteLine("legacy digest: golden systems " + Golden.SystemsForSurfaces().Count + ", " + directions + " directions per body");
            ulong all = 0x4C45_4741_4359_0001UL;
            for (int version = SurfaceGenerator.MinSupportedVersion; version <= SurfaceGenerator.Version; version++)
            {
                ulong d = VersionDigest(version, directions, out int n);
                all = AddressHash.Combine(all, d);
                Console.WriteLine("version " + version.ToString(Inv) + " bodies " + n.ToString(Inv) + " digest " + d.ToString("X16", Inv));
            }
            Console.WriteLine("all " + all.ToString("X16", Inv));
            return 0;
        }

        /// <summary>The digest of every golden solid body mapped at surface <paramref name="version"/> (<see cref="Body"/> each), and how many.</summary>
        public static ulong VersionDigest(int version, int directions, out int bodyCount)
        {
            IReadOnlyList<(StarSystemData System, MaterializeSpec Spec)> golden = Golden.SystemsForSurfaces();
            var mapper = new KspMapper(ScaleProfile.Stock, PoolLimits.Default, appearance: true, surfaceVersion: version);
            var perSystem = new ulong[golden.Count];
            var bodies = new int[golden.Count];
            Parallel.For(0, golden.Count, i =>
            {
                MaterializeSpec spec = mapper.Map(golden[i].System);
                ulong h = 0x5359_5354_0000_0000UL ^ (ulong)i;
                foreach (var (_, surface) in SurfaceDigest.Surfaces(spec))
                {
                    h = AddressHash.Combine(h, Body(surface, directions));
                    bodies[i]++;
                }
                perSystem[i] = h;
            });
            ulong d = AddressHash.Combine(0x5645_5253_494F_4E00UL, (ulong)version);
            bodyCount = 0;
            for (int i = 0; i < perSystem.Length; i++)
            {
                d = AddressHash.Combine(d, perSystem[i]);
                bodyCount += bodies[i];
            }
            return d;
        }

        /// <summary>Everything a consumer reads from the field of <paramref name="s"/>, at <paramref name="directions"/> directions.</summary>
        public static ulong Body(SurfaceSpec s, int directions)
        {
            ulong h = SurfaceDigest.Of(s);
            var field = new TerrainField(s);
            h = D(D(h, field.RawMinM), field.RawMaxM);
            foreach (var (x, y, z) in field.FeatureProbes()) h = D(D(D(h, x), y), z);
            foreach (string name in field.Biomes)
                foreach (char ch in name) h = AddressHash.Combine(h, ch);
            for (int i = 0; i < directions; i++)
            {
                SurfaceGenerator.FibonacciDirection(i, directions, out double x, out double y, out double z);
                SurfaceSample p = field.Sample(x, y, z, out GroundMaterial m);
                h = D(h, p.Height);
                h = D(h, field.Height(x, y, z));
                h = F(F(F(F(h, p.R), p.G), p.B), p.A);
                h = F(AddressHash.Combine(h, (ulong)(uint)p.Biome), p.Glow);
                h = F(F(F(F(F(h, m.Rock), m.Fines), m.Crust), m.Frost), m.StrataM);
            }
            return h;
        }

        private static ulong D(ulong h, double v) => AddressHash.Combine(h, (ulong)BitConverter.DoubleToInt64Bits(v));

        /// <summary>A float folded by the bits of its exact double (net48 has no SingleToInt32Bits).</summary>
        private static ulong F(ulong h, float v) => D(h, v);
    }
}
