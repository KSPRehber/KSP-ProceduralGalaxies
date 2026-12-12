using Xunit;
using Xunit.Abstractions;

namespace ProceduralGalaxies.Core.Tests.Surface.Hooks
{
    /// <summary>
    /// Surface features W7: the cosmetic hooks are wired into CloudLook, ScatterRules, GroundMap and PGGlowMod as no-ops.
    /// These digests were taken before the wiring (sf-integration a95b3cb) and must not move.
    /// </summary>
    public class CosmeticBaselineTests
    {
        private readonly ITestOutputHelper _out;

        public CosmeticBaselineTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void Clouds_UnchangedByTheWiring()
        {
            ulong v = CosmeticBaseline.Clouds();
            _out.WriteLine("clouds 0x" + v.ToString("X16"));
            Assert.Equal(0xFE7D3B3535DF3BA3UL, v);
        }

        [Fact]
        public void Scatter_UnchangedByTheWiring()
        {
            ulong v = CosmeticBaseline.Scatter();
            _out.WriteLine("scatter 0x" + v.ToString("X16"));
            Assert.Equal(0x8A5DE35E2CB8ABA7UL, v);
        }

        [Fact]
        public void Glow_UnchangedByTheWiring()
        {
            ulong v = CosmeticBaseline.Glow(out int colouredOrMoved);
            _out.WriteLine("glow 0x" + v.ToString("X16") + ", wired glow moved or coloured on " + colouredOrMoved + " bodies");
            Assert.Equal(0xA95BF862054FF7C5UL, v); // the spec's glow before the wiring (a95b3cb), now read through GlowLook.For
            Assert.Equal(0, colouredOrMoved);      // no colour replaces PGGlowMod's lava colour before version 5
        }

        [Fact]
        public void GroundMap_UnchangedByTheWiring()
        {
            ulong v = CosmeticBaseline.GroundMap();
            _out.WriteLine("groundmap 0x" + v.ToString("X16"));
            Assert.Equal(0x3C94957D3AAFD0A3UL, v);
        }
    }
}
