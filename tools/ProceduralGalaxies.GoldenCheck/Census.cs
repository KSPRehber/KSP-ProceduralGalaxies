using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Astro;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Sky;
using ProceduralGalaxies.Core.Systems;
using ProceduralGalaxies.Core.Travel;

namespace ProceduralGalaxies.GoldenCheck
{
    /// <summary>
    /// "How many bodies can the player visit?" for one galaxy (analysis only; it reads generation and never changes it).
    /// <list type="number">
    /// <item>Every sector's star count, exactly (<see cref="SectorGenerator.StarCount"/> is a few hashes), and every star's
    /// spectral class from its own mass hash, without generating the stars.</item>
    /// <item>A systematic sample of systems, each star equally likely (positions spaced evenly through all stars, column by
    /// column), generated and mapped as the plugin does (<see cref="ScaleProfile.Stock"/>, <see cref="PoolLimits.Default"/>),
    /// with the bodies the player gets in KSP counted, and a jump from home planned for each.</item>
    /// <item>Stars within cruise reach of home under the travel defaults' trip and UT limits.</item>
    /// </list>
    /// Usage: <c>--census [seed hex|-] [sample systems] [threads] [density per mille]</c>.
    /// </summary>
    public static class Census
    {
        private const ulong DefaultSeed = 0x92678FBC1719A9CBUL;

        /// <summary>One in this many sampled systems is also mapped with looks (surfaces, rings) to check the quick mapping.</summary>
        private const int FullMappingEvery = 25;

        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private static readonly string[] ClassNames = { "BD", "M", "K", "G", "F", "A", "B", "O" };
        private static readonly long[] ClassBoundsMicroSolar = { 80_000, 450_000, 800_000, 1_040_000, 1_400_000, 2_100_000, 16_000_000 };

        public static int Run(string[] args)
        {
            ulong seed = DefaultSeed;
            if (args.Length > 1 && args[1] != "-" && !GalaxySeed.TryParse(args[1], out seed))
            {
                Console.Error.WriteLine("Not a seed: " + args[1]);
                return 2;
            }
            int samples = args.Length > 2 ? int.Parse(args[2], Inv) : 200_000;
            int threads = args.Length > 3 ? int.Parse(args[3], Inv) : Math.Max(1, Environment.ProcessorCount / 2);
            int density = args.Length > 4 ? int.Parse(args[4], Inv) : 1000;
            var galaxy = new GalaxyParameters(densityPerMille: density);
            var options = new ParallelOptions { MaxDegreeOfParallelism = threads };

            Console.WriteLine("census of galaxy " + GalaxySeed.Format(seed) + ", density " + density + " per mille, generator " +
                              GeneratorVersion.Current + ", mapper " + KspMapper.Version + ", " + threads + " threads, " + Program.RuntimeName());

            var stars = CountStars(seed, galaxy, options);
            if (stars == null) return 1;
            SampleSystems(seed, galaxy, options, stars, samples);
            ArrivalSweep(seed, galaxy, options, stars, samples);
            Reach(seed, galaxy, options);
            return 0;
        }

        // ------------------------------------------------------------------ 1. every star

        private sealed class StarTotals
        {
            public long Radius;          // columns span [-Radius, Radius] sectors in x and y
            public int Width;
            public long[] ColumnStars = Array.Empty<long>();
            public long Total;
            private long[]? _prefix;

            /// <summary>
            /// The star at <paramref name="position"/> in the list of all stars, ordered column by column (x, then y) and
            /// inside a column by layer z = 0, 1, 2, … then −1, −2, … (the order <see cref="CountStars"/> walks).
            /// </summary>
            public (SectorCoord Sector, int Index, int SectorStars) Locate(SectorGenerator gen, long position)
            {
                long cells = (long)Width * Width;
                if (_prefix == null)
                {
                    var p = new long[cells + 1];
                    for (long c = 0; c < cells; c++) p[c + 1] = p[c] + ColumnStars[c];
                    _prefix = p;
                }
                long lo = 0, hi = cells; // last column whose prefix <= position
                while (hi - lo > 1)
                {
                    long mid = (lo + hi) / 2;
                    if (_prefix[mid] <= position) lo = mid;
                    else hi = mid;
                }
                long offset = position - _prefix[lo];
                long x = lo / Width - Radius, y = lo % Width - Radius;
                for (int side = 0; side < 2; side++)
                    for (long z = side == 0 ? 0 : -1; ; z += side == 0 ? 1 : -1)
                    {
                        var s = new SectorCoord(x, y, z);
                        if (gen.ExpectedStarCountQ16(s) == 0) break; // same column end as CountStars
                        int n = gen.StarCount(s);
                        if (offset < n) return (s, (int)offset, n);
                        offset -= n;
                    }
                throw new InvalidOperationException("position " + position + " fell outside its column");
            }

            /// <summary>Systematic sample: the (k + ½)-th of <paramref name="count"/> evenly spaced positions in the list of all stars.</summary>
            public long Position(long k, long count) => (long)Math.Floor((k + 0.5) * ((double)Total / count));
        }

        private sealed class Pass1Local
        {
            public readonly long[] Classes = new long[8];
            public long Stars, Sectors, NonEmpty, MaxInSector, MaxLayers;
            public double Expected;
        }

        private static StarTotals? CountStars(ulong seed, GalaxyParameters galaxy, ParallelOptions options)
        {
            var sw = Stopwatch.StartNew();
            var gen = new SectorGenerator(seed, galaxy);
            var hashBase = (Func<SectorCoord, ulong>)Delegate.CreateDelegate(typeof(Func<SectorCoord, ulong>), gen,
                typeof(SectorGenerator).GetMethod("StarHashBase", BindingFlags.Instance | BindingFlags.NonPublic)!);
            ulong[] thresholds = ClassThresholds(out double[] expectedShare);
            if (!CheckClassFormula(gen, hashBase, thresholds)) return null;

            long radius = galaxy.MaxRadiusLy / galaxy.SectorSizeLy + 2;
            int width = (int)(2 * radius + 1);
            var columns = new long[(long)width * width];
            var all = new Pass1Local();
            var gate = new object();

            Parallel.For(-radius, radius + 1, options, () => new Pass1Local(), (x, _, loc) =>
            {
                for (long y = -radius; y <= radius; y++)
                {
                    long column = 0;
                    int layers = 0;
                    // Expected counts fall with |z| (the vertical factor is a decreasing table), so a column ends at the
                    // first layer whose expected count is 0, on each side of the plane. Order: z = 0, 1, 2, … then −1, −2, …
                    for (int side = 0; side < 2; side++)
                        for (long z = side == 0 ? 0 : -1; ; z += side == 0 ? 1 : -1)
                        {
                            var s = new SectorCoord(x, y, z);
                            long expected = gen.ExpectedStarCountQ16(s);
                            if (expected == 0) break; // StarCount is 0 too
                            int n = gen.StarCount(s);
                            layers++;
                            loc.Sectors++;
                            loc.Expected += expected / 65536.0;
                            if (n == 0) continue;
                            loc.NonEmpty++;
                            column += n;
                            if (n > loc.MaxInSector) loc.MaxInSector = n;
                            ulong b = hashBase(s);
                            for (int i = 0; i < n; i++)
                            {
                                ulong u = AddressHash.High32(AddressHash.Combine(AddressHash.Combine(b, (ulong)i), (ulong)HashStream.StarMass));
                                int c = 0;
                                while (c < 7 && u >= thresholds[c]) c++;
                                loc.Classes[c]++;
                            }
                        }
                    columns[(x + radius) * width + (y + radius)] = column;
                    loc.Stars += column;
                    if (layers > loc.MaxLayers) loc.MaxLayers = layers;
                }
                return loc;
            }, loc =>
            {
                lock (gate)
                {
                    for (int c = 0; c < 8; c++) all.Classes[c] += loc.Classes[c];
                    all.Stars += loc.Stars;
                    all.Sectors += loc.Sectors;
                    all.NonEmpty += loc.NonEmpty;
                    all.Expected += loc.Expected;
                    all.MaxInSector = Math.Max(all.MaxInSector, loc.MaxInSector);
                    all.MaxLayers = Math.Max(all.MaxLayers, loc.MaxLayers);
                }
            });

            Console.WriteLine();
            Console.WriteLine("== 1. Stars (exact: every sector's StarCount, every star's mass hash) ==");
            Console.WriteLine(string.Format(Inv, "stars (= star systems): {0:N0}   (sum of expected counts {1:N0}; {2:N0} sectors with a non-zero expected count, " +
                                                 "{3:N0} with stars; densest sector {4:N0}; thickest column {5} layers; {6:0} s)",
                all.Stars, all.Expected, all.Sectors, all.NonEmpty, all.MaxInSector, all.MaxLayers, sw.Elapsed.TotalSeconds));
            Console.WriteLine("class  stars              share      IMF share   (BD < 0.08 < M < 0.45 < K < 0.8 < G < 1.04 < F < 1.4 < A < 2.1 < B < 16 < O, Msun)");
            for (int c = 0; c < 8; c++)
                Console.WriteLine(string.Format(Inv, "{0,-5}  {1,17:N0}  {2,8:0.0000}%  {3,8:0.0000}%", ClassNames[c], all.Classes[c],
                    100.0 * all.Classes[c] / all.Stars, 100.0 * expectedShare[c]));
            foreach (var (name, s) in new[] { ("home sector", HomeSystem.Sector), ("sector 132.0.0 (8 448 ly)", new SectorCoord(132, 0, 0)), ("core sector 0.0.0", new SectorCoord(0, 0, 0)) })
                Console.WriteLine(string.Format(Inv, "{0} {1}: {2:N0} stars", name, s, gen.StarCount(s)));

            return new StarTotals { Radius = radius, Width = width, ColumnStars = columns, Total = all.Stars };
        }

        /// <summary>
        /// The smallest 32-bit mass draw of each class boundary: a star is in class c when its draw is at least the first c
        /// thresholds. Exact because the IMF quantile table is non-decreasing (checked) and interpolates linearly.
        /// </summary>
        private static ulong[] ClassThresholds(out double[] share)
        {
            Type imf = typeof(SectorGenerator).Assembly.GetType("ProceduralGalaxies.Core.Generation.Imf", true)!;
            var table = (long[])imf.GetField("QuantileMicroSolar", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!.GetValue(null)!;
            for (int i = 1; i < table.Length; i++)
                if (table[i] < table[i - 1]) throw new InvalidOperationException("IMF table is not monotonic at " + i);
            var sample = (Func<uint, long>)Delegate.CreateDelegate(typeof(Func<uint, long>),
                imf.GetMethod("SampleMicroSolar", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!);
            var t = new ulong[7];
            for (int k = 0; k < 7; k++)
            {
                ulong lo = 0, hi = 1UL << 32;
                while (lo < hi)
                {
                    ulong mid = (lo + hi) / 2;
                    if (sample((uint)mid) >= ClassBoundsMicroSolar[k]) hi = mid;
                    else lo = mid + 1;
                }
                t[k] = lo;
            }
            share = new double[8];
            for (int c = 0; c < 8; c++)
            {
                ulong from = c == 0 ? 0 : t[c - 1], to = c == 7 ? 1UL << 32 : t[c];
                share[c] = (to - from) / 4294967296.0;
            }
            return t;
        }

        /// <summary>The class from the mass hash must match <see cref="SectorGenerator.GenerateStar"/> star for star.</summary>
        private static bool CheckClassFormula(SectorGenerator gen, Func<SectorCoord, ulong> hashBase, ulong[] thresholds)
        {
            int checkedStars = 0, wrong = 0;
            for (int k = 0; k < 40; k++)
            {
                var s = new SectorCoord(420 - 37 * k, 11 * k - 200, (k % 9) - 4);
                int n = Math.Min(gen.StarCount(s), 2000);
                ulong b = hashBase(s);
                for (int i = 0; i < n; i++)
                {
                    ulong u = AddressHash.High32(AddressHash.Combine(AddressHash.Combine(b, (ulong)i), (ulong)HashStream.StarMass));
                    int c = 0;
                    while (c < 7 && u >= thresholds[c]) c++;
                    if ((int)gen.GenerateStar(s, i).SpectralClass != c) wrong++;
                    checkedStars++;
                }
            }
            if (wrong == 0) return true;
            Console.Error.WriteLine("class formula disagrees with GenerateStar for " + wrong + " of " + checkedStars + " stars");
            return false;
        }

        // ------------------------------------------------------------------ 2. sampled systems, mapped

        private sealed class Acc
        {
            public readonly Dictionary<string, long> Count = new Dictionary<string, long>();
            public readonly Dictionary<string, double[]> Moment = new Dictionary<string, double[]>();
            public readonly long[] BodiesHistogram = new long[64];
            public long Systems;

            public void Add(string key, long by = 1)
            {
                Count.TryGetValue(key, out long v);
                Count[key] = v + by;
            }

            public void Sample(string key, double value)
            {
                if (!Moment.TryGetValue(key, out double[]? m)) Moment[key] = m = new double[2];
                m[0] += value;
                m[1] += value * value;
            }

            public void Merge(Acc o)
            {
                Systems += o.Systems;
                foreach (var kv in o.Count) Add(kv.Key, kv.Value);
                foreach (var kv in o.Moment)
                {
                    if (!Moment.TryGetValue(kv.Key, out double[]? m)) Moment[kv.Key] = m = new double[2];
                    m[0] += kv.Value[0];
                    m[1] += kv.Value[1];
                }
                for (int i = 0; i < BodiesHistogram.Length; i++) BodiesHistogram[i] += o.BodiesHistogram[i];
            }

            public long Get(string key) => Count.TryGetValue(key, out long v) ? v : 0;

            public (double Mean, double Se) Stat(string key)
            {
                if (!Moment.TryGetValue(key, out double[]? m) || Systems == 0) return (0, 0);
                double mean = m[0] / Systems;
                double var = Math.Max(0, m[1] / Systems - mean * mean) * Systems / Math.Max(1, Systems - 1);
                return (mean, Math.Sqrt(var / Systems));
            }
        }

        private static readonly Regex Digits = new Regex("[0-9][0-9.,]*", RegexOptions.Compiled);

        /// <summary>A planner message with the system's name and numbers taken out, so messages group.</summary>
        private static string Names(string message, StarSystemData sys) => Digits.Replace(message.Replace(sys.DisplayName, "<star>"), "#");

        private static void SampleSystems(ulong seed, GalaxyParameters galaxy, ParallelOptions options, StarTotals stars, int samples)
        {
            var sw = Stopwatch.StartNew();
            long total = stars.Total;
            var gen = new SectorGenerator(seed, galaxy);
            var systems = new SystemGenerator(galaxy);
            var quick = new KspMapper(ScaleProfile.Stock, PoolLimits.Default, appearance: false);
            var full = new KspMapper(ScaleProfile.Stock, PoolLimits.Default);
            var planner = new TripPlanner(TravelSettings.Default, galaxy);
            Vbid home = HomeSystem.Id(seed);
            GalaxyPosition homePos = HomeSystem.Position(galaxy);
            var all = new Acc();
            var gate = new object();

            Parallel.For(0, samples, options, () => new Acc(), (k, _, acc) =>
            {
                var (sector, index, _) = stars.Locate(gen, stars.Position(k, samples));
                StarRecord star = gen.GenerateStar(sector, index);
                StarSystemData sys = systems.Generate(star);
                MaterializeSpec spec = quick.Map(sys);
                Tally(acc, sys, spec);
                if (spec.Issues.Any(i => i.Severity == IssueSeverity.Invalid))
                {
                    // The quick mapping has no surfaces, so the validator cannot tell an ocean slot from a solid one; the
                    // plugin always maps with looks. What matters is whether the full mapping is valid.
                    MaterializeSpec checkedSpec = full.Map(sys);
                    bool bad = checkedSpec.Issues.Any(i => i.Severity == IssueSeverity.Invalid);
                    acc.Add("quick mapping invalid; full mapping " + (bad ? "INVALID (cannot be loaded)" : "valid"));
                    if (bad) Console.WriteLine("  invalid system " + star.Id + ": " + string.Join("; ",
                        checkedSpec.Issues.Where(i => i.Severity == IssueSeverity.Invalid).Select(i => i.Message)));
                }

                // The trip the plugin would plan: a jump from home at UT 0 to this star (TripCheck.DestinationStar).
                try
                {
                    TripStar dest = TripStar.FromSpecs(spec.Bodies[0], GalaxyPosition.Of(star), spec.Bodies, PoolLimits.Default.ProxySphereOfInfluenceM);
                    TripPlan plan = planner.Plan(TravelMode.Jump, home, homePos, dest, 0);
                    if (plan.IsValid) acc.Add("jump ok");
                    foreach (string i in plan.Issues) acc.Add("jump issue: " + Names(i, sys));
                    foreach (string w in plan.Warnings) acc.Add("jump warning: " + Names(w, sys));
                    TripPlan cruise = planner.Plan(TravelMode.Cruise, home, homePos, dest, 0);
                    if (cruise.IsValid) acc.Add("cruise from home at UT 0 ok");
                }
                catch (Exception e)
                {
                    acc.Add("jump exception: " + e.GetType().Name + " " + e.Message);
                }

                if (k % FullMappingEvery == 0) CheckFull(acc, sys, spec, full.Map(sys));
                return acc;
            }, acc =>
            {
                lock (gate) all.Merge(acc);
            });

            Report(all, total, samples, sw.Elapsed.TotalSeconds);
        }

        private static void Tally(Acc acc, StarSystemData sys, MaterializeSpec spec)
        {
            acc.Systems++;
            acc.Add("class " + ClassNames[(int)sys.Star.SpectralClass]);
            acc.Add("star kind " + sys.Primary.Kind);
            acc.Add("companion " + (sys.Companion == null ? "none" : sys.Companion.Layout.ToString()));

            // Generated (real units, before the mapper).
            int genPlanets = sys.Planets.Count, genMoons = 0, genRinged = 0;
            foreach (BodyData p in sys.Planets)
            {
                acc.Add("generated planet " + p.Kind);
                genMoons += p.Moons.Count;
                if (p.Rings != null) genRinged++;
                foreach (BodyData m in p.Moons) acc.Add("generated moon " + m.Kind);
            }
            acc.Sample("generated planets", genPlanets);
            acc.Sample("generated moons", genMoons);
            acc.Sample("generated ringed planets", genRinged);
            acc.Sample("belts (data only, not KSP bodies)", sys.Belts.Count);

            // What KSP gets.
            var noOcean = new HashSet<string>();
            int dropped = 0, poolDrops = 0;
            foreach (MaterializeIssue i in spec.Issues)
            {
                string text = Digits.Replace(i.Message, "#");
                if (i.Severity == IssueSeverity.Dropped)
                {
                    string what = i.Message.Contains("ompanion") ? "companion" : i.Message.StartsWith("Rings", StringComparison.Ordinal) ? "rings"
                        : i.Id.Depth == 1 ? "planet" : "moon";
                    acc.Add("dropped " + what + ": " + text);
                    if (!i.Message.StartsWith("Rings", StringComparison.Ordinal) && !i.Message.Contains("background star")) dropped++;
                    if (i.Message.StartsWith("Body pool has no free", StringComparison.Ordinal)) poolDrops++;
                }
                else if (i.Severity == IssueSeverity.Invalid) acc.Add("INVALID: " + text);
                else if (i.Message.StartsWith("Atmosphere removed", StringComparison.Ordinal)) acc.Add("adjusted: " + text);
                else if (i.Message.Contains("without its ocean"))
                {
                    acc.Add("adjusted: " + text);
                    noOcean.Add(i.Id.ToString());
                }
            }
            if (spec.Issues.Any(i => i.Severity == IssueSeverity.Invalid)) acc.Add("systems with an invalid mapping");
            if (poolDrops > 0) acc.Add("systems that lose bodies to pool limits");
            if (dropped > 0) acc.Add("systems that lose bodies (any reason)");

            int planets = 0, moons = 0, giants = 0, landable = 0, atm = 0, landableAtm = 0, oxygen = 0, oceans = 0, companion = 0;
            foreach (KspBodySpec b in spec.Bodies)
            {
                if (b.Role == KspBodyRole.CompanionStar) companion++;
                if (b.Role != KspBodyRole.Planet && b.Role != KspBodyRole.Moon) continue;
                bool planet = b.Role == KspBodyRole.Planet;
                if (planet) planets++;
                else moons++;
                acc.Add((planet ? "mapped planet " : "mapped moon ") + b.BodyKind);
                if (!b.HasSolidSurface) giants++;
                else landable++;
                if (b.Atmosphere != null)
                {
                    atm++;
                    if (b.HasSolidSurface) landableAtm++;
                    if (b.Atmosphere.ContainsOxygen) oxygen++;
                    acc.Add((planet ? "mapped planet with air " : "mapped moon with air ") + b.BodyKind);
                }
                if (planet && b.BodyKind == BodyKind.Ocean && !noOcean.Contains(b.Id.ToString())) oceans++;
            }
            int bodies = planets + moons;
            acc.BodiesHistogram[Math.Min(bodies, acc.BodiesHistogram.Length - 1)]++;
            foreach (string group in new[] { "class " + ClassNames[(int)sys.Star.SpectralClass], "star kind " + sys.Primary.Kind })
            {
                acc.Add("per-group sum: bodies, " + group, bodies);
                acc.Add("per-group sum: landable, " + group, landable);
                acc.Add("per-group sum: landable with air, " + group, landableAtm);
            }
            if (landable > 0) acc.Add("systems with a landable body");
            if (landableAtm > 0) acc.Add("systems with a landable body with an atmosphere");
            if (bodies == 0) acc.Add("systems with no planets in KSP");
            acc.Sample("visitable bodies (planets + moons)", bodies);
            acc.Sample("planets", planets);
            acc.Sample("moons", moons);
            acc.Sample("giants (no surface)", giants);
            acc.Sample("landable (solid surface)", landable);
            acc.Sample("with an atmosphere", atm);
            acc.Sample("landable with an atmosphere", landableAtm);
            acc.Sample("oxygen atmosphere (jets work)", oxygen);
            acc.Sample("ocean worlds shown with their ocean", oceans);
            acc.Sample("companion star body", companion);
            acc.Sample("bodies lost in mapping", genPlanets + genMoons - bodies);
            acc.Sample("of which to pool limits", poolDrops);
        }

        /// <summary>The quick mapping (no looks) must keep exactly the bodies the full one keeps; also counts rings and oceans shown.</summary>
        private static void CheckFull(Acc acc, StarSystemData sys, MaterializeSpec quick, MaterializeSpec full)
        {
            acc.Add("full mappings checked");
            bool same = quick.Bodies.Count == full.Bodies.Count;
            for (int i = 0; same && i < quick.Bodies.Count; i++)
                same = quick.Bodies[i].Id.Equals(full.Bodies[i].Id) && quick.Bodies[i].Role == full.Bodies[i].Role
                       && (quick.Bodies[i].Atmosphere == null) == (full.Bodies[i].Atmosphere == null);
            if (!same) acc.Add("full mapping differs from quick mapping");
            if (full.Issues.Any(i => i.Severity == IssueSeverity.Invalid)) acc.Add("full mapping invalid");
            foreach (KspBodySpec b in full.Bodies)
            {
                if (b.Role != KspBodyRole.Planet && b.Role != KspBodyRole.Moon) continue;
                if (b.Appearance?.Ring != null) acc.Add("full: planets shown with rings");
                if (b.Appearance?.Surface?.HasOcean == true) acc.Add("full: bodies shown with an ocean");
                if (b.Role == KspBodyRole.Planet && b.BodyKind == BodyKind.Ocean) acc.Add("full: ocean-kind planets");
                if (b.HasSolidSurface && b.Appearance?.Surface == null) acc.Add("full: solid body without a surface");
            }
            foreach (MaterializeIssue i in full.Issues)
                if (i.Severity == IssueSeverity.Dropped && i.Message.StartsWith("Rings", StringComparison.Ordinal))
                    acc.Add("full: " + Digits.Replace(i.Message, "#"));
        }

        private static void Report(Acc a, long totalStars, int samples, double seconds)
        {
            double n = a.Systems;
            Console.WriteLine();
            Console.WriteLine(string.Format(Inv, "== 2. Sampled systems: {0:N0} (systematic, every star equally likely; {1:0} s), mapped with ScaleProfile.Stock and PoolLimits.Default ==",
                a.Systems, seconds));
            Console.WriteLine("per system (mean ± standard error) and galaxy total (× " + totalStars.ToString("N0", Inv) + " systems, ± 2 SE):");
            foreach (string key in new[]
                     {
                         "visitable bodies (planets + moons)", "planets", "moons", "giants (no surface)", "landable (solid surface)",
                         "with an atmosphere", "landable with an atmosphere", "oxygen atmosphere (jets work)", "ocean worlds shown with their ocean",
                         "companion star body", "generated planets", "generated moons", "bodies lost in mapping", "of which to pool limits",
                         "generated ringed planets", "belts (data only, not KSP bodies)",
                     })
            {
                var (mean, se) = a.Stat(key);
                Console.WriteLine(string.Format(Inv, "  {0,-40} {1,9:0.00000} ± {2:0.00000}   total {3,22:N0} ± {4:N0}", key, mean, se,
                    mean * totalStars, 2 * se * totalStars));
            }

            Console.WriteLine("counts in the sample (share of sampled systems, or per system for bodies):");
            foreach (var kv in a.Count.Where(k => !k.Key.StartsWith("per-group", StringComparison.Ordinal)).OrderBy(k => k.Key, StringComparer.Ordinal))
                Console.WriteLine(string.Format(Inv, "  {0,-110} {1,10:N0}  {2,9:0.0000}{3}", kv.Key, kv.Value, kv.Value / n * (IsBodyKey(kv.Key) ? 1 : 100),
                    IsBodyKey(kv.Key) ? " /sys" : " %"));

            Console.WriteLine("per system of each group (mean): sampled systems, visitable bodies, landable, landable with an atmosphere");
            foreach (string group in ClassNames.Select(c => "class " + c).Concat(Enum.GetNames(typeof(StarKind)).Select(k => "star kind " + k)))
            {
                long m = a.Get(group);
                if (m == 0) continue;
                Console.WriteLine(string.Format(Inv, "  {0,-24} {1,10:N0}  {2,8:0.000}  {3,8:0.000}  {4,8:0.000}", group, m,
                    (double)a.Get("per-group sum: bodies, " + group) / m, (double)a.Get("per-group sum: landable, " + group) / m,
                    (double)a.Get("per-group sum: landable with air, " + group) / m));
            }

            Console.Write("visitable bodies per system (histogram):");
            for (int i = 0; i < a.BodiesHistogram.Length; i++)
                if (a.BodiesHistogram[i] > 0) Console.Write(string.Format(Inv, " {0}:{1:0.###}%", i == a.BodiesHistogram.Length - 1 ? i + "+" : i.ToString(Inv), 100.0 * a.BodiesHistogram[i] / n));
            Console.WriteLine();
        }

        private static bool IsBodyKey(string key) =>
            key.StartsWith("generated ", StringComparison.Ordinal) || key.StartsWith("mapped ", StringComparison.Ordinal) ||
            key.StartsWith("dropped", StringComparison.Ordinal) || key.StartsWith("adjusted:", StringComparison.Ordinal) ||
            key.StartsWith("full: planets", StringComparison.Ordinal) || key.StartsWith("full: bodies", StringComparison.Ordinal) ||
            key.StartsWith("full: ocean", StringComparison.Ordinal) || key.StartsWith("full: Rings", StringComparison.Ordinal);

        // ------------------------------------------------------------------ 2b. stars too big to arrive at

        private sealed class SweepLocal
        {
            public double Weight, GiantWeight;
            public long Stars, Giants;
            public double[] BlockedWeight = Array.Empty<double>();
            public long[] Blocked = Array.Empty<long>();
        }

        /// <summary>
        /// The planner refuses a destination whose star is so big that <see cref="TravelSettings.MinPeriapsisStarRadii"/> star
        /// radii reach past half the entry radius ("The entry radius is too close to … for a safe arrival"). Only giants are
        /// that big, about one star in a thousand, so this sweep looks at far more stars than the main sample: runs of
        /// <c>RunLength</c> stars (wrapping inside the sector) at evenly spaced positions, each star weighted by
        /// RunLength / min(sector stars, RunLength) so sparse sectors count in full. Stars below class G never become giants
        /// (main-sequence life 10 Gyr · M^−2.5 is over 12 Gyr, the oldest age), so only G and up are generated.
        /// </summary>
        private static void ArrivalSweep(ulong seed, GalaxyParameters galaxy, ParallelOptions options, StarTotals stars, int runs)
        {
            const int RunLength = 100;
            var sw = Stopwatch.StartNew();
            var gen = new SectorGenerator(seed, galaxy);
            var systems = new SystemGenerator(galaxy);
            var quick = new KspMapper(ScaleProfile.Stock, PoolLimits.Default, appearance: false);
            var settings = new (string Name, TravelSettings S)[]
            {
                ("default settings (entry radius 5e11 m)", TravelSettings.Default),
                ("O10 recommendation (entry radius 2e11 m)", new TravelSettings(entryRadiusM: 2e11)),
            };
            var planners = settings.Select(s => new TripPlanner(s.S, galaxy)).ToArray();
            Vbid home = HomeSystem.Id(seed);
            GalaxyPosition homePos = HomeSystem.Position(galaxy);
            var all = new SweepLocal { BlockedWeight = new double[settings.Length], Blocked = new long[settings.Length] };
            var gate = new object();

            Parallel.For(0, runs, options,
                () => new SweepLocal { BlockedWeight = new double[settings.Length], Blocked = new long[settings.Length] }, (k, _, loc) =>
                {
                    var (sector, index, n) = stars.Locate(gen, stars.Position(k, runs));
                    int take = Math.Min(n, RunLength);
                    double w = (double)RunLength / take;
                    for (int j = 0; j < take; j++)
                    {
                        StarRecord star = gen.GenerateStar(sector, (index + j) % n);
                        loc.Stars++;
                        loc.Weight += w;
                        if (star.SpectralClass < SpectralClass.G) continue;
                        StarSystemData sys = systems.Generate(star);
                        if (sys.Primary.Kind != StarKind.Giant) continue;
                        loc.Giants++;
                        loc.GiantWeight += w;
                        MaterializeSpec spec = quick.Map(sys);
                        TripStar dest = TripStar.FromSpecs(spec.Bodies[0], GalaxyPosition.Of(star), spec.Bodies, PoolLimits.Default.ProxySphereOfInfluenceM);
                        for (int s = 0; s < planners.Length; s++)
                            if (!planners[s].Plan(TravelMode.Jump, home, homePos, dest, 0).IsValid)
                            {
                                loc.Blocked[s]++;
                                loc.BlockedWeight[s] += w;
                            }
                    }
                    return loc;
                }, loc =>
                {
                    lock (gate)
                    {
                        all.Weight += loc.Weight;
                        all.GiantWeight += loc.GiantWeight;
                        all.Stars += loc.Stars;
                        all.Giants += loc.Giants;
                        for (int s = 0; s < settings.Length; s++)
                        {
                            all.Blocked[s] += loc.Blocked[s];
                            all.BlockedWeight[s] += loc.BlockedWeight[s];
                        }
                    }
                });

            Console.WriteLine();
            Console.WriteLine(string.Format(Inv, "== 2b. Arrival sweep: {0:N0} stars in {1:N0} runs of up to {2}; {3:N0} giants; {4:0} s ==",
                all.Stars, runs, RunLength, all.Giants, sw.Elapsed.TotalSeconds));
            Console.WriteLine(string.Format(Inv, "  giants: {0:0.0000}% of stars, about {1:N0} in the galaxy", 100 * all.GiantWeight / all.Weight,
                all.GiantWeight / all.Weight * stars.Total));
            for (int s = 0; s < settings.Length; s++)
            {
                double share = all.BlockedWeight[s] / all.Weight;
                double rel = all.Blocked[s] > 0 ? 1 / Math.Sqrt(all.Blocked[s]) : 1;
                Console.WriteLine(string.Format(Inv, "  jump refused, star too big for the entry radius, {0}: {1:N0} sampled, {2:0.000000}% of stars, " +
                                                     "about {3:N0} ± {4:N0} systems (Poisson, 1 SE)", settings[s].Name, all.Blocked[s], 100 * share,
                    share * stars.Total, share * stars.Total * rel));
            }
        }

        // ------------------------------------------------------------------ 3. cruise reach from home

        private static void Reach(ulong seed, GalaxyParameters galaxy, ParallelOptions options)
        {
            var sw = Stopwatch.StartNew();
            TravelSettings t = TravelSettings.Default;
            double lyPerSecond = t.CruiseSpeedMps / (t.InterstellarDistanceScale * Units.LightYear);
            var radii = new (string Name, double Ly)[]
            {
                ("one cruise, MaxTripDurationS 1e10 s (owner recommendation O8)", 1e10 * lyPerSecond),
                ("one cruise, MaxTripDurationS " + t.MaxTripDurationS.ToString("0e0", Inv) + " s (default)", t.MaxTripDurationS * lyPerSecond),
                ("all cruises from UT 0 up to MaxUniversalTimeS " + t.MaxUniversalTimeS.ToString("0e0", Inv) + " s", t.MaxUniversalTimeS * lyPerSecond),
            };
            var gen = new SectorGenerator(seed, galaxy);
            GalaxyPosition home = HomeSystem.Position(galaxy);
            double size = galaxy.SectorSizeLy;
            double maxR = radii.Max(r => r.Ly);
            long span = (long)Math.Ceiling(maxR / size) + 1;
            var counts = new long[radii.Length];
            var gate = new object();

            Parallel.For(-span, span + 1, options, () => new long[radii.Length], (dx, _, loc) =>
            {
                for (long dy = -span; dy <= span; dy++)
                    for (long dz = -span; dz <= span; dz++)
                    {
                        var s = new SectorCoord(home.Sector.X + dx, home.Sector.Y + dy, home.Sector.Z + dz);
                        // Box of this sector relative to home, in light-years.
                        double x0 = dx * size - home.LocalXLy, y0 = dy * size - home.LocalYLy, z0 = dz * size - home.LocalZLy;
                        double near = Sq(Gap(x0, size)) + Sq(Gap(y0, size)) + Sq(Gap(z0, size));
                        double far = Sq(Math.Max(Math.Abs(x0), Math.Abs(x0 + size))) + Sq(Math.Max(Math.Abs(y0), Math.Abs(y0 + size))) +
                                     Sq(Math.Max(Math.Abs(z0), Math.Abs(z0 + size)));
                        if (near > maxR * maxR) continue;
                        int n = gen.StarCount(s);
                        if (n == 0) continue;
                        List<double>? d2 = null;
                        for (int r = 0; r < radii.Length; r++)
                        {
                            double rr = radii[r].Ly * radii[r].Ly;
                            if (far <= rr) loc[r] += n;
                            else if (near <= rr)
                            {
                                if (d2 == null)
                                {
                                    d2 = new List<double>(n);
                                    for (int i = 0; i < n; i++)
                                    {
                                        double dist = home.DistanceLy(GalaxyPosition.Of(gen.GenerateStar(s, i)), galaxy);
                                        d2.Add(dist * dist);
                                    }
                                }
                                foreach (double v in d2)
                                    if (v <= rr) loc[r]++;
                            }
                        }
                    }
                return loc;
            }, loc =>
            {
                lock (gate)
                    for (int r = 0; r < radii.Length; r++) counts[r] += loc[r];
            });

            Console.WriteLine();
            Console.WriteLine(string.Format(Inv, "== 3. Cruise reach from home (Kerbol at the centre of sector {0}); cruise {1} c, {2:0.###} KSP years per ly; jumps: range {3}, {4:0} s each; {5:0} s ==",
                HomeSystem.Sector, t.CruiseSpeedFractionOfC, 1 / lyPerSecond / TravelSettings.KspYearS, t.JumpMaxRangeLy, t.JumpDurationS, sw.Elapsed.TotalSeconds));
            for (int r = 0; r < radii.Length; r++)
                Console.WriteLine(string.Format(Inv, "  within {0,8:0.0} ly: {1,16:N0} stars   ({2})", radii[r].Ly, counts[r], radii[r].Name));
            Console.WriteLine(string.Format(Inv, "  jumps from UT 0 until MaxUniversalTimeS: {0:N0}", Math.Floor(t.MaxUniversalTimeS / t.JumpDurationS)));
        }

        private static double Gap(double lo, double size) => lo > 0 ? lo : lo + size < 0 ? -(lo + size) : 0;

        private static double Sq(double v) => v * v;
    }
}
