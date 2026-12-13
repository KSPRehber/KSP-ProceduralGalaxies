using System;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Imaging;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Noise;
using ProceduralGalaxies.Core.Surface.Hooks;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.Surface
{
    /// <summary>The kind of cloud deck a solid body with air gets (looks phase B4).</summary>
    public enum CloudKind
    {
        /// <summary>Water clouds: white, banded by latitude (rain belt, clear subtropics, storm tracks), swirled.</summary>
        Wet,
        /// <summary>A thick, hot atmosphere: an unbroken pale deck with faint bands (Venus-like).</summary>
        Deck,
        /// <summary>Cold, thick air: an even orange-brown haze (Titan-like).</summary>
        Haze,
        /// <summary>Thin air: a few white wisps, mostly over the poles (Mars-like).</summary>
        Wisps,
        /// <summary>Anything else: scattered clouds tinted by the sky.</summary>
        Scattered,
    }

    /// <summary>
    /// The mod's own cloud layer for a solid body with air, drawn on the scaled body when no visual mod brings clouds
    /// (looks phase B4, <c>docs/looks-plan.md</c>). Derived from the stored KSP atmosphere and sky colour, so nothing new
    /// is saved; cosmetic, so it is versioned here (<see cref="Version"/>) and not in the golden file. The same description
    /// is meant to feed the EVE emitter later ("Core describes; the plugin emits").
    /// </summary>
    public sealed class CloudLook
    {
        /// <summary>Bump when the clouds of an existing body change.</summary>
        /// <remarks>2: full-cover kinds (Deck, Haze) are drawn in 2D as a shaded deck under a streak layer.</remarks>
        public const int Version = 2;

        /// <summary>No clouds under this surface pressure.</summary>
        public const double MinPressureKPa = 0.3;

        private const ulong CloudStream = 30;

        private CloudLook(ulong seed, CloudKind kind, double coverage, double altitudeM, SurfaceColor color, double opacity, double banding,
            double polar, double streak, double softness = 0.22, double shadeDepth = 0, CloudLook? upper = null)
        {
            Softness = softness;
            ShadeDepth = shadeDepth;
            Upper = upper;
            Seed = seed;
            Kind = kind;
            Coverage = coverage;
            AltitudeM = altitudeM;
            Color = color;
            Opacity = opacity;
            Banding = banding;
            Polar = polar;
            Streak = streak;
        }

        public ulong Seed { get; }
        public CloudKind Kind { get; }
        /// <summary>Share of the sphere under cloud, 0–1.</summary>
        public double Coverage { get; }
        /// <summary>Height of the layer above sea level, metres.</summary>
        public double AltitudeM { get; }
        /// <summary>Lit colour of the tops.</summary>
        public SurfaceColor Color { get; }
        /// <summary>Opacity of full cover, 0–1.</summary>
        public double Opacity { get; }
        /// <summary>How strongly latitude belts shape the cover, 0–1.</summary>
        public double Banding { get; }
        /// <summary>Extra cover toward the poles, 0–1.</summary>
        public double Polar { get; }
        /// <summary>East–west stretching of the cloud shapes (zonal winds), 1 = none.</summary>
        public double Streak { get; }

        /// <summary>Width of the soft edge of the cover map, in noise units (larger = softer shapes).</summary>
        public double Softness { get; }

        /// <summary>
        /// Full-cover kinds (Deck, Haze): drawn in 2D as an opaque deck whose brightness varies by up to this share
        /// (<see cref="BuildShade"/>) under <see cref="Upper"/>; 0 for kinds drawn as cover with clear gaps. The volumetric
        /// path keeps using the cover map (<see cref="Build"/>).
        /// </summary>
        public double ShadeDepth { get; }

        /// <summary>Full-cover kinds: the lighter, broken streak layer drawn above the shaded deck, drifting faster; else null.</summary>
        public CloudLook? Upper { get; }

        /// <summary>Whether 2D renderers draw this layer as a shaded, opaque deck (<see cref="ShadeDepth"/> &gt; 0).</summary>
        public bool FullCover => ShadeDepth > 0;

        /// <summary>
        /// The clouds of <paramref name="spec"/>, or null for bodies without air (or giants: their bands are their clouds):
        /// today's layer, then the air contributions of the body's features (surface features W7, <see cref="CosmeticHooks"/>;
        /// none before surface version 5, so the layer is today's).
        /// </summary>
        public static CloudLook? For(KspBodySpec spec)
        {
            if (spec == null) throw new ArgumentNullException(nameof(spec));
            return For(spec, CosmeticHooks.For(spec.Appearance?.Surface));
        }

        /// <summary>The same with <paramref name="hooks"/>' air contributions (tests and tools resolve them from stub registries).</summary>
        public static CloudLook? For(KspBodySpec spec, CosmeticHooks hooks)
        {
            if (spec == null) throw new ArgumentNullException(nameof(spec));
            if (hooks == null) throw new ArgumentNullException(nameof(hooks));
            CloudLook? clouds = Base(spec);
            return hooks.AirContributions.Count == 0 ? clouds : hooks.Air(clouds, spec);
        }

        /// <summary>Today's cloud layer of <paramref name="spec"/>, before any feature's air contribution.</summary>
        private static CloudLook? Base(KspBodySpec spec)
        {
            KspAtmosphereSpec? atm = spec.Atmosphere;
            if (!spec.HasSolidSurface || atm == null || atm.PressureSeaLevelKPa < MinPressureKPa) return null;
            ulong seed = AddressHash.Combine(SystemGenerator.BodyHash(spec.Id), CloudStream);
            var d = new Draw(seed);
            double r1 = d.Uniform(), r2 = d.Uniform(), r3 = d.Uniform();
            double p = atm.PressureSeaLevelKPa, t = atm.TemperatureSeaLevelK;
            SurfaceColor sky = spec.Appearance?.Atmosphere?.SkyColor ?? new SurfaceColor(0.6, 0.7, 0.9);
            bool wet = spec.BodyKind == BodyKind.Ocean || atm.ContainsOxygen;
            double alt = DetMath.Clamp(0.08 * atm.DepthM, 1_000, 15_000);
            var white = new SurfaceColor(0.96, 0.96, 0.95);

            // Taste: kinds by pressure and temperature, coverage and look per kind.
            if (p >= 300 || (t >= 420 && p >= 50))
            {
                // Hot decks are sulfur-yellow (Venus); cooler ones grey-white and a little thinner, so the ground shows through.
                double hot = DetMath.Clamp((t - 280) / 150, 0, 1);
                var deck = SurfaceColor.Lerp(new SurfaceColor(0.88, 0.88, 0.86), new SurfaceColor(0.93, 0.86, 0.66), hot);
                SurfaceColor deckColor = SurfaceColor.Lerp(deck, sky, 0.15);
                // Taste (owner, 2026-12-05: the one-shell full cover looked flat): a lighter streak layer above the deck.
                var upper = new CloudLook(AddressHash.Combine(seed, 11), CloudKind.Deck, 0.45 + 0.15 * r2, alt * 2.6,
                    SurfaceColor.Lerp(deckColor, white, 0.45), 0.45, 0.7, 0, 7, 0.45);
                return new CloudLook(seed, CloudKind.Deck, 0.9 + 0.08 * r1, alt * 2, deckColor, 0.85 + 0.12 * hot, 0.6, 0, 4,
                    shadeDepth: 0.32, upper: upper);
            }
            if (t < 170 && p >= 20)
            {
                SurfaceColor hazeColor = SurfaceColor.Lerp(new SurfaceColor(0.78, 0.52, 0.26), sky, 0.15);
                var upper = new CloudLook(AddressHash.Combine(seed, 11), CloudKind.Haze, 0.4 + 0.15 * r2, alt * 2.6,
                    SurfaceColor.Lerp(hazeColor, new SurfaceColor(0.95, 0.82, 0.6), 0.4), 0.35, 0.5, 0.2, 5, 0.5);
                return new CloudLook(seed, CloudKind.Haze, 0.85 + 0.1 * r1, alt * 2, hazeColor, 0.9, 0.3, 0.2, 3,
                    shadeDepth: 0.22, upper: upper);
            }
            if (p < 10)
                return new CloudLook(seed, CloudKind.Wisps, 0.06 + 0.1 * r1, alt, white, 0.55, 0.2, 0.8, 2);
            if (wet && t >= 240 && t <= 340)
                return new CloudLook(seed, CloudKind.Wet, 0.42 + 0.22 * r1, alt, white, 0.92, 0.5 + 0.3 * r2, 0.3, 1.6 + 0.8 * r3);
            return new CloudLook(seed, CloudKind.Scattered, 0.2 + 0.25 * r1, alt, SurfaceColor.Lerp(white, sky, 0.25), 0.8, 0.35, 0.3, 1.5 + r3);
        }

        /// <summary>
        /// The cover map: one byte per texel (0 clear, 255 full cover), <paramref name="width"/> × width/2 in the same
        /// equirectangular layout as <see cref="SurfaceTextures.Build"/> (column 0 at +z, latitude −90° in row 0), with a
        /// full mip chain, level 0 first, ready for an R8 texture.
        /// </summary>
        public static byte[] Build(CloudLook look, int width)
        {
            if (look == null) throw new ArgumentNullException(nameof(look));
            if (width < 8 || width % 8 != 0) throw new ArgumentOutOfRangeException(nameof(width), "Width must be a multiple of 8.");
            int w = width, h = width / 2;
            var shape = new GradientNoise3(AddressHash.Combine(look.Seed, 1));
            var warp = new GradientNoise3(AddressHash.Combine(look.Seed, 2));
            double[] raw = Buffers.Doubles(w * h); // scratch (Buffers): every texel written below
            Parallel.For(0, h, j =>
            {
                double lat = ((j + 0.5) / h - 0.5) * DetMath.Pi;
                double sy = DetMath.Sin(lat), cy = DetMath.Cos(lat);
                for (int i = 0; i < w; i++)
                {
                    double theta = (i + 0.5) / w * DetMath.TwoPi;
                    raw[j * w + i] = Value(look, shape, warp, cy * DetMath.Sin(theta), sy, cy * DetMath.Cos(theta), lat);
                }
            });
            // The threshold that leaves Coverage of the area clouded (rows weighted by cos latitude).
            double threshold = AreaQuantile(raw, w, h, 1 - look.Coverage);
            double softness = look.Softness;
            byte[] level0 = Buffers.Bytes(w * h);
            for (int k = 0; k < raw.Length; k++)
            {
                double a = (raw[k] - threshold) / softness + 0.5;
                if (a < 0) a = 0;
                else if (a > 1) a = 1;
                a = a * a * (3 - 2 * a);
                level0[k] = (byte)(a * 255 + 0.5);
            }
            byte[] map = SurfaceTextures.WithMips(level0, w, h);
            Buffers.Return(level0);
            Buffers.Return(raw);
            return map;
        }

        /// <summary>
        /// The brightness map of a full-cover deck (<see cref="FullCover"/>): one byte per texel, 0 the darkest belts and
        /// swirls, 255 the brightest, smooth (no threshold, no gaps), in the layout and with the mip chain of
        /// <see cref="Build"/>. A renderer darkens the deck by up to <see cref="ShadeDepth"/> where the map is low.
        /// </summary>
        public static byte[] BuildShade(CloudLook look, int width)
        {
            if (look == null) throw new ArgumentNullException(nameof(look));
            if (width < 8 || width % 8 != 0) throw new ArgumentOutOfRangeException(nameof(width), "Width must be a multiple of 8.");
            int w = width, h = width / 2;
            var shape = new GradientNoise3(AddressHash.Combine(look.Seed, 4));
            var warp = new GradientNoise3(AddressHash.Combine(look.Seed, 5));
            double[] raw = Buffers.Doubles(w * h); // scratch (Buffers): every texel written below
            Parallel.For(0, h, j =>
            {
                double lat = ((j + 0.5) / h - 0.5) * DetMath.Pi;
                double sy = DetMath.Sin(lat), cy = DetMath.Cos(lat);
                for (int i = 0; i < w; i++)
                {
                    double theta = (i + 0.5) / w * DetMath.TwoPi;
                    double x = cy * DetMath.Sin(theta), y = sy, z = cy * DetMath.Cos(theta);
                    // Broad belts (several, of uneven strength), bent by large swirls, plus finer turbulence.
                    double wx = warp.Fbm(x * 1.2, y * 1.2 * 3, z * 1.2, 3, 2, 0.5);
                    double belts = DetMath.Sin(lat * 9 + 1.6 * wx) * 0.5 + DetMath.Sin(lat * 23 + 2.3 * wx) * 0.25;
                    double fine = shape.Fbm((x + 0.3 * wx) * 4, y * 4 * look.Streak, z * 4, 5, 2.1, 0.55);
                    raw[j * w + i] = belts * look.Banding + fine;
                }
            });
            // Spread to the full byte range between the 2nd and 98th area percentiles.
            double lo = AreaQuantile(raw, w, h, 0.02), hi = AreaQuantile(raw, w, h, 0.98);
            double span = hi > lo ? hi - lo : 1;
            byte[] level0 = Buffers.Bytes(w * h);
            for (int k = 0; k < raw.Length; k++)
            {
                double a = (raw[k] - lo) / span;
                if (a < 0) a = 0;
                else if (a > 1) a = 1;
                level0[k] = (byte)(a * 255 + 0.5);
            }
            byte[] map = SurfaceTextures.WithMips(level0, w, h);
            Buffers.Return(level0);
            Buffers.Return(raw);
            return map;
        }

        /// <summary>
        /// The cloud-type map for EVE's volumetric layer (looks phase C3): one byte per texel, 0 = the first cloud type,
        /// 255 = the last, in between a blend; a broad, smooth noise so neighbouring regions grow different clouds. Same
        /// layout and mip chain as <see cref="Build"/>.
        /// </summary>
        public static byte[] BuildTypes(CloudLook look, int width)
        {
            if (look == null) throw new ArgumentNullException(nameof(look));
            if (width < 8 || width % 8 != 0) throw new ArgumentOutOfRangeException(nameof(width), "Width must be a multiple of 8.");
            int w = width, h = width / 2;
            var noise = new GradientNoise3(AddressHash.Combine(look.Seed, 3));
            byte[] level0 = Buffers.Bytes(w * h); // scratch (Buffers): every texel written below
            Parallel.For(0, h, j =>
            {
                double lat = ((j + 0.5) / h - 0.5) * DetMath.Pi;
                double sy = DetMath.Sin(lat), cy = DetMath.Cos(lat);
                for (int i = 0; i < w; i++)
                {
                    double theta = (i + 0.5) / w * DetMath.TwoPi;
                    double v = 0.5 + 0.9 * noise.Fbm(cy * DetMath.Sin(theta) * 1.4, sy * 1.4, cy * DetMath.Cos(theta) * 1.4, 3, 2, 0.5);
                    if (v < 0) v = 0;
                    else if (v > 1) v = 1;
                    level0[j * w + i] = (byte)(v * 255 + 0.5);
                }
            });
            byte[] types = SurfaceTextures.WithMips(level0, w, h);
            Buffers.Return(level0);
            return types;
        }

        /// <summary>Cloud "density" before the threshold: swirled noise stretched east–west, plus latitude belts and polar cover.</summary>
        private static double Value(CloudLook look, GradientNoise3 shape, GradientNoise3 warp, double x, double y, double z, double lat)
        {
            const double f = 3.2;
            double s = look.Streak;
            // Domain warp: the shapes are pushed around by a second, broader noise (swirls).
            double wx = warp.Fbm(x * 1.6, y * 1.6 * s, z * 1.6, 3, 2, 0.5);
            double wz = warp.Fbm(x * 1.6 + 7.1, y * 1.6 * s + 2.3, z * 1.6 - 4.4, 3, 2, 0.5);
            double v = shape.Fbm((x + 0.45 * wx) * f, y * f * s, (z + 0.45 * wz) * f, 6, 2.1, 0.55);
            // Belts: wet near the equator and around ±55°, dry near ±28° (one cosine of 6.3 × latitude).
            v += 0.35 * look.Banding * DetMath.Cos(6.3 * lat);
            double pole = (lat < 0 ? -lat : lat) / (DetMath.Pi / 2);
            v += look.Polar * 0.6 * pole * pole * pole;
            return v;
        }

        private static double AreaQuantile(double[] values, int w, int h, double q)
        {
            if (q <= 0) return double.NegativeInfinity;
            if (q >= 1) return double.PositiveInfinity;
            // Sample every 4th texel; weight by row area.
            int n = 0;
            for (int j = 0; j < h; j += 2) n += (w + 3) / 4;
            // Scratch (Buffers): exactly n long, every element written below, so the sort sees only this call's values.
            double[] v = Buffers.Doubles(n);
            double[] wt = Buffers.Doubles(n);
            int k = 0;
            for (int j = 0; j < h; j += 2)
            {
                double cos = DetMath.Cos(((j + 0.5) / h - 0.5) * DetMath.Pi);
                for (int i = 0; i < w; i += 4)
                {
                    v[k] = values[j * w + i];
                    wt[k] = cos;
                    k++;
                }
            }
            Array.Sort(v, wt);
            double total = 0;
            foreach (double x in wt) total += x;
            double acc = 0, target = q * total, found = v[n - 1];
            for (int i = 0; i < n; i++)
            {
                acc += wt[i];
                if (acc >= target)
                {
                    found = v[i];
                    break;
                }
            }
            Buffers.Return(v);
            Buffers.Return(wt);
            return found;
        }
    }
}
