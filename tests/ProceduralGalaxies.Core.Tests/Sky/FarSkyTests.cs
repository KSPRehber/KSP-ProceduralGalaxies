using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Imaging;
using ProceduralGalaxies.Core.MapData;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Orbits;
using ProceduralGalaxies.Core.Sky;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Sky
{
    public class FarSkyFacesTests
    {
        [Fact]
        public void LocateInvertsDirection_OnEveryFace()
        {
            for (int f = 0; f < 6; f++)
                for (double sc = -0.95; sc < 1; sc += 0.35)
                    for (double tc = -0.95; tc < 1; tc += 0.35)
                    {
                        Double3 d = FarSkyFaces.Direction((FarSkyFace)f, sc, tc);
                        FarSkyFace back = FarSkyFaces.Locate(d * 3.7, out double s2, out double t2);
                        Assert.Equal((FarSkyFace)f, back);
                        Assert.Equal(sc, s2, 12);
                        Assert.Equal(tc, t2, 12);
                    }
        }

        [Fact]
        public void FacesFollowTheCubeMapTable()
        {
            // Face centres lie on their axes; on +X, sc runs toward −Z and tc toward −Y (row 0 at the top).
            var axes = new[] { Double3.UnitX, -Double3.UnitX, Double3.UnitY, -Double3.UnitY, Double3.UnitZ, -Double3.UnitZ };
            for (int f = 0; f < 6; f++) Assert.Equal(axes[f], FarSkyFaces.Direction((FarSkyFace)f, 0, 0));
            Assert.Equal(new Double3(1, -1, -1), FarSkyFaces.Direction(FarSkyFace.PositiveX, 1, 1));
            Assert.Equal(new Double3(1, 1, 1), FarSkyFaces.Direction(FarSkyFace.PositiveY, 1, 1));
            Assert.Equal(new Double3(1, -1, 1), FarSkyFaces.Direction(FarSkyFace.PositiveZ, 1, 1));
            Assert.Equal(new Double3(-1, -1, -1), FarSkyFaces.Direction(FarSkyFace.NegativeZ, 1, 1));
        }

        [Fact]
        public void TexelSolidAnglesCoverTheSphere()
        {
            const int n = 64;
            double sum = 0;
            for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++)
                    sum += FarSkyFaces.TexelSolidAngle(2.0 * (i + 0.5) / n - 1, 2.0 * (j + 0.5) / n - 1, n);
            Assert.True(Math.Abs(6 * sum / (4 * Math.PI) - 1) < 1e-3, $"{6 * sum} sr");
        }

        [Fact]
        public void CubeDirectionsAreTheSkyFrameSwizzle()
        {
            SkyRotation r = SkyFrame.Home;
            var g = new Double3(0.2, -0.7, 0.4).Normalized();
            Double3 c = FarSkyFaces.GalacticToCube(g, r);
            Assert.True(Double3.Distance(SkyFrame.ToCube(r.Apply(g)), c) < 1e-15);
            Assert.True(Double3.Distance(FarSkyFaces.CubeToGalactic(c, r), g) < 1e-14);
        }
    }

    public class FarSkyTests
    {
        private const ulong Seed = 0x92678FBC1719A9CBUL;
        private static readonly GalaxyParameters Galaxy = GalaxyParameters.Default;

        private static FarSkyRequest Request(FarSkySettings settings, SkyRotation? rotation = null, GalaxyPosition? viewer = null,
            double resolve = 256, IFarSkyClouds? clouds = null) =>
            new FarSkyRequest(Seed, Galaxy, viewer ?? HomeSystem.Position(Galaxy), rotation ?? SkyFrame.Home, resolve, SpriteMapping.Default, settings, clouds);

        private static FarSkySettings Small(bool points = false, double pointLimit = 10, double patchiness = 0.9, int face = 32, int diffuse = 32,
            bool dither = false, int threads = -1) =>
            new FarSkySettings(faceResolution: face, diffuseResolution: diffuse, pointLimitMagnitude: pointLimit, dustPatchiness: patchiness,
                includePoints: points, dither: dither, maxDegreeOfParallelism: threads);

        [Fact]
        public void Population_MatchesTheMapsPopulationAverage()
        {
            foreach (var (mine, map) in new[] { (FarSkyPopulation.Disc, PopulationAverage.Disc), (FarSkyPopulation.Halo, PopulationAverage.Halo) })
            {
                Assert.Equal(map.MeanVFlux, mine.MeanVFlux, map.MeanVFlux * 1e-12);
                Assert.Equal(map.VFluxR, mine.MeanR, map.VFluxR * 1e-12);
                Assert.Equal(map.VFluxB, mine.MeanB, map.VFluxB * 1e-12);
                mine.FaintFlux(double.NegativeInfinity, out double r, out double g, out double b);
                Assert.Equal(map.VFluxR, r, map.VFluxR * 1e-9);
                Assert.Equal(map.VFluxG, g, map.VFluxG * 1e-9);
                Assert.Equal(map.VFluxB, b, map.VFluxB * 1e-9);
                // Fainter cuts leave less light; the bins hold every emitting sample once.
                double last = double.MaxValue;
                for (double cut = -8; cut < 20; cut += 0.5)
                {
                    mine.FaintFlux(cut, out _, out double gg, out _);
                    Assert.True(gg <= last);
                    last = gg;
                }
                int held = 0;
                for (int i = 0; i < mine.BinCount; i++) held += mine.BinStart[i + 1] - mine.BinStart[i];
                Assert.Equal(mine.MagV.Count(m => !double.IsPositiveInfinity(m)), held);
                for (int i = 0; i < mine.BinCount; i++)
                    for (int k = mine.BinStart[i]; k < mine.BinStart[i + 1]; k++)
                        Assert.InRange(mine.MagV[k], mine.BinMag(i), mine.BinMag(i + 1));
            }
        }

        [Fact]
        public void ModelDensity_IsTheGeneratorsSectorCountPerVolume()
        {
            var gen = new SectorGenerator(Seed, Galaxy);
            FarSkyModel model = FarSkyModel.Get(Seed, Galaxy, FarSkySettings.Default);
            double volume = Math.Pow(Galaxy.SectorSizeLy, 3);
            foreach (var s in new[] { new SectorCoord(420, 0, 0), new SectorCoord(100, -50, 3), new SectorCoord(-300, 200, -20), new SectorCoord(10, 5, 0) })
            {
                double c = Galaxy.SectorSizeLy / 2.0;
                double expected = gen.ExpectedStarCountQ16(s) / 65536.0 / volume;
                double mine = model.StarDensity(s.X * 64.0 + c, s.Y * 64.0 + c, s.Z * 64.0 + c);
                Assert.Equal(expected, mine, expected * 1e-3);
                model.Plane(s.X * 64.0 + c, s.Y * 64.0 + c, out double plane, out _);
                Assert.Equal(mine / Math.Exp(-Math.Abs(s.Z * 64.0 + c) / Galaxy.DiscScaleHeightLy), plane, plane * 0.03); // the grid
            }
        }

        /// <summary>
        /// ∫ n · F̄ · T ds by brute force: the generator's own sector counts (piecewise constant per sector), the map's
        /// population averages, and the model's exact dust, in 8-ly steps.
        /// </summary>
        private static double BruteForceGreen(FarSkyRequest req, Double3 d, bool dust)
        {
            var gen = new SectorGenerator(req.Seed, req.Galaxy);
            FarSkyModel model = FarSkyModel.Get(req.Seed, req.Galaxy, req.Settings);
            var (x0, y0, z0) = req.Viewer.Galactocentric(req.Galaxy);
            double size = req.Galaxy.SectorSizeLy, volume = size * size * size;
            double tenPc = 10 * Photometry.LyPerParsec;
            double e0 = SkyExposure.PointEnergy(0, req.Sprites) * tenPc * tenPc;
            const double ds = 8;
            double t = 1, sum = 0;
            for (double s = 0; s < 100_000; s += ds)
            {
                double sm = s + ds / 2, x = x0 + sm * d.X, y = y0 + sm * d.Y, z = z0 + sm * d.Z;
                double half = dust ? Math.Exp(-model.DustOpacity(x, y, z) * ds / 2) : 1;
                t *= half;
                if (sm >= req.ResolveRadiusLy)
                {
                    var sector = new SectorCoord((long)Math.Floor(x / size), (long)Math.Floor(y / size), (long)Math.Floor(z / size));
                    double n = gen.ExpectedStarCountQ16(sector) / 65536.0 / volume;
                    double zc = Math.Abs(sector.Z * size + size / 2);
                    PopulationAverage pop = zc > PopulationAverage.HaloHeightLy ? PopulationAverage.Halo : PopulationAverage.Disc;
                    sum += n * pop.VFluxG * e0 * t * ds;
                }
                t *= half;
                if (Math.Abs(z) > 17_000 || x * x + y * y > 61_000.0 * 61_000) break;
            }
            return sum;
        }

        public static IEnumerable<object[]> Directions()
        {
            // Home is on +X: −X points at the galactic centre.
            yield return new object[] { -1.0, 0.0, 0.0 };
            yield return new object[] { 1.0, 0.0, 0.0 };
            yield return new object[] { 0.0, 1.0, 0.0 };
            yield return new object[] { -0.996, 0.0, 0.087 }; // 5° above the centre
            yield return new object[] { 0.3, 0.9, 0.31 };
            yield return new object[] { 0.0, 0.0, 1.0 };
        }

        [Theory]
        [MemberData(nameof(Directions))]
        public void Diffuse_MatchesABruteForceLineIntegral(double x, double y, double z)
        {
            var d = new Double3(x, y, z).Normalized();
            // All light diffuse (no points), so the integral is the whole population's.
            FarSkyRequest clear = Request(new FarSkySettings(pointLimitMagnitude: double.NegativeInfinity, dustMagPerKly: 0));
            FarSkyBaker.DiffuseFor(clear).Radiance(d.X, d.Y, d.Z, out _, out double g, out _);
            double expected = BruteForceGreen(clear, d, false);
            Assert.True(Math.Abs(g / expected - 1) < 0.02, $"no dust: {g:G5} vs brute force {expected:G5}");

            FarSkyRequest dusty = Request(new FarSkySettings(pointLimitMagnitude: double.NegativeInfinity, dustPatchiness: 0));
            FarSkyBaker.DiffuseFor(dusty).Radiance(d.X, d.Y, d.Z, out _, out g, out _);
            expected = BruteForceGreen(dusty, d, true);
            Assert.True(Math.Abs(g / expected - 1) < 0.03, $"smooth dust: {g:G5} vs brute force {expected:G5}");

            FarSkyRequest patchy = Request(new FarSkySettings(pointLimitMagnitude: double.NegativeInfinity));
            FarSkyBaker.DiffuseFor(patchy).Radiance(d.X, d.Y, d.Z, out _, out g, out _);
            expected = BruteForceGreen(patchy, d, true);
            Assert.True(Math.Abs(g / expected - 1) < 0.08, $"patchy dust: {g:G5} vs brute force {expected:G5}");
        }

        [Fact]
        public void Diffuse_WithPointsTakesOnlyTheFaintStarsLight()
        {
            var d = new Double3(0.3, 0.9, 0.31).Normalized();
            FarSkyBaker.DiffuseFor(Request(new FarSkySettings(pointLimitMagnitude: double.NegativeInfinity))).Radiance(d.X, d.Y, d.Z, out _, out double all, out _);
            FarSkyBaker.DiffuseFor(Request(new FarSkySettings(pointLimitMagnitude: 10))).Radiance(d.X, d.Y, d.Z, out _, out double faint, out _);
            FarSkyBaker.DiffuseFor(Request(new FarSkySettings(pointLimitMagnitude: 6))).Radiance(d.X, d.Y, d.Z, out _, out double fainter, out _);
            Assert.True(faint > 0 && faint < fainter && fainter < all, $"{faint:G4} < {fainter:G4} < {all:G4}");
        }

        /// <summary>The great circle (by its pole) with the brightest mean along a ±5° strip.</summary>
        private static Double3 BrightestCircle(float[][] faces, int n)
        {
            var dirs = new List<Double3>();
            var lum = new List<double>();
            for (int f = 0; f < 6; f++)
                for (int j = 0; j < n; j++)
                    for (int i = 0; i < n; i++)
                    {
                        dirs.Add(FarSkyFaces.TexelDirection((FarSkyFace)f, i, j, n));
                        int o = 3 * (j * n + i);
                        lum.Add(faces[f][o] + faces[f][o + 1] + faces[f][o + 2]);
                    }
            const int candidates = 6000;
            double strip = Math.Sin(5 * Math.PI / 180), best = -1;
            Double3 pole = default;
            for (int k = 0; k < candidates; k++)
            {
                // Fibonacci points on the upper hemisphere: a pole and its antipode name one circle.
                double zc = 1 - (k + 0.5) / candidates, rc = Math.Sqrt(1 - zc * zc), phi = k * Math.PI * (3 - Math.Sqrt(5));
                var p = new Double3(rc * Math.Cos(phi), rc * Math.Sin(phi), zc);
                double sum = 0;
                int count = 0;
                for (int i = 0; i < dirs.Count; i++)
                    if (Math.Abs(Double3.Dot(dirs[i], p)) < strip)
                    {
                        sum += lum[i];
                        count++;
                    }
                if (count > 0 && sum / count > best)
                {
                    best = sum / count;
                    pole = p;
                }
            }
            return pole;
        }

        [Fact]
        public void TheBandRunsAlongTheGalacticPlane()
        {
            const int n = 32;
            foreach (SkyRotation r in new[] { SkyRotation.Identity, SkyFrame.Home })
            {
                float[][] faces = FarSkyBaker.RenderLinear(Request(Small(), r), out _);
                Double3 pole = BrightestCircle(faces, n);
                Double3 expected = FarSkyFaces.GalacticToCube(Double3.UnitZ, r); // galactic north in cube axes
                double angle = Math.Acos(Math.Min(1, Math.Abs(Double3.Dot(pole, expected)))) * 180 / Math.PI;
                Assert.True(angle < 4, $"brightest circle's pole is {angle:F1}° from galactic north");
            }
            // With Identity the cube's y axis is galactic north.
            Assert.Equal(Double3.UnitY, FarSkyFaces.GalacticToCube(Double3.UnitZ, SkyRotation.Identity));
        }

        [Fact]
        public void ABakedStarCarriesTheEnergyOfADrawnSprite()
        {
            SpriteMapping sprites = SpriteMapping.Default;
            double tenPc = 10 * Photometry.LyPerParsec;
            foreach (double absMag in new[] { -5.0, -1.0, 2.0 })
                foreach (double tau in new[] { 0.0, 0.7 })
                    foreach (double distance in new[] { 300.0, 1000.0, 4000.0 })
                    {
                        double s2 = distance * distance;
                        double m = absMag + 5 * Math.Log10(distance / tenPc), mExt = m + 2.5 / Math.Log(10) * tau;
                        double reachSprite2 = Math.Pow(tenPc * Math.Pow(10, (sprites.LimitingMagnitude - absMag) / 5), 2);
                        FarSkyPoints.Light(absMag, SkyExposure.PointEnergy(absMag, sprites), 1f, 0.8f, 0.6f, s2, tau, reachSprite2, sprites,
                            out float r, out float g, out float b, out float size, out bool visible);
                        Assert.Equal(mExt < sprites.LimitingMagnitude, visible);
                        if (visible)
                        {
                            // The brightest channel carries exactly what a drawn sprite of the dimmed magnitude shows.
                            Assert.Equal(SkyExposure.SpriteEnergy(mExt, sprites), Math.Max(r, Math.Max(g, b)), 1e-5 * (1 + r));
                            Assert.Equal(sprites.Map(mExt).SizePx, size);
                        }
                        else
                        {
                            // Below the sprite limit: linear energy, dimmed like the diffuse light.
                            Assert.Equal(SkyExposure.PointEnergy(mExt, sprites) * 0.8, g, 1e-6 * (1 + g));
                            Assert.True(r > 0 && b > 0);
                        }
                    }
        }

        [Fact]
        public void SplattingConservesEnergyAndStaysAtOrBelowWhite()
        {
            SpriteMapping sprites = SpriteMapping.Default;
            const int n = 512;
            foreach (double mag in new[] { -1.5, 1.0, 4.0, 5.5, 8.0 })
                foreach (var (s, t) in new[] { (0.5f, 0.5f), (0.13f, 0.91f), (0.003f, 0.4f) })
                {
                    SpriteAppearance look = sprites.Map(mag);
                    double energy = look.Visible ? SkyExposure.SpriteEnergy(mag, sprites) : SkyExposure.PointEnergy(mag, sprites);
                    var p = new FarSkyPoint { Face = 2, S = s, T = t, R = (float)energy, G = (float)(0.7 * energy), B = (float)(0.4 * energy), SizePx = look.Visible ? look.SizePx : 1 };
                    var buf = new Collect { Deposits = new List<(int Texel, float R)>() };
                    FarSkyBaker.Splat(p, n, ref buf);
                    double sum = 0, peak = 0;
                    foreach (var (texel, r) in buf.Deposits)
                    {
                        int i = texel % n, j = texel / n;
                        double solid = FarSkyFaces.TexelSolidAngle(2.0 * (i + 0.5) / n - 1, 2.0 * (j + 0.5) / n - 1, n);
                        sum += r * solid / SkyExposure.ReferencePixelSolidAngle;
                        peak = Math.Max(peak, r);
                    }
                    double kept = s < 0.01 ? 0.5 : 0.99; // a footprint over the face edge loses its outer part
                    Assert.InRange(sum, energy * kept, energy * 1.01);
                    Assert.True(peak <= 1.0001, $"peak {peak} for magnitude {mag}");
                }
        }

        /// <summary>A splat's deposits (texel, red), in order.</summary>
        private struct Collect : FarSkyBaker.IDepositSink
        {
            public List<(int Texel, float R)> Deposits;

            public void Add(int texel, float r, float g, float b) => Deposits.Add((texel, r));
        }

        [Fact]
        public void PointsKeepTheirEnergyThroughTheFaces()
        {
            // Points only: the rendered light over the sphere is the sum of the points' energies.
            FarSkyRequest req = Request(new FarSkySettings(faceResolution: 256, diffuseResolution: 16, pointLimitMagnitude: 7, includeDiffuse: false, dither: false));
            float[][] faces = FarSkyBaker.RenderLinear(req, out FarSkyStats stats);
            Assert.True(stats.Points > 1000 && stats.VisiblePoints > 100, $"{stats.Points} points, {stats.VisiblePoints} visible");
            double rendered = 0;
            const int n = 256;
            for (int f = 0; f < 6; f++)
                for (int j = 0; j < n; j++)
                    for (int i = 0; i < n; i++)
                        rendered += faces[f][3 * (j * n + i) + 1] * FarSkyFaces.TexelSolidAngle(2.0 * (i + 0.5) / n - 1, 2.0 * (j + 0.5) / n - 1, n);
            rendered /= SkyExposure.ReferencePixelSolidAngle;

            FarSkyModel model = FarSkyModel.Get(req.Seed, req.Galaxy, req.Settings);
            var chunks = FarSkyPoints.Generate(req, model, FarSkyBaker.DiffuseFor(req), req.Settings.PointLimitMagnitude, new ParallelOptions(), out _);
            double total = chunks.SelectMany(c => c).Sum(p => (double)p.G);
            Assert.Equal(total, rendered, total * 0.02);
        }

        [Fact]
        public void BakeIsDeterministic_AndIndependentOfThreadCount()
        {
            FarSkySettings Settings(int threads) => Small(points: true, pointLimit: 7.5, face: 64, diffuse: 16, dither: true, threads: threads);
            FarSkyBake a = FarSkyBaker.Bake(Request(Settings(-1)));
            FarSkyBake b = FarSkyBaker.Bake(Request(Settings(1)));
            FarSkyBake c = FarSkyBaker.Bake(Request(Settings(3)));
            Assert.True(a.Stats.Points > 100);
            Assert.Equal(6, a.Faces.Count);
            for (int f = 0; f < 6; f++)
            {
                Assert.Equal(Dxt.ChainSize(64, 64, false), a.Faces[f].Length);
                Assert.Equal(a.Faces[f], b.Faces[f]);
                Assert.Equal(a.Faces[f], c.Faces[f]);
            }
            Assert.Equal(Dxt.MipCount(64, 64), a.MipCount);
        }

        [Fact]
        public void FacesJoinWithoutSeams()
        {
            const int n = 64;
            float[][] faces = FarSkyBaker.RenderLinear(Request(Small(face: n, diffuse: 8)), out _);
            double worstEdge = 0, worstTexel = 0;
            string where = "", whereTexel = "";
            for (int f = 0; f < 6; f++)
                for (int e = 0; e < 4; e++)
                {
                    // Along each edge (corners aside): the jump to the texel just across it, on the neighbouring face,
                    // against the steps to the next texels inward on both faces. Bilinear upsampling from shared corner
                    // values is continuous across the edge, so the jump is about the mean of those steps.
                    double jumps = 0, steps = 0, light = 0;
                    for (int k = 1; k < n - 1; k++)
                    {
                        var (i, j, di, dj) = e == 0 ? (0, k, -1, 0) : e == 1 ? (n - 1, k, 1, 0) : e == 2 ? (k, 0, 0, -1) : (k, n - 1, 0, 1);
                        FarSkyFaces.Direction(f, 2.0 * (i + di + 0.5) / n - 1, 2.0 * (j + dj + 0.5) / n - 1, out double x, out double y, out double z);
                        FarSkyFace g = FarSkyFaces.Locate(new Double3(x, y, z), out double sc, out double tc);
                        Assert.NotEqual(f, (int)g);
                        int i2 = Math.Min(n - 1, (int)((sc + 1) / 2 * n)), j2 = Math.Min(n - 1, (int)((tc + 1) / 2 * n));
                        // The next texel inward on the neighbouring face, straight across its edge.
                        bool vertical = Math.Abs(sc) >= Math.Abs(tc);
                        int i3 = vertical ? (sc > 0 ? i2 - 1 : i2 + 1) : i2, j3 = vertical ? j2 : (tc > 0 ? j2 - 1 : j2 + 1);
                        for (int ch = 0; ch < 3; ch++)
                        {
                            float here = faces[f][3 * (j * n + i) + ch], inner = faces[f][3 * ((j - dj) * n + (i - di)) + ch];
                            float there = faces[(int)g][3 * (j2 * n + i2) + ch], beyond = faces[(int)g][3 * (j3 * n + i3) + ch];
                            jumps += Math.Abs(here - there);
                            steps += Math.Abs(here - inner) + Math.Abs(there - beyond);
                            light += here;
                            double local = Math.Abs(here - inner) + Math.Abs(there - beyond);
                            double tr = Math.Abs(here - there) / (1.5 * local + 0.01 * Math.Max(here, there));
                            if (tr > worstTexel)
                            {
                                worstTexel = tr;
                                whereTexel = $"face {f} ({i},{j}) -> {g} ({i2},{j2}) ({i3},{j3}) ch {ch}: inner {inner:G4} here {here:G4} | there {there:G4} beyond {beyond:G4}";
                            }
                        }
                    }
                    double ratio = jumps / (steps + 0.002 * light);
                    if (ratio > worstEdge)
                    {
                        worstEdge = ratio;
                        where = $"face {f} edge {e}: mean jump {jumps / (n - 2) / 3:G3}, mean step {steps / (n - 2) / 3:G3}";
                    }
                }
            Assert.True(worstEdge <= 1, $"worst edge {worstEdge:F2} at {where}");
            Assert.True(worstTexel <= 1, $"worst texel jump ratio {worstTexel:F2} at {whereTexel}");
        }

        private sealed class OneCloud : IFarSkyClouds
        {
            private readonly FarSkyCloud _cloud;
            public OneCloud(FarSkyCloud cloud) => _cloud = cloud;
            public int Version => 1;
            public IReadOnlyList<FarSkyCloud> CloudsNear(GalaxyPosition viewer, double radiusLy) => new[] { _cloud };
        }

        [Fact]
        public void ADarkCloudHidesTheLightBehindIt()
        {
            GalaxyPosition home = HomeSystem.Position(Galaxy);
            var toCentre = new Double3(-1, 0, 0);
            var cloud = new FarSkyCloud(home.Offset(-600, 0, 0, Galaxy), 60, 0.99);
            FarSkySettings settings = new FarSkySettings(pointLimitMagnitude: double.NegativeInfinity);
            FarSkyDiffuse clear = FarSkyBaker.DiffuseFor(Request(settings));
            FarSkyDiffuse dark = FarSkyBaker.DiffuseFor(Request(settings, clouds: new OneCloud(cloud)));
            clear.Radiance(toCentre.X, toCentre.Y, toCentre.Z, out _, out double before, out _);
            dark.Radiance(toCentre.X, toCentre.Y, toCentre.Z, out _, out double after, out _);
            Assert.True(after < 0.3 * before, $"{after:G3} behind the cloud vs {before:G3}");
            var aside = new Double3(-1, 0.3, 0).Normalized(); // 17° away, outside the cloud's 5.7°
            clear.Radiance(aside.X, aside.Y, aside.Z, out _, out before, out _);
            dark.Radiance(aside.X, aside.Y, aside.Z, out _, out after, out _);
            Assert.Equal(before, after, before * 1e-12);
            Assert.True(dark.CloudDepth(toCentre.X, toCentre.Y, toCentre.Z, 1000) > 4);
            Assert.Equal(0, dark.CloudDepth(toCentre.X, toCentre.Y, toCentre.Z, 500));
        }

        [Fact]
        public void BakedStarsAreAnchoredInGalacticSpace()
        {
            // Viewers 2 ly apart see the same statistical stars, shifted only by parallax.
            GalaxyPosition a = HomeSystem.Position(Galaxy), b = a.Offset(1.2, -1.6, 0, Galaxy);
            var settings = new FarSkySettings(pointLimitMagnitude: 6.5);
            List<Double3> Visible(GalaxyPosition v)
            {
                FarSkyRequest req = Request(settings, SkyRotation.Identity, v, resolve: 0);
                var chunks = FarSkyPoints.Generate(req, FarSkyModel.Get(Seed, Galaxy, settings), FarSkyBaker.DiffuseFor(req), 6.5, new ParallelOptions(), out _);
                return chunks.SelectMany(c => c).Select(p => FarSkyFaces.Direction((FarSkyFace)p.Face, 2.0 * p.S - 1, 2.0 * p.T - 1).Normalized()).ToList();
            }
            List<Double3> sa = Visible(a), sb = Visible(b);
            Assert.True(sa.Count > 1000, $"{sa.Count} visible stars");
            var grid = new Dictionary<long, List<Double3>>();
            long Cell(Double3 d) => (long)Math.Floor(d.X * 100) * 1_000_000 + (long)Math.Floor(d.Y * 100) * 1000 + (long)Math.Floor(d.Z * 100);
            foreach (Double3 d in sb)
            {
                if (!grid.TryGetValue(Cell(d), out var list)) grid[Cell(d)] = list = new List<Double3>();
                list.Add(d);
            }
            int matched = 0;
            double cos = Math.Cos(0.5 * Math.PI / 180);
            foreach (Double3 d in sa)
            {
                bool found = false;
                for (int dx = -1; dx <= 1 && !found; dx++)
                    for (int dy = -1; dy <= 1 && !found; dy++)
                        for (int dz = -1; dz <= 1 && !found; dz++)
                            if (grid.TryGetValue(Cell(d + new Double3(dx, dy, dz) * 0.01), out var list))
                                found = list.Any(o => Double3.Dot(o, d) > cos);
                if (found) matched++;
            }
            Assert.True(matched > 0.85 * sa.Count, $"{matched} of {sa.Count} matched");
        }

        [Fact]
        public void BakesFromAnywhere_AndTheWorkCapLowersThePointLimit()
        {
            var settings = new FarSkySettings(faceResolution: 16, diffuseResolution: 8, maxPointCandidates: 300_000);
            var viewers = new[]
            {
                new GalaxyPosition(new SectorCoord(0, 0, 0), 1, 1, 1),        // the core
                new GalaxyPosition(new SectorCoord(1300, 0, 0), 0, 0, 0),     // past the disc's edge
                new GalaxyPosition(new SectorCoord(420, 0, 300), 0, 0, 0),    // 19 000 ly above the plane
            };
            foreach (GalaxyPosition v in viewers)
            {
                float[][] faces = FarSkyBaker.RenderLinear(Request(settings, viewer: v), out FarSkyStats stats);
                Assert.All(faces.SelectMany(f => f), x => Assert.True(x >= 0 && !float.IsNaN(x) && !float.IsInfinity(x)));
                Assert.InRange(stats.PointLimitMagnitude, SpriteMapping.Default.LimitingMagnitude, settings.PointLimitMagnitude);
                Assert.True(stats.PointCandidates < 2 * settings.MaxPointCandidates || stats.PointLimitMagnitude == SpriteMapping.Default.LimitingMagnitude,
                    $"{stats.PointCandidates} candidates at limit {stats.PointLimitMagnitude}");
            }
            // The core is far denser than home: the cap applies there.
            FarSkyBaker.RenderLinear(Request(settings, viewer: viewers[0]), out FarSkyStats core);
            Assert.True(core.PointLimitMagnitude < settings.PointLimitMagnitude);
        }

        [Fact]
        public void TheCacheKeyNamesTheBakeCell()
        {
            GalaxyPosition home = HomeSystem.Position(Galaxy);
            FarSkyKey k = Request(FarSkySettings.Default).Key;
            Assert.Equal(k, Request(FarSkySettings.Default, viewer: home.Offset(100, -20, 50, Galaxy)).Key); // same 512-ly cell
            Assert.NotEqual(k, Request(FarSkySettings.Default, viewer: home.Offset(600, 0, 0, Galaxy)).Key);
            Assert.NotEqual(k, Request(FarSkySettings.Default, SkyRotation.Identity).Key);
            Assert.NotEqual(k, Request(new FarSkySettings(faceResolution: 1024)).Key);
            Assert.NotEqual(k, Request(new FarSkySettings(diffuseGain: 3)).Key);
            Assert.NotEqual(k, Request(FarSkySettings.Default, resolve: 512).Key);
            Assert.NotEqual(k, new FarSkyRequest(Seed + 1, Galaxy, home, SkyFrame.Home, 256, SpriteMapping.Default).Key);
            Assert.NotEqual(k, new FarSkyRequest(Seed, new GalaxyParameters(densityPerMille: 500), home, SkyFrame.Home, 256, SpriteMapping.Default).Key);
            Assert.Equal(8, FarSkyKey.SectorsPerCell(Galaxy));
            Assert.Equal(new CellCoord(52, 0, 0), k.Cell);
            Assert.Equal(k.Cell, FarSkyKey.CellOf(FarSkyKey.CentreOf(k.Cell, Galaxy), Galaxy));
            Assert.Matches("^farsky1-[0-9A-F]{16}-1000-52\\.0\\.0-[0-9A-F]{16}-2048-[0-9A-F]{16}$", k.ToString());
        }
    }
}
