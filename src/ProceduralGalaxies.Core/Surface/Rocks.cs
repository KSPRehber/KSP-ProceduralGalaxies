using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Noise;

namespace ProceduralGalaxies.Core.Surface
{
    /// <summary>The three size classes of a rock field, each drawn to its own distance (<see cref="Rocks.RangeM"/>).</summary>
    public enum RockClass
    {
        /// <summary>Fist- to football-sized stones, 0.1–0.4 m across.</summary>
        Cobble = 0,
        /// <summary>Rocks 0.4–1.2 m across.</summary>
        Rock = 1,
        /// <summary>Boulders 1.2–3 m across.</summary>
        Boulder = 2,
    }

    /// <summary>The rock shapes; each comes in <see cref="Rocks.VariantsPerShape"/> variants.</summary>
    public enum RockShape
    {
        /// <summary>A blocky boulder: flat broken faces meeting at hard edges.</summary>
        Angular = 0,
        /// <summary>A flat slab, about a third as tall as it is wide, with a broken top.</summary>
        Slab = 1,
        /// <summary>A rounded cobble, smooth with one or two worn flats.</summary>
        Rounded = 2,
    }

    /// <summary>
    /// A rock mesh in metres, y up, the ground at y = 0 (the buried part is below it). Its longest horizontal extent is
    /// 1 m, so an instance's scale is the rock's size in metres.
    /// </summary>
    public sealed class RockMesh
    {
        public RockMesh(float[] positions, float[] normals, float[] shades, int[] triangles, double heightM, double buriedM)
        {
            Positions = positions;
            Normals = normals;
            Shades = shades;
            Triangles = triangles;
            HeightM = heightM;
            BuriedM = buriedM;
        }

        /// <summary>x, y, z per vertex.</summary>
        public float[] Positions { get; }

        /// <summary>x, y, z per vertex: smooth across gentle bends, split at sharp edges.</summary>
        public float[] Normals { get; }

        /// <summary>Brightness per vertex (about 0.6–1.05): darker near the ground and in hollows.</summary>
        public float[] Shades { get; }

        public int[] Triangles { get; }

        /// <summary>Height of the top above the ground (unit mesh).</summary>
        public double HeightM { get; }

        /// <summary>Depth of the lowest point below the ground before the hidden bottom was cut away (unit mesh).</summary>
        public double BuriedM { get; }

        public int VertexCount => Positions.Length / 3;

        public int TriangleCount => Triangles.Length / 3;
    }

    /// <summary>
    /// Where the rock fields lie (looks phase B5 step 7): a smooth, low-frequency field over the planet, 0 on clear ground
    /// and 1 in a dense field. Features are a few hundred metres across (three octaves from <see cref="FieldScaleM"/>
    /// down), and a slower regional term makes some districts rockier than others. About 30 % of the ground is dense
    /// field (0.75 or more), about 17 % is the sparse ground around it, and the rest is clear (<c>RockTests</c> checks
    /// the shares).
    /// <para>Immutable and thread-safe; only <c>+ − × ÷</c>, floor and sqrt (<see cref="GradientNoise3"/>), so it is
    /// deterministic like the rest of Core, though nothing in it is saved.</para>
    /// </summary>
    public sealed class RockField
    {
        /// <summary>Size of the largest field features, metres.</summary>
        public const double FieldScaleM = 600;

        /// <summary>Size of the regional variation, metres.</summary>
        public const double RegionScaleM = 3200;

        // Streams on the surface seed (cosmetic, next to GroundLook's 40).
        private const ulong FieldStream = 41, RegionStream = 42;

        // The noise value where the sparse edge starts and where the dense field is full. The raw value has mean 0 and a
        // spread of about 0.19; these put about 30 % of the ground at 0.75 or more and about 17 % between 0.05 and 0.75.
        private const double Edge = -0.01, Full = 0.15;

        private readonly GradientNoise3 _field, _region;

        public RockField(ulong surfaceSeed)
        {
            _field = new GradientNoise3(AddressHash.Combine(surfaceSeed, FieldStream));
            _region = new GradientNoise3(AddressHash.Combine(surfaceSeed, RegionStream));
        }

        /// <summary>The raw noise value at a planet point (metres from the centre, planet axes); for tests.</summary>
        public double Raw(double x, double y, double z)
        {
            double f = 1 / FieldScaleM, r = 1 / RegionScaleM;
            return _field.Fbm(x * f, y * f, z * f, 3, 2, 0.5) + 0.3 * _region.Sample(x * r + 17.3, y * r + 5.1, z * r + 11.7);
        }

        /// <summary>How much of a dense field covers a planet point (metres from the centre, planet axes), 0–1.</summary>
        public double At(double x, double y, double z) => Rocks.Smooth01((Raw(x, y, z) - Edge) / (Full - Edge));
    }

    /// <summary>
    /// Rock fields (looks phase B5 step 7): rocks from fist-sized to car-sized, drawn instanced around the camera on the
    /// finest terrain, partly buried, coloured from the ground under them. Core makes the rock meshes, says where the
    /// fields are (<see cref="RockField"/>), how dense each class is on each kind of ground and slope, and how big each
    /// rock is; the plugin places rocks on the drawn surface (<c>PGRockMod</c>).
    /// <list type="bullet">
    /// <item>Sizes follow a power law: the number of rocks wider than D falls as 1/D² (<see cref="PowerK"/>), so for each
    /// boulder there are about ten rocks and a hundred and fifty cobbles.</item>
    /// <item>A rock is drawn to about 200 times its size (<see cref="DrawRangeM"/>), so small ones go first and every
    /// size leaves at about the same few pixels; the classes stop at 80, 250 and 600 m.</item>
    /// </list>
    /// Cosmetic: nothing here is saved and nothing feeds the golden file, but it is deterministic like the rest of Core
    /// (<see cref="Draw"/>, <see cref="DetMath"/>).
    /// </summary>
    public static class Rocks
    {
        /// <summary>Bump when the meshes, sizes, densities or the field change.</summary>
        public const int Version = 1;

        public const int Classes = 3;
        public const int Shapes = 3;
        public const int VariantsPerShape = 3;

        /// <summary>Meshes per class: every shape and variant.</summary>
        public const int MeshesPerClass = Shapes * VariantsPerShape;

        /// <summary>Size range of all rocks, metres across.</summary>
        public const double MinSizeM = 0.1, MaxSizeM = 3.0;

        /// <summary>
        /// Rocks wider than D per square metre in a full field on the rockiest ground: <c>PowerK / D²</c>. Taste: about one
        /// cobble per 2.7 m², one rock per 45 m² and one boulder per 430 m² on flat ground.
        /// </summary>
        public const double PowerK = 0.004;

        /// <summary>Drawn distance per metre of rock size (<see cref="DrawRangeM"/>).</summary>
        public const double RangePerM = 200;

        /// <summary>Share of the field's density left on clear ground: a lone rock here and there.</summary>
        public const double ClearShare = 0.03;

        /// <summary>Smallest size of a class, metres.</summary>
        public static double ClassMinM(RockClass c) => c == RockClass.Cobble ? 0.1 : c == RockClass.Rock ? 0.4 : 1.2;

        /// <summary>Largest size of a class, metres.</summary>
        public static double ClassMaxM(RockClass c) => c == RockClass.Cobble ? 0.4 : c == RockClass.Rock ? 1.2 : 3.0;

        /// <summary>Where a class splits into its smaller and larger half (the geometric middle), metres.</summary>
        public static double ClassSplitM(RockClass c) => DetMath.Sqrt(ClassMinM(c) * ClassMaxM(c));

        /// <summary>The farthest a rock of the class is drawn, metres.</summary>
        public static double RangeM(RockClass c) => c == RockClass.Cobble ? 80 : c == RockClass.Rock ? 250 : 600;

        /// <summary>
        /// The distance a rock of <paramref name="sizeM"/> is drawn to: <see cref="RangePerM"/> times its size, within its
        /// class range and never under 30 m. The shader fades it out over the last 30 %.
        /// </summary>
        public static double DrawRangeM(RockClass c, double sizeM) => DetMath.Clamp(RangePerM * sizeM, 30, RangeM(c));

        /// <summary>Side of the plugin's build cells for a class, metres: about one cell per few rocks of the class.</summary>
        public static double CellM(RockClass c) => c == RockClass.Cobble ? 12 : c == RockClass.Rock ? 32 : 64;

        /// <summary>Geodesic frequency of a class's meshes: 180 triangles for cobbles, 320 for the rest (before the hidden bottom is cut).</summary>
        public static int MeshDetail(RockClass c) => c == RockClass.Cobble ? 3 : 4;

        /// <summary>Rocks of a class per square metre in a full field on the rockiest ground, on flat land.</summary>
        public static double PeakDensity(RockClass c)
        {
            double a = ClassMinM(c), b = ClassMaxM(c);
            return PowerK * (1 / (a * a) - 1 / (b * b));
        }

        /// <summary>
        /// A rock size in the class from a uniform draw <paramref name="u"/> (0–1): the inverse of the 1/D² law, so small
        /// sizes are far commoner. Only <c>÷</c> and sqrt.
        /// </summary>
        public static double Size(RockClass c, double u)
        {
            double lo = ClassMinM(c), hi = ClassMaxM(c);
            double a = 1 / (lo * lo), b = 1 / (hi * hi);
            u = DetMath.Clamp(u, 0, 1);
            return DetMath.Clamp(1 / DetMath.Sqrt(a - u * (a - b)), lo, hi);
        }

        /// <summary>
        /// How rocky a ground family is, 0–1 (taste): rubble, basalt and regolith the most; dust and soil some; soot and
        /// crust few; sand, ice, frost and snow none or nearly none.
        /// </summary>
        public static double FamilyWeight(GroundFamily family)
        {
            switch (family)
            {
                case GroundFamily.Regolith: return 1.0;
                case GroundFamily.Basalt: return 1.0;
                case GroundFamily.Scree: return 1.0;
                case GroundFamily.Cliff: return 0.85;
                case GroundFamily.RustDust: return 0.6;
                case GroundFamily.Soil: return 0.45;
                case GroundFamily.CarbonSoot: return 0.25;
                case GroundFamily.SulfurCrust: return 0.2;
                case GroundFamily.WaterIce: return 0.04;
                case GroundFamily.NitrogenFrost: return 0.02;
                case GroundFamily.Sand: return 0;
                case GroundFamily.Snow: return 0;
                default: throw new ArgumentOutOfRangeException(nameof(family));
            }
        }

        /// <summary>
        /// How rocky the ground is where the ground shader draws height band <paramref name="band"/> (vertex alpha, 0–1)
        /// on <paramref name="slope"/> (1 − cos of the slope angle): the families' weights blended as the shader blends
        /// the families (its default band and steep limits), so the density has no edge along a height contour.
        /// </summary>
        public static double GroundWeight(GroundLook look, double band, double slope) => GroundWeight(look, band, slope, default);

        /// <summary>
        /// As above, with the ground map's material weights moved to their families as the ground shader moves them
        /// (texture plan step 4): rock raises the steep family's share, and fines, crust and frost take their share of the
        /// flat ground to the slots <see cref="GroundLook.FinesSlot"/>, <see cref="GroundLook.CrustSlot"/> and
        /// <see cref="GroundLook.FrostSlot"/> name. A default <paramref name="material"/> gives the plain band and slope weight.
        /// </summary>
        public static double GroundWeight(GroundLook look, double band, double slope, GroundMaterial material)
        {
            if (look == null) throw new ArgumentNullException(nameof(look));
            double wLow = 1 - Smooth01((band - 0.25) / 0.16);
            double wHigh = Smooth01((band - 0.58) / 0.16);
            double wMid = DetMath.Clamp(1 - wLow - wHigh, 0, 1);
            double wSteep = Math.Max(Smooth01((slope - 0.12) / 0.18), material.Rock);
            var slots = new double[3];
            AddSlot(slots, look.FinesSlot, material.Fines);
            AddSlot(slots, look.CrustSlot, material.Crust);
            AddSlot(slots, look.FrostSlot, material.Frost);
            double sum = slots[0] + slots[1] + slots[2];
            if (sum > 0)
            {
                double k = Math.Min(1, sum);
                wLow = wLow * (1 - k) + slots[0] / sum * k;
                wMid = wMid * (1 - k) + slots[1] / sum * k;
                wHigh = wHigh * (1 - k) + slots[2] / sum * k;
            }
            double flat = wLow * FamilyWeight(look.Low) + wMid * FamilyWeight(look.Mid) + wHigh * FamilyWeight(look.High);
            return (1 - wSteep) * flat + wSteep * FamilyWeight(look.Steep);
        }

        private static void AddSlot(double[] slots, int slot, double weight)
        {
            if (slot >= 0 && weight > 0) slots[slot] += weight;
        }

        /// <summary>
        /// The biome's share of rocks (taste), from one terrain-field sample: none in water, on dune fields or lava lakes;
        /// blocks on fresh crater rays, talus under mesas and canyon walls, more in craters and mountains, fewer on basin
        /// floors and shores.
        /// </summary>
        public static double BiomeWeight(BiomeCategory biome)
        {
            switch (biome)
            {
                case BiomeCategory.Water: return 0;
                case BiomeCategory.Dunes: return 0;
                case BiomeCategory.LavaLake: return 0;
                case BiomeCategory.Shores: return 0.4;
                case BiomeCategory.Poles: return 0.6;
                case BiomeCategory.Basins: return 0.75;
                case BiomeCategory.Vents: return 0.8;
                case BiomeCategory.Volcanoes: return 1.1;
                case BiomeCategory.Mountains: return 1.2;
                case BiomeCategory.Craters: return 1.25;
                case BiomeCategory.Canyons: return 1.25;
                case BiomeCategory.Mesas: return 1.3;
                case BiomeCategory.Rays: return 1.6;
                default: return 1.0; // lowlands, midlands, highlands, rift floors
            }
        }

        /// <summary>
        /// How much rougher than flat ground a spot is, 0–1, from its slope (1 − cos of the angle, as the ground shader
        /// measures it) and its bulge (how far it stands above its four neighbours, per metre of grid spacing: crater rims
        /// and crests are positive). Talus lies on slopes of about 20–40°; faces steeper than about 50° shed their rocks.
        /// </summary>
        public static double Roughness(double slope, double bulge)
        {
            double onSlope = Smooth01((slope - 0.06) / 0.14);
            double rim = Smooth01((bulge - 0.01) / 0.05);
            return Math.Max(onSlope, rim) * (1 - Shed(slope));
        }

        /// <summary>
        /// Rocks of class <paramref name="c"/> per square metre at a spot: the class's peak density times the ground's
        /// weight (<see cref="GroundWeight(GroundLook, double, double)"/>), the biome's (<see cref="BiomeWeight"/>), the field there
        /// (<see cref="RockField.At"/>, 0–1) and the lie of the land. Rough ground is rocky even outside the fields and
        /// carries more rocks inside them; steep faces carry few. Cheap: the plugin calls it once per build cell.
        /// </summary>
        public static double Density(RockClass c, double ground, double biome, double field, double slope, double bulge)
        {
            if (!(ground > 0) || !(biome > 0)) return 0;
            double rough = Roughness(slope, bulge);
            double f = 1 - (1 - DetMath.Clamp(field, 0, 1)) * (1 - 0.6 * rough);
            double fieldShare = ClearShare + (1 - ClearShare) * f * DetMath.Sqrt(f);
            double lie = (1 + 0.7 * rough) * (1 - 0.8 * Shed(slope));
            return PeakDensity(c) * ground * biome * fieldShare * lie;
        }

        /// <summary>
        /// The mesh (index <c>shape × VariantsPerShape + variant</c>) for a rock of class <paramref name="c"/>, from a
        /// uniform draw: cobbles are mostly rounded, boulders mostly angular, slabs in every class.
        /// </summary>
        public static int PickMesh(RockClass c, double u)
        {
            double angular = c == RockClass.Cobble ? 0.3 : c == RockClass.Rock ? 0.5 : 0.6;
            double slab = c == RockClass.Cobble ? 0.2 : 0.25;
            u = DetMath.Clamp(u, 0, 0.999999);
            RockShape shape;
            double r;
            if (u < angular) { shape = RockShape.Angular; r = u / angular; }
            else if (u < angular + slab) { shape = RockShape.Slab; r = (u - angular) / slab; }
            else { shape = RockShape.Rounded; r = (u - angular - slab) / (1 - angular - slab); }
            int variant = Math.Min(VariantsPerShape - 1, (int)(r * VariantsPerShape));
            return (int)shape * VariantsPerShape + variant;
        }

        // ---- meshes ----

        /// <summary>
        /// The mesh of <paramref name="shape"/>, variant <paramref name="variant"/>, at geodesic frequency
        /// <paramref name="frequency"/> (2–6; <see cref="MeshDetail"/>). A geodesic sphere, pushed in and out by noise,
        /// stretched to the shape, broken by flat cuts, sunk 20–40 % of its height into the ground; the part that can never
        /// show (more than 5 % of its width below the ground) is cut away. Normals are smooth across gentle bends and split
        /// where faces meet sharply, so cut faces read as broken rock. The same shape and variant give the same rock at
        /// every frequency, only finer.
        /// </summary>
        public static RockMesh Build(RockShape shape, int variant, int frequency)
        {
            if (frequency < 2 || frequency > 6) throw new ArgumentOutOfRangeException(nameof(frequency));
            ulong seed = AddressHash.Combine(AddressHash.Combine(AddressHash.Combine(0x80C4F1E1D5UL, (long)shape), variant), Version);
            var d = new Draw(seed);
            Geodesic(frequency, out double[] p, out int[] tri);
            int n = p.Length / 3;

            // Fixed draw order: proportions, noise, cuts, sink.
            double sx, sy, sz, amp, smoothDeg;
            int cuts;
            switch (shape)
            {
                case RockShape.Angular:
                    sx = 1; sy = d.Range(0.6, 0.85); sz = d.Range(0.7, 0.95); amp = 0.14; cuts = 8 + d.Int(0, 3); smoothDeg = 30;
                    break;
                case RockShape.Slab:
                    sx = 1; sy = d.Range(0.3, 0.42); sz = d.Range(0.65, 0.9); amp = 0.1; cuts = 5 + d.Int(0, 2); smoothDeg = 32;
                    break;
                default:
                    sx = 1; sy = d.Range(0.55, 0.75); sz = d.Range(0.75, 0.95); amp = 0.13; cuts = 1 + d.Int(0, 1); smoothDeg = 70;
                    break;
            }
            var noise = new GradientNoise3(AddressHash.Combine(seed, 1));
            var fine = new GradientNoise3(AddressHash.Combine(seed, 2));
            double nf = d.Range(1.1, 1.7), ox = d.Range(0, 50), oy = d.Range(0, 50), oz = d.Range(0, 50);
            for (int i = 0; i < n; i++)
            {
                double x = p[3 * i], y = p[3 * i + 1], z = p[3 * i + 2];
                double r = 1 + amp * noise.Fbm(x * nf + ox, y * nf + oy, z * nf + oz, 3, 2, 0.5);
                p[3 * i] = x * r * sx;
                p[3 * i + 1] = y * r * sy;
                p[3 * i + 2] = z * r * sz;
            }

            // Flat cuts: every point beyond a plane is pushed back onto it. Planes face mostly sideways and up (the bottom
            // is buried); a slab's first cut is its nearly level top.
            for (int k = 0; k < cuts; k++)
            {
                double cx, cy, cz;
                if (shape == RockShape.Slab && k == 0)
                {
                    cx = d.Range(-0.15, 0.15); cy = 1; cz = d.Range(-0.15, 0.15);
                }
                else
                {
                    double a = d.Uniform() * DetMath.TwoPi;
                    double up = shape == RockShape.Slab ? d.Range(-0.2, 0.35) : d.Range(-0.25, 0.9);
                    double side = DetMath.Sqrt(Math.Max(0, 1 - up * up));
                    cx = side * DetMath.Cos(a); cy = up; cz = side * DetMath.Sin(a);
                }
                double len = DetMath.Sqrt(cx * cx + cy * cy + cz * cz);
                cx /= len; cy /= len; cz /= len;
                double depth = shape == RockShape.Rounded ? d.Range(0.84, 0.93)
                    : shape == RockShape.Slab && k == 0 ? d.Range(0.55, 0.7) : d.Range(0.58, 0.84);
                double support = 0;
                for (int i = 0; i < n; i++) support = Math.Max(support, p[3 * i] * cx + p[3 * i + 1] * cy + p[3 * i + 2] * cz);
                double cut = depth * support;
                for (int i = 0; i < n; i++)
                {
                    double over = p[3 * i] * cx + p[3 * i + 1] * cy + p[3 * i + 2] * cz - cut;
                    if (over <= 0) continue;
                    p[3 * i] -= over * cx;
                    p[3 * i + 1] -= over * cy;
                    p[3 * i + 2] -= over * cz;
                }
            }

            // Fine relief, so cut faces are not glassy.
            double ff = 5.5;
            for (int i = 0; i < n; i++)
            {
                double x = p[3 * i], y = p[3 * i + 1], z = p[3 * i + 2];
                double r = DetMath.Sqrt(x * x + y * y + z * z);
                if (r <= 0) continue;
                double k = 1 + 0.018 * fine.Sample(x * ff + 3.7, y * ff + 1.9, z * ff + 8.3) / r;
                p[3 * i] = x * k;
                p[3 * i + 1] = y * k;
                p[3 * i + 2] = z * k;
            }

            // Wind every triangle so Cross(b − a, c − a) points away from the centre (Unity draws that side), while the
            // rock is still star-shaped about the origin.
            for (int t = 0; t < tri.Length; t += 3)
            {
                int a = tri[t], b = tri[t + 1], c = tri[t + 2];
                Normal(p, a, b, c, out double nx, out double ny, out double nz);
                double fx = p[3 * a] + p[3 * b] + p[3 * c], fy = p[3 * a + 1] + p[3 * b + 1] + p[3 * c + 1], fz = p[3 * a + 2] + p[3 * b + 2] + p[3 * c + 2];
                if (nx * fx + ny * fy + nz * fz < 0) { tri[t + 1] = c; tri[t + 2] = b; }
            }

            // Unit footprint (longest horizontal extent 1 m), centred, sunk.
            double minX = double.MaxValue, maxX = double.MinValue, minY = double.MaxValue, maxY = double.MinValue, minZ = double.MaxValue, maxZ = double.MinValue;
            for (int i = 0; i < n; i++)
            {
                minX = Math.Min(minX, p[3 * i]); maxX = Math.Max(maxX, p[3 * i]);
                minY = Math.Min(minY, p[3 * i + 1]); maxY = Math.Max(maxY, p[3 * i + 1]);
                minZ = Math.Min(minZ, p[3 * i + 2]); maxZ = Math.Max(maxZ, p[3 * i + 2]);
            }
            double scale = 1 / Math.Max(maxX - minX, maxZ - minZ);
            double sink = d.Range(0.2, 0.4);
            double height = (maxY - minY) * scale;
            double midX = 0.5 * (minX + maxX), midZ = 0.5 * (minZ + maxZ), ground = minY + sink * (maxY - minY);
            for (int i = 0; i < n; i++)
            {
                p[3 * i] = (p[3 * i] - midX) * scale;
                p[3 * i + 1] = (p[3 * i + 1] - ground) * scale;
                p[3 * i + 2] = (p[3 * i + 2] - midZ) * scale;
            }

            // Drop what can never show: triangles wholly more than 5 cm (per metre of rock) below the ground.
            var kept = new List<int>(tri.Length);
            for (int t = 0; t < tri.Length; t += 3)
                if (p[3 * tri[t] + 1] > -0.05 || p[3 * tri[t + 1] + 1] > -0.05 || p[3 * tri[t + 2] + 1] > -0.05)
                {
                    kept.Add(tri[t]); kept.Add(tri[t + 1]); kept.Add(tri[t + 2]);
                }

            var mesh = Shade(p, kept, smoothDeg, (1 - sink) * height, fine);
            return new RockMesh(mesh.Pos, mesh.Nrm, mesh.Shade, mesh.Tri, (1 - sink) * height, sink * height);
        }

        private sealed class Built
        {
            public float[] Pos = Array.Empty<float>(), Nrm = Array.Empty<float>(), Shade = Array.Empty<float>();
            public int[] Tri = Array.Empty<int>();
        }

        /// <summary>
        /// Vertex normals with a smoothing angle: each corner averages the area-weighted normals of the faces around its
        /// vertex that bend less than <paramref name="smoothDeg"/> from its own face; corners of one vertex with the same
        /// normal share a vertex, others split it (a hard edge). Brightness darkens toward the ground and in hollows.
        /// </summary>
        private static Built Shade(double[] p, List<int> tri, double smoothDeg, double top, GradientNoise3 fine)
        {
            int faces = tri.Count / 3;
            var fn = new double[faces * 3];
            var area = new double[faces];
            var around = new List<int>[p.Length / 3];
            for (int f = 0; f < faces; f++)
            {
                int a = tri[3 * f], b = tri[3 * f + 1], c = tri[3 * f + 2];
                Normal(p, a, b, c, out double nx, out double ny, out double nz);
                double len = DetMath.Sqrt(nx * nx + ny * ny + nz * nz);
                area[f] = 0.5 * len;
                if (len > 0) { nx /= len; ny /= len; nz /= len; }
                fn[3 * f] = nx; fn[3 * f + 1] = ny; fn[3 * f + 2] = nz;
                foreach (int v in new[] { a, b, c }) (around[v] ??= new List<int>(6)).Add(f);
            }
            double cosLimit = DetMath.Cos(smoothDeg * DetMath.Pi / 180);

            // Concavity per vertex: how far it lies inside the mean of its neighbours' positions (hollows darken).
            var hollow = new double[p.Length / 3];
            for (int v = 0; v < hollow.Length; v++)
            {
                if (around[v] == null) continue;
                double mx = 0, my = 0, mz = 0, nx = 0, ny = 0, nz = 0;
                int count = 0;
                foreach (int f in around[v])
                    for (int k = 0; k < 3; k++)
                    {
                        int w = tri[3 * f + k];
                        if (w == v) continue;
                        mx += p[3 * w]; my += p[3 * w + 1]; mz += p[3 * w + 2];
                        count++;
                    }
                foreach (int f in around[v]) { nx += area[f] * fn[3 * f]; ny += area[f] * fn[3 * f + 1]; nz += area[f] * fn[3 * f + 2]; }
                double nl = DetMath.Sqrt(nx * nx + ny * ny + nz * nz);
                if (count == 0 || nl <= 0) continue;
                double dx = p[3 * v] - mx / count, dy = p[3 * v + 1] - my / count, dz = p[3 * v + 2] - mz / count;
                hollow[v] = -(dx * nx + dy * ny + dz * nz) / nl; // positive in a hollow
            }

            var pos = new List<float>(tri.Count * 3);
            var nrm = new List<float>(tri.Count * 3);
            var shade = new List<float>(tri.Count);
            var outTri = new int[tri.Count];
            var made = new Dictionary<int, List<int>>(); // source vertex -> output vertices made from it
            for (int f = 0; f < faces; f++)
            {
                for (int k = 0; k < 3; k++)
                {
                    int v = tri[3 * f + k];
                    double sx = 0, sy = 0, sz = 0;
                    foreach (int g in around[v])
                    {
                        double dot = fn[3 * f] * fn[3 * g] + fn[3 * f + 1] * fn[3 * g + 1] + fn[3 * f + 2] * fn[3 * g + 2];
                        if (dot < cosLimit) continue;
                        sx += area[g] * fn[3 * g]; sy += area[g] * fn[3 * g + 1]; sz += area[g] * fn[3 * g + 2];
                    }
                    double sl = DetMath.Sqrt(sx * sx + sy * sy + sz * sz);
                    if (sl > 0) { sx /= sl; sy /= sl; sz /= sl; }
                    else { sx = fn[3 * f]; sy = fn[3 * f + 1]; sz = fn[3 * f + 2]; }
                    if (!made.TryGetValue(v, out List<int>? list)) made[v] = list = new List<int>(2);
                    int found = -1;
                    foreach (int o in list)
                        if (nrm[3 * o] * sx + nrm[3 * o + 1] * sy + nrm[3 * o + 2] * sz > 0.9995) { found = o; break; }
                    if (found < 0)
                    {
                        found = pos.Count / 3;
                        pos.Add((float)p[3 * v]); pos.Add((float)p[3 * v + 1]); pos.Add((float)p[3 * v + 2]);
                        nrm.Add((float)sx); nrm.Add((float)sy); nrm.Add((float)sz);
                        double y = p[3 * v + 1];
                        double low = top > 0 ? Smooth01((y + 0.02) / (0.55 * top)) : 1;
                        double s = 0.72 + 0.28 * low - 2.5 * Math.Max(0, hollow[v]) + 0.05 * fine.Sample(p[3 * v] * 9 + 1.1, y * 9 + 2.3, p[3 * v + 2] * 9 + 4.7);
                        shade.Add((float)DetMath.Clamp(s, 0.6, 1.05));
                        list.Add(found);
                    }
                    outTri[3 * f + k] = found;
                }
            }
            return new Built { Pos = pos.ToArray(), Nrm = nrm.ToArray(), Shade = shade.ToArray(), Tri = outTri };
        }

        private static void Normal(double[] p, int a, int b, int c, out double nx, out double ny, out double nz)
        {
            double ux = p[3 * b] - p[3 * a], uy = p[3 * b + 1] - p[3 * a + 1], uz = p[3 * b + 2] - p[3 * a + 2];
            double vx = p[3 * c] - p[3 * a], vy = p[3 * c + 1] - p[3 * a + 1], vz = p[3 * c + 2] - p[3 * a + 2];
            nx = uy * vz - uz * vy;
            ny = uz * vx - ux * vz;
            nz = ux * vy - uy * vx;
        }

        // The icosahedron (as Pebbles'): 12 corners, 20 faces.
        private static readonly int[] IcoFaces =
        {
            0, 11, 5, 0, 5, 1, 0, 1, 7, 0, 7, 10, 0, 10, 11, 1, 5, 9, 5, 11, 4, 11, 10, 2, 10, 7, 6, 7, 1, 8,
            3, 9, 4, 3, 4, 2, 3, 2, 6, 3, 6, 8, 3, 8, 9, 4, 9, 5, 2, 4, 11, 6, 2, 10, 8, 6, 7, 9, 8, 1,
        };

        /// <summary>
        /// A geodesic unit sphere: every icosahedron face split into <paramref name="f"/>² triangles, points pushed out to
        /// the sphere. 10 f² + 2 vertices, 20 f² triangles; points on shared edges are made once (keyed by the corners
        /// and weights that make them).
        /// </summary>
        private static void Geodesic(int f, out double[] points, out int[] triangles)
        {
            double t = (1 + DetMath.Sqrt(5)) / 2;
            double[] ico =
            {
                -1, t, 0, 1, t, 0, -1, -t, 0, 1, -t, 0, 0, -1, t, 0, 1, t, 0, -1, -t, 0, 1, -t, t, 0, -1, t, 0, 1, -t, 0, -1, -t, 0, 1,
            };
            var index = new Dictionary<int, int>();
            var pts = new List<double>((10 * f * f + 2) * 3);
            var tri = new List<int>(60 * f * f);
            var grid = new int[(f + 1) * (f + 1)];
            for (int face = 0; face < 20; face++)
            {
                int ca = IcoFaces[3 * face], cb = IcoFaces[3 * face + 1], cc = IcoFaces[3 * face + 2];
                for (int i = 0; i <= f; i++)
                    for (int j = 0; j <= f - i; j++)
                    {
                        int k = f - i - j;
                        int key = Key(ca, i, cb, j, cc, k);
                        if (!index.TryGetValue(key, out int at))
                        {
                            at = pts.Count / 3;
                            index[key] = at;
                            double x = (i * ico[3 * ca] + j * ico[3 * cb] + k * ico[3 * cc]) / f;
                            double y = (i * ico[3 * ca + 1] + j * ico[3 * cb + 1] + k * ico[3 * cc + 1]) / f;
                            double z = (i * ico[3 * ca + 2] + j * ico[3 * cb + 2] + k * ico[3 * cc + 2]) / f;
                            double len = DetMath.Sqrt(x * x + y * y + z * z);
                            pts.Add(x / len); pts.Add(y / len); pts.Add(z / len);
                        }
                        grid[i * (f + 1) + j] = at;
                    }
                for (int i = 0; i < f; i++)
                    for (int j = 0; j < f - i; j++)
                    {
                        tri.Add(grid[i * (f + 1) + j]); tri.Add(grid[(i + 1) * (f + 1) + j]); tri.Add(grid[i * (f + 1) + j + 1]);
                        if (i + j < f - 1)
                        {
                            tri.Add(grid[(i + 1) * (f + 1) + j]); tri.Add(grid[(i + 1) * (f + 1) + j + 1]); tri.Add(grid[i * (f + 1) + j + 1]);
                        }
                    }
            }
            points = pts.ToArray();
            triangles = tri.ToArray();
        }

        /// <summary>A lattice point by the corners that make it, with weight: the same point from any face gets the same key.</summary>
        private static int Key(int a, int wa, int b, int wb, int c, int wc)
        {
            // Sort the three (corner, weight) pairs by corner; corners with no weight drop out.
            int[] id = { wa > 0 ? a : 99, wb > 0 ? b : 99, wc > 0 ? c : 99 };
            int[] w = { wa, wb, wc };
            for (int i = 0; i < 2; i++)
                for (int j = 0; j < 2 - i; j++)
                    if (id[j] > id[j + 1])
                    {
                        int s = id[j]; id[j] = id[j + 1]; id[j + 1] = s;
                        s = w[j]; w[j] = w[j + 1]; w[j + 1] = s;
                    }
            int key = 0;
            for (int i = 0; i < 3; i++) key = key * 1024 + (id[i] == 99 ? 0 : (id[i] + 1) * 16 + w[i]);
            return key;
        }

        /// <summary>Smoothstep of <paramref name="t"/> clamped to 0–1.</summary>
        public static double Smooth01(double t)
        {
            t = DetMath.Clamp(t, 0, 1);
            return t * t * (3 - 2 * t);
        }

        private static double Shed(double slope) => Smooth01((slope - 0.36) / 0.2);
    }
}
