using System;
using System.Collections.Generic;
using System.Linq;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Surface.Features;
using ProceduralGalaxies.Core.Surface.State;
using ProceduralGalaxies.Core.Surface.Variety;
using ProceduralGalaxies.Core.Tests.Surface.Variety;
using ProceduralGalaxies.GoldenCheck.Stubs;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Surface.Features.Synthetic
{
    /// <summary>Features that always win their roll on every solid body: they make budgets, exclusions and requirements exact.</summary>
    public abstract class Always : FeatureDef
    {
        public override Eligibility Needs(PlanetState s) => s.HasSolidSurface ? Eligibility.Eligible : Eligibility.No;

        public override double Chance(PlanetState s) => 1;

        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w) => w.Param(r.Uniform());
    }

    [Feature(960, "Always 0")] public sealed class Always0 : Always { }
    [Feature(961, "Always 1")] public sealed class Always1 : Always { }
    [Feature(962, "Always 2")] public sealed class Always2 : Always { }
    [Feature(963, "Always 3")] public sealed class Always3 : Always { }
    [Feature(964, "Always 4")] public sealed class Always4 : Always { }
    [Feature(965, "Always 5")] public sealed class Always5 : Always { }
    [Feature(966, "Always 6")] public sealed class Always6 : Always { }
    [Feature(967, "Always 7")] public sealed class Always7 : Always { }
    [Feature(968, "Always 8")] public sealed class Always8 : Always { }
    [Feature(969, "Always 9")] public sealed class Always9 : Always { }
    [Feature(970, "Always 10")] public sealed class Always10 : Always { }
    [Feature(971, "Always 11")] public sealed class Always11 : Always { }
    [Feature(972, "Always 12")] public sealed class Always12 : Always { }
    [Feature(973, "Always 13")] public sealed class Always13 : Always { }
    [Feature(974, "Always 14")] public sealed class Always14 : Always { }
    [Feature(975, "Always 15")] public sealed class Always15 : Always { }

    [Feature(976, "Always default", Role = Role.Default, Stage = Stage.Substrate)] public sealed class AlwaysDefault : Always { }

    [Feature(977, "Excludes 978")]
    public sealed class ExcludesNext : Always
    {
        public override IReadOnlyList<int> Excludes => new[] { 978 };
    }

    [Feature(978, "Excluded by 977")] public sealed class ExcludedByPrevious : Always { }

    [Feature(979, "Requires the never")]
    public sealed class RequiresNever : Always
    {
        public override IReadOnlyList<int> Requires => new[] { 980 };
    }

    [Feature(980, "Never")]
    public sealed class Never : Always
    {
        public override Eligibility Needs(PlanetState s) => Eligibility.No;
    }

    [Feature(981, "Requires the default", Stage = Stage.Craters)]
    public sealed class RequiresDefault : Always
    {
        public override IReadOnlyList<int> Requires => new[] { 976 };
    }

    [Feature(982, "Signature A", Signature = true)] public sealed class SignatureA : Always { }
    [Feature(983, "Signature B", Signature = true)] public sealed class SignatureB : Always { }
    [Feature(984, "Signature C", Signature = true)] public sealed class SignatureC : Always { }
    [Feature(985, "Signature D", Signature = true)] public sealed class SignatureD : Always { }

    [Feature(986, "Later", Since = 6)] public sealed class Later : Always { }
}

namespace ProceduralGalaxies.Core.Tests.Surface.Features
{
    using Synthetic;

    /// <summary>
    /// Selection (plan "Selection (deterministic)"): budgets and trimming, defaults outside the budget, exclusions,
    /// requirements, signatures without replacement, no repeated look inside a system, version gating, determinism and
    /// the body character's shares.
    /// </summary>
    public class SelectionTests
    {
        private static readonly Lazy<FeatureRegistry> SyntheticRegistry = new Lazy<FeatureRegistry>(() =>
            FeatureRegistry.Build(typeof(Always).Assembly.GetTypes().Where(t => t.Namespace == typeof(Always).Namespace && !t.IsAbstract)));

        private static FeatureRegistry Synthetic => SyntheticRegistry.Value;

        /// <summary>
        /// Optional winners on every solid body of the synthetic registry: 960-975, 977, 978, 981 (979 never has its
        /// requirement) and the signature features the body did not take as signatures (they may still appear as ordinary ones).
        /// </summary>
        private const int OptionalWinners = 19 + 4;

        [Fact]
        public void Budget_TrimsToTheBusyness_DefaultsAndSignaturesOutside()
        {
            int bodies = 0;
            var seenBusyness = new HashSet<Busyness>();
            foreach (SystemSelection sel in FeatureSample.Selections(Synthetic))
                foreach (BodySelection b in sel.Bodies)
                {
                    if (!b.State.HasSolidSurface)
                    {
                        Assert.False(b.Features.Any);
                        continue;
                    }
                    bodies++;
                    FeatureSet f = b.Features;
                    int budget = FeatureSelection.BudgetOf(f.Character.Busyness);
                    seenBusyness.Add(f.Character.Busyness);
                    int optional = f.Records.Count(r => r.Flags == RecordFlags.None);
                    Assert.Equal(budget, optional);
                    // Every winner is kept, trimmed or excluded; the one with a missing requirement is none of them.
                    int signatures = f.Records.Count(r => r.IsSignature);
                    Assert.Equal(OptionalWinners - signatures, optional + b.Trimmed.Count + b.Excluded.Count);
                    Assert.DoesNotContain(979, b.Trimmed);
                    Assert.False(f.Contains(979));
                    Assert.False(f.Contains(980));
                    Assert.False(f.Contains(986)); // Since 6
                    // The default is always there, flagged, and outside the budget.
                    Assert.Equal(RecordFlags.Default, f.Find(976)!.Flags);
                    Assert.True(signatures <= FeatureSelection.SignatureCount(f.Character.Busyness, b.State.Regime, 0.999));
                    Assert.True(f.Records.All(r => r.Problem(1e6) == null));

                    // Trimmed lowest score first: all weights and tiers are equal here, so the score is the roll stream's jitter.
                    ulong bodyBase = FeatureStreams.BodyBase(b.Id);
                    double Jitter(int n)
                    {
                        var d = new Draw(FeatureStreams.Roll(bodyBase, n));
                        d.Uniform();
                        return d.Uniform();
                    }
                    double keptMin = f.Records.Where(r => r.Flags == RecordFlags.None).Min(r => Jitter(r.Number));
                    foreach (int t in b.Trimmed) Assert.True(Jitter(t) <= keptMin, "SF-" + t + " trimmed above a kept feature on " + b.Id);
                }
            Assert.True(bodies > 10_000);
            Assert.Equal(3, seenBusyness.Count);
        }

        [Fact]
        public void Exclusions_AndRequirements_AreExact()
        {
            int both = 0, firstOnly = 0, secondOnly = 0, requiresDefault = 0;
            foreach (SystemSelection sel in FeatureSample.Selections(Synthetic))
                foreach (BodySelection b in sel.Bodies)
                {
                    if (!b.Features.Any) continue;
                    bool a = b.Features.Contains(977), c = b.Features.Contains(978);
                    if (a && c) both++;
                    if (a && !c) firstOnly++;
                    if (c && !a) secondOnly++;
                    if (b.Features.Contains(981)) requiresDefault++;
                    Assert.True(b.Excluded.Count <= 1);
                }
            Assert.Equal(0, both);
            Assert.True(firstOnly > 0 && secondOnly > 0, firstOnly + " / " + secondOnly);
            Assert.True(requiresDefault > 0);
        }

        [Fact]
        public void Since_GatesByVersion()
        {
            IReadOnlyList<SystemState> systems = FeatureSample.Systems;
            int at6 = 0;
            for (int i = 0; i < 200; i++)
            {
                SystemSelection v6 = SystemSelection.Compute(SystemState.Compute(systems[i].System, 6), Synthetic);
                Assert.Equal(6, v6.Version);
                foreach (BodySelection b in v6.Bodies)
                    if (b.Features.Contains(986)) at6++;
                foreach (int v in new[] { 1, 4 })
                    foreach (BodySelection b in SystemSelection.Compute(SystemState.Compute(systems[i].System, v), Synthetic).Bodies)
                    {
                        Assert.Same(FeatureSet.None, b.Features);
                        Assert.Equal("", b.LookKey);
                    }
            }
            Assert.True(at6 > 0);
        }

        /// <summary>Research 30 §8.3: two siblings of one regime (same parent, or both planets) never share a signature.</summary>
        [Fact]
        public void Signatures_NeverRepeatAmongSameRegimeSiblings()
        {
            foreach (FeatureRegistry registry in new[] { FeatureStubs.Registry, Synthetic })
            {
                int signatures = 0;
                foreach (SystemSelection sel in FeatureSample.Selections(registry))
                {
                    var used = new HashSet<string>();
                    foreach (BodySelection b in sel.Bodies)
                        foreach (FeatureRecord r in b.Features.Records)
                        {
                            if (!r.IsSignature) continue;
                            signatures++;
                            string key = (b.State.ParentId?.ToString() ?? "*") + "/" + b.State.Regime + "/" + r.Number;
                            Assert.True(used.Add(key), "signature SF-" + r.Number + " twice among " + key);
                        }
                }
                Assert.True(signatures > 5000, signatures + " signatures");
            }
        }

        /// <summary>Research 30 §8.3: no two solid bodies of one system share a look, on the stub features over the sample.</summary>
        [Fact]
        public void Looks_NeverRepeatInsideASystem_OnStubs()
        {
            int redrawn = 0, bodies = 0;
            foreach (SystemSelection sel in FeatureSample.Selections(FeatureStubs.Registry))
            {
                Assert.Equal(0, sel.Repeats);
                var looks = new HashSet<string>();
                foreach (BodySelection b in sel.Bodies)
                {
                    if (!b.Features.Any) continue;
                    bodies++;
                    string look = SelectionLook.Key(b.State, b.Features.Character, b.Features.Signatures());
                    Assert.Equal(look, b.LookKey);
                    Assert.True(looks.Add(look), "look " + look + " twice in " + sel.State.System.Star.Id);
                    Assert.NotEqual(SettleKind.Repeated, b.Settle);
                    if (b.Settle == SettleKind.Redrawn) redrawn++;
                    Assert.Contains(b.Features.Character.Palette, Palettes.Allowed(b.State));
                }
            }
            Assert.True(redrawn > 50, redrawn + " redrawn of " + bodies); // the redraw path is exercised
        }

        /// <summary>With no redraws allowed, repeated looks are broken by a forced signature, flagged as such.</summary>
        [Fact]
        public void ForcedSignature_BreaksARepeatWhenRedrawsCannot()
        {
            int forced = 0;
            IReadOnlyList<SystemState> systems = FeatureSample.Systems;
            foreach (SystemState state in systems)
            {
                SystemSelection sel = SystemSelection.Compute(state, FeatureStubs.Registry, 0);
                var looks = new HashSet<string>();
                foreach (BodySelection b in sel.Bodies)
                {
                    if (!b.Features.Any) continue;
                    if (b.Settle != SettleKind.Repeated) Assert.True(looks.Add(b.LookKey));
                    if (b.Settle != SettleKind.ForcedSignature) continue;
                    forced++;
                    FeatureRecord[] f = b.Features.Records.Where(r => (r.Flags & RecordFlags.Forced) != 0).ToArray();
                    Assert.Single(f);
                    Assert.True(f[0].IsSignature);
                    Assert.Equal(BodyCharacter.Draw(b.State, FeatureStreams.BodyBase(b.Id)), b.Features.Character); // the natural character
                }
            }
            Assert.True(forced > 20, forced + " forced signatures");
        }

        [Fact]
        public void Selection_IsDeterministicAndThreadIndependent()
        {
            IReadOnlyList<SystemState> systems = FeatureSample.Systems;
            SystemSelection[] cached = FeatureSample.Selections(FeatureStubs.Registry);
            for (int i = 0; i < 300; i++)
            {
                SystemSelection again = SystemSelection.Compute(SystemState.Compute(systems[i].System, FeatureSample.Version), FeatureStubs.Registry);
                for (int k = 0; k < again.Bodies.Count; k++)
                {
                    Assert.Equal(cached[i].Bodies[k].Features, again.Bodies[k].Features);
                    Assert.Equal(cached[i].Bodies[k].LookKey, again.Bodies[k].LookKey);
                }
            }
            FeatureCensus one = FeatureCensus.Run(VarietyRegressionTests.Sampler, 60, FeatureSample.Version, FeatureStubs.Registry, 1);
            FeatureCensus many = FeatureCensus.Run(VarietyRegressionTests.Sampler, 60, FeatureSample.Version, FeatureStubs.Registry, 8);
            Assert.Equal(one.Digest, many.Digest);
            Assert.Equal(one.Lines(), many.Lines());
        }

        /// <summary>
        /// Parameters come from per-SF streams: removing one feature from the registry leaves every other record of a body
        /// with the same character bit-identical.
        /// </summary>
        [Fact]
        public void Parameters_AreIndependentPerFeature()
        {
            FeatureRegistry fewer = FeatureRegistry.Build(FeatureStubs.Types().Where(t => t != typeof(StubBoulderFields)));
            SystemSelection[] a = FeatureSample.Selections(FeatureStubs.Registry), b = FeatureSample.Selections(fewer);
            int compared = 0;
            for (int i = 0; i < a.Length; i++)
                for (int k = 0; k < a[i].Bodies.Count; k++)
                {
                    FeatureSet x = a[i].Bodies[k].Features, y = b[i].Bodies[k].Features;
                    Assert.False(y.Contains(933));
                    if (!x.Character.Equals(y.Character)) continue;
                    foreach (FeatureRecord r in x.Records)
                    {
                        FeatureRecord? other = y.Find(r.Number);
                        if (other == null) continue;
                        Assert.Equal(r, other);
                        compared++;
                    }
                }
            Assert.True(compared > 30_000, compared + " records compared");
        }

        /// <summary>Research 30 §8.2: busyness 45/40/15, contrast 25/50/25, maria on DL and SL 40/40/20, about 20 % off-axis palettes.</summary>
        [Fact]
        public void Character_SharesMatchTheResearch()
        {
            var busy = new int[4];
            var contrast = new int[4];
            var mare = new int[4];
            int bodies = 0, offAxis = 0, mareBodies = 0;
            foreach (PlanetState s in FeatureSample.SolidBodies)
            {
                BodyCharacter c = BodyCharacter.Draw(s, FeatureStreams.BodyBase(s.Id));
                Assert.Null(c.Problem());
                Assert.Equal(c, BodyCharacter.Draw(s, FeatureStreams.BodyBase(s.Id)));
                bodies++;
                busy[(int)c.Busyness]++;
                contrast[(int)c.Contrast]++;
                if (c.Palette != Palettes.OnAxis(s)) offAxis++;
                Assert.Contains(c.Palette, Palettes.Allowed(s));
                Assert.Contains(Palettes.OnAxis(s), Palettes.Allowed(s));
                Assert.Contains(c.Theme, Themes.Of(s.Regime));
                bool mareRegime = s.Regime == TectonicRegime.DeadLid || s.Regime == TectonicRegime.StagnantLid;
                Assert.Equal(mareRegime, c.Mare != MareClass.None);
                if (mareRegime)
                {
                    mareBodies++;
                    mare[(int)c.Mare]++;
                }
                for (int attempt = 1; attempt <= FeatureSelection.MaxRedraws; attempt++)
                {
                    BodyCharacter r = BodyCharacter.Redraw(s, c, FeatureStreams.BodyBase(s.Id), attempt);
                    Assert.Null(r.Problem());
                    Assert.Equal(c.Theme, r.Theme);
                    Assert.Equal(c.Relief, r.Relief);
                    Assert.Equal(c.Contrast, r.Contrast);
                    Assert.Equal(c.Mare, r.Mare);
                    Assert.Contains(r.Palette, Palettes.Allowed(s));
                }
            }
            Assert.InRange(busy[(int)Busyness.Quiet] / (double)bodies, 0.43, 0.47);
            Assert.InRange(busy[(int)Busyness.Moderate] / (double)bodies, 0.38, 0.42);
            Assert.InRange(busy[(int)Busyness.Busy] / (double)bodies, 0.13, 0.17);
            Assert.InRange(contrast[(int)Contrast.Low] / (double)bodies, 0.23, 0.27);
            Assert.InRange(contrast[(int)Contrast.High] / (double)bodies, 0.23, 0.27);
            Assert.InRange(mare[(int)MareClass.NoMaria] / (double)mareBodies, 0.37, 0.43);
            Assert.InRange(mare[(int)MareClass.Partial] / (double)mareBodies, 0.37, 0.43);
            Assert.InRange(mare[(int)MareClass.MareWorld] / (double)mareBodies, 0.17, 0.23);
            Assert.InRange(offAxis / (double)bodies, 0.12, 0.21);
        }

        /// <summary>Research 30 §8.3: about 20 % of quiet-heavy dead lids and dead ice have no signature (with stubs as candidates).</summary>
        [Fact]
        public void Signatures_NoneOnAboutAFifthOfDeadBodies()
        {
            int dead = 0, none = 0;
            foreach (SystemSelection sel in FeatureSample.Selections(FeatureStubs.Registry))
                foreach (BodySelection b in sel.Bodies)
                {
                    if (b.State.Regime != TectonicRegime.DeadLid && b.State.Regime != TectonicRegime.DeadIce) continue;
                    dead++;
                    if (b.Features.Signatures().Count == 0) none++;
                }
            Assert.InRange(none / (double)dead, 0.15, 0.25);
        }

        [Fact]
        public void SignatureCount_FollowsBusyness()
        {
            Assert.Equal(0, FeatureSelection.SignatureCount(Busyness.Quiet, TectonicRegime.DeadLid, 0.44));
            Assert.Equal(1, FeatureSelection.SignatureCount(Busyness.Quiet, TectonicRegime.DeadLid, 0.46));
            Assert.Equal(1, FeatureSelection.SignatureCount(Busyness.Quiet, TectonicRegime.MobileLid, 0.30));
            Assert.Equal(0, FeatureSelection.SignatureCount(Busyness.Quiet, TectonicRegime.MobileLid, 0.20));
            Assert.Equal(1, FeatureSelection.SignatureCount(Busyness.Moderate, TectonicRegime.DeadIce, 0.1));
            Assert.Equal(2, FeatureSelection.SignatureCount(Busyness.Moderate, TectonicRegime.DeadIce, 0.9));
            Assert.Equal(2, FeatureSelection.SignatureCount(Busyness.Busy, TectonicRegime.HeatPipe, 0.1));
            Assert.Equal(3, FeatureSelection.SignatureCount(Busyness.Busy, TectonicRegime.HeatPipe, 0.9));
            Assert.Equal(0, FeatureSelection.SignatureCount(Busyness.None, TectonicRegime.HeatPipe, 0.9));
            Assert.Equal(new[] { 0, 3, 6, 12 }, new[] { Busyness.None, Busyness.Quiet, Busyness.Moderate, Busyness.Busy }.Select(FeatureSelection.BudgetOf).ToArray());
            Assert.Equal(FeatureSelection.CommonChance, FeatureSelection.TierChance(Tier.Common));
            Assert.Equal(FeatureSelection.AnomalyChance, FeatureSelection.TierChance(Tier.Anomaly));
            for (Tier t = Tier.Common; t < Tier.Anomaly; t++)
            {
                Assert.True(FeatureSelection.TierChance(t) > FeatureSelection.TierChance(t + 1));
                Assert.True(FeatureSelection.TierRank(t) < FeatureSelection.TierRank(t + 1));
            }
        }

        [Fact]
        public void Census_ChecksHoldOnStubs()
        {
            FeatureCensus c = FeatureCensus.Run(VarietyRegressionTests.Sampler, VarietySampler.ReducedSystemsPerSeed, FeatureSample.Version, FeatureStubs.Registry,
                Environment.ProcessorCount);
            Assert.Equal(0, c.SiblingSignatureRepeats);
            Assert.Equal(0, c.SystemLookRepeats);
            Assert.Equal(0, c.Repeats);
            foreach (string check in new[] { "check.overBudget", "check.badSet", "check.badCharacter", "check.lookMismatch", "check.paletteNotAllowed" })
                Assert.Equal(0, c[check]);
            Assert.True(c["records.anomalies"] >= 0);
            Assert.Contains(c.Lines(FeatureStubs.Registry), l => l.StartsWith("SF-901 ", StringComparison.Ordinal) && l.EndsWith("Stub impact basin", StringComparison.Ordinal));
        }

        /// <summary>The Core registry is empty in wave 0: selection then sets only the character, and the census says so.</summary>
        [Fact]
        public void CoreRegistry_SelectsCharacterOnly()
        {
            foreach (SystemSelection sel in FeatureSample.Selections(FeatureRegistry.Default).Take(500))
                foreach (BodySelection b in sel.Bodies)
                {
                    Assert.Equal(b.State.HasSolidSurface, b.Features.Any);
                    if (FeatureRegistry.Default.Count == 0) Assert.Equal(0, b.Features.Count);
                }
        }

        [Fact]
        public void Stream_HelpersAreBoundedAndIndependent()
        {
            var r = new FeatureStream(AddressHash.Combine(1, 2));
            var copy = new FeatureStream(AddressHash.Combine(1, 2));
            ulong s1 = r.NextSeed(), s2 = r.NextSeed();
            Assert.NotEqual(s1, s2);
            Assert.Equal(copy.Uniform(), r.Uniform()); // seeds draw nothing
            int[] picks = new int[3];
            double logSum = 0;
            for (int i = 0; i < 20_000; i++)
            {
                double p = r.PowerLaw(10, 1000, 2);
                Assert.InRange(p, 10, 1000);
                double l = r.PowerLaw(10, 1000, 1);
                Assert.InRange(l, 10, 1000);
                logSum += Math.Log10(l);
                r.UnitVector(out double x, out double y, out double z);
                Assert.Equal(1, x * x + y * y + z * z, 12);
                picks[r.Pick(1, 0, 3)]++;
            }
            Assert.Equal(0, picks[1]);
            Assert.InRange(picks[2] / 20_000.0, 0.73, 0.77);
            Assert.InRange(logSum / 20_000, 1.95, 2.05); // exponent 1: log-uniform, mean log10 = 2
        }
    }
}
