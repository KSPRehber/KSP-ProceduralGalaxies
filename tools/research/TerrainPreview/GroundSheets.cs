// Looks phase B5 (research 24 step 1): pictures of the ground detail families (GroundTextures) and of each surface
// style's four families (GroundLook), so the close-up ground can be judged before any shader exists.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using ProceduralGalaxies.Core.Imaging;
using ProceduralGalaxies.Core.Surface;

internal static class GroundSheets
{
    /// <summary>A decoded family: level 0 of both DXT chains, as the GPU would sample them.</summary>
    private sealed class Decoded
    {
        public GroundFamily Family;
        public int Size;
        public byte[] Albedo = Array.Empty<byte>(); // RGBA, A = height
        public byte[] Normal = Array.Empty<byte>(); // (255, y, y, x)
    }

    /// <summary>
    /// Writes <c>ground-&lt;family&gt;.png</c> per family and <c>ground-style-&lt;style&gt;-&lt;kind&gt;.png</c> per style and
    /// kind found among <paramref name="specs"/>, and appends timings and the legend to <paramref name="index"/>.
    /// </summary>
    public static void Write(string outDir, int size, IReadOnlyList<SurfaceSpec> specs, StringBuilder index)
    {
        index.AppendLine($"== Ground families (GroundTextures.Version {GroundTextures.Version}, GroundLook.Version {GroundLook.Version}), {size} px ==");
        index.AppendLine("ground-<family>.png, 2048 x 2048: top left the albedo tiled 2 x 2 (half resolution, look for seams);");
        index.AppendLine("top right the same lit by its normal map (sun from the upper left, 35 deg up); bottom left one tile at full");
        index.AppendLine("resolution lit by a low sun (20 deg up) from the left; bottom right the height (alpha), black = low.");
        index.AppendLine("All panels from the decoded DXT level 0, as the GPU samples it. A tile is about 2 m.");
        var decoded = new Dictionary<GroundFamily, Decoded>();
        var watch = new Stopwatch();
        foreach (GroundFamily f in GroundTextures.Families)
        {
            watch.Restart();
            GroundImage img = GroundTextures.Render(f, size);
            double render = watch.Elapsed.TotalMilliseconds;
            watch.Restart();
            GroundTextureData data = GroundTextures.Encode(img);
            double encode = watch.Elapsed.TotalMilliseconds;
            var d = new Decoded
            {
                Family = f,
                Size = size,
                Albedo = Dxt.DecodeLevel0(data.AlbedoHeight, size, size, true),
                Normal = Dxt.DecodeLevel0(data.Normal, size, size, true),
            };
            decoded[f] = d;
            Png.Write(Path.Combine(outDir, $"ground-{Name(f)}.png"), FamilySheet(d));
            string line = $"{f}: render {render:0} ms, DXT encode {encode:0} ms, total {render + encode:0} ms; " +
                          $"albedo {data.AlbedoHeight.Length / 1024} KiB, normal {data.Normal.Length / 1024} KiB; " + Stats(img);
            index.AppendLine(line);
            Console.WriteLine(line);
        }
        index.AppendLine();

        index.AppendLine("ground-style-<style>-<kind>.png, 2048 x 1024: the body's low, mid, high and steep families left to right,");
        index.AppendLine("multiplied by its low, mid, high and mid palette colours and lit (sun 35 deg up). Top row: half a tile at");
        index.AppendLine("full resolution (about 1 m across). Bottom row: 4 x 4 tiles at 128 px each (about 8 m), for repetition.");
        index.AppendLine("Contrast and grain are the body's GroundLook values.");
        var seen = new HashSet<string>();
        foreach (SurfaceSpec spec in specs)
        {
            string key = Name(spec.Style) + "-" + spec.Kind.ToString().ToLowerInvariant();
            if (!seen.Add(key)) continue;
            GroundLook look = GroundLook.For(spec);
            Png.Write(Path.Combine(outDir, $"ground-style-{key}.png"), StyleSheet(spec, look, decoded));
            index.AppendLine($"ground-style-{key}.png: {look}, contrast {look.Contrast:0.00}, grain {look.Grain:0.00}, " +
                             $"turns {look.QuarterTurns}{(look.Mirrored ? " mirrored" : "")}; colours low {spec.LowColor} mid {spec.MidColor} high {spec.HighColor}");
        }
        index.AppendLine();
    }

    private static string Stats(GroundImage img)
    {
        int n = img.Size * img.Size;
        double r = 0, g = 0, b = 0;
        var heights = new int[256];
        for (int p = 0; p < n; p++)
        {
            r += img.AlbedoHeight[p * 4];
            g += img.AlbedoHeight[p * 4 + 1];
            b += img.AlbedoHeight[p * 4 + 2];
            heights[img.AlbedoHeight[p * 4 + 3]]++;
        }
        double sd = 0, mean = (r + g + b) / (3.0 * n);
        for (int p = 0; p < n; p++)
        {
            double l = (img.AlbedoHeight[p * 4] + img.AlbedoHeight[p * 4 + 1] + img.AlbedoHeight[p * 4 + 2]) / 3.0 - mean;
            sd += l * l;
        }
        return $"mean RGB {r / n:0.0} {g / n:0.0} {b / n:0.0}, albedo sd {Math.Sqrt(sd / n):0.0}, height 1/10/50/90/99% " +
               $"{Percentile(heights, n, 0.01)}/{Percentile(heights, n, 0.1)}/{Percentile(heights, n, 0.5)}/" +
               $"{Percentile(heights, n, 0.9)}/{Percentile(heights, n, 0.99)}";
    }

    private static int Percentile(int[] hist, int n, double q)
    {
        int acc = 0;
        for (int i = 0; i < 256; i++)
        {
            acc += hist[i];
            if (acc >= q * n) return i;
        }
        return 255;
    }

    private static Image FamilySheet(Decoded d)
    {
        int s = d.Size;
        var sheet = new Image(2048, 2048);
        var sun = Light(35, 135);
        var low = Light(20, 180);
        // Top left: albedo 2 × 2 at half resolution; top right: lit 2 × 2 at half resolution.
        for (int y = 0; y < 1024; y++)
            for (int x = 0; x < 1024; x++)
            {
                // Panel pixel (x, y) covers texels (2x, 2x+1) of the tile repeated twice; image y down = texture v up.
                double tu = (x * 2.0 * s / 1024) % s, tv = (s - 1 - (y * 2.0 * s / 1024) % s);
                int i = (int)tu, j = (int)tv;
                Sample(d, i, j, Math.Max(1, 2 * s / 1024), out double r, out double g, out double b, out double nx, out double ny, out double nz, out _);
                sheet.Set(x, y, r, g, b);
                Lit(r, g, b, nx, ny, nz, sun, 1, 1, out double lr, out double lg, out double lb);
                sheet.Set(1024 + x, y, lr, lg, lb);
            }
        // Bottom left: one tile at full resolution, low sun. Bottom right: height.
        for (int y = 0; y < 1024; y++)
            for (int x = 0; x < 1024; x++)
            {
                int i = x * s / 1024, j = s - 1 - y * s / 1024;
                Sample(d, i, j, 1, out double r, out double g, out double b, out double nx, out double ny, out double nz, out double h);
                Lit(r, g, b, nx, ny, nz, low, 1, 1, out double lr, out double lg, out double lb);
                sheet.Set(x, 1024 + y, lr, lg, lb);
                sheet.Set(1024 + x, 1024 + y, h, h, h);
            }
        return sheet;
    }

    private static Image StyleSheet(SurfaceSpec spec, GroundLook look, Dictionary<GroundFamily, Decoded> decoded)
    {
        var sheet = new Image(2048, 1024);
        SurfaceColor[] tints = { spec.LowColor, spec.MidColor, spec.HighColor, spec.MidColor };
        GroundFamily[] fams = look.Families;
        var sun = Light(35, 135);
        for (int k = 0; k < 4; k++)
        {
            Decoded d = decoded[fams[k]];
            int s = d.Size;
            SurfaceColor c = tints[k];
            for (int y = 0; y < 512; y++)
                for (int x = 0; x < 512; x++)
                {
                    // Top: half a tile at full resolution.
                    int i = x * s / 1024, j = s - 1 - y * s / 1024;
                    Sample(d, i, j, 1, out double r, out double g, out double b, out double nx, out double ny, out double nz, out _);
                    Tinted(r, g, b, c, look.Contrast, out r, out g, out b);
                    Lit(r, g, b, nx, ny, nz, sun, look.Grain, 1, out double lr, out double lg, out double lb);
                    sheet.Set(k * 512 + x, y, lr, lg, lb);
                    // Bottom: 4 × 4 tiles at 128 px each.
                    int i2 = (x % 128) * s / 128, j2 = s - 1 - (y % 128) * s / 128;
                    Sample(d, i2, j2, s / 128, out r, out g, out b, out nx, out ny, out nz, out _);
                    Tinted(r, g, b, c, look.Contrast, out r, out g, out b);
                    Lit(r, g, b, nx, ny, nz, sun, look.Grain, 0.6, out lr, out lg, out lb);
                    sheet.Set(k * 512 + x, 512 + y, lr, lg, lb);
                }
        }
        return sheet;
    }

    /// <summary>Box-filtered sample of a <paramref name="box"/> × box block at texel (i, j), wrapping; colours 0–1.</summary>
    private static void Sample(Decoded d, int i, int j, int box, out double r, out double g, out double b,
        out double nx, out double ny, out double nz, out double h)
    {
        int s = d.Size;
        r = g = b = h = nx = ny = 0;
        for (int dy = 0; dy < box; dy++)
            for (int dx = 0; dx < box; dx++)
            {
                int p = (((j + dy) % s) * s + (i + dx) % s) * 4;
                r += d.Albedo[p];
                g += d.Albedo[p + 1];
                b += d.Albedo[p + 2];
                h += d.Albedo[p + 3];
                nx += d.Normal[p + 3] / 255.0 * 2 - 1;
                ny += d.Normal[p + 1] / 255.0 * 2 - 1;
            }
        double k = 1.0 / (box * box);
        r *= k / 255;
        g *= k / 255;
        b *= k / 255;
        h *= k / 255;
        nx *= k;
        ny *= k;
        nz = Math.Sqrt(Math.Max(0, 1 - nx * nx - ny * ny));
    }

    /// <summary>The vertex colour times the detail, as the shader will do it: colour × albedo / neutral, contrast applied.</summary>
    private static void Tinted(double r, double g, double b, SurfaceColor c, double contrast, out double tr, out double tg, out double tb)
    {
        double n = GroundTextures.Neutral;
        tr = c.R * (1 + contrast * (r - n) / n);
        tg = c.G * (1 + contrast * (g - n) / n);
        tb = c.B * (1 + contrast * (b - n) / n);
    }

    private static (double X, double Y, double Z) Light(double elevationDeg, double azimuthDeg)
    {
        double e = elevationDeg * Math.PI / 180, a = azimuthDeg * Math.PI / 180;
        return (Math.Cos(e) * Math.Cos(a), Math.Cos(e) * Math.Sin(a), Math.Sin(e));
    }

    /// <summary>Lambert in linear light with a little ambient, scaled so flat ground shows its albedo; sRGB out.</summary>
    private static void Lit(double r, double g, double b, double nx, double ny, double nz, (double X, double Y, double Z) l, double grain,
        double gain, out double lr, out double lg, out double lb)
    {
        nx *= grain;
        ny *= grain;
        double len = Math.Sqrt(nx * nx + ny * ny + nz * nz);
        double ndl = Math.Max(0, (nx * l.X + ny * l.Y + nz * l.Z) / len);
        const double ambient = 0.15;
        double k = (ambient + ndl) / (ambient + l.Z) * gain + (1 - gain);
        lr = Math.Pow(Math.Pow(Math.Clamp(r, 0, 1), 2.2) * k, 1 / 2.2);
        lg = Math.Pow(Math.Pow(Math.Clamp(g, 0, 1), 2.2) * k, 1 / 2.2);
        lb = Math.Pow(Math.Pow(Math.Clamp(b, 0, 1), 2.2) * k, 1 / 2.2);
    }

    private static string Name(GroundFamily f) => f.ToString().ToLowerInvariant();
    private static string Name(SurfaceStyle s) => s.ToString().ToLowerInvariant();
}
