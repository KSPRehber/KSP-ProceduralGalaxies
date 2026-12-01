using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Astro;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Model;

namespace ProceduralGalaxies.Core.Systems
{
    /// <summary>
    /// Generates a full star system (star evolution, companion, planets, moons, rings, belts, names) from a
    /// <see cref="StarRecord"/> in real SI units. Pure and thread-safe. Models and their sources are in
    /// docs/research/10-astro-generation.md; values marked UNVERIFIED there are gameplay heuristics here too.
    /// <para>Determinism: every entity draws from its own <see cref="Draw"/> seeded by its address, all math is
    /// <see cref="DetMath"/>. The draw order inside each method is part of the contract; append, never reorder.</para>
    /// </summary>
    public sealed class SystemGenerator
    {
        private const ulong StarStream = 1;
        private const ulong NameStream = 3;
        private const ulong PlanetStreamBase = 1000;
        private const ulong MoonStreamBase = 2000;
        private const ulong RingStream = 4;

        private const double MinHillSpacing = 10;     // mutual Hill radii between planets (Chambers et al. 1996)
        private const double MinMoonHillSpacing = 8;
        private const double MaxPlanetAu = 80;

        private readonly GalaxyParameters _galaxy;

        public SystemGenerator(GalaxyParameters galaxy) => _galaxy = galaxy ?? throw new ArgumentNullException(nameof(galaxy));

        public StarSystemData Generate(StarRecord star)
        {
            var d = new Draw(AddressHash.Combine(star.SystemSeed, StarStream));

            // --- Star: age, metallicity, evolution -------------------------------------------------
            double radiusKpc = GalactocentricRadiusLy(star) / 3261.56;
            double heightLy = Math.Abs(GalactocentricHeightLy(star));
            double ageGyr = heightLy > 2000 ? d.Range(8, 12) : d.Range(0.1, 10);
            double feh = DetMath.Clamp(-0.06 * (radiusKpc - 8.2) + d.Normal(0, 0.2), -2.5, 0.6);
            double giantRadius = d.Range(5, 50);
            double giantLum = d.Range(10, 200);
            StarPhysics primary = StellarModel.Evolve(star.MassSolar, ageGyr, giantRadius, giantLum);

            // --- Companion -------------------------------------------------------------------------
            CompanionData? companion = null;
            double companionChance = CompanionChance(star.SpectralClass) * (feh < -0.3 ? 1.4 : 1.0);
            bool hasCompanion = d.Chance(companionChance);
            double q = d.Range(0.1, 1.0);
            double sepAu = DetMath.Pow10(DetMath.Clamp(d.Normal(1.5, 1.3), -1.5, 4.5));
            double compEcc = sepAu < 0.1 ? 0 : d.Range(0, 0.6);
            OrbitData compOrbit = RandomAngles(ref d, sepAu * Units.AU, compEcc, 0.3);
            if (hasCompanion && primary.Kind != StarKind.BlackHole)
            {
                double compMass = Math.Max(0.01, star.MassSolar * q);
                var compPhysics = StellarModel.Evolve(compMass, ageGyr, giantRadius, giantLum);
                var layout = sepAu < 0.1 ? CompanionLayout.Contact : sepAu > 1000 ? CompanionLayout.Wide : CompanionLayout.Orbiting;
                companion = new CompanionData(layout, compPhysics, compOrbit);
            }

            double lum = primary.LuminositySolar + (companion?.Layout == CompanionLayout.Contact ? companion.Physics.LuminositySolar : 0);
            double hostMassSolar = primary.MassSolar + (companion?.Layout == CompanionLayout.Contact ? companion.Physics.MassSolar : 0);
            double frostAu = StellarModel.FrostLineAu(Math.Max(lum, 1e-4));
            var (hzIn, hzOut) = StellarModel.HabitableZoneAu(Math.Max(lum, 1e-7));

            // Planets must stay inside a third of an orbiting companion's periastron (Holman & Wiegert 1999).
            double outerLimitAu = MaxPlanetAu * DetMath.Cbrt(Math.Max(hostMassSolar, 0.05));
            if (companion?.Layout == CompanionLayout.Orbiting)
                outerLimitAu = Math.Min(outerLimitAu, compOrbit.PeriapsisM / Units.AU / 3);
            double innerLimitAu = Math.Max(0.015, 3 * primary.RadiusSolar * Units.SolarRadius / Units.AU);

            // --- Names ------------------------------------------------------------------------------
            var nd = new Draw(AddressHash.Combine(star.SystemSeed, NameStream));
            string? properName = nd.Chance(ProperNameChance(star.SpectralClass)) ? Names.ProperName(ref nd) : null;
            string baseName = properName ?? star.CatalogName;

            // --- Planets ----------------------------------------------------------------------------
            int count = PlanetCount(ref d, primary.Kind, star.SpectralClass);
            bool hotJupiter = primary.Kind == StarKind.MainSequence && star.SpectralClass >= SpectralClass.K
                              && star.SpectralClass <= SpectralClass.F && d.Chance(0.01);
            double firstAu = d.LogRange(0.03, 0.15) * DetMath.Cbrt(Math.Max(hostMassSolar, 0.05));
            if (primary.Kind == StarKind.WhiteDwarf || primary.Kind == StarKind.Giant) firstAu = Math.Max(firstAu, d.Range(1.5, 4));

            var seeds = new List<PlanetSeed>(count);
            double a = Math.Max(firstAu, innerLimitAu);
            for (int i = 0; i < count && a < outerLimitAu; i++)
            {
                var pd = new Draw(AddressHash.Combine(star.SystemSeed, PlanetStreamBase + (ulong)i));
                double spacing = pd.Range(1.4, 2.1);
                double massEarth = PlanetMass(ref pd, a, frostAu, feh, hostMassSolar, hotJupiter && i == 0);
                seeds.Add(new PlanetSeed(i, a, massEarth, pd));
                a *= spacing;
            }

            double hostMassKg = hostMassSolar * Units.SolarMass;
            bool lone = seeds.Count == 1;
            for (int i = 0; i < seeds.Count; i++)
            {
                var s = seeds[i];
                bool giant = s.MassEarth > 30;
                s.Ecc = Math.Min(0.6, s.Draw.Rayleigh(lone && giant ? 0.25 : 0.03));
                seeds[i] = s;
            }
            EnforceHillSpacing(seeds, hostMassKg, MinHillSpacing);
            seeds.RemoveAll(s => s.A > outerLimitAu);

            var planets = new List<BodyData>(seeds.Count);
            var starId = star.Id;
            for (int i = 0; i < seeds.Count; i++)
            {
                var s = seeds[i];
                var pid = starId.Child(i);
                string catalog = baseName + " " + Names.PlanetLetter(i);
                planets.Add(BuildPlanet(s, pid, catalog, properName != null, primary, lum, hostMassKg, frostAu, hzIn, hzOut));
            }

            // --- Belts ------------------------------------------------------------------------------
            var belts = new List<BeltData>(2);
            int firstGiant = planets.FindIndex(p => p.Kind == BodyKind.GasGiant);
            int lastGiant = planets.FindLastIndex(p => p.Kind == BodyKind.GasGiant || p.Kind == BodyKind.IceGiant);
            if (firstGiant > 0)
            {
                double inner = planets[firstGiant - 1].Orbit.ApoapsisM * 1.3;
                double outer = planets[firstGiant].Orbit.PeriapsisM * 0.7;
                if (outer > inner) belts.Add(new BeltData(BeltData.InnerName, inner, outer));
            }
            if (lastGiant >= 0)
            {
                double inner = planets[lastGiant].Orbit.ApoapsisM * 1.5;
                double outer = planets[lastGiant].Orbit.ApoapsisM * 2.2;
                belts.Add(new BeltData(BeltData.OuterName, inner, outer));
            }

            return new StarSystemData(star, properName, ageGyr, feh, primary, companion, planets, belts,
                frostAu * Units.AU, hzIn * Units.AU, hzOut * Units.AU);
        }

        // ------------------------------------------------------------------------------------------

        private struct PlanetSeed
        {
            public PlanetSeed(int index, double a, double massEarth, Draw draw)
            {
                Index = index;
                A = a;
                MassEarth = massEarth;
                Draw = draw;
                Ecc = 0;
            }

            public int Index;
            public double A;        // AU
            public double MassEarth;
            public double Ecc;
            public Draw Draw;
        }

        private BodyData BuildPlanet(PlanetSeed s, Vbid id, string catalog, bool systemNamed, StarPhysics star, double lum,
            double hostMassKg, double frostAu, double hzIn, double hzOut)
        {
            var d = s.Draw;
            double massKg = s.MassEarth * Units.EarthMass;
            bool beyondFrost = s.A > frostAu;

            BodyKind kind = ClassifyPlanet(s.MassEarth, s.A, beyondFrost);
            double radiusEarth = PlanetRadiusEarth(s.MassEarth) * (kind == BodyKind.Ice ? 1.1 : 1.0);
            double radiusM = radiusEarth * Units.EarthRadius;

            double albedo = kind switch
            {
                BodyKind.Ice => d.Range(0.5, 0.8),
                BodyKind.GasGiant or BodyKind.HotJupiter or BodyKind.IceGiant or BodyKind.MiniNeptune => d.Range(0.3, 0.5),
                _ => d.Range(0.1, 0.4),
            };
            double teq = EquilibriumTemperature(star, lum, s.A, albedo);
            if (kind == BodyKind.Rocky && teq > 1000) kind = BodyKind.Lava;

            double incl = d.Rayleigh(1.5 * DetMath.Pi / 180);
            var orbit = new OrbitData(s.A * Units.AU, s.Ecc, incl, d.Range(0, DetMath.TwoPi), d.Range(0, DetMath.TwoPi), d.Range(0, DetMath.TwoPi));

            double periodS = DetMath.TwoPi * DetMath.Sqrt(orbit.SemiMajorAxisM * orbit.SemiMajorAxisM * orbit.SemiMajorAxisM / (Units.G * hostMassKg));
            bool locked = s.A < 0.15 * DetMath.Cbrt(hostMassKg / Units.SolarMass);
            double rotation = locked ? periodS : (IsGiantKind(kind) ? d.LogRange(8, 20) : d.LogRange(8, 120)) * 3600;
            double tilt = Math.Min(DetMath.Pi, d.Rayleigh(0.3));

            double insolation = lum / (s.A * s.A); // relative to Earth
            AtmosphereData? atm = MakeAtmosphere(ref d, kind, massKg, radiusM, teq, insolation, s.A >= hzIn && s.A <= hzOut, out bool ocean);
            if (ocean) kind = BodyKind.Ocean;

            RingData? rings = IsGiantKind(kind) && kind != BodyKind.MiniNeptune && d.Chance(0.5)
                ? new RingData(radiusM * 1.25, radiusM * d.Range(1.8, 2.5), AddressHash.Combine(Hash(id), RingStream))
                : null;

            string? proper = systemNamed && d.Chance(0.3) ? Names.ProperName(ref d) : null;

            double hill = orbit.PeriapsisM * DetMath.Cbrt(massKg / (3 * (hostMassKg + massKg)));
            var moons = BuildMoons(id, catalog, kind, massKg, radiusM, hill, beyondFrost, star, lum, s.A, rings);

            return new BodyData(id, catalog, proper, kind, massKg, radiusM, albedo, teq, rotation, tilt, locked, orbit, atm, rings, moons);
        }

        private List<BodyData> BuildMoons(Vbid planetId, string planetName, BodyKind planetKind, double planetMassKg, double planetRadiusM,
            double planetHillM, bool beyondFrost, StarPhysics star, double lum, double planetAu, RingData? rings)
        {
            var d = new Draw(AddressHash.Combine(Hash(planetId), MoonStreamBase));
            int count = planetKind switch
            {
                BodyKind.GasGiant => d.Int(2, 8),
                BodyKind.HotJupiter => d.Int(0, 1),
                BodyKind.IceGiant => d.Int(1, 5),
                BodyKind.MiniNeptune => d.Int(0, 2),
                _ => (d.Chance(0.35) ? 1 : 0) + (d.Chance(0.15) ? 1 : 0),
            };

            var moons = new List<BodyData>(count);
            double outer = 0.35 * planetHillM; // prograde moons are stable inside ~0.5 Hill; keep margin
            double a = d.LogRange(3, 8) * planetRadiusM;
            if (rings != null) a = Math.Max(a, rings.OuterRadiusM * 1.3);
            bool giant = IsGiantKind(planetKind);
            double prevA = 0, prevMass = 0;

            for (int j = 0; j < count && a < outer; j++)
            {
                double massKg = planetMassKg * (giant ? d.LogRange(2e-6, 1e-4) : d.LogRange(0.002, 0.02));
                double massEarth = massKg / Units.EarthMass;
                bool icy = beyondFrost && d.Chance(0.7);
                double radiusM = PlanetRadiusEarth(massEarth) * (icy ? 1.3 : 1.0) * Units.EarthRadius;

                if (prevMass > 0)
                {
                    double rh = DetMath.Cbrt((prevMass + massKg) / (3 * planetMassKg)) * (prevA + a) / 2;
                    if ((a - prevA) / rh < MinMoonHillSpacing) a = prevA + MinMoonHillSpacing * rh;
                    if (a >= outer) break;
                }

                double ecc = Math.Min(0.2, d.Rayleigh(0.01));
                var orbit = new OrbitData(a, ecc, d.Rayleigh(0.5 * DetMath.Pi / 180), d.Range(0, DetMath.TwoPi), d.Range(0, DetMath.TwoPi), d.Range(0, DetMath.TwoPi));
                double periodS = DetMath.TwoPi * DetMath.Sqrt(a * a * a / (Units.G * planetMassKg));
                bool locked = a < 60 * planetRadiusM || d.Chance(0.5);
                double rotation = locked ? periodS : d.LogRange(8, 60) * 3600;
                double albedo = icy ? d.Range(0.4, 0.8) : d.Range(0.08, 0.3);
                double teq = EquilibriumTemperature(star, lum, planetAu, albedo);
                var kind = icy ? BodyKind.IcyMoon : BodyKind.Moon;
                double insolation = lum / (planetAu * planetAu);
                AtmosphereData? atm = MakeAtmosphere(ref d, kind, massKg, radiusM, teq, insolation, false, out _);

                var id = planetId.Child(j);
                moons.Add(new BodyData(id, planetName + " " + Names.MoonNumeral(j), null, kind, massKg, radiusM, albedo, teq,
                    rotation, d.Rayleigh(0.05), locked, orbit, atm, null, Array.Empty<BodyData>()));

                prevA = a;
                prevMass = massKg;
                a *= d.Range(1.5, 2.5);
            }
            return moons;
        }

        private static AtmosphereData? MakeAtmosphere(ref Draw d, BodyKind kind, double massKg, double radiusM, double teq,
            double insolationEarth, bool inHabitableZone, out bool ocean)
        {
            ocean = false;
            double g = Units.G * massKg / (radiusM * radiusM);
            if (IsGiantKind(kind))
            {
                double pKpa = d.LogRange(500, 2000);
                double t0 = teq * d.Range(1.1, 1.4);
                const double mu = 0.0023;
                return new AtmosphereData(pKpa, t0, mu, 1.45, Units.GasConstant * t0 / (mu * g), false);
            }

            // Cosmic shoreline (Zahnle & Catling 2017): retain an atmosphere when log I < 4 log v_esc + offset.
            double vEsc = DetMath.Sqrt(2 * Units.G * massKg / radiusM) / Units.EarthEscapeVelocity;
            double noise = d.Normal(0, 0.3);
            bool has = DetMath.Log10(Math.Max(insolationEarth, 1e-9)) < 4 * DetMath.Log10(vEsc) + 0.5 + noise;
            double logBar = DetMath.Clamp(d.Normal(0, 1), -2.5, 2);
            double oceanRoll = d.Uniform();
            double oxygenRoll = d.Uniform();
            if (!has || kind == BodyKind.Lava) return null;

            // Small bodies hold thinner atmospheres: cap log10(P/bar) at 1.5 + log10(M/M⊕)/2 (Earth 30 bar, Titan ~5 bar).
            logBar = Math.Min(logBar, 1.5 + DetMath.Log10(massKg / Units.EarthMass) / 2);
            double pBar = DetMath.Pow10(logBar);
            double greenhouse = 33 * DetMath.Pow(pBar, 0.3);
            double t = teq + greenhouse;
            bool co2 = pBar > 10;
            double molar = co2 ? 0.044 : (teq < 200 ? 0.028 : 0.029);
            double gamma = co2 ? 1.3 : 1.4;
            ocean = kind == BodyKind.Rocky && inHabitableZone && t > 260 && t < 350 && pBar > 0.3 && oceanRoll < 0.5;
            bool oxygen = ocean && oxygenRoll < 0.08;
            return new AtmosphereData(pBar * 101.325, t, molar, gamma, Units.GasConstant * t / (molar * g), oxygen);
        }

        // --- helpers ---------------------------------------------------------------------------------

        private static double PlanetMass(ref Draw d, double aAu, double frostAu, double feh, double hostMassSolar, bool forceHotJupiter)
        {
            double zoneRoll = d.Uniform();
            double rocky = d.LogRange(0.05, 10);
            double giantLog = d.Normal(0, 0.4);
            double iceGiant = d.LogRange(5, 30);
            double dwarf = d.LogRange(0.01, 2);

            if (forceHotJupiter) return 318 * DetMath.Pow10(DetMath.Clamp(giantLog, -1, 1.1));
            if (aAu < frostAu) return rocky;
            if (aAu < 4 * frostAu)
            {
                double pGiant = DetMath.Clamp(0.4 * DetMath.Pow10(2 * feh) * Math.Min(hostMassSolar, 2), 0.02, 0.9);
                return zoneRoll < pGiant ? 318 * DetMath.Pow10(DetMath.Clamp(giantLog, -1, 1.1)) : rocky;
            }
            return zoneRoll < 0.5 ? iceGiant : dwarf;
        }

        private static BodyKind ClassifyPlanet(double massEarth, double aAu, bool beyondFrost)
        {
            if (massEarth > 50) return aAu < 0.1 ? BodyKind.HotJupiter : BodyKind.GasGiant;
            if (massEarth > 2) return beyondFrost ? BodyKind.IceGiant : BodyKind.MiniNeptune;
            return beyondFrost ? BodyKind.Ice : BodyKind.Rocky;
        }

        /// <summary>Chen &amp; Kipping (2017) power laws, continuous at the breakpoints (breakpoints UNVERIFIED).</summary>
        public static double PlanetRadiusEarth(double massEarth)
        {
            if (massEarth < 2.04) return DetMath.Pow(massEarth, 0.279);
            if (massEarth < 131.6) return 0.808 * DetMath.Pow(massEarth, 0.589);
            return 14.2 * DetMath.Pow(massEarth / 131.6, -0.044);
        }

        private static double EquilibriumTemperature(StarPhysics star, double lumSolar, double aAu, double albedo)
        {
            // T_eq = T_eff sqrt(R*/(2a)) (1-A)^(1/4), written in luminosity form so remnants and contact pairs work:
            // T_eq = 278.6 K · L^(1/4) / sqrt(a_AU) · (1-A)^(1/4)
            double l = Math.Max(lumSolar, 1e-9);
            return 278.6 * DetMath.Sqrt(DetMath.Sqrt(l * (1 - albedo))) / DetMath.Sqrt(aAu);
        }

        /// <summary>
        /// Pushes planets outward until neighbours are at least <paramref name="minDelta"/> mutual Hill radii apart,
        /// measured from the inner apoapsis to the outer periapsis. Solves the condition exactly:
        /// a2(1−e2) − a1(1+e1) ≥ Δ·k·(a1+a2)/2 with k = ∛((m1+m2)/3M). Planets that cannot fit get A = ∞ and are removed.
        /// </summary>
        private static void EnforceHillSpacing(List<PlanetSeed> seeds, double hostMassKg, double minDelta)
        {
            for (int i = 1; i < seeds.Count; i++)
            {
                var inner = seeds[i - 1];
                var outer = seeds[i];
                if (double.IsInfinity(inner.A))
                {
                    outer.A = double.PositiveInfinity;
                    seeds[i] = outer;
                    continue;
                }
                double k = DetMath.Cbrt((inner.MassEarth + outer.MassEarth) * Units.EarthMass / (3 * hostMassKg));
                double half = minDelta * k / 2;
                double denominator = 1 - outer.Ecc - half;
                double required = denominator > 0 ? inner.A * (1 + inner.Ecc + half) / denominator : double.PositiveInfinity;
                if (outer.A < required) outer.A = required;
                seeds[i] = outer;
            }
        }

        private static OrbitData RandomAngles(ref Draw d, double aM, double ecc, double inclSigma) =>
            new OrbitData(aM, ecc, d.Rayleigh(inclSigma), d.Range(0, DetMath.TwoPi), d.Range(0, DetMath.TwoPi), d.Range(0, DetMath.TwoPi));

        private static int PlanetCount(ref Draw d, StarKind kind, SpectralClass cls)
        {
            int roll = kind switch
            {
                StarKind.WhiteDwarf => d.Int(0, 3),
                StarKind.NeutronStar => d.Int(0, 1),
                StarKind.BlackHole => d.Int(0, 1),
                StarKind.BrownDwarf => d.Int(0, 3),
                _ => cls switch
                {
                    SpectralClass.M => d.Int(0, 6),
                    SpectralClass.K or SpectralClass.G or SpectralClass.F => d.Int(1, 10),
                    SpectralClass.A => d.Int(0, 6),
                    _ => d.Int(0, 3),
                },
            };
            return roll;
        }

        private static double CompanionChance(SpectralClass cls) => cls switch
        {
            SpectralClass.BrownDwarf => 0.15,
            SpectralClass.M => 0.27,
            SpectralClass.K or SpectralClass.G or SpectralClass.F => 0.45,
            SpectralClass.A => 0.6,
            _ => 0.75,
        };

        private static double ProperNameChance(SpectralClass cls) => cls switch
        {
            SpectralClass.G or SpectralClass.K or SpectralClass.F => 0.35,
            SpectralClass.A or SpectralClass.B or SpectralClass.O => 0.5,
            _ => 0.1,
        };

        private static bool IsGiantKind(BodyKind k) =>
            k == BodyKind.GasGiant || k == BodyKind.HotJupiter || k == BodyKind.IceGiant || k == BodyKind.MiniNeptune;

        private double GalactocentricRadiusLy(StarRecord s)
        {
            double x = s.Id.Sector.X * (double)_galaxy.SectorSizeLy + s.LocalMilliLyX / 1000.0;
            double y = s.Id.Sector.Y * (double)_galaxy.SectorSizeLy + s.LocalMilliLyY / 1000.0;
            return DetMath.Sqrt(x * x + y * y);
        }

        private double GalactocentricHeightLy(StarRecord s) => s.Id.Sector.Z * (double)_galaxy.SectorSizeLy + s.LocalMilliLyZ / 1000.0;

        /// <summary>
        /// Hash of a body's address, the root of its per-body streams: 4 = rings and 2000 = moons (here), 5 and 6 =
        /// surface (<see cref="Surface.SurfaceGenerator"/>), 7 = sky (<see cref="Surface.AtmosphereLook"/>), 8 and 9 = giant
        /// bands (<see cref="Surface.GiantLook"/>). Append new streams; never reuse a number.
        /// </summary>
        public static ulong BodyHash(Vbid id) => Hash(id);

        private static ulong Hash(Vbid id)
        {
            ulong h = 0x9E3779B97F4A7C15UL;
            foreach (char c in id.ToString()) h = AddressHash.Combine(h, (ulong)c);
            return h;
        }
    }
}
