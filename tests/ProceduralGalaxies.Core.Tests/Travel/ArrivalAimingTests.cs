using System;
using ProceduralGalaxies.Core.Orbits;
using ProceduralGalaxies.Core.Tests.Orbits;
using ProceduralGalaxies.Core.Travel;
using Xunit;
using Xunit.Abstractions;

namespace ProceduralGalaxies.Core.Tests.Travel
{
    public class ArrivalAimingTests
    {
        private readonly ITestOutputHelper _out;
        public ArrivalAimingTests(ITestOutputHelper output) => _out = output;

        private static Double3 RandomDirection(FixedRandom rnd)
        {
            double z = rnd.Range(-1, 1), phi = rnd.Range(0, 2 * Math.PI), s = Math.Sqrt(1 - z * z);
            return new Double3(s * Math.Cos(phi), s * Math.Sin(phi), z);
        }

        /// <summary>Incoming asymptote direction of a hyperbola from its elements: P/e + √(e²−1)/e · Q.</summary>
        private static Double3 Asymptote(KeplerElements el)
        {
            el.GetPerifocalBasis(out Double3 p, out Double3 q, out _);
            double e = el.Eccentricity;
            return (p + Math.Sqrt((e - 1) * (e + 1)) * q) / e;
        }

        private static double Angle(Double3 a, Double3 b) =>
            Math.Atan2(Double3.Cross(a, b).Length, Double3.Dot(a, b));

        [Fact]
        public void Aim_HitsPeriapsisExcessSpeedAndDirection_AcrossTheTravelRange()
        {
            var rnd = new FixedRandom(0x7EA7E1UL);
            double worstR = 0, worstQ = 0, worstQProp = 0, worstVinf = 0, worstDir = 0, worstNormal = 0, worstTtp = 0;
            for (int i = 0; i < 4000; i++)
            {
                double mu = rnd.LogRange(1e15, 2e20);
                double vInf = rnd.LogRange(TravelSettings.MinimumExcessSpeedMps, 1e6);
                double entry = rnd.LogRange(1e11, 3.6e12);
                double q = rnd.LogRange(1e8, Math.Min(1e11, 0.5 * entry));
                double ut = rnd.Range(0, 1e11);
                Double3 u = RandomDirection(rnd);

                ArrivalPlan plan = ArrivalAiming.Aim(mu, vInf, u, q, entry, ut);
                StateVector s = plan.Entry;
                KeplerElements el = plan.Elements;

                Assert.True(el.IsHyperbolic);
                Assert.True(Double3.Dot(s.Position, s.Velocity) < 0, "entry must be inbound");
                Assert.Equal(ut, el.Epoch);
                Assert.True(plan.TimeToPeriapsisS > 0);

                worstR = Math.Max(worstR, Math.Abs(s.Position.Length - entry) / entry);
                worstQ = Math.Max(worstQ, Math.Abs(el.PeriapsisRadius - q) / q);
                // v∞ from the energy integral: v² − 2μ/r = v∞², relative to v_entry² (the quantity actually represented).
                double vv = s.Velocity.LengthSquared;
                worstVinf = Math.Max(worstVinf, Math.Abs(vv - 2 * mu / s.Position.Length - vInf * vInf) / vv);
                worstDir = Math.Max(worstDir, Angle(Asymptote(el), u));
                worstNormal = Math.Max(worstNormal, Angle(s.AngularMomentum, plan.PlaneNormal));

                // Independent check: our propagator from the entry state for TimeToPeriapsis lands at periapsis.
                StateVector peri = UniversalPropagator.Propagate(s, mu, plan.TimeToPeriapsisS);
                worstQProp = Math.Max(worstQProp, Math.Abs(peri.Position.Length - q) / q);
                double radial = Double3.Dot(peri.Position, peri.Velocity) / (peri.Position.Length * peri.Velocity.Length);
                worstTtp = Math.Max(worstTtp, Math.Abs(radial));
            }
            _out.WriteLine($"|r|-R rel {worstR:E2}, q rel (elements) {worstQ:E2}, q rel (propagated) {worstQProp:E2}, " +
                           $"energy rel {worstVinf:E2}, asymptote angle {worstDir:E2} rad, plane normal {worstNormal:E2} rad, " +
                           $"radial/|v| at periapsis {worstTtp:E2}");
            Assert.True(worstR < 1e-14, $"entry radius {worstR:E2}");
            Assert.True(worstQ < 1e-10, $"periapsis {worstQ:E2}");
            Assert.True(worstQProp < 1e-10, $"propagated periapsis {worstQProp:E2}");
            Assert.True(worstVinf < 1e-11, $"energy {worstVinf:E2}");
            Assert.True(worstDir < 1e-10, $"asymptote {worstDir:E2}");
            Assert.True(worstNormal < 1e-10, $"normal {worstNormal:E2}");
            Assert.True(worstTtp < 1e-9, $"periapsis timing {worstTtp:E2}");
        }

        [Fact]
        public void Aim_IsAsEquatorialAndProgradeAsTheDirectionAllows()
        {
            // Travel in the reference plane: the hyperbola is equatorial and prograde (i = 0).
            ArrivalPlan flat = ArrivalAiming.Aim(OrbitTestUtil.KerbolMu, 5000, new Double3(1, 2, 0), OrbitTestUtil.KerbinSma, 5e11, 1e8);
            Assert.True(flat.Elements.Inclination < 1e-12);
            // 30° above the plane: inclination is 30°.
            var tilted = new Double3(Math.Cos(Math.PI / 6), 0, Math.Sin(Math.PI / 6));
            ArrivalPlan t = ArrivalAiming.Aim(OrbitTestUtil.KerbolMu, 5000, tilted, OrbitTestUtil.KerbinSma, 5e11, 1e8);
            Assert.Equal(Math.PI / 6, t.Elements.Inclination, 10);
            // Straight along +z still works (falls back to another plane).
            ArrivalPlan polar = ArrivalAiming.Aim(OrbitTestUtil.KerbolMu, 5000, Double3.UnitZ, OrbitTestUtil.KerbinSma, 5e11, 1e8);
            Assert.Equal(Math.PI / 2, polar.Elements.Inclination, 10);
        }

        [Fact]
        public void Aim_CaptureDeltaVMatchesVisViva()
        {
            double mu = OrbitTestUtil.KerbolMu, q = OrbitTestUtil.KerbinSma, vInf = 3000;
            ArrivalPlan p = ArrivalAiming.Aim(mu, vInf, Double3.UnitX, q, 5e11, 0);
            double expected = Math.Sqrt(vInf * vInf + 2 * mu / q) - Math.Sqrt(mu / q);
            Assert.Equal(expected, p.CaptureDeltaVMps, 9);
            Assert.True(p.CaptureDeltaVMps > 0);
        }

        [Fact]
        public void Aim_RejectsBadInput()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => ArrivalAiming.Aim(0, 5000, Double3.UnitX, 1e10, 5e11, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => ArrivalAiming.Aim(1e18, 0, Double3.UnitX, 1e10, 5e11, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => ArrivalAiming.Aim(1e18, 5000, Double3.Zero, 1e10, 5e11, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => ArrivalAiming.Aim(1e18, 5000, Double3.UnitX, 1e12, 5e11, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => ArrivalAiming.Aim(1e18, 5000, Double3.UnitX, 1e10, 5e11, double.NaN));
        }
    }
}
