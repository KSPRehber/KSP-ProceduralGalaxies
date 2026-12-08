#if PG_AGENT_BRIDGE
using System;
using System.Collections.Generic;
using System.Globalization;
using ProceduralGalaxies.Experimental;
using ProceduralGalaxies.Pool;

namespace ProceduralGalaxies.Dev
{
    /// <summary>
    /// EXPERIMENT exp-root routes (<see cref="OriginRoot"/>), driven by <c>tools/ingame/exproot.py</c>:
    /// <list type="bullet">
    /// <item>GET /origin: whether the placeholder root exists, the stock patches, the layout, every star's place (from the
    /// origin, from Kerbol, in world coordinates), what stock reads as the Sun and as the tree's root, the ships in the gap,
    /// and the active vessel's coordinates with the double spacing at each.</item>
    /// <item>POST /origin/move {anchor: kerbol | 0 | 1 | body name, distanceM}: the origin move (Tracking Station only).</item>
    /// </list>
    /// </summary>
    internal static class OriginProbe
    {
        public static object Dispatch(string method, string path, IDictionary<string, object> body)
        {
            switch (method + " " + path)
            {
                case "GET /origin": return State();
                case "POST /origin/move": return Move(body);
                case "POST /origin/place-gap": return PlaceGap(body);
                case "GET /origin/printtime": return PrintTimes();
                default: return null;
            }
        }

        private static Dictionary<string, object> State()
        {
            var d = new Dictionary<string, object>
            {
                { "enabled", OriginRoot.Enabled },
                { "exists", OriginRoot.Body != null },
                { "patchesOk", OriginRoot.PatchesOk },
                { "anchor", OriginRoot.Anchor },
                { "layoutId", OriginRoot.LayoutId },
                { "last", OriginRoot.Last },
                { "scene", HighLogic.LoadedScene.ToString() },
            };
            var patches = new Dictionary<string, object>();
            foreach (var kv in OriginRoot.Replaced) patches[kv.Key] = kv.Value;
            d["patches"] = patches;
            Planetarium p = Planetarium.fetch;
            d["planetariumSun"] = p != null && p.Sun != null ? p.Sun.bodyName : null;
            d["treeRoot"] = OriginRoot.TreeRoot(p)?.bodyName;
            d["currentMainBody"] = p != null && p.CurrentMainBody != null ? p.CurrentMainBody.bodyName : null;
            d["sunInstance"] = Sun.Instance != null && Sun.Instance.sun != null ? Sun.Instance.sun.bodyName : null;
            d["bodies"] = FlightGlobals.Bodies.Count;
            CelestialBody origin = OriginRoot.Body;
            if (origin != null)
                d["origin"] = new Dictionary<string, object>
                {
                    { "name", origin.bodyName }, { "index", origin.flightGlobalsIndex }, { "mu", origin.gravParameter },
                    { "radius", origin.Radius }, { "soi", origin.sphereOfInfluence }, { "worldPosM", origin.position.magnitude },
                    { "children", Names(origin.orbitingBodies) },
                };
            CelestialBody kerbol = FlightGlobals.Bodies[0];
            var stars = new List<object>();
            var list = origin != null ? OriginRoot.Stars() : new List<CelestialBody> { kerbol };
            if (origin == null)
                foreach (PoolSlot s in PoolRegistry.Slots)
                    if (s.Definition.Role == Core.Ksp.SlotRole.ProxyStar && s.Body != null) list.Add(s.Body);
            foreach (CelestialBody s in list)
            {
                var row = new Dictionary<string, object>
                {
                    { "name", s.bodyName },
                    { "parent", s.referenceBody != null ? s.referenceBody.bodyName : null },
                    { "worldPosM", s.position.magnitude },
                    { "fromKerbolM", (s.position - kerbol.position).magnitude },
                    { "soi", s.sphereOfInfluence },
                    { "shown", s.gameObject.activeSelf },
                };
                if (origin != null) row["fromOriginM"] = (s.position - origin.position).magnitude;
                if (s.orbit != null)
                {
                    row["sma"] = s.orbit.semiMajorAxis;
                    row["periodS"] = s.orbit.period;
                    row["orbitSpeed"] = s.orbit.getOrbitalVelocityAtUT(Planetarium.GetUniversalTime()).magnitude;
                }
                stars.Add(row);
            }
            d["stars"] = stars;
            var gap = new List<object>();
            if (origin != null)
                foreach (Vessel v in FlightGlobals.Vessels)
                    if (v != null && v.orbit != null && v.orbit.referenceBody == origin)
                        gap.Add(new Dictionary<string, object> { { "name", v.vesselName }, { "pid", v.id.ToString("N") }, { "fromOriginM", v.orbit.getRelativePositionAtUT(Planetarium.GetUniversalTime()).magnitude } });
            d["gap"] = gap;
            Vessel a = FlightGlobals.ActiveVessel;
            if (a != null && HighLogic.LoadedSceneIsFlight)
            {
                Vector3d w = a.GetWorldPos3D();
                CelestialBody mb = a.mainBody;
                var av = new Dictionary<string, object>
                {
                    { "name", a.vesselName }, { "mainBody", mb != null ? mb.bodyName : null }, { "situation", a.situation.ToString() },
                    { "packed", a.packed }, { "altitude", a.altitude }, { "heightFromTerrain", a.heightFromTerrain },
                    { "srfSpeed", a.srfSpeed }, { "worldPosM", w.magnitude },
                    { "fromMainBodyM", mb != null ? (w - mb.position).magnitude : double.NaN },
                    { "mainBodyWorldPosM", mb != null ? mb.position.magnitude : double.NaN },
                    { "fromKerbolM", (w - kerbol.position).magnitude },
                    { "distanceToSun", a.distanceToSun },
                };
                if (origin != null) av["fromOriginM"] = (w - origin.position).magnitude;
                if (a.orbit != null)
                {
                    av["sma"] = a.orbit.semiMajorAxis;
                    av["ecc"] = a.orbit.eccentricity;
                    av["refBody"] = a.orbit.referenceBody != null ? a.orbit.referenceBody.bodyName : null;
                }
                var near = new List<object>();
                foreach (Vessel o in FlightGlobals.VesselsLoaded)
                    if (o != null && o != a)
                        near.Add(new Dictionary<string, object> { { "name", o.vesselName }, { "distanceM", (o.GetWorldPos3D() - w).magnitude }, { "packed", o.packed } });
                av["nearby"] = near;
                av["parts"] = a.parts != null ? a.parts.Count : -1;
                av["ulpAtKerbolM"] = Ulp((w - kerbol.position).magnitude);
                if (origin != null) av["ulpAtOriginM"] = Ulp((w - origin.position).magnitude);
                d["active"] = av;
            }
            return d;
        }

        private static Dictionary<string, object> Move(IDictionary<string, object> body)
        {
            string anchorText = Str(body, "anchor") ?? "kerbol";
            double dist = Num(body, "distanceM", double.NaN);
            CelestialBody anchor = null;
            if (anchorText == "kerbol" || anchorText == "Kerbol") anchor = FlightGlobals.Bodies[0];
            else if (int.TryParse(anchorText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int g)) anchor = PoolRegistry.ProxyOf(g)?.Body;
            else anchor = FlightGlobals.Bodies.Find(b => b.bodyName == anchorText);
            if (anchor == null) return Refuse("No anchor '" + anchorText + "'.");
            string why = OriginRoot.WhyNotMove();
            if (why != null) return Refuse(why);
            string result = OriginRoot.Move(anchor, double.IsNaN(dist) ? (double?)null : dist);
            var d = State();
            d["ok"] = result == OriginRoot.Last;
            d["result"] = result;
            return d;
        }

        /// <summary>
        /// POST /origin/place-gap {names: "A,B", star: 0 | 1 | kerbol, offsetM, spacingM}: the named vessels (orbiting the
        /// origin) put offsetM beyond the star (away from the origin), spacingM apart, moving with the star (Tracking Station).
        /// </summary>
        private static Dictionary<string, object> PlaceGap(IDictionary<string, object> body)
        {
            string why = OriginRoot.WhyNotMove();
            if (why != null) return Refuse(why);
            string starText = Str(body, "star") ?? "0";
            CelestialBody star = starText == "kerbol" ? FlightGlobals.Bodies[0]
                : int.TryParse(starText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int g) ? PoolRegistry.ProxyOf(g)?.Body : null;
            if (star == null || star.orbit == null) return Refuse("No star '" + starText + "' orbiting the origin.");
            double offset = Num(body, "offsetM", 5e12), spacing = Num(body, "spacingM", 100);
            double ut = Planetarium.GetUniversalTime();
            Vector3d sp = star.orbit.getRelativePositionAtUT(ut);
            Vector3d sv = star.orbit.getOrbitalVelocityAtUT(ut);
            Vector3d out1 = sp.normalized;
            Vector3d side = Vector3d.Cross(new Vector3d(0, 0, 1), out1).normalized;
            var placed = new List<object>();
            int i = 0;
            foreach (string name in (Str(body, "names") ?? "").Split(','))
            {
                Vessel v = FlightGlobals.Vessels.Find(x => x != null && x.vesselName == name.Trim());
                if (v == null || v.orbit == null) { placed.Add(name + ": not found"); continue; }
                Vector3d pos = sp + out1 * offset + side * (spacing * i);
                v.orbit.UpdateFromStateVectors(pos, sv, OriginRoot.Body, ut);
                if (v.orbitDriver != null) v.orbitDriver.updateFromParameters();
                if (v.protoVessel != null) v.protoVessel.orbitSnapShot = new OrbitSnapshot(v.orbit);
                placed.Add(new Dictionary<string, object> { { "name", v.vesselName }, { "fromOriginM", pos.magnitude }, { "ref", v.orbit.referenceBody.bodyName } });
                i++;
            }
            return new Dictionary<string, object> { { "ok", true }, { "placed", placed } };
        }

        /// <summary>R4: stock's date formatter on long times (2e16 s and up overflowed it before DateOverflow).</summary>
        private static Dictionary<string, object> PrintTimes()
        {
            var d = new Dictionary<string, object>();
            foreach (double t in new[] { 1e12, 2e16, 1e18, 1e22 })
            {
                try { d[t.ToString("G3", CultureInfo.InvariantCulture)] = KSPUtil.PrintTime(t, 3, false); }
                catch (Exception e) { d[t.ToString("G3", CultureInfo.InvariantCulture)] = "threw " + e.GetType().Name; }
            }
            return d;
        }

        private static double Ulp(double x)
        {
            if (!(x > 0) || double.IsInfinity(x)) return 0;
            long bits = BitConverter.DoubleToInt64Bits(x);
            return BitConverter.Int64BitsToDouble(bits + 1) - x;
        }

        private static List<string> Names(List<CelestialBody> bodies)
        {
            var list = new List<string>();
            if (bodies != null) foreach (CelestialBody b in bodies) list.Add(b != null ? b.bodyName : "null");
            return list;
        }

        private static string Str(IDictionary<string, object> body, string key) =>
            body != null && body.TryGetValue(key, out object v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : null;

        private static double Num(IDictionary<string, object> body, string key, double fallback) =>
            double.TryParse(Str(body, key), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : fallback;

        private static Dictionary<string, object> Refuse(string reason) => new Dictionary<string, object> { { "ok", false }, { "reason", reason } };
    }
}
#endif
