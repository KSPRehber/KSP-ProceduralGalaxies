#if PG_AGENT_BRIDGE
using System;
using System.Collections.Generic;
using System.Globalization;
using ProceduralGalaxies.Core.Flight;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Orbits;
using ProceduralGalaxies.Core.Sky;
using ProceduralGalaxies.Pool;
using UnityEngine;

namespace ProceduralGalaxies.Dev
{
    /// <summary>
    /// Dev routes for the moving root (<see cref="OriginRoot"/>, docs/flying-plan.md step 2), driven by
    /// <c>tools/ingame/fly2.py</c>:
    /// <list type="bullet">
    /// <item>GET /origin: the root, the stock patches, the anchor, every star (its system, place about the root, distance from
    /// Kerbol, the place its layout wants), the ships in the gap, and the active vessel's coordinates.</item>
    /// <item>POST /origin/move {anchor: home | 0 | 1 | a star VBID}: the root move (Tracking Station only).</item>
    /// <item>POST /origin/place-gap {names: "A,B", star: home | 0 | 1, offsetM, spacingM}: the named vessels put into the gap
    /// offsetM beyond the star (away from the root), spacingM apart, moving with it (Tracking Station only).</item>
    /// <item>GET /origin/axis: for each shown star, the angle between where its body is and where the sky draws it, seen from
    /// Kerbol (the layout's frame against KSP's and the sky cube's), plus the raw directions.</item>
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
                case "GET /origin/axis": return Axis();
                default: return null;
            }
        }

        private static Dictionary<string, object> State()
        {
            double ut = Planetarium.GetUniversalTime();
            var d = new Dictionary<string, object>
            {
                { "exists", OriginRoot.Body != null },
                { "patchesOk", OriginRoot.PatchesOk },
                { "anchor", OriginRoot.Anchor?.ToText() },
                { "anchorText", OriginRoot.Anchor?.ToString() },
                { "last", OriginRoot.Last },
                { "migrated", OriginRoot.LastMigrated },
                { "scene", HighLogic.LoadedScene.ToString() },
                { "poolVersion", PoolLayout.Version },
            };
            var patches = new Dictionary<string, object>();
            foreach (var kv in OriginRoot.Replaced) patches[kv.Key] = kv.Value;
            d["patches"] = patches;
            Planetarium p = Planetarium.fetch;
            d["planetariumSun"] = p != null && p.Sun != null ? p.Sun.bodyName : null;
            d["treeRoot"] = OriginRoot.TreeRoot(p)?.bodyName;
            d["sunInstance"] = Sun.Instance != null && Sun.Instance.sun != null ? Sun.Instance.sun.bodyName : null;
            d["bodies"] = FlightGlobals.Bodies.Count;
            d["orbitRenderers"] = new Dictionary<string, object>
            {
                { "waiting", StockFixes.OrbitRendererDeferredStart.Waiting },
                { "deferred", StockFixes.OrbitRendererDeferredStart.DeferredTotal },
                { "started", StockFixes.OrbitRendererDeferredStart.RunTotal },
            };
            CelestialBody origin = OriginRoot.Body;
            if (origin != null)
                d["origin"] = new Dictionary<string, object>
                {
                    { "name", origin.bodyName }, { "index", origin.flightGlobalsIndex }, { "mu", origin.gravParameter },
                    { "soi", origin.sphereOfInfluence }, { "children", Names(origin.orbitingBodies) },
                };
            CelestialBody kerbol = FlightGlobals.Bodies[0];
            var stars = new List<object>();
            GalaxyLayout layout = OriginRoot.Anchor != null ? OriginRoot.Layout(OriginRoot.Anchor) : null;
            foreach (CelestialBody s in OriginRoot.Stars())
            {
                Vbid id = OriginRoot.IdOf(s);
                var row = new Dictionary<string, object>
                {
                    { "name", s.bodyName }, { "system", id?.ToString() },
                    { "parent", s.referenceBody != null ? s.referenceBody.bodyName : null },
                    { "fromKerbolM", (s.position - kerbol.position).magnitude }, { "soi", s.sphereOfInfluence },
                    { "shown", s.gameObject.activeSelf },
                };
                if (s.orbit != null && origin != null)
                {
                    Vector3d at = OriginRoot.ReadPos(s.orbit, ut);
                    row["fromRootM"] = at.magnitude;
                    row["speed"] = OriginRoot.ReadVel(s.orbit, ut).magnitude;
                    if (layout != null && id != null)
                    {
                        Double3 want = layout.PositionM(OriginRoot.PositionOf(id));
                        row["wantFromRootM"] = want.Length;
                        row["offTargetM"] = (at - new Vector3d(want.X, want.Y, want.Z)).magnitude;
                        row["driftAllowanceM"] = OriginRoot.DriftAllowanceM(s, ut);
                    }
                }
                stars.Add(row);
            }
            d["stars"] = stars;
            var gap = new List<object>();
            if (origin != null)
                foreach (Vessel v in FlightGlobals.Vessels)
                    if (v != null && v.orbit != null && v.orbit.referenceBody == origin)
                    {
                        CelestialBody near = OriginRoot.NearestShownStar(v.GetWorldPos3D());
                        var row = new Dictionary<string, object>
                        {
                            { "name", v.vesselName }, { "pid", v.id.ToString("N") }, { "fromRootM", OriginRoot.ReadPos(v.orbit, ut).magnitude },
                            { "sunBody", Stars.ActiveStar.ForVessel(v)?.bodyName },
                            { "nearestStar", near?.bodyName },
                            { "nearestStarM", NearestM(v.GetWorldPos3D()) },
                        };
                        // The gap carry keeps a ship's place and velocity relative to its star (FD17/FD18): the tests compare
                        // these across root moves (both orbits are about the root, so their differences are star-relative).
                        if (near != null && near.orbit != null && near.referenceBody == origin)
                        {
                            Vector3d rp = OriginRoot.ReadPos(v.orbit, ut) - OriginRoot.ReadPos(near.orbit, ut);
                            Vector3d rv = OriginRoot.ReadVel(v.orbit, ut) - OriginRoot.ReadVel(near.orbit, ut);
                            row["relStar"] = OriginRoot.IdOf(near)?.ToString() ?? near.bodyName;
                            row["relUt"] = ut;
                            row["relPos"] = new[] { rp.x, rp.y, rp.z };
                            row["relVel"] = new[] { rv.x, rv.y, rv.z };
                        }
                        gap.Add(row);
                    }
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
                    { "srfSpeed", a.srfSpeed }, { "fromKerbolM", (w - kerbol.position).magnitude },
                    { "fromRootM", origin != null ? (w - origin.position).magnitude : double.NaN },
                    { "distanceToSun", a.distanceToSun }, { "sunBody", Stars.ActiveStar.ForVessel(a)?.bodyName },
                    { "parts", a.parts != null ? a.parts.Count : -1 },
                };
                if (a.orbit != null)
                {
                    av["sma"] = a.orbit.semiMajorAxis;
                    av["ecc"] = a.orbit.eccentricity;
                    av["refBody"] = a.orbit.referenceBody != null ? a.orbit.referenceBody.bodyName : null;
                }
                var near = new List<object>();
                foreach (Vessel o in FlightGlobals.VesselsLoaded)
                    if (o != null && o != a)
                        near.Add(new Dictionary<string, object> { { "name", o.vesselName }, { "distanceM", (o.GetWorldPos3D() - w).magnitude } });
                av["nearby"] = near;
                d["active"] = av;
            }
            return d;
        }

        private static LayoutAnchor AnchorFrom(string text)
        {
            if (text == null || text == "home" || text == "kerbol") return OriginRoot.HomeAnchorOrNull();
            if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int g))
            {
                Vbid id = OriginRoot.IdOf(PoolRegistry.ProxyOf(g)?.Body);
                return id != null ? OriginRoot.AnchorOnStar(id) : null;
            }
            return Vbid.TryParse(text, out Vbid v) && v != null ? OriginRoot.AnchorOnStar(v) : null;
        }

        private static Dictionary<string, object> Move(IDictionary<string, object> body)
        {
            string why = OriginRoot.WhyNotMove();
            if (why != null) return Refuse(why);
            string text = Str(body, "anchor");
            LayoutAnchor anchor = AnchorFrom(text);
            if (anchor == null) return Refuse("No anchor '" + text + "' (home, a group index showing a system, or a star VBID).");
            string result = OriginRoot.MoveTo(anchor, HighLogic.CurrentGame?.flightState?.protoVessels, "dev route");
            Dictionary<string, object> d = State();
            d["ok"] = true;
            d["moved"] = result != null;
            d["result"] = result;
            return d;
        }

        private static Dictionary<string, object> PlaceGap(IDictionary<string, object> body)
        {
            string why = OriginRoot.WhyNotMove();
            if (why != null) return Refuse(why);
            string starText = Str(body, "star") ?? "0";
            CelestialBody star = starText == "home" || starText == "kerbol" ? FlightGlobals.Bodies[0]
                : int.TryParse(starText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int g) ? PoolRegistry.ProxyOf(g)?.Body : null;
            if (star == null || star.orbit == null || star.referenceBody != OriginRoot.Body) return Refuse("No star '" + starText + "' orbiting the root.");
            double offset = Num(body, "offsetM", 5e12), spacing = Num(body, "spacingM", 100);
            double ut = Planetarium.GetUniversalTime();
            Vector3d sp = OriginRoot.ReadPos(star.orbit, ut);
            Vector3d sv = OriginRoot.ReadVel(star.orbit, ut);
            Vector3d out1 = sp.normalized;
            Vector3d side = Vector3d.Cross(new Vector3d(0, 0, 1), out1).normalized;
            var placed = new List<object>();
            int i = 0;
            foreach (string name in (Str(body, "names") ?? "").Split(','))
            {
                Vessel v = FlightGlobals.Vessels.Find(x => x != null && x.vesselName == name.Trim());
                if (v == null || v.orbit == null) { placed.Add(name + ": not found"); continue; }
                Vector3d pos = sp + out1 * offset + side * (spacing * i);
                v.orbit.UpdateFromFixedVectors(pos, sv, OriginRoot.Body, ut);
                if (v.orbitDriver != null) v.orbitDriver.updateFromParameters();
                if (v.protoVessel != null) v.protoVessel.orbitSnapShot = new OrbitSnapshot(v.orbit);
                placed.Add(new Dictionary<string, object> { { "name", v.vesselName }, { "fromRootM", pos.magnitude }, { "ref", v.orbit.referenceBody.bodyName } });
                i++;
            }
            return new Dictionary<string, object> { { "ok", true }, { "placed", placed } };
        }

        /// <summary>
        /// The layout writes positions in the orbital-element frame (+z north) as home's sky frame, and the sky cube stores
        /// <c>ToCube(SkyFrame.Home · g)</c> turned by the cube's own rotation. Seen from Kerbol, each shown star's body should
        /// sit where the sky draws its point: this reports the angle between them, and between the body's element-frame
        /// direction and the layout's.
        /// </summary>
        private static Dictionary<string, object> Axis()
        {
            if (OriginRoot.Body == null || OriginRoot.Anchor == null) return Refuse("No root or no layout.");
            double ut = Planetarium.GetUniversalTime();
            CelestialBody kerbol = FlightGlobals.Bodies[0];
            GalaxyLayout layout = OriginRoot.Layout(OriginRoot.Anchor);
            Double3 home = layout.PositionM(OriginRoot.PositionOf(OriginRoot.HomeId));
            Transform cube = GalaxyCubeControl.Instance != null ? GalaxyCubeControl.Instance.transform : null;
            var rows = new List<object>();
            foreach (CelestialBody s in OriginRoot.Stars())
            {
                Vbid id = OriginRoot.IdOf(s);
                if (id == null || s == kerbol) continue;
                Double3 l = layout.PositionM(OriginRoot.PositionOf(id)) - home;
                Vector3d layoutDir = new Vector3d(l.X, l.Y, l.Z).normalized;
                Vector3d elementDir = (OriginRoot.ReadPos(s.orbit, ut) - OriginRoot.ReadPos(kerbol.orbit, ut)).normalized;
                Vector3d worldDir = (s.position - kerbol.position).normalized;
                var row = new Dictionary<string, object>
                {
                    { "star", s.bodyName }, { "system", id.ToString() },
                    { "layoutVsElementDeg", Angle(layoutDir, elementDir) },
                    { "layoutDir", Vec(layoutDir) }, { "elementDir", Vec(elementDir) }, { "worldDir", Vec(worldDir) },
                };
                if (cube != null)
                {
                    Double3 c = SkyFrame.ToCube(new Double3(layoutDir.x, layoutDir.y, layoutDir.z));
                    Vector3 skyWorld = cube.rotation * new Vector3((float)c.X, (float)c.Y, (float)c.Z);
                    row["skyWorldDir"] = Vec(new Vector3d(skyWorld.x, skyWorld.y, skyWorld.z));
                    row["bodyVsSkyDeg"] = Angle(worldDir, new Vector3d(skyWorld.x, skyWorld.y, skyWorld.z).normalized);
                }
                rows.Add(row);
            }
            return new Dictionary<string, object> { { "ok", true }, { "anchor", OriginRoot.Anchor.ToString() }, { "cube", cube != null }, { "stars", rows } };
        }

        private static double NearestM(Vector3d w)
        {
            CelestialBody s = OriginRoot.NearestShownStar(w);
            return s != null ? (s.position - w).magnitude : double.NaN;
        }

        private static double Angle(Vector3d a, Vector3d b) => Math.Acos(Math.Max(-1, Math.Min(1, Vector3d.Dot(a, b)))) * 180 / Math.PI;

        private static List<object> Vec(Vector3d v) => new List<object> { v.x, v.y, v.z };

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
