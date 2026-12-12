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
        private double _cx, _cy, _cz, _minDot = -2;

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
        }

        /// <summary>Whether direction (x, y, z) lies in the term's cap (always true without one). Inlined by the pipeline.</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        internal bool Covers(double x, double y, double z) => _minDot <= -2 || x * _cx + y * _cy + z * _cz >= _minDot;

        /// <summary>The cap's centre and the least dot product with it (<see cref="SetCap"/>); undefined without a cap.</summary>
        internal double CapX => _cx;
        internal double CapY => _cy;
        internal double CapZ => _cz;
        internal double CapMinDot => _minDot;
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
    /// Stage 0: a shared field other terms read (research 30 §4.1): it writes into the <see cref="FieldContext"/> (the
    /// continent value, site lookups at a warped position, climate coefficients), never the height. Runs before every other
    /// term, after the pipeline's own site lookups. Must keep <see cref="FieldContext.C"/> in [-1, 1] (the pipeline clamps it).
    /// </summary>
    public abstract class SubstrateTerm : Term
    {
        protected SubstrateTerm() : base(Stage.Substrate) { }

        public abstract void Apply(ref FieldContext c);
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
        /// height bounds and biome list (a 2,048-point sample misses narrow features), for the levels the field reads (see
        /// <see cref="FeatureWidth"/>), and for tests and previews. Called once, at construction.
        /// </summary>
        public virtual void Probes(System.Collections.Generic.ICollection<(double X, double Y, double Z)> into) { }

        /// <summary>
        /// The narrowest feature the term makes, as an angle on the unit sphere (radians): a trough's or pit's floor, a crater's
        /// rim. The field reads some levels on rings: a lava lake spills where its caldera rim is lowest, so the composed rim is
        /// read on the caldera's ring (one caldera radius out) at the turn nearest the term's cap centre, at least twice per this
        /// width along the arc of the ring the term's cap covers, at the turns of the term's probes near the ring
        /// (<see cref="ProbesNear"/>), at 96 turns all round, and the lowest of those are refined along the ring. So a breach
        /// in the rim (a pit, a crater, a graben crossing it anywhere, off its centre or between any fixed points) is found
        /// if it is at least this wide or probed. 0, the default: the term's features are about as wide as its cap's radius
        /// (a term without a cap: no narrower than a 96th of the ring). A term with narrower features declares this width, or
        /// probes on them (a pit's floor; points along a trough's axis no further apart than its floor is wide). Read once,
        /// at construction.
        /// </summary>
        public virtual double FeatureWidth => 0;

        /// <summary>
        /// The term's probes within <paramref name="reach"/> radians of unit direction (x, y, z), for reading a level there
        /// (a lava lake's caldera rim, see <see cref="FeatureWidth"/>). The default lists <see cref="Probes"/> and keeps those
        /// within reach; a term with very many instances (a crater population) overrides it with its own cull and may list
        /// only some of them in <see cref="Probes"/>. Called at construction only.
        /// </summary>
        public virtual void ProbesNear(double x, double y, double z, double reach, System.Collections.Generic.ICollection<(double X, double Y, double Z)> into)
        {
            var all = new System.Collections.Generic.List<(double X, double Y, double Z)>();
            Probes(all);
            double minDot = Determinism.DetMath.Cos(Math.Min(Math.PI, reach)); // DetMath: the cull decides which probes are read
            foreach (var p in all)
                if (p.X * x + p.Y * y + p.Z * z >= minDot - 1e-12) into.Add(p);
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
