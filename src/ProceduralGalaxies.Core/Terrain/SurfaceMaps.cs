using System;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;

namespace ProceduralGalaxies.Core.Terrain
{
    /// <summary>
    /// Equirectangular maps of one body for its scaled-space (map view) sphere: colour, height and normals.
    /// Row 0 is the north pole, column 0 is longitude 0, longitude grows eastward with the column.
    /// <para>Body-fixed axes follow Unity/PQS: +Y is the rotation axis (north), longitude 0 is +X, and longitude 90° east is +Z.
    /// M1-VERIFY: KSP's scaled-space UV seam and longitude origin, and the normal-map convention of the stock scaled-planet
    /// shader (tangent space, which channels, DXT5nm swizzle).</para>
    /// <para>Visual only, so the colours need not be bit-identical across machines; the heights are, because they come from
    /// <see cref="TerrainModel"/>. Built on worker threads; the plugin only uploads the bytes.</para>
    /// </summary>
    public sealed class SurfaceMaps
    {
        private SurfaceMaps(int width, int height, float[] heights, byte[] color, byte[] normal)
        {
            Width = width;
            Height = height;
            Heights = heights;
            Color = color;
            Normal = normal;
        }

        /// <summary>Slope exaggeration for the normal map (UNVERIFIED; tune in map view).</summary>
        public const double NormalStrength = 4;

        public int Width { get; }
        public int Height { get; }
        /// <summary>Metres above the datum radius, Width × Height, row-major from the north.</summary>
        public float[] Heights { get; }
        /// <summary>RGBA32, sRGB. Alpha is 255 on land and 0 on sea (KSP scaled shaders read alpha as specular).</summary>
        public byte[] Color { get; }
        /// <summary>RGBA32 tangent-space normals (x east, y north, z up), each component stored as 0.5 + 0.5·n.</summary>
        public byte[] Normal { get; }

        /// <summary>Builds the maps at <paramref name="width"/> × width/2 pixels. Uses all cores.</summary>
        public static SurfaceMaps Build(TerrainModel terrain, Vbid id, KspSurfaceSpec surface, int width)
        {
            if (terrain == null) throw new ArgumentNullException(nameof(terrain));
            if (id == null) throw new ArgumentNullException(nameof(id));
            if (surface == null) throw new ArgumentNullException(nameof(surface));
            if (width < 8 || (width & 1) != 0) throw new ArgumentOutOfRangeException(nameof(width), "Width must be even and at least 8.");
            int w = width, h = width / 2;
            var heights = new float[w * h];
            Parallel.For(0, h, row =>
            {
                double lat = (0.5 - (row + 0.5) / h) * DetMath.Pi;
                double cl = DetMath.Cos(lat), sl = DetMath.Sin(lat);
                for (int col = 0; col < w; col++)
                {
                    double lon = (col + 0.5) / w * DetMath.TwoPi;
                    heights[row * w + col] = (float)terrain.Height(cl * DetMath.Cos(lon), sl, cl * DetMath.Sin(lon));
                }
            });

            var palette = new SurfacePalette(terrain, id, surface);
            var color = new byte[w * h * 4];
            var normal = new byte[w * h * 4];
            double range = Math.Max(1, terrain.ColorHighM - terrain.ColorLowM);
            double pixelM = DetMath.TwoPi * terrain.RadiusM / w; // east-west pixel size at the equator
            Parallel.For(0, h, row =>
            {
                double lat = (0.5 - (row + 0.5) / h) * DetMath.Pi;
                double cosLat = Math.Max(0.1, DetMath.Cos(lat)), sinLat = DetMath.Sin(lat), cl = DetMath.Cos(lat);
                int up = Math.Max(0, row - 1), down = Math.Min(h - 1, row + 1);
                for (int col = 0; col < w; col++)
                {
                    int left = (col + w - 1) % w, right = (col + 1) % w;
                    double hc = heights[row * w + col];
                    double dEast = (heights[row * w + right] - heights[row * w + left]) / (2 * pixelM * cosLat);
                    double dNorth = (heights[up * w + col] - heights[down * w + col]) / ((down - up) * pixelM);
                    // Exaggerated: at map-view pixel sizes (kilometres) real slopes are too shallow to read.
                    double nx = -dEast * NormalStrength, ny = -dNorth * NormalStrength, nz = 1;
                    double len = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                    int i = (row * w + col) * 4;
                    normal[i] = Byte(0.5 + 0.5 * nx / len);
                    normal[i + 1] = Byte(0.5 + 0.5 * ny / len);
                    normal[i + 2] = Byte(0.5 + 0.5 * nz / len);
                    normal[i + 3] = 255;

                    double slope = Math.Sqrt(dEast * dEast + dNorth * dNorth);
                    double n = DetMath.Clamp((hc - terrain.ColorLowM) / range, 0, 1);
                    double lon = (col + 0.5) / w * DetMath.TwoPi;
                    var (r, g, b, land) = palette.Shade(hc, n, slope, lat, col, row, cl * DetMath.Cos(lon), sinLat, cl * DetMath.Sin(lon));
                    color[i] = Byte(r);
                    color[i + 1] = Byte(g);
                    color[i + 2] = Byte(b);
                    color[i + 3] = land ? (byte)255 : (byte)0;
                }
            });
            return new SurfaceMaps(w, h, heights, color, normal);
        }

        private static byte Byte(double v) => (byte)(v <= 0 ? 0 : v >= 1 ? 255 : (int)(v * 255 + 0.5));
    }

    /// <summary>
    /// Surface colours per style, varied by the body's seed and temperature (UNVERIFIED look; tune in game). Used for the
    /// map-view texture and for terrain vertex colours, so both agree. Immutable and thread-safe.
    /// </summary>
    public sealed class SurfacePalette
    {
        private readonly TerrainModel _t;
        private readonly TerrainStyle _style;
        private readonly double[] _low, _high, _rock, _accent;
        private readonly double _capLat;          // |latitude| above which ice caps form, radians (π/2 = none)
        private readonly double _albedo;
        private readonly bool _glow, _vegetation;
        private readonly ulong _seed;

        public SurfacePalette(TerrainModel t, Vbid id, KspSurfaceSpec body)
        {
            if (t == null) throw new ArgumentNullException(nameof(t));
            if (id == null) throw new ArgumentNullException(nameof(id));
            if (body == null) throw new ArgumentNullException(nameof(body));
            _t = t;
            _style = t.Style;
            _seed = TerrainModel.BodySeed(id) + 7;
            var d = new Draw(AddressHash.Combine(_seed, 3));
            int scheme = d.Int(0, 3);
            double tint = d.Range(-0.06, 0.06);
            double temp = body.TemperatureK;
            _albedo = body.Albedo;
            // Ice caps: only under an atmosphere (frost needs one to move water or CO2 poleward); none when warm,
            // wider as the surface cools (UNVERIFIED thresholds). Airless icy bodies are ice all over already.
            bool air = body.HasAir;
            _capLat = !air || t.Style == TerrainStyle.Glacial || t.Style == TerrainStyle.Volcanic || temp > 290 ? DetMath.Pi / 2 : temp < 200 ? DetMath.Pi / 2 * 0.55 : DetMath.Pi / 2 * (0.55 + 0.45 * (temp - 200) / 90);
            _glow = t.Style == TerrainStyle.Volcanic && body.TemperatureK > 700;
            _vegetation = body.HasOxygen;

            double grey = 0.55 + 0.9 * _albedo;
            switch (_style)
            {
                case TerrainStyle.Cratered:
                    _low = Mul(new[] { 0.42 + tint, 0.40, 0.38 - tint }, grey);
                    _high = Mul(new[] { 0.62 + tint, 0.60, 0.57 - tint }, grey);
                    _rock = Mul(new[] { 0.55, 0.53, 0.5 }, grey);
                    _accent = Mul(new[] { 0.75, 0.73, 0.7 }, grey);
                    break;
                case TerrainStyle.IcyCratered:
                    _low = new[] { 0.72, 0.76 + tint, 0.80 };
                    _high = new[] { 0.9, 0.92, 0.95 };
                    _rock = new[] { 0.62, 0.66, 0.72 };
                    _accent = scheme < 2 ? new[] { 0.55, 0.38, 0.28 } : new[] { 0.45, 0.42, 0.55 }; // lineae
                    break;
                case TerrainStyle.Glacial:
                    _low = scheme == 0 ? new[] { 0.78, 0.62, 0.52 } : new[] { 0.82, 0.86, 0.9 }; // tholin lowlands or clean ice
                    _high = new[] { 0.93, 0.94, 0.96 };
                    _rock = new[] { 0.6, 0.66, 0.75 };
                    _accent = new[] { 0.7, 0.8, 0.9 };
                    break;
                case TerrainStyle.Volcanic:
                    _low = new[] { 0.16, 0.13, 0.12 };
                    _high = new[] { 0.32, 0.29, 0.27 };
                    _rock = new[] { 0.22, 0.2, 0.2 };
                    _accent = new[] { 1.0, 0.42, 0.1 }; // lava
                    break;
                default: // Weathered, Oceanic
                    double[][] lands =
                    {
                        new[] { 0.62, 0.32, 0.2 },  // rust
                        new[] { 0.7, 0.55, 0.35 },  // ochre
                        new[] { 0.5, 0.47, 0.42 },  // grey-brown
                        new[] { 0.55, 0.42, 0.45 }, // mauve
                    };
                    _low = Add(lands[scheme], tint);
                    _high = Mul(_low, 0.75);
                    _rock = new[] { 0.42, 0.38, 0.35 };
                    _accent = _vegetation ? new[] { 0.22, 0.42, 0.18 } : Mul(_low, 1.15);
                    break;
            }
        }

        /// <summary>Colour at one surface point (unit direction, height in metres), for terrain vertices: no slope term.</summary>
        public (double r, double g, double b, bool land) ShadeAt(double heightM, double x, double y, double z)
        {
            double n = DetMath.Clamp((heightM - _t.ColorLowM) / Math.Max(1, _t.ColorHighM - _t.ColorLowM), 0, 1);
            double lat = DetMath.Atan2(y, DetMath.Sqrt(x * x + z * z));
            // Per-vertex jitter from the direction, standing in for the texture's per-pixel-block jitter.
            int col = (int)DetMath.Floor((x + 1) * 512), row = (int)DetMath.Floor((y + 1) * 512) ^ (int)DetMath.Floor((z + 1) * 512);
            return Shade(heightM, n, 0, lat, col, row, x, y, z);
        }

        internal (double r, double g, double b, bool land) Shade(double heightM, double n, double slope, double lat, int col, int row,
            double x, double y, double z)
        {
            // Large light and dark regions that ignore height (maria, Martian dark plains, tholin patches).
            double region = Noise.Fbm(_seed + 5, x * 1.6, y * 1.6, z * 1.6, 4);
            double dark = DetMath.Clamp(region * 2.2, -1, 1);
            double absLat = lat < 0 ? -lat : lat;
            // Small colour variation so plains are not flat; cheap hash noise per pixel block.
            double v = Noise.Unit(Noise.Hash(_seed, col >> 2, row >> 2, 0)) * 0.06 - 0.03;
            bool cap = absLat > _capLat + v * 0.5;

            if (_t.HasOcean && heightM < 0)
            {
                double depth = Math.Min(1, -heightM / Math.Max(1, -_t.MinHeightM));
                if (cap) return (0.82, 0.88, 0.94, false); // frozen sea
                return (Lerp(0.12, 0.03, depth), Lerp(0.42, 0.12, depth), Lerp(0.55, 0.32, depth), false);
            }

            double[] c;
            double rough = Math.Min(1, slope * 3);
            switch (_style)
            {
                case TerrainStyle.Oceanic:
                    {
                        double above = heightM / Math.Max(1, _t.MaxHeightM);
                        if (above < 0.02) c = new[] { 0.76, 0.7, 0.52 }; // beaches
                        else if (_vegetation && above < 0.45) c = Mix(_accent, _low, above / 0.45);
                        else c = Mix(_low, _rock, Math.Min(1, (above - 0.2) / 0.5));
                        if (above > 0.75) c = Mix(c, new[] { 0.92, 0.93, 0.95 }, Math.Min(1, (above - 0.75) / 0.15)); // snow
                        break;
                    }
                case TerrainStyle.Volcanic:
                    c = Mix(_low, _high, n);
                    // Lava fills the low plains of the dark regions, not crater floors.
                    if (_glow && dark < -0.25 && n < 0.45) c = Mix(_accent, c, DetMath.Clamp((n - 0.15) / 0.3 + (dark + 0.25), 0, 1));
                    break;
                case TerrainStyle.IcyCratered:
                    c = Mix(_low, _high, n);
                    // Cracks: the accent colour along narrow bands of a ridged pattern.
                    double crack = Noise.Ridged(_seed + 9, x * 5, y * 5, z * 5, 3);
                    if (crack > 0.82) c = Mix(c, _accent, DetMath.Clamp((crack - 0.82) / 0.1, 0, 0.8));
                    c = Mix(c, _rock, rough * 0.4);
                    break;
                default:
                    c = Mix(_low, _high, n);
                    c = Mix(c, _rock, rough * 0.5);
                    break;
            }
            if (_style != TerrainStyle.Oceanic)
                c = dark < 0 ? Mix(c, Mul(c, 0.62), -dark) : Mix(c, Mul(c, 1.12), dark * 0.6);
            if (cap && _style != TerrainStyle.Volcanic) c = Mix(c, new[] { 0.93, 0.95, 0.97 }, 0.85);
            return (c[0] + v, c[1] + v, c[2] + v, true);
        }

        private static double Lerp(double a, double b, double t) => a + (b - a) * t;
        private static double[] Mix(double[] a, double[] b, double t)
        {
            t = t < 0 ? 0 : t > 1 ? 1 : t;
            return new[] { Lerp(a[0], b[0], t), Lerp(a[1], b[1], t), Lerp(a[2], b[2], t) };
        }
        private static double[] Mul(double[] a, double k) => new[] { a[0] * k, a[1] * k, a[2] * k };
        private static double[] Add(double[] a, double k) => new[] { a[0] + k, a[1], a[2] - k };
    }
}
