// Sky geometry is display code, not seeded generation: docs/determinism.md does not apply, and nothing here is golden.
using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.MapData;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Orbits;

namespace ProceduralGalaxies.Core.Sky
{
    /// <summary>Where to put a constellation's name in the sky.</summary>
    public readonly struct SkyConstellationLabel
    {
        public SkyConstellationLabel(int figure, string name, string displayName, Double3 direction, int starsFound)
        {
            Figure = figure;
            Name = name;
            DisplayName = displayName;
            Direction = direction;
            StarsFound = starsFound;
        }

        /// <summary><see cref="Constellation.Index"/>, as in <see cref="SkyConstellationLines.SegmentFigures"/>.</summary>
        public int Figure { get; }
        public string Name { get; }
        /// <summary>"Name (the Figure)".</summary>
        public string DisplayName { get; }
        /// <summary>Cube-local unit direction of the centroid of the figure's stars as seen now.</summary>
        public Double3 Direction { get; }
        /// <summary>Figure stars found in the current sky.</summary>
        public int StarsFound { get; }
    }

    /// <summary>
    /// Constellation figures as line segments in the sky cube's local axes (docs/p5-plan.md step 4, "a constellation
    /// toggle"). Figures name their stars by VBID (<see cref="ConstellationMap"/>, normally built once from home); each line
    /// is drawn between those stars as the current visible-star list sees them, so seen from another system the home
    /// figures stretch, and a line whose star is not in the list is dropped. Build on a worker. Immutable by contract.
    /// <para><b>Layout.</b> Segment <c>s</c> is vertices <c>2s</c> and <c>2s + 1</c>. <see cref="Positions"/>: 3 floats per
    /// vertex, cube-local unit directions (<c>Mesh.SetVertices</c>). <see cref="Indices"/>: <c>0 … 2S − 1</c> for
    /// <c>Mesh.SetIndices(…, MeshTopology.Lines, 0)</c>. <see cref="SegmentFigures"/>: the figure of each segment. A chord
    /// seen from the centre projects onto the great-circle arc, so segments need no subdivision.</para>
    /// </summary>
    public sealed class SkyConstellationLines
    {
        public const int VerticesPerSegment = 2;
        public const int PositionComponents = 3;

        private SkyConstellationLines(float[] positions, int[] indices, int[] segmentFigures, SkyConstellationLabel[] labels, int dropped)
        {
            Positions = positions;
            Indices = indices;
            SegmentFigures = segmentFigures;
            Labels = labels;
            SegmentsDropped = dropped;
        }

        public float[] Positions { get; }
        public int[] Indices { get; }
        public int[] SegmentFigures { get; }

        /// <summary>One per constellation with at least one drawn segment, in figure order.</summary>
        public IReadOnlyList<SkyConstellationLabel> Labels { get; }

        public int SegmentCount => SegmentFigures.Length;

        /// <summary>Figure lines left out because a star is not in the current sky.</summary>
        public int SegmentsDropped { get; }

        /// <summary>The cube-local direction of vertex <paramref name="vertex"/>.</summary>
        public Double3 VertexDirection(int vertex) =>
            new Double3(Positions[3 * vertex], Positions[3 * vertex + 1], Positions[3 * vertex + 2]);

        /// <summary>
        /// The figures of <paramref name="map"/> in the sky <paramref name="sky"/> (rotated by <paramref name="rotation"/>).
        /// When the map was built from the sky's own viewpoint, a figure star missing from the list falls back to the
        /// direction stored in the map.
        /// </summary>
        public static SkyConstellationLines Build(ConstellationMap map, VisibleStarList sky, SkyRotation rotation)
        {
            if (map == null) throw new ArgumentNullException(nameof(map));
            if (sky == null) throw new ArgumentNullException(nameof(sky));
            return Build(map.Constellations, sky, rotation, map.Viewpoint.Equals(sky.Origin));
        }

        /// <summary>
        /// Figures in the sky <paramref name="sky"/>. With <paramref name="storedDirectionsFallback"/>, stars missing from the
        /// list use <see cref="ConstellationStar.Direction"/> (only right when the figures were built from the same viewpoint).
        /// </summary>
        public static SkyConstellationLines Build(IReadOnlyList<Constellation> figures, VisibleStarList sky, SkyRotation rotation,
            bool storedDirectionsFallback = false)
        {
            if (figures == null) throw new ArgumentNullException(nameof(figures));
            if (sky == null) throw new ArgumentNullException(nameof(sky));
            var index = new Dictionary<Vbid, int>(sky.Stars.Count);
            for (int i = 0; i < sky.Stars.Count; i++) index[sky.Stars[i].Id] = i;

            var positions = new List<float>();
            var segmentFigures = new List<int>();
            var labels = new List<SkyConstellationLabel>();
            int dropped = 0;
            foreach (Constellation k in figures)
            {
                int n = k.Stars.Count;
                var dirs = new Double3[n];
                var found = new bool[n];
                Double3 sum = Double3.Zero;
                int count = 0;
                for (int m = 0; m < n; m++)
                {
                    ConstellationStar star = k.Stars[m];
                    Double3 g;
                    if (index.TryGetValue(star.Id, out int i)) g = sky.Stars[i].Direction;
                    else if (storedDirectionsFallback) g = star.Direction;
                    else continue;
                    dirs[m] = SkyQuads.ToCubeUnit(g, rotation);
                    found[m] = true;
                    sum += dirs[m];
                    count++;
                }

                int drawn = 0;
                Double3 first = Double3.Zero;
                foreach (var (a, b) in k.Lines)
                {
                    if (!found[a] || !found[b])
                    {
                        dropped++;
                        continue;
                    }
                    if (drawn == 0) first = dirs[a];
                    Add(positions, dirs[a]);
                    Add(positions, dirs[b]);
                    segmentFigures.Add(k.Index);
                    drawn++;
                }
                if (drawn > 0)
                    labels.Add(new SkyConstellationLabel(k.Index, k.Name, k.DisplayName, sum.LengthSquared > 1e-12 ? sum.Normalized() : first, count));
            }

            var indices = new int[segmentFigures.Count * VerticesPerSegment];
            for (int i = 0; i < indices.Length; i++) indices[i] = i;
            return new SkyConstellationLines(positions.ToArray(), indices, segmentFigures.ToArray(), labels.ToArray(), dropped);
        }

        private static void Add(List<float> positions, Double3 d)
        {
            positions.Add((float)d.X);
            positions.Add((float)d.Y);
            positions.Add((float)d.Z);
        }
    }
}
