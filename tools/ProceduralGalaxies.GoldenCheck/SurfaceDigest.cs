using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.GoldenCheck
{
    /// <summary>
    /// Bit-exact digests of generated surfaces: every solid body's <see cref="SurfaceSpec"/> plus height, colour,
    /// band and biome at fixed directions. Terrain feeds landed-vessel positions and biomes feed science IDs, so
    /// they must match on every runtime.
    /// </summary>
    public static class SurfaceDigest
    {
        private const int Directions = 16;

        /// <summary>Solid bodies of a mapped system with their surfaces, in mapping order.</summary>
        public static IEnumerable<(BodyData Body, KspBodySpec Ksp, SurfaceSpec Surface)> Surfaces(StarSystemData sys, MaterializeSpec spec)
        {
            var byId = new Dictionary<string, BodyData>();
            foreach (BodyData p in sys.Planets)
            {
                byId[p.Id.ToString()] = p;
                foreach (BodyData m in p.Moons) byId[m.Id.ToString()] = m;
            }
            foreach (KspBodySpec k in spec.Bodies)
                if (byId.TryGetValue(k.Id.ToString(), out BodyData? b))
                {
                    SurfaceSpec? s = SurfaceGenerator.Generate(b, k);
                    if (s != null) yield return (b, k, s);
                }
        }

        public static ulong Of(SurfaceSpec s)
        {
            ulong h = 0x5355_5246_4143_0001UL;
            h = AddressHash.Combine(h, (ulong)s.Version);
            h = AddressHash.Combine(h, (ulong)s.Kind);
            h = AddressHash.Combine(h, s.Seed);
            foreach (double v in new[]
                     {
                         s.RadiusM, s.ContinentFrequency, s.ContinentGain, s.ContinentAmplitudeM, s.MountainFrequency, s.MountainAmplitudeM,
                         s.MountainThreshold, s.CraterFrequency, s.CraterPresence, s.CraterDepthScale, s.SeaLevelOffsetM, s.PolarCapStart,
                         s.AccentAmount, s.MinHeightM, s.MaxHeightM, s.BandLowM, s.BandHighM,
                     })
                h = D(h, v);
            h = AddressHash.Combine(h, (ulong)s.ContinentOctaves);
            h = AddressHash.Combine(h, (ulong)s.MountainOctaves);
            h = AddressHash.Combine(h, (ulong)s.CraterScales);
            h = AddressHash.Combine(h, s.HasOcean ? 1UL : 0UL);
            foreach (SurfaceColor c in new[] { s.LowColor, s.MidColor, s.HighColor, s.AccentColor, s.PolarColor, s.SeabedColor })
                h = D(D(D(h, c.R), c.G), c.B);

            var field = new TerrainField(s);
            foreach (string name in field.Biomes)
                foreach (char ch in name) h = AddressHash.Combine(h, ch);
            for (int i = 0; i < Directions; i++)
            {
                SurfaceGenerator.FibonacciDirection(i, Directions, out double x, out double y, out double z);
                SurfaceSample p = field.Sample(x, y, z);
                h = D(h, p.Height);
                h = AddressHash.Combine(h, (ulong)Byte(p.R) | (ulong)Byte(p.G) << 8 | (ulong)Byte(p.B) << 16 | (ulong)Byte(p.A) << 24);
                h = AddressHash.Combine(h, (ulong)p.Biome);
            }
            return h;
        }

        /// <summary>Times <see cref="TerrainField.Height"/> and <see cref="TerrainField.Sample"/> on the golden systems' bodies.</summary>
        public static int Bench(int samplesPerBody)
        {
            var fields = new List<TerrainField>();
            foreach (var (sys, spec) in Golden.SystemsForSurfaces())
                foreach (var (_, _, s) in Surfaces(sys, spec))
                    fields.Add(new TerrainField(s));
            double sink = 0;
            var sw = Stopwatch.StartNew();
            foreach (TerrainField f in fields)
                for (int i = 0; i < samplesPerBody; i++)
                {
                    SurfaceGenerator.FibonacciDirection(i, samplesPerBody, out double x, out double y, out double z);
                    sink += f.Height(x, y, z);
                }
            double height = sw.Elapsed.TotalMilliseconds * 1000 / ((double)fields.Count * samplesPerBody);
            sw.Restart();
            foreach (TerrainField f in fields)
                for (int i = 0; i < samplesPerBody; i++)
                {
                    SurfaceGenerator.FibonacciDirection(i, samplesPerBody, out double x, out double y, out double z);
                    sink += f.Sample(x, y, z).R;
                }
            double sample = sw.Elapsed.TotalMilliseconds * 1000 / ((double)fields.Count * samplesPerBody);
            Console.WriteLine(fields.Count + " bodies × " + samplesPerBody + " directions (direction maths included)");
            Console.WriteLine("Height: " + height.ToString("0.00", CultureInfo.InvariantCulture) + " µs, Sample: " +
                              sample.ToString("0.00", CultureInfo.InvariantCulture) + " µs   (checksum " +
                              sink.ToString("G6", CultureInfo.InvariantCulture) + ")");
            return 0;
        }

        private static byte Byte(float v) => (byte)Math.Round(Math.Max(0, Math.Min(1, v)) * 255.0, MidpointRounding.AwayFromZero);

        private static ulong D(ulong h, double v) => AddressHash.Combine(h, BitConverter.DoubleToInt64Bits(v));
    }
}
