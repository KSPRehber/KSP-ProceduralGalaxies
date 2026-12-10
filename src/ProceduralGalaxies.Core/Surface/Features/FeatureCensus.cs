using System;
using System.Collections.Generic;
using System.Globalization;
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
    /// how the system pass settled each body, and a digest of every selection, over the variety audit's sample
    /// (<see cref="VarietySampler"/>) with a given registry. It also re-checks the two system-pass promises independently
    /// of the pass: no signature twice among same-regime siblings, no look twice in a system. Systems are added in sample
    /// order, so the output and the digest are the same on every run, thread count and runtime. Measurement only.
    /// </summary>
    public sealed class FeatureCensus
    {
        private readonly SortedDictionary<string, long> _counts = new SortedDictionary<string, long>(StringComparer.Ordinal);
        private readonly SortedDictionary<int, long[]> _perFeature = new SortedDictionary<int, long[]>(); // eligible, selected, signature, forced
        private readonly List<int> _bytes = new List<int>();
        private ulong _digest = 0x4645_4154_4345_4E53UL; // "FEATCENS"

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

        /// <summary>
        /// The census over <paramref name="systemsPerSeed"/> systems of each seed at <paramref name="surfaceVersion"/>: systems are
        /// generated and selected in parallel chunks and counted in sample order. <paramref name="onSelection"/> sees each
        /// system's selection (sample index) on a worker.
        /// </summary>
        public static FeatureCensus Run(VarietySampler sampler, int systemsPerSeed, int surfaceVersion, FeatureRegistry registry, int threads,
            Action<int, SystemSelection>? onSelection = null)
        {
            if (sampler == null) throw new ArgumentNullException(nameof(sampler));
            if (registry == null) throw new ArgumentNullException(nameof(registry));
            var generator = new SystemGenerator(sampler.Parameters);
            int seeds = VarietySampler.Seeds.Count, total = seeds * systemsPerSeed;
            var regions = new RegionMap[seeds];
            for (int k = 0; k < seeds; k++) regions[k] = new RegionMap(VarietySampler.Seeds[k], sampler.Parameters);
            var census = new FeatureCensus();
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
                if (c.Mare != MareClass.None) Count("mare." + RegimeKey(s.Regime) + "." + c.Mare);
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
                    if (d.Info.Since <= sel.Version && d.Needs(s) != Eligibility.No) Feature(d.Number)[0]++;
                }
                Count("signatures." + sigs);
                if (s.Regime == TectonicRegime.DeadLid || s.Regime == TectonicRegime.DeadIce)
                {
                    Count("signatures.dead." + sigs);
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

        private long[] Feature(int number)
        {
            if (!_perFeature.TryGetValue(number, out long[]? a))
            {
                a = new long[4];
                _perFeature.Add(number, a);
            }
            return a;
        }

        private void Count(string key, long n = 1)
        {
            _counts.TryGetValue(key, out long v);
            _counts[key] = v + n;
        }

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
            if (dead > 0) lines.Add(string.Format(ci, "derived.dead.noSignatureShare {0:0.0000}", this["signatures.dead.0"] / (double)dead));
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
            return lines;
        }
    }
}
