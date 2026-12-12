#if PG_AGENT_BRIDGE
using System;
using System.Collections.Generic;
using System.Globalization;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Flight;
using ProceduralGalaxies.Pool;
using UnityEngine;

namespace ProceduralGalaxies.Dev
{
    /// <summary>
    /// Dev routes for flying plan step 6, the exit tests (<c>tools/ingame/flyexit.py</c>): what docking in deep space needs
    /// without a pilot, and a star search around a far star.
    /// <list type="bullet">
    /// <item><c>GET /fly6/ports</c>: the active vessel's docking ports (state, docked to what), its parts and the loaded
    /// vessels near it.</item>
    /// <item><c>POST /fly6/dock-pose {name, gapM, closingMps}</c>: the loaded vessel <c>name</c> turned so its first free
    /// docking port faces the active vessel's first free port, put <c>gapM</c> in front of it, and moving toward it at
    /// <c>closingMps</c> relative to the active vessel. Stock's docking (the port's acquire and capture) does the rest.</item>
    /// <item><c>POST /fly6/undock</c>: stock's Undock (or UndockSameVessel) on the active vessel's docked port, through the
    /// same method the part menu runs (and so through the re-anchor hold, FD18).</item>
    /// <item><c>POST /fly6/find-around {star, minLy, maxLy, max}</c>: generated stars at that distance from <c>star</c>,
    /// nearest first.</item>
    /// </list>
    /// </summary>
    internal static class ExitProbe
    {
        public static object Dispatch(string method, string path, IDictionary<string, object> body)
        {
            switch (method + " " + path)
            {
                case "GET /fly6/ports": return Ports();
                case "POST /fly6/dock-pose": return DockPose(body);
                case "POST /fly6/undock": return Undock();
                case "POST /fly6/find-around": return FindAround(body);
                default: return null;
            }
        }

        private static List<ModuleDockingNode> Nodes(Vessel v)
        {
            var list = new List<ModuleDockingNode>();
            if (v == null) return list;
            foreach (Part p in v.parts)
                foreach (PartModule m in p.Modules)
                    if (m is ModuleDockingNode n) list.Add(n);
            return list;
        }

        private static ModuleDockingNode FreeNode(Vessel v)
        {
            foreach (ModuleDockingNode n in Nodes(v))
                if (n.otherNode == null && n.nodeTransform != null && (n.state == null || n.state.StartsWith("Ready", StringComparison.Ordinal))) return n;
            return null;
        }

        private static object Ports()
        {
            Vessel a = FlightGlobals.ActiveVessel;
            if (!HighLogic.LoadedSceneIsFlight || a == null) return Refuse("Only in flight.");
            var ports = new List<object>();
            foreach (ModuleDockingNode n in Nodes(a))
                ports.Add(new Dictionary<string, object>
                {
                    { "part", n.part.persistentId }, { "state", n.state }, { "other", n.otherNode != null ? n.otherNode.part.vessel?.vesselName : null },
                    { "otherPart", n.otherNode != null ? (uint?)n.otherNode.part.persistentId : null }, { "sameVessel", n.otherNode != null && n.otherNode.part.vessel == a },
                });
            var near = new List<object>();
            if (FlightGlobals.VesselsLoaded != null)
                foreach (Vessel o in FlightGlobals.VesselsLoaded)
                    if (o != null && o != a)
                        near.Add(new Dictionary<string, object>
                        {
                            { "name", o.vesselName }, { "id", o.id.ToString("N") }, { "parts", o.parts.Count }, { "packed", o.packed },
                            { "distanceM", (o.GetWorldPos3D() - a.GetWorldPos3D()).magnitude }, { "type", o.vesselType.ToString() },
                        });
            return new Dictionary<string, object>
            {
                { "ok", true }, { "vessel", a.vesselName }, { "id", a.id.ToString("N") }, { "parts", a.parts.Count }, { "packed", a.packed },
                { "ports", ports }, { "loadedNear", near }, { "vessels", FlightGlobals.Vessels.Count }, { "lastHeld", Reanchor.LastHeld },
                { "held", Reanchor.Pending != null ? Reanchor.Pending.Action : null },
            };
        }

        private static object DockPose(IDictionary<string, object> body)
        {
            Vessel a = FlightGlobals.ActiveVessel;
            if (!HighLogic.LoadedSceneIsFlight || a == null) return Refuse("Only in flight.");
            string name = Str(body, "name");
            Vessel o = null;
            foreach (Vessel x in FlightGlobals.VesselsLoaded)
                if (x != null && x != a && (x.vesselName == name || x.id.ToString("N") == name)) { o = x; break; }
            if (o == null) return Refuse("No loaded vessel '" + name + "'.");
            if (a.packed || o.packed) return Refuse("Both vessels must be off rails.");
            ModuleDockingNode na = FreeNode(a), no = FreeNode(o);
            if (na == null || no == null) return Refuse("Each vessel needs a free docking port (active " + (na != null) + ", other " + (no != null) + ").");
            double gap = Num(body, "gapM", 0.3), closing = Num(body, "closingMps", 0.05);
            Vector3 fa = na.nodeTransform.forward;
            // Turn the other vessel so its port faces back along the active port's axis, then move it so the ports are gap apart.
            Quaternion turn = Quaternion.FromToRotation(no.nodeTransform.forward, -fa);
            o.SetRotation(turn * o.transform.rotation);
            Vector3d want = (Vector3d)na.nodeTransform.position + (Vector3d)fa * gap;
            Vector3d delta = want - (Vector3d)no.nodeTransform.position;
            o.SetPosition(o.transform.position + (Vector3)delta);
            Vector3 baseVel = a.rootPart != null && a.rootPart.rb != null ? a.rootPart.rb.velocity : Vector3.zero;
            Vector3 vel = baseVel - fa * (float)closing;
            foreach (Part p in o.parts)
                if (p.rb != null)
                {
                    p.rb.velocity = vel;
                    p.rb.angularVelocity = Vector3.zero;
                }
            double gapNow = ((Vector3d)no.nodeTransform.position - (Vector3d)na.nodeTransform.position).magnitude;
            double angle = Vector3.Angle(no.nodeTransform.forward, -fa);
            Log.Info("Fly6 probe: '" + o.vesselName + "' posed " + gapNow.ToString("F3", CultureInfo.InvariantCulture) + " m from '" + a.vesselName + "''s port, closing " +
                     closing.ToString("F3", CultureInfo.InvariantCulture) + " m/s");
            return new Dictionary<string, object>
            {
                { "ok", true }, { "gapM", gapNow }, { "angleDeg", angle }, { "movedM", delta.magnitude }, { "activePort", na.part.persistentId }, { "otherPort", no.part.persistentId },
            };
        }

        private static object Undock()
        {
            Vessel a = FlightGlobals.ActiveVessel;
            if (!HighLogic.LoadedSceneIsFlight || a == null) return Refuse("Only in flight.");
            foreach (ModuleDockingNode n in Nodes(a))
            {
                if (n.otherNode == null) continue;
                // The docker side undocks (stock's part menu shows Undock on both; either works). Same vessel: a re-docked loop.
                bool same = n.otherNode.part.vessel == a && n.state != null && n.state.Contains("SameVessel");
                int parts = a.parts.Count;
                if (same) n.UndockSameVessel();
                else n.Undock();
                return new Dictionary<string, object>
                {
                    { "ok", true }, { "action", same ? "UndockSameVessel" : "Undock" }, { "part", n.part.persistentId }, { "partsBefore", parts },
                    { "partsNow", FlightGlobals.ActiveVessel != null ? FlightGlobals.ActiveVessel.parts.Count : -1 }, { "held", Reanchor.Pending != null },
                };
            }
            return Refuse("No docked port on '" + a.vesselName + "'.");
        }

        private static object FindAround(IDictionary<string, object> body)
        {
            UI.GalaxyContext ctx = UI.GalaxyContext.Get();
            if (ctx == null) return Refuse("No galaxy.");
            string text = Str(body, "star");
            if (text == null || !Vbid.TryParse(text, out Vbid star) || star.Depth != 0) return Refuse("star must be a star VBID.");
            GalaxyPosition? centre = null;
            foreach (StarRecord r in ctx.Stars.Generate(star.Sector))
                if (r.Id.Equals(star)) { centre = GalaxyPosition.Of(r); break; }
            if (centre == null) return Refuse("No star " + star + " in its sector.");
            double min = Num(body, "minLy", 0), max = Num(body, "maxLy", 10);
            int n = (int)Num(body, "max", 10);
            int reach = (int)Math.Ceiling(max / ctx.Parameters.SectorSizeLy);
            var found = new List<KeyValuePair<double, Vbid>>();
            for (int dx = -reach; dx <= reach; dx++)
                for (int dy = -reach; dy <= reach; dy++)
                    for (int dz = -reach; dz <= reach; dz++)
                    {
                        var sector = new SectorCoord(star.Sector.X + dx, star.Sector.Y + dy, star.Sector.Z + dz);
                        foreach (StarRecord r in ctx.Stars.Generate(sector))
                        {
                            double ly = centre.Value.DistanceLy(GalaxyPosition.Of(r), ctx.Parameters);
                            if (ly >= min && ly <= max && !r.Id.Equals(star)) found.Add(new KeyValuePair<double, Vbid>(ly, r.Id));
                        }
                    }
            found.Sort((x, y) => x.Key.CompareTo(y.Key));
            GalaxyPosition home = Core.Sky.HomeSystem.Position(ctx.Parameters);
            var list = new List<object>();
            for (int i = 0; i < found.Count && i < n; i++)
            {
                StarRecord rec = null;
                foreach (StarRecord r in ctx.Stars.Generate(found[i].Value.Sector))
                    if (r.Id.Equals(found[i].Value)) { rec = r; break; }
                list.Add(new Dictionary<string, object>
                {
                    { "id", found[i].Value.ToString() }, { "ly", found[i].Key }, { "fromHomeLy", rec != null ? home.DistanceLy(GalaxyPosition.Of(rec), ctx.Parameters) : double.NaN },
                });
            }
            return new Dictionary<string, object>
            {
                { "ok", true }, { "stars", list }, { "count", found.Count }, { "centreFromHomeLy", home.DistanceLy(centre.Value, ctx.Parameters) },
            };
        }

        private static string Str(IDictionary<string, object> body, string key) =>
            body != null && body.TryGetValue(key, out object v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : null;

        private static double Num(IDictionary<string, object> body, string key, double fallback) =>
            double.TryParse(Str(body, key), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : fallback;

        private static Dictionary<string, object> Refuse(string reason) => new Dictionary<string, object> { { "ok", false }, { "reason", reason } };
    }
}
#endif
