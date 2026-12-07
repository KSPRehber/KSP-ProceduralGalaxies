using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Model;

namespace ProceduralGalaxies.Core.Browse
{
    /// <summary>One star offered as a destination in the Travel tab when none is set (docs/p4-plan.md step 5).</summary>
    public sealed class TravelPick
    {
        public TravelPick(Vbid id, string name, SpectralClass spectralClass, double distanceLy, bool favorite)
        {
            Id = id;
            Name = name;
            Class = spectralClass;
            DistanceLy = distanceLy;
            IsFavorite = favorite;
        }

        public Vbid Id { get; }
        public string Name { get; }
        public SpectralClass Class { get; }
        public double DistanceLy { get; }
        public bool IsFavorite { get; }

        /// <summary>"G star · 4.21 ly".</summary>
        public string SubLine => Class + " star · " + BrowseFormat.LightYears(DistanceLy);
    }

    /// <summary>
    /// The Travel tab's choices when no destination is set (docs/p4-plan.md step 5): the favourite stars by distance, then the
    /// nearest stars that are not favourites. The current system is never offered. Runs on a worker: it may generate up to 27
    /// sectors.
    /// </summary>
    public sealed class TravelPicks
    {
        private TravelPicks(IReadOnlyList<TravelPick> favorites, IReadOnlyList<TravelPick> nearest)
        {
            Favorites = favorites;
            Nearest = nearest;
        }

        public IReadOnlyList<TravelPick> Favorites { get; }
        public IReadOnlyList<TravelPick> Nearest { get; }

        /// <summary>
        /// The picks seen from <paramref name="origin"/> at <paramref name="ut"/>. <paramref name="sector"/> returns a sector's
        /// stars (the caller's cache). The nearest are looked for in the origin's sector and in each neighbouring sector that
        /// could hold a star closer than the <paramref name="nearest"/>-th found so far.
        /// </summary>
        public static TravelPicks Build(BrowseEdits edits, Generation.SectorGenerator stars, Func<SectorCoord, SectorStars> sector, BrowseOrigin origin,
            GalacticOrbitModel model, double ut, int nearest = 12)
        {
            if (edits == null) throw new ArgumentNullException(nameof(edits));
            if (stars == null) throw new ArgumentNullException(nameof(stars));
            if (sector == null) throw new ArgumentNullException(nameof(sector));
            if (origin == null) throw new ArgumentNullException(nameof(origin));
            if (model == null) throw new ArgumentNullException(nameof(model));
            Vbid? here = origin.StarId;

            var favorites = new List<TravelPick>();
            var favoriteIds = new HashSet<Vbid>();
            FavoritesView fav = FavoritesView.Build(edits, stars, null, FavoriteKindFilter.Stars, FavoriteSort.Distance, origin, model, ut);
            foreach (FavoriteGroup g in fav.Groups)
                foreach (FavoriteRow r in g.Rows)
                {
                    if (r.IsBody || (here != null && here.Equals(r.Id))) continue;
                    favoriteIds.Add(r.Id);
                    favorites.Add(new TravelPick(r.Id, r.Name, r.Star.SpectralClass, r.DistanceLy, true));
                }
            favorites.Sort((a, b) => a.DistanceLy.CompareTo(b.DistanceLy));

            var picks = new List<TravelPick>();
            if (nearest > 0)
            {
                GalaxyPosition at = origin.Position;
                double size = stars.Parameters.SectorSizeLy;
                // The origin's own sector first, then the neighbours that can still hold a closer star.
                var sectors = new List<SectorStars> { sector(at.Sector) };
                picks = FindNearest(sectors, edits, origin, model, ut, here, favoriteIds, nearest);
                double reach = picks.Count < nearest ? double.PositiveInfinity : picks[picks.Count - 1].DistanceLy;
                // Galactic rotation moves stars against the epoch grid: a margin of a few light-years covers any plausible skip.
                const double marginLy = 4;
                bool added = false;
                for (int dx = -1; dx <= 1; dx++)
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dz = -1; dz <= 1; dz++)
                        {
                            if (dx == 0 && dy == 0 && dz == 0) continue;
                            double gx = Gap(dx, at.LocalXLy, size), gy = Gap(dy, at.LocalYLy, size), gz = Gap(dz, at.LocalZLy, size);
                            if (Math.Sqrt(gx * gx + gy * gy + gz * gz) > reach + marginLy) continue;
                            sectors.Add(sector(new SectorCoord(at.Sector.X + dx, at.Sector.Y + dy, at.Sector.Z + dz)));
                            added = true;
                        }
                if (added) picks = FindNearest(sectors, edits, origin, model, ut, here, favoriteIds, nearest);
            }
            return new TravelPicks(favorites, picks);
        }

        private static List<TravelPick> FindNearest(IReadOnlyList<SectorStars> sectors, BrowseEdits edits, BrowseOrigin origin, GalacticOrbitModel model,
            double ut, Vbid? here, HashSet<Vbid> skip, int n)
        {
            StarListSnapshot snap = StarListSnapshot.Build(sectors, StarListQuery.Default.WithSort(StarSortKey.Distance, false), edits, origin, model, ut);
            var list = new List<TravelPick>(n);
            for (int i = 0; i < snap.Count && list.Count < n; i++)
            {
                StarRow r = snap.GetRow(i);
                if (r.IsCurrent || (here != null && here.Equals(r.Id)) || skip.Contains(r.Id)) continue;
                list.Add(new TravelPick(r.Id, r.DisplayName, r.Class, r.DistanceLy, false));
            }
            return list;
        }

        /// <summary>Distance from a local coordinate to the neighbouring sector on one axis (0 for the same column).</summary>
        private static double Gap(int d, double local, double size) => d < 0 ? local : d > 0 ? size - local : 0;
    }
}
