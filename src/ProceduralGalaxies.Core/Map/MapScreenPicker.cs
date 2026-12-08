using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.MapData;
using ProceduralGalaxies.Core.Model;

namespace ProceduralGalaxies.Core.Map
{
    /// <summary>Result of <see cref="MapScreenPicker.Pick"/>.</summary>
    public readonly struct MapStarPick
    {
        public MapStarPick(SectorPhotometry sector, int index, double apparentMagnitude, double distancePx, double depthLy,
            double xPx, double yPx)
        {
            Sector = sector ?? throw new ArgumentNullException(nameof(sector));
            Index = index;
            Id = sector.IdOf(index);
            ApparentMagnitude = apparentMagnitude;
            DistancePx = distancePx;
            DepthLy = depthLy;
            XPx = xPx;
            YPx = yPx;
        }

        private MapStarPick(int index, double infinity)
        {
            Sector = null;
            Index = index;
            Id = null;
            ApparentMagnitude = infinity;
            DistancePx = infinity;
            DepthLy = infinity;
            XPx = double.NaN;
            YPx = double.NaN;
        }

        /// <summary>The picked star's sector; null when nothing was picked.</summary>
        public SectorPhotometry? Sector { get; }

        /// <summary>Index of the star in <see cref="Sector"/> (not its VBID star index); −1 when nothing was picked.</summary>
        public int Index { get; }

        public Vbid? Id { get; }

        /// <summary>Apparent V magnitude seen from the camera's eye.</summary>
        public double ApparentMagnitude { get; }

        /// <summary>Distance from the cursor to the star's projected position, pixels.</summary>
        public double DistancePx { get; }

        /// <summary>The star's depth along the camera's forward axis, light-years.</summary>
        public double DepthLy { get; }

        /// <summary>The star's projected position (for a selection ring).</summary>
        public double XPx { get; }

        /// <inheritdoc cref="XPx"/>
        public double YPx { get; }

        public bool Found => Sector != null;

        /// <summary>The star's position; the default position when nothing was picked.</summary>
        public GalaxyPosition Position => Sector != null ? Sector.Position(Index) : default;

        public static MapStarPick None => new MapStarPick(-1, double.PositiveInfinity);
    }

    /// <summary>A black hole's marker on the galaxy map: what it is, where, and where it projects.</summary>
    public readonly struct MapDarkMarker
    {
        public MapDarkMarker(Vbid id, GalaxyPosition position, double xPx, double yPx, double depthLy, double distanceLy)
        {
            Id = id;
            Position = position;
            XPx = xPx;
            YPx = yPx;
            DepthLy = depthLy;
            DistanceLy = distanceLy;
        }

        public Vbid Id { get; }
        public GalaxyPosition Position { get; }
        public double XPx { get; }
        public double YPx { get; }
        public double DepthLy { get; }

        /// <summary>Distance from the camera's eye.</summary>
        public double DistanceLy { get; }
    }

    /// <summary>
    /// Screen-space picking on the galaxy map (research 19 §3.5; p5-plan decision 7). Among the stars in front of the
    /// camera that are at or brighter than a limiting magnitude (seen from the eye) and project within a pixel radius of
    /// the cursor, it picks the brightest; ties go to the one nearer the cursor on screen, then to the nearer in depth,
    /// then to the first in list order.
    /// <para>
    /// <see cref="Pick"/> skips a sector when even its brightest star at the box's nearest point to the eye cannot reach
    /// the limit (or the best star found so far), and when its box lies wholly behind the near plane or wholly outside
    /// the pyramid from the eye through the square of side 2 × radius around the cursor. For a box in front of the near
    /// plane the pyramid test is the same as projecting its eight corners and checking the cursor ± radius against their
    /// screen bounding rectangle; it also culls boxes the near plane cuts through. Within a sector, stars are tested
    /// brightest first until even the box's nearest point cannot beat the cut. Every cull is conservative, so
    /// <see cref="Pick"/> always returns what <see cref="PickBruteForce"/> does. Pure and thread-safe.
    /// </para>
    /// </summary>
    public static class MapScreenPicker
    {
        public const double DefaultRadiusPx = 8;

        // Rounding allowance for the conservative magnitude cull (magnitudes are ~10, errors ~1e-14).
        private const double MagnitudeSlack = 1e-9;

        /// <summary>Picks with sector culling. See the class remarks.</summary>
        public static MapStarPick Pick(MapCameraSnapshot camera, IReadOnlyList<SectorPhotometry> sectors, double xPx, double yPx,
            double limitingMagnitude, double radiusPx = DefaultRadiusPx) =>
            Run(camera, sectors, xPx, yPx, limitingMagnitude, radiusPx, cull: true);

        /// <summary>
        /// Black holes give no light, so the star tier never draws them; the map marks them as if each shone at this
        /// absolute magnitude (the Sun's), so a marker shows where a Sun-like star would (deep-sky plan, B-3).
        /// </summary>
        public const double DarkMarkerAbsoluteMagnitude = 4.83;

        /// <summary>
        /// The black holes of <paramref name="sectors"/> a marker is drawn for: in front of the camera, on screen (with
        /// <paramref name="marginPx"/>), and at or brighter than <paramref name="limitingMagnitude"/> at
        /// <see cref="DarkMarkerAbsoluteMagnitude"/>. Nearest first, at most <paramref name="max"/>. Pure and thread-safe.
        /// </summary>
        public static List<MapDarkMarker> DarkMarkers(MapCameraSnapshot camera, IReadOnlyList<SectorPhotometry> sectors,
            double limitingMagnitude, int max, double marginPx = 20)
        {
            if (camera == null) throw new ArgumentNullException(nameof(camera));
            if (sectors == null) throw new ArgumentNullException(nameof(sectors));
            var list = new List<MapDarkMarker>();
            if (max <= 0 || double.IsNaN(limitingMagnitude)) return list;
            GalaxyParameters p = camera.Parameters;
            GalaxyPosition eye = camera.Eye;
            for (int k = 0; k < sectors.Count; k++)
            {
                SectorPhotometry sp = sectors[k];
                if (sp == null || sp.DarkCount == 0) continue;
                var (bx, by, bz) = eye.DeltaTo(new GalaxyPosition(sp.Sector, 0, 0, 0), p);
                for (int i = 0; i < sp.DarkCount; i++)
                {
                    double dx = bx + sp.DarkX[i] * 0.001, dy = by + sp.DarkY[i] * 0.001, dz = bz + sp.DarkZ[i] * 0.001;
                    double d2 = dx * dx + dy * dy + dz * dz;
                    if (!(Photometry.ApparentMagnitudeFromDistanceSquared(DarkMarkerAbsoluteMagnitude, d2) <= limitingMagnitude)) continue;
                    if (!camera.ProjectDelta(dx, dy, dz, out double px, out double py, out double depth)) continue;
                    if (px < -marginPx || py < -marginPx || px > camera.ScreenWidthPx + marginPx || py > camera.ScreenHeightPx + marginPx) continue;
                    list.Add(new MapDarkMarker(sp.DarkIdOf(i), sp.DarkPosition(i), px, py, depth, Math.Sqrt(d2)));
                }
            }
            list.Sort((a, b) => a.DistanceLy.CompareTo(b.DistanceLy));
            if (list.Count > max) list.RemoveRange(max, list.Count - max);
            return list;
        }

        /// <summary>
        /// The marked black hole nearest the cursor on screen within <paramref name="radiusPx"/> (ties: the nearer in depth),
        /// or null. Uses the same rule as <see cref="DarkMarkers"/>.
        /// </summary>
        public static MapDarkMarker? PickDark(MapCameraSnapshot camera, IReadOnlyList<SectorPhotometry> sectors, double xPx, double yPx,
            double limitingMagnitude, double radiusPx = DefaultRadiusPx)
        {
            if (!(radiusPx >= 0) || double.IsNaN(xPx) || double.IsNaN(yPx)) return null;
            MapDarkMarker? best = null;
            double bestD2 = double.PositiveInfinity, bestDepth = double.PositiveInfinity;
            foreach (MapDarkMarker m in DarkMarkers(camera, sectors, limitingMagnitude, int.MaxValue, 0))
            {
                double ex = m.XPx - xPx, ey = m.YPx - yPx, d2 = ex * ex + ey * ey;
                if (!(d2 <= radiusPx * radiusPx)) continue;
                if (d2 < bestD2 || (d2 == bestD2 && m.DepthLy < bestDepth))
                {
                    best = m;
                    bestD2 = d2;
                    bestDepth = m.DepthLy;
                }
            }
            return best;
        }

        /// <summary>The same pick testing every star of every sector: the reference for <see cref="Pick"/>.</summary>
        public static MapStarPick PickBruteForce(MapCameraSnapshot camera, IReadOnlyList<SectorPhotometry> sectors, double xPx, double yPx,
            double limitingMagnitude, double radiusPx = DefaultRadiusPx) =>
            Run(camera, sectors, xPx, yPx, limitingMagnitude, radiusPx, cull: false);

        private static MapStarPick Run(MapCameraSnapshot camera, IReadOnlyList<SectorPhotometry> sectors, double xPx, double yPx,
            double limit, double radiusPx, bool cull)
        {
            if (camera == null) throw new ArgumentNullException(nameof(camera));
            if (sectors == null) throw new ArgumentNullException(nameof(sectors));
            if (!(radiusPx >= 0) || double.IsNaN(xPx) || double.IsNaN(yPx) || double.IsNaN(limit)) return MapStarPick.None;
            double r2 = radiusPx * radiusPx;
            GalaxyParameters p = camera.Parameters;
            double size = p.SectorSizeLy;
            GalaxyPosition eye = camera.Eye;

            var frustum = new PickFrustum(camera, xPx, yPx, radiusPx);

            SectorPhotometry? bestSp = null;
            int bestI = -1;
            double bestM = double.PositiveInfinity, bestD2 = double.PositiveInfinity, bestDepth = double.PositiveInfinity;
            double bestX = double.NaN, bestY = double.NaN;

            for (int k = 0; k < sectors.Count; k++)
            {
                SectorPhotometry sp = sectors[k];
                if (sp == null || sp.Count == 0) continue;
                // Eye -> the sector's minimum corner; the box is [b, b + size] on each axis.
                var (bx, by, bz) = eye.DeltaTo(new GalaxyPosition(sp.Sector, 0, 0, 0), p);
                double modulusNear = double.NegativeInfinity;
                if (cull)
                {
                    double ox = Outside(bx, size), oy = Outside(by, size), oz = Outside(bz, size);
                    modulusNear = Photometry.ApparentMagnitudeFromDistanceSquared(0, ox * ox + oy * oy + oz * oz);
                    if (sp.MinAbsoluteMagnitude + modulusNear > Math.Min(limit, bestM) + MagnitudeSlack) continue;
                    if (!frustum.MayContain(bx, by, bz, size)) continue;
                }

                float[] absMag = sp.AbsMag;
                int[] xs = sp.X, ys = sp.Y, zs = sp.Z;
                for (int i = 0; i < absMag.Length; i++)
                {
                    // Stars are sorted brightest first: once even the box's nearest point cannot beat the cut, no later one can.
                    if (cull && absMag[i] + modulusNear > Math.Min(limit, bestM) + MagnitudeSlack) break;
                    double dx = bx + xs[i] * 0.001, dy = by + ys[i] * 0.001, dz = bz + zs[i] * 0.001;
                    if (!camera.ProjectDelta(dx, dy, dz, out double px, out double py, out double depth)) continue;
                    double ex = px - xPx, ey = py - yPx;
                    double d2 = ex * ex + ey * ey;
                    if (!(d2 <= r2)) continue;
                    double m = Photometry.ApparentMagnitudeFromDistanceSquared(absMag[i], dx * dx + dy * dy + dz * dz);
                    if (!(m <= limit)) continue;
                    if (m < bestM || (m == bestM && (d2 < bestD2 || (d2 == bestD2 && depth < bestDepth))))
                    {
                        bestSp = sp;
                        bestI = i;
                        bestM = m;
                        bestD2 = d2;
                        bestDepth = depth;
                        bestX = px;
                        bestY = py;
                    }
                }
            }
            return bestSp == null ? MapStarPick.None : new MapStarPick(bestSp, bestI, bestM, Math.Sqrt(bestD2), bestDepth, bestX, bestY);
        }

        /// <summary>
        /// The region a picked star must lie in: in front of the near plane and inside the four planes through the eye
        /// that bound the square of side 2 × radius around the cursor on screen (a pyramid). Screen x ≥ x0 is, for points
        /// in front of the eye, the half-space d·(ScaleX × Right − (x0 − CentreX) × Forward) ≥ 0, and likewise for the
        /// other three sides. A box lies wholly outside a half-space when the half-space's linear function is negative at
        /// every corner, that is at its largest corner; then none of its stars can be picked. For a box wholly in front of
        /// the near plane this is exactly the test "the cursor ± radius misses the screen rectangle of the projected
        /// corners"; unlike that test it also culls boxes that cross the near plane, which is every box the near plane
        /// cuts through while the eye is inside the resolved stars.
        /// </summary>
        private readonly struct PickFrustum
        {
            private readonly Plane _near, _left, _right, _bottom, _top;

            public PickFrustum(MapCameraSnapshot camera, double xPx, double yPx, double radiusPx)
            {
                var (rx, ry, rz) = camera.Right;
                var (ux, uy, uz) = camera.Up;
                var (fx, fy, fz) = camera.Forward;
                double kx = camera.ScaleX, ky = camera.ScaleY;
                double x0 = xPx - radiusPx - camera.CentreX, x1 = xPx + radiusPx - camera.CentreX;
                double y0 = yPx - radiusPx - camera.CentreY, y1 = yPx + radiusPx - camera.CentreY;
                _near = new Plane(fx, fy, fz, camera.NearLy);
                _left = new Plane(kx * rx - x0 * fx, kx * ry - x0 * fy, kx * rz - x0 * fz, 0);
                _right = new Plane(x1 * fx - kx * rx, x1 * fy - kx * ry, x1 * fz - kx * rz, 0);
                _bottom = new Plane(ky * ux - y0 * fx, ky * uy - y0 * fy, ky * uz - y0 * fz, 0);
                _top = new Plane(y1 * fx - ky * ux, y1 * fy - ky * uy, y1 * fz - ky * uz, 0);
            }

            /// <summary>False only when no point of the box [b, b + size]³ (relative to the eye) can be picked.</summary>
            public bool MayContain(double bx, double by, double bz, double size) =>
                _near.Reaches(bx, by, bz, size) && _left.Reaches(bx, by, bz, size) && _right.Reaches(bx, by, bz, size) &&
                _bottom.Reaches(bx, by, bz, size) && _top.Reaches(bx, by, bz, size);
        }

        /// <summary>The half-space n·d ≥ threshold.</summary>
        private readonly struct Plane
        {
            private readonly double _x, _y, _z, _threshold;

            public Plane(double x, double y, double z, double threshold)
            {
                _x = x;
                _y = y;
                _z = z;
                _threshold = threshold;
            }

            /// <summary>True when the box's largest value of n·d reaches the threshold, with room for rounding.</summary>
            public bool Reaches(double bx, double by, double bz, double size)
            {
                double max = _x * bx + _y * by + _z * bz + size * (Math.Max(_x, 0) + Math.Max(_y, 0) + Math.Max(_z, 0));
                double slack = 1e-9 * (Math.Abs(_x) * (Math.Abs(bx) + size) + Math.Abs(_y) * (Math.Abs(by) + size) +
                                       Math.Abs(_z) * (Math.Abs(bz) + size) + Math.Abs(_threshold));
                return max >= _threshold - slack;
            }
        }

        // Distance from 0 to the interval [b, b + size] along one axis.
        private static double Outside(double b, double size) => b > 0 ? b : b + size < 0 ? -(b + size) : 0;
    }
}
