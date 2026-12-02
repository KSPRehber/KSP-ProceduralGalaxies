// Map sprites are display code, not seeded generation, and nothing here is golden. DetMath keeps the bytes the same on
// every runtime.
using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.DeepSky;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.MapData;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Sky;

namespace ProceduralGalaxies.Core.Map
{
    /// <summary>
    /// A soft world-space billboard on the galaxy map: a cloud cell, a nebula or a cluster (research 19 §3.4, §3.6).
    /// <para>Additive sprites add <c>colour × intensity × SkySpriteProfile.Shape(r) / MeanShape</c> (intensity is the mean
    /// over the disc, as on the sky). Absorbing sprites (dark nebulae) let <c>1 − intensity × Shape(r)</c> of the light
    /// behind them through, so for them <see cref="Intensity"/> is the peak opacity, 0–1, and <see cref="Color"/> the dust
    /// colour.</para>
    /// </summary>
    public readonly struct MapSprite
    {
        public MapSprite(GalaxyPosition position, double radiusLy, SrgbColor color, double intensity, bool absorbing)
        {
            if (!(radiusLy >= 0) || double.IsInfinity(radiusLy)) throw new ArgumentOutOfRangeException(nameof(radiusLy));
            if (!(intensity >= 0) || double.IsInfinity(intensity)) throw new ArgumentOutOfRangeException(nameof(intensity));
            Position = position;
            RadiusLy = radiusLy;
            Color = color;
            Intensity = intensity;
            Absorbing = absorbing;
        }

        /// <summary>Centre.</summary>
        public GalaxyPosition Position { get; }

        /// <summary>Radius of the drawn disc, light-years (the profile reaches 0 there).</summary>
        public double RadiusLy { get; }

        /// <summary>sRGB colour, largest channel 1 for light; the dust colour for absorbing sprites.</summary>
        public SrgbColor Color { get; }

        /// <summary>Additive: mean light over the disc (see <see cref="MapSprites"/> for the scale). Absorbing: peak opacity.</summary>
        public double Intensity { get; }

        /// <summary>True for dark nebulae: drawn multiplicatively, after the light behind them.</summary>
        public bool Absorbing { get; }

        /// <summary>False when the sprite would draw nothing (zero radius or intensity).</summary>
        public bool Draws => RadiusLy > 0 && Intensity > 0;
    }

    /// <summary>
    /// Map sprites packed as billboard quads around a floating origin. Built by <see cref="Pack"/> on a worker; the main
    /// thread only uploads the arrays. Immutable by contract: never write to the arrays.
    /// <para><b>Vertex layout.</b> Sprite <c>k</c> (input order) owns vertices <c>4k … 4k+3</c>. One tightly packed array per
    /// Unity vertex stream:</para>
    /// <list type="table">
    /// <item><term><see cref="Positions"/></term><description>3 floats per vertex: the sprite's centre in light-years
    /// relative to the minimum corner of <see cref="Origin"/>, the same at all four corners. The mesh's transform is
    /// <c>(float)camera.DeltaTo(corner of Origin)</c>. <c>Mesh.SetVertices</c> (Vector3).</description></item>
    /// <item><term><see cref="Uv0"/></term><description>4 floats per vertex: corner x and y (−1 or +1, in the order
    /// (−1, −1), (+1, −1), (+1, +1), (−1, +1)), the radius in light-years, and the intensity (mean light for additive
    /// sprites, peak opacity for absorbing ones). <c>Mesh.SetUVs(0, …)</c> (Vector4).</description></item>
    /// <item><term><see cref="Colors"/></term><description>4 bytes per vertex: linear R, G, B (the sRGB colour decoded,
    /// 0–255) and 255. <c>Mesh.SetColors</c> (Color32).</description></item>
    /// <item><term><see cref="AdditiveIndices"/>, <see cref="AbsorbingIndices"/></term><description>6 ints per sprite,
    /// triangles (4k, 4k+1, 4k+2) and (4k, 4k+2, 4k+3), in input order: one submesh per blend. Sprites that draw nothing
    /// (<see cref="MapSprite.Draws"/> false, such as empty cloud cells) are in neither, though they keep their vertices
    /// so sprite k is always vertices 4k … 4k+3. Use <c>Mesh.indexFormat = UInt32</c> above 16 384 sprites.</description></item>
    /// </list>
    /// <para><b>Shader.</b> A camera-facing quad in world space: <c>centre + radius × (corner.x × camRight + corner.y ×
    /// camUp)</c>. With <c>r = |corner|</c>, additive output <c>colour × intensity × 3 (1 − r²)²</c> (Blend One One);
    /// absorbing output <c>1 − intensity × (1 − r²)²</c> in every channel, as the sky's dark nebulae (Blend Zero SrcColor;
    /// the colour is there for a shader that tints the dust), drawn after the light behind them. Values are linear;
    /// ZWrite Off, Cull Off. <see cref="SkySpriteProfile"/> holds the profile.</para>
    /// </summary>
    public sealed class MapSpriteMesh
    {
        public const int VerticesPerSprite = 4;
        public const int IndicesPerSprite = 6;
        public const int PositionComponents = 3;
        public const int Uv0Components = 4;
        public const int ColorComponents = 4;

        /// <summary>Bytes per vertex across the three streams: 3 + 4 floats and 4 bytes.</summary>
        public const int BytesPerVertex = 4 * PositionComponents + 4 * Uv0Components + ColorComponents;

        private MapSpriteMesh(SectorCoord origin, int count, float[] positions, float[] uv0, byte[] colors, int[] additive, int[] absorbing)
        {
            Origin = origin;
            SpriteCount = count;
            Positions = positions;
            Uv0 = uv0;
            Colors = colors;
            AdditiveIndices = additive;
            AbsorbingIndices = absorbing;
        }

        /// <summary>The sector whose minimum corner the positions are relative to.</summary>
        public SectorCoord Origin { get; }

        public int SpriteCount { get; }
        public int VertexCount => VerticesPerSprite * SpriteCount;

        /// <summary>Per vertex: centre relative to <see cref="Origin"/>'s corner, ly.</summary>
        public float[] Positions { get; }

        /// <summary>Per vertex: corner x, corner y, radius (ly), intensity.</summary>
        public float[] Uv0 { get; }

        /// <summary>Per vertex: linear R, G, B and 255 (Color32).</summary>
        public byte[] Colors { get; }

        /// <summary>Submesh of the additive sprites that draw.</summary>
        public int[] AdditiveIndices { get; }

        /// <summary>Submesh of the absorbing sprites that draw.</summary>
        public int[] AbsorbingIndices { get; }

        public long VertexBytes => (long)VertexCount * BytesPerVertex;
        public long IndexBytes => (long)(AdditiveIndices.Length + AbsorbingIndices.Length) * sizeof(int);

        /// <summary>Packs <paramref name="sprites"/> relative to <paramref name="origin"/>'s minimum corner. Pure and thread-safe.</summary>
        public static MapSpriteMesh Pack(IReadOnlyList<MapSprite> sprites, SectorCoord origin, GalaxyParameters parameters)
        {
            if (sprites == null) throw new ArgumentNullException(nameof(sprites));
            if (parameters == null) throw new ArgumentNullException(nameof(parameters));
            int n = sprites.Count, nAdd = 0, nAbs = 0;
            for (int k = 0; k < n; k++)
            {
                MapSprite s = sprites[k];
                if (!s.Draws) continue;
                if (s.Absorbing) nAbs++;
                else nAdd++;
            }
            var positions = new float[n * VerticesPerSprite * PositionComponents];
            var uv0 = new float[n * VerticesPerSprite * Uv0Components];
            var colors = new byte[n * VerticesPerSprite * ColorComponents];
            var additive = new int[nAdd * IndicesPerSprite];
            var absorbing = new int[nAbs * IndicesPerSprite];
            var corner = new GalaxyPosition(origin, 0, 0, 0);
            int ia = 0, ib = 0;
            for (int k = 0; k < n; k++)
            {
                MapSprite s = sprites[k];
                var (dx, dy, dz) = corner.DeltaTo(s.Position, parameters);
                float x = (float)dx, y = (float)dy, z = (float)dz;
                float radius = (float)s.RadiusLy, value = (float)s.Intensity;
                // Decoded from the float colour, as the sky's sprites are (SkySprite.LinearR …), so the bytes match.
                byte r = SkyQuads.Byte(SrgbBytes.Decode(s.Color.R)), g = SkyQuads.Byte(SrgbBytes.Decode(s.Color.G)),
                    b = SkyQuads.Byte(SrgbBytes.Decode(s.Color.B));
                for (int v = 0; v < VerticesPerSprite; v++)
                {
                    int vi = k * VerticesPerSprite + v;
                    positions[3 * vi] = x;
                    positions[3 * vi + 1] = y;
                    positions[3 * vi + 2] = z;
                    uv0[4 * vi] = SkyQuads.CornerX(v);
                    uv0[4 * vi + 1] = SkyQuads.CornerY(v);
                    uv0[4 * vi + 2] = radius;
                    uv0[4 * vi + 3] = value;
                    colors[4 * vi] = r;
                    colors[4 * vi + 1] = g;
                    colors[4 * vi + 2] = b;
                    colors[4 * vi + 3] = 255;
                }
                if (!s.Draws) continue;
                int[] target = s.Absorbing ? absorbing : additive;
                int i = s.Absorbing ? ib++ : ia++;
                int bv = k * VerticesPerSprite, o = i * IndicesPerSprite;
                target[o] = bv;
                target[o + 1] = bv + 1;
                target[o + 2] = bv + 2;
                target[o + 3] = bv;
                target[o + 4] = bv + 2;
                target[o + 5] = bv + 3;
            }
            return new MapSpriteMesh(origin, n, positions, uv0, colors, additive, absorbing);
        }
    }

    /// <summary>
    /// Map sprites from Core's map data (research 19 §3.4, §3.6). Pure and thread-safe.
    /// <para><b>Intensity scale.</b> Additive intensities come from surface brightness, light per area seen face-on, in
    /// L☉ per square light-year, through one curve (<see cref="IntensityFromSurfaceBrightness"/>): an asinh stretch that is
    /// linear for faint sprites (so stacked sprites add up) and logarithmic for bright ones, rolled off by a tanh so it
    /// never exceeds <see cref="MaxIntensity"/>. Each source has its own reference brightness, which maps to about 0.87:
    /// <see cref="CloudReferenceSurfaceBrightness"/> for cloud cells and <see cref="DeepSkyReferenceSurfaceBrightness"/> for
    /// nebulae and clusters. The plugin sets one gain per pass.</para>
    /// </summary>
    public static class MapSprites
    {
        /// <summary>
        /// Cloud cells: 2 L☉/ly², about an 8-sector (512 ly) cell in the plane at home (26 880 ly). A 2-sector cell there is
        /// about 0.6 (intensity 0.4), a cell 1 500 ly above the plane about 0.4, an 8-sector cell at the centre about 38
        /// (intensity 1.45). Surface brightness grows with a cell's depth, so thin cells are fainter and a column's
        /// cells add up to about the same light.
        /// </summary>
        public const double CloudReferenceSurfaceBrightness = 2.0;

        /// <summary>Nebulae and clusters: 10 L☉/ly², about a typical emission nebula, open or globular cluster.</summary>
        public const double DeepSkyReferenceSurfaceBrightness = 10.0;

        /// <summary>Upper limit of additive intensities.</summary>
        public const double MaxIntensity = 1.5;

        /// <summary>Linear up to about this many reference brightnesses, logarithmic above.</summary>
        public const double LinearRange = 0.5;

        /// <summary>A cloud cell's radius as a fraction of the cell's edge (0.75: neighbouring sprites overlap a little).</summary>
        public const double CloudRadiusFactor = 0.75;

        /// <summary>
        /// The intensity curve: <c>u = asinh(x / LinearRange) / asinh(1 / LinearRange)</c> with x = brightness / reference
        /// (u = 1 at the reference), then <c>MaxIntensity × tanh(u / MaxIntensity)</c>. 0 at 0, increasing, about 0.87 at the
        /// reference, below <see cref="MaxIntensity"/> always.
        /// </summary>
        public static double IntensityFromSurfaceBrightness(double surfaceBrightness, double referenceSurfaceBrightness)
        {
            if (!(referenceSurfaceBrightness > 0)) throw new ArgumentOutOfRangeException(nameof(referenceSurfaceBrightness));
            if (!(surfaceBrightness > 0)) return 0;
            double x = surfaceBrightness / referenceSurfaceBrightness;
            if (double.IsInfinity(x)) return MaxIntensity;
            double u = Asinh(x / LinearRange) / Asinh(1 / LinearRange);
            return MaxIntensity * Tanh(u / MaxIntensity);
        }

        /// <summary>
        /// A cloud cell's billboard: centred on the cell, radius <see cref="CloudRadiusFactor"/> × the cell's edge, the
        /// cell's population colour, and the intensity of its surface brightness (integrated luminosity over the cell's
        /// face, <see cref="CloudReferenceSurfaceBrightness"/>); 0 for empty cells.
        /// </summary>
        public static MapSprite FromCloud(CloudCellInfo cell, CloudGrid grid)
        {
            if (cell == null) throw new ArgumentNullException(nameof(cell));
            if (grid == null) throw new ArgumentNullException(nameof(grid));
            double size = grid.CellSizeLy;
            double sb = cell.IsEmpty ? 0 : cell.IntegratedLuminositySolar / (size * size);
            return new MapSprite(grid.CentreOf(cell.Cell), size * CloudRadiusFactor, cell.Color,
                IntensityFromSurfaceBrightness(sb, CloudReferenceSurfaceBrightness), false);
        }

        /// <summary>
        /// A nebula or cluster: its centre, radius and colour as the sky draws it (<see cref="DeepSkyObject.Color"/>). Dark
        /// nebulae absorb, with their opacity as the intensity. Every other kind adds light with the intensity of its surface
        /// brightness, <c>LuminositySolar / (π R²)</c> against <see cref="DeepSkyReferenceSurfaceBrightness"/>.
        /// </summary>
        public static MapSprite FromDeepSky(DeepSkyObject o)
        {
            if (o == null) throw new ArgumentNullException(nameof(o));
            double radius = o.RadiusLy > 0 ? o.RadiusLy : 0;
            if (o.Kind == DeepSkyKind.DarkNebula)
                return new MapSprite(o.Position, radius, o.Color, DetMath.Clamp(o.Opacity, 0, 1), true);
            double sb = radius > 0 && o.LuminositySolar > 0 ? o.LuminositySolar / (DetMath.Pi * radius * radius) : 0;
            return new MapSprite(o.Position, radius, o.Color, IntensityFromSurfaceBrightness(sb, DeepSkyReferenceSurfaceBrightness), false);
        }

        /// <summary>
        /// A globular cluster from <see cref="DeepSkyGenerator.GlobularClusters"/> (they are <see cref="DeepSkyObject"/>s):
        /// the same sprite as <see cref="FromDeepSky"/>. Throws for any other kind, so a mixed-up list is caught.
        /// </summary>
        public static MapSprite FromGlobular(DeepSkyObject cluster)
        {
            if (cluster == null) throw new ArgumentNullException(nameof(cluster));
            if (cluster.Kind != DeepSkyKind.GlobularCluster) throw new ArgumentException("Not a globular cluster.", nameof(cluster));
            return FromDeepSky(cluster);
        }

        private static double Asinh(double x) => DetMath.Log(x + DetMath.Sqrt(x * x + 1));

        private static double Tanh(double x)
        {
            double e = DetMath.Exp(-2 * x);
            return (1 - e) / (1 + e);
        }
    }
}
