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

        /// <summary>Points on a caldera's rim (one caldera radius out) the lake levels and the calderas' share left are read at.</summary>
        private const int RimPoints = 16;

        /// <summary>
        /// Per volcano, the share of its caldera left on the composed ground (0-1; <see cref="FollowLevels"/>), or null when
        /// every caldera is whole (nothing composed, or nothing that moves the ground under them): a buried hot caldera then
        /// glows, darkens and walls only in proportion (<see cref="CalderaMark"/>). Set once, in the constructor.
        /// </summary>
        private double[]? _calderaLeft;

        /// <summary>
        /// One caldera read on one ground: its floor (the mean of its centre and six points halfway to the wall, as placed), the
        /// lowest of those, its rim (<see cref="RimPoints"/> points one caldera radius out: lowest, highest, mean), and its
        /// relief (highest less lowest of all of them).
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

        /// <summary>The caldera whose points start at <paramref name="at"/> (<see cref="CalderaPoints"/>) read on ground <paramref name="g"/>.</summary>
        private CalderaGround ReadCaldera(TerrainPipeline g, double[] pts, int at)
        {
            var r = new CalderaGround();
            r.Floor = r.Lowest = r.Top = r.Bottom = RawFresh(g, pts[at], pts[at + 1], pts[at + 2], out _);
            r.RimLow = double.PositiveInfinity;
            r.RimHigh = double.NegativeInfinity;
            double rim = 0;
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
                    rim += h;
                }
            }
            r.Floor /= 7;
            r.RimMean = rim / RimPoints;
            return r;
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
        /// <para>A lake also stays below the lowest of <see cref="RimPoints"/> points on its caldera rim (one caldera radius out).
        /// Today's lake may stand above a notch in today's rim (about one golden lake in four, by up to about 600 m where today's
        /// caldera sits on a slope; more where a rift crosses it): it keeps that much only in proportion to the caldera left
        /// (<see cref="RimLeft"/>: its depth, its relief and its rim's relief against today's). A caldera buried flat (a
        /// plateau, a fill, a flood) or with its rim cut flat (a trough, a graben, a plain lapping over it) keeps none: its lava
        /// stands at most brim-full. A lake left less than <see cref="DrainedM"/> over the lowest point of its floor (held under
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
            if (lakes || calderas)
            {
                read = new bool[n];
                for (int i = 0; i < n; i++) read[i] = calderas;
                if (lakes)
                    foreach (Lake k in lf!.Lakes) read[k.Volcano] = true;
                pts = new double[n * CalderaPointCount * 3];
                todays = new CalderaGround[n];
                TerrainPipeline today = p.TodayWithoutLakes();
                for (int i = 0; i < n; i++)
                {
                    if (!read[i]) continue;
                    CalderaPoints(_volcanoes[i], pts, i * CalderaPointCount * 3);
                    todays[i] = ReadCaldera(today, pts, i * CalderaPointCount * 3);
                }
            }
            if (craters)
            {
                TerrainPipeline now = p.WithoutLandforms();
                for (int i = 0; i < lf!.Craters.Length; i++)
                {
                    double sum = 0;
                    for (int j = 0; j < 8; j++)
                    {
                        var (x, y, z) = lf.CraterRims[8 * i + j];
                        sum += RawFresh(now, x, y, z, out _);
                    }
                    lf.Craters[i].H0 = sum / 8;
                }
            }
            if (read == null) return;
            TerrainPipeline ground = p.WithoutLakes();
            var nows = new CalderaGround[n];
            for (int i = 0; i < n; i++)
                if (read[i]) nows[i] = ReadCaldera(ground, pts!, i * CalderaPointCount * 3);
            if (lakes)
            {
                var kept = new List<Lake>(lf!.Lakes.Length);
                double sea = -_s.SeaLevelOffsetM; // the sea's raw height
                for (int i = 0; i < lf.Lakes.Length; i++)
                {
                    Lake k = lf.Lakes[i];
                    double rc = _volcanoes[k.Volcano].Rc;
                    CalderaGround r = nows[k.Volcano], t = todays![k.Volcano];
                    double level = k.Level + (r.Floor - t.Floor); // today's level over the floor's mean, kept
                    double allowance = Math.Max(0, k.Level - t.RimLow) * RimLeft(r, t);
                    bool held = level - r.RimLow > allowance;
                    if (held) level = r.RimLow + allowance;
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
