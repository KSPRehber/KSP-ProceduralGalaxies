using System;
using System.Diagnostics;
using System.Globalization;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Imaging;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.GoldenCheck
{
    /// <summary>
    /// --bench-scaled [subsamples ...] [--png dir]: what the scaled-space maps cost (<see cref="SurfaceTextures.Build"/>, every core, as
    /// ScaledLooks runs it) under whatever runtime runs this (Mono is KSP's), on the texture plan's four test bodies (mesa
    /// desert, crater moon, ice, lava; docs/texture-plan.md step 0): the everyday map (colour and normal, 1024 or 2048 wide)
    /// and the close-up (colour only, 4096 wide), each with 1 and 2 samples per axis by default, plus a digest of the bytes
    /// (one sample a texel must not change across texture plan step 5). With --png, crops of the colour maps around each body's
    /// test spot (everyday 256 x 128 texels at 4 x, close-up 512 x 256 at 2 x, north up) as &lt;tag&gt;-&lt;map&gt;-ss&lt;n&gt;.png.
    /// </summary>
    internal static class ScaledBench
    {
        private static readonly (int Star, string Name, string Tag, double Lat, double Lon)[] Bodies =
        {
            (6, "PG 420.0.0-6 b", "mesa", -24.79, 161.19), (6, "PG 420.0.0-6 d II", "crater", 13.86, -10.79),
            (8, "Jeivon", "ice", -42.45, 9.23), (31, "PG 420.0.0-31 b", "lava", 51.0, -173.31),
        };

        public static int Run(string[] args)
        {
            var list = new System.Collections.Generic.List<int>();
            string? png = null;
            for (int i = 1; i < args.Length; i++)
            {
                if (args[i] == "--png" && i + 1 < args.Length) png = args[++i];
                else list.Add(int.Parse(args[i], CultureInfo.InvariantCulture));
            }
            int[] subsamples = list.Count > 0 ? list.ToArray() : new[] { 1, 2 };
            if (png != null) System.IO.Directory.CreateDirectory(png);
            Console.WriteLine("runtime: " + Program.RuntimeName() + "; " + Environment.ProcessorCount + " logical processors");
            var sectors = new SectorGenerator(0x92678FBC1719A9CBUL, GalaxyParameters.Default);
            var systems = new SystemGenerator(GalaxyParameters.Default);
            var mapper = new KspMapper(ScaleProfile.Stock, PoolLimits.Default);
            bool warm = false;
            foreach (var (star, name, tag, lat, lon) in Bodies)
            {
                SurfaceSpec? spec = null;
                foreach (KspBodySpec b in mapper.Map(systems.Generate(sectors.GenerateStar(new SectorCoord(420, 0, 0), star))).Bodies)
                    if ((b.DisplayName ?? "").Replace("^N", "") == name) spec = b.Appearance?.Surface;
                if (spec == null)
                {
                    Console.Error.WriteLine(name + " not found");
                    return 1;
                }
                var field = new TerrainField(spec);
                int width = SurfaceTextures.WidthFor(spec.RadiusM);
                if (!warm)
                {
                    SurfaceTextures.Build(field, 256, true, 2); // JIT and thread pool
                    warm = true;
                }
                foreach (int ss in subsamples)
                {
                    var sw = Stopwatch.StartNew();
                    SurfaceTextureData day = SurfaceTextures.Build(field, width, true, ss);
                    double dayMs = sw.Elapsed.TotalMilliseconds;
                    sw.Restart();
                    SurfaceTextureData close = SurfaceTextures.Build(field, 4096, false, ss);
                    double closeMs = sw.Elapsed.TotalMilliseconds;
                    Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                        "{0,-6} {1,-18} r {2,4:0} km  {3} x {3}: everyday {4} wide {5,7:0} ms ({6:0.00} M samples, digest {7:X16}); close-up 4096 {8,7:0} ms ({9:0.00} M samples, digest {10:X16})",
                        tag, name, spec.RadiusM / 1000, ss, width, dayMs, width * (width / 2) * ss * ss / 1e6, Digest(day.Color, day.Normal),
                        closeMs, 4096 * 2048 * ss * ss / 1e6, Digest(close.Color, null)));
                    if (png == null) continue;
                    Crop(System.IO.Path.Combine(png, tag + "-everyday-ss" + ss + ".png"), day.Color, width, lat, lon, 256, 4);
                    Crop(System.IO.Path.Combine(png, tag + "-closeup-ss" + ss + ".png"), close.Color, 4096, lat, lon, 512, 2);
                }
            }
            return 0;
        }

        /// <summary>A crop of a colour map (level 0, decoded) cw x cw/2 texels around (lat, lon), scaled up by k, north up.</summary>
        private static void Crop(string path, byte[] dxt, int w, double latDeg, double lonDeg, int cw, int k)
        {
            int h = w / 2, ch = cw / 2;
            byte[] rgba = Dxt.DecodeLevel0(dxt, w, h, true);
            // Core's direction for KSP's latitude and longitude, then the scaled layout: u = atan2(x, z) / 2 pi, v = 0.5 + lat / pi.
            double la = latDeg * Math.PI / 180, lo = lonDeg * Math.PI / 180;
            double x = Math.Cos(la) * Math.Cos(lo), z = Math.Cos(la) * Math.Sin(lo);
            double u = Math.Atan2(x, z) / (2 * Math.PI);
            u -= Math.Floor(u);
            int ci = (int)(u * w), cj = (int)((0.5 + la / Math.PI) * h);
            int ow = cw * k, oh = ch * k;
            var outPx = new byte[ow * oh * 4];
            for (int y = 0; y < oh; y++)
                for (int xo = 0; xo < ow; xo++)
                {
                    int i = ((ci - cw / 2 + xo / k) % w + w) % w;
                    int j = Math.Max(0, Math.Min(h - 1, cj + ch / 2 - 1 - y / k)); // PNG rows top-down, map rows bottom-up
                    Buffer.BlockCopy(rgba, (j * w + i) * 4, outPx, (y * ow + xo) * 4, 4);
                }
            FarSkyBench.WritePng(path, outPx, ow, oh);
        }

        private static ulong Digest(byte[] a, byte[]? b)
        {
            ulong h = 14695981039346656037UL;
            foreach (byte[]? arr in new[] { a, b })
                if (arr != null)
                    foreach (byte x in arr) h = (h ^ x) * 1099511628211UL;
            return h;
        }
    }
}
