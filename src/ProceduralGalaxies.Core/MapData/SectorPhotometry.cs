using System;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Model;

namespace ProceduralGalaxies.Core.MapData
{
    /// <summary>
    /// The emitting stars of one sector, as the sky and the galaxy map draw them: every generated star except black holes
    /// (kept apart, see <see cref="DarkCount"/>),
    /// sorted brightest first (lowest absolute V magnitude; the order among equal magnitudes is fixed for a given runtime).
    /// Per star: its index in the sector (the last part of its VBID), its position inside the sector in milli-light-years
    /// from the sector's minimum corner (the generator's exact integers), its absolute V magnitude and its sRGB colour packed
    /// as 0xRRGGBB. About <see cref="BytesPerStar"/> bytes per star.
    /// <para>
    /// Immutable and thread-safe. Build one on any worker with <see cref="Build(SectorGenerator, SectorCoord, StarEstimateMode)"/>,
    /// or get a cached one from <see cref="VisibleStarQuery.GetSector"/> / <see cref="VisibleStarQuery.GetSectors"/>, which
    /// build missing sectors in parallel and reuse their buffers. Display data: magnitudes and colours use <c>Math.*</c>.
    /// </para>
    /// </summary>
    public sealed class SectorPhotometry
    {
        /// <summary>Bytes per star of the arrays: index, x, y, z, magnitude, colour.</summary>
        public const int BytesPerStar = 24;

        // Array headers, the object and the cache's bookkeeping, roughly.
        private const int OverheadBytes = 256;

        // Internal so VisibleStarQuery's hot loop reads them without a call per field. Never written after construction.
        internal readonly int[] Index;
        internal readonly int[] X;
        internal readonly int[] Y;
        internal readonly int[] Z;
        internal readonly float[] AbsMag;
        internal readonly uint[] Rgb;
        // Black holes (no light, left out of the arrays above): their star index and position, in generation order.
        internal readonly int[] DarkIndex;
        internal readonly int[] DarkX;
        internal readonly int[] DarkY;
        internal readonly int[] DarkZ;

        private static readonly int[] NoDark = new int[0];

        private SectorPhotometry(ulong seed, SectorCoord sector, int[] index, int[] x, int[] y, int[] z, float[] absMag, uint[] rgb,
            int[]? darkIndex = null, int[]? darkX = null, int[]? darkY = null, int[]? darkZ = null)
        {
            DarkIndex = darkIndex ?? NoDark;
            DarkX = darkX ?? NoDark;
            DarkY = darkY ?? NoDark;
            DarkZ = darkZ ?? NoDark;
            Seed = seed;
            Sector = sector;
            Index = index;
            X = x;
            Y = y;
            Z = z;
            AbsMag = absMag;
            Rgb = rgb;
            Count = index.Length;
            MinAbsoluteMagnitude = Count > 0 ? absMag[0] : double.PositiveInfinity;
        }

        /// <summary>The galaxy seed the stars were generated from (for <see cref="IdOf"/>).</summary>
        public ulong Seed { get; }

        public SectorCoord Sector { get; }

        /// <summary>Number of emitting stars (black holes are left out).</summary>
        public int Count { get; }

        /// <summary>Brightest absolute V magnitude in the sector (the stored float value, so it never exceeds a star's); +∞ when empty.</summary>
        public double MinAbsoluteMagnitude { get; }

        /// <summary>Approximate memory held by this sector, for byte-bounded caches.</summary>
        public long SizeBytes => (long)Count * BytesPerStar + (long)DarkCount * 16 + OverheadBytes;

        /// <summary>
        /// Number of black holes in the sector. They give no light, so the sky leaves them out; the galaxy map marks them
        /// (deep-sky plan, open problem B-3). In generation order.
        /// </summary>
        public int DarkCount => DarkIndex.Length;

        /// <summary>Star index of black hole <paramref name="i"/>: <c>new Vbid(seed, Sector, DarkStarIndex(i))</c>.</summary>
        public int DarkStarIndex(int i) => DarkIndex[i];

        /// <summary>VBID of black hole <paramref name="i"/>.</summary>
        public Vbid DarkIdOf(int i) => new Vbid(Seed, Sector, DarkIndex[i]);

        /// <summary>Position of black hole <paramref name="i"/> in the galaxy.</summary>
        public GalaxyPosition DarkPosition(int i) => new GalaxyPosition(Sector, DarkX[i] / 1000.0, DarkY[i] / 1000.0, DarkZ[i] / 1000.0);

        /// <summary>Index of star <paramref name="i"/> in its sector: <c>new Vbid(seed, Sector, StarIndex(i))</c>.</summary>
        public int StarIndex(int i) => Index[i];

        /// <summary>Position inside the sector, in milli-light-years from its minimum corner (0 to sector size × 1000).</summary>
        public int LocalMilliLyX(int i) => X[i];

        /// <inheritdoc cref="LocalMilliLyX"/>
        public int LocalMilliLyY(int i) => Y[i];

        /// <inheritdoc cref="LocalMilliLyX"/>
        public int LocalMilliLyZ(int i) => Z[i];

        /// <summary>Absolute V magnitude (non-decreasing with <paramref name="i"/>).</summary>
        public float AbsoluteMagnitude(int i) => AbsMag[i];

        /// <summary>sRGB colour as 0xRRGGBB (8 bits per channel).</summary>
        public uint PackedRgb(int i) => Rgb[i];

        /// <summary>sRGB colour, unpacked.</summary>
        public SrgbColor ColorOf(int i) => Unpack(Rgb[i]);

        /// <summary>Unpacks a 0xRRGGBB colour from <see cref="PackedRgb"/>.</summary>
        public static SrgbColor Unpack(uint rgb) =>
            new SrgbColor(((rgb >> 16) & 0xFF) / 255f, ((rgb >> 8) & 0xFF) / 255f, (rgb & 0xFF) / 255f);

        /// <summary>The star's position in the galaxy.</summary>
        public GalaxyPosition Position(int i) => new GalaxyPosition(Sector, X[i] / 1000.0, Y[i] / 1000.0, Z[i] / 1000.0);

        /// <summary>The star's VBID (allocates; prefer <see cref="StarIndex"/> in loops).</summary>
        public Vbid IdOf(int i) => new Vbid(Seed, Sector, Index[i]);

        /// <summary>Builds one sector's photometry. Pure and thread-safe; allocates scratch buffers per call.</summary>
        public static SectorPhotometry Build(SectorGenerator generator, SectorCoord sector, StarEstimateMode mode = StarEstimateMode.Evolved)
        {
            if (generator == null) throw new ArgumentNullException(nameof(generator));
            return Build(generator, sector, mode, new Scratch());
        }

        /// <summary>Builds with reusable buffers: the only allocations are the result's six arrays.</summary>
        internal static SectorPhotometry Build(SectorGenerator generator, SectorCoord sector, StarEstimateMode mode, Scratch scratch)
        {
            int count = generator.StarCount(sector);
            GalaxyParameters p = generator.Parameters;
            scratch.Ensure(count);
            int[] sIndex = scratch.Index, sx = scratch.X, sy = scratch.Y, sz = scratch.Z, perm = scratch.Perm;
            float[] keys = scratch.Keys;
            uint[] sRgb = scratch.Rgb;
            ulong sectorBase = generator.StarHashBase(sector);
            bool evolved = mode == StarEstimateMode.Evolved;
            int k = 0;
            System.Collections.Generic.List<int>? dark = null;
            for (int i = 0; i < count; i++)
            {
                generator.StarFields(sectorBase, i, out int x, out int y, out int z, out long massMicroSolar, out ulong systemSeed);
                double massSolar = massMicroSolar / 1_000_000.0; // StarRecord.MassSolar
                StarEstimate e = evolved
                    ? StarEstimate.EvolvedFrom(massSolar, systemSeed, sector.Z, z, p)
                    : StarEstimate.MainSequence(massSolar);
                if (double.IsPositiveInfinity(e.AbsoluteMagnitudeV))
                {
                    // Black holes: no sprite; kept aside for the galaxy map's markers.
                    (dark ??= new System.Collections.Generic.List<int>()).Add(i);
                    dark.Add(x);
                    dark.Add(y);
                    dark.Add(z);
                    continue;
                }
                SrgbColor c = e.Color;
                sIndex[k] = i;
                sx[k] = x;
                sy[k] = y;
                sz[k] = z;
                keys[k] = (float)e.AbsoluteMagnitudeV;
                sRgb[k] = (uint)(Byte(c.R) << 16 | Byte(c.G) << 8 | Byte(c.B));
                perm[k] = k;
                k++;
            }
            // The same call on the same keys as before buffers were reused (index 0, length k), so ties keep their order.
            Array.Sort(keys, perm, 0, k);

            var index = new int[k];
            var ox = new int[k];
            var oy = new int[k];
            var oz = new int[k];
            var absMag = new float[k];
            var rgb = new uint[k];
            Array.Copy(keys, absMag, k);
            for (int j = 0; j < k; j++)
            {
                int s = perm[j];
                index[j] = sIndex[s];
                ox[j] = sx[s];
                oy[j] = sy[s];
                oz[j] = sz[s];
                rgb[j] = sRgb[s];
            }
            if (dark == null) return new SectorPhotometry(generator.Seed, sector, index, ox, oy, oz, absMag, rgb);
            int n = dark.Count / 4;
            var di = new int[n];
            var dx = new int[n];
            var dy = new int[n];
            var dz = new int[n];
            for (int j = 0; j < n; j++)
            {
                di[j] = dark[4 * j];
                dx[j] = dark[4 * j + 1];
                dy[j] = dark[4 * j + 2];
                dz[j] = dark[4 * j + 3];
            }
            return new SectorPhotometry(generator.Seed, sector, index, ox, oy, oz, absMag, rgb, di, dx, dy, dz);
        }

        private static int Byte(float c) => (int)Math.Round(Math.Max(0, Math.Min(1, c)) * 255);

        /// <summary>Per-worker buffers for <see cref="Build(SectorGenerator, SectorCoord, StarEstimateMode, Scratch)"/>. Not thread-safe.</summary>
        internal sealed class Scratch
        {
            internal int[] Index = new int[0];
            internal int[] X = new int[0];
            internal int[] Y = new int[0];
            internal int[] Z = new int[0];
            internal int[] Perm = new int[0];
            internal float[] Keys = new float[0];
            internal uint[] Rgb = new uint[0];

            internal int Capacity => Perm.Length;

            internal void Ensure(int count)
            {
                if (Perm.Length >= count) return;
                int n = Math.Max(count, Math.Min(int.MaxValue / 2, Perm.Length * 2));
                Index = new int[n];
                X = new int[n];
                Y = new int[n];
                Z = new int[n];
                Perm = new int[n];
                Keys = new float[n];
                Rgb = new uint[n];
            }
        }
    }
}
