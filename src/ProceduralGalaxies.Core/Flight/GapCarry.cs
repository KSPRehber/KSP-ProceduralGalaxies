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
    /// A gap ship carried across a re-anchor: the star it keeps its offset and velocity from (null: itself, the new anchor,
    /// FD18), and those relative values. Captured once in the old layout; applying it in any later layout adds them to the
    /// reference star's new state, so the relative values themselves never change (docs/flying-plan.md FD17, FD18).
    /// </summary>
    public sealed class CarriedShip
    {
        public CarriedShip(string shipId, Vbid? reference, Double3 relativePositionM, Double3 relativeVelocityMps)
        {
            ShipId = shipId ?? throw new ArgumentNullException(nameof(shipId));
            Reference = reference;
            RelativePositionM = relativePositionM;
            RelativeVelocityMps = relativeVelocityMps;
        }

        public string ShipId { get; }

        /// <summary>The star the ship is carried with; null when the ship is itself the anchor (FD18).</summary>
        public Vbid? Reference { get; }

        /// <summary>Position relative to the reference star (or the anchor position, for FD18).</summary>
        public Double3 RelativePositionM { get; }

        /// <summary>Velocity relative to the reference star (or about the root, for FD18).</summary>
        public Double3 RelativeVelocityMps { get; }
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
        /// </summary>
        public static CarriedShip Capture(string shipId, RootState ship, IReadOnlyList<LayoutStar> stars,
            IReadOnlyDictionary<Vbid, Double3>? starVelocities = null)
        {
            LayoutStar? near = Nearest(stars, ship.PositionM, out _);
            if (near == null) throw new InvalidOperationException("No star is shown to carry the ship with.");
            Double3 starVel = starVelocities != null && starVelocities.TryGetValue(near.Id, out Double3 v) ? v : Double3.Zero;
            return new CarriedShip(shipId, near.Id, ship.PositionM - near.PositionM, ship.VelocityMps - starVel);
        }

        /// <summary>
        /// FD18: the ship becomes the anchor: it sits at the anchor position and keeps its velocity about the root. Other gap
        /// ships nearer to it than to any star are carried with it (<see cref="CaptureWithAnchorShip"/>), so a formation stays
        /// exact.
        /// </summary>
        public static CarriedShip CaptureAsAnchor(string shipId, RootState ship) =>
            new CarriedShip(shipId, null, Double3.Zero, ship.VelocityMps);

        /// <summary>
        /// Captures a gap ship during an FD18 re-anchor on <paramref name="anchorShip"/>: relative to the anchor ship when that
        /// is nearer than every shown star, else as <see cref="Capture"/>.
        /// </summary>
        public static CarriedShip CaptureWithAnchorShip(string shipId, RootState ship, RootState anchorShip, IReadOnlyList<LayoutStar> stars,
            IReadOnlyDictionary<Vbid, Double3>? starVelocities = null)
        {
            Nearest(stars, ship.PositionM, out double toStar);
            if (Double3.Distance(ship.PositionM, anchorShip.PositionM) <= toStar)
                return new CarriedShip(shipId, null, ship.PositionM - anchorShip.PositionM, ship.VelocityMps);
            return Capture(shipId, ship, stars, starVelocities);
        }

        /// <summary>
        /// The anchor for an FD18 re-anchor: a point based on the shown star nearest the ship, offset by the ship's position
        /// from that star in metres (so the point keeps the ship's own precision). With no star shown, based on the layout's
        /// own anchor.
        /// </summary>
        public static LayoutAnchor SelfAnchor(GalaxyLayout layout, RootState ship, IReadOnlyList<LayoutStar>? stars = null)
        {
            if (layout == null) throw new ArgumentNullException(nameof(layout));
            LayoutStar? near = stars != null ? Nearest(stars, ship.PositionM, out _) : null;
            if (near != null) return LayoutAnchor.AtPoint(near.Galactic, ship.PositionM - near.PositionM);
            return LayoutAnchor.AtPoint(layout.Anchor.Position, ship.PositionM - GalaxyLayout.AnchorPositionM + layout.Anchor.OffsetM);
        }

        /// <summary>A carried ship's state among <paramref name="stars"/> (a new layout, its reference star placed there).</summary>
        public static RootState Apply(CarriedShip ship, IReadOnlyList<LayoutStar> stars,
            IReadOnlyDictionary<Vbid, Double3>? starVelocities = null)
        {
            if (ship == null) throw new ArgumentNullException(nameof(ship));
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
