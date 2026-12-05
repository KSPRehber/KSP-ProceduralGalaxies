using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Determinism;

namespace ProceduralGalaxies.Core.Surface
{
    /// <summary>The two kinds of near-scatter clump (looks phase B5 step 6).</summary>
    public enum PebbleClump
    {
        /// <summary>Many small angular stones, about 2–7 cm across, spread over about a metre.</summary>
        Gravel = 0,
        /// <summary>A few rounded pebbles and cobbles, about 5–25 cm across.</summary>
        Pebbles = 1,
    }

    /// <summary>A clump mesh in metres, y up, flat-shaded (three vertices per triangle).</summary>
    public sealed class PebbleMesh
    {
        public PebbleMesh(float[] positions, float[] normals, float[] shades, int[] triangles, int stones)
        {
            Positions = positions;
            Normals = normals;
            Shades = shades;
            Triangles = triangles;
            Stones = stones;
        }

        /// <summary>x, y, z per vertex.</summary>
        public float[] Positions { get; }

        /// <summary>x, y, z per vertex (the face normal).</summary>
        public float[] Normals { get; }

        /// <summary>Brightness per vertex, one value per stone (about 0.7–1.15), so stones in a clump differ.</summary>
        public float[] Shades { get; }

        public int[] Triangles { get; }

        public int Stones { get; }

        public int VertexCount => Positions.Length / 3;
    }

    /// <summary>
    /// Near scatter (looks phase B5 step 6, research 24 §4.1): small stones drawn around the camera on the finest terrain,
    /// as instanced clumps. Core makes the clump meshes and says how dense each ground family's stones are; the plugin
    /// places clumps on the drawn surface. Cosmetic: nothing here is saved and nothing feeds the golden file, but it is
    /// deterministic like the rest of Core (<see cref="Draw"/>, <see cref="DetMath"/>).
    /// </summary>
    public static class Pebbles
    {
        /// <summary>Bump when the clump meshes or densities change.</summary>
        public const int Version = 1;

        /// <summary>
        /// Clumps per square metre of each kind on <paramref name="family"/>'s ground (taste): rubble and dusty plains get the
        /// most, sand, snow and frost the fewest.
        /// </summary>
        public static (double Gravel, double Pebbles) Density(GroundFamily family)
        {
            switch (family)
            {
                case GroundFamily.Regolith: return (0.30, 0.18);
                case GroundFamily.Basalt: return (0.25, 0.16);
                case GroundFamily.RustDust: return (0.22, 0.14);
                case GroundFamily.Sand: return (0.03, 0.02);
                case GroundFamily.CarbonSoot: return (0.12, 0.05);
                case GroundFamily.SulfurCrust: return (0.08, 0.04);
                case GroundFamily.WaterIce: return (0.03, 0.02);
                case GroundFamily.NitrogenFrost: return (0.02, 0.0);
                case GroundFamily.Snow: return (0.0, 0.0);
                case GroundFamily.Soil: return (0.15, 0.15);
                case GroundFamily.Scree: return (0.6, 0.4);
                case GroundFamily.Cliff: return (0.2, 0.15);
                default: throw new ArgumentOutOfRangeException(nameof(family));
            }
        }

        /// <summary>The clump mesh of <paramref name="kind"/>, variant <paramref name="variant"/> (each looks different).</summary>
        public static PebbleMesh Build(PebbleClump kind, int variant)
        {
            var d = new Draw(AddressHash.Combine(AddressHash.Combine(0x9EBB1E5UL, (long)kind), variant));
            bool gravel = kind == PebbleClump.Gravel;
            int stones = gravel ? 36 + d.Int(0, 12) : 9 + d.Int(0, 6);
            double spread = gravel ? 0.6 : 0.9;       // radius of the clump, m
            double rMin = gravel ? 0.012 : 0.03, rMax = gravel ? 0.035 : 0.13;
            var pos = new List<float>(stones * 60 * 3);
            var nrm = new List<float>(stones * 60 * 3);
            var tri = new List<int>(stones * 60);
            var shade = new List<float>(stones * 60);
            for (int s = 0; s < stones; s++)
            {
                // Centre: denser toward the middle of the clump; size: small stones far commoner than large.
                double a = d.Uniform() * DetMath.TwoPi, r = spread * DetMath.Sqrt(d.Uniform()) * (0.4 + 0.6 * d.Uniform());
                double size = rMin + (rMax - rMin) * d.Uniform() * d.Uniform();
                double cx = r * DetMath.Cos(a), cz = r * DetMath.Sin(a);
                // Shape: stretched and flattened; angular gravel is jagged, pebbles smoother.
                double sx = size * (0.8 + 0.5 * d.Uniform()), sz = size * (0.8 + 0.5 * d.Uniform()), sy = size * (gravel ? 0.45 + 0.35 * d.Uniform() : 0.4 + 0.25 * d.Uniform());
                double yaw = d.Uniform() * DetMath.TwoPi;
                double jag = gravel ? 0.28 : 0.12;
                int before = pos.Count / 3;
                AddStone(pos, nrm, tri, d, cx, cz, sx, sy, sz, yaw, jag);
                float b = (float)(0.7 + 0.45 * d.Uniform());
                for (int k = before; k < pos.Count / 3; k++) shade.Add(b);
            }
            return new PebbleMesh(pos.ToArray(), nrm.ToArray(), shade.ToArray(), tri.ToArray(), stones);
        }

        // An icosahedron, its vertices pushed in or out at random, scaled, turned, sunk a third into the ground.
        private static readonly double[] Ico = BuildIco();
        private static readonly int[] IcoFaces =
        {
            0, 11, 5, 0, 5, 1, 0, 1, 7, 0, 7, 10, 0, 10, 11, 1, 5, 9, 5, 11, 4, 11, 10, 2, 10, 7, 6, 7, 1, 8,
            3, 9, 4, 3, 4, 2, 3, 2, 6, 3, 6, 8, 3, 8, 9, 4, 9, 5, 2, 4, 11, 6, 2, 10, 8, 6, 7, 9, 8, 1,
        };

        private static double[] BuildIco()
        {
            double t = (1 + DetMath.Sqrt(5)) / 2;
            double[] v =
            {
                -1, t, 0, 1, t, 0, -1, -t, 0, 1, -t, 0, 0, -1, t, 0, 1, t, 0, -1, -t, 0, 1, -t, t, 0, -1, t, 0, 1, -t, 0, -1, -t, 0, 1,
            };
            double n = DetMath.Sqrt(1 + t * t);
            for (int i = 0; i < v.Length; i++) v[i] /= n;
            return v;
        }

        private static void AddStone(List<float> pos, List<float> nrm, List<int> tri, Draw d, double cx, double cz,
                                     double sx, double sy, double sz, double yaw, double jag)
        {
            var p = new double[36];
            double cy = DetMath.Cos(yaw), sn = DetMath.Sin(yaw);
            for (int i = 0; i < 12; i++)
            {
                double k = 1 + jag * (2 * d.Uniform() - 1);
                double x = Ico[3 * i] * k * sx, y = Ico[3 * i + 1] * k * sy, z = Ico[3 * i + 2] * k * sz;
                p[3 * i] = cx + x * cy - z * sn;
                p[3 * i + 1] = y - 0.35 * sy;
                p[3 * i + 2] = cz + x * sn + z * cy;
            }
            double ox = cx, oy = -0.35 * sy, oz = cz; // the stone's centre
            for (int f = 0; f < IcoFaces.Length; f += 3)
            {
                int a = IcoFaces[f], b = IcoFaces[f + 1], c = IcoFaces[f + 2];
                double ux = p[3 * b] - p[3 * a], uy = p[3 * b + 1] - p[3 * a + 1], uz = p[3 * b + 2] - p[3 * a + 2];
                double vx = p[3 * c] - p[3 * a], vy = p[3 * c + 1] - p[3 * a + 1], vz = p[3 * c + 2] - p[3 * a + 2];
                double nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx;
                double len = DetMath.Sqrt(nx * nx + ny * ny + nz * nz);
                if (len <= 0) continue;
                nx /= len; ny /= len; nz /= len;
                // Unity draws the side Cross(b − a, c − a) points to: make that the outside of the stone.
                double fx = (p[3 * a] + p[3 * b] + p[3 * c]) / 3 - ox, fy = (p[3 * a + 1] + p[3 * b + 1] + p[3 * c + 1]) / 3 - oy,
                       fz = (p[3 * a + 2] + p[3 * b + 2] + p[3 * c + 2]) / 3 - oz;
                if (nx * fx + ny * fy + nz * fz < 0)
                {
                    int swap = b; b = c; c = swap;
                    nx = -nx; ny = -ny; nz = -nz;
                }
                int at = pos.Count / 3;
                foreach (int corner in new[] { a, b, c })
                {
                    pos.Add((float)p[3 * corner]); pos.Add((float)p[3 * corner + 1]); pos.Add((float)p[3 * corner + 2]);
                    nrm.Add((float)nx); nrm.Add((float)ny); nrm.Add((float)nz);
                }
                tri.Add(at); tri.Add(at + 1); tri.Add(at + 2);
            }
        }
    }
}
