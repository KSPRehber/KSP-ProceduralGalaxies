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
using ProceduralGalaxies.GoldenCheck;
using Xunit;
using Xunit.Abstractions;

namespace ProceduralGalaxies.Core.Tests.Sky
{
    public class SkySpriteTests
    {
        private static readonly GalaxyParameters P = SkyStarTests.P;
        private static readonly SectorCoord Home = SkyStarTests.Home;
        private static readonly GalaxyPosition Origin = GalaxyPosition.CentreOf(Home, P);
        private static readonly SkyRotation Rot = SkyStarTests.Rot;
        private static readonly DeepSkyGenerator Gen = new DeepSkyGenerator(SkyStarTests.Seed, P);

        private static readonly Lazy<SkySpriteSet> HomeSet = new Lazy<SkySpriteSet>(() => SkySpriteBuilder.Build(Gen, Origin));

        private static readonly DeepSkyKind[] FieldKinds =
            { DeepSkyKind.EmissionNebula, DeepSkyKind.ReflectionNebula, DeepSkyKind.DarkNebula, DeepSkyKind.OpenCluster };

        private readonly ITestOutputHelper _out;

        public SkySpriteTests(ITestOutputHelper output) => _out = output;

        private static DeepSkyObject Object(DeepSkyKind kind, GalaxyPosition at, double radiusLy, double luminosity, double opacity = 0,
            string address = "test") =>
            new DeepSkyObject(address, kind, "Test", at, radiusLy, luminosity,
                kind == DeepSkyKind.DarkNebula ? new SrgbColor(0.16f, 0.11f, 0.08f) : new SrgbColor(1f, 0.35f, 0.45f), opacity, 0,
                kind == DeepSkyKind.OpenCluster ? 100 : 0, null, null, 0);

        /// <summary>Distance from the origin to the nearest point of a sector.</summary>
        private static double NearestLy(SectorCoord s)
        {
            double size = P.SectorSizeLy, sum = 0;
            var (cx, cy, cz) = Origin.DeltaTo(new GalaxyPosition(s, 0, 0, 0), P);
            foreach (double lo in new[] { cx, cy, cz })
            {
                double o = lo > 0 ? lo : lo + size < 0 ? -(lo + size) : 0;
                sum += o * o;
            }
            return Math.Sqrt(sum);
        }

        private static IEnumerable<SectorCoord> Block(SectorCoord c, int half)
        {
            for (int z = -half; z <= half; z++)
            for (int y = -half; y <= half; y++)
            for (int x = -half; x <= half; x++)
                yield return new SectorCoord(c.X + x, c.Y + y, c.Z + z);
        }

        // --- the field-only deep-sky call -----------------------------------------------------------

        [Fact]
        public void FieldOnlyCall_ReturnsExactlyTheFieldObjectsOfTheFullCall()
        {
            foreach (ulong seed in new ulong[] { SkyStarTests.Seed, 0, 0xDEADBEEF })
            {
                var gen = new DeepSkyGenerator(seed, P);
                var sectors = new List<SectorCoord>();
                sectors.AddRange(Block(Home, 3));                       // the home neighbourhood, 343 sectors
                sectors.AddRange(Block(new SectorCoord(100, -50, 3), 1)); // inner disc
                sectors.AddRange(Block(new SectorCoord(0, 0, 40), 1));    // above the core
                sectors.Add(new SectorCoord(2000, 0, 0));                  // empty space
                // Sectors spread over the disc where the cheap call finds objects, and as many where it finds none.
                var rng = new Draw(seed ^ 0x5EC7);
                int withObjects = 0, without = 0;
                for (int i = 0; i < 40_000 && (withObjects < 60 || without < 60); i++)
                {
                    var s = new SectorCoord(rng.Int(-500, 500), rng.Int(-500, 500), rng.Int(-12, 12));
                    bool any = gen.GenerateField(s).Count > 0;
                    if (any && withObjects < 60) { sectors.Add(s); withObjects++; }
                    else if (!any && without < 60) { sectors.Add(s); without++; }
                }
                Assert.Equal(60, withObjects);

                int objects = 0;
                foreach (SectorCoord s in sectors)
                {
                    var full = gen.Generate(s).Where(o => FieldKinds.Contains(o.Kind)).ToList();
                    var field = gen.GenerateField(s);
                    Assert.Equal(full.Select(o => o.Address), field.Select(o => o.Address));
                    Assert.Equal(SystemDigest.Of(full), SystemDigest.Of(field));
                    Assert.All(field, o => Assert.Contains(o.Kind, FieldKinds));
                    objects += field.Count;
                }
                Assert.True(objects >= 60, $"{objects} field objects");
                _out.WriteLine($"seed {seed:X}: {sectors.Count} sectors, {objects} field objects, all identical");
            }
        }

        [Fact]
        public void FieldOnlyCall_IsMuchCheaperThanTheFullCall()
        {
            var gen = new DeepSkyGenerator(SkyStarTests.Seed, P);
            var sectors = Block(Home, 3).ToList();
            foreach (SectorCoord s in sectors.Take(8)) { gen.Generate(s); gen.GenerateField(s); } // JIT
            var sw = Stopwatch.StartNew();
            int a = 0;
            foreach (SectorCoord s in sectors) a += gen.Generate(s).Count;
            double full = sw.Elapsed.TotalMilliseconds;
            sw.Restart();
            int b = 0;
            for (int rep = 0; rep < 10; rep++)
                foreach (SectorCoord s in sectors) b += gen.GenerateField(s).Count;
            double field = sw.Elapsed.TotalMilliseconds / 10;
            _out.WriteLine($"{sectors.Count} sectors near home: Generate {full:F1} ms ({full * 1000 / sectors.Count:F0} µs/sector), " +
                           $"GenerateField {field:F2} ms ({field * 1000 / sectors.Count:F1} µs/sector), {full / field:F0}x faster");
            Assert.True(a >= b / 10);
            Assert.True(full > 20 * field, $"full {full:F1} ms, field {field:F2} ms");
        }

        // --- measuring one object -----------------------------------------------------------------

        [Fact]
        public void AngularSizeAndEnergy_MatchSkyExposureForKnownInputs()
        {
            SpriteMapping map = SpriteMapping.Default;
            DeepSkyObject neb = Object(DeepSkyKind.EmissionNebula, Origin.Offset(100, 0, 0, P), 10, 1e4);
            SkySprite s = SkySpriteBuilder.Measure(neb, Origin, P, map);
            double theta = Math.Atan(10.0 / 100);
            double m = SkySpriteBuilder.SolarAbsoluteVisualMagnitude - 2.5 * 4 + Photometry.DistanceModulus(100);
            double energy = SkyExposure.PointEnergy(m, map);
            double surface = energy / (Math.PI * Math.Tan(theta) * Math.Tan(theta));

            Assert.Equal(SkySpriteBlend.Additive, s.Blend);
            Assert.True(Double3.Distance(Double3.UnitX, s.Direction) < 1e-12);
            Assert.Equal(100, s.DistanceLy, 9);
            Assert.Equal(theta, s.AngularRadiusRad, 12);
            Assert.Equal(theta, s.TrueAngularRadiusRad, 12);
            Assert.Equal(m, s.Magnitude, 9);
            Assert.Equal(1, s.Energy / energy, 9);
            Assert.Equal(1, s.SurfaceBrightness / surface, 9);
            Assert.Equal(1, s.Intensity / SkyExposure.RadianceToPixel(surface), 9);
            // Mean pixel value × disc area in reference pixels gives the object's light back.
            Assert.Equal(1, s.Intensity * Math.PI * Math.Tan(theta) * Math.Tan(theta) / SkyExposure.ReferencePixelSolidAngle / energy, 9);
            Assert.Equal(1, s.DrawnEnergy / energy, 9);
            Assert.Equal(1.0, s.Transmission);
            Assert.False(s.ViewerInside);

            // Ten times further: a hundredth of the light on a hundredth of the area, so the same surface brightness.
            SkySprite far = SkySpriteBuilder.Measure(Object(DeepSkyKind.EmissionNebula, Origin.Offset(0, -1000, 0, P), 10, 1e4), Origin, P, map);
            Assert.Equal(0.01, far.Energy / s.Energy, 9);
            Assert.Equal(1, far.SurfaceBrightness / s.SurfaceBrightness, 9);
            Assert.Equal(Math.Atan(0.01), far.AngularRadiusRad, 12);

            // Smaller than the minimum: drawn at the minimum radius with the same total light.
            var opts = SkySpriteOptions.Default;
            SkySprite tiny = SkySpriteBuilder.Measure(Object(DeepSkyKind.OpenCluster, Origin.Offset(0, 0, 5000, P), 0.5, 500), Origin, P, map, opts);
            Assert.True(tiny.TrueAngularRadiusRad < opts.MinAngularRadiusRad);
            Assert.Equal(opts.MinAngularRadiusRad, tiny.AngularRadiusRad, 15);
            Assert.Equal(1, tiny.DrawnEnergy / tiny.Energy, 9);

            // Inside: clamped to the maximum radius, surface brightness kept and finite.
            SkySprite inside = SkySpriteBuilder.Measure(Object(DeepSkyKind.EmissionNebula, Origin.Offset(3, 0, 0, P), 10, 1e4), Origin, P, map);
            Assert.True(inside.ViewerInside);
            Assert.Equal(opts.MaxAngularRadiusRad, inside.AngularRadiusRad, 15);
            Assert.Equal(1, inside.SurfaceBrightness / s.SurfaceBrightness, 9);
            Assert.Equal(1, inside.Intensity / s.Intensity, 9);
            SkySprite centre = SkySpriteBuilder.Measure(Object(DeepSkyKind.EmissionNebula, Origin, 10, 1e4), Origin, P, map);
            Assert.True(centre.ViewerInside && double.IsFinite(centre.Intensity) && centre.Intensity > 0);

            // A fainter star limit shifts the whole exposure scale with it.
            SpriteMapping deep = map.WithLimitingMagnitude(7.5);
            Assert.Equal(1, SkySpriteBuilder.Measure(neb, Origin, P, deep).Energy / (energy * Math.Pow(10, 0.4)), 9);
        }

        [Fact]
        public void DarkNebulae_AbsorbWithTheirOpacity_AndDimWhatIsBehind()
        {
            DeepSkyObject cloud = Object(DeepSkyKind.DarkNebula, Origin.Offset(0, 80, 0, P), 8, 0, 0.7, "dark");
            SkySprite d = SkySpriteBuilder.Measure(cloud, Origin, P);
            Assert.Equal(SkySpriteBlend.Absorb, d.Blend);
            Assert.Equal(0.7, d.Opacity);
            Assert.Equal(0, d.Intensity);
            Assert.Equal(0, d.Energy);
            Assert.True(double.IsPositiveInfinity(d.Magnitude));
            Assert.Equal(Math.Atan(0.1), d.AngularRadiusRad, 12);

            DeepSkyObject behind = Object(DeepSkyKind.EmissionNebula, Origin.Offset(0, 400, 0, P), 20, 1e5, 0, "behind");
            DeepSkyObject front = Object(DeepSkyKind.ReflectionNebula, Origin.Offset(0, 30, 0, P), 2, 300, 0, "front");
            DeepSkyObject aside = Object(DeepSkyKind.OpenCluster, Origin.Offset(400, 0, 0, P), 5, 3000, 0, "aside");
            SkySpriteSet set = SkySpriteBuilder.FromObjects(new[] { behind, cloud, front, aside }, Origin, P);
            Assert.Equal(1, set.AbsorberCount);
            Assert.Equal(3, set.AdditiveCount);
            Assert.Same(cloud, set.Sprites[0].Source); // absorbing sprites first
            SkySprite b = set.Sprites.Single(x => x.Source == behind);
            Assert.Equal(0.3, b.Transmission, 12); // 1 − opacity at the cloud's centre
            Assert.Equal(1, b.Intensity / (0.3 * SkySpriteBuilder.Measure(behind, Origin, P).Intensity), 9);
            Assert.Equal(1.0, set.Sprites.Single(x => x.Source == front).Transmission);
            Assert.Equal(1.0, set.Sprites.Single(x => x.Source == aside).Transmission);

            // Generated dark nebulae near home come out the same way.
            SkySpriteSet home = HomeSet.Value;
            var dark = home.Sprites.Where(x => x.Kind == DeepSkyKind.DarkNebula).ToList();
            Assert.NotEmpty(dark);
            Assert.Equal(home.AbsorberCount, dark.Count);
            Assert.All(dark, x =>
            {
                Assert.Equal(SkySpriteBlend.Absorb, x.Blend);
                Assert.InRange(x.Opacity, 0.4, 0.95);
                Assert.Equal(x.Source.Opacity, x.Opacity);
            });
            Assert.All(home.Sprites.Take(home.AbsorberCount), x => Assert.Equal(SkySpriteBlend.Absorb, x.Blend));
            Assert.All(home.Sprites.Skip(home.AbsorberCount), x => Assert.Equal(SkySpriteBlend.Additive, x.Blend));
        }

        [Fact]
        public void WithoutGlows_TheSameDarkCloudsDimTheSameWay()
        {
            // The in-game sky with nebulae off (SkySettings.Nebulae, owner 2026-12-08) builds with no additive sprites and no
            // globular clusters; the dark clouds that dim the stars must not change.
            SkySpriteSet with = HomeSet.Value;
            SkySpriteSet without = SkySpriteBuilder.Build(Gen, Origin, new SkySpriteOptions(includeGlobularClusters: false, maxAdditive: 0));
            Assert.True(with.AdditiveCount > 0);
            Assert.Equal(0, without.AdditiveCount);
            Assert.Equal(with.AbsorberCount, without.AbsorberCount);
            Assert.Equal(with.Sprites.Take(with.AbsorberCount).Select(x => x.Source.Address), without.Sprites.Select(x => x.Source.Address));
            var rng = new Random(7);
            for (int i = 0; i < 2000; i++)
            {
                double z = 2 * rng.NextDouble() - 1, a = 2 * Math.PI * rng.NextDouble(), r = Math.Sqrt(1 - z * z);
                var dir = new Double3(r * Math.Cos(a), r * Math.Sin(a), z);
                double d = 10 + 2000 * rng.NextDouble();
                Assert.Equal(with.Transmission(dir, d), without.Transmission(dir, d));
            }
        }

        // --- the query ----------------------------------------------------------------------------

        [Fact]
        public void Build_ScansTheMarginAndKeepsObjectsThatReachTheRadius()
        {
            var opts = new SkySpriteOptions(radiusLy: 300, minIntensity: 0, maxAdditive: 100_000, maxAbsorbing: 100_000);
            SkySpriteSet set = SkySpriteBuilder.Build(Gen, Origin, opts);
            Assert.Equal(SkySpriteBuilder.SectorsWithin(Origin, 300 + DeepSkyGenerator.MaxRadiusLy, P).Count, set.SectorsScanned);

            // Brute force over a wider cube: every field object with any part within 300 ly, and nothing else.
            var expected = new SortedSet<string>(StringComparer.Ordinal);
            foreach (SectorCoord s in Block(Home, 10))
                foreach (DeepSkyObject o in Gen.GenerateField(s))
                    if (Origin.DistanceLy(o.Position, P) - o.RadiusLy <= 300 &&
                        (o.Kind == DeepSkyKind.DarkNebula ? Math.Atan(o.RadiusLy / Origin.DistanceLy(o.Position, P)) >= opts.MinAngularRadiusRad : true))
                        expected.Add(o.Address);
            var got = new SortedSet<string>(set.Sprites.Where(x => x.Kind != DeepSkyKind.GlobularCluster).Select(x => x.Source.Address), StringComparer.Ordinal);
            Assert.Equal(expected, got);
            Assert.NotEmpty(expected);
            Assert.Equal(Gen.GlobularClusters.Count, set.Sprites.Count(x => x.Kind == DeepSkyKind.GlobularCluster));

            // The margin: with a 300 ly radius, sectors are scanned out to 500 ly. Along +x the origin sits mid-sector, so the
            // sector 8 over starts 480 ly away (scanned) and the one 9 over 544 ly away (not).
            var sectors = new HashSet<SectorCoord>(SkySpriteBuilder.SectorsWithin(Origin, 500, P));
            Assert.Contains(new SectorCoord(Home.X + 8, 0, 0), sectors);
            Assert.DoesNotContain(new SectorCoord(Home.X + 9, 0, 0), sectors);
            foreach (SectorCoord s in Block(Home, 10))
                Assert.Equal(NearestLy(s) <= 500, sectors.Contains(s));

            // Objects just outside the radius count when they reach into it.
            DeepSkyObject reaching = Object(DeepSkyKind.EmissionNebula, Origin.Offset(450, 0, 0, P), 160, 1e5, 0, "reach");
            DeepSkyObject short_ = Object(DeepSkyKind.EmissionNebula, Origin.Offset(-450, 0, 0, P), 140, 1e5, 0, "short");
            SkySpriteSet two = SkySpriteBuilder.FromObjects(new[] { reaching, short_, reaching }, Origin, P, opts);
            Assert.Equal(new[] { "reach" }, two.Sprites.Select(x => x.Source.Address));
        }

        [Fact]
        public async Task Build_IsDeterministicAndCheap()
        {
            var sw = Stopwatch.StartNew();
            SkySpriteSet a = SkySpriteBuilder.Build(Gen, Origin);
            double ms = sw.Elapsed.TotalMilliseconds;
            SkySpriteSet b = await SkySpriteBuilder.BuildAsync(new DeepSkyGenerator(SkyStarTests.Seed, P), Origin);
            Assert.Equal(a.Sprites.Select(x => x.Source.Address), b.Sprites.Select(x => x.Source.Address));
            Assert.Equal(a.Sprites.Select(x => x.Intensity), b.Sprites.Select(x => x.Intensity));
            SkySpriteMesh ma = SkySpriteMesh.Pack(a, Rot), mb = SkySpriteMesh.Pack(b, Rot);
            Assert.Equal(ma.Positions, mb.Positions);
            Assert.Equal(ma.Uv0, mb.Uv0);
            Assert.Equal(ma.Uv1, mb.Uv1);
            Assert.Equal(ma.Colors, mb.Colors);
            Assert.True(a.AdditiveCount > 0);
            var kinds = a.Sprites.GroupBy(x => x.Kind).Select(g => $"{g.Key} {g.Count()}");
            _out.WriteLine($"Sprites within {SkySpriteOptions.Default.RadiusLy} ly of home: {a.SectorsScanned} sectors scanned, " +
                           $"{a.ObjectsConsidered} objects measured, {a.Sprites.Count} kept ({string.Join(", ", kinds)}) in {ms:F0} ms");
            foreach (SkySprite s in a.Sprites.Take(a.AbsorberCount + 5))
                _out.WriteLine($"  {s.Kind} {s.Source.Name}: {s.DistanceLy:F0} ly, radius {s.AngularRadiusRad * 180 / Math.PI:F2}°, " +
                               $"m {s.Magnitude:F1}, intensity {s.Intensity:G3}, opacity {s.Opacity:F2}");
        }

        // --- the mesh -----------------------------------------------------------------------------

        [Fact]
        public void Mesh_DirectionsCornersIndicesAndSizes()
        {
            SkySpriteSet set = HomeSet.Value;
            SkySpriteMesh mesh = SkySpriteMesh.Pack(set, Rot);
            int n = set.Sprites.Count, nAbs = set.AbsorberCount;
            Assert.Equal(n, mesh.SpriteCount);
            Assert.Equal(3 * 4 * n, mesh.Positions.Length);
            Assert.Equal(4 * 4 * n, mesh.Uv0.Length);
            Assert.Equal(2 * 4 * n, mesh.Uv1.Length);
            Assert.Equal(4 * 4 * n, mesh.Colors.Length);
            Assert.Equal(6 * nAbs, mesh.AbsorbingIndices.Length);
            Assert.Equal(6 * (n - nAbs), mesh.AdditiveIndices.Length);
            Assert.Equal(40, SkySpriteMesh.BytesPerVertex);
            Assert.Equal(mesh.Positions.Length * 4L + mesh.Uv0.Length * 4L + mesh.Uv1.Length * 4L + mesh.Colors.Length, mesh.VertexBytes);

            float[] cx = { -1, 1, 1, -1 }, cy = { -1, -1, 1, 1 };
            for (int k = 0; k < n; k++)
            {
                SkySprite s = set.Sprites[k];
                Double3 expected = SkyFrame.ToCube(Rot.Apply(s.Direction));
                bool absorb = k < nAbs;
                for (int v = 0; v < 4; v++)
                {
                    int vi = 4 * k + v;
                    SkyStarTests.AssertClose(expected, mesh.Positions[3 * vi], mesh.Positions[3 * vi + 1], mesh.Positions[3 * vi + 2]);
                    Assert.Equal(cx[v], mesh.Uv0[4 * vi]);
                    Assert.Equal(cy[v], mesh.Uv0[4 * vi + 1]);
                    Assert.Equal((float)s.AngularRadiusRad, mesh.Uv0[4 * vi + 2]);
                    Assert.Equal((float)(absorb ? s.Opacity : s.Intensity), mesh.Uv0[4 * vi + 3]);
                    Assert.Equal((float)(int)s.Kind, mesh.Uv1[2 * vi]);
                    Assert.Equal(absorb ? 1f : 0f, mesh.Uv1[2 * vi + 1]);
                    Assert.Equal(255, mesh.Colors[4 * vi + 3]);
                    // Corners sit on the tangent plane at the centre; the corner vertex is atan(√2 tan θ) away.
                    Double3 p = mesh.ExpandCorner(vi);
                    Double3 c = mesh.DirectionOf(k).Normalized();
                    Assert.Equal(1, Double3.Dot(p, c), 5);
                    double angle = Math.Atan2(Double3.Cross(c, p).Length, Double3.Dot(c, p));
                    Assert.Equal(Math.Atan(Math.Sqrt(2) * Math.Tan(mesh.Uv0[4 * vi + 2])), angle, 5);
                    Assert.True(p.Length <= mesh.BoundsRadius * (1 + 1e-5));
                }
                // The edge midpoints are exactly the angular radius from the centre.
                SkySpriteMesh.TangentBasis(mesh.DirectionOf(k), out Double3 e1, out Double3 e2);
                Double3 cc = mesh.DirectionOf(k).Normalized();
                double tan = Math.Tan(s.AngularRadiusRad);
                foreach (Double3 edge in new[] { cc + tan * e1, cc - tan * e2 })
                    Assert.Equal(s.AngularRadiusRad, Math.Atan2(Double3.Cross(cc, edge).Length, Double3.Dot(cc, edge)), 6);
                Assert.Equal(1, SkySpriteProfile.RadiusAtCorner(1, 0, s.AngularRadiusRad), 9);
            }
            // Submesh 0 draws only absorbing quads, submesh 1 only additive ones, each as two triangles per quad.
            Assert.All(mesh.AbsorbingIndices, i => Assert.InRange(i, 0, 4 * nAbs - 1));
            Assert.All(mesh.AdditiveIndices, i => Assert.InRange(i, 4 * nAbs, 4 * n - 1));
            var all = mesh.AbsorbingIndices.Concat(mesh.AdditiveIndices).ToArray();
            for (int q = 0; q < n; q++)
                Assert.Equal(new[] { 4 * q, 4 * q + 1, 4 * q + 2, 4 * q, 4 * q + 2, 4 * q + 3 }, all.Skip(6 * q).Take(6));
        }

        [Fact]
        public void Profile_HasUnitMeanAndAgreesWithTheShaderRadius()
        {
            // Mean of the emitter profile over the disc is the intensity: ∫ p(r) 2r dr = 1.
            const int steps = 200_000;
            double sum = 0;
            for (int i = 0; i < steps; i++)
            {
                double r = (i + 0.5) / steps;
                sum += SkySpriteProfile.EmitterPixel(1, r) * 2 * r / steps;
            }
            Assert.Equal(1, sum, 6);
            Assert.Equal(3, SkySpriteProfile.EmitterPixel(1, 0), 12);
            Assert.Equal(0, SkySpriteProfile.EmitterPixel(1, 1));
            Assert.Equal(0.25, SkySpriteProfile.AbsorberTransmission(0.75, 0), 12);
            Assert.Equal(1, SkySpriteProfile.AbsorberTransmission(0.75, 1.2));
            Assert.Equal(0.5, SkySpriteProfile.RadiusAtCorner(0.3, 0.4, 1e-4), 6); // small sprites: r ≈ |corner|
            Assert.Equal(1, SkySpriteProfile.RadiusAtCorner(0, 1, Math.PI / 3), 12);
        }

        [Fact]
        public void SpriteAt_NamesTheSmallestSpriteUnderTheCursor()
        {
            DeepSkyObject big = Object(DeepSkyKind.EmissionNebula, Origin.Offset(100, 0, 0, P), 30, 1e5, 0, "big");
            DeepSkyObject small = Object(DeepSkyKind.ReflectionNebula, Origin.Offset(200, 10, 0, P), 4, 400, 0, "small");
            SkySpriteMesh mesh = SkySpriteMesh.Pack(SkySpriteBuilder.FromObjects(new[] { big, small }, Origin, P), Rot);
            Double3 toSmall = SkyStarSelection.GalacticToCube(new Double3(200, 10, 0).Normalized(), Rot);
            Double3 toBig = SkyStarSelection.GalacticToCube(new Double3(100, -20, 0).Normalized(), Rot);
            Assert.Equal("small", mesh.Sprites[mesh.SpriteAt(toSmall)].Source.Address);
            Assert.Equal("big", mesh.Sprites[mesh.SpriteAt(toBig)].Source.Address);
            Assert.Equal(-1, mesh.SpriteAt(-toBig));
        }
    }
}
