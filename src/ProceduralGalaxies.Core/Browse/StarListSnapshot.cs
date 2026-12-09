using System;
using System.Collections.Generic;
using System.Globalization;
using ProceduralGalaxies.Core.Delta;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.Browse
{
    /// <summary>One row of the star list, built on demand for a visible slot.</summary>
    public readonly struct StarRow
    {
        internal StarRow(StarRecord record, string displayName, string catalogName, double distanceLy, string regionName, bool favorite, bool current)
        {
            Record = record;
            DisplayName = displayName;
            CatalogName = catalogName;
            DistanceLy = distanceLy;
            RegionName = regionName;
            IsFavorite = favorite;
            IsCurrent = current;
        }

        public StarRecord Record { get; }
        public Vbid Id => Record.Id;
        public SectorCoord Sector => Record.Id.Sector;
        public int StarIndex => Record.Id.StarIndex;

        /// <summary>The player's name if renamed, otherwise the catalogue name.</summary>
        public string DisplayName { get; }

        /// <summary>"PG 12.-3.0-17".</summary>
        public string CatalogName { get; }

        public bool IsRenamed => !ReferenceEquals(DisplayName, CatalogName);
        public SpectralClass Class => Record.SpectralClass;
        public double MassSolar => Record.MassSolar;

        /// <summary>Distance from the origin at the snapshot's UT (ly). Use <see cref="StarListSnapshot.Live"/> for the ticking value.</summary>
        public double DistanceLy { get; }

        /// <summary>Region of the star's sector ("Kerdun Arm, outer reach"); empty without a region map.</summary>
        public string RegionName { get; }

        public bool IsFavorite { get; }

        /// <summary>True for the origin's star (the current system).</summary>
        public bool IsCurrent { get; }

        /// <summary>Secondary line: "K · 0.71 Msun · #17".</summary>
        public string SubLine =>
            GalacticCentre.IsCentre(Id)
                ? BrowseFormat.StarBadge(Class, StarKind.BlackHole) + BrowseFormat.Dot + BrowseFormat.SolarMass(MassSolar)
                : BrowseFormat.ClassShort(Class) + BrowseFormat.Dot + BrowseFormat.SolarMass(MassSolar) + BrowseFormat.Dot + "#" +
                  StarIndex.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// An immutable, filtered and sorted view of the stars of one or more sectors (ui-design §5.2): an index array plus the
    /// distance of each row at the build's UT. <see cref="Build"/> is pure and thread-safe, so run it on a worker; the
    /// panel swaps the result in (dropping it if its <see cref="Generation"/> is stale) and binds only visible rows with
    /// <see cref="GetRow"/>, then calls <see cref="Live"/> per visible row on each tick.
    /// </summary>
    public sealed class StarListSnapshot
    {
        private readonly SectorStars[] _sources;
        private readonly int[] _offsets;
        private readonly int[] _view;            // row ids (offset + star index)
        private readonly double[] _distance;     // by view position
        private readonly string?[] _customNames; // by row id; null when not renamed
        private readonly bool[] _favorite;       // by row id

        private StarListSnapshot(SectorStars[] sources, int[] offsets, int[] view, double[] distance, string?[] customNames, bool[] favorite,
            StarListQuery query, BrowseOrigin origin, GalacticOrbitModel model, double ut, long generation, int total)
        {
            _sources = sources;
            _offsets = offsets;
            _view = view;
            _distance = distance;
            _customNames = customNames;
            _favorite = favorite;
            Query = query;
            Origin = origin;
            Model = model;
            Ut = ut;
            Generation = generation;
            TotalStars = total;
        }

        /// <summary>The token passed to <see cref="Build"/>, for dropping stale results.</summary>
        public long Generation { get; }

        public StarListQuery Query { get; }
        public BrowseOrigin Origin { get; }
        public GalacticOrbitModel Model { get; }

        /// <summary>UT the distances (and the distance sort) were computed at.</summary>
        public double Ut { get; }

        /// <summary>Rows after filtering.</summary>
        public int Count => _view.Length;

        /// <summary>Stars in all listed sectors before filtering.</summary>
        public int TotalStars { get; }

        /// <summary>The listed sectors, in ascending (x, y, z) order.</summary>
        public IReadOnlyList<SectorCoord> Sectors
        {
            get
            {
                var s = new SectorCoord[_sources.Length];
                for (int i = 0; i < s.Length; i++) s[i] = _sources[i].Sector;
                return s;
            }
        }

        /// <summary>"19,017 stars", or "312 of 19,017 stars" while filtered.</summary>
        public string CountText =>
            Count == TotalStars ? BrowseFormat.Count(TotalStars, "star", "stars") : BrowseFormat.Count(Count) + " of " + BrowseFormat.Count(TotalStars, "star", "stars");

        /// <summary>
        /// Filters and sorts the stars of <paramref name="sectors"/>. Pure and thread-safe; about 20 000 rows take a few
        /// milliseconds. Duplicate sectors are listed once.
        /// </summary>
        /// <param name="sectors">Pre-generated sectors (cache them per sector).</param>
        /// <param name="query">Filter and sort.</param>
        /// <param name="edits">Renames and favourites captured on the main thread.</param>
        /// <param name="origin">Where distances are measured from.</param>
        /// <param name="model">Galactic rotation for distances at <paramref name="ut"/>.</param>
        /// <param name="ut">Universal time (s).</param>
        /// <param name="generation">Request token, echoed in <see cref="Generation"/>.</param>
        public static StarListSnapshot Build(IReadOnlyList<SectorStars> sectors, StarListQuery query, BrowseEdits edits, BrowseOrigin origin,
            GalacticOrbitModel model, double ut, long generation = 0)
        {
            if (sectors == null) throw new ArgumentNullException(nameof(sectors));
            if (query == null) throw new ArgumentNullException(nameof(query));
            if (edits == null) throw new ArgumentNullException(nameof(edits));
            if (origin == null) throw new ArgumentNullException(nameof(origin));
            if (model == null) throw new ArgumentNullException(nameof(model));

            SectorStars[] sources = SortedDistinct(sectors);
            var offsets = new int[sources.Length];
            int total = 0;
            for (int s = 0; s < sources.Length; s++)
            {
                offsets[s] = total;
                total += sources[s].Count;
            }

            var customNames = new string?[total];
            var favorite = new bool[total];
            var distById = new double[total];
            var pass = new int[total];
            int passCount = 0;

            GalacticState o = origin.StateAt(model, ut);
            string search = query.Search;
            bool searching = search.Length > 0;
            bool vbidSearch = searching && search.IndexOf('/') >= 0;
            int exactIndex = -1;
            if (searching && search[0] == '#' && int.TryParse(search.Substring(1), NumberStyles.None, CultureInfo.InvariantCulture, out int ix))
                exactIndex = ix;
            SpectralClassSet classes = query.Classes;

            for (int s = 0; s < sources.Length; s++)
            {
                SectorStars src = sources[s];
                IReadOnlyDictionary<int, BodyEdit>? sectorEdits = edits.StarsIn(src.Seed, src.Sector);
                string? vbidPrefix = vbidSearch ? "G" + src.Seed.ToString("X16", CultureInfo.InvariantCulture) + "/S" + src.Sector + "/" : null;
                int n = src.Count, offset = offsets[s];
                for (int i = 0; i < n; i++)
                {
                    // A special system has no spectral class: it shows only while no class filter is set.
                    if (src.IsSpecial ? !classes.IsAll : !classes.Allows(src.Class[i])) continue;
                    int starIndex = src.IsSpecial ? src.StarIndexAt(i) : i;
                    BodyEdit? edit = null;
                    if (sectorEdits != null && sectorEdits.TryGetValue(starIndex, out BodyEdit? e)) edit = e;
                    bool fav = edit != null && edit.Favorite;
                    if (query.FavoritesOnly && !fav) continue;
                    string? custom = edit?.CustomName;
                    if (searching)
                    {
                        bool hit;
                        if (exactIndex >= 0) hit = starIndex == exactIndex;
                        else
                            hit = src.CatalogNames[i].IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0
                                  || (custom != null && custom.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0)
                                  || (vbidPrefix != null && (vbidPrefix + starIndex.ToString(CultureInfo.InvariantCulture)).IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0);
                        if (!hit) continue;
                    }
                    int id = offset + i;
                    customNames[id] = custom;
                    favorite[id] = fav;
                    distById[id] = StarMotion.Compute(model, o, src.X[i], src.Y[i], src.Z[i], ut).DistanceLy;
                    pass[passCount++] = id;
                }
            }

            var view = new int[passCount];
            Array.Copy(pass, view, passCount);
            Array.Sort(view, MakeComparison(query, sources, offsets, customNames, favorite, distById));

            var distance = new double[passCount];
            for (int k = 0; k < passCount; k++) distance[k] = distById[view[k]];
            return new StarListSnapshot(sources, offsets, view, distance, customNames, favorite, query, origin, model, ut, generation, total);
        }

        /// <summary>The row at view position <paramref name="index"/> (0 ≤ index &lt; <see cref="Count"/>).</summary>
        public StarRow GetRow(int index)
        {
            int id = _view[index];
            Locate(id, out SectorStars src, out int star);
            string cat = src.CatalogNames[star];
            StarRecord rec = src[star];
            bool current = Origin.StarId != null && Origin.StarId.Equals(rec.Id);
            return new StarRow(rec, _customNames[id] ?? cat, cat, _distance[index], src.Region?.FullName ?? "", _favorite[id], current);
        }

        /// <summary>The VBID at view position <paramref name="index"/> without building the whole row.</summary>
        public Vbid IdAt(int index)
        {
            Locate(_view[index], out SectorStars src, out int star);
            return src[star].Id;
        }

        /// <summary>Distance at the snapshot's UT (ly), by view position.</summary>
        public double DistanceAt(int index) => _distance[index];

        /// <summary>View position of a star, or −1 when it is not listed (filtered out or another sector). Linear in <see cref="Count"/>; use it on swap, not per tick.</summary>
        public int IndexOf(Vbid id)
        {
            if (id == null || id.Depth != 0) return -1;
            for (int s = 0; s < _sources.Length; s++)
            {
                SectorStars src = _sources[s];
                if (src.Seed != id.Seed || src.Sector != id.Sector) continue;
                if (src.IsSpecial != GalaxyObjects.IsReservedIndex(id.StarIndex)) continue;
                int row = id.StarIndex;
                if (src.IsSpecial)
                {
                    row = -1;
                    for (int i = 0; i < src.Count; i++)
                        if (src.StarIndexAt(i) == id.StarIndex) row = i;
                    if (row < 0) continue;
                }
                else if (row >= src.Count) return -1;
                int rowId = _offsets[s] + row;
                for (int k = 0; k < _view.Length; k++)
                    if (_view[k] == rowId) return k;
                return -1;
            }
            return -1;
        }

        /// <summary>
        /// Live values (distance, relative speed, range rate, galactic longitude) of the row at <paramref name="index"/>.
        /// Compute <paramref name="origin"/> once per tick with <c>Origin.StateAt(Model, ut)</c>. Thread-safe and allocation-free.
        /// </summary>
        public StarMotion Live(int index, in GalacticState origin, double ut)
        {
            Locate(_view[index], out SectorStars src, out int star);
            return StarMotion.Compute(Model, origin, src.X[star], src.Y[star], src.Z[star], ut);
        }

        /// <summary>The origin's state at <paramref name="ut"/>, for <see cref="Live"/>.</summary>
        public GalacticState OriginState(double ut) => Origin.StateAt(Model, ut);

        private void Locate(int id, out SectorStars src, out int star)
        {
            int lo = 0, hi = _offsets.Length - 1;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) >> 1;
                if (_offsets[mid] <= id) lo = mid;
                else hi = mid - 1;
            }
            src = _sources[lo];
            star = id - _offsets[lo];
        }

        private static SectorStars[] SortedDistinct(IReadOnlyList<SectorStars> sectors)
        {
            var list = new List<SectorStars>(sectors.Count);
            foreach (var s in sectors)
            {
                if (s == null) throw new ArgumentException("Null sector.", nameof(sectors));
                bool dup = false;
                foreach (var t in list)
                    if (t.Seed == s.Seed && t.Sector == s.Sector && t.IsSpecial == s.IsSpecial) { dup = true; break; }
                if (!dup) list.Add(s);
            }
            list.Sort((a, b) => CompareSector(a, b));
            return list.ToArray();
        }

        private static int CompareSector(SectorStars a, SectorStars b)
        {
            int c = a.Seed.CompareTo(b.Seed);
            if (c != 0) return c;
            c = a.Sector.X.CompareTo(b.Sector.X);
            if (c != 0) return c;
            c = a.Sector.Y.CompareTo(b.Sector.Y);
            if (c != 0) return c;
            c = a.Sector.Z.CompareTo(b.Sector.Z);
            return c != 0 ? c : a.IsSpecial.CompareTo(b.IsSpecial);
        }

        private static Comparison<int> MakeComparison(StarListQuery q, SectorStars[] sources, int[] offsets, string?[] customNames, bool[] favorite, double[] dist)
        {
            // Row ids increase with (sector, index), i.e. VBID order, so "a.CompareTo(b)" is the VBID tie-break.
            bool favFirst = q.FavoritesFirst;
            int sign = q.Descending ? -1 : 1;
            switch (q.Sort)
            {
                case StarSortKey.Name:
                {
                    // Unrenamed stars carry catalogue names "PG <sector>-<index>". Two of them compare (naturally) by
                    // sector prefix, then by index, so that case skips string comparison; renamed rows compare as text.
                    var names = new string[dist.Length];
                    var source = new int[dist.Length];
                    var catalogue = new bool[dist.Length]; // an unrenamed generated star: "PG <sector>-<index>"
                    var sourceRank = SourceRanks(sources);
                    for (int s = 0; s < sources.Length; s++)
                    {
                        int off = offsets[s];
                        string[] cats = sources[s].CatalogNames;
                        for (int i = 0; i < cats.Length; i++)
                        {
                            names[off + i] = customNames[off + i] ?? cats[i];
                            source[off + i] = s;
                            catalogue[off + i] = customNames[off + i] == null && !sources[s].IsSpecial;
                        }
                    }
                    return (a, b) =>
                    {
                        int c = FavRank(favFirst, favorite, a, b);
                        if (c != 0) return c;
                        if (catalogue[a] && catalogue[b])
                        {
                            int sa = source[a], sb = source[b];
                            c = sa == sb ? (a - offsets[sa]).CompareTo(b - offsets[sb]) : sourceRank[sa].CompareTo(sourceRank[sb]);
                        }
                        else c = NaturalComparer.Compare(names[a], names[b]);
                        c *= sign;
                        return c != 0 ? c : a.CompareTo(b);
                    };
                }
                case StarSortKey.Mass:
                case StarSortKey.Class:
                {
                    var mass = new double[dist.Length];
                    var cls = new int[dist.Length];
                    for (int s = 0; s < sources.Length; s++)
                    {
                        int off = offsets[s];
                        SectorStars src = sources[s];
                        for (int i = 0; i < src.Count; i++)
                        {
                            mass[off + i] = src.MassSolar[i];
                            cls[off + i] = (int)src.Class[i];
                        }
                    }
                    if (q.Sort == StarSortKey.Mass)
                        return (a, b) =>
                        {
                            int c = FavRank(favFirst, favorite, a, b);
                            if (c != 0) return c;
                            c = sign * mass[a].CompareTo(mass[b]);
                            return c != 0 ? c : a.CompareTo(b);
                        };
                    return (a, b) =>
                    {
                        int c = FavRank(favFirst, favorite, a, b);
                        if (c != 0) return c;
                        c = sign * cls[a].CompareTo(cls[b]);
                        return c != 0 ? c : a.CompareTo(b);
                    };
                }
                default:
                    return (a, b) =>
                    {
                        int c = FavRank(favFirst, favorite, a, b);
                        if (c != 0) return c;
                        c = sign * dist[a].CompareTo(dist[b]);
                        return c != 0 ? c : a.CompareTo(b);
                    };
            }
        }

        /// <summary>Rank of each source by the natural order of its catalogue prefix "PG x.y.z-".</summary>
        private static int[] SourceRanks(SectorStars[] sources)
        {
            var order = new int[sources.Length];
            for (int i = 0; i < order.Length; i++) order[i] = i;
            Array.Sort(order, (a, b) =>
            {
                int c = NaturalComparer.Compare("PG " + sources[a].Sector + "-", "PG " + sources[b].Sector + "-");
                return c != 0 ? c : a.CompareTo(b);
            });
            var rank = new int[sources.Length];
            for (int r = 0; r < order.Length; r++) rank[order[r]] = r;
            return rank;
        }

        private static int FavRank(bool favFirst, bool[] favorite, int a, int b) =>
            !favFirst || favorite[a] == favorite[b] ? 0 : favorite[a] ? -1 : 1;
    }

    /// <summary>
    /// Case-insensitive "natural" string order: digit runs compare by value, so "PG 1.0.0-2" sorts before "PG 1.0.0-10".
    /// Falls back to ordinal order for full ties, so the order is total and culture-independent.
    /// </summary>
    public static class NaturalComparer
    {
        public static int Compare(string? a, string? b)
        {
            if (ReferenceEquals(a, b)) return 0;
            if (a == null) return -1;
            if (b == null) return 1;
            int i = 0, j = 0;
            while (i < a.Length && j < b.Length)
            {
                char ca = a[i], cb = b[j];
                if (IsDigit(ca) && IsDigit(cb))
                {
                    int si = i, sj = j;
                    while (si < a.Length && a[si] == '0') si++;
                    while (sj < b.Length && b[sj] == '0') sj++;
                    int ei = si, ej = sj;
                    while (ei < a.Length && IsDigit(a[ei])) ei++;
                    while (ej < b.Length && IsDigit(b[ej])) ej++;
                    int la = ei - si, lb = ej - sj;
                    if (la != lb) return la < lb ? -1 : 1;
                    for (int k = 0; k < la; k++)
                        if (a[si + k] != b[sj + k]) return a[si + k] < b[sj + k] ? -1 : 1;
                    i = ei;
                    j = ej;
                    continue;
                }
                char ua = char.ToUpperInvariant(ca), ub = char.ToUpperInvariant(cb);
                if (ua != ub) return ua < ub ? -1 : 1;
                i++;
                j++;
            }
            int rest = (a.Length - i).CompareTo(b.Length - j);
            return rest != 0 ? rest : string.CompareOrdinal(a, b);
        }

        private static bool IsDigit(char c) => c >= '0' && c <= '9';
    }
}
