using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.Surface.Variety
{
    /// <summary>A star drawn by <see cref="VarietySampler"/>: galaxy seed number, sample number and its address.</summary>
    public readonly struct SampledStar
    {
        public SampledStar(int seedIndex, ulong seed, long sample, SectorCoord sector, int index)
        {
            SeedIndex = seedIndex;
            Seed = seed;
            Sample = sample;
            Sector = sector;
            Index = index;
        }

        /// <summary>Index into <see cref="VarietySampler.Seeds"/>.</summary>
        public int SeedIndex { get; }
        public ulong Seed { get; }
        /// <summary>Sample number inside the seed (0, 1, 2, ...): with the seed it fixes the draw.</summary>
        public long Sample { get; }
        public SectorCoord Sector { get; }
        public int Index { get; }
    }

    /// <summary>A mapped solid body of a sampled system.</summary>
    public sealed class VarietyBody
    {
        internal VarietyBody(KspBodySpec ksp, BodyData body, SurfaceSpec surface, CloudLook? cloud)
        {
            Ksp = ksp;
            Body = body;
            Surface = surface;
            Cloud = cloud;
        }

        public KspBodySpec Ksp { get; }
        public BodyData Body { get; }
        public SurfaceSpec Surface { get; }
        /// <summary>The body's cloud layer (<see cref="CloudLook.For(Ksp.KspBodySpec)"/>), or null.</summary>
        public CloudLook? Cloud { get; }
    }

    /// <summary>A sampled system, generated and mapped as the plugin maps it, with its mapped solid bodies in mapped order.</summary>
    public sealed class VarietySystem
    {
        internal VarietySystem(SampledStar star, StarSystemData system, MaterializeSpec mapped, IReadOnlyList<VarietyBody> bodies)
        {
            Star = star;
            System = system;
            Mapped = mapped;
            Bodies = bodies;
        }

        public SampledStar Star { get; }
        public StarSystemData System { get; }
        public MaterializeSpec Mapped { get; }
        public IReadOnlyList<VarietyBody> Bodies { get; }
    }

    /// <summary>
    /// The variety audit's sample (2026-12-09, research 30 §8.7): stars drawn about uniformly per star across the whole
    /// galaxy, over four galaxy seeds. A sector is chosen with probability proportional to its expected star count
    /// (<see cref="SectorGenerator.ExpectedStarCountQ16"/>, summed per (x, y) column as <c>GoldenCheck --census</c> walks
    /// them), then a star index uniformly inside it; a fixed SplitMix64 stream per (seed, sample number) makes each draw
    /// reproducible. Sample <c>k</c> of a seed never depends on any other sample, so a smaller sample is a prefix of a
    /// larger one: <see cref="ReducedSystemsPerSeed"/> ⊂ <see cref="AuditSystemsPerSeed"/> ⊂ <see cref="MillionSystemsPerSeed"/>.
    /// <para>Measurement only: never called by generation. Frozen with the v4 scorecard; changing the draw changes every
    /// committed scorecard.</para>
    /// </summary>
    public sealed class VarietySampler
    {
        /// <summary>The audit's four galaxy seeds: the default ("Kerbal") seed and three more.</summary>
        public static readonly IReadOnlyList<ulong> Seeds = Array.AsReadOnly(new[]
        {
            0x92678FBC1719A9CBUL,
            0x3C6EF372FE94F82BUL,
            0xA54FF53A5F1D36F1UL,
            0x510E527FADE682D1UL,
        });

        /// <summary>The reduced regression sample: 1,000 systems, about 3,400 solid bodies.</summary>
        public const int ReducedSystemsPerSeed = 250;
        /// <summary>The 2026-12-09 audit's sample: 20,000 systems, 67,454 solid bodies at surface version 4.</summary>
        public const int AuditSystemsPerSeed = 5_000;
        /// <summary>The 1 M-body sample: 297,000 systems, about a million solid bodies.</summary>
        public const int MillionSystemsPerSeed = 74_250;

        private readonly GalaxyParameters _p;
        private readonly SectorGenerator[] _sectors;
        private readonly RegionMap[] _regions;
        private readonly long _radius;
        private readonly int _width;
        /// <summary>Q16 expected stars, prefix over (x, y) columns in x-major order.</summary>
        private readonly long[] _prefix;

        /// <summary>
        /// A sampler over <see cref="GalaxyParameters.Default"/>. Builds the column table: about 3.5 million columns and
        /// 600 million sectors, about 4 s on one core; <paramref name="parallel"/> spreads the columns over threads (the
        /// table is the same either way, since every column is summed alone and the prefix in a fixed order).
        /// </summary>
        public VarietySampler(bool parallel = true) : this(GalaxyParameters.Default, parallel) { }

        public VarietySampler(GalaxyParameters parameters, bool parallel = true)
        {
            _p = parameters ?? throw new ArgumentNullException(nameof(parameters));
            _sectors = new SectorGenerator[Seeds.Count];
            _regions = new RegionMap[Seeds.Count];
            for (int i = 0; i < _sectors.Length; i++)
            {
                _sectors[i] = new SectorGenerator(Seeds[i], parameters);
                _regions[i] = new RegionMap(Seeds[i], parameters);
            }
            _radius = parameters.MaxRadiusLy / parameters.SectorSizeLy + 2;
            _width = (int)(2 * _radius + 1);
            var arms = new SpiralArms(parameters);
            var column = new long[(long)_width * _width];
            long radius = _radius;
            int width = _width;
            void Row(int ix)
            {
                long x = ix - radius;
                for (int iy = 0; iy < width; iy++) column[(long)ix * width + iy] = ColumnExpectedStarsQ16(parameters, arms, x, iy - radius);
            }
            if (parallel) Parallel.For(0, width, Row);
            else
                for (int ix = 0; ix < width; ix++) Row(ix);
            _prefix = new long[column.LongLength + 1];
            for (long c = 0; c < column.LongLength; c++) _prefix[c + 1] = _prefix[c] + column[c];
        }

        public GalaxyParameters Parameters => _p;

        /// <summary>Expected stars of the whole galaxy, Q16 (the sum the draw is uniform over).</summary>
        public long TotalQ16 => _prefix[_prefix.Length - 1];

        /// <summary>Expected stars of the whole galaxy.</summary>
        public double ExpectedStars => TotalQ16 / 65536.0;

        /// <summary>The sector generator of seed <paramref name="seedIndex"/>.</summary>
        public SectorGenerator Sectors(int seedIndex) => _sectors[seedIndex];

        /// <summary>Star <paramref name="sample"/> of seed <paramref name="seedIndex"/>, drawn about uniformly from every star.</summary>
        public SampledStar DrawStar(int seedIndex, long sample)
        {
            if (seedIndex < 0 || seedIndex >= _sectors.Length) throw new ArgumentOutOfRangeException(nameof(seedIndex));
            SectorGenerator gen = _sectors[seedIndex];
            long total = TotalQ16;
            ulong s = 0xC0FFEE00UL ^ ((ulong)seedIndex << 48) ^ (ulong)sample * 0x9E3779B97F4A7C15UL;
            while (true)
            {
                double u = Unit(ref s) * total;
                long target = (long)u;
                int lo = 0, hi = _prefix.Length - 1; // the last column whose prefix is <= target
                while (hi - lo > 1)
                {
                    int mid = (lo + hi) >> 1;
                    if (_prefix[mid] <= target) lo = mid;
                    else hi = mid;
                }
                long offset = target - _prefix[lo];
                long x = lo / _width - _radius, y = lo % _width - _radius;
                bool retry = false;
                for (int side = 0; side < 2 && !retry; side++)
                    for (long z = side == 0 ? 0 : -1; ; z += side == 0 ? 1 : -1)
                    {
                        var sc = new SectorCoord(x, y, z);
                        long e = gen.ExpectedStarCountQ16(sc);
                        if (e == 0) break;
                        if (offset < e)
                        {
                            int n = gen.StarCount(sc); // a sector's count, to pick the index; the system comes from the resolver
                            if (n == 0)
                            {
                                retry = true; // a sector whose jittered count rounds to no star: draw again
                                break;
                            }
                            int idx = (int)Math.Min(n - 1, Math.Floor((double)offset / e * n));
                            return new SampledStar(seedIndex, gen.Seed, sample, sc, idx);
                        }
                        offset -= e;
                    }
            }
        }

        /// <summary>
        /// Draws star <paramref name="sample"/> of seed <paramref name="seedIndex"/>, generates its system and maps it with
        /// <paramref name="mapper"/> (the audit maps with <see cref="ScaleProfile.Stock"/> and <see cref="PoolLimits.Default"/>,
        /// as the galaxy map does). Thread-safe when each thread passes its own or a shared stateless generator and mapper.
        /// </summary>
        public VarietySystem Build(int seedIndex, long sample, SystemGenerator systems, KspMapper mapper)
        {
            if (systems == null) throw new ArgumentNullException(nameof(systems));
            if (mapper == null) throw new ArgumentNullException(nameof(mapper));
            SampledStar star = DrawStar(seedIndex, sample);
            // Through the resolver (deep-sky plan DS9), as every star lookup goes; a drawn index is always a generated star.
            var id = new Vbid(star.Seed, star.Sector, star.Index);
            if (!GalaxyObjects.TrySystem(_sectors[seedIndex], systems, _regions[seedIndex], id, out StarSystemData? sys) || sys == null)
                throw new InvalidOperationException("Drawn star " + id + " has no generated system.");
            MaterializeSpec mapped = mapper.Map(sys);
            var bodies = new List<VarietyBody>();
            foreach (KspBodySpec ks in mapped.Bodies)
            {
                SurfaceSpec? surface = ks.Appearance?.Surface;
                if (surface == null) continue;
                BodyData? body = Find(sys, ks.Id);
                if (body == null) continue;
                bodies.Add(new VarietyBody(ks, body, surface, CloudLook.For(ks)));
            }
            return new VarietySystem(star, sys, mapped, bodies.AsReadOnly());
        }

        private static BodyData? Find(StarSystemData sys, Vbid id)
        {
            foreach (BodyData p in sys.Planets)
            {
                if (p.Id.Equals(id)) return p;
                foreach (BodyData m in p.Moons)
                    if (m.Id.Equals(id)) return m;
            }
            return null;
        }

        /// <summary>
        /// Σ over z of <see cref="SectorGenerator.ExpectedStarCountQ16"/> for column (x, y), walked from z = 0 up and from
        /// z = −1 down until a sector expects no star, as <c>GoldenCheck --census</c> walks it. The sector formula is repeated
        /// here with the column's radial and spiral-arm factors computed once (the arm factor dominates the cost); the
        /// integer steps are the same, so the sum is exact. <c>VarietySamplerTests</c> checks it against the sector walk.
        /// </summary>
        internal static long ColumnExpectedStarsQ16(GalaxyParameters p, SpiralArms arms, long x, long y)
        {
            long limit = p.MaxRadiusLy / p.SectorSizeLy + 2;
            if (x > limit || x < -limit || y > limit || y < -limit) return 0;
            long half = p.SectorSizeLy / 2;
            long cx = x * p.SectorSizeLy + half;
            long cy = y * p.SectorSizeLy + half;
            if (Math.Abs(cx) > p.MaxRadiusLy || Math.Abs(cy) > p.MaxRadiusLy) return 0;
            long radiusLy = (long)FixedMath.ISqrt((ulong)(cx * cx + cy * cy));
            if (radiusLy > p.MaxRadiusLy) return 0;
            long radialQ30 = FixedMath.ExpNegQ30((radiusLy << 16) / p.DiscScaleLengthLy);
            long micro = (p.CentralMicroStarsPerSector * (radialQ30 >> 10)) >> 20;
            long armQ16 = (long)DetMath.Floor(arms.DensityFactor(cx, cy) * 65536 + 0.5);
            // Sector z sits at height |z·S + S/2|: z = 0, 1, 2 ... and z = −1, −2, −3 ... pass the same heights in the same
            // order, so while the z limit lies beyond the height cut-off both halves of the walk are equal.
            bool symmetric = 16L * p.DiscScaleHeightLy / p.SectorSizeLy + 2 < limit && p.SectorSizeLy % 2 == 0;
            long sum = 0;
            for (int side = 0; side < (symmetric ? 1 : 2); side++)
                for (long z = side == 0 ? 0 : -1; ; z += side == 0 ? 1 : -1)
                {
                    if (z > limit || z < -limit) break;
                    long heightLy = Math.Abs(z * p.SectorSizeLy + half);
                    if (heightLy > 16L * p.DiscScaleHeightLy) break;
                    long verticalQ30 = FixedMath.ExpNegQ30((heightLy << 16) / p.DiscScaleHeightLy);
                    long m = (micro * (verticalQ30 >> 10)) >> 20;
                    m = (m * armQ16) >> 16;
                    long e = (m << 16) / 1_000_000;
                    if (e == 0) break;
                    sum += e;
                }
            return symmetric ? 2 * sum : sum;
        }

        private static ulong SplitMix(ref ulong s)
        {
            ulong z = s += 0x9E3779B97F4A7C15UL;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }

        private static double Unit(ref ulong s) => (SplitMix(ref s) >> 11) * (1.0 / 9007199254740992.0);
    }
}
