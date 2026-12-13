using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Astro;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Surface.State;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.Tests.Surface.State
{
    /// <summary>
    /// The Solar System built by hand as the generator would store it (real units, generator body kinds, stored atmospheres
    /// only where the generator keeps one: Venus, Earth, Mars, Titan), for the probe checks of research 30 §3.3. Probes are
    /// judged on physics at median rolls (<see cref="StateRolls.Median"/>), with one override: Titan's methane amount is set
    /// to its real 5.7 % (the draw is log-uniform in 10⁻⁴-10⁻¹).
    /// </summary>
    internal static class SolarProbe
    {
        private const double Deg = Math.PI / 180;

        public static readonly StarRecord Star = new StarRecord(new Vbid(1, new SectorCoord(420, 0, 0), 0), 0, 0, 0, 1_000_000, SpectralClass.G, 7);
        public static readonly Vbid MercuryId = Star.Id.Child(0), VenusId = Star.Id.Child(1), EarthId = Star.Id.Child(2), MarsId = Star.Id.Child(3);
        public static readonly Vbid JupiterId = Star.Id.Child(4), SaturnId = Star.Id.Child(5), NeptuneId = Star.Id.Child(6), PlutoId = Star.Id.Child(7);
        public static readonly Vbid MoonId = EarthId.Child(0);
        public static readonly Vbid IoId = JupiterId.Child(0), EuropaId = JupiterId.Child(1), GanymedeId = JupiterId.Child(2), CallistoId = JupiterId.Child(3);
        public static readonly Vbid EnceladusId = SaturnId.Child(0), DioneId = SaturnId.Child(1), TitanId = SaturnId.Child(2);
        public static readonly Vbid TritonId = NeptuneId.Child(0), CharonId = PlutoId.Child(0);

        /// <summary>The methane-amount roll that gives Titan's 5.7 %: 10^(-4 + 3r) = 0.057.</summary>
        public const double TitanMethaneRoll = 0.91868;

        private static readonly Lazy<StarSystemData> Lazy = new Lazy<StarSystemData>(Build);

        public static StarSystemData System => Lazy.Value;

        /// <summary>The state of the probe system at median rolls (Titan's methane at its real amount).</summary>
        public static SystemState State(int version = PlanetState.FirstReadingVersion) =>
            SystemState.Compute(System, version, RollsFor, SystemRolls.Median());

        public static StateRolls RollsFor(BodyData b)
        {
            StateRolls r = StateRolls.Median();
            if (b.Id.Equals(TitanId)) r.MethaneAmount = TitanMethaneRoll;
            return r;
        }

        private static OrbitData Orbit(double aM, double e, double inclDeg) => new OrbitData(aM, e, inclDeg * Deg, 0, 0, 0);

        private static BodyData Body(Vbid id, string name, BodyKind kind, double massKg, double radiusM, double albedo, double teq,
            double rotDays, double tiltDeg, bool locked, OrbitData orbit, AtmosphereData? air = null, params BodyData[] moons) =>
            new BodyData(id, name, name, kind, massKg, radiusM, albedo, teq, rotDays * Units.Day, tiltDeg * Deg, locked, orbit, air, null, moons);

        private static StarSystemData Build()
        {
            var sun = new StarPhysics(StarKind.MainSequence, 1, 1, 1, 5772);
            double au = Units.AU;

            BodyData mercury = Body(MercuryId, "Mercury", BodyKind.Rocky, 3.301e23, 2.4397e6, 0.088, 440, 58.646, 0.03, false, Orbit(0.387 * au, 0.2056, 7.0));
            BodyData venus = Body(VenusId, "Venus", BodyKind.Rocky, 4.867e24, 6.0518e6, 0.77, 227, 243.02, 177.4, false, Orbit(0.723 * au, 0.0068, 3.4),
                new AtmosphereData(9200, 737, 0.0434, 1.29, 15900, false));
            BodyData moon = Body(MoonId, "Moon", BodyKind.Moon, 7.342e22, 1.7374e6, 0.12, 270, 27.32, 6.7, true, Orbit(3.844e8, 0.0549, 5.1));
            BodyData earth = Body(EarthId, "Earth", BodyKind.Ocean, Units.EarthMass, Units.EarthRadius, 0.306, 255, 1, 23.44, false, Orbit(au, 0.0167, 0),
                new AtmosphereData(101.325, 288, 0.029, 1.4, 8500, true), moon);
            BodyData mars = Body(MarsId, "Mars", BodyKind.Rocky, 6.417e23, 3.3895e6, 0.25, 210, 1.025957, 25.19, false, Orbit(1.524 * au, 0.0934, 1.85),
                new AtmosphereData(0.636, 210, 0.0434, 1.29, 11100, false));

            BodyData io = Body(IoId, "Io", BodyKind.Moon, 8.932e22, 1.8216e6, 0.63, 110, 1.769, 0, true, Orbit(4.217e8, 0.0041, 0.05));
            BodyData europa = Body(EuropaId, "Europa", BodyKind.IcyMoon, 4.80e22, 1.5608e6, 0.67, 102, 3.551, 0.1, true, Orbit(6.709e8, 0.009, 0.47));
            BodyData ganymede = Body(GanymedeId, "Ganymede", BodyKind.IcyMoon, 1.4819e23, 2.6341e6, 0.43, 110, 7.155, 0.33, true, Orbit(1.0704e9, 0.0013, 0.2));
            BodyData callisto = Body(CallistoId, "Callisto", BodyKind.IcyMoon, 1.0759e23, 2.4103e6, 0.22, 134, 16.689, 0, true, Orbit(1.8827e9, 0.0074, 0.2));
            BodyData jupiter = Body(JupiterId, "Jupiter", BodyKind.GasGiant, 1.898e27, 6.9911e7, 0.503, 110, 0.41354, 3.13, false, Orbit(5.2038 * au, 0.0489, 1.3),
                null, io, europa, ganymede, callisto);

            BodyData enceladus = Body(EnceladusId, "Enceladus", BodyKind.IcyMoon, 1.08e20, 2.521e5, 0.81, 75, 1.370, 0, true, Orbit(2.3802e8, 0.0047, 0.01));
            BodyData dione = Body(DioneId, "Dione", BodyKind.IcyMoon, 1.095e21, 5.614e5, 0.5, 87, 2.737, 0, true, Orbit(3.774e8, 0.0022, 0.03));
            BodyData titan = Body(TitanId, "Titan", BodyKind.IcyMoon, 1.3452e23, 2.5747e6, 0.22, 82, 15.945, 0.3, true, Orbit(1.22187e9, 0.0288, 0.35),
                new AtmosphereData(146.7, 93.7, 0.0280, 1.4, 21000, false));
            BodyData saturn = Body(SaturnId, "Saturn", BodyKind.GasGiant, 5.683e26, 5.8232e7, 0.342, 81, 0.444, 26.73, false, Orbit(9.537 * au, 0.0565, 2.5),
                null, enceladus, dione, titan);

            BodyData triton = Body(TritonId, "Triton", BodyKind.IcyMoon, 2.14e22, 1.3534e6, 0.76, 38, 5.877, 0, true, Orbit(3.5476e8, 0.000016, 156.9));
            BodyData neptune = Body(NeptuneId, "Neptune", BodyKind.IceGiant, 1.024e26, 2.4764e7, 0.29, 47, 0.6713, 28.32, false, Orbit(30.07 * au, 0.0086, 1.77),
                null, triton);

            BodyData charon = Body(CharonId, "Charon", BodyKind.IcyMoon, 1.586e21, 6.06e5, 0.35, 53, 6.387, 0, true, Orbit(1.9596e7, 0.0002, 0));
            BodyData pluto = Body(PlutoId, "Pluto", BodyKind.Ice, 1.303e22, 1.1883e6, 0.52, 44, 6.387, 122.5, false, Orbit(39.48 * au, 0.2488, 17.16),
                null, charon);

            return new StarSystemData(Star, "Sol", 4.57, 0, sun, null,
                new List<BodyData> { mercury, venus, earth, mars, jupiter, saturn, neptune, pluto }, Array.Empty<BeltData>(),
                2.7 * au, 0.95 * au, 1.68 * au);
        }
    }
}
