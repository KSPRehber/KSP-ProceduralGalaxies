using System;
using System.Collections.Generic;
using System.Linq;
using ProceduralGalaxies.Core.Browse;
using ProceduralGalaxies.Core.Delta;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Systems;
using Xunit;
using static ProceduralGalaxies.Core.Tests.Browse.BrowseFixture;

namespace ProceduralGalaxies.Core.Tests.Browse
{
    public class SystemFavoritesDetailTests
    {
        private static readonly SystemGenerator Systems = new SystemGenerator(P);
        private static readonly KspMapper Mapper = new KspMapper(ScaleProfile.Stock, PoolLimits.Default);

        /// <summary>The first star of the fixture sector whose mapped system has planets with moons.</summary>
        private static (StarSystemData sys, MaterializeSpec spec) SystemWithMoons()
        {
            var s = Sector(Outer);
            for (int i = 0; i < s.Count; i++)
            {
                var sys = Systems.Generate(s[i]);
                var spec = Mapper.Map(sys);
                if (spec.Bodies.Count(b => b.Role == KspBodyRole.Moon) >= 2) return (sys, spec);
            }
            throw new InvalidOperationException("no system with moons in the fixture sector");
        }

        [Fact]
        public void SystemView_ListsPlanetsThenTheirMoons()
        {
            var (sys, spec) = SystemWithMoons();
            var view = SystemView.Build(sys, spec, BrowseEdits.Empty);
            Assert.Equal(spec.Bodies.Count(b => b.Role == KspBodyRole.Planet), view.PlanetCount);
            Assert.Equal(spec.Bodies.Count(b => b.Role == KspBodyRole.Moon), view.MoonCount);
            Assert.Equal(BrowseFormat.PlanetsAndMoons(view.PlanetCount, view.MoonCount), view.CountsText);

            SystemBodyRow? planet = null;
            foreach (var row in view.Rows)
            {
                if (row.Role == KspBodyRole.Planet)
                {
                    planet = row;
                    Assert.Equal(0, row.Depth);
                }
                else if (row.Role == KspBodyRole.Moon)
                {
                    Assert.Equal(1, row.Depth);
                    Assert.Equal(planet!.Id, row.ParentId);        // directly under its own planet
                    Assert.Equal("Moon of " + planet.DisplayName, BodyDetail.Build(view, row.Id)!.ContextLine);
                }
                Assert.Equal(row.Spec.GeeAsl, row.SurfaceGravityG);
                Assert.Contains(row.KindLabel, row.SubLine);
                Assert.Contains(row.HasAtmosphere ? " atm" : "no atm", row.SubLine);
                Assert.NotNull(row.Orbit);
                var live = row.Orbit!.ReadoutAt(1e6);
                Assert.True(live.Altitude > 0);
                Assert.InRange(live.Period, 1, 1e12);
            }
            // Planets keep the generator's order.
            var planetIds = view.Rows.Where(r => r.Role == KspBodyRole.Planet).Select(r => r.Id).ToList();
            Assert.Equal(spec.Bodies.Where(b => b.Role == KspBodyRole.Planet).Select(b => b.Id), planetIds);
        }

        [Fact]
        public void SystemView_ShowsMapperIssuesAsNotes()
        {
            var (sys, spec) = SystemWithMoons();
            var target = spec.Bodies.First(b => b.Role == KspBodyRole.Planet);
            var dropped = sys.Planets.Last();
            var issues = spec.Issues.Concat(new[]
            {
                new MaterializeIssue(target.Id, IssueSeverity.Adjusted, "Surface gravity 3.4 g clamped to 3 g."),
                new MaterializeIssue(dropped.Moons.Count > 0 ? dropped.Moons[0].Id : dropped.Id.Child(7), IssueSeverity.Dropped, "No room."),
            }).ToList();
            var bodies = spec.Bodies.Where(b => !b.Id.Equals(dropped.Moons.Count > 0 ? dropped.Moons[0].Id : dropped.Id.Child(7))).ToList();
            var edited = new MaterializeSpec(sys, spec.Profile, bodies, issues, spec.CompanionIsVisualOnly);
            var view = SystemView.Build(sys, edited, BrowseEdits.Empty);
            Assert.Contains("Surface gravity 3.4 g clamped to 3 g.", view.Rows[view.IndexOf(target.Id)].Notes);
            Assert.Contains(view.Notes, n => n.EndsWith(": No room.", StringComparison.Ordinal));
        }

        [Fact]
        public void BodyDetail_HasLiveOrbitAndPhysicalFields()
        {
            var (sys, spec) = SystemWithMoons();
            var planet = spec.Bodies.First(b => b.Role == KspBodyRole.Planet);
            var edits = Edits((planet.Id, "Ember", true));
            var view = SystemView.Build(sys, spec, edits);
            var d = BodyDetail.Build(view, planet.Id)!;
            Assert.Equal("Ember", d.Title);
            Assert.True(d.IsRenamed && d.ShowUseCatalogueName && d.IsFavorite);
            Assert.Equal("Catalogue name " + d.CatalogName, d.CatalogueLine);
            Assert.Equal("Orbits " + view.DisplayName, d.ContextLine);
            Assert.Contains(d.Badges, b => b.Text == "Favorite");
            Assert.Equal(new[] { "ORBIT (LIVE)", "PHYSICAL" }, d.Sections.Select(s => s.Heading));
            Assert.Equal(6, d.Sections[0].Fields.Count(f => f.IsLive));
            Assert.Contains(d.Sections[1].Fields, f => f.Label == "Surface gravity" && f.Value.Contains(" g)"));

            var values = new double[d.LiveSlotCount];
            d.FillLive(2e6, values);
            var r = view.Rows[view.IndexOf(planet.Id)].Orbit!.ReadoutAt(2e6);
            Assert.Equal(r.Altitude, values[BodyDetail.SlotAltitude]);
            Assert.Equal(r.Speed, values[BodyDetail.SlotOrbitalSpeed]);
            Assert.InRange(values[BodyDetail.SlotTrueAnomaly], 0, 360);
            Assert.InRange(values[BodyDetail.SlotMeanAnomaly], 0, 360);
            Assert.True(values[BodyDetail.SlotTimeToApoapsis] > 0);
            Assert.Null(BodyDetail.Build(view, sys.Star.Id.Child(250)));
        }

        [Fact]
        public void Remnants_ShowWhatTheyAreNow_AndWhatTheyFormedAs()
        {
            // The owner's "nothing appears on the selection point": PG 421.-1.1-378 formed as a 27 Msun O star and is now a
            // black hole, which the map rightly draws no light for. The labels must say so, not "O class".
            Assert.True(Vbid.TryParse("G92678FBC1719A9CB/S421.-1.1/378", out Vbid? id));
            var gen = new ProceduralGalaxies.Core.Generation.SectorGenerator(id!.Seed, P);
            StarRecord star = gen.GenerateStar(id.Sector, id.StarIndex);
            StarSystemData sys = Systems.Generate(star);
            Assert.Equal(SpectralClass.O, star.SpectralClass);
            Assert.Equal(StarKind.BlackHole, sys.Primary.Kind);
            Assert.Equal(StarKind.BlackHole, ProceduralGalaxies.Core.MapData.StarEstimate.Evolved(star, P).Kind); // the map agrees

            var view = SystemView.Build(sys, Mapper.Map(sys), BrowseEdits.Empty);
            Assert.Equal("Black hole", BrowseFormat.StarBadge(view.Class, view.Kind));
            Assert.Equal(star.CatalogName + BrowseFormat.Dot + BrowseFormat.SolarMass(sys.Primary.MassSolar) + BrowseFormat.Dot +
                         "formed as an O star of " + BrowseFormat.SolarMass(star.MassSolar), view.HeaderLine);

            var d = StarDetail.Build(star, sys, BrowseEdits.Empty, P, GalacticOrbitModel.Default);
            Assert.Equal("Black hole", d.Badges[0].Text);
            var fields = d.Sections.SelectMany(x => x.Fields).ToDictionary(f => f.Label, f => f);
            Assert.Equal("an O star of " + BrowseFormat.SolarMass(star.MassSolar), fields["Formed as"].Value);
            Assert.Equal(BrowseFormat.SolarMass(sys.Primary.MassSolar), fields["Mass"].Value);

            // A shining star keeps its class badge and no "Formed as".
            Assert.Equal("K class", BrowseFormat.StarBadge(SpectralClass.K, StarKind.MainSequence));
            Assert.Equal("Brown dwarf", BrowseFormat.StarBadge(SpectralClass.BrownDwarf, StarKind.BrownDwarf));
            Assert.Equal("White dwarf", BrowseFormat.StarBadge(SpectralClass.A, StarKind.WhiteDwarf));
            Assert.Equal("a G star of 1.20 Msun", BrowseFormat.FormedAs(SpectralClass.G, 1.2));
        }

        [Fact]
        public void StarDetail_HasEverySection62Field()
        {
            var s = Sector(Outer);
            var star = s[2];
            var sys = Systems.Generate(star);
            var d = StarDetail.Build(star, sys, Edits((star.Id, null, true)), P, GalacticOrbitModel.Default, Regions, s[0].Id, star.Id);
            Assert.Equal(sys.DisplayName, d.Title);
            Assert.Equal("Catalogue name " + star.CatalogName, d.CatalogueLine);
            Assert.Equal(star.CatalogName, d.RenamePlaceholder);
            Assert.Equal("Changes only the name you see. Saves, science and other mods keep using " + star.CatalogName + ".", d.RenameHint);
            Assert.Equal(new[] { BrowseFormat.ClassBadge(star.SpectralClass), "Destination", "Favorite" }, d.Badges.Select(b => b.Text));
            Assert.Equal("Open travel plan", d.TravelActionLabel);
            string[] labels = d.Sections.SelectMany(x => x.Fields).Select(f => f.Label).ToArray();
            foreach (string l in new[] { "Distance", "Relative velocity", "Range rate", "Mass", "Luminosity", "Surface temperature", "System",
                         "Position in sector", "Distance from core", "Height above plane", "Orbital speed", "Galactic year", "Galactic longitude", "Sector" })
                Assert.Contains(l, labels);
            Assert.Equal("GALACTIC ORBIT", d.Sections[1].Heading);
            Assert.Equal(4, d.Sections.SelectMany(x => x.Fields).Count(f => f.IsLive));
            Assert.Equal(d.VbidText, star.Id.ToString());

            var origin = BrowseOrigin.AtStar(s[0], P).StateAt(GalacticOrbitModel.Default, 0);
            var values = new double[d.LiveSlotCount];
            d.FillLive(origin, 0, values);
            Assert.Equal(GalaxyPosition.Of(s[0]).DistanceLy(GalaxyPosition.Of(star), P), values[StarDetail.SlotDistance], 9);
            Assert.InRange(values[StarDetail.SlotGalacticLongitude], 0, 360);

            var current = StarDetail.Build(s[0], null, BrowseEdits.Empty, P, GalacticOrbitModel.Default, null, s[0].Id);
            Assert.Null(current.TravelActionLabel);
            Assert.Contains(current.Badges, b => b.Text == "Current system" && b.Style == DetailBadgeStyle.Primary);
            Assert.False(current.IsRenamed);
            Assert.Equal("", current.RenameFieldText);
        }

        [Fact]
        public void RenameFlow_GoesThroughTheDeltaLayer()
        {
            var layer = new DeltaLayer();
            var id = new Vbid(Seed, new SectorCoord(12, -3, 0), 42);
            const string cat = "PG 12.-3.0-42";
            var o = EditActions.Rename(layer, id, "  Hjalmar's  Star ", cat);
            Assert.True(o.Changed);
            Assert.Equal("Hjalmar's Star", o.DisplayName);
            Assert.Equal("Renamed", o.ToastTitle);
            Assert.Equal("PG 12.-3.0-42 is now Hjalmar's Star.", o.ToastMessage);
            Assert.Equal("Hjalmar's Star", layer.Get(id)!.CustomName);

            Assert.False(EditActions.Rename(layer, id, "Hjalmar's Star", cat).Changed);
            Assert.Equal("Hjalmar's Star is now Brightwater.", EditActions.Rename(layer, id, "Bright{water}", cat).ToastMessage);

            var restored = EditActions.RestoreName(layer, id, cat);
            Assert.Equal(cat, restored.DisplayName);
            Assert.Equal("Original name restored", restored.ToastTitle);
            Assert.Null(layer.Get(id));

            var fav = EditActions.ToggleFavorite(layer, id, cat);
            Assert.Equal("Added to favorites", fav.ToastTitle);
            Assert.True(layer.IsFavorite(id));
            Assert.False(EditActions.SetFavorite(layer, id, true, cat).Changed);
            Assert.Equal("Removed from favorites", EditActions.ToggleFavorite(layer, id, cat).ToastTitle);
            Assert.Equal(0, layer.Count);
        }

        [Fact]
        public void Favorites_AreGroupedBySector_WithNamesResolved_AndMissingOnesCounted()
        {
            var a = Sector(Outer);
            var bSector = new SectorCoord(121, 0, 0);
            var (sys, _) = SystemWithMoons();
            var body = sys.Planets.First(p => p.Moons.Count > 0);
            var layer = new DeltaLayer();
            layer.SetFavorite(a[1].Id, true);
            layer.Rename(a[1].Id, "Lantern");
            layer.SetFavorite(a[5].Id, true);
            layer.SetFavorite(new Vbid(Seed, bSector, 0), true);
            layer.SetFavorite(body.Moons[0].Id, true);
            layer.SetFavorite(new Vbid(Seed, Outer, a.Count + 10), true);   // beyond the sector's star count
            layer.SetFavorite(sys.Star.Id.Child(40), true);                  // no such planet
            layer.SetFavorite(new Vbid(Seed ^ 1, Outer, 0), true);           // another galaxy
            var edits = BrowseEdits.Capture(layer);
            var origin = BrowseOrigin.AtStar(a[0], P);

            var all = FavoritesView.Build(edits, Gen, Systems, FavoriteKindFilter.All, FavoriteSort.Distance, origin, GalacticOrbitModel.Default, 0);
            Assert.Equal(7, all.SavedCount);
            Assert.Equal(3, all.HiddenCount);
            Assert.Equal(4, all.VisibleCount);
            Assert.Equal("7 saved", all.SavedText);
            Assert.Equal("3 favorites are hidden because the star no longer exists at the current density.", all.HiddenText);
            // Groups follow their nearest member.
            Assert.Equal(all.Groups.OrderBy(g => g.Rows.Min(r => r.DistanceLy)).Select(g => g.Sector), all.Groups.Select(g => g.Sector));
            Assert.Equal(new[] { Outer, bSector }.OrderBy(x => x.X), all.Groups.Select(g => g.Sector).OrderBy(x => x.X));
            Assert.Equal("SECTOR 120.0.0", all.Groups.Single(g => g.Sector == Outer).Header);

            var rows = all.Groups.SelectMany(g => g.Rows).ToList();
            var lantern = rows.Single(r => r.Id.Equals(a[1].Id));
            Assert.Equal("Lantern", lantern.Name);
            Assert.StartsWith("Star · ", lantern.SubLine);
            var moon = rows.Single(r => r.IsBody);
            Assert.Equal(body.Moons[0].DisplayName, moon.Name);
            Assert.Equal(body.Moons[0].Kind, moon.BodyKind);
            Assert.EndsWith(BrowseFormat.Dot + (edits.CustomName(sys.Star.Id) ?? sys.DisplayName), moon.SubLine);
            var o = origin.StateAt(GalacticOrbitModel.Default, 0);
            Assert.Equal(lantern.DistanceLy, all.Live(lantern, o, 0).DistanceLy, 12);
            Assert.Equal(GalaxyPosition.Of(a[0]).DistanceLy(GalaxyPosition.Of(a[1]), P), lantern.DistanceLy, 9);
            foreach (var g in all.Groups)
                for (int i = 1; i < g.Rows.Count; i++) Assert.True(g.Rows[i].DistanceLy >= g.Rows[i - 1].DistanceLy);

            var bodies = FavoritesView.Build(edits, Gen, Systems, FavoriteKindFilter.Bodies, FavoriteSort.Name, origin, GalacticOrbitModel.Default, 0);
            Assert.Equal(1, bodies.VisibleCount);
            Assert.Equal(3, bodies.HiddenCount);
            var stars = FavoritesView.Build(edits, Gen, null, FavoriteKindFilter.Stars, FavoriteSort.Name, origin, GalacticOrbitModel.Default, 0);
            Assert.Equal(3, stars.VisibleCount);
            var names = stars.Groups.SelectMany(g => g.Rows).Where(r => r.Sector == Outer).Select(r => r.Name).ToList();
            Assert.Equal(names.OrderBy(n => n, Comparer<string>.Create(NaturalComparer.Compare)), names);
        }
    }
}
