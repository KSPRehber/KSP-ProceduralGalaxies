#if PG_AGENT_BRIDGE
using System;
using System.Collections.Generic;
using System.Globalization;

namespace ProceduralGalaxies.Dev
{
    /// <summary>
    /// Career checks with the moving root (flying plan R5; dev builds only):
    /// <list type="bullet">
    /// <item>POST /career/spawn {kind: asteroid | comet}: stock's discoverable-object spawner, and what it added.</item>
    /// <item>POST /career/sentinel {smas: "1e10,2e11,..."}: Sentinel's body walk for those semi-major axes (the SMA overload)
    /// and for every vessel orbiting Kerbol (the vessel overload), counting throws.</item>
    /// </list>
    /// </summary>
    internal static class CareerProbe
    {
        public static object Dispatch(string method, string path, IDictionary<string, object> body)
        {
            switch (method + " " + path)
            {
                case "POST /career/spawn": return Spawn(body);
                case "POST /career/sentinel": return Sentinel(body);
                default: return null;
            }
        }

        private static object Spawn(IDictionary<string, object> body)
        {
            var s = UnityEngine.Object.FindObjectOfType<ScenarioDiscoverableObjects>();
            if (s == null) return Refuse("No ScenarioDiscoverableObjects in this scene.");
            // The spawner creates live vessels in this scene (step 0 counted FlightGlobals.Vessels); the flight state's
            // proto list only follows at the next save, so look at both.
            var before = new HashSet<Guid>();
            foreach (Vessel v in FlightGlobals.Vessels) if (v != null) before.Add(v.id);
            foreach (ProtoVessel pv in HighLogic.CurrentGame.flightState.protoVessels) before.Add(pv.vesselID);
            string kind = Str(body, "kind") ?? "asteroid";
            try
            {
                if (kind == "comet") s.SpawnComet();
                else s.SpawnAsteroid();
            }
            catch (Exception e)
            {
                return Refuse(kind + " spawn threw " + e.GetType().Name + ": " + e.Message);
            }
            var added = new List<object>();
            var seen = new HashSet<Guid>();
            foreach (Vessel v in FlightGlobals.Vessels)
                if (v != null && !before.Contains(v.id) && seen.Add(v.id))
                    added.Add(new Dictionary<string, object>
                    {
                        { "name", v.vesselName }, { "type", v.vesselType.ToString() }, { "ref", v.orbit?.referenceBody?.bodyName }, { "sma", v.orbit?.semiMajorAxis },
                    });
            foreach (ProtoVessel pv in HighLogic.CurrentGame.flightState.protoVessels)
                if (!before.Contains(pv.vesselID) && seen.Add(pv.vesselID))
                    added.Add(new Dictionary<string, object> { { "name", pv.vesselName }, { "type", pv.vesselType.ToString() }, { "sma", pv.orbitSnapShot?.semiMajorAxis } });
            return new Dictionary<string, object> { { "ok", true }, { "kind", kind }, { "added", added } };
        }

        private static object Sentinel(IDictionary<string, object> body)
        {
            var rows = new List<object>();
            int threw = 0;
            string list = Str(body, "smas") ?? "1e10,5e10,1e11,2e11,1e12,3e12";
            foreach (string t in list.Split(','))
            {
                if (!double.TryParse(t.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double sma)) continue;
                var row = new Dictionary<string, object> { { "sma", sma } };
                try
                {
                    bool found = SentinelMission.SentinelUtilities.FindInnerAndOuterBodies(sma, out CelestialBody inner, out CelestialBody outer);
                    row["found"] = found;
                    row["inner"] = inner?.bodyName;
                    row["outer"] = outer?.bodyName;
                }
                catch (Exception e)
                {
                    threw++;
                    row["error"] = e.GetType().Name + ": " + e.Message;
                }
                rows.Add(row);
            }
            int vessels = 0;
            foreach (Vessel v in FlightGlobals.Vessels)
            {
                if (v?.orbit == null) continue;
                vessels++;
                try
                {
                    SentinelMission.SentinelUtilities.FindInnerAndOuterBodies(v, out CelestialBody inner, out CelestialBody outer);
                    if (v.orbit.referenceBody == Planetarium.fetch.Sun) SentinelMission.SentinelUtilities.SentinelCanScan(v, inner, outer);
                }
                catch (Exception e)
                {
                    threw++;
                    rows.Add(new Dictionary<string, object> { { "vessel", v.vesselName }, { "ref", v.orbit.referenceBody?.bodyName }, { "error", e.GetType().Name + ": " + e.Message } });
                }
            }
            return new Dictionary<string, object> { { "ok", true }, { "checked", rows.Count }, { "vessels", vessels }, { "threw", threw }, { "rows", rows } };
        }

        private static string Str(IDictionary<string, object> body, string key) =>
            body != null && body.TryGetValue(key, out object v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : null;

        private static Dictionary<string, object> Refuse(string reason) => new Dictionary<string, object> { { "ok", false }, { "reason", reason } };
    }
}
#endif
