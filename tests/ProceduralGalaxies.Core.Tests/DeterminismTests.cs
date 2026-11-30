using ProceduralGalaxies.Core.Determinism;
using Xunit;

namespace ProceduralGalaxies.Core.Tests
{
    public class DeterminismTests
    {
        [Fact]
        public void SplitMix64_MatchesReferenceVectors()
        {
            // Reference output of Vigna's splitmix64.c seeded with 0.
            var rng = new SplitMix64(0);
            Assert.Equal(0xE220A8397B1DCDAFUL, rng.Next());
            Assert.Equal(0x6E789E6AA1B965F4UL, rng.Next());
            Assert.Equal(0x06C45D188009454FUL, rng.Next());
        }

        [Fact]
        public void Pcg32_MatchesReferenceDemo()
        {
            // pcg32-demo: pcg32_srandom_r(&rng, 42u, 54u).
            var rng = new Pcg32(42, 54);
            uint[] expected = { 0xa15c02b7, 0x7b47f409, 0xba1d3330, 0x83d2f293, 0xbfa4784b, 0xcbed606e };
            foreach (uint e in expected) Assert.Equal(e, rng.NextUInt());
        }

        [Fact]
        public void Pcg32_BoundedStaysInRange()
        {
            var rng = new Pcg32(7, 3);
            for (int i = 0; i < 10_000; i++) Assert.InRange(rng.NextBounded(17), 0u, 16u);
        }

        [Fact]
        public void ExpTable_IsAccurateAndMonotonic()
        {
            long previous = long.MaxValue;
            for (long xQ16 = 0; xQ16 <= 17L << 16; xQ16 += 997)
            {
                long v = FixedMath.ExpNegQ30(xQ16);
                Assert.True(v <= previous, "exp(-x) must not increase");
                previous = v;
                double exact = System.Math.Exp(-xQ16 / 65536.0) * (1 << 30);
                if (xQ16 < 16L << 16) Assert.True(System.Math.Abs(v - exact) < exact * 1.5e-4 + 2, $"x={xQ16 / 65536.0}");
            }
            Assert.Equal(0, FixedMath.ExpNegQ30(17L << 16));
        }

        [Theory]
        [InlineData(0UL)]
        [InlineData(1UL)]
        [InlineData(15UL)]
        [InlineData(16UL)]
        [InlineData(17UL)]
        [InlineData(1_000_000_000_000UL)]
        [InlineData(4_611_686_014_132_420_609UL)] // (2^31 - 1)^2 * 2 + 1 region
        public void ISqrt_IsExactFloor(ulong n)
        {
            ulong r = FixedMath.ISqrt(n);
            Assert.True(r * r <= n);
            Assert.True((r + 1) * (r + 1) > n);
        }

        [Fact]
        public void DoubleCodec_KeepsNegativeZero()
        {
            Assert.True(DoubleCodec.TryParse(DoubleCodec.ToBits(-0.0), out double back));
            Assert.Equal(System.BitConverter.DoubleToInt64Bits(-0.0), System.BitConverter.DoubleToInt64Bits(back));
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(-1.5)]
        [InlineData(1.0 / 3.0)]
        [InlineData(13_599_840_256.0)]
        [InlineData(double.Epsilon)]
        [InlineData(double.MaxValue)]
        public void DoubleCodec_RoundTripsBitExactly(double value)
        {
            Assert.True(DoubleCodec.TryParse(DoubleCodec.ToBits(value), out double back));
            Assert.Equal(System.BitConverter.DoubleToInt64Bits(value), System.BitConverter.DoubleToInt64Bits(back));
            Assert.True(DoubleCodec.TryParse(DoubleCodec.ToReadable(value), out double back2));
            Assert.Equal(System.BitConverter.DoubleToInt64Bits(value), System.BitConverter.DoubleToInt64Bits(back2));
        }
    }
}
