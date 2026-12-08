using System;
using System.Diagnostics;
using System.IO;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Map;
using ProceduralGalaxies.Core.Sky;
using ProceduralGalaxies.GoldenCheck;
using Xunit;
using Xunit.Abstractions;

namespace ProceduralGalaxies.Core.Tests.Map
{
    public class GalaxyVolumeTests
    {
        private const ulong Seed = 0xC0FFEE;
        private static readonly GalaxyParameters P = GalaxyParameters.Default;
        private static readonly Lazy<GalaxyVolumeData> Volume256 = new Lazy<GalaxyVolumeData>(() => GalaxyVolumeBaker.Bake(Seed, P, 256));
        private static readonly GalaxyVolumeLook NoDust = new GalaxyVolumeLook(steps: 256, laneDust: 0, diffuseDust: 0, noiseAmount: 0);
        private readonly ITestOutputHelper _out;

        public GalaxyVolumeTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData(0f)]
        [InlineData(1f)]
        [InlineData(-2.5f)]
        [InlineData(0.000123f)]
        [InlineData(1e-6f)]
        [InlineData(3.14159f)]
        [InlineData(60000f)]
        public void HalfFloat_RoundTripsWithinHalfPrecision(float f)
        {
            float back = HalfFloat.ToFloat(HalfFloat.FromFloat(f));
            double tolerance = Math.Max(Math.Abs(f) / 1024, 6e-8);
            Assert.True(Math.Abs(back - f) <= tolerance, f + " came back as " + back);
        }

        [Fact]
        public void HalfFloat_OverflowIsInfinityAndOneIsExact()
        {
            Assert.Equal((ushort)0x3C00, HalfFloat.FromFloat(1f));
            Assert.Equal((ushort)0x7C00, HalfFloat.FromFloat(1e6f));
            Assert.True(float.IsPositiveInfinity(HalfFloat.ToFloat(0x7C00)));
        }

        /// <summary>Where the image has no dust lane, its texel is the tone-mapped sum of the two layers: same light, same look.</summary>
        [Fact]
        public void Layers_ReproduceTheImageWhereThereIsNoLane()
        {
            const int n = 128;
            GalaxyImageData image = GalaxyImageBaker.Bake(Seed, P, n);
            GalaxyVolumeData v = GalaxyVolumeBaker.Bake(Seed, P, n);
            int compared = 0, worst = 0;
            for (int row = 0; row < n; row++)
                for (int col = 0; col < n; col++)
                {
                    int o = 4 * (row * n + col);
                    if (v.Disc[o + 3] != 0) continue;
                    double r = v.Disc[o] + v.Young[o], g = v.Disc[o + 1] + v.Young[o + 1], b = v.Disc[o + 2] + v.Young[o + 2];
                    if (!(Math.Max(r, Math.Max(g, b)) > 0)) continue;
                    GalaxyVolumeRenderer.ToneMap(r, g, b, out double er, out double eg, out double eb);
                    int io = image.TexelOffset(col, row);
                    worst = Math.Max(worst, Math.Abs(image.Rgba[io] - (int)Math.Round(er * 255)));
                    worst = Math.Max(worst, Math.Abs(image.Rgba[io + 1] - (int)Math.Round(eg * 255)));
                    worst = Math.Max(worst, Math.Abs(image.Rgba[io + 2] - (int)Math.Round(eb * 255)));
                    compared++;
                }
            _out.WriteLine("compared " + compared + " texels, worst byte difference " + worst);
            Assert.True(compared > n * n / 4, "too few lane-free texels: " + compared);
            Assert.True(worst <= 1, "worst byte difference " + worst);
        }

        /// <summary>Without dust, a ray straight down through the disc collects the column light the layers hold.</summary>
        [Theory]
        [InlineData(0, 0)]
        [InlineData(12000, -5000)]
        [InlineData(-26000, 3000)]
        public void FaceOnColumn_IsTheLayersLight(double x, double y)
        {
            GalaxyVolumeData v = Volume256.Value;
            GalaxyVolumeRenderer.Trace(v, NoDust, null, 0, x, y, 200_000, 0, 0, -1, 0, 0.5, out double r, out double g, out double b);
            v.Sample(v.Disc, x, y, out double dr, out double dg, out double db, out _);
            v.Sample(v.Young, x, y, out double yr, out double yg, out double yb, out _);
            Assert.InRange(r, (dr + yr) * 0.97, (dr + yr) * 1.03 + 1e-9);
            Assert.InRange(g, (dg + yg) * 0.97, (dg + yg) * 1.03 + 1e-9);
            Assert.InRange(b, (db + yb) * 0.97, (db + yb) * 1.03 + 1e-9);
        }

        /// <summary>Seen edge-on, the sky's dust darkens the midplane: the dark band of an edge-on spiral.</summary>
        [Fact]
        public void EdgeOn_DustDarkensTheMidplane()
        {
            GalaxyVolumeData v = Volume256.Value;
            var dusty = new GalaxyVolumeLook(steps: 256, laneDust: 1, diffuseDust: 1, noiseAmount: 0);
            GalaxyVolumeRenderer.Trace(v, NoDust, null, 0, -20000, -90000, 0, 0, 1, 0, 0, 0.5, out double clear, out _, out _);
            GalaxyVolumeRenderer.Trace(v, dusty, null, 0, -20000, -90000, 0, 0, 1, 0, 0, 0.5, out double mid, out _, out _);
            _out.WriteLine("edge-on through the disc 20 000 ly from the centre: clear " + clear.ToString("G4") + ", with dust " + mid.ToString("G4"));
            Assert.True(clear > 0);
            Assert.True(mid < 0.5 * clear, "dust should take over half the light in the plane: " + mid + " of " + clear);
        }

        [Fact]
        public void Segment_MissesAboveTheSlabAndHitsThroughIt()
        {
            GalaxyVolumeData v = Volume256.Value;
            Assert.False(GalaxyVolumeRenderer.Segment(v, 0, 0, 200_000, 1, 0, 0, 0, out _, out _));
            Assert.False(GalaxyVolumeRenderer.Segment(v, 200_000, 0, 0, 1, 0, 0, 0, out _, out _));
            Assert.True(GalaxyVolumeRenderer.Segment(v, 0, 0, 200_000, 0, 0, -1, 0, out double t0, out double t1));
            Assert.InRange(t0, 200_000 - v.SlabHalfHeightLy - 1, 200_000 - v.SlabHalfHeightLy + 1);
            Assert.InRange(t1, 200_000 + v.SlabHalfHeightLy - 1, 200_000 + v.SlabHalfHeightLy + 1);
            // From inside, the march starts at the near distance.
            Assert.True(GalaxyVolumeRenderer.Segment(v, 25000, 0, 0, -1, 0, 0, 300, out t0, out _));
            Assert.Equal(300, t0);
        }

        [Fact]
        public void Noise_IsDeterministicAndCentred()
        {
            byte[] a = GalaxyVolumeNoise.Bake(Seed, 32), b = GalaxyVolumeNoise.Bake(Seed, 32);
            Assert.Equal(a, b);
            Assert.NotEqual(a, GalaxyVolumeNoise.Bake(Seed + 1, 32));
            double mean = 0;
            foreach (byte x in a) mean += x;
            mean /= a.Length;
            Assert.InRange(mean, 100, 156);
        }

        [Fact]
        public void Bake_IsTheSameAtAnyThreadCount()
        {
            GalaxyVolumeData one = GalaxyVolumeBaker.Bake(Seed, P, 64, 1);
            GalaxyVolumeData all = GalaxyVolumeBaker.Bake(Seed, P, 64, -1);
            Assert.Equal(one.Disc, all.Disc);
            Assert.Equal(one.Young, all.Young);
        }

        /// <summary>
        /// The CPU reference from the four views the in-game test uses, saved for review (dev aid), and the bake timed.
        /// Folder: <c>PG_TEST_OUT</c> when set, else the previews folder.
        /// </summary>
        [Fact]
        public void Reference_FourViews_AreSavedForReview()
        {
            var sw = Stopwatch.StartNew();
            GalaxyVolumeData v = GalaxyVolumeBaker.Bake(Seed, P, 1024);
            double bakeMs = sw.Elapsed.TotalMilliseconds;
            byte[] noise = GalaxyVolumeNoise.Bake(Seed, 32);
            string dir = Environment.GetEnvironmentVariable("PG_TEST_OUT") ?? MapPreview.Directory;
            Directory.CreateDirectory(dir);
            const int w = 480, h = 270;
            double tanV = Math.Tan(30 * Math.PI / 180), tanH = tanV * w / h;
            double s = Math.Sqrt(0.5);
            var (hx, hy, _) = HomeSystem.Position(P).Galactocentric(P);
            double hl = Math.Sqrt(hx * hx + hy * hy);
            var views = new (string name, (double, double, double) eye, (double, double, double) right, (double, double, double) up,
                (double, double, double) fwd, double near)[]
            {
                ("face-on", (0, 0, 130_000), (1, 0, 0), (0, 1, 0), (0, 0, -1), 0),
                ("45deg", (0, -130_000 * s, 130_000 * s), (1, 0, 0), (0, s, s), (0, s, -s), 0),
                ("edge-on", (0, -130_000, 0), (1, 0, 0), (0, 0, 1), (0, 1, 0), 0),
                ("inside-home", (hx, hy, 20), (hy / hl, -hx / hl, 0), (0, 0, 1), (-hx / hl, -hy / hl, 0), 3000),
            };
            foreach (var view in views)
            {
                sw.Restart();
                bool inside = view.name == "inside-home";
                var hole = inside ? (hx, hy, 20.0, view.near) : (0.0, 0.0, 0.0, 0.0);
                byte[] rgb = GalaxyVolumeRenderer.Render(v, GalaxyVolumeLook.Default, noise, 32, view.eye, view.right, view.up, view.fwd,
                    inside ? tanH * 1.6 : tanH, inside ? tanV * 1.6 : tanV, w, h, 0, hole, -1, inside ? 0.04 : 1);
                var rgba = new byte[4 * w * h];
                for (int i = 0; i < w * h; i++)
                {
                    rgba[4 * i] = rgb[3 * i];
                    rgba[4 * i + 1] = rgb[3 * i + 1];
                    rgba[4 * i + 2] = rgb[3 * i + 2];
                    rgba[4 * i + 3] = 255;
                }
                string path = Path.Combine(dir, "volume-reference-" + view.name + ".png");
                FarSkyBench.WritePng(path, rgba, w, h);
                _out.WriteLine(view.name + ": " + sw.Elapsed.TotalMilliseconds.ToString("F0") + " ms -> " + path);
            }
            _out.WriteLine("bake 1024: " + bakeMs.ToString("F0") + " ms");
        }
    }
}
