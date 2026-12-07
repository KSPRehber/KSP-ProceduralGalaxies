using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.DeepSky;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.MapData;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Orbits;
using ProceduralGalaxies.Core.Sky;
using Xunit;
using Xunit.Abstractions;

namespace ProceduralGalaxies.Core.Tests.Sky
{
    public class SkyStarTests
    {
        internal const ulong Seed = 0xC0FFEE;
        internal static readonly GalaxyParameters P = GalaxyParameters.Default;
        internal static readonly SectorCoord Home = new SectorCoord(420, 0, 0);
        internal static readonly SkyRotation Rot = SkyFrame.ForSystem(new Vbid(Seed, Home, 7));

        private static readonly Lazy<VisibleStarList> SkyLazy = new Lazy<VisibleStarList>(() => SkyFrom(Home));
        internal static VisibleStarList Sky => SkyLazy.Value;

        private readonly ITestOutputHelper _out;

        public SkyStarTests(ITestOutputHelper output) => _out = output;

        internal static VisibleStarList SkyFrom(SectorCoord centre)
        {
            var sectors = new List<SectorCoord>();
            for (int z = -2; z <= 2; z++)
            for (int y = -2; y <= 2; y++)
            for (int x = -2; x <= 2; x++)
                sectors.Add(new SectorCoord(centre.X + x, centre.Y + y, centre.Z + z));
            var q = new VisibleStarQuery(new SectorGenerator(Seed, P));
            return q.Run(new VisibleStarRequest(GalaxyPosition.CentreOf(centre, P), sectors, 6.5, 1500));
        }

        internal static void AssertClose(Double3 expected, float x, float y, float z, double tolerance = 1e-6)
        {
            double e = Math.Sqrt((expected.X - x) * (expected.X - x) + (expected.Y - y) * (expected.Y - y) + (expected.Z - z) * (expected.Z - z));
            Assert.True(e < tolerance, $"expected {expected}, got ({x}, {y}, {z})");
        }

        /// <summary>Random unit directions with magnitudes in [−1.5, 6.5), brightest first.</summary>
        private static VisibleStarList Synthetic(int n, ulong seed = 1)
        {
            var d = new Draw(seed);
            var stars = new VisibleStar[n];
            for (int i = 0; i < n; i++)
            {
                Double3 v;
                do v = new Double3(d.Normal(), d.Normal(), d.Normal()); while (v.LengthSquared < 1e-6);
                float m = (float)(-1.5 + 8.0 * i / n);
                stars[i] = new VisibleStar(v.Normalized(), m, new SrgbColor((float)d.Uniform(), (float)d.Uniform(), (float)d.Uniform()),
                    new Vbid(Seed, Home, i), 10 + 300 * d.Uniform());
            }
            return new VisibleStarList(GalaxyPosition.CentreOf(Home, P), stars, n, 0);
        }

        [Fact]
        public void Directions_AreTheCubeOfTheRotatedInput()
        {
            foreach (SkyRotation r in new[] { Rot, SkyFrame.Home, SkyRotation.Identity })
            {
                SkyStarMesh mesh = SkyStarPacker.Pack(Sky, r);
                Assert.True(mesh.StarCount > 300, $"{mesh.StarCount} stars");
                for (int k = 0; k < mesh.StarCount; k++)
                {
                    VisibleStar src = Sky.Stars[mesh.SourceIndices[k]];
                    Assert.Equal(src.Id, mesh.Ids[k]);
                    Double3 expected = SkyFrame.ToCube(r.Apply(src.Direction));
                    for (int v = 0; v < 4; v++)
                    {
                        int p = 3 * (4 * k + v);
                        AssertClose(expected, mesh.Positions[p], mesh.Positions[p + 1], mesh.Positions[p + 2]);
                    }
                    Assert.True(Double3.Distance(expected, mesh.DirectionOf(k)) < 1e-6);
                }
                Assert.Equal(r, mesh.Rotation);
                Assert.Equal(Sky.Origin, mesh.Origin);
            }
            // Identity is the plain swizzle: galactic north is cube-local +y.
            var north = new VisibleStarList(Sky.Origin, new[] { new VisibleStar(Double3.UnitZ, 0, SrgbColor.White, new Vbid(Seed, Home, 1), 5) }, 1, 0);
            Assert.Equal(new Double3(0, 1, 0), SkyStarPacker.Pack(north, SkyRotation.Identity).DirectionOf(0));
        }

        [Fact]
        public void CornersIndicesAndPerStarValues_FormValidQuads()
        {
            SpriteMapping map = SpriteMapping.Default;
            SkyStarMesh mesh = SkyStarPacker.Pack(Sky, Rot, map);
            float[] cx = { -1, 1, 1, -1 }, cy = { -1, -1, 1, 1 };
            for (int k = 0; k < mesh.StarCount; k++)
            {
                VisibleStar src = Sky.Stars[mesh.SourceIndices[k]];
                SpriteAppearance look = map.Map(src.ApparentMagnitude);
                var (lr, lg, lb) = src.Color.ToLinear();
                for (int v = 0; v < 4; v++)
                {
                    int u = 4 * (4 * k + v), c = 4 * (4 * k + v);
                    Assert.Equal(cx[v], mesh.Uv0[u]);
                    Assert.Equal(cy[v], mesh.Uv0[u + 1]);
                    Assert.Equal(look.SizePx, mesh.Uv0[u + 2]);
                    Assert.Equal(src.ApparentMagnitude, mesh.Uv0[u + 3]);
                    Assert.Equal((byte)Math.Max(1, Math.Round(look.Alpha * 255.0)), mesh.Colors[c + 3]);
                    Assert.Equal((byte)Math.Round(lr * 255), mesh.Colors[c]);
                    Assert.Equal((byte)Math.Round(lg * 255), mesh.Colors[c + 1]);
                    Assert.Equal((byte)Math.Round(lb * 255), mesh.Colors[c + 2]);
                }
                // Two triangles over the four corners of this star, both wound the same way in corner space.
                var tri = mesh.Indices.Skip(6 * k).Take(6).ToArray();
                Assert.Equal(new[] { 4 * k, 4 * k + 1, 4 * k + 2, 4 * k, 4 * k + 2, 4 * k + 3 }, tri);
                Assert.Equal(4, tri.Distinct().Count());
                for (int t = 0; t < 2; t++)
                {
                    int a = tri[3 * t] - 4 * k, b = tri[3 * t + 1] - 4 * k, c = tri[3 * t + 2] - 4 * k;
                    double area = (cx[b] - cx[a]) * (cy[c] - cy[a]) - (cy[b] - cy[a]) * (cx[c] - cx[a]);
                    Assert.Equal(4.0, area); // counter-clockwise, each half of the 2 × 2 quad (twice its area of 2)
                }
            }
            Assert.All(mesh.Indices, i => Assert.InRange(i, 0, mesh.VertexCount - 1));
        }

        [Fact]
        public void StarsTheMappingDoesNotDraw_AreLeftOut()
        {
            SpriteMapping bright = SpriteMapping.Default.WithLimitingMagnitude(4.0);
            SkyStarMesh mesh = SkyStarPacker.Pack(Sky, Rot, bright);
            int expected = Sky.Stars.Count(s => bright.Map(s.ApparentMagnitude).Visible);
            Assert.Equal(expected, mesh.StarCount);
            Assert.True(expected > 0 && expected < Sky.Stars.Count);
            for (int k = 1; k < mesh.StarCount; k++) Assert.True(mesh.SourceIndices[k] > mesh.SourceIndices[k - 1]);
            Assert.All(Enumerable.Range(0, mesh.StarCount), k => Assert.True(mesh.MagnitudeOf(k) < 4.0f));
        }

        [Fact]
        public void LayoutSizes_MatchTheDocumentedStreams()
        {
            const int n = 20_000;
            VisibleStarList list = Synthetic(n);
            var sw = Stopwatch.StartNew();
            SkyStarMesh mesh = SkyStarPacker.Pack(list, Rot);
            sw.Stop();
            Assert.Equal(n, mesh.StarCount); // every synthetic star is brighter than the default limit
            Assert.Equal(4 * n, mesh.VertexCount);
            Assert.Equal(3 * 4 * n, mesh.Positions.Length);
            Assert.Equal(4 * 4 * n, mesh.Uv0.Length);
            Assert.Equal(4 * 4 * n, mesh.Colors.Length);
            Assert.Equal(6 * n, mesh.Indices.Length);
            Assert.Equal(n, mesh.Ids.Length);
            Assert.Equal(n, mesh.SourceIndices.Length);
            Assert.Equal(32, SkyStarMesh.BytesPerVertex);
            Assert.Equal(2_560_000, mesh.VertexBytes);
            Assert.Equal(480_000, mesh.IndexBytes);
            long actual = mesh.Positions.Length * 4L + mesh.Uv0.Length * 4L + mesh.Colors.Length;
            Assert.Equal(mesh.VertexBytes, actual);
            _out.WriteLine($"Packed {n} stars in {sw.Elapsed.TotalMilliseconds:F1} ms: {mesh.VertexBytes / 1e6:F2} MB vertices, {mesh.IndexBytes / 1e6:F2} MB indices");
        }

        [Fact]
        public async Task Packing_IsDeterministic()
        {
            SkyStarMesh a = SkyStarPacker.Pack(Sky, Rot);
            SkyStarMesh b = await SkyStarPacker.PackAsync(Sky, Rot);
            Assert.Equal(a.Positions, b.Positions);
            Assert.Equal(a.Uv0, b.Uv0);
            Assert.Equal(a.Colors, b.Colors);
            Assert.Equal(a.Indices, b.Indices);
            Assert.Equal(a.Ids, b.Ids);
            Assert.Equal(a.SourceIndices, b.SourceIndices);
        }

        [Fact]
        public void Selection_MapsAPickBackToTheStarsVbid()
        {
            SkyStarMesh mesh = SkyStarPacker.Pack(Sky, Rot);
            AngularPicker picker = mesh.CreatePicker();
            Assert.Equal(mesh.StarCount, picker.Count);
            AngularPicker listPicker = AngularPicker.Build(Sky.Stars);
            double fov = 60 * Math.PI / 180;
            for (int k = 0; k < mesh.StarCount; k += 7)
            {
                Double3 ray = mesh.DirectionOf(k);
                Assert.Equal(mesh.Ids[k], SkyStarSelection.IdOf(mesh, picker.Pick(ray, 1e-6)));
                SkyStarPick hit = SkyStarSelection.Pick(mesh, picker, ray, fov, 1080, 0.01);
                Assert.Equal(k, hit.Star);
                Assert.Equal(mesh.Ids[k], hit.Id);
                // Decision 5's route: the ray in galactic axes, picked on the galactic list.
                Double3 g = SkyStarSelection.CubeToGalactic(ray, Rot);
                Assert.Equal(mesh.Ids[k], SkyStarSelection.IdOfListPick(mesh, listPicker.Pick(g, 1e-6)));
                Assert.Equal(k, SkyStarSelection.PackedIndexOf(mesh, mesh.SourceIndices[k]));
            }
            // The default 8 px threshold picks the brightest star near the click.
            SkyStarPick near = SkyStarSelection.Pick(mesh, picker, mesh.DirectionOf(0), fov, 1080);
            Assert.Equal(mesh.Ids[0], near.Id);
            Assert.Null(SkyStarSelection.IdOf(mesh, PickResult.None));

            // A star in the list that is not drawn cannot be selected.
            SkyStarMesh bright = SkyStarPacker.Pack(Sky, Rot, SpriteMapping.Default.WithLimitingMagnitude(4.0));
            int faint = Enumerable.Range(0, Sky.Stars.Count).First(i => Sky.Stars[i].ApparentMagnitude > 4.5);
            Assert.Equal(-1, SkyStarSelection.PackedIndexOf(bright, faint));
            Assert.Null(SkyStarSelection.IdOfListPick(bright, new PickResult(faint, 0)));

            var gal = new Double3(0.2, -0.7, 0.4).Normalized();
            Assert.True(Double3.Distance(gal, SkyStarSelection.CubeToGalactic(SkyStarSelection.GalacticToCube(gal, Rot), Rot)) < 1e-15);
        }

        [Fact]
        public void ADarkNebula_DimsOnlyTheStarsBehindIt()
        {
            GalaxyPosition origin = GalaxyPosition.CentreOf(Home, P);
            var cloud = new DeepSkyObject("test/DN", DeepSkyKind.DarkNebula, "Test Cloud", origin.Offset(50, 0, 0, P), 5, 0,
                new SrgbColor(0.16f, 0.11f, 0.08f), 0.8, 0, 0, null, null, 0);
            SkySpriteSet dust = SkySpriteBuilder.FromObjects(new[] { cloud }, origin, P);
            Assert.Equal(1, dust.AbsorberCount);
            Double3 off = new Double3(1, 0.05, 0).Normalized(); // 2.9° from the centre, inside the 5.7° disc
            var stars = new[]
            {
                new VisibleStar(Double3.UnitX, 3f, SrgbColor.White, new Vbid(Seed, Home, 1), 100), // behind, at the centre
                new VisibleStar(Double3.UnitX, 3f, SrgbColor.White, new Vbid(Seed, Home, 2), 10),  // in front
                new VisibleStar(Double3.UnitY, 3f, SrgbColor.White, new Vbid(Seed, Home, 3), 100), // elsewhere
                new VisibleStar(off, 3f, SrgbColor.White, new Vbid(Seed, Home, 4), 100),           // behind, off centre
            };
            var list = new VisibleStarList(origin, stars, 4, 0);
            SkyStarMesh mesh = SkyStarPacker.Pack(list, Rot, null, dust);
            Assert.Equal(4, mesh.StarCount);
            Assert.Equal(2, mesh.StarsDimmed);
            Assert.Equal(3 - 2.5 * Math.Log10(1 - 0.8), mesh.MagnitudeOf(0), 4);
            Assert.Equal(3f, mesh.MagnitudeOf(1));
            Assert.Equal(3f, mesh.MagnitudeOf(2));
            double theta = Math.Atan(5.0 / 50);
            double r = Math.Atan2(0.05, 1) / theta;
            Assert.Equal(3 - 2.5 * Math.Log10(SkySpriteProfile.AbsorberTransmission(0.8, r)), mesh.MagnitudeOf(3), 4);
            Assert.True(mesh.MagnitudeOf(3) < mesh.MagnitudeOf(0));
            Assert.Equal(1, dust.Transmission(Double3.UnitX, 49));
            // Without the dust, nothing changes.
            Assert.Equal(0, SkyStarPacker.Pack(list, Rot).StarsDimmed);
        }
    }
}
