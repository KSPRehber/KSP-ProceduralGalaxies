using System;
using System.Collections.Generic;
using System.Linq;
using ProceduralGalaxies.Core.Surface.Features;
using ProceduralGalaxies.Core.Surface.State;
using ProceduralGalaxies.Core.Surface.Variety;
using ProceduralGalaxies.Core.Systems;
using ProceduralGalaxies.Core.Tests.Surface.Variety;
using ProceduralGalaxies.GoldenCheck.Stubs;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Surface.Features
{
    /// <summary>
    /// The W5 sweep: every rule of <see cref="FeatureRules"/> (the F rules, Table A rows, §5.2 rules and research "Needs" lines a
    /// character dial can express) holds on every path a character can take (the natural draw, every theme the state allows,
    /// the off-axis palette draw, the redraws, every allowed palette of the exhaustive step, and the settled selections with
    /// the Core registry and the stubs), on the feature sample (about 10,600 solid bodies) and in the census on the reduced
    /// sample. The review's failing bodies are pinned.
    /// </summary>
    public class FeatureRulesTests
    {
        private static PlanetState Body(string id) =>
            FeatureSample.SolidBodies.FirstOrDefault(s => s.Id.ToString() == id) ?? throw new InvalidOperationException("no body " + id + " in the sample");

        private static void Holds(PlanetState s, BodyCharacter c, string path, FeatureRules.Dial? only = null)
        {
            foreach (FeatureRules.Rule r in FeatureRules.All)
                if ((only == null || r.Dial == only) && r.Breaks(s, c))
                    Assert.Fail(r.Id + " (" + r.Text + ") broken by the " + path + " character " + c + " of " + s.Id + ": " + s);
        }

        [Fact]
        public void Rules_HoldOnEveryPathOfTheCharacter()
        {
            var applies = new int[FeatureRules.All.Count];
            int bodies = 0;
            foreach (PlanetState s in FeatureSample.SolidBodies)
            {
                bodies++;
                ulong bodyBase = FeatureStreams.BodyBase(s.Id);
                BodyCharacter c = BodyCharacter.Draw(s, bodyBase);
                Holds(s, c, "natural");
                for (int i = 0; i < FeatureRules.All.Count; i++)
                    if (FeatureRules.All[i].Applies(s, c)) applies[i]++;
                foreach (Theme t in Themes.Of(s))
                    Holds(s, new BodyCharacter(c.Busyness, t, c.Contrast, c.Relief, c.Palette, c.Mare, c.MareFraction), "theme " + t, FeatureRules.Dial.Theme);
                for (int k = 0; k < 64; k++)
                    Holds(s, c.With(c.Busyness, Palettes.OffAxis(s, (k + 0.5) / 64)), "off-axis", FeatureRules.Dial.Palette);
                Holds(s, c.With(c.Busyness, Palettes.OnAxis(s)), "on-axis", FeatureRules.Dial.Palette);
                foreach (PaletteFamily p in Palettes.Allowed(s)) Holds(s, c.With(c.Busyness, p), "allowed " + p, FeatureRules.Dial.Palette);
                for (int attempt = 1; attempt <= FeatureSelection.MaxRedraws; attempt++)
                    Holds(s, BodyCharacter.Redraw(s, c, bodyBase, attempt), "redraw " + attempt);
            }
            Assert.True(bodies > 10_000);
            // Every rule meets bodies on the sample (no rule is vacuous).
            for (int i = 0; i < applies.Length; i++) Assert.True(applies[i] > 0, FeatureRules.All[i].Id + " applies to no sampled body");
        }

        /// <summary>The settled characters (redraws, forced signatures, the exhaustive step) with the Core registry and the stubs.</summary>
        [Fact]
        public void Rules_HoldOnSettledSelections()
        {
            int exhaustive = 0, redrawn = 0;
            foreach (FeatureRegistry registry in new[] { FeatureRegistry.Default, FeatureStubs.Registry })
                foreach (SystemSelection sel in FeatureSample.Selections(registry))
                    foreach (BodySelection b in sel.Bodies)
                    {
                        if (!b.Features.Any) continue;
                        Holds(b.State, b.Features.Character, b.Settle.ToString());
                        if (b.Settle == SettleKind.Exhaustive) exhaustive++;
                        if (b.Settle == SettleKind.Redrawn) redrawn++;
                    }
            Assert.True(exhaustive > 10 && redrawn > 500, exhaustive + " exhaustive, " + redrawn + " redrawn");
        }

        [Fact]
        public void Census_NoRuleBreaks_OnTheReducedSample()
        {
            foreach (FeatureRegistry registry in new[] { FeatureRegistry.Default, FeatureStubs.Registry })
            {
                FeatureCensus c = FeatureCensus.Run(VarietyRegressionTests.Sampler, VarietySampler.ReducedSystemsPerSeed, FeatureSample.Version, registry,
                    Environment.ProcessorCount);
                Assert.Equal(0, c.RuleBreaks);
                foreach (string check in new[] { "check.ruleBreaks", "check.alternativeBreaks", "check.mareWithoutVolcanism", "check.groovesWithoutPastHeat",
                             "check.sulfurPaletteRegime", "check.paletteNotAllowed", "check.carbonSystemPalette" })
                    Assert.Equal(0, c[check]);
                foreach (FeatureRules.Rule r in FeatureRules.All)
                {
                    Assert.Equal(0, c.RuleCount(r.Id, 1));
                    Assert.Equal(0, c.RuleCount(r.Id, 2));
                }
                List<string> lines = c.Lines(registry);
                Assert.Contains(lines, l => l.StartsWith("rule.SF-44.maria dial Mare applies ", StringComparison.Ordinal) && l.EndsWith(" breaks 0 alternativeBreaks 0"));
                Assert.Contains("check.mareWithoutVolcanism.total 0", lines);
                Assert.Contains("check.sulfurPaletteRegime.total 0", lines);
                Assert.True(c["owner.matrix.impactLiquid"] > 0); // the owner's lines are measured
            }
        }

        /// <summary>
        /// SF-44 (the W5 review's mare case): a dead lid whose own state records no volcanism (PS-10 past regime DL, PS-11
        /// impact units only) has no maria and never leads with them; the dead lids that had volcanism, and the stagnant lids,
        /// keep the research's 40/40/20.
        /// </summary>
        [Fact]
        public void Maria_NeedVolcanismNowOrBefore()
        {
            PlanetState moon = Body("G92678FBC1719A9CB/S-150.541.7/16/1.0");
            Assert.Equal(TectonicRegime.DeadLid, moon.Regime);
            Assert.Equal(TectonicRegime.DeadLid, moon.PastRegime);
            Assert.All(moon.UnitTypes, t => Assert.Equal(ResurfacingType.Impact, t));
            BodyCharacter mc = BodyCharacter.Draw(moon, FeatureStreams.BodyBase(moon.Id));
            Assert.Equal(MareClass.NoMaria, mc.Mare);
            Assert.Equal(0, mc.MareFraction);
            Assert.NotEqual(Theme.Mare, mc.Theme);
            Assert.False(Themes.MareCapable(moon));

            var capable = new int[4];
            int never = 0, capableDl = 0, mareThemeCapable = 0;
            foreach (PlanetState s in FeatureSample.SolidBodies)
            {
                if (s.Regime != TectonicRegime.DeadLid && s.Regime != TectonicRegime.StagnantLid) continue;
                BodyCharacter c = BodyCharacter.Draw(s, FeatureStreams.BodyBase(s.Id));
                bool volcanic = s.UnitTypes.Any(t => t == ResurfacingType.Volcanic || t == ResurfacingType.Molten) || s.Regime == TectonicRegime.StagnantLid ||
                                s.PastRegime == TectonicRegime.StagnantLid;
                Assert.Equal(volcanic, Themes.MareCapable(s));
                if (!volcanic)
                {
                    never++;
                    Assert.Equal(MareClass.NoMaria, c.Mare);
                    Assert.NotEqual(Theme.Mare, c.Theme);
                    Assert.DoesNotContain(Theme.Mare, Themes.Of(s));
                    continue;
                }
                capable[(int)c.Mare]++;
                if (s.Regime != TectonicRegime.DeadLid) continue;
                capableDl++;
                if (c.Theme == Theme.Mare) mareThemeCapable++;
            }
            int n = capable.Sum();
            Assert.True(never > 2500 && n > 2000 && capableDl > 600, never + " never volcanic, " + n + " capable, " + capableDl + " capable dead lids");
            Assert.InRange(capable[(int)MareClass.NoMaria] / (double)n, 0.37, 0.43);
            Assert.InRange(capable[(int)MareClass.Partial] / (double)n, 0.37, 0.43);
            Assert.InRange(capable[(int)MareClass.MareWorld] / (double)n, 0.17, 0.23);
            Assert.True(mareThemeCapable > 100, mareThemeCapable + " capable dead lids lead with maria");
        }

        /// <summary>
        /// The mare split is 40/40/20 for each mare-capable dead lid whatever themes its state allows: the dial's per-body
        /// marginal, from the theme shares and the conditional splits, is exact.
        /// </summary>
        [Fact]
        public void Maria_PerBodyMarginalIsTheResearchSplit()
        {
            int checkedBodies = 0;
            foreach (PlanetState s in FeatureSample.SolidBodies)
            {
                if (s.Regime != TectonicRegime.DeadLid || !Themes.MareCapable(s)) continue;
                var p = new double[4];
                foreach (Theme t in Themes.Of(s))
                {
                    double share = Themes.Share(s, t);
                    for (int k = 0; k < 1000; k++)
                        p[(int)BodyCharacter.MareOf(s, t, (k + 0.5) / 1000)] += share / 1000;
                }
                Assert.Equal(0.4, p[(int)MareClass.NoMaria], 2);
                Assert.Equal(0.4, p[(int)MareClass.Partial], 2);
                Assert.Equal(0.2, p[(int)MareClass.MareWorld], 2);
                if (++checkedBodies >= 300) break;
            }
            Assert.Equal(300, checkedBodies);
        }

        /// <summary>
        /// SF-104, SF-58 and PS-10: grooves and palimpsests need IA-convective or a dead ice shell that convected before; old
        /// relic terrain needs a past regime. F22: no impact or tidal-flexing theme on an IA-convective shell.
        /// </summary>
        [Fact]
        public void IceThemes_FollowPastHeatAndF22()
        {
            int deadNoPast = 0, deadPast = 0, convective = 0;
            var pastThemes = new HashSet<Theme>();
            foreach (PlanetState s in FeatureSample.SolidBodies)
            {
                BodyCharacter c = BodyCharacter.Draw(s, FeatureStreams.BodyBase(s.Id));
                if (s.Regime == TectonicRegime.DeadIce && s.PastRegime == TectonicRegime.DeadIce)
                {
                    deadNoPast++;
                    Assert.True(c.Theme == Theme.Impact || c.Theme == Theme.Ray, c + " on " + s.Id);
                }
                else if (s.Regime == TectonicRegime.DeadIce)
                {
                    deadPast++;
                    pastThemes.Add(c.Theme);
                }
                if (s.Regime == TectonicRegime.IceShellConvective)
                {
                    convective++;
                    Assert.True(c.Theme == Theme.Grooves || c.Theme == Theme.Cryovolcanic || c.Theme == Theme.Palimpsest, c + " on " + s.Id);
                }
            }
            Assert.True(deadNoPast > 2000 && deadPast > 500 && convective > 100, deadNoPast + "/" + deadPast + "/" + convective);
            Assert.Superset(new HashSet<Theme> { Theme.Grooves, Theme.Palimpsest, Theme.OldRelic, Theme.Impact }, pastThemes);
        }

        /// <summary>
        /// SF-115, F20, F7 (the W5 review's sulfur case): the sulfur palette only on HP or a volcanic SL with a sulfur supply,
        /// never with oxygen, in the natural, off-axis, redraw and exhaustive paths and in settled selections.
        /// </summary>
        [Fact]
        public void SulfurPalette_OnlyOnHeatPipeAndVolcanicStagnantLids()
        {
            PlanetState ml = Body("G510E527FADE682D1/S-51.1.31/785/1");
            Assert.Equal(TectonicRegime.MobileLid, ml.Regime);
            Assert.DoesNotContain(PaletteFamily.Sulfurous, Palettes.Allowed(ml));

            bool Ok(PlanetState s) =>
                (s.Regime == TectonicRegime.HeatPipe || s.Regime == TectonicRegime.StagnantLid) && s.SulfurSupply && !s.HasOxygen;
            int sulfurous = 0;
            foreach (PlanetState s in FeatureSample.SolidBodies)
            {
                ulong bodyBase = FeatureStreams.BodyBase(s.Id);
                BodyCharacter c = BodyCharacter.Draw(s, bodyBase);
                var seen = new List<PaletteFamily> { c.Palette, Palettes.OnAxis(s) };
                for (int k = 0; k < 64; k++) seen.Add(Palettes.OffAxis(s, (k + 0.5) / 64));
                for (int attempt = 1; attempt <= FeatureSelection.MaxRedraws; attempt++) seen.Add(BodyCharacter.Redraw(s, c, bodyBase, attempt).Palette);
                seen.AddRange(Palettes.Allowed(s));
                if (!seen.Contains(PaletteFamily.Sulfurous)) continue;
                Assert.True(Ok(s), "sulfur palette possible on " + s.Id + " " + s.Regime + " sulfur " + s.SulfurSupply + " O2 " + s.HasOxygen);
                if (c.Palette == PaletteFamily.Sulfurous) sulfurous++;
            }
            Assert.True(sulfurous > 100, sulfurous + " sulfurous bodies"); // every HP world's palette (SF-115) still shows
            foreach (FeatureRegistry registry in new[] { FeatureRegistry.Default, FeatureStubs.Registry })
                foreach (SystemSelection sel in FeatureSample.Selections(registry))
                    foreach (BodySelection b in sel.Bodies)
                        if (b.Features.Any && b.Features.Character.Palette == PaletteFamily.Sulfurous) Assert.True(Ok(b.State), b.ToString());
        }

        /// <summary>F18 and the §5.2 volatile-stability table: clean water ice only where water ice is stable (not on a 110-160 K lag).</summary>
        [Fact]
        public void CleanIce_OnlyWhereWaterIceIsStable()
        {
            int lag = 0;
            foreach (PlanetState s in FeatureSample.SolidBodies)
            {
                if (s.PhaseOf(Volatile.H2O) != Phase.Lag) continue;
                lag++;
                Assert.DoesNotContain(PaletteFamily.CleanIce, Palettes.Allowed(s));
                Assert.NotEqual(PaletteFamily.CleanIce, Palettes.OnAxis(s));
            }
            Assert.True(lag > 100, lag + " lag bodies");
        }

        /// <summary>
        /// The stubs keep the rules of the families they imitate (the census and the preview sheets show them), restated from
        /// the research through <see cref="FeatureRules"/>'s state predicates.
        /// </summary>
        [Fact]
        public void Stubs_KeepTheirFamiliesRules()
        {
            bool Icy(PlanetState s) => s.Kind == BodyKind.Ice || s.Kind == BodyKind.IcyMoon;
            var rules = new Dictionary<int, (string Rule, Func<PlanetState, bool> Holds)>
            {
                [901] = ("F22", FeatureRules.CratersCanLead),
                [926] = ("F22, F29", s => FeatureRules.CratersCanLead(s) && (!s.HasAir || s.PressureKPa <= 10)),
                [934] = ("F22, F29", s => FeatureRules.CratersCanLead(s) && (!s.HasAir || s.PressureKPa <= 10)),
                [902] = ("SF-56", FeatureRules.ThinEnoughForRays),
                [903] = ("SF-44", FeatureRules.VolcanismNowOrBefore),
                [906] = ("SF-20", FeatureRules.VolcanismNowOrBefore),
                [904] = ("SF-21", s => !Icy(s) && s.ResurfacingAgeGyr > FeatureRules.OldSurfaceGyr),
                [909] = ("SF-35", s => s.Regime != TectonicRegime.MagmaSurface && FeatureRules.ActiveRock(s.Regime)),
                [913] = ("F22", s => s.Regime == TectonicRegime.IceShellTidal),
                [914] = ("F22", s => s.Regime == TectonicRegime.IceShellTidal),
                [915] = ("SF-104", s => s.Regime == TectonicRegime.IceShellConvective || FeatureRules.PastIceHeat(s)),
                [916] = ("SF-58", s => s.Regime == TectonicRegime.IceShellConvective || FeatureRules.PastIceHeat(s)),
                [917] = ("SF-10", s => (s.Regime == TectonicRegime.MobileLid && FeatureRules.WaterAtWork(s)) || s.Regime == TectonicRegime.Sluggish),
                [918] = ("F23", s => s.Regime == TectonicRegime.MobileLid && FeatureRules.WaterAtWork(s)),
                [919] = ("SF-12", s => s.Regime == TectonicRegime.MobileLid && FeatureRules.WaterAtWork(s)),
                [920] = ("SF-22", s => s.Regime == TectonicRegime.Episodic || s.Regime == TectonicRegime.Squishy ||
                                       s.PastRegime == TectonicRegime.Episodic || s.PastRegime == TectonicRegime.Squishy),
                [921] = ("SF-45", s => s.Regime == TectonicRegime.Episodic || s.Regime == TectonicRegime.Squishy),
                [922] = ("F4, F9", s => s.HasAir && s.Kind != BodyKind.Ocean && s.Water != WaterInventory.Wet && s.Liquid == LiquidKind.None),
                [924] = ("SF-29", s => !Icy(s) && (s.Regime == TectonicRegime.StagnantLid || s.PastRegime == TectonicRegime.StagnantLid)),
                [911] = ("F20", s => s.Regime == TectonicRegime.HeatPipe && FeatureRules.MoonVolcanismHeated(s)),
                [928] = ("F20", s => s.Regime == TectonicRegime.MagmaSurface || (s.Regime == TectonicRegime.HeatPipe && FeatureRules.MoonVolcanismHeated(s))),
                [929] = ("F18", s => s.PhaseOf(Volatile.H2O) == Phase.Ice),
            };
            var held = new Dictionary<int, int>();
            foreach (SystemSelection sel in FeatureSample.Selections(FeatureStubs.Registry))
                foreach (BodySelection b in sel.Bodies)
                    foreach (FeatureRecord r in b.Features.Records)
                    {
                        if (!rules.TryGetValue(r.Number, out var rule)) continue;
                        held[r.Number] = held.TryGetValue(r.Number, out int h) ? h + 1 : 1;
                        Assert.True(rule.Holds(b.State), "SF-" + r.Number + " breaks " + rule.Rule + " on " + b.Id + " " + b.State);
                    }
            foreach (int number in rules.Keys) Assert.True(held.ContainsKey(number), "SF-" + number + " is held on no sampled body");
        }
    }
}
