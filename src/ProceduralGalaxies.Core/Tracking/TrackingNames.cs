using System.Collections.Generic;
using System.Globalization;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.Tracking
{
    /// <summary>
    /// Generated names of a system's star and bodies by VBID, for parked vessels (whose bodies KSP does not show). Pure and
    /// thread-safe: <see cref="Collect"/> runs on a worker next to the system's generation.
    /// </summary>
    public static class TrackingNames
    {
        /// <summary>Orbit index KspMapper gives an orbiting companion star (<c>star.Child(99)</c>).</summary>
        public const int CompanionChildIndex = 99;

        /// <summary>Generated display name of every body of <paramref name="system"/> (star, companion, planets, moons) by VBID text.</summary>
        public static Dictionary<string, string> Collect(StarSystemData system)
        {
            var names = new Dictionary<string, string>(System.StringComparer.Ordinal);
            Vbid star = system.Star.Id;
            names[star.ToString()] = system.DisplayName;
            if (system.Companion != null) names[star.Child(CompanionChildIndex).ToString()] = system.DisplayName + " B";
            foreach (BodyData planet in system.Planets)
            {
                names[planet.Id.ToString()] = planet.DisplayName;
                foreach (BodyData moon in planet.Moons) names[moon.Id.ToString()] = moon.DisplayName;
            }
            return names;
        }

        /// <summary>
        /// The catalogue designation of a body from its VBID alone, for when its system is not generated yet: "PG x.y.z-i" for
        /// the star, then " b", " c" ... for planets, " B" for the companion star and " I", " II" ... for moons. A system with a
        /// proper name shows that name once generated.
        /// </summary>
        public static string CatalogName(Vbid id)
        {
            string name = "PG " + id.Sector + "-" + id.StarIndex.ToString(CultureInfo.InvariantCulture);
            if (id.Depth == 0) return name;
            int planet = id.OrbitIndex(0);
            name += planet == CompanionChildIndex ? " B" : " " + Names.PlanetLetter(planet);
            for (int level = 1; level < id.Depth; level++) name += " " + Names.MoonNumeral(id.OrbitIndex(level));
            return name;
        }

        /// <summary>A body's place in its system for sorting: empty for the star, [planet], [planet, moon].</summary>
        public static int[] Order(Vbid id)
        {
            var order = new int[id.Depth];
            for (int i = 0; i < order.Length; i++) order[i] = id.OrbitIndex(i);
            return order;
        }
    }
}
