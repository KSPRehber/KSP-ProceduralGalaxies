using System;
using System.Collections.Generic;
using System.Linq;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Systems;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Surface
{
    /// <summary>Looks phase B1: giants by temperature class and colour family.</summary>
    public class GiantLookTests
    {
        private static Vbid Id(int planet) => new Vbid(0x92678FBC1719A9CBUL, new SectorCoord(420, 0, 0), 7).Child(planet);

        [Theory]
        [InlineData(BodyKind.GasGiant, 100, GiantLook.GiantClass.Ammonia)]
        [InlineData(BodyKind.GasGiant, 200, GiantLook.GiantClass.Water)]
        [InlineData(BodyKind.HotJupiter, 600, GiantLook.GiantClass.Cloudless)]
        [InlineData(BodyKind.HotJupiter, 1000, GiantLook.GiantClass.Alkali)]
        [InlineData(BodyKind.HotJupiter, 1600, GiantLook.GiantClass.Silicate)]
        [InlineData(BodyKind.MiniNeptune, 100, GiantLook.GiantClass.IceGiant)]
        [InlineData(BodyKind.MiniNeptune, 400, GiantLook.GiantClass.Cloudless)]
        [InlineData(BodyKind.IceGiant, 60, GiantLook.GiantClass.IceGiant)]
        [InlineData(BodyKind.IceGiant, 400, GiantLook.GiantClass.IceGiant)]
        public void ClassOf_FollowsTemperature(BodyKind kind, double tempK, GiantLook.GiantClass expected) =>
            Assert.Equal(expected, GiantLook.ClassOf(kind, tempK));

        // The ramp's middle colour (stop at v = 0.5), as an RGB triple.
        private static (int r, int g, int b) Mid(GiantLookData g)
        {
            int p = (GiantLook.RampHeight / 2 * 2) * 4;
            return (g.Ramps[0][p], g.Ramps[0][p + 1], g.Ramps[0][p + 2]);
        }

        [Fact]
        public void EveryClass_HasItsOwnColours()
        {
            var mids = new Dictionary<GiantLook.GiantClass, (int r, int g, int b)>();
            foreach (var (kind, t) in new[] { (BodyKind.GasGiant, 100.0), (BodyKind.GasGiant, 250.0), (BodyKind.HotJupiter, 600.0),
                                               (BodyKind.HotJupiter, 1000.0), (BodyKind.HotJupiter, 1600.0) })
                mids[GiantLook.ClassOf(kind, t)] = Mid(GiantLook.Build(Id(0), kind, t, 64));
            Assert.Equal(5, mids.Count);
            // Cloudless is blue, alkali and silicate are dark, water clouds are bright.
            var cl = mids[GiantLook.GiantClass.Cloudless];
            Assert.True(cl.b > cl.r + 40, "cloudless not blue: " + cl);
            Assert.True(mids[GiantLook.GiantClass.Alkali].r + mids[GiantLook.GiantClass.Alkali].g < 200);
            Assert.True(mids[GiantLook.GiantClass.Silicate].r + mids[GiantLook.GiantClass.Silicate].g < 250);
            var w = mids[GiantLook.GiantClass.Water];
            Assert.True(w.r > 180 && w.g > 180 && w.b > 180, "water clouds not bright: " + w);
        }

        [Fact]
        public void IceGiants_ComeInSeveralColourFamilies()
        {
            var families = new HashSet<(int, int, int)>();
            for (int i = 0; i < 40; i++)
            {
                var m = Mid(GiantLook.Build(Id(i), BodyKind.IceGiant, 60, 64));
                families.Add((m.r / 40, m.g / 40, m.b / 40)); // coarse buckets: tone and hue jitter stay in one bucket
            }
            Assert.True(families.Count >= 4, "only " + families.Count + " colour families among 40 ice giants");
        }

        [Fact]
        public void Build_StaysDeterministic()
        {
            var a = GiantLook.Build(Id(3), BodyKind.MiniNeptune, 420, 64);
            var b = GiantLook.Build(Id(3), BodyKind.MiniNeptune, 420, 64);
            Assert.Equal(a.Pattern, b.Pattern);
            Assert.Equal(a.Ramps[0], b.Ramps[0]);
        }
            [Theory]
        [InlineData(BodyKind.HotJupiter, 1000)] // alkali: dark brown to purple
        [InlineData(BodyKind.MiniNeptune, 1000)]
        [InlineData(BodyKind.HotJupiter, 1600)] // silicate: dark grey-red
        public void DarkGiants_GetADuskyRimInTheirBandHue(BodyKind kind, double tempK)
        {
            for (int p = 0; p < 12; p++)
            {
                SurfaceColor rim = GiantLook.RimColor(Id(p), kind, tempK);
                double max = Math.Max(rim.R, Math.Max(rim.G, rim.B));
                Assert.InRange(max, 0.3, 0.95);
                Assert.True(rim.R >= rim.B, "rim leans red like the bands, not lavender: " + rim);
            }
        }

        [Theory]
        [InlineData(BodyKind.GasGiant, 100)]
        [InlineData(BodyKind.GasGiant, 200)]
        [InlineData(BodyKind.HotJupiter, 600)]
        [InlineData(BodyKind.IceGiant, 60)]
        public void BrightGiants_KeepTheirSkyColourAsRim(BodyKind kind, double tempK)
        {
            for (int p = 0; p < 12; p++)
                Assert.Equal(GiantLook.SkyColor(Id(p), kind, tempK), GiantLook.RimColor(Id(p), kind, tempK));
        }
    }
}
