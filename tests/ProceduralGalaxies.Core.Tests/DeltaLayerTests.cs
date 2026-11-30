using System.Collections.Generic;
using System.Linq;
using ProceduralGalaxies.Core.Delta;
using ProceduralGalaxies.Core.Model;
using Xunit;

namespace ProceduralGalaxies.Core.Tests
{
    public class DeltaLayerTests
    {
        private static readonly Vbid Star = new Vbid(9, new SectorCoord(1, 1, 0), 3);
        private static readonly Vbid Planet = Star.Child(2);

        [Fact]
        public void RenameAndFavorite_AreIndependent()
        {
            var d = new DeltaLayer();
            d.Rename(Planet, "  New   Kerbin ");
            d.SetFavorite(Planet, true);
            Assert.Equal("New Kerbin", d.DisplayName(Planet, "PG 1.1.0-3 b"));
            Assert.True(d.IsFavorite(Planet));

            d.Rename(Planet, null);
            Assert.Equal("PG 1.1.0-3 b", d.DisplayName(Planet, "PG 1.1.0-3 b"));
            Assert.True(d.IsFavorite(Planet));

            d.SetFavorite(Planet, false);
            Assert.Equal(0, d.Count); // empty edits are dropped
        }

        [Fact]
        public void Entries_RoundTripThroughLoad()
        {
            var d = new DeltaLayer();
            d.Rename(Star, "Home Star");
            d.SetFavorite(Planet, true);

            var saved = d.Entries().Select(kv => new KeyValuePair<string, BodyEdit>(kv.Key.ToString(), kv.Value)).ToList();
            saved.Add(new KeyValuePair<string, BodyEdit>("not-a-vbid", new BodyEdit("x", true)));

            var loaded = new DeltaLayer();
            Assert.Equal(1, loaded.Load(saved));
            Assert.Equal("Home Star", loaded.DisplayName(Star, "?"));
            Assert.Equal(new[] { Planet }, loaded.Favorites().ToArray());
        }

        [Theory]
        [InlineData("a{b}c", "abc")]
        [InlineData("x // comment", "x / comment")]
        [InlineData("tab\tand\nnewline", "tabandnewline")]
        [InlineData("   ", null)]
        [InlineData(null, null)]
        public void Sanitizer_MakesConfigNodeSafeNames(string? input, string? expected)
        {
            Assert.Equal(expected, NameSanitizer.Clean(input));
        }

        [Fact]
        public void Sanitizer_LimitsLength()
        {
            Assert.Equal(NameSanitizer.MaxLength, NameSanitizer.Clean(new string('a', 200))!.Length);
        }
    }
}
