using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Surface.Variety;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.GoldenCheck
{
    /// <summary>A body of a cost set: its address and its stratum (or, in a walk set, why it is there).</summary>
    public sealed class CostBodyRef
    {
        public CostBodyRef(Vbid id, string stratum)
        {
            Id = id ?? throw new ArgumentNullException(nameof(id));
            Stratum = stratum ?? throw new ArgumentNullException(nameof(stratum));
        }

        public Vbid Id { get; }
        public string Stratum { get; }
    }

    /// <summary>One stratum of a selection: bodies of it in the sample, its share of the sample, bodies taken.</summary>
    public sealed class CostStratum
    {
        public CostStratum(string name, int inSample, double share, int taken)
        {
            Name = name;
            InSample = inSample;
            Share = share;
            Taken = taken;
        }

        public string Name { get; }
        public int InSample { get; }
        public double Share { get; }
        public int Taken { get; }
    }

    /// <summary>A stratified set, the strata it was drawn from, and the walk set (the busiest bodies).</summary>
    public sealed class CostSelection
    {
        public CostSelection(int version, int systems, int sampleBodies, IReadOnlyList<CostBodyRef> set, IReadOnlyList<CostStratum> strata,
            IReadOnlyList<CostBodyRef> walk)
        {
            Version = version;
            Systems = systems;
            SampleBodies = sampleBodies;
            Set = set;
            Strata = strata;
            Walk = walk;
        }

        public int Version { get; }
        public int Systems { get; }
        public int SampleBodies { get; }
        public IReadOnlyList<CostBodyRef> Set { get; }
        public IReadOnlyList<CostStratum> Strata { get; }
        public IReadOnlyList<CostBodyRef> Walk { get; }
    }

    /// <summary>
    /// The cost harness's body sets (surface features plan, W2): a stratified set of solid bodies chosen at a given surface
    /// version, and a walk set of the bodies with the most placed features (B3 large features and B6 landforms), for the
    /// cost walk through overlapping caps.
    /// <para>The sample is the variety audit's reduced sample (<see cref="VarietySampler"/>, sample numbers
    /// 0-<see cref="VarietySampler.ReducedSystemsPerSeed"/> − 1 of each seed), mapped as the galaxy map maps it at the chosen
    /// surface version. Which body falls in which stratum is read from that version's surfaces, which never change once
    /// shipped, so any later build selects the same set at that version. A set is used by address: every build regenerates
    /// the same bodies, at its own version or a chosen one.</para>
    /// <para>Strata: until the planet state layer exists (wave 0, W4) a body's stratum is its class, the frozen L1-v4 key
    /// (kind × style, <see cref="LookKeyV4.Class"/>). W4 replaces <see cref="StratumOf"/> with the tectonic regime; the set
    /// committed in <c>tests/variety/cost-v4.txt</c> records which strata it used.</para>
    /// <para>Measurement only: never called by generation.</para>
    /// </summary>
    public static class CostSet
    {
        /// <summary>Bodies in a stratified set.</summary>
        public const int DefaultCount = 200;
        /// <summary>Every stratum gets at least this many bodies (or all it has), so rare strata are measured too.</summary>
        public const int MinPerStratum = 6;
        /// <summary>Bodies in a walk set chosen by placed-feature count (the four scaled-bench test bodies come on top).</summary>
        public const int DefaultWalkCount = 12;
        /// <summary>Walk-set bodies chosen from one stratum at most.</summary>
        public const int WalkPerStratum = 2;
        /// <summary>What <see cref="StratumOf"/> returns, recorded in a set file.</summary>
        public const string StrataName = "class (L1-v4 key: kind/style)";

        /// <summary>The texture plan's four test bodies (scaled bench; the mesa one is the busiest field met in game).</summary>
        public static readonly (ulong Seed, int Star, string Name, string Tag)[] ReferenceBodies =
        {
            (0x92678FBC1719A9CBUL, 6, "PG 420.0.0-6 b", "ref-mesa"), (0x92678FBC1719A9CBUL, 6, "PG 420.0.0-6 d II", "ref-crater"),
            (0x92678FBC1719A9CBUL, 8, "Jeivon", "ref-ice"), (0x92678FBC1719A9CBUL, 31, "PG 420.0.0-31 b", "ref-lava"),
        };

        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>A body's stratum. Version 4 and earlier: its class. (W4: the regime from the planet state.)</summary>
        public static string StratumOf(VarietyBody body, int version)
        {
            if (body == null) throw new ArgumentNullException(nameof(body));
            return LookKeyV4.Class(body.Surface);
        }

        /// <summary>Placed features of a surface: B3 volcanoes, basins and canyons plus B6 landforms (each one or more caps).</summary>
        public static int PlacedFeatures(SurfaceSpec s)
        {
            if (s == null) throw new ArgumentNullException(nameof(s));
            SurfaceFeatures f = s.Features;
            SurfaceLandforms l = s.Landforms;
            return f.VolcanoCount + f.BasinCount + f.CanyonCount + l.DuneFieldCount + l.MesaFieldCount + l.RiftCount + l.RayCraterCount +
                   l.VentFieldCount + l.LavaLakeCount;
        }

        /// <summary>
        /// Selects a stratified set of <paramref name="count"/> bodies and a walk set at surface <paramref name="version"/>, from
        /// the first <paramref name="systemsPerSeed"/> sampled systems of each audit seed.
        /// </summary>
        public static CostSelection Select(VarietySampler sampler, int version, int count = DefaultCount,
            int systemsPerSeed = VarietySampler.ReducedSystemsPerSeed, int walkCount = DefaultWalkCount)
        {
            if (sampler == null) throw new ArgumentNullException(nameof(sampler));
            if (count < 1) throw new ArgumentOutOfRangeException(nameof(count));
            var systems = new SystemGenerator(sampler.Parameters);
            var mapper = new KspMapper(ScaleProfile.Stock, PoolLimits.Default, appearance: true, surfaceVersion: version);
            int seeds = VarietySampler.Seeds.Count, total = seeds * systemsPerSeed;
            var slots = new IReadOnlyList<VarietyBody>[total];
            Parallel.For(0, total, i => slots[i] = sampler.Build(i / systemsPerSeed, i % systemsPerSeed, systems, mapper).Bodies);

            // Candidates in sample order (seed, sample number, mapped order); the slot order makes this independent of threads.
            var candidates = new List<(VarietyBody Body, string Stratum, ulong Order, int Placed)>();
            for (int i = 0; i < total; i++)
                foreach (VarietyBody b in slots[i])
                    candidates.Add((b, StratumOf(b, version), OrderOf(b.Ksp.Id), PlacedFeatures(b.Surface)));

            var byStratum = new SortedDictionary<string, List<(VarietyBody Body, string Stratum, ulong Order, int Placed)>>(StringComparer.Ordinal);
            foreach (var c in candidates)
            {
                if (!byStratum.TryGetValue(c.Stratum, out var list)) byStratum[c.Stratum] = list = new List<(VarietyBody, string, ulong, int)>();
                list.Add(c);
            }
            string[] names = byStratum.Keys.ToArray();
            int[] available = names.Select(n => byStratum[n].Count).ToArray();
            int[] quota = Quotas(available, count, MinPerStratum);

            var set = new List<CostBodyRef>();
            var strata = new List<CostStratum>();
            for (int s = 0; s < names.Length; s++)
            {
                // Within a stratum: by a hash of the address, so the bodies spread over seeds and the galaxy.
                foreach (var c in byStratum[names[s]].OrderBy(c => c.Order).ThenBy(c => c.Body.Ksp.Id.ToString(), StringComparer.Ordinal).Take(quota[s]))
                    set.Add(new CostBodyRef(c.Body.Ksp.Id, c.Stratum));
                strata.Add(new CostStratum(names[s], available[s], (double)available[s] / candidates.Count, quota[s]));
            }

            var walk = new List<CostBodyRef>();
            foreach (var (seed, star, name, tag) in ReferenceBodies)
            {
                Vbid? id = ReferenceBody(sampler.Parameters, seed, star, name, mapper);
                if (id != null) walk.Add(new CostBodyRef(id, tag));
            }
            // The busiest bodies, at most WalkPerStratum of a stratum, so the walk crosses every kind of crowding.
            var perStratum = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var c in candidates.OrderByDescending(c => c.Placed).ThenBy(c => c.Order).ThenBy(c => c.Body.Ksp.Id.ToString(), StringComparer.Ordinal))
            {
                if (walk.Count >= walkCount + ReferenceBodies.Length) break;
                if (walk.Any(w => w.Id.Equals(c.Body.Ksp.Id))) continue;
                perStratum.TryGetValue(c.Stratum, out int taken);
                if (taken >= WalkPerStratum) continue;
                perStratum[c.Stratum] = taken + 1;
                walk.Add(new CostBodyRef(c.Body.Ksp.Id, "busy-" + c.Placed.ToString(Inv) + " " + c.Stratum));
            }
            return new CostSelection(version, total, candidates.Count, set.AsReadOnly(), strata.AsReadOnly(), walk.AsReadOnly());
        }

        /// <summary>
        /// Bodies per stratum: every stratum gets <paramref name="minimum"/> (or all it has); the rest of <paramref name="count"/>
        /// goes in proportion to the strata's sizes, by largest remainder (ties to the lower index), never past a stratum's size.
        /// </summary>
        public static int[] Quotas(IReadOnlyList<int> available, int count, int minimum)
        {
            if (available == null) throw new ArgumentNullException(nameof(available));
            int n = available.Count;
            var q = new int[n];
            long all = 0;
            for (int s = 0; s < n; s++) all += available[s];
            if (all <= count)
            {
                for (int s = 0; s < n; s++) q[s] = available[s];
                return q;
            }
            int floor = Math.Min(minimum, n > 0 ? count / n : 0);
            int left = count;
            for (int s = 0; s < n; s++)
            {
                q[s] = Math.Min(available[s], floor);
                left -= q[s];
            }
            while (left > 0)
            {
                long room = 0;
                for (int s = 0; s < n; s++) if (q[s] < available[s]) room += available[s];
                if (room == 0) break;
                var remainder = new double[n];
                int given = 0;
                for (int s = 0; s < n; s++)
                {
                    if (q[s] >= available[s]) continue;
                    double ideal = (double)left * available[s] / room;
                    int whole = Math.Min(available[s] - q[s], (int)Math.Floor(ideal));
                    q[s] += whole;
                    given += whole;
                    remainder[s] = q[s] < available[s] ? ideal - Math.Floor(ideal) : -1;
                }
                left -= given;
                // One body each to the largest remainders; a pass that gives nothing whole still moves at least one body.
                foreach (int s in Enumerable.Range(0, n).OrderByDescending(s => remainder[s]).ThenBy(s => s))
                {
                    if (left == 0) break;
                    if (remainder[s] < 0 || q[s] >= available[s]) continue;
                    q[s]++;
                    left--;
                }
            }
            return q;
        }

        /// <summary>A stable order key for an address (FNV-1a over its canonical text, then mixed).</summary>
        public static ulong OrderOf(Vbid id)
        {
            if (id == null) throw new ArgumentNullException(nameof(id));
            ulong h = 14695981039346656037UL;
            foreach (char ch in id.ToString()) h = (h ^ ch) * 1099511628211UL;
            h ^= h >> 33;
            h *= 0xFF51AFD7ED558CCDUL;
            h ^= h >> 33;
            return h;
        }

        private static Vbid? ReferenceBody(GalaxyParameters p, ulong seed, int star, string name, KspMapper mapper)
        {
            var gen = new SectorGenerator(seed, p);
            var starId = new Vbid(seed, new SectorCoord(420, 0, 0), star);
            if (!GalaxyObjects.TrySystem(gen, new SystemGenerator(p), new RegionMap(seed, p), starId, out StarSystemData? sys) || sys == null) return null;
            foreach (KspBodySpec b in mapper.Map(sys).Bodies)
                if ((b.DisplayName ?? "").Replace("^N", "") == name && b.Appearance?.Surface != null) return b.Id;
            return null;
        }

        // ---- Set files: blocks of "name value" lines (the scorecard format, VarietyScorecard.Parse) ----

        /// <summary>The <c>[set]</c> and <c>[walkset]</c> blocks of a selection.</summary>
        public static string Format(CostSelection sel)
        {
            if (sel == null) throw new ArgumentNullException(nameof(sel));
            var sb = new StringBuilder();
            sb.Append("[set]\n");
            sb.Append("# The stratified set: strata from the bodies' surfaces at set.version; stratum lines: name, bodies in the sample, share of\n");
            sb.Append("# the sample, bodies taken (at least ").Append(MinPerStratum.ToString(Inv)).Append(" or all, the rest in proportion). Bodies by address.\n");
            sb.Append("set.version ").Append(sel.Version.ToString(Inv)).Append('\n');
            sb.Append("set.sample ").Append(VarietySampler.Seeds.Count.ToString(Inv)).Append(" seeds x ")
              .Append((sel.Systems / VarietySampler.Seeds.Count).ToString(Inv)).Append(" systems (VarietySampler), ")
              .Append(sel.SampleBodies.ToString(Inv)).Append(" solid bodies\n");
            sb.Append("set.strata ").Append(StrataName).Append('\n');
            sb.Append("set.bodies ").Append(sel.Set.Count.ToString(Inv)).Append('\n');
            foreach (CostStratum s in sel.Strata)
                sb.Append("stratum ").Append(s.Name).Append(' ').Append(s.InSample.ToString(Inv)).Append(' ')
                  .Append(s.Share.ToString("0.000000", Inv)).Append(' ').Append(s.Taken.ToString(Inv)).Append('\n');
            foreach (CostBodyRef b in sel.Set) sb.Append("body ").Append(b.Id).Append(' ').Append(b.Stratum).Append('\n');
            sb.Append("\n[walkset]\n");
            sb.Append("# The cost walk's bodies: the texture plan's four test bodies, then the sample's bodies with the most placed features.\n");
            sb.Append("set.version ").Append(sel.Version.ToString(Inv)).Append('\n');
            foreach (CostBodyRef b in sel.Walk) sb.Append("body ").Append(b.Id).Append(' ').Append(b.Stratum).Append('\n');
            return sb.ToString();
        }

        /// <summary>The bodies of block <paramref name="block"/> of a set file.</summary>
        public static IReadOnlyList<CostBodyRef> Read(string text, string block)
        {
            var blocks = VarietyScorecard.Parse(text);
            if (!blocks.TryGetValue(block, out var lines)) throw new FormatException("No [" + block + "] block.");
            var list = new List<CostBodyRef>();
            foreach (var kv in lines)
            {
                if (kv.Key != "body") continue;
                int space = kv.Value.IndexOf(' ');
                string id = space < 0 ? kv.Value : kv.Value.Substring(0, space);
                if (!Vbid.TryParse(id, out Vbid? v) || v == null) throw new FormatException("Not an address: " + id);
                list.Add(new CostBodyRef(v, space < 0 ? "" : kv.Value.Substring(space + 1)));
            }
            return list.AsReadOnly();
        }

        /// <summary>Stratum name → share of the sample, from a <c>[set]</c> block's stratum lines.</summary>
        public static IReadOnlyDictionary<string, double> Shares(string text, string block)
        {
            var blocks = VarietyScorecard.Parse(text);
            var shares = new Dictionary<string, double>(StringComparer.Ordinal);
            if (!blocks.TryGetValue(block, out var lines)) return shares;
            foreach (var kv in lines)
            {
                if (kv.Key != "stratum") continue;
                string[] p = kv.Value.Split(' ');
                if (p.Length >= 4) shares[p[0]] = double.Parse(p[2], Inv);
            }
            return shares;
        }

        /// <summary>The committed set file (tests/variety/cost-v4.txt) above <paramref name="from"/>, or null.</summary>
        public static string? FindCommitted(string from)
        {
            for (DirectoryInfo? d = new DirectoryInfo(from); d != null; d = d.Parent)
            {
                string path = Path.Combine(d.FullName, "tests", "variety", "cost-v4.txt");
                if (File.Exists(path)) return path;
            }
            return null;
        }

        /// <summary><c>--cost-set [out file|-] [--version N] [--count N] [--systems-per-seed N] [--walk N]</c>: selects and prints a set.</summary>
        public static int Run(string[] args)
        {
            string? path = null;
            int version = SurfaceGenerator.Version, count = DefaultCount, per = VarietySampler.ReducedSystemsPerSeed, walk = DefaultWalkCount;
            for (int i = 1; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "--version": version = int.Parse(args[++i], Inv); break;
                    case "--count": count = int.Parse(args[++i], Inv); break;
                    case "--systems-per-seed": per = int.Parse(args[++i], Inv); break;
                    case "--walk": walk = int.Parse(args[++i], Inv); break;
                    default: path = args[i]; break;
                }
            }
            CostSelection sel = Select(new VarietySampler(), version, count, per, walk);
            string text = Format(sel);
            if (path == null || path == "-") Console.Write(text);
            else
            {
                File.WriteAllText(path, text);
                Console.WriteLine("wrote " + path + ": " + sel.Set.Count + " bodies in " + sel.Strata.Count + " strata, " + sel.Walk.Count + " walk bodies");
            }
            return 0;
        }
    }
}
