using System;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.Surface
{
    /// <summary>
    /// How a planet's rings look in KSP (docs/p5-plan.md step 7): a flat annulus in the planet's equatorial plane (KSP
    /// bodies have no axial tilt, so the moons orbit there too), its edges in KSP metres from the planet's centre, a tint,
    /// a peak opacity and how strongly it glows when lit from behind. The radial profile (bands, gaps, ringlets) follows
    /// from <see cref="Seed"/> through <see cref="Profile"/>; it is cosmetic and stays out of the golden check.
    /// The edges are mapped data (<see cref="Ksp.KspMapper.Version"/> 3); the rest is stored with the body.
    /// </summary>
    public sealed class RingLook
    {
        /// <summary>Texels across the ring in <see cref="Profile"/>.</summary>
        public const int ProfileSamples = 512;

        /// <summary>Below this equilibrium temperature a planet's rings are water ice (bright); above, dust and rock.</summary>
        public const double IceBelowK = 150;

        public RingLook(double innerRadiusM, double outerRadiusM, SurfaceColor color, double opacity, double forwardScatter, RingStyle style, ulong seed)
        {
            InnerRadiusM = innerRadiusM;
            OuterRadiusM = outerRadiusM;
            Color = color;
            Opacity = opacity;
            ForwardScatter = forwardScatter;
            Style = style;
            Seed = seed;
        }

        /// <summary>Inner edge, metres from the planet's centre (KSP scale).</summary>
        public double InnerRadiusM { get; }
        /// <summary>Outer edge, metres from the planet's centre (KSP scale).</summary>
        public double OuterRadiusM { get; }
        /// <summary>Tint of the ring material in sunlight (linear 0–1).</summary>
        public SurfaceColor Color { get; }
        /// <summary>Opacity of the densest band seen face-on, 0–1.</summary>
        public double Opacity { get; }
        /// <summary>0–1: how much brighter the ring gets seen against the sun (dust scatters forward, ice much less).</summary>
        public double ForwardScatter { get; }
        public RingStyle Style { get; }
        /// <summary>Root of the radial profile.</summary>
        public ulong Seed { get; }

        /// <summary>
        /// The look of <paramref name="rings"/> around <paramref name="planet"/>, with edges already mapped to KSP metres.
        /// Taste: cold giants' rings are bright water ice in broad bands with gaps (Saturn); ice giants' are a few narrow,
        /// darker ringlets (Uranus); warm planets' are dusty, faint and reddish, and glow when backlit.
        /// </summary>
        public static RingLook Create(RingData rings, BodyData planet, double innerRadiusM, double outerRadiusM)
        {
            if (rings == null) throw new ArgumentNullException(nameof(rings));
            if (planet == null) throw new ArgumentNullException(nameof(planet));
            var d = new Draw(rings.ColorSeed);
            // Fixed draw order: append only.
            double hue = d.Range(-1, 1);
            double shade = d.Range(-1, 1);
            double opacity = d.Uniform();
            ulong profileSeed = AddressHash.Combine(rings.ColorSeed, 0x52494E47UL); // "RING"

            bool icy = planet.EquilibriumTempK < IceBelowK;
            RingStyle style = !icy ? RingStyle.Dusty : planet.Kind == BodyKind.IceGiant ? RingStyle.Ringlets : RingStyle.Bands;
            SurfaceColor c;
            double alpha, forward;
            switch (style)
            {
                case RingStyle.Bands:
                    c = new SurfaceColor(0.93 + 0.04 * hue, 0.89, 0.82 - 0.06 * hue).Scaled(1 + 0.06 * shade);
                    alpha = 0.65 + 0.3 * opacity;
                    forward = 0.1; // ice reflects; seen against the star a dense icy ring goes dark
                    break;
                case RingStyle.Ringlets:
                    c = new SurfaceColor(0.62 + 0.05 * hue, 0.64, 0.66 - 0.05 * hue).Scaled(1 + 0.1 * shade);
                    alpha = 0.55 + 0.35 * opacity;
                    forward = 0.2;
                    break;
                default:
                    c = new SurfaceColor(0.66 + 0.06 * hue, 0.52, 0.40 - 0.05 * hue).Scaled(1 + 0.1 * shade);
                    alpha = 0.22 + 0.3 * opacity;
                    forward = 0.85;
                    break;
            }
            return new RingLook(innerRadiusM, outerRadiusM, c, alpha, forward, style, profileSeed);
        }

        /// <summary>
        /// The radial profile, inner edge to outer, as RGBA bytes (<see cref="ProfileSamples"/> texels): colour in RGB, the
        /// face-on opacity in A (the peak is <see cref="Opacity"/>). Soft edges; deterministic for a seed.
        /// </summary>
        public byte[] Profile()
        {
            int n = ProfileSamples;
            var density = new double[n];
            var tone = new double[n];
            var d = new Draw(Seed);
            switch (Style)
            {
                case RingStyle.Ringlets: Ringlets(ref d, density, tone); break;
                default: Bands(ref d, density, tone, Style == RingStyle.Dusty); break;
            }

            // Fine structure everywhere: a few octaves of value noise thin the bands into ringlets.
            ulong noise = AddressHash.Combine(Seed, 0x4E4F495345UL); // "NOISE"
            double fineAmp = Style == RingStyle.Dusty ? 0.25 : 0.35;
            var bytes = new byte[n * 4];
            for (int i = 0; i < n; i++)
            {
                double t = (i + 0.5) / n;
                double fine = 0.55 * ValueNoise(noise, t * 140) + 0.3 * ValueNoise(noise + 1, t * 420) + 0.15 * ValueNoise(noise + 2, t * 1100);
                double a = density[i] * (1 - fineAmp + fineAmp * fine);
                double edge = SmoothStep(0, 0.02, t) * SmoothStep(1, 0.985, t);
                a = DetMath.Clamp(a * edge * Opacity, 0, 1);
                double k = DetMath.Clamp(tone[i] * (0.94 + 0.12 * fine), 0, 1.5);
                bytes[4 * i + 0] = Byte(Color.R * k);
                bytes[4 * i + 1] = Byte(Color.G * k);
                bytes[4 * i + 2] = Byte(Color.B * k);
                bytes[4 * i + 3] = Byte(a);
            }
            return bytes;
        }

        // Broad bands of differing density with gaps between some of them (Saturn's C, B, A rings and the Cassini division).
        private static void Bands(ref Draw d, double[] density, double[] tone, bool dusty)
        {
            int n = density.Length;
            int bands = 2 + (int)(d.Uniform() * 4); // 2–5
            var edges = new double[bands + 1];
            edges[0] = 0;
            edges[bands] = 1;
            for (int i = 1; i < bands; i++) edges[i] = d.Range(0.08, 0.92);
            Array.Sort(edges);
            var level = new double[bands];
            var shade = new double[bands];
            // The widest band is the densest (Saturn's B ring), so the ring never reads as faint with one bright sliver.
            int dense = 0;
            for (int i = 1; i < bands; i++) if (edges[i + 1] - edges[i] > edges[dense + 1] - edges[dense]) dense = i;
            for (int i = 0; i < bands; i++)
            {
                level[i] = i == dense ? 1 : dusty ? d.Range(0.25, 0.8) : d.Range(0.15, 0.85);
                shade[i] = d.Range(0.85, 1.1) * (0.85 + 0.15 * level[i]);
            }
            // Gaps sit on band boundaries, narrow and nearly empty.
            var gap = new double[bands + 1];
            for (int i = 1; i < bands; i++) gap[i] = d.Chance(0.6) ? d.Range(0.006, 0.035) : 0;
            for (int s = 0; s < n; s++)
            {
                double t = (s + 0.5) / n;
                int b = 0;
                while (b < bands - 1 && t >= edges[b + 1]) b++;
                // Blend into the neighbouring band over a short distance, so boundaries are not hard steps.
                double lv = level[b], sh = shade[b];
                double toNext = edges[b + 1] - t, fromPrev = t - edges[b];
                const double blend = 0.012;
                if (b < bands - 1 && toNext < blend) { double w = 0.5 * (1 - toNext / blend); lv += (level[b + 1] - lv) * w; sh += (shade[b + 1] - sh) * w; }
                if (b > 0 && fromPrev < blend) { double w = 0.5 * (1 - fromPrev / blend); lv += (level[b - 1] - lv) * w; sh += (shade[b - 1] - sh) * w; }
                for (int g = 1; g < bands; g++)
                    if (gap[g] > 0)
                    {
                        double dist = Math.Abs(t - edges[g]);
                        lv *= 0.04 + 0.96 * SmoothStep(0.5 * gap[g], 0.5 * gap[g] + 0.004, dist);
                    }
                density[s] = lv;
                tone[s] = sh;
            }
        }

        // A handful of narrow rings over a near-empty disc (Uranus).
        private static void Ringlets(ref Draw d, double[] density, double[] tone)
        {
            int n = density.Length;
            int count = 4 + (int)(d.Uniform() * 6); // 4–9
            var centre = new double[count];
            var width = new double[count];
            var level = new double[count];
            for (int i = 0; i < count; i++)
            {
                centre[i] = i == count - 1 ? d.Range(0.85, 0.95) : d.Range(0.05, 0.95); // one bright ring near the outer edge
                width[i] = i == count - 1 ? d.Range(0.03, 0.06) : d.Range(0.004, 0.025);
                level[i] = i == count - 1 ? 1 : d.Range(0.4, 0.9);
            }
            for (int s = 0; s < n; s++)
            {
                double t = (s + 0.5) / n;
                double a = 0.04;
                for (int i = 0; i < count; i++)
                {
                    double x = Math.Abs(t - centre[i]) / width[i];
                    if (x < 1) a = Math.Max(a, level[i] * (1 - x * x));
                }
                density[s] = a;
                tone[s] = 0.9 + 0.15 * a;
            }
        }

        /// <summary>Smooth value noise in 0–1 along one axis (hash per lattice point, smoothstep between).</summary>
        private static double ValueNoise(ulong seed, double x)
        {
            double f = DetMath.Floor(x);
            long i = (long)f;
            double u = x - f;
            u = u * u * (3 - 2 * u);
            double a = Unit(AddressHash.Combine(seed, i)), b = Unit(AddressHash.Combine(seed, i + 1));
            return a + (b - a) * u;
        }

        private static double Unit(ulong h) => (SplitMix64.Mix(h) >> 11) * (1.0 / (1UL << 53));

        private static double SmoothStep(double e0, double e1, double x)
        {
            double t = DetMath.Clamp((x - e0) / (e1 - e0), 0, 1);
            return t * t * (3 - 2 * t);
        }

        private static byte Byte(double v) => (byte)DetMath.Clamp(Math.Round(v * 255), 0, 255);
    }

    /// <summary>The kind of radial structure a ring has.</summary>
    public enum RingStyle
    {
        /// <summary>Broad icy bands with gaps (Saturn).</summary>
        Bands,
        /// <summary>A few narrow, darker rings (Uranus).</summary>
        Ringlets,
        /// <summary>Faint dusty bands that glow when backlit (warm planets).</summary>
        Dusty,
    }
}
