using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Systems;
using ProceduralGalaxies.GoldenCheck;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Systems
{
    /// <summary>
    /// The mapper pin (surface features plan, wave 0, W3): a system with vessels parked on it is mapped again with the mapper
    /// and surface versions it was parked with, so the golden systems mapped at a pinned mapper version, under varied pool
    /// limits and every shipped surface version, must stay bit-identical in every later build (the next mapper version
    /// included). The frozen files are <c>tests/pins/mapper-v&lt;N&gt;.txt</c> (<see cref="MapperPins"/>).
    /// </summary>
    public class MapperPinTests
    {
        /// <summary>The frozen pin files, found by walking up from the test binaries to the repository.</summary>
        private static string PinsFolder()
        {
            for (DirectoryInfo? d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            {
                string path = Path.Combine(d.FullName, "tests", "pins");
                if (File.Exists(Path.Combine(d.FullName, MapperPins.RelativePath(KspMapper.MinSupportedVersion)))) return path;
            }
            throw new FileNotFoundException(MapperPins.RelativePath(KspMapper.MinSupportedVersion) + " not found above " + AppContext.BaseDirectory);
        }

        [Fact]
        public void EveryFrozenPin_MapsBitIdentically()
        {
            var files = Directory.GetFiles(PinsFolder(), "mapper-v*.txt").OrderBy(f => f, StringComparer.Ordinal).ToList();
            var versions = new List<int>();
            foreach (string file in files)
            {
                Match m = Regex.Match(Path.GetFileName(file), @"^mapper-v(\d+)\.txt$");
                Assert.True(m.Success, "unexpected pin file name " + file);
                string text = File.ReadAllText(file);
                int named = int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
                Assert.Equal(named, MapperPins.VersionOf(text));
                Assert.True(KspMapper.Supports(named), file + ": mapper version " + named + " is no longer supported; pinned systems need it");
                List<string> bad = MapperPins.Mismatches(text, out int version, out int blocks);
                Assert.True(bad.Count == 0, file + ": " + bad.Count + " of " + blocks + " pinned blocks moved (find the system with " +
                                            "GoldenCheck --mapper-pins <file> -systems <pool> <surfaceVersion> on both builds):\n" +
                                            string.Join("\n", bad));
                // Every pool and block of golden systems, at every surface version supported when the mapper version shipped
                // (1-4 for mapper 5; later surface versions add blocks).
                int perVariant = Golden.SystemsForSurfaces().Select(s => s.System.Star.Id.Seed + " " + s.System.Star.Id.Sector).Distinct().Count();
                Assert.Equal(0, blocks % (MapperPins.Pools.Count * perVariant));
                Assert.True(blocks >= MapperPins.Pools.Count * perVariant * (version == 5 ? 4 : 1), file + " holds only " + blocks + " blocks");
                // Today's mapper can be pinned with any surface version this build supports, so its file must hold them all:
                // a SurfaceGenerator.Version bump fails here until the integrator runs --mapper-pins <file> -write.
                List<string> missing = MapperPins.MissingBlocks(text);
                Assert.True(missing.Count == 0, file + " (today's mapper " + KspMapper.Version + ") has no blocks for pool and surface " +
                                                "version " + string.Join(", ", missing) + "; add them with GoldenCheck --mapper-pins " +
                                                MapperPins.RelativePath(named) + " -write");
                versions.Add(named);
            }
            Assert.Contains(KspMapper.MinSupportedVersion, versions);
        }

        /// <summary>
        /// Today's mapper has a frozen file, and it holds every pool at every supported surface version; a file that lacks the
        /// newest surface version (as a version bump leaves it before <c>-write</c>) is reported, an older mapper's is not.
        /// </summary>
        [Fact]
        public void TodaysPinFile_HoldsEverySupportedSurfaceVersion()
        {
            string path = Path.Combine(PinsFolder(), "mapper-v" + KspMapper.Version.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".txt");
            Assert.True(File.Exists(path), MapperPins.RelativePath(KspMapper.Version) + " is missing: write it with GoldenCheck --mapper-pins <file> -write");
            string text = File.ReadAllText(path).Replace("\r\n", "\n");
            Assert.Empty(MapperPins.MissingBlocks(text));

            string newest = SurfaceGenerator.Version.ToString(System.Globalization.CultureInfo.InvariantCulture);
            string[] lines = text.Split('\n');
            string withoutNewest = string.Join("\n", lines.Where(l => l.Length == 0 || l[0] == '#' || l.Split(' ')[1] != newest));
            Assert.Equal(MapperPins.Pools.Select(p => p.Name + " " + newest), MapperPins.MissingBlocks(withoutNewest));

            string older = string.Join("\n", lines.Select(l => l.StartsWith("# mapperVersion ", StringComparison.Ordinal)
                ? "# mapperVersion " + (KspMapper.Version - 1).ToString(System.Globalization.CultureInfo.InvariantCulture) : l)
                .Where(l => l.Length == 0 || l[0] == '#' || l.Split(' ')[1] != newest));
            Assert.Empty(MapperPins.MissingBlocks(older));
        }

        [Fact]
        public void DefaultMapper_IsTodaysPin()
        {
            var mapper = new KspMapper(ScaleProfile.Stock, PoolLimits.Default);
            Assert.Equal(KspMapper.Version, mapper.MapperVersion);
            Assert.Equal(SurfaceGenerator.Version, mapper.SurfaceVersion);
            Assert.Equal(KspMapper.Version, SystemPin.Current.MapperVersion);
            Assert.Equal(SurfaceGenerator.Version, SystemPin.Current.SurfaceVersion);

            // An explicit pin at today's versions maps exactly as the defaults do, and the spec records the mapper version.
            KspMapper pinned = SystemPin.Current.Mapper(ScaleProfile.Stock, PoolLimits.Default);
            foreach (var (sys, spec) in Golden.SystemsForSurfaces().Take(40))
            {
                MaterializeSpec again = pinned.Map(sys);
                Assert.Equal(KspMapper.Version, spec.MapperVersion);
                Assert.Equal(KspMapper.Version, again.MapperVersion);
                Assert.Equal(MapperPins.Of(spec), MapperPins.Of(again));
            }
        }

        [Fact]
        public void EverySupportedMapperVersion_IsRecordedInTheSpec()
        {
            var (sys, _) = Golden.SystemsForSurfaces()[0];
            for (int v = KspMapper.MinSupportedVersion; v <= KspMapper.Version; v++)
            {
                var mapper = new KspMapper(ScaleProfile.Stock, PoolLimits.Default, appearance: false, mapperVersion: v);
                Assert.Equal(v, mapper.MapperVersion);
                Assert.Equal(v, mapper.Map(sys).MapperVersion);
            }
        }

        [Fact]
        public void UnsupportedMapperVersions_Throw()
        {
            foreach (int v in new[] { 0, KspMapper.MinSupportedVersion - 1, KspMapper.Version + 1, int.MaxValue })
            {
                Assert.False(KspMapper.Supports(v));
                Assert.Throws<ArgumentOutOfRangeException>(() => new KspMapper(ScaleProfile.Stock, PoolLimits.Default, mapperVersion: v));
                Assert.Throws<ArgumentOutOfRangeException>(() => new SystemPin(SurfaceGenerator.Version, v).Mapper(ScaleProfile.Stock, PoolLimits.Default));
            }
            Assert.True(KspMapper.Supports(KspMapper.Version));
            Assert.True(KspMapper.Supports(KspMapper.MinSupportedVersion));
        }

        [Fact]
        public void RecordsWithoutAMapperVersion_ReadAsFive()
        {
            Assert.Equal(5, SystemPin.UnrecordedMapperVersion);
            Assert.True(KspMapper.Supports(SystemPin.UnrecordedMapperVersion));
            Assert.Equal(5, SystemPin.ReadMapperVersion(null));
            Assert.Equal(5, SystemPin.ReadMapperVersion(""));
            Assert.Equal(5, SystemPin.ReadMapperVersion("five"));
            Assert.Equal(5, SystemPin.ReadMapperVersion("5"));
            Assert.Equal(6, SystemPin.ReadMapperVersion("6"));
            // A newer build's number is read as it is; OrCurrent replaces it at use.
            Assert.Equal(99, SystemPin.ReadMapperVersion("99"));
        }

        [Fact]
        public void OrCurrent_ReplacesOnlyWhatThisBuildCannotRun()
        {
            int sv = SurfaceGenerator.MinSupportedVersion, mv = KspMapper.MinSupportedVersion;
            Assert.Equal((sv, mv), Pair(new SystemPin(sv, mv).OrCurrent()));
            Assert.True(new SystemPin(sv, mv).IsSupported);
            Assert.Equal((SurfaceGenerator.Version, mv), Pair(new SystemPin(SurfaceGenerator.Version + 1, mv).OrCurrent()));
            Assert.Equal((sv, KspMapper.Version), Pair(new SystemPin(sv, KspMapper.Version + 1).OrCurrent()));
            Assert.Equal((SurfaceGenerator.Version, KspMapper.Version), Pair(new SystemPin(0, mv - 1).OrCurrent()));
            Assert.False(new SystemPin(0, mv).IsSupported);
            Assert.False(new SystemPin(sv, mv - 1).IsSupported);
            Assert.True(new SystemPin(0, mv - 1).OrCurrent().IsSupported);
        }

        /// <summary>
        /// The pinned pools must reach the mapper's slot rules, or the frozen blocks would not guard them: the tight pool drops
        /// planets and moons and shows an ocean world without its ocean on the golden systems; the roomy pool drops none for
        /// want of a slot.
        /// </summary>
        [Fact]
        public void PinnedPools_ExerciseTheSlotRules()
        {
            PoolLimits tight = MapperPins.Pools.Single(p => p.Name == "tight").Limits;
            PoolLimits roomy = MapperPins.Pools.Single(p => p.Name == "roomy").Limits;
            var quickTight = new KspMapper(ScaleProfile.Stock, tight, appearance: false);
            var quickRoomy = new KspMapper(ScaleProfile.Stock, roomy, appearance: false);
            var tightIssues = new List<string>();
            foreach (var (sys, _) in Golden.SystemsForSurfaces())
            {
                tightIssues.AddRange(quickTight.Map(sys).Issues.Select(i => i.Message));
                Assert.DoesNotContain(quickRoomy.Map(sys).Issues, i => i.Message.StartsWith("Body pool has no free", StringComparison.Ordinal));
            }
            Assert.Contains(tightIssues, m => m.StartsWith("Body pool has no free solid planet slot", StringComparison.Ordinal));
            Assert.Contains(tightIssues, m => m.StartsWith("Body pool has no free giant planet slot", StringComparison.Ordinal));
            Assert.Contains(tightIssues, m => m.StartsWith("Body pool has no free moon slot", StringComparison.Ordinal));
            Assert.Contains(tightIssues, m => m.StartsWith("Body pool has no free ocean slot", StringComparison.Ordinal));
        }

        private static (int, int) Pair(SystemPin p) => (p.SurfaceVersion, p.MapperVersion);
    }
}
