using System;
using ProceduralGalaxies.Core.Generation;

namespace ProceduralGalaxies.Core.Model
{
    /// <summary>
    /// A position in the galaxy as an integer sector plus a local offset in light-years inside it (research 02 §4,
    /// 10 §2.3). Differences are computed sector-first, so nearby positions far from the centre stay exact; never
    /// collapse a galaxy position into one large double for physics.
    /// </summary>
    public readonly struct GalaxyPosition : IEquatable<GalaxyPosition>
    {
        public GalaxyPosition(SectorCoord sector, double localXLy, double localYLy, double localZLy)
        {
            Sector = sector;
            LocalXLy = localXLy;
            LocalYLy = localYLy;
            LocalZLy = localZLy;
        }

        public SectorCoord Sector { get; }
        public double LocalXLy { get; }
        public double LocalYLy { get; }
        public double LocalZLy { get; }

        /// <summary>The position of a generated star.</summary>
        public static GalaxyPosition Of(StarRecord star) =>
            new GalaxyPosition(star.Id.Sector, star.LocalMilliLyX / 1000.0, star.LocalMilliLyY / 1000.0, star.LocalMilliLyZ / 1000.0);

        /// <summary>The centre of a sector.</summary>
        public static GalaxyPosition CentreOf(SectorCoord sector, GalaxyParameters p)
        {
            double h = p.SectorSizeLy / 2.0;
            return new GalaxyPosition(sector, h, h, h);
        }

        /// <summary>Vector from this position to <paramref name="other"/>, in light-years.</summary>
        public (double x, double y, double z) DeltaTo(GalaxyPosition other, GalaxyParameters p)
        {
            double s = p.SectorSizeLy;
            return ((other.Sector.X - Sector.X) * s + (other.LocalXLy - LocalXLy),
                    (other.Sector.Y - Sector.Y) * s + (other.LocalYLy - LocalYLy),
                    (other.Sector.Z - Sector.Z) * s + (other.LocalZLy - LocalZLy));
        }

        public double DistanceLy(GalaxyPosition other, GalaxyParameters p)
        {
            var (x, y, z) = DeltaTo(other, p);
            return Math.Sqrt(x * x + y * y + z * z);
        }

        /// <summary>Galactocentric coordinates in light-years (fine for display and density; not for physics).</summary>
        public (double x, double y, double z) Galactocentric(GalaxyParameters p) =>
            (Sector.X * (double)p.SectorSizeLy + LocalXLy, Sector.Y * (double)p.SectorSizeLy + LocalYLy, Sector.Z * (double)p.SectorSizeLy + LocalZLy);

        /// <summary>Moves by a delta in light-years and renormalises into the right sector.</summary>
        public GalaxyPosition Offset(double dxLy, double dyLy, double dzLy, GalaxyParameters p)
        {
            double s = p.SectorSizeLy;
            double x = LocalXLy + dxLy, y = LocalYLy + dyLy, z = LocalZLy + dzLy;
            long fx = (long)Math.Floor(x / s), fy = (long)Math.Floor(y / s), fz = (long)Math.Floor(z / s);
            return new GalaxyPosition(new SectorCoord(Sector.X + fx, Sector.Y + fy, Sector.Z + fz), x - fx * s, y - fy * s, z - fz * s);
        }

        public bool Equals(GalaxyPosition o) =>
            Sector == o.Sector && LocalXLy.Equals(o.LocalXLy) && LocalYLy.Equals(o.LocalYLy) && LocalZLy.Equals(o.LocalZLy);

        public override bool Equals(object? obj) => obj is GalaxyPosition o && Equals(o);

        public override int GetHashCode() => Sector.GetHashCode() ^ LocalXLy.GetHashCode() ^ (LocalYLy.GetHashCode() << 1) ^ (LocalZLy.GetHashCode() << 2);

        public override string ToString() =>
            Sector + " + (" + LocalXLy.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + ", " +
            LocalYLy.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + ", " +
            LocalZLy.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + ") ly";
    }
}
