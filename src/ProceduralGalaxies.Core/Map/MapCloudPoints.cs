using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.MapData;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Sky;

namespace ProceduralGalaxies.Core.Map
{
    /// <summary>
    /// The map's middle tier as points (docs/p5-plan.md step 5): each cloud cell becomes a handful of stand-in stars
    /// scattered through its volume, so flying in at 500–12 000 ly views passes through a 3D field whose density follows the
    /// disc and the arms, instead of a grid of soft blobs. Cosmetic: the points are not real stars and are never picked.
    /// <para>
    /// A cell's light is split evenly over its points: each gets the cell's absolute V magnitude + 2.5 log10(points), so the
    /// field is as bright in total as the aggregate. The map draws them by intensity rather than magnitude (a dense field
    /// drawn by magnitude floods the screen): uv0.w is the cell's surface-brightness intensity, the curve of
    /// <see cref="MapSprites.FromCloud"/>. Same vertex layout as <see cref="MapStarChunk"/> (4 vertices per point, uv0 =
    /// corner x, corner y, absolute magnitude, intensity; linear colour). Positions are relative to the corner of
    /// <see cref="Origin"/>. Deterministic for a seed: a cell always gets the same points.
    /// </para>
    /// </summary>
    public sealed class MapCloudPoints
    {
        public const int Version = 1;
        /// <summary>Points for a cell holding <c>(4 × DensityStep)²</c> expected stars or more.</summary>
        public const int DefaultMaxPointsPerCell = 40;
        private const double DensityStep = 6;

        private MapCloudPoints(SectorCoord origin, int count, float[] positions, float[] uv0, byte[] colors, int[] indices)
        {
            Origin = origin;
            PointCount = count;
            Positions = positions;
            Uv0 = uv0;
            Colors = colors;
            Indices = indices;
        }

        public SectorCoord Origin { get; }
        public int PointCount { get; }
        public float[] Positions { get; }
        public float[] Uv0 { get; }
        public byte[] Colors { get; }
        public int[] Indices { get; }

        /// <summary>How many points a cell gets: grows with the square root of its expected star count, at least one.</summary>
        public static int PointsFor(double expectedStars, int maxPointsPerCell = DefaultMaxPointsPerCell)
        {
            if (!(expectedStars > 0)) return 0;
            int k = (int)Math.Ceiling(Math.Sqrt(expectedStars) / DensityStep);
            return Math.Max(1, Math.Min(maxPointsPerCell, k));
        }

        public static MapCloudPoints Build(IReadOnlyList<CloudCellInfo> cells, CloudGrid grid, SectorCoord origin, ulong seed,
            int maxPointsPerCell = DefaultMaxPointsPerCell)
        {
            if (cells == null) throw new ArgumentNullException(nameof(cells));
            if (grid == null) throw new ArgumentNullException(nameof(grid));
            if (maxPointsPerCell < 1) throw new ArgumentOutOfRangeException(nameof(maxPointsPerCell));
            var counts = new int[cells.Count];
            int total = 0;
            for (int i = 0; i < cells.Count; i++)
            {
                counts[i] = cells[i] == null || cells[i].IsEmpty ? 0 : PointsFor(cells[i].ExpectedStarCount, maxPointsPerCell);
                total += counts[i];
            }

            const int V = MapStarChunk.VerticesPerStar;
            var positions = new float[total * V * 3];
            var uv0 = new float[total * V * 4];
            var colors = new byte[total * V * 4];
            var indices = new int[total * MapStarChunk.IndicesPerStar];
            double sectorLy = grid.Galaxy.SectorSizeLy, cellLy = grid.CellSizeLy;
            int k = 0;
            for (int i = 0; i < cells.Count; i++)
            {
                if (counts[i] == 0) continue;
                CloudCellInfo cell = cells[i];
                SectorCoord first = grid.FirstSector(cell.Cell);
                double bx = (first.X - origin.X) * sectorLy, by = (first.Y - origin.Y) * sectorLy, bz = (first.Z - origin.Z) * sectorLy;
                float mag = (float)(cell.AbsoluteMagnitudeV + 2.5 * DetMath.Log10(counts[i]));
                float intensity = (float)MapSprites.FromCloud(cell, grid).Intensity;
                SrgbColor c = cell.Color;
                var rng = new SplitMix64(SplitMix64.Mix(seed ^ 0x4D61704E6562756CUL) ^ SplitMix64.Mix((ulong)cell.Cell.X * 0x9E3779B97F4A7C15UL ^
                    (ulong)cell.Cell.Y * 0xC2B2AE3D27D4EB4FUL ^ (ulong)cell.Cell.Z * 0x165667B19E3779F9UL ^ (ulong)grid.SectorsPerCell));
                for (int p = 0; p < counts[i]; p++, k++)
                {
                    float x = (float)(bx + Unit(rng.Next()) * cellLy);
                    float y = (float)(by + Unit(rng.Next()) * cellLy);
                    float z = (float)(bz + Unit(rng.Next()) * cellLy);
                    // A little spread in colour around the cell's mean, between warmer and bluer, so the field reads as stars.
                    double t = Unit(rng.Next()) * 2 - 1;
                    byte r = SrgbBytes.Encode(Math.Max(0, Math.Min(1, SrgbBytes.Decode(c.R) * (1 + 0.18 * t))));
                    byte g = SrgbBytes.Encode(Math.Max(0, Math.Min(1, SrgbBytes.Decode(c.G))));
                    byte b = SrgbBytes.Encode(Math.Max(0, Math.Min(1, SrgbBytes.Decode(c.B) * (1 - 0.18 * t))));
                    r = SrgbBytes.ToLinearByte[r];
                    g = SrgbBytes.ToLinearByte[g];
                    b = SrgbBytes.ToLinearByte[b];
                    for (int v = 0; v < V; v++)
                    {
                        int vi = k * V + v;
                        positions[3 * vi] = x;
                        positions[3 * vi + 1] = y;
                        positions[3 * vi + 2] = z;
                        uv0[4 * vi] = SkyQuads.CornerX(v);
                        uv0[4 * vi + 1] = SkyQuads.CornerY(v);
                        uv0[4 * vi + 2] = mag;
                        uv0[4 * vi + 3] = intensity;
                        colors[4 * vi] = r;
                        colors[4 * vi + 1] = g;
                        colors[4 * vi + 2] = b;
                        colors[4 * vi + 3] = 255;
                    }
                    SkyQuads.WriteQuadIndices(indices, k);
                }
            }
            return new MapCloudPoints(origin, total, positions, uv0, colors, indices);
        }

        /// <summary>A uniform double in [0, 1) from 53 random bits.</summary>
        private static double Unit(ulong bits) => (bits >> 11) * (1.0 / (1UL << 53));
    }
}
