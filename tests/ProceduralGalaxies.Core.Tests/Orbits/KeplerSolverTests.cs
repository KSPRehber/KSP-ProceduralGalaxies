using System;
using ProceduralGalaxies.Core.Orbits;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Orbits
{
    public class KeplerSolverTests
    {
        [Fact]
        public void Elliptic_SolvesAcrossEccentricityIncludingNearOne()
        {
            var rnd = new FixedRandom(11);
            double[] ecc = { 0, 1e-12, 0.1, 0.5, 0.9, 0.99, 0.999999, 1 - 1e-12, 1 - 1e-15 };
            foreach (double e in ecc)
            {
                for (int i = 0; i < 2000; i++)
                {
                    double m = i % 3 == 0 ? rnd.LogRange(1e-12, Math.PI) * (i % 2 == 0 ? 1 : -1) : rnd.Range(-Math.PI, Math.PI);
                    double ea = KeplerSolver.SolveElliptic(m, e);
                    double back = KeplerSolver.EllipticMeanAnomaly(ea, e);
                    // Relative residual: the split form keeps tiny anomalies accurate even at e ≈ 1.
                    // A few ulps of slack: Math.Sin differs in the last bit between platforms (Windows vs Linux libm);
                    // orbit display math is not under the generation determinism rules.
                    Assert.True(Math.Abs(back - m) <= 4e-15 * Math.Abs(m),
                        $"e={e:R} M={m:R} E={ea:R} residual {back - m:E2}");
                    Assert.Equal(Math.Sign(m), Math.Sign(ea));
                }
            }
            // Wrapping: M and M + 2πk give the same E.
            Assert.Equal(KeplerSolver.SolveElliptic(1.0, 0.3), KeplerSolver.SolveElliptic(1.0 + 20 * Math.PI, 0.3), 12);
        }

        [Fact]
        public void Hyperbolic_SolvesHugeEccentricityAndMeanAnomaly()
        {
            var rnd = new FixedRandom(12);
            double[] ecc = { 1 + 1e-14, 1 + 1e-8, 1.0001, 1.5, 3, 86, 8.5e5, 1e6, 7.7e9, 7.7e11 };
            foreach (double e in ecc)
            {
                for (int i = 0; i < 2000; i++)
                {
                    double m = rnd.LogRange(1e-10, 1e13) * (i % 2 == 0 ? 1 : -1);
                    double h = KeplerSolver.SolveHyperbolic(m, e);
                    double back = KeplerSolver.HyperbolicMeanAnomaly(h, e);
                    Assert.True(Math.Abs(back / m - 1) < 1e-14, $"e={e:R} M={m:R} H={h:R} rel residual {back / m - 1:E2}");
                }
            }
        }

        [Fact]
        public void Parabolic_BarkerClosedForm()
        {
            foreach (double m in new[] { -1e12, -3.0, -1e-9, 0.0, 1e-300, 1e-9, 0.5, 7.0, 1e12 })
            {
                double d = KeplerSolver.SolveParabolic(m);
                double back = d + d * d * d / 3;
                Assert.True(m == 0 ? back == 0 : Math.Abs(back / m - 1) < 1e-14, $"M={m:R} residual {back - m:E2}");
            }
        }

        [Fact]
        public void TrueAnomaly_ContinuousAcrossParabolicLimit()
        {
            // The three anomaly families agree in the limit e → 1 for the same time since periapsis.
            const double q = 7e5, mu = OrbitTestUtil.KerbinMu;
            double dt = 600;
            double nuParabolic = new KeplerElements(q, 1, 0, 0, 0, Math.Sqrt(mu / (2 * q * q * q)) * dt, 0, mu).TrueAnomalyAt(0);
            foreach (double e in new[] { 1 - 1e-10, 1 + 1e-10 })
            {
                var el = new KeplerElements(q, e, 0, 0, 0, 0, 0, mu);
                double nu = new KeplerElements(q, e, 0, 0, 0, el.MeanMotion * dt, 0, mu).TrueAnomalyAt(0);
                Assert.Equal(nuParabolic, nu, 8);
            }
        }
    }
}
