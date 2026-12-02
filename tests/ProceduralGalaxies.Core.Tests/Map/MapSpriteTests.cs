using System;
using System.Collections.Generic;
using System.Linq;
using ProceduralGalaxies.Core.DeepSky;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Map;
using ProceduralGalaxies.Core.MapData;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Sky;
using Xunit;
using Xunit.Abstractions;

namespace ProceduralGalaxies.Core.Tests.Map
{
    public class MapSpriteTests
    {
        private const ulong Seed = 0xC0FFEE;
        private static readonly GalaxyParameters P = GalaxyParameters.Default;
        private static readonly SectorCoord Home = new SectorCoord(420, 0, 0);
        private readonly ITestOutputHelper _out;

        public MapSpriteTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void Pack_SplitsAdditiveAndAbsorbing_AndPlacesCentresRelativeToTheOrigin()
        {
            var origin = new SectorCoord(418, -2, -1);
            var sprites = new List<MapSprite>
            {
                new MapSprite(new GalaxyPosition(Home, 10.5, 20.25, 30.125), 40, new SrgbColor(1f, 0.35f, 0.45f), 0.8, false),
                new MapSprite(new GalaxyPosition(new SectorCoord(421, 1, 0), 1, 2, 3), 12, new SrgbColor(0.16f, 0.11f, 0.08f), 0.7, true),
                new MapSprite(new GalaxyPosition(new SectorCoord(-5, 900, 3), 63.9, 0, 0.5), 300, SrgbColor.White, 0, false), // draws nothing
                new MapSprite(new GalaxyPosition(Home, 0, 0, 0), 0, SrgbColor.White, 1, false), // draws nothing
                new MapSprite(new GalaxyPosition(new SectorCoord(419, 0, 0), 5, 5, 5), 100, new SrgbColor(0.5f, 0.65f, 1f), 1.2, false),
            };
            MapSpriteMesh mesh = MapSpriteMesh.Pack(sprites, origin, P);
            Assert.Equal(origin, mesh.Origin);
            Assert.Equal(5, mesh.SpriteCount);
            Assert.Equal(20, mesh.VertexCount);
            Assert.Equal(new[] { 0, 1, 2, 0, 2, 3, 16, 17, 18, 16, 18, 19 }, mesh.AdditiveIndices);
            Assert.Equal(new[] { 4, 5, 6, 4, 6, 7 }, mesh.AbsorbingIndices);

            var corner = new GalaxyPosition(origin, 0, 0, 0);
            for (int k = 0; k < sprites.Count; k++)
            {
                var (dx, dy, dz) = corner.DeltaTo(sprites[k].Position, P);
                var (lr, lg, lb) = sprites[k].Color.ToLinear();
                for (int v = 0; v < 4; v++)
                {
                    int vi = 4 * k + v;
                    Assert.Equal((float)dx, mesh.Positions[3 * vi]);
                    Assert.Equal((float)dy, mesh.Positions[3 * vi + 1]);
                    Assert.Equal((float)dz, mesh.Positions[3 * vi + 2]);
                    Assert.Equal(v == 1 || v == 2 ? 1f : -1f, mesh.Uv0[4 * vi]);
                    Assert.Equal(v >= 2 ? 1f : -1f, mesh.Uv0[4 * vi + 1]);
                    Assert.Equal((float)sprites[k].RadiusLy, mesh.Uv0[4 * vi + 2]);
                    Assert.Equal((float)sprites[k].Intensity, mesh.Uv0[4 * vi + 3]);
                    Assert.InRange(mesh.Colors[4 * vi], Math.Round(lr * 255) - 1, Math.Round(lr * 255) + 1);
                    Assert.InRange(mesh.Colors[4 * vi + 1], Math.Round(lg * 255) - 1, Math.Round(lg * 255) + 1);
                    Assert.InRange(mesh.Colors[4 * vi + 2], Math.Round(lb * 255) - 1, Math.Round(lb * 255) + 1);
                    Assert.Equal(255, mesh.Colors[4 * vi + 3]);
                }
            }
            Assert.Equal(new[] { 138.5f, 148.25f, 94.125f }, mesh.Positions.Take(3).ToArray()); // 2, 2, 1 sectors + local
            Assert.Throws<ArgumentOutOfRangeException>(() => new MapSprite(default, -1, SrgbColor.White, 1, false));
            Assert.Throws<ArgumentOutOfRangeException>(() => new MapSprite(default, 1, SrgbColor.White, double.NaN, false));
        }

        [Fact]
        public void SurfaceBrightnessCurve_IsMonotonicAndBounded()
        {
            Assert.Equal(0, MapSprites.IntensityFromSurfaceBrightness(0, 1));
            Assert.Equal(0, MapSprites.IntensityFromSurfaceBrightness(-3, 1));
            double previous = 0;
            for (double sb = 1e-4; sb < 1e6; sb *= 1.1)
            {
                double i = MapSprites.IntensityFromSurfaceBrightness(sb, 2);
                Assert.True(i > previous, $"{sb}: {i} after {previous}");
                Assert.True(i < MapSprites.MaxIntensity);
                previous = i;
            }
            Assert.InRange(MapSprites.IntensityFromSurfaceBrightness(2, 2), 0.8, 0.95);
            // Faint sprites are nearly linear, so stacked ones add up.
            double a = MapSprites.IntensityFromSurfaceBrightness(0.01, 2), b = MapSprites.IntensityFromSurfaceBrightness(0.02, 2);
            Assert.InRange(b / a, 1.98, 2.0);
            Assert.Throws<ArgumentOutOfRangeException>(() => MapSprites.IntensityFromSurfaceBrightness(1, 0));
        }

        [Fact]
        public void CloudIntensity_RisesWithLuminosity_AndSaturatesInTheCore()
        {
            var grid = new CloudGrid(P, 8);
            var cell = grid.CellOf(Home);
            double previous = -1;
            foreach (double lum in new[] { 0.0, 1e2, 1e4, 1e5, 3e5, 5.5e5, 1e6, 1e7, 1e8, 1e10 })
            {
                var info = new CloudCellInfo(cell, lum > 0 ? lum : 0, lum, 0, SrgbColor.White, null!, 1);
                MapSprite s = MapSprites.FromCloud(info, grid);
                Assert.True(s.Intensity > previous, $"{lum}: {s.Intensity}");
                previous = s.Intensity;
            }

            // Real cells: the plane at home is about 0.9; higher up is fainter; the centre saturates.
            var agg = new CloudAggregator(new SectorGenerator(Seed, P), new RegionMap(Seed, P), grid);
            MapSprite plane = MapSprites.FromCloud(agg.Get(grid.CellOf(Home)), grid);
            MapSprite above = MapSprites.FromCloud(agg.Get(grid.CellOf(new SectorCoord(420, 0, 24))), grid);
            MapSprite core = MapSprites.FromCloud(agg.Get(grid.CellOf(new SectorCoord(0, 0, 0))), grid);
            MapSprite empty = MapSprites.FromCloud(agg.Get(grid.CellOf(new SectorCoord(2000, 0, 0))), grid);
            _out.WriteLine($"home plane {plane.Intensity:0.000}, 1 500 ly up {above.Intensity:0.000}, core {core.Intensity:0.000}");
            Assert.InRange(plane.Intensity, 0.6, 1.1);
            Assert.InRange(above.Intensity, 0.05, plane.Intensity);
            Assert.InRange(core.Intensity, 1.3, MapSprites.MaxIntensity);
            Assert.Equal(0, empty.Intensity);
            Assert.False(empty.Draws);

            CloudCellInfo info2 = agg.Get(grid.CellOf(Home));
            GalaxyPosition centre = grid.CentreOf(info2.Cell);
            Assert.Equal(centre, plane.Position);
            Assert.Equal(grid.CellSizeLy * MapSprites.CloudRadiusFactor, plane.RadiusLy);
            Assert.Equal(info2.Color, plane.Color);
            Assert.False(plane.Absorbing);
        }

        [Fact]
        public void DeepSky_UsesTheSkysColours_DarkNebulaeAbsorb()
        {
            var gen = new DeepSkyGenerator(Seed, P);
            var found = new Dictionary<DeepSkyKind, DeepSkyObject>();
            for (int z = 0; z > -4 && found.Count < 4; z--)
                for (int x = 400; x < 460 && found.Count < 4; x++)
                    for (int y = -30; y < 30 && found.Count < 4; y++)
                        foreach (DeepSkyObject o in gen.GenerateField(new SectorCoord(x, y, z)))
                            if (!found.ContainsKey(o.Kind)) found[o.Kind] = o;
            Assert.Equal(4, found.Count);
            var all = found.Values.Concat(gen.GlobularClusters.Take(5)).ToList();
            var sprites = all.Select(MapSprites.FromDeepSky).ToList();
            MapSpriteMesh mesh = MapSpriteMesh.Pack(sprites, Home, P);
            var origin = GalaxyPosition.CentreOf(Home, P);
            for (int k = 0; k < all.Count; k++)
            {
                DeepSkyObject o = all[k];
                MapSprite s = sprites[k];
                Assert.Equal(o.Position, s.Position);
                Assert.Equal(o.RadiusLy, s.RadiusLy);
                Assert.Equal(o.Color, s.Color);
                Assert.Equal(o.Kind == DeepSkyKind.DarkNebula, s.Absorbing);
                if (s.Absorbing) Assert.Equal(o.Opacity, s.Intensity);
                else Assert.InRange(s.Intensity, 1e-6, MapSprites.MaxIntensity);
                // The packed colour is the sky sprite's linear colour.
                SkySprite sky = SkySpriteBuilder.Measure(o, origin, P);
                Assert.Equal(SkyQuads.Byte(sky.LinearR), mesh.Colors[16 * k]);
                Assert.Equal(SkyQuads.Byte(sky.LinearG), mesh.Colors[16 * k + 1]);
                Assert.Equal(SkyQuads.Byte(sky.LinearB), mesh.Colors[16 * k + 2]);
                _out.WriteLine($"{o.Kind}: radius {o.RadiusLy:0.0} ly, L {o.LuminositySolar:0}, intensity {s.Intensity:0.000}");
            }
            Assert.Equal(6, mesh.AbsorbingIndices.Length);
            Assert.Equal(6 * (all.Count - 1), mesh.AdditiveIndices.Length);
        }

        [Fact]
        public void Globulars_AreAdditiveSprites_OtherKindsAreRejected()
        {
            var gen = new DeepSkyGenerator(Seed, P);
            Assert.InRange(gen.GlobularClusters.Count, 120, 180);
            foreach (DeepSkyObject g in gen.GlobularClusters)
            {
                MapSprite s = MapSprites.FromGlobular(g);
                Assert.False(s.Absorbing);
                Assert.True(s.Draws);
                Assert.Equal(MapSprites.FromDeepSky(g).Intensity, s.Intensity);
            }
            var nebula = new DeepSkyObject("x", DeepSkyKind.EmissionNebula, "x", default, 10, 1e4, SrgbColor.White, 0, 0, 0, null, null, 0);
            Assert.Throws<ArgumentException>(() => MapSprites.FromGlobular(nebula));
        }
    }
}
