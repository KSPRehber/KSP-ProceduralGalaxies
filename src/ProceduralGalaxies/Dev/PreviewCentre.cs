#if PG_AGENT_BRIDGE
using System.Collections.Generic;
using System.Globalization;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Systems;
using ProceduralGalaxies.Pool;

namespace ProceduralGalaxies.Dev
{
    /// <summary>
    /// PREVIEW ONLY (branch preview-central-bh, never merged): loads the galactic centre's black hole into a slot group so
    /// the owner can look at it in the Tracking Station (docs/deep-sky-plan.md step 8, Core on branch central-black-hole).
    /// Launch with <c>PG_PROXY_DISTANCE=1e15</c> so its 5e13 m sphere of influence stays far from Kerbol.
    /// <list type="bullet">
    /// <item>POST /preview/centre {group = 0}: loads the centre through the normal loader (as POST /gmap/load does).</item>
    /// <item>GET /preview/centre: the centre's VBID and, when shown, its star and S2 as KSP has them.</item>
    /// </list>
    /// </summary>
    internal static class PreviewCentre
    {
        public static object Dispatch(string method, string path, IDictionary<string, object> body)
        {
            if (path != "/preview/centre") return null;
            GalaxyScenario sc = GalaxyScenario.Instance;
            if (sc == null || !sc.IsInitialized) return new Dictionary<string, object> { { "ok", false }, { "reason", "No galaxy in this save." } };
            Vbid centre = GalacticCentre.Id(sc.Seed);
            if (method == "POST")
            {
                var load = new Dictionary<string, object> { { "star", centre.ToString() } };
                if (body != null && body.TryGetValue("group", out object g) && g != null) load["group"] = g.ToString();
                return MapProbe.Dispatch("POST", "/gmap/load", load);
            }
            if (method != "GET") return null;
            var d = new Dictionary<string, object>
            {
                { "ok", true }, { "centre", centre.ToString() }, { "proxyDistanceM", PoolLayout.ProxyDistanceM },
                { "horizonRadiusRealM", GalacticCentre.HorizonRadiusM },
            };
            var bodies = new List<object>();
            foreach (PoolSlot slot in PoolRegistry.Slots)
            {
                if (slot?.Body == null || slot.IsParked) continue;
                if (slot.Definition.Role != Core.Ksp.SlotRole.ProxyStar && slot.Definition.Role != Core.Ksp.SlotRole.CompanionStar) continue;
                CelestialBody b = slot.Body;
                var row = new Dictionary<string, object>
                {
                    { "slot", b.name }, { "name", b.displayName }, { "group", slot.Definition.Group }, { "role", slot.Definition.Role.ToString() },
                    { "radiusM", b.Radius }, { "gravParameter", b.gravParameter }, { "soiM", b.sphereOfInfluence },
                };
                Orbit o = b.orbitDriver?.orbit;
                if (o != null)
                    row["orbit"] = new Dictionary<string, object>
                    {
                        { "about", o.referenceBody?.name }, { "smaM", o.semiMajorAxis }, { "ecc", o.eccentricity },
                        { "periapsisM", o.PeR + (o.referenceBody != null ? o.referenceBody.Radius : 0) }, { "apoapsisM", o.ApR + (o.referenceBody != null ? o.referenceBody.Radius : 0) },
                        { "periodS", o.period },
                    };
                bodies.Add(row);
            }
            d["stars"] = bodies;
            d["shown"] = sc.IsLoaded(centre);
            return d;
        }
    }
}
#endif
