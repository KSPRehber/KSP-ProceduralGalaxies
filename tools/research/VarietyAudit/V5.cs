// Variety audit, surface features W8 (wave-0 close): the opt-in --v5 families. keys5.* re-baselines the sample under the
// frozen L3-v5 key (Core LookKeyV5; at versions 1-4 it equals L3-v4, which keys5.l3DiffersFromV4 counts); base.* measures
// the rows research 30 §8.6 marks "to measure in wave 0" that need the planet state (W4): kind × regime classes, the
// (kind, regime, 50 K band) cells, dead-lid and covered looks, the projected cloud and haze looks (Core ProjectedAir), the
// hidden share, archetypes, ages and liquids, the projected L3-v5 key, the dead-lid albedo-pattern spread and the Vendi
// score per kind. The state is computed at surface version 5 (SystemState.Compute(system, 5)) whatever version the
// surfaces are sampled at: it projects what the state layer will drive, on the version-4 surfaces of today.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Surface.Features;
using ProceduralGalaxies.Core.Surface.State;
using ProceduralGalaxies.Core.Surface.Variety;

/// <summary>A body's --v5 fields (<see cref="Body.V5Data"/>). The small vocabulary strings are interned: at 1M bodies a copy each would cost about 0.3 GB.</summary>
internal sealed class V5Body
{
    public string Key = "", Class = "";
    public bool HasState, ProjHidden;
    public string ProjRegime = "", ProjClass = "", ProjAge = "", ProjAir = "", ProjLiquid = "", ProjArchetype = "", ProjRow = "", ProjL3 = "";
    public double ProjTempK;
    /// <summary>The state's tholin optical depth when it holds a tholin haze, else -1 (visible or not).</summary>
    public double TholinTau = -1;
}

internal static class V5
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly double Ln2 = DetMath.Log(2);

    /// <summary>The surface version the state is computed at (the first with the state layer).</summary>
    public const int StateVersion = FeatureSet.FirstVersion;

    /// <summary>Checks the Vendi score on known inputs: d orthonormal rows score d, identical rows score 1.</summary>
    public static void SelfTest()
    {
        var eye = new double[5][];
        for (int i = 0; i < 5; i++) { eye[i] = new double[5]; eye[i][i] = 2; }
        double v = Vendi(eye, Enumerable.Range(0, 5));
        var same = Enumerable.Range(0, 7).Select(_ => new[] { 1.0, 2, 3 }).ToArray();
        double w = Vendi(same, Enumerable.Range(0, 7));
        var mix = new[] { new[] { 1.0, 0.5, 0 }, new[] { 0.2, 1, 0.3 }, new[] { -0.4, 0.1, 1 }, new[] { 0.3, -1, 0.2 } };
        var k = new double[3, 3];
        for (int a = 0; a < 3; a++) for (int b = 0; b < 3; b++) k[a, b] = (a + 1) * (b + 2) % 5 + (a == b ? 3 : 0) + (a + b);
        double trace = 0, sum = 0;
        for (int a = 0; a < 3; a++) { trace += k[a, a]; for (int b = a + 1; b < 3; b++) k[b, a] = k[a, b]; }
        foreach (double e in JacobiEigenvalues(k)) sum += e;
        if (Math.Abs(v - 5) > 1e-9 || Math.Abs(w - 1) > 1e-9 || Math.Abs(sum - trace) > 1e-9 || Vendi(mix, Enumerable.Range(0, 4)) > 3 + 1e-9)
            throw new InvalidOperationException("Vendi self-test failed: " + v + " " + w + " " + sum + "/" + trace);
    }

    /// <summary>The cells and classes counted: at least this share of bodies (research 30 §8.6: cells ≥ 0.5 %).</summary>
    public const double CellShare = 0.005;
    /// <summary>The cell floor research 30 §8.6 sets (≥ 30 collision-effective looks per cell).</summary>
    public const double CellFloor = 30;

    /// <summary>Regime codes in the fixed order of the state layer's enum (then "-" for none).</summary>
    public static readonly string[] Regimes = Enum.GetValues(typeof(TectonicRegime)).Cast<TectonicRegime>()
        .Where(r => r != TectonicRegime.None).Select(LookKeyV5.RegimeCode).Concat(new[] { "-" }).ToArray();

    /// <summary>Fills the v5 fields of <paramref name="o"/> from its stored surface and its planet state at version 5.</summary>
    public static void Fill(Body body, VarietyBody vb, PlanetState? ps)
    {
        SurfaceSpec s = vb.Surface;
        CloudLook? cl = vb.Cloud;
        var o = new V5Body();
        body.V5Data = o;
        string v5 = LookKeyV5.L3(s, cl);
        o.Key = v5 == body.L3Key ? body.L3Key : v5;   // equal at versions 1-4: share the string
        o.Class = string.Intern(LookKeyV5.Class(s));
        if (ps == null)
        {
            o.ProjRegime = "-";
            o.ProjClass = string.Intern(LookKeyV5.Class(s, ""));
            o.ProjL3 = body.L3Key;
            return;
        }
        o.HasState = true;
        string regime = LookKeyV5.RegimeCode(ps.Regime);
        o.ProjRegime = regime.Length > 0 ? regime : "-";
        o.ProjClass = string.Intern(LookKeyV5.Class(s, regime));
        int main = LookKeyV5.MainUnit(ps.UnitShares);
        o.ProjAge = main < 0 ? "" : LookKeyV5.AgeClass(ps.UnitAgesGyr[main], ps.UnitTypes[main]);
        ProjectedAir air = ProjectedAir.Of(ps);
        o.ProjAir = string.Intern(air.Key);
        o.ProjHidden = air.Hidden;
        o.ProjLiquid = LookKeyV5.LiquidName(ps.Liquid, ps.LiquidCoverage);
        o.ProjArchetype = ps.TopArchetype == Archetype.None ? "None" : string.Intern(ps.TopArchetype.ToString());
        o.ProjTempK = ps.SurfaceTemperatureK;
        o.ProjRow = string.Intern(ps.AirRow.ToString());
        if ((ps.Aerosols & Aerosols.Tholin) != 0) o.TholinTau = ps.HazeOpticalDepth;
        // The air components of the key: a thick haze hides the clouds under it; otherwise clouds, else a haze.
        string cs = "", cf = "";
        if (air.Haze.Length > 0 && air.HazeDepth == "thick") { cs = air.Haze; cf = "haze-thick"; }
        else if (air.CloudSpecies.Length > 0) { cs = air.CloudSpecies; cf = air.CloudForm; }
        else if (air.Haze.Length > 0) { cs = air.Haze; cf = "haze-" + air.HazeDepth; }
        bool hidden = air.Hidden;
        var facts = new LookFactsV5(hidden ? null : regime, hidden ? null : o.ProjAge, null, null, hidden ? null : o.ProjLiquid, cs, cf, null, null);
        o.ProjL3 = body.L3Key + facts.Suffix();
    }

    /// <summary>The keys5.* and base.* lines of one block.</summary>
    public static List<KeyValuePair<string, string>> Lines(List<Body> B, int systemsSampled, StringBuilder? report, string blockName)
    {
        var lines = new List<KeyValuePair<string, string>>();
        void Add(string k, string v) => lines.Add(new KeyValuePair<string, string>(k, v));
        string Fx(double v, int d) => VarietyScorecard.Fix(v, d);
        int n = B.Count;
        int[] systemOf = B.Select(b => b.SystemNo).ToArray();
        string[] l2 = B.Select(b => b.L2Key).ToArray();

        // keys5.*: the frozen L3-v5 key on the stored surfaces, classes kind × stored regime ("Kind/-" before version 5).
        foreach (var kv in VarietyScorecard.KeyLines(systemsSampled, systemOf, B.Select(b => b.V5Data!.Class).ToArray(), l2, B.Select(b => b.V5Data!.Key).ToArray()))
            Add("keys5." + kv.Key.Substring("keys.".Length), kv.Value);
        Add("keys5.l3DiffersFromV4", B.Count(b => !ReferenceEquals(b.V5Data!.Key, b.L3Key) && b.V5Data!.Key != b.L3Key).ToString(Inv));

        var st = B.Where(b => b.V5Data!.HasState).ToList();
        int m = st.Count;
        Add("base.stateBodies", m.ToString(Inv) + " of " + n.ToString(Inv));
        if (m == 0) return lines;
        double Share(Func<Body, bool> f) => (double)st.Count(f) / m;

        // Regimes (projected) and kind × regime classes, with the version-4 looks inside each.
        foreach (string r in Regimes)
        {
            int c = st.Count(b => b.V5Data!.ProjRegime == r);
            if (c > 0) Add("base.regime." + r, c.ToString(Inv) + " " + Fx((double)c / m, 6));
        }
        foreach (var kv in VarietyScorecard.KeyLines(systemsSampled, st.Select(b => b.SystemNo).ToArray(), st.Select(b => b.V5Data!.ProjClass).ToArray(),
                     st.Select(b => b.L2Key).ToArray(), st.Select(b => b.L3Key).ToArray()))
            if (kv.Key.StartsWith("keys.class.", StringComparison.Ordinal) || kv.Key.StartsWith("keys.l1.", StringComparison.Ordinal))
                Add("base.kindRegime." + kv.Key.Substring("keys.".Length), kv.Value);

        // (kind, regime, 50 K band) cells holding at least 0.5 % of bodies: collision-effective version-4 looks in each.
        var cells = st.GroupBy(b => b.Kind + "/" + b.V5Data!.ProjRegime + "/" + ((int)Math.Floor(b.V5Data!.ProjTempK / 50) * 50).ToString(Inv) + "K")
            .Select(g => (Name: g.Key, Bodies: g.Count(), Looks: LookDistribution.Of(g.Select(b => b.L3Key))))
            .Where(c => c.Bodies >= CellShare * m).OrderBy(c => c.Looks.CollisionEffective).ThenBy(c => c.Name, StringComparer.Ordinal).ToList();
        Add("base.cell.count", cells.Count.ToString(Inv) + " cells hold " + Fx(cells.Sum(c => c.Bodies) / (double)m, 4) + " of bodies");
        if (cells.Count > 0)
        {
            Add("base.cell.smallest", cells[0].Name + " " + Fx(cells[0].Looks.CollisionEffective, 1));
            Add("base.cell.median", Fx(cells[(cells.Count - 1) / 2].Looks.CollisionEffective, 1));
            Add("base.cell.below30", cells.Count(c => c.Looks.CollisionEffective < CellFloor).ToString(Inv));
        }

        // Dead lid: the class research 30 §8.6 floors at 100 collision-effective looks; its albedo-pattern spread.
        var dl = st.Where(b => b.V5Data!.ProjRegime == "DL").ToList();
        LookDistribution dlLooks = LookDistribution.Of(dl.Select(b => b.L3Key));
        Add("base.dl.bodies", dl.Count.ToString(Inv) + " " + Fx((double)dl.Count / m, 6));
        if (dl.Count > 1) Add("base.dl.collisionEffective", Fx(dlLooks.CollisionEffective, 1));
        // research 30 §8.6: "sd of disc albedo contrast; low-degree albedo power". The bare-lightness sd counts every scale
        // (crater speckle included); the degree 1-4 share and power of the albedo spectrum count only the large patterns, so
        // a later wave cannot meet the 3x target with fine colour noise.
        var dlDescribed = dl.Where(b => b.Descriptor != null).Select(b => b.Descriptor!).ToList();
        if (dlDescribed.Count > 1)
        {
            void Spread(string name, double[] v, int digits) =>
                Add(name, "n " + v.Length + " mean " + Fx(v.Average(), digits) + " median " + Fx(Median(v), digits) + " sd " + Fx(Sd(v), digits));
            Spread("base.dl.bareLightnessSd", dlDescribed.Select(d => d.BareSd[0]).ToArray(), 4);
            Spread("base.dl.albedoLowDegreeShare", dlDescribed.Select(d => LowDegreeShare(d.AlbedoPower)).ToArray(), 4);
            Spread("base.dl.albedoLowDegreePower", dlDescribed.Select(d => LowDegreePower(d.AlbedoPower)).ToArray(), 7);
        }

        // Projected air: the cloud and haze looks of Table A, the hidden share, and the covered bodies' looks.
        LookDistribution air = LookDistribution.Of(st.Select(b => b.V5Data!.ProjAir));
        var visible = air.Sorted.Where(kv => kv.Key != "clear").ToList();
        Add("base.air.visibleShare", Fx(Share(b => b.V5Data!.ProjAir != "clear"), 6));
        Add("base.air.looks", visible.Count.ToString(Inv));
        Add("base.air.topLookShare", visible.Count > 0 ? Fx((double)visible[0].Value / m, 6) + " " + visible[0].Key : "0 -");
        Add("base.air.looksAbove3pct", visible.Count(kv => kv.Value > 0.03 * m).ToString(Inv));
        Add("base.air.hiddenShare", Fx(Share(b => b.V5Data!.ProjHidden), 6));
        // Tholin hazes the state holds but the projection reads as clear (under LookKeyV5.HazeMinOpticalDepth), and the two
        // readings close to a threshold (ProjectedAir): A10's 85 % overcast (hidden from 90 %) and A5's 3 % methane clouds.
        Add("base.air.tholinUnderFloorShare", Fx(Share(b => b.V5Data!.TholinTau >= 0 && b.V5Data!.TholinTau < LookKeyV5.HazeMinOpticalDepth), 6) +
                                              " of bodies; tholin held " + Fx(Share(b => b.V5Data!.TholinTau >= 0), 6));
        Add("base.air.closeCalls", "A10 " + Fx(Share(b => b.V5Data!.ProjRow == "A10"), 6) + " A5 " + Fx(Share(b => b.V5Data!.ProjRow == "A5"), 6));
        var covered = st.Where(b => b.V5Data!.ProjHidden).ToList();
        if (covered.Count > 1)
        {
            Add("base.air.covered.collisionEffectiveV4", Fx(LookDistribution.Of(covered.Select(b => b.L3Key)).CollisionEffective, 1));
            Add("base.air.covered.collisionEffectiveProjected", Fx(LookDistribution.Of(covered.Select(b => b.V5Data!.ProjL3)).CollisionEffective, 1));
        }

        // Archetypes, age classes and liquids (projected).
        Add("base.archetype.namedShare", Fx(Share(b => b.V5Data!.ProjArchetype != "None"), 6));
        var arch = st.Where(b => b.V5Data!.ProjArchetype != "None").GroupBy(b => b.V5Data!.ProjArchetype)
            .Select(g => (g.Key, Count: g.Count())).OrderByDescending(g => g.Count).ThenBy(g => g.Key, StringComparer.Ordinal).ToList();
        if (arch.Count > 0) Add("base.archetype.top", Fx((double)arch[0].Count / m, 6) + " " + arch[0].Key);
        foreach (string a in new[] { "young", "mid", "old", "sat" })
            Add("base.age." + a, Fx(Share(b => b.V5Data!.ProjAge == a), 6));
        Add("base.liquid.visibleShare", Fx(Share(b => b.V5Data!.ProjLiquid.Length > 0 && !b.V5Data!.ProjHidden), 6));

        // The projected L3-v5 key: the version-4 looks split by the state's components (regime, age, liquid, air), as if
        // each were visible. A ceiling on what wiring those components in buys, not a variety measurement.
        LookDistribution proj = LookDistribution.Of(st.Select(b => b.V5Data!.ProjL3));
        Add("base.projL3.collisionEffective", Fx(proj.CollisionEffective, 1));
        Add("base.projL3.pairsPer1000", Fx(proj.PairsPer1000, 1));
        Add("base.projL3.effectiveMillerMadow", Fx(DetMath.Exp(proj.MillerMadowBits * Ln2), 1));
        Add("base.projL3.topShare", Fx(proj.TopShare, 6));
        SystemRepeats rep = SystemRepeats.Of(st.Select(b => b.SystemNo).ToArray(), st.Select(b => b.V5Data!.ProjL3).ToArray());
        Add("base.projL3.system.repeatShare", Fx(rep.RepeatShare, 6));

        // Vendi score per kind (research 30 §8.6 and [G43]): exp of the entropy of the eigenvalues of K / n with the cosine
        // kernel on the standardised, block-weighted descriptor vectors; computed as the d × d second-moment matrix of the
        // unit rows (the same non-zero eigenvalues), so it costs O(n d²). Only when every body has a descriptor.
        if (B.All(b => b.Descriptor != null) && n > 1)
        {
            double[][] z = Scorecard.Standardised(B);
            Add("base.vendi.all", Fx(Vendi(z, Enumerable.Range(0, n)), 2));
            foreach (string kind in B.Select(b => b.Kind).Distinct().OrderBy(k => k, StringComparer.Ordinal))
            {
                int[] idx = Enumerable.Range(0, n).Where(i => B[i].Kind == kind).ToArray();
                if (idx.Length >= 100) Add("base.vendi." + kind, Fx(Vendi(z, idx), 2) + " n " + idx.Length.ToString(Inv));
            }
        }

        if (report != null) Report(report, blockName, st, cells, air, arch);
        return lines;
    }

    private static void Report(StringBuilder sb, string block, List<Body> st, List<(string Name, int Bodies, LookDistribution Looks)> cells,
        LookDistribution air, List<(string Key, int Count)> arch)
    {
        int m = st.Count;
        sb.Append("\n== [").Append(block).Append("] ").Append(m.ToString("N0", Inv)).Append(" bodies with a version-5 state ==\n");
        sb.Append("\n-- kind x projected regime (bodies, share, collision-effective L3-v4 looks) --\n");
        foreach (var g in st.GroupBy(b => b.V5Data!.ProjClass).Select(g => (g.Key, Count: g.Count(), Looks: LookDistribution.Of(g.Select(b => b.L3Key))))
                     .OrderByDescending(g => g.Count).ThenBy(g => g.Key, StringComparer.Ordinal))
            sb.AppendFormat(Inv, "{0,-28} {1,9:N0} {2,8:0.0000} {3,9:0.0}\n", g.Key, g.Count, (double)g.Count / m, g.Count > 1 ? g.Looks.CollisionEffective : 0);
        sb.Append("\n-- (kind, regime, 50 K band) cells with at least 0.5 % of bodies, by collision-effective looks --\n");
        foreach (var c in cells)
            sb.AppendFormat(Inv, "{0,-34} {1,9:N0} {2,8:0.0000} {3,9:0.0}{4}\n", c.Name, c.Bodies, (double)c.Bodies / m, c.Looks.CollisionEffective,
                c.Looks.CollisionEffective < CellFloor ? "  below 30" : "");
        sb.Append("\n-- projected cloud and haze looks (Table A; share of bodies) --\n");
        foreach (var kv in air.Sorted.Take(40))
            sb.AppendFormat(Inv, "{0,-40} {1,9:N0} {2,8:0.0000}\n", kv.Key, kv.Value, (double)kv.Value / m);
        sb.Append("\n-- projected hidden share by air row --\n");
        foreach (var g in st.GroupBy(b => b.V5Data!.ProjRow).OrderBy(g => g.Key, StringComparer.Ordinal))
            sb.AppendFormat(Inv, "{0,-6} {1,9:N0} {2,8:0.0000} hidden {3,8:0.0000}\n", g.Key, g.Count(), (double)g.Count() / m,
                (double)g.Count(b => b.V5Data!.ProjHidden) / Math.Max(1, g.Count()));
        sb.Append("\n-- tholin hazes the state holds, by optical depth (visible from ").Append(LookKeyV5.HazeMinOpticalDepth.ToString(Inv)).Append(") --\n");
        double[] edges = { 0.01, LookKeyV5.HazeMinOpticalDepth, ProjectedAir.ModerateHaze, ProjectedAir.ThickHaze, double.PositiveInfinity };
        double lo = 0;
        foreach (double hi in edges)
        {
            int c = st.Count(b => b.V5Data!.TholinTau >= lo && b.V5Data!.TholinTau < hi);
            sb.AppendFormat(Inv, "tau {0,-5} to {1,-8} {2,9:N0} {3,8:0.0000}\n", lo, double.IsInfinity(hi) ? "-" : hi.ToString(Inv), c, (double)c / m);
            lo = hi;
        }
        sb.Append("\n-- today's cloud kind x projected air (bodies) --\n");
        foreach (var g in st.GroupBy(b => b.Cloud + " -> " + b.V5Data!.ProjAir).Select(g => (g.Key, Count: g.Count())).OrderByDescending(g => g.Count)
                     .ThenBy(g => g.Key, StringComparer.Ordinal).Take(30))
            sb.AppendFormat(Inv, "{0,-56} {1,9:N0}\n", g.Key, g.Count);
        sb.Append("\n-- archetypes (top archetype per body) --\n");
        foreach (var a in arch)
            sb.AppendFormat(Inv, "{0,-20} {1,9:N0} {2,8:0.0000}\n", a.Key, a.Count, (double)a.Count / m);
        sb.Append("\n-- main-unit age class x regime --\n");
        foreach (var g in st.GroupBy(b => b.V5Data!.ProjRegime + " " + (b.V5Data!.ProjAge.Length > 0 ? b.V5Data!.ProjAge : "-")).OrderBy(g => g.Key, StringComparer.Ordinal))
            sb.AppendFormat(Inv, "{0,-14} {1,9:N0} {2,8:0.0000}\n", g.Key, g.Count(), (double)g.Count() / m);
        sb.Append("\n-- visible liquids (not hidden) --\n");
        foreach (var g in st.Where(b => b.V5Data!.ProjLiquid.Length > 0).GroupBy(b => b.V5Data!.ProjLiquid + (b.V5Data!.ProjHidden ? " (hidden)" : "")).OrderBy(g => g.Key, StringComparer.Ordinal))
            sb.AppendFormat(Inv, "{0,-24} {1,9:N0} {2,8:0.0000}\n", g.Key, g.Count(), (double)g.Count() / m);
    }

    /// <summary>The Vendi score of rows <paramref name="idx"/> of <paramref name="z"/> with the cosine kernel.</summary>
    public static double Vendi(double[][] z, IEnumerable<int> idx)
    {
        int d = z[0].Length, n = 0;
        var c = new double[d, d];
        foreach (int i in idx)
        {
            double[] x = z[i];
            double norm = 0;
            for (int a = 0; a < d; a++) norm += x[a] * x[a];
            if (norm <= 0) continue;
            norm = 1 / norm;
            for (int a = 0; a < d; a++)
                for (int b = a; b < d; b++) c[a, b] += x[a] * x[b] * norm;
            n++;
        }
        if (n == 0) return 0;
        for (int a = 0; a < d; a++)
            for (int b = a; b < d; b++)
            {
                c[a, b] /= n;
                c[b, a] = c[a, b];
            }
        double h = 0;
        foreach (double l in JacobiEigenvalues(c))
            if (l > 1e-15) h -= l * DetMath.Log(l);
        return DetMath.Exp(h);
    }

    /// <summary>Eigenvalues of a symmetric matrix (cyclic Jacobi).</summary>
    public static double[] JacobiEigenvalues(double[,] m)
    {
        int d = m.GetLength(0);
        var a = (double[,])m.Clone();
        for (int sweep = 0; sweep < 100; sweep++)
        {
            double off = 0;
            for (int p = 0; p < d; p++)
                for (int q = p + 1; q < d; q++) off += a[p, q] * a[p, q];
            if (off < 1e-24) break;
            for (int p = 0; p < d; p++)
                for (int q = p + 1; q < d; q++)
                {
                    if (Math.Abs(a[p, q]) < 1e-300) continue;
                    double theta = (a[q, q] - a[p, p]) / (2 * a[p, q]);
                    double t = Math.Sign(theta) / (Math.Abs(theta) + Math.Sqrt(theta * theta + 1));
                    if (theta == 0) t = 1;
                    double cs = 1 / Math.Sqrt(t * t + 1), sn = t * cs;
                    for (int k = 0; k < d; k++)
                    {
                        double akp = a[k, p], akq = a[k, q];
                        a[k, p] = cs * akp - sn * akq;
                        a[k, q] = sn * akp + cs * akq;
                    }
                    for (int k = 0; k < d; k++)
                    {
                        double apk = a[p, k], aqk = a[q, k];
                        a[p, k] = cs * apk - sn * aqk;
                        a[q, k] = sn * apk + cs * aqk;
                    }
                }
        }
        var e = new double[d];
        for (int i = 0; i < d; i++) e[i] = a[i, i];
        return e;
    }

    /// <summary>Degrees 1-4 of an albedo power spectrum (mean removed, so degree 0 is empty): the hemisphere-to-province patterns.</summary>
    public const int LowDegreeMax = 4;

    /// <summary>The share of the albedo variance in degrees 1-<see cref="LowDegreeMax"/> (0 for a flat albedo).</summary>
    public static double LowDegreeShare(double[] power)
    {
        double total = 0, low = 0;
        for (int l = 1; l < power.Length; l++)
        {
            total += power[l];
            if (l <= LowDegreeMax) low += power[l];
        }
        return total > 0 ? low / total : 0;
    }

    /// <summary>The albedo power in degrees 1-<see cref="LowDegreeMax"/>.</summary>
    public static double LowDegreePower(double[] power)
    {
        double low = 0;
        for (int l = 1; l <= LowDegreeMax && l < power.Length; l++) low += power[l];
        return low;
    }

    private static double Median(double[] v)
    {
        var s = (double[])v.Clone();
        Array.Sort(s);
        return s.Length == 0 ? 0 : s[(s.Length - 1) / 2];
    }

    private static double Sd(double[] a)
    {
        if (a.Length == 0) return 0;
        double mean = a.Average();
        return Math.Sqrt(a.Select(x => (x - mean) * (x - mean)).Average());
    }
}
