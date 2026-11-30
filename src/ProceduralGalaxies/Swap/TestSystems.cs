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
        /// <summary>The M1 pool (layout v1): one solid planet slot (a Duna clone), no giant, ocean or moon slot.</summary>
        public static readonly PoolLimits M1Limits = new PoolLimits(maxGiantPlanets: 0, maxSolidPlanets: 1, maxOceanPlanets: 0, maxMoons: 0,
                                                                    maxCompanions: 1, proxySphereOfInfluenceM: Pool.PoolLayout.ProxySphereOfInfluenceM);

        // About 8.3 kpc from the centre in the disc plane, with 64 ly sectors.
        private const long StartSectorX = 417;
        private const int SectorsToScan = 32;
        private const int MaxSystemsTried = 20000;

        /// <summary>First suitable system whose star is not <paramref name="exclude"/>; null if none in the scan range.</summary>
        public static MaterializeSpec Find(ulong seed, int densityPerMille, Vbid exclude)
        {
            var sw = Stopwatch.StartNew();
            var parameters = new GalaxyParameters(densityPerMille: densityPerMille);
            var sectors = new SectorGenerator(seed, parameters);
            var systems = new SystemGenerator(parameters);
            var mapper = new KspMapper(ScaleProfile.Stock, M1Limits);

            int tried = 0;
            for (int i = 0; i < SectorsToScan && tried < MaxSystemsTried; i++)
            {
                var sector = new SectorCoord(StartSectorX + i, 0, 0);
                int count = sectors.StarCount(sector);
                for (int s = 0; s < count && tried < MaxSystemsTried; s++)
                {
                    StarRecord star = sectors.GenerateStar(sector, s);
                    if (exclude != null && star.Id.Equals(exclude)) continue;
                    tried++;
                    MaterializeSpec spec = mapper.Map(systems.Generate(star));
                    if (!Fits(spec)) continue;
                    Log.Info("Test system " + star.Id + " '" + spec.Source.DisplayName + "' found after " + tried + " systems in " +
                             sw.ElapsedMilliseconds + " ms (" + spec.Issues.Count + " mapper issues)");
                    foreach (MaterializeIssue issue in spec.Issues) Log.Info("  mapper: " + issue);
                    return spec;
                }
            }
            Log.Error("No system with a planet found in " + tried + " systems (" + sw.ElapsedMilliseconds + " ms)");
            return null;
        }

        private static bool Fits(MaterializeSpec spec)
        {
            bool planet = false;
            foreach (KspBodySpec b in spec.Bodies)
            {
                if (b.Role == KspBodyRole.CompanionStar || b.Role == KspBodyRole.Moon) return false;
                if (b.Role == KspBodyRole.Planet) planet = true;
            }
            return planet;
        }

        /// <summary>Regenerates the spec of a system from its star VBID (diagnostics: compare with the stored values).</summary>
        public static MaterializeSpec Regenerate(Vbid star, int densityPerMille)
        {
            var parameters = new GalaxyParameters(densityPerMille: densityPerMille);
            StarRecord record = new SectorGenerator(star.Seed, parameters).GenerateStar(star.Sector, star.StarIndex);
            return new KspMapper(ScaleProfile.Stock, M1Limits).Map(new SystemGenerator(parameters).Generate(record));
        }
    }
}
