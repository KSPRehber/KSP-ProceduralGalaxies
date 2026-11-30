using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Browse;
using ProceduralGalaxies.Core.Model;
using Xunit;
using Xunit.Abstractions;
using static ProceduralGalaxies.Core.Tests.Browse.BrowseFixture;

namespace ProceduralGalaxies.Core.Tests.Browse
{
    public class StarListTests
    {
        private readonly ITestOutputHelper _out;

        public StarListTests(ITestOutputHelper output) => _out = output;

        private static StarListSnapshot Build(StarListQuery q, BrowseEdits? edits = null, SectorStars? sector = null, double ut = 0)
        {
            var s = sector ?? Sector(Outer);
            return StarListSnapshot.Build(new[] { s }, q, edits ?? BrowseEdits.Empty, OriginAt(s, 0), GalacticOrbitModel.Default, ut, 7);
        }

        [Fact]
        public void Unfiltered_ListsEveryStar_SortedByDistance_WithOriginFirst()
        {
            var snap = Build(StarListQuery.Default);
            var s = Sector(Outer);
            Assert.True(s.Count > 50, "fixture sector should hold some stars, has " + s.Count);
            Assert.Equal(s.Count, snap.Count);
            Assert.Equal(s.Count, snap.TotalStars);
            Assert.Equal(7, snap.Generation);
            Assert.Equal(0, snap.GetRow(0).StarIndex);
            Assert.True(snap.GetRow(0).IsCurrent);
            Assert.Equal(0, snap.DistanceAt(0), 9);
            for (int i = 1; i < snap.Count; i++) Assert.True(snap.DistanceAt(i) >= snap.DistanceAt(i - 1));
            Assert.Equal(BrowseFormat.Count(s.Count, "star", "stars"), snap.CountText);
        }

        [Fact]
        public void Distances_MatchGalaxyPositionAtEpoch()
        {
            var s = Sector(Outer);
            var snap = Build(StarListQuery.Default);
            var origin = GalaxyPosition.Of(s[0]);
            for (int i = 0; i < Math.Min(40, snap.Count); i++)
            {
                StarRow row = snap.GetRow(i);
                Assert.Equal(origin.DistanceLy(GalaxyPosition.Of(row.Record), P), row.DistanceLy, 9);
            }
        }

        [Fact]
        public void Row_CarriesNamesClassMassRegionAndSubLine()
        {
            var s = Sector(Outer);
            var renamed = s[3].Id;
            var snap = Build(StarListQuery.Default, Edits((renamed, "Hjalmar's Star", true)));
            StarRow r = snap.GetRow(snap.IndexOf(renamed));
            Assert.Equal("Hjalmar's Star", r.DisplayName);
            Assert.Equal(s[3].CatalogName, r.CatalogName);
            Assert.True(r.IsRenamed);
            Assert.True(r.IsFavorite);
            Assert.Equal(s[3].SpectralClass, r.Class);
            Assert.Equal(s[3].MassSolar, r.MassSolar);
            Assert.Equal(Regions.Classify(Outer).FullName, r.RegionName);
            Assert.EndsWith(" Msun · #3", r.SubLine);
            StarRow plain = snap.GetRow(snap.IndexOf(s[4].Id));
            Assert.False(plain.IsRenamed);
            Assert.False(plain.IsFavorite);
        }

        [Fact]
        public void ClassChips_FilterByClass()
        {
            var s = Sector(Outer);
            var set = SpectralClassSet.Of(SpectralClass.K, SpectralClass.G);
            var snap = Build(new StarListQuery(classes: set));
            int expected = Enumerable.Range(0, s.Count).Count(i => s[i].SpectralClass == SpectralClass.K || s[i].SpectralClass == SpectralClass.G);
            Assert.Equal(expected, snap.Count);
            for (int i = 0; i < snap.Count; i++) Assert.True(set.Allows(snap.GetRow(i).Class));
            Assert.True(SpectralClassSet.All.Allows(SpectralClass.O));
            Assert.False(set.Toggle(SpectralClass.K).IsSelected(SpectralClass.K));
            Assert.Contains("of", snap.CountText);
        }

        [Fact]
        public void FavoritesOnly_AndFavoritesFirst()
        {
            var s = Sector(Outer);
            int far = s.Count - 1;
            var edits = Edits((s[far].Id, null, true), (s[5].Id, null, true));
            var only = Build(new StarListQuery(favoritesOnly: true), edits);
            Assert.Equal(2, only.Count);
            Assert.True(only.GetRow(0).IsFavorite && only.GetRow(1).IsFavorite);

            var first = Build(new StarListQuery(favoritesFirst: true), edits);
            Assert.True(first.GetRow(0).IsFavorite);
            Assert.True(first.GetRow(1).IsFavorite);
            Assert.False(first.GetRow(2).IsFavorite);
            Assert.True(first.DistanceAt(0) <= first.DistanceAt(1));
        }

        [Fact]
        public void Search_IsCaseInsensitive_AndFindsRenamedAndCatalogueNames()
        {
            var s = Sector(Outer);
            var edits = Edits((s[11].Id, "Lantern", false));
            Assert.Equal(1, Build(new StarListQuery("lANTer"), edits).Count);
            Assert.Equal(s[11].Id, Build(new StarListQuery("lantern"), edits).IdAt(0));

            // The renamed star's catalogue name still matches.
            var byCat = Build(new StarListQuery(s[11].CatalogName.ToLowerInvariant()), edits);
            Assert.Contains(Enumerable.Range(0, byCat.Count), i => byCat.IdAt(i).Equals(s[11].Id));

            // "#n" is an exact index.
            var exact = Build(new StarListQuery("#11"));
            Assert.Equal(1, exact.Count);
            Assert.Equal(11, exact.GetRow(0).StarIndex);

            // Fragments with '/' match VBIDs.
            string vbid = s[11].Id.ToString();
            var byVbid = Build(new StarListQuery(vbid.Substring(vbid.IndexOf("/S", StringComparison.Ordinal)).ToLowerInvariant()));
            Assert.Contains(Enumerable.Range(0, byVbid.Count), i => byVbid.IdAt(i).Equals(s[11].Id));

            Assert.Equal(0, Build(new StarListQuery("no such star")).Count);
        }

        [Fact]
        public void Sorts_HonourDirection_AndBreakTiesByVbid()
        {
            var s = Sector(Outer);
            foreach (StarSortKey key in Enum.GetValues(typeof(StarSortKey)))
            foreach (bool desc in new[] { false, true })
            {
                var snap = Build(new StarListQuery(sort: key, descending: desc));
                Assert.Equal(s.Count, snap.Count);
                for (int i = 1; i < snap.Count; i++)
                {
                    StarRow a = snap.GetRow(i - 1), b = snap.GetRow(i);
                    int c = key switch
                    {
                        StarSortKey.Distance => a.DistanceLy.CompareTo(b.DistanceLy),
                        StarSortKey.Mass => a.MassSolar.CompareTo(b.MassSolar),
                        StarSortKey.Class => a.Class.CompareTo(b.Class),
                        _ => NaturalComparer.Compare(a.DisplayName, b.DisplayName),
                    };
                    if (desc) c = -c;
                    Assert.True(c < 0 || (c == 0 && a.StarIndex < b.StarIndex), $"{key} desc={desc} at {i}");
                }
            }
        }

        [Fact]
        public void NameSort_IsNatural()
        {
            var snap = Build(new StarListQuery(sort: StarSortKey.Name));
            Assert.Equal(0, snap.GetRow(0).StarIndex);
            Assert.Equal(1, snap.GetRow(1).StarIndex);
            Assert.Equal(2, snap.GetRow(2).StarIndex);
            Assert.True(NaturalComparer.Compare("PG 1.0.0-2", "PG 1.0.0-10") < 0);
            Assert.True(NaturalComparer.Compare("alpha", "Beta") < 0);
            Assert.True(NaturalComparer.Compare("a01", "a1") != 0);
        }

        [Fact]
        public void MultipleSectors_AreMergedAndDeduplicated()
        {
            var a = Sector(Outer);
            var b = Sector(new SectorCoord(121, 0, 0));
            var snap = StarListSnapshot.Build(new[] { b, a, b }, new StarListQuery(sort: StarSortKey.Name), BrowseEdits.Empty,
                OriginAt(a, 0), GalacticOrbitModel.Default, 0);
            Assert.Equal(a.Count + b.Count, snap.Count);
            Assert.Equal(new[] { a.Sector, b.Sector }, snap.Sectors);
            int ib = snap.IndexOf(b[0].Id);
            Assert.True(ib >= 0);
            Assert.Equal(b[0].Id, snap.IdAt(ib));
            Assert.Equal(-1, snap.IndexOf(new Vbid(Seed, new SectorCoord(5, 5, 5), 0)));
        }

        [Fact]
        public void LiveDistance_EqualsSnapshotDistanceAtBuildTime_AndMovesWithUt()
        {
            var snap = Build(StarListQuery.Default, ut: 1e9);
            var o = snap.OriginState(1e9);
            for (int i = 0; i < Math.Min(20, snap.Count); i++)
                Assert.Equal(snap.DistanceAt(i), snap.Live(i, o, 1e9).DistanceLy, 12);
            var later = snap.OriginState(1e13);
            Assert.NotEqual(snap.DistanceAt(5), snap.Live(5, later, 1e13).DistanceLy);
        }

        [Fact]
        public async Task DenseSector_BuildsWithinBudget()
        {
            var sw = Stopwatch.StartNew();
            var dense = Sector(Dense);
            double genMs = sw.Elapsed.TotalMilliseconds;
            Assert.True(dense.Count >= 15_000, "dense sector holds " + dense.Count);
            var edits = Edits((dense[17].Id, "Lantern", true), (dense[42].Id, "Hjalmar's Star", true));
            var origin = OriginAt(dense, 0);

            var queries = new[]
            {
                StarListQuery.Default,
                new StarListQuery(sort: StarSortKey.Name),
                new StarListQuery(sort: StarSortKey.Mass, descending: true, favoritesFirst: true),
                new StarListQuery("pg", SpectralClassSet.Of(SpectralClass.M, SpectralClass.K)),
            };
            foreach (var q in queries) StarListSnapshot.Build(new[] { dense }, q, edits, origin, GalacticOrbitModel.Default, 1e7); // warm up JIT

            double worst = 0;
            foreach (var q in queries)
            {
                // Best of three, run on a worker as the panel does.
                double best = double.MaxValue;
                for (int rep = 0; rep < 3; rep++)
                {
                    double ms = await Task.Run(() =>
                    {
                        var t = Stopwatch.StartNew();
                        StarListSnapshot.Build(new[] { dense }, q, edits, origin, GalacticOrbitModel.Default, 1e7);
                        return t.Elapsed.TotalMilliseconds;
                    });
                    best = Math.Min(best, ms);
                }
                _out.WriteLine($"{dense.Count} stars, sort {q.Sort}, search '{q.Search}': {best:0.0} ms");
                worst = Math.Max(worst, best);
            }
            _out.WriteLine($"generate + unpack sector: {genMs:0} ms");
            // Target is ~50 ms on a desktop; the bound is loose so shared CI runners do not flake.
            Assert.True(worst < 250, $"slowest build took {worst:0.0} ms");
        }

        [Fact]
        public void BuildRejectsNulls()
        {
            Assert.Throws<ArgumentNullException>(() => StarListSnapshot.Build(null!, StarListQuery.Default, BrowseEdits.Empty,
                OriginAt(Sector(Outer), 0), GalacticOrbitModel.Default, 0));
        }
    }
}
