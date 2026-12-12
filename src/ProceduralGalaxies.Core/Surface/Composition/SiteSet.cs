using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Determinism;

namespace ProceduralGalaxies.Core.Surface.Composition
{
    /// <summary>
    /// A set of seeds on the unit sphere (province, surface-age unit or plate centres; research 30 §4.1 SF-04, SF-05, SF-09)
    /// with a blend band, and its candidate cube map (research 30 §8.2): a per-body cube map of 6 × N² texels, each listing
    /// the seeds whose regions can come within the band of the nearest seed anywhere in the texel. A lookup reads the one
    /// texel the direction falls in and computes exact distances to its few candidates, so it returns, bit for bit, what a
    /// search over every seed returns (<see cref="FindAll"/>); the map only narrows the search.
    /// <para>Distance is the chord on the unit sphere plus a per-seed additive offset (a weighted Voronoi: a larger offset
    /// shrinks the seed's region). Both are 1-Lipschitz in the direction, which is what makes the map exact.</para>
    /// <para>The exactness rule: seed j is listed on texel T when dⱼ(c) − min_k d_k(c) &lt; band + 2ρ + ε at T's centre c, ρ
    /// being the largest chord from c to T's corners (the farthest point of a gnomonic texel from its centre is a corner:
    /// spherical caps project to convex ellipses). For any direction p in T, dⱼ(p) − d₁(p) ≥ dⱼ(c) − ρ − (d₁(c) + ρ), so an
    /// unlisted seed is never within the band of p. Lists are built from 8 × 8-texel block lists by the same rule (a block's
    /// list holds every seed that is within the band anywhere in it, the texel's nearest included), in fixed texel order,
    /// seeds in index order: deterministic, about 6 × N² × (block list) distance tests.</para>
    /// <para>Immutable and thread-safe; lookups allocate nothing and use only + − × ÷ and sqrt.</para>
    /// </summary>
    public sealed class SiteSet
    {
        /// <summary>Most seeds in one set (indices are stored in a byte).</summary>
        public const int MaxSites = 255;
        /// <summary>The largest cube map: 6 × 32² texels (the plan's figure).</summary>
        public const int MaxResolution = 32;
        /// <summary>Slack on the exactness rule, for the rounding of the distances (each under 1e-15).</summary>
        private const double Slack = 1e-9;
        /// <summary>Texels per block side in the two-level build.</summary>
        private const int Block = 8;

        private readonly double[] _x, _y, _z, _o;
        private readonly double _band;
        private readonly int _n;
        /// <summary>Per texel, where its list starts in <see cref="_ids"/>; 6 N² + 1 entries. Null: no map, search every seed.</summary>
        private readonly ushort[]? _start;
        private readonly byte[] _ids;

        /// <summary>
        /// A set of the seeds in <paramref name="xyz"/> (three values per seed, each a unit vector), blended over
        /// <paramref name="band"/> (a chord on the unit sphere), with optional additive <paramref name="offsets"/> (chord units)
        /// and a cube map of <paramref name="resolution"/>² texels per face (0: from the seed count, 8 to
        /// <see cref="MaxResolution"/>).
        /// </summary>
        public SiteSet(IReadOnlyList<double> xyz, double band, IReadOnlyList<double>? offsets = null, int resolution = 0)
        {
            if (xyz == null) throw new ArgumentNullException(nameof(xyz));
            if (xyz.Count % 3 != 0) throw new ArgumentException("three values per seed", nameof(xyz));
            int count = xyz.Count / 3;
            if (count < 1 || count > MaxSites) throw new ArgumentException("1 to " + MaxSites + " seeds", nameof(xyz));
            if (!(band > 0 && band <= 8)) throw new ArgumentOutOfRangeException(nameof(band), "the band is a chord, above 0 and at most 8");
            if (offsets != null && offsets.Count != count) throw new ArgumentException("one offset per seed", nameof(offsets));
            if (resolution < 0 || resolution > MaxResolution) throw new ArgumentOutOfRangeException(nameof(resolution));
            _x = new double[count];
            _y = new double[count];
            _z = new double[count];
            _o = new double[count];
            for (int k = 0; k < count; k++)
            {
                double x = xyz[3 * k], y = xyz[3 * k + 1], z = xyz[3 * k + 2];
                double n2 = x * x + y * y + z * z;
                if (double.IsNaN(n2) || Math.Abs(n2 - 1) > 1e-9) throw new ArgumentException("seed " + k + " is not a unit vector", nameof(xyz));
                double o = offsets != null ? offsets[k] : 0;
                if (double.IsNaN(o) || o < -4 || o > 4) throw new ArgumentOutOfRangeException(nameof(offsets), "offsets are chords, -4 to 4");
                _x[k] = x;
                _y[k] = y;
                _z[k] = z;
                _o[k] = o;
            }
            _band = band;
            _n = resolution > 0 ? resolution : count <= 4 ? 8 : count <= 16 ? 16 : MaxResolution;
            _start = Build(out _ids);
        }

        public int Count => _x.Length;
        public double Band => _band;
        /// <summary>Texels per cube face side.</summary>
        public int Resolution => _n;
        /// <summary>True when the cube map exists (false only when its lists would not fit: every lookup then searches every seed).</summary>
        public bool HasMap => _start != null;

        public double SiteX(int k) => _x[k];
        public double SiteY(int k) => _y[k];
        public double SiteZ(int k) => _z[k];
        public double Offset(int k) => _o[k];

        /// <summary>Bytes held by the set and its map (the plan's per-body field-side array budget).</summary>
        public int Bytes => 4 * 8 * _x.Length + (_start != null ? 2 * _start.Length : 0) + _ids.Length;

        /// <summary>The sites within the band of unit direction (x, y, z), through the cube map.</summary>
        public void Find(double x, double y, double z, ref SiteHits hits)
        {
            if (_start == null)
            {
                FindAll(x, y, z, ref hits);
                return;
            }
            int t = TexelOf(x, y, z);
            var best = new Best(double.PositiveInfinity);
            for (int i = _start[t], end = _start[t + 1]; i < end; i++)
            {
                int k = _ids[i];
                best.Insert(Distance(k, x, y, z), k);
            }
            best.Finish(_band, ref hits);
        }

        /// <summary>The same as <see cref="Find"/> by a search over every seed (the reference the map is tested against).</summary>
        public void FindAll(double x, double y, double z, ref SiteHits hits)
        {
            var best = new Best(double.PositiveInfinity);
            for (int k = 0; k < _x.Length; k++) best.Insert(Distance(k, x, y, z), k);
            best.Finish(_band, ref hits);
        }

        /// <summary>The distance from unit direction (x, y, z) to seed <paramref name="k"/>: the chord plus the seed's offset.</summary>
        public double Distance(int k, double x, double y, double z)
        {
            double dx = x - _x[k], dy = y - _y[k], dz = z - _z[k];
            return DetMath.Sqrt(dx * dx + dy * dy + dz * dz) + _o[k];
        }

        /// <summary>The texel unit direction (x, y, z) falls in: face × N² + i × N + j.</summary>
        public int TexelOf(double x, double y, double z)
        {
            double ax = x < 0 ? -x : x, ay = y < 0 ? -y : y, az = z < 0 ? -z : z;
            int face;
            double m, u, v;
            if (ax >= ay && ax >= az)
            {
                face = x >= 0 ? 0 : 1;
                m = ax;
                u = y;
                v = z;
            }
            else if (ay >= az)
            {
                face = y >= 0 ? 2 : 3;
                m = ay;
                u = x;
                v = z;
            }
            else
            {
                face = z >= 0 ? 4 : 5;
                m = az;
                u = x;
                v = y;
            }
            // A NaN direction lands in some texel after the clamps (the conversion of NaN is clamped either way); its
            // distances are NaN, so the lookup returns no site.
            double inv = 1 / m, half = 0.5 * _n;
            int i = (int)((u * inv + 1) * half), j = (int)((v * inv + 1) * half);
            if (i < 0) i = 0;
            else if (i >= _n) i = _n - 1;
            if (j < 0) j = 0;
            else if (j >= _n) j = _n - 1;
            return (face * _n + i) * _n + j;
        }

        /// <summary>The seeds listed on texel <paramref name="t"/> (tests and the census).</summary>
        public int CandidatesAt(int t) => _start == null ? _x.Length : _start[t + 1] - _start[t];

        /// <summary>Texels in the map.</summary>
        public int Texels => 6 * _n * _n;

        // ---- the map ----

        private ushort[]? Build(out byte[] ids)
        {
            int n = _n, count = _x.Length;
            int blocks = (n + Block - 1) / Block;
            var scratch = new int[count];
            var dist = new double[count];
            // The texel geometry is the same on every face (the faces differ by a permutation and signs of the axes, which
            // keep chords), so it is computed once on face 0, in that face's frame: centre (a, b, c) = (1, u, v) / |(1, u, v)|.
            Geometry(n, 1, out double[] ta, out double[] tb, out double[] tc, out double[] trho);
            Geometry(blocks, Block, out double[] ba, out double[] bb, out double[] bc, out double[] brho);
            // First level: each block of Block × Block texels lists the seeds any direction in it can need.
            var blockLists = new int[6 * blocks * blocks][];
            for (int face = 0; face < 6; face++)
                for (int q = 0; q < blocks * blocks; q++)
                {
                    OnFace(face, ba[q], bb[q], bc[q], out double x, out double y, out double z);
                    int m = Candidates(x, y, z, brho[q], null, 0, scratch, dist);
                    var inBlock = new int[m];
                    Array.Copy(scratch, inBlock, m);
                    blockLists[face * blocks * blocks + q] = inBlock;
                }
            // Second level, in texel order (the lists are stored one after another): each texel filters its block's list.
            var start = new int[6 * n * n + 1];
            var list = new List<byte>(6 * n * n * 2);
            for (int face = 0; face < 6; face++)
                for (int i = 0; i < n; i++)
                    for (int j = 0; j < n; j++)
                    {
                        int[] inBlock = blockLists[(face * blocks + i / Block) * blocks + j / Block];
                        int q = i * n + j;
                        OnFace(face, ta[q], tb[q], tc[q], out double x, out double y, out double z);
                        int c = Candidates(x, y, z, trho[q], inBlock, inBlock.Length, scratch, dist);
                        for (int k = 0; k < c; k++) list.Add((byte)scratch[k]);
                        start[(face * n + i) * n + j + 1] = list.Count;
                    }
            if (list.Count > ushort.MaxValue)
            {
                ids = Array.Empty<byte>();
                return null;
            }
            ids = list.ToArray();
            var s = new ushort[start.Length];
            for (int t = 0; t < s.Length; t++) s[t] = (ushort)start[t];
            return s;
        }

        /// <summary>
        /// The cells of a <paramref name="cells"/>² grid over face 0, each <paramref name="span"/> texels wide (the last cut at
        /// the face's edge): centre directions (a, b, c) in the face's frame and the largest chord from each centre to its
        /// corners, with slack for rounding.
        /// </summary>
        private void Geometry(int cells, int span, out double[] a, out double[] b, out double[] c, out double[] rho)
        {
            int n = _n;
            double h = 2.0 / n;
            a = new double[cells * cells];
            b = new double[cells * cells];
            c = new double[cells * cells];
            rho = new double[cells * cells];
            for (int i = 0; i < cells; i++)
                for (int j = 0; j < cells; j++)
                {
                    double u0 = -1 + i * span * h, u1 = -1 + Math.Min(n, (i + 1) * span) * h;
                    double v0 = -1 + j * span * h, v1 = -1 + Math.Min(n, (j + 1) * span) * h;
                    double uc = 0.5 * (u0 + u1), vc = 0.5 * (v0 + v1), l = 1 / DetMath.Sqrt(1 + uc * uc + vc * vc);
                    int q = i * cells + j;
                    a[q] = l;
                    b[q] = uc * l;
                    c[q] = vc * l;
                    double r = 0;
                    for (int corner = 0; corner < 4; corner++)
                    {
                        double u = (corner & 1) == 0 ? u0 : u1, v = (corner & 2) == 0 ? v0 : v1, k = 1 / DetMath.Sqrt(1 + u * u + v * v);
                        double dx = k - a[q], dy = u * k - b[q], dz = v * k - c[q];
                        double d = DetMath.Sqrt(dx * dx + dy * dy + dz * dz);
                        if (d > r) r = d;
                    }
                    rho[q] = r * (1 + 1e-9) + 1e-12;
                }
        }

        /// <summary>Direction (a, b, c) in face 0's frame (a along the face's axis, b and c its u and v) on face <paramref name="face"/>, as <see cref="TexelOf"/> reads it.</summary>
        private static void OnFace(int face, double a, double b, double c, out double x, out double y, out double z)
        {
            switch (face)
            {
                case 0: x = a; y = b; z = c; break;
                case 1: x = -a; y = b; z = c; break;
                case 2: x = b; y = a; z = c; break;
                case 3: x = b; y = -a; z = c; break;
                case 4: x = b; y = c; z = a; break;
                default: x = b; y = c; z = -a; break;
            }
        }

        /// <summary>
        /// Writes into <paramref name="into"/>, in index order, the seeds (of <paramref name="from"/>, or all) within
        /// band + 2ρ + slack of the nearest at direction c; returns how many.
        /// </summary>
        private int Candidates(double cx, double cy, double cz, double rho, int[]? from, int fromCount, int[] into, double[] dist)
        {
            int count = from != null ? fromCount : _x.Length;
            double nearest = double.PositiveInfinity;
            for (int q = 0; q < count; q++)
            {
                int k = from != null ? from[q] : q;
                double d = Distance(k, cx, cy, cz);
                dist[q] = d;
                if (d < nearest) nearest = d;
            }
            double reach = nearest + _band + 2 * rho + Slack;
            int c = 0;
            for (int q = 0; q < count; q++)
                if (dist[q] < reach) into[c++] = from != null ? from[q] : q;
            return c;
        }

        // ---- the five nearest ----

        /// <summary>The five nearest of the seeds offered, in offer order on ties (offers come in index order, so ties go by index).</summary>
        private struct Best
        {
            private double _d0, _d1, _d2, _d3, _d4;
            private int _i0, _i1, _i2, _i3, _i4;

            public Best(double infinity)
            {
                _d0 = _d1 = _d2 = _d3 = _d4 = infinity;
                _i0 = _i1 = _i2 = _i3 = _i4 = -1;
            }

            public void Insert(double d, int i)
            {
                if (!(d < _d4)) return; // also NaN
                if (d < _d3)
                {
                    _d4 = _d3;
                    _i4 = _i3;
                    if (d < _d2)
                    {
                        _d3 = _d2;
                        _i3 = _i2;
                        if (d < _d1)
                        {
                            _d2 = _d1;
                            _i2 = _i1;
                            if (d < _d0)
                            {
                                _d1 = _d0;
                                _i1 = _i0;
                                _d0 = d;
                                _i0 = i;
                            }
                            else
                            {
                                _d1 = d;
                                _i1 = i;
                            }
                        }
                        else
                        {
                            _d2 = d;
                            _i2 = i;
                        }
                    }
                    else
                    {
                        _d3 = d;
                        _i3 = i;
                    }
                }
                else
                {
                    _d4 = d;
                    _i4 = i;
                }
            }

            /// <summary>Keeps the seeds within <paramref name="band"/> of the nearest (at most four) and their weights.</summary>
            public void Finish(double band, ref SiteHits h)
            {
                if (_i0 < 0)
                {
                    // A NaN direction: one site, so readers never index out of range.
                    h = default;
                    h.Count = 1;
                    h.Distance0 = h.Second = double.NaN;
                    h.Weight0 = 1;
                    return;
                }
                double d0 = _d0;
                int count = 1;
                double w1 = 0, w2 = 0, w3 = 0;
                if (_i1 >= 0 && _d1 - d0 < band)
                {
                    count = 2;
                    w1 = Weight(_d1 - d0, band);
                    if (_i2 >= 0 && _d2 - d0 < band)
                    {
                        count = 3;
                        w2 = Weight(_d2 - d0, band);
                        if (_i3 >= 0 && _d3 - d0 < band)
                        {
                            count = 4;
                            w3 = Weight(_d3 - d0, band);
                        }
                    }
                }
                double sum = 1 + w1 + w2 + w3;
                h.Count = count;
                h.Truncated = count == 4 && _i4 >= 0 && _d4 - d0 < band;
                h.Site0 = _i0;
                h.Site1 = count > 1 ? _i1 : -1;
                h.Site2 = count > 2 ? _i2 : -1;
                h.Site3 = count > 3 ? _i3 : -1;
                h.Distance0 = d0;
                h.Distance1 = count > 1 ? _d1 : double.PositiveInfinity;
                h.Distance2 = count > 2 ? _d2 : double.PositiveInfinity;
                h.Distance3 = count > 3 ? _d3 : double.PositiveInfinity;
                h.Weight0 = 1 / sum;
                h.Weight1 = w1 / sum;
                h.Weight2 = w2 / sum;
                h.Weight3 = w3 / sum;
                h.Second = count > 1 ? _d1 : d0 + band;
            }

            private static double Weight(double gap, double band)
            {
                double w = 1 - gap / band;
                return w * w;
            }
        }
    }
}
