using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using ProceduralGalaxies.Core.Determinism;

namespace ProceduralGalaxies.Core.Surface.Features
{
    /// <summary>
    /// The text form of a <see cref="FeatureSet"/> inside the save's FEATURESET node (plan SFD6), kept in Core so it is
    /// tested here and the plugin's <c>BodySpecCodec</c> only moves lines in and out of a ConfigNode. Values are IEEE bit
    /// patterns (<see cref="DoubleCodec.ToBits"/>), so a stored set round-trips bit-exactly; integers are invariant decimal.
    /// <code>
    /// character = busyness,theme,contrast,relief,palette,mareClass,mareFractionBits
    /// record = number,flags,0xSEED,scales,valueBits,valueBits,...    (scales: one letter per value, n l h r d c)
    /// </code>
    /// One <c>character</c> line, then one <c>record</c> line per record in SF order. A set without
    /// <see cref="FeatureSet.Any"/> writes nothing (no node). Unknown keys are ignored when reading; text is never
    /// interpreted beyond these fields. Comments are for readers only.
    /// </summary>
    public static class FeatureSetCodec
    {
        /// <summary>The ConfigNode name inside SURFACE.</summary>
        public const string NodeName = "FEATURESET";
        public const string CharacterKey = "character";
        public const string RecordKey = "record";

        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>
        /// The lines of <paramref name="set"/> as (key, value, comment). <paramref name="nameOf"/> may name each SF number in
        /// its comment (the registry's names); null leaves only the number.
        /// </summary>
        public static List<(string Key, string Value, string Comment)> Encode(FeatureSet set, Func<int, string?>? nameOf = null)
        {
            if (set == null) throw new ArgumentNullException(nameof(set));
            var lines = new List<(string, string, string)>();
            if (!set.Any) return lines;
            BodyCharacter c = set.Character;
            lines.Add((CharacterKey,
                string.Join(",", ((int)c.Busyness).ToString(Inv), ((uint)c.Theme).ToString(Inv), ((int)c.Contrast).ToString(Inv),
                    ((int)c.Relief).ToString(Inv), ((int)c.Palette).ToString(Inv), ((int)c.Mare).ToString(Inv), DoubleCodec.ToBits(c.MareFraction)),
                SafeComment(c.ToString())));
            foreach (FeatureRecord r in set.Records)
            {
                var sb = new StringBuilder();
                sb.Append(r.Number.ToString(Inv)).Append(',').Append(((int)r.Flags).ToString(Inv)).Append(",0x")
                    .Append(r.Seed.ToString("X16", Inv)).Append(',');
                for (int i = 0; i < r.Count; i++) sb.Append(ScaleLetter(r.ScaleOf(i)));
                for (int i = 0; i < r.Count; i++) sb.Append(',').Append(DoubleCodec.ToBits(r[i]));
                string? name = nameOf?.Invoke(r.Number);
                lines.Add((RecordKey, sb.ToString(), SafeComment("SF-" + r.Number.ToString("000", Inv) + (name != null ? " " + name : "") +
                                                                 (r.Flags != RecordFlags.None ? " [" + r.Flags + "]" : ""))));
            }
            return lines;
        }

        /// <summary>
        /// Reads a set from the node's (key, value) pairs. No pairs at all means <see cref="FeatureSet.None"/>. A node with
        /// records needs exactly one character line. Validity for a version is <see cref="FeatureSet.Problem"/>'s job.
        /// </summary>
        public static bool TryDecode(IEnumerable<KeyValuePair<string, string>> values, out FeatureSet set, out string error)
        {
            set = FeatureSet.None;
            error = "";
            if (values == null) throw new ArgumentNullException(nameof(values));
            BodyCharacter? character = null;
            var records = new List<FeatureRecord>();
            foreach (KeyValuePair<string, string> kv in values)
            {
                string key = (kv.Key ?? "").Trim();
                string text = (kv.Value ?? "").Trim();
                if (key == CharacterKey)
                {
                    if (character != null) return Fail("two character lines", out error);
                    if (!TryCharacter(text, out BodyCharacter c)) return Fail("bad character '" + text + "'", out error);
                    character = c;
                }
                else if (key == RecordKey)
                {
                    if (!TryRecord(text, out FeatureRecord? r, out string why)) return Fail("bad record (" + why + ") '" + text + "'", out error);
                    records.Add(r!);
                }
            }
            if (character == null)
            {
                if (records.Count > 0) return Fail("records without a character line", out error);
                return true;
            }
            set = new FeatureSet(character.Value, records);
            return true;
        }

        /// <summary>The codec letter of a scale.</summary>
        public static char ScaleLetter(ParamScale s)
        {
            switch (s)
            {
                case ParamScale.None: return 'n';
                case ParamScale.Length: return 'l';
                case ParamScale.Height: return 'h';
                case ParamScale.RadialHeight: return 'r';
                case ParamScale.Direction: return 'd';
                case ParamScale.Count: return 'c';
                default: return '?';
            }
        }

        private static bool TryScale(char ch, out ParamScale s)
        {
            switch (ch)
            {
                case 'n': s = ParamScale.None; return true;
                case 'l': s = ParamScale.Length; return true;
                case 'h': s = ParamScale.Height; return true;
                case 'r': s = ParamScale.RadialHeight; return true;
                case 'd': s = ParamScale.Direction; return true;
                case 'c': s = ParamScale.Count; return true;
                default: s = ParamScale.None; return false;
            }
        }

        private static bool TryCharacter(string text, out BodyCharacter c)
        {
            c = BodyCharacter.None;
            string[] p = text.Split(',');
            if (p.Length != 7) return false;
            if (!Byte(p[0], out byte busy) || !uint.TryParse(p[1].Trim(), NumberStyles.None, Inv, out uint theme) || !Byte(p[2], out byte contrast) ||
                !Byte(p[3], out byte relief) || !Byte(p[4], out byte palette) || !Byte(p[5], out byte mare) || !DoubleCodec.TryParse(p[6], out double fraction))
                return false;
            c = new BodyCharacter((Busyness)busy, (Theme)theme, (Contrast)contrast, (ReliefCharacter)relief, (PaletteFamily)palette, (MareClass)mare, fraction);
            return true;
        }

        private static bool TryRecord(string text, out FeatureRecord? record, out string why)
        {
            record = null;
            string[] p = text.Split(',');
            if (p.Length < 4)
            {
                why = "fields";
                return false;
            }
            if (!int.TryParse(p[0].Trim(), NumberStyles.None, Inv, out int number))
            {
                why = "number";
                return false;
            }
            if (!Byte(p[1], out byte flags))
            {
                why = "flags";
                return false;
            }
            string seedText = p[2].Trim();
            if (!seedText.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ||
                !ulong.TryParse(seedText.Substring(2), NumberStyles.AllowHexSpecifier, Inv, out ulong seed))
            {
                why = "seed";
                return false;
            }
            string letters = p[3].Trim();
            if (letters.Length != p.Length - 4 || letters.Length > FeatureRecord.MaxValues)
            {
                why = "value count";
                return false;
            }
            var scales = new ParamScale[letters.Length];
            var values = new double[letters.Length];
            for (int i = 0; i < letters.Length; i++)
            {
                if (!TryScale(letters[i], out scales[i]))
                {
                    why = "scale letter";
                    return false;
                }
                if (!DoubleCodec.TryParse(p[4 + i], out values[i]))
                {
                    why = "value " + i.ToString(Inv);
                    return false;
                }
            }
            record = new FeatureRecord(number, (RecordFlags)flags, seed, values, scales);
            why = "";
            return true;
        }

        private static bool Byte(string text, out byte b) => byte.TryParse(text.Trim(), NumberStyles.None, Inv, out b);

        /// <summary>ConfigNode comments cannot hold braces, newlines or "//".</summary>
        private static string SafeComment(string text)
        {
            string s = text.Replace("{", "(").Replace("}", ")").Replace("\r", " ").Replace("\n", " ").Replace("\t", " ");
            while (s.Contains("//")) s = s.Replace("//", "/");
            return s.Trim();
        }

        private static bool Fail(string message, out string error)
        {
            error = message;
            return false;
        }
    }
}
