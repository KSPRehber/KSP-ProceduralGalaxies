using System;
using System.Globalization;
using System.Threading;
using ProceduralGalaxies.Core.Browse;
using ProceduralGalaxies.Core.Model;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Browse
{
    public class FormatAndLiveTests
    {
        [Theory]
        [InlineData(3.7541, "3.754 ly")]
        [InlineData(11.514, "11.51 ly")]
        [InlineData(26412.4, "26,412 ly")]
        [InlineData(-0.0001, "0.000 ly")]
        public void LightYears(double v, string text) => Assert.Equal(text, BrowseFormat.LightYears(v));

        [Theory]
        [InlineData(412_300, "412.3 km")]
        [InlineData(842_113_000, "842.113 Mm")]
        [InlineData(13_592_400_000, "13.5924 Gm")]
        [InlineData(-5_000, "-5.0 km")]
        public void SystemDistance(double m, string text) => Assert.Equal(text, BrowseFormat.SystemDistance(m));

        [Fact]
        public void OtherFormats()
        {
            Assert.Equal("53.7 km/s", BrowseFormat.KilometresPerSecond(53.72));
            Assert.Equal("44,953 km/s", BrowseFormat.KilometresPerSecond(44953.2));
            Assert.Equal("0.71 Msun", BrowseFormat.SolarMass(0.7149));
            Assert.Equal("0.075 Msun", BrowseFormat.SolarMass(0.0751));
            Assert.Equal("4,150,000 Msun", BrowseFormat.SolarMass(4.15e6));
            Assert.Equal("1.07 Lsun", BrowseFormat.SolarLuminosity(1.071));
            Assert.Equal("2.50e-5 Lsun", BrowseFormat.SolarLuminosity(2.5e-5));
            Assert.Equal("5,780 K", BrowseFormat.Kelvin(5776));
            Assert.Equal("11.72 m/s² (1.20 g)", BrowseFormat.SurfaceGravity(11.72));
            Assert.Equal("3.531e12 m³/s²", BrowseFormat.GravParameter(3.5314e12));
            Assert.Equal("+12.34 ly", BrowseFormat.SignedLightYears(12.341));
            Assert.Equal("-3.10 ly", BrowseFormat.SignedLightYears(-3.1));
            Assert.Equal("receding 1.2 km/s", BrowseFormat.RangeRate(1.21));
            Assert.Equal("closing 1.2 km/s", BrowseFormat.RangeRate(-1.21));
            Assert.Equal("0.15 c", BrowseFormat.FractionOfC(0.15));
            Assert.Equal("12.2016°", BrowseFormat.Degrees(12.20161, 4));
            Assert.Equal(BrowseFormat.NotAvailable, BrowseFormat.SystemDistance(double.NaN));
            Assert.Equal("BD", BrowseFormat.ClassShort(SpectralClass.BrownDwarf));
            Assert.Equal("K class", BrowseFormat.ClassBadge(SpectralClass.K));
            Assert.Equal("1 planet, 9 moons", BrowseFormat.PlanetsAndMoons(1, 9));
            Assert.Equal(270, BrowseFormat.ToDegrees360(-Math.PI / 2), 9);
        }

        [Fact]
        public void KspTime_UsesSixHourDaysAnd426DayYears()
        {
            const double day = 6 * 3600, year = 426 * day;
            Assert.Equal("85y 350d 4h", BrowseFormat.KspDuration(85 * year + 350 * day + 4 * 3600 + 59));
            Assert.Equal("1d 5h 53m", BrowseFormat.KspDuration(day + 5 * 3600 + 53 * 60 + 10));
            Assert.Equal("3h 12m", BrowseFormat.KspDuration(3 * 3600 + 12 * 60));
            Assert.Equal("12m 4s", BrowseFormat.KspDuration(12 * 60 + 4));
            Assert.Equal("-12m 4s", BrowseFormat.KspDuration(-(12 * 60 + 4)));
            Assert.Equal("Y14, D203, 3:50:35", BrowseFormat.KspDate(13 * year + 202 * day + 3 * 3600 + 50 * 60 + 35.9));
            Assert.Equal("Y1, D1, 0:00:00", BrowseFormat.KspDate(0));
        }

        [Fact]
        public void Formatting_IgnoresTheThreadCulture()
        {
            var saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                Assert.Equal("26,412 ly", BrowseFormat.LightYears(26412));
                Assert.Equal("3.754 ly", BrowseFormat.LightYears(3.754));
                Assert.Equal("3.754 ly", LiveQuantizer.Format(LiveFormat.LightYears, 3.754));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }

        [Theory]
        [InlineData(LiveFormat.LightYears, new[] { 3.7541, 11.514, 26412.4, -2.5 })]
        [InlineData(LiveFormat.SystemDistance, new[] { 412_300.0, 842_113_000, 13_592_400_000, -5_000 })]
        [InlineData(LiveFormat.KilometresPerSecond, new[] { 53.72, 44953.2, -1.0 })]
        [InlineData(LiveFormat.RangeRate, new[] { 1.21, -1.21, 1500.4 })]
        [InlineData(LiveFormat.MetresPerSecond, new[] { 2296.43 })]
        [InlineData(LiveFormat.KspDuration, new[] { 3e9, 1e5, 4000.0, 724, -724 })]
        [InlineData(LiveFormat.KspDate, new[] { 1.234e8, 0 })]
        public void LiveText_MatchesTheFormatter(LiveFormat format, double[] values)
        {
            foreach (double v in values)
            {
                string expected = format switch
                {
                    LiveFormat.LightYears => BrowseFormat.LightYears(v),
                    LiveFormat.SystemDistance => BrowseFormat.SystemDistance(v),
                    LiveFormat.KilometresPerSecond => BrowseFormat.KilometresPerSecond(v),
                    LiveFormat.RangeRate => BrowseFormat.RangeRate(v),
                    LiveFormat.MetresPerSecond => BrowseFormat.MetresPerSecond(v),
                    LiveFormat.KspDuration => BrowseFormat.KspDuration(v),
                    _ => BrowseFormat.KspDate(v),
                };
                Assert.Equal(expected, LiveQuantizer.Format(format, v));
            }
        }

        [Fact]
        public void LiveCell_WritesOnlyWhenTheShownValueChanges()
        {
            var cell = new LiveCell(LiveFormat.Degrees4, "ν ");
            Assert.True(cell.Update(12.20161));
            Assert.Equal("ν 12.2016°", cell.Text);
            Assert.False(cell.Update(12.20163));      // same at 4 decimals
            Assert.True(cell.Update(12.20171));
            Assert.Equal("ν 12.2017°", cell.Text);
            cell.Invalidate();
            Assert.True(cell.Update(12.20171));
            Assert.True(cell.Update(double.NaN));
            Assert.Equal("ν " + BrowseFormat.NotAvailable, cell.Text);
            Assert.False(cell.Update(double.NaN));

            var dist = new LiveCell(LiveFormat.LightYears);
            Assert.True(dist.Update(9.9994));
            Assert.False(dist.Update(9.99949));
            Assert.True(dist.Update(10.004));          // band change rewrites
            Assert.Equal("10.00 ly", dist.Text);
        }

        [Fact]
        public void TickCounter_ReportsLastTick()
        {
            var counter = new LiveTickCounter();
            var a = new LiveCell(LiveFormat.LightYears);
            var b = new LiveCell(LiveFormat.LightYears);
            counter.Track(a.Update(1));
            counter.Track(b.Update(2));
            counter.EndTick();
            Assert.Equal(2, counter.LastRewritten);
            counter.Track(a.Update(1));
            counter.Track(b.Update(2.5));
            counter.EndTick();
            Assert.Equal(1, counter.LastRewritten);
            Assert.Equal(2, counter.LastCells);
            Assert.Equal("Live 5 Hz · 1 of 2 visible values rewritten last tick", counter.FooterText(5));
        }

        [Fact]
        public void LatestResult_DropsStaleResults()
        {
            var slot = new LatestResult<string>();
            long g1 = slot.Request();
            long g2 = slot.Request();
            Assert.False(slot.Offer(g1, "old"));
            Assert.True(slot.Offer(g2, "new"));
            Assert.True(slot.TryTake(out string? r));
            Assert.Equal("new", r);
            Assert.False(slot.TryTake(out _));
            long g3 = slot.Request();
            Assert.True(slot.Offer(g3, "a"));
            slot.Request();
            Assert.False(slot.TryTake(out _));   // became stale while pending
        }
    }
}
