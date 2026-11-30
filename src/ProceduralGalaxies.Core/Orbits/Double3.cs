// Orbit math (display and physics), NOT seeded generation. See docs/determinism.md: the generation
// determinism rules do not apply here, so Math.Sin/Cos/Sqrt/Exp are used freely. Nothing that feeds
// galaxy generation may call into ProceduralGalaxies.Core.Orbits.
using System;
using System.Globalization;

namespace ProceduralGalaxies.Core.Orbits
{
    /// <summary>
    /// Immutable double-precision 3-vector in the clean right-handed orbit frame described on
    /// <see cref="KeplerElements"/>. Named Double3 so it never clashes with KSP's (y-up) Vector3d;
    /// System.Numerics is not used because KSP's Mono BCL lacks it.
    /// </summary>
    public readonly struct Double3 : IEquatable<Double3>
    {
        public readonly double X;
        public readonly double Y;
        public readonly double Z;

        public Double3(double x, double y, double z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public static Double3 Zero => default;
        public static Double3 UnitX => new Double3(1, 0, 0);
        public static Double3 UnitY => new Double3(0, 1, 0);
        public static Double3 UnitZ => new Double3(0, 0, 1);

        public double LengthSquared => X * X + Y * Y + Z * Z;

        /// <summary>Euclidean length, scaled so it neither overflows nor underflows for extreme components.</summary>
        public double Length
        {
            get
            {
                double m = Math.Max(Math.Abs(X), Math.Max(Math.Abs(Y), Math.Abs(Z)));
                if (m == 0 || double.IsInfinity(m) || double.IsNaN(m)) return m;
                if (m > 1e150 || m < 1e-150)
                {
                    double x = X / m, y = Y / m, z = Z / m;
                    return m * Math.Sqrt(x * x + y * y + z * z);
                }
                return Math.Sqrt(LengthSquared);
            }
        }

        /// <summary>Unit vector in the same direction; the zero vector stays zero.</summary>
        public Double3 Normalized()
        {
            double l = Length;
            return l > 0 ? new Double3(X / l, Y / l, Z / l) : Zero;
        }

        public static double Dot(Double3 a, Double3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

        /// <summary>Right-handed cross product: UnitX × UnitY = UnitZ.</summary>
        public static Double3 Cross(Double3 a, Double3 b) =>
            new Double3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);

        public static double Distance(Double3 a, Double3 b) => (a - b).Length;

        public static Double3 operator +(Double3 a, Double3 b) => new Double3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static Double3 operator -(Double3 a, Double3 b) => new Double3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Double3 operator -(Double3 a) => new Double3(-a.X, -a.Y, -a.Z);
        public static Double3 operator *(Double3 a, double s) => new Double3(a.X * s, a.Y * s, a.Z * s);
        public static Double3 operator *(double s, Double3 a) => new Double3(a.X * s, a.Y * s, a.Z * s);
        public static Double3 operator /(Double3 a, double s) => new Double3(a.X / s, a.Y / s, a.Z / s);
        public static bool operator ==(Double3 a, Double3 b) => a.Equals(b);
        public static bool operator !=(Double3 a, Double3 b) => !a.Equals(b);

        public bool Equals(Double3 other) => X.Equals(other.X) && Y.Equals(other.Y) && Z.Equals(other.Z);
        public override bool Equals(object? obj) => obj is Double3 o && Equals(o);

        public override int GetHashCode()
        {
            unchecked
            {
                int h = X.GetHashCode();
                h = h * 397 ^ Y.GetHashCode();
                return h * 397 ^ Z.GetHashCode();
            }
        }

        public override string ToString() => string.Format(CultureInfo.InvariantCulture, "({0:R}, {1:R}, {2:R})", X, Y, Z);
    }
}
