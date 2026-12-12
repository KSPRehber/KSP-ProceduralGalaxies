using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Surface.Features;
using ProceduralGalaxies.Core.Surface.State;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.GoldenCheck.Stubs
{
    /// <summary>
    /// Stub features (surface features W5): SF 901-935, reserved for tests and tools and refused by the Core registry. They
    /// stand in for the real features of waves 1-7 so selection, the system pass, the codec and the preview can be tested
    /// before any real feature exists: every regime has signatures of its themes, and the set holds defaults, exclusions,
    /// requirements (one on a signature), favoured features, an anomaly, every stage and every parameter kind. They draw
    /// parameters only; they change no terrain. Kept in one file because they are scaffolding, not features (the
    /// one-file-per-feature rule, SFD3, is for real features).
    /// <para>Their declarations are consistent like a real feature's must be: every signature stub's share of its eligible
    /// bodies lies in its tier's band (<see cref="FeatureSelection.TierBand"/>; the contract and the census check it), so a
    /// stub whose favours and theme multiply its chance sets a lower one. The one deliberate exception is SF-925, a
    /// non-signature anomaly far above its band so the out-of-budget path is met on the sample; the census lists it outside
    /// its band.</para>
    /// <para>They also keep the research's rules for the family each one imitates (<see cref="FeatureStubs.Rules"/>: the
    /// entry's "Needs" line, the F rules and the cells of its §6.1 row), so previews and the census never show a stub where
    /// its real feature could not be; the census and the Core tests check each rule on every body where its stub is
    /// eligible. Among them: crater stubs never on heat-pipe, magma or active-ice units (F22) and small craters only under
    /// thin air (F29); basins only on old (over 3 Gyr), dry ground without thick air (SF-55 and the dense-crater row);
    /// tidal-flexing stubs only on IA-tidal shells with young units, no thick air or sea (F22, the ice-shell row); plates,
    /// arcs, continents and hotspot shields only with water at work and air (F23, the plates row); maria and wrinkle ridges
    /// only after volcanism (SF-44, SF-20); grooves only on large, not-all-young icy bodies and palimpsests only on old ones,
    /// both without thick air or seas (SF-104, SF-58); heat-pipe vents, paterae and plume rings with tidal heat on a moon,
    /// young units, no thick air or sea (F20, the heat-pipe set row); dunes never on wet, HP or IA ground (F9, the dunes row);
    /// scarps on old surfaces without seas (SF-21); tesserae and coronae on EP and SQ without seas, the dichotomy on SL or a
    /// DL that was SL, dry (SF-22, SF-45, SF-29); shields never on magma or heat-pipe bodies (SF-35); water-ice crusts and
    /// frost only where water ice is stable and never in a carbon-rich system (F18, F26); polar layered deposits under air
    /// over a cap-forming ice (SF-87).</para>
    /// </summary>
    public static class FeatureStubs
    {
        private static readonly Lazy<FeatureRegistry> Lazy = new Lazy<FeatureRegistry>(() => FeatureRegistry.Build(Types(), allowStubs: true));

        /// <summary>The stubs' registry (built once; instances are stateless).</summary>
        public static FeatureRegistry Registry => Lazy.Value;

        private static bool Icy(PlanetState s) => s.Kind == BodyKind.Ice || s.Kind == BodyKind.IcyMoon;

        private static bool Is(PlanetState s, params TectonicRegime[] regimes) => Array.IndexOf(regimes, s.Regime) >= 0;

        private static bool Carbon(PlanetState s) => (s.Theme & SystemTheme.CarbonRich) != 0;

        private static readonly TectonicRegime[] ActiveIce = { TectonicRegime.IceShellTidal, TectonicRegime.IceShellConvective };

        /// <summary>
        /// The rules of the family each stub imitates (research 30: the entry's "Needs" line, the F rules and the cells of its
        /// §6.1 row), restated from the research through <see cref="FeatureRules"/>'s state predicates. The census
        /// (<c>GoldenCheck --feature-census -stubs</c>, the Core tests) checks each on every body where its stub is eligible,
        /// so no selection path can place a stub where its real feature could not be.
        /// </summary>
        public static readonly IReadOnlyList<FeatureRules.RecordRule> Rules = Array.AsReadOnly(new[]
        {
            new FeatureRules.RecordRule(901, "SF-55.6.1", "multi-ring basins: an old surface; SL or DL/ID (ML, HP, EP/SQ, IA X; F22), no thick air or sea",
                s => Is(s, TectonicRegime.StagnantLid, TectonicRegime.DeadLid, TectonicRegime.DeadIce) && FeatureRules.OldSurface(s) && !FeatureRules.ThickAir(s) &&
                     !FeatureRules.Sea(s)),
            new FeatureRules.RecordRule(902, "SF-56.6.1", "rays: under about 1 kPa (Air0 r, Thin r), no sea, not HP or IA, craters allowed (F22)",
                s => FeatureRules.ThinEnoughForRays(s) && !FeatureRules.Sea(s) && FeatureRules.CratersCanLead(s)),
            new FeatureRules.RecordRule(903, "SF-44.6.1", "maria: rock, SL or DL, volcanism now or before",
                s => !Icy(s) && Is(s, TectonicRegime.StagnantLid, TectonicRegime.DeadLid) && FeatureRules.VolcanismNowOrBefore(s)),
            new FeatureRules.RecordRule(904, "SF-21.6.1", "lobate scarps: rock, SL or DL, an old surface, no sea",
                s => !Icy(s) && Is(s, TectonicRegime.StagnantLid, TectonicRegime.DeadLid) && FeatureRules.OldSurface(s) && !FeatureRules.Sea(s)),
            new FeatureRules.RecordRule(905, "SF-16.18", "rifts and graben: ML, SL, DL, ID (SF-16), rises and coronae (SF-18: SL, EP, SQ), SG; never MO, HP or IA",
                s => Is(s, TectonicRegime.MobileLid, TectonicRegime.StagnantLid, TectonicRegime.Sluggish, TectonicRegime.Episodic, TectonicRegime.Squishy,
                    TectonicRegime.DeadLid, TectonicRegime.DeadIce)),
            new FeatureRules.RecordRule(906, "SF-20.6.1", "wrinkle ridges need flood plains: rock, SL or DL, volcanism now or before",
                s => !Icy(s) && Is(s, TectonicRegime.StagnantLid, TectonicRegime.DeadLid) && FeatureRules.VolcanismNowOrBefore(s)),
            new FeatureRules.RecordRule(907, "SF-139.F22", "regolith needs crater degradation (SF-61): rock, never MO or HP",
                s => !Icy(s) && !Is(s, TectonicRegime.MagmaSurface, TectonicRegime.HeatPipe)),
            new FeatureRules.RecordRule(908, "F18.F26", "a water-ice crust where water ice or its lag lies, never in a carbon-rich system",
                s => Icy(s) && !Carbon(s) && (s.PhaseOf(Volatile.H2O) == Phase.Ice || s.PhaseOf(Volatile.H2O) == Phase.Lag)),
            new FeatureRules.RecordRule(909, "SF-35.37.6.1", "shields: SL or SG (ML X, HP X, EP/SQ X, IA X, never MO), or SF-37's hotspot shields on ML with water at work and air",
                s => !Icy(s) && (Is(s, TectonicRegime.StagnantLid, TectonicRegime.Sluggish) ||
                                 (Is(s, TectonicRegime.MobileLid) && FeatureRules.WaterAtWork(s) && !FeatureRules.Airless(s)))),
            new FeatureRules.RecordRule(910, "5.5.F20", "lava flows need volcanism now: an active rock regime",
                s => !Icy(s) && FeatureRules.ActiveRock(s.Regime)),
            new FeatureRules.RecordRule(911, "SF-40.F20.6.1", "paterae: HP, tidal heat on a moon, no thick air or sea, a young unit",
                s => Is(s, TectonicRegime.HeatPipe) && FeatureRules.MoonVolcanismHeated(s) && !FeatureRules.ThickAir(s) && !FeatureRules.Sea(s) &&
                     FeatureRules.HasYoungUnit(s)),
            new FeatureRules.RecordRule(912, "SF-48.F20.F22.6.1", "plume rings: HP (tidal heat on a moon) or IA-tidal vents; no thick air or sea, a young unit",
                s => (Is(s, TectonicRegime.HeatPipe) && FeatureRules.MoonVolcanismHeated(s) || Is(s, TectonicRegime.IceShellTidal)) && !FeatureRules.ThickAir(s) &&
                     !FeatureRules.Sea(s) && FeatureRules.HasYoungUnit(s)),
            new FeatureRules.RecordRule(913, "F22.6.1", "chaos: IA-tidal, no thick air or sea, a young unit",
                s => Is(s, TectonicRegime.IceShellTidal) && !FeatureRules.ThickAir(s) && !FeatureRules.Sea(s) && FeatureRules.HasYoungUnit(s)),
            new FeatureRules.RecordRule(914, "F22.6.1", "lineae and ridges: IA-tidal, no thick air or sea, a young unit",
                s => Is(s, TectonicRegime.IceShellTidal) && !FeatureRules.ThickAir(s) && !FeatureRules.Sea(s) && FeatureRules.HasYoungUnit(s)),
            new FeatureRules.RecordRule(915, "SF-104.6.1", "grooves: a large icy body, IA-convective or ID with past heat; not all young, no thick air or sea",
                s => Icy(s) && FeatureRules.LargeBody(s) && (Is(s, TectonicRegime.IceShellConvective) || FeatureRules.PastIceHeat(s)) &&
                     !FeatureRules.YoungSurface(s) && !FeatureRules.ThickAir(s) && !FeatureRules.Sea(s)),
            new FeatureRules.RecordRule(916, "SF-58.6.1", "palimpsests: an icy crust, an old surface, once-high heat flow (IA, or ID with PS-10); no thick air or sea",
                s => Icy(s) && FeatureRules.OldSurface(s) && (Is(s, ActiveIce) || FeatureRules.PastIceHeat(s)) && !FeatureRules.ThickAir(s) && !FeatureRules.Sea(s)),
            new FeatureRules.RecordRule(917, "SF-10.6.1", "fold belts: ML with water at work and air (F23, plates row), or SG's blurred belts",
                s => (Is(s, TectonicRegime.MobileLid) && FeatureRules.WaterAtWork(s) && !FeatureRules.Airless(s)) || Is(s, TectonicRegime.Sluggish)),
            new FeatureRules.RecordRule(918, "F23.6.1", "continents: ML with water at work and air",
                s => Is(s, TectonicRegime.MobileLid) && FeatureRules.WaterAtWork(s) && !FeatureRules.Airless(s)),
            new FeatureRules.RecordRule(919, "SF-12.6.1", "island arcs: ML with water at work and air",
                s => Is(s, TectonicRegime.MobileLid) && FeatureRules.WaterAtWork(s) && !FeatureRules.Airless(s)),
            new FeatureRules.RecordRule(920, "SF-22.6.1", "tesserae: EP or SQ (R), no sea",
                s => Is(s, TectonicRegime.Episodic, TectonicRegime.Squishy) && !FeatureRules.Sea(s)),
            new FeatureRules.RecordRule(921, "SF-45.6.1", "coronae: EP or SQ (R), no sea",
                s => Is(s, TectonicRegime.Episodic, TectonicRegime.Squishy) && !FeatureRules.Sea(s)),
            new FeatureRules.RecordRule(922, "F4.F9.6.1", "dunes: under air, dry ground (no ocean, wet inventory or liquid), not MO, HP or IA",
                s => s.HasAir && s.Kind != BodyKind.Ocean && s.Water != WaterInventory.Wet && s.Liquid == LiquidKind.None &&
                     !Is(s, TectonicRegime.MagmaSurface, TectonicRegime.HeatPipe, TectonicRegime.IceShellTidal, TectonicRegime.IceShellConvective)),
            new FeatureRules.RecordRule(924, "SF-29.6.1", "a dichotomy: rock, SL now or DL after SL, no sea now",
                s => !Icy(s) && (Is(s, TectonicRegime.StagnantLid) || (Is(s, TectonicRegime.DeadLid) && s.PastRegime == TectonicRegime.StagnantLid)) &&
                     !FeatureRules.Sea(s)),
            new FeatureRules.RecordRule(926, "F22.F29", "crater chains: craters allowed, airless or thin air",
                s => FeatureRules.CratersCanLead(s) && FeatureRules.AirlessOrThin(s)),
            new FeatureRules.RecordRule(927, "SF-87.F26", "polar layered deposits: air over a cap-forming ice (no water ice in a carbon system)",
                s => s.HasAir && ((s.PhaseOf(Volatile.H2O) == Phase.Ice && !Carbon(s)) || s.PhaseOf(Volatile.CO2) == Phase.Ice || s.PhaseOf(Volatile.N2) == Phase.Ice ||
                                  s.PhaseOf(Volatile.CH4) == Phase.Ice)),
            new FeatureRules.RecordRule(928, "F20.6.1", "glowing vents: a magma surface, or HP vents with tidal heat on a moon, no thick air or sea, a young unit",
                s => Is(s, TectonicRegime.MagmaSurface) || (Is(s, TectonicRegime.HeatPipe) && FeatureRules.MoonVolcanismHeated(s) && !FeatureRules.ThickAir(s) &&
                                                            !FeatureRules.Sea(s) && FeatureRules.HasYoungUnit(s))),
            new FeatureRules.RecordRule(929, "F18.F26", "frost: water ice stable, never in a carbon-rich system",
                s => s.PhaseOf(Volatile.H2O) == Phase.Ice && !Carbon(s)),
            new FeatureRules.RecordRule(930, "SF-55.6.1", "old basins: a dead body with an old surface, no thick air or sea",
                s => Is(s, TectonicRegime.DeadLid, TectonicRegime.DeadIce) && FeatureRules.OldSurface(s) && !FeatureRules.ThickAir(s) && !FeatureRules.Sea(s)),
            new FeatureRules.RecordRule(931, "SF-149.150", "a magma sea: a magma surface of the Lava kind or with a melt pond",
                s => Is(s, TectonicRegime.MagmaSurface) && (s.Kind == BodyKind.Lava || s.Liquid == LiquidKind.Magma || s.MeltDayShare > 0)),
            new FeatureRules.RecordRule(932, "F22.F29", "small craters: craters allowed, airless or thin air",
                s => FeatureRules.CratersCanLead(s) && FeatureRules.AirlessOrThin(s)),
            new FeatureRules.RecordRule(934, "F22.F29.6.1", "secondaries: craters allowed, airless or thin air, no sea",
                s => FeatureRules.CratersCanLead(s) && FeatureRules.AirlessOrThin(s) && !FeatureRules.Sea(s)),
        });

        /// <summary>The stub types in declaration order (tests shuffle this list).</summary>
        public static List<Type> Types()
        {
            var list = new List<Type>();
            foreach (Type t in typeof(FeatureStubs).Assembly.GetTypes())
                if (t.Namespace == typeof(FeatureStubs).Namespace && typeof(FeatureDef).IsAssignableFrom(t) && !t.IsAbstract) list.Add(t);
            list.Sort((a, b) => string.CompareOrdinal(a.FullName, b.FullName));
            return list;
        }
    }

    /// <summary>Shared helpers for the stubs.</summary>
    public abstract class StubFeature : FeatureDef
    {
        protected static bool In(PlanetState s, TectonicRegime a, TectonicRegime b = TectonicRegime.None, TectonicRegime c = TectonicRegime.None,
            TectonicRegime d = TectonicRegime.None) =>
            s.Regime != TectonicRegime.None && (s.Regime == a || s.Regime == b || s.Regime == c || s.Regime == d);

        protected static bool Dead(PlanetState s) => s.Regime == TectonicRegime.DeadLid || s.Regime == TectonicRegime.DeadIce;

        protected static bool IceShell(PlanetState s) => s.Regime == TectonicRegime.IceShellTidal || s.Regime == TectonicRegime.IceShellConvective;

        /// <summary>F22: no craters on heat-pipe or magma units, no dense ones on active ice shells.</summary>
        protected static bool CratersAllowed(PlanetState s) =>
            s.HasSolidSurface && s.Regime != TectonicRegime.None && s.Regime != TectonicRegime.MagmaSurface && s.Regime != TectonicRegime.HeatPipe && !IceShell(s);

        /// <summary>F29, the §6.1 row for secondaries and rays: airless or thin air (10 kPa or less).</summary>
        protected static bool ThinAir(PlanetState s) => !s.HasAir || s.PressureKPa <= 10;

        /// <summary>§6.1 "Thick" (1 MPa or more) and "Liq" (a sea or lake of water, hydrocarbons, CO2 or N2) are both absent.</summary>
        protected static bool DryThin(PlanetState s) => !FeatureRules.ThickAir(s) && !FeatureRules.Sea(s);

        /// <summary>The heat-pipe set's ground (§6.1): no thick air or sea, a unit under 1 Gyr; tidal heat on a moon (F20).</summary>
        protected static bool HeatPipeGround(PlanetState s) =>
            In(s, TectonicRegime.HeatPipe) && DryThin(s) && FeatureRules.HasYoungUnit(s) && FeatureRules.MoonVolcanismHeated(s);

        /// <summary>The ice-shell row's ground (§6.1): no thick air or sea, a unit under 1 Gyr.</summary>
        protected static bool ActiveIceGround(PlanetState s) => DryThin(s) && FeatureRules.HasYoungUnit(s);

        /// <summary>The plates row (§6.1, F23): a mobile lid with water at work and air.</summary>
        protected static bool PlateGround(PlanetState s) => In(s, TectonicRegime.MobileLid) && Themes.WaterAtWork(s) && !FeatureRules.Airless(s);

        protected static Eligibility When(bool eligible, bool favoured = false) =>
            !eligible ? Eligibility.No : favoured ? Eligibility.Favoured : Eligibility.Eligible;

        /// <summary>One placed instance: a unit direction and a radius in real metres.</summary>
        protected static void Place(ref FeatureStream r, FeatureWriter w, double minRadiusM, double maxRadiusM)
        {
            r.UnitVector(out double x, out double y, out double z);
            w.Instance(x, y, z, r.LogRange(minRadiusM, maxRadiusM));
        }
    }

    [Feature(901, "Stub impact basin", Stage = Stage.Craters, Band = Band.Province, Tier = Tier.Uncommon, Signature = true, Themes = Theme.Impact,
        Channels = Channels.Height | Channels.Colour, Cost = CostClass.Points)]
    public sealed class StubImpactBasin : StubFeature
    {
        /// <summary>SF-55 and the §6.1 dense-crater row: an old surface on SL, DL or ID, no thick air or sea (F22: no HP, MO or IA).</summary>
        public override Eligibility Needs(PlanetState s) =>
            When(In(s, TectonicRegime.StagnantLid, TectonicRegime.DeadLid, TectonicRegime.DeadIce) && FeatureRules.OldSurface(s) && DryThin(s), Dead(s));

        /// <summary>Favoured on most eligible bodies and doubled by its theme: 6 % keeps the share inside the uncommon band.</summary>
        public override double Chance(PlanetState s) => 0.06;

        /// <summary>The rarity ledger's expected share (W8): about 10 % of solid bodies (the census at 5,000 systems per seed: 10.3 %).</summary>
        public override ShareRange ExpectedShare => new ShareRange(0.07, 0.15);

        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w)
        {
            Place(ref r, w, 2e4, 4e5);
            w.Height(-r.Range(500, 4000));
        }
    }

    [Feature(902, "Stub ray crater", Stage = Stage.Craters, Tier = Tier.Uncommon, Signature = true, Themes = Theme.Ray, Channels = Channels.Colour,
        Cost = CostClass.Points)]
    public sealed class StubRayCrater : StubFeature
    {
        /// <summary>SF-56 and the §6.1 rays row: airless (Air0 or Thin by the volatiles), on SL, DL or ID (HP X, IA X; F22).</summary>
        public override Eligibility Needs(PlanetState s) => When(!s.HasAir && (Dead(s) || In(s, TectonicRegime.StagnantLid)));

        public override double Chance(PlanetState s) => 0.08;

        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w)
        {
            Place(ref r, w, 3e3, 4e4);
            w.Count(r.Int(4, 24));
        }
    }

    [Feature(903, "Stub mare fill", Stage = Stage.Fills, Band = Band.Province, Signature = true, Themes = Theme.Mare, Channels = Channels.Height | Channels.Colour,
        Cost = CostClass.Field, Replaces = Legacy.Continents)]
    public sealed class StubMareFill : StubFeature
    {
        /// <summary>SF-44: dead or stagnant lids with volcanism now or in the past.</summary>
        public override Eligibility Needs(PlanetState s) => When(!s.IsIcy && In(s, TectonicRegime.DeadLid, TectonicRegime.StagnantLid) && Themes.MareCapable(s));

        public override double Weight(PlanetState s, BodyCharacter c) => c.Mare == MareClass.MareWorld ? 3 : c.Mare == MareClass.NoMaria ? 0.1 : 1;

        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w)
        {
            w.Param(c.MareFraction > 0 ? c.MareFraction : r.Range(0.02, 0.1));
            w.Height(-r.Range(100, 1500));
        }
    }

    [Feature(904, "Stub scarp set", Themes = Theme.Scarp, Channels = Channels.Height)]
    public sealed class StubScarpSet : StubFeature
    {
        /// <summary>SF-21 and its §6.1 row: old rock surfaces (a unit over 3 Gyr) of dead or stagnant lids, no sea (Liq X).</summary>
        public override Eligibility Needs(PlanetState s) =>
            When(!s.IsIcy && In(s, TectonicRegime.DeadLid, TectonicRegime.StagnantLid) && FeatureRules.OldSurface(s) && !FeatureRules.Sea(s));

        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w)
        {
            w.Count(r.Int(3, 30));
            w.Height(r.Range(200, 3000));
        }
    }

    [Feature(905, "Stub graben field", Themes = Theme.Rift, Channels = Channels.Height)]
    public sealed class StubGrabenField : StubFeature
    {
        private static readonly int[] Ex = { 906 };

        public override IReadOnlyList<int> Excludes => Ex;

        /// <summary>SF-16 (ML, SL, DL, ID), SF-18 (around rises and coronae: SL, EP, SQ) and §3.3 (SG); never MO, HP or IA.</summary>
        public override Eligibility Needs(PlanetState s) =>
            When(s.HasSolidSurface && s.Regime != TectonicRegime.None && s.Regime != TectonicRegime.MagmaSurface && s.Regime != TectonicRegime.HeatPipe && !IceShell(s));

        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w)
        {
            r.UnitVector(out double x, out double y, out double z);
            w.Direction(x, y, z);
            w.Length(r.LogRange(5e4, 8e5));
            w.Height(-r.Range(300, 2500));
        }
    }

    [Feature(906, "Stub wrinkle ridges", Tier = Tier.Uncommon, Themes = Theme.Mare, Band = Band.Local, Channels = Channels.Height)]
    public sealed class StubWrinkleRidges : StubFeature
    {
        private static readonly int[] Req = { 903 };

        public override IReadOnlyList<int> Requires => Req;

        /// <summary>A common roll, but it needs the mare fill, so it is uncommon among its eligible bodies.</summary>
        public override double Chance(PlanetState s) => FeatureSelection.CommonChance;

        /// <summary>SF-20: on the mare fill's bodies (lava plains).</summary>
        public override Eligibility Needs(PlanetState s) => When(!s.IsIcy && In(s, TectonicRegime.DeadLid, TectonicRegime.StagnantLid) && Themes.MareCapable(s));

        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w) => w.Height(r.Range(50, 400));
    }

    [Feature(907, "Stub regolith", Stage = Stage.Substrate, Band = Band.Planet, Role = Role.Default, Cost = CostClass.Field, Channels = Channels.Colour)]
    public sealed class StubRegolith : StubFeature
    {
        /// <summary>SF-139 (needs SF-61's crater degradation): rock with craters, so never on magma or heat-pipe units (F22).</summary>
        public override Eligibility Needs(PlanetState s) =>
            When(s.HasSolidSurface && !s.IsIcy && s.Regime != TectonicRegime.MagmaSurface && s.Regime != TectonicRegime.HeatPipe);

        /// <summary>The rarity ledger's expected share (W8): a default on every eligible body, about 60 % of solid bodies.</summary>
        public override ShareRange ExpectedShare => new ShareRange(0.5, 0.7);

        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w) => w.RadialHeight(r.Range(1, 20));
    }

    [Feature(908, "Stub ice crust", Stage = Stage.Substrate, Band = Band.Planet, Role = Role.Default, Cost = CostClass.Field, Channels = Channels.Colour)]
    public sealed class StubIceCrust : StubFeature
    {
        /// <summary>F18 and F26: a water-ice crust where water ice or its lag lies, never in a carbon-rich system.</summary>
        public override Eligibility Needs(PlanetState s) =>
            When(s.IsIcy && (s.Theme & SystemTheme.CarbonRich) == 0 && (s.PhaseOf(Volatile.H2O) == Phase.Ice || s.PhaseOf(Volatile.H2O) == Phase.Lag));

        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w) => w.Param(r.Range(0.3, 0.9));
    }

    [Feature(909, "Stub shield volcano", Signature = true, Tier = Tier.Uncommon, Themes = Theme.Volcanic | Theme.Hotspots, Channels = Channels.Height,
        Cost = CostClass.Points, Replaces = Legacy.Volcanoes)]
    public sealed class StubShieldVolcano : StubFeature
    {
        /// <summary>
        /// SF-35 on SL and SG (the giant-shield row: ML X, HP X), and SF-37's hotspot shields on a mobile lid with water at work
        /// and air (the plates row).
        /// </summary>
        public override Eligibility Needs(PlanetState s) =>
            When(In(s, TectonicRegime.StagnantLid, TectonicRegime.Sluggish) || PlateGround(s), s.Regime == TectonicRegime.StagnantLid);

        /// <summary>Favoured on stagnant lids, the most of its eligible bodies: 7 % keeps the share inside the uncommon band.</summary>
        public override double Chance(PlanetState s) => 0.07;

        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w)
        {
            Place(ref r, w, 5e4, 3e5);
            w.Height(r.Range(2000, 15000));
        }
    }

    [Feature(910, "Stub lava flows", Stage = Stage.Fills, Themes = Theme.Volcanic | Theme.Melt, Channels = Channels.Colour)]
    public sealed class StubLavaFlows : StubFeature
    {
        public override Eligibility Needs(PlanetState s) =>
            When(In(s, TectonicRegime.MagmaSurface, TectonicRegime.HeatPipe, TectonicRegime.StagnantLid, TectonicRegime.Sluggish), s.Regime == TectonicRegime.HeatPipe);

        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w) => w.Count(r.Int(1, 9));
    }

    [Feature(911, "Stub paterae", Signature = true, Themes = Theme.Paterae, Channels = Channels.Height | Channels.Colour | Channels.Glow)]
    public sealed class StubPaterae : StubFeature
    {
        /// <summary>SF-40 and the heat-pipe set row: HP ground (no thick air or sea, young units) with tidal heat on a moon (F20).</summary>
        public override Eligibility Needs(PlanetState s) => When(HeatPipeGround(s));

        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w)
        {
            w.Count(r.Int(10, 120));
            w.Height(-r.Range(200, 1500));
        }
    }

    [Feature(912, "Stub plume deposits", Stage = Stage.Overprints, Signature = true, Tier = Tier.Uncommon, Themes = Theme.Plumes, Channels = Channels.Colour)]
    public sealed class StubPlumeDeposits : StubFeature
    {
        /// <summary>SF-48: HP vents (the heat-pipe set row, F20) or IA-tidal vents (the ice-shell row: no thick air or sea, young units).</summary>
        public override Eligibility Needs(PlanetState s) =>
            When(HeatPipeGround(s) || (In(s, TectonicRegime.IceShellTidal) && ActiveIceGround(s)), s.Regime == TectonicRegime.IceShellTidal);

        /// <summary>Favoured on tidal ice shells, most of its eligible bodies: 6 % keeps the share inside the uncommon band.</summary>
        public override double Chance(PlanetState s) => 0.06;

        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w) => Place(ref r, w, 1e5, 6e5);
    }

    [Feature(913, "Stub chaos terrain", Stage = Stage.Overprints, Signature = true, Tier = Tier.Rare, Themes = Theme.Chaos, Channels = Channels.Height)]
    public sealed class StubChaosTerrain : StubFeature
    {
        /// <summary>F22: chaos is a tidal-flexing feature (IA-tidal only).</summary>
        public override Eligibility Needs(PlanetState s) => When(In(s, TectonicRegime.IceShellTidal) && ActiveIceGround(s));

        /// <summary>The rarity ledger's expected share (W8): rare on about 1 % of solid bodies, so 1 in 5,000 to 50,000 (census: 1 in 5,900).</summary>
        public override ShareRange ExpectedShare => new ShareRange(0.00002, 0.0002);

        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w)
        {
            Place(ref r, w, 2e4, 2e5);
            w.Height(r.Range(100, 600));
        }
    }

    [Feature(914, "Stub lineae", Stage = Stage.Overprints, Themes = Theme.Lineae | Theme.Ridges, Channels = Channels.Colour | Channels.Height)]
    public sealed class StubLineae : StubFeature
    {
        /// <summary>F22: lineae are tidal-flexing features (IA-tidal only).</summary>
        public override Eligibility Needs(PlanetState s) => When(In(s, TectonicRegime.IceShellTidal) && ActiveIceGround(s));

        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w) => w.Count(r.Int(5, 200));
    }

    [Feature(915, "Stub groove lanes", Signature = true, Tier = Tier.Uncommon, Themes = Theme.Grooves, Channels = Channels.Height)]
    public sealed class StubGrooveLanes : StubFeature
    {
        /// <summary>SF-104 and its §6.1 row: a large icy body, IA-convective or dead ice with past heating; not all young, no thick air or sea.</summary>
        public override Eligibility Needs(PlanetState s) =>
            When(s.IsIcy && FeatureRules.LargeBody(s) && (In(s, TectonicRegime.IceShellConvective) || Themes.PastIceHeat(s)) && !FeatureRules.YoungSurface(s) && DryThin(s));

        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w)
        {
            r.UnitVector(out double x, out double y, out double z);
            w.Direction(x, y, z);
            w.Count(r.Int(2, 12));
            w.Length(r.Range(2e3, 2e4));
        }
    }

    [Feature(916, "Stub palimpsest", Stage = Stage.Craters, Signature = true, Tier = Tier.Rare, Themes = Theme.Palimpsest, Channels = Channels.Colour)]
    public sealed class StubPalimpsest : StubFeature
    {
        /// <summary>SF-58: an icy crust with once-high heat flow (IA-convective, or dead ice with past heating).</summary>
        public override Eligibility Needs(PlanetState s) =>
            When(s.IsIcy && FeatureRules.OldSurface(s) && (In(s, TectonicRegime.IceShellConvective) || Themes.PastIceHeat(s)) && DryThin(s));

        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w) => Place(ref r, w, 5e4, 3e5);
    }

    [Feature(917, "Stub fold belts", Signature = true, Themes = Theme.Belts, Channels = Channels.Height)]
    public sealed class StubFoldBelts : StubFeature
    {
        /// <summary>SF-10: plate belts need water at work (F23); a sluggish lid's blurred belts do not.</summary>
        public override Eligibility Needs(PlanetState s) => When(PlateGround(s) || In(s, TectonicRegime.Sluggish));

        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w)
        {
            w.Count(r.Int(1, 6));
            w.Height(r.Range(1000, 8000));
        }
    }

    [Feature(918, "Stub continental shelves", Stage = Stage.Base, Band = Band.Planet, Signature = true, Themes = Theme.Continents,
        Channels = Channels.Height | Channels.Biome, Cost = CostClass.Field, Replaces = Legacy.Continents)]
    public sealed class StubContinentalShelves : StubFeature
    {
        /// <summary>F23: continents on a mobile lid with water at work.</summary>
        public override Eligibility Needs(PlanetState s) => When(PlateGround(s), s.HasWater);

        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w)
        {
            w.Param(r.Range(0.2, 0.5));
            w.Height(-r.Range(100, 400));
        }
    }

    [Feature(919, "Stub island arcs", Themes = Theme.Arcs, Channels = Channels.Height)]
    public sealed class StubIslandArcs : StubFeature
    {
        private static readonly int[] Req = { 918, 917 };

        public override IReadOnlyList<int> Requires => Req;

        /// <summary>SF-12: a mobile lid with water.</summary>
        public override Eligibility Needs(PlanetState s) => When(PlateGround(s));

        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w) => w.Count(r.Int(1, 8));
    }

    [Feature(920, "Stub tessera", Stage = Stage.Base, Band = Band.Province, Signature = true, Tier = Tier.Uncommon, Themes = Theme.Tessera,
        Channels = Channels.Height)]
    public sealed class StubTessera : StubFeature
    {
        public override Eligibility Needs(PlanetState s) =>
            When(In(s, TectonicRegime.Episodic, TectonicRegime.Squishy) && !FeatureRules.Sea(s), s.Regime == TectonicRegime.Episodic); // SF-22, §6.1: EP/SQ R, Liq X

        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w) => w.Param(r.Range(0.05, 0.3));
    }

    [Feature(921, "Stub coronae", Signature = true, Tier = Tier.Uncommon, Themes = Theme.Corona, Channels = Channels.Height)]
    public sealed class StubCoronae : StubFeature
    {
        /// <summary>SF-45: EP or SQ.</summary>
        public override Eligibility Needs(PlanetState s) => When(In(s, TectonicRegime.Episodic, TectonicRegime.Squishy) && !FeatureRules.Sea(s));

        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w)
        {
            Place(ref r, w, 1e5, 1e6);
            w.Height(r.Range(500, 2000));
        }
    }

    [Feature(922, "Stub dune sea", Stage = Stage.Overprints, Band = Band.Local, Channels = Channels.Height | Channels.Colour | Channels.Biome)]
    public sealed class StubDuneSea : StubFeature
    {
        private static readonly int[] Ex = { 923 };

        public override IReadOnlyList<int> Excludes => Ex;

        /// <summary>F4 and F9: under air, never on ocean, wet or flooded ground (dry grains).</summary>
        public override Eligibility Needs(PlanetState s) =>
            When(s.HasSolidSurface && s.HasAir && s.Kind != BodyKind.Ocean && s.Water != WaterInventory.Wet && s.Liquid == LiquidKind.None &&
                 s.Regime != TectonicRegime.MagmaSurface && s.Regime != TectonicRegime.HeatPipe && !IceShell(s), s.Water == WaterInventory.Dry); // §6.1: HP X, IA X

        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w)
        {
            r.UnitVector(out double x, out double y, out double z);
            w.Direction(x, y, z);
            w.Height(r.Range(20, 300));
        }
    }

    [Feature(923, "Stub global glaze", Stage = Stage.Overprints, Band = Band.Planet, Tier = Tier.Rare, Channels = Channels.Colour)]
    public sealed class StubGlobalGlaze : StubFeature
    {
        public override Eligibility Needs(PlanetState s) => When(s.HasSolidSurface && s.Regime != TectonicRegime.None);

        public override double Chance(PlanetState s) => 0.05;

        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w) => w.Param(r.Range(0, 1));
    }

    [Feature(924, "Stub crustal dichotomy", Stage = Stage.Base, Band = Band.Planet, Signature = true, Tier = Tier.VeryRare, Themes = Theme.Dichotomy,
        Channels = Channels.Height, Cost = CostClass.Field)]
    public sealed class StubCrustalDichotomy : StubFeature
    {
        /// <summary>SF-29: SL now, or a dead lid that was SL (the §6.1 row's SL r, DL r); dry or once wet (no sea now).</summary>
        public override Eligibility Needs(PlanetState s) =>
            When(!s.IsIcy && (s.Regime == TectonicRegime.StagnantLid || (s.Regime == TectonicRegime.DeadLid && s.PastRegime == TectonicRegime.StagnantLid)) &&
                 !FeatureRules.Sea(s), s.Regime == TectonicRegime.StagnantLid);

        /// <summary>Favoured on the stagnant lids, two thirds of its eligible bodies, and doubled by its theme: 0.1 % keeps the share inside the very rare band.</summary>
        public override double Chance(PlanetState s) => 0.001;

        /// <summary>The rarity ledger's expected share (W8): very rare on a fifth of solid bodies, so 1 in 1,000 to 10,000 (census: 1 in 2,600).</summary>
        public override ShareRange ExpectedShare => ShareRange.OneIn(3000, 3);

        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w)
        {
            r.UnitVector(out double x, out double y, out double z);
            w.Direction(x, y, z);
            w.Height(r.Range(1000, 5000));
        }
    }

    [Feature(925, "Stub monolith field", Stage = Stage.Cosmetic, Band = Band.Micro, Tier = Tier.Anomaly, Channels = Channels.Scatter, Cost = CostClass.Cosmetic)]
    public sealed class StubMonolithField : StubFeature
    {
        public override Eligibility Needs(PlanetState s) => When(s.HasSolidSurface && !s.HasAir);

        /// <summary>
        /// Far above an anomaly's chance, so the census and tests meet the out-of-budget path (the census lists it above its
        /// band on purpose; not a signature, so the signature band contract does not apply).
        /// </summary>
        public override double Chance(PlanetState s) => 0.004;

        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w) => Place(ref r, w, 10, 100);
    }

    [Feature(926, "Stub crater chains", Stage = Stage.Craters, Band = Band.Local, Themes = Theme.Impact, Channels = Channels.Height)]
    public sealed class StubCraterChains : StubFeature
    {
        public override Eligibility Needs(PlanetState s) => When(CratersAllowed(s) && ThinAir(s), Dead(s));

        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w)
        {
            r.UnitVector(out double x, out double y, out double z);
            w.Direction(x, y, z);
            w.Count(r.Int(3, 40));
            w.Length(r.LogRange(500, 5000));
        }
    }

    [Feature(927, "Stub polar layered deposits", Stage = Stage.Fills, Tier = Tier.Uncommon, Channels = Channels.Colour | Channels.Height)]
    public sealed class StubPolarLayered : StubFeature
    {
        /// <summary>SF-87: a cap plus air and dust: air over a cap-forming ice (water ice outside carbon systems, F26; CO2, N2 or CH4 ice).</summary>
        public override Eligibility Needs(PlanetState s) =>
            When(s.HasSolidSurface && s.HasAir && s.Regime != TectonicRegime.MagmaSurface && CapIce(s), s.HasCycle);

        internal static bool CapIce(PlanetState s) =>
            (s.PhaseOf(Volatile.H2O) == Phase.Ice && (s.Theme & SystemTheme.CarbonRich) == 0) || s.PhaseOf(Volatile.CO2) == Phase.Ice ||
            s.PhaseOf(Volatile.N2) == Phase.Ice || s.PhaseOf(Volatile.CH4) == Phase.Ice;

        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w) => w.Param(r.Range(70, 85));
    }

    [Feature(928, "Stub glowing vents", Stage = Stage.Glow, Band = Band.Local, Tier = Tier.Rare, Themes = Theme.Melt, Channels = Channels.Glow, Cost = CostClass.Map)]
    public sealed class StubGlowingVents : StubFeature
    {
        /// <summary>SF-149's glow on a magma surface, or the heat-pipe set's vents (F20: tidal heat on a moon).</summary>
        public override Eligibility Needs(PlanetState s) => When(In(s, TectonicRegime.MagmaSurface) || HeatPipeGround(s), s.Regime == TectonicRegime.MagmaSurface);

        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w) => w.Count(r.Int(5, 60));
    }

    [Feature(929, "Stub frost rings", Stage = Stage.Cosmetic, Band = Band.Micro, Channels = Channels.Colour, Cost = CostClass.Cosmetic)]
    public sealed class StubFrostRings : StubFeature
    {
        /// <summary>F18: frost only where water ice is stable; F26: no water frost in a carbon-rich system.</summary>
        public override Eligibility Needs(PlanetState s) => When(s.IsIcy && s.PhaseOf(Volatile.H2O) == Phase.Ice && (s.Theme & SystemTheme.CarbonRich) == 0);

        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w) => w.RadialHeight(r.Range(0.5, 5));
    }

    [Feature(930, "Stub relic basins", Stage = Stage.Craters, Band = Band.Province, Signature = true, Themes = Theme.OldRelic, Channels = Channels.Height)]
    public sealed class StubRelicBasins : StubFeature
    {
        /// <summary>SF-55's old basins: dead bodies with an old surface, no thick air or sea (the §6.1 dense-crater row).</summary>
        public override Eligibility Needs(PlanetState s) => When(Dead(s) && FeatureRules.OldSurface(s) && DryThin(s), s.AgeGyr > 6);

        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w)
        {
            w.Count(r.Int(1, 5));
            w.Height(-r.Range(200, 2000));
        }
    }

    [Feature(931, "Stub magma sea", Stage = Stage.Base, Band = Band.Planet, Role = Role.Default, Themes = Theme.Melt, Channels = Channels.Height | Channels.Glow,
        Cost = CostClass.Field)]
    public sealed class StubMagmaSea : StubFeature
    {
        /// <summary>SF-149, SF-150: a magma surface of the Lava kind or with a melt pond.</summary>
        public override Eligibility Needs(PlanetState s) =>
            When(In(s, TectonicRegime.MagmaSurface) && (s.Kind == BodyKind.Lava || s.Liquid == LiquidKind.Magma || s.MeltDayShare > 0));

        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w) => w.Param(r.Range(0.3, 0.95));
    }

    [Feature(932, "Stub small pits", Stage = Stage.Cosmetic, Band = Band.Micro, Channels = Channels.Height, Cost = CostClass.Cosmetic)]
    public sealed class StubSmallPits : StubFeature
    {
        /// <summary>Small craters: F22 (no HP, MO or IA units) and F29 (none under thick air: airless or thin only).</summary>
        public override Eligibility Needs(PlanetState s) => When(CratersAllowed(s) && ThinAir(s));

        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w) => w.Param(r.PowerLaw(1, 50, 2));
    }

    [Feature(933, "Stub boulder fields", Stage = Stage.Cosmetic, Band = Band.Micro, Channels = Channels.Scatter, Cost = CostClass.Cosmetic)]
    public sealed class StubBoulderFields : StubFeature
    {
        public override Eligibility Needs(PlanetState s) => When(s.HasSolidSurface && s.Regime != TectonicRegime.MagmaSurface);

        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w) => w.Count(r.Int(10, 500));
    }

    [Feature(934, "Stub secondary craters", Stage = Stage.Craters, Band = Band.Local, Tier = Tier.Uncommon, Themes = Theme.Impact | Theme.Ray,
        Channels = Channels.Height)]
    public sealed class StubSecondaryCraters : StubFeature
    {
        private static readonly int[] Req = { 901, 902 };

        public override IReadOnlyList<int> Requires => Req;

        /// <summary>A common roll, but it needs an impact basin or a ray crater, so it is uncommon among its eligible bodies.</summary>
        public override double Chance(PlanetState s) => FeatureSelection.CommonChance;

        /// <summary>F22 and F29: craters, under thin air only; the §6.1 rays and secondaries row: no sea (Liq X).</summary>
        public override Eligibility Needs(PlanetState s) => When(CratersAllowed(s) && ThinAir(s) && !FeatureRules.Sea(s));

        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w) => w.Count(r.Int(20, 300));
    }

    [Feature(935, "Stub lobate debris", Stage = Stage.Fills, Band = Band.Local, Themes = Theme.Scarp | Theme.Blocks, Channels = Channels.Height)]
    public sealed class StubLobateDebris : StubFeature
    {
        public override Eligibility Needs(PlanetState s) => When(s.HasSolidSurface && s.Regime != TectonicRegime.MagmaSurface && s.Regime != TectonicRegime.None);

        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w)
        {
            w.Length(r.Range(1e3, 2e4));
            w.Height(r.Range(10, 200));
        }
    }
}
