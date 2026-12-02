using System;
using System.Runtime.CompilerServices;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Model;

namespace ProceduralGalaxies.Core.Map
{
    /// <summary>
    /// An immutable copy of a <see cref="GalaxyMapCamera"/>: everything needed to project galaxy positions to the screen and
    /// to turn screen pixels into rays. Safe to hand to a worker thread.
    /// <para>
    /// The projection is an exact pinhole, the same as a Unity perspective camera with field of view
    /// <see cref="VerticalFovRad"/> and aspect <see cref="ScreenWidthPx"/> / <see cref="ScreenHeightPx"/>: for a point at
    /// d = p − <see cref="Eye"/>, depth = d·<see cref="Forward"/>, screen x = W/2 + (d·<see cref="Right"/> / depth) /
    /// <see cref="TanHalfHorizontal"/> × W/2, and y likewise with <see cref="Up"/> and <see cref="TanHalfVertical"/>.
    /// Pixels have their origin at the bottom left with y up, like Unity's <c>Input.mousePosition</c>.
    /// </para>
    /// <para>
    /// The axes are galactic (right-handed, +Z galactic north) and <see cref="Right"/> = <see cref="Forward"/> ×
    /// <see cref="Up"/>. To match a Unity camera, map galactic (x, y, z) to Unity (x, z, y): Unity is left-handed, so the
    /// swap makes <c>Quaternion.LookRotation(forward, up)</c> put <see cref="Right"/> on screen right.
    /// </para>
    /// <para>
    /// Positions are always handled as sector plus offset (<see cref="GalaxyPosition.DeltaTo"/>), never as one large
    /// double, so a 1e-6 ly view 59 000 ly from the centre is as steady as one at the origin.
    /// </para>
    /// </summary>
    public sealed class MapCameraSnapshot
    {
        /// <summary>Near plane as a fraction of <see cref="DistanceLy"/> (research 19 §3.3).</summary>
        public const double NearFraction = 1e-3;

        /// <summary>
        /// Smallest near plane, light-years: a floor for safety only, so <see cref="NearFraction"/> × <see cref="DistanceLy"/>
        /// holds down to <see cref="GalaxyMapCamera.MinViewWidthLy"/> at any field of view.
        /// </summary>
        public const double MinNearLy = 1e-15;

        /// <summary>The far plane lies this far beyond the focus, light-years (the whole galaxy fits behind any focus).</summary>
        public const double FarBeyondFocusLy = 300_000;

        // Hot-path copies of the axes and the pixel scale.
        private readonly double _rx, _ry, _rz, _ux, _uy, _uz, _fx, _fy, _fz;
        private readonly double _cx, _cy, _kx, _ky;

        internal MapCameraSnapshot(GalaxyParameters parameters, GalaxyPosition focus, double headingRad, double pitchRad,
            double viewWidthLy, double verticalFovRad, int screenWidthPx, int screenHeightPx)
        {
            Parameters = parameters;
            Focus = focus;
            HeadingRad = headingRad;
            PitchRad = pitchRad;
            ViewWidthLy = viewWidthLy;
            VerticalFovRad = verticalFovRad;
            ScreenWidthPx = screenWidthPx;
            ScreenHeightPx = screenHeightPx;
            TanHalfVertical = Math.Tan(verticalFovRad / 2);
            TanHalfHorizontal = TanHalfVertical * screenWidthPx / screenHeightPx;
            DistanceLy = DistanceFor(viewWidthLy, TanHalfHorizontal);
            NearLy = Math.Max(MinNearLy, NearFraction * DistanceLy);
            FarLy = DistanceLy + FarBeyondFocusLy;

            AxesFor(headingRad, pitchRad, out var right, out var up, out var forward);
            Right = right;
            Up = up;
            Forward = forward;
            (_rx, _ry, _rz) = right;
            (_ux, _uy, _uz) = up;
            (_fx, _fy, _fz) = forward;

            _cx = screenWidthPx * 0.5;
            _cy = screenHeightPx * 0.5;
            _kx = _cx / TanHalfHorizontal;
            _ky = _cy / TanHalfVertical;

            Eye = focus.Offset(-DistanceLy * _fx, -DistanceLy * _fy, -DistanceLy * _fz, parameters);
        }

        public GalaxyParameters Parameters { get; }

        /// <summary>The point the camera orbits and looks at.</summary>
        public GalaxyPosition Focus { get; }

        /// <summary>The camera itself: <see cref="Focus"/> − <see cref="DistanceLy"/> × <see cref="Forward"/>.</summary>
        public GalaxyPosition Eye { get; }

        /// <summary>Screen right in galactic axes (unit).</summary>
        public (double x, double y, double z) Right { get; }

        /// <summary>Screen up in galactic axes (unit).</summary>
        public (double x, double y, double z) Up { get; }

        /// <summary>Viewing direction in galactic axes (unit).</summary>
        public (double x, double y, double z) Forward { get; }

        /// <summary>See <see cref="GalaxyMapCamera.HeadingRad"/>.</summary>
        public double HeadingRad { get; }

        /// <summary>See <see cref="GalaxyMapCamera.PitchRad"/>.</summary>
        public double PitchRad { get; }

        /// <summary>Width of the view at the focus distance, light-years.</summary>
        public double ViewWidthLy { get; }

        public double VerticalFovRad { get; }
        public double TanHalfVertical { get; }

        /// <summary>tan(vertical FOV / 2) × width / height.</summary>
        public double TanHalfHorizontal { get; }

        public int ScreenWidthPx { get; }
        public int ScreenHeightPx { get; }

        /// <summary>Eye to focus, light-years: (<see cref="ViewWidthLy"/> / 2) / <see cref="TanHalfHorizontal"/>.</summary>
        public double DistanceLy { get; }

        /// <summary>max(<see cref="MinNearLy"/>, <see cref="NearFraction"/> × <see cref="DistanceLy"/>).</summary>
        public double NearLy { get; }

        /// <summary><see cref="DistanceLy"/> + <see cref="FarBeyondFocusLy"/>.</summary>
        public double FarLy { get; }

        /// <summary>Light-years per pixel in the plane through the focus facing the camera.</summary>
        public double LyPerPixelAtFocus => ViewWidthLy / ScreenWidthPx;

        /// <summary>Vector from the eye to <paramref name="p"/>, light-years (feed it to <see cref="ProjectDelta"/>).</summary>
        public (double x, double y, double z) DeltaFromEye(GalaxyPosition p) => Eye.DeltaTo(p, Parameters);

        /// <summary>Projects a position. False when it lies behind the near plane (pixels are then NaN; depth is still set).</summary>
        public bool Project(GalaxyPosition p, out double xPx, out double yPx, out double depthLy)
        {
            var (dx, dy, dz) = Eye.DeltaTo(p, Parameters);
            return ProjectDelta(dx, dy, dz, out xPx, out yPx, out depthLy);
        }

        /// <summary>
        /// Projects a vector from the eye (see <see cref="DeltaFromEye"/>): the fast path for loops. Depth is the distance
        /// along <see cref="Forward"/>. False when the point is behind the near plane (pixels are then NaN).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool ProjectDelta(double dx, double dy, double dz, out double xPx, out double yPx, out double depthLy)
        {
            double depth = dx * _fx + dy * _fy + dz * _fz;
            depthLy = depth;
            if (!(depth >= NearLy))
            {
                xPx = double.NaN;
                yPx = double.NaN;
                return false;
            }
            double inv = 1 / depth;
            xPx = _cx + (dx * _rx + dy * _ry + dz * _rz) * inv * _kx;
            yPx = _cy + (dx * _ux + dy * _uy + dz * _uz) * inv * _ky;
            return true;
        }

        /// <summary>Unit ray from the eye through a pixel (any pixel, on screen or off).</summary>
        public (double x, double y, double z) RayDirection(double xPx, double yPx)
        {
            ScreenSlopes(xPx, yPx, out double sx, out double sy);
            double x = _fx + sx * _rx + sy * _ux;
            double y = _fy + sx * _ry + sy * _uy;
            double z = _fz + sx * _rz + sy * _uz;
            double l = Math.Sqrt(x * x + y * y + z * z);
            return (x / l, y / l, z / l);
        }

        /// <summary>
        /// Intersects the ray through a pixel with the horizontal plane (constant galactic z) through
        /// <paramref name="through"/>. The hit has exactly <paramref name="through"/>'s z. False when the ray is parallel to
        /// the plane or meets it behind the eye.
        /// </summary>
        public bool IntersectHorizontalPlane(double xPx, double yPx, GalaxyPosition through, out GalaxyPosition hit)
        {
            var (dx, dy, dz) = RayDirection(xPx, yPx);
            var (ex, ey, ez) = Eye.DeltaTo(through, Parameters);
            double t = ez / dz;
            if (!(Math.Abs(dz) > 1e-12) || !(t > 0) || double.IsInfinity(t) || double.IsNaN(dx + dy))
            {
                hit = through;
                return false;
            }
            // hit − through = (eye + t·ray) − through; z is exactly zero by construction.
            hit = through.Offset(t * dx - ex, t * dy - ey, 0, Parameters);
            return true;
        }

        /// <summary><see cref="IntersectHorizontalPlane(double, double, GalaxyPosition, out GalaxyPosition)"/> through the focus.</summary>
        public bool IntersectHorizontalPlane(double xPx, double yPx, out GalaxyPosition hit) =>
            IntersectHorizontalPlane(xPx, yPx, Focus, out hit);

        /// <summary>
        /// The point under a pixel in the plane through the focus that faces the camera (the view plane), as an offset from
        /// the focus in light-years.
        /// </summary>
        public (double x, double y, double z) ViewPlaneOffset(double xPx, double yPx)
        {
            ScreenSlopes(xPx, yPx, out double sx, out double sy);
            double a = sx * DistanceLy, b = sy * DistanceLy;
            return (a * _rx + b * _ux, a * _ry + b * _uy, a * _rz + b * _uz);
        }

        // The projection's constants, for the picker's frustum planes: screen x = CentreX + (d·Right / depth) × ScaleX.
        internal double CentreX => _cx;
        internal double CentreY => _cy;
        internal double ScaleX => _kx;
        internal double ScaleY => _ky;

        // Tangent of the angle off the axis, horizontally and vertically, for a pixel.
        private void ScreenSlopes(double xPx, double yPx, out double sx, out double sy)
        {
            sx = (xPx - _cx) / _kx;
            sy = (yPx - _cy) / _ky;
        }

        internal static double DistanceFor(double viewWidthLy, double tanHalfHorizontal) => viewWidthLy * 0.5 / tanHalfHorizontal;

        /// <summary>
        /// The camera axes for a heading and pitch. With h the heading and p the pitch, the horizontal look direction is
        /// (−sin h, cos h, 0) and screen right (cos h, sin h, 0); Forward = cos p · look − sin p · Z and Up = sin p · look +
        /// cos p · Z. Right = Forward × Up.
        /// </summary>
        internal static void AxesFor(double headingRad, double pitchRad, out (double x, double y, double z) right,
            out (double x, double y, double z) up, out (double x, double y, double z) forward)
        {
            double ch = Math.Cos(headingRad), sh = Math.Sin(headingRad);
            double cp = Math.Cos(pitchRad), sp = Math.Sin(pitchRad);
            double lx = -sh, ly = ch;
            right = (ch, sh, 0);
            forward = (cp * lx, cp * ly, -sp);
            up = (sp * lx, sp * ly, cp);
        }
    }
}
