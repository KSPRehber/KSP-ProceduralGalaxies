using System;
using System.Collections.Generic;
using System.Linq;
using ProceduralGalaxies.Core.Model;

namespace ProceduralGalaxies.Core.Delta
{
    /// <summary>
    /// Player edits (renames, favourites) layered over the seed, keyed by VBID. The galaxy itself
    /// is never stored; only this small layer is. Not thread-safe: use from the main thread.
    /// The KSP plugin persists it through ConfigNode via <see cref="Entries"/> and <see cref="Load"/>.
    /// </summary>
    public sealed class DeltaLayer
    {
        private readonly Dictionary<Vbid, BodyEdit> _edits = new Dictionary<Vbid, BodyEdit>();

        public event Action<Vbid>? Changed;

        public int Count => _edits.Count;

        public BodyEdit? Get(Vbid id) => _edits.TryGetValue(id, out BodyEdit? e) ? e : null;

        public bool IsFavorite(Vbid id) => Get(id)?.Favorite ?? false;

        /// <summary>Custom name if the player set one, otherwise <paramref name="generatedName"/>.</summary>
        public string DisplayName(Vbid id, string generatedName) => Get(id)?.CustomName ?? generatedName;

        /// <summary>Sets or clears (null/blank) a custom name. Returns the stored, sanitized name.</summary>
        public string? Rename(Vbid id, string? name)
        {
            string? clean = NameSanitizer.Clean(name);
            Put(id, new BodyEdit(clean, IsFavorite(id)));
            return clean;
        }

        public void SetFavorite(Vbid id, bool favorite) => Put(id, new BodyEdit(Get(id)?.CustomName, favorite));

        public IEnumerable<Vbid> Favorites() => _edits.Where(kv => kv.Value.Favorite).Select(kv => kv.Key);

        /// <summary>All edits in a stable (ordinal VBID) order, for saving.</summary>
        public IEnumerable<KeyValuePair<Vbid, BodyEdit>> Entries() =>
            _edits.OrderBy(kv => kv.Key.ToString(), StringComparer.Ordinal);

        /// <summary>Replaces the contents, e.g. from a save. Invalid entries are skipped and counted.</summary>
        public int Load(IEnumerable<KeyValuePair<string, BodyEdit>> entries)
        {
            _edits.Clear();
            int skipped = 0;
            foreach (var kv in entries)
            {
                if (!Vbid.TryParse(kv.Key, out Vbid? id) || id == null)
                {
                    skipped++;
                    continue;
                }
                var edit = new BodyEdit(NameSanitizer.Clean(kv.Value.CustomName), kv.Value.Favorite);
                if (!edit.IsEmpty) _edits[id] = edit;
            }
            return skipped;
        }

        private void Put(Vbid id, BodyEdit edit)
        {
            if (edit.IsEmpty) _edits.Remove(id);
            else _edits[id] = edit;
            Changed?.Invoke(id);
        }
    }
}
