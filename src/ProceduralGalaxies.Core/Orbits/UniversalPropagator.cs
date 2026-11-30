// Orbit math (display and physics), NOT seeded generation. See docs/determinism.md: the generation
// determinism rules do not apply here. Nothing that feeds galaxy generation may use this namespace.
using System;

namespace ProceduralGalaxies.Core.Orbits
{
    /// <summary>
    /// Two-body propagation with the universal variable χ and Stumpff functions c2, c3
    /// (Goodyear 1965 / Shepperd 1985 formulation, written from the equations, not ported). One code
    /// path covers elliptic, parabolic and hyperbolic motion, so there is no singularity at e = 1.
    /// <para>
    /// The universal Kepler equation √μ·Δt = σ0χ²c2 + (1 − αr0)χ³c3 + r0χ is monotonic in χ
    /// (its derivative is r &gt; 0), so it is solved by Newton inside an expanding bracket with
    /// bisection fallback (rtsafe): guaranteed to terminate, at most <see cref="MaxIterations"/> steps.
    /// The Lagrange coefficients g and ġ are evaluated in forms that avoid the Δt − χ³c3/√μ and
    /// 1 − χ²c2/r cancellations, which matters for extreme hyperbolas propagated from periapsis.
    /// </para>
    /// Pure function of its inputs: safe to call from worker threads (data-only travellers).
    /// </summary>
    public static class UniversalPropagator
    {
        public const int MaxIterations = 200;

        /// <summary>|√(−ψ)| above which cosh/sinh would approach double overflow.</summary>
        private const double MaxHyperbolicArgument = 700.0;

        /// <summary>
        /// Propagates a state by <paramref name="dt"/> seconds (either sign) about a point mass with
        /// gravitational parameter <paramref name="mu"/> (m³/s²). Elliptic Δt is first reduced modulo
        /// the period and propagated directly from the state; open orbits are converted to elements and
        /// propagated from their periapsis state, which avoids cancellation for inbound extreme hyperbolas.
        /// Throws if the hyperbolic arc would need cosh beyond double range.
        /// </summary>
        public static StateVector Propagate(StateVector state, double mu, double dt)
        {
            if (!(mu > 0) || double.IsInfinity(mu)) throw new ArgumentOutOfRangeException(nameof(mu));
            double r0 = state.Position.Length;
            if (!(r0 > 0) || double.IsInfinity(r0)) throw new ArgumentOutOfRangeException(nameof(state), "Position must be non-zero and finite.");
            double sqrtMu = Math.Sqrt(mu);
            double sigma0 = Double3.Dot(state.Position, state.Velocity) / sqrtMu;
            double alpha = 2.0 / r0 - state.Velocity.LengthSquared / mu;
            if (alpha <= 0 && Double3.Cross(state.Position, state.Velocity).LengthSquared > 0)
            {
                // Open orbits go through their periapsis state. Propagating an inbound extreme hyperbola
                // directly from a far-out state cancels the σ0χ²c2 and (1 − αr0)χ³c3 terms (measured 5e-7
                // relative error for e = 1e6, r = 1e19 m); from periapsis every term is positive.
                return KeplerElements.FromState(state, mu, 0.0).StateAt(dt);
            }
            if (alpha > 0)
            {
                double period = OrbitMath.TwoPi / (sqrtMu * alpha * Math.Sqrt(alpha));
                if (Math.Abs(dt) > 0.5 * period) dt = Math.IEEERemainder(dt, period);
            }
            return PropagateCore(state.Position, state.Velocity, r0, sigma0, alpha, mu, dt);
        }

        /// <summary>
        /// Core propagator with r0 = |r0|, σ0 = r0·v0/√μ and α = 1/a supplied by the caller (the
        /// elements path passes exact values from q and e instead of recomputing them with cancellation).
        /// Δt is used as given (no period reduction).
        /// </summary>
        internal static StateVector PropagateCore(Double3 rv, Double3 vv, double r0, double sigma0, double alpha, double mu, double dt)
        {
            if (double.IsNaN(dt) || double.IsInfinity(dt)) throw new ArgumentOutOfRangeException(nameof(dt));
            if (dt == 0) return new StateVector(rv, vv);
            bool backward = dt < 0;
            if (backward)
            {
                // Two-body motion is time-reversible: run forward with the velocity reversed.
                vv = -vv;
                sigma0 = -sigma0;
                dt = -dt;
            }
            double sqrtMu = Math.Sqrt(mu);
            double target = sqrtMu * dt;
            double oneMinusAlphaR0 = 1.0 - alpha * r0;

            // Bracket [lo, hi] with F(lo) < 0 ≤ F(hi).
            double lo = 0, hi, x;
            if (alpha > 0)
            {
                hi = OrbitMath.TwoPi / Math.Sqrt(alpha); // a full revolution in χ
                x = sqrtMu * dt * alpha;                 // mean-motion guess χ ≈ √a·n·Δt
            }
            else
            {
                // Outbound motion has r ≥ r0, so χ ≤ √μΔt/r0: a good upper starting bound.
                hi = target / r0;
                x = hi;
                if (alpha < 0)
                {
                    double a = 1.0 / alpha;
                    double cap = MaxHyperbolicArgument / Math.Sqrt(-alpha);
                    // Vallado's logarithmic starter, sign(Δt) = +1.
                    double den = sigma0 * sqrtMu + Math.Sqrt(-mu * a) * oneMinusAlphaR0;
                    double arg = -2.0 * mu * alpha * dt / den;
                    if (den > 0 && arg > 1) x = Math.Min(Math.Sqrt(-a) * Math.Log(arg), cap);
                    if (hi > cap) hi = cap;
                }
                int guard = 0;
                while (Residual(hi, alpha, r0, sigma0, oneMinusAlphaR0, target, out _) < 0)
                {
                    lo = hi;
                    hi *= 2.0;
                    if (alpha < 0 && hi * hi * -alpha > MaxHyperbolicArgument * MaxHyperbolicArgument)
                        throw new ArgumentOutOfRangeException(nameof(dt), "Hyperbolic arc too long for double-precision cosh.");
                    if (++guard > 2100 || double.IsInfinity(hi)) throw new ArgumentOutOfRangeException(nameof(dt), "Time of flight out of range.");
                }
            }
            if (!(x > lo && x < hi)) x = 0.5 * (lo + hi);

            double dxOld = hi - lo, dx = dxOld;
            for (int i = 0; i < MaxIterations; i++)
            {
                double f = Residual(x, alpha, r0, sigma0, oneMinusAlphaR0, target, out double dfdx);
                if (f == 0) break;
                if (f < 0) lo = x; else hi = x;
                double next;
                // rtsafe: bisect when Newton leaves the bracket or is not shrinking fast enough.
                if (((x - hi) * dfdx - f) * ((x - lo) * dfdx - f) > 0 || Math.Abs(2.0 * f) > Math.Abs(dxOld * dfdx))
                {
                    dxOld = dx;
                    next = 0.5 * (lo + hi);
                }
                else
                {
                    dxOld = dx;
                    next = x - f / dfdx;
                }
                dx = next - x;
                if (next == x || Math.Abs(dx) <= 2e-16 * Math.Abs(next) || hi - lo <= 4e-16 * hi) { x = next; break; }
                x = next;
            }

            double psi = alpha * x * x;
            OrbitMath.Stumpff(psi, out double c2, out double c3);
            double x2c2 = x * x * c2;
            double oneMinusPsiC3 = 1.0 - psi * c3;
            double oneMinusPsiC2 = 1.0 - psi * c2;
            double tail = sigma0 * x * oneMinusPsiC3 + r0 * oneMinusPsiC2; // r − χ²c2
            double r = x2c2 + tail;
            double f0 = 1.0 - x2c2 / r0;
            double g = (sigma0 * x2c2 + r0 * x * oneMinusPsiC3) / sqrtMu;
            double fDot = sqrtMu / (r * r0) * x * (psi * c3 - 1.0);
            double gDot = tail / r;

            Double3 pos = f0 * rv + g * vv;
            Double3 vel = fDot * rv + gDot * vv;
            return new StateVector(pos, backward ? -vel : vel);
        }

        /// <summary>F(χ) = σ0χ²c2 + (1 − αr0)χ³c3 + r0χ − √μΔt and dF/dχ = r(χ).</summary>
        private static double Residual(double x, double alpha, double r0, double sigma0, double oneMinusAlphaR0, double target, out double dfdx)
        {
            double psi = alpha * x * x;
            OrbitMath.Stumpff(psi, out double c2, out double c3);
            double x2 = x * x;
            dfdx = x2 * c2 + sigma0 * x * (1.0 - psi * c3) + r0 * (1.0 - psi * c2);
            return sigma0 * x2 * c2 + oneMinusAlphaR0 * x2 * x * c3 + r0 * x - target;
        }
    }
}
