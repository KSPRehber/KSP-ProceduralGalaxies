using System;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Ksp;

namespace ProceduralGalaxies.Core.Surface
{
    /// <summary>
    /// A neutral description of a body's scattering sky for Scatterer (looks phase C, research 22 §2.2 and §8): Rayleigh
    /// and Mie coefficients per km, their scale heights, Mie anisotropy, ground reflectance and exposure. Derived from
    /// the stored KSP atmosphere and sky colour, so nothing new is saved; cosmetic, versioned here and not in the golden
    /// file. Values marked taste are looks.
    /// </summary>
    public sealed class ScatterSky
    {
        /// <summary>Bump when the sky of an existing body changes (it also changes Scatterer's cached tables).</summary>
        public const int Version = 1;

        /// <summary>Scatterer's atmosphere top as a share of KSP's atmosphere depth (stock Kerbin: about 53 of 70 km).</summary>
        public const double TopShare = 0.76;

        private ScatterSky(double hr, double hm, double[] betaR, double[] betaM, double mieG, double reflectance, double exposure)
        {
            RayleighHeightKm = hr;
            MieHeightKm = hm;
            RayleighPerKm = betaR;
            MiePerKm = betaM;
            MieG = mieG;
            GroundReflectance = reflectance;
            Exposure = exposure;
        }

        public double RayleighHeightKm { get; }
        public double MieHeightKm { get; }
        /// <summary>Rayleigh scattering per km, R, G, B: the hue of the sky.</summary>
        public double[] RayleighPerKm { get; }
        /// <summary>Mie (haze) scattering per km, R, G, B.</summary>
        public double[] MiePerKm { get; }
        public double MieG { get; }
        public double GroundReflectance { get; }
        public double Exposure { get; }

        /// <summary>The atmosphere top Scatterer will compute from these values, km (its <c>CalculateRt</c> rule).</summary>
        public double TopKm => Math.Max(RayleighHeightKm * DetMath.Log(Norm(RayleighPerKm) / 1e-7), MieHeightKm * DetMath.Log(Norm(MiePerKm) / 1e-7));

        /// <summary>The sky of <paramref name="spec"/>, or null without air or without a stored sky colour.</summary>
        public static ScatterSky? For(KspBodySpec spec)
        {
            if (spec == null) throw new ArgumentNullException(nameof(spec));
            KspAtmosphereSpec? atm = spec.Atmosphere;
            AtmosphereLook? look = spec.Appearance?.Atmosphere;
            if (atm == null || look == null || atm.DepthM <= 0 || atm.PressureSeaLevelKPa <= 0) return null;
            double top = TopShare * atm.DepthM / 1000;

            // Rayleigh: the sky colour is what the air scatters, so the coefficients follow it. Thicker air scatters more (taste).
            double magnitude = 0.03 * DetMath.Clamp(DetMath.Pow(atm.PressureSeaLevelKPa / 101.325, 0.4), 0.4, 2.5);
            SurfaceColor sky = look.SkyColor;
            double n = DetMath.Sqrt(sky.R * sky.R + sky.G * sky.G + sky.B * sky.B);
            if (!(n > 1e-6)) return null;
            var betaR = new[] { magnitude * sky.R / n, magnitude * sky.G / n, magnitude * sky.B / n };
            for (int i = 0; i < 3; i++) betaR[i] = Math.Max(betaR[i], 0.02 * magnitude); // no channel fully black
            double hr = top / DetMath.Log(Norm(betaR) / 1e-7);

            // Mie: grey haze; dusty, hazy and overcast skies get more and a stronger forward peak (taste).
            CloudKind? clouds = CloudLook.For(spec)?.Kind;
            bool hazy = clouds == CloudKind.Haze || clouds == CloudKind.Deck || clouds == CloudKind.Wisps;
            double mie = hazy ? 0.012 : 0.004;
            var betaM = new[] { mie / DetMath.Sqrt(3), mie / DetMath.Sqrt(3), mie / DetMath.Sqrt(3) };
            double hm = Math.Min(0.6 * hr, top / DetMath.Log(mie / 1e-7));
            return new ScatterSky(hr, hm, betaR, betaM, hazy ? 0.76 : 0.7, spec.BodyKind == Systems.BodyKind.Ocean ? 0.1 : 0.15, 0.25);
        }

        private static double Norm(double[] v) => DetMath.Sqrt(v[0] * v[0] + v[1] * v[1] + v[2] * v[2]);
    }
}
