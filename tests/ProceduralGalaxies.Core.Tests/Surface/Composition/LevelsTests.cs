using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Surface.Composition;
using ProceduralGalaxies.Core.Surface.Features;
using ProceduralGalaxies.Core.Surface.State;
using ProceduralGalaxies.GoldenCheck.Terms;
using Xunit;
using Xunit.Abstractions;

namespace ProceduralGalaxies.Core.Tests.Surface.Composition
{
    /// <summary>
    /// The landforms' absolute levels follow the composed field (surface features W6; review finding: lava lakes and rayed
    /// craters kept the levels read from today's field, so features that move the ground before stage 4 left lakes standing
    /// above their rims, drained others, and lifted crater floors above the plain). A constant shift moves every lake and
    /// rayed crater by exactly that much (where nothing else composed reaches it); lava never stands above its caldera rim;
    /// levels are today's, bit for bit and without a reading, when nothing composed moves the ground under them.
    /// </summary>
    public class LevelsTests
    {
        private readonly ITestOutputHelper _out;

        public LevelsTests(ITestOutputHelper output) => _out = output;

        private static IReadOnlyList<SurfaceSpec> Golden => GoldenSurfaces.Specs;

        private static readonly FeatureRegistry Local = FeatureRegistry.Build(new[] { typeof(Reference982), typeof(Raise983), typeof(Sink984), typeof(NoContinents985) });

        private static SurfaceSpec LocalSpec(SurfaceSpec s, int number) =>
            PipelineSpecs.WithVersion(s, FeatureSet.FirstVersion, new FeatureSet(TermStubs.Character, new List<FeatureRecord> { FeatureWriter.ForTest(number).ToRecord() }));

        /// <summary>The shift: half the continents' amplitude (at least 100 m).</summary>
        private static double Shift(SurfaceSpec s) => Math.Max(100, 0.5 * s.ContinentAmplitudeM);

        /// <summary>Unit direction at angle <paramref name="angle"/> from a landform's centre, toward its tangent turned by <paramref name="turn"/>.</summary>
        private static (double X, double Y, double Z) Around(in LandformInfo i, double angle, double turn)
        {
            double cx = i.X, cy = i.Y, cz = i.Z, e1x = i.Tx, e1y = i.Ty, e1z = i.Tz;
            double e2x = cy * e1z - cz * e1y, e2y = cz * e1x - cx * e1z, e2z = cx * e1y - cy * e1x;
            double ca = Math.Cos(turn), sa = Math.Sin(turn), cr = Math.Cos(angle), sr = Math.Sin(angle);
            double x = cr * cx + sr * (ca * e1x + sa * e2x), y = cr * cy + sr * (ca * e1y + sa * e2y), z = cr * cz + sr * (ca * e1z + sa * e2z);
            double n = Math.Sqrt(x * x + y * y + z * z);
            return (x / n, y / n, z / n);
        }

        private static IEnumerable<int> LandformBodies()
        {
            for (int b = 0; b < Golden.Count; b++)
                if (Golden[b].Landforms.LavaLakeCount > 0 || Golden[b].Landforms.RayCraterCount > 0) yield return b;
        }

        /// <summary>
        /// How the levels treated the lake <paramref name="lake"/> (a placed lava lake) on field <paramref name="f"/>, or null when
        /// they were not worked out again (nothing composed moves the ground, or the lakes are replaced).
        /// </summary>
        internal static TerrainField.LakeLevel? LevelOf(TerrainField f, in LandformInfo lake)
        {
            int volcano = 0;
            foreach (var c in f.Calderas())
            {
                if (c.X == lake.X && c.Y == lake.Y && c.Z == lake.Z)
                    foreach (TerrainField.LakeLevel l in f.LakeLevels)
                        if (l.Volcano == volcano) return l;
                volcano++;
            }
            return null;
        }

        [Fact]
        public void ConstantShift_MovesEveryLakeAndRayedCraterByExactlyThatMuch()
        {
            // Basins scale the old relief (half buried under their floors), so every field here replaces them: then a constant
            // base term moves every height of stages 1-3 by exactly the shift, and the lakes and craters must follow. The term
            // declares its change exactly (+u everywhere), so a lake's caldera and rims all rise by u and so does the lake.
            // Lakes where the replaced basins reach the caldera or the rings at 1 and 1.5 radii are lowered by the most the
            // basin's removal can drop them in the reference already (declared bounds: the removal's range, not a reading);
            // they are left out (counted).
            int lakes = 0, craters = 0, points = 0, nearBasins = 0;
            var fail = new List<string>();
            Parallel.ForEach(LandformBodies(), b =>
            {
                SurfaceSpec s = Golden[b];
                double u = Shift(s);
                var reference = new TerrainField(LocalSpec(s, 982), Local);
                var raised = new TerrainField(LocalSpec(s, 983), Local);
                var sunk = new TerrainField(LocalSpec(s, 984), Local);
                Assert.Empty(raised.CompositionProblems);
                int l = 0, c = 0, p = 0;
                int nb = 0;
                foreach (LandformInfo i in reference.PlacedLandforms)
                {
                    if (i.Kind != LandformKinds.LavaLakes && i.Kind != LandformKinds.RayedCraters) continue;
                    if (i.Kind == LandformKinds.LavaLakes)
                    {
                        TerrainField.LakeLevel? kept = LevelOf(reference, i);
                        if (kept != null && kept.Value.Fate != TerrainField.LakeFate.Unchanged)
                        {
                            nb++;
                            continue;
                        }
                        l++;
                    }
                    else c++;
                    double r = i.ScaleM / s.RadiusM; // caldera or crater radius, radians
                    var dirs = new List<(double, double, double)> { (i.X, i.Y, i.Z) };
                    foreach (double share in new[] { 0.3, 0.6, 0.9, 1.1, 3.0 })
                        for (int k = 0; k < 8; k++) dirs.Add(Around(i, share * r, k * Math.PI / 4));
                    foreach (var (x, y, z) in dirs)
                    {
                        double h = reference.RawHeightM(x, y, z), up = raised.RawHeightM(x, y, z), down = sunk.RawHeightM(x, y, z);
                        double tol = 1e-9 * Math.Max(Math.Abs(h), u);
                        if (Math.Abs(up - h - u) > tol || Math.Abs(h - down - u) > tol)
                            lock (fail) fail.Add("golden body " + b + " " + i.Kind + ": " + h.ToString("R") + " raised " + up.ToString("R") + ", sunk " +
                                                 down.ToString("R") + " (shift " + u + ")");
                        double depth = reference.LavaDepthAt(x, y, z);
                        if (Math.Abs(raised.LavaDepthAt(x, y, z) - depth) > tol || Math.Abs(sunk.LavaDepthAt(x, y, z) - depth) > tol)
                            lock (fail) fail.Add("golden body " + b + " " + i.Kind + ": lava depth " + depth + " moved");
                        p++;
                    }
                    if (i.Kind == LandformKinds.LavaLakes && reference.CategoryAt(i.X, i.Y, i.Z) == BiomeCategory.LavaLake &&
                        (raised.CategoryAt(i.X, i.Y, i.Z) != BiomeCategory.LavaLake || sunk.CategoryAt(i.X, i.Y, i.Z) != BiomeCategory.LavaLake))
                        lock (fail) fail.Add("golden body " + b + ": a shifted lava lake drained");
                }
                lock (fail)
                {
                    lakes += l;
                    craters += c;
                    points += p;
                    nearBasins += nb;
                }
            });
            Assert.True(fail.Count == 0, fail.Count + " failures, first: " + (fail.Count > 0 ? fail[0] : ""));
            _out.WriteLine(lakes + " lava lakes, " + craters + " rayed craters, " + points + " directions, each shifted by ±U exactly; " + nearBasins +
                           " lakes the replaced basins reach left out");
            Assert.True(lakes > 30 && craters > 400, lakes + " lakes, " + craters + " rayed craters");
        }

        /// <summary>
        /// The lowest raw height on the ring one caldera radius out (every channel out of the caldera crosses it), read on the
        /// independent dense ring (<see cref="DenseRing"/>; review: sixteen fixed points miss a breach between them).
        /// </summary>
        internal static double RimLow(TerrainField f, in LandformInfo lake, double radius) => Composition.DenseRing.Read(f, lake, lake.ScaleM / radius).Low;

        /// <summary>Points on the independent dense rings the rules are checked on, and the tolerance of a level against one (metres).</summary>
        internal const int DenseRing = Composition.DenseRing.Points;
        internal const double RingToleranceM = Composition.DenseRing.ToleranceM;

        /// <summary>The mean raw height on 24 points <paramref name="share"/> radii out (the review's ring).</summary>
        private static double Ring(TerrainField f, in LandformInfo i, double radius, double share)
        {
            double sum = 0;
            for (int k = 0; k < 24; k++)
            {
                var (x, y, z) = Around(i, share * i.ScaleM / radius, k * Math.PI / 12);
                sum += f.RawHeightM(x, y, z);
            }
            return sum / 24;
        }

        [Fact]
        public void Lava_NeverStandsAboveItsRim_AndCraterFloorsStayLow()
        {
            // The compositions that moved lakes and craters before (review: replaced continents, the provinces and plateau stubs,
            // a constant shift either way), and the dome and crater swap stubs.
            var cases = new (string Name, Func<SurfaceSpec, TerrainField> Make)[]
            {
                ("raised", s => new TerrainField(LocalSpec(s, 983), Local)),
                ("sunk", s => new TerrainField(LocalSpec(s, 984), Local)),
                ("no continents", s => new TerrainField(LocalSpec(s, 985), Local)),
                ("provinces SF-964", s => new TerrainField(TermStubs.Spec(s, TermStubs.Provinces), TermStubs.Registry)),
                ("plateau SF-963", s => new TerrainField(TermStubs.Spec(s, TermStubs.Plateau), TermStubs.Registry)),
                ("dome SF-961", s => new TerrainField(TermStubs.Spec(s, TermStubs.Dome), TermStubs.Registry)),
                ("crater swap SF-965", s => new TerrainField(TermStubs.Spec(s, TermStubs.CraterSwap), TermStubs.Registry)),
            };
            var fail = new List<string>();
            foreach (var (name, make) in cases)
            {
                int lakes = 0, lava = 0, aboveRing = 0, aboveRing4 = 0, moved = 0, drained = 0, craters = 0, inverted = 0;
                double worst = double.NegativeInfinity;
                Parallel.ForEach(LandformBodies(), b =>
                {
                    SurfaceSpec s = Golden[b];
                    var v4 = new TerrainField(s);
                    TerrainField f = make(s);
                    Assert.Empty(f.CompositionProblems);
                    // The shifts replace the basins: lakes they reach are lowered by the removal's range (left out of the counts).
                    TerrainField? reference = name == "raised" || name == "sunk" ? new TerrainField(LocalSpec(s, 982), Local) : null;
                    int l = 0, lv = 0, ar = 0, ar4 = 0, mv = 0, dr = 0, c = 0, inv = 0;
                    double w = double.NegativeInfinity;
                    foreach (LandformInfo i in v4.PlacedLandforms)
                    {
                        if (i.Kind == LandformKinds.LavaLakes)
                        {
                            if (reference != null && LevelOf(reference, i) is TerrainField.LakeLevel kept && kept.Fate != TerrainField.LakeFate.Unchanged) continue;
                            l++;
                            double centre = f.RawHeightM(i.X, i.Y, i.Z);
                            // The review's measure: the centre against the mean of a ring at 1.1 caldera radii (10 of today's 61
                            // lakes stand above it: the ring is not the rim).
                            bool above = centre > Ring(f, i, s.RadiusM, 1.1), above4 = v4.RawHeightM(i.X, i.Y, i.Z) > Ring(v4, i, s.RadiusM, 1.1);
                            if (above) ar++;
                            if (above4) ar4++;
                            if (above != above4) mv++;
                            if (v4.CategoryAt(i.X, i.Y, i.Z) == BiomeCategory.LavaLake && f.CategoryAt(i.X, i.Y, i.Z) != BiomeCategory.LavaLake) dr++;
                            if (f.LavaDepthAt(i.X, i.Y, i.Z) <= 0) continue;
                            lv++;
                            // Lava stands no higher above its rim's lowest point than today's lake did (today's are all below).
                            double allowance = Math.Max(0, v4.RawHeightM(i.X, i.Y, i.Z) - RimLow(v4, i, s.RadiusM));
                            double over = centre - RimLow(f, i, s.RadiusM) - allowance;
                            w = Math.Max(w, over);
                            if (over > RingToleranceM)
                                lock (fail) fail.Add(name + ", golden body " + b + ": lava " + over.ToString("F1") + " m above the rim's lowest point");
                        }
                        else if (i.Kind == LandformKinds.RayedCraters)
                        {
                            c++;
                            // The review's measure: the floor against the plain at 3 radii (a rough measure where the plain is
                            // rough: it is reported, and must not move under a constant shift).
                            double before = v4.RawHeightM(i.X, i.Y, i.Z) - Ring(v4, i, s.RadiusM, 3);
                            double after = f.RawHeightM(i.X, i.Y, i.Z) - Ring(f, i, s.RadiusM, 3);
                            if (before < 0 && after > 0) inv++;
                            // The floor lies below its own rim (the mean at 0.95 radii, where the pre-impact level is read).
                            if (f.RawHeightM(i.X, i.Y, i.Z) >= Ring(f, i, s.RadiusM, 0.95))
                                lock (fail) fail.Add(name + ", golden body " + b + ": a rayed crater's floor above its rim");
                        }
                    }
                    lock (fail)
                    {
                        lakes += l;
                        lava += lv;
                        aboveRing += ar;
                        aboveRing4 += ar4;
                        moved += mv;
                        drained += dr;
                        craters += c;
                        inverted += inv;
                        worst = Math.Max(worst, w);
                    }
                });
                _out.WriteLine(name + ": lava lakes " + lakes + " (with lava " + lava + ", centre above the 1.1-radius ring " + aboveRing + " against today's " +
                               aboveRing4 + ", " + moved + " changed side; drained " + drained + "; highest lava over its rim's lowest point, beyond today's, " +
                               worst.ToString("F1") + " m); rayed craters " + craters + ", floor turned above the plain at 3 radii " + inverted);
                if (name == "raised" || name == "sunk") Assert.Equal(0, moved + drained + inverted);
            }
            Assert.True(fail.Count == 0, fail.Count + " failures, first: " + (fail.Count > 0 ? fail[0] : ""));
        }

        [Fact]
        public void Levels_AreTodays_WhenNothingMovesTheGroundUnderThem()
        {
            // SF-960 puts an identity term at every hook (a substrate term among them, so the levels are read again): they must
            // come out bit for bit as placed, and so must the dev readouts.
            foreach (int b in LandformBodies())
            {
                SurfaceSpec s = Golden[b];
                var v4 = new TerrainField(s);
                var v5 = new TerrainField(TermStubs.Spec(s, TermStubs.NoOp), TermStubs.Registry);
                Assert.True(v5.Pipeline!.MovesGround);
                Assert.Equal(0, v5.LevelReads); // every term declares no change: nothing is read
                foreach (TerrainField.LakeLevel l in v5.LakeLevels) Assert.Equal(TerrainField.LakeFate.Unchanged, l.Fate);
                Assert.Equal(v4.LavaLakes.Count, v5.LavaLakes.Count);
                for (int k = 0; k < v4.LavaLakes.Count; k++)
                {
                    Assert.Equal(GoldenSurfaces.Bits(v4.LavaLakes[k].SurfaceHeightM), GoldenSurfaces.Bits(v5.LavaLakes[k].SurfaceHeightM));
                    Assert.Equal(GoldenSurfaces.Bits(v4.LavaLakes[k].MaxDepthM), GoldenSurfaces.Bits(v5.LavaLakes[k].MaxDepthM));
                }
                for (int k = 0; k < v4.PlacedLandforms.Count; k++) Assert.Equal(v4.PlacedLandforms[k].Detail, v5.PlacedLandforms[k].Detail);
            }
        }

        [Fact]
        public void IdentityAndOneTermArms_ReadNothing()
        {
            // The constructor budget (review round 5): the levels follow declared bounds, so identity terms (SF-960 at every
            // hook, SF-967's one term) make no field read on any golden body. The provinces' substrate shift moves the ground
            // everywhere: its reads are reported (seven floor points per lake on both grounds, 23 per hot caldera, 8 per
            // rayed crater).
            int bodies = 0, provinceReads = 0, most = 0;
            string slowest = "";
            for (int b = 0; b < Golden.Count; b++)
            {
                SurfaceSpec s = Golden[b];
                foreach (int n in new[] { TermStubs.NoOp, TermStubs.OneTerm })
                {
                    var f = new TerrainField(TermStubs.Spec(s, n), TermStubs.Registry);
                    Assert.True(f.LevelReads == 0, "SF-" + n + " on golden body " + b + ": " + f.LevelReads + " reads");
                }
                var p = new TerrainField(TermStubs.Spec(s, TermStubs.Provinces), TermStubs.Registry);
                provinceReads += p.LevelReads;
                if (p.LevelReads > most)
                {
                    most = p.LevelReads;
                    slowest = "golden body " + b + " (" + s.Landforms.LavaLakeCount + " lakes, " + s.Features.VolcanoCount + " volcanoes, " +
                              s.Landforms.RayCraterCount + " rayed craters, " + s.Kind + "/" + s.Style + ")";
                }
                bodies++;
            }
            _out.WriteLine(bodies + " golden bodies: identity terms read nothing; the provinces read " + provinceReads + " points in all, at most " + most + " on " + slowest);
        }

        // The test's features (SF 982-985: stubs, never eligible; tests put their records on specs). Each replaces today's
        // basins (or continents) so a constant term moves heights by exactly its value.

        private abstract class LocalFeature : FeatureDef
        {
            public override Eligibility Needs(PlanetState s) => Eligibility.No;

            public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w) { }
        }

        private sealed class Plus : HeightTerm
        {
            private readonly double _v;

            public Plus(double v) : base(Stage.Base, HeightBounds.Add(v, v)) => _v = v;

            public override double Apply(ref FieldContext c, double h) => h + _v;

            /// <summary>Exactly v everywhere: the levels move with it.</summary>
            public override HeightChange Change(in TermRegion region, double low, double high) => new HeightChange(_v, _v);
        }

        [Feature(982, "Test reference", Stage = Stage.Base, Replaces = Legacy.Basins)]
        private sealed class Reference982 : LocalFeature
        {
        }

        [Feature(983, "Test raise", Stage = Stage.Base, Replaces = Legacy.Basins)]
        private sealed class Raise983 : LocalFeature
        {
            public override void Compose(FeatureRecord record, ComposeContext context) => context.Add(new Plus(Shift(context.Spec)));
        }

        [Feature(984, "Test sink", Stage = Stage.Base, Replaces = Legacy.Basins)]
        private sealed class Sink984 : LocalFeature
        {
            public override void Compose(FeatureRecord record, ComposeContext context) => context.Add(new Plus(-Shift(context.Spec)));
        }

        [Feature(985, "Test no continents", Stage = Stage.Base, Replaces = Legacy.Continents)]
        private sealed class NoContinents985 : LocalFeature
        {
        }
    }
}
