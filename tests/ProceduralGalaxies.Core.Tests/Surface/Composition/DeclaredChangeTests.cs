using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Surface.Composition;
using ProceduralGalaxies.Core.Surface.Features;
using ProceduralGalaxies.GoldenCheck.Terms;
using Xunit;
using Xunit.Abstractions;

namespace ProceduralGalaxies.Core.Tests.Surface.Composition
{
    /// <summary>
    /// Declared bounds (surface features W6, review round 5): every height term declares the least and greatest change it makes
    /// over a region (<see cref="HeightTerm.Change"/>), and the lava lakes' levels follow those declarations instead of readings
    /// of the composed ground. Here each term type's declaration is checked against its real change, read densely (every point
    /// of a ring at 4,096 turns, the region's nearest point to each instance, and the extremes of the heights it meets), over
    /// random and adversarial regions: narrow bowls between any turns, bowls of 0.005-0.05 caldera radii, floors at every depth,
    /// grabens off the centre, twelve-crater populations. Then the field's own bound (<see cref="TerrainField.GroundChangeAt"/>,
    /// which turns the terms' declarations, the substrate's shifts and the replaced legacy terms into a bound of the composed
    /// ground less today's) is checked against both grounds read densely around every golden lava lake.
    /// </summary>
    public class DeclaredChangeTests
    {
        private readonly ITestOutputHelper _out;

        public DeclaredChangeTests(ITestOutputHelper output) => _out = output;

        private static IReadOnlyList<SurfaceSpec> Golden => GoldenSurfaces.Specs;

        /// <summary>The census's probe terms, one type at a time, each placed many times at random.</summary>
        public static IEnumerable<object[]> ProbeTypes()
        {
            foreach (int n in new[]
                     {
                         CensusProbes.Trough, CensusProbes.Table, CensusProbes.Flood, CensusProbes.Relax, CensusProbes.Tilt, CensusProbes.Bump, CensusProbes.Moat,
                         CensusProbes.Shift, CensusProbes.RimPit, CensusProbes.RimCrater, CensusProbes.GrabenProbed, CensusProbes.GrabenWide, CensusProbes.TiltToward,
                         CensusProbes.PopulationWide,
                     })
                yield return new object[] { n };
        }

        [Theory]
        [MemberData(nameof(ProbeTypes))]
        public void EveryProbeTerm_DeclaresATrueBound(int number)
        {
            var rng = new Random(9000 + number);
            var fail = new List<string>();
            var stats = new Stats();
            for (int trial = 0; trial < 24; trial++)
            {
                SurfaceSpec s = Golden[rng.Next(Golden.Count)];
                var v4 = new TerrainField(s);
                double lo = v4.RawMinM, hi = v4.RawMaxM;
                var (qx, qy, qz) = RandomUnit(rng);
                var (tx, ty, tz) = CompositionCensus.Tangent(qx, qy, qz);
                var at = new LandformInfo(LandformKinds.LavaLakes, qx, qy, qz, tx, ty, tz, 1, 1, 0, "probe");
                double cap = LogUniform(rng, 0.003, 0.25), chord = Chord(cap);
                var targets = new List<(double X, double Y, double Z)> { (qx, qy, qz) };
                FeatureRecord record;
                double ring = cap; // the scale the regions are drawn at
                switch (number)
                {
                    case CensusProbes.Trough:
                    case CensusProbes.RimPit:
                        record = CensusProbes.Record(number, qx, qy, qz, chord, Uniform(rng, lo, hi));
                        break;
                    case CensusProbes.Table:
                        record = CensusProbes.Record(number, qx, qy, qz, chord, Uniform(rng, lo, hi + 1000));
                        break;
                    case CensusProbes.Flood:
                        record = CensusProbes.Record(number, qx, qy, qz, chord, Uniform(rng, lo, hi));
                        break;
                    case CensusProbes.Relax:
                        record = CensusProbes.Record(number, qx, qy, qz, chord, Uniform(rng, 0, 2));
                        break;
                    case CensusProbes.Tilt:
                    case CensusProbes.Bump:
                    case CensusProbes.Shift:
                        record = CensusProbes.Record(number, qx, qy, qz, chord, Uniform(rng, -2000, 2000));
                        break;
                    case CensusProbes.Moat:
                        record = CensusProbes.Record(number, qx, qy, qz, chord, Uniform(rng, 0, 2000), Uniform(rng, 0.2, 0.9));
                        break;
                    case CensusProbes.RimCrater:
                        record = CensusProbes.Record(number, qx, qy, qz, chord, Uniform(rng, 1, 3000));
                        break;
                    case CensusProbes.GrabenProbed:
                    case CensusProbes.GrabenWide:
                    {
                        // Off the centre: the axis passes up to 0.8 of the reach from the region's usual centre.
                        double offset = Uniform(rng, 0.05, 0.8) * cap, half = Uniform(rng, 0.01, 0.08) * cap;
                        record = CensusProbes.Graben(at, number, offset, Uniform(rng, 0, 2 * Math.PI), 2.5 * cap, half, Uniform(rng, lo, hi));
                        break;
                    }
                    case CensusProbes.TiltToward:
                        record = CensusProbes.TiltRecord(at, cap, Uniform(rng, 0, 2 * Math.PI), Uniform(rng, -2000, 2000));
                        break;
                    default:
                    {
                        // Twelve craters on and about a caldera rim (radius rc): bowls of 0.005-0.05 rc, some fresh (0.2 of their
                        // diameter deep), some cut far down.
                        double rc = LogUniform(rng, 0.004, 0.05);
                        ring = rc;
                        var craters = new List<(double X, double Y, double Z, double R, double D)>();
                        for (int k = 0; k < 12; k++)
                        {
                            double r = LogUniform(rng, 0.005, 0.05) * rc;
                            var (x, y, z) = CompositionCensus.Around(at, rc * Uniform(rng, 0.97, 1.03), rng.NextDouble() * 2 * Math.PI);
                            double d = rng.Next(2) == 0 ? 0.4 * r * s.RadiusM : Uniform(rng, 1, 3000);
                            craters.Add((x, y, z, Chord(1.3 * r), d));
                            targets.Add((x, y, z));
                        }
                        record = CensusProbes.Population(number, craters);
                        break;
                    }
                }
                TerrainField f = CensusProbes.Field(s, record);
                Assert.Empty(f.CompositionProblems);
                foreach (var p in f.FeatureProbes()) targets.Add(p);
                var regions = Regions(rng, qx, qy, qz, ring, targets);
                Check(f, regions, targets, rng, "SF-" + number + " trial " + trial, fail, stats);
            }
            _out.WriteLine("SF-" + number + ": " + stats);
            Assert.True(fail.Count == 0, fail.Count + " failures, first: " + (fail.Count > 0 ? fail[0] : ""));
            Assert.True(stats.Cases > 500, stats.Cases + " cases");
        }

        [Fact]
        public void EveryTermStub_DeclaresATrueBound()
        {
            var rng = new Random(961);
            var fail = new List<string>();
            var stats = new Stats();
            foreach (int number in new[] { TermStubs.NoOp, TermStubs.Dome, TermStubs.FillPlain, TermStubs.Plateau, TermStubs.CraterSwap, TermStubs.OneTerm })
                for (int b = 0; b < Golden.Count; b += 3)
                {
                    TerrainField f = new TerrainField(TermStubs.Spec(Golden[b], number), TermStubs.Registry);
                    Assert.Empty(f.CompositionProblems);
                    var targets = new List<(double X, double Y, double Z)>(f.FeatureProbes());
                    if (targets.Count == 0) targets.Add(RandomUnit(rng));
                    var (qx, qy, qz) = targets[rng.Next(targets.Count)];
                    Check(f, Regions(rng, qx, qy, qz, LogUniform(rng, 0.01, 0.2), targets), targets, rng, "SF-" + number + " on golden body " + b, fail, stats);
                }
            _out.WriteLine("term stubs: " + stats);
            Assert.True(fail.Count == 0, fail.Count + " failures, first: " + (fail.Count > 0 ? fail[0] : ""));
        }

        [Fact]
        public void TheFieldsBound_HoldsAroundEveryLake()
        {
            // The compositions the census puts round a lake, and whole-body ones (a substrate shift, replaced craters and ranges,
            // a dome, a constant shift): the field's bound of the ground the lava lies on, composed less today's, against both
            // grounds read on the rim's ring and the ring at 1.5 radii (1,440 points each) and across the caldera.
            var lakes = new List<(int Body, LandformInfo Lake)>();
            for (int b = 0; b < Golden.Count; b++)
                foreach (LandformInfo i in new TerrainField(Golden[b]).PlacedLandforms)
                    if (i.Kind == LandformKinds.LavaLakes) lakes.Add((b, i));
            var fail = new List<string>();
            long checks = 0, bounded = 0;
            double slack = 0;
            Parallel.ForEach(lakes, c =>
            {
                var (b, i) = c;
                SurfaceSpec s = Golden[b];
                var v4 = new TerrainField(s);
                double rc = i.ScaleM / s.RadiusM, surface = v4.RawHeightM(i.X, i.Y, i.Z), depth = v4.LavaDepthAt(i.X, i.Y, i.Z), floor = surface - depth;
                var (rimLow, rimHigh) = DenseRing.Read(v4, i, rc);
                var (px, py, pz) = CompositionCensus.Around(i, rc, Math.PI / 16);
                var narrow = new List<(double X, double Y, double Z, double R, double D)> { (px, py, pz, Chord(1.3 * 0.01 * rc), 0.4 * 0.01 * rc * s.RadiusM) };
                var fields = new List<(string, TerrainField)>
                {
                    ("trough", CensusProbes.Field(s, CensusProbes.Record(CensusProbes.Trough, i.X, i.Y, i.Z, Chord(4 * rc), floor + 0.75 * (rimLow - floor)))),
                    ("plateau", CensusProbes.Field(s, CensusProbes.Record(CensusProbes.Table, i.X, i.Y, i.Z, Chord(4 * rc), surface + 1000))),
                    ("fill", CensusProbes.Field(s, CensusProbes.Record(CensusProbes.Flood, i.X, i.Y, i.Z, Chord(6 * rc), surface + 2000))),
                    ("relax", CensusProbes.Field(s, CensusProbes.Record(CensusProbes.Relax, i.X, i.Y, i.Z, Chord(4 * rc), 0.5))),
                    ("tilt", CensusProbes.Field(s, CensusProbes.Record(CensusProbes.Tilt, i.X, i.Y, i.Z, Chord(3 * rc), Math.Max(1, rimHigh - floor)))),
                    ("bump", CensusProbes.Field(s, CensusProbes.Record(CensusProbes.Bump, i.X, i.Y, i.Z, Chord(1.2 * rc), Math.Max(1, rimLow - floor)))),
                    ("moat", CensusProbes.Field(s, CensusProbes.Record(CensusProbes.Moat, i.X, i.Y, i.Z, Chord(2 * rc), Math.Max(1, rimLow - floor), 0.5))),
                    ("shift up", CensusProbes.Field(s, CensusProbes.Record(CensusProbes.Shift, 0, 1, 0, 2, 500))),
                    ("shift down", CensusProbes.Field(s, CensusProbes.Record(CensusProbes.Shift, 0, 1, 0, 2, -500))),
                    ("rim pit", CensusProbes.Field(s, CensusProbes.Record(CensusProbes.RimPit, px, py, pz, Chord(0.12 * rc), floor - 50))),
                    ("rim crater", CensusProbes.Field(s, CensusProbes.Record(CensusProbes.RimCrater, px, py, pz, Chord(0.15 * rc), rimHigh - floor + 50))),
                    ("graben", CensusProbes.Field(s, CensusProbes.Graben(i, CensusProbes.GrabenWide, 0.7 * rc, 4.0, 2.5 * rc, 0.03 * rc, floor - 50))),
                    ("narrow bowl", CensusProbes.Field(s, CensusProbes.Population(CensusProbes.PopulationWide, narrow))),
                    ("provinces SF-964", new TerrainField(TermStubs.Spec(s, TermStubs.Provinces), TermStubs.Registry)),
                    ("crater swap SF-965", new TerrainField(TermStubs.Spec(s, TermStubs.CraterSwap), TermStubs.Registry)),
                    ("dome SF-961", new TerrainField(TermStubs.Spec(s, TermStubs.Dome), TermStubs.Registry)),
                };
                long n = 0, nb = 0;
                double sl = 0;
                foreach (var (name, f) in fields)
                {
                    Assert.Empty(f.CompositionProblems);
                    foreach (var (region, label) in new[]
                             {
                                 (new TermRegion(i.X, i.Y, i.Z, rc, rc), "rim's ring"), (new TermRegion(i.X, i.Y, i.Z, 1.5 * rc, 1.5 * rc), "ring at 1.5 radii"),
                                 (new TermRegion(i.X, i.Y, i.Z, 0, rc), "caldera"),
                             })
                    {
                        HeightChange d = f.GroundChangeAt(region);
                        double least = double.PositiveInfinity, most = double.NegativeInfinity;
                        foreach (var (x, y, z) in GroundPoints(i, region))
                        {
                            double change = f.LakeGroundAt(x, y, z, false) - f.LakeGroundAt(x, y, z, true);
                            least = Math.Min(least, change);
                            most = Math.Max(most, change);
                        }
                        double tol = 1e-9 * Math.Max(1, Math.Max(Math.Abs(v4.RawMinM), Math.Abs(v4.RawMaxM)));
                        n++;
                        if (d.Min < 0 || d.Max > 0) nb++;
                        if (least < d.Min - tol || most > d.Max + tol)
                            lock (fail) fail.Add("golden body " + b + ", " + name + ", " + label + ": declared " + d + ", read [" + least.ToString("G6", CultureInfo.InvariantCulture) +
                                                 ", " + most.ToString("G6", CultureInfo.InvariantCulture) + "]");
                        if (d.Min < 0 && !double.IsInfinity(least)) sl = Math.Max(sl, least - d.Min);
                    }
                }
                lock (fail)
                {
                    checks += n;
                    bounded += nb;
                    slack = Math.Max(slack, sl);
                }
            });
            _out.WriteLine(lakes.Count + " lakes, " + checks + " regions (" + bounded + " the composition can move), most slack " + slack.ToString("F0") + " m");
            Assert.True(fail.Count == 0, fail.Count + " failures, first: " + (fail.Count > 0 ? fail[0] : ""));
            Assert.True(lakes.Count > 40 && bounded > checks / 2, checks + " regions, " + bounded + " moved");
        }

        // ---- the check ----

        private sealed class Stats
        {
            public long Cases, Reached, Points;
            public double MostSlack;

            public override string ToString() => Cases + " term-region cases (" + Reached + " the term reaches), " + Points + " points read; most slack " +
                                                 MostSlack.ToString("G4", CultureInfo.InvariantCulture) + " m";
        }

        /// <summary>
        /// Every height term of <paramref name="f"/> against its declaration over each region: the real change (the term's
        /// <c>Apply</c> less the height, 0 outside its cap, as the pipeline runs it) at every point read, for the lowest,
        /// highest and middle heights it can meet and two more between, must lie inside the declared bounds.
        /// </summary>
        private static void Check(TerrainField f, List<TermRegion> regions, List<(double X, double Y, double Z)> targets, Random rng, string label,
            List<string> fail, Stats stats)
        {
            TerrainPipeline p = f.Pipeline!;
            for (int i = 0; i < p.Heights.Length; i++)
            {
                HeightTerm t = p.Heights[i];
                double low = p.HeightLow[i], high = p.HeightHigh[i];
                double tol = 1e-9 * Math.Max(1, Math.Max(Math.Abs(low), Math.Abs(high)));
                var hs = new[] { low, high, 0.5 * (low + high), Uniform(rng, low, high), Uniform(rng, low, high) };
                foreach (TermRegion r in regions)
                {
                    HeightChange? declared = TerrainField.DeclaredChange(p, i, r);
                    Assert.True(declared != null, label + ": an unusable declaration");
                    HeightChange d = declared!.Value;
                    double least = double.PositiveInfinity, most = double.NegativeInfinity;
                    var ctx = default(FieldContext);
                    int n = 0;
                    foreach (var (x, y, z) in Points(r, targets, rng))
                    {
                        n++;
                        foreach (double h in hs)
                        {
                            double change = 0;
                            if (t.Covers(x, y, z))
                            {
                                ctx = default;
                                ctx.X = x;
                                ctx.Y = y;
                                ctx.Z = z;
                                change = t.Apply(ref ctx, h) - h;
                            }
                            least = Math.Min(least, change);
                            most = Math.Max(most, change);
                        }
                    }
                    stats.Cases++;
                    stats.Points += n;
                    if (!d.IsNone) stats.Reached++;
                    if (d.Min < 0) stats.MostSlack = Math.Max(stats.MostSlack, least - d.Min);
                    if (least < d.Min - tol || most > d.Max + tol)
                        fail.Add(label + ", " + t.GetType().Name + " over " + r + ": declared " + d + ", read [" + least.ToString("G9", CultureInfo.InvariantCulture) + ", " +
                                 most.ToString("G9", CultureInfo.InvariantCulture) + "] (heights " + low.ToString("F0", CultureInfo.InvariantCulture) + ".." +
                                 high.ToString("F0", CultureInfo.InvariantCulture) + ")");
                }
            }
        }

        /// <summary>
        /// Regions about (qx, qy, qz) at scale <paramref name="scale"/> (radians): circles centred near it, circles through it and
        /// through each target (a ring that crosses an instance's centre, as a caldera rim crosses a narrow bowl), caps and annuli.
        /// </summary>
        private static List<TermRegion> Regions(Random rng, double qx, double qy, double qz, double scale, List<(double X, double Y, double Z)> targets)
        {
            var list = new List<TermRegion>();
            for (int k = 0; k < 6; k++)
            {
                var (cx, cy, cz) = Near(rng, qx, qy, qz, Uniform(rng, 0, 2) * scale);
                double rho = LogUniform(rng, scale / 50, 2 * scale);
                list.Add(new TermRegion(cx, cy, cz, rho, rho));
            }
            for (int k = 0; k < 6; k++)
            {
                // A circle through a target: its centre rho away from it.
                var (gx, gy, gz) = targets[rng.Next(targets.Count)];
                double rho = LogUniform(rng, scale / 20, 1.5 * scale);
                var (cx, cy, cz) = Near(rng, gx, gy, gz, rho);
                double angle = TermRegion.Angle(cx, cy, cz, gx, gy, gz);
                list.Add(new TermRegion(cx, cy, cz, angle, angle));
            }
            for (int k = 0; k < 4; k++)
            {
                var (cx, cy, cz) = Near(rng, qx, qy, qz, Uniform(rng, 0, 1.5) * scale);
                list.Add(new TermRegion(cx, cy, cz, 0, LogUniform(rng, scale / 30, 1.5 * scale)));
            }
            for (int k = 0; k < 4; k++)
            {
                var (cx, cy, cz) = Near(rng, qx, qy, qz, Uniform(rng, 0, 1.5) * scale);
                double a = LogUniform(rng, scale / 30, scale), b = a * Uniform(rng, 1.05, 2);
                list.Add(new TermRegion(cx, cy, cz, a, b));
            }
            list.Add(new TermRegion(qx, qy, qz, scale, scale)); // the ring about the centre
            list.Add(new TermRegion(qx, qy, qz, 1.5 * scale, 1.5 * scale));
            list.Add(new TermRegion(qx, qy, qz, 0, scale));
            return list;
        }

        /// <summary>
        /// Points of a region: a circle at 4,096 turns (and 512 random ones); a cap or annulus at 2,048 random points and 1,024
        /// turns on each edge; and the region's nearest point to each target.
        /// </summary>
        private static IEnumerable<(double X, double Y, double Z)> Points(TermRegion r, List<(double X, double Y, double Z)> targets, Random rng)
        {
            var (e1x, e1y, e1z) = CompositionCensus.Tangent(r.X, r.Y, r.Z);
            if (r.Inner == r.Outer)
            {
                for (int k = 0; k < 4096; k++) yield return CompositionCensus.Around(r.X, r.Y, r.Z, e1x, e1y, e1z, r.Outer, k * 2 * Math.PI / 4096);
                for (int k = 0; k < 512; k++) yield return CompositionCensus.Around(r.X, r.Y, r.Z, e1x, e1y, e1z, r.Outer, rng.NextDouble() * 2 * Math.PI);
            }
            else
            {
                double a2 = r.Inner * r.Inner, b2 = r.Outer * r.Outer;
                for (int k = 0; k < 2048; k++)
                    yield return CompositionCensus.Around(r.X, r.Y, r.Z, e1x, e1y, e1z, Math.Sqrt(a2 + rng.NextDouble() * (b2 - a2)), rng.NextDouble() * 2 * Math.PI);
                for (int k = 0; k < 1024; k++)
                {
                    yield return CompositionCensus.Around(r.X, r.Y, r.Z, e1x, e1y, e1z, r.Outer, k * 2 * Math.PI / 1024);
                    if (r.Inner > 0) yield return CompositionCensus.Around(r.X, r.Y, r.Z, e1x, e1y, e1z, r.Inner, k * 2 * Math.PI / 1024);
                }
            }
            foreach (var (gx, gy, gz) in targets) yield return NearestIn(r, gx, gy, gz);
        }

        /// <summary>Points the ground is read at for the field's bound: a ring at 1,440 turns, a cap at 1,000 random points and its edge.</summary>
        private static IEnumerable<(double X, double Y, double Z)> GroundPoints(LandformInfo i, TermRegion r)
        {
            if (r.Inner == r.Outer)
            {
                for (int k = 0; k < DenseRing.Points; k++) yield return CompositionCensus.Around(i, r.Outer, k * 2 * Math.PI / DenseRing.Points);
                yield break;
            }
            var rng = new Random(17);
            yield return (i.X, i.Y, i.Z);
            for (int k = 0; k < 1000; k++) yield return CompositionCensus.Around(i, r.Outer * Math.Sqrt(rng.NextDouble()), rng.NextDouble() * 2 * Math.PI);
            for (int k = 0; k < 360; k++) yield return CompositionCensus.Around(i, r.Outer, k * 2 * Math.PI / 360);
        }

        /// <summary>The region's direction nearest unit vector g (along the great circle from the centre toward it).</summary>
        private static (double X, double Y, double Z) NearestIn(TermRegion r, double gx, double gy, double gz)
        {
            double d = TermRegion.Angle(r.X, r.Y, r.Z, gx, gy, gz), a = Math.Min(r.Outer, Math.Max(r.Inner, d));
            double dot = r.X * gx + r.Y * gy + r.Z * gz;
            double ux = gx - dot * r.X, uy = gy - dot * r.Y, uz = gz - dot * r.Z, n = Math.Sqrt(ux * ux + uy * uy + uz * uz);
            if (n < 1e-12) (ux, uy, uz, n) = (CompositionCensus.Tangent(r.X, r.Y, r.Z).X, CompositionCensus.Tangent(r.X, r.Y, r.Z).Y, CompositionCensus.Tangent(r.X, r.Y, r.Z).Z, 1);
            double ca = Math.Cos(a), sa = Math.Sin(a);
            double x = ca * r.X + sa * ux / n, y = ca * r.Y + sa * uy / n, z = ca * r.Z + sa * uz / n, m = Math.Sqrt(x * x + y * y + z * z);
            return (x / m, y / m, z / m);
        }

        private static (double X, double Y, double Z) Near(Random rng, double x, double y, double z, double angle)
        {
            var (tx, ty, tz) = CompositionCensus.Tangent(x, y, z);
            return CompositionCensus.Around(x, y, z, tx, ty, tz, angle, rng.NextDouble() * 2 * Math.PI);
        }

        private static (double X, double Y, double Z) RandomUnit(Random rng)
        {
            double z = 2 * rng.NextDouble() - 1, a = 2 * Math.PI * rng.NextDouble(), r = Math.Sqrt(1 - z * z);
            return (r * Math.Cos(a), r * Math.Sin(a), z);
        }

        private static double Uniform(Random rng, double a, double b) => a + (b - a) * rng.NextDouble();

        private static double LogUniform(Random rng, double a, double b) => a * Math.Exp(Math.Log(b / a) * rng.NextDouble());

        private static double Chord(double angle) => 2 * Math.Sin(0.5 * angle);
    }
}
