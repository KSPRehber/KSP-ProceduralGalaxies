using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using ProceduralGalaxies.Core.Surface;

namespace ProceduralGalaxies.GoldenCheck
{
    /// <summary>
    /// The cost harness's drivers (surface features plan, W2; research 30 §8.7), built for the per-wave allowances, which are
    /// as small as run-to-run noise (±3 % on the mean, ±12 % on p99):
    /// <list type="bullet">
    /// <item><c>--cost-ab</c>: an interleaved A/B terrain bench of two builds (or one, or one build at two surface versions).
    /// Both builds run <c>--cost-serve</c> as children pinned to one core (<c>taskset</c>) and are driven in lockstep, body by
    /// body, A B then B A, for N rounds; per body the least (min-of-N) and the median of the rounds are kept, then the mean,
    /// p99 and worst over bodies, and the per-body paired difference B − A with its standard error.</item>
    /// <item><c>--cost-cmd</c>: the wall time of a whole GoldenCheck command (<c>--validate</c>, <c>--bench-scaled</c> ...) in
    /// two builds, alternating A B B A, least and median of N runs. Works with any build, also those from before W2.</item>
    /// </list>
    /// <para>Surface versions: each child runs at its own build's <see cref="SurfaceGenerator.Version"/> unless <c>--version N</c>
    /// (both), <c>--version-a N</c> or <c>--version-b N</c> asks for one. The driver's own version says nothing about the other
    /// build: a build under test that bumps the version must be timed at its new version. The report says which version each
    /// child ran; a build asked for a version it does not have refuses to start.</para>
    /// </summary>
    public static class CostAB
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        internal static readonly string[] AllMeasures = { "sample", "height", "ctor", "gen", "map", "globe", "walk" };

        private sealed class Child : IDisposable
        {
            public readonly string Name, Build;
            /// <summary>The surface version asked for on the command line, or null: the build's own.</summary>
            public readonly int? Asked;
            public readonly Process Process;
            public readonly List<(int Index, string Set, string Id, int System, string Digest, string Label)> Bodies =
                new List<(int, string, string, int, string, string)>();
            public string Ready = "";
            /// <summary>From the ready line: the surface version the child runs and its build's <see cref="SurfaceGenerator.Version"/>.</summary>
            public int Version, BuildVersion;

            /// <summary>Starts the build's cost server unpinned (loading runs side by side); <see cref="Pin"/> pins it after.</summary>
            public Child(string name, string build, int? asked, IEnumerable<string> args)
            {
                Name = name;
                Build = build;
                Asked = asked;
                Process = Process.Start(Launch(build, args, null, redirectInput: true)) ?? throw new InvalidOperationException("Could not start " + build);
                Process.StandardInput.AutoFlush = true;
            }

            public void ReadHeader()
            {
                string? line = Process.StandardOutput.ReadLine();
                if (line == null || !line.StartsWith("ready ", StringComparison.Ordinal))
                {
                    int? exit = null;
                    if (line == null && Process.WaitForExit(5_000)) exit = Process.ExitCode;
                    throw new InvalidOperationException(StartFailure(Name, Describe(Build), line, exit));
                }
                int? version = ReadyField(line, "version"), build = ReadyField(line, "build");
                if (version == null || build == null)
                    throw new InvalidOperationException("Build " + Name + " (" + Describe(Build) + ") names no surface version: " + line);
                if (Asked != null && version != Asked)
                    throw new InvalidOperationException("Build " + Name + " (" + Describe(Build) + ") was asked for surface version " + Asked + " and runs " + version + ".");
                Version = version.Value;
                BuildVersion = build.Value;
                Ready = line;
                while ((line = Process.StandardOutput.ReadLine()) != null && line != "end")
                {
                    string[] p = line.Split(new[] { ' ' }, 7);
                    Bodies.Add((int.Parse(p[1], Inv), p[2], p[3], int.Parse(p[4], Inv), p[5], p.Length > 6 ? p[6] : "-"));
                }
                if (line == null) throw new InvalidOperationException("Build " + Name + " stopped while listing its bodies.");
            }

            public string Ask(string command)
            {
                Process.StandardInput.WriteLine(command);
                string? answer = Process.StandardOutput.ReadLine();
                if (answer == null) throw new InvalidOperationException("Build " + Name + " stopped at \"" + command + "\".");
                if (answer.StartsWith("error", StringComparison.Ordinal)) throw new InvalidOperationException("Build " + Name + ": " + answer);
                return answer;
            }

            public void Dispose()
            {
                try
                {
                    if (!Process.HasExited)
                    {
                        Process.StandardInput.WriteLine("quit");
                        if (!Process.WaitForExit(10_000)) Process.Kill();
                    }
                }
                catch (InvalidOperationException) { }
                catch (IOException) { }
                Process.Dispose();
            }
        }

        // ---- --cost-ab ----

        public static int Run(string[] args)
        {
            string? b = null, a = "self", cpu = "2", outPath = null, title = null, tag = null;
            int rounds = 5, reps = 3, directions = CostBench.DefaultDirections, every = 1, restarts = 1;
            int? version = null, versionA = null, versionB = null;
            var sets = new List<string>();
            var measures = new List<string> { "sample", "ctor", "gen" };
            for (int i = 1; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "--a": a = args[++i]; break;
                    case "--rounds": rounds = int.Parse(args[++i], Inv); break;
                    case "--reps": reps = int.Parse(args[++i], Inv); break;
                    case "--restarts": restarts = Math.Max(1, int.Parse(args[++i], Inv)); break;
                    case "--cpu": cpu = args[++i] == "none" ? null : args[i]; break;
                    case "--version": version = int.Parse(args[++i], Inv); break;
                    case "--version-a": versionA = int.Parse(args[++i], Inv); break;
                    case "--version-b": versionB = int.Parse(args[++i], Inv); break;
                    case "--set": sets.Add(args[++i]); break;
                    case "--directions": directions = int.Parse(args[++i], Inv); break;
                    case "--every": every = Math.Max(1, int.Parse(args[++i], Inv)); break;
                    case "--measure":
                        measures = args[++i] == "all" ? AllMeasures.ToList() : args[i].Split(',').ToList();
                        foreach (string m in measures)
                            if (!AllMeasures.Contains(m)) throw new ArgumentException("Unknown measure " + m + " (" + string.Join(",", AllMeasures) + ")");
                        break;
                    case "--out": outPath = args[++i]; break;
                    case "--title": title = args[++i]; break;
                    case "--tag": tag = args[++i]; break;
                    default:
                        if (args[i].StartsWith("--", StringComparison.Ordinal)) throw new ArgumentException("Unknown option " + args[i]);
                        b = args[i];
                        break;
                }
            }
            if (b == "none") b = null;
            if (sets.Count == 0)
            {
                sets.Add("golden");
                string? committed = CostSet.FindCommitted(Directory.GetCurrentDirectory()) ?? CostSet.FindCommitted(AppDomain.CurrentDomain.BaseDirectory);
                if (committed != null) sets.Add(committed + ":set");
            }
            sets = sets.Select(s => s == "golden" ? s : Path.GetFullPath(CostBench.SplitSpec(s).Path) + ":" + CostBench.SplitSpec(s).Block).ToList();

            // A version only when one is asked for: otherwise each child runs its own build's version (this build's constant
            // says nothing about the other's).
            var builds = new List<(string Name, string Build, int? Version)> { ("a", a, versionA ?? version) };
            if (b != null) builds.Add(("b", b, versionB ?? version));

            // Each restart starts fresh children (a process's code and heap layout shifts its speed by a few tenths of a
            // per cent, the same for every body); rounds of all restarts pool into one list per body.
            int total = rounds * restarts;
            List<Child>? first = null;
            var picked = new Dictionary<string, List<int>>();
            var results = builds.Select(_ => measures.ToDictionary(m => m, m => new Dictionary<int, string[][]>())).ToList();
            var sw = Stopwatch.StartNew();
            for (int restart = 0; restart < restarts; restart++)
            {
                var children = new List<Child>();
                try
                {
                    foreach (var (name, build, v) in builds)
                    {
                        Console.Error.WriteLine("starting " + name + ": " + Describe(build) + " at " + (v != null ? "surface version " + v + " (asked)" : "its own surface version") +
                                                (cpu != null ? " on CPU " + cpu : "") + (restarts > 1 ? ", start " + (restart + 1) + " of " + restarts : ""));
                        children.Add(new Child(name, build, v, ServeArgs(v, directions, sets)));
                    }
                    foreach (Child c in children) c.ReadHeader();
                    if (first == null)
                    {
                        foreach (Child c in children)
                            Console.Error.WriteLine(c.Name + ": " + c.Bodies.Count + " bodies at surface version " + c.Version + " (" + VersionOrigin(c.Asked, c.BuildVersion) + ")");
                        string? note = VersionNote(children.Select(c => (c.Name, c.Asked, c.Version)).ToList());
                        if (note != null) Console.Error.WriteLine("note: " + note);
                    }
                    // Measuring starts when all are ready, every child pinned to the one core (all its threads; threads it
                    // starts later inherit the pin).
                    if (cpu != null)
                        foreach (Child c in children) Pin(c.Process.Id, cpu);
                    List<Child> reference = first ?? children;
                    int n = reference[0].Bodies.Count;
                    foreach (Child c in children)
                        if (c.Bodies.Count != n || Enumerable.Range(0, n).Any(i => c.Bodies[i].Id != reference[0].Bodies[i].Id))
                            throw new InvalidOperationException("The builds loaded different bodies (" +
                                                                string.Join(", ", children.Select(x => x.Name + " " + x.Bodies.Count + " at surface version " + x.Version)) +
                                                                "; a set body without a surface at a version is skipped, see the children's messages above).");
                    if (first == null)
                    {
                        first = children;
                        // Which bodies each measure visits: every k-th of each set; "map" once per system.
                        foreach (string m in measures)
                        {
                            var list = new List<int>();
                            var seenSystem = new HashSet<int>();
                            var posInSet = new Dictionary<string, int>();
                            for (int i = 0; i < n; i++)
                            {
                                var body = children[0].Bodies[i];
                                posInSet.TryGetValue(body.Set, out int pos);
                                posInSet[body.Set] = pos + 1;
                                if (pos % every != 0) continue;
                                if (m == "map" && !seenSystem.Add(body.System)) continue;
                                list.Add(i);
                            }
                            picked[m] = list;
                        }
                    }

                    // results[child][measure][body][round] -> the answer's fields
                    for (int r = 0; r < rounds; r++)
                    {
                        int round = restart * rounds + r;
                        foreach (string m in measures)
                        {
                            List<int> list = picked[m];
                            for (int k = 0; k < list.Count; k++)
                            {
                                int i = list[k];
                                string command = m + " " + i.ToString(Inv) + (m == "sample" || m == "height" || m == "globe" ? "" : " " + reps.ToString(Inv));
                                // A B, then B A on the next body or round: the first to run after the other's turn alternates.
                                for (int q = 0; q < children.Count; q++)
                                {
                                    int c = (round + k) % 2 == 0 ? q : children.Count - 1 - q;
                                    if (!results[c][m].TryGetValue(i, out string[][]? perRound)) results[c][m][i] = perRound = new string[total][];
                                    perRound[round] = children[c].Ask(command).Split(' ');
                                }
                            }
                        }
                        Console.Error.WriteLine("round " + (round + 1) + " of " + total + " done, " + sw.Elapsed.TotalSeconds.ToString("0", Inv) + " s");
                    }
                }
                finally
                {
                    foreach (Child c in children) c.Dispose();
                }
            }

            tag ??= first![0].Ready.Contains("runtime Mono") ? "mono" : "net";
            string report = Report(title, tag, builds, first!, sets, measures, picked, results, total, restarts, reps, directions, cpu, every);
            Console.Write(report);
            if (outPath != null)
            {
                File.WriteAllText(outPath, report);
                Console.Error.WriteLine("wrote " + outPath);
            }
            return 0;
        }

        private static string Report(string? title, string tag, List<(string Name, string Build, int? Version)> builds, List<Child> children, List<string> sets,
            List<string> measures, Dictionary<string, List<int>> picked, List<Dictionary<string, Dictionary<int, string[][]>>> results, int rounds,
            int restarts, int reps, int directions, string? cpu, int every)
        {
            var sb = new StringBuilder();
            sb.Append("# ").Append(title ?? "cost harness: --cost-ab").Append('\n');
            sb.Append("# ").Append(DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm", Inv)).Append(" UTC; ").Append(Environment.ProcessorCount.ToString(Inv))
              .Append(" logical processors; children pinned to ").Append(cpu != null ? "CPU " + cpu : "no CPU").Append("; ").Append(rounds.ToString(Inv))
              .Append(" interleaved rounds").Append(restarts > 1 ? " (" + restarts.ToString(Inv) + " fresh starts of the builds)" : "").Append("; ").Append(directions.ToString(Inv)).Append(" directions per body; repeats inside a timing ")
              .Append(reps.ToString(Inv)).Append(every > 1 ? "; every " + every.ToString(Inv) + "th body of each set" : "").Append('\n');
            for (int c = 0; c < children.Count; c++)
                sb.Append("# ").Append(builds[c].Name).Append(": ").Append(Describe(builds[c].Build)).Append(" | ").Append(children[c].Ready).Append('\n');
            sb.Append("# surface versions: ").Append(string.Join(", ", children.Select(c => c.Name + " " + c.Version.ToString(Inv) + " (" + VersionOrigin(c.Asked, c.BuildVersion) + ")")))
              .Append('\n');
            string? note = VersionNote(children.Select(c => (c.Name, c.Asked, c.Version)).ToList());
            if (note != null) sb.Append("# note: ").Append(note).Append('\n');
            if (children.Count == 2)
            {
                int same = Enumerable.Range(0, children[0].Bodies.Count).Count(i => children[0].Bodies[i].Digest == children[1].Bodies[i].Digest);
                sb.Append("# surfaces identical in a and b (digest): ").Append(same.ToString(Inv)).Append(" of ").Append(children[0].Bodies.Count.ToString(Inv)).Append('\n');
            }
            sb.Append("# Per body: min = least of the rounds, med = median of the rounds; then over bodies: mean, p50, p99 (sorted value at\n");
            sb.Append("# floor(0.99 (n - 1)), as --bench-terrain) and max. delta = b - a per body, paired: mean ± standard error, p99 and max of b\n");
            sb.Append("# minus those of a. Units: sample, height, walk µs per point; ctor µs; gen, map, globe ms. wmean: mean weighted by the\n");
            sb.Append("# strata's shares of the sample (the set file's stratum lines), an estimate for the whole galaxy. walk: per body the mean\n");
            sb.Append("# over the walk, the worst segment of 16 neighbouring points (the worst point as a quad meets it; the 6 µs bar) and\n");
            sb.Append("# where, and the worst single point re-timed alone (runs warmer, so lower); each the least of the rounds. material*:\n");
            sb.Append("# the same walk with Sample(..., out GroundMaterial), the ground map's call (as --bench-groundmap times it).\n");

            var bodies = children[0].Bodies;
            foreach (string set in bodies.Select(x => x.Set).Distinct())
            {
                sb.Append("\n[").Append(set).Append('.').Append(tag).Append("]\n");
                string? spec = sets.FirstOrDefault(s => s != "golden" && CostBench.SplitSpec(s).Block == set);
                IReadOnlyDictionary<string, double> shares = spec != null
                    ? CostSet.Shares(File.ReadAllText(CostBench.SplitSpec(spec).Path), set)
                    : new Dictionary<string, double>();
                foreach (string m in measures)
                {
                    int[] idx = picked[m].Where(i => bodies[i].Set == set).ToArray();
                    if (idx.Length == 0) continue;
                    var weights = Weights(idx.Select(i => bodies[i].Label).ToArray(), shares);
                    sb.Append(m).Append(".bodies ").Append(idx.Length.ToString(Inv)).Append('\n');
                    if (m == "walk")
                    {
                        WalkLines(sb, children, results, idx, rounds, bodies);
                        continue;
                    }
                    int fields = m == "map" ? 2 : 1;
                    for (int f = 0; f < fields; f++)
                    {
                        string name = m == "map" ? (f == 0 ? "map.looks" : "map.bare") : m;
                        var perChild = new List<(double[] Min, double[] Med)>();
                        for (int c = 0; c < children.Count; c++)
                        {
                            double[] min = new double[idx.Length], med = new double[idx.Length];
                            for (int j = 0; j < idx.Length; j++)
                            {
                                double[] v = results[c][m][idx[j]].Select(x => Parse(x[f])).ToArray();
                                min[j] = Min(v);
                                med[j] = Median(v);
                            }
                            perChild.Add((min, med));
                            sb.Append(children[c].Name).Append('.').Append(name).Append(".min ").Append(Summary(min, weights)).Append('\n');
                            sb.Append(children[c].Name).Append('.').Append(name).Append(".med ").Append(Summary(med, weights)).Append('\n');
                        }
                        if (children.Count == 2)
                        {
                            sb.Append("delta.").Append(name).Append(".min ").Append(Delta(perChild[0].Min, perChild[1].Min)).Append('\n');
                            sb.Append("delta.").Append(name).Append(".med ").Append(Delta(perChild[0].Med, perChild[1].Med)).Append('\n');
                            if (restarts > 1)
                            {
                                // Each start's own mean paired difference (per body the least of that start's rounds): their
                                // spread is the process-to-process part of the noise, which a standard error over bodies misses.
                                int per = rounds / restarts;
                                sb.Append("delta.").Append(name).Append(".starts");
                                for (int st = 0; st < restarts; st++)
                                {
                                    var d = new double[idx.Length];
                                    for (int j = 0; j < idx.Length; j++)
                                        d[j] = Min(results[1][m][idx[j]].Skip(st * per).Take(per).Select(x => Parse(x[f])).ToArray()) -
                                               Min(results[0][m][idx[j]].Skip(st * per).Take(per).Select(x => Parse(x[f])).ToArray());
                                    sb.Append(' ').Append(Signed(Mean(d)));
                                }
                                sb.Append('\n');
                            }
                        }
                        if (m == "sample" || m == "height")
                            for (int c = 0; c < children.Count; c++)
                            {
                                sb.Append(children[c].Name).Append('.').Append(name).Append(".rounds");
                                for (int r = 0; r < rounds; r++)
                                    sb.Append(' ').Append(Mean(idx.Select(i => Parse(results[c][m][i][r][f])).ToArray()).ToString("0.0000", Inv));
                                sb.Append('\n');
                            }
                        if (m == "sample")
                            for (int c = 0; c < children.Count; c++)
                            {
                                int worst = 0;
                                for (int j = 1; j < idx.Length; j++) if (perChild[c].Min[j] > perChild[c].Min[worst]) worst = j;
                                sb.Append(children[c].Name).Append(".sample.worst ").Append(bodies[idx[worst]].Id).Append(' ').Append(bodies[idx[worst]].Label)
                                  .Append(' ').Append(perChild[c].Min[worst].ToString("0.0000", Inv)).Append('\n');
                            }
                    }
                }
            }
            return sb.ToString();
        }

        private static void WalkLines(StringBuilder sb, List<Child> children, List<Dictionary<string, Dictionary<int, string[][]>>> results, int[] idx,
            int rounds, List<(int Index, string Set, string Id, int System, string Digest, string Label)> bodies)
        {
            for (int c = 0; c < children.Count; c++)
            {
                double[] mean = new double[idx.Length], seg = new double[idx.Length], point = new double[idx.Length];
                double[] meanMat = new double[idx.Length], segMat = new double[idx.Length];
                bool material = true;
                double worst = 0;
                string where = "";
                for (int j = 0; j < idx.Length; j++)
                {
                    string[][] rs = results[c]["walk"][idx[j]];
                    mean[j] = Min(rs.Select(x => Parse(x[3])).ToArray());
                    point[j] = Min(rs.Select(x => Parse(x[5])).ToArray());
                    // Children from before the material walk answer nine fields.
                    material &= rs.All(x => x.Length > 10);
                    if (material)
                    {
                        meanMat[j] = Min(rs.Select(x => Parse(x[9])).ToArray());
                        segMat[j] = Min(rs.Select(x => Parse(x[10])).ToArray());
                    }
                    // The worst segment: least over rounds (a spike in one round is noise), placed where that round found it.
                    int best = 0;
                    for (int r = 1; r < rounds; r++) if (Parse(rs[r][4]) < Parse(rs[best][4])) best = r;
                    seg[j] = Parse(rs[best][4]);
                    string[] w = rs[best];
                    string at = w[6] + " " + w[7] + " " + (w.Length > 8 ? w[8] : "-");
                    sb.Append(children[c].Name).Append(".walk.body ").Append(bodies[idx[j]].Id).Append(" caps ").Append(w[0]).Append(" pairs ").Append(w[1])
                      .Append(" points ").Append(w[2]).Append(" mean ").Append(mean[j].ToString("0.0000", Inv)).Append(" worst ")
                      .Append(seg[j].ToString("0.0000", Inv)).Append(" at ").Append(at).Append(" point ").Append(point[j].ToString("0.0000", Inv))
                      .Append(material ? " material mean " + meanMat[j].ToString("0.0000", Inv) + " worst " + segMat[j].ToString("0.0000", Inv) : "")
                      .Append(" | ").Append(bodies[idx[j]].Label).Append('\n');
                    if (seg[j] > worst)
                    {
                        worst = seg[j];
                        where = bodies[idx[j]].Id + " at " + at;
                    }
                }
                sb.Append(children[c].Name).Append(".walk.mean ").Append(Summary(mean, null)).Append('\n');
                sb.Append(children[c].Name).Append(".walk.worst ").Append(Summary(seg, null)).Append('\n');
                sb.Append(children[c].Name).Append(".walk.point ").Append(Summary(point, null)).Append('\n');
                if (material)
                {
                    sb.Append(children[c].Name).Append(".walk.materialMean ").Append(Summary(meanMat, null)).Append('\n');
                    sb.Append(children[c].Name).Append(".walk.materialWorst ").Append(Summary(segMat, null)).Append('\n');
                }
                sb.Append(children[c].Name).Append(".walk.worstAt ").Append(worst.ToString("0.0000", Inv)).Append(' ').Append(where).Append('\n');
            }
        }

        /// <summary>Per-body weights: each stratum's share split over its bodies here; null without shares.</summary>
        public static double[]? Weights(string[] labels, IReadOnlyDictionary<string, double> shares)
        {
            if (shares.Count == 0) return null;
            var count = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (string l in labels) count[l] = count.TryGetValue(l, out int k) ? k + 1 : 1;
            var w = new double[labels.Length];
            for (int i = 0; i < labels.Length; i++)
            {
                if (!shares.TryGetValue(labels[i], out double s)) return null;
                w[i] = s / count[labels[i]];
            }
            return w;
        }

        /// <summary>"mean m p50 x p99 y max z" (and "wmean w" with weights).</summary>
        public static string Summary(double[] v, double[]? weights)
        {
            string s = "mean " + Mean(v).ToString("0.0000", Inv) + " p50 " + Percentile(v, 0.5).ToString("0.0000", Inv) + " p99 " +
                       Percentile(v, 0.99).ToString("0.0000", Inv) + " max " + Max(v).ToString("0.0000", Inv);
            if (weights != null)
            {
                double sw = 0, sx = 0;
                for (int i = 0; i < v.Length; i++)
                {
                    sw += weights[i];
                    sx += weights[i] * v[i];
                }
                s += " wmean " + (sx / sw).ToString("0.0000", Inv);
            }
            return s;
        }

        /// <summary>Paired b − a: "mean d ± se p99 dp max dm rel r %".</summary>
        public static string Delta(double[] a, double[] b)
        {
            int n = a.Length;
            var d = new double[n];
            for (int i = 0; i < n; i++) d[i] = b[i] - a[i];
            double mean = Mean(d), var = 0;
            foreach (double x in d) var += (x - mean) * (x - mean);
            double se = n > 1 ? Math.Sqrt(var / (n - 1) / n) : double.NaN;
            double rel = 100 * (Mean(b) - Mean(a)) / Mean(a);
            return "mean " + Signed(mean) + " ± " + se.ToString("0.0000", Inv) + " p99 " + Signed(Percentile(b, 0.99) - Percentile(a, 0.99)) +
                   " max " + Signed(Max(b) - Max(a)) + " rel " + (rel >= 0 ? "+" : "") + rel.ToString("0.00", Inv) + " %";
        }

        private static string Signed(double v) => (v >= 0 ? "+" : "") + v.ToString("0.0000", Inv);

        public static double Mean(double[] v)
        {
            if (v.Length == 0) return double.NaN;
            double s = 0;
            foreach (double x in v) s += x;
            return s / v.Length;
        }

        public static double Min(double[] v) => v.Length == 0 ? double.NaN : v.Min();
        public static double Max(double[] v) => v.Length == 0 ? double.NaN : v.Max();

        /// <summary>The median (the mean of the middle two for an even count).</summary>
        public static double Median(double[] v)
        {
            if (v.Length == 0) return double.NaN;
            double[] s = v.OrderBy(x => x).ToArray();
            int h = s.Length / 2;
            return s.Length % 2 == 1 ? s[h] : 0.5 * (s[h - 1] + s[h]);
        }

        /// <summary>The sorted value at floor(q (n − 1)): <c>--bench-terrain</c>'s p99, so numbers compare with earlier runs.</summary>
        public static double Percentile(double[] v, double q)
        {
            if (v.Length == 0) return double.NaN;
            double[] s = v.OrderBy(x => x).ToArray();
            return s[(int)(q * (s.Length - 1))];
        }

        private static double Parse(string s) => s == "nan" ? double.NaN : double.Parse(s, Inv);

        // ---- Children and their surface versions ----

        /// <summary>
        /// A child's <c>--cost-serve</c> arguments: <c>--version</c> only when <paramref name="version"/> was asked for, so that
        /// otherwise the child runs at its own build's version.
        /// </summary>
        public static List<string> ServeArgs(int? version, int directions, IEnumerable<string> sets)
        {
            var args = new List<string> { "--cost-serve" };
            if (version != null) args.AddRange(new[] { "--version", version.Value.ToString(Inv) });
            args.AddRange(new[] { "--directions", directions.ToString(Inv) });
            foreach (string s in sets) args.AddRange(new[] { "--set", s });
            return args;
        }

        /// <summary>The number after <paramref name="key"/> in a child's ready line (<c>build</c>, <c>version</c> ...), or null.</summary>
        public static int? ReadyField(string ready, string key)
        {
            string[] p = ready.Split(' ');
            for (int i = 0; i + 1 < p.Length; i++)
                if (p[i] == key && int.TryParse(p[i + 1], NumberStyles.Integer, Inv, out int v)) return v;
            return null;
        }

        /// <summary>Where a child's surface version came from, for the report: asked for, or its build's own.</summary>
        public static string VersionOrigin(int? asked, int build) =>
            asked != null ? "asked; build " + build.ToString(Inv) : "the build's own";

        /// <summary>A warning when a and b run different surface versions that were not both asked for, else null.</summary>
        public static string? VersionNote(IReadOnlyList<(string Name, int? Asked, int Version)> children)
        {
            if (children.Count != 2 || children[0].Version == children[1].Version) return null;
            if (children[0].Asked != null && children[1].Asked != null) return null;
            return children[0].Name + " and " + children[1].Name + " run different surface versions (" + children[0].Version.ToString(Inv) + " and " +
                   children[1].Version.ToString(Inv) + "), not both asked for: the deltas include the change of version. --version N times both at N.";
        }

        /// <summary>
        /// Why a child gave no ready line: <paramref name="line"/> is its first line of output (null: none) and
        /// <paramref name="exit"/> its exit code if it has stopped.
        /// </summary>
        public static string StartFailure(string name, string build, string? line, int? exit)
        {
            string who = "Build " + name + " (" + build + ")";
            if (line == null)
                return who + " stopped before starting the cost server" + (exit != null ? " (exit code " + exit.Value.ToString(Inv) + ")" : "") +
                       "; its error output is above.";
            if (line.StartsWith("error ", StringComparison.Ordinal))
            {
                string why = line.Substring("error ".Length);
                return who + " refused to start the cost server: " + why +
                       (why.StartsWith("surface version ", StringComparison.Ordinal)
                           ? ". Leave out --version, --version-a and --version-b to run each build at its own version, or ask each for one it has."
                           : ".");
            }
            return who + " did not start the cost server (builds from before surface features W2 have no --cost-serve); it printed: " + line;
        }

        // ---- --cost-cmd ----

        /// <summary>
        /// <c>--cost-cmd [b build|none] [--a build] [--rounds 3] [--cpu c|none] [--out file] -- &lt;GoldenCheck arguments&gt;</c>:
        /// wall time of the command in each build, A B B A ..., least and median of the rounds. Not pinned by default (the
        /// commands it is for use every core).
        /// </summary>
        public static int Command(string[] args)
        {
            string? b = null, a = "self", cpu = null, outPath = null, tag = null;
            int rounds = 3;
            int dash = Array.IndexOf(args, "--");
            if (dash < 0 || dash == args.Length - 1) throw new ArgumentException("--cost-cmd needs the command after \"--\".");
            for (int i = 1; i < dash; i++)
            {
                switch (args[i])
                {
                    case "--a": a = args[++i]; break;
                    case "--rounds": rounds = int.Parse(args[++i], Inv); break;
                    case "--cpu": cpu = args[++i] == "none" ? null : args[i]; break;
                    case "--out": outPath = args[++i]; break;
                    case "--tag": tag = args[++i]; break;
                    default: b = args[i]; break;
                }
            }
            if (b == "none") b = null;
            string[] command = args.Skip(dash + 1).ToArray();
            var builds = new List<(string Name, string Build)> { ("a", a) };
            if (b != null) builds.Add(("b", b));
            var times = builds.Select(_ => new List<double>()).ToList();
            var last = new string[builds.Count];
            var lastOutput = new string[builds.Count];
            for (int r = 0; r < rounds; r++)
                for (int q = 0; q < builds.Count; q++)
                {
                    int c = r % 2 == 0 ? q : builds.Count - 1 - q;
                    ProcessStartInfo psi = Launch(builds[c].Build, command, cpu, redirectInput: false);
                    var sw = Stopwatch.StartNew();
                    using (Process p = Process.Start(psi) ?? throw new InvalidOperationException("Could not start " + builds[c].Build))
                    {
                        string output = p.StandardOutput.ReadToEnd();
                        p.WaitForExit();
                        lastOutput[c] = output;
                        double s = sw.Elapsed.TotalSeconds;
                        times[c].Add(s);
                        string[] lines = output.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
                        last[c] = "exit " + p.ExitCode.ToString(Inv) + ": " + (lines.Length > 0 ? lines[lines.Length - 1].Trim() : "");
                        Console.Error.WriteLine(builds[c].Name + " round " + (r + 1) + ": " + s.ToString("0.0", Inv) + " s, " + last[c]);
                    }
                }
            var sb = new StringBuilder();
            sb.Append('[').Append(tag ?? "cmd." + command[0].TrimStart('-')).Append("]\n");
            sb.Append("# cost harness: --cost-cmd ").Append(string.Join(" ", command)).Append("; wall seconds, ").Append(rounds.ToString(Inv))
              .Append(" alternating rounds, ").Append(cpu != null ? "pinned to CPU " + cpu : "every core").Append("; ")
              .Append(DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm", Inv)).Append(" UTC\n");
            for (int c = 0; c < builds.Count; c++)
            {
                double[] t = times[c].ToArray();
                sb.Append("# ").Append(builds[c].Name).Append(": ").Append(Describe(builds[c].Build)).Append(" | ").Append(last[c]).Append('\n');
                foreach (string line in (lastOutput[c] ?? "").Split('\n'))
                    if (line.Trim().Length > 0) sb.Append("#   ").Append(line.TrimEnd('\r')).Append('\n');
                sb.Append(builds[c].Name).Append(".wall min ").Append(Min(t).ToString("0.00", Inv)).Append(" med ").Append(Median(t).ToString("0.00", Inv))
                  .Append(" max ").Append(Max(t).ToString("0.00", Inv)).Append(" runs ").Append(string.Join(" ", t.Select(x => x.ToString("0.00", Inv)))).Append('\n');
            }
            if (builds.Count == 2)
            {
                double a0 = Min(times[0].ToArray()), b0 = Min(times[1].ToArray()), a1 = Median(times[0].ToArray()), b1 = Median(times[1].ToArray());
                sb.Append("delta.wall min ").Append(((b0 - a0) / a0 * 100).ToString("+0.0;-0.0", Inv)).Append(" % med ")
                  .Append(((b1 - a1) / a1 * 100).ToString("+0.0;-0.0", Inv)).Append(" %\n");
            }
            Console.Write(sb.ToString());
            if (outPath != null) File.WriteAllText(outPath, sb.ToString());
            return 0;
        }

        // ---- Launching builds ----

        /// <summary>
        /// How to run GoldenCheck of <paramref name="build"/>: <c>self</c> (this build, on this runtime), a <c>.exe</c> (net48, under
        /// Mono off Windows) or a <c>.dll</c> (net8.0, under <c>dotnet</c>); pinned to <paramref name="cpu"/> with <c>taskset</c> where
        /// it exists (Linux).
        /// </summary>
        internal static ProcessStartInfo Launch(string build, IEnumerable<string> args, string? cpu, bool redirectInput)
        {
            string path = build == "self" ? typeof(Program).Assembly.Location : Path.GetFullPath(build);
            bool mono = Type.GetType("Mono.Runtime") != null;
            bool windows = Path.DirectorySeparatorChar == '\\';
            var argv = new List<string>();
            string file;
            if (build == "self" ? !mono : path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            {
                file = "dotnet";
                argv.Add(path);
            }
            else if (windows) file = path;
            else
            {
                file = "mono";
                argv.Add(path);
            }
            argv.AddRange(args);
            if (cpu != null && File.Exists("/usr/bin/taskset"))
            {
                argv.InsertRange(0, new[] { "-c", cpu, file });
                file = "/usr/bin/taskset";
            }
            else if (cpu != null) Console.Error.WriteLine("no taskset here: the build runs unpinned");
            return new ProcessStartInfo(file, string.Join(" ", argv.Select(Quote)))
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardInput = redirectInput,
                CreateNoWindow = true,
            };
        }

        /// <summary>Pins every thread of process <paramref name="pid"/> to <paramref name="cpu"/> (<c>taskset -a -p</c>, Linux).</summary>
        private static void Pin(int pid, string cpu)
        {
            if (!File.Exists("/usr/bin/taskset"))
            {
                Console.Error.WriteLine("no taskset here: the builds run unpinned");
                return;
            }
            var psi = new ProcessStartInfo("/usr/bin/taskset", "-a -p -c " + cpu + " " + pid.ToString(Inv))
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                CreateNoWindow = true,
            };
            using Process p = Process.Start(psi) ?? throw new InvalidOperationException("Could not start taskset");
            p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            if (p.ExitCode != 0) throw new InvalidOperationException("taskset could not pin process " + pid + " to CPU " + cpu);
        }

        /// <summary>A build for the report, relative to the working directory when inside it (reports get committed).</summary>
        private static string Describe(string build) => build == "self" ? "this build (" + Relative(typeof(Program).Assembly.Location) + ")" : Relative(Path.GetFullPath(build));

        private static string Relative(string path)
        {
            string here = Path.GetFullPath(Directory.GetCurrentDirectory()).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return path.StartsWith(here, StringComparison.Ordinal) ? path.Substring(here.Length) : path;
        }

        private static string Quote(string s) =>
            s.Length > 0 && s.IndexOfAny(new[] { ' ', '"', '\t', '\'' }) < 0 ? s : "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
    }
}
