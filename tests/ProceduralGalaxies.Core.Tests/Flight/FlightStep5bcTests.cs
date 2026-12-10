using System;
using ProceduralGalaxies.Core.Flight;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Flight
{
    /// <summary>Flying plan steps 5b and 5c: what the KSP Interstellar Extended and USI drive adapters read.</summary>
    public class FlightStep5bcTests
    {
        private static readonly double[] Table = { 0.001, 0.01, 0.1, 1, 2, 5, 10, 32, 100, 1000, 100000 };

        // ---------- a speed table's top entry for the power on board (5b)

        [Fact]
        public void HighestAffordable_TheTopEntryWithinTheSupply()
        {
            // Power need grows with the square root of the speed, as the drive reports it.
            Func<double, double> need = f => Math.Sqrt(f) * 100;
            Assert.Equal(100, DriveReadings.HighestAffordable(Table, need, 1000)); // sqrt(100) * 100 = 1000
            Assert.Equal(32, DriveReadings.HighestAffordable(Table, need, 999));
            Assert.Equal(1, DriveReadings.HighestAffordable(Table, need, 100));
        }

        [Fact]
        public void HighestAffordable_InfiniteSupplyTakesTheLastEntry_NoneIsNaN()
        {
            Assert.Equal(100000, DriveReadings.HighestAffordable(Table, f => double.MaxValue, double.PositiveInfinity));
            Assert.True(double.IsNaN(DriveReadings.HighestAffordable(Table, f => 1e9, 10)));
            Assert.True(double.IsNaN(DriveReadings.HighestAffordable(new double[0], f => 0, 10)));
            Assert.True(double.IsNaN(DriveReadings.HighestAffordable(Table, f => 0, double.NaN)));
            // An entry whose need is unknown is skipped.
            Assert.Equal(10, DriveReadings.HighestAffordable(Table, f => f > 10 ? double.NaN : 1, 5));
        }

        [Fact]
        public void NearestIndex_ByRatio()
        {
            Assert.Equal(7, DriveReadings.NearestIndex(Table, 30));   // 32
            Assert.Equal(7, DriveReadings.NearestIndex(Table, 32));
            Assert.Equal(3, DriveReadings.NearestIndex(Table, 1.2));  // 1, not 2
            Assert.Equal(0, DriveReadings.NearestIndex(Table, 1e-9));
            Assert.Equal(10, DriveReadings.NearestIndex(Table, 1e9));
            Assert.Equal(-1, DriveReadings.NearestIndex(Table, 0));
            Assert.Equal(-1, DriveReadings.NearestIndex(Table, double.NaN));
            Assert.Equal(-1, DriveReadings.NearestIndex(new double[0], 1));
        }

        [Fact]
        public void StepUnderCap_NeverAboveTheCap()
        {
            Assert.Equal(7, DriveReadings.StepUnderCap(Table, 30, 100));          // 32, under the cap
            Assert.Equal(7, DriveReadings.StepUnderCap(Table, 30, 32));           // at the cap
            Assert.Equal(2, DriveReadings.StepUnderCap(Table, 30, 0.63));         // 0.1: the highest under 0.63 (in game near Kerbin)
            Assert.Equal(0, DriveReadings.StepUnderCap(Table, 30, 0.0063));       // 0.001
            Assert.Equal(-1, DriveReadings.StepUnderCap(Table, 30, 0.0001));      // nothing under the cap
            Assert.Equal(7, DriveReadings.StepUnderCap(Table, 30, double.NaN));   // no cap
            Assert.Equal(-1, DriveReadings.StepUnderCap(Table, 0, 100));
        }

        // ---------- USI's status line and top speed (5c)

        [Theory]
        [InlineData("1.23c [Max 6.000c] T@5.520c", 1.23, 6.0)]
        [InlineData("23.9c [Max 23.912c] T@5.520c", 23.9, 23.912)]
        [InlineData("1,23c [Max 6,000c] T@5,520c", 1.23, 6.0)]
        [InlineData("1.23E+03c [Max 24.000c] T@5.520c", 1230, 24.0)]
        [InlineData("0c [Max 0.001c] T@5.520c", 0, 0.001)]
        public void UsiStatus_Parsed(string status, double speed, double max)
        {
            Assert.True(DriveReadings.TryParseUsiStatus(status, out double s, out double m));
            Assert.Equal(speed, s, 9);
            Assert.Equal(max, m, 9);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("inactive")]
        [InlineData("failsafe: 300km")]
        [InlineData("NaNc [Max 6.000c] T@5.520c")]
        [InlineData("1.2c [Max NaNc] T@5.520c")]
        [InlineData("1.2 [Max 6c] T@5.520c")]
        public void UsiStatus_OtherTextIsNotASpeed(string? status)
        {
            Assert.False(DriveReadings.TryParseUsiStatus(status, out double s, out double m));
            Assert.True(double.IsNaN(s));
            Assert.True(double.IsNaN(m));
        }

        [Fact]
        public void UsiTopSpeed_IsTheProductOfItsFactors()
        {
            Assert.Equal(24, DriveReadings.UsiTopSpeedC(6, 4, 1));
            Assert.Equal(48, DriveReadings.UsiTopSpeedC(6, 8, 1));
            Assert.True(double.IsNaN(DriveReadings.UsiTopSpeedC(0, 4, 1)));
            Assert.True(double.IsNaN(DriveReadings.UsiTopSpeedC(6, -1, 1)));
            Assert.True(double.IsNaN(DriveReadings.UsiTopSpeedC(6, 4, double.NaN)));
        }
    }
}
