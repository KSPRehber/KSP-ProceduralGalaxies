using System;
using System.Diagnostics;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Swap
{
    /// <summary>
    /// Picks generated systems that fit the M1 pool (one ProxyStar, one planet, no companion body) from the save's own
    /// galaxy, scanning stars sector by sector near the Sun's galactocentric radius. Deterministic for a seed.
    /// </summary>
    public static class TestSystems
    {
        /// <summary>What a dev test wants in the system it materializes (any combination).</summary>
        [Flags]
        public enum Want
        {
            AnyPlanet = 0,
            Giant = 1,
            Moons = 2,
            Ocean = 4,
            Companion = 8,
            MoonWithAir = 16,
        }

        // About 8.3 kpc from the centre in the disc plane, with 64 ly sectors.
        private const long StartSectorX = 417;
        private const int SectorsToScan = 32;
        private const int MaxSystemsTried = 20000;

        /// <summary>
        /// First system, scanning outward from the start sector, that has a planet, has everything in
        /// <paramref name="want"/>, maps without Invalid issues, and whose star is neither <paramref name="exclude"/> nor
        /// <paramref name="alsoExclude"/> (the other slot group's system). Null if none in the scan range.
        /// </summary>
        public static MaterializeSpec Find(ulong seed, int densityPerMille, Vbid exclude, Want want = Want.AnyPlanet, Vbid alsoExclude = null)
        {
            var sw = Stopwatch.StartNew();
            var parameters = new GalaxyParameters(densityPerMille: densityPerMille);
            var sectors = new SectorGenerator(seed, parameters);
            var systems = new SystemGenerator(parameters);
            var mapper = new KspMapper(ScaleProfile.Stock, Pool.PoolLayout.Limits);
            var quick = new KspMapper(ScaleProfile.Stock, Pool.PoolLayout.Limits, appearance: false); // screening only

            int tried = 0;
            for (int i = 0; i < SectorsToScan && tried < MaxSystemsTried; i++)
            {
                var sector = new SectorCoord(StartSectorX + i, 0, 0);
                int count = sectors.StarCount(sector);
                for (int s = 0; s < count && tried < MaxSystemsTried; s++)
                {
                    StarRecord star = sectors.GenerateStar(sector, s);
                    if (star.Id.Equals(exclude) || star.Id.Equals(alsoExclude)) continue;
                    tried++;
                    StarSystemData system = systems.Generate(star);
                    if (!Fits(quick.Map(system), want)) continue;
                    MaterializeSpec spec = mapper.Map(system);
                    if (!Fits(spec, want)) continue;
                    Log.Info("Test system " + star.Id + " '" + spec.Source.DisplayName + "' found after " + tried + " systems in " +
                             sw.ElapsedMilliseconds + " ms (" + spec.Issues.Count + " mapper issues)");
                    foreach (MaterializeIssue issue in spec.Issues) Log.Info("  mapper: " + issue);
                    return spec;
                }
            }
            Log.Error("No system with a planet and " + want + " found in " + tried + " systems (" + sw.ElapsedMilliseconds + " ms)");
            return null;
        }

        private static bool Fits(MaterializeSpec spec, Want want)
        {
            bool planet = false, giant = false, moons = false, ocean = false, companion = false, airMoon = false;
            foreach (MaterializeIssue i in spec.Issues)
                if (i.Severity == IssueSeverity.Invalid) return false;
            foreach (KspBodySpec b in spec.Bodies)
            {
                switch (b.Role)
                {
                    case KspBodyRole.Planet:
                        planet = true;
                        giant |= !b.HasSolidSurface;
                        ocean |= b.BodyKind == BodyKind.Ocean && (b.Appearance == null || b.Appearance.Surface?.HasOcean == true);
                        break;
                    case KspBodyRole.Moon:
                        moons = true;
                        airMoon |= b.Atmosphere != null;
                        break;
                    case KspBodyRole.CompanionStar: companion = true; break;
                }
            }
            return planet && (!want.HasFlag(Want.Giant) || giant) && (!want.HasFlag(Want.Moons) || moons) && (!want.HasFlag(Want.Ocean) || ocean) &&
                   (!want.HasFlag(Want.Companion) || companion) && (!want.HasFlag(Want.MoonWithAir) || airMoon);
        }

        /// <summary>Regenerates the spec of a system from its star VBID with today's rules.</summary>
        public static MaterializeSpec Regenerate(Vbid star, int densityPerMille) => Regenerate(star, densityPerMille, SystemPin.Current);

        /// <summary>
        /// Regenerates the spec of a system from its star VBID with the terrain and mapping rules of <paramref name="pin"/> (see
        /// <see cref="Persistence.SurfacePins"/>: the rules its parked vessels were parked on). A recorded pin may name a version
        /// this build cannot run (a save from a newer build): that part is generated with today's rules.
        /// </summary>
        public static MaterializeSpec Regenerate(Vbid star, int densityPerMille, SystemPin pin)
        {
            pin = pin.OrCurrent();
            var parameters = new GalaxyParameters(densityPerMille: densityPerMille);
            var sectors = new SectorGenerator(star.Seed, parameters);
            // Generated stars and the galactic centre alike through the shared resolver (deep-sky plan DS9), each with its own
            // pool limits (the centre's 5e13 m SOI, DS11). A VBID the galaxy does not hold maps as its sector's generator makes
            // it, as before (old saves, density changes).
            StarSystemData system;
            if (!GalaxyObjects.TrySystem(sectors, new SystemGenerator(parameters), new RegionMap(star.Seed, parameters), star, out system) || system == null)
                system = new SystemGenerator(parameters).Generate(sectors.GenerateStar(star.Sector, star.StarIndex));
            return pin.Mapper(ScaleProfile.Stock, GalaxyObjects.PoolFor(star, Pool.PoolLayout.Limits)).Map(system);
        }
    }
}
