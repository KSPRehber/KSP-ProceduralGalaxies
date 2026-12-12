using System.Linq;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Surface.State;
using ProceduralGalaxies.Core.Surface.Variety;
using ProceduralGalaxies.Core.Tests.Surface.State;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Surface.Variety
{
    /// <summary>
    /// The wave-0 projection of the cloud and haze look from Table A (surface features W8, <see cref="ProjectedAir"/>), on
    /// the Solar System probes: Venus under its acid deck, Titan under its haze, Earth's belts, Mars's wisps and dust, Pluto
    /// clear (its tholin haze is under the visibility floor), and the airless bodies clear.
    /// </summary>
    public class ProjectedAirTests
    {
        private static readonly SystemState Sol = SolarProbe.State();

        private static ProjectedAir Of(Vbid id) => ProjectedAir.Of(Sol.For(id)!);

        [Fact]
        public void Probes_ProjectTheirLooks()
        {
            ProjectedAir venus = Of(SolarProbe.VenusId);
            Assert.Equal("H2SO4", venus.CloudSpecies);
            Assert.Equal("Deck", venus.CloudForm);
            Assert.True(venus.Hidden, venus.ToString());

            ProjectedAir titan = Of(SolarProbe.TitanId);
            Assert.Equal("Tholin", titan.Haze);
            Assert.Equal("thick", titan.HazeDepth);
            Assert.True(titan.Hidden, titan.ToString());
            Assert.Equal("hz=Tholin:thick", titan.Key);     // A5's methane clouds (3 %) are under the cloud threshold

            ProjectedAir earth = Of(SolarProbe.EarthId);
            Assert.Equal("H2O", earth.CloudSpecies);
            Assert.Equal(0.55, earth.Cover);
            Assert.False(earth.Hidden, earth.ToString());
            Assert.Contains(earth.CloudForm, new[] { "Belts", "Bands", "Streaks", "Dome" });

            ProjectedAir mars = Of(SolarProbe.MarsId);
            Assert.Equal("H2O", mars.CloudSpecies);
            Assert.Equal("Wisps", mars.CloudForm);
            Assert.False(mars.Hidden);

            // Pluto: A2's rare wisps are under the cloud threshold, and its layered tholin haze (held by the state) under the
            // haze threshold: clear from orbit.
            PlanetState plutoState = Sol.For(SolarProbe.PlutoId)!;
            Assert.True((plutoState.Aerosols & Aerosols.Tholin) != 0);
            Assert.InRange(plutoState.HazeOpticalDepth, 0.001, LookKeyV5.HazeMinOpticalDepth);
            ProjectedAir pluto = Of(SolarProbe.PlutoId);
            Assert.Equal("clear", pluto.Key);
            Assert.Equal(0, pluto.HazeOpticalDepth);
            Assert.False(pluto.Hidden);

            foreach (Vbid id in new[] { SolarProbe.MoonId, SolarProbe.CallistoId, SolarProbe.MercuryId })
            {
                ProjectedAir a = Of(id);
                Assert.Equal("clear", a.Key);
                Assert.False(a.Visible || a.Hidden, a.ToString());
            }
        }

        /// <summary>Every solid probe gets a well-formed look; hidden only under a full deck or a thick haze.</summary>
        [Fact]
        public void EveryProbe_IsConsistent()
        {
            foreach (PlanetState s in Sol.Bodies.Where(b => b.HasSolidSurface))
            {
                ProjectedAir a = ProjectedAir.Of(s);
                Assert.Equal(a.CloudSpecies.Length > 0, a.CloudForm.Length > 0);
                Assert.Equal(a.Haze.Length > 0, a.HazeDepth.Length > 0);
                Assert.Equal(a.Hidden, a.Cover >= ProjectedAir.HiddenCover || a.HazeDepth == "thick" && s.HazeOpticalDepth >= ProjectedAir.ThickHaze);
                // A tholin haze shows only from the visibility floor; a thinner one never names the look.
                Assert.Equal(a.Haze == "Tholin", (s.Aerosols & Aerosols.Tholin) != 0 && s.HazeOpticalDepth >= LookKeyV5.HazeMinOpticalDepth);
                Assert.Equal(a.Haze == "Tholin" ? s.HazeOpticalDepth : 0, a.HazeOpticalDepth);
                Assert.InRange(a.Cover, 0, 1);
                Assert.DoesNotContain("  ", a.Key);
            }
        }
    }
}
