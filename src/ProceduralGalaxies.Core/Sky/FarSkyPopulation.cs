using System;
using ProceduralGalaxies.Core.Astro;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.MapData;

namespace ProceduralGalaxies.Core.Sky
{
    /// <summary>
    /// The luminosity function of a population, from exactly the samples <see cref="PopulationAverage"/> averages
    /// (every second Kroupa IMF quantile × 16 ages, evolved at the mean giant factors), so the far tier's light matches
    /// the map's clouds. Samples are sorted by absolute V magnitude (ties by sample order), which gives:
    /// <list type="bullet">
    /// <item>the mean per-star flux of the stars fainter than a cut (the diffuse light beside the baked points);</item>
    /// <item>0.25-mag bins with their share of stars, from which the baked points draw real samples (magnitude and
    /// colour).</item>
    /// </list>
    /// Fluxes are in units of 10^(−0.4 M_V); colours are linear with the largest channel 1. Display code: Math.* is fine.
    /// </summary>
    internal sealed class FarSkyPopulation
    {
        internal const double BinWidthMag = 0.25;
        private const int MassStride = 2;
        private const int AgeSamples = 16;

        private static readonly Lazy<FarSkyPopulation> DiscLazy = new Lazy<FarSkyPopulation>(() => new FarSkyPopulation(0.1, 10));
        private static readonly Lazy<FarSkyPopulation> HaloLazy = new Lazy<FarSkyPopulation>(() => new FarSkyPopulation(8, 12));

        public static FarSkyPopulation Disc => DiscLazy.Value;
        public static FarSkyPopulation Halo => HaloLazy.Value;

        /// <summary>Absolute V magnitude per sample, ascending (+∞ for non-emitters, at the end).</summary>
        public readonly double[] MagV;

        /// <summary>Linear colour per sample (largest channel 1), in <see cref="MagV"/> order.</summary>
        public readonly float[] R, G, B;

        /// <summary>Mean V flux per star, and V flux times linear colour per star (equal to <see cref="PopulationAverage"/>'s).</summary>
        public readonly double MeanVFlux, MeanR, MeanG, MeanB;

        /// <summary>Suffix sums of flux × colour / sample count: index i holds the stars from i on.</summary>
        private readonly double[] _sufR, _sufG, _sufB;

        /// <summary>Lower magnitude edge of bin 0; bin b holds samples [BinStart[b], BinStart[b + 1]).</summary>
        public readonly double BinMagMin;

        public readonly int[] BinStart;

        public int SampleCount => MagV.Length;
        public int BinCount => BinStart.Length - 1;

        private FarSkyPopulation(double minAgeGyr, double maxAgeGyr)
        {
            long[] q = Imf.QuantileMicroSolar;
            int masses = 0;
            for (int i = 0; i + 1 < q.Length; i += MassStride) masses++;
            int n = masses * AgeSamples;
            var mag = new double[n];
            var flux = new double[n];
            var cr = new double[n];
            var cg = new double[n];
            var cb = new double[n];
            double sumF = 0, sumR = 0, sumG = 0, sumB = 0;
            int k = 0;
            for (int i = 0; i + 1 < q.Length; i += MassStride)
            {
                double m = (q[i] + q[i + 1]) / 2e6;
                for (int a = 0; a < AgeSamples; a++, k++)
                {
                    double age = minAgeGyr + (maxAgeGyr - minAgeGyr) * (a + 0.5) / AgeSamples;
                    var e = StarEstimate.FromPhysics(StellarModel.Evolve(m, age, 27.5, 105));
                    mag[k] = e.AbsoluteMagnitudeV;
                    if (double.IsPositiveInfinity(e.AbsoluteMagnitudeV)) continue;
                    double f = Math.Pow(10, -0.4 * e.AbsoluteMagnitudeV);
                    var (lr, lg, lb) = e.Color.ToLinear();
                    flux[k] = f;
                    cr[k] = lr;
                    cg[k] = lg;
                    cb[k] = lb;
                    sumF += f;
                    sumR += f * lr;
                    sumG += f * lg;
                    sumB += f * lb;
                }
            }
            MeanVFlux = sumF / n;
            MeanR = sumR / n;
            MeanG = sumG / n;
            MeanB = sumB / n;

            // Sort by magnitude with the sample index as tie-break: a total order, so every runtime gives the same order.
            var order = new int[n];
            for (int i = 0; i < n; i++) order[i] = i;
            Array.Sort(order, (x, y) =>
            {
                int c = mag[x].CompareTo(mag[y]);
                return c != 0 ? c : x.CompareTo(y);
            });
            MagV = new double[n];
            R = new float[n];
            G = new float[n];
            B = new float[n];
            _sufR = new double[n + 1];
            _sufG = new double[n + 1];
            _sufB = new double[n + 1];
            for (int i = 0; i < n; i++)
            {
                int o = order[i];
                MagV[i] = mag[o];
                R[i] = (float)cr[o];
                G[i] = (float)cg[o];
                B[i] = (float)cb[o];
            }
            for (int i = n - 1; i >= 0; i--)
            {
                int o = order[i];
                _sufR[i] = _sufR[i + 1] + flux[o] * cr[o] / n;
                _sufG[i] = _sufG[i + 1] + flux[o] * cg[o] / n;
                _sufB[i] = _sufB[i + 1] + flux[o] * cb[o] / n;
            }

            int emitting = n;
            while (emitting > 0 && double.IsPositiveInfinity(MagV[emitting - 1])) emitting--;
            BinMagMin = Math.Floor(MagV[0] / BinWidthMag) * BinWidthMag;
            int bins = emitting == 0 ? 0 : (int)Math.Floor((MagV[emitting - 1] - BinMagMin) / BinWidthMag) + 1;
            BinStart = new int[bins + 1];
            int s = 0;
            for (int b = 0; b < bins; b++)
            {
                BinStart[b] = s;
                double hi = BinMagMin + (b + 1) * BinWidthMag;
                while (s < emitting && MagV[s] < hi) s++;
            }
            BinStart[bins] = emitting;
        }

        /// <summary>Lower (brightest) magnitude edge of bin <paramref name="bin"/>.</summary>
        public double BinMag(int bin) => BinMagMin + bin * BinWidthMag;

        /// <summary>Fraction of all stars in bin <paramref name="bin"/>.</summary>
        public double BinFraction(int bin) => (BinStart[bin + 1] - BinStart[bin]) / (double)SampleCount;

        /// <summary>Mean per-star V flux × linear colour of the stars with M_V ≥ <paramref name="cut"/> (all stars for −∞).</summary>
        public void FaintFlux(double cut, out double r, out double g, out double b)
        {
            int lo = 0, hi = MagV.Length;
            if (!double.IsNegativeInfinity(cut))
                while (lo < hi)
                {
                    int mid = (lo + hi) >> 1;
                    if (MagV[mid] < cut) lo = mid + 1;
                    else hi = mid;
                }
            r = _sufR[lo];
            g = _sufG[lo];
            b = _sufB[lo];
        }
    }
}
