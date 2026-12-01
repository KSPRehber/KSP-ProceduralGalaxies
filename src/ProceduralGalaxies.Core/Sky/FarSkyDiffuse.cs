// Cosmetic sky code, NOT seeded generation: Math.* is fine (docs/determinism.md applies to generated output only).
using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.MapData;
using ProceduralGalaxies.Core.Model;

namespace ProceduralGalaxies.Core.Sky
{
    /// <summary>
    /// Light per steradian along a line of sight, from the resolve radius outward (research 18 §5.3 item 2):
    /// <c>∫ n(s) · F̄(s) · T(s) ds</c> with the star density and dust of <see cref="FarSkyModel"/>, the population's mean
    /// flux of the stars too faint to be baked as points (<see cref="FarSkyPopulation.FaintFlux"/>), and the dust
    /// transmission <c>T</c> per channel (reddened). Dark clouds act as screens at their centre's distance.
    /// <para>All rays share one step schedule: steps of 64 ly inside the resolve radius (dust only), then
    /// <c>max(32 ly, 4 % of s)</c>. Within a step the vertical exponentials are integrated exactly from their end values
    /// and the plane factors are read once, at the midpoint, from the plane grid. Rays stop when they leave the disc,
    /// pass 16 scale heights moving away from the plane, or are fully obscured. Thread-safe.</para>
    /// <para>Units: <see cref="SkyExposure"/> energy (full-white pixels) per steradian.</para>
    /// </summary>
    internal sealed class FarSkyDiffuse
    {
        /// <summary>A_channel / A_V for red, green and blue (Cardelli et al. 1989 at about 610, 550 and 465 nm).</summary>
        internal static readonly double[] Reddening = { 0.78, 1.0, 1.30 };

        /// <summary>Ten parsecs in light-years: the distance of absolute magnitudes.</summary>
        internal const double TenParsecLy = 10 * Photometry.LyPerParsec;

        private const double MinStepLy = 32;
        private const double InnerStepLy = 64;
        private const double ObscuredTransmission = 1e-6;

        private readonly FarSkyModel _m;
        private readonly CloudScreens? _clouds;
        private readonly double _x0, _y0, _z0;
        private readonly double[] _sa, _sb, _mid, _len;
        private readonly double[] _gDisc, _gHalo;
        private readonly int _firstEmissive;
        private readonly double _h, _hd, _invH, _invHd, _zCut, _rMax2;

        public FarSkyDiffuse(FarSkyModel model, GalaxyPosition viewer, double resolveRadiusLy, double pointLimitMagnitude, SpriteMapping sprites,
            CloudScreens? clouds, double stepFraction = 0.04)
        {
            _m = model ?? throw new ArgumentNullException(nameof(model));
            _clouds = clouds;
            (_x0, _y0, _z0) = viewer.Galactocentric(model.Galaxy);
            _h = model.ScaleHeightLy;
            _hd = model.DustScaleHeightLy;
            _invH = 1 / _h;
            _invHd = 1 / _hd;
            _zCut = model.ZCutLy;
            _rMax2 = model.MaxRadiusLy * model.MaxRadiusLy;

            double end = Math.Sqrt(_x0 * _x0 + _y0 * _y0) + model.MaxRadiusLy + 1;
            var s = new List<double> { 0 };
            int inner = resolveRadiusLy > 0 ? Math.Max(1, (int)Math.Ceiling(resolveRadiusLy / InnerStepLy)) : 0;
            for (int i = 1; i <= inner; i++) s.Add(resolveRadiusLy * i / inner);
            _firstEmissive = inner;
            double x = resolveRadiusLy;
            while (x < end)
            {
                x += Math.Max(MinStepLy, stepFraction * x);
                s.Add(x);
            }
            int steps = s.Count - 1;
            _sa = new double[steps];
            _sb = new double[steps];
            _mid = new double[steps];
            _len = new double[steps];
            _gDisc = new double[steps * 3];
            _gHalo = new double[steps * 3];
            // Energy of a magnitude-0 source, times (10 pc)²: per-sr light = E0 · d10² · ∫ n · 10^(−0.4 M) ds.
            double e0 = SkyExposure.PointEnergy(0, sprites) * TenParsecLy * TenParsecLy;
            FarSkyPopulation disc = FarSkyPopulation.Disc, halo = FarSkyPopulation.Halo;
            for (int k = 0; k < steps; k++)
            {
                _sa[k] = s[k];
                _sb[k] = s[k + 1];
                _mid[k] = 0.5 * (s[k] + s[k + 1]);
                _len[k] = s[k + 1] - s[k];
                double cut = double.IsNegativeInfinity(pointLimitMagnitude)
                    ? double.NegativeInfinity
                    : pointLimitMagnitude - 5 * Math.Log10(_mid[k] / TenParsecLy);
                disc.FaintFlux(cut, out double r, out double g, out double b);
                _gDisc[3 * k] = r * e0;
                _gDisc[3 * k + 1] = g * e0;
                _gDisc[3 * k + 2] = b * e0;
                halo.FaintFlux(cut, out r, out g, out b);
                _gHalo[3 * k] = r * e0;
                _gHalo[3 * k + 1] = g * e0;
                _gHalo[3 * k + 2] = b * e0;
            }
        }

        /// <summary>Energy per steradian (R, G, B) from a galactic unit direction.</summary>
        public void Radiance(double dx, double dy, double dz, out double outR, out double outG, out double outB)
        {
            const double kr = 0.78, kb = 1.30;
            int hits = 0, next = 0;
            double[]? hitT = null, hitTau = null;
            if (_clouds != null) hits = _clouds.Hits(dx, dy, dz, double.PositiveInfinity, out hitT, out hitTau);

            double tr = 1, tg = 1, tb = 1, ir = 0, ig = 0, ib = 0;
            double za = _z0, aa = Math.Abs(za);
            double ea = NegExp.Of(aa * _invH), eda = NegExp.Of(aa * _invHd);
            int steps = _sa.Length;
            for (int k = 0; k < steps; k++)
            {
                double sb = _sb[k], len = _len[k], sm = _mid[k];
                double zb = _z0 + sb * dz, ab = Math.Abs(zb);
                double eb = NegExp.Of(ab * _invH), edb = NegExp.Of(ab * _invHd);
                _m.Plane(_x0 + sm * dx, _y0 + sm * dy, out double n, out double kap);
                double dtau = kap * ZAverage(za, zb, aa, ab, eda, edb, _hd) * len;
                if (k >= _firstEmissive && n > 0)
                {
                    double em = n * ZAverage(za, zb, aa, ab, ea, eb, _h) * len;
                    double[] g = Math.Abs(_z0 + sm * dz) > FarSkyModel.HaloHeightLy ? _gHalo : _gDisc;
                    int o = 3 * k;
                    ir += em * g[o] * tr * InStep(dtau * kr);
                    ig += em * g[o + 1] * tg * InStep(dtau);
                    ib += em * g[o + 2] * tb * InStep(dtau * kb);
                }
                if (dtau > 0)
                {
                    tr *= NegExp.Of(dtau * kr);
                    tg *= NegExp.Of(dtau);
                    tb *= NegExp.Of(dtau * kb);
                }
                while (next < hits && hitT![next] <= sb)
                {
                    double t = hitTau![next++];
                    tr *= NegExp.Of(t * kr);
                    tg *= NegExp.Of(t);
                    tb *= NegExp.Of(t * kb);
                }
                if (tr < ObscuredTransmission) break;
                if (ab > _zCut && zb * dz > 0) break;
                double xb = _x0 + sb * dx, yb = _y0 + sb * dy;
                if (xb * xb + yb * yb > _rMax2 && xb * dx + yb * dy > 0) break;
                za = zb;
                aa = ab;
                ea = eb;
                eda = edb;
            }
            outR = ir;
            outG = ig;
            outB = ib;
        }

        /// <summary>V optical depth of the disc dust from the viewer to distance <paramref name="distanceLy"/> along a galactic unit direction.</summary>
        public double DustDepth(double dx, double dy, double dz, double distanceLy)
        {
            int steps = Math.Max(1, Math.Min(10, (int)Math.Ceiling(distanceLy / 500)));
            double len = distanceLy / steps, tau = 0;
            double za = _z0, aa = Math.Abs(za), ea = NegExp.Of(aa * _invHd);
            for (int k = 0; k < steps; k++)
            {
                double sb = (k + 1) * len, sm = sb - 0.5 * len;
                double zb = _z0 + sb * dz, ab = Math.Abs(zb), eb = NegExp.Of(ab * _invHd);
                _m.Plane(_x0 + sm * dx, _y0 + sm * dy, out _, out double kap);
                tau += kap * ZAverage(za, zb, aa, ab, ea, eb, _hd) * len;
                za = zb;
                aa = ab;
                ea = eb;
            }
            return tau;
        }

        /// <summary>V optical depth of the dark clouds in front of distance <paramref name="distanceLy"/>.</summary>
        public double CloudDepth(double dx, double dy, double dz, double distanceLy)
        {
            if (_clouds == null) return 0;
            int hits = _clouds.Hits(dx, dy, dz, distanceLy, out _, out double[]? tau);
            double sum = 0;
            for (int i = 0; i < hits; i++) sum += tau![i];
            return sum;
        }

        /// <summary>Mean of e^(−|z|/scale) over a step whose height runs linearly from za to zb (end values given).</summary>
        internal static double ZAverage(double za, double zb, double aa, double ab, double ea, double eb, double scale)
        {
            if ((za >= 0) == (zb >= 0))
            {
                double d = ab - aa;
                if (Math.Abs(d) < 1e-6 * scale) return 0.5 * (ea + eb);
                return scale * (ea - eb) / d;
            }
            double total = aa + ab;
            if (total < 1e-6 * scale) return 0.5 * (ea + eb);
            return scale * (2 - ea - eb) / total;
        }

        /// <summary>Mean transmission through a uniformly absorbing step of optical depth x: (1 − e^(−x)) / x.</summary>
        private static double InStep(double x)
        {
            if (x < 0.05) return 1 - x * (0.5 - x * (1.0 / 6 - x / 24));
            return (1 - NegExp.Of(x)) / x;
        }
    }

    /// <summary>
    /// Dark clouds seen from one viewer, binned by direction: each is a soft sphere (column ∝ (1 − b²/r²)^1.5) acting as a
    /// screen at the distance of its closest approach to the ray. Clouds around the viewer are skipped. Thread-safe.
    /// </summary>
    internal sealed class CloudScreens
    {
        private const int BinsPerFace = 32;
        private const int MaxHits = 8;

        private readonly double[] _cx, _cy, _cz, _r2, _tau0;
        private readonly int[][] _bins;

        public CloudScreens(IReadOnlyList<FarSkyCloud> clouds, GalaxyPosition viewer, Generation.GalaxyParameters galaxy)
        {
            var cx = new List<double>();
            var cy = new List<double>();
            var cz = new List<double>();
            var r2 = new List<double>();
            var tau = new List<double>();
            foreach (FarSkyCloud c in clouds)
            {
                var (x, y, z) = viewer.DeltaTo(c.Centre, galaxy);
                double d2 = x * x + y * y + z * z;
                if (d2 <= c.RadiusLy * c.RadiusLy || c.Opacity <= 0) continue;
                cx.Add(x);
                cy.Add(y);
                cz.Add(z);
                r2.Add(c.RadiusLy * c.RadiusLy);
                tau.Add(-Math.Log(1 - Math.Min(c.Opacity, 0.999)));
            }
            _cx = cx.ToArray();
            _cy = cy.ToArray();
            _cz = cz.ToArray();
            _r2 = r2.ToArray();
            _tau0 = tau.ToArray();
            Count = _cx.Length;

            // A bin's centre is within this angle of every direction in it (half the diagonal of a central bin, with margin).
            double binRadius = 1.6 * Math.Atan(Math.Sqrt(2) / BinsPerFace);
            var lists = new List<int>[FarSkyFaces.Count * BinsPerFace * BinsPerFace];
            for (int f = 0; f < FarSkyFaces.Count; f++)
                for (int j = 0; j < BinsPerFace; j++)
                    for (int i = 0; i < BinsPerFace; i++)
                    {
                        FarSkyFaces.Direction(f, 2.0 * (i + 0.5) / BinsPerFace - 1, 2.0 * (j + 0.5) / BinsPerFace - 1, out double bx, out double by, out double bz);
                        double bl = Math.Sqrt(bx * bx + by * by + bz * bz);
                        bx /= bl;
                        by /= bl;
                        bz /= bl;
                        for (int c = 0; c < Count; c++)
                        {
                            double d = Math.Sqrt(_cx[c] * _cx[c] + _cy[c] * _cy[c] + _cz[c] * _cz[c]);
                            double angle = Math.Asin(Math.Min(1, Math.Sqrt(_r2[c]) / d));
                            double cos = (bx * _cx[c] + by * _cy[c] + bz * _cz[c]) / d;
                            if (cos >= Math.Cos(Math.Min(Math.PI, angle + binRadius)))
                                (lists[(f * BinsPerFace + j) * BinsPerFace + i] ??= new List<int>()).Add(c);
                        }
                    }
            _bins = new int[lists.Length][];
            for (int b = 0; b < lists.Length; b++) _bins[b] = lists[b]?.ToArray() ?? Array.Empty<int>();
        }

        public int Count { get; }

        /// <summary>
        /// Clouds crossed by a galactic unit direction before <paramref name="maxDistanceLy"/>, nearest first (at most 8):
        /// their screen distances and V optical depths. Returns the count; the arrays are new per call when non-empty.
        /// </summary>
        public int Hits(double dx, double dy, double dz, double maxDistanceLy, out double[]? t, out double[]? tau)
        {
            t = tau = null;
            int face = FarSkyFaces.Locate(dx, dy, dz, out double sc, out double tc);
            int i = Math.Min(BinsPerFace - 1, (int)((sc + 1) * 0.5 * BinsPerFace));
            int j = Math.Min(BinsPerFace - 1, (int)((tc + 1) * 0.5 * BinsPerFace));
            int[] list = _bins[(face * BinsPerFace + j) * BinsPerFace + i];
            int n = 0;
            foreach (int c in list)
            {
                double along = _cx[c] * dx + _cy[c] * dy + _cz[c] * dz;
                if (along <= 0 || along >= maxDistanceLy) continue;
                double b2 = _cx[c] * _cx[c] + _cy[c] * _cy[c] + _cz[c] * _cz[c] - along * along;
                if (b2 >= _r2[c]) continue;
                double q = 1 - b2 / _r2[c];
                double depth = _tau0[c] * q * Math.Sqrt(q);
                if (t == null)
                {
                    t = new double[MaxHits];
                    tau = new double[MaxHits];
                }
                if (n == MaxHits)
                {
                    if (along >= t[n - 1]) continue;
                    n--; // drop the farthest
                }
                int k = n++;
                while (k > 0 && t[k - 1] > along)
                {
                    t[k] = t[k - 1];
                    tau![k] = tau[k - 1];
                    k--;
                }
                t[k] = along;
                tau![k] = depth;
            }
            return n;
        }
    }
}
