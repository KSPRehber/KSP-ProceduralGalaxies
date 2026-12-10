using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Surface.State;

namespace ProceduralGalaxies.Core.Surface.Features
{
    /// <summary>
    /// Deterministic feature selection (plan "Selection (deterministic)", SFD4; research 30 §8.2-§8.4). For one body, given
    /// its planet state and character:
    /// <list type="number">
    /// <item>every registered feature with <c>Since ≤ version</c> is judged (<see cref="FeatureDef.Needs"/>); an eligible one
    /// gets a weight (its own <see cref="FeatureDef.Weight"/> × <see cref="FavouredBoost"/> when favoured ×
    /// <see cref="ThemeBoost"/> when it belongs to the body's dominant theme) and rolls on its own stream
    /// (<see cref="FeatureStreams.Roll"/>) against chance × weight;</item>
    /// <item>regime defaults are taken first (outside the budget); then signatures: the body's signature-capable
    /// features that won their roll, rarest tier first and then in the body's exponential-race order, up to its signature
    /// count (a cap, not a promise: a body with fewer winners takes fewer), never one an earlier sibling of its regime
    /// took; then rolled anomaly-tier features (outside the budget). Only winners become signatures, so a feature's share
    /// of eligible bodies follows its chance and stays in its tier's band (<see cref="TierBand"/>);</item>
    /// <item>the other winners are walked by score (weight × tier rank × a jitter from the same roll stream, ties by SF
    /// number): a feature excluded by one already taken is skipped, one whose requirements are not yet met waits for a
    /// second walk, and once the busyness budget is full the rest are trimmed.</item>
    /// </list>
    /// The system pass (<see cref="SystemSelection"/>) adds signatures without replacement among siblings and keeps two
    /// bodies of one system from sharing a look; only that pass may force a signature that did not win its roll, and never
    /// a very rare or anomaly-tier one (<see cref="Forceable"/>). Nothing here allocates per vertex; it runs once per body
    /// when the surface is generated.
    /// </summary>
    public static class FeatureSelection
    {
        /// <summary>Optional-feature budgets by busyness (research 30 §8.2: about 3, 6 or 12).</summary>
        public const int QuietBudget = 3, ModerateBudget = 6, BusyBudget = 12;
        /// <summary>Weight multiplier for a feature of the body's dominant theme.</summary>
        public const double ThemeBoost = 2;
        /// <summary>Weight multiplier for <see cref="Eligibility.Favoured"/>.</summary>
        public const double FavouredBoost = 2;
        /// <summary>
        /// Representative chances of the tiers among eligible bodies (research 30 §4.0: common ≥ 20 %, uncommon 5-20 %, rare
        /// 0.5-5 %, very rare 0.01-0.5 %, anomaly under 0.01 %); a feature may set its own (<see cref="FeatureDef.Chance"/>).
        /// </summary>
        public const double CommonChance = 0.35, UncommonChance = 0.10, RareChance = 0.02, VeryRareChance = 0.002, AnomalyChance = 0.00005;
        /// <summary>
        /// The lower edges of the tier bands among eligible bodies (research 30 §4.0): common ≥ 20 %, uncommon 5-20 %, rare
        /// 0.5-5 %, very rare 0.01-0.5 %, anomaly under 0.01 %. Each tier's upper edge is the next tier's lower edge.
        /// </summary>
        public const double CommonFloor = 0.20, UncommonFloor = 0.05, RareFloor = 0.005, VeryRareFloor = 0.0001;
        /// <summary>
        /// Quiet bodies with no signature: 45 % on dead lids and dead ice, so about 20 % of those bodies have none (research
        /// 30 §8.3, plan appendix item 2); 25 % elsewhere.
        /// </summary>
        public const double QuietNoSignatureDead = 0.45, QuietNoSignatureOther = 0.25;
        /// <summary>Character redraws before a forced signature (research 30 §8.3: up to four times).</summary>
        public const int MaxRedraws = 4;

        /// <summary>The representative chance of a tier.</summary>
        public static double TierChance(Tier t)
        {
            switch (t)
            {
                case Tier.Common: return CommonChance;
                case Tier.Uncommon: return UncommonChance;
                case Tier.Rare: return RareChance;
                case Tier.VeryRare: return VeryRareChance;
                default: return AnomalyChance;
            }
        }

        /// <summary>
        /// The band of a tier's share among eligible bodies (research 30 §4.0), from <paramref name="low"/> to
        /// <paramref name="high"/>. The feature contract and the census check every signature feature's realised share
        /// against it.
        /// </summary>
        public static void TierBand(Tier t, out double low, out double high)
        {
            switch (t)
            {
                case Tier.Common: low = CommonFloor; high = 1; return;
                case Tier.Uncommon: low = UncommonFloor; high = CommonFloor; return;
                case Tier.Rare: low = RareFloor; high = UncommonFloor; return;
                case Tier.VeryRare: low = VeryRareFloor; high = RareFloor; return;
                default: low = 0; high = VeryRareFloor; return;
            }
        }

        /// <summary>
        /// Whether the system pass may force a signature of tier <paramref name="t"/> that did not win its roll, to break a
        /// repeated look: common, uncommon and rare only. A very rare or anomaly-tier feature is only ever held when it won.
        /// </summary>
        public static bool Forceable(Tier t) => t <= Tier.Rare;

        /// <summary>
        /// The keep priority of a tier (research 30 §8.2: features beyond the budget are dropped lowest weight × rarity first):
        /// a rarer feature that rolled is kept over a common one.
        /// </summary>
        public static double TierRank(Tier t)
        {
            switch (t)
            {
                case Tier.Common: return 1;
                case Tier.Uncommon: return 2;
                case Tier.Rare: return 4;
                case Tier.VeryRare: return 8;
                default: return 16;
            }
        }

        /// <summary>The optional-feature budget of a busyness.</summary>
        public static int BudgetOf(Busyness b)
        {
            switch (b)
            {
                case Busyness.Quiet: return QuietBudget;
                case Busyness.Moderate: return ModerateBudget;
                case Busyness.Busy: return BusyBudget;
                default: return 0;
            }
        }

        /// <summary>
        /// The most signatures a body takes (research 30 §8.2-§8.3): quiet 0-1, moderate 1-2, busy 2-3, from the body's own
        /// <see cref="FeatureStreams.SignatureCount"/> roll. A cap: signatures come only from the body's roll winners, so a
        /// body with fewer signature-capable winners takes fewer (the realised count is in the census).
        /// </summary>
        public static int SignatureCount(Busyness b, TectonicRegime regime, double roll)
        {
            bool dead = regime == TectonicRegime.DeadLid || regime == TectonicRegime.DeadIce;
            switch (b)
            {
                case Busyness.Quiet: return roll < (dead ? QuietNoSignatureDead : QuietNoSignatureOther) ? 0 : 1;
                case Busyness.Moderate: return roll < 0.5 ? 1 : 2;
                case Busyness.Busy: return roll < 0.5 ? 2 : 3;
                default: return 0;
            }
        }

        /// <summary>The body's <see cref="SignatureCount"/> roll, on its own sub-stream (<see cref="FeatureStreams.SignatureCount"/>).</summary>
        public static double SignatureCountRoll(ulong bodyBase) => new Draw(FeatureStreams.Sub(bodyBase, FeatureStreams.SignatureCount)).Uniform();

        /// <summary>Selection for every body of <paramref name="state"/> (the default registry unless given).</summary>
        public static SystemSelection Select(SystemState state, FeatureRegistry? registry = null) =>
            SystemSelection.Compute(state, registry ?? FeatureRegistry.Default);
    }

    /// <summary>What one evaluation of a body took (indices into the registry), and why the rest were left.</summary>
    internal sealed class SelectionPlan
    {
        public readonly List<int> Taken = new List<int>();
        public readonly List<RecordFlags> Flags = new List<RecordFlags>();
        /// <summary>Winners trimmed by the budget.</summary>
        public readonly List<int> Trimmed = new List<int>();
        /// <summary>Winners skipped because a feature already taken excludes them.</summary>
        public readonly List<int> Excluded = new List<int>();
        /// <summary>Winners dropped because none of their requirements was taken.</summary>
        public readonly List<int> Unmet = new List<int>();
        /// <summary>Signature SF numbers, sorted (forced included).</summary>
        public readonly List<int> SignatureNumbers = new List<int>();
        public int OptionalTaken;
        public bool ForcedTaken;

        public bool Has(int index) => Taken.Contains(index);
    }

    /// <summary>
    /// One body's selection work: the per-feature verdicts and rolls (computed once), then any number of evaluations for a
    /// character (the system pass redraws busyness and palette when a look repeats).
    /// </summary>
    internal sealed class BodyPlanner
    {
        private readonly PlanetState _s;
        private readonly FeatureRegistry _r;
        private readonly ulong _base;
        private readonly bool[] _active;
        private readonly Eligibility[] _elig;
        private readonly Tier[] _tier;
        private readonly double[] _chance;
        private readonly double[] _roll;
        private readonly double[] _jitter;
        private readonly double _signatureCountRoll;
        private readonly List<int> _signatureOrder = new List<int>();
        private readonly List<int> _heroOrder = new List<int>();
        private readonly List<int> _forcedOrder = new List<int>();

        public BodyPlanner(PlanetState s, FeatureRegistry registry, int version, ulong bodyBase, BodyCharacter natural)
        {
            _s = s;
            _r = registry;
            _base = bodyBase;
            int n = registry.Count;
            _active = new bool[n];
            _elig = new Eligibility[n];
            _tier = new Tier[n];
            _chance = new double[n];
            _roll = new double[n];
            _jitter = new double[n];
            var sigKey = new double[n];
            for (int i = 0; i < n; i++)
            {
                FeatureDef d = registry.Features[i];
                if (d.Info.Since > version) continue;
                Eligibility e = d.Needs(s);
                if (e == Eligibility.No) continue;
                if (e != Eligibility.Eligible && e != Eligibility.Favoured) throw new InvalidOperationException(d + " returned eligibility " + e);
                _active[i] = true;
                _elig[i] = e;
                _tier[i] = d.Rarity(s);
                double p = d.Chance(s);
                if (double.IsNaN(p)) throw new InvalidOperationException(d + " returned a NaN chance for " + s.Id);
                _chance[i] = p < 0 ? 0 : p > 1 ? 1 : p;
                var roll = new Draw(FeatureStreams.Roll(bodyBase, d.Number));
                _roll[i] = roll.Uniform();
                _jitter[i] = roll.Uniform();
                if (d.Info.Signature)
                {
                    // Exponential race (a weighted order without replacement): key = −ln(u) / weight, smallest first. The weight
                    // is rarity-weighted (research 30 §8.3) and uses the natural character, so the order is fixed per body. The
                    // order only ranks: a signature is taken only from the winners of their roll (Evaluate, rarer tier first,
                    // then this order), and a forced one from this order's forceable tiers.
                    double w = _chance[i] * WeightOf(i, natural);
                    if (w > 0)
                    {
                        double u = 1 - new Draw(FeatureStreams.SignatureKey(bodyBase, d.Number)).Uniform(); // (0, 1]
                        sigKey[i] = -DetMath.Log(u) / w;
                        _signatureOrder.Add(i);
                    }
                }
            }
            _signatureOrder.Sort((a, b) =>
            {
                int c = sigKey[a].CompareTo(sigKey[b]);
                return c != 0 ? c : registry.Features[a].Number.CompareTo(registry.Features[b].Number);
            });
            foreach (int i in _signatureOrder)
                if (FeatureSelection.Forceable(_tier[i])) _forcedOrder.Add(i);
            // Heroes among the winners: rarer tier first (a rare winner is the body's striking feature, as the keep score
            // ranks it, research 30 §8.2-§8.3), then the race; the rolls already weighted by rarity, so the race only breaks
            // ties inside a tier.
            var rank = new int[n];
            for (int k = 0; k < _signatureOrder.Count; k++) rank[_signatureOrder[k]] = k;
            _heroOrder.AddRange(_signatureOrder);
            _heroOrder.Sort((a, b) =>
            {
                int c = _tier[b].CompareTo(_tier[a]);
                return c != 0 ? c : rank[a].CompareTo(rank[b]);
            });
            _signatureCountRoll = FeatureSelection.SignatureCountRoll(bodyBase);
        }

        /// <summary>Features the body meets the needs of (any version-active feature with eligibility other than No).</summary>
        public int EligibleCount
        {
            get
            {
                int n = 0;
                foreach (bool a in _active)
                    if (a) n++;
                return n;
            }
        }

        public bool IsEligible(int index) => _active[index];

        /// <summary>Signature-capable features in the body's race order, best first (registry indices).</summary>
        public IReadOnlyList<int> SignatureOrder => _signatureOrder;

        /// <summary>
        /// The order in which winners become signatures: <see cref="SignatureOrder"/> sorted by tier, rarest first, and by
        /// race rank inside a tier.
        /// </summary>
        public IReadOnlyList<int> HeroOrder => _heroOrder;

        /// <summary>
        /// The candidates the system pass may force to break a repeated look: <see cref="SignatureOrder"/> without the very
        /// rare and anomaly tiers (<see cref="FeatureSelection.Forceable"/>).
        /// </summary>
        public IReadOnlyList<int> ForcedOrder => _forcedOrder;

        /// <summary>The tier of feature <paramref name="i"/> on this body (version-active and eligible features only).</summary>
        public Tier TierOf(int i) => _tier[i];

        /// <summary>
        /// Whether optional feature <paramref name="i"/> won its roll for character <paramref name="c"/>: its roll under
        /// chance × weight. Only winners are held, except a forced signature and the regime defaults (no roll; false here).
        /// </summary>
        public bool Won(int i, BodyCharacter c) =>
            _active[i] && _r.Features[i].Info.Role != Role.Default && _roll[i] < _chance[i] * WeightOf(i, c);

        /// <summary>The weight of feature <paramref name="i"/> for character <paramref name="c"/>: own weight × favoured × theme.</summary>
        public double WeightOf(int i, BodyCharacter c)
        {
            FeatureDef d = _r.Features[i];
            double w = d.Weight(_s, c);
            if (double.IsNaN(w) || w < 0 || double.IsInfinity(w)) throw new InvalidOperationException(d + " returned weight " + w + " for " + _s.Id);
            if (_elig[i] == Eligibility.Favoured) w *= FeatureSelection.FavouredBoost;
            if ((d.Info.Themes & c.Theme) != 0) w *= FeatureSelection.ThemeBoost;
            return w;
        }

        /// <summary>
        /// Takes the features for character <paramref name="c"/>. <paramref name="usedSignatures"/> are the signatures earlier
        /// siblings of the same regime took (never taken again); <paramref name="forced"/>, when not −1, is a registry index
        /// taken as an extra signature to break a repeated look (ignored unless its tier is
        /// <see cref="FeatureSelection.Forceable"/>).
        /// </summary>
        public SelectionPlan Evaluate(BodyCharacter c, ICollection<int> usedSignatures, int forced)
        {
            var plan = new SelectionPlan();
            int n = _r.Count;

            // 1. Regime defaults, in registry order, outside the budget; a default whose requirement is a later default waits
            //    for the next pass.
            var defaults = new List<int>();
            for (int i = 0; i < n; i++)
                if (_active[i] && _r.Features[i].Info.Role == Role.Default && _chance[i] > 0) defaults.Add(i);
            for (bool progress = true; progress && defaults.Count > 0;)
            {
                progress = false;
                for (int k = 0; k < defaults.Count; k++)
                {
                    int i = defaults[k];
                    if (ExcludedByTaken(plan, i))
                    {
                        plan.Excluded.Add(i);
                        defaults.RemoveAt(k--);
                    }
                    else if (RequirementsMet(plan, i))
                    {
                        plan.Taken.Add(i);
                        plan.Flags.Add(RecordFlags.Default);
                        defaults.RemoveAt(k--);
                        progress = true;
                    }
                }
            }
            plan.Unmet.AddRange(defaults);

            // The rolls: each optional feature wins when its roll is under chance × weight for this character.
            var weight = new double[n];
            var won = new bool[n];
            for (int i = 0; i < n; i++)
            {
                if (!_active[i] || _r.Features[i].Info.Role == Role.Default) continue;
                weight[i] = WeightOf(i, c);
                won[i] = _roll[i] < _chance[i] * weight[i];
            }

            // 2. Signatures: the first winners of the hero order (rarest tier first) that no earlier sibling of its regime
            //    took, up to the cap. A feature that did not win is never a signature here, so its share follows its chance
            //    (research 30 §4.0).
            int want = FeatureSelection.SignatureCount(c.Busyness, _s.Regime, _signatureCountRoll);
            int got = 0;
            foreach (int i in _heroOrder)
            {
                if (got >= want) break;
                if (!won[i] || usedSignatures.Contains(_r.Features[i].Number) || plan.Has(i)) continue;
                // A winner that cannot be a signature yet (excluded, or its requirement not taken) is judged again in step 3.
                if (TryTake(plan, i, SignatureFlags(i), false)) got++;
            }
            if (forced >= 0 && _active[forced] && FeatureSelection.Forceable(_tier[forced]) && !plan.Has(forced) &&
                !usedSignatures.Contains(_r.Features[forced].Number))
                plan.ForcedTaken = TryTake(plan, forced, RecordFlags.Signature | RecordFlags.Forced, false);

            // 3. Rolled winners: anomalies outside the budget, the rest by score.
            var winners = new List<int>();
            var score = new double[n];
            for (int i = 0; i < n; i++)
            {
                if (!won[i] || plan.Has(i)) continue;
                if (_tier[i] == Tier.Anomaly)
                {
                    TryTake(plan, i, RecordFlags.Anomaly, true);
                    continue;
                }
                score[i] = weight[i] * FeatureSelection.TierRank(_tier[i]) * (0.5 + _jitter[i]);
                winners.Add(i);
            }
            winners.Sort((a, b) =>
            {
                int k = score[b].CompareTo(score[a]);
                return k != 0 ? k : _r.Features[a].Number.CompareTo(_r.Features[b].Number);
            });

            int budget = FeatureSelection.BudgetOf(c.Busyness);
            var waiting = new List<int>();
            foreach (int i in winners)
            {
                if (plan.OptionalTaken >= budget)
                {
                    // Full: nothing more is taken, so a winner without its requirement can no longer get it.
                    if (ExcludedByTaken(plan, i)) plan.Excluded.Add(i);
                    else if (!RequirementsMet(plan, i)) plan.Unmet.Add(i);
                    else plan.Trimmed.Add(i);
                    continue;
                }
                if (ExcludedByTaken(plan, i))
                {
                    plan.Excluded.Add(i);
                    continue;
                }
                if (!RequirementsMet(plan, i))
                {
                    waiting.Add(i);
                    continue;
                }
                plan.Taken.Add(i);
                plan.Flags.Add(RecordFlags.None);
                plan.OptionalTaken++;
            }
            // Second walk: winners whose requirement was taken later in the first.
            for (bool progress = true; progress && waiting.Count > 0;)
            {
                progress = false;
                for (int k = 0; k < waiting.Count; k++)
                {
                    int i = waiting[k];
                    if (plan.OptionalTaken >= budget || ExcludedByTaken(plan, i) || !RequirementsMet(plan, i)) continue;
                    plan.Taken.Add(i);
                    plan.Flags.Add(RecordFlags.None);
                    plan.OptionalTaken++;
                    waiting.RemoveAt(k);
                    progress = true;
                    break;
                }
            }
            foreach (int i in waiting)
            {
                if (ExcludedByTaken(plan, i)) plan.Excluded.Add(i);
                else if (!RequirementsMet(plan, i)) plan.Unmet.Add(i);
                else plan.Trimmed.Add(i);
            }

            for (int k = 0; k < plan.Taken.Count; k++)
                if ((plan.Flags[k] & RecordFlags.Signature) != 0) plan.SignatureNumbers.Add(_r.Features[plan.Taken[k]].Number);
            plan.SignatureNumbers.Sort();
            return plan;
        }

        /// <summary>A signature's flags: an anomaly-tier feature stays flagged as an anomaly when it is a hero.</summary>
        private RecordFlags SignatureFlags(int i) => _tier[i] == Tier.Anomaly ? RecordFlags.Signature | RecordFlags.Anomaly : RecordFlags.Signature;

        /// <summary>Takes feature <paramref name="i"/> unless excluded or unmet; <paramref name="record"/> notes why it was left.</summary>
        private bool TryTake(SelectionPlan plan, int i, RecordFlags flags, bool record)
        {
            if (ExcludedByTaken(plan, i))
            {
                if (record) plan.Excluded.Add(i);
                return false;
            }
            if (!RequirementsMet(plan, i))
            {
                if (record) plan.Unmet.Add(i);
                return false;
            }
            plan.Taken.Add(i);
            plan.Flags.Add(flags);
            return true;
        }

        private bool ExcludedByTaken(SelectionPlan plan, int i)
        {
            foreach (int t in plan.Taken)
                if (_r.Excluded(i, t)) return true;
            return false;
        }

        private bool RequirementsMet(SelectionPlan plan, int i)
        {
            IReadOnlyList<int> req = _r.RequiresOf(i);
            if (req.Count == 0) return true;
            foreach (int t in plan.Taken)
            {
                int number = _r.Features[t].Number;
                foreach (int x in req)
                    if (x == number) return true;
            }
            return false;
        }

        /// <summary>Draws every taken feature's parameters on its own stream, into the body's feature set.</summary>
        public FeatureSet Draw(BodyCharacter c, SelectionPlan plan)
        {
            var records = new List<FeatureRecord>(plan.Taken.Count);
            for (int k = 0; k < plan.Taken.Count; k++)
            {
                FeatureDef d = _r.Features[plan.Taken[k]];
                ulong hash = FeatureStreams.Params(_base, d.Number);
                var stream = new FeatureStream(hash);
                var writer = new FeatureWriter(d.Number, plan.Flags[k], AddressHash.Combine(hash, FeatureStreams.SeedTag));
                try
                {
                    d.Draw(_s, c, ref stream, writer);
                }
                catch (Exception e) when (!(e is OutOfMemoryException))
                {
                    throw new InvalidOperationException(d + " failed to draw on " + _s.Id + ": " + e.Message, e);
                }
                records.Add(writer.Build());
            }
            return new FeatureSet(c, records);
        }
    }
}
