using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Orbits;

namespace ProceduralGalaxies.Core.MapData
{
    /// <summary>Result of <see cref="AngularPicker.Pick(Double3, double)"/>.</summary>
    public readonly struct PickResult
    {
        public PickResult(int index, double angleRad)
        {
            Index = index;
            AngleRad = angleRad;
        }

        /// <summary>Index into the list the picker was built from; −1 when nothing is within the threshold.</summary>
        public int Index { get; }

        /// <summary>Angle between the pick direction and the star.</summary>
        public double AngleRad { get; }

        public bool Found => Index >= 0;

        public static PickResult None => new PickResult(-1, double.PositiveInfinity);
    }

    /// <summary>
    /// CPU angular picking (research 04 §4.2): star directions binned on a cube map (6 × R² cells, default R = 64),
    /// grouped in 8 × 8-cell blocks with bounding cones so a pick tests a few hundred cones plus the stars of the
    /// nearby cells. Picks the brightest star within a pixel threshold of the ray, ties to the nearest.
    /// Build on a worker thread with the visible-star list; once built it is immutable and safe to pick from any thread.
    /// </summary>
    public sealed class AngularPicker
    {
        private const int BlockCells = 8;

        private readonly int _res;
        private readonly int _blocksPerSide;
        private readonly double[] _dirs;       // xyz per star, normalised
        private readonly float[] _mags;
        private readonly int[] _cellStart;     // CSR: stars of cell c are _order[_cellStart[c] .. _cellStart[c + 1])
        private readonly int[] _order;
        private readonly Cone[] _cellCones;
        private readonly Cone[] _blockCones;
        private readonly int[] _blockCount;    // stars per block, to skip empty blocks

        private AngularPicker(int resolution, double[] dirs, float[] mags)
        {
            _res = resolution;
            _blocksPerSide = resolution / BlockCells;
            _dirs = dirs;
            _mags = mags;
            int n = mags.Length;
            int cells = 6 * resolution * resolution;

            var cellOf = new int[n];
            _cellStart = new int[cells + 1];
            for (int i = 0; i < n; i++)
            {
                int c = CellIndex(dirs[3 * i], dirs[3 * i + 1], dirs[3 * i + 2]);
                cellOf[i] = c;
                _cellStart[c + 1]++;
            }
            for (int c = 0; c < cells; c++) _cellStart[c + 1] += _cellStart[c];
            _order = new int[n];
            var fill = new int[cells];
            for (int i = 0; i < n; i++)
            {
                int c = cellOf[i];
                _order[_cellStart[c] + fill[c]++] = i;
            }

            _cellCones = new Cone[cells];
            for (int f = 0; f < 6; f++)
            for (int v = 0; v < resolution; v++)
            for (int u = 0; u < resolution; u++)
                _cellCones[(f * resolution + v) * resolution + u] = ConeOf(f, u, v, u + 1, v + 1);

            int blocks = 6 * _blocksPerSide * _blocksPerSide;
            _blockCones = new Cone[blocks];
            _blockCount = new int[blocks];
            for (int f = 0; f < 6; f++)
            for (int bv = 0; bv < _blocksPerSide; bv++)
            for (int bu = 0; bu < _blocksPerSide; bu++)
            {
                int b = (f * _blocksPerSide + bv) * _blocksPerSide + bu;
                _blockCones[b] = ConeOf(f, bu * BlockCells, bv * BlockCells, (bu + 1) * BlockCells, (bv + 1) * BlockCells);
                int count = 0;
                for (int v = bv * BlockCells; v < (bv + 1) * BlockCells; v++)
                {
                    int row = (f * resolution + v) * resolution;
                    count += _cellStart[row + (bu + 1) * BlockCells] - _cellStart[row + bu * BlockCells];
                }
                _blockCount[b] = count;
            }
        }

        public int Count => _mags.Length;

        /// <summary>Cube-face resolution R (cells per face edge).</summary>
        public int Resolution => _res;

        /// <summary>Indexes directions (need not be normalised; zero vectors are never picked) with their apparent magnitudes.</summary>
        public static AngularPicker Build(IReadOnlyList<Double3> directions, IReadOnlyList<float> magnitudes, int resolution = 64)
        {
            if (directions == null) throw new ArgumentNullException(nameof(directions));
            if (magnitudes == null) throw new ArgumentNullException(nameof(magnitudes));
            if (directions.Count != magnitudes.Count) throw new ArgumentException("One magnitude per direction.", nameof(magnitudes));
            if (resolution < BlockCells || resolution > 1024 || resolution % BlockCells != 0) throw new ArgumentOutOfRangeException(nameof(resolution));
            int n = directions.Count;
            var dirs = new double[3 * n];
            var mags = new float[n];
            for (int i = 0; i < n; i++)
            {
                Double3 d = directions[i];
                double l = d.Length;
                if (l > 0 && !double.IsInfinity(l))
                {
                    dirs[3 * i] = d.X / l;
                    dirs[3 * i + 1] = d.Y / l;
                    dirs[3 * i + 2] = d.Z / l;
                    mags[i] = magnitudes[i];
                }
                else mags[i] = float.NaN; // never picked
            }
            return new AngularPicker(resolution, dirs, mags);
        }

        /// <summary>Indexes a visible-star list; pick results index into <see cref="VisibleStarList.Stars"/>.</summary>
        public static AngularPicker Build(IReadOnlyList<VisibleStar> stars, int resolution = 64)
        {
            if (stars == null) throw new ArgumentNullException(nameof(stars));
            var dirs = new Double3[stars.Count];
            var mags = new float[stars.Count];
            for (int i = 0; i < stars.Count; i++)
            {
                dirs[i] = stars[i].Direction;
                mags[i] = stars[i].ApparentMagnitude;
            }
            return Build(dirs, mags, resolution);
        }

        /// <summary>Angle one screen pixel spans, as FOV / screen height (research 04 §4.2).</summary>
        public static double RadiansPerPixel(double verticalFovRad, int screenHeightPx)
        {
            if (!(verticalFovRad > 0)) throw new ArgumentOutOfRangeException(nameof(verticalFovRad));
            if (screenHeightPx <= 0) throw new ArgumentOutOfRangeException(nameof(screenHeightPx));
            return verticalFovRad / screenHeightPx;
        }

        /// <summary>
        /// Picks with a pixel threshold: <paramref name="direction"/> is the click ray in the same frame as the star
        /// directions (rotate the camera ray into it first), <paramref name="verticalFovRad"/> the camera's FOV.
        /// </summary>
        public PickResult Pick(Double3 direction, double verticalFovRad, int screenHeightPx, double thresholdPx = 8) =>
            Pick(direction, thresholdPx * RadiansPerPixel(verticalFovRad, screenHeightPx));

        /// <summary>Brightest star within <paramref name="maxAngleRad"/> of the direction (ties: the nearer one).</summary>
        public PickResult Pick(Double3 direction, double maxAngleRad)
        {
            double l = direction.Length;
            if (!(l > 0) || double.IsInfinity(l) || !(maxAngleRad >= 0)) return PickResult.None;
            double dx = direction.X / l, dy = direction.Y / l, dz = direction.Z / l;
            double maxAngle = Math.Min(maxAngleRad, Math.PI);
            // Chord length is monotonic in angle and exact at small angles (no acos per star).
            double chordMax = 2 * Math.Sin(maxAngle / 2);
            double chord2Max = chordMax * chordMax;
            double cosA = Math.Cos(maxAngle), sinA = Math.Sin(maxAngle);

            int best = -1;
            float bestMag = float.PositiveInfinity;
            double bestChord2 = double.PositiveInfinity;
            int bps = _blocksPerSide;
            for (int b = 0; b < _blockCones.Length; b++)
            {
                if (_blockCount[b] == 0 || !_blockCones[b].Reaches(dx, dy, dz, maxAngle, cosA, sinA)) continue;
                int f = b / (bps * bps), rem = b % (bps * bps), bv = rem / bps, bu = rem % bps;
                for (int v = bv * BlockCells; v < (bv + 1) * BlockCells; v++)
                for (int u = bu * BlockCells; u < (bu + 1) * BlockCells; u++)
                {
                    int c = (f * _res + v) * _res + u;
                    int s0 = _cellStart[c], s1 = _cellStart[c + 1];
                    if (s0 == s1 || !_cellCones[c].Reaches(dx, dy, dz, maxAngle, cosA, sinA)) continue;
                    for (int k = s0; k < s1; k++)
                    {
                        int i = _order[k];
                        float m = _mags[i];
                        if (float.IsNaN(m)) continue;
                        double ex = _dirs[3 * i] - dx, ey = _dirs[3 * i + 1] - dy, ez = _dirs[3 * i + 2] - dz;
                        double c2 = ex * ex + ey * ey + ez * ez;
                        if (c2 > chord2Max) continue;
                        if (m < bestMag || (m == bestMag && (c2 < bestChord2 || (c2 == bestChord2 && i < best))))
                        {
                            best = i;
                            bestMag = m;
                            bestChord2 = c2;
                        }
                    }
                }
            }
            if (best < 0) return PickResult.None;
            return new PickResult(best, 2 * Math.Asin(Math.Min(1, Math.Sqrt(bestChord2) / 2)));
        }

        /// <summary>Unit direction of an indexed star.</summary>
        public Double3 DirectionOf(int index) => new Double3(_dirs[3 * index], _dirs[3 * index + 1], _dirs[3 * index + 2]);

        // Faces: 0 +X, 1 -X, 2 +Y, 3 -Y, 4 +Z, 5 -Z. (a, b) are the other two axes in order, divided by the major one.
        private int CellIndex(double x, double y, double z)
        {
            double ax = Math.Abs(x), ay = Math.Abs(y), az = Math.Abs(z);
            int f;
            double a, b, m;
            if (ax >= ay && ax >= az) { f = x >= 0 ? 0 : 1; m = ax; a = y; b = z; }
            else if (ay >= az) { f = y >= 0 ? 2 : 3; m = ay; a = x; b = z; }
            else { f = z >= 0 ? 4 : 5; m = az; a = x; b = y; }
            if (!(m > 0)) return 0;
            int u = Clamp((int)Math.Floor((a / m + 1) * 0.5 * _res));
            int v = Clamp((int)Math.Floor((b / m + 1) * 0.5 * _res));
            return (f * _res + v) * _res + u;
        }

        private int Clamp(int i) => i < 0 ? 0 : i >= _res ? _res - 1 : i;

        private Double3 FacePoint(int f, double u, double v)
        {
            double a = u / _res * 2 - 1, b = v / _res * 2 - 1;
            double s = (f & 1) == 0 ? 1 : -1;
            Double3 p = f < 2 ? new Double3(s, a, b) : f < 4 ? new Double3(a, s, b) : new Double3(a, b, s);
            return p.Normalized();
        }

        private Cone ConeOf(int f, int u0, int v0, int u1, int v1)
        {
            Double3 centre = FacePoint(f, (u0 + u1) * 0.5, (v0 + v1) * 0.5);
            double minDot = 1;
            // The farthest point of a gnomonic cell from its centre is one of its corners.
            foreach (var (u, v) in new[] { (u0, v0), (u1, v0), (u0, v1), (u1, v1) })
                minDot = Math.Min(minDot, Double3.Dot(centre, FacePoint(f, u, v)));
            double radius = Math.Acos(Math.Max(-1, Math.Min(1, minDot))) * (1 + 1e-9) + 1e-12;
            return new Cone(centre.X, centre.Y, centre.Z, radius);
        }

        private readonly struct Cone
        {
            private readonly double _x, _y, _z, _radius, _cosR, _sinR;

            public Cone(double x, double y, double z, double radius)
            {
                _x = x;
                _y = y;
                _z = z;
                _radius = radius;
                _cosR = Math.Cos(radius);
                _sinR = Math.Sin(radius);
            }

            /// <summary>True if a cone of half-angle <paramref name="angle"/> around d can touch this cone (cos/sin of the angle precomputed).</summary>
            public bool Reaches(double dx, double dy, double dz, double angle, double cosA, double sinA)
            {
                if (angle + _radius >= Math.PI) return true;
                // cos(angle + radius) without a Cos call per test.
                return _x * dx + _y * dy + _z * dz >= cosA * _cosR - sinA * _sinR - 1e-12;
            }
        }
    }
}
