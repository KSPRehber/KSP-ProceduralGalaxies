using System;
using ProceduralGalaxies.Core.Astro;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.Surface.State
{
    /// <summary>
    /// PS-18 to PS-21 (research 30 §3.2): locks and the effective obliquity, seasons, circulation, climate parameters and
    /// winds, plus cold-trap ice (SF-98). Physics uses real values: real rotation (not KSP's 0.25 ×), real radius. The
    /// effective obliquity is internal: KSP keeps the stored tilt (§3.4).
    /// </summary>
    internal static class Climate
    {
        /// <summary>Chance a star-locked planet sits in Cassini state 2 and keeps its tilt (research: rare; taste).</summary>
        public const double CassiniState2Chance = 0.05;
        /// <summary>Jet speed scale U for the Rhines-scale jet count, m/s (research: 50).</summary>
        public const double JetSpeedMs = 50;
        /// <summary>Cold-trap ice needs an obliquity to the star below this, radians (research: 2°).</summary>
        public static readonly double ColdTrapMaxObliquityRad = 2 * DetMath.Pi / 180;
        /// <summary>Air at or above this is thick enough to superrotate on a slow rotator, kPa (taste).</summary>
        public const double SuperrotationMinKPa = 50;
        /// <summary>
        /// The cold pole under Kerbin-like air (k = 1): this far under the mean, plus <see cref="WinterPoleK"/> × |sin ε| in
        /// winter, K. Taste after KSP's own curves (<c>TemperatureOffsets</c>: about 22 K × k from equator to pole and
        /// 30 K × k × sin tilt of seasons). Mars (k at its clamp of 3, 25° tilt) gets a 127 K winter pole, under CO2's 148 K
        /// frost point at 0.64 kPa; 3 MPa of CO2 (k 0.35) keeps its pole within 10 K of the mean.
        /// </summary>
        public const double PoleBelowMeanK = 15, WinterPoleK = 30;

        public static void Compute(BodyInputs i, PlanetState s)
        {
            BodyData b = i.Body;
            StateRolls r = i.Rolls;
            bool moon = i.Parent != null;

            // PS-18: two kinds of lock. Star-locked planets: obliquity ≈ 0 to the star (Cassini state 1), rarely state 2.
            // Parent-locked moons: the parent's tilt plus the moon's inclination. Unlocked bodies: the stored tilt.
            double obliquity;
            if (!moon && b.TidallyLocked)
            {
                s.Lock = LockKind.Star;
                s.CassiniState2 = r.CassiniState < CassiniState2Chance;
                obliquity = s.CassiniState2 ? b.AxialTiltRad : 0;
            }
            else if (moon && b.TidallyLocked)
            {
                s.Lock = LockKind.Parent;
                obliquity = i.Parent!.AxialTiltRad + b.Orbit.InclinationRad;
            }
            else
            {
                s.Lock = LockKind.None;
                obliquity = b.AxialTiltRad;
            }
            s.EffectiveObliquityRad = obliquity;
            double sinObl = Math.Abs(DetMath.Sin(obliquity));
            BodyData carrier = i.Parent ?? b;
            double e = carrier.Orbit.Eccentricity;
            double hostMassKg = i.Facts.HostMassKg;
            double aStar = carrier.Orbit.SemiMajorAxisM;
            s.YearS = DetMath.TwoPi * DetMath.Sqrt(aStar * aStar * aStar / (Units.G * Math.Max(hostMassKg + carrier.MassKg, 1)));
            double damping = (b.Kind == BodyKind.Ocean ? 0.5 : 1) / (1 + s.PressureKPa / 1000);
            s.SeasonAmplitude = s.Lock == LockKind.Star && !s.CassiniState2 ? DetMath.Clamp(2 * e * damping, 0, 1)
                : DetMath.Clamp((sinObl + 2 * e) * damping, 0, 1);

            // Cold-trap ice (SF-98): an airless body that loses surface water ice, with almost no obliquity to the star; never
            // in a carbon-rich system (F26: no water deposits).
            s.ColdTrapIce = !s.HasAir && s.Water != WaterInventory.Dry && (s.Theme & SystemTheme.CarbonRich) == 0 &&
                            s.PhaseOf(Volatile.H2O) != Phase.Ice &&
                            sinObl < DetMath.Sin(ColdTrapMaxObliquityRad) && s.EquilibriumTempK < 400 && b.HasSolidSurface;

            // PS-20: annual-mean insolation at the equator and the pole over the global mean (Ward 1974), for the effective
            // obliquity; for star-locked planets the substellar frame replaces it (equator stays 4/π at zero obliquity).
            s.PolarInsolationRatio = 4 * sinObl / DetMath.Pi;
            s.EquatorInsolationRatio = EquatorRatio(sinObl);

            if (!s.HasAir)
            {
                s.ColdPoleK = s.EquilibriumTempK * DetMath.Sqrt(DetMath.Sqrt(Math.Max(s.PolarInsolationRatio, 0)));
                s.Winds = s.EffectiveVolatilePressurePa >= Volatiles.EffectiveAirThresholdPa ? WindPattern.One : WindPattern.None;
                s.WindBands = s.Winds == WindPattern.None ? 0 : 1;
                return;
            }

            // PS-19: Held-Hou Hadley edge φ_H = √(5 g H Δθ / (3 Ω² a² θ₀)) with H = 2 R T / (μ g) and Δθ/θ₀ = 1/3
            // (Earth ≈ 37°); jets from equator to pole N ≈ ½ √(a Ω / U) (Earth ≈ 1.5, Jupiter ≈ 8).
            double omega = DetMath.TwoPi / Math.Max(b.RotationPeriodS, 1);
            double aw = b.RadiusM * omega;
            double phi2 = 10 * Units.GasConstant * s.SurfaceTemperatureK / (9 * Math.Max(s.MolarMass, 0.002) * aw * aw);
            double phi = phi2 >= 1 ? DetMath.Pi / 2 : Math.Min(DetMath.Pi / 2, DetMath.Sqrt(phi2));
            s.HadleyEdgeDeg = phi * 180 / DetMath.Pi;
            s.JetNumber = 0.5 * DetMath.Sqrt(aw / JetSpeedMs);
            s.Superrotating = s.HadleyEdgeDeg >= 60 && s.PressureKPa >= SuperrotationMinKPa;
            s.DayNightZones = s.Lock == LockKind.Star;

            // PS-20: equator-pole contrast as KSP's temperature curves use it; dry adiabatic lapse rate g / c_p.
            s.EquatorPoleContrast = DetMath.Clamp(DetMath.Pow(101.325 / Math.Max(s.PressureKPa, 0.1), 0.3), 0.3, 3);
            s.ColdPoleK = Math.Max(0.5 * s.SurfaceTemperatureK,
                s.SurfaceTemperatureK - s.EquatorPoleContrast * (PoleBelowMeanK + WinterPoleK * sinObl));
            double gamma = b.Atmosphere!.AdiabaticIndex;
            double cp = gamma / (gamma - 1) * Units.GasConstant / s.MolarMass;
            s.LapseRateKPerKm = s.GravityMs2 / cp * 1000;

            // PS-21: one prevailing flow (day-to-night on star-locked bodies, a single cell on slow rotators), trades and
            // westerlies, or many bands.
            if (s.Lock == LockKind.Star || s.HadleyEdgeDeg >= 60 || s.JetNumber < 1.25) s.Winds = WindPattern.One;
            else if (s.JetNumber <= 3) s.Winds = WindPattern.Two;
            else s.Winds = WindPattern.Many;
            s.WindBands = s.Winds == WindPattern.One ? 1 : Math.Max(2, (int)DetMath.Floor(2 * s.JetNumber + 0.5));
        }

        /// <summary>
        /// Annual-mean insolation at the equator over the global mean for obliquity ε with sin ε = <paramref name="sinObl"/>:
        /// (4/π)(2/π) E(sin ε), with E the complete elliptic integral of the second kind (Simpson's rule, 64 steps).
        /// </summary>
        public static double EquatorRatio(double sinObl)
        {
            const int n = 64;
            double k2 = sinObl * sinObl, h = DetMath.Pi / 2 / n, sum = 0;
            for (int j = 0; j <= n; j++)
            {
                double x = DetMath.Sin(j * h);
                double f = DetMath.Sqrt(Math.Max(0, 1 - k2 * x * x));
                sum += (j == 0 || j == n ? 1 : j % 2 == 1 ? 4 : 2) * f;
            }
            double e = sum * h / 3;
            return 4 / DetMath.Pi * (2 / DetMath.Pi) * e;
        }
    }
}
