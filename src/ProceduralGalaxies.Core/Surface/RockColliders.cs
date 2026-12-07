using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Determinism;

namespace ProceduralGalaxies.Core.Surface
{
    /// <summary>Which rocks of a rock field vessels and kerbals can hit (Settings tab, "Rock collisions"). Cobbles never do.</summary>
    public enum RockColliderLevel
    {
        /// <summary>No rock collides.</summary>
        Off = 0,
        /// <summary>Boulders, 1.2 m and up.</summary>
        Boulders = 1,
        /// <summary>Rocks and boulders, 0.4 m and up (the default).</summary>
        RocksAndBoulders = 2,
    }

    /// <summary>
    /// A coarse convex hull of a rock mesh, for a collider: at most <see cref="RockColliders.MaxHullVertices"/> of the
    /// mesh's own points (and points where its surface crosses the floor at <see cref="RockColliders.FloorM"/>), in the
    /// mesh's unit space (y up, the ground at y = 0, widest horizontal extent about 1 m), so an instance's transform
    /// scales it exactly like the drawn rock. Triangles are wound like the rock meshes: Cross(b − a, c − a) points out.
    /// </summary>
    public sealed class RockHull
    {
        internal RockHull(float[] positions, int[] triangles, double errorM)
        {
            Positions = positions;
            Triangles = triangles;
            ErrorM = errorM;
        }

        /// <summary>x, y, z per vertex.</summary>
        public float[] Positions { get; }

        public int[] Triangles { get; }

        /// <summary>
        /// How far the mesh (above the floor) reaches outside the hull at most, unit mesh: a 3 m boulder's collider is
        /// at most 3 × this inside its drawn surface anywhere. Hollows in the rock are bridged (the hull is convex).
        /// </summary>
        public double ErrorM { get; }

        public int VertexCount => Positions.Length / 3;

        public int TriangleCount => Triangles.Length / 3;
    }

    /// <summary>
    /// Rock colliders (looks B5 step 7, collisions): which rocks collide at each <see cref="RockColliderLevel"/>, how near
    /// a vessel they are made, and the coarse hull each rock mesh collides with (<see cref="Hull"/>). The plugin
    /// (<c>PGRockMod</c>) places one convex collider per rock near every loaded, unpacked vessel.
    /// <para>Pure maths: only + − × ÷ and sqrt, deterministic, nothing saved.</para>
    /// </summary>
    public static class RockColliders
    {
        /// <summary>
        /// What a new install starts with: boulders only. Measured on PG 420.0.0-1496 g's rock field (tools/ingame/
        /// rockdrive.py, a Prospector Rover at 0.7 wheel throttle, four routes of 30 s, 2026-12-06): terrain only 2 196 m,
        /// no jolts; boulders 1 630 m, 3 jolts, no breakups (one route blocked by a boulder); rocks and boulders 352 m
        /// (every rock 0.4 m and up) or 461 m (standing 0.25 m clear), 23-40 jolts, rovers broken apart in 1-2 runs.
        /// Smaller rocks make dense fields rough ground for careful driving, so they are a choice, not the default.
        /// </summary>
        public const RockColliderLevel DefaultLevel = RockColliderLevel.Boulders;

        /// <summary>
        /// Most vertices in a rock's hull. With 48 the drawn surface reaches at most 2.9 % of the rock's size outside the
        /// hull (1.7 % on average over the nine meshes): under 9 cm on a 3 m boulder, about 1 cm on a 0.5 m rock. With 32
        /// it was 4.4 %; the full hull has up to 158.
        /// </summary>
        public const int MaxHullVertices = 48;

        /// <summary>
        /// Where a hull is cut off below the ground, unit mesh: the meshes keep only what lies within 5 % of their width
        /// below the ground (<see cref="Rocks.Build"/>), and the collider's buried part needs no shape at all.
        /// </summary>
        public const double FloorM = -0.05;

        /// <summary>
        /// A rock collides only where it stands at least this high above the ground, metres (taste). Rocks of 0.4–0.8 m
        /// are partly buried and dusty on top: the low ones read as ground, yet their colliders stopped and threw rovers
        /// (owner, 2026-12-05: "hit invisible things", "bumps or launches"). Lower rocks are rolled over as if part of the
        /// ground.
        /// </summary>
        public const double MinExposedM = 0.25;

        /// <summary>Whether a rock whose hull reaches <paramref name="hullTopY"/> (unit mesh) at vertical scale
        /// <paramref name="scaleY"/> (metres per unit) stands at least <paramref name="minExposedM"/> above the ground.</summary>
        public static bool StandsClear(double hullTopY, double scaleY, double minExposedM = MinExposedM) => hullTopY * scaleY >= minExposedM;

        /// <summary>A rock gets its collider once it is this close to a vessel, metres.</summary>
        public const double CreateRangeM = 150;

        /// <summary>A rock's collider is released once every vessel is farther than this, metres (hysteresis).</summary>
        public const double DropRangeM = 180;

        /// <summary>
        /// A new collider is not made where its bounds come this close to a vessel's part collider bounds, metres: the
        /// rock would appear inside or under the vessel and throw it.
        /// </summary>
        public const double OverlapMarginM = 0.1;

        /// <summary>The smallest rock that collides at <paramref name="level"/>, metres (infinite when off).</summary>
        public static double MinSizeM(RockColliderLevel level) =>
            level == RockColliderLevel.Boulders ? Rocks.ClassMinM(RockClass.Boulder)
            : level == RockColliderLevel.RocksAndBoulders ? Rocks.ClassMinM(RockClass.Rock)
            : double.PositiveInfinity;

        /// <summary>Whether a rock of <paramref name="sizeM"/> collides at <paramref name="level"/>.</summary>
        public static bool Collides(RockColliderLevel level, double sizeM) => sizeM >= MinSizeM(level);

        /// <summary>Whether any rock of class <paramref name="c"/> collides at <paramref name="level"/>; cobbles never do.</summary>
        public static bool Collides(RockColliderLevel level, RockClass c) =>
            c != RockClass.Cobble && Rocks.ClassMaxM(c) > MinSizeM(level);

        /// <summary>The level's word in settings files and dev routes: off, boulders, rocks.</summary>
        public static string Key(RockColliderLevel level) =>
            level == RockColliderLevel.Off ? "off" : level == RockColliderLevel.Boulders ? "boulders" : "rocks";

        /// <summary>
        /// Reads a level from <see cref="Key"/>'s words, the enum's names or its numbers (any case). False, and
        /// <see cref="DefaultLevel"/>, for anything else.
        /// </summary>
        public static bool TryParse(string? text, out RockColliderLevel level)
        {
            level = DefaultLevel;
            string s = (text ?? "").Trim().ToLowerInvariant();
            switch (s)
            {
                case "off": case "none": case "0":
                    level = RockColliderLevel.Off;
                    return true;
                case "boulders": case "1":
                    level = RockColliderLevel.Boulders;
                    return true;
                case "rocks": case "rocksandboulders": case "2":
                    level = RockColliderLevel.RocksAndBoulders;
                    return true;
                default:
                    return false;
            }
        }

        // ---- hulls ----

        private const double OutsideEps = 1e-9;
        private const double DoneM = 1e-6;

        private sealed class Face
        {
            public int A, B, C;
            public double Nx, Ny, Nz, D;

            public double Distance(double[] p, int i) => Nx * p[3 * i] + Ny * p[3 * i + 1] + Nz * p[3 * i + 2] - D;
        }

        /// <summary>
        /// The coarse convex hull of <paramref name="mesh"/> above <see cref="FloorM"/>, with at most
        /// <paramref name="maxVertices"/> vertices: a tetrahedron of extreme points, then the point farthest outside the
        /// hull, again and again, until the cap or until nothing lies outside (farthest-point insertion, as quickhull
        /// does). The parts the eye judges, the outline and the top, go in first; the floor face is one flat cut.
        /// </summary>
        public static RockHull Hull(RockMesh mesh, int maxVertices = MaxHullVertices)
        {
            if (mesh == null) throw new ArgumentNullException(nameof(mesh));
            if (maxVertices < 4) throw new ArgumentOutOfRangeException(nameof(maxVertices));
            double[] p = Candidates(mesh);
            int n = p.Length / 3;
            if (n < 4) throw new ArgumentException("Too few points above the floor for a hull.", nameof(mesh));

            List<Face> faces = Tetrahedron(p, n);
            var on = new bool[n];
            foreach (Face f in faces) { on[f.A] = true; on[f.B] = true; on[f.C] = true; }
            while (CountVertices(faces, n) < maxVertices)
            {
                int best = -1;
                double far = DoneM;
                for (int i = 0; i < n; i++)
                {
                    if (on[i]) continue;
                    double d = Outside(faces, p, i);
                    if (d > far) { far = d; best = i; }
                }
                if (best < 0) break;
                AddPoint(faces, p, n, best);
                on[best] = true;
            }

            double error = 0;
            for (int i = 0; i < n; i++) error = Math.Max(error, Outside(faces, p, i));

            // Compact: the vertices the faces use, in order of first use.
            var map = new int[n];
            for (int i = 0; i < n; i++) map[i] = -1;
            var pos = new List<float>(3 * maxVertices);
            var tri = new int[3 * faces.Count];
            int k = 0;
            foreach (Face f in faces)
                foreach (int v in new[] { f.A, f.B, f.C })
                {
                    if (map[v] < 0)
                    {
                        map[v] = pos.Count / 3;
                        pos.Add((float)p[3 * v]); pos.Add((float)p[3 * v + 1]); pos.Add((float)p[3 * v + 2]);
                    }
                    tri[k++] = map[v];
                }
            return new RockHull(pos.ToArray(), tri, error);
        }

        /// <summary>Every distinct mesh vertex at or above the floor, and every point where a triangle edge crosses it.</summary>
        private static double[] Candidates(RockMesh mesh)
        {
            float[] m = mesh.Positions;
            var seen = new HashSet<(float, float, float)>();
            var pts = new List<double>(m.Length);
            for (int i = 0; i < mesh.VertexCount; i++)
            {
                if (m[3 * i + 1] < FloorM) continue;
                if (!seen.Add((m[3 * i], m[3 * i + 1], m[3 * i + 2]))) continue;
                pts.Add(m[3 * i]); pts.Add(m[3 * i + 1]); pts.Add(m[3 * i + 2]);
            }
            int[] t = mesh.Triangles;
            var cut = new HashSet<(long, long, long)>();
            for (int f = 0; f < t.Length; f += 3)
                for (int e = 0; e < 3; e++)
                {
                    int u = t[f + e], v = t[f + (e + 1) % 3];
                    double yu = m[3 * u + 1], yv = m[3 * v + 1];
                    if ((yu < FloorM) == (yv < FloorM)) continue;
                    double s = (FloorM - yu) / (yv - yu);
                    double x = m[3 * u] + s * (m[3 * v] - m[3 * u]), z = m[3 * u + 2] + s * (m[3 * v + 2] - m[3 * u + 2]);
                    // An edge shared by two triangles crosses at the same point (to rounding): keep one.
                    if (!cut.Add(((long)DetMath.Floor(x * 1e6 + 0.5), 0, (long)DetMath.Floor(z * 1e6 + 0.5)))) continue;
                    pts.Add(x); pts.Add(FloorM); pts.Add(z);
                }
            return pts.ToArray();
        }

        /// <summary>The largest signed distance of point <paramref name="i"/> outside any face (≤ 0: inside).</summary>
        private static double Outside(List<Face> faces, double[] p, int i)
        {
            double d = double.MinValue;
            foreach (Face f in faces) d = Math.Max(d, f.Distance(p, i));
            return d;
        }

        private static int CountVertices(List<Face> faces, int n)
        {
            var used = new bool[n];
            int c = 0;
            foreach (Face f in faces)
                foreach (int v in new[] { f.A, f.B, f.C })
                    if (!used[v]) { used[v] = true; c++; }
            return c;
        }

        private static Face MakeFace(double[] p, int a, int b, int c)
        {
            double ux = p[3 * b] - p[3 * a], uy = p[3 * b + 1] - p[3 * a + 1], uz = p[3 * b + 2] - p[3 * a + 2];
            double vx = p[3 * c] - p[3 * a], vy = p[3 * c + 1] - p[3 * a + 1], vz = p[3 * c + 2] - p[3 * a + 2];
            double nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx;
            double len = DetMath.Sqrt(nx * nx + ny * ny + nz * nz);
            if (len > 0) { nx /= len; ny /= len; nz /= len; }
            return new Face { A = a, B = b, C = c, Nx = nx, Ny = ny, Nz = nz, D = nx * p[3 * a] + ny * p[3 * a + 1] + nz * p[3 * a + 2] };
        }

        /// <summary>The starting tetrahedron: the farthest pair of axis extremes, the point farthest from their line, the point farthest from that plane.</summary>
        private static List<Face> Tetrahedron(double[] p, int n)
        {
            var ext = new int[6];
            for (int i = 0; i < n; i++)
                for (int a = 0; a < 3; a++)
                {
                    if (p[3 * i + a] < p[3 * ext[2 * a] + a]) ext[2 * a] = i;
                    if (p[3 * i + a] > p[3 * ext[2 * a + 1] + a]) ext[2 * a + 1] = i;
                }
            int i0 = 0, i1 = 0;
            double best = -1;
            for (int a = 0; a < 6; a++)
                for (int b = a + 1; b < 6; b++)
                {
                    double d = Dist2(p, ext[a], ext[b]);
                    if (d > best) { best = d; i0 = ext[a]; i1 = ext[b]; }
                }
            double dx = p[3 * i1] - p[3 * i0], dy = p[3 * i1 + 1] - p[3 * i0 + 1], dz = p[3 * i1 + 2] - p[3 * i0 + 2];
            int i2 = -1;
            best = 0;
            for (int i = 0; i < n; i++)
            {
                double ex = p[3 * i] - p[3 * i0], ey = p[3 * i + 1] - p[3 * i0 + 1], ez = p[3 * i + 2] - p[3 * i0 + 2];
                double cx = ey * dz - ez * dy, cy = ez * dx - ex * dz, cz = ex * dy - ey * dx;
                double d = cx * cx + cy * cy + cz * cz;
                if (d > best) { best = d; i2 = i; }
            }
            if (i2 < 0) throw new ArgumentException("The rock's points lie on a line.");
            Face plane = MakeFace(p, i0, i1, i2);
            int i3 = -1;
            best = 1e-9;
            for (int i = 0; i < n; i++)
            {
                double d = Math.Abs(plane.Distance(p, i));
                if (d > best) { best = d; i3 = i; }
            }
            if (i3 < 0) throw new ArgumentException("The rock's points lie in a plane.");

            double mx = (p[3 * i0] + p[3 * i1] + p[3 * i2] + p[3 * i3]) / 4;
            double my = (p[3 * i0 + 1] + p[3 * i1 + 1] + p[3 * i2 + 1] + p[3 * i3 + 1]) / 4;
            double mz = (p[3 * i0 + 2] + p[3 * i1 + 2] + p[3 * i2 + 2] + p[3 * i3 + 2]) / 4;
            var faces = new List<Face>(64);
            foreach (var (a, b, c) in new[] { (i0, i1, i2), (i0, i3, i1), (i1, i3, i2), (i2, i3, i0) })
            {
                Face f = MakeFace(p, a, b, c);
                // Face away from the middle of the tetrahedron.
                if (f.Nx * mx + f.Ny * my + f.Nz * mz - f.D > 0) f = MakeFace(p, a, c, b);
                faces.Add(f);
            }
            return faces;
        }

        private static double Dist2(double[] p, int a, int b)
        {
            double x = p[3 * a] - p[3 * b], y = p[3 * a + 1] - p[3 * b + 1], z = p[3 * a + 2] - p[3 * b + 2];
            return x * x + y * y + z * z;
        }

        /// <summary>
        /// Grows the hull to take in point <paramref name="i"/>: removes every face that sees it and closes the hole with
        /// a fan of new faces from the horizon (the edges between seen and unseen faces) to the point.
        /// </summary>
        private static void AddPoint(List<Face> faces, double[] p, int n, int i)
        {
            var seenEdges = new HashSet<long>();
            var seen = new List<Face>();
            foreach (Face f in faces)
                if (f.Distance(p, i) > OutsideEps)
                {
                    seen.Add(f);
                    seenEdges.Add((long)f.A * n + f.B);
                    seenEdges.Add((long)f.B * n + f.C);
                    seenEdges.Add((long)f.C * n + f.A);
                }
            if (seen.Count == 0) return;
            var horizon = new List<(int, int)>();
            foreach (Face f in seen)
                foreach (var (u, v) in new[] { (f.A, f.B), (f.B, f.C), (f.C, f.A) })
                    if (!seenEdges.Contains((long)v * n + u)) horizon.Add((u, v));
            faces.RemoveAll(f => seen.Contains(f));
            foreach (var (u, v) in horizon) faces.Add(MakeFace(p, u, v, i));
        }
    }
}
