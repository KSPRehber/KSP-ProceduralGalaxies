using System;
using ProceduralGalaxies.Core.Surface.Features;

namespace ProceduralGalaxies.Core.Surface.Composition
{
    // The contributions a feature makes to its body's terrain field (surface features plan SFD5 and SFD8, "Composition order
    // and masks"; wave 0 unit W6). A feature adds terms in FeatureDef.Compose; the TerrainField of a surface version 5 or
    // later runs them per vertex in the fixed stage order, between today's legacy terms. Terms are abstract classes, not
    // interfaces: KSP's Mono has no default interface members, and a virtual call is cheaper than an interface call there.
    //
    // Every term is part of a pure function of direction: only + - * /, Math.Floor, Math.Sqrt and DetMath, no allocation, no
    // state that changes after construction, no exceptions (TerrainField is shared across threads and called per PQS vertex).

    /// <summary>
    /// What every term has: its stage and an optional bounding cap. The pipeline tests the cap before calling the term (a dot
    /// product, about 1 ns), so a term placed on part of the body costs nothing elsewhere; a term with many instances culls
    /// them itself (a lattice or bucket search, research 30 §4.0).
    /// </summary>
    public abstract class Term
    {
        private double _cx, _cy, _cz, _minDot = -2, _capAngle = Math.PI;

        protected Term(Stage stage) => Stage = stage;

        /// <summary>Where the term runs in the composition order.</summary>
        public Stage Stage { get; }

        /// <summary>True when the term runs only inside a bounding cap (<see cref="SetCap"/>).</summary>
        public bool HasCap => _minDot > -2;

        /// <summary>
        /// Limits the term to directions whose dot product with the unit vector (<paramref name="x"/>, <paramref name="y"/>,
        /// <paramref name="z"/>) is at least <paramref name="minDot"/> (a cap of angular radius acos(minDot)). Call it from the
        /// term's constructor; the term must be the identity outside the cap (height and colour unchanged, no mark written).
        /// </summary>
        protected void SetCap(double x, double y, double z, double minDot)
        {
            if (double.IsNaN(minDot) || minDot < -1 || minDot > 1) throw new ArgumentOutOfRangeException(nameof(minDot));
            double n = x * x + y * y + z * z;
            if (double.IsNaN(n) || Math.Abs(n - 1) > 1e-9) throw new ArgumentException("the cap centre must be a unit vector");
            _cx = x;
            _cy = y;
            _cz = z;
            _minDot = minDot;
            _capAngle = Determinism.DetMath.Atan2(Determinism.DetMath.Sqrt(Math.Max(0, 1 - minDot * minDot)), minDot);
        }

        /// <summary>Whether direction (x, y, z) lies in the term's cap (always true without one). Inlined by the pipeline.</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        internal bool Covers(double x, double y, double z) => _minDot <= -2 || x * _cx + y * _cy + z * _cz >= _minDot;

        /// <summary>The cap's centre and the least dot product with it (<see cref="SetCap"/>); undefined without a cap.</summary>
        internal double CapX => _cx;
        internal double CapY => _cy;
        internal double CapZ => _cz;
        internal double CapMinDot => _minDot;

        /// <summary>The cap's angular radius (radians; π without a cap).</summary>
        internal double CapAngle => _capAngle;
    }

    /// <summary>
    /// How a height term changes the height so far, for the raw bounds (<see cref="TerrainField.RawMinM"/> and
    /// <see cref="TerrainField.RawMaxM"/>) only: the pipeline never applies it, the term's <see cref="HeightTerm.Apply"/> does.
    /// </summary>
    public enum HeightBlend : byte
    {
        /// <summary>h + v, v in [Low, High] (craters, constructs, overprints).</summary>
        Add = 0,
        /// <summary>max(h, v), v at most High (instances of one kind combined by max: plateaus, shields).</summary>
        Max = 1,
        /// <summary>min(h, v), v at least Low (instances combined by min: troughs, pits).</summary>
        Min = 2,
        /// <summary>h moved toward a level v in [Low, High] by a weight in [0, 1] (maria, lakes, plains filling to a level).</summary>
        Fill = 3,
        /// <summary>h × k, k in [Low, High] with Low ≥ 0 (burial, relaxation).</summary>
        Scale = 4,
    }

    /// <summary>A height term's declared effect on the range of heights (<see cref="HeightBlend"/>), in KSP metres.</summary>
    public readonly struct HeightBounds
    {
        public HeightBounds(HeightBlend blend, double low, double high)
        {
            if (!Enum.IsDefined(typeof(HeightBlend), blend)) throw new ArgumentOutOfRangeException(nameof(blend));
            if (double.IsNaN(low) || double.IsNaN(high) || double.IsInfinity(low) || double.IsInfinity(high) || low > high)
                throw new ArgumentException("bounds must be finite with low ≤ high");
            if (blend == HeightBlend.Scale && low < 0) throw new ArgumentException("a scale bound starts at 0 or more");
            Blend = blend;
            Low = low;
            High = high;
        }

        public HeightBlend Blend { get; }
        public double Low { get; }
        public double High { get; }

        public static HeightBounds Add(double low, double high) => new HeightBounds(HeightBlend.Add, low, high);
        public static HeightBounds Max(double low, double high) => new HeightBounds(HeightBlend.Max, low, high);
        public static HeightBounds Min(double low, double high) => new HeightBounds(HeightBlend.Min, low, high);
        public static HeightBounds Fill(double low, double high) => new HeightBounds(HeightBlend.Fill, low, high);
        public static HeightBounds Scale(double low, double high) => new HeightBounds(HeightBlend.Scale, low, high);

        /// <summary>
        /// The range of heights after the term, from the range [<paramref name="lo"/>, <paramref name="hi"/>] before it. Outer
        /// bounds: where the term does not reach (outside its cap, or with weight 0) the height passes unchanged, so the range
        /// before the term always stays inside the range after it (a max term never raises the lowest height, a min term never
        /// lowers the highest, a scale term keeps the unscaled range).
        /// </summary>
        public void Apply(ref double lo, ref double hi)
        {
            switch (Blend)
            {
                case HeightBlend.Add:
                    if (Low < 0) lo += Low;
                    if (High > 0) hi += High;
                    break;
                case HeightBlend.Max:
                    if (High > hi) hi = High;
                    break;
                case HeightBlend.Min:
                    if (Low < lo) lo = Low;
                    break;
                case HeightBlend.Fill:
                    if (Low < lo) lo = Low;
                    if (High > hi) hi = High;
                    break;
                case HeightBlend.Scale:
                    // k ≥ 0: the extremes of h × k lie at the corners.
                    double a = lo * Low, b = lo * High, c = hi * Low, d = hi * High;
                    double l = Math.Min(Math.Min(a, b), Math.Min(c, d)), h = Math.Max(Math.Max(a, b), Math.Max(c, d));
                    if (l < lo) lo = l;
                    if (h > hi) hi = h;
                    break;
            }
        }

        public override string ToString() => Blend + " [" + Low.ToString("G6", System.Globalization.CultureInfo.InvariantCulture) + ", " +
                                             High.ToString("G6", System.Globalization.CultureInfo.InvariantCulture) + "]";
    }

    /// <summary>
    /// A region of the unit sphere a term declares its change over (<see cref="HeightTerm.Change"/>,
    /// <see cref="SubstrateTerm.MaxShift"/>): the directions between <see cref="Inner"/> and <see cref="Outer"/> radians from
    /// a unit centre. A circle when the two are equal (a lava lake's rim ring), a cap when <see cref="Inner"/> is 0 (a caldera
    /// with its rim), an annulus between.
    /// </summary>
    public readonly struct TermRegion
    {
        public TermRegion(double x, double y, double z, double inner, double outer)
        {
            double n = x * x + y * y + z * z;
            if (double.IsNaN(n) || Math.Abs(n - 1) > 1e-9) throw new ArgumentException("the centre must be a unit vector");
            if (!(inner >= 0 && outer >= inner && outer <= Math.PI)) throw new ArgumentOutOfRangeException(nameof(outer), "0 ≤ inner ≤ outer ≤ π");
            X = x;
            Y = y;
            Z = z;
            Inner = inner;
            Outer = outer;
        }

        /// <summary>The centre (a unit vector).</summary>
        public double X { get; }
        public double Y { get; }
        public double Z { get; }

        /// <summary>The least and greatest angle from the centre, in radians.</summary>
        public double Inner { get; }
        public double Outer { get; }

        /// <summary>The angle between unit vectors a and b, 0 to π (DetMath: the same bits on every runtime).</summary>
        public static double Angle(double ax, double ay, double az, double bx, double by, double bz)
        {
            double cx = ay * bz - az * by, cy = az * bx - ax * bz, cz = ax * by - ay * bx;
            return Determinism.DetMath.Atan2(Determinism.DetMath.Sqrt(cx * cx + cy * cy + cz * cz), ax * bx + ay * by + az * bz);
        }

        /// <summary>
        /// The least angle (radians) from unit direction (x, y, z) to any direction of the region (0 inside it): a term placed
        /// at (x, y, z) with a reach of r radians touches the region only when this is at most r.
        /// </summary>
        public double Nearest(double x, double y, double z)
        {
            double d = Angle(X, Y, Z, x, y, z);
            return d < Inner ? Inner - d : d > Outer ? d - Outer : 0;
        }

        /// <summary>The greatest angle (radians) from unit direction (x, y, z) to the region, or more (never less): its far side.</summary>
        public double Farthest(double x, double y, double z) => Math.Min(Math.PI, Angle(X, Y, Z, x, y, z) + Outer);

        /// <summary>The chord (unit-sphere straight-line distance) of an angle: terms that measure by chord compare with it.</summary>
        public static double Chord(double angle) => 2 * Determinism.DetMath.Sin(0.5 * Math.Min(Math.PI, Math.Max(0, angle)));

        /// <summary>
        /// How much nearer than the true chord a term's own chord can come out: a chord computed as sqrt(2 - 2 p · c) loses
        /// all but about 4e-8 of its precision near the centre (2 - 2 p · c carries some 1e-15 of rounding). Subtract it before
        /// comparing a declared distance with a term's.
        /// </summary>
        public const double ChordSlack = 1e-7;

        /// <summary>
        /// The least chord from unit direction (x, y, z) to any direction of the region, less <see cref="ChordSlack"/> (never
        /// below 0): a term placed at (x, y, z) that measures its distance as sqrt(2 - 2 p · c) never finds a point of the
        /// region nearer than this, rounding included.
        /// </summary>
        public double NearestChord(double x, double y, double z) => Math.Max(0, Chord(Nearest(x, y, z)) - ChordSlack);

        public override string ToString() => "(" + X.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + ", " +
                                             Y.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + ", " +
                                             Z.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + ") " +
                                             Inner.ToString("G6", System.Globalization.CultureInfo.InvariantCulture) + "-" +
                                             Outer.ToString("G6", System.Globalization.CultureInfo.InvariantCulture) + " rad";
    }

    /// <summary>
    /// A height term's declared change over a region (<see cref="HeightTerm.Change"/>), in metres: the term changes the height
    /// by at least <see cref="Min"/> and at most <see cref="Max"/> everywhere in it.
    /// </summary>
    public readonly struct HeightChange
    {
        public HeightChange(double min, double max)
        {
            Min = min;
            Max = max;
        }

        /// <summary>No change at all (an identity term, or one that does not reach the region).</summary>
        public static readonly HeightChange None = new HeightChange(0, 0);

        public double Min { get; }
        public double Max { get; }

        /// <summary>True for a usable declaration: finite, Min ≤ Max.</summary>
        public bool IsValid => !double.IsNaN(Min) && !double.IsNaN(Max) && !double.IsInfinity(Min) && !double.IsInfinity(Max) && Min <= Max;

        /// <summary>True when the term changes nothing in the region.</summary>
        public bool IsNone => Min == 0 && Max == 0;

        public override string ToString() => "[" + Min.ToString("G6", System.Globalization.CultureInfo.InvariantCulture) + ", " +
                                             Max.ToString("G6", System.Globalization.CultureInfo.InvariantCulture) + "]";
    }

    /// <summary>
    /// Stage 0: a shared field other terms read (research 30 §4.1): it writes into the <see cref="FieldContext"/> (the
    /// continent value, site lookups at a warped position, climate coefficients), never the height. Runs before every other
    /// term, after the pipeline's own site lookups. Must keep <see cref="FieldContext.C"/> in [-1, 1] (the pipeline clamps it).
    /// </summary>
    public abstract class SubstrateTerm : Term
    {
        protected SubstrateTerm() : base(Stage.Substrate) { }

        public abstract void Apply(ref FieldContext c);

        /// <summary>
        /// The most the term moves the continent value <see cref="FieldContext.C"/> at any direction of
        /// <paramref name="region"/> (≥ 0, any context): 0 for a term that only looks up sites or writes other context fields
        /// there. The field turns it into a bound on the heights (continents, ranges, the plains that flatten them) for the
        /// levels it keeps (<see cref="HeightTerm.Change"/>). Same rules: cheap, deterministic, never NaN; the pipeline calls it
        /// only when the term's cap reaches the region.
        /// </summary>
        public abstract double MaxShift(in TermRegion region);
    }

    /// <summary>
    /// A height contribution at one of the height stages (<see cref="Stage.Base"/> to <see cref="Stage.Overprints"/>). It returns
    /// the new height from the height so far (raw KSP metres, before the sea-level offset) and may write its marks
    /// (<see cref="FieldContext.Marks"/>) for its colour, biome and material terms. Its <see cref="Bounds"/> must hold for every
    /// direction: the contract checks it over 100,000 directions on 20 bodies, and the field's raw bounds are built from them.
    /// </summary>
    public abstract class HeightTerm : Term
    {
        protected HeightTerm(Stage stage, HeightBounds bounds) : base(stage)
        {
            if (stage < Stage.Base || stage > Stage.Overprints)
                throw new ArgumentOutOfRangeException(nameof(stage), "height terms run at stages Base to Overprints");
            Bounds = bounds;
        }

        public HeightBounds Bounds { get; }

        public abstract double Apply(ref FieldContext c, double h);

        /// <summary>
        /// Directions where the term reaches its extremes (a summit, a floor, a narrow trough's axis), for the generator's
        /// height bounds and biome list (a 2,048-point sample misses narrow features), and for tests and previews. Called once,
        /// at construction.
        /// </summary>
        public virtual void Probes(System.Collections.Generic.ICollection<(double X, double Y, double Z)> into) { }

        /// <summary>
        /// The declared change (surface features W6, "declared bounds"): the least and greatest the term changes the height,
        /// <c>Apply(c, h) - h</c>, at every direction of <paramref name="region"/> (with any context) and for every height so
        /// far <c>h</c> in [<paramref name="low"/>, <paramref name="high"/>] (the field's raw bounds at the term's place in the
        /// stages: every height the term can meet anywhere). A true bound, never inside the real range: 0 for an identity term,
        /// [0, +] for a term that only raises (a dome, a plateau combined by max), [-depth, rim] where a crater's bowl reaches
        /// the region, [0, rim] where only its raised rim does, (0, 0) where none of its instances reach it. A term whose change
        /// depends on the height so far (combined by min, max or fill, a scale) bounds it with [low, high], which is wide: a
        /// trough, fill or relaxation that reaches a lava lake's rim then lowers the lake far, usually draining it, unless the
        /// term knows better (a fill whose weight is 0 over the region). <see cref="ChangeFromBounds"/> gives the answer
        /// <see cref="Bounds"/> implies, which is always true but ignores the region.
        /// <para>Why: absolute levels on a composed field follow these bounds, not readings of the composed ground (no reading
        /// finds a notch narrower than its spacing). A lava lake stays no higher over the lowest point of its caldera rim than
        /// today's lake stood over today's: every channel out crosses the rim's ring, the ground there moved by at least the
        /// sum of the terms' least changes over that ring, and the lake drops by that much (<c>TerrainComposed.cs</c>,
        /// <c>FollowLevels</c>). A bound too low drains a lake that could have stayed; a bound too high leaves lava above a
        /// breach. The feature contract checks every term's declaration against its real change over sampled regions.</para>
        /// <para>Rules: cheap (no field reads, no allocation; called at construction, a few times per lava lake, hot
        /// caldera and rayed crater), deterministic (+ - * /, Math.Sqrt, DetMath; the same answer on .NET and Mono), never NaN.
        /// The pipeline calls it only when the term's cap reaches the region, and widens the answer to 0 when the region
        /// leaves the cap; a term without a cap that places instances culls them itself (<see cref="TermRegion.Nearest"/>).</para>
        /// </summary>
        public abstract HeightChange Change(in TermRegion region, double low, double high);

        /// <summary>
        /// The change <see cref="Bounds"/> implies for heights so far in [<paramref name="low"/>, <paramref name="high"/>],
        /// anywhere: add [Low, High]; max: up to the top above <paramref name="low"/>; min: down to the floor below
        /// <paramref name="high"/>; fill: both; scale: (k - 1) h at the corners. 0 is always inside (where the term does not
        /// reach). True for any term whose bounds hold, but blind to where the term acts: a term placed on part of the body
        /// does better by testing the region.
        /// </summary>
        protected HeightChange ChangeFromBounds(double low, double high)
        {
            HeightBounds b = Bounds;
            double down = 0, up = 0;
            switch (b.Blend)
            {
                case HeightBlend.Add:
                    down = b.Low;
                    up = b.High;
                    break;
                case HeightBlend.Max:
                    up = b.High - low;
                    break;
                case HeightBlend.Min:
                    down = b.Low - high;
                    break;
                case HeightBlend.Fill:
                    down = b.Low - high;
                    up = b.High - low;
                    break;
                case HeightBlend.Scale:
                    double a = (b.Low - 1) * low, c = (b.Low - 1) * high, d = (b.High - 1) * low, e = (b.High - 1) * high;
                    down = Math.Min(Math.Min(a, c), Math.Min(d, e));
                    up = Math.Max(Math.Max(a, c), Math.Max(d, e));
                    break;
            }
            return new HeightChange(Math.Min(0, down), Math.Max(0, up));
        }
    }

    /// <summary>
    /// A colour contribution at one of the colour stages (<see cref="Stage.Base"/> to <see cref="Stage.Glow"/>): returns the new
    /// colour from the colour so far. Runs after the height is final, so <see cref="FieldContext.Height"/>,
    /// <see cref="FieldContext.Band"/>, the noises and the marks are set. Channels stay in 0-1 (the field clamps them anyway).
    /// </summary>
    public abstract class ColourTerm : Term
    {
        protected ColourTerm(Stage stage) : base(stage)
        {
            if (stage < Stage.Base || stage > Stage.Glow) throw new ArgumentOutOfRangeException(nameof(stage), "colour terms run at stages Base to Glow");
        }

        public abstract SurfaceColor Apply(ref FieldContext c, SurfaceColor col);
    }

    /// <summary>
    /// A biome claim (plan "Contributions": a category, existing ones reused, and a priority). Claims are consulted in the
    /// order of <see cref="Rank"/> against today's chain (<see cref="BiomeRank"/>): a claim outranks every legacy rule ranked
    /// below it; equal ranks go to the legacy rule, then to the term composed first. The category is listed on the body only
    /// where the generator's biome sample finds it (<see cref="SurfaceSpec.BiomeMask"/>), as every category is.
    /// </summary>
    public abstract class BiomeTerm : Term
    {
        protected BiomeTerm(Stage stage, BiomeCategory category, int rank) : base(stage)
        {
            if (!Enum.IsDefined(typeof(BiomeCategory), category)) throw new ArgumentOutOfRangeException(nameof(category));
            if (rank < BiomeRank.MinTerm || rank > BiomeRank.MaxTerm)
                throw new ArgumentOutOfRangeException(nameof(rank), "term ranks are " + BiomeRank.MinTerm + "-" + BiomeRank.MaxTerm);
            Category = category;
            Rank = rank;
        }

        public BiomeCategory Category { get; }
        public int Rank { get; }

        /// <summary>True when the point belongs to the category (usually a mark above a threshold).</summary>
        public abstract bool Claims(ref FieldContext c);
    }

    /// <summary>A ground material contribution (the ground map's weights, <see cref="GroundMaterial"/>), after today's.</summary>
    public abstract class MaterialTerm : Term
    {
        protected MaterialTerm(Stage stage) : base(stage) { }

        public abstract void Apply(ref FieldContext c, ref GroundMaterial m);
    }

    /// <summary>A glow contribution (0-1, <see cref="SurfaceSample.Glow"/>), after today's: returns the new glow.</summary>
    public abstract class GlowTerm : Term
    {
        protected GlowTerm(Stage stage) : base(stage) { }

        public abstract double Apply(ref FieldContext c, double glow);
    }

    /// <summary>
    /// Today's biome chain as ranks (the order of <c>TerrainField.Evaluate</c>'s rules, highest first), so a
    /// <see cref="BiomeTerm"/> can say where it sits: a term ranked 620 outranks basins (600) but not volcanoes (650).
    /// </summary>
    public static class BiomeRank
    {
        public const int Water = 1000, Shores = 950, Poles = 900, LavaLake = 850, RayCrater = 800, Canyons = 750, RiftFloor = 700, Volcanoes = 650,
            Basins = 600, Vents = 550, Mesas = 500, Dunes = 450, Craters = 400, Mountains = 350, Rays = 300, Bands = 0;

        /// <summary>The range a term may claim: above the height bands, below the sea.</summary>
        public const int MinTerm = 1, MaxTerm = 999;
    }
}
