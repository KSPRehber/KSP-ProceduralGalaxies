using System;
using System.Collections.Generic;
using System.Linq;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Surface.Variety;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Surface.Variety
{
    /// <summary>Descriptors (research 30 §8.7): spherical-harmonic power, OKLab, the per-body descriptor and the clusters.</summary>
    public class DescriptorTests
    {
        private delegate double Field(double x, double y, double z);

        private static double[] Spectrum(Field f, int n = 4000, int lMax = 8)
        {
            var sh = new SphericalHarmonicPower(lMax, 1);
            var v = new double[1];
            for (int i = 0; i < n; i++)
            {
                SurfaceGenerator.FibonacciDirection(i, n, out double x, out double y, out double z);
                v[0] = f(x, y, z);
                sh.Add(x, y, z, v);
            }
            return sh.Power(0);
        }

        [Fact]
        public void ConstantFieldHasOnlyDegreeZero()
        {
            double[] p = Spectrum((x, y, z) => 1);
            Assert.Equal(4 * Math.PI, p[0], 9); // c00 = √(4π)
            for (int l = 1; l < p.Length; l++) Assert.True(p[l] < 1e-6, $"degree {l}: {p[l]}");
        }

        [Theory]
        [InlineData(1)] // y: Y_10
        [InlineData(2)] // x z: a degree-2 harmonic
        [InlineData(3)] // Re (x + i z)³ = x³ − 3 x z²: Y_33
        [InlineData(5)] // a zonal degree-5 harmonic: 63y⁵ − 70y³ + 15y
        public void PureHarmonicsLandInTheirDegree(int degree)
        {
            Field f = degree switch
            {
                1 => (x, y, z) => y,
                2 => (x, y, z) => x * z,
                3 => (x, y, z) => x * x * x - 3 * x * z * z,
                _ => (x, y, z) => 63 * Math.Pow(y, 5) - 70 * y * y * y + 15 * y,
            };
            double[] p = Spectrum(f);
            double total = p.Sum();
            Assert.True(p[degree] / total > 0.999, $"share at degree {degree}: {p[degree] / total}");
            if (degree == 1) Assert.Equal(4 * Math.PI / 3, p[1], 3); // ∫ y² dΩ
        }

        [Fact]
        public void PowerIsRotationInvariant()
        {
            double s = 1 / Math.Sqrt(3);
            double[] a = Spectrum((x, y, z) => y);
            double[] b = Spectrum((x, y, z) => (x + y + z) * s);
            Assert.Equal(a[1], b[1], 3);
            // A degree-2 pattern turned about the polar axis by 30°.
            double c = Math.Cos(Math.PI / 6), sn = Math.Sin(Math.PI / 6);
            double[] d2 = Spectrum((x, y, z) => x * x - z * z);
            double[] r2 = Spectrum((x, y, z) => (c * x - sn * z) * (c * x - sn * z) - (sn * x + c * z) * (sn * x + c * z));
            Assert.Equal(d2[2], r2[2], 4);
        }

        [Fact]
        public void OkLabMatchesItsReferenceColours()
        {
            OkLab.FromSrgb(1, 1, 1, out double l, out double a, out double b);
            Assert.Equal(1, l, 4);
            Assert.Equal(0, a, 4);
            Assert.Equal(0, b, 4);
            OkLab.FromSrgb(0, 0, 0, out l, out a, out b);
            Assert.Equal(0, l, 12);
            // sRGB red, green and blue (Ottosson's published values).
            OkLab.FromSrgb(1, 0, 0, out l, out a, out b);
            Assert.Equal(0.62796, l, 4);
            Assert.Equal(0.22486, a, 4);
            Assert.Equal(0.12585, b, 4);
            OkLab.FromSrgb(0, 0, 1, out l, out a, out b);
            Assert.Equal(0.45201, l, 4);
            Assert.Equal(-0.03246, a, 4);
            Assert.Equal(-0.31153, b, 4);
        }

        [Fact]
        public void DescriptorIsDeterministicAndWellFormed()
        {
            foreach (var kv in StyledBodies.ByStyle.OrderBy(k => k.Key).Take(4))
            {
                KspBodySpec ks = kv.Value.Ksp;
                SurfaceSpec s = ks.Appearance!.Surface!;
                CloudLook? cloud = CloudLook.For(ks);
                SurfaceDescriptor d = SurfaceDescriptor.Measure(s, cloud, 2000);
                SurfaceDescriptor again = SurfaceDescriptor.Measure(s, cloud, 2000);
                Assert.Equal(d.Vector(), again.Vector());
                Assert.Equal(SurfaceDescriptor.VectorNames.Count, d.Vector().Length);
                Assert.Equal(SurfaceDescriptor.VectorBlocks.Count, d.Vector().Length);
                Assert.Equal(1, d.Hypsometry.Sum(), 9);
                Assert.Equal(1, d.Slopes.Sum(), 9);
                Assert.Equal(1, d.BiomeShares.Sum(), 9);
                Assert.Equal(SurfaceDescriptor.MaxDegree + 1, d.HeightPower.Length);
                Assert.True(d.HeightPower[0] < 1e-6 * d.HeightPower.Sum(), "the mean is removed before the spectrum");
                Assert.True(d.HeightP99M > d.HeightP1M);
                Assert.InRange(d.BareMean[0], 0, 1);
                Assert.InRange(d.OrbitMean[0], 0, 1);
                Assert.Equal(cloud == null ? 0 : cloud.Coverage * cloud.Opacity, d.CloudCover, 12);
                Assert.Equal(s.HasOcean, d.OceanFraction > 0);
                Assert.True(d.Dominant.Count >= 1 && d.Dominant.Sum(c => c.Share) <= 1 + 1e-12);
                Assert.Equal(s.HasCraters, (d.FeatureBits & 2) != 0);
                if (!s.HasPolarCaps) Assert.Equal(0, d.CapFraction);
                Assert.True(d.CapFraction + d.OceanFraction <= 1 + 1e-12, "no cap over the ocean");
            }
        }

        private static List<double[]> Blobs(int perBlob)
        {
            // Three tight blobs far apart in 3 dimensions, points interleaved so order does not group them.
            double[][] centres = { new double[] { 0, 0, 0 }, new double[] { 10, 0, 5 }, new double[] { -5, 12, 0 } };
            var rows = new List<double[]>();
            ulong s = 12345;
            double Next()
            {
                s = s * 6364136223846793005UL + 1442695040888963407UL;
                return ((s >> 11) * (1.0 / 9007199254740992.0)) - 0.5;
            }
            for (int i = 0; i < perBlob; i++)
                foreach (double[] c in centres)
                    rows.Add(new[] { c[0] + Next(), c[1] + Next(), c[2] + Next() });
            return rows;
        }

        [Fact]
        public void KMeansFindsSeparatedBlobsTheSameWayEveryTime()
        {
            List<double[]> rows = Blobs(100);
            DescriptorClusters a = DescriptorClusters.Run(rows, k: 3);
            DescriptorClusters b = DescriptorClusters.Run(rows, k: 3, parallel: true);
            Assert.Equal(a.Assignment, b.Assignment);
            Assert.Equal(a.Inertia, b.Inertia);
            for (int blob = 0; blob < 3; blob++)
            {
                int label = a.Assignment[blob];
                for (int i = blob; i < rows.Count; i += 3) Assert.Equal(label, a.Assignment[i]);
            }
            Assert.Equal(3, a.Assignment.Distinct().Count());
            Assert.All(a.Sizes, size => Assert.Equal(100, size));
            Assert.Equal(1, a.TopShare(3), 15);
            Assert.Equal(1 / 3.0, a.TopShare(1), 15);
        }

        [Fact]
        public void KMeansHandlesMoreClustersThanDistinctPoints()
        {
            var rows = Enumerable.Range(0, 10).Select(i => new double[] { i % 2, 0 }).ToList();
            DescriptorClusters c = DescriptorClusters.Run(rows, k: 64);
            Assert.Equal(10, c.Sizes.Length);       // k is capped at n
            Assert.Equal(10, c.Sizes.Sum());
            Assert.All(c.Sizes, s => Assert.True(s >= 1)); // empty clusters take a point
            Assert.Equal(0, c.Inertia, 12);
        }

        [Fact]
        public void BlockWeightsGiveEveryBlockTheSameWeight()
        {
            double[] w = DescriptorClusters.BlockWeights(SurfaceDescriptor.VectorBlocks);
            var perBlock = SurfaceDescriptor.VectorBlocks.Select((b, i) => (b, w: w[i] * w[i])).GroupBy(t => t.b).Select(g => g.Sum(t => t.w)).ToArray();
            Assert.Equal(SurfaceDescriptor.BlockCount, perBlock.Length);
            Assert.All(perBlock, s => Assert.Equal(1, s, 12));
        }
    }
}
