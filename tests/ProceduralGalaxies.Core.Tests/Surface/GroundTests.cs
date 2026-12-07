using System;
using System.Collections.Generic;
using System.Linq;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Imaging;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Systems;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Surface
{
    /// <summary>Looks phase B5 step 1 (research 24 §5.2): ground families, their textures and the wrapped coordinate.</summary>
    public class GroundTests
    {
        private static readonly BodyKind[] SolidKinds =
            { BodyKind.Lava, BodyKind.Rocky, BodyKind.Ocean, BodyKind.Ice, BodyKind.Moon, BodyKind.IcyMoon };

        /// <summary>Test size: small enough to be quick, large enough for the finest features to be a few texels.</summary>
        private const int Size = 256;

        private static readonly Lazy<Dictionary<GroundFamily, GroundImage>> Images = new Lazy<Dictionary<GroundFamily, GroundImage>>(() =>
            GroundTextures.Families.ToDictionary(f => f, f => GroundTextures.Render(f, Size)));

        private static SurfaceSpec Spec(BodyKind kind, SurfaceStyle style, ulong seed, bool ocean = false, bool caps = false,
            bool mountains = false, bool canyons = false, SurfaceColor? low = null)
        {
            var grey = new SurfaceColor(0.5, 0.5, 0.5);
            return new SurfaceSpec(SurfaceGenerator.Version, kind, seed, 300_000, 2, 5, 0.5, 2000, 8, mountains ? 3 : 0, mountains ? 1500 : 0, 0.1,
                2.4, 2, 0.5, 1, 0, ocean, caps ? 0.8 : 1.5, low ?? grey, grey, grey, grey, grey, grey, 0.5, -5000, 5000, -3000, 3000,
                TerrainField.AllBiomes, style, canyons ? new SurfaceFeatures(0, 0, 0, 0, 1, 500) : null);
        }

        /// <summary>Every style on every solid kind, with and without ocean, caps, ranges and canyons.</summary>
        private static IEnumerable<SurfaceSpec> AllCombinations()
        {
            ulong seed = 1;
            foreach (SurfaceStyle style in Enum.GetValues(typeof(SurfaceStyle)))
                foreach (BodyKind kind in SolidKinds)
                    for (int flags = 0; flags < 16; flags++)
                        yield return Spec(kind, style, seed++, (flags & 1) != 0 && kind == BodyKind.Ocean, (flags & 2) != 0, (flags & 4) != 0,
                            (flags & 8) != 0, (flags & 1) != 0 ? new SurfaceColor(0.5, 0.3, 0.2) : (SurfaceColor?)null);
        }

        // ---- GroundLook ----

        [Fact]
        public void EveryStyleAndKind_GetsFourValidFamilies_AndVariationInRange()
        {
            foreach (SurfaceSpec s in AllCombinations())
            {
                GroundLook g = GroundLook.For(s);
                Assert.Equal(4, g.Families.Length);
                foreach (GroundFamily f in g.Families) Assert.True(Enum.IsDefined(typeof(GroundFamily), f), s.Style + " " + s.Kind + ": " + f);
                Assert.InRange(g.TileM, GroundLook.MinTileM, GroundLook.MaxTileM);
                Assert.Equal(WrappedCoords.PeriodFor(g.TileM), g.PeriodM);
                Assert.InRange(g.QuarterTurns, 0, 3);
                Assert.InRange(g.Contrast, 0.8, 1.2);
                Assert.InRange(g.Grain, 0.75, 1.25);
            }
        }

        [Fact]
        public void UnknownStyle_FallsBackToTheKind()
        {
            GroundLook g = GroundLook.For(Spec(BodyKind.Moon, (SurfaceStyle)99, 7));
            Assert.Equal(GroundFamily.Regolith, g.Low);
        }

        [Fact]
        public void IcyGround_NeverGetsSoil()
        {
            foreach (SurfaceSpec s in AllCombinations())
            {
                bool icy = s.Kind == BodyKind.Ice || s.Kind == BodyKind.IcyMoon || s.Style == SurfaceStyle.Nitrogen || s.Style == SurfaceStyle.TigerStripes;
                if (icy) Assert.DoesNotContain(GroundFamily.Soil, GroundLook.For(s).Families);
            }
        }

        [Fact]
        public void OceanWorlds_HaveSandAtTheShore()
        {
            foreach (SurfaceSpec s in AllCombinations().Where(x => x.HasOcean))
                Assert.Equal(GroundFamily.Sand, GroundLook.For(s).Low);
        }

        [Fact]
        public void EveryFamily_IsUsedSomewhere()
        {
            var used = new HashSet<GroundFamily>(AllCombinations().SelectMany(s => GroundLook.For(s).Families));
            foreach (GroundFamily f in GroundTextures.Families) Assert.Contains(f, used);
        }

        [Fact]
        public void Look_IsAFunctionOfTheSpec_AndVariesBetweenBodies()
        {
            SurfaceSpec a = Spec(BodyKind.Rocky, SurfaceStyle.Desert, 42);
            GroundLook x = GroundLook.For(a), y = GroundLook.For(Spec(BodyKind.Rocky, SurfaceStyle.Desert, 42));
            Assert.Equal(x.Families, y.Families);
            Assert.Equal(x.TileM, y.TileM);
            Assert.Equal(x.QuarterTurns, y.QuarterTurns);
            Assert.Equal(x.Mirrored, y.Mirrored);
            Assert.Equal(x.Contrast, y.Contrast);
            Assert.Equal(x.Grain, y.Grain);
            var tiles = Enumerable.Range(0, 64).Select(i => GroundLook.For(Spec(BodyKind.Rocky, SurfaceStyle.Desert, (ulong)i * 977)).TileM).ToList();
            Assert.True(tiles.Max() - tiles.Min() > 0.5, "tile sizes barely vary");
            var turns = Enumerable.Range(0, 64).Select(i => GroundLook.For(Spec(BodyKind.Rocky, SurfaceStyle.Desert, (ulong)i * 977)).QuarterTurns).Distinct();
            Assert.Equal(4, turns.Count());
        }

        [Fact]
        public void GeneratedBodies_OfEveryStyle_GetALook()
        {
            foreach (var kv in StyledBodies.ByStyle)
            {
                SurfaceSpec s = kv.Value.Ksp.Appearance!.Surface!;
                GroundLook g = GroundLook.For(s);
                Assert.Equal(g.Families, GroundLook.For(s).Families);
                if (s.HasOcean) Assert.Equal(GroundFamily.Sand, g.Low);
            }
        }

        // ---- GroundTextures ----

        [Fact]
        public void Fields_ArePeriodic()
        {
            foreach (GroundFamily f in GroundTextures.Families)
            {
                GroundTextures.Field field = GroundTextures.FieldOf(f);
                var d = new Draw(AddressHash.Of(11, (ulong)f));
                for (int k = 0; k < 400; k++)
                {
                    double u = d.Uniform(), v = d.Uniform();
                    field.Eval(u, v, out GroundTextures.Texel a);
                    field.Eval(u + 1, v, out GroundTextures.Texel b);
                    field.Eval(u, v - 1, out GroundTextures.Texel c);
                    field.Eval(u - 2, v + 3, out GroundTextures.Texel e);
                    foreach (GroundTextures.Texel o in new[] { b, c, e })
                    {
                        Assert.True(Math.Abs(a.H - o.H) < 1e-9, $"{f} height at ({u}, {v}): {a.H} vs {o.H}");
                        Assert.True(Math.Abs(a.A - o.A) < 1e-9, $"{f} albedo at ({u}, {v}): {a.A} vs {o.A}");
                        Assert.True(Math.Abs(a.R - o.R) < 1e-9 && Math.Abs(a.B - o.B) < 1e-9, $"{f} tint at ({u}, {v})");
                    }
                }
            }
        }

        [Fact]
        public void Textures_HaveNoSeams()
        {
            int caught = 0;
            foreach (GroundImage img in Images.Value.Values)
            {
                int n = img.Size;
                // Channels: albedo luminance, height, normal x, normal y.
                var channels = new Func<int, int, double>[]
                {
                    (i, j) => img.AlbedoHeight[(j * n + i) * 4] + img.AlbedoHeight[(j * n + i) * 4 + 1] + img.AlbedoHeight[(j * n + i) * 4 + 2],
                    (i, j) => img.AlbedoHeight[(j * n + i) * 4 + 3],
                    (i, j) => img.Normal[(j * n + i) * 4 + 3],
                    (i, j) => img.Normal[(j * n + i) * 4 + 1],
                };
                string[] names = { "albedo", "height", "normal x", "normal y" };
                for (int c = 0; c < channels.Length; c++)
                {
                    Assert.False(HasSeam(channels[c], n, out string why), $"{img.Family} {names[c]}: {why}");
                    // Control: the same metric on a crop (three quarters of the tile), which does not wrap, finds a seam.
                    if (c == 1 && HasSeam(channels[c], n * 3 / 4, out _)) caught++;
                }
            }
            Assert.True(caught >= Images.Value.Count - 1, "the seam check caught only " + caught + " cropped height maps");
        }

        /// <summary>
        /// Whether the step across the wrap (last column or row to the first) of an <paramref name="n"/> × n window is
        /// larger than the steps between any neighbouring columns or rows inside it would explain.
        /// </summary>
        private static bool HasSeam(Func<int, int, double> at, int n, out string why)
        {
            var colStep = new double[n];
            var rowStep = new double[n];
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                {
                    int prev = i == 0 ? n - 1 : i - 1;
                    colStep[i] += Math.Abs(at(i, j) - at(prev, j)) / n;
                    rowStep[i] += Math.Abs(at(j, i) - at(j, prev)) / n;
                }
            foreach (var (steps, axis) in new[] { (colStep, "left/right"), (rowStep, "top/bottom") })
            {
                double interior = steps.Skip(1).Average(), worst = steps.Skip(1).Max();
                if (steps[0] > Math.Max(worst, 1.3 * interior + 0.5))
                {
                    why = $"{axis} seam step {steps[0]:0.00}, interior mean {interior:0.00}, max {worst:0.00}";
                    return true;
                }
            }
            why = "";
            return false;
        }

        [Fact]
        public void Albedo_IsNeutralGrey_OnAverage()
        {
            foreach (GroundImage img in Images.Value.Values)
            {
                int n = img.Size * img.Size;
                double r = 0, g = 0, b = 0;
                for (int p = 0; p < n; p++)
                {
                    r += img.AlbedoHeight[p * 4];
                    g += img.AlbedoHeight[p * 4 + 1];
                    b += img.AlbedoHeight[p * 4 + 2];
                }
                r /= 255.0 * n;
                g /= 255.0 * n;
                b /= 255.0 * n;
                double lum = 0.299 * r + 0.587 * g + 0.114 * b;
                Assert.InRange(lum, GroundTextures.Neutral - 0.01, GroundTextures.Neutral + 0.01);
                foreach (double ch in new[] { r, g, b }) Assert.InRange(ch - lum, -0.01, 0.01);
                // Some detail, but no channel saturates much.
                int clipped = 0;
                for (int p = 0; p < n * 4; p++)
                    if ((p & 3) != 3 && (img.AlbedoHeight[p] == 0 || img.AlbedoHeight[p] == 255)) clipped++;
                Assert.True(clipped < n / 100, img.Family + ": " + clipped + " clipped albedo values");
            }
        }

        [Fact]
        public void Height_UsesMostOfTheRange()
        {
            foreach (GroundImage img in Images.Value.Values)
            {
                int n = img.Size * img.Size;
                var hist = new int[256];
                for (int p = 0; p < n; p++) hist[img.AlbedoHeight[p * 4 + 3]]++;
                int Pct(double q)
                {
                    int acc = 0;
                    for (int i = 0; i < 256; i++)
                        if ((acc += hist[i]) >= q * n) return i;
                    return 255;
                }
                Assert.True(Pct(0.01) <= 8 && Pct(0.99) >= 247, img.Family + ": 1–99 % at " + Pct(0.01) + "–" + Pct(0.99));
                Assert.True(Pct(0.9) - Pct(0.1) >= 40, img.Family + ": 10–90 % at " + Pct(0.1) + "–" + Pct(0.9));
            }
        }

        [Fact]
        public void Normals_AreUnit_PointUpOnAverage_AndFollowTheHeight()
        {
            foreach (GroundImage img in Images.Value.Values)
            {
                int s = img.Size, n = s * s;
                double sx = 0, sy = 0, sxy = 0, sxx = 0, syy = 0, sumX = 0, sumY = 0;
                for (int j = 0; j < s; j++)
                    for (int i = 0; i < s; i++)
                    {
                        int p = j * s + i;
                        Assert.Equal(255, img.Normal[p * 4]);
                        Assert.Equal(img.Normal[p * 4 + 1], img.Normal[p * 4 + 2]);
                        double x = img.Normal[p * 4 + 3] / 255.0 * 2 - 1, y = img.Normal[p * 4 + 1] / 255.0 * 2 - 1;
                        Assert.True(x * x + y * y <= 1 + 0.02, img.Family + ": |xy| > 1 at " + i + ", " + j);
                        sumX += x;
                        sumY += y;
                        // Against the height slope along u from the alpha channel (wrapping).
                        double dh = img.AlbedoHeight[(j * s + (i + 1) % s) * 4 + 3] - img.AlbedoHeight[(j * s + (i + s - 1) % s) * 4 + 3];
                        sx += x;
                        sy += -dh;
                        sxy += x * -dh;
                        sxx += x * x;
                        syy += dh * dh;
                    }
                Assert.InRange(sumX / n, -0.02, 0.02);
                Assert.InRange(sumY / n, -0.02, 0.02);
                double cov = sxy / n - sx / n * (sy / n);
                double corr = cov / Math.Sqrt((sxx / n - sx / n * (sx / n)) * (syy / n - sy / n * (sy / n)));
                Assert.True(corr > 0.6, img.Family + ": normal x against −dh/du correlation " + corr.ToString("0.00"));
            }
        }

        [Fact]
        public void SameFamily_GivesTheSameBytes()
        {
            foreach (GroundFamily f in new[] { GroundFamily.Basalt, GroundFamily.Sand, GroundFamily.Cliff })
            {
                GroundTextureData a = GroundTextures.Build(f, 128), b = GroundTextures.Build(f, 128);
                Assert.Equal(a.AlbedoHeight, b.AlbedoHeight);
                Assert.Equal(a.Normal, b.Normal);
            }
        }

        [Fact]
        public void DifferentFamilies_Differ()
        {
            var first = Images.Value.Values.Select(i => i.AlbedoHeight).ToList();
            for (int a = 0; a < first.Count; a++)
                for (int b = a + 1; b < first.Count; b++)
                    Assert.NotEqual(first[a], first[b]);
        }

        [Fact]
        public void Dxt_ChainsHaveTheRightSize_AndDecodeCloseToTheSource()
        {
            var report = new System.Text.StringBuilder();
            bool ok = true;
            foreach (GroundImage img in Images.Value.Values)
            {
                GroundTextureData data = GroundTextures.Encode(img);
                Assert.Equal(Dxt.ChainSize(Size, Size, true), data.AlbedoHeight.Length);
                Assert.Equal(Dxt.ChainSize(Size, Size, true), data.Normal.Length);
                byte[] albedo = Dxt.DecodeLevel0(data.AlbedoHeight, Size, Size, true), normal = Dxt.DecodeLevel0(data.Normal, Size, Size, true);
                double ea = MeanError(img.AlbedoHeight, albedo, 0), eh = MeanError(img.AlbedoHeight, albedo, 3);
                double ey = MeanError(img.Normal, normal, 1), ex = MeanError(img.Normal, normal, 3);
                report.Append($"{img.Family}: albedo {ea:0.0}, height {eh:0.0}, normal y {ey:0.0}, x {ex:0.0}; ");
                // y sits in the 4-level colour block, x in the 8-level alpha block. Scree, the roughest, is the worst (about
                // 10 / 255 in y at this size, less at 1024 where its facets span more texels).
                ok &= ea < 4 && eh < 3 && ey < 12 && ex < 5;
            }
            Assert.True(ok, report.ToString());
        }

        [Fact]
        public void Render_RejectsSizesThatAreNotPowersOfTwo()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => GroundTextures.Render(GroundFamily.Sand, 100));
            Assert.Throws<ArgumentOutOfRangeException>(() => GroundTextures.Render(GroundFamily.Sand, 8));
        }

        private static double MeanError(byte[] a, byte[] b, int channel)
        {
            double e = 0;
            for (int p = channel; p < a.Length; p += 4) e += Math.Abs(a[p] - b[p]);
            return e / (a.Length / 4);
        }

        // ---- WrappedCoords ----

        [Fact]
        public void Wrap_StaysInsideThePeriod()
        {
            double p = WrappedCoords.PeriodFor(2.3);
            var d = new Draw(5);
            for (int k = 0; k < 10_000; k++)
            {
                double o = d.Range(-3.2e6, 3.2e6);
                if (k % 10 == 0) o = Math.Round(o / p) * p; // exact multiples
                double w = WrappedCoords.Wrap(o, p);
                Assert.InRange(w, 0, p);
                Assert.True(w < p);
                double kp = WrappedCoords.PeriodsRemoved(o, p);
                Assert.True(Math.Abs(kp - Math.Round(kp)) < 1e-6, "periods removed " + kp);
            }
        }

        [Fact]
        public void EveryTilingScale_DividesThePeriod()
        {
            foreach (double tile in new[] { GroundLook.MinTileM, 2.0, 2.3456, GroundLook.MaxTileM })
            {
                double p = WrappedCoords.PeriodFor(tile);
                for (int s = 0; s <= WrappedCoords.ScaleSteps; s++)
                {
                    double ratio = p / WrappedCoords.TileAt(tile, s);
                    Assert.Equal(1 << (WrappedCoords.ScaleSteps - s), ratio);
                }
            }
            Assert.Throws<ArgumentOutOfRangeException>(() => WrappedCoords.TileAt(2, WrappedCoords.ScaleSteps + 1));
        }

        /// <summary>
        /// The ground shader's fixed sizes (owner review 2026-12-05: nothing may change size with camera distance) all
        /// divide the wrap period, so the quad seams stay hidden, and the second detail tiling is not a doubling of the first
        /// (the two patterns then line up only once a period).
        /// </summary>
        [Fact]
        public void FixedGroundSizes_DivideThePeriod()
        {
            foreach (ulong seed in new ulong[] { 1, 2, 3, 99, 12345 })
            {
                GroundLook look = GroundLook.For(Spec(BodyKind.Rocky, SurfaceStyle.Classic, seed));
                double p = look.PeriodM;
                foreach (double tile in new[] { look.TileM, look.Tile2M, look.MacroTileM, look.MacroFarTileM })
                {
                    double ratio = p / tile;
                    Assert.True(Math.Abs(ratio - Math.Round(ratio)) < 1e-9, "period / tile = " + ratio);
                }
                Assert.InRange(look.Tile2M / look.TileM, 2.6, 2.8);
                Assert.InRange(look.MacroTileM, 150, 400);
                Assert.InRange(look.MacroFarTileM, 1500, 2800);
            }
        }

        /// <summary>The large-scale texture: deterministic, mean neutral per channel, full height range, and seamless.</summary>
        [Fact]
        public void LargeScaleTexture_IsNeutralSeamlessAndDeterministic()
        {
            const int n = 128;
            GroundMacroData a = GroundMacro.Render(n), b = GroundMacro.Render(n);
            Assert.Equal(a.AlbedoHeight, b.AlbedoHeight);
            Assert.Equal(a.Normal, b.Normal);
            for (int c = 0; c < 3; c++)
            {
                double mean = 0;
                for (int p = 0; p < n * n; p++) mean += a.AlbedoHeight[p * 4 + c];
                Assert.InRange(mean / (n * n), 126.5, 128.5);
            }
            int lo = 255, hi = 0;
            for (int p = 0; p < n * n; p++) { lo = Math.Min(lo, a.AlbedoHeight[p * 4 + 3]); hi = Math.Max(hi, a.AlbedoHeight[p * 4 + 3]); }
            Assert.True(lo <= 1 && hi >= 254, "height spans " + lo + "–" + hi);
            // Across the wrap the height steps no more than between interior neighbours.
            int H(int i, int j) => a.AlbedoHeight[(((j % n) + n) % n * n + ((i % n) + n) % n) * 4 + 3];
            int inner = 0, seam = 0;
            for (int j = 0; j < n; j++)
            {
                for (int i = 1; i < n - 1; i++) inner = Math.Max(inner, Math.Abs(H(i + 1, j) - H(i, j)));
                seam = Math.Max(seam, Math.Abs(H(0, j) - H(n - 1, j)));
                seam = Math.Max(seam, Math.Abs(H(j, 0) - H(j, n - 1)));
            }
            Assert.True(seam <= inner + 1, "seam step " + seam + " vs interior " + inner);
        }

        /// <summary>
        /// Two neighbouring max-level quads on a 3 000 km sphere: at points near their shared edge, each quad's coordinate
        /// (wrapped origin plus its own float local offset, as the mesh stores it) differs from the other's by whole periods,
        /// so a texture of any tiling scale samples the same spot on both sides; the values stay small and precise.
        /// </summary>
        [Fact]
        public void NeighbourQuads_AgreeAtTheirSharedEdge()
        {
            const double radius = 3_000_000, quad = 1_600; // our largest solid radius; a max-level quad (14 × 114 m)
            var d = new Draw(99);
            double worstFloat = 0;
            for (int k = 0; k < 2000; k++)
            {
                double tile = d.Range(GroundLook.MinTileM, GroundLook.MaxTileM), p = WrappedCoords.PeriodFor(tile);
                // A quad centre on the sphere, and its neighbour one quad width away along a tangent.
                double x = d.Range(-1, 1), y = d.Range(-1, 1), z = d.Range(-1, 1), len = Math.Sqrt(x * x + y * y + z * z);
                if (len < 0.1) continue;
                double[] a = { x / len * radius, y / len * radius, z / len * radius };
                double[] t = Tangent(a);
                double[] b = { a[0] + t[0] * quad, a[1] + t[1] * quad, a[2] + t[2] * quad };
                // A point on the shared edge (half-way), moved along the edge a little.
                double along = d.Range(-quad / 2, quad / 2);
                double[] e = Cross(t, a);
                double el = Math.Sqrt(e[0] * e[0] + e[1] * e[1] + e[2] * e[2]);
                double[] X = new double[3];
                for (int c = 0; c < 3; c++) X[c] = (a[c] + b[c]) / 2 + e[c] / el * along;
                for (int c = 0; c < 3; c++)
                {
                    // PQS stores quad-local vertices as float.
                    float la = (float)(X[c] - a[c]), lb = (float)(X[c] - b[c]);
                    float wa = WrappedCoords.Vertex(WrappedCoords.Wrap(a[c], p), la), wb = WrappedCoords.Vertex(WrappedCoords.Wrap(b[c], p), lb);
                    Assert.True(Math.Abs(wa) < WrappedCoords.MaxMagnitude(p, quad), "magnitude " + wa);
                    double periods = (wa - wb) / p;
                    double slip = Math.Abs(periods - Math.Round(periods)) * p;
                    Assert.True(slip < 0.001, $"quads disagree by {slip * 1000:0.000} mm");
                    // Against the exact planet coordinate, every tiling scale sees the same phase within a millimetre.
                    double exact = X[c] - Math.Floor(a[c] / p) * p;
                    worstFloat = Math.Max(worstFloat, Math.Abs(wa - exact));
                    for (int s = 0; s <= WrappedCoords.ScaleSteps; s += 5)
                    {
                        double tileS = WrappedCoords.TileAt(tile, s);
                        double fa = Frac(wa / tileS), fx = Frac(X[c] / tileS);
                        double phase = Math.Min(Math.Abs(fa - fx), 1 - Math.Abs(fa - fx)) * tileS;
                        Assert.True(phase < 0.001, $"phase off by {phase * 1000:0.000} mm at scale {s}");
                    }
                }
            }
            // Two roundings: the local offset, then the sum.
            Assert.True(worstFloat <= 2 * WrappedCoords.FloatError(WrappedCoords.MaxMagnitude(WrappedCoords.PeriodFor(GroundLook.MaxTileM), 1600)),
                "float error " + worstFloat);
            Assert.True(worstFloat < 0.001, "float error " + worstFloat);
        }

        [Fact]
        public void CameraScaleError_IsUnderAMillimetre_ButPlanetFloatsAreNot()
        {
            double p = WrappedCoords.PeriodFor(GroundLook.MaxTileM);
            Assert.True(WrappedCoords.FloatError(WrappedCoords.MaxMagnitude(p, 1000)) < 0.001);
            // What the wrapped coordinate fixes: a float planet position at 3 000 km is off by up to 12 cm.
            Assert.True(WrappedCoords.FloatError(3_000_000) > 0.1);
        }

        private static double Frac(double x) => x - Math.Floor(x);

        private static double[] Tangent(double[] a)
        {
            double[] helper = Math.Abs(a[1]) < 0.9 * Math.Sqrt(a[0] * a[0] + a[1] * a[1] + a[2] * a[2]) ? new[] { 0.0, 1, 0 } : new[] { 1.0, 0, 0 };
            double[] t = Cross(helper, a);
            double l = Math.Sqrt(t[0] * t[0] + t[1] * t[1] + t[2] * t[2]);
            return new[] { t[0] / l, t[1] / l, t[2] / l };
        }

        private static double[] Cross(double[] a, double[] b) =>
            new[] { a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0] };
    }
}
