using System;
using System.Collections.Generic;
using System.Globalization;
using ProceduralGalaxies.Core.Astro;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Orbits;
using ProceduralGalaxies.Core.Sky;

namespace ProceduralGalaxies.Core.Flight
{
    /// <summary>
    /// What a layout is centred on (docs/flying-plan.md FD16, FD18): a star (the player's system), or in deep space a point
    /// given as a base position plus an offset in metres in the layout frame. A point is never stored as one
    /// <see cref="GalaxyPosition"/>: its sector-local light-years have a double step of about 134 m at 64 ly, while a base star
    /// plus a metre offset keeps a ship's own precision (about 4 m at 3e16 m).
    /// </summary>
    public sealed class LayoutAnchor : IEquatable<LayoutAnchor>
    {
        private LayoutAnchor(Vbid? star, GalaxyPosition position, Double3 offsetM)
        {
            Star = star;
            Position = position;
            OffsetM = offsetM;
        }

        /// <summary>The anchor star; null for a point anchor.</summary>
        public Vbid? Star { get; }

        /// <summary>The anchor's base in the galaxy: the star's position, or the point's base (a star near it).</summary>
        public GalaxyPosition Position { get; }

        /// <summary>A point anchor's offset from <see cref="Position"/>, in the layout frame, metres; zero for a star.</summary>
        public Double3 OffsetM { get; }

        public bool IsPoint => Star == null;

        public static LayoutAnchor OnStar(Vbid star, GalaxyPosition position) =>
            new LayoutAnchor(star ?? throw new ArgumentNullException(nameof(star)), position, Double3.Zero);

        /// <summary>A point <paramref name="offsetM"/> (layout frame, metres) from <paramref name="basePosition"/>.</summary>
        public static LayoutAnchor AtPoint(GalaxyPosition basePosition, Double3 offsetM = default) => new LayoutAnchor(null, basePosition, offsetM);

        /// <summary>
        /// The anchor as one line for the save (<c>GalaxyScenario</c>'s LAYOUT node): "star &lt;vbid&gt; sx sy sz lx ly lz" or
        /// "point sx sy sz lx ly lz ox oy oz", every double with all its bits (G17). <see cref="TryParse"/> reads it back
        /// bit-exactly, so a reloaded layout places every star exactly where it was.
        /// </summary>
        public string ToText()
        {
            string pos = Position.Sector.X.ToString(CultureInfo.InvariantCulture) + " " + Position.Sector.Y.ToString(CultureInfo.InvariantCulture) + " " +
                         Position.Sector.Z.ToString(CultureInfo.InvariantCulture) + " " + Exact(Position.LocalXLy) + " " + Exact(Position.LocalYLy) + " " +
                         Exact(Position.LocalZLy);
            return Star != null
                ? "star " + Star + " " + pos
                : "point " + pos + " " + Exact(OffsetM.X) + " " + Exact(OffsetM.Y) + " " + Exact(OffsetM.Z);
        }

        public static bool TryParse(string? text, out LayoutAnchor? anchor)
        {
            anchor = null;
            if (string.IsNullOrWhiteSpace(text)) return false;
            string[] parts = text!.Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            int at;
            Vbid? star = null;
            if (parts.Length == 8 && parts[0] == "star")
            {
                if (!Vbid.TryParse(parts[1], out star) || star == null) return false;
                at = 2;
            }
            else if (parts.Length == 10 && parts[0] == "point") at = 1;
            else return false;
            if (!long.TryParse(parts[at], NumberStyles.Integer, CultureInfo.InvariantCulture, out long sx) ||
                !long.TryParse(parts[at + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out long sy) ||
                !long.TryParse(parts[at + 2], NumberStyles.Integer, CultureInfo.InvariantCulture, out long sz) ||
                !Num(parts[at + 3], out double lx) || !Num(parts[at + 4], out double ly) || !Num(parts[at + 5], out double lz))
                return false;
            var position = new GalaxyPosition(new SectorCoord(sx, sy, sz), lx, ly, lz);
            if (star != null)
            {
                anchor = OnStar(star, position);
                return true;
            }
            if (!Num(parts[at + 6], out double ox) || !Num(parts[at + 7], out double oy) || !Num(parts[at + 8], out double oz)) return false;
            anchor = AtPoint(position, new Double3(ox, oy, oz));
            return true;
        }

        private static bool Num(string s, out double v) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v);

        // "R" round-trips on .NET Core; on .NET Framework (KSP's Mono profile) "G17" is the reliable one.
        private static string Exact(double v) => v.ToString("G17", CultureInfo.InvariantCulture);

        public bool Equals(LayoutAnchor? other) =>
            other != null && Position.Equals(other.Position) && OffsetM.Equals(other.OffsetM) &&
            (Star == null ? other.Star == null : Star.Equals(other.Star));

        public override bool Equals(object? obj) => obj is LayoutAnchor a && Equals(a);
        public override int GetHashCode() => Position.GetHashCode();
        public override string ToString() => (Star != null ? Star.ToString() : "point " + OffsetM + " m from") + " " + Position;
    }

    /// <summary>A star (or Kerbol) placed in a layout: its id, galactic position, position about the root, and SOI.</summary>
    public sealed class LayoutStar
    {
        public LayoutStar(Vbid id, GalaxyPosition galactic, Double3 positionM, double sphereOfInfluenceM)
        {
            Id = id ?? throw new ArgumentNullException(nameof(id));
            Galactic = galactic;
            PositionM = positionM;
            SphereOfInfluenceM = sphereOfInfluenceM;
        }

        public Vbid Id { get; }
        public GalaxyPosition Galactic { get; }

        /// <summary>Position about the root, in the layout frame, metres.</summary>
        public Double3 PositionM { get; }

        public double SphereOfInfluenceM { get; }
    }

    /// <summary>A star to show in a layout: id, galactic position and SOI (FD20).</summary>
    public readonly struct ShownStar
    {
        public ShownStar(Vbid id, GalaxyPosition position, double sphereOfInfluenceM = FlightConstants.StarSoiM)
        {
            Id = id ?? throw new ArgumentNullException(nameof(id));
            Position = position;
            SphereOfInfluenceM = sphereOfInfluenceM;
        }

        public Vbid Id { get; }
        public GalaxyPosition Position { get; }
        public double SphereOfInfluenceM { get; }

        /// <summary>A star with the SOI KSP gives it (<see cref="Systems.GalaxyObjects.SphereOfInfluenceM"/>: the centre's exception included).</summary>
        public static ShownStar Of(Vbid id, GalaxyPosition position) => new ShownStar(id, position, Systems.GalaxyObjects.SphereOfInfluenceM(id));
    }

    /// <summary>Numbers shared by the real-scale layout (docs/flying-plan.md FD7, FD16, FD18, FD20).</summary>
    public static class FlightConstants
    {
        /// <summary>The anchor sits this far from the root, where positions are exact to about 2 mm (exp-root's ring radius).</summary>
        public const double RingRadiusM = 1e13;

        /// <summary>Metres per light-year (Julian year, IAU).</summary>
        public const double MetresPerLy = Units.LightYear;

        /// <summary>Speed of light, m/s.</summary>
        public const double SpeedOfLight = 299_792_458.0;

        /// <summary>A star's SOI at real scale: the mapper's ProxyStar SOI, unchanged (FD20; <c>PoolLimits.Default</c>).</summary>
        public const double StarSoiM = 4e12;

        /// <summary>Kerbol's SOI, re-asserted after spawn (FD20).</summary>
        public const double KerbolSoiM = 4e12;

        /// <summary>The central black hole's SOI exception (deep-sky plan DS11; <see cref="Systems.GalacticCentre.SphereOfInfluenceM"/>).</summary>
        public const double CentralBlackHoleSoiM = Systems.GalacticCentre.SphereOfInfluenceM;

        /// <summary>A ship farther than this from the root (positions coarsen to about 2 m) is re-anchored on itself (FD18).</summary>
        public const double DeepSpaceReanchorM = 1e16;

        /// <summary>Unloaded stars load for an arriving ship at this many SOIs from their position (FD7).</summary>
        public const double ApproachSoiMultiple = 10;

        /// <summary>
        /// The root's gravitational parameter, m³/s²: small, so orbits about it are frozen in practice (a star 1e13 m out moves
        /// 10 m/s; 1e18 m out, 3 cm/s), yet ships in the gap still have a body to orbit (research 29, R4).
        /// </summary>
        public const double RootMu = 1e15;
    }

    /// <summary>
    /// Real positions about KSP's root (docs/flying-plan.md FD16, FD18). The anchor sits at (0, <see cref="FlightConstants.RingRadiusM"/>, 0)
    /// about the root; every other position is the anchor's plus its galactic offset from the anchor, turned by home's sky
    /// frame (FD10) and scaled to metres. Offsets are taken sector-first (<see cref="GalaxyPosition.DeltaTo"/>), so a star
    /// near the anchor is exact to its own double step however far the anchor is from the galactic centre.
    /// <para><b>Layout frame:</b> home's system frame (<see cref="SkyFrame"/>: right-handed, +z home's north, the frame KSP's
    /// orbits are written in about Kerbol). The plugin writes these vectors as orbit state vectors about the root.</para>
    /// Pure and thread-safe.
    /// </summary>
    public sealed class GalaxyLayout
    {
        /// <summary>Where the anchor sits about the root.</summary>
        public static readonly Double3 AnchorPositionM = new Double3(0, FlightConstants.RingRadiusM, 0);

        private readonly GalaxyParameters _p;

        public GalaxyLayout(GalaxyParameters parameters, LayoutAnchor anchor) : this(parameters, anchor, SkyFrame.Home) { }

        /// <summary>A layout turned by <paramref name="frame"/> (galactic to layout axes); the product uses home's (FD10).</summary>
        public GalaxyLayout(GalaxyParameters parameters, LayoutAnchor anchor, SkyRotation frame)
        {
            _p = parameters ?? throw new ArgumentNullException(nameof(parameters));
            Anchor = anchor ?? throw new ArgumentNullException(nameof(anchor));
            Frame = frame;
        }

        public LayoutAnchor Anchor { get; }
        public SkyRotation Frame { get; }
        public GalaxyParameters Parameters => _p;

        /// <summary>The offset from the anchor to <paramref name="position"/>, in the layout frame, metres.</summary>
        public Double3 OffsetFromAnchorM(GalaxyPosition position)
        {
            var (x, y, z) = Anchor.Position.DeltaTo(position, _p);
            Double3 fromBase = x == 0 && y == 0 && z == 0 ? Double3.Zero : Frame.Apply(new Double3(x, y, z)) * FlightConstants.MetresPerLy;
            return Anchor.OffsetM == Double3.Zero ? fromBase : fromBase - Anchor.OffsetM;
        }

        /// <summary>Where <paramref name="position"/> sits about the root, in the layout frame, metres.</summary>
        public Double3 PositionM(GalaxyPosition position)
        {
            Double3 offset = OffsetFromAnchorM(position);
            return offset == Double3.Zero ? AnchorPositionM : AnchorPositionM + offset;
        }

        /// <summary>
        /// Where a place given as a point (base plus offset, as a point anchor) plus <paramref name="plusM"/> sits about the
        /// root. The offsets are taken against each other first, so a point on this layout's own base (a point made from this
        /// layout's anchor, as FD18 re-anchors are) lands to the double step of its distance from the anchor place, however
        /// far the base is (STATUS R23); a point on another base is good to that base's distance's step.
        /// </summary>
        public Double3 PointM(LayoutAnchor point, Double3 plusM = default)
        {
            if (point == null) throw new ArgumentNullException(nameof(point));
            var (x, y, z) = Anchor.Position.DeltaTo(point.Position, _p);
            Double3 near = (point.OffsetM - Anchor.OffsetM) + plusM;
            if (x == 0 && y == 0 && z == 0) return AnchorPositionM + near;
            return AnchorPositionM + (Frame.Apply(new Double3(x, y, z)) * FlightConstants.MetresPerLy + near);
        }

        /// <summary>The inverse: a position about the root (layout frame, metres) back to a galactic position (to about 134 m: see <see cref="LayoutAnchor"/>).</summary>
        public GalaxyPosition GalacticOf(Double3 positionM)
        {
            Double3 offsetLy = Frame.Inverse.Apply(positionM - AnchorPositionM + Anchor.OffsetM) / FlightConstants.MetresPerLy;
            return Anchor.Position.Offset(offsetLy.X, offsetLy.Y, offsetLy.Z, _p);
        }

        /// <summary>Distance of <paramref name="position"/> from the root, metres.</summary>
        public double DistanceFromRootM(GalaxyPosition position) => PositionM(position).Length;

        /// <summary>
        /// A circular, prograde velocity about the root for a body at <paramref name="positionM"/> (layout frame, +z north): how
        /// every star is placed. Stars are static in the galaxy; this slow orbit about the near-massless root only keeps them
        /// from falling, so a star's speed about the root depends on the layout (10 m/s on the anchor place, 3 cm/s for L
        /// with home as the anchor).
        /// </summary>
        public static Double3 CircularVelocityMps(Double3 positionM)
        {
            double r = positionM.Length;
            if (!(r > 0)) return Double3.Zero;
            Double3 dir = Double3.Cross(new Double3(0, 0, 1), positionM / r);
            if (dir.Length < 1e-9) dir = new Double3(1, 0, 0);
            return dir.Normalized() * Math.Sqrt(FlightConstants.RootMu / r);
        }

        /// <summary>A star's velocity about the root in this layout: on its circular orbit at its place (<see cref="CircularVelocityMps"/>).</summary>
        public Double3 StarVelocityMps(GalaxyPosition star) => CircularVelocityMps(PositionM(star));

        /// <summary>The layout of a set of shown stars (Kerbol included by the caller when shown).</summary>
        public IReadOnlyList<LayoutStar> Place(IEnumerable<ShownStar> stars)
        {
            if (stars == null) throw new ArgumentNullException(nameof(stars));
            var placed = new List<LayoutStar>();
            foreach (ShownStar s in stars) placed.Add(new LayoutStar(s.Id, s.Position, PositionM(s.Position), s.SphereOfInfluenceM));
            return placed;
        }

        /// <summary>The same stars about a new anchor.</summary>
        public GalaxyLayout Around(LayoutAnchor anchor) => new GalaxyLayout(_p, anchor, Frame);
    }
}
