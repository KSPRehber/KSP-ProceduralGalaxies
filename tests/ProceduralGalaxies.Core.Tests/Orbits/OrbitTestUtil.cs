using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Orbits;

namespace ProceduralGalaxies.Core.Tests.Orbits
{
    internal sealed class FixedRandom
    {
        private SplitMix64 _rng;
        public FixedRandom(ulong seed) => _rng = new SplitMix64(seed);
        public double Next() => (_rng.Next() >> 11) * (1.0 / (1UL << 53));
        public double Range(double lo, double hi) => lo + (hi - lo) * Next();
        public double LogRange(double lo, double hi) => Math.Exp(Range(Math.Log(lo), Math.Log(hi)));
    }

    internal static class OrbitTestUtil
    {
        public const double KerbinRadius = 600_000;
        public const double KerbinMu = 3.5316e12;
        public const double KerbolMu = 1.1723328e18;
        public const double KerbinSma = 13_599_840_256;
        public const double SunMu = 1.32712440018e20;

        public static double Cbrt(double x) => Math.Pow(x, 1.0 / 3.0);

        /// <summary>A few periapsis time scales: a fair comparison interval for every e.</summary>
        public static double Interval(KeplerElements el) =>
            el.IsElliptic && el.Eccentricity < 0.99 ? 0.37 * el.Period
                : 30 * Math.Sqrt(Math.Pow(el.PeriapsisRadius, 3) / el.GravitationalParameter);

        public static double AngleDiff(double a, double b) => Math.Abs(Math.IEEERemainder(a - b, 2 * Math.PI));

        public static double RelPos(StateVector a, StateVector b) => (a.Position - b.Position).Length / a.Position.Length;
        public static double RelVel(StateVector a, StateVector b) => (a.Velocity - b.Velocity).Length / a.Velocity.Length;

        public enum Kind { Elliptic, NearCircular, Circular, Equatorial, NearParabolic, Parabolic, Hyperbolic15, Hyperbolic1e6 }

        public static IEnumerable<(Kind kind, KeplerElements el)> Cases(int perKind)
        {
            var rnd = new FixedRandom(0x0B17A15UL);
            foreach (Kind kind in Enum.GetValues(typeof(Kind)))
            {
                for (int n = 0; n < perKind; n++)
                {
                    double mu = rnd.LogRange(1e9, 2e20);
                    double q = rnd.LogRange(1e5, 1e11);
                    double inc = rnd.Range(0.01, Math.PI - 0.01);
                    double raan = rnd.Range(0, 2 * Math.PI);
                    double argPe = rnd.Range(0, 2 * Math.PI);
                    double m = rnd.Range(-Math.PI, Math.PI);
                    double epoch = rnd.Range(-1e7, 1e7);
                    // Keep the periapsis time scale √(q³/μ) ≥ 100 s, like real orbits: otherwise the
                    // representation error of UT itself (ulp(1e7 s) ≈ 2e-9 s) dominates the comparison.
                    q = Math.Max(q, Cbrt(mu * 1e4));
                    double tq = Math.Sqrt(q * q * q / mu);
                    double e;
                    switch (kind)
                    {
                        case Kind.Elliptic: e = rnd.Range(0.01, 0.97); break;
                        case Kind.NearCircular: e = rnd.LogRange(1e-9, 1e-4); break;
                        case Kind.Circular: e = 0; argPe = 0; break;
                        case Kind.Equatorial:
                            e = rnd.Range(0.01, 0.9);
                            inc = n % 2 == 0 ? 0 : Math.PI;
                            raan = 0;
                            break;
                        case Kind.NearParabolic:
                            e = 1 + (n % 2 == 0 ? -1 : 1) * rnd.LogRange(1e-9, 1e-3);
                            // Within ±50 periapsis time scales: far out on a near-parabola r×v is
                            // ill-conditioned for any algorithm.
                            m = rnd.Range(-50, 50) * tq * Math.Sqrt(mu * Math.Pow(Math.Abs(1 - e) / q, 3));
                            break;
                        case Kind.Parabolic: e = 1; m = rnd.Range(-30, 30); break;
                        case Kind.Hyperbolic15: e = 1.5; m = rnd.Range(-40, 40); break;
                        default:
                            e = 1e6;
                            mu = rnd.LogRange(1e18, 2e20);
                            q = rnd.LogRange(1e11, 1e15);
                            m = rnd.Range(-1e7, 1e7);
                            break;
                    }
                    yield return (kind, new KeplerElements(q, e, inc, raan, argPe, m, epoch, mu));
                }
            }
        }
    }
}
