using System;
using System.IO;
using System.IO.Compression;

/// <summary>An 8-bit RGB picture.</summary>
internal sealed class Image
{
    public Image(int width, int height)
    {
        Width = width;
        Height = height;
        Rgb = new byte[width * height * 3];
    }

    public int Width { get; }
    public int Height { get; }
    public byte[] Rgb { get; }

    /// <summary>Sets a pixel from 0–1 channels (already sRGB).</summary>
    public void Set(int x, int y, double r, double g, double b)
    {
        int i = (y * Width + x) * 3;
        Rgb[i] = ToByte(r);
        Rgb[i + 1] = ToByte(g);
        Rgb[i + 2] = ToByte(b);
    }

    public void Set(int x, int y, byte r, byte g, byte b)
    {
        int i = (y * Width + x) * 3;
        Rgb[i] = r;
        Rgb[i + 1] = g;
        Rgb[i + 2] = b;
    }

    /// <summary>Copies <paramref name="src"/> with its top-left corner at (x0, y0).</summary>
    public void Blit(Image src, int x0, int y0)
    {
        for (int y = 0; y < src.Height; y++)
            Buffer.BlockCopy(src.Rgb, y * src.Width * 3, Rgb, ((y0 + y) * Width + x0) * 3, src.Width * 3);
    }

    /// <summary>Draws a number with a 3×5 pixel font, each font pixel <paramref name="scale"/> pixels wide, on a dark box.</summary>
    public void DrawNumber(int x0, int y0, int number, int scale)
    {
        string text = number.ToString(System.Globalization.CultureInfo.InvariantCulture);
        int w = (text.Length * 4 + 1) * scale, h = 7 * scale;
        for (int y = y0; y < y0 + h && y < Height; y++)
            for (int x = x0; x < x0 + w && x < Width; x++)
                Set(x, y, (byte)0, (byte)0, (byte)0);
        for (int c = 0; c < text.Length; c++)
        {
            int glyph = Digits[text[c] - '0'];
            for (int gy = 0; gy < 5; gy++)
                for (int gx = 0; gx < 3; gx++)
                {
                    if ((glyph >> (14 - (gy * 3 + gx)) & 1) == 0) continue;
                    for (int sy = 0; sy < scale; sy++)
                        for (int sx = 0; sx < scale; sx++)
                        {
                            int x = x0 + (1 + c * 4 + gx) * scale + sx, y = y0 + (1 + gy) * scale + sy;
                            if (x < Width && y < Height) Set(x, y, (byte)255, (byte)255, (byte)255);
                        }
                }
        }
    }

    /// <summary>3×5 digit glyphs, one bit per pixel, row by row from the top-left (bit 14).</summary>
    private static readonly int[] Digits =
    {
        0b111_101_101_101_111, 0b010_110_010_010_111, 0b111_001_111_100_111, 0b111_001_111_001_111, 0b101_101_111_001_001,
        0b111_100_111_001_111, 0b111_100_111_101_111, 0b111_001_001_001_001, 0b111_101_111_101_111, 0b111_101_111_001_111,
    };

    private static byte ToByte(double v) => v <= 0 ? (byte)0 : v >= 1 ? (byte)255 : (byte)(v * 255 + 0.5);
}

/// <summary>Minimal PNG writer: 8-bit RGB, no interlace, filter 0 on every row, one IDAT chunk.</summary>
internal static class Png
{
    private static readonly uint[] CrcTable = MakeCrcTable();

    public static void Write(string path, Image img)
    {
        using FileStream fs = File.Create(path);
        fs.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });

        var ihdr = new byte[13];
        PutBE(ihdr, 0, (uint)img.Width);
        PutBE(ihdr, 4, (uint)img.Height);
        ihdr[8] = 8; // bit depth
        ihdr[9] = 2; // colour type: truecolour; compression, filter and interlace methods stay 0
        Chunk(fs, "IHDR", ihdr);

        var compressed = new MemoryStream();
        using (var z = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
        {
            int stride = img.Width * 3;
            var row = new byte[stride + 1]; // row[0] = 0: filter type None
            for (int y = 0; y < img.Height; y++)
            {
                Buffer.BlockCopy(img.Rgb, y * stride, row, 1, stride);
                z.Write(row, 0, row.Length);
            }
        }
        Chunk(fs, "IDAT", compressed.ToArray());
        Chunk(fs, "IEND", Array.Empty<byte>());
    }

    private static void Chunk(Stream s, string type, byte[] data)
    {
        var head = new byte[8];
        PutBE(head, 0, (uint)data.Length);
        for (int i = 0; i < 4; i++) head[4 + i] = (byte)type[i];
        s.Write(head, 0, 8);
        s.Write(data, 0, data.Length);
        uint crc = Crc(Crc(0xFFFFFFFFu, head, 4, 4), data, 0, data.Length) ^ 0xFFFFFFFFu; // CRC covers type and data
        var tail = new byte[4];
        PutBE(tail, 0, crc);
        s.Write(tail, 0, 4);
    }

    private static uint Crc(uint c, byte[] buf, int offset, int count)
    {
        for (int i = offset; i < offset + count; i++) c = CrcTable[(c ^ buf[i]) & 0xFF] ^ (c >> 8);
        return c;
    }

    private static uint[] MakeCrcTable()
    {
        var t = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            t[n] = c;
        }
        return t;
    }

    private static void PutBE(byte[] b, int o, uint v)
    {
        b[o] = (byte)(v >> 24);
        b[o + 1] = (byte)(v >> 16);
        b[o + 2] = (byte)(v >> 8);
        b[o + 3] = (byte)v;
    }
}
