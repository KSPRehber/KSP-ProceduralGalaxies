using System;
using ProceduralGalaxies.Core.Orbits;
using ProceduralGalaxies.Core.Tests.Orbits;
using ProceduralGalaxies.Core.Travel;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Travel
{
    public class ExitDetectorTests
    {
        private const double Mu = OrbitTestUtil.KerbolMu;
        private static readonly double Rexit = TravelSettings.Default.ExitRadiusM;

        private static void AssertReachesExit(Double3 r, Double3 v, ExitStatus s)
        {
            Assert.Equal(ExitState.WillExit, s.State);
            Assert.True(s.TimeToExitS > 0 && !double.IsInfinity(s.TimeToExitS));
            StateVector at = UniversalPropagator.Propagate(new StateVector(r, v), Mu, s.TimeToExitS);
            Assert.True(Math.Abs(at.Position.Length / Rexit - 1) < 1e-9, $"r at exit {at.Position.Length:E6}");
            Assert.True(Double3.Dot(at.Position, at.Velocity) > 0, "outbound at exit");
            // A moment later it counts as exited.
            StateVector after = UniversalPropagator.Propagate(new StateVector(r, v), Mu, s.TimeToExitS * (1 + 1e-6) + 1);
            Assert.True(ExitDetector.Evaluate(after.Position, after.Velocity, Mu, 1e6 + s.TimeToExitS, TravelSettings.Default).HasExited);
        }

        [Fact]
        public void BeyondAndOutbound_HasExited()
        {
            ExitStatus s = ExitDetector.Evaluate(new Double3(1.1e12, 0, 0), new Double3(4000, 1000, 0), Mu, 0, TravelSettings.Default);
            Assert.True(s.HasExited);
            Assert.Equal(0, s.TimeToExitS);
            Assert.True(s.IsEscaping);
        }

        [Fact]
        public void EscapeHyperbola_TimeToExitIsExact()
        {
            var r = new Double3(2e10, 5e9, 1e9);
            var v = new Double3(12_000, 9_000, 500);
            ExitStatus s = ExitDetector.Evaluate(r, v, Mu, 1e6, TravelSettings.Default);
            Assert.True(s.IsEscaping);
            Assert.True(double.IsPositiveInfinity(s.ApoapsisM));
            AssertReachesExit(r, v, s);
        }

        [Fact]
        public void InboundHyperbolaBeyondExit_GoesThroughPeriapsisFirst()
        {
            var r = new Double3(1.5e12, 2e11, 0);
            var v = new Double3(-6_000, 0, 300);
            ExitStatus s = ExitDetector.Evaluate(r, v, Mu, 1e6, TravelSettings.Default);
            Assert.False(s.HasExited);
            Assert.True(s.RadialSpeedMps < 0);
            AssertReachesExit(r, v, s);
        }

        [Fact]
        public void LongEllipse_ReachesExitOnTheWayOut()
        {
            // Apoapsis about 2e12 m, outbound now.
            double q = 1e10, a = (q + 2e12) / 2;
            double vp = Math.Sqrt(Mu * (2 / q - 1 / a));
            var el = KeplerElements.FromState(new StateVector(new Double3(q, 0, 0), new Double3(0, vp, 0)), Mu, 0);
            StateVector now = el.StateAt(0.05 * el.Period);
            ExitStatus s = ExitDetector.Evaluate(now.Position, now.Velocity, Mu, 1e6, TravelSettings.Default);
            Assert.False(s.IsEscaping);
            Assert.True(Math.Abs(s.ApoapsisM / 2e12 - 1) < 1e-9);
            AssertReachesExit(now.Position, now.Velocity, s);
        }

        [Fact]
        public void LowOrbit_NeverExits()
        {
            double r = OrbitTestUtil.KerbinSma;
            ExitStatus s = ExitDetector.Evaluate(new Double3(r, 0, 0), new Double3(0, Math.Sqrt(Mu / r), 0), Mu, 0, TravelSettings.Default);
            Assert.Equal(ExitState.WillNotExit, s.State);
            Assert.True(double.IsPositiveInfinity(s.TimeToExitS));
        }

        [Fact]
        public void RadialMotion_IsHandledWithoutElements()
        {
            ExitStatus s = ExitDetector.Evaluate(new Double3(1e11, 0, 0), new Double3(50_000, 0, 0), Mu, 0, TravelSettings.Default);
            Assert.Equal(ExitState.WillExit, s.State);
            Assert.True(double.IsNaN(s.TimeToExitS));
            Assert.Throws<ArgumentOutOfRangeException>(() => ExitDetector.Evaluate(Double3.Zero, Double3.UnitX, Mu, 0, TravelSettings.Default));
        }
    }
}
