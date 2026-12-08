#if PG_AGENT_BRIDGE
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;
using KSP.UI.Screens.DebugToolbar;
using KSP.UI.Screens.DebugToolbar.Screens.Cheats;
using ProceduralGalaxies.Compat;
using ProceduralGalaxies.Pool;
using ProceduralGalaxies.StockFixes;
using UnityEngine;

namespace ProceduralGalaxies.Dev
{
    /// <summary>
    /// Dev routes for hiding non-travel bodies (`tools/ingame/hide.py`):
    /// <list type="bullet">
    /// <item><c>GET /hide</c>: the non-travel bodies with their display names, what the cheat menu's pickers can reach, and
    /// Blueshift's and MechJeb's state (Blueshift's star and planet lists read from its live scenario).</item>
    /// <item><c>POST /hide/cheat {screen: orbit|position, dir: 1|-1, clicks}</c>: opens the debug screen on its Cheats tab and
    /// presses the screen's own body back/forward button <c>clicks</c> times, returning each body name shown.</item>
    /// <item><c>POST /hide/set-orbit {body, altitude}</c>: picks the body by stepping the Set Orbit screen's forward button
    /// (so the picker is used, not bypassed) and presses Set Orbit.</item>
    /// </list>
    /// </summary>
    internal static class HideProbe
    {
        public static object Dispatch(string method, string path, IDictionary<string, object> body)
        {
            switch (method + " " + path)
            {
                case "GET /hide": return State();
                case "POST /hide/cheat": return Cheat(body);
                case "POST /hide/set-orbit": return SetOrbitTo(body);
                case "POST /hide/blueshift":
                    BlueshiftBodies.Enabled = Str(body, "enabled") != "false";
                    return new Dictionary<string, object> { { "ok", true }, { "enabled", BlueshiftBodies.Enabled } };
                default: return null;
            }
        }

        private static Dictionary<string, object> State()
        {
            var non = new List<object>();
            var bodies = FlightGlobals.Bodies;
            if (bodies != null)
                for (int i = 0; i < bodies.Count; i++)
                    if (NonTravelBodies.Is(bodies[i]))
                        non.Add(new Dictionary<string, object> { { "index", i }, { "bodyName", bodies[i].bodyName }, { "displayName", bodies[i].displayName } });
            var reach = new List<object>();
            foreach (object[] r in CheatMenuBodies.Reachable()) reach.Add(new Dictionary<string, object> { { "index", r[0] }, { "bodyName", r[1] }, { "displayName", r[2] } });
            return new Dictionary<string, object>
            {
                { "ok", true }, { "scene", HighLogic.LoadedScene.ToString() }, { "bodies", bodies?.Count ?? 0 },
                { "nonTravel", non }, { "cheatReachable", reach },
                { "slots", Slots() },
                { "blueshift", Blueshift() },
                { "mechjeb", new Dictionary<string, object> { { "present", MechJebBodies.Present }, { "patched", MechJebBodies.Patched }, { "failure", MechJebBodies.Failure }, { "lastShown", MechJebBodies.LastShown }, { "preview", MechJebBodies.Present ? MechJebBodies.Preview() : null } } },
            };
        }

        private static List<object> Slots()
        {
            var list = new List<object>();
            foreach (PoolSlot s in PoolRegistry.Slots)
                if (s.Body != null)
                    list.Add(new Dictionary<string, object> { { "slot", s.Definition.InternalName }, { "parked", s.IsParked }, { "displayName", s.Body.displayName } });
            return list;
        }

        private static Dictionary<string, object> Blueshift()
        {
            var d = new Dictionary<string, object> { { "present", BlueshiftBodies.Present }, { "patched", BlueshiftBodies.Patched }, { "enabled", BlueshiftBodies.Enabled }, { "failure", BlueshiftBodies.Failure } };
            if (BlueshiftBodies.ScenarioType == null) return d;
            UnityEngine.Object scenario = UnityEngine.Object.FindObjectOfType(BlueshiftBodies.ScenarioType);
            d["scenario"] = scenario != null;
            if (scenario == null) return d;
            d["stars"] = Names(BlueshiftBodies.ScenarioType.GetMethod("GetStars")?.Invoke(scenario, null));
            d["planets"] = Names(BlueshiftBodies.ScenarioType.GetMethod("GetPlanets")?.Invoke(scenario, null));
            var isStar = BlueshiftBodies.ScenarioType.GetMethod("IsAStar");
            var flagged = new List<string>();
            if (isStar != null && FlightGlobals.Bodies != null)
                foreach (CelestialBody b in FlightGlobals.Bodies)
                    if (b != null && (bool)isStar.Invoke(scenario, new object[] { b })) flagged.Add(b.bodyName);
            d["isAStar"] = flagged;
            Vessel v = FlightGlobals.ActiveVessel;
            var where = BlueshiftBodies.ScenarioType.GetMethod("GetSpatialLocation");
            if (v != null && where != null) d["activeVesselLocation"] = Convert.ToString(where.Invoke(scenario, new object[] { v }), CultureInfo.InvariantCulture);
            return d;
        }

        private static List<string> Names(object list)
        {
            var names = new List<string>();
            if (list is IEnumerable e) foreach (object o in e) if (o is CelestialBody b) names.Add(b.bodyName);
            return names;
        }

        private static object Cheat(IDictionary<string, object> body)
        {
            string screen = Str(body, "screen") ?? "orbit";
            int dir = (int)Num(body, "dir", 1);
            int clicks = Math.Max(1, Math.Min(400, (int)Num(body, "clicks", 1)));
            if (!Open(screen == "orbit" ? "Set Orbit" : "Set Position", out string why)) return Refuse(why);
            var shown = new List<object>();
            if (screen == "orbit")
            {
                SetOrbit s = UnityEngine.Object.FindObjectOfType<SetOrbit>();
                if (s == null) return Refuse("Set Orbit screen not found (open the Cheats tab)");
                for (int i = 0; i < clicks; i++)
                {
                    (dir < 0 ? s.bodyBackButton : s.bodyForwardButton).onClick.Invoke();
                    CelestialBody b = s.SelectedBody;
                    shown.Add(new Dictionary<string, object> { { "bodyName", b?.bodyName }, { "text", s.bodyNameText != null ? s.bodyNameText.text : null }, { "nonTravel", NonTravelBodies.Is(b) } });
                }
            }
            else
            {
                SetPosition s = UnityEngine.Object.FindObjectOfType<SetPosition>();
                if (s == null) return Refuse("Set Position screen not found (open the Cheats tab, flight only)");
                for (int i = 0; i < clicks; i++)
                {
                    var button = dir < 0 ? s.bodyBackButton : s.bodyForwardButton;
                    button.onClick.Invoke();
                    CelestialBody b = s.SelectedBody;
                    shown.Add(new Dictionary<string, object> { { "bodyName", b?.bodyName }, { "nonTravel", NonTravelBodies.Is(b) } });
                }
            }
            return new Dictionary<string, object> { { "ok", true }, { "screen", screen }, { "shown", shown } };
        }

        private static object SetOrbitTo(IDictionary<string, object> body)
        {
            string want = Str(body, "body");
            if (string.IsNullOrEmpty(want)) return Refuse("body required");
            if (!Open("Set Orbit", out string why)) return Refuse(why);
            SetOrbit s = UnityEngine.Object.FindObjectOfType<SetOrbit>();
            if (s == null) return Refuse("Set Orbit screen not found");
            int n = FlightGlobals.Bodies?.Count ?? 0;
            for (int i = 0; i <= n && s.SelectedBody != null && s.SelectedBody.bodyName != want; i++) s.bodyForwardButton.onClick.Invoke();
            if (s.SelectedBody == null || s.SelectedBody.bodyName != want) return Refuse(want + " not reachable in the Set Orbit picker");
            double sma = s.SelectedBody.Radius + Num(body, "altitude", 0);
            if (s.smaInput != null) s.smaInput.Value = sma;
            if (s.eccInput != null) s.eccInput.Value = 0;
            if (s.incInput != null) s.incInput.Value = 0;
            s.setOrbitButton.onClick.Invoke();
            return new Dictionary<string, object> { { "ok", true }, { "body", want }, { "sma", sma }, { "error", s.errorText != null ? s.errorText.text : null } };
        }

        /// <summary>Opens the debug screen on the Cheats sub-tab <paramref name="tab"/> ("Set Orbit" or "Set Position").</summary>
        private static bool Open(string tab, out string why)
        {
            why = null;
            bool orbit = tab == "Set Orbit";
            if (orbit ? UnityEngine.Object.FindObjectOfType<SetOrbit>() != null : UnityEngine.Object.FindObjectOfType<SetPosition>() != null) return true;
            if (DebugScreenSpawner.Instance == null) { why = "no debug screen in this scene"; return false; }
            DebugScreenSpawner.ShowDebugScreen();
            var names = new List<string>();
            AddDebugScreens reg = Traverse.Create(DebugScreenSpawner.Instance).Field("debugScreens").GetValue<AddDebugScreens>();
            if (reg != null)
                foreach (AddDebugScreens.ScreenWrapper w in reg.screens)
                {
                    names.Add(w.parentName + "/" + w.name);
                    if (w.parentName == "Cheats" && w.name == tab) DebugScreenSpawner.ShowTab(w.name);
                }
            // The tab's content is built and shown on a later frame: the caller asks again.
            why = "opening the Cheats tab; call again (screens: " + string.Join(", ", names.ToArray()) + ")";
            return false;
        }

        private static string Str(IDictionary<string, object> body, string key) =>
            body != null && body.TryGetValue(key, out object v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : null;

        private static double Num(IDictionary<string, object> body, string key, double fallback) =>
            double.TryParse(Str(body, key), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : fallback;

        private static Dictionary<string, object> Refuse(string reason) => new Dictionary<string, object> { { "ok", false }, { "reason", reason } };
    }
}
#endif
