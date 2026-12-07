using System;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Imaging;
using ProceduralGalaxies.Core.Noise;

namespace ProceduralGalaxies.Core.Surface
{
    /// <summary>
    /// One ground family's detail textures at level 0, uncompressed, rows bottom to top (texture v up), as
    /// <see cref="GroundTextures.Render"/> makes them. For tests, previews and <see cref="GroundTextures.Encode"/>.
    /// </summary>
    public sealed class GroundImage
    {
        public GroundImage(GroundFamily family, int size, byte[] albedoHeight, byte[] normal)
        {
            Family = family;
            Size = size;
            AlbedoHeight = albedoHeight;
            Normal = normal;
        }

        public GroundFamily Family { get; }
        /// <summary>Width and height in texels (square, a power of two).</summary>
        public int Size { get; }
        /// <summary>RGBA, 4 bytes per texel: RGB = near-neutral albedo detail (mean <see cref="GroundTextures.Neutral"/>), A = height 0–1.</summary>
        public byte[] AlbedoHeight { get; }
        /// <summary>RGBA packed as DXT5nm expects it: (255, y, y, x) with x, y = 0.5 + 0.5 × the tangent-space normal.</summary>
        public byte[] Normal { get; }
    }

    /// <summary>One ground family's textures, DXT5-compressed with full mip chains, ready for <c>LoadRawTextureData</c>.</summary>
    public sealed class GroundTextureData
    {
        public GroundTextureData(GroundFamily family, int size, byte[] albedoHeight, byte[] normal)
        {
            Family = family;
            Size = size;
            AlbedoHeight = albedoHeight;
            Normal = normal;
        }

        public GroundFamily Family { get; }
        public int Size { get; }
        /// <summary>DXT5 (BC3): RGB albedo detail, alpha = height (for height blending between families).</summary>
        public byte[] AlbedoHeight { get; }
        /// <summary>DXT5nm: the normal's x in alpha and y in green, the layout Unity's <c>UnpackNormal</c> reads on desktop.</summary>
        public byte[] Normal { get; }
    }

    /// <summary>
    /// Generates the close-up detail textures of each <see cref="GroundFamily"/> (looks phase B5, research 24 §3.4 and
    /// §4.1): a tileable albedo with height in alpha, and a normal map derived from the same height. Everything is built
    /// from <see cref="TileNoise"/>, whose lattices wrap, so the textures repeat without a seam; the mip chains are 2 × 2
    /// box filters, so they tile too.
    /// <para><b>Scale.</b> Each texture is drawn for a tile of about 2 m on the ground (1–4 m works): heights are in tile
    /// units (0.005 = 1 cm on a 2 m tile), so the normal map carries true slopes, times a per-family boost. The ground
    /// shader lays it at that size and at about 2.7 times it, both fixed in the world (<see cref="GroundLook.Tile2M"/>);
    /// farther out it fades into its mean in the mips, and <see cref="GroundMacro"/> carries the larger scales.</para>
    /// <para><b>Colour.</b> The albedo is near-neutral grey with mean <see cref="Neutral"/> per channel: the shader
    /// multiplies the vertex colour by <c>albedo / Neutral</c>, so on average the planet keeps its colour. Small cavities
    /// are darkened (baked occlusion), so the relief still reads where the normal map has faded in the mips.</para>
    /// <para>Cosmetic and deterministic: integer hashing, <c>+ − × ÷</c>, floor, sqrt and <see cref="DetMath"/>; rows run
    /// in parallel and every sum runs in a fixed order, so the bytes are the same on every runtime.</para>
    /// </summary>
    public static class GroundTextures
    {
        /// <summary>Bump when the textures of any family change (the plugin caches them on disk by family and version).</summary>
        /// <remarks>2: basalt as ropy lava flows and nitrogen frost as sublimation pits (they shared the polygon-crack look
        /// with sulfur crust, owner review 2026-12-05); sulfur crust's polygons larger.</remarks>
        public const int Version = 2;

        /// <summary>Texture size the game uses.</summary>
        public const int DefaultSize = 1024;

        /// <summary>The mean of every albedo channel, 0–1: the value that leaves the vertex colour unchanged.</summary>
        public const double Neutral = 0.5;

        private const ulong FamilySeed = 0x47524F554E44UL; // "GROUND"

        /// <summary>Unit directions every 5.625°, for rock faces and orientations.</summary>
        private static readonly double[] Dir64X = new double[64], Dir64Y = new double[64];

        static GroundTextures()
        {
            for (int k = 0; k < 64; k++)
            {
                double a = k * DetMath.TwoPi / 64;
                Dir64X[k] = DetMath.Cos(a);
                Dir64Y[k] = DetMath.Sin(a);
            }
        }

        /// <summary>Every family, in enum order.</summary>
        public static GroundFamily[] Families => (GroundFamily[])Enum.GetValues(typeof(GroundFamily));

        /// <summary>The compressed textures of <paramref name="family"/>: <see cref="Render"/> then <see cref="Encode"/>.</summary>
        public static GroundTextureData Build(GroundFamily family, int size = DefaultSize) => Encode(Render(family, size));

        /// <summary>DXT5 albedo-height and DXT5nm normal chains of a rendered image (the two encode in parallel).</summary>
        public static GroundTextureData Encode(GroundImage image)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            byte[] albedo = null!, normal = null!;
            Parallel.Invoke(
                () => albedo = Dxt.EncodeWithMips(image.AlbedoHeight, image.Size, image.Size, true),
                () => normal = Dxt.EncodeWithMips(image.Normal, image.Size, image.Size, true));
            return new GroundTextureData(image.Family, image.Size, albedo, normal);
        }

        /// <summary>
        /// Level 0 of <paramref name="family"/>'s textures, <paramref name="size"/> texels square (a power of two, 16–4096).
        /// Texel (i, j) samples the tile at u = (i + ½)/size, v = (j + ½)/size.
        /// </summary>
        public static GroundImage Render(GroundFamily family, int size = DefaultSize)
        {
            if (size < 16 || size > 4096 || (size & (size - 1)) != 0)
                throw new ArgumentOutOfRangeException(nameof(size), "Size must be a power of two from 16 to 4096.");
            Field field = FieldOf(family);
            int n = size, count = n * n;
            var h = new double[count];
            var a = new double[count];
            var tr = new double[count];
            var tb = new double[count];
            Parallel.For(0, n, j =>
            {
                double v = (j + 0.5) / n;
                for (int i = 0; i < n; i++)
                {
                    field.Eval((i + 0.5) / n, v, out Texel t);
                    int p = j * n + i;
                    h[p] = t.H;
                    a[p] = t.A;
                    tr[p] = t.R;
                    tb[p] = t.B;
                }
            });

            // Baked occlusion: darken what lies below its surroundings (a periodic blur of 1/48 of the tile).
            double[] blur = BoxBlur(BoxBlur(h, n, Math.Max(1, n / 96)), n, Math.Max(1, n / 96));
            Range(h, out double hLo, out double hHi);
            double relief = Math.Max(hHi - hLo, 1e-9);

            // Height in alpha: the 1–99 % range spread over 0–1 (the rarest pits and peaks clip).
            double[] sorted = Subsample(h, 7);
            Array.Sort(sorted);
            double lo = sorted[(int)(0.01 * (sorted.Length - 1))], hi = sorted[(int)(0.99 * (sorted.Length - 1))];
            if (hi <= lo) hi = lo + 1e-9;

            // Albedo: lum = 1 + A + occlusion; channel = lum × (1 + tint); each channel's mean then scaled to Neutral.
            var r = new double[count];
            var g = new double[count];
            var b = new double[count];
            double cavity = field.Cavity;
            Parallel.For(0, n, j =>
            {
                for (int i = 0; i < n; i++)
                {
                    int p = j * n + i;
                    double occ = (h[p] - blur[p]) / relief;
                    double lum = 1 + a[p] + cavity * Clamp(occ * 4, -0.6, 0.15);
                    if (lum < 0.05) lum = 0.05;
                    r[p] = lum * (1 + tr[p]);
                    g[p] = lum;
                    b[p] = lum * (1 + tb[p]);
                }
            });
            double kr = Neutral / Mean(r, n), kg = Neutral / Mean(g, n), kb = Neutral / Mean(b, n);

            var rgba = new byte[count * 4];
            var nrm = new byte[count * 4];
            double slope = n * field.NormalBoost; // tile-unit heights per texel → true slope × boost
            Parallel.For(0, n, j =>
            {
                int jn = j + 1 == n ? 0 : j + 1, js = j == 0 ? n - 1 : j - 1;
                for (int i = 0; i < n; i++)
                {
                    int p = j * n + i;
                    rgba[p * 4] = Byte(r[p] * kr);
                    rgba[p * 4 + 1] = Byte(g[p] * kg);
                    rgba[p * 4 + 2] = Byte(b[p] * kb);
                    rgba[p * 4 + 3] = Byte((h[p] - lo) / (hi - lo));

                    int ie = i + 1 == n ? 0 : i + 1, iw = i == 0 ? n - 1 : i - 1;
                    double dx = (h[j * n + ie] - h[j * n + iw]) * 0.5 * slope;
                    double dy = (h[jn * n + i] - h[js * n + i]) * 0.5 * slope;
                    double len = Math.Sqrt(dx * dx + dy * dy + 1);
                    byte y = Byte(-dy / len * 0.5 + 0.5);
                    nrm[p * 4] = 255;
                    nrm[p * 4 + 1] = y;
                    nrm[p * 4 + 2] = y;
                    nrm[p * 4 + 3] = Byte(-dx / len * 0.5 + 0.5);
                }
            });
            return new GroundImage(family, n, rgba, nrm);
        }

        // ---- shared helpers ----

        internal struct Texel
        {
            /// <summary>Height in tile units (0.005 = 1 cm on a 2 m tile).</summary>
            public double H;
            /// <summary>Albedo departure from the mean, as a fraction (−0.2 = 20 % darker).</summary>
            public double A;
            /// <summary>Red and blue departure from grey, as fractions (small).</summary>
            public double R, B;
        }

        /// <summary>A family's pattern as a function of tile position; period 1 in u and v.</summary>
        internal abstract class Field
        {
            protected readonly TileNoise T;

            protected Field(GroundFamily family) => T = new TileNoise(AddressHash.Of(FamilySeed, (ulong)family));

            /// <summary>Normal-map strength over the true slopes (taste: the small relief has to read in game light).</summary>
            public virtual double NormalBoost => 1.5;

            /// <summary>How strongly cavities darken the albedo.</summary>
            public virtual double Cavity => 0.35;

            public abstract void Eval(double u, double v, out Texel t);

            /// <summary>
            /// Angular rocks on an <paramref name="n"/>-cell layer: a cell holds one with probability <paramref name="presence"/>,
            /// of radius <paramref name="rMin"/>–<paramref name="rMax"/> cells (small ones commoner). Each rock is the lowest
            /// of 5–7 sloping faces at irregular angles and a tilted top, so it has facets and ridges; it stands up to
            /// <paramref name="rise"/> × its radius, with <paramref name="rough"/> surface noise. Returns the highest rock
            /// surface (tile units, 0 where none), its hash and how far inside it the point is (0 at the outline, 1 well inside).
            /// </summary>
            protected double Rocks(double u, double v, int n, uint salt, double presence, double rMin, double rMax, double rise, double rough,
                out uint id, out double inside)
            {
                double x = u * n, y = v * n;
                int cx = (int)Math.Floor(x), cy = (int)Math.Floor(y);
                double best = 0;
                id = 0;
                inside = 0;
                for (int j = -1; j <= 1; j++)
                    for (int i = -1; i <= 1; i++)
                    {
                        T.Point(cx + i, cy + j, n, salt, 0.8, out double px, out double py, out uint h);
                        if (TileNoise.Unit(h, 2) >= presence) continue;
                        double s = TileNoise.Unit(h, 3);
                        double r = rMin + (rMax - rMin) * s * s;
                        double dx = (x - px) / r, dy = (y - py) / r;
                        if (dx * dx + dy * dy >= 1.2) continue;
                        double top = rise * (0.55 + 0.45 * TileNoise.Unit(h, 4));
                        double z = top + 0.25 * rise * ((TileNoise.Unit(h, 5) - 0.5) * dx + (TileNoise.Unit(h, 6) - 0.5) * dy);
                        int faces = 5 + (int)(TileNoise.Unit(h, 7) * 3);
                        int k0 = (int)(TileNoise.Unit(h, 8) * 64);
                        for (int f = 0; f < faces && z > 0; f++)
                        {
                            int k = (k0 + f * 64 / faces + (int)(TileNoise.Unit(h, 9 + f) * 9) - 4) & 63;
                            double reach = 0.72 + 0.28 * TileNoise.Unit(h, 16 + f);
                            double slope = rise * (1.6 + 2.2 * TileNoise.Unit(h, 23 + f));
                            double fz = slope * (reach - (dx * Dir64X[k] + dy * Dir64Y[k]));
                            if (fz < z) z = fz;
                        }
                        if (z <= 0) continue;
                        double depth = z / top;
                        if (rough > 0) z += rough * rise * (depth < 1 ? depth : 1) * T.Fbm(u, v, n * 8, 3, 0.55, salt + 99);
                        double hz = z * r / n;
                        if (hz > best)
                        {
                            best = hz;
                            id = h;
                            inside = depth > 1 ? 1 : depth;
                        }
                    }
                return best;
            }

            /// <summary>
            /// Rounded pebbles: half-buried domes with a wobbly outline, otherwise as <see cref="Rocks"/>.
            /// </summary>
            protected double Pebbles(double u, double v, int n, uint salt, double presence, double rMin, double rMax, double rise,
                out uint id, out double inside)
            {
                double x = u * n, y = v * n;
                int cx = (int)Math.Floor(x), cy = (int)Math.Floor(y);
                double best = 0, wobble = 0.18 * T.Gradient(u, v, n * 3, salt + 77);
                id = 0;
                inside = 0;
                for (int j = -1; j <= 1; j++)
                    for (int i = -1; i <= 1; i++)
                    {
                        T.Point(cx + i, cy + j, n, salt, 0.8, out double px, out double py, out uint h);
                        if (TileNoise.Unit(h, 2) >= presence) continue;
                        double s = TileNoise.Unit(h, 3);
                        double r = rMin + (rMax - rMin) * s * s;
                        int k = (int)(TileNoise.Unit(h, 4) * 64);
                        double aspect = 0.6 + 0.4 * TileNoise.Unit(h, 5);
                        double dx = x - px, dy = y - py;
                        double ru = (dx * Dir64X[k] + dy * Dir64Y[k]) / r, rv = (dy * Dir64X[k] - dx * Dir64Y[k]) / (r * aspect);
                        double q2 = (ru * ru + rv * rv) * (1 + wobble);
                        if (q2 >= 1) continue;
                        double hz = (1 - q2) * (1.4 - 0.4 * (1 - q2)) * rise * (0.6 + 0.4 * TileNoise.Unit(h, 6)) * r / n; // flattish, no vertical sides
                        if (hz > best)
                        {
                            best = hz;
                            id = h;
                            inside = 1 - q2;
                        }
                    }
                return best;
            }

            /// <summary>
            /// Soft lumps: the sum of smooth bumps (1 − d²/r²)² around each cell point, r = <paramref name="rMin"/>–
            /// <paramref name="rMax"/> cells (at most 1). No creases between lumps, unlike a cellular distance. Returns the
            /// sum (about 0–1.5) and the strongest lump's hash.
            /// </summary>
            protected double Lumps(double u, double v, int n, uint salt, double rMin, double rMax, out uint id)
            {
                double x = u * n, y = v * n;
                int cx = (int)Math.Floor(x), cy = (int)Math.Floor(y);
                double sum = 0, best = 0;
                id = 0;
                for (int j = -1; j <= 1; j++)
                    for (int i = -1; i <= 1; i++)
                    {
                        T.Point(cx + i, cy + j, n, salt, 0.9, out double px, out double py, out uint h);
                        double r = rMin + (rMax - rMin) * TileNoise.Unit(h, 3);
                        double dx = x - px, dy = y - py, q = 1 - (dx * dx + dy * dy) / (r * r);
                        if (q <= 0) continue;
                        q *= q * (0.5 + 0.5 * TileNoise.Unit(h, 4));
                        sum += q;
                        if (q > best)
                        {
                            best = q;
                            id = h;
                        }
                    }
                return sum;
            }

            /// <summary>
            /// Small impact craters on an <paramref name="n"/>-cell layer: smooth bowls, depth 4–12 % of the diameter
            /// (older ones shallower), with a low soft rim. Returns the height change (tile units) and the rim mask (0–1).
            /// </summary>
            protected double Craters(double u, double v, int n, uint salt, double presence, double rMin, double rMax, out double rim)
            {
                double x = u * n, y = v * n;
                int cx = (int)Math.Floor(x), cy = (int)Math.Floor(y);
                double dh = 0;
                rim = 0;
                for (int j = -1; j <= 1; j++)
                    for (int i = -1; i <= 1; i++)
                    {
                        T.Point(cx + i, cy + j, n, salt, 0.8, out double px, out double py, out uint h);
                        if (TileNoise.Unit(h, 2) >= presence) continue;
                        double r = rMin + (rMax - rMin) * TileNoise.Unit(h, 3);
                        double dx = x - px, dy = y - py, q = Math.Sqrt(dx * dx + dy * dy) / r;
                        if (q >= 1.5) continue;
                        double fresh = TileNoise.Unit(h, 4);
                        double bowl = -(1 - Smooth(0, 1.05, q));
                        double ring = 1 - (q - 1) * (q - 1) / 0.16;
                        if (ring < 0) ring = 0;
                        ring *= ring;
                        dh += (bowl + 0.3 * ring) * (0.05 + 0.12 * fresh) * 2 * r / n;
                        ring *= 0.3 + 0.7 * fresh;
                        if (ring > rim) rim = ring;
                    }
                return dh;
            }

            /// <summary>
            /// A crack network: borders of an <paramref name="n"/>-cell cellular layer on a domain warped at two scales, so
            /// the cracks wander and jag. Returns the distance to the nearest crack (cell units) and the cell.
            /// </summary>
            protected CellSample Cracks(double u, double v, int n, uint salt, double warp)
            {
                double wu = u + warp * (0.7 * T.Gradient(u, v, Math.Max(2, n / 2), salt + 11) + 0.3 * T.Gradient(u, v, n * 4, salt + 12) / 2);
                double wv = v + warp * (0.7 * T.Gradient(u, v, Math.Max(2, n / 2), salt + 13) + 0.3 * T.Gradient(u, v, n * 4, salt + 14) / 2);
                return T.Cellular(wu, wv, n, 0.9, true, salt);
            }
        }

        internal static Field FieldOf(GroundFamily family)
        {
            switch (family)
            {
                case GroundFamily.Regolith: return new RegolithField();
                case GroundFamily.Basalt: return new BasaltField();
                case GroundFamily.RustDust: return new RustDustField();
                case GroundFamily.Sand: return new SandField();
                case GroundFamily.CarbonSoot: return new CarbonSootField();
                case GroundFamily.SulfurCrust: return new SulfurCrustField();
                case GroundFamily.WaterIce: return new WaterIceField();
                case GroundFamily.NitrogenFrost: return new NitrogenFrostField();
                case GroundFamily.Snow: return new SnowField();
                case GroundFamily.Soil: return new SoilField();
                case GroundFamily.Scree: return new ScreeField();
                case GroundFamily.Cliff: return new CliffField();
                default: throw new ArgumentOutOfRangeException(nameof(family));
            }
        }

        // ---- the families (taste; sizes in comments assume a 2 m tile, 0.005 tile = 1 cm) ----

        /// <summary>Lumpy grey dust with subdued craterlets (10–40 cm), scattered angular rocks, gravel and grit.</summary>
        private sealed class RegolithField : Field
        {
            public RegolithField() : base(GroundFamily.Regolith) { }

            public override void Eval(double u, double v, out Texel t)
            {
                double h = 0.004 * T.Fbm(u, v, 3, 5, 0.5) + 0.0012 * T.Fbm(u, v, 14, 4, 0.5, 1);
                h += Craters(u, v, 4, 2, 0.3, 0.2, 0.42, out double rim) + Craters(u, v, 12, 3, 0.16, 0.2, 0.4, out double rim2);
                double r1 = Rocks(u, v, 12, 4, 0.16, 0.18, 0.5, 0.45, 0.25, out uint id1, out double in1);
                double r2 = Rocks(u, v, 36, 5, 0.3, 0.2, 0.45, 0.45, 0.2, out uint id2, out double in2);
                double r3 = Rocks(u, v, 100, 6, 0.35, 0.25, 0.45, 0.4, 0, out uint id3, out _);
                double rock = Math.Max(r1, Math.Max(r2, r3));
                h += rock;
                double a = 0.05 * T.Fbm(u, v, 2, 4, 0.5, 7) + 0.03 * T.Fbm(u, v, 8, 3, 0.5, 8) + 0.06 * Math.Max(rim, rim2);
                if (rock > 0)
                {
                    uint id = rock == r1 ? id1 : rock == r2 ? id2 : id3;
                    double e = rock == r1 ? in1 : rock == r2 ? in2 : 0.5;
                    a += Smooth(0, 0.3, e) * (0.3 * (TileNoise.Unit(id, 40) - 0.6));
                }
                t = new Texel { H = h, A = a };
            }
        }

        /// <summary>
        /// Ropy (pahoehoe) lava: flow lobes (about 1 m, wavy fronts) covered in rope-like ridges that arc toward each lobe's
        /// front, a soft dip where lobes meet, a few thin cooling cracks and clusters of vesicles.
        /// </summary>
        private sealed class BasaltField : Field
        {
            public BasaltField() : base(GroundFamily.Basalt) { }

            public override double Cavity => 0.45;

            public override void Eval(double u, double v, out Texel t)
            {
                // Lobes about 1 m, their borders warped into wavy toe fronts.
                double wu = u + 0.09 * T.Fbm(u, v, 3, 3, 0.5, 13), wv = v + 0.09 * T.Fbm(u, v, 3, 3, 0.5, 14);
                CellSample lobe = T.Cellular(wu, wv, 2, 0.9, true, 1);
                // Each lobe flows its own way; ropes are arcs across the flow, bent forward toward the lobe's edges.
                double angle = DetMath.TwoPi * TileNoise.Unit(lobe.Id, 2);
                double ca = DetMath.Cos(angle), sa = DetMath.Sin(angle);
                double along = lobe.Dx * ca + lobe.Dy * sa, across = -lobe.Dx * sa + lobe.Dy * ca;
                double phase = (along + 0.8 * across * across) * 8 + 1.2 * T.Fbm(u, v, 6, 3, 0.5, 2) + TileNoise.Unit(lobe.Id, 3);
                double ropes = Ripple(phase - Math.Floor(phase), 0.55);
                double body = Smooth(0, 0.3, lobe.Edge);                  // lobes domed, a soft dip where they meet
                double seam = 1 - Smooth(0, 0.08, lobe.Edge);
                double h = 0.008 * body * (1 - 0.35 * lobe.F1 * lobe.F1) + 0.0022 * ropes * (0.4 + 0.6 * body) - 0.001 * seam
                           + 0.0015 * T.Ridged(u, v, 10, 3, 0.5, 4) + 0.0008 * T.Fbm(u, v, 40, 3, 0.5, 5);
                CellSample c = Cracks(u, v, 7, 6, 0.03);
                double crack = (1 - Smooth(0, 0.022, c.Edge)) * Smooth(0.2, 0.55, T.Gradient(u, v, 4, 7));
                h -= 0.0035 * crack;
                double cluster = Smooth(0.1, 0.5, T.Fbm(u, v, 4, 2, 0.5, 9));
                double pit = Pebbles(u, v, 64, 10, 0.5 * cluster, 0.15, 0.4, 0.8, out _, out _);
                h -= pit;
                double a = 0.05 * (TileNoise.Unit(lobe.Id, 5) - 0.5) - 0.04 * seam - 0.25 * crack - (pit > 0 ? 0.18 : 0) + 0.05 * ropes
                           + 0.05 * T.Fbm(u, v, 4, 3, 0.5, 11) + 0.04 * T.Gradient(u, v, 128, 12);
                t = new Texel { H = h, A = a };
            }
        }

        /// <summary>Fine dust with faint, wandering ripples, a few dark rocks and grit.</summary>
        private sealed class RustDustField : Field
        {
            public RustDustField() : base(GroundFamily.RustDust) { }

            public override void Eval(double u, double v, out Texel t)
            {
                double phase = 9 * u + 2 * v + 0.8 * T.Fbm(u, v, 2, 3, 0.5, 1);
                double ripple = Ripple(phase - Math.Floor(phase), 0.6);
                double amp = 0.5 + 0.5 * Smooth(-0.3, 0.5, T.Gradient(u, v, 3, 2));
                double h = 0.005 * T.Fbm(u, v, 2, 4, 0.5, 3) + 0.0015 * amp * ripple + 0.0008 * T.Fbm(u, v, 16, 3, 0.5, 4);
                double rock = Rocks(u, v, 10, 5, 0.14, 0.2, 0.5, 0.5, 0.25, out uint id, out double inside);
                double grit = Rocks(u, v, 48, 6, 0.25, 0.2, 0.45, 0.4, 0, out uint id2, out _);
                h += Math.Max(rock, grit) + 0.0005 * T.Fbm(u, v, 64, 3, 0.5, 7);
                double a = 0.05 * T.Fbm(u, v, 2, 4, 0.5, 8) + 0.03 * amp * (ripple - 0.5) + 0.02 * T.Gradient(u, v, 48, 9);
                double tb = 0;
                if (rock >= grit && rock > 0)
                {
                    double e = Smooth(0, 0.3, inside);
                    a += e * (-0.28 + 0.12 * TileNoise.Unit(id, 40));
                    tb = e * 0.05;
                }
                else if (grit > 0) a -= 0.12 + 0.1 * TileNoise.Unit(id2, 40);
                t = new Texel { H = h, A = a, B = tb };
            }
        }

        /// <summary>Asymmetric wind ripples (about 15 cm apart) that fork and merge, over gentle undulation, with grain speckle.</summary>
        private sealed class SandField : Field
        {
            public SandField() : base(GroundFamily.Sand) { }

            public override double Cavity => 0.2;

            public override void Eval(double u, double v, out Texel t)
            {
                // Two ripple trains a few degrees apart, blended by a slow mask: where they mix, crests fork and end.
                double warp = 1.1 * T.Fbm(u, v, 2, 3, 0.5, 1) + 0.15 * T.Gradient(u, v, 8, 2);
                double pa = 13 * u + 3 * v + warp, pb = 12 * u + 6 * v + warp + 0.3 * T.Gradient(u, v, 4, 3);
                double ra = Ripple(pa - Math.Floor(pa), 0.74), rb = Ripple(pb - Math.Floor(pb), 0.74);
                double m = Smooth(-0.35, 0.35, T.Gradient(u, v, 3, 4));
                double ripple = ra + (rb - ra) * m;
                double amp = 0.65 + 0.35 * T.Gradient(u, v, 3, 5);
                double h = 0.006 * amp * ripple + 0.004 * T.Fbm(u, v, 2, 3, 0.5, 6) + 0.0003 * T.Gradient(u, v, 256, 7);
                double a = 0.06 * (ripple - 0.5) - 0.06 * Smooth(0.3, 0, ripple) + 0.05 * T.Gradient(u, v, 256, 8)
                           + 0.03 * T.Fbm(u, v, 2, 3, 0.5, 9);
                t = new Texel { H = h, A = a };
            }
        }

        /// <summary>Fine dark dust in soft clumps on clumps, darker in the crevices.</summary>
        private sealed class CarbonSootField : Field
        {
            public CarbonSootField() : base(GroundFamily.CarbonSoot) { }

            public override double Cavity => 0.5;

            public override void Eval(double u, double v, out Texel t)
            {
                double l1 = Lumps(u, v, 7, 1, 0.6, 1.0, out uint i1);
                double l2 = Lumps(u, v, 17, 2, 0.55, 0.95, out uint i2);
                double l3 = Lumps(u, v, 40, 3, 0.5, 0.9, out _);
                double h = 0.003 * T.Fbm(u, v, 3, 4, 0.5, 4) + 0.006 * l1 + 0.0025 * l2 + 0.001 * l3 + 0.0003 * T.Gradient(u, v, 160, 5);
                double a = 0.05 * (TileNoise.Unit(i1, 9) - 0.5) + 0.04 * (TileNoise.Unit(i2, 9) - 0.5) + 0.04 * T.Fbm(u, v, 3, 3, 0.5, 6)
                           + 0.03 * T.Gradient(u, v, 120, 7);
                t = new Texel { H = h, A = a };
            }
        }

        /// <summary>
        /// Salt-pan-like crust: polygons (about 70 cm) bordered by raised pressure ridges, some split by an open crack;
        /// blistered plate surfaces, crystal grain and pale efflorescence.
        /// </summary>
        private sealed class SulfurCrustField : Field
        {
            public SulfurCrustField() : base(GroundFamily.SulfurCrust) { }

            public override void Eval(double u, double v, out Texel t)
            {
                CellSample c = Cracks(u, v, 3, 1, 0.03);
                double ridgeW = 0.06 + 0.05 * (0.5 + 0.5 * T.Gradient(u, v, 9, 2));
                double ridge = 1 - Smooth(0, ridgeW, c.Edge);
                double open = Smooth(-0.1, 0.25, T.Gradient(u, v, 6, 3));
                double crack = (1 - Smooth(0, 0.012, c.Edge)) * open;
                double blister = Lumps(u, v, 16, 4, 0.5, 0.9, out _);
                CellSample g = T.Cellular(u, v, 90, 1, false, 5);
                double h = 0.006 * ridge * ridge * (0.6 + 0.4 * TileNoise.Unit(c.Id, 2)) - 0.01 * crack
                           + 0.003 * (TileNoise.Unit(c.Id, 3) - 0.5) + 0.0015 * blister
                           + 0.0003 * (TileNoise.Unit(g.Id, 2) - 0.5) + 0.0008 * T.Fbm(u, v, 24, 3, 0.5, 6);
                double bloom = Smooth(0.15, 0.55, T.Fbm(u, v, 3, 3, 0.5, 7));
                double a = 0.06 * (TileNoise.Unit(c.Id, 4) - 0.5) + 0.08 * ridge - 0.35 * crack + 0.07 * bloom + 0.03 * blister
                           + 0.05 * (TileNoise.Unit(g.Id, 3) - 0.5);
                double tint = 0.02 * (TileNoise.Unit(c.Id, 5) - 0.5) - 0.02 * bloom;
                t = new Texel { H = h, A = a, R = tint, B = -tint };
            }
        }

        /// <summary>Hummocky, wind-scoured ice with wandering fractures (dark core, bright halo), frost patches and pits.</summary>
        private sealed class WaterIceField : Field
        {
            public WaterIceField() : base(GroundFamily.WaterIce) { }

            public override double Cavity => 0.25;

            public override void Eval(double u, double v, out Texel t)
            {
                double h = 0.006 * T.Fbm(u, v, 2, 5, 0.5, 1) + 0.0015 * T.Ridged(u, v, 6, 3, 0.5, 2);
                CellSample c1 = Cracks(u, v, 3, 3, 0.05);
                double m1 = Smooth(-0.3, 0.1, T.Gradient(u, v, 4, 4));
                double w1 = 0.006 + 0.008 * (0.5 + 0.5 * T.Gradient(u, v, 20, 5));
                double crack1 = (1 - Smooth(0, w1, c1.Edge)) * m1, halo1 = (1 - Smooth(0, 0.06, c1.Edge)) * m1;
                CellSample c2 = Cracks(u, v, 9, 6, 0.03);
                double m2 = Smooth(0.05, 0.4, T.Gradient(u, v, 7, 7));
                double crack2 = (1 - Smooth(0, 0.02, c2.Edge)) * m2, halo2 = (1 - Smooth(0, 0.08, c2.Edge)) * m2;
                double pits = Lumps(u, v, 20, 8, 0.4, 0.8, out _) * Smooth(0.1, 0.5, T.Fbm(u, v, 3, 2, 0.5, 9));
                h += -0.006 * crack1 - 0.002 * crack2 - 0.0015 * pits + 0.0003 * T.Gradient(u, v, 160, 10);
                double frost = Smooth(0.1, 0.5, T.Fbm(u, v, 4, 3, 0.5, 11));
                double a = 0.04 * T.Fbm(u, v, 2, 4, 0.5, 12) - 0.25 * crack1 - 0.12 * crack2 + 0.1 * halo1 + 0.05 * halo2
                           + 0.07 * frost - 0.04 * pits + 0.02 * T.Gradient(u, v, 96, 13);
                t = new Texel { H = h, A = a, B = 0.06 * (crack1 + crack2) - 0.02 * frost, R = -0.03 * (crack1 + crack2) };
            }
        }

        /// <summary>
        /// Granular nitrogen frost pocked by sublimation: scalloped pits at three sizes (10–60 cm) gathered in patches, their
        /// floors darkened by left-over dust, sugary grains and faint wind streaks.
        /// </summary>
        private sealed class NitrogenFrostField : Field
        {
            public NitrogenFrostField() : base(GroundFamily.NitrogenFrost) { }

            public override double Cavity => 0.3;

            public override void Eval(double u, double v, out Texel t)
            {
                double patch = 0.4 + 0.6 * Smooth(0.0, 0.45, T.Fbm(u, v, 3, 2, 0.5, 1));
                // Sublimation pits: sparse bowls at three sizes, shallow scalloped edges; floors darkened by left-over dust.
                // Warped, so the outlines are irregular scallops rather than round impact bowls.
                double pu = u + 0.035 * T.Fbm(u, v, 8, 3, 0.5, 11), pv = v + 0.035 * T.Fbm(u, v, 8, 3, 0.5, 12);
                // A fixed share of pits (a presence varying with the sample would cut pits off at its contours); the
                // patches only deepen them, smoothly.
                double d1 = patch * Craters(pu, pv, 5, 2, 0.5, 0.25, 0.45, out double rim1);
                double d2 = patch * Craters(pu, pv, 13, 3, 0.4, 0.2, 0.42, out double rim2);
                double d3 = Craters(u, v, 34, 4, 0.35, 0.2, 0.4, out _);
                double g1 = Lumps(u, v, 64, 6, 0.6, 1.0, out uint gi);
                double g2 = Lumps(u, v, 150, 7, 0.6, 1.0, out _);
                double streak = T.Gradient(u, v, 2, 24, 8);
                double h = 0.003 * T.Fbm(u, v, 2, 4, 0.5, 9) + 0.8 * d1 + 0.7 * d2 + 0.5 * d3 + 0.0006 * g1 + 0.0003 * g2 + 0.0008 * streak;
                double a = 9 * Math.Min(d1, 0) + 6 * Math.Min(d2, 0) + 0.05 * Math.Max(rim1, rim2)
                           + 0.06 * (TileNoise.Unit(gi, 9) - 0.5) * Math.Min(g1, 1) + 0.03 * streak + 0.04 * T.Fbm(u, v, 2, 3, 0.5, 10);
                t = new Texel { H = h, A = a };
            }
        }

        /// <summary>Soft drifts with wind-cut ridges (sastrugi) in two sets, fine grain and a few sparkles.</summary>
        private sealed class SnowField : Field
        {
            public SnowField() : base(GroundFamily.Snow) { }

            public override double Cavity => 0.2;

            public override void Eval(double u, double v, out Texel t)
            {
                double h = 0.01 * T.Fbm(u, v, 2, 4, 0.45, 1);
                double pa = 4 * u + v + 0.9 * T.Fbm(u, v, 2, 3, 0.5, 2), pb = 3 * u + 3 * v + 0.7 * T.Fbm(u, v, 2, 3, 0.5, 3);
                double ra = Ripple(pa - Math.Floor(pa), 0.85), rb = Ripple(pb - Math.Floor(pb), 0.85);
                double ma = Smooth(-0.1, 0.5, T.Gradient(u, v, 3, 4)), mb = Smooth(0.0, 0.6, T.Gradient(u, v, 3, 5));
                h += 0.004 * ra * ra * ma + 0.003 * rb * rb * mb + 0.0004 * T.Fbm(u, v, 48, 3, 0.5, 6);
                CellSample c = T.Cellular(u, v, 128, 1, false, 7);
                double sparkle = TileNoise.Unit(c.Id, 3) > 0.94 ? Smooth(0.3, 0.1, c.F1) : 0;
                double a = 0.03 * T.Fbm(u, v, 2, 3, 0.5, 8) + 0.02 * (ra * ma + rb * mb) + 0.25 * sparkle + 0.015 * T.Gradient(u, v, 96, 9);
                t = new Texel { H = h, A = a, B = 0.02 * T.Gradient(u, v, 3, 10) };
            }
        }

        /// <summary>Fine earth: crumbly clods, a few half-buried stones, root lines and dark tufts (plants as texture only), damp patches.</summary>
        private sealed class SoilField : Field
        {
            public SoilField() : base(GroundFamily.Soil) { }

            public override double Cavity => 0.45;

            public override void Eval(double u, double v, out Texel t)
            {
                double clod = Lumps(u, v, 12, 1, 0.6, 1.0, out uint ci);
                double crumb = Lumps(u, v, 40, 2, 0.5, 0.9, out uint ki);
                double h = 0.004 * T.Fbm(u, v, 2, 4, 0.5, 3) + 0.0035 * clod + 0.0012 * crumb + 0.0004 * T.Gradient(u, v, 128, 4);
                double stone = Rocks(u, v, 9, 5, 0.12, 0.2, 0.45, 0.3, 0.2, out uint sid, out double sin);
                h += stone;
                double root = Math.Abs(T.Fbm(u, v, 5, 3, 0.5, 6));
                double line = (1 - Smooth(0, 0.03, root)) * Smooth(0.0, 0.4, T.Gradient(u, v, 3, 7));
                double tuft = Lumps(u, v, 10, 8, 0.3, 0.55, out _) * Smooth(0.0, 0.3, T.Gradient(u, v, 5, 9));
                double streak = 0.5 + 0.5 * T.Gradient(u, v, 110, 10);
                double tuftMask = Math.Min(1, tuft * 2) * (0.5 + 0.5 * streak);
                h += 0.001 * line + 0.0025 * tuftMask;
                double damp = Smooth(0, 0.5, T.Fbm(u, v, 3, 3, 0.5, 11));
                double a = -0.08 * damp + 0.05 * (TileNoise.Unit(ci, 9) - 0.5) + 0.04 * (TileNoise.Unit(ki, 9) - 0.5) - 0.18 * line
                           - 0.3 * tuftMask + 0.03 * T.Gradient(u, v, 40, 12);
                if (stone > 0) a += Smooth(0, 0.4, sin) * (0.12 * (TileNoise.Unit(sid, 40) - 0.5) - a * 0.6);
                t = new Texel { H = h, A = a, R = 0.03 * damp };
            }
        }

        /// <summary>Angular rocks of four sizes packed over fine gravel; each rock its own shade and faint tint.</summary>
        private sealed class ScreeField : Field
        {
            private static readonly int[] Sizes = { 4, 9, 22, 50 };
            private static readonly double[] Presence = { 0.75, 0.85, 0.9, 0.9 };

            public ScreeField() : base(GroundFamily.Scree) { }

            public override double Cavity => 0.55;

            public override void Eval(double u, double v, out Texel t)
            {
                double h = 0.002 * T.Fbm(u, v, 40, 3, 0.5, 1) + 0.003 * T.Fbm(u, v, 2, 3, 0.5, 2);
                double best = 0, inside = 0;
                uint id = 0;
                for (int k = 0; k < Sizes.Length; k++)
                {
                    double s = Rocks(u, v, Sizes[k], (uint)(3 + k), Presence[k], 0.45, 0.75, 0.5, 0.14, out uint sid, out double sin);
                    if (s > best)
                    {
                        best = s;
                        id = sid;
                        inside = sin;
                    }
                }
                h += best;
                double a = -0.1 + 0.04 * T.Gradient(u, v, 64, 7);
                double tr = 0, tb = 0;
                if (best > 0)
                {
                    double e = Smooth(0, 0.15, inside);
                    a += e * (0.1 + 0.36 * (TileNoise.Unit(id, 40) - 0.5) + 0.05 * T.Gradient(u, v, 160, 8));
                    tr = e * 0.05 * (TileNoise.Unit(id, 41) - 0.5);
                    tb = e * 0.05 * (TileNoise.Unit(id, 42) - 0.5);
                }
                t = new Texel { H = h, A = a, R = tr, B = tb };
            }
        }

        /// <summary>
        /// Layered, jointed rock: beds of random thickness and hardness (hard beds stand out, soft ones are recessed and
        /// crumbly, bedding planes are soft grooves of varying strength), tall blocks with their own fracture planes split
        /// by wandering joints, a rough ridged surface and streaks. Beds run along u.
        /// </summary>
        private sealed class CliffField : Field
        {
            private readonly double[] _top;      // upper edge of bed k, in v; the last is 1
            private readonly double[] _hard, _shade, _tint, _plane;

            public CliffField() : base(GroundFamily.Cliff)
            {
                const int beds = 7;
                var d = new Draw(AddressHash.Of(FamilySeed, 1000));
                _top = new double[beds];
                _hard = new double[beds];
                _shade = new double[beds];
                _tint = new double[beds];
                _plane = new double[beds];
                double sum = 0;
                for (int k = 0; k < beds; k++)
                {
                    _top[k] = sum += d.Range(0.4, 1.6);
                    _hard[k] = d.Uniform();
                    _shade[k] = d.Range(-0.5, 0.5);
                    _tint[k] = d.Range(-0.5, 0.5);
                    _plane[k] = d.Range(0.2, 1);
                }
                for (int k = 0; k < beds; k++) _top[k] /= sum;
                _top[beds - 1] = 1;
            }

            public override double Cavity => 0.5;

            public override void Eval(double u, double v, out Texel t)
            {
                double wv = v + 0.035 * T.Fbm(u, v, 2, 3, 0.5, 1) + 0.004 * T.Gradient(u, v, 16, 2);
                double f = wv - Math.Floor(wv);
                int k = 0;
                while (k < _top.Length - 1 && f >= _top[k]) k++;
                double bottom = k == 0 ? 0 : _top[k - 1], thick = _top[k] - bottom;
                bool nearTop = _top[k] - f < f - bottom;
                double edge = nearTop ? _top[k] - f : f - bottom; // to the nearest bedding plane, tile units
                double strength = _plane[nearTop ? k : (k == 0 ? _top.Length - 1 : k - 1)];
                double tIn = (f - bottom) / thick, hard = _hard[k];
                double bed = 0.01 * hard + 0.005 * hard * 4 * tIn * (1 - tIn);
                double plane = (1 - Smooth(0, 0.004 + 0.01 * (1 - hard), edge)) * strength * (0.6 + 0.4 * T.Gradient(u, v, 10, 3));
                // Tall blocks: cells twice as fine along u, each with its own fracture plane; joints along their borders.
                double bu = 3 * u + 0.06 * T.Gradient(u, v, 6, 4) + 0.01 * T.Gradient(u, v, 40, 15);
                double bv = v + 0.03 * T.Gradient(u, v, 6, 5) + 0.004 * T.Gradient(u, v, 40, 16);
                CellSample c = T.Cellular(bu, bv, 2, 0.9, true, 6);
                double facet = 0.016 * ((TileNoise.Unit(c.Id, 2) - 0.5) * c.Dx + (TileNoise.Unit(c.Id, 3) - 0.5) * c.Dy)
                               + 0.008 * (TileNoise.Unit(c.Id, 4) - 0.5);
                double joint = (1 - Smooth(0, 0.012 + 0.016 * (0.5 + 0.5 * T.Gradient(u, v, 14, 7)), c.Edge))
                               * Smooth(-0.4, 0.1, T.Gradient(u, v, 4, 8));
                double rough = 0.007 * T.Ridged(u, v, 5, 5, 0.55, 9) + 0.003 * (1 - hard) * T.Fbm(u, v, 24, 3, 0.5, 10)
                               + 0.003 * T.Fbm(u, v, 3, 3, 0.5, 11);
                double h = bed + facet - 0.006 * plane - 0.008 * joint + rough;
                double streak = Smooth(0.2, 0.7, T.Gradient(u, v, 24, 2, 12));
                double a = 0.09 * _shade[k] + 0.05 * (TileNoise.Unit(c.Id, 5) - 0.5) - 0.18 * plane - 0.22 * joint - 0.06 * streak
                           + 0.05 * T.Fbm(u, v, 5, 3, 0.5, 13) + 0.03 * T.Gradient(u, v, 128, 14);
                t = new Texel { H = h, A = a, R = 0.03 * _tint[k], B = -0.025 * _tint[k] };
            }
        }

        // ---- maths ----

        /// <summary>A ripple profile over one period (0 = trough): a gentle stoss side up to <paramref name="crest"/>, a steep lee side down.</summary>
        private static double Ripple(double p, double crest)
        {
            double r = p < crest ? p / crest : (1 - p) / (1 - crest);
            return r * r * (3 - 2 * r);
        }

        /// <summary>Smoothstep from <paramref name="e0"/> to <paramref name="e1"/> (either order).</summary>
        internal static double Smooth(double e0, double e1, double x)
        {
            double t = (x - e0) / (e1 - e0);
            if (t <= 0) return 0;
            if (t >= 1) return 1;
            return t * t * (3 - 2 * t);
        }

        internal static double Clamp(double x, double lo, double hi) => x < lo ? lo : (x > hi ? hi : x);

        internal static byte Byte(double v)
        {
            int b = (int)(v * 255 + 0.5);
            return (byte)(b < 0 ? 0 : b > 255 ? 255 : b);
        }

        /// <summary>Mean of an n × n array, summed row by row in order (the same bits whatever the threads did).</summary>
        internal static double Mean(double[] x, int n)
        {
            var rows = new double[n];
            Parallel.For(0, n, j =>
            {
                double s = 0;
                for (int i = 0; i < n; i++) s += x[j * n + i];
                rows[j] = s;
            });
            double total = 0;
            for (int j = 0; j < n; j++) total += rows[j];
            return total / ((double)n * n);
        }

        private static void Range(double[] x, out double lo, out double hi)
        {
            lo = double.MaxValue;
            hi = double.MinValue;
            foreach (double d in x)
            {
                if (d < lo) lo = d;
                if (d > hi) hi = d;
            }
        }

        private static double[] Subsample(double[] x, int step)
        {
            var s = new double[(x.Length + step - 1) / step];
            for (int i = 0, k = 0; i < x.Length; i += step, k++) s[k] = x[i];
            return s;
        }

        /// <summary>Periodic box blur of radius <paramref name="r"/> texels, rows then columns.</summary>
        private static double[] BoxBlur(double[] src, int n, int r)
        {
            var tmp = new double[src.Length];
            var dst = new double[src.Length];
            double k = 1.0 / (2 * r + 1);
            Parallel.For(0, n, j =>
            {
                int row = j * n;
                double s = 0;
                for (int i = -r; i <= r; i++) s += src[row + ((i % n) + n) % n];
                for (int i = 0; i < n; i++)
                {
                    tmp[row + i] = s * k;
                    s += src[row + (i + r + 1) % n] - src[row + ((i - r) % n + n) % n];
                }
            });
            Parallel.For(0, n, i =>
            {
                double s = 0;
                for (int j = -r; j <= r; j++) s += tmp[((j % n) + n) % n * n + i];
                for (int j = 0; j < n; j++)
                {
                    dst[j * n + i] = s * k;
                    s += tmp[(j + r + 1) % n * n + i] - tmp[((j - r) % n + n) % n * n + i];
                }
            });
            return dst;
        }
    }
}
