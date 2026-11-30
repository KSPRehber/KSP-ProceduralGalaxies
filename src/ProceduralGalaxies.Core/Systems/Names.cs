using System.Text;
using ProceduralGalaxies.Core.Determinism;

namespace ProceduralGalaxies.Core.Systems
{
    /// <summary>
    /// Catalogue designations (always derivable from the address) and optional proper names
    /// from Kerbal-flavoured syllable tables. Proper names are display-only; KSP internal body names
    /// stay fixed per pool slot (docs/research/07-mapview-ui.md).
    /// </summary>
    public static class Names
    {
        private static readonly string[] Onsets = { "K", "J", "D", "M", "B", "T", "V", "S", "N", "R", "L", "G", "Z", "P", "Th", "Kr", "Br", "Gl", "Dr", "St" };
        private static readonly string[] Nuclei = { "a", "e", "i", "o", "u", "ae", "oo", "y", "ai", "ei" };
        private static readonly string[] Middles = { "l", "r", "n", "m", "v", "k", "d", "s", "th", "rr", "ll", "nd" };
        private static readonly string[] Endings = { "bin", "ol", "mo", "dun", "las", "ve", "ius", "ar", "on", "ex", "ra", "is", "oth", "un" };

        private static readonly string[] Joiners = { "r", "l", "n", "v", "d" };

        private static bool IsVowel(char c) => "aeiouy".IndexOf(c) >= 0;

        private static readonly string[] Roman = { "I", "II", "III", "IV", "V", "VI", "VII", "VIII", "IX", "X", "XI", "XII" };

        /// <summary>Planet designation letter: index 0 is "b" (the star is "a"), continuing "c", "d"...; past "z" it becomes "b2"...</summary>
        public static string PlanetLetter(int index)
        {
            const int letters = 25; // b..z
            char c = (char)('b' + index % letters);
            int cycle = index / letters;
            return cycle == 0 ? c.ToString() : c + (cycle + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        public static string MoonNumeral(int index) =>
            index < Roman.Length ? Roman[index] : (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);

        public static string ProperName(ref Draw draw)
        {
            var sb = new StringBuilder(12);
            sb.Append(Onsets[draw.Int(0, Onsets.Length - 1)]);
            sb.Append(Nuclei[draw.Int(0, Nuclei.Length - 1)]);
            if (draw.Chance(0.5))
            {
                sb.Append(Middles[draw.Int(0, Middles.Length - 1)]);
                sb.Append(Nuclei[draw.Int(0, Nuclei.Length - 1)]);
            }
            string ending = Endings[draw.Int(0, Endings.Length - 1)];
            // Avoid vowel pile-ups ("Burooon") where a vowel-initial ending meets a vowel: insert a consonant,
            // chosen from the name's length so no extra draw is needed.
            if (IsVowel(sb[sb.Length - 1]) && IsVowel(ending[0]))
                sb.Append(Joiners[sb.Length % Joiners.Length]);
            sb.Append(ending);
            return sb.ToString();
        }
    }
}
