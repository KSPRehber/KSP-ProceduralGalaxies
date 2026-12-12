using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Flight;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Flight
{
    /// <summary>
    /// The approach guard and the course look-ahead at BetterTimeWarpContinued's rates (docs/flying-plan.md step 5,
    /// "BetterTimeWarp", 2026-12-10): rate sets up to 1e7×, sets that do not ascend ("Slow-Mo"), a set switched while
    /// warping, and the look-ahead's 60 ly cap.
    /// </summary>
    public class BetterTimeWarpTests
    {
        private const double C = FlightConstants.SpeedOfLight;
        private const double Ly = FlightConstants.MetresPerLy;
        private const double Soi = FlightConstants.StarSoiM;
        private const double Frame = ApproachRules.FrameSeconds;

        private static readonly double[] Standard = { 1, 5, 10, 50, 100, 1000, 10000, 100000 };
        private static readonly double[] Five = { 1, 5, 25, 125, 1000, 10000, 100000, 1000000 };
        private static readonly double[] Hyper = { 1, 10, 100, 1000, 1e4, 1e5, 1e6, 1e7 };
        private static readonly double[] Physics4To12 = { 1, 4, 8, 12 };
        private static readonly double[] SlowMo = { 1, 0.5, 0.25, 0.1 };

        // ---------- rate lists in any order

        [Fact]
        public void TopAndIndexAtMost_ByValue_NotByPosition()
        {
            Assert.Equal(7, ApproachRules.TopIndex(Hyper));
            Assert.Equal(1e7, ApproachRules.TopRate(Hyper));
            Assert.Equal(0, ApproachRules.TopIndex(SlowMo));
            Assert.Equal(1, ApproachRules.TopRate(SlowMo));
            var shuffled = new double[] { 1, 1000, 10, 1e6, 100 };
            Assert.Equal(3, ApproachRules.TopIndex(shuffled));
            Assert.Equal(1, ApproachRules.IndexAtMost(shuffled, 5000));    // 1000
            Assert.Equal(4, ApproachRules.IndexAtMost(shuffled, 999));     // 100
            Assert.Equal(-1, ApproachRules.IndexAtMost(shuffled, 0.5));
            Assert.Equal(0, ApproachRules.IndexAtMost(SlowMo, 1000));      // 1x, not 0.1x
            Assert.Equal(3, ApproachRules.IndexAtMost(SlowMo, 0.2));
            Assert.Equal(0, ApproachRules.NormalIndex(SlowMo));
            Assert.Equal(0, ApproachRules.NormalIndex(Hyper));
            Assert.Equal(1, ApproachRules.NormalIndex(new double[] { 0.5, 1, 2 }));
        }

        [Fact]
        public void Throttle_AscendingLists_AsBefore()
        {
            // The old rule (highest index within the bound, from the top) for every ascending list.
            foreach (double[] rates in new[] { Standard, Five, Hyper, Physics4To12 })
                for (double d = 4e13; d < 1e18; d *= 1.37)
                    foreach (double v in new[] { 1e5, 3e7, 30 * C, 300 * C })
                    {
                        ThrottleDecision t = ApproachRules.Throttle(d, 4e13, v, rates);
                        int old = -1;
                        for (int i = rates.Length - 1; i >= 0; i--)
                            if (rates[i] * v * Frame <= ApproachRules.StepShare * (d - 4e13)) { old = i; break; }
                        Assert.Equal(old, t.RateIndex);
                    }
        }

        [Fact]
        public void Throttle_NeverPicksSlowMotion()
        {
            // Far out: 1x (index 0), not 0.1x (index 3, the last listed).
            ThrottleDecision far = ApproachRules.Throttle(1e16, 4e13, 30 * C, SlowMo);
            Assert.Equal(ThrottleAction.Warp, far.Action);
            Assert.Equal(0, far.RateIndex);
            Assert.Equal(1, far.Rate);
            // So close that 1x steps too far: a stop, not slow motion.
            ThrottleDecision near = ApproachRules.Throttle(4e13 + 1e9, 4e13, 30 * C, SlowMo);
            Assert.Equal(ThrottleAction.DropOut, near.Action);
        }

        [Fact]
        public void EffectiveRateIndex_AnyOrder()
        {
            Assert.Equal(2, ApproachRules.EffectiveRateIndex(2, 0.25, SlowMo));
            Assert.Equal(0, ApproachRules.EffectiveRateIndex(0, 1, SlowMo));
            // Gliding down from 1e7 to 1000 under Hyper: judged at the lowest listed rate at or above the rate in effect.
            Assert.Equal(7, ApproachRules.EffectiveRateIndex(3, 9.1e6, Hyper));
            Assert.Equal(6, ApproachRules.EffectiveRateIndex(3, 9e5, Hyper));
            // A rate in effect above every listed rate (Standard selected while at 1e7): the top index; GuardInput then
            // judges by the rate itself.
            Assert.Equal(7, ApproachRules.EffectiveRateIndex(7, 1e7, Standard));
        }

        // ---------- the guard by the rate in effect (a set switched to a slower one while warping)

        [Fact]
        public void Decide_RateInEffectAboveTheList_Throttles()
        {
            // Standard Warp selected while Hyper's 1e7x runs: stock keeps 1e7x under index 7 (which now lists 1e5x) until the
            // next key. 2 ly out at 30 c, 1e5x is allowed but 1e7x is not.
            double d = 2 * Ly;
            var blind = new GuardInput(d, 30 * C, false, false, Soi, true, 7, Standard);
            Assert.Equal(GuardStage.Watching, ApproachGuardRules.Decide(blind).Stage);
            var seen = new GuardInput(d, 30 * C, false, false, Soi, true, 7, Standard, rateInEffect: 1e7);
            Assert.Equal(1e7, seen.RateInEffect);
            GuardDecision g = ApproachGuardRules.Decide(seen);
            Assert.Equal(GuardStage.Throttling, g.Stage);
            Assert.Equal(7, g.SetRateIndex); // SetRate(7) forces the switch: 1e5x is assumed at once
            // Under Hyper itself, at 2 ly 1e7x is allowed (one step 1.8e15 m against 1.9e16 m left).
            Assert.Equal(GuardStage.Watching, ApproachGuardRules.Decide(new GuardInput(d, 30 * C, false, false, Soi, true, 7, Hyper, rateInEffect: 1e7)).Stage);
        }

        [Fact]
        public void Decide_SlowMotion_IsNeverRaisedToOneX()
        {
            double approach = ApproachRules.ApproachRadiusM(Soi);
            // At the approach radius in Slow-Mo's 0.25x: load the star, warp left alone.
            GuardDecision g = ApproachGuardRules.Decide(new GuardInput(approach * 0.999, 30 * C, false, false, Soi, true, 2, SlowMo, rateInEffect: 0.25));
            Assert.Equal(GuardStage.LoadStar, g.Stage);
            Assert.Equal(-1, g.SetRateIndex);
            // Far out at 0.25x: nothing to throttle (1x is allowed).
            Assert.Equal(GuardStage.Watching, ApproachGuardRules.Decide(new GuardInput(1e16, 30 * C, false, false, Soi, true, 2, SlowMo, rateInEffect: 0.25)).Stage);
            // Physics warp 12x at the stop: down to 1x.
            g = ApproachGuardRules.Decide(new GuardInput(approach * 0.999, 1e8, false, false, Soi, true, 3, Physics4To12, rateInEffect: 12));
            Assert.Equal(GuardStage.LoadStar, g.Stage);
            Assert.Equal(0, g.SetRateIndex);
        }

        // ---------- a set switched while the guard sleeps

        [Fact]
        public void WakeForRate_AboveTheSleepsTop()
        {
            Assert.True(ApproachGuardRules.WakeForRate(165259, 1e5));      // the first step of a glide to Hyper's 1e7x
            Assert.False(ApproachGuardRules.WakeForRate(100000.0078, 1e5)); // float noise
            Assert.False(ApproachGuardRules.WakeForRate(1e7, double.PositiveInfinity));
            Assert.True(ApproachGuardRules.WakeForRate(1000, 4));           // rails warp after a physics-warp sleep
        }

        [Fact]
        public void SleepForStandard_IsTooLongForHyper()
        {
            // Why the wake is needed: 1.2 ly out at 30 c the guard sleeps (a 1 s cap with a drive) for Standard's top; a warp
            // key under Hyper glides to 1e7x in that second and covers about 4.8 ly (in-game: passed the star, 2026-12-10).
            double stop = ApproachRules.ApproachRadiusM(Soi);
            double s = Math.Min(ApproachGuardRules.SleepSeconds(1.2 * Ly, stop, 30 * C, 1e5), 1.0);
            Assert.Equal(1.0, s);
            double glide = 30 * C * (1e5 * s + 0.5 * (1e7 - 1e5) * s * s); // the one-second linear glide
            Assert.True(glide > 1.2 * Ly);
            // Rails warp alone (0.1 c, 5e15 m): a 30 s sleep for Standard; at 1e7x the ship covers that in about 17 s.
            Assert.Equal(30.0, Math.Min(ApproachGuardRules.SleepSeconds(5e15, stop, 0.1 * C, 1e5), 30.0));
            Assert.True(5e15 / (0.1 * C * 1e7) < 30);
        }

        // ---------- the throttle's cost at BTW's rates (FD22: each tenfold tier about 1.8 s)

        [Fact]
        public void ThrottleTime_TopRateToOneX()
        {
            double stop = ApproachRules.ApproachRadiusM(Soi);
            double v = 30 * C;
            double Seconds(double[] rates)
            {
                double top = ApproachRules.TopRate(rates);
                double from = ApproachGuardRules.WatchRadiusM(stop, v, top) * 1.0000001;
                var sim = DriveMath.SimulateApproach(from, stop, v, rates);
                Assert.NotEqual(ThrottleAction.Warp, sim.how);
                return sim.realSeconds;
            }
            double standard = Seconds(Standard), five = Seconds(Five), hyper = Seconds(Hyper);
            Assert.InRange(standard, 6, 9);     // in game: 6.3 to 7.05 s
            Assert.True(five > standard && hyper > five);
            Assert.InRange(hyper, 10, 15);      // two more tenfold tiers than stock, each about 1.8 s
        }

        // ---------- the course look-ahead's cap (R19 at BTW's rates)

        [Fact]
        public void MaxRateCovered_WhereTheSixtyLyCapBinds()
        {
            Assert.InRange(CourseRules.MaxRateCovered(30 * C), 1.15e7, 1.25e7);   // Hyper's 1e7x is covered at 30 c
            Assert.InRange(CourseRules.MaxRateCovered(300 * C), 1.15e6, 1.25e6);  // not at 300 c
            Assert.True(double.IsPositiveInfinity(CourseRules.MaxRateCovered(0)));
            // At the cap the window is (just) the uncapped one; above it, cut short.
            foreach (double v in new[] { 3 * C, 30 * C, 300 * C, 3000 * C })
            {
                double cap = CourseRules.MaxRateCovered(v);
                double reach = FlightConstants.ApproachSoiMultiple * FlightConstants.CentralBlackHoleSoiM
                               + v * cap * (Frame / ApproachRules.StepShare + CourseRules.LookAheadSeconds);
                Assert.InRange(CourseRules.LookAheadM(v, cap), reach * 0.999999, reach * 1.000001);
                Assert.True(CourseRules.LookAheadM(v, cap * 2) < v * cap * 2 * (Frame / ApproachRules.StepShare + CourseRules.LookAheadSeconds));
            }
        }
    }
}
