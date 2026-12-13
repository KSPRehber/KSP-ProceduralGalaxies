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

namespace ProceduralGalaxies.Core.Tests.Surface.Features.Probes
{
    /// <summary>
    /// Signature features at the rare end of the ladder (the W5 review's failing case): before the roll gate, a very rare or
    /// anomaly-tier hero was held by 1-4 % of its eligible bodies whatever its chance. Kept out of the synthetic namespace.
    /// </summary>
    public abstract class ProbeHero : FeatureDef
    {
        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w) => w.Param(r.Uniform());
    }

    /// <summary>Eligible on dead-ice moons (the shape of research 30's SF-24, SF-109 and SF-136).</summary>
    public abstract class DeadIceMoonHero : ProbeHero
    {
        public override Eligibility Needs(PlanetState s) => s.Regime == TectonicRegime.DeadIce && s.IsMoon ? Eligibility.Eligible : Eligibility.No;
    }

    /// <summary>Eligible on any solid body with a regime (the shape of SF-198).</summary>
    public abstract class AnySolidHero : ProbeHero
    {
        public override Eligibility Needs(PlanetState s) => s.HasSolidSurface && s.Regime != TectonicRegime.None ? Eligibility.Eligible : Eligibility.No;
    }

    [Feature(941, "Probe very rare hero", Tier = Tier.VeryRare, Signature = true)] public sealed class VeryRareHero : DeadIceMoonHero { }

    [Feature(942, "Probe very rare hero at a vanishing chance", Tier = Tier.VeryRare, Signature = true)]
    public sealed class FaintVeryRareHero : DeadIceMoonHero
    {
        public override double Chance(PlanetState s) => 1e-6;
    }

    [Feature(943, "Probe anomaly hero", Tier = Tier.Anomaly, Signature = true)] public sealed class AnomalyHero : AnySolidHero { }

    [Feature(944, "Probe anomaly hero at a vanishing chance", Tier = Tier.Anomaly, Signature = true)]
    public sealed class FaintAnomalyHero : AnySolidHero
    {
        public override double Chance(PlanetState s) => 1e-9;
    }

    /// <summary>An anomaly-tier hero that always wins its roll (its own registry only): it must keep the anomaly flag.</summary>
    [Feature(945, "Probe anomaly hero that always rolls", Tier = Tier.Anomaly, Signature = true)]
    public sealed class AlwaysAnomalyHero : AnySolidHero
    {
        public override double Chance(PlanetState s) => 1;
    }
}

namespace ProceduralGalaxies.Core.Tests.Surface.Features
{
    using Probes;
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

        /// <summary>The stubs plus the four rare-end probe heroes (941-944).</summary>
        private static readonly Lazy<FeatureRegistry> ProbeRegistryLazy = new Lazy<FeatureRegistry>(() =>
        {
            List<Type> types = FeatureStubs.Types();
            types.AddRange(new[] { typeof(VeryRareHero), typeof(FaintVeryRareHero), typeof(AnomalyHero), typeof(FaintAnomalyHero) });
            return FeatureRegistry.Build(types);
        });

        private static FeatureRegistry ProbeRegistry => ProbeRegistryLazy.Value;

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
                Assert.True(signatures > 4000, signatures + " signatures");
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

        /// <summary>
        /// SF-152 and F26 (the W5 review's carbon case): in a carbon-rich system every rocky body keeps the carbon look and no
        /// icy body takes a water-ice palette, through the natural draw, the off-axis draw, the system pass's redraws, its
        /// forced signatures and its exhaustive step. The sample's 3,000 systems are recomputed with the carbon roll forced
        /// (vetoed where a system holds an ocean or oxygen): about 2,900 carbon systems and 10,000 bodies instead of the
        /// sample's handful. The assertions spell the rule out rather than reading <see cref="Palettes.Allowed"/>.
        /// </summary>
        [Fact]
        public void CarbonSystems_KeepTheCarbonLook()
        {
            var carbonRoll = new SystemRolls { CarbonTheme = 0, CarbonToOxygen = 0, CarbonRichRatio = 0.5 };
            var census = new FeatureCensus();
            int systems = 0, rocky = 0, icy = 0, icyOther = 0, redrawn = 0, offAxis = 0, exhaustive = 0, repeats = 0;
            void Keeps(PlanetState s, PaletteFamily p, string where)
            {
                string why = where + " " + p + " on " + s.Kind + " " + s.Id;
                Assert.True(p != PaletteFamily.CleanIce && p != PaletteFamily.DirtyIce, why);
                if (BodyCharacter.IcyKind(s.Kind))
                    Assert.True(p == PaletteFamily.Carbonaceous || p == PaletteFamily.Tholin || p == PaletteFamily.VolatileIce, why);
                else
                    Assert.True(p == PaletteFamily.Carbonaceous, why);
            }

            foreach (SystemState plain in FeatureSample.Systems)
            {
                SystemState state = SystemState.Compute(plain.System, FeatureSample.Version, null, carbonRoll);
                if ((state.Theme & SystemTheme.CarbonRich) == 0) continue; // vetoed: the system holds an ocean or oxygen
                systems++;
                foreach (PlanetState s in state.Bodies)
                {
                    if (!s.HasSolidSurface) continue;
                    Assert.False(s.HasWater, s.Describe());
                    if (BodyCharacter.IcyKind(s.Kind)) icy++;
                    else rocky++;
                    ulong bodyBase = FeatureStreams.BodyBase(s.Id);
                    BodyCharacter natural = BodyCharacter.Draw(s, bodyBase);
                    Keeps(s, natural.Palette, "natural");
                    Keeps(s, Palettes.OnAxis(s), "on axis");
                    Assert.Contains(Palettes.OnAxis(s), Palettes.Allowed(s));
                    foreach (PaletteFamily p in Palettes.Allowed(s)) Keeps(s, p, "allowed");
                    for (int i = 0; i < 64; i++) Keeps(s, Palettes.OffAxis(s, (i + 0.5) / 64), "off axis");
                    if (natural.Palette != Palettes.OnAxis(s)) offAxis++;
                    for (int attempt = 1; attempt <= FeatureSelection.MaxRedraws; attempt++)
                        Keeps(s, BodyCharacter.Redraw(s, natural, bodyBase, attempt).Palette, "redraw " + attempt);
                }

                SystemSelection withStubs = SystemSelection.Compute(state, FeatureStubs.Registry);
                census.Add(withStubs);
                repeats += withStubs.Repeats;
                // The Core registry (empty in wave 0) and no redraws send the repeats on to the forced and exhaustive steps.
                foreach (SystemSelection sel in new[] { withStubs, SystemSelection.Compute(state, FeatureRegistry.Default),
                             SystemSelection.Compute(state, FeatureStubs.Registry, 0), SystemSelection.Compute(state, FeatureRegistry.Default, 0) })
                    foreach (BodySelection b in sel.Bodies)
                    {
                        if (!b.Features.Any) continue;
                        Keeps(b.State, b.Features.Character.Palette, b.Settle.ToString());
                        if (b.Settle == SettleKind.Exhaustive) exhaustive++;
                        if (sel != withStubs) continue;
                        if (b.Settle == SettleKind.Redrawn) redrawn++;
                        if (BodyCharacter.IcyKind(b.State.Kind) && b.Features.Character.Palette != PaletteFamily.Carbonaceous) icyOther++;
                    }
            }
            Assert.True(systems > 2500, systems + " carbon systems");
            Assert.True(rocky > 5000 && icy > 3000, rocky + " rocky, " + icy + " icy carbon-system bodies");
            Assert.True(redrawn > 300, redrawn + " redrawn"); // the redraws that used to leave the carbon look
            Assert.True(exhaustive > 100, exhaustive + " exhaustive");
            Assert.True(offAxis > 50, offAxis + " off axis"); // icy bodies only: a rocky carbon body has one family
            Assert.True(icyOther > 1000, icyOther + " icy bodies in Tholin or VolatileIce"); // the icy families still vary
            Assert.Equal(rocky + icy, census["carbon.bodies"]);
            Assert.Equal(0, census["check.carbonSystemPalette"]);
            Assert.Equal(0, census["check.paletteNotAllowed"]);
            Assert.Equal(rocky, census["carbon.rocky.Carbonaceous"]);
            Assert.Equal(0, census["carbon.icy.CleanIce"] + census["carbon.icy.DirtyIce"]);
            // One rocky family leaves busyness and signatures to tell siblings apart. With the stubs 33 bodies of the 10,000
            // repeat a look: systems with a dozen or more dead-ice moons that never convected, where the carbon look leaves one
            // or two palettes and the stubs' rules leave few heroes: SF-104 and SF-58 no grooves or palimpsests, and the §6.1
            // dense-crater row no impact or relic basins on young (under 3 Gyr) or wet ground, so a young carbon system's
            // airless dead-ice moons have the ray stub alone (8 before the §6.1 sweep, 2 before the W5 sweep). Carbon systems
            // are 1 in 1,000 of the galaxy, the audit sample's real ones repeat none, and real features (giant craters, knobby
            // terrain, equatorial ridges) add heroes these stubs lack.
            Assert.True(repeats * 200 <= rocky + icy, repeats + " repeated looks");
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

        /// <summary>
        /// Research 30 §8.2: busyness 45/40/15, contrast 25/50/25, maria 40/40/20 where they can form (SF-44: stagnant lids and
        /// dead lids with volcanism before) and none on the other dead lids, about 20 % off-axis palettes; the theme is one the
        /// body's state allows.
        /// </summary>
        [Fact]
        public void Character_SharesMatchTheResearch()
        {
            var busy = new int[4];
            var contrast = new int[4];
            var mare = new int[4];
            int bodies = 0, offAxis = 0, mareBodies = 0, neverVolcanic = 0;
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
                Assert.Contains(c.Theme, Themes.Of(s));
                bool mareRegime = s.Regime == TectonicRegime.DeadLid || s.Regime == TectonicRegime.StagnantLid;
                Assert.Equal(mareRegime, c.Mare != MareClass.None);
                if (mareRegime && !Themes.MareCapable(s))
                {
                    Assert.Equal(MareClass.NoMaria, c.Mare);
                    neverVolcanic++;
                }
                else if (mareRegime)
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
            Assert.True(mareBodies > 2000 && neverVolcanic > 2000, mareBodies + " mare-capable, " + neverVolcanic + " never volcanic");
        }

        /// <summary>
        /// Research 30 §8.2-§8.3: the signature cap leaves about 20 % of dead lids and dead ice without a hero. The cap is a
        /// ceiling filled only from the body's roll winners, so with few candidates more bodies go without (the census prints
        /// both shares; W8 sets the real candidates' chances against them); a body whose cap is 0 holds no hero but a forced one.
        /// </summary>
        [Fact]
        public void Signatures_CapLeavesAboutAFifthOfDeadBodiesWithout()
        {
            int dead = 0, capZero = 0, none = 0;
            foreach (SystemSelection sel in FeatureSample.Selections(FeatureStubs.Registry))
                foreach (BodySelection b in sel.Bodies)
                {
                    if (b.State.Regime != TectonicRegime.DeadLid && b.State.Regime != TectonicRegime.DeadIce) continue;
                    dead++;
                    int cap = FeatureSelection.SignatureCount(b.Features.Character.Busyness, b.State.Regime,
                        FeatureSelection.SignatureCountRoll(FeatureStreams.BodyBase(b.Id)));
                    if (b.Features.Signatures().Count == 0) none++;
                    if (cap != 0) continue;
                    capZero++;
                    Assert.DoesNotContain(b.Features.Records, r => r.IsSignature && (r.Flags & RecordFlags.Forced) == 0);
                }
            Assert.InRange(capZero / (double)dead, 0.15, 0.25);
            Assert.True(none >= capZero * 0.95, none + " of " + dead + " dead bodies without a signature, cap 0 on " + capZero);
        }

        /// <summary>
        /// The W5 review's failing case: a signature's share follows its chance. Every held feature but a default or a forced
        /// signature won its roll (under chance × weight); a signature never exceeds the body's cap; a forced signature is
        /// common, uncommon or rare; an anomaly-tier record is flagged as one; heroes go to the rarest winners first (a
        /// signature-capable winner held as a plain feature is never rarer than a hero, unless an earlier sibling of its
        /// regime took it). Checked with the natural redraws and with none (which forces many signatures).
        /// </summary>
        [Fact]
        public void Signatures_ComeOnlyFromRollWinners_ForcedNeverVeryRareOrAnomaly()
        {
            FeatureRegistry reg = ProbeRegistry;
            SystemSelection[] natural = FeatureSample.Selections(reg);
            IReadOnlyList<SystemState> systems = FeatureSample.Systems;
            foreach (int redraws in new[] { FeatureSelection.MaxRedraws, 0 })
            {
                int signatures = 0, forced = 0, rareFirst = 0;
                for (int k = 0; k < systems.Count; k++)
                {
                    SystemSelection sel = redraws == FeatureSelection.MaxRedraws ? natural[k] : SystemSelection.Compute(systems[k], reg, redraws);
                    var used = new HashSet<string>(); // parent/regime/SF of earlier siblings' signatures
                    foreach (BodySelection b in sel.Bodies)
                    {
                        if (!b.Features.Any) continue;
                        string group = (b.State.ParentId?.ToString() ?? "*") + "/" + (int)b.State.Regime + "/";
                        ulong bodyBase = FeatureStreams.BodyBase(b.Id);
                        var planner = new BodyPlanner(b.State, reg, sel.Version, bodyBase, BodyCharacter.Draw(b.State, bodyBase));
                        BodyCharacter c = b.Features.Character;
                        int cap = FeatureSelection.SignatureCount(c.Busyness, b.State.Regime, FeatureSelection.SignatureCountRoll(bodyBase));
                        int heroes = 0;
                        foreach (FeatureRecord r in b.Features.Records)
                        {
                            int i = reg.IndexOf(r.Number);
                            Tier tier = planner.TierOf(i);
                            Assert.Equal(tier == Tier.Anomaly, (r.Flags & RecordFlags.Anomaly) != 0);
                            if ((r.Flags & RecordFlags.Default) != 0) continue;
                            if ((r.Flags & RecordFlags.Forced) != 0)
                            {
                                forced++;
                                Assert.True(r.IsSignature);
                                Assert.True(FeatureSelection.Forceable(tier), "forced " + tier + " SF-" + r.Number + " on " + b.Id);
                                continue;
                            }
                            Assert.True(planner.Won(i, c), "SF-" + r.Number + " held on " + b.Id + " without winning its roll");
                            if (!r.IsSignature) continue;
                            signatures++;
                            heroes++;
                        }
                        Assert.True(heroes <= cap, b.Id + ": " + heroes + " signatures over its cap " + cap);
                        // Rarest first: no plain signature-capable winner (free of requirements and not taken by a sibling)
                        // is rarer than a non-forced hero.
                        foreach (FeatureRecord plain in b.Features.Records)
                        {
                            int pi = reg.IndexOf(plain.Number);
                            if (plain.Flags != RecordFlags.None || !reg.Features[pi].Info.Signature || reg.RequiresOf(pi).Count > 0) continue;
                            if (used.Contains(group + plain.Number)) continue;
                            foreach (FeatureRecord hero in b.Features.Records)
                            {
                                if (!hero.IsSignature || (hero.Flags & RecordFlags.Forced) != 0) continue;
                                Assert.False(planner.TierOf(pi) > planner.TierOf(reg.IndexOf(hero.Number)),
                                    b.Id + ": " + planner.TierOf(pi) + " SF-" + plain.Number + " is plain while " + planner.TierOf(reg.IndexOf(hero.Number)) +
                                    " SF-" + hero.Number + " is a hero");
                                rareFirst++;
                            }
                        }
                        foreach (int sf in b.Features.Signatures()) used.Add(group + sf);
                    }
                }
                Assert.True(signatures > 3000, signatures + " signatures");
                // Coverage (about 700 pairs: SF-104 and SF-58 keep the groove and palimpsest stubs off never-heated dead ice).
                Assert.True(rareFirst > 500, rareFirst + " hero and plain-winner pairs compared");
                if (redraws == 0) Assert.True(forced > 20, forced + " forced signatures");
            }
        }

        /// <summary>
        /// The review's probes on the sample: at a vanishing chance a very rare or anomaly-tier hero is on no body (before the
        /// roll gate: 87 and 135 bodies); at its tier's chance its share of eligible bodies sits in the tier's band, and the
        /// very rare one occurs. An anomaly-tier hero stays flagged as an anomaly.
        /// </summary>
        [Fact]
        public void RareEndHeroes_ShareFollowsTheChance()
        {
            long deadIceMoons = 0, solid = 0;
            var held = new Dictionary<int, long> { [941] = 0, [942] = 0, [943] = 0, [944] = 0 };
            foreach (SystemSelection sel in FeatureSample.Selections(ProbeRegistry))
                foreach (BodySelection b in sel.Bodies)
                {
                    if (!b.State.HasSolidSurface) continue;
                    if (b.State.Regime == TectonicRegime.DeadIce && b.State.IsMoon) deadIceMoons++;
                    if (b.State.Regime != TectonicRegime.None) solid++;
                    foreach (FeatureRecord r in b.Features.Records)
                    {
                        if (!held.ContainsKey(r.Number)) continue;
                        held[r.Number]++;
                        Assert.Equal(0, (int)(r.Flags & RecordFlags.Forced));
                        if (r.Number >= 943) Assert.NotEqual(0, (int)(r.Flags & RecordFlags.Anomaly));
                    }
                }
            Assert.True(deadIceMoons > 1000 && solid > 10_000, deadIceMoons + " dead-ice moons, " + solid + " solid bodies");
            Assert.Equal(0, held[942]);
            Assert.Equal(0, held[944]);
            Assert.True(held[941] > 0, "the very rare hero never occurs");
            Assert.Equal(0, FeatureCensus.BandVerdict(Tier.VeryRare, deadIceMoons, held[941]));
            Assert.Equal(0, FeatureCensus.BandVerdict(Tier.Anomaly, solid, held[943]));
        }

        /// <summary>An anomaly-tier feature keeps <see cref="RecordFlags.Anomaly"/> whether it is a body's hero or not.</summary>
        [Fact]
        public void AnomalyTierHero_KeepsTheAnomalyFlag()
        {
            FeatureRegistry reg = FeatureRegistry.Build(new[] { typeof(AlwaysAnomalyHero) });
            int asSignature = 0, outsideBudget = 0;
            foreach (SystemSelection sel in FeatureSample.Selections(reg))
                foreach (BodySelection b in sel.Bodies)
                {
                    if (!b.State.HasSolidSurface || b.State.Regime == TectonicRegime.None) continue;
                    FeatureRecord? r = b.Features.Find(945);
                    Assert.NotNull(r);
                    Assert.NotEqual(0, (int)(r!.Flags & RecordFlags.Anomaly));
                    if (r.IsSignature) asSignature++;
                    else outsideBudget++;
                }
            Assert.True(asSignature > 1000 && outsideBudget > 1000, asSignature + " as a signature, " + outsideBudget + " outside the budget");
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
            foreach (string check in new[] { "check.overBudget", "check.badSet", "check.badCharacter", "check.lookMismatch", "check.paletteNotAllowed",
                         "check.carbonSystemPalette", "check.signaturesOverCap", "check.ruleBreaks", "check.alternativeBreaks",
                         "check.mareWithoutVolcanism", "check.groovesWithoutPastHeat", "check.sulfurPaletteRegime" })
                Assert.Equal(0, c[check]);
            Assert.Equal(0, c.RuleBreaks);
            Assert.True(c["records.anomalies"] >= 0);
            List<string> lines = c.Lines(FeatureStubs.Registry);
            Assert.Contains(lines, l => l.StartsWith("SF-901 ", StringComparison.Ordinal) && l.EndsWith("Stub impact basin", StringComparison.Ordinal));
            // Per tier: every signature stub inside its band; SF-925, the deliberate non-signature anomaly, above.
            Assert.Empty(c.SignatureSharesOutOfBand());
            Assert.Contains("check.signatureTierOutOfBand 0", lines);
            for (Tier t = Tier.Common; t <= Tier.Anomaly; t++) Assert.Contains(lines, l => l.StartsWith("tierSummary." + t + " band ", StringComparison.Ordinal));
            Assert.Contains(c.TierShares(), s => s.Number == 925 && s.Tier == Tier.Anomaly && s.Verdict > 0 && !s.SignatureCapable);
            Assert.Contains(lines, l => l.StartsWith("tier.SF-924.VeryRare ", StringComparison.Ordinal) && l.Contains(" inside "));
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
