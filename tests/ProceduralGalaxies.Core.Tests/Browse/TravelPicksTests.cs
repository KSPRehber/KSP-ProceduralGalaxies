using System.Linq;
using ProceduralGalaxies.Core.Browse;
using ProceduralGalaxies.Core.Model;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Browse
{
    /// <summary>P4 step 5: the Travel tab's choices when no destination is set.</summary>
    public class TravelPicksTests
    {
        private static readonly GalacticOrbitModel Model = GalacticOrbitModel.Default;

        [Fact]
        public void NearestTwelve_SortedAndMatchTheFullList_WithoutTheCurrentStar()
        {
            SectorStars s = BrowseFixture.Sector(BrowseFixture.Outer);
            BrowseOrigin origin = BrowseFixture.OriginAt(s, 0);
            TravelPicks p = TravelPicks.Build(BrowseEdits.Empty, BrowseFixture.Gen, BrowseFixture.Sector, origin, Model, 0);
            Assert.Empty(p.Favorites);
            Assert.Equal(12, p.Nearest.Count);
            Assert.DoesNotContain(p.Nearest, x => x.Id.Equals(s[0].Id));
            Assert.True(p.Nearest.Zip(p.Nearest.Skip(1), (a, b) => a.DistanceLy <= b.DistanceLy).All(ok => ok));

            // The same twelve as the full 27-sector list sorted by distance.
            var all = new System.Collections.Generic.List<SectorStars>();
            SectorCoord c = BrowseFixture.Outer;
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                    for (int dz = -1; dz <= 1; dz++)
                        all.Add(BrowseFixture.Sector(new SectorCoord(c.X + dx, c.Y + dy, c.Z + dz)));
            StarListSnapshot snap = StarListSnapshot.Build(all, StarListQuery.Default, BrowseEdits.Empty, origin, Model, 0);
            var want = Enumerable.Range(0, snap.Count).Select(snap.GetRow).Where(r => !r.IsCurrent).Take(12).Select(r => r.Id).ToList();
            Assert.Equal(want, p.Nearest.Select(x => x.Id).ToList());
        }

        [Fact]
        public void Favorites_FirstAndNotRepeated_BodiesAndHereLeftOut()
        {
            SectorStars s = BrowseFixture.Sector(BrowseFixture.Outer);
            BrowseOrigin origin = BrowseFixture.OriginAt(s, 0);
            TravelPicks plain = TravelPicks.Build(BrowseEdits.Empty, BrowseFixture.Gen, BrowseFixture.Sector, origin, Model, 0);
            Vbid near = plain.Nearest[1].Id;
            Vbid far = s[s.Count - 1].Id;
            BrowseEdits edits = BrowseFixture.Edits((near, "Near one", true), (far, null, true), (s[0].Id, null, true), (s[3].Id.Child(1), null, true));
            TravelPicks p = TravelPicks.Build(edits, BrowseFixture.Gen, BrowseFixture.Sector, origin, Model, 0);
            Assert.Equal(new[] { near, far }.OrderBy(id => p.Favorites.First(f => f.Id.Equals(id)).DistanceLy), p.Favorites.Select(f => f.Id));
            Assert.All(p.Favorites, f => Assert.True(f.IsFavorite));
            Assert.Equal("Near one", p.Favorites.First(f => f.Id.Equals(near)).Name);
            Assert.DoesNotContain(p.Nearest, x => x.Id.Equals(near));
            Assert.Equal(12, p.Nearest.Count);
            Assert.EndsWith(" ly", p.Nearest[0].SubLine);
        }
    }
}
