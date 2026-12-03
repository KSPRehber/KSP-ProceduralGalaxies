using System;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Imaging;
using ProceduralGalaxies.Core.Noise;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.Surface
{
    /// <summary>
    /// A gas or ice giant's bands, for KSP's gas giant shader (research 16 §4, step 0 §10): a one-channel band pattern
    /// (<c>_CloudPatternTexture</c>, only red is read) and colour ramps the shader looks up along v by pattern
    /// intensity (<c>_CloudColorMap</c>, <c>_CloudColorMap2</c>, <c>_DetailCloudColorMap</c>). Jool's normal, detail
    /// and swirl maps stay shared. Cosmetic; built off the main thread.
    /// </summary>
    public sealed class GiantLookData
    {
        public GiantLookData(int width, int height, byte[] pattern, byte[] patternDxt1, byte[][] ramps)
        {
            Width = width;
            Height = height;
            Pattern = pattern;
            PatternDxt1 = patternDxt1;
            Ramps = ramps;
        }

        public int Width { get; }
        public int Height { get; }
        /// <summary>Band intensity per pixel (width × height, row 0 at the bottom), for baking a plain colour map.</summary>
        public byte[] Pattern { get; }
        /// <summary>The pattern as a DXT1 chain with mips (grey).</summary>
        public byte[] PatternDxt1 { get; }
        /// <summary>Three ramps, each <see cref="GiantLook.RampHeight"/> × 2 RGBA32 pixels, intensity along v.</summary>
        public byte[][] Ramps { get; }
    }

    public static class GiantLook
    {
        public const int RampHeight = 256;
        private const ulong BandStream = 8;
        /// <summary>The width of the scaled-space band map; <see cref="Build"/> takes wider ones for close-ups.</summary>
        public const int BaseWidth = 2048;

        /// <summary>
        /// The bands of giant <paramref name="id"/> (stream 8 on its body hash), coloured for its kind and temperature,
        /// <paramref name="width"/> × width / 2 texels. Each doubling of the width over <see cref="BaseWidth"/> adds one
        /// octave of finer turbulence; the coarser octaves are unchanged, so a close-up map is the base map with more detail
        /// (and the base width gives the same bytes as before close-ups existed).
        /// </summary>
        public static GiantLookData Build(Model.Vbid id, BodyKind kind, double temperatureK, int width = BaseWidth)
        {
            if (id == null) throw new ArgumentNullException(nameof(id));
            if (width < 64 || width % 64 != 0) throw new ArgumentOutOfRangeException(nameof(width), "Width must be a multiple of 64.");
            int Width = width, Height = width / 2;
            int extra = 0;
            for (int w = BaseWidth; w < width; w *= 2) extra++;
            // Fbm divides by the sum of its octave weights: keep the base octaves' weight so added octaves only add detail.
            double swirlScale = OctaveWeight(4 + extra, 0.55) / OctaveWeight(4, 0.55);
            double bandScale = OctaveWeight(3 + extra, 0.5) / OctaveWeight(3, 0.5);
            var d = new Draw(AddressHash.Combine(SystemGenerator.BodyHash(id), BandStream));
            // Fixed draw order (append only).
            double bandFrequency = d.Range(5, 11);      // bands from pole to pole
            double turbulence = d.Range(0.02, 0.07);    // how far band edges wander, in sin(latitude)
            double contrast = d.Range(0.6, 1.0);
            int storms = d.Int(0, 3);
            var stormLat = new double[storms];
            var stormLon = new double[storms];
            var stormSize = new double[storms];
            var stormPower = new double[storms];
            for (int i = 0; i < storms; i++)
            {
                stormLat[i] = d.Range(-0.8, 0.8);
                stormLon[i] = d.Range(0, DetMath.TwoPi);
                stormSize[i] = d.Range(0.03, 0.1);
                stormPower[i] = d.Range(-0.35, 0.35);
            }
            double tone = d.Uniform();
            double hue = d.Range(-1, 1);
            ulong seed = AddressHash.Combine(SystemGenerator.BodyHash(id), BandStream + 1);
            var sinU = new double[Width];
            var cosU = new double[Width];
            for (int i = 0; i < Width; i++)
            {
                sinU[i] = DetMath.Sin((i + 0.5) / Width * DetMath.TwoPi);
                cosU[i] = DetMath.Cos((i + 0.5) / Width * DetMath.TwoPi);
            }

            var bands = new GradientNoise3(AddressHash.Combine(seed, 1));
            var swirl = new GradientNoise3(AddressHash.Combine(seed, 2));
            var pattern = new byte[Width * Height];
            Parallel.For(0, Height, j =>
            {
                double lat = ((j + 0.5) / Height - 0.5) * DetMath.Pi;
                double sy = DetMath.Sin(lat), cy = DetMath.Cos(lat);
                for (int i = 0; i < Width; i++)
                {
                    double theta = (i + 0.5) / Width * DetMath.TwoPi;
                    double x = cy * sinU[i], z = cy * cosU[i];
                    // Band edges wander with a stretched turbulence field (long along the bands, short across).
                    double wander = swirl.Fbm(x * 6, sy * 18, z * 6, 4 + extra, 2, 0.55) * swirlScale * turbulence;
                    double v = bands.Fbm(0.37, (sy + wander) * bandFrequency, 0.73, 3 + extra, 2.1, 0.5) * bandScale;
                    double p = 0.5 + 0.5 * contrast * v;
                    for (int s = 0; s < storms; s++)
                    {
                        double dl = sy - stormLat[s], dt = theta - stormLon[s];
                        if (dt > DetMath.Pi) dt -= DetMath.TwoPi;
                        else if (dt < -DetMath.Pi) dt += DetMath.TwoPi;
                        double dist2 = (dl * dl + dt * dt * cy * cy * 0.25) / (stormSize[s] * stormSize[s]); // ovals, wider than tall
                        if (dist2 < 1)
                        {
                            double f = 1 - dist2;
                            p += stormPower[s] * f * f;
                        }
                    }
                    int q = (int)(DetMath.Clamp(p, 0, 1) * 255 + 0.5);
                    pattern[j * Width + i] = (byte)q;
                }
            });
            var rgba = new byte[Width * Height * 4];
            for (int k = 0; k < pattern.Length; k++)
            {
                rgba[k * 4] = rgba[k * 4 + 1] = rgba[k * 4 + 2] = pattern[k];
                rgba[k * 4 + 3] = 255;
            }
            byte[] dxt = Dxt.EncodeWithMips(rgba, Width, Height, false);

            SurfaceColor[] stops = Palette(kind, temperatureK, tone, hue);
            var ramps = new byte[3][];
            for (int r = 0; r < 3; r++) ramps[r] = Ramp(stops, r);
            return new GiantLookData(Width, Height, pattern, dxt, ramps);
        }

        private static double OctaveWeight(int octaves, double gain)
        {
            double sum = 0, amp = 1;
            for (int i = 0; i < octaves; i++) { sum += amp; amp *= gain; }
            return sum;
        }

        /// <summary>Colour stops from dark band to bright zone. Taste.</summary>
        private static SurfaceColor[] Palette(BodyKind kind, double tempK, double tone, double hue)
        {
            SurfaceColor[] s;
            switch (kind)
            {
                case BodyKind.IceGiant:
                case BodyKind.MiniNeptune:
                    s = tempK < 90
                        ? new[] { C(0.42, 0.66, 0.74), C(0.55, 0.78, 0.84), C(0.66, 0.86, 0.89), C(0.78, 0.92, 0.93), C(0.86, 0.96, 0.96) }  // pale cyan
                        : new[] { C(0.12, 0.26, 0.55), C(0.20, 0.40, 0.72), C(0.32, 0.55, 0.85), C(0.50, 0.70, 0.92), C(0.75, 0.86, 0.96) }; // deep blue
                    break;
                case BodyKind.HotJupiter:
                    s = new[] { C(0.08, 0.06, 0.10), C(0.25, 0.10, 0.10), C(0.45, 0.18, 0.10), C(0.30, 0.25, 0.40), C(0.60, 0.40, 0.30) };
                    break;
                default:
                    s = tempK < 110
                        ? new[] { C(0.62, 0.52, 0.36), C(0.78, 0.68, 0.48), C(0.88, 0.80, 0.60), C(0.93, 0.88, 0.72), C(0.97, 0.94, 0.84) }  // pale gold
                        : new[] { C(0.40, 0.26, 0.18), C(0.62, 0.44, 0.30), C(0.82, 0.68, 0.52), C(0.92, 0.85, 0.72), C(0.98, 0.95, 0.88) }; // cream and brown
                    break;
            }
            for (int i = 0; i < s.Length; i++)
            {
                SurfaceColor c = s[i];
                double k = 0.9 + 0.2 * tone;
                s[i] = new SurfaceColor(c.R * (1 + 0.06 * hue), c.G, c.B * (1 - 0.06 * hue)).Scaled(k);
            }
            return s;
        }

        /// <summary>A 2 × <see cref="RampHeight"/> ramp; variants 1 and 2 shift the stops slightly for the second and detail maps.</summary>
        private static byte[] Ramp(SurfaceColor[] stops, int variant)
        {
            var px = new byte[2 * RampHeight * 4];
            double shift = variant * 0.04;
            for (int y = 0; y < RampHeight; y++)
            {
                double t = DetMath.Clamp(y / (double)(RampHeight - 1) + shift - 0.04, 0, 1) * (stops.Length - 1);
                int a = Math.Min((int)t, stops.Length - 2);
                SurfaceColor c = SurfaceColor.Lerp(stops[a], stops[a + 1], t - a);
                for (int x = 0; x < 2; x++)
                {
                    int p = (y * 2 + x) * 4;
                    px[p] = (byte)(c.R * 255 + 0.5);
                    px[p + 1] = (byte)(c.G * 255 + 0.5);
                    px[p + 2] = (byte)(c.B * 255 + 0.5);
                    px[p + 3] = 255;
                }
            }
            return px;
        }

        private static SurfaceColor C(double r, double g, double b) => new SurfaceColor(r, g, b);
    }
}
