using ProceduralGalaxies.Core.Flight;
using ProceduralGalaxies.Core.Orbits;
using ProceduralGalaxies.Core.Travel;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Flight
{
    /// <summary>R36: the course cue that replaces the orbit lines at drive speed in the gap.</summary>
    public class CourseCueTests
    {
        private const double C = FlightConstants.SpeedOfLight;
        private const double Soi = FlightConstants.StarSoiM;

        [Fact]
        public void IsCruise_ADriveOrASpeedNoRocketReaches()
        {
            Assert.True(CourseCue.IsCruise(true, 0));
            Assert.True(CourseCue.IsCruise(true, double.NaN));
            Assert.True(CourseCue.IsCruise(false, 30 * C));
            Assert.True(CourseCue.IsCruise(false, 1.01e7));
            Assert.False(CourseCue.IsCruise(false, 1e7));
            Assert.False(CourseCue.IsCruise(false, 1e5));   // the dev routes' fastest rocket speed
            Assert.False(CourseCue.IsCruise(false, double.NaN));
        }

        [Fact]
        public void Closest_AheadOnASideways_Miss()
        {
            // 1e16 m ahead, 3e11 m to the side, at 30 c.
            var ship = new Double3(5e17, 0, 0);
            var vel = new Double3(0, 30 * C, 0);
            var star = new Double3(5e17 + 3e11, 1e16, 0);
            CourseApproach a = CourseCue.Closest(ship, vel, star, Soi);
            Assert.Equal(1e16, a.AlongM, 0);
            Assert.Equal(3e11, a.MissM, 3);
            Assert.Equal(1e16 / (30 * C), a.TimeS, 6);
            Assert.True(a.Ahead);
            Assert.True(a.Enters);

            CourseApproach far = CourseCue.Closest(ship, vel, new Double3(5e17 + 2.8e13, 1e16, 0), Soi);
            Assert.True(far.Ahead);
            Assert.False(far.Enters);
            Assert.Equal(2.8e13, far.MissM, 3);
        }

        [Fact]
        public void Closest_BehindOrStill_HasNoTime()
        {
            var ship = new Double3(0, 0, 0);
            var star = new Double3(-1e16, 0, 0);
            CourseApproach behind = CourseCue.Closest(ship, new Double3(30 * C, 0, 0), star, Soi);
            Assert.False(behind.Ahead);
            Assert.False(behind.Enters);
            Assert.True(double.IsNaN(behind.TimeS));
            Assert.Equal(1e16, behind.MissM, 3);

            CourseApproach still = CourseCue.Closest(ship, new Double3(0, 0, 0), new Double3(1e16, 0, 0), Soi);
            Assert.False(still.Ahead);
            Assert.Equal(1e16, still.MissM, 3);
        }

        [Fact]
        public void Label_SaysWhereWhenAndWhetherItEnters()
        {
            var enters = new CourseApproach(1e16, 3.7e6, 3.1e11, Soi);
            Assert.Equal("Ilos: will enter its SOI\npasses " + FlightText.Distance(3.1e11) + " from it (SOI " + FlightText.Distance(Soi) + ")\n" +
                         "closest in " + TravelFormat.Duration(3.7e6) + ", " + TravelFormat.Duration(37) + " at 100,000x",
                CourseCue.Label("Ilos", enters, 100000));

            var misses = new CourseApproach(1e16, 3.7e6, 2.64e13, Soi);
            Assert.Equal("Ilos: will miss its SOI by " + FlightText.Distance(2.24e13) + "\npasses " + FlightText.Distance(2.64e13) +
                         " from it (SOI " + FlightText.Distance(Soi) + ")\nclosest in " + TravelFormat.Duration(3.7e6),
                CourseCue.Label("Ilos", misses, 1));

            var noSoi = new CourseApproach(1e16, 3.7e6, 2.64e13, double.PositiveInfinity);
            Assert.Equal("Ilos\npasses " + FlightText.Distance(2.64e13) + " from it\nclosest in " + TravelFormat.Duration(3.7e6),
                CourseCue.Label("Ilos", noSoi, 1));

            var behind = new CourseApproach(-1, double.NaN, 1.2e16, Soi);
            Assert.Equal("A star: moving away, " + FlightText.Distance(1.2e16) + " now", CourseCue.Label(null!, behind, 1000));
        }
    }
}
