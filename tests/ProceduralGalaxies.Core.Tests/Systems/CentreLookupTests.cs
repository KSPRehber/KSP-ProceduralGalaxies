using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using ProceduralGalaxies.Core.Browse;
using ProceduralGalaxies.Core.Flight;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Sky;
using ProceduralGalaxies.Core.Systems;
using ProceduralGalaxies.Core.Tests.Browse;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Systems
{
    /// <summary>
    /// Deep-sky plan step 8, plugin part: every lookup path the plugin and Core use handles the galactic centre (DS9), and no
    /// new lookup bypasses the resolver (the source scan at the end).
    /// </summary>
    public class CentreLookupTests
    {
        private const ulong Seed = BrowseFixture.Seed;
        private static readonly GalaxyParameters P = BrowseFixture.P;
        private static readonly SectorGenerator Gen = BrowseFixture.Gen;
        private static readonly RegionMap Regions = BrowseFixture.Regions;
        private static readonly SystemGenerator Systems = new SystemGenerator(P);

        private static Vbid Centre => GalacticCentre.Id(Seed);
        private static Vbid Generated => new Vbid(Seed, BrowseFixture.Outer, 3);

        [Fact]
        public void EveryResolverPath_HandlesTheCentre()
        {
            Assert.True(GalaxyObjects.TryStar(Gen, Centre, out StarRecord? star));
            Assert.NotNull(star);
            Assert.Equal(Centre, star!.Id);
            Assert.True(GalaxyObjects.TryPosition(Gen, Centre, out GalaxyPosition at));
            Assert.Equal(GalacticCentre.Position(), at);
            Assert.Equal(GalacticCentre.Position(), GalaxyObjects.PositionOf(Gen, Centre));
            Assert.Equal(GalacticCentre.Position(), GalaxyPosition.Of(star));
            Assert.True(GalaxyObjects.TrySystem(Gen, Systems, Regions, Centre, out StarSystemData? sys));
            Assert.NotNull(sys);
            Assert.Equal(Centre, sys!.Star.Id);
            Assert.NotNull(sys.Companion); // S2
            Assert.Equal(GalacticCentre.SphereOfInfluenceM, GalaxyObjects.PoolFor(Centre, PoolLimits.Default).ProxySphereOfInfluenceM);
            Assert.Equal(GalacticCentre.SphereOfInfluenceM, GalaxyObjects.SphereOfInfluenceM(Centre));
            Assert.Equal(GalacticCentre.Name(Regions), GalaxyObjects.CatalogName(star, Regions));
            Assert.EndsWith(" A*", GalaxyObjects.CatalogName(star, Regions));
            Assert.Equal("Supermassive black hole", GalaxyObjects.KindText(star));
            // S2's address resolves to the centre's star and system, as a generated body's resolves to its star.
            Assert.True(GalaxyObjects.TryStar(Gen, GalacticCentre.S2Id(Seed), out StarRecord? viaS2));
            Assert.Equal(Centre, viaS2!.Id);
        }

        [Fact]
        public void EveryResolverPath_LeavesGeneratedStarsAndHomeAsTheyWere()
        {
            StarRecord g = Gen.GenerateStar(Generated.Sector, Generated.StarIndex);
            Assert.True(GalaxyObjects.TryStar(Gen, Generated, out StarRecord? star));
            Assert.Equal(g.Id, star!.Id);
            Assert.Equal(GalaxyPosition.Of(g), GalaxyObjects.PositionOf(Gen, Generated));
            Assert.True(GalaxyObjects.TrySystem(Gen, Systems, Regions, Generated, out StarSystemData? sys));
            Assert.Equal(Systems.Generate(g).DisplayName, sys!.DisplayName);
            Assert.Same(PoolLimits.Default, GalaxyObjects.PoolFor(Generated, PoolLimits.Default));
            Assert.Equal(FlightConstants.StarSoiM, GalaxyObjects.SphereOfInfluenceM(Generated));
            Assert.Equal(g.CatalogName, GalaxyObjects.CatalogName(g, Regions));
            Assert.Equal(g.SpectralClass + " star", GalaxyObjects.KindText(g));

            Assert.Equal(HomeSystem.Position(P), GalaxyObjects.PositionOf(Gen, HomeSystem.Id(Seed)));
            Assert.Equal(FlightConstants.KerbolSoiM, GalaxyObjects.SphereOfInfluenceM(HomeSystem.Id(Seed)));

            // A VBID the galaxy does not hold (another density's star in an old save) still gets its sector generator's
            // position, as every lookup gave before the resolver: nothing that worked before throws now.
            int count = Gen.StarCount(BrowseFixture.Outer);
            var beyond = new Vbid(Seed, BrowseFixture.Outer, count + 2);
            Assert.False(GalaxyObjects.TryPosition(Gen, beyond, out _));
            Assert.Equal(GalaxyPosition.Of(Gen.GenerateStar(beyond.Sector, beyond.StarIndex)), GalaxyObjects.PositionOf(Gen, beyond));
            // Special systems sit where they sit whatever the generator's seed.
            var other = new SectorGenerator(Seed + 1, P);
            Assert.Equal(GalacticCentre.Position(), GalaxyObjects.PositionOf(other, Centre));
        }

        [Fact]
        public void Favorites_ListTheCentreAndS2()
        {
            var edits = BrowseFixture.Edits((Centre, null, true), (GalacticCentre.S2Id(Seed), null, true), (HomeSystem.Id(Seed), null, true));
            var origin = BrowseOrigin.AtStar(Gen.GenerateStar(Generated.Sector, Generated.StarIndex), P);
            FavoritesView all = FavoritesView.Build(edits, Gen, Systems, FavoriteKindFilter.All, FavoriteSort.Name, origin, GalacticOrbitModel.Default, 0);
            Assert.Equal(3, all.SavedCount);
            Assert.Equal(1, all.HiddenCount); // home is stock Kerbol, not a listed star
            var rows = all.Groups.SelectMany(gr => gr.Rows).ToList();
            FavoriteRow centre = rows.Single(r => r.Id.Equals(Centre));
            Assert.Equal(GalacticCentre.Name(Regions), centre.Name);
            Assert.StartsWith("Black hole" + BrowseFormat.Dot, centre.SubLine);
            FavoriteRow s2 = rows.Single(r => r.Id.Equals(GalacticCentre.S2Id(Seed)));
            Assert.StartsWith("Companion star" + BrowseFormat.Dot, s2.SubLine);
            Assert.Equal(GalacticCentre.Sector, centre.Sector);
            double expected = GalaxyPosition.Of(Gen.GenerateStar(Generated.Sector, Generated.StarIndex)).DistanceLy(GalacticCentre.Position(), P);
            Assert.Equal(expected, centre.DistanceLy, 6);

            FavoritesView starsOnly = FavoritesView.Build(edits, Gen, null, FavoriteKindFilter.Stars, FavoriteSort.Name, origin, GalacticOrbitModel.Default, 0);
            Assert.Equal(1, starsOnly.VisibleCount);
            Assert.Equal(GalacticCentre.Name(Regions), starsOnly.Groups.Single().Rows.Single().Name);
        }

        [Fact]
        public void SoiCheck_KnowsTheCentresSphere()
        {
            // FD20: SOIs meet when the distance is under the sum. At real spacing generated stars never meet (positions are
            // stored to 0.001 ly, 9.46e12 m, more than 2 × 4e12 m); the centre's 5e13 m sphere is the one to watch.
            var at = GalacticCentre.Position();
            var near = new GalaxyPosition(GalacticCentre.Sector, 0.001, 0, 0);
            var far = new GalaxyPosition(GalacticCentre.Sector, 0.01, 0, 0);
            var a = new Vbid(Seed, GalacticCentre.Sector, 0);
            var b = new Vbid(Seed, GalacticCentre.Sector, 1);

            Assert.Equal(GalacticCentre.SphereOfInfluenceM, ShownStar.Of(Centre, at).SphereOfInfluenceM);
            Assert.Equal(FlightConstants.StarSoiM, ShownStar.Of(a, at).SphereOfInfluenceM);

            List<SoiConflict> withCentre = SoiSafety.Conflicts(P, new[] { ShownStar.Of(Centre, at), ShownStar.Of(a, near) });
            SoiConflict c = Assert.Single(withCentre);
            Assert.Equal(GalacticCentre.SphereOfInfluenceM + FlightConstants.StarSoiM, c.A.SphereOfInfluenceM + c.B.SphereOfInfluenceM);
            Assert.Contains("spheres of influence would overlap", c.Reason("X A*", "Y"));
            Assert.Empty(SoiSafety.Conflicts(P, new[] { ShownStar.Of(a, at), ShownStar.Of(b, near) }));
            Assert.Empty(SoiSafety.Conflicts(P, new[] { ShownStar.Of(Centre, at), ShownStar.Of(a, far) }));
            Assert.Empty(SoiSafety.Conflicts(P, new[] { ShownStar.Of(Centre, at), ShownStar.Of(HomeSystem.Id(Seed), HomeSystem.Position(P)) }));
        }

        [Fact]
        public void SystemLight_FromTheStoredBodies_IsS2()
        {
            Assert.True(GalaxyObjects.TrySystem(Gen, Systems, Regions, Centre, out StarSystemData? sys));
            MaterializeSpec spec = new KspMapper(ScaleProfile.Stock, GalaxyObjects.PoolFor(Centre, PoolLimits.Default)).Map(sys!);
            KspBodySpec? light = SystemLight.Source((IEnumerable<KspBodySpec>)spec.Bodies);
            Assert.NotNull(light);
            Assert.Equal(KspBodyRole.CompanionStar, light!.Role);
            Assert.Equal(GalacticCentre.S2Id(Seed), light.Id);
            Assert.Same(SystemLight.Source(spec), light);
            // A generated system's light is its primary.
            Assert.True(GalaxyObjects.TrySystem(Gen, Systems, Regions, Generated, out StarSystemData? g));
            MaterializeSpec gs = new KspMapper(ScaleProfile.Stock, PoolLimits.Default).Map(g!);
            Assert.Equal(KspBodyRole.Star, SystemLight.Source((IEnumerable<KspBodySpec>)gs.Bodies)!.Role);
        }

        [Fact]
        public void DiscLooks_DimIsUnchanged_CentreLooksDiffer()
        {
            Assert.Equal(AccretionDiscTexture.Build(64, 16), AccretionDiscTexture.Build(AccretionDiscTexture.Dim, 64, 16));
            Assert.Equal("disc-v" + AccretionDiscTexture.Version + ".png", AccretionDiscTexture.Dim.FileName);
            var names = new[] { AccretionDiscTexture.Dim.FileName, AccretionDiscTexture.CentreEye.FileName, AccretionDiscTexture.CentrePhoto.FileName };
            Assert.Equal(3, names.Distinct().Count());
            // 3 to 20 horizon radii (plan: "Inner edge 3 horizon radii, outer 20").
            Assert.Equal(20.0, 3 * AccretionDiscTexture.CentreEye.RadiusRatio, 9);
            Assert.Equal(20.0, 3 * AccretionDiscTexture.CentrePhoto.RadiusRatio, 9);
            double eye = MeanAlpha(AccretionDiscTexture.Build(AccretionDiscTexture.CentreEye, 64, 16));
            double photo = MeanAlpha(AccretionDiscTexture.Build(AccretionDiscTexture.CentrePhoto, 64, 16));
            Assert.True(eye > 0, "the eye look is faint, not absent");
            Assert.True(photo > 3 * eye, $"the photo look is bright (eye {eye:F4}, photo {photo:F4})");
        }

        private static double MeanAlpha(byte[] rgba)
        {
            double sum = 0;
            for (int i = 3; i < rgba.Length; i += 4) sum += rgba[i] / 255.0;
            return sum / (rgba.Length / 4);
        }

        // --- The guard --------------------------------------------------------------------------------

        /// <summary>
        /// Direct star lookups allowed to bypass <see cref="GalaxyObjects"/>, per file (path from the repository root) with
        /// the most matches of <c>GenerateStar(</c> or <c>.StarCount(</c> outside comments. Each is a sector walk, a count, the
        /// resolver itself, or a fallback after it. A new lookup elsewhere fails this test: route it through the resolver,
        /// or add it here with its reason.
        /// </summary>
        private static readonly Dictionary<string, int> Allowed = new Dictionary<string, int>
        {
            // Core
            { "src/ProceduralGalaxies.Core/Generation/SectorGenerator.cs", 2 },  // the generator itself
            { "src/ProceduralGalaxies.Core/Systems/GalaxyObjects.cs", 5 },       // the resolver
            { "src/ProceduralGalaxies.Core/Browse/FavoritesView.cs", 1 },        // a sector's count; special systems by the resolver
            { "src/ProceduralGalaxies.Core/DeepSky/DeepSkyGenerator.cs", 2 },    // walks a sector's stars
            { "src/ProceduralGalaxies.Core/Flight/StarQuery.cs", 1 },            // walks sectors
            { "src/ProceduralGalaxies.Core/MapData/SectorPhotometry.cs", 1 },    // walks a sector's stars
            { "src/ProceduralGalaxies.Core/Surface/Variety/VarietySampler.cs", 1 }, // a sector's count, to draw an index; systems by the resolver
            // Plugin
            { "src/ProceduralGalaxies/Dev/CodecProbe.cs", 3 },                   // walks a sector's stars
            { "src/ProceduralGalaxies/Swap/TestSystems.cs", 3 },                 // walks sectors; a fallback after the resolver
            { "src/ProceduralGalaxies/GalaxyMap/MapWorker.cs", 1 },              // a fallback after the resolver
            { "src/ProceduralGalaxies/GalaxyMap/GalaxyMapMode.cs", 1 },          // Describe, after its centre branch
            { "src/ProceduralGalaxies/Rendering/SkyRenderer.cs", 1 },            // a star picked in the generated sky
            { "src/ProceduralGalaxies/UI/Panels/SettingsPanel.cs", 1 },          // a sector's count
            { "src/ProceduralGalaxies/UI/Panels/GalaxyPanel.cs", 1 },            // a sector's count (heading)
        };

        private static readonly Regex Lookup = new Regex(@"\bGenerateStar\(|\.StarCount\(", RegexOptions.CultureInvariant);

        [Fact]
        public void NoLookupBypassesTheResolver()
        {
            string? root = AppContext.BaseDirectory;
            while (root != null && !File.Exists(Path.Combine(root, "ProceduralGalaxies.sln"))) root = Path.GetDirectoryName(root);
            Assert.True(root != null, "the repository root (ProceduralGalaxies.sln) above " + AppContext.BaseDirectory);

            var problems = new List<string>();
            foreach (string project in new[] { "src/ProceduralGalaxies.Core", "src/ProceduralGalaxies" })
            {
                string dir = Path.Combine(root!, project);
                foreach (string file in Directory.GetFiles(dir, "*.cs", SearchOption.AllDirectories))
                {
                    string rel = file.Substring(root!.Length + 1).Replace('\\', '/');
                    if (rel.Contains("/obj/") || rel.Contains("/bin/")) continue;
                    int n = 0;
                    foreach (string line in File.ReadAllLines(file))
                    {
                        string code = line.TrimStart();
                        if (code.StartsWith("//", StringComparison.Ordinal)) continue;
                        int comment = code.IndexOf("//", StringComparison.Ordinal);
                        if (comment >= 0) code = code.Substring(0, comment);
                        n += Lookup.Matches(code).Count;
                    }
                    Allowed.TryGetValue(rel, out int allowed);
                    if (n > allowed) problems.Add(rel + ": " + n + " direct lookups, " + allowed + " allowed");
                }
            }
            Assert.True(problems.Count == 0, "Star lookups that bypass GalaxyObjects (deep-sky plan DS9):\n" + string.Join("\n", problems));
        }
    }
}
