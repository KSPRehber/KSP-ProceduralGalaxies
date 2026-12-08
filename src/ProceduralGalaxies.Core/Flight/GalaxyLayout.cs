using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Astro;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Orbits;
using ProceduralGalaxies.Core.Sky;

namespace ProceduralGalaxies.Core.Flight
{
    /// <summary>What a layout is centred on: a star (the player's system) or, in deep space, a point (FD18).</summary>
    public sealed class LayoutAnchor : IEquatable<LayoutAnchor>
    {
        private LayoutAnchor(Vbid? star, GalaxyPosition position)
        {
            Star = star;
            Position = position;
        }

        /// <summary>The anchor star; null for a point anchor.</summary>
        public Vbid? Star { get; }

        /// <summary>Where the anchor is in the galaxy.</summary>
        public GalaxyPosition Position { get; }

        public bool IsPoint => Star == null;

        public static LayoutAnchor OnStar(Vbid star, GalaxyPosition position) =>
            new LayoutAnchor(star ?? throw new ArgumentNullException(nameof(star)), position);

        public static LayoutAnchor AtPoint(GalaxyPosition position) => new LayoutAnchor(null, position);

        public bool Equals(LayoutAnchor? other) =>
            other != null && Position.Equals(other.Position) && (Star == null ? other.Star == null : Star.Equals(other.Star));

        public override bool Equals(object? obj) => obj is LayoutAnchor a && Equals(a);
        public override int GetHashCode() => Position.GetHashCode();
        public override string ToString() => (Star != null ? Star.ToString() : "point") + " at " + Position;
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

        /// <summary>The central black hole's SOI exception (deep-sky plan, central black hole).</summary>
        public const double CentralBlackHoleSoiM = 5e13;

        /// <summary>A ship farther than this from the root (positions coarsen to about 2 m) is re-anchored on itself (FD18).</summary>
        public const double DeepSpaceReanchorM = 1e16;

        /// <summary>Unloaded stars load for an arriving ship at this many SOIs from their position (FD7).</summary>
        public const double ApproachSoiMultiple = 10;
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
            if (x == 0 && y == 0 && z == 0) return Double3.Zero;
            return Frame.Apply(new Double3(x, y, z)) * FlightConstants.MetresPerLy;
        }

        /// <summary>Where <paramref name="position"/> sits about the root, in the layout frame, metres.</summary>
        public Double3 PositionM(GalaxyPosition position)
        {
            Double3 offset = OffsetFromAnchorM(position);
            return offset == Double3.Zero ? AnchorPositionM : AnchorPositionM + offset;
        }

        /// <summary>The inverse: a position about the root (layout frame, metres) back to a galactic position.</summary>
        public GalaxyPosition GalacticOf(Double3 positionM)
        {
            Double3 offsetLy = Frame.Inverse.Apply(positionM - AnchorPositionM) / FlightConstants.MetresPerLy;
            return Anchor.Position.Offset(offsetLy.X, offsetLy.Y, offsetLy.Z, _p);
        }

        /// <summary>Distance of <paramref name="position"/> from the root, metres.</summary>
        public double DistanceFromRootM(GalaxyPosition position) => PositionM(position).Length;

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
