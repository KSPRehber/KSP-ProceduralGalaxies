using System;
using System.Globalization;

namespace ProceduralGalaxies.Core.Determinism
{
    /// <summary>
    /// Lossless, culture-independent double text encoding for save files. Materialized body
    /// values are stored, not regenerated, so they must round-trip bit-exactly.
    /// </summary>
    public static class DoubleCodec
    {
        private const string HexPrefix = "0x";

        /// <summary>Exact encoding as the IEEE 754 bit pattern, e.g. "0x3FF0000000000000".</summary>
        public static string ToBits(double value) =>
            HexPrefix + BitConverter.DoubleToInt64Bits(value).ToString("X16", CultureInfo.InvariantCulture);

        /// <summary>Parses either a bit-pattern string from <see cref="ToBits"/> or a plain invariant-culture number.</summary>
        public static bool TryParse(string? text, out double value)
        {
            value = 0;
            if (string.IsNullOrEmpty(text)) return false;
            string s = text!.Trim();
            if (s.StartsWith(HexPrefix, StringComparison.OrdinalIgnoreCase))
            {
                if (!long.TryParse(s.Substring(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out long bits))
                    return false;
                value = BitConverter.Int64BitsToDouble(bits);
                return true;
            }
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        /// <summary>Human-readable invariant text (G17 round-trips on .NET Framework and Mono).</summary>
        public static string ToReadable(double value) => value.ToString("G17", CultureInfo.InvariantCulture);
    }
}
