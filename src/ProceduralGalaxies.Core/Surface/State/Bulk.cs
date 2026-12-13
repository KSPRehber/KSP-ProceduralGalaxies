using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Astro;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.Surface.State
{
    /// <summary>Facts shared by every body of one system (computed once by <see cref="SystemState"/>).</summary>
    internal sealed class SystemFacts
    {
        /// <summary>Mass the planets orbit: the primary plus a contact companion, kg and solar masses.</summary>
        public double HostMassKg;
        public double HostMassSolar;
        /// <summary>Light the planets get: the primary plus a contact companion, solar.</summary>
        public double HostLuminositySolar;
        public double HostTemperatureK;
        /// <summary>Zero-age frost line, AU (PS-03).</summary>
        public double ZeroAgeFrostLineAu;
        /// <summary>An orbiting companion's luminosity (solar), distance (AU) and temperature; 0 without one.</summary>
        public double CompanionLuminositySolar;
        public double CompanionDistanceAu;
        public double CompanionTemperatureK;
        /// <summary>PS-28: the system C/O ratio and themes.</summary>
        public double CarbonToOxygen;
        public SystemTheme Theme;
        /// <summary>PS-23.</summary>
        public bool HostActive;
        public double FlareIndex;
    }

    /// <summary>What one body's state is computed from: its generated data, its parent's state and its siblings.</summary>
    internal sealed class BodyInputs
    {
        public BodyInputs(StarSystemData system, BodyData body, BodyData? parent, PlanetState? parentState, IReadOnlyList<BodyData> siblings,
            int index, SystemFacts facts, StateRolls rolls, int version)
        {
            System = system;
            Body = body;
            Parent = parent;
            ParentState = parentState;
            Siblings = siblings;
            Index = index;
            Facts = facts;
            Rolls = rolls;
            Version = version;
        }

        public StarSystemData System { get; }
        public BodyData Body { get; }
        /// <summary>The planet a moon orbits (null for planets).</summary>
        public BodyData? Parent { get; }
        public PlanetState? ParentState { get; }
        /// <summary>The bodies orbiting the same parent (or the star), in generated order.</summary>
        public IReadOnlyList<BodyData> Siblings { get; }
        public int Index { get; }
        public SystemFacts Facts { get; }
        public StateRolls Rolls { get; }
        public int Version { get; }

        // PS-07, filled by the system pass before the body is computed.
        public int ResonanceCount;
        public bool ResonanceInner;
        /// <summary>Σ over resonances: 1 as the inner member, <see cref="HeatAndTides.OuterMemberForcing"/> as the outer.</summary>
        public double ResonanceWeight;

        /// <summary>Mass of the body that raises the tides: the parent planet for a moon, the host for a planet, kg.</summary>
        public double TideRaiserMassKg => Parent != null ? Parent.MassKg : Facts.HostMassKg;
    }

    /// <summary>PS-01 to PS-04: insolation, bulk and hold on air, formation zone, bulk composition.</summary>
    internal static class Bulk
    {
        /// <summary>Earth's insolation, W/m².</summary>
        public const double SolarConstant = 1361;
        /// <summary>Earth's core mass fraction and silicate fraction (the radiogenic reference).</summary>
        public const double EarthCoreFraction = 0.32;
        public const double EarthSilicateFraction = 0.68;

        public static void Compute(BodyInputs i, PlanetState s)
        {
            BodyData b = i.Body;
            SystemFacts f = i.Facts;
            AtmosphereData? atm = b.Atmosphere;
            s.HasAir = atm != null && b.HasSolidSurface;
            s.EquilibriumTempK = b.EquilibriumTempK;
            s.SurfaceTemperatureK = atm != null && b.HasSolidSurface ? atm.SurfaceTemperatureK : b.EquilibriumTempK;
            s.PressureKPa = s.HasAir ? atm!.SurfacePressureKPa : 0;
            s.MolarMass = s.HasAir ? atm!.MolarMassKgPerMol : 0;
            s.HasOxygen = s.HasAir && atm!.HasOxygen;
            s.MassEarth = b.MassKg / Units.EarthMass;
            s.RadiusKm = b.RadiusM / 1000;
            s.AgeGyr = i.System.AgeGyr;
            s.HostClass = i.System.Star.SpectralClass;
            s.RotationPeriodS = b.RotationPeriodS;
            s.Theme = f.Theme;
            s.CarbonToOxygen = f.CarbonToOxygen;

            // PS-01: insolation from the host (contact pairs as one light) and an orbiting companion; moons use the parent's a.
            double aAu = (i.Parent ?? b).Orbit.SemiMajorAxisM / Units.AU;
            s.StarDistanceAu = aAu;
            double host = Math.Max(f.HostLuminositySolar, 0) / (aAu * aAu);
            double comp = f.CompanionDistanceAu > 0 ? Math.Max(f.CompanionLuminositySolar, 0) / (f.CompanionDistanceAu * f.CompanionDistanceAu) : 0;
            s.InsolationEarth = host + comp;
            s.CompanionInsolationEarth = comp;
            s.HostTemperatureK = f.HostTemperatureK;
            s.HostMassSolar = f.HostMassSolar;
            s.CompanionTemperatureK = comp > 1e-3 * Math.Max(host, 1e-30) ? f.CompanionTemperatureK : 0;
            s.AbsorbedFluxWm2 = s.InsolationEarth * SolarConstant * (1 - b.Albedo) / 4;

            // PS-02: bulk and hold on air (cosmic shoreline margin, 4 log v_esc + 0.5 − log S, as the generator draws air).
            double r = b.RadiusM;
            s.DensityKgM3 = 3 * b.MassKg / (4 * DetMath.Pi * r * r * r);
            s.EscapeVelocityMs = DetMath.Sqrt(2 * Units.G * b.MassKg / r);
            s.GravityMs2 = Units.G * b.MassKg / (r * r);
            s.ShorelineMargin = 4 * DetMath.Log10(s.EscapeVelocityMs / Units.EarthEscapeVelocity) + 0.5 - DetMath.Log10(Math.Max(s.InsolationEarth, 1e-12));

            // PS-03: the zero-age frost line avoids the white-dwarf artefact (a remnant's tiny frost line).
            s.FrostLineRatio = aAu / Math.Max(f.ZeroAgeFrostLineAu, 1e-6);
            s.Zone = s.FrostLineRatio < 0.5 ? FormationZone.Inner : s.FrostLineRatio < 1 ? FormationZone.Wet : FormationZone.IceRich;

            Composition(i, s);
        }

        /// <summary>
        /// PS-04. Core mass fraction: planets 0.15-0.7 skewed toward 0.3 (median 0.29 at solar [Fe/H]; metal-rich hosts make
        /// more iron-rich planets); moons of solid planets are giant-impact products with almost no core (0-0.05); moons of
        /// giants 0.1-0.3. Water: icy kinds 25-55 %, the Ocean kind 0.1-10 %, rocky bodies traces by zone. Carbon: a carbon-rich
        /// system theme makes carbide and graphite crusts. Taste where not cited.
        /// </summary>
        private static void Composition(BodyInputs i, PlanetState s)
        {
            StateRolls r = i.Rolls;
            BodyData b = i.Body;
            if (!b.HasSolidSurface) return;
            double feh = DetMath.Clamp(i.System.MetallicityFeH, -2.5, 0.6);
            double cmf;
            if (i.Parent == null) cmf = 0.15 + 0.55 * DetMath.Pow(r.CoreFraction, 2 * DetMath.Pow10(-0.5 * feh));
            else if (i.Parent.IsGiant) cmf = 0.10 + 0.20 * r.CoreFraction;
            else cmf = 0.05 * r.CoreFraction;
            if (b.Kind == BodyKind.Lava && cmf > 0.6) cmf = 0.6;

            double water = b.Kind switch
            {
                BodyKind.Ice or BodyKind.IcyMoon => 0.25 + 0.30 * r.Water,
                BodyKind.Ocean => DetMath.Pow10(-3 + 2 * r.Water),
                BodyKind.Lava => 0,
                _ => s.Zone switch
                {
                    FormationZone.Inner => DetMath.Pow10(-5 + 2 * r.Water),
                    FormationZone.Wet => DetMath.Pow10(-4 + 2 * r.Water),
                    _ => DetMath.Pow10(-3 + 1.7 * r.Water),
                },
            };
            double carbon = (i.Facts.Theme & SystemTheme.CarbonRich) != 0
                ? 0.05 + 0.15 * r.Carbon
                : s.Zone switch
                {
                    FormationZone.Inner => DetMath.Pow10(-4 + r.Carbon),
                    FormationZone.Wet => DetMath.Pow10(-3 + 0.7 * r.Carbon),
                    _ => DetMath.Pow10(-2.3 + 0.8 * r.Carbon),
                };
            s.CoreMassFraction = cmf;
            s.WaterFraction = water;
            s.CarbonFraction = carbon;
            s.SilicateFraction = Math.Max(0, 1 - cmf - water - carbon);
        }
    }
}
