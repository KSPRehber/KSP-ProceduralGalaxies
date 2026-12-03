using System;
using System.Linq;
using ProceduralGalaxies.Core.Imaging;
using ProceduralGalaxies.Core.Surface;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Surface
{
    public class TextureTests
    {
        [Theory]
        [InlineData(2048, 1024, true, 2796240)] // research 16 §3: 2048×1024 DXT5 with mips
        [InlineData(1024, 512, false, 349544)] // 256×128 blocks × 8 bytes, then each mip down to 1×1
        public void ChainSize_MatchesUnity(int w, int h, bool bc3, int bytes)
        {
            Assert.Equal(bytes, Dxt.ChainSize(w, h, bc3));
            Assert.Equal(w == 2048 ? 12 : 11, Dxt.MipCount(w, h));
        }

        [Fact]
        public void Bc3_RoundTripIsClose()
        {
            const int w = 64, h = 32;
            var img = new byte[w * h * 4];
            var rnd = new Random(4);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int p = (y * w + x) * 4;
                    // Smooth gradients plus a little noise, like a planet map; alpha in two levels like land and sea gloss.
                    img[p] = (byte)(x * 4);
                    img[p + 1] = (byte)(255 - y * 6);
                    img[p + 2] = (byte)Math.Min(255, 40 + (x + y) * 2 + rnd.Next(6));
                    img[p + 3] = (byte)(x < 30 ? 20 : 200);
                }
            byte[] data = Dxt.EncodeWithMips(img, w, h, true);
            Assert.Equal(Dxt.ChainSize(w, h, true), data.Length);
            byte[] back = Dxt.DecodeLevel0(data, w, h, true);
            double sum = 0;
            int worst = 0;
            for (int i = 0; i < img.Length; i++)
            {
                int d = Math.Abs(img[i] - back[i]);
                sum += d;
                worst = Math.Max(worst, d);
            }
            Assert.True(sum / img.Length < 4, "mean error " + sum / img.Length);
            Assert.True(worst < 40, "worst error " + worst);
        }

        [Fact]
        public void Bc1_KeepsFlatBlocksExact()
        {
            var img = Enumerable.Repeat((byte)0, 16 * 4).ToArray();
            for (int i = 0; i < 16; i++)
            {
                img[i * 4] = 248;
                img[i * 4 + 1] = 252;
                img[i * 4 + 2] = 8;
                img[i * 4 + 3] = 255;
            }
            byte[] back = Dxt.DecodeLevel0(Dxt.EncodeWithMips(img, 4, 4, false), 4, 4, false);
            for (int i = 0; i < 16; i++)
            {
                Assert.InRange(back[i * 4], 246, 250);
                Assert.InRange(back[i * 4 + 1], 250, 254);
                Assert.InRange(back[i * 4 + 2], 6, 10);
            }
        }

        [Fact]
        public void SurfaceTextures_HaveFullChainsAndOceanGloss()
        {
            var (body, ksp) = SurfaceBodies.All.First(b => b.Body.Kind == Core.Systems.BodyKind.Ocean);
            var field = new TerrainField(SurfaceGenerator.Generate(body, ksp)!);
            SurfaceTextureData t = SurfaceTextures.Build(field, 128);
            Assert.Equal(128, t.Width);
            Assert.Equal(64, t.Height);
            Assert.Equal(Dxt.ChainSize(128, 64, true), t.Color.Length);
            Assert.Equal(Dxt.ChainSize(128, 64, true), t.Normal!.Length);
            byte[] color = Dxt.DecodeLevel0(t.Color, 128, 64, true);
            int glossy = 0;
            for (int i = 0; i < 128 * 64; i++) if (color[i * 4 + 3] > 150) glossy++;
            Assert.InRange(glossy / (128.0 * 64), 0.3, 0.9); // the sea shines, land does not
            byte[] normal = Dxt.DecodeLevel0(t.Normal!, 128, 64, true);
            for (int i = 0; i < 128 * 64; i++) Assert.InRange(normal[i * 4], 240, 255); // R = 255 layout
        }

        [Fact]
        public void SurfaceTextures_WithoutNormals_GiveTheSameColourMap()
        {
            var (body, ksp) = SurfaceBodies.All.First(b => b.Body.Kind == Core.Systems.BodyKind.Rocky);
            var field = new TerrainField(SurfaceGenerator.Generate(body, ksp)!);
            SurfaceTextureData both = SurfaceTextures.Build(field, 256), colour = SurfaceTextures.Build(field, 256, normals: false);
            Assert.Null(colour.Normal);
            Assert.Equal(both.Color, colour.Color);
        }

        [Fact]
        public void GiantLook_CloseUp_IsTheBaseMapWithFinerDetail()
        {
            Assert.True(Core.Model.Vbid.TryParse("G92678FBC1719A9CB/S420.0.0/144/8", out Core.Model.Vbid? id));
            GiantLookData baseMap = GiantLook.Build(id!, Core.Systems.BodyKind.GasGiant, 120);
            GiantLookData same = GiantLook.Build(id!, Core.Systems.BodyKind.GasGiant, 120, GiantLook.BaseWidth);
            Assert.Equal(baseMap.Pattern, same.Pattern);
            Assert.Equal(baseMap.Ramps[0], same.Ramps[0]);

            GiantLookData close = GiantLook.Build(id!, Core.Systems.BodyKind.GasGiant, 120, 2 * GiantLook.BaseWidth);
            Assert.Equal(4096, close.Width);
            Assert.Equal(2048, close.Height);
            Assert.Equal(Dxt.ChainSize(4096, 2048, false), close.PatternDxt1.Length);
            // Averaged back down 2 × 2 it is close to the base map; what it adds is fine detail.
            int w = baseMap.Width, h = baseMap.Height;
            double diff = 0, detail = 0;
            for (int j = 0; j < h; j++)
                for (int i = 0; i < w; i++)
                {
                    int a = close.Pattern[(2 * j) * 2 * w + 2 * i], b = close.Pattern[(2 * j) * 2 * w + 2 * i + 1];
                    int c = close.Pattern[(2 * j + 1) * 2 * w + 2 * i], d = close.Pattern[(2 * j + 1) * 2 * w + 2 * i + 1];
                    double mean = (a + b + c + d) / 4.0;
                    diff += Math.Abs(mean - baseMap.Pattern[j * w + i]);
                    detail += Math.Abs(a - mean) + Math.Abs(b - mean) + Math.Abs(c - mean) + Math.Abs(d - mean);
                }
            diff /= w * h;
            detail /= 4.0 * w * h;
            Assert.True(diff < 8, "mean difference from the base map " + diff);
            Assert.True(detail > 0.05, "no added detail: " + detail);
        }
    }
}
