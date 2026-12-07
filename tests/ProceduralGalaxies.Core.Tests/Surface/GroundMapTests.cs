using System;
using System.Collections.Generic;
using System.Linq;
using ProceduralGalaxies.Core.Imaging;
using ProceduralGalaxies.Core.Surface;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Surface
{
    /// <summary>The ground map and the material weights (texture plan step 2, docs/texture-plan.md §5).</summary>
    public class GroundMapTests
    {
        private static TerrainField Field(LandformKinds kind) => new TerrainField(LandformBodies.With(kind)[0].Spec);

        /// <summary>Directions around a landform's centre and over the sphere.</summary>
        private static IEnumerable<(double, double, double)> Directions(TerrainField f, int n)
        {
            for (int i = 0; i < n; i++)
            {
                SurfaceGenerator.FibonacciDirection(i, n, out double x, out double y, out double z);
                yield return (x, y, z);
            }
            foreach (LandformInfo l in f.PlacedLandforms)
            {
                for (int i = 0; i < n; i++)
                {
                    // A spiral out to the landform's reach.
                    double t = (i + 0.5) / n, a = i * 2.399963, r = t * Math.Min(0.3, l.RadiusM / f.Spec.RadiusM);
                    double ex = -l.Z, ez = l.X, el = Math.Sqrt(ex * ex + ez * ez);
                    if (el < 1e-6) { ex = 1; ez = 0; el = 1; }
                    ex /= el; ez /= el;
                    // North-ish = centre × east.
                    double nx = l.Y * ez, ny = l.Z * ex - l.X * ez, nz = -l.Y * ex;
                    double x = l.X + r * (Math.Cos(a) * ex + Math.Sin(a) * nx), y = l.Y + r * Math.Sin(a) * ny, z = l.Z + r * (Math.Cos(a) * ez + Math.Sin(a) * nz);
                    double len = Math.Sqrt(x * x + y * y + z * z);
                    yield return (x / len, y / len, z / len);
                }
            }
        }

        [Theory]
        [MemberData(nameof(LandformBodies.KindData), MemberType = typeof(LandformBodies))]
        public void TheMaterialSampleLeavesTheSampleAlone(LandformKinds kind)
        {
            foreach (var (_, _, spec) in LandformBodies.With(kind))
            {
                var f = new TerrainField(spec);
                foreach (var (x, y, z) in Directions(f, 600))
                {
                    SurfaceSample a = f.Sample(x, y, z);
                    SurfaceSample b = f.Sample(x, y, z, out GroundMaterial m);
                    Assert.Equal(a.Height, b.Height);
                    Assert.Equal(a.R, b.R);
                    Assert.Equal(a.G, b.G);
                    Assert.Equal(a.B, b.B);
                    Assert.Equal(a.A, b.A);
                    Assert.Equal(a.Biome, b.Biome);
                    Assert.Equal(a.Glow, b.Glow);
                    foreach (float w in new[] { m.Rock, m.Fines, m.Crust, m.Frost }) Assert.InRange(w, 0f, 1f);
                    Assert.InRange(m.StrataM, 0f, (float)Math.Max(1, f.StrataTopM) * 1.01f);
                }
            }
        }

        [Theory]
        [InlineData(LandformKinds.Mesas)]
        [InlineData(LandformKinds.DuneSeas)]
        [InlineData(LandformKinds.LavaLakes)]
        [InlineData(LandformKinds.RiftValleys)]
        public void MaterialsShowWhereTheLandformsAre(LandformKinds kind)
        {
            TerrainField f = Field(kind);
            float rock = 0, fines = 0, crust = 0, strata = 0;
            foreach (var (x, y, z) in Directions(f, 3000))
            {
                f.Sample(x, y, z, out GroundMaterial m);
                rock = Math.Max(rock, m.Rock);
                fines = Math.Max(fines, m.Fines);
                crust = Math.Max(crust, m.Crust);
                strata = Math.Max(strata, m.StrataM);
            }
            switch (kind)
            {
                case LandformKinds.Mesas:
                    Assert.True(rock > 0.5f, "mesa walls are rock: " + rock);
                    Assert.True(crust > 0.5f, "mesa caprock is crust: " + crust);
                    Assert.True(strata > 0.3 * f.StrataTopM, "strata reach up the walls: " + strata + " of " + f.StrataTopM);
                    break;
                case LandformKinds.DuneSeas: Assert.True(fines > 0.5f, "dune sand is fines: " + fines); break;
                case LandformKinds.LavaLakes: Assert.True(crust > 0.5f, "lava lakes are crust: " + crust); break;
                case LandformKinds.RiftValleys: Assert.True(rock > 0.5f, "rift scarps are rock: " + rock); break;
            }
        }

        [Fact]
        public void FaceCoordinatesRoundTrip()
        {
            for (int face = 0; face < GroundMap.FaceCount; face++)
            {
                GroundMap.Basis(face, out double nx, out double ny, out double nz, out double ux, out double uy, out double uz, out double vx, out double vy, out double vz);
                // U × V = N: right-handed, so normals from central differences point out.
                Assert.Equal(nx, uy * vz - uz * vy, 12);
                Assert.Equal(ny, uz * vx - ux * vz, 12);
                Assert.Equal(nz, ux * vy - uy * vx, 12);
                for (double u = -1.5; u <= 1.5; u += 0.37)
                    for (double v = -1.5; v <= 1.5; v += 0.41)
                    {
                        GroundMap.FromFace(face, u, v, out double x, out double y, out double z);
                        Assert.Equal(1, x * x + y * y + z * z, 12);
                        Assert.True(GroundMap.ToFace(face, x, y, z, out double u2, out double v2));
                        Assert.Equal(u, u2, 10);
                        Assert.Equal(v, v2, 10);
                    }
            }
            for (int i = 0; i < 500; i++)
            {
                SurfaceGenerator.FibonacciDirection(i, 500, out double x, out double y, out double z);
                int face = GroundMap.FaceOf(x, y, z);
                Assert.True(GroundMap.ToFace(face, x, y, z, out double u, out double v));
                Assert.InRange(u, -1.0000001, 1.0000001);
                Assert.InRange(v, -1.0000001, 1.0000001);
            }
        }

        /// <summary>The mesa field's face and the lattice indices of its centre at <paramref name="level"/>.</summary>
        private static (int Face, int I, int J) Centre(TerrainField f, GroundMapSettings s, int level)
        {
            LandformInfo l = f.PlacedLandforms.First(k => k.Kind == LandformKinds.Mesas);
            int face = GroundMap.FaceOf(l.X, l.Y, l.Z);
            GroundMap.ToFace(face, l.X, l.Y, l.Z, out double u, out double v);
            double d = GroundMap.TexelFace(s, f.Spec.RadiusM, level);
            return (face, (int)Math.Floor(u / d), (int)Math.Floor(v / d));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(3)]
        public void ABlockEqualsTheSameTexelsOfALargerBlock(int level)
        {
            TerrainField f = Field(LandformKinds.Mesas);
            var s = new GroundMapSettings(64, 8, 6, 2);
            var (face, ci, cj) = Centre(f, s, level);
            var big = GroundMap.Bake(f, s, new GroundMapRect(face, level, ci - 12, cj - 12, 24, 24));
            var small = GroundMap.Bake(f, s, new GroundMapRect(face, level, ci - 4, cj, 8, 4));
            for (int j = 0; j < 4; j++)
                for (int i = 0; i < 8; i++)
                {
                    int bs = ((j + 12) * 24 + (i + 8)) * 4, ss = (j * 8 + i) * 4;
                    for (int c = 0; c < 4; c++)
                    {
                        Assert.Equal(big.ColourStrata[bs + c], small.ColourStrata[ss + c]);
                        Assert.Equal(big.Normal[bs + c], small.Normal[ss + c]);
                        Assert.Equal(big.Weights[bs + c], small.Weights[ss + c]);
                    }
                    Assert.Equal(big.Heights[(j + 12) * 24 + i + 8], small.Heights[j * 8 + i]);
                }
            // The same block twice: the same bytes.
            var again = GroundMap.Bake(f, s, new GroundMapRect(face, level, ci - 4, cj, 8, 4));
            Assert.Equal(small.ColourStrata, again.ColourStrata);
            Assert.Equal(small.Normal, again.Normal);
            Assert.Equal(small.Weights, again.Weights);
            // Baked into a reused tile that held another block: the same bytes.
            var other = GroundMap.Bake(f, s, new GroundMapRect(face, level, ci + 40, cj - 9, 8, 4));
            var reused = GroundMap.Bake(f, s, new GroundMapRect(face, level, ci - 4, cj, 8, 4), other);
            Assert.Same(other, reused);
            Assert.Equal(small.ColourStrata, reused.ColourStrata);
            Assert.Equal(small.Normal, reused.Normal);
            Assert.Equal(small.Weights, reused.Weights);
            Assert.Equal(small.Heights, reused.Heights);
        }

        [Fact]
        public void NormalsAreUnitAndFaceUp()
        {
            TerrainField f = Field(LandformKinds.Mesas);
            var s = new GroundMapSettings(64, 8, 6, 2);
            var (face, ci, cj) = Centre(f, s, 2);
            var tile = GroundMap.Bake(f, s, new GroundMapRect(face, 2, ci - 16, cj - 16, 32, 32));
            double upSum = 0, steep = 0;
            for (int t = 0; t < 32 * 32; t++)
            {
                double x = tile.Normal[t * 4 + 3] / 255.0 * 2 - 1, y = tile.Normal[t * 4 + 1] / 255.0 * 2 - 1;
                double zz = 1 - x * x - y * y;
                Assert.True(zz > -0.02, "normal xy inside the unit disc: " + x + ", " + y);
                upSum += Math.Sqrt(Math.Max(0, zz));
                if (zz < 0.92) steep++; // steeper than about 16°
            }
            Assert.True(upSum / 1024 > 0.85, "the ground faces up on the whole: " + upSum / 1024);
            Assert.True(steep > 0, "a mesa field has walls");
            Assert.Equal(34 * 34 * 4, tile.Samples); // 2 × 2 samples per texel and per texel of the ring
        }

        [Fact]
        public void EncodedBlocksStayCloseToTheBake()
        {
            TerrainField f = Field(LandformKinds.Mesas);
            var s = new GroundMapSettings(64, 8, 6, 2);
            var (face, ci, cj) = Centre(f, s, 1);
            var tile = GroundMap.Bake(f, s, new GroundMapRect(face, 1, ci - 16, cj - 16, 32, 32));
            foreach (var (raw, enc) in new[] { (tile.ColourStrata, tile.EncodeColourStrata()), (tile.Normal, tile.EncodeNormal()), (tile.Weights, tile.EncodeWeights()) })
            {
                Assert.Equal(32 * 32, enc.Length); // BC3: 16 bytes per 4 × 4 block
                byte[] back = Dxt.DecodeLevel0(enc, 32, 32, true);
                double sum = 0;
                for (int i = 0; i < raw.Length; i++) sum += Math.Abs(raw[i] - back[i]);
                Assert.True(sum / raw.Length < 6, "mean BC3 error " + sum / raw.Length);
            }
        }

        [Fact]
        public void WindowsBakeOnlyWhatTheyGain()
        {
            var s = new GroundMapSettings(128, 8, 4, 2);
            const double R = 600_000;
            var w = new GroundMapWindows(s, R);
            GroundMap.FromFace(4, 0.1, -0.2, out double x, out double y, out double z);
            List<GroundMapRect> first = w.Update(x, y, z);
            Assert.Equal(4, first.Count);
            Assert.All(first, r => Assert.Equal(128 * 128, r.Texels));
            Assert.Equal(4, w.Face);
            Assert.Empty(w.Update(x, y, z));
            // A small move stays inside the slack.
            GroundMap.FromFace(4, 0.1 + 10 * 8 / R, -0.2, out x, out y, out z);
            Assert.Empty(w.Update(x, y, z));
            // Moves of every size: what is baked is exactly the new window minus the old one.
            var rng = new Random(7);
            double u = 0.1, v = -0.2;
            for (int step = 0; step < 40; step++)
            {
                var old = new (int, int)[4];
                for (int k = 0; k < 4; k++) { w.Origin(k, out int oi, out int oj); old[k] = (oi, oj); }
                u += (rng.NextDouble() - 0.5) * 0.004 * (1 + step % 5);
                v += (rng.NextDouble() - 0.5) * 0.004 * (1 + step % 3);
                GroundMap.FromFace(4, u, v, out x, out y, out z);
                List<GroundMapRect> bake = w.Update(x, y, z);
                for (int k = 0; k < 4; k++)
                {
                    w.Origin(k, out int ni, out int nj);
                    var gained = new HashSet<(int, int)>();
                    for (int j = nj; j < nj + 128; j++)
                        for (int i = ni; i < ni + 128; i++)
                            if (i < old[k].Item1 || i >= old[k].Item1 + 128 || j < old[k].Item2 || j >= old[k].Item2 + 128) gained.Add((i, j));
                    var baked = new HashSet<(int, int)>();
                    foreach (GroundMapRect r in bake.Where(r => r.Level == k))
                        for (int j = r.J0; j < r.J0 + r.Height; j++)
                            for (int i = r.I0; i < r.I0 + r.Width; i++)
                                Assert.True(baked.Add((i, j)), "a texel baked twice in one update");
                    Assert.True(gained.SetEquals(baked), $"level {k}: baked {baked.Count}, gained {gained.Count}");
                    Assert.Equal(0, ni % s.Stride);
                    Assert.Equal(0, nj % s.Stride);
                }
            }
            // Another face: everything again.
            GroundMap.FromFace(0, 0, 0, out x, out y, out z);
            List<GroundMapRect> moved = w.Update(x, y, z);
            Assert.Equal(0, w.Face);
            Assert.Equal(4, moved.Count);
        }

        [Fact]
        public void MaterialSlotsNameFamiliesOfTheirKind()
        {
            var fines = new[] { GroundFamily.Sand, GroundFamily.RustDust, GroundFamily.CarbonSoot, GroundFamily.Soil };
            var crust = new[] { GroundFamily.Basalt, GroundFamily.SulfurCrust, GroundFamily.Regolith, GroundFamily.WaterIce };
            var frost = new[] { GroundFamily.Snow, GroundFamily.NitrogenFrost };
            int withFines = 0, withCrust = 0;
            foreach (var (b, k) in LandformBodies.All)
            {
                SurfaceSpec? spec = SurfaceGenerator.Generate(b, k);
                if (spec == null) continue;
                GroundLook look = GroundLook.For(spec);
                GroundFamily[] f = look.Families;
                if (look.FinesSlot >= 0) { Assert.Contains(f[look.FinesSlot], fines); withFines++; }
                if (look.CrustSlot >= 0) { Assert.Contains(f[look.CrustSlot], crust); withCrust++; }
                if (look.FrostSlot >= 0) Assert.Contains(f[look.FrostSlot], frost);
                foreach (int s in new[] { look.FinesSlot, look.CrustSlot, look.FrostSlot }) Assert.InRange(s, -1, 2);
                // No material: the plain band and slope weight.
                Assert.Equal(Rocks.GroundWeight(look, 0.4, 0.05), Rocks.GroundWeight(look, 0.4, 0.05, default));
                // All rock: the steep family's weight.
                Assert.Equal(Rocks.FamilyWeight(look.Steep), Rocks.GroundWeight(look, 0.4, 0.0, new GroundMaterial { Rock = 1 }), 9);
                if (look.CrustSlot >= 0)
                    Assert.Equal(Rocks.FamilyWeight(f[look.CrustSlot]), Rocks.GroundWeight(look, 0.1, 0.0, new GroundMaterial { Crust = 1 }), 9);
            }
            Assert.True(withFines > 10 && withCrust > 10, $"fines on {withFines}, crust on {withCrust} bodies");
        }

        [Fact]
        public void TheStrataTableHasTheBodysBeds()
        {
            TerrainField mesa = Field(LandformKinds.Mesas);
            byte[] a = mesa.StrataTable(256, mesa.StrataTopM / 256);
            Assert.Equal(a, mesa.StrataTable(256, mesa.StrataTopM / 256));
            Assert.True(a.Where((b, i) => i % 4 != 3).Distinct().Count() > 3, "several bed colours");
            TerrainField dunes = Field(LandformKinds.DuneSeas);
            if (dunes.Spec.Landforms.MesaFieldCount == 0)
            {
                Assert.Equal(0.0, dunes.StrataTopM);
                Assert.All(dunes.StrataTable(16, 10).Where((b, i) => i % 4 != 3), b => Assert.Equal(128, b));
            }
        }
    }
}
