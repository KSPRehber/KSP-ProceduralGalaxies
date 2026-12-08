using System;
using System.Linq;
using ProceduralGalaxies.Core.Astro;
using ProceduralGalaxies.Core.Browse;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Sky;
using ProceduralGalaxies.Core.Systems;
using ProceduralGalaxies.Core.Tests.Browse;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Systems
{
    /// <summary>The galactic centre's supermassive black hole (docs/deep-sky-plan.md step 8, Core).</summary>
    public class GalacticCentreTests
    {
        private const ulong Seed = BrowseFixture.Seed;
        private static readonly GalaxyParameters P = BrowseFixture.P;
        private static readonly SectorGenerator Gen = BrowseFixture.Gen;
        private static readonly RegionMap Regions = BrowseFixture.Regions;

        private static void Near(double expected, double actual, double relative) =>
            Assert.True(Math.Abs(actual - expected) <= relative * Math.Abs(expected), $"expected {expected:R}, got {actual:R}");

        // --- Identity ---------------------------------------------------------------------------------

        [Fact]
        public void Address_RoundTripsAndIsReserved()
        {
            Vbid id = GalacticCentre.Id(Seed);
            Assert.Equal("G0000000000C0FFEE/S0.0.0/2147483646", id.ToString());
            Assert.True(Vbid.TryParse(id.ToString(), out Vbid? back));
            Assert.Equal(id, back);
            Assert.True(GalacticCentre.IsCentre(id));
            Assert.True(GalacticCentre.IsCentre(GalacticCentre.S2Id(Seed)));
            Assert.False(HomeSystem.IsHome(id));
            Assert.False(GalacticCentre.IsCentre(HomeSystem.Id(Seed)));
            Assert.True(GalaxyObjects.IsReservedIndex(GalacticCentre.StarIndex));
            Assert.True(GalaxyObjects.IsReservedIndex(HomeSystem.StarIndex));
        }

        [Fact]
        public void Address_NeverCollidesWithGeneratedStars()
        {
            // No sector can hold a star at a reserved index, and the centre's own sector holds far fewer.
            Assert.True(P.MaxStarsPerSector < GalaxyObjects.FirstReservedIndex);
            int count = Gen.StarCount(GalacticCentre.Sector);
            Assert.InRange(count, 1, P.MaxStarsPerSector);
            Assert.False(GalaxyObjects.IsReservedIndex(count - 1));

            Assert.Equal(GalaxyObjectKind.Centre, GalaxyObjects.KindOf(Gen, GalacticCentre.Id(Seed)));
            Assert.Equal(GalaxyObjectKind.Home, GalaxyObjects.KindOf(Gen, HomeSystem.Id(Seed)));
            Assert.Equal(GalaxyObjectKind.Generated, GalaxyObjects.KindOf(Gen, new Vbid(Seed, GalacticCentre.Sector, count - 1)));
            Assert.Equal(GalaxyObjectKind.Unknown, GalaxyObjects.KindOf(Gen, new Vbid(Seed, GalacticCentre.Sector, count)));
            Assert.Equal(GalaxyObjectKind.Unknown, GalaxyObjects.KindOf(Gen, new Vbid(Seed, GalacticCentre.Sector, int.MaxValue - 2)));
            Assert.Equal(GalaxyObjectKind.Unknown, GalaxyObjects.KindOf(Gen, GalacticCentre.Id(Seed + 1)));
            Assert.Equal(GalaxyObjectKind.Unknown, GalaxyObjects.KindOf(Gen, null));
        }

        [Fact]
        public void NameAndPosition()
        {
            Assert.Equal(Regions.CoreName + " A*", GalacticCentre.Name(Regions));
            Assert.Equal(RegionKind.Core, Regions.Classify(GalacticCentre.Sector).Kind);
            var (x, y, z) = GalacticCentre.Position().Galactocentric(P);
            Assert.Equal(0.0, x);
            Assert.Equal(0.0, y);
            Assert.Equal(0.0, z);
            Assert.Equal(GalacticCentre.Position(), GalaxyPosition.Of(GalacticCentre.Record(Seed)));
        }

        // --- The resolver -----------------------------------------------------------------------------

        [Fact]
        public void Resolver_ServesGeneratedStarsHomeAndCentre()
        {
            var systems = new SystemGenerator(P);
            var star = new Vbid(Seed, BrowseFixture.Outer, 3);

            Assert.True(GalaxyObjects.TryStar(Gen, star, out StarRecord? rec));
            Assert.Equal(Gen.GenerateStar(BrowseFixture.Outer, 3).SystemSeed, rec!.SystemSeed);
            Assert.True(GalaxyObjects.TryStar(Gen, GalacticCentre.Id(Seed), out StarRecord? centre));
            Assert.Equal(GalacticCentre.Id(Seed), centre!.Id);
            Assert.False(GalaxyObjects.TryStar(Gen, HomeSystem.Id(Seed), out _));
            Assert.False(GalaxyObjects.TryStar(Gen, new Vbid(Seed, BrowseFixture.Outer, Gen.StarCount(BrowseFixture.Outer)), out _));

            Assert.True(GalaxyObjects.TryPosition(Gen, star.Child(2), out GalaxyPosition pos));
            Assert.Equal(GalaxyPosition.Of(rec), pos);
            Assert.True(GalaxyObjects.TryPosition(Gen, HomeSystem.Id(Seed), out GalaxyPosition home));
            Assert.Equal(HomeSystem.Position(P), home);
            Assert.True(GalaxyObjects.TryPosition(Gen, GalacticCentre.Id(Seed), out GalaxyPosition c));
            Assert.Equal(GalacticCentre.Position(), c);

            Assert.True(GalaxyObjects.TrySystem(Gen, systems, Regions, star, out StarSystemData? sys));
            Assert.Equal(systems.Generate(rec).Planets.Count, sys!.Planets.Count);
            Assert.True(GalaxyObjects.TrySystem(Gen, systems, Regions, GalacticCentre.Id(Seed), out StarSystemData? csys));
            Assert.Equal(StarKind.BlackHole, csys!.Primary.Kind);
            Assert.False(GalaxyObjects.TrySystem(Gen, systems, Regions, HomeSystem.Id(Seed), out _));
        }

        [Fact]
        public void PoolFor_ChangesOnlyTheCentre()
        {
            Assert.Same(PoolLimits.Default, GalaxyObjects.PoolFor(new Vbid(Seed, BrowseFixture.Outer, 3), PoolLimits.Default));
            Assert.Same(PoolLimits.Default, GalaxyObjects.PoolFor(HomeSystem.Id(Seed), PoolLimits.Default));
            PoolLimits c = GalaxyObjects.PoolFor(GalacticCentre.Id(Seed), PoolLimits.Default);
            Assert.Equal(GalacticCentre.SphereOfInfluenceM, c.ProxySphereOfInfluenceM);
            Assert.Equal(PoolLimits.Default.MaxPlanets, c.MaxPlanets);
            Assert.Equal(PoolLimits.Default.MaxMoons, c.MaxMoons);
            Assert.Equal(PoolLimits.Default.MaxCompanions, c.MaxCompanions);
        }

        // --- The system in real units -----------------------------------------------------------------

        [Fact]
        public void BlackHole_MatchesHandComputedValues()
        {
            // r_s = 2GM/c² for 4.15e6 Msun: 2 × 6.6743e-11 × 4.15e6 × 1.98847e30 / 2.99792458e8² = 1.22563e10 m.
            Near(1.22563e10, GalacticCentre.HorizonRadiusM, 1e-5);
            StarSystemData sys = GalacticCentre.System(Seed, Regions);
            Assert.Equal(StarKind.BlackHole, sys.Primary.Kind);
            Assert.Equal(4.15e6, sys.Primary.MassSolar);
            Assert.Equal(0.0, sys.Primary.LuminositySolar);
            Near(GalacticCentre.HorizonRadiusM, sys.Primary.RadiusSolar * Units.SolarRadius, 1e-12);
            Assert.Empty(sys.Planets);
            Assert.Empty(sys.Belts);
            Assert.Equal(GalacticCentre.Name(Regions), sys.DisplayName);
        }

        [Fact]
        public void S2_MatchesHandComputedValues()
        {
            StarSystemData sys = GalacticCentre.System(Seed, Regions);
            CompanionData s2 = sys.Companion!;
            Assert.Equal(CompanionLayout.Orbiting, s2.Layout);

            // Main sequence at 6.6 Myr: L = 1.4 · 14^3.5 · (1 + 0.4 · t / t_MS), R = 14^0.57, T from Stefan-Boltzmann.
            double tMs = 10 * Math.Pow(14, -2.5);
            double l = 1.4 * Math.Pow(14, 3.5) * (1 + 0.4 * 0.0066 / tMs);
            double r = Math.Pow(14, 0.57);
            Assert.Equal(StarKind.MainSequence, s2.Physics.Kind);
            Near(l, s2.Physics.LuminositySolar, 1e-9);
            Near(r, s2.Physics.RadiusSolar, 1e-9);
            Near(5772 * Math.Pow(l / (r * r), 0.25), s2.Physics.TemperatureK, 1e-9);

            // Kepler: a³ = G (M + m) P² / 4π², with P = 16.046 Julian years.
            double period = 16.046 * 3.15576e7;
            double a = Math.Pow(Units.G * (4.15e6 + 14) * Units.SolarMass * period * period / (4 * Math.PI * Math.PI), 1.0 / 3);
            Near(a, s2.Orbit.SemiMajorAxisM, 1e-9);
            Assert.InRange(s2.Orbit.SemiMajorAxisM / Units.AU, 1015, 1030);
            Assert.Equal(0.884649, s2.Orbit.Eccentricity);
            Assert.InRange(s2.Orbit.PeriapsisM / Units.AU, 115, 121);              // about 118 AU (real: about 120 AU)
            Assert.True(s2.Orbit.PeriapsisM > 1000 * GalacticCentre.HorizonRadiusM); // well outside the horizon
        }

        // --- Mapping to KSP ---------------------------------------------------------------------------

        private static MaterializeSpec MapCentre(PoolLimits? pool = null)
        {
            StarSystemData sys = GalacticCentre.System(Seed, Regions);
            return new KspMapper(ScaleProfile.Stock, pool ?? GalaxyObjects.PoolFor(sys.Star.Id, PoolLimits.Default)).Map(sys);
        }

        [Fact]
        public void Mapping_FitsItsSphereOfInfluence_WithNoIssues()
        {
            MaterializeSpec spec = MapCentre();
            Assert.Empty(spec.Issues);
            Assert.Equal(2, spec.Bodies.Count);
            KspBodySpec star = spec.Bodies[0], s2 = spec.Bodies[1];
            Assert.Equal(KspBodyRole.Star, star.Role);
            Assert.Equal(KspBodyRole.CompanionStar, s2.Role);
            Assert.Equal(GalacticCentre.S2Id(Seed), s2.Id);

            // GM / 113 (4.874e24 m³/s², about 4.2 million Kerbols); radius = horizon × 0.376 (4.608e9 m).
            Near(Units.G * 4.15e6 * Units.SolarMass / 113, star.GravParameter, 1e-12);
            Near(GalacticCentre.HorizonRadiusM * 0.376, star.RadiusM, 1e-9);
            Assert.InRange(star.RadiusM, 4.60e9, 4.62e9);
            Assert.Equal(5e13, star.SphereOfInfluenceM);
            Assert.Equal(StarKind.BlackHole, star.Star!.Kind);

            // S2: the orbit scaled ×0.0909, so the period scales by √(0.0909³ × 113).
            double realPeriod = GalacticCentre.S2PeriodYears * Units.Year;
            Near(realPeriod * Math.Sqrt(Math.Pow(0.0909, 3) * 113), s2.Orbit!.PeriodS, 1e-9);
            Near(GalacticCentre.S2Orbit().SemiMajorAxisM * 0.0909, s2.Orbit.SemiMajorAxisM, 1e-12);
            Assert.True(s2.Orbit.ApoapsisM + s2.SphereOfInfluenceM <= 0.9 * GalacticCentre.SphereOfInfluenceM);
            Assert.True(s2.Orbit.PeriapsisM - s2.SphereOfInfluenceM >= 3 * star.RadiusM);
        }

        [Fact]
        public void Mapping_WithTheUsualSphereOfInfluence_DropsS2()
        {
            // Why the centre needs its exception: inside 4e12 m S2's orbit does not fit.
            MaterializeSpec spec = MapCentre(PoolLimits.Default);
            Assert.Single(spec.Bodies);
            Assert.Contains(spec.Issues, i => i.Severity == IssueSeverity.Dropped && i.Id.Equals(GalacticCentre.S2Id(Seed)));
        }

        [Fact]
        public void Light_ComesFromS2_WithinTheExpectedRange()
        {
            MaterializeSpec spec = MapCentre();
            KspBodySpec? source = SystemLight.Source(spec);
            Assert.NotNull(source);
            Assert.Equal(KspBodyRole.CompanionStar, source!.Role);
            Assert.True(SystemLight.FromCompanion(spec));

            // At the black hole, S2's light relative to Kerbin's sunlight is L · (13.6 Gm / d)² with d in KSP metres.
            double l = spec.Source.Companion!.Physics.LuminositySolar;
            double pe = source.Orbit!.PeriapsisM, ap = source.Orbit.ApoapsisM;
            double atPe = SystemLight.RelativeToKerbin(source, spec.Profile, pe);
            double atAp = SystemLight.RelativeToKerbin(source, spec.Profile, ap);
            Near(l * Math.Pow(KspMapper.ReferenceDistanceM / pe, 2), atPe, 1e-9);
            Near(l * Math.Pow(KspMapper.ReferenceDistanceM / ap, 2), atAp, 1e-9);
            Assert.InRange(atPe, 1.0, 1.5);
            Assert.InRange(atAp, 0.003, 0.006);
        }

        [Fact]
        public void Light_ComesFromThePrimary_ForAGeneratedSystem()
        {
            var systems = new SystemGenerator(P);
            StarSystemData sys = systems.Generate(Gen.GenerateStar(BrowseFixture.Outer, 3));
            MaterializeSpec spec = new KspMapper(ScaleProfile.Stock, PoolLimits.Default).Map(sys);
            if (sys.Primary.LuminositySolar > 0)
            {
                Assert.Equal(KspBodyRole.Star, SystemLight.Source(spec)!.Role);
                Assert.False(SystemLight.FromCompanion(spec));
            }
        }

        // --- Lists, search and detail -----------------------------------------------------------------

        private static StarListSnapshot List(StarListQuery q) =>
            StarListSnapshot.Build(new[] { BrowseFixture.Sector(BrowseFixture.Dense), SectorStars.ForCentre(Gen, Regions) }, q, BrowseEdits.Empty,
                BrowseFixture.OriginAt(BrowseFixture.Sector(BrowseFixture.Dense), 0), GalacticOrbitModel.Default, 0);

        [Fact]
        public void List_ShowsTheCentreBesideItsSector()
        {
            SectorStars dense = BrowseFixture.Sector(BrowseFixture.Dense);
            StarListSnapshot all = List(StarListQuery.Default);
            Assert.Equal(dense.Count + 1, all.Count);
            int at = all.IndexOf(GalacticCentre.Id(Seed));
            Assert.True(at >= 0);
            StarRow row = all.GetRow(at);
            Assert.Equal(GalacticCentre.Name(Regions), row.DisplayName);
            Assert.StartsWith("Black hole", row.SubLine);
            Assert.Equal(0, all.IndexOf(all.IdAt(0)));
            Assert.True(all.IndexOf(new Vbid(Seed, BrowseFixture.Dense, 5)) >= 0); // generated rows still found

            // Sorting by name, mass and class keeps every row.
            foreach (StarSortKey key in new[] { StarSortKey.Name, StarSortKey.Mass, StarSortKey.Class })
                Assert.Equal(dense.Count + 1, List(new StarListQuery(sort: key)).Count);
        }

        [Fact]
        public void Search_FindsTheCentre_ByNameVbidAndIndex()
        {
            Vbid id = GalacticCentre.Id(Seed);
            foreach (string text in new[] { Regions.CoreName + " A", "a*", "S0.0.0/2147483646", "#2147483646" })
            {
                StarListSnapshot hit = List(new StarListQuery(search: text));
                Assert.True(hit.IndexOf(id) >= 0, text);
            }
            // A class filter hides it: it has no spectral class.
            Assert.Equal(-1, List(new StarListQuery(classes: SpectralClassSet.Of(SpectralClass.O))).IndexOf(id));
        }

        [Fact]
        public void Detail_ShowsBlackHoleBadge_AndNoFormedAs()
        {
            StarSystemData sys = GalacticCentre.System(Seed, Regions);
            StarDetail d = StarDetail.Build(GalacticCentre.Record(Seed), sys, BrowseEdits.Empty, P, GalacticOrbitModel.Default, Regions);
            Assert.Equal("Black hole", d.Badges[0].Text);
            Assert.Equal(GalacticCentre.Name(Regions), d.Title);
            Assert.DoesNotContain(d.Sections.SelectMany(s => s.Fields), f => f.Label == "Formed as");
        }
    }
}
