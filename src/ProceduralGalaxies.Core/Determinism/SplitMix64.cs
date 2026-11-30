namespace ProceduralGalaxies.Core.Determinism
{
    /// <summary>
    /// SplitMix64 (Steele, Lea, Flood 2014; reference implementation by Sebastiano Vigna).
    /// Integer-only, so identical on every CPU and runtime. Used as the mixing function
    /// for all address hashing.
    /// </summary>
    public struct SplitMix64
    {
        public const ulong Gamma = 0x9E3779B97F4A7C15UL;

        private ulong _state;

        public SplitMix64(ulong seed) => _state = seed;

        public ulong Next()
        {
            _state += Gamma;
            return Mix(_state);
        }

        /// <summary>The SplitMix64 finalizer (a bijection on 64-bit values).</summary>
        public static ulong Mix(ulong z)
        {
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }
    }
}
