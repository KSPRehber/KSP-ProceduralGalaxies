using System.Linq;
using ProceduralGalaxies.Core.Travel;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Travel
{
    public class TravelGateTests
    {
        private static TravelGateInput Ready(TravelMode mode = TravelMode.Cruise) => new TravelGateInput
        {
            Mode = mode,
            HasDestination = true,
            DestinationName = "Hjalmar's Star",
            CurrentStarName = "Kerbol",
            OrbitsCurrentStar = true,
            DistanceFromStarM = 1.2e12,
            WarpRate = 1,
        };

        [Fact]
        public void AllClear_CruiseCanTravel()
        {
            TravelGateResult r = TravelGate.Evaluate(Ready(), TravelSettings.Default);
            Assert.True(r.CanTravel);
            Assert.Empty(r.BlockingReasons);
            Assert.Equal("Review trip", r.ActionCaption);
            Assert.Equal("Engage cruise", r.ConfirmLabel);
            Assert.Equal(6, r.Checks.Count);
            Assert.All(r.Checks, c => Assert.True(c.Passed));
            Assert.All(r.Checks, c => Assert.Null(c.FixLabel));
            Assert.Equal("No other loaded vessels within 2.5 km", r.Checks.Single(c => c.Id == TravelCheckId.NoNearbyVessels).Label);
            Assert.Contains("Revert to launch is not available after this.", r.Warnings);
        }

        [Fact]
        public void Jump_HasNoExitRadiusRow()
        {
            TravelGateInput input = Ready(TravelMode.Jump);
            input.DistanceFromStarM = 1e9;
            input.OrbitsCurrentStar = false;
            TravelGateResult r = TravelGate.Evaluate(input, TravelSettings.Default);
            Assert.True(r.CanTravel);
            Assert.DoesNotContain(r.Checks, c => c.Id == TravelCheckId.BeyondExitRadius);
            Assert.Equal("Engage jump", r.ConfirmLabel);
        }

        [Fact]
        public void NoDestination_SaysChooseFirst()
        {
            TravelGateInput input = Ready();
            input.HasDestination = false;
            TravelGateResult r = TravelGate.Evaluate(input, TravelSettings.Default);
            Assert.False(r.CanTravel);
            Assert.Equal("Choose a destination first", r.ActionCaption);

            input.HasDestination = true;
            input.DestinationIsCurrentSystem = true;
            r = TravelGate.Evaluate(input, TravelSettings.Default);
            Assert.Equal("Resolve the checks above", r.ActionCaption);
            Assert.Contains("The destination is the system you are in.", r.BlockingReasons);

            input.DestinationIsCurrentSystem = false;
            input.DestinationValid = false;
            input.DestinationProblem = "The system could not be built.";
            Assert.Contains("The system could not be built.", TravelGate.Evaluate(input, TravelSettings.Default).BlockingReasons);
        }

        [Fact]
        public void EachFailedCheck_BlocksWithAReason()
        {
            TravelGateInput input = Ready();
            input.Landed = true;
            input.InAtmosphere = true;
            input.WarpRate = 50;
            input.ManeuverNodeCount = 3;
            input.NearbyLoadedVesselCount = 1;
            input.DistanceFromStarM = 4.2e11;
            TravelGateResult r = TravelGate.Evaluate(input, TravelSettings.Default);
            Assert.False(r.CanTravel);
            Assert.Equal("Resolve the checks above", r.ActionCaption);
            Assert.All(r.Checks, c => Assert.False(c.Passed));
            Assert.Equal(6, r.BlockingReasons.Count);
            Assert.Equal("Set 1×", r.Checks.Single(c => c.Id == TravelCheckId.WarpAtOne).FixLabel);
            Assert.Equal("Time warp is at 50×.", r.Checks.Single(c => c.Id == TravelCheckId.WarpAtOne).Detail);
            Assert.Equal("Delete nodes", r.Checks.Single(c => c.Id == TravelCheckId.NoManeuverNodes).FixLabel);
            Assert.Equal("3 maneuver nodes are planned.", r.Checks.Single(c => c.Id == TravelCheckId.NoManeuverNodes).Detail);
            Assert.Equal("The vessel is landed. Take off first.", r.Checks.Single(c => c.Id == TravelCheckId.NotLanded).Detail);
            Assert.Equal("420.0000 Gm from Kerbol; the exit radius is 1,000.0000 Gm.",
                r.Checks.Single(c => c.Id == TravelCheckId.BeyondExitRadius).Detail);
            Assert.StartsWith("1 other vessel is loaded", r.Checks.Single(c => c.Id == TravelCheckId.NoNearbyVessels).Detail);
        }

        [Fact]
        public void Cruise_RequiresOrbitingTheStar()
        {
            TravelGateInput input = Ready();
            input.OrbitsCurrentStar = false;
            input.ReferenceBodyName = "Jool";
            TravelGateResult r = TravelGate.Evaluate(input, TravelSettings.Default);
            Assert.False(r.CanTravel);
            Assert.StartsWith("Leave Jool's sphere of influence first", r.BlockingReasons.Single());
        }

        [Fact]
        public void JumpRange_IsChecked()
        {
            TravelGateInput input = Ready(TravelMode.Jump);
            input.DestinationDistanceLy = 12;
            var s = new TravelSettings(jumpMaxRangeLy: 10);
            TravelGateResult r = TravelGate.Evaluate(input, s);
            Assert.Equal("The destination is 12.00 ly away; a jump reaches 10.00 ly.", r.BlockingReasons.Single());
        }

        [Fact]
        public void Signature_ChangesOnlyWithPassFail()
        {
            TravelGateInput input = Ready();
            int a = TravelGate.Evaluate(input, TravelSettings.Default).Signature;
            input.DistanceFromStarM = 1.5e12; // still beyond: same signature
            Assert.Equal(a, TravelGate.Evaluate(input, TravelSettings.Default).Signature);
            input.ManeuverNodeCount = 1;
            int b = TravelGate.Evaluate(input, TravelSettings.Default).Signature;
            Assert.NotEqual(a, b);
            input.Mode = TravelMode.Jump;
            Assert.NotEqual(b, TravelGate.Evaluate(input, TravelSettings.Default).Signature);
        }

        [Fact]
        public void AltitudeRow_AbsentWhenTheThresholdIsUnknown()
        {
            TravelGateInput input = Ready(TravelMode.Jump);
            input.AltitudeM = 10;
            TravelGateResult r = TravelGate.Evaluate(input, TravelSettings.Default);
            Assert.DoesNotContain(r.Checks, c => c.Id == TravelCheckId.AboveRotatingFrame);
            Assert.Equal(5, r.Checks.Count);
        }

        [Fact]
        public void AltitudeRow_BlocksBelowTheRotatingFrame()
        {
            TravelGateInput input = Ready(TravelMode.Jump);
            input.AltitudeM = 85_000;
            input.RotatingFrameAltitudeM = 100_000;
            TravelGateResult r = TravelGate.Evaluate(input, TravelSettings.Default);
            Assert.False(r.CanTravel);
            TravelCheck row = r.Checks.Single(c => c.Id == TravelCheckId.AboveRotatingFrame);
            Assert.False(row.Passed);
            Assert.Null(row.FixLabel);
            Assert.Equal("Above the minimum altitude", row.Label);
            Assert.Equal("Altitude 85.0 km. Climb above 100.0 km first.", row.Detail);
            Assert.Equal("Altitude 85.0 km. Climb above 100.0 km first.", r.BlockingReasons.Single());
            // Shown right after the atmosphere row.
            Assert.Equal(new[] { TravelCheckId.NotLanded, TravelCheckId.NotInAtmosphere, TravelCheckId.AboveRotatingFrame },
                r.Checks.Take(3).Select(c => c.Id).ToArray());
        }

        [Fact]
        public void AltitudeRow_PassesAboveIt_AndOnBodiesThatDoNotRotate()
        {
            TravelGateInput input = Ready(TravelMode.Jump);
            input.AltitudeM = 150_000;
            input.RotatingFrameAltitudeM = 100_000;
            TravelGateResult r = TravelGate.Evaluate(input, TravelSettings.Default);
            Assert.True(r.CanTravel);
            Assert.Equal("Altitude 150.0 km; the minimum here is 100.0 km.",
                r.Checks.Single(c => c.Id == TravelCheckId.AboveRotatingFrame).Detail);

            input.AltitudeM = 100_000; // at the threshold is still in the rotating frame
            Assert.False(TravelGate.Evaluate(input, TravelSettings.Default).CanTravel);

            input.RotatingFrameAltitudeM = 0;
            input.AltitudeM = 5;
            r = TravelGate.Evaluate(input, TravelSettings.Default);
            Assert.True(r.CanTravel);
            Assert.Equal("No minimum altitude here.", r.Checks.Single(c => c.Id == TravelCheckId.AboveRotatingFrame).Detail);
        }

        [Fact]
        public void AltitudeRow_BlocksWhenTheAltitudeIsUnknown()
        {
            TravelGateInput input = Ready(TravelMode.Jump);
            input.RotatingFrameAltitudeM = 100_000;
            TravelGateResult r = TravelGate.Evaluate(input, TravelSettings.Default);
            Assert.False(r.CanTravel);
            Assert.Equal("The vessel's altitude is not known.", r.BlockingReasons.Single());
        }

        [Fact]
        public void AltitudeRow_ChangesTheSignature()
        {
            TravelGateInput input = Ready(TravelMode.Jump);
            int none = TravelGate.Evaluate(input, TravelSettings.Default).Signature;
            input.RotatingFrameAltitudeM = 100_000;
            input.AltitudeM = 150_000;
            int above = TravelGate.Evaluate(input, TravelSettings.Default).Signature;
            input.AltitudeM = 120_000;
            Assert.Equal(above, TravelGate.Evaluate(input, TravelSettings.Default).Signature);
            input.AltitudeM = 90_000;
            int below = TravelGate.Evaluate(input, TravelSettings.Default).Signature;
            Assert.NotEqual(none, above);
            Assert.NotEqual(above, below);
            Assert.NotEqual(none, below);
        }

        [Fact]
        public void ParkingWarning()
        {
            TravelGateInput input = Ready();
            input.VesselsToParkCount = 4;
            Assert.Contains("4 other vessels around Kerbol will be parked in the save.", TravelGate.Evaluate(input, TravelSettings.Default).Warnings);
        }
    }
}
