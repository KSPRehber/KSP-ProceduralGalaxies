using System;
using System.Globalization;
using ProceduralGalaxies.Core.Model;

namespace ProceduralGalaxies.Core.Browse
{
    public enum JumpKind
    {
        /// <summary>A sector ("12.-3.0", "S12.-3.0", "Sector 12.-3.0").</summary>
        Sector,
        /// <summary>A star (its VBID, or a catalogue name such as "PG 12.-3.0-17").</summary>
        Star,
        /// <summary>A planet or moon (its VBID).</summary>
        Body,
        /// <summary>A well-formed VBID of a different galaxy seed; the panel says so instead of jumping.</summary>
        OtherGalaxy,
    }

    /// <summary>
    /// Recognises text pasted into the search field that names a place to go rather than a filter (ui-design §5.2):
    /// a VBID, a sector "x.y.z" (optionally "S" or "Sector " in front), or a catalogue name "PG x.y.z-n" / "x.y.z-n".
    /// Whether the star index exists at the current density is for the caller to check
    /// (<see cref="Generation.SectorGenerator.StarCount"/>).
    /// </summary>
    public sealed class JumpTarget
    {
        private JumpTarget(JumpKind kind, SectorCoord sector, Vbid? id)
        {
            Kind = kind;
            Sector = sector;
            Id = id;
        }

        public JumpKind Kind { get; }

        /// <summary>The sector to open (for every kind).</summary>
        public SectorCoord Sector { get; }

        /// <summary>The star or body to select; null for <see cref="JumpKind.Sector"/>.</summary>
        public Vbid? Id { get; }

        /// <summary>For a body, the VBID of its star; otherwise <see cref="Id"/>.</summary>
        public Vbid? StarId => Id == null ? null : Id.Depth == 0 ? Id : new Vbid(Id.Seed, Id.Sector, Id.StarIndex);

        /// <summary>Parses <paramref name="text"/> against the galaxy <paramref name="seed"/>. False means "treat it as a search".</summary>
        public static bool TryParse(string? text, ulong seed, out JumpTarget? target)
        {
            target = null;
            if (text == null) return false;
            string t = text.Trim();
            if (t.Length == 0) return false;

            if (Vbid.TryParse(t, out Vbid? id) && id != null)
            {
                JumpKind kind = id.Seed != seed ? JumpKind.OtherGalaxy : id.Depth == 0 ? JumpKind.Star : JumpKind.Body;
                target = new JumpTarget(kind, id.Sector, id);
                return true;
            }

            string s = StripPrefix(t, "Sector ") ?? StripPrefix(t, "PG ") ?? (t.Length > 1 && (t[0] == 'S' || t[0] == 's') ? t.Substring(1) : t);
            s = s.Trim();
            if (SectorCoord.TryParse(s, out SectorCoord sector))
            {
                target = new JumpTarget(JumpKind.Sector, sector, null);
                return true;
            }

            // Catalogue form "x.y.z-n": the index follows the last '-' that ends the z component.
            int dash = s.LastIndexOf('-');
            if (dash > 0 && dash < s.Length - 1 && char.IsDigit(s[dash - 1]) &&
                SectorCoord.TryParse(s.Substring(0, dash), out sector) &&
                int.TryParse(s.Substring(dash + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int index) &&
                index.ToString(CultureInfo.InvariantCulture) == s.Substring(dash + 1))
            {
                target = new JumpTarget(JumpKind.Star, sector, new Vbid(seed, sector, index));
                return true;
            }
            return false;
        }

        private static string? StripPrefix(string t, string prefix) =>
            t.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? t.Substring(prefix.Length) : null;
    }
}
