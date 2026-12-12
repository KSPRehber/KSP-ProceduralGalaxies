using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Surface.Features;
using ProceduralGalaxies.Core.Surface.State;

namespace ProceduralGalaxies.Core.Surface.Variety
{
    /// <summary>
    /// The components the L3-v5 key adds to L3-v4 (research 30 §8.5), as read from one stored surface: each is a short
    /// frozen token, empty when the surface does not hold it or a player cannot see it from orbit. Built by
    /// <see cref="Of(SurfaceSpec, CloudLook?, FeatureRegistry)"/>; the constructor is for tests and for measurements that
    /// project a component the spec does not store yet (the wave-0 projection labels those as projected).
    /// </summary>
    public readonly struct LookFactsV5 : IEquatable<LookFactsV5>
    {
        private static readonly int[] NoNumbers = Array.Empty<int>();

        private readonly string? _regime, _age, _province, _liquid, _cloudSpecies, _cloudForm, _palette, _layout;
        private readonly int[]? _signatures;

        /// <summary>No components: what every surface of versions 1-4 gives, so its L3-v5 key is its L3-v4 key.</summary>
        public static readonly LookFactsV5 None = default;

        /// <summary>
        /// Components in the key's order. Each token is empty or letters, digits, '+' and '-' (so a key never parses two
        /// ways); <paramref name="signatures"/> are SF numbers, kept sorted and without repeats.
        /// </summary>
        public LookFactsV5(string? regime, string? ageClass, IEnumerable<int>? signatures, string? provinceClass, string? liquid, string? cloudSpecies,
            string? cloudForm, string? palette, string? layout)
        {
            _regime = Token(regime, nameof(regime));
            _age = Token(ageClass, nameof(ageClass));
            _province = Token(provinceClass, nameof(provinceClass));
            _liquid = Token(liquid, nameof(liquid));
            _cloudSpecies = Token(cloudSpecies, nameof(cloudSpecies));
            _cloudForm = Token(cloudForm, nameof(cloudForm));
            _palette = Token(palette, nameof(palette));
            _layout = Token(layout, nameof(layout));
            _signatures = Sorted(signatures);
        }

        /// <summary>Tectonic regime code (<see cref="LookKeyV5.RegimeCode"/>).</summary>
        public string Regime => _regime ?? "";
        /// <summary>Age class of the main unit (<see cref="LookKeyV5.AgeClass"/>).</summary>
        public string AgeClass => _age ?? "";
        /// <summary>The visible signature features' SF numbers, ascending.</summary>
        public IReadOnlyList<int> Signatures => _signatures ?? NoNumbers;
        /// <summary>Province-count class (<see cref="LookKeyV5.ProvinceClass"/>).</summary>
        public string ProvinceClass => _province ?? "";
        /// <summary>Visible surface liquid (<see cref="LookKeyV5.LiquidName"/>).</summary>
        public string Liquid => _liquid ?? "";
        /// <summary>Visible cloud or haze species (wave 3's stored cosmetic block).</summary>
        public string CloudSpecies => _cloudSpecies ?? "";
        /// <summary>Visible cloud form class (wave 3's stored cosmetic block).</summary>
        public string CloudForm => _cloudForm ?? "";
        /// <summary>Palette family (<see cref="LookKeyV5.PaletteName"/>).</summary>
        public string Palette => _palette ?? "";
        /// <summary>Continent-layout class (SF-187, wave 4).</summary>
        public string Layout => _layout ?? "";

        /// <summary>True when no component is set (versions 1-4, or a hidden surface without air components).</summary>
        public bool IsEmpty => Regime.Length == 0 && AgeClass.Length == 0 && Signatures.Count == 0 && ProvinceClass.Length == 0 && Liquid.Length == 0 &&
                               CloudSpecies.Length == 0 && CloudForm.Length == 0 && Palette.Length == 0 && Layout.Length == 0;

        /// <summary>
        /// The text the L3-v5 key appends to the L3-v4 key: one <c>" label=value"</c> per set component, in the frozen order
        /// reg, age, sig, prov, liq, cs, cf, pal, lay. Empty when nothing is set.
        /// </summary>
        public string Suffix()
        {
            if (IsEmpty) return "";
            var sb = new StringBuilder(64);
            Add(sb, "reg", Regime);
            Add(sb, "age", AgeClass);
            if (Signatures.Count > 0)
            {
                sb.Append(" sig=");
                for (int i = 0; i < Signatures.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    sb.Append(Signatures[i].ToString(CultureInfo.InvariantCulture));
                }
            }
            Add(sb, "prov", ProvinceClass);
            Add(sb, "liq", Liquid);
            Add(sb, "cs", CloudSpecies);
            Add(sb, "cf", CloudForm);
            Add(sb, "pal", Palette);
            Add(sb, "lay", Layout);
            return sb.ToString();
        }

        /// <summary>
        /// The components a stored surface holds (frozen reading rules, research 30 §8.5: "every new flag is read from the
        /// stored spec and counted only when the feature passes a visibility threshold seen from orbit"):
        /// <list type="bullet">
        /// <item>versions 1-4, and any surface without a <see cref="FeatureSet"/>: none;</item>
        /// <item>under an opaque deck or haze (<see cref="LookKeyV5.Hidden"/>) only the air components and the signatures that
        /// show in the air count: the ground's components cannot be seen;</item>
        /// <item><b>sig</b>: signature records (<see cref="RecordFlags.Signature"/>) whose feature passes
        /// <see cref="LookKeyV5.SignatureCounts"/> in <paramref name="registry"/>;</item>
        /// <item><b>prov</b>: the busyness class once the set holds the province map (SF-4, <see cref="LookKeyV5.ProvinceMapNumber"/>);</item>
        /// <item><b>pal</b>: the palette family once the set holds the composition palettes (SF-133, <see cref="LookKeyV5.CompositionPalettesNumber"/>).</item>
        /// </list>
        /// Regime and age class (W9, W10), liquid kind (W32), cloud species and form (W25, W26) and the continent layout
        /// (W31) are not stored by any surface version yet: they read empty until the wave that stores them wires its stored
        /// value in here through the frozen vocabularies of <see cref="LookKeyV5"/> (<see cref="LookKeyV5.RegimeCode"/>,
        /// <see cref="LookKeyV5.AgeClass"/>, <see cref="LookKeyV5.LiquidName"/>; cloud and layout names are their stored
        /// enum members' names, spelled out once shipped, as <see cref="LookKeyV4"/> spells out cloud kinds).
        /// </summary>
        public static LookFactsV5 Of(SurfaceSpec s, CloudLook? cloud, FeatureRegistry registry)
        {
            if (s == null) throw new ArgumentNullException(nameof(s));
            if (registry == null) throw new ArgumentNullException(nameof(registry));
            FeatureSet set = s.FeatureSet;
            if (s.Version < FeatureSet.FirstVersion || !set.Any) return None;
            bool hidden = LookKeyV5.Hidden(cloud);
            var signatures = new List<int>();
            foreach (FeatureRecord r in set.Records)
                if (r.IsSignature && LookKeyV5.SignatureCounts(registry.Find(r.Number), hidden)) signatures.Add(r.Number);
            BodyCharacter c = set.Character;
            string province = !hidden && set.Contains(LookKeyV5.ProvinceMapNumber) ? LookKeyV5.ProvinceClass(c.Busyness) : "";
            string palette = !hidden && set.Contains(LookKeyV5.CompositionPalettesNumber) ? LookKeyV5.PaletteName(c.Palette) : "";
            return new LookFactsV5(null, null, signatures, province, null, null, null, palette, null);
        }

        public bool Equals(LookFactsV5 o) => Suffix() == o.Suffix();

        public override bool Equals(object? obj) => obj is LookFactsV5 f && Equals(f);

        public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Suffix());

        public override string ToString() => IsEmpty ? "(none)" : Suffix().TrimStart(' ');

        private static void Add(StringBuilder sb, string label, string value)
        {
            if (value.Length > 0) sb.Append(' ').Append(label).Append('=').Append(value);
        }

        private static string? Token(string? value, string name)
        {
            if (string.IsNullOrEmpty(value)) return null;
            foreach (char ch in value!)
                if (!(ch >= 'a' && ch <= 'z' || ch >= 'A' && ch <= 'Z' || ch >= '0' && ch <= '9' || ch == '+' || ch == '-'))
                    throw new ArgumentException("A look token holds '" + ch + "': " + value, name);
            return value;
        }

        private static int[]? Sorted(IEnumerable<int>? numbers)
        {
            if (numbers == null) return null;
            var list = new List<int>();
            foreach (int x in numbers)
            {
                if (x < FeatureAttribute.MinNumber || x > FeatureAttribute.MaxStubNumber) throw new ArgumentException("SF number " + x, nameof(numbers));
                if (!list.Contains(x)) list.Add(x);
            }
            if (list.Count == 0) return null;
            int[] a = list.ToArray();
            Array.Sort(a);
            return a;
        }
    }

    /// <summary>
    /// The frozen L3-v5 look key (research 30 §8.5; surface features plan W8): L3-v4 (<see cref="LookKeyV4"/>, kept word for
    /// word) plus regime, age class, the sorted signature set, province-count class, liquid kind, cloud species and form
    /// class, palette family and continent-layout class (<see cref="LookFactsV5"/>). Frozen in wave 0, before any feature
    /// code merges: the labels, their order, the vocabularies and thresholds below never change; a later key (L3-v6) may
    /// add dimensions, but L3-v5 is still reported, so targets are never met by redefining the key.
    /// <list type="bullet">
    /// <item><b>Versions 1-4</b> hold none of the new components, so their L3-v5 key is their L3-v4 key, character for
    /// character: version 4 re-baselined under L3-v5 is the v4 scorecard's <c>keys.*</c> numbers (audit sample: 836
    /// entropy-effective by the plug-in estimator, 862 by Miller-Madow; 292 collision-effective; 1,710 same-look pairs per
    /// 1,000 bodies; 7.0 % of systems with a repeat).</item>
    /// <item><b>Visibility.</b> A component counts only when a player sees it from orbit: under an opaque deck or haze
    /// (<see cref="Hidden"/>) the ground's components drop out; a signature counts when its feature shows in a channel seen
    /// from orbit at a band large enough (<see cref="SignatureCounts"/>), and the feature contract
    /// (<c>Signature_VisibleFromOrbit</c>) checks that each real signature with a ground channel changes at least
    /// <see cref="SignatureMinSphereShare"/> of the sphere by a visible amount (<see cref="ChangedShare"/>) on the eligible
    /// bodies it samples (a sample, one draw per body: not a proof for every body); painted liquids count from
    /// <see cref="LiquidMinCover"/> of the surface, clouds from <see cref="CloudMinCover"/> and a haze from
    /// <see cref="HazeMinOpticalDepth"/>.</item>
    /// <item><b>Class</b> (L1-v5): body kind × regime (<see cref="Class(SurfaceSpec, string)"/>), the class the per-class floors use from
    /// version 5; kind × style (<see cref="LookKeyV4.Class"/>) is still reported.</item>
    /// </list>
    /// The system pass's selection look (<see cref="SelectionLook"/>: kind, regime, palette, busyness, signatures) maps onto
    /// these components (kind in L3-v4, then reg, pal, prov, sig), so siblings it keeps apart stay apart here once each
    /// component is visible: the regime once a surface version stores it, the palette once the composition palettes
    /// (SF-133) paint it, the busyness once the province map (SF-4) draws it. Until then the key reports such siblings as
    /// one look, which is what a player sees. A deck also hides what separates them (covered siblings differ only by their
    /// air components, wave 3).
    /// <para>Pure functions of the stored surface, its cloud layer and the feature registry's declarations; measurement
    /// only: nothing in generation reads this class.</para>
    /// </summary>
    public static class LookKeyV5
    {
        /// <summary>The province map (research 30 SF-04): <c>prov</c> counts once a surface holds it.</summary>
        public const int ProvinceMapNumber = 4;
        /// <summary>Composition palettes (research 30 SF-133): <c>pal</c> counts once a surface holds it.</summary>
        public const int CompositionPalettesNumber = 133;

        /// <summary>A unit younger than this is "young" (research 30 §6.1 Young: under 1 Gyr), Gyr.</summary>
        public const double YoungUnitGyr = 1;
        /// <summary>A unit at least this old is "old" (research 30 §6.1 Old: over 3 Gyr), Gyr.</summary>
        public const double OldUnitGyr = 3;
        /// <summary>
        /// An impact-only unit (primordial crust, <see cref="ResurfacingType.Impact"/>) at least this old is "saturated": it
        /// carries its system's early bombardment, as the lunar highlands (about 4.4 Gyr) do and the maria (3.1-3.8 Gyr,
        /// resurfaced after it) do not. A resurfaced unit never reaches saturation at mesh scales under today's flux, Gyr.
        /// </summary>
        public const double SaturatedUnitGyr = 4;

        /// <summary>A painted liquid counts from this share of the surface (about the smallest a player picks out on a globe).</summary>
        public const double LiquidMinCover = 0.01;
        /// <summary>A cloud species counts from this cover (thin wisps under it read as clear from orbit).</summary>
        public const double CloudMinCover = 0.05;
        /// <summary>
        /// A haze counts from this vertical optical depth (visible light): under it the haze tints the disc by less than
        /// about one just-noticeable step (<see cref="SignatureMinColourDelta"/>), so it reads as clear from orbit, as the
        /// wisps under <see cref="CloudMinCover"/> do. Pluto's layered haze (vertical depth of order 0.01) shows at the limb,
        /// chiefly in forward scattering, not as a tint of the disc.
        /// </summary>
        public const double HazeMinOpticalDepth = 0.05;

        /// <summary>
        /// A signature must change the orbit view on at least this share of the sphere: a cap of about 0.09 rad, a little
        /// under a tenth of the radius. Research 30 §8.3 asks for "at least 5-10 % of the radius", which is 0.06-0.25 % of
        /// the sphere (a cap of 0.05 rad covers (1 − cos 0.05) / 2 = 0.0625 %, one of 0.1 rad 0.25 %); this threshold
        /// deliberately takes the top of that range, so a true-to-scale feature at its lower end (a Loki-type lava lake of
        /// about 200 km on Io, 0.055 rad, 0.075 %) counts only with the surroundings it changes. The owner may lower it to the
        /// bottom of the band (0.000625) before any feature ships (wave-0 review, decision b).
        /// </summary>
        public const double SignatureMinSphereShare = 0.002;
        /// <summary>A direction counts as changed when its OKLab colour moves at least this far (about one just-noticeable step).</summary>
        public const double SignatureMinColourDelta = 0.02;
        /// <summary>... or its height moves at least this share of the radius (about 300 m on a 600 km body).</summary>
        public const double SignatureMinReliefShare = 0.0005;
        /// <summary>... or its glow moves at least this much (0 to 1).</summary>
        public const double SignatureMinGlowDelta = 0.1;

        /// <summary>
        /// The share of <paramref name="directions"/> Fibonacci directions (equal areas) where <paramref name="with"/> and
        /// <paramref name="without"/> differ visibly from orbit: OKLab colour by <see cref="SignatureMinColourDelta"/>, height
        /// by <see cref="SignatureMinReliefShare"/> of <paramref name="radiusM"/>, or glow by <see cref="SignatureMinGlowDelta"/>.
        /// The feature contract compares a surface holding one signature record with the same surface without it, and
        /// requires this share to reach <see cref="SignatureMinSphereShare"/> on each eligible body it samples.
        /// </summary>
        public static double ChangedShare(TerrainField with, TerrainField without, double radiusM, int directions)
        {
            if (with == null) throw new ArgumentNullException(nameof(with));
            if (without == null) throw new ArgumentNullException(nameof(without));
            if (directions <= 0) throw new ArgumentOutOfRangeException(nameof(directions));
            double minHeight = SignatureMinReliefShare * radiusM, minColour2 = SignatureMinColourDelta * SignatureMinColourDelta;
            int changed = 0;
            for (int i = 0; i < directions; i++)
            {
                SurfaceGenerator.FibonacciDirection(i, directions, out double x, out double y, out double z);
                SurfaceSample a = with.Sample(x, y, z), b = without.Sample(x, y, z);
                if (Math.Abs(a.Height - b.Height) >= minHeight || Math.Abs(a.Glow - b.Glow) >= SignatureMinGlowDelta) { changed++; continue; }
                OkLab.FromSrgb(a.R, a.G, a.B, out double l1, out double a1, out double b1);
                OkLab.FromSrgb(b.R, b.G, b.B, out double l2, out double a2, out double b2);
                double dl = l1 - l2, da = a1 - a2, db = b1 - b2;
                if (dl * dl + da * da + db * db >= minColour2) changed++;
            }
            return (double)changed / directions;
        }

        /// <summary>The L1-v5 class: body kind × regime ("Moon/DL"); "-" for the regime when the surface stores none (versions 1-4).</summary>
        public static string Class(SurfaceSpec s, string regime)
        {
            if (s == null) throw new ArgumentNullException(nameof(s));
            string v4 = LookKeyV4.Class(s);
            string kind = v4.Substring(0, v4.IndexOf('/'));
            return kind + "/" + (string.IsNullOrEmpty(regime) ? "-" : regime);
        }

        /// <summary>The L1-v5 class of a stored surface (its stored regime; none is stored before the wave that adds it).</summary>
        public static string Class(SurfaceSpec s) => Class(s, LookFactsV5.Of(s, null, FeatureRegistry.Default).Regime);

        /// <summary>The L3-v5 key of a stored surface with the Core registry.</summary>
        public static string L3(SurfaceSpec s, CloudLook? cloud) => L3(s, cloud, FeatureRegistry.Default);

        /// <summary>The L3-v5 key of a stored surface, signatures judged by <paramref name="registry"/>'s declarations.</summary>
        public static string L3(SurfaceSpec s, CloudLook? cloud, FeatureRegistry registry) => L3(s, cloud, LookFactsV5.Of(s, cloud, registry));

        /// <summary>The L3-v4 key of <paramref name="s"/> followed by <paramref name="facts"/>' components.</summary>
        public static string L3(SurfaceSpec s, CloudLook? cloud, LookFactsV5 facts)
        {
            if (s == null) throw new ArgumentNullException(nameof(s));
            return LookKeyV4.L3(s, cloud) + facts.Suffix();
        }

        /// <summary>The L3-v5 key of a mapped body, or null when it has no surface (giants).</summary>
        public static string? L3(KspBodySpec ksp)
        {
            if (ksp == null) throw new ArgumentNullException(nameof(ksp));
            SurfaceSpec? s = ksp.Appearance?.Surface;
            return s == null ? null : L3(s, CloudLook.For(ksp));
        }

        /// <summary>An opaque deck or haze hides the ground from orbit (<see cref="CloudLook.FullCover"/>: today's Deck and Haze kinds).</summary>
        public static bool Hidden(CloudLook? cloud) => cloud != null && cloud.FullCover;

        /// <summary>
        /// Whether a signature of <paramref name="def"/> counts: the feature shows in height, colour, a liquid, glow or the
        /// air (biome, ground, scatter and timed channels alone are not seen from orbit), it owns the planet, province or
        /// landform band (local and micro features are below what a globe shows), and, unless it shows in the air, the
        /// surface is not hidden. A record of a feature the registry does not hold does not count.
        /// </summary>
        public static bool SignatureCounts(FeatureDef? def, bool hidden)
        {
            if (def == null) return false;
            FeatureAttribute a = def.Info;
            if (a.Band != Band.Planet && a.Band != Band.Province && a.Band != Band.Landform) return false;
            const Channels Ground = Channels.Height | Channels.Colour | Channels.Liquid | Channels.Glow;
            if ((a.Channels & Channels.Air) != 0) return true;
            return (a.Channels & Ground) != 0 && !hidden;
        }

        /// <summary>Frozen regime codes (research 30 §3.3 and §4.0): MO, HP, ML, EP, SQ, SG, SL, DL, IAt, IAc, ID; empty for none.</summary>
        public static string RegimeCode(TectonicRegime r)
        {
            switch (r)
            {
                case TectonicRegime.MagmaSurface: return "MO";
                case TectonicRegime.HeatPipe: return "HP";
                case TectonicRegime.MobileLid: return "ML";
                case TectonicRegime.Episodic: return "EP";
                case TectonicRegime.Squishy: return "SQ";
                case TectonicRegime.Sluggish: return "SG";
                case TectonicRegime.StagnantLid: return "SL";
                case TectonicRegime.DeadLid: return "DL";
                case TectonicRegime.IceShellTidal: return "IAt";
                case TectonicRegime.IceShellConvective: return "IAc";
                case TectonicRegime.DeadIce: return "ID";
                case TectonicRegime.None: return "";
                default: return r.ToString();
            }
        }

        /// <summary>
        /// Frozen age classes of the main unit (research 30 §8.5: young, mid, old, saturated): "young" under
        /// <see cref="YoungUnitGyr"/>, "mid" under <see cref="OldUnitGyr"/>, "sat" for an impact-only unit of at least
        /// <see cref="SaturatedUnitGyr"/>, otherwise "old". Empty for a negative or unknown age.
        /// </summary>
        public static string AgeClass(double ageGyr, ResurfacingType type)
        {
            if (!(ageGyr >= 0)) return "";
            if (ageGyr < YoungUnitGyr) return "young";
            if (ageGyr < OldUnitGyr) return "mid";
            return type == ResurfacingType.Impact && ageGyr >= SaturatedUnitGyr ? "sat" : "old";
        }

        /// <summary>The main unit: the largest share, ties to the lower index (the older unit). -1 without units.</summary>
        public static int MainUnit(IReadOnlyList<double> shares)
        {
            if (shares == null) throw new ArgumentNullException(nameof(shares));
            int best = -1;
            for (int i = 0; i < shares.Count; i++)
                if (best < 0 || shares[i] > shares[best]) best = i;
            return best;
        }

        /// <summary>
        /// Frozen province-count classes from busyness (research 30 §8.2; W12 keeps the province count a function of it):
        /// "few" (quiet: 1-2 provinces), "some" (moderate: 3-12), "many" (busy: up to about 40); empty for none.
        /// </summary>
        public static string ProvinceClass(Busyness b)
        {
            switch (b)
            {
                case Busyness.Quiet: return "few";
                case Busyness.Moderate: return "some";
                case Busyness.Busy: return "many";
                case Busyness.None: return "";
                default: return b.ToString();
            }
        }

        /// <summary>Frozen palette family names (research 30 §8.2, SF-133); empty for none.</summary>
        public static string PaletteName(PaletteFamily p)
        {
            switch (p)
            {
                case PaletteFamily.Basaltic: return "Basaltic";
                case PaletteFamily.Anorthositic: return "Anorthositic";
                case PaletteFamily.IronRich: return "IronRich";
                case PaletteFamily.Carbonaceous: return "Carbonaceous";
                case PaletteFamily.Oxidised: return "Oxidised";
                case PaletteFamily.Sulfurous: return "Sulfurous";
                case PaletteFamily.Evaporite: return "Evaporite";
                case PaletteFamily.CleanIce: return "CleanIce";
                case PaletteFamily.DirtyIce: return "DirtyIce";
                case PaletteFamily.Tholin: return "Tholin";
                case PaletteFamily.VolatileIce: return "VolatileIce";
                case PaletteFamily.None: return "";
                default: return p.ToString();
            }
        }

        /// <summary>
        /// Frozen liquid names (research 30 §5.2 rule 2, one dominant liquid): Water, Hydrocarbon, CO2, N2, Sulfur, Magma,
        /// counted from <see cref="LiquidMinCover"/> of the surface; empty below it or for none.
        /// </summary>
        public static string LiquidName(LiquidKind k, double cover)
        {
            if (!(cover >= LiquidMinCover)) return "";
            switch (k)
            {
                case LiquidKind.Water: return "Water";
                case LiquidKind.Hydrocarbon: return "Hydrocarbon";
                case LiquidKind.CO2: return "CO2";
                case LiquidKind.N2: return "N2";
                case LiquidKind.Sulfur: return "Sulfur";
                case LiquidKind.Magma: return "Magma";
                case LiquidKind.None: return "";
                default: return k.ToString();
            }
        }
    }
}
