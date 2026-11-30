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
    /// bound. Pure, allocation-free and thread-safe; only + − × ÷, floor and sqrt.</para>
    /// </summary>
    public sealed class CraterField
    {
        /// <summary>Rim width beyond the bowl edge, in crater radii. The crater ends at radius × (1 + RimWidth).</summary>
        public const double RimWidth = 0.35;
        /// <summary>Flat floor depth, as a fraction of the crater depth.</summary>
        public const double FloorDepth = 0.75;
        /// <summary>Highest rim point, as a fraction of the crater depth (the profile peaks at 0.122 near t = 1.11).</summary>
        public const double RimHeight = 0.13;

        private const double RimSteepness = 2.6;
        /// <summary>Corner rounding of the floor and rim, in crater depths; softer rims let a ~70 m mesh follow them.</summary>
        private const double Smooth = 0.4;

        private readonly ulong _seed;
        private readonly double _frequency;
        private readonly double _frequency2;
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
            _frequency2 = frequency * frequency;
            _presenceQ24 = (uint)(DetMath.Clamp(presence, 0, 1) * (1 << 24));
            _minRadius = minRadiusCells;
            _radiusSpan = maxRadiusCells - minRadiusCells;
            _depthRatio = depthRatio;
        }

        /// <summary>Depth of the largest possible crater, in unit-sphere lengths (multiply by the body radius for metres).</summary>
        public double MaxDepth => _depthRatio * 2 * (_minRadius + _radiusSpan) / _frequency;

        /// <summary>
        /// Crater height at unit direction (x, y, z), in unit-sphere lengths, within
        /// [−FloorDepth × MaxDepth, RimHeight × MaxDepth]. <paramref name="bowl"/> is the largest 1 − distance/radius
        /// over the craters whose bowl holds the point: 1 at a centre, 0 at a bowl edge or outside every bowl.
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
                        // Cell() written out: Mono does not inline it, and this runs 8 times per scale per point.
                        long ax = cx + i, ay = cy + j, az = cz + k;
                        // Craters sit on the sphere, so a cell the sphere does not pass through has none: skip it unhashed.
                        double nx = ax > 0 ? ax : (ax + 1 < 0 ? ax + 1 : 0), ny = ay > 0 ? ay : (ay + 1 < 0 ? ay + 1 : 0);
                        double nz = az > 0 ? az : (az + 1 < 0 ? az + 1 : 0);
                        if (nx * nx + ny * ny + nz * nz > _frequency2) continue;
                        double mx = ax < 0 ? ax : ax + 1, my = ay < 0 ? ay : ay + 1, mz = az < 0 ? az : az + 1;
                        if (mx * mx + my * my + mz * mz < _frequency2) continue;
                        ulong h = CellHash(ax, ay, az);
                        if ((uint)(h >> 40) >= _presenceQ24) continue;
                        ulong h2 = SplitMix64.Mix(h);
                        double qx = ax + (h & 0xFFFF) * (1.0 / 65536);
                        double qy = ay + ((h >> 16) & 0xFFFF) * (1.0 / 65536);
                        double qz = az + (h2 & 0xFFFF) * (1.0 / 65536);
                        double len = Math.Sqrt(qx * qx + qy * qy + qz * qz);
                        if (!(len > 0)) continue;
                        double toSurface = _frequency / len;
                        qx *= toSurface;
                        qy *= toSurface;
                        qz *= toSurface;
                        if (!(qx >= ax && qx < ax + 1 && qy >= ay && qy < ay + 1 && qz >= az && qz < az + 1)) continue;
                        double ur = ((h2 >> 16) & 0xFFFF) * (1.0 / 65536);
                        double r = _minRadius + _radiusSpan * ur * ur * ur;
                        double dx = qx - px, dy = qy - py, dz = qz - pz;
                        double d2 = dx * dx + dy * dy + dz * dz;
                        double reach = r * (1 + RimWidth);
                        if (d2 >= reach * reach) continue;
                        double t = Math.Sqrt(d2) / r;
                        double hgt = Profile(t) * (_depthRatio * 2 * r / _frequency);
                        if (hgt < deepest) deepest = hgt;
                        if (hgt > highest) highest = hgt;
                        if (t < 1 && 1 - t > bowl) bowl = 1 - t;
                    }
            return deepest + highest;
        }

        /// <summary>
        /// The same result as <see cref="Evaluate"/>, searching 5 × 5 × 5 cells through the reference <see cref="Cell"/>:
        /// a test check of both the 2 × 2 × 2 shortcut and the written-out copy in <see cref="Evaluate"/>.
        /// </summary>
        internal double EvaluateWide(double x, double y, double z, out double bowl)
        {
            double px = x * _frequency, py = y * _frequency, pz = z * _frequency;
            long cx = (long)Math.Floor(px), cy = (long)Math.Floor(py), cz = (long)Math.Floor(pz);
            double deepest = 0, highest = 0;
            bowl = 0;
            for (long i = -2; i <= 2; i++)
                for (long j = -2; j <= 2; j++)
                    for (long k = -2; k <= 2; k++)
                        Cell(cx + i, cy + j, cz + k, px, py, pz, ref deepest, ref highest, ref bowl);
            return deepest + highest;
        }

        /// <summary>
        /// Adds the crater of one cell, if it has one. The hashed point is projected onto the sphere (radius = frequency,
        /// in cells), so every crater is centred on the surface and shows its full bowl. A crater whose projected centre
        /// leaves its cell is skipped, which keeps the 2 × 2 × 2 search exact.
        /// </summary>
        private void Cell(long cx, long cy, long cz, double px, double py, double pz, ref double deepest, ref double highest, ref double bowl)
        {
            ulong h = CellHash(cx, cy, cz);
            if ((uint)(h >> 40) >= _presenceQ24) return;
            ulong h2 = SplitMix64.Mix(h);
            double qx = cx + (h & 0xFFFF) * (1.0 / 65536);
            double qy = cy + ((h >> 16) & 0xFFFF) * (1.0 / 65536);
            double qz = cz + (h2 & 0xFFFF) * (1.0 / 65536);
            double len = Math.Sqrt(qx * qx + qy * qy + qz * qz);
            if (!(len > 0)) return;
            double toSurface = _frequency / len;
            qx *= toSurface;
            qy *= toSurface;
            qz *= toSurface;
            if (!(qx >= cx && qx < cx + 1 && qy >= cy && qy < cy + 1 && qz >= cz && qz < cz + 1)) return;

            double ur = ((h2 >> 16) & 0xFFFF) * (1.0 / 65536);
            double r = _minRadius + _radiusSpan * ur * ur * ur; // small craters far more common
            double dx = qx - px, dy = qy - py, dz = qz - pz;
            double d2 = dx * dx + dy * dy + dz * dz;
            double reach = r * (1 + RimWidth);
            if (d2 >= reach * reach) return;
            double t = Math.Sqrt(d2) / r;
            double hgt = Profile(t) * (_depthRatio * 2 * r / _frequency);
            if (hgt < deepest) deepest = hgt;
            if (hgt > highest) highest = hgt;
            if (t < 1 && 1 - t > bowl) bowl = 1 - t;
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
