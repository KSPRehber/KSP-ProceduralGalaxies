using System;
using System.Collections.Generic;
using System.Linq;
using ProceduralGalaxies.Core.Flight;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Flight
{
    /// <summary>
    /// R40 (a drive's speed raised between two physics steps) and R41 (the drive card's real time with the guard's slow-down),
    /// docs/flying-plan.md step 5, "BetterTimeWarp", results 2026-12-16.
    /// </summary>
    public class DriveRaiseAndCardTests
    {
        private const double C = FlightConstants.SpeedOfLight;
        private const double Ly = FlightConstants.MetresPerLy;
        private const double Soi = FlightConstants.StarSoiM;
        private const double Frame = ApproachRules.FrameSeconds;
        private static readonly double Stop = ApproachRules.ApproachRadiusM(Soi);

        private static readonly double[] Standard = { 1, 5, 10, 50, 100, 1000, 10000, 100000 };
        private static readonly double[] Five = { 1, 5, 25, 125, 1000, 10000, 100000, 1000000 };
        private static readonly double[] Hyper = { 1, 10, 100, 1000, 1e4, 1e5, 1e6, 1e7 };

        /// <summary>Sets a player could make: steep, sparse, far above Hyper, and in no order.</summary>
        private static readonly double[][] Custom =
        {
            new double[] { 1, 100, 1e4, 1e6, 1e8, 1e9, 1e10, 1e11 },
            new double[] { 1, 1e4, 1e8, 2, 3, 4, 5, 6 },
            new double[] { 1e9, 1, 1e3, 1e6, 7, 50, 5e5, 2e7 },
        };

        private static IEnumerable<double[]> AllSets() => new[] { Standard, Five, Hyper }.Concat(Custom);

        // ---------- R40: the guard decides again before the step when the speed rose

        [Fact]
        public void RecheckBeforeStep_OnARiseOnly()
        {
            Assert.True(ApproachGuardRules.RecheckBeforeStep(30 * C, 0.3 * C));
            Assert.True(ApproachGuardRules.RecheckBeforeStep(1.02 * C, C));
            Assert.False(ApproachGuardRules.RecheckBeforeStep(1.005 * C, C));      // within RecheckRise
            Assert.False(ApproachGuardRules.RecheckBeforeStep(C, C));               // a steady speed: no extra check
            Assert.False(ApproachGuardRules.RecheckBeforeStep(0.3 * C, 30 * C));    // a fall: the old limit is stricter
            Assert.True(ApproachGuardRules.RecheckBeforeStep(30 * C, 0));           // engaged from rest
            Assert.False(ApproachGuardRules.RecheckBeforeStep(30 * C, double.NaN)); // no decision to protect
            Assert.False(ApproachGuardRules.RecheckBeforeStep(double.NaN, C));
        }

        /// <summary>
        /// One physics step with a raise before it, as the plugin runs it: the late check (at the speed before the raise)
        /// sets the warp; the drive's speed is raised k-fold between the steps; with <paramref name="recheck"/> the pre-step
        /// check decides again at the new speed; then the step. The rate kept is never above the one in effect (the guard
        /// lowers warp, it does not raise it). Returns the step's length against what was left to the approach radius, or
        /// NaN when the guard stopped the ship instead of stepping (LoadStar at the approach radius).
        /// </summary>
        private static double RaiseStep(double[] rates, double leftM, double v0, double k, bool recheck, out double rateUsed)
        {
            int index = ApproachRules.TopIndex(rates);
            rateUsed = rates[index];
            if (!Decide(rates, leftM, v0, ref index)) return double.NaN;
            double v = v0 * k;
            if (recheck && ApproachGuardRules.RecheckBeforeStep(v, v0) && !Decide(rates, leftM, v, ref index)) return double.NaN;
            rateUsed = rates[index];
            return rateUsed * v * Frame / leftM;
        }

        /// <summary>The guard's decision at the stop's distance plus <paramref name="leftM"/>: false for a stop, else the index lowered as the plugin does.</summary>
        private static bool Decide(double[] rates, double leftM, double v, ref int index)
        {
            GuardDecision g = ApproachGuardRules.Decide(new GuardInput(Stop + leftM, v, false, false, Soi, true, index, rates));
            if (g.Stage == GuardStage.LoadStar || g.Stage == GuardStage.Overshoot) return false;
            if (g.Stage == GuardStage.Throttling && rates[g.SetRateIndex] < rates[index]) index = g.SetRateIndex;
            return true;
        }

        private static IEnumerable<double> LeftGrid()
        {
            for (double e = 8; e <= 18.0001; e += 0.025) yield return Math.Pow(10, e);
        }

        [Fact]
        public void RaiseBetweenSteps_WithoutTheRecheck_PassesTheStar()
        {
            // R40 as measured (btw.py r32, k30u, 2026-12-12 and 2026-12-16): 0.3 c, raised 30-fold between steps at the worst
            // moment for Hyper's 1e7x (its step a tenth of what is left, 1.8e14 m): the step moved 5.4e14 m, past the star.
            double worst = 1e7 * 0.3 * C * Frame / ApproachRules.StepShare;
            Assert.InRange(worst, 1.79e14, 1.81e14);
            double share = RaiseStep(Hyper, worst * 1.0001, 0.3 * C, 30, recheck: false, out double rate);
            Assert.Equal(1e7, rate);
            Assert.True(share * worst > worst + Stop);          // beyond the star's centre: through its SOI
            // Passing the star needs about 12x at Hyper, 32x at Five, 230x at Standard (0.3 c).
            double Needed(double[] rates)
            {
                double l = ApproachRules.TopRate(rates) * 0.3 * C * Frame / ApproachRules.StepShare * 1.0001;
                for (double k = 1; k < 1e4; k *= 1.01)
                    if (RaiseStep(rates, l, 0.3 * C, k, false, out _) * l > l + Stop) return k;
                return double.NaN;
            }
            Assert.InRange(Needed(Hyper), 12, 13);
            Assert.InRange(Needed(Five), 31, 33);
            Assert.InRange(Needed(Standard), 225, 235);
        }

        [Fact]
        public void RaiseBetweenSteps_WithTheRecheck_StaysUnderATenth_AtAnyRateSet()
        {
            // Every set, speeds from 0.01 c to 30 c, raises up to 10,000-fold, at every distance from 1e8 m to 1e18 m
            // (about 100 ly) outside the approach radius: the step after the raise is judged at the new speed.
            int stepped = 0, stopped = 0;
            foreach (double[] rates in AllSets())
            foreach (double v0 in new[] { 0.01 * C, 0.3 * C, 30 * C })
            foreach (double k in new[] { 1.02, 2, 10, 12, 30, 100, 230, 1000, 1e4 })
            foreach (double left in LeftGrid())
            {
                double share = RaiseStep(rates, left, v0, k, recheck: true, out _);
                if (double.IsNaN(share))
                {
                    stopped++;
                    continue;
                }
                stepped++;
                Assert.True(share <= ApproachRules.StepShare * (1 + 1e-12),
                    $"rates [{string.Join(",", rates)}], {v0 / C} c x{k}, {left:E3} m left: step {share:F4} of it");
            }
            Assert.True(stepped > 10000 && stopped > 100);
        }

        [Fact]
        public void RaiseBetweenSteps_WithTheRecheck_TheWholeApproach()
        {
            // From well outside the top rate's reach, a 30-fold raise while each tier is in effect near its end (within one and a
            // half times its reach), then the guard every step to the stop: no step over a tenth of what is left, and the ship
            // stops outside the approach radius.
            foreach (double[] rates in new[] { Standard, Five, Hyper, Custom[0] })
            foreach (double tier in rates.Where(r => r >= 1))
            {
                double v0 = 0.3 * C, k = 30;
                double raiseAt = 1.5 * tier * v0 * Frame / ApproachRules.StepShare;
                double left = Math.Max(raiseAt * 3, ApproachGuardRules.WatchRadiusM(Stop, v0, ApproachRules.TopRate(rates)) - Stop + 1e6);
                int index = ApproachRules.TopIndex(rates);
                double v = v0, worst = 0;
                bool raised = false, stoppedOutside = false;
                for (int i = 0; i < 200000; i++)
                {
                    if (!Decide(rates, left, v, ref index))
                    {
                        stoppedOutside = left > 0;
                        break;
                    }
                    if (!raised && left <= raiseAt)
                    {
                        raised = true;
                        double judged = v;
                        v *= k;
                        if (ApproachGuardRules.RecheckBeforeStep(v, judged) && !Decide(rates, left, v, ref index))
                        {
                            stoppedOutside = left > 0;
                            break;
                        }
                    }
                    double step = rates[index] * v * Frame;
                    worst = Math.Max(worst, step / left);
                    left -= step;
                }
                Assert.True(raised, $"tier {tier}");
                Assert.True(stoppedOutside, $"tier {tier}: stopped at {left:E3} m");
                Assert.True(worst <= ApproachRules.StepShare * (1 + 1e-12), $"tier {tier} of [{string.Join(",", rates)}]: worst {worst:F4}");
            }
        }

        [Fact]
        public void TheRecheck_LeavesWarpAtFullRate_FarFromTheStar()
        {
            // Ordinary warp with no star near: a raise far out changes nothing (the top rate is still within a tenth at the
            // new speed), and a steady speed never asks for a check at all.
            foreach (double[] rates in AllSets())
            {
                double top = ApproachRules.TopRate(rates);
                double v = 30 * C;
                double far = ApproachGuardRules.WatchRadiusM(Stop, v, top) - Stop;
                double share = RaiseStep(rates, far * 1.01, 0.3 * C, 100, recheck: true, out double rate);
                Assert.Equal(top, rate);
                Assert.True(share <= ApproachRules.StepShare);
            }
            Assert.False(ApproachGuardRules.RecheckBeforeStep(30 * C, 30 * C));
        }

        // ---------- R41: the real time with the guard's slow-down

        [Fact]
        public void RealSecondsToStop_IsTheThrottleStepForStep()
        {
            // The closed form counts the same steps as the frame-by-frame throttle (DriveMath.SimulateApproach).
            foreach (double[] rates in new[] { Standard, Five, Hyper })
            foreach (double v in new[] { 0.3 * C, 30 * C })
            foreach (double reach in new[] { 0.3, 1.0, 1.5, 4.0 })
            {
                double top = ApproachRules.TopRate(rates);
                // Off the tiers' edges by a part of a step: exactly on one (a whole number of 1x steps from the stop), rounding
                // decides whether the higher rate takes one more step, and either answer is the throttle's.
                double left = (ApproachGuardRules.WatchRadiusM(Stop, v, top) - Stop) * reach + 0.37 * v * Frame;
                var sim = DriveMath.SimulateApproach(Stop + left, Stop, v, rates);
                double closed = DriveMath.RealSecondsToStop(left, v, top, rates);
                Assert.InRange(closed, sim.realSeconds - 1e-9, sim.realSeconds + 1e-9);
            }
        }

        [Fact]
        public void SlowDown_ThePlansNumbers()
        {
            // R41: a 1.2 ly leg at 30 c reads 0.13 s at Hyper's 1e7x and takes about 10 s (the guard throttles from the start:
            // its reach at 1e7x and 30 c is 1.9 ly).
            double v = 30 * C, leg = 1.2 * Ly;
            Assert.InRange(leg / (v * 1e7), 0.12, 0.14);
            Assert.InRange(DriveMath.RealSecondsToStop(leg, v, 1e7, Hyper), 9, 13);
            // From far out, the slow-down from each set's top rate (in game: 10-12 s Hyper, 8 s Five, 6-7 s Standard).
            double far = 100 * Ly;
            double hyper = DriveMath.SlowDownSeconds(far, v, 1e7, Hyper);
            double five = DriveMath.SlowDownSeconds(far, v, 1e6, Five);
            double standard = DriveMath.SlowDownSeconds(far, v, 1e5, Standard);
            Assert.InRange(hyper, 10, 13);
            Assert.InRange(five, 7, 10);
            Assert.InRange(standard, 5.5, 8);
            Assert.Equal(far / (v * 1e7) + hyper, DriveMath.RealSecondsToStop(far, v, 1e7, Hyper), 6);
            // The cruise itself is counted whole: 100 ly at 1x is 1.05e8 s, with no slow-down to speak of.
            Assert.InRange(DriveMath.RealSecondsToStop(far, v, 1, Hyper), 1.05e8, 1.06e8);
            Assert.True(DriveMath.SlowDownSeconds(far, v, 1, Hyper) < 1);
        }

        [Fact]
        public void SlowDown_UsesOnlyTheRatesAtOrBelowTheRateInEffect()
        {
            double v = 30 * C, far = 100 * Ly;
            // Hyper's list at 100,000x in effect: the same slow-down as Standard's from 100,000x, about (5 tiers + 1x).
            double a = DriveMath.SlowDownSeconds(far, v, 1e5, Hyper);
            Assert.InRange(a, 5, 8);
            // A rate in effect that no listed rate matches (a slower set picked while warping: 1e7x kept under Standard).
            double b = DriveMath.SlowDownSeconds(far, v, 1e7, Standard);
            Assert.True(b > DriveMath.SlowDownSeconds(far, v, 1e5, Standard));
            // Slow motion and nonsense: the rate in effect counts as 1x.
            Assert.True(DriveMath.SlowDownSeconds(far, v, 0.25, new double[] { 1, 0.5, 0.25, 0.1 }) < 1);
            Assert.True(double.IsPositiveInfinity(DriveMath.RealSecondsToStop(far, 0, 1e7, Hyper)));
            Assert.Equal(0, DriveMath.RealSecondsToStop(0, v, 1e7, Hyper));
            Assert.True(double.IsNaN(DriveMath.RealSecondsToStop(double.NaN, v, 1e7, Hyper)));
        }

        [Fact]
        public void Card_CountsTheSlowDown_AndSaysSo()
        {
            // The R41 leg: 1.2 ly to an unloaded star at 30 c under Hyper at 1e7x.
            DriveCard c = DriveCard.For(1.2 * Ly + Stop, Soi, starReady: false, inStarSystem: false, speedC: 30, topSpeedC: 30, warpRate: 1e7, warpRates: Hyper);
            Assert.InRange(c.RealSecondsNow, 9, 13);
            Assert.InRange(c.SlowDownSecondsNow, 9, 13);
            Assert.Equal(c.RealSecondsNow, c.RealSecondsTop, 9);
            string text = DriveText.Arrival(c.GameSecondsNow, c.RealSecondsNow, c.WarpRate, c.SlowDownSecondsNow);
            Assert.StartsWith("58d ", text);   // 1.2 ly at 30 c: 1.26e6 s of game time
            Assert.Matches(@"\((9|1[0-3])s real at 10,000,000×, (9|1[0-3])s of it slowing down\)$", text);
            // A slow-down under a second is not named (1x, or physics warp near nothing).
            DriveCard one = DriveCard.For(1.2 * Ly + Stop, Soi, false, false, 30, 30, 1, Hyper);
            Assert.True(one.SlowDownSecondsNow < 1);
            Assert.DoesNotContain("slowing", DriveText.Arrival(one.GameSecondsNow, one.RealSecondsNow, one.WarpRate, one.SlowDownSecondsNow));
            // The old form stands without a slow-down, and the parts never contradict each other once rounded.
            Assert.Equal("1h 0m 0s (1m 0s real at 60×)", DriveText.Arrival(3600, 60, 60));
            Assert.Equal("1h 0m 0s (12s real at 10,000,000×, 12s of it slowing down)", DriveText.Arrival(3600, 11.6, 1e7, 11.7));
            Assert.Equal("1h 0m 0s (44s real at 100,000×, 7s of it slowing down)", DriveText.Arrival(3600, 43.9, 1e5, 6.6));
            // Top speed unknown: no slow-down either.
            DriveCard unknown = DriveCard.For(Ly, Soi, true, false, 30, -1, 1e7, Hyper);
            Assert.True(double.IsNaN(unknown.RealSecondsTop) && double.IsNaN(unknown.SlowDownSecondsTop));
            Assert.Equal("-", DriveText.Arrival(unknown.GameSecondsTop, unknown.RealSecondsTop, unknown.WarpRate, unknown.SlowDownSecondsTop));
        }
    }
}
