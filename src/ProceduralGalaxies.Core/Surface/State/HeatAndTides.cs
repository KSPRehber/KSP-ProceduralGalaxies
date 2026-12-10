using System;
using ProceduralGalaxies.Core.Astro;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.Surface.State
{
    /// <summary>
    /// PS-05 to PS-08 and SF-168 (research 30 §3.3): radiogenic and secular heat, tidal heat with damped eccentricity,
    /// resonances, the activity index, and the tides a big moon raises on its planet.
    /// </summary>
    internal static class HeatAndTides
    {
        /// <summary>Earth's present radiogenic share of its 0.087 W/m² flow, W/m² (about half, [GK]).</summary>
        public const double EarthRadiogenicWm2 = 0.0435;
        /// <summary>Earth's present secular-cooling share, W/m².</summary>
        public const double EarthSecularWm2 = 0.040;
        /// <summary>Earth's age, Gyr: the radiogenic and secular references are today's Earth.</summary>
        public const double EarthAgeGyr = 4.5;

        /// <summary>Rigidity of rock and of ice, Pa.</summary>
        public const double RockRigidityPa = 6.5e10;
        public const double IceRigidityPa = 3.5e9;
        /// <summary>Q of cold and of warm rock (research 30 §3.3: cold about 100, warm about 30).</summary>
        public const double ColdQ = 100;
        public const double WarmQ = 30;
        /// <summary>k2/Q of a partly molten body or an ocean-decoupled ice shell: Io's calibration (also gives Europa about 0.19 W/m²).</summary>
        public const double IoLoveOverQ = 0.015;
        /// <summary>Above this total flow rock answers the tides as warm rock (taste).</summary>
        public const double WarmFlowWm2 = 0.1;
        /// <summary>
        /// Chance that a body whose hot branch (molten rock or an ocean under the shell) can sustain itself sits on it: tidal
        /// heating is bistable, and identical bodies may sit on either branch [T4]. Taste.
        /// </summary>
        public const double HotBranchChance = 0.8;
        /// <summary>
        /// Energy limit of tidal heat, W/m² (about ten Io's): beyond it the orbit could not sustain the dissipation and the body
        /// would be a magma-ocean moon. Taste.
        /// </summary>
        public const double MaxTidalFlowWm2 = 20;

        /// <summary>Resonance windows (PS-07): period ratio within this fraction of 2:1 or 3:2.</summary>
        public const double ResonanceWindow = 0.03;
        /// <summary>Forced eccentricity of a resonance's inner member: log-uniform in this range (Io 0.0041, Enceladus 0.0047).</summary>
        public const double MinForcedEccentricity = 0.002;
        public const double MaxForcedEccentricity = 0.012;
        /// <summary>The outer member of a resonance takes this share of the inner member's forcing (Ganymede 0.0013, Dione 0.0022).</summary>
        public const double OuterMemberForcing = 0.35;

        /// <summary>Moment of inertia factor used for despinning.</summary>
        private const double InertiaFactor = 0.33;
        /// <summary>A partner can lock its planet only when its orbital angular momentum is at least this many times the planet's spin (Hut 1980).</summary>
        public const double LockMomentumRatio = 3;
        /// <summary>
        /// Ocean tides on an ocean planet: Earth's k2, and a long-term mean Q for despinning. Today's Q of about 12 is high
        /// dissipation from ocean resonance and would lock Earth to the Moon within the Sun's age; the Earth-Moon tidal history
        /// needs a mean Q several times higher (Webb 1982; Bills and Ray 1999), taken here as 40 (taste).
        /// </summary>
        private const double OceanK2 = 0.3;
        private const double OceanQ = 40;
        /// <summary>The Moon's tidal forcing on Earth's oceans: (m/M)(R/a)³.</summary>
        private const double EarthMoonForcing = 0.0123 * 4.55e-6;

        // Radiogenic isotopes: share of Earth's present heat production, half-life (Gyr) [M11].
        private static readonly double[] IsotopeShare = { 0.39, 0.017, 0.40, 0.19 };
        private static readonly double[] HalfLifeGyr = { 4.468, 0.7038, 14.05, 1.248 };

        public static void Compute(BodyInputs i, PlanetState s)
        {
            BodyData b = i.Body;
            s.StoredEccentricity = b.Orbit.Eccentricity;
            if (!b.HasSolidSurface) return;
            StateRolls r = i.Rolls;
            double age = Math.Max(i.System.AgeGyr, 0.01);
            double rEarth = b.RadiusM / Units.EarthRadius;

            // PS-05: radiogenic heat (four isotopes, Earth-normalised) and secular cooling, a separate term from size and age.
            double metal = DetMath.Pow10(0.5 * DetMath.Clamp(i.System.MetallicityFeH, -2.5, 0.6));
            s.RadiogenicFluxWm2 = RadiogenicFlux(s.MassEarth, rEarth, s.SilicateFraction, age, metal);
            s.SecularFluxWm2 = SecularFlux(rEarth, s.WaterFraction, age);

            if (i.Parent == null) Partner(i, s, age);

            // PS-07: forced eccentricity from resonances found by the system pass.
            s.ResonanceCount = i.ResonanceCount;
            s.ResonanceInner = i.ResonanceInner;
            double eForced = i.ResonanceCount > 0
                ? MinForcedEccentricity * DetMath.Exp(DetMath.Log(MaxForcedEccentricity / MinForcedEccentricity) * r.ForcedEccentricity) * i.ResonanceWeight
                : 0;
            s.ForcedEccentricity = eForced;

            // PS-06: tidal heat. k2/Q by thermal state; the branch is chosen self-consistently.
            var t = new Tide(i, s, eForced, age);
            double q0 = s.RadiogenicFluxWm2 + s.SecularFluxWm2 + s.PartnerTidalFluxWm2;
            TidalBranch branch;
            if (s.IsIcy)
            {
                bool oceanByHeat = IceShell.OceanExists(s, q0);
                if (oceanByHeat) branch = TidalBranch.OceanShell;
                else if (IceShell.OceanExists(s, q0 + t.Flux(IoLoveOverQ)) && r.OceanBranch < HotBranchChance) branch = TidalBranch.OceanShell;
                else branch = TidalBranch.Cold;
            }
            else
            {
                if (q0 + t.Flux(IoLoveOverQ) >= Regimes.HeatPipeFlowWm2 && r.OceanBranch < HotBranchChance) branch = TidalBranch.Molten;
                else if (q0 + t.Flux(t.RigidK2 / WarmQ) >= WarmFlowWm2) branch = TidalBranch.Warm;
                else branch = TidalBranch.Cold;
            }
            double k2q = branch switch
            {
                TidalBranch.Molten or TidalBranch.OceanShell => IoLoveOverQ,
                TidalBranch.Warm => t.RigidK2 / WarmQ,
                _ => t.RigidK2 / ColdQ,
            };
            s.TidalBranch = branch;
            s.LoveOverQ = k2q;
            s.TidalFluxWm2 = Math.Min(MaxTidalFlowWm2, t.Flux(k2q));
            s.EffectiveEccentricity = t.Eccentricity(k2q);
            s.EccentricityDampingGyr = t.DampingS(k2q) / Units.Gyr;

            // PS-08.
            s.HeatFlowWm2 = q0 + s.TidalFluxWm2;
            s.ActivityIndex = DetMath.Log10(Math.Max(s.HeatFlowWm2, 1e-12) / PlanetState.EarthHeatFlowWm2);
        }

        /// <summary>Radiogenic heat production at <paramref name="ageGyr"/> relative to Earth's today (four isotopes, real half-lives).</summary>
        public static double RadiogenicDecay(double ageGyr)
        {
            double sum = 0, norm = 0;
            for (int k = 0; k < IsotopeShare.Length; k++)
            {
                double lambda = 0.69314718055994531 / HalfLifeGyr[k];
                sum += IsotopeShare[k] * DetMath.Exp(lambda * (EarthAgeGyr - ageGyr));
                norm += IsotopeShare[k];
            }
            return sum / norm;
        }

        /// <summary>PS-05: radiogenic surface flow, W/m², scaled from Earth by M/R², silicate share, decay and metallicity.</summary>
        public static double RadiogenicFlux(double massEarth, double radiusEarth, double silicateFraction, double ageGyr, double metalFactor) =>
            EarthRadiogenicWm2 * massEarth / (radiusEarth * radiusEarth) * (silicateFraction / Bulk.EarthSilicateFraction) *
            RadiogenicDecay(ageGyr) * metalFactor;

        /// <summary>
        /// PS-05: secular cooling, W/m²: Earth's share scaled by R² (small bodies lose their primordial heat early), by the
        /// rock share, and by (4.5 Gyr / age)^0.6 (taste).
        /// </summary>
        public static double SecularFlux(double radiusEarth, double waterFraction, double ageGyr) =>
            EarthSecularWm2 * radiusEarth * radiusEarth * (1 - waterFraction) * DetMath.Pow(EarthAgeGyr / Math.Max(ageGyr, 0.1), 0.6);

        /// <summary>k2 of a homogeneous body: 1.5 / (1 + 19µ / (2ρgR)).</summary>
        public static double LoveNumber(double rigidityPa, double densityKgM3, double gravityMs2, double radiusM) =>
            1.5 / (1 + 19 * rigidityPa / (2 * densityKgM3 * gravityMs2 * radiusM));

        /// <summary>
        /// Tidal heat flow of a synchronous body on an eccentric orbit: (21/2)(k2/Q) G M_h² R⁵ n e² / a⁶ per 4πR², W/m²
        /// [T11][M7].
        /// </summary>
        public static double EccentricityTideFlux(double loveOverQ, double raiserMassKg, double radiusM, double semiMajorAxisM,
            double meanMotion, double eccentricity)
        {
            double a3 = semiMajorAxisM * semiMajorAxisM * semiMajorAxisM;
            return 10.5 * loveOverQ * Units.G * raiserMassKg * raiserMassKg * radiusM * radiusM * radiusM * meanMotion * eccentricity * eccentricity /
                   (4 * DetMath.Pi * a3 * a3);
        }

        /// <summary>The tide on one body from its raiser, for any k2/Q.</summary>
        private readonly struct Tide
        {
            private readonly double _raiser, _mass, _radius, _a, _n, _eFree, _eForced, _ageS;

            public Tide(BodyInputs i, PlanetState s, double eForced, double ageGyr)
            {
                BodyData b = i.Body;
                _raiser = i.TideRaiserMassKg;
                _mass = b.MassKg;
                _radius = b.RadiusM;
                _a = b.Orbit.SemiMajorAxisM;
                _n = DetMath.Sqrt(Units.G * (_raiser + _mass) / (_a * _a * _a));
                _eFree = b.Orbit.Eccentricity;
                _eForced = eForced;
                _ageS = ageGyr * Units.Gyr;
                RigidK2 = LoveNumber(s.IsIcy ? IceRigidityPa : RockRigidityPa, s.DensityKgM3, s.GravityMs2, b.RadiusM);
            }

            public double RigidK2 { get; }

            /// <summary>τ_e = (4/63) Q' (m/M_h) (a/R)⁵ / n with Q' = 1.5 Q / k2, in seconds.</summary>
            public double DampingS(double loveOverQ)
            {
                double ratio = _a / _radius;
                double r5 = ratio * ratio * ratio * ratio * ratio;
                return 4.0 / 63.0 * (1.5 / loveOverQ) * (_mass / _raiser) * r5 / _n;
            }

            /// <summary>e_eff = e_forced + e_free · exp(−age / τ_e).</summary>
            public double Eccentricity(double loveOverQ)
            {
                double x = _ageS / DampingS(loveOverQ);
                return _eForced + (x > 700 ? 0 : _eFree * DetMath.Exp(-x));
            }

            public double Flux(double loveOverQ) =>
                EccentricityTideFlux(loveOverQ, _raiser, _radius, _a, _n, Eccentricity(loveOverQ));
        }

        /// <summary>
        /// SF-168: a planet's most massive moon. The despin time of the planet scales as a⁶ / m² [GK]:
        /// τ = (2/3) α ω Q M a⁶ / (k2 G m² R³); a partner locks the planet when τ is shorter than the system age and its orbit
        /// can take up the planet's spin: a stable double-synchronous state needs the orbital angular momentum to exceed three
        /// times the spin angular momentum (Hut 1980), so a small moon spirals or migrates away instead (Earth-Moon ratio about
        /// 5, Pluto-Charon about 100). An unlocked
        /// planet takes heat from the spin tides the moon raises, P = (3/2)(k2/Q) G m² R⁵ / a⁶ · |Ω − n|, never more than its
        /// spin energy over the age. The stored rotation is never changed (§3.1 rule 5).
        /// </summary>
        private static void Partner(BodyInputs i, PlanetState s, double ageGyr)
        {
            BodyData b = i.Body;
            BodyData? moon = null;
            foreach (BodyData m in b.Moons)
                if (moon == null || m.MassKg > moon.MassKg) moon = m;
            if (moon == null) return;

            double m2 = moon.MassKg, mass = b.MassKg, r = b.RadiusM, a = moon.Orbit.SemiMajorAxisM;
            s.PartnerId = moon.Id;
            s.PartnerMassRatio = m2 / mass;
            bool ocean = b.Kind == BodyKind.Ocean;
            double k2 = ocean ? OceanK2 : LoveNumber(s.IsIcy ? IceRigidityPa : RockRigidityPa, s.DensityKgM3, s.GravityMs2, r);
            double q = ocean ? OceanQ : ColdQ;
            double omega = DetMath.TwoPi / Math.Max(b.RotationPeriodS, 1);
            double n = DetMath.Sqrt(Units.G * (mass + m2) / (a * a * a));
            double a3 = a * a * a;
            double despinS = 2.0 / 3.0 * InertiaFactor * omega * q * mass * a3 * a3 / (k2 * Units.G * m2 * m2 * r * r * r);
            s.PartnerDespinGyr = despinS / Units.Gyr;
            double orbitalMomentum = m2 * mass / (mass + m2) * DetMath.Sqrt(Units.G * (mass + m2) * a);
            double spinMomentum = InertiaFactor * mass * r * r * omega;
            s.PartnerLocked = !b.TidallyLocked && s.PartnerDespinGyr < ageGyr && orbitalMomentum >= LockMomentumRatio * spinMomentum;
            double moonPeriod = DetMath.TwoPi / n;
            s.PartnerFacingFixed = s.PartnerLocked && Math.Abs(b.RotationPeriodS / moonPeriod - 1) < 0.01;
            s.TidalRangeEarth = s.PartnerMassRatio * (r / a) * (r / a) * (r / a) / EarthMoonForcing;

            if (!s.PartnerLocked)
            {
                double torque = 1.5 * (k2 / q) * Units.G * m2 * m2 * r * r * r * r * r / (a3 * a3);
                double slip = Math.Abs(omega - n);
                double power = torque * slip;
                double spinEnergy = 0.5 * InertiaFactor * mass * r * r * slip * slip;
                power = Math.Min(power, spinEnergy / (ageGyr * Units.Gyr));
                s.PartnerTidalFluxWm2 = power / (4 * DetMath.Pi * r * r);
            }
        }
    }
}
