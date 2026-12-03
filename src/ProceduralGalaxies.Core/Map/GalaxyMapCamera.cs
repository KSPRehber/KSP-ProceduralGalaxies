using System;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Model;

namespace ProceduralGalaxies.Core.Map
{
    /// <summary>
    /// The galaxy map's orbit camera, in double precision (research 19 §3.3, §5.1; p5-plan decision 7). It holds a focus
    /// <see cref="GalaxyPosition"/>, a heading, a pitch and the width of the view at the focus; the eye sits
    /// <see cref="DistanceLy"/> back from the focus along the viewing direction. Take a <see cref="Snapshot"/> to project.
    /// <para>
    /// Orientation, in galactic axes (x, y in the disc, z galactic north): at heading 0 and pitch π/2 (top-down) the camera
    /// looks along −Z with +X to the right and +Y up on screen, so the map is not mirrored. Heading turns the camera about
    /// +Z: increasing it turns the camera counterclockwise seen from galactic north, so the map turns clockwise on screen.
    /// Top-down at heading h, screen right is (cos h, sin h, 0) and screen up is (−sin h, cos h, 0); at heading 90° screen
    /// right is +Y and screen up is −X. Lowering the pitch tilts the view: the eye moves back toward −(screen up) and
    /// down toward the plane.
    /// </para>
    /// <para>
    /// All of this is in the camera's <see cref="Frame"/>: galactic by default, a star system's frame while one is shown
    /// (read X, Y, Z for x, y, z and "the frame's horizontal plane" for the disc).
    /// </para>
    /// <para>
    /// Screen pixels have their origin at the bottom left with y up (Unity's <c>Input.mousePosition</c>). Not thread-safe:
    /// drive it from the main thread and hand snapshots to workers.
    /// </para>
    /// </summary>
    public sealed class GalaxyMapCamera
    {
        /// <summary>
        /// About 470 km: close enough for a KSP-scale planet to fill the view (docs/p5-plan.md steps 6 and 6c). Positions are
        /// sector-relative doubles (about 7e-15 ly, 66 m, of rounding), a third of a pixel at this width.
        /// </summary>
        public const double MinViewWidthLy = 5e-11;
        public const double MaxViewWidthLy = 200_000;

        /// <summary>60°.</summary>
        public const double DefaultVerticalFovRad = Math.PI / 3;

        /// <summary>Heading and pitch change per pixel of right-drag: 0.25°.</summary>
        public const double OrbitRadPerPixel = 0.25 * Math.PI / 180;

        /// <summary>View width factor per wheel notch.</summary>
        public const double ZoomPerNotch = 1.25;

        /// <summary>
        /// Pan and zoom work in the horizontal plane through the focus while the cursor's ray meets that plane within this
        /// many camera distances of the eye. Beyond it (the view is nearly edge-on, or the cursor is above the horizon) they
        /// work in the view plane through the focus instead.
        /// </summary>
        public const double MaxPlaneHitDistanceFactor = 10;

        private const double MinFovRad = 0.1 * Math.PI / 180;
        private const double MaxFovRad = 170 * Math.PI / 180;
        private const double TwoPi = 2 * Math.PI;

        private GalaxyPosition _focus;
        private double _heading;
        private double _pitch = Math.PI / 2;
        private double _width;
        private double _fov = DefaultVerticalFovRad;
        private int _screenW = 1920, _screenH = 1080;

        private bool _flying;
        private GalaxyPosition _flyFrom, _flyTo;
        private double _flyDx, _flyDy, _flyDz;
        private double _flyLogW0, _flyLogW1, _flyWidthTo;
        private double _flyElapsed, _flyDuration;

        public GalaxyMapCamera(GalaxyParameters parameters, GalaxyPosition focus, double viewWidthLy = 120_000)
        {
            Parameters = parameters ?? throw new ArgumentNullException(nameof(parameters));
            if (!IsFinite(focus)) throw new ArgumentException("The focus must be finite.", nameof(focus));
            if (double.IsNaN(viewWidthLy)) throw new ArgumentOutOfRangeException(nameof(viewWidthLy));
            _focus = Normalise(focus);
            _width = ClampWidth(viewWidthLy);
        }

        public GalaxyParameters Parameters { get; }

        /// <summary>The point the camera orbits and looks at. Setting it stops a fly-to; non-finite values are ignored.</summary>
        public GalaxyPosition Focus
        {
            get => _focus;
            set
            {
                if (!IsFinite(value)) return;
                StopFlying();
                _focus = Normalise(value);
            }
        }

        /// <summary>Rotation about the frame's +Z (galactic +Z by default), wrapped to [0, 2π) (see the class remarks). Non-finite values are ignored.</summary>
        public double HeadingRad
        {
            get => _heading;
            set
            {
                if (double.IsNaN(value) || double.IsInfinity(value)) return;
                double h = value % TwoPi;
                if (h < 0) h += TwoPi;
                if (h >= TwoPi) h = 0;
                _heading = h;
            }
        }

        /// <summary>
        /// Elevation of the eye above the horizontal plane through the focus, clamped to [−π/2, π/2]: π/2 looks straight
        /// down from galactic north, 0 is edge-on, negative looks up from below. Non-finite values are ignored.
        /// </summary>
        public double PitchRad
        {
            get => _pitch;
            set
            {
                if (double.IsNaN(value) || double.IsInfinity(value)) return;
                _pitch = Math.Max(-Math.PI / 2, Math.Min(Math.PI / 2, value));
            }
        }

        /// <summary>
        /// Width of the view at the focus distance, light-years, clamped to [<see cref="MinViewWidthLy"/>,
        /// <see cref="MaxViewWidthLy"/>]. Setting it stops a fly-to; NaN is ignored.
        /// </summary>
        public double ViewWidthLy
        {
            get => _width;
            set
            {
                if (double.IsNaN(value)) return;
                StopFlying();
                _width = ClampWidth(value);
            }
        }

        /// <summary>Vertical field of view, clamped to 0.1°–170°. Default 60°. NaN is ignored.</summary>
        public double VerticalFovRad
        {
            get => _fov;
            set
            {
                if (double.IsNaN(value)) return;
                _fov = Math.Max(MinFovRad, Math.Min(MaxFovRad, value));
            }
        }

        /// <summary>Screen width in pixels (at least 1). Default 1920.</summary>
        public int ScreenWidthPx
        {
            get => _screenW;
            set => _screenW = Math.Max(1, value);
        }

        /// <summary>Screen height in pixels (at least 1). Default 1080.</summary>
        public int ScreenHeightPx
        {
            get => _screenH;
            set => _screenH = Math.Max(1, value);
        }

        public void SetScreen(int widthPx, int heightPx)
        {
            ScreenWidthPx = widthPx;
            ScreenHeightPx = heightPx;
        }

        /// <summary>tan(vertical FOV / 2) × width / height.</summary>
        public double TanHalfHorizontal => Math.Tan(_fov / 2) * _screenW / _screenH;

        /// <summary>Eye to focus, light-years: (<see cref="ViewWidthLy"/> / 2) / tan(horizontal FOV / 2).</summary>
        public double DistanceLy => MapCameraSnapshot.DistanceFor(_width, TanHalfHorizontal);

        /// <summary>True while a <see cref="FlyTo"/> is under way.</summary>
        public bool IsFlying => _flying;

        /// <summary>An immutable copy for projecting and picking, safe to hand to a worker thread.</summary>
        public MapCameraSnapshot Snapshot() =>
            new MapCameraSnapshot(Parameters, _focus, _heading, _pitch, _width, _fov, _screenW, _screenH, _frame);

        private MapFrame _frame = MapFrame.Galactic;

        /// <summary>
        /// The frame heading and pitch are measured in: galactic by default; a star system's frame while one is shown, so
        /// the camera orbits the system's pole as KSP's map does and a hand-off keeps the picture upright (step 6d).
        /// </summary>
        public MapFrame Frame => _frame;

        /// <summary>
        /// Changes the frame. With <paramref name="keepView"/> the view direction stays as it is (heading and pitch are
        /// recomputed in the new frame); only the roll follows the new up axis. Does not stop a fly-to.
        /// </summary>
        public void SetFrame(MapFrame frame, bool keepView = true)
        {
            if (!keepView) { _frame = frame; return; }
            MapCameraSnapshot.AxesFor(_heading, _pitch, _frame, out _, out var up, out var forward);
            _frame = frame;
            AimAlong(forward, up);
        }

        /// <summary>
        /// Points the camera along <paramref name="forward"/> (galactic axes, any length), level in the current frame. Looking
        /// straight along the frame's pole, <paramref name="up"/> (if given) sets which way is up on screen.
        /// </summary>
        public void LookAlong((double x, double y, double z) forward, (double x, double y, double z)? up = null) =>
            AimAlong(forward, up ?? _frame.Z);

        private void AimAlong((double x, double y, double z) forward, (double x, double y, double z) upHint)
        {
            double l = Math.Sqrt(MapFrame.Dot(forward, forward));
            if (!(l > 0)) return;
            var f = (forward.x / l, forward.y / l, forward.z / l);
            double sp = -MapFrame.Dot(f, _frame.Z);
            sp = Math.Max(-1, Math.Min(1, sp));
            double p = Math.Asin(sp), cp = Math.Cos(p);
            // The horizontal look direction: from the forward when it is not along the pole, else from the up hint.
            double lx, ly;
            if (cp > 1e-6)
            {
                var look = (f.Item1 + sp * _frame.Z.x, f.Item2 + sp * _frame.Z.y, f.Item3 + sp * _frame.Z.z);
                lx = MapFrame.Dot(look, _frame.X);
                ly = MapFrame.Dot(look, _frame.Y);
            }
            else
            {
                lx = MapFrame.Dot(upHint, _frame.X) * Math.Sign(sp);
                ly = MapFrame.Dot(upHint, _frame.Y) * Math.Sign(sp);
            }
            if (Math.Abs(lx) + Math.Abs(ly) > 1e-12) HeadingRad = Math.Atan2(-lx, ly);
            _pitch = p;
        }

        /// <summary>
        /// Right-drag by a pixel delta (y up). Heading and pitch change by <see cref="OrbitRadPerPixel"/> per pixel:
        /// dragging right lowers the heading, so the map turns with the mouse (top-down it turns counterclockwise; tilted,
        /// the near edge follows the cursor); dragging up raises the pitch, toward top-down. The focus stays put.
        /// Stops a fly-to.
        /// </summary>
        public void Orbit(double dxPx, double dyPx)
        {
            StopFlying();
            if (!IsFinite(dxPx) || !IsFinite(dyPx)) return;
            HeadingRad = _heading - dxPx * OrbitRadPerPixel;
            PitchRad = _pitch + dyPx * OrbitRadPerPixel;
        }

        /// <summary>
        /// Left-drag: moves the focus so the point of the horizontal plane through the focus that was under
        /// (<paramref name="fromXPx"/>, <paramref name="fromYPx"/>) ends under (<paramref name="toXPx"/>,
        /// <paramref name="toYPx"/>). The focus keeps its height. When either ray misses the plane or meets it beyond
        /// <see cref="MaxPlaneHitDistanceFactor"/> camera distances (a nearly edge-on view), the view plane through the
        /// focus is dragged instead. Stops a fly-to.
        /// </summary>
        public void Pan(double fromXPx, double fromYPx, double toXPx, double toYPx)
        {
            StopFlying();
            if (!IsFinite(fromXPx) || !IsFinite(fromYPx) || !IsFinite(toXPx) || !IsFinite(toYPx)) return;
            MapCameraSnapshot s = Snapshot();
            if (PlaneHit(s, fromXPx, fromYPx, out GalaxyPosition a) && PlaneHit(s, toXPx, toYPx, out GalaxyPosition b))
            {
                var (dx, dy, dz) = InPlane(b.DeltaTo(a, Parameters)); // both lie in the plane: the focus keeps its height
                _focus = _focus.Offset(dx, dy, dz, Parameters);
                return;
            }
            var (fx, fy, fz) = s.ViewPlaneOffset(fromXPx, fromYPx);
            var (tx, ty, tz) = s.ViewPlaneOffset(toXPx, toYPx);
            _focus = _focus.Offset(fx - tx, fy - ty, fz - tz, Parameters);
        }

        /// <summary>
        /// Wheel: multiplies <see cref="ViewWidthLy"/> by <see cref="ZoomPerNotch"/>^(−<paramref name="notches"/>)
        /// (positive notches zoom in), clamped, keeping the point of the horizontal plane through the focus under the
        /// cursor fixed on screen. Falls back to the view plane as <see cref="Pan"/> does. Stops a fly-to.
        /// </summary>
        public void ZoomAbout(double xPx, double yPx, double notches)
        {
            StopFlying();
            if (!IsFinite(xPx) || !IsFinite(yPx) || !IsFinite(notches)) return;
            double width = ClampWidth(_width * Math.Pow(ZoomPerNotch, -notches));
            double k = width / _width;
            if (k == 1) return;
            MapCameraSnapshot s = Snapshot();
            double ax, ay, az;
            if (PlaneHit(s, xPx, yPx, out GalaxyPosition anchor)) (ax, ay, az) = InPlane(_focus.DeltaTo(anchor, Parameters));
            else (ax, ay, az) = s.ViewPlaneOffset(xPx, yPx);
            // Scale the camera about the anchor: focus' = anchor + k (focus − anchor). The eye scales the same way, so the
            // ray through the cursor still passes through the anchor.
            double f = 1 - k;
            _focus = _focus.Offset(f * ax, f * ay, f * az, Parameters);
            _width = width;
        }

        /// <summary>
        /// Starts a flight to <paramref name="target"/> with a view <paramref name="viewWidthLy"/> wide (clamped), over
        /// <paramref name="durationS"/> seconds of <see cref="Update"/> time: ease-out 1 − (1 − t)³, the focus moving
        /// along the sector-exact delta and the width in log space. A duration of zero or less jumps at once. Heading and
        /// pitch are kept. A flight ends exactly on the target and width.
        /// </summary>
        public void FlyTo(GalaxyPosition target, double viewWidthLy, double durationS = 0.65)
        {
            if (!IsFinite(target)) throw new ArgumentException("The target must be finite.", nameof(target));
            if (double.IsNaN(viewWidthLy)) throw new ArgumentOutOfRangeException(nameof(viewWidthLy));
            if (double.IsNaN(durationS)) throw new ArgumentOutOfRangeException(nameof(durationS));
            target = Normalise(target);
            double width = ClampWidth(viewWidthLy);
            if (!(durationS > 0))
            {
                _flying = false;
                _focus = target;
                _width = width;
                return;
            }
            _flyFrom = _focus;
            _flyTo = target;
            (_flyDx, _flyDy, _flyDz) = _focus.DeltaTo(target, Parameters);
            _flyLogW0 = Math.Log(_width);
            _flyLogW1 = Math.Log(width);
            _flyWidthTo = width;
            _flyElapsed = 0;
            _flyDuration = durationS;
            _flying = true;
        }

        /// <summary>
        /// Advances a fly-to by <paramref name="dtS"/> seconds. Returns true when this call moved the camera (the step that
        /// lands on the target included), false when no flight is under way.
        /// </summary>
        public bool Update(double dtS)
        {
            if (!_flying) return false;
            if (dtS > 0 && !double.IsInfinity(dtS)) _flyElapsed += dtS;
            else if (double.IsPositiveInfinity(dtS)) _flyElapsed = _flyDuration;
            double t = _flyElapsed / _flyDuration;
            if (t >= 1)
            {
                _focus = _flyTo;
                _width = _flyWidthTo;
                _flying = false;
                return true;
            }
            double u = 1 - t;
            double e = 1 - u * u * u;
            _focus = _flyFrom.Offset(e * _flyDx, e * _flyDy, e * _flyDz, Parameters);
            _width = ClampWidth(Math.Exp(_flyLogW0 + (_flyLogW1 - _flyLogW0) * e));
            return true;
        }

        /// <summary>Ends a fly-to where it is.</summary>
        public void StopFlying() => _flying = false;

        // The plane hit under a pixel, if it is close enough to be useful (see MaxPlaneHitDistanceFactor).
        private bool PlaneHit(MapCameraSnapshot s, double xPx, double yPx, out GalaxyPosition hit)
        {
            if (!s.IntersectHorizontalPlane(xPx, yPx, s.Focus, out hit)) return false;
            return s.Eye.DistanceLy(hit, Parameters) <= MaxPlaneHitDistanceFactor * s.DistanceLy;
        }

        // A vector with its part along the frame's Z removed (exactly zero z in the galactic frame).
        private (double x, double y, double z) InPlane((double x, double y, double z) v)
        {
            var n = _frame.Z;
            double d = MapFrame.Dot(v, n);
            return (v.x - d * n.x, v.y - d * n.y, v.z - d * n.z);
        }

        private GalaxyPosition Normalise(GalaxyPosition p) => p.Offset(0, 0, 0, Parameters);

        private static double ClampWidth(double w) => Math.Max(MinViewWidthLy, Math.Min(MaxViewWidthLy, w));

        private static bool IsFinite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);

        private static bool IsFinite(GalaxyPosition p) => IsFinite(p.LocalXLy) && IsFinite(p.LocalYLy) && IsFinite(p.LocalZLy);
    }
}
