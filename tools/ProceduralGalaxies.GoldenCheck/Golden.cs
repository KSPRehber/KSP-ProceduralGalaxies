using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Systems;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Terrain;

namespace ProceduralGalaxies.GoldenCheck
{
    /// <summary>Golden cases and their digest lines. Shared by the CLI and the unit tests.</summary>
    public static class Golden
    {
        public static readonly ulong[] Seeds = { 0UL, 1UL, 0xDEADBEEFUL, 0x0123456789ABCDEFUL };

        public static readonly SectorCoord[] Sectors =
        {
            new SectorCoord(0, 0, 0),
            new SectorCoord(-1, -1, -1),
            new SectorCoord(420, 0, 0),      // ~27 000 ly out: solar neighbourhood density
            new SectorCoord(100, -50, 3),
            new SectorCoord(-300, 200, -10),
            new SectorCoord(0, 0, 40),       // far above the disc
            new SectorCoord(2000, 0, 0),     // outside the galaxy: empty
        };

        public static IEnumerable<string> Lines()
        {
            yield return "# generatorVersion " + GeneratorVersion.Current.ToString(CultureInfo.InvariantCulture);
            foreach (string text in new[] { "Kerbal", "Jebediah's Galaxy", "42" })
            {
                GalaxySeed.TryParse(text, out ulong textSeed);
                yield return "# text seed \"" + text + "\" = " + GalaxySeed.Format(textSeed);
            }
            yield return "# seed sector starCount digest";
            foreach (ulong seed in Seeds)
            {
                var gen = new SectorGenerator(seed, GalaxyParameters.Default);
                foreach (SectorCoord sector in Sectors)
                {
                    IReadOnlyList<StarRecord> stars = gen.Generate(sector);
                    yield return seed.ToString("X16", CultureInfo.InvariantCulture) + " " + sector + " " +
                                 stars.Count.ToString(CultureInfo.InvariantCulture) + " " +
                                 Digest(stars).ToString("X16", CultureInfo.InvariantCulture);
                }
            }
        }

        /// <summary>Stars whose whole system (and KSP mapping) is pinned: (sector, first index, count).</summary>
        private static readonly (SectorCoord sector, int first, int count)[] SystemCases =
        {
            (new SectorCoord(420, 0, 0), 0, 40),
            (new SectorCoord(100, -50, 3), 0, 20),
            (new SectorCoord(0, 0, 0), 1000, 10),
        };

        public static IEnumerable<string> SystemLines()
        {
            yield return "# seed star systemDigest kspSpecDigest planets moons issues";
            var systems = new SystemGenerator(GalaxyParameters.Default);
            var mapper = new KspMapper(ScaleProfile.Stock, PoolLimits.Default);
            foreach (ulong seed in Seeds)
            {
                var gen = new SectorGenerator(seed, GalaxyParameters.Default);
                foreach (var (sector, first, count) in SystemCases)
                {
                    for (int i = first; i < first + count; i++)
                    {
                        StarSystemData sys = systems.Generate(gen.GenerateStar(sector, i));
                        MaterializeSpec spec = mapper.Map(sys);
                        int moons = 0;
                        foreach (var p in sys.Planets) moons += p.Moons.Count;
                        yield return seed.ToString("X16", CultureInfo.InvariantCulture) + " " + sys.Star.Id + " " +
                                     SystemDigest.Of(sys).ToString("X16", CultureInfo.InvariantCulture) + " " +
                                     SystemDigest.Of(spec).ToString("X16", CultureInfo.InvariantCulture) + " " +
                                     sys.Planets.Count.ToString(CultureInfo.InvariantCulture) + " " +
                                     moons.ToString(CultureInfo.InvariantCulture) + " " +
                                     spec.Issues.Count.ToString(CultureInfo.InvariantCulture);
                    }
                }
            }
        }

        /// <summary>
        /// Terrain heights of every solid body the mapper keeps in the first golden systems, at 64 fixed directions.
        /// Physics reads these heights, so they must match bit for bit on every runtime.
        /// </summary>
        public static IEnumerable<string> TerrainLines()
        {
            yield return "# seed body style terrainDigest";
            var systems = new SystemGenerator(GalaxyParameters.Default);
            var mapper = new KspMapper(ScaleProfile.Stock, PoolLimits.Default);
            foreach (ulong seed in new[] { Seeds[0], Seeds[2] })
            {
                var gen = new SectorGenerator(seed, GalaxyParameters.Default);
                for (int i = 0; i < 6; i++)
                {
                    StarSystemData sys = systems.Generate(gen.GenerateStar(SystemCases[0].sector, i));
                    MaterializeSpec spec = mapper.Map(sys);
                    foreach (BodyData body in sys.Planets)
                        foreach (BodyData b in new[] { body }.Concat(body.Moons))
                        {
                            KspBodySpec? k = spec.Bodies.FirstOrDefault(x => x.Id.Equals(b.Id));
                            TerrainModel? t = k == null ? null : TerrainModel.For(b, k.RadiusM);
                            if (t == null) continue;
                            ulong h = 0x5445_5252_4149_4E01UL;
                            h = AddressHash.Combine(h, BitConverter.DoubleToInt64Bits(t.MinHeightM));
                            h = AddressHash.Combine(h, BitConverter.DoubleToInt64Bits(t.MaxHeightM));
                            for (int p = 0; p < 64; p++)
                            {
                                var (x, y, z) = TerrainModel.Fibonacci(p, 64);
                                h = AddressHash.Combine(h, BitConverter.DoubleToInt64Bits(t.Height(x, y, z)));
                            }
                            yield return seed.ToString("X16", CultureInfo.InvariantCulture) + " " + b.Id + " " + t.Style + " " +
                                         h.ToString("X16", CultureInfo.InvariantCulture);
                        }
                }
            }
        }

        public static ulong Digest(IReadOnlyList<StarRecord> stars)
        {
            ulong h = 0x5052_4F43_4741_4C58UL;
            foreach (StarRecord s in stars)
            {
                h = AddressHash.Combine(h, (long)s.LocalMilliLyX);
                h = AddressHash.Combine(h, (long)s.LocalMilliLyY);
                h = AddressHash.Combine(h, (long)s.LocalMilliLyZ);
                h = AddressHash.Combine(h, s.MassMicroSolar);
                h = AddressHash.Combine(h, (long)s.SpectralClass);
                h = AddressHash.Combine(h, s.SystemSeed);
                foreach (char c in s.Id.ToString()) h = AddressHash.Combine(h, (ulong)c);
            }
            return h;
        }

        public static IEnumerable<string> RegionLines()
        {
            yield return "# seed sector region";
            foreach (ulong seed in Seeds)
            {
                var map = new RegionMap(seed, GalaxyParameters.Default);
                for (int i = 0; i < 24; i++)
                {
                    // A spiral walk through the disc, plus the fixed golden sectors.
                    long r = 40 + i * 30;
                    var s = new SectorCoord(r * ((i % 4) - 1) / 2, r * (((i + 1) % 4) - 1) / 2, i % 7 == 0 ? 50 : 0);
                    yield return seed.ToString("X16", CultureInfo.InvariantCulture) + " " + s + " " + map.Classify(s).FullName;
                }
                foreach (SectorCoord s in Sectors)
                    yield return seed.ToString("X16", CultureInfo.InvariantCulture) + " " + s + " " + map.Classify(s).FullName;
            }
        }

        public static string Render() =>
            string.Join("\n", Lines()) + "\n" + string.Join("\n", SystemLines()) + "\n" + string.Join("\n", RegionLines()) + "\n" +
            string.Join("\n", TerrainLines()) + "\n";
    }
}
