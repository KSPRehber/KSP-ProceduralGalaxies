// Display kinematics, not generation: Math.* is fine here (docs/determinism.md applies to generation paths only).
using System;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Model;

namespace ProceduralGalaxies.Core.Browse
{
    /// <summary>
    /// Circular galactic orbits for the navigator's live values. Every star keeps its generated radius and height and
    /// moves on a circle about the galactic z axis, clockwise seen from galactic north (+Z), at the rotation
    /// curve speed v(R) = V·(1 − exp(−R / Rc)): flat at <see cref="FlatSpeedKms"/> (default 220 km/s) beyond the core,
    /// rising linearly inside it so the centre has no singularity. Generated positions are the positions at UT 0.
    /// Display only: nothing here feeds generation. Immutable and thread-safe.
    /// </summary>
    public sealed class GalacticOrbitModel
    {
        /// <summary>Kilometres per light-year.</summary>
        public const double KmPerLy = Astro.Units.LightYear / 1000.0;

        private const double SecondsPerMyr = 1e6 * Astro.Units.Year;

        public GalacticOrbitModel(double flatSpeedKms = 220, double coreRadiusLy = 1500)
        {
            if (!(flatSpeedKms >= 0) || double.IsInfinity(flatSpeedKms)) throw new ArgumentOutOfRangeException(nameof(flatSpeedKms));
            if (!(coreRadiusLy >= 0) || double.IsInfinity(coreRadiusLy)) throw new ArgumentOutOfRangeException(nameof(coreRadiusLy));
            FlatSpeedKms = flatSpeedKms;
            CoreRadiusLy = coreRadiusLy;
        }

        public static GalacticOrbitModel Default { get; } = new GalacticOrbitModel();

        /// <summary>Asymptotic circular speed (km/s).</summary>
        public double FlatSpeedKms { get; }

        /// <summary>Softening radius of the rotation curve (ly); 0 gives a perfectly flat curve.</summary>
        public double CoreRadiusLy { get; }

        /// <summary>Circular speed at galactocentric radius <paramref name="radiusLy"/> (km/s).</summary>
        public double CircularSpeedKms(double radiusLy)
        {
            if (CoreRadiusLy <= 0) return FlatSpeedKms;
            return FlatSpeedKms * -Expm1(-Math.Abs(radiusLy) / CoreRadiusLy);
        }

        /// <summary>Angular rate (rad/s) at radius <paramref name="radiusLy"/>; finite at the centre.</summary>
        public double AngularRate(double radiusLy)
        {
            double r = Math.Abs(radiusLy);
            if (r < 1e-9) return CoreRadiusLy > 0 ? FlatSpeedKms / (CoreRadiusLy * KmPerLy) : 0;
            return CircularSpeedKms(r) / (r * KmPerLy);
        }

        /// <summary>Time for one galactic orbit at radius <paramref name="radiusLy"/>, in millions of years (∞ when not rotating).</summary>
        public double GalacticYearMyr(double radiusLy)
        {
            double w = AngularRate(radiusLy);
            return w > 0 ? 2 * Math.PI / w / SecondsPerMyr : double.PositiveInfinity;
        }

        /// <summary>
        /// State at universal time <paramref name="ut"/> of a star generated at galactocentric (x, y, z) ly.
        /// The displacement since UT 0 is computed without cancellation, so nearby stars keep exact separations.
        /// </summary>
        public GalacticState StateAt(double x, double y, double z, double ut)
        {
            double r = Math.Sqrt(x * x + y * y);
            // Clockwise seen from +Z: SpiralArms' arms open counter-clockwise, so they trail the rotation, as in real spiral
            // galaxies (owner decision, P5 step 5; before it the disc turned the other way and the arms led).
            double angle = -AngularRate(r) * ut;
            double s = Math.Sin(angle);
            double h = Math.Sin(0.5 * angle);
            double cm1 = -2 * h * h; // cos(angle) − 1
            double dx = x * cm1 - y * s;
            double dy = x * s + y * cm1;
            double px = x + dx, py = y + dy;
            double v = CircularSpeedKms(r);
            double vx = 0, vy = 0;
            if (r > 1e-9)
            {
                vx = py / r * v;
                vy = -px / r * v;
            }
            return new GalacticState(x, y, z, dx, dy, vx, vy, 0, r);
        }

        /// <summary><see cref="StateAt(double,double,double,double)"/> for a <see cref="GalaxyPosition"/> at UT 0.</summary>
        public GalacticState StateAt(GalaxyPosition epochPosition, GalaxyParameters parameters, double ut)
        {
            var (x, y, z) = epochPosition.Galactocentric(parameters);
            return StateAt(x, y, z, ut);
        }

        private static double Expm1(double x) => Math.Abs(x) < 1e-5 ? x + 0.5 * x * x + x * x * x / 6.0 : Math.Exp(x) - 1.0;
    }

    /// <summary>A galactocentric position and velocity: UT-0 position plus displacement since then, velocity in km/s.</summary>
    public readonly struct GalacticState
    {
        public GalacticState(double x0, double y0, double z0, double dx, double dy, double vx, double vy, double vz, double radiusLy)
        {
            X0 = x0;
            Y0 = y0;
            Z0 = z0;
            Dx = dx;
            Dy = dy;
            Vx = vx;
            Vy = vy;
            Vz = vz;
            RadiusLy = radiusLy;
        }

        /// <summary>Galactocentric position at UT 0 (ly).</summary>
        public double X0 { get; }
        public double Y0 { get; }
        public double Z0 { get; }

        /// <summary>Displacement since UT 0 (ly); z does not change.</summary>
        public double Dx { get; }
        public double Dy { get; }

        /// <summary>Velocity (km/s).</summary>
        public double Vx { get; }
        public double Vy { get; }
        public double Vz { get; }

        /// <summary>Distance from the galactic axis (ly).</summary>
        public double RadiusLy { get; }

        public double X => X0 + Dx;
        public double Y => Y0 + Dy;
        public double Z => Z0;

        /// <summary>Height above the galactic plane (ly).</summary>
        public double HeightLy => Z0;

        public double SpeedKms => Math.Sqrt(Vx * Vx + Vy * Vy + Vz * Vz);

        /// <summary>Galactocentric longitude (degrees, [0, 360)), measured from +X towards +Y.</summary>
        public double LongitudeDeg => BrowseFormat.ToDegrees360(Math.Atan2(Y, X));
    }

    /// <summary>
    /// Where distances and relative velocities are measured from: the current system (moves with galactic rotation), a
    /// cruising vessel (straight line; rebuild it each tick from the vessel's state), or a fixed point. Immutable.
    /// </summary>
    public sealed class BrowseOrigin
    {
        private enum Motion
        {
            CoMoving,
            Linear,
            Fixed,
        }

        private readonly Motion _motion;
        private readonly double _x0, _y0, _z0;
        private readonly double _ut0;
        private readonly double _vx, _vy, _vz;

        private BrowseOrigin(Motion motion, GalaxyPosition position, GalaxyParameters p, Vbid? star, double ut0, double vx, double vy, double vz)
        {
            _motion = motion;
            Position = position;
            var (x, y, z) = position.Galactocentric(p);
            _x0 = x;
            _y0 = y;
            _z0 = z;
            StarId = star;
            _ut0 = ut0;
            _vx = vx;
            _vy = vy;
            _vz = vz;
        }

        /// <summary>The origin's position (at UT 0 for <see cref="AtStar"/>, at the reference time for <see cref="Linear"/>).</summary>
        public GalaxyPosition Position { get; }

        /// <summary>The star the origin sits at (the current system), if any. Rows with this VBID are flagged "Current system".</summary>
        public Vbid? StarId { get; }

        /// <summary>At a star (normally the current system), moving with it on its galactic orbit.</summary>
        public static BrowseOrigin AtStar(StarRecord star, GalaxyParameters parameters) =>
            new BrowseOrigin(Motion.CoMoving, GalaxyPosition.Of(star), parameters, star.Id, 0, 0, 0, 0);

        /// <summary>A point co-moving with galactic rotation, given by its UT-0 position.</summary>
        public static BrowseOrigin CoMoving(GalaxyPosition epochPosition, GalaxyParameters parameters, Vbid? star = null) =>
            new BrowseOrigin(Motion.CoMoving, epochPosition, parameters, star, 0, 0, 0, 0);

        /// <summary>A vessel at <paramref name="position"/> at time <paramref name="ut"/>, moving in a straight line at the given galactic velocity (km/s).</summary>
        public static BrowseOrigin Linear(GalaxyPosition position, double ut, double vxKms, double vyKms, double vzKms, GalaxyParameters parameters) =>
            new BrowseOrigin(Motion.Linear, position, parameters, null, ut, vxKms, vyKms, vzKms);

        /// <summary>A point at rest in the galactic frame (map focus, tests).</summary>
        public static BrowseOrigin Fixed(GalaxyPosition position, GalaxyParameters parameters) =>
            new BrowseOrigin(Motion.Fixed, position, parameters, null, 0, 0, 0, 0);

        /// <summary>The origin's state at <paramref name="ut"/>. Compute it once per tick and pass it to every row.</summary>
        public GalacticState StateAt(GalacticOrbitModel model, double ut)
        {
            switch (_motion)
            {
                case Motion.CoMoving:
                    return model.StateAt(_x0, _y0, _z0, ut);
                case Motion.Linear:
                {
                    double dt = (ut - _ut0) / GalacticOrbitModel.KmPerLy;
                    // z displacement folds into Z0 because GalacticState keeps z fixed.
                    return new GalacticState(_x0, _y0, _z0 + _vz * dt, _vx * dt, _vy * dt, _vx, _vy, _vz, Math.Sqrt(_x0 * _x0 + _y0 * _y0));
                }
                default:
                    return new GalacticState(_x0, _y0, _z0, 0, 0, 0, 0, 0, Math.Sqrt(_x0 * _x0 + _y0 * _y0));
            }
        }
    }

    /// <summary>A star's live values relative to an origin.</summary>
    public readonly struct StarMotion
    {
        public StarMotion(double distanceLy, double relativeSpeedKms, double rangeRateKms, GalacticState star)
        {
            DistanceLy = distanceLy;
            RelativeSpeedKms = relativeSpeedKms;
            RangeRateKms = rangeRateKms;
            Star = star;
        }

        public double DistanceLy { get; }
        public double RelativeSpeedKms { get; }
        /// <summary>Rate of change of distance (km/s): positive receding, negative closing.</summary>
        public double RangeRateKms { get; }
        /// <summary>The star's own galactic state (longitude, radius, orbital speed).</summary>
        public GalacticState Star { get; }

        /// <summary>Live values of a star generated at galactocentric (x, y, z) ly against an origin state at the same UT.</summary>
        public static StarMotion Compute(GalacticOrbitModel model, in GalacticState origin, double x, double y, double z, double ut)
        {
            GalacticState s = model.StateAt(x, y, z, ut);
            double ex = (x - origin.X0) + (s.Dx - origin.Dx);
            double ey = (y - origin.Y0) + (s.Dy - origin.Dy);
            double ez = z - origin.Z0;
            double d = Math.Sqrt(ex * ex + ey * ey + ez * ez);
            double vx = s.Vx - origin.Vx, vy = s.Vy - origin.Vy, vz = s.Vz - origin.Vz;
            double speed = Math.Sqrt(vx * vx + vy * vy + vz * vz);
            double rate = d > 0 ? (ex * vx + ey * vy + ez * vz) / d : 0;
            return new StarMotion(d, speed, rate, s);
        }
    }
}
