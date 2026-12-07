using System;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Travel;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Travel
{
    public class TravelSettingsAndFormatTests
    {
        [Fact]
        public void Defaults_AreThePlaceholdersAndFitThePool()
        {
            TravelSettings s = TravelSettings.Default;
            Assert.Equal(0.15, s.CruiseSpeedFractionOfC);
            Assert.Equal(6 * 3600, s.JumpDurationS);
            Assert.Equal(0, s.DepartureDeltaVCostMps);
            Assert.Equal(0, s.ArrivalDeltaVCostMps);
            Assert.InRange(s.EntryRadiusM, 1e11, 1e12);
            Assert.True(s.MaxUniversalTimeS <= 1e12);
            Assert.Empty(s.Validate(PoolLimits.Default));
        }

        [Fact]
        public void With_ChangesOnlyTheNamedValues()
        {
            TravelSettings d = new TravelSettings(jumpDurationS: 1234, entryRadiusM: 3e11, arrivalClearanceMarginFraction: 0.5);
            TravelSettings w = d.With(exitRadiusM: 2e12, cruiseFromEscapeOrbit: false, maxTripDurationS: 1e9);
            Assert.Equal(2e12, w.ExitRadiusM);
            Assert.False(w.CruiseFromEscapeOrbit);
            Assert.Equal(1e9, w.MaxTripDurationS);
            Assert.Equal(1234, w.JumpDurationS);
            Assert.Equal(3e11, w.EntryRadiusM);
            Assert.Equal(0.5, w.ArrivalClearanceMarginFraction);
            Assert.Equal(d.CruiseSpeedFractionOfC, w.CruiseSpeedFractionOfC);
            Assert.Equal(d.MaxUniversalTimeS, w.MaxUniversalTimeS);
            Assert.Equal(d.PreferredPeriapsisM, w.PreferredPeriapsisM);
            Assert.Equal(d.NearbyVesselRangeM, w.NearbyVesselRangeM);
            Assert.Throws<ArgumentOutOfRangeException>(() => d.With(cruiseSpeedFractionOfC: 1.5));
        }

        [Fact]
        public void Validate_FlagsRadiiOutsideTheProxySoi()
        {
            var s = new TravelSettings(exitRadiusM: 3.8e12);
            Assert.Single(s.Validate(PoolLimits.Default));
            Assert.Equal(2, new TravelSettings(exitRadiusM: 2e12, entryRadiusM: 2e12).Validate(new PoolLimits(proxySphereOfInfluenceM: 1e12)).Count);
        }

        [Fact]
        public void Constructor_RejectsNonsense()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new TravelSettings(cruiseSpeedFractionOfC: 1.5));
            Assert.Throws<ArgumentOutOfRangeException>(() => new TravelSettings(cruiseSpeedFractionOfC: double.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(() => new TravelSettings(arrivalExcessSpeedMps: 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => new TravelSettings(maxUniversalTimeS: 1e13));
            Assert.Throws<ArgumentOutOfRangeException>(() => new TravelSettings(entryRadiusM: 1e10));
            Assert.Throws<ArgumentOutOfRangeException>(() => new TravelSettings(jumpDurationS: -1));
        }

        [Fact]
        public void Format_FollowsUiCopyRules()
        {
            double y = TravelSettings.KspYearS, d = TravelSettings.KspDayS;
            Assert.Equal("85y 350d 4h", TravelFormat.Duration(85 * y + 350 * d + 4 * 3600 + 59));
            Assert.Equal("1d 5h 53m", TravelFormat.Duration(d + 5 * 3600 + 53 * 60 + 7));
            Assert.Equal("12m 4s", TravelFormat.Duration(12 * 60 + 4.9));
            Assert.Equal("4s", TravelFormat.Duration(4));
            Assert.Equal("0s", TravelFormat.Duration(0));
            Assert.Equal("Y1, D1, 0:00:00", TravelFormat.Date(0));
            Assert.Equal("Y14, D203, 3:50:35", TravelFormat.Date(13 * y + 202 * d + 3 * 3600 + 50 * 60 + 35));
            Assert.Equal("412.3 km", TravelFormat.Distance(412_300));
            Assert.Equal("842.113 Mm", TravelFormat.Distance(842_113_000));
            Assert.Equal("13.5924 Gm", TravelFormat.Distance(13_592_400_000));
            Assert.Equal("3.754 ly", TravelFormat.LightYears(3.754));
            Assert.Equal("11.51 ly", TravelFormat.LightYears(11.51));
            Assert.Equal("26,412 ly", TravelFormat.LightYears(26_412));
            Assert.Equal("53.7 km/s", TravelFormat.Speed(53_700));
            Assert.Equal("44,953 km/s", TravelFormat.Speed(44_953_000));
            Assert.Equal("0.15 c", TravelFormat.FractionOfC(0.15));
        }
    }
}
