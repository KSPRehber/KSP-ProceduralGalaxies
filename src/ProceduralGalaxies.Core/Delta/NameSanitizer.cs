using System.Text;

namespace ProceduralGalaxies.Core.Delta
{
    /// <summary>
    /// Cleans player-entered display names so they are safe inside KSP ConfigNode save files:
    /// no control characters, no braces, no "//" comment markers, trimmed, bounded length.
    /// Display names never become KSP internal body names (those stay fixed per pool slot).
    /// </summary>
    public static class NameSanitizer
    {
        public const int MaxLength = 64;

        /// <summary>Returns the cleaned name, or null if nothing usable is left.</summary>
        public static string? Clean(string? input)
        {
            if (input == null) return null;
            var sb = new StringBuilder(input.Length);
            foreach (char c in input)
            {
                if (char.IsControl(c) || c == '{' || c == '}') continue;
                if (c == '/' && sb.Length > 0 && sb[sb.Length - 1] == '/') continue; // collapse "//"
                sb.Append(char.IsWhiteSpace(c) ? ' ' : c);
            }
            string s = sb.ToString().Trim();
            while (s.Contains("  ")) s = s.Replace("  ", " ");
            if (s.Length > MaxLength) s = s.Substring(0, MaxLength).TrimEnd();
            return s.Length == 0 ? null : s;
        }
    }
}
