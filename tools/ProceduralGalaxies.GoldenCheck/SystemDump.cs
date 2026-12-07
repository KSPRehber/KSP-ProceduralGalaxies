using System;
using System.Globalization;
using System.Text;
using ProceduralGalaxies.Core.Astro;
using ProceduralGalaxies.Core.DeepSky;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.MapData;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.SmallBodies;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.GoldenCheck
{
    /// <summary>Human-readable dump of one generated system, for eyeballing generator changes.</summary>
    public static class SystemDump
    {
        public static string Render(StarSystemData sys)
        {
            var c = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            var p = sys.Primary;
            sb.AppendLine(string.Format(c, "{0}  [{1}]  {2} {3}  M={4:0.###} Msun  R={5:0.####} Rsun  L={6:0.####} Lsun  T={7:0} K  age={8:0.0} Gyr  [Fe/H]={9:+0.00;-0.00}",
                sys.DisplayName, sys.Star.Id, sys.Star.SpectralClass, p.Kind, p.MassSolar, p.RadiusSolar, p.LuminositySolar, p.TemperatureK, sys.AgeGyr, sys.MetallicityFeH));
            if (sys.Companion != null)
                sb.AppendLine(string.Format(c, "  companion: {0} {1} M={2:0.###} at {3:0.###} AU e={4:0.00}",
                    sys.Companion.Layout, sys.Companion.Physics.Kind, sys.Companion.Physics.MassSolar, sys.Companion.Orbit.SemiMajorAxisM / Units.AU, sys.Companion.Orbit.Eccentricity));
            sb.AppendLine(string.Format(c, "  frost line {0:0.##} AU, habitable zone {1:0.###}-{2:0.###} AU", sys.FrostLineM / Units.AU, sys.HabitableInnerM / Units.AU, sys.HabitableOuterM / Units.AU));
            foreach (var b in sys.Planets) Body(sb, b, "  ");
            foreach (var belt in sys.Belts)
                sb.AppendLine(string.Format(c, "  {0}: {1:0.##}-{2:0.##} AU", belt.Name, belt.InnerM / Units.AU, belt.OuterM / Units.AU));
            SmallBodies(sb, sys);
            return sb.ToString();
        }

        private static void Body(StringBuilder sb, BodyData b, string indent)
        {
            var c = CultureInfo.InvariantCulture;
            bool moon = b.Id.Depth > 1;
            string dist = moon ? string.Format(c, "a={0:0} km", b.Orbit.SemiMajorAxisM / 1000) : string.Format(c, "a={0:0.###} AU", b.Orbit.SemiMajorAxisM / Units.AU);
            string atm = b.Atmosphere == null ? "no atm" : string.Format(c, "atm {0:0.#} kPa H={1:0.#} km{2}", b.Atmosphere.SurfacePressureKPa, b.Atmosphere.ScaleHeightM / 1000, b.Atmosphere.HasOxygen ? " O2" : "");
            sb.AppendLine(string.Format(c, "{0}{1}{2}: {3} {4} e={5:0.000} i={13:0.##} deg node={14:0} deg M={6:0.####} Mearth R={7:0} km Teq={8:0} K rot={9:0.#} h{10} {11}{12}",
                indent, b.CatalogName, b.ProperName != null ? " \"" + b.ProperName + "\"" : "", b.Kind, dist, b.Orbit.Eccentricity,
                b.MassKg / Units.EarthMass, b.RadiusM / 1000, b.EquilibriumTempK, b.RotationPeriodS / 3600, b.TidallyLocked ? " locked" : "", atm,
                b.Rings != null ? " rings" : "", b.Orbit.InclinationRad * 180 / Math.PI, b.Orbit.AscendingNodeRad * 180 / Math.PI));
            foreach (var m in b.Moons) Body(sb, m, indent + "    ");
        }

        private static void SmallBodies(StringBuilder sb, StarSystemData sys)
        {
            var c = CultureInfo.InvariantCulture;
            var gen = new SmallBodyGenerator();
            SmallBodyCatalog cat = gen.Catalog(sys);
            foreach (var a in cat.Asteroids)
                sb.AppendLine(string.Format(c, "  asteroid {0}{1}: {2} {3} D={4:0} km a={5:0.###} AU e={6:0.000} i={7:0.#} deg albedo={8:0.00} rot={9:0.#} h",
                    a.Name, a.IsDwarfPlanet ? " (dwarf planet)" : "", a.Group, a.Composition, a.DiameterM / 1000, a.Orbit.SemiMajorAxisM / Units.AU,
                    a.Orbit.Eccentricity, a.Orbit.InclinationRad * 180 / Math.PI, a.Albedo, a.RotationPeriodS / 3600));
            foreach (var k in cat.Comets)
                sb.AppendLine(string.Format(c, "  comet {0}: {1} D={2:0.#} km q={3:0.###} AU Q={4:0.#} AU i={5:0} deg active inside {6:0.##} AU{7}",
                    k.Name, k.Family, k.NucleusDiameterM / 1000, k.Orbit.PeriapsisM / Units.AU, k.Orbit.ApoapsisM / Units.AU,
                    k.Orbit.InclinationRad * 180 / Math.PI, k.ActivityRadiusM / Units.AU, k.BecomesActive ? "" : " (never active)"));
            var line = new StringBuilder("  spawnable:");
            for (int i = 0; i < 4; i++)
            {
                SpaceObjectData? o = gen.SpaceObject(sys, i, comet: false);
                if (o != null) line.Append(string.Format(c, " {0}/{1}/{2:0.##}AU", o.Group, o.SizeClass, o.Orbit.SemiMajorAxisM / Units.AU));
            }
            for (int i = 0; i < 2; i++)
            {
                SpaceObjectData? o = gen.SpaceObject(sys, i, comet: true);
                if (o != null) line.Append(string.Format(c, " comet {0}/{1}/q={2:0.##}AU", o.Family, o.SizeClass, o.Orbit.PeriapsisM / Units.AU));
            }
            sb.AppendLine(line.ToString());
        }

        /// <summary>--constellations &lt;seed hex&gt; &lt;x.y.z&gt; [radius]: the sky from the centre of a sector.</summary>
        public static int Constellations(string[] args)
        {
            var c = CultureInfo.InvariantCulture;
            ulong seed = ulong.Parse(args[1], NumberStyles.AllowHexSpecifier, c);
            if (!SectorCoord.TryParse(args[2], out SectorCoord home)) throw new ArgumentException("bad sector " + args[2]);
            int r = args.Length > 3 ? int.Parse(args[3], c) : 3;
            var sectors = new System.Collections.Generic.List<SectorCoord>();
            for (int x = -r; x <= r; x++)
                for (int y = -r; y <= r; y++)
                    for (int z = -r; z <= r; z++)
                        sectors.Add(new SectorCoord(home.X + x, home.Y + y, home.Z + z));
            var origin = GalaxyPosition.CentreOf(home, GalaxyParameters.Default);
            var sky = new VisibleStarQuery(new SectorGenerator(seed, GalaxyParameters.Default))
                .Run(new VisibleStarRequest(origin, sectors, 6.0, 2000));
            var map = ConstellationMap.Build(sky, seed);
            Console.WriteLine(string.Format(c, "{0} stars to mag 6, {1} constellations", sky.Stars.Count, map.Constellations.Count));
            foreach (var k in map.Constellations)
            {
                Console.WriteLine(string.Format(c, "{0}: {1} stars, {2} lines", k.DisplayName, k.Stars.Count, k.Lines.Count));
                foreach (var s in k.Stars) Console.WriteLine(string.Format(c, "    {0,-22} mag {1:0.0}  {2}", s.Designation, s.ApparentMagnitude, s.Id));
            }
            return 0;
        }

        /// <summary>--deepsky &lt;seed hex&gt; &lt;x.y.z&gt; [radius]: nebulae, remnants and clusters in a cube of sectors.</summary>
        public static int DeepSky(string[] args)
        {
            var c = CultureInfo.InvariantCulture;
            ulong seed = ulong.Parse(args[1], NumberStyles.AllowHexSpecifier, c);
            if (!SectorCoord.TryParse(args[2], out SectorCoord home)) throw new ArgumentException("bad sector " + args[2]);
            int r = args.Length > 3 ? int.Parse(args[3], c) : 4;
            var gen = new DeepSkyGenerator(seed, GalaxyParameters.Default);
            var counts = new System.Collections.Generic.SortedDictionary<string, int>(StringComparer.Ordinal);
            for (int x = -r; x <= r; x++)
                for (int y = -r; y <= r; y++)
                    for (int z = -r; z <= r; z++)
                        foreach (var o in gen.Generate(new SectorCoord(home.X + x, home.Y + y, home.Z + z)))
                        {
                            counts[o.Kind.ToString()] = counts.TryGetValue(o.Kind.ToString(), out int n) ? n + 1 : 1;
                            Console.WriteLine(string.Format(c, "{0,-17} {1,-28} R={2,6:0.0} ly L={3,9:0.#} Lsun age={4,10:0.###E0} yr{5}{6}{7}  {8}",
                                o.Kind, o.Name, o.RadiusLy, o.LuminositySolar, o.AgeYears,
                                o.MemberCount > 0 ? " stars=" + o.MemberCount.ToString(c) : "",
                                o.Opacity > 0 ? string.Format(c, " opacity={0:0.00}", o.Opacity) : "",
                                o.HasPulsar ? string.Format(c, " pulsar {0:0.000} s", o.PulsarPeriodS) : "", o.Address));
                        }
            int side = 2 * r + 1;
            Console.WriteLine(string.Format(c, "{0}^3 sectors around {1}; {2} globulars in the galaxy", side, home, gen.GlobularClusters.Count));
            foreach (var kv in counts) Console.WriteLine("  " + kv.Key + ": " + kv.Value.ToString(c));
            return 0;
        }

        /// <summary>--regions &lt;seed text&gt;: the seed, generated core and arm names, and a ring of sample regions.</summary>
        public static int Regions(string seedText)
        {
            if (!GalaxySeed.TryParse(seedText, out ulong seed)) seed = GalaxySeed.Random();
            var map = new RegionMap(seed, GalaxyParameters.Default);
            Console.WriteLine("seed " + GalaxySeed.Format(seed));
            Console.WriteLine("core: " + map.CoreName + " Core");
            for (int j = 0; j < GalaxyParameters.Default.ArmCount; j++) Console.WriteLine("arm " + (j + 1) + ": " + map.ArmName(j) + " Arm");
            for (int deg = 0; deg < 360; deg += 30)
            {
                double a = deg * Math.PI / 180;
                Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "  27000 ly @ {0,3} deg: {1}", deg,
                    map.Classify(27000 * Math.Cos(a), 27000 * Math.Sin(a), 0).FullName));
            }
            return 0;
        }

        public static int Run(string[] args)
        {
            // --system <seed hex> <x.y.z> <first index> [count]
            ulong seed = ulong.Parse(args[1], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
            if (!SectorCoord.TryParse(args[2], out SectorCoord sector)) throw new ArgumentException("bad sector " + args[2]);
            int first = int.Parse(args[3], CultureInfo.InvariantCulture);
            int count = args.Length > 4 ? int.Parse(args[4], CultureInfo.InvariantCulture) : 1;
            var sectors = new SectorGenerator(seed, GalaxyParameters.Default);
            var systems = new SystemGenerator(GalaxyParameters.Default);
            for (int i = first; i < first + count; i++) Console.WriteLine(Render(systems.Generate(sectors.GenerateStar(sector, i))));
            return 0;
        }
    }
}
