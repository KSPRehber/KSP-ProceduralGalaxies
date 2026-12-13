using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Surface.Composition;
using ProceduralGalaxies.Core.Surface.Features;
using ProceduralGalaxies.Core.Surface.State;
using ProceduralGalaxies.GoldenCheck.Terms;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Surface.Composition
{
    /// <summary>
    /// The composition pipeline's behaviour (surface features W6): terms run where and in the order the plan says, legacy
    /// switches skip exactly today's term, marks and site sets reach the terms that read them, biome claims weigh against
    /// today's chain by rank, a failing feature is listed and adds nothing, and nothing allocates per sample.
    /// </summary>
    public class PipelineTests
    {
        private static IReadOnlyList<SurfaceSpec> Golden => GoldenSurfaces.Specs;

        /// <summary>Every <paramref name="step"/>th golden surface.</summary>
        private static IEnumerable<int> Bodies(int step)
        {
            for (int i = 0; i < Golden.Count; i += step) yield return i;
        }

        [Fact]
        public void TermStubs_AreInStageThenNumberOrder()
        {
            var numbers = new List<int>();
            foreach (FeatureDef d in TermStubs.Registry.Features) numbers.Add(d.Number);
            Assert.Equal(new[] { 960, 964, 966, 967, 961, 963, 965, 962 }, numbers);
        }

        [Fact]
        public void Dome_ChangesNothingOutsideItsCap_AndMarksItsCentre()
        {
            int raised = 0, bodies = 0;
            foreach (int i in Bodies(5))
            {
                SurfaceSpec s = Golden[i];
                var v4 = new TerrainField(s);
                var v5 = new TerrainField(TermStubs.Spec(s, TermStubs.Dome), TermStubs.Registry);
                Assert.Empty(v5.CompositionProblems);
                Assert.Equal(1, v5.Pipeline!.MarkCount);
                FeatureRecord r = TermStubs.Record(TermStubs.Dome, s.Seed);
                double cx = r[0], cy = r[1], cz = r[2], minDot = 1 - 0.5 * r[3] * r[3];
                for (int k = 0; k < 3000; k++)
                {
                    SurfaceGenerator.FibonacciDirection(k, 3000, out double x, out double y, out double z);
                    if (x * cx + y * cy + z * cz >= minDot) continue;
                    string? d = GoldenSurfaces.Difference(v4, v5, x, y, z);
                    Assert.True(d == null, "golden body " + i + " outside the dome: " + d);
                }
                SurfaceSample at = v5.Sample(cx, cy, cz, out GroundMaterial m);
                Assert.True(at.Glow >= 0.25f, "glow " + at.Glow);
                Assert.True(m.Rock >= 0.8f, "rock " + m.Rock);
                double before = v4.RawHeightM(cx, cy, cz), after = v5.RawHeightM(cx, cy, cz);
                Assert.True(after >= before, "golden body " + i + ": the dome lowered its centre from " + before + " to " + after);
                if (after > before) raised++;
                bodies++;
                // The composed bounds are summed in stage order, today's in another: equal up to rounding where nothing changed.
                Assert.True(v5.RawMaxM > v4.RawMaxM, "golden body " + i + ": RawMaxM " + v5.RawMaxM + " against today's " + v4.RawMaxM);
                Assert.True(v5.RawMinM <= v4.RawMinM + 1e-9 * Math.Abs(v4.RawMinM), "golden body " + i + ": RawMinM " + v5.RawMinM.ToString("R") + " against today's " + v4.RawMinM.ToString("R"));
            }
            Assert.True(raised > 0.9 * bodies, raised + " of " + bodies + " domes raise their centre");
        }

        /// <summary>Today's rank of a category as the legacy chain gives it (null for Rays, which has two ranks).</summary>
        private static int? LegacyRank(BiomeCategory c)
        {
            switch (c)
            {
                case BiomeCategory.Water: return BiomeRank.Water;
                case BiomeCategory.Shores: return BiomeRank.Shores;
                case BiomeCategory.Poles: return BiomeRank.Poles;
                case BiomeCategory.LavaLake: return BiomeRank.LavaLake;
                case BiomeCategory.Rays: return null;
                case BiomeCategory.Canyons: return BiomeRank.Canyons;
                case BiomeCategory.RiftFloor: return BiomeRank.RiftFloor;
                case BiomeCategory.Volcanoes: return BiomeRank.Volcanoes;
                case BiomeCategory.Basins: return BiomeRank.Basins;
                case BiomeCategory.Vents: return BiomeRank.Vents;
                case BiomeCategory.Mesas: return BiomeRank.Mesas;
                case BiomeCategory.Dunes: return BiomeRank.Dunes;
                case BiomeCategory.Craters: return BiomeRank.Craters;
                case BiomeCategory.Mountains: return BiomeRank.Mountains;
                default: return BiomeRank.Bands;
            }
        }

        [Fact]
        public void BiomeClaim_OutranksOnlyLowerLegacyRules()
        {
            // Near the dome's centre (mark above the claim's 0.5) the category is the claim (Mountains, rank 660) unless a
            // legacy rule ranked above 660 holds (water, shores, poles, lava lakes, rayed craters, canyons, rift floors).
            int claimed = 0, outranked = 0, overLower = 0;
            foreach (int i in Bodies(3))
            {
                SurfaceSpec s = Golden[i];
                var v4 = new TerrainField(s);
                var v5 = new TerrainField(TermStubs.Spec(s, TermStubs.Dome), TermStubs.Registry);
                FeatureRecord r = TermStubs.Record(TermStubs.Dome, s.Seed);
                double cx = r[0], cy = r[1], cz = r[2], radius = r[3];
                // Two tangents at the centre.
                double ax = Math.Abs(cx) < 0.9 ? 1 : 0, ay = 1 - ax;
                double t1x = ay * cz, t1y = -ax * cz, t1z = ax * cy - ay * cx, n1 = Math.Sqrt(t1x * t1x + t1y * t1y + t1z * t1z);
                t1x /= n1;
                t1y /= n1;
                t1z /= n1;
                double t2x = cy * t1z - cz * t1y, t2y = cz * t1x - cx * t1z, t2z = cx * t1y - cy * t1x;
                for (int k = 0; k < 25; k++)
                {
                    double a = 0.5 * radius * (k % 5 - 2) / 2, b = 0.5 * radius * (k / 5 - 2) / 2;
                    double x = cx + a * t1x + b * t2x, y = cy + a * t1y + b * t2y, z = cz + a * t1z + b * t2z, n = Math.Sqrt(x * x + y * y + z * z);
                    x /= n;
                    y /= n;
                    z /= n;
                    double chord = Math.Sqrt(Math.Max(0, 2 - 2 * (x * cx + y * cy + z * cz))) / radius, t = 1 - chord * chord;
                    if (t * t <= 0.5) continue;
                    BiomeCategory after = v5.CategoryAt(x, y, z), before = v4.CategoryAt(x, y, z);
                    if (after == BiomeCategory.Mountains)
                    {
                        claimed++;
                        int? was = LegacyRank(before);
                        if (was != null && was > 0 && was < 660) overLower++;
                    }
                    else
                    {
                        int? rank = LegacyRank(after);
                        Assert.True(after == BiomeCategory.Rays || rank > 660, "golden body " + i + ": " + after + " held against the claim");
                        outranked++;
                    }
                }
            }
            Assert.True(claimed > 100 && overLower > 0 && outranked > 0, "claimed " + claimed + " (over lower legacy rules " + overLower + "), outranked " + outranked);
        }

        [Fact]
        public void FillPlain_FillsItsCentreToItsLevel()
        {
            foreach (int i in Bodies(4))
            {
                SurfaceSpec s = Golden[i];
                var v4 = new TerrainField(s);
                var v5 = new TerrainField(TermStubs.Spec(s, TermStubs.FillPlain), TermStubs.Registry);
                FeatureRecord r = TermStubs.Record(TermStubs.FillPlain, s.Seed);
                double level = v4.RawHeightM(r[0], r[1], r[2]) + r[4] * TermStubs.Relief(s);
                double h = v5.RawHeightM(r[0], r[1], r[2]);
                Assert.True(Math.Abs(h - level) <= 1e-9 * Math.Max(1, Math.Abs(level)), "golden body " + i + ": " + h + " against the level " + level);
                Assert.Contains((r[0], r[1], r[2]), v5.Pipeline!.Probes);
            }
        }

        [Fact]
        public void CraterSwap_SkipsTodaysCratersAndRanges()
        {
            int compared = 0;
            foreach (int i in Bodies(2))
            {
                SurfaceSpec s = Golden[i];
                if (s.Landforms.Any || !(s.HasCraters || s.HasMountains)) continue;
                // Today's terms without craters and ranges: the same body with both switched off in the spec.
                var bare = new TerrainField(new SurfaceSpec(s.Version, s.Kind, s.Seed, s.RadiusM, s.ContinentFrequency, s.ContinentOctaves, s.ContinentGain,
                    s.ContinentAmplitudeM, s.MountainFrequency, s.MountainOctaves, 0, s.MountainThreshold, s.CraterFrequency, 0, s.CraterPresence,
                    s.CraterDepthScale, s.SeaLevelOffsetM, s.HasOcean, s.PolarCapStart, s.LowColor, s.MidColor, s.HighColor, s.AccentColor, s.PolarColor,
                    s.SeabedColor, s.AccentAmount, s.MinHeightM, s.MaxHeightM, s.BandLowM, s.BandHighM, s.BiomeMask, s.Style, s.Features, s.Landforms));
                var v5 = new TerrainField(TermStubs.Spec(s, TermStubs.CraterSwap), TermStubs.Registry);
                Assert.Equal(Legacy.Craters | Legacy.RidgedRanges, v5.Pipeline!.ReplacedTerms);
                for (int k = 0; k < 1500; k++)
                {
                    SurfaceGenerator.FibonacciDirection(k, 1500, out double x, out double y, out double z);
                    // Away from the stub's own bowls (its probes are their centres; the widest reaches 0.15 × 1.3 in chord).
                    bool near = false;
                    foreach (var (px, py, pz) in v5.Pipeline.Probes)
                    {
                        double dx = x - px, dy = y - py, dz = z - pz;
                        if (dx * dx + dy * dy + dz * dz < 0.2 * 0.2) near = true;
                    }
                    if (near) continue;
                    Assert.Equal(bare.RawHeightM(x, y, z), v5.RawHeightM(x, y, z));
                    compared++;
                }
            }
            Assert.True(compared > 10_000, compared + " directions compared");
        }

        [Fact]
        public void PaletteSwap_SkipsTodaysPaletteAndCaps()
        {
            int capped = 0;
            foreach (int i in Bodies(3))
            {
                SurfaceSpec s = Golden[i];
                var v4 = new TerrainField(s);
                var v5 = new TerrainField(TermStubs.Spec(s, TermStubs.PaletteSwap), TermStubs.Registry);
                Assert.Equal(Legacy.StylePalette | Legacy.PolarCaps, v5.Pipeline!.ReplacedTerms);
                int poles4 = 0, poles5 = 0, sameColour = 0;
                for (int k = 0; k < 1000; k++)
                {
                    SurfaceGenerator.FibonacciDirection(k, 1000, out double x, out double y, out double z);
                    if (v4.CategoryAt(x, y, z) == BiomeCategory.Poles) poles4++;
                    if (v5.CategoryAt(x, y, z) == BiomeCategory.Poles) poles5++;
                    SurfaceSample a = v4.Sample(x, y, z), b = v5.Sample(x, y, z);
                    Assert.Equal(a.Height, b.Height);
                    if (a.R == b.R && a.G == b.G && a.B == b.B) sameColour++;
                }
                Assert.Equal(0, poles5);
                if (poles4 > 0) capped++;
                Assert.True(sameColour < 500, "golden body " + i + ": " + sameColour + " of 1,000 colours unchanged");
            }
            Assert.True(capped > 10, capped + " bodies with caps today");
        }

        [Fact]
        public void Provinces_RegisterSitesAndMoveTheContinents()
        {
            foreach (int i in Bodies(10))
            {
                SurfaceSpec s = Golden[i];
                var v4 = new TerrainField(s);
                var v5 = new TerrainField(TermStubs.Spec(s, TermStubs.Provinces), TermStubs.Registry);
                TerrainPipeline p = v5.Pipeline!;
                Assert.NotNull(p.SitesOf(SiteRole.Provinces));
                Assert.NotNull(p.SitesOf(SiteRole.Units));
                Assert.Null(p.SitesOf(SiteRole.Plates));
                Assert.True(p.SiteBytes > 0);
                int moved = 0;
                for (int k = 0; k < 500; k++)
                {
                    SurfaceGenerator.FibonacciDirection(k, 500, out double x, out double y, out double z);
                    if (v4.RawHeightM(x, y, z) != v5.RawHeightM(x, y, z)) moved++;
                }
                Assert.True(moved > 400, "golden body " + i + ": " + moved + " of 500 heights moved");
                Assert.Equal(v4.RawMinM, v5.RawMinM); // substrate terms keep C in [-1, 1]: today's bounds hold
            }
        }

        [Fact]
        public void EveryStubTogether_Deterministic_AndInsideBounds()
        {
            int[] all = { TermStubs.NoOp, TermStubs.Dome, TermStubs.FillPlain, TermStubs.Plateau, TermStubs.Provinces, TermStubs.CraterSwap, TermStubs.PaletteSwap };
            Parallel.ForEach(Bodies(2), i =>
            {
                SurfaceSpec spec = TermStubs.Spec(Golden[i], all);
                var a = new TerrainField(spec, TermStubs.Registry);
                var b = new TerrainField(spec, TermStubs.Registry);
                Assert.Empty(a.CompositionProblems);
                Assert.Equal(7, a.Pipeline!.FeatureCount);
                Assert.Equal(3, a.Pipeline.MarkCount);
                GoldenSurfaces.Same(a, b, 500, "golden body " + i);
                for (int k = 0; k < 4000; k++)
                {
                    SurfaceGenerator.FibonacciDirection(k, 4000, out double x, out double y, out double z);
                    double h = a.RawHeightM(x, y, z);
                    Assert.True(h >= a.RawMinM && h <= a.RawMaxM, "golden body " + i + ": " + h + " outside " + a.RawMinM + ".." + a.RawMaxM);
                }
            });
        }

        [Fact]
        public void NoAllocationPerSample()
        {
            int[] all = { TermStubs.NoOp, TermStubs.Dome, TermStubs.FillPlain, TermStubs.Plateau, TermStubs.Provinces, TermStubs.CraterSwap, TermStubs.PaletteSwap };
            foreach (int i in Bodies(37))
            {
                SurfaceSpec s = Golden[i];
                foreach (TerrainField f in new[]
                         {
                             new TerrainField(s), new TerrainField(TermStubs.Spec(s)), new TerrainField(TermStubs.Spec(s, all), TermStubs.Registry),
                         })
                {
                    // First calls may allocate while the runtime compiles (tier-0 code, on-stack replacement), so a pass of 3,000
                    // samples must come out at 0 within five passes: an allocation per sample shows in every pass.
                    long allocated = -1;
                    for (int pass = 0; pass < 5 && allocated != 0; pass++)
                    {
                        long before = GC.GetAllocatedBytesForCurrentThread();
                        for (int k = 0; k < 3000; k++) Touch(f, k);
                        allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                    }
                    Assert.Equal(0, allocated);
                }
            }
        }

        private static void Touch(TerrainField f, int k)
        {
            SurfaceGenerator.FibonacciDirection(k, 3000, out double x, out double y, out double z);
            f.Sample(x, y, z, out GroundMaterial _);
            f.Sample(x, y, z);
            f.Height(x, y, z);
        }

        // ---- order, problems and the helpers, with features of the test's own ----

        private static readonly FeatureRegistry Local = FeatureRegistry.Build(new[]
        {
            typeof(Order971), typeof(Order970), typeof(Thrower972), typeof(Newer973), typeof(Greedy974), typeof(Keeper975),
        });

        /// <summary>Every legacy height term replaced, so the raw height is the terms' composition alone.</summary>
        private const Legacy AllHeights = Legacy.Continents | Legacy.RidgedRanges | Legacy.Craters | Legacy.Volcanoes | Legacy.Basins | Legacy.Canyons |
                                          Legacy.DuneSeas | Legacy.Mesas | Legacy.RiftValleys | Legacy.RayedCraters | Legacy.FrostVents | Legacy.LavaLakes;

        private static SurfaceSpec LocalSpec(int body, params int[] numbers)
        {
            var records = new List<FeatureRecord>();
            foreach (int n in numbers) records.Add(FeatureWriter.ForTest(n).ToRecord());
            return PipelineSpecs.WithVersion(Golden[body], FeatureSet.FirstVersion, new FeatureSet(TermStubs.Character, records));
        }

        [Fact]
        public void Terms_RunByStage_ThenRegistryOrder_ThenAddOrder()
        {
            // SF-971 (stage Base) adds ×10 then +2 at Base and +1 at Constructs; SF-970 (stage Fills) adds +3 at Base and ×10 at Overprints.
            // Registry order puts 971 first: Base runs ×10, +2 (971), +3 (970); Constructs +1; Overprints ×10. From 0: ((0×10+2)+3+1)×10 = 60.
            var f = new TerrainField(LocalSpec(0, 970, 971), Local);
            Assert.Empty(f.CompositionProblems);
            Assert.Equal(AllHeights, f.Pipeline!.ReplacedTerms & AllHeights);
            Assert.Equal(60.0, f.RawHeightM(0, 1, 0));
            Assert.Equal(60.0, f.RawHeightM(1, 0, 0));
            Assert.True(f.RawMinM <= 60 && f.RawMaxM >= 60);
        }

        [Fact]
        public void FailingFeatures_AreListed_AndAddNothing()
        {
            // SF-972 adds a term and a site set, then throws; SF-973 is newer than version 5; SF-999 is in no registry.
            var records = new List<FeatureRecord>();
            foreach (int n in new[] { 970, 971, 972, 973 }) records.Add(FeatureWriter.ForTest(n).ToRecord());
            records.Add(FeatureWriter.ForTest(999).ToRecord());
            var f = new TerrainField(PipelineSpecs.WithVersion(Golden[0], FeatureSet.FirstVersion, new FeatureSet(TermStubs.Character, records)), Local);
            TerrainPipeline p = f.Pipeline!;
            Assert.Equal(2, p.FeatureCount);
            Assert.Equal(3, f.CompositionProblems.Count);
            Assert.Contains(f.CompositionProblems, x => x.Contains("SF-999"));
            Assert.Contains(f.CompositionProblems, x => x.Contains("972") && x.Contains("failed to compose"));
            Assert.Contains(f.CompositionProblems, x => x.Contains("973") && x.Contains("newer"));
            Assert.Null(p.SitesOf(SiteRole.Plates));
            Assert.Equal(60.0, f.RawHeightM(0, 1, 0)); // the thrower's term is not there
        }

        [Fact]
        public void Marks_RunOutAfterTwelve()
        {
            var f = new TerrainField(LocalSpec(0, 974), Local);
            Assert.Equal(FeatureMarks.Slots, f.Pipeline!.MarkCount);
            Assert.Single(f.CompositionProblems);
            Assert.Contains("no mark slot", f.CompositionProblems[0]);
            var m = default(FeatureMarks);
            m.Set(-1, 5);
            Assert.Equal(0, m.Get(-1));
            for (int k = 0; k < FeatureMarks.Slots; k++) m.Set(k, k + 1);
            for (int k = 0; k < FeatureMarks.Slots; k++) Assert.Equal(k + 1, m.Get(k));
            m.Max(3, 2);
            Assert.Equal(4, m.Get(3));
            m.Max(3, 9);
            Assert.Equal(9, m.Get(3));
        }

        [Fact]
        public void ComposeHelpers_OnlyWhileComposing()
        {
            Keeper975.Kept = null;
            var f = new TerrainField(LocalSpec(0, 975), Local);
            Assert.Empty(f.CompositionProblems);
            ComposeContext c = Keeper975.Kept!;
            Assert.Throws<InvalidOperationException>(() => c.Mark());
            Assert.Throws<InvalidOperationException>(() => c.LegacyRawHeight(1, 0, 0));
            Assert.Throws<InvalidOperationException>(() => c.LegacyRawMinM);
            Assert.Throws<InvalidOperationException>(() => c.Record);
            Assert.Equal(Keeper975.LegacyMin, new TerrainField(Golden[0]).RawMinM);
            Assert.Equal(Keeper975.LegacyHeight, new TerrainField(Golden[0]).RawHeightM(1, 0, 0));
        }

        [Fact]
        public void HeightBounds_AreOuterBounds()
        {
            void Check(HeightBounds b, double lo, double hi, double wantLo, double wantHi)
            {
                b.Apply(ref lo, ref hi);
                Assert.Equal(wantLo, lo);
                Assert.Equal(wantHi, hi);
            }

            Check(HeightBounds.Add(-5, 7), -10, 10, -15, 17);
            Check(HeightBounds.Add(2, 7), -10, 10, -10, 17); // where it does not reach, nothing is added
            Check(HeightBounds.Max(-50, 20), -10, 10, -10, 20);
            Check(HeightBounds.Max(-50, 5), -10, 10, -10, 10);
            Check(HeightBounds.Min(-20, 50), -10, 10, -20, 10);
            Check(HeightBounds.Fill(3, 30), -10, 10, -10, 30);
            Check(HeightBounds.Scale(0.5, 2), -10, 10, -20, 20);
            Check(HeightBounds.Scale(0, 0.5), -10, 10, -10, 10);
            Assert.Throws<ArgumentException>(() => HeightBounds.Add(2, 1));
            Assert.Throws<ArgumentException>(() => HeightBounds.Scale(-1, 1));
            Assert.Throws<ArgumentException>(() => HeightBounds.Max(double.NaN, 1));
        }

        [Fact]
        public void Versions1To4_HaveNoPipeline_AndBelowFiveRejectComposition()
        {
            for (int v = 1; v <= 4; v++)
            {
                var f = new TerrainField(PipelineSpecs.WithVersion(Golden[0], v), Local);
                Assert.Null(f.Pipeline);
                Assert.Empty(f.CompositionProblems);
            }
        }

        // The test's own features (SF 970-979: stubs). They draw nothing and are never eligible: tests put their records on specs.

        private abstract class LocalFeature : FeatureDef
        {
            public override Eligibility Needs(PlanetState s) => Eligibility.No;

            public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w) { }
        }

        private sealed class Times : HeightTerm
        {
            private readonly double _k;

            public Times(Stage s, double k) : base(s, HeightBounds.Scale(k, k)) => _k = k;

            public override double Apply(ref FieldContext c, double h) => h * _k;

            public override HeightChange Change(in TermRegion region, double low, double high) => ChangeFromBounds(low, high);
        }

        private sealed class Plus : HeightTerm
        {
            private readonly double _v;

            public Plus(Stage s, double v) : base(s, HeightBounds.Add(v, v)) => _v = v;

            public override double Apply(ref FieldContext c, double h) => h + _v;

            public override HeightChange Change(in TermRegion region, double low, double high) => new HeightChange(_v, _v); // exactly v everywhere
        }

        [Feature(970, "Test order late", Stage = Stage.Fills, Replaces = AllHeights)]
        private sealed class Order970 : LocalFeature
        {
            public override void Compose(FeatureRecord record, ComposeContext context)
            {
                context.Add(new Times(Stage.Overprints, 10));
                context.Add(new Plus(Stage.Base, 3));
            }
        }

        [Feature(971, "Test order early", Stage = Stage.Base)]
        private sealed class Order971 : LocalFeature
        {
            public override void Compose(FeatureRecord record, ComposeContext context)
            {
                context.Add(new Times(Stage.Base, 10));
                context.Add(new Plus(Stage.Constructs, 1));
                context.Add(new Plus(Stage.Base, 2));
            }
        }

        [Feature(972, "Test thrower", Stage = Stage.Constructs)]
        private sealed class Thrower972 : LocalFeature
        {
            public override void Compose(FeatureRecord record, ComposeContext context)
            {
                context.Add(new Plus(Stage.Constructs, 1000));
                context.Sites(SiteRole.Plates, new SiteSet(new[] { 1.0, 0, 0 }, 0.1));
                throw new InvalidOperationException("test failure");
            }
        }

        [Feature(973, "Test newer", Since = 6)]
        private sealed class Newer973 : LocalFeature
        {
            public override void Compose(FeatureRecord record, ComposeContext context) => context.Add(new Plus(Stage.Base, 1000));
        }

        [Feature(974, "Test greedy")]
        private sealed class Greedy974 : LocalFeature
        {
            public override void Compose(FeatureRecord record, ComposeContext context)
            {
                for (int k = 0; k <= FeatureMarks.Slots; k++)
                {
                    int slot = context.Mark();
                    if (k < FeatureMarks.Slots) Assert.Equal(k, slot);
                    else Assert.Equal(-1, slot);
                }
            }
        }

        [Feature(975, "Test keeper")]
        private sealed class Keeper975 : LocalFeature
        {
            public static ComposeContext? Kept;
            public static double LegacyMin, LegacyHeight;

            public override void Compose(FeatureRecord record, ComposeContext context)
            {
                Kept = context;
                LegacyMin = context.LegacyRawMinM;
                LegacyHeight = context.LegacyRawHeight(1, 0, 0);
            }
        }
    }
}
