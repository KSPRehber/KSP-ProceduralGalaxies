namespace ProceduralGalaxies.Core.Determinism
{
    /// <summary>
    /// PCG32 (XSH-RR 64/32) by Melissa O'Neill, matching the reference pcg32_random_r.
    /// Use for sequences inside one entity (e.g. the planets of one star) after seeding it
    /// from an address hash; never share one instance across entities.
    /// </summary>
    public struct Pcg32
    {
        private const ulong Multiplier = 6364136223846793005UL;

        private ulong _state;
        private readonly ulong _inc;

        public Pcg32(ulong initState, ulong initSeq)
        {
            _state = 0;
            _inc = (initSeq << 1) | 1UL;
            NextUInt();
            _state += initState;
            NextUInt();
        }

        public uint NextUInt()
        {
            ulong old = _state;
            _state = unchecked(old * Multiplier + _inc);
            uint xorShifted = (uint)(((old >> 18) ^ old) >> 27);
            int rot = (int)(old >> 59);
            return (xorShifted >> rot) | (xorShifted << ((-rot) & 31));
        }

        /// <summary>Unbiased integer in [0, bound) (Lemire-style rejection as in pcg32_boundedrand_r).</summary>
        public uint NextBounded(uint bound)
        {
            if (bound == 0) return 0;
            uint threshold = (uint)(-(int)bound) % bound;
            while (true)
            {
                uint r = NextUInt();
                if (r >= threshold) return r % bound;
            }
        }
    }
}
