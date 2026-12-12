using System;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Imaging;
using ProceduralGalaxies.Core.MapData;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Orbits;
using ProceduralGalaxies.Core.Sky;

namespace ProceduralGalaxies.GoldenCheck
{
    /// <summary>
    /// Times the far-tier bake from home (cold, then warm) and optionally writes previews: the six faces as decoded
    /// from BC1, a cross of them, and an all-sky panorama in galactic coordinates (longitude 0 at the centre, increasing
    /// to the left, latitude up).
    /// Usage: <c>--bench-farsky [face resolution] [threads, -1 = all] [png directory or -] [point limit magnitude] [diffuse gain]</c>.
    /// </summary>
    public static class FarSkyBench
    {
        private const ulong Seed = 0x92678FBC1719A9CBUL;

        public static int Run(string[] args)
        {
            int resolution = args.Length > 1 ? int.Parse(args[1], CultureInfo.InvariantCulture) : FarSkySettings.Default.FaceResolution;
            int threads = args.Length > 2 ? int.Parse(args[2], CultureInfo.InvariantCulture) : -1;
            string? dir = args.Length > 3 && args[3] != "-" ? args[3] : null;
            double pointLimit = args.Length > 4 ? double.Parse(args[4], CultureInfo.InvariantCulture) : FarSkySettings.Default.PointLimitMagnitude;
            double gain = args.Length > 5 ? double.Parse(args[5], CultureInfo.InvariantCulture) : FarSkySettings.Default.DiffuseGain;
            GalaxyParameters galaxy = GalaxyParameters.Default;
            var settings = new FarSkySettings(faceResolution: resolution, diffuseResolution: Math.Min(resolution, FarSkySettings.Default.DiffuseResolution),
                diffuseGain: gain, pointLimitMagnitude: pointLimit, maxDegreeOfParallelism: threads);
            var request = new FarSkyRequest(Seed, galaxy, HomeSystem.Position(galaxy), SkyFrame.Home, 256, SpriteMapping.Default, settings);
            Console.WriteLine("runtime: " + (Type.GetType("Mono.Runtime") != null ? "Mono " : ".NET ") + Environment.Version + ", " +
                              Environment.ProcessorCount + " cores, threads " + (threads < 0 ? "all" : threads.ToString(CultureInfo.InvariantCulture)));
            Console.WriteLine("key: " + request.Key);
            FarSkyBake bake = null!;
            for (int run = 0; run < 3; run++)
            {
                bake = FarSkyBaker.Bake(request);
                FarSkyStats s = bake.Stats;
                Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                    "{0}: {1}² faces, total {2:0} ms (model {3:0}, diffuse {4:0} [{5} rays], points {6:0} [{7} baked, {8} visible, {9} tested, limit {14:0.00}], splat {11:0}, compose+BC1 {10:0} [cpu {12:0} + {13:0}])",
                    run == 0 ? "cold" : "warm", resolution, s.TotalMs, s.ModelMs, s.DiffuseMs, s.DiffuseRays, s.PointsMs, s.Points, s.VisiblePoints,
                    s.PointCandidates, s.ComposeMs, s.SplatMs, s.ComposeCpuMs, s.EncodeCpuMs, s.PointLimitMagnitude));
            }
            long bytes = 0;
            foreach (byte[] f in bake.Faces) bytes += f.Length;
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "output: 6 × {0} mips, {1:0.0} MB", bake.MipCount, bytes / 1e6));
            // A digest of the six chains, to check that a change to the baker's memory handling leaves its output alone.
            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                foreach (byte[] f in bake.Faces) sha.TransformBlock(f, 0, f.Length, null, 0);
                sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                Console.WriteLine("faces sha256: " + BitConverter.ToString(sha.Hash!).Replace("-", "").ToLowerInvariant());
            }
            if (dir != null) WritePreviews(bake, request, dir);
            return 0;
        }

        private static void WritePreviews(FarSkyBake bake, FarSkyRequest request, string dir)
        {
            Directory.CreateDirectory(dir);
            int n = bake.FaceResolution;
            var faces = new byte[6][];
            for (int f = 0; f < 6; f++)
            {
                faces[f] = Dxt.DecodeLevel0(bake.Faces[f], n, n, false);
                WritePng(Path.Combine(dir, "face" + f + "-" + (FarSkyFace)f + ".png"), faces[f], n, n);
            }
            // Cross, seen from inside with cube-local +Y up:   +Y over +Z; row −X +Z +X −Z; −Y under +Z.
            int[,] slots = { { -1, 2, -1, -1 }, { 1, 4, 0, 5 }, { -1, 3, -1, -1 } };
            int cw = 4 * n, ch = 3 * n;
            var cross = new byte[cw * ch * 4];
            for (int sy = 0; sy < 3; sy++)
                for (int sx = 0; sx < 4; sx++)
                {
                    int f = slots[sy, sx];
                    if (f < 0) continue;
                    for (int y = 0; y < n; y++)
                        Buffer.BlockCopy(faces[f], y * n * 4, cross, ((sy * n + y) * cw + sx * n) * 4, n * 4);
                }
            WritePng(Path.Combine(dir, "cross.png"), cross, cw, ch);

            int pw = 2 * Math.Min(n, 2048), ph = pw / 2;
            var pano = new byte[pw * ph * 4];
            // Galactic longitude is measured from the direction to the galactic centre.
            var (cx, cy, _) = request.Viewer.Galactocentric(request.Galaxy);
            double a0 = Math.Atan2(-cy, -cx);
            for (int y = 0; y < ph; y++)
            {
                double b = Math.PI / 2 - (y + 0.5) * Math.PI / ph;
                for (int x = 0; x < pw; x++)
                {
                    double l = Math.PI - (x + 0.5) * 2 * Math.PI / pw;
                    var g = new Double3(Math.Cos(b) * Math.Cos(l), Math.Cos(b) * Math.Sin(l), Math.Sin(b));
                    var gl = new Double3(g.X * Math.Cos(a0) - g.Y * Math.Sin(a0), g.X * Math.Sin(a0) + g.Y * Math.Cos(a0), g.Z);
                    FarSkyFace f = FarSkyFaces.Locate(FarSkyFaces.GalacticToCube(gl, request.Rotation), out double sc, out double tc);
                    int i = Math.Min(n - 1, (int)((sc + 1) / 2 * n)), j = Math.Min(n - 1, (int)((tc + 1) / 2 * n));
                    Buffer.BlockCopy(faces[(int)f], (j * n + i) * 4, pano, (y * pw + x) * 4, 4);
                }
            }
            WritePng(Path.Combine(dir, "galactic.png"), pano, pw, ph);
            Console.WriteLine("previews in " + dir);
        }

        /// <summary>Writes RGBA bytes (row 0 at the top of the picture) as an 8-bit RGB PNG.</summary>
        public static void WritePng(string path, byte[] rgba, int width, int height)
        {
            var raw = new byte[height * (width * 3 + 1)];
            for (int y = 0, o = 0; y < height; y++)
            {
                raw[o++] = 0;
                for (int x = 0; x < width; x++)
                {
                    int s = (y * width + x) * 4;
                    raw[o++] = rgba[s];
                    raw[o++] = rgba[s + 1];
                    raw[o++] = rgba[s + 2];
                }
            }
            using var file = File.Create(path);
            file.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, 0, 8);
            var header = new byte[13];
            Big(header, 0, (uint)width);
            Big(header, 4, (uint)height);
            header[8] = 8; // bit depth
            header[9] = 2; // RGB
            Chunk(file, "IHDR", header);
            using (var z = new MemoryStream())
            {
                z.WriteByte(0x78);
                z.WriteByte(0x01);
                using (var deflate = new DeflateStream(z, CompressionLevel.Fastest, true)) deflate.Write(raw, 0, raw.Length);
                uint a = 1, b = 0;
                foreach (byte v in raw)
                {
                    a = (a + v) % 65521;
                    b = (b + a) % 65521;
                }
                var adler = new byte[4];
                Big(adler, 0, (b << 16) | a);
                z.Write(adler, 0, 4);
                Chunk(file, "IDAT", z.ToArray());
            }
            Chunk(file, "IEND", new byte[0]);
        }

        private static void Chunk(Stream s, string type, byte[] data)
        {
            var len = new byte[4];
            Big(len, 0, (uint)data.Length);
            s.Write(len, 0, 4);
            var td = new byte[4 + data.Length];
            for (int i = 0; i < 4; i++) td[i] = (byte)type[i];
            Buffer.BlockCopy(data, 0, td, 4, data.Length);
            s.Write(td, 0, td.Length);
            var crc = new byte[4];
            Big(crc, 0, Crc(td));
            s.Write(crc, 0, 4);
        }

        private static uint Crc(byte[] data)
        {
            uint c = 0xFFFFFFFFu;
            foreach (byte b in data)
            {
                c ^= b;
                for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            }
            return c ^ 0xFFFFFFFFu;
        }

        private static void Big(byte[] b, int o, uint v)
        {
            b[o] = (byte)(v >> 24);
            b[o + 1] = (byte)(v >> 16);
            b[o + 2] = (byte)(v >> 8);
            b[o + 3] = (byte)v;
        }
    }
}
