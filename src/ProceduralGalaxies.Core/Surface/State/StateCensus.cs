using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Surface.Variety;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.Surface.State
{
    /// <summary>
    /// The wave-0 state census (research 30 §3.3, §5.8, §8.4; plan W4): shares of regimes, Table A rows, liquids, locks,
    /// archetypes, themes and life tiers over a sample of systems, against the research's targets. Two populations: every
    /// generated solid body of the sampled systems ("all"), and the solid bodies the mapper keeps with
    /// <c>PoolLimits.Default</c> ("mapped", as a player meets them; the variety audit's population). Systems are added in
    /// sample order, so the output and the digest are the same on every run and runtime. Measurement only.
    /// </summary>
    public sealed class StateCensus
    {
        /// <summary>
        /// Target share ranges among solid bodies (research 30 §3.3, SQ5), as (key, low, high). The ice-shell row is a share of
        /// icy bodies; the episodic row counts episodic, squishy and sluggish lids (all "other active lids").
        /// </summary>
        public static readonly (string Key, double Low, double High)[] RegimeTargets =
        {
            ("DL", 0.40, 0.60), ("SL", 0.10, 0.20), ("ML", 0.02, 0.06), ("EP+SQ+SG", 0.05, 0.12), ("HP", 0.01, 0.05), ("IA/icy", 0.05, 0.10),
        };

        /// <summary>
        /// Consistency checks (research 30 §5): bodies counted under each key break a rule, so every count must be 0.
        /// <list type="bullet">
        /// <item><c>check.carbonWater</c>: F26 and SF-152, a carbon-rich system with drawn or past water, liquid water,
        /// oxygen, an Ocean kind, a water cycle, cold-trap water ice or a wet Table A row (A7, A8, A10, A11).</item>
        /// <item><c>check.steamOrVenusWithWater</c>: F2 and §5.2 rule 3, liquid water (brines included) on a body that
        /// meets A11 (steam) or A12 (Venus-like), whose surface liquid is "none".</item>
        /// <item><c>check.tidalVenusWithoutTide</c>: a tidal Venus with a tide under
        /// <see cref="Volatiles.TidalVenusMinTideWm2"/>.</item>
        /// <item><c>check.temperateOceanLost</c>: §5.1, §5.7, F21, an Ocean kind at 273-330 K, below its boiling point, below
        /// the runaway limit and not a tidal Venus, that is not A8 with liquid water.</item>
        /// <item><c>check.storedOceanNotLiquid</c>: §5.2 rule 3, an Ocean kind at or above the brine limit (198 K; the
        /// generator stores them at 260-350 K) whose dominant liquid is not water: the stored KSP sea stays, ice-lidded or in
        /// A10.</item>
        /// <item><c>check.waterOnCollapseTitanOrVenus</c>: F15, water rain, rivers or lakes on a Titan-like (A5), collapse (A4,
        /// A6, or any collapsed main gas) or Venus-like (A12) world: liquid water, a liquid H2O phase or an H2O cycle.</item>
        /// <item><c>check.collapseSeaNotMainGas</c>: §5.2 rule 1 and F27, a collapsed main gas above its triple point (a liquid
        /// phase) whose dominant liquid is not that gas's sea.</item>
        /// </list>
        /// Two share checks guard the regime tree's branches (§3.3): <c>consistency.share.dryBranchMobileLid</c>, plates on
        /// rock without water at work stay at the dry draw's 1 % (at most <see cref="DryBranchMobileMax"/>), and
        /// <c>consistency.share.hotBranchMobileLid</c>, no plates above 500 K. The per-body rules are <see cref="StateRules"/>.
        /// </summary>
        public static readonly string[] ConsistencyChecks =
        {
            "check.carbonWater", "check.steamOrVenusWithWater", "check.tidalVenusWithoutTide", "check.temperateOceanLost",
            "check.storedOceanNotLiquid", "check.waterOnCollapseTitanOrVenus", "check.collapseSeaNotMainGas",
        };

        /// <summary>
        /// Target rows the research's own rules leave outside their band, reported as owner decisions (SQ1) rather than
        /// tuned in: the dead-lid share with the size-free threshold (<see cref="Regimes.DeadLidFlowWm2"/>).
        /// </summary>
        public static readonly string[] OwnerDecisionRows = { "DL" };

        /// <summary>The dry draw's plates (research 30 §3.3: Mobile about 1 %, 0-2 %): its share of the dry branch stays at or under this.</summary>
        public const double DryBranchMobileMax = 0.02;

        /// <summary>Heat flows the gravity-scaled option's extra dead lids are counted against, W/m²: the top of the research's band, 0.06, and Earth's.</summary>
        private static readonly (string Key, double Flow)[] DeadLidFlowMarks =
        {
            ("gravityScaled.extra.q>=0.03", 0.03), ("gravityScaled.extra.q>=0.06", 0.06), ("gravityScaled.extra.q>=Earth", PlanetState.EarthHeatFlowWm2),
        };

        /// <summary>Life targets per system (research 30 §5.7, SQ2): L1 1 in 500 ... L5 1 in 25,000.</summary>
        public static readonly double[] LifeTargetsPerSystem = { 0, 1.0 / 500, 1.0 / 3000, 1.0 / 1000, 1.0 / 7000, 1.0 / 25000 };

        private readonly Population _all = new Population();
        private readonly Population _mapped = new Population();
        private readonly SortedDictionary<string, long> _systemCounts = new SortedDictionary<string, long>(StringComparer.Ordinal);
        private readonly double[] _expectedLife = new double[6];
        private readonly double[] _expectedLifeMapped = new double[6];
        private long _systems;
        private ulong _digest = 0x43454E5355530000UL;

        public long Systems => _systems;
        public ulong Digest => _digest;

        /// <summary>The "all" (generated) and "mapped" populations.</summary>
        public Population All => _all;
        public Population Mapped => _mapped;

        /// <summary>Share of systems counted under <paramref name="key"/> (for example "theme.CarbonRich").</summary>
        public double SystemShare(string key) => _systems == 0 ? 0 : (_systemCounts.TryGetValue(key, out long n) ? n : 0) / (double)_systems;

        /// <summary>Expected bodies per system of each life tier, from each body's gate and the tier chances.</summary>
        public double ExpectedLifePerSystem(LifeTier tier, bool mapped = false) =>
            _systems == 0 ? 0 : (mapped ? _expectedLifeMapped : _expectedLife)[(int)tier] / _systems;

        /// <summary>
        /// The census over <paramref name="systemsPerSeed"/> systems of each of the sampler's seeds (the variety audit's draw):
        /// systems are generated and their states computed in parallel, in chunks, and counted in sample order, so the result
        /// is the same for any thread count. <paramref name="onSystem"/> sees each system (sample index, system) on a worker.
        /// </summary>
        public static StateCensus Run(VarietySampler sampler, int systemsPerSeed, int surfaceVersion, int threads,
            Action<int, StarSystemData>? onSystem = null)
        {
            if (sampler == null) throw new ArgumentNullException(nameof(sampler));
            var generator = new SystemGenerator(sampler.Parameters);
            var mapper = new KspMapper(ScaleProfile.Stock, PoolLimits.Default, appearance: false);
            int seeds = VarietySampler.Seeds.Count, total = seeds * systemsPerSeed;
            var regions = new RegionMap[seeds];
            for (int k = 0; k < seeds; k++) regions[k] = new RegionMap(VarietySampler.Seeds[k], sampler.Parameters);
            var census = new StateCensus();
            const int Chunk = 4096;
            var states = new SystemState[Chunk];
            var mapped = new HashSet<Vbid>[Chunk];
            var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, threads) };
            for (int start = 0; start < total; start += Chunk)
            {
                int count = Math.Min(Chunk, total - start), first = start;
                Parallel.For(0, count, options, k =>
                {
                    int i = first + k;
                    int seed = i / systemsPerSeed;
                    SampledStar star = sampler.DrawStar(seed, i % systemsPerSeed);
                    // Through the resolver (deep-sky plan DS9), as VarietySampler.Build does.
                    var id = new Vbid(star.Seed, star.Sector, star.Index);
                    if (!GalaxyObjects.TrySystem(sampler.Sectors(seed), generator, regions[seed], id, out StarSystemData? found) || found == null)
                        throw new InvalidOperationException("Drawn star " + id + " has no generated system.");
                    StarSystemData sys = found;
                    onSystem?.Invoke(i, sys);
                    states[k] = SystemState.Compute(sys, surfaceVersion);
                    var ids = new HashSet<Vbid>();
                    foreach (KspBodySpec b in mapper.Map(sys).Bodies) ids.Add(b.Id);
                    mapped[k] = ids;
                });
                for (int k = 0; k < count; k++)
                {
                    HashSet<Vbid> ids = mapped[k];
                    census.Add(states[k], ids.Contains);
                }
            }
            return census;
        }

        /// <summary>Adds one system; <paramref name="isMapped"/> says which bodies the mapper kept.</summary>
        public void Add(SystemState state, Func<Vbid, bool> isMapped)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            _systems++;
            Count(_systemCounts, "theme.CarbonRich", (state.Theme & SystemTheme.CarbonRich) != 0);
            Count(_systemCounts, "theme.IronRich", (state.Theme & SystemTheme.IronRich) != 0);
            Count(_systemCounts, "theme.Young", (state.Theme & SystemTheme.Young) != 0);
            Count(_systemCounts, "theme.OldHalo", (state.Theme & SystemTheme.OldHalo) != 0);
            double feh = state.System.MetallicityFeH;
            Count(_systemCounts, "feh." + (feh < -0.5 ? "a<-0.5" : feh < 0 ? "b-0.5-0" : feh < 0.25 ? "c0-0.25" : feh < 0.4 ? "d0.25-0.4" : feh < 0.5 ? "e0.4-0.5" : "f>=0.5"));
            bool any = false;
            var tiers = new bool[6];
            foreach (PlanetState s in state.Bodies)
            {
                _digest = AddressHash.Combine(_digest, s.Digest());
                if (!s.HasSolidSurface) continue;
                any = true;
                bool mapped = isMapped(s.Id);
                _all.Add(s);
                if (mapped) _mapped.Add(s);
                double[] p = LifeChances(s);
                for (int t = 1; t < 6; t++)
                {
                    _expectedLife[t] += p[t];
                    if (mapped) _expectedLifeMapped[t] += p[t];
                }
                tiers[(int)s.Life] = true;
            }
            Count(_systemCounts, "systems.withSolid", any);
            for (int t = 1; t < 6; t++) Count(_systemCounts, "life.systemsWith.L" + t, tiers[t]);
        }

        /// <summary>The chance of each tier for this body given its gate (what the life roll decides).</summary>
        public static double[] LifeChances(PlanetState s) => Life.TierChances(s);

        private static void Count(IDictionary<string, long> d, string key, bool yes = true)
        {
            if (!yes) return;
            d.TryGetValue(key, out long n);
            d[key] = n + 1;
        }

        /// <summary>The census as "key value" lines, in a fixed order.</summary>
        public List<string> Lines()
        {
            var lines = new List<string>();
            CultureInfo ci = CultureInfo.InvariantCulture;
            lines.Add("census.systems " + _systems.ToString(ci));
            lines.Add("census.digest " + _digest.ToString("X16", ci));
            foreach (var kv in _systemCounts)
                lines.Add("system." + kv.Key + " " + kv.Value.ToString(ci) + " " + Share(kv.Value, _systems));
            for (int t = 1; t < 6; t++)
            {
                double target = LifeTargetsPerSystem[t];
                lines.Add(string.Format(ci, "life.expectedPerSystem.L{0} {1:0.000000} (1 in {2:0}) target 1 in {3:0}; mapped {4:0.000000}", t,
                    ExpectedLifePerSystem((LifeTier)t), Inverse(ExpectedLifePerSystem((LifeTier)t)), 1 / target,
                    ExpectedLifePerSystem((LifeTier)t, true)));
            }
            _all.Write("all", lines);
            _mapped.Write("mapped", lines);
            return lines;
        }

        /// <summary>The first violating bodies of every broken rule, both populations (for the report; not part of <see cref="Lines"/>).</summary>
        public List<string> ExampleLines()
        {
            var lines = new List<string>();
            foreach (var (name, pop) in new[] { ("all", _all), ("mapped", _mapped) })
                foreach (StateRules.Rule rule in StateRules.All)
                    foreach (string e in pop.RuleExamples(rule.Id))
                        lines.Add(name + ".rule." + rule.Id + ".example " + e);
            return lines;
        }

        private static string Inverse(double x) => x <= 0 ? "inf" : (1 / x).ToString("0", CultureInfo.InvariantCulture);

        internal static string Share(long n, long of) => of == 0 ? "-" : (100.0 * n / of).ToString("0.000", CultureInfo.InvariantCulture) + "%";

        /// <summary>Counts over one population of solid bodies.</summary>
        public sealed class Population
        {
            /// <summary>Violating bodies kept per rule as examples (the first in sample order).</summary>
            public const int ExamplesPerRule = 3;

            private readonly SortedDictionary<string, long> _c = new SortedDictionary<string, long>(StringComparer.Ordinal);
            private readonly long[] _ruleChecked = new long[StateRules.All.Count];
            private readonly long[] _ruleBroken = new long[StateRules.All.Count];
            private readonly List<string>[] _ruleExamples = new List<string>[StateRules.All.Count];
            private long _n, _icy;
            private double _eFreeSum, _eEffSum;

            public long Count => _n;
            public long Icy => _icy;

            /// <summary>Bodies counted under <paramref name="key"/> (for example "regime.DeadLid").</summary>
            public long this[string key] => _c.TryGetValue(key, out long v) ? v : 0;

            /// <summary>Bodies the rule <paramref name="id"/> of <see cref="StateRules.All"/> applies to.</summary>
            public long RuleChecked(string id) => _ruleChecked[RuleIndex(id)];

            /// <summary>Bodies that break the rule <paramref name="id"/> of <see cref="StateRules.All"/> (must be 0).</summary>
            public long RuleBroken(string id) => _ruleBroken[RuleIndex(id)];

            /// <summary>The first violating bodies of rule <paramref name="id"/>, as "id kind regime row: state".</summary>
            public IReadOnlyList<string> RuleExamples(string id) => (IReadOnlyList<string>?)_ruleExamples[RuleIndex(id)] ?? Array.Empty<string>();

            private static int RuleIndex(string id)
            {
                for (int k = 0; k < StateRules.All.Count; k++)
                    if (StateRules.All[k].Id == id) return k;
                throw new ArgumentException("No rule " + id, nameof(id));
            }

            private void CheckRules(PlanetState s)
            {
                for (int k = 0; k < StateRules.All.Count; k++)
                {
                    StateRules.Rule rule = StateRules.All[k];
                    if (!rule.Applies(s)) continue;
                    _ruleChecked[k]++;
                    if (rule.Holds(s)) continue;
                    _ruleBroken[k]++;
                    List<string> l = _ruleExamples[k] ??= new List<string>();
                    if (l.Count < ExamplesPerRule) l.Add(s.Id + " " + s.Kind + " " + s.Regime + " " + s.AirRow + ": " + s.Describe());
                }
            }

            /// <summary>Share of the population under <paramref name="key"/>.</summary>
            public double ShareOf(string key) => _n == 0 ? 0 : (double)this[key] / _n;

            /// <summary>The share of a §3.3 target row.</summary>
            public double TargetShare(string key)
            {
                switch (key)
                {
                    case "DL": return ShareOf("regime.DeadLid");
                    case "SL": return ShareOf("regime.StagnantLid");
                    case "ML": return ShareOf("regime.MobileLid");
                    case "EP+SQ+SG": return (double)(this["regime.Episodic"] + this["regime.Squishy"] + this["regime.Sluggish"]) / Math.Max(1, _n);
                    case "HP": return ShareOf("regime.HeatPipe");
                    case "IA/icy": return _icy == 0 ? 0 : (double)(this["icy.regime.IceShellTidal"] + this["icy.regime.IceShellConvective"]) / _icy;
                    default: throw new ArgumentException(key);
                }
            }

            /// <summary>
            /// The dead-lid share under the owner's alternative (<see cref="Regimes.GravityScaledDeadLidFlow"/>): today's dead lids
            /// plus the active rock bodies whose flow is under the gravity-scaled threshold.
            /// </summary>
            public double GravityScaledDeadLidShare => _n == 0 ? 0 : (double)(this["regime.DeadLid"] + this["deadLid.gravityScaled.extra"]) / _n;

            /// <summary>
            /// Share of mobile lids among the bodies of one draw branch of the regime tree (research 30 §3.3): "wet" (water at
            /// work, p_m about 0.6), "dry" (about 1 %, at most <see cref="DryBranchMobileMax"/>) or "hot" (none).
            /// </summary>
            public double BranchMobileShare(string branch)
            {
                long n = this["branch." + branch];
                return n == 0 ? 0 : (double)this["branch." + branch + ".MobileLid"] / n;
            }

            internal void Add(PlanetState s)
            {
                _n++;
                if (s.IsIcy) _icy++;
                CheckRules(s);
                Count(_c, "kind." + s.Kind);
                Count(_c, "regime." + s.Regime);
                Count(_c, "pastRegime." + s.PastRegime);
                Count(_c, (s.IsIcy ? "icy" : "rock") + ".regime." + s.Regime);
                Count(_c, "kind." + s.Kind + ".regime." + s.Regime);
                if (!s.IsIcy) Count(_c, "rock.heatFlow." + s.Kind + "." + FlowBin(s.HeatFlowWm2));
                Count(_c, "row." + s.AirRow);
                Count(_c, "row.uncovered", s.AirRowsMatched.IsEmpty);
                Count(_c, "liquid." + s.Liquid);
                Count(_c, "water." + s.Water);
                Count(_c, "lock." + s.Lock);
                Count(_c, "lock.cassini2", s.CassiniState2);
                Count(_c, "partner.locked", s.PartnerLocked);
                Count(_c, "partner.heated", s.PartnerTidalFluxWm2 > 1e-4);
                Count(_c, "resonance.any", s.ResonanceCount > 0);
                Count(_c, "tidal.branch." + s.TidalBranch);
                Count(_c, "tidal.qTide>=0.015", s.TidalFluxWm2 >= 0.015);
                Count(_c, "tidal.qTide>=1", s.TidalFluxWm2 >= 1);
                Count(_c, "subsurfaceOcean", s.SubsurfaceOcean);
                Count(_c, "collapse.main", s.MainGasCollapsed);
                Count(_c, "methane.saturated", s.MethaneSaturated);
                Count(_c, "volatile.n2Retained", s.NitrogenRetained);
                Count(_c, "volatile.ch4Retained", s.MethaneRetained);
                Count(_c, "volatile.effectiveAir>=0.1Pa", s.EffectiveVolatilePressurePa >= Volatiles.EffectiveAirThresholdPa);
                Count(_c, "coldTrapIce", s.ColdTrapIce);
                Count(_c, "runaway", s.PastRunaway);
                Count(_c, "tidalVenus", s.TidalVenus);
                if (s.TidalVenus) Count(_c, "tidalVenus.kind." + s.Kind);
                if (s.TidalVenus) Count(_c, "tidalVenus.host." + s.HostClass);
                bool carbon = (s.Theme & SystemTheme.CarbonRich) != 0;
                if (carbon) Count(_c, "carbon.row." + s.AirRow);
                if (carbon) Count(_c, "carbon.water." + s.Water);
                AirRowSet m = s.AirRowsMatched;
                Count(_c, "check.carbonWater", carbon && (s.Water == WaterInventory.Wet || s.PastWet || s.Liquid == LiquidKind.Water ||
                                                          s.HasOxygen || s.Kind == BodyKind.Ocean || (s.HasCycle && s.CycleSpecies == Volatile.H2O) || s.ColdTrapIce ||
                                                          m.Contains(AirRow.A7) || m.Contains(AirRow.A8) || m.Contains(AirRow.A10) || m.Contains(AirRow.A11)));
                Count(_c, "check.steamOrVenusWithWater", s.Liquid == LiquidKind.Water &&
                                                          (s.AirRowsMatched.Contains(AirRow.A11) || s.AirRowsMatched.Contains(AirRow.A12)));
                Count(_c, "check.tidalVenusWithoutTide", s.TidalVenus && s.TidalFluxWm2 < Volatiles.TidalVenusMinTideWm2);
                double t = s.SurfaceTemperatureK;
                bool temperateOcean = s.Kind == BodyKind.Ocean && s.HasAir && t >= 273 && t < AirTable.HotWetMinK &&
                                      t < Saturation.WaterBoilingK(s.PressureKPa) && !s.PastRunaway;
                if (temperateOcean) Count(_c, "ocean.temperate");
                if (temperateOcean && s.TidalVenus) Count(_c, "ocean.temperate.tidalVenus");
                Count(_c, "check.temperateOceanLost", temperateOcean && !s.TidalVenus && (s.AirRow != AirRow.A8 || s.Liquid != LiquidKind.Water));
                Count(_c, "check.storedOceanNotLiquid", s.Kind == BodyKind.Ocean && t >= Volatiles.BrineMinK && s.Liquid != LiquidKind.Water);
                AirRow row = s.AirRow;
                bool noWaterWorld = s.MainGasCollapsed || row == AirRow.A4 || row == AirRow.A5 || row == AirRow.A6 || row == AirRow.A12;
                Count(_c, "check.waterOnCollapseTitanOrVenus", noWaterWorld && (s.Liquid == LiquidKind.Water ||
                                                                               s.PhaseOf(Volatile.H2O) == Phase.Liquid || (s.HasCycle && s.CycleSpecies == Volatile.H2O)));
                Volatile? main = !s.HasAir ? (Volatile?)null : s.MolarMass >= Volatiles.CarbonDioxideMolarMin ? Volatile.CO2
                    : s.MolarMass <= Volatiles.NitrogenMolarMax ? Volatile.N2 : (Volatile?)null;
                Count(_c, "check.collapseSeaNotMainGas", s.MainGasCollapsed && main.HasValue && s.PhaseOf(main.Value) == Phase.Liquid &&
                                                         s.Liquid != AirTable.LiquidOf(main.Value));
                if (s.MainGasCollapsed) Count(_c, "collapse.cycle." + (s.HasCycle ? s.CycleSpecies + "." + s.Precipitation : "None"));
                // Water under a collapsing CO2 atmosphere above its melting point: CO2 hydrate up to 283 K, beneath the CO2 sea above.
                bool warmCollapse = s.MainGasCollapsed && main == Volatile.CO2 && s.Water != WaterInventory.Dry && t >= Saturation.TripleK(Volatile.H2O);
                if (warmCollapse) Count(_c, "collapse.co2.water." + (t < Volatiles.CarbonDioxideHydrateMaxK ? "hydrate" : "beneathSea"));
                // Stored Ocean kinds colder than their main gas's saturation, read as not collapsed (research 30 §5.7).
                Count(_c, "collapse.oceanExempt", s.Kind == BodyKind.Ocean && main.HasValue && t < Saturation.SaturationK(main.Value, s.PressureKPa));
                // The regime tree's draw branches (research 30 §3.3): rock bodies past the melt, heat-pipe and dead-lid tests
                // draw hot (above 500 K), wet (water at work, PlateWater) or dry.
                bool drawn = !s.IsIcy && s.Regime != TectonicRegime.MagmaSurface && s.Regime != TectonicRegime.HeatPipe && s.Regime != TectonicRegime.DeadLid;
                if (drawn)
                {
                    string branch = t > Regimes.HotSurfaceK ? "hot" : s.PlateWater ? "wet" : "dry";
                    Count(_c, "branch." + branch);
                    Count(_c, "branch." + branch + "." + s.Regime);
                    // The owner's alternative dead-lid threshold (Regimes.GravityScaledDeadLidFlow): active bodies it would make dead.
                    bool extra = s.HeatFlowWm2 < Regimes.GravityScaledDeadLidFlow(s);
                    Count(_c, "deadLid.gravityScaled.extra", extra);
                    if (extra) foreach (var (key, flow) in DeadLidFlowMarks) Count(_c, "deadLid." + key, s.HeatFlowWm2 >= flow);
                }
                if (s.Regime == TectonicRegime.MobileLid) Count(_c, "mobileLid." + (s.PlateWater ? "withPlateWater" : "dryDraw"));
                Count(_c, "sulfurSupply", s.SulfurSupply);
                Count(_c, "ventPonds", s.VentPonds);
                Count(_c, "cycle." + (s.HasCycle ? s.CycleSpecies.ToString() : "None"));
                foreach (Aerosols a in new[] { State.Aerosols.Tholin, State.Aerosols.Sulfate, State.Aerosols.S8, State.Aerosols.Dust })
                    Count(_c, "aerosol." + a, (s.Aerosols & a) != 0);
                Count(_c, "winds." + s.Winds);
                Count(_c, "dynamo", s.Dynamo);
                Count(_c, "insideParentField", s.InsideParentField);
                Count(_c, "polarStains", s.PolarStains);
                Count(_c, "o2", s.HasOxygen);
                Count(_c, "o2.abiotic", s.AbioticOxygen);
                if (s.HasOxygen) Count(_c, "o2.hostMass." + (s.HostMassSolar < 0.3 ? "<0.3" : s.HostMassSolar < 0.6 ? "0.3-0.6" : s.HostMassSolar < 1.1 ? "0.6-1.1" : ">1.1"));
                if (s.HasOxygen) Count(_c, "o2.ageGated", s.AgeGyr < Life.OxygenAgeGyr * s.LifeAgeFactor);
                if (s.HasOxygen) Count(_c, "o2.biosphereAllowed", s.OxygenBiosphereAllowed);
                if (s.OxygenBiosphereAllowed) Count(_c, "o2.biosphereAllowed.host." + s.HostClass);
                if (s.LifeGate >= LifeTier.L3) Count(_c, "life.gate.L3+.host." + s.HostClass + ".gate.L" + (int)s.LifeGate);
                if (s.Life >= LifeTier.L1) Count(_c, "life.tier.L" + (int)s.Life + ".host." + s.HostClass);
                Count(_c, "life.gate.L" + (int)s.LifeGate);
                Count(_c, "life.tier.L" + (int)s.Life);
                Count(_c, "archetype.top." + s.TopArchetype);
                foreach (Archetype a in Archetypes.All) Count(_c, "archetype.any>=0.5." + a, s.ArchetypeWeight(a) >= 0.5);
                Count(_c, "archetype.none", s.Archetypes.Count == 0);
                Count(_c, "zone." + s.Zone);
                _eFreeSum += s.StoredEccentricity;
                _eEffSum += s.EffectiveEccentricity;
            }

            /// <summary>Heat-flow bins (W/m²) around the regime thresholds.</summary>
            private static string FlowBin(double q)
            {
                double[] edges = { 0.01, 0.02, 0.025, 0.03, 0.04, 0.06, 0.1, 0.3, 1 };
                string[] names = { "a<0.01", "b0.01-0.02", "c0.02-0.025", "d0.025-0.03", "e0.03-0.04", "f0.04-0.06", "g0.06-0.1", "h0.1-0.3", "i0.3-1" };
                for (int k = 0; k < edges.Length; k++) if (q < edges[k]) return names[k];
                return "j>1";
            }

            internal void Write(string name, List<string> lines)
            {
                CultureInfo ci = CultureInfo.InvariantCulture;
                lines.Add(name + ".bodies " + _n.ToString(ci));
                lines.Add(name + ".icy " + _icy.ToString(ci));
                foreach (var (key, low, high) in RegimeTargets)
                {
                    double v = TargetShare(key);
                    lines.Add(string.Format(ci, "{0}.target.{1} {2:0.000}% in [{3:0}%, {4:0}%] {5}", name, key, 100 * v, 100 * low, 100 * high,
                        v >= low && v <= high ? "PASS" : "FAIL"));
                }
                // Owner decisions (SQ1): the rows the research's own rules leave outside their band, with the alternatives.
                (string Key, double Low, double High) dl = RegimeTargets[0];
                double dlShare = TargetShare("DL"), scaled = GravityScaledDeadLidShare;
                long extraDead = this["deadLid.gravityScaled.extra"];
                lines.Add(string.Format(ci, "{0}.owner.target.DL {1:0.000}% in [{2:0}%, {3:0}%] {4}: the research's rule, dead below {5:0.000} W/m2 at any size " +
                    "(section 3.3); no documented knob reaches 40%", name, 100 * dlShare, 100 * dl.Low, 100 * dl.High,
                    dlShare >= dl.Low && dlShare <= dl.High ? "PASS" : "FAIL", Regimes.DeadLidFlowWm2));
                lines.Add(string.Format(ci, "{0}.owner.deadLid.gravityScaledOption {1:0.000}% in [{2:0}%, {3:0}%] {4}: dry bodies above {5:0.00} m/s2 dead below " +
                    "{6:0.000} W/m2 x (g/{5:0.00})^{7:0.00} (not the research's rule; adds {8} dead lids)", name, 100 * scaled, 100 * dl.Low, 100 * dl.High,
                    scaled >= dl.Low && scaled <= dl.High ? "PASS" : "FAIL", Regimes.DeadLidReferenceGravityMs2, Regimes.DeadLidFlowWm2,
                    Regimes.DeadLidGravityExponent, extraDead));
                foreach (var (key, _) in DeadLidFlowMarks)
                    lines.Add(string.Format(ci, "{0}.owner.deadLid.{1} {2} {3} of the option's extra dead lids", name, key, this["deadLid." + key],
                        Share(this["deadLid." + key], extraDead)));
                (string Key, double Low, double High) ml = RegimeTargets[2];
                double mlShare = TargetShare("ML"), mlWet = ShareOf("mobileLid.withPlateWater");
                lines.Add(string.Format(ci, "{0}.owner.target.ML {1:0.000}% in [{2:0}%, {3:0}%] {4}: {5:0.000}% with water at work (wet draw, p_m {6:0.00}), " +
                    "{7:0.000}% from the dry draw's 1% (no continents, F23)", name, 100 * mlShare, 100 * ml.Low, 100 * ml.High,
                    mlShare >= ml.Low && mlShare <= ml.High ? "PASS" : "FAIL", 100 * mlWet, Regimes.WetMobileChance, 100 * ShareOf("mobileLid.dryDraw")));
                foreach (string branch in new[] { "wet", "dry", "hot" })
                    lines.Add(string.Format(ci, "{0}.regimeTree.{1} bodies {2} mobileLid {3:0.000}%", name, branch, this["branch." + branch], 100 * BranchMobileShare(branch)));
                double dryMl = BranchMobileShare("dry");
                lines.Add(string.Format(ci, "{0}.consistency.share.dryBranchMobileLid {1:0.000}% <= {2:0}% {3}", name, 100 * dryMl, 100 * DryBranchMobileMax,
                    dryMl <= DryBranchMobileMax ? "PASS" : "FAIL"));
                lines.Add(string.Format(ci, "{0}.consistency.share.hotBranchMobileLid {1:0.000}% == 0% {2}", name, 100 * BranchMobileShare("hot"),
                    this["branch.hot.MobileLid"] == 0 ? "PASS" : "FAIL"));
                foreach (Archetype a in Archetypes.NamedAnalogues)
                {
                    double v = ShareOf("archetype.any>=0.5." + a);
                    lines.Add(string.Format(ci, "{0}.cap.{1} {2:0.000}% <= 10% {3}", name, a, 100 * v, v <= 0.10 ? "PASS" : "FAIL"));
                }
                lines.Add(string.Format(ci, "{0}.coverage.tableA.uncovered {1} {2}", name, this["row.uncovered"], this["row.uncovered"] == 0 ? "PASS" : "FAIL"));
                foreach (string check in ConsistencyChecks)
                    lines.Add(string.Format(ci, "{0}.consistency.{1} {2} {3}", name, check, this[check], this[check] == 0 ? "PASS" : "FAIL"));
                // The §5 rule sweep (StateRules): bodies each rule applies to, and bodies that break it.
                for (int k = 0; k < StateRules.All.Count; k++)
                    lines.Add(string.Format(ci, "{0}.rule.{1} checked {2} broken {3} {4}", name, StateRules.All[k].Id, _ruleChecked[k], _ruleBroken[k],
                        _ruleBroken[k] == 0 ? "PASS" : "FAIL"));
                foreach (var (id, reason) in StateRules.NotExpressed)
                    lines.Add(name + ".rule." + id + " not expressed: " + reason);
                lines.Add(string.Format(ci, "{0}.eccentricity.meanStored {1:0.000000} meanEffective {2:0.000000}", name,
                    _n == 0 ? 0 : _eFreeSum / _n, _n == 0 ? 0 : _eEffSum / _n));
                foreach (var kv in _c)
                    lines.Add(name + "." + kv.Key + " " + kv.Value.ToString(ci) + " " + Share(kv.Value, kv.Key.StartsWith("icy.", StringComparison.Ordinal) ? _icy : _n));
            }
        }
    }
}
