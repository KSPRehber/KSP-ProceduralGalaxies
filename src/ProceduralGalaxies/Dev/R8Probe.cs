#if PG_AGENT_BRIDGE
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using HarmonyLib;
using ProceduralGalaxies.Pool;
using UnityEngine;

namespace ProceduralGalaxies.Dev
{
    /// <summary>
    /// Dev only, R8 (the Space Center crash with the moving root; docs/flying-plan.md step 2): checks that every scene
    /// reached straight from the main menu starts with the home body's frame set and finite cameras.
    /// <list type="bullet">
    /// <item>GET /r8/state: the home body's <c>BodyFrame</c>, rotation and reverse flags, every body whose BodyFrame is
    /// still empty, the KSC camera pivot's altitude, and every camera whose position is not finite.</item>
    /// <item>POST /r8/start {save, scene: FLIGHT | VAB | SPH, vessel}: from the main menu only, loads the save as stock's
    /// Resume does and starts it in that scene directly (stock does the same for a save whose last scene was a flight
    /// or an editor: Game.Start). FLIGHT needs <c>vessel</c>, a vessel name in the save.</item>
    /// <item>GET /r8/updates: the first body updates (<c>Planetarium.UpdateCBs</c>) since startup: scene, where the walk
    /// started, the root's child count and whether the home body's frame was set afterwards.</item>
    /// </list>
    /// </summary>
    internal static class R8Probe
    {
        private static readonly List<object> updates = new List<object>();
        private static bool patched;

        /// <summary>Called at startup (the probe addon below): records the first calls of Planetarium.UpdateCBs.</summary>
        internal static void Install()
        {
            if (patched) return;
            patched = true;
            try
            {
                new Harmony("ProceduralGalaxies.R8Probe").Patch(AccessTools.Method(typeof(Planetarium), nameof(Planetarium.UpdateCBs)),
                    postfix: new HarmonyMethod(AccessTools.Method(typeof(R8Probe), nameof(AfterUpdateCBs))));
            }
            catch (Exception e)
            {
                Log.Warn("R8Probe: patch failed: " + e.Message);
            }
        }

        public static void AfterUpdateCBs(Planetarium __instance)
        {
            if (updates.Count >= 12) return;
            CelestialBody home = FlightGlobals.GetHomeBody();
            CelestialBody root = OriginRoot.Body;
            var d = new Dictionary<string, object>
            {
                { "scene", HighLogic.LoadedScene.ToString() }, { "frame", Time.frameCount },
                { "ut", Planetarium.GetUniversalTime() },
                { "sun", __instance.Sun != null ? __instance.Sun.bodyName : null },
                { "start", __instance.CurrentMainBody != null ? __instance.CurrentMainBody.bodyName : null },
                { "root", root != null ? root.bodyName : null },
                { "rootChildren", root != null && root.orbitingBodies != null ? root.orbitingBodies.Count : -1 },
                { "homeFrameSet", home != null && home.BodyFrame.X.sqrMagnitude > 0.5 },
                { "homeRotationAngle", home != null ? home.rotationAngle : double.NaN },
            };
            var empty = new List<string>();
            var reversed = new List<string>();
            var inverse = new List<string>();
            if (FlightGlobals.Bodies != null)
                foreach (CelestialBody b in FlightGlobals.Bodies)
                {
                    if (b == null) continue;
                    if (!(b.BodyFrame.X.sqrMagnitude > 0.5)) empty.Add(b.bodyName);
                    if (b.orbitDriver != null && b.orbitDriver.reverse) reversed.Add(b.bodyName);
                    if (b.inverseRotation) inverse.Add(b.bodyName);
                }
            d["emptyFrames"] = empty.Count <= 8 ? string.Join(",", empty.ToArray()) : empty.Count + " bodies";
            d["reversed"] = string.Join(",", reversed.ToArray());
            d["inverseRotation"] = string.Join(",", inverse.ToArray());
            updates.Add(d);
            Log.Info("R8Probe: UpdateCBs #" + updates.Count + " scene " + d["scene"] + " frame " + d["frame"] + " sun " + d["sun"] + " start " + d["start"] +
                     " root " + d["root"] + " rootChildren " + d["rootChildren"] + " homeFrameSet " + d["homeFrameSet"] + " empty [" + d["emptyFrames"] +
                     "] reversed [" + d["reversed"] + "] inverse [" + d["inverseRotation"] + "]");
        }

        public static object Dispatch(string method, string path, IDictionary<string, object> body)
        {
            switch (method + " " + path)
            {
                case "GET /r8/state": return State();
                case "GET /r8/updates": return new Dictionary<string, object> { { "ok", true }, { "updates", updates } };
                case "POST /r8/start": return Start(body);
                default: return null;
            }
        }

        private static object State()
        {
            var r = new Dictionary<string, object> { { "ok", true }, { "scene", HighLogic.LoadedScene.ToString() }, { "frame", Time.frameCount } };
            r["ut"] = Planetarium.GetUniversalTime();
            r["paused"] = Planetarium.fetch != null && Planetarium.fetch.pause;
            r["updateStart"] = Planetarium.fetch != null && Planetarium.fetch.CurrentMainBody != null ? Planetarium.fetch.CurrentMainBody.bodyName : null;
            r["anchor"] = OriginRoot.Anchor != null ? OriginRoot.Anchor.ToString() : null;
            var empty = new List<object>();
            var reversed = new List<object>();
            var inverse = new List<object>();
            var badBodies = new List<object>();
            if (FlightGlobals.Bodies != null)
                foreach (CelestialBody b in FlightGlobals.Bodies)
                {
                    if (b == null) continue;
                    if (!(b.BodyFrame.X.sqrMagnitude > 0.5)) empty.Add(b.bodyName);
                    if (b.orbitDriver != null && b.orbitDriver.reverse) reversed.Add(b.bodyName);
                    if (b.inverseRotation) inverse.Add(b.bodyName);
                    if (!Finite(b.position) || !Finite((Vector3d)b.transform.position)) badBodies.Add(b.bodyName);
                }
            r["emptyFrames"] = empty;
            r["reversed"] = reversed;
            r["inverseRotation"] = inverse;
            r["bodiesNotFinite"] = badBodies;
            CelestialBody home = FlightGlobals.GetHomeBody();
            if (home != null)
            {
                r["home"] = home.bodyName;
                r["homeFrameX"] = V(home.BodyFrame.X);
                r["homeRotationAngle"] = home.rotationAngle;
                r["homeDirectRotAngle"] = home.directRotAngle;
                r["homePosition"] = V(home.position);
                CelestialBody sun = Planetarium.fetch != null ? Planetarium.fetch.Sun : null;
                if (sun != null) r["homeToSunM"] = (sun.position - home.position).magnitude;
                if (OriginRoot.Body != null && sun != null) r["sunToRootM"] = (sun.position - OriginRoot.Body.position).magnitude;
                if (PhysicsFixes.PreciseFloatingOrigin.TryGetKscWorldPosition(out Vector3d ksc))
                {
                    r["kscWorldM"] = ksc.magnitude;
                    home.GetLatLonAlt(ksc, out double lat, out double lon, out double alt);
                    r["kscLat"] = lat; r["kscLon"] = lon; r["kscAlt"] = alt;
                }
            }
            SpaceCenterCamera2 kc = UnityEngine.Object.FindObjectOfType<SpaceCenterCamera2>();
            if (kc != null)
            {
                Traverse tr = Traverse.Create(kc);
                r["kscCameraHeight"] = tr.Field("height").GetValue<float>();
                SurfaceObject so = tr.Field("srfPivot").GetValue<SurfaceObject>();
                if (so != null)
                {
                    r["pivotStarted"] = Traverse.Create(so).Field("started").GetValue<bool>();
                    r["pivotLat"] = so.latitude; r["pivotLon"] = so.longitude; r["pivotAlt"] = so.altitude;
                }
            }
            var cameras = new List<object>();
            var bad = new List<object>();
            foreach (Camera c in Camera.allCameras)
            {
                Vector3 p = c.transform.position;
                cameras.Add(c.name + " " + p.ToString("G5"));
                if (!Finite((Vector3d)p) || !Finite((Vector3d)c.transform.forward)) bad.Add(c.name);
            }
            r["cameras"] = cameras;
            r["camerasNotFinite"] = bad;
            Vessel v = FlightGlobals.ActiveVessel;
            if (HighLogic.LoadedSceneIsFlight && v != null)
            {
                r["vessel"] = v.vesselName;
                r["situation"] = v.situation.ToString();
                r["vesselBody"] = v.mainBody != null ? v.mainBody.bodyName : null;
                r["altitude"] = v.altitude;
                r["latitude"] = v.latitude;
                r["longitude"] = v.longitude;
                r["heightFromTerrain"] = v.heightFromTerrain;
                r["srfSpeed"] = v.srfSpeed;
                r["obtSpeed"] = v.obt_speed;
                r["vesselWorldM"] = ((Vector3d)v.transform.position).magnitude;
                r["packed"] = v.packed;
                if (v.orbit != null) { r["sma"] = v.orbit.semiMajorAxis; r["ecc"] = v.orbit.eccentricity; }
            }
            r["pass"] = empty.Count == 0 && bad.Count == 0 && badBodies.Count == 0;
            return r;
        }

        private static object Start(IDictionary<string, object> body)
        {
            string save = Str(body, "save"), sceneName = (Str(body, "scene") ?? "").ToUpperInvariant(), vesselName = Str(body, "vessel");
            if (HighLogic.LoadedScene != GameScenes.MAINMENU) return Refuse("Only from the main menu.");
            if (string.IsNullOrEmpty(save) || save.IndexOfAny(new[] { '/', '\\', '.' }) >= 0) return Refuse("save must be a plain folder name.");
            if (save == "pgtest" || save == "pgrings") return Refuse("That is one of the owner's saves.");
            string dir = Path.Combine(Path.Combine(KSPUtil.ApplicationRootPath, "saves"), save);
            if (!File.Exists(Path.Combine(dir, "persistent.sfs"))) return Refuse("No such save: " + save);
            if (sceneName != "FLIGHT" && sceneName != "VAB" && sceneName != "SPH") return Refuse("scene must be FLIGHT, VAB or SPH.");
            // Stock's own sequence (MainMenu.OnLoadDialogPipelineFinished), as the bridge's load-save does it.
            HighLogic.SaveFolder = save;
            Game game = GamePersistence.LoadGame("persistent", save, true, true);
            if (game == null) return Refuse("LoadGame returned null.");
            int idx = -1;
            if (sceneName == "FLIGHT")
            {
                List<ProtoVessel> protos = game.flightState != null ? game.flightState.protoVessels : null;
                for (int i = 0; protos != null && i < protos.Count; i++)
                    if (protos[i].vesselName == vesselName) { idx = i; break; }
                if (idx < 0) return Refuse("No vessel named '" + vesselName + "' in " + save + ".");
            }
            HighLogic.CurrentGame = game;
            GamePersistence.UpdateScenarioModules(game);
            if (sceneName == "FLIGHT")
            {
                // M1-VERIFY: Game.Start with startScene FLIGHT resumes the save's active vessel the same way (decompile 1.12.5).
                game.startScene = GameScenes.FLIGHT;
                game.flightState.activeVesselIdx = idx;
            }
            else
            {
                game.startScene = GameScenes.EDITOR;
                game.editorFacility = sceneName == "VAB" ? EditorFacility.VAB : EditorFacility.SPH;
            }
            GamePersistence.SaveGame(game, "persistent", save, SaveMode.OVERWRITE);
            try
            {
                ConfigNode node = ConfigNode.Load(Path.Combine(dir, "persistent.sfs"));
                if (node != null) GameEvents.onGameStatePostLoad.Fire(node);
            }
            catch (Exception e)
            {
                Log.Warn("R8Probe: onGameStatePostLoad listener threw: " + e.Message);
            }
            game.Start();
            return new Dictionary<string, object> { { "ok", true }, { "save", save }, { "scene", sceneName }, { "vesselIndex", idx } };
        }

        private static object Refuse(string reason) => new Dictionary<string, object> { { "ok", false }, { "reason", reason } };

        private static string Str(IDictionary<string, object> body, string key) =>
            body != null && body.TryGetValue(key, out object v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : null;

        private static bool Finite(Vector3d v) => PhysicsFixes.PreciseFloatingOrigin.IsFinite(v);

        private static string V(Vector3d v) => "(" + v.x.ToString("G6", CultureInfo.InvariantCulture) + ", " + v.y.ToString("G6", CultureInfo.InvariantCulture) + ", " +
                                               v.z.ToString("G6", CultureInfo.InvariantCulture) + ")";
    }

    /// <summary>Installs <see cref="R8Probe"/>'s update recorder before the body tree spawns.</summary>
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    internal sealed class R8ProbeInstaller : MonoBehaviour
    {
        private void Awake() => R8Probe.Install();
    }
}
#endif
