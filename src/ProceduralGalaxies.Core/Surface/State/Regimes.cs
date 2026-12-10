using System;
using ProceduralGalaxies.Core.Astro;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.Surface.State
{
    /// <summary>
    /// PS-09 to PS-11 and PS-24 (research 30 §3.3): the tectonic regime, a past regime one step hotter, resurfacing ages and
    /// age units, and the ocean under an ice shell. "Dead" is decided by heat flow, never by size, and thresholds and draws
    /// are the research's values or taste inside its ranges, measured on the wave-0 census
    /// (<c>GoldenCheck --state-census</c>). Two shares fall outside §3.3's suggested bands with the research's own rules
    /// and are left to the owner (SQ1), with the census lines that measure them: the dead-lid share
    /// (<see cref="DeadLidFlowWm2"/>) and, near its floor, the mobile-lid share (<see cref="WetMobileChance"/>).
    /// </summary>
    internal static class Regimes
    {
        /// <summary>Silicate solidus for the melt rule, K (research: about 1,250-1,400 K).</summary>
        public const double SolidusK = 1300;
        /// <summary>Above this total flow a rocky body is a heat-pipe world, W/m² (research: about 1).</summary>
        public const double HeatPipeFlowWm2 = 1.0;
        /// <summary>Tidal flow that flexes an ice shell over an ocean daily, W/m² (research: 0.01-0.02; Enceladus level).</summary>
        public const double IceTidalFlowWm2 = 0.015;
        /// <summary>Total flow that keeps a large ice shell convecting today, W/m² (taste, tuned on the census).</summary>
        public const double IceConvectiveFlowWm2 = 0.05;
        /// <summary>Early flow (at 0.5 Gyr) that made an ice shell convect in the past (PS-10; Ganymede yes, Callisto no).</summary>
        public const double PastConvectiveFlowWm2 = 0.028;
        /// <summary>
        /// Below this total flow a rocky body is a dead lid, W/m² (research 30 §3.3: q &lt; ~0.02-0.03, at or below present Mars
        /// and the Moon, at any size; "dead" is decided by heat flow, never by size). Mars's inputs sit just above it.
        /// <para>
        /// Owner decision (SQ1, SQ5): with this rule the dead-lid share is about 35 % of solid bodies (33.5 % mapped), below the
        /// 40-60 % suggested in §3.3 and accepted in SQ5, and no documented knob closes the gap (the threshold's own 0.02-0.03
        /// band spans about 31-36 %; the secular-cooling law's age exponent at 1-2 moves it by under 1 point and breaks the
        /// ice-shell share, its radius exponent at 3 by about 2 points; the draws act only above the threshold). The census
        /// line <c>owner.target.DL</c> reports it, and <c>owner.deadLid.gravityScaledOption</c> measures the alternative an
        /// earlier round used: a threshold rising with gravity for dry bodies above Mars gravity
        /// (<see cref="GravityScaledDeadLidFlow"/>, about 41 %), which breaks "at any size" (about 0.078 W/m² at Earth
        /// gravity, more than some active planets carry) and makes Venus-like inputs dead lids, and so A17 rather than A12,
        /// for about a third of their composition draws.
        /// </para>
        /// </summary>
        public const double DeadLidFlowWm2 = 0.027;
        /// <summary>The owner's alternative (<see cref="GravityScaledDeadLidFlow"/>): the base threshold applies up to Mars gravity, m/s².</summary>
        public const double DeadLidReferenceGravityMs2 = 3.73;
        /// <summary>The owner's alternative: power of the gravity ratio (measured by the census only; 0 is the research's rule).</summary>
        public const double DeadLidGravityExponent = 1.1;
        /// <summary>
        /// Young planets in their heat-pipe phase: below this age, Gyr, a rocky body with at least
        /// <see cref="YoungHeatPipeFlowWm2"/> is a heat-pipe world (Moore and Webb 2013 [T3]: heat pipes are the first stage
        /// of terrestrial planets; research notes: young planets shift one step toward heat-pipe).
        /// </summary>
        public const double YoungHeatPipeAgeGyr = 1.0;
        /// <summary>Flow above which a young rocky body is in its heat-pipe phase, W/m² (taste, tuned on the census).</summary>
        public const double YoungHeatPipeFlowWm2 = 0.3;
        /// <summary>Above this surface temperature the draw is {EP, SQ, SL} (research: about 500 K).</summary>
        public const double HotSurfaceK = 500;
        /// <summary>Chance the past regime is one step hotter (PS-10, taste).</summary>
        public const double PastHotterChance = 0.55;
        /// <summary>The "early" epoch for the past regime, Gyr after formation.</summary>
        public const double EarlyAgeGyr = 0.5;

        /// <summary>
        /// The wet draw's chance of plates (research 30 §3.3: p_m about 0.6, × <see cref="SuperEarthMobileFactor"/> above
        /// <see cref="SuperEarthMassEarth"/>). Only bodies with water at work at the surface take the wet draw
        /// (<see cref="PlanetState.PlateWater"/>), so the mobile-lid share (about 2.0 % of solid bodies, 2.1 % mapped) sits at
        /// the floor of §3.3's 2-6 %: an owner decision (SQ1). The research's p_m and dry draw are kept; the census line
        /// <c>owner.target.ML</c> reports it with the part the dry draw's 1 % adds.
        /// </summary>
        public const double WetMobileChance = 0.6;
        public const double SuperEarthMassEarth = 5, SuperEarthMobileFactor = 0.6;

        // Draws in the overlap (research 30 §3.3; bistability licenses them [T4]), the research's values. Cumulative order as
        // listed.
        private static readonly (TectonicRegime Regime, double P)[] HotDraw =
            { (TectonicRegime.Episodic, 0.40), (TectonicRegime.Squishy, 0.35), (TectonicRegime.StagnantLid, 0.25) };
        private static readonly (TectonicRegime Regime, double P)[] DryDraw =
        {
            (TectonicRegime.StagnantLid, 0.70), (TectonicRegime.Sluggish, 0.12), (TectonicRegime.Squishy, 0.10),
            (TectonicRegime.Episodic, 0.07), (TectonicRegime.MobileLid, 0.01),
        };

        public static void Compute(BodyInputs i, PlanetState s)
        {
            if (!i.Body.HasSolidSurface) return;
            StateRolls r = i.Rolls;

            s.MeltDayShare = MeltShare(s);
            // PS-24 first: whether an ocean sits under the shell decides IA-tidal.
            if (s.IsIcy)
            {
                s.SubsurfaceOcean = s.TidalBranch == TidalBranch.OceanShell || IceShell.OceanExists(s, s.HeatFlowWm2);
                double layer = IceShell.WaterLayerM(s);
                s.ShellThicknessKm = (s.SubsurfaceOcean ? Math.Min(IceShell.ConductiveShellM(s, s.HeatFlowWm2), layer) : layer) / 1000;
            }

            s.PlateWater = Volatiles.PlateWater(s);
            s.Regime = Present(i, s, r.Regime);
            s.PastRegime = r.PastRegime < PastHotterChance ? Hotter(i, s, s.Regime, r.PastKind) : s.Regime;
            AgeUnits(i, s, r);
        }

        /// <summary>Share of the day side above the solidus: airless T(θ) = √2 T_eq cos^¼ θ; with air the surface temperature.</summary>
        public static double MeltShare(PlanetState s)
        {
            if (s.HasAir) return s.SurfaceTemperatureK >= SolidusK ? 1 : 0;
            double sub = 1.4142135623730951 * s.EquilibriumTempK;
            if (sub <= SolidusK) return 0;
            double c = SolidusK / sub;
            return DetMath.Clamp(1 - c * c * c * c, 0, 1);
        }

        private static TectonicRegime Present(BodyInputs i, PlanetState s, double roll)
        {
            double q = s.HeatFlowWm2;
            if (s.MeltDayShare >= 0.5) return TectonicRegime.MagmaSurface;
            if (s.IsIcy)
            {
                // Icy kinds never take the rock heat-pipe look: an extreme tidal flow means a thin, flexed shell.
                if (s.TidalFluxWm2 >= IceTidalFlowWm2 && s.SubsurfaceOcean) return TectonicRegime.IceShellTidal;
                if (q >= IceConvectiveFlowWm2) return TectonicRegime.IceShellConvective;
                return TectonicRegime.DeadIce;
            }
            if (q > HeatPipeFlowWm2) return TectonicRegime.HeatPipe;
            if (q >= YoungHeatPipeFlowWm2 && i.System.AgeGyr < YoungHeatPipeAgeGyr) return TectonicRegime.HeatPipe;
            if (q < DeadLidFlowWm2) return TectonicRegime.DeadLid;
            if (s.SurfaceTemperatureK > HotSurfaceK) return Pick(HotDraw, roll);
            if (s.PlateWater)
            {
                // Water at work at the surface (open water or an ice-lidded sea, Volatiles.PlateWater) is the strongest single
                // predictor of plates [T7][T13]; less likely above 5 Earth masses. A drawn inventory under tenuous air, on a
                // steam world or under a collapsing main gas is not: those bodies take the dry draw (Mars stays SL or DL).
                double pm = WetMobileChance * (s.MassEarth > SuperEarthMassEarth ? SuperEarthMobileFactor : 1);
                if (roll < pm) return TectonicRegime.MobileLid;
                double rest = (roll - pm) / (1 - pm);
                return rest < 0.5 ? TectonicRegime.StagnantLid : rest < 0.8 ? TectonicRegime.Squishy : TectonicRegime.Episodic;
            }
            return Pick(DryDraw, roll);
        }

        /// <summary>
        /// The owner's alternative to <see cref="DeadLidFlowWm2"/>, measured by the census only (no regime reads it): the base
        /// value for bodies with water at work and at or under Mars gravity; for dry bodies on stronger gravity it rises as
        /// (g / g_ref)^<see cref="DeadLidGravityExponent"/> (pressure grows faster with depth, so melt needs a thinner lid to
        /// reach the surface; Kite, Manga and Gaidos 2009; Noack et al. 2017; Dorn et al. 2018).
        /// </summary>
        public static double GravityScaledDeadLidFlow(PlanetState s) =>
            s.PlateWater || s.GravityMs2 <= DeadLidReferenceGravityMs2 ? DeadLidFlowWm2
                : DeadLidFlowWm2 * DetMath.Pow(s.GravityMs2 / DeadLidReferenceGravityMs2, DeadLidGravityExponent);

        private static TectonicRegime Pick((TectonicRegime Regime, double P)[] table, double roll)
        {
            double acc = 0;
            foreach (var (regime, p) in table)
            {
                acc += p;
                if (roll < acc) return regime;
            }
            return table[table.Length - 1].Regime;
        }

        /// <summary>
        /// PS-10: one step hotter, where the body's early heat allowed it. The step to plates (fossil ocean floors and sutures,
        /// §5.6) needs water then: a body that was never wet (<see cref="PlanetState.PastWet"/>) takes the sluggish lid instead.
        /// </summary>
        private static TectonicRegime Hotter(BodyInputs i, PlanetState s, TectonicRegime now, double kindRoll)
        {
            double early = EarlyFlow(i, s);
            bool pastWater = s.PastWet || s.PlateWater;
            switch (now)
            {
                case TectonicRegime.DeadLid: return early >= DeadLidFlowWm2 ? TectonicRegime.StagnantLid : now;
                case TectonicRegime.StagnantLid:
                    return kindRoll < 0.4 ? TectonicRegime.Squishy : kindRoll < 0.7 ? TectonicRegime.Episodic
                        : kindRoll < 0.9 || !pastWater ? TectonicRegime.Sluggish : TectonicRegime.MobileLid;
                case TectonicRegime.Sluggish: return pastWater ? TectonicRegime.MobileLid : now;
                case TectonicRegime.Squishy: return TectonicRegime.Episodic;
                case TectonicRegime.DeadIce: return early >= PastConvectiveFlowWm2 ? TectonicRegime.IceShellConvective : now;
                default: return now;
            }
        }

        /// <summary>Heat flow at <see cref="EarlyAgeGyr"/> (or now, for younger systems): radiogenic and secular, plus today's tides.</summary>
        private static double EarlyFlow(BodyInputs i, PlanetState s)
        {
            double t = Math.Min(Math.Max(i.System.AgeGyr, 0.01), EarlyAgeGyr);
            double rEarth = i.Body.RadiusM / Units.EarthRadius;
            double metal = DetMath.Pow10(0.5 * DetMath.Clamp(i.System.MetallicityFeH, -2.5, 0.6));
            return HeatAndTides.RadiogenicFlux(s.MassEarth, rEarth, s.SilicateFraction, t, metal) + HeatAndTides.SecularFlux(rEarth, s.WaterFraction, t) +
                   s.TidalFluxWm2 + s.PartnerTidalFluxWm2;
        }

        /// <summary>
        /// PS-11: the global resurfacing age by regime (mobile-lid ocean floor 0.1-0.2 Gyr, heat-pipe under 1 Myr, episodic
        /// 0.3-0.8 Gyr, dead lids the system age), then 2-5 age units, oldest first, with their resurfacing types and shares.
        /// </summary>
        private static void AgeUnits(BodyInputs i, PlanetState s, StateRolls r)
        {
            double system = Math.Max(i.System.AgeGyr, 0.01);
            double u = r.GlobalAge;
            double global = s.Regime switch
            {
                TectonicRegime.MagmaSurface => 0,
                TectonicRegime.HeatPipe => DetMath.Pow10(-4 + u),
                TectonicRegime.MobileLid => 0.1 + 0.1 * u,
                TectonicRegime.Episodic => 0.3 + 0.5 * u,
                TectonicRegime.Squishy => 0.2 + 0.8 * u,
                TectonicRegime.Sluggish => 0.5 + 1.0 * u,
                TectonicRegime.StagnantLid => 0.5 + 2.5 * u,
                TectonicRegime.IceShellTidal => 0.02 + 0.18 * u,
                TectonicRegime.IceShellConvective => 0.5 + 1.5 * u,
                _ => system,
            };
            global = Math.Min(global, system);
            s.ResurfacingAgeGyr = global;

            int n = 2 + Math.Min(3, (int)(r.UnitCount * 4));
            var ages = new double[n];
            var types = new ResurfacingType[n];
            var shares = new double[n];
            bool oldCrust = s.Regime != TectonicRegime.MagmaSurface && s.Regime != TectonicRegime.HeatPipe && s.Regime != TectonicRegime.Episodic &&
                            s.Regime != TectonicRegime.IceShellTidal;
            bool wetAir = s.HasAir && (s.Water == WaterInventory.Wet || s.PastWet);
            double total = 0;
            for (int k = 0; k < n; k++)
            {
                double ua = r.UnitAge[k];
                if (k == 0) ages[k] = oldCrust ? system : global;
                else if (s.Regime == TectonicRegime.DeadLid || s.Regime == TectonicRegime.DeadIce)
                    ages[k] = system * (0.3 + 0.65 * ua);                       // maria and palimpsests: younger than the highlands
                else
                    ages[k] = global <= 0 ? 0 : global * DetMath.Pow(system / global, ua * (oldCrust ? 1 : 0.2));
                types[k] = TypeOf(s.Regime, s.PastRegime, k, wetAir);
                shares[k] = (0.2 + r.UnitShare[k]) * (k == 0 && (s.Regime == TectonicRegime.DeadLid || s.Regime == TectonicRegime.DeadIce) ? 3 : 1);
                total += shares[k];
            }
            for (int k = 0; k < n; k++) shares[k] /= total;
            // Oldest first (stable: insertion sort keeps equal ages in unit order).
            for (int a = 1; a < n; a++)
                for (int b = a; b > 0 && ages[b] > ages[b - 1]; b--)
                {
                    (ages[b], ages[b - 1]) = (ages[b - 1], ages[b]);
                    (types[b], types[b - 1]) = (types[b - 1], types[b]);
                    (shares[b], shares[b - 1]) = (shares[b - 1], shares[b]);
                }
            s.UnitAgesGyr = ages;
            s.UnitTypes = types;
            s.UnitShares = shares;
        }

        private static ResurfacingType TypeOf(TectonicRegime regime, TectonicRegime past, int k, bool wetAir)
        {
            if (k == 2 && wetAir) return ResurfacingType.Sedimentary;
            switch (regime)
            {
                case TectonicRegime.MagmaSurface: return ResurfacingType.Molten;
                case TectonicRegime.HeatPipe: return k == 0 ? ResurfacingType.Molten : ResurfacingType.Volcanic;
                case TectonicRegime.MobileLid: return k == 1 ? ResurfacingType.Volcanic : ResurfacingType.Tectonic;
                case TectonicRegime.Episodic:
                case TectonicRegime.Squishy:
                case TectonicRegime.Sluggish: return k % 2 == 0 ? ResurfacingType.Volcanic : ResurfacingType.Tectonic;
                case TectonicRegime.StagnantLid: return k == 0 ? ResurfacingType.Impact : k % 2 == 1 ? ResurfacingType.Volcanic : ResurfacingType.Tectonic;
                case TectonicRegime.DeadLid: return k == 0 || past == TectonicRegime.DeadLid ? ResurfacingType.Impact : ResurfacingType.Volcanic;
                case TectonicRegime.IceShellTidal: return k % 2 == 0 ? ResurfacingType.Tectonic : ResurfacingType.Cryovolcanic;
                case TectonicRegime.IceShellConvective: return k == 0 ? ResurfacingType.Impact : k % 2 == 1 ? ResurfacingType.Tectonic : ResurfacingType.Cryovolcanic;
                case TectonicRegime.DeadIce:
                    return k == 0 || past == TectonicRegime.DeadIce ? ResurfacingType.Impact : k % 2 == 1 ? ResurfacingType.Tectonic : ResurfacingType.Cryovolcanic;
                default: return ResurfacingType.Impact;
            }
        }
    }

    /// <summary>PS-24: the ice shell and the ocean beneath it (icy kinds only).</summary>
    internal static class IceShell
    {
        /// <summary>Thermal conductivity of cold ice, W/m/K.</summary>
        public const double Conductivity = 3.0;
        /// <summary>Smallest body that keeps an ocean, km (taste: Enceladus-sized bodies do, by tides).</summary>
        public const double MinOceanRadiusKm = 200;

        /// <summary>Base of the shell: water's melting point, lowered by ammonia beyond twice the frost line.</summary>
        public static double MeltK(PlanetState s) => s.FrostLineRatio >= 2 ? 250 : 273;

        /// <summary>Depth of the water layer, m, from the water mass fraction and bulk density.</summary>
        public static double WaterLayerM(PlanetState s)
        {
            double volume = DetMath.Clamp(s.WaterFraction * s.DensityKgM3 / 1000, 0, 0.95);
            return s.RadiusKm * 1000 * (1 - DetMath.Cbrt(1 - volume));
        }

        /// <summary>Conductive shell thickness k ΔT / q, m (the shell thins as heat rises).</summary>
        public static double ConductiveShellM(PlanetState s, double flowWm2)
        {
            double dT = Math.Max(MeltK(s) - s.SurfaceTemperatureK, 1);
            return flowWm2 <= 0 ? double.MaxValue : Conductivity * dT / flowWm2;
        }

        /// <summary>An ocean exists when heat thins the shell inside the water layer and the body is large enough.</summary>
        public static bool OceanExists(PlanetState s, double flowWm2) =>
            s.IsIcy && s.RadiusKm >= MinOceanRadiusKm && ConductiveShellM(s, flowWm2) < 0.8 * WaterLayerM(s);
    }
}
