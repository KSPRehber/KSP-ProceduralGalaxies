using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Surface.Composition;
using ProceduralGalaxies.Core.Surface.Features;
using ProceduralGalaxies.Core.Surface.State;

namespace ProceduralGalaxies.GoldenCheck.Terms
{
    /// <summary>
    /// Term stubs (surface features W6, the composition pipeline): SF 960-967, test features that add terms of every kind so
    /// the pipeline, its bounds, probes, marks, site sets, legacy switches and costs can be tested before real features exist.
    /// Their own registry (<see cref="Registry"/>), apart from W5's selection stubs; every solid body is eligible and none is
    /// ever rolled (chance 0): tests and tools put them on specs directly (<see cref="Spec"/>). Kept in one file because they
    /// are scaffolding, not features. Pure functions of direction like real terms: + − × ÷ and sqrt, no allocation per call.
    /// <list type="bullet">
    /// <item>SF-960 no-op terms: one identity term at every hook (substrate, heights at stages 1-5, colours at 1-7, a biome claim
    /// that never claims, material, glow). A version-5 spec holding only it evaluates exactly as version 4.</item>
    /// <item>SF-961 dome: an additive cap with a mark, colour, a biome claim (Mountains, rank 660), material and glow.</item>
    /// <item>SF-962 fill plain: a fill toward a level inside a cap (Fill bounds), with a mark, colour and a Basins claim.</item>
    /// <item>SF-963 plateau: a max-combined table inside a cap (Max bounds).</item>
    /// <item>SF-964 provinces: registers province and unit site sets; a substrate term moves the continent value by province
    /// (partition of unity) and a base colour term tints by province and unit.</item>
    /// <item>SF-965 crater swap: replaces today's craters and ranges with its own crater term (a mark, colour, a Craters claim).</item>
    /// <item>SF-966 palette swap: replaces today's palette and polar caps with its own base colour and cap.</item>
    /// <item>SF-967 one term: a single identity height term, so the field takes the composed path (its fixed cost, measured).</item>
    /// </list>
    /// </summary>
    public static class TermStubs
    {
        public const int NoOp = 960, Dome = 961, FillPlain = 962, Plateau = 963, Provinces = 964, CraterSwap = 965, PaletteSwap = 966, OneTerm = 967;

        /// <summary>Every term stub, in number order.</summary>
        public static readonly IReadOnlyList<int> Numbers = Array.AsReadOnly(new[] { NoOp, Dome, FillPlain, Plateau, Provinces, CraterSwap, PaletteSwap, OneTerm });

        /// <summary>The character the stub sets carry.</summary>
        public static readonly BodyCharacter Character =
            new BodyCharacter(Busyness.Moderate, Theme.Impact, Contrast.Normal, ReliefCharacter.Sharp, PaletteFamily.Basaltic, MareClass.None, 0);

        private static readonly Lazy<FeatureRegistry> Lazy = new Lazy<FeatureRegistry>(() => FeatureRegistry.Build(Types(), allowStubs: true));

        public static FeatureRegistry Registry => Lazy.Value;

        public static IEnumerable<Type> Types() => new[]
        {
            typeof(StubNoOpTerms), typeof(StubDome), typeof(StubFillPlain), typeof(StubPlateau), typeof(StubProvinces), typeof(StubCraterSwap),
            typeof(StubPaletteSwap), typeof(StubOneTerm),
        };

        /// <summary>Stub <paramref name="number"/>'s record for body key <paramref name="key"/> (its draws on its own stream).</summary>
        public static FeatureRecord Record(int number, ulong key)
        {
            FeatureDef d = Registry.Find(number) ?? throw new ArgumentException("SF-" + number + " is not a term stub");
            ulong hash = AddressHash.Combine(AddressHash.Combine(key, 0x5445_524D_5354_5542UL), (ulong)number); // "TERMSTUB"
            var r = new FeatureStream(hash);
            FeatureWriter w = FeatureWriter.ForTest(number, RecordFlags.None, AddressHash.Combine(hash, 1));
            d.Draw(null!, Character, ref r, w); // the stubs read no planet state
            return w.ToRecord();
        }

        /// <summary>A feature set of the stubs <paramref name="numbers"/> for body key <paramref name="key"/>.</summary>
        public static FeatureSet Set(ulong key, params int[] numbers)
        {
            var list = new List<FeatureRecord>();
            foreach (int n in numbers) list.Add(Record(n, key));
            return new FeatureSet(Character, list);
        }

        /// <summary>
        /// <paramref name="s"/> at surface version 5 (<see cref="FeatureSet.FirstVersion"/>) holding the stubs
        /// <paramref name="numbers"/> (none: the empty pipeline), keyed by the spec's seed.
        /// </summary>
        public static SurfaceSpec Spec(SurfaceSpec s, params int[] numbers) =>
            PipelineSpecs.WithVersion(s, FeatureSet.FirstVersion, numbers.Length == 0 ? FeatureSet.None : Set(s.Seed, numbers));

        public static double Smooth(double t) => t <= 0 ? 0 : t >= 1 ? 1 : t * t * (3 - 2 * t);

        /// <summary>The relief scale terms size themselves by: today's continent amplitude, at least 300 m.</summary>
        public static double Relief(SurfaceSpec s) => Math.Max(300, s.ContinentAmplitudeM);
    }

    /// <summary>A term stub: eligible on every solid body, never rolled.</summary>
    public abstract class TermStub : FeatureDef
    {
        public override Eligibility Needs(PlanetState s) => s.HasSolidSurface ? Eligibility.Eligible : Eligibility.No;

        public override double Chance(PlanetState s) => 0;

        protected static void Place(ref FeatureStream r, FeatureWriter w, double minRadius, double maxRadius)
        {
            r.UnitVector(out double x, out double y, out double z);
            w.Direction(x, y, z);
            w.Param(r.Range(minRadius, maxRadius));
        }
    }

    [Feature(960, "Stub no-op terms", Stage = Stage.Substrate, Tier = Tier.Rare, Cost = CostClass.Field, Channels = Channels.Height | Channels.Colour)]
    public sealed class StubNoOpTerms : TermStub
    {
        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w) { }

        public override void Compose(FeatureRecord record, ComposeContext context)
        {
            context.Add(new NoSubstrate());
            for (Stage st = Stage.Base; st <= Stage.Overprints; st++) context.Add(new NoHeight(st));
            for (Stage st = Stage.Base; st <= Stage.Glow; st++) context.Add(new NoColour(st));
            context.Add(new NoBiome());
            context.Add(new NoMaterial());
            context.Add(new NoGlow());
        }

        private sealed class NoSubstrate : SubstrateTerm
        {
            public override void Apply(ref FieldContext c) { }

            public override double MaxShift(in TermRegion region) => 0;
        }

        private sealed class NoHeight : HeightTerm
        {
            public NoHeight(Stage s) : base(s, HeightBounds.Add(0, 0)) { }

            public override double Apply(ref FieldContext c, double h) => h;

            public override HeightChange Change(in TermRegion region, double low, double high) => HeightChange.None;
        }

        private sealed class NoColour : ColourTerm
        {
            public NoColour(Stage s) : base(s) { }

            public override SurfaceColor Apply(ref FieldContext c, SurfaceColor col) => col;
        }

        private sealed class NoBiome : BiomeTerm
        {
            public NoBiome() : base(Stage.Base, BiomeCategory.Midlands, 500) { }

            public override bool Claims(ref FieldContext c) => false;
        }

        private sealed class NoMaterial : MaterialTerm
        {
            public NoMaterial() : base(Stage.Base) { }

            public override void Apply(ref FieldContext c, ref GroundMaterial m) { }
        }

        private sealed class NoGlow : GlowTerm
        {
            public NoGlow() : base(Stage.Glow) { }

            public override double Apply(ref FieldContext c, double glow) => glow;
        }
    }

    [Feature(967, "Stub one term", Stage = Stage.Base, Tier = Tier.Rare, Cost = CostClass.Field, Channels = Channels.Height)]
    public sealed class StubOneTerm : TermStub
    {
        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w) { }

        public override void Compose(FeatureRecord record, ComposeContext context) => context.Add(new Same());

        private sealed class Same : HeightTerm
        {
            public Same() : base(Stage.Base, HeightBounds.Add(0, 0)) { }

            public override double Apply(ref FieldContext c, double h) => h;

            public override HeightChange Change(in TermRegion region, double low, double high) => HeightChange.None;
        }
    }

    /// <summary>A cap's centre and chord radius from a record's first four values.</summary>
    internal readonly struct StubCap
    {
        public StubCap(FeatureRecord r)
        {
            X = r[0];
            Y = r[1];
            Z = r[2];
            R = r[3];
            MinDot = 1 - 0.5 * R * R;
        }

        public readonly double X, Y, Z, R, MinDot;

        /// <summary>The chord distance over the radius, s ≥ 0 (1 at the cap's rim).</summary>
        public double S(double x, double y, double z)
        {
            double d = 2 - 2 * (x * X + y * Y + z * Z);
            return Math.Sqrt(d > 0 ? d : 0) / R;
        }

        /// <summary>A direction at chord share <paramref name="s"/> of the radius from the centre (probes).</summary>
        public (double X, double Y, double Z) At(double s)
        {
            double ax = Math.Abs(X) < 0.9 ? 1 : 0, ay = ax == 1 ? 0 : 1;
            double tx = ay * Z, ty = -ax * Z, tz = ax * Y - ay * X; // a perpendicular: (ax, ay, 0) × centre
            double tn = Math.Sqrt(tx * tx + ty * ty + tz * tz);
            double a = s * R; // small: chord ≈ angle
            double px = X + a * tx / tn, py = Y + a * ty / tn, pz = Z + a * tz / tn, n = Math.Sqrt(px * px + py * py + pz * pz);
            return (px / n, py / n, pz / n);
        }
    }

    [Feature(961, "Stub dome", Stage = Stage.Constructs, Tier = Tier.Rare, Cost = CostClass.Cap,
        Channels = Channels.Height | Channels.Colour | Channels.Biome | Channels.Ground | Channels.Glow)]
    public sealed class StubDome : TermStub
    {
        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w)
        {
            Place(ref r, w, 0.08, 0.25);
            w.Param(r.Range(0.2, 0.8));
        }

        public override void Compose(FeatureRecord record, ComposeContext context)
        {
            var cap = new StubCap(record);
            double h = record[4] * TermStubs.Relief(context.Spec);
            int slot = context.Mark();
            context.Add(new Height(cap, h, slot));
            context.Add(new Colour(cap, slot, context.Spec.LowColor.Scaled(0.6)));
            context.Add(new Claim(cap, slot));
            context.Add(new Rock(cap, slot));
            context.Add(new Warm(cap, slot));
        }

        private sealed class Height : HeightTerm
        {
            private readonly StubCap _c;
            private readonly double _h;
            private readonly int _slot;

            public Height(StubCap c, double h, int slot) : base(Stage.Constructs, HeightBounds.Add(0, h))
            {
                _c = c;
                _h = h;
                _slot = slot;
                SetCap(c.X, c.Y, c.Z, c.MinDot);
            }

            public override double Apply(ref FieldContext c, double h)
            {
                double s = _c.S(c.X, c.Y, c.Z), t = 1 - s * s;
                if (t <= 0) return h;
                double w = t * t;
                c.Marks.Max(_slot, w);
                return h + _h * w;
            }

            /// <summary>Up by at most the height (the pipeline tests the cap).</summary>
            public override HeightChange Change(in TermRegion region, double low, double high) => ChangeFromBounds(low, high);

            public override void Probes(ICollection<(double X, double Y, double Z)> into)
            {
                into.Add((_c.X, _c.Y, _c.Z));
                into.Add(_c.At(0.5));
            }
        }

        private sealed class Colour : ColourTerm
        {
            private readonly int _slot;
            private readonly SurfaceColor _dark;

            public Colour(StubCap c, int slot, SurfaceColor dark) : base(Stage.Constructs)
            {
                _slot = slot;
                _dark = dark;
                SetCap(c.X, c.Y, c.Z, c.MinDot);
            }

            public override SurfaceColor Apply(ref FieldContext c, SurfaceColor col)
            {
                double m = c.Marks.Get(_slot);
                return m > 0 ? SurfaceColor.Lerp(col, _dark, 0.4 * m) : col;
            }
        }

        private sealed class Claim : BiomeTerm
        {
            private readonly int _slot;

            public Claim(StubCap c, int slot) : base(Stage.Constructs, BiomeCategory.Mountains, 660)
            {
                _slot = slot;
                SetCap(c.X, c.Y, c.Z, c.MinDot);
            }

            public override bool Claims(ref FieldContext c) => c.Marks.Get(_slot) > 0.5;
        }

        private sealed class Rock : MaterialTerm
        {
            private readonly int _slot;

            public Rock(StubCap c, int slot) : base(Stage.Constructs)
            {
                _slot = slot;
                SetCap(c.X, c.Y, c.Z, c.MinDot);
            }

            public override void Apply(ref FieldContext c, ref GroundMaterial m)
            {
                double v = 0.8 * c.Marks.Get(_slot);
                if (v > m.Rock) m.Rock = (float)v;
            }
        }

        private sealed class Warm : GlowTerm
        {
            private readonly int _slot;

            public Warm(StubCap c, int slot) : base(Stage.Glow)
            {
                _slot = slot;
                SetCap(c.X, c.Y, c.Z, c.MinDot);
            }

            public override double Apply(ref FieldContext c, double glow) => Math.Max(glow, 0.25 * c.Marks.Get(_slot));
        }
    }

    [Feature(962, "Stub fill plain", Stage = Stage.Fills, Tier = Tier.Rare, Cost = CostClass.Cap, Channels = Channels.Height | Channels.Colour | Channels.Biome)]
    public sealed class StubFillPlain : TermStub
    {
        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w)
        {
            Place(ref r, w, 0.15, 0.35);
            w.Param(r.Range(-0.3, 0.1));
        }

        public override void Compose(FeatureRecord record, ComposeContext context)
        {
            var cap = new StubCap(record);
            double level = context.LegacyRawHeight(cap.X, cap.Y, cap.Z) + record[4] * TermStubs.Relief(context.Spec);
            int slot = context.Mark();
            context.Add(new Fill(cap, level, slot));
            context.Add(new Tint(cap, slot, context.Spec.LowColor.Scaled(0.7)));
            context.Add(new Claim(cap, slot));
        }

        private sealed class Fill : HeightTerm
        {
            private readonly StubCap _c;
            private readonly double _level;
            private readonly int _slot;

            public Fill(StubCap c, double level, int slot) : base(Stage.Fills, HeightBounds.Fill(level, level))
            {
                _c = c;
                _level = level;
                _slot = slot;
                SetCap(c.X, c.Y, c.Z, c.MinDot);
            }

            public override double Apply(ref FieldContext c, double h)
            {
                double s = _c.S(c.X, c.Y, c.Z), w = TermStubs.Smooth(2 * (1 - s * s));
                if (w <= 0) return h;
                c.Marks.Max(_slot, w);
                return h + w * (_level - h);
            }

            /// <summary>Toward the level by a weight 0-1: down to it from the highest height, up to it from the lowest.</summary>
            public override HeightChange Change(in TermRegion region, double low, double high) => ChangeFromBounds(low, high);

            public override void Probes(ICollection<(double X, double Y, double Z)> into) => into.Add((_c.X, _c.Y, _c.Z));
        }

        private sealed class Tint : ColourTerm
        {
            private readonly int _slot;
            private readonly SurfaceColor _mare;

            public Tint(StubCap c, int slot, SurfaceColor mare) : base(Stage.Fills)
            {
                _slot = slot;
                _mare = mare;
                SetCap(c.X, c.Y, c.Z, c.MinDot);
            }

            public override SurfaceColor Apply(ref FieldContext c, SurfaceColor col)
            {
                double m = c.Marks.Get(_slot);
                return m > 0 ? SurfaceColor.Lerp(col, _mare, 0.6 * m) : col;
            }
        }

        private sealed class Claim : BiomeTerm
        {
            private readonly int _slot;

            public Claim(StubCap c, int slot) : base(Stage.Fills, BiomeCategory.Basins, 610)
            {
                _slot = slot;
                SetCap(c.X, c.Y, c.Z, c.MinDot);
            }

            public override bool Claims(ref FieldContext c) => c.Marks.Get(_slot) > 0.6;
        }
    }

    [Feature(963, "Stub plateau", Stage = Stage.Constructs, Tier = Tier.Rare, Cost = CostClass.Cap, Channels = Channels.Height)]
    public sealed class StubPlateau : TermStub
    {
        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w)
        {
            Place(ref r, w, 0.1, 0.25);
            w.Param(r.Range(0.3, 0.7));
        }

        public override void Compose(FeatureRecord record, ComposeContext context)
        {
            var cap = new StubCap(record);
            double top = Math.Max(context.LegacyRawHeight(cap.X, cap.Y, cap.Z), 0) + record[4] * TermStubs.Relief(context.Spec);
            // Below every height at the rim, so max(h, v) is h there and the table joins the ground without a step.
            double drop = top - context.LegacyRawMinM + 1;
            context.Add(new Table(cap, top, drop));
        }

        private sealed class Table : HeightTerm
        {
            private readonly StubCap _c;
            private readonly double _top, _drop;

            public Table(StubCap c, double top, double drop) : base(Stage.Constructs, HeightBounds.Max(top - drop, top))
            {
                _c = c;
                _top = top;
                _drop = drop;
                SetCap(c.X, c.Y, c.Z, c.MinDot);
            }

            public override double Apply(ref FieldContext c, double h)
            {
                double s = _c.S(c.X, c.Y, c.Z), k = TermStubs.Smooth(3 * (1 - s));
                double v = _top - _drop * (1 - k);
                return v > h ? v : h;
            }

            /// <summary>Combined by max: never down, up to the top from the lowest height.</summary>
            public override HeightChange Change(in TermRegion region, double low, double high) => ChangeFromBounds(low, high);

            public override void Probes(ICollection<(double X, double Y, double Z)> into) => into.Add((_c.X, _c.Y, _c.Z));
        }
    }

    [Feature(964, "Stub provinces", Stage = Stage.Substrate, Band = Band.Province, Tier = Tier.Rare, Cost = CostClass.Field,
        Channels = Channels.Height | Channels.Colour)]
    public sealed class StubProvinces : TermStub
    {
        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w)
        {
            w.Count(r.Int(3, 40));
            w.Param(r.Range(0.03, 0.1));
            w.Param(r.Range(0.05, 0.2));
        }

        public override void Compose(FeatureRecord record, ComposeContext context)
        {
            int n = (int)record[0];
            double band = record[1], contrast = record[2];
            var r = new FeatureStream(context.Seed(1));
            var xyz = new double[3 * n];
            var value = new double[n];
            var tone = new double[n];
            for (int k = 0; k < n; k++)
            {
                r.UnitVector(out xyz[3 * k], out xyz[3 * k + 1], out xyz[3 * k + 2]);
                value[k] = r.Range(-1, 1);
                tone[k] = r.Range(0.85, 1.15);
            }
            var units = new double[9];
            var unitTone = new double[3];
            for (int k = 0; k < 3; k++)
            {
                r.UnitVector(out units[3 * k], out units[3 * k + 1], out units[3 * k + 2]);
                unitTone[k] = r.Range(0.9, 1.1);
            }
            context.Sites(SiteRole.Provinces, new SiteSet(xyz, band));
            context.Sites(SiteRole.Units, new SiteSet(units, 0.2));
            context.Add(new Shift(value, contrast));
            context.Add(new Tone(tone, unitTone));
        }

        private sealed class Shift : SubstrateTerm
        {
            private readonly double[] _value;
            private readonly double _contrast;

            public Shift(double[] value, double contrast)
            {
                _value = value;
                _contrast = contrast;
            }

            public override void Apply(ref FieldContext c) => c.C += _contrast * c.Provinces.Blend(_value);

            /// <summary>The blend is a weighted mean of the values (a partition of unity), so it moves C by at most the contrast times the largest.</summary>
            public override double MaxShift(in TermRegion region)
            {
                double most = 0;
                foreach (double v in _value) most = Math.Max(most, Math.Abs(v));
                return _contrast * most;
            }
        }

        private sealed class Tone : ColourTerm
        {
            private readonly double[] _tone, _unit;

            public Tone(double[] tone, double[] unit) : base(Stage.Base)
            {
                _tone = tone;
                _unit = unit;
            }

            public override SurfaceColor Apply(ref FieldContext c, SurfaceColor col) => col.Scaled(c.Provinces.Blend(_tone) * c.Units.Blend(_unit));
        }
    }

    [Feature(965, "Stub crater swap", Stage = Stage.Craters, Tier = Tier.Rare, Cost = CostClass.Cap, Replaces = Legacy.Craters | Legacy.RidgedRanges,
        Channels = Channels.Height | Channels.Colour | Channels.Biome)]
    public sealed class StubCraterSwap : TermStub
    {
        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w)
        {
            w.Count(r.Int(4, 12));
            w.Param(r.Range(0.1, 0.3));
        }

        public override void Compose(FeatureRecord record, ComposeContext context)
        {
            int n = (int)record[0];
            double depth = record[1] * TermStubs.Relief(context.Spec);
            var r = new FeatureStream(context.Seed(1));
            var bowls = new StubCap[n];
            for (int k = 0; k < n; k++)
            {
                r.UnitVector(out double x, out double y, out double z);
                double radius = r.Range(0.05, 0.15);
                var w = FeatureWriter.ForTest(965);
                w.Direction(x, y, z).Param(radius);
                bowls[k] = new StubCap(w.ToRecord());
            }
            int slot = context.Mark();
            context.Add(new Bowls(bowls, depth, slot));
            context.Add(new Shade(slot));
            context.Add(new Claim(slot));
        }

        private sealed class Bowls : HeightTerm
        {
            private const double Rim = 0.25, RimWidth = 0.3;
            private readonly StubCap[] _b;
            private readonly double _d;
            private readonly int _slot;

            public Bowls(StubCap[] b, double d, int slot) : base(Stage.Craters, HeightBounds.Add(-d, Rim * d))
            {
                _b = b;
                _d = d;
                _slot = slot;
            }

            public override double Apply(ref FieldContext c, double h)
            {
                double low = 0, high = 0, bowl = 0;
                foreach (StubCap b in _b)
                {
                    double reach = 1 + RimWidth, minDot = 1 - 0.5 * reach * reach * b.R * b.R;
                    if (c.X * b.X + c.Y * b.Y + c.Z * b.Z < minDot) continue;
                    double s = b.S(c.X, c.Y, c.Z);
                    if (s < 1)
                    {
                        double f = s * s - 1;
                        if (f < low) low = f;
                        if (-f > bowl) bowl = -f;
                    }
                    double u = (s - 1) / RimWidth;
                    if (u > -1 && u < 1)
                    {
                        double ring = (1 - u * u) * (1 - u * u) * Rim;
                        if (ring > high) high = ring;
                    }
                }
                c.Marks.Max(_slot, bowl);
                return h + _d * (low + high);
            }

            /// <summary>
            /// Per bowl the region reaches: down to s² - 1 of the depth at its nearest point (s the chord over the radius), up to
            /// the rim where it reaches the ring (s below 1.3). Bowls it does not reach add nothing.
            /// </summary>
            public override HeightChange Change(in TermRegion region, double low, double high)
            {
                double least = 0, most = 0;
                foreach (StubCap b in _b)
                {
                    double s = region.NearestChord(b.X, b.Y, b.Z) / b.R; // rounding included
                    if (s >= 1 + RimWidth) continue;
                    if (s < 1) least = Math.Min(least, s <= 0 ? -1 : s * s - 1);
                    most = Rim;
                }
                double a = _d * least, b2 = _d * most;
                return new HeightChange(Math.Min(a, b2), Math.Max(a, b2));
            }

            public override void Probes(ICollection<(double X, double Y, double Z)> into)
            {
                foreach (StubCap b in _b) into.Add((b.X, b.Y, b.Z));
            }
        }

        private sealed class Shade : ColourTerm
        {
            private readonly int _slot;

            public Shade(int slot) : base(Stage.Craters) => _slot = slot;

            public override SurfaceColor Apply(ref FieldContext c, SurfaceColor col)
            {
                double m = c.Marks.Get(_slot);
                return m > 0 ? col.Scaled(1 - 0.2 * m) : col;
            }
        }

        private sealed class Claim : BiomeTerm
        {
            private readonly int _slot;

            public Claim(int slot) : base(Stage.Craters, BiomeCategory.Craters, 410) => _slot = slot;

            public override bool Claims(ref FieldContext c) => c.Marks.Get(_slot) > 0.3;
        }
    }

    [Feature(966, "Stub palette swap", Stage = Stage.Base, Tier = Tier.Rare, Cost = CostClass.Field, Replaces = Legacy.StylePalette | Legacy.PolarCaps,
        Channels = Channels.Colour)]
    public sealed class StubPaletteSwap : TermStub
    {
        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w)
        {
            for (int i = 0; i < 6; i++) w.Param(r.Range(0.1, 0.9));
            w.Param(r.Range(0.75, 0.95));
        }

        public override void Compose(FeatureRecord record, ComposeContext context)
        {
            context.Add(new Palette(new SurfaceColor(record[0], record[1], record[2]), new SurfaceColor(record[3], record[4], record[5])));
            context.Add(new Frost(record[6]));
        }

        private sealed class Palette : ColourTerm
        {
            private readonly SurfaceColor _low, _high;

            public Palette(SurfaceColor low, SurfaceColor high) : base(Stage.Base)
            {
                _low = low;
                _high = high;
            }

            public override SurfaceColor Apply(ref FieldContext c, SurfaceColor col) => SurfaceColor.Lerp(_low, _high, c.Band);
        }

        private sealed class Frost : ColourTerm
        {
            private readonly double _start;

            public Frost(double start) : base(Stage.Overprints) => _start = start;

            public override SurfaceColor Apply(ref FieldContext c, SurfaceColor col)
            {
                double lat = c.Y < 0 ? -c.Y : c.Y;
                double t = TermStubs.Smooth((lat - _start) * 10);
                return t > 0 ? SurfaceColor.Lerp(col, new SurfaceColor(0.93, 0.95, 0.98), t) : col;
            }
        }
    }
}
