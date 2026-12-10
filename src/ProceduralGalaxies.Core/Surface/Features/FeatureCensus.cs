using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Surface.State;
using ProceduralGalaxies.Core.Surface.Variety;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.Surface.Features
{
    /// <summary>
    /// The selection census (W5): body character shares, signatures, budgets, per-feature eligibility and selection shares,
    /// each feature's share of the eligible bodies per tier against the tier's band (<see cref="FeatureSelection.TierBand"/>),
    /// how the system pass settled each body, and a digest of every selection, over the variety audit's sample
    /// (<see cref="VarietySampler"/>) with a given registry. It also re-checks the two system-pass promises independently
    /// of the pass: no signature twice among same-regime siblings, no look twice in a system; the carbon look of a
    /// carbon-rich system (SF-152, F26) independently of <see cref="Palettes.Allowed"/>; and every rule of
    /// <see cref="FeatureRules"/> (the F rules, Table A rows, §5.2 rules and research "Needs" lines a character dial can
    /// express, and every cell of the §6.1 rows its themes and palettes stand for) on each stored character and on every
    /// theme and palette the body could take instead, with the documented fallbacks and readings counted as
    /// <c>owner.*</c>; and, given record rules (<see cref="FeatureRules.RecordRule"/>: the stubs' families' rules in tests
    /// and tools), each rule on every body where its feature is eligible. The §6.1 Liq column and water at work, which the
    /// gates and the rules share, are checked against Table A's liquid column (<see cref="TableASea"/>), and a gate stricter
    /// than the rules is a check. Systems are added in sample
    /// order, so the output and the digest are the same on every run, thread count and runtime. Measurement only.
    /// </summary>
    public sealed class FeatureCensus
    {
        /// <summary>
        /// The band check's tolerance: a share is outside its tier's band when the held count is more than this many binomial
        /// standard deviations (plus one body) beyond the band's edge, so a small eligible class is not flagged by chance.
        /// </summary>
        public const double BandSigmas = 3;

        private readonly SortedDictionary<string, long> _counts = new SortedDictionary<string, long>(StringComparer.Ordinal);
        private readonly SortedDictionary<int, long[]> _perFeature = new SortedDictionary<int, long[]>(); // eligible, selected, signature, forced
        private readonly SortedDictionary<int, long[]> _perTier = new SortedDictionary<int, long[]>(); // number × 8 + tier: eligible, held, signature, forced
        private readonly SortedDictionary<int, bool> _signatureCapable = new SortedDictionary<int, bool>();
        private readonly List<int> _bytes = new List<int>();
        private readonly long[,] _rules = new long[FeatureRules.All.Count, 4]; // applies, breaks, breaks among the alternatives, waived
        private readonly IReadOnlyList<FeatureRules.RecordRule> _recordRules;
        private readonly long[,] _recordCounts; // applies (eligible bodies), breaks
        private ulong _digest = 0x4645_4154_4345_4E53UL; // "FEATCENS"

        /// <summary>A census; <paramref name="recordRules"/> are checked on every body where their feature is eligible.</summary>
        public FeatureCensus(IReadOnlyList<FeatureRules.RecordRule>? recordRules = null)
        {
            _recordRules = recordRules ?? Array.Empty<FeatureRules.RecordRule>();
            _recordCounts = new long[_recordRules.Count, 2];
        }

        public long Systems { get; private set; }
        public long Bodies { get; private set; }
        /// <summary>Bodies whose look repeats an earlier body's in the system, counted by the pass.</summary>
        public long Repeats => this["settle." + SettleKind.Repeated];
        /// <summary>Signatures shared by two siblings of one regime (recounted here; must be 0).</summary>
        public long SiblingSignatureRepeats => this["check.siblingSignatureRepeats"];
        /// <summary>Pairs of bodies in one system with the same look, recounted from the stored sets (must equal <see cref="Repeats"/>).</summary>
        public long SystemLookRepeats => this["check.systemLookRepeats"];
        /// <summary>A digest of every selection in sample order.</summary>
        public ulong Digest => _digest;

        public long this[string key] => _counts.TryGetValue(key, out long n) ? n : 0;

        /// <summary>The share of solid bodies counted under <paramref name="key"/>.</summary>
        public double Share(string key) => Bodies == 0 ? 0 : this[key] / (double)Bodies;

        /// <summary>Per SF number: eligible bodies, bodies holding it, as a signature, as a forced signature.</summary>
        public IReadOnlyDictionary<int, long[]> PerFeature => _perFeature;

        /// <summary>One feature's share among the eligible bodies on which it has one tier.</summary>
        public sealed class TierShare
        {
            internal TierShare(int number, Tier tier, bool signature, long[] a)
            {
                Number = number;
                Tier = tier;
                SignatureCapable = signature;
                Eligible = a[0];
                Held = a[1];
                AsSignature = a[2];
                Forced = a[3];
                Verdict = BandVerdict(tier, Eligible, Held);
            }

            public int Number { get; }
            public Tier Tier { get; }
            /// <summary>Whether the feature is declared <see cref="FeatureAttribute.Signature"/>.</summary>
            public bool SignatureCapable { get; }
            public long Eligible { get; }
            public long Held { get; }
            public long AsSignature { get; }
            public long Forced { get; }
            /// <summary>−1 below the tier's band, 0 inside, +1 above (<see cref="BandVerdict"/>).</summary>
            public int Verdict { get; }
            public double Share => Eligible == 0 ? 0 : Held / (double)Eligible;
        }

        /// <summary>
        /// Where <paramref name="held"/> of <paramref name="eligible"/> bodies sits against the band of <paramref name="tier"/>
        /// (research 30 §4.0): −1 below, 0 inside, +1 above, with a tolerance of <see cref="BandSigmas"/> binomial standard
        /// deviations plus one body at each edge.
        /// </summary>
        public static int BandVerdict(Tier tier, long eligible, long held)
        {
            if (eligible <= 0) return 0;
            FeatureSelection.TierBand(tier, out double low, out double high);
            double n = eligible;
            if (held > n * high + BandSigmas * Math.Sqrt(n * high * (1 - high)) + 1) return 1;
            if (held < n * low - BandSigmas * Math.Sqrt(n * low * (1 - low)) - 1) return -1;
            return 0;
        }

        /// <summary>Every feature's share per tier, by SF number then tier.</summary>
        public List<TierShare> TierShares()
        {
            var list = new List<TierShare>();
            foreach (KeyValuePair<int, long[]> kv in _perTier)
            {
                int number = kv.Key / 8;
                list.Add(new TierShare(number, (Tier)(kv.Key % 8), _signatureCapable.TryGetValue(number, out bool sig) && sig, kv.Value));
            }
            return list;
        }

        /// <summary>Signature features whose share of their eligible bodies lies outside their tier's band (must be none).</summary>
        public List<TierShare> SignatureSharesOutOfBand()
        {
            var list = new List<TierShare>();
            foreach (TierShare t in TierShares())
                if (t.SignatureCapable && t.Verdict != 0) list.Add(t);
            return list;
        }

        /// <summary>
        /// The census over <paramref name="systemsPerSeed"/> systems of each seed at <paramref name="surfaceVersion"/>: systems are
        /// generated and selected in parallel chunks and counted in sample order. <paramref name="onSelection"/> sees each
        /// system's selection (sample index) on a worker.
        /// </summary>
        public static FeatureCensus Run(VarietySampler sampler, int systemsPerSeed, int surfaceVersion, FeatureRegistry registry, int threads,
            Action<int, SystemSelection>? onSelection = null, IReadOnlyList<FeatureRules.RecordRule>? recordRules = null)
        {
            if (sampler == null) throw new ArgumentNullException(nameof(sampler));
            if (registry == null) throw new ArgumentNullException(nameof(registry));
            var generator = new SystemGenerator(sampler.Parameters);
            int seeds = VarietySampler.Seeds.Count, total = seeds * systemsPerSeed;
            var regions = new RegionMap[seeds];
            for (int k = 0; k < seeds; k++) regions[k] = new RegionMap(VarietySampler.Seeds[k], sampler.Parameters);
            var census = new FeatureCensus(recordRules);
            const int Chunk = 4096;
            var results = new SystemSelection[Chunk];
            var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, threads) };
            for (int start = 0; start < total; start += Chunk)
            {
                int count = Math.Min(Chunk, total - start), first = start;
                Parallel.For(0, count, options, k =>
                {
                    int i = first + k;
                    int seed = i / systemsPerSeed;
                    SampledStar star = sampler.DrawStar(seed, i % systemsPerSeed);
                    var id = new Vbid(star.Seed, star.Sector, star.Index);
                    if (!GalaxyObjects.TrySystem(sampler.Sectors(seed), generator, regions[seed], id, out StarSystemData? sys) || sys == null)
                        throw new InvalidOperationException("Drawn star " + id + " has no generated system.");
                    SystemSelection sel = SystemSelection.Compute(SystemState.Compute(sys, surfaceVersion), registry);
                    onSelection?.Invoke(i, sel);
                    results[k] = sel;
                });
                for (int k = 0; k < count; k++) census.Add(results[k]);
            }
            return census;
        }

        /// <summary>Adds one system.</summary>
        public void Add(SystemSelection sel)
        {
            if (sel == null) throw new ArgumentNullException(nameof(sel));
            Systems++;
            bool repeatInSystem = false;
            var looks = new List<string>();
            var groups = new List<KeyValuePair<string, int>>(); // (parent/regime, signature)
            foreach (BodySelection b in sel.Bodies)
            {
                if (!b.State.HasSolidSurface) continue;
                Bodies++;
                PlanetState s = b.State;
                FeatureSet f = b.Features;
                _digest = f.Digest(_digest);
                foreach (char ch in b.LookKey) _digest = AddressHash.Combine(_digest, ch);
                if (!f.Any)
                {
                    Count("character.none");
                    continue;
                }
                BodyCharacter c = f.Character;
                string kind = BodyCharacter.IcyKind(s.Kind) ? "icy" : "rocky";
                Count("busyness." + c.Busyness);
                Count("contrast." + c.Contrast);
                Count("theme." + RegimeKey(s.Regime) + "." + c.Theme);
                Count("relief." + RegimeKey(s.Regime) + "." + c.Relief);
                Count("relief." + c.Relief);
                Count("palette." + kind + "." + c.Palette);
                Count("palette." + (c.Palette == Palettes.OnAxis(s) ? "onAxis" : "offAxis"));
                if (!Palettes.Allowed(s).Contains(c.Palette)) Count("check.paletteNotAllowed");
                if ((s.Theme & SystemTheme.CarbonRich) != 0)
                {
                    Count("carbon.bodies");
                    Count("carbon." + kind + "." + c.Palette);
                    if (!KeepsCarbonLook(s.Kind, c.Palette)) Count("check.carbonSystemPalette");
                }
                if (c.Mare != MareClass.None)
                {
                    Count("mare." + RegimeKey(s.Regime) + "." + c.Mare);
                    // The research's 40/40/20 applies where maria can form (SF-44: volcanism now or before).
                    if (FeatureRules.VolcanismNowOrBefore(s)) Count("mare.capable." + c.Mare);
                    else Count("mare.neverVolcanic." + c.Mare);
                }
                CheckRules(s, c);
                Count("regime." + RegimeKey(s.Regime));
                Count("settle." + b.Settle);
                if (b.Settle == SettleKind.Repeated) repeatInSystem = true;
                if (c.Problem() != null) Count("check.badCharacter");
                if (f.Problem(sel.Version, 1e6) != null) Count("check.badSet");

                int sigs = 0, forced = 0, optional = 0, defaults = 0, anomalies = 0;
                foreach (FeatureRecord r in f.Records)
                {
                    long[] pf = Feature(r.Number);
                    pf[1]++;
                    if (r.IsSignature)
                    {
                        sigs++;
                        pf[2]++;
                        groups.Add(new KeyValuePair<string, int>((s.ParentId?.ToString() ?? "*") + "/" + (int)s.Regime, r.Number));
                    }
                    if ((r.Flags & RecordFlags.Forced) != 0)
                    {
                        forced++;
                        pf[3]++;
                    }
                    if ((r.Flags & RecordFlags.Default) != 0) defaults++;
                    else if ((r.Flags & RecordFlags.Anomaly) != 0) anomalies++;
                    else if (!r.IsSignature) optional++;
                }
                for (int i = 0; i < sel.Registry.Count; i++)
                {
                    FeatureDef d = sel.Registry.Features[i];
                    if (d.Info.Since > sel.Version || d.Needs(s) == Eligibility.No) continue;
                    for (int k = 0; k < _recordRules.Count; k++)
                    {
                        if (_recordRules[k].Number != d.Number) continue;
                        _recordCounts[k, 0]++;
                        if (_recordRules[k].Holds(s)) continue;
                        _recordCounts[k, 1]++;
                        Count("check.recordRuleBreaks");
                    }
                    Feature(d.Number)[0]++;
                    _signatureCapable[d.Number] = d.Info.Signature;
                    long[] t = TierRow(d.Number, d.Rarity(s));
                    t[0]++;
                    FeatureRecord? held = f.Find(d.Number);
                    if (held == null) continue;
                    t[1]++;
                    if (held.IsSignature) t[2]++;
                    if ((held.Flags & RecordFlags.Forced) != 0) t[3]++;
                }
                // The cap the body's busyness and roll allow, against what its roll winners filled (research 30 §8.2-§8.3).
                int cap = FeatureSelection.SignatureCount(c.Busyness, s.Regime, FeatureSelection.SignatureCountRoll(FeatureStreams.BodyBase(s.Id)));
                if (sigs - forced > cap) Count("check.signaturesOverCap");
                Count("signatures." + sigs);
                Count("signatures.cap." + cap);
                if (s.Regime == TectonicRegime.DeadLid || s.Regime == TectonicRegime.DeadIce)
                {
                    Count("signatures.dead." + sigs);
                    Count("signatures.dead.cap." + cap);
                    Count("dead.bodies");
                }
                if (forced > 0) Count("signatures.forcedBodies");
                Count("records.total", f.Count);
                Count("records.optional", optional);
                Count("records.defaults", defaults);
                Count("records.anomalies", anomalies);
                Count("records.trimmed", b.Trimmed.Count);
                Count("records.excluded", b.Excluded.Count);
                if (optional > c.Budget) Count("check.overBudget");
                Count("optional." + c.Busyness + "." + Math.Min(optional, 12));
                Count("attempts.total", b.Attempts);
                _bytes.Add(f.StoredBytes());

                // The look, recomputed from the stored set alone.
                string look = SelectionLook.Key(s, c, f.Signatures());
                if (look != b.LookKey) Count("check.lookMismatch");
                if (looks.Contains(look)) Count("check.systemLookRepeats");
                looks.Add(look);
            }
            for (int i = 0; i < groups.Count; i++)
                for (int j = i + 1; j < groups.Count; j++)
                    if (groups[i].Key == groups[j].Key && groups[i].Value == groups[j].Value) Count("check.siblingSignatureRepeats");
            if (repeatInSystem) Count("systems.withRepeat");
        }

        /// <summary>
        /// Every rule of <see cref="FeatureRules"/> on the stored character, and the theme and palette rules on every theme
        /// (<see cref="Themes.Of(PlanetState)"/>) and palette (<see cref="Palettes.Allowed"/>) the body could take instead
        /// (redraws, the exhaustive step). A break of a §6.1 cell that the regime's documented fallback waives counts as
        /// <c>owner.waived.*</c>, not as a break; the owner decisions and readings of <see cref="FeatureRules.NotEnforced"/>
        /// count as <c>owner.*</c>. Also counted: bodies on their regime's fallback (<c>fallback.*</c>) and themes the gates
        /// remove though no rule forbids them (<c>gate.stricter.*</c>, variety the gates give up; each also
        /// <c>check.gateStricter</c>, which must be 0). The Liq column and water at work are checked against Table A
        /// (<see cref="CheckLiquid"/>).
        /// </summary>
        private void CheckRules(PlanetState s, BodyCharacter c)
        {
            CheckLiquid(s);
            IReadOnlyList<FeatureRules.Rule> rules = FeatureRules.All;
            for (int i = 0; i < rules.Count; i++)
            {
                FeatureRules.Rule rule = rules[i];
                if (!rule.Applies(s, c)) continue;
                _rules[i, 0]++;
                if (!rule.RawBreaks(s, c)) continue;
                if (!rule.Breaks(s, c))
                {
                    _rules[i, 3]++;
                    Count("owner.waived." + rule.Id);
                    continue;
                }
                _rules[i, 1]++;
                Count("check.ruleBreaks");
                Named(rule.Id);
            }
            foreach (Theme t in Themes.Of(s))
            {
                var alt = new BodyCharacter(c.Busyness, t, c.Contrast, c.Relief, c.Palette, c.Mare, c.MareFraction);
                for (int i = 0; i < rules.Count; i++)
                    if (rules[i].Dial == FeatureRules.Dial.Theme && rules[i].Breaks(s, alt))
                    {
                        _rules[i, 2]++;
                        Count("check.alternativeBreaks");
                        Named(rules[i].Id);
                    }
            }
            foreach (PaletteFamily p in Palettes.Allowed(s))
            {
                BodyCharacter alt = c.With(c.Busyness, p);
                for (int i = 0; i < rules.Count; i++)
                    if (rules[i].Dial == FeatureRules.Dial.Palette && rules[i].Breaks(s, alt))
                    {
                        _rules[i, 2]++;
                        Count("check.alternativeBreaks");
                        Named(rules[i].Id);
                    }
            }
            foreach (var (id, _) in FeatureRules.NotEnforced)
                if (FeatureRules.OwnerCase(id, s, c)) Count("owner." + id);
            if (Themes.UsesFallback(s)) Count("fallback." + RegimeKey(s.Regime) + "." + Themes.Fallback(s.Regime));
            if (Themes.UsesFallback(s) != FeatureRules.FallbackNeeded(s)) Count("check.fallbackMismatch");
            foreach (Theme t in Themes.Of(s.Regime))
            {
                if (Themes.Allows(s, t)) continue;
                var alt = new BodyCharacter(c.Busyness, t, c.Contrast, c.Relief, c.Palette, c.Mare, c.MareFraction);
                bool forbidden = false;
                for (int i = 0; i < rules.Count && !forbidden; i++)
                    forbidden = rules[i].Dial == FeatureRules.Dial.Theme && rules[i].RawBreaks(s, alt);
                if (forbidden) continue;
                Count("gate.stricter." + RegimeKey(s.Regime) + "." + t);
                Count("check.gateStricter");
            }
        }

        /// <summary>
        /// Table A's liquid column (research 30 §5.1), written out here rather than read from <see cref="FeatureRules.Sea"/>
        /// or <see cref="Themes"/>: a sea or lake is the liquid of a row whose column names one (A4 N2 seas, A5 hydrocarbon
        /// lakes, A6 CO2 seas, A7 brines, ammonia-water and ice-lidded seas, A8 oceans, lakes and brines, A10 the stored KSP
        /// ocean) or the Ocean kind's stored sea; A3's "dark brine seeps", A1's vent-fed ponds, A13's sulfur pools and A14's
        /// magma are not.
        /// </summary>
        internal static bool TableASea(PlanetState s)
        {
            bool liquid = s.Liquid == LiquidKind.Water || s.Liquid == LiquidKind.Hydrocarbon || s.Liquid == LiquidKind.CO2 || s.Liquid == LiquidKind.N2;
            if (!liquid) return false;
            if (s.Kind == BodyKind.Ocean) return true;
            switch (s.AirRow)
            {
                case AirRow.A4:
                case AirRow.A5:
                case AirRow.A6:
                case AirRow.A7:
                case AirRow.A8:
                case AirRow.A10: return true;
                default: return false;
            }
        }

        /// <summary>
        /// The §6.1 Liq column (<see cref="FeatureRules.Sea"/> and the gates' reading) and water at work (F23, the plates row's
        /// Liq R) against Table A's liquid column (<see cref="TableASea"/>): any disagreement counts as
        /// <c>check.liqNotTableA</c> or <c>check.waterAtWorkNotTableA</c> (must be 0). Bodies with a liquid are counted per row,
        /// liquid and reading (<c>liq.&lt;row&gt;.&lt;liquid&gt;.sea|notSea</c>), and Table A A3's brine seeps per regime
        /// (<c>seeps.&lt;regime&gt;</c>), so the class the Liq cells leave alone is in the report.
        /// </summary>
        private void CheckLiquid(PlanetState s)
        {
            bool sea = TableASea(s);
            if (FeatureRules.Sea(s) != sea || Themes.Sea(s) != sea) Count("check.liqNotTableA");
            bool water = s.PlateWater || (s.Liquid == LiquidKind.Water && sea);
            if (FeatureRules.WaterAtWork(s) != water || Themes.WaterAtWork(s) != water) Count("check.waterAtWorkNotTableA");
            if (s.Liquid != LiquidKind.None) Count("liq." + s.AirRow + "." + s.Liquid + (sea ? ".sea" : ".notSea"));
            if (s.AirRow == AirRow.A3 && s.Liquid == LiquidKind.Water) Count("seeps." + RegimeKey(s.Regime));
        }

        /// <summary>
        /// The W5 review's named checks (each also a rule line): maria or a mare theme without volcanism (SF-44), grooves
        /// without an active or once-heated ice shell (SF-104), the sulfur palette outside HP and volcanic SL, without heat or
        /// with oxygen (SF-115, F20, F7).
        /// </summary>
        private void Named(string ruleId)
        {
            switch (ruleId)
            {
                case "SF-44.theme":
                case "SF-44.maria": Count("check.mareWithoutVolcanism"); break;
                case "SF-104": Count("check.groovesWithoutPastHeat"); break;
                case "SF-58":
                case "6.1.grooves.young": Count("check.icyThemeOnYoungGround"); break;
                case "SF-115":
                case "F20.sulfur":
                case "F7.sulfur": Count("check.sulfurPaletteRegime"); break;
            }
        }

        /// <summary>Per rule of <see cref="FeatureRules.All"/>: bodies it applies to, bodies that break it, breaks among the alternatives.</summary>
        public long RuleCount(string id, int column)
        {
            for (int i = 0; i < FeatureRules.All.Count; i++)
                if (FeatureRules.All[i].Id == id) return _rules[i, column];
            throw new ArgumentException("No rule " + id, nameof(id));
        }

        /// <summary>
        /// Breaks of every rule, on stored characters, on the alternatives and of the record rules, fallback mismatches, gates
        /// stricter than the rules, and Liq or water-at-work readings that disagree with Table A (must be 0).
        /// </summary>
        public long RuleBreaks => this["check.ruleBreaks"] + this["check.alternativeBreaks"] + this["check.recordRuleBreaks"] + this["check.fallbackMismatch"] +
                                  this["check.gateStricter"] + this["check.liqNotTableA"] + this["check.waterAtWorkNotTableA"];

        /// <summary>Per record rule (by index in the census's list): bodies where its feature is eligible, and bodies that break it.</summary>
        public long RecordRuleCount(int index, int column) => _recordCounts[index, column];

        /// <summary>
        /// SF-152 and F26, written out here rather than read from <see cref="Palettes.Allowed"/> so the census checks the rule
        /// and not the list: in a carbon-rich system a rocky body is Carbonaceous, an icy body Carbonaceous, Tholin or
        /// VolatileIce (never a water-ice family).
        /// </summary>
        internal static bool KeepsCarbonLook(BodyKind kind, PaletteFamily family) =>
            family == PaletteFamily.Carbonaceous ||
            (BodyCharacter.IcyKind(kind) && (family == PaletteFamily.Tholin || family == PaletteFamily.VolatileIce));

        private long[] Feature(int number)
        {
            if (!_perFeature.TryGetValue(number, out long[]? a))
            {
                a = new long[4];
                _perFeature.Add(number, a);
            }
            return a;
        }

        private long[] TierRow(int number, Tier tier)
        {
            int key = number * 8 + (int)tier;
            if (!_perTier.TryGetValue(key, out long[]? a))
            {
                a = new long[4];
                _perTier.Add(key, a);
            }
            return a;
        }

        private void Count(string key, long n = 1)
        {
            _counts.TryGetValue(key, out long v);
            _counts[key] = v + n;
        }

        private static string VerdictName(int verdict) => verdict > 0 ? "ABOVE" : verdict < 0 ? "BELOW" : "inside";

        private static string RegimeKey(TectonicRegime r)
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
                default: return "none";
            }
        }

        /// <summary>The report lines: every count with its share of solid bodies, per-feature rows, sizes and the digest.</summary>
        public List<string> Lines(FeatureRegistry? registry = null)
        {
            CultureInfo ci = CultureInfo.InvariantCulture;
            var lines = new List<string>
            {
                string.Format(ci, "systems {0} solidBodies {1}", Systems, Bodies),
                "digest 0x" + _digest.ToString("X16", ci),
            };
            foreach (KeyValuePair<string, long> kv in _counts)
                lines.Add(string.Format(ci, "{0} {1} ({2:0.0000})", kv.Key, kv.Value, Bodies == 0 ? 0 : kv.Value / (double)Bodies));
            long dead = this["dead.bodies"];
            if (dead > 0)
                lines.Add(string.Format(ci, "derived.dead.noSignatureShare {0:0.0000} capZeroShare {1:0.0000}", this["signatures.dead.0"] / (double)dead,
                    this["signatures.dead.cap.0"] / (double)dead));
            long withSet = Bodies - this["character.none"];
            if (withSet > 0)
                lines.Add(string.Format(ci, "derived.recordsPerBody {0:0.000} optionalPerBody {1:0.000} attemptsPerBody {2:0.0000}",
                    this["records.total"] / (double)withSet, this["records.optional"] / (double)withSet, this["attempts.total"] / (double)withSet));
            if (Systems > 0) lines.Add(string.Format(ci, "derived.systemsWithRepeat {0:0.000000}", this["systems.withRepeat"] / (double)Systems));
            if (_bytes.Count > 0)
            {
                int[] b = _bytes.ToArray();
                Array.Sort(b);
                long sum = 0;
                foreach (int x in b) sum += x;
                lines.Add(string.Format(ci, "bytes.perBody mean {0:0} p50 {1} p99 {2} max {3}", sum / (double)b.Length, b[b.Length / 2],
                    b[Math.Min(b.Length - 1, (int)(0.99 * b.Length))], b[b.Length - 1]));
            }
            foreach (KeyValuePair<int, long[]> kv in _perFeature)
            {
                long[] a = kv.Value;
                string name = registry?.NameOf(kv.Key) ?? "";
                lines.Add(string.Format(ci, "SF-{0:000} eligible {1:0.0000} selected {2:0.00000} conditional {3:0.0000} signature {4:0.00000} forced {5} {6}",
                    kv.Key, Bodies == 0 ? 0 : a[0] / (double)Bodies, Bodies == 0 ? 0 : a[1] / (double)Bodies, a[0] == 0 ? 0 : a[1] / (double)a[0],
                    Bodies == 0 ? 0 : a[2] / (double)Bodies, a[3], name).TrimEnd());
            }

            // Shares of eligible bodies per tier against the tier's band (research 30 §4.0), then a summary per tier.
            List<TierShare> shares = TierShares();
            foreach (TierShare t in shares)
            {
                FeatureSelection.TierBand(t.Tier, out double low, out double high);
                lines.Add(string.Format(ci, "tier.SF-{0:000}.{1} eligible {2} held {3} share {4:0.00000} band {5:0.####}-{6:0.####} {7} signatureFeature {8} asSignature {9} forced {10}",
                    t.Number, t.Tier, t.Eligible, t.Held, t.Share, low, high, VerdictName(t.Verdict), t.SignatureCapable ? 1 : 0, t.AsSignature, t.Forced));
            }
            for (Tier tier = Tier.Common; tier <= Tier.Anomaly; tier++)
            {
                FeatureSelection.TierBand(tier, out double low, out double high);
                var sb = new StringBuilder();
                sb.Append("tierSummary.").Append(tier).Append(string.Format(ci, " band {0:0.####}-{1:0.####}", low, high));
                foreach (bool signature in new[] { true, false })
                {
                    int features = 0, inside = 0, above = 0, below = 0;
                    long eligible = 0, held = 0;
                    var outside = new List<string>();
                    foreach (TierShare t in shares)
                    {
                        if (t.Tier != tier || t.SignatureCapable != signature) continue;
                        features++;
                        eligible += t.Eligible;
                        held += t.Held;
                        if (t.Verdict > 0) above++;
                        else if (t.Verdict < 0) below++;
                        else inside++;
                        if (t.Verdict != 0) outside.Add("SF-" + t.Number.ToString("000", ci) + (t.Verdict > 0 ? "+" : "-"));
                    }
                    sb.Append(signature ? " signatureFeatures " : " otherFeatures ").Append(features.ToString(ci))
                      .Append(" inside ").Append(inside.ToString(ci)).Append(" above ").Append(above.ToString(ci)).Append(" below ").Append(below.ToString(ci))
                      .Append(string.Format(ci, " pooledShare {0:0.00000}", eligible == 0 ? 0 : held / (double)eligible))
                      .Append(" outside ").Append(outside.Count == 0 ? "-" : string.Join(",", outside.ToArray()));
                }
                lines.Add(sb.ToString());
            }
            lines.Add(string.Format(ci, "check.signatureTierOutOfBand {0}", SignatureSharesOutOfBand().Count));
            foreach (string named in new[] { "check.ruleBreaks", "check.alternativeBreaks", "check.recordRuleBreaks", "check.fallbackMismatch",
                         "check.mareWithoutVolcanism", "check.groovesWithoutPastHeat", "check.icyThemeOnYoungGround", "check.sulfurPaletteRegime",
                         "check.gateStricter", "check.liqNotTableA", "check.waterAtWorkNotTableA" })
                lines.Add(string.Format(ci, "{0}.total {1}", named, this[named]));
            for (int i = 0; i < FeatureRules.All.Count; i++)
                lines.Add(string.Format(ci, "rule.{0} dial {1} applies {2} breaks {3} alternativeBreaks {4} waived {5}", FeatureRules.All[i].Id, FeatureRules.All[i].Dial,
                    _rules[i, 0], _rules[i, 1], _rules[i, 2], _rules[i, 3]));
            for (int k = 0; k < _recordRules.Count; k++)
                lines.Add(string.Format(ci, "recordRule.SF-{0:000}.{1} eligible {2} breaks {3}", _recordRules[k].Number, _recordRules[k].Id, _recordCounts[k, 0],
                    _recordCounts[k, 1]));
            return lines;
        }
    }
}
