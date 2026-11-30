// Orbit math (display and physics), NOT seeded generation. See docs/determinism.md: the generation
// determinism rules do not apply here. Nothing that feeds galaxy generation may use this namespace.
using System;

namespace ProceduralGalaxies.Core.Orbits
{
    /// <summary>
    /// Position (m) and velocity (m/s) of a body relative to the centre of its reference body,
    /// in the right-handed orbit frame documented on <see cref="KeplerElements"/>.
    /// </summary>
    public readonly struct StateVector : IEquatable<StateVector>
    {
        public readonly Double3 Position;
        public readonly Double3 Velocity;

        public StateVector(Double3 position, Double3 velocity)
        {
            Position = position;
            Velocity = velocity;
        }

        /// <summary>Specific orbital energy v²/2 − μ/r (J/kg).</summary>
        public double SpecificEnergy(double mu) => 0.5 * Velocity.LengthSquared - mu / Position.Length;

        /// <summary>Specific angular momentum r × v (m²/s).</summary>
        public Double3 AngularMomentum => Double3.Cross(Position, Velocity);

        public bool Equals(StateVector other) => Position.Equals(other.Position) && Velocity.Equals(other.Velocity);
        public override bool Equals(object? obj) => obj is StateVector o && Equals(o);
        public override int GetHashCode() => unchecked(Position.GetHashCode() * 31 ^ Velocity.GetHashCode());
        public static bool operator ==(StateVector a, StateVector b) => a.Equals(b);
        public static bool operator !=(StateVector a, StateVector b) => !a.Equals(b);
        public override string ToString() => "r=" + Position + " v=" + Velocity;
    }
}
