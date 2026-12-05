using System;
using System.Collections.Generic;
using System.Linq;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Systems;
using Xunit;
using Xunit.Abstractions;

namespace ProceduralGalaxies.Core.Tests.Surface
{
    /// <summary>Looks B5 step 7: rock fields (meshes, sizes, densities, where the fields lie). Cosmetic, but deterministic.</summary>
    public class RockTests
    {
        private readonly ITestOutputHelper _out;

        public RockTests(ITestOutputHelper output) => _out = output;

        private static IEnumerable<(RockShape Shape, int Variant, int Frequency)> AllMeshes()
        {
            foreach (RockShape s in Enum.GetValues(typeof(RockShape)))
                for (int v = 0; v < Rocks.VariantsPerShape; v++)
                    foreach (int f in new[] { 3, 4 })
                        yield return (s, v, f);
        }

        [Fact]
        public void Meshes_AreUnitSized_SunkAFifthToTwoFifths_AndInTheTriangleBudget()
        {
            foreach (var (shape, variant, f) in AllMeshes())
            {
                RockMesh m = Rocks.Build(shape, variant, f);
                string what = shape + " " + variant + " f" + f;
                Assert.InRange(m.TriangleCount, 120, 400);
                Assert.Equal(m.Positions.Length, m.Normals.Length);
                Assert.Equal(m.VertexCount, m.Shades.Length);
                Assert.All(m.Triangles, i => Assert.InRange(i, 0, m.VertexCount - 1));
                double minX = double.MaxValue, maxX = double.MinValue, minZ = double.MaxValue, maxZ = double.MinValue, maxY = double.MinValue;
                for (int i = 0; i < m.VertexCount; i++)
                {
                    minX = Math.Min(minX, m.Positions[3 * i]); maxX = Math.Max(maxX, m.Positions[3 * i]);
                    minZ = Math.Min(minZ, m.Positions[3 * i + 2]); maxZ = Math.Max(maxZ, m.Positions[3 * i + 2]);
                    maxY = Math.Max(maxY, m.Positions[3 * i + 1]);
                    double nl = Math.Sqrt(m.Normals[3 * i] * m.Normals[3 * i] + m.Normals[3 * i + 1] * m.Normals[3 * i + 1] + m.Normals[3 * i + 2] * m.Normals[3 * i + 2]);
                    Assert.InRange(nl, 0.999, 1.001);
                    Assert.InRange(m.Shades[i], 0.6f, 1.05f);
                }
                // The widest extent is 1 m (a little less where the cut-away bottom was widest).
                Assert.InRange(Math.Max(maxX - minX, maxZ - minZ), 0.85, 1.0001);
                Assert.InRange(maxY, m.HeightM - 1e-5, m.HeightM + 1e-5); // positions are floats
                double buried = m.BuriedM / (m.BuriedM + m.HeightM);
                Assert.True(buried >= 0.2 && buried <= 0.4, what + " buried share " + buried);
                Assert.True(m.HeightM > 0.15 && m.HeightM < 0.75, what + " height " + m.HeightM);
            }
        }

        [Fact]
        public void Meshes_FaceOutward_AngularOnesHaveHardEdges_RoundedOnesAreMostlySmooth()
        {
            foreach (var (shape, variant, f) in AllMeshes())
            {
                RockMesh m = Rocks.Build(shape, variant, f);
                float[] p = m.Positions, n = m.Normals;
                int agree = 0;
                for (int t = 0; t < m.Triangles.Length; t += 3)
                {
                    int a = m.Triangles[t], b = m.Triangles[t + 1], c = m.Triangles[t + 2];
                    double ux = p[3 * b] - p[3 * a], uy = p[3 * b + 1] - p[3 * a + 1], uz = p[3 * b + 2] - p[3 * a + 2];
                    double vx = p[3 * c] - p[3 * a], vy = p[3 * c + 1] - p[3 * a + 1], vz = p[3 * c + 2] - p[3 * a + 2];
                    double fx = uy * vz - uz * vy, fy = uz * vx - ux * vz, fz = ux * vy - uy * vx;
                    double sx = n[3 * a] + n[3 * b] + n[3 * c], sy = n[3 * a + 1] + n[3 * b + 1] + n[3 * c + 1], sz = n[3 * a + 2] + n[3 * b + 2] + n[3 * c + 2];
                    if (fx * sx + fy * sy + fz * sz > 0) agree++;
                }
                // Unity draws the side Cross(b − a, c − a) points to: it must agree with the vertex normals.
                Assert.True(agree >= 0.98 * m.TriangleCount, shape + " " + variant + " f" + f + ": " + agree + " of " + m.TriangleCount + " face out");
                int positions = Enumerable.Range(0, m.VertexCount).Select(i => (p[3 * i], p[3 * i + 1], p[3 * i + 2])).Distinct().Count();
                double split = (double)m.VertexCount / positions;
                if (shape == RockShape.Rounded) Assert.True(split < 1.15, shape + " " + variant + " split " + split);
                else Assert.True(split > 1.2, shape + " " + variant + " split " + split);
            }
        }

        [Fact]
        public void Meshes_AndField_AreDeterministic_AndVariantsDiffer()
        {
            foreach (var (shape, variant, f) in AllMeshes())
            {
                RockMesh a = Rocks.Build(shape, variant, f), b = Rocks.Build(shape, variant, f);
                Assert.Equal(a.Positions, b.Positions);
                Assert.Equal(a.Normals, b.Normals);
                Assert.Equal(a.Shades, b.Shades);
                Assert.Equal(a.Triangles, b.Triangles);
            }
            Assert.NotEqual(Rocks.Build(RockShape.Angular, 0, 4).Positions, Rocks.Build(RockShape.Angular, 1, 4).Positions);
            Assert.NotEqual(Rocks.Build(RockShape.Angular, 0, 4).Positions, Rocks.Build(RockShape.Slab, 0, 4).Positions);

            var f1 = new RockField(77);
            var f2 = new RockField(77);
            var f3 = new RockField(78);
            int differ = 0;
            for (int i = 0; i < 2000; i++)
            {
                double x = 250_000 + i * 37.1, y = -120_000 + i * 11.3, z = 40_000 - i * 23.7;
                Assert.Equal(f1.At(x, y, z), f2.At(x, y, z));
                Assert.InRange(f1.At(x, y, z), 0, 1);
                if (Math.Abs(f1.At(x, y, z) - f3.At(x, y, z)) > 0.05) differ++;
            }
            Assert.True(differ > 500, "another surface seed gives other fields (" + differ + ")");
        }

        [Fact]
        public void Sizes_FollowThePowerLaw_WithinEachClass()
        {
            foreach (RockClass c in Enum.GetValues(typeof(RockClass)))
            {
                double lo = Rocks.ClassMinM(c), hi = Rocks.ClassMaxM(c), split = Rocks.ClassSplitM(c);
                var d = new Draw(AddressHash.Combine(0x5150UL, (long)c));
                int small = 0, large = 0;
                for (int i = 0; i < 200_000; i++)
                {
                    double s = Rocks.Size(c, d.Uniform());
                    Assert.InRange(s, lo, hi);
                    if (s < split) small++; else large++;
                }
                // With N(> D) ∝ 1/D², the halves split at the geometric middle hold hi/lo : 1.
                double ratio = (double)small / large;
                Assert.InRange(ratio, 0.95 * hi / lo, 1.05 * hi / lo);
                Assert.Equal(lo, Rocks.Size(c, 0), 9);
                Assert.Equal(hi, Rocks.Size(c, 1), 9);
            }
            // The classes join up: 0.1–0.4, 0.4–1.2, 1.2–3 m, and the law carries across them.
            Assert.Equal(Rocks.MinSizeM, Rocks.ClassMinM(RockClass.Cobble));
            Assert.Equal(Rocks.ClassMaxM(RockClass.Cobble), Rocks.ClassMinM(RockClass.Rock));
            Assert.Equal(Rocks.ClassMaxM(RockClass.Rock), Rocks.ClassMinM(RockClass.Boulder));
            Assert.Equal(Rocks.MaxSizeM, Rocks.ClassMaxM(RockClass.Boulder));
            double cobbles = Rocks.PeakDensity(RockClass.Cobble), rocks = Rocks.PeakDensity(RockClass.Rock), boulders = Rocks.PeakDensity(RockClass.Boulder);
            Assert.True(cobbles > 10 * rocks && rocks > 5 * boulders, cobbles + " " + rocks + " " + boulders);
            Assert.Equal(Rocks.PowerK * (1 / (0.1 * 0.1) - 1 / (3.0 * 3.0)), cobbles + rocks + boulders, 12);
            // Drawn to about 200 × the size, within each class's range.
            Assert.Equal(80, Rocks.DrawRangeM(RockClass.Cobble, 0.4));
            Assert.Equal(40, Rocks.DrawRangeM(RockClass.Cobble, 0.2), 9);
            Assert.Equal(30, Rocks.DrawRangeM(RockClass.Cobble, 0.1));
            Assert.Equal(240, Rocks.DrawRangeM(RockClass.Rock, 1.2), 9);
            Assert.Equal(600, Rocks.DrawRangeM(RockClass.Boulder, 3.0));
        }

        [Fact]
        public void Meshes_PickedByClass_CobblesMostlyRounded_BouldersMostlyAngular()
        {
            foreach (RockClass c in Enum.GetValues(typeof(RockClass)))
            {
                var count = new int[Rocks.MeshesPerClass];
                for (int i = 0; i < 10_000; i++) count[Rocks.PickMesh(c, (i + 0.5) / 10_000)]++;
                Assert.All(count, k => Assert.True(k > 0));
                int angular = count.Take(3).Sum(), rounded = count.Skip(6).Sum();
                if (c == RockClass.Cobble) Assert.True(rounded > angular);
                if (c == RockClass.Boulder) Assert.True(angular > 2 * rounded);
            }
            Assert.Equal(Rocks.MeshesPerClass - 1, Rocks.PickMesh(RockClass.Boulder, 1.0));
        }

        [Fact]
        public void FamiliesWithoutRocks_GetNone_RockyFamiliesTheMost()
        {
            foreach (GroundFamily g in new[] { GroundFamily.Sand, GroundFamily.Snow })
                Assert.Equal(0, Rocks.FamilyWeight(g));
            foreach (GroundFamily g in new[] { GroundFamily.WaterIce, GroundFamily.NitrogenFrost })
                Assert.InRange(Rocks.FamilyWeight(g), 0, 0.05);
            foreach (GroundFamily g in Enum.GetValues(typeof(GroundFamily)))
                Assert.InRange(Rocks.FamilyWeight(g), 0, 1);
            double top = Rocks.FamilyWeight(GroundFamily.Regolith);
            Assert.Equal(top, Rocks.FamilyWeight(GroundFamily.Basalt));
            Assert.Equal(top, Rocks.FamilyWeight(GroundFamily.Scree));
            Assert.True(Rocks.FamilyWeight(GroundFamily.RustDust) > Rocks.FamilyWeight(GroundFamily.CarbonSoot));
            Assert.True(Rocks.FamilyWeight(GroundFamily.Soil) > Rocks.FamilyWeight(GroundFamily.SulfurCrust));

            // On real bodies: where the shader draws a rockless family on flat ground, no class gets any rocks, whatever
            // the field and the biome; dune fields, lava lakes and water get none on any ground.
            int checkedBands = 0;
            foreach (var (body, ksp) in SurfaceBodies.All)
            {
                SurfaceSpec spec = SurfaceGenerator.Generate(body, ksp)!;
                GroundLook look = GroundLook.For(spec);
                foreach (var (band, family) in new[] { (0.1, look.Low), (0.5, look.Mid), (0.9, look.High) })
                {
                    double ground = Rocks.GroundWeight(look, band, 0);
                    Assert.Equal(Rocks.FamilyWeight(family), ground, 12);
                    if (Rocks.FamilyWeight(family) > 0) continue;
                    checkedBands++;
                    foreach (RockClass c in Enum.GetValues(typeof(RockClass)))
                        Assert.Equal(0, Rocks.Density(c, ground, 1.6, 1, 0.1, 0.05));
                }
                Assert.Equal(Rocks.FamilyWeight(look.Steep), Rocks.GroundWeight(look, 0.5, 0.5), 12);
            }
            Assert.True(checkedBands > 5, "bodies with sand, snow or bare ice bands: " + checkedBands);
            foreach (BiomeCategory b in new[] { BiomeCategory.Water, BiomeCategory.Dunes, BiomeCategory.LavaLake })
                Assert.Equal(0, Rocks.Density(RockClass.Boulder, 1, Rocks.BiomeWeight(b), 1, 0.1, 0.05));
            Assert.True(Rocks.BiomeWeight(BiomeCategory.Rays) > Rocks.BiomeWeight(BiomeCategory.Craters));
            Assert.True(Rocks.BiomeWeight(BiomeCategory.Craters) > Rocks.BiomeWeight(BiomeCategory.Lowlands));
            Assert.True(Rocks.BiomeWeight(BiomeCategory.Mountains) > Rocks.BiomeWeight(BiomeCategory.Basins));
        }

        [Fact]
        public void Density_RisesOnSlopesAndRims_FallsOnCliffs_LeavesALittleOnClearGround()
        {
            foreach (RockClass c in Enum.GetValues(typeof(RockClass)))
            {
                double peak = Rocks.PeakDensity(c);
                double flat = Rocks.Density(c, 1, 1, 1, 0, 0);
                Assert.Equal(peak, flat, 12);
                double clear = Rocks.Density(c, 1, 1, 0, 0, 0);
                Assert.Equal(Rocks.ClearShare * peak, clear, 12);
                double sparse = Rocks.Density(c, 1, 1, 0.4, 0, 0);
                Assert.True(sparse > clear && sparse < 0.4 * flat);
                Assert.True(Rocks.Density(c, 1, 1, 1, 0.15, 0) > 1.4 * flat, "talus slope");      // about 32°
                Assert.True(Rocks.Density(c, 1, 1, 1, 0, 0.08) > 1.4 * flat, "crater rim");
                Assert.True(Rocks.Density(c, 1, 1, 0, 0.15, 0) > 10 * clear, "slopes are rocky outside the fields too");
                Assert.True(Rocks.Density(c, 1, 1, 1, 0.65, 0) < 0.3 * flat, "a 70° face sheds its rocks");
                Assert.True(Rocks.Density(c, 0.5, 1, 1, 0, 0) < flat);
            }
        }

        [Fact]
        public void Field_CoversAboutAThirdDense_InPatchesOfHundredsOfMetres()
        {
            int dense = 0, sparse = 0, clear = 0;
            var denseRuns = new List<double>();
            for (ulong seed = 1; seed <= 8; seed++)
            {
                var f = new RockField(seed * 0x9E3779B97F4A7C15UL);
                double r = 150_000 + 60_000 * seed;
                for (int line = 0; line < 12; line++)
                {
                    double lat = (line * 0.37) % 1.4 - 0.7, lon0 = line * 0.91;
                    bool inDense = false;
                    double run = 0;
                    for (int s = 0; s < 3000; s++)
                    {
                        double lon = lon0 + s * 5.0 / r;
                        double a = f.At(r * DetMath.Cos(lat) * DetMath.Cos(lon), r * DetMath.Sin(lat), r * DetMath.Cos(lat) * DetMath.Sin(lon));
                        if (a >= 0.75) dense++;
                        else if (a > 0.05) sparse++;
                        else clear++;
                        if (a >= 0.75) run += 5;
                        else if (inDense) { denseRuns.Add(run); run = 0; }
                        inDense = a >= 0.75;
                    }
                }
            }
            double total = dense + sparse + clear;
            double meanRun = denseRuns.Average();
            _out.WriteLine($"dense {dense / total:0.000}, sparse {sparse / total:0.000}, clear {clear / total:0.000}; mean dense crossing {meanRun:0} m over {denseRuns.Count}");
            Assert.InRange(dense / total, 0.25, 0.36);
            Assert.InRange(sparse / total, 0.1, 0.25);
            Assert.InRange(clear / total, 0.4, 0.65);
            Assert.InRange(meanRun, 100, 1000);
        }

        [Fact]
        public void DenseField_DrawsAFewThousandRocks()
        {
            // Rocks drawn around a camera standing in a field that covers every range, on the rockiest flat ground: each
            // half class drawn to the range of its largest rock (what the plugin's cells do; the shader fades the rest).
            double total = 0;
            var line = new List<string>();
            foreach (RockClass c in Enum.GetValues(typeof(RockClass)))
            {
                double lo = Rocks.ClassMinM(c), mid = Rocks.ClassSplitM(c), hi = Rocks.ClassMaxM(c);
                foreach (var (a, b) in new[] { (lo, mid), (mid, hi) })
                {
                    double perM2 = Rocks.PowerK * (1 / (a * a) - 1 / (b * b));
                    double range = Rocks.DrawRangeM(c, b);
                    double n = perM2 * DetMath.Pi * range * range;
                    total += n;
                    line.Add($"{c} {a:0.00}-{b:0.00} m to {range:0} m: {n:0}");
                }
            }
            _out.WriteLine(string.Join("; ", line) + $"; total {total:0}");
            Assert.InRange(total, 3000, 7000);
        }
    }
}
