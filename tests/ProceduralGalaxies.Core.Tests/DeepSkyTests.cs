using System;
using System.Collections.Generic;
using System.Linq;
using ProceduralGalaxies.Core.DeepSky;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.MapData;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Systems;
using ProceduralGalaxies.GoldenCheck;
using Xunit;

namespace ProceduralGalaxies.Core.Tests
{
    public class DeepSkyTests
    {
        private const ulong Seed = 0;
        private static readonly DeepSkyGenerator Gen = new DeepSkyGenerator(Seed, GalaxyParameters.Default);
        private static readonly SectorGenerator Stars = new SectorGenerator(Seed, GalaxyParameters.Default);

        private static readonly Lazy<List<DeepSkyObject>> Cube = new Lazy<List<DeepSkyObject>>(() =>
        {
            var list = new List<DeepSkyObject>();
            for (int x = -8; x <= 8; x++)
            for (int y = -8; y <= 8; y++)
            for (int z = -8; z <= 8; z++)
                list.AddRange(Gen.Generate(new SectorCoord(420 + x, y, z)));
            return list;
        });

        [Fact]
        public void SameSeed_SameObjects()
        {
            var other = new DeepSkyGenerator(Seed, GalaxyParameters.Default);
            foreach (var s in new[] { new SectorCoord(420, 0, 0), new SectorCoord(100, -50, 3), new SectorCoord(0, 0, 0) })
                Assert.Equal(SystemDigest.Of(Gen.Generate(s)), SystemDigest.Of(other.Generate(s)));
            Assert.Equal(SystemDigest.Of(Gen.GlobularClusters), SystemDigest.Of(other.GlobularClusters));
            Assert.NotEqual(SystemDigest.Of(Gen.GlobularClusters),
                SystemDigest.Of(new DeepSkyGenerator(Seed + 1, GalaxyParameters.Default).GlobularClusters));
        }

        [Fact]
        public void Neighbourhood_HasEveryDiscKind()
        {
            foreach (DeepSkyKind kind in Enum.GetValues(typeof(DeepSkyKind)))
                if (kind != DeepSkyKind.GlobularCluster) Assert.Contains(Cube.Value, o => o.Kind == kind);
            // Rare enough that they stay special: tens, not thousands, in 17³ sectors (~540 ly across).
            Assert.InRange(Cube.Value.Count(o => o.Kind == DeepSkyKind.SupernovaRemnant), 1, 60);
            Assert.InRange(Cube.Value.Count(o => o.Kind == DeepSkyKind.PlanetaryNebula), 1, 60);
        }

        [Fact]
        public void Remnants_SitOnMatchingGeneratedStars()
        {
            foreach (var o in Cube.Value.Where(o => o.HostStar != null))
            {
                var host = o.HostStar!;
                StarRecord star = Stars.GenerateStar(host.Sector, host.StarIndex);
                StarKind kind = StarEstimate.Evolved(star, GalaxyParameters.Default).Kind;
                Assert.Equal(kind, o.HostKind);
                Assert.Equal(GalaxyPosition.Of(star), o.Position);
                if (o.Kind == DeepSkyKind.PlanetaryNebula) Assert.Equal(StarKind.WhiteDwarf, kind);
                else
                {
                    Assert.Equal(DeepSkyKind.SupernovaRemnant, o.Kind);
                    Assert.True(kind == StarKind.NeutronStar || kind == StarKind.BlackHole);
                }
                if (o.HasPulsar) Assert.Equal(StarKind.NeutronStar, kind);
                Assert.Equal(host + (o.Kind == DeepSkyKind.PlanetaryNebula ? "#PN" : "#SNR"), o.Address);
            }
        }

        [Fact]
        public void Objects_AreWellFormed()
        {
            double size = GalaxyParameters.Default.SectorSizeLy;
            foreach (var o in Cube.Value.Concat(Gen.GlobularClusters))
            {
                Assert.InRange(o.Position.LocalXLy, 0, size);
                Assert.InRange(o.Position.LocalYLy, 0, size);
                Assert.InRange(o.Position.LocalZLy, 0, size);
                Assert.InRange(o.RadiusLy, 0.1, DeepSkyGenerator.MaxRadiusLy);
                Assert.True(o.LuminositySolar >= 0);
                Assert.Equal(o.Kind == DeepSkyKind.DarkNebula, o.Opacity > 0);
                Assert.Equal(o.Kind == DeepSkyKind.DarkNebula, o.LuminositySolar == 0);
                Assert.Equal(o.Kind == DeepSkyKind.OpenCluster || o.Kind == DeepSkyKind.GlobularCluster, o.MemberCount > 0);
                Assert.Equal(o.Kind == DeepSkyKind.PlanetaryNebula || o.Kind == DeepSkyKind.SupernovaRemnant, o.HostStar != null);
                foreach (float c in new[] { o.Color.R, o.Color.G, o.Color.B }) Assert.InRange(c, 0f, 1f);
                Assert.False(string.IsNullOrEmpty(o.Name));
            }
            var addresses = Cube.Value.Select(o => o.Address).ToList();
            Assert.Equal(addresses.Count, addresses.Distinct().Count());
        }

        [Fact]
        public void GlobularClusters_FillTheHaloAndShowUpInTheirSector()
        {
            var gcs = Gen.GlobularClusters;
            Assert.InRange(gcs.Count, 120, 180);
            int max = GalaxyParameters.Default.MaxRadiusLy;
            foreach (var g in gcs)
            {
                var (x, y, z) = g.Position.Galactocentric(GalaxyParameters.Default);
                double r = Math.Sqrt(x * x + y * y + z * z);
                Assert.InRange(r, 1500 * 0.999, 1.5 * max * 1.001);
                Assert.Contains(g, Gen.Generate(g.Position.Sector));
            }
            Assert.Equal(gcs.Count, gcs.Select(g => g.Address).Distinct().Count());
            // Most sit well off the disc plane: a halo, not another disc population.
            Assert.True(gcs.Count(g => Math.Abs(g.Position.Galactocentric(GalaxyParameters.Default).z) > 1000) > gcs.Count / 2);
        }

        [Fact]
        public void EmptySpace_HasNoFieldObjects()
        {
            foreach (var o in Gen.Generate(new SectorCoord(2000, 0, 0)))
                Assert.Equal(DeepSkyKind.GlobularCluster, o.Kind);
        }
    }
}
