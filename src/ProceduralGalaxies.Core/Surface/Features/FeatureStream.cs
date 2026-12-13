using System;
using ProceduralGalaxies.Core.Determinism;

namespace ProceduralGalaxies.Core.Surface.Features
{
    /// <summary>
    /// A feature's own random numbers (plan SFD4): one stream per body and SF number (<see cref="FeatureStreams.Params"/>),
    /// so adding a feature, or a draw to one feature, never reshuffles another feature's draws. Draw in a fixed order and
    /// append new draws at the end, as everywhere in generation (<c>docs/determinism.md</c> rule 3). Only
    /// <see cref="DetMath"/> is used, so every runtime draws the same values. A mutable struct: pass it by <c>ref</c>.
    /// </summary>
    public struct FeatureStream
    {
        private Draw _draw;
        private ulong _seeds;

        /// <summary>A stream on <paramref name="hash"/> (selection makes these; tests may too).</summary>
        public FeatureStream(ulong hash)
        {
            Hash = hash;
            _draw = new Draw(hash);
            _seeds = 0;
        }

        /// <summary>The hash the stream was made from.</summary>
        public ulong Hash { get; }

        /// <summary>Uniform in [0, 1).</summary>
        public double Uniform() => _draw.Uniform();

        public double Range(double min, double max) => _draw.Range(min, max);

        /// <summary>Log-uniform between two positive bounds.</summary>
        public double LogRange(double min, double max) => _draw.LogRange(min, max);

        /// <summary>Integer in [min, max].</summary>
        public int Int(int min, int max) => _draw.Int(min, max);

        /// <summary>True with probability <paramref name="p"/>.</summary>
        public bool Chance(double p) => _draw.Chance(p);

        /// <summary>Approximately standard normal (Irwin-Hall, tails cut at ±6).</summary>
        public double Normal() => _draw.Normal();

        public double Normal(double mean, double sigma) => _draw.Normal(mean, sigma);

        /// <summary>
        /// A size from a power law p(x) ∝ x^−<paramref name="exponent"/> on [<paramref name="min"/>, <paramref name="max"/>]
        /// (signature sizes, research 30 §8.3: truly huge heroes are rare). Exponent 1 is log-uniform.
        /// </summary>
        public double PowerLaw(double min, double max, double exponent)
        {
            if (!(min > 0) || !(max >= min)) throw new ArgumentOutOfRangeException(nameof(min));
            double u = _draw.Uniform();
            if (Math.Abs(exponent - 1) < 1e-12) return min * DetMath.Exp(DetMath.Log(max / min) * u);
            double k = 1 - exponent;
            double a = DetMath.Pow(min, k), b = DetMath.Pow(max, k);
            return DetMath.Pow(a + (b - a) * u, 1 / k);
        }

        /// <summary>A uniformly distributed unit vector (two draws).</summary>
        public void UnitVector(out double x, out double y, out double z)
        {
            double zz = 2 * _draw.Uniform() - 1;
            double phi = 2 * Math.PI * _draw.Uniform();
            double r = DetMath.Sqrt(Math.Max(0, 1 - zz * zz));
            x = r * DetMath.Cos(phi);
            y = r * DetMath.Sin(phi);
            z = zz;
        }

        /// <summary>An index drawn with probability proportional to <paramref name="weights"/> (one draw; zero weights never win).</summary>
        public int Pick(params double[] weights)
        {
            if (weights == null || weights.Length == 0) throw new ArgumentException("no weights", nameof(weights));
            double total = 0;
            foreach (double w in weights)
            {
                if (!(w >= 0) || double.IsInfinity(w)) throw new ArgumentException("weights must be finite and non-negative", nameof(weights));
                total += w;
            }
            if (!(total > 0)) throw new ArgumentException("weights sum to zero", nameof(weights));
            double u = _draw.Uniform() * total;
            int last = 0;
            for (int i = 0; i < weights.Length; i++)
            {
                if (weights[i] <= 0) continue;
                last = i;
                if (u < weights[i]) return i;
                u -= weights[i];
            }
            return last;
        }

        /// <summary>
        /// A 64-bit seed for noise or placement the feature's terms do later (no draw: the seeds are a counter hashed onto
        /// the stream, so asking for one never shifts the uniform draws).
        /// </summary>
        public ulong NextSeed() => AddressHash.Combine(AddressHash.Combine(Hash, FeatureStreams.SeedTag), ++_seeds);
    }
}
