namespace ProceduralGalaxies.Core.Determinism
{
    /// <summary>
    /// Hashes a hierarchical address (seed, sector, star index, attribute stream...) to 64 bits.
    /// Every generated attribute draws from its own stream, so adding a new attribute or
    /// changing how one is derived never reshuffles the others.
    /// </summary>
    public static class AddressHash
    {
        public static ulong Combine(ulong h, ulong value) =>
            SplitMix64.Mix(unchecked(h + SplitMix64.Gamma + SplitMix64.Mix(value)));

        public static ulong Combine(ulong h, long value) => Combine(h, unchecked((ulong)value));

        public static ulong Of(ulong seed, ulong a) => Combine(SplitMix64.Mix(seed), a);

        public static ulong Of(ulong seed, ulong a, ulong b) => Combine(Of(seed, a), b);

        public static ulong Of(ulong seed, ulong a, ulong b, ulong c) => Combine(Of(seed, a, b), c);

        /// <summary>Top 32 bits, which are the best-mixed.</summary>
        public static uint High32(ulong h) => (uint)(h >> 32);
    }
}
