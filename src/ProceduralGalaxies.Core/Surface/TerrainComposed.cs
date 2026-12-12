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
    /// units on a body and run after every feature height term, on the composed ground; their absolute levels follow it (lava
    /// lakes by the terms' declared bounds, rayed craters' pre-impact levels read again where those bounds say the ground
    /// moved: <see cref="FollowLevels"/>), and their colours are painted over the features' stage 2-4 colours.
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
        /// Samples go through the composed evaluation: something composed acts on colour, biomes, glow or material
        /// (<see cref="TerrainPipeline.ColourSide"/>). Otherwise today's <see cref="Evaluate"/> runs, its heights through the
        /// pipeline when <see cref="_pipeRaw"/>: a field whose features only move heights pays the height path's cost and
        /// nothing more per sample. A version-5 field with nothing composed runs today's code everywhere, so an empty pipeline
        /// costs one test per call.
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

        /// <summary>
        /// A sample through a fresh, zeroed context instead of the thread's (tests). Always the composed evaluation when anything
        /// was composed: on a field whose features only move heights, <see cref="Sample(double, double, double)"/> takes today's
        /// evaluation over the composed heights instead, and the tests compare the two bit for bit.
        /// </summary>
        internal SurfaceSample SampleFresh(double x, double y, double z, out GroundMaterial material)
        {
            SurfaceSample r = _pipeEval || _pipeRaw ? EvaluateFresh(x, y, z, out BiomeCategory cat, true, out material) : Evaluate(x, y, z, out cat, true, out material);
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
            eval = p.ColourSide;
            DropReplacedLakes(p);
            // _pipe is still null here, so RawMinM and RawMaxM are today's bounds: kept, bit for bit, when no height term was
            // added and no legacy height term replaced (substrate terms keep the continent value in [-1, 1], which they assume).
            // The composed bounds come first: they give each height term the range it declares its change over.
            double lo = RawMinM, hi = RawMaxM;
            if (p.HasHeights || (p.Replaced & TerrainPipeline.HeightTerms) != 0) ComposedBounds(p, out lo, out hi);
            // The levels follow whatever can move the ground under them: terms, replaced legacy terms, replaced landforms.
            if (p.MovesGround || (p.Replaced & TerrainPipeline.Landforms & ~Legacy.LavaLakes) != 0) FollowLevels(p, lo, hi);
            p.SetRawBounds(lo, hi);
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

        /// <summary>Fixed points on a caldera's rim (one caldera radius out), where a hot caldera's share left is read.</summary>
        private const int RimPoints = 16;

        /// <summary>A cap that misses a region by less than this (radians) counts as reaching it: rounding never hides a term.</summary>
        private const double ReachSlack = 1e-9;

        /// <summary>
        /// Per volcano, the share of its caldera left on the composed ground (0-1; <see cref="FollowLevels"/>), or null when
        /// every caldera is whole (nothing composed, or nothing that moves the ground under them): a buried hot caldera then
        /// glows, darkens and walls only in proportion (<see cref="CalderaMark"/>). Set once, in the constructor.
        /// </summary>
        private double[]? _calderaLeft;

        /// <summary>
        /// What <see cref="FollowLevels"/> worked from, kept for tests and the census (<see cref="GroundChangeAt"/>): the composed
        /// and today's raw bounds, each rayed crater's move of its pre-impact level, and today's levels. Null when it did not run.
        /// </summary>
        private sealed class LevelState
        {
            public double ComposedLow, ComposedHigh, TodayLow, TodayHigh;
            /// <summary>Per rayed crater, its pre-impact level on the composed ground less today's (null: none moved).</summary>
            public double[]? CraterShift;
            /// <summary>Today's pre-impact levels (null: none moved), so today's ground can be read again.</summary>
            public double[]? TodayCraterLevels;
            public int Reads;
            public List<LakeLevel>? Lakes;
        }

        private LevelState? _levels;

        /// <summary>
        /// One caldera read on one ground: its floor (the mean of its centre and six points halfway to the wall, as placed), the
        /// lowest of those, its rim (<see cref="RimPoints"/> points one caldera radius out: lowest, highest, mean), and its
        /// relief (highest less lowest of all the points). A lake's floor reads only the seven floor points.
        /// </summary>
        private struct CalderaGround
        {
            public double Floor, Lowest, RimLow, RimHigh, RimMean, Top, Bottom;
        }

        /// <summary>
        /// How much of a caldera is left, 0-1: its depth (the rim's mean over the floor's) now against today's, where today's is
        /// a depression, and its relief against today's. 1 where both are at least today's (identity terms, a constant shift), 0
        /// where the ground across it is flat (buried to its rim, by a plateau, a fill or a flood; within <see cref="DrainedM"/>,
        /// so the rounding of a fill to its level leaves nothing). Cosmetic: it only scales a hot caldera's glow and tone.
        /// </summary>
        private static double DepthLeft(in CalderaGround now, in CalderaGround today)
        {
            double depth = now.RimMean - now.Floor, depthToday = today.RimMean - today.Floor;
            double relief = now.Top - now.Bottom, reliefToday = today.Top - today.Bottom;
            double left = depthToday <= 0 || depth >= depthToday ? 1 : depth <= DrainedM ? 0 : depth / depthToday;
            if (relief < reliefToday) left = relief <= DrainedM ? 0 : Math.Min(left, relief / reliefToday);
            return left;
        }

        /// <summary>Points read per caldera: seven on its floor, then <see cref="RimPoints"/> on its rim.</summary>
        private const int CalderaPointCount = 7 + RimPoints, FloorPointCount = 7;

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

        /// <summary>One reading of ground <paramref name="g"/> for the levels (counted: tests check that identity terms make none).</summary>
        private double ReadLevel(TerrainPipeline g, double x, double y, double z)
        {
            _levels!.Reads++;
            return RawFresh(g, x, y, z, out _);
        }

        /// <summary>
        /// The caldera whose points start at <paramref name="at"/> (<see cref="CalderaPoints"/>) read on ground
        /// <paramref name="g"/>: its <paramref name="count"/> first points (the floor's seven, or all).
        /// </summary>
        private CalderaGround ReadCaldera(TerrainPipeline g, double[] pts, int at, int count)
        {
            var r = new CalderaGround();
            r.Floor = r.Lowest = r.Top = r.Bottom = ReadLevel(g, pts[at], pts[at + 1], pts[at + 2]);
            r.RimLow = double.PositiveInfinity;
            r.RimHigh = double.NegativeInfinity;
            double sum = 0;
            for (int j = 1; j < count; j++)
            {
                int o = at + 3 * j;
                double h = ReadLevel(g, pts[o], pts[o + 1], pts[o + 2]);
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
                }
            }
            r.Floor /= 7;
            r.RimMean = sum / RimPoints;
            return r;
        }

        // ---- declared bounds of the composed ground against today's ----

        /// <summary>True when term <paramref name="t"/>'s cap reaches region <paramref name="r"/> (always, without a cap).</summary>
        private static bool Reaches(Term t, in TermRegion r) => !t.HasCap || r.Nearest(t.CapX, t.CapY, t.CapZ) <= t.CapAngle + ReachSlack;

        /// <summary>True when the cap round unit vector (x, y, z) of least dot <paramref name="minDot"/> reaches region <paramref name="r"/>.</summary>
        private static bool CapReaches(double x, double y, double z, double minDot, in TermRegion r)
        {
            if (!(minDot > -1)) return true;
            if (minDot >= 1) minDot = 1;
            double angle = DetMath.Atan2(DetMath.Sqrt(Math.Max(0, 1 - minDot * minDot)), minDot);
            return r.Nearest(x, y, z) <= angle + ReachSlack;
        }

        /// <summary>
        /// True when a band |p · N| &lt; <paramref name="reach"/> (a rift's, along a great circle of normal N) can reach region
        /// <paramref name="r"/>: every direction of the region lies within a chord of its outer angle of the centre, so p · N
        /// differs from the centre's by no more than that chord (the band's ends are not tested: a bound, never a miss).
        /// </summary>
        private static bool BandReaches(double nx, double ny, double nz, double reach, in TermRegion r)
        {
            double q = r.X * nx + r.Y * ny + r.Z * nz;
            if (q < 0) q = -q;
            return q - TermRegion.Chord(r.Outer) < reach + 1e-12;
        }

        /// <summary>The plains of mesa fields and rift floors (each flattens part of the relief) reach region <paramref name="r"/>.</summary>
        private static bool FlattensIn(Placed lf, Legacy skip, in TermRegion r)
        {
            if ((skip & Legacy.Mesas) == 0)
                foreach (MesaField f in lf.Mesas)
                    if (CapReaches(f.X, f.Y, f.Z, f.MinDot, r)) return true;
            if ((skip & Legacy.RiftValleys) == 0)
                foreach (Rift t in lf.Rifts)
                    if (BandReaches(t.Nx, t.Ny, t.Nz, t.Reach, r)) return true;
            return false;
        }

        /// <summary>True when any landform of kind <paramref name="kind"/> (a landform legacy switch) reaches region <paramref name="r"/>.</summary>
        private static bool LandformIn(Placed lf, Legacy kind, in TermRegion r)
        {
            switch (kind)
            {
                case Legacy.DuneSeas:
                    foreach (Erg g in lf.Ergs) if (CapReaches(g.X, g.Y, g.Z, g.MinDot, r)) return true;
                    return false;
                case Legacy.Mesas:
                    foreach (MesaField f in lf.Mesas) if (CapReaches(f.X, f.Y, f.Z, f.MinDot, r)) return true;
                    return false;
                case Legacy.RiftValleys:
                    foreach (Rift t in lf.Rifts) if (BandReaches(t.Nx, t.Ny, t.Nz, t.Reach, r)) return true;
                    return false;
                case Legacy.FrostVents:
                    foreach (VentField f in lf.Vents) if (CapReaches(f.X, f.Y, f.Z, f.MinDot, r)) return true;
                    return false;
                case Legacy.RayedCraters:
                    foreach (RayCrater k in lf.Craters) if (CapReaches(k.X, k.Y, k.Z, k.MinDot, r)) return true;
                    return false;
                default:
                    return true;
            }
        }

        /// <summary>
        /// The change height term <paramref name="i"/> of <paramref name="p"/> declares over region <paramref name="r"/>, as the
        /// levels use it (<see cref="HeightTerm.Change"/>, for the heights it can meet): <see cref="HeightChange.None"/> where
        /// its cap misses the region, widened to 0 where the region leaves its cap (the term is the identity there). Null for a
        /// declaration the field cannot use (NaN, infinite, min above max, or one that throws): a problem is listed and the
        /// levels take the change as unbounded. Tests check every term's against its real change through this.
        /// </summary>
        internal static HeightChange? DeclaredChange(TerrainPipeline p, int i, in TermRegion r)
        {
            HeightTerm t = p.Heights[i];
            if (!Reaches(t, r)) return HeightChange.None;
            HeightChange c;
            try
            {
                c = t.Change(r, p.HeightLow[i], p.HeightHigh[i]);
            }
            catch (Exception e) when (!(e is OutOfMemoryException))
            {
                p.Problem(t.GetType().FullName + " failed to declare its change: " + e.GetType().Name + ": " + e.Message);
                return null;
            }
            if (!c.IsValid)
            {
                p.Problem(t.GetType().FullName + " declares an unusable change " + c);
                return null;
            }
            if (!t.HasCap || r.Farthest(t.CapX, t.CapY, t.CapZ) < t.CapAngle - ReachSlack) return c;
            return new HeightChange(Math.Min(0, c.Min), Math.Max(0, c.Max)); // part of the region lies outside the cap
        }

        /// <summary>The height terms of stage <paramref name="stage"/>, each adding its declared change (<see cref="DeclaredChange"/>).</summary>
        private static void AddTerms(TerrainPipeline p, Stage stage, in TermRegion r, ref double lo, ref double hi, ref bool open)
        {
            for (int i = p.HeightStart[(int)stage]; i < p.HeightStart[(int)stage + 1]; i++)
            {
                HeightChange? c = DeclaredChange(p, i, r);
                if (c == null)
                {
                    open = true;
                    continue;
                }
                lo += c.Value.Min;
                hi += c.Value.Max;
            }
        }

        /// <summary>
        /// Bounds of the composed ground less today's, [Min, Max], at every direction of region <paramref name="r"/>, from
        /// declarations only (no field is read): the ground the lava lakes lie on (<paramref name="landforms"/>: every
        /// landform but the lakes), or the ground without landforms (where rayed craters read their pre-impact levels).
        /// Stage by stage, as <see cref="RawComposed"/> runs:
        /// <list type="bullet">
        /// <item>substrate terms move the continent value by at most their <see cref="SubstrateTerm.MaxShift"/>: the continents
        /// follow by the amplitude times that, the ranges by at most their amplitude times six times that (the mountain mask's
        /// steepest slope), and the plains of mesa fields and rift floors (which flatten up to 0.9 of that relief) by 0.9 times
        /// both; dune sand lies up to a cut in the continent value, so a dune sea there leaves the change unbounded;</item>
        /// <item>a replaced legacy height term changes the ground by at most its own range where it reaches (the continents
        /// ±amplitude, 2.8 × with plains that flatten them; the ranges down by their amplitude; basins, volcanoes, canyons and
        /// today's crater scales by their depths and heights; a replaced landform reaching the region: unbounded);</item>
        /// <item>each height term adds its declared change (stages 1-5);</item>
        /// <item>today's basins scale everything before them by 0.5-1 (a change of either sign shrinks toward 0, never past
        /// it); every other legacy term and landform adds a height that does not depend on the height so far, so the change
        /// passes it unchanged; a rayed crater pulls the ground inside its rim toward its pre-impact level (a weighted mean),
        /// so there the change lies between the change before and its level's move (<paramref name="craterShift"/>, known:
        /// <see cref="FollowLevels"/> moves the level first).</item>
        /// </list>
        /// Never wider than the raw bounds allow (the composed range less today's). Unbounded: exactly that.
        /// </summary>
        private HeightChange GroundChange(TerrainPipeline p, in TermRegion r, bool landforms, double[]? craterShift, LevelState st)
        {
            Legacy skip = p.Replaced;
            Placed? lf = landforms ? _lf : null;
            double lo = 0, hi = 0, amp = _s.ContinentAmplitudeM, ranges = _s.HasMountains ? _s.MountainAmplitudeM : 0;
            bool open = false, flatten = lf != null && FlattensIn(lf, skip, r);
            // Stage 0: the substrate's shift of the continent value (clamped to [-1, 1] after, which only brings it closer).
            double shift = 0;
            foreach (SubstrateTerm t in p.Substrate)
            {
                if (!Reaches(t, r)) continue;
                double m;
                try
                {
                    m = t.MaxShift(r);
                }
                catch (Exception e) when (!(e is OutOfMemoryException))
                {
                    p.Problem(t.GetType().FullName + " failed to declare its shift: " + e.GetType().Name + ": " + e.Message);
                    open = true;
                    continue;
                }
                if (!(m >= 0) || double.IsInfinity(m))
                {
                    p.Problem(t.GetType().FullName + " declares an unusable shift " + m.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
                    open = true;
                    continue;
                }
                shift += m;
            }
            if (shift > 0)
            {
                shift = Math.Min(2, shift);
                double k = ((skip & Legacy.Continents) == 0 ? amp * shift : 0) +
                           ((skip & Legacy.RidgedRanges) == 0 ? ranges * Math.Min(1, 6 * shift) : 0);
                if (flatten) k *= 1.9;
                lo -= k;
                hi += k;
                if (lf != null && (skip & Legacy.DuneSeas) == 0 && LandformIn(lf, Legacy.DuneSeas, r)) open = true;
            }
            // Stage 1: replaced continents (c × amplitude, c in [-1, 1]; the plains flatten (c - its two largest octaves) ×
            // amplitude, up to 0.9 × 2 × amplitude) and ranges (0 to their amplitude; the plains flatten 0.9 of them).
            if ((skip & Legacy.Continents) != 0)
            {
                double a = flatten ? 2.8 * amp : amp;
                lo -= a;
                hi += a;
            }
            if ((skip & Legacy.RidgedRanges) != 0)
            {
                lo -= ranges;
                if (flatten) hi += 0.9 * ranges;
            }
            AddTerms(p, Stage.Base, r, ref lo, ref hi, ref open);
            // Stage 2: basins (h × (1 - 0.5 f) + rings - floors), volcanoes, canyons, mesas and rifts.
            if (_basins.Length > 0)
            {
                double depth = 0;
                bool any = false;
                foreach (Bowl b in _basins)
                    if (CapReaches(b.X, b.Y, b.Z, b.MinDot, r))
                    {
                        any = true;
                        depth += b.D;
                    }
                if (any)
                {
                    if ((skip & Legacy.Basins) == 0)
                    {
                        if (lo > 0) lo *= 0.5;
                        if (hi < 0) hi *= 0.5;
                    }
                    else
                    {
                        // Gone: today's 0.5 f × h (h today's continents and ranges) less the rings and floors (-0.42 to 1 × depth).
                        lo -= 0.5 * amp + (BasinRing + BasinInnerRing) * depth;
                        hi += 0.5 * (amp + ranges) + depth;
                    }
                }
            }
            if ((skip & Legacy.Volcanoes) != 0)
                foreach (Dome v in _volcanoes)
                    if (CapReaches(v.X, v.Y, v.Z, v.MinDot, r))
                    {
                        lo -= v.H;
                        hi += v.Dc;
                    }
            if ((skip & Legacy.Canyons) != 0)
                foreach (Trough t in _troughs)
                    if (BandReaches(t.Nx, t.Ny, t.Nz, 1.6 * t.W, r)) hi += t.D;
            if (lf != null && (((skip & Legacy.Mesas) != 0 && LandformIn(lf, Legacy.Mesas, r)) ||
                               ((skip & Legacy.RiftValleys) != 0 && LandformIn(lf, Legacy.RiftValleys, r)))) open = true;
            AddTerms(p, Stage.Constructs, r, ref lo, ref hi, ref open);
            // Stage 3: today's crater scales (gone: their rims and floors; the sand that buried them goes with them).
            if ((skip & Legacy.Craters) != 0)
                foreach (CraterField c in _craters)
                {
                    lo -= CraterField.RimHeight * c.MaxDepth * _radius;
                    hi += CraterField.FloorDepth * c.MaxDepth * _radius;
                }
            AddTerms(p, Stage.Craters, r, ref lo, ref hi, ref open);
            // Stages 4-5, then the younger landforms on top.
            if (lf != null && (skip & Legacy.DuneSeas) != 0 && LandformIn(lf, Legacy.DuneSeas, r)) open = true;
            AddTerms(p, Stage.Fills, r, ref lo, ref hi, ref open);
            AddTerms(p, Stage.Overprints, r, ref lo, ref hi, ref open);
            if (lf != null)
            {
                if ((skip & Legacy.FrostVents) != 0 && LandformIn(lf, Legacy.FrostVents, r)) open = true;
                if ((skip & Legacy.RayedCraters) != 0)
                {
                    if (LandformIn(lf, Legacy.RayedCraters, r)) open = true;
                }
                else
                    for (int i = 0; i < lf.Craters.Length; i++)
                    {
                        RayCrater k = lf.Craters[i];
                        double reach = RayLevelReach * k.Rc; // chord: inside it the ground is pulled toward the level
                        if (!CapReaches(k.X, k.Y, k.Z, 1 - 0.5 * reach * reach, r)) continue;
                        double d = craterShift != null ? craterShift[i] : 0;
                        if (d < lo) lo = d;
                        if (d > hi) hi = d;
                    }
            }
            double least = st.ComposedLow - st.TodayHigh, most = st.ComposedHigh - st.TodayLow;
            if (open || double.IsNaN(lo) || double.IsNaN(hi)) return new HeightChange(least, most);
            if (lo < least) lo = least;
            if (hi > most) hi = most;
            return lo <= hi ? new HeightChange(lo, hi) : new HeightChange(least, most);
        }

        /// <summary>How far, in crater radii (chord), a rayed crater pulls the ground to its pre-impact level (<c>RayCraters</c>: 0.8 + 0.35).</summary>
        private const double RayLevelReach = 1.15;

        /// <summary>
        /// The bounds of the composed ground less today's over region <paramref name="r"/> as the levels were worked out (tests and
        /// the census check them against both grounds read densely): <see cref="HeightChange.None"/> when the levels were not
        /// read again (nothing composed moves the ground).
        /// </summary>
        internal HeightChange GroundChangeAt(in TermRegion r, bool landforms = true)
        {
            if (_pipe == null || _levels == null) return HeightChange.None;
            return GroundChange(_pipe, r, landforms, _levels.CraterShift, _levels);
        }

        private readonly object _todayLock = new object();

        /// <summary>
        /// The raw height of the ground the lava lakes lie on (every landform but the lakes; tests and the census): the composed
        /// one, or today's (today's legacy terms, with today's rayed craters' levels). A composed field only.
        /// </summary>
        internal double LakeGroundAt(double x, double y, double z, bool today)
        {
            TerrainPipeline p = _pipe ?? throw new InvalidOperationException("a composed field only");
            if (!today) return RawFresh(p.WithoutLakes(), x, y, z, out _);
            double[]? levels = _levels?.TodayCraterLevels;
            if (levels == null || _lf == null) return RawFresh(p.TodayWithoutLakes(), x, y, z, out _);
            lock (_todayLock)
            {
                // Tests only: today's levels in for one reading (the field is not sampled elsewhere meanwhile).
                SwapCraterLevels(_lf, levels);
                try
                {
                    return RawFresh(p.TodayWithoutLakes(), x, y, z, out _);
                }
                finally
                {
                    SwapCraterLevels(_lf, levels);
                }
            }
        }

        /// <summary>What happened to a lava lake when the levels followed the composed ground.</summary>
        internal enum LakeFate : byte
        {
            /// <summary>Nothing composed moves its caldera or its level: today's lake, bit for bit, nothing read.</summary>
            Unchanged,
            /// <summary>Its level kept (the ground under it moved, its rim did not drop).</summary>
            Kept,
            /// <summary>Raised with its caldera and rim (a constant shift, an uplift).</summary>
            Raised,
            /// <summary>Lowered by the most its rim can have dropped.</summary>
            Lowered,
            /// <summary>No lava left: held under its floor, or a floor raised above it (buried).</summary>
            Dry,
            /// <summary>On an ocean body, under the sea, or a rim the composition can lower to it: the sea may flood in, so the lava is quenched.</summary>
            Flooded,
        }

        /// <summary>One lake's level as <see cref="FollowLevels"/> worked it out (tests and the census).</summary>
        internal readonly struct LakeLevel
        {
            public LakeLevel(int volcano, HeightChange ring, HeightChange outer, HeightChange disc, double rise, LakeFate fate)
            {
                Volcano = volcano;
                Ring = ring;
                Outer = outer;
                Disc = disc;
                Rise = rise;
                Fate = fate;
            }

            public int Volcano { get; }
            /// <summary>The bounds of the ground's change on the rim's ring (one caldera radius out), the ring at 1.5 radii, and the caldera.</summary>
            public HeightChange Ring { get; }
            public HeightChange Outer { get; }
            public HeightChange Disc { get; }
            /// <summary>The level's move (metres; up from today's).</summary>
            public double Rise { get; }
            public LakeFate Fate { get; }
        }

        /// <summary>Each lake's level as worked out on a composed field, in placement order (empty when the levels were not read again).</summary>
        internal IReadOnlyList<LakeLevel> LakeLevels => _levels?.Lakes ?? (IReadOnlyList<LakeLevel>)Array.Empty<LakeLevel>();

        /// <summary>Field readings the levels took at construction (0 when nothing composed reaches a landform's level).</summary>
        internal int LevelReads => _levels?.Reads ?? 0;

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
        /// The landforms' absolute levels on a composed field, and the share of each hot caldera left (surface features W6,
        /// "declared bounds"). A lava lake fills its caldera to a level, and a fresh rayed crater pulls the old surface inside its
        /// rim to its pre-impact level; both are heights read at placement from today's field.
        /// <para><b>Lava lakes follow bounds, not readings.</b> Every channel out of a caldera crosses the ring one caldera radius
        /// out, so a lake spills no higher than the lowest point of that ring. No reading of the composed ground can find that
        /// point (a notch narrower than the spacing between readings is missed, however dense: five reviews found one each time),
        /// so the level follows what the terms declare instead: <see cref="GroundChange"/> bounds the composed ground less
        /// today's at every direction of a region from each term's <see cref="HeightTerm.Change"/>, the substrate's
        /// <see cref="SubstrateTerm.MaxShift"/>, the replaced legacy terms' ranges and the rayed craters' moved levels. With m the
        /// least change over the rim's ring and over the ring at 1.5 radii (the lake must stay in a basin), the composed rim's
        /// lowest point is at least today's plus m, so a lake at today's level plus m stands no higher over it than today's lake
        /// stood over today's: <c>level - composed rim low ≤ today's level - today's rim low</c>, by construction, at every
        /// point of the ring, read or not. Where both rings and the whole caldera rose (m and the caldera's least change above
        /// 0: a constant shift, an uplift) the lake rises by the smaller; otherwise it never rises. A bound too low only lowers
        /// or drains a lake (a trough or fill that reaches a rim drains it: its change is bounded by the whole range of
        /// heights); none can leave lava above a breach.</para>
        /// <para>The floor is read (seven points, on both grounds) only to tell what is left: a lake left less than
        /// <see cref="DrainedM"/> over the lowest point of its floor (held under it, or a floor raised above its level, buried)
        /// is removed: no lava, no lava biome, no lake glow, not listed in <see cref="LavaLakes"/>. A level below every height the
        /// composed ground can have is dry without reading. On an ocean body KSP's sea covers every point below it, inside a
        /// rim or not, so a lake is quenched when its level drops under the sea (where today's is not) or when its rim's ring
        /// can drop at all and today's lowest ground less that drop lies under the sea: no bound shows the breach stays above
        /// it (today's rim can only be read, and readings miss notches). The floor alone going under the sea quenches nothing
        /// (the lava above it is still above the sea).</para>
        /// <para>Rayed craters (read first: a crater on a lake's rim pulls it): a crater whose rim ring the composition can move
        /// reads its pre-impact level again at the same eight points by the same formula from the composed ground without
        /// landforms, so it lands on a fill, not under it, and a constant shift moves it by exactly that much.</para>
        /// <para>Hot calderas: on lava and sulfur worlds every summit caldera glows; one the composition can move is read on
        /// both grounds and glows, darkens and walls in proportion to what is left (<see cref="DepthLeft"/>, cosmetic).</para>
        /// <para>Where the bounds say nothing moved (identity terms, terms elsewhere) nothing is read and the levels are today's,
        /// bit for bit. Placement draws nothing here; only the levels and the calderas' share change. Deterministic: the bounds
        /// are pure functions of the spec; every reading is a pure function of direction.</para>
        /// </summary>
        private void FollowLevels(TerrainPipeline p, double composedLow, double composedHigh)
        {
            Placed? lf = _lf;
            bool craters = lf != null && lf.Craters.Length > 0 && (p.Replaced & Legacy.RayedCraters) == 0;
            bool lakes = lf != null && lf.Lakes.Length > 0 && (p.Replaced & Legacy.LavaLakes) == 0;
            bool calderas = _hotCalderas && _volcanoes.Length > 0 && (p.Replaced & Legacy.Volcanoes) == 0;
            if (!craters && !lakes && !calderas) return;
            // _pipe is still null here, so RawMinM and RawMaxM are today's bounds.
            var st = _levels = new LevelState { ComposedLow = composedLow, ComposedHigh = composedHigh, TodayLow = RawMinM, TodayHigh = RawMaxM };

            // Rayed craters' pre-impact levels, where the ground without landforms around their rims can have moved.
            if (craters)
            {
                TerrainPipeline? bare = null;
                for (int i = 0; i < lf!.Craters.Length; i++)
                {
                    RayCrater k = lf.Craters[i];
                    var rim = new TermRegion(k.X, k.Y, k.Z, 0.95 * k.Rc, 0.95 * k.Rc); // where its eight rim points lie
                    if (GroundChange(p, rim, false, null, st).IsNone) continue;
                    bare ??= p.WithoutLandforms();
                    double sum = 0;
                    for (int j = 0; j < 8; j++)
                    {
                        var (x, y, z) = lf.CraterRims[8 * i + j];
                        sum += ReadLevel(bare, x, y, z);
                    }
                    st.TodayCraterLevels ??= TodayLevels(lf);
                    st.CraterShift ??= new double[lf.Craters.Length];
                    lf.Craters[i].H0 = sum / 8;
                    st.CraterShift[i] = lf.Craters[i].H0 - st.TodayCraterLevels[i];
                }
            }
            if (!lakes && !calderas) return;

            // Per lake, the bounds and what they decide; per volcano, how much of it must be read (0, its floor, or all of it).
            int n = _volcanoes.Length;
            var need = new int[n];
            var lakeRing = lakes ? new HeightChange[lf!.Lakes.Length] : Array.Empty<HeightChange>();
            var lakeOuter = new HeightChange[lakeRing.Length];
            var lakeDisc = new HeightChange[lakeRing.Length];
            var fate = new LakeFate[lakeRing.Length];
            var rise = new double[lakeRing.Length];
            double sea = -_s.SeaLevelOffsetM; // the sea's raw height
            for (int i = 0; i < lakeRing.Length; i++)
            {
                Lake k = lf!.Lakes[i];
                Dome v = _volcanoes[k.Volcano];
                lakeRing[i] = GroundChange(p, new TermRegion(v.X, v.Y, v.Z, v.Rc, v.Rc), true, st.CraterShift, st);
                lakeOuter[i] = GroundChange(p, new TermRegion(v.X, v.Y, v.Z, 1.5 * v.Rc, 1.5 * v.Rc), true, st.CraterShift, st);
                lakeDisc[i] = GroundChange(p, new TermRegion(v.X, v.Y, v.Z, 0, v.Rc), true, st.CraterShift, st);
                if (lakeRing[i].IsNone && lakeOuter[i].IsNone && lakeDisc[i].IsNone)
                {
                    fate[i] = LakeFate.Unchanged;
                    continue;
                }
                double m = Math.Min(lakeRing[i].Min, lakeOuter[i].Min);
                rise[i] = m <= 0 ? m : lakeDisc[i].Min > 0 ? Math.Min(m, lakeDisc[i].Min) : 0;
                double level = k.Level + rise[i];
                // Flooded (ocean bodies): a level the composition puts under the sea where today's is not, or a rim it can lower
                // under the sea (no bound shows today's rim, less the most it can drop, stays above it: today's rim can only be
                // read, and readings miss notches). Lakes the sea already reaches today keep today's rule (the census freezes them).
                if (_s.HasOcean && ((level < sea && !(k.Level < sea)) || (lakeRing[i].Min < 0 && st.TodayLow + lakeRing[i].Min < sea)))
                    fate[i] = LakeFate.Flooded;
                else if (rise[i] < 0 && level < composedLow + DrainedM) fate[i] = LakeFate.Dry; // below every height the ground can have
                else if (rise[i] == 0 && lakeDisc[i].IsNone) fate[i] = LakeFate.Unchanged; // caldera and level as today's (the moves lie beyond its rim)
                else
                {
                    fate[i] = rise[i] < 0 ? LakeFate.Lowered : rise[i] > 0 ? LakeFate.Raised : LakeFate.Kept;
                    need[k.Volcano] = Math.Max(need[k.Volcano], FloorPointCount);
                }
            }
            var hot = new HeightChange[calderas ? n : 0];
            for (int i = 0; i < hot.Length; i++)
            {
                Dome v = _volcanoes[i];
                hot[i] = GroundChange(p, new TermRegion(v.X, v.Y, v.Z, 0, v.Rc), true, st.CraterShift, st);
                if (!hot[i].IsNone) need[i] = CalderaPointCount;
            }

            // The readings: today's ground (with today's rayed craters' levels), then the composed one, the same points.
            double[]? pts = null;
            var todays = new CalderaGround[n];
            var nows = new CalderaGround[n];
            for (int i = 0; i < n; i++)
            {
                if (need[i] == 0) continue;
                pts ??= new double[n * CalderaPointCount * 3];
                CalderaPoints(_volcanoes[i], pts, i * CalderaPointCount * 3);
            }
            if (pts != null)
            {
                TerrainPipeline today = p.TodayWithoutLakes(), ground = p.WithoutLakes();
                if (st.TodayCraterLevels != null) SwapCraterLevels(lf!, st.TodayCraterLevels);
                try
                {
                    for (int i = 0; i < n; i++)
                        if (need[i] > 0) todays[i] = ReadCaldera(today, pts, i * CalderaPointCount * 3, need[i]);
                }
                finally
                {
                    if (st.TodayCraterLevels != null) SwapCraterLevels(lf!, st.TodayCraterLevels);
                }
                for (int i = 0; i < n; i++)
                    if (need[i] > 0) nows[i] = ReadCaldera(ground, pts, i * CalderaPointCount * 3, need[i]);
            }

            if (lakes)
            {
                var kept = new List<Lake>(lf!.Lakes.Length);
                st.Lakes = new List<LakeLevel>(lf.Lakes.Length);
                for (int i = 0; i < lf.Lakes.Length; i++)
                {
                    Lake k = lf.Lakes[i];
                    double rc = _volcanoes[k.Volcano].Rc;
                    if (fate[i] == LakeFate.Lowered || fate[i] == LakeFate.Raised || fate[i] == LakeFate.Kept)
                    {
                        // What is left: the level over the floor's lowest point, against today's (today's lakes on uneven floors can
                        // stand below all seven points, with lava between them).
                        CalderaGround r = nows[k.Volcano], t = todays[k.Volcano];
                        double level = k.Level + rise[i], margin = level - r.Lowest;
                        if (margin < DrainedM && (rise[i] < 0 || margin < k.Level - t.Lowest - DrainedM)) fate[i] = LakeFate.Dry;
                        else
                        {
                            // Today's lowest floor point (placed without the landforms), moved as the ground there moved; the lowest on
                            // the ground as it is where the level is under that.
                            k.Floor += r.Lowest - t.Lowest;
                            if (!(level > k.Floor)) k.Floor = r.Lowest;
                            k.Level = level;
                        }
                    }
                    st.Lakes.Add(new LakeLevel(k.Volcano, lakeRing[i], lakeOuter[i], lakeDisc[i], rise[i], fate[i]));
                    if (fate[i] == LakeFate.Dry || fate[i] == LakeFate.Flooded)
                    {
                        SetLakeDetail(lf, i, k.Volcano, rc, 0); // buried, dry or flooded: the dev readout keeps the placement, 0 m deep
                        continue;
                    }
                    kept.Add(k);
                    if (fate[i] != LakeFate.Unchanged) SetLakeDetail(lf, i, k.Volcano, rc, k.Level - k.Floor);
                }
                // The levels moved; a dry lake is gone. LakeInfo stays in placement order: nothing reads it by lake after this
                // (the constructor calls this once).
                lf.Lakes = kept.ToArray();
            }
            if (!calderas) return;
            double[]? left = null;
            for (int i = 0; i < n; i++)
            {
                if (hot[i].IsNone) continue;
                double l = DepthLeft(nows[i], todays[i]);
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

        /// <summary>Today's rayed craters' pre-impact levels (before any moves).</summary>
        private static double[] TodayLevels(Placed lf)
        {
            var a = new double[lf.Craters.Length];
            for (int i = 0; i < a.Length; i++) a[i] = lf.Craters[i].H0;
            return a;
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

        /// <summary>Each height term of <paramref name="stage"/> in turn: the range it meets kept (its declared change is asked over it), then its bounds applied.</summary>
        private static void ApplyBounds(TerrainPipeline p, Stage stage, ref double lo, ref double hi)
        {
            for (int i = p.HeightStart[(int)stage]; i < p.HeightStart[(int)stage + 1]; i++)
            {
                p.HeightLow[i] = lo;
                p.HeightHigh[i] = hi;
                p.Heights[i].Bounds.Apply(ref lo, ref hi);
            }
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
        /// is cleared except these:
        /// <list type="bullet">
        /// <item>the direction and <see cref="FieldContext.C"/>, which <see cref="RawComposed"/> sets before any term runs
        /// (the lean path in <see cref="Hook"/> at the first stage with terms, or in <see cref="EvaluateComposed"/> before the
        /// colour terms);</item>
        /// <item>the marks on a pipeline that reserved no slot, since no term can write one;</item>
        /// <item>the site hits the pipeline looks up, which <see cref="SiteSet.Find"/> rewrites whole before any term
        /// runs.</item>
        /// </list>
        /// Other site hits are cleared when a term wrote them (their Count is then above 0; untouched hits are the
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
            c.Filled = 0;
            if (p.HasMarks) c.Marks.Clear(); // no slot reserved: no term writes one
            if ((c.Provinces.Count | c.Units.Count | c.Plates.Count) != 0) ClearSites(p, ref c); // one test: hits are rarely written
            return s;
        }

        /// <summary>
        /// Clears the site hits a term wrote at the last vertex (<see cref="SiteHits"/> with Count above 0), except those the
        /// pipeline looks up itself, which <see cref="SiteSet.Find"/> rewrites whole before any term runs.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ClearSites(TerrainPipeline p, ref FieldContext c)
        {
            if (c.Provinces.Count != 0 && !p.LookUpProvinces) c.Provinces = default;
            if (c.Units.Count != 0 && !p.LookUpUnits) c.Units = default;
            if (c.Plates.Count != 0 && !p.LookUpPlates) c.Plates = default;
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
        /// height terms after each stage's legacy terms: <see cref="RawHooked"/> when nothing is replaced and nothing reshapes
        /// the substrate (<see cref="TerrainPipeline.Lean"/>), else <see cref="RawGeneral"/>. Both give the same heights and
        /// marks bit for bit on a lean pipeline (tests).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private double RawComposed(TerrainPipeline p, double x, double y, double z, out Marks mk, ref FieldContext ctx) =>
            p.Lean ? RawHooked(p, x, y, z, out mk, ref ctx) : RawGeneral(p, x, y, z, out mk, ref ctx);

        /// <summary>
        /// <see cref="RawComposed"/> for a lean pipeline (nothing replaced, no substrate term or site lookup): today's
        /// <see cref="Raw"/> statement for statement, with each height stage's terms after its legacy terms (<see cref="Hook"/>).
        /// Kept this close to today's so the composed path's fixed cost stays a few tests and the terms' calls (surface features
        /// plan, W6 row: "empty pipeline ≤ +0.02 µs mean"): it writes the context only at a stage with terms, and anything rarer
        /// is out of line. A change here must match <see cref="RawGeneral"/> (the tests compare the two bit for bit).
        /// </summary>
        private double RawHooked(TerrainPipeline p, double x, double y, double z, out Marks mk, ref FieldContext ctx)
        {
            int hs = p.HeightStages; // bit s: stage s has height terms
            mk = default;
            double cf = _s.ContinentFrequency;
            double c = _continents.Fbm(x * cf, y * cf, z * cf, _s.ContinentOctaves, Lacunarity, _s.ContinentGain);
            mk.C = c;
            double h = c * _s.ContinentAmplitudeM;
            double ridge = 0;
            if (_s.HasMountains)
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
            if ((hs & (1 << (int)Stage.Base)) != 0) h = Hook(p, (int)Stage.Base, ref ctx, ref mk, x, y, z, h);
            if (_basins.Length > 0) h = Basins(x, y, z, h, ref mk);
            if (_volcanoes.Length > 0)
            {
                h += Volcanoes(x, y, z, ref mk);
                if (_calderaLeft != null) mk.Caldera = CalderaMark(x, y, z); // a buried caldera leaves no glow
            }
            if (_troughs.Length > 0) h -= Canyons(x, y, z, ref mk);
            if (_lf != null) h = LandformsBeforeCraters(x, y, z, h, ref mk);
            if ((hs & (1 << (int)Stage.Constructs)) != 0) h = Hook(p, (int)Stage.Constructs, ref ctx, ref mk, x, y, z, h);
            double bowl = 0, bigBowl = 0, craters = 0;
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
            if ((hs & (1 << (int)Stage.Craters)) != 0) h = Hook(p, (int)Stage.Craters, ref ctx, ref mk, x, y, z, h);
            if (_lf == null)
            {
                if ((hs & (1 << (int)Stage.Fills)) != 0) h = Hook(p, (int)Stage.Fills, ref ctx, ref mk, x, y, z, h);
                if ((hs & (1 << (int)Stage.Overprints)) != 0) h = Hook(p, (int)Stage.Overprints, ref ctx, ref mk, x, y, z, h);
                return h;
            }
            // Today's younger landforms on top; with fill or overprint terms the dunes' sand buries the craters before them
            // and the dunes rise after them (RawGeneral's order), out of line.
            return (hs & FillsOrOverprints) == 0
                ? LandformsAfterCraters(x, y, z, h, craters, ref mk)
                : YoungerOverTerms(p, x, y, z, h, craters, ref mk, ref ctx);
        }

        private const int FillsOrOverprints = (1 << (int)Stage.Fills) | (1 << (int)Stage.Overprints);

        /// <summary>
        /// One stage's height terms on the lean path. Fills the context as <see cref="RawGeneral"/> has it at that stage, the
        /// first time this vertex, from the marks so far (<paramref name="mk"/>: the lean path sets the continent value and the
        /// ranges before the base stage and the bowls before the crater stage, and nothing changes them before the younger
        /// landforms): the direction, the continent value and the ranges before any term (<see cref="FieldContext.Filled"/> 1),
        /// and from the crater stage on the bowls today's craters left (2; earlier the bowls read 0, as the thread's context and
        /// a fresh one hold them). A term's own writes to those then stand, as there. Out of line: the lean path's own frame
        /// stays today's.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static double Hook(TerrainPipeline p, int stage, ref FieldContext ctx, ref Marks mk, double x, double y, double z, double h)
        {
            if (ctx.Filled == 0)
            {
                ctx.X = x;
                ctx.Y = y;
                ctx.Z = z;
                ctx.C = mk.C;
                ctx.Ridge = mk.Ridge;
                ctx.Filled = 1;
            }
            if (stage >= (int)Stage.Craters && ctx.Filled == 1)
            {
                ctx.Bowl = mk.Bowl;
                ctx.BigBowl = mk.BigBowl;
                ctx.Filled = 2;
            }
            HeightTerm[] t = p.StageHeights[stage];
            for (int i = 0; i < t.Length; i++)
            {
                HeightTerm term = t[i];
                if (term.Covers(x, y, z)) h = term.Apply(ref ctx, h);
            }
            return h;
        }

        /// <summary>
        /// <see cref="RawHooked"/> after the crater terms, on a body with today's landforms and fill or overprint terms: the
        /// dunes' sand buries the small craters, the fills and overprints run, then the dunes and the younger landforms
        /// (<see cref="RawGeneral"/>'s order, nothing replaced); then the bowls as the fresh rayed craters left them.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private double YoungerOverTerms(TerrainPipeline p, double x, double y, double z, double h, double craters, ref Marks mk, ref FieldContext ctx)
        {
            Placed lf = _lf!;
            int hs = p.HeightStages;
            double dunes = 0;
            bool sand = false;
            if (lf.Ergs.Length > 0)
            {
                double cover = SandAt(lf, x, y, z, ref mk, out dunes);
                if (cover > 0)
                {
                    h = h - 0.7 * cover * craters;
                    sand = true;
                }
            }
            if ((hs & (1 << (int)Stage.Fills)) != 0) h = Hook(p, (int)Stage.Fills, ref ctx, ref mk, x, y, z, h);
            if ((hs & (1 << (int)Stage.Overprints)) != 0) h = Hook(p, (int)Stage.Overprints, ref ctx, ref mk, x, y, z, h);
            if (sand) h += dunes;
            return YoungerLandforms(x, y, z, h, ref mk, Legacy.None);
        }

        /// <summary>
        /// <see cref="RawComposed"/> in general: replaced legacy terms skipped, the substrate (site lookups, substrate terms)
        /// reshaping the continent value. With no terms and nothing replaced, every operation is today's, in today's order.
        /// </summary>
        private double RawGeneral(TerrainPipeline p, double x, double y, double z, out Marks mk, ref FieldContext ctx)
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
            if (p.Lean)
            {
                // The lean height path fills the context only at stages with terms: the rest as RawGeneral leaves it.
                if (ctx.Filled == 0)
                {
                    ctx.X = x;
                    ctx.Y = y;
                    ctx.Z = z;
                    ctx.C = c;
                    ctx.Ridge = ridge;
                }
                if (ctx.Filled < 2 || _lf != null)
                {
                    ctx.Bowl = bowl;
                    ctx.BigBowl = bigBowl;
                }
            }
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
