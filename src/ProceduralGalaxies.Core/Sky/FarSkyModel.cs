// Cosmetic sky code, NOT seeded generation: Math.* is fine (docs/determinism.md applies to generated output only).
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Noise;

namespace ProceduralGalaxies.Core.Sky
{
    /// <summary>
    /// The galaxy as a light source for the far tier: star density and dust, continuous in space.
    /// <list type="bullet">
    /// <item><b>Stars:</b> the disc of <see cref="SectorGenerator.ExpectedStarCountQ16"/> per cubic light-year,
    /// <c>n = n0 · e^(−R/Rd) · e^(−|z|/h) · arms(x, y)</c>, zero beyond the generator's radius and 16 scale heights.</item>
    /// <item><b>Dust:</b> V optical depth per light-year, <c>κ0 · e^(−(R − R_home)/Ld) · arms^p · patches(x, y) ·
    /// e^(−|z|/h_d)</c>, with <see cref="FarSkySettings.DustMagPerKly"/> at home's radius. The patches are seeded noise.</item>
    /// </list>
    /// Both are separable in z, so a plane grid holds the (x, y) factors at z = 0 and line integrals treat the
    /// vertical exponentials analytically. Grids are built on worker threads and cached per seed, galaxy and dust
    /// settings (a few MB each). Thread-safe after construction.
    /// </summary>
    public sealed class FarSkyModel
    {
        /// <summary>Hash stream of the dust patches ("FSDUST"). Cosmetic.</summary>
        private const ulong DustStream = 0x4653_4455_5354UL;

        /// <summary>Stars above this height belong to the halo population (as in the system generator).</summary>
        internal const double HaloHeightLy = 2000;

        private static readonly object CacheLock = new object();
        private static readonly List<KeyValuePair<ulong, FarSkyModel>> Cache = new List<KeyValuePair<ulong, FarSkyModel>>();
        private const int CacheSize = 2;

        private readonly SpiralArms _arms;
        private readonly GradientNoise3? _noise;
        private readonly double _n0, _invRd, _invLd, _rHome, _kappa0, _armPower, _patchiness, _invPatchScale, _rMax;
        private readonly float[] _grid;
        private readonly int _nodes;
        private readonly double _origin, _cell, _invCell;

        private FarSkyModel(ulong seed, GalaxyParameters galaxy, FarSkySettings settings, int maxDegreeOfParallelism)
        {
            Galaxy = galaxy;
            _arms = new SpiralArms(galaxy);
            _n0 = galaxy.CentralDensityMicroPerLy3 * 1e-6 * galaxy.DensityPerMille / 1000.0;
            _invRd = 1.0 / galaxy.DiscScaleLengthLy;
            ScaleHeightLy = galaxy.DiscScaleHeightLy;
            DustScaleHeightLy = galaxy.DiscScaleHeightLy * settings.DustScaleHeightFraction;
            ZCutLy = 16.0 * galaxy.DiscScaleHeightLy;
            _invLd = 1.0 / (galaxy.DiscScaleLengthLy * settings.DustScaleLengthFraction);
            var (hx, hy, _) = HomeSystem.Position(galaxy).Galactocentric(galaxy);
            _rHome = Math.Sqrt(hx * hx + hy * hy);
            _kappa0 = settings.DustMagPerKly / 1000.0 / (2.5 / Math.Log(10)); // mag → optical depth
            _armPower = settings.DustArmPower;
            _patchiness = settings.DustPatchiness;
            _invPatchScale = 1.0 / settings.DustPatchScaleLy;
            if (_patchiness > 0) _noise = new GradientNoise3(AddressHash.Of(seed, DustStream));
            _rMax = galaxy.MaxRadiusLy;

            int cells = settings.PlaneGridSize;
            _nodes = cells + 1;
            _origin = -_rMax;
            _cell = 2 * _rMax / cells;
            _invCell = 1 / _cell;
            _grid = new float[_nodes * _nodes * 2];
            var options = new ParallelOptions { MaxDegreeOfParallelism = maxDegreeOfParallelism };
            Parallel.For(0, _nodes, options, j =>
            {
                double y = _origin + j * _cell;
                for (int i = 0; i < _nodes; i++)
                {
                    double x = _origin + i * _cell;
                    PlaneExact(x, y, out double n, out double k);
                    int o = (j * _nodes + i) * 2;
                    _grid[o] = (float)n;
                    _grid[o + 1] = (float)k;
                }
            });
        }

        public GalaxyParameters Galaxy { get; }
        public double ScaleHeightLy { get; }
        public double DustScaleHeightLy { get; }

        /// <summary>No stars beyond this height (the generator's 16 scale heights).</summary>
        public double ZCutLy { get; }

        /// <summary>The cached model for a seed, galaxy and dust settings (built on first use).</summary>
        public static FarSkyModel Get(ulong seed, GalaxyParameters galaxy, FarSkySettings settings)
        {
            if (galaxy == null) throw new ArgumentNullException(nameof(galaxy));
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            ulong key = AddressHash.Combine(AddressHash.Combine(seed, GalaxyDigest(galaxy)), settings.ModelDigest());
            lock (CacheLock)
            {
                foreach (var kv in Cache)
                    if (kv.Key == key) return kv.Value;
            }
            var model = new FarSkyModel(seed, galaxy, settings, settings.MaxDegreeOfParallelism);
            lock (CacheLock)
            {
                foreach (var kv in Cache)
                    if (kv.Key == key) return kv.Value;
                if (Cache.Count >= CacheSize) Cache.RemoveAt(0);
                Cache.Add(new KeyValuePair<ulong, FarSkyModel>(key, model));
            }
            return model;
        }

        internal static ulong GalaxyDigest(GalaxyParameters p)
        {
            ulong h = 0x4641_5253_4B59_0004UL;
            foreach (long v in new long[]
                     {
                         p.SectorSizeLy, p.DiscScaleLengthLy, p.DiscScaleHeightLy, p.CentralDensityMicroPerLy3, p.DensityPerMille, p.MaxRadiusLy,
                         p.MaxStarsPerSector, p.ArmCount, p.ArmPitchDeciDeg, p.ArmContrastPerMille, p.ArmWidthMilliRad, p.ArmStartRadiusLy, p.BulgeRadiusLy,
                     })
                h = AddressHash.Combine(h, v);
            return h;
        }

        /// <summary>Expected stars per cubic light-year at a galactocentric point: the continuous form of the generator's sector counts.</summary>
        public double StarDensity(double xLy, double yLy, double zLy)
        {
            double az = Math.Abs(zLy);
            if (az > ZCutLy) return 0;
            PlaneExact(xLy, yLy, out double n, out _);
            return n * Math.Exp(-az / ScaleHeightLy);
        }

        /// <summary>Dust: V-band optical depth per light-year at a galactocentric point.</summary>
        public double DustOpacity(double xLy, double yLy, double zLy)
        {
            PlaneExact(xLy, yLy, out _, out double k);
            return k * Math.Exp(-Math.Abs(zLy) / DustScaleHeightLy);
        }

        /// <summary>The (x, y) factors at z = 0, exactly.</summary>
        private void PlaneExact(double x, double y, out double n, out double k)
        {
            double r = Math.Sqrt(x * x + y * y);
            if (r > _rMax)
            {
                n = k = 0;
                return;
            }
            double arm = _arms.DensityFactor(x, y);
            n = _n0 * Math.Exp(-r * _invRd) * arm;
            k = _kappa0 * Math.Exp(-(r - _rHome) * _invLd);
            if (_armPower > 0) k *= Math.Pow(arm, _armPower);
            if (_noise != null)
                k *= Math.Exp(_patchiness * 2.5 * _noise.Fbm(x * _invPatchScale, y * _invPatchScale, 0.5, 4, 2.0, 0.5));
        }

        /// <summary>The (x, y) factors at z = 0, bilinear in the plane grid: star density (per ly³) and dust (per ly).</summary>
        internal void Plane(double x, double y, out double n, out double k)
        {
            double fx = (x - _origin) * _invCell, fy = (y - _origin) * _invCell;
            int last = _nodes - 1;
            if (!(fx >= 0 && fy >= 0 && fx < last && fy < last))
            {
                n = k = 0;
                return;
            }
            int ix = (int)fx, iy = (int)fy;
            double tx = fx - ix, ty = fy - iy;
            float[] g = _grid;
            int a = (iy * _nodes + ix) * 2, b = a + _nodes * 2;
            double n0 = g[a] + (g[a + 2] - g[a]) * tx, n1 = g[b] + (g[b + 2] - g[b]) * tx;
            double k0 = g[a + 1] + (g[a + 3] - g[a + 1]) * tx, k1 = g[b + 1] + (g[b + 3] - g[b + 1]) * tx;
            n = n0 + (n1 - n0) * ty;
            k = k0 + (k1 - k0) * ty;
        }

        /// <summary>The galaxy's disc radius, ly.</summary>
        internal double MaxRadiusLy => _rMax;
    }

    /// <summary>e^(−x) for x ≥ 0 from a table with linear interpolation (relative error below 1e-5). Thread-safe.</summary>
    internal static class NegExp
    {
        private const double Scale = 128;
        private const int Size = 64 * 128 + 2;
        private static readonly double[] Table = Build();

        private static double[] Build()
        {
            var t = new double[Size];
            for (int i = 0; i < Size; i++) t[i] = Math.Exp(-i / Scale);
            return t;
        }

        public static double Of(double x)
        {
            if (!(x > 0)) return 1;
            double f = x * Scale;
            if (f >= Size - 2) return 0;
            int i = (int)f;
            double a = Table[i];
            return a + (Table[i + 1] - a) * (f - i);
        }
    }
}
