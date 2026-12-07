using System;
using System.Collections.Generic;
using System.Linq;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Map;
using ProceduralGalaxies.Core.MapData;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Sky;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Map
{
    public class MapOverlayTests
    {
        private const ulong Seed = 0xC0FFEE;
        private static readonly GalaxyParameters P = GalaxyParameters.Default;
        private static readonly SectorGenerator Gen = new SectorGenerator(Seed, P);

        private static readonly Lazy<ConstellationMap> HomeConstellations = new Lazy<ConstellationMap>(() =>
        {
            var sectors = new List<SectorCoord>();
            for (int z = -1; z <= 1; z++)
            for (int y = -1; y <= 1; y++)
            for (int x = -1; x <= 1; x++)
                sectors.Add(new SectorCoord(HomeSystem.Sector.X + x, HomeSystem.Sector.Y + y, HomeSystem.Sector.Z + z));
            VisibleStarList sky = new VisibleStarQuery(Gen).Run(new VisibleStarRequest(HomeSystem.Position(P), sectors, 6.0, 1500));
            return ConstellationMap.Build(sky, Seed);
        });

        [Fact]
        public void ConstellationLines_JoinTheFigureStars_RelativeToTheOriginCorner()
        {
            ConstellationMap map = HomeConstellations.Value;
            foreach (SectorCoord origin in new[] { new SectorCoord(418, -2, -2), new SectorCoord(420, 0, 0), new SectorCoord(-3, 7, 1) })
            {
                MapConstellationLines lines = MapConstellationLines.Build(map, Gen, origin);
                Assert.Equal(origin, lines.Origin);
                List<Constellation> figures = map.Constellations.Where(c => c.Lines.Count > 0).ToList();
                Assert.True(figures.Count >= 5, "figures " + figures.Count);
                Assert.Equal(figures.Sum(c => c.Lines.Count), lines.SegmentCount);
                Assert.Equal(6 * lines.SegmentCount, lines.Positions.Length);
                Assert.Equal(figures.Count, lines.Labels.Count);

                var corner = new GalaxyPosition(origin, 0, 0, 0);
                int s = 0;
                for (int f = 0; f < figures.Count; f++)
                {
                    Constellation c = figures[f];
                    var stars = c.Stars.Select(st => GalaxyPosition.Of(Gen.GenerateStar(st.Id.Sector, st.Id.StarIndex))).ToList();
                    foreach (var (a, b) in c.Lines)
                    {
                        Assert.Equal(c.Index, lines.SegmentFigures[s]);
                        AssertVertex(lines, 2 * s, corner.DeltaTo(stars[a], P));
                        AssertVertex(lines, 2 * s + 1, corner.DeltaTo(stars[b], P));
                        s++;
                    }

                    MapLabel label = lines.Labels[f];
                    Assert.Equal(c.DisplayName, label.Text);
                    Assert.Equal(MapLabelKind.Constellation, label.Kind);
                    double mx = stars.Average(p => corner.DeltaTo(p, P).x);
                    double my = stars.Average(p => corner.DeltaTo(p, P).y);
                    double mz = stars.Average(p => corner.DeltaTo(p, P).z);
                    var (lx, ly, lz) = corner.DeltaTo(label.Position, P);
                    Assert.True(Math.Abs(lx - mx) < 1e-9 && Math.Abs(ly - my) < 1e-9 && Math.Abs(lz - mz) < 1e-9,
                        $"label at ({lx}, {ly}, {lz}), centroid ({mx}, {my}, {mz})");
                }
            }
        }

        private static void AssertVertex(MapConstellationLines lines, int v, (double x, double y, double z) expected)
        {
            Assert.Equal((float)expected.x, lines.Positions[3 * v]);
            Assert.Equal((float)expected.y, lines.Positions[3 * v + 1]);
            Assert.Equal((float)expected.z, lines.Positions[3 * v + 2]);
        }

        [Fact]
        public void ConstellationLines_SeenFromHome_PointWhereTheSkySaysTheStarsAre()
        {
            ConstellationMap map = HomeConstellations.Value;
            MapConstellationLines lines = MapConstellationLines.Build(map, Gen, HomeSystem.Sector);
            GalaxyPosition home = HomeSystem.Position(P);
            var (hx, hy, hz) = new GalaxyPosition(HomeSystem.Sector, 0, 0, 0).DeltaTo(home, P);
            int s = 0;
            foreach (Constellation c in map.Constellations.Where(c => c.Lines.Count > 0))
                foreach (var (a, _) in c.Lines)
                {
                    double dx = lines.Positions[6 * s] - hx, dy = lines.Positions[6 * s + 1] - hy, dz = lines.Positions[6 * s + 2] - hz;
                    double d = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                    var dir = c.Stars[a].Direction;
                    Assert.True(Math.Abs(dx / d - dir.X) < 1e-5 && Math.Abs(dy / d - dir.Y) < 1e-5 && Math.Abs(dz / d - dir.Z) < 1e-5);
                    s++;
                }
        }

        [Fact]
        public void RegionLabels_PutTheCoreAtTheCentre_AndEachArmOnItsCrest()
        {
            foreach (ulong seed in new[] { 1UL, Seed, 0x92678FBC1719A9CBUL })
            foreach (GalaxyParameters p in new[] { P, new GalaxyParameters(armCount: 2, armPitchDeciDeg: 200), new GalaxyParameters(armCount: 6) })
            {
                var regions = new RegionMap(seed, p);
                var arms = new SpiralArms(p);
                IReadOnlyList<MapLabel> labels = MapRegionLabels.Build(regions, p);
                Assert.Equal(labels.Select(l => l.ToString()), MapRegionLabels.Build(regions, p).Select(l => l.ToString())); // deterministic

                MapLabel core = labels[0];
                Assert.Equal(MapLabelKind.Core, core.Kind);
                Assert.Equal(regions.CoreName + " Core", core.Text);
                Assert.Equal(regions.Classify(0, 0, 0).Name, core.Text);
                Assert.Equal((0.0, 0.0, 0.0), core.Position.Galactocentric(p));

                var armLabels = labels.Where(l => l.Kind == MapLabelKind.Arm).ToList();
                Assert.Equal(labels.Count - 1, armLabels.Count);
                for (int j = 0; j < p.ArmCount; j++)
                    Assert.Contains(armLabels, l => l.Text == regions.ArmName(j) + " Arm");
                foreach (MapLabel l in armLabels)
                {
                    var (x, y, z) = l.Position.Galactocentric(p);
                    Assert.Equal(0, z);
                    var (arm, offset) = arms.Nearest(x, y);
                    Assert.Equal(regions.ArmName(arm) + " Arm", l.Text);
                    Assert.True(Math.Abs(offset) < 1e-9, $"{l.Text}: offset {offset}");
                    GalacticRegion here = regions.Classify(x, y, 0);
                    Assert.Equal(RegionKind.Arm, here.Kind);
                    Assert.Equal(arm, here.ArmIndex);
                    double r = Math.Sqrt(x * x + y * y);
                    Assert.True(Math.Abs(r - 0.55 * p.MaxRadiusLy) < 1e-6 || Math.Abs(r - 0.3 * p.MaxRadiusLy) < 1e-6, "radius " + r);
                }
                // One outer label per arm, inner ones only where they keep clear of every other label.
                Assert.Equal(p.ArmCount, armLabels.Count(l => Radius(l, p) > 0.5 * p.MaxRadiusLy));
                for (int i = 0; i < labels.Count; i++)
                for (int k = i + 1; k < labels.Count; k++)
                {
                    if (Radius(labels[k], p) > 0.5 * p.MaxRadiusLy && Radius(labels[i], p) > 0.5 * p.MaxRadiusLy) continue;
                    Assert.True(labels[i].Position.DistanceLy(labels[k].Position, p) >= MapRegionLabels.MinSeparationLy,
                        labels[i] + " / " + labels[k]);
                }
            }
        }

        [Fact]
        public void RegionLabels_DefaultGalaxy_LabelsEveryArmTwice()
        {
            var regions = new RegionMap(Seed, P);
            IReadOnlyList<MapLabel> labels = MapRegionLabels.Build(regions, P);
            Assert.Equal(1 + 2 * P.ArmCount, labels.Count);
            var arms = new SpiralArms(P);
            for (int j = 0; j < P.ArmCount; j++)
                foreach (double r in new[] { 10_000.0, 0.3 * P.MaxRadiusLy, 0.55 * P.MaxRadiusLy, 50_000.0 })
                {
                    var (x, y) = MapRegionLabels.Crest(j, r, P);
                    Assert.Equal(r, Math.Sqrt(x * x + y * y), 6);
                    var (arm, offset) = arms.Nearest(x, y);
                    Assert.Equal(j, arm);
                    Assert.True(Math.Abs(offset) < 1e-9, "offset " + offset);
                }
        }

        [Fact]
        public void RegionLabels_NoArms_OnlyTheCore()
        {
            var p = new GalaxyParameters(armCount: 0);
            IReadOnlyList<MapLabel> labels = MapRegionLabels.Build(new RegionMap(Seed, p), p);
            Assert.Single(labels);
            Assert.Equal(MapLabelKind.Core, labels[0].Kind);
        }

        private static double Radius(MapLabel l, GalaxyParameters p)
        {
            var (x, y, _) = l.Position.Galactocentric(p);
            return Math.Sqrt(x * x + y * y);
        }
    }
}
