using System;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Imaging;
using ProceduralGalaxies.Core.Noise;

namespace ProceduralGalaxies.Core.Surface
{
    /// <summary>The ground's large-scale texture at level 0 (rows bottom to top), or DXT-compressed with mips.</summary>
    public sealed class GroundMacroData
    {
        public GroundMacroData(int size, byte[] albedoHeight, byte[] normal)
        {
            Size = size;
            AlbedoHeight = albedoHeight;
            Normal = normal;
        }

        public int Size { get; }
        /// <summary>RGBA: RGB a near-neutral mottle (mean <see cref="GroundTextures.Neutral"/> per channel), A its height 0–1.</summary>
        public byte[] AlbedoHeight { get; }
        /// <summary>The normal of the height, packed as DXT5nm expects it (as <see cref="GroundImage.Normal"/>).</summary>
        public byte[] Normal { get; }
    }

    /// <summary>
    /// The ground's large-scale variation (owner review 2026-12-05, a rover video zooming out: the ground "does not just
    /// get more detailed, it completely changes the surface texture ... and poses a lack of size understanding"). The
    /// shader used to repeat each family's ~2 m texture at doublings picked by camera distance, so the same pockmarks
    /// came back 2, 4 … 512 times larger as the camera pulled away. It now keeps every layer at a fixed size in the world:
    /// the family textures at their own scale (they fade into their mean in the mips, so farther away the ground loses
    /// detail and nothing else), and this texture for variation at tens to hundreds of metres, laid three times
    /// (<see cref="GroundLook.MacroTileM"/>, <see cref="GroundLook.MacroMidTileM"/>, <see cref="GroundLook.MacroFarTileM"/>),
    /// each on its own projection axes so their patterns never line up.
    /// <para>One texture for every body: soft mottling (fractal noise) with darker and lighter patches of ground, a
    /// slight warm/cool tint, mean <see cref="GroundTextures.Neutral"/> so the planet keeps its colour; height in alpha and
    /// a normal map from it, gentle undulations of a few degrees. Tileable (<see cref="TileNoise"/> lattices wrap) and
    /// deterministic like <see cref="GroundTextures"/>. Cosmetic: versioned here for the plugin's disk cache.</para>
    /// </summary>
    public static class GroundMacro
    {
        /// <summary>Bump when the texture changes (the plugin caches it on disk by version).</summary>
        /// <remarks>2: softer patch edges (they read as camouflage from a few hundred metres up, owner 2026-12-05).</remarks>
        public const int Version = 2;

        /// <summary>Texture size the game uses: the near layer's tile is a few hundred metres, so a texel is under a metre.</summary>
        public const int DefaultSize = 512;

        private const ulong Seed = 0x4D4143524FUL; // "MACRO"

        /// <summary>Relief in tile units: about 1 m of undulation on a 250 m tile.</summary>
        private const double Relief = 0.004;

        /// <summary>Level 0, <paramref name="size"/> texels square (a power of two, 16–4096).</summary>
        public static GroundMacroData Render(int size = DefaultSize)
        {
            if (size < 16 || size > 4096 || (size & (size - 1)) != 0)
                throw new ArgumentOutOfRangeException(nameof(size), "Size must be a power of two from 16 to 4096.");
            var noise = new TileNoise(Seed);
            int n = size, count = n * n;
            var h = new double[count];
            var r = new double[count];
            var g = new double[count];
            var b = new double[count];
            Parallel.For(0, n, j =>
            {
                double v = (j + 0.5) / n;
                for (int i = 0; i < n; i++)
                {
                    double u = (i + 0.5) / n;
                    int p = j * n + i;
                    // Broad mottle: features a quarter of the tile down to a few texels.
                    double mottle = noise.Fbm(u, v, 4, 7, 0.62, 1);
                    // Patches: a second field, softly thresholded, for distinct darker and lighter stretches of ground.
                    double patch = GroundTextures.Smooth(-0.08, 0.14, noise.Fbm(u, v, 6, 5, 0.55, 2)) * 2 - 1;
                    double tint = noise.Fbm(u, v, 3, 3, 0.5, 3);
                    double lum = 1 + 0.45 * mottle + 0.25 * patch;
                    if (lum < 0.2) lum = 0.2;
                    r[p] = lum * (1 + 0.06 * tint);
                    g[p] = lum;
                    b[p] = lum * (1 - 0.06 * tint);
                    // Undulations: the broad mottle plus a finer octave set, so darker hollows and lighter rises agree.
                    h[p] = Relief * (0.75 * mottle + 0.25 * noise.Fbm(u, v, 16, 3, 0.5, 4));
                }
            });
            double kr = GroundTextures.Neutral / GroundTextures.Mean(r, n);
            double kg = GroundTextures.Neutral / GroundTextures.Mean(g, n);
            double kb = GroundTextures.Neutral / GroundTextures.Mean(b, n);
            double lo = double.MaxValue, hi = double.MinValue;
            foreach (double x in h)
            {
                if (x < lo) lo = x;
                if (x > hi) hi = x;
            }
            if (hi <= lo) hi = lo + 1e-12;

            var rgba = new byte[count * 4];
            var nrm = new byte[count * 4];
            double slope = n; // tile-unit heights per texel → true slope
            Parallel.For(0, n, j =>
            {
                int jn = j + 1 == n ? 0 : j + 1, js = j == 0 ? n - 1 : j - 1;
                for (int i = 0; i < n; i++)
                {
                    int p = j * n + i;
                    rgba[p * 4] = GroundTextures.Byte(r[p] * kr);
                    rgba[p * 4 + 1] = GroundTextures.Byte(g[p] * kg);
                    rgba[p * 4 + 2] = GroundTextures.Byte(b[p] * kb);
                    rgba[p * 4 + 3] = GroundTextures.Byte((h[p] - lo) / (hi - lo));
                    int ie = i + 1 == n ? 0 : i + 1, iw = i == 0 ? n - 1 : i - 1;
                    double dx = (h[j * n + ie] - h[j * n + iw]) * 0.5 * slope;
                    double dy = (h[jn * n + i] - h[js * n + i]) * 0.5 * slope;
                    double len = Math.Sqrt(dx * dx + dy * dy + 1);
                    byte y = GroundTextures.Byte(-dy / len * 0.5 + 0.5);
                    nrm[p * 4] = 255;
                    nrm[p * 4 + 1] = y;
                    nrm[p * 4 + 2] = y;
                    nrm[p * 4 + 3] = GroundTextures.Byte(-dx / len * 0.5 + 0.5);
                }
            });
            return new GroundMacroData(n, rgba, nrm);
        }

        /// <summary>DXT5 albedo-height and DXT5nm normal chains of <see cref="Render"/>, ready for <c>LoadRawTextureData</c>.</summary>
        public static GroundMacroData Build(int size = DefaultSize)
        {
            GroundMacroData image = Render(size);
            byte[] albedo = null!, normal = null!;
            Parallel.Invoke(
                () => albedo = Dxt.EncodeWithMips(image.AlbedoHeight, size, size, true),
                () => normal = Dxt.EncodeWithMips(image.Normal, size, size, true));
            return new GroundMacroData(size, albedo, normal);
        }
    }
}
