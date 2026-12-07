// P3 research tool: body-count distributions of generated systems after KSP mapping with unlimited pool limits,
// and coverage of candidate pool layouts. Findings: docs/research/17-p3-pool-size.md.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Systems;

internal static class Program
{
    // ---- archetypes (hypothesis; grouping by the stock template a slot would be cloned from) ----
    internal const int STAR = 0, COMP = 1, GIANT = 2, ATM = 3, OCEAN = 4, AIRLESS = 5, ICY = 6, NARCH = 7;
    internal static readonly string[] ArchName = { "Star", "Companion", "Giant", "SolidAtm", "Ocean", "Airless", "IcyAirless" };

    internal sealed class Sys
    {
        public SpectralClass Cls;
        public StarKind PrimaryKind;
        public CompanionLayout? Comp;
        public bool CompBody;
        public int GenPlanets, GenMoons;
        public int Planets, Moons, Stars, Total;
        public List<int> MoonsPerPlanet = new();
        public int[] Kind = new int[10];
        public int[] Arch = new int[NARCH];
        public int[] ArchPlanet = new int[NARCH];
        public int[] ArchMoon = new int[NARCH];
        public int NonPoolDrops;
        public int SolidPlanets, SolidMoons;
        public int GiantPlanets, OceanPlanets;
        public List<int> GiantMoons = new(), SolidPlanetMoons = new();
        public int DropPlanet, DropMoon, DropCompanion;
    }

    internal sealed class KindStat
    {
        public long N, Atm, Ocean, Solid, Oxygen, AsPlanet, AsMoon, AtmPlanet, AtmMoon;
    }

    private static readonly Dictionary<BodyKind, KindStat> kindStats = new();
    private static readonly Dictionary<string, long> dropReasons = new();

    private static int Arch(KspBodySpec b)
    {
        if (b.Role == KspBodyRole.Star) return STAR;
        if (b.Role == KspBodyRole.CompanionStar) return COMP;
        BodyKind k = b.BodyKind!.Value;
        if (!b.HasSolidSurface) return GIANT;
        if (k == BodyKind.Ocean) return OCEAN;
        if (b.Atmosphere != null) return ATM;
        if (k == BodyKind.Ice || k == BodyKind.IcyMoon) return ICY;
        return AIRLESS;
    }

    private static Sys Measure(StarSystemData sys, MaterializeSpec spec, bool collectKinds)
    {
        var s = new Sys
        {
            Cls = sys.Star.SpectralClass,
            PrimaryKind = sys.Primary.Kind,
            Comp = sys.Companion?.Layout,
            GenPlanets = sys.Planets.Count,
            GenMoons = sys.Planets.Sum(p => p.Moons.Count),
        };
        var moonsOf = new Dictionary<string, int>();
        foreach (KspBodySpec b in spec.Bodies)
        {
            int a = Arch(b);
            s.Arch[a]++;
            switch (b.Role)
            {
                case KspBodyRole.Star: s.Stars++; break;
                case KspBodyRole.CompanionStar: s.Stars++; s.CompBody = true; break;
                case KspBodyRole.Planet:
                    s.Planets++; s.ArchPlanet[a]++;
                    moonsOf[b.Id.ToString()] = 0;
                    if (b.HasSolidSurface) s.SolidPlanets++;
                    break;
                case KspBodyRole.Moon:
                    s.Moons++; s.ArchMoon[a]++;
                    moonsOf[b.Parent!.ToString()] = moonsOf.TryGetValue(b.Parent!.ToString(), out int c) ? c + 1 : 1;
                    if (b.HasSolidSurface) s.SolidMoons++;
                    break;
            }
            if (b.BodyKind is BodyKind k)
            {
                s.Kind[(int)k]++;
                if (collectKinds)
                {
                    if (!kindStats.TryGetValue(k, out KindStat? ks)) kindStats[k] = ks = new KindStat();
                    ks.N++;
                    if (b.Atmosphere != null) ks.Atm++;
                    if (k == BodyKind.Ocean) ks.Ocean++;
                    if (b.HasSolidSurface) ks.Solid++;
                    if (b.Atmosphere?.ContainsOxygen == true) ks.Oxygen++;
                    if (b.Role == KspBodyRole.Planet) { ks.AsPlanet++; if (b.Atmosphere != null) ks.AtmPlanet++; }
                    if (b.Role == KspBodyRole.Moon) { ks.AsMoon++; if (b.Atmosphere != null) ks.AtmMoon++; }
                }
            }
        }
        s.MoonsPerPlanet.AddRange(moonsOf.Values);
        foreach (KspBodySpec b in spec.Bodies)
        {
            if (b.Role != KspBodyRole.Planet) continue;
            int m = moonsOf[b.Id.ToString()];
            if (!b.HasSolidSurface) { s.GiantPlanets++; s.GiantMoons.Add(m); }
            else { s.SolidPlanetMoons.Add(m); if (b.BodyKind == BodyKind.Ocean) s.OceanPlanets++; }
        }
        s.GiantMoons.Sort((a, b) => b.CompareTo(a));
        s.SolidPlanetMoons.Sort((a, b) => b.CompareTo(a));
        s.Total = s.Stars + s.Planets + s.Moons;
        foreach (MaterializeIssue i in spec.Issues)
        {
            if (i.Severity != IssueSeverity.Dropped) continue;
            s.NonPoolDrops++;
            if (i.Message.StartsWith("Companion")) s.DropCompanion++;
            else if (i.Id.Depth >= 2) s.DropMoon++;
            else s.DropPlanet++;
            if (collectKinds)
            {
                string key = Regex.Replace(i.Message, @"[0-9.]+", "#");
                dropReasons[key] = dropReasons.TryGetValue(key, out long n) ? n + 1 : 1;
            }
        }
        return s;
    }

    // ---- sampling ----
    private static readonly PoolLimits Unlimited = new PoolLimits(maxGiantPlanets: 100_000, maxSolidPlanets: 100_000, maxOceanPlanets: 100_000,
        maxMoons: 100_000, maxCompanions: 1);
    // Counts only: surfaces and looks do not change which bodies fit, and cost 10× the mapping.

    private static double Laplace(Random r, double h) => (r.NextDouble() < 0.5 ? -1 : 1) * -h * Math.Log(1 - r.NextDouble());

    private static List<Sys> Sample(string mode, ulong seed, int density, int n, Func<Sys, bool>? accept, bool collectKinds, int rngSeed)
    {
        var p = new GalaxyParameters(densityPerMille: density);
        var sectors = new SectorGenerator(seed, p);
        var systems = new SystemGenerator(p);
        var mapper = new KspMapper(ScaleProfile.Stock, Unlimited, appearance: false);
        var rng = new Random(rngSeed);
        var list = new List<Sys>(n);
        long tries = 0;
        while (list.Count < n)
        {
            if (++tries > 50L * n + 1_000_000) throw new Exception("sampling stuck: " + mode);
            double x, y, z;
            switch (mode)
            {
                case "pop":
                {
                    // Exponential disc: area-weighted radius ~ Gamma(2, L); height ~ Laplace(H).
                    double r = -p.DiscScaleLengthLy * (Math.Log(1 - rng.NextDouble()) + Math.Log(1 - rng.NextDouble()));
                    if (r > p.MaxRadiusLy) continue;
                    double th = rng.NextDouble() * 2 * Math.PI;
                    x = r * Math.Cos(th); y = r * Math.Sin(th); z = Laplace(rng, p.DiscScaleHeightLy);
                    break;
                }
                case "home":
                {
                    double r = 26_500 + rng.NextDouble() * 2_000; // ~8.3 kpc ring (TestSystems scans sectors 417..448)
                    double th = rng.NextDouble() * 2 * Math.PI;
                    x = r * Math.Cos(th); y = r * Math.Sin(th); z = Laplace(rng, p.DiscScaleHeightLy);
                    break;
                }
                case "inner":
                {
                    double r = 2_000 + rng.NextDouble() * 4_000; // metal-rich inner disc: most giant planets
                    double th = rng.NextDouble() * 2 * Math.PI;
                    x = r * Math.Cos(th); y = r * Math.Sin(th); z = Laplace(rng, 300);
                    break;
                }
                default: throw new ArgumentException(mode);
            }
            var sc = new SectorCoord((long)Math.Floor(x / p.SectorSizeLy), (long)Math.Floor(y / p.SectorSizeLy), (long)Math.Floor(z / p.SectorSizeLy));
            int count = sectors.StarCount(sc);
            if (count <= 0) continue;
            StarRecord star = sectors.GenerateStar(sc, rng.Next(count));
            StarSystemData sys = systems.Generate(star);
            MaterializeSpec spec = mapper.Map(sys);
            Sys s = Measure(sys, spec, false);
            if (accept != null && !accept(s)) continue;
            if (collectKinds) Measure(sys, spec, true);
            list.Add(s);
        }
        return list;
    }

    // ---- stats helpers ----
    private static string Dist(IEnumerable<int> values)
    {
        int[] v = values.ToArray();
        Array.Sort(v);
        if (v.Length == 0) return "| - | - | - | - | - | - | - |";
        double mean = v.Average();
        int P(double q) => v[Math.Max(0, (int)Math.Ceiling(q * v.Length) - 1)];
        return string.Format(CultureInfo.InvariantCulture, "| {0:0.00} | {1} | {2} | {3} | {4} | {5} | {6} |",
            mean, P(0.5), P(0.9), P(0.95), P(0.99), P(0.999), v[^1]);
    }

    private const string DistHead = "| mean | p50 | p90 | p95 | p99 | p99.9 | max |";

    private static void PrintDistTable(string title, List<Sys> s)
    {
        Console.WriteLine();
        Console.WriteLine("### " + title + " (n = " + s.Count + ")");
        Console.WriteLine("| quantity " + DistHead);
        Console.WriteLine("|---|---|---|---|---|---|---|---|");
        Console.WriteLine("| stars (body slots: primary + orbiting companion) " + Dist(s.Select(x => x.Stars)));
        Console.WriteLine("| planets (mapped) " + Dist(s.Select(x => x.Planets)));
        Console.WriteLine("| moons per planet (all mapped planets) " + Dist(s.SelectMany(x => x.MoonsPerPlanet)));
        Console.WriteLine("| max moons on one planet " + Dist(s.Where(x => x.Planets > 0).Select(x => x.MoonsPerPlanet.Max())));
        Console.WriteLine("| moons per system " + Dist(s.Select(x => x.Moons)));
        Console.WriteLine("| total bodies (stars+planets+moons) " + Dist(s.Select(x => x.Total)));
        Console.WriteLine("| non-star bodies " + Dist(s.Select(x => x.Planets + x.Moons)));
        Console.WriteLine("| solid bodies (planets+moons) " + Dist(s.Select(x => x.SolidPlanets + x.SolidMoons)));
        Console.WriteLine("| generator planets (before mapping) " + Dist(s.Select(x => x.GenPlanets)));
        Console.WriteLine("| generator moons (before mapping) " + Dist(s.Select(x => x.GenMoons)));
        Console.WriteLine("| bodies dropped by mapper (non-pool reasons) " + Dist(s.Select(x => x.NonPoolDrops)));
        foreach (BodyKind k in Enum.GetValues<BodyKind>())
            Console.WriteLine("| kind " + k + " " + Dist(s.Select(x => x.Kind[(int)k])) );
        for (int a = 0; a < NARCH; a++)
            Console.WriteLine("| archetype " + ArchName[a] + " " + Dist(s.Select(x => x.Arch[a])));
        for (int a = 2; a < NARCH; a++)
            Console.WriteLine("| archetype " + ArchName[a] + " as planet " + Dist(s.Select(x => x.ArchPlanet[a])));
        for (int a = 3; a < NARCH; a++)
            Console.WriteLine("| archetype " + ArchName[a] + " as moon " + Dist(s.Select(x => x.ArchMoon[a])));
    }

    private static void PrintMix(string title, List<Sys> s)
    {
        Console.WriteLine();
        Console.WriteLine("### Mix: " + title + " (n = " + s.Count + ")");
        foreach (var g in s.GroupBy(x => x.Cls).OrderBy(g => g.Key))
            Console.WriteLine("- class " + g.Key + ": " + Pct(g.Count(), s.Count) + ", mean bodies " + g.Average(x => x.Total).ToString("0.0", CultureInfo.InvariantCulture) +
                              ", p99 bodies " + Pctl(g.Select(x => x.Total), 0.99) + ", max " + g.Max(x => x.Total));
        foreach (var g in s.GroupBy(x => x.PrimaryKind).OrderBy(g => g.Key))
            Console.WriteLine("- primary " + g.Key + ": " + Pct(g.Count(), s.Count));
        Console.WriteLine("- companion none: " + Pct(s.Count(x => x.Comp == null), s.Count) +
                          ", contact (visual only): " + Pct(s.Count(x => x.Comp == CompanionLayout.Contact), s.Count) +
                          ", orbiting: " + Pct(s.Count(x => x.Comp == CompanionLayout.Orbiting), s.Count) +
                          " (of which a body after mapping: " + Pct(s.Count(x => x.CompBody), s.Count) + " of all systems)" +
                          ", wide (not materialized): " + Pct(s.Count(x => x.Comp == CompanionLayout.Wide), s.Count));
        Console.WriteLine("- systems with 0 mapped planets: " + Pct(s.Count(x => x.Planets == 0), s.Count));
    }

    private static int Pctl(IEnumerable<int> values, double q)
    {
        int[] v = values.ToArray();
        Array.Sort(v);
        return v.Length == 0 ? 0 : v[Math.Max(0, (int)Math.Ceiling(q * v.Length) - 1)];
    }

    private static string Pct(long a, long b) => (b == 0 ? 0 : 100.0 * a / b).ToString("0.00", CultureInfo.InvariantCulture) + " %";

    // ---- coverage ----
    internal sealed class Layout
    {
        public string Name = "";
        public int[] Slots = new int[NARCH];
        public int Total => Slots.Sum();
    }

    /// <summary>Returns dropped bodies per archetype and the number of ocean bodies degraded into a SolidAtm slot.</summary>
    private static (int[] dropped, int degraded) Fit(Sys s, Layout l, bool substitute)
    {
        var drop = new int[NARCH];
        var need = (int[])s.Arch.Clone();
        var free = (int[])l.Slots.Clone();
        int Take(int body, int slot)
        {
            int t = Math.Min(need[body], free[slot]);
            need[body] -= t; free[slot] -= t;
            return t;
        }
        for (int a = 0; a < NARCH; a++) Take(a, a);
        int degraded = 0;
        if (substitute)
        {
            // Solid bodies can use any solid slot whose template is a superset: atmosphere is a toggle on SolidAtm slots
            // (AFG kept and switched), icy and airless only differ by texture; ocean slots take anything solid if the
            // ocean can be switched off (UNVERIFIED). Giants and stars never substitute.
            Take(AIRLESS, ICY); Take(ICY, AIRLESS);
            Take(ATM, OCEAN);
            Take(AIRLESS, ATM); Take(ICY, ATM);
            Take(AIRLESS, OCEAN); Take(ICY, OCEAN);
            degraded = Take(OCEAN, ATM); // ocean world shown without its ocean
        }
        for (int a = 0; a < NARCH; a++) drop[a] = need[a];
        return (drop, degraded);
    }

    private static void PrintCoverage(string title, List<Sys> s, IEnumerable<Layout> layouts)
    {
        Console.WriteLine();
        Console.WriteLine("### Coverage: " + title + " (n = " + s.Count + ")");
        Console.WriteLine("| layout | slots | fit strict | fit w/ substitution | ocean degraded | mean dropped/system (sub) | p99 dropped among misfits (sub) | dropped by archetype (sub, % of all bodies of that archetype) |");
        Console.WriteLine("|---|---|---|---|---|---|---|---|");
        foreach (Layout l in layouts)
        {
            int strictFit = 0, subFit = 0, degradedSys = 0;
            long[] dropA = new long[NARCH];
            long[] totA = new long[NARCH];
            var misfitDrops = new List<int>();
            long dropTotal = 0;
            foreach (Sys x in s)
            {
                var (d1, _) = Fit(x, l, false);
                if (d1.Sum() == 0) strictFit++;
                var (d2, deg) = Fit(x, l, true);
                int sum = d2.Sum();
                if (sum == 0) subFit++; else misfitDrops.Add(sum);
                if (deg > 0) degradedSys++;
                dropTotal += sum;
                for (int a = 0; a < NARCH; a++) { dropA[a] += d2[a]; totA[a] += x.Arch[a]; }
            }
            var sb = new StringBuilder();
            for (int a = 1; a < NARCH; a++)
                if (dropA[a] > 0) sb.Append(ArchName[a]).Append(' ').Append((100.0 * dropA[a] / Math.Max(1, totA[a])).ToString("0.000", CultureInfo.InvariantCulture)).Append("%; ");
            Console.WriteLine("| " + l.Name + " " + string.Join("/", l.Slots.Skip(1)) + " | " + l.Total + " | " + Pct(strictFit, s.Count) + " | " + Pct(subFit, s.Count) + " | " +
                              Pct(degradedSys, s.Count) + " | " + ((double)dropTotal / s.Count).ToString("0.0000", CultureInfo.InvariantCulture) + " | " +
                              (misfitDrops.Count > 0 ? Pctl(misfitDrops, 0.99).ToString(CultureInfo.InvariantCulture) : "-") + " | " + sb + " |");
        }
    }

    /// <summary>Fixed-role variant: separate planet and moon slot pools (moons re-parent among moon slots only).</summary>
    private static void PrintRoleSplit(string title, List<Sys> s, int[][] planetSlots, int[][] moonSlots)
    {
        Console.WriteLine();
        Console.WriteLine("### Fixed-role coverage: " + title);
        Console.WriteLine("| planet slots G/Atm/Ocean/Airless/Icy | moon slots Atm/Airless/Icy | total | fit (substitution within role) |");
        Console.WriteLine("|---|---|---|---|");
        for (int i = 0; i < planetSlots.Length; i++)
        {
            var pl = new Layout(); var ml = new Layout();
            pl.Slots[GIANT] = planetSlots[i][0]; pl.Slots[ATM] = planetSlots[i][1]; pl.Slots[OCEAN] = planetSlots[i][2]; pl.Slots[AIRLESS] = planetSlots[i][3]; pl.Slots[ICY] = planetSlots[i][4];
            ml.Slots[ATM] = moonSlots[i][0]; ml.Slots[AIRLESS] = moonSlots[i][1]; ml.Slots[ICY] = moonSlots[i][2];
            int fit = 0;
            foreach (Sys x in s)
            {
                var ps = new Sys(); Array.Copy(x.ArchPlanet, ps.Arch, NARCH);
                var ms = new Sys(); Array.Copy(x.ArchMoon, ms.Arch, NARCH);
                if (Fit(ps, pl, true).dropped.Sum() == 0 && Fit(ms, ml, true).dropped.Sum() == 0) fit++;
            }
            Console.WriteLine("| " + string.Join("/", planetSlots[i]) + " | " + string.Join("/", moonSlots[i]) + " | " +
                              (planetSlots[i].Sum() + moonSlots[i].Sum() + 2) + " | " + Pct(fit, s.Count) + " |");
        }
    }

    private static Layout L(string name, int comp, int giant, int atm, int ocean, int airless, int icy)
    {
        var l = new Layout { Name = name };
        l.Slots[STAR] = 1; l.Slots[COMP] = comp; l.Slots[GIANT] = giant; l.Slots[ATM] = atm; l.Slots[OCEAN] = ocean; l.Slots[AIRLESS] = airless; l.Slots[ICY] = icy;
        return l;
    }


    // ---- layout families ----
    /// <summary>V1: role-agnostic solid slots (planet or moon, parent set at re-skin). Returns (fits, oceanDegraded, droppedBodies, droppedPlanets).</summary>
    private static (bool fit, bool degraded, int dropped, int droppedPlanets) FitV1(Sys x, int g, int sSolid, int o, bool oceanToggle)
    {
        int ocean = x.Arch[OCEAN];
        int solid = x.Arch[ATM] + x.Arch[AIRLESS] + x.Arch[ICY];
        int dropG = Math.Max(0, x.Arch[GIANT] - g);
        int oceanInO = Math.Min(ocean, o);
        int oceanLeft = ocean - oceanInO;
        int freeO = o - oceanInO;
        int capS = sSolid + (oceanToggle ? freeO : 0);
        int need = solid + oceanLeft; // overflow ocean worlds shown without ocean in a solid slot
        int dropS = Math.Max(0, need - capS);
        int solidPlanets = x.SolidPlanets - Math.Min(ocean, o);
        int dropP = dropG + Math.Max(0, solidPlanets - capS);
        int drop = dropG + dropS;
        return (drop == 0, oceanLeft > 0 && need <= capS, drop, dropP);
    }

    /// <summary>V2: planet slots (giant / solid / ocean) then moon slots; moons re-parent to any planet slot.</summary>
    private static (bool fit, int dropped) FitV2(Sys x, int g, int p, int o, int m, bool oceanToggle)
    {
        int solidPlanets = x.SolidPlanets - x.OceanPlanets;
        int oceanIn = Math.Min(x.OceanPlanets, o);
        int oceanLeft = x.OceanPlanets - oceanIn;
        int capP = p + (oceanToggle ? o - oceanIn : 0);
        int drop = Math.Max(0, x.GiantPlanets - g) + Math.Max(0, solidPlanets + oceanLeft - capP) + Math.Max(0, x.Moons - m);
        return (drop == 0, drop);
    }

    /// <summary>V3: today's SkinApplier rule: each planet slot owns a fixed set of moon slots.</summary>
    private static bool FitV3(Sys x, int[] giantCaps, int[] solidCaps)
    {
        if (x.GiantMoons.Count > giantCaps.Length || x.SolidPlanetMoons.Count > solidCaps.Length) return false;
        for (int i = 0; i < x.GiantMoons.Count; i++) if (x.GiantMoons[i] > giantCaps[i]) return false;
        for (int i = 0; i < x.SolidPlanetMoons.Count; i++) if (x.SolidPlanetMoons[i] > solidCaps[i]) return false;
        return true;
    }

    private static void PrintFamilies(List<(string name, List<Sys> s)> sets)
    {
        Console.WriteLine();
        Console.WriteLine("### Planet/moon split needed by the layout families");
        foreach (var (name, s) in sets)
        {
            Console.WriteLine("- " + name + ": giant planets " + Dist(s.Select(x => x.GiantPlanets)) + " solid planets " + Dist(s.Select(x => x.SolidPlanets)) +
                              " ocean planets " + Dist(s.Select(x => x.OceanPlanets)) + " solid bodies " + Dist(s.Select(x => x.SolidPlanets + x.SolidMoons)) +
                              " max moons on a giant " + Dist(s.Where(x => x.GiantMoons.Count > 0).Select(x => x.GiantMoons[0])) +
                              " max moons on a solid planet " + Dist(s.Where(x => x.SolidPlanetMoons.Count > 0).Select(x => x.SolidPlanetMoons[0])));
            Console.WriteLine("  mapper drops per system (non-pool): planets " + s.Average(x => x.DropPlanet).ToString("0.000", CultureInfo.InvariantCulture) +
                              ", moons " + s.Average(x => x.DropMoon).ToString("0.000", CultureInfo.InvariantCulture) +
                              ", companion " + s.Average(x => x.DropCompanion).ToString("0.000", CultureInfo.InvariantCulture) +
                              "; generator planets " + s.Average(x => x.GenPlanets).ToString("0.000", CultureInfo.InvariantCulture) +
                              ", moons " + s.Average(x => x.GenMoons).ToString("0.000", CultureInfo.InvariantCulture));
        }

        foreach (bool toggle in new[] { false, true })
        {
            Console.WriteLine();
            Console.WriteLine("### V1 role-agnostic solid slots, 2 ocean slots, ocean toggle " + (toggle ? "works" : "unavailable") + ": % systems that fit fully (rows giants G, columns solid slots S)");
            foreach (var (name, s) in sets)
            {
                Console.WriteLine();
                Console.WriteLine("**" + name + "**");
                int[] ss = { 12, 14, 16, 18, 20, 22, 24, 26, 28, 30, 32 };
                Console.WriteLine("| G \\ S | " + string.Join(" | ", ss) + " |");
                Console.WriteLine("|---|" + string.Concat(ss.Select(_ => "---|")));
                foreach (int g in new[] { 4, 5, 6, 7, 8, 9, 10 })
                    Console.WriteLine("| " + g + " | " + string.Join(" | ", ss.Select(sv => (100.0 * s.Count(x => FitV1(x, g, sv, 2, toggle).fit) / s.Count).ToString("0.00", CultureInfo.InvariantCulture))) + " |");
            }
        }

        Console.WriteLine();
        Console.WriteLine("### V1 candidates (role-agnostic solids, ocean toggle unavailable)");
        Console.WriteLine("| ProxyStar+Comp+G+S+O | total | set | fit | ocean world degraded | mean dropped | systems dropping a planet | p99 / max dropped in misfits |");
        Console.WriteLine("|---|---|---|---|---|---|---|---|");
        foreach (var (g, sv, o) in new[] { (6, 16, 1), (6, 18, 2), (7, 20, 2), (8, 22, 2), (8, 24, 2), (9, 26, 2), (10, 28, 2), (10, 32, 2) })
            foreach (var (name, s) in sets)
            {
                var r = s.Select(x => FitV1(x, g, sv, o, false)).ToList();
                var mis = r.Where(t => !t.fit).Select(t => t.dropped).ToList();
                Console.WriteLine("| 1+1+" + g + "+" + sv + "+" + o + " | " + (2 + g + sv + o) + " | " + name + " | " + Pct(r.Count(t => t.fit), s.Count) + " | " + Pct(r.Count(t => t.degraded), s.Count) + " | " +
                                  r.Average(t => t.dropped).ToString("0.0000", CultureInfo.InvariantCulture) + " | " + Pct(r.Count(t => t.droppedPlanets > 0), s.Count) + " | " +
                                  (mis.Count > 0 ? Pctl(mis, 0.99) + " / " + mis.Max() : "-") + " |");
            }

        Console.WriteLine();
        Console.WriteLine("### V2 role-fixed (planet slots, then moon slots), moons re-parent; ocean toggle unavailable");
        Console.WriteLine("| G giant + P solid + O ocean planet slots, M moon slots | total | set | fit | mean dropped |");
        Console.WriteLine("|---|---|---|---|---|");
        foreach (var (g, pp, o, m) in new[] { (6, 6, 1, 14), (6, 8, 2, 16), (7, 8, 2, 18), (8, 8, 2, 20), (8, 10, 2, 20), (8, 10, 2, 24), (10, 10, 2, 28) })
            foreach (var (name, s) in sets)
            {
                var r = s.Select(x => FitV2(x, g, pp, o, m, false)).ToList();
                Console.WriteLine("| " + g + "+" + pp + "+" + o + ", " + m + " | " + (2 + g + pp + o + m) + " | " + name + " | " + Pct(r.Count(t => t.fit), s.Count) + " | " +
                                  r.Average(t => t.dropped).ToString("0.0000", CultureInfo.InvariantCulture) + " |");
            }

        Console.WriteLine();
        Console.WriteLine("### V3 fixed parents (each planet slot owns its moon slots, as SkinApplier does today)");
        Console.WriteLine("| giant slots (moon caps) | solid planet slots (moon caps) | total | set | fit |");
        Console.WriteLine("|---|---|---|---|---|");
        var v3 = new (int[] gc, int[] sc)[]
        {
            (Enumerable.Repeat(8, 6).ToArray(), Enumerable.Repeat(2, 10).ToArray()),
            (new[] { 8, 8, 6, 5, 4, 3 }, Enumerable.Repeat(2, 10).ToArray()),
            (new[] { 8, 8, 8, 6, 5, 4, 3, 2 }, Enumerable.Repeat(2, 10).ToArray()),
            (new[] { 8, 6, 4, 3, 2, 2 }, new[] { 2, 2, 2, 1, 1, 1, 1, 1, 0, 0 }),
        };
        foreach (var (gc, sc) in v3)
            foreach (var (name, s) in sets)
            {
                int total = 2 + gc.Length + gc.Sum() + sc.Length + sc.Sum();
                Console.WriteLine("| " + gc.Length + " (" + string.Join(",", gc) + ") | " + sc.Length + " (" + string.Join(",", sc) + ") | " + total + " | " + name + " | " +
                                  Pct(s.Count(x => FitV3(x, gc, sc)), s.Count) + " |");
            }

        // Best strict 5-archetype split for a budget (no template substitution at all).
        Console.WriteLine();
        Console.WriteLine("### Best strict split (no substitution) per budget of non-star slots, FGK pop");
        var fgk = sets.First(t => t.name.StartsWith("FGK, pop")).s;
        var vecs = fgk.GroupBy(x => (x.Arch[GIANT], x.Arch[ATM], x.Arch[OCEAN], x.Arch[AIRLESS], x.Arch[ICY])).Select(gr => (v: gr.Key, n: gr.Count())).ToList();
        Console.WriteLine("| budget | G/Atm/Ocean/Airless/Icy | fit strict |");
        Console.WriteLine("|---|---|---|");
        foreach (int budget in new[] { 24, 28, 32, 36, 40, 44 })
        {
            (int g, int a, int o, int n, int i) best = default; long bestFit = -1;
            for (int g = 3; g <= 10; g++)
            for (int o = 1; o <= 2; o++)
            for (int a = 2; a <= 16; a++)
            for (int n = 4; n <= 18; n++)
            {
                int i = budget - g - o - a - n;
                if (i < 0 || i > 18) continue;
                long fit = 0;
                foreach (var (v, cnt) in vecs)
                    if (v.Item1 <= g && v.Item2 <= a && v.Item3 <= o && v.Item4 <= n && v.Item5 <= i) fit += cnt;
                if (fit > bestFit) { bestFit = fit; best = (g, a, o, n, i); }
            }
            Console.WriteLine("| " + budget + " | " + best.g + "/" + best.a + "/" + best.o + "/" + best.n + "/" + best.i + " | " + Pct(bestFit, fgk.Count) + " |");
        }
    }

    public static int Main(string[] args)
    {
        int n = args.Length > 0 ? int.Parse(args[0], CultureInfo.InvariantCulture) : 20000;
        GalaxySeed.TryParse("Kerbal", out ulong kerbal);
        ulong[] seeds = { kerbal, 0xDEADBEEFUL, 0x0123456789ABCDEFUL };
        Console.WriteLine("# P3 pool stats (generatorVersion " + ProceduralGalaxies.Core.Determinism.GeneratorVersion.Current + ", ScaleProfile.Stock, ProxyStar SOI 4e12 m, pool limits unlimited)");
        Console.WriteLine("seeds: " + string.Join(", ", seeds.Select(x => x.ToString("X16"))) + "; n per seed = " + n);

        var sw = System.Diagnostics.Stopwatch.StartNew();
        var pop = new List<Sys>();
        for (int i = 0; i < seeds.Length; i++) pop.AddRange(Sample("pop", seeds[i], 1000, n, null, true, 1000 + i));
        Console.WriteLine("pop sampled in " + sw.ElapsedMilliseconds + " ms");
        var pop300 = Sample("pop", kerbal, 300, n, null, false, 2000);
        var home = Sample("home", kerbal, 1000, n, null, false, 3000);
        var inner = Sample("inner", kerbal, 1000, n, null, false, 4000);
        bool IsFgk(Sys x) => x.Cls == SpectralClass.F || x.Cls == SpectralClass.G || x.Cls == SpectralClass.K;
        var fgk = new List<Sys>();
        for (int i = 0; i < seeds.Length; i++) fgk.AddRange(Sample("pop", seeds[i], 1000, n, IsFgk, false, 5000 + i));
        var fgkInner = Sample("inner", kerbal, 1000, n, IsFgk, false, 6000);
        Console.WriteLine("all sampled in " + sw.ElapsedMilliseconds + " ms");

        PrintMix("population-weighted, 3 seeds, density 1000", pop);
        PrintMix("population-weighted, Kerbal, density 300", pop300);
        PrintMix("home ring (R 26.5-28.5 kly), Kerbal", home);
        PrintMix("inner disc (R 2-6 kly), Kerbal", inner);

        PrintDistTable("All stars, population-weighted, 3 seeds, density 1000", pop);
        PrintDistTable("All stars, density 300 (Kerbal)", pop300);
        PrintDistTable("All stars, home ring", home);
        PrintDistTable("All stars, inner disc", inner);
        PrintDistTable("F/G/K primaries only, population-weighted, 3 seeds", fgk);
        PrintDistTable("F/G/K primaries only, inner disc (worst case)", fgkInner);

        Console.WriteLine();
        Console.WriteLine("### Body kinds (mapped bodies, population-weighted, 3 seeds)");
        Console.WriteLine("| kind | bodies | as planet | as moon | atmosphere | atm (planets) | atm (moons) | ocean | solid surface | oxygen |");
        Console.WriteLine("|---|---|---|---|---|---|---|---|---|---|");
        foreach (var kv in kindStats.OrderBy(k => k.Key))
        {
            var k = kv.Value;
            Console.WriteLine("| " + kv.Key + " | " + k.N + " | " + k.AsPlanet + " | " + k.AsMoon + " | " + Pct(k.Atm, k.N) + " | " + Pct(k.AtmPlanet, Math.Max(1, k.AsPlanet)) + " | " +
                              Pct(k.AtmMoon, Math.Max(1, k.AsMoon)) + " | " + Pct(k.Ocean, k.N) + " | " + Pct(k.Solid, k.N) + " | " + Pct(k.Oxygen, k.N) + " |");
        }
        Console.WriteLine();
        Console.WriteLine("### Mapper drops with unlimited pool (population-weighted)");
        foreach (var kv in dropReasons.OrderByDescending(k => k.Value)) Console.WriteLine("- " + kv.Value + " x " + kv.Key);

        // Cumulative total-body coverage.
        Console.WriteLine();
        Console.WriteLine("### Fraction of systems with at most N non-star bodies");
        Console.WriteLine("| N | all (pop) | FGK (pop) | FGK (inner) |");
        Console.WriteLine("|---|---|---|---|");
        foreach (int N in new[] { 5, 10, 15, 20, 25, 30, 35, 40, 45, 50, 60 })
            Console.WriteLine("| " + N + " | " + Pct(pop.Count(x => x.Planets + x.Moons <= N), pop.Count) + " | " + Pct(fgk.Count(x => x.Planets + x.Moons <= N), fgk.Count) + " | " +
                              Pct(fgkInner.Count(x => x.Planets + x.Moons <= N), fgkInner.Count) + " |");

        var layouts = new List<Layout>
        {
            L("A-small", 1, 4, 4, 1, 6, 4),
            L("B-p95", 1, 5, 5, 1, 8, 6),
            L("C-p99", 1, 7, 6, 2, 10, 8),
            L("D-p99.9", 1, 9, 8, 2, 12, 10),
            L("E-merged24", 1, 6, 12, 2, 0, 0),   // all solids in atm-capable slots
            L("F-merged32", 1, 8, 18, 2, 0, 0),
            L("G-merged40", 1, 9, 24, 3, 0, 0),
            L("H-merged48", 1, 10, 30, 4, 0, 0),
        };
        Console.WriteLine();
        Console.WriteLine("Layout columns: Companion/Giant/SolidAtm/Ocean/Airless/IcyAirless, plus 1 ProxyStar (included in 'slots').");
        PrintCoverage("all stars, pop", pop, layouts);
        PrintCoverage("FGK, pop", fgk, layouts);
        PrintCoverage("FGK, inner disc", fgkInner, layouts);
        PrintCoverage("home ring", home, layouts);

        // Fixed-role comparison: planet slots G/Atm/Ocean/Airless/Icy and moon slots Atm/Airless/Icy.
        int[][] ps = { new[] { 5, 3, 1, 3, 2 }, new[] { 7, 4, 2, 4, 3 }, new[] { 8, 5, 2, 5, 3 } };
        int[][] ms = { new[] { 2, 8, 6 }, new[] { 3, 12, 10 }, new[] { 4, 16, 12 } };
        PrintRoleSplit("FGK, pop", fgk, ps, ms);
        PrintRoleSplit("all, pop", pop, ps, ms);
        PrintFamilies(new List<(string, List<Sys>)> { ("all, pop", pop), ("FGK, pop", fgk), ("FGK, inner", fgkInner), ("home ring", home) });
        Console.WriteLine("total time " + sw.ElapsedMilliseconds + " ms");
        return 0;
    }
}
