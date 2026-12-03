using System;
using System.Runtime.CompilerServices;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Orbits;
using ProceduralGalaxies.Core.Sky;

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
        public const double MinNearLy = 1e-20;

        /// <summary>The far plane lies this far beyond the focus, light-years (the whole galaxy fits behind any focus).</summary>
        public const double FarBeyondFocusLy = 300_000;

        // Hot-path copies of the axes and the pixel scale.
        private readonly double _rx, _ry, _rz, _ux, _uy, _uz, _fx, _fy, _fz;
        private readonly double _cx, _cy, _kx, _ky;

        internal MapCameraSnapshot(GalaxyParameters parameters, GalaxyPosition focus, double headingRad, double pitchRad,
            double viewWidthLy, double verticalFovRad, int screenWidthPx, int screenHeightPx)
            : this(parameters, focus, headingRad, pitchRad, viewWidthLy, verticalFovRad, screenWidthPx, screenHeightPx, MapFrame.Galactic)
        {
        }

        internal MapCameraSnapshot(GalaxyParameters parameters, GalaxyPosition focus, double headingRad, double pitchRad,
            double viewWidthLy, double verticalFovRad, int screenWidthPx, int screenHeightPx, MapFrame frame)
        {
            Frame = frame;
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

            AxesFor(headingRad, pitchRad, frame, out var right, out var up, out var forward);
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

        /// <summary>The frame heading and pitch are measured in (its Z is the "up" the camera orbits about).</summary>
        public MapFrame Frame { get; }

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
        /// Intersects the ray through a pixel with the horizontal plane through <paramref name="through"/>: the plane
        /// normal to the frame's Z (galactic z by default). The hit lies in that plane exactly. False when the ray is
        /// parallel to the plane or meets it behind the eye.
        /// </summary>
        public bool IntersectHorizontalPlane(double xPx, double yPx, GalaxyPosition through, out GalaxyPosition hit)
        {
            var (dx, dy, dz) = RayDirection(xPx, yPx);
            var (ex, ey, ez) = Eye.DeltaTo(through, Parameters);
            var (nx, ny, nz) = Frame.Z;
            double dn = dx * nx + dy * ny + dz * nz;
            double t = (ex * nx + ey * ny + ez * nz) / dn;
            if (!(Math.Abs(dn) > 1e-12) || !(t > 0) || double.IsInfinity(t) || double.IsNaN(dx + dy))
            {
                hit = through;
                return false;
            }
            // hit − through = (eye + t·ray) − through, with its part along the normal removed so it lies in the plane exactly.
            double ox = t * dx - ex, oy = t * dy - ey, oz = t * dz - ez;
            double on = ox * nx + oy * ny + oz * nz;
            hit = through.Offset(ox - on * nx, oy - on * ny, oz - on * nz, Parameters);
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
        /// The camera axes for a heading and pitch in a frame (X, Y, Z). With h the heading and p the pitch, the horizontal
        /// look direction is −sin h · X + cos h · Y and screen right cos h · X + sin h · Y; Forward = cos p · look − sin p · Z
        /// and Up = sin p · look + cos p · Z. Right = Forward × Up. In the galactic frame: look (−sin h, cos h, 0).
        /// </summary>
        internal static void AxesFor(double headingRad, double pitchRad, out (double x, double y, double z) right,
            out (double x, double y, double z) up, out (double x, double y, double z) forward) =>
            AxesFor(headingRad, pitchRad, MapFrame.Galactic, out right, out up, out forward);

        internal static void AxesFor(double headingRad, double pitchRad, MapFrame f, out (double x, double y, double z) right,
            out (double x, double y, double z) up, out (double x, double y, double z) forward)
        {
            double ch = Math.Cos(headingRad), sh = Math.Sin(headingRad);
            double cp = Math.Cos(pitchRad), sp = Math.Sin(pitchRad);
            var (xx, xy, xz) = f.X;
            var (yx, yy, yz) = f.Y;
            var (zx, zy, zz) = f.Z;
            double lx = -sh * xx + ch * yx, ly = -sh * xy + ch * yy, lz = -sh * xz + ch * yz;
            right = (ch * xx + sh * yx, ch * xy + sh * yy, ch * xz + sh * yz);
            forward = (cp * lx - sp * zx, cp * ly - sp * zy, cp * lz - sp * zz);
            up = (sp * lx + cp * zx, sp * ly + cp * zy, sp * lz + cp * zz);
        }
    }

    /// <summary>
    /// The frame a map camera measures heading and pitch in: three orthonormal axes in galactic coordinates, right-handed.
    /// <see cref="Galactic"/> by default; a star system's frame (its north as Z) while one is shown, so the camera orbits
    /// the system's pole as KSP's map does (docs/p5-plan.md step 6d).
    /// </summary>
    public readonly struct MapFrame
    {
        public MapFrame((double x, double y, double z) x, (double x, double y, double z) y, (double x, double y, double z) z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public (double x, double y, double z) X { get; }
        public (double x, double y, double z) Y { get; }
        public (double x, double y, double z) Z { get; }

        public static MapFrame Galactic => new MapFrame((1, 0, 0), (0, 1, 0), (0, 0, 1));

        /// <summary>A star system's frame (<see cref="SkyFrame"/>): its axes in galactic coordinates, Z its north.</summary>
        public static MapFrame Of(SkyRotation system)
        {
            (double x, double y, double z) Axis(Double3 a)
            {
                Double3 g = SkyFrame.SystemToGalactic(a, system);
                return (g.X, g.Y, g.Z);
            }
            return new MapFrame(Axis(Double3.UnitX), Axis(Double3.UnitY), Axis(Double3.UnitZ));
        }

        /// <summary>
        /// The frame turned a fraction <paramref name="t"/> (0 to 1) of the way to <paramref name="to"/> along the shortest
        /// rotation between them (a slerp), for easing the camera between frames. Exact at 0 and 1; well defined for any
        /// pair, opposite poles included.
        /// </summary>
        public MapFrame Toward(MapFrame to, double t)
        {
            if (!(t > 0)) return this;
            if (t >= 1) return to;
            // The rotation taking this frame's axes onto the other's: R = Σ to.axis · this.axisᵀ, as a quaternion (Shepperd).
            double r00 = 0, r01 = 0, r02 = 0, r10 = 0, r11 = 0, r12 = 0, r20 = 0, r21 = 0, r22 = 0;
            void Add((double x, double y, double z) b, (double x, double y, double z) a)
            {
                r00 += b.x * a.x; r01 += b.x * a.y; r02 += b.x * a.z;
                r10 += b.y * a.x; r11 += b.y * a.y; r12 += b.y * a.z;
                r20 += b.z * a.x; r21 += b.z * a.y; r22 += b.z * a.z;
            }
            Add(to.X, X);
            Add(to.Y, Y);
            Add(to.Z, Z);
            double qw, qx, qy, qz, tr = r00 + r11 + r22;
            if (tr > 0)
            {
                double q = Math.Sqrt(tr + 1) * 2;
                qw = q / 4; qx = (r21 - r12) / q; qy = (r02 - r20) / q; qz = (r10 - r01) / q;
            }
            else if (r00 > r11 && r00 > r22)
            {
                double q = Math.Sqrt(1 + r00 - r11 - r22) * 2;
                qw = (r21 - r12) / q; qx = q / 4; qy = (r01 + r10) / q; qz = (r02 + r20) / q;
            }
            else if (r11 > r22)
            {
                double q = Math.Sqrt(1 + r11 - r00 - r22) * 2;
                qw = (r02 - r20) / q; qx = (r01 + r10) / q; qy = q / 4; qz = (r12 + r21) / q;
            }
            else
            {
                double q = Math.Sqrt(1 + r22 - r00 - r11) * 2;
                qw = (r10 - r01) / q; qx = (r02 + r20) / q; qy = (r12 + r21) / q; qz = q / 4;
            }
            if (qw < 0) { qw = -qw; qx = -qx; qy = -qy; qz = -qz; }
            double v = Math.Sqrt(qx * qx + qy * qy + qz * qz);
            if (!(v > 1e-15)) return this;
            var k = (qx / v, qy / v, qz / v);
            double angle = 2 * Math.Atan2(v, qw) * t, c = Math.Cos(angle), sn = Math.Sin(angle);
            (double x, double y, double z) Turn((double x, double y, double z) a)
            {
                var kxa = Cross(k, a);
                double kd = Dot(k, a) * (1 - c);
                return (a.x * c + kxa.x * sn + k.Item1 * kd, a.y * c + kxa.y * sn + k.Item2 * kd, a.z * c + kxa.z * sn + k.Item3 * kd);
            }
            // Turned, then re-orthonormalized (Z, X, Y = Z × X) so repeated easing cannot drift.
            var z = Norm(Turn(Z));
            var x = Turn(X);
            double d = Dot(x, z);
            x = Norm((x.x - d * z.x, x.y - d * z.y, x.z - d * z.z));
            return new MapFrame(x, Cross(z, x), z);
        }

        /// <summary>The angle of the rotation between two frames, radians (0 to π).</summary>
        public double AngleTo(MapFrame other)
        {
            double tr = Dot(other.X, X) + Dot(other.Y, Y) + Dot(other.Z, Z);
            return Math.Acos(Math.Max(-1, Math.Min(1, (tr - 1) / 2)));
        }

        internal static double Dot((double x, double y, double z) a, (double x, double y, double z) b) => a.x * b.x + a.y * b.y + a.z * b.z;

        internal static (double x, double y, double z) Cross((double x, double y, double z) a, (double x, double y, double z) b) =>
            (a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);

        private static (double x, double y, double z) Norm((double x, double y, double z) v)
        {
            double l = Math.Sqrt(v.x * v.x + v.y * v.y + v.z * v.z);
            return l > 0 ? (v.x / l, v.y / l, v.z / l) : (0, 0, 1);
        }
    }
}
