using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using ProceduralGalaxies.Core.Browse;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Orbits;
using ProceduralGalaxies.Core.Sky;
using ProceduralGalaxies.Core.Tests.Orbits;
using ProceduralGalaxies.Core.Travel;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Travel
{
    public class ArrivalOrbitTests
    {
        private const double Mu = OrbitTestUtil.KerbolMu;
        private static readonly Vbid Home = HomeSystem.Id(0xC0FFEE);

        private static void AssertSameOrbit(KeplerElements a, KeplerElements b, double tol)
        {
            double dt = OrbitTestUtil.Interval(a);
            foreach (double t in new[] { a.Epoch, a.Epoch + dt, a.Epoch - 0.5 * dt })
            {
                StateVector sa = a.StateAt(t), sb = b.StateAt(t);
                Assert.True(OrbitTestUtil.RelPos(sa, sb) < tol, $"position {OrbitTestUtil.RelPos(sa, sb):E3} for {a}");
                Assert.True(OrbitTestUtil.RelVel(sa, sb) < tol, $"velocity {OrbitTestUtil.RelVel(sa, sb):E3} for {a}");
            }
        }

        [Fact]
        public void RoundTrip_ThroughKspValues_KeepsEveryOrbitButTheParabola()
        {
            int n = 0;
            foreach ((OrbitTestUtil.Kind kind, KeplerElements el) in OrbitTestUtil.Cases(6))
            {
                if (kind == OrbitTestUtil.Kind.Parabolic)
                {
                    Assert.Throws<ArgumentOutOfRangeException>(() => KspOrbitValues.FromElements(el));
                    continue;
                }
                KspOrbitValues v = KspOrbitValues.FromElements(el);
                Assert.Equal(el.IsHyperbolic, v.SemiMajorAxisM < 0);
                Assert.Equal(el.Eccentricity, v.Eccentricity);
                Assert.Equal(el.Epoch, v.EpochS);
                Assert.True(Math.Abs(v.PeriapsisM / el.PeriapsisRadius - 1) < 1e-14);
                AssertCanonical(v);
                double tol = kind == OrbitTestUtil.Kind.NearParabolic ? 1e-8 : 1e-11;
                AssertSameOrbit(el, v.ToElements(el.GravitationalParameter), tol);
                n++;
            }
            Assert.True(n >= 40);
        }

        [Theory]
        [InlineData(-0.3, -0.5, 7.0, 10.0)]
        [InlineData(2 * Math.PI - 0.3, 13.0, -20.0, -4.0)]
        [InlineData(Math.PI + 0.2, 0.0, 0.0, 3.5)]
        [InlineData(-Math.PI + 0.01, 6.2, 0.1, -3.2)]
        public void OddAngles_AreFoldedIntoKspRanges_WithoutMovingTheOrbit(double inc, double lan, double argPe, double m)
        {
            foreach (double e in new[] { 0.3, 1.7 })
            {
                var el = new KeplerElements(2e10, e, inc, lan, argPe, e < 1 ? m : m * 3, 5e8, Mu);
                KspOrbitValues v = KspOrbitValues.FromElements(el);
                AssertCanonical(v);
                if (e > 1) Assert.Equal(m * 3, v.MeanAnomalyAtEpochRad); // the hyperbolic anomaly is never wrapped
                AssertSameOrbit(el, v.ToElements(Mu), 1e-12);
            }
        }

        [Fact]
        public void NegativeZero_IsNotWritten()
        {
            KspOrbitValues v = KspOrbitValues.FromElements(new KeplerElements(1e9, 0.1, -0.0, -0.0, -0.0, 0, 0, Mu));
            Assert.Equal("0", v.ToValues(0).Single(kv => kv.Key == "INC").Value);
            Assert.Equal("0", v.ToValues(0).Single(kv => kv.Key == "LAN").Value);
            Assert.Equal("0", v.ToValues(0).Single(kv => kv.Key == "LPE").Value);
        }

        [Fact]
        public void SameConventionAsTheBodyOrbitsKspShows()
        {
            // KspMapper writes generated bodies in these units and BodyReskinner hands them to Orbit.SetOrbit; the Browse
            // readout turns them back the same way. An ellipse at epoch 0 must give exactly the same elements both ways.
            var el = new KeplerElements(3.1e10, 0.21, 0.4, 2.2, 5.1, -1.3, 0, Mu);
            KspOrbitValues v = KspOrbitValues.FromElements(el);
            var spec = new KspOrbitSpec(v.SemiMajorAxisM, v.Eccentricity, v.InclinationDeg, v.AscendingNodeDeg, v.ArgPeriapsisDeg,
                v.MeanAnomalyAtEpochRad, 0);
            Assert.Equal(BodyOrbit.From(spec, Mu, 2.6e8)!.Elements, v.ToElements(Mu));
            Assert.True(Math.Abs(v.InclinationDeg - 0.4 * 180 / Math.PI) < 1e-12);
            Assert.True(Math.Abs(v.AscendingNodeDeg - 2.2 * 180 / Math.PI) < 1e-12);
            Assert.True(Math.Abs(v.ArgPeriapsisDeg - 5.1 * 180 / Math.PI) < 1e-12);
            Assert.Equal(-1.3, v.MeanAnomalyAtEpochRad);
        }

        [Theory]
        [InlineData(1 + 1e-12)]
        [InlineData(1 - 1e-12)]
        [InlineData(1 + 2e-16)]
        public void EccentricityNearOne_KeepsThePeriapsis(double e)
        {
            var el = new KeplerElements(1.36e10, e, 0.1, 0.2, 0.3, 1e-6, 1e9, Mu);
            KspOrbitValues v = KspOrbitValues.FromElements(el);
            Assert.Equal(e > 1, v.IsHyperbolic);
            Assert.True(e > 1 ? v.SemiMajorAxisM < -1e20 : v.SemiMajorAxisM > 1e20);
            Assert.True(Math.Abs(v.PeriapsisM / 1.36e10 - 1) < 1e-15);
            KeplerElements back = v.ToElements(Mu);
            Assert.True(Math.Abs(back.PeriapsisRadius / 1.36e10 - 1) < 1e-15);
            StateVector a = el.StateAt(1e9 + 1e5), b = back.StateAt(1e9 + 1e5);
            Assert.True(OrbitTestUtil.RelPos(a, b) < 1e-9);
        }

        [Fact]
        public void ArrivalPlan_BecomesAHyperbolaEpochedAtArrival()
        {
            Double3 dir = new Double3(0.3, -0.8, 0.2).Normalized();
            ArrivalPlan plan = ArrivalAiming.Aim(Mu, 5_000, dir, 1.36e10, 5e11, 3.3e10);
            TripRoute route = TripRoute.Classify(Home, TripPlannerTests.DestId, new Vbid?[] { null }, 0);
            ArrivalOrbit orbit = ArrivalOrbit.FromPlan(plan, route);
            KspOrbitValues v = orbit.Values;

            Assert.Equal(ArrivalReference.ProxyStar, orbit.Reference);
            Assert.Equal(TripPlannerTests.DestId, orbit.ReferenceBody);
            Assert.Equal("ESCAPING", orbit.SituationName);
            Assert.True(v.SemiMajorAxisM < 0);
            Assert.Equal(plan.Elements.Eccentricity, v.Eccentricity);
            Assert.Equal(3.3e10, v.EpochS);
            Assert.True(v.MeanAnomalyAtEpochRad < 0, "inbound: before periapsis");
            Assert.True(Math.Abs(v.PeriapsisM / 1.36e10 - 1) < 1e-12);

            KeplerElements back = v.ToElements(Mu);
            StateVector entry = back.StateAt(plan.EntryUt);
            Assert.True(OrbitTestUtil.RelPos(plan.Entry, entry) < 1e-12);
            Assert.True(OrbitTestUtil.RelVel(plan.Entry, entry) < 1e-12);
            Assert.True(Math.Abs(back.StateAt(plan.PeriapsisUt).Position.Length / 1.36e10 - 1) < 1e-9);
            Assert.True(Math.Abs(back.ExcessVelocity / 5_000 - 1) < 1e-12);

            // A trip home names Kerbol.
            ArrivalOrbit home = ArrivalOrbit.FromPlan(plan, TripRoute.Classify(TripPlannerTests.DestId, Home, new Vbid?[] { TripPlannerTests.DestId }, -1));
            Assert.Equal(ArrivalReference.HomeStar, home.Reference);
            Assert.Equal(Home, home.ReferenceBody);
            Assert.Equal(v, home.Values);
            Assert.Throws<ArgumentException>(() => ArrivalOrbit.FromPlan(plan, TripRoute.Classify(Home, Home, new Vbid?[] { null }, 0)));
        }

        [Theory]
        [InlineData(1e-9)]
        [InlineData(1e-6)]
        [InlineData(1e-3)]
        public void HyperbolicAnomaly_NearPeriapsis_RoundTrips(double above)
        {
            const double q = 1.36e10;
            ArrivalPlan plan = ArrivalAiming.Aim(Mu, 5_000, Double3.UnitX, q, q * (1 + above), 7.7e9);
            KspOrbitValues v = ArrivalOrbit.FromPlan(plan, TripRoute.Classify(Home, TripPlannerTests.DestId, new Vbid?[] { null }, 0)).Values;
            Assert.True(v.MeanAnomalyAtEpochRad < 0 && v.MeanAnomalyAtEpochRad > -1e-1);
            KeplerElements back = v.ToElements(Mu);
            // Time to periapsis from KSP's values: −M/n.
            double ttp = -v.MeanAnomalyAtEpochRad / back.MeanMotion;
            Assert.True(Math.Abs(ttp - plan.TimeToPeriapsisS) <= 1e-9 * plan.TimeToPeriapsisS + 1e-6, $"{ttp} vs {plan.TimeToPeriapsisS}");
            StateVector entry = back.StateAt(plan.EntryUt);
            Assert.True(OrbitTestUtil.RelPos(plan.Entry, entry) < 1e-12);
            Assert.True(OrbitTestUtil.RelVel(plan.Entry, entry) < 1e-9);
        }

        [Fact]
        public void Values_AreWrittenInStockOrderAndReadBackBitExactUnderAnyCulture()
        {
            CultureInfo saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                ArrivalPlan plan = ArrivalAiming.Aim(Mu, 4_321.5, new Double3(-0.1, 0.7, -0.7), 1.1e10 + 1.0 / 3.0, 5e11, 1e11 / 3.0);
                KspOrbitValues v = KspOrbitValues.FromElements(plan.Elements);
                IReadOnlyList<KeyValuePair<string, string>> kv = v.ToValues(17);
                Assert.Equal(new[] { "SMA", "ECC", "INC", "LPE", "LAN", "MNA", "EPH", "REF" }, kv.Select(p => p.Key));
                Assert.Equal("17", kv[7].Value);
                Assert.DoesNotContain(kv, p => p.Value.Contains(","));
                Assert.StartsWith("-", kv[0].Value);

                var withStamp = new List<KeyValuePair<string, string>>(kv) { new KeyValuePair<string, string>("PG_BODY", "x") };
                Assert.True(KspOrbitValues.TryFromValues(withStamp, out KspOrbitValues back, out int refIndex, out string error), error);
                Assert.Equal(17, refIndex);
                AssertBits(v.SemiMajorAxisM, back.SemiMajorAxisM);
                AssertBits(v.Eccentricity, back.Eccentricity);
                AssertBits(v.InclinationDeg, back.InclinationDeg);
                AssertBits(v.ArgPeriapsisDeg, back.ArgPeriapsisDeg);
                AssertBits(v.AscendingNodeDeg, back.AscendingNodeDeg);
                AssertBits(v.MeanAnomalyAtEpochRad, back.MeanAnomalyAtEpochRad);
                AssertBits(v.EpochS, back.EpochS);
                Assert.Equal(v, back);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }

        [Theory]
        [InlineData("SMA", null)]
        [InlineData("ECC", "abc")]
        [InlineData("ECC", "1")]
        [InlineData("ECC", "-0.5")]
        [InlineData("SMA", "1e10")]
        [InlineData("MNA", "NaN")]
        [InlineData("EPH", "Infinity")]
        [InlineData("REF", "-1")]
        [InlineData("REF", "two")]
        public void TryFromValues_RejectsBadNodes(string key, string? value)
        {
            KspOrbitValues v = KspOrbitValues.FromElements(new KeplerElements(1e10, 1.4, 0.2, 0.3, 0.4, -2, 1e6, Mu));
            var list = v.ToValues(0).Where(p => p.Key != key).ToList();
            if (value != null) list.Add(new KeyValuePair<string, string>(key, value));
            Assert.False(KspOrbitValues.TryFromValues(list, out _, out _, out string error));
            Assert.NotEmpty(error);
        }

        [Fact]
        public void TryFromValues_RejectsDuplicatesAndNull()
        {
            KspOrbitValues v = KspOrbitValues.FromElements(new KeplerElements(1e10, 0.4, 0.2, 0.3, 0.4, -2, 1e6, Mu));
            var list = v.ToValues(0).ToList();
            list.Add(list[1]);
            Assert.False(KspOrbitValues.TryFromValues(list, out _, out _, out string error));
            Assert.Contains("Duplicate", error);
            Assert.False(KspOrbitValues.TryFromValues(null!, out _, out _, out _));
            Assert.Throws<ArgumentOutOfRangeException>(() => v.ToValues(-1));
        }

        private static void AssertCanonical(KspOrbitValues v)
        {
            Assert.InRange(v.InclinationDeg, 0, 180);
            Assert.True(v.AscendingNodeDeg >= 0 && v.AscendingNodeDeg < 360, "LAN " + v.AscendingNodeDeg);
            Assert.True(v.ArgPeriapsisDeg >= 0 && v.ArgPeriapsisDeg < 360, "LPE " + v.ArgPeriapsisDeg);
            if (!v.IsHyperbolic) Assert.InRange(v.MeanAnomalyAtEpochRad, -Math.PI, Math.PI);
        }

        private static void AssertBits(double expected, double actual) =>
            Assert.Equal(BitConverter.DoubleToInt64Bits(expected), BitConverter.DoubleToInt64Bits(actual));
    }
}
