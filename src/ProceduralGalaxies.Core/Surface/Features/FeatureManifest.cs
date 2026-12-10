using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using ProceduralGalaxies.Core.Surface.State;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.Surface.Features
{
    /// <summary>
    /// The feature manifest, <c>tests/golden/features.txt</c> (plan "Files units add, and files only the integrator edits"):
    /// the selection constants and every registered feature's declaration in registry order, plus a digest of the selection
    /// on the golden systems at each surface version that holds features. The integrator regenerates it after each merge
    /// (<c>GoldenCheck --features-manifest tests/golden/features.txt -write</c>) and checks it under Mono; once a wave merges
    /// to <c>main</c>, its features' lines are frozen.
    /// </summary>
    public static class FeatureManifest
    {
        /// <summary>The manifest format; bump when a line's layout changes.</summary>
        public const int Format = 1;

        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>
        /// The manifest of <paramref name="registry"/>. <paramref name="goldenSystems"/>, when given, adds one selection digest
        /// per surface version from <see cref="FeatureSet.FirstVersion"/> to the later of it and
        /// <see cref="SurfaceGenerator.Version"/> (version 5 is listed before it ships, so wave 0 already pins the character
        /// draws on every runtime).
        /// </summary>
        public static string Render(FeatureRegistry registry, IEnumerable<StarSystemData>? goldenSystems = null)
        {
            if (registry == null) throw new ArgumentNullException(nameof(registry));
            var sb = new StringBuilder();
            sb.Append("# Feature manifest (surface features plan SFD3, W5): selection constants and every registered feature in registry\n");
            sb.Append("# order (stage, then SF number). Regenerate: GoldenCheck --features-manifest tests/golden/features.txt -write (.NET), then\n");
            sb.Append("# check under Mono. A merged wave's feature lines are frozen.\n");
            Line(sb, "format", Format.ToString(Inv));
            Line(sb, "featureSet.firstVersion", FeatureSet.FirstVersion.ToString(Inv));
            Line(sb, "featureSet.maxRecords", FeatureSet.MaxRecords.ToString(Inv) + " maxValues " + FeatureRecord.MaxValues.ToString(Inv));
            Line(sb, "selection.budgets", "quiet " + FeatureSelection.QuietBudget.ToString(Inv) + " moderate " + FeatureSelection.ModerateBudget.ToString(Inv) +
                                          " busy " + FeatureSelection.BusyBudget.ToString(Inv));
            Line(sb, "selection.tierChance", "common " + N(FeatureSelection.CommonChance) + " uncommon " + N(FeatureSelection.UncommonChance) +
                                             " rare " + N(FeatureSelection.RareChance) + " veryRare " + N(FeatureSelection.VeryRareChance) +
                                             " anomaly " + N(FeatureSelection.AnomalyChance));
            Line(sb, "selection.tierRank", "common " + N(FeatureSelection.TierRank(Tier.Common)) + " uncommon " + N(FeatureSelection.TierRank(Tier.Uncommon)) +
                                           " rare " + N(FeatureSelection.TierRank(Tier.Rare)) + " veryRare " + N(FeatureSelection.TierRank(Tier.VeryRare)) +
                                           " anomaly " + N(FeatureSelection.TierRank(Tier.Anomaly)));
            var bands = new StringBuilder();
            var forceable = new StringBuilder();
            for (Tier t = Tier.Common; t <= Tier.Anomaly; t++)
            {
                FeatureSelection.TierBand(t, out double low, out double high);
                string name = char.ToLowerInvariant(t.ToString()[0]) + t.ToString().Substring(1);
                bands.Append(bands.Length > 0 ? " " : "").Append(name).Append(' ').Append(N(low)).Append('-').Append(N(high));
                if (FeatureSelection.Forceable(t)) forceable.Append(forceable.Length > 0 ? " " : "").Append(name);
            }
            Line(sb, "selection.tierBand", bands.ToString());
            Line(sb, "selection.forceable", forceable.ToString());
            Line(sb, "selection.boost", "theme " + N(FeatureSelection.ThemeBoost) + " favoured " + N(FeatureSelection.FavouredBoost));
            Line(sb, "selection.signatures", "quietNoneDead " + N(FeatureSelection.QuietNoSignatureDead) + " quietNoneOther " +
                                             N(FeatureSelection.QuietNoSignatureOther) + " redraws " + FeatureSelection.MaxRedraws.ToString(Inv));
            Line(sb, "character.shares", "quiet " + N(BodyCharacter.QuietShare) + " moderate " + N(BodyCharacter.ModerateShare) + " lowContrast " +
                                         N(BodyCharacter.LowContrastShare) + " highContrast " + N(BodyCharacter.HighContrastShare) + " offAxisPalette " +
                                         N(BodyCharacter.OffAxisPaletteShare) + " noMaria " + N(BodyCharacter.NoMariaShare) + " partialMaria " +
                                         N(BodyCharacter.PartialMariaShare));
            for (TectonicRegime r = TectonicRegime.MagmaSurface; r <= TectonicRegime.DeadIce; r++)
            {
                var themes = new StringBuilder();
                foreach (Theme t in Themes.Of(r)) themes.Append(themes.Length > 0 ? " " : "").Append(t).Append(' ').Append(N(Themes.Weight(r, t)));
                Line(sb, "character.themes." + r, themes.ToString());
            }
            var fallbacks = new StringBuilder();
            for (TectonicRegime r = TectonicRegime.MagmaSurface; r <= TectonicRegime.DeadIce; r++)
                fallbacks.Append(fallbacks.Length > 0 ? " " : "").Append(r).Append(' ').Append(Themes.Fallback(r));
            Line(sb, "character.gates", "rayMaxKPa " + N(Themes.RayMaxKPa) + " oldSurfaceGyr " + N(Themes.OldSurfaceGyr) + " youngUnitGyr " +
                                        N(Themes.YoungUnitGyr) + " largeIcyBodyMinKm " + N(Themes.LargeIcyBodyMinKm) + " airlessMaxPa " + N(Themes.AirlessMaxPa) +
                                        " thickKPa " + N(AirTable.ThickKPa) + " seepMaxKPa " + N(Themes.SeepMaxKPa) + " sulfur HeatPipe|StagnantLid maxK " +
                                        N(Palettes.SulfurMaxK));
            Line(sb, "character.fallbacks", fallbacks.ToString());
            Line(sb, "streams", "body " + Hex(FeatureStreams.BodyTag) + " roll " + Hex(FeatureStreams.RollTag) + " signature " +
                                Hex(FeatureStreams.SignatureTag) + " params " + Hex(FeatureStreams.ParamTag) + " seed " + Hex(FeatureStreams.SeedTag) +
                                " character " + FeatureStreams.Character.ToString(Inv) + " redraw " + FeatureStreams.Redraw.ToString(Inv) +
                                " signatureCount " + FeatureStreams.SignatureCount.ToString(Inv));
            Line(sb, "registry.count", registry.Count.ToString(Inv));
            Line(sb, "registry.digest", Hex(registry.Digest()));
            for (int i = 0; i < registry.Count; i++) sb.Append(FeatureLine(registry, i)).Append('\n');
            if (goldenSystems != null)
            {
                var systems = new List<StarSystemData>(goldenSystems);
                for (int v = FeatureSet.FirstVersion; v <= Math.Max(FeatureSet.FirstVersion, SurfaceGenerator.Version); v++)
                {
                    SelectionDigest(systems, registry, v, out ulong digest, out int bodies, out int records, out int repeats);
                    Line(sb, "selection.v" + v.ToString(Inv) + ".golden", Hex(digest) + " bodies " + bodies.ToString(Inv) + " records " +
                                                                        records.ToString(Inv) + " repeats " + repeats.ToString(Inv) +
                                                                        (v > SurfaceGenerator.Version ? " (not shipped)" : ""));
                }
            }
            return sb.ToString();
        }

        /// <summary>One feature's declaration line.</summary>
        public static string FeatureLine(FeatureRegistry registry, int index)
        {
            FeatureDef d = registry.Features[index];
            FeatureAttribute a = d.Info;
            return "SF-" + a.Number.ToString("000", Inv) + " stage=" + a.Stage + " band=" + a.Band + " since=" + a.Since.ToString(Inv) + " role=" + a.Role +
                   " tier=" + a.Tier + " signature=" + (a.Signature ? "1" : "0") + " cost=" + a.Cost + " channels=" + Flags(typeof(Channels), (ulong)a.Channels) +
                   " themes=" + Flags(typeof(Theme), (ulong)a.Themes) + " replaces=" + Flags(typeof(Legacy), (ulong)a.Replaces) + " excludes=" +
                   List(registry.ExcludesOf(index)) + " requires=" + List(registry.RequiresOf(index)) + " class=" + d.GetType().FullName + " name=" + a.Name;
        }

        /// <summary>A digest of the selection on <paramref name="systems"/> at <paramref name="version"/> (every body's feature set and look).</summary>
        public static void SelectionDigest(IReadOnlyList<StarSystemData> systems, FeatureRegistry registry, int version, out ulong digest, out int bodies,
            out int records, out int repeats)
        {
            ulong h = 0x5345_4C45_4354_0001UL; // "SELECT"
            bodies = records = repeats = 0;
            foreach (StarSystemData sys in systems)
            {
                SystemSelection sel = SystemSelection.Compute(SystemState.Compute(sys, version), registry);
                repeats += sel.Repeats;
                foreach (BodySelection b in sel.Bodies)
                {
                    if (!b.Features.Any) continue;
                    bodies++;
                    records += b.Features.Count;
                    h = b.Features.Digest(h);
                    foreach (char c in b.LookKey) h = Determinism.AddressHash.Combine(h, c);
                }
            }
            digest = h;
        }

        private static void Line(StringBuilder sb, string key, string value) => sb.Append(key).Append(' ').Append(value).Append('\n');

        private static string N(double v) => v.ToString("0.########", Inv);

        private static string Hex(ulong v) => "0x" + v.ToString("X16", Inv);

        private static string List(IReadOnlyList<int> numbers)
        {
            if (numbers.Count == 0) return "-";
            var parts = new string[numbers.Count];
            for (int i = 0; i < parts.Length; i++) parts[i] = numbers[i].ToString(Inv);
            return string.Join(",", parts);
        }

        /// <summary>Set flags as names joined by '|', in value order ("-" for none): the same text on every runtime.</summary>
        private static string Flags(Type enumType, ulong value)
        {
            if (value == 0) return "-";
            var parts = new List<string>();
            for (int bit = 0; bit < 64; bit++)
            {
                ulong f = 1UL << bit;
                if ((value & f) == 0) continue;
                parts.Add(Enum.GetName(enumType, Enum.ToObject(enumType, f)) ?? ("bit" + bit.ToString(Inv)));
            }
            return string.Join("|", parts.ToArray());
        }
    }
}
