using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Surface.Composition;
using ProceduralGalaxies.Core.Surface.Features;
using ProceduralGalaxies.Core.Surface.State;
using ProceduralGalaxies.Core.Surface.Variety;
using ProceduralGalaxies.Core.Systems;
using ProceduralGalaxies.GoldenCheck.Stubs;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Surface.Variety
{
    /// <summary>
    /// The frozen L3-v5 key (surface features W8; research 30 §8.5): version 4 re-baselined under it equals L3-v4 body by
    /// body and line by line; its vocabularies and labels are pinned; its visibility rules (hidden ground, orbit-visible
    /// signature channels and bands) hold.
    /// </summary>
    public class LookKeyV5Tests
    {
        private static readonly Lazy<List<(int System, VarietyBody Body)>> ReducedV4 = new Lazy<List<(int, VarietyBody)>>(() =>
        {
            VarietySampler sampler = VarietyRegressionTests.Sampler;
            var systems = new SystemGenerator(sampler.Parameters);
            var mapper = new KspMapper(ScaleProfile.Stock, PoolLimits.Default, appearance: true, surfaceVersion: 4);
            int per = VarietySampler.ReducedSystemsPerSeed, total = VarietySampler.Seeds.Count * per;
            var slots = new IReadOnlyList<VarietyBody>[total];
            Parallel.For(0, total, i => slots[i] = sampler.Build(i / per, i % per, systems, mapper).Bodies);
            var list = new List<(int, VarietyBody)>();
            for (int i = 0; i < total; i++)
                foreach (VarietyBody b in slots[i]) list.Add((i / per * 1_000_000 + i % per, b));
            return list;
        });

        /// <summary>
        /// Version 4 re-baselined under L3-v5: every body's key is its L3-v4 key, so the reduced sample's keys.* lines computed
        /// with L3-v5 are the committed v4 scorecard's (the L1 class lines aside: L3-v5's class is kind × regime, "Kind/-"
        /// before version 5, and is checked to be the kind).
        /// </summary>
        [Fact]
        public void Version4_ReBaselinedUnderL3v5_EqualsL3v4()
        {
            List<(int System, VarietyBody Body)> bodies = ReducedV4.Value;
            Assert.True(bodies.Count > 3000, bodies.Count + " bodies");
            foreach (var (_, b) in bodies)
            {
                Assert.Equal(LookKeyV4.L3(b.Surface, b.Cloud), LookKeyV5.L3(b.Surface, b.Cloud));
                Assert.Equal(LookKeyV4.L3(b.Surface, b.Cloud), LookKeyV5.L3(b.Surface, b.Cloud, FeatureStubs.Registry));
                Assert.True(LookFactsV5.Of(b.Surface, b.Cloud, FeatureRegistry.Default).IsEmpty);
                Assert.Equal(b.Surface.Kind + "/-", LookKeyV5.Class(b.Surface));
                Assert.Equal(LookKeyV4.L3(b.Ksp), LookKeyV5.L3(b.Ksp));
            }
            var lines = VarietyScorecard.KeyLines(VarietySampler.Seeds.Count * VarietySampler.ReducedSystemsPerSeed, bodies.Select(x => x.System).ToArray(),
                bodies.Select(x => LookKeyV4.Class(x.Body.Surface)).ToArray(), bodies.Select(x => LookKeyV4.L2(x.Body.Surface, x.Body.Cloud)).ToArray(),
                bodies.Select(x => LookKeyV5.L3(x.Body.Surface, x.Body.Cloud)).ToArray());
            var committed = VarietyRegressionTests.ScorecardV4()["reduced"].Where(kv => kv.Key.StartsWith("keys.", StringComparison.Ordinal))
                .Select(kv => kv.Key + " " + kv.Value).ToArray();
            Assert.Equal(committed, lines.Select(kv => kv.Key + " " + kv.Value).ToArray());
        }

        /// <summary>Versions 1-3 hold no features either: their L3-v5 key is their L3-v4 key.</summary>
        [Fact]
        public void Versions1To3_KeyIsL3v4()
        {
            foreach (var kv in StyledBodies.ByStyle)
            {
                SurfaceSpec v4 = kv.Value.Ksp.Appearance!.Surface!;
                CloudLook? cloud = CloudLook.For(kv.Value.Ksp);
                for (int v = SurfaceGenerator.MinSupportedVersion; v <= SurfaceGenerator.Version; v++)
                {
                    SurfaceSpec s = PipelineSpecs.WithVersion(v4, v);
                    Assert.Equal(LookKeyV4.L3(s, cloud), LookKeyV5.L3(s, cloud));
                }
            }
        }

        /// <summary>The labels, their order and the vocabularies are frozen: a rename fails here.</summary>
        [Fact]
        public void Vocabulary_IsFrozen()
        {
            var facts = new LookFactsV5("DL", "sat", new[] { 55, 12, 55 }, "some", "Water", "H2O", "Belts", "Basaltic", "Pangaea");
            Assert.Equal(" reg=DL age=sat sig=12,55 prov=some liq=Water cs=H2O cf=Belts pal=Basaltic lay=Pangaea", facts.Suffix());
            Assert.Equal("", LookFactsV5.None.Suffix());
            Assert.True(LookFactsV5.None.IsEmpty);
            Assert.Equal(" sig=7", new LookFactsV5(null, "", new[] { 7 }, null, null, null, null, null, null).Suffix());
            Assert.Throws<ArgumentException>(() => new LookFactsV5("D L", null, null, null, null, null, null, null, null));
            Assert.Throws<ArgumentException>(() => new LookFactsV5(null, null, null, null, null, null, null, "a=b", null));
            Assert.Throws<ArgumentException>(() => new LookFactsV5(null, null, new[] { 0 }, null, null, null, null, null, null));

            string[] regimes = { "", "MO", "HP", "ML", "EP", "SQ", "SG", "SL", "DL", "IAt", "IAc", "ID" };
            foreach (TectonicRegime r in Enum.GetValues(typeof(TectonicRegime)))
                Assert.Equal(regimes[(int)r], LookKeyV5.RegimeCode(r));
            Assert.Equal(Enum.GetValues(typeof(TectonicRegime)).Length, regimes.Length);

            Assert.Equal("young", LookKeyV5.AgeClass(0, ResurfacingType.Molten));
            Assert.Equal("young", LookKeyV5.AgeClass(0.999, ResurfacingType.Impact));
            Assert.Equal("mid", LookKeyV5.AgeClass(1, ResurfacingType.Impact));
            Assert.Equal("mid", LookKeyV5.AgeClass(2.999, ResurfacingType.Volcanic));
            Assert.Equal("old", LookKeyV5.AgeClass(3, ResurfacingType.Impact));
            Assert.Equal("old", LookKeyV5.AgeClass(4.5, ResurfacingType.Volcanic));
            Assert.Equal("sat", LookKeyV5.AgeClass(4, ResurfacingType.Impact));
            Assert.Equal("", LookKeyV5.AgeClass(double.NaN, ResurfacingType.Impact));
            Assert.Equal("", LookKeyV5.AgeClass(-1, ResurfacingType.Impact));

            Assert.Equal("", LookKeyV5.ProvinceClass(Busyness.None));
            Assert.Equal("few", LookKeyV5.ProvinceClass(Busyness.Quiet));
            Assert.Equal("some", LookKeyV5.ProvinceClass(Busyness.Moderate));
            Assert.Equal("many", LookKeyV5.ProvinceClass(Busyness.Busy));

            foreach (PaletteFamily p in Enum.GetValues(typeof(PaletteFamily)))
                Assert.Equal(p == PaletteFamily.None ? "" : p.ToString(), LookKeyV5.PaletteName(p));
            foreach (LiquidKind k in Enum.GetValues(typeof(LiquidKind)))
            {
                Assert.Equal(k == LiquidKind.None ? "" : k.ToString(), LookKeyV5.LiquidName(k, 0.5));
                Assert.Equal("", LookKeyV5.LiquidName(k, 0.009));
            }
            Assert.Equal(1, LookKeyV5.MainUnit(new[] { 0.2, 0.5, 0.3 }));
            Assert.Equal(0, LookKeyV5.MainUnit(new[] { 0.4, 0.4, 0.2 }));
            Assert.Equal(-1, LookKeyV5.MainUnit(Array.Empty<double>()));
        }

        /// <summary>
        /// A version-5 surface: signatures count when their feature shows from orbit (channel and band), the province and
        /// palette components appear once their features are stored, and an opaque deck hides the ground's components.
        /// </summary>
        [Fact]
        public void Version5_ReadsStoredFeatures_AndHidesTheGround()
        {
            List<(int System, VarietyBody Body)> bodies = ReducedV4.Value;
            VarietyBody clear = bodies.First(x => x.Body.Cloud == null).Body;
            VarietyBody deck = bodies.First(x => x.Body.Cloud != null && x.Body.Cloud.FullCover).Body;
            Assert.False(LookKeyV5.Hidden(clear.Cloud));
            Assert.True(LookKeyV5.Hidden(deck.Cloud));

            var character = new BodyCharacter(Busyness.Busy, Theme.Impact, Contrast.High, ReliefCharacter.Rounded, PaletteFamily.IronRich, MareClass.None, 0);
            FeatureRecord Rec(int n, RecordFlags f) => new FeatureRecord(n, f, 0x55AAUL + (ulong)n, Array.Empty<double>(), Array.Empty<ParamScale>());
            var records = new[]
            {
                Rec(901, RecordFlags.Signature),   // province band, height and colour: counts
                Rec(911, RecordFlags.Signature),   // landform band, glow: counts
                Rec(926, RecordFlags.Signature),   // local band: too small to see from orbit
                Rec(925, RecordFlags.Signature),   // micro band, scatter channel: not seen from orbit
                Rec(902, RecordFlags.None),        // not a signature record
                Rec(950, RecordFlags.Signature),   // a feature the registry does not hold
                Rec(LookKeyV5.ProvinceMapNumber, RecordFlags.Default),
                Rec(LookKeyV5.CompositionPalettesNumber, RecordFlags.Default),
            };
            var set = new FeatureSet(character, records);
            string Key(VarietyBody b, FeatureSet fs) => LookKeyV5.L3(PipelineSpecs.WithVersion(b.Surface, FeatureSet.FirstVersion, fs), b.Cloud, FeatureStubs.Registry);
            string l3Clear = LookKeyV4.L3(PipelineSpecs.WithVersion(clear.Surface, FeatureSet.FirstVersion, set), clear.Cloud);
            Assert.Equal(l3Clear + " sig=901,911 prov=many pal=IronRich", Key(clear, set));
            string l3Deck = LookKeyV4.L3(PipelineSpecs.WithVersion(deck.Surface, FeatureSet.FirstVersion, set), deck.Cloud);
            Assert.Equal(l3Deck, Key(deck, set));

            // Without the province map and composition palettes only the signatures show; with the Core registry (no features) nothing does.
            var bare = new FeatureSet(character, records.Where(r => r.Number != LookKeyV5.ProvinceMapNumber && r.Number != LookKeyV5.CompositionPalettesNumber));
            Assert.Equal(l3Clear + " sig=901,911", Key(clear, bare));
            SurfaceSpec v5 = PipelineSpecs.WithVersion(clear.Surface, FeatureSet.FirstVersion, bare);
            Assert.Equal(LookKeyV4.L3(v5, clear.Cloud), LookKeyV5.L3(v5, clear.Cloud));
            Assert.Equal(clear.Surface.Kind + "/-", LookKeyV5.Class(v5));
            Assert.Equal(clear.Surface.Kind + "/DL", LookKeyV5.Class(v5, "DL"));

            // The channel rule: an air signature shows through a deck; height alone does not.
            Assert.True(LookKeyV5.SignatureCounts(FeatureStubs.Registry.Find(901), hidden: false));
            Assert.False(LookKeyV5.SignatureCounts(FeatureStubs.Registry.Find(901), hidden: true));
            Assert.False(LookKeyV5.SignatureCounts(null, hidden: false));
        }

        /// <summary>The visibility constants are the frozen ones (a change would move every L3-v5 number).</summary>
        [Fact]
        public void Thresholds_AreFrozen()
        {
            Assert.Equal(4, LookKeyV5.ProvinceMapNumber);
            Assert.Equal(133, LookKeyV5.CompositionPalettesNumber);
            Assert.Equal(1.0, LookKeyV5.YoungUnitGyr);
            Assert.Equal(3.0, LookKeyV5.OldUnitGyr);
            Assert.Equal(4.0, LookKeyV5.SaturatedUnitGyr);
            Assert.Equal(0.01, LookKeyV5.LiquidMinCover);
            Assert.Equal(0.05, LookKeyV5.CloudMinCover);
            Assert.Equal(0.05, LookKeyV5.HazeMinOpticalDepth);
            Assert.Equal(0.002, LookKeyV5.SignatureMinSphereShare);
            Assert.Equal(0.02, LookKeyV5.SignatureMinColourDelta);
            Assert.Equal(0.0005, LookKeyV5.SignatureMinReliefShare);
            Assert.Equal(0.1, LookKeyV5.SignatureMinGlowDelta);
            Assert.Equal(FeatureRules.YoungUnitGyr, LookKeyV5.YoungUnitGyr);
            Assert.Equal(FeatureRules.OldSurfaceGyr, LookKeyV5.OldUnitGyr);
        }
    }
}
