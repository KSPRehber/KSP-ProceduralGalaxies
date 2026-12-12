using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Flight;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Sky;
using ProceduralGalaxies.Core.Surface.State;
using ProceduralGalaxies.Core.Surface.Variety;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.Surface.Features
{
    /// <summary>
    /// The rarity ledger (research 30 §8.4; surface features W8): one row per registered feature with its eligibility (the
    /// share of solid bodies that meet its needs), its tier, its share of the eligible bodies, its absolute share of all
    /// generated solid bodies and of the bodies a player meets (mapped with <see cref="PoolLimits.Default"/>), the expected
    /// count in a <see cref="CareerBodies"/>-body career and among the <see cref="NearestSystems"/> systems nearest the
    /// start (Kerbol's place, <see cref="HomeSystem"/>), its declared expected share (<see cref="FeatureDef.ExpectedShare"/>)
    /// against the measured one, and a flag under one in a million. Then the career ladder per tier (research 30: "dozens of
    /// uncommon features, about 5 rare, 1-2 very rare, anomalies only by searching") and the anomaly table of §8.4 projected
    /// on the planet state (the share of bodies in each anomaly's "Needs" class and the chance per eligible body its rate
    /// implies), which W24 builds against.
    /// <para>Systems are built in parallel and counted in sample order, so the lines are the same on every run, thread count
    /// and runtime. Regenerated per wave (plan "Budgets" and §8.4); measurement only.</para>
    /// </summary>
    public sealed class RarityLedger
    {
        /// <summary>Bodies a career meets (research 30 §8.4: "a 300-body career").</summary>
        public const int CareerBodies = 300;
        /// <summary>Systems nearest the start counted per galaxy seed.</summary>
        public const int NearestSystems = 100;
        /// <summary>Rows under this absolute share are flagged: a player practically never meets them unless pointed to.</summary>
        public const double PracticallyNever = 1e-6;
        /// <summary>The share check's tolerance in binomial standard deviations (plus one body), as the census's tier bands.</summary>
        public const double ShareSigmas = 3;

        /// <summary>
        /// The anomaly table of research 30 §8.4: name, the entry it extends, its "Needs" class as a state predicate, its
        /// design rate among solid bodies (1 in N), and, when the predicate is only a superset of the research's class, what
        /// it leaves out (empty when it is the class). Two are supersets: the ring-debris belt's class is every moon (the
        /// state holds no rings; research: "rings or a ring-capable parent") and the equatorial ridge's is every dead lid
        /// (the state holds no spin history; research: "DL, past fast spin"). Their class shares are too large, so their
        /// chances per eligible body understate the tier they really sit in.
        /// </summary>
        public static readonly IReadOnlyList<(string Name, string BuiltFrom, string Needs, Func<PlanetState, bool> InClass, double OneIn, string Superset)> Anomalies =
            Array.AsReadOnly(new (string, string, string, Func<PlanetState, bool>, double, string)[]
            {
                ("GiantImpactAftermath", "SF-198", "any", s => true, 50_000, ""),
                ("RingDebrisImpactBelt", "SF-199", "moons", s => s.IsMoon, 100_000, "rings or a ring-capable parent"),
                ("FreshlyResurfacedWorld", "SF-200", "EP", s => s.Regime == TectonicRegime.Episodic, 20_000, ""),
                ("EruptingSupervolcano", "SF-49+52", "SL or HP", s => s.Regime == TectonicRegime.StagnantLid || s.Regime == TectonicRegime.HeatPipe, 50_000, ""),
                ("GirdlingCanyon", "SF-17", "SL, or ID with past heat",
                    s => s.Regime == TectonicRegime.StagnantLid || FeatureRules.PastIceHeat(s), 30_000, ""),
                ("HemisphereLavaLake", "SF-41", "HP", s => s.Regime == TectonicRegime.HeatPipe, 30_000, ""),
                ("GlobalChaos", "SF-102", "IA-tidal", s => s.Regime == TectonicRegime.IceShellTidal, 30_000, ""),
                ("ShatteredPatchworkMoon", "SF-109+04", "small icy moon (under 600 km)",
                    s => s.IsMoon && s.IsIcy && !FeatureRules.LargeBody(s), 20_000, ""),
                ("LoneGiantVolcano", "SF-35", "SL or HP, g under 4 m/s2",
                    s => (s.Regime == TectonicRegime.StagnantLid || s.Regime == TectonicRegime.HeatPipe) && s.GravityMs2 < 4, 20_000, ""),
                ("WaterworldOneContinent", "SF-187+145", "Ocean kind", s => s.Kind == BodyKind.Ocean, 10_000, ""),
                ("EquatorialRidge", "SF-24", "DL", s => s.Regime == TectonicRegime.DeadLid, 20_000, "past fast spin"),
                ("SecondColourDepression", "SF-192", "DL or ID", s => s.Regime == TectonicRegime.DeadLid || s.Regime == TectonicRegime.DeadIce, 20_000, ""),
            });

        private readonly FeatureRegistry _registry;
        private readonly long[][] _counts; // per feature index: eligibleAll, heldAll, eligibleMapped, heldMapped, signature, forced, nearestHeld
        private readonly long[][] _tierEligible, _tierHeld; // per feature index × tier
        private readonly long[] _anomalyClass;
        private long _nearestBodies, _nearestSystems;
        private ulong _digest = 0x4C45_4447_4552_0001UL; // "LEDGER"

        private RarityLedger(FeatureRegistry registry, int systemsPerSeed, int surfaceVersion)
        {
            _registry = registry;
            SystemsPerSeed = systemsPerSeed;
            SurfaceVersion = surfaceVersion;
            int n = registry.Count;
            _counts = new long[n][];
            _tierEligible = new long[n][];
            _tierHeld = new long[n][];
            for (int i = 0; i < n; i++)
            {
                _counts[i] = new long[7];
                _tierEligible[i] = new long[(int)Tier.Anomaly + 1];
                _tierHeld[i] = new long[(int)Tier.Anomaly + 1];
            }
            _anomalyClass = new long[Anomalies.Count];
        }

        public int SystemsPerSeed { get; }
        public int SurfaceVersion { get; }
        public FeatureRegistry Registry => _registry;
        public long Systems { get; private set; }
        /// <summary>Generated solid bodies of the sample.</summary>
        public long Bodies { get; private set; }
        /// <summary>Solid bodies the mapper keeps (what a player meets).</summary>
        public long MappedBodies { get; private set; }
        /// <summary>A digest of every body's held features in sample order (then the nearest systems').</summary>
        public ulong Digest => _digest;

        /// <summary>Bodies holding feature <paramref name="number"/> among generated solid bodies, or -1 when it is not registered.</summary>
        public long Held(int number)
        {
            int i = _registry.IndexOf(number);
            return i < 0 ? -1 : _counts[i][1];
        }

        /// <summary>Bodies on which feature <paramref name="number"/> is eligible, or -1 when it is not registered.</summary>
        public long Eligible(int number)
        {
            int i = _registry.IndexOf(number);
            return i < 0 ? -1 : _counts[i][0];
        }

        /// <summary>The ledger over <paramref name="systemsPerSeed"/> sampled systems per seed and the systems nearest the start.</summary>
        public static RarityLedger Run(VarietySampler sampler, int systemsPerSeed, int surfaceVersion, FeatureRegistry registry, int threads,
            int nearestSystems = NearestSystems)
        {
            if (sampler == null) throw new ArgumentNullException(nameof(sampler));
            if (registry == null) throw new ArgumentNullException(nameof(registry));
            var generator = new SystemGenerator(sampler.Parameters);
            var mapper = new KspMapper(ScaleProfile.Stock, PoolLimits.Default, appearance: false);
            int seeds = VarietySampler.Seeds.Count, total = seeds * systemsPerSeed;
            var regions = new RegionMap[seeds];
            for (int k = 0; k < seeds; k++) regions[k] = new RegionMap(VarietySampler.Seeds[k], sampler.Parameters);
            var ledger = new RarityLedger(registry, systemsPerSeed, surfaceVersion);
            var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, threads) };
            const int Chunk = 4096;
            var selections = new SystemSelection[Chunk];
            var mapped = new HashSet<Vbid>[Chunk];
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
                    selections[k] = SystemSelection.Compute(SystemState.Compute(sys, surfaceVersion), registry);
                    var ids = new HashSet<Vbid>();
                    foreach (KspBodySpec b in mapper.Map(sys).Bodies) ids.Add(b.Id);
                    mapped[k] = ids;
                });
                for (int k = 0; k < count; k++)
                {
                    ledger.Add(selections[k], mapped[k].Contains);
                    selections[k] = null!;
                    mapped[k] = null!;
                }
            }
            if (nearestSystems > 0)
                for (int seed = 0; seed < seeds; seed++)
                {
                    List<Vbid> near = NearestToStart(sampler.Sectors(seed), nearestSystems);
                    var sel = new SystemSelection[near.Count];
                    int s = seed;
                    Parallel.For(0, near.Count, options, k =>
                    {
                        if (!GalaxyObjects.TrySystem(sampler.Sectors(s), generator, regions[s], near[k], out StarSystemData? sys) || sys == null)
                            throw new InvalidOperationException("Star " + near[k] + " near the start has no generated system.");
                        sel[k] = SystemSelection.Compute(SystemState.Compute(sys, surfaceVersion), registry);
                    });
                    foreach (SystemSelection x in sel) ledger.AddNearest(x);
                }
            return ledger;
        }

        /// <summary>The <paramref name="count"/> generated stars nearest Kerbol's place in the galaxy of <paramref name="sectors"/>, nearest first.</summary>
        public static List<Vbid> NearestToStart(SectorGenerator sectors, int count)
        {
            if (sectors == null) throw new ArgumentNullException(nameof(sectors));
            GalaxyPosition home = HomeSystem.Position(sectors.Parameters);
            for (double r = 16; ; r *= 1.5)
            {
                List<FoundStar> found = StarQuery.Within(sectors, home, r);
                if (found.Count >= count || r > 5_000)
                {
                    var ids = new List<Vbid>();
                    for (int i = 0; i < found.Count && ids.Count < count; i++) ids.Add(found[i].Star.Id);
                    return ids;
                }
            }
        }

        /// <summary>Adds one sampled system; <paramref name="isMapped"/> says which bodies the mapper keeps.</summary>
        public void Add(SystemSelection sel, Func<Vbid, bool> isMapped)
        {
            if (sel == null) throw new ArgumentNullException(nameof(sel));
            if (isMapped == null) throw new ArgumentNullException(nameof(isMapped));
            Systems++;
            foreach (BodySelection b in sel.Bodies)
            {
                PlanetState s = b.State;
                if (!s.HasSolidSurface) continue;
                bool m = isMapped(s.Id);
                Bodies++;
                if (m) MappedBodies++;
                for (int a = 0; a < Anomalies.Count; a++)
                    if (Anomalies[a].InClass(s)) _anomalyClass[a]++;
                _digest = AddressHash.Combine(_digest, SystemGenerator.BodyHash(s.Id));
                for (int i = 0; i < _registry.Count; i++)
                {
                    FeatureDef d = _registry.Features[i];
                    if (d.Info.Since > SurfaceVersion) continue;
                    bool eligible = d.Needs(s) != Eligibility.No;
                    FeatureRecord? r = b.Features.Find(d.Number);
                    long[] c = _counts[i];
                    if (eligible)
                    {
                        c[0]++;
                        if (m) c[2]++;
                        _tierEligible[i][(int)d.Rarity(s)]++;
                    }
                    if (r == null) continue;
                    c[1]++;
                    if (m) c[3]++;
                    if (r.IsSignature) c[4]++;
                    if ((r.Flags & RecordFlags.Forced) != 0) c[5]++;
                    if (eligible) _tierHeld[i][(int)d.Rarity(s)]++;
                    _digest = AddressHash.Combine(_digest, (ulong)d.Number);
                }
            }
        }

        private void AddNearest(SystemSelection sel)
        {
            _nearestSystems++;
            foreach (BodySelection b in sel.Bodies)
            {
                if (!b.State.HasSolidSurface) continue;
                _nearestBodies++;
                for (int i = 0; i < _registry.Count; i++)
                    if (b.Features.Contains(_registry.Features[i].Number))
                    {
                        _counts[i][6]++;
                        _digest = AddressHash.Combine(_digest, 0x10000UL | (ulong)_registry.Features[i].Number);
                    }
            }
        }

        /// <summary>
        /// Where <paramref name="held"/> of <paramref name="bodies"/> sits against <paramref name="expected"/>: −1 below, 0
        /// inside, +1 above, with <see cref="ShareSigmas"/> binomial standard deviations plus one body at each edge; 0 when
        /// the range is undeclared.
        /// </summary>
        public static int ShareVerdict(ShareRange expected, long bodies, long held)
        {
            if (!expected.IsDeclared || bodies <= 0) return 0;
            double n = bodies, lo = expected.Low, hi = expected.High;
            if (held > n * hi + ShareSigmas * Math.Sqrt(n * hi * (1 - hi)) + 1) return 1;
            if (held < n * lo - ShareSigmas * Math.Sqrt(n * lo * (1 - lo)) - 1) return -1;
            return 0;
        }

        /// <summary>
        /// The expected number of distinct features met among <paramref name="bodies"/> random bodies when each is held with
        /// probability <paramref name="share"/> (1 − (1 − p)^n, through <see cref="DetMath"/>).
        /// </summary>
        public static double ExpectedDistinctMet(double share, int bodies)
        {
            if (!(share > 0)) return 0;
            if (share >= 1) return 1;
            return 1 - DetMath.Exp(bodies * DetMath.Log(1 - share));
        }

        /// <summary>The ledger as "key value" lines in a fixed order.</summary>
        public List<string> Lines()
        {
            CultureInfo ci = CultureInfo.InvariantCulture;
            var lines = new List<string>
            {
                string.Format(ci, "ledger.sample systemsPerSeed {0} seeds {1} surfaceVersion {2} features {3} registryDigest 0x{4:X16}", SystemsPerSeed,
                    VarietySampler.Seeds.Count, SurfaceVersion, _registry.Count, _registry.Digest()),
                string.Format(ci, "ledger.bodies systems {0} solid {1} mapped {2} ({3:0.0000} mapped) nearestSystems {4} nearestSolid {5}", Systems, Bodies,
                    MappedBodies, Bodies == 0 ? 0 : (double)MappedBodies / Bodies, _nearestSystems, _nearestBodies),
                "ledger.digest 0x" + _digest.ToString("X16", ci),
                "# row: SF, tier, signature, eligible share, held/eligible, absolute share (all, mapped), per " + CareerBodies.ToString(ci) +
                "-body career (mapped), per " + NearestSystems.ToString(ci) + " systems nearest the start (mean over seeds), declared expected share and verdict",
            };
            int seeds = VarietySampler.Seeds.Count;
            var ladderFeatures = new int[(int)Tier.Anomaly + 1];
            var ladderBodies = new double[ladderFeatures.Length];
            var ladderDistinct = new double[ladderFeatures.Length];
            var ladderNearest = new double[ladderFeatures.Length];
            int flagged = 0, outside = 0, undeclared = 0;
            for (int i = 0; i < _registry.Count; i++)
            {
                FeatureDef d = _registry.Features[i];
                long[] c = _counts[i];
                double eligible = Share(c[0], Bodies), abs = Share(c[1], Bodies), mapped = Share(c[3], MappedBodies);
                double career = CareerBodies * mapped;
                double nearest = _nearestSystems == 0 ? 0 : (double)c[6] / seeds * ((double)NearestSystems * seeds / Math.Max(1, _nearestSystems));
                int verdict = ShareVerdict(d.ExpectedShare, Bodies, c[1]);
                string declared = d.ExpectedShare.ToString() + (d.ExpectedShare.IsDeclared ? (verdict == 0 ? " inside" : verdict > 0 ? " ABOVE" : " BELOW") : "");
                if (!d.ExpectedShare.IsDeclared) undeclared++;
                else if (verdict != 0) outside++;
                lines.Add(string.Format(ci,
                    "ledger.SF-{0:000} {1} | tier {2} sig {3} | eligible {4:0.000000} held/eligible {5:0.000000} | abs {6:0.0000000} mapped {7:0.0000000} " +
                    "(1 in {8}) | career {9:0.000} nearest100 {10:0.000} | expected {11}",
                    d.Number, d.Info.Name.Replace(' ', '_'), d.Info.Tier, d.Info.Signature ? 1 : 0, eligible, c[0] == 0 ? 0 : (double)c[1] / c[0], abs, mapped,
                    OneIn(mapped), career, nearest, declared));
                for (int t = 0; t <= (int)Tier.Anomaly; t++)
                {
                    if (_tierEligible[i][t] == 0 || _tierEligible[i][t] == c[0] && t == (int)d.Info.Tier) continue;
                    lines.Add(string.Format(ci, "ledger.SF-{0:000}.tier.{1} eligible {2} held {3}", d.Number, (Tier)t, _tierEligible[i][t], _tierHeld[i][t]));
                }
                if (c[1] > 0 && abs < PracticallyNever || c[1] == 0 && c[0] > 0)
                {
                    flagged++;
                    lines.Add(string.Format(ci, "ledger.flag.SF-{0:000} absolute share {1:0.0000000} (held {2} of {3}): under 1 in a million, or never held where eligible",
                        d.Number, abs, c[1], Bodies));
                }
                int tier = (int)d.Info.Tier;
                ladderFeatures[tier]++;
                ladderBodies[tier] += career;
                ladderDistinct[tier] += ExpectedDistinctMet(mapped, CareerBodies);
                ladderNearest[tier] += nearest;
            }
            string[] targets = { "-", "dozens", "about 5", "1-2", "only by searching" };
            for (int t = 0; t <= (int)Tier.Anomaly; t++)
                lines.Add(string.Format(ci, "ledger.ladder.{0} features {1} bodiesPerCareer {2:0.00} distinctPerCareer {3:0.00} (target {4}) nearest100 {5:0.00}",
                    (Tier)t, ladderFeatures[t], ladderBodies[t], ladderDistinct[t], targets[t], ladderNearest[t]));
            lines.Add(string.Format(ci, "ledger.summary features {0} flagged {1} outsideExpected {2} undeclared {3}", _registry.Count, flagged, outside, undeclared));

            // The anomaly table of §8.4 against the state's classes. Per 100k systems: on the mapped solid bodies a player
            // meets (research 30 §8.4 uses 3.37 per system, the audit's mapped bodies), then on every generated solid body.
            double perSystem = Systems == 0 ? 0 : (double)Bodies / Systems;
            double mappedPerSystem = Systems == 0 ? 0 : (double)MappedBodies / Systems;
            double combined = 0;
            for (int a = 0; a < Anomalies.Count; a++)
            {
                var (name, from, needs, _, oneIn, superset) = Anomalies[a];
                double rate = 1 / oneIn, cls = Share(_anomalyClass[a], Bodies);
                double conditional = cls > 0 ? rate / cls : double.PositiveInfinity;
                combined += rate;
                string tier = double.IsInfinity(conditional) ? "no eligible body" : conditional > 1 ? "RATE ABOVE CLASS" : TierOf(conditional).ToString();
                if (superset.Length > 0 && !double.IsInfinity(conditional)) tier += " or commoner: the class is a superset, not checked: " + superset;
                lines.Add(string.Format(ci,
                    "anomaly.{0} {1} needs {2} | class {3:0.000000} | rate 1 in {4:0} | per eligible body {5} ({6}) | per 100k systems {7:0.0} mapped, {8:0.0} all solid | career {9:0.0000} | nearest100 {10:0.0000}",
                    name, from, needs.Replace(' ', '_'), cls, oneIn, double.IsInfinity(conditional) ? "inf" : conditional.ToString("0.000000", ci), tier,
                    rate * mappedPerSystem * 100_000, rate * perSystem * 100_000, rate * CareerBodies, rate * _nearestBodies / Math.Max(1, seeds)));
            }
            lines.Add(string.Format(ci,
                "anomaly.combined rate {0:0.000000} (1 in {1:0}) target 0.0002-0.001 (1 in 1,000-5,000) {2} | per career {3:0.000} | mapped solid per system {4:0.000}, all solid {5:0.000}",
                combined, 1 / combined, combined >= 0.0002 && combined <= 0.001 ? "inside" : "OUTSIDE", combined * CareerBodies, mappedPerSystem, perSystem));
            return lines;
        }

        /// <summary>The tier whose band holds a chance per eligible body (research 30 §4.0).</summary>
        public static Tier TierOf(double share)
        {
            for (Tier t = Tier.Common; t < Tier.Anomaly; t++)
            {
                FeatureSelection.TierBand(t, out double low, out _);
                if (share >= low) return t;
            }
            return Tier.Anomaly;
        }

        private static double Share(long n, long of) => of == 0 ? 0 : (double)n / of;

        private static string OneIn(double share) => share > 0 ? (1 / share).ToString("0", CultureInfo.InvariantCulture) : "-";
    }
}
