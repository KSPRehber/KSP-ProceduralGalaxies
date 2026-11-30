using System;
using ProceduralGalaxies.Core.Model;

namespace ProceduralGalaxies.Core.Browse
{
    /// <summary>Sort keys of the Galaxy star list.</summary>
    public enum StarSortKey
    {
        Distance,
        Name,
        Class,
        Mass,
    }

    /// <summary>The set of class chips that are on. <see cref="All"/> (no chip on) lets every class through.</summary>
    public readonly struct SpectralClassSet : IEquatable<SpectralClassSet>
    {
        private readonly int _mask;

        private SpectralClassSet(int mask)
        {
            _mask = mask;
        }

        /// <summary>No chip selected: every class passes (the "All" chip).</summary>
        public static SpectralClassSet All => default;

        public static SpectralClassSet Of(params SpectralClass[] classes)
        {
            int m = 0;
            foreach (var c in classes) m |= Bit(c);
            return new SpectralClassSet(m);
        }

        public bool IsAll => _mask == 0;

        /// <summary>True when the chip for <paramref name="c"/> is on (false for every chip while <see cref="IsAll"/>).</summary>
        public bool IsSelected(SpectralClass c) => (_mask & Bit(c)) != 0;

        /// <summary>True when a star of class <paramref name="c"/> passes the filter.</summary>
        public bool Allows(SpectralClass c) => _mask == 0 || (_mask & Bit(c)) != 0;

        /// <summary>The set with chip <paramref name="c"/> flipped.</summary>
        public SpectralClassSet Toggle(SpectralClass c) => new SpectralClassSet(_mask ^ Bit(c));

        public bool Equals(SpectralClassSet o) => _mask == o._mask;
        public override bool Equals(object? obj) => obj is SpectralClassSet o && Equals(o);
        public override int GetHashCode() => _mask;

        private static int Bit(SpectralClass c) => 1 << (int)c;
    }

    /// <summary>
    /// Filter and sort settings of the star list. Immutable: the panel makes a new one when a chip, the search text or the
    /// sort changes, and starts a new build.
    /// </summary>
    public sealed class StarListQuery
    {
        /// <param name="search">
        /// Case-insensitive substring of the display name (renamed names included) or the catalogue name. Text containing
        /// "/" is also matched against the VBID. Blank shows everything. Check <see cref="JumpTarget.TryParse"/> first:
        /// a pasted VBID or sector navigates instead of filtering.
        /// </param>
        /// <param name="classes">Class chips; <see cref="SpectralClassSet.All"/> for no class filter.</param>
        /// <param name="favoritesOnly">Only favourites.</param>
        /// <param name="sort">Primary sort key.</param>
        /// <param name="descending">Reverse the primary key. Ties are always broken by ascending VBID (sector, then index).</param>
        /// <param name="favoritesFirst">Favourites sort above everything else (the Settings switch).</param>
        public StarListQuery(string? search = null, SpectralClassSet classes = default, bool favoritesOnly = false,
            StarSortKey sort = StarSortKey.Distance, bool descending = false, bool favoritesFirst = false)
        {
            Search = search == null ? "" : search.Trim();
            Classes = classes;
            FavoritesOnly = favoritesOnly;
            Sort = sort;
            Descending = descending;
            FavoritesFirst = favoritesFirst;
        }

        public static StarListQuery Default { get; } = new StarListQuery();

        public string Search { get; }
        public SpectralClassSet Classes { get; }
        public bool FavoritesOnly { get; }
        public StarSortKey Sort { get; }
        public bool Descending { get; }
        public bool FavoritesFirst { get; }

        /// <summary>True when the query only re-orders (no filter), so the row count equals the sector's star count.</summary>
        public bool IsUnfiltered => Search.Length == 0 && Classes.IsAll && !FavoritesOnly;

        public StarListQuery WithSearch(string? search) => new StarListQuery(search, Classes, FavoritesOnly, Sort, Descending, FavoritesFirst);
        public StarListQuery WithClasses(SpectralClassSet classes) => new StarListQuery(Search, classes, FavoritesOnly, Sort, Descending, FavoritesFirst);
        public StarListQuery WithFavoritesOnly(bool on) => new StarListQuery(Search, Classes, on, Sort, Descending, FavoritesFirst);
        public StarListQuery WithSort(StarSortKey sort, bool descending) => new StarListQuery(Search, Classes, FavoritesOnly, sort, descending, FavoritesFirst);
        public StarListQuery WithFavoritesFirst(bool on) => new StarListQuery(Search, Classes, FavoritesOnly, Sort, Descending, on);
    }
}
