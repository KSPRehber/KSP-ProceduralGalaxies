using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Surface.Composition;
using ProceduralGalaxies.Core.Surface.Features;
using ProceduralGalaxies.Core.Surface.State;
using ProceduralGalaxies.Core.Surface.Variety;
using ProceduralGalaxies.Core.Systems;
using ProceduralGalaxies.GoldenCheck.Stubs;
using ProceduralGalaxies.GoldenCheck.Terms;

namespace ProceduralGalaxies.Core.Tests.Surface.Composition
{
    /// <summary>
    /// The composition census (surface features W6, the sweep): every rule of research 30 (F1-F30, Table A, §5.2, and the
    /// §5.3-5.6 rules the composed field carries) that the composition pipeline's state can express, checked on every solid
    /// body of a sample of the variety audit (<see cref="VarietySampler"/>), on the compositions that can break it:
    /// <list type="bullet">
    /// <item>every term stub alone (SF 960-967), all together, the stubs that take the lean height path together (each lean
    /// composition also against the general path), and the body's selection with W5's stubs (their legacy
    /// replacements);</item>
    /// <item>around each of today's lava lakes: a flat trough across the caldera (floors at 0.5, 0.75 and 0.999 of the way
    /// from its floor to its lowest rim point), a plateau over it (1 km over the lake, at the raw maximum), a fill over it
    /// and a fill to half its depth, relaxation (× 0.5, 0.2, 0.05), a tilt, a bump under the floor (to half and to three
    /// times the depth), a moat around the rim (half and one and a half times the depth), and on ocean bodies shifts that
    /// put the lake, then its rim's lowest point, under the sea (few generated ocean bodies hold lakes, so every lake body
    /// is also checked as an ocean body: its spec with a sea, which moves nothing the lakes stand on);</item>
    /// <item>breaches of each lake's rim off its centre (review round 3): narrow pits on the ring between the sixteen fixed rim
    /// points and at arbitrary turns (50 m below the lake floor, and half way down the lava), a pit just outside the ring, a
    /// crater on it, grabens crossing it off the centre (declared by probes along the axis, or by their width alone), tilts
    /// down and up toward today's lowest rim point (wherever it is), and crater populations across the rim (one term, no
    /// cap, declared by probes or by width); on ocean bodies and twins a pit and a graben breaching the rim below the
    /// sea;</item>
    /// <item>a fill over each rayed crater, a fill under each dune sea, a fill and a plateau over each hot caldera, each with a
    /// twin that replaces the landform (or the volcanoes), so a buried one can be told from one that leaves no trace.</item>
    /// </list>
    /// The lake rules are read on independent dense rings (1,440 points at one and one and a half caldera radii), never at the
    /// directions the field itself reads its rims at.
    /// A rule counts the cases it applies to, the breaks, and the cases where version 4 itself breaks it the same way
    /// (<c>today</c>: frozen output, reported, never a break). Bodies and systems are added in sample order, so the report is
    /// the same on every run and thread count. Measurement only.
    /// </summary>
    internal sealed class CompositionCensus
    {
        /// <summary>A rule of the sweep: its id, where research 30 states it, and what is checked.</summary>
        internal sealed class Rule
        {
            public Rule(string id, string source, string text)
            {
                Id = id;
                Source = source;
                Text = text;
            }

            public string Id { get; }
            public string Source { get; }
            public string Text { get; }
        }

        public const int Identity = 0, Pure = 1, Bounds = 2, Problems = 3, LavaBasin = 4, LavaSpill = 5, LavaTrace = 6, CalderaGlow = 7, LavaSea = 8,
            DunesSea = 9, RaysOnTop = 10, DunesOnTop = 11, CraterFloor = 12, LavaBreachSea = 13, Clamp = 14, NoNewGlow = 15, LavaPonds = 16, Lean = 17;

        public static readonly IReadOnlyList<Rule> Rules = Array.AsReadOnly(new[]
        {
            new Rule("W6.identity", "plan W6 row; §3.1", "identity terms at every hook (SF-960) and one term that changes nothing (SF-967, the lean path) evaluate exactly as version 4 (every output, bounds, probes, biomes)"),
            new Rule("F30.pure", "F30", "composed fields are pure functions of direction: the same raw height in any evaluation order, and every sample output the same bits with the thread's context or a fresh one (on a field whose features only move heights, today's evaluation over the composed heights against the composed evaluation)"),
            new Rule("S5.4.bounds", "§5.4 (clamps), plan contract", "every composed raw height lies inside RawMinM-RawMaxM (sampled directions, every probe, the landforms' rings)"),
            new Rule("W6.problems", "plan W6 row", "every composition composes without problems"),
            new Rule("F1.lava-basin", "F1, §5.2 rule 4 (painted liquids), §5.3 lakes", "a lava lake's surface never stands above every point of the rings at 1 and 1.5 caldera radii (1,440 points each)"),
            new Rule("F1.lava-spill", "F1, §5.2 rule 4, §5.3 lakes", "a lava lake stands no higher (by 1 m) above the lowest point of its rim, the ring one caldera radius out at 1,440 points (every channel out crosses it), than today's lake did above today's"),
            new Rule("F20.lava-trace", "F20, §5.6", "a drained or buried lava lake leaves no trace: no lava, no LavaLake biome, no listing, every output as with the lakes replaced; LavaLake only on lava; a listed lake holds lava"),
            new Rule("F20.caldera-glow", "F20, §5.6", "a buried hot caldera does not glow: the glow over it is the glow with the volcanoes replaced"),
            new Rule("S5.2.lava-under-sea", "§5.2 rule 4 (where a liquid is drawn: KSP's sea covers every point below it), §5.5", "no lava below the sea on an ocean body (a submerged lake quenches; not F27, one dominant liquid per body, which is the state's selection rule)"),
            new Rule("F9.dunes-sea", "F9, §5.3 dunes", "no dune sea below the sea (dunes need dry ground)"),
            new Rule("S5.3.rays-on-top", "§5.3 overprint order, §5.6", "a rayed crater lies on top of a fill: its floor cut into it and below its rim, never buried flat while reading Rays"),
            new Rule("S5.3.dunes-on-top", "§5.3 overprint order", "dunes stand on a fill, never below it"),
            new Rule("S5.6.crater-floor", "§5.3 overprint order, §5.6", "a rayed crater's floor stays below its rim (the mean of 16 points at 0.95 radii)"),
            new Rule("S5.2.lava-breach-sea", "§5.2 rule 4 (where a liquid is drawn), §5.5", "on an ocean body no lava stays in a caldera whose rim (1,440 points) is breached below the sea where today's is not (the sea floods in)"),
            new Rule("S5.4.clamp", "§5.4 rule 1 (the existing clamps), plan \"the global Bound stays as today\"", "every composed sample height lies inside the spec's height clamps"),
            new Rule("F20.no-new-glow", "F20, §5.5 rule 1", "a body that never glows today (not a lava world, not sulfur, no hot calderas, no lava lakes) gets no glow from a composition without glow terms"),
            new Rule("TableA.lava-ponds", "Table A (surface liquids), §5.2 rule 6", "lava lakes a composition keeps lie only on bodies whose Table A row allows lava or sulfur ponds (A14, A1, A12, A13), or where today's lie (frozen)"),
            new Rule("W6.lean", "plan W6 row (the composed path's fixed cost), F30", "a composition that replaces nothing and has no substrate (the lean height path) evaluates exactly as the general path on the same composition (every output, bounds, probes, biomes)"),
        });

        /// <summary>Per rule: cases it applies to, breaks, breaks version 4 shares (frozen), and the first examples.</summary>
        private readonly long[,] _counts = new long[Rules.Count, 3];
        private readonly List<string>[] _examples = new List<string>[Rules.Count];
        private readonly SortedDictionary<string, long> _totals = new SortedDictionary<string, long>(StringComparer.Ordinal);
        private readonly SortedDictionary<string, double> _worst = new SortedDictionary<string, double>(StringComparer.Ordinal);

        private const int MaxExamples = 6;

        public CompositionCensus()
        {
            for (int i = 0; i < _examples.Length; i++) _examples[i] = new List<string>();
        }

        public long Systems { get; private set; }
        public long Bodies { get; private set; }

        public long Applies(int rule) => _counts[rule, 0];
        public long Breaks(int rule) => _counts[rule, 1];
        public long Today(int rule) => _counts[rule, 2];
        public IReadOnlyList<string> Examples(int rule) => _examples[rule];
        public long this[string key] => _totals.TryGetValue(key, out long n) ? n : 0;

        /// <summary>The largest value measured under <paramref name="key"/> (NaN when none was).</summary>
        public double Worst(string key) => _worst.TryGetValue(key, out double v) ? v : double.NaN;

        /// <summary>The report: totals, then one line per rule (applies, breaks, today) and its first examples.</summary>
        public List<string> Lines()
        {
            var lines = new List<string>
            {
                "systems " + Systems.ToString(CultureInfo.InvariantCulture),
                "bodies " + Bodies.ToString(CultureInfo.InvariantCulture),
            };
            foreach (var kv in _totals) lines.Add("count." + kv.Key + " " + kv.Value.ToString(CultureInfo.InvariantCulture));
            foreach (var kv in _worst) lines.Add("worst." + kv.Key + " " + kv.Value.ToString("F3", CultureInfo.InvariantCulture));
            for (int r = 0; r < Rules.Count; r++)
            {
                lines.Add("rule." + Rules[r].Id + " applies " + Applies(r).ToString(CultureInfo.InvariantCulture) + " breaks " +
                          Breaks(r).ToString(CultureInfo.InvariantCulture) + " today " + Today(r).ToString(CultureInfo.InvariantCulture) + "  [" +
                          Rules[r].Source + "] " + Rules[r].Text);
                foreach (string e in _examples[r]) lines.Add("  " + Rules[r].Id + ": " + e);
            }
            return lines;
        }

        /// <summary>
        /// The census of the first <paramref name="systemsPerSeed"/> sampled systems of each audit seed (250: the reduced
        /// sample; 5,000: the audit's).
        /// </summary>
        public static CompositionCensus Run(VarietySampler sampler, int systemsPerSeed, int threads)
        {
            var systems = new SystemGenerator(sampler.Parameters);
            var mapper = new KspMapper(ScaleProfile.Stock, PoolLimits.Default, appearance: true, surfaceVersion: 4);
            int total = VarietySampler.Seeds.Count * systemsPerSeed;
            var census = new CompositionCensus();
            const int Chunk = 512;
            var tallies = new Tally[Chunk];
            var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, threads) };
            for (int start = 0; start < total; start += Chunk)
            {
                int count = Math.Min(Chunk, total - start), first = start;
                Parallel.For(0, count, options, k =>
                {
                    int i = first + k;
                    VarietySystem vs = sampler.Build(i / systemsPerSeed, i % systemsPerSeed, systems, mapper);
                    var t = new Tally();
                    SystemState state = SystemState.Compute(vs.System, FeatureSet.FirstVersion);
                    SystemSelection sel = SystemSelection.Compute(state, FeatureStubs.Registry);
                    foreach (VarietyBody b in vs.Bodies)
                    {
                        BodySelection? bs = sel.For(b.Ksp.Id);
                        t.Bodies++;
                        AirRow row = state.For(b.Ksp.Id)?.AirRow ?? AirRow.None;
                        Body(t, b.Surface, bs != null && bs.Features.Any ? bs.Features : null, b.Ksp.Id.ToString(), row);
                    }
                    tallies[k] = t;
                });
                for (int k = 0; k < count; k++)
                {
                    census.Systems++;
                    census.Bodies += tallies[k].Bodies;
                    for (int r = 0; r < Rules.Count; r++)
                    {
                        for (int c = 0; c < 3; c++) census._counts[r, c] += tallies[k].Counts[r, c];
                        foreach (string e in tallies[k].Examples[r])
                            if (census._examples[r].Count < MaxExamples) census._examples[r].Add(e);
                    }
                    foreach (var kv in tallies[k].Totals)
                    {
                        census._totals.TryGetValue(kv.Key, out long n);
                        census._totals[kv.Key] = n + kv.Value;
                    }
                    foreach (var kv in tallies[k].Worst)
                        if (!census._worst.TryGetValue(kv.Key, out double w) || kv.Value > w) census._worst[kv.Key] = kv.Value;
                }
            }
            return census;
        }

        /// <summary>One system's counts (filled on one thread).</summary>
        private sealed class Tally
        {
            public long Bodies;
            public readonly long[,] Counts = new long[Rules.Count, 3];
            public readonly List<string>[] Examples = NewLists();
            public readonly SortedDictionary<string, long> Totals = new SortedDictionary<string, long>(StringComparer.Ordinal);
            public readonly SortedDictionary<string, double> Worst = new SortedDictionary<string, double>(StringComparer.Ordinal);

            private static List<string>[] NewLists()
            {
                var l = new List<string>[Rules.Count];
                for (int i = 0; i < l.Length; i++) l[i] = new List<string>();
                return l;
            }

            public void Apply(int rule) => Counts[rule, 0]++;

            public void Break(int rule, string example)
            {
                Counts[rule, 1]++;
                if (Examples[rule].Count < MaxExamples) Examples[rule].Add(example);
            }

            public void Frozen(int rule) => Counts[rule, 2]++;

            public void Add(string key, long n = 1)
            {
                Totals.TryGetValue(key, out long v);
                Totals[key] = v + n;
            }

            public void Measure(string key, double value)
            {
                if (!Worst.TryGetValue(key, out double w) || value > w) Worst[key] = value;
            }
        }

        // ---- per body ----

        /// <summary>Version 4's values around one lava lake, for the rules that compare against today.</summary>
        private sealed class LakeToday
        {
            public LandformInfo Info;
            public double Rc, Surface, Depth, Floor, RimLow, RimHigh, RingHigh, RimLowTurn;
            public bool Basin, Sea;
            /// <summary>What today's lake breaks of the trace rule (a lake a rift's shoulder or a mesa lifts the floor over: listed, no lava), or null.</summary>
            public string? Trace;
        }

        private static void Body(Tally t, SurfaceSpec s, FeatureSet? selection, string id, AirRow row = AirRow.None)
        {
            var v4 = new TerrainField(s);
            var lakes = new List<LakeToday>();
            var craters = new List<LandformInfo>();
            var ergs = new List<LandformInfo>();
            foreach (LandformInfo i in v4.PlacedLandforms)
            {
                if (i.Kind == LandformKinds.LavaLakes) lakes.Add(Today(v4, s, i));
                else if (i.Kind == LandformKinds.RayedCraters) craters.Add(i);
                else if (i.Kind == LandformKinds.DuneSeas) ergs.Add(i);
            }
            var ctx = new BodyContext(t, s, v4, lakes, craters, ergs, id, row: row);
            t.Add("lakes", lakes.Count);
            t.Add("rayedCraters", craters.Count);
            t.Add("duneSeas", ergs.Count);
            if (s.HasOcean) t.Add("oceanBodies");
            if (s.HasOcean && lakes.Count > 0) t.Add("oceanBodiesWithLakes");
            foreach (LakeToday l in lakes)
            {
                if (l.Basin) t.Add("today.lakesAboveTheirRings");
                if (l.Sea) t.Add("today.lakesUnderTheSea");
                if (l.Surface > l.RimHigh) t.Add("today.lakesAboveEveryRimPoint");
            }

            // Whole-body compositions: each term stub alone, all of them, and the body's selection with W5's stubs.
            for (int n = 0; n < TermStubs.Numbers.Count; n++)
            {
                int number = TermStubs.Numbers[n];
                SurfaceSpec spec = TermStubs.Spec(s, number);
                TerrainField f = new TerrainField(spec, TermStubs.Registry);
                ctx.General(f, "stub SF-" + number);
                if (number == TermStubs.NoOp || number == TermStubs.OneTerm)
                {
                    t.Apply(Identity);
                    string? d = GoldenSurfaces.Difference(f, v4, 48, exactBounds: false);
                    if (d != null) t.Break(Identity, id + ": stub SF-" + number + ": " + d);
                }
                LeanAgainstGeneral(t, f, spec, TermStubs.Registry, id + ": stub SF-" + number);
            }
            var all = new int[TermStubs.Numbers.Count];
            for (int n = 0; n < all.Length; n++) all[n] = TermStubs.Numbers[n];
            ctx.General(new TerrainField(TermStubs.Spec(s, all), TermStubs.Registry), "all term stubs");
            // The stubs that take the lean path, together (the dome, the fill plain, the plateau, one term).
            SurfaceSpec leanSpec = TermStubs.Spec(s, TermStubs.Dome, TermStubs.FillPlain, TermStubs.Plateau, TermStubs.OneTerm);
            TerrainField lean = new TerrainField(leanSpec, TermStubs.Registry);
            ctx.General(lean, "lean term stubs");
            LeanAgainstGeneral(t, lean, leanSpec, TermStubs.Registry, id + ": lean term stubs");
            if (selection != null)
            {
                t.Add("selections");
                ctx.General(new TerrainField(PipelineSpecs.WithVersion(s, FeatureSet.FirstVersion, selection), FeatureStubs.Registry), "W5 stub selection " + selection);
            }

            foreach (LakeToday l in lakes) ctx.AroundLake(l);
            // Few ocean bodies hold lava lakes (archipelago volcanoes): every lake body is also checked as an ocean body (the
            // same spec with a sea at its sea level, which moves nothing the lakes stand on), its lakes sunk under the sea.
            if (!s.HasOcean && lakes.Count > 0)
            {
                SurfaceSpec so = WithOcean(s);
                var v4o = new TerrainField(so);
                var oceanLakes = new List<LakeToday>();
                foreach (LakeToday l in lakes) oceanLakes.Add(Today(v4o, so, l.Info));
                var octx = new BodyContext(t, so, v4o, oceanLakes, craters, ergs, id + " as an ocean body", oceanTwin: true);
                foreach (LakeToday l in oceanLakes)
                {
                    if (l.Sea) t.Add("today.oceanTwinLakesUnderTheSea");
                    octx.Sink(l);
                }
            }
            foreach (LandformInfo c in craters) ctx.OverCrater(c);
            foreach (LandformInfo e in ergs) ctx.UnderErg(e);
            if (v4.HotCalderas)
            {
                var hot = new List<(double X, double Y, double Z, double Rc, double Dc)>(v4.Calderas());
                foreach (var v in hot) ctx.OverCaldera(v.X, v.Y, v.Z, v.Rc, v.Dc, hot);
            }
        }

        /// <summary>
        /// W6.lean: a field on the lean height path against the same composition forced onto the general path, every output
        /// over 48 directions and the probes. Fields on the general path are not cases.
        /// </summary>
        private static void LeanAgainstGeneral(Tally t, TerrainField f, SurfaceSpec spec, FeatureRegistry registry, string label)
        {
            if (f.Pipeline == null || !f.Pipeline.Lean) return;
            t.Apply(Lean);
            var general = new TerrainField(spec, registry);
            general.Pipeline!.UseGeneralPath();
            string? d = GoldenSurfaces.Difference(f, general, 48);
            if (d != null) t.Break(Lean, label + ": " + d);
        }

        /// <summary><paramref name="s"/> with a sea at its sea level (the census's ocean twins of lake bodies).</summary>
        private static SurfaceSpec WithOcean(SurfaceSpec s) =>
            new SurfaceSpec(s.Version, s.Kind, s.Seed, s.RadiusM, s.ContinentFrequency, s.ContinentOctaves, s.ContinentGain, s.ContinentAmplitudeM,
                s.MountainFrequency, s.MountainOctaves, s.MountainAmplitudeM, s.MountainThreshold, s.CraterFrequency, s.CraterScales, s.CraterPresence,
                s.CraterDepthScale, s.SeaLevelOffsetM, true, s.PolarCapStart, s.LowColor, s.MidColor, s.HighColor, s.AccentColor, s.PolarColor,
                s.SeabedColor, s.AccentAmount, s.MinHeightM, s.MaxHeightM, s.BandLowM, s.BandHighM, s.BiomeMask, s.Style, s.Features, s.Landforms,
                s.FeatureSet);

        private static LakeToday Today(TerrainField v4, SurfaceSpec s, in LandformInfo i)
        {
            var l = new LakeToday { Info = i, Rc = i.ScaleM / s.RadiusM };
            l.Surface = v4.RawHeightM(i.X, i.Y, i.Z);
            l.Depth = v4.LavaDepthAt(i.X, i.Y, i.Z);
            l.Floor = l.Surface - l.Depth;
            (l.RimLow, l.RimHigh, l.RimLowTurn) = Composition.DenseRing.ReadWithTurn(v4, i, l.Rc);
            Ring(v4, i, 1.5 * l.Rc, DenseRing, out _, out double hi15);
            l.RingHigh = Math.Max(l.RimHigh, hi15);
            l.Basin = l.Depth > 0 && l.Surface > l.RingHigh + Tol(l.RingHigh);
            l.Sea = s.HasOcean && LavaUnderSea(v4, i, l.Rc);
            l.Trace = Trace(v4, i, l.Rc, null, out _);
            return l;
        }

        /// <summary>Unit direction at angle <paramref name="angle"/> from a landform's centre, toward its tangent turned by <paramref name="turn"/>.</summary>
        internal static (double X, double Y, double Z) Around(in LandformInfo i, double angle, double turn) =>
            Around(i.X, i.Y, i.Z, i.Tx, i.Ty, i.Tz, angle, turn);

        internal static (double X, double Y, double Z) Around(double cx, double cy, double cz, double e1x, double e1y, double e1z, double angle, double turn)
        {
            double e2x = cy * e1z - cz * e1y, e2y = cz * e1x - cx * e1z, e2z = cx * e1y - cy * e1x;
            double ca = Math.Cos(turn), sa = Math.Sin(turn), cr = Math.Cos(angle), sr = Math.Sin(angle);
            double x = cr * cx + sr * (ca * e1x + sa * e2x), y = cr * cy + sr * (ca * e1y + sa * e2y), z = cr * cz + sr * (ca * e1z + sa * e2z);
            double n = Math.Sqrt(x * x + y * y + z * z);
            return (x / n, y / n, z / n);
        }

        /// <summary>A unit tangent at (x, y, z) (any one: the census only needs rings).</summary>
        internal static (double X, double Y, double Z) Tangent(double x, double y, double z)
        {
            double ax = 0.31, ay = 0.83, az = 0.47;
            double tx = ay * z - az * y, ty = az * x - ax * z, tz = ax * y - ay * x;
            double n = Math.Sqrt(tx * tx + ty * ty + tz * tz);
            return (tx / n, ty / n, tz / n);
        }

        /// <summary>Points on the dense rings the lake rules are read on (independent of where the field reads its rims).</summary>
        internal const int DenseRing = Composition.DenseRing.Points;

        private static void Ring(TerrainField f, in LandformInfo i, double angle, int n, out double low, out double high)
        {
            if (n == DenseRing)
            {
                (low, high) = Composition.DenseRing.Read(f, i, angle);
                return;
            }
            low = double.PositiveInfinity;
            high = double.NegativeInfinity;
            for (int k = 0; k < n; k++)
            {
                var (x, y, z) = Around(i, angle, k * 2 * Math.PI / n);
                double h = f.RawHeightM(x, y, z);
                if (h < low) low = h;
                if (h > high) high = h;
            }
        }

        private static double Tol(double h) => 1e-9 * Math.Max(1, Math.Abs(h));

        /// <summary>The points inside a lake: its centre, the six floor points at half a radius (as placed), rings at 0.3, 0.6 and 0.9 radii.</summary>
        private static List<(double X, double Y, double Z)> Inside(in LandformInfo i, double rc)
        {
            var dirs = new List<(double, double, double)> { (i.X, i.Y, i.Z) };
            for (int k = 0; k < 6; k++) dirs.Add(Around(i, 0.5 * rc, k * 2 * Math.PI / 6));
            foreach (double share in new[] { 0.3, 0.6, 0.9 })
                for (int k = 0; k < 8; k++) dirs.Add(Around(i, share * rc, k * Math.PI / 4));
            return dirs;
        }

        /// <summary>True when lava lies below the sea somewhere inside the lake.</summary>
        private static bool LavaUnderSea(TerrainField f, in LandformInfo i, double rc)
        {
            foreach (var (x, y, z) in Inside(i, rc))
                if (f.LavaDepthAt(x, y, z) > 0 && f.Sample(x, y, z).Height < 0) return true;
            return false;
        }

        /// <summary>The trace rule on one lake: no LavaLake biome without lava, a listed lake holds lava, no trace of a drained one.</summary>
        private static string? Trace(TerrainField f, in LandformInfo i, double rc, TerrainField? twin, out bool anyLava)
        {
            bool listed = Listed(f, i, out double listedDepth);
            anyLava = false;
            string? why = null;
            foreach (var (x, y, z) in Inside(i, rc))
            {
                double d = f.LavaDepthAt(x, y, z);
                if (d > 0) anyLava = true;
                if (why == null && d <= 0 && f.CategoryAt(x, y, z) == BiomeCategory.LavaLake) why = "LavaLake biome without lava";
            }
            if (why == null && listed && !(listedDepth > 0)) why = "listed with no depth";
            if (why == null && listed && !anyLava) why = "listed, but no lava at its floor points";
            if (why == null && !listed && anyLava) why = "lava, but not listed";
            if (why == null && twin != null && !anyLava)
                foreach (var (x, y, z) in Inside(i, rc))
                {
                    string? d = GoldenSurfaces.Difference(f, twin, x, y, z);
                    if (d != null)
                    {
                        why = "drained, but differs from the field without lava lakes: " + d;
                        break;
                    }
                }
            return why;
        }

        private static bool Listed(TerrainField f, in LandformInfo i, out double maxDepth)
        {
            foreach (LavaLake l in f.LavaLakes)
                if (l.X * i.X + l.Y * i.Y + l.Z * i.Z > 1 - 1e-12)
                {
                    maxDepth = l.MaxDepthM;
                    return true;
                }
            maxDepth = 0;
            return false;
        }

        /// <summary>One body's fields and landforms, and the checks every composition gets.</summary>
        private sealed class BodyContext
        {
            private readonly Tally _t;
            private readonly SurfaceSpec _s;
            private readonly TerrainField _v4;
            private readonly List<LakeToday> _lakes;
            private readonly List<LandformInfo> _craters, _ergs;
            private readonly string _id;
            private readonly bool _oceanTwin;
            private readonly AirRow _row;
            private readonly bool _darkToday;

            public BodyContext(Tally t, SurfaceSpec s, TerrainField v4, List<LakeToday> lakes, List<LandformInfo> craters, List<LandformInfo> ergs, string id,
                bool oceanTwin = false, AirRow row = AirRow.None)
            {
                _oceanTwin = oceanTwin;
                _row = row;
                // Today's field glows nowhere: no lava world, no sulfur style, no hot calderas, no lava lakes.
                _darkToday = s.Kind != BodyKind.Lava && s.Style != SurfaceStyle.Sulfur && !v4.HotCalderas && v4.LavaLakes.Count == 0;
                _t = t;
                _s = s;
                _v4 = v4;
                _lakes = lakes;
                _craters = craters;
                _ergs = ergs;
                _id = id;
            }

            private string Label(string what) => _id + " (" + _s.Kind + "/" + _s.Style + (_s.HasOcean ? ", ocean" : "") + "), " + what;

            private TerrainField Probe(int number, double x, double y, double z, double capChord, double value, double extra = 0) =>
                CensusProbes.Field(_s, CensusProbes.Record(number, x, y, z, capChord, value, extra));

            /// <summary>The checks every composed field gets: problems, bounds, purity, and the landforms' rules.</summary>
            public void General(TerrainField f, string what, TerrainField? twinOfLakes = null)
            {
                _t.Add("fields");
                // How the levels followed the composition (declared bounds, TerrainComposed.FollowLevels), and what they read.
                foreach (TerrainField.LakeLevel l in f.LakeLevels) _t.Add("levels." + l.Fate.ToString().ToLowerInvariant());
                if (f.LakeLevels.Count > 0)
                {
                    _t.Add("levels.fields");
                    _t.Add("levels.reads", f.LevelReads);
                }
                _t.Apply(Problems);
                if (f.CompositionProblems.Count > 0) _t.Break(Problems, Label(what) + ": " + f.CompositionProblems[0]);
                double lo = f.RawMinM, hi = f.RawMaxM;
                var dirs = new List<(double X, double Y, double Z)>();
                for (int k = 0; k < 64; k++)
                {
                    SurfaceGenerator.FibonacciDirection(k, 64, out double x, out double y, out double z);
                    dirs.Add((x, y, z));
                }
                foreach (var p in f.FeatureProbes()) dirs.Add(p);
                _t.Apply(Bounds);
                foreach (var (x, y, z) in dirs)
                {
                    double h = f.RawHeightM(x, y, z);
                    if (h < lo - Tol(lo) || h > hi + Tol(hi))
                    {
                        _t.Break(Bounds, Label(what) + ": raw height " + h.ToString("F1", CultureInfo.InvariantCulture) + " outside " +
                                         lo.ToString("F1", CultureInfo.InvariantCulture) + ".." + hi.ToString("F1", CultureInfo.InvariantCulture));
                        break;
                    }
                }
                _t.Apply(Clamp);
                if (_s.MaxHeightM > _s.MinHeightM)
                    foreach (var (x, y, z) in dirs)
                    {
                        double h = f.Sample(x, y, z).Height, g = f.Height(x, y, z);
                        if (!(h >= _s.MinHeightM && h <= _s.MaxHeightM && g >= _s.MinHeightM && g <= _s.MaxHeightM))
                        {
                            _t.Break(Clamp, Label(what) + ": height " + h.ToString("F1", CultureInfo.InvariantCulture) + " outside the clamps " +
                                            _s.MinHeightM.ToString("F1", CultureInfo.InvariantCulture) + ".." + _s.MaxHeightM.ToString("F1", CultureInfo.InvariantCulture));
                            break;
                        }
                    }
                // F20: no glow where nothing is hot today, unless a glow term paints it.
                if (_darkToday && !_oceanTwin && (f.Pipeline == null || f.Pipeline.Glows.Length == 0))
                {
                    _t.Apply(NoNewGlow);
                    foreach (var (x, y, z) in dirs)
                    {
                        float g = f.Sample(x, y, z).Glow;
                        if (g != 0)
                        {
                            _t.Break(NoNewGlow, Label(what) + ": glow " + g.ToString("R", CultureInfo.InvariantCulture) + " on a body that never glows today");
                            break;
                        }
                    }
                }
                // Table A: lava lakes only where the row allows lava or sulfur ponds (today's elsewhere are frozen).
                if (!_oceanTwin && _row != AirRow.None && f.LavaLakes.Count > 0)
                {
                    _t.Apply(LavaPonds);
                    if (_row != AirRow.A14 && _row != AirRow.A1 && _row != AirRow.A12 && _row != AirRow.A13)
                    {
                        if (_v4.LavaLakes.Count >= f.LavaLakes.Count) _t.Frozen(LavaPonds);
                        else _t.Break(LavaPonds, Label(what) + ": " + f.LavaLakes.Count + " lava lakes in row " + _row + " (today's " + _v4.LavaLakes.Count + ")");
                    }
                }
                _t.Apply(Pure);
                var forward = new double[16];
                for (int k = 0; k < 16; k++) forward[k] = f.RawHeightM(dirs[k * 4].X, dirs[k * 4].Y, dirs[k * 4].Z);
                for (int k = 15; k >= 0; k--)
                {
                    var (x, y, z) = dirs[k * 4];
                    string? differs = null;
                    if (GoldenSurfaces.Bits(f.RawHeightM(x, y, z)) != GoldenSurfaces.Bits(forward[k]) ||
                        GoldenSurfaces.Bits(f.RawHeightFresh(x, y, z)) != GoldenSurfaces.Bits(forward[k]))
                        differs = "raw height";
                    else
                    {
                        // Every sample output, the thread's context (and on a field whose features only move heights today's
                        // evaluation) against a fresh context through the composed evaluation.
                        SurfaceSample a = f.Sample(x, y, z, out GroundMaterial ma), b = f.SampleFresh(x, y, z, out GroundMaterial mb);
                        if (GoldenSurfaces.Bits(a.Height) != GoldenSurfaces.Bits(b.Height)) differs = "height";
                        else if (GoldenSurfaces.Bits(a.R) != GoldenSurfaces.Bits(b.R) || GoldenSurfaces.Bits(a.G) != GoldenSurfaces.Bits(b.G) ||
                                 GoldenSurfaces.Bits(a.B) != GoldenSurfaces.Bits(b.B) || GoldenSurfaces.Bits(a.A) != GoldenSurfaces.Bits(b.A)) differs = "colour";
                        else if (a.Biome != b.Biome) differs = "biome";
                        else if (GoldenSurfaces.Bits(a.Glow) != GoldenSurfaces.Bits(b.Glow)) differs = "glow";
                        else if (GoldenSurfaces.Bits(ma.Rock) != GoldenSurfaces.Bits(mb.Rock) || GoldenSurfaces.Bits(ma.Fines) != GoldenSurfaces.Bits(mb.Fines) ||
                                 GoldenSurfaces.Bits(ma.Crust) != GoldenSurfaces.Bits(mb.Crust) || GoldenSurfaces.Bits(ma.Frost) != GoldenSurfaces.Bits(mb.Frost) ||
                                 GoldenSurfaces.Bits(ma.StrataM) != GoldenSurfaces.Bits(mb.StrataM)) differs = "material";
                    }
                    if (differs != null)
                    {
                        _t.Break(Pure, Label(what) + ": direction " + (k * 4) + ": the " + differs + " differs between evaluations");
                        break;
                    }
                }
                Landforms(f, what, twinOfLakes);
            }

            /// <summary>The lake, crater and dune rules on a composed field; <paramref name="twinOfLakes"/> replaces the lakes (buried check).</summary>
            private void Landforms(TerrainField f, string what, TerrainField? twinOfLakes)
            {
                foreach (LakeToday l in _lakes) Lake(f, l, what, twinOfLakes);
                foreach (LandformInfo c in _craters)
                {
                    double rc = c.ScaleM / _s.RadiusM, rim = 0;
                    for (int k = 0; k < 16; k++)
                    {
                        var (x, y, z) = Around(c, 0.95 * rc, k * Math.PI / 8);
                        rim += f.RawHeightM(x, y, z) / 16;
                    }
                    double floor = f.RawHeightM(c.X, c.Y, c.Z);
                    _t.Apply(CraterFloor);
                    if (floor >= rim)
                    {
                        double rim4 = 0;
                        for (int k = 0; k < 16; k++)
                        {
                            var (x, y, z) = Around(c, 0.95 * rc, k * Math.PI / 8);
                            rim4 += _v4.RawHeightM(x, y, z) / 16;
                        }
                        if (_v4.RawHeightM(c.X, c.Y, c.Z) >= rim4) _t.Frozen(CraterFloor);
                        else
                            _t.Break(CraterFloor, Label(what) + ": a rayed crater's floor " + floor.ToString("F1", CultureInfo.InvariantCulture) + " above its rim " +
                                                  rim.ToString("F1", CultureInfo.InvariantCulture));
                    }
                }
                if (_s.HasOcean && !_oceanTwin) // no generated ocean body has a dune sea; the ocean twins are made up for the lakes
                    foreach (LandformInfo e in _ergs)
                    {
                        _t.Apply(DunesSea);
                        double reach = e.RadiusM / _s.RadiusM;
                        for (int k = 0; k < 64; k++)
                        {
                            var (x, y, z) = Around(e, 0.95 * reach * Math.Sqrt((k + 0.5) / 64), k * 2.399963229728653);
                            SurfaceSample a = f.Sample(x, y, z);
                            if (a.Height < 0)
                            {
                                _t.Break(DunesSea, Label(what) + ": a dune sea under the sea");
                                break;
                            }
                        }
                    }
            }

            private void Lake(TerrainField f, LakeToday l, string what, TerrainField? twin)
            {
                LandformInfo i = l.Info;
                double depth = f.LavaDepthAt(i.X, i.Y, i.Z), surface = f.RawHeightM(i.X, i.Y, i.Z);
                Ring(f, i, l.Rc, DenseRing, out double rimLow, out double rimHigh);
                Ring(f, i, 1.5 * l.Rc, DenseRing, out _, out double hi15);
                double ringHigh = Math.Max(rimHigh, hi15);
                // The lake's surface in a basin, and no higher over its spill point than today's.
                if (depth > 0)
                {
                    _t.Apply(LavaBasin);
                    if (surface > ringHigh + Tol(ringHigh))
                    {
                        if (l.Basin) _t.Frozen(LavaBasin);
                        else
                            _t.Break(LavaBasin, Label(what) + ": lava " + depth.ToString("F1", CultureInfo.InvariantCulture) + " m deep, surface " +
                                                surface.ToString("F1", CultureInfo.InvariantCulture) + " above every ring point (up to " +
                                                ringHigh.ToString("F1", CultureInfo.InvariantCulture) + "); today's surface " +
                                                l.Surface.ToString("F1", CultureInfo.InvariantCulture) + ", notch " +
                                                (l.Surface - l.RimLow).ToString("F1", CultureInfo.InvariantCulture));
                    }
                    _t.Apply(LavaSpill);
                    double over = surface - rimLow - Math.Max(0, l.Surface - l.RimLow);
                    _t.Measure("F1.lava-spill.overM", over);
                    if (over > LevelsTests.RingToleranceM)
                        _t.Break(LavaSpill, Label(what) + ": lava " + over.ToString("F2", CultureInfo.InvariantCulture) + " m higher over its rim's lowest point than today's (surface " +
                                            surface.ToString("F1", CultureInfo.InvariantCulture) + ", rim low " + rimLow.ToString("F1", CultureInfo.InvariantCulture) +
                                            "; today's " + l.Surface.ToString("F1", CultureInfo.InvariantCulture) + " over " + l.RimLow.ToString("F1", CultureInfo.InvariantCulture) + ")");
                }
                // No trace of a drained lake; LavaLake only on lava; a listed lake holds lava (today's lakes that break it, under
                // a rift's shoulder, still do: frozen).
                _t.Apply(LavaTrace);
                string? why = Trace(f, i, l.Rc, twin, out bool anyLava);
                if (why != null)
                {
                    if (why == l.Trace) _t.Frozen(LavaTrace);
                    else _t.Break(LavaTrace, Label(what) + ": " + why);
                }
                // No lava in a caldera the sea floods through a breach in its rim.
                double sea = -_s.SeaLevelOffsetM;
                if (_s.HasOcean && anyLava)
                {
                    _t.Apply(LavaBreachSea);
                    if (rimLow < sea - LevelsTests.RingToleranceM)
                    {
                        if (l.RimLow < sea) _t.Frozen(LavaBreachSea);
                        else
                            _t.Break(LavaBreachSea, Label(what) + ": lava in a caldera whose rim is breached " + (sea - rimLow).ToString("F1", CultureInfo.InvariantCulture) +
                                                    " m below the sea (today's rim low " + (l.RimLow - sea).ToString("F1", CultureInfo.InvariantCulture) + " m above it)");
                    }
                }
                // Lava never under the sea.
                if (_s.HasOcean && anyLava)
                {
                    _t.Apply(LavaSea);
                    if (LavaUnderSea(f, i, l.Rc))
                    {
                        if (l.Sea) _t.Frozen(LavaSea);
                        else
                        _t.Break(LavaSea, Label(what) + ": lava under the sea (today's surface " + (l.Surface + _s.SeaLevelOffsetM).ToString("F1", CultureInfo.InvariantCulture) +
                                          ", rim's lowest point " + (l.RimLow + _s.SeaLevelOffsetM).ToString("F1", CultureInfo.InvariantCulture) + " above the sea)");
                    }
                }
            }

            // ---- probes ----

            /// <summary>The adversarial compositions around one lava lake.</summary>
            public void AroundLake(LakeToday l)
            {
                LandformInfo i = l.Info;
                double rc = l.Rc;
                // Troughs: flat at a floor between today's floor and its lowest rim point, across 2.67 radii (cap 4 radii).
                foreach (double frac in new[] { 0.5, 0.75, 0.999 })
                {
                    double floor = l.Floor + frac * (l.RimLow - l.Floor);
                    if (!(floor > l.Floor + 1)) continue;
                    _t.Add("probes.trough");
                    General(Probe(CensusProbes.Trough, i.X, i.Y, i.Z, Chord(4 * rc), floor), "trough at " + frac.ToString("0.###", CultureInfo.InvariantCulture) +
                                                                                             " over lake at " + Dir(i));
                }
                // Plateaus over the lake (a max table across 2.67 radii), with their twins without lakes.
                foreach (bool atMax in new[] { false, true })
                {
                    double top = atMax ? _v4.RawMaxM : l.Surface + 1000 + l.Depth;
                    _t.Add("probes.plateau");
                    TerrainField f = Probe(CensusProbes.Table, i.X, i.Y, i.Z, Chord(4 * rc), top);
                    TerrainField twin = Probe(CensusProbes.TableNoLakes, i.X, i.Y, i.Z, Chord(4 * rc), top);
                    General(f, (atMax ? "plateau at the raw maximum" : "plateau 1 km over the lake") + " at " + Dir(i), Flat(twin, i, rc, top) ? twin : null);
                }
                // A fill over the lake (2 km over its surface, weight 1 across 2.4 radii) and its twin; a fill to half its depth.
                {
                    double level = l.Surface + 2000;
                    _t.Add("probes.fill");
                    TerrainField f = Probe(CensusProbes.Flood, i.X, i.Y, i.Z, Chord(6 * rc), level);
                    General(f, "fill over lake at " + Dir(i), Probe(CensusProbes.FloodNoLakes, i.X, i.Y, i.Z, Chord(6 * rc), level));
                    double mid = l.Floor + 0.5 * (l.RimLow - l.Floor);
                    General(Probe(CensusProbes.Flood, i.X, i.Y, i.Z, Chord(6 * rc), mid), "fill to half depth at " + Dir(i));
                }
                // Relaxation.
                foreach (double k in new[] { 0.5, 0.2, 0.05 })
                {
                    _t.Add("probes.relax");
                    General(Probe(CensusProbes.Relax, i.X, i.Y, i.Z, Chord(4 * rc), k), "relax × " + k.ToString(CultureInfo.InvariantCulture) + " at " + Dir(i));
                }
                // A tilt across the caldera (one side up by its whole relief, the other down).
                double relief = Math.Max(1, l.RimHigh - l.Floor);
                _t.Add("probes.tilt");
                General(Probe(CensusProbes.Tilt, i.X, i.Y, i.Z, Chord(3 * rc), relief), "tilt at " + Dir(i));
                // A bump under the floor (to half and to three times its depth below the rim).
                double deep = Math.Max(1, l.RimLow - l.Floor);
                foreach (double k in new[] { 0.5, 3.0 })
                {
                    _t.Add("probes.bump");
                    General(Probe(CensusProbes.Bump, i.X, i.Y, i.Z, Chord(1.2 * rc), k * 2 * deep), "bump × " + k.ToString(CultureInfo.InvariantCulture) + " at " + Dir(i));
                }
                // A moat lowering the rim (to half the depth, and below the floor).
                foreach (double k in new[] { 0.5, 1.5 })
                {
                    _t.Add("probes.moat");
                    General(Probe(CensusProbes.Moat, i.X, i.Y, i.Z, Chord(2 * rc), k * deep, 0.5), "moat × " + k.ToString(CultureInfo.InvariantCulture) + " at " + Dir(i));
                }
                Breaches(l);
                if (_s.HasOcean) Sink(l);
            }

            /// <summary>
            /// Breaches of the rim off the caldera's axis and between any fixed rim points (review: a pit between two of the
            /// sixteen rim points left lava standing up to 4.7 km above the gap): narrow pits on the ring at turns between the
            /// fixed points and at arbitrary turns, a pit just outside the ring, a crater (a bowl with a raised rim) on the ring,
            /// and grabens crossing the ring off the centre, with probes along their axis or none (no probe term declares a probe
            /// at the breach). Floors 50 m below today's lake floor, or half way down the lava. None of them is centred on the
            /// lake. Review round 4: single narrow bowls (0.005-0.05 caldera radii, one population term with no probes and no cap)
            /// centred on the rim at turns between any fixed readings, as deep as a fresh crater (0.2 of its diameter) or half
            /// way down the lava.
            /// </summary>
            private void Breaches(LakeToday l)
            {
                LandformInfo i = l.Info;
                double rc = l.Rc, below = l.Floor - 50, halfway = l.Surface - 0.5 * l.Depth;
                foreach (var (turn, floor) in new[] { (Math.PI / 16, below), (0.37 + 9 * Math.PI / 8, below), (2.399963229728653, below), (Math.PI / 16, halfway) })
                {
                    _t.Add("probes.rimPit");
                    var (x, y, z) = Around(i, rc, turn);
                    General(Probe(CensusProbes.RimPit, x, y, z, Chord(0.12 * rc), floor), "pit on the rim at turn " + turn.ToString("F3", CultureInfo.InvariantCulture) +
                                                                                       " floor " + floor.ToString("F0", CultureInfo.InvariantCulture) + " at " + Dir(i));
                }
                {
                    _t.Add("probes.rimPit");
                    var (x, y, z) = Around(i, 1.1 * rc, 3 * Math.PI / 16 + 0.1);
                    General(Probe(CensusProbes.RimPit, x, y, z, Chord(0.15 * rc), below), "pit outside the rim at " + Dir(i));
                }
                {
                    _t.Add("probes.rimCrater");
                    var (x, y, z) = Around(i, rc, 5 * Math.PI / 16);
                    General(Probe(CensusProbes.RimCrater, x, y, z, Chord(0.15 * rc), l.RimHigh - l.Floor + 50), "crater on the rim at " + Dir(i));
                }
                foreach (var (offset, turn, half, number) in new[] { (0.55, 1.0, 0.04, CensusProbes.GrabenProbed), (0.7, 4.0, 0.03, CensusProbes.GrabenWide) })
                {
                    _t.Add("probes.graben");
                    General(Graben(i, number, offset * rc, turn, 2.5 * rc, half * rc, below),
                        "graben " + (number == CensusProbes.GrabenProbed ? "(probes)" : "(no probes)") + " crossing the rim off the centre at " + Dir(i));
                }
                // Tilts toward the rim's lowest point (today's, on the dense ring), down by the lake's depth and up by half
                // of it: wherever today's notch is (between any points the field reads), the lake follows it.
                foreach (double k in new[] { -1.0, 0.5 })
                {
                    _t.Add("probes.tiltToward");
                    General(CensusProbes.Field(_s, CensusProbes.TiltRecord(i, 1.5 * rc, l.RimLowTurn, k * Math.Max(1, l.Depth))),
                        "tilt " + (k < 0 ? "down" : "up") + " toward the rim's lowest point at " + Dir(i));
                }
                // Crater populations (one term each, no cap, stage 3): twelve craters across the rim at scattered turns and
                // radii (0.03-0.09 caldera radii), each cut to half the lake's depth below its surface, with probes or none.
                var craters = new List<(double X, double Y, double Z, double R, double D)>();
                for (int k = 0; k < 12; k++)
                {
                    double turn = 0.41 + k * 2.399963229728653, at = (0.9 + 0.2 * ((k * 7) % 12) / 11.0) * rc, r = (0.03 + 0.06 * ((k * 5) % 12) / 11.0) * rc;
                    var (x, y, z) = Around(i, at, turn);
                    double d = _v4.RawHeightM(x, y, z) - (l.Surface - 0.5 * l.Depth);
                    if (d > 1) craters.Add((x, y, z, Chord(1.3 * r), d));
                }
                if (craters.Count > 0)
                    foreach (int number in new[] { CensusProbes.PopulationProbed, CensusProbes.PopulationWide })
                    {
                        _t.Add("probes.population");
                        General(CensusProbes.Field(_s, CensusProbes.Population(number, craters)),
                            "crater population " + (number == CensusProbes.PopulationProbed ? "(probes)" : "(no probes)") + " across the rim at " + Dir(i));
                    }
                // Review round 4: one narrow bowl on the rim between any fixed turns (gaps of 1.5-500.5 768ths of a turn).
                int g = 0;
                foreach (var (gap, share) in new[] { (1.5, 0.005), (25.5, 0.01), (301.5, 0.02), (500.5, 0.05) })
                {
                    double turn = 2 * Math.PI * gap / 768, r = share * rc;
                    var (x, y, z) = Around(i, rc, turn);
                    bool fresh = (g++ & 1) == 0;
                    double d = fresh ? 0.2 * 2 * r * _s.RadiusM : _v4.RawHeightM(x, y, z) - (l.Surface - 0.5 * l.Depth);
                    if (d <= 1) continue;
                    _t.Add("probes.narrowBowl");
                    var one = new List<(double X, double Y, double Z, double R, double D)> { (x, y, z, Chord(1.3 * r), d) };
                    General(CensusProbes.Field(_s, CensusProbes.Population(CensusProbes.PopulationWide, one)),
                        "narrow bowl " + share.ToString("0.###", CultureInfo.InvariantCulture) + " Rc, " + d.ToString("F0", CultureInfo.InvariantCulture) +
                        " m deep, on the rim at gap " + gap.ToString("F1", CultureInfo.InvariantCulture) + "/768 at " + Dir(i));
                }
            }

            /// <summary>
            /// A graben: its axis passes <paramref name="offset"/> radians from the lake's centre at <paramref name="turn"/>,
            /// square to the radius there; a cap <paramref name="reach"/> radians round that point, a floor
            /// <paramref name="half"/> radians either side of the axis.
            /// </summary>
            private TerrainField Graben(in LandformInfo i, int number, double offset, double turn, double reach, double half, double floor) =>
                CensusProbes.Field(_s, CensusProbes.Graben(i, number, offset, turn, reach, half, floor));

            /// <summary>On an ocean body: shift the whole body until the lake lies 50 m under the sea, then until its rim's lowest point does.</summary>
            public void Sink(LakeToday l)
            {
                double sea = -_s.SeaLevelOffsetM;
                foreach (double by in new[] { -(l.Surface - sea + 50), -(l.RimLow - sea + 1) })
                {
                    _t.Add("probes.sink");
                    General(Probe(CensusProbes.Shift, 0, 1, 0, 2, by), "sink by " + by.ToString("F0", CultureInfo.InvariantCulture) + " m");
                }
                // A breach below the sea between two fixed rim points, and a graben crossing the rim off the centre down to it:
                // the sea floods the caldera (where today's rim stands above it).
                if (!(l.RimLow > sea + 1)) return;
                LandformInfo i = l.Info;
                _t.Add("probes.seaBreach");
                var (x, y, z) = Around(i, l.Rc, Math.PI / 16);
                General(Probe(CensusProbes.RimPit, x, y, z, Chord(0.12 * l.Rc), sea - 50), "pit on the rim below the sea at " + Dir(i));
                _t.Add("probes.seaBreach");
                General(Graben(i, CensusProbes.GrabenProbed, 0.55 * l.Rc, 1.0, 2.5 * l.Rc, 0.04 * l.Rc, sea - 50), "graben below the sea crossing the rim at " + Dir(i));
            }

            /// <summary>A fill over a rayed crater, against its twin without rayed craters.</summary>
            public void OverCrater(in LandformInfo i)
            {
                _t.Add("probes.craterFill");
                double rc = i.ScaleM / _s.RadiusM, level = _v4.RawHeightM(i.X, i.Y, i.Z) + 2000, depth = i.SizeM;
                TerrainField f = Probe(CensusProbes.Flood, i.X, i.Y, i.Z, Chord(6 * rc), level);
                TerrainField flat = Probe(CensusProbes.FloodNoRays, i.X, i.Y, i.Z, Chord(6 * rc), level);
                General(f, "fill over rayed crater at " + Dir(i));
                double centre = f.RawHeightM(i.X, i.Y, i.Z), plain = flat.RawHeightM(i.X, i.Y, i.Z), rim = 0, h = centre;
                for (int k = 0; k < 16; k++)
                {
                    var (x, y, z) = Around(i, 0.95 * rc, k * Math.PI / 8);
                    rim += f.RawHeightM(x, y, z) / 16;
                }
                // The floor: the lowest of the centre and a ring at 0.3 radii (a complex crater's central peak stands at the centre).
                for (int k = 0; k < 8; k++)
                {
                    var (x, y, z) = Around(i, 0.3 * rc, k * Math.PI / 4);
                    h = Math.Min(h, f.RawHeightM(x, y, z));
                }
                _t.Apply(RaysOnTop);
                string? why = null;
                if (!(h < plain - 0.5 * depth)) why = "floor " + h.ToString("F1", CultureInfo.InvariantCulture) + " not cut into the fill at " + plain.ToString("F1", CultureInfo.InvariantCulture);
                else if (!(h < rim)) why = "floor above its rim";
                if (f.CategoryAt(i.X, i.Y, i.Z) == BiomeCategory.Rays && Math.Abs(centre - plain) < 1 && Math.Abs(h - plain) < 1) why = "reads Rays buried flat under the fill";
                if (why != null) _t.Break(RaysOnTop, Label("fill over rayed crater at " + Dir(i)) + ": " + why);
            }

            /// <summary>A fill under a dune sea, against its twin without dune seas.</summary>
            public void UnderErg(in LandformInfo i)
            {
                _t.Add("probes.ergFill");
                double reach = i.RadiusM / _s.RadiusM, level = _v4.RawHeightM(i.X, i.Y, i.Z);
                TerrainField f = Probe(CensusProbes.Flood, i.X, i.Y, i.Z, Chord(1.5 * reach), level);
                TerrainField bare = Probe(CensusProbes.FloodNoDunes, i.X, i.Y, i.Z, Chord(1.5 * reach), level);
                General(f, "fill under dune sea at " + Dir(i));
                _t.Apply(DunesOnTop);
                for (int k = 0; k < 100; k++)
                {
                    var (x, y, z) = Around(i, 0.95 * reach * Math.Sqrt((k + 0.5) / 100), k * 2.399963229728653);
                    double h = f.RawHeightM(x, y, z), under = bare.RawHeightM(x, y, z);
                    if (h < under - Tol(under))
                    {
                        _t.Break(DunesOnTop, Label("fill under dune sea at " + Dir(i)) + ": dunes " + (h - under).ToString("F2", CultureInfo.InvariantCulture) + " m below the fill");
                        break;
                    }
                }
            }

            /// <summary>
            /// A fill and a plateau over a hot caldera, against their twins without volcanoes. Points inside another caldera
            /// (<paramref name="all"/>) are not checked: that one may be left in part, and glows in proportion across its disc.
            /// </summary>
            public void OverCaldera(double x, double y, double z, double rc, double dc, List<(double X, double Y, double Z, double Rc, double Dc)> all)
            {
                var (tx, ty, tz) = Tangent(x, y, z);
                var info = new LandformInfo(LandformKinds.LavaLakes, x, y, z, tx, ty, tz, rc * _s.RadiusM, rc * _s.RadiusM, dc, "caldera");
                double centre = _v4.RawHeightM(x, y, z);
                for (int p = 0; p < 2; p++)
                {
                    _t.Add(p == 0 ? "probes.calderaFill" : "probes.calderaPlateau");
                    double level = p == 0 ? centre + 2000 : centre + 1000 + dc;
                    int number = p == 0 ? CensusProbes.Flood : CensusProbes.Table, twinNumber = p == 0 ? CensusProbes.FloodNoVolcanoes : CensusProbes.TableNoVolcanoes;
                    double cap = p == 0 ? Chord(6 * rc) : Chord(4 * rc);
                    TerrainField f = Probe(number, x, y, z, cap, level), twin = Probe(twinNumber, x, y, z, cap, level);
                    string what = (p == 0 ? "fill" : "plateau") + " over hot caldera at " + Dir(info);
                    General(f, what);
                    // Buried: both fields flat at the level across the caldera and its rim (a caldera whose rim stands above the
                    // level is filled only part way, and glows in proportion to the depth left, as a lava lake re-forms on it).
                    bool buried = true;
                    var across = Inside(info, rc);
                    for (int k = 0; k < 16; k++) across.Add(Around(info, rc, k * Math.PI / 8));
                    foreach (var (px, py, pz) in across)
                    {
                        double a = f.RawHeightM(px, py, pz), b = twin.RawHeightM(px, py, pz), tol = 1e-6 * Math.Max(1, Math.Abs(level));
                        if (Math.Abs(a - level) > tol || Math.Abs(b - level) > tol) buried = false;
                    }
                    if (!buried) continue;
                    _t.Apply(CalderaGlow);
                    foreach (var (px, py, pz) in Inside(info, rc))
                    {
                        double a = f.RawHeightM(px, py, pz), b = twin.RawHeightM(px, py, pz);
                        if (Math.Abs(a - b) > Tol(b) || Math.Abs(a - level) > 1e-6 * Math.Max(1, Math.Abs(level))) continue; // not buried here
                        bool other = false;
                        foreach (var c in all)
                            if ((c.X != x || c.Y != y || c.Z != z) && Math.Sqrt(Math.Max(0, 2 - 2 * (px * c.X + py * c.Y + pz * c.Z))) < c.Rc) other = true;
                        if (other) continue;
                        // Glow only: today's volcano colour and Volcanoes biome are older units' marks, which the burying feature
                        // paints over with its own colour terms and claims (by rank); today's glow it cannot tell from the rest.
                        float ga = f.Sample(px, py, pz).Glow, gb = twin.Sample(px, py, pz).Glow;
                        if (GoldenSurfaces.Bits(ga) != GoldenSurfaces.Bits(gb))
                        {
                            _t.Break(CalderaGlow, Label(what) + ": buried, but glows " + ga.ToString("R", CultureInfo.InvariantCulture) + " against " +
                                                  gb.ToString("R", CultureInfo.InvariantCulture) + " without volcanoes");
                            break;
                        }
                    }
                }
            }

            /// <summary>True when the twin (lakes replaced) is flat at <paramref name="level"/> across the caldera and its rim.</summary>
            private static bool Flat(TerrainField twin, in LandformInfo i, double rc, double level)
            {
                foreach (var (x, y, z) in Inside(i, rc))
                    if (Math.Abs(twin.RawHeightM(x, y, z) - level) > 1e-9 * Math.Max(1, Math.Abs(level))) return false;
                for (int k = 0; k < 16; k++)
                {
                    var (x, y, z) = Around(i, rc, k * Math.PI / 8);
                    if (Math.Abs(twin.RawHeightM(x, y, z) - level) > 1e-9 * Math.Max(1, Math.Abs(level))) return false;
                }
                return true;
            }

            private static double Chord(double angle) => 2 * Math.Sin(0.5 * angle);

            private static string Dir(in LandformInfo i) =>
                "(" + i.X.ToString("F5", CultureInfo.InvariantCulture) + ", " + i.Y.ToString("F5", CultureInfo.InvariantCulture) + ", " +
                i.Z.ToString("F5", CultureInfo.InvariantCulture) + ")";
        }
    }

    /// <summary>
    /// The census's probe features (SF 970-984 in their own registry; never eligible, never rolled: the census puts their
    /// records on specs). Each adds one height term centred on its record's direction (values 0-2), with a cap chord
    /// (value 3), a level or factor (value 4) and an extra value (5).
    /// </summary>
    internal static class CensusProbes
    {
        public const int Trough = 970, Table = 971, TableNoLakes = 972, TableNoVolcanoes = 973, Flood = 974, FloodNoLakes = 975, FloodNoVolcanoes = 976,
            FloodNoRays = 977, FloodNoDunes = 978, Relax = 979, Tilt = 980, Bump = 981, Moat = 982, Shift = 983, RimPit = 984, RimCrater = 985,
            GrabenProbed = 986, GrabenWide = 987, TiltToward = 988, PopulationProbed = 989, PopulationWide = 990;

        public static readonly FeatureRegistry Registry = FeatureRegistry.Build(new[]
        {
            typeof(Trough970), typeof(Table971), typeof(TableNoLakes972), typeof(TableNoVolcanoes973), typeof(Flood974), typeof(FloodNoLakes975),
            typeof(FloodNoVolcanoes976), typeof(FloodNoRays977), typeof(FloodNoDunes978), typeof(Relax979), typeof(Tilt980), typeof(Bump981),
            typeof(Moat982), typeof(Shift983), typeof(RimPit984), typeof(RimCrater985), typeof(GrabenProbed986), typeof(GrabenWide987),
            typeof(TiltToward988), typeof(PopulationProbed989), typeof(PopulationWide990),
        });

        /// <summary>A probe record: a term centred on (x, y, z), its cap chord, its level or factor, and an extra value.</summary>
        public static FeatureRecord Record(int number, double x, double y, double z, double capChord, double value, double extra = 0) =>
            FeatureWriter.ForTest(number).Direction(x, y, z).Param(capChord).Param(value).Param(extra).ToRecord();

        /// <summary><paramref name="s"/> at version 5 composing <paramref name="records"/> from the census's registry.</summary>
        public static TerrainField Field(SurfaceSpec s, params FeatureRecord[] records) =>
            new TerrainField(PipelineSpecs.WithVersion(s, FeatureSet.FirstVersion, new FeatureSet(TermStubs.Character, new List<FeatureRecord>(records))), Registry);

        /// <summary>
        /// A graben's record (<see cref="GrabenProbed"/> or <see cref="GrabenWide"/>): its axis passes <paramref name="offset"/>
        /// radians from the landform's centre at <paramref name="turn"/>, square to the radius there; a cap
        /// <paramref name="reach"/> radians round that point, a floor <paramref name="half"/> radians either side of the axis.
        /// </summary>
        public static FeatureRecord Graben(in LandformInfo i, int number, double offset, double turn, double reach, double half, double floor)
        {
            var (qx, qy, qz) = CompositionCensus.Around(i, offset, turn);
            var (rx, ry, rz) = CompositionCensus.Around(i, 2 * offset, turn); // further out along the same radius
            double dx = rx - qx, dy = ry - qy, dz = rz - qz; // the radius at Q (outward)
            double ux = qy * dz - qz * dy, uy = qz * dx - qx * dz, uz = qx * dy - qy * dx; // Q × radius: the tangent at Q square to it
            double n = Math.Sqrt(ux * ux + uy * uy + uz * uz);
            return FeatureWriter.ForTest(number).Direction(qx, qy, qz).Param(Chord(reach)).Param(floor).Param(ux / n).Param(uy / n).Param(uz / n)
                .Param(half).ToRecord();
        }

        /// <summary>
        /// A tilt over a landform toward <paramref name="turn"/> (<see cref="TiltToward"/>): the ground there moves by
        /// <paramref name="amount"/> × the ring's share of the cap, the far side the other way.
        /// </summary>
        public static FeatureRecord TiltRecord(in LandformInfo i, double capAngle, double turn, double amount)
        {
            var (px, py, pz) = CompositionCensus.Around(i, 1e-3, turn);
            double tx = px - i.X, ty = py - i.Y, tz = pz - i.Z, n = Math.Sqrt(tx * tx + ty * ty + tz * tz);
            return FeatureWriter.ForTest(TiltToward).Direction(i.X, i.Y, i.Z).Param(Chord(capAngle)).Param(amount).Param(0).Param(tx / n).Param(ty / n).Param(tz / n)
                .ToRecord();
        }

        /// <summary>
        /// A crater population (<see cref="PopulationProbed"/> or <see cref="PopulationWide"/>): one term, no cap, each crater a
        /// centre, a radius (chord) and a depth.
        /// </summary>
        public static FeatureRecord Population(int number, IReadOnlyList<(double X, double Y, double Z, double R, double D)> craters)
        {
            FeatureWriter w = FeatureWriter.ForTest(number).Param(craters.Count);
            foreach (var c in craters) w.Direction(c.X, c.Y, c.Z).Param(c.R).Param(c.D);
            return w.ToRecord();
        }

        private static double Chord(double angle) => 2 * Math.Sin(0.5 * angle);

        private abstract class Probe : FeatureDef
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

            /// <summary>Chord distance from the centre over the cap's chord.</summary>
            protected double S(in FieldContext c)
            {
                double d = 2 - 2 * (c.X * X + c.Y * Y + c.Z * Z);
                return Math.Sqrt(d > 0 ? d : 0) / R;
            }

            public override void Probes(ICollection<(double X, double Y, double Z)> into) => into.Add((X, Y, Z));

            /// <summary>What the declared bounds imply (the pipeline culls by the cap): the census terms that can say more say it.</summary>
            public override HeightChange Change(in TermRegion region, double low, double high) => ChangeFromBounds(low, high);

            /// <summary>The least chord share of the cap from its centre over a region (a little less, for rounding).</summary>
            protected double NearestS(in TermRegion region) => region.NearestChord(X, Y, Z) / R;
        }

        /// <summary>min(h, v): flat at the floor within two thirds of the cap, rising above every height at its edge (a graben, a chasma).</summary>
        private sealed class TroughTerm : CapTerm
        {
            private readonly double _floor, _rise;

            public TroughTerm(FeatureRecord r, double rise) : base(r, Stage.Constructs, HeightBounds.Min(r[4], r[4] + rise))
            {
                _floor = r[4];
                _rise = rise;
            }

            public override double Apply(ref FieldContext c, double h)
            {
                double v = _floor + _rise * (1 - TermStubs.Smooth(3 * (1 - S(c))));
                return v < h ? v : h;
            }

            /// <summary>Down to its wall's height at the region's nearest point (the wall rises outward), from the highest height.</summary>
            public override HeightChange Change(in TermRegion region, double low, double high)
            {
                double v = _floor + _rise * (1 - TermStubs.Smooth(3 * (1 - NearestS(region))));
                return new HeightChange(Math.Min(0, v - high), 0);
            }
        }

        /// <summary>max(h, v): flat at the top within two thirds of the cap, below every height at its edge (a plateau, a shield).</summary>
        private sealed class TableTerm : CapTerm
        {
            private readonly double _top, _drop;

            public TableTerm(FeatureRecord r, double drop) : base(r, Stage.Constructs, HeightBounds.Max(r[4] - drop, r[4]))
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

        /// <summary>A fill to the level, weight 1 within 0.7 of the cap (a mare, a lava plain).</summary>
        private sealed class FloodTerm : CapTerm
        {
            private readonly double _level;

            public FloodTerm(FeatureRecord r) : base(r, Stage.Fills, HeightBounds.Fill(r[4], r[4])) => _level = r[4];

            public override double Apply(ref FieldContext c, double h)
            {
                double s = S(c), w = TermStubs.Smooth(2 * (1 - s * s));
                return w <= 0 ? h : h + w * (_level - h);
            }
        }

        /// <summary>h × k within two thirds of the cap, blending to h at its edge (relaxation).</summary>
        private sealed class RelaxTerm : CapTerm
        {
            private readonly double _k;

            public RelaxTerm(FeatureRecord r) : base(r, Stage.Overprints, HeightBounds.Scale(Math.Min(1, r[4]), Math.Max(1, r[4]))) => _k = r[4];

            public override double Apply(ref FieldContext c, double h)
            {
                double w = TermStubs.Smooth(3 * (1 - S(c)));
                return h * (1 - w + w * _k);
            }
        }

        /// <summary>h + A × (the tangent coordinate over the cap), tapered to 0 at the edge: one side up, the other down.</summary>
        private sealed class TiltTerm : CapTerm
        {
            private readonly double _a, _tx, _ty, _tz;

            public TiltTerm(FeatureRecord r) : base(r, Stage.Constructs, HeightBounds.Add(-Math.Abs(r[4]), Math.Abs(r[4])))
            {
                _a = r[4];
                (_tx, _ty, _tz) = CompositionCensus.Tangent(X, Y, Z);
            }

            public override double Apply(ref FieldContext c, double h)
            {
                double t = (c.X * _tx + c.Y * _ty + c.Z * _tz) / R;
                if (t > 1) t = 1;
                else if (t < -1) t = -1;
                return h + _a * t * TermStubs.Smooth(3 * (1 - S(c)));
            }
        }

        /// <summary>h + A, flat within two thirds of the cap, tapering to 0 at its edge (a bump, or a pit for A &lt; 0).</summary>
        private sealed class BumpTerm : CapTerm
        {
            private readonly double _a;

            public BumpTerm(FeatureRecord r) : base(r, Stage.Constructs, HeightBounds.Add(Math.Min(0, r[4]), Math.Max(0, r[4]))) => _a = r[4];

            public override double Apply(ref FieldContext c, double h) => h + _a * TermStubs.Smooth(3 * (1 - S(c)));
        }

        /// <summary>h − D × a ring (1 − u²)² centred at value 5 of the cap's chord, a fifth of the cap wide on each side.</summary>
        private sealed class MoatTerm : CapTerm
        {
            private readonly double _d, _at;

            public MoatTerm(FeatureRecord r) : base(r, Stage.Constructs, HeightBounds.Add(-Math.Abs(r[4]), 0))
            {
                _d = Math.Abs(r[4]);
                _at = r[5];
            }

            public override double Apply(ref FieldContext c, double h)
            {
                double u = (S(c) - _at) / 0.2;
                if (u <= -1 || u >= 1) return h;
                double ring = (1 - u * u) * (1 - u * u);
                return h - _d * ring;
            }
        }

        /// <summary>h + v everywhere (a base term).</summary>
        private sealed class ShiftTerm : HeightTerm
        {
            private readonly double _v;

            public ShiftTerm(double v) : base(Stage.Base, HeightBounds.Add(v, v)) => _v = v;

            public override double Apply(ref FieldContext c, double h) => h + _v;

            /// <summary>Exactly v everywhere.</summary>
            public override HeightChange Change(in TermRegion region, double low, double high) => new HeightChange(_v, _v);
        }

        /// <summary>
        /// min(h, v) in a cap with no probe: flat at the floor within two thirds of the cap, rising above every height at its
        /// edge (the review's pit, a pit crater, a collapse pit on a rim).
        /// </summary>
        private sealed class PitTerm : HeightTerm
        {
            private readonly double _x, _y, _z, _r, _floor, _rise;

            public PitTerm(FeatureRecord r, double rise) : base(Stage.Constructs, HeightBounds.Min(r[4], r[4] + rise))
            {
                _x = r[0];
                _y = r[1];
                _z = r[2];
                _r = r[3];
                SetCap(_x, _y, _z, 1 - 0.5 * _r * _r);
                _floor = r[4];
                _rise = rise;
            }

            public override double Apply(ref FieldContext c, double h)
            {
                double d = 2 - 2 * (c.X * _x + c.Y * _y + c.Z * _z);
                double v = _floor + _rise * (1 - TermStubs.Smooth(3 * (1 - Math.Sqrt(d > 0 ? d : 0) / _r)));
                return v < h ? v : h;
            }

            /// <summary>Down to its wall's height at the region's nearest point, from the highest height.</summary>
            public override HeightChange Change(in TermRegion region, double low, double high)
            {
                double s = region.NearestChord(_x, _y, _z) / _r;
                double v = _floor + _rise * (1 - TermStubs.Smooth(3 * (1 - s)));
                return new HeightChange(Math.Min(0, v - high), 0);
            }
        }

        /// <summary>
        /// h + D × a crater profile in a cap with no probe (a stage-3 impact on the rim): a bowl (s² − 1) inside its radius (the
        /// cap's chord over 1.3), a raised rim a quarter of the depth high outside it, back to h at the cap's edge.
        /// </summary>
        private sealed class CraterTerm : HeightTerm
        {
            private readonly double _x, _y, _z, _r, _d;

            public CraterTerm(FeatureRecord r) : base(Stage.Craters, HeightBounds.Add(-Math.Abs(r[4]), 0.25 * Math.Abs(r[4])))
            {
                _x = r[0];
                _y = r[1];
                _z = r[2];
                _r = r[3] / 1.3;
                _d = Math.Abs(r[4]);
                SetCap(_x, _y, _z, 1 - 0.5 * r[3] * r[3]);
            }

            public override double Apply(ref FieldContext c, double h)
            {
                double d = 2 - 2 * (c.X * _x + c.Y * _y + c.Z * _z), s = Math.Sqrt(d > 0 ? d : 0) / _r;
                if (s < 1) return h + _d * (s * s - 1);
                double u = (s - 1) / 0.3;
                return u < 1 ? h + 0.25 * _d * (1 - u * u) * (1 - u * u) : h;
            }

            /// <summary>Its bowl down to s² - 1 at the region's nearest point where the region reaches inside the rim; its rim up to a quarter of the depth.</summary>
            public override HeightChange Change(in TermRegion region, double low, double high)
            {
                double s = region.NearestChord(_x, _y, _z) / _r;
                if (s >= 1.3) return HeightChange.None;
                return new HeightChange(s < 1 ? _d * (s <= 0 ? -1 : s * s - 1) : 0, 0.25 * _d);
            }
        }

        /// <summary>
        /// min(h, v) along a great circle (a graben, a chasma): flat at the floor within the half-width of the axis (value 8),
        /// walls rising above every height at twice it, ending within two thirds of the cap. The axis runs through the cap's
        /// centre Q along the tangent U (values 5-7). With probes along the axis every half-width (<paramref name="probed"/>), or
        /// none: the levels follow its declared change either way.
        /// </summary>
        private sealed class GrabenTerm : HeightTerm
        {
            private readonly double _qx, _qy, _qz, _ux, _uy, _uz, _nx, _ny, _nz, _r, _half, _floor, _rise;
            private readonly bool _probed;

            public GrabenTerm(FeatureRecord r, double rise, bool probed) : base(Stage.Constructs, HeightBounds.Min(r[4], r[4] + rise))
            {
                _qx = r[0];
                _qy = r[1];
                _qz = r[2];
                _r = r[3];
                _floor = r[4];
                _ux = r[5];
                _uy = r[6];
                _uz = r[7];
                _half = r[8];
                _rise = rise;
                _probed = probed;
                _nx = _qy * _uz - _qz * _uy;
                _ny = _qz * _ux - _qx * _uz;
                _nz = _qx * _uy - _qy * _ux;
                SetCap(_qx, _qy, _qz, 1 - 0.5 * _r * _r);
            }

            public override double Apply(ref FieldContext c, double h)
            {
                double across = c.X * _nx + c.Y * _ny + c.Z * _nz;
                if (across < 0) across = -across;
                double d = 2 - 2 * (c.X * _qx + c.Y * _qy + c.Z * _qz), s = Math.Sqrt(d > 0 ? d : 0) / _r;
                double wall = Math.Max(TermStubs.Smooth(across / _half - 1), TermStubs.Smooth(3 * s - 2));
                double v = _floor + _rise * wall;
                return v < h ? v : h;
            }

            /// <summary>
            /// Down to its walls' least height over the region, from the highest height: the region's nearest point to the cap's
            /// centre, and its least distance from the axis's great circle (the centre's, less the region's outer chord).
            /// </summary>
            public override HeightChange Change(in TermRegion region, double low, double high)
            {
                double s = region.NearestChord(_qx, _qy, _qz) / _r;
                double across = Math.Abs(region.X * _nx + region.Y * _ny + region.Z * _nz) - TermRegion.Chord(region.Outer) - 1e-9;
                double wall = Math.Max(TermStubs.Smooth(Math.Max(0, across) / _half - 1), TermStubs.Smooth(3 * s - 2));
                return new HeightChange(Math.Min(0, _floor + _rise * wall - high), 0);
            }

            public override void Probes(ICollection<(double X, double Y, double Z)> into)
            {
                if (!_probed) return;
                int n = (int)Math.Ceiling(2.0 / 3.0 * _r / _half);
                for (int k = -n; k <= n; k++)
                {
                    double t = k * _half, ct = Math.Cos(t), st = Math.Sin(t);
                    double x = ct * _qx + st * _ux, y = ct * _qy + st * _uy, z = ct * _qz + st * _uz, l = Math.Sqrt(x * x + y * y + z * z);
                    into.Add((x / l, y / l, z / l));
                }
            }
        }

        /// <summary>
        /// h + A × t × w along a given tangent (values 5-7): t the distance along it over the cap's chord (clamped to ±1), w 1
        /// within two thirds of the cap, 0 at its edge (a broad tilt toward the rim's lowest point, or away from it).
        /// </summary>
        private sealed class TiltTowardTerm : CapTerm
        {
            private readonly double _a, _tx, _ty, _tz;

            public TiltTowardTerm(FeatureRecord r) : base(r, Stage.Constructs, HeightBounds.Add(-Math.Abs(r[4]), Math.Abs(r[4])))
            {
                _a = r[4];
                _tx = r[6];
                _ty = r[7];
                _tz = r[8];
            }

            public override double Apply(ref FieldContext c, double h)
            {
                double t = (c.X * _tx + c.Y * _ty + c.Z * _tz) / R;
                if (t > 1) t = 1;
                else if (t < -1) t = -1;
                return h + _a * t * TermStubs.Smooth(3 * (1 - S(c)));
            }
        }

        /// <summary>
        /// A stage-3 crater population: no cap, craters (value 0 the count, then a centre, a radius as a chord and a depth
        /// each) of the <see cref="CraterTerm"/> profile. With probes at the crater centres (<paramref name="probed"/>), or none:
        /// the levels follow its declared change either way.
        /// </summary>
        private sealed class PopulationTerm : HeightTerm
        {
            private readonly double[] _x, _y, _z, _r, _d;
            private readonly bool _probed;

            public PopulationTerm(FeatureRecord r, bool probed) : base(Stage.Craters, DeclaredBounds(r))
            {
                int n = (int)r[0];
                _x = new double[n];
                _y = new double[n];
                _z = new double[n];
                _r = new double[n];
                _d = new double[n];
                for (int k = 0; k < n; k++)
                {
                    _x[k] = r[1 + 5 * k];
                    _y[k] = r[2 + 5 * k];
                    _z[k] = r[3 + 5 * k];
                    _r[k] = r[4 + 5 * k];
                    _d[k] = Math.Abs(r[5 + 5 * k]);
                }
                _probed = probed;
            }

            private static HeightBounds DeclaredBounds(FeatureRecord r)
            {
                double d = 0;
                for (int k = 0; k < (int)r[0]; k++) d = Math.Max(d, Math.Abs(r[5 + 5 * k]));
                return HeightBounds.Add(-d, 0.25 * d);
            }

            /// <summary>
            /// Per crater the region reaches (culled by its nearest point, so a narrow bowl between any readings counts): its bowl
            /// down to s² - 1 of its depth there, its rim up to a quarter of it. The deepest bowl and the highest rim add.
            /// </summary>
            public override HeightChange Change(in TermRegion region, double low, double high)
            {
                double deepest = 0, highest = 0;
                for (int k = 0; k < _x.Length; k++)
                {
                    double s = region.NearestChord(_x[k], _y[k], _z[k]) / (_r[k] / 1.3);
                    if (s >= 1.3) continue;
                    if (s < 1) deepest = Math.Min(deepest, _d[k] * (s <= 0 ? -1 : s * s - 1));
                    highest = Math.Max(highest, 0.25 * _d[k]);
                }
                return new HeightChange(deepest, highest);
            }

            public override double Apply(ref FieldContext c, double h)
            {
                double deepest = 0, highest = 0;
                for (int k = 0; k < _x.Length; k++)
                {
                    double d = 2 - 2 * (c.X * _x[k] + c.Y * _y[k] + c.Z * _z[k]);
                    if (d >= _r[k] * _r[k]) continue;
                    double s = Math.Sqrt(d > 0 ? d : 0) / (_r[k] / 1.3), v;
                    if (s < 1) v = _d[k] * (s * s - 1);
                    else
                    {
                        double u = (s - 1) / 0.3;
                        v = u < 1 ? 0.25 * _d[k] * (1 - u * u) * (1 - u * u) : 0;
                    }
                    if (v < deepest) deepest = v;
                    if (v > highest) highest = v;
                }
                return h + deepest + highest;
            }

            public override void Probes(ICollection<(double X, double Y, double Z)> into)
            {
                if (!_probed) return;
                for (int k = 0; k < _x.Length; k++) into.Add((_x[k], _y[k], _z[k]));
            }
        }

        [Feature(988, "Census tilt toward a turn", Stage = Stage.Constructs)]
        private sealed class TiltToward988 : Probe
        {
            public override void Compose(FeatureRecord record, ComposeContext context) => context.Add(new TiltTowardTerm(record));
        }

        [Feature(989, "Census crater population (probes)", Stage = Stage.Craters)]
        private sealed class PopulationProbed989 : Probe
        {
            public override void Compose(FeatureRecord record, ComposeContext context) => context.Add(new PopulationTerm(record, probed: true));
        }

        [Feature(990, "Census crater population (no probes)", Stage = Stage.Craters)]
        private sealed class PopulationWide990 : Probe
        {
            public override void Compose(FeatureRecord record, ComposeContext context) => context.Add(new PopulationTerm(record, probed: false));
        }

        [Feature(984, "Census rim pit (no probe)", Stage = Stage.Constructs)]
        private sealed class RimPit984 : Probe
        {
            public override void Compose(FeatureRecord record, ComposeContext context) => context.Add(new PitTerm(record, context.LegacyRawMaxM - record[4] + 1));
        }

        [Feature(985, "Census rim crater (no probe)", Stage = Stage.Craters)]
        private sealed class RimCrater985 : Probe
        {
            public override void Compose(FeatureRecord record, ComposeContext context) => context.Add(new CraterTerm(record));
        }

        [Feature(986, "Census graben (probes along its axis)", Stage = Stage.Constructs)]
        private sealed class GrabenProbed986 : Probe
        {
            public override void Compose(FeatureRecord record, ComposeContext context) =>
                context.Add(new GrabenTerm(record, context.LegacyRawMaxM - record[4] + 1, probed: true));
        }

        [Feature(987, "Census graben (no probes)", Stage = Stage.Constructs)]
        private sealed class GrabenWide987 : Probe
        {
            public override void Compose(FeatureRecord record, ComposeContext context) =>
                context.Add(new GrabenTerm(record, context.LegacyRawMaxM - record[4] + 1, probed: false));
        }

        [Feature(970, "Census trough", Stage = Stage.Constructs)]
        private sealed class Trough970 : Probe
        {
            public override void Compose(FeatureRecord record, ComposeContext context) => context.Add(new TroughTerm(record, context.LegacyRawMaxM - record[4] + 1));
        }

        [Feature(971, "Census plateau", Stage = Stage.Constructs)]
        private sealed class Table971 : Probe
        {
            public override void Compose(FeatureRecord record, ComposeContext context) => context.Add(new TableTerm(record, record[4] - context.LegacyRawMinM + 1));
        }

        [Feature(972, "Census plateau without lava lakes", Stage = Stage.Constructs, Replaces = Legacy.LavaLakes)]
        private sealed class TableNoLakes972 : Probe
        {
            public override void Compose(FeatureRecord record, ComposeContext context) => context.Add(new TableTerm(record, record[4] - context.LegacyRawMinM + 1));
        }

        [Feature(973, "Census plateau without volcanoes", Stage = Stage.Constructs, Replaces = Legacy.Volcanoes)]
        private sealed class TableNoVolcanoes973 : Probe
        {
            public override void Compose(FeatureRecord record, ComposeContext context) => context.Add(new TableTerm(record, record[4] - context.LegacyRawMinM + 1));
        }

        [Feature(974, "Census fill", Stage = Stage.Fills)]
        private sealed class Flood974 : Probe
        {
            public override void Compose(FeatureRecord record, ComposeContext context) => context.Add(new FloodTerm(record));
        }

        [Feature(975, "Census fill without lava lakes", Stage = Stage.Fills, Replaces = Legacy.LavaLakes)]
        private sealed class FloodNoLakes975 : Probe
        {
            public override void Compose(FeatureRecord record, ComposeContext context) => context.Add(new FloodTerm(record));
        }

        [Feature(976, "Census fill without volcanoes", Stage = Stage.Fills, Replaces = Legacy.Volcanoes)]
        private sealed class FloodNoVolcanoes976 : Probe
        {
            public override void Compose(FeatureRecord record, ComposeContext context) => context.Add(new FloodTerm(record));
        }

        [Feature(977, "Census fill without rayed craters", Stage = Stage.Fills, Replaces = Legacy.RayedCraters)]
        private sealed class FloodNoRays977 : Probe
        {
            public override void Compose(FeatureRecord record, ComposeContext context) => context.Add(new FloodTerm(record));
        }

        [Feature(978, "Census fill without dune seas", Stage = Stage.Fills, Replaces = Legacy.DuneSeas)]
        private sealed class FloodNoDunes978 : Probe
        {
            public override void Compose(FeatureRecord record, ComposeContext context) => context.Add(new FloodTerm(record));
        }

        [Feature(979, "Census relaxation", Stage = Stage.Overprints)]
        private sealed class Relax979 : Probe
        {
            public override void Compose(FeatureRecord record, ComposeContext context) => context.Add(new RelaxTerm(record));
        }

        [Feature(980, "Census tilt", Stage = Stage.Constructs)]
        private sealed class Tilt980 : Probe
        {
            public override void Compose(FeatureRecord record, ComposeContext context) => context.Add(new TiltTerm(record));
        }

        [Feature(981, "Census bump", Stage = Stage.Constructs)]
        private sealed class Bump981 : Probe
        {
            public override void Compose(FeatureRecord record, ComposeContext context) => context.Add(new BumpTerm(record));
        }

        [Feature(982, "Census moat", Stage = Stage.Constructs)]
        private sealed class Moat982 : Probe
        {
            public override void Compose(FeatureRecord record, ComposeContext context) => context.Add(new MoatTerm(record));
        }

        [Feature(983, "Census shift", Stage = Stage.Base)]
        private sealed class Shift983 : Probe
        {
            public override void Compose(FeatureRecord record, ComposeContext context) => context.Add(new ShiftTerm(record[4]));
        }
    }
}
