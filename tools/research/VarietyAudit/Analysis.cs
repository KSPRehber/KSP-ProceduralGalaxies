// Variety audit: statistics over the sampled bodies (histograms, entropy, look signatures, coupling, look-alikes), the
// collision view of research 30 §8.5, descriptors and clusters, and the NMI table. Sections 0-11 are the 2026-12-09 audit's.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Surface.Variety;

internal static class Analysis
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // ---------- helpers ----------

    /// <summary>A look distribution: Core's <see cref="LookDistribution"/> with the audit's field names.</summary>
    internal sealed class Dist
    {
        public readonly LookDistribution L;
        public Dist(LookDistribution l)
        {
            L = l;
            Sorted = l.Sorted.Select(kv => (kv.Key, kv.Value)).ToList();
        }
        public int N => L.N;
        public double H => L.EntropyBits;           // plug-in entropy, bits
        public double Hmm => L.MillerMadowBits;     // Miller-Madow corrected
        public double Hcs => L.ChaoShenBits;        // Chao-Shen corrected
        public int K => L.Distinct;                 // distinct values seen
        public int F1 => L.Singletons;
        public int F2 => L.Doubletons;
        public List<(string Key, int Count)> Sorted;
        public double Chao1 => L.Chao1;
        public double Coverage => L.Coverage;       // Good-Turing: chance the next body's value was already seen
        public double Effective => L.EffectiveLooks;
    }

    internal static Dist D(IEnumerable<string> xs) => new Dist(LookDistribution.Of(xs));

    private static double MutualInfo(IList<string> a, IList<string> b) => LookInformation.MutualInformationBits(a.ToArray(), b.ToArray());

    private static string F(double v, string fmt = "0.00") => v.ToString(fmt, Inv);
    private static string P(double part, double whole, string fmt = "0.0") => (whole > 0 ? 100 * part / whole : 0).ToString(fmt, Inv) + "%";

    private static string Sig(double v, int digits = 3)
    {
        if (v == 0 || double.IsNaN(v)) return "0";
        double m = Math.Pow(10, digits - 1 - (int)Math.Floor(Math.Log10(Math.Abs(v))));
        return (Math.Round(v * m) / m).ToString("G6", Inv);
    }

    private static void Table(StringBuilder sb, string title, Dist d, int top = 12)
    {
        double maxH = d.K > 1 ? Math.Log2(d.K) : 0;
        sb.AppendLine($"{title}: {d.K} values, H = {F(d.H)} bits (max for {d.K} values {F(maxH)}; normalised {F(maxH > 0 ? d.H / maxH : 0)}), " +
                      $"effective {F(d.Effective, "0.0")}, mode {P(d.Sorted[0].Count, d.N)}");
        foreach (var (k, v) in d.Sorted.Take(top)) sb.AppendLine($"    {P(v, d.N, "0.00"),8}  {v,7}  {k}");
        if (d.Sorted.Count > top) sb.AppendLine($"    ... {d.Sorted.Count - top} more values, {P(d.Sorted.Skip(top).Sum(x => x.Count), d.N, "0.00")} of bodies");
    }

    // ---------- derived labels ----------

    internal static string AtmClass(Body b) =>
        !b.HasAtm ? "airless" :
        (b.PressureKPa < 1 ? "<1 kPa" : b.PressureKPa < 10 ? "1-10 kPa" : b.PressureKPa < 100 ? "10-100 kPa" : b.PressureKPa < 300 ? "100-300 kPa" : ">=300 kPa") +
        (b.Oxygen ? " O2" : "");

    internal static string CraterRegime(Body b) =>
        !b.HasCraters ? "none" : b.CraterPresence < 0.15 ? "sparse" : b.CraterPresence < 0.4 ? "moderate" : "heavy";

    internal static string FeatureFlags(Body b) =>
        (b.Volcanoes > 0 ? "V" : "-") + (b.Basins > 0 ? "B" : "-") + (b.Canyons > 0 ? "C" : "-");

    internal static string LandformFlags(Body b) =>
        (b.Dunes > 0 ? "D" : "-") + (b.Mesas > 0 ? "M" : "-") + (b.Rifts > 0 ? "R" : "-") + (b.Rays > 0 ? "Y" : "-") +
        (b.Vents > 0 ? "N" : "-") + (b.Lakes > 0 ? "L" : "-");

    internal static string GroundSet(Body b) => b.GLow + "/" + b.GMid + "/" + b.GHigh + "/" + b.GSteep;

    internal static string MidBucket(Body b)
    {
        Color.ToLab(Color.Lin(b.MidR), Color.Lin(b.MidG), Color.Lin(b.MidB), out double L, out double A, out double B);
        return Color.Bucket(L, A, B);
    }

    internal static string SkyBucket(Body b)
    {
        if (!b.HasAtm) return "none";
        Color.ToLab(Color.Lin(b.SkyR), Color.Lin(b.SkyG), Color.Lin(b.SkyB), out double L, out double A, out double B);
        double hue = Math.Atan2(B, A) * 180 / Math.PI;
        if (hue < 0) hue += 360;
        return hue < 40 ? "red/pink" : hue < 75 ? "orange" : hue < 100 ? "yellow" : hue < 200 ? "green/cyan" : hue < 300 ? "blue" : "purple";
    }

    internal static string ReliefBucket(Body b)
    {
        double km = b.BandSpanM / 1000;
        return km < 1 ? "<1 km" : km < 2 ? "1-2 km" : km < 4 ? "2-4 km" : km < 8 ? "4-8 km" : ">=8 km";
    }

    internal static string Class(Body b) => b.Kind + "/" + b.Style;

    // L1-L3 are the frozen v4 keys from Core (LookKeyV4), computed when the body was measured.
    internal static string L1(Body b) => b.ClassKey;
    internal static string L2(Body b) => b.L2Key;
    internal static string L3(Body b) => b.L3Key;
    internal static string L4(Body b) =>
        L3(b) + $" counts={b.Volcanoes}{b.Basins}{b.Canyons}.{b.Dunes}{b.Mesas}{b.Rifts}{b.Rays}{b.Vents}{b.Lakes} fans={(b.DarkFans ? 1 : 0)}" +
        $" ground={GroundSet(b)} scatter={b.ScatterAsset} biomes={b.BiomeMask:X} cs={b.CraterScales} oct={b.ContOct}{b.MtnOct} sky={SkyBucket(b)} ssky={b.ScatterSkyMode}";
    internal static string L5(Body b) =>
        L3(b) + " colour=" + Color.Bucket(b.OrbitL, b.OrbitA, b.OrbitB) + " relief=" + ReliefBucket(b) +
        " water=" + (b.HasOcean ? ((int)(b.WaterFrac * 10)).ToString(Inv) : "-") + " cover=" + (b.Cloud == "None" ? "-" : ((int)(b.CloudCover * 5)).ToString(Inv));

    /// <summary>The 22 core discrete choices of the audit (section 4).</summary>
    internal static readonly (string Name, Func<Body, string> Sel)[] Core = new (string Name, Func<Body, string> Sel)[]
    {
        ("style", b => b.Style), ("ocean", b => b.HasOcean ? "1" : "0"), ("mountains", b => b.HasMountains ? "1" : "0"),
        ("crater scales", b => b.CraterScales.ToString(Inv)), ("crater regime", CraterRegime), ("caps", b => b.HasCaps ? "1" : "0"),
        ("volcanoes", b => b.Volcanoes.ToString(Inv)), ("basins", b => b.Basins.ToString(Inv)), ("canyons", b => b.Canyons.ToString(Inv)),
        ("dunes", b => b.Dunes.ToString(Inv)), ("mesas", b => b.Mesas.ToString(Inv)), ("rifts", b => b.Rifts.ToString(Inv)),
        ("rays", b => b.Rays.ToString(Inv)), ("vents", b => b.Vents.ToString(Inv) + (b.DarkFans ? "d" : "")), ("lakes", b => b.Lakes.ToString(Inv)),
        ("glow", b => b.Glows ? "1" : "0"), ("ground set", GroundSet), ("scatter", b => b.ScatterAsset + F(b.ScatterDensity)),
        ("cloud", b => b.Cloud), ("scatterer", b => b.ScatterSkyMode), ("biome mask", b => b.BiomeMask.ToString("X", Inv)),
        ("octaves", b => b.ContOct + "" + b.MtnOct),
    };

    /// <summary>Joint plug-in entropy of the core choices without the biome mask, bits (the audit's 11.42).</summary>
    internal static double JointCoreBits(List<Body> B)
    {
        var cols = Core.Where(c => c.Name != "biome mask").Select(c => B.Select(c.Sel).ToArray()).ToArray();
        return D(Enumerable.Range(0, B.Count).Select(i => string.Join("|", cols.Select(col => col[i])))).H;
    }

    // ---------- the report ----------

    public static string Run(List<Body> B, int systems, int withSolid, double expectedStars, string header)
    {
        var sb = new StringBuilder();
        int n = B.Count;
        sb.AppendLine("VARIETY AUDIT of generated solid bodies (rocky planets and moons)");
        sb.Append(header);
        sb.AppendLine($"bodies {n}, systems sampled {systems} ({withSolid} with at least one mapped solid body), " +
                      $"{F((double)n / systems, "0.00")} solid bodies per sampled system");
        sb.AppendLine("seeds: " + string.Join(", ", VarietySampler.Seeds.Select(s => "0x" + s.ToString("X16", Inv))) +
                      $"; per seed: " + string.Join(", ", Enumerable.Range(0, VarietySampler.Seeds.Count).Select(i => B.Count(b => b.SeedIdx == i))));
        sb.AppendLine($"distinct sectors: {B.Select(b => b.SeedIdx + ":" + b.Sector).Distinct().Count()}, distinct systems with solid bodies: " +
                      $"{B.Select(b => b.SeedIdx + ":" + b.Sample).Distinct().Count()}");
        sb.AppendLine();

        // ===== 0. population =====
        sb.AppendLine("=== 0. Population (inputs, not choices) ===");
        Table(sb, "role", D(B.Select(b => b.Role)));
        Table(sb, "kind", D(B.Select(b => b.Kind)));
        Table(sb, "role x kind", D(B.Select(b => b.Role + " " + b.Kind)), 20);
        Table(sb, "atmosphere class", D(B.Select(AtmClass)), 20);
        Table(sb, "star class", D(B.Select(b => b.StarClass)));
        Table(sb, "star kind", D(B.Select(b => b.StarKind)));
        sb.AppendLine();

        // ===== 1. discrete choices =====
        sb.AppendLine("=== 1. Discrete choices of the surface code ===");
        var discrete = new (string Name, Func<Body, string> Sel)[]
        {
            ("style", b => b.Style),
            ("kind x style", Class),
            ("ocean", b => b.HasOcean ? "yes" : "no"),
            ("mountains", b => b.HasMountains ? "yes" : "no"),
            ("continent octaves", b => b.ContOct.ToString(Inv)),
            ("mountain octaves", b => b.MtnOct.ToString(Inv)),
            ("crater scales", b => b.CraterScales.ToString(Inv)),
            ("crater regime (presence <0.15 sparse, <0.4 moderate)", CraterRegime),
            ("polar caps", b => b.HasCaps ? "cap from |sin lat| " + F(Math.Round(b.CapStart * 20) / 20, "0.00") : "none"),
            ("volcano count", b => b.Volcanoes.ToString(Inv)),
            ("basin count", b => b.Basins.ToString(Inv)),
            ("canyon count", b => b.Canyons.ToString(Inv)),
            ("B3 feature flags (V volcano, B basin, C canyon)", FeatureFlags),
            ("dune fields", b => b.Dunes.ToString(Inv)),
            ("mesa fields", b => b.Mesas.ToString(Inv)),
            ("rift valleys", b => b.Rifts.ToString(Inv)),
            ("rayed craters", b => b.Rays.ToString(Inv)),
            ("vent fields", b => b.Vents.ToString(Inv) + (b.Vents > 0 ? (b.DarkFans ? " dark fans" : " bright fans") : "")),
            ("lava lakes", b => b.Lakes.ToString(Inv)),
            ("B6 landform flags (D dunes, M mesas, R rifts, Y rays, N vents, L lakes)", LandformFlags),
            ("all large-feature flags (B3 + B6)", b => FeatureFlags(b) + LandformFlags(b)),
            ("glow", b => b.Glows ? "yes" : "no"),
            ("biome count", b => b.BiomeCount.ToString(Inv)),
            ("biome mask", b => b.BiomeMask.ToString("X", Inv)),
            ("ground family set low/mid/high/steep", GroundSet),
            ("ground low", b => b.GLow),
            ("ground mid", b => b.GMid),
            ("ground high", b => b.GHigh),
            ("ground steep", b => b.GSteep),
            ("ground quarter turns x mirror", b => b.GTurns + (b.GMirror ? "m" : "")),
            ("scatter asset", b => b.ScatterAsset),
            ("scatter asset x density", b => b.ScatterAsset + " " + F(b.ScatterDensity)),
            ("cloud kind", b => b.Cloud),
            ("scatterer sky mode", b => b.ScatterSkyMode),
            ("sky colour bucket", SkyBucket),
            ("palette bucket (mid colour)", MidBucket),
            ("surface colour bucket (measured mean, no clouds)", b => Color.Bucket(b.SurfL, b.SurfA, b.SurfB)),
            ("colour seen from orbit (with water and clouds)", b => Color.Bucket(b.OrbitL, b.OrbitA, b.OrbitB)),
            ("relief span bucket", ReliefBucket),
        };
        var margH = new Dictionary<string, double>();
        foreach (var (name, sel) in discrete)
        {
            Dist d = D(B.Select(sel));
            margH[name] = d.H;
            Table(sb, name, d, 16);
        }
        sb.AppendLine();

        // ===== 1b. styles per kind and per kind with air =====
        sb.AppendLine("=== 1b. Style per kind (row shares) ===");
        foreach (var g in B.GroupBy(b => b.Kind).OrderByDescending(g => g.Count()))
            sb.AppendLine($"  {g.Key,-8} ({g.Count()}): " + string.Join(", ", g.GroupBy(b => b.Style).OrderByDescending(x => x.Count()).Select(x => x.Key + " " + P(x.Count(), g.Count()))));
        sb.AppendLine("=== 1c. Cloud kind per atmosphere class ===");
        foreach (var g in B.Where(b => b.HasAtm).GroupBy(AtmClass).OrderBy(g => g.Key, StringComparer.Ordinal))
            sb.AppendLine($"  {g.Key,-14} ({g.Count()}): " + string.Join(", ", g.GroupBy(b => b.Cloud).OrderByDescending(x => x.Count()).Select(x => x.Key + " " + P(x.Count(), g.Count()))));
        sb.AppendLine("=== 1d. Cloud kind per body kind (bodies with air) ===");
        foreach (var g in B.Where(b => b.HasAtm).GroupBy(b => b.Kind).OrderByDescending(g => g.Count()))
            sb.AppendLine($"  {g.Key,-8} ({g.Count()}): " + string.Join(", ", g.GroupBy(b => b.Cloud).OrderByDescending(x => x.Count()).Select(x => x.Key + " " + P(x.Count(), g.Count()))));
        sb.AppendLine("=== 1e. Ground family sets per kind x style ===");
        foreach (var g in B.GroupBy(Class).OrderByDescending(g => g.Count()))
            sb.AppendLine($"  {g.Key,-22} ({g.Count()}): " + string.Join(", ", g.GroupBy(GroundSet).OrderByDescending(x => x.Count()).Select(x => x.Key + " " + P(x.Count(), g.Count()))));
        sb.AppendLine("=== 1f. Large-feature flag sets per kind x style (top 4 each) ===");
        foreach (var g in B.GroupBy(Class).OrderByDescending(g => g.Count()))
            sb.AppendLine($"  {g.Key,-22} ({g.Count()}): " + string.Join(", ", g.GroupBy(b => FeatureFlags(b) + LandformFlags(b)).OrderByDescending(x => x.Count()).Take(4)
                .Select(x => x.Key + " " + P(x.Count(), g.Count()))) + $"  [{g.Select(b => FeatureFlags(b) + LandformFlags(b)).Distinct().Count()} sets]");
        sb.AppendLine("=== 1g. Cloud layers per kind: ranges and distinct colours (rounded to 0.02) ===");
        foreach (var g in B.Where(b => b.Cloud != "None").GroupBy(b => b.Cloud).OrderByDescending(g => g.Count()))
        {
            string R(Func<Body, double> f) => F(g.Min(f)) + "-" + F(g.Max(f));
            int colours = g.Select(b => Math.Round(b.CloudR * 50) + ":" + Math.Round(b.CloudG * 50) + ":" + Math.Round(b.CloudB * 50)).Distinct().Count();
            sb.AppendLine($"  {g.Key,-10} n {g.Count(),6}: coverage {R(b => b.CloudCover)}, opacity {R(b => b.CloudOpacity)}, banding {R(b => b.CloudBanding)}, " +
                          $"streak {R(b => b.CloudStreak)}, distinct colours {colours}, pressure kPa {R(b => b.PressureKPa)}, T {R(b => b.AtmTempK)} K, " +
                          $"kinds: {string.Join(", ", g.GroupBy(b => b.Kind).OrderByDescending(x => x.Count()).Select(x => x.Key + " " + x.Count()))}");
        }
        sb.AppendLine("  bodies with air but no clouds (pressure under CloudLook.MinPressureKPa = 0.3): " + B.Count(b => b.HasAtm && b.Cloud == "None"));
        sb.AppendLine("=== 1h. Values the code holds constant (empirical check) ===");
        foreach (var (name, sel) in new (string, Func<Body, string>)[]
                 {
                     ("crater frequency", b => F(b.CraterFreq, "0.###")), ("mountain/continent frequency ratio", b => F(b.MtnFreqRatio, "0.###")),
                     ("polar colour", b => F(b.PolarR) + "," + F(b.PolarG) + "," + F(b.PolarB)),
                     ("seabed colour", b => F(b.SeabedR) + "," + F(b.SeabedG) + "," + F(b.SeabedB)),
                     ("accent colour (rounded 0.05)", b => F(Math.Round(b.AccR * 20) / 20) + "," + F(Math.Round(b.AccG * 20) / 20) + "," + F(Math.Round(b.AccB * 20) / 20)),
                 })
        {
            Dist d = D(B.Select(sel));
            sb.AppendLine($"  {name}: {d.K} distinct values; top {string.Join("; ", d.Sorted.Take(4).Select(x => x.Key + " " + P(x.Count, n)))}");
        }
        sb.AppendLine();

        // ===== 2. continuous =====
        sb.AppendLine("=== 2. Continuous parameters (10 equal-width bins between min and max; distinct = distinct values at 3 significant digits) ===");
        var cont = new (string Name, Func<Body, bool> Where, Func<Body, double> Sel)[]
        {
            ("relief span m (max-min height)", b => true, b => b.SpanM),
            ("log10 relief span", b => true, b => Math.Log10(b.SpanM)),
            ("height-band span m (2nd-98th pct)", b => true, b => b.BandSpanM),
            ("relief std m (measured)", b => true, b => b.ReliefStdM),
            ("continent frequency", b => true, b => b.ContFreq),
            ("continent gain", b => true, b => b.ContGain),
            ("continent amplitude m", b => true, b => b.ContAmp),
            ("mountain amplitude m (with mountains)", b => b.HasMountains, b => b.MtnAmp),
            ("mountain threshold (with mountains)", b => b.HasMountains, b => b.MtnThreshold),
            ("crater presence (with craters)", b => b.HasCraters, b => b.CraterPresence),
            ("crater depth scale (with craters)", b => b.HasCraters, b => b.CraterDepth),
            ("polar cap start (with caps)", b => b.HasCaps, b => b.CapStart),
            ("accent amount", b => true, b => b.Accent),
            ("volcano height m (with volcanoes)", b => b.Volcanoes > 0, b => b.VolcanoH),
            ("basin depth m (with basins)", b => b.Basins > 0, b => b.BasinD),
            ("canyon depth m (with canyons)", b => b.Canyons > 0, b => b.CanyonD),
            ("water fraction (ocean worlds)", b => b.HasOcean, b => b.WaterFrac),
            ("polar cap area fraction (with caps)", b => b.HasCaps, b => b.CapFrac),
            ("glowing area fraction (glowing bodies)", b => b.Glows, b => b.GlowFrac),
            ("cloud coverage (with clouds)", b => b.Cloud != "None", b => b.CloudCover),
            ("cloud opacity (with clouds)", b => b.Cloud != "None", b => b.CloudOpacity),
            ("cloud banding (with clouds)", b => b.Cloud != "None", b => b.CloudBanding),
            ("cloud streak (with clouds)", b => b.Cloud != "None", b => b.CloudStreak),
            ("cloud colour R (with clouds)", b => b.Cloud != "None", b => b.CloudR),
            ("cloud colour B (with clouds)", b => b.Cloud != "None", b => b.CloudB),
            ("sky colour R (with air)", b => b.HasAtm, b => b.SkyR),
            ("sky colour G (with air)", b => b.HasAtm, b => b.SkyG),
            ("sky colour B (with air)", b => b.HasAtm, b => b.SkyB),
            ("ground tile m", b => true, b => b.GTile),
            ("ground contrast", b => true, b => b.GContrast),
            ("ground grain", b => true, b => b.GGrain),
            ("scatter density", b => true, b => b.ScatterDensity),
            ("palette mid R", b => true, b => b.MidR),
            ("palette mid G", b => true, b => b.MidG),
            ("palette mid B", b => true, b => b.MidB),
            ("palette accent R", b => true, b => b.AccR),
            ("palette accent G", b => true, b => b.AccG),
            ("surface L* (measured)", b => true, b => b.SurfL),
            ("surface a* (measured)", b => true, b => b.SurfA),
            ("surface b* (measured)", b => true, b => b.SurfB),
            ("surface chroma (measured)", b => true, b => Math.Sqrt(b.SurfA * b.SurfA + b.SurfB * b.SurfB)),
            ("orbit L* (with clouds)", b => true, b => b.OrbitL),
            ("orbit chroma (with clouds)", b => true, b => Math.Sqrt(b.OrbitA * b.OrbitA + b.OrbitB * b.OrbitB)),
            ("luminance contrast (std/mean)", b => true, b => b.LumStd),
            ("KSP radius km", b => true, b => b.RadiusKm),
            ("surface gravity g", b => true, b => b.Gee),
            ("equilibrium temperature K", b => true, b => b.TeqK),
            ("log10 pressure kPa (with air)", b => b.HasAtm, b => Math.Log10(b.PressureKPa)),
            ("albedo", b => true, b => b.Albedo),
        };
        foreach (var (name, where, sel) in cont)
        {
            double[] v = B.Where(where).Select(sel).Where(x => !double.IsNaN(x) && !double.IsInfinity(x)).OrderBy(x => x).ToArray();
            if (v.Length == 0)
            {
                sb.AppendLine($"{name}: none");
                continue;
            }
            double lo = v[0], hi = v[^1];
            var bins = new int[10];
            foreach (double x in v) bins[hi > lo ? Math.Min(9, (int)((x - lo) / (hi - lo) * 10)) : 0]++;
            double h = 0;
            foreach (int c in bins)
                if (c > 0) h -= (double)c / v.Length * Math.Log2((double)c / v.Length);
            var distinct = v.GroupBy(x => Sig(x)).Select(g => g.Count()).OrderByDescending(c => c).ToList();
            double mean = v.Average(), sd = Math.Sqrt(v.Select(x => (x - mean) * (x - mean)).Average());
            string bar = string.Join(" ", bins.Select(c => ((int)Math.Round(100.0 * c / v.Length)).ToString(Inv).PadLeft(2)));
            sb.AppendLine($"{name}: n {v.Length}, min {Sig(lo)}, p5 {Sig(v[(int)(0.05 * (v.Length - 1))])}, median {Sig(v[v.Length / 2])}, " +
                          $"p95 {Sig(v[(int)(0.95 * (v.Length - 1))])}, max {Sig(hi)}, CV {F(Math.Abs(mean) > 1e-12 ? sd / Math.Abs(mean) : 0)}, " +
                          $"distinct {distinct.Count} (top value {P(distinct[0], v.Length)}), bin H {F(h)} bits");
            sb.AppendLine($"    bins %: {bar}");
        }
        sb.AppendLine();

        // ===== 3. looks =====
        sb.AppendLine("=== 3. Look signatures ===");
        sb.AppendLine("L1 = kind x style. L2 = L1 + ocean, polar caps, cloud kind, glow. L3 = L2 + mountains, crater regime, B3 feature flags, B6 landform flags.");
        sb.AppendLine("L4 = L3 + exact counts, ground family set, scatter asset, biome mask, crater scales, octaves, fan colour, sky bucket, scatterer mode.");
        sb.AppendLine("L5 = L3 + orbit colour bucket + relief bucket + water fraction decile + cloud cover fifth (a 'perceptual' look).");
        var levels = new (string Name, Func<Body, string> Sel)[] { ("L1", L1), ("L2", L2), ("L3", L3), ("L4", L4), ("L5", L5) };
        var levelDists = new Dictionary<string, Dist>();
        foreach (var (name, sel) in levels)
        {
            Dist d = D(B.Select(sel));
            levelDists[name] = d;
            int top20 = d.Sorted.Take(20).Sum(x => x.Count);
            sb.AppendLine($"{name}: distinct {d.K}, H {F(d.H)} bits (Miller-Madow {F(d.Hmm)}), effective looks 2^H = {F(d.Effective, "0.0")}, " +
                          $"top look {P(d.Sorted[0].Count, n)}, top 20 {P(top20, n)}, singletons {d.F1} ({P(d.F1, n)}), Good-Turing coverage {P(d.Coverage * n, n)}, " +
                          $"Chao1 estimate of all looks {F(d.Chao1, "0")}");
            int k50 = 0, k90 = 0, acc = 0;
            foreach (var (_, c) in d.Sorted)
            {
                acc += c;
                if (acc < 0.5 * n) k50++;
                if (acc < 0.9 * n) k90++;
            }
            sb.AppendLine($"    looks covering 50% of bodies: {k50 + 1}; covering 90%: {k90 + 1}");
        }
        double galaxyBodies = expectedStars * ((double)n / systems);
        sb.AppendLine($"Galaxy scale: {expectedStars / 1e9:0.0} billion stars (sum of expected sector counts) x {F((double)n / systems)} mapped solid bodies per system " +
                      $"= about {galaxyBodies / 1e9:0} billion solid bodies.");
        foreach (string lv in new[] { "L1", "L2", "L3", "L5" })
        {
            Dist d = levelDists[lv];
            sb.AppendLine($"  {lv}: the most common look is shared by about {d.Sorted[0].Count / (double)n * galaxyBodies / 1e9:0.00} billion bodies; " +
                          $"on average a body shares its look with {galaxyBodies / d.Effective / 1e6:N0} million others (galaxy / 2^H)");
        }
        sb.AppendLine();
        foreach (string lv in new[] { "L1", "L3", "L5" })
        {
            Dist d = levelDists[lv];
            sb.AppendLine($"--- 20 most common {lv} looks ---");
            int acc = 0;
            foreach (var (k, c) in d.Sorted.Take(20))
            {
                acc += c;
                sb.AppendLine($"  {P(c, n, "0.00"),7} (cum {P(acc, n, "0.0"),6})  {k}");
            }
        }
        sb.AppendLine();

        // ===== 4. joint entropy =====
        sb.AppendLine("=== 4. Joint entropy over all discrete surface choices ===");
        var core = Core;
        double sumH = 0;
        var coreCols = core.Select(c => B.Select(c.Sel).ToArray()).ToArray();
        for (int i = 0; i < core.Length; i++)
        {
            double h = D(coreCols[i]).H;
            sumH += h;
            sb.AppendLine($"  H({core[i].Name}) = {F(h, "0.000")}");
        }
        Dist joint = D(Enumerable.Range(0, n).Select(i => string.Join("|", coreCols.Select(col => col[i]))));
        Dist jointNoMask = D(Enumerable.Range(0, n).Select(i => string.Join("|", coreCols.Where((_, j) => core[j].Name != "biome mask").Select(col => col[i]))));
        sb.AppendLine($"  sum of marginals {F(sumH)} bits; joint {F(joint.H)} bits (Miller-Madow {F(joint.Hmm)}; log2 N = {F(Math.Log2(n))}, so a joint near that is sample-limited), " +
                      $"distinct joint combos {joint.K}, singletons {P(joint.F1, n)}, total correlation {F(sumH - joint.H)} bits");
        sb.AppendLine($"  without the biome mask: joint {F(jointNoMask.H)} bits, distinct {jointNoMask.K}, singletons {P(jointNoMask.F1, n)}");
        sb.AppendLine("  joint entropy given the inputs (how much is chance, not physics):");
        foreach (var (name, sel) in new (string, Func<Body, string>)[]
                 {
                     ("kind", b => b.Kind), ("kind + atmosphere class", b => b.Kind + AtmClass(b)),
                     ("kind + atmosphere class + temperature band (50 K)", b => b.Kind + AtmClass(b) + ((int)(b.TeqK / 50)).ToString(Inv)),
                 })
        {
            var groups = B.Select((b, i) => (k: sel(b), i)).GroupBy(t => t.k).ToList();
            double hc = 0;
            foreach (var g in groups)
            {
                Dist dg = D(g.Select(t => string.Join("|", coreCols.Where((_, j) => core[j].Name != "biome mask").Select(col => col[t.i]))));
                hc += (double)g.Count() / n * dg.H;
            }
            sb.AppendLine($"    H(choices without mask | {name}) = {F(hc)} bits over {groups.Count} input groups");
        }
        sb.AppendLine();

        // ===== 5. coupling =====
        sb.AppendLine("=== 5. Coupling between choices: normalised mutual information MI/min(H) >= 0.3 (both choices >= 0.15 bits) ===");
        var pairs = new (string Name, Func<Body, string> Sel)[]
        {
            ("role", b => b.Role), ("kind", b => b.Kind), ("atm class", AtmClass), ("style", b => b.Style), ("ocean", b => b.HasOcean ? "1" : "0"),
            ("mountains", b => b.HasMountains ? "1" : "0"), ("crater regime", CraterRegime), ("caps", b => b.HasCaps ? "1" : "0"),
            ("cloud", b => b.Cloud), ("glow", b => b.Glows ? "1" : "0"), ("feature flags", FeatureFlags), ("landform flags", LandformFlags),
            ("ground set", GroundSet), ("scatter asset", b => b.ScatterAsset), ("sky bucket", SkyBucket), ("palette bucket", MidBucket),
            ("orbit colour", b => Color.Bucket(b.OrbitL, b.OrbitA, b.OrbitB)), ("relief bucket", ReliefBucket),
        };
        var pcols = pairs.Select(p => (IList<string>)B.Select(p.Sel).ToList()).ToArray();
        var ph = pcols.Select(c => D(c).H).ToArray();
        var mi = new List<(string A, string B, double Nmi, double Mi)>();
        for (int i = 0; i < pairs.Length; i++)
            for (int j = i + 1; j < pairs.Length; j++)
            {
                double m = MutualInfo(pcols[i], pcols[j]);
                double nm = Math.Min(ph[i], ph[j]) > 1e-9 ? m / Math.Min(ph[i], ph[j]) : 0;
                mi.Add((pairs[i].Name, pairs[j].Name, nm, m));
            }
        var hOf = pairs.Select((p, i) => (p.Name, ph[i])).ToDictionary(t => t.Name, t => t.Item2);
        foreach (var t in mi.Where(t => t.Nmi >= 0.3 && Math.Min(hOf[t.A], hOf[t.B]) >= 0.15).OrderByDescending(t => t.Nmi))
            sb.AppendLine($"  {F(t.Nmi, "0.00")}  ({F(t.Mi, "0.00")} bits)  {t.A} <-> {t.B}");
        sb.AppendLine();

        // ===== 6. look-alikes =====
        LookAlikes(sb, B);

        // ===== 7. palette spread per class =====
        sb.AppendLine("=== 7. Colour spread within each kind x style (measured surface Lab, no clouds) ===");
        sb.AppendLine("  class                  n      L mean/sd    a mean/sd    b mean/sd   cells(dE5)  orbit cells(dE5)");
        foreach (var g in B.GroupBy(Class).OrderByDescending(g => g.Count()))
        {
            var L = g.Select(b => b.SurfL).ToArray();
            var A = g.Select(b => b.SurfA).ToArray();
            var Bb = g.Select(b => b.SurfB).ToArray();
            int cells = g.Select(b => ((int)Math.Floor(b.SurfL / 5)) + ":" + ((int)Math.Floor(b.SurfA / 5)) + ":" + ((int)Math.Floor(b.SurfB / 5))).Distinct().Count();
            int ocells = g.Select(b => ((int)Math.Floor(b.OrbitL / 5)) + ":" + ((int)Math.Floor(b.OrbitA / 5)) + ":" + ((int)Math.Floor(b.OrbitB / 5))).Distinct().Count();
            sb.AppendLine($"  {g.Key,-22} {g.Count(),6}  {F(L.Average(), "0.0"),5}/{F(Sd(L), "0.0"),-5}  {F(A.Average(), "0.0"),5}/{F(Sd(A), "0.0"),-5}  " +
                          $"{F(Bb.Average(), "0.0"),5}/{F(Sd(Bb), "0.0"),-5}  {cells,6}      {ocells,6}");
        }
        int allCells = B.Select(b => ((int)Math.Floor(b.SurfL / 5)) + ":" + ((int)Math.Floor(b.SurfA / 5)) + ":" + ((int)Math.Floor(b.SurfB / 5))).Distinct().Count();
        int allOrbit = B.Select(b => ((int)Math.Floor(b.OrbitL / 5)) + ":" + ((int)Math.Floor(b.OrbitA / 5)) + ":" + ((int)Math.Floor(b.OrbitB / 5))).Distinct().Count();
        sb.AppendLine($"  all bodies: {allCells} occupied Lab cells of 5x5x5 (surface), {allOrbit} (seen from orbit)");
        sb.AppendLine();

        // ===== 8. unused inputs =====
        sb.AppendLine("=== 8. Does the look follow inputs it could use? (mean of a measured value by input band) ===");
        void ByBand(string title, Func<Body, string> band, Func<Body, double> val, Func<Body, bool>? where = null)
        {
            var rows = B.Where(where ?? (_ => true)).GroupBy(band).OrderBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => $"{g.Key}: {F(g.Average(val), "0.00")} (n {g.Count()})");
            sb.AppendLine($"  {title}: " + string.Join("; ", rows));
        }
        ByBand("Rocky Classic surface L* by star age (Gyr)", b => ((int)Math.Min(12, b.AgeGyr / 2) * 2).ToString("00", Inv), b => b.SurfL, b => b.Kind == "Rocky" && b.Style == "Classic");
        ByBand("Rocky crater presence by star age (Gyr)", b => ((int)Math.Min(12, b.AgeGyr / 2) * 2).ToString("00", Inv), b => b.CraterPresence, b => b.Kind == "Rocky");
        ByBand("Rocky volcano share by star age (Gyr)", b => ((int)Math.Min(12, b.AgeGyr / 2) * 2).ToString("00", Inv), b => b.Volcanoes > 0 ? 1 : 0, b => b.Kind == "Rocky");
        ByBand("Rocky palette mid R-B by metallicity [Fe/H] band", b => (Math.Round(b.FeH * 2) / 2 + 0.0).ToString("+0.0;-0.0;0.0", Inv), b => b.MidR - b.MidB, b => b.Kind == "Rocky");
        ByBand("Rocky relief (2-98 pct span, km) by gravity band (g)", b => (Math.Round(b.Gee * 4) / 4).ToString("0.00", Inv), b => b.BandSpanM / 1000, b => b.Kind == "Rocky");
        ByBand("Rocky relief (2-98 pct span, km) by air", b => AtmClass(b), b => b.BandSpanM / 1000, b => b.Kind == "Rocky");
        ByBand("Rocky relief (2-98 pct span, km) by KSP radius band (km)", b => b.RadiusKm < 150 ? "a <150" : b.RadiusKm < 300 ? "b 150-300" : b.RadiusKm < 600 ? "c 300-600" : "d >=600", b => b.BandSpanM / 1000, b => b.Kind == "Rocky");
        ByBand("Moon relief (2-98 pct span, km) by KSP radius band (km)", b => b.RadiusKm < 50 ? "a <50" : b.RadiusKm < 150 ? "b 50-150" : b.RadiusKm < 300 ? "c 150-300" : "d >=300", b => b.BandSpanM / 1000, b => b.Kind == "Moon");
        ByBand("Rocky mountains share by gravity band (g)", b => (Math.Round(b.Gee * 4) / 4).ToString("0.00", Inv), b => b.HasMountains ? 1 : 0, b => b.Kind == "Rocky");
        ByBand("Rocky Classic palette mid R-B by T_eq band (K)", b => ((int)Math.Min(800, b.TeqK) / 100 * 100).ToString("000", Inv), b => b.MidR - b.MidB, b => b.Kind == "Rocky" && b.Style == "Classic");
        ByBand("Rocky style IronRed share by star class", b => b.StarClass, b => b.Style == "IronRed" ? 1 : 0, b => b.Kind == "Rocky");
        ByBand("Moon volcano share by tidal locking", b => b.TidallyLocked ? "locked" : "free", b => b.Volcanoes > 0 ? 1 : 0, b => b.Kind == "Moon");
        ByBand("Cloud banding by rotation (h, bodies with clouds)", b => b.RotationH < 24 ? "<24" : b.RotationH < 240 ? "24-240" : ">=240", b => b.CloudBanding, b => b.Cloud != "None");
        ByBand("Polar caps share by axial tilt (deg)", b => b.AxialTiltDeg < 15 ? "00-15" : b.AxialTiltDeg < 45 ? "15-45" : "45+", b => b.HasCaps ? 1 : 0, b => b.Kind == "Rocky" || b.Kind == "Ocean");
        sb.AppendLine();

        // ===== 9. variety inside each class =====
        sb.AppendLine("=== 9. Variety inside each kind x style class (entropy of the finer looks given the class) ===");
        sb.AppendLine("  class                  n     H(L3|class)  eff L3   H(L5|class)  eff L5   top L3 share in class");
        double wL3 = 0, wL5 = 0;
        foreach (var g in B.GroupBy(Class).OrderByDescending(g => g.Count()))
        {
            Dist d3 = D(g.Select(L3)), d5 = D(g.Select(L5));
            wL3 += (double)g.Count() / n * d3.H;
            wL5 += (double)g.Count() / n * d5.H;
            sb.AppendLine($"  {g.Key,-22} {g.Count(),6}   {F(d3.H),6}     {F(d3.Effective, "0"),5}    {F(d5.H),6}     {F(d5.Effective, "0"),5}    {P(d3.Sorted[0].Count, g.Count())}");
        }
        sb.AppendLine($"  weighted mean H(L3|class) {F(wL3)} bits, H(L5|class) {F(wL5)} bits (sample-limited for small classes)");
        sb.AppendLine();

        // ===== 10. archetypes =====
        sb.AppendLine("=== 10. Visual archetypes (rules over the recorded values; what a player would call 'another one of those') ===");
        double Chroma(Body b) => Math.Sqrt(b.OrbitA * b.OrbitA + b.OrbitB * b.OrbitB);
        var arche = new (string Name, Func<Body, bool> Is)[]
        {
            ("orange haze ball (Haze cloud: surface hidden under an even orange deck)", b => b.Cloud == "Haze"),
            ("pale overcast deck (Deck cloud: surface hidden)", b => b.Cloud == "Deck"),
            ("grey cratered airless ball (no air, orbit chroma < 8, craters moderate/heavy, no glow)", b => !b.HasAtm && Chroma(b) < 8 && b.CraterPresence >= 0.15 && !b.Glows && b.OrbitL < 75),
            ("white or pale icy cratered ball (no air, orbit L* >= 75)", b => !b.HasAtm && b.OrbitL >= 75),
            ("rust/orange airless or thin-air ball (IronRed or rusty Classic, no full cloud)", b => (b.Style == "IronRed" || (b.Kind == "Rocky" && b.Style == "Classic" && b.MidR - b.MidB > 0.15)) && b.Cloud != "Haze" && b.Cloud != "Deck"),
            ("yellow sulfur ball with glowing calderas", b => b.Style == "Sulfur" && b.Cloud != "Haze" && b.Cloud != "Deck"),
            ("visible ocean (ocean world not under a full deck)", b => b.HasOcean && b.Cloud != "Deck" && b.Cloud != "Haze"),
        };
        var claimed = new bool[n];
        foreach (var (name, isA) in arche)
        {
            int c = 0, fresh = 0;
            for (int i = 0; i < n; i++)
                if (isA(B[i]))
                {
                    c++;
                    if (!claimed[i]) fresh++;
                    claimed[i] = true;
                }
            sb.AppendLine($"  {P(c, n),6}  {name}  (new in this list: {P(fresh, n)})");
        }
        sb.AppendLine($"  {P(claimed.Count(x => x), n),6}  covered by the archetypes above; the rest: {P(claimed.Count(x => !x), n)}");
        sb.AppendLine();

        // ===== 11. physical consistency =====
        sb.AppendLine("=== 11. Physical consistency flags (combinations that contradict the body's own temperature, air or liquid) ===");
        double Ts(Body b) => b.HasAtm ? b.AtmTempK : b.TeqK; // surface temperature as the mapper gives it
        var flags = new (string Name, Func<Body, bool> Is)[]
        {
            ("nitrogen frost ground on a surface above 63 K (N2 ice melts or sublimes)", b => (b.GLow == "NitrogenFrost" || b.GMid == "NitrogenFrost" || b.GHigh == "NitrogenFrost") && Ts(b) > 63),
            ("  ... of which sulfur styles (frost on the heights of a hot sulfur world)", b => b.Style == "Sulfur" && b.GHigh == "NitrogenFrost" && Ts(b) > 63),
            ("water-ice/snow ground on a surface above 273 K", b => (b.GLow == "WaterIce" || b.GMid == "WaterIce" || b.GHigh == "Snow" || b.GMid == "Snow") && Ts(b) > 273),
            ("water-ice/snow ground on an airless surface above 150 K (ice sublimes over Gyr; general knowledge)", b => !b.HasAtm && (b.GLow == "WaterIce" || b.GMid == "WaterIce" || b.GHigh == "Snow") && b.TeqK > 150),
            ("Venus-like deck on a surface under 200 K", b => b.Cloud == "Deck" && Ts(b) < 200),
            ("ocean world whose surface is outside 273-373 K", b => b.HasOcean && (Ts(b) < 273 || Ts(b) > 373)),
            ("ocean world under a full deck (ocean never seen from orbit)", b => b.HasOcean && (b.Cloud == "Deck" || b.Cloud == "Haze")),
            ("temperate world with air (250-330 K, 10-300 kPa) and no water cycle (clouds not Wet)", b => b.HasAtm && Ts(b) >= 250 && Ts(b) <= 330 && b.PressureKPa >= 10 && b.PressureKPa < 300 && b.Cloud != "Wet"),
            ("polar caps on a body whose surface is above 300 K", b => b.HasCaps && Ts(b) > 300),
            ("dune fields on a body with air under 1 kPa (too thin to move sand; Mars-like ~0.6 kPa can)", b => b.Dunes > 0 && b.PressureKPa < 1),
            ("lava lakes/volcanic glow on an airless moon colder than 100 K (needs tidal heating, which is not modelled)", b => b.Glows && b.Role == "moon" && !b.HasAtm && b.TeqK < 100),
            ("Moon (rock) kind with haze or deck clouds", b => b.Kind == "Moon" && (b.Cloud == "Haze" || b.Cloud == "Deck")),
            ("same look on a hot (> 500 K) and a cold (< 150 K) airless Moon/Classic: share of Moon/Classic above 500 K", b => b.Kind == "Moon" && b.Style == "Classic" && !b.HasAtm && b.TeqK > 500),
        };
        foreach (var (name, isF) in flags)
        {
            var hits = B.Where(isF).ToList();
            sb.AppendLine($"  {P(hits.Count, n, "0.00"),7} ({hits.Count,6})  {name}" +
                          (hits.Count > 0 ? "; classes: " + string.Join(", ", hits.GroupBy(Class).OrderByDescending(x => x.Count()).Take(4).Select(x => x.Key + " " + x.Count())) : ""));
        }
        sb.AppendLine();
        sb.AppendLine("  surface temperature range per kind (KSP sea-level temperature with air, T_eq without):");
        foreach (var g in B.GroupBy(b => b.Kind).OrderByDescending(g => g.Count()))
        {
            var t = g.Select(Ts).OrderBy(x => x).ToArray();
            sb.AppendLine($"    {g.Key,-8} p5 {F(t[(int)(0.05 * (t.Length - 1))], "0")} K, median {F(t[t.Length / 2], "0")} K, p95 {F(t[(int)(0.95 * (t.Length - 1))], "0")} K, " +
                          $"with air {P(g.Count(b => b.HasAtm), g.Count())}, oxygen {P(g.Count(b => b.Oxygen), g.Count(), "0.00")}");
        }
        sb.AppendLine();
        return sb.ToString();
    }

    /// <summary>0..n-1 in a fixed pseudo-random order (Fisher-Yates on SplitMix64), the same on every runtime.</summary>
    internal static int[] Shuffled(int n, ulong seed)
    {
        var a = Enumerable.Range(0, n).ToArray();
        ulong s = seed;
        for (int i = n - 1; i > 0; i--)
        {
            s += 0x9E3779B97F4A7C15UL;
            ulong z = s;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            z ^= z >> 31;
            int j = (int)(z % (ulong)(i + 1));
            (a[i], a[j]) = (a[j], a[i]);
        }
        return a;
    }

    private static double Sd(double[] v)
    {
        double m = v.Average();
        return Math.Sqrt(v.Select(x => (x - m) * (x - m)).Average());
    }

    // ---------- look-alikes: nearest neighbours in a "seen from orbit" vector ----------

    internal static double[] Vec(Body b) => new[]
    {
        b.OrbitL / 10, b.OrbitA / 10, b.OrbitB / 10,           // dE 10 = 1 unit
        Math.Log2(Math.Max(100, b.BandSpanM)) / 0.585,         // relief (2nd-98th pct height span) x1.5 = 1 unit
        (b.HasOcean ? b.WaterFrac : 0) / 0.15,                 // 15 points of water = 1 unit
        (b.Cloud == "None" ? 0 : b.CloudCover * b.CloudOpacity) / 0.2,
        b.CapFrac / 0.15,
        b.CraterPresence / 0.25,
        b.LumStd / 0.1,
    };

    internal static double[] VecFull(Body b)
    {
        double[] v = Vec(b);
        var extra = new double[]
        {
            b.HasMountains ? 1 : 0, b.Volcanoes > 0 ? 1 : 0, b.Basins > 0 ? 1 : 0, b.Canyons > 0 ? 1 : 0, b.Dunes > 0 ? 1 : 0, b.Mesas > 0 ? 1 : 0,
            b.Rifts > 0 ? 1 : 0, b.Rays > 0 ? 1 : 0, b.Vents > 0 ? 1 : 0, b.Lakes > 0 ? 1 : 0, b.Glows ? 1 : 0,
        };
        return v.Concat(extra).ToArray();
    }

    /// <summary>Nearest neighbour (Euclidean in <paramref name="vf"/>) of each probe among all bodies.</summary>
    internal static void Nearest(List<Body> B, Func<Body, double[]> vf, int[] probe, out int[] nnIdx, out double[] nnDist)
    {
        int n = B.Count, probes = probe.Length;
        double[][] V = B.Select(vf).ToArray();
        var idx = new int[probes];
        var dist = new double[probes];
        Parallel.For(0, probes, p =>
        {
            int i = probe[p];
            double best = double.MaxValue;
            int bi = -1;
            double[] a = V[i];
            for (int j = 0; j < n; j++)
            {
                if (j == i) continue;
                double[] c = V[j];
                double s = 0;
                for (int k = 0; k < a.Length && s < best; k++)
                {
                    double d = a[k] - c[k];
                    s += d * d;
                }
                if (s < best)
                {
                    best = s;
                    bi = j;
                }
            }
            idx[p] = bi;
            dist[p] = Math.Sqrt(best);
        });
        nnIdx = idx;
        nnDist = dist;
    }

    private static void LookAlikes(StringBuilder sb, List<Body> B)
    {
        int n = B.Count;
        sb.AppendLine("=== 6. Look-alikes: nearest neighbour in a 'seen from orbit' vector ===");
        sb.AppendLine("  Vector A (9 numbers): orbit colour L*,a*,b* (dE 10 = 1 unit), log relief span 2nd-98th pct (x1.5 = 1), water share (15 points = 1),");
        sb.AppendLine("  cloud cover x opacity (0.2 = 1), polar cap area (15 points = 1), crater presence (0.25 = 1), luminance contrast (0.1 = 1).");
        sb.AppendLine("  Vector B = A + 11 presence flags (mountains, volcano, basin, canyon, dunes, mesas, rifts, rays, vents, lava lakes, glow), 1 unit each.");
        int probes = Math.Min(4000, n);
        int[] probe = Shuffled(n, 12345).Take(probes).ToArray();
        foreach (var (label, vf) in new (string, Func<Body, double[]>)[] { ("A", Vec), ("B", VecFull) })
        {
            Nearest(B, vf, probe, out int[] nnIdx, out double[] nnDist);
            double[] sorted = nnDist.OrderBy(x => x).ToArray();
            sb.AppendLine($"  vector {label}: nearest-neighbour distance over {probes} probes among {n} bodies: p10 {F(sorted[probes / 10])}, median {F(sorted[probes / 2])}, " +
                          $"p90 {F(sorted[probes * 9 / 10])}; within 0.5 unit {P(sorted.Count(x => x < 0.5), probes)}, within 1 unit {P(sorted.Count(x => x < 1), probes)}");
            int sameKind = 0, sameClass = 0, sameL3 = 0;
            for (int p = 0; p < probes; p++)
            {
                Body a = B[probe[p]], c = B[nnIdx[p]];
                if (a.Kind == c.Kind) sameKind++;
                if (Class(a) == Class(c)) sameClass++;
                if (L3(a) == L3(c)) sameL3++;
            }
            double chanceKind = B.GroupBy(b => b.Kind).Sum(g => Math.Pow((double)g.Count() / n, 2));
            double chanceClass = B.GroupBy(Class).Sum(g => Math.Pow((double)g.Count() / n, 2));
            sb.AppendLine($"    nearest neighbour has the same kind {P(sameKind, probes)} (chance {P(chanceKind * probes, probes)}), " +
                          $"same kind x style {P(sameClass, probes)} (chance {P(chanceClass * probes, probes)}), same L3 look {P(sameL3, probes)}");
            if (label == "A")
            {
                sb.AppendLine("    kind confusion (row = probe kind, columns = nearest neighbour's kind, row %):");
                string[] kinds = B.Select(b => b.Kind).Distinct().OrderBy(k => k, StringComparer.Ordinal).ToArray();
                sb.AppendLine("      " + "".PadRight(9) + string.Join("", kinds.Select(k => k.PadLeft(9))));
                foreach (string k in kinds)
                {
                    var rows = Enumerable.Range(0, probes).Where(p => B[probe[p]].Kind == k).ToList();
                    if (rows.Count == 0) continue;
                    sb.AppendLine("      " + k.PadRight(9) + string.Join("", kinds.Select(k2 =>
                        (100.0 * rows.Count(p => B[nnIdx[p]].Kind == k2) / rows.Count).ToString("0", Inv).PadLeft(9))) + $"   (n {rows.Count})");
                }
                sb.AppendLine("    classes most often mistaken for another kind (vector A, classes with >= 40 probes):");
                foreach (var g in Enumerable.Range(0, probes).GroupBy(p => Class(B[probe[p]])).Where(g => g.Count() >= 40)
                             .Select(g => (g.Key, Other: g.Count(p => B[nnIdx[p]].Kind != B[probe[p]].Kind) / (double)g.Count(), N: g.Count(),
                                 Top: g.Where(p => B[nnIdx[p]].Kind != B[probe[p]].Kind).GroupBy(p => Class(B[nnIdx[p]])).OrderByDescending(x => x.Count()).Take(3)
                                     .Select(x => x.Key + " " + x.Count()).ToList()))
                             .OrderByDescending(t => t.Other))
                    sb.AppendLine($"      {g.Key,-22} {P(g.Other * g.N, g.N),6} of {g.N,4} probes: nearest is another kind; most often {(g.Top.Count == 0 ? "-" : string.Join(", ", g.Top))}");
            }
        }

        // Class centroid distances (vector A) to name pairs of classes that sit on top of each other.
        sb.AppendLine("  closest kind x style class centroids in vector A (classes with >= 100 bodies; distance in units, spread = mean within-class distance to centroid):");
        var cls = B.GroupBy(Class).Where(g => g.Count() >= 100).Select(g =>
        {
            double[][] vs = g.Select(Vec).ToArray();
            double[] c = new double[vs[0].Length];
            foreach (var v in vs) for (int k = 0; k < c.Length; k++) c[k] += v[k] / vs.Length;
            double spread = vs.Average(v => Math.Sqrt(v.Select((x, k) => (x - c[k]) * (x - c[k])).Sum()));
            return (g.Key, C: c, Spread: spread, N: g.Count());
        }).ToList();
        var cp = new List<(string, string, double, double)>();
        for (int i = 0; i < cls.Count; i++)
            for (int j = i + 1; j < cls.Count; j++)
            {
                double d = Math.Sqrt(cls[i].C.Select((x, k) => (x - cls[j].C[k]) * (x - cls[j].C[k])).Sum());
                cp.Add((cls[i].Key, cls[j].Key, d, (cls[i].Spread + cls[j].Spread) / 2));
            }
        foreach (var (a, b2, d, s) in cp.OrderBy(t => t.Item3 / t.Item4).Take(15))
            sb.AppendLine($"    {F(d),5} apart, spread {F(s)}  (ratio {F(d / s)})  {a} <-> {b2}");
        sb.AppendLine();
    }
}
