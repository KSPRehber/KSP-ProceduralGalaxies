using System;
using System.Collections.Generic;
using System.Linq;
using ProceduralGalaxies.Core.Flight;
using ProceduralGalaxies.Core.Travel;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Flight
{
    /// <summary>Flying plan step 5a: the drive card's numbers, the guard's once-per-approach SOI stop, the gate row, the saved cruise.</summary>
    public class FlightStep5Tests
    {
        private const double C = FlightConstants.SpeedOfLight;
        private const double Ly = FlightConstants.MetresPerLy;
        private const double Soi = FlightConstants.StarSoiM;
        private static readonly double[] Rates = ApproachRules.StockWarpRates.ToArray();

        // ---------- the drive card

        [Fact]
        public void Card_ReadyStar_DropsOutAtTheSoiEdge()
        {
            DriveCard card = DriveCard.For(3.5 * Ly, Soi, starReady: true, inStarSystem: false, speedC: 30, topSpeedC: 30, warpRate: 100_000);
            Assert.Equal(DropOutKind.SoiEdge, card.Kind);
            Assert.Equal(Soi, card.StopRadiusM);
            Assert.Equal(3.5 * Ly - Soi, card.ToDropOutM, 6);
            double game = (3.5 * Ly - Soi) / (30 * C);
            Assert.Equal(game, card.GameSecondsNow, 6);
            Assert.Equal(game, card.GameSecondsTop, 6);
            // R41: the real time counts the guard's slow-down from 100,000x (stock's rates when none are given): about 6.5 s.
            Assert.InRange(card.SlowDownSecondsNow, 5.5, 8);
            Assert.Equal(game / 100_000 + card.SlowDownSecondsNow, card.RealSecondsNow, 6);
        }

        [Fact]
        public void Card_UnloadedStar_DropsOutAtTheApproachRadius()
        {
            DriveCard card = DriveCard.For(100 * Ly, Soi, starReady: false, inStarSystem: false, speedC: 0, topSpeedC: 30, warpRate: 1);
            Assert.Equal(DropOutKind.ApproachRadius, card.Kind);
            Assert.Equal(ApproachRules.ApproachRadiusM(Soi), card.StopRadiusM);
            Assert.True(double.IsPositiveInfinity(card.GameSecondsNow));
            Assert.Equal(100 * Ly - 10 * Soi, card.GameSecondsTop * 30 * C, 0);
            // 100 ly at 30 c: 3.33 years of game time; 1.05e8 s at 1x real time.
            Assert.InRange(card.RealSecondsTop, 1.05e8, 1.06e8);
        }

        [Fact]
        public void Card_Inside_InSystem_OrUnknown()
        {
            Assert.Equal(0, DriveCard.For(Soi * 0.5, Soi, true, false, 30, 30, 1).GameSecondsNow);
            Assert.Equal(DropOutKind.None, DriveCard.For(1e9, Soi, true, true, 30, 30, 1).Kind);
            Assert.Equal(DropOutKind.None, DriveCard.For(double.NaN, Soi, true, false, 30, 30, 1).Kind);
            Assert.True(double.IsNaN(DriveCard.For(Ly, Soi, true, false, 30, -1, 1).GameSecondsTop));
            Assert.Equal(1, DriveCard.For(Ly, Soi, true, false, 30, 30, 0).WarpRate);
        }

        [Fact]
        public void Card_Text()
        {
            DriveCard ready = DriveCard.For(3.5 * Ly, Soi, true, false, 30, 30, 100_000);
            Assert.Equal("Edge of Ilos's SOI", DriveText.DropOut(ready, "Ilos"));
            Assert.Contains("sphere of influence", DriveText.StopLine(ready, "Ilos"));
            DriveCard far = DriveCard.For(100 * Ly, Soi, false, false, 30, 30, 1);
            Assert.Equal("40,000.0 Gm out, to load Ilos", DriveText.DropOut(far, "Ilos"));
            Assert.Equal("Not moving", DriveText.Arrival(double.PositiveInfinity, double.PositiveInfinity, 1));
            Assert.Equal("-", DriveText.Arrival(double.NaN, double.NaN, 1));
            Assert.Equal("1h 0m 0s (1m 0s real at 60×)", DriveText.Arrival(3600, 60, 60));
            Assert.Equal("Blueshift warp engine: off (top 1.52 c).", DriveText.State("Blueshift warp engine", false, false, 0, 1.52));
            Assert.Equal("Blueshift warp engine: engaged at 30 c, course locked (top 30 c).", DriveText.State("Blueshift warp engine", true, true, 30, 30));
            Assert.Equal("100,000×", DriveText.Rate(100_000));
        }

        // ---------- the guard: FD12 stops a drive once per approach

        [Fact]
        public void Guard_StopsAtTheSoiEdge_ThenLetsTheDriveFlyIn()
        {
            // A drive moving the ship by position at 30 c, 1x, just outside a ready star's SOI.
            double d = Soi + 1e8;
            var first = new GuardInput(d, 30 * C, true, false, Soi, true, 0, Rates);
            GuardDecision g = ApproachGuardRules.Decide(first);
            Assert.Equal(GuardStage.StopAtSoi, g.Stage);
            Assert.True(g.Disengage);

            var again = new GuardInput(d, 30 * C, true, false, Soi, true, 0, Rates, soiStopDone: true);
            g = ApproachGuardRules.Decide(again);
            Assert.Equal(GuardStage.FlyingIn, g.Stage);
            Assert.False(g.Disengage);
            Assert.Equal(-1, g.SetRateIndex);
            Assert.Equal(1, g.AllowedRate);

            // Under warp it still drops to 1x, without stopping the drive.
            var warped = new GuardInput(d, 30 * C, true, false, Soi, true, 3, Rates, soiStopDone: true);
            g = ApproachGuardRules.Decide(warped);
            Assert.Equal(GuardStage.FlyingIn, g.Stage);
            Assert.Equal(0, g.SetRateIndex);
            Assert.False(g.Disengage);
        }

        [Fact]
        public void Guard_SoiStopDone_DoesNotChangeFarThrottleOrUnloadedStars()
        {
            // Far out the throttle is the same either way.
            var far = new GuardInput(0.5 * Ly, 30 * C, true, false, Soi, true, 7, Rates);
            var farDone = new GuardInput(0.5 * Ly, 30 * C, true, false, Soi, true, 7, Rates, soiStopDone: true);
            Assert.Equal(ApproachGuardRules.Decide(far).ToString(), ApproachGuardRules.Decide(farDone).ToString());
            // An unloaded star still loads at the approach radius.
            var unloaded = new GuardInput(10 * Soi + 1e6, 30 * C, false, false, Soi, true, 0, Rates, soiStopDone: true);
            Assert.Equal(GuardStage.LoadStar, ApproachGuardRules.Decide(unloaded).Stage);
            // Inside the SOI while still about the root: converted as before.
            var inside = new GuardInput(Soi * 0.5, 30 * C, true, false, Soi, true, 0, Rates, soiStopDone: true);
            Assert.Equal(GuardStage.Overshoot, ApproachGuardRules.Decide(inside).Stage);
        }

        [Fact]
        public void Guard_StopsWithinAShareOfTheSoi_At30c()
        {
            // At 30 c and 1x the last step is 1.8e8 m: the stop lands at most a tenth of a step-share outside the SOI.
            (double _, int _, double stoppedAt, ThrottleAction how) = DriveMath.SimulateApproach(0.2 * Ly, Soi, 30 * C, Rates);
            Assert.Equal(ThrottleAction.DropOut, how);
            Assert.InRange(stoppedAt - Soi, 0, 10 * 30 * C * ApproachRules.FrameSeconds);
        }

        // ---------- R18: a drive that drops out by itself just short of the approach radius

        [Fact]
        public void Guard_DriveDroppedOutShortOfTheApproachRadius_LoadsTheStar()
        {
            // fly5 near: the guard took 30 c to 1x 8.4e9 m before 4e13 m, Blueshift left warp there with the throttle at 0.
            double stop = ApproachRules.ApproachRadiusM(Soi);
            double margin = ApproachGuardRules.DropOutMarginFor(30 * C);
            Assert.Equal(30 * C * ApproachGuardRules.DropOutSeconds, margin, 0);
            var stopped = new GuardInput(stop + 8.4e9, 7650, false, false, Soi, false, 0, Rates, dropOutMarginM: margin);
            GuardDecision g = ApproachGuardRules.Decide(stopped);
            Assert.Equal(GuardStage.LoadStar, g.Stage);
            Assert.True(g.Load);
            Assert.False(g.Disengage);
            // The same for a loaded star the root is not on (no load, the reload moves the root).
            var loaded = new GuardInput(stop + 8.4e9, 7650, true, false, Soi, false, 3, Rates, rootOnStar: false, dropOutMarginM: margin);
            GuardDecision l = ApproachGuardRules.Decide(loaded);
            Assert.Equal(GuardStage.LoadStar, l.Stage);
            Assert.False(l.Load);
            Assert.Equal(0, l.SetRateIndex);
        }

        [Fact]
        public void Guard_DropOutMargin_OnlyWhenSetAndClose()
        {
            double stop = ApproachRules.ApproachRadiusM(Soi);
            double margin = ApproachGuardRules.DropOutMarginFor(30 * C);
            // No margin: the stopped ship only watches (step 4's behaviour).
            Assert.Equal(GuardStage.Watching, ApproachGuardRules.Decide(new GuardInput(stop + 8.4e9, 7650, false, false, Soi, false, 0, Rates)).Stage);
            // Beyond the margin: watching.
            Assert.Equal(GuardStage.Watching, ApproachGuardRules.Decide(new GuardInput(stop + 2 * margin, 7650, false, false, Soi, false, 0, Rates, dropOutMarginM: margin)).Stage);
            // A ready star ignores it: the SOI edge is the stop there, and without a drive there is none.
            Assert.Equal(GuardStage.Idle, ApproachGuardRules.Decide(new GuardInput(stop + 8.4e9, 7650, true, false, Soi, false, 0, Rates, dropOutMarginM: margin)).Stage);
            // Bad speeds give no margin; a huge one is capped at half the way to the SOI.
            Assert.Equal(0, ApproachGuardRules.DropOutMarginFor(double.NaN));
            Assert.Equal(0, ApproachGuardRules.DropOutMarginFor(-1));
            Assert.Equal(0, ApproachGuardRules.DropOutMarginFor(double.PositiveInfinity));
            Assert.Equal((stop - Soi) * ApproachGuardRules.DropOutMarginCapShare, ApproachGuardRules.DropOutMarginM(1e20, stop, Soi), 0);
            Assert.Equal(0, ApproachGuardRules.DropOutMarginM(margin, double.NaN, Soi));
        }

        // ---------- the gate row (FD13)

        private static TravelGateInput Ready(TravelMode mode = TravelMode.Jump) => new TravelGateInput
        {
            Mode = mode,
            HasDestination = true,
            DestinationName = "Ilos",
            CurrentStarName = "Kerbol",
            OrbitsCurrentStar = true,
            DistanceFromStarM = 1.2e12,
            WarpRate = 1,
        };

        [Fact]
        public void Gate_NoDrive_NoRow()
        {
            TravelGateResult r = TravelGate.Evaluate(Ready(), TravelSettings.Default);
            Assert.DoesNotContain(r.Checks, c => c.Id == TravelCheckId.WarpDriveOff);
            Assert.True(r.CanTravel);
        }

        [Fact]
        public void Gate_DriveEngaged_Blocks_WithDisengageFix()
        {
            foreach (TravelMode mode in new[] { TravelMode.Jump, TravelMode.Cruise })
            {
                TravelGateInput input = Ready(mode);
                input.WarpDriveName = "Blueshift warp engine";
                input.WarpDriveEngaged = true;
                input.WarpDriveCourseLocked = true;
                TravelGateResult r = TravelGate.Evaluate(input, TravelSettings.Default);
                TravelCheck row = r.Checks.Single(c => c.Id == TravelCheckId.WarpDriveOff);
                Assert.False(row.Passed);
                Assert.Equal("Warp drive off", row.Label);
                Assert.Equal(TravelGate.DisengageLabel, row.FixLabel);
                Assert.Contains("course locked", row.Detail);
                Assert.False(r.CanTravel);
                Assert.Contains(row.Detail, r.BlockingReasons);
            }
        }

        [Fact]
        public void Gate_DriveOff_Passes_AndTheSignatureTracksIt()
        {
            TravelGateInput input = Ready();
            input.WarpDriveName = "Blueshift warp engine";
            TravelGateResult off = TravelGate.Evaluate(input, TravelSettings.Default);
            TravelCheck row = off.Checks.Single(c => c.Id == TravelCheckId.WarpDriveOff);
            Assert.True(row.Passed);
            Assert.Null(row.FixLabel);
            Assert.True(off.CanTravel);
            input.WarpDriveEngaged = true;
            TravelGateResult on = TravelGate.Evaluate(input, TravelSettings.Default);
            Assert.NotEqual(off.Signature, on.Signature);
            TravelGateResult none = TravelGate.Evaluate(Ready(), TravelSettings.Default);
            Assert.NotEqual(none.Signature, off.Signature);
        }

        // ---------- the saved cruise

        [Fact]
        public void Cruise_RoundTripsBitExactly()
        {
            var c = new DriveCruise("0123456789abcdef0123456789abcdef", 4294967295u, 8.99e9 / 3, -1.234567890123e9, 7.5e8, 30.000001);
            Assert.True(DriveCruise.TryRead(c.ToValues(), out DriveCruise? back));
            Assert.NotNull(back);
            Assert.Equal(c.VesselId, back!.VesselId);
            Assert.Equal(c.PartFlightId, back.PartFlightId);
            Assert.Equal(BitConverter.DoubleToInt64Bits(c.X), BitConverter.DoubleToInt64Bits(back.X));
            Assert.Equal(BitConverter.DoubleToInt64Bits(c.Y), BitConverter.DoubleToInt64Bits(back.Y));
            Assert.Equal(BitConverter.DoubleToInt64Bits(c.Z), BitConverter.DoubleToInt64Bits(back.Z));
            Assert.Equal(c.SpeedC, back.SpeedC);
            Assert.Equal(c.Magnitude, back.Magnitude, 6);
        }

        [Fact]
        public void Cruise_RejectsMissingOrBadValues()
        {
            KeyValuePair<string, string> P(string k, string v) => new KeyValuePair<string, string>(k, v);
            Assert.False(DriveCruise.TryRead(new[] { P("vessel", "aa"), P("part", "12") }, out _));
            Assert.False(DriveCruise.TryRead(new[] { P("vessel", "aa"), P("part", "-1"), P("vel", "1,2,3") }, out _));
            Assert.False(DriveCruise.TryRead(new[] { P("vessel", "aa"), P("part", "1"), P("vel", "1,2") }, out _));
            Assert.False(DriveCruise.TryRead(new[] { P("vessel", "aa"), P("part", "1"), P("vel", "1,NaN,3") }, out _));
            Assert.False(DriveCruise.TryRead(new[] { P("part", "1"), P("vel", "1,2,3") }, out _));
            Assert.True(DriveCruise.TryRead(new[] { P("vessel", "aa"), P("part", "1"), P("vel", "1,2,3") }, out DriveCruise? ok));
            Assert.True(double.IsNaN(ok!.SpeedC));
            Assert.False(ok.HasOwn);
            // An unreadable own velocity, or one without its body, is dropped: the cruise is taken off instead.
            Assert.True(DriveCruise.TryRead(new[] { P("vessel", "aa"), P("part", "1"), P("vel", "1,2,3"), P("own", "1,x,3"), P("body", "PGOrigin") }, out ok));
            Assert.False(ok!.HasOwn);
            Assert.True(DriveCruise.TryRead(new[] { P("vessel", "aa"), P("part", "1"), P("vel", "1,2,3"), P("own", "1,2,3") }, out ok));
            Assert.False(ok!.HasOwn);
        }

        [Fact]
        public void Cruise_OwnVelocityAndBody_RoundTrip()
        {
            var c = new DriveCruise("aa", 7u, 8.99e9, 1, 2, 30, 1745.236767756161, -7464.5577383176751, -3.3752037286753449, "PGOrigin");
            Assert.True(c.HasOwn);
            Assert.True(DriveCruise.TryRead(c.ToValues(), out DriveCruise? back));
            Assert.True(back!.HasOwn);
            Assert.Equal("PGOrigin", back.Body);
            Assert.Equal(BitConverter.DoubleToInt64Bits(c.OwnX), BitConverter.DoubleToInt64Bits(back.OwnX));
            Assert.Equal(BitConverter.DoubleToInt64Bits(c.OwnY), BitConverter.DoubleToInt64Bits(back.OwnY));
            Assert.Equal(BitConverter.DoubleToInt64Bits(c.OwnZ), BitConverter.DoubleToInt64Bits(back.OwnZ));
            // Without the own velocity nothing extra is written.
            var plain = new DriveCruise("aa", 7u, 1, 2, 3, 30);
            Assert.DoesNotContain(plain.ToValues(), kv => kv.Key == "own" || kv.Key == "body");
        }
    }
}
