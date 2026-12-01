using System;
using System.Linq;
using ProceduralGalaxies.Core.MapData;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Orbits;
using ProceduralGalaxies.Core.Sky;
using Xunit;
using Xunit.Abstractions;

namespace ProceduralGalaxies.Core.Tests.Sky
{
    public class SkyConstellationLinesTests
    {
        private static readonly SkyRotation Rot = SkyStarTests.Rot;
        private static readonly Lazy<ConstellationMap> MapLazy =
            new Lazy<ConstellationMap>(() => ConstellationMap.Build(SkyStarTests.Sky, SkyStarTests.Seed));

        private readonly ITestOutputHelper _out;

        public SkyConstellationLinesTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void Lines_JoinTheFigureStarsInCubeAxes()
        {
            ConstellationMap map = MapLazy.Value;
            VisibleStarList sky = SkyStarTests.Sky;
            SkyConstellationLines lines = SkyConstellationLines.Build(map, sky, Rot);
            int expected = map.Constellations.Sum(k => k.Lines.Count);
            Assert.True(expected > 50, $"{expected} figure lines");
            Assert.Equal(expected, lines.SegmentCount);
            Assert.Equal(0, lines.SegmentsDropped);
            Assert.Equal(6 * expected, lines.Positions.Length);
            Assert.Equal(Enumerable.Range(0, 2 * expected), lines.Indices);

            var byId = sky.Stars.ToDictionary(s => s.Id, s => s.Direction);
            int seg = 0;
            foreach (Constellation k in map.Constellations)
                foreach (var (a, b) in k.Lines)
                {
                    Assert.Equal(k.Index, lines.SegmentFigures[seg]);
                    foreach (var (end, v) in new[] { (a, 2 * seg), (b, 2 * seg + 1) })
                    {
                        Double3 g = byId[k.Stars[end].Id];
                        SkyStarTests.AssertClose(SkyFrame.ToCube(Rot.Apply(g)), lines.Positions[3 * v], lines.Positions[3 * v + 1], lines.Positions[3 * v + 2]);
                    }
                    seg++;
                }

            // One label per drawn figure, at its centroid: seen from the map's own viewpoint, the map's centre direction.
            var drawn = map.Constellations.Where(k => k.Lines.Count > 0).ToList();
            Assert.Equal(drawn.Select(k => k.Index), lines.Labels.Select(l => l.Figure));
            foreach (SkyConstellationLabel label in lines.Labels)
            {
                Constellation k = map.Constellations[label.Figure];
                Assert.Equal(k.Name, label.Name);
                Assert.Equal(k.DisplayName, label.DisplayName);
                Assert.Equal(k.Stars.Count, label.StarsFound);
                Assert.True(Double3.Distance(SkyFrame.ToCube(Rot.Apply(k.Centre)), label.Direction) < 1e-9);
            }

            SkyConstellationLines again = SkyConstellationLines.Build(map, sky, Rot);
            Assert.Equal(lines.Positions, again.Positions);
            Assert.Equal(lines.SegmentFigures, again.SegmentFigures);
        }

        [Fact]
        public void SeenFromElsewhere_FiguresStretchAndLinesToMissingStarsDrop()
        {
            ConstellationMap map = MapLazy.Value;
            VisibleStarList there = SkyStarTests.SkyFrom(new SectorCoord(422, 1, 0));
            SkyRotation rot = SkyFrame.ForSystem(new Vbid(SkyStarTests.Seed, new SectorCoord(422, 1, 0), 3));
            SkyConstellationLines lines = SkyConstellationLines.Build(map, there, rot);
            int total = map.Constellations.Sum(k => k.Lines.Count);
            Assert.Equal(total, lines.SegmentCount + lines.SegmentsDropped);
            Assert.True(lines.SegmentCount > 0 && lines.SegmentsDropped > 0, $"{lines.SegmentCount} drawn, {lines.SegmentsDropped} dropped");

            var byId = there.Stars.ToDictionary(s => s.Id, s => s.Direction);
            int seg = 0;
            double moved = 0;
            foreach (Constellation k in map.Constellations)
                foreach (var (a, b) in k.Lines)
                {
                    if (!byId.ContainsKey(k.Stars[a].Id) || !byId.ContainsKey(k.Stars[b].Id)) continue;
                    Assert.Equal(k.Index, lines.SegmentFigures[seg]);
                    Double3 g = byId[k.Stars[a].Id];
                    SkyStarTests.AssertClose(SkyFrame.ToCube(rot.Apply(g)), lines.Positions[6 * seg], lines.Positions[6 * seg + 1], lines.Positions[6 * seg + 2]);
                    moved = Math.Max(moved, Math.Acos(Math.Min(1, Double3.Dot(g, k.Stars[a].Direction))));
                    seg++;
                }
            Assert.Equal(lines.SegmentCount, seg);
            Assert.True(moved > 1e-3, "the home figures should shift when seen from another star");
            Assert.All(lines.Labels, l => Assert.Equal(1, l.Direction.Length, 9));
            _out.WriteLine($"From 2 sectors away: {lines.SegmentCount} of {total} lines drawn, {lines.Labels.Count} labels, largest shift {moved * 180 / Math.PI:F1}°");

            // Forcing the stored directions draws every line (right only at the map's own viewpoint).
            SkyConstellationLines stored = SkyConstellationLines.Build(map.Constellations, there, rot, storedDirectionsFallback: true);
            Assert.Equal(total, stored.SegmentCount);
        }
    }
}
