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

        /// <summary>Solid bodies of a mapped system with the surfaces the mapper attached, in mapping order.</summary>
        public static IEnumerable<(KspBodySpec Ksp, SurfaceSpec Surface)> Surfaces(MaterializeSpec spec)
        {
            foreach (KspBodySpec k in spec.Bodies)
                if (k.Appearance?.Surface != null) yield return (k, k.Appearance.Surface);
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
            h = AddressHash.Combine(h, (ulong)s.BiomeMask);
            h = AddressHash.Combine(h, (ulong)s.Style);
            SurfaceFeatures fx = s.Features;
            h = AddressHash.Combine(h, (ulong)(fx.VolcanoCount | fx.BasinCount << 8 | fx.CanyonCount << 16));
            h = D(D(D(h, fx.VolcanoHeightM), fx.BasinDepthM), fx.CanyonDepthM);
            SurfaceLandforms lf = s.Landforms;
            if (lf.Any) // looks phase B6 candidates; surfaces without them keep their digests
            {
                h = AddressHash.Combine(h, (ulong)(lf.DuneFieldCount | lf.MesaFieldCount << 4 | lf.RiftCount << 8 | lf.RayCraterCount << 12 |
                                                   lf.VentFieldCount << 16 | lf.LavaLakeCount << 20 | (lf.VentDarkFans ? 1 << 24 : 0)));
                foreach (double v in new[] { lf.DuneHeightM, lf.MesaHeightM, lf.RiftDepthM, lf.RayCraterRadiusM, lf.RayCraterDepthM, lf.VentDepthM, lf.LavaLakeFill })
                    h = D(h, v);
            }
            h = s.FeatureSet.Digest(h); // surface features (version 5+); an empty set leaves the digest unchanged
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
                h = AddressHash.Combine(h, (ulong)Byte(p.Glow));
            }
            return h;
        }

        /// <summary>
        /// Looks phase B6 (opt-in landforms, not in the golden file yet): every solid body of the golden systems generated
        /// with all six landform kinds forced where the body suits them, digested with extra samples around each landform's
        /// probe points. Compare the printed digest across runtimes (.NET and Mono).
        /// </summary>
        public static int Landforms()
        {
            ulong all = 0x4C41_4E44_464F_524DUL;
            int bodies = 0, with = 0;
            foreach (var (sys, spec) in Golden.SystemsForSurfaces())
            {
                var byId = new Dictionary<string, BodyData>();
                foreach (BodyData p in sys.Planets)
                {
                    byId[p.Id.ToString()] = p;
                    foreach (BodyData m in p.Moons) byId[m.Id.ToString()] = m;
                }
                foreach (var (k, _) in Surfaces(spec))
                {
                    if (!byId.TryGetValue(k.Id.ToString(), out BodyData? b)) continue;
                    SurfaceSpec? s = SurfaceGenerator.Generate(b, k, landforms: LandformKinds.All, forceLandforms: true);
                    if (s == null) continue;
                    bodies++;
                    ulong h = Of(s);
                    if (s.Landforms.Any)
                    {
                        with++;
                        var field = new TerrainField(s);
                        foreach (var (x, y, z) in field.FeatureProbes())
                            for (int i = 0; i < 9; i++)
                            {
                                double o = 0.004 * (i - 4), px = x + o * y, py = y + o * z, pz = z + o * x, n = Math.Sqrt(px * px + py * py + pz * pz);
                                SurfaceSample p = field.Sample(px / n, py / n, pz / n);
                                h = D(h, p.Height);
                                h = AddressHash.Combine(h, (ulong)Byte(p.R) | (ulong)Byte(p.G) << 8 | (ulong)Byte(p.B) << 16 | (ulong)Byte(p.Glow) << 24);
                                h = AddressHash.Combine(h, (ulong)p.Biome);
                            }
                        foreach (LavaLake lake in field.LavaLakes) h = D(D(h, lake.SurfaceHeightM), lake.MaxDepthM);
                    }
                    all = AddressHash.Combine(all, h);
                }
            }
            Console.WriteLine("runtime: " + Environment.Version + (Type.GetType("Mono.Runtime") != null ? " (Mono)" : ""));
            Console.WriteLine("landform digest " + all.ToString("X16", CultureInfo.InvariantCulture) + " over " + bodies + " solid bodies, " + with + " with landforms");
            return 0;
        }

        /// <summary>
        /// Times <see cref="TerrainField.Height"/> and <see cref="TerrainField.Sample"/> on the golden systems' bodies:
        /// the mean and, because the costliest bodies are also the largest (most terrain quads), the 99th percentile
        /// and the worst body.
        /// </summary>
        public static int Bench(int samplesPerBody)
        {
            var fields = new List<TerrainField>();
            foreach (var (_, spec) in Golden.SystemsForSurfaces())
                foreach (var (_, s) in Surfaces(spec))
                    fields.Add(new TerrainField(s));
            var dirs = new double[samplesPerBody * 3];
            for (int i = 0; i < samplesPerBody; i++)
                SurfaceGenerator.FibonacciDirection(i, samplesPerBody, out dirs[3 * i], out dirs[3 * i + 1], out dirs[3 * i + 2]);
            double sink = 0;
            var height = new double[fields.Count];
            var sample = new double[fields.Count];
            var sw = new Stopwatch();
            for (int f = 0; f < fields.Count; f++)
            {
                TerrainField field = fields[f];
                sw.Restart();
                for (int i = 0; i < samplesPerBody; i++) sink += field.Height(dirs[3 * i], dirs[3 * i + 1], dirs[3 * i + 2]);
                height[f] = sw.Elapsed.TotalMilliseconds * 1000 / samplesPerBody;
                sw.Restart();
                for (int i = 0; i < samplesPerBody; i++) sink += field.Sample(dirs[3 * i], dirs[3 * i + 1], dirs[3 * i + 2]).R;
                sample[f] = sw.Elapsed.TotalMilliseconds * 1000 / samplesPerBody;
            }
            int worst = 0;
            for (int f = 1; f < fields.Count; f++) if (sample[f] > sample[worst]) worst = f;
            Console.WriteLine(fields.Count + " bodies × " + samplesPerBody + " directions; µs per point (mean / p99 / worst)");
            Console.WriteLine("Height: " + Stats(height) + "   Sample: " + Stats(sample) + "   (checksum " +
                              sink.ToString("G6", CultureInfo.InvariantCulture) + ")");
            SurfaceSpec w = fields[worst].Spec;
            Console.WriteLine("worst: " + w.Kind + " R " + (w.RadiusM / 1000).ToString("0", CultureInfo.InvariantCulture) + " km, octaves " +
                              w.ContinentOctaves + "+" + w.MountainOctaves + ", crater scales " + w.CraterScales);
            return 0;
        }

        private static string Stats(double[] v)
        {
            var sorted = (double[])v.Clone();
            Array.Sort(sorted);
            double mean = 0;
            foreach (double x in v) mean += x;
            mean /= v.Length;
            return mean.ToString("0.00", CultureInfo.InvariantCulture) + " / " +
                   sorted[(int)(0.99 * (sorted.Length - 1))].ToString("0.00", CultureInfo.InvariantCulture) + " / " +
                   sorted[sorted.Length - 1].ToString("0.00", CultureInfo.InvariantCulture);
        }

        private static byte Byte(float v) => (byte)Math.Round(Math.Max(0, Math.Min(1, v)) * 255.0, MidpointRounding.AwayFromZero);

        private static ulong D(ulong h, double v) => AddressHash.Combine(h, BitConverter.DoubleToInt64Bits(v));
    }
}
