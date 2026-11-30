using ProceduralGalaxies.Core.Model;
using Xunit;

namespace ProceduralGalaxies.Core.Tests
{
    public class ModelTests
    {
        [Fact]
        public void Vbid_FormatsCanonically()
        {
            var star = new Vbid(0xDEADBEEF, new SectorCoord(12, -3, 0), 42);
            Assert.Equal("G00000000DEADBEEF/S12.-3.0/42", star.ToString());
            Assert.Equal("G00000000DEADBEEF/S12.-3.0/42/3.1", star.Child(3).Child(1).ToString());
        }

        [Theory]
        [InlineData("G00000000DEADBEEF/S12.-3.0/42")]
        [InlineData("G0123456789ABCDEF/S0.0.0/0/0")]
        [InlineData("GFFFFFFFFFFFFFFFF/S-9223372036854775808.9223372036854775807.0/7/2.10.3")]
        public void Vbid_RoundTrips(string text)
        {
            Assert.True(Vbid.TryParse(text, out Vbid? id));
            Assert.Equal(text, id!.ToString());
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("G00000000deadbeef/S0.0.0/1")]   // lower-case hex is not canonical
        [InlineData("G0000DEADBEEF/S0.0.0/1")]       // seed not 16 digits
        [InlineData("G00000000DEADBEEF/S0.0/1")]     // two-axis sector
        [InlineData("G00000000DEADBEEF/S0.01.0/1")]  // padded number
        [InlineData("G00000000DEADBEEF/S0.0.0/-1")]
        [InlineData("G00000000DEADBEEF/S0.0.0/1/")]
        [InlineData("G00000000DEADBEEF/S0.0.0/1/2..3")]
        [InlineData("G00000000DEADBEEF/S0.0.0/1/2/3")]
        public void Vbid_RejectsNonCanonical(string? text)
        {
            Assert.False(Vbid.TryParse(text, out _));
        }

        [Fact]
        public void Vbid_ParentAndEquality()
        {
            var moon = new Vbid(1, new SectorCoord(1, 2, 3), 4, 5, 6);
            Assert.Equal(new Vbid(1, new SectorCoord(1, 2, 3), 4, 5), moon.Parent());
            Assert.Null(new Vbid(1, default, 0).Parent());
            Assert.Equal(2, moon.Depth);
            Assert.Equal(6, moon.OrbitIndex(1));
        }
    }
}

namespace ProceduralGalaxies.Core.Tests
{
    public class GalaxySeedTests
    {
        [Theory]
        [InlineData("00000000DEADBEEF", 0xDEADBEEFUL)]
        [InlineData("0x00000000deadbeef", 0xDEADBEEFUL)]
        [InlineData("  0123456789ABCDEF ", 0x0123456789ABCDEFUL)]
        public void HexSeeds_RoundTrip(string text, ulong expected)
        {
            Assert.True(GalaxySeed.TryParse(text, out ulong seed));
            Assert.Equal(expected, seed);
            Assert.True(GalaxySeed.TryParse(GalaxySeed.Format(seed), out ulong again));
            Assert.Equal(seed, again);
        }

        [Fact]
        public void TextSeeds_AreStableAndCaseInsensitive()
        {
            Assert.True(GalaxySeed.TryParse("Kerbal", out ulong a));
            Assert.True(GalaxySeed.TryParse("  kerbal ", out ulong b));
            Assert.True(GalaxySeed.TryParse("Kerbol", out ulong c));
            Assert.Equal(a, b);
            Assert.NotEqual(a, c);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void Blank_MeansRandom(string? text) => Assert.False(GalaxySeed.TryParse(text, out _));
    }
}
