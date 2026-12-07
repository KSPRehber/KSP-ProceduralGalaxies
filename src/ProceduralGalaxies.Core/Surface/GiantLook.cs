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
            Draws dr = DrawFor(id);
            double bandFrequency = dr.BandFrequency, turbulence = dr.Turbulence, tone = dr.Tone, hue = dr.Hue, family = dr.Family;
            int storms = dr.StormLat.Length;
            double[] stormLat = dr.StormLat, stormLon = dr.StormLon, stormSize = dr.StormSize, stormPower = dr.StormPower;
            GiantClass cls = ClassOf(kind, temperatureK);
            double contrast = dr.Contrast * BandStrength(cls, dr.Haze);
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
            byte[] rgba = Buffers.Bytes(Width * Height * 4); // scratch (Buffers): every byte written below
            for (int k = 0; k < pattern.Length; k++)
            {
                rgba[k * 4] = rgba[k * 4 + 1] = rgba[k * 4 + 2] = pattern[k];
                rgba[k * 4 + 3] = 255;
            }
            byte[] dxt = Dxt.EncodeWithMips(rgba, Width, Height, false);
            Buffers.Return(rgba);

            SurfaceColor[] stops = Palette(cls, family, tone, hue);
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

        /// <summary>A giant's draws, in their fixed order (append only): one function for the texture and the sky colour.</summary>
        private struct Draws
        {
            public double BandFrequency, Turbulence, Contrast, Tone, Hue, Family, Haze;
            public double[] StormLat, StormLon, StormSize, StormPower;
        }

        private static Draws DrawFor(Model.Vbid id)
        {
            var d = new Draw(AddressHash.Combine(SystemGenerator.BodyHash(id), BandStream));
            var r = new Draws
            {
                BandFrequency = d.Range(5, 11),   // bands from pole to pole
                Turbulence = d.Range(0.02, 0.07), // how far band edges wander, in sin(latitude)
                Contrast = d.Range(0.6, 1.0),
            };
            int storms = d.Int(0, 3);
            r.StormLat = new double[storms];
            r.StormLon = new double[storms];
            r.StormSize = new double[storms];
            r.StormPower = new double[storms];
            for (int i = 0; i < storms; i++)
            {
                r.StormLat[i] = d.Range(-0.8, 0.8);
                r.StormLon[i] = d.Range(0, DetMath.TwoPi);
                r.StormSize[i] = d.Range(0.03, 0.1);
                r.StormPower[i] = d.Range(-0.35, 0.35);
            }
            r.Tone = d.Uniform();
            r.Hue = d.Range(-1, 1);
            // Appended in the looks phase (B1): which colour family, and how hazy (hazier = weaker bands).
            r.Family = d.Uniform();
            r.Haze = d.Uniform();
            return r;
        }

        /// <summary>
        /// The sky (atmosphere rim) colour that goes with a giant's bands: its bright-zone colour, brightest channel 1. The
        /// mapper uses it for <see cref="AtmosphereLook"/>, so the rim matches the body (looks phase B1).
        /// </summary>
        public static SurfaceColor SkyColor(Model.Vbid id, BodyKind kind, double temperatureK)
        {
            if (id == null) throw new ArgumentNullException(nameof(id));
            Draws r = DrawFor(id);
            SurfaceColor c = Palette(ClassOf(kind, temperatureK), r.Family, r.Tone, r.Hue)[3];
            double m = Math.Max(c.R, Math.Max(c.G, c.B));
            return m > 0 ? new SurfaceColor(c.R / m, c.G / m, c.B / m) : new SurfaceColor(1, 1, 1);
        }

        /// <summary>
        /// The colour of a giant's atmosphere rim as drawn (scaled space and both maps), brightness included. Bright
        /// classes keep their sky colour (<see cref="SkyColor"/>, brightest channel 1). A dark class (its bright zone under 0.7,
        /// the alkali and silicate giants) takes the hue of its upper bands and stays dusky (at most 1.8 × their
        /// brightness): normalising its dim purple zone to full brightness drew a lavender glow around a dark brown disk
        /// (owner, 2026-12-05). Cosmetic and not stored: <see cref="SkyColor"/>, which also sets the scattering, is unchanged.
        /// </summary>
        public static SurfaceColor RimColor(Model.Vbid id, BodyKind kind, double temperatureK)
        {
            if (id == null) throw new ArgumentNullException(nameof(id));
            Draws r = DrawFor(id);
            SurfaceColor[] stops = Palette(ClassOf(kind, temperatureK), r.Family, r.Tone, r.Hue);
            SurfaceColor zone = stops[3];
            double zm = Math.Max(zone.R, Math.Max(zone.G, zone.B));
            if (zm >= 0.7) return SkyColor(id, kind, temperatureK);
            double mr = (stops[2].R + stops[3].R + stops[4].R) / 3, mg = (stops[2].G + stops[3].G + stops[4].G) / 3,
                   mb = (stops[2].B + stops[3].B + stops[4].B) / 3;
            double m = Math.Max(mr, Math.Max(mg, mb));
            if (m <= 0) return new SurfaceColor(0, 0, 0);
            double k = Math.Min(1, 1.8 * m) / m;
            return new SurfaceColor(mr * k, mg * k, mb * k);
        }

        /// <summary>True for the body kinds drawn as giants (bands, no surface).</summary>
        public static bool IsGiant(BodyKind kind) =>
            kind == BodyKind.GasGiant || kind == BodyKind.IceGiant || kind == BodyKind.MiniNeptune || kind == BodyKind.HotJupiter;

        /// <summary>
        /// What a giant looks like (looks phase B1): gas giants and warm mini-Neptunes follow Sudarsky's temperature classes;
        /// ice giants and cold mini-Neptunes take one of several ice-giant colour families.
        /// </summary>
        public enum GiantClass
        {
            /// <summary>Ice giants and cold mini-Neptunes (methane blues and greens).</summary>
            IceGiant,
            /// <summary>Ammonia clouds, under 150 K: cream, gold and brown bands.</summary>
            Ammonia,
            /// <summary>Water clouds, 150–350 K: bright white, faint bands.</summary>
            Water,
            /// <summary>Cloudless, 350–800 K: azure, nearly featureless.</summary>
            Cloudless,
            /// <summary>Alkali metals, 800–1 400 K: dark brown to purple.</summary>
            Alkali,
            /// <summary>Silicate clouds, above 1 400 K: dark grey-red.</summary>
            Silicate,
        }

        /// <summary>The class of a giant of <paramref name="kind"/> at <paramref name="temperatureK"/> (its 1-bar temperature).</summary>
        public static GiantClass ClassOf(BodyKind kind, double temperatureK)
        {
            if (kind == BodyKind.IceGiant) return GiantClass.IceGiant;
            if (kind == BodyKind.MiniNeptune && temperatureK < 150) return GiantClass.IceGiant;
            if (temperatureK < 150) return GiantClass.Ammonia;
            if (temperatureK < 350) return GiantClass.Water;
            if (temperatureK < 800) return GiantClass.Cloudless;
            if (temperatureK < 1400) return GiantClass.Alkali;
            return GiantClass.Silicate;
        }

        /// <summary>Band contrast multiplier: hazy giants show weaker bands; cloudless ones barely any. Taste.</summary>
        private static double BandStrength(GiantClass cls, double haze)
        {
            switch (cls)
            {
                case GiantClass.Cloudless: return 0.25 + 0.25 * (1 - haze);
                case GiantClass.Water: return 0.35 + 0.35 * (1 - haze);
                case GiantClass.IceGiant: return 0.3 + 0.7 * (1 - haze * haze);
                default: return 0.6 + 0.4 * (1 - haze * haze);
            }
        }

        /// <summary>Colour stops from dark band to bright zone, by class and colour family. Taste.</summary>
        private static SurfaceColor[] Palette(GiantClass cls, double family, double tone, double hue)
        {
            SurfaceColor[] s;
            switch (cls)
            {
                case GiantClass.IceGiant:
                    if (family < 0.3) s = new[] { C(0.12, 0.26, 0.55), C(0.20, 0.40, 0.72), C(0.32, 0.55, 0.85), C(0.50, 0.70, 0.92), C(0.75, 0.86, 0.96) };      // deep blue
                    else if (family < 0.55) s = new[] { C(0.42, 0.66, 0.74), C(0.55, 0.78, 0.84), C(0.66, 0.86, 0.89), C(0.78, 0.92, 0.93), C(0.86, 0.96, 0.96) }; // pale cyan
                    else if (family < 0.75) s = new[] { C(0.10, 0.36, 0.40), C(0.18, 0.50, 0.52), C(0.30, 0.64, 0.62), C(0.50, 0.78, 0.74), C(0.74, 0.90, 0.86) }; // teal
                    else if (family < 0.9) s = new[] { C(0.30, 0.26, 0.52), C(0.42, 0.38, 0.66), C(0.56, 0.52, 0.78), C(0.70, 0.68, 0.88), C(0.86, 0.84, 0.95) };  // violet haze
                    else s = new[] { C(0.30, 0.38, 0.36), C(0.42, 0.52, 0.48), C(0.56, 0.64, 0.60), C(0.70, 0.76, 0.72), C(0.84, 0.88, 0.85) };                     // grey-green
                    break;
                case GiantClass.Water:
                    s = family < 0.6
                        ? new[] { C(0.66, 0.68, 0.70), C(0.78, 0.80, 0.82), C(0.88, 0.89, 0.90), C(0.94, 0.95, 0.96), C(0.98, 0.98, 0.99) }   // white
                        : new[] { C(0.64, 0.62, 0.56), C(0.76, 0.74, 0.68), C(0.86, 0.85, 0.80), C(0.93, 0.92, 0.88), C(0.98, 0.97, 0.95) }; // ivory
                    break;
                case GiantClass.Cloudless:
                    s = family < 0.6
                        ? new[] { C(0.16, 0.34, 0.66), C(0.24, 0.46, 0.80), C(0.34, 0.58, 0.90), C(0.48, 0.70, 0.95), C(0.66, 0.82, 0.98) }   // azure
                        : new[] { C(0.20, 0.30, 0.58), C(0.30, 0.40, 0.70), C(0.40, 0.52, 0.80), C(0.54, 0.64, 0.88), C(0.70, 0.78, 0.94) }; // slate blue
                    break;
                case GiantClass.Alkali:
                    s = new[] { C(0.07, 0.05, 0.08), C(0.16, 0.09, 0.12), C(0.28, 0.14, 0.14), C(0.30, 0.22, 0.34), C(0.46, 0.32, 0.30) };     // dark brown-purple
                    break;
                case GiantClass.Silicate:
                    s = new[] { C(0.10, 0.07, 0.07), C(0.24, 0.12, 0.10), C(0.38, 0.18, 0.12), C(0.44, 0.30, 0.26), C(0.58, 0.44, 0.38) };     // dark grey-red
                    break;
                default: // Ammonia
                    s = family < 0.45
                        ? new[] { C(0.40, 0.26, 0.18), C(0.62, 0.44, 0.30), C(0.82, 0.68, 0.52), C(0.92, 0.85, 0.72), C(0.98, 0.95, 0.88) }   // cream and brown
                        : family < 0.8
                            ? new[] { C(0.62, 0.52, 0.36), C(0.78, 0.68, 0.48), C(0.88, 0.80, 0.60), C(0.93, 0.88, 0.72), C(0.97, 0.94, 0.84) } // pale gold
                            : new[] { C(0.45, 0.20, 0.12), C(0.66, 0.36, 0.20), C(0.84, 0.58, 0.38), C(0.93, 0.80, 0.64), C(0.98, 0.93, 0.85) }; // orange and rust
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
