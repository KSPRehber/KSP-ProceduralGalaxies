using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Orbits;

namespace ProceduralGalaxies.Core.Flight
{
    /// <summary>A ship's state about the root, in the layout frame: position (m) and velocity (m/s).</summary>
    public readonly struct RootState
    {
        public RootState(Double3 positionM, Double3 velocityMps)
        {
            PositionM = positionM;
            VelocityMps = velocityMps;
        }

        public Double3 PositionM { get; }
        public Double3 VelocityMps { get; }
    }

    /// <summary>
    /// A gap ship carried across a re-anchor: what it keeps its place from, and its offset and velocity from that. The
    /// reference is a star (<see cref="Reference"/>: offset and velocity relative to the star), a point (<see cref="Point"/>:
    /// a point anchor, static in the galaxy, so the velocity is the ship's own about the root; STATUS R23), or neither (the
    /// anchor itself, FD18, as first built). Captured once in the old layout; applying it in any later layout adds the
    /// relative values to the reference's new state, so the relative values themselves never change (docs/flying-plan.md
    /// FD17, FD18).
    /// </summary>
    public sealed class CarriedShip
    {
        public CarriedShip(string shipId, Vbid? reference, Double3 relativePositionM, Double3 relativeVelocityMps)
            : this(shipId, reference, null, relativePositionM, relativeVelocityMps) { }

        /// <summary>A ship carried with a point (a point anchor): its offset from the point, and its velocity about the root.</summary>
        public CarriedShip(string shipId, LayoutAnchor point, Double3 relativePositionM, Double3 velocityMps)
            : this(shipId, null, Checked(point), relativePositionM, velocityMps) { }

        private CarriedShip(string shipId, Vbid? reference, LayoutAnchor? point, Double3 relativePositionM, Double3 relativeVelocityMps)
        {
            ShipId = shipId ?? throw new ArgumentNullException(nameof(shipId));
            Reference = reference;
            Point = point;
            RelativePositionM = relativePositionM;
            RelativeVelocityMps = relativeVelocityMps;
        }

        private static LayoutAnchor Checked(LayoutAnchor point)
        {
            if (point == null) throw new ArgumentNullException(nameof(point));
            if (!point.IsPoint) throw new ArgumentException("A star is carried by its id, not as a point.", nameof(point));
            return point;
        }

        public string ShipId { get; }

        /// <summary>The star the ship is carried with; null when it is carried with a point or is itself the anchor (FD18).</summary>
        public Vbid? Reference { get; }

        /// <summary>The point the ship is carried with (a point anchor, STATUS R23); null for a star or the anchor itself.</summary>
        public LayoutAnchor? Point { get; }

        /// <summary>Position relative to the reference star, the point, or the anchor position.</summary>
        public Double3 RelativePositionM { get; }

        /// <summary>Velocity relative to the reference star; about the root for a point or the anchor (FD18).</summary>
        public Double3 RelativeVelocityMps { get; }

        /// <summary>The same reference with other relative values.</summary>
        public CarriedShip With(Double3 relativePositionM, Double3 relativeVelocityMps) =>
            new CarriedShip(ShipId, Reference, Point, relativePositionM, relativeVelocityMps);
    }

    /// <summary>How a re-anchor decides, and carries, ships in the gap (FD17, FD18). Pure.</summary>
    public static class GapCarry
    {
        /// <summary>The shown star nearest <paramref name="positionM"/>, and its distance; null when none is shown.</summary>
        public static LayoutStar? Nearest(IReadOnlyList<LayoutStar> stars, Double3 positionM, out double distanceM)
        {
            if (stars == null) throw new ArgumentNullException(nameof(stars));
            LayoutStar? best = null;
            distanceM = double.PositiveInfinity;
            foreach (LayoutStar s in stars)
            {
                double d = Double3.Distance(s.PositionM, positionM);
                if (d < distanceM)
                {
                    distanceM = d;
                    best = s;
                }
            }
            return best;
        }

        /// <summary>FD18: a ship this far from the root should become the anchor at the next scene change.</summary>
        public static bool NeedsSelfAnchor(Double3 shipPositionM) => shipPositionM.Length > FlightConstants.DeepSpaceReanchorM;

        /// <summary>
        /// Captures a gap ship relative to its nearest shown star (<paramref name="stars"/> with their current states).
        /// <paramref name="starVelocities"/> gives each star's velocity about the root (their orbits about the near-massless
        /// root are slow but not zero); a star missing there counts as at rest.
        /// <para>R23: when the layout the ship is read in is anchored on a point (<paramref name="pointAnchor"/>), that point,
        /// at the anchor position, is a reference too: a ship nearer to it than to every shown star is carried with the
        /// point. A star light-years away would round the ship's place to the step of the star's distance from the root
        /// (65-262 km at 1.5e21 m), and a pair near the point would collapse onto one spot.</para>
        /// </summary>
        public static CarriedShip Capture(string shipId, RootState ship, IReadOnlyList<LayoutStar> stars,
            IReadOnlyDictionary<Vbid, Double3>? starVelocities = null, LayoutAnchor? pointAnchor = null)
        {
            LayoutStar? near = Nearest(stars, ship.PositionM, out double toStar);
            if (pointAnchor != null && pointAnchor.IsPoint && Double3.Distance(ship.PositionM, GalaxyLayout.AnchorPositionM) < toStar)
                return new CarriedShip(shipId, pointAnchor, ship.PositionM - GalaxyLayout.AnchorPositionM, ship.VelocityMps);
            if (near == null) throw new InvalidOperationException("No star is shown to carry the ship with.");
            Double3 starVel = starVelocities != null && starVelocities.TryGetValue(near.Id, out Double3 v) ? v : Double3.Zero;
            return new CarriedShip(shipId, near.Id, ship.PositionM - near.PositionM, ship.VelocityMps - starVel);
        }

        /// <summary>
        /// FD18: the ship becomes the anchor: it sits at the anchor position and keeps its velocity about the root. Other gap
        /// ships nearer to it than to any star are carried with it (<see cref="CaptureWithAnchorShip"/>), so a formation stays
        /// exact. With the new anchor given (<paramref name="anchor"/>, a point), the ship is carried with that point, so the
        /// record stays exact in later layouts too (STATUS R23).
        /// </summary>
        public static CarriedShip CaptureAsAnchor(string shipId, RootState ship, LayoutAnchor? anchor = null) =>
            anchor != null && anchor.IsPoint
                ? new CarriedShip(shipId, anchor, Double3.Zero, ship.VelocityMps)
                : new CarriedShip(shipId, (Vbid?)null, Double3.Zero, ship.VelocityMps);

        /// <summary>
        /// Captures a gap ship during an FD18 re-anchor on <paramref name="anchorShip"/>: relative to the anchor ship when that
        /// is nearer than every shown star (and than the old point anchor, <paramref name="oldPointAnchor"/>), else as
        /// <see cref="Capture"/>. With the new anchor given (a point), a ship carried with the anchor ship is carried with
        /// that point (the anchor ship sits on it).
        /// </summary>
        public static CarriedShip CaptureWithAnchorShip(string shipId, RootState ship, RootState anchorShip, IReadOnlyList<LayoutStar> stars,
            IReadOnlyDictionary<Vbid, Double3>? starVelocities = null, LayoutAnchor? anchor = null, LayoutAnchor? oldPointAnchor = null)
        {
            Nearest(stars, ship.PositionM, out double toStar);
            double toShip = Double3.Distance(ship.PositionM, anchorShip.PositionM);
            bool nearerOldPoint = oldPointAnchor != null && oldPointAnchor.IsPoint &&
                                  Double3.Distance(ship.PositionM, GalaxyLayout.AnchorPositionM) < toShip;
            if (toShip <= toStar && !nearerOldPoint)
            {
                Double3 rel = ship.PositionM - anchorShip.PositionM;
                return anchor != null && anchor.IsPoint
                    ? new CarriedShip(shipId, anchor, rel, ship.VelocityMps)
                    : new CarriedShip(shipId, (Vbid?)null, rel, ship.VelocityMps);
            }
            return Capture(shipId, ship, stars, starVelocities, oldPointAnchor);
        }

        /// <summary>
        /// The anchor for an FD18 re-anchor on a ship at <paramref name="ship"/> in <paramref name="layout"/> (the live one),
        /// so that the point keeps the ship's own precision:
        /// <list type="number">
        /// <item>from the ship's exact record (<paramref name="record"/>, moved on to now) when it has one: the record's star
        /// or point plus its offset. A ship far from the root is held by its orbit only to the step of that distance; its
        /// record is exact (STATUS R23: a ship re-flown after a visit home);</item>
        /// <item>on the live point anchor while the ship is nearer to it than to every shown star: the anchor's base and its
        /// offset plus the ship's (small) offset from the anchor place. The nearest star may be light-years away, and an
        /// offset that long rounds the point to its step (R23: 65-131 km per re-anchor at 1.5e21 m);</item>
        /// <item>else on the shown star nearest the ship, offset by the ship's position from that star in metres;</item>
        /// <item>with no star shown, on the layout's own anchor.</item>
        /// </list>
        /// </summary>
        public static LayoutAnchor SelfAnchor(GalaxyLayout layout, RootState ship, IReadOnlyList<LayoutStar>? stars = null, CarriedShip? record = null)
        {
            if (layout == null) throw new ArgumentNullException(nameof(layout));
            if (record != null)
            {
                LayoutAnchor? own = PointOf(record, stars);
                if (own != null) return own;
            }
            double toStar = double.PositiveInfinity;
            LayoutStar? near = stars != null ? Nearest(stars, ship.PositionM, out toStar) : null;
            if (layout.Anchor.IsPoint && Double3.Distance(ship.PositionM, GalaxyLayout.AnchorPositionM) < toStar)
                return LayoutAnchor.AtPoint(layout.Anchor.Position, layout.Anchor.OffsetM + (ship.PositionM - GalaxyLayout.AnchorPositionM));
            if (near != null) return LayoutAnchor.AtPoint(near.Galactic, ship.PositionM - near.PositionM);
            return LayoutAnchor.AtPoint(layout.Anchor.Position, ship.PositionM - GalaxyLayout.AnchorPositionM + layout.Anchor.OffsetM);
        }

        /// <summary>
        /// A carried ship's own place as a point anchor: its point's base with the point's offset plus the ship's, or its
        /// star's position with the ship's offset from it (that star must be in <paramref name="stars"/>). Null for a record
        /// of the anchor itself (no reference) or a star not given.
        /// </summary>
        public static LayoutAnchor? PointOf(CarriedShip ship, IReadOnlyList<LayoutStar>? stars)
        {
            if (ship == null) throw new ArgumentNullException(nameof(ship));
            if (ship.Point != null) return LayoutAnchor.AtPoint(ship.Point.Position, ship.Point.OffsetM + ship.RelativePositionM);
            if (ship.Reference == null || stars == null) return null;
            foreach (LayoutStar s in stars)
                if (s.Id.Equals(ship.Reference)) return LayoutAnchor.AtPoint(s.Galactic, ship.RelativePositionM);
            return null;
        }

        /// <summary>
        /// Whether a kept record may still be used, judged in the layout the ship is read in (<paramref name="layout"/>; the
        /// stars as placed there). A star record: its star must be the shown star nearest the ship. A ship captured while its own
        /// star was not shown (relative to the only shown one, often Kerbol) must switch to its own star once that is shown
        /// again. Otherwise every later re-anchor carries it with the wrong star's speed about the root: a ship near L kept on
        /// Kerbol gains twice the anchor's circular speed (about 20 m/s) against L on each move between home and L (STATUS
        /// R12). It is also given up when the layout is anchored on a point nearer the ship than its star: the root is then
        /// beside the ship, and a capture against the point is exact. A point record: no shown star may be nearer the ship
        /// than its point (points do not move, stars do).
        /// </summary>
        public static bool StillReferenced(CarriedShip ship, Double3 shipPositionM, IReadOnlyList<LayoutStar> stars, GalaxyLayout? layout = null)
        {
            if (ship == null) throw new ArgumentNullException(nameof(ship));
            LayoutStar? near = Nearest(stars, shipPositionM, out double toStar);
            if (ship.Point != null)
            {
                if (layout == null) return false;
                return Double3.Distance(shipPositionM, layout.PointM(ship.Point)) <= toStar;
            }
            if (ship.Reference == null) return false;
            if (near == null || !near.Id.Equals(ship.Reference)) return false;
            return !(layout != null && layout.Anchor.IsPoint && Double3.Distance(shipPositionM, GalaxyLayout.AnchorPositionM) < toStar);
        }

        /// <summary>
        /// Whether a re-anchor carries a gap ship by its exact record (<paramref name="record"/>, the one written for its
        /// current orbit) rather than capturing it again from its orbit: always, unless it is the ship being re-anchored on
        /// (that one goes to the anchor place) or the record no longer names its nearest reference
        /// (<see cref="StillReferenced"/>). Records are exact; an orbit about a root far away is not (STATUS R23: with an
        /// anchor ship every gap ship used to be captured again, and a pair parked near home collapsed over far flights).
        /// </summary>
        public static bool UseRecord(CarriedShip? record, bool isAnchorShip, Double3 shipPositionM, IReadOnlyList<LayoutStar> stars, GalaxyLayout? layout = null) =>
            record != null && !isAnchorShip && StillReferenced(record, shipPositionM, stars, layout);

        /// <summary>
        /// The record moved on by <paramref name="seconds"/> in a straight line relative to its star or point (out there no
        /// gravity matters over a trip: the root pulls with about 1e-11 m/s² at 1e13 m). A kept record is applied this way at
        /// the time of the move, rather than at its own capture time against the star's new orbit propagated back to it: a star
        /// circles the root, so the old way put the ship off by about r·θ²/2 for the star's distance r and the angle θ it turns
        /// in between (hundreds of km over decades near the anchor, STATUS R12).
        /// </summary>
        public static CarriedShip Advance(CarriedShip ship, double seconds)
        {
            if (ship == null) throw new ArgumentNullException(nameof(ship));
            if (seconds == 0) return ship;
            return ship.With(ship.RelativePositionM + ship.RelativeVelocityMps * seconds, ship.RelativeVelocityMps);
        }

        /// <summary>
        /// A carried ship's state among <paramref name="stars"/> (a new layout, its reference star placed there). A ship
        /// carried with a point needs the new layout (<paramref name="layout"/>) to place the point.
        /// </summary>
        public static RootState Apply(CarriedShip ship, IReadOnlyList<LayoutStar> stars,
            IReadOnlyDictionary<Vbid, Double3>? starVelocities = null, GalaxyLayout? layout = null)
        {
            if (ship == null) throw new ArgumentNullException(nameof(ship));
            if (ship.Point != null)
            {
                if (layout == null) throw new ArgumentNullException(nameof(layout), "A ship carried with a point needs the layout to place it.");
                return new RootState(layout.PointM(ship.Point, ship.RelativePositionM), ship.RelativeVelocityMps);
            }
            if (ship.Reference == null)
                return new RootState(ship.RelativePositionM == Double3.Zero ? GalaxyLayout.AnchorPositionM : GalaxyLayout.AnchorPositionM + ship.RelativePositionM,
                    ship.RelativeVelocityMps);
            foreach (LayoutStar s in stars)
            {
                if (!s.Id.Equals(ship.Reference)) continue;
                Double3 starVel = starVelocities != null && starVelocities.TryGetValue(s.Id, out Double3 v) ? v : Double3.Zero;
                return new RootState(s.PositionM + ship.RelativePositionM, starVel + ship.RelativeVelocityMps);
            }
            throw new InvalidOperationException("The ship's reference star " + ship.Reference + " is not in the new layout.");
        }
    }
}
