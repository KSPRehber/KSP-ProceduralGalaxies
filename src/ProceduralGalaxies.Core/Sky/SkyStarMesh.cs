// Sky geometry is display code, not seeded generation: docs/determinism.md does not apply, and nothing here is golden.
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.MapData;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Orbits;

namespace ProceduralGalaxies.Core.Sky
{
    /// <summary>
    /// Resolved stars packed as quads for the sky (docs/p5-plan.md decisions 1 and 4, research 18 §3.5 and §5.3 item 8).
    /// Built by <see cref="SkyStarPacker"/> on a worker; the main thread only uploads the arrays. Immutable by contract:
    /// the arrays are handed out as they are, so never write to them.
    /// <para><b>Vertex layout.</b> Star <c>k</c> owns vertices <c>4k … 4k+3</c> and indices <c>6k … 6k+5</c>. One tightly
    /// packed array per Unity vertex stream:</para>
    /// <list type="table">
    /// <item><term><see cref="Positions"/></term><description>3 floats per vertex: the star's unit direction in the sky
    /// cube's local axes, <c>SkyFrame.ToCube(R_sys · g)</c>, the same at all four corners. For <c>Mesh.SetVertices</c>
    /// (Vector3).</description></item>
    /// <item><term><see cref="Uv0"/></term><description>4 floats per vertex: corner x and corner y (−1 or +1, in the order
    /// (−1, −1), (+1, −1), (+1, +1), (−1, +1)), the sprite's diameter in screen pixels and its apparent magnitude (after
    /// extinction by dark nebulae). For <c>Mesh.SetUVs(0, …)</c> (Vector4).</description></item>
    /// <item><term><see cref="Colors"/></term><description>4 bytes per vertex: the star's linear-light R, G, B (decoded from
    /// its sRGB colour, 0–255) and the sprite alpha × 255 (at least 1). For <c>Mesh.SetColors</c> (Color32).</description></item>
    /// <item><term><see cref="Indices"/></term><description>6 ints per star: triangles (4k, 4k+1, 4k+2) and (4k, 4k+2, 4k+3).
    /// 20 000 stars are 80 000 vertices, so <c>Mesh.indexFormat = UInt32</c>, then
    /// <c>Mesh.SetIndices(…, MeshTopology.Triangles, 0)</c>.</description></item>
    /// </list>
    /// <para>32 bytes per vertex (12 + 16 + 4) plus 24 bytes of indices per star: 20 000 stars take 2.56 MB of vertices and
    /// 0.48 MB of indices. Per star, <see cref="Ids"/> and <see cref="SourceIndices"/> are parallel arrays for picking.
    /// Arrays go to Unity without a per-element loop as <c>NativeArray</c>s reinterpreted to Vector3, Vector4 and Color32
    /// (Unity 2019.3+), or are copied into Unity arrays.</para>
    /// <para><b>Shader.</b> A simple one draws <see cref="SpriteMapping"/>'s look directly: project the direction, then move
    /// the clip position by <c>corner × size / 2</c> pixels (<c>× 2 / _ScreenParams.xy × clip.w</c>), and output colour × alpha
    /// with a round falloff over the corner coordinates. Additive, ZWrite Off, ZTest Always, Cull Off (the quad is built in
    /// screen space, so its winding depends on the projection), <c>ColorMask RGB</c>. A shader that recomputes size and
    /// alpha from the magnitude (a fainter limit, a fade) reads <c>Uv0.w</c>. Values are linear: encode to sRGB once, at the
    /// end (KSP renders in gamma space). Vertices lie on the unit sphere: scale the parent to the sky radius, and keep the
    /// mesh bounds around the origin.</para>
    /// <para><c>R_sys</c> is baked into the directions, so the parent needs no rotation of its own under the cube. To keep one
    /// mesh across systems instead (research 18 §4.3), pack with <see cref="SkyRotation.Identity"/> and give the parent the
    /// swizzled rotation <c>S · R_sys · S</c> (S swaps y and z).</para>
    /// </summary>
    public sealed class SkyStarMesh
    {
        public const int VerticesPerStar = 4;
        public const int IndicesPerStar = 6;
        public const int PositionComponents = 3;
        public const int Uv0Components = 4;
        public const int ColorComponents = 4;

        /// <summary>Bytes per vertex across the three streams: 3 + 4 floats and 4 bytes.</summary>
        public const int BytesPerVertex = 4 * PositionComponents + 4 * Uv0Components + ColorComponents;

        internal SkyStarMesh(GalaxyPosition origin, SkyRotation rotation, SpriteMapping mapping, float[] positions, float[] uv0,
            byte[] colors, int[] indices, Vbid[] ids, int[] sourceIndices, int dimmed)
        {
            Origin = origin;
            Rotation = rotation;
            Mapping = mapping;
            Positions = positions;
            Uv0 = uv0;
            Colors = colors;
            Indices = indices;
            Ids = ids;
            SourceIndices = sourceIndices;
            StarsDimmed = dimmed;
        }

        /// <summary>Where the sky is seen from (the visible-star list's origin).</summary>
        public GalaxyPosition Origin { get; }

        /// <summary>The galactic-to-system rotation baked into the directions.</summary>
        public SkyRotation Rotation { get; }

        public SpriteMapping Mapping { get; }

        public int StarCount => Ids.Length;
        public int VertexCount => VerticesPerStar * StarCount;
        public int IndexCount => Indices.Length;

        /// <summary>Cube-local unit direction per vertex, xyz.</summary>
        public float[] Positions { get; }

        /// <summary>Per vertex: corner x, corner y, diameter in pixels, apparent magnitude.</summary>
        public float[] Uv0 { get; }

        /// <summary>Per vertex: linear R, G, B and alpha, 0–255 (Color32).</summary>
        public byte[] Colors { get; }

        /// <summary>Two triangles per star, 32-bit.</summary>
        public int[] Indices { get; }

        /// <summary>Per star: its VBID (what a click selects).</summary>
        public Vbid[] Ids { get; }

        /// <summary>Per star: its index in <see cref="VisibleStarList.Stars"/>. Ascending: stars stay brightest first.</summary>
        public int[] SourceIndices { get; }

        /// <summary>Stars dimmed by a dark nebula in front of them (diagnostics).</summary>
        public int StarsDimmed { get; }

        public long VertexBytes => (long)VertexCount * BytesPerVertex;
        public long IndexBytes => (long)IndexCount * sizeof(int);

        /// <summary>The cube-local unit direction of packed star <paramref name="star"/>.</summary>
        public Double3 DirectionOf(int star)
        {
            int p = star * VerticesPerStar * PositionComponents;
            return new Double3(Positions[p], Positions[p + 1], Positions[p + 2]);
        }

        /// <summary>Apparent magnitude of packed star <paramref name="star"/> as drawn (after extinction).</summary>
        public float MagnitudeOf(int star) => Uv0[star * VerticesPerStar * Uv0Components + 3];

        /// <summary>
        /// An <see cref="AngularPicker"/> over the drawn stars in cube-local axes: pick with the click ray in the sky
        /// object's local space, and <see cref="SkyStarSelection.IdOf"/> turns the result into a VBID. Build it on the worker
        /// with the mesh.
        /// </summary>
        public AngularPicker CreatePicker(int resolution = 64)
        {
            int n = StarCount;
            var dirs = new Double3[n];
            var mags = new float[n];
            for (int k = 0; k < n; k++)
            {
                dirs[k] = DirectionOf(k);
                mags[k] = MagnitudeOf(k);
            }
            return AngularPicker.Build(dirs, mags, resolution);
        }
    }

    /// <summary>
    /// Packs a <see cref="VisibleStarList"/> into a <see cref="SkyStarMesh"/>. Pure and thread-safe: run it on a worker
    /// after the star query, once per system (stars do not move measurably within one, research 18 §4.4).
    /// </summary>
    public static class SkyStarPacker
    {
        /// <summary>
        /// Packs every star that <paramref name="mapping"/> draws (alpha above 0), brightest first. Directions are rotated by
        /// <paramref name="rotation"/> (<see cref="SkyFrame.ForSystem"/>) and swizzled into the cube's axes. With
        /// <paramref name="extinction"/>, stars behind a dark nebula are dimmed by its transmission
        /// (<see cref="SkySpriteSet.Transmission"/>) before the mapping, so some drop out.
        /// </summary>
        public static SkyStarMesh Pack(VisibleStarList stars, SkyRotation rotation, SpriteMapping? mapping = null,
            SkySpriteSet? extinction = null, CancellationToken cancellation = default)
        {
            if (stars == null) throw new ArgumentNullException(nameof(stars));
            SpriteMapping map = mapping ?? SpriteMapping.Default;
            IReadOnlyList<VisibleStar> list = stars.Stars;
            int n = list.Count;
            bool absorb = extinction != null && extinction.AbsorberCount > 0;

            // Pass 1: which stars draw, and how.
            var source = new List<int>(n);
            var mags = new List<float>(n);
            var looks = new List<SpriteAppearance>(n);
            int dimmed = 0;
            for (int i = 0; i < n; i++)
            {
                if ((i & 4095) == 0) cancellation.ThrowIfCancellationRequested();
                VisibleStar s = list[i];
                double m = s.ApparentMagnitude;
                if (absorb)
                {
                    double t = extinction!.Transmission(s.Direction, s.DistanceLy);
                    if (t < 1)
                    {
                        dimmed++;
                        if (!(t > 0)) continue;
                        m -= 2.5 * Math.Log10(t);
                    }
                }
                SpriteAppearance look = map.Map(m);
                if (!look.Visible) continue;
                source.Add(i);
                mags.Add((float)m);
                looks.Add(look);
            }

            // Pass 2: the arrays.
            int count = source.Count;
            var positions = new float[count * SkyStarMesh.VerticesPerStar * SkyStarMesh.PositionComponents];
            var uv0 = new float[count * SkyStarMesh.VerticesPerStar * SkyStarMesh.Uv0Components];
            var colors = new byte[count * SkyStarMesh.VerticesPerStar * SkyStarMesh.ColorComponents];
            var indices = new int[count * SkyStarMesh.IndicesPerStar];
            var ids = new Vbid[count];
            var sourceIndices = source.ToArray();
            for (int k = 0; k < count; k++)
            {
                if ((k & 4095) == 0) cancellation.ThrowIfCancellationRequested();
                VisibleStar s = list[source[k]];
                Double3 c = SkyQuads.ToCubeUnit(s.Direction, rotation);
                var (r, g, b) = s.Color.ToLinear();
                SpriteAppearance look = looks[k];
                byte cr = SkyQuads.Byte(r), cg = SkyQuads.Byte(g), cb = SkyQuads.Byte(b);
                byte ca = Math.Max((byte)1, SkyQuads.Byte(look.Alpha)); // every packed star draws
                for (int v = 0; v < SkyStarMesh.VerticesPerStar; v++)
                {
                    int vi = k * SkyStarMesh.VerticesPerStar + v;
                    positions[3 * vi] = (float)c.X;
                    positions[3 * vi + 1] = (float)c.Y;
                    positions[3 * vi + 2] = (float)c.Z;
                    uv0[4 * vi] = SkyQuads.CornerX(v);
                    uv0[4 * vi + 1] = SkyQuads.CornerY(v);
                    uv0[4 * vi + 2] = look.SizePx;
                    uv0[4 * vi + 3] = mags[k];
                    colors[4 * vi] = cr;
                    colors[4 * vi + 1] = cg;
                    colors[4 * vi + 2] = cb;
                    colors[4 * vi + 3] = ca;
                }
                SkyQuads.WriteQuadIndices(indices, k);
                ids[k] = s.Id;
            }
            return new SkyStarMesh(stars.Origin, rotation, map, positions, uv0, colors, indices, ids, sourceIndices, dimmed);
        }

        /// <summary>Runs <see cref="Pack"/> on a thread-pool thread.</summary>
        public static Task<SkyStarMesh> PackAsync(VisibleStarList stars, SkyRotation rotation, SpriteMapping? mapping = null,
            SkySpriteSet? extinction = null, CancellationToken cancellation = default) =>
            Task.Factory.StartNew(() => Pack(stars, rotation, mapping, extinction, cancellation), cancellation,
                TaskCreationOptions.DenyChildAttach, TaskScheduler.Default);
    }

    /// <summary>Quad conventions shared by the star and sprite meshes.</summary>
    internal static class SkyQuads
    {
        // Corners (−1, −1), (+1, −1), (+1, +1), (−1, +1).
        public static float CornerX(int v) => v == 1 || v == 2 ? 1f : -1f;
        public static float CornerY(int v) => v >= 2 ? 1f : -1f;

        public static void WriteQuadIndices(int[] indices, int quad)
        {
            int i = quad * 6, b = quad * 4;
            indices[i] = b;
            indices[i + 1] = b + 1;
            indices[i + 2] = b + 2;
            indices[i + 3] = b;
            indices[i + 4] = b + 2;
            indices[i + 5] = b + 3;
        }

        /// <summary><c>SkyFrame.ToCube(R · g)</c>, normalised.</summary>
        public static Double3 ToCubeUnit(Double3 galactic, SkyRotation rotation)
        {
            Double3 c = SkyFrame.ToCube(rotation.Apply(galactic));
            double l = c.Length;
            return l > 0 ? c / l : c;
        }

        public static byte Byte(double unit) => (byte)Math.Round((unit > 0 ? (unit < 1 ? unit : 1) : 0) * 255);
    }
}
