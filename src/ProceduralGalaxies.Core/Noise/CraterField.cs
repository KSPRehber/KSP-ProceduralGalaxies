using System;
using ProceduralGalaxies.Core.Determinism;

namespace ProceduralGalaxies.Core.Noise
{
    /// <summary>
    /// One scale of impact craters on the unit sphere. Space is cut into cubic cells of size 1/frequency; each cell
    /// holds at most one crater, with a hashed centre, radius and presence. A crater (rim included) reaches at most
    /// half a cell from its centre, so only the 2 × 2 × 2 cells nearest the point can touch it.
    /// <para>Overlapping craters do not stack: the result is the deepest bowl plus the highest rim. That keeps the
    /// height inside [−<see cref="FloorDepth"/>, <see cref="RimHeight"/>] × depth, which the terrain needs as a hard
    /// bound. Pure, allocation-free and thread-safe.</para>
    /// </summary>
    public sealed class CraterField
    {
        /// <summary>Rim width beyond the bowl edge, in crater radii. The crater ends at radius × (1 + RimWidth).</summary>
        public const double RimWidth = 0.35;
        /// <summary>Flat floor depth, as a fraction of the crater depth.</summary>
        public const double FloorDepth = 0.75;
        /// <summary>Highest rim point, as a fraction of the crater depth.</summary>
        public const double RimHeight = 0.32;

        private const double RimSteepness = 2.6;
        private const double Smooth = 0.25;

        private readonly ulong _seed;
        private readonly double _frequency;
        private readonly uint _presenceQ24;
        private readonly double _minRadius;
        private readonly double _radiusSpan;
        private readonly double _depthRatio;

        /// <param name="seed">Hash seed for this scale.</param>
        /// <param name="frequency">Cells per unit length; the unit sphere is 2 × frequency cells across.</param>
        /// <param name="presence">Probability that a cell holds a crater, 0–1.</param>
        /// <param name="minRadiusCells">Smallest crater radius, in cells.</param>
        /// <param name="maxRadiusCells">Largest crater radius, in cells. At most 0.5 / (1 + RimWidth).</param>
        /// <param name="depthRatio">Crater depth / diameter.</param>
        public CraterField(ulong seed, double frequency, double presence, double minRadiusCells, double maxRadiusCells, double depthRatio)
        {
            if (frequency <= 0) throw new ArgumentOutOfRangeException(nameof(frequency));
            if (maxRadiusCells * (1 + RimWidth) > 0.5 || minRadiusCells <= 0 || minRadiusCells > maxRadiusCells)
                throw new ArgumentOutOfRangeException(nameof(maxRadiusCells), "Craters must reach at most half a cell from their centre.");
            _seed = seed;
            _frequency = frequency;
            _presenceQ24 = (uint)(DetMath.Clamp(presence, 0, 1) * (1 << 24));
            _minRadius = minRadiusCells;
            _radiusSpan = maxRadiusCells - minRadiusCells;
            _depthRatio = depthRatio;
        }

        /// <summary>Depth of the largest possible crater, in unit-sphere lengths (multiply by the body radius for metres).</summary>
        public double MaxDepth => _depthRatio * 2 * (_minRadius + _radiusSpan) / _frequency;

        /// <summary>
        /// Crater height at unit direction (x, y, z), in unit-sphere lengths, within
        /// [−FloorDepth × MaxDepth, RimHeight × MaxDepth]. <paramref name="bowl"/> is how far inside the deepest crater
        /// the point is: 1 at the centre, 0 at the bowl edge or outside.
        /// </summary>
        public double Evaluate(double x, double y, double z, out double bowl)
        {
            double px = x * _frequency, py = y * _frequency, pz = z * _frequency;
            double fx = Math.Floor(px), fy = Math.Floor(py), fz = Math.Floor(pz);
            long cx = (long)fx, cy = (long)fy, cz = (long)fz;
            // The other cell on each axis is the one on the near side of the point.
            long sx = px - fx < 0.5 ? -1 : 1, sy = py - fy < 0.5 ? -1 : 1, sz = pz - fz < 0.5 ? -1 : 1;
            double deepest = 0, highest = 0;
            bowl = 0;
            for (long i = 0; i != 2 * sx; i += sx)
                for (long j = 0; j != 2 * sy; j += sy)
                    for (long k = 0; k != 2 * sz; k += sz)
                    {
                        ulong h = CellHash(cx + i, cy + j, cz + k);
                        if ((uint)(h >> 40) >= _presenceQ24) continue;
                        double ox = (h & 0xFFFF) * (1.0 / 65536), oy = ((h >> 16) & 0xFFFF) * (1.0 / 65536);
                        ulong h2 = SplitMix64.Mix(h);
                        double oz = (h2 & 0xFFFF) * (1.0 / 65536);
                        double ur = ((h2 >> 16) & 0xFFFF) * (1.0 / 65536);
                        double r = _minRadius + _radiusSpan * ur * ur * ur; // small craters far more common
                        double dx = fx + i + ox - px, dy = fy + j + oy - py, dz = fz + k + oz - pz;
                        double d2 = dx * dx + dy * dy + dz * dz;
                        double reach = r * (1 + RimWidth);
                        if (d2 >= reach * reach) continue;
                        double t = Math.Sqrt(d2) / r;
                        double depth = _depthRatio * 2 * r / _frequency;
                        double shape = Profile(t);
                        double hgt = shape * depth;
                        if (hgt < deepest) deepest = hgt;
                        if (hgt > highest) highest = hgt;
                        if (t < 1 && 1 - t > bowl) bowl = 1 - t;
                    }
            return deepest + highest;
        }

        /// <summary>Crater cross-section at t = distance / radius: a bowl with a flat floor and a raised rim, 0 beyond the rim.</summary>
        internal static double Profile(double t)
        {
            double cavity = t * t - 1;
            double rimX = t - 1 - RimWidth;
            if (rimX > 0) rimX = 0;
            double rim = RimSteepness * rimX * rimX;
            double shape = SmoothMax(cavity, -FloorDepth, Smooth);
            shape = SmoothMin(shape, rim, Smooth);
            if (shape > RimHeight) shape = RimHeight;
            if (shape < -FloorDepth) shape = -FloorDepth;
            return shape;
        }

        private static double SmoothMin(double a, double b, double k)
        {
            double h = (b - a + k) / (2 * k);
            if (h < 0) h = 0;
            else if (h > 1) h = 1;
            return a * h + b * (1 - h) - k * h * (1 - h);
        }

        private static double SmoothMax(double a, double b, double k) => -SmoothMin(-a, -b, k);

        private ulong CellHash(long x, long y, long z) =>
            SplitMix64.Mix(_seed ^ unchecked((ulong)x * 0x9E3779B97F4A7C15UL ^ (ulong)y * 0xC2B2AE3D27D4EB4FUL ^ (ulong)z * 0x165667B19E3779F9UL));
    }
}
