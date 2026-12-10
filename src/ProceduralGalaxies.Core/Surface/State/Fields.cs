using System;
using ProceduralGalaxies.Core.Astro;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.Surface.State
{
    /// <summary>
    /// PS-22 to PS-25 (research 30 §3.2): magnetic field, stellar activity, moon hemispheres, and SF-137 polar stains. The
    /// dynamo chances are taste following the research: a mobile lid or high heat flow makes one likely, stagnant or episodic
    /// lids unlikely (Nimmo 2002); small iron-rich bodies and large differentiated icy moons may have one; giants always.
    /// </summary>
    internal static class Fields
    {
        /// <summary>Jupiter's field relative to Earth's (surface equatorial, about 14×).</summary>
        public const double JupiterFieldEarth = 14;

        public static void Compute(BodyInputs i, PlanetState s)
        {
            BodyData b = i.Body;
            StateRolls r = i.Rolls;
            s.HostActive = i.Facts.HostActive;
            s.FlareIndex = i.Facts.FlareIndex;

            // PS-22.
            if (!b.HasSolidSurface)
            {
                s.Dynamo = true;
                s.Multipolar = b.Kind == BodyKind.IceGiant || b.Kind == BodyKind.MiniNeptune;
                double mj = b.MassKg / Units.JupiterMass;
                s.FieldStrengthEarth = (s.Multipolar ? 0.5 : JupiterFieldEarth) * DetMath.Clamp(DetMath.Pow(Math.Max(mj, 1e-3), 0.5), 0.1, 3);
            }
            else
            {
                double p = DynamoChance(i, s);
                s.Dynamo = r.Dynamo < p;
                s.FieldStrengthEarth = s.Dynamo
                    ? DetMath.Clamp(DetMath.Pow(Math.Max(s.MassEarth, 1e-6), 0.5) *
                                    DetMath.Pow(Math.Max(s.HeatFlowWm2, 1e-6) / PlanetState.EarthHeatFlowWm2, 1.0 / 3) *
                                    DetMath.Sqrt(Math.Max(s.CoreMassFraction, 0.01) / Bulk.EarthCoreFraction), 0.005, 5)
                    : 0;
            }

            // PS-25: moon hemispheres. Sub-parent longitude 0 by convention, leading hemisphere centred on +90°.
            if (i.Parent != null)
            {
                PlanetState? ps = i.ParentState;
                s.SubParentLongitudeDeg = 0;
                double aInRadii = b.Orbit.SemiMajorAxisM / i.Parent.RadiusM;
                // Magnetosphere size in parent radii ∝ B^(1/3): Jupiter's about 60 R_J (taste: 50), Earth's about 10.
                double reach = ps != null && ps.Dynamo
                    ? (i.Parent.HasSolidSurface ? 10 : 50) * DetMath.Cbrt(Math.Max(ps.FieldStrengthEarth, 1e-6) / (i.Parent.HasSolidSurface ? 1 : JupiterFieldEarth))
                    : 0;
                s.InsideParentField = aInRadii < reach;
                double rings = i.Parent.Rings != null ? 0.5 : 0;
                s.DustSupply = s.Lock == LockKind.Parent ? DetMath.Clamp(rings + 0.5 * r.Dust, 0, 1) : 0;
                // SF-137: a cold moon of a body that loses N2 or CH4 cold-traps it at its winter pole (Charon).
                s.PolarStains = ps != null && s.Lock == LockKind.Parent && s.SurfaceTemperatureK < 60 && !s.HasAir &&
                                (ps.EffectiveVolatilePressurePa >= Volatiles.EffectiveAirThresholdPa || ps.MethaneRetained);
            }
        }

        private static double DynamoChance(BodyInputs i, PlanetState s)
        {
            double cmf = s.CoreMassFraction;
            if (s.IsIcy)
            {
                // Large differentiated icy moons (Ganymede) with heat now or before.
                bool warm = s.Regime == TectonicRegime.IceShellConvective || s.Regime == TectonicRegime.IceShellTidal ||
                            s.PastRegime == TectonicRegime.IceShellConvective;
                return s.RadiusKm >= 2000 && warm ? 0.3 : 0.02;
            }
            switch (s.Regime)
            {
                case TectonicRegime.MobileLid: return 0.85;
                case TectonicRegime.HeatPipe:
                case TectonicRegime.MagmaSurface: return 0.4;
                case TectonicRegime.DeadLid: return cmf >= 0.5 ? 0.3 : 0.03;   // Mercury yes, the Moon no
                default: return s.HeatFlowWm2 >= 0.06 ? 0.4 : 0.12;           // Venus none, early Mars once
            }
        }

        /// <summary>
        /// PS-23: an active host and its flare index, 0 to 1. M dwarfs stay active for Gyr [GK]; K dwarfs for about 1.5 Gyr,
        /// G for under 1 Gyr (taste). Remnants and giants are quiet; brown dwarfs flare while young.
        /// </summary>
        public static void HostActivity(StarSystemData sys, SystemFacts f)
        {
            double age = Math.Max(sys.AgeGyr, 0.01);
            double index;
            if (sys.Primary.Kind == StarKind.BrownDwarf) index = 0.3 * DetMath.Exp(-age / 2);
            else if (sys.Primary.Kind != StarKind.MainSequence) index = 0;
            else
                index = sys.Star.SpectralClass switch
                {
                    Model.SpectralClass.M => 0.8 * DetMath.Exp(-age / 5),
                    Model.SpectralClass.K => 0.45 * DetMath.Exp(-age / 1.5),
                    Model.SpectralClass.G => 0.25 * DetMath.Exp(-age / 0.8),
                    Model.SpectralClass.F => 0.1 * DetMath.Exp(-age / 0.5),
                    _ => 0.03,
                };
            f.FlareIndex = DetMath.Clamp(index, 0, 1);
            f.HostActive = f.FlareIndex >= 0.15;
        }
    }
}
