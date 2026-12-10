using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.GoldenCheck
{
    /// <summary>A body the cost harness measures: its generated data, its mapping and surface at the chosen version.</summary>
    public sealed class CostBody
    {
        internal CostBody(string set, string label, Vbid id, int system, StarSystemData sys, BodyData body, KspBodySpec ksp, SurfaceSpec surface)
        {
            Set = set;
            Label = label;
            Id = id;
            System = system;
            StarSystem = sys;
            Body = body;
            Ksp = ksp;
            Surface = surface;
        }

        /// <summary>The set it came from ("golden", "set", "walkset" ...).</summary>
        public string Set { get; }
        /// <summary>Its stratum or walk label.</summary>
        public string Label { get; }
        public Vbid Id { get; }
        /// <summary>Index of its system among the loaded ones; bodies of one system share it.</summary>
        public int System { get; }
        public StarSystemData StarSystem { get; }
        public BodyData Body { get; }
        public KspBodySpec Ksp { get; }
        public SurfaceSpec Surface { get; }
    }

    /// <summary>
    /// The measurements of the cost harness (surface features plan, W2) on loaded bodies, one call per body: the terrain field
    /// per point (<see cref="TerrainField.Sample"/>, <see cref="TerrainField.Height"/>) over Fibonacci directions, the field's
    /// constructor, <see cref="SurfaceGenerator.Generate"/>, the mapper per system with and without looks, the galaxy map's
    /// globe (<see cref="SurfaceTextures.Build"/> 512 wide, colour only, as <c>MapWorker</c> builds it) and the cost walk
    /// (<see cref="CostWalk"/>). Single-threaded except the globe (whose <c>Parallel.For</c> stays on the pinned core).
    /// No allocation inside the timed point loops.
    /// </summary>
    public sealed class CostBench
    {
        /// <summary>Directions per body for the per-point timings: the old <c>--bench-terrain</c> default, so numbers compare.</summary>
        public const int DefaultDirections = 2000;
        /// <summary>The galaxy map's everyday globe width (<c>MapWorker.BodyTextureWidth</c>).</summary>
        public const int GlobeWidth = 512;
        /// <summary>The mapper's clearance under the space threshold (<c>KspMapper.TerrainClearanceM</c>), for <see cref="Generate"/>'s span cap.</summary>
        private const double TerrainClearanceM = 1000;

        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        private readonly List<CostBody> _bodies;
        private readonly TerrainField[] _fields;
        private readonly double[] _dirs;
        private readonly int _version;
        private readonly KspMapper _mapper, _bare;
        /// <summary>Per body: the allowOcean argument that reproduces the mapped surface, or null when no direct call does.</summary>
        private readonly bool?[] _ocean;
        private readonly CostWalk?[] _walks;
        private double _sink;

        public CostBench(IReadOnlyList<CostBody> bodies, int version, int directions = DefaultDirections)
        {
            if (bodies == null) throw new ArgumentNullException(nameof(bodies));
            if (directions < 1) throw new ArgumentOutOfRangeException(nameof(directions));
            _bodies = new List<CostBody>(bodies);
            _version = version;
            _mapper = new KspMapper(ScaleProfile.Stock, PoolLimits.Default, appearance: true, surfaceVersion: version);
            _bare = new KspMapper(ScaleProfile.Stock, PoolLimits.Default, appearance: false, surfaceVersion: version);
            _fields = new TerrainField[_bodies.Count];
            _ocean = new bool?[_bodies.Count];
            _walks = new CostWalk?[_bodies.Count];
            for (int i = 0; i < _fields.Length; i++) _fields[i] = new TerrainField(_bodies[i].Surface);
            _dirs = new double[3 * directions];
            for (int i = 0; i < directions; i++)
                SurfaceGenerator.FibonacciDirection(i, directions, out _dirs[3 * i], out _dirs[3 * i + 1], out _dirs[3 * i + 2]);
        }

        public IReadOnlyList<CostBody> Bodies => _bodies;
        public int Directions => _dirs.Length / 3;
        public int Version => _version;
        /// <summary>A checksum of every timed result, so no loop is optimised away.</summary>
        public double Sink => _sink;

        /// <summary>The digest of body <paramref name="i"/>'s surface (<see cref="SurfaceDigest.Of"/>): equal digests, same terrain.</summary>
        public ulong Digest(int i) => SurfaceDigest.Of(_bodies[i].Surface);

        /// <summary>Runs every point loop briefly so the JIT has compiled them before anything is timed.</summary>
        public void WarmUp()
        {
            for (int i = 0; i < _fields.Length; i++)
            {
                TerrainField f = _fields[i];
                for (int k = 0; k < Math.Min(64, Directions); k++)
                {
                    _sink += f.Sample(_dirs[3 * k], _dirs[3 * k + 1], _dirs[3 * k + 2]).R;
                    _sink += f.Height(_dirs[3 * k], _dirs[3 * k + 1], _dirs[3 * k + 2]);
                    _sink += f.Sample(_dirs[3 * k], _dirs[3 * k + 1], _dirs[3 * k + 2], out GroundMaterial m).G + m.Fines; // the walk's ground map call
                }
            }
        }

        /// <summary><see cref="TerrainField.Sample"/>, µs per point, one pass over the directions.</summary>
        public double Sample(int i)
        {
            TerrainField f = _fields[i];
            double[] d = _dirs;
            int n = d.Length / 3;
            double sink = 0;
            var sw = Stopwatch.StartNew();
            for (int k = 0; k < n; k++) sink += f.Sample(d[3 * k], d[3 * k + 1], d[3 * k + 2]).R;
            double us = sw.Elapsed.TotalMilliseconds * 1000 / n;
            _sink += sink;
            return us;
        }

        /// <summary><see cref="TerrainField.Height"/>, µs per point, one pass over the directions.</summary>
        public double Height(int i)
        {
            TerrainField f = _fields[i];
            double[] d = _dirs;
            int n = d.Length / 3;
            double sink = 0;
            var sw = Stopwatch.StartNew();
            for (int k = 0; k < n; k++) sink += f.Height(d[3 * k], d[3 * k + 1], d[3 * k + 2]);
            double us = sw.Elapsed.TotalMilliseconds * 1000 / n;
            _sink += sink;
            return us;
        }

        /// <summary>The <see cref="TerrainField"/> constructor, µs, the least of <paramref name="reps"/> builds.</summary>
        public double Constructor(int i, int reps)
        {
            SurfaceSpec s = _bodies[i].Surface;
            double best = double.MaxValue;
            for (int r = 0; r < Math.Max(1, reps); r++)
            {
                var sw = Stopwatch.StartNew();
                var f = new TerrainField(s);
                double us = sw.Elapsed.TotalMilliseconds * 1000;
                _sink += f.RawMaxM;
                if (us < best) best = us;
            }
            return best;
        }

        /// <summary>
        /// <see cref="SurfaceGenerator.Generate"/> called as the mapper calls it, ms, the least of <paramref name="reps"/>; NaN when
        /// no direct call reproduces the mapped surface (the mapper then passes something this harness does not, e.g. a
        /// planet-state context: use <see cref="Map"/>).
        /// </summary>
        public double Generate(int i, int reps)
        {
            CostBody b = _bodies[i];
            bool? ocean = OceanArgument(i);
            if (ocean == null) return double.NaN;
            double span = MaxSpan(b.Ksp);
            double best = double.MaxValue;
            for (int r = 0; r < Math.Max(1, reps); r++)
            {
                var sw = Stopwatch.StartNew();
                SurfaceSpec? s = SurfaceGenerator.Generate(b.Body, b.Ksp, ocean.Value, span, _version);
                double ms = sw.Elapsed.TotalMilliseconds;
                _sink += s?.MaxHeightM ?? 0;
                if (ms < best) best = ms;
            }
            return best;
        }

        /// <summary>
        /// The mapper on body <paramref name="i"/>'s whole system, ms, the least of <paramref name="reps"/>: with looks (every
        /// surface, sky and, from wave 0 W4, the planet state) and without; the difference is what looks cost per system.
        /// </summary>
        public (double Looks, double Bare) Map(int i, int reps)
        {
            StarSystemData sys = _bodies[i].StarSystem;
            double looks = double.MaxValue, bare = double.MaxValue;
            for (int r = 0; r < Math.Max(1, reps); r++)
            {
                var sw = Stopwatch.StartNew();
                MaterializeSpec a = _mapper.Map(sys);
                double ms = sw.Elapsed.TotalMilliseconds;
                _sink += a.Bodies.Count;
                if (ms < looks) looks = ms;
                sw.Restart();
                MaterializeSpec b = _bare.Map(sys);
                ms = sw.Elapsed.TotalMilliseconds;
                _sink += b.Bodies.Count;
                if (ms < bare) bare = ms;
            }
            return (looks, bare);
        }

        /// <summary>The galaxy map's globe of body <paramref name="i"/> (field built, 512-wide colour map, compressed), ms.</summary>
        public double Globe(int i)
        {
            var sw = Stopwatch.StartNew();
            SurfaceTextureData t = SurfaceTextures.Build(new TerrainField(_bodies[i].Surface), GlobeWidth, normals: false);
            double ms = sw.Elapsed.TotalMilliseconds;
            _sink += t.Color.Length;
            return ms;
        }

        /// <summary>The cost walk through body <paramref name="i"/>'s caps (paths built on first use, then reused).</summary>
        public CostWalkResult Walk(int i, int reps)
        {
            CostWalk w = _walks[i] ??= new CostWalk(_fields[i]);
            CostWalkResult r = w.Run(reps);
            _sink += w.Sink;
            return r;
        }

        /// <summary>The mapper's height-span cap for a body (<c>KspMapper.MapBody</c>: half the room inside the SOI).</summary>
        internal static double MaxSpan(KspBodySpec k) => Math.Max(1000, (0.5 * (k.SphereOfInfluenceM - k.RadiusM) - 3 * TerrainClearanceM) / 1.1);

        /// <summary>
        /// The ocean argument the mapper passed for body <paramref name="i"/>: the one whose direct <see cref="SurfaceGenerator.Generate"/>
        /// reproduces the mapped surface's digest; null when neither does.
        /// </summary>
        public bool? OceanArgument(int i)
        {
            if (_ocean[i] != null) return _ocean[i];
            CostBody b = _bodies[i];
            ulong want = SurfaceDigest.Of(b.Surface);
            foreach (bool ocean in new[] { true, false })
            {
                SurfaceSpec? s = SurfaceGenerator.Generate(b.Body, b.Ksp, ocean, MaxSpan(b.Ksp), _version);
                if (s != null && SurfaceDigest.Of(s) == want) return _ocean[i] = ocean;
            }
            return null;
        }

        // ---- Loading bodies ----

        /// <summary>
        /// The golden systems' solid bodies (<see cref="Golden.SystemsForSurfaces"/>, the old <c>--bench-terrain</c>'s set) mapped at
        /// surface <paramref name="version"/>.
        /// </summary>
        public static List<CostBody> Golden(int version)
        {
            var list = new List<CostBody>();
            var mapper = new KspMapper(ScaleProfile.Stock, PoolLimits.Default, appearance: true, surfaceVersion: version);
            int system = 0;
            foreach (var (sys, pinned) in GoldenCheck.Golden.SystemsForSurfaces())
            {
                MaterializeSpec spec = version == SurfaceGenerator.Version ? pinned : mapper.Map(sys);
                foreach (var (k, s) in SurfaceDigest.Surfaces(spec))
                {
                    BodyData? b = Find(sys, k.Id);
                    if (b != null) list.Add(new CostBody("golden", k.Role.ToString(), k.Id, system, sys, b, k, s));
                }
                system++;
            }
            return list;
        }

        /// <summary>
        /// The bodies at <paramref name="refs"/>' addresses, each system generated through the resolver and mapped at surface
        /// <paramref name="version"/> once; bodies that no longer map to a surface are skipped (and reported on stderr).
        /// </summary>
        public static List<CostBody> Resolve(string set, IReadOnlyList<CostBodyRef> refs, int version, int firstSystem = 0)
        {
            if (refs == null) throw new ArgumentNullException(nameof(refs));
            var p = GalaxyParameters.Default;
            var systems = new SystemGenerator(p);
            var mapper = new KspMapper(ScaleProfile.Stock, PoolLimits.Default, appearance: true, surfaceVersion: version);
            var gens = new Dictionary<ulong, (SectorGenerator Gen, RegionMap Regions)>();
            var mapped = new Dictionary<string, (int System, StarSystemData Sys, MaterializeSpec Spec)>(StringComparer.Ordinal);
            var list = new List<CostBody>();
            int next = firstSystem;
            foreach (CostBodyRef r in refs)
            {
                var star = new Vbid(r.Id.Seed, r.Id.Sector, r.Id.StarIndex);
                string key = star.ToString();
                if (!mapped.TryGetValue(key, out var m))
                {
                    if (!gens.TryGetValue(star.Seed, out var g)) gens[star.Seed] = g = (new SectorGenerator(star.Seed, p), new RegionMap(star.Seed, p));
                    if (!GalaxyObjects.TrySystem(g.Gen, systems, g.Regions, star, out StarSystemData? sys) || sys == null)
                    {
                        Console.Error.WriteLine("cost set: no system at " + star);
                        continue;
                    }
                    mapped[key] = m = (next++, sys, mapper.Map(sys));
                }
                KspBodySpec? k = null;
                foreach (KspBodySpec b in m.Spec.Bodies) if (b.Id.Equals(r.Id)) k = b;
                BodyData? body = Find(m.Sys, r.Id);
                if (k?.Appearance?.Surface == null || body == null)
                {
                    Console.Error.WriteLine("cost set: " + r.Id + " has no surface at version " + version);
                    continue;
                }
                list.Add(new CostBody(set, r.Stratum, r.Id, m.System, m.Sys, body, k, k.Appearance.Surface));
            }
            return list;
        }

        /// <summary>
        /// Bodies of a set named on the command line: <c>golden</c>, or <c>&lt;file&gt;[:block]</c> (block <c>set</c> by default),
        /// e.g. <c>tests/variety/cost-v4.txt:walkset</c>.
        /// </summary>
        public static List<CostBody> Load(string spec, int version, int firstSystem)
        {
            if (spec == "golden") return Golden(version);
            var (path, block) = SplitSpec(spec);
            return Resolve(block, CostSet.Read(File.ReadAllText(path), block), version, firstSystem);
        }

        /// <summary>A set file argument's path and block: <c>&lt;file&gt;[:block]</c>, block <c>set</c> when none is named.</summary>
        public static (string Path, string Block) SplitSpec(string spec)
        {
            if (spec == null) throw new ArgumentNullException(nameof(spec));
            int colon = spec.LastIndexOf(':');
            if (colon > 1 && !File.Exists(spec)) return (spec.Substring(0, colon), spec.Substring(colon + 1)); // "C:\..." keeps its drive letter
            return (spec, "set");
        }

        private static BodyData? Find(StarSystemData sys, Vbid id)
        {
            foreach (BodyData p in sys.Planets)
            {
                if (p.Id.Equals(id)) return p;
                foreach (BodyData m in p.Moons)
                    if (m.Id.Equals(id)) return m;
            }
            return null;
        }

        internal static string F(double v, string format = "0.0000") => double.IsNaN(v) ? "nan" : v.ToString(format, Inv);
    }
}
