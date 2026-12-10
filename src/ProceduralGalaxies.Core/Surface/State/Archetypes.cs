using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.Surface.State
{
    /// <summary>
    /// PS-27 (research 30 §4.13): the archetype classifier, a soft prior only. Each archetype among SF-143 to SF-168 scores
    /// how well the body meets its "Needs" line, from 0 to 1, with linear margins on continuous needs, so hybrids and
    /// in-between bodies get several weights. The best three with weight 0.25 or more are kept, best first (ties by SF
    /// number). Bodies far from every archetype are ordinary bodies of their regime. Palettes, ground sets, props and
    /// signatures are never decided here: features read these weights only to shift their own.
    /// </summary>
    public static class Archetypes
    {
        /// <summary>Weights below this are dropped.</summary>
        public const double MinWeight = 0.25;
        /// <summary>
        /// Weight of the regime base classes (dead-lid rock, Callisto-like dead ice): kept, but ranked under any specific
        /// archetype the body also fits (Pluto is Pluto-like first, Mercury a hot bare rock first).
        /// </summary>
        public const double BaseClassWeight = 0.5;
        /// <summary>At most this many archetypes per body.</summary>
        public const int MaxKept = 3;
        /// <summary>Iron worlds: core mass fraction at or above this (about 3-5 % of inner rocky planets; taste).</summary>
        public const double IronWorldCoreFraction = 0.66;
        /// <summary>Venus-like worlds: insolation of about 1.1-25 Earth's (SF-153, design), with this margin.</summary>
        public const double VenusMinInsolation = 1.1, VenusMaxInsolation = 25, VenusInsolationMargin = 0.5;
        /// <summary>Io-like worlds: q_tide above about 1 W/m² (SF-158), weight falling to 0 over this margin below it.</summary>
        public const double IoMinTideWm2 = 1, IoTideMarginWm2 = 0.5;

        /// <summary>
        /// Named-analogue archetypes, each capped at 10 % of solid bodies (§4.13). The dead-lid and dead-ice recipes (SF-163,
        /// SF-160) are regime defaults with their own variety plan and are not capped.
        /// </summary>
        public static readonly Archetype[] NamedAnalogues =
        {
            Archetype.VenusLike, Archetype.MarsLike, Archetype.TitanLike, Archetype.IoLike, Archetype.ActiveShell,
            Archetype.TritonLike, Archetype.PlutoLike,
        };

        /// <summary>Every archetype the classifier scores, in SF order.</summary>
        public static readonly Archetype[] All =
        {
            Archetype.Eyeball, Archetype.Terminator, Archetype.GlobalOcean, Archetype.Desert, Archetype.HotBareRock, Archetype.LavaWorld,
            Archetype.MagmaOcean, Archetype.IronWorld, Archetype.CarbonWorld, Archetype.VenusLike, Archetype.MarsLike, Archetype.TitanLike,
            Archetype.NitrogenCollapse, Archetype.CO2Collapse, Archetype.IoLike, Archetype.ActiveShell, Archetype.CallistoLike,
            Archetype.TritonLike, Archetype.PlutoLike, Archetype.DeadLidRock, Archetype.AbioticOxygen, Archetype.BinaryPartner,
        };

        /// <summary>The weight of <paramref name="a"/> for <paramref name="s"/>, 0 to 1.</summary>
        public static double Weight(Archetype a, PlanetState s)
        {
            if (!s.HasSolidSurface) return 0;
            bool rocky = s.Kind == BodyKind.Rocky || s.Kind == BodyKind.Lava || s.Kind == BodyKind.Ocean || s.Kind == BodyKind.Moon;
            bool planet = !s.IsMoon;
            double t = s.SurfaceTemperatureK;
            switch (a)
            {
                case Archetype.Eyeball:
                    // A star lock plus water in the habitable zone, and a climate that freezes the night side (cold or weak
                    // greenhouse). The open-water disc needs a wet Table A row (A7 or A8): never a collapse, steam, Venus-like
                    // or hot-wet world (F15), nor tenuous air without open water (A3).
                    return s.Lock == LockKind.Star && (s.Kind == BodyKind.Ocean || (s.Kind == BodyKind.Rocky && s.Water == WaterInventory.Wet)) &&
                           (s.AirRow == AirRow.A7 || s.AirRow == AirRow.A8) && !s.PastRunaway && !s.TidalVenus
                        ? Band(t, 0, 280, 20) : 0;
                case Archetype.Terminator:
                    return s.Lock == LockKind.Star && s.Kind == BodyKind.Rocky && s.HasAir && !s.HasWater ? Band(t, 200, 400, 50) : 0;
                case Archetype.GlobalOcean:
                    return s.Kind == BodyKind.Ocean ? Band(s.WaterToBasinRatio, 1, double.MaxValue, 0.4) : 0;
                case Archetype.Desert:
                    return s.Kind == BodyKind.Rocky && s.HasAir && s.Liquid == LiquidKind.None && s.Water != WaterInventory.Wet ? Band(t, 220, 400, 40) : 0;
                case Archetype.HotBareRock:
                    return rocky && !s.HasAir && s.MeltDayShare <= 0 ? Band(s.EquilibriumTempK, 400, double.MaxValue, 80) : 0;
                case Archetype.LavaWorld:
                    return s.Kind == BodyKind.Lava || (s.MeltDayShare > 0 && s.MeltDayShare < 0.5) ? 1 : 0;
                case Archetype.MagmaOcean:
                    return s.MeltDayShare >= 0.5 ? 1 : 0;
                case Archetype.IronWorld:
                    return planet && s.Zone == FormationZone.Inner && (s.Kind == BodyKind.Rocky || s.Kind == BodyKind.Lava)
                        ? Band(s.CoreMassFraction, IronWorldCoreFraction, 1, 0.04) : 0;
                case Archetype.CarbonWorld:
                    return rocky && (s.Theme & SystemTheme.CarbonRich) != 0 ? 1 : 0;
                case Archetype.VenusLike:
                    // The SF-131 gate (Table A A12) and insolation of about 1.1-25 Earth's (SF-153, design).
                    return s.AirRow == AirRow.A12 ? Band(s.InsolationEarth, VenusMinInsolation, VenusMaxInsolation, VenusInsolationMargin) : 0;
                case Archetype.MarsLike:
                    return rocky && s.HasAir ? Band(s.PressureKPa, 0, 1, 2) * Band(s.EquilibriumTempK, 180, 250, 20) : 0;
                case Archetype.TitanLike:
                    return s.IsIcy && s.AirRow == AirRow.A5 ? Band(s.PressureKPa, 50, double.MaxValue, 30) : 0;
                case Archetype.NitrogenCollapse:
                    return s.AirRow == AirRow.A4 ? 1 : 0;
                case Archetype.CO2Collapse:
                    return s.AirRow == AirRow.A6 ? 1 : 0;
                case Archetype.IoLike:
                    // A heat-pipe body driven by tides of about 1 W/m² or more (SF-158); a young planet in its radiogenic
                    // heat-pipe phase is a heat-pipe world, not an Io.
                    return s.Regime == TectonicRegime.HeatPipe ? Band(s.TidalFluxWm2, IoMinTideWm2, double.MaxValue, IoTideMarginWm2) : 0;
                case Archetype.ActiveShell:
                    return s.Regime == TectonicRegime.IceShellTidal ? 1 : 0;
                case Archetype.CallistoLike:
                    return s.Regime == TectonicRegime.DeadIce ? BaseClassWeight : 0;
                case Archetype.TritonLike:
                    return s.IsIcy && s.NitrogenRetained && s.EffectiveVolatilePressurePa >= Volatiles.EffectiveAirThresholdPa
                        ? (s.IsMoon ? 1 : 0.6) * Band(s.EquilibriumTempK, 0, 50, 5) : 0;
                case Archetype.PlutoLike:
                    return s.NitrogenRetained ? (s.IsMoon ? 0.6 : 1) * Band(s.EquilibriumTempK, 0, 50, 5) : 0;
                case Archetype.DeadLidRock:
                    return s.Regime == TectonicRegime.DeadLid ? BaseClassWeight : 0;
                case Archetype.AbioticOxygen:
                    return s.AbioticOxygen ? 1 : 0;
                case Archetype.BinaryPartner:
                    return s.PartnerLocked ? 1 : 0;
                default:
                    return 0;
            }
        }

        /// <summary>1 inside [lo, hi], falling linearly to 0 over <paramref name="margin"/> outside.</summary>
        public static double Band(double x, double lo, double hi, double margin)
        {
            if (x >= lo && x <= hi) return 1;
            double d = x < lo ? lo - x : x - hi;
            return margin <= 0 ? 0 : DetMath.Clamp(1 - d / margin, 0, 1);
        }

        internal static void Compute(PlanetState s)
        {
            var kept = new List<KeyValuePair<Archetype, double>>(4);
            foreach (Archetype a in All)
            {
                double w = Weight(a, s);
                if (w < MinWeight) continue;
                // Insertion by weight (descending), ties keep SF order: deterministic, no sort-stability question.
                int at = kept.Count;
                while (at > 0 && kept[at - 1].Value < w) at--;
                kept.Insert(at, new KeyValuePair<Archetype, double>(a, w));
            }
            int n = Math.Min(MaxKept, kept.Count);
            var names = new Archetype[n];
            var weights = new double[n];
            for (int k = 0; k < n; k++)
            {
                names[k] = kept[k].Key;
                weights[k] = kept[k].Value;
            }
            s.Archetypes = names;
            s.ArchetypeWeights = weights;
        }
    }
}
