// Map geometry is display code, not seeded generation, and nothing here is golden.
using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.MapData;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Sky;

namespace ProceduralGalaxies.Core.Map
{
    /// <summary>
    /// Constellation figures drawn in 3D in the galaxy (research 19 §3.7, docs/p5-plan.md step 6). Each line joins the
    /// figure's two stars where they really are, so the home figures look as in the home sky from home and stretch apart
    /// from anywhere else. Build on a worker (one <see cref="SectorGenerator.GenerateStar"/> per figure star); immutable by
    /// contract: never write to the arrays.
    /// <para><b>Layout.</b> Segment <c>s</c> is vertices <c>2s</c> and <c>2s + 1</c>. <see cref="Positions"/>: 3 floats per
    /// vertex, light-years relative to the minimum corner of <see cref="Origin"/>, as <see cref="GalaxyPosition.DeltaTo"/>
    /// from that corner gives them (the mesh's transform is <c>(float)camera.DeltaTo(corner of Origin)</c>, computed in
    /// double each frame, as for <see cref="MapStarChunk"/>). Draw with indices <c>0 … 2S − 1</c> and
    /// <c>MeshTopology.Lines</c>. <see cref="SegmentFigures"/>: the <see cref="Constellation.Index"/> of each segment.</para>
    /// </summary>
    public sealed class MapConstellationLines
    {
        public const int VerticesPerSegment = 2;
        public const int PositionComponents = 3;

        private MapConstellationLines(SectorCoord origin, float[] positions, int[] segmentFigures, MapLabel[] labels)
        {
            Origin = origin;
            Positions = positions;
            SegmentFigures = segmentFigures;
            Labels = labels;
        }

        /// <summary>The sector whose minimum corner the positions are relative to.</summary>
        public SectorCoord Origin { get; }

        /// <summary>Per vertex: position relative to <see cref="Origin"/>'s corner, ly. Two vertices per segment.</summary>
        public float[] Positions { get; }

        public int SegmentCount => SegmentFigures.Length;

        /// <summary>Per segment: the <see cref="Constellation.Index"/> of its figure.</summary>
        public int[] SegmentFigures { get; }

        /// <summary>
        /// One per figure with at least one line, in figure order: <see cref="Constellation.DisplayName"/> at the mean
        /// position of the figure's stars, <see cref="MapLabelKind.Constellation"/>.
        /// </summary>
        public IReadOnlyList<MapLabel> Labels { get; }

        /// <summary>
        /// The figures of <paramref name="map"/>, with star positions from <paramref name="generator"/> (home's synthetic VBID
        /// at <see cref="HomeSystem.Position"/>), relative to the corner of <paramref name="origin"/>. Pure and thread-safe.
        /// </summary>
        public static MapConstellationLines Build(ConstellationMap map, SectorGenerator generator, SectorCoord origin)
        {
            if (map == null) throw new ArgumentNullException(nameof(map));
            if (generator == null) throw new ArgumentNullException(nameof(generator));
            GalaxyParameters p = generator.Parameters;
            var corner = new GalaxyPosition(origin, 0, 0, 0);
            var positions = new List<float>();
            var figures = new List<int>();
            var labels = new List<MapLabel>();
            foreach (Constellation c in map.Constellations)
            {
                if (c.Lines.Count == 0) continue;
                int n = c.Stars.Count;
                var delta = new (double x, double y, double z)[n];
                double mx = 0, my = 0, mz = 0;
                for (int i = 0; i < n; i++)
                {
                    delta[i] = corner.DeltaTo(PositionOf(c.Stars[i].Id, generator, p), p);
                    mx += delta[i].x;
                    my += delta[i].y;
                    mz += delta[i].z;
                }
                foreach (var (a, b) in c.Lines)
                {
                    Add(positions, delta[a]);
                    Add(positions, delta[b]);
                    figures.Add(c.Index);
                }
                labels.Add(new MapLabel(c.DisplayName, corner.Offset(mx / n, my / n, mz / n, p), MapLabelKind.Constellation));
            }
            return new MapConstellationLines(origin, positions.ToArray(), figures.ToArray(), labels.ToArray());
        }

        // Home and the galactic centre through the shared resolver (deep-sky plan DS9); a figure star is always one of them or generated.
        private static GalaxyPosition PositionOf(Vbid id, SectorGenerator generator, GalaxyParameters p) =>
            HomeSystem.IsHome(id) ? HomeSystem.Position(p) : Systems.GalaxyObjects.PositionOf(generator, id);

        private static void Add(List<float> list, (double x, double y, double z) v)
        {
            list.Add((float)v.x);
            list.Add((float)v.y);
            list.Add((float)v.z);
        }
    }
}
