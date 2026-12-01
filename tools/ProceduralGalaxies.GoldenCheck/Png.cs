using System;
using System.IO;
using System.IO.Compression;

namespace ProceduralGalaxies.GoldenCheck
{
    /// <summary>Minimal RGBA PNG writer (no dependencies; works on .NET Framework and .NET 8).</summary>
    public static class Png
    {
        public static void Write(string path, int width, int height, byte[] rgba)
        {
            using var file = File.Create(path);
            file.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, 0, 8);
            var ihdr = new byte[13];
            BigEndian(ihdr, 0, (uint)width);
            BigEndian(ihdr, 4, (uint)height);
            ihdr[8] = 8; ihdr[9] = 6; // 8-bit RGBA
            Chunk(file, "IHDR", ihdr);

            var raw = new byte[(width * 4 + 1) * height];
            for (int y = 0; y < height; y++)
            {
                raw[y * (width * 4 + 1)] = 0;
                Buffer.BlockCopy(rgba, y * width * 4, raw, y * (width * 4 + 1) + 1, width * 4);
            }
            using var z = new MemoryStream();
            z.WriteByte(0x78); z.WriteByte(0x9C);
            using (var deflate = new DeflateStream(z, CompressionLevel.Optimal, leaveOpen: true)) deflate.Write(raw, 0, raw.Length);
            uint a = 1, b = 0;
            foreach (byte x in raw) { a = (a + x) % 65521; b = (b + a) % 65521; }
            var adler = new byte[4];
            BigEndian(adler, 0, (b << 16) | a);
            z.Write(adler, 0, 4);
            Chunk(file, "IDAT", z.ToArray());
            Chunk(file, "IEND", new byte[0]);
        }

        private static void Chunk(Stream s, string type, byte[] data)
        {
            var len = new byte[4];
            BigEndian(len, 0, (uint)data.Length);
            s.Write(len, 0, 4);
            var t = new byte[] { (byte)type[0], (byte)type[1], (byte)type[2], (byte)type[3] };
            s.Write(t, 0, 4);
            s.Write(data, 0, data.Length);
            uint crc = Crc(Crc(0xFFFFFFFF, t), data) ^ 0xFFFFFFFF;
            var c = new byte[4];
            BigEndian(c, 0, crc);
            s.Write(c, 0, 4);
        }

        private static readonly uint[] Table = MakeTable();

        private static uint[] MakeTable()
        {
            var t = new uint[256];
            for (uint n = 0; n < 256; n++)
            {
                uint c = n;
                for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
                t[n] = c;
            }
            return t;
        }

        private static uint Crc(uint crc, byte[] data)
        {
            foreach (byte x in data) crc = Table[(crc ^ x) & 0xFF] ^ (crc >> 8);
            return crc;
        }

        private static void BigEndian(byte[] b, int o, uint v)
        {
            b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v;
        }
    }
}
