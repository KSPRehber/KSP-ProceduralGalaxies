using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Determinism;

namespace ProceduralGalaxies.Core.Surface.Variety
{
    /// <summary>
    /// Deterministic k-means over standardised descriptor vectors (research 30 §8.7): the share of the largest 7 and 20
    /// clusters is meant to catch a new dominant look even when look keys differ. Over the whole vector it does not
    /// register version 4's own dominant look: the audit sample's top 7 / top 20 are 18.3 % / 45.7 % (targets: under
    /// 25 % / 45 %) although the grey cratered ball is 31.8 % of bodies, because relief and hypsometry split that look
    /// into many clusters. Over <see cref="SurfaceDescriptor.OrbitVisibleBlocks"/> only they are 31.8 % / 58.6 %, and the
    /// largest of 8 orbit-only clusters holds 24.8 %; the tool reports both for the owner's wave 0 review. Each column is
    /// standardised (z-score; constant columns drop out), then scaled by a per-column weight (by default every
    /// <see cref="SurfaceDescriptor.VectorBlocks"/> block gets equal total weight;
    /// <see cref="BlockWeights(IReadOnlyList{int}, IReadOnlyList{int})"/> can leave blocks out). Seeding is k-means++ on a
    /// fixed <see cref="Draw"/> stream; Lloyd iterations run until no point moves or <c>maxIterations</c>; ties go to the
    /// lower index; an empty cluster takes the point farthest from its centre. Sums run in point order, so the result does
    /// not depend on threads or runtime.
    /// </summary>
    public sealed class DescriptorClusters
    {
        /// <summary>The stream every committed scorecard's clusters are seeded from.</summary>
        public const ulong DefaultSeed = 0x5F3A_C1D2_0000_0040UL;
        public const int DefaultK = 64;
        public const int DefaultMaxIterations = 100;

        private DescriptorClusters(int[] assignment, int[] sizes, double[][] centres, int iterations, double inertia)
        {
            Assignment = assignment;
            Sizes = sizes;
            Centres = centres;
            Iterations = iterations;
            Inertia = inertia;
        }

        /// <summary>Cluster of each point.</summary>
        public int[] Assignment { get; }
        /// <summary>Points per cluster.</summary>
        public int[] Sizes { get; }
        /// <summary>Cluster centres in the weighted, standardised space.</summary>
        public double[][] Centres { get; }
        public int Iterations { get; }
        /// <summary>Sum of squared distances of points to their centres.</summary>
        public double Inertia { get; }

        /// <summary>Share of all points in the <paramref name="top"/> largest clusters.</summary>
        public double TopShare(int top)
        {
            var s = (int[])Sizes.Clone();
            Array.Sort(s);
            long sum = 0, all = 0;
            for (int i = 0; i < s.Length; i++)
            {
                all += s[i];
                if (i >= s.Length - top) sum += s[i];
            }
            return all > 0 ? (double)sum / all : 0;
        }

        /// <summary>Equal total weight per block: 1 / √(block length) for each column of a block.</summary>
        public static double[] BlockWeights(IReadOnlyList<int> blocks) => BlockWeights(blocks, null);

        /// <summary>
        /// <see cref="BlockWeights(IReadOnlyList{int})"/> over the blocks in <paramref name="include"/> only (all when null);
        /// columns of other blocks get weight 0 and drop out of the distances.
        /// </summary>
        public static double[] BlockWeights(IReadOnlyList<int> blocks, IReadOnlyList<int>? include)
        {
            if (blocks == null) throw new ArgumentNullException(nameof(blocks));
            var count = new Dictionary<int, int>();
            foreach (int b in blocks)
            {
                count.TryGetValue(b, out int c);
                count[b] = c + 1;
            }
            var w = new double[blocks.Count];
            for (int i = 0; i < w.Length; i++)
                w[i] = include == null || Contains(include, blocks[i]) ? 1 / DetMath.Sqrt(count[blocks[i]]) : 0;
            return w;
        }

        private static bool Contains(IReadOnlyList<int> list, int value)
        {
            foreach (int v in list)
                if (v == value) return true;
            return false;
        }

        /// <summary>
        /// Clusters <paramref name="rows"/> (one vector per body, all the same length) into <paramref name="k"/> clusters.
        /// <paramref name="parallel"/> spreads the assignment step over threads; the result is the same either way.
        /// </summary>
        public static DescriptorClusters Run(IReadOnlyList<double[]> rows, double[]? weights = null, int k = DefaultK,
            ulong seed = DefaultSeed, int maxIterations = DefaultMaxIterations, bool parallel = false)
        {
            if (rows == null) throw new ArgumentNullException(nameof(rows));
            int n = rows.Count;
            if (n == 0) throw new ArgumentException("No points.", nameof(rows));
            if (k < 1) throw new ArgumentOutOfRangeException(nameof(k));
            if (k > n) k = n;
            int d = rows[0].Length;
            if (weights != null && weights.Length != d) throw new ArgumentException("One weight per column.", nameof(weights));
            double[][] x = Standardise(rows, weights, d);

            // k-means++ seeding on a fixed stream.
            var draw = new Draw(seed);
            var centres = new double[k][];
            var nearest = new double[n];
            centres[0] = (double[])x[(int)Math.Min(n - 1, DetMath.Floor(draw.Uniform() * n))].Clone();
            for (int i = 0; i < n; i++) nearest[i] = Dist2(x[i], centres[0]);
            for (int c = 1; c < k; c++)
            {
                double total = 0;
                for (int i = 0; i < n; i++) total += nearest[i];
                int pick = n - 1;
                if (total > 0)
                {
                    double target = draw.Uniform() * total, acc = 0;
                    for (int i = 0; i < n; i++)
                    {
                        acc += nearest[i];
                        if (acc > target)
                        {
                            pick = i;
                            break;
                        }
                    }
                }
                else
                {
                    draw.Uniform(); // keep the stream in step
                    pick = c % n;
                }
                centres[c] = (double[])x[pick].Clone();
                for (int i = 0; i < n; i++)
                {
                    double e = Dist2(x[i], centres[c]);
                    if (e < nearest[i]) nearest[i] = e;
                }
            }

            var assign = new int[n];
            var dist = new double[n];
            for (int i = 0; i < n; i++) assign[i] = -1;
            int iterations = 0;
            var sizes = new int[k];
            while (true)
            {
                int changed = Assign(x, centres, assign, dist, parallel);
                iterations++;
                Array.Clear(sizes, 0, k);
                for (int i = 0; i < n; i++) sizes[assign[i]]++;
                // An empty cluster takes the point farthest from its centre (ties: lower index), one at a time.
                for (int c = 0; c < k; c++)
                {
                    if (sizes[c] > 0) continue;
                    int far = -1;
                    for (int i = 0; i < n; i++)
                        if (sizes[assign[i]] > 1 && (far < 0 || dist[i] > dist[far])) far = i;
                    if (far < 0) break;
                    sizes[assign[far]]--;
                    assign[far] = c;
                    dist[far] = 0;
                    sizes[c] = 1;
                    changed++;
                }
                Recentre(x, assign, centres, sizes, d);
                if (changed == 0 || iterations >= maxIterations) break;
            }
            double inertia = 0;
            for (int i = 0; i < n; i++) inertia += Dist2(x[i], centres[assign[i]]);
            return new DescriptorClusters(assign, sizes, centres, iterations, inertia);
        }

        /// <summary>
        /// The space the clusters work in: each column standardised (z-score over <paramref name="rows"/>; constant columns
        /// become 0) and multiplied by its weight (all 1 without <paramref name="weights"/>).
        /// </summary>
        public static double[][] Standardise(IReadOnlyList<double[]> rows, double[]? weights)
        {
            if (rows == null) throw new ArgumentNullException(nameof(rows));
            if (rows.Count == 0) return new double[0][];
            int d = rows[0].Length;
            if (weights != null && weights.Length != d) throw new ArgumentException("One weight per column.", nameof(weights));
            return Standardise(rows, weights, d);
        }

        private static double[][] Standardise(IReadOnlyList<double[]> rows, double[]? weights, int d)
        {
            int n = rows.Count;
            var mean = new double[d];
            var sd = new double[d];
            foreach (double[] r in rows)
            {
                if (r == null || r.Length != d) throw new ArgumentException("Every row must have the same length.", nameof(rows));
                for (int j = 0; j < d; j++) mean[j] += r[j];
            }
            for (int j = 0; j < d; j++) mean[j] /= n;
            foreach (double[] r in rows)
                for (int j = 0; j < d; j++)
                {
                    double e = r[j] - mean[j];
                    sd[j] += e * e;
                }
            var scale = new double[d];
            for (int j = 0; j < d; j++)
            {
                double s = DetMath.Sqrt(sd[j] / n);
                scale[j] = s > 1e-12 ? (weights != null ? weights[j] : 1) / s : 0;
            }
            var x = new double[n][];
            for (int i = 0; i < n; i++)
            {
                var v = new double[d];
                for (int j = 0; j < d; j++) v[j] = (rows[i][j] - mean[j]) * scale[j];
                x[i] = v;
            }
            return x;
        }

        private static int Assign(double[][] x, double[][] centres, int[] assign, double[] dist, bool parallel)
        {
            int n = x.Length;
            var moved = new int[n];
            void One(int i)
            {
                int best = 0;
                double bestD = Dist2(x[i], centres[0]);
                for (int c = 1; c < centres.Length; c++)
                {
                    double e = Dist2(x[i], centres[c]);
                    if (e < bestD)
                    {
                        bestD = e;
                        best = c;
                    }
                }
                moved[i] = best != assign[i] ? 1 : 0;
                assign[i] = best;
                dist[i] = bestD;
            }
            if (parallel) Parallel.For(0, n, One);
            else
                for (int i = 0; i < n; i++) One(i);
            int changed = 0;
            for (int i = 0; i < n; i++) changed += moved[i];
            return changed;
        }

        private static void Recentre(double[][] x, int[] assign, double[][] centres, int[] sizes, int d)
        {
            int k = centres.Length;
            var sum = new double[k][];
            for (int c = 0; c < k; c++) sum[c] = new double[d];
            for (int i = 0; i < x.Length; i++)
            {
                double[] s = sum[assign[i]];
                double[] v = x[i];
                for (int j = 0; j < d; j++) s[j] += v[j];
            }
            for (int c = 0; c < k; c++)
            {
                if (sizes[c] == 0) continue;
                for (int j = 0; j < d; j++) centres[c][j] = sum[c][j] / sizes[c];
            }
        }

        private static double Dist2(double[] a, double[] b)
        {
            double s = 0;
            for (int j = 0; j < a.Length; j++)
            {
                double e = a[j] - b[j];
                s += e * e;
            }
            return s;
        }
    }
}
