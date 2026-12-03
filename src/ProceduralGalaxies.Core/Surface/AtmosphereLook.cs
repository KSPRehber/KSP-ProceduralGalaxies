using System;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.Surface
{
    /// <summary>
    /// How a body's atmosphere looks: its sky colour and the values KSP's atmosphere glow (<c>AtmosphereFromGround</c>)
    /// takes (research 16 §5). Stored with the body. Cosmetic, versioned with <see cref="SurfaceGenerator.Version"/>.
    /// </summary>
    public sealed class AtmosphereLook
    {
        public AtmosphereLook(SurfaceColor skyColor, double waveLengthR, double waveLengthG, double waveLengthB, double scaleToApply)
        {
            SkyColor = skyColor;
            WaveLengthR = waveLengthR;
            WaveLengthG = waveLengthG;
            WaveLengthB = waveLengthB;
            ScaleToApply = scaleToApply;
        }

        /// <summary>Daytime sky colour, brightest channel 1. Also the scaled-space rim colour.</summary>
        public SurfaceColor SkyColor { get; }
        /// <summary>AFG <c>waveLength</c> per channel: 0.475 · (1 / colour)^¼, so scattering ∝ 1/λ⁴ gives the sky colour.</summary>
        public double WaveLengthR { get; }
        public double WaveLengthG { get; }
        public double WaveLengthB { get; }
        /// <summary>AFG <c>scaleToApply</c>: outer shell radius / body radius.</summary>
        public double ScaleToApply { get; }

        private const ulong LookStream = 7;

        /// <summary>
        /// The look of <paramref name="body"/>'s atmosphere, or null without one. Colour rules (taste): oxygen skies are
        /// blue; thick CO₂ yellow-orange, thin CO₂ butterscotch; cold hazy skies orange; hydrogen skies blue; giants take
        /// the bright-zone colour of their own bands (<see cref="GiantLook.SkyColor"/>). Each body shifts its hue a little
        /// (stream 7 on its hash).
        /// </summary>
        public static AtmosphereLook? For(BodyData body, KspBodySpec ksp)
        {
            if (body == null) throw new ArgumentNullException(nameof(body));
            if (ksp == null) throw new ArgumentNullException(nameof(ksp));
            AtmosphereData? a = body.Atmosphere;
            if (a == null || ksp.Atmosphere == null) return null;

            var d = new Draw(AddressHash.Combine(SystemGenerator.BodyHash(body.Id), LookStream));
            double hue = d.Range(-1, 1); // fixed draw order: append only

            SurfaceColor c;
            switch (body.Kind)
            {
                case BodyKind.IceGiant:
                case BodyKind.MiniNeptune:
                case BodyKind.HotJupiter:
                case BodyKind.GasGiant:
                    // The rim matches the bands (looks phase B1): the giant's class and colour family pick both.
                    c = GiantLook.SkyColor(body.Id, body.Kind, ksp.Atmosphere.TemperatureSeaLevelK);
                    break;
                default:
                    if (a.HasOxygen) c = new SurfaceColor(0.29, 0.48, 1.0);                       // Kerbin's default
                    else if (a.MolarMassKgPerMol < 0.01) c = new SurfaceColor(0.36, 0.60, 1.0);  // hydrogen
                    else if (a.SurfaceTemperatureK < 130 && a.SurfacePressureKPa > 20) c = new SurfaceColor(1.0, 0.60, 0.25); // haze
                    else if (a.MolarMassKgPerMol >= 0.04)
                        c = a.SurfacePressureKPa > 300 ? new SurfaceColor(1.0, 0.80, 0.45)
                          : a.SurfacePressureKPa < 20 ? new SurfaceColor(1.0, 0.62, 0.42)        // Duna-like
                          : new SurfaceColor(1.0, 0.74, 0.55);
                    else c = new SurfaceColor(0.45, 0.62, 1.0);                                  // nitrogen
                    break;
            }
            c = Normalise(new SurfaceColor(c.R * (1 + 0.08 * hue), c.G, c.B * (1 - 0.08 * hue)));

            bool giant = !body.HasSolidSurface;
            double scale = DetMath.Clamp(1 + 0.21 * ksp.Atmosphere.DepthM / ksp.RadiusM, giant ? 1.02 : 1.005, 1.05);
            return new AtmosphereLook(c, WaveLength(c.R), WaveLength(c.G), WaveLength(c.B), scale);
        }

        /// <summary>0.475 · (1/C)^¼; C at least 0.05, so no channel ever reaches the AFG's "unset" value of 0.</summary>
        internal static double WaveLength(double channel) => 0.475 * DetMath.Pow(1 / Math.Max(channel, 0.05), 0.25);

        private static SurfaceColor Normalise(SurfaceColor c)
        {
            double m = Math.Max(c.R, Math.Max(c.G, c.B));
            return m > 0 ? new SurfaceColor(c.R / m, c.G / m, c.B / m) : new SurfaceColor(1, 1, 1);
        }
    }

    /// <summary>
    /// A body's generated looks: its surface (solid bodies), its sky (bodies with an atmosphere) and its rings (some
    /// giants).
    /// </summary>
    public sealed class BodyAppearance
    {
        public BodyAppearance(SurfaceSpec? surface, AtmosphereLook? atmosphere, RingLook? ring = null)
        {
            Surface = surface;
            Atmosphere = atmosphere;
            Ring = ring;
        }

        public SurfaceSpec? Surface { get; }
        public AtmosphereLook? Atmosphere { get; }
        public RingLook? Ring { get; }
    }
}
