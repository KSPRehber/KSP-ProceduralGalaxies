using System;
using System.Collections.Generic;
using System.Globalization;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Model;

namespace ProceduralGalaxies.Core.MapData
{
    /// <summary>Address of a cloud cell: a block of N×N×N sectors, cell (x, y, z) holds sectors [xN, xN + N) on each axis.</summary>
    public readonly struct CellCoord : IEquatable<CellCoord>
    {
        public readonly long X;
        public readonly long Y;
        public readonly long Z;

        public CellCoord(long x, long y, long z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public bool Equals(CellCoord o) => X == o.X && Y == o.Y && Z == o.Z;
        public override bool Equals(object? obj) => obj is CellCoord o && Equals(o);

        public override int GetHashCode()
        {
            unchecked
            {
                int h = X.GetHashCode();
                h = h * 397 ^ Y.GetHashCode();
                return h * 397 ^ Z.GetHashCode();
            }
        }

        public static bool operator ==(CellCoord a, CellCoord b) => a.Equals(b);
        public static bool operator !=(CellCoord a, CellCoord b) => !a.Equals(b);

        public override string ToString() =>
            X.ToString(CultureInfo.InvariantCulture) + "." + Y.ToString(CultureInfo.InvariantCulture) + "." + Z.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Geometry of the cloud-cell grid. Immutable and thread-safe.</summary>
    public sealed class CloudGrid
    {
        public CloudGrid(GalaxyParameters galaxy, int sectorsPerCell)
        {
            Galaxy = galaxy ?? throw new ArgumentNullException(nameof(galaxy));
            if (sectorsPerCell < 1 || sectorsPerCell > 64) throw new ArgumentOutOfRangeException(nameof(sectorsPerCell));
            SectorsPerCell = sectorsPerCell;
            CellSizeLy = (double)galaxy.SectorSizeLy * sectorsPerCell;
        }

        public GalaxyParameters Galaxy { get; }

        /// <summary>N: edge of a cell in sectors.</summary>
        public int SectorsPerCell { get; }

        public double CellSizeLy { get; }

        public CellCoord CellOf(SectorCoord s) =>
            new CellCoord(FloorDiv(s.X, SectorsPerCell), FloorDiv(s.Y, SectorsPerCell), FloorDiv(s.Z, SectorsPerCell));

        public CellCoord CellOf(GalaxyPosition p) => CellOf(p.Sector);

        /// <summary>The cell's minimum-corner sector.</summary>
        public SectorCoord FirstSector(CellCoord c) => new SectorCoord(c.X * SectorsPerCell, c.Y * SectorsPerCell, c.Z * SectorsPerCell);

        /// <summary>All N³ sectors of a cell, x fastest.</summary>
        public IEnumerable<SectorCoord> Sectors(CellCoord c)
        {
            SectorCoord o = FirstSector(c);
            int n = SectorsPerCell;
            for (int z = 0; z < n; z++)
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
                yield return new SectorCoord(o.X + x, o.Y + y, o.Z + z);
        }

        public bool Contains(CellCoord c, SectorCoord s) => CellOf(s) == c;

        /// <summary>The cell's centre.</summary>
        public GalaxyPosition CentreOf(CellCoord c)
        {
            double h = CellSizeLy / 2;
            return new GalaxyPosition(FirstSector(c), 0, 0, 0).Offset(h, h, h, Galaxy);
        }

        /// <summary>Distance in light-years from a position to the nearest point of the cell (0 inside it).</summary>
        public double DistanceToCellLy(GalaxyPosition from, CellCoord c)
        {
            var (x, y, z) = new GalaxyPosition(FirstSector(c), 0, 0, 0).DeltaTo(from, Galaxy); // from relative to the cell's corner
            double dx = Outside(x), dy = Outside(y), dz = Outside(z);
            return Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        /// <summary>Every cell whose nearest point is within <paramref name="radiusLy"/> of a position.</summary>
        public List<CellCoord> CellsWithin(GalaxyPosition centre, double radiusLy)
        {
            if (!(radiusLy >= 0)) throw new ArgumentOutOfRangeException(nameof(radiusLy));
            var result = new List<CellCoord>();
            CellCoord c0 = CellOf(centre);
            long r = (long)Math.Ceiling(radiusLy / CellSizeLy) + 1;
            for (long z = -r; z <= r; z++)
            for (long y = -r; y <= r; y++)
            for (long x = -r; x <= r; x++)
            {
                var c = new CellCoord(c0.X + x, c0.Y + y, c0.Z + z);
                if (DistanceToCellLy(centre, c) <= radiusLy) result.Add(c);
            }
            return result;
        }

        /// <summary>Cells of one horizontal cell layer (the map's z layer) within a radius, measured in the plane.</summary>
        public List<CellCoord> CellsWithinLayer(GalaxyPosition centre, double radiusLy, long cellZ)
        {
            if (!(radiusLy >= 0)) throw new ArgumentOutOfRangeException(nameof(radiusLy));
            var result = new List<CellCoord>();
            CellCoord c0 = CellOf(centre);
            long r = (long)Math.Ceiling(radiusLy / CellSizeLy) + 1;
            for (long y = -r; y <= r; y++)
            for (long x = -r; x <= r; x++)
            {
                var c = new CellCoord(c0.X + x, c0.Y + y, cellZ);
                var (dx, dy, _) = new GalaxyPosition(FirstSector(c), 0, 0, 0).DeltaTo(centre, Galaxy);
                double ox = Outside(dx), oy = Outside(dy);
                if (ox * ox + oy * oy <= radiusLy * radiusLy) result.Add(c);
            }
            return result;
        }

        private double Outside(double v) => v < 0 ? -v : v > CellSizeLy ? v - CellSizeLy : 0;

        internal static long FloorDiv(long a, long n)
        {
            long q = a / n;
            return (a % n != 0 && (a < 0) != (n < 0)) ? q - 1 : q;
        }
    }
}
