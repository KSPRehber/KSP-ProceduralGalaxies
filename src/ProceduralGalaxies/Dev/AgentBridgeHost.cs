#if PG_AGENT_BRIDGE
using System;
using System.Collections.Generic;
using System.Globalization;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Persistence;
using ProceduralGalaxies.PhysicsFixes;
using ProceduralGalaxies.Pool;
using ProceduralGalaxies.Swap;
using UnityEngine;
using UnityEngine.Profiling;

namespace ProceduralGalaxies.Dev
{
    /// <summary>
    /// Dev-only routes for the KSP Agent Bridge (a separate dev tool that finds this class by reflection; no compile-time
    /// reference). They expose the IMGUI pool debug window's actions and its state, which the bridge cannot click.
    /// Built only with <c>-p:PGAgentBridge=true</c> (set it in ProceduralGalaxies.csproj.user), never in release builds.
    /// Called on the Unity main thread. Refusals are <c>{ok:false, reason}</c>; unknown paths return null (404).
    /// </summary>
    public static class AgentBridgeHost
    {
        public const string AgentBridgePrefix = "pg";

        public static object AgentBridgeDispatch(string method, string path, IDictionary<string, object> body)
        {
            switch (method + " " + path)
            {
                case "GET /status": return Status();
                case "POST /galaxy": return CreateGalaxy(body);
                case "POST /materialize": return InTrackStation(() => SwapDebugWindow.MaterializeTest(GalaxyScenario.Instance));
                case "POST /park": return InTrackStation(() => "Parked " + VesselParking.ParkPoolVessels(GalaxyScenario.Instance));
                case "POST /restore": return Restore();
                case "POST /orbit-planet-slot": return OrbitPlanetSlot();
                case "POST /land-on-planet-slot": return LandOnPlanetSlot(body);
                case "POST /swap": return StartSwap(body);
                case "POST /gc": return CollectGarbage();
                case "POST /star-physics": return SetStarPhysics(body);
                default: return null;
            }
        }

        // ------------------------------------------------------------------ reads

        private static Dictionary<string, object> Status()
        {
            GalaxyScenario sc = GalaxyScenario.Instance;
            SwapTransaction tx = SwapTransaction.Instance;
            var d = Ok("status");
            d["scene"] = HighLogic.LoadedScene.ToString();
            d["debugFlag"] = DebugFlag.Enabled;
            d["poolReady"] = PoolRegistry.IsReady;
            d["reskinnerSet"] = SwapTransaction.Reskinner != null;
            d["stockBodyCount"] = PoolInjector.StockBodyCount;
            d["bodyCount"] = FlightGlobals.Bodies?.Count ?? -1;
            d["sun"] = Planetarium.fetch != null && Planetarium.fetch.Sun != null ? Planetarium.fetch.Sun.bodyName : null;
            d["conflicts"] = new List<object>(Bootstrap.Conflicts);
            d["farColliderDisabled"] = FarColliderGuard.DisabledBodyCount;
            d["terrainShaderOffset"] = FloatingOrigin.fetch != null ? (object)FloatingOrigin.TerrainShaderOffset.magnitude : null;
            d["galaxy"] = sc == null ? null : Galaxy(sc);
            d["swap"] = tx == null ? null : new Dictionary<string, object>
            {
                { "step", tx.Step.ToString() },
                { "mode", tx.Mode.ToString() },
                { "busy", tx.Busy },
                { "lastMessage", tx.LastMessage },
                { "swapABA", HighLogic.LoadedSceneIsFlight ? (object)(SwapTransaction.CheckTraveller(SwapMode.SwapABA) ?? "ready") : null },
                { "parkRestore", HighLogic.LoadedSceneIsFlight ? (object)(SwapTransaction.CheckTraveller(SwapMode.ParkRestore) ?? "ready") : null },
            };
            var slots = new List<object>();
            foreach (PoolSlot s in PoolRegistry.Slots) slots.Add(Slot(s, sc));
            d["slots"] = slots;
            d["activeVessel"] = HighLogic.LoadedSceneIsFlight ? ActiveVessel() : null;
            d["star"] = StarStatus();
            d["crewRoster"] = CrewRoster();
            d["memory"] = Memory();
            return d;
        }

        /// <summary>M2 readouts: which star lights and heats the scene, and the numbers stock computes from it.</summary>
        private static Dictionary<string, object> StarStatus()
        {
            CelestialBody scene = Stars.ActiveStar.ForScene();
            var d = new Dictionary<string, object>
            {
                { "starPhysics", PhysicsSettings.StarPhysics },
                { "override", PhysicsSettings.StarPhysicsOverride.HasValue ? (object)PhysicsSettings.StarPhysicsOverride.Value : null },
                { "sceneStar", scene != null ? scene.bodyName : null },
                { "sceneStarLuminosityW", Stars.ActiveStar.LuminosityOf(scene) is double l && !double.IsNaN(l) ? (object)l : null },
                { "sunLightTarget", Sun.Instance != null && Sun.Instance.sun != null ? Sun.Instance.sun.bodyName : null },
                { "flareTarget", SunFlare.Instance != null && SunFlare.Instance.sun != null ? SunFlare.Instance.sun.bodyName : null },
                { "sunBody", FlightIntegrator.sunBody != null ? FlightIntegrator.sunBody.bodyName : null },
                { "solarLuminosity", PhysicsGlobals.Instance != null ? (object)PhysicsGlobals.SolarLuminosity : null },
                { "stockLuminosity", double.IsNaN(Stars.ActiveStar.StockLuminosity) ? null : (object)Stars.ActiveStar.StockLuminosity },
                { "solarLuminosityAtHome", PhysicsGlobals.Instance != null ? (object)PhysicsGlobals.SolarLuminosityAtHome : null },
            };
            Vessel v = HighLogic.LoadedSceneIsFlight ? FlightGlobals.ActiveVessel : null;
            if (v != null)
            {
                d["vesselStar"] = Stars.ActiveStar.ForVessel(v)?.bodyName;
                d["solarFlux"] = v.solarFlux;
                d["directSunlight"] = v.directSunlight;
                d["distanceToSun"] = v.distanceToSun;
                d["externalTemperature"] = v.externalTemperature;
                var panels = new List<object>();
                double ecPerSecond = 0;
                foreach (Part p in v.parts)
                    foreach (PartModule m in p.Modules)
                        if (m is ModuleDeployableSolarPanel sp)
                        {
                            ecPerSecond += sp.flowRate;
                            panels.Add(new Dictionary<string, object>
                            {
                                { "part", p.partInfo?.name },
                                { "state", sp.deployState.ToString() },
                                { "trackingBody", sp.trackingBody != null ? sp.trackingBody.bodyName : null },
                                { "flowRate", sp.flowRate },
                                { "sunAOA", sp.sunAOA },
                                { "chargeRate", sp.chargeRate },
                            });
                        }
                d["panels"] = panels;
                d["panelEcPerSecond"] = ecPerSecond;
            }
            return d;
        }

        private static object SetStarPhysics(IDictionary<string, object> body)
        {
            string on = Str(body, "on");
            if (on == "true") PhysicsSettings.StarPhysicsOverride = true;
            else if (on == "false") PhysicsSettings.StarPhysicsOverride = false;
            else if (on == null || on == "" || on == "null") PhysicsSettings.StarPhysicsOverride = null;
            else return Refuse("on must be true, false or null (use the setting from the config).");
            Stars.ActiveStar.ApplyScene("dev route");
            var d = Ok("starPhysics " + PhysicsSettings.StarPhysics);
            d["star"] = StarStatus();
            return d;
        }

        private static List<object> CrewRoster()
        {
            var list = new List<object>();
            KerbalRoster roster = HighLogic.CurrentGame?.CrewRoster;
            if (roster == null) return list;
            foreach (ProtoCrewMember c in roster.Crew)
                list.Add(new Dictionary<string, object>
                {
                    { "name", c.name },
                    { "status", c.rosterStatus.ToString() },
                    { "seat", c.seatIdx },
                    { "respawnUT", c.UTaR },
                });
            return list;
        }

        private static Dictionary<string, object> Galaxy(GalaxyScenario sc)
        {
            var parked = new List<object>();
            foreach (string system in sc.Parked.Systems)
            {
                if (!Vbid.TryParse(system, out Vbid id)) continue;
                foreach (ConfigNode n in sc.Parked.Get(id))
                    parked.Add(new Dictionary<string, object>
                    {
                        { "system", system },
                        { "name", n.GetValue("name") },
                        { "pid", VbidStamping.ReadPid(n).ToString("N") },
                        { "persistentId", n.GetValue("persistentId") },
                    });
            }
            return new Dictionary<string, object>
            {
                { "initialized", sc.IsInitialized },
                { "seed", sc.IsInitialized ? GalaxySeed.Format(sc.Seed) : null },
                { "densityPerMille", sc.DensityPerMille },
                { "generatorVersion", sc.SaveGeneratorVersion },
                { "poolVersion", sc.SavePoolVersion },
                { "poolCompatible", sc.PoolCompatible },
                { "currentSystem", sc.CurrentSystem?.ToString() },
                { "parkedCount", sc.Parked.Count },
                { "parked", parked },
                { "revertBlocked", sc.RevertBlocked },
                { "swapJournal", sc.SwapJournal?.GetValue("step") },
                { "canRevertToLaunch", HighLogic.LoadedSceneIsFlight ? (object)FlightDriver.CanRevertToPostInit : null },
            };
        }

        private static Dictionary<string, object> Slot(PoolSlot s, GalaxyScenario sc)
        {
            CelestialBody b = s.Body;
            var d = new Dictionary<string, object>
            {
                { "slot", s.Definition.Slot },
                { "internalName", s.Definition.InternalName },
                { "role", s.Definition.Role.ToString() },
                { "parked", s.IsParked },
                { "live", s.CurrentId?.ToString() },
                { "saved", sc?.SlotVbid(s.Definition.Slot)?.ToString() },
                { "index", b != null ? (object)b.flightGlobalsIndex : null },
            };
            if (b == null) return d;
            d["bodyName"] = b.bodyName;
            d["displayName"] = b.displayName;
            d["radius"] = b.Radius;
            d["gravParameter"] = b.gravParameter;
            d["soi"] = b.sphereOfInfluence;
            d["atmosphere"] = b.atmosphere;
            d["atmosphereDepth"] = b.atmosphereDepth;
            d["referenceBody"] = b.referenceBody != null ? b.referenceBody.bodyName : null;
            d["sma"] = b.orbit != null ? (object)b.orbit.semiMajorAxis : null;
            d["isStar"] = b.isStar;
            PlanetariumCamera cam = PlanetariumCamera.fetch;
            d["mapTarget"] = cam != null && b.MapObject != null && cam.targets.Contains(b.MapObject);
            d["orbitDraw"] = b.orbitDriver != null && b.orbitDriver.Renderer != null ? b.orbitDriver.Renderer.drawMode.ToString() : null;
            d["pqsEnabled"] = b.pqsController != null ? (object)b.pqsController.enabled : null;
            if (b.pqsController != null)
                d["pqs"] = new Dictionary<string, object>
                {
                    { "started", b.pqsController.isStarted },
                    { "alive", b.pqsController.isAlive },
                    { "active", b.pqsController.isActive },
                    { "quads", b.pqsController.quads != null },
                    { "inPqsArray", BodyReskinner.InPqsArray(b.pqsController) },
                    { "maxLevel", b.pqsController.maxLevel },
                    { "minDetailDistance", b.pqsController.minDetailDistance },
                };
            d["scaledActive"] = b.scaledBody != null ? (object)b.scaledBody.activeSelf : null;
            return d;
        }

        private static Dictionary<string, object> ActiveVessel()
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null) return null;
            Orbit o = v.orbit;
            return new Dictionary<string, object>
            {
                { "name", v.vesselName },
                { "pid", v.id.ToString("N") },
                { "persistentId", v.persistentId },
                { "mainBody", v.mainBody != null ? v.mainBody.bodyName : null },
                { "poolSlot", PoolRegistry.Find(v.mainBody)?.Definition.InternalName },
                { "situation", v.situation.ToString() },
                { "altitude", v.altitude },
                { "latitude", v.latitude },
                { "longitude", v.longitude },
                { "heightFromTerrain", v.heightFromTerrain },
                { "sma", o?.semiMajorAxis },
                { "ecc", o?.eccentricity },
                { "inc", o?.inclination },
                { "crew", v.GetCrewCount() },
                // Distance of the vessel from Unity's world origin: the floating origin should keep this near zero; far
                // from it, float precision makes meshes jitter or look jagged.
                { "worldDistance", (double)v.transform.position.magnitude },
                { "packed", v.packed },
            };
        }

        private static Dictionary<string, object> Memory()
        {
            var d = new Dictionary<string, object>
            {
                { "gcTotal", GC.GetTotalMemory(false) },
                { "monoUsed", Profiler.GetMonoUsedSizeLong() },
                { "monoHeap", Profiler.GetMonoHeapSizeLong() },
                { "unityAllocated", Profiler.GetTotalAllocatedMemoryLong() },
                { "unityReserved", Profiler.GetTotalReservedMemoryLong() },
            };
            try
            {
                using (var p = System.Diagnostics.Process.GetCurrentProcess())
                {
                    d["workingSet"] = p.WorkingSet64;
                    d["privateBytes"] = p.PrivateMemorySize64;
                }
            }
            catch (Exception e)
            {
                d["processError"] = e.Message;
            }
            return d;
        }

        // ------------------------------------------------------------------ actions

        private static object CreateGalaxy(IDictionary<string, object> body)
        {
            GalaxyScenario sc = GalaxyScenario.Instance;
            if (sc == null) return Refuse("GalaxyScenario is not loaded (load a save first).");
            if (sc.IsInitialized) return Refuse("This save already has a galaxy (seed " + GalaxySeed.Format(sc.Seed) + ").");
            string text = Str(body, "seed");
            if (string.IsNullOrEmpty(text)) return Refuse("seed is required (seed text or a 16-digit seed code).");
            if (!GalaxySeed.TryParse(text, out ulong seed)) return Refuse("Not a usable seed: '" + text + "'.");
            int density = sc.DensityPerMille;
            string densityText = Str(body, "densityPerMille");
            if (!string.IsNullOrEmpty(densityText) && !int.TryParse(densityText, NumberStyles.Integer, CultureInfo.InvariantCulture, out density))
                return Refuse("densityPerMille must be an integer.");
            if (!sc.InitializeGalaxy(seed, density)) return Refuse("InitializeGalaxy refused.");
            var d = Ok("Galaxy created");
            d["seed"] = GalaxySeed.Format(sc.Seed);
            d["densityPerMille"] = sc.DensityPerMille;
            return d;
        }

        private static object InTrackStation(Func<string> action)
        {
            if (HighLogic.LoadedScene != GameScenes.TRACKSTATION) return Refuse("Only in the Tracking Station (scene is " + HighLogic.LoadedScene + ").");
            if (GalaxyScenario.Instance == null) return Refuse("GalaxyScenario is not loaded.");
            if (SwapTransaction.Instance != null && SwapTransaction.Instance.Busy) return Refuse("A swap is running (" + SwapTransaction.Instance.Step + ").");
            return Run(action);
        }

        private static object Restore()
        {
            GalaxyScenario sc = GalaxyScenario.Instance;
            if (sc != null && sc.CurrentSystem == null) return Refuse("The pool shows no system; nothing to restore into.");
            return InTrackStation(() => "Restored " + VesselParking.RestoreSystem(sc.CurrentSystem, sc));
        }

        private static object OrbitPlanetSlot()
        {
            if (!HighLogic.LoadedSceneIsFlight) return Refuse("Only in flight.");
            PoolSlot planet = PoolRegistry.Get(1);
            if (planet?.Body == null || planet.IsParked) return Refuse("The planet slot is parked (materialize a system first).");
            if (FlightGlobals.ActiveVessel == null) return Refuse("No active vessel.");
            return Run(() => SwapDebugWindow.PutInSlotOrbit(planet));
        }

        private static object LandOnPlanetSlot(IDictionary<string, object> body)
        {
            if (!HighLogic.LoadedSceneIsFlight) return Refuse("Only in flight.");
            PoolSlot planet = PoolRegistry.Get(1);
            if (planet?.Body == null || planet.IsParked) return Refuse("The planet slot is parked (materialize a system first).");
            if (FlightGlobals.ActiveVessel == null) return Refuse("No active vessel.");
            // Default spot off the equator and the 0° meridian: those are root-quad edges, where stock PQS shows seams.
            if (!Num(body, "lat", 7, out double lat) || !Num(body, "lon", 23, out double lon) || !Num(body, "height", 10, out double height))
                return Refuse("lat, lon and height must be numbers.");
            return Run(() => SwapDebugWindow.LandOnSlot(planet, lat, lon, height));
        }

        private static bool Num(IDictionary<string, object> body, string key, double fallback, out double value)
        {
            value = fallback;
            string text = Str(body, key);
            return string.IsNullOrEmpty(text) || double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        private static object StartSwap(IDictionary<string, object> body)
        {
            string modeText = Str(body, "mode");
            SwapMode mode;
            if (modeText == "SwapABA") mode = SwapMode.SwapABA;
            else if (modeText == "ParkRestore") mode = SwapMode.ParkRestore;
            else return Refuse("mode must be SwapABA or ParkRestore.");
            if (SwapTransaction.Instance == null) return Refuse("SwapTransaction addon is missing.");
            if (!SwapTransaction.Instance.TryStart(mode, out string reason)) return Refuse(reason);
            return Ok("Swap " + mode + " started; poll /status swap.step until Done or Failed.");
        }

        private static object CollectGarbage()
        {
            long before = GC.GetTotalMemory(false);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            var d = Ok("Collected");
            d["gcBefore"] = before;
            d["memory"] = Memory();
            return d;
        }

        // ------------------------------------------------------------------ plumbing

        private static object Run(Func<string> action)
        {
            try
            {
                return Ok(action());
            }
            catch (Exception e)
            {
                Log.Error("Agent bridge action failed: " + e);
                return Refuse(e.GetType().Name + ": " + e.Message);
            }
        }

        private static string Str(IDictionary<string, object> body, string key) =>
            body != null && body.TryGetValue(key, out object v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : null;

        private static Dictionary<string, object> Ok(string message) =>
            new Dictionary<string, object> { { "ok", true }, { "message", message } };

        private static Dictionary<string, object> Refuse(string reason) =>
            new Dictionary<string, object> { { "ok", false }, { "reason", reason } };
    }
}
#endif
