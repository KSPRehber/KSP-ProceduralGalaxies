using System;
using ProceduralGalaxies.Core.Astro;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.MapData;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Systems;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.MapData
{
    public class StarColorTests
    {
        [Fact]
        public void Table_Has256EntriesInRangeWithMaxChannelOne()
        {
            Assert.Equal(256, StarColor.TableEntries);
            Assert.Equal(3 * 256, StarColor.TableRgb.Length);
            for (int i = 0; i < 256; i++)
            {
                float r = StarColor.TableRgb[3 * i], g = StarColor.TableRgb[3 * i + 1], b = StarColor.TableRgb[3 * i + 2];
                Assert.InRange(r, 0f, 1f);
                Assert.InRange(g, 0f, 1f);
                Assert.InRange(b, 0f, 1f);
                Assert.Equal(1f, Math.Max(r, Math.Max(g, b)), 4);
            }
        }

        [Fact]
        public void SunIsNearWhite()
        {
            SrgbColor c = StarColor.FromTemperature(5800);
            Assert.True(Math.Min(c.R, Math.Min(c.G, c.B)) > 0.995f, c.ToString());
            c = StarColor.FromTemperature(Units.SolarTeff);
            Assert.True(Math.Min(c.R, Math.Min(c.G, c.B)) > 0.99f, c.ToString());
        }

        [Fact]
        public void CoolIsRedHotIsBlue_AndBlueToRedRatioRisesWithTemperature()
        {
            SrgbColor m = StarColor.FromTemperature(3000), b = StarColor.FromTemperature(20000);
            Assert.True(m.R == 1f && m.B < 0.6f, m.ToString());
            Assert.True(b.B == 1f && b.R < 0.7f, b.ToString());
            double prev = -1;
            for (double t = 1000; t <= 50000; t *= 1.01)
            {
                SrgbColor c = StarColor.FromTemperature(t);
                double ratio = (c.B + 1e-6) / (c.R + 1e-6);
                Assert.True(ratio >= prev - 1e-6, "T=" + t);
                prev = ratio;
            }
        }

        [Fact]
        public void TableEntriesAreHitExactly_AndOutOfRangeClamps()
        {
            for (int i = 0; i < 256; i += 15)
            {
                double t = 1000 * Math.Pow(50, i / 255.0);
                SrgbColor c = StarColor.FromTemperature(t);
                Assert.Equal(StarColor.TableRgb[3 * i + 2], c.B, 4);
                Assert.Equal(StarColor.TableRgb[3 * i + 1], c.G, 4);
            }
            Assert.Equal(StarColor.FromTemperature(1000), StarColor.FromTemperature(10));
            Assert.Equal(StarColor.FromTemperature(50000), StarColor.FromTemperature(1e7));
            Assert.Equal(StarColor.FromTemperature(1000), StarColor.FromTemperature(double.NaN));
        }

        [Fact]
        public void SpecialKinds()
        {
            Assert.Equal(SrgbColor.Black, StarColor.For(StarKind.BlackHole, 0));
            Assert.False(StarColor.Emits(StarKind.BlackHole));
            Assert.True(StarColor.Emits(StarKind.NeutronStar));

            SrgbColor ns = StarColor.For(StarKind.NeutronStar, 0);
            Assert.True(ns.B >= ns.R && Math.Min(ns.R, ns.G) > 0.6f, ns.ToString());

            SrgbColor bd = StarColor.For(StarKind.BrownDwarf, 1300);
            Assert.True(bd.R > bd.G && bd.B > bd.G && bd.MaxChannel < 0.8f, "deep red/magenta and dim: " + bd);

            Assert.Equal(StarColor.FromTemperature(15000), StarColor.For(StarKind.WhiteDwarf, 15000));
            SrgbColor wd = StarColor.For(StarKind.WhiteDwarf, 0);
            Assert.True(wd.B == 1f, "white dwarf defaults to a hot colour");
        }

        [Fact]
        public void SrgbRoundTrip()
        {
            var c = new SrgbColor(0.2f, 0.5f, 0.9f);
            var (r, g, b) = c.ToLinear();
            SrgbColor back = SrgbColor.FromLinear(r, g, b);
            Assert.Equal(c.R, back.R, 5);
            Assert.Equal(c.G, back.G, 5);
            Assert.Equal(c.B, back.B, 5);
            Assert.Equal("#FFFFFF", SrgbColor.White.ToString());
        }
    }

    public class PhotometryTests
    {
        [Fact]
        public void Sun()
        {
            double mv = Photometry.AbsoluteVisualMagnitude(1, Units.SolarTeff);
            Assert.InRange(mv, 4.75, 4.90); // M_V(Sun) = 4.83
            Assert.InRange(Photometry.BolometricCorrectionV(5772), -0.10, -0.05);
            double au = Units.AU / Units.LightYear;
            Assert.InRange(Photometry.ApparentMagnitude(mv, au), -26.9, -26.6); // −26.74
        }

        [Fact]
        public void Sirius()
        {
            double mv = Photometry.AbsoluteVisualMagnitude(25.4, 9940);
            Assert.InRange(Photometry.ApparentMagnitude(mv, 8.6), -1.8, -1.1); // −1.46
        }

        [Fact]
        public void DistanceRelations()
        {
            Assert.Equal(3.0, Photometry.ApparentMagnitude(3.0, 10 * Photometry.LyPerParsec), 10);
            Assert.Equal(5 * Math.Log10(2), Photometry.ApparentMagnitude(0, 200) - Photometry.ApparentMagnitude(0, 100), 10);
            Assert.Equal(Photometry.ApparentMagnitude(1.5, 37), Photometry.ApparentMagnitudeFromDistanceSquared(1.5, 37 * 37), 10);
            double dmax = Photometry.MaxVisibleDistanceLy(4.8, 6.5);
            Assert.Equal(6.5, Photometry.ApparentMagnitude(4.8, dmax), 9);
            Assert.True(double.IsPositiveInfinity(Photometry.AbsoluteBolometricMagnitude(0)));
            Assert.False(double.IsInfinity(Photometry.ApparentMagnitude(0, 0)));
            Assert.Equal(100, Photometry.FluxRatio(0, 5), 9);
        }
    }

    public class StarEstimateTests
    {
        [Fact]
        public void MainSequenceSun()
        {
            StarEstimate e = StarEstimate.MainSequence(1.0);
            Assert.Equal(StarKind.MainSequence, e.Kind);
            Assert.Equal(1.0, e.LuminositySolar, 9);
            Assert.Equal(Units.SolarTeff, e.TemperatureK, 6);
            Assert.InRange(e.AbsoluteMagnitudeV, 4.75, 4.9);
            Assert.Equal(StarKind.BrownDwarf, StarEstimate.MainSequence(0.05).Kind);
        }

        [Fact]
        public void Evolved_MatchesSystemGeneratorPrimary()
        {
            var p = GalaxyParameters.Default;
            var gen = new SectorGenerator(0xC0FFEE, p);
            var sys = new SystemGenerator(p);
            int checkedStars = 0, nonMain = 0;
            // A disc sector and a halo sector (|z| > 2000 ly uses the other age range).
            foreach (var sector in new[] { new SectorCoord(132, 0, 0), new SectorCoord(20, -5, 33) })
            {
                int n = Math.Min(gen.StarCount(sector), 400);
                for (int i = 0; i < n; i++)
                {
                    StarRecord star = gen.GenerateStar(sector, i);
                    StarPhysics primary = sys.Generate(star).Primary;
                    StarEstimate e = StarEstimate.Evolved(star, p);
                    Assert.Equal(primary.Kind, e.Kind);
                    Assert.Equal(primary.LuminositySolar, e.LuminositySolar);
                    Assert.Equal(primary.TemperatureK, e.TemperatureK);
                    if (e.Kind != StarKind.MainSequence) nonMain++;
                    checkedStars++;
                }
            }
            Assert.True(checkedStars > 100, "stars checked: " + checkedStars);
            Assert.True(nonMain > 0, "expected some brown dwarfs or remnants");
        }

        [Fact]
        public void BlackHoleDoesNotEmit()
        {
            var e = StarEstimate.FromPhysics(StellarModel.Evolve(40, 9, 10, 50));
            Assert.Equal(StarKind.BlackHole, e.Kind);
            Assert.True(double.IsPositiveInfinity(e.AbsoluteMagnitudeV));
        }
    }

    public class SpriteMappingTests
    {
        [Fact]
        public void FadesInAtLimitThenGrows()
        {
            var s = new SpriteMapping(limitingMagnitude: 6.5, fadeMagnitudes: 1.5, saturationMagnitude: -1.5, minSizePx: 1, maxSizePx: 3);
            Assert.False(s.Map(6.5).Visible);
            Assert.False(s.Map(9).Visible);
            Assert.False(s.Map(double.NaN).Visible);
            Assert.Equal(0.5f, s.Map(5.75).Alpha, 5);
            Assert.Equal(1f, s.Map(5.75).SizePx);
            Assert.Equal(1f, s.Map(5.0).Alpha);
            Assert.Equal(3f, s.Map(-1.5).SizePx, 5);
            Assert.Equal(3f, s.Map(-27).SizePx, 5);
            float prevA = 0, prevS = 0;
            for (double m = 7; m > -3; m -= 0.05)
            {
                var a = s.Map(m);
                Assert.True(a.Alpha >= prevA && a.SizePx >= prevS);
                prevA = a.Alpha;
                prevS = a.SizePx;
            }
        }

        [Fact]
        public void WithLimitingMagnitude_ShiftsTheCurve()
        {
            var s = SpriteMapping.Default.WithLimitingMagnitude(8.5);
            Assert.Equal(SpriteMapping.Default.Map(4.0).SizePx, s.Map(6.0).SizePx, 5);
            Assert.Throws<ArgumentOutOfRangeException>(() => new SpriteMapping(6, 1, 5.5));
        }
    }
}
