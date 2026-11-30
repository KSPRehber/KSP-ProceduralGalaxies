using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Astro;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Model;

namespace ProceduralGalaxies.Core.MapData
{
    /// <summary>What a cloud cell looks like, computed without generating any star.</summary>
    public sealed class CloudCellInfo
    {
        public CloudCellInfo(CellCoord cell, double expectedStarCount, double integratedLuminositySolar, double absoluteMagnitudeV,
            SrgbColor color, GalacticRegion dominantRegion, double dominantRegionShare)
        {
            Cell = cell;
            ExpectedStarCount = expectedStarCount;
            IntegratedLuminositySolar = integratedLuminositySolar;
            AbsoluteMagnitudeV = absoluteMagnitudeV;
            Color = color;
            DominantRegion = dominantRegion;
            DominantRegionShare = dominantRegionShare;
        }

        public CellCoord Cell { get; }

        /// <summary>Sum of <see cref="SectorGenerator.ExpectedStarCountQ16"/> over the cell's sectors.</summary>
        public double ExpectedStarCount { get; }

        /// <summary>Expected total bolometric luminosity (L☉), from the IMF and age-averaged population.</summary>
        public double IntegratedLuminositySolar { get; }

        /// <summary>Absolute V magnitude of the whole cell's light (+∞ when empty); feed it to <see cref="Photometry.ApparentMagnitude"/>.</summary>
        public double AbsoluteMagnitudeV { get; }

        /// <summary>V-flux-weighted mean colour of the population (sRGB, largest channel 1).</summary>
        public SrgbColor Color { get; }

        /// <summary>Region holding most of the cell's expected stars (the centre's region when the cell is empty).</summary>
        public GalacticRegion DominantRegion { get; }

        /// <summary>Fraction of the cell's expected stars in <see cref="DominantRegion"/>, 0–1.</summary>
        public double DominantRegionShare { get; }

        public bool IsEmpty => ExpectedStarCount <= 0;
    }

    /// <summary>
    /// LOD aggregation for cloud cells (ui-design §7: one soft cloud per cell, brightness from expected star count).
    /// Reads only <see cref="SectorGenerator.ExpectedStarCountQ16"/> and <see cref="RegionMap"/>, never generates stars.
    /// Results are cached; thread-safe.
    /// </summary>
    public sealed class CloudAggregator
    {
        private readonly SectorGenerator _generator;
        private readonly RegionMap _regions;
        private readonly ConcurrentDictionary<CellCoord, CloudCellInfo> _cache = new ConcurrentDictionary<CellCoord, CloudCellInfo>();
        private readonly int _maxCached;

        public CloudAggregator(SectorGenerator generator, RegionMap regions, CloudGrid grid, int maxCachedCells = 65_536)
        {
            _generator = generator ?? throw new ArgumentNullException(nameof(generator));
            _regions = regions ?? throw new ArgumentNullException(nameof(regions));
            Grid = grid ?? throw new ArgumentNullException(nameof(grid));
            if (grid.Galaxy.SectorSizeLy != generator.Parameters.SectorSizeLy) throw new ArgumentException("Grid and generator use different galaxies.", nameof(grid));
            if (maxCachedCells < 1) throw new ArgumentOutOfRangeException(nameof(maxCachedCells));
            _maxCached = maxCachedCells;
        }

        public CloudGrid Grid { get; }

        public CloudCellInfo Get(CellCoord cell)
        {
            if (_cache.TryGetValue(cell, out CloudCellInfo? info)) return info;
            info = Compute(cell);
            if (_cache.Count >= _maxCached) _cache.Clear(); // crude, but bounded; entries are cheap to recompute
            _cache.TryAdd(cell, info);
            return info;
        }

        /// <summary>Computes a cell without the cache.</summary>
        public CloudCellInfo Compute(CellCoord cell)
        {
            GalaxyParameters p = _generator.Parameters;
            double disc = 0, halo = 0;
            var regionWeights = new Dictionary<string, double>(StringComparer.Ordinal);
            var regionByName = new Dictionary<string, GalacticRegion>(StringComparer.Ordinal);
            foreach (SectorCoord s in Grid.Sectors(cell))
            {
                long q16 = _generator.ExpectedStarCountQ16(s);
                if (q16 <= 0) continue;
                double n = q16 / 65536.0;
                double zLy = Math.Abs(s.Z * (double)p.SectorSizeLy + p.SectorSizeLy / 2.0);
                if (zLy > PopulationAverage.HaloHeightLy) halo += n;
                else disc += n;

                GalacticRegion region = _regions.Classify(s);
                string key = region.FullName;
                regionWeights.TryGetValue(key, out double w);
                regionWeights[key] = w + n;
                if (!regionByName.ContainsKey(key)) regionByName[key] = region;
            }

            double total = disc + halo;
            GalacticRegion dominant;
            double share;
            if (total <= 0)
            {
                GalaxyPosition c = Grid.CentreOf(cell);
                var (gx, gy, gz) = c.Galactocentric(p);
                dominant = _regions.Classify(gx, gy, gz);
                share = 1;
            }
            else
            {
                string best = "";
                double bw = -1;
                foreach (var kv in regionWeights)
                    if (kv.Value > bw || (kv.Value == bw && string.CompareOrdinal(kv.Key, best) < 0)) { best = kv.Key; bw = kv.Value; }
                dominant = regionByName[best];
                share = bw / total;
            }

            PopulationAverage d = PopulationAverage.Disc, h = PopulationAverage.Halo;
            double lum = disc * d.MeanLuminositySolar + halo * h.MeanLuminositySolar;
            double vFlux = disc * d.MeanVFlux + halo * h.MeanVFlux;
            double r = disc * d.VFluxR + halo * h.VFluxR, g = disc * d.VFluxG + halo * h.VFluxG, b = disc * d.VFluxB + halo * h.VFluxB;
            SrgbColor color = PopulationAverage.Normalised(r, g, b);
            double absV = vFlux > 0 ? -2.5 * Math.Log10(vFlux) : double.PositiveInfinity;
            return new CloudCellInfo(cell, total, lum, absV, color, dominant, share);
        }
    }

    /// <summary>
    /// Expected light per star of a population, averaged over the Kroupa IMF table and over the age range the system
    /// generator draws (disc 0.1–10 Gyr, halo above 2000 ly 8–12 Gyr), evolved with <see cref="StellarModel.Evolve"/>
    /// at the mean giant factors. Computed once on first use (a few milliseconds).
    /// </summary>
    internal sealed class PopulationAverage
    {
        internal const double HaloHeightLy = 2000;
        private const int MassStride = 2;
        private const int AgeSamples = 16;

        private static readonly Lazy<PopulationAverage> DiscLazy = new Lazy<PopulationAverage>(() => new PopulationAverage(0.1, 10));
        private static readonly Lazy<PopulationAverage> HaloLazy = new Lazy<PopulationAverage>(() => new PopulationAverage(8, 12));

        public static PopulationAverage Disc => DiscLazy.Value;
        public static PopulationAverage Halo => HaloLazy.Value;

        /// <summary>Mean bolometric luminosity per star, L☉.</summary>
        public double MeanLuminositySolar { get; }

        /// <summary>Mean V flux per star in units of 10^(−0.4 M_V).</summary>
        public double MeanVFlux { get; }

        /// <summary>V-flux-weighted linear colour sums per star.</summary>
        public double VFluxR { get; }
        public double VFluxG { get; }
        public double VFluxB { get; }

        public SrgbColor Color => Normalised(VFluxR, VFluxG, VFluxB);

        private PopulationAverage(double minAgeGyr, double maxAgeGyr)
        {
            long[] q = Imf.QuantileMicroSolar;
            double lum = 0, flux = 0, r = 0, g = 0, b = 0;
            int samples = 0;
            for (int i = 0; i + 1 < q.Length; i += MassStride)
            {
                double m = (q[i] + q[i + 1]) / 2e6;
                for (int a = 0; a < AgeSamples; a++)
                {
                    double age = minAgeGyr + (maxAgeGyr - minAgeGyr) * (a + 0.5) / AgeSamples;
                    var e = StarEstimate.FromPhysics(StellarModel.Evolve(m, age, 27.5, 105));
                    samples++;
                    lum += e.LuminositySolar;
                    if (double.IsPositiveInfinity(e.AbsoluteMagnitudeV)) continue;
                    double f = Math.Pow(10, -0.4 * e.AbsoluteMagnitudeV);
                    var (lr, lg, lb) = e.Color.ToLinear();
                    flux += f;
                    r += f * lr;
                    g += f * lg;
                    b += f * lb;
                }
            }
            MeanLuminositySolar = lum / samples;
            MeanVFlux = flux / samples;
            VFluxR = r / samples;
            VFluxG = g / samples;
            VFluxB = b / samples;
        }

        internal static SrgbColor Normalised(double r, double g, double b)
        {
            double m = Math.Max(r, Math.Max(g, b));
            return m > 0 ? SrgbColor.FromLinear(r / m, g / m, b / m) : SrgbColor.Black;
        }
    }
}
