using System;
using System.Globalization;
using System.Text;

namespace ProceduralGalaxies.Core.Model
{
    /// <summary>
    /// Virtual Body ID: the permanent, seed-derived identity of a star or body, independent of
    /// which KSP pool slot (if any) currently shows it. Saves, favourites and renames key on it.
    /// Canonical form: <c>G&lt;seed hex16&gt;/S&lt;x.y.z&gt;/&lt;star&gt;[/&lt;orbit path&gt;]</c>,
    /// where the orbit path is dot-separated child indices, e.g. "3" (planet 3) or "3.1" (its moon 1).
    /// </summary>
    public sealed class Vbid : IEquatable<Vbid>
    {
        private static readonly int[] EmptyPath = new int[0];

        private readonly int[] _orbitPath;
        private readonly string _text;

        public ulong Seed { get; }
        public SectorCoord Sector { get; }
        public int StarIndex { get; }

        /// <summary>Number of orbit-path levels: 0 = the star itself, 1 = planet, 2 = moon...</summary>
        public int Depth => _orbitPath.Length;

        public int OrbitIndex(int level) => _orbitPath[level];

        public Vbid(ulong seed, SectorCoord sector, int starIndex, params int[] orbitPath)
        {
            if (starIndex < 0) throw new ArgumentOutOfRangeException(nameof(starIndex));
            orbitPath ??= EmptyPath;
            foreach (int i in orbitPath)
                if (i < 0) throw new ArgumentOutOfRangeException(nameof(orbitPath));
            Seed = seed;
            Sector = sector;
            StarIndex = starIndex;
            _orbitPath = orbitPath.Length == 0 ? EmptyPath : (int[])orbitPath.Clone();
            _text = Format();
        }

        public Vbid Child(int index)
        {
            var path = new int[_orbitPath.Length + 1];
            Array.Copy(_orbitPath, path, _orbitPath.Length);
            path[_orbitPath.Length] = index;
            return new Vbid(Seed, Sector, StarIndex, path);
        }

        public Vbid? Parent()
        {
            if (_orbitPath.Length == 0) return null;
            var path = new int[_orbitPath.Length - 1];
            Array.Copy(_orbitPath, path, path.Length);
            return new Vbid(Seed, Sector, StarIndex, path);
        }

        private string Format()
        {
            var sb = new StringBuilder(48);
            sb.Append('G').Append(Seed.ToString("X16", CultureInfo.InvariantCulture));
            sb.Append("/S").Append(Sector.ToString());
            sb.Append('/').Append(StarIndex.ToString(CultureInfo.InvariantCulture));
            if (_orbitPath.Length > 0)
            {
                sb.Append('/');
                for (int i = 0; i < _orbitPath.Length; i++)
                {
                    if (i > 0) sb.Append('.');
                    sb.Append(_orbitPath[i].ToString(CultureInfo.InvariantCulture));
                }
            }
            return sb.ToString();
        }

        public override string ToString() => _text;

        public static bool TryParse(string? text, out Vbid? vbid)
        {
            vbid = null;
            if (string.IsNullOrEmpty(text)) return false;
            string[] parts = text!.Split('/');
            if (parts.Length < 3 || parts.Length > 4) return false;

            if (parts[0].Length != 17 || parts[0][0] != 'G') return false;
            if (!ulong.TryParse(parts[0].Substring(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ulong seed))
                return false;

            if (parts[1].Length < 2 || parts[1][0] != 'S') return false;
            if (!SectorCoord.TryParse(parts[1].Substring(1), out SectorCoord sector)) return false;

            if (!TryParseIndex(parts[2], out int star)) return false;

            int[] path = EmptyPath;
            if (parts.Length == 4)
            {
                string[] p = parts[3].Split('.');
                path = new int[p.Length];
                for (int i = 0; i < p.Length; i++)
                    if (!TryParseIndex(p[i], out path[i])) return false;
            }

            var result = new Vbid(seed, sector, star, path);
            if (result._text != text) return false; // only canonical forms (upper-case hex, no padding)
            vbid = result;
            return true;
        }

        private static bool TryParseIndex(string s, out int value) =>
            int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out value);

        public bool Equals(Vbid? other) => other is not null && string.Equals(_text, other._text, StringComparison.Ordinal);

        public override bool Equals(object? obj) => Equals(obj as Vbid);

        public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(_text);
    }
}
