using System;
using System.Collections.Generic;
using System.Linq;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Systems;
using ProceduralGalaxies.Core.Terrain;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Systems
{
    public class TerrainTests
    {
        /// <summary>
        /// Solid bodies from the solar-density sector, scanned in star order until every terrain style appears twice
        /// (no hard-coded star indices, so a generator version bump does not break the sample).
        /// </summary>
        private static readonly Lazy<List<(BodyData body, double radius)>> Solid = new Lazy<List<(BodyData, double)>>(() =>
        {
            var gen = new SectorGenerator(0, GalaxyParameters.Default);
            var systems = new SystemGenerator(GalaxyParameters.Default);
            var mapper = new KspMapper(ScaleProfile.Stock, PoolLimits.Default);
            var list = new List<(BodyData, double)>();
            var seen = new Dictionary<TerrainStyle, int>();
            var sector = new SectorCoord(420, 0, 0);
            for (int i = 0; i < gen.StarCount(sector) && seen.Count(kv => kv.Value >= 2) < 6; i++)
            {
                var sys = systems.Generate(gen.GenerateStar(sector, i));
                var spec = mapper.Map(sys);
                foreach (var b in sys.Planets.SelectMany(p => new[] { p }.Concat(p.Moons)))
                {
                    var s = spec.Bodies.FirstOrDefault(x => x.Id.Equals(b.Id));
                    if (s == null || !b.HasSolidSurface) continue;
                    var style = TerrainModel.StyleOf(b);
                    seen.TryGetValue(style, out int n);
                    if (n >= 3) continue; // keep the sample small: at most three of each style
                    seen[style] = n + 1;
                    list.Add((b, s.RadiusM));
                }
            }
            return list;
        });

        private static IEnumerable<(double x, double y, double z)> RandomDirections(ulong seed, int n)
        {
            var d = new Draw(seed);
            for (int i = 0; i < n; i++)
            {
                double x = d.Normal(), y = d.Normal(), z = d.Normal(), l = Math.Sqrt(x * x + y * y + z * z);
                yield return (x / l, y / l, z / l);
            }
        }

        [Fact]
        public void Sample_CoversEveryStyle()
        {
            var styles = Solid.Value.Select(s => TerrainModel.For(s.body, s.radius)!.Style).Distinct().ToList();
            foreach (TerrainStyle style in Enum.GetValues(typeof(TerrainStyle)))
                Assert.Contains(style, styles);
        }

        [Fact]
        public void SameBody_SameHeights_DifferentBodies_Differ()
        {
            var (b, r) = Solid.Value[0];
            var a = TerrainModel.For(b, r)!;
            var again = TerrainModel.For(b, r)!;
            var other = TerrainModel.For(Solid.Value[1].body, Solid.Value[1].radius)!;
            int differ = 0;
            foreach (var (x, y, z) in RandomDirections(5, 200))
            {
                Assert.Equal(a.Height(x, y, z), again.Height(x, y, z));
                if (a.Height(x, y, z) != other.Height(x, y, z)) differ++;
            }
            Assert.Equal(200, differ);
        }

        [Fact]
        public void GiantsHaveNoTerrain()
        {
            var gen = new SectorGenerator(0, GalaxyParameters.Default);
            var systems = new SystemGenerator(GalaxyParameters.Default);
            var giant = Enumerable.Range(0, 500).SelectMany(i => systems.Generate(gen.GenerateStar(new SectorCoord(420, 0, 0), i)).Planets)
                .First(p => !p.HasSolidSurface);
            Assert.Null(TerrainModel.For(giant, 3_000_000));
        }

        [Fact]
        public void Heights_StayInsideTheReportedRange()
        {
            foreach (var (b, r) in Solid.Value)
            {
                var t = TerrainModel.For(b, r)!;
                Assert.True(t.MinHeightM < t.ColorLowM && t.ColorLowM < t.ColorHighM && t.ColorHighM < t.MaxHeightM);
                Assert.InRange(t.MaxHeightM - t.MinHeightM, 0.002 * r, 0.1 * r);
                foreach (var (x, y, z) in RandomDirections((ulong)b.Id.StarIndex + 1, 2000))
                    Assert.InRange(t.Height(x, y, z), t.MinHeightM, t.MaxHeightM);
            }
        }

        [Fact]
        public void OceanWorlds_HaveTheirSeaFractionBelowZero()
        {
            int seen = 0;
            foreach (var (b, r) in Solid.Value)
            {
                var t = TerrainModel.For(b, r)!;
                if (!t.HasOcean) continue;
                seen++;
                double below = RandomDirections(77, 4000).Count(p => t.Height(p.x, p.y, p.z) < 0) / 4000.0;
                Assert.InRange(below, t.SeaFraction - 0.05, t.SeaFraction + 0.05);
            }
            Assert.True(seen > 0);
        }

        [Fact]
        public void Terrain_IsContinuous_NoSeamsAtCellBorders()
        {
            // A 1e-6 step on the unit sphere is under a metre on these bodies; slopes stay well under 45°,
            // so the height may change by at most a few metres. A seam (a crater cut off at a cell border) jumps tens of metres.
            foreach (var (b, r) in Solid.Value.Take(12))
            {
                var t = TerrainModel.For(b, r)!;
                double step = 1e-6, limit = 5 * step * r + 1;
                foreach (var (x, y, z) in RandomDirections((ulong)b.Id.StarIndex + 99, 2000))
                {
                    double x2 = x + step * 0.577, y2 = y + step * 0.577, z2 = z - step * 0.577;
                    double l = Math.Sqrt(x2 * x2 + y2 * y2 + z2 * z2);
                    double dh = Math.Abs(t.Height(x, y, z) - t.Height(x2 / l, y2 / l, z2 / l));
                    Assert.True(dh < limit, b.DisplayName + " jumps " + dh + " m at " + x + "," + y + "," + z);
                }
            }
        }

        [Fact]
        public void Noise_IsDeterministicAndBounded()
        {
            Assert.Equal(Noise.Gradient(1, 0.3, 1.7, -2.2), Noise.Gradient(1, 0.3, 1.7, -2.2));
            Assert.Equal(0, Noise.Gradient(1, 3, 4, 5)); // zero at lattice points
            foreach (var (x, y, z) in RandomDirections(3, 5000))
            {
                Assert.InRange(Noise.Fbm(9, x * 7, y * 7, z * 7, 6), -1.5, 1.5);
                Assert.InRange(Noise.Ridged(9, x * 7, y * 7, z * 7, 4), 0, 1);
            }
        }

        [Fact]
        public void SurfaceMaps_HaveTheRightShape()
        {
            var (b, r) = Solid.Value.First(s => TerrainModel.For(s.body, s.radius)!.HasOcean);
            var t = TerrainModel.For(b, r)!;
            var surface = new KspSurfaceSpec(t.Style, b.Albedo, b.EquilibriumTempK, false, true);
            var m = SurfaceMaps.Build(t, b.Id, surface, 64);
            Assert.Equal(64, m.Width);
            Assert.Equal(32, m.Height);
            Assert.Equal(64 * 32, m.Heights.Length);
            Assert.Equal(64 * 32 * 4, m.Color.Length);
            Assert.Equal(64 * 32 * 4, m.Normal.Length);
            Assert.Contains(m.Color.Where((v, i) => i % 4 == 3), a => a == 0);   // some sea
            Assert.Contains(m.Color.Where((v, i) => i % 4 == 3), a => a == 255); // some land
            Assert.Throws<ArgumentOutOfRangeException>(() => SurfaceMaps.Build(t, b.Id, surface, 7));
            // Rebuilt from what a save stores, the terrain is the same.
            var stored = TerrainModel.Create(b.Id, t.Style, r);
            Assert.Equal(t.Height(0.6, 0.0, 0.8), stored.Height(0.6, 0.0, 0.8));
        }
    }
}
