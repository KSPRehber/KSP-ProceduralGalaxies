using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using ProceduralGalaxies.Core.Surface;

namespace ProceduralGalaxies.GoldenCheck
{
    /// <summary>
    /// <c>--cost-serve</c>: the child side of the cost harness (surface features plan, W2). It loads the bodies of its sets at
    /// one surface version, warms up the JIT, prints them, then answers one measurement per line on stdin, so that
    /// <c>--cost-ab</c> can drive two builds in lockstep on one pinned core: body by body, A then B then B then A, so that
    /// drift (clock, heat, other load) falls on both builds alike. Every later build keeps this protocol, so any two builds
    /// from W2 on can be compared.
    /// <para>Arguments: <c>[--version N] [--directions N] [--set golden|&lt;file&gt;[:block]] ...</c></para>
    /// <para>Start-up output: <c>ready &lt;bodies&gt; runtime &lt;name&gt; build &lt;SurfaceGenerator.Version&gt; version &lt;N&gt;
    /// directions &lt;N&gt;</c>, then <c>body &lt;i&gt; &lt;set&gt; &lt;address&gt; &lt;system&gt; &lt;surface digest&gt;
    /// &lt;label&gt;</c> per body, then <c>end</c>.</para>
    /// <para>Commands and answers (µs per point unless said): <c>sample i</c>, <c>height i</c>; <c>ctor i reps</c> (µs per
    /// constructor); <c>gen i reps</c> (ms per <see cref="SurfaceGenerator.Generate"/>, <c>nan</c> when a direct call cannot
    /// reproduce the mapping); <c>map i reps</c> (ms per system with looks, then without); <c>globe i</c> (ms per
    /// 512-wide globe); <c>walk i reps</c> (caps, overlapping pairs, points, mean, worst segment, worst point, the worst
    /// segment's latitude, longitude and path, then the mean and worst segment of the ground map's call with materials); <c>quit</c>. A failed command answers <c>error &lt;message&gt;</c>.</para>
    /// </summary>
    public static class CostServe
    {
        public const string ProtocolVersion = "1";

        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static int Run(string[] args) => Serve(args, Console.In, Console.Out);

        /// <summary>The server loop, on any reader and writer (tests drive it in-process).</summary>
        public static int Serve(string[] args, TextReader input, TextWriter output)
        {
            int version = SurfaceGenerator.Version, directions = CostBench.DefaultDirections;
            var sets = new List<string>();
            for (int i = 1; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "--version": version = int.Parse(args[++i], Inv); break;
                    case "--directions": directions = int.Parse(args[++i], Inv); break;
                    case "--set": sets.Add(args[++i]); break;
                    default:
                        Console.Error.WriteLine("--cost-serve: unknown argument " + args[i]);
                        return 2;
                }
            }
            if (sets.Count == 0) sets.Add("golden");
            var bodies = new List<CostBody>();
            foreach (string s in sets)
            {
                int first = 0;
                foreach (CostBody b in bodies) first = Math.Max(first, b.System + 1);
                bodies.AddRange(CostBench.Load(s, version, first));
            }
            var bench = new CostBench(bodies, version, directions);
            bench.WarmUp();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            output.WriteLine("ready " + bodies.Count.ToString(Inv) + " runtime " + Program.RuntimeName().Replace(' ', '_') + " build " +
                             SurfaceGenerator.Version.ToString(Inv) + " version " + version.ToString(Inv) + " directions " +
                             directions.ToString(Inv) + " protocol " + ProtocolVersion);
            for (int i = 0; i < bodies.Count; i++)
            {
                CostBody b = bodies[i];
                output.WriteLine("body " + i.ToString(Inv) + " " + b.Set + " " + b.Id + " " + b.System.ToString(Inv) + " " +
                                 bench.Digest(i).ToString("X16", Inv) + " " + (b.Label.Length > 0 ? b.Label : "-"));
            }
            output.WriteLine("end");
            output.Flush();

            string? line;
            while ((line = input.ReadLine()) != null)
            {
                string[] p = line.Trim().Split(' ');
                if (p.Length == 0 || p[0].Length == 0) continue;
                if (p[0] == "quit") break;
                string answer;
                try
                {
                    int i = p.Length > 1 ? int.Parse(p[1], Inv) : -1;
                    int reps = p.Length > 2 ? int.Parse(p[2], Inv) : 1;
                    if (i < 0 || i >= bodies.Count) throw new ArgumentOutOfRangeException("body", "no body " + i);
                    switch (p[0])
                    {
                        case "sample": answer = CostBench.F(bench.Sample(i)); break;
                        case "height": answer = CostBench.F(bench.Height(i)); break;
                        case "ctor": answer = CostBench.F(bench.Constructor(i, reps), "0.00"); break;
                        case "gen": answer = CostBench.F(bench.Generate(i, reps), "0.000"); break;
                        case "map":
                            var (looks, bare) = bench.Map(i, reps);
                            answer = CostBench.F(looks, "0.000") + " " + CostBench.F(bare, "0.000");
                            break;
                        case "globe": answer = CostBench.F(bench.Globe(i), "0.00"); break;
                        case "walk":
                            CostWalkResult w = bench.Walk(i, reps);
                            answer = w.Caps.ToString(Inv) + " " + w.Pairs.ToString(Inv) + " " + w.Points.ToString(Inv) + " " + CostBench.F(w.MeanUs) +
                                     " " + CostBench.F(w.WorstSegmentUs) + " " + CostBench.F(w.WorstPointUs) + " " + CostBench.F(w.WorstLatDeg, "0.00") +
                                     " " + CostBench.F(w.WorstLonDeg, "0.00") + " " + (w.WorstPath.Length > 0 ? w.WorstPath.Replace(' ', '_') : "-") +
                                     " " + CostBench.F(w.MeanMaterialUs) + " " + CostBench.F(w.WorstMaterialUs);
                            break;
                        default: answer = "error unknown command " + p[0]; break;
                    }
                }
                catch (Exception e) when (e is FormatException || e is ArgumentException || e is InvalidOperationException)
                {
                    answer = "error " + e.Message.Replace('\n', ' ');
                }
                output.WriteLine(answer);
                output.Flush();
            }
            if (bench.Sink == 12345.678) Console.Error.WriteLine("(sink)"); // keeps the timed results alive
            return 0;
        }
    }
}
