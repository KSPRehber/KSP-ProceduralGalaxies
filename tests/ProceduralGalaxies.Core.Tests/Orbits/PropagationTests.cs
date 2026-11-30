using System;
using ProceduralGalaxies.Core.Orbits;
using Xunit;
using Xunit.Abstractions;
using static ProceduralGalaxies.Core.Tests.Orbits.OrbitTestUtil;

namespace ProceduralGalaxies.Core.Tests.Orbits
{
    public class PropagationTests
    {
        private readonly ITestOutputHelper _out;
        public PropagationTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void ChainedPropagation_ConservesEnergyAndAngularMomentum()
        {
            double worstE = 0, worstH = 0, worstChain = 0;
            foreach (var (kind, el) in Cases(40))
            {
                double mu = el.GravitationalParameter;
                StateVector s0 = el.StateAt(el.Epoch);
                StateVector s = s0;
                double step = Interval(el) / 7.3;
                double total = 0;
                for (int k = 0; k < 100; k++)
                {
                    double dt = k % 5 == 4 ? -0.5 * step : step;
                    s = UniversalPropagator.Propagate(s, mu, dt);
                    total += dt;
                }
                double scale = Math.Max(Math.Abs(s0.SpecificEnergy(mu)), mu / s0.Position.Length); // relative to the larger term
                double dE = Math.Abs(s.SpecificEnergy(mu) - s0.SpecificEnergy(mu)) / scale;
                double dH = (s.AngularMomentum - s0.AngularMomentum).Length / s0.AngularMomentum.Length;
                double chain = RelPos(UniversalPropagator.Propagate(s0, mu, total), s);
                worstE = Math.Max(worstE, dE);
                worstH = Math.Max(worstH, dH);
                worstChain = Math.Max(worstChain, chain);
                // e = 1e6 is propagated out to r ≈ 1e4·q, where r × v itself loses ~eps·r/q.
                double hTol = kind == Kind.Hyperbolic1e6 ? 1e-9 : 1e-12;
                Assert.True(dE < 1e-12, $"{kind}: energy drift {dE:E2}");
                Assert.True(dH < hTol, $"{kind}: angular momentum drift {dH:E2}");
                Assert.True(chain < 1e-10, $"{kind}: 100 chained steps vs one step {chain:E2}");
            }
            _out.WriteLine($"after 100 steps: energy {worstE:E2}, angular momentum {worstH:E2}, chained vs single {worstChain:E2}");
        }

        [Fact]
        public void UniversalAndClassicalSolversAgree()
        {
            double worstR = 0, worstNu = 0;
            foreach (var (kind, el) in Cases(100))
            {
                GetBasis(el, out Double3 p, out Double3 q);
                for (int k = 0; k < 5; k++)
                {
                    double t = el.Epoch + (k - 2) * Interval(el) / 3;
                    StateVector s = el.StateAt(t);
                    double rU = s.Position.Length;
                    double rC = el.RadiusAt(t);
                    double nuU = Math.Atan2(Double3.Dot(s.Position, q), Double3.Dot(s.Position, p));
                    double nuC = el.TrueAnomalyAt(t);
                    worstR = Math.Max(worstR, Math.Abs(rU / rC - 1));
                    worstNu = Math.Max(worstNu, AngleDiff(nuU, nuC));
                    Assert.True(Math.Abs(rU / rC - 1) < 1e-13, $"{kind}: radius {rU:R} vs {rC:R}");
                    Assert.True(AngleDiff(nuU, nuC) < 1e-13, $"{kind}: true anomaly {nuU:R} vs {nuC:R}");
                    // Classical radius from ν agrees too (conic equation).
                    Assert.True(Math.Abs(el.RadiusAtTrueAnomaly(nuC) / rC - 1) < (kind == Kind.Hyperbolic1e6 ? 1e-9 : 1e-12), $"{kind}: conic radius");
                }
            }
            _out.WriteLine($"universal vs classical: radius {worstR:E2}, true anomaly {worstNu:E2} rad");
        }

        [Fact]
        public void StatePropagation_MatchesElementsPropagationAndIsReversible()
        {
            double worst = 0, worstBack = 0;
            foreach (var (kind, el) in Cases(40))
            {
                // Epoch 0, so that "epoch + dt" carries no UT rounding into the comparison.
                KeplerElements e0 = el.WithEpoch(0);
                StateVector s0 = e0.StateAt(0);
                double dt = Interval(el);
                StateVector fwd = UniversalPropagator.Propagate(s0, el.GravitationalParameter, dt);
                StateVector viaElements = e0.StateAt(dt);
                StateVector back = UniversalPropagator.Propagate(fwd, el.GravitationalParameter, -dt);
                double err = Math.Max(RelPos(viaElements, fwd), RelVel(viaElements, fwd));
                worst = Math.Max(worst, err);
                worstBack = Math.Max(worstBack, RelPos(s0, back));
                // Elliptic Δt from a state is limited by α = 2/r − v²/μ cancellation (≈ eps·a/r).
                Assert.True(err < 1e-11, $"{kind}: state vs elements {err:E2}");
                // e = 1e6 runs out to r ≈ 1e4·q; coming back amplifies the state's rounding by about that.
                double backTol = kind == Kind.Hyperbolic1e6 ? 1e-9 : 1e-12;
                Assert.True(RelPos(s0, back) < backTol, $"{kind}: reversibility {RelPos(s0, back):E2}");
            }
            _out.WriteLine($"state vs elements {worst:E2}, forward-back {worstBack:E2}");
        }

        [Fact]
        public void EllipticPropagationOverManyPeriods_ReducesModuloPeriod()
        {
            var el = new KeplerElements(700_000, 0.2, 0.3, 1, 2, 0.5, 0, KerbinMu);
            StateVector s0 = el.StateAt(0);
            StateVector s = UniversalPropagator.Propagate(s0, KerbinMu, 1000 * el.Period);
            Assert.True(RelPos(s0, s) < 1e-11);
        }

        private static void GetBasis(KeplerElements el, out Double3 p, out Double3 q)
        {
            el.GetPerifocalBasis(out p, out q, out _);
        }
    }
}
