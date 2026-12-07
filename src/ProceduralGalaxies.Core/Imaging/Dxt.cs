using System;

namespace ProceduralGalaxies.Core.Imaging
{
    /// <summary>
    /// BC1 (DXT1) and BC3 (DXT5) block compression with full mip chains, in the byte layout Unity's
    /// <c>Texture2D.LoadRawTextureData</c> expects (level 0 first; each level's 4 × 4 blocks row by row, row 0 at the
    /// bottom). Written for this project from the published block format. Pure and allocation-light, so it runs on worker
    /// threads; the main thread only uploads the result (research 16 §3).
    /// <para>Endpoints come from the block's bounding box, with the diagonal chosen by the sign of each channel's
    /// covariance with the brightest-ranged one (the usual fast real-time method). Quality is fine for planet maps.</para>
    /// </summary>
    public static class Dxt
    {
        /// <summary>Levels in a full chain down to 1 × 1, as Unity counts them.</summary>
        public static int MipCount(int width, int height)
        {
            int n = 1;
            for (int s = Math.Max(width, height); s > 1; s >>= 1) n++;
            return n;
        }

        /// <summary>Bytes of a full mip chain (BC1: 8 bytes per block, BC3: 16).</summary>
        public static int ChainSize(int width, int height, bool bc3)
        {
            int total = 0, levels = MipCount(width, height);
            for (int l = 0; l < levels; l++)
            {
                int w = Math.Max(1, width >> l), h = Math.Max(1, height >> l);
                total += ((w + 3) / 4) * ((h + 3) / 4) * (bc3 ? 16 : 8);
            }
            return total;
        }

        /// <summary>
        /// Compresses <paramref name="rgba"/> (width × height × 4 bytes, row 0 at the bottom) and every box-filtered mip
        /// level below it. Width and height must be multiples of 4.
        /// </summary>
        public static byte[] EncodeWithMips(byte[] rgba, int width, int height, bool bc3)
        {
            if (rgba == null) throw new ArgumentNullException(nameof(rgba));
            if (width % 4 != 0 || height % 4 != 0 || rgba.Length != width * height * 4)
                throw new ArgumentException("Width and height must be multiples of 4 and match the pixel array.");
            var dst = new byte[ChainSize(width, height, bc3)];
            int offset = 0, levels = MipCount(width, height);
            byte[] level = rgba;
            int w = width, h = height;
            for (int l = 0; l < levels; l++)
            {
                offset = EncodeLevel(level, w, h, bc3, dst, offset);
                if (l < levels - 1)
                {
                    // The smaller levels are scratch (Buffers): every texel of each is written by HalfSizeInto.
                    int nw = Math.Max(1, w / 2), nh = Math.Max(1, h / 2);
                    byte[] next = HalfSizeInto(level, w, h, Buffers.Bytes(nw * nh * 4), nw, nh);
                    if (level != rgba) Buffers.Return(level);
                    level = next;
                    w = nw;
                    h = nh;
                }
            }
            if (level != rgba) Buffers.Return(level);
            return dst;
        }

        /// <summary>
        /// Compresses <paramref name="rgba"/> as one level, no mips (the ground map's tiles: each is copied into its place in a
        /// larger texture, so its blocks must stand alone). Width and height must be multiples of 4.
        /// </summary>
        public static byte[] EncodeLevel0(byte[] rgba, int width, int height, bool bc3)
        {
            var dst = new byte[Level0Size(width, height, bc3)];
            EncodeLevel0(rgba, width, height, bc3, dst);
            return dst;
        }

        /// <summary>Bytes of one level of BC1 (8 per 4 × 4 block) or BC3 (16).</summary>
        public static int Level0Size(int width, int height, bool bc3) => ((width + 3) / 4) * ((height + 3) / 4) * (bc3 ? 16 : 8);

        /// <summary><see cref="EncodeLevel0(byte[], int, int, bool)"/> into <paramref name="dst"/> (at least <see cref="Level0Size"/> bytes), so workers can reuse it.</summary>
        public static void EncodeLevel0(byte[] rgba, int width, int height, bool bc3, byte[] dst)
        {
            if (rgba == null) throw new ArgumentNullException(nameof(rgba));
            if (dst == null) throw new ArgumentNullException(nameof(dst));
            if (width % 4 != 0 || height % 4 != 0 || rgba.Length < width * height * 4 || dst.Length < Level0Size(width, height, bc3))
                throw new ArgumentException("Width and height must be multiples of 4 and the arrays large enough.");
            EncodeLevel(rgba, width, height, bc3, dst, 0);
        }

        private static int EncodeLevel(byte[] img, int w, int h, bool bc3, byte[] dst, int offset)
        {
            var block = new byte[64];
            int bw = (w + 3) / 4, bh = (h + 3) / 4;
            for (int by = 0; by < bh; by++)
                for (int bx = 0; bx < bw; bx++)
                {
                    // Gather the 4 × 4 block; levels smaller than 4 repeat their edge pixels.
                    for (int y = 0; y < 4; y++)
                        for (int x = 0; x < 4; x++)
                        {
                            int sx = Math.Min(bx * 4 + x, w - 1), sy = Math.Min(by * 4 + y, h - 1);
                            int s = (sy * w + sx) * 4, d = (y * 4 + x) * 4;
                            block[d] = img[s];
                            block[d + 1] = img[s + 1];
                            block[d + 2] = img[s + 2];
                            block[d + 3] = img[s + 3];
                        }
                    if (bc3)
                    {
                        EncodeAlpha(block, dst, offset);
                        offset += 8;
                    }
                    EncodeColor(block, dst, offset);
                    offset += 8;
                }
            return offset;
        }

        /// <summary>Half-size box filter (2 × 2 average); a dimension of 1 stays 1.</summary>
        public static byte[] HalfSize(byte[] img, int w, int h, out int nw, out int nh)
        {
            nw = Math.Max(1, w / 2);
            nh = Math.Max(1, h / 2);
            return HalfSizeInto(img, w, h, new byte[nw * nh * 4], nw, nh);
        }

        /// <summary><see cref="HalfSize"/> into <paramref name="dst"/> (nw × nh × 4 bytes, every one written).</summary>
        private static byte[] HalfSizeInto(byte[] img, int w, int h, byte[] dst, int nw, int nh)
        {
            for (int y = 0; y < nh; y++)
                for (int x = 0; x < nw; x++)
                {
                    int x0 = Math.Min(2 * x, w - 1), x1 = Math.Min(2 * x + 1, w - 1);
                    int y0 = Math.Min(2 * y, h - 1), y1 = Math.Min(2 * y + 1, h - 1);
                    for (int c = 0; c < 4; c++)
                    {
                        int sum = img[(y0 * w + x0) * 4 + c] + img[(y0 * w + x1) * 4 + c] + img[(y1 * w + x0) * 4 + c] + img[(y1 * w + x1) * 4 + c];
                        dst[(y * nw + x) * 4 + c] = (byte)((sum + 2) >> 2);
                    }
                }
            return dst;
        }

        private static void EncodeColor(byte[] b, byte[] dst, int o)
        {
            int minR = 255, minG = 255, minB = 255, maxR = 0, maxG = 0, maxB = 0;
            int sumR = 0, sumG = 0, sumB = 0;
            for (int i = 0; i < 16; i++)
            {
                int r = b[i * 4], g = b[i * 4 + 1], bl = b[i * 4 + 2];
                if (r < minR) minR = r;
                if (r > maxR) maxR = r;
                if (g < minG) minG = g;
                if (g > maxG) maxG = g;
                if (bl < minB) minB = bl;
                if (bl > maxB) maxB = bl;
                sumR += r;
                sumG += g;
                sumB += bl;
            }
            // Choose the bounding-box diagonal: a channel that falls while the widest-ranged one rises is flipped.
            int mr = sumR / 16, mg = sumG / 16, mb = sumB / 16;
            int covRG = 0, covRB = 0, covGB = 0;
            for (int i = 0; i < 16; i++)
            {
                int dr = b[i * 4] - mr, dg = b[i * 4 + 1] - mg, db = b[i * 4 + 2] - mb;
                covRG += dr * dg;
                covRB += dr * db;
                covGB += dg * db;
            }
            int rangeR = maxR - minR, rangeG = maxG - minG, rangeB = maxB - minB;
            bool flipR = false, flipG = false, flipB = false;
            if (rangeG >= rangeR && rangeG >= rangeB) { flipR = covRG < 0; flipB = covGB < 0; }
            else if (rangeR >= rangeB) { flipG = covRG < 0; flipB = covRB < 0; }
            else { flipR = covRB < 0; flipG = covGB < 0; }
            int hiR = flipR ? minR : maxR, loR = flipR ? maxR : minR;
            int hiG = flipG ? minG : maxG, loG = flipG ? maxG : minG;
            int hiB = flipB ? minB : maxB, loB = flipB ? maxB : minB;

            int c0 = To565(hiR, hiG, hiB), c1 = To565(loR, loG, loB);
            if (c0 < c1)
            {
                int t = c0;
                c0 = c1;
                c1 = t;
            }
            uint indices = 0;
            if (c0 != c1)
            {
                From565(c0, out int r0, out int g0, out int b0);
                From565(c1, out int r1, out int g1, out int b1);
                int dr = r0 - r1, dg = g0 - g1, dbb = b0 - b1;
                int len = dr * dr + dg * dg + dbb * dbb;
                for (int i = 15; i >= 0; i--)
                {
                    int t = (b[i * 4] - r1) * dr + (b[i * 4 + 1] - g1) * dg + (b[i * 4 + 2] - b1) * dbb;
                    // Position along c1 → c0 in sixths: palette order is c0, c1, 2/3 c0 + 1/3 c1, 1/3 c0 + 2/3 c1.
                    int sixths = len > 0 ? (int)(6L * t / len) : 0; // cut-offs at 1/6, 1/2 and 5/6 of the way to c0
                    uint idx = sixths >= 5 ? 0u : sixths >= 3 ? 2u : sixths >= 1 ? 3u : 1u;
                    indices = (indices << 2) | idx;
                }
            }
            dst[o] = (byte)c0;
            dst[o + 1] = (byte)(c0 >> 8);
            dst[o + 2] = (byte)c1;
            dst[o + 3] = (byte)(c1 >> 8);
            dst[o + 4] = (byte)indices;
            dst[o + 5] = (byte)(indices >> 8);
            dst[o + 6] = (byte)(indices >> 16);
            dst[o + 7] = (byte)(indices >> 24);
        }

        private static void EncodeAlpha(byte[] b, byte[] dst, int o)
        {
            int min = 255, max = 0;
            for (int i = 0; i < 16; i++)
            {
                int a = b[i * 4 + 3];
                if (a < min) min = a;
                if (a > max) max = a;
            }
            dst[o] = (byte)max;
            dst[o + 1] = (byte)min;
            ulong bits = 0;
            if (max > min)
                for (int i = 15; i >= 0; i--)
                {
                    int q = ((b[i * 4 + 3] - min) * 7 + ((max - min) >> 1)) / (max - min); // 0 = min … 7 = max
                    ulong idx = q == 7 ? 0UL : q == 0 ? 1UL : (ulong)(8 - q);
                    bits = (bits << 3) | idx;
                }
            for (int k = 0; k < 6; k++) dst[o + 2 + k] = (byte)(bits >> (8 * k));
        }

        private static int To565(int r, int g, int b) => ((r * 31 + 127) / 255 << 11) | ((g * 63 + 127) / 255 << 5) | ((b * 31 + 127) / 255);

        private static void From565(int c, out int r, out int g, out int b)
        {
            int r5 = (c >> 11) & 31, g6 = (c >> 5) & 63, b5 = c & 31;
            r = (r5 << 3) | (r5 >> 2);
            g = (g6 << 2) | (g6 >> 4);
            b = (b5 << 3) | (b5 >> 2);
        }

        /// <summary>Decodes level 0 of a BC1/BC3 chain back to RGBA (tests and previews).</summary>
        public static byte[] DecodeLevel0(byte[] data, int width, int height, bool bc3)
        {
            var img = new byte[width * height * 4];
            int o = 0, bw = (width + 3) / 4, bh = (height + 3) / 4;
            var pr = new int[4];
            var pg = new int[4];
            var pb = new int[4];
            var alpha = new int[8];
            for (int by = 0; by < bh; by++)
                for (int bx = 0; bx < bw; bx++)
                {
                    ulong abits = 0;
                    if (bc3)
                    {
                        int a0 = data[o], a1 = data[o + 1];
                        alpha[0] = a0;
                        alpha[1] = a1;
                        for (int k = 2; k < 8; k++)
                            alpha[k] = a0 > a1 ? ((8 - k) * a0 + (k - 1) * a1) / 7 : (k < 6 ? ((6 - k) * a0 + (k - 1) * a1) / 5 : (k == 6 ? 0 : 255));
                        for (int k = 0; k < 6; k++) abits |= (ulong)data[o + 2 + k] << (8 * k);
                        o += 8;
                    }
                    int c0 = data[o] | (data[o + 1] << 8), c1 = data[o + 2] | (data[o + 3] << 8);
                    uint idx = (uint)(data[o + 4] | (data[o + 5] << 8) | (data[o + 6] << 16) | (data[o + 7] << 24));
                    o += 8;
                    From565(c0, out pr[0], out pg[0], out pb[0]);
                    From565(c1, out pr[1], out pg[1], out pb[1]);
                    if (c0 > c1 || bc3)
                    {
                        pr[2] = (2 * pr[0] + pr[1]) / 3; pg[2] = (2 * pg[0] + pg[1]) / 3; pb[2] = (2 * pb[0] + pb[1]) / 3;
                        pr[3] = (pr[0] + 2 * pr[1]) / 3; pg[3] = (pg[0] + 2 * pg[1]) / 3; pb[3] = (pb[0] + 2 * pb[1]) / 3;
                    }
                    else
                    {
                        pr[2] = (pr[0] + pr[1]) / 2; pg[2] = (pg[0] + pg[1]) / 2; pb[2] = (pb[0] + pb[1]) / 2;
                        pr[3] = pg[3] = pb[3] = 0;
                    }
                    for (int i = 0; i < 16; i++)
                    {
                        int x = bx * 4 + (i & 3), y = by * 4 + (i >> 2);
                        if (x >= width || y >= height) continue;
                        int p = (int)((idx >> (2 * i)) & 3), d = (y * width + x) * 4;
                        img[d] = (byte)pr[p];
                        img[d + 1] = (byte)pg[p];
                        img[d + 2] = (byte)pb[p];
                        img[d + 3] = bc3 ? (byte)alpha[(int)((abits >> (3 * i)) & 7)] : (byte)255;
                    }
                }
            return img;
        }
    }
}
