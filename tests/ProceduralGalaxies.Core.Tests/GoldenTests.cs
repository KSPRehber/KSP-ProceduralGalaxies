using System.IO;
using ProceduralGalaxies.GoldenCheck;
using Xunit;

namespace ProceduralGalaxies.Core.Tests
{
    public class GoldenTests
    {
        [Fact]
        public void Generation_MatchesCommittedGoldenFile()
        {
            string path = Path.Combine(System.AppContext.BaseDirectory, "golden", "sectors.txt");
            string expected = File.ReadAllText(path).Replace("\r\n", "\n");
            Assert.Equal(expected, Golden.Render());
        }
    }
}
