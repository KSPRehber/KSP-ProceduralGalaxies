using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Noise;
using ProceduralGalaxies.Core.Surface.Composition;
using ProceduralGalaxies.Core.Surface.Features;

namespace ProceduralGalaxies.Core.Surface
{
    /// <summary>
    /// The composition pipeline's side of the field (surface features plan SFD5 and SFD8, wave 0 unit W6). A spec of surface
    /// version 5 or later gets a <see cref="TerrainPipeline"/> at construction and is evaluated here: today's terms in
    /// today's order, each skipped when a selected feature replaces it, with the features' terms run between them stage by
    /// stage. Versions 1-4 never get a pipeline, so <see cref="Raw"/> and <see cref="Evaluate"/> run today's code for them,
    /// bit for bit (one flag test each). A version-5 field with nothing composed runs today's code too, and one whose
    /// features only colour runs today's <see cref="Raw"/>; with identity terms at every hook the composed path evaluates
    /// exactly as version 4 (tests). Today's younger landforms (dunes, vents, rayed craters, lava lakes) are the youngest
    /// units on a body and run after every feature height term, on the composed ground; their absolute levels (lava lakes,
    /// rayed craters' pre-impact level) are read from it (<see cref="FollowLevels"/>), and their colours are painted over the
    /// features' stage 2-4 colours.
    /// </summary>
    public sealed partial class TerrainField
    {
        /// <summary>The composed terms; null before version 5.</summary>
        private readonly TerrainPipeline? _pipe;

        /// <summary>
        /// Heights go through the pipeline: something composed can move one (a height or substrate term, a site lookup, a
        /// replaced legacy height term). Otherwise <see cref="Raw"/> runs today's code, which then computes the same heights.
        /// </summary>
        private readonly bool _pipeRaw;

        /// <summary>
        /// Samples go through the pipeline: anything at all was composed or replaced. A version-5 field with nothing composed
        /// runs today's code everywhere, so an empty pipeline costs one test per call.
        /// </summary>
        private readonly bool _pipeEval;

        /// <summary>The composed terms of a version-5-or-later surface (null before): counts, site sets, probes, problems.</summary>
        public TerrainPipeline? Pipeline => _pipe;

        /// <summary>Why the composition is incomplete: empty when every selected feature composed cleanly (and before version 5).</summary>
        public IReadOnlyList<string> CompositionProblems => _pipe != null ? _pipe.Problems : Array.Empty<string>();

        /// <summary>The raw height (before the sea-level offset and the bounds clamp): tests check the raw bounds with it.</summary>
        internal double RawHeightM(double x, double y, double z) => _pipeRaw ? RawPipe(x, y, z, out _) : Raw(x, y, z, out _);

        /// <summary>The biome category at a direction before the name lookup (tests: claims and replacements).</summary>
        internal BiomeCategory CategoryAt(double x, double y, double z)
        {
            EvaluateAny(x, y, z, out BiomeCategory cat, false, out _);
            return cat;
        }

        /// <summary>
        /// Today's <see cref="Evaluate"/> or the composed one. The hot callers (<see cref="Sample(double, double, double)"/>)
        /// test the flag themselves, so a composed sample never enters today's frame (Mono zeroes every local of a method in
        /// its prologue, <see cref="Marks"/> included, before the first test could branch away).
        /// </summary>
        private SurfaceSample EvaluateAny(double x, double y, double z, out BiomeCategory cat, bool wantMaterial, out GroundMaterial material) =>
            _pipeEval ? EvaluatePipe(x, y, z, out cat, wantMaterial, out material) : Evaluate(x, y, z, out cat, wantMaterial, out material);

        /// <summary>The raw height through a fresh, zeroed context instead of the thread's (tests: the slot reads as a zeroed context).</summary>
        internal double RawHeightFresh(double x, double y, double z) => _pipeRaw ? RawFresh(_pipe!, x, y, z, out _) : Raw(x, y, z, out _);

        /// <summary>A sample through a fresh, zeroed context instead of the thread's (tests).</summary>
        internal SurfaceSample SampleFresh(double x, double y, double z, out GroundMaterial material)
        {
            SurfaceSample r = _pipeEval ? EvaluateFresh(x, y, z, out BiomeCategory cat, true, out material) : Evaluate(x, y, z, out cat, true, out material);
            r.Biome = BiomeIndex(cat, r.A);
            return r;
        }

        /// <summary>Today's continent value at a direction (composition helpers).</summary>
        internal double ContinentValueAt(double x, double y, double z) => ContinentAt(x, y, z);

        /// <summary>Today's volcanoes: centre, caldera radius (radians) and caldera depth (raw metres), in placement order (tests, the census).</summary>
        internal IEnumerable<(double X, double Y, double Z, double Rc, double Dc)> Calderas()
        {
            foreach (Dome v in _volcanoes) yield return (v.X, v.Y, v.Z, v.Rc, v.Dc);
        }

        /// <summary>Lava and sulfur worlds: every summit caldera glows (tests, the census).</summary>
        internal bool HotCalderas => _hotCalderas;

        /// <summary>Today's raw height at a direction, every legacy term, no feature terms (composition only: the pipeline is not set yet).</summary>
        internal double LegacyRawHeightAt(double x, double y, double z)
        {
            if (_pipe != null) throw new InvalidOperationException("today's height is only available while features compose");
            return Raw(x, y, z, out _);
        }

        /// <summary>Today's raw bound (composition only: the pipeline is not set yet, so the properties give today's).</summary>
        internal double LegacyRawBound(bool max)
        {
            if (_pipe != null) throw new InvalidOperationException("today's bounds are only available while features compose");
            return max ? RawMaxM : RawMinM;
        }

        /// <summary>
        /// Composes the spec's features (version 5 and later) and sets the pipeline's raw bounds; <paramref name="raw"/> and
        /// <paramref name="eval"/> say whether heights and samples then go through it. Runs before the biome list. While it
        /// runs the field is still today's (no pipeline set), which the composition helpers rely on.
        /// </summary>
        private TerrainPipeline? ComposePipeline(SurfaceSpec spec, FeatureRegistry? registry, out bool raw, out bool eval)
        {
            raw = eval = false;
            if (spec.Version < FeatureSet.FirstVersion) return null;
            TerrainPipeline p = TerrainPipeline.Compose(this, spec, registry ?? FeatureRegistry.Default);
            raw = p.MovesHeights;
            eval = p.Active;
            DropReplacedLakes(p);
            if (p.MovesGround) FollowLevels(p);
            // _pipe is still null here, so RawMinM and RawMaxM are today's bounds: kept, bit for bit, when no height term was
            // added and no legacy height term replaced (substrate terms keep the continent value in [-1, 1], which they assume).
            if (!p.HasHeights && (p.Replaced & TerrainPipeline.HeightTerms) == 0) p.SetRawBounds(RawMinM, RawMaxM);
            else
            {
                ComposedBounds(p, out double lo, out double hi);
                p.SetRawBounds(lo, hi);
            }
            return p;
        }

        /// <summary>Whether category <paramref name="c"/> gets a biome name: today's rule, or a biome term claims it and the sample found it.</summary>
        private bool Listed(SurfaceSpec spec, BiomeCategory c) =>
            Has(spec, c) || (_pipe != null && (spec.BiomeMask & (1 << (int)c)) != 0 && _pipe.Claims(c));

        // ---- levels ----

        /// <summary>
        /// A lake held under its rim to less than this above the lowest point of its floor (a caldera buried to its rim) holds
        /// no lava at all: it is removed. Far above rounding (heights carry about 1e-11 m of it), far below a visible lake.
        /// </summary>
        private const double DrainedM = 0.001;

        /// <summary>
        /// Fixed points on a caldera's rim (one caldera radius out): the calderas' share left is read at them, and so is a lake's
        /// rim, with the points where the terms reach the ring and its refined lows (<see cref="RimRing"/>).
        /// </summary>
        private const int RimPoints = 16;

        /// <summary>
        /// Per volcano, the share of its caldera left on the composed ground (0-1; <see cref="FollowLevels"/>), or null when
        /// every caldera is whole (nothing composed, or nothing that moves the ground under them): a buried hot caldera then
        /// glows, darkens and walls only in proportion (<see cref="CalderaMark"/>). Set once, in the constructor.
        /// </summary>
        private double[]? _calderaLeft;

        /// <summary>
        /// One caldera read on one ground: its floor (the mean of its centre and six points halfway to the wall, as placed), the
        /// lowest of those, its rim (<see cref="RimPoints"/> points one caldera radius out: lowest, highest, mean; a lake's
        /// lowest and highest then also over its <see cref="RimRing"/>), and its relief (highest less lowest of the fixed points).
        /// </summary>
        private struct CalderaGround
        {
            public double Floor, Lowest, RimLow, RimHigh, RimMean, Top, Bottom;
        }

        /// <summary>
        /// How much of a caldera is left, 0-1: its depth (the rim's mean over the floor's) now against today's, where today's is
        /// a depression, and its relief against today's. 1 where both are at least today's (identity terms, a constant shift), 0
        /// where the ground across it is flat (buried to its rim, by a plateau, a fill or a flood; within <see cref="DrainedM"/>,
        /// so the rounding of a fill to its level leaves nothing).
        /// </summary>
        private static double DepthLeft(in CalderaGround now, in CalderaGround today)
        {
            double depth = now.RimMean - now.Floor, depthToday = today.RimMean - today.Floor;
            double relief = now.Top - now.Bottom, reliefToday = today.Top - today.Bottom;
            double left = depthToday <= 0 || depth >= depthToday ? 1 : depth <= DrainedM ? 0 : depth / depthToday;
            if (relief < reliefToday) left = relief <= DrainedM ? 0 : Math.Min(left, relief / reliefToday);
            return left;
        }

        /// <summary>
        /// <see cref="DepthLeft"/>, and how much of today's rim relief is left (the highest less the lowest rim point against
        /// today's): a rim cut flat (a trough or graben across the caldera, a plain lapping over it) keeps none.
        /// </summary>
        private static double RimLeft(in CalderaGround now, in CalderaGround today)
        {
            double left = DepthLeft(now, today), spread = now.RimHigh - now.RimLow, spreadToday = today.RimHigh - today.RimLow;
            if (spread < spreadToday) left = spread <= DrainedM ? 0 : Math.Min(left, spread / spreadToday);
            return left;
        }

        /// <summary>Points read per caldera: seven on its floor, then <see cref="RimPoints"/> on its rim.</summary>
        private const int CalderaPointCount = 7 + RimPoints;

        /// <summary>
        /// Volcano <paramref name="v"/>'s caldera points into <paramref name="into"/> from <paramref name="at"/>: its centre and
        /// six points halfway to the wall (as the lakes' floors are placed), then <see cref="RimPoints"/> one caldera radius out.
        /// </summary>
        private static void CalderaPoints(in Dome v, double[] into, int at)
        {
            Perpendicular(v.X, v.Y, v.Z, 0.31, 0.83, 0.47, out double e1x, out double e1y, out double e1z);
            double e2x = v.Y * e1z - v.Z * e1y, e2y = v.Z * e1x - v.X * e1z, e2z = v.X * e1y - v.Y * e1x;
            into[at] = v.X;
            into[at + 1] = v.Y;
            into[at + 2] = v.Z;
            int o = at + 3;
            for (int j = 0; j < 6 + RimPoints; j++, o += 3)
            {
                bool floor = j < 6;
                double a = floor ? j * DetMath.TwoPi / 6 : (j - 6) * DetMath.TwoPi / RimPoints, ca = DetMath.Cos(a), sa = DetMath.Sin(a);
                double r = floor ? 0.5 * v.Rc : v.Rc, cr = DetMath.Cos(r), sr = DetMath.Sin(r);
                into[o] = cr * v.X + sr * (ca * e1x + sa * e2x);
                into[o + 1] = cr * v.Y + sr * (ca * e1y + sa * e2y);
                into[o + 2] = cr * v.Z + sr * (ca * e1z + sa * e2z);
            }
        }

        /// <summary>
        /// The caldera whose points start at <paramref name="at"/> (<see cref="CalderaPoints"/>) read on ground <paramref name="g"/>;
        /// the heights of its <see cref="RimPoints"/> rim points into <paramref name="rim"/> from <paramref name="rimAt"/> when given.
        /// </summary>
        private CalderaGround ReadCaldera(TerrainPipeline g, double[] pts, int at, double[]? rim = null, int rimAt = 0)
        {
            var r = new CalderaGround();
            r.Floor = r.Lowest = r.Top = r.Bottom = RawFresh(g, pts[at], pts[at + 1], pts[at + 2], out _);
            r.RimLow = double.PositiveInfinity;
            r.RimHigh = double.NegativeInfinity;
            double sum = 0;
            for (int j = 1; j < CalderaPointCount; j++)
            {
                int o = at + 3 * j;
                double h = RawFresh(g, pts[o], pts[o + 1], pts[o + 2], out _);
                Span(h, ref r.Bottom, ref r.Top);
                if (j < 7)
                {
                    r.Floor += h;
                    if (h < r.Lowest) r.Lowest = h;
                }
                else
                {
                    Span(h, ref r.RimLow, ref r.RimHigh);
                    sum += h;
                    if (rim != null) rim[rimAt + j - 7] = h;
                }
            }
            r.Floor /= 7;
            r.RimMean = sum / RimPoints;
            return r;
        }

        /// <summary>
        /// Turns all round a lake's caldera ring at which the composed ground is read to seed the search for its lowest point
        /// (a multiple of <see cref="RimPoints"/>: the fixed rim points are among them).
        /// </summary>
        private const int RimSeeds = 96;

        /// <summary>
        /// How many of the lowest valleys along the ring are refined; how many readings (and at least how many seed spacings)
        /// either side bracket each; the points and levels of the uniform scans that start each refinement, and the
        /// golden-section steps that end it (the bracket, about a quarter of a caldera radius of arc, narrows to a few
        /// millionths of one).
        /// </summary>
        private const int RimRefined = 4, RimBracket = 2, RimScan = 7, RimScanLevels = 2, RimSteps = 18;

        /// <summary>At most this many turns per term on one ring (its arc at half its feature width), so no term can stall a load.</summary>
        private const int RimTurnsPerTerm = 256;

        /// <summary>
        /// A lava lake's caldera rim, read where the lava would spill (surface features W6; review: a narrow pit or graben across
        /// the rim between the sixteen fixed rim points left lava standing up to 4.7 km above the gap). Every channel out of the
        /// caldera crosses the ring one caldera radius out, so the lowest point of that ring bounds the spill level from below:
        /// a lake held under it never stands above a breach. The ring is read where the composed ground can differ from
        /// today's in ways the fixed points miss, from the height terms themselves (plan: "bounds and probes from terms"):
        /// <list type="bullet">
        /// <item>the turn nearest each term's cap centre (a radially symmetric pit, crater or dome is lowest or highest along
        /// the ring there), and the arc of the ring its cap covers at half the term's <see cref="HeightTerm.FeatureWidth"/>
        /// (by default its cap's radius; a term without a cap declares a width or is left to the seeds);</item>
        /// <item>the turns of its probes within two caldera radii (<see cref="HeightTerm.ProbesNear"/>: a pit's floor, points
        /// along a graben's axis);</item>
        /// <item>the same for each of today's rayed craters on the ring, whose pre-impact levels follow the composed ground.</item>
        /// </list>
        /// Those turns are read on both grounds (today's and the composed one). The composed ground is also read at
        /// <see cref="RimSeeds"/> turns all round; the <see cref="RimRefined"/> lowest valleys of everything read on it (a flat
        /// floor read at many turns is one valley) are refined between the second readings either side, at least two seed
        /// spacings: two uniform scans, then a golden-section search (so a valley beside the seed's, the foot of a pit's wall
        /// and a notch narrower than the spacing are found to within centimetres); today's ground is read at each refined turn
        /// too. The lake's rim low and high on each ground are then taken over the fixed points, the term turns and the refined
        /// turns, the same directions on both: with identity terms every reading is today's, bit for bit, and so is every
        /// level. The turns depend on the terms only; every reading is a pure function of direction, so the result is the same
        /// on every runtime and thread. About 240 readings per lake (up to about 500 where terms crowd the ring), at
        /// construction only, and only when something composed moves the ground (<see cref="TerrainPipeline.MovesGround"/>).
        /// A lake that already stood above its rim's highest point read today keeps that excess only where the rim did not
        /// move (<see cref="MostMoved"/>).
        /// </summary>
        private sealed class RimRing
        {
            private readonly TerrainField _f;
            private readonly double _x, _y, _z, _e1x, _e1y, _e1z, _e2x, _e2y, _e2z, _cr, _sr;
            /// <summary>Turns read on both grounds (sorted): where the terms reach the ring.</summary>
            private readonly double[] _turns;
            private readonly double[] _today, _now;
            private readonly List<double> _refined = new List<double>(), _refinedNow = new List<double>(), _refinedToday = new List<double>();

            /// <summary>Turns at which the composed ground was read (tests, the census).</summary>
            public int NowReads { get; private set; }

            public int TermTurns => _turns.Length;

            /// <summary>The refined turns (radians from the caldera's tangent, as <see cref="LandformInfo.Tx"/>).</summary>
            public double[] RefinedTurns => _refined.ToArray();

            public RimRing(TerrainField f, TerrainPipeline p, in Dome v)
            {
                _f = f;
                _x = v.X;
                _y = v.Y;
                _z = v.Z;
                Perpendicular(v.X, v.Y, v.Z, 0.31, 0.83, 0.47, out _e1x, out _e1y, out _e1z); // as the fixed points (CalderaPoints)
                _e2x = v.Y * _e1z - v.Z * _e1y;
                _e2y = v.Z * _e1x - v.X * _e1z;
                _e2z = v.X * _e1y - v.Y * _e1x;
                _cr = DetMath.Cos(v.Rc);
                _sr = DetMath.Sin(v.Rc);
                var turns = new List<double>();
                var probes = new List<(double X, double Y, double Z)>();
                foreach (HeightTerm t in p.Heights)
                {
                    if (t.HasCap && !Reaches(t.CapX, t.CapY, t.CapZ, t.CapMinDot, 2 * v.Rc)) continue;
                    ArcTurns(t.HasCap, t.CapX, t.CapY, t.CapZ, t.CapMinDot, t.FeatureWidth, turns);
                    probes.Clear();
                    t.ProbesNear(v.X, v.Y, v.Z, 2 * v.Rc, probes);
                    foreach (var q in probes)
                    {
                        double d = Angle(v.X, v.Y, v.Z, q.X, q.Y, q.Z);
                        if (!(d >= 0.25 * v.Rc && d <= 2 * v.Rc)) continue; // near the centre a probe has no turn
                        turns.Add(DetMath.Atan2(q.X * _e2x + q.Y * _e2y + q.Z * _e2z, q.X * _e1x + q.Y * _e1y + q.Z * _e1z));
                    }
                }
                // Today's rayed craters: their pre-impact levels follow the composed ground (FollowLevels), so the ground inside
                // one on the ring can drop where nothing composed reaches it (review: a graben under a rayed crater's rim lowered
                // the crater's floor on the caldera ring 5 m below the graben's). Inside the rim the old surface is pulled to the
                // level (out to 1.15 crater radii, fully within 0.8), so the crater is read there like a term of that cap and width.
                Placed? lf = f._lf;
                if (lf != null && (p.Replaced & Legacy.RayedCraters) == 0)
                    foreach (RayCrater k in lf.Craters)
                    {
                        double c = RayLevelReach * k.Rc, m = 1 - 0.5 * c * c; // the cap of the level's reach (chord c)
                        if (Reaches(k.X, k.Y, k.Z, m, v.Rc)) ArcTurns(true, k.X, k.Y, k.Z, m, 0.8 * k.Rc, turns);
                    }
                _turns = Sorted(turns);
                _today = new double[_turns.Length];
                _now = new double[_turns.Length];
            }

            /// <summary>How far, in crater radii (chord), a rayed crater pulls the ground to its pre-impact level (<c>RayCraters</c>: 0.8 + 0.35).</summary>
            private const double RayLevelReach = 1.15;

            /// <summary>Angle between two unit vectors (radians, 0-π).</summary>
            private static double Angle(double ax, double ay, double az, double bx, double by, double bz)
            {
                double cx = ay * bz - az * by, cy = az * bx - ax * bz, cz = ax * by - ay * bx;
                return DetMath.Atan2(DetMath.Sqrt(cx * cx + cy * cy + cz * cz), ax * bx + ay * by + az * bz);
            }

            /// <summary>
            /// Whether the cap round (cx, cy, cz) of least dot <paramref name="minDot"/> reaches within <paramref name="reach"/>
            /// radians of the caldera's centre.
            /// </summary>
            private bool Reaches(double cx, double cy, double cz, double minDot, double reach)
            {
                double rho = DetMath.Atan2(DetMath.Sqrt(Math.Max(0, 1 - minDot * minDot)), minDot);
                return Angle(_x, _y, _z, cx, cy, cz) <= rho + reach;
            }

            /// <summary>
            /// The turns where a cap (centre (cx, cy, cz), least dot <paramref name="minDot"/>; the whole sphere without one)
            /// meets the ring: nearest its centre, and along its arc at half <paramref name="width"/> (by default the cap's radius;
            /// without a cap and without a width, none: the seeds all round read it).
            /// </summary>
            private void ArcTurns(bool hasCap, double cx, double cy, double cz, double minDot, double width, List<double> into)
            {
                double w = width;
                if (!(w > 0) || double.IsInfinity(w)) w = 0;
                double from, to;
                if (hasCap)
                {
                    double m = minDot;
                    double b1 = cx * _e1x + cy * _e1y + cz * _e1z, b2 = cx * _e2x + cy * _e2y + cz * _e2z;
                    // Along the ring P(φ) · C = A + B cos(φ - φc): the cap covers the turns where that is at least m.
                    double a = _cr * (cx * _x + cy * _y + cz * _z), b = _sr * DetMath.Sqrt(b1 * b1 + b2 * b2);
                    if (a + b < m) return; // the cap misses the ring
                    double centre = b > 1e-15 ? DetMath.Atan2(b2, b1) : 0;
                    into.Add(centre);
                    if (w == 0) w = DetMath.Atan2(DetMath.Sqrt(Math.Max(0, 1 - m * m)), m); // the cap's radius
                    if (a - b >= m)
                    {
                        from = centre - DetMath.Pi;
                        to = centre + DetMath.Pi;
                    }
                    else
                    {
                        double q = (m - a) / b, half = DetMath.Atan2(DetMath.Sqrt(Math.Max(0, 1 - q * q)), q);
                        from = centre - half;
                        to = centre + half;
                    }
                }
                else
                {
                    if (w == 0) return; // no width declared: the seeds all round read it
                    from = 0;
                    to = DetMath.TwoPi;
                }
                double step = 0.5 * w / _sr, count = Math.Ceiling((to - from) / step);
                int n = !(count < RimTurnsPerTerm) ? RimTurnsPerTerm : count < 1 ? 1 : (int)count;
                for (int k = 0; k <= n; k++) into.Add(from + (to - from) * k / n);
            }

            /// <summary>The turns in [0, 2π), sorted, without repeats.</summary>
            private static double[] Sorted(List<double> turns)
            {
                var a = new double[turns.Count];
                for (int i = 0; i < a.Length; i++)
                {
                    double t = turns[i];
                    a[i] = t - DetMath.TwoPi * DetMath.Floor(t / DetMath.TwoPi);
                    if (!(a[i] >= 0 && a[i] < DetMath.TwoPi)) a[i] = 0; // NaN, or rounding at 2π
                }
                Array.Sort(a);
                int n = 0;
                for (int i = 0; i < a.Length; i++)
                    if (n == 0 || a[i] - a[n - 1] > 1e-12) a[n++] = a[i];
                Array.Resize(ref a, n);
                return a;
            }

            private double Read(TerrainPipeline g, double turn)
            {
                double ca = DetMath.Cos(turn), sa = DetMath.Sin(turn);
                return _f.RawFresh(g, _cr * _x + _sr * (ca * _e1x + sa * _e2x), _cr * _y + _sr * (ca * _e1y + sa * _e2y),
                    _cr * _z + _sr * (ca * _e1z + sa * _e2z), out _);
            }

            /// <summary>Today's ground at the term turns (read it before the rayed craters' levels move).</summary>
            public void ReadToday(TerrainPipeline today)
            {
                for (int i = 0; i < _turns.Length; i++) _today[i] = Read(today, _turns[i]);
            }

            /// <summary>
            /// The composed ground at the term turns, the seeds all round (<paramref name="fixedRim"/>: its readings at the
            /// fixed rim points, the seeds every <see cref="RimSeeds"/> / <see cref="RimPoints"/>), then the refinements.
            /// </summary>
            public void ReadNow(TerrainPipeline ground, double[] fixedRim)
            {
                var seeds = new List<(double Turn, double H)>(RimSeeds + _turns.Length);
                const int Every = RimSeeds / RimPoints;
                for (int k = 0; k < RimSeeds; k++)
                {
                    double turn = k * DetMath.TwoPi / RimSeeds;
                    seeds.Add((turn, k % Every == 0 ? fixedRim[k / Every] : Read(ground, turn)));
                }
                for (int i = 0; i < _turns.Length; i++)
                {
                    _now[i] = Read(ground, _turns[i]);
                    seeds.Add((_turns[i], _now[i]));
                }
                NowReads = RimSeeds - RimPoints + _turns.Length;
                seeds.Sort((a, b) => a.Turn != b.Turn ? a.Turn.CompareTo(b.Turn) : a.H.CompareTo(b.H));
                int n = 0;
                for (int i = 0; i < seeds.Count; i++)
                    if (n == 0 || seeds[i].Turn - seeds[n - 1].Turn > 1e-12) seeds[n++] = seeds[i];
                seeds.RemoveRange(n, seeds.Count - n);
                // The lowest valleys along the ring: runs of equal readings (a flat floor read at many turns is one valley) lower
                // than the readings either side, ordered by height (ties by turn), each refined once between the second
                // readings either side.
                var valleys = new List<(int First, int Steps)>();
                for (int i = 0; i < n; i++)
                {
                    double h = seeds[i].H;
                    if (!(seeds[(i + n - 1) % n].H > h)) continue; // not where a run going down starts
                    int steps = 0;
                    while (steps < n - 1 && seeds[(i + steps + 1) % n].H == h) steps++;
                    if (seeds[(i + steps + 1) % n].H > h) valleys.Add((i, steps));
                }
                valleys.Sort((a, b) => seeds[a.First].H != seeds[b.First].H ? seeds[a.First].H.CompareTo(seeds[b.First].H) : a.First.CompareTo(b.First));
                for (int m = 0; m < valleys.Count && m < RimRefined; m++)
                {
                    // Bracketed by the second readings either side, and at least two seed spacings either side (where the terms
                    // read the ring densely): a valley just past the neighbouring seed is inside too.
                    int i = valleys[m].First, last = i + valleys[m].Steps, before = i - RimBracket, after = last + RimBracket;
                    double lo = before >= 0 ? seeds[before].Turn : seeds[before + n].Turn - DetMath.TwoPi;
                    double hi = after < n ? seeds[after].Turn : seeds[after - n].Turn + DetMath.TwoPi;
                    double first = seeds[i].Turn, end = last < n ? seeds[last].Turn : seeds[last - n].Turn + DetMath.TwoPi;
                    lo = Math.Min(lo, first - RimBracket * DetMath.TwoPi / RimSeeds);
                    hi = Math.Max(hi, end + RimBracket * DetMath.TwoPi / RimSeeds);
                    double best = seeds[i].Turn, bestH = seeds[i].H;
                    if (hi > lo) Refine(ground, lo, hi, ref best, ref bestH);
                    _refined.Add(best);
                    _refinedNow.Add(bestH);
                }
            }

            /// <summary>
            /// The lowest point between turns <paramref name="a"/> and <paramref name="b"/>, keeping the best reading: first
            /// <see cref="RimScanLevels"/> uniform scans of <see cref="RimScan"/> points, each narrowed to the best reading's
            /// neighbours (a scan, unlike a bisection, is not fooled by a cliff or a second valley inside the bracket: review,
            /// the foot of a pit's wall, and a valley beside the seed's), then a golden-section search.
            /// </summary>
            private void Refine(TerrainPipeline ground, double a, double b, ref double best, ref double bestH)
            {
                for (int level = 0; level < RimScanLevels; level++)
                {
                    double step = (b - a) / (RimScan + 1);
                    for (int k = 1; k <= RimScan; k++)
                    {
                        double t = a + k * step;
                        Keep(t, Read(ground, t), ref best, ref bestH);
                    }
                    NowReads += RimScan;
                    a = best - step;
                    b = best + step;
                }
                const double G = 0.61803398874989485;
                double x1 = b - G * (b - a), x2 = a + G * (b - a);
                double f1 = Read(ground, x1), f2 = Read(ground, x2);
                NowReads += 2;
                Keep(x1, f1, ref best, ref bestH);
                Keep(x2, f2, ref best, ref bestH);
                for (int s = 0; s < RimSteps; s++)
                {
                    if (f1 < f2)
                    {
                        b = x2;
                        x2 = x1;
                        f2 = f1;
                        x1 = b - G * (b - a);
                        f1 = Read(ground, x1);
                        Keep(x1, f1, ref best, ref bestH);
                    }
                    else
                    {
                        a = x1;
                        x1 = x2;
                        f1 = f2;
                        x2 = a + G * (b - a);
                        f2 = Read(ground, x2);
                        Keep(x2, f2, ref best, ref bestH);
                    }
                    NowReads++;
                }
            }

            private static void Keep(double turn, double h, ref double best, ref double bestH)
            {
                if (h < bestH)
                {
                    best = turn;
                    bestH = h;
                }
            }

            /// <summary>Today's ground at the refined turns (with today's rayed craters' levels).</summary>
            public void ReadTodayRefined(TerrainPipeline today)
            {
                foreach (double turn in _refined) _refinedToday.Add(Read(today, turn));
            }

            /// <summary>The most the ground moved at any term or refined turn (0 when nothing moved there).</summary>
            public double MostMoved()
            {
                double m = 0;
                for (int i = 0; i < _turns.Length; i++) m = Math.Max(m, Math.Abs(_now[i] - _today[i]));
                for (int i = 0; i < _refined.Count; i++) m = Math.Max(m, Math.Abs(_refinedNow[i] - _refinedToday[i]));
                return m;
            }

            /// <summary>The rim's lowest and highest points on both grounds over the term and refined turns too.</summary>
            public void Extend(ref CalderaGround now, ref CalderaGround then)
            {
                for (int i = 0; i < _turns.Length; i++)
                {
                    Span(_now[i], ref now.RimLow, ref now.RimHigh);
                    Span(_today[i], ref then.RimLow, ref then.RimHigh);
                }
                for (int i = 0; i < _refined.Count; i++)
                {
                    Span(_refinedNow[i], ref now.RimLow, ref now.RimHigh);
                    Span(_refinedToday[i], ref then.RimLow, ref then.RimHigh);
                }
            }
        }

        /// <summary>
        /// One lake's rim as <see cref="FollowLevels"/> read it (tests and the census): its lowest and highest points on both
        /// grounds, and the reads.
        /// </summary>
        internal readonly struct LakeRim
        {
            public LakeRim(int volcano, double nowLow, double todayLow, double nowHigh, double todayHigh, int termTurns, int nowReads, double[] refined)
            {
                Volcano = volcano;
                NowLow = nowLow;
                TodayLow = todayLow;
                NowHigh = nowHigh;
                TodayHigh = todayHigh;
                TermTurns = termTurns;
                NowReads = nowReads;
                Refined = refined;
            }

            public int Volcano { get; }
            public double NowLow { get; }
            public double TodayLow { get; }
            public double NowHigh { get; }
            public double TodayHigh { get; }
            public int TermTurns { get; }
            public int NowReads { get; }
            public double[] Refined { get; }
        }

        private List<LakeRim>? _lakeRims;

        /// <summary>Each lake's rim as read when the levels followed the composed ground, in placement order (empty when they did not).</summary>
        internal IReadOnlyList<LakeRim> LakeRims => _lakeRims ?? (IReadOnlyList<LakeRim>)Array.Empty<LakeRim>();

        /// <summary>Swaps the rayed craters' pre-impact levels with <paramref name="levels"/> (today's, while today's ground is read).</summary>
        private static void SwapCraterLevels(Placed lf, double[] levels)
        {
            for (int i = 0; i < levels.Length; i++)
            {
                double h = lf.Craters[i].H0;
                lf.Craters[i].H0 = levels[i];
                levels[i] = h;
            }
        }

        /// <summary>
        /// The landforms' absolute levels on a composed field, and the share of each hot caldera left. A lava lake fills its
        /// caldera to a level, and a fresh rayed crater pulls the old surface inside its rim to the pre-impact level; both are
        /// heights read at placement from today's field without landforms (the caldera floor's mean plus the fill; the mean
        /// around the rim). When something composed moves that ground (<see cref="TerrainPipeline.MovesGround"/>), they follow
        /// it, every feature height term included (the younger landforms run after them), so a lake stays in its caldera and a
        /// crater floor stays below the plain however the ground under them moved (a constant shift moves both by exactly that
        /// much), and a crater lands on a fill, not under it. A crater's level is read again at the same points by the same
        /// formula from the composed ground without landforms. A lake's moves with its caldera's floor (the mean of the same
        /// points) on the ground the lava lies on: everything but the lakes (<see cref="TerrainPipeline.WithoutLakes"/>; the
        /// rifts that cross calderas, the rayed craters' ejecta and pits on their rims; today's lakes were placed without them,
        /// so each keeps today's level over that floor).
        /// <para>A lake also stays below the lowest point of its caldera rim (the ring one caldera radius out, which every
        /// channel out of the caldera crosses), read at the <see cref="RimPoints"/> fixed points, wherever the terms reach the
        /// ring, and at its refined lows (<see cref="RimRing"/>), on both grounds at the same directions: a pit, crater or
        /// graben breaching the rim anywhere lowers the lake to it.
        /// Today's lake may stand above a notch in today's rim (about one golden lake in four, by up to about 600 m where today's
        /// caldera sits on a slope; more where a rift crosses it): it keeps that much only in proportion to the caldera left
        /// (<see cref="RimLeft"/>: its depth, its relief and its rim's relief against today's). A caldera buried flat (a
        /// plateau, a fill, a flood) or with its rim cut flat (a trough, a graben, a plain lapping over it) keeps none: its lava
        /// stands at most brim-full. Nor does a lake stand above its rim's highest point read (a tilt that raises the notch and
        /// lowers the far side leaves no dome of lava above its whole rim), except by as much of today's excess there as the rim
        /// did not move.
        /// A lake left less than <see cref="DrainedM"/> over the lowest point of its floor (held under
        /// its rim, or on ground that rose under it more than under today's lake) is removed: no lava, no lava biome, no lake
        /// glow, not listed in <see cref="LavaLakes"/>. So is a lake the composed ground puts under the sea of an ocean body (its
        /// level, its floor's lowest point or its rim's below the sea, where today's are not; KSP's sea covers every point below
        /// it, inside a rim or not): the sea floods the caldera and quenches the lava.</para>
        /// <para>On lava and sulfur worlds every summit caldera glows (<see cref="_hotCalderas"/>): a caldera the composed ground
        /// buries glows, and darkens its floor and walls, only in proportion to the caldera left (<see cref="DepthLeft"/>,
        /// <see cref="_calderaLeft"/>), read on the same ground.</para>
        /// <para>With nothing that moves the ground under them (identity terms) the levels are today's, bit for bit, and every
        /// caldera is whole. Placement draws nothing here; only the levels and the calderas' share change.</para>
        /// </summary>
        private void FollowLevels(TerrainPipeline p)
        {
            Placed? lf = _lf;
            bool craters = lf != null && lf.Craters.Length > 0 && (p.Replaced & Legacy.RayedCraters) == 0;
            bool lakes = lf != null && lf.Lakes.Length > 0 && (p.Replaced & Legacy.LavaLakes) == 0;
            bool calderas = _hotCalderas && _volcanoes.Length > 0 && (p.Replaced & Legacy.Volcanoes) == 0;
            if (!craters && !lakes && !calderas) return;
            // Today's calderas first: the ground the lava lies on holds today's rayed craters, whose levels move next.
            int n = _volcanoes.Length;
            bool[]? read = null;
            double[]? pts = null;
            CalderaGround[]? todays = null;
            TerrainPipeline? today = null;
            RimRing[]? rims = null;
            double[]? todayRim = null; // today's fixed rim points, per volcano
            if (lakes || calderas)
            {
                read = new bool[n];
                for (int i = 0; i < n; i++) read[i] = calderas;
                if (lakes)
                    foreach (Lake k in lf!.Lakes) read[k.Volcano] = true;
                pts = new double[n * CalderaPointCount * 3];
                todays = new CalderaGround[n];
                todayRim = new double[n * RimPoints];
                today = p.TodayWithoutLakes();
                for (int i = 0; i < n; i++)
                {
                    if (!read[i]) continue;
                    CalderaPoints(_volcanoes[i], pts, i * CalderaPointCount * 3);
                    todays[i] = ReadCaldera(today, pts, i * CalderaPointCount * 3, todayRim, i * RimPoints);
                }
                if (lakes)
                {
                    // Each lake's rim where the terms reach it, on today's ground before the craters move.
                    rims = new RimRing[lf!.Lakes.Length];
                    for (int i = 0; i < rims.Length; i++)
                    {
                        rims[i] = new RimRing(this, p, _volcanoes[lf.Lakes[i].Volcano]);
                        rims[i].ReadToday(today);
                    }
                }
            }
            double[]? levelsToday = null; // today's rayed craters' levels, while they are moved
            if (craters)
            {
                TerrainPipeline now = p.WithoutLandforms();
                levelsToday = new double[lf!.Craters.Length];
                for (int i = 0; i < lf.Craters.Length; i++)
                {
                    double sum = 0;
                    for (int j = 0; j < 8; j++)
                    {
                        var (x, y, z) = lf.CraterRims[8 * i + j];
                        sum += RawFresh(now, x, y, z, out _);
                    }
                    levelsToday[i] = lf.Craters[i].H0;
                    lf.Craters[i].H0 = sum / 8;
                }
            }
            if (read == null) return;
            TerrainPipeline ground = p.WithoutLakes();
            var nows = new CalderaGround[n];
            var nowRim = new double[n * RimPoints];
            var fixedRim = new double[RimPoints];
            for (int i = 0; i < n; i++)
            {
                if (!read[i]) continue;
                nows[i] = ReadCaldera(ground, pts!, i * CalderaPointCount * 3, nowRim, i * RimPoints);
                if (rims == null) continue;
                Array.Copy(nowRim, i * RimPoints, fixedRim, 0, RimPoints);
                for (int j = 0; j < rims.Length; j++)
                    if (lf!.Lakes[j].Volcano == i) rims[j].ReadNow(ground, fixedRim);
            }
            if (lakes)
            {
                // Today's ground at the refined turns, with today's craters' levels.
                if (levelsToday != null) SwapCraterLevels(lf!, levelsToday);
                foreach (RimRing rim in rims!) rim.ReadTodayRefined(today!);
                if (levelsToday != null) SwapCraterLevels(lf!, levelsToday);
                var kept = new List<Lake>(lf!.Lakes.Length);
                double sea = -_s.SeaLevelOffsetM; // the sea's raw height
                for (int i = 0; i < lf.Lakes.Length; i++)
                {
                    Lake k = lf.Lakes[i];
                    double rc = _volcanoes[k.Volcano].Rc;
                    CalderaGround r = nows[k.Volcano], t = todays![k.Volcano];
                    rims[i].Extend(ref r, ref t); // the rim's lows and highs over the term and refined turns too
                    (_lakeRims ??= new List<LakeRim>()).Add(new LakeRim(k.Volcano, r.RimLow, t.RimLow, r.RimHigh, t.RimHigh, rims[i].TermTurns,
                                                                        rims[i].NowReads, rims[i].RefinedTurns));
                    double level = k.Level + (r.Floor - t.Floor); // today's level over the floor's mean, kept
                    double allowance = Math.Max(0, k.Level - t.RimLow) * RimLeft(r, t);
                    bool held = level - r.RimLow > allowance;
                    if (held) level = r.RimLow + allowance;
                    // In a basin: never above the rim's highest point read (a notch lake keeps its allowance over the rim's lowest
                    // point, but a tilt that lowers the far side of the rim must not leave it a dome of lava above all of its rim:
                    // census, tilt up toward the notch). A lake today's ground already holds above its highest point read (or
                    // seems to: the readings miss the peaks between them) keeps that excess less the most its rim moved at any
                    // point read: all of it on a rim nothing moved (today's level, bit for bit), none where the rim moved more.
                    double moved = rims[i].MostMoved();
                    for (int j = 0; j < RimPoints; j++)
                        moved = Math.Max(moved, Math.Abs(nowRim[k.Volcano * RimPoints + j] - todayRim![k.Volcano * RimPoints + j]));
                    double excess = Math.Max(0, (k.Level - t.RimHigh) - moved);
                    if (level - r.RimHigh > excess)
                    {
                        level = r.RimHigh + excess;
                        held = true;
                    }
                    // Dry: held under its rim to (almost) its floor's lowest point, or on ground that rose under it: the level less
                    // than that over the point, and lower against it than today's by more than that (today's lakes on uneven floors
                    // can stand below all seven points, with lava between them).
                    double margin = level - r.Lowest;
                    bool dry = margin < DrainedM && (held || margin < k.Level - t.Lowest - DrainedM);
                    // KSP's sea covers every point below it, inside a rim or not: a caldera whose level, floor or rim the composed
                    // ground puts under the sea (where today's are not) is flooded, its lava quenched.
                    bool flooded = _s.HasOcean && ((level < sea && !(k.Level < sea)) || (r.Lowest < sea && !(t.Lowest < sea)) ||
                                                   (r.RimLow < sea && !(t.RimLow < sea)));
                    if (dry || flooded)
                    {
                        SetLakeDetail(lf, i, k.Volcano, rc, 0); // buried, dry or flooded: the dev readout keeps the placement, 0 m deep
                        continue;
                    }
                    // Today's lowest floor point (placed without the landforms), moved as the ground there moved; the lowest on the
                    // ground as it is where the level is held under that.
                    k.Floor += r.Lowest - t.Lowest;
                    if (!(level > k.Floor)) k.Floor = r.Lowest;
                    k.Level = level;
                    kept.Add(k);
                    SetLakeDetail(lf, i, k.Volcano, rc, level - k.Floor);
                }
                // The levels moved; a buried lake is gone. LakeInfo stays in placement order: nothing reads it by lake after this
                // (the constructor calls this once).
                lf.Lakes = kept.ToArray();
            }
            if (!calderas) return;
            double[]? left = null;
            for (int i = 0; i < n; i++)
            {
                double l = DepthLeft(nows[i], todays![i]);
                if (l >= 1 - 1e-9) continue; // whole (a constant shift moves the readings by rounding only)
                if (left == null)
                {
                    left = new double[n];
                    for (int j = 0; j < n; j++) left[j] = 1;
                }
                left[i] = l;
            }
            _calderaLeft = left;
        }

        /// <summary>
        /// The caldera mark (<see cref="Volcanoes"/>'s, the largest over the volcanoes) with each caldera's share left
        /// (<see cref="_calderaLeft"/>): a buried caldera neither glows nor darkens its floor. Composed fields only, and only
        /// when a caldera is buried; the heights are untouched.
        /// </summary>
        private double CalderaMark(double x, double y, double z)
        {
            double[] left = _calderaLeft!;
            double mark = 0;
            for (int i = 0; i < _volcanoes.Length; i++)
            {
                Dome v = _volcanoes[i];
                double dot = x * v.X + y * v.Y + z * v.Z;
                if (dot < v.MinDot) continue;
                double chord2 = Math.Max(0, 2 - 2 * dot);
                if (1 - chord2 / (v.R * v.R) <= 0) continue;
                double k = (1 - DetMath.Sqrt(chord2) / v.Rc) * 3;
                if (k <= 0) continue;
                if (k > 1) k = 1;
                k = k * k * (3 - 2 * k) * left[i];
                if (k > mark) mark = k;
            }
            return mark;
        }

        /// <summary>
        /// Lakes the composition replaces (a feature replacing them or the volcanoes) are not listed in <see cref="LavaLakes"/>
        /// and hold no lava (<see cref="LavaDepthAt"/>); their dev readouts keep the placement, 0 m deep.
        /// </summary>
        private void DropReplacedLakes(TerrainPipeline p)
        {
            Placed? lf = _lf;
            if (lf == null || lf.Lakes.Length == 0 || (p.Replaced & Legacy.LavaLakes) == 0) return;
            for (int i = 0; i < lf.Lakes.Length; i++) SetLakeDetail(lf, i, lf.Lakes[i].Volcano, _volcanoes[lf.Lakes[i].Volcano].Rc, 0);
            lf.Lakes = Array.Empty<Lake>();
        }

        private static void Span(double h, ref double low, ref double high)
        {
            if (h < low) low = h;
            if (h > high) high = h;
        }

        /// <summary>Lake <paramref name="i"/>'s dev readout with its new depth.</summary>
        private void SetLakeDetail(Placed lf, int i, int volcano, double rc, double depthM)
        {
            int info = lf.LakeInfo[i];
            LandformInfo old = lf.Info[info];
            lf.Info[info] = new LandformInfo(old.Kind, old.X, old.Y, old.Z, old.Tx, old.Ty, old.Tz, old.RadiusM, old.ScaleM, old.SizeM,
                LakeDetail(volcano, rc * Math.Max(1, _s.RadiusM), depthM));
        }

        // ---- bounds ----

        /// <summary>
        /// The raw range through the stages, each legacy term at its stage unless replaced, each height term by its declared
        /// bounds (<see cref="HeightBounds.Apply"/>). Today's landforms add their whole range (<c>Up</c>, <c>Down</c>) with the
        /// constructs; again after the crater terms when a max, min, fill or scale term sits between and dune seas run (their
        /// sand then acts on its result), and again after the overprints when one sits anywhere from the constructs on (the
        /// younger landforms act on the overprints' result).
        /// </summary>
        private void ComposedBounds(TerrainPipeline p, out double lo, out double hi)
        {
            Legacy skip = p.Replaced;
            lo = hi = 0;
            if ((skip & Legacy.Continents) == 0)
            {
                lo -= _s.ContinentAmplitudeM;
                hi += _s.ContinentAmplitudeM;
            }
            if (_s.HasMountains && (skip & Legacy.RidgedRanges) == 0) hi += _s.MountainAmplitudeM;
            ApplyBounds(p, Stage.Base, ref lo, ref hi);
            if (_basins.Length > 0 && (skip & Legacy.Basins) == 0)
            {
                double down = 0, up = 0;
                foreach (Bowl b in _basins)
                {
                    down += b.D;
                    up += BasinRing * b.D;
                }
                HeightBounds.Scale(0.5, 1).Apply(ref lo, ref hi); // old relief half buried under the floors
                lo -= down;
                hi += up;
            }
            if (_volcanoes.Length > 0 && (skip & Legacy.Volcanoes) == 0)
                foreach (Dome v in _volcanoes)
                {
                    lo -= v.Dc;
                    hi += v.H;
                }
            if (_troughs.Length > 0 && (skip & Legacy.Canyons) == 0)
            {
                double canyon = 0;
                foreach (Trough t in _troughs) if (t.D > canyon) canyon = t.D;
                lo -= canyon;
            }
            bool landforms = _lf != null && LandformsLeft(skip);
            if (landforms)
            {
                lo -= _lf!.Down;
                hi += _lf.Up;
            }
            ApplyBounds(p, Stage.Constructs, ref lo, ref hi);
            if ((skip & Legacy.Craters) == 0)
                foreach (CraterField c in _craters)
                {
                    lo -= CraterField.FloorDepth * c.MaxDepth * _radius;
                    hi += CraterField.RimHeight * c.MaxDepth * _radius;
                }
            ApplyBounds(p, Stage.Craters, ref lo, ref hi);
            if (landforms && _lf!.Ergs.Length > 0 && (skip & Legacy.DuneSeas) == 0 && NonAdditive(p, Stage.Constructs, Stage.Craters))
            {
                lo -= _lf.Down;
                hi += _lf.Up;
            }
            ApplyBounds(p, Stage.Fills, ref lo, ref hi);
            ApplyBounds(p, Stage.Overprints, ref lo, ref hi);
            if (landforms && NonAdditive(p, Stage.Constructs, Stage.Overprints))
            {
                lo -= _lf!.Down;
                hi += _lf.Up;
            }
        }

        private bool LandformsLeft(Legacy skip)
        {
            Placed lf = _lf!;
            return (lf.Ergs.Length > 0 && (skip & Legacy.DuneSeas) == 0) || (lf.Mesas.Length > 0 && (skip & Legacy.Mesas) == 0) ||
                   (lf.Rifts.Length > 0 && (skip & Legacy.RiftValleys) == 0) || (lf.Craters.Length > 0 && (skip & Legacy.RayedCraters) == 0) ||
                   (lf.Vents.Length > 0 && (skip & Legacy.FrostVents) == 0) || (lf.Lakes.Length > 0 && (skip & Legacy.LavaLakes) == 0);
        }

        private static void ApplyBounds(TerrainPipeline p, Stage stage, ref double lo, ref double hi)
        {
            for (int i = p.HeightStart[(int)stage]; i < p.HeightStart[(int)stage + 1]; i++) p.Heights[i].Bounds.Apply(ref lo, ref hi);
        }

        private static bool NonAdditive(TerrainPipeline p, Stage from, Stage to)
        {
            for (int i = p.HeightStart[(int)from]; i < p.HeightStart[(int)to + 1]; i++)
                if (p.Heights[i].Bounds.Blend != HeightBlend.Add) return true;
            return false;
        }

        // ---- per vertex ----

        /// <summary>
        /// The per-thread context a composed evaluation works in. A fresh <see cref="FieldContext"/> on the stack is about 720
        /// bytes that Mono zeroes in the prologue of every method declaring one, most of the composed path's fixed cost, so each
        /// thread keeps one and clears only what can hold an earlier vertex's value. The invariant is structural: every field
        /// is cleared except the direction and <see cref="FieldContext.C"/>, which <see cref="RawComposed"/> sets before any
        /// term runs, and the site hits the pipeline looks up, which <see cref="SiteSet.Find"/> rewrites whole before any term
        /// runs. Other site hits are cleared when a term wrote them (their Count is then above 0; untouched hits are the
        /// default value, <see cref="SiteHits"/>). Everything is cleared when the slot moves to another pipeline. A context
        /// therefore reads exactly as a zeroed one would (tests compare every output against <see cref="RawFresh"/> and
        /// <see cref="EvaluateFresh"/> in shuffled orders).
        /// </summary>
        private sealed class ContextSlot
        {
            public FieldContext Ctx;
            public int Owner;
            /// <summary>In use on this thread (a term that samples a field, or one that threw): the caller then uses a fresh context.</summary>
            public bool Busy;
        }

        [ThreadStatic] private static ContextSlot? _slot;

        /// <summary>This thread's context, cleared for one vertex of <paramref name="p"/>, or null when it is in use.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static ContextSlot? TakeSlot(TerrainPipeline p)
        {
            ContextSlot s = _slot ?? (_slot = new ContextSlot());
            if (s.Busy) return null;
            s.Busy = true;
            ref FieldContext c = ref s.Ctx;
            if (s.Owner != p.Id)
            {
                c = default;
                s.Owner = p.Id;
                return s;
            }
            c.Ridge = c.Bowl = c.BigBowl = c.Height = c.Band = c.Noise = c.Pattern = c.Cap = 0;
            c.Marks = default;
            if (c.Provinces.Count != 0 && !p.LookUpProvinces) c.Provinces = default;
            if (c.Units.Count != 0 && !p.LookUpUnits) c.Units = default;
            if (c.Plates.Count != 0 && !p.LookUpPlates) c.Plates = default;
            return s;
        }

        /// <summary><see cref="Raw"/> for a composed field: its own frame, so today's path never touches a context.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private double RawPipe(double x, double y, double z, out Marks mk)
        {
            TerrainPipeline p = _pipe!;
            ContextSlot? s = TakeSlot(p);
            if (s == null) return RawFresh(p, x, y, z, out mk);
            double h = RawComposed(p, x, y, z, out mk, ref s.Ctx);
            s.Busy = false;
            return h;
        }

        /// <summary>
        /// <see cref="RawComposed"/> in a fresh context: when the thread's is in use, for the levels and for tests. Its own
        /// frame, so the callers' prologues never zero a context.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private double RawFresh(TerrainPipeline p, double x, double y, double z, out Marks mk)
        {
            var ctx = default(FieldContext);
            return RawComposed(p, x, y, z, out mk, ref ctx);
        }

        /// <summary>
        /// Today's <see cref="Raw"/>, stage by stage, with the legacy terms <paramref name="p"/> replaces skipped and its
        /// height terms after each stage's legacy terms. With no terms and nothing replaced, every operation is today's, in
        /// today's order.
        /// </summary>
        private double RawComposed(TerrainPipeline p, double x, double y, double z, out Marks mk, ref FieldContext ctx)
        {
            Legacy skip = p.Replaced;
            int hs = p.HeightStages; // bit s: stage s has height terms
            mk = default;
            ctx.X = x;
            ctx.Y = y;
            ctx.Z = z;
            // Stage 0: the continent value, then the sites and substrate terms.
            double cf = _s.ContinentFrequency;
            double c = _continents.Fbm(x * cf, y * cf, z * cf, _s.ContinentOctaves, Lacunarity, _s.ContinentGain);
            ctx.C = c;
            if (p.HasSubstrate)
            {
                p.RunSubstrate(ref ctx);
                c = ctx.C;
            }
            mk.C = c;
            // Stage 1: continents and ridged ranges.
            double h = (skip & Legacy.Continents) == 0 ? c * _s.ContinentAmplitudeM : 0;
            double ridge = 0;
            if (_s.HasMountains && (skip & Legacy.RidgedRanges) == 0)
            {
                double m = (c - _s.MountainThreshold) * 4;
                if (m > 0)
                {
                    if (m > 1) m = 1;
                    m = m * m * (3 - 2 * m);
                    double mf = _s.MountainFrequency;
                    ridge = m * _mountains.Ridged(x * mf, y * mf, z * mf, _s.MountainOctaves, Lacunarity, MountainGain);
                    h += ridge * _s.MountainAmplitudeM;
                }
            }
            mk.Ridge = ridge;
            ctx.Ridge = ridge;
            if ((skip & Legacy.Continents) != 0)
            {
                // No continent relief to smooth: mesa plains and rift floors flatten only the ranges.
                mk.DetailM = _s.HasMountains ? ridge * _s.MountainAmplitudeM : 0;
                mk.HasDetail = true;
            }
            if ((hs & (1 << (int)Stage.Base)) != 0) h = p.RunHeights((int)Stage.Base, ref ctx, h);
            // Stage 2: basins, volcanoes, canyons, mesas and rifts.
            if (_basins.Length > 0 && (skip & Legacy.Basins) == 0) h = Basins(x, y, z, h, ref mk);
            if (_volcanoes.Length > 0 && (skip & Legacy.Volcanoes) == 0)
            {
                h += Volcanoes(x, y, z, ref mk);
                if (_calderaLeft != null) mk.Caldera = CalderaMark(x, y, z); // a buried caldera leaves no glow
            }
            if (_troughs.Length > 0 && (skip & Legacy.Canyons) == 0) h -= Canyons(x, y, z, ref mk);
            if (_lf != null) h = OlderLandforms(x, y, z, h, ref mk, skip);
            if ((hs & (1 << (int)Stage.Constructs)) != 0) h = p.RunHeights((int)Stage.Constructs, ref ctx, h);
            // Stage 3: craters.
            double bowl = 0, bigBowl = 0, craters = 0;
            if ((skip & Legacy.Craters) == 0)
                for (int i = 0; i < _craters.Length; i++)
                {
                    double ch = _craters[i].Evaluate(x, y, z, out double b) * _radius;
                    h += ch;
                    craters += ch;
                    if (b > bowl) bowl = b;
                    if (i < BiomeCraterScales && b > bigBowl) bigBowl = b;
                }
            mk.Bowl = bowl;
            mk.BigBowl = bigBowl;
            ctx.Bowl = bowl;
            ctx.BigBowl = bigBowl;
            if ((hs & (1 << (int)Stage.Craters)) != 0) h = p.RunHeights((int)Stage.Craters, ref ctx, h);
            // Stage 4: the sand of today's dune seas buries the small craters (where they still are), then the fills. Stage 5:
            // overprints. Then today's younger landforms, the youngest units, on top: the dunes themselves, vents, rayed
            // craters and lava lakes, in today's order (with no terms between, today's arithmetic in today's order).
            double dunes = 0;
            bool sand = false;
            if (_lf != null && _lf.Ergs.Length > 0 && (skip & Legacy.DuneSeas) == 0)
            {
                double cover = SandAt(_lf, x, y, z, ref mk, out dunes);
                if (cover > 0)
                {
                    h = h - 0.7 * cover * craters;
                    sand = true;
                }
            }
            if ((hs & (1 << (int)Stage.Fills)) != 0) h = p.RunHeights((int)Stage.Fills, ref ctx, h);
            if ((hs & (1 << (int)Stage.Overprints)) != 0) h = p.RunHeights((int)Stage.Overprints, ref ctx, h);
            if (_lf != null)
            {
                if (sand) h += dunes;
                h = YoungerLandforms(x, y, z, h, ref mk, skip);
                // The colour, biome, glow and material terms read the bowls as the fresh rayed craters left them (erased inside their rims).
                ctx.Bowl = mk.Bowl;
                ctx.BigBowl = mk.BigBowl;
            }
            return h;
        }

        /// <summary>
        /// <see cref="DuneSea"/> (inlined into today's <see cref="Dunes"/>) in its own frame, so the composed height path does
        /// not pay for the erg loop's temporaries at every sample.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static double SandAt(Placed lf, double x, double y, double z, ref Marks mk, out double dunes) =>
            DuneSea(lf, x, y, z, ref mk, out dunes);

        /// <summary><see cref="LandformsBeforeCraters"/> with replaced kinds skipped.</summary>
        private double OlderLandforms(double x, double y, double z, double h, ref Marks mk, Legacy skip)
        {
            Placed lf = _lf!;
            if (lf.Mesas.Length > 0 && (skip & Legacy.Mesas) == 0) h = Mesas(lf, x, y, z, h, ref mk);
            if (lf.Rifts.Length > 0 && (skip & Legacy.RiftValleys) == 0) h = Rifts(lf, x, y, z, h, ref mk);
            return h;
        }

        /// <summary>
        /// <see cref="LandformsAfterCraters"/> after the dunes (<see cref="RawComposed"/> buries the craters under their sand
        /// before the fills and adds the dunes before this), with replaced kinds skipped.
        /// </summary>
        private double YoungerLandforms(double x, double y, double z, double h, ref Marks mk, Legacy skip)
        {
            Placed lf = _lf!;
            if (lf.Vents.Length > 0 && (skip & Legacy.FrostVents) == 0) h = Vents(lf, x, y, z, h, ref mk);
            if (lf.Craters.Length > 0 && (skip & Legacy.RayedCraters) == 0) h = RayCraters(lf, x, y, z, h, ref mk);
            if (lf.Lakes.Length > 0 && (skip & Legacy.LavaLakes) == 0) h = Lakes(lf, x, y, z, h, ref mk);
            return h;
        }

        /// <summary>
        /// Today's <see cref="Evaluate"/> with the colour stages, biome claims, glow and material terms (plan "Composition
        /// order and masks"): base colour (today's palette and accent, unless replaced) then stage-1 terms; today's feature
        /// colours (bowls, basins, volcanoes, canyons, mesas and rifts) then stages 2-4, then today's younger landforms (dunes,
        /// fresh rays, fractures, fans: they lie on top, as their heights do); today's mottle; today's polar cap (unless
        /// replaced) then stage 5; the seabed then stage 6 (liquids and life); lava lakes then stage 7 (glow). Biome claims
        /// are weighed against today's chain by rank; glow and material terms follow today's. With no stage 2-4 colour terms,
        /// today's colours in today's order.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private SurfaceSample EvaluatePipe(double x, double y, double z, out BiomeCategory cat, bool wantMaterial, out GroundMaterial material)
        {
            ContextSlot? s = TakeSlot(_pipe!);
            if (s == null) return EvaluateFresh(x, y, z, out cat, wantMaterial, out material);
            SurfaceSample r = EvaluateComposed(x, y, z, out cat, wantMaterial, out material, ref s.Ctx);
            s.Busy = false;
            return r;
        }

        /// <summary><see cref="EvaluateComposed"/> in a fresh context (the thread's is in use; tests): its own frame.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private SurfaceSample EvaluateFresh(double x, double y, double z, out BiomeCategory cat, bool wantMaterial, out GroundMaterial material)
        {
            var ctx = default(FieldContext);
            return EvaluateComposed(x, y, z, out cat, wantMaterial, out material, ref ctx);
        }

        /// <summary>
        /// The colour stages 2-4 between today's landforms: the older (mesas, rifts) under them, the younger (dunes, fresh rays,
        /// fractures, fans) on top. Its own frame, so a field without such terms does not pay for it.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private SurfaceColor ColoursUnderYoungLandforms(TerrainPipeline p, ref FieldContext ctx, SurfaceColor col, in Marks mk, double v)
        {
            if (_lf != null) col = LandformColor(col, mk, v, younger: false);
            col = p.RunColours((int)Stage.Constructs, (int)Stage.Fills, ref ctx, col);
            if (_lf != null) col = LandformColor(col, mk, v, older: false);
            return col;
        }

        private SurfaceSample EvaluateComposed(double x, double y, double z, out BiomeCategory cat, bool wantMaterial, out GroundMaterial material,
            ref FieldContext ctx)
        {
            TerrainPipeline p = _pipe!;
            Legacy skip = p.Replaced;
            int cs = p.ColourStages; // bit s: stage s has colour terms
            double h = Bound(RawComposed(p, x, y, z, out Marks mk, ref ctx) + _s.SeaLevelOffsetM);
            double c = mk.C, ridge = mk.Ridge, bowl = mk.Bowl, bigBowl = mk.BigBowl;
            double band = (h - _s.BandLowM) * _bandScale;
            if (band < 0) band = 0;
            else if (band > 1) band = 1;
            double v = _color.Sample(x * ColorNoiseFrequency, y * ColorNoiseFrequency, z * ColorNoiseFrequency);
            double n = _pattern.Sample(x * PatternNoiseFrequency, y * PatternNoiseFrequency, z * PatternNoiseFrequency);
            double lat = y < 0 ? -y : y;
            ctx.Height = h;
            ctx.Band = band;
            ctx.Noise = v;
            ctx.Pattern = n;

            SurfaceColor col;
            if ((skip & Legacy.StylePalette) == 0)
            {
                col = band < 0.5
                    ? SurfaceColor.Lerp(_s.LowColor, _s.MidColor, band * 2)
                    : SurfaceColor.Lerp(_s.MidColor, _s.HighColor, (band - 0.5) * 2);
                col = _s.Style == SurfaceStyle.Classic ? Accent(col, band, v, n, c, h) : StyleAccent(col, band, v, n, c, h, y);
            }
            else col = _s.MidColor; // the stage-1 terms paint the base
            if ((cs & (1 << (int)Stage.Base)) != 0) col = p.RunColours((int)Stage.Base, (int)Stage.Base, ref ctx, col);
            if (bowl > 0) col = col.Scaled(1 - 0.12 * bowl);
            if (mk.Basin > 0) col = SurfaceColor.Lerp(col, _s.LowColor.Scaled(0.8), 0.45 * mk.Basin);
            if (mk.Volcano > 0) col = SurfaceColor.Lerp(col, _s.LowColor.Scaled(0.7), 0.4 * mk.Volcano).Scaled(1 - 0.25 * mk.Caldera);
            if (mk.Canyon > 0) col = col.Scaled(1 - 0.22 * mk.Canyon);
            bool between = (cs & TerrainPipeline.ConstructsToFills) != 0; // colour terms between today's older and younger landforms
            if (_lf != null && !between) col = LandformColor(col, mk, v);
            if (between) col = ColoursUnderYoungLandforms(p, ref ctx, col, mk, v);
            col = col.Scaled(1 + 0.07 * v);

            bool polar = false;
            double cap = 0;
            if (_s.HasPolarCaps && (skip & Legacy.PolarCaps) == 0 && !(_s.HasOcean && h < 0))
            {
                double q = (lat + 0.25 * c + 0.06 * v - _s.PolarCapStart) * 12;
                if (q > 0)
                {
                    if (q > 1) q = 1;
                    cap = q * q * (3 - 2 * q);
                    col = SurfaceColor.Lerp(col, _s.PolarColor, cap);
                    polar = q > 0.5;
                }
            }
            ctx.Cap = cap;
            if ((cs & (1 << (int)Stage.Overprints)) != 0) col = p.RunColours((int)Stage.Overprints, (int)Stage.Overprints, ref ctx, col);
            if (_s.HasOcean && h < 0)
            {
                double depth = -h * _bandScale * 2;
                if (depth > 1) depth = 1;
                col = SurfaceColor.Lerp(col, _s.SeabedColor, 0.5 + 0.5 * depth);
            }
            if ((cs & (1 << (int)Stage.LiquidsLife)) != 0) col = p.RunColours((int)Stage.LiquidsLife, (int)Stage.LiquidsLife, ref ctx, col);
            double lakeGlow = 0;
            if (mk.Lake > 0) col = LakeColor(col, mk, x, y, z, out lakeGlow);
            if ((cs & (1 << (int)Stage.Glow)) != 0) col = p.RunColours((int)Stage.Glow, (int)Stage.Glow, ref ctx, col);

            int rank;
            if (_s.HasOcean && h < 0) { cat = BiomeCategory.Water; rank = BiomeRank.Water; }
            else if (_s.HasOcean && h < _shoreM) { cat = BiomeCategory.Shores; rank = BiomeRank.Shores; }
            else if (polar) { cat = BiomeCategory.Poles; rank = BiomeRank.Poles; }
            else if (mk.Lake > 0.5) { cat = BiomeCategory.LavaLake; rank = BiomeRank.LavaLake; }
            else if (mk.RayCrater > 0.5) { cat = BiomeCategory.Rays; rank = BiomeRank.RayCrater; }
            else if (mk.Canyon > 0.5) { cat = BiomeCategory.Canyons; rank = BiomeRank.Canyons; }
            else if (mk.Rift > 0.5) { cat = BiomeCategory.RiftFloor; rank = BiomeRank.RiftFloor; }
            else if (mk.Volcano > 0.3) { cat = BiomeCategory.Volcanoes; rank = BiomeRank.Volcanoes; }
            else if (mk.Basin > 0.35) { cat = BiomeCategory.Basins; rank = BiomeRank.Basins; }
            else if (mk.Vent > 0.5) { cat = BiomeCategory.Vents; rank = BiomeRank.Vents; }
            else if (mk.Mesa > 0.5) { cat = BiomeCategory.Mesas; rank = BiomeRank.Mesas; }
            else if (mk.Dune > 0.5) { cat = BiomeCategory.Dunes; rank = BiomeRank.Dunes; }
            else if (_s.HasCraters && bigBowl > 0.15) { cat = BiomeCategory.Craters; rank = BiomeRank.Craters; }
            else if (_s.HasMountains && ridge > 0.45) { cat = BiomeCategory.Mountains; rank = BiomeRank.Mountains; }
            else if (mk.Ray > 0.45) { cat = BiomeCategory.Rays; rank = BiomeRank.Rays; }
            else { cat = BandCategory(band + 0.18 * n); rank = BiomeRank.Bands; }
            if (p.Biomes.Length > 0) p.RunBiomes(rank, ref ctx, ref cat);

            double glow = Math.Max(_s.Kind == Systems.BodyKind.Lava ? LavaGlow(band, v, n) : _s.Style == SurfaceStyle.Sulfur ? CalderaGlow(v, n) : 0,
                _hotCalderas ? 0.8 * mk.Caldera : 0);
            if (lakeGlow > glow) glow = lakeGlow;
            if (p.Glows.Length > 0) glow = p.RunGlows(ref ctx, glow);
            material = wantMaterial ? Material(mk, cap) : default;
            if (wantMaterial && p.Materials.Length > 0) p.RunMaterials(ref ctx, ref material);
            return new SurfaceSample
            {
                Height = h,
                R = Channel(col.R),
                G = Channel(col.G),
                B = Channel(col.B),
                A = Channel(band),
                Glow = (float)glow,
            };
        }
    }
}
