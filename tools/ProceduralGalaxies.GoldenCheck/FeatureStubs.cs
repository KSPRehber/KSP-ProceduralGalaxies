using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Surface.Features;
using ProceduralGalaxies.Core.Surface.State;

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
    /// </summary>
    public static class FeatureStubs
    {
        private static readonly Lazy<FeatureRegistry> Lazy = new Lazy<FeatureRegistry>(() => FeatureRegistry.Build(Types(), allowStubs: true));

        /// <summary>The stubs' registry (built once; instances are stateless).</summary>
        public static FeatureRegistry Registry => Lazy.Value;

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
        public override Eligibility Needs(PlanetState s) => When(s.HasSolidSurface && s.Regime != TectonicRegime.MagmaSurface, Dead(s));

        /// <summary>Favoured on most eligible bodies and doubled by its theme: 6 % keeps the share inside the uncommon band.</summary>
        public override double Chance(PlanetState s) => 0.06;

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
        public override Eligibility Needs(PlanetState s) => When(!s.HasAir && (Dead(s) || In(s, TectonicRegime.StagnantLid, TectonicRegime.IceShellConvective)));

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
        public override Eligibility Needs(PlanetState s) => When(!s.IsIcy && In(s, TectonicRegime.DeadLid, TectonicRegime.StagnantLid));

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
        public override Eligibility Needs(PlanetState s) => When(!s.IsIcy && (Dead(s) || In(s, TectonicRegime.StagnantLid)));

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

        public override Eligibility Needs(PlanetState s) => When(s.HasSolidSurface && s.Regime != TectonicRegime.MagmaSurface && s.Regime != TectonicRegime.HeatPipe);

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

        public override Eligibility Needs(PlanetState s) => When(!s.IsIcy && In(s, TectonicRegime.DeadLid, TectonicRegime.StagnantLid));

        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w) => w.Height(r.Range(50, 400));
    }

    [Feature(907, "Stub regolith", Stage = Stage.Substrate, Band = Band.Planet, Role = Role.Default, Cost = CostClass.Field, Channels = Channels.Colour)]
    public sealed class StubRegolith : StubFeature
    {
        public override Eligibility Needs(PlanetState s) => When(s.HasSolidSurface && !s.IsIcy && s.Regime != TectonicRegime.MagmaSurface);

        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w) => w.RadialHeight(r.Range(1, 20));
    }

    [Feature(908, "Stub ice crust", Stage = Stage.Substrate, Band = Band.Planet, Role = Role.Default, Cost = CostClass.Field, Channels = Channels.Colour)]
    public sealed class StubIceCrust : StubFeature
    {
        public override Eligibility Needs(PlanetState s) => When(s.IsIcy);

        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w) => w.Param(r.Range(0.3, 0.9));
    }

    [Feature(909, "Stub shield volcano", Signature = true, Tier = Tier.Uncommon, Themes = Theme.Volcanic | Theme.Hotspots, Channels = Channels.Height,
        Cost = CostClass.Points, Replaces = Legacy.Volcanoes)]
    public sealed class StubShieldVolcano : StubFeature
    {
        public override Eligibility Needs(PlanetState s) =>
            When(In(s, TectonicRegime.StagnantLid, TectonicRegime.MobileLid, TectonicRegime.Sluggish) || In(s, TectonicRegime.HeatPipe, TectonicRegime.MagmaSurface),
                s.Regime == TectonicRegime.StagnantLid);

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
        public override Eligibility Needs(PlanetState s) => When(In(s, TectonicRegime.HeatPipe));

        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w)
        {
            w.Count(r.Int(10, 120));
            w.Height(-r.Range(200, 1500));
        }
    }

    [Feature(912, "Stub plume deposits", Stage = Stage.Overprints, Signature = true, Tier = Tier.Uncommon, Themes = Theme.Plumes, Channels = Channels.Colour)]
    public sealed class StubPlumeDeposits : StubFeature
    {
        public override Eligibility Needs(PlanetState s) => When(In(s, TectonicRegime.HeatPipe, TectonicRegime.IceShellTidal), s.Regime == TectonicRegime.IceShellTidal);

        /// <summary>Favoured on tidal ice shells, most of its eligible bodies: 6 % keeps the share inside the uncommon band.</summary>
        public override double Chance(PlanetState s) => 0.06;

        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w) => Place(ref r, w, 1e5, 6e5);
    }

    [Feature(913, "Stub chaos terrain", Stage = Stage.Overprints, Signature = true, Tier = Tier.Rare, Themes = Theme.Chaos, Channels = Channels.Height)]
    public sealed class StubChaosTerrain : StubFeature
    {
        public override Eligibility Needs(PlanetState s) => When(IceShell(s));

        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w)
        {
            Place(ref r, w, 2e4, 2e5);
            w.Height(r.Range(100, 600));
        }
    }

    [Feature(914, "Stub lineae", Stage = Stage.Overprints, Themes = Theme.Lineae | Theme.Ridges, Channels = Channels.Colour | Channels.Height)]
    public sealed class StubLineae : StubFeature
    {
        public override Eligibility Needs(PlanetState s) => When(s.IsIcy && s.Regime != TectonicRegime.None, s.Regime == TectonicRegime.IceShellTidal);

        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w) => w.Count(r.Int(5, 200));
    }

    [Feature(915, "Stub groove lanes", Signature = true, Tier = Tier.Uncommon, Themes = Theme.Grooves, Channels = Channels.Height)]
    public sealed class StubGrooveLanes : StubFeature
    {
        public override Eligibility Needs(PlanetState s) => When(s.IsIcy && (IceShell(s) || s.Regime == TectonicRegime.DeadIce));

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
        public override Eligibility Needs(PlanetState s) => When(s.IsIcy && In(s, TectonicRegime.DeadIce, TectonicRegime.IceShellConvective));

        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w) => Place(ref r, w, 5e4, 3e5);
    }

    [Feature(917, "Stub fold belts", Signature = true, Themes = Theme.Belts, Channels = Channels.Height)]
    public sealed class StubFoldBelts : StubFeature
    {
        public override Eligibility Needs(PlanetState s) => When(In(s, TectonicRegime.MobileLid, TectonicRegime.Sluggish));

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
        public override Eligibility Needs(PlanetState s) => When(In(s, TectonicRegime.MobileLid), s.HasWater);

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

        public override Eligibility Needs(PlanetState s) => When(In(s, TectonicRegime.MobileLid));

        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w) => w.Count(r.Int(1, 8));
    }

    [Feature(920, "Stub tessera", Stage = Stage.Base, Band = Band.Province, Signature = true, Tier = Tier.Uncommon, Themes = Theme.Tessera,
        Channels = Channels.Height)]
    public sealed class StubTessera : StubFeature
    {
        public override Eligibility Needs(PlanetState s) =>
            When(In(s, TectonicRegime.Episodic, TectonicRegime.Squishy, TectonicRegime.Sluggish, TectonicRegime.StagnantLid), s.Regime == TectonicRegime.Episodic);

        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w) => w.Param(r.Range(0.05, 0.3));
    }

    [Feature(921, "Stub coronae", Signature = true, Tier = Tier.Uncommon, Themes = Theme.Corona, Channels = Channels.Height)]
    public sealed class StubCoronae : StubFeature
    {
        public override Eligibility Needs(PlanetState s) => When(In(s, TectonicRegime.Episodic, TectonicRegime.Squishy, TectonicRegime.Sluggish));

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

        public override Eligibility Needs(PlanetState s) => When(s.HasSolidSurface && s.HasAir && s.LiquidCoverage < 0.9 && s.Regime != TectonicRegime.MagmaSurface,
            s.Water == WaterInventory.Dry);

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
        public override Eligibility Needs(PlanetState s) => When(!s.IsIcy && s.HasSolidSurface && s.Regime != TectonicRegime.MagmaSurface,
            s.Regime == TectonicRegime.StagnantLid);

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
        public override Eligibility Needs(PlanetState s) => When(s.HasSolidSurface && s.PressureKPa < 10 && s.Regime != TectonicRegime.MagmaSurface, Dead(s));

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
        public override Eligibility Needs(PlanetState s) => When(s.HasSolidSurface && (s.ColdTrapIce || s.IsIcy) && s.Regime != TectonicRegime.MagmaSurface, s.ColdTrapIce);

        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w) => w.Param(r.Range(70, 85));
    }

    [Feature(928, "Stub glowing vents", Stage = Stage.Glow, Band = Band.Local, Tier = Tier.Rare, Themes = Theme.Melt, Channels = Channels.Glow, Cost = CostClass.Map)]
    public sealed class StubGlowingVents : StubFeature
    {
        public override Eligibility Needs(PlanetState s) => When(In(s, TectonicRegime.MagmaSurface, TectonicRegime.HeatPipe), s.Regime == TectonicRegime.MagmaSurface);

        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w) => w.Count(r.Int(5, 60));
    }

    [Feature(929, "Stub frost rings", Stage = Stage.Cosmetic, Band = Band.Micro, Channels = Channels.Colour, Cost = CostClass.Cosmetic)]
    public sealed class StubFrostRings : StubFeature
    {
        public override Eligibility Needs(PlanetState s) => When(s.IsIcy);

        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w) => w.RadialHeight(r.Range(0.5, 5));
    }

    [Feature(930, "Stub relic basins", Stage = Stage.Craters, Band = Band.Province, Signature = true, Themes = Theme.OldRelic, Channels = Channels.Height)]
    public sealed class StubRelicBasins : StubFeature
    {
        public override Eligibility Needs(PlanetState s) => When(Dead(s) && s.AgeGyr > 2, s.AgeGyr > 6);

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
        public override Eligibility Needs(PlanetState s) => When(In(s, TectonicRegime.MagmaSurface));

        public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w) => w.Param(r.Range(0.3, 0.95));
    }

    [Feature(932, "Stub small pits", Stage = Stage.Cosmetic, Band = Band.Micro, Channels = Channels.Height, Cost = CostClass.Cosmetic)]
    public sealed class StubSmallPits : StubFeature
    {
        public override Eligibility Needs(PlanetState s) => When(s.HasSolidSurface && s.Regime != TectonicRegime.None);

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

        public override Eligibility Needs(PlanetState s) => When(s.HasSolidSurface && s.Regime != TectonicRegime.MagmaSurface);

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
