using System;
using System.Collections.Generic;
using System.Globalization;
using ProceduralGalaxies.Core.Map;
using ProceduralGalaxies.Core.MapData;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.GalaxyMap;
using UnityEngine;

namespace ProceduralGalaxies.Dev
{
    /// <summary>
    /// Dev routes for the galaxy map (docs/p5-plan.md step 5), on the agent bridge:
    /// <list type="bullet">
    /// <item>GET /gmap: state, tiers, timings, locks.</item>
    /// <item>POST /gmap {action: open | close | toggle}.</item>
    /// <item>POST /gmap/view {width, headingDeg, pitchDeg, star (VBID), sector "x,y,z", home, current, fly}: move the camera.</item>
    /// <item>POST /gmap/click {x, y, double}: a click at a screen point, as the mouse would.</item>
    /// <item>POST /gmap/pick-check {count}: the screen picker against brute force at random points and at stars.</item>
    /// </list>
    /// </summary>
    internal static class MapProbe
    {
        public static object Dispatch(string method, string path, IDictionary<string, object> body)
        {
            switch (method + " " + path)
            {
                case "GET /gmap": return GalaxyMapMode.Status();
                case "POST /gmap": return Action(body);
                case "POST /gmap/view": return View(body);
                case "POST /gmap/click": return Click(body);
                case "POST /gmap/pick-check": return PickCheck(body);
                default: return null;
            }
        }

        private static object Action(IDictionary<string, object> body)
        {
            GalaxyMapMode m = GalaxyMapMode.Instance;
            if (m == null) return Refuse("No map addon.");
            string a = Str(body, "action");
            string why = null;
            if (a == "open") why = m.Open();
            else if (a == "close") m.Close(true);
            else if (a == "toggle") GalaxyMapMode.Toggle();
            else return Refuse("action must be open, close or toggle.");
            var d = GalaxyMapMode.Status();
            if (why != null) { d["ok"] = false; d["reason"] = why; }
            return d;
        }

        private static object View(IDictionary<string, object> body)
        {
            GalaxyMapMode m = GalaxyMapMode.Instance;
            if (!GalaxyMapMode.IsOpen) return Refuse("The map is not open.");
            GalaxyMapCamera v = m.View;
            double width = Num(body, "width", v.ViewWidthLy);
            GalaxyPosition? target = null;
            if (Str(body, "star") != null)
            {
                if (!Vbid.TryParse(Str(body, "star"), out Vbid id) || id == null) return Refuse("Bad VBID.");
                target = m.Describe(id).Position;
            }
            else if (Str(body, "sector") != null)
            {
                string[] p = Str(body, "sector").Split(',');
                target = new GalaxyPosition(new SectorCoord(long.Parse(p[0], CultureInfo.InvariantCulture), long.Parse(p[1], CultureInfo.InvariantCulture),
                    long.Parse(p[2], CultureInfo.InvariantCulture)), 32, 32, 32);
            }
            else if (Str(body, "home") == "true") target = Core.Sky.HomeSystem.Position(v.Parameters);
            else if (Str(body, "current") == "true") target = m.CurrentSystemPosition();
            if (Str(body, "headingDeg") != null) v.HeadingRad = Num(body, "headingDeg", 0) * Math.PI / 180;
            if (Str(body, "pitchDeg") != null) v.PitchRad = Num(body, "pitchDeg", 90) * Math.PI / 180;
            if (Str(body, "fly") == "true") v.FlyTo(target ?? v.Focus, width);
            else
            {
                v.StopFlying();
                if (target != null) v.Focus = target.Value;
                v.ViewWidthLy = width;
            }
            return GalaxyMapMode.Status();
        }

        private static object Click(IDictionary<string, object> body)
        {
            GalaxyMapMode m = GalaxyMapMode.Instance;
            if (!GalaxyMapMode.IsOpen) return Refuse("The map is not open.");
            m.ClickAt(new Vector2((float)Num(body, "x", Screen.width / 2.0), (float)Num(body, "y", Screen.height / 2.0)), Str(body, "double") == "true");
            return GalaxyMapMode.Status();
        }

        /// <summary>The step-5 exit check: the culling picker agrees with brute force. Half the points sit on drawn stars.</summary>
        private static object PickCheck(IDictionary<string, object> body)
        {
            GalaxyMapMode m = GalaxyMapMode.Instance;
            if (!GalaxyMapMode.IsOpen) return Refuse("The map is not open.");
            List<SectorPhotometry> sectors = m.Resolved;
            if (sectors.Count == 0) return Refuse("No resolved stars at this zoom.");
            int count = (int)Num(body, "count", 100);
            MapCameraSnapshot s = m.View.Snapshot();
            double limit = GalaxyMapScene.StarLimit(s.DistanceLy, m.Exposure);
            var rng = new System.Random(12345);
            int matches = 0, found = 0;
            double fastMs = 0, bruteMs = 0;
            var mismatches = new List<string>();
            var onScreen = new List<(double x, double y)>();
            foreach (SectorPhotometry p in sectors)
                for (int i = 0; i < p.Count && onScreen.Count < 5000; i++)
                    if (s.Project(p.Position(i), out double x, out double y, out _) && x >= 0 && y >= 0 && x < s.ScreenWidthPx && y < s.ScreenHeightPx)
                        onScreen.Add((x, y));
            var sw = new System.Diagnostics.Stopwatch();
            for (int k = 0; k < count; k++)
            {
                double x, y;
                if (k % 2 == 0 && onScreen.Count > 0)
                {
                    var (sx, sy) = onScreen[rng.Next(onScreen.Count)];
                    x = sx + rng.NextDouble() * 6 - 3;
                    y = sy + rng.NextDouble() * 6 - 3;
                }
                else { x = rng.NextDouble() * s.ScreenWidthPx; y = rng.NextDouble() * s.ScreenHeightPx; }
                sw.Restart();
                MapStarPick a = MapScreenPicker.Pick(s, sectors, x, y, limit);
                fastMs += sw.Elapsed.TotalMilliseconds;
                sw.Restart();
                MapStarPick b = MapScreenPicker.PickBruteForce(s, sectors, x, y, limit);
                bruteMs += sw.Elapsed.TotalMilliseconds;
                bool same = a.Found == b.Found && (!a.Found || a.Id.Equals(b.Id));
                if (same) matches++;
                else if (mismatches.Count < 5) mismatches.Add(x.ToString("F0") + "," + y.ToString("F0") + ": " + a.Id + " vs " + b.Id);
                if (b.Found) found++;
            }
            int stars = 0;
            foreach (SectorPhotometry p in sectors) stars += p.Count;
            return new Dictionary<string, object>
            {
                { "ok", true }, { "count", count }, { "matches", matches }, { "found", found }, { "stars", stars }, { "sectors", sectors.Count },
                { "meanPickMs", fastMs / count }, { "meanBruteMs", bruteMs / count }, { "mismatches", mismatches },
            };
        }

        private static string Str(IDictionary<string, object> body, string key) =>
            body != null && body.TryGetValue(key, out object v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : null;

        private static double Num(IDictionary<string, object> body, string key, double fallback) =>
            double.TryParse(Str(body, key), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : fallback;

        private static Dictionary<string, object> Refuse(string reason) => new Dictionary<string, object> { { "ok", false }, { "reason", reason } };
    }
}
