using System;
using ProceduralGalaxies.Core.Sky;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Sky
{
    public class AccretionDiscTextureTests
    {
        private static double MeanAlpha(byte[] rgba, int width, int row)
        {
            double sum = 0;
            for (int x = 0; x < width; x++) sum += rgba[(row * width + x) * 4 + 3];
            return sum / width / 255;
        }

        [Fact]
        public void Build_IsDimFadesOutwardAndWarmsOutward()
        {
            const int W = 128, H = 32;
            byte[] a = AccretionDiscTexture.Build(W, H);
            Assert.Equal(W * H * 4, a.Length);
            Assert.Equal(a, AccretionDiscTexture.Build(W, H)); // deterministic

            // Dim: nothing near full white, and the outer half far fainter than the inner part.
            byte max = 0;
            for (int i = 3; i < a.Length; i += 4) max = Math.Max(max, a[i]);
            Assert.InRange(max, 40, 200);
            double brightest = 0;
            int brightestRow = 0;
            for (int y = 0; y < H; y++)
            {
                double m = MeanAlpha(a, W, y);
                if (m > brightest) { brightest = m; brightestRow = y; }
            }
            Assert.True(brightestRow < H / 4, "brightest row " + brightestRow);
            Assert.True(MeanAlpha(a, W, H - 1) < 0.02, "outer edge " + MeanAlpha(a, W, H - 1));
            for (int y = brightestRow + 1; y < H; y++) Assert.True(MeanAlpha(a, W, y) <= MeanAlpha(a, W, y - 1) + 1e-9, "row " + y);

            // Cooler outward: blue falls relative to red.
            int inner = (brightestRow * W) * 4, outer = ((H * 3 / 4) * W) * 4;
            Assert.True(a[outer + 2] / (double)Math.Max(1, (int)a[outer]) < a[inner + 2] / (double)Math.Max(1, (int)a[inner]));
        }

        /// <summary>
        /// B-5: Singularity samples the clamped ends of v with a repeat wrap, so the first and last rows must both be clear,
        /// or the disc's whole plane inside the lensing sphere takes their mix.
        /// </summary>
        [Fact]
        public void Build_EndRowsAreClear_SoTheClampedPlaneDrawsNothing()
        {
            const int W = 64, H = 64;
            byte[] a = AccretionDiscTexture.Build(W, H);
            for (int k = 0; k < AccretionDiscTexture.ClearRows; k++)
            {
                Assert.Equal(0, MeanAlpha(a, W, k));
                Assert.Equal(0, MeanAlpha(a, W, H - 1 - k));
            }
            Assert.True(MeanAlpha(a, W, AccretionDiscTexture.ClearRows + 1) > 0.02, "the disc starts right after the clear rows");
        }

        [Fact]
        public void Build_WrapsAroundTheDisc()
        {
            const int W = 256, H = 16;
            byte[] a = AccretionDiscTexture.Build(W, H);
            int row = 3;
            int first = a[(row * W) * 4 + 3], last = a[(row * W + W - 1) * 4 + 3];
            Assert.InRange(Math.Abs(first - last), 0, 3); // no seam where u wraps from 1 to 0
        }
    }
}
