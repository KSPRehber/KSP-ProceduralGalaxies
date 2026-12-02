using System;
using System.Diagnostics;
using System.Threading;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Map;
using Xunit;
using Xunit.Abstractions;

namespace ProceduralGalaxies.Core.Tests.Map
{
    public class GalaxyImageTests
    {
        private const ulong Seed = 0xC0FFEE;
        private static readonly GalaxyParameters P = GalaxyParameters.Default;
        private static readonly Lazy<GalaxyImageData> Image512 = new Lazy<GalaxyImageData>(() => GalaxyImageBaker.Bake(Seed, P, 512));
        private readonly ITestOutputHelper _out;

        public GalaxyImageTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void Bake1024_IsTimedAndSavedForReview()
        {
            // Warm up twice so tiered JIT has optimised the hot loops (Mono compiles once; this measures steady state).
            GalaxyImageBaker.Bake(Seed, P, 256);
            GalaxyImageBaker.Bake(Seed, P, 256, 1);
            var sw = Stopwatch.StartNew();
            GalaxyImageData image = GalaxyImageBaker.Bake(Seed, P, 1024);
            double parallelMs = sw.Elapsed.TotalMilliseconds;
            sw.Restart();
            GalaxyImageBaker.Bake(Seed, P, 1024, 4);
            double fourMs = sw.Elapsed.TotalMilliseconds;
            sw.Restart();
            GalaxyImageBaker.Bake(Seed, P, 1024, 1);
            double serialMs = sw.Elapsed.TotalMilliseconds;
            string path = MapPreview.SaveGalaxy(image, "galaxy-" + Seed.ToString("X") + "-1024");
            _out.WriteLine($"1024² bake: {parallelMs:0} ms on all {Environment.ProcessorCount} cores, {fourMs:0} ms on 4 threads, " +
                $"{serialMs:0} ms on one thread; {new GalaxyLook(Seed, P).KnotCount} knots; {image.Rgba.Length / 1048576.0:0.0} MB with mips");
            _out.WriteLine("preview: " + path);
            Assert.Equal(1024, image.Size);
        }

        [Fact]
        public void Bake_IsDeterministic_AtAnyThreadCount()
        {
            byte[] a = GalaxyImageBaker.Bake(Seed, P, 256).Rgba;
            byte[] b = GalaxyImageBaker.Bake(Seed, P, 256).Rgba;
            byte[] serial = GalaxyImageBaker.Bake(Seed, P, 256, 1).Rgba;
            byte[] three = GalaxyImageBaker.Bake(Seed, P, 256, 3).Rgba;
            Assert.Equal(a, b);
            Assert.Equal(a, serial);
            Assert.Equal(a, three);
            Assert.NotEqual(a, GalaxyImageBaker.Bake(Seed + 1, P, 256).Rgba); // knots and texture follow the seed
        }

        [Fact]
        public void ColumnDensity_IsTheGeneratorsShape_ToTheBit()
        {
            var look = new GalaxyLook(Seed, P);
            var arms = new SpiralArms(P);
            int checkedArms = 0;
            for (double x = -59_000; x <= 59_000; x += 1_237)
                for (double y = -59_000; y <= 59_000; y += 1_511)
                {
                    double r = DetMath.Sqrt(x * x + y * y);
                    double s = look.ColumnDensity(x, y, out _, out _);
                    if (r > P.MaxRadiusLy)
                    {
                        Assert.Equal(0, s);
                        continue;
                    }
                    double expected = DetMath.Exp(-r / P.DiscScaleLengthLy) * arms.DensityFactor(x, y);
                    Assert.Equal(expected, s);
                    if (arms.DensityFactor(x, y) != 1) checkedArms++;
                }
            Assert.True(checkedArms > 1000, checkedArms.ToString());
        }

        [Fact]
        public void MipChain_LayoutAndBoxFilter()
        {
            GalaxyImageData img = Image512.Value;
            Assert.Equal(10, img.MipCount);
            Assert.Equal(P.MaxRadiusLy, img.HalfWidthLy);
            int offset = 0;
            for (int m = 0; m < img.MipCount; m++)
            {
                Assert.Equal(512 >> m, img.MipSize(m));
                Assert.Equal(offset, img.MipOffset(m));
                Assert.Equal(4 * (512 >> m) * (512 >> m), img.MipByteCount(m));
                offset += img.MipByteCount(m);
            }
            Assert.Equal(offset, img.Rgba.Length);
            Assert.Equal(1, img.MipSize(img.MipCount - 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => img.MipSize(img.MipCount));

            for (int i = 3; i < img.Rgba.Length; i += 4) Assert.Equal(255, img.Rgba[i]);

            // Level 1 is the 2 × 2 mean of level 0 in linear light, re-encoded.
            for (int row = 0; row < 256; row += 17)
                for (int col = 0; col < 256; col += 13)
                {
                    int o = img.TexelOffset(col, row, 1);
                    for (int c = 0; c < 3; c++)
                    {
                        float sum = Lin(img, 2 * col, 2 * row, c) + Lin(img, 2 * col + 1, 2 * row, c) + Lin(img, 2 * col, 2 * row + 1, c) +
                            Lin(img, 2 * col + 1, 2 * row + 1, c);
                        Assert.Equal(SrgbBytes.Encode(sum * 0.25f), img.Rgba[o + c]);
                    }
                }
        }

        private static float Lin(GalaxyImageData img, int col, int row, int channel) => SrgbBytes.ToLinear[img.Rgba[img.TexelOffset(col, row) + channel]];

        [Fact]
        public void Texels_RunFromMinusXMinusY_RowZeroAtTheBottom()
        {
            GalaxyImageData img = Image512.Value;
            var (x0, y0) = img.TexelCentre(0, 0);
            Assert.True(x0 < -59_000 && y0 < -59_000);
            var (x1, y1) = img.TexelCentre(511, 0);
            Assert.True(x1 > 59_000 && y1 < -59_000); // column grows toward +X
            var (_, y2) = img.TexelCentre(0, 511);
            Assert.True(y2 > 59_000); // row grows toward +Y
            Assert.Equal((300, 256), img.TexelAt(img.TexelCentre(300, 256).xLy, img.TexelCentre(300, 256).yLy));
            var (colRight, rowRight) = img.TexelAt(20_000, 0);
            Assert.True(colRight > 256 && rowRight == 256, "+X lies right of the centre");
            Assert.Equal(img.TexelOffset(colRight, rowRight), 4 * (rowRight * 512 + colRight));

            // Corners lie outside the disc: black, opaque.
            int corner = img.TexelOffset(0, 511);
            Assert.Equal(new byte[] { 0, 0, 0, 255 }, new[] { img.Rgba[corner], img.Rgba[corner + 1], img.Rgba[corner + 2], img.Rgba[corner + 3] });
        }

        [Theory]
        [InlineData(13_000)]
        [InlineData(18_000)]
        [InlineData(26_880)]
        [InlineData(36_000)]
        [InlineData(45_000)]
        public void ArmCrests_AreBrighterThanTheInterArmMidpoint_AtTheSameRadius(double radius)
        {
            // Walk the circle and take, for each arm, the brightest crest sample and the darkest midpoint sample, both
            // located with SpiralArms.Nearest: if the image were mirrored, rotated or wound the other way, the bright texels
            // would not follow the arms' offsets.
            GalaxyImageData img = Image512.Value;
            var arms = new SpiralArms(P);
            double sigma = P.ArmWidthMilliRad / 1000.0, period = 2 * Math.PI / P.ArmCount;
            for (int arm = 0; arm < P.ArmCount; arm++)
            {
                double crest = -1, mid = double.MaxValue;
                int crestHits = 0, midHits = 0;
                for (int k = 0; k < 4096; k++)
                {
                    double theta = 2 * Math.PI * k / 4096;
                    double x = radius * DetMath.Cos(theta), y = radius * DetMath.Sin(theta);
                    var (a, off) = arms.Nearest(x, y);
                    if (a != arm) continue;
                    double v = Brightness(img, x, y);
                    if (Math.Abs(off) < 0.15 * sigma)
                    {
                        crest = Math.Max(crest, v);
                        crestHits++;
                    }
                    else if (Math.Abs(Math.Abs(off) - period / 2) < 0.15 * sigma)
                    {
                        mid = Math.Min(mid, v);
                        midHits++;
                    }
                }
                Assert.True(crestHits > 0 && midHits > 0);
                Assert.True(crest > 1.4 * mid, $"arm {arm} at {radius} ly: crest {crest:0.000} vs midpoint {mid:0.000}");
            }
        }

        [Fact]
        public void CoreIsWarmAndBright_OuterDiscStaysVisible()
        {
            GalaxyImageData img = Image512.Value;
            int c = img.TexelOffset(256, 256);
            Assert.True(img.Rgba[c] >= 230, "core near white");
            Assert.True(img.Rgba[c] >= img.Rgba[c + 2], "core warm (red ≥ blue)");
            // An arm crest at 50 000 ly is faint but not black.
            var arms = new SpiralArms(P);
            double best = 0;
            for (int k = 0; k < 4096; k++)
            {
                double theta = 2 * Math.PI * k / 4096, x = 50_000 * DetMath.Cos(theta), y = 50_000 * DetMath.Sin(theta);
                if (Math.Abs(arms.Nearest(x, y).offsetRad) < 0.05) best = Math.Max(best, Brightness(img, x, y));
            }
            Assert.InRange(best, 0.02, 0.4);
            // Beyond the rim (plus one texel of filtering): black.
            int outside = 0;
            for (int row = 0; row < 512; row++)
                for (int col = 0; col < 512; col++)
                {
                    var (x, y) = img.TexelCentre(col, row);
                    if (Math.Sqrt(x * x + y * y) <= P.MaxRadiusLy + img.TexelSizeLy()) continue;
                    outside++;
                    int o = img.TexelOffset(col, row);
                    Assert.True(img.Rgba[o] == 0 && img.Rgba[o + 1] == 0 && img.Rgba[o + 2] == 0);
                }
            Assert.True(outside > 50_000);
        }

        [Fact]
        public void Bake_ChecksArguments_AndCancels()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => GalaxyImageBaker.Bake(Seed, P, 1000));
            Assert.Throws<ArgumentOutOfRangeException>(() => GalaxyImageBaker.Bake(Seed, P, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => GalaxyImageBaker.Bake(Seed, P, 64, 0));
            Assert.Throws<ArgumentNullException>(() => GalaxyImageBaker.Bake(Seed, null!, 64));
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            Assert.ThrowsAny<OperationCanceledException>(() => GalaxyImageBaker.Bake(Seed, P, 256, cts.Token));
            GalaxyImageData one = GalaxyImageBaker.Bake(Seed, P, 1);
            Assert.Equal(1, one.MipCount);
            Assert.Equal(4, one.Rgba.Length);
        }

        [Fact]
        public void ArmlessGalaxy_BakesAPlainDisc()
        {
            var plain = new GalaxyParameters(armCount: 0);
            GalaxyImageData img = GalaxyImageBaker.Bake(Seed, plain, 128);
            Assert.Equal(0, new GalaxyLook(Seed, plain).KnotCount);
            // Rotationally symmetric: the same brightness at the same radius in four directions.
            double a = Brightness(img, 20_000, 0), b = Brightness(img, 0, 20_000), c = Brightness(img, -20_000, 0), d = Brightness(img, 0, -20_000);
            Assert.True(a > 0.1);
            Assert.InRange(b, a - 0.02, a + 0.02);
            Assert.InRange(c, a - 0.02, a + 0.02);
            Assert.InRange(d, a - 0.02, a + 0.02);
        }

        /// <summary>Mean of the encoded channels of the texel containing (x, y), 0–1.</summary>
        private static double Brightness(GalaxyImageData img, double x, double y)
        {
            var (col, row) = img.TexelAt(x, y);
            int o = img.TexelOffset(col, row);
            return (img.Rgba[o] + img.Rgba[o + 1] + img.Rgba[o + 2]) / (3 * 255.0);
        }
    }
}
