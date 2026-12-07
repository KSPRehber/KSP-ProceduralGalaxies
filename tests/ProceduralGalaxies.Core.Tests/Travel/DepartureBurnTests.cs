using System;
using ProceduralGalaxies.Core.Orbits;
using ProceduralGalaxies.Core.Tests.Orbits;
using ProceduralGalaxies.Core.Travel;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Travel
{
    /// <summary>P4 step 6: the escape burn before a cruise and the capture burn after a trip.</summary>
    public class DepartureBurnTests
    {
        private const double MuK = OrbitTestUtil.KerbinMu, MuS = OrbitTestUtil.KerbolMu;
        private const double KerbinSoi = 84_159_286;
        private static readonly KeplerElements Kerbin = KeplerElements.FromSemiMajorAxis(OrbitTestUtil.KerbinSma, 0, 0, 0, 0, Math.PI, 0, MuS);

        private static KeplerElements Circular(double r, double mu, double inc = 0, double m0 = 0) =>
            KeplerElements.FromSemiMajorAxis(r, 0, inc, 0, 0, m0, 0, mu);

        [Fact]
        public void FromKerbinOrbit_JustEscapingKerbol_IsAbout2740()
        {
            const double r0 = 680_000;
            ManeuverBurn b = DepartureBurns.EscapeFromPlanet(Circular(r0, MuK), Kerbin, 1000, 0)!;
            double vPlanet = Math.Sqrt(MuS / OrbitTestUtil.KerbinSma);
            double vInfP = Math.Sqrt(2 * MuS / OrbitTestUtil.KerbinSma) - vPlanet;
            double want = Math.Sqrt(vInfP * vInfP + 2 * MuK / r0) - Math.Sqrt(MuK / r0);
            Assert.InRange(want, 2735, 2745);                         // the plan's check value, about 2.74 km/s
            Assert.Equal(want, b.DeltaVMps, 6);
            Assert.False(b.Retrograde);
            Assert.True(b.BurnUt >= 1000 + DepartureBurns.DefaultMinLeadS);
            Assert.True(b.AimErrorDeg < 0.05, "asymptote " + b.AimErrorDeg + " deg from the planet's motion");
        }

        [Fact]
        public void FromKerbinOrbit_LeavesKerbolOnAnEscapeOrbit_PatchedConics()
        {
            KeplerElements vessel = Circular(700_000, MuK, inc: 0.05, m0: 1.0);
            ManeuverBurn b = DepartureBurns.EscapeFromPlanet(vessel, Kerbin, 5000, 500)!;
            // Coast out of Kerbin's sphere of influence, then look at the orbit about Kerbol.
            KeplerElements hyper = KeplerElements.FromState(b.After, MuK, b.BurnUt);
            Assert.True(hyper.IsHyperbolic);
            double tExit = b.BurnUt + OrbitTiming.TimeToRadius(hyper, b.BurnUt, KerbinSoi);
            StateVector rel = hyper.StateAt(tExit);
            StateVector planet = Kerbin.StateAt(tExit);
            var helio = new StateVector(planet.Position + rel.Position, planet.Velocity + rel.Velocity);
            KeplerElements sun = KeplerElements.FromState(helio, MuS, tExit);
            Assert.True(sun.IsHyperbolic, "e about Kerbol " + sun.Eccentricity);
            Assert.InRange(sun.ExcessVelocity, 300, 700);             // about the 500 m/s asked for (finite SOI, small plane offset)
        }

        [Fact]
        public void AboutTheStar_NoDirection_BurnsAtPeriapsis()
        {
            KeplerElements orbit = KeplerElements.FromSemiMajorAxis(2e10, 0.3, 0.2, 1.0, 2.0, 2.5, 0, MuS);
            ManeuverBurn b = DepartureBurns.Escape(orbit, 0, 1000, null, 0)!;
            Assert.Equal(0, OrbitTiming.TimeToPeriapsis(orbit, b.BurnUt), 3); // (mod one period)
            double rp = orbit.PeriapsisRadius, vp = Math.Sqrt(MuS * (1 + 0.3) / rp);
            Assert.Equal(Math.Sqrt(1000.0 * 1000 + 2 * MuS / rp) - vp, b.DeltaVMps, 6);
            Assert.Equal(1000, KeplerElements.FromState(b.After, MuS, b.BurnUt).ExcessVelocity, 6);
            Assert.True(double.IsNaN(b.AimErrorDeg));
        }

        [Fact]
        public void AboutTheStar_Circular_AimsTheAsymptote()
        {
            KeplerElements orbit = Circular(3e10, MuS);
            foreach (double angleDeg in new[] { 0.0, 73.0, 181.0, 300.0 })
            {
                double a = angleDeg * Math.PI / 180;
                var dir = new Double3(Math.Cos(a), Math.Sin(a), 0.4); // out of the plane too: only its in-plane part can be met
                ManeuverBurn b = DepartureBurns.Escape(orbit, 0, 2000, dir)!;
                var inPlane = new Double3(dir.X, dir.Y, 0);
                double err = Math.Acos(Double3.Dot(b.Asymptote, inPlane) / inPlane.Length) * 180 / Math.PI;
                Assert.True(err < 0.01, angleDeg + " deg: asymptote " + err + " deg from the in-plane direction");
            }
        }

        [Fact]
        public void OpenOrbit_NoEscapeBurn_AndTheLeadTimeIsKept()
        {
            KeplerElements open = KeplerElements.FromSemiMajorAxis(-1e7, 1.5, 0, 0, 0, 0.1, 0, MuK);
            Assert.Null(DepartureBurns.Escape(open, 0, 100, null));
            KeplerElements orbit = Circular(680_000, MuK);
            // Periapsis of a circular orbit is at ν = 0 (m0 = 0 at t = 0): asked at t = 0, the burn moves to the next orbit.
            ManeuverBurn b = DepartureBurns.Escape(orbit, 0, 100, null, 60)!;
            Assert.Equal(orbit.Period, b.BurnUt, 3);
        }

        [Fact]
        public void Capture_MatchesTheArrivalPlan_AndCircularizes()
        {
            ArrivalPlan plan = ArrivalAiming.Aim(MuS, 5_000, new Double3(0.3, -0.8, 0.2), 1.36e10, 2e11, 1e7);
            ManeuverBurn c = DepartureBurns.Capture(plan.Elements, plan.EntryUt)!;
            Assert.True(c.Retrograde);
            Assert.True(Math.Abs(c.DeltaVMps / plan.CaptureDeltaVMps - 1) < 1e-9, c.DeltaVMps + " vs " + plan.CaptureDeltaVMps);
            Assert.True(Math.Abs(c.BurnUt / plan.PeriapsisUt - 1) < 1e-12);
            Assert.True(KeplerElements.FromState(c.After, MuS, c.BurnUt).Eccentricity < 1e-6);
            // Periapsis behind on an open orbit: nothing to capture.
            Assert.Null(DepartureBurns.Capture(plan.Elements, plan.PeriapsisUt + 1000));
        }
    }
}
