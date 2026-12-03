using System;
using System.Collections.Generic;
using System.Linq;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Systems;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Surface
{
    public class CloudTests
    {
        private static readonly Lazy<List<KspBodySpec>> Bodies = new Lazy<List<KspBodySpec>>(() =>
        {
            var stars = new SectorGenerator(0x92678FBC1719A9CBUL, GalaxyParameters.Default);
            var systems = new SystemGenerator(GalaxyParameters.Default);
            var mapper = new KspMapper(ScaleProfile.Stock, PoolLimits.Default);
            var sector = new SectorCoord(420, 0, 0);
            var list = new List<KspBodySpec>();
            for (int i = 0; i < 160; i++) list.AddRange(mapper.Map(systems.Generate(stars.GenerateStar(sector, i))).Bodies);
            return list;
        });

        [Fact]
        public void OnlySolidBodiesWithAir_HaveClouds()
        {
            foreach (KspBodySpec b in Bodies.Value)
            {
                CloudLook? c = CloudLook.For(b);
                bool expected = b.HasSolidSurface && b.Atmosphere != null && b.Atmosphere.PressureSeaLevelKPa >= CloudLook.MinPressureKPa;
                Assert.Equal(expected, c != null);
                if (c == null) continue;
                Assert.InRange(c.Coverage, 0.02, 1);
                Assert.InRange(c.Opacity, 0.3, 1);
                Assert.True(c.AltitudeM > 0 && c.AltitudeM < b.Atmosphere!.DepthM, b.Id + ": clouds above the air");
            }
        }

        [Fact]
        public void SeveralKindsOccurNearHome()
        {
            var kinds = Bodies.Value.Select(CloudLook.For).Where(c => c != null).Select(c => c!.Kind).Distinct().ToList();
            Assert.True(kinds.Count >= 4, "kinds: " + string.Join(", ", kinds));
        }

        [Fact]
        public void CoverMaps_MatchTheirCoverage_AndRepeat()
        {
            foreach (CloudKind kind in Enum.GetValues(typeof(CloudKind)))
            {
                KspBodySpec? b = Bodies.Value.FirstOrDefault(x => CloudLook.For(x)?.Kind == kind);
                if (b == null) continue;
                CloudLook c = CloudLook.For(b)!;
                const int w = 256, h = 128;
                byte[] a = CloudLook.Build(c, w), again = CloudLook.Build(c, w);
                Assert.Equal(a, again);
                int total = 0;
                for (int lw = w, lh = h; ; lw = Math.Max(1, lw / 2), lh = Math.Max(1, lh / 2))
                {
                    total += lw * lh;
                    if (lw == 1 && lh == 1) break;
                }
                Assert.Equal(total, a.Length);
                double sum = 0, area = 0;
                for (int j = 0; j < h; j++)
                {
                    double cos = Math.Cos(((j + 0.5) / h - 0.5) * Math.PI);
                    for (int i = 0; i < w; i++) { sum += a[j * w + i] / 255.0 * cos; area += cos; }
                }
                Assert.InRange(sum / area, c.Coverage - 0.07, c.Coverage + 0.07);
            }
        }
    }
}
