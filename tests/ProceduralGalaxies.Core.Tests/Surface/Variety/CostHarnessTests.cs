using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Surface.Variety;
using ProceduralGalaxies.Core.Systems;
using ProceduralGalaxies.GoldenCheck;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Surface.Variety
{
    /// <summary>
    /// The cost harness (surface features plan, wave 0 W2; GoldenCheck <c>--cost-ab</c>, <c>--cost-cmd</c>, <c>--cost-set</c>):
    /// the committed stratified set and walk set are what the selection gives at version 4, every set body regenerates with a
    /// surface, the walk's caps follow the field's probe order, the child protocol answers every measurement, and the
    /// statistics are the documented ones. The timings themselves are not tested (they are machine numbers, recorded in
    /// <c>tests/variety/cost-v4.txt</c>).
    /// </summary>
    public class CostHarnessTests
    {
        private static string CostFile()
        {
            string? path = CostSet.FindCommitted(AppContext.BaseDirectory);
            Assert.True(path != null, "tests/variety/cost-v4.txt not found above " + AppContext.BaseDirectory);
            return path!;
        }

        private static string[] Lines(string text, string block, params string[] keys) =>
            VarietyScorecard.Parse(text)[block].Where(kv => keys.Contains(kv.Key)).Select(kv => kv.Key + " " + kv.Value).ToArray();

        [Fact]
        public void CommittedSetsAreTheVersion4Selection()
        {
            CostSelection sel = CostSet.Select(VarietyRegressionTests.Sampler, 4);
            string now = CostSet.Format(sel), committed = File.ReadAllText(CostFile());
            Assert.Equal(CostSet.DefaultCount, sel.Set.Count);
            Assert.Equal(sel.Set.Count, sel.Set.Select(b => b.Id.ToString()).Distinct().Count());
            Assert.True(sel.Walk.Count == CostSet.DefaultWalkCount + CostSet.ReferenceBodies.Length, "walk set of " + sel.Walk.Count);
            foreach (string block in new[] { "set", "walkset" })
                Assert.Equal(Lines(committed, block, "set.version", "set.sample", "set.strata", "set.bodies", "stratum", "body"),
                             Lines(now, block, "set.version", "set.sample", "set.strata", "set.bodies", "stratum", "body"));
            // Every stratum is measured, rare ones with at least the floor (or all they have).
            foreach (CostStratum s in sel.Strata)
                Assert.True(s.Taken >= Math.Min(s.InSample, CostSet.MinPerStratum), s.Name + " took " + s.Taken);
        }

        [Fact]
        public void QuotasKeepTheFloorTheTotalAndTheSizes()
        {
            Assert.Equal(new[] { 2, 3, 1 }, CostSet.Quotas(new[] { 2, 3, 1 }, 10, 6)); // fewer bodies than the count: all of them
            int[] q = CostSet.Quotas(new[] { 1000, 10, 3, 500 }, 100, 6);
            Assert.Equal(100, q.Sum());
            Assert.Equal(3, q[2]);                    // all it has
            Assert.True(q[1] >= 6 && q[1] <= 10);
            Assert.True(q[0] > q[3] && q[3] > q[1]);  // the rest in proportion
            int[] tight = CostSet.Quotas(new[] { 50, 50, 50, 50, 50 }, 12, 6); // floors larger than the count allows
            Assert.Equal(12, tight.Sum());
            Assert.True(tight.Max() - tight.Min() <= 1);
            for (int count = 1; count <= 60; count++)
            {
                int[] v = CostSet.Quotas(new[] { 40, 7, 1, 13, 0, 22 }, count, 4);
                Assert.Equal(Math.Min(count, 83), v.Sum());
                Assert.Equal(0, v[4]);
                Assert.True(v.Zip(new[] { 40, 7, 1, 13, 0, 22 }, (a, b) => a <= b).All(x => x));
            }
        }

        [Fact]
        public void SetBodiesRegenerateAndGenerateIsReproducible()
        {
            var refs = CostSet.Read(File.ReadAllText(CostFile()), "set");
            Assert.Equal(CostSet.DefaultCount, refs.Count);
            // Every 8th body (25, every stratum's first rows), at versions 4 and 1: each has a surface of that version.
            var some = refs.Where((_, i) => i % 8 == 0).ToList();
            foreach (int version in new[] { 4, 1 })
            {
                List<CostBody> bodies = CostBench.Resolve("set", some, version);
                Assert.Equal(some.Count, bodies.Count);
                Assert.All(bodies, b => Assert.Equal(version, b.Surface.Version));
                if (version != 4) continue;
                Assert.All(bodies, b => Assert.Equal(b.Label, LookKeyV4.Class(b.Surface))); // the stratum it was chosen in
                var bench = new CostBench(bodies, version, 50);
                for (int i = 0; i < bodies.Count; i++)
                    Assert.True(bench.OceanArgument(i) != null, bodies[i].Id + ": no direct Generate call reproduces the mapping");
            }
            var walk = CostSet.Read(File.ReadAllText(CostFile()), "walkset");
            List<CostBody> walkBodies = CostBench.Resolve("walkset", walk, 4);
            Assert.Equal(walk.Count, walkBodies.Count);
            Assert.All(walkBodies.Skip(CostSet.ReferenceBodies.Length), b => Assert.True(CostSet.PlacedFeatures(b.Surface) >= 5, b.Id + " is not busy"));
        }

        [Fact]
        public void WalkCapsFollowTheProbeOrder()
        {
            int bodies = 0, troughs = 0, checkedCentres = 0;
            var mapper = new KspMapper(ScaleProfile.Stock, PoolLimits.Default);
            foreach (var (sys, spec) in Golden.SystemsForSurfaces())
                foreach (var (k, plain) in SurfaceDigest.Surfaces(spec))
                {
                    // The golden surfaces as they are, and with every landform the body suits forced (the landform digest's bodies).
                    BodyData? b = sys.Planets.Concat(sys.Planets.SelectMany(p => p.Moons)).FirstOrDefault(x => x.Id.Equals(k.Id));
                    SurfaceSpec? forced = b == null ? null : SurfaceGenerator.Generate(b, k, landforms: LandformKinds.All, forceLandforms: true);
                    foreach (SurfaceSpec? s in new[] { plain, forced })
                    {
                        if (s == null) continue;
                        var field = new TerrainField(s);
                        IReadOnlyList<CostCap> caps = CostWalk.CapsOf(field);
                        int v = s.Features.VolcanoCount, bs = s.Features.BasinCount, lf = field.PlacedLandforms.Count;
                        int t = caps.Count - v - bs - lf;
                        Assert.True(s.Features.CanyonCount == 0 ? t == 0 : t >= s.Features.CanyonCount, k.Id + ": " + t + " troughs for " + s.Features.CanyonCount + " canyons");
                        Assert.All(caps, c => Assert.True(c.Reach > 0 && c.Reach <= Math.PI / 2, k.Id + " " + c.Label + " reach " + c.Reach));
                        // Landform probes start after the B3 ones; a rayed crater's first probe and a lava lake's are its centre.
                        var probes = field.FeatureProbes().ToList();
                        int at = 2 * v + 2 * bs + t;
                        foreach (LandformInfo l in field.PlacedLandforms)
                        {
                            if (l.Kind == LandformKinds.RayedCraters || l.Kind == LandformKinds.LavaLakes)
                            {
                                Assert.True(Math.Abs(probes[at].X - l.X) + Math.Abs(probes[at].Y - l.Y) + Math.Abs(probes[at].Z - l.Z) < 1e-12,
                                    k.Id + ": probe " + at + " is not the " + l.Kind + " centre");
                                checkedCentres++;
                            }
                            at += CostWalk.ProbesOf(l.Kind);
                        }
                        Assert.Equal(probes.Count, at);
                        bodies++;
                        troughs += t;
                    }
                }
            Assert.True(bodies > 1000 && troughs > 0 && checkedCentres > 50, bodies + " surfaces, " + troughs + " troughs, " + checkedCentres + " centres");
        }

        [Fact]
        public void WalkFindsAWorstPointInsideTheCaps()
        {
            var walk = CostSet.Read(File.ReadAllText(CostFile()), "walkset");
            CostBody mesa = CostBench.Resolve("walkset", walk.Take(1).ToList(), 4).Single();
            var w = new CostWalk(new TerrainField(mesa.Surface));
            Assert.True(w.Caps.Count > 0 && w.Points == w.Points / CostWalk.PathPoints * CostWalk.PathPoints);
            Assert.Contains(w.Caps, c => c.Label == "mesas");
            CostWalkResult r = w.Run(1);
            Assert.True(r.WorstSegmentUs >= r.MeanUs && r.MeanUs > 0 && r.WorstPointUs > 0);
            Assert.True(Math.Abs(r.WorstLatDeg) <= 90 && Math.Abs(r.WorstLonDeg) <= 180 && r.WorstPath.Length > 0);
        }

        [Fact]
        public void ServerAnswersEveryMeasurement()
        {
            var refs = CostSet.Read(File.ReadAllText(CostFile()), "set").Take(3).ToList();
            string dir = Path.Combine(Path.GetTempPath(), "pg-cost-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string file = Path.Combine(dir, "three.txt");
                File.WriteAllText(file, "[set]\n" + string.Concat(refs.Select(r => "body " + r.Id + " " + r.Stratum + "\n")));
                var input = new StringReader("sample 0\nheight 1\nctor 2 1\ngen 0 1\nmap 1 1\nglobe 2\nwalk 0 1\nbogus 0\nsample 9\nquit\n");
                var output = new StringWriter(CultureInfo.InvariantCulture);
                int code = CostServe.Serve(new[] { "--cost-serve", "--version", "4", "--directions", "50", "--set", file + ":set" }, input, output);
                Assert.Equal(0, code);
                string[] lines = output.ToString().Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0).ToArray();
                Assert.StartsWith("ready 3 runtime ", lines[0]);
                Assert.Contains(" build " + SurfaceGenerator.Version + " version 4 directions 50 protocol " + CostServe.ProtocolVersion, lines[0]);
                for (int i = 0; i < 3; i++)
                {
                    string[] p = lines[1 + i].Split(' ');
                    Assert.Equal(new[] { "body", i.ToString(CultureInfo.InvariantCulture), "set", refs[i].Id.ToString() }, p.Take(4).ToArray());
                    Assert.Equal(16, p[5].Length); // the surface digest
                }
                Assert.Equal("end", lines[4]);
                string[] answers = lines.Skip(5).ToArray();
                Assert.Equal(9, answers.Length);
                double N(string s) => double.Parse(s, CultureInfo.InvariantCulture);
                Assert.True(N(answers[0]) > 0 && N(answers[1]) > 0 && N(answers[2]) > 0 && N(answers[3]) > 0, string.Join(" | ", answers));
                string[] map = answers[4].Split(' ');
                Assert.True(map.Length == 2 && N(map[0]) > N(map[1]) && N(map[1]) > 0, answers[4]);
                Assert.True(N(answers[5]) > 0, answers[5]);
                string[] walk = answers[6].Split(' ');
                Assert.Equal(11, walk.Length); // nine fields, then the ground map call's mean and worst segment
                Assert.True(int.Parse(walk[2], CultureInfo.InvariantCulture) == 0 || N(walk[4]) > 0, answers[6]);
                Assert.StartsWith("error unknown command", answers[7]);
                Assert.StartsWith("error", answers[8]);
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        [Fact]
        public void ServerRefusesAVersionItDoesNotHave()
        {
            foreach (int version in new[] { SurfaceGenerator.Version + 1, SurfaceGenerator.MinSupportedVersion - 1 })
            {
                var output = new StringWriter(CultureInfo.InvariantCulture);
                int code = CostServe.Serve(new[] { "--cost-serve", "--version", version.ToString(CultureInfo.InvariantCulture) }, new StringReader("quit\n"), output);
                Assert.Equal(2, code);
                Assert.Equal("error surface version " + version + " is not in this build (it has " + SurfaceGenerator.MinSupportedVersion + " to " +
                             SurfaceGenerator.Version + ")", output.ToString().Trim());
            }
            var bad = new StringWriter(CultureInfo.InvariantCulture);
            Assert.Equal(2, CostServe.Serve(new[] { "--cost-serve", "--bogus" }, new StringReader(""), bad));
            Assert.Equal("error unknown argument --bogus", bad.ToString().Trim());
            bad = new StringWriter(CultureInfo.InvariantCulture);
            Assert.Equal(2, CostServe.Serve(new[] { "--cost-serve", "--version" }, new StringReader(""), bad));
            Assert.Equal("error no value after --version", bad.ToString().Trim());
        }

        [Fact]
        public void ChildrenRunTheirOwnVersionUnlessOneIsAsked()
        {
            // The driver's own SurfaceGenerator.Version never reaches a child unasked: a build under test that bumps the version
            // is timed at its new version.
            List<string> own = CostAB.ServeArgs(null, 2000, new[] { "golden", "x.txt:set" });
            Assert.Equal(new[] { "--cost-serve", "--directions", "2000", "--set", "golden", "--set", "x.txt:set" }, own);
            Assert.Equal(new[] { "--cost-serve", "--version", "3", "--directions", "50", "--set", "golden" }, CostAB.ServeArgs(3, 50, new[] { "golden" }));

            const string ready = "ready 970 runtime Mono_4.0.30319.42000 build 5 version 4 directions 2000 protocol 1";
            Assert.Equal(5, CostAB.ReadyField(ready, "build"));
            Assert.Equal(4, CostAB.ReadyField(ready, "version"));
            Assert.Null(CostAB.ReadyField(ready, "missing"));

            Assert.Equal("the build's own", CostAB.VersionOrigin(null, 5));
            Assert.Equal("asked; build 5", CostAB.VersionOrigin(4, 5));
            Assert.Contains("a and b run different surface versions (4 and 5), not both asked for", CostAB.VersionNote(new[] { ("a", (int?)null, 4), ("b", (int?)null, 5) }));
            Assert.NotNull(CostAB.VersionNote(new[] { ("a", (int?)4, 4), ("b", (int?)null, 5) }));
            Assert.Null(CostAB.VersionNote(new[] { ("a", (int?)4, 4), ("b", (int?)5, 5) }));  // both asked: what the user wanted
            Assert.Null(CostAB.VersionNote(new[] { ("a", (int?)null, 4), ("b", (int?)null, 4) }));
            Assert.Null(CostAB.VersionNote(new[] { ("a", (int?)null, 4) }));

            // A refusal is passed on as such, not as "a build from before W2".
            string refused = CostAB.StartFailure("a", "base.exe", "error surface version 5 is not in this build (it has 1 to 4)", 2);
            Assert.StartsWith("Build a (base.exe) refused to start the cost server: surface version 5 is not in this build (it has 1 to 4). Leave out --version", refused);
            Assert.DoesNotContain("W2", refused);
            Assert.Equal("Build b (x) stopped before starting the cost server (exit code 1); its error output is above.", CostAB.StartFailure("b", "x", null, 1));
            Assert.Contains("builds from before surface features W2 have no --cost-serve); it printed: runtime: Mono 6.12",
                            CostAB.StartFailure("b", "old.exe", "runtime: Mono 6.12", null));
        }

        [Fact]
        public void DriverReportsEachChildsVersion()
        {
            // Two children of this build (dotnet ProceduralGalaxies.GoldenCheck.dll) on three set bodies, one quick round.
            var refs = CostSet.Read(File.ReadAllText(CostFile()), "set").Take(3).ToList();
            string dir = Path.Combine(Path.GetTempPath(), "pg-cost-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string file = Path.Combine(dir, "three.txt"), report = Path.Combine(dir, "report.txt");
                File.WriteAllText(file, "[set]\n" + string.Concat(refs.Select(r => "body " + r.Id + " " + r.Stratum + "\n")));
                string[] Args(params string[] extra) =>
                    new[] { "--cost-ab", "self", "--set", file + ":set", "--measure", "sample", "--rounds", "1", "--directions", "20", "--cpu", "none", "--out", report }
                        .Concat(extra).ToArray();
                int v = SurfaceGenerator.Version;

                Assert.Equal(0, CostAB.Run(Args()));
                string text = File.ReadAllText(report);
                Assert.Contains("# surface versions: a " + v + " (the build's own), b " + v + " (the build's own)\n", text);
                Assert.DoesNotContain("# note:", text);
                Assert.Contains("# surfaces identical in a and b (digest): 3 of 3\n", text);

                Assert.Equal(0, CostAB.Run(Args("--version-a", "1", "--version-b", v.ToString(CultureInfo.InvariantCulture))));
                text = File.ReadAllText(report);
                Assert.Contains("# surface versions: a 1 (asked; build " + v + "), b " + v + " (asked; build " + v + ")\n", text);
                Assert.Contains(" build " + v + " version 1 ", text);

                var e = Assert.Throws<InvalidOperationException>(() => CostAB.Run(Args("--version-b", (v + 1).ToString(CultureInfo.InvariantCulture))));
                Assert.Contains("refused to start the cost server: surface version " + (v + 1) + " is not in this build", e.Message);
                Assert.DoesNotContain("from before surface features W2", e.Message);
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        [Fact]
        public void StatisticsAreTheDocumentedOnes()
        {
            Assert.Equal(2.0, CostAB.Median(new[] { 3.0, 1, 2 }));
            Assert.Equal(2.5, CostAB.Median(new[] { 4.0, 1, 2, 3 }));
            // p99 as --bench-terrain takes it: the sorted value at floor(0.99 (n − 1)).
            double[] hundred = Enumerable.Range(1, 100).Select(i => (double)i).Reverse().ToArray();
            Assert.Equal(99.0, CostAB.Percentile(hundred, 0.99));
            Assert.Equal(4.0, CostAB.Percentile(new[] { 1.0, 2, 3, 4, 5 }, 0.99)); // floor(0.99 × 4) = 3
            Assert.Equal("mean +0.1000 ± 0.0000 p99 +0.1000 max +0.1000 rel +5.00 %", CostAB.Delta(new[] { 1.0, 2, 3 }, new[] { 1.1, 2.1, 3.1 }));
            Assert.Equal("mean 2.0000 p50 2.0000 p99 2.0000 max 3.0000 wmean 1.5000",
                         CostAB.Summary(new[] { 1.0, 2, 3 }, new[] { 0.5, 0.5, 0 }));
            double[]? w = CostAB.Weights(new[] { "x", "x", "y" }, new Dictionary<string, double> { ["x"] = 0.8, ["y"] = 0.2 });
            Assert.Equal(new[] { 0.4, 0.4, 0.2 }, w);
            Assert.Null(CostAB.Weights(new[] { "x", "z" }, new Dictionary<string, double> { ["x"] = 1 }));
        }
    }
}
