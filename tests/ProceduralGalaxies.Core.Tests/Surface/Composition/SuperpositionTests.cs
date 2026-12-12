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
    /// Today's younger landforms lie on top of what features compose, and a buried one leaves no trace (surface features W6;
    /// review findings: a plateau over a lava lake left lava standing tens of metres above a flat plain, and a stage-4 fill
    /// buried every lava lake and rayed crater flat but kept their lava depth, LavaLake and Rays biomes and lake glow). Each
    /// case puts one term over one golden landform: a plateau (a stage-2 max table) or a fill (a stage-4 fill to a level),
    /// and compares the field against the same term with the landform's legacy kind replaced.
    /// </summary>
    public class SuperpositionTests
    {
        private readonly ITestOutputHelper _out;

        public SuperpositionTests(ITestOutputHelper output) => _out = output;

        private static IReadOnlyList<SurfaceSpec> Golden => GoldenSurfaces.Specs;

        private const int Plateau = 986, PlateauNoLakes = 987, Fill = 988, FillNoLakes = 989, FillNoRays = 990, FillNoDunes = 991;
        private const int Painted = 992, PaintedNoRays = 993, PaintedNoDunes = 994, Trough = 995;

        private static readonly FeatureRegistry Local = FeatureRegistry.Build(new[]
        {
            typeof(Plateau986), typeof(PlateauNoLakes987), typeof(Fill988), typeof(FillNoLakes989), typeof(FillNoRays990), typeof(FillNoDunes991),
            typeof(Painted992), typeof(PaintedNoRays993), typeof(PaintedNoDunes994), typeof(Trough995),
        });

        /// <summary>
        /// <paramref name="s"/> at version 5 holding test feature <paramref name="number"/>: a term centred on (x, y, z), its cap
        /// <paramref name="capChord"/> (unit-sphere chord) wide, at raw height <paramref name="level"/> (the plateau's top, the
        /// fill's level).
        /// </summary>
        private static TerrainField Field(SurfaceSpec s, int number, double x, double y, double z, double capChord, double level)
        {
            FeatureRecord r = FeatureWriter.ForTest(number).Direction(x, y, z).Param(capChord).Param(level).ToRecord();
            var f = new TerrainField(PipelineSpecs.WithVersion(s, FeatureSet.FirstVersion, new FeatureSet(TermStubs.Character, new List<FeatureRecord> { r })), Local);
            Assert.Empty(f.CompositionProblems);
            return f;
        }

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

        /// <summary>The landform's centre and rings at 0.3, 0.6 and 0.9 of <paramref name="radius"/> (radians), eight points each.</summary>
        private static List<(double X, double Y, double Z)> Inside(in LandformInfo i, double radius)
        {
            var dirs = new List<(double, double, double)> { (i.X, i.Y, i.Z) };
            foreach (double share in new[] { 0.3, 0.6, 0.9 })
                for (int k = 0; k < 8; k++) dirs.Add(Around(i, share * radius, k * Math.PI / 4));
            return dirs;
        }

        private static IEnumerable<(int Body, LandformInfo Info)> Placed(LandformKinds kind)
        {
            for (int b = 0; b < Golden.Count; b++)
            {
                if (Golden[b].Landforms.Kinds == 0) continue;
                foreach (LandformInfo i in new TerrainField(Golden[b]).PlacedLandforms)
                    if (i.Kind == kind) yield return (b, i);
            }
        }

        /// <summary>True when one of the field's listed lava lakes is centred on <paramref name="i"/>.</summary>
        private static bool Listed(TerrainField f, in LandformInfo i)
        {
            foreach (LavaLake l in f.LavaLakes)
                if (l.X * i.X + l.Y * i.Y + l.Z * i.Z > 1 - 1e-12) return true;
            return false;
        }

        /// <summary>
        /// The buried caldera holds no lava and leaves no trace: no lava depth, no LavaLake biome, no listed lake, and every
        /// output (height, colour, band, biome, glow, ground material) as with today's lava lakes replaced.
        /// </summary>
        private static string? Buried(TerrainField f, TerrainField without, in LandformInfo i, double rc)
        {
            if (Listed(f, i)) return "still listed among the lava lakes";
            foreach (var (x, y, z) in Inside(i, rc))
            {
                double depth = f.LavaDepthAt(x, y, z);
                if (depth != 0) return "lava " + depth.ToString("R") + " m deep";
                if (f.CategoryAt(x, y, z) == BiomeCategory.LavaLake) return "biome LavaLake";
                string? d = GoldenSurfaces.Difference(f, without, x, y, z);
                if (d != null) return "differs from the field without lava lakes: " + d;
            }
            return null;
        }

        [Fact]
        public void PlateauOverEveryLake_BuriesItsLava_AndNoLavaStandsAboveTheGroundAround()
        {
            // The review's plateau: flat across 2.7 caldera radii, at today's lake surface + 1 km + its depth, or at today's
            // raw maximum. Where the ground across the caldera (its centre, rings at 0.3-1 radii and 1.5 radii) is flat without
            // the lakes, the caldera is buried and must hold no lava, leaving no trace; elsewhere (a crater dug into the table
            // afterwards, a summit above it) the lava must not stand above every point of the ring at 1.5 radii, the review's
            // measure (independent of the sixteen rim points the levels are held under).
            int cases = 0, buried = 0, lava = 0;
            var fail = new List<string>();
            var lakes = new List<(int, LandformInfo)>(Placed(LandformKinds.LavaLakes));
            Parallel.ForEach(lakes, c =>
            {
                var (b, i) = c;
                SurfaceSpec s = Golden[b];
                var v4 = new TerrainField(s);
                double rc = i.ScaleM / s.RadiusM, cap = 2 * Math.Sin(2 * rc); // a cap four caldera radii wide (chord)
                foreach (bool atMax in new[] { false, true })
                {
                    double top = atMax ? v4.RawMaxM : v4.RawHeightM(i.X, i.Y, i.Z) + 1000 + v4.LavaDepthAt(i.X, i.Y, i.Z);
                    TerrainField f = Field(s, Plateau, i.X, i.Y, i.Z, cap, top), without = Field(s, PlateauNoLakes, i.X, i.Y, i.Z, cap, top);
                    double low = double.PositiveInfinity, high = double.NegativeInfinity;
                    for (int k = 0; k < 16; k++)
                    {
                        var (x, y, z) = Around(i, 1.5 * rc, k * Math.PI / 8);
                        double h = f.RawHeightM(x, y, z);
                        low = Math.Min(low, h);
                        high = Math.Max(high, h);
                    }
                    bool flat = true;
                    var across = Inside(i, rc);
                    for (int k = 0; k < 8; k++) across.Add(Around(i, rc, k * Math.PI / 4));
                    for (int k = 0; k < 16; k++) across.Add(Around(i, 1.5 * rc, k * Math.PI / 8));
                    foreach (var (x, y, z) in across)
                        if (Math.Abs(without.RawHeightM(x, y, z) - top) > 1e-9 * Math.Max(1, Math.Abs(top))) flat = false;
                    string label = "golden body " + b + " (" + s.Kind + "/" + s.Style + "), " + (atMax ? "top at the raw maximum" : "top 1 km over the lake");
                    string? why = flat ? Buried(f, without, i, rc) : null;
                    double depth = f.LavaDepthAt(i.X, i.Y, i.Z), surface = f.RawHeightM(i.X, i.Y, i.Z);
                    if (why == null && depth > 0 && surface > high + 1e-9 * Math.Max(1, Math.Abs(high)))
                        why = "lava surface " + surface.ToString("F1") + " above the whole ring at 1.5 radii (" + low.ToString("F1") + ".." + high.ToString("F1") + ")";
                    lock (fail)
                    {
                        cases++;
                        if (flat) buried++;
                        if (depth > 0) lava++;
                        if (why != null) fail.Add(label + ": " + why);
                    }
                }
            });
            _out.WriteLine(lakes.Count + " lakes, " + cases + " plateaus: " + buried + " buried their caldera flat (no lava, no trace), " + lava +
                           " lakes left with lava (in a crater dug into the table, or a summit above it), none above the ground all around");
            Assert.True(fail.Count == 0, fail.Count + " failures, first: " + (fail.Count > 0 ? fail[0] : ""));
            Assert.True(lakes.Count > 40 && buried > cases / 2, buried + " of " + cases);
        }

        /// <summary>The lowest and highest raw height on <paramref name="n"/> points <paramref name="angle"/> radians from the landform.</summary>
        private static (double Low, double High) Ring(TerrainField f, in LandformInfo i, double angle, int n)
        {
            double low = double.PositiveInfinity, high = double.NegativeInfinity;
            for (int k = 0; k < n; k++)
            {
                var (x, y, z) = Around(i, angle, k * 2 * Math.PI / n);
                double h = f.RawHeightM(x, y, z);
                low = Math.Min(low, h);
                high = Math.Max(high, h);
            }
            return (low, high);
        }

        [Fact]
        public void TroughAcrossEveryLake_NoLavaStandsAboveTheGroundAround()
        {
            // The review's trough (a graben, a chasma: a stage-2 min term flat at its floor across 2.7 caldera radii, rising above
            // every height at its edge), at 0.5, 0.75 and 0.999 of the way from today's lake floor to its rim's lowest point. It
            // cuts the rim flat where the rim stood above its floor: the lava must not stand above every point of the rings at 1
            // and 1.5 caldera radii (review: 33 of 51 trough cases across a notch lake did, by up to 425 m), nor higher above the
            // lowest point of its rim than today's lake did, both read on the independent dense ring (review round 3: never at
            // the sixteen directions the field reads). Today's lakes that already stand above both rings are left out (none of
            // the golden ones do).
            int cases = 0, notch = 0, drained = 0, frozen = 0;
            double highest = double.NegativeInfinity;
            var fail = new List<string>();
            var lakes = new List<(int, LandformInfo)>(Placed(LandformKinds.LavaLakes));
            Parallel.ForEach(lakes, c =>
            {
                var (b, i) = c;
                SurfaceSpec s = Golden[b];
                var v4 = new TerrainField(s);
                double rc = i.ScaleM / s.RadiusM, cap = 2 * Math.Sin(2 * rc);
                double surface4 = v4.RawHeightM(i.X, i.Y, i.Z), floor4 = surface4 - v4.LavaDepthAt(i.X, i.Y, i.Z);
                var (rimLow4, rimHigh4) = DenseRing.Read(v4, i, rc);
                double above4 = surface4 - Math.Max(rimHigh4, Ring(v4, i, 1.5 * rc, 16).High);
                if (above4 > 0)
                {
                    lock (fail) frozen++;
                    return;
                }
                foreach (double frac in new[] { 0.5, 0.75, 0.999 })
                {
                    double floor = floor4 + frac * (rimLow4 - floor4);
                    if (!(floor > floor4 + 1)) continue;
                    TerrainField f = Field(s, Trough, i.X, i.Y, i.Z, cap, floor);
                    double depth = f.LavaDepthAt(i.X, i.Y, i.Z), surface = f.RawHeightM(i.X, i.Y, i.Z);
                    var (low1, high1) = DenseRing.Read(f, i, rc);
                    double high = Math.Max(high1, Ring(f, i, 1.5 * rc, 16).High);
                    string label = "golden body " + b + " (" + s.Kind + "/" + s.Style + "), trough at " + frac + " of the depth";
                    string? why = null;
                    if (depth > 0 && surface > high + 1e-9 * Math.Max(1, Math.Abs(high)))
                        why = "lava " + depth.ToString("F1") + " m deep, surface " + surface.ToString("F1") + " above every point of both rings (up to " +
                              high.ToString("F1") + ")";
                    double over = depth > 0 ? surface - low1 - Math.Max(0, surface4 - rimLow4) : double.NegativeInfinity;
                    if (why == null && over > DenseRing.ToleranceM)
                        why = "lava " + over.ToString("F2") + " m higher over its rim's lowest point than today's";
                    lock (fail)
                    {
                        cases++;
                        if (surface4 > rimLow4 + 1) notch++;
                        if (depth <= 0) drained++;
                        if (depth > 0) highest = Math.Max(highest, surface - high);
                        if (why != null) fail.Add(label + ": " + why);
                    }
                }
            });
            _out.WriteLine(lakes.Count + " lakes (" + frozen + " above both rings today, left out), " + cases + " troughs (" + notch +
                           " across a lake above a notch in today's rim), " + drained + " drained; lava highest against both rings " +
                           highest.ToString("F1") + " m");
            Assert.True(fail.Count == 0, fail.Count + " failures, first: " + (fail.Count > 0 ? fail[0] : ""));
            Assert.True(lakes.Count > 40 && cases > 100 && notch > 30, cases + " troughs, " + notch + " across a notch lake");
        }

        [Fact]
        public void BreachOfEveryLakeRim_OffItsAxis_HoldsTheLavaToTheBreach()
        {
            // Review round 3: a narrow pit on the rim between two of the sixteen fixed rim points left lava standing up to 4.7
            // km above the gap (52 of 61 golden lakes). Around every golden lake, breaches that are not centred on the lake and
            // fall between the field's fixed rim points: pits (0.12 caldera radii, flat 50 m below today's floor or half way
            // down the lava) at turns between the fixed points and at an arbitrary turn, a pit just outside the ring, a crater
            // (a bowl with a raised rim) on the ring, grabens crossing the rim off the centre (declared by probes along the
            // axis, or by their width alone), and crater populations across the rim (one term, no cap). On the independent
            // dense ring (DenseRing), the lava must stand no higher above the rim's lowest point than today's lake did (1 m),
            // and never above every point of the rings at 1 and 1.5 radii. Review round 4: single narrow bowls (0.005-0.05
            // caldera radii) of a population term with no probes, centred on the rim at turns between any fixed readings (gaps
            // of 1.5 to 500.5 768ths of a turn), as deep as a fresh crater (0.2 of its diameter) or half way down the lava,
            // left lava up to 461 m above the breach when the field read the rim at fixed turns. The levels follow declared
            // bounds now (TerrainComposed.FollowLevels): every one of these breaches reaches the rim's ring, so every lake must
            // be lowered or drained.
            int cases = 0, held = 0, drained = 0, reads = 0, fields = 0, mostReads = 0, narrow = 0;
            double worst = double.NegativeInfinity;
            var fail = new List<string>();
            var lakes = new List<(int, LandformInfo)>(Placed(LandformKinds.LavaLakes));
            Parallel.ForEach(lakes, c =>
            {
                var (b, i) = c;
                SurfaceSpec s = Golden[b];
                var v4 = new TerrainField(s);
                double rc = i.ScaleM / s.RadiusM, chord = 2 * Math.Sin(0.06 * rc);
                double surface4 = v4.RawHeightM(i.X, i.Y, i.Z), depth4 = v4.LavaDepthAt(i.X, i.Y, i.Z), floor4 = surface4 - depth4;
                var (rimLow4, rimHigh4) = DenseRing.Read(v4, i, rc);
                var probes = new List<(string Name, FeatureRecord Record)>();
                foreach (var (turn, floor) in new[] { (Math.PI / 16, floor4 - 50), (3 * Math.PI / 16, floor4 - 50), (2.399963229728653, floor4 - 50), (Math.PI / 16, surface4 - 0.5 * depth4) })
                {
                    var (x, y, z) = Around(i, rc, turn);
                    probes.Add(("pit at turn " + turn.ToString("F3") + " floor " + floor.ToString("F0"), CensusProbes.Record(CensusProbes.RimPit, x, y, z, chord, floor)));
                }
                {
                    var (x, y, z) = Around(i, 1.1 * rc, 5 * Math.PI / 16 + 0.1);
                    probes.Add(("pit outside the rim", CensusProbes.Record(CensusProbes.RimPit, x, y, z, 2 * Math.Sin(0.075 * rc), floor4 - 50)));
                }
                {
                    var (x, y, z) = Around(i, rc, 7 * Math.PI / 16);
                    probes.Add(("crater on the rim", CensusProbes.Record(CensusProbes.RimCrater, x, y, z, 2 * Math.Sin(0.075 * rc), rimHigh4 - floor4 + 50)));
                }
                probes.Add(("graben (probes)", CensusProbes.Graben(i, CensusProbes.GrabenProbed, 0.55 * rc, 1.0, 2.5 * rc, 0.04 * rc, floor4 - 50)));
                probes.Add(("graben (width)", CensusProbes.Graben(i, CensusProbes.GrabenWide, 0.7 * rc, 4.0, 2.5 * rc, 0.03 * rc, floor4 - 50)));
                var craters = new List<(double X, double Y, double Z, double R, double D)>();
                for (int k = 0; k < 10; k++)
                {
                    double turn = 0.2 + k * 2.399963229728653, r = (0.03 + 0.005 * k) * rc;
                    var (x, y, z) = Around(i, (0.95 + 0.01 * k) * rc, turn);
                    double d = v4.RawHeightM(x, y, z) - (surface4 - 0.5 * depth4);
                    if (d > 1) craters.Add((x, y, z, 2 * Math.Sin(0.65 * r), d));
                }
                if (craters.Count > 0)
                {
                    probes.Add(("crater population (probes)", CensusProbes.Population(CensusProbes.PopulationProbed, craters)));
                    probes.Add(("crater population (no probes)", CensusProbes.Population(CensusProbes.PopulationWide, craters)));
                }
                int g = 0;
                foreach (double gap in new[] { 1.5, 10.5, 25.5, 100.5, 301.5, 500.5 })
                    foreach (double share in new[] { 0.005, 0.01, 0.02, 0.05 })
                    {
                        // Review round 4's narrow bowl, centred on the rim between any fixed turns.
                        double turn = 2 * Math.PI * gap / 768, r = share * rc;
                        var (x, y, z) = Around(i, rc, turn);
                        bool realistic = (g++ & 1) == 0;
                        double d = realistic ? 0.2 * 2 * r * s.RadiusM : v4.RawHeightM(x, y, z) - (surface4 - 0.5 * depth4);
                        if (d <= 1) continue;
                        var one = new List<(double X, double Y, double Z, double R, double D)> { (x, y, z, 2 * Math.Sin(0.5 * 1.3 * r), d) };
                        probes.Add(("narrow bowl " + share.ToString("F3") + " Rc at gap " + gap.ToString("F1") + "/768, " + d.ToString("F0") + " m deep",
                                    CensusProbes.Population(CensusProbes.PopulationWide, one)));
                    }
                foreach (var (name, record) in probes)
                {
                    TerrainField f = CensusProbes.Field(s, record);
                    Assert.Empty(f.CompositionProblems);
                    double depth = f.LavaDepthAt(i.X, i.Y, i.Z), surface = f.RawHeightM(i.X, i.Y, i.Z);
                    var (low, high1) = DenseRing.Read(f, i, rc);
                    double high = Math.Max(high1, DenseRing.Read(f, i, 1.5 * rc).High);
                    double over = depth > 0 ? surface - low - Math.Max(0, surface4 - rimLow4) : double.NegativeInfinity;
                    string label = "golden body " + b + " (" + s.Kind + "/" + s.Style + "), " + name;
                    string? why = null;
                    if (over > DenseRing.ToleranceM)
                        why = "lava " + over.ToString("F2") + " m higher over its rim's lowest point (" + low.ToString("F1") + ") than today's";
                    else if (depth > 0 && surface > high + 1e-9 * Math.Max(1, Math.Abs(high)))
                        why = "lava surface " + surface.ToString("F1") + " above every point of both rings";
                    if (why == null && depth > 0 && !(surface < surface4))
                        why = "a breach across the rim left the lava at " + surface.ToString("F1") + " (today's " + surface4.ToString("F1") + ")";
                    lock (fail)
                    {
                        fields++;
                        reads += f.LevelReads;
                        mostReads = Math.Max(mostReads, f.LevelReads);
                        cases++;
                        if (name.StartsWith("narrow", StringComparison.Ordinal)) narrow++;
                        if (depth <= 0) drained++;
                        else held++;
                        if (depth > 0) worst = Math.Max(worst, over);
                        if (why != null) fail.Add(label + ": " + why);
                    }
                }
            });
            _out.WriteLine(lakes.Count + " lakes, " + cases + " breaches (" + narrow + " narrow bowls): " + held + " lowered the lava, " + drained +
                           " drained it; worst " + worst.ToString("F3") + " m over the rim's lowest point beyond today's; the levels read the ground " +
                           (fields > 0 ? (reads / (double)fields).ToString("F0") : "0") + " times per field on average, at most " + mostReads);
            Assert.True(fail.Count == 0, fail.Count + " failures, first: " + (fail.Count > 0 ? fail[0] : ""));
            Assert.True(lakes.Count > 40 && cases > 1500 && narrow > 1000, cases + " breaches, " + narrow + " narrow bowls");
        }

        [Fact]
        public void FillOverEveryLake_LeavesNoTrace()
        {
            // The review's fill: to today's lake surface + 2 km, weight 1 across 4.2 caldera radii.
            var lakes = new List<(int, LandformInfo)>(Placed(LandformKinds.LavaLakes));
            var fail = new List<string>();
            Parallel.ForEach(lakes, c =>
            {
                var (b, i) = c;
                SurfaceSpec s = Golden[b];
                var v4 = new TerrainField(s);
                double rc = i.ScaleM / s.RadiusM, cap = 2 * Math.Sin(3 * rc), level = v4.RawHeightM(i.X, i.Y, i.Z) + 2000;
                TerrainField f = Field(s, Fill, i.X, i.Y, i.Z, cap, level);
                string? why = Buried(f, Field(s, FillNoLakes, i.X, i.Y, i.Z, cap, level), i, rc);
                double glow = f.Sample(i.X, i.Y, i.Z).Glow, without = Field(s, FillNoLakes, i.X, i.Y, i.Z, cap, level).Sample(i.X, i.Y, i.Z).Glow;
                if (why == null && glow != without) why = "glow " + glow + " against " + without;
                if (why != null) lock (fail) fail.Add("golden body " + b + " (" + s.Kind + "/" + s.Style + "): " + why);
            });
            _out.WriteLine(lakes.Count + " lava lakes under a fill: " + (lakes.Count - fail.Count) + " gone without a trace");
            Assert.True(fail.Count == 0, fail.Count + " failures, first: " + (fail.Count > 0 ? fail[0] : ""));
            Assert.True(lakes.Count > 40);
        }

        [Fact]
        public void FillUnderEveryRayedCrater_TheCraterLiesOnTop()
        {
            // Rayed craters are the youngest surface (research 30 §5.6): one under a fill lands on it, its pre-impact level the
            // fill's, its floor cut into it; never buried flat while reading Rays.
            var craters = new List<(int, LandformInfo)>(Placed(LandformKinds.RayedCraters));
            int cut = 0, rays = 0;
            var fail = new List<string>();
            Parallel.ForEach(craters, c =>
            {
                var (b, i) = c;
                SurfaceSpec s = Golden[b];
                var v4 = new TerrainField(s);
                double rc = i.ScaleM / s.RadiusM, cap = 2 * Math.Sin(3 * rc), level = v4.RawHeightM(i.X, i.Y, i.Z) + 2000, depth = i.SizeM;
                TerrainField f = Field(s, Fill, i.X, i.Y, i.Z, cap, level);
                TerrainField flat = Field(s, FillNoRays, i.X, i.Y, i.Z, cap, level);
                double h = f.RawHeightM(i.X, i.Y, i.Z), plain = flat.RawHeightM(i.X, i.Y, i.Z);
                BiomeCategory cat = f.CategoryAt(i.X, i.Y, i.Z);
                double rim = 0;
                for (int k = 0; k < 16; k++)
                {
                    var (x, y, z) = Around(i, 0.95 * rc, k * Math.PI / 8);
                    rim += f.RawHeightM(x, y, z) / 16;
                }
                string? why = null;
                if (!(h < plain - 0.5 * depth)) why = "floor " + h.ToString("F1") + " not cut into the fill at " + plain.ToString("F1") + " (crater " + depth.ToString("F0") + " m deep)";
                else if (!(h < rim)) why = "floor " + h.ToString("F1") + " above its rim " + rim.ToString("F1");
                if (cat == BiomeCategory.Rays && Math.Abs(h - plain) < 1) why = "reads Rays buried flat under the fill";
                lock (fail)
                {
                    if (why == null) cut++;
                    if (cat == BiomeCategory.Rays) rays++;
                    if (why != null) fail.Add("golden body " + b + " (" + s.Kind + "/" + s.Style + "): " + why);
                }
            });
            _out.WriteLine(craters.Count + " rayed craters under a fill: " + cut + " cut into it, " + rays + " read Rays at their centre");
            Assert.True(fail.Count == 0, fail.Count + " failures, first: " + (fail.Count > 0 ? fail[0] : ""));
            Assert.True(craters.Count > 400 && rays > craters.Count * 9 / 10, rays + " of " + craters.Count);
        }

        [Fact]
        public void FillUnderEveryDuneSea_DunesStandOnIt_WithoutDiggingItsCraters()
        {
            // The sand buries the small craters before the fills, and the dunes stand on whatever is on top: over a fill the
            // field is the flat fill plus the dunes, never below it (dunes added after a fill whole would dig the craters it
            // buried back out, as 70 % of their relief).
            var ergs = new List<(int, LandformInfo)>(Placed(LandformKinds.DuneSeas));
            int withDunes = 0, points = 0;
            var fail = new List<string>();
            Parallel.ForEach(ergs, c =>
            {
                var (b, i) = c;
                SurfaceSpec s = Golden[b];
                var v4 = new TerrainField(s);
                double reach = i.RadiusM / s.RadiusM, cap = 2 * Math.Sin(0.75 * reach), level = v4.RawHeightM(i.X, i.Y, i.Z);
                TerrainField f = Field(s, Fill, i.X, i.Y, i.Z, cap, level);
                TerrainField bare = Field(s, FillNoDunes, i.X, i.Y, i.Z, cap, level);
                int above = 0, n = 0;
                string? why = null;
                for (int k = 0; k < 400; k++)
                {
                    var (x, y, z) = Around(i, 0.95 * reach * Math.Sqrt((k + 0.5) / 400), k * 2.399963229728653);
                    double h = f.RawHeightM(x, y, z), under = bare.RawHeightM(x, y, z);
                    n++;
                    if (h < under - 1e-9 * Math.Max(1, Math.Abs(under)))
                    {
                        why ??= "dunes " + (h - under).ToString("F2") + " m below the fill at point " + k;
                    }
                    else if (h > under + 0.01) above++;
                }
                lock (fail)
                {
                    points += n;
                    if (above > 0) withDunes++;
                    if (why != null) fail.Add("golden body " + b + " (" + s.Kind + "/" + s.Style + "): " + why);
                }
            });
            _out.WriteLine(ergs.Count + " dune seas under a fill, " + points + " points: dunes standing on the fill in " + withDunes);
            Assert.True(fail.Count == 0, fail.Count + " failures, first: " + (fail.Count > 0 ? fail[0] : ""));
            Assert.True(ergs.Count > 20 && withDunes > ergs.Count * 3 / 4, withDunes + " of " + ergs.Count);
        }

        [Fact]
        public void FillPaintedBlack_TheRaysAndDunesArePaintedOnIt()
        {
            // The colours follow the heights: a stage-4 fill painting its ground black lies under today's younger landforms, so
            // a rayed crater's fresh ejecta and a dune sea's sand show on it. The same fill with the landform replaced shows the
            // black (so the check tells the two orders apart); were the younger colours painted first, both would be black.
            var fail = new List<string>();
            int craters = 0, craterBlack = 0, craterShown = 0, ergs = 0, ergPoints = 0, ergShown = 0;
            var rays = new List<(int, LandformInfo)>(Placed(LandformKinds.RayedCraters));
            Parallel.ForEach(rays, c =>
            {
                var (b, i) = c;
                SurfaceSpec s = Golden[b];
                var v4 = new TerrainField(s);
                double rc = i.ScaleM / s.RadiusM, cap = 2 * Math.Sin(3 * rc), level = v4.RawHeightM(i.X, i.Y, i.Z) + 2000;
                SurfaceSample on = Field(s, Painted, i.X, i.Y, i.Z, cap, level).Sample(i.X, i.Y, i.Z);
                SurfaceSample off = Field(s, PaintedNoRays, i.X, i.Y, i.Z, cap, level).Sample(i.X, i.Y, i.Z);
                bool black = Brightness(off) == 0, shown = Brightness(on) > 0.02;
                lock (fail)
                {
                    craters++;
                    if (black) craterBlack++;
                    if (black && shown) craterShown++;
                    if (black && !shown && v4.CategoryAt(i.X, i.Y, i.Z) == BiomeCategory.Rays)
                        fail.Add("golden body " + b + " (" + s.Kind + "/" + s.Style + "): a rayed crater hidden under the paint");
                }
            });
            var seas = new List<(int, LandformInfo)>(Placed(LandformKinds.DuneSeas));
            Parallel.ForEach(seas, c =>
            {
                var (b, i) = c;
                SurfaceSpec s = Golden[b];
                var v4 = new TerrainField(s);
                double reach = i.RadiusM / s.RadiusM, cap = 2 * Math.Sin(0.75 * reach), level = v4.RawHeightM(i.X, i.Y, i.Z);
                TerrainField on = Field(s, Painted, i.X, i.Y, i.Z, cap, level), off = Field(s, PaintedNoDunes, i.X, i.Y, i.Z, cap, level);
                int black = 0, shown = 0;
                for (int k = 0; k < 100; k++)
                {
                    var (x, y, z) = Around(i, 0.5 * reach * Math.Sqrt((k + 0.5) / 100), k * 2.399963229728653);
                    if (Brightness(off.Sample(x, y, z)) != 0) continue;
                    black++;
                    if (Brightness(on.Sample(x, y, z)) > 0.02) shown++;
                }
                lock (fail)
                {
                    ergs++;
                    ergPoints += black;
                    ergShown += shown;
                }
            });
            _out.WriteLine(craters + " rayed craters under a fill painted black: black without them at " + craterBlack + " centres, their fresh ejecta on the black at " +
                           craterShown + "; " + ergs + " dune seas: black without them at " + ergPoints + " points, sand on the black at " + ergShown);
            Assert.True(fail.Count == 0, fail.Count + " failures, first: " + (fail.Count > 0 ? fail[0] : ""));
            Assert.True(craterBlack > craters * 3 / 4 && craterShown > craterBlack * 9 / 10, craterShown + " of " + craterBlack + " of " + craters);
            Assert.True(ergPoints > ergs * 50 && ergShown > ergPoints * 9 / 10, ergShown + " of " + ergPoints);
        }

        private static double Brightness(in SurfaceSample s) => s.R + s.G + s.B;

        // The test's features (SF 986-995: never eligible; tests put their records on specs): one term centred on the
        // record's direction (values 0-2), its cap chord (value 3), its level (value 4).

        private abstract class LocalFeature : FeatureDef
        {
            public override Eligibility Needs(PlanetState s) => Eligibility.No;

            public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w) { }
        }

        private abstract class CapTerm : HeightTerm
        {
            protected readonly double X, Y, Z, R;

            protected CapTerm(FeatureRecord r, Stage stage, HeightBounds bounds) : base(stage, bounds)
            {
                X = r[0];
                Y = r[1];
                Z = r[2];
                R = r[3];
                SetCap(X, Y, Z, 1 - 0.5 * R * R);
            }

            /// <summary>Distance from the centre as a share of the cap (chords).</summary>
            protected double S(in FieldContext c)
            {
                double d = 2 - 2 * (c.X * X + c.Y * Y + c.Z * Z);
                return Math.Sqrt(d > 0 ? d : 0) / R;
            }

            /// <summary>What the declared bounds imply (the pipeline culls by the cap).</summary>
            public override HeightChange Change(in TermRegion region, double low, double high) => ChangeFromBounds(low, high);
        }

        /// <summary>A table flat at its top within two thirds of the cap, below every height at its edge (as SF-963), combined by max.</summary>
        private sealed class Table : CapTerm
        {
            private readonly double _top, _drop;

            public Table(FeatureRecord r, double drop) : base(r, Stage.Constructs, HeightBounds.Max(r[4] - drop, r[4]))
            {
                _top = r[4];
                _drop = drop;
            }

            public override double Apply(ref FieldContext c, double h)
            {
                double v = _top - _drop * (1 - TermStubs.Smooth(3 * (1 - S(c))));
                return v > h ? v : h;
            }
        }

        /// <summary>A trough flat at its floor within two thirds of the cap, above every height at its edge, combined by min (a graben).</summary>
        private sealed class Channel : CapTerm
        {
            private readonly double _floor, _rise;

            public Channel(FeatureRecord r, double rise) : base(r, Stage.Constructs, HeightBounds.Min(r[4], r[4] + rise))
            {
                _floor = r[4];
                _rise = rise;
            }

            public override double Apply(ref FieldContext c, double h)
            {
                double v = _floor + _rise * (1 - TermStubs.Smooth(3 * (1 - S(c))));
                return v < h ? v : h;
            }
        }

        /// <summary>A fill to its level, weight 1 within 0.7 of the cap (as SF-962).</summary>
        private sealed class Flood : CapTerm
        {
            private readonly double _level;

            public Flood(FeatureRecord r) : base(r, Stage.Fills, HeightBounds.Fill(r[4], r[4])) => _level = r[4];

            public override double Apply(ref FieldContext c, double h)
            {
                double s = S(c), w = TermStubs.Smooth(2 * (1 - s * s));
                return w <= 0 ? h : h + w * (_level - h);
            }
        }

        /// <summary>Paints the cap black (a stage-4 colour, as a fill's own ground).</summary>
        private sealed class Black : ColourTerm
        {
            public Black(FeatureRecord r) : base(Stage.Fills) => SetCap(r[0], r[1], r[2], 1 - 0.5 * r[3] * r[3]);

            public override SurfaceColor Apply(ref FieldContext c, SurfaceColor col) => new SurfaceColor(0, 0, 0);
        }

        [Feature(986, "Test plateau", Stage = Stage.Constructs)]
        private sealed class Plateau986 : LocalFeature
        {
            public override void Compose(FeatureRecord record, ComposeContext context) => context.Add(new Table(record, record[4] - context.LegacyRawMinM + 1));
        }

        [Feature(987, "Test plateau without lava lakes", Stage = Stage.Constructs, Replaces = Legacy.LavaLakes)]
        private sealed class PlateauNoLakes987 : LocalFeature
        {
            public override void Compose(FeatureRecord record, ComposeContext context) => context.Add(new Table(record, record[4] - context.LegacyRawMinM + 1));
        }

        [Feature(988, "Test fill", Stage = Stage.Fills)]
        private sealed class Fill988 : LocalFeature
        {
            public override void Compose(FeatureRecord record, ComposeContext context) => context.Add(new Flood(record));
        }

        [Feature(989, "Test fill without lava lakes", Stage = Stage.Fills, Replaces = Legacy.LavaLakes)]
        private sealed class FillNoLakes989 : LocalFeature
        {
            public override void Compose(FeatureRecord record, ComposeContext context) => context.Add(new Flood(record));
        }

        [Feature(990, "Test fill without rayed craters", Stage = Stage.Fills, Replaces = Legacy.RayedCraters)]
        private sealed class FillNoRays990 : LocalFeature
        {
            public override void Compose(FeatureRecord record, ComposeContext context) => context.Add(new Flood(record));
        }

        [Feature(991, "Test fill without dune seas", Stage = Stage.Fills, Replaces = Legacy.DuneSeas)]
        private sealed class FillNoDunes991 : LocalFeature
        {
            public override void Compose(FeatureRecord record, ComposeContext context) => context.Add(new Flood(record));
        }

        [Feature(992, "Test fill painted black", Stage = Stage.Fills)]
        private sealed class Painted992 : LocalFeature
        {
            public override void Compose(FeatureRecord record, ComposeContext context)
            {
                context.Add(new Flood(record));
                context.Add(new Black(record));
            }
        }

        [Feature(993, "Test fill painted black without rayed craters", Stage = Stage.Fills, Replaces = Legacy.RayedCraters)]
        private sealed class PaintedNoRays993 : LocalFeature
        {
            public override void Compose(FeatureRecord record, ComposeContext context)
            {
                context.Add(new Flood(record));
                context.Add(new Black(record));
            }
        }

        [Feature(995, "Test trough", Stage = Stage.Constructs)]
        private sealed class Trough995 : LocalFeature
        {
            public override void Compose(FeatureRecord record, ComposeContext context) => context.Add(new Channel(record, context.LegacyRawMaxM - record[4] + 1));
        }

        [Feature(994, "Test fill painted black without dune seas", Stage = Stage.Fills, Replaces = Legacy.DuneSeas)]
        private sealed class PaintedNoDunes994 : LocalFeature
        {
            public override void Compose(FeatureRecord record, ComposeContext context)
            {
                context.Add(new Flood(record));
                context.Add(new Black(record));
            }
        }
    }
}
