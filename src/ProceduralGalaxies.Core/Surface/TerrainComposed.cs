using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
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
    /// exactly as version 4 (tests).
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
        internal double RawHeightM(double x, double y, double z) => Raw(x, y, z, out _);

        /// <summary>The biome category at a direction before the name lookup (tests: claims and replacements).</summary>
        internal BiomeCategory CategoryAt(double x, double y, double z)
        {
            Evaluate(x, y, z, out BiomeCategory cat, false, out _);
            return cat;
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
        /// The per-thread context a composed evaluation works in. Zeroing a fresh 480-byte <see cref="FieldContext"/> on the
        /// stack costs about 40 ns per sample under Mono (measured: 57 ns against 12 ns for this slot, W6 report), most of
        /// the composed path's fixed cost, so each thread keeps one and clears only what one vertex sets: the scalars and the
        /// marks every time, everything when the slot moves to another pipeline. Site hits of a registered role are fully
        /// rewritten per vertex; those of the others stay zero. A context therefore reads exactly as a zeroed one would.
        /// </summary>
        private sealed class ContextSlot
        {
            public FieldContext Ctx;
            public int Owner;
            /// <summary>In use on this thread (a term that samples a field, or one that threw): the caller then uses a stack context.</summary>
            public bool Busy;
        }

        [ThreadStatic] private static ContextSlot? _slot;

        /// <summary>This thread's context, cleared for one vertex of <paramref name="p"/>, or null when it is in use.</summary>
        private static ContextSlot? TakeSlot(TerrainPipeline p)
        {
            ContextSlot s = _slot ?? (_slot = new ContextSlot());
            if (s.Busy) return null;
            s.Busy = true;
            if (s.Owner != p.Id)
            {
                s.Ctx = default;
                s.Owner = p.Id;
                return s;
            }
            ref FieldContext c = ref s.Ctx;
            c.Ridge = c.Bowl = c.BigBowl = c.Height = c.Band = c.Noise = c.Pattern = c.Cap = 0;
            c.Marks = default;
            return s;
        }

        /// <summary><see cref="Raw"/> for a composed field: its own frame, so today's path never touches a context.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private double RawPipe(double x, double y, double z, out Marks mk)
        {
            ContextSlot? s = TakeSlot(_pipe!);
            if (s == null)
            {
                var ctx = default(FieldContext);
                return RawComposed(x, y, z, out mk, ref ctx);
            }
            double h = RawComposed(x, y, z, out mk, ref s.Ctx);
            s.Busy = false;
            return h;
        }

        /// <summary>
        /// Today's <see cref="Raw"/>, stage by stage, with the legacy terms a feature replaces skipped and the features'
        /// height terms after each stage's legacy terms. With no terms and nothing replaced, every operation is today's, in
        /// today's order.
        /// </summary>
        private double RawComposed(double x, double y, double z, out Marks mk, ref FieldContext ctx)
        {
            TerrainPipeline p = _pipe!;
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
            if (s == null)
            {
                var ctx = default(FieldContext);
                return EvaluateComposed(x, y, z, out cat, wantMaterial, out material, ref ctx);
            }
            SurfaceSample r = EvaluateComposed(x, y, z, out cat, wantMaterial, out material, ref s.Ctx);
            s.Busy = false;
            return r;
        }

        private SurfaceSample EvaluateComposed(double x, double y, double z, out BiomeCategory cat, bool wantMaterial, out GroundMaterial material,
            ref FieldContext ctx)
        {
            TerrainPipeline p = _pipe!;
            Legacy skip = p.Replaced;
            int cs = p.ColourStages; // bit s: stage s has colour terms
            double h = Bound(RawComposed(x, y, z, out Marks mk, ref ctx) + _s.SeaLevelOffsetM);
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
