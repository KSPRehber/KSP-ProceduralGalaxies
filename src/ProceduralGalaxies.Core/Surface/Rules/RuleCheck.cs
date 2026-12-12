using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Surface.Features;
using ProceduralGalaxies.Core.Surface.State;
using ProceduralGalaxies.Core.Surface.Variety;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.Surface.Rules
{
    /// <summary>
    /// The consistency checker of surface features W7 (plan: "F1-F30 and the Table A coverage test over a 20,000-system sector
    /// sample on every merge"): over the variety audit's sample (<see cref="VarietySampler"/>, 5,000 systems per seed by
    /// default) it runs every layer of research 30 §5.8 on every body: the planet state's rules (<see cref="StateRules"/>,
    /// every solid body), the stored character's rules (<see cref="FeatureRules"/>, version 5 and later; versions 1-4 store
    /// none) and the look rules (<see cref="LookRules"/>, every mapped body with a surface), counts Table A's coverage, and
    /// reproduces the audit's flags (<see cref="AuditFlags"/>) with the reason each flagged body is flagged. Systems are
    /// built in parallel and counted in sample order, so the result (and its digest) never depends on the thread count.
    /// Measurement only: nothing in generation reads it.
    /// </summary>
    public sealed class RuleCheck
    {
        /// <summary>Examples kept per look rule and per unexplained flag.</summary>
        public const int ExamplesPerRule = 3;

        private readonly long[,] _state = new long[StateRules.All.Count, 2];
        private readonly long[,] _feature = new long[FeatureRules.All.Count, 2];
        private readonly long[,] _look = new long[LookRules.All.Count, 2];
        private readonly int[] _flag = new int[AuditFlags.All.Count];
        private readonly SortedDictionary<string, int>[] _why = NewWhy();
        private readonly int[] _rows = new int[18];
        private readonly List<string>[] _lookExamples = NewLists(LookRules.All.Count);
        private readonly List<string> _unexplained = new List<string>();
        private readonly List<string> _airExamples = new List<string>();
        private readonly SortedDictionary<string, int> _checks = new SortedDictionary<string, int>(StringComparer.Ordinal);
        private ulong _digest = 0x5255_4C45_4348_4B01UL;

        private RuleCheck(int systemsPerSeed, int surfaceVersion)
        {
            SystemsPerSeed = systemsPerSeed;
            SurfaceVersion = surfaceVersion;
            foreach (string c in Checks) _checks[c] = 0;
        }

        /// <summary>The checks that must be 0 on every sample (carried physics cases and data agreement).</summary>
        public static readonly string[] Checks =
        {
            // W5 physics review, case 2: the pressure form (Themes, P under 3 kPa) and the row form (FeatureRules, A3) of the seeps agree.
            "check.brineSeepsAgree",
            // W5 physics review, case 1: the Sulfurous palette is never chosen beside surface water (brine seeps included). Judged
            // on what the palette dial can pick, not on the gate (SulfurAllowed holds the water clause by construction): the
            // on-axis family and every allowed family (the off-axis draw, the redraws and the exhaustive step pick from these)
            // of each solid body with water, and from version 5 each stored character (FeatureRules SF-115.water).
            "check.sulfurBesideWater",
            // Table A coverage: every solid body falls in a row.
            "check.noTableARow",
        };

        public int SystemsPerSeed { get; }
        public int SurfaceVersion { get; }
        public int Systems { get; private set; }
        /// <summary>Solid bodies of the planet state (mapped or not).</summary>
        public int StateBodies { get; private set; }
        /// <summary>Mapped bodies with a stored surface (the audit's bodies).</summary>
        public int LookBodies { get; private set; }
        /// <summary>Bodies raising a flag of the audit's union.</summary>
        public int Union { get; private set; }
        /// <summary>Bodies raising one of the audit's strict flags.</summary>
        public int StrictUnion { get; private set; }
        /// <summary>The frost flag on the Sulfur style.</summary>
        public int FrostOnSulfur { get; private set; }
        /// <summary>Mapped bodies whose KSP air (present or not) differs from the planet state's (information, not a rule).</summary>
        public int AirDiffers { get; private set; }
        /// <summary>Bodies breaking at least one look rule.</summary>
        public int LookAny { get; private set; }
        /// <summary>
        /// Bodies showing water-ice or snow ground that F18.waterIce allows only through a sublimation lag
        /// (<see cref="LookRules.WaterIceOnLagOnly"/>; owner reading <c>owner.reading.waterIceLag</c>): what a stricter rule would add.
        /// </summary>
        public int WaterIceOnLag { get; private set; }
        /// <summary>Of <see cref="WaterIceOnLag"/>, the bodies that show snow ground.</summary>
        public int SnowOnLag { get; private set; }
        /// <summary>A digest of every body's broken rules and flags, in sample order.</summary>
        public ulong Digest => _digest;

        private static SortedDictionary<string, int>[] NewWhy()
        {
            var a = new SortedDictionary<string, int>[AuditFlags.All.Count];
            for (int i = 0; i < a.Length; i++) a[i] = new SortedDictionary<string, int>(StringComparer.Ordinal);
            return a;
        }

        private static List<string>[] NewLists(int n)
        {
            var a = new List<string>[n];
            for (int i = 0; i < n; i++) a[i] = new List<string>();
            return a;
        }

        /// <summary>
        /// The check over <paramref name="systemsPerSeed"/> systems of each of the sampler's seeds at
        /// <paramref name="surfaceVersion"/>, mapped as the audit maps (<see cref="ScaleProfile.Stock"/>, <see cref="PoolLimits.Default"/>).
        /// </summary>
        public static RuleCheck Run(VarietySampler sampler, int systemsPerSeed, int surfaceVersion, int threads)
        {
            if (sampler == null) throw new ArgumentNullException(nameof(sampler));
            var generator = new SystemGenerator(sampler.Parameters);
            var mapper = new KspMapper(ScaleProfile.Stock, PoolLimits.Default, appearance: true, surfaceVersion: surfaceVersion);
            int seeds = VarietySampler.Seeds.Count, total = seeds * systemsPerSeed;
            var check = new RuleCheck(systemsPerSeed, surfaceVersion);
            const int Chunk = 2048;
            var built = new VarietySystem[Chunk];
            var states = new SystemState[Chunk];
            var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, threads) };
            for (int start = 0; start < total; start += Chunk)
            {
                int count = Math.Min(Chunk, total - start), first = start;
                Parallel.For(0, count, options, k =>
                {
                    int i = first + k;
                    VarietySystem vs = sampler.Build(i / systemsPerSeed, i % systemsPerSeed, generator, mapper);
                    built[k] = vs;
                    states[k] = SystemState.Compute(vs.System, surfaceVersion);
                });
                for (int k = 0; k < count; k++)
                {
                    check.Add(built[k], states[k]);
                    built[k] = null!;
                    states[k] = null!;
                }
            }
            return check;
        }

        /// <summary>Adds one system: its mapped bodies' looks (<paramref name="vs"/>) and its state (<paramref name="state"/>).</summary>
        public void Add(VarietySystem vs, SystemState state)
        {
            if (vs == null) throw new ArgumentNullException(nameof(vs));
            if (state == null) throw new ArgumentNullException(nameof(state));
            Systems++;
            foreach (PlanetState s in state.Bodies)
            {
                if (!s.HasSolidSurface) continue;
                StateBodies++;
                for (int i = 0; i < StateRules.All.Count; i++)
                {
                    StateRules.Rule r = StateRules.All[i];
                    if (!r.Applies(s)) continue;
                    _state[i, 0]++;
                    if (r.Breaks(s)) _state[i, 1]++;
                }
                _rows[(int)s.AirRow]++;
                if (s.AirRow == AirRow.None) Count("check.noTableARow");
                if (Themes.BrineSeeps(s) != FeatureRules.BrineSeeps(s)) Count("check.brineSeepsAgree");
                if (s.Liquid == LiquidKind.Water && (Palettes.OnAxis(s) == PaletteFamily.Sulfurous || Palettes.Allowed(s).Contains(PaletteFamily.Sulfurous)))
                    Count("check.sulfurBesideWater");
            }
            foreach (VarietyBody b in vs.Bodies)
            {
                PlanetState? s = state.For(b.Body.Id);
                if (s == null || !s.HasSolidSurface) continue;
                LookBodies++;
                var f = LookFacts.Of(b.Ksp, b.Body, b.Surface, b.Cloud);
                if (f.HasAir != s.HasAir)
                {
                    // Not a rule: the mapper's air and the state's differ (reported; the look rules read the state's physics).
                    AirDiffers++;
                    if (_airExamples.Count < ExamplesPerRule) _airExamples.Add(Example(vs, f, s));
                }
                ulong h = AddressHash.Combine(_digest, SystemGenerator.BodyHash(s.Id));
                BodyCharacter c = f.Character;
                if (c.IsSet && c.Palette == PaletteFamily.Sulfurous && s.Liquid == LiquidKind.Water) Count("check.sulfurBesideWater");
                if (LookRules.WaterIceOnLagOnly(f, s))
                {
                    // owner.reading.waterIceLag: F18.waterIce holds here only because it reads a lag as ice that can lie.
                    WaterIceOnLag++;
                    if (f.Shows(GroundFamily.Snow)) SnowOnLag++;
                }
                if (c.IsSet)
                    for (int i = 0; i < FeatureRules.All.Count; i++)
                    {
                        FeatureRules.Rule r = FeatureRules.All[i];
                        if (!r.Applies(s, c)) continue;
                        _feature[i, 0]++;
                        if (r.Breaks(s, c))
                        {
                            _feature[i, 1]++;
                            h = AddressHash.Combine(h, 0x1000UL + (ulong)i);
                        }
                    }
                bool any = false;
                for (int i = 0; i < LookRules.All.Count; i++)
                {
                    LookRules.Rule r = LookRules.All[i];
                    if (!r.Applies(f, s)) continue;
                    _look[i, 0]++;
                    if (r.Holds(f, s)) continue;
                    _look[i, 1]++;
                    any = true;
                    h = AddressHash.Combine(h, 0x2000UL + (ulong)i);
                    if (_lookExamples[i].Count < ExamplesPerRule) _lookExamples[i].Add(Example(vs, f, s));
                }
                if (any) LookAny++;
                bool union = false, strict = false;
                for (int i = 0; i < AuditFlags.All.Count; i++)
                {
                    AuditFlag a = AuditFlags.All[i];
                    string? why = a.Explain(f, s);
                    if (why == null) continue;
                    _flag[i]++;
                    _why[i].TryGetValue(why, out int n);
                    _why[i][why] = n + 1;
                    h = AddressHash.Combine(h, 0x3000UL + (ulong)i);
                    if (a.InUnion) union = true;
                    if (a.Strict) strict = true;
                    if (a.Id == "frost>63K" && f.Style == SurfaceStyle.Sulfur) FrostOnSulfur++;
                    if (why == "unexplained" && _unexplained.Count < 20) _unexplained.Add(a.Id + " " + Example(vs, f, s));
                }
                if (union) Union++;
                if (strict) StrictUnion++;
                _digest = h;
            }
        }

        private void Count(string key)
        {
            _checks.TryGetValue(key, out int n);
            _checks[key] = n + 1;
        }

        private static string Example(VarietySystem vs, LookFacts f, PlanetState s) =>
            "seed" + vs.Star.SeedIndex + "/" + vs.Star.Sample + " " + f + " | state " + s.AirRow + " " + s.Regime + " Ts " +
            s.SurfaceTemperatureK.ToString("0", CultureInfo.InvariantCulture) + " K liq " + s.Liquid + " life " + s.Life;

        /// <summary>Applies and breaks of the look rule <paramref name="id"/>.</summary>
        public (long Applies, long Breaks) Look(string id)
        {
            for (int i = 0; i < LookRules.All.Count; i++)
                if (LookRules.All[i].Id == id) return (_look[i, 0], _look[i, 1]);
            throw new ArgumentException("No look rule " + id, nameof(id));
        }

        /// <summary>Applies and breaks of the state rule <paramref name="id"/>.</summary>
        public (long Applies, long Breaks) State(string id)
        {
            for (int i = 0; i < StateRules.All.Count; i++)
                if (StateRules.All[i].Id == id) return (_state[i, 0], _state[i, 1]);
            throw new ArgumentException("No state rule " + id, nameof(id));
        }

        /// <summary>Breaks of every state rule, summed.</summary>
        public long StateBreaks
        {
            get
            {
                long n = 0;
                for (int i = 0; i < StateRules.All.Count; i++) n += _state[i, 1];
                return n;
            }
        }

        /// <summary>Breaks of every feature rule on stored characters, summed (0 at versions 1-4: none is stored).</summary>
        public long FeatureBreaks
        {
            get
            {
                long n = 0;
                for (int i = 0; i < FeatureRules.All.Count; i++) n += _feature[i, 1];
                return n;
            }
        }

        /// <summary>The bodies raising the audit flag <paramref name="id"/>.</summary>
        public int Flag(string id)
        {
            for (int i = 0; i < AuditFlags.All.Count; i++)
                if (AuditFlags.All[i].Id == id) return _flag[i];
            throw new ArgumentException("No audit flag " + id, nameof(id));
        }

        /// <summary>Why the bodies raising flag <paramref name="id"/> raise it (<see cref="AuditFlag.Explain"/>), with counts.</summary>
        public IReadOnlyDictionary<string, int> Why(string id)
        {
            for (int i = 0; i < AuditFlags.All.Count; i++)
                if (AuditFlags.All[i].Id == id) return _why[i];
            throw new ArgumentException("No audit flag " + id, nameof(id));
        }

        /// <summary>The value of check <paramref name="key"/> (<see cref="Checks"/>).</summary>
        public int Check(string key) => _checks.TryGetValue(key, out int n) ? n : 0;

        /// <summary>Bodies (state, solid) in Table A row <paramref name="row"/>.</summary>
        public int RowBodies(AirRow row) => _rows[(int)row];

        /// <summary>Examples of unexplained flagged bodies (at most 20).</summary>
        public IReadOnlyList<string> Unexplained => _unexplained;

        /// <summary>The report: one fact per line, stable under .NET and Mono.</summary>
        public List<string> Lines(bool examples = false)
        {
            CultureInfo ci = CultureInfo.InvariantCulture;
            var lines = new List<string>
            {
                string.Format(ci, "sample.systemsPerSeed {0} seeds {1} systems {2} surfaceVersion {3} mapper {4}", SystemsPerSeed, VarietySampler.Seeds.Count,
                    Systems, SurfaceVersion, KspMapper.Version),
                string.Format(ci, "bodies.state {0} bodies.look {1}", StateBodies, LookBodies),
                string.Format(ci, "digest 0x{0:X16}", Digest),
            };
            foreach (string c in Checks) lines.Add(string.Format(ci, "{0} {1}", c, Check(c)));
            lines.Add(string.Format(ci, "info.airDiffers {0} (KSP air and the planet state's air differ; not a rule)", AirDiffers));
            lines.Add(string.Format(ci, "info.waterIceOnLag {0} snow {1} (water-ice or snow ground F18.waterIce allows only through a sublimation lag; owner.reading.waterIceLag)",
                WaterIceOnLag, SnowOnLag));
            foreach (var (id, reason) in LookRules.OwnerReadings) lines.Add(id + " " + reason);
            lines.Add(string.Format(ci, "state.breaks {0} over {1} rules", StateBreaks, StateRules.All.Count));
            for (int i = 0; i < StateRules.All.Count; i++)
                if (_state[i, 1] > 0)
                    lines.Add(string.Format(ci, "state.rule.{0} applies {1} breaks {2}", StateRules.All[i].Id, _state[i, 0], _state[i, 1]));
            lines.Add(string.Format(ci, "feature.storedCharacter.breaks {0} over {1} rules{2}", FeatureBreaks, FeatureRules.All.Count,
                SurfaceVersion < FeatureSet.FirstVersion ? " (versions 1-4 store no character; --feature-census judges the selection)" : ""));
            for (int i = 0; i < FeatureRules.All.Count; i++)
                if (_feature[i, 1] > 0)
                    lines.Add(string.Format(ci, "feature.rule.{0} applies {1} breaks {2}", FeatureRules.All[i].Id, _feature[i, 0], _feature[i, 1]));
            double bodies = Math.Max(1, LookBodies);
            lines.Add(string.Format(ci, "look.anyBreak {0} share {1:0.000000}", LookAny, LookAny / bodies));
            for (int i = 0; i < LookRules.All.Count; i++)
                lines.Add(string.Format(ci, "look.rule.{0} applies {1} breaks {2} share {3:0.000000}", LookRules.All[i].Id, _look[i, 0], _look[i, 1],
                    _look[i, 1] / bodies));
            lines.Add(string.Format(ci, "audit.union {0} share {1:0.000000} (v4 audit {2}, {3:0.000000})", Union, Union / bodies, AuditFlags.V4Union,
                AuditFlags.V4Union / (double)AuditFlags.V4Bodies));
            lines.Add(string.Format(ci, "audit.strictUnion {0} share {1:0.000000}", StrictUnion, StrictUnion / bodies));
            for (int i = 0; i < AuditFlags.All.Count; i++)
            {
                AuditFlag a = AuditFlags.All[i];
                var parts = new List<string>();
                foreach (KeyValuePair<string, int> kv in _why[i]) parts.Add(kv.Key + " " + kv.Value.ToString(ci));
                lines.Add(string.Format(ci, "audit.flag.{0} {1} share {2:0.000000} (v4 audit {3}){4} why: {5}", a.Id.Replace(' ', '_'), _flag[i],
                    _flag[i] / bodies, a.V4Count, a.InUnion ? "" : " outside the union", parts.Count == 0 ? "-" : string.Join(", ", parts)));
            }
            lines.Add(string.Format(ci, "audit.flag.frost>63K.sulfurStyle {0} (v4 audit {1})", FrostOnSulfur, AuditFlags.V4FrostOnSulfur));
            foreach (TableARow r in TableA.Rows)
                lines.Add(string.Format(ci, "tableA.{0} bodies {1}", r.Row, _rows[(int)r.Row]));
            if (examples)
            {
                for (int i = 0; i < LookRules.All.Count; i++)
                    foreach (string e in _lookExamples[i]) lines.Add("example.look." + LookRules.All[i].Id + " " + e);
                foreach (string e in _unexplained) lines.Add("example.unexplained " + e);
                foreach (string e in _airExamples) lines.Add("example.airDiffers " + e);
            }
            return lines;
        }
    }
}
