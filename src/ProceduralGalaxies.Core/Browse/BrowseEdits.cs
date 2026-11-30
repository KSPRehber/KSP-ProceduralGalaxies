using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Delta;
using ProceduralGalaxies.Core.Model;

namespace ProceduralGalaxies.Core.Browse
{
    /// <summary>
    /// An immutable copy of the <see cref="DeltaLayer"/> (renames and favourites) that worker threads can read.
    /// <see cref="DeltaLayer"/> is main-thread only, so the panel captures one of these on the main thread whenever the
    /// layer changes (it is small) and hands it to list builds. Star edits are indexed by (seed, sector, index), so a
    /// 20 000-star list looks them up without building a VBID per star.
    /// </summary>
    public sealed class BrowseEdits
    {
        private readonly Dictionary<Vbid, BodyEdit> _all;
        private readonly Dictionary<SectorKey, Dictionary<int, BodyEdit>> _stars;
        private readonly Vbid[] _favorites;

        private BrowseEdits(Dictionary<Vbid, BodyEdit> all)
        {
            _all = all;
            _stars = new Dictionary<SectorKey, Dictionary<int, BodyEdit>>();
            var favs = new List<Vbid>();
            foreach (var kv in all)
            {
                if (kv.Value.Favorite) favs.Add(kv.Key);
                if (kv.Key.Depth != 0) continue;
                var key = new SectorKey(kv.Key.Seed, kv.Key.Sector);
                if (!_stars.TryGetValue(key, out var inner))
                {
                    inner = new Dictionary<int, BodyEdit>();
                    _stars[key] = inner;
                }
                inner[kv.Key.StarIndex] = kv.Value;
            }
            favs.Sort((a, b) => string.CompareOrdinal(a.ToString(), b.ToString()));
            _favorites = favs.ToArray();
        }

        public static BrowseEdits Empty { get; } = new BrowseEdits(new Dictionary<Vbid, BodyEdit>());

        /// <summary>Copies the layer. Main thread only (the layer is not thread-safe). Cost is linear in the number of edits.</summary>
        public static BrowseEdits Capture(DeltaLayer layer)
        {
            if (layer == null) throw new ArgumentNullException(nameof(layer));
            return FromEntries(layer.Entries());
        }

        /// <summary>Builds a snapshot from (VBID, edit) pairs; empty edits are ignored.</summary>
        public static BrowseEdits FromEntries(IEnumerable<KeyValuePair<Vbid, BodyEdit>> entries)
        {
            var all = new Dictionary<Vbid, BodyEdit>();
            foreach (var kv in entries)
                if (kv.Key != null && kv.Value != null && !kv.Value.IsEmpty) all[kv.Key] = kv.Value;
            return new BrowseEdits(all);
        }

        /// <summary>Number of edited stars and bodies.</summary>
        public int Count => _all.Count;

        public BodyEdit? Get(Vbid id) => _all.TryGetValue(id, out var e) ? e : null;

        public string? CustomName(Vbid id) => Get(id)?.CustomName;

        public bool IsFavorite(Vbid id) => Get(id)?.Favorite ?? false;

        /// <summary>The custom name if set, otherwise <paramref name="generatedName"/>.</summary>
        public string DisplayName(Vbid id, string generatedName) => CustomName(id) ?? generatedName;

        /// <summary>Every favourite (stars and bodies, any seed), in ordinal VBID order.</summary>
        public IReadOnlyList<Vbid> Favorites => _favorites;

        /// <summary>Star edits of one sector keyed by star index, or null if it has none.</summary>
        internal IReadOnlyDictionary<int, BodyEdit>? StarsIn(ulong seed, SectorCoord sector) =>
            _stars.TryGetValue(new SectorKey(seed, sector), out var d) ? d : null;

        private readonly struct SectorKey : IEquatable<SectorKey>
        {
            private readonly ulong _seed;
            private readonly SectorCoord _sector;

            public SectorKey(ulong seed, SectorCoord sector)
            {
                _seed = seed;
                _sector = sector;
            }

            public bool Equals(SectorKey o) => _seed == o._seed && _sector == o._sector;
            public override bool Equals(object? obj) => obj is SectorKey o && Equals(o);
            public override int GetHashCode() => unchecked(_sector.GetHashCode() * 31 ^ _seed.GetHashCode());
        }
    }
}
