#if PG_AGENT_BRIDGE
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using ProceduralGalaxies.Compat;
using ProceduralGalaxies.Flight;
using UnityEngine;

namespace ProceduralGalaxies.Dev
{
    /// <summary>
    /// Dev routes for flying plan steps 5b and 5c (<c>tools/ingame/fly5.py</c> with <c>--drive=kspie|usi</c>): the KSPIE and USI
    /// drive adapters' readings and the controls a test needs to fly them without a keyboard. The drive card, the record,
    /// the guard and the warp come from <c>GET /fly5</c>, which reads every adapter.
    /// <list type="bullet">
    /// <item><c>GET /warp</c>: the adapters (found, working, their fixes), the watch's wakes, and in flight each drive's raw
    /// readings and the ship's own speed under KSPIE's warp.</item>
    /// <item><c>POST /warp/event {event}</c>: a drive's own part action by name on the active vessel (KSPIE's master drive:
    /// <c>StartCharging</c>, <c>ActivateWarpDrive</c>, <c>DeactivateWarpDrive</c>; USI's first drive).</item>
    /// <item><c>POST /warp/speed {speedC}</c>: KSPIE's selected speed, the table step nearest (KSPIE caps it near bodies).</item>
    /// <item>Both take <c>vessels</c> ("A|B"): the loaded vessels named instead of the active one, all in the same frame;
    /// the event also takes <c>speedC</c>, KSPIE's speed set right after it in the same frame.</item>
    /// <item><c>POST /warp/set {field, value}</c>: a number or flag field on every drive module of the active vessel (USI's
    /// <c>TurboFactor</c>, KSPIE's <c>matchExitToDestinationSpeed</c>), until the next scene.</item>
    /// <item><c>POST /warp/ignite</c>: USI's drive engine staged (activated).</item>
    /// <item><c>POST /warp/cheats {electricity, propellant, heat}</c>: stock's infinite electricity and propellant and its
    /// ignore-max-temperature cheat (KSPIE honours all three).</item>
    /// <item><c>POST /warp/disengage</c>: the mod's own disengage (FD13), as the gate row's fix does.</item>
    /// <item><c>POST /warp/fixes {stopGuard, brake, frames}</c>: R30's, R31's and R33's fixes on or off (to show the failure they fix).</item>
    /// <item><c>POST /warp/switch {name}</c>: the active vessel switched to another (R34's test).</item>
    /// </list>
    /// <c>GET /warp</c> also lists every ship with a KSPIE drive, loaded or not, in any scene (<c>kspie.ships</c>, R34).
    /// </summary>
    internal static class WarpProbe
    {
        public static object Dispatch(string method, string path, IDictionary<string, object> body)
        {
            switch (method + " " + path)
            {
                case "GET /warp": return State();
                case "POST /warp/event": return Event(body);
                case "POST /warp/speed": return Speed(body);
                case "POST /warp/set": return Set(body);
                case "POST /warp/ignite": return Ignite();
                case "POST /warp/cheats": return Cheats(body);
                case "POST /warp/disengage": return Disengage(body);
                case "POST /warp/fixes": return Fixes(body);
                case "POST /warp/switch": return Switch(body);
                default: return null;
            }
        }

        private static Dictionary<string, object> State()
        {
            var d = new Dictionary<string, object>
            {
                { "ok", true }, { "scene", HighLogic.LoadedScene.ToString() }, { "found", new Dictionary<string, string>(WarpDriveCompat.Found) },
                { "drives", Names() },
                { "kspie", new Dictionary<string, object>
                    {
                        { "bound", KspieDrive.Instance != null }, { "working", KspieDrive.Working }, { "failure", KspieDrive.Failure },
                        { "stopGuardPatched", KspieDrive.StopGuardPatched }, { "stopGuardEnabled", KspieDrive.StopGuardEnabled }, { "stopsGuarded", KspieDrive.StopsGuarded },
                        { "framesPatched", KspieDrive.FramesPatched }, { "frameFixEnabled", KspieDrive.FrameFixEnabled }, { "framesTurned", KspieDrive.FramesTurned },
                        { "lastTurnDeg", KspieDrive.LastTurnDeg }, { "offNotActive", KspieDrive.OffNotActive }, { "lastOffNotActive", KspieDrive.LastOffNotActive },
                        { "ships", KspieShips() },
                    } },
                { "usi", new Dictionary<string, object>
                    {
                        { "bound", UsiDrive.Instance != null }, { "working", UsiDrive.Working }, { "failure", UsiDrive.Failure },
                        { "brakePatched", UsiDrive.BrakePatched }, { "brakeFixEnabled", UsiDrive.BrakeFixEnabled }, { "rootBrakes", UsiDrive.RootBrakes },
                    } },
                { "wakes", WarpDriveWatch.Wakes }, { "autoRecord", WarpDriveWatch.LastAutoRecord },
                { "cheats", new Dictionary<string, object>
                    {
                        { "electricity", CheatOptions.InfiniteElectricity }, { "propellant", CheatOptions.InfinitePropellant }, { "heat", CheatOptions.IgnoreMaxTemperature },
                    } },
            };
            if (!HighLogic.LoadedSceneIsFlight) return d;
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null) return d;
            double ut = Planetarium.GetUniversalTime();
            Vector3d vel = v.orbit != null ? v.orbit.getOrbitalVelocityAtUT(ut) : Vector3d.zero;
            Quaternion zup = Planetarium.Rotation;
            d["frame"] = new Dictionary<string, object>
            {
                { "orbitVel", new List<double> { vel.x, vel.y, vel.z } },
                { "inverseRotAngle", Planetarium.InverseRotAngle }, { "inverseRotation", FlightGlobals.currentMainBody != null && FlightGlobals.currentMainBody.inverseRotation },
                { "zup", new List<double> { zup.x, zup.y, zup.z, zup.w } },
            };
            d["active"] = new Dictionary<string, object>
            {
                { "name", v.vesselName }, { "mainBody", v.mainBody?.bodyName }, { "packed", v.packed }, { "altitude", v.altitude },
                { "orbitSpeed", v.orbit != null ? v.orbit.getOrbitalVelocityAtUT(ut).magnitude : double.NaN },
                { "ownMps", KspieDrive.Working ? KspieDrive.Instance.OwnSpeedMps(v) : (double?)null },
                { "warpRate", TimeWarp.CurrentRate },
            };
            if (KspieDrive.Working) d["kspieRaw"] = KspieDrive.Instance.Raw(v);
            if (UsiDrive.Working) d["usiRaw"] = UsiDrive.Instance.Raw(v);
            return d;
        }

        /// <summary>Every ship with a KSPIE drive, loaded or not (R34): its drive on or off, its orbit speed, active or not.</summary>
        private static List<Dictionary<string, object>> KspieShips()
        {
            var list = new List<Dictionary<string, object>>();
            if (!KspieDrive.Working || FlightGlobals.Vessels == null) return list;
            double ut = Planetarium.GetUniversalTime();
            foreach (Vessel v in FlightGlobals.Vessels)
            {
                bool? on = v != null ? KspieDrive.Instance.DriveOn(v) : null;
                if (on == null) continue;
                list.Add(new Dictionary<string, object>
                {
                    { "name", v.vesselName }, { "pid", v.id.ToString("N") }, { "active", v == FlightGlobals.ActiveVessel }, { "loaded", v.loaded },
                    { "packed", v.packed }, { "driveOn", on.Value }, { "mainBody", v.orbit?.referenceBody?.bodyName },
                    { "orbitSpeed", v.orbit != null ? v.orbit.getOrbitalVelocityAtUT(ut).magnitude : double.NaN },
                    { "ownMps", v.loaded && on.Value ? KspieDrive.Instance.OwnSpeedMps(v) : (double?)null },
                    { "distanceM", FlightGlobals.ActiveVessel != null ? (v.GetWorldPos3D() - FlightGlobals.ActiveVessel.GetWorldPos3D()).magnitude : (double?)null },
                    { "raw", v.loaded ? KspieDrive.Instance.Raw(v) : null },
                });
            }
            return list;
        }

        /// <summary>
        /// The active vessel switched to another by name: a loaded one at once (as stock's "[" and "]" keys do), an unloaded
        /// one through stock's own switch (it saves and loads the flight scene again).
        /// </summary>
        private static object Switch(IDictionary<string, object> body)
        {
            if (!HighLogic.LoadedSceneIsFlight || FlightGlobals.ActiveVessel == null) return Refuse("Only in flight.");
            string name = Str(body, "name");
            Vessel to = null;
            foreach (Vessel v in FlightGlobals.Vessels)
                if (v != null && v != FlightGlobals.ActiveVessel && v.vesselName == name) { to = v; break; }
            if (to == null) return Refuse("No other vessel named '" + name + "'.");
            bool loaded = to.loaded;
            if (loaded) FlightGlobals.ForceSetActiveVessel(to);
            else if (!FlightGlobals.SetActiveVessel(to)) return Refuse("Stock refused the switch.");
            return new Dictionary<string, object> { { "ok", true }, { "to", to.vesselName }, { "loaded", loaded } };
        }

        private static List<string> Names()
        {
            var list = new List<string>();
            foreach (IWarpDrive w in WarpDrives.All) list.Add(w.Name);
            return list;
        }

        /// <summary>The drive module a part action goes to: KSPIE's master drive, else USI's first drive.</summary>
        private static PartModule DriveModule(Vessel v)
        {
            if (KspieDrive.Working)
            {
                PartModule m = KspieDrive.Instance.MasterOf(v);
                if (m != null) return m;
            }
            if (UsiDrive.Working)
            {
                List<PartModule> list = UsiDrive.Instance.ModulesOf(v);
                if (list.Count > 0) return list[0];
            }
            return null;
        }

        /// <summary>
        /// The vessels a route acts on: the active one, or the loaded ones named in <c>vessels</c> ("A|B"), all in the same
        /// frame (R34's test starts two ships side by side at once). Null with a reason when one is missing.
        /// </summary>
        private static List<Vessel> Targets(IDictionary<string, object> body, out string reason)
        {
            reason = null;
            var list = new List<Vessel>();
            if (!HighLogic.LoadedSceneIsFlight || FlightGlobals.ActiveVessel == null)
            {
                reason = "Only in flight.";
                return null;
            }
            string names = Str(body, "vessels");
            if (string.IsNullOrEmpty(names))
            {
                list.Add(FlightGlobals.ActiveVessel);
                return list;
            }
            foreach (string n in names.Split('|'))
            {
                Vessel found = null;
                foreach (Vessel v in FlightGlobals.Vessels)
                    if (v != null && v.loaded && v.vesselName == n) { found = v; break; }
                if (found == null)
                {
                    reason = "No loaded vessel named '" + n + "'.";
                    return null;
                }
                list.Add(found);
            }
            return list;
        }

        private static object Event(IDictionary<string, object> body)
        {
            List<Vessel> vessels = Targets(body, out string reason);
            if (vessels == null) return Refuse(reason);
            string name = Str(body, "event");
            var events = new List<BaseEvent>();
            PartModule m = null;
            foreach (Vessel v in vessels)
            {
                m = DriveModule(v);
                if (m == null) return Refuse("No KSPIE or USI drive on '" + v.vesselName + "'.");
                BaseEvent e = name != null ? m.Events[name] : null;
                if (e == null) return Refuse("No part action '" + name + "' on " + m.moduleName + ".");
                events.Add(e);
            }
            foreach (BaseEvent e in events) e.Invoke();
            // KSPIE's speed in the same frame (two ships started side by side keep together only at the same speed).
            double c = Num(body, "speedC", double.NaN);
            if (!double.IsNaN(c) && KspieDrive.Working)
                foreach (Vessel v in vessels) KspieDrive.Instance.SelectSpeed(v, c);
            return new Dictionary<string, object> { { "ok", true }, { "module", m.moduleName }, { "event", name }, { "vessels", events.Count } };
        }

        private static object Speed(IDictionary<string, object> body)
        {
            if (!KspieDrive.Working) return Refuse("Only with the KSPIE adapter working.");
            List<Vessel> vessels = Targets(body, out string reason);
            if (vessels == null) return Refuse(reason);
            var selected = new List<double>();
            foreach (Vessel v in vessels)
            {
                double c = KspieDrive.Instance.SelectSpeed(v, Num(body, "speedC", double.NaN));
                if (double.IsNaN(c)) return Refuse("No KSPIE drive on '" + v.vesselName + "', or speedC not above 0.");
                selected.Add(c);
            }
            return new Dictionary<string, object> { { "ok", true }, { "selectedC", selected[0] }, { "each", selected } };
        }

        private static object Set(IDictionary<string, object> body)
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (!HighLogic.LoadedSceneIsFlight || v == null) return Refuse("Only in flight.");
            string field = Str(body, "field"), value = Str(body, "value");
            if (field == null || value == null) return Refuse("field and value are needed.");
            var modules = new List<PartModule>();
            if (KspieDrive.Working)
                foreach (Part p in v.parts)
                    foreach (PartModule m in p.Modules)
                        if (m.GetType().FullName == KspieDrive.ModuleTypeName) modules.Add(m);
            if (UsiDrive.Working) modules.AddRange(UsiDrive.Instance.ModulesOf(v));
            if (modules.Count == 0) return Refuse("No KSPIE or USI drive on the vessel.");
            var was = new List<object>();
            foreach (PartModule m in modules)
            {
                FieldInfo f = m.GetType().GetField(field, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (f == null) return Refuse("No field '" + field + "' on " + m.moduleName + ".");
                was.Add(f.GetValue(m));
                object x;
                if (f.FieldType == typeof(float)) x = (float)double.Parse(value, CultureInfo.InvariantCulture);
                else if (f.FieldType == typeof(double)) x = double.Parse(value, CultureInfo.InvariantCulture);
                else if (f.FieldType == typeof(int)) x = int.Parse(value, CultureInfo.InvariantCulture);
                else if (f.FieldType == typeof(bool)) x = value == "true";
                else return Refuse("Field '" + field + "' is a " + f.FieldType.Name + ", not a number or flag.");
                f.SetValue(m, x);
            }
            Log.Info("Dev: drive field " + field + " set to " + value + " on " + modules.Count + " module(s).");
            return new Dictionary<string, object> { { "ok", true }, { "modules", modules.Count }, { "was", was } };
        }

        private static object Ignite()
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (!HighLogic.LoadedSceneIsFlight || v == null || !UsiDrive.Working) return Refuse("Only in flight with the USI adapter working.");
            int n = 0;
            foreach (PartModule m in UsiDrive.Instance.ModulesOf(v))
            {
                ModuleEngines e = m.part.FindModuleImplementing<ModuleEngines>();
                if (e == null) continue;
                if (m.part.State != PartStates.ACTIVE) m.part.force_activate();
                if (!e.EngineIgnited) e.Activate();
                n++;
            }
            return n > 0 ? new Dictionary<string, object> { { "ok", true }, { "engines", n } } : Refuse("No USI drive engine on the vessel.");
        }

        private static object Cheats(IDictionary<string, object> body)
        {
            if (Str(body, "electricity") != null) CheatOptions.InfiniteElectricity = Str(body, "electricity") == "true";
            if (Str(body, "propellant") != null) CheatOptions.InfinitePropellant = Str(body, "propellant") == "true";
            if (Str(body, "heat") != null) CheatOptions.IgnoreMaxTemperature = Str(body, "heat") == "true";
            return new Dictionary<string, object>
            {
                { "ok", true }, { "electricity", CheatOptions.InfiniteElectricity }, { "propellant", CheatOptions.InfinitePropellant }, { "heat", CheatOptions.IgnoreMaxTemperature },
            };
        }

        private static object Disengage(IDictionary<string, object> body)
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (!HighLogic.LoadedSceneIsFlight || v == null) return Refuse("Only in flight.");
            List<string> stopped = WarpDrives.DisengageAll(v, Str(body, "why") ?? "dev route");
            return new Dictionary<string, object> { { "ok", true }, { "stopped", stopped } };
        }

        private static object Fixes(IDictionary<string, object> body)
        {
            if (Str(body, "stopGuard") != null) KspieDrive.StopGuardEnabled = Str(body, "stopGuard") == "true";
            if (Str(body, "brake") != null) UsiDrive.BrakeFixEnabled = Str(body, "brake") == "true";
            if (Str(body, "frames") != null) KspieDrive.FrameFixEnabled = Str(body, "frames") == "true";
            return new Dictionary<string, object>
            {
                { "ok", true }, { "stopGuard", KspieDrive.StopGuardEnabled }, { "brake", UsiDrive.BrakeFixEnabled }, { "frames", KspieDrive.FrameFixEnabled },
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
