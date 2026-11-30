using System;
using ProceduralGalaxies.Core.Orbits;
using Xunit;
using Xunit.Abstractions;
using static ProceduralGalaxies.Core.Tests.Orbits.OrbitTestUtil;

namespace ProceduralGalaxies.Core.Tests.Orbits
{
    public class KspSanityTests
    {
        private readonly ITestOutputHelper _out;
        public KspSanityTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void Kerbin100kmCircularOrbit_PeriodAndSpeed()
        {
            const double r = KerbinRadius + 100_000;
            var el = new KeplerElements(r, 0, 0, 0, 0, 0, 0, KerbinMu);
            Assert.Equal(1958.0, el.Period, 0); // 2π√(r³/μ) = 1958.1 s
            Assert.InRange(el.Period, 1957.5, 1958.5);
            var readout = LiveOrbitReadout.Compute(el, 300, KerbinRadius);
            Assert.Equal(100_000, readout.Altitude, 6);
            Assert.Equal(Math.Sqrt(KerbinMu / r), readout.Speed, 9); // ≈ 2246.1 m/s
            Assert.Equal(el.Period, readout.Period);
        }

        [Fact]
        public void KerbinSoiAndHillRadius()
        {
            double soi = SphereOfInfluence.LaplaceRadius(KerbinSma, KerbinMu, KerbolMu);
            Assert.InRange(soi, 84_159_285.0, 84_159_288.0); // stock: 84 159 286.48 m
            double hill = SphereOfInfluence.HillRadius(KerbinSma, 0, KerbinMu, KerbolMu);
            Assert.Equal(KerbinSma * Math.Pow(KerbinMu / (3 * KerbolMu), 1.0 / 3.0), hill, 3);
            Assert.True(hill > soi);
        }

        [Fact]
        public void TimeToSoiExit_OnEscapeTrajectoryFromKerbin()
        {
            const double r0 = KerbinRadius + 100_000;
            // 3.5 km/s prograde at 100 km: hyperbolic escape.
            var s0 = new StateVector(new Double3(r0, 0, 0), new Double3(0, 3500, 0));
            var el = KeplerElements.FromState(s0, KerbinMu, 1000);
            Assert.True(el.IsHyperbolic);
            double soi = SphereOfInfluence.LaplaceRadius(KerbinSma, KerbinMu, KerbolMu);
            double dt = OrbitTiming.TimeToRadius(el, 1000, soi);
            Assert.True(dt > 0 && dt < 1e6);
            double rExit = el.StateAt(1000 + dt).Position.Length;
            Assert.True(Math.Abs(rExit / soi - 1) < 1e-13, $"exit radius {rExit:R}");
            Assert.Equal(dt, OrbitTiming.TimeToRadius(s0, KerbinMu, 1000, soi), 6);
            // After the exit the radius is never crossed again.
            Assert.Equal(double.PositiveInfinity, OrbitTiming.TimeToRadius(el, 1000 + dt + 1, soi));
        }

        [Fact]
        public void TimeToRadius_EllipticInboundAndOutbound()
        {
            var el = new KeplerElements(700_000, 0.5, 0.1, 0, 0, 0, 0, KerbinMu); // apoapsis 2100 km
            double period = el.Period;
            const double target = 1_500_000;
            double tOut = OrbitTiming.TimeToRadius(el, 0, target);
            Assert.Equal(target, el.StateAt(tOut).Position.Length, 4);
            double tIn = OrbitTiming.TimeToRadius(el, tOut + 1, target) + tOut + 1;
            Assert.Equal(period - tOut, tIn, 6);
            Assert.Equal(target, el.StateAt(tIn).Position.Length, 4);
            Assert.Equal(double.PositiveInfinity, OrbitTiming.TimeToRadius(el, 0, 3_000_000));

            Assert.Equal(0.5 * period, OrbitTiming.TimeToApoapsis(el, 0), 6);
            Assert.Equal(0.25 * period, OrbitTiming.TimeToPeriapsis(el, 0.75 * period), 6);
            var ro = LiveOrbitReadout.Compute(el, 0.5 * period, KerbinRadius);
            Assert.Equal(Math.PI, Math.Abs(ro.TrueAnomaly), 9);
            Assert.Equal(2_100_000 - KerbinRadius, ro.Altitude, 3);
            Assert.Equal(2_100_000 - KerbinRadius, ro.ApoapsisAltitude, 3);
        }

        [Fact]
        public void InterstellarHyperbola_TimeOfFlightToRadiusStaysAccurate()
        {
            // r ~ 1e13 m, v ~ 1e5 m/s about a solar-mass star: e ≈ 1e3..1e6, |a| ≈ 1.3e10 m.
            var cases = new[]
            {
                new StateVector(new Double3(1e13, 2e12, -3e12), new Double3(-9.0e4, 3.0e4, 1.0e4)),   // inbound, grazing
                new StateVector(new Double3(-4e12, 9e12, 1e11), new Double3(2.0e4, -9.5e4, 1.5e3)),   // inbound, steep
                new StateVector(new Double3(1e13, 0, 0), new Double3(9.9e4, 1.0e3, 2.0e2)),           // outbound, near radial
            };
            const double ut0 = 3.0e9;
            double worst = 0;
            foreach (StateVector s0 in cases)
            {
                var el = KeplerElements.FromState(s0, SunMu, ut0);
                Assert.True(el.IsHyperbolic);
                _out.WriteLine($"e {el.Eccentricity:E3} a {el.SemiMajorAxis:E3} q {el.PeriapsisRadius:E3}");
                foreach (double target in new[] { 2e13, 5e13, 1e14, 3e14 })
                {
                    double dt = OrbitTiming.TimeToRadius(el, ut0, target);
                    Assert.True(dt > 0 && !double.IsInfinity(dt));
                    // Check via both propagation paths; convert the radius error into a time error with ṙ.
                    foreach (StateVector s in new[] { el.StateAt(ut0 + dt), UniversalPropagator.Propagate(s0, SunMu, dt) })
                    {
                        double r = s.Position.Length;
                        double rDot = Double3.Dot(s.Position, s.Velocity) / r;
                        double timeErr = Math.Abs((r - target) / rDot);
                        worst = Math.Max(worst, timeErr / dt);
                        Assert.True(Math.Abs(r / target - 1) < 1e-12, $"radius {r:R} vs {target:R}");
                    }
                    // Straight-line sanity: at these speeds gravity bends the path only slightly.
                    Assert.InRange(dt, 0.5 * Math.Abs(target - 1e13) / 1.2e5, 3 * (target + 1.1e13) / 9e4);
                }
            }
            _out.WriteLine($"worst relative time-of-flight error {worst:E2}");
        }

        [Fact]
        public void HyperbolicReadout_HasNoApoapsisAndNegativeTimeToPeriapsisAfterPassage()
        {
            var el = new KeplerElements(1e12, 1e6, 0.2, 0.3, 0.4, 5e5, 0, SunMu);
            var ro = LiveOrbitReadout.Compute(el, 0, 0);
            Assert.True(double.IsNaN(ro.TimeToApoapsis));
            Assert.Equal(double.PositiveInfinity, ro.Period);
            Assert.Equal(double.PositiveInfinity, ro.ApoapsisAltitude);
            Assert.True(ro.TimeToPeriapsis < 0);
            Assert.Equal(-el.TimeSincePeriapsis(0), ro.TimeToPeriapsis);
            Assert.True(ro.TrueAnomaly > 0 && ro.TrueAnomaly < Math.Acos(-1 / el.Eccentricity));
            Assert.Equal(el.RadiusAt(0), ro.Radius, 0);
        }

        [Fact]
        public void WithEpoch_PreservesTheOrbit()
        {
            var el = new KeplerElements(1e12, 1e6, 0.2, 0.3, 0.4, 5e5, 0, SunMu);
            var moved = el.WithEpoch(1e9);
            Assert.True(RelPos(el.StateAt(2e9), moved.StateAt(2e9)) < 1e-13);
            var ell = new KeplerElements(7e5, 0.1, 0.2, 0.3, 0.4, 0.5, 0, KerbinMu).WithEpoch(1e7);
            Assert.InRange(ell.MeanAnomalyAtEpoch, -Math.PI, Math.PI);
        }

        [Fact]
        public void InvalidInputs_Throw()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new KeplerElements(0, 0.1, 0, 0, 0, 0, 0, KerbinMu));
            Assert.Throws<ArgumentOutOfRangeException>(() => new KeplerElements(1, -0.1, 0, 0, 0, 0, 0, KerbinMu));
            Assert.Throws<ArgumentOutOfRangeException>(() => new KeplerElements(1, 0.1, double.NaN, 0, 0, 0, 0, KerbinMu));
            Assert.Throws<ArgumentOutOfRangeException>(() => KeplerElements.FromSemiMajorAxis(1e6, 1.5, 0, 0, 0, 0, 0, KerbinMu));
            Assert.Equal(-2e6, KeplerElements.FromSemiMajorAxis(-2e6, 1.5, 0, 0, 0, 0, 0, KerbinMu).SemiMajorAxis, 6);
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                KeplerElements.FromState(new StateVector(new Double3(1e6, 0, 0), new Double3(100, 0, 0)), KerbinMu, 0));
        }
    }
}
