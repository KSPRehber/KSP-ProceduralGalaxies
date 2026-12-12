using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Surface;

namespace ProceduralGalaxies.Core.Tests.Surface.Composition
{
    /// <summary>
    /// The tests' and census's own reading of a ring round a landform (surface features W6, review round 3: the rules on a
    /// lake's rim are checked on an independent ring, never at the directions the field reads its rims at). 1,440 points
    /// evenly round (a quarter of a degree apart), then the lowest eight valleys (runs of equal readings lower than both
    /// sides, so a flat floor counts once) refined between the second readings either side: three uniform scans of 15
    /// points, each narrowed to the best reading's neighbours, then a 40-step golden-section search (so a valley narrower
    /// than the spacing, a V-shaped notch or the foot of a cliff reads at its bottom). A pure measurement: no field code
    /// is shared.
    /// </summary>
    internal static class DenseRing
    {
        private static void Keep(double turn, double h, ref double best, ref double bestH)
        {
            if (h < bestH)
            {
                bestH = h;
                best = turn;
            }
        }

        public const int Points = 1440;

        /// <summary>How far a level may stand beyond what the rules allow on a dense ring, in metres.</summary>
        public const double ToleranceM = 1;

        private const int Valleys = 8, Scan = 15, ScanLevels = 3, GoldenSteps = 40;

        /// <summary>The lowest (refined) and highest raw height on the ring <paramref name="angle"/> radians from <paramref name="i"/>'s centre.</summary>
        public static (double Low, double High) Read(TerrainField f, in LandformInfo i, double angle)
        {
            var (low, high, _) = ReadWithTurn(f, i, angle);
            return (low, high);
        }

        /// <summary><see cref="Read"/>, and the turn (radians from the landform's tangent) of the lowest point.</summary>
        public static (double Low, double High, double LowTurn) ReadWithTurn(TerrainField f, in LandformInfo i, double angle)
        {
            LandformInfo c = i;
            Func<double, double> at = turn =>
            {
                var (x, y, z) = CompositionCensus.Around(c, angle, turn);
                return f.RawHeightM(x, y, z);
            };
            const double Step = 2 * Math.PI / Points;
            var h = new double[Points];
            double low = double.PositiveInfinity, high = double.NegativeInfinity, lowTurn = 0;
            for (int k = 0; k < Points; k++)
            {
                h[k] = at(k * Step);
                if (h[k] < low)
                {
                    low = h[k];
                    lowTurn = k * Step;
                }
                high = Math.Max(high, h[k]);
            }
            var valleys = new List<(int First, int Steps)>();
            for (int k = 0; k < Points; k++)
            {
                if (!(h[(k + Points - 1) % Points] > h[k])) continue;
                int steps = 0;
                while (steps < Points - 1 && h[(k + steps + 1) % Points] == h[k]) steps++;
                if (h[(k + steps + 1) % Points] > h[k]) valleys.Add((k, steps));
            }
            valleys.Sort((a, b) => h[a.First] != h[b.First] ? h[a.First].CompareTo(h[b.First]) : a.First.CompareTo(b.First));
            for (int m = 0; m < valleys.Count && m < Valleys; m++)
            {
                double a = (valleys[m].First - 2) * Step, b = (valleys[m].First + valleys[m].Steps + 2) * Step;
                double best = valleys[m].First * Step;
                double bestH = h[valleys[m].First];
                for (int level = 0; level < ScanLevels; level++)
                {
                    double step = (b - a) / (Scan + 1);
                    for (int k = 1; k <= Scan; k++)
                    {
                        double t = a + k * step;
                        Keep(t, at(t), ref best, ref bestH);
                    }
                    a = best - step;
                    b = best + step;
                }
                const double G = 0.61803398874989485;
                double x1 = b - G * (b - a), x2 = a + G * (b - a), f1 = at(x1), f2 = at(x2);
                Keep(x1, f1, ref best, ref bestH);
                Keep(x2, f2, ref best, ref bestH);
                for (int s = 0; s < GoldenSteps; s++)
                {
                    if (f1 < f2)
                    {
                        b = x2;
                        x2 = x1;
                        f2 = f1;
                        x1 = b - G * (b - a);
                        f1 = at(x1);
                        Keep(x1, f1, ref best, ref bestH);
                    }
                    else
                    {
                        a = x1;
                        x1 = x2;
                        f1 = f2;
                        x2 = a + G * (b - a);
                        f2 = at(x2);
                        Keep(x2, f2, ref best, ref bestH);
                    }
                }
                if (bestH < low)
                {
                    low = bestH;
                    lowTurn = best;
                }
            }
            return (low, high, lowTurn);
        }
    }
}
