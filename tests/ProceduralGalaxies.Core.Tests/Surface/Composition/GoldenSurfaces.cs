using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.GoldenCheck;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Surface.Composition
{
    /// <summary>The golden bodies' surfaces (every solid body of the golden systems, as the golden file maps them) and field comparisons.</summary>
    internal static class GoldenSurfaces
    {
        private static readonly Lazy<SurfaceSpec[]> All = new Lazy<SurfaceSpec[]>(() =>
        {
            var list = new List<SurfaceSpec>();
            foreach (var (_, spec) in Golden.SystemsForSurfaces())
                foreach (var (_, surface) in SurfaceDigest.Surfaces(spec))
                    list.Add(surface);
            return list.ToArray();
        });

        /// <summary>The 970 golden surfaces at today's version, in golden order.</summary>
        public static IReadOnlyList<SurfaceSpec> Specs => All.Value;

        /// <summary>
        /// The first difference between two fields over <paramref name="directions"/> Fibonacci directions and both fields'
        /// probes (every output: height, raw height, colour, band, biome, glow, ground material), their raw bounds, probes
        /// and biome names, or null when they agree bit for bit.
        /// </summary>
        /// <para><paramref name="exactBounds"/> false: the raw bounds may differ by rounding (1e-12 relative), as when one field
        /// sums them through the composed stages in another order.</para>
        public static string? Difference(TerrainField a, TerrainField b, int directions, bool exactBounds = true)
        {
            bool bounds = exactBounds
                ? Bits(a.RawMinM) == Bits(b.RawMinM) && Bits(a.RawMaxM) == Bits(b.RawMaxM)
                : Near(a.RawMinM, b.RawMinM) && Near(a.RawMaxM, b.RawMaxM);
            if (!bounds) return "raw bounds " + a.RawMinM.ToString("R") + ".." + a.RawMaxM.ToString("R") + " against " + b.RawMinM.ToString("R") + ".." + b.RawMaxM.ToString("R");
            var pa = new List<(double, double, double)>(a.FeatureProbes());
            var pb = new List<(double, double, double)>(b.FeatureProbes());
            if (pa.Count != pb.Count) return "probes " + pa.Count + " against " + pb.Count;
            for (int i = 0; i < pa.Count; i++)
                if (pa[i] != pb[i]) return "probe " + i;
            if (a.Biomes.Count != b.Biomes.Count) return "biome count";
            for (int i = 0; i < a.Biomes.Count; i++)
                if (a.Biomes[i] != b.Biomes[i]) return "biome " + i + " " + a.Biomes[i] + " against " + b.Biomes[i];
            for (int i = 0; i < directions + pa.Count; i++)
            {
                double x, y, z;
                if (i < directions) SurfaceGenerator.FibonacciDirection(i, directions, out x, out y, out z);
                else (x, y, z) = pa[i - directions];
                string? d = Difference(a, b, x, y, z);
                if (d != null) return d + " at direction " + i;
            }
            return null;
        }

        /// <summary>The first difference between two fields at one direction, or null.</summary>
        public static string? Difference(TerrainField a, TerrainField b, double x, double y, double z)
        {
            SurfaceSample sa = a.Sample(x, y, z, out GroundMaterial ma), sb = b.Sample(x, y, z, out GroundMaterial mb);
            if (Bits(sa.Height) != Bits(sb.Height)) return "height " + sa.Height + " against " + sb.Height;
            if (Bits(a.Height(x, y, z)) != Bits(b.Height(x, y, z))) return "Height()";
            if (Bits(a.RawHeightM(x, y, z)) != Bits(b.RawHeightM(x, y, z))) return "raw height";
            if (Bits(sa.R) != Bits(sb.R) || Bits(sa.G) != Bits(sb.G) || Bits(sa.B) != Bits(sb.B)) return "colour";
            if (Bits(sa.A) != Bits(sb.A)) return "band";
            if (sa.Biome != sb.Biome) return "biome " + sa.Biome + " against " + sb.Biome;
            if (Bits(sa.Glow) != Bits(sb.Glow)) return "glow";
            SurfaceSample plain = a.Sample(x, y, z);
            if (Bits(plain.Height) != Bits(sa.Height) || Bits(plain.R) != Bits(sa.R) || plain.Biome != sa.Biome) return "Sample with and without material";
            if (Bits(ma.Rock) != Bits(mb.Rock) || Bits(ma.Fines) != Bits(mb.Fines) || Bits(ma.Crust) != Bits(mb.Crust) || Bits(ma.Frost) != Bits(mb.Frost) ||
                Bits(ma.StrataM) != Bits(mb.StrataM)) return "material";
            return null;
        }

        public static long Bits(double v) => BitConverter.DoubleToInt64Bits(v);

        private static bool Near(double a, double b) => Math.Abs(a - b) <= 1e-12 * Math.Max(1, Math.Max(Math.Abs(a), Math.Abs(b)));

        public static long Bits(float v) => BitConverter.DoubleToInt64Bits(v);

        /// <summary>Asserts no difference, naming the body.</summary>
        public static void Same(TerrainField a, TerrainField b, int directions, string label, bool exactBounds = true)
        {
            string? d = Difference(a, b, directions, exactBounds);
            Assert.True(d == null, label + ": " + d);
        }
    }
}
