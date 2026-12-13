using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.GoldenCheck
{
    /// <summary>
    /// Frozen KSP mapping pins (surface features plan, wave 0, W3). A system with vessels parked on it is mapped again with the
    /// mapper and surface versions it was parked with (<see cref="SystemPin"/>), so what those versions produce must never
    /// change: <c>tests/pins/mapper-v&lt;N&gt;.txt</c> holds the golden systems (<see cref="Golden.SystemsForSurfaces"/>) mapped at
    /// mapper version N under three pool limits (<see cref="Pools"/>) and every surface version shipped with it, one digest per
    /// block of golden systems. The file is written when mapper version N ships and only grows after that (a later surface
    /// version adds its blocks); <c>MapperPinTests</c> and <c>GoldenCheck --mapper-pins &lt;file&gt;</c> (under .NET and Mono)
    /// check every line of it. The digest covers every mapped value the save stores for a body, the stored surface
    /// (<see cref="SurfaceDigest.Of"/>: spec, biomes and 16 terrain samples) and the mapper's issues (which bodies were dropped
    /// and why).
    /// </summary>
    public static class MapperPins
    {
        /// <summary>
        /// The pool limits the pins are taken under: today's group, a tight pool (drops, an ocean world in a solid slot, the
        /// smallest moons left out, no companion slot, a small ProxyStar sphere) and a roomy one (every body fits; the galactic
        /// centre's sphere). A later mapper version that changes slot assignment must leave every pinned block as it is.
        /// </summary>
        public static readonly IReadOnlyList<(string Name, PoolLimits Limits)> Pools = new (string, PoolLimits)[]
        {
            ("default", PoolLimits.Default),
            ("tight", new PoolLimits(maxGiantPlanets: 1, maxSolidPlanets: 2, maxOceanPlanets: 0, maxMoons: 3, maxCompanions: 0,
                proxySphereOfInfluenceM: 1e12)),
            ("roomy", new PoolLimits(maxGiantPlanets: 64, maxSolidPlanets: 64, maxOceanPlanets: 64, maxMoons: 1000, maxCompanions: 1,
                proxySphereOfInfluenceM: 5e13)),
        };

        private const string VersionHeader = "# mapperVersion ";

        /// <summary>Where the frozen file of <paramref name="mapperVersion"/> lives, relative to the repository root.</summary>
        public static string RelativePath(int mapperVersion) =>
            Path.Combine("tests", "pins", "mapper-v" + mapperVersion.ToString(CultureInfo.InvariantCulture) + ".txt");

        /// <summary>The surface versions this build can pin: every supported one.</summary>
        public static IReadOnlyList<int> SupportedSurfaceVersions()
        {
            var list = new List<int>();
            for (int v = SurfaceGenerator.MinSupportedVersion; v <= SurfaceGenerator.Version; v++) list.Add(v);
            return list;
        }

        /// <summary>The file text for <paramref name="mapperVersion"/> over <paramref name="surfaceVersions"/>.</summary>
        public static string Render(int mapperVersion, IReadOnlyList<int> surfaceVersions)
        {
            var sb = new StringBuilder();
            sb.Append(VersionHeader).Append(mapperVersion.ToString(CultureInfo.InvariantCulture)).Append('\n');
            sb.Append("# KSP mapping pins (surface features plan W3): the golden systems mapped at this mapper version, per pool and surface\n");
            sb.Append("# version. Frozen: written once with GoldenCheck --mapper-pins <file> -write when the version ships, then only grown\n");
            sb.Append("# (a new surface version's blocks). Pools: default = PoolLimits.Default; tight = 1 giant, 2 solid, 0 ocean planets,\n");
            sb.Append("# 3 moons, no companion, ProxyStar SOI 1e12 m; roomy = 64 of each planet kind, 1000 moons, 1 companion, 5e13 m.\n");
            sb.Append("# pool surfaceVersion seed sector stars digest bodies solidBodies issues\n");
            foreach ((string pool, _) in Pools)
                foreach (int sv in surfaceVersions)
                    foreach (string line in BlockLines(mapperVersion, pool, sv)) sb.Append(line).Append('\n');
            return sb.ToString();
        }

        /// <summary>The frozen file's mapper version (its first line), or -1 when it has none.</summary>
        public static int VersionOf(string text)
        {
            foreach (string raw in text.Replace("\r\n", "\n").Split('\n'))
            {
                if (!raw.StartsWith(VersionHeader, StringComparison.Ordinal)) continue;
                return int.TryParse(raw.Substring(VersionHeader.Length).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : -1;
            }
            return -1;
        }

        /// <summary>
        /// Every block line of a frozen file this build does not reproduce, as "expected / actual" pairs; empty when all match.
        /// Throws when the file names no mapper version, an unsupported one, or a pool or surface version this build lacks.
        /// </summary>
        public static List<string> Mismatches(string text, out int mapperVersion, out int blocks)
        {
            mapperVersion = VersionOf(text);
            if (mapperVersion < 0) throw new InvalidDataException("no '" + VersionHeader.Trim() + " N' line");
            if (!KspMapper.Supports(mapperVersion))
                throw new InvalidDataException("mapper version " + mapperVersion + " is not supported by this build (" +
                                               KspMapper.MinSupportedVersion + "-" + KspMapper.Version + ")");
            var frozen = new List<string>();
            var wanted = new List<(string Pool, int Surface)>();
            foreach (string raw in text.Replace("\r\n", "\n").Split('\n'))
            {
                if (raw.Length == 0 || raw[0] == '#') continue;
                string[] f = raw.Split(' ');
                if (f.Length != 9 || !int.TryParse(f[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int sv))
                    throw new InvalidDataException("bad pin line: " + raw);
                frozen.Add(raw);
                if (!wanted.Contains((f[0], sv))) wanted.Add((f[0], sv));
            }
            var actual = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach ((string pool, int sv) in wanted)
            {
                if (sv < SurfaceGenerator.MinSupportedVersion || sv > SurfaceGenerator.Version)
                    throw new InvalidDataException("surface version " + sv + " is not supported by this build");
                foreach (string line in BlockLines(mapperVersion, pool, sv)) actual[Key(line)] = line;
            }
            blocks = frozen.Count;
            var bad = new List<string>();
            foreach (string line in frozen)
            {
                string got = actual.TryGetValue(Key(line), out string? a) ? a : "<no such block>";
                if (got != line) bad.Add("  expected: " + line + "\n  actual:   " + got);
            }
            return bad;
        }

        /// <summary>
        /// The pools and surface versions ("pool surfaceVersion") a frozen file must hold but does not. Only the file of today's
        /// mapper (<see cref="KspMapper.Version"/>) grows: while it is current, a vessel can be parked at any surface version this
        /// build supports, so the file needs blocks for each, every pool (the surface version 5 bump of wave 1 fails here until
        /// <c>GoldenCheck --mapper-pins tests/pins/mapper-v5.txt -write</c> adds its blocks). An older mapper's file is complete
        /// as frozen: no build pairs it with a later surface version. Empty when complete.
        /// </summary>
        public static List<string> MissingBlocks(string text)
        {
            var missing = new List<string>();
            if (VersionOf(text) != KspMapper.Version) return missing;
            var held = new HashSet<string>(StringComparer.Ordinal);
            foreach (string raw in text.Replace("\r\n", "\n").Split('\n'))
            {
                if (raw.Length == 0 || raw[0] == '#') continue;
                string[] f = raw.Split(' ');
                if (f.Length >= 2) held.Add(f[0] + " " + f[1]);
            }
            foreach ((string pool, _) in Pools)
                foreach (int sv in SupportedSurfaceVersions())
                {
                    string key = pool + " " + sv.ToString(CultureInfo.InvariantCulture);
                    if (!held.Contains(key)) missing.Add(key);
                }
            return missing;
        }

        /// <summary>One line per block of golden systems (a seed and a sector of <see cref="Golden"/>'s system cases).</summary>
        public static IEnumerable<string> BlockLines(int mapperVersion, string pool, int surfaceVersion)
        {
            var (systems, digests) = Digests(mapperVersion, pool, surfaceVersion);
            int i = 0;
            while (i < systems.Count)
            {
                Vbid first = systems[i].Star.Id;
                ulong h = 0x4D41_5050_494E_0001UL;
                int stars = 0, bodies = 0, solid = 0, issues = 0, lo = int.MaxValue, hi = int.MinValue;
                for (; i < systems.Count && SameBlock(systems[i].Star.Id, first); i++)
                {
                    h = AddressHash.Combine(h, digests[i].Digest);
                    stars++;
                    bodies += digests[i].Bodies;
                    solid += digests[i].Solid;
                    issues += digests[i].Issues;
                    lo = Math.Min(lo, systems[i].Star.Id.StarIndex);
                    hi = Math.Max(hi, systems[i].Star.Id.StarIndex);
                }
                yield return pool + " " + surfaceVersion.ToString(CultureInfo.InvariantCulture) + " " +
                             first.Seed.ToString("X16", CultureInfo.InvariantCulture) + " " + first.Sector + " " +
                             lo.ToString(CultureInfo.InvariantCulture) + "-" + hi.ToString(CultureInfo.InvariantCulture) + " " +
                             h.ToString("X16", CultureInfo.InvariantCulture) + " " + bodies.ToString(CultureInfo.InvariantCulture) + " " +
                             solid.ToString(CultureInfo.InvariantCulture) + " " + issues.ToString(CultureInfo.InvariantCulture);
            }
        }

        /// <summary>One line per golden system, to find which system of a mismatched block moved (diff two builds' output).</summary>
        public static IEnumerable<string> SystemLines(int mapperVersion, string pool, int surfaceVersion)
        {
            var (systems, digests) = Digests(mapperVersion, pool, surfaceVersion);
            for (int i = 0; i < systems.Count; i++)
                yield return pool + " " + surfaceVersion.ToString(CultureInfo.InvariantCulture) + " " + systems[i].Star.Id + " " +
                             digests[i].Digest.ToString("X16", CultureInfo.InvariantCulture) + " " +
                             digests[i].Bodies.ToString(CultureInfo.InvariantCulture) + " " +
                             digests[i].Solid.ToString(CultureInfo.InvariantCulture) + " " +
                             digests[i].Issues.ToString(CultureInfo.InvariantCulture);
        }

        private static bool SameBlock(Vbid a, Vbid b) => a.Seed == b.Seed && a.Sector.Equals(b.Sector);

        private static string Key(string line)
        {
            string[] f = line.Split(' ');
            return f.Length >= 5 ? f[0] + " " + f[1] + " " + f[2] + " " + f[3] + " " + f[4] : line;
        }

        private static PoolLimits PoolNamed(string name)
        {
            foreach ((string n, PoolLimits limits) in Pools)
                if (n == name) return limits;
            throw new InvalidDataException("unknown pool '" + name + "'");
        }

        /// <summary>
        /// Every golden system mapped at the pin, digested on worker threads (each system alone, so the order is fixed). Each
        /// system gets a mapper of its own, as the game builds one per regeneration: a later mapper version that keeps state in
        /// the mapper (a cache) cannot make the pins depend on which systems a thread mapped before.
        /// </summary>
        private static (IReadOnlyList<StarSystemData> Systems, (ulong Digest, int Bodies, int Solid, int Issues)[] Digests) Digests(
            int mapperVersion, string pool, int surfaceVersion)
        {
            var systems = new List<StarSystemData>();
            foreach (var (sys, _) in Golden.SystemsForSurfaces()) systems.Add(sys);
            var pin = new SystemPin(surfaceVersion, mapperVersion);
            PoolLimits limits = PoolNamed(pool);
            pin.Mapper(ScaleProfile.Stock, limits); // an unsupported pin throws here, on the calling thread
            var digests = new (ulong, int, int, int)[systems.Count];
            Parallel.For(0, systems.Count, i =>
            {
                MaterializeSpec spec = pin.Mapper(ScaleProfile.Stock, limits).Map(systems[i]);
                int solid = 0;
                ulong h = Of(spec);
                foreach (var (_, surface) in SurfaceDigest.Surfaces(spec))
                {
                    h = AddressHash.Combine(h, SurfaceDigest.Of(surface));
                    solid++;
                }
                digests[i] = (h, spec.Bodies.Count, solid, spec.Issues.Count);
            });
            return (systems, digests);
        }

        /// <summary>
        /// A mapped system's digest: the golden file's (<see cref="SystemDigest.Of(MaterializeSpec)"/>, issues included) plus the
        /// mapped values it leaves out, so that every value the save stores for a body is covered.
        /// </summary>
        public static ulong Of(MaterializeSpec m)
        {
            ulong h = SystemDigest.Of(m);
            h = AddressHash.Combine(h, m.CompanionIsVisualOnly ? 1UL : 0UL);
            foreach (KspBodySpec b in m.Bodies)
            {
                h = Str(h, b.DisplayName ?? "");
                h = Str(h, b.Parent?.ToString() ?? "");
                h = AddressHash.Combine(h, b.BodyKind.HasValue ? (ulong)b.BodyKind.Value + 1 : 0UL);
                h = AddressHash.Combine(h, (b.HasSolidSurface ? 1UL : 0UL) | (b.TidallyLocked ? 2UL : 0UL));
                h = D(h, b.AxialTiltDeg);
                h = D(h, b.FlyingAltitudeThresholdM);
                if (b.Orbit != null)
                {
                    h = D(h, b.Orbit.AscendingNodeDeg);
                    h = D(h, b.Orbit.ArgPeriapsisDeg);
                    h = D(h, b.Orbit.MeanAnomalyAtEpochRad);
                }
                KspAtmosphereSpec? a = b.Atmosphere;
                if (a != null)
                {
                    h = D(D(D(D(h, a.PressureSeaLevelKPa), a.TemperatureSeaLevelK), a.MolarMass), a.AdiabaticIndex);
                    h = AddressHash.Combine(h, a.ContainsOxygen ? 1UL : 0UL);
                    h = Keys(h, a.PressureCurve);
                    h = Keys(h, a.TemperatureCurve);
                    KspTemperatureOffsets? t = a.TemperatureOffsets;
                    if (t != null)
                        foreach (var curve in new[] { t.LatitudeBias, t.LatitudeSunMult, t.AxialSunBias, t.AxialSunMult, t.AltitudeSunMult, t.EccentricityBias })
                            h = Keys(h, curve);
                }
                if (b.Star != null)
                {
                    h = D(D(h, b.Star.TemperatureK), b.Star.LuminosityW);
                    h = AddressHash.Combine(h, (ulong)b.Star.Kind);
                }
                AtmosphereLook? sky = b.Appearance?.Atmosphere;
                if (sky != null)
                {
                    h = D(D(D(h, sky.SkyColor.R), sky.SkyColor.G), sky.SkyColor.B);
                    h = AddressHash.Combine(h, (ulong)sky.RulesVersion);
                }
                RingLook? ring = b.Appearance?.Ring;
                if (ring != null) h = D(D(D(D(h, ring.Color.R), ring.Color.G), ring.Color.B), ring.ForwardScatter);
            }
            return h;
        }

        private static ulong Keys(ulong h, IReadOnlyList<CurveKey> keys)
        {
            foreach (CurveKey k in keys) h = D(D(D(D(h, k.Time), k.Value), k.InTangent), k.OutTangent);
            return AddressHash.Combine(h, (ulong)keys.Count);
        }

        private static ulong D(ulong h, double v) => AddressHash.Combine(h, BitConverter.DoubleToInt64Bits(v));

        private static ulong Str(ulong h, string s)
        {
            foreach (char c in s) h = AddressHash.Combine(h, (ulong)c);
            return AddressHash.Combine(h, (ulong)s.Length);
        }

        // ------------------------------------------------------------------ command line

        /// <summary>
        /// <c>--mapper-pins &lt;file&gt;</c> checks a frozen file (exit 0 when every line matches and, for today's mapper, every
        /// pool and supported surface version has its blocks: <see cref="MissingBlocks"/>);
        /// <c>--mapper-pins &lt;file&gt; -write [mapperVersion]</c> writes it for every supported surface version (default: today's
        /// mapper), refusing when the file exists and a line it holds no longer matches;
        /// <c>--mapper-pins &lt;file&gt; -systems &lt;pool&gt; &lt;surfaceVersion&gt;</c> prints one line per golden system at the file's
        /// mapper version, to diff two builds when a block moved.
        /// </summary>
        public static int Run(string[] args)
        {
            if (args.Length < 2)
            {
                Console.Error.WriteLine("usage: --mapper-pins <file> [-write [mapperVersion] | -systems <pool> <surfaceVersion>]");
                return 2;
            }
            string path = args[1];
            Console.WriteLine("runtime: " + Program.RuntimeName());
            try
            {
                if (args.Length >= 3 && args[2] == "-write")
                {
                    int version = args.Length >= 4 ? int.Parse(args[3], CultureInfo.InvariantCulture) : KspMapper.Version;
                    if (File.Exists(path))
                    {
                        string old = File.ReadAllText(path);
                        if (VersionOf(old) != version)
                        {
                            Console.Error.WriteLine(path + " holds mapper version " + VersionOf(old) + ", not " + version + "; not written");
                            return 1;
                        }
                        List<string> moved = Mismatches(old, out _, out _);
                        if (moved.Count > 0)
                        {
                            Console.Error.WriteLine("MAPPER PIN MISMATCH: " + moved.Count + " frozen lines of " + path +
                                                    " no longer match; a frozen pin is never rewritten:");
                            foreach (string m in moved) Console.Error.WriteLine(m);
                            return 1;
                        }
                    }
                    File.WriteAllText(path, Render(version, SupportedSurfaceVersions()));
                    Console.WriteLine("wrote " + path + " (mapper version " + version + ", surface versions " +
                                      SurfaceGenerator.MinSupportedVersion + "-" + SurfaceGenerator.Version + ")");
                    return 0;
                }
                string text = File.ReadAllText(path);
                if (args.Length >= 5 && args[2] == "-systems")
                {
                    int sv = int.Parse(args[4], CultureInfo.InvariantCulture);
                    foreach (string line in SystemLines(VersionOf(text), args[3], sv)) Console.WriteLine(line);
                    return 0;
                }
                List<string> bad = Mismatches(text, out int mapperVersion, out int blocks);
                List<string> missing = MissingBlocks(text);
                if (bad.Count == 0 && missing.Count == 0)
                {
                    Console.WriteLine("mapper pins OK: " + blocks + " blocks at mapper version " + mapperVersion);
                    return 0;
                }
                if (bad.Count > 0)
                {
                    Console.Error.WriteLine("MAPPER PIN MISMATCH: " + bad.Count + " of " + blocks + " blocks of " + path + " differ");
                    foreach (string m in bad) Console.Error.WriteLine(m);
                }
                if (missing.Count > 0)
                    Console.Error.WriteLine("MAPPER PINS INCOMPLETE: " + path + " (today's mapper) has no blocks for pool and surface version " +
                                            string.Join(", ", missing) + "; add them with --mapper-pins " + path + " -write");
                return 1;
            }
            catch (Exception e) when (e is IOException || e is InvalidDataException || e is FormatException || e is ArgumentException)
            {
                Console.Error.WriteLine("--mapper-pins: " + e.Message);
                return 1;
            }
        }
    }
}
