using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Surface;
using Xunit;
using Xunit.Abstractions;

namespace ProceduralGalaxies.Core.Tests.Surface
{
    /// <summary>Rock colliders (looks B5 step 7): which rocks collide at each level, and the coarse hull of each rock mesh.</summary>
    public class RockColliderTests
    {
        private readonly ITestOutputHelper _out;

        public RockColliderTests(ITestOutputHelper output) => _out = output;

        /// <summary>The meshes rocks and boulders are drawn with (the ones that can collide).</summary>
        private static IEnumerable<(RockShape Shape, int Variant, RockMesh Mesh)> CollidingMeshes()
        {
            int detail = Rocks.MeshDetail(RockClass.Rock);
            Assert.Equal(detail, Rocks.MeshDetail(RockClass.Boulder));
            foreach (RockShape s in Enum.GetValues(typeof(RockShape)))
                for (int v = 0; v < Rocks.VariantsPerShape; v++)
                    yield return (s, v, Rocks.Build(s, v, detail));
        }

        private static double Plane(RockHull h, int t, double x, double y, double z)
        {
            int a = h.Triangles[3 * t], b = h.Triangles[3 * t + 1], c = h.Triangles[3 * t + 2];
            float[] p = h.Positions;
            double ux = p[3 * b] - p[3 * a], uy = p[3 * b + 1] - p[3 * a + 1], uz = p[3 * b + 2] - p[3 * a + 2];
            double vx = p[3 * c] - p[3 * a], vy = p[3 * c + 1] - p[3 * a + 1], vz = p[3 * c + 2] - p[3 * a + 2];
            double nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx;
            double len = Math.Sqrt(nx * nx + ny * ny + nz * nz);
            return (nx * (x - p[3 * a]) + ny * (y - p[3 * a + 1]) + nz * (z - p[3 * a + 2])) / len;
        }

        private static double OutsideHull(RockHull h, double x, double y, double z)
        {
            double d = double.MinValue;
            for (int t = 0; t < h.TriangleCount; t++) d = Math.Max(d, Plane(h, t, x, y, z));
            return d;
        }

        [Fact]
        public void Levels_ChooseRocksBySize_AndCobblesNeverCollide()
        {
            Assert.Equal(RockColliderLevel.RocksAndBoulders, RockColliders.DefaultLevel);
            foreach (RockClass c in Enum.GetValues(typeof(RockClass))) Assert.False(RockColliders.Collides(RockColliderLevel.Off, c));
            Assert.False(RockColliders.Collides(RockColliderLevel.Boulders, RockClass.Cobble));
            Assert.False(RockColliders.Collides(RockColliderLevel.Boulders, RockClass.Rock));
            Assert.True(RockColliders.Collides(RockColliderLevel.Boulders, RockClass.Boulder));
            Assert.False(RockColliders.Collides(RockColliderLevel.RocksAndBoulders, RockClass.Cobble));
            Assert.True(RockColliders.Collides(RockColliderLevel.RocksAndBoulders, RockClass.Rock));
            Assert.True(RockColliders.Collides(RockColliderLevel.RocksAndBoulders, RockClass.Boulder));

            Assert.False(RockColliders.Collides(RockColliderLevel.Off, 3.0));
            Assert.False(RockColliders.Collides(RockColliderLevel.Boulders, 1.19));
            Assert.True(RockColliders.Collides(RockColliderLevel.Boulders, 1.2));
            Assert.False(RockColliders.Collides(RockColliderLevel.RocksAndBoulders, 0.39));
            Assert.True(RockColliders.Collides(RockColliderLevel.RocksAndBoulders, 0.4));
            // The largest cobble is the smallest rock: never a collider of its own class.
            Assert.Equal(Rocks.ClassMaxM(RockClass.Cobble), RockColliders.MinSizeM(RockColliderLevel.RocksAndBoulders));
            Assert.True(RockColliders.CreateRangeM < RockColliders.DropRangeM);
        }

        [Fact]
        public void Levels_RoundTripThroughTheirWords_AndUnknownWordsFallBackToTheDefault()
        {
            foreach (RockColliderLevel l in Enum.GetValues(typeof(RockColliderLevel)))
            {
                Assert.True(RockColliders.TryParse(RockColliders.Key(l), out RockColliderLevel back));
                Assert.Equal(l, back);
                Assert.True(RockColliders.TryParse(l.ToString(), out back));
                Assert.Equal(l, back);
                Assert.True(RockColliders.TryParse(((int)l).ToString(), out back));
                Assert.Equal(l, back);
            }
            Assert.True(RockColliders.TryParse(" Boulders ", out RockColliderLevel b));
            Assert.Equal(RockColliderLevel.Boulders, b);
            Assert.False(RockColliders.TryParse("pebbles", out RockColliderLevel d));
            Assert.Equal(RockColliders.DefaultLevel, d);
            Assert.False(RockColliders.TryParse(null, out d));
        }

        [Fact]
        public void Hulls_AreSmallClosedAndConvex()
        {
            foreach (var (shape, variant, mesh) in CollidingMeshes())
            {
                RockHull h = RockColliders.Hull(mesh);
                string what = shape + " " + variant;
                Assert.InRange(h.VertexCount, 12, RockColliders.MaxHullVertices);
                // A closed triangulated convex surface whose every vertex is a corner: F = 2V − 4.
                Assert.Equal(2 * h.VertexCount - 4, h.TriangleCount);
                Assert.All(h.Triangles, i => Assert.InRange(i, 0, h.VertexCount - 1));
                // Every edge is used once each way: closed, and wound the same way all round.
                var edges = new HashSet<(int, int)>();
                for (int t = 0; t < h.TriangleCount; t++)
                    for (int e = 0; e < 3; e++)
                        Assert.True(edges.Add((h.Triangles[3 * t + e], h.Triangles[3 * t + (e + 1) % 3])), what + ": edge used twice the same way");
                foreach (var (u, v) in edges) Assert.Contains((v, u), edges);
                // Convex, wound outward: every vertex on or behind every face.
                for (int t = 0; t < h.TriangleCount; t++)
                    for (int i = 0; i < h.VertexCount; i++)
                        Assert.True(Plane(h, t, h.Positions[3 * i], h.Positions[3 * i + 1], h.Positions[3 * i + 2]) < 1e-5, what + ": not convex");
            }
        }

        [Fact]
        public void Hulls_FitTheDrawnRock_WithinAFewCentimetresPerMetre()
        {
            double worst = 0;
            foreach (var (shape, variant, mesh) in CollidingMeshes())
            {
                RockHull h = RockColliders.Hull(mesh);
                string what = shape + " " + variant;
                // Nothing drawn above the floor sticks out more than the reported error, and that is small.
                double outside = 0;
                for (int i = 0; i < mesh.VertexCount; i++)
                {
                    double y = mesh.Positions[3 * i + 1];
                    if (y < RockColliders.FloorM) continue;
                    outside = Math.Max(outside, OutsideHull(h, mesh.Positions[3 * i], y, mesh.Positions[3 * i + 2]));
                }
                Assert.True(outside <= h.ErrorM + 1e-5, what + ": a point " + outside + " outside, reported " + h.ErrorM);
                Assert.True(h.ErrorM < 0.032, what + ": hull error " + h.ErrorM);
                worst = Math.Max(worst, h.ErrorM);

                // The drawn rock's footprint and top (to the error), a flat floor at the cut-off, and no point outside the
                // mesh's own extent (every hull vertex is a mesh point or a floor crossing).
                double minX = double.MaxValue, maxX = double.MinValue, minZ = double.MaxValue, maxZ = double.MinValue, minY = double.MaxValue, maxY = double.MinValue;
                for (int i = 0; i < h.VertexCount; i++)
                {
                    minX = Math.Min(minX, h.Positions[3 * i]); maxX = Math.Max(maxX, h.Positions[3 * i]);
                    minY = Math.Min(minY, h.Positions[3 * i + 1]); maxY = Math.Max(maxY, h.Positions[3 * i + 1]);
                    minZ = Math.Min(minZ, h.Positions[3 * i + 2]); maxZ = Math.Max(maxZ, h.Positions[3 * i + 2]);
                }
                // At least as wide as the mesh above the floor (less the error), at most as wide as the whole mesh (floor
                // crossings lie between a point above and one below).
                double aMinX = double.MaxValue, aMaxX = double.MinValue, aMinZ = double.MaxValue, aMaxZ = double.MinValue;
                double mMinX = double.MaxValue, mMaxX = double.MinValue, mMinZ = double.MaxValue, mMaxZ = double.MinValue;
                for (int i = 0; i < mesh.VertexCount; i++)
                {
                    double x = mesh.Positions[3 * i], z = mesh.Positions[3 * i + 2];
                    mMinX = Math.Min(mMinX, x); mMaxX = Math.Max(mMaxX, x);
                    mMinZ = Math.Min(mMinZ, z); mMaxZ = Math.Max(mMaxZ, z);
                    if (mesh.Positions[3 * i + 1] < RockColliders.FloorM) continue;
                    aMinX = Math.Min(aMinX, x); aMaxX = Math.Max(aMaxX, x);
                    aMinZ = Math.Min(aMinZ, z); aMaxZ = Math.Max(aMaxZ, z);
                }
                Assert.InRange(maxY, mesh.HeightM - h.ErrorM - 1e-5, mesh.HeightM + 1e-5);
                Assert.InRange(minY, RockColliders.FloorM - 1e-6, RockColliders.FloorM + 1e-6);
                Assert.InRange(maxX - minX, aMaxX - aMinX - 2 * h.ErrorM - 1e-5, mMaxX - mMinX + 1e-5);
                Assert.InRange(maxZ - minZ, aMaxZ - aMinZ - 2 * h.ErrorM - 1e-5, mMaxZ - mMinZ + 1e-5);
                _out.WriteLine(what + ": " + h.VertexCount + " vertices, " + h.TriangleCount + " triangles, error " + h.ErrorM.ToString("F4") + " per m");
            }
            _out.WriteLine("worst error " + worst.ToString("F4") + " per m (" + (worst * Rocks.MaxSizeM * 100).ToString("F1") + " cm on a 3 m boulder)");
        }

        [Fact]
        public void Hulls_AreDeterministic_AndFewerVerticesFitWorse()
        {
            foreach (var (shape, variant, mesh) in CollidingMeshes())
            {
                RockHull a = RockColliders.Hull(mesh), b = RockColliders.Hull(Rocks.Build(shape, variant, Rocks.MeshDetail(RockClass.Rock)));
                Assert.Equal(a.Positions, b.Positions);
                Assert.Equal(a.Triangles, b.Triangles);
                Assert.Equal(a.ErrorM, b.ErrorM);
                RockHull small = RockColliders.Hull(mesh, 8);
                Assert.InRange(small.VertexCount, 4, 8);
                Assert.True(small.ErrorM >= a.ErrorM, shape + " " + variant);
            }
            Assert.Throws<ArgumentOutOfRangeException>(() => RockColliders.Hull(Rocks.Build(RockShape.Angular, 0, 3), 3));
        }

        /// <summary>
        /// How many colliders one vessel in a dense field (peak density, flat rockiest ground) gets: rocks and boulders
        /// within <see cref="RockColliders.CreateRangeM"/>. The report and docs quote these.
        /// </summary>
        [Fact]
        public void Counts_AroundOneVesselInADenseField()
        {
            double area = Math.PI * RockColliders.CreateRangeM * RockColliders.CreateRangeM;
            double outer = Math.PI * RockColliders.DropRangeM * RockColliders.DropRangeM;
            double rocks = Rocks.PeakDensity(RockClass.Rock), boulders = Rocks.PeakDensity(RockClass.Boulder);
            double all = area * (rocks + boulders), big = area * boulders;
            _out.WriteLine("within " + RockColliders.CreateRangeM + " m: rocks and boulders " + all.ToString("F0") + ", boulders " + big.ToString("F0") +
                           "; most live (to " + RockColliders.DropRangeM + " m) " + (outer * (rocks + boulders)).ToString("F0") + " and " + (outer * boulders).ToString("F0"));
            Assert.InRange(all, 1500, 2000);
            Assert.InRange(big, 120, 220);
        }
    
        /// <summary>
        /// The exposed-height rule (owner 2026-12-05: low, half-buried rocks were "invisible things"): about half of the
        /// rock class keeps a collider, nearly every boulder does.
        /// </summary>
        [Fact]
        public void LowRocksAreRolledOver()
        {
            Assert.True(RockColliders.StandsClear(0.5, 0.6));
            Assert.False(RockColliders.StandsClear(0.5, 0.4));
            int detail = Rocks.MeshDetail(RockClass.Rock);
            var top = new double[Rocks.MeshesPerClass];
            for (int s = 0; s < Rocks.Shapes; s++)
                for (int v = 0; v < Rocks.VariantsPerShape; v++)
                {
                    RockHull h = RockColliders.Hull(Rocks.Build((RockShape)s, v, detail));
                    for (int i = 1; i < h.Positions.Length; i += 3) top[s * Rocks.VariantsPerShape + v] = Math.Max(top[s * Rocks.VariantsPerShape + v], h.Positions[i]);
                }
            foreach (RockClass c in new[] { RockClass.Rock, RockClass.Boulder })
            {
                int n = 0, keep = 0;
                for (int k = 0; k < 4000; k++)
                {
                    double u = (k + 0.5) / 4000, size = Rocks.Size(c, u);
                    int mesh = Rocks.PickMesh(c, (k * 0.618034) % 1);
                    n++;
                    if (RockColliders.StandsClear(top[mesh], size)) keep++;
                }
                double share = (double)keep / n;
                if (c == RockClass.Rock) Assert.InRange(share, 0.35, 0.75);
                else Assert.True(share > 0.9, "boulders keeping a collider: " + share);
            }
        }
    }
}
