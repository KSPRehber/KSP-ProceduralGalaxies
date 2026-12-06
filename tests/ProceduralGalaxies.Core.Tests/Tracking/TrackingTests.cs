using System.Collections.Generic;
using System.Linq;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Systems;
using ProceduralGalaxies.Core.Tracking;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Tracking
{
    public class TrackingTests
    {
        private const double Day = 6 * 3600, Year = 426 * Day;
        private const int AllTypes = -1;

        // Kerbol (home), a loaded system L, two parked systems P (left 2 h ago) and Q (left 3 d ago).
        private static readonly TrackedStar Home = new TrackedStar("home", "Kerbol", StarPlace.Home);
        private static readonly TrackedStar L = new TrackedStar("L", "PG 420.0.0-5", StarPlace.Loaded, loadOrder: 0);
        private static readonly TrackedStar P = new TrackedStar("P", "PG 420.0.-2-300", StarPlace.Parked, leftUt: 100_000 - 2 * 3600);
        private static readonly TrackedStar Q = new TrackedStar("Q", "Aardvark", StarPlace.Parked, leftUt: 100_000 - 3 * Day);

        private static readonly TrackedBody Kerbol = new TrackedBody("stock/Sun", "home", "Kerbol", new int[0]);
        private static readonly TrackedBody Kerbin = new TrackedBody("stock/Kerbin", "home", "Kerbin", new[] { 2 });
        private static readonly TrackedBody Mun = new TrackedBody("stock/Mun", "home", "Mun", new[] { 2, 0 });
        private static readonly TrackedBody Duna = new TrackedBody("stock/Duna", "home", "Duna", new[] { 3 });
        private static readonly TrackedBody Lb = new TrackedBody("L/0", "L", "PG 420.0.0-5 b", new[] { 0 });
        private static readonly TrackedBody Pc = new TrackedBody("P/1", "P", "PG 420.0.-2-300 c", new[] { 1 });
        private static readonly TrackedBody PcI = new TrackedBody("P/1.0", "P", "PG 420.0.-2-300 c I", new[] { 1, 0 });
        private static readonly TrackedBody Qb = new TrackedBody("Q/0", "Q", "Aardvark b", new[] { 0 });

        private static TrackedVessel V(string key, string name, string star, string body, bool parked = false, bool typeShown = true,
            int type = TrackingTypes.Ship) =>
            new TrackedVessel(key, name, type, star, body, parked, parked ? TrackingText.ParkedStatus("Orbiting x") : "Orbiting x", typeShown);

        private static readonly TrackedVessel[] Vessels =
        {
            V("1", "Zeta Probe", "home", "stock/Kerbin"),
            V("2", "alpha station", "home", "stock/Kerbin"),
            V("3", "Mun Lander", "home", "stock/Mun"),
            V("4", "Sun Diver", "home", "stock/Sun"),
            V("5", "Duna Flag", "home", "stock/Duna", typeShown: false, type: TrackingTypes.Flag),
            V("6", "Explorer", "L", "L/0"),
            V("7", "Lander One", "P", "P/1", parked: true),
            V("8", "Moon Rover", "P", "P/1.0", parked: true),
            V("9", "Old Probe", "Q", "Q/0", parked: true),
        };

        private static TrackingView Build(TrackingFilter? filter = null) =>
            TrackingTree.Build(new[] { Q, P, L, Home }, new[] { Duna, Mun, Kerbin, Kerbol, Lb, Pc, PcI, Qb }, Vessels, filter, 100_000, Day, Year);

        private static string Shape(TrackingView view) =>
            string.Join(" | ", view.Rows.Select(r => (r.Kind == TrackingRowKind.Star ? "*" : r.Kind == TrackingRowKind.Body ? "-" : "") + r.Title));

        [Fact]
        public void Groups_StarBodyVessel_InSystemOrder()
        {
            TrackingView view = Build();
            Assert.Equal(
                "*Kerbol | -Kerbol | Sun Diver | -Kerbin | alpha station | Zeta Probe | -Mun | Mun Lander | " +
                "*PG 420.0.0-5 | -PG 420.0.0-5 b | Explorer | " +
                "*PG 420.0.-2-300 | -PG 420.0.-2-300 c | Lander One | -PG 420.0.-2-300 c I | Moon Rover | " +
                "*Aardvark | -Aardvark b | Old Probe",
                Shape(view));
            Assert.Equal(8, view.ShownVessels); // the hidden flag is not shown
            Assert.Equal(9, view.TotalVessels);
        }

        [Fact]
        public void StarRows_CarryTagAndCount()
        {
            TrackingView view = Build();
            TrackingRow[] stars = view.Rows.Where(r => r.Kind == TrackingRowKind.Star).ToArray();
            Assert.Equal(new[] { "home", "in KSP", "parked, left KSP 2 h ago", "parked, left KSP 3 d ago" }, stars.Select(s => s.Detail));
            Assert.Equal(new[] { 4, 1, 2, 1 }, stars.Select(s => s.Count));
            TrackingRow kerbin = view.Rows.First(r => r.Kind == TrackingRowKind.Body && r.Title == "Kerbin");
            Assert.Equal(2, kerbin.Count);
            Assert.Equal("Parked · Orbiting x", view.Rows.First(r => r.Title == "Old Probe").Detail);
        }

        [Fact]
        public void Filters_StarBodyAndScope()
        {
            Assert.Equal("*PG 420.0.-2-300 | -PG 420.0.-2-300 c | Lander One | -PG 420.0.-2-300 c I | Moon Rover",
                Shape(Build(TrackingFilter.All.WithStar("P"))));
            Assert.Equal("*PG 420.0.-2-300 | -PG 420.0.-2-300 c I | Moon Rover", Shape(Build(TrackingFilter.All.WithStar("P").WithBody("P/1.0"))));
            Assert.Equal(new[] { "*PG 420.0.-2-300", "*Aardvark" },
                Build(TrackingFilter.All.WithScope(TrackingScope.Parked)).Rows.Where(r => r.Kind == TrackingRowKind.Star).Select(r => "*" + r.Title));
            Assert.Equal(new[] { "*Kerbol", "*PG 420.0.0-5" },
                Build(TrackingFilter.All.WithScope(TrackingScope.InKsp)).Rows.Where(r => r.Kind == TrackingRowKind.Star).Select(r => "*" + r.Title));
            Assert.Empty(Build(TrackingFilter.All.WithStar("home").WithScope(TrackingScope.Parked)).Rows);
        }

        [Fact]
        public void Pickers_ListEveryStarAndTheStarsBodies()
        {
            TrackingView all = Build(TrackingFilter.All.WithScope(TrackingScope.Parked));
            Assert.Equal(new[] { "home", "L", "P", "Q" }, all.StarOptions.Select(o => o.Key)); // stable whatever the filters
            Assert.Equal(new[] { "stock/Sun", "stock/Kerbin", "stock/Mun", "stock/Duna", "L/0", "P/1", "P/1.0", "Q/0" }, all.BodyOptions.Select(o => o.Key));
            Assert.Equal(new[] { "P/1", "P/1.0" }, Build(TrackingFilter.All.WithStar("P")).BodyOptions.Select(o => o.Key));
        }

        [Fact]
        public void Filter_ChangingStarDropsBody()
        {
            TrackingFilter f = TrackingFilter.All.WithStar("P").WithBody("P/1");
            Assert.Equal("P/1", f.WithStar("P").BodyKey);
            Assert.Null(f.WithStar("Q").BodyKey);
            Assert.Null(f.WithStar(null).BodyKey);
            Assert.Equal(f, TrackingFilter.All.WithStar("P").WithBody("P/1"));
        }

        [Fact]
        public void UnknownStarOrBody_StillShows()
        {
            var view = TrackingTree.Build(new TrackedStar[0], new TrackedBody[0], new[] { V("1", "Lost", "X", "X/0", parked: true) }, null, 0, Day, Year);
            Assert.Equal("*X | -X/0 | Lost", Shape(view));
        }

        [Theory]
        [InlineData(double.NaN, "just now")]
        [InlineData(-500, "just now")]
        [InlineData(59, "just now")]
        [InlineData(60, "1 min ago")]
        [InlineData(59 * 60 + 59, "59 min ago")]
        [InlineData(2 * 3600 + 10, "2 h ago")]
        [InlineData(Day - 1, "5 h ago")]
        [InlineData(3 * Day + 7200, "3 d ago")]
        [InlineData(2 * Year + Day, "2 y ago")]
        public void Ago_LargestUnitOfKspClock(double seconds, string text) => Assert.Equal(text, TrackingText.Ago(seconds, Day, Year));

        [Fact]
        public void Ago_EarthTime()
        {
            const double earthDay = 24 * 3600, earthYear = 365 * earthDay;
            Assert.Equal("23 h ago", TrackingText.Ago(23 * 3600, earthDay, earthYear));
            Assert.Equal("1 d ago", TrackingText.Ago(25 * 3600, earthDay, earthYear));
            Assert.Equal("400 d ago", TrackingText.Ago(400 * Day, Day, 0)); // a bad year length falls back to 426 days
        }

        [Fact]
        public void Copy()
        {
            Assert.Equal("parked", TrackingText.StarTag(StarPlace.Parked, double.NaN, 5, Day, Year));
            Assert.Equal("Parked", TrackingText.ParkedStatus(""));
            Assert.Equal("Landed at Mun", TrackingText.Capitalize("landed at Mun"));
            Assert.Equal("Orbiting Kerbin", TrackingText.Capitalize("Orbiting Kerbin"));
            Assert.Equal("", TrackingText.Capitalize(null!));
            Assert.Equal("1 vessel", TrackingText.VesselCount(1));
            Assert.Equal("1,204 vessels", TrackingText.VesselCount(1204));
            Assert.Equal("Fly loads Aardvark first, into the free slot.", TrackingText.FlyNote("Aardvark", null, 0));
            Assert.Equal("Fly loads Aardvark first, in place of Bee.", TrackingText.FlyNote("Aardvark", "Bee", 0));
            Assert.Equal("Fly loads Aardvark first, in place of Bee; its vessel is parked.", TrackingText.FlyNote("Aardvark", "Bee", 1));
            Assert.Equal("Fly loads Aardvark first, in place of Bee; its 3 vessels are parked.", TrackingText.FlyNote("Aardvark", "Bee", 3));
            Assert.Null(TrackingText.ParkedNotice("Bee", 0));
            Assert.Equal("Bee left KSP; its vessel is parked and comes back when you load it again.", TrackingText.ParkedNotice("Bee", 1));
            Assert.Equal("Bee left KSP; its 4 vessels are parked and come back when you load it again.", TrackingText.ParkedNotice("Bee", 4));
        }

        [Fact]
        public void TypeFilter_MirrorsStock()
        {
            int defaultFilter = ~(TrackingTypes.FilterDebris | TrackingTypes.FilterFlags); // stock's first-run filter
            Assert.True(TrackingTypes.Shows(TrackingTypes.Ship, true, defaultFilter));
            Assert.False(TrackingTypes.Shows(TrackingTypes.Debris, true, defaultFilter));
            Assert.False(TrackingTypes.Shows(TrackingTypes.Flag, true, defaultFilter));
            Assert.True(TrackingTypes.Shows(TrackingTypes.Flag, true, AllTypes));
            Assert.False(TrackingTypes.Shows(TrackingTypes.DeployedSciencePart, true, AllTypes));
            Assert.True(TrackingTypes.Shows(TrackingTypes.SpaceObject, true, TrackingTypes.FilterSpaceObjects));
            Assert.False(TrackingTypes.Shows(TrackingTypes.SpaceObject, true, TrackingTypes.FilterUnknown));
            // Unknown appearance counts as Unknown, as do types without a bit.
            Assert.True(TrackingTypes.Shows(TrackingTypes.SpaceObject, false, TrackingTypes.FilterUnknown));
            Assert.False(TrackingTypes.Shows(TrackingTypes.SpaceObject, false, TrackingTypes.FilterSpaceObjects));
            Assert.True(TrackingTypes.Shows(TrackingTypes.DroppedPart, true, TrackingTypes.FilterUnknown));
            Assert.True(TrackingTypes.Shows(TrackingTypes.DeployedScienceController, true, TrackingTypes.FilterDeployedScienceController));
        }

        [Fact]
        public void Discovery_AndMapCounts()
        {
            Assert.True(TrackingTypes.Tracked(TrackingTypes.DiscoveryOwned));
            Assert.True(TrackingTypes.Tracked(29)); // Unowned = Presence | Name | StateVectors | Appearance
            Assert.False(TrackingTypes.Tracked(1 | 4));
            Assert.True(TrackingTypes.AppearanceKnown(29));
            Assert.False(TrackingTypes.AppearanceKnown(1 | 4 | 8));
            Assert.True(TrackingTypes.CountsOnMap(TrackingTypes.Ship));
            Assert.True(TrackingTypes.CountsOnMap(TrackingTypes.Flag));
            Assert.False(TrackingTypes.CountsOnMap(TrackingTypes.Debris));
            Assert.False(TrackingTypes.CountsOnMap(TrackingTypes.SpaceObject));
            Assert.False(TrackingTypes.CountsOnMap(TrackingTypes.DeployedSciencePart));
        }

        [Theory]
        [InlineData("ORBITING", TrackingSituation.Orbiting)]
        [InlineData("landed", TrackingSituation.Landed)]
        [InlineData("SUB_ORBITAL", TrackingSituation.SubOrbital)]
        [InlineData("32", TrackingSituation.Orbiting)]
        [InlineData("", TrackingSituation.Unknown)]
        [InlineData(null, TrackingSituation.Unknown)]
        [InlineData("WARPING", TrackingSituation.Unknown)]
        public void Situation_Parses(string? sit, TrackingSituation expected) => Assert.Equal(expected, TrackingTypes.ParseSituation(sit));

        [Theory]
        [InlineData("Ship", TrackingTypes.Ship)]
        [InlineData("eva", TrackingTypes.Eva)]
        [InlineData("DeployedScienceController", TrackingTypes.DeployedScienceController)]
        [InlineData("12", TrackingTypes.Flag)]
        [InlineData("99", TrackingTypes.Unknown)]
        [InlineData("Starship", TrackingTypes.Unknown)]
        [InlineData(null, TrackingTypes.Unknown)]
        public void VesselType_Parses(string? type, int expected) => Assert.Equal(expected, TrackingTypes.ParseVesselType(type));

        [Fact]
        public void Names_CatalogFallbackAndGenerated()
        {
            var star = new Vbid(0xC0FFEE, new SectorCoord(420, 0, -2), 300);
            Assert.Equal("PG 420.0.-2-300", TrackingNames.CatalogName(star));
            Assert.Equal("PG 420.0.-2-300 c", TrackingNames.CatalogName(star.Child(1)));
            Assert.Equal("PG 420.0.-2-300 c II", TrackingNames.CatalogName(star.Child(1).Child(1)));
            Assert.Equal("PG 420.0.-2-300 B", TrackingNames.CatalogName(star.Child(TrackingNames.CompanionChildIndex)));
            Assert.Equal(new[] { 1, 0 }, TrackingNames.Order(star.Child(1).Child(0)));
            Assert.Empty(TrackingNames.Order(star));

            // Generated names match the catalogue for systems without a proper name, and cover every body.
            var sectors = new SectorGenerator(0xC0FFEE, GalaxyParameters.Default);
            var systems = new SystemGenerator(GalaxyParameters.Default);
            int checkedSystems = 0;
            for (int i = 0; i < 40 && checkedSystems < 5; i++)
            {
                StarSystemData sys = systems.Generate(sectors.GenerateStar(new SectorCoord(420, 0, 0), i));
                if (sys.Planets.Count == 0) continue;
                Dictionary<string, string> names = TrackingNames.Collect(sys);
                Assert.Equal(sys.DisplayName, names[sys.Star.Id.ToString()]);
                foreach (BodyData p in sys.Planets)
                {
                    Assert.Equal(p.DisplayName, names[p.Id.ToString()]);
                    if (sys.ProperName == null) Assert.Equal(TrackingNames.CatalogName(p.Id), p.DisplayName);
                    foreach (BodyData m in p.Moons)
                    {
                        Assert.Equal(m.DisplayName, names[m.Id.ToString()]);
                        if (sys.ProperName == null) Assert.Equal(TrackingNames.CatalogName(m.Id), m.DisplayName);
                    }
                }
                checkedSystems++;
            }
            Assert.True(checkedSystems > 0);
        }
    }
}
