using System;
using System.Collections.Generic;
using System.Linq;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Surface.Features;
using ProceduralGalaxies.Core.Surface.State;
using ProceduralGalaxies.Core.Surface.Variety;
using ProceduralGalaxies.Core.Systems;
using ProceduralGalaxies.Core.Tests.Surface.State;
using ProceduralGalaxies.Core.Tests.Surface.Variety;
using ProceduralGalaxies.GoldenCheck.Stubs;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Surface.Features
{
    /// <summary>
    /// The W5 sweep: every rule of <see cref="FeatureRules"/> (the F rules, Table A rows, §5.2 rules, research "Needs" lines and
    /// the cells of the §6.1 rows a character dial can express) holds on every path a character can take (the natural draw,
    /// every theme the state allows, the off-axis palette draw, the redraws, every allowed palette of the exhaustive step, and
    /// the settled selections with the Core registry and the stubs), on the feature sample (about 10,600 solid bodies) and in
    /// the census on the reduced sample; the stubs keep their families' rules (<see cref="FeatureStubs.Rules"/>) wherever they
    /// are eligible. The reviews' failing bodies are pinned.
    /// </summary>
    public class FeatureRulesTests
    {
        private static PlanetState Body(string id) =>
            FeatureSample.SolidBodies.FirstOrDefault(s => s.Id.ToString() == id) ?? throw new InvalidOperationException("no body " + id + " in the sample");

        /// <summary>A body of one of the variety sample's galaxies, by id, whether or not the feature sample drew its system.</summary>
        private static PlanetState AnyBody(string id)
        {
            PlanetState? found = FeatureSample.SolidBodies.FirstOrDefault(s => s.Id.ToString() == id);
            if (found != null) return found;
            Assert.True(Vbid.TryParse(id, out Vbid? body) && body != null, id);
            int k = VarietySampler.Seeds.ToList().IndexOf(body!.Seed);
            Assert.True(k >= 0, id);
            VarietySampler sampler = VarietyRegressionTests.Sampler;
            var star = new Vbid(body.Seed, body.Sector, body.StarIndex);
            Assert.True(GalaxyObjects.TrySystem(sampler.Sectors(k), new SystemGenerator(sampler.Parameters), new RegionMap(body.Seed, sampler.Parameters), star,
                out StarSystemData? sys) && sys != null, id);
            return SystemState.Compute(sys!, FeatureSample.Version).Bodies.First(s => s.Id.ToString() == id);
        }

        /// <summary>
        /// §6.1 "Liq" spelled out from Table A's liquid column (research 30 §5.1): a sea or lake of water, hydrocarbons, CO2 or
        /// N2, but not the "dark brine seeps" of A3 (Mars), which leave the body dry for SF-29 and the Liq cells.
        /// </summary>
        private static bool SeaOrLake(PlanetState s) =>
            (s.Liquid == LiquidKind.Water || s.Liquid == LiquidKind.Hydrocarbon || s.Liquid == LiquidKind.CO2 || s.Liquid == LiquidKind.N2) &&
            !(s.AirRow == AirRow.A3 && s.Liquid == LiquidKind.Water && s.Kind != BodyKind.Ocean);

        private static bool RawBreaksATheme(PlanetState s, Theme t)
        {
            var c = new BodyCharacter(Busyness.Quiet, t, Contrast.Normal, ReliefCharacter.Rounded, PaletteFamily.Basaltic, MareClass.None, 0);
            return FeatureRules.All.Any(r => r.Dial == FeatureRules.Dial.Theme && r.RawBreaks(s, c));
        }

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
                IReadOnlyList<FeatureRules.RecordRule>? recordRules = registry == FeatureStubs.Registry ? FeatureStubs.Rules : null;
                FeatureCensus c = FeatureCensus.Run(VarietyRegressionTests.Sampler, VarietySampler.ReducedSystemsPerSeed, FeatureSample.Version, registry,
                    Environment.ProcessorCount, null, recordRules);
                Assert.Equal(0, c.RuleBreaks);
                foreach (string check in new[] { "check.ruleBreaks", "check.alternativeBreaks", "check.recordRuleBreaks", "check.fallbackMismatch",
                             "check.mareWithoutVolcanism", "check.groovesWithoutPastHeat", "check.icyThemeOnYoungGround", "check.sulfurPaletteRegime",
                             "check.paletteNotAllowed", "check.carbonSystemPalette", "check.gateStricter", "check.liqNotTableA", "check.waterAtWorkNotTableA" })
                    Assert.Equal(0, c[check]);
                // Table A's liquid classes are in the report, the A3 brine seeps among them (not a sea or lake).
                Assert.True(c["liq.A3.Water.notSea"] > 0 && c["liq.A7.Water.sea"] > 0 && c["liq.A4.N2.sea"] > 0, "liquid classes");
                Assert.Equal(c["liq.A3.Water.notSea"], c["seeps.SL"] + c["seeps.DL"] + c["seeps.HP"] + c["seeps.ML"] + c["seeps.EP"] + c["seeps.SQ"] + c["seeps.SG"] +
                                                       c["seeps.MO"] + c["seeps.IAt"] + c["seeps.IAc"] + c["seeps.ID"]);
                foreach (FeatureRules.Rule r in FeatureRules.All)
                {
                    Assert.Equal(0, c.RuleCount(r.Id, 1));
                    Assert.Equal(0, c.RuleCount(r.Id, 2));
                    if (!r.Waivable) Assert.Equal(0, c.RuleCount(r.Id, 3));
                }
                for (int k = 0; k < (recordRules?.Count ?? 0); k++)
                {
                    Assert.True(c.RecordRuleCount(k, 0) > 0, "SF-" + recordRules![k].Number + " is eligible on no sampled body");
                    Assert.Equal(0, c.RecordRuleCount(k, 1));
                }
                List<string> lines = c.Lines(registry);
                Assert.Contains(lines, l => l.StartsWith("rule.SF-44.maria dial Mare applies ", StringComparison.Ordinal) && l.EndsWith(" breaks 0 alternativeBreaks 0 waived 0"));
                Assert.Contains(lines, l => l.StartsWith("rule.SF-58 dial Theme applies ", StringComparison.Ordinal) && l.EndsWith(" breaks 0 alternativeBreaks 0 waived 0"));
                Assert.Contains("check.mareWithoutVolcanism.total 0", lines);
                Assert.Contains("check.sulfurPaletteRegime.total 0", lines);
                Assert.Contains("check.icyThemeOnYoungGround.total 0", lines);
                // The owner's lines are measured: every waiver is a documented fallback, and the fallbacks are counted.
                Assert.True(c["owner.reading.erodedTheme"] > 0 && c["owner.reading.meltNotLiq"] > 0);
                Assert.True(c["owner.reading.erodedFrost"] >= c["owner.reading.erodedFrostThin"] && c["owner.reading.erodedFrostThin"] >= c["owner.reading.erodedFrostThinOnly"] &&
                            c["owner.reading.erodedFrostThin"] > 0, "frost-only erosion counted");
                Assert.True(c["owner.reading.sulfurSL"] >= c["owner.reading.sulfurSLPlanet"]);
                long waivedBodies = 0;
                foreach (var (id, _) in FeatureRules.NotEnforced)
                    if (id.StartsWith("fallback.", StringComparison.Ordinal)) waivedBodies += c["owner." + id];
                Assert.True(waivedBodies > 0);
                Assert.Equal(c["fallback.DL.Impact"] + c["fallback.ID.Impact"] + c["fallback.HP.Blocks"] + c["fallback.ML.Hotspots"], waivedBodies);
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
        /// marginal, from the theme shares and the conditional splits, is exact wherever the theme correlation allows it (the
        /// mare theme under 0.6 of the body's theme weight), including the bodies whose state removes impact and other themes;
        /// above that the body keeps the 0.2 mare world and no theme other than maria is left to go without them.
        /// </summary>
        [Fact]
        public void Maria_PerBodyMarginalIsTheResearchSplit()
        {
            int checkedBodies = 0, mareHeavy = 0, mareOnly = 0;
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
                double wm = Themes.Share(s, Theme.Mare);
                Assert.Equal(0.2, p[(int)MareClass.MareWorld], 2);
                if (wm > 0.6)
                {
                    mareOnly++;
                    Assert.Equal(1 - wm, p[(int)MareClass.NoMaria], 2);
                    continue;
                }
                Assert.Equal(0.4, p[(int)MareClass.NoMaria], 2);
                Assert.Equal(0.4, p[(int)MareClass.Partial], 2);
                if (wm > 0.4) mareHeavy++;
                checkedBodies++;
            }
            Assert.True(checkedBodies > 600 && mareHeavy >= 1, checkedBodies + " checked, " + mareHeavy + " with the mare theme over 0.4, " + mareOnly + " over 0.6");
        }

        /// <summary>
        /// SF-104, SF-58 and PS-10: grooves and palimpsests need IA-convective or a dead ice shell that convected before; old
        /// relic terrain needs a past regime. F22: no impact or tidal-flexing theme on an IA-convective shell. Dead ice that
        /// never convected leads with craters, rays or (under thick or wet air, §5.3) erosion.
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
                    Assert.True(c.Theme == Theme.Impact || c.Theme == Theme.Ray || c.Theme == Theme.Eroded, c + " on " + s.Id);
                }
                else if (s.Regime == TectonicRegime.DeadIce)
                {
                    deadPast++;
                    pastThemes.Add(c.Theme);
                }
                if (s.Regime == TectonicRegime.IceShellConvective)
                {
                    convective++;
                    Assert.True(c.Theme == Theme.Grooves || c.Theme == Theme.Cryovolcanic || c.Theme == Theme.Palimpsest || c.Theme == Theme.Eroded,
                        c + " on " + s.Id);
                }
            }
            Assert.True(deadNoPast > 2000 && deadPast > 500 && convective > 100, deadNoPast + "/" + deadPast + "/" + convective);
            Assert.Superset(new HashSet<Theme> { Theme.Grooves, Theme.Palimpsest, Theme.OldRelic, Theme.Impact }, pastThemes);
        }

        /// <summary>
        /// SF-58 and SF-104 with their §6.1 row (the W5 review's palimpsest case): palimpsests need an old surface (a unit over
        /// 3 Gyr), grooved terrain a unit of 1 Gyr or more, and neither leads under thick air or with a sea. The review's bodies:
        /// an IA-convective moon of a 0.28 Gyr system that took a palimpsest, and one of a 1.0 Gyr system under 1.2 MPa that took
        /// grooves.
        /// </summary>
        [Fact]
        public void IcyRelicThemes_NeedOldGroundAndNoThickAirOrSea()
        {
            PlanetState young = AnyBody("G510E527FADE682D1/S-133.-329.16/713/4");
            Assert.Equal(TectonicRegime.IceShellConvective, young.Regime);
            Assert.True(FeatureRules.OldestUnitGyr(young) < 1, young.Describe());
            Assert.DoesNotContain(Theme.Palimpsest, Themes.Of(young));
            Assert.DoesNotContain(Theme.Grooves, Themes.Of(young));
            Assert.NotEqual(Theme.Palimpsest, BodyCharacter.Draw(young, FeatureStreams.BodyBase(young.Id)).Theme);

            PlanetState thick = AnyBody("G92678FBC1719A9CB/S-29.382.7/1022/2");
            Assert.Equal(TectonicRegime.IceShellConvective, thick.Regime);
            Assert.DoesNotContain(Theme.Grooves, Themes.Of(thick));
            Assert.DoesNotContain(Theme.Palimpsest, Themes.Of(thick));
            Assert.NotEqual(Theme.Grooves, BodyCharacter.Draw(thick, FeatureStreams.BodyBase(thick.Id)).Theme);

            int palimpsest = 0, grooves = 0;
            foreach (PlanetState s in FeatureSample.SolidBodies)
            {
                Theme t = BodyCharacter.Draw(s, FeatureStreams.BodyBase(s.Id)).Theme;
                bool thickOrSea = s.HasAir && s.PressureKPa >= 1000 || SeaOrLake(s);
                double oldest = s.UnitAgesGyr.Count == 0 ? s.ResurfacingAgeGyr : s.UnitAgesGyr.Max();
                if (Themes.Of(s).Contains(Theme.Palimpsest))
                {
                    Assert.True(oldest > 3 && !thickOrSea, s.Describe());
                    if (t == Theme.Palimpsest) palimpsest++;
                }
                if (Themes.Of(s).Contains(Theme.Grooves))
                {
                    Assert.True(oldest >= 1 && !thickOrSea && s.RadiusKm >= 600, s.Describe());
                    if (t == Theme.Grooves) grooves++;
                }
            }
            Assert.True(palimpsest > 20 && grooves > 50, palimpsest + " palimpsest, " + grooves + " grooves");
        }

        /// <summary>
        /// The theme gates are the rules: on every sampled body a theme of its regime is allowed exactly when no theme rule
        /// forbids it, so no gate lets a forbidden theme through and none gives up a theme the research allows; a body whose
        /// state excludes every theme takes its regime's documented fallback, and only then are the fallback's §6.1 cells waived.
        /// </summary>
        [Fact]
        public void ThemeGates_AreTheRules()
        {
            int fallbacks = 0, gated = 0;
            foreach (PlanetState s in FeatureSample.SolidBodies)
            {
                foreach (Theme t in Themes.Of(s.Regime))
                {
                    bool allowed = Themes.Allows(s, t);
                    Assert.True(allowed != RawBreaksATheme(s, t), t + " allowed " + allowed + " on " + s.Describe());
                    if (!allowed) gated++;
                }
                Assert.Equal(Themes.UsesFallback(s), FeatureRules.FallbackNeeded(s));
                Assert.Equal(FeatureRules.FallbackOf(s.Regime), Themes.Fallback(s.Regime));
                if (!Themes.UsesFallback(s)) continue;
                fallbacks++;
                Theme f = Themes.Fallback(s.Regime);
                Assert.Equal(new[] { f }, Themes.Of(s));
                var c = new BodyCharacter(Busyness.Quiet, f, Contrast.Normal, ReliefCharacter.Rounded, PaletteFamily.Basaltic, MareClass.None, 0);
                Assert.True(FeatureRules.Waived(s, c));
                foreach (FeatureRules.Rule r in FeatureRules.All)
                    if (r.Dial == FeatureRules.Dial.Theme && r.RawBreaks(s, c)) Assert.True(r.Waivable, r.Id + " broken by the fallback on " + s.Describe());
            }
            Assert.True(gated > 5000 && fallbacks > 20, gated + " gated, " + fallbacks + " fallbacks");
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
                (s.Regime == TectonicRegime.HeatPipe || s.Regime == TectonicRegime.StagnantLid) && s.SulfurSupply && !s.HasOxygen &&
                (s.PhaseOf(Volatile.S) == Phase.Ice || s.PhaseOf(Volatile.S) == Phase.Liquid || s.Liquid == LiquidKind.Sulfur) && s.SurfaceTemperatureK <= 700 &&
                !(s.HasAir && s.PressureKPa >= 1000) && !SeaOrLake(s) &&
                (s.UnitAgesGyr.Count == 0 ? s.ResurfacingAgeGyr : s.UnitAgesGyr.Min()) < 1;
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
            Assert.True(sulfurous > 50, sulfurous + " sulfurous bodies"); // the HP worlds where sulfur lies (SF-115) still show it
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
        /// The stubs keep the rules of the families they imitate (<see cref="FeatureStubs.Rules"/>: the entry's "Needs" line, the
        /// F rules and the cells of its §6.1 row) on every body where they are eligible and on every held record.
        /// </summary>
        [Fact]
        public void Stubs_KeepTheirFamiliesRules()
        {
            var held = new Dictionary<int, int>();
            var eligible = new Dictionary<int, int>();
            foreach (SystemSelection sel in FeatureSample.Selections(FeatureStubs.Registry))
                foreach (BodySelection b in sel.Bodies)
                {
                    if (!b.State.HasSolidSurface) continue;
                    foreach (FeatureRules.RecordRule rule in FeatureStubs.Rules)
                    {
                        FeatureDef d = FeatureStubs.Registry.Features.First(f => f.Number == rule.Number);
                        if (d.Needs(b.State) == Eligibility.No) continue;
                        eligible[rule.Number] = eligible.TryGetValue(rule.Number, out int e) ? e + 1 : 1;
                        Assert.True(rule.Holds(b.State), "SF-" + rule.Number + " eligible against " + rule.Id + " (" + rule.Text + ") on " + b.State.Describe());
                    }
                    foreach (FeatureRecord r in b.Features.Records)
                        foreach (FeatureRules.RecordRule rule in FeatureStubs.Rules)
                        {
                            if (rule.Number != r.Number) continue;
                            held[r.Number] = held.TryGetValue(r.Number, out int h) ? h + 1 : 1;
                            Assert.True(rule.Holds(b.State), "SF-" + r.Number + " breaks " + rule.Id + " on " + b.Id + " " + b.State);
                        }
                }
            foreach (FeatureRules.RecordRule rule in FeatureStubs.Rules)
            {
                Assert.True(eligible.ContainsKey(rule.Number), "SF-" + rule.Number + " is eligible on no sampled body");
                Assert.True(held.ContainsKey(rule.Number), "SF-" + rule.Number + " is held on no sampled body");
            }
        }

        private static string Themed(PlanetState s) => string.Join(",", Themes.Of(s)) + " on " + s.Describe();

        private static PlanetState SolWith(Vbid id, StateRolls r) =>
            SystemState.Compute(SolarProbe.System, FeatureSet.FirstVersion, b => b.Id.Equals(id) ? r : SolarProbe.RollsFor(b), SystemRolls.Median()).For(id) ??
            throw new InvalidOperationException("no state for " + id);

        /// <summary>
        /// SF-29 "dry or once wet" and the §6.1 Liq cells (the W5 review's Mars case): Mars's thin air is Table A's A3, whose
        /// liquid is "dark brine seeps at 200-273 K", not a sea or lake. Below a Wet roll of 0.5 Mars holds those seeps
        /// (PS-12 Wet, brine, about 6 % cover) and must still lead with its dichotomy and its old craters, as it does at every
        /// other Wet roll: the four stagnant-lid themes at every roll, never a sea, never water at work. Over many roll vectors
        /// every Mars that keeps its A3 air keeps the dry themes its regime and ages allow: the dichotomy on a stagnant lid,
        /// impact and scarps on an old surface, rays under its 0.6 kPa.
        /// </summary>
        [Fact]
        public void Mars_KeepsDichotomyAndImpact_AtEveryWetRoll()
        {
            int seeps = 0;
            foreach (double w in new[] { 0, 0.2, 0.35, 0.49, 0.4999, 0.5, 0.8, 0.99 })
            {
                StateRolls r = StateRolls.Median();
                r.Wet = w;
                PlanetState m = SolWith(SolarProbe.MarsId, r);
                Assert.Equal(TectonicRegime.StagnantLid, m.Regime);
                Assert.Equal(AirRow.A3, m.AirRow);
                if (w < 0.5)
                {
                    Assert.True(m.Liquid == LiquidKind.Water && m.LiquidIsBrine, m.Describe());
                    Assert.True(FeatureRules.BrineSeeps(m) && Themes.BrineSeeps(m), m.Describe());
                    seeps++;
                }
                Assert.False(FeatureRules.Sea(m) || Themes.Sea(m), m.Describe());
                Assert.False(FeatureRules.WaterAtWork(m) || Themes.WaterAtWork(m), m.Describe());
                Assert.Equal(new[] { Theme.Volcanic, Theme.Rift, Theme.Dichotomy, Theme.Impact }, Themes.Of(m));
            }
            Assert.Equal(5, seeps);

            int withSeeps = 0, stagnant = 0, dead = 0;
            for (int k = 0; k < 600; k++)
            {
                StateRolls r = StateRolls.Draw(SystemGenerator.BodyHash(new Vbid(7, new SectorCoord(k, 3, -5), k)));
                PlanetState m = SolWith(SolarProbe.MarsId, r);
                Assert.Equal(AirRow.A3, m.AirRow);
                Assert.False(FeatureRules.Sea(m) || Themes.Sea(m), m.Describe());
                if (m.Liquid == LiquidKind.Water) withSeeps++;
                Theme[] themes = Themes.Of(m);
                bool old = FeatureRules.OldSurface(m);
                if (m.Regime == TectonicRegime.StagnantLid)
                {
                    stagnant++;
                    Assert.Contains(Theme.Dichotomy, themes);
                    Assert.Equal(old, themes.Contains(Theme.Impact));
                }
                else if (m.Regime == TectonicRegime.DeadLid)
                {
                    dead++;
                    Assert.Contains(Theme.Ray, themes);
                    Assert.Equal(old, themes.Contains(Theme.Impact));
                    Assert.Equal(old, themes.Contains(Theme.Scarp));
                }
            }
            Assert.True(withSeeps > 100 && stagnant > 100 && dead > 100, withSeeps + " with seeps, " + stagnant + " SL, " + dead + " DL");
        }

        /// <summary>
        /// The Mars case's class (research 30 §5.1 Table A A3, §6.1 Liq): on every sampled body whose water is A3's brine seeps,
        /// no Liq cell and no "sea or lake" clause applies (SF-29.dry, the 6.1.*.liq cells, the hpSet waiver, §5.3's sea), and
        /// the seeps are not water at work for the plates row. The census checks the Liq column and water at work against
        /// Table A on every body (<c>check.liqNotTableA</c>, <c>check.waterAtWorkNotTableA</c>).
        /// </summary>
        [Fact]
        public void BrineSeeps_AreNotASeaOrLake()
        {
            int seeps = 0, a7 = 0;
            foreach (PlanetState s in FeatureSample.SolidBodies)
            {
                Assert.Equal(SeaOrLake(s), FeatureRules.Sea(s));
                Assert.Equal(SeaOrLake(s), Themes.Sea(s));
                if (s.AirRow == AirRow.A7 && s.Liquid == LiquidKind.Water)
                {
                    a7++;
                    Assert.True(FeatureRules.Sea(s) && Themes.Sea(s), s.Describe()); // A7 brines and ice-lidded seas stay seas
                }
                if (!(s.AirRow == AirRow.A3 && s.Liquid == LiquidKind.Water)) continue;
                seeps++;
                Assert.True(s.LiquidIsBrine && s.PressureKPa < 3, s.Describe());
                Assert.Equal(s.PlateWater, FeatureRules.WaterAtWork(s));
                Assert.Equal(s.PlateWater, Themes.WaterAtWork(s));
                foreach (Theme t in Themes.Of(s.Regime))
                {
                    var c = new BodyCharacter(Busyness.Quiet, t, Contrast.Normal, ReliefCharacter.Rounded, PaletteFamily.Basaltic, MareClass.None, 0);
                    foreach (FeatureRules.Rule r in FeatureRules.All)
                        if (r.Id.EndsWith(".liq", StringComparison.Ordinal) || r.Id == "SF-29.dry")
                            Assert.False(r.RawBreaks(s, c), r.Id + " reads A3's seeps as a sea for " + t + " on " + s.Describe());
                }
            }
            Assert.True(seeps >= 3 && a7 > 100, seeps + " bodies with A3 seeps, " + a7 + " A7 waters");
        }

        /// <summary>
        /// The named probe bodies (the Solar System as the generator stores it, at median rolls; research 30 §3.3 and §8.2):
        /// each leads with the themes its regime, ages, air and liquids allow, and the palettes follow its ices and vents.
        /// </summary>
        [Fact]
        public void SolarProbes_TakeTheirThemesAndPalettes()
        {
            SystemState sol = SystemState.Compute(SolarProbe.System, FeatureSet.FirstVersion, SolarProbe.RollsFor, SystemRolls.Median());
            PlanetState Of(Vbid id) => sol.For(id) ?? throw new InvalidOperationException("no state for " + id);
            void Expect(Vbid id, params Theme[] expected)
            {
                PlanetState s = Of(id);
                if (!expected.SequenceEqual(Themes.Of(s))) Assert.Fail("expected " + string.Join(",", expected) + ", got " + Themed(s));
            }
            Expect(SolarProbe.MercuryId, Theme.Impact, Theme.Mare, Theme.Scarp, Theme.Ray, Theme.OldRelic);
            Expect(SolarProbe.MoonId, Theme.Impact, Theme.Mare, Theme.Scarp, Theme.Ray, Theme.OldRelic);
            Expect(SolarProbe.VenusId, Theme.Tessera, Theme.Corona, Theme.Plains, Theme.Rift);
            Expect(SolarProbe.EarthId, Theme.Belts, Theme.Continents, Theme.Arcs, Theme.Hotspots);
            Expect(SolarProbe.MarsId, Theme.Volcanic, Theme.Rift, Theme.Dichotomy, Theme.Impact);
            Expect(SolarProbe.IoId, Theme.Paterae, Theme.Plumes, Theme.Blocks);
            Expect(SolarProbe.EuropaId, Theme.Lineae, Theme.Chaos, Theme.Ridges, Theme.Plumes);
            Expect(SolarProbe.EnceladusId, Theme.Lineae, Theme.Chaos, Theme.Ridges, Theme.Plumes);
            Expect(SolarProbe.GanymedeId, Theme.Impact, Theme.Grooves, Theme.Palimpsest, Theme.OldRelic, Theme.Ray);
            Expect(SolarProbe.CallistoId, Theme.Impact, Theme.Ray);
            Expect(SolarProbe.TitanId, Theme.Eroded); // hydrocarbon lakes under 147 kPa of N2: erosion leads, no dense craters
            Expect(SolarProbe.TritonId, Theme.Impact, Theme.Ray);
            Expect(SolarProbe.PlutoId, Theme.Impact, Theme.Ray);
            Assert.Equal(PaletteFamily.Sulfurous, Palettes.OnAxis(Of(SolarProbe.IoId)));
            Assert.Equal(PaletteFamily.Tholin, Palettes.OnAxis(Of(SolarProbe.TitanId)));
            Assert.Equal(PaletteFamily.VolatileIce, Palettes.OnAxis(Of(SolarProbe.PlutoId)));
            Assert.Equal(PaletteFamily.VolatileIce, Palettes.OnAxis(Of(SolarProbe.TritonId)));
            Assert.Equal(PaletteFamily.CleanIce, Palettes.OnAxis(Of(SolarProbe.EuropaId)));
            Assert.Equal(PaletteFamily.Oxidised, Palettes.OnAxis(Of(SolarProbe.EarthId)));
            Assert.DoesNotContain(PaletteFamily.Sulfurous, Palettes.Allowed(Of(SolarProbe.MarsId)));
            Assert.DoesNotContain(PaletteFamily.Sulfurous, Palettes.Allowed(Of(SolarProbe.EarthId)));
        }
    }
}
