using System;

namespace ProceduralGalaxies.Core.Determinism
{
    /// <summary>
    /// Deterministic random draws for one generated entity, on top of <see cref="Pcg32"/>.
    /// Draw order inside an entity is part of the determinism contract: append new draws, never reorder.
    /// </summary>
    public struct Draw
    {
        private Pcg32 _rng;

        public Draw(ulong entityHash) => _rng = new Pcg32(entityHash, entityHash >> 17 ^ 0x5DEECE66DUL);

        /// <summary>Uniform in [0, 1) with 53 random bits.</summary>
        public double Uniform()
        {
            ulong hi = _rng.NextUInt();
            ulong lo = _rng.NextUInt();
            return ((hi << 21) ^ (lo >> 11)) * (1.0 / 9007199254740992.0); // / 2^53
        }

        public double Range(double min, double max) => min + (max - min) * Uniform();

        /// <summary>Log-uniform between two positive bounds.</summary>
        public double LogRange(double min, double max) => min * DetMath.Exp(DetMath.Log(max / min) * Uniform());

        /// <summary>Integer in [min, max].</summary>
        public int Int(int min, int max)
        {
            if (max < min) throw new ArgumentOutOfRangeException(nameof(max));
            return min + (int)_rng.NextBounded((uint)(max - min + 1));
        }

        /// <summary>True with probability p.</summary>
        public bool Chance(double p) => Uniform() < p;

        /// <summary>Approximately standard normal (Irwin-Hall sum of 12 uniforms; tails cut at ±6).</summary>
        public double Normal()
        {
            double sum = 0;
            for (int i = 0; i < 12; i++) sum += Uniform();
            return sum - 6;
        }

        public double Normal(double mean, double sigma) => mean + sigma * Normal();

        /// <summary>Rayleigh-distributed value with scale sigma.</summary>
        public double Rayleigh(double sigma)
        {
            double u = 1 - Uniform(); // (0, 1]
            return sigma * DetMath.Sqrt(-2 * DetMath.Log(u));
        }
    }
}
