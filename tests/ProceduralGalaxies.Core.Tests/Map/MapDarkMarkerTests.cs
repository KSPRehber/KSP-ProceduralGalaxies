using System;
using System.Collections.Generic;
using System.Linq;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Map;
using ProceduralGalaxies.Core.MapData;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Systems;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Map
{
    /// <summary>Black holes on the galaxy map (deep-sky plan, open problem B-3): kept apart from the emitting stars, marked and picked.</summary>
    public class MapDarkMarkerTests : IClassFixture<HomeResolvedStars>
    {
        private static readonly GalaxyParameters P = HomeResolvedStars.P;
        private readonly HomeResolvedStars _stars;

        public MapDarkMarkerTests(HomeResolvedStars stars) => _stars = stars;

        [Fact]
        public void BlackHoles_AreKeptApart_AndAreExactlyTheNonEmittingStars()
        {
            int sectorsWithDark = 0, dark = 0;
            foreach (SectorPhotometry sp in _stars.Sectors.Take(60))
            {
                var expected = new List<int>();
                int count = HomeResolvedStars.Gen.StarCount(sp.Sector);
                for (int i = 0; i < count; i++)
                {
                    StarRecord star = HomeResolvedStars.Gen.GenerateStar(sp.Sector, i);
                    if (StarEstimate.Evolved(star, P).Kind == StarKind.BlackHole) expected.Add(i);
                }
                Assert.Equal(expected, Enumerable.Range(0, sp.DarkCount).Select(sp.DarkStarIndex).ToList());
                // The emitting arrays hold every other star, none of the black holes.
                Assert.Equal(count - expected.Count, sp.Count);
                for (int i = 0; i < sp.Count; i++) Assert.DoesNotContain(sp.StarIndex(i), expected);
                for (int i = 0; i < sp.DarkCount; i++)
                {
                    StarRecord star = HomeResolvedStars.Gen.GenerateStar(sp.Sector, sp.DarkStarIndex(i));
                    Assert.Equal(0, GalaxyPosition.Of(star).DistanceLy(sp.DarkPosition(i), P), 9);
                    Assert.Equal(new Vbid(sp.Seed, sp.Sector, sp.DarkStarIndex(i)), sp.DarkIdOf(i));
                }
                if (sp.DarkCount > 0) sectorsWithDark++;
                dark += sp.DarkCount;
            }
            Assert.True(dark > 0 && sectorsWithDark > 0, "no black hole in 60 sectors around home");
        }

        [Fact]
        public void Markers_AreOnScreen_NearestFirst_AndAPickFindsTheOneUnderTheCursor()
        {
            // Look at the nearest black hole from 20 ly away.
            SectorPhotometry? host = null;
            int index = -1;
            double best = double.PositiveInfinity;
            foreach (SectorPhotometry sp in _stars.Sectors)
                for (int i = 0; i < sp.DarkCount; i++)
                {
                    double d = HomeResolvedStars.Home.DistanceLy(sp.DarkPosition(i), P);
                    if (d < best) { best = d; host = sp; index = i; }
                }
            Assert.NotNull(host);
            GalaxyPosition target = host!.DarkPosition(index);
            var cam = new GalaxyMapCamera(P, target, 20);
            MapCameraSnapshot s = cam.Snapshot();

            List<MapDarkMarker> markers = MapScreenPicker.DarkMarkers(s, _stars.Sectors, 12, 64);
            Assert.NotEmpty(markers);
            for (int i = 1; i < markers.Count; i++) Assert.True(markers[i - 1].DistanceLy <= markers[i].DistanceLy);
            MapDarkMarker centre = markers.First(m => m.Id.Equals(host.DarkIdOf(index)));
            Assert.True(s.Project(target, out double px, out double py, out _));
            Assert.Equal(px, centre.XPx, 6);
            Assert.Equal(py, centre.YPx, 6);

            MapDarkMarker? pick = MapScreenPicker.PickDark(s, _stars.Sectors, px + 3, py - 2, 12);
            Assert.NotNull(pick);
            Assert.Equal(host.DarkIdOf(index), pick!.Value.Id);
            // Too far from the cursor, or too faint for the limit: nothing.
            Assert.Null(MapScreenPicker.PickDark(s, _stars.Sectors, px + 40, py + 40, 12, 8));
            double tooFaint = Photometry.ApparentMagnitude(MapScreenPicker.DarkMarkerAbsoluteMagnitude, centre.DistanceLy) - 0.01;
            Assert.DoesNotContain(MapScreenPicker.DarkMarkers(s, _stars.Sectors, tooFaint, 64), m => m.Id.Equals(host.DarkIdOf(index)));
        }
    }
}
