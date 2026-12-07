using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using ProceduralGalaxies.Core.DeepSky;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Systems;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.SmallBodies;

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
            yield return "# mapperVersion " + KspMapper.Version.ToString(CultureInfo.InvariantCulture) + ": seed star systemDigest kspSpecDigest planets moons issues";
            foreach (var (sys, spec) in SystemsForSurfaces())
            {
                int moons = 0;
                foreach (var p in sys.Planets) moons += p.Moons.Count;
                yield return sys.Star.Id.Seed.ToString("X16", CultureInfo.InvariantCulture) + " " + sys.Star.Id + " " +
                             SystemDigest.Of(sys).ToString("X16", CultureInfo.InvariantCulture) + " " +
                             SystemDigest.Of(spec).ToString("X16", CultureInfo.InvariantCulture) + " " +
                             sys.Planets.Count.ToString(CultureInfo.InvariantCulture) + " " +
                             moons.ToString(CultureInfo.InvariantCulture) + " " +
                             spec.Issues.Count.ToString(CultureInfo.InvariantCulture);
            }
        }

        private static readonly Lazy<List<(StarSystemData, MaterializeSpec)>> Pinned = new Lazy<List<(StarSystemData, MaterializeSpec)>>(() =>
        {
            var list = new List<(StarSystemData, MaterializeSpec)>();
            var systems = new SystemGenerator(GalaxyParameters.Default);
            var mapper = new KspMapper(ScaleProfile.Stock, PoolLimits.Default);
            foreach (ulong seed in Seeds)
            {
                var gen = new SectorGenerator(seed, GalaxyParameters.Default);
                foreach (var (sector, first, count) in SystemCases)
                    for (int i = first; i < first + count; i++)
                    {
                        StarSystemData sys = systems.Generate(gen.GenerateStar(sector, i));
                        list.Add((sys, mapper.Map(sys)));
                    }
            }
            return list;
        });

        /// <summary>The pinned systems (seeds × <see cref="SystemCases"/>) with their KSP mapping, generated once.</summary>
        public static IReadOnlyList<(StarSystemData System, MaterializeSpec Spec)> SystemsForSurfaces() => Pinned.Value;

        /// <summary>Surfaces of every solid body in the pinned systems: one digest per system (terrain rules version in the header).</summary>
        public static IEnumerable<string> SurfaceLines()
        {
            yield return "# surfaceVersion " + SurfaceGenerator.Version.ToString(CultureInfo.InvariantCulture) +
                         ": star surfaceDigest solidBodies";
            foreach (var (sys, spec) in SystemsForSurfaces())
            {
                ulong h = 0x5355_5246_5359_5301UL;
                int n = 0;
                foreach (var (_, surface) in SurfaceDigest.Surfaces(spec))
                {
                    h = AddressHash.Combine(h, SurfaceDigest.Of(surface));
                    n++;
                }
                yield return sys.Star.Id + " " + h.ToString("X16", CultureInfo.InvariantCulture) + " " + n.ToString(CultureInfo.InvariantCulture);
            }
        }

        /// <summary>Named asteroids and comets of the golden systems, plus the first spawnable objects of each.</summary>
        public static IEnumerable<string> SmallBodyLines()
        {
            yield return "# seed star catalogDigest asteroids comets spawnDigest";
            var systems = new SystemGenerator(GalaxyParameters.Default);
            var small = new SmallBodyGenerator();
            foreach (ulong seed in Seeds)
            {
                var gen = new SectorGenerator(seed, GalaxyParameters.Default);
                foreach (var (sector, first, count) in SystemCases)
                {
                    for (int i = first; i < first + count; i++)
                    {
                        StarSystemData sys = systems.Generate(gen.GenerateStar(sector, i));
                        SmallBodyCatalog cat = small.Catalog(sys);
                        ulong spawn = 0x5350_4157_4E00_0000UL;
                        for (int k = 0; k < 8; k++)
                        {
                            spawn = AddressHash.Combine(spawn, SystemDigest.Of(small.SpaceObject(sys, k, comet: false)));
                            spawn = AddressHash.Combine(spawn, SystemDigest.Of(small.SpaceObject(sys, k, comet: true)));
                        }
                        yield return seed.ToString("X16", CultureInfo.InvariantCulture) + " " + sys.Star.Id + " " +
                                     SystemDigest.Of(cat).ToString("X16", CultureInfo.InvariantCulture) + " " +
                                     cat.Asteroids.Count.ToString(CultureInfo.InvariantCulture) + " " +
                                     cat.Comets.Count.ToString(CultureInfo.InvariantCulture) + " " +
                                     spawn.ToString("X16", CultureInfo.InvariantCulture);
                    }
                }
            }
        }

        /// <summary>Blocks of sectors (centre, half-width) whose nebulae, remnants and clusters are pinned.</summary>
        private static readonly (SectorCoord centre, int half)[] DeepSkyBlocks =
        {
            (new SectorCoord(420, 0, 0), 3),
            (new SectorCoord(100, -50, 3), 2),
            (new SectorCoord(-300, 200, -10), 2),
        };

        /// <summary>Nebulae, remnants and clusters of the golden blocks, and each galaxy's globular clusters.</summary>
        public static IEnumerable<string> DeepSkyLines()
        {
            yield return "# seed blockCentre halfWidth deepSkyCount digest (GC: every globular cluster)";
            foreach (ulong seed in Seeds)
            {
                var gen = new DeepSkyGenerator(seed, GalaxyParameters.Default);
                foreach (var (c, half) in DeepSkyBlocks)
                {
                    var objects = new List<DeepSkyObject>();
                    for (int x = -half; x <= half; x++)
                        for (int y = -half; y <= half; y++)
                            for (int z = -half; z <= half; z++)
                                objects.AddRange(gen.Generate(new SectorCoord(c.X + x, c.Y + y, c.Z + z)));
                    yield return seed.ToString("X16", CultureInfo.InvariantCulture) + " " + c + " " +
                                 half.ToString(CultureInfo.InvariantCulture) + " " +
                                 objects.Count.ToString(CultureInfo.InvariantCulture) + " " +
                                 SystemDigest.Of(objects).ToString("X16", CultureInfo.InvariantCulture);
                }
                yield return seed.ToString("X16", CultureInfo.InvariantCulture) + " GC " +
                             gen.GlobularClusters.Count.ToString(CultureInfo.InvariantCulture) + " " +
                             SystemDigest.Of(gen.GlobularClusters).ToString("X16", CultureInfo.InvariantCulture);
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
            string.Join("\n", SurfaceLines()) + "\n" +
            string.Join("\n", SmallBodyLines()) + "\n" +
            string.Join("\n", DeepSkyLines()) + "\n";
    }
}
