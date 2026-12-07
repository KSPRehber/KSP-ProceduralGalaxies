using System;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Map;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Sky;
using Xunit;
using Xunit.Abstractions;

namespace ProceduralGalaxies.Core.Tests.Map
{
    public class GalaxyMapCameraTests
    {
        private readonly ITestOutputHelper _out;
        private static readonly GalaxyParameters P = GalaxyParameters.Default;
        private static readonly GalaxyPosition Home = HomeSystem.Position(P);
        private const double Deg = Math.PI / 180;

        public GalaxyMapCameraTests(ITestOutputHelper output) => _out = output;

        private static void Near((double x, double y, double z) a, double x, double y, double z, double tol = 1e-12)
        {
            Assert.True(Math.Abs(a.x - x) <= tol && Math.Abs(a.y - y) <= tol && Math.Abs(a.z - z) <= tol,
                $"({a.x}, {a.y}, {a.z}) != ({x}, {y}, {z})");
        }

        private static double Dot((double x, double y, double z) a, (double x, double y, double z) b) => a.x * b.x + a.y * b.y + a.z * b.z;

        private static (double x, double y, double z) Cross((double x, double y, double z) a, (double x, double y, double z) b) =>
            (a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);

        private static double Dist(GalaxyPosition a, GalaxyPosition b) => a.DistanceLy(b, P);

        private static GalaxyMapCamera RandomCamera(Random rng, double minPitchDeg = -90, double maxPitchDeg = 90)
        {
            var focus = Home.Offset(rng.NextDouble() * 400 - 200, rng.NextDouble() * 400 - 200, rng.NextDouble() * 100 - 50, P);
            var cam = new GalaxyMapCamera(P, focus, Math.Pow(10, rng.NextDouble() * 6 - 1.5))
            {
                HeadingRad = rng.NextDouble() * 2 * Math.PI,
                PitchRad = (minPitchDeg + rng.NextDouble() * (maxPitchDeg - minPitchDeg)) * Deg,
            };
            if (rng.Next(3) == 0) cam.SetScreen(800 + rng.Next(3000), 600 + rng.Next(1600));
            return cam;
        }

        [Fact]
        public void TopDown_ShowsPlusXRight_PlusYUp_NotMirrored()
        {
            var cam = new GalaxyMapCamera(P, Home, 100);
            Assert.Equal(0, cam.HeadingRad);
            Assert.Equal(Math.PI / 2, cam.PitchRad);
            MapCameraSnapshot s = cam.Snapshot();
            Near(s.Forward, 0, 0, -1);
            Near(s.Up, 0, 1, 0);
            Near(s.Right, 1, 0, 0);

            Assert.True(s.Project(Home, out double cx, out double cy, out double depth));
            Assert.Equal(960, cx, 9);
            Assert.Equal(540, cy, 9);
            Assert.Equal(s.DistanceLy, depth, 9);
            Assert.True(s.Project(Home.Offset(10, 0, 0, P), out double x, out double y, out _));
            Assert.True(x > cx + 1 && Math.Abs(y - cy) < 1e-9);
            Assert.True(s.Project(Home.Offset(0, 10, 0, P), out x, out y, out _));
            Assert.True(y > cy + 1 && Math.Abs(x - cx) < 1e-9);

            // The eye is straight above the focus (galactic north).
            var (ex, ey, ez) = Home.DeltaTo(s.Eye, P);
            Near((ex, ey, ez), 0, 0, s.DistanceLy, 1e-9);
        }

        [Fact]
        public void Heading90_TurnsTheCameraCounterclockwise_TheMapClockwise()
        {
            var cam = new GalaxyMapCamera(P, Home, 100) { HeadingRad = Math.PI / 2 };
            MapCameraSnapshot s = cam.Snapshot();
            Near(s.Right, 0, 1, 0);
            Near(s.Up, -1, 0, 0);
            Near(s.Forward, 0, 0, -1);
            s.Project(Home, out double cx, out double cy, out _);
            s.Project(Home.Offset(0, 10, 0, P), out double x, out double y, out _);
            Assert.True(x > cx + 1 && Math.Abs(y - cy) < 1e-9);  // +Y to the right
            s.Project(Home.Offset(10, 0, 0, P), out x, out y, out _);
            Assert.True(y < cy - 1 && Math.Abs(x - cx) < 1e-9);  // +X down
        }

        [Fact]
        public void Axes_AreOrthonormal_RightIsForwardCrossUp_PitchIsTheEyeElevation()
        {
            var rng = new Random(11);
            for (int k = 0; k < 200; k++)
            {
                GalaxyMapCamera cam = RandomCamera(rng);
                MapCameraSnapshot s = cam.Snapshot();
                Assert.Equal(1, Dot(s.Right, s.Right), 12);
                Assert.Equal(1, Dot(s.Up, s.Up), 12);
                Assert.Equal(1, Dot(s.Forward, s.Forward), 12);
                Assert.Equal(0, Dot(s.Right, s.Up), 12);
                Assert.Equal(0, Dot(s.Right, s.Forward), 12);
                Assert.Equal(0, Dot(s.Up, s.Forward), 12);
                var c = Cross(s.Forward, s.Up);
                Near(c, s.Right.x, s.Right.y, s.Right.z, 1e-12);
                Assert.Equal(0, s.Right.z, 15); // right is always horizontal: no roll
                var (ex, ey, ez) = s.Focus.DeltaTo(s.Eye, P);
                double d = Math.Sqrt(ex * ex + ey * ey + ez * ez);
                Assert.True(Math.Abs(d - s.DistanceLy) <= 1e-9 * s.DistanceLy, $"{d} vs {s.DistanceLy}");
                Assert.Equal(cam.PitchRad, Math.Asin(Math.Max(-1, Math.Min(1, ez / d))), 6);
            }
        }

        [Fact]
        public void Tilted_EyeIsBehindAndAbove_NearSideIsLow()
        {
            var cam = new GalaxyMapCamera(P, Home, 100) { PitchRad = 30 * Deg };
            MapCameraSnapshot s = cam.Snapshot();
            var (ex, ey, ez) = Home.DeltaTo(s.Eye, P);
            Assert.True(ey < 0 && ez > 0 && Math.Abs(ex) < 1e-9);
            Assert.Equal(Math.Tan(30 * Deg), ez / -ey, 9);
            s.Project(Home.Offset(0, -10, 0, P), out double x, out double y, out _); // the near side
            Assert.True(y < 540 - 1 && Math.Abs(x - 960) < 1e-9);
        }

        [Fact]
        public void ViewWidth_SpansTheScreenAtTheFocus_AndDistanceFollowsTheFov()
        {
            var cam = new GalaxyMapCamera(P, Home, 300) { HeadingRad = 1, PitchRad = 0.7 };
            cam.SetScreen(2560, 1440);
            MapCameraSnapshot s = cam.Snapshot();
            Assert.Equal(150 / (Math.Tan(Math.PI / 6) * 2560 / 1440), s.DistanceLy, 9);
            Assert.Equal(cam.DistanceLy, s.DistanceLy);
            Assert.Equal(1e-3 * s.DistanceLy, s.NearLy);
            Assert.Equal(s.DistanceLy + 300_000, s.FarLy);
            var (rx, ry, rz) = s.Right;
            s.Project(Home.Offset(150 * rx, 150 * ry, 150 * rz, P), out double x, out double y, out _);
            Assert.Equal(2560, x, 6);
            Assert.Equal(720, y, 6);
            var (ux, uy, uz) = s.Up;
            double halfHeight = 150.0 * 1440 / 2560;
            s.Project(Home.Offset(-halfHeight * ux, -halfHeight * uy, -halfHeight * uz, P), out x, out y, out _);
            Assert.Equal(1280, x, 6);
            Assert.Equal(0, y, 6);
            Assert.Equal(300.0 / 2560, s.LyPerPixelAtFocus, 12);
        }

        [Fact]
        public void Setters_WrapHeading_ClampPitchWidthFovAndScreen()
        {
            var cam = new GalaxyMapCamera(P, Home, 1e9);
            Assert.Equal(GalaxyMapCamera.MaxViewWidthLy, cam.ViewWidthLy);
            cam.ViewWidthLy = 1e-13;
            Assert.Equal(GalaxyMapCamera.MinViewWidthLy, cam.ViewWidthLy);
            Assert.Equal(5e-11, cam.ViewWidthLy);
            cam.ViewWidthLy = 2e-7;
            Assert.Equal(2e-7, cam.ViewWidthLy);
            cam.ViewWidthLy = 1e-13;
            cam.ViewWidthLy = double.NaN;
            Assert.Equal(GalaxyMapCamera.MinViewWidthLy, cam.ViewWidthLy);
            cam.HeadingRad = -0.25;
            Assert.Equal(2 * Math.PI - 0.25, cam.HeadingRad, 14);
            cam.HeadingRad = 7;
            Assert.Equal(7 - 2 * Math.PI, cam.HeadingRad, 14);
            cam.HeadingRad = 2 * Math.PI;
            Assert.Equal(0, cam.HeadingRad);
            cam.HeadingRad = double.NaN;
            Assert.Equal(0, cam.HeadingRad);
            cam.PitchRad = 3;
            Assert.Equal(Math.PI / 2, cam.PitchRad);
            cam.PitchRad = -3;
            Assert.Equal(-Math.PI / 2, cam.PitchRad);
            cam.SetScreen(0, -5);
            Assert.Equal(1, cam.ScreenWidthPx);
            Assert.Equal(1, cam.ScreenHeightPx);
            Assert.Equal(GalaxyMapCamera.DefaultVerticalFovRad, cam.VerticalFovRad);
            cam.VerticalFovRad = 10;
            Assert.True(cam.VerticalFovRad < Math.PI);
            Assert.Throws<ArgumentNullException>(() => new GalaxyMapCamera(null!, Home));
            // The focus is renormalised into its sector.
            cam.Focus = new GalaxyPosition(new SectorCoord(0, 0, 0), 64 * 3 + 1, -1, 5);
            Assert.Equal(new SectorCoord(3, -1, 0), cam.Focus.Sector);
            Assert.Equal(1, cam.Focus.LocalXLy, 12);
            Assert.Equal(63, cam.Focus.LocalYLy, 12);
        }

        [Fact]
        public void Orbit_RightLowersHeading_UpRaisesPitchTowardTopDown()
        {
            var cam = new GalaxyMapCamera(P, Home, 100) { PitchRad = 45 * Deg, HeadingRad = 1 };
            cam.Orbit(40, 0);
            Assert.Equal(1 - 10 * Deg, cam.HeadingRad, 12);
            cam.Orbit(0, 20);
            Assert.Equal(50 * Deg, cam.PitchRad, 12);
            cam.Orbit(0, -80);
            Assert.Equal(30 * Deg, cam.PitchRad, 12);
            cam.Orbit(0, 10_000);
            Assert.Equal(Math.PI / 2, cam.PitchRad);
            cam.Orbit(-8, 0);
            Assert.Equal(1 - 8 * Deg, cam.HeadingRad, 12);
            Assert.Equal(Home, cam.Focus); // orbiting never moves the focus

            // Tilted, the near edge follows the mouse to the right.
            cam.PitchRad = 30 * Deg;
            cam.HeadingRad = 0;
            GalaxyPosition nearSide = Home.Offset(0, -20, 0, P);
            cam.Snapshot().Project(nearSide, out double x0, out _, out _);
            cam.Orbit(10, 0);
            cam.Snapshot().Project(nearSide, out double x1, out _, out _);
            Assert.True(x1 > x0 + 1, $"{x0} -> {x1}");
        }

        [Fact]
        public void ProjectAndRayDirection_RoundTrip()
        {
            var rng = new Random(12);
            for (int k = 0; k < 300; k++)
            {
                GalaxyMapCamera cam = RandomCamera(rng);
                MapCameraSnapshot s = cam.Snapshot();
                double px = rng.NextDouble() * s.ScreenWidthPx * 1.4 - 0.2 * s.ScreenWidthPx;
                double py = rng.NextDouble() * s.ScreenHeightPx * 1.4 - 0.2 * s.ScreenHeightPx;
                var (dx, dy, dz) = s.RayDirection(px, py);
                Assert.Equal(1, dx * dx + dy * dy + dz * dz, 12);
                double t = s.DistanceLy * (0.01 + rng.NextDouble() * 3);
                GalaxyPosition point = s.Eye.Offset(t * dx, t * dy, t * dz, P);
                Assert.True(s.Project(point, out double x, out double y, out double depth));
                double tol = 1e-6 * s.ScreenWidthPx;
                Assert.True(Math.Abs(x - px) < tol && Math.Abs(y - py) < tol, $"({px}, {py}) -> ({x}, {y})");
                Assert.Equal(t * Dot((dx, dy, dz), s.Forward), depth, 6);
                // The fast path agrees with Project.
                var d = s.DeltaFromEye(point);
                Assert.True(s.ProjectDelta(d.x, d.y, d.z, out double x2, out double y2, out double depth2));
                Assert.Equal(x, x2);
                Assert.Equal(y, y2);
                Assert.Equal(depth, depth2);
            }
        }

        [Fact]
        public void Project_FalseBehindTheNearPlane()
        {
            var cam = new GalaxyMapCamera(P, Home, 100) { PitchRad = 20 * Deg };
            MapCameraSnapshot s = cam.Snapshot();
            var (fx, fy, fz) = s.Forward;
            Assert.False(s.Project(s.Eye.Offset(-fx, -fy, -fz, P), out double x, out _, out double depth));
            Assert.True(double.IsNaN(x));
            Assert.True(depth < 0);
            double inside = s.NearLy * 0.5;
            Assert.False(s.Project(s.Eye.Offset(inside * fx, inside * fy, inside * fz, P), out _, out _, out _));
            double beyond = s.NearLy * 2;
            Assert.True(s.Project(s.Eye.Offset(beyond * fx, beyond * fy, beyond * fz, P), out x, out double y, out _));
            Assert.Equal(960, x, 6);
            Assert.Equal(540, y, 6);
        }

        [Fact]
        public void IntersectHorizontalPlane_HitsAtTheExactHeight_UnderThePixel()
        {
            var rng = new Random(13);
            int hits = 0;
            for (int k = 0; k < 300; k++)
            {
                GalaxyMapCamera cam = RandomCamera(rng);
                MapCameraSnapshot s = cam.Snapshot();
                // The centre pixel looks at the focus.
                if (Math.Abs(cam.PitchRad) > 1 * Deg)
                {
                    Assert.True(s.IntersectHorizontalPlane(s.ScreenWidthPx / 2.0, s.ScreenHeightPx / 2.0, out GalaxyPosition c));
                    Assert.True(Dist(c, s.Focus) < 1e-9 * s.DistanceLy, Dist(c, s.Focus).ToString());
                }
                var through = s.Focus.Offset(0, 0, rng.NextDouble() * 40 - 20, P);
                double px = rng.NextDouble() * s.ScreenWidthPx, py = rng.NextDouble() * s.ScreenHeightPx;
                if (!s.IntersectHorizontalPlane(px, py, through, out GalaxyPosition hit)) continue;
                hits++;
                Assert.Equal(through.Sector.Z, hit.Sector.Z);
                Assert.Equal(through.LocalZLy, hit.LocalZLy);
                Assert.True(s.Project(hit, out double x, out double y, out _));
                double tol = 1e-6 * s.ScreenWidthPx;
                Assert.True(Math.Abs(x - px) < tol && Math.Abs(y - py) < tol, $"({px}, {py}) -> ({x}, {y})");
            }
            Assert.True(hits > 150, "hits " + hits);

            // Edge-on: the centre ray is parallel to the plane through the focus; rays going up never meet a plane below.
            var edge = new GalaxyMapCamera(P, Home, 100) { PitchRad = 0 }.Snapshot();
            Assert.False(edge.IntersectHorizontalPlane(960, 540, out _));
            GalaxyPosition below = Home.Offset(0, 0, -10, P);
            Assert.False(edge.IntersectHorizontalPlane(960, 900, below, out _));
            Assert.True(edge.IntersectHorizontalPlane(960, 100, below, out _));
        }

        [Fact]
        public void ZoomAbout_KeepsThePointUnderTheCursorFixed()
        {
            var rng = new Random(14);
            int planeCases = 0;
            for (int k = 0; k < 300; k++)
            {
                GalaxyMapCamera cam = RandomCamera(rng, 15, 90);
                double px = rng.NextDouble() * cam.ScreenWidthPx, py = rng.NextDouble() * cam.ScreenHeightPx;
                double notches = rng.Next(1, 4) * (rng.Next(2) == 0 ? -1 : 1);
                MapCameraSnapshot before = cam.Snapshot();
                bool plane = before.IntersectHorizontalPlane(px, py, out GalaxyPosition anchor) &&
                             before.Eye.DistanceLy(anchor, P) <= GalaxyMapCamera.MaxPlaneHitDistanceFactor * before.DistanceLy;
                double width = cam.ViewWidthLy;
                cam.ZoomAbout(px, py, notches);
                double expected = Math.Max(GalaxyMapCamera.MinViewWidthLy, Math.Min(GalaxyMapCamera.MaxViewWidthLy, width * Math.Pow(1.25, -notches)));
                Assert.Equal(expected, cam.ViewWidthLy, 9);
                MapCameraSnapshot after = cam.Snapshot();
                if (!plane) continue;
                planeCases++;
                Assert.Equal(before.Focus.Sector.Z, after.Focus.Sector.Z);
                Assert.Equal(before.Focus.LocalZLy, after.Focus.LocalZLy); // the focus stays at its height
                Assert.True(after.IntersectHorizontalPlane(px, py, out GalaxyPosition again));
                double scale = Math.Max(width, cam.ViewWidthLy);
                Assert.True(Dist(anchor, again) <= 1e-6 * scale, $"moved {Dist(anchor, again)} at width {scale}");
                Assert.True(after.Project(anchor, out double x, out double y, out _));
                Assert.True(Math.Abs(x - px) < 1e-6 * cam.ScreenWidthPx && Math.Abs(y - py) < 1e-6 * cam.ScreenWidthPx);
            }
            Assert.True(planeCases > 200, "plane cases " + planeCases);

            // Positive notches zoom in; clamped widths leave the focus alone.
            var c2 = new GalaxyMapCamera(P, Home, 1000);
            c2.ZoomAbout(100, 100, 1);
            Assert.Equal(800, c2.ViewWidthLy, 9);
            var c3 = new GalaxyMapCamera(P, Home, GalaxyMapCamera.MaxViewWidthLy);
            c3.ZoomAbout(100, 100, -2);
            Assert.Equal(Home, c3.Focus);
        }

        [Fact]
        public void ZoomAbout_EdgeOn_KeepsTheViewPlanePointFixed()
        {
            var cam = new GalaxyMapCamera(P, Home, 500) { PitchRad = 0, HeadingRad = 0.4 };
            double px = 1500, py = 900; // above the horizon: no plane hit
            MapCameraSnapshot before = cam.Snapshot();
            Assert.False(before.IntersectHorizontalPlane(px, py, out _));
            var (ox, oy, oz) = before.ViewPlaneOffset(px, py);
            GalaxyPosition anchor = before.Focus.Offset(ox, oy, oz, P);
            cam.ZoomAbout(px, py, 3);
            Assert.True(cam.Snapshot().Project(anchor, out double x, out double y, out _));
            Assert.Equal(px, x, 6);
            Assert.Equal(py, y, 6);
        }

        [Fact]
        public void Pan_KeepsTheDraggedPointUnderTheCursor()
        {
            var rng = new Random(15);
            int planeCases = 0;
            for (int k = 0; k < 300; k++)
            {
                GalaxyMapCamera cam = RandomCamera(rng, 10, 90);
                double fx = rng.NextDouble() * cam.ScreenWidthPx, fy = rng.NextDouble() * cam.ScreenHeightPx;
                double tx = fx + rng.NextDouble() * 400 - 200, ty = fy + rng.NextDouble() * 400 - 200;
                MapCameraSnapshot before = cam.Snapshot();
                double limit = GalaxyMapCamera.MaxPlaneHitDistanceFactor * before.DistanceLy;
                bool plane = before.IntersectHorizontalPlane(fx, fy, out GalaxyPosition grabbed) && before.Eye.DistanceLy(grabbed, P) <= limit &&
                             before.IntersectHorizontalPlane(tx, ty, out GalaxyPosition target) && before.Eye.DistanceLy(target, P) <= limit;
                cam.Pan(fx, fy, tx, ty);
                MapCameraSnapshot after = cam.Snapshot();
                if (plane)
                {
                    planeCases++;
                    Assert.Equal(before.Focus.Sector.Z, after.Focus.Sector.Z);
                    Assert.Equal(before.Focus.LocalZLy, after.Focus.LocalZLy);
                    Assert.True(after.Project(grabbed, out double x, out double y, out _));
                    double tol = 1e-6 * cam.ScreenWidthPx;
                    Assert.True(Math.Abs(x - tx) < tol && Math.Abs(y - ty) < tol, $"({tx}, {ty}) got ({x}, {y})");
                }
                else
                {
                    var (ox, oy, oz) = before.ViewPlaneOffset(fx, fy);
                    GalaxyPosition grabbedView = before.Focus.Offset(ox, oy, oz, P);
                    Assert.True(after.Project(grabbedView, out double x, out double y, out _));
                    Assert.Equal(tx, x, 6);
                    Assert.Equal(ty, y, 6);
                }
                Assert.Equal(before.HeadingRad, after.HeadingRad);
                Assert.Equal(before.ViewWidthLy, after.ViewWidthLy);
            }
            Assert.True(planeCases > 200, "plane cases " + planeCases);

            // Top-down, dragging right moves the map right: the focus moves to −X.
            var top = new GalaxyMapCamera(P, Home, 1920);
            top.Pan(100, 100, 200, 100);
            var (dx, dy, dz) = Home.DeltaTo(top.Focus, P);
            Assert.Equal(-100, dx, 9);
            Assert.Equal(0, dy, 9);
            Assert.Equal(0, dz);
        }

        // A random right-handed orthonormal frame.
        private static MapFrame RandomFrame(Random rng)
        {
            (double x, double y, double z) Unit()
            {
                while (true)
                {
                    double x = rng.NextDouble() * 2 - 1, y = rng.NextDouble() * 2 - 1, z = rng.NextDouble() * 2 - 1;
                    double l = Math.Sqrt(x * x + y * y + z * z);
                    if (l > 0.1 && l <= 1) return (x / l, y / l, z / l);
                }
            }
            var zA = Unit();
            var a = Unit();
            double d = Dot(a, zA);
            var xA = (a.x - d * zA.x, a.y - d * zA.y, a.z - d * zA.z);
            double lx = Math.Sqrt(Dot(xA, xA));
            xA = (xA.Item1 / lx, xA.Item2 / lx, xA.Item3 / lx);
            return new MapFrame(xA, Cross(zA, xA), zA);
        }

        private static void Orthonormal(MapFrame f, double tol)
        {
            Assert.Equal(1, Dot(f.X, f.X), tol);
            Assert.Equal(1, Dot(f.Y, f.Y), tol);
            Assert.Equal(1, Dot(f.Z, f.Z), tol);
            Assert.Equal(0, Dot(f.X, f.Y), tol);
            Assert.Equal(0, Dot(f.X, f.Z), tol);
            Assert.Equal(0, Dot(f.Y, f.Z), tol);
            var c = Cross(f.X, f.Y);
            Near(c, f.Z.x, f.Z.y, f.Z.z, tol); // right-handed
        }

        [Fact]
        public void Frame_TopDown_LooksAlongMinusZ_WithXRightAndYUp()
        {
            var rng = new Random(21);
            for (int k = 0; k < 50; k++)
            {
                MapFrame f = RandomFrame(rng);
                var cam = new GalaxyMapCamera(P, Home, 100) { HeadingRad = 0, PitchRad = Math.PI / 2 };
                cam.SetFrame(f, keepView: false);
                MapCameraSnapshot s = cam.Snapshot();
                Near(s.Forward, -f.Z.x, -f.Z.y, -f.Z.z, 1e-12);
                Near(s.Right, f.X.x, f.X.y, f.X.z, 1e-12);
                Near(s.Up, f.Y.x, f.Y.y, f.Y.z, 1e-12);
                Assert.Equal(f.Z, s.Frame.Z);
            }
            // The galactic frame is the default and changes nothing.
            var a = new GalaxyMapCamera(P, Home, 100) { HeadingRad = 1.1, PitchRad = 0.3 };
            MapCameraSnapshot before = a.Snapshot();
            a.SetFrame(MapFrame.Galactic, keepView: false);
            MapCameraSnapshot after = a.Snapshot();
            Assert.Equal(before.Forward, after.Forward);
            Assert.Equal(before.Up, after.Up);
        }

        [Fact]
        public void SetFrame_KeepsTheViewDirection_AndLevelsTheRollToTheNewPole()
        {
            var rng = new Random(22);
            for (int k = 0; k < 300; k++)
            {
                GalaxyMapCamera cam = RandomCamera(rng, -85, 85);
                if (rng.Next(2) == 0) cam.SetFrame(RandomFrame(rng), keepView: false);
                MapCameraSnapshot before = cam.Snapshot();
                MapFrame f = RandomFrame(rng);
                cam.SetFrame(f);
                MapCameraSnapshot after = cam.Snapshot();
                Near(after.Forward, before.Forward.x, before.Forward.y, before.Forward.z, 1e-9);
                Assert.Equal(before.Focus, after.Focus);
                Assert.Equal(before.ViewWidthLy, after.ViewWidthLy);
                // Level in the new frame: screen right is horizontal, screen up leans toward the pole.
                Assert.Equal(0, Dot(after.Right, f.Z), 9);
                Assert.True(Dot(after.Up, f.Z) >= -1e-12);
                // Pitch is the elevation of the eye above the frame's horizontal plane.
                Assert.Equal(Math.Sin(after.PitchRad), -Dot(after.Forward, f.Z), 9);
            }
        }

        [Fact]
        public void LookAlong_PointsTheCamera_AlongThePoleToo()
        {
            var rng = new Random(23);
            for (int k = 0; k < 200; k++)
            {
                var cam = new GalaxyMapCamera(P, Home, 100);
                MapFrame f = RandomFrame(rng);
                cam.SetFrame(f, keepView: false);
                var d = (rng.NextDouble() * 2 - 1, rng.NextDouble() * 2 - 1, rng.NextDouble() * 2 - 1);
                double l = Math.Sqrt(Dot(d, d));
                if (l < 0.1) continue;
                cam.LookAlong((d.Item1 * 3, d.Item2 * 3, d.Item3 * 3));
                MapCameraSnapshot s = cam.Snapshot();
                Near(s.Forward, d.Item1 / l, d.Item2 / l, d.Item3 / l, 1e-9);
                Assert.Equal(0, Dot(s.Right, f.Z), 9);
            }
            // Straight down the pole and straight up it.
            var c = new GalaxyMapCamera(P, Home, 100) { HeadingRad = 0.7, PitchRad = 0.2 };
            MapFrame g = RandomFrame(rng);
            c.SetFrame(g, keepView: false);
            c.LookAlong((-g.Z.x, -g.Z.y, -g.Z.z));
            Assert.Equal(Math.PI / 2, c.PitchRad, 12);
            Near(c.Snapshot().Forward, -g.Z.x, -g.Z.y, -g.Z.z, 1e-12);
            c.LookAlong(g.Z);
            Assert.Equal(-Math.PI / 2, c.PitchRad, 12);
            Near(c.Snapshot().Forward, g.Z.x, g.Z.y, g.Z.z, 1e-12);
            // A zero direction changes nothing.
            double h = c.HeadingRad, p = c.PitchRad;
            c.LookAlong((0, 0, 0));
            Assert.Equal(h, c.HeadingRad);
            Assert.Equal(p, c.PitchRad);
        }

        [Fact]
        public void Frame_PanAndZoom_KeepThePointUnderTheCursor_InTheFramesPlane()
        {
            var rng = new Random(24);
            int planeCases = 0;
            for (int k = 0; k < 300; k++)
            {
                GalaxyMapCamera cam = RandomCamera(rng, 15, 90);
                MapFrame f = RandomFrame(rng);
                cam.SetFrame(f, keepView: false);
                double px = rng.NextDouble() * cam.ScreenWidthPx, py = rng.NextDouble() * cam.ScreenHeightPx;
                double tx = px + rng.NextDouble() * 400 - 200, ty = py + rng.NextDouble() * 400 - 200;
                MapCameraSnapshot before = cam.Snapshot();
                double limit = GalaxyMapCamera.MaxPlaneHitDistanceFactor * before.DistanceLy;
                if (!before.IntersectHorizontalPlane(px, py, out GalaxyPosition grabbed) || before.Eye.DistanceLy(grabbed, P) > limit ||
                    !before.IntersectHorizontalPlane(tx, ty, out GalaxyPosition target) || before.Eye.DistanceLy(target, P) > limit) continue;
                planeCases++;
                double tol = 1e-6 * cam.ScreenWidthPx;
                // The plane hit lies in the frame's plane through the focus.
                Assert.True(Math.Abs(Dot(before.Focus.DeltaTo(grabbed, P), f.Z)) <= 1e-9 * cam.ViewWidthLy);

                cam.Pan(px, py, tx, ty);
                MapCameraSnapshot panned = cam.Snapshot();
                Assert.True(Math.Abs(Dot(before.Focus.DeltaTo(panned.Focus, P), f.Z)) <= 1e-9 * cam.ViewWidthLy, "the focus left the plane");
                Assert.True(panned.Project(grabbed, out double x, out double y, out _));
                Assert.True(Math.Abs(x - tx) < tol && Math.Abs(y - ty) < tol, $"pan: ({tx}, {ty}) got ({x}, {y})");

                if (!panned.IntersectHorizontalPlane(tx, ty, out GalaxyPosition anchor)) continue;
                double width = cam.ViewWidthLy;
                cam.ZoomAbout(tx, ty, rng.Next(1, 4) * (rng.Next(2) == 0 ? -1 : 1));
                MapCameraSnapshot zoomed = cam.Snapshot();
                Assert.True(Math.Abs(Dot(before.Focus.DeltaTo(zoomed.Focus, P), f.Z)) <= 1e-9 * Math.Max(width, cam.ViewWidthLy), "the focus left the plane");
                Assert.True(zoomed.Project(anchor, out x, out y, out _));
                Assert.True(Math.Abs(x - tx) < tol && Math.Abs(y - ty) < tol, $"zoom: ({tx}, {ty}) got ({x}, {y})");
            }
            Assert.True(planeCases > 150, "plane cases " + planeCases);
        }

        [Fact]
        public void MapFrame_Toward_GoesFromOneFrameToTheOther_StayingOrthonormal()
        {
            var rng = new Random(25);
            for (int k = 0; k < 100; k++)
            {
                MapFrame a = RandomFrame(rng), b = RandomFrame(rng);
                MapFrame start = a.Toward(b, 0), end = a.Toward(b, 1);
                Near(start.X, a.X.x, a.X.y, a.X.z, 1e-12);
                Near(start.Z, a.Z.x, a.Z.y, a.Z.z, 1e-12);
                Near(end.X, b.X.x, b.X.y, b.X.z, 1e-12);
                Near(end.Y, b.Y.x, b.Y.y, b.Y.z, 1e-12);
                Near(end.Z, b.Z.x, b.Z.y, b.Z.z, 1e-12);
                MapFrame m = a;
                for (int i = 0; i < 100; i++)
                {
                    m = m.Toward(b, 0.15);
                    Orthonormal(m, 1e-12);
                }
                Assert.True(Dot(m.Z, b.Z) > 1 - 1e-6 && Dot(m.X, b.X) > 1 - 1e-6, "eased frame did not converge");
            }
            Orthonormal(MapFrame.Galactic, 0);

            // A system's frame: its north is the system's +Z in galactic axes.
            MapFrame home = MapFrame.Of(SkyFrame.Home);
            Orthonormal(home, 1e-12);
            var n = SkyFrame.SystemToGalactic(ProceduralGalaxies.Core.Orbits.Double3.UnitZ, SkyFrame.Home);
            Near(home.Z, n.X, n.Y, n.Z, 1e-15);
            Assert.Equal(SkyFrame.HomeTiltDegrees * Deg, home.AngleTo(MapFrame.Galactic), 9);

            // Halfway is half the turn, about the same axis, opposite poles included.
            foreach (double angleDeg in new[] { 10.0, 90, 170, 180 })
            {
                MapFrame a = RandomFrame(rng);
                var axis = RandomFrame(rng).Z;
                (double x, double y, double z) Rot((double x, double y, double z) v, double th)
                {
                    var c = Cross(axis, v);
                    double kd = Dot(axis, v) * (1 - Math.Cos(th));
                    return (v.x * Math.Cos(th) + c.x * Math.Sin(th) + axis.x * kd, v.y * Math.Cos(th) + c.y * Math.Sin(th) + axis.y * kd,
                            v.z * Math.Cos(th) + c.z * Math.Sin(th) + axis.z * kd);
                }
                double full = angleDeg * Deg;
                var b = new MapFrame(Rot(a.X, full), Rot(a.Y, full), Rot(a.Z, full));
                Assert.Equal(full, a.AngleTo(b), 9);
                MapFrame half = a.Toward(b, 0.5);
                Orthonormal(half, 1e-12);
                Assert.Equal(full / 2, a.AngleTo(half), 7);
                Assert.Equal(full / 2, half.AngleTo(b), 7);
                if (angleDeg < 180)
                {
                    var hz = Rot(a.Z, full / 2);
                    Near(half.Z, hz.x, hz.y, hz.z, 1e-9);
                }
            }
        }

        [Fact]
        public void FlyTo_EasesOut_AndLandsExactlyOnTheTarget()
        {
            var cam = new GalaxyMapCamera(P, Home, 120_000);
            var target = new GalaxyPosition(new SectorCoord(-131, 77, -2), 12.345678901, 0.000001, 63.75);
            cam.FlyTo(target, 1.5);
            Assert.True(cam.IsFlying);
            double prevDist = Dist(cam.Focus, target), prevWidth = cam.ViewWidthLy;
            int steps = 0;
            double firstStepFraction = double.NaN;
            while (cam.Update(1 / 60.0))
            {
                steps++;
                double d = Dist(cam.Focus, target);
                Assert.True(d <= prevDist);
                Assert.True(cam.ViewWidthLy <= prevWidth);
                if (steps == 1) firstStepFraction = 1 - d / Dist(Home, target);
                prevDist = d;
                prevWidth = cam.ViewWidthLy;
                Assert.True(steps < 100);
            }
            Assert.False(cam.IsFlying);
            Assert.Equal(target, cam.Focus);
            Assert.Equal(1.5, cam.ViewWidthLy);
            Assert.InRange(steps, 39, 41); // 0.65 s at 60 fps
            double t = 1 / 60.0 / 0.65;
            Assert.Equal(1 - Math.Pow(1 - t, 3), firstStepFraction, 6); // ease-out
            Assert.False(cam.Update(1));

            // Any manual move stops a flight where it is.
            cam.FlyTo(Home, 500);
            cam.Update(0.1);
            GalaxyPosition mid = cam.Focus;
            cam.Orbit(1, 0);
            Assert.False(cam.IsFlying);
            Assert.False(cam.Update(0.1));
            Assert.Equal(mid, cam.Focus);
            cam.FlyTo(Home, 500);
            cam.Pan(0, 0, 1, 1);
            Assert.False(cam.IsFlying);
            cam.FlyTo(Home, 500);
            cam.ZoomAbout(10, 10, 1);
            Assert.False(cam.IsFlying);
            cam.FlyTo(Home, 500);
            cam.StopFlying();
            Assert.False(cam.IsFlying);

            // A zero duration jumps.
            cam.FlyTo(target, 7, 0);
            Assert.False(cam.IsFlying);
            Assert.Equal(target, cam.Focus);
            Assert.Equal(7, cam.ViewWidthLy);
        }

        [Fact]
        public void Snapshot_IsACopy()
        {
            var cam = new GalaxyMapCamera(P, Home, 100);
            MapCameraSnapshot s = cam.Snapshot();
            cam.Orbit(100, -100);
            cam.Pan(0, 0, 300, 300);
            cam.ZoomAbout(0, 0, 3);
            Assert.Equal(Home, s.Focus);
            Assert.Equal(100, s.ViewWidthLy);
            Near(s.Forward, 0, 0, -1);
        }

        /// <summary>
        /// 59 000 ly from the centre with a 0.01 ly view (5.2e-6 ly per pixel): a star's projection moves smoothly and
        /// exactly as the focus creeps by 1e-8 ly steps, across a sector boundary too, and equals the projection of the
        /// same scene moved by whole sectors to the origin.
        /// </summary>
        [Fact]
        public void FarFromTheCentre_TinyViews_StayStable()
        {
            var star = new GalaxyPosition(new SectorCoord(921, 3, -1), 0.0002, 12.25, 63.9995); // ~59 000 ly, next to a sector edge
            Assert.InRange(Math.Sqrt(Math.Pow(star.Galactocentric(P).x, 2) + Math.Pow(star.Galactocentric(P).y, 2)), 58_900, 59_100);
            foreach (double pitch in new[] { 90 * Deg, 35 * Deg })
            {
                var start = star.Offset(-0.0002 - 1e-5, 0.0013, 0, P); // the focus starts 1e-5 ly inside the neighbouring sector (920)
                Assert.Equal(920, start.Sector.X);
                var cam = new GalaxyMapCamera(P, start, 0.01) { PitchRad = pitch, HeadingRad = 0.3 };
                MapCameraSnapshot s0 = cam.Snapshot();
                Assert.True(s0.Project(star, out double x0, out double y0, out _));
                Assert.InRange(x0, 0, 1920);
                double maxErr = 0;
                const double step = 1e-8; // 0.002 px
                for (int k = 1; k <= 400; k++)
                {
                    cam.Focus = start.Offset(k * step * 6, k * step * 3, 0, P); // crosses into sector 921 on the way
                    MapCameraSnapshot s = cam.Snapshot();
                    Assert.True(s.Project(star, out double x, out double y, out _));
                    // Moving the camera by v moves the star by −v on screen: compare with the linear prediction.
                    var (vx, vy, vz) = (k * step * 6, k * step * 3, 0.0);
                    s0.Project(star.Offset(-vx, -vy, -vz, P), out double ex, out double ey, out _);
                    maxErr = Math.Max(maxErr, Math.Max(Math.Abs(x - ex), Math.Abs(y - ey)));
                }
                Assert.Equal(921, cam.Focus.Sector.X); // the focus crossed the sector edge on the way
                _out.WriteLine($"pitch {pitch / Deg:0}°: max deviation {maxErr:E2} px over 400 steps of {step} ly");
                Assert.True(maxErr < 0.1, "max deviation " + maxErr);

                // The same scene at the origin, moved by whole sectors.
                var shift = new SectorCoord(921, 3, -1);
                GalaxyPosition Move(GalaxyPosition p) =>
                    new GalaxyPosition(new SectorCoord(p.Sector.X - shift.X, p.Sector.Y - shift.Y, p.Sector.Z - shift.Z), p.LocalXLy, p.LocalYLy, p.LocalZLy);
                var local = new GalaxyMapCamera(P, Move(start), 0.01) { PitchRad = pitch, HeadingRad = 0.3 }.Snapshot();
                Assert.True(local.Project(Move(star), out double lx, out double ly, out _));
                Assert.True(Math.Abs(lx - x0) < 1e-6 && Math.Abs(ly - y0) < 1e-6, $"({x0}, {y0}) vs ({lx}, {ly})");
            }
        }

        /// <summary>
        /// The deepest zoom (step 6, "the system on the map"): the view reaches <see cref="GalaxyMapCamera.MinViewWidthLy"/>
        /// = 5e-11 ly (about 470 km: a planet fills the view), and the near plane stays 1e-3 of the camera distance there at any field of view.
        /// </summary>
        [Fact]
        public void DeepestZoom_KeepsTheNearPlaneAFractionOfTheDistance()
        {
            Assert.Equal(5e-11, GalaxyMapCamera.MinViewWidthLy);
            var cam = new GalaxyMapCamera(P, Home, 1);
            for (int k = 0; k < 200; k++) cam.ZoomAbout(960, 540, 1);
            Assert.Equal(GalaxyMapCamera.MinViewWidthLy, cam.ViewWidthLy);
            Assert.True(Dist(Home, cam.Focus) < 1e-12); // zooming about the centre leaves the focus where it was
            foreach (double fovDeg in new[] { 0.1, 60, 170 })
                foreach (var (w, h) in new[] { (1920, 1080), (4000, 600), (600, 4000) })
                {
                    cam.VerticalFovRad = fovDeg * Deg;
                    cam.SetScreen(w, h);
                    MapCameraSnapshot s = cam.Snapshot();
                    Assert.True(s.NearLy > MapCameraSnapshot.MinNearLy, $"near {s.NearLy} at {fovDeg}°, {w}×{h}");
                    Assert.Equal(MapCameraSnapshot.NearFraction * s.DistanceLy, s.NearLy);
                    // The focus itself is in front of the near plane and projects to the centre of the screen.
                    Assert.True(s.Project(cam.Focus, out double x, out double y, out double depth));
                    Assert.True(Math.Abs(x - w / 2.0) < 0.01 && Math.Abs(y - h / 2.0) < 0.01, $"({x}, {y})");
                    Assert.True(Math.Abs(depth - s.DistanceLy) < 1e-13, $"depth {depth} vs {s.DistanceLy}");
                }
        }

        /// <summary>
        /// 59 000 ly from the centre with a 1e-6 ly view (5.2e-10 ly, about 4 900 km, per pixel): a point 1 AU from the focused
        /// star projects at the expected pixel, and follows 1e-12 ly nudges of the focus (0.002 px each) to within 0.1 px.
        /// Points inside the view behave the same, down to the deepest zoom.
        /// </summary>
        /// <summary>
        /// At the map's floor (a planet filling the view) positions are only as exact as their sector-relative doubles,
        /// about 7e-15 ly; a point in the view still lands within a pixel of where it should, at any distance from the centre.
        /// </summary>
        [Fact]
        public void AtTheFloor_PointsInTheView_LandWithinAPixel()
        {
            foreach (var star in new[]
            {
                new GalaxyPosition(new SectorCoord(420, 0, 0), 32.123456789, 31.987654321, 32.5),
                new GalaxyPosition(new SectorCoord(921, 3, -1), 63.9997, 12.25, 0.0004),
            })
            foreach (double pitch in new[] { 90 * Deg, 30 * Deg })
            {
                double width = GalaxyMapCamera.MinViewWidthLy;
                var cam = new GalaxyMapCamera(P, star, width) { PitchRad = pitch, HeadingRad = 1.1 };
                MapCameraSnapshot s = cam.Snapshot();
                var (rx, ry, rz) = s.Right;
                var (ux, uy, uz) = s.Up;
                double a = 0.3 * width, b = -0.2 * width;
                GalaxyPosition p = star.Offset(a * rx + b * ux, a * ry + b * uy, a * rz + b * uz, P);
                Assert.True(s.Project(p, out double x, out double y, out _));
                double ex = 960 + 0.3 * 1920, ey = 540 - 0.2 * 1920;
                Assert.True(Math.Abs(x - ex) < 1 && Math.Abs(y - ey) < 1, $"pitch {pitch / Deg:0}: ({x}, {y}) expected ({ex}, {ey})");
            }
        }

        [Fact]
        public void FarFromTheCentre_SystemScaleViews_StayStable()
        {
            const double Au = Astro.Units.AU / Astro.Units.LightYear;
            var star = new GalaxyPosition(new SectorCoord(921, 3, -1), 0.0002, 12.25, 63.9995); // ~59 000 ly, near a sector edge
            var (gx, gy, _) = star.Galactocentric(P);
            Assert.InRange(Math.Sqrt(gx * gx + gy * gy), 58_900, 59_100);
            // 1e-8 ly: a moon system; the map's floor (5e-11 ly, a planet filling the view) is checked more loosely below.
            foreach (double width in new[] { 1e-6, 1e-8 })
            foreach (double pitch in new[] { 90 * Deg, 35 * Deg })
            {
                var cam = new GalaxyMapCamera(P, star, width) { PitchRad = pitch, HeadingRad = 0.3 };
                MapCameraSnapshot s0 = cam.Snapshot();
                double pxPerLy = 1920 / width;
                var (rx, ry, rz) = s0.Right;
                var (ux, uy, uz) = s0.Up;
                // A point 1 AU to the right of the star (off screen at these widths, but in front of the camera), and one inside
                // the view, 0.3 widths right and 0.2 widths up.
                var points = new (GalaxyPosition p, double x, double y)[]
                {
                    (star.Offset(Au * rx, Au * ry, Au * rz, P), 960 + Au * pxPerLy, 540),
                    (star.Offset(0.3 * width * rx + 0.2 * width * ux, 0.3 * width * ry + 0.2 * width * uy, 0.3 * width * rz + 0.2 * width * uz, P),
                        960 + 0.3 * 1920, 540 + 0.2 * 1920),
                };
                foreach (var (p, ex, ey) in points)
                {
                    // The 1 AU point is millions of pixels off screen at the deepest zoom; its double rounding there (a pixel
                    // or two in 3e6) does not matter, so it is held to within ten screen widths of the view only.
                    if (Math.Abs(ex - 960) > 10 * 1920) continue;
                    Assert.True(s0.Project(p, out double x0, out double y0, out _));
                    Assert.True(Math.Abs(x0 - ex) < 0.01 && Math.Abs(y0 - ey) < 0.01,
                        $"width {width}, pitch {pitch / Deg:0}°: ({x0}, {y0}) expected ({ex}, {ey})");
                    double maxErr = 0, maxLinearErr = 0;
                    const double step = 1e-12;
                    for (int k = 1; k <= 200; k++)
                    {
                        // Nudge the focus within the view plane by (a, b) along (right, up): every point at the focus depth
                        // moves by exactly −(a, b) × pixels per ly on screen.
                        double a = k * step * 0.6, b = -k * step * 0.8;
                        var (vx, vy, vz) = (a * rx + b * ux, a * ry + b * uy, a * rz + b * uz);
                        cam.Focus = star.Offset(vx, vy, vz, P);
                        MapCameraSnapshot s = cam.Snapshot();
                        Assert.True(s.Project(p, out double x, out double y, out _));
                        maxErr = Math.Max(maxErr, Math.Max(Math.Abs(x - (ex - a * pxPerLy)), Math.Abs(y - (ey - b * pxPerLy))));
                        // And the same as moving the point by −v instead.
                        s0.Project(p.Offset(-vx, -vy, -vz, P), out double px, out double py, out _);
                        maxLinearErr = Math.Max(maxLinearErr, Math.Max(Math.Abs(x - px), Math.Abs(y - py)));
                    }
                    cam.Focus = star;
                    _out.WriteLine($"width {width} ly, pitch {pitch / Deg:0}°, point at {ex - 960:0} px: max deviation {maxErr:E2} px from " +
                                   $"the expected pixel, {maxLinearErr:E2} px from moving the point, over 200 steps of {step} ly");
                    // Under 0.1 px. The 1 AU point at the deepest zoom lies 300 000 px off centre, where the rounding of the
                    // eye's depth (about 1e-14 ly of 5e-8) shows as up to 0.02 px; points in the view stay under 1e-4 px.
                    Assert.True(maxErr < 0.1, "max deviation " + maxErr);
                    Assert.True(maxLinearErr < 0.1, "max deviation " + maxLinearErr);
                    if (Math.Abs(ex - 960) < 1920) Assert.True(maxErr < 1e-3, "max deviation in the view " + maxErr);
                }
            }
        }
    }
}
