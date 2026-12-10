using System;
using System.Collections.Generic;
using System.Linq;
using ProceduralGalaxies.Core.Flight;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Tracking;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Flight
{
    /// <summary>Flying plan step 4: flight records, the approach guard's rules, the re-anchor rules, drifter text.</summary>
    public class FlightStep4Tests
    {
        private const ulong Seed = 0x92678FBC1719A9CBUL;
        private static readonly Vbid G = new Vbid(Seed, new SectorCoord(420, 0, 0), 2);
        private static readonly Vbid L = new Vbid(Seed, new SectorCoord(420, 0, -2), 300);
        private const double C = FlightConstants.SpeedOfLight;
        private const double Soi = FlightConstants.StarSoiM;
        private static readonly double[] Rates = ApproachRules.StockWarpRates.ToArray();

        // ---------- flight records ----------

        [Fact]
        public void Record_RoundTripsBitExactly()
        {
            var r = new FlightRecord("0123456789abcdef0123456789abcdef", "Kerbal X", G, 1234567.8912345678, 9.87654321e12, FlightRecord.SourceDrive,
                "dev 30 1.25 -3.5 0.1");
            Assert.True(FlightRecord.TryRead(r.ToValues(), out FlightRecord? back));
            Assert.NotNull(back);
            Assert.Equal(r.VesselId, back!.VesselId);
            Assert.Equal(r.VesselName, back.VesselName);
            Assert.Equal(r.Star, back.Star);
            Assert.Equal(BitConverter.DoubleToInt64Bits(r.CreatedUt), BitConverter.DoubleToInt64Bits(back.CreatedUt));
            Assert.Equal(BitConverter.DoubleToInt64Bits(r.PlannedArrivalUt), BitConverter.DoubleToInt64Bits(back.PlannedArrivalUt));
            Assert.Equal(r.Source, back.Source);
            Assert.Equal(r.Drive, back.Drive);
        }

        [Fact]
        public void Record_WithoutArrivalOrDrive_ReadsBackAsNaNAndNull()
        {
            var r = new FlightRecord("aa", "Probe", L, 10);
            Assert.DoesNotContain(r.ToValues(), kv => kv.Key == "arrival" || kv.Key == "drive");
            Assert.True(FlightRecord.TryRead(r.ToValues(), out FlightRecord? back));
            Assert.True(double.IsNaN(back!.PlannedArrivalUt));
            Assert.Null(back.Drive);
            Assert.Equal(FlightRecord.SourcePoint, back.Source);
        }

        [Fact]
        public void Record_WithoutVesselOrStar_DoesNotRead()
        {
            var noStar = new List<KeyValuePair<string, string>> { new KeyValuePair<string, string>("vessel", "aa") };
            var badStar = new List<KeyValuePair<string, string>> { new KeyValuePair<string, string>("vessel", "aa"), new KeyValuePair<string, string>("star", "nonsense") };
            var noVessel = new List<KeyValuePair<string, string>> { new KeyValuePair<string, string>("star", G.ToString()) };
            Assert.False(FlightRecord.TryRead(noStar, out _));
            Assert.False(FlightRecord.TryRead(badStar, out _));
            Assert.False(FlightRecord.TryRead(noVessel, out _));
        }

        [Fact]
        public void Book_KeepsOneRecordPerVessel_AndListsKeptSystems()
        {
            var book = new FlightRecordBook();
            int rev = book.Revision;
            Assert.Null(book.Set(new FlightRecord("a", "Kerbal X", G, 0)));
            Assert.Null(book.Set(new FlightRecord("b", "Ship B", G, 1)));
            FlightRecord? old = book.Set(new FlightRecord("a", "Kerbal X", L, 2));
            Assert.NotNull(old);
            Assert.Equal(G, old!.Star);
            Assert.Equal(2, book.Count);
            Assert.True(book.Revision > rev);
            Assert.Equal(L, book.For("a")!.Star);
            Assert.Equal(new[] { "b" }, book.KeptBy(G).Select(r => r.VesselId));
            Assert.Empty(book.KeptBy(G, "b"));
            Assert.Equal(new[] { "a" }, book.KeptBy(L).Select(r => r.VesselId));
            Assert.Empty(book.KeptBy(null));

            List<FlightRecord> dropped = book.Prune(id => id == "a");
            Assert.Equal(new[] { "b" }, dropped.Select(r => r.VesselId));
            Assert.Null(book.For("b"));
            Assert.NotNull(book.Remove("a"));
            Assert.Null(book.Remove("a"));
            Assert.Equal(0, book.Count);
        }

        [Fact]
        public void KeptWarning_NamesTheShips()
        {
            Assert.Null(FlightText.KeptWarning(new string[0], "Ilos"));
            Assert.Equal("Kerbal X is flying to Ilos. If Ilos leaves KSP now, it loads again when Kerbal X gets near.",
                FlightText.KeptWarning(new[] { "Kerbal X" }, "Ilos"));
            Assert.Equal("Kerbal X and Ship B are flying to Ilos. If Ilos leaves KSP now, it loads again when one of them gets near.",
                FlightText.KeptWarning(new[] { "Kerbal X", "Ship B" }, "Ilos"));
            Assert.StartsWith("Kerbal X and 2 other ships are flying to Ilos.", FlightText.KeptWarning(new[] { "Kerbal X", "B", "C" }, "Ilos"));
        }

        [Fact]
        public void DrifterText_IsPlain()
        {
            Assert.Equal("Near Ilos", FlightText.NearStar("Ilos"));
            Assert.Equal("In deep space, 0.500 ly from Ilos", FlightText.DeepSpaceStatus("Ilos", 0.5 * FlightConstants.MetresPerLy));
            Assert.Equal("In deep space, 6,000.0 Gm from Ilos", FlightText.DeepSpaceStatus("Ilos", 6e12));
            Assert.Equal("not in KSP", TrackingText.StarTag(StarPlace.Space, double.NaN, 0, 21600, 9201600));
        }

        // ---------- the approach guard (FD7, FD12, FD22) ----------

        /// <summary>
        /// Flies a ship straight in at <paramref name="speed"/> from <paramref name="from"/>, starting at top warp, one guard
        /// check per physics step, until the guard stops it. Returns the stop decision, the distance there, and the largest
        /// step against what was left.
        /// </summary>
        private static (GuardDecision stop, double at, double worstShare, int steps) Fly(double from, double speed, bool loaded, bool drive)
        {
            double d = from;
            int rate = Rates.Length - 1;
            double worst = 0;
            for (int step = 0; step < 50_000_000; step++)
            {
                GuardDecision g = ApproachGuardRules.Decide(new GuardInput(d, speed, loaded, false, Soi, drive, rate, Rates));
                if (g.SetRateIndex >= 0) rate = g.SetRateIndex;
                if (g.Stage == GuardStage.LoadStar || g.Stage == GuardStage.StopAtSoi || g.Stage == GuardStage.Overshoot) return (g, d, worst, step);
                Assert.True(g.Stage == GuardStage.Watching || g.Stage == GuardStage.Throttling, g.ToString());
                double move = Rates[rate] * speed * ApproachRules.FrameSeconds;
                worst = Math.Max(worst, move / g.LeftM);
                d -= move;
            }
            throw new InvalidOperationException("never stopped");
        }

        [Theory]
        [InlineData(1.0)]
        [InlineData(30.0)]
        [InlineData(1000.0)]
        public void Guard_UnloadedStar_ThrottlesAndLoadsBeforeTheApproachRadius(double speedC)
        {
            double approach = ApproachRules.ApproachRadiusM(Soi);
            var (stop, at, worst, _) = Fly(1e17, speedC * C, false, true);
            Assert.Equal(GuardStage.LoadStar, stop.Stage);
            Assert.True(stop.Load && stop.Disengage && !stop.Convert);
            Assert.True(worst <= ApproachRules.StepShare * (1 + 1e-12), "a step covered " + worst + " of what was left");
            Assert.True(at >= approach, "stopped at " + at);
            // The stop is where even 1× would step past a tenth of what is left: within ten 1× steps of the radius.
            Assert.True(at - approach <= 10 * speedC * C * ApproachRules.FrameSeconds * 1.0001, "stopped " + (at - approach) + " m out");
        }

        [Theory]
        [InlineData(1.0)]
        [InlineData(30.0)]
        [InlineData(1000.0)]
        public void Guard_LoadedStarWithDrive_StopsAtTheSoiEdge(double speedC)
        {
            var (stop, at, worst, _) = Fly(4e13, speedC * C, true, true);
            Assert.Equal(GuardStage.StopAtSoi, stop.Stage);
            Assert.True(stop.Disengage && !stop.Load && !stop.Convert);
            Assert.True(worst <= ApproachRules.StepShare * (1 + 1e-12));
            Assert.True(at >= Soi && at - Soi <= 10 * speedC * C * ApproachRules.FrameSeconds * 1.0001, "stopped at " + at);
        }

        [Fact]
        public void Guard_LoadedStarWithoutDrive_LeavesItToStock()
        {
            GuardDecision g = ApproachGuardRules.Decide(new GuardInput(4.1e12, 3e3, true, false, Soi, false, 7, Rates));
            Assert.Equal(GuardStage.Idle, g.Stage);
            Assert.Equal(-1, g.SetRateIndex);
            // Just inside the edge: stock's own SOI change is due on its step; not an overshoot yet.
            g = ApproachGuardRules.Decide(new GuardInput(Soi * 0.995, 3e3, true, false, Soi, false, 7, Rates));
            Assert.Equal(GuardStage.Idle, g.Stage);
            g = ApproachGuardRules.Decide(new GuardInput(Soi * 0.5, 3e3, true, false, Soi, false, 7, Rates));
            Assert.Equal(GuardStage.Overshoot, g.Stage);
            Assert.True(g.Convert && !g.Load && !g.Disengage);
            Assert.Equal(0, g.SetRateIndex);
        }

        [Fact]
        public void Guard_LoadedStarTheRootIsNotOn_MovesTheRootAtTheApproachRadius()
        {
            double approach = ApproachRules.ApproachRadiusM(Soi);
            GuardDecision g = ApproachGuardRules.Decide(new GuardInput(approach * 0.999, 30 * C, true, false, Soi, true, 0, Rates, rootOnStar: false));
            Assert.Equal(GuardStage.LoadStar, g.Stage);
            Assert.True(g.Disengage && !g.Load && !g.Convert);
            // Once the root is on it, the same place is inside the watch zone of the SOI stop.
            g = ApproachGuardRules.Decide(new GuardInput(approach * 0.999, 30 * C, true, false, Soi, true, 0, Rates, rootOnStar: true));
            Assert.Equal(GuardStage.Watching, g.Stage);
        }

        [Fact]
        public void Guard_InsideAnUnloadedStarsSoi_IsAnOvershoot()
        {
            GuardDecision g = ApproachGuardRules.Decide(new GuardInput(2e12, 30 * C, false, false, Soi, true, 0, Rates));
            Assert.Equal(GuardStage.Overshoot, g.Stage);
            Assert.True(g.Load && g.Convert && g.Disengage);
            Assert.Equal(-1, g.SetRateIndex); // already at 1×
        }

        [Fact]
        public void Guard_InTheStarsSystem_HasArrived()
        {
            GuardDecision g = ApproachGuardRules.Decide(new GuardInput(1e9, 1e3, true, true, Soi, true, 3, Rates));
            Assert.Equal(GuardStage.Arrived, g.Stage);
            Assert.Equal(-1, g.SetRateIndex);
        }

        [Fact]
        public void Guard_NeverRaisesWarp_AndIgnoresNaN()
        {
            GuardDecision g = ApproachGuardRules.Decide(new GuardInput(1e17, 30 * C, false, false, Soi, true, 2, Rates));
            Assert.Equal(GuardStage.Watching, g.Stage);
            Assert.Equal(-1, g.SetRateIndex);
            Assert.Equal(GuardStage.Idle, ApproachGuardRules.Decide(new GuardInput(double.NaN, 1, false, false, Soi, false, 0, Rates)).Stage);
        }

        [Fact]
        public void Guard_SleepNeverCarriesTheShipIntoItsWatchRadius()
        {
            double v = 30 * C, top = Rates[Rates.Length - 1];
            double stop = ApproachRules.ApproachRadiusM(Soi);
            double watch = ApproachGuardRules.WatchRadiusM(stop, v, top);
            Assert.Equal(0, ApproachGuardRules.SleepSeconds(watch * 0.99, stop, v, top));
            Assert.True(double.IsPositiveInfinity(ApproachGuardRules.SleepSeconds(1e17, stop, 0, top)));
            foreach (double d in new[] { 1.01 * watch, 2 * watch, 1e16, 1e18 })
            {
                double s = ApproachGuardRules.SleepSeconds(d, stop, v, top);
                Assert.True(s > 0);
                // At top warp the ship covers v · rate metres per real second.
                Assert.True(d - v * top * s > watch, "slept into the watch radius from " + d);
            }
            // 4 ly out at 30 c (42 s of real time at 100 000×), the guard checks again after about 20 s, not every frame.
            Assert.True(ApproachGuardRules.SleepSeconds(4 * FlightConstants.MetresPerLy, stop, v, top) > 15);
        }

        [Fact]
        public void Guard_JudgesTheStepByTheRateInEffectDuringStocksGlide()
        {
            IReadOnlyList<double> rates = ApproachRules.StockWarpRates;
            // Stock has set 50x (index 3) but still glides down from 100,000x: judge by 100,000x (index 7).
            Assert.Equal(7, ApproachRules.EffectiveRateIndex(3, 100000, rates));
            Assert.Equal(6, ApproachRules.EffectiveRateIndex(3, 9000.5, rates));
            Assert.Equal(3, ApproachRules.EffectiveRateIndex(3, 50, rates));
            Assert.Equal(3, ApproachRules.EffectiveRateIndex(3, 49.99, rates)); // float noise
            Assert.Equal(5, ApproachRules.EffectiveRateIndex(5, 120, rates));   // gliding up: the index is already higher
            Assert.Equal(7, ApproachRules.EffectiveRateIndex(9, 1, rates));
            Assert.Equal(0, ApproachRules.EffectiveRateIndex(-1, 1, rates));

            // fly4 after the merge: G's SOI 1.8e13 m ahead at 30 c, stock's index 3 (50x), rate still 100,000x: the guard throttles.
            double c30 = 30 * 299792458.0;
            var gliding = new GuardInput(2.2e13, c30, true, false, FlightConstants.StarSoiM, true,
                ApproachRules.EffectiveRateIndex(3, 100000, rates), rates, ApproachRules.FrameSeconds, true);
            GuardDecision g = ApproachGuardRules.Decide(gliding);
            Assert.Equal(GuardStage.Throttling, g.Stage);
            Assert.True(g.SetRateIndex >= 0 && rates[g.SetRateIndex] * ApproachRules.FrameSeconds * c30 <= ApproachRules.StepShare * g.LeftM * 1.0001);
        }

        // ---------- re-anchor (FD18) ----------

        [Fact]
        public void Reanchor_OfferedInTheGapFarFromTheRoot()
        {
            Assert.False(ReanchorRules.Offer(true, 9e15));
            Assert.True(ReanchorRules.Offer(true, 1.1e16));
            Assert.False(ReanchorRules.Offer(false, 1e18));
            Assert.False(ReanchorRules.Auto(true, 2e16, 0));
            Assert.True(ReanchorRules.Auto(true, 2e16, 1));
            Assert.Equal(2.0, ReanchorRules.StepAtM(1e16));
            Assert.True(ReanchorRules.StepAtM(FlightConstants.RingRadiusM) < 0.002);
        }
    }
}
