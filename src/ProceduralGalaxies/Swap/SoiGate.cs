using System.Collections.Generic;
using System.Text;
using ProceduralGalaxies.Core.Flight;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Sky;
using ProceduralGalaxies.Core.Systems;
using ProceduralGalaxies.Pool;

namespace ProceduralGalaxies.Swap
{
    /// <summary>
    /// Flying plan FD20 in the plugin: a system may be loaded only if its star's sphere of influence meets no other shown
    /// star's (Kerbol's and the other slot groups' systems; the group the load goes into is being replaced). Each SOI comes
    /// from <see cref="GalaxyObjects.SphereOfInfluenceM"/>, so the galactic centre's 5e13 m exception (deep-sky plan DS11)
    /// is the one that counts. At real spacing generated stars never meet: star positions are stored to 0.001 ly.
    /// </summary>
    internal static class SoiGate
    {
        private static string lastKey, lastWhy;

        /// <summary>The plain reason a load of <paramref name="star"/> into <paramref name="group"/> is refused, or null.</summary>
        internal static string WhyNot(GalaxyScenario sc, Vbid star, int group)
        {
            if (sc == null || star == null) return null;
            var shownIds = new List<Vbid> { star, HomeSystem.Id(sc.Seed) };
            for (int g = 0; g < PoolRegistry.GroupCount; g++)
            {
                Vbid other = g == group ? null : sc.SystemIn(g);
                if (other != null && !HomeSystem.IsHome(other) && !other.Equals(star)) shownIds.Add(other);
            }

            var key = new StringBuilder(sc.DensityPerMille.ToString());
            foreach (Vbid id in shownIds) key.Append('|').Append(id);
            string k = key.ToString();
            if (k == lastKey) return lastWhy; // asked every frame by the buttons that show it

            var parameters = new GalaxyParameters(densityPerMille: sc.DensityPerMille);
            var generator = new SectorGenerator(sc.Seed, parameters);
            var shown = new List<ShownStar>();
            foreach (Vbid id in shownIds) shown.Add(ShownStar.Of(id, GalaxyObjects.PositionOf(generator, id)));

            string why = null;
            foreach (SoiConflict c in SoiSafety.Conflicts(parameters, shown))
            {
                if (!star.Equals(c.A.Id) && !star.Equals(c.B.Id)) continue; // already shown together: not this load's doing
                why = c.Reason(NameOf(generator, parameters, c.A.Id), NameOf(generator, parameters, c.B.Id));
                Log.Warn("FD20: refused loading " + star + ": " + c.A.Id + " and " + c.B.Id + " are " + c.DistanceM.ToString("E3") +
                         " m apart, SOIs " + c.A.SphereOfInfluenceM.ToString("E3") + " + " + c.B.SphereOfInfluenceM.ToString("E3") + " m.");
                break;
            }
            lastKey = k;
            lastWhy = why;
            return why;
        }

        private static string NameOf(SectorGenerator generator, GalaxyParameters parameters, Vbid id)
        {
            if (HomeSystem.IsHome(id)) return "Kerbol";
            if (!GalaxyObjects.TryStar(generator, id, out StarRecord star) || star == null) return id.ToString();
            return GalacticCentre.IsCentre(id) ? GalaxyObjects.CatalogName(star, new RegionMap(generator.Seed, parameters)) : star.CatalogName;
        }
    }
}
