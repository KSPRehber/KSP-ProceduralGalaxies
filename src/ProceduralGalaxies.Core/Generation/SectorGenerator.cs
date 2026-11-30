using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Model;

namespace ProceduralGalaxies.Core.Generation
{
    /// <summary>
    /// Generates the stars of one sector from (seed, sector) alone. Pure and thread-safe:
    /// call it from any background thread. Every star's attributes come from its own
    /// address hash, so star N is the same no matter how many stars the sector has.
    /// </summary>
    public sealed class SectorGenerator
    {
        private readonly ulong _seed;
        private readonly GalaxyParameters _p;
        private readonly SpiralArms _arms;

        public SectorGenerator(ulong seed, GalaxyParameters parameters)
        {
            _seed = seed;
            _p = parameters ?? throw new ArgumentNullException(nameof(parameters));
            _arms = new SpiralArms(parameters);
        }

        public ulong Seed => _seed;
        public GalaxyParameters Parameters => _p;

        /// <summary>Expected star count of a sector, in Q16 fixed point.</summary>
        public long ExpectedStarCountQ16(SectorCoord sector)
        {
            long limit = _p.MaxRadiusLy / _p.SectorSizeLy + 2;
            if (OutOfRange(sector.X, limit) || OutOfRange(sector.Y, limit) || OutOfRange(sector.Z, limit)) return 0;

            long half = _p.SectorSizeLy / 2;
            long cx = sector.X * _p.SectorSizeLy + half;
            long cy = sector.Y * _p.SectorSizeLy + half;
            long cz = sector.Z * _p.SectorSizeLy + half;

            // Reject far sectors before squaring, so huge coordinates cannot overflow.
            if (Math.Abs(cx) > _p.MaxRadiusLy || Math.Abs(cy) > _p.MaxRadiusLy) return 0;
            long heightLy = Math.Abs(cz);
            if (heightLy > 16L * _p.DiscScaleHeightLy) return 0; // exp(-16) is below table resolution

            long radiusLy = (long)FixedMath.ISqrt((ulong)(cx * cx + cy * cy));
            if (radiusLy > _p.MaxRadiusLy) return 0;

            long radialQ30 = FixedMath.ExpNegQ30((radiusLy << 16) / _p.DiscScaleLengthLy);
            long verticalQ30 = FixedMath.ExpNegQ30((heightLy << 16) / _p.DiscScaleHeightLy);

            // Micro-stars per sector at the plane centre (bounded by GalaxyParameters).
            long micro = _p.CentralMicroStarsPerSector;
            // micro * radial * vertical with the factors in Q20; every product stays below 2^63
            // because micro <= 4e12 and a Q20 factor <= 2^20.
            micro = (micro * (radialQ30 >> 10)) >> 20;
            micro = (micro * (verticalQ30 >> 10)) >> 20;
            // Spiral arms: deterministic DetMath factor, quantised to Q16 before it touches the integer count.
            long armQ16 = (long)DetMath.Floor(_arms.DensityFactor(cx, cy) * 65536 + 0.5);
            micro = (micro * armQ16) >> 16;
            return (micro << 16) / 1_000_000;
        }

        /// <summary>Actual star count: expected count jittered by ±25 % and stochastically rounded.</summary>
        public int StarCount(SectorCoord sector)
        {
            long expectedQ16 = ExpectedStarCountQ16(sector);
            if (expectedQ16 <= 0) return 0;

            ulong h = SectorHash(sector, HashStream.SectorStarCount);
            long jitterQ16 = 49_152 + (long)(AddressHash.High32(h) & 0x7FFF); // [0.75, 1.25) in Q16
            long countQ16 = (expectedQ16 * jitterQ16) >> 16;

            long whole = countQ16 >> 16;
            long frac = countQ16 & 0xFFFF;
            ulong r = SectorHash(sector, HashStream.SectorStarCountRounding);
            if ((long)(AddressHash.High32(r) & 0xFFFF) < frac) whole++;

            return (int)Math.Min(whole, _p.MaxStarsPerSector);
        }

        public IReadOnlyList<StarRecord> Generate(SectorCoord sector)
        {
            int count = StarCount(sector);
            var stars = new List<StarRecord>(count);
            for (int i = 0; i < count; i++) stars.Add(GenerateStar(sector, i));
            return stars;
        }

        /// <summary>Generates one star without generating the rest of its sector.</summary>
        public StarRecord GenerateStar(SectorCoord sector, int index)
        {
            if (index < 0) throw new ArgumentOutOfRangeException(nameof(index));
            ulong starHash = AddressHash.Combine(SectorBase(sector), (ulong)index);
            uint extentMilliLy = (uint)_p.SectorSizeLy * 1000u;

            int x = (int)BoundedFrom(AddressHash.Combine(starHash, (ulong)HashStream.StarPositionX), extentMilliLy);
            int y = (int)BoundedFrom(AddressHash.Combine(starHash, (ulong)HashStream.StarPositionY), extentMilliLy);
            int z = (int)BoundedFrom(AddressHash.Combine(starHash, (ulong)HashStream.StarPositionZ), extentMilliLy);

            long mass = Imf.SampleMicroSolar(AddressHash.High32(AddressHash.Combine(starHash, (ulong)HashStream.StarMass)));
            ulong systemSeed = AddressHash.Combine(starHash, (ulong)HashStream.StarSystemSeed);

            return new StarRecord(new Vbid(_seed, sector, index), x, y, z, mass, Imf.Classify(mass), systemSeed);
        }

        private static bool OutOfRange(long v, long limit) => v > limit || v < -limit;

        private ulong SectorBase(SectorCoord s)
        {
            ulong h = SplitMix64.Mix(_seed ^ (ulong)GeneratorVersion.Current);
            h = AddressHash.Combine(h, s.X);
            h = AddressHash.Combine(h, s.Y);
            return AddressHash.Combine(h, s.Z);
        }

        private ulong SectorHash(SectorCoord s, HashStream stream) => AddressHash.Combine(SectorBase(s), ~(ulong)stream);

        /// <summary>Maps a hash to [0, bound) with the multiply-shift method (no modulo bias worth caring about for bound &lt; 2^32).</summary>
        private static uint BoundedFrom(ulong h, uint bound) => (uint)(((ulong)AddressHash.High32(h) * bound) >> 32);
    }
}
