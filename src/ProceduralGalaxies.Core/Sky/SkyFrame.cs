using System;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Orbits;

namespace ProceduralGalaxies.Core.Sky
{
    /// <summary>A proper rotation (unit quaternion, double precision). Immutable.</summary>
    public readonly struct SkyRotation : IEquatable<SkyRotation>
    {
        public readonly double X, Y, Z, W;

        public SkyRotation(double x, double y, double z, double w)
        {
            double n = Math.Sqrt(x * x + y * y + z * z + w * w);
            if (!(n > 0) || double.IsInfinity(n)) throw new ArgumentOutOfRangeException(nameof(w), "Not a rotation quaternion.");
            X = x / n;
            Y = y / n;
            Z = z / n;
            W = w / n;
        }

        public static SkyRotation Identity => new SkyRotation(0, 0, 0, 1);

        /// <summary>A rotation by <paramref name="radians"/> about <paramref name="axis"/> (right-handed).</summary>
        public static SkyRotation AboutAxis(Double3 axis, double radians)
        {
            Double3 a = axis.Normalized();
            double s = DetMath.Sin(radians / 2), c = DetMath.Cos(radians / 2);
            return new SkyRotation(a.X * s, a.Y * s, a.Z * s, c);
        }

        public SkyRotation Inverse => new SkyRotation(-X, -Y, -Z, W);

        /// <summary>This rotation followed by <paramref name="next"/>.</summary>
        public SkyRotation Then(SkyRotation next) => Multiply(next, this);

        public Double3 Apply(Double3 v)
        {
            // v' = v + 2w(q × v) + 2 q × (q × v)
            var q = new Double3(X, Y, Z);
            Double3 t = 2 * Double3.Cross(q, v);
            return v + W * t + Double3.Cross(q, t);
        }

        private static SkyRotation Multiply(SkyRotation a, SkyRotation b) => new SkyRotation(
            a.W * b.X + a.X * b.W + a.Y * b.Z - a.Z * b.Y,
            a.W * b.Y - a.X * b.Z + a.Y * b.W + a.Z * b.X,
            a.W * b.Z + a.X * b.Y - a.Y * b.X + a.Z * b.W,
            a.W * b.W - a.X * b.X - a.Y * b.Y - a.Z * b.Z);

        public bool Equals(SkyRotation o) => X == o.X && Y == o.Y && Z == o.Z && W == o.W;
        public override bool Equals(object? obj) => obj is SkyRotation r && Equals(r);
        public override int GetHashCode() => (X, Y, Z, W).GetHashCode();
        public override string ToString() => FormattableString.Invariant($"({X:G6}, {Y:G6}, {Z:G6}, {W:G6})");
    }

    /// <summary>
    /// One frame for the sky, the galaxy map and travel (docs/p5-plan.md decision 2, research 18 §4).
    /// <para>Core directions are galactic: right-handed, +Z galactic north (<see cref="SectorCoord"/>). Each system has
    /// its own orbit frame (right-handed, +z = the system's reference north, the common spin axis of all its bodies,
    /// because KSP bodies have no axial tilt). A galactic direction <c>g</c> is <c>R_sys · g</c> in the system frame.
    /// The plugin's sky cube stores <see cref="ToCube"/> of that (y and z swapped, Unity axes); the stock cube's rotation
    /// does the rest (P5 step 0, probe A2).</para>
    /// <para><c>R_sys</c> is home's frame for every system (docs/flying-plan.md FD10, owner answer F3, 2026-12-08): a fixed
    /// 60.2° tilt about galactic +X, the angle between the Sun's ecliptic and the galactic plane. Stars sit at their real
    /// galactic positions in KSP's frame (<see cref="ProceduralGalaxies.Core.Flight.GalaxyLayout"/> lays them out in this frame), so with one frame
    /// for every sky a loaded star's body lies where every sky draws its point (FD11). Until FD10 each system had its own
    /// uniformly random frame from its VBID; that drew Kerbol and the other loaded stars in the wrong place from any
    /// generated system once stars had real positions. The frame is for the sky, the maps and travel aiming only; it
    /// changes no generated output.</para>
    /// </summary>
    public static class SkyFrame
    {
        /// <summary>Home's tilt: the Sun's ecliptic is inclined about 60.2° to the galactic plane.</summary>
        public const double HomeTiltDegrees = 60.2;

        public static SkyRotation Home { get; } = SkyRotation.AboutAxis(Double3.UnitX, HomeTiltDegrees * Math.PI / 180);

        /// <summary>
        /// The galactic-to-system rotation of the star system <paramref name="star"/> (any VBID in it): <see cref="Home"/> for
        /// every system (FD10). Kept as a per-system call so every user asks the same question it always did.
        /// </summary>
        public static SkyRotation ForSystem(Vbid star)
        {
            if (star == null) throw new ArgumentNullException(nameof(star));
            return Home;
        }

        /// <summary>A galactic direction in the frame of the system <paramref name="system"/>.</summary>
        public static Double3 GalacticToSystem(Double3 galactic, SkyRotation system) => system.Apply(galactic);

        /// <summary>A system-frame direction back in galactic axes.</summary>
        public static Double3 SystemToGalactic(Double3 inSystem, SkyRotation system) => system.Inverse.Apply(inSystem);

        /// <summary>A system-frame vector in the sky cube's local axes (Unity: y up), as the plugin stores it.</summary>
        public static Double3 ToCube(Double3 inSystem) => new Double3(inSystem.X, inSystem.Z, inSystem.Y);
    }
}
