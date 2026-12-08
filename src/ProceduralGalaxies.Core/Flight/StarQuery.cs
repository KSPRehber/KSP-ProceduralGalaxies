using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Model;

namespace ProceduralGalaxies.Core.Flight
{
    /// <summary>A star found by a query, with its distance from the query point.</summary>
    public readonly struct FoundStar
    {
        public FoundStar(StarRecord star, GalaxyPosition position, double distanceLy)
        {
            Star = star;
            Position = position;
            DistanceLy = distanceLy;
        }

        public StarRecord Star { get; }
        public GalaxyPosition Position { get; }
        public double DistanceLy { get; }
    }

    /// <summary>
    /// Generated stars near a point (docs/flying-plan.md step 1): for the approach guard (which unloaded star a ship is
    /// nearing), the layout report and the re-anchor. First the galaxy's extent (a sphere wholly outside the disc returns
    /// nothing), then every sector the sphere touches, skipping sectors whose nearest point is out of range or that hold no
    /// stars, then each star's exact distance. Thread-safe if the generator is.
    /// </summary>
    public static class StarQuery
    {
        /// <summary>Stars within <paramref name="radiusLy"/> of <paramref name="centre"/>, nearest first.</summary>
        public static List<FoundStar> Within(SectorGenerator generator, GalaxyPosition centre, double radiusLy)
        {
            if (generator == null) throw new ArgumentNullException(nameof(generator));
            if (!(radiusLy >= 0)) throw new ArgumentOutOfRangeException(nameof(radiusLy));
            GalaxyParameters p = generator.Parameters;
            var found = new List<FoundStar>();
            if (!TouchesGalaxy(centre, radiusLy, p)) return found;

            double s = p.SectorSizeLy;
            long minX = SectorFloor(centre.Sector.X, centre.LocalXLy - radiusLy, s), maxX = SectorFloor(centre.Sector.X, centre.LocalXLy + radiusLy, s);
            long minY = SectorFloor(centre.Sector.Y, centre.LocalYLy - radiusLy, s), maxY = SectorFloor(centre.Sector.Y, centre.LocalYLy + radiusLy, s);
            long minZ = SectorFloor(centre.Sector.Z, centre.LocalZLy - radiusLy, s), maxZ = SectorFloor(centre.Sector.Z, centre.LocalZLy + radiusLy, s);
            double r2 = radiusLy * radiusLy;
            for (long x = minX; x <= maxX; x++)
            for (long y = minY; y <= maxY; y++)
            for (long z = minZ; z <= maxZ; z++)
            {
                var sector = new SectorCoord(x, y, z);
                if (NearestPointDistanceSq(centre, sector, p) > r2) continue;
                if (generator.StarCount(sector) == 0) continue;
                foreach (StarRecord star in generator.Generate(sector))
                {
                    GalaxyPosition pos = GalaxyPosition.Of(star);
                    var (dx, dy, dz) = centre.DeltaTo(pos, p);
                    double d2 = dx * dx + dy * dy + dz * dz;
                    if (d2 <= r2) found.Add(new FoundStar(star, pos, Math.Sqrt(d2)));
                }
            }
            found.Sort((a, b) =>
            {
                int c = a.DistanceLy.CompareTo(b.DistanceLy);
                return c != 0 ? c : string.CompareOrdinal(a.Star.Id.ToString(), b.Star.Id.ToString());
            });
            return found;
        }

        /// <summary>The nearest star to <paramref name="centre"/> within <paramref name="maxRadiusLy"/>, or null.</summary>
        public static FoundStar? Nearest(SectorGenerator generator, GalaxyPosition centre, double maxRadiusLy)
        {
            // Grow the search radius so dense regions stay cheap.
            for (double r = Math.Min(4, maxRadiusLy); ; r = Math.Min(r * 2, maxRadiusLy))
            {
                List<FoundStar> f = Within(generator, centre, r);
                if (f.Count > 0) return f[0];
                if (r >= maxRadiusLy) return null;
            }
        }

        /// <summary>False when a sphere lies wholly outside the disc (no sector there can hold stars).</summary>
        public static bool TouchesGalaxy(GalaxyPosition centre, double radiusLy, GalaxyParameters p)
        {
            var (gx, gy, gz) = centre.Galactocentric(p);
            double planar = Math.Sqrt(gx * gx + gy * gy);
            double reach = p.MaxRadiusLy + p.SectorSizeLy * 1.5; // a sector's centre decides; its corner may stick out
            if (planar - radiusLy > reach) return false;
            double maxHeight = 16.0 * p.DiscScaleHeightLy + p.SectorSizeLy * 1.5;
            return Math.Abs(gz) - radiusLy <= maxHeight;
        }

        private static long SectorFloor(long sector, double localLy, double s) => sector + (long)Math.Floor(localLy / s);

        /// <summary>Squared distance (ly²) from a position to the nearest point of a sector.</summary>
        internal static double NearestPointDistanceSq(GalaxyPosition centre, SectorCoord sector, GalaxyParameters p)
        {
            double s = p.SectorSizeLy;
            double ax = (sector.X - centre.Sector.X) * s - centre.LocalXLy;
            double ay = (sector.Y - centre.Sector.Y) * s - centre.LocalYLy;
            double az = (sector.Z - centre.Sector.Z) * s - centre.LocalZLy;
            double dx = Gap(ax, s), dy = Gap(ay, s), dz = Gap(az, s);
            return dx * dx + dy * dy + dz * dz;
        }

        /// <summary>Squared distance (ly²) from a position to the farthest corner of a sector.</summary>
        internal static double FarthestPointDistanceSq(GalaxyPosition centre, SectorCoord sector, GalaxyParameters p)
        {
            double s = p.SectorSizeLy;
            double ax = (sector.X - centre.Sector.X) * s - centre.LocalXLy;
            double ay = (sector.Y - centre.Sector.Y) * s - centre.LocalYLy;
            double az = (sector.Z - centre.Sector.Z) * s - centre.LocalZLy;
            double dx = Math.Max(Math.Abs(ax), Math.Abs(ax + s));
            double dy = Math.Max(Math.Abs(ay), Math.Abs(ay + s));
            double dz = Math.Max(Math.Abs(az), Math.Abs(az + s));
            return dx * dx + dy * dy + dz * dz;
        }

        // The sector spans [a, a + s) relative to the point on one axis; the gap is 0 when the point is inside.
        private static double Gap(double a, double s) => a > 0 ? a : (a + s < 0 ? -(a + s) : 0);
    }
}
