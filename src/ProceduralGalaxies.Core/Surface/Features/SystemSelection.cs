using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Surface.State;

namespace ProceduralGalaxies.Core.Surface.Features
{
    /// <summary>How a body's selection was settled by the system pass.</summary>
    public enum SettleKind : byte
    {
        /// <summary>The natural character; no earlier body of the system shared its look.</summary>
        Natural = 0,
        /// <summary>Busyness and palette redrawn (1 to <see cref="FeatureSelection.MaxRedraws"/> times).</summary>
        Redrawn = 1,
        /// <summary>A forced signature after the redraws (common, uncommon or rare tier only).</summary>
        ForcedSignature = 2,
        /// <summary>Every allowed palette and busyness tried in order after the forced signatures (last with a forced signature each).</summary>
        Exhaustive = 3,
        /// <summary>Nothing helped: the look repeats an earlier body's (counted; tests require none on the sample).</summary>
        Repeated = 4,
    }

    /// <summary>One body's selection: its character, its feature set and how the system pass settled it.</summary>
    public sealed class BodySelection
    {
        internal BodySelection(PlanetState state, BodyCharacter character, FeatureSet features, string lookKey, SettleKind settle, int attempts,
            int eligible, IReadOnlyList<int> trimmed, IReadOnlyList<int> excluded)
        {
            State = state;
            Character = character;
            Features = features;
            LookKey = lookKey;
            Settle = settle;
            Attempts = attempts;
            Eligible = eligible;
            Trimmed = trimmed;
            Excluded = excluded;
        }

        public PlanetState State { get; }
        public Vbid Id => State.Id;
        public BodyCharacter Character { get; }
        /// <summary>What goes into the body's <c>SurfaceSpec</c> (<see cref="FeatureSet.None"/> without a solid surface or before version 5).</summary>
        public FeatureSet Features { get; }
        /// <summary>The selection look (<see cref="SelectionLook"/>), empty when the body has no selection.</summary>
        public string LookKey { get; }
        public SettleKind Settle { get; }
        /// <summary>Evaluations beyond the first (redraws, forced signatures, exhaustive tries).</summary>
        public int Attempts { get; }
        /// <summary>Version-active features whose needs the body meets.</summary>
        public int Eligible { get; }
        /// <summary>SF numbers that rolled but were trimmed by the budget.</summary>
        public IReadOnlyList<int> Trimmed { get; }
        /// <summary>SF numbers that rolled but were excluded by a feature already taken.</summary>
        public IReadOnlyList<int> Excluded { get; }

        public override string ToString() => Id + " " + LookKey + " " + Settle + ": " + Features;
    }

    /// <summary>
    /// The look the system pass keeps unique inside a system (research 30 §8.3 "No repeated look inside a system"): body
    /// kind, regime, palette family, province-count class (from busyness) and the sorted signature set. Every component is
    /// a dimension of the L3-v5 key (research 30 §8.5: L3-v4's kind, plus regime, signature set, province-count class and
    /// palette family), so two bodies that differ here differ under L3-v5 too. W8 freezes L3-v5 with these components (and
    /// W12 keeps the province-count class a function of busyness); dropping one would void the guarantee.
    /// </summary>
    public static class SelectionLook
    {
        public static string Key(PlanetState s, BodyCharacter c, IReadOnlyList<int> sortedSignatures)
        {
            var sb = new StringBuilder(32);
            sb.Append((int)s.Kind).Append('/').Append((int)s.Regime).Append("/p").Append((int)c.Palette).Append("/b").Append((int)c.Busyness).Append("/s");
            for (int i = 0; i < sortedSignatures.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(sortedSignatures[i].ToString(CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }
    }

    /// <summary>
    /// The system pass of feature selection (research 30 §8.3; plan "Selection" steps 1 and 6): every body of the system in
    /// id order (planet 0, its moons, planet 1, ...), from <see cref="SystemState"/>, which holds generated data only (never
    /// the mapper's lists or pool limits), so a body's features never depend on the pool.
    /// <list type="bullet">
    /// <item>Signatures are taken without replacement among siblings of the same regime (same parent, or the star): two
    /// moons of one giant never share their hero feature.</item>
    /// <item>No two solid bodies of one system share a selection look (<see cref="SelectionLook"/>): a later body whose
    /// look repeats redraws its busyness and palette family on sub-streams up to <see cref="FeatureSelection.MaxRedraws"/>
    /// times, then takes a forced signature (beyond its cap and whether or not it won its roll, but never a very rare or
    /// anomaly-tier feature, <see cref="FeatureSelection.Forceable"/>), then tries every allowed palette and busyness in a
    /// fixed order, and last each forced signature with every allowed palette and busyness.</item>
    /// </list>
    /// The pass couples siblings, so it is frozen with the surface version that introduces it. Cost: O(bodies × features)
    /// plus a few re-evaluations for the bodies that repeat a look.
    /// </summary>
    public sealed class SystemSelection
    {
        private readonly List<BodySelection> _bodies;

        private SystemSelection(SystemState state, FeatureRegistry registry, List<BodySelection> bodies, int repeats)
        {
            State = state;
            Registry = registry;
            _bodies = bodies;
            Repeats = repeats;
        }

        public SystemState State { get; }
        public FeatureRegistry Registry { get; }
        public int Version => State.SurfaceVersion;
        /// <summary>One entry per body of the state (giants included, with no selection), in the state's order.</summary>
        public IReadOnlyList<BodySelection> Bodies => _bodies;
        /// <summary>Bodies whose look still repeats an earlier body's (<see cref="SettleKind.Repeated"/>).</summary>
        public int Repeats { get; }

        /// <summary>The selection of body <paramref name="id"/>, or null.</summary>
        public BodySelection? For(Vbid id)
        {
            foreach (BodySelection b in _bodies)
                if (b.Id.Equals(id)) return b;
            return null;
        }

        /// <summary>Selection for every body of <paramref name="state"/> at its surface version, with <paramref name="registry"/>.</summary>
        public static SystemSelection Compute(SystemState state, FeatureRegistry registry) =>
            Compute(state, registry, FeatureSelection.MaxRedraws);

        /// <summary>As <see cref="Compute(SystemState, FeatureRegistry)"/> with fewer redraws (tests reach the later steps).</summary>
        internal static SystemSelection Compute(SystemState state, FeatureRegistry registry, int maxRedraws)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            if (registry == null) throw new ArgumentNullException(nameof(registry));
            int version = state.SurfaceVersion;
            var bodies = new List<BodySelection>(state.Bodies.Count);
            var none = Array.Empty<int>();
            if (version < FeatureSet.FirstVersion)
            {
                foreach (PlanetState s in state.Bodies)
                    bodies.Add(new BodySelection(s, BodyCharacter.None, FeatureSet.None, "", SettleKind.Natural, 0, 0, none, none));
                return new SystemSelection(state, registry, bodies, 0);
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);     // membership only, never iterated
            var groups = new Dictionary<string, HashSet<int>>(StringComparer.Ordinal);
            int repeats = 0;
            foreach (PlanetState s in state.Bodies)
            {
                if (!s.HasSolidSurface)
                {
                    bodies.Add(new BodySelection(s, BodyCharacter.None, FeatureSet.None, "", SettleKind.Natural, 0, 0, none, none));
                    continue;
                }
                ulong bodyBase = FeatureStreams.BodyBase(s.Id);
                BodyCharacter natural = BodyCharacter.Draw(s, bodyBase);
                var planner = new BodyPlanner(s, registry, version, bodyBase, natural);
                string group = (s.ParentId?.ToString() ?? "*") + "/" + ((int)s.Regime).ToString(CultureInfo.InvariantCulture);
                if (!groups.TryGetValue(group, out HashSet<int>? used))
                {
                    used = new HashSet<int>();
                    groups.Add(group, used);
                }

                BodyCharacter c = natural;
                SelectionPlan plan = planner.Evaluate(c, used, -1);
                string key = SelectionLook.Key(s, c, plan.SignatureNumbers);
                SettleKind settle = SettleKind.Natural;
                int attempts = 0;
                if (seen.Contains(key))
                {
                    if (!Settle(s, planner, natural, used, seen, bodyBase, maxRedraws, ref c, ref plan, ref key, ref settle, ref attempts))
                    {
                        // Nothing gave a new look: keep the natural selection and count the repeat.
                        c = natural;
                        plan = planner.Evaluate(c, used, -1);
                        key = SelectionLook.Key(s, c, plan.SignatureNumbers);
                        settle = SettleKind.Repeated;
                        repeats++;
                    }
                }
                seen.Add(key);
                foreach (int sf in plan.SignatureNumbers) used.Add(sf);
                FeatureSet set = planner.Draw(c, plan);
                bodies.Add(new BodySelection(s, c, set, key, settle, attempts, planner.EligibleCount, Numbers(registry, plan.Trimmed),
                    Numbers(registry, plan.Excluded)));
            }
            return new SystemSelection(state, registry, bodies, repeats);
        }

        /// <summary>
        /// Redraws, then forced signatures, then every allowed palette and busyness, then each forced signature with every
        /// allowed palette and busyness: the first new look wins.
        /// </summary>
        private static bool Settle(PlanetState s, BodyPlanner planner, BodyCharacter natural, HashSet<int> used, HashSet<string> seen, ulong bodyBase,
            int maxRedraws, ref BodyCharacter c, ref SelectionPlan plan, ref string key, ref SettleKind settle, ref int attempts)
        {
            for (int attempt = 1; attempt <= maxRedraws; attempt++)
            {
                attempts++;
                BodyCharacter rc = BodyCharacter.Redraw(s, natural, bodyBase, attempt);
                SelectionPlan p = planner.Evaluate(rc, used, -1);
                string k = SelectionLook.Key(s, rc, p.SignatureNumbers);
                if (seen.Contains(k)) continue;
                c = rc;
                plan = p;
                key = k;
                settle = SettleKind.Redrawn;
                return true;
            }
            foreach (int candidate in planner.ForcedOrder)
            {
                SelectionPlan p = planner.Evaluate(natural, used, candidate);
                if (!p.ForcedTaken) continue;
                attempts++;
                string k = SelectionLook.Key(s, natural, p.SignatureNumbers);
                if (seen.Contains(k)) continue;
                c = natural;
                plan = p;
                key = k;
                settle = SettleKind.ForcedSignature;
                return true;
            }
            foreach (PaletteFamily palette in Palettes.Allowed(s))
                for (Busyness b = Busyness.Quiet; b <= Busyness.Busy; b++)
                {
                    BodyCharacter ec = natural.With(b, palette);
                    attempts++;
                    SelectionPlan p = planner.Evaluate(ec, used, -1);
                    string k = SelectionLook.Key(s, ec, p.SignatureNumbers);
                    if (seen.Contains(k)) continue;
                    c = ec;
                    plan = p;
                    key = k;
                    settle = SettleKind.Exhaustive;
                    return true;
                }
            // Last, the two together: each forced signature with every allowed palette and busyness. Reached only by bodies
            // with few signature candidates and palettes among many same-regime siblings (a dozen never-heated dead-ice moons
            // of one system share two families, SF-104 and SF-58 leaving them only impact and ray heroes).
            foreach (int candidate in planner.ForcedOrder)
                foreach (PaletteFamily palette in Palettes.Allowed(s))
                    for (Busyness b = Busyness.Quiet; b <= Busyness.Busy; b++)
                    {
                        BodyCharacter ec = natural.With(b, palette);
                        SelectionPlan p = planner.Evaluate(ec, used, candidate);
                        if (!p.ForcedTaken) continue;
                        attempts++;
                        string k = SelectionLook.Key(s, ec, p.SignatureNumbers);
                        if (seen.Contains(k)) continue;
                        c = ec;
                        plan = p;
                        key = k;
                        settle = SettleKind.Exhaustive;
                        return true;
                    }
            return false;
        }

        private static int[] Numbers(FeatureRegistry r, List<int> indices)
        {
            var a = new int[indices.Count];
            for (int i = 0; i < a.Length; i++) a[i] = r.Features[indices[i]].Number;
            Array.Sort(a);
            return a;
        }
    }
}
