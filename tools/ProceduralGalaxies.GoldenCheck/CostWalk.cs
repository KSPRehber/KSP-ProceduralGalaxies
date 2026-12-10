using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using ProceduralGalaxies.Core.Surface;

namespace ProceduralGalaxies.GoldenCheck
{
    /// <summary>A bounding cap the cost walk crosses: unit centre, angular reach (radians) and what placed it.</summary>
    public readonly struct CostCap
    {
        public CostCap(double x, double y, double z, double reach, string label)
        {
            X = x;
            Y = y;
            Z = z;
            Reach = reach;
            Label = label;
        }

        public readonly double X, Y, Z, Reach;
        public readonly string Label;
    }

    /// <summary>What one cost walk found.</summary>
    public sealed class CostWalkResult
    {
        public int Caps, Pairs, Points;
        /// <summary>Mean µs per point over the walk (each segment the least of its repeats).</summary>
        public double MeanUs;
        /// <summary>
        /// The costliest segment of <see cref="CostWalk.SegmentPoints"/> neighbouring points, µs per point: the walk's worst
        /// point as a PQS quad meets it (a row of neighbouring vertices, each evaluated once), the number the 6 µs bar is for.
        /// </summary>
        public double WorstSegmentUs;
        /// <summary>Where the costliest segment is (its middle): stock latitude and longitude, degrees, and the path it lies on.</summary>
        public double WorstLatDeg, WorstLonDeg;
        public string WorstPath = "";
        /// <summary>
        /// The costliest single point, re-timed alone (<c>PointRepeats</c> calls in a row) inside the costliest segments, µs:
        /// a repeated point runs warmer than a walk, so this is usually below <see cref="WorstSegmentUs"/>; reported for reference.
        /// </summary>
        public double WorstPointUs;
        /// <summary>
        /// The same walk with <c>Sample(x, y, z, out GroundMaterial)</c>, the ground map's call (on workers): mean and worst
        /// segment, µs per point. The texture plan's 5.3-5.7 µs at the mesa spot (<c>--bench-groundmap</c>, Mono), where the
        /// plan's 6 µs bar comes from, was this call (the same bench reads 2.3-3.0 µs at version 4 now); PQS on the main
        /// thread makes the plain call.
        /// </summary>
        public double MeanMaterialUs, WorstMaterialUs;
    }

    /// <summary>
    /// The cost walk (surface features plan, W2; research 30 §8.2 and §8.7): <see cref="TerrainField.Sample"/> timed along paths
    /// through every cap a body's placed features occupy and between every pair of caps that overlap, to find the costliest
    /// point (the plan's budget: no new worst point above 6 µs under Mono).
    /// <para>Caps, until the feature pipeline exposes its terms' bounding caps (wave 0, W6), come from the field's public
    /// probes and landform list: each B6 landform's centre and extent (<see cref="TerrainField.PlacedLandforms"/>); for B3,
    /// from <see cref="TerrainField.FeatureProbes"/> in its documented order (two per volcano, two per basin, one per trough,
    /// then the landforms'): a basin's reach is 1.15 × the angle from its centre to its rim probe, a volcano's at most the
    /// largest cone the generator places (from its caldera-rim probe, capped at 0.3 rad), a trough's 0.3 rad around its
    /// centre.</para>
    /// <para>Paths: four great-circle chords through each cap's centre (0°, 45°, 90°, 135°), each 1.1 reach either side, and
    /// for every overlapping pair the chord from one centre to the other, 10 % past each end (the deepest overlaps first,
    /// at most <see cref="MaxPairs"/>). Each path has <see cref="PathPoints"/> points in segments of
    /// <see cref="SegmentPoints"/>; each segment's time is the least of its repeats; the worst segments are then re-timed
    /// point by point.</para>
    /// </summary>
    public sealed class CostWalk
    {
        public const int PathPoints = 64;
        public const int SegmentPoints = 16;
        public const int MaxPairs = 256;
        /// <summary>Segments re-timed point by point.</summary>
        private const int WorstSegments = 4;
        /// <summary>Repeats of one point inside one timing (a single call is too short for the clock).</summary>
        private const int PointRepeats = 32;
        private const double VolcanoMaxReach = 0.3, TroughReach = 0.3, BasinReachFactor = 1.15, VolcanoCalderaShare = 0.1;

        private readonly TerrainField _field;
        private readonly double[] _points;
        private readonly string[] _segmentPath;
        private double _sink;

        public CostWalk(TerrainField field)
        {
            _field = field ?? throw new ArgumentNullException(nameof(field));
            Caps = CapsOf(field);
            // A path: start point p, unit tangent t at p, and the angles along t where it starts and ends.
            var paths = new List<(double Px, double Py, double Pz, double Tx, double Ty, double Tz, double A0, double A1, string Label)>();
            foreach (CostCap c in Caps)
            {
                Tangents(c.X, c.Y, c.Z, out double ux, out double uy, out double uz, out double vx, out double vy, out double vz);
                for (int k = 0; k < 4; k++)
                {
                    double a = k * Math.PI / 4, tx = Math.Cos(a) * ux + Math.Sin(a) * vx, ty = Math.Cos(a) * uy + Math.Sin(a) * vy,
                           tz = Math.Cos(a) * uz + Math.Sin(a) * vz, h = Math.Min(1.1 * c.Reach, Math.PI / 2);
                    paths.Add((c.X, c.Y, c.Z, tx, ty, tz, -h, h, c.Label));
                }
            }
            var pairs = new List<(int A, int B, double Depth)>();
            for (int a = 0; a < Caps.Count; a++)
                for (int b = a + 1; b < Caps.Count; b++)
                {
                    double angle = Angle(Caps[a], Caps[b]);
                    double depth = Caps[a].Reach + Caps[b].Reach - angle;
                    if (depth > 0 && angle > 1e-9 && angle < Math.PI - 1e-6) pairs.Add((a, b, depth));
                }
            Pairs = pairs.Count;
            foreach (var (a, b, _) in pairs.OrderByDescending(p => p.Depth).ThenBy(p => p.A).ThenBy(p => p.B).Take(MaxPairs))
            {
                CostCap p = Caps[a], q = Caps[b];
                double angle = Angle(p, q);
                // Unit tangent at p towards q.
                double d = p.X * q.X + p.Y * q.Y + p.Z * q.Z;
                double tx = q.X - d * p.X, ty = q.Y - d * p.Y, tz = q.Z - d * p.Z, n = Math.Sqrt(tx * tx + ty * ty + tz * tz);
                if (n < 1e-12) continue;
                tx /= n;
                ty /= n;
                tz /= n;
                paths.Add((p.X, p.Y, p.Z, tx, ty, tz, -0.1 * angle, 1.1 * angle, p.Label + " x " + q.Label));
            }
            _points = new double[paths.Count * PathPoints * 3];
            _segmentPath = new string[paths.Count * (PathPoints / SegmentPoints)];
            for (int i = 0; i < paths.Count; i++)
            {
                var w = paths[i];
                for (int k = 0; k < PathPoints; k++)
                {
                    double a = w.A0 + (w.A1 - w.A0) * k / (PathPoints - 1), c = Math.Cos(a), s = Math.Sin(a);
                    double x = c * w.Px + s * w.Tx, y = c * w.Py + s * w.Ty, z = c * w.Pz + s * w.Tz, n = Math.Sqrt(x * x + y * y + z * z);
                    int o = 3 * (i * PathPoints + k);
                    _points[o] = x / n;
                    _points[o + 1] = y / n;
                    _points[o + 2] = z / n;
                }
                for (int s = 0; s < PathPoints / SegmentPoints; s++) _segmentPath[i * (PathPoints / SegmentPoints) + s] = w.Label;
            }
        }

        public IReadOnlyList<CostCap> Caps { get; }
        /// <summary>Overlapping pairs found (paths walk at most <see cref="MaxPairs"/> of them).</summary>
        public int Pairs { get; }
        public int Points => _points.Length / 3;
        public double Sink => _sink;

        /// <summary>Times every segment (least of <paramref name="reps"/>), then the worst segments point by point.</summary>
        public CostWalkResult Run(int reps)
        {
            reps = Math.Max(1, reps);
            int segments = _segmentPath.Length;
            var r = new CostWalkResult { Caps = Caps.Count, Pairs = Pairs, Points = Points };
            if (segments == 0) return r;
            var seg = new double[segments];
            double sink = 0, total = 0, totalMaterial = 0;
            var sw = new Stopwatch();
            for (int s = 0; s < segments; s++)
            {
                double best = double.MaxValue, bestMaterial = double.MaxValue;
                for (int rep = 0; rep < reps; rep++)
                {
                    int o = 3 * s * SegmentPoints;
                    sw.Restart();
                    for (int k = 0; k < SegmentPoints; k++, o += 3) sink += _field.Sample(_points[o], _points[o + 1], _points[o + 2]).R;
                    double us = sw.Elapsed.TotalMilliseconds * 1000 / SegmentPoints;
                    if (us < best) best = us;
                    o = 3 * s * SegmentPoints;
                    sw.Restart();
                    for (int k = 0; k < SegmentPoints; k++, o += 3)
                    {
                        SurfaceSample p = _field.Sample(_points[o], _points[o + 1], _points[o + 2], out GroundMaterial m);
                        sink += p.R + m.Rock;
                    }
                    us = sw.Elapsed.TotalMilliseconds * 1000 / SegmentPoints;
                    if (us < bestMaterial) bestMaterial = us;
                }
                seg[s] = best;
                total += best;
                totalMaterial += bestMaterial;
                if (bestMaterial > r.WorstMaterialUs) r.WorstMaterialUs = bestMaterial;
            }
            r.MeanUs = total / segments;
            r.MeanMaterialUs = totalMaterial / segments;
            int[] worst = Enumerable.Range(0, segments).OrderByDescending(s => seg[s]).ThenBy(s => s).Take(WorstSegments).ToArray();
            r.WorstSegmentUs = seg[worst[0]];
            {
                int o = 3 * (worst[0] * SegmentPoints + SegmentPoints / 2);
                r.WorstLatDeg = Math.Asin(Math.Max(-1, Math.Min(1, _points[o + 1]))) * 180 / Math.PI;
                r.WorstLonDeg = Math.Atan2(_points[o + 2], _points[o]) * 180 / Math.PI;
                r.WorstPath = _segmentPath[worst[0]];
            }
            r.WorstPointUs = 0;
            foreach (int s in worst)
                for (int k = 0; k < SegmentPoints; k++)
                {
                    int o = 3 * (s * SegmentPoints + k);
                    double x = _points[o], y = _points[o + 1], z = _points[o + 2], best = double.MaxValue;
                    for (int rep = 0; rep < reps; rep++)
                    {
                        sw.Restart();
                        for (int q = 0; q < PointRepeats; q++) sink += _field.Sample(x, y, z).R;
                        double us = sw.Elapsed.TotalMilliseconds * 1000 / PointRepeats;
                        if (us < best) best = us;
                    }
                    if (best > r.WorstPointUs) r.WorstPointUs = best;
                }
            _sink += sink;
            return r;
        }

        /// <summary>The caps of a field's placed features (B3 and B6), as the class remarks describe.</summary>
        public static IReadOnlyList<CostCap> CapsOf(TerrainField field)
        {
            if (field == null) throw new ArgumentNullException(nameof(field));
            SurfaceSpec s = field.Spec;
            double radius = Math.Max(1, s.RadiusM);
            var probes = field.FeatureProbes().ToList();
            IReadOnlyList<LandformInfo> landforms = field.PlacedLandforms;
            int landformProbes = 0;
            foreach (LandformInfo l in landforms) landformProbes += ProbesOf(l.Kind);
            int volcanoes = s.Features.VolcanoCount, basins = s.Features.BasinCount;
            int troughs = probes.Count - 2 * volcanoes - 2 * basins - landformProbes;
            if (troughs < 0) throw new InvalidOperationException("Feature probes do not follow the documented order (" + probes.Count + " probes).");
            var caps = new List<CostCap>();
            for (int i = 0; i < volcanoes; i++)
            {
                var c = probes[2 * i];
                var rim = probes[2 * i + 1];
                double calderaRim = Angle(c.X, c.Y, c.Z, rim.X, rim.Y, rim.Z) / 0.95;
                caps.Add(new CostCap(c.X, c.Y, c.Z, Math.Min(VolcanoMaxReach, calderaRim / VolcanoCalderaShare), "volcano"));
            }
            for (int i = 0; i < basins; i++)
            {
                var c = probes[2 * volcanoes + 2 * i];
                var rim = probes[2 * volcanoes + 2 * i + 1];
                caps.Add(new CostCap(c.X, c.Y, c.Z, BasinReachFactor * Angle(c.X, c.Y, c.Z, rim.X, rim.Y, rim.Z), "basin"));
            }
            for (int i = 0; i < troughs; i++)
            {
                var c = probes[2 * volcanoes + 2 * basins + i];
                caps.Add(new CostCap(c.X, c.Y, c.Z, TroughReach, "trough"));
            }
            foreach (LandformInfo l in landforms)
                caps.Add(new CostCap(l.X, l.Y, l.Z, Math.Min(Math.PI / 2, Math.Max(l.RadiusM, l.ScaleM) / radius), Name(l.Kind)));
            return caps.AsReadOnly();
        }

        /// <summary>Probes a landform adds to <see cref="TerrainField.FeatureProbes"/> (TerrainLandforms: rifts and rayed craters two).</summary>
        public static int ProbesOf(LandformKinds kind) => kind == LandformKinds.RiftValleys || kind == LandformKinds.RayedCraters ? 2 : 1;

        private static string Name(LandformKinds k)
        {
            switch (k)
            {
                case LandformKinds.DuneSeas: return "dunes";
                case LandformKinds.Mesas: return "mesas";
                case LandformKinds.RiftValleys: return "rift";
                case LandformKinds.RayedCraters: return "rayed crater";
                case LandformKinds.FrostVents: return "vents";
                case LandformKinds.LavaLakes: return "lava lake";
                default: return k.ToString();
            }
        }

        private static double Angle(CostCap a, CostCap b) => Angle(a.X, a.Y, a.Z, b.X, b.Y, b.Z);

        private static double Angle(double ax, double ay, double az, double bx, double by, double bz)
        {
            double cx = ay * bz - az * by, cy = az * bx - ax * bz, cz = ax * by - ay * bx;
            return Math.Atan2(Math.Sqrt(cx * cx + cy * cy + cz * cz), ax * bx + ay * by + az * bz);
        }

        private static void Tangents(double x, double y, double z, out double ux, out double uy, out double uz, out double vx, out double vy, out double vz)
        {
            // Any axis not parallel to the centre, then two orthonormal tangents.
            double ax = Math.Abs(x) < 0.9 ? 1 : 0, ay = Math.Abs(x) < 0.9 ? 0 : 1, az = 0;
            ux = ay * z - az * y;
            uy = az * x - ax * z;
            uz = ax * y - ay * x;
            double n = Math.Sqrt(ux * ux + uy * uy + uz * uz);
            ux /= n;
            uy /= n;
            uz /= n;
            vx = y * uz - z * uy;
            vy = z * ux - x * uz;
            vz = x * uy - y * ux;
        }
    }
}
