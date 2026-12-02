// The galaxy image is display data, not seeded generation, and stays out of the golden check.
using System;
using ProceduralGalaxies.Core.Generation;

namespace ProceduralGalaxies.Core.Map
{
    /// <summary>
    /// The baked top-down image of the whole galaxy (the map's galaxy tier, research 19 §3.4), seen from galactic north
    /// (+Z) with +X to the right and +Y up. Immutable by contract: never write to <see cref="Rgba"/>.
    /// <para><b>Layout.</b> RGBA32, sRGB-encoded, every mip level concatenated from mip 0 (<see cref="Size"/>²) down to 1 × 1,
    /// the order <c>Texture2D.LoadRawTextureData</c> and <c>SetPixelData</c> expect. Within a level, row 0 is the bottom
    /// (galactic −Y) and rows run to +Y; columns run from −X to +X. So texture uv (0, 0) is the corner
    /// (−<see cref="HalfWidthLy"/>, −<see cref="HalfWidthLy"/>) and uv (1, 1) the corner (+HalfWidth, +HalfWidth): draw it on
    /// a quad of side 2 × HalfWidth centred on the galactic centre, in the plane. Alpha is 255 everywhere; outside the disc
    /// the image is black, so it is meant to be drawn additively (black adds nothing). Upload it as
    /// <c>new Texture2D(Size, Size, TextureFormat.RGBA32, mipChain: true, linear: false)</c> with
    /// <c>LoadRawTextureData(Rgba)</c>, <c>Apply(false, true)</c>, trilinear filtering and clamp wrapping; KSP renders in
    /// gamma space, so the bytes are shown as they are.</para>
    /// </summary>
    public sealed class GalaxyImageData
    {
        internal GalaxyImageData(ulong seed, int size, double halfWidthLy, byte[] rgba)
        {
            Seed = seed;
            Size = size;
            HalfWidthLy = halfWidthLy;
            Rgba = rgba;
            MipCount = Imaging.Dxt.MipCount(size, size);
        }

        /// <summary>The galaxy seed the image was baked from.</summary>
        public ulong Seed { get; }

        /// <summary>Texels across mip 0 (a power of two).</summary>
        public int Size { get; }

        /// <summary>Levels in the chain, down to 1 × 1.</summary>
        public int MipCount { get; }

        /// <summary>Half the side of the imaged square in light-years: the galaxy's <see cref="GalaxyParameters.MaxRadiusLy"/>.</summary>
        public double HalfWidthLy { get; }

        /// <summary>All levels, mip 0 first, 4 bytes per texel (R, G, B, A), sRGB-encoded.</summary>
        public byte[] Rgba { get; }

        /// <summary>Texels across level <paramref name="mip"/> (<c>max(1, Size &gt;&gt; mip)</c>).</summary>
        public int MipSize(int mip)
        {
            CheckMip(mip);
            return Math.Max(1, Size >> mip);
        }

        /// <summary>Byte offset of level <paramref name="mip"/> in <see cref="Rgba"/>.</summary>
        public int MipOffset(int mip)
        {
            CheckMip(mip);
            int offset = 0;
            for (int l = 0; l < mip; l++) offset += MipByteCount(l);
            return offset;
        }

        /// <summary>Bytes of level <paramref name="mip"/>: 4 × MipSize².</summary>
        public int MipByteCount(int mip)
        {
            int n = MipSize(mip);
            return 4 * n * n;
        }

        /// <summary>Side of one texel of level <paramref name="mip"/>, light-years.</summary>
        public double TexelSizeLy(int mip = 0) => 2 * HalfWidthLy / MipSize(mip);

        /// <summary>Galactocentric x and y (ly) of the centre of texel (<paramref name="column"/>, <paramref name="row"/>).</summary>
        public (double xLy, double yLy) TexelCentre(int column, int row, int mip = 0)
        {
            int n = MipSize(mip);
            if ((uint)column >= (uint)n) throw new ArgumentOutOfRangeException(nameof(column));
            if ((uint)row >= (uint)n) throw new ArgumentOutOfRangeException(nameof(row));
            double t = 2 * HalfWidthLy / n;
            return (-HalfWidthLy + (column + 0.5) * t, -HalfWidthLy + (row + 0.5) * t);
        }

        /// <summary>Byte offset in <see cref="Rgba"/> of texel (<paramref name="column"/>, <paramref name="row"/>) of a level.</summary>
        public int TexelOffset(int column, int row, int mip = 0)
        {
            int n = MipSize(mip);
            if ((uint)column >= (uint)n) throw new ArgumentOutOfRangeException(nameof(column));
            if ((uint)row >= (uint)n) throw new ArgumentOutOfRangeException(nameof(row));
            return MipOffset(mip) + 4 * (row * n + column);
        }

        /// <summary>The texel containing galactocentric (x, y) in a level, clamped to the image's edge.</summary>
        public (int column, int row) TexelAt(double xLy, double yLy, int mip = 0)
        {
            int n = MipSize(mip);
            double t = 2 * HalfWidthLy / n;
            int c = (int)Math.Floor((xLy + HalfWidthLy) / t), r = (int)Math.Floor((yLy + HalfWidthLy) / t);
            return (c < 0 ? 0 : c >= n ? n - 1 : c, r < 0 ? 0 : r >= n ? n - 1 : r);
        }

        private void CheckMip(int mip)
        {
            if ((uint)mip >= (uint)MipCount) throw new ArgumentOutOfRangeException(nameof(mip));
        }
    }
}
