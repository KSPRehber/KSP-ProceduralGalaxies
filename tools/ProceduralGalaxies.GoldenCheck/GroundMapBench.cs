using System;
using System.Diagnostics;
using System.Globalization;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.GoldenCheck
{
    /// <summary>
    /// --bench-groundmap [size] [texel m] [levels] [supersample from level]: the ground map's bake cost on one thread, under
    /// whatever runtime runs this (Mono is KSP's), at the texture plan's mesa spot (PG 420.0.0-6 b, the busiest field):
    /// one window strip per level, µs per field sample, and what a cold start and a strip cost (docs/texture-plan.md step 2).
    /// </summary>
    internal static class GroundMapBench
    {
        public static int Run(string[] args)
        {
            int Arg(int i, int d) => args.Length > i ? int.Parse(args[i], CultureInfo.InvariantCulture) : d;
            double ArgD(int i, double d) => args.Length > i ? double.Parse(args[i], CultureInfo.InvariantCulture) : d;
            var s = new GroundMapSettings(Arg(1, 512), ArgD(2, 8), Arg(3, 8), Arg(4, 2));
            var sectors = new SectorGenerator(0x92678FBC1719A9CBUL, GalaxyParameters.Default);
            StarSystemData sys = new SystemGenerator(GalaxyParameters.Default).Generate(sectors.GenerateStar(new SectorCoord(420, 0, 0), 6));
            SurfaceSpec? spec = null;
            foreach (KspBodySpec b in new KspMapper(ScaleProfile.Stock, PoolLimits.Default).Map(sys).Bodies)
                if ((b.DisplayName ?? "").Replace("^N", "") == "PG 420.0.0-6 b") spec = b.Appearance?.Surface;
            if (spec == null)
            {
                Console.Error.WriteLine("mesa body not found");
                return 1;
            }
            var field = new TerrainField(spec);
            double lat = -24.7891 * Math.PI / 180, lon = 161.1907 * Math.PI / 180;
            double x = Math.Cos(lat) * Math.Cos(lon), y = Math.Sin(lat), z = Math.Cos(lat) * Math.Sin(lon);
            var windows = new GroundMapWindows(s, spec.RadiusM);
            var rects = windows.Update(x, y, z);
            Console.WriteLine("runtime: " + Program.RuntimeName() + "; ground map " + s.Size + " texels, " + s.TexelM.ToString(CultureInfo.InvariantCulture) +
                              " m, " + s.Levels + " levels, 2 x 2 samples from level " + s.SupersampleFromLevel + "; one thread, mesa spot");
            // Warm up the JIT.
            GroundMap.Bake(field, s, new GroundMapRect(rects[0].Face, 0, rects[0].I0, rects[0].J0, 16, 16));
            double coldUs = 0, stripTotalUs = 0;
            long coldSamples = 0;
            foreach (GroundMapRect r in rects)
            {
                var strip = new GroundMapRect(r.Face, r.Level, r.I0, r.J0 + r.Height / 2, r.Width, s.Stride);
                var sw = Stopwatch.StartNew();
                GroundMapTile t = GroundMap.Bake(field, s, strip);
                double us = sw.Elapsed.TotalMilliseconds * 1000;
                double perSample = us / t.Samples;
                double perTexel = us / strip.Texels;
                long levelSamples = (long)Math.Round((double)t.Samples / strip.Texels * r.Texels);
                coldUs += perTexel * r.Texels;
                coldSamples += levelSamples;
                stripTotalUs += us;
                var e = Stopwatch.StartNew();
                t.EncodeColourStrata();
                t.EncodeNormal();
                t.EncodeWeights();
                Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                    "level {0}: texel {1:0} m, strip {2} x {3}: {4:0} ms, {5:0.00} us per sample, {6:0.00} us per texel; BC3 x 3 {7:0.0} ms",
                    r.Level, s.TexelM * (1 << r.Level), strip.Width, strip.Height, us / 1000, perSample, perTexel, e.Elapsed.TotalMilliseconds));
            }
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "cold start (every level's whole window): {0:0.00} M samples, {1:0.0} s on one thread, {2:0.0} s on three",
                coldSamples / 1e6, coldUs / 1e6, coldUs / 3e6));
            return 0;
        }
    }
}
