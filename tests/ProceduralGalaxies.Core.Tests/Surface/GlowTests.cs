using System;
using System.Linq;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Systems;
using Xunit;
using Xunit.Abstractions;

namespace ProceduralGalaxies.Core.Tests.Surface
{
    /// <summary>P5 step 9: lava glow in the terrain field and the scaled glow map.</summary>
    public class GlowTests
    {
        private readonly ITestOutputHelper _out;
        public GlowTests(ITestOutputHelper output) => _out = output;

        private static (double x, double y, double z) Dir(int i, int n)
        {
            SurfaceGenerator.FibonacciDirection(i, n, out double x, out double y, out double z);
            return (x, y, z);
        }

        [Fact]
        public void OnlyLavaWorldsGlow_InTheirLowChannels()
        {
            int lavaWorlds = 0;
            foreach (var (body, ksp) in SurfaceBodies.All)
            {
                var field = new TerrainField(SurfaceGenerator.Generate(body, ksp)!);
                if (field.Spec.Glows && body.Kind != BodyKind.Lava) continue; // sulfur calderas: StyleTests
                const int n = 4000;
                int glowing = 0;
                double max = 0;
                for (int i = 0; i < n; i++)
                {
                    var (x, y, z) = Dir(i, n);
                    SurfaceSample s = field.Sample(x, y, z);
                    Assert.InRange(s.Glow, 0f, 1f);
                    if (body.Kind != BodyKind.Lava) { Assert.Equal(0f, s.Glow); continue; }
                    if (s.Glow > 0.05f) glowing++;
                    if (s.Glow > 0 && !field.Spec.Features.Any) Assert.True(s.A < 0.75f, "glow on high ground (band " + s.A + ")"); // summit calderas glow too
                    max = Math.Max(max, s.Glow);
                }
                if (body.Kind != BodyKind.Lava)
                {
                    Assert.Null(SurfaceTextures.BuildGlow(field, 64));
                    continue;
                }
                lavaWorlds++;
                double share = (double)glowing / n;
                _out.WriteLine(body.Id + ": " + (share * 100).ToString("F1") + " % glowing, peak " + max.ToString("F2"));
                Assert.InRange(share, 0.003, 0.35);
                Assert.True(max > 0.5, "peak glow " + max);
            }
            Assert.True(lavaWorlds > 0, "no lava world in the sample");
        }

        [Fact]
        public void GlowMap_HasAFullMipChain_MatchingTheSamples()
        {
            var (body, ksp) = SurfaceBodies.All.First(b => b.Body.Kind == BodyKind.Lava);
            var field = new TerrainField(SurfaceGenerator.Generate(body, ksp)!);
            byte[] map = SurfaceTextures.BuildGlow(field, 256)!;
            Assert.NotNull(map);
            int total = 0;
            for (int w = 256, h = 128; ; w = Math.Max(1, w / 2), h = Math.Max(1, h / 2))
            {
                total += w * h;
                if (w == 1 && h == 1) break;
            }
            Assert.Equal(total, map.Length);
            // Level 0 texel (i, j) is the sample at its centre, in the scaled UV layout.
            for (int k = 0; k < 50; k++)
            {
                int i = (k * 37) % 256, j = (k * 23) % 128;
                double lat = ((j + 0.5) / 128 - 0.5) * Math.PI, theta = (i + 0.5) / 256 * 2 * Math.PI;
                float g = field.Sample(Math.Cos(lat) * Math.Sin(theta), Math.Sin(lat), Math.Cos(lat) * Math.Cos(theta)).Glow;
                Assert.InRange(map[j * 256 + i], (int)Math.Round(g * 255) - 1, (int)Math.Round(g * 255) + 1);
            }
        }
    }
}
