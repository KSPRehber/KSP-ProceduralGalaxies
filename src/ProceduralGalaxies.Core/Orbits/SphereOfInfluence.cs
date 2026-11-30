// Orbit math (display and physics), NOT seeded generation. See docs/determinism.md: the generation
// determinism rules do not apply here. Nothing that feeds galaxy generation may use this namespace.
using System;

namespace ProceduralGalaxies.Core.Orbits
{
    /// <summary>
    /// Sphere-of-influence radii. The mass ratio m/M equals the μ ratio, so callers pass gravitational
    /// parameters directly (stock KSP uses the parent's μ only, never μ_parent + μ_body).
    /// </summary>
    public static class SphereOfInfluence
    {
        /// <summary>Laplace SOI a·(m/M)^(2/5) (m), the radius stock KSP uses for <c>sphereOfInfluence</c>.</summary>
        public static double LaplaceRadius(double semiMajorAxis, double bodyMu, double parentMu)
        {
            Validate(semiMajorAxis, bodyMu, parentMu);
            return semiMajorAxis * Math.Pow(bodyMu / parentMu, 0.4);
        }

        /// <summary>Hill radius a(1 − e)·∛(m/(3M)) (m), evaluated at periapsis.</summary>
        public static double HillRadius(double semiMajorAxis, double eccentricity, double bodyMu, double parentMu)
        {
            Validate(semiMajorAxis, bodyMu, parentMu);
            if (!(eccentricity >= 0 && eccentricity < 1)) throw new ArgumentOutOfRangeException(nameof(eccentricity));
            return semiMajorAxis * (1.0 - eccentricity) * OrbitMath.Cbrt(bodyMu / (3.0 * parentMu));
        }

        private static void Validate(double a, double bodyMu, double parentMu)
        {
            if (!(a > 0) || double.IsInfinity(a)) throw new ArgumentOutOfRangeException(nameof(a));
            if (!(bodyMu > 0) || double.IsInfinity(bodyMu)) throw new ArgumentOutOfRangeException(nameof(bodyMu));
            if (!(parentMu > 0) || double.IsInfinity(parentMu)) throw new ArgumentOutOfRangeException(nameof(parentMu));
        }
    }
}
