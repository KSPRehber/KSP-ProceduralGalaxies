using System;
using ProceduralGalaxies.Core.Determinism;

namespace ProceduralGalaxies.Core.Surface.Variety
{
    /// <summary>
    /// Spherical-harmonic power per degree of fields sampled on the unit sphere (research 30 §8.7): rotation-invariant, so
    /// two bodies with the same pattern at different places on the globe get the same spectrum. Real, orthonormal
    /// harmonics (∫ Y² dΩ = 1) with the polar axis on +y, as <see cref="TerrainField"/> directions use it; coefficients by
    /// quadrature over near-even points (weight 4π / N each), so <see cref="SurfaceGenerator.FibonacciDirection"/> sets are
    /// the intended input. Power of degree l is Σ_m c_lm², the field's variance carried at that wavelength
    /// (about 2πR / l) times 4π.
    /// <para>Fully normalised associated Legendre functions by the standard three-term recurrences; cos mφ and sin mφ by
    /// the angle-sum recurrence from x / r and z / r, so only <c>+ − × ÷</c> and square roots run per point, and sums run in
    /// point order: bit-identical on every runtime. Allocates only in the constructor.</para>
    /// </summary>
    public sealed class SphericalHarmonicPower
    {
        private readonly int _lMax;
        private readonly int _fields;
        private readonly double[] _a, _b;   // recurrence factors by Index(l, m)
        private readonly double[] _sumCos;   // Σ f P̄ cos mφ, by field then Index(l, m)
        private readonly double[] _sumSin;
        private readonly double[] _p;        // P̄_l^m at the current point
        private readonly double[] _cos, _sin;
        private int _count;

        /// <summary>Accumulates <paramref name="fields"/> fields up to degree <paramref name="lMax"/> (32 for the descriptors).</summary>
        public SphericalHarmonicPower(int lMax, int fields)
        {
            if (lMax < 0 || lMax > 128) throw new ArgumentOutOfRangeException(nameof(lMax));
            if (fields < 1) throw new ArgumentOutOfRangeException(nameof(fields));
            _lMax = lMax;
            _fields = fields;
            int n = Index(lMax, lMax) + 1;
            _a = new double[n];
            _b = new double[n];
            for (int m = 0; m <= lMax; m++)
                for (int l = m + 2; l <= lMax; l++)
                {
                    double l2 = (double)l * l, m2 = (double)m * m;
                    _a[Index(l, m)] = DetMath.Sqrt((4 * l2 - 1) / (l2 - m2));
                    double lm1 = l - 1;
                    _b[Index(l, m)] = DetMath.Sqrt((lm1 * lm1 - m2) / (4 * lm1 * lm1 - 1));
                }
            _sumCos = new double[n * fields];
            _sumSin = new double[n * fields];
            _p = new double[n];
            _cos = new double[lMax + 1];
            _sin = new double[lMax + 1];
        }

        public int MaxDegree => _lMax;

        /// <summary>Points added so far.</summary>
        public int Count => _count;

        /// <summary>
        /// Adds a point at unit direction (x, y, z) with one value per field (<paramref name="values"/>.Length must be at
        /// least the field count). Points should be near-evenly spread; each carries an equal share of the sphere.
        /// </summary>
        public void Add(double x, double y, double z, double[] values)
        {
            if (values == null || values.Length < _fields) throw new ArgumentException("One value per field.", nameof(values));
            double r = DetMath.Sqrt(x * x + z * z);
            double cp = r > 1e-300 ? x / r : 1, sp = r > 1e-300 ? z / r : 0;
            _cos[0] = 1;
            _sin[0] = 0;
            for (int m = 1; m <= _lMax; m++)
            {
                _cos[m] = _cos[m - 1] * cp - _sin[m - 1] * sp;
                _sin[m] = _sin[m - 1] * cp + _cos[m - 1] * sp;
            }
            // P̄_0^0 = 1 / √(4π); P̄_m^m = √((2m + 1) / 2m) r P̄_(m-1)^(m-1); P̄_(m+1)^m = √(2m + 3) y P̄_m^m;
            // P̄_l^m = a (y P̄_(l-1)^m − b P̄_(l-2)^m). The Condon-Shortley sign is left out: power does not see it.
            double pmm = 0.28209479177387814347; // 1 / √(4π)
            for (int m = 0; m <= _lMax; m++)
            {
                if (m > 0) pmm *= DetMath.Sqrt((2.0 * m + 1) / (2.0 * m)) * r;
                _p[Index(m, m)] = pmm;
                if (m + 1 <= _lMax) _p[Index(m + 1, m)] = DetMath.Sqrt(2.0 * m + 3) * y * pmm;
                for (int l = m + 2; l <= _lMax; l++)
                {
                    int i = Index(l, m);
                    _p[i] = _a[i] * (y * _p[Index(l - 1, m)] - _b[i] * _p[Index(l - 2, m)]);
                }
            }
            int stride = _p.Length;
            for (int f = 0; f < _fields; f++)
            {
                double v = values[f];
                int o = f * stride;
                for (int m = 0; m <= _lMax; m++)
                {
                    // Real harmonics: Y_l0 = P̄_l^0; Y_lm = √2 P̄_l^m cos mφ and √2 P̄_l^m sin mφ for m > 0 (√2 applied in Power).
                    double vc = v * _cos[m], vs = v * _sin[m];
                    for (int l = m; l <= _lMax; l++)
                    {
                        int i = Index(l, m);
                        _sumCos[o + i] += vc * _p[i];
                        _sumSin[o + i] += vs * _p[i];
                    }
                }
            }
            _count++;
        }

        /// <summary>Power per degree 0..<see cref="MaxDegree"/> of field <paramref name="field"/>: Σ_m c_lm², with c_lm = 4π / N Σ f Y_lm.</summary>
        public double[] Power(int field)
        {
            if (field < 0 || field >= _fields) throw new ArgumentOutOfRangeException(nameof(field));
            var power = new double[_lMax + 1];
            if (_count == 0) return power;
            double w = 4 * DetMath.Pi / _count;
            int o = field * _p.Length;
            for (int l = 0; l <= _lMax; l++)
            {
                double s = 0;
                for (int m = 0; m <= l; m++)
                {
                    int i = Index(l, m);
                    double c = w * _sumCos[o + i], d = w * _sumSin[o + i];
                    s += m == 0 ? c * c : 2 * (c * c + d * d);
                }
                power[l] = s;
            }
            return power;
        }

        /// <summary>Clears the sums for a new set of points.</summary>
        public void Reset()
        {
            Array.Clear(_sumCos, 0, _sumCos.Length);
            Array.Clear(_sumSin, 0, _sumSin.Length);
            _count = 0;
        }

        /// <summary>Packed index of (l, m), 0 ≤ m ≤ l, ordered by m then l.</summary>
        private int Index(int l, int m) => m * (2 * _lMax + 3 - m) / 2 + (l - m);
    }
}
