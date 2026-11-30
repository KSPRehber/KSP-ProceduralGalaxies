using System;
using System.Globalization;
using ProceduralGalaxies.Core.Determinism;

namespace ProceduralGalaxies.Core.Model
{
    /// <summary>
    /// Turns what a player types as a galaxy seed into the 64-bit seed. Exactly 16 hex digits (optionally "0x"-prefixed),
    /// as shown in Settings and in VBIDs, round-trip to the same value; any other text is hashed, so "Kerbal" is a valid seed
    /// and always gives the same galaxy. Blank text means "pick one at random". Case and surrounding spaces are ignored.
    /// </summary>
    public static class GalaxySeed
    {
        public const int MaxTextLength = 64;

        /// <summary>Canonical display form: 16 upper-case hex digits.</summary>
        public static string Format(ulong seed) => seed.ToString("X16", CultureInfo.InvariantCulture);

        /// <summary>Parses seed text. Returns false for blank input (caller picks a random seed).</summary>
        public static bool TryParse(string? text, out ulong seed)
        {
            seed = 0;
            if (text == null) return false;
            string t = text.Trim();
            if (t.Length == 0) return false;
            if (t.Length > MaxTextLength) t = t.Substring(0, MaxTextLength);

            string hex = t.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? t.Substring(2) : t;
            if (hex.Length == 16 && ulong.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out seed))
                return true;

            // Free text: hash the lower-cased UTF-16 code units (invariant culture), never string.GetHashCode.
            ulong h = 0x5047_5345_4544_0001UL; // "PGSEED"
            foreach (char c in t.ToLowerInvariant()) h = AddressHash.Combine(h, (ulong)c);
            seed = AddressHash.Combine(h, (ulong)t.Length);
            return true;
        }

        /// <summary>A random seed for "leave blank". Not part of generation, so non-determinism is fine here.</summary>
        public static ulong Random() => SplitMix64.Mix((ulong)Guid.NewGuid().GetHashCode() ^ (ulong)DateTime.UtcNow.Ticks);
    }
}
