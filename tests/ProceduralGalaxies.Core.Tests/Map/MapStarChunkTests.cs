using System;
using System.Collections.Generic;
using System.Linq;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Map;
using ProceduralGalaxies.Core.MapData;
using ProceduralGalaxies.Core.Model;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Map
{
    public class MapStarChunkTests
    {
        private static readonly GalaxyParameters P = GalaxyParameters.Default;
        private static readonly SectorGenerator Gen = new SectorGenerator(0xC0FFEE, P);
        private static readonly SectorCoord Origin = new SectorCoord(420, 0, -1);
        private static readonly Lazy<SectorPhotometry[]> Sectors = new Lazy<SectorPhotometry[]>(() => new[]
        {
            SectorPhotometry.Build(Gen, new SectorCoord(420, 0, 0)),
            SectorPhotometry.Build(Gen, new SectorCoord(421, 0, 0)),
            SectorPhotometry.Build(Gen, new SectorCoord(420, 1, -1)),
            SectorPhotometry.Build(Gen, new SectorCoord(423, 3, 2)),
        });

        [Fact]
        public void Pack_PlacesEveryStarAtItsDeltaFromTheOriginCorner()
        {
            SectorPhotometry[] sectors = Sectors.Value;
            MapStarChunk chunk = MapStarChunk.Pack(sectors, Origin, P);
            int total = sectors.Sum(s => s.Count);
            Assert.True(total > 1000, total.ToString());
            Assert.Equal(total, chunk.StarCount);
            Assert.Equal(Origin, chunk.Origin);
            Assert.Equal(4 * total * 3, chunk.Positions.Length);
            Assert.Equal(4 * total * 4, chunk.Uv0.Length);
            Assert.Equal(4 * total * 4, chunk.Colors.Length);
            Assert.Equal(6 * total, chunk.Indices.Length);
            Assert.Equal(sectors.Select(s => s.Count).ToArray(), chunk.SectorStarCounts);

            var corner = new GalaxyPosition(Origin, 0, 0, 0);
            int k = 0;
            for (int si = 0; si < sectors.Length; si++)
                for (int i = 0; i < sectors[si].Count; i++, k++)
                {
                    SectorPhotometry s = sectors[si];
                    var (dx, dy, dz) = corner.DeltaTo(s.Position(i), P);
                    var (lr, lg, lb) = s.ColorOf(i).ToLinear();
                    for (int v = 0; v < 4; v++)
                    {
                        int vi = 4 * k + v;
                        Assert.Equal((float)dx, chunk.Positions[3 * vi]);
                        Assert.Equal((float)dy, chunk.Positions[3 * vi + 1]);
                        Assert.Equal((float)dz, chunk.Positions[3 * vi + 2]);
                        Assert.Equal(v == 1 || v == 2 ? 1f : -1f, chunk.Uv0[4 * vi]);
                        Assert.Equal(v >= 2 ? 1f : -1f, chunk.Uv0[4 * vi + 1]);
                        Assert.Equal(s.AbsoluteMagnitude(i), chunk.Uv0[4 * vi + 2]);
                        Assert.Equal(0f, chunk.Uv0[4 * vi + 3]);
                        Assert.InRange(chunk.Colors[4 * vi], Math.Round(lr * 255) - 1, Math.Round(lr * 255) + 1);
                        Assert.InRange(chunk.Colors[4 * vi + 1], Math.Round(lg * 255) - 1, Math.Round(lg * 255) + 1);
                        Assert.InRange(chunk.Colors[4 * vi + 2], Math.Round(lb * 255) - 1, Math.Round(lb * 255) + 1);
                        Assert.Equal(255, chunk.Colors[4 * vi + 3]);
                    }
                    Assert.Equal((si, i), chunk.SourceOf(k));
                }
            AssertQuadIndices(chunk);
        }

        [Fact]
        public void Pack_CapKeepsTheBrightestAcrossSectors()
        {
            SectorPhotometry[] sectors = Sectors.Value;
            const int cap = 300;
            MapStarChunk chunk = MapStarChunk.Pack(sectors, Origin, P, cap);
            Assert.Equal(cap, chunk.StarCount);
            Assert.Equal(cap, chunk.SectorStarCounts.Sum());

            // Every kept star is at least as bright as every dropped one.
            float keptFaintest = float.MinValue, droppedBrightest = float.MaxValue;
            for (int si = 0; si < sectors.Length; si++)
            {
                int kept = chunk.SectorStarCounts[si];
                Assert.InRange(kept, 0, sectors[si].Count);
                if (kept > 0) keptFaintest = Math.Max(keptFaintest, sectors[si].AbsoluteMagnitude(kept - 1));
                if (kept < sectors[si].Count) droppedBrightest = Math.Min(droppedBrightest, sectors[si].AbsoluteMagnitude(kept));
            }
            Assert.True(keptFaintest <= droppedBrightest, $"{keptFaintest} vs {droppedBrightest}");
            float[] all = sectors.SelectMany(s => Enumerable.Range(0, s.Count).Select(s.AbsoluteMagnitude)).OrderBy(m => m).ToArray();
            Assert.Equal(all[cap - 1], keptFaintest);

            // Packed in sector order, each sector's prefix in photometry order.
            int k = 0;
            for (int si = 0; si < sectors.Length; si++)
                for (int i = 0; i < chunk.SectorStarCounts[si]; i++, k++)
                    Assert.Equal(sectors[si].AbsoluteMagnitude(i), chunk.Uv0[16 * k + 2]);
            AssertQuadIndices(chunk);

            Assert.Equal(0, MapStarChunk.Pack(sectors, Origin, P, 0).StarCount);
            Assert.Equal(chunk.Positions, MapStarChunk.Pack(sectors, Origin, P, cap).Positions);
            Assert.Throws<ArgumentOutOfRangeException>(() => MapStarChunk.Pack(sectors, Origin, P, -1));
        }

        [Fact]
        public void Pack_UsesIndicesBeyond16Bits()
        {
            SectorPhotometry s = Sectors.Value[0];
            var many = Enumerable.Repeat(s, 70_000 / s.Count + 1).ToList(); // the same sector repeated: > 65 535 vertices
            MapStarChunk chunk = MapStarChunk.Pack(many, s.Sector, P);
            Assert.True(chunk.VertexCount > 65_535);
            Assert.Equal(chunk.VertexCount - 1, chunk.Indices.Max());
            AssertQuadIndices(chunk);
            Assert.Equal(0, MapStarChunk.Pack(new List<SectorPhotometry>(), Origin, P).StarCount);
            Assert.Throws<ArgumentException>(() => MapStarChunk.Pack(new SectorPhotometry[] { null! }, Origin, P));
        }

        private static void AssertQuadIndices(MapStarChunk chunk)
        {
            for (int k = 0; k < chunk.StarCount; k++)
            {
                int b = 4 * k;
                Assert.Equal(new[] { b, b + 1, b + 2, b, b + 2, b + 3 }, chunk.Indices.Skip(6 * k).Take(6).ToArray());
            }
            Assert.All(chunk.Indices, i => Assert.InRange(i, 0, chunk.VertexCount - 1));
        }
    }
}
