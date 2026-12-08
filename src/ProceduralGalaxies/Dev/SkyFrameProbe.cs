#if PG_AGENT_BRIDGE
using System;
using System.Collections.Generic;
using System.Globalization;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Orbits;
using ProceduralGalaxies.Pool;
using ProceduralGalaxies.Rendering;
using UnityEngine;

namespace ProceduralGalaxies.Dev
{
    /// <summary>
    /// Dev routes for flying step 3 (docs/flying-plan.md FD10, FD11), driven by <c>tools/ingame/fly3.py</c>:
    /// <list type="bullet">
    /// <item>GET /skyframe: in the sky shown now, for every shown star other than the view's own (Kerbol and the loaded
    /// ProxyStars), whether the sky draws it, and the angle between its drawn point and the direction to its body from the
    /// view's star (degrees, and pixels at the galaxy camera's field of view).</item>
    /// <item>POST /skyframe/look {star, offsetDeg, distanceRadii}: the map camera put behind the view's star so it looks along
    /// the direction to <c>star</c> (a body name), turned <c>offsetDeg</c> sideways so the view's own star does not hide it.</item>
    /// <item>POST /skyframe/markers {on}: a crosshair and label over each shown star body's screen position (map and Tracking
    /// Station), for pictures.</item>
    /// <item>GET /skyframe/arrival {from}: the active vessel's direction from its star against the direction from that star to
    /// the body <c>from</c> (where a trip's arrival should come from).</item>
    /// </list>
    /// </summary>
    internal static class SkyFrameProbe
    {
        internal static bool Markers;

        public static object Dispatch(string method, string path, IDictionary<string, object> body)
        {
            switch (method + " " + path)
            {
                case "GET /skyframe": return Check();
                case "POST /skyframe/look": return Look(body);
                case "POST /skyframe/markers":
                    Markers = Str(body, "on") != "false";
                    SkyFrameMarkers.Ensure();
                    if (Markers) UI.NavigatorController.Current?.SetOpen(false); // the pictures need the sky clear
                    return new Dictionary<string, object> { { "ok", true }, { "markers", Markers } };
                case "GET /skyframe/arrival":
                case "POST /skyframe/arrival": return Arrival(body);
                default: return null;
            }
        }

        private static Dictionary<string, object> Check()
        {
            if (!SkyRenderer.TryShown(out SkyData data, out Quaternion rot, out string label) || data?.Stars == null)
                return Refuse("No sky shown and ready.");
            CelestialBody view = SkyRenderer.ViewStar();
            Camera cam = ScaledCamera.Instance != null ? ScaledCamera.Instance.galaxyCamera : null;
            double pxPerDeg = cam != null ? cam.pixelHeight / cam.fieldOfView : double.NaN;
            var rows = new List<object>();
            foreach (CelestialBody s in OriginRoot.Stars())
            {
                Vbid id = OriginRoot.IdOf(s);
                if (id == null || s == view) continue;
                int at = Array.FindIndex(data.Stars.Ids, x => x != null && x.Equals(id));
                Vector3d bodyDir = (s.position - view.position).normalized;
                var row = new Dictionary<string, object>
                {
                    { "star", s.bodyName }, { "system", id.ToString() }, { "inSky", at >= 0 }, { "bodyDir", Vec(bodyDir) },
                    { "distanceM", (s.position - view.position).magnitude },
                };
                // Where this sky's frame puts the star whether or not it is bright enough to be drawn: its galactic direction
                // from the sky's origin, turned by the sky's rotation and cube, as the star mesh is built.
                var (dx, dy, dz) = data.Origin.DeltaTo(OriginRoot.PositionOf(id), data.Generator.Parameters);
                Double3 cube = Core.Sky.SkyFrame.ToCube(data.Rotation.Apply(new Double3(dx, dy, dz).Normalized()));
                Vector3 fw = rot * new Vector3((float)cube.X, (float)cube.Y, (float)cube.Z);
                double frameDeg = Angle(bodyDir, new Vector3d(fw.x, fw.y, fw.z).normalized);
                row["frameAngleDeg"] = frameDeg;
                row["frameAnglePx"] = frameDeg * pxPerDeg;
                if (at >= 0)
                {
                    Double3 local = data.Stars.DirectionOf(at);
                    Vector3 w = rot * new Vector3((float)local.X, (float)local.Y, (float)local.Z);
                    Vector3d skyDir = new Vector3d(w.x, w.y, w.z).normalized;
                    double deg = Angle(bodyDir, skyDir);
                    row["skyDir"] = Vec(skyDir);
                    row["angleDeg"] = deg;
                    row["anglePx"] = deg * pxPerDeg;
                    row["magnitude"] = data.Stars.MagnitudeOf(at);
                }
                rows.Add(row);
            }
            return new Dictionary<string, object>
            {
                { "ok", true }, { "sky", label }, { "skySystem", data.System?.ToString() }, { "view", view != null ? view.bodyName : null },
                { "homeShown", data.HomeShown }, { "skyStars", data.Stars.StarCount }, { "pxPerDeg", pxPerDeg }, { "stars", rows },
            };
        }

        private static Dictionary<string, object> Look(IDictionary<string, object> body)
        {
            PlanetariumCamera pc = PlanetariumCamera.fetch;
            if (pc == null) return Refuse("No map camera.");
            CelestialBody view = SkyRenderer.ViewStar();
            CelestialBody target = FlightGlobals.Bodies.Find(b => b.bodyName == Str(body, "star"));
            if (view == null || target == null || target == view) return Refuse("Need a star other than the view's.");
            if (pc.target == null || pc.target.celestialBody != view) pc.SetTarget(view.MapObject);
            Vector3d dir = (target.position - view.position).normalized;
            double off = Num(body, "offsetDeg", 4) * Math.PI / 180;
            Vector3d side = Vector3d.Cross(dir, Math.Abs(dir.y) < 0.9 ? Vector3d.up : Vector3d.right).normalized;
            Vector3d look = (dir * Math.Cos(off) + side * Math.Sin(off)).normalized;
            double dist = Num(body, "distanceRadii", 20) * view.Radius / ScaledSpace.ScaleFactor;
            Vector3 pivot = ScaledSpace.LocalToScaledSpace(view.position);
            pc.SetCamCoordsFromPosition(pivot - (Vector3)(look * dist));
            return new Dictionary<string, object>
            {
                { "ok", true }, { "view", view.bodyName }, { "target", target.bodyName }, { "pitchDeg", pc.camPitch * 180 / Math.PI },
                { "hdgDeg", pc.camHdg * 180 / Math.PI }, { "distance", pc.Distance },
            };
        }

        private static Dictionary<string, object> Arrival(IDictionary<string, object> body)
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null) return Refuse("No active vessel.");
            CelestialBody star = OriginRoot.StarFor(v.mainBody);
            CelestialBody from = FlightGlobals.Bodies.Find(b => b.bodyName == Str(body, "from"));
            if (star == null || from == null) return Refuse("Need the vessel's star and a 'from' body.");
            Vector3d ship = (v.GetWorldPos3D() - star.position).normalized;
            Vector3d origin = (from.position - star.position).normalized;
            return new Dictionary<string, object>
            {
                { "ok", true }, { "vessel", v.vesselName }, { "star", star.bodyName }, { "from", from.bodyName },
                { "angleDeg", Angle(ship, origin) }, { "shipDistanceM", (v.GetWorldPos3D() - star.position).magnitude },
            };
        }

        private static double Angle(Vector3d a, Vector3d b) => Math.Acos(Math.Max(-1, Math.Min(1, Vector3d.Dot(a, b)))) * 180 / Math.PI;

        private static List<object> Vec(Vector3d v) => new List<object> { v.x, v.y, v.z };

        private static string Str(IDictionary<string, object> body, string key) =>
            body != null && body.TryGetValue(key, out object v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : null;

        private static double Num(IDictionary<string, object> body, string key, double fallback) =>
            double.TryParse(Str(body, key), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : fallback;

        private static Dictionary<string, object> Refuse(string reason) => new Dictionary<string, object> { { "ok", false }, { "reason", reason } };
    }

    /// <summary>Draws <see cref="SkyFrameProbe"/>'s body markers (dev only).</summary>
    internal sealed class SkyFrameMarkers : MonoBehaviour
    {
        private static SkyFrameMarkers instance;
        private GUIStyle style;

        internal static void Ensure()
        {
            if (instance != null) return;
            var go = new GameObject("PGSkyFrameMarkers");
            DontDestroyOnLoad(go);
            instance = go.AddComponent<SkyFrameMarkers>();
        }

        private void OnGUI()
        {
            if (!SkyFrameProbe.Markers || PlanetariumCamera.Camera == null) return;
            if (style == null) style = new GUIStyle(GUI.skin.label) { normal = { textColor = Color.green }, fontSize = 12 };
            CelestialBody view = SkyRenderer.ViewStar();
            foreach (CelestialBody s in OriginRoot.Stars())
            {
                if (s == null || s == view || OriginRoot.IdOf(s) == null) continue;
                Vector3 sp = PlanetariumCamera.Camera.WorldToScreenPoint(ScaledSpace.LocalToScaledSpace(s.position));
                if (sp.z <= 0) continue;
                float x = sp.x, y = Screen.height - sp.y;
                GUI.color = Color.green;
                GUI.DrawTexture(new Rect(x - 14, y, 10, 1), Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(x + 5, y, 10, 1), Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(x, y - 14, 1, 10), Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(x, y + 5, 1, 10), Texture2D.whiteTexture);
                GUI.Label(new Rect(x + 8, y + 6, 240, 20), s.bodyName + " (body)", style);
            }
            GUI.color = Color.white;
        }
    }
}
#endif
