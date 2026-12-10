using System;
using ProceduralGalaxies.Core.Astro;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.Surface.State
{
    /// <summary>
    /// PS-09 to PS-11 and PS-24 (research 30 §3.3): the tectonic regime, a past regime one step hotter, resurfacing ages and
    /// age units, and the ocean under an ice shell. "Dead" is decided by heat flow, and thresholds are taste inside the
    /// research's ranges, tuned on the wave-0 census (<c>GoldenCheck --state-census</c>), with one exception left to the
    /// owner: the dead-lid threshold of dry bodies above Mars gravity rises with gravity (<see cref="DeadLidFlow"/>), against
    /// the research's "at any size".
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
        /// Below this total flow a rocky body is a dead lid, W/m² (research: 0.02-0.03, at or below present Mars and the Moon, at
        /// any size). Wet bodies and bodies at or under Mars gravity use it as it stands; dry bodies on stronger gravity use the
        /// gravity-scaled <see cref="DeadLidFlow"/> (an owner decision).
        /// </summary>
        public const double DeadLidFlowWm2 = 0.027;
        /// <summary>
        /// Surface gravity up to which <see cref="DeadLidFlowWm2"/> applies, m/s² (Mars). On stronger gravity the threshold of a
        /// dry body rises as (g / g_ref)^<see cref="DeadLidGravityExponent"/>: pressure grows faster with depth, so melt needs a
        /// thinner lid (a higher flow) to reach the surface, and stagnant-lid volcanism ends sooner on bigger planets (Kite,
        /// Manga and Gaidos 2009; Noack et al. 2017; Dorn et al. 2018). Bodies at or under Mars gravity keep the base value. Wet
        /// bodies keep it at any gravity: water weakens the lid and lowers the solidus, and melt production under plates is
        /// insensitive to mass (Kite, Manga and Gaidos 2009).
        /// <para>
        /// This is a deviation from research 30 §3.3, not taste inside its range: the research puts the dead lid at
        /// q &lt; ~0.02-0.03 W/m² "at any size", while this threshold is about 0.078 W/m² at Earth gravity, 0.107 at 13 m/s² and
        /// 0.17 at 20 m/s², so some dead lids carry more heat than Earth (0.087). It is kept for the owner's review of the
        /// census (SQ1): with the research's size-free 0.027 W/m² the dead-lid share is about 35 % of solid bodies (33.5 %
        /// mapped), below the 40-60 % target of §3.3 and SQ5, and no documented taste knob closes the gap (the secular-cooling
        /// law's age exponent at 1-2 moves it by under 1 point and breaks the ice-shell cap, its radius exponent at 3 by about
        /// 2 points; the threshold's own 0.02-0.03 band spans 31-36 %; the draws act only above the threshold). The census
        /// reports both readings (<c>owner.target.DL.sizeFree</c>, <c>owner.deadLid.byGravity</c>,
        /// <c>owner.deadLid.q&gt;=0.03</c>). An exponent of 0 gives the research's rule. Mars stays active either way.
        /// </para>
        /// </summary>
        public const double DeadLidReferenceGravityMs2 = 3.73;
        /// <summary>
        /// Power of the gravity ratio in the dead-lid threshold (owner decision, see <see cref="DeadLidReferenceGravityMs2"/>;
        /// 0 is the research's size-free rule; at most about 1.15 keeps Venus active).
        /// </summary>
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

        // Draws in the overlap (research 30 §3.3; bistability licenses them [T4]). Cumulative order as listed. The dry draw
        // is the research's {0.70, 0.12, 0.10, 0.07, 0.01} moved 0.06 toward the stagnant lid on the wave-0 census: with
        // icy bodies 37 % of solid bodies, the rock rows' lower bounds (DL 40, SL 10, ML 2, EP+SQ+SG 5, HP 1) sum to 58 % of
        // the 63 % left, so the slack is shared out instead of all going to the other active lids.
        private static readonly (TectonicRegime Regime, double P)[] HotDraw =
            { (TectonicRegime.Episodic, 0.40), (TectonicRegime.Squishy, 0.35), (TectonicRegime.StagnantLid, 0.25) };
        private static readonly (TectonicRegime Regime, double P)[] DryDraw =
        {
            (TectonicRegime.StagnantLid, 0.76), (TectonicRegime.Sluggish, 0.10), (TectonicRegime.Squishy, 0.08),
            (TectonicRegime.Episodic, 0.05), (TectonicRegime.MobileLid, 0.01),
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
            if (q < DeadLidFlow(s)) return TectonicRegime.DeadLid;
            if (s.SurfaceTemperatureK > HotSurfaceK) return Pick(HotDraw, roll);
            if (s.Water == WaterInventory.Wet)
            {
                // Water is the strongest single predictor of plates [T7][T13]; less likely above 5 Earth masses.
                double pm = 0.6 * (s.MassEarth > 5 ? 0.6 : 1);
                if (roll < pm) return TectonicRegime.MobileLid;
                double rest = (roll - pm) / (1 - pm);
                return rest < 0.5 ? TectonicRegime.StagnantLid : rest < 0.8 ? TectonicRegime.Squishy : TectonicRegime.Episodic;
            }
            return Pick(DryDraw, roll);
        }

        /// <summary>
        /// The flow below which this body's volcanism has ended (a dead lid), W/m²: <see cref="DeadLidFlowWm2"/> for wet bodies
        /// and at or under Mars gravity, higher for dry bodies on stronger gravity (the owner decision described at
        /// <see cref="DeadLidReferenceGravityMs2"/>).
        /// </summary>
        public static double DeadLidFlow(PlanetState s) =>
            s.Water == WaterInventory.Wet || s.GravityMs2 <= DeadLidReferenceGravityMs2 ? DeadLidFlowWm2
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

        /// <summary>PS-10: one step hotter, where the body's early heat allowed it.</summary>
        private static TectonicRegime Hotter(BodyInputs i, PlanetState s, TectonicRegime now, double kindRoll)
        {
            double early = EarlyFlow(i, s);
            switch (now)
            {
                case TectonicRegime.DeadLid: return early >= DeadLidFlow(s) ? TectonicRegime.StagnantLid : now;
                case TectonicRegime.StagnantLid:
                    return kindRoll < 0.4 ? TectonicRegime.Squishy : kindRoll < 0.7 ? TectonicRegime.Episodic
                        : kindRoll < 0.9 ? TectonicRegime.Sluggish : TectonicRegime.MobileLid;
                case TectonicRegime.Sluggish: return TectonicRegime.MobileLid;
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
