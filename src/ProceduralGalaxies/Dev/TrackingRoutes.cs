#if PG_AGENT_BRIDGE
using System;
using System.Collections.Generic;
using System.Globalization;
using KSP.UI.Screens;
using ProceduralGalaxies.Core.Tracking;
using ProceduralGalaxies.TrackingStation;
using ProceduralGalaxies.UI;

namespace ProceduralGalaxies.Dev
{
    /// <summary>
    /// Dev routes for the Tracking Station list (docs/double-pool-plan.md step 4b; TrackingStation/TrackingList.cs). Dev only
    /// (agent-bridge build). Refusals are <c>{ok:false, reason}</c>.
    /// <list type="bullet">
    /// <item>GET /ts-list: whether our list or stock's shows, the filters and stock's type filter, every row (kind, star, body,
    /// name, status, parked, key, selected), the selection (ours and stock's), the scroll, Fly's state, the "Systems in KSP"
    /// entries and the galaxy map's vessel counts.</item>
    /// <item>POST /ts-list {star?, body?, scope?, select?, fly?, stockList?}: star and body take a key or a name ("all" or ""
    /// clears); scope is all, inksp or parked; select takes a vessel pid (live or parked, with or without dashes); fly: true
    /// presses Fly for the selection (a parked one loads its system first; poll GET until the scene changes); stockList
    /// true/false is the Settings switch. Applied in that order; answers as GET /ts-list.</item>
    /// </list>
    /// </summary>
    internal static class TrackingRoutes
    {
        public static object Dispatch(string method, string path, IDictionary<string, object> body)
        {
            string key = method + " " + path;
            try
            {
                switch (key)
                {
                    case "GET /ts-list": return Get();
                    case "POST /ts-list": return Post(body);
                    default: return null;
                }
            }
            catch (Exception e)
            {
                Log.Error("Tracking route " + key + " threw: " + e);
                return Refuse(e.GetType().Name + ": " + e.Message);
            }
        }

        private static object Get()
        {
            var d = Ok("ts-list");
            TrackingList list = TrackingList.Instance;
            SpaceTracking st = SpaceTracking.Instance;
            d["scene"] = HighLogic.LoadedScene.ToString();
            d["stockListSetting"] = NavigatorSettings.StockVesselList;
            d["stockReady"] = StockTracking.Ready;
            d["active"] = list != null && list.Active;
            d["shown"] = list != null && list.Shown;
            d["coveredByNavigator"] = list != null && list.Shown && list.CoveredByNavigator();
            d["navigatorPanel"] = UI.NavigatorController.PanelGuiRect().HasValue;
            d["typeFilter"] = (int)MapViewFiltering.vesselTypeFilter;
            d["stockSelected"] = st != null && st.SelectedVessel != null ? st.SelectedVessel.id.ToString("N") : null;
            d["stockSelectedName"] = st != null && st.SelectedVessel != null ? st.SelectedVessel.vesselName : null;
            if (st != null)
                d["buttons"] = new Dictionary<string, object>
                {
                    { "fly", st.FlyButton != null && st.FlyButton.interactable },
                    { "terminate", st.DeleteButton != null && st.DeleteButton.interactable },
                    { "recover", st.RecoverButton != null && st.RecoverButton.interactable },
                };
            var counts = new Dictionary<string, object>();
            foreach (var kv in VesselCensus.Counts()) counts[kv.Key] = kv.Value;
            d["galaxyMapCounts"] = counts;
            var systems = new List<object>();
            foreach (LoadedSystem s in LoadedSystems.All())
                systems.Add(new Dictionary<string, object> { { "star", s.Star.ToString() }, { "name", s.Name }, { "group", s.Group }, { "body", s.Body?.bodyName } });
            d["systemsInKsp"] = systems;
            if (list == null) return d;

            TrackingFilter f = list.Filter;
            d["filter"] = new Dictionary<string, object> { { "star", f.StarKey }, { "body", f.BodyKey }, { "scope", f.Scope.ToString() } };
            d["selected"] = list.SelectedKey;
            d["parkedSelected"] = list.ParkedSelection?.Key;
            d["flyBusy"] = list.FlyBusy;
            d["infoNote"] = list.InfoNoteForDev;
            d["scroll"] = list.ScrollForDev;
            TrackingView view = list.View;
            if (view == null) return d;
            d["shownVessels"] = view.ShownVessels;
            d["totalVessels"] = view.TotalVessels;
            var rows = new List<object>();
            foreach (TrackingRow r in view.Rows)
            {
                var row = new Dictionary<string, object> { { "kind", r.Kind.ToString() }, { "star", r.Star.Name }, { "starKey", r.Star.Key } };
                if (r.Body != null) row["body"] = r.Body.Name;
                if (r.Kind == TrackingRowKind.Vessel)
                {
                    row["name"] = r.Vessel.Name;
                    row["status"] = r.Vessel.Status;
                    row["parked"] = r.Vessel.Parked;
                    row["key"] = r.Vessel.Key;
                    row["type"] = r.Vessel.VesselType;
                    row["selected"] = r.Vessel.Key == list.SelectedKey;
                }
                else
                {
                    row["title"] = r.Title;
                    row["detail"] = r.Detail;
                    row["count"] = r.Count;
                }
                rows.Add(row);
            }
            d["rows"] = rows;
            d["starOptions"] = Options(view.StarOptions);
            d["bodyOptions"] = Options(view.BodyOptions);
            return d;
        }

        private static List<object> Options(IReadOnlyList<TrackingOption> options)
        {
            var l = new List<object>();
            foreach (TrackingOption o in options) l.Add(new Dictionary<string, object> { { "key", o.Key }, { "label", o.Label } });
            return l;
        }

        private static object Post(IDictionary<string, object> body)
        {
            string nav = Str(body, "navigator");
            if (!string.IsNullOrEmpty(nav) && UI.NavigatorController.Current != null)
                UI.NavigatorController.Current.SetOpen(nav.Equals("open", StringComparison.OrdinalIgnoreCase));
            string stock = Str(body, "stockList");
            if (!string.IsNullOrEmpty(stock)) NavigatorSettings.StockVesselList = stock.Equals("true", StringComparison.OrdinalIgnoreCase);

            TrackingList list = TrackingList.Instance;
            if (list == null || !list.Active)
                return stock != null ? Get() : Refuse("Our Tracking Station list is not up (scene " + HighLogic.LoadedScene + ", or the Stock vessel list setting is on).");
            TrackingView view = list.View;
            TrackingFilter f = list.Filter;
            if (body != null && body.ContainsKey("star"))
            {
                f = f.WithStar(Pick(Str(body, "star"), view?.StarOptions, out string why1));
                if (why1 != null) return Refuse(why1);
            }
            if (body != null && body.ContainsKey("body"))
            {
                // The body picker lists the picked star's bodies: rebuild with the star first.
                list.SetFilter(f);
                list.RebuildNow();
                f = f.WithBody(Pick(Str(body, "body"), list.View?.BodyOptions, out string why2));
                if (why2 != null) return Refuse(why2);
            }
            string scope = Str(body, "scope");
            if (!string.IsNullOrEmpty(scope))
            {
                switch (scope.Replace(" ", "").ToLowerInvariant())
                {
                    case "all": f = f.WithScope(TrackingScope.All); break;
                    case "inksp": f = f.WithScope(TrackingScope.InKsp); break;
                    case "parked": f = f.WithScope(TrackingScope.Parked); break;
                    default: return Refuse("scope must be all, inksp or parked.");
                }
            }
            list.SetFilter(f);
            list.RebuildNow();

            string select = Str(body, "select");
            if (!string.IsNullOrEmpty(select) && !list.SelectByKey(select)) return Refuse("No vessel with key " + select + " in the list.");

            if (Bool(body, "fly"))
            {
                string why = list.FlyForDev();
                if (why != null) return Refuse(why);
            }
            list.RebuildNow();
            return Get();
        }

        /// <summary>An option key from a key or a label; null for "all" or empty.</summary>
        private static string Pick(string value, IReadOnlyList<TrackingOption> options, out string why)
        {
            why = null;
            if (string.IsNullOrEmpty(value) || value.Equals("all", StringComparison.OrdinalIgnoreCase)) return null;
            if (options != null)
            {
                foreach (TrackingOption o in options)
                    if (o.Key == value) return o.Key;
                foreach (TrackingOption o in options)
                    if (string.Equals(o.Label, value, StringComparison.OrdinalIgnoreCase)) return o.Key;
            }
            why = "No choice '" + value + "' (use a key or a label from starOptions / bodyOptions).";
            return null;
        }

        private static string Str(IDictionary<string, object> body, string key) =>
            body != null && body.TryGetValue(key, out object v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : null;

        private static bool Bool(IDictionary<string, object> body, string key)
        {
            string s = Str(body, key);
            return !string.IsNullOrEmpty(s) && (s.Equals("true", StringComparison.OrdinalIgnoreCase) || s == "1");
        }

        private static Dictionary<string, object> Ok(string message) => new Dictionary<string, object> { { "ok", true }, { "message", message } };

        private static Dictionary<string, object> Refuse(string reason) => new Dictionary<string, object> { { "ok", false }, { "reason", reason } };
    }
}
#endif
