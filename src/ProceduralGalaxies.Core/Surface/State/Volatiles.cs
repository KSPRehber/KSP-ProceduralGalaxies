using System;
using ProceduralGalaxies.Core.Astro;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.Surface.State
{
    /// <summary>
    /// PS-12 to PS-15 (research 30 §3.2, §5.2): water inventory, species mix as mixing ratios, the phase of every tracked
    /// volatile, the one dominant liquid and its painted coverage, the runaway limit, and on stored-airless bodies the
    /// volatile-stability table and the effective volatile atmosphere. The stored air (pressure, temperature, molar mass,
    /// oxygen) is never contradicted: the state explains it. Trace condensables (methane, ethane) use their partial
    /// pressure, the main gas and water the total pressure.
    /// </summary>
    internal static class Volatiles
    {
        /// <summary>Above this surface temperature a rocky body holds no water at all (research: lava kind or &gt; 600 K).</summary>
        public const double DryAboveK = 600;
        /// <summary>Chance a rocky body with air at 273-400 K holds a surface water inventory (taste).</summary>
        public const double TemperateWetChance = 0.5;
        /// <summary>Chance a rocky body with air at 176-273 K holds one (ice-lidded seas, brines; taste).</summary>
        public const double ColdWetChance = 0.35;
        /// <summary>
        /// Chance an old, large enough dry rocky body was wet in the past (relict channels; taste), where thicker past air could
        /// have held liquid water: inside the habitable zone's edges (<see cref="CouldHaveBeenWet"/>).
        /// </summary>
        public const double PastWetChance = 0.4;
        /// <summary>Painted (non-ocean) water is never liquid above this, K (research: about 340-350 K, A11).</summary>
        public const double PaintedWaterMaxK = 345;
        /// <summary>Brines stay liquid down to this, K (perchlorate eutectics about 198-206 K).</summary>
        public const double BrineMinK = 198;
        /// <summary>Ammonia-water stays liquid down to this, K (eutectic 176 K).</summary>
        public const double AmmoniaWaterMinK = 176;
        /// <summary>
        /// Methane's mole fraction in a CH4-C2H6-N2 surface liquid (Raoult's law): Titan's air sits at about 50 % methane
        /// humidity over its lakes, so saturation needs x_CH4 · P ≥ 0.5 · P_sat(T) (taste within the research's range).
        /// </summary>
        public const double MethaneLiquidMoleFraction = 0.5;
        /// <summary>How much colder the poles are than the mean surface under thick air, K (Titan: about 91 K against 94 K at the equator, Cassini CIRS).</summary>
        public const double PolarColdK = 3;
        /// <summary>The CH4-C2H6-N2 mixture stays liquid down to this, K (research: about 75-80 K).</summary>
        public const double HydrocarbonFreezeK = 78;
        /// <summary>Ethane-rich lakes stay liquid up to about this, K.</summary>
        public const double EthaneLakeMaxK = 130;
        /// <summary>Methane-rich lakes up to about this, K.</summary>
        public const double MethaneLakeMaxK = 100;

        /// <summary>Airless water ice is stable below this, K; sublimates to a lag up to <see cref="WaterLostK"/> (§5.2).</summary>
        public const double WaterStableK = 110;
        public const double WaterLostK = 160;
        /// <summary>Airless CO2 ice is stable below about this, K.</summary>
        public const double CarbonDioxideStableK = 65;
        /// <summary>Airless NH3 ice is stable below about this, K (taste).</summary>
        public const double AmmoniaStableK = 100;
        /// <summary>Airless SO2 frost near vents is stable below about this, K (Io).</summary>
        public const double SulfurDioxideFrostK = 130;
        /// <summary>
        /// Jeans-type retention (research 30 §5.2, after Schaller and Brown 2007): a volatile is kept over the age of the system
        /// when λ = v_esc² μ / (2 R T) reaches this and its vapour pressure stays at or under <see cref="MaxRetainedPressureKPa"/>.
        /// Pluto (λ_N2 ≈ 60) and Triton (≈ 90) keep N2, Makemake (≈ 28) has lost it (taste within the research's range).
        /// </summary>
        public const double NitrogenRetentionLambda = 30;
        public const double MethaneRetentionLambda = 15;
        /// <summary>An ice whose vapour pressure exceeds this would be an atmosphere, not frost on an airless body, kPa.</summary>
        public const double MaxRetainedPressureKPa = 1;
        /// <summary>Effective volatile air above this allows sublimation features (research: about 0.1 Pa), Pa.</summary>
        public const double EffectiveAirThresholdPa = 0.1;

        /// <summary>Thick air (research: about 1 MPa): sulfur ponds under it are speculative and not shown (A12), kPa.</summary>
        public const double ThickAirKPa = 1000;
        /// <summary>
        /// Open water needs at least this much air, kPa (Table A A3: tenuous air of 0.1-3 kPa holds only dark brine seeps; F5:
        /// no condensate deck under 3 kPa). Below it a drawn inventory above its boiling point has boiled off (PS-12).
        /// </summary>
        public const double OpenWaterMinKPa = 3;
        /// <summary>
        /// Sulfur pools in air (Table A A13, "390-700 K", a dry row above 400 K under 1 MPa), K. Elsewhere in air sulfur stays a
        /// gas or a solid deposit: A9, A11, A16 and A17 show no surface liquid, and thick-air ponds (A12) are not shown.
        /// </summary>
        public const double SulfurPoolMinK = 400, SulfurPoolMaxK = 700;
        /// <summary>
        /// CO2 clathrate hydrate is stable below this, K (its upper quadruple point, about 283 K at 4.5 MPa; Sloan and Koh 2008):
        /// a collapsing CO2 atmosphere is always above the hydrate's pressure there, so its water is a solid hydrate.
        /// </summary>
        public const double CarbonDioxideHydrateMaxK = 283;
        /// <summary>CO2 air's non-CO2 share (N2, or N2 and O2 on stored oxygen air), as a mixing ratio (Venus: 3.5 % N2).</summary>
        public const double CarbonDioxideAirRest = 0.035;
        /// <summary>
        /// O2 in stored oxygen air under CO2 (an Ocean kind above 10 bar, which the generator stores at μ 0.044): a few %, taking
        /// the place of most of the N2 so the mean molar mass stays that of the other CO2 air (about 0.0435; taste).
        /// </summary>
        public const double OxygenInCarbonDioxideAir = 0.03;
        /// <summary>Air with a molar mass at or below this is N2-dominated (the generator stores 0.028 and 0.029).</summary>
        public const double NitrogenMolarMax = 0.030;
        /// <summary>Air with a molar mass at or above this is CO2-dominated (0.044).</summary>
        public const double CarbonDioxideMolarMin = 0.040;
        /// <summary>Methane at or above this mixing ratio makes the air reducing (no acid decks, F7).</summary>
        public const double ReducingMethane = 0.01;

        /// <summary>
        /// PS-12: the water inventory and the past-wet flag. A carbon-rich system (PS-28) holds no drawn water (F26, SF-152:
        /// its oxygen is locked in CO, carbides and graphite): its rocky bodies are Trace or Dry and never wet in the past.
        /// Its stored Ice and IcyMoon kinds keep their ice, but never a surface liquid (<see cref="Dominant"/>), water clouds
        /// or a water cycle (<see cref="PlanetState.HasWater"/>); the system pass never makes a system holding an Ocean kind
        /// or oxygen air carbon-rich.
        /// </summary>
        public static void Water(BodyInputs i, PlanetState s)
        {
            BodyData b = i.Body;
            if (!b.HasSolidSurface) return;
            StateRolls r = i.Rolls;
            double t = s.SurfaceTemperatureK;
            bool carbon = (s.Theme & SystemTheme.CarbonRich) != 0;
            WaterInventory w;
            if (b.Kind == BodyKind.Ocean) w = WaterInventory.Wet;
            else if (b.Kind == BodyKind.Lava || t > DryAboveK) w = WaterInventory.Dry;
            else if (s.IsIcy) w = WaterInventory.IceRich;
            else if (carbon) w = WaterInventory.Trace;
            else if (s.HasAir && t >= 273 && t <= 400)
                // Under tenuous air above its boiling point a drawn inventory has boiled off: there is too little air for the
                // steam deck A11 would show (F5), so the body is dry (A9) rather than a steam world.
                w = r.Wet < TemperateWetChance && !(s.PressureKPa < OpenWaterMinKPa && t >= Saturation.WaterBoilingK(s.PressureKPa))
                    ? WaterInventory.Wet : WaterInventory.Trace;
            else if (s.HasAir && t >= AmmoniaWaterMinK && t < 273)
                w = r.Wet < (s.Zone == FormationZone.Inner ? ColdWetChance : TemperateWetChance) ? WaterInventory.Wet : WaterInventory.Trace;
            else w = WaterInventory.Trace;
            s.Water = w;

            // Water volume against basin volume, log-uniform [T14][T15]: above 1 every basin floods.
            s.WaterToBasinRatio = b.Kind == BodyKind.Ocean ? DetMath.Pow10(-0.3 + 1.3 * r.WaterVolume)
                : w == WaterInventory.Wet ? DetMath.Pow10(-1.5 + 2 * r.WaterVolume) : 0;
            // Past-wet: bodies old and massive enough to have held thicker air, where that air could have held liquid water.
            bool couldHave = !s.IsIcy && !carbon && w != WaterInventory.Dry && s.MassEarth >= 0.05 && i.System.AgeGyr >= 1 && CouldHaveBeenWet(s);
            s.PastWet = w == WaterInventory.Wet || (couldHave && r.PastWet < PastWetChance);
        }

        /// <summary>
        /// The limits the regime (PS-09) and the phases (PS-14) both read, set before the regime: the runaway limit and the
        /// tidal Venus (§5.1), and whether the main gas condenses (§5.2 rule 1). None of them reads the regime.
        /// </summary>
        public static void Limits(BodyInputs i, PlanetState s)
        {
            if (!i.Body.HasSolidSurface) return;
            Runaway(i, s);
            // A stored Ocean-kind sea is never read as a collapse world: its thick CO2 is the outer-habitable-zone greenhouse
            // (research 30 §5.7, "not a collapse state") and the KSP ocean stays water (§5.2 rule 3). The census counts the
            // Ocean kinds this exempts (collapse.oceanExempt).
            Volatile? main = MainGas(s);
            s.MainGasCollapsed = main.HasValue && s.Kind != BodyKind.Ocean && s.SurfaceTemperatureK < Saturation.SaturationK(main.Value, s.PressureKPa);
        }

        /// <summary>The main gas of the stored air: CO2 at μ 0.044, N2 at μ 0.028-0.029 (§5.2 rule 1), none otherwise or without air.</summary>
        public static Volatile? MainGas(PlanetState s) =>
            !s.HasAir ? (Volatile?)null : s.MolarMass >= CarbonDioxideMolarMin ? Volatile.CO2 : s.MolarMass <= NitrogenMolarMax ? Volatile.N2 : (Volatile?)null;

        /// <summary>
        /// Water at work at the surface: the regime tree's "wet" (research 30 §3.3; water is the strongest single predictor of
        /// plates [T7][T13]; §6.1: plates need a liquid). The Ocean kind always (its stored sea, hot-wet and ice-lidded ones
        /// included, §5.2 rule 3). A drawn Wet inventory (PS-12) only in Table A's wet rows: open water (A8) or the cold wet
        /// row's brines and ice-lidded seas (A7, a snowball's sea under its ice; Earth kept its plates through its snowballs),
        /// that is under at least <see cref="OpenWaterMinKPa"/> of air (A3, which comes first, takes thinner air: Mars, dark
        /// brine seeps over frozen ground), from the ammonia-water eutectic (176 K, A7's floor) to below the boiling point and
        /// the painted-water limit, below the runaway limit and not a tidal Venus (steam worlds, A11, hold their water as
        /// vapour), not under a condensing main gas (A4, A6: frozen or a clathrate) and not in a carbon-rich system (no water).
        /// Every other body takes the dry draw (plates about 1 %, §3.3). Census rule 3.3.wet checks the row equivalence.
        /// </summary>
        public static bool PlateWater(PlanetState s)
        {
            if (!s.HasSolidSurface) return false;
            if (s.Kind == BodyKind.Ocean) return true;
            double t = s.SurfaceTemperatureK, p = s.PressureKPa;
            return s.Water == WaterInventory.Wet && s.HasAir && p >= OpenWaterMinKPa && t >= AmmoniaWaterMinK &&
                   t < Saturation.WaterBoilingK(p) && t <= PaintedWaterMaxK && !s.PastRunaway && !s.TidalVenus && !s.MainGasCollapsed &&
                   (s.Theme & SystemTheme.CarbonRich) == 0;
        }

        /// <summary>
        /// Thicker past air could have held liquid water here (PS-12's past-wet, research 30 §3.2): insolation inside the
        /// habitable zone's edges (Kopparapu et al. 2014, 1 Earth mass, as the generator's habitable zone): at or above the
        /// maximum-greenhouse outer edge (no denser CO2 greenhouse warms a body further out to liquid water; Mars at 0.43 S⊕ is
        /// inside, Ceres-distance and colder bodies outside) and below the runaway limit and not a tidal Venus (past it, thicker
        /// air makes the body hotter, not wetter: Mercury-like inputs). The limits use the star's present output.
        /// </summary>
        public static bool CouldHaveBeenWet(PlanetState s) =>
            s.InsolationEarth >= MaxGreenhouseLimitEarth(s.HostTemperatureK) && !s.PastRunaway && !s.TidalVenus;

        /// <summary>Kopparapu et al. (2014) maximum-greenhouse outer edge, relative to Earth's insolation (T_eff clamped to 2,600-7,200 K).</summary>
        public static double MaxGreenhouseLimitEarth(double hostTemperatureK)
        {
            double tStar = DetMath.Clamp(hostTemperatureK, 2600, 7200) - 5780;
            return 0.356 + tStar * (6.171e-5 + tStar * (1.698e-9 + tStar * (-3.198e-12 + tStar * -5.575e-16)));
        }

        /// <summary>PS-13 to PS-15 and the stability of ices on airless bodies (the limits are set by <see cref="Limits"/>).</summary>
        public static void Air(BodyInputs i, PlanetState s)
        {
            BodyData b = i.Body;
            if (!b.HasSolidSurface) return;
            StateRolls r = i.Rolls;
            double t = s.SurfaceTemperatureK, p = s.PressureKPa;

            s.SulfurSupply = SulfurSupply(i, s);

            // PS-13: mixing ratios matching the stored molar mass. SO2- or NH3-dominated air never occurs. Stored oxygen air
            // always holds O2, whatever its molar mass (§3.1 rule 5: the generator stores oxygen on Ocean kinds at μ 0.044
            // above 10 bar and at μ 0.028 when T_eq is under 200 K), and never methane (F14).
            var mix = new double[6];
            if (s.HasAir)
            {
                double mu = s.MolarMass;
                if (mu >= CarbonDioxideMolarMin)
                {
                    double so2 = s.SulfurSupply ? 1.5e-4 : 0;
                    double o2 = s.HasOxygen ? OxygenInCarbonDioxideAir : 0;
                    mix[(int)Gas.N2] = CarbonDioxideAirRest - o2;
                    mix[(int)Gas.O2] = o2;
                    mix[(int)Gas.SO2] = so2;
                    mix[(int)Gas.CO2] = 1 - CarbonDioxideAirRest - so2;
                }
                else if (s.HasOxygen)
                {
                    mix[(int)Gas.N2] = 0.78;
                    mix[(int)Gas.O2] = 0.21;
                    mix[(int)Gas.Ar] = 0.0093;
                    mix[(int)Gas.CO2] = 0.0007;
                }
                else if (mu <= 0.0285)
                {
                    // N2 + CH4 drawn with a real spread: log-uniform from 0.01 % to 10 %, more likely on ice-rich bodies.
                    double present = s.Zone == FormationZone.IceRich ? 0.7 : s.Zone == FormationZone.Wet ? 0.4 : 0.15;
                    double ch4 = r.MethanePresent < present ? DetMath.Pow10(-4 + 3 * r.MethaneAmount) : 0;
                    mix[(int)Gas.CH4] = ch4;
                    mix[(int)Gas.N2] = 1 - ch4;
                }
                else
                {
                    double co2 = DetMath.Pow10(-3 + 1.7 * r.CarbonDioxideTrace);
                    double so2 = s.SulfurSupply ? 1e-5 : 0;
                    mix[(int)Gas.CO2] = co2;
                    mix[(int)Gas.Ar] = 0.01;
                    mix[(int)Gas.SO2] = so2;
                    mix[(int)Gas.N2] = 1 - co2 - 0.01 - so2;
                }
            }
            s.Mix = mix;
            s.Oxidising = s.HasAir && mix[(int)Gas.CH4] < ReducingMethane;

            // PS-14.
            var phases = new Phase[8];
            if (s.HasAir) AirPhases(i, s, phases, t, p);
            else AirlessPhases(i, s, phases, t);
            s.Phases = phases;
            Dominant(i, s, phases, t);

            // PS-15: share of basins the dominant liquid floods when painted (bodies without an ocean slot).
            s.LiquidCoverage = s.Liquid switch
            {
                LiquidKind.None => 0,
                LiquidKind.Magma => 0.5 * s.MeltDayShare,
                LiquidKind.Water => s.LiquidIsBrine ? 0.02 + 0.08 * r.Coverage : Math.Min(1, s.WaterToBasinRatio),
                LiquidKind.Sulfur => 0.01 + 0.04 * r.Coverage,
                _ => DetMath.Pow10(-1.7 + 1.5 * r.Coverage),
            };
        }

        /// <summary>
        /// A volcanic sulfur supply: an active rock regime (§5.5). On moons it needs tidal heat (sulfur volcanism on cold
        /// moons is F20), on planets lava temperatures or an active regime.
        /// </summary>
        private static bool SulfurSupply(BodyInputs i, PlanetState s)
        {
            if (s.IsIcy) return false;
            switch (s.Regime)
            {
                case TectonicRegime.MagmaSurface:
                case TectonicRegime.HeatPipe:
                case TectonicRegime.MobileLid:
                case TectonicRegime.Episodic:
                case TectonicRegime.Squishy:
                case TectonicRegime.Sluggish:
                case TectonicRegime.StagnantLid:
                    return i.Parent == null || s.TidalFluxWm2 >= Regimes.DeadLidFlowWm2;
                default:
                    return false;
            }
        }

        /// <summary>
        /// The runaway limit (research 30 §5.1): S_eff against the Kopparapu et al. inner edge S_run(T_eff) (runaway greenhouse,
        /// 1 Earth mass, coefficients of the 2014 update), with the star-locked bonus (× 2 for rotation periods of 20 days
        /// or more, × 1.2 at 3 days or less, log-linear between), and the tidal Venus (<see cref="IsTidalVenus"/>). Both are
        /// tested in insolation, never with the stored albedo or T_eq: the stored albedo is a random 0.1-0.4 not tied to
        /// clouds or oceans, and with it an Ocean world at S = 1 and albedo under about 0.18 would read past the runaway
        /// inside the generator's own habitable zone (§5.1).
        /// </summary>
        private static void Runaway(BodyInputs i, PlanetState s)
        {
            double limit = RunawayLimitEarth(s.HostTemperatureK);
            if (i.Parent == null && i.Body.TidallyLocked) limit *= LockedBonus(s.RotationPeriodS);
            s.RunawayLimitEarth = limit;
            s.PastRunaway = s.InsolationEarth > limit;
            s.TidalVenus = IsTidalVenus(s.InsolationEarth, limit, s.TidalFluxWm2);
        }

        /// <summary>Absorbed plus tidal flux that starts a runaway greenhouse, W/m² (Barnes et al. 2013; research: about 300).</summary>
        public const double TidalVenusFluxWm2 = 300;

        /// <summary>
        /// A tide this strong or stronger can make a tidal Venus, W/m² (about four Io's; taste). Weaker tides add less than
        /// about 3 % of the runaway flux, inside the uncertainty of the runaway edge itself, so they never decide it. With
        /// tides capped at <see cref="HeatAndTides.MaxTidalFlowWm2"/> (20 W/m²), a tidal Venus sits at 93-100 % of S_run.
        /// </summary>
        public const double TidalVenusMinTideWm2 = 10;

        /// <summary>
        /// The tidal Venus (research 30 §3.3, Barnes et al. 2013): a body below the runaway limit in insolation that a material
        /// tide (at least <see cref="TidalVenusMinTideWm2"/>) carries over it. The star's share is the insolation over the
        /// limit (so a star-locked planet's cloud bonus dims the star, not the tide); the tide's share is q_tide over the
        /// runaway flux: S_eff / S_run + q_tide / <see cref="TidalVenusFluxWm2"/> ≥ 1.
        /// </summary>
        public static bool IsTidalVenus(double insolationEarth, double runawayLimitEarth, double tidalFluxWm2) =>
            insolationEarth <= runawayLimitEarth && tidalFluxWm2 >= TidalVenusMinTideWm2 &&
            insolationEarth / runawayLimitEarth + tidalFluxWm2 / TidalVenusFluxWm2 >= 1;

        /// <summary>Kopparapu et al. runaway-greenhouse inner edge, relative to Earth's insolation (T_eff clamped to 2,600-7,200 K).</summary>
        public static double RunawayLimitEarth(double hostTemperatureK)
        {
            double tStar = DetMath.Clamp(hostTemperatureK, 2600, 7200) - 5780;
            return 1.107 + tStar * (1.332e-4 + tStar * (1.58e-8 + tStar * (-8.308e-12 + tStar * -1.931e-15)));
        }

        /// <summary>The star-locked bonus to the runaway limit: × 1.2 at 3 days or less, × 2 at 20 days or more.</summary>
        public static double LockedBonus(double rotationPeriodS)
        {
            double days = rotationPeriodS / Units.Day;
            if (days <= 3) return 1.2;
            if (days >= 20) return 2;
            return 1.2 + 0.8 * DetMath.Log(days / 3) / DetMath.Log(20.0 / 3);
        }

        private static void AirPhases(BodyInputs i, PlanetState s, Phase[] ph, double t, double p)
        {
            Volatile? main = MainGas(s);

            // The main gas uses the total pressure; whether it condenses is set by Limits.
            ph[(int)Volatile.N2] = Phase.Gas;
            if (main.HasValue)
            {
                Volatile m = main.Value;
                bool collapsed = s.MainGasCollapsed;
                ph[(int)m] = collapsed ? (t >= Saturation.TripleK(m) ? Phase.Liquid : Phase.Ice)
                    : t >= Saturation.CriticalK(m) && p >= Saturation.CriticalPressureKPa(m) ? Phase.Supercritical : Phase.Gas;
            }
            if (main != Volatile.CO2 && s.MixOf(Gas.CO2) > 0)
                ph[(int)Volatile.CO2] = t < Saturation.SaturationK(Volatile.CO2, s.MixOf(Gas.CO2) * p) ? Phase.Ice : Phase.Gas;

            // Water uses the total pressure (its evaporation sets its own partial pressure).
            ph[(int)Volatile.H2O] = WaterPhase(s, t, p);

            // Trace condensables use their partial pressure; methane over a CH4-C2H6-N2 liquid by Raoult's law.
            double ch4 = s.MixOf(Gas.CH4);
            if (ch4 > 0)
            {
                double pCh4 = ch4 * p;
                // Lakes form where it is coldest (poles, basins): saturation is judged a few kelvin under the mean.
                double sat = Saturation.VapourPressureKPa(Volatile.CH4, Math.Max(1, t - PolarColdK));
                bool liquidWindow = t >= HydrocarbonFreezeK && t <= EthaneLakeMaxK;
                s.MethaneSaturated = liquidWindow && pCh4 >= MethaneLiquidMoleFraction * sat;
                // Lakes need Titan-like air (Table A A5, 20 kPa or more of N2); under thinner air saturated methane is frost
                // below its triple point (A15: "frost and ice plains") and vapour above it.
                bool lakes = s.MethaneSaturated && p >= AirTable.TitanMinKPa;
                ph[(int)Volatile.CH4] = lakes ? (t <= MethaneLakeMaxK ? Phase.Liquid : Phase.Gas)
                    : t < Saturation.TripleK(Volatile.CH4) && pCh4 >= sat ? Phase.Ice : Phase.Gas;
                // Ethane is a photolysis product that barely evaporates: it pools where methane lakes form.
                ph[(int)Volatile.C2H6] = lakes ? Phase.Liquid : t < Saturation.TripleK(Volatile.C2H6) ? Phase.Ice : Phase.Absent;
            }

            // NH3 only on ice-rich bodies, as ice (ammonia in the air is destroyed by UV, so its frost point is that of a
            // near-vacuum: the airless stability limit applies with air too, F18).
            if (s.IsIcy && s.Zone == FormationZone.IceRich && t < AmmoniaStableK) ph[(int)Volatile.NH3] = Phase.Ice;

            if (s.SulfurSupply)
            {
                double pSo2 = s.MixOf(Gas.SO2) * p;
                ph[(int)Volatile.SO2] = pSo2 > 0 && t < Saturation.SaturationK(Volatile.SO2, pSo2) ? Phase.Ice : Phase.Gas;
                ph[(int)Volatile.S] = SulfurPhase(s, t, p);
            }
        }

        private static Phase WaterPhase(PlanetState s, double t, double p)
        {
            if (s.Water == WaterInventory.Dry) return Phase.Absent;
            // Past the runaway limit (tested in insolation, §5.1) water outside a stored ocean is vapour, whatever the stored
            // temperature: water worlds go to steam (A11), and no ground ice, frost or snow cycle stays (§5.1, F18). A condensing
            // main gas decides first (Table A's collapse rows come before A11).
            bool runaway = (s.PastRunaway || s.TidalVenus) && s.Kind != BodyKind.Ocean && !s.MainGasCollapsed;
            if (s.Water == WaterInventory.Trace) return t < Saturation.TripleK(Volatile.H2O) && !runaway ? Phase.Ice : Phase.Gas;
            if (runaway) return t >= Saturation.CriticalK(Volatile.H2O) && p >= Saturation.CriticalPressureKPa(Volatile.H2O) ? Phase.Supercritical : Phase.Gas;
            if (t < Saturation.TripleK(Volatile.H2O)) return Phase.Ice;
            // Under a condensing main gas that gas is the one surface liquid (§5.2 rules 1 and 2, Table A A4 and A6), never
            // water: no second liquid, blue lakes or water rain (F15, F27). Collapse needs T below CO2's critical 304 K, so
            // this only reaches water at 273-304 K under 3.5-7.4 MPa of CO2. Up to CO2 hydrate's upper quadruple point
            // (about 283 K at 4.5 MPa) the water is held as clathrate hydrate, a solid; above it liquid water is denser than
            // the CO2 sea and lies beneath it, out of sight (absent from the surface).
            if (s.MainGasCollapsed) return t < CarbonDioxideHydrateMaxK ? Phase.Ice : Phase.Absent;
            if (t >= Saturation.CriticalK(Volatile.H2O) && p >= Saturation.CriticalPressureKPa(Volatile.H2O)) return Phase.Supercritical;
            // A stored Ocean-kind sea stays liquid for KSP, outside the open-water window too: past the runaway limit or the
            // boiling point it is the hot-wet compromise (§5.2 rule 3, A10: "the stored KSP ocean").
            if (s.Kind == BodyKind.Ocean) return Phase.Liquid;
            // Open water needs 3 kPa of air (Table A A3 holds only brine seeps under it).
            bool open = p >= OpenWaterMinKPa && t < Saturation.WaterBoilingK(p) && !s.PastRunaway && !s.TidalVenus &&
                        (s.Theme & SystemTheme.CarbonRich) == 0;
            // Painted water is never shown above about 340-350 K (A11).
            return open && t <= PaintedWaterMaxK ? Phase.Liquid : Phase.Gas;
        }

        /// <summary>
        /// Sulfur in air: solid deposits below its melting point; pools only where Table A shows them (A13: dry, above 400 K up
        /// to 700 K and below sulfur's boiling point, under 1 MPa); otherwise it stays in the air (gas), so a body never holds
        /// liquid sulfur beside water seas, on a steam world or under the thick air of A12 and A17 (F27, §5.1).
        /// </summary>
        private static Phase SulfurPhase(PlanetState s, double t, double p)
        {
            if (t < Saturation.TripleK(Volatile.S)) return Phase.Ice;
            bool pools = !s.HasWater && t > SulfurPoolMinK && t <= SulfurPoolMaxK && p < ThickAirKPa &&
                         t < Saturation.SaturationK(Volatile.S, Math.Max(p, 1e-9));
            return pools ? Phase.Liquid : Phase.Gas;
        }

        /// <summary>Airless bodies: the volatile-stability table and the Jeans-type retention rule (§5.2).</summary>
        private static void AirlessPhases(BodyInputs i, PlanetState s, Phase[] ph, double t)
        {
            // Water ice: stable below about 110 K, a sublimation lag to about 160 K, lost above (cold traps: Climate).
            if (s.Water != WaterInventory.Dry)
                ph[(int)Volatile.H2O] = t < WaterStableK ? Phase.Ice : t < WaterLostK ? Phase.Lag : Phase.Absent;
            if (s.Zone == FormationZone.IceRich && t < CarbonDioxideStableK) ph[(int)Volatile.CO2] = Phase.Ice;
            if (s.IsIcy && s.Zone == FormationZone.IceRich && t < AmmoniaStableK) ph[(int)Volatile.NH3] = Phase.Ice;

            double v2 = s.EscapeVelocityMs * s.EscapeVelocityMs;
            double lambdaN2 = v2 * 0.028 / (2 * Units.GasConstant * Math.Max(t, 1));
            double lambdaCh4 = v2 * 0.016 / (2 * Units.GasConstant * Math.Max(t, 1));
            double pN2 = Saturation.VapourPressureKPa(Volatile.N2, t), pCh4 = Saturation.VapourPressureKPa(Volatile.CH4, t);
            bool iceRich = s.Zone == FormationZone.IceRich;
            s.NitrogenRetained = iceRich && lambdaN2 >= NitrogenRetentionLambda && pN2 <= MaxRetainedPressureKPa;
            s.MethaneRetained = iceRich && lambdaCh4 >= MethaneRetentionLambda && pCh4 <= MaxRetainedPressureKPa;
            if (s.NitrogenRetained) ph[(int)Volatile.N2] = Phase.Ice;
            if (s.MethaneRetained) ph[(int)Volatile.CH4] = Phase.Ice;
            double eff = Math.Max(s.NitrogenRetained ? pN2 : 0, s.MethaneRetained ? pCh4 : 0);
            s.EffectiveVolatilePressurePa = eff * 1000;

            if (s.SulfurSupply)
            {
                if (t < SulfurDioxideFrostK) ph[(int)Volatile.SO2] = Phase.Ice;
                // In vacuum molten sulfur boils off: solid deposits only, and vent-fed ponds through the exemption (Dominant).
                ph[(int)Volatile.S] = t < Saturation.TripleK(Volatile.S) ? Phase.Ice : Phase.Gas;
            }
        }

        /// <summary>
        /// Liquid water below the melting point: brines, ammonia-water and ice-lidded seas on cold wet worlds (A7, and A3's
        /// brine seeps), from their eutectic up, inside the open-water window (below boiling, below the runaway, not a tidal
        /// Venus; a stored ocean keeps its sea), never under a condensing main gas or in a carbon-rich system.
        /// </summary>
        private static bool ColdLiquidWater(PlanetState s, Phase water)
        {
            double t = s.SurfaceTemperatureK;
            return s.HasAir && s.Water != WaterInventory.Dry && s.Water != WaterInventory.Trace && !s.MainGasCollapsed && water == Phase.Ice &&
                   t >= (s.Water == WaterInventory.IceRich ? AmmoniaWaterMinK : BrineMinK) &&
                   (s.Kind == BodyKind.Ocean || (t < Saturation.WaterBoilingK(s.PressureKPa) && !s.PastRunaway && !s.TidalVenus)) &&
                   (s.Theme & SystemTheme.CarbonRich) == 0;
        }

        /// <summary>
        /// The one dominant surface liquid (§5.2 rule 2): magma first, then the CO2 or N2 seas of a collapsed main gas (rule 1:
        /// the condensing gas decides, Table A A4 and A6), then water (brines and ammonia-water count as water), hydrocarbons,
        /// and sulfur. A collapse world never holds liquid water (its water is frozen, <see cref="WaterPhase"/>; no brines
        /// either), so F15 and F27 hold. Brines obey the open-water window too (§5.2 rule 3, F2): below the boiling point at
        /// the surface pressure, below the runaway limit, not a tidal Venus, so a body that Table A puts in A11 (steam) or A12
        /// (Venus-like) never holds liquid water; and never in a carbon-rich system (F26). A stored Ocean-kind sea under an ice
        /// lid stays (the KSP ocean, like the hot-wet compromise).
        /// <para>Sulfur is the surface liquid where Table A shows it: in air, the pools of A13 (<see cref="SulfurPhase"/>);
        /// without air and without effective volatile air (A1), the vent-fed ponds of a heat-pipe or magma body under the
        /// low-volatility-melt exemption (§5.2 rule 6). Everywhere else the vents' lava lakes and sulfur flows
        /// (<see cref="PlanetState.VentPonds"/>, SF-41) are volcanic features of the regime, not a surface liquid: the rows
        /// whose liquid is "none" (A2, A3, A9, A11, A12, A15, A16, A17) and the seas of A4, A6 and A7 stay as Table A has them.</para>
        /// </summary>
        private static void Dominant(BodyInputs i, PlanetState s, Phase[] ph, double t)
        {
            s.VentPonds = s.SulfurSupply && (s.Regime == TectonicRegime.HeatPipe || s.Regime == TectonicRegime.MagmaSurface);
            bool ventLiquid = s.VentPonds && !s.HasAir && s.EffectiveVolatilePressurePa < EffectiveAirThresholdPa;
            if (s.MeltDayShare > 0) s.Liquid = LiquidKind.Magma;
            else if (ph[(int)Volatile.CO2] == Phase.Liquid && s.MainGasCollapsed) s.Liquid = LiquidKind.CO2;
            else if (ph[(int)Volatile.N2] == Phase.Liquid && s.MainGasCollapsed) s.Liquid = LiquidKind.N2;
            else if (ph[(int)Volatile.H2O] == Phase.Liquid) s.Liquid = LiquidKind.Water;
            else if (ColdLiquidWater(s, ph[(int)Volatile.H2O]))
            {
                // Brines, ammonia-water and ice-lidded seas on cold wet worlds (A7, and A3's brine seeps).
                s.Liquid = LiquidKind.Water;
                s.LiquidIsBrine = true;
            }
            else if (ph[(int)Volatile.CH4] == Phase.Liquid || ph[(int)Volatile.C2H6] == Phase.Liquid) s.Liquid = LiquidKind.Hydrocarbon;
            else if (ventLiquid || ph[(int)Volatile.S] == Phase.Liquid) s.Liquid = LiquidKind.Sulfur;
            else s.Liquid = LiquidKind.None;
        }
    }
}
