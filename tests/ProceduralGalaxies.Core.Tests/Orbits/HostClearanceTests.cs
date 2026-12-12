using ProceduralGalaxies.Core.Orbits;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Orbits
{
    /// <summary>R24 (found in R36's regressions): an anomaly's orbit must be closed and clear its host.</summary>
    public class HostClearanceTests
    {
        [Fact]
        public void LowestPeriapsis_RadiusPlusTheHigherOfAtmosphereAndTerrainPlusMargin()
        {
            Assert.Equal(600_000 + 70_000 + HostClearance.MarginM, HostClearance.LowestPeriapsisM(600_000, 70_000, 6_800));
            Assert.Equal(161_136 + 6_953 + HostClearance.MarginM, HostClearance.LowestPeriapsisM(161_136, 0, 6_953));
            // Nothing above the radius, or nonsense heights: the radius and the margin.
            Assert.Equal(1e8 + HostClearance.MarginM, HostClearance.LowestPeriapsisM(1e8, -5, double.NaN));
        }

        [Fact]
        public void Check_TheMoonThatDestroyedAnAnomaly()
        {
            double lowest = HostClearance.LowestPeriapsisM(161_136, 0, 6_953);
            // R36's regressions: Blueshift's draw at a = 89.5 km about the 161 km moon.
            Assert.Equal(HostClearance.Problem.BelowSurface, HostClearance.Check(89_513.703125, 0.01, lowest));
            // Above the peaks but inside the margin, then clear of it.
            Assert.Equal(HostClearance.Problem.BelowSurface, HostClearance.Check(161_136 + 8_000, 0, lowest));
            Assert.Equal(HostClearance.Problem.None, HostClearance.Check(lowest + 1, 0, lowest));
            // A high apoapsis does not save a low periapsis.
            Assert.Equal(HostClearance.Problem.BelowSurface, HostClearance.Check(1e6, 0.9, lowest));
            Assert.Equal(HostClearance.Problem.None, HostClearance.Check(1e6, 0.5, lowest));
        }

        [Fact]
        public void Check_OpenAndNonFiniteOrbitsAreRefused()
        {
            Assert.Equal(HostClearance.Problem.NotClosed, HostClearance.Check(-1e9, 1.5, 1e6));
            Assert.Equal(HostClearance.Problem.NotClosed, HostClearance.Check(1e9, 1.0, 1e6));
            Assert.Equal(HostClearance.Problem.NotClosed, HostClearance.Check(1e9, -0.1, 1e6));
            Assert.Equal(HostClearance.Problem.NotFinite, HostClearance.Check(double.NaN, 0.1, 1e6));
            Assert.Equal(HostClearance.Problem.NotFinite, HostClearance.Check(1e9, double.PositiveInfinity, 1e6));
            // A star host at R24's usual draw (round 2: 2.7e11 m about a star).
            Assert.Equal(HostClearance.Problem.None, HostClearance.Check(2.7e11, 0.2, HostClearance.LowestPeriapsisM(7e8, 6e5, 0)));
        }
    }
}
