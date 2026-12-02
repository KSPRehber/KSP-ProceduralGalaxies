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
    /// The resolved stars of a group of sectors (normally a 4³-sector chunk) packed as a static billboard mesh for the galaxy
    /// map's star tier (docs/p5-plan.md decision 7, research 19 §3.4). Size and brightness are not baked: the shader
    /// computes the apparent magnitude from the camera distance each frame, so a camera move costs nothing on the CPU.
    /// Built by <see cref="Pack"/> on a worker; the main thread only uploads the arrays. Immutable by contract: never write
    /// to the arrays.
    /// <para><b>Vertex layout.</b> Packed star <c>k</c> owns vertices <c>4k … 4k+3</c> and indices <c>6k … 6k+5</c>. One
    /// tightly packed array per Unity vertex stream:</para>
    /// <list type="table">
    /// <item><term><see cref="Positions"/></term><description>3 floats per vertex, in light-years, relative to the minimum
    /// corner of <see cref="Origin"/>: <c>(sector − Origin) × SectorSizeLy + local milli-ly / 1000</c>, the same at all four
    /// corners. The mesh's transform is <c>(float)camera.DeltaTo(corner of Origin)</c>, computed in double each frame
    /// (research 19 §3.3). <c>Mesh.SetVertices</c> (Vector3).</description></item>
    /// <item><term><see cref="Uv0"/></term><description>4 floats per vertex: corner x and y (−1 or +1, in the order
    /// (−1, −1), (+1, −1), (+1, +1), (−1, +1)), the star's absolute V magnitude, and 0. <c>Mesh.SetUVs(0, …)</c>
    /// (Vector4).</description></item>
    /// <item><term><see cref="Colors"/></term><description>4 bytes per vertex: the star's colour in linear light (its sRGB
    /// colour decoded, 0–255) and 255. <c>Mesh.SetColors</c> (Color32).</description></item>
    /// <item><term><see cref="Indices"/></term><description>6 ints per star, triangles (4k, 4k+1, 4k+2) and (4k, 4k+2, 4k+3).
    /// A chunk can exceed 65 535 vertices, so set <c>Mesh.indexFormat = UInt32</c> first.</description></item>
    /// </list>
    /// <para>32 bytes per vertex and 24 bytes of indices per star: 152 bytes per star.</para>
    /// <para><b>Shader.</b> Apparent magnitude <c>m = M + 5 log10(d / 32.6156 ly)</c> with d the camera distance in ly
    /// (<see cref="Photometry.ApparentMagnitude"/>), then size and alpha as <see cref="SpriteMapping"/> maps them. Expand
    /// the quad in screen space by <c>corner × size / 2</c> pixels, as the sky's star shader does
    /// (<see cref="SkyStarMesh"/>). Values are linear; additive, ZWrite Off, Cull Off.</para>
    /// <para><b>Order.</b> Sectors in list order; within a sector, its stars in <see cref="SectorPhotometry"/> order
    /// (brightest first). When <c>maxStars</c> caps the chunk, the brightest stars across all sectors are kept (lowest
    /// absolute magnitude; ties go to the earlier sector, then the earlier star). Since each sector is sorted, that keeps
    /// a prefix of every sector's list: <see cref="SectorStarCounts"/> says how long.</para>
    /// </summary>
    public sealed class MapStarChunk
    {
        public const int VerticesPerStar = 4;
        public const int IndicesPerStar = 6;
        public const int PositionComponents = 3;
        public const int Uv0Components = 4;
        public const int ColorComponents = 4;

        /// <summary>Bytes per vertex across the three streams: 3 + 4 floats and 4 bytes.</summary>
        public const int BytesPerVertex = 4 * PositionComponents + 4 * Uv0Components + ColorComponents;

        private readonly int[] _sectorStart;

        private MapStarChunk(SectorCoord origin, int starCount, float[] positions, float[] uv0, byte[] colors, int[] indices,
            int[] sectorStarCounts)
        {
            Origin = origin;
            StarCount = starCount;
            Positions = positions;
            Uv0 = uv0;
            Colors = colors;
            Indices = indices;
            SectorStarCounts = sectorStarCounts;
            _sectorStart = new int[sectorStarCounts.Length + 1];
            for (int i = 0; i < sectorStarCounts.Length; i++) _sectorStart[i + 1] = _sectorStart[i] + sectorStarCounts[i];
        }

        /// <summary>The sector whose minimum corner the positions are relative to.</summary>
        public SectorCoord Origin { get; }

        public int StarCount { get; }
        public int VertexCount => VerticesPerStar * StarCount;

        /// <summary>Per vertex: position relative to <see cref="Origin"/>'s corner, ly.</summary>
        public float[] Positions { get; }

        /// <summary>Per vertex: corner x, corner y, absolute V magnitude, 0.</summary>
        public float[] Uv0 { get; }

        /// <summary>Per vertex: linear R, G, B and 255 (Color32).</summary>
        public byte[] Colors { get; }

        /// <summary>Two triangles per star, 32-bit.</summary>
        public int[] Indices { get; }

        /// <summary>Per input sector, how many of its stars were packed (always its first ones). Never write to it.</summary>
        public int[] SectorStarCounts { get; }

        public long VertexBytes => (long)VertexCount * BytesPerVertex;
        public long IndexBytes => (long)Indices.Length * sizeof(int);

        /// <summary>
        /// Where packed star <paramref name="star"/> came from: the index of its sector in the list given to
        /// <see cref="Pack"/> and its index in that sector's <see cref="SectorPhotometry"/> (for <c>IdOf</c>, picking).
        /// </summary>
        public (int sector, int indexInSector) SourceOf(int star)
        {
            if ((uint)star >= (uint)StarCount) throw new ArgumentOutOfRangeException(nameof(star));
            int lo = 0, hi = SectorStarCounts.Length - 1;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) >> 1;
                if (_sectorStart[mid] <= star) lo = mid;
                else hi = mid - 1;
            }
            return (lo, star - _sectorStart[lo]);
        }

        /// <summary>
        /// Packs the stars of <paramref name="sectors"/> relative to <paramref name="origin"/>'s minimum corner. At most
        /// <paramref name="maxStars"/> stars, the brightest (see the class remarks). Pure and thread-safe.
        /// </summary>
        public static MapStarChunk Pack(IReadOnlyList<SectorPhotometry> sectors, SectorCoord origin, GalaxyParameters parameters,
            int maxStars = int.MaxValue)
        {
            if (sectors == null) throw new ArgumentNullException(nameof(sectors));
            if (parameters == null) throw new ArgumentNullException(nameof(parameters));
            if (maxStars < 0) throw new ArgumentOutOfRangeException(nameof(maxStars));
            int n = sectors.Count;
            var take = new int[n];
            long total = 0;
            for (int i = 0; i < n; i++)
            {
                SectorPhotometry s = sectors[i] ?? throw new ArgumentException("A sector is null.", nameof(sectors));
                take[i] = s.Count;
                total += s.Count;
            }
            if (total > maxStars) TakeBrightest(sectors, take, maxStars);
            int count = 0;
            for (int i = 0; i < n; i++) count += take[i];
            if ((long)count * VerticesPerStar * Uv0Components > int.MaxValue) throw new ArgumentException("Too many stars for one chunk.", nameof(sectors));

            var positions = new float[count * VerticesPerStar * PositionComponents];
            var uv0 = new float[count * VerticesPerStar * Uv0Components];
            var colors = new byte[count * VerticesPerStar * ColorComponents];
            var indices = new int[count * IndicesPerStar];
            byte[] toLinear = SrgbBytes.ToLinearByte;
            double size = parameters.SectorSizeLy;
            int k = 0;
            for (int i = 0; i < n; i++)
            {
                SectorPhotometry s = sectors[i];
                // GalaxyPosition.DeltaTo from the corner of Origin, term for term, so the floats match it.
                double bx = (s.Sector.X - origin.X) * size, by = (s.Sector.Y - origin.Y) * size, bz = (s.Sector.Z - origin.Z) * size;
                for (int j = 0; j < take[i]; j++, k++)
                {
                    float x = (float)(bx + s.X[j] / 1000.0), y = (float)(by + s.Y[j] / 1000.0), z = (float)(bz + s.Z[j] / 1000.0);
                    float mag = s.AbsMag[j];
                    uint rgb = s.Rgb[j];
                    byte r = toLinear[(rgb >> 16) & 0xFF], g = toLinear[(rgb >> 8) & 0xFF], b = toLinear[rgb & 0xFF];
                    for (int v = 0; v < VerticesPerStar; v++)
                    {
                        int vi = k * VerticesPerStar + v;
                        positions[3 * vi] = x;
                        positions[3 * vi + 1] = y;
                        positions[3 * vi + 2] = z;
                        uv0[4 * vi] = SkyQuads.CornerX(v);
                        uv0[4 * vi + 1] = SkyQuads.CornerY(v);
                        uv0[4 * vi + 2] = mag;
                        uv0[4 * vi + 3] = 0;
                        colors[4 * vi] = r;
                        colors[4 * vi + 1] = g;
                        colors[4 * vi + 2] = b;
                        colors[4 * vi + 3] = 255;
                    }
                    SkyQuads.WriteQuadIndices(indices, k);
                }
            }
            return new MapStarChunk(origin, count, positions, uv0, colors, indices, take);
        }

        /// <summary>
        /// Sets <paramref name="take"/> to the prefix lengths that keep the <paramref name="maxStars"/> brightest stars:
        /// a k-way merge of the sorted sectors with a binary heap, ties to the lower sector index.
        /// </summary>
        private static void TakeBrightest(IReadOnlyList<SectorPhotometry> sectors, int[] take, int maxStars)
        {
            int n = sectors.Count;
            var heap = new int[n];
            int size = 0;
            // take[i] becomes the number of stars taken from sector i; a sector is in the heap while it has more.
            Array.Clear(take, 0, n);
            for (int i = 0; i < n; i++)
            {
                if (sectors[i].Count == 0) continue;
                int c = size++;
                heap[c] = i;
                while (c > 0)
                {
                    int parent = (c - 1) >> 1;
                    if (!Before(heap[c], heap[parent], sectors, take)) break;
                    (heap[c], heap[parent]) = (heap[parent], heap[c]);
                    c = parent;
                }
            }
            for (int t = 0; t < maxStars && size > 0; t++)
            {
                int s = heap[0];
                take[s]++;
                // The top's key is now its sector's next star; or the sector is used up and leaves the heap.
                if (take[s] >= sectors[s].Count) heap[0] = heap[--size];
                if (size > 0) SiftDown(heap, size, 0, sectors, take);
            }
        }

        /// <summary>Heap order: the magnitude of each sector's next star, then the sector index.</summary>
        private static bool Before(int a, int b, IReadOnlyList<SectorPhotometry> sectors, int[] take)
        {
            float ma = sectors[a].AbsMag[take[a]], mb = sectors[b].AbsMag[take[b]];
            return ma < mb || (ma == mb && a < b);
        }

        private static void SiftDown(int[] heap, int size, int i, IReadOnlyList<SectorPhotometry> sectors, int[] take)
        {
            while (true)
            {
                int l = 2 * i + 1, r = l + 1, best = i;
                if (l < size && Before(heap[l], heap[best], sectors, take)) best = l;
                if (r < size && Before(heap[r], heap[best], sectors, take)) best = r;
                if (best == i) return;
                (heap[i], heap[best]) = (heap[best], heap[i]);
                i = best;
            }
        }
    }
}
