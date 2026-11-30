using System;
using System.Collections.Generic;
using System.Linq;
using ProceduralGalaxies.Core.Orbits;
using Xunit;
using Xunit.Abstractions;
using static ProceduralGalaxies.Core.Tests.Orbits.OrbitTestUtil;

namespace ProceduralGalaxies.Core.Tests.Orbits
{
    public class RoundTripTests
    {
        private readonly ITestOutputHelper _out;
        public RoundTripTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void ElementsToStateToElements_RoundTrips()
        {
            var worst = new Dictionary<Kind, double[]>();
            foreach (var (kind, el) in Cases(200))
            {
                double t0 = el.Epoch + 1234.5;
                StateVector s1 = el.StateAt(t0);
                KeplerElements el2 = KeplerElements.FromState(s1, el.GravitationalParameter, t0);
                StateVector s2 = el2.StateAt(t0);

                // A second time far from the epoch checks that the timing (M, n) round-trips too.
                double t1 = t0 + Interval(el);
                StateVector s1b = el.StateAt(t1);
                StateVector s2b = el2.StateAt(t1);

                double qErr = Math.Abs(el2.PeriapsisRadius / el.PeriapsisRadius - 1);
                double eErr = Math.Abs(el2.Eccentricity - el.Eccentricity) / Math.Max(1, el.Eccentricity);
                double iErr = AngleDiff(el2.Inclination, el.Inclination);
                double posErr = Math.Max(RelPos(s1, s2), RelPos(s1b, s2b));
                double velErr = Math.Max(RelVel(s1, s2), RelVel(s1b, s2b));
                double angErr = 0;
                if (kind != Kind.Circular && kind != Kind.Equatorial && kind != Kind.NearCircular)
                {
                    angErr = Math.Max(AngleDiff(el2.LongitudeOfAscendingNode, el.LongitudeOfAscendingNode),
                        AngleDiff(el2.ArgumentOfPeriapsis, el.ArgumentOfPeriapsis));
                }
                if (kind == Kind.Equatorial)
                {
                    // Ω is fixed to 0 by convention; ω is then measured from +x.
                    Assert.Equal(0.0, el2.LongitudeOfAscendingNode);
                    angErr = AngleDiff(el2.ArgumentOfPeriapsis, el.ArgumentOfPeriapsis);
                }
                if (kind == Kind.Circular)
                    Assert.Equal(0.0, el2.ArgumentOfPeriapsis);

                var errs = new[] { qErr, eErr, iErr, angErr, posErr, velErr };
                if (!worst.TryGetValue(kind, out var w)) worst[kind] = w = new double[errs.Length];
                for (int k = 0; k < errs.Length; k++) w[k] = Math.Max(w[k], errs[k]);
            }

            foreach (var kv in worst)
                _out.WriteLine($"{kv.Key,-14} q {kv.Value[0]:E1} e {kv.Value[1]:E1} i {kv.Value[2]:E1} ang {kv.Value[3]:E1} pos {kv.Value[4]:E1} vel {kv.Value[5]:E1}");

            foreach (var kv in worst)
            {
                double[] w = kv.Value;
                // Measured worst cases are about 3e-14 (q, e, i, angles) and 1.3e-13 (states).
                // Angles of near-circular orbits are not compared: they are ill-conditioned (≈ eps/e).
                const double angTol = 1e-12;
                Assert.True(w[0] < 1e-12, $"{kv.Key}: q error {w[0]:E2}");
                Assert.True(w[1] < 1e-12, $"{kv.Key}: e error {w[1]:E2}");
                Assert.True(w[2] < 1e-12, $"{kv.Key}: i error {w[2]:E2}");
                Assert.True(w[3] < angTol, $"{kv.Key}: angle error {w[3]:E2}");
                Assert.True(w[4] < 1e-12, $"{kv.Key}: position error {w[4]:E2}");
                Assert.True(w[5] < 1e-12, $"{kv.Key}: velocity error {w[5]:E2}");
            }
        }

        [Fact]
        public void StateToElementsToState_RoundTripsForEquatorialAndCircularStates()
        {
            const double mu = KerbinMu;
            var states = new List<StateVector>
            {
                new StateVector(new Double3(700_000, 0, 0), new Double3(0, Math.Sqrt(mu / 700_000), 0)),            // circular prograde equatorial
                new StateVector(new Double3(0, 700_000, 0), new Double3(Math.Sqrt(mu / 700_000), 0, 0)),            // circular retrograde equatorial
                new StateVector(new Double3(-500_000, 400_000, 0), new Double3(-1500, -2000, 0)),                   // eccentric equatorial
                new StateVector(new Double3(0, 0, 900_000), new Double3(0, Math.Sqrt(mu / 900_000), 0)),            // circular polar
                new StateVector(new Double3(800_000, 1, -3), new Double3(0.001, 3000, 1e-9)),                       // nearly equatorial
            };
            foreach (StateVector s in states)
            {
                KeplerElements el = KeplerElements.FromState(s, mu, 50);
                StateVector back = el.StateAt(50);
                Assert.True(RelPos(s, back) < 1e-13, $"{s}: pos {RelPos(s, back):E2}");
                Assert.True(RelVel(s, back) < 1e-13, $"{s}: vel {RelVel(s, back):E2}");
                StateVector later = el.StateAt(5050);
                StateVector direct = UniversalPropagator.Propagate(s, mu, 5000);
                Assert.True(RelPos(direct, later) < 1e-11);
            }
            // Retrograde equatorial: i = π, Ω = 0 by convention.
            KeplerElements retro = KeplerElements.FromState(states[1], mu, 0);
            Assert.Equal(Math.PI, retro.Inclination, 12);
            Assert.Equal(0.0, retro.LongitudeOfAscendingNode);
        }
    }
}
