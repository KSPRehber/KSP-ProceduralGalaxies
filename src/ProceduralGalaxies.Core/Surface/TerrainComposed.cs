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
    /// exactly as version 4 (tests). The landforms' absolute levels (lava lakes, rayed craters' pre-impact level) follow
    /// the composed field (<see cref="FollowLevels"/>).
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
            if (p.MovesBeforeFills && _lf != null) FollowLevels(p);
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
        /// The landforms' absolute levels on a composed field. A lava lake fills its caldera to a level, and a fresh rayed
        /// crater pulls the old surface inside its rim to the pre-impact level; both are heights read at placement from today's
        /// field without landforms (the caldera floor's mean plus the fill; the mean around the rim). When something composed
        /// moves heights before stage 4 (<see cref="TerrainPipeline.MovesBeforeFills"/>), they are read again at the same
        /// points by the same formulas from the composed heights of stages 0-3 without landforms, so a lake stays in its
        /// caldera and a crater floor stays below the plain however the ground under them moved (a constant shift moves both by
        /// exactly that much). A lake also stays below the lowest point of its caldera rim (eight points one caldera radius
        /// out), as today's lake stood (a lake above a notch in today's rim keeps that much): where a construct buried the
        /// caldera, the lava is gone. With nothing that moves the ground under them (identity terms) the levels are today's,
        /// bit for bit. Placement draws nothing here; only the levels change.
        /// </summary>
        private void FollowLevels(TerrainPipeline p)
        {
            Placed lf = _lf!;
            bool craters = lf.Craters.Length > 0 && (p.Replaced & Legacy.RayedCraters) == 0;
            bool lakes = lf.Lakes.Length > 0 && (p.Replaced & Legacy.LavaLakes) == 0;
            if (!craters && !lakes) return;
            TerrainPipeline now = p.BeforeLandforms();
            if (craters)
                for (int i = 0; i < lf.Craters.Length; i++)
                {
                    double sum = 0;
                    for (int j = 0; j < 8; j++)
                    {
                        var (x, y, z) = lf.CraterRims[8 * i + j];
                        sum += RawFresh(now, x, y, z, out _);
                    }
                    lf.Craters[i].H0 = sum / 8;
                }
            if (!lakes) return;
            TerrainPipeline today = p.TodayBeforeLandforms();
            for (int i = 0; i < lf.Lakes.Length; i++)
            {
                ref Lake k = ref lf.Lakes[i];
                var (fx, fy, fz) = lf.LakeFloors[7 * i];
                double floor = RawFresh(now, fx, fy, fz, out _), lowest = floor;
                for (int j = 1; j < 7; j++)
                {
                    (fx, fy, fz) = lf.LakeFloors[7 * i + j];
                    double hj = RawFresh(now, fx, fy, fz, out _);
                    floor += hj;
                    if (hj < lowest) lowest = hj;
                }
                floor /= 7;
                Dome v = _volcanoes[k.Volcano];
                double level = floor + _s.Landforms.LavaLakeFill * v.Dc;
                if (level != k.Level)
                {
                    // Below the rim's lowest point, or as far above it as today's lake stood.
                    Perpendicular(v.X, v.Y, v.Z, 0.31, 0.83, 0.47, out double e1x, out double e1y, out double e1z);
                    double e2x = v.Y * e1z - v.Z * e1y, e2y = v.Z * e1x - v.X * e1z, e2z = v.X * e1y - v.Y * e1x;
                    double cr = DetMath.Cos(v.Rc), sr = DetMath.Sin(v.Rc), rimNow = double.PositiveInfinity, rimToday = double.PositiveInfinity;
                    for (int j = 0; j < 8; j++)
                    {
                        double a = j * DetMath.TwoPi / 8, ca = DetMath.Cos(a), sa = DetMath.Sin(a);
                        double x = cr * v.X + sr * (ca * e1x + sa * e2x), y = cr * v.Y + sr * (ca * e1y + sa * e2y), z = cr * v.Z + sr * (ca * e1z + sa * e2z);
                        rimNow = Math.Min(rimNow, RawFresh(now, x, y, z, out _));
                        rimToday = Math.Min(rimToday, RawFresh(today, x, y, z, out _));
                    }
                    double top = rimNow + Math.Max(0, k.Level - rimToday);
                    if (level > top) level = top;
                }
                k.Level = level;
                k.Floor = lowest;
                int info = lf.LakeInfo[i];
                LandformInfo old = lf.Info[info];
                lf.Info[info] = new LandformInfo(old.Kind, old.X, old.Y, old.Z, old.Tx, old.Ty, old.Tz, old.RadiusM, old.ScaleM, old.SizeM,
                    LakeDetail(k.Volcano, v.Rc * Math.Max(1, _s.RadiusM), level - lowest));
            }
        }

        // ---- bounds ----

        /// <summary>
        /// The raw range through the stages, each legacy term at its stage unless replaced, each height term by its declared
        /// bounds (<see cref="HeightBounds.Apply"/>). Today's landforms add their whole range (<c>Up</c>, <c>Down</c>) with the
        /// constructs, and again after the craters when a max, min, fill or scale term sits between (the younger landforms
        /// then act on its result).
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
            if (landforms && NonAdditive(p, Stage.Constructs, Stage.Craters))
            {
                lo -= _lf!.Down;
                hi += _lf.Up;
            }
            ApplyBounds(p, Stage.Fills, ref lo, ref hi);
            ApplyBounds(p, Stage.Overprints, ref lo, ref hi);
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
            if (_volcanoes.Length > 0 && (skip & Legacy.Volcanoes) == 0) h += Volcanoes(x, y, z, ref mk);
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
            // Stage 4: dunes, vents, rayed craters and lava lakes; then fills. Stage 5: overprints.
            if (_lf != null) h = YoungerLandforms(x, y, z, h, craters, ref mk, skip);
            if ((hs & (1 << (int)Stage.Fills)) != 0) h = p.RunHeights((int)Stage.Fills, ref ctx, h);
            if ((hs & (1 << (int)Stage.Overprints)) != 0) h = p.RunHeights((int)Stage.Overprints, ref ctx, h);
            return h;
        }

        /// <summary><see cref="LandformsBeforeCraters"/> with replaced kinds skipped.</summary>
        private double OlderLandforms(double x, double y, double z, double h, ref Marks mk, Legacy skip)
        {
            Placed lf = _lf!;
            if (lf.Mesas.Length > 0 && (skip & Legacy.Mesas) == 0) h = Mesas(lf, x, y, z, h, ref mk);
            if (lf.Rifts.Length > 0 && (skip & Legacy.RiftValleys) == 0) h = Rifts(lf, x, y, z, h, ref mk);
            return h;
        }

        /// <summary><see cref="LandformsAfterCraters"/> with replaced kinds skipped.</summary>
        private double YoungerLandforms(double x, double y, double z, double h, double craters, ref Marks mk, Legacy skip)
        {
            Placed lf = _lf!;
            if (lf.Ergs.Length > 0 && (skip & Legacy.DuneSeas) == 0) h = Dunes(lf, x, y, z, h, craters, ref mk);
            if (lf.Vents.Length > 0 && (skip & Legacy.FrostVents) == 0) h = Vents(lf, x, y, z, h, ref mk);
            if (lf.Craters.Length > 0 && (skip & Legacy.RayedCraters) == 0) h = RayCraters(lf, x, y, z, h, ref mk);
            if (lf.Lakes.Length > 0 && (skip & Legacy.LavaLakes) == 0) h = Lakes(lf, x, y, z, h, ref mk);
            return h;
        }

        /// <summary>
        /// Today's <see cref="Evaluate"/> with the colour stages, biome claims, glow and material terms (plan "Composition
        /// order and masks"): base colour (today's palette and accent, unless replaced) then stage-1 terms; today's feature
        /// colours (bowls, basins, volcanoes, canyons, landforms) then stages 2-4; today's mottle; today's polar cap (unless
        /// replaced) then stage 5; the seabed then stage 6 (liquids and life); lava lakes then stage 7 (glow). Biome claims
        /// are weighed against today's chain by rank; glow and material terms follow today's.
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
            if (_lf != null) col = LandformColor(col, mk, v);
            if ((cs & TerrainPipeline.ConstructsToFills) != 0) col = p.RunColours((int)Stage.Constructs, (int)Stage.Fills, ref ctx, col);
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
