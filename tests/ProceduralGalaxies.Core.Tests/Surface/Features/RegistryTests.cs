using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Surface.Features;
using ProceduralGalaxies.Core.Surface.State;
using ProceduralGalaxies.Core.Systems;
using ProceduralGalaxies.GoldenCheck;
using ProceduralGalaxies.GoldenCheck.Stubs;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Surface.Features.Bad
{
    public abstract class BadBase : FeatureDef
    {
        public override Eligibility Needs(PlanetState s) => Eligibility.Eligible;

        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w)
        {
        }
    }

    [Feature(950, "Duplicate A")] public sealed class DuplicateA : BadBase { }

    [Feature(950, "Duplicate B")] public sealed class DuplicateB : BadBase { }

    public sealed class NoAttribute : BadBase { }

    [Feature(951, "Self excluding")]
    public sealed class SelfExcluding : BadBase
    {
        public override IReadOnlyList<int> Excludes => new[] { 951 };
    }

    [Feature(952, "Requires and excludes")]
    public sealed class RequiresAndExcludes : BadBase
    {
        public override IReadOnlyList<int> Requires => new[] { 953 };
        public override IReadOnlyList<int> Excludes => new[] { 953 };
    }

    [Feature(953, "Plain")] public sealed class Plain : BadBase { }

    [Feature(954, "Bad, name")] public sealed class BadName : BadBase { }

    [Feature(955, "Too old", Since = 4)] public sealed class TooOld : BadBase { }

    [Feature(956, "Default signature", Role = Role.Default, Signature = true)] public sealed class DefaultSignature : BadBase { }

    [Feature(957, "Out of range")]
    public sealed class OutOfRange : BadBase
    {
        public override IReadOnlyList<int> Excludes => new[] { 1000 };
    }

    [Feature(958, "No parameterless constructor")]
    public sealed class NoConstructor : BadBase
    {
        public NoConstructor(int unused)
        {
            _ = unused;
        }
    }

    [Feature(959, "Abstract")] public abstract class AbstractFeature : BadBase { }

    [Feature(0, "Zero")] public sealed class Zero : BadBase { }

    [Feature(948, "Excludes a later one")]
    public sealed class ExcludesLater : BadBase
    {
        public override IReadOnlyList<int> Excludes => new[] { 953 };
    }

    [Feature(949, " Padded")] public sealed class Padded : BadBase { }
}

namespace ProceduralGalaxies.Core.Tests.Surface.Features
{
    using Bad;

    /// <summary>The registry (plan SFD3): sorted by stage and SF number whatever the discovery order, and strict about declarations.</summary>
    public class RegistryTests
    {
        /// <summary>A deterministic shuffle (tests only).</summary>
        private static List<Type> Shuffled(List<Type> types, ulong seed)
        {
            var list = new List<Type>(types);
            var d = new Draw(AddressHash.Combine(0x5348_5546UL, seed));
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = d.Int(0, i);
                (list[i], list[j]) = (list[j], list[i]);
            }
            return list;
        }

        [Fact]
        public void Order_UnchangedByShuffledDiscovery()
        {
            List<Type> types = FeatureStubs.Types();
            FeatureRegistry reference = FeatureRegistry.Build(types);
            string manifest = FeatureManifest.Render(reference);
            int[] order = reference.Features.Select(f => f.Number).ToArray();
            for (ulong k = 0; k < 64; k++)
            {
                List<Type> shuffled = Shuffled(types, k);
                if (k == 0) shuffled.Reverse();
                FeatureRegistry r = FeatureRegistry.Build(shuffled);
                Assert.Equal(order, r.Features.Select(f => f.Number).ToArray());
                Assert.Equal(reference.Digest(), r.Digest());
                Assert.Equal(manifest, FeatureManifest.Render(r));
                for (int i = 0; i < r.Count; i++)
                {
                    Assert.Equal(reference.ExcludesOf(i), r.ExcludesOf(i));
                    Assert.Equal(reference.RequiresOf(i), r.RequiresOf(i));
                }
            }
        }

        [Fact]
        public void Order_IsStageThenNumber()
        {
            FeatureRegistry r = FeatureStubs.Registry;
            Assert.Equal(35, r.Count);
            for (int i = 1; i < r.Count; i++)
            {
                FeatureAttribute a = r.Features[i - 1].Info, b = r.Features[i].Info;
                Assert.True(a.Stage < b.Stage || (a.Stage == b.Stage && a.Number < b.Number), a.Number + " before " + b.Number);
            }
            Assert.Equal(Stage.Substrate, r.Features[0].Info.Stage);
            for (int i = 0; i < r.Count; i++)
            {
                Assert.Equal(i, r.IndexOf(r.Features[i].Number));
                Assert.Same(r.Features[i], r.Find(r.Features[i].Number));
            }
            Assert.Equal(-1, r.IndexOf(1));
            Assert.Equal(-1, r.IndexOf(-5));
            Assert.Equal(-1, r.IndexOf(5000));
            Assert.Null(r.Find(1));
            Assert.Equal("Stub impact basin", r.NameOf(901));
            Assert.Null(r.NameOf(899));
        }

        [Fact]
        public void Excludes_AreSymmetricAndRequiresListed()
        {
            FeatureRegistry r = FeatureStubs.Registry;
            int a = r.IndexOf(905), b = r.IndexOf(906);
            Assert.Equal(new[] { 906 }, r.ExcludesOf(a));
            Assert.Equal(new[] { 905 }, r.ExcludesOf(b)); // 906 declares none; the registry adds the mirror
            Assert.True(r.Excluded(a, b));
            Assert.True(r.Excluded(b, a));
            Assert.False(r.Excluded(a, a));
            Assert.Equal(new[] { 917, 918 }, r.RequiresOf(r.IndexOf(919))); // declared 918, 917: sorted
            Assert.Empty(r.RequiresOf(r.IndexOf(901)));

            FeatureRegistry pair = FeatureRegistry.Build(new[] { typeof(Plain), typeof(ExcludesLater) });
            Assert.Equal(new[] { 948 }, pair.ExcludesOf(pair.IndexOf(953)));
        }

        [Fact]
        public void CoreRegistry_RefusesStubsAndBuilds()
        {
            Assert.Throws<ArgumentException>(() => FeatureRegistry.Build(FeatureStubs.Types(), allowStubs: false));
            FeatureRegistry core = FeatureRegistry.Default;
            Assert.Same(core, FeatureRegistry.Default);
            foreach (FeatureDef d in core.Features) Assert.True(d.Number <= FeatureAttribute.MaxNumber, d + " is a stub number in Core");
            Assert.Equal(core.Count, FeatureRegistry.Discover(typeof(FeatureDef).Assembly).Count);
            Assert.Equal(0, FeatureRegistry.Empty.Count);
            // Discovery finds concrete features only, in any order: the selection stubs, the composition pipeline's term stubs
            // (W6) and the constructor bench's capless terms (W6, --bench-ctor).
            List<Type> found = FeatureRegistry.Discover(typeof(FeatureStubs).Assembly);
            Assert.Equal(FeatureStubs.Types().Count + new List<Type>(ProceduralGalaxies.GoldenCheck.Terms.TermStubs.Types()).Count +
                         new List<Type>(ProceduralGalaxies.GoldenCheck.CtorBench.Types()).Count, found.Count);
            Assert.DoesNotContain(typeof(StubFeature), found);
        }

        [Theory]
        [InlineData(typeof(NoAttribute))]
        [InlineData(typeof(SelfExcluding))]
        [InlineData(typeof(RequiresAndExcludes))]
        [InlineData(typeof(BadName))]
        [InlineData(typeof(TooOld))]
        [InlineData(typeof(DefaultSignature))]
        [InlineData(typeof(OutOfRange))]
        [InlineData(typeof(NoConstructor))]
        [InlineData(typeof(AbstractFeature))]
        [InlineData(typeof(Zero))]
        [InlineData(typeof(Padded))]
        [InlineData(typeof(string))]
        public void Build_RefusesBadDeclarations(Type bad)
        {
            var types = new List<Type> { typeof(Plain), bad };
            Assert.Throws<ArgumentException>(() => FeatureRegistry.Build(types));
        }

        [Fact]
        public void Build_RefusesDuplicates()
        {
            ArgumentException e = Assert.Throws<ArgumentException>(() => FeatureRegistry.Build(new[] { typeof(DuplicateA), typeof(Plain), typeof(DuplicateB) }));
            Assert.Contains("SF-950", e.Message);
            Assert.Throws<ArgumentException>(() => FeatureRegistry.Build(new[] { typeof(Plain), typeof(Plain) }));
        }

        [Fact]
        public void Unbound_FeatureSaysSo()
        {
            var loose = new Plain();
            Assert.Throws<InvalidOperationException>(() => loose.Info);
            Assert.Equal("Plain", loose.ToString());
        }

        [Fact]
        public void Problem_CoversEveryField()
        {
            Assert.Null(FeatureRegistry.Problem(new FeatureAttribute(1, "One"), false));
            Assert.Null(FeatureRegistry.Problem(new FeatureAttribute(899, "Last"), false));
            Assert.NotNull(FeatureRegistry.Problem(new FeatureAttribute(900, "Stub"), false));
            Assert.Null(FeatureRegistry.Problem(new FeatureAttribute(999, "Stub"), true));
            Assert.NotNull(FeatureRegistry.Problem(new FeatureAttribute(1000, "Too far"), true));
            Assert.NotNull(FeatureRegistry.Problem(new FeatureAttribute(1, ""), false));
            Assert.NotNull(FeatureRegistry.Problem(new FeatureAttribute(1, "a{b"), false));
            Assert.NotNull(FeatureRegistry.Problem(new FeatureAttribute(1, "a//b"), false));
            Assert.NotNull(FeatureRegistry.Problem(new FeatureAttribute(1, "tab\there"), false));
            Assert.NotNull(FeatureRegistry.Problem(new FeatureAttribute(1, "x") { Stage = (Stage)99 }, false));
            Assert.NotNull(FeatureRegistry.Problem(new FeatureAttribute(1, "x") { Band = (Band)99 }, false));
            Assert.NotNull(FeatureRegistry.Problem(new FeatureAttribute(1, "x") { Tier = (Tier)99 }, false));
            Assert.NotNull(FeatureRegistry.Problem(new FeatureAttribute(1, "x") { Cost = (CostClass)99 }, false));
            Assert.NotNull(FeatureRegistry.Problem(new FeatureAttribute(1, "x") { Role = (Role)9 }, false));
            Assert.NotNull(FeatureRegistry.Problem(new FeatureAttribute(1, "x") { Channels = (Channels)0x400 }, false));
            Assert.NotNull(FeatureRegistry.Problem(new FeatureAttribute(1, "x") { Themes = (Theme)(1u << 30) }, false));
            Assert.NotNull(FeatureRegistry.Problem(new FeatureAttribute(1, "x") { Replaces = (Legacy)(1u << 30) }, false));
            Assert.Null(FeatureRegistry.Problem(new FeatureAttribute(1, "x") { Since = 9, Themes = Theme.Palimpsest | Theme.Impact }, false));
            Assert.Null(FeatureRegistry.Problem(new FeatureAttribute(1, "x") { Since = 9, Themes = Theme.Eroded }, false));
            Assert.NotNull(FeatureRegistry.Problem(new FeatureAttribute(1, "x") { Themes = (Theme)((uint)Theme.Eroded << 1) }, false));
        }

        /// <summary>The committed manifest (tests/golden/features.txt) is what this build renders: registry, constants and selection on the golden systems.</summary>
        [Fact]
        public void Manifest_MatchesCommittedFile()
        {
            string path = Path.Combine(AppContext.BaseDirectory, "golden", "features.txt");
            string expected = File.ReadAllText(path).Replace("\r\n", "\n");
            var systems = new List<StarSystemData>();
            foreach (var (sys, _) in Golden.SystemsForSurfaces()) systems.Add(sys);
            Assert.Equal(expected, FeatureManifest.Render(FeatureRegistry.Default, systems));
        }
    }
}
