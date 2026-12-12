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
                case "GET /ground-check": return GroundCheck();
                case "POST /galaxy": return CreateGalaxy(body);
                case "POST /materialize": return Materialize(body);
                case "POST /park": return Park(body);
                case "POST /restore": return Restore(body);
                case "POST /orbit-planet-slot": return OrbitPlanetSlot(body);
                case "POST /land-on-planet-slot": return LandOnPlanetSlot(body);
                case "POST /swap": return StartSwap(body);
                case "POST /gc": return CollectGarbage();
                case "POST /star-physics": return SetStarPhysics(body);
                case "POST /map": return SetMapView(body);
                case "POST /remove-vessels": return RemoveVessels(body);
                case "POST /quad-resync":
                    StockFixes.StoredQuadResync.Enabled = Str(body, "on") == "true";
                    return new Dictionary<string, object> { { "ok", true }, { "enabled", StockFixes.StoredQuadResync.Enabled } };
                case "GET /home-guards": return HomeGuards();
                case "POST /home-guards": return SetHomeGuards(body);
                default: return TemplateProbe.Dispatch(method, path, body) ?? CodecProbe.Dispatch(method, path, body) ?? P5Probe.Dispatch(method, path, body) ?? MapProbe.Dispatch(method, path, body) ?? RingProbe.Dispatch(method, path, body) ?? GroundProbe.Dispatch(method, path, body) ?? TravelProbe.Dispatch(method, path, body) ?? TravelRoutes.Dispatch(method, path, body) ?? TrackingRoutes.Dispatch(method, path, body) ?? DpoolProbe.Dispatch(method, path, body) ?? SplitLoadRoutes.Dispatch(method, path, body) ?? MethodTimer.Dispatch(method, path, body) ?? TextureProbe.Dispatch(method, path, body) ?? DeepSkyProbe.Dispatch(method, path, body) ?? StockFixProbe.Dispatch(method, path, body) ?? OriginProbe.Dispatch(method, path, body) ?? CareerProbe.Dispatch(method, path, body) ?? SkyFrameProbe.Dispatch(method, path, body) ?? HideProbe.Dispatch(method, path, body) ?? CentreProbe.Dispatch(method, path, body) ?? FlightProbe.Dispatch(method, path, body) ?? Fly5Probe.Dispatch(method, path, body) ?? Fly5FixProbe.Dispatch(method, path, body) ?? WarpProbe.Dispatch(method, path, body) ?? FrameTrace.Dispatch(method, path, body) ?? BtwProbe.Dispatch(method, path, body) ?? ExitProbe.Dispatch(method, path, body) ?? MemProbe.Dispatch(method, path, body);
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
            d["looks"] = new Dictionary<string, object>
            {
                { "texturesApplied", ScaledLooks.TexturesApplied }, { "uploadMs", ScaledLooks.UploadMs }, { "lastWorkerMs", ScaledLooks.LastWorkerMs },
            };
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
            d["pool"] = PoolStatus();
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
                { "lightScale", Stars.StarLight.LastScale },
                { "lightIntensity", Sun.Instance != null && Sun.Instance.sunLight != null ? (object)Sun.Instance.sunLight.intensity : null },
                { "lightColor", Sun.Instance != null && Sun.Instance.sunLight != null ? (object)Sun.Instance.sunLight.color.ToString() : null },
                { "sunAU", Sun.Instance != null ? (object)Sun.Instance.AU : null },
                { "flareAU", SunFlare.Instance != null ? (object)SunFlare.Instance.AU : null },
                { "flareEnabled", SunFlare.Instance != null && SunFlare.Instance.sunFlare != null ? (object)SunFlare.Instance.sunFlare.enabled : null },
                { "flareBrightness", SunFlare.Instance != null && SunFlare.Instance.sunFlare != null ? (object)SunFlare.Instance.sunFlare.brightness : null },
                { "starScaledScale", scene != null && scene.scaledBody != null ? (object)scene.scaledBody.transform.localScale.x : null },
                { "localTimeAtVessel", HighLogic.LoadedSceneIsFlight && FlightGlobals.ActiveVessel != null && Sun.Instance != null
                    ? (object)Sun.Instance.GetLocalTimeAtPosition(FlightGlobals.ActiveVessel.GetWorldPos3D(), FlightGlobals.ActiveVessel.mainBody) : null },
                // Tracking Station and map view (Stars/MapStarLight.cs): the star the map's light and flare come from, its slot
                // group, the luminosity its group's stored spec gives it, and the star spec the flare was last set for.
                { "mapStar", Stars.MapStarLight.Current != null ? Stars.MapStarLight.Current.bodyName : null },
                { "mapStarGroup", Stars.MapStarLight.Current != null ? (object)PoolRegistry.GroupOf(Stars.MapStarLight.Current) : null },
                { "mapStarLuminosityW", Stars.MapStarLight.Current != null && Stars.ActiveStar.LuminosityOf(Stars.MapStarLight.Current) is double ml && !double.IsNaN(ml)
                    ? (object)ml : null },
                { "mapFlareFor", Stars.MapStarLight.FlareFor },
                { "flareMultiplier", SunFlare.Instance != null ? (object)SunFlare.Instance.brightnessMultiplier : null },
                { "flareColor", SunFlare.Instance != null && SunFlare.Instance.sunFlare != null ? SunFlare.Instance.sunFlare.color.ToString() : null },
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

        /// <summary>Live answers of the queries the home-system guards filter (Stars/HomeSystemGuards.cs), for before/after checks.</summary>
        private static object HomeGuards()
        {
            var d = Ok("home guards");
            d["enabled"] = Stars.HomeSystemGuards.Enabled;
            var hits = new Dictionary<string, object>();
            foreach (var kv in Stars.HomeSystemGuards.Hits) hits[kv.Key] = kv.Value;
            d["hits"] = hits;
            Func<IEnumerable<CelestialBody>, List<object>> names = list =>
            {
                var r = new List<object>();
                if (list != null) foreach (CelestialBody b in list) r.Add(b != null ? b.bodyName : null);
                return r;
            };
            d["solarExtents"] = Try(() => FinePrint.Utilities.CelestialUtilities.GetSolarExtents());
            foreach (double sma in new[] { 2e10, 1e11, 2e11 })
                d["sentinel" + sma.ToString("0e0", CultureInfo.InvariantCulture)] = Try(() =>
                {
                    bool ok = SentinelMission.SentinelUtilities.FindInnerAndOuterBodies(sma, out CelestialBody inner, out CelestialBody outer);
                    return ok + " " + inner?.bodyName + " / " + outer?.bodyName;
                });
            d["childrenOfSun"] = Try(() => names(FinePrint.Utilities.CelestialUtilities.ChildrenOf(Planetarium.fetch.Sun)));
            d["nextUnreached"] = Try(() => names(FinePrint.Utilities.ProgressUtilities.GetNextUnreached(20, FinePrint.Utilities.MannedStatus.ANY)));
            d["flybyComplete"] = Try(() => names(FinePrint.Utilities.ProgressUtilities.GetBodiesProgress(
                FinePrint.Utilities.ProgressType.FLYBY, true, FinePrint.Utilities.MannedStatus.ANY)));
            return d;
        }

        private static object Try(Func<object> f)
        {
            try { return f(); }
            catch (Exception e) { return "threw " + e.GetType().Name + ": " + e.Message; }
        }

        private static object SetHomeGuards(IDictionary<string, object> body)
        {
            string on = Str(body, "enabled");
            if (on == "true") Stars.HomeSystemGuards.Enabled = true;
            else if (on == "false") Stars.HomeSystemGuards.Enabled = false;
            else return Refuse("enabled must be true or false.");
            return HomeGuards();
        }

        /// <summary>
        /// Removes every vessel whose shown name starts with <c>prefix</c> (test vessels left at the same spots by earlier
        /// runs), as the Tracking Station's Terminate does, then saves. Space Center only, where no scene list holds them.
        /// Only vessels of the shown system are in the game; parked ones of other systems stay parked.
        /// </summary>
        private static object RemoveVessels(IDictionary<string, object> body)
        {
            if (HighLogic.LoadedScene != GameScenes.SPACECENTER) return Refuse("Only at the Space Center.");
            string prefix = Str(body, "prefix");
            if (string.IsNullOrEmpty(prefix) || prefix.Length < 3) return Refuse("prefix (3 characters or more) is required.");
            var removed = new List<object>();
            foreach (Vessel v in FlightGlobals.Vessels.ToArray())
            {
                if (v == null) continue;
                string shown = KSP.Localization.Localizer.Format(v.vesselName);
                if (!shown.StartsWith(prefix, StringComparison.Ordinal) && !v.vesselName.StartsWith(prefix, StringComparison.Ordinal)) continue;
                GameEvents.onVesselTerminated.Fire(v.protoVessel);
                foreach (ProtoCrewMember c in v.GetVesselCrew()) c.StartRespawnPeriod();
                removed.Add(shown + " (" + (v.mainBody != null ? v.mainBody.bodyName : "?") + ")");
                UnityEngine.Object.DestroyImmediate(v.gameObject);
            }
            GamePersistence.SaveGame("persistent", HighLogic.SaveFolder, SaveMode.OVERWRITE);
            return new Dictionary<string, object> { { "ok", true }, { "removed", removed.Count }, { "vessels", removed } };
        }

        private static object SetMapView(IDictionary<string, object> body)
        {
            if (!HighLogic.LoadedSceneIsFlight) return Refuse("Only in flight.");
            string on = Str(body, "on");
            if (on == "true") { if (!MapView.MapIsEnabled) MapView.EnterMapView(); }
            else if (on == "false") { if (MapView.MapIsEnabled) MapView.ExitMapView(); }
            else return Refuse("on must be true or false.");
            return Ok("map " + (on == "true" ? "on" : "off"));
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
                { "groups", GalaxyGroups(sc) },
                { "here", HereStatus() },
                { "lastGroups", LastGroups(sc) },
                { "lastVesselCheck", new Dictionary<string, object>
                    {
                        { "confirmedByGroup", new List<object>(Array.ConvertAll(VbidStamping.LastConfirmedByGroup, n => (object)n)) },
                        { "parked", VbidStamping.LastParked },
                        { "ut", double.IsNaN(VbidStamping.LastCheckUt) ? null : (object)VbidStamping.LastCheckUt },
                    } },
                { "parkedCount", sc.Parked.Count },
                { "parked", parked },
                { "revertBlocked", sc.RevertBlocked },
                { "swapJournal", sc.SwapJournal?.GetValue("step") },
                { "canRevertToLaunch", HighLogic.LoadedSceneIsFlight ? (object)FlightDriver.CanRevertToPostInit : null },
            };
        }

        /// <summary>
        /// Each slot group's state in the save (docs/double-pool-plan.md §2): its system and star, load order, slot map size,
        /// the vessels in it now and those parked under its system. Groups this build did not inject are listed too
        /// (<c>injected</c> false).
        /// </summary>
        private static List<object> GalaxyGroups(GalaxyScenario sc)
        {
            var list = new List<object>();
            for (int g = 0; g < sc.GroupCount; g++)
            {
                Vbid system = sc.SystemIn(g);
                Core.Ksp.KspBodySpec star = sc.MaterializedIn(g)?.Bodies.Count > 0 ? sc.MaterializedIn(g).Bodies[0].Spec : null;
                bool injected = g < PoolRegistry.GroupCount;
                list.Add(new Dictionary<string, object>
                {
                    { "group", g },
                    { "injected", injected },
                    { "system", system?.ToString() },
                    { "name", star?.DisplayName },
                    { "loadOrder", sc.LoadOrderOf(g) },
                    { "slotsMapped", sc.SlotMapOf(g).Count },
                    { "bodies", sc.MaterializedIn(g)?.Bodies.Count ?? 0 },
                    { "starLuminosityW", star?.Star != null ? (object)star.Star.LuminosityW : null },
                    { "starTemperatureK", star?.Star != null ? (object)star.Star.TemperatureK : null },
                    { "vessels", injected ? VesselsInGroup(g) : new List<object>() },
                    { "parkedOfSystem", system != null ? sc.Parked.Get(system).Count : 0 },
                });
            }
            return list;
        }

        /// <summary>
        /// Where you are (double pool step 3, <see cref="WhereYouAre"/>) and the group a load would never replace (step 4,
        /// <see cref="SystemLoader.HereGroupForLoad"/>), with the dev override of the load group.
        /// </summary>
        private static Dictionary<string, object> HereStatus()
        {
            CelestialBody star = WhereYouAre.Star();
            CelestialBody trip = WhereYouAre.TripStar();
            return new Dictionary<string, object>
            {
                { "star", star != null ? star.bodyName : null }, { "group", WhereYouAre.Group() }, { "there", WhereYouAre.There() },
                { "system", WhereYouAre.System()?.ToString() }, { "tripStar", trip != null ? trip.bodyName : null },
                { "loadHereGroup", SystemLoader.HereGroupForLoad() }, { "loadGroupOverride", SystemLoader.GroupOverride },
            };
        }

        /// <summary>The sticky group of every system shown so far (Q7; the save's <c>LASTGROUP</c>).</summary>
        private static Dictionary<string, object> LastGroups(GalaxyScenario sc)
        {
            var d = new Dictionary<string, object>();
            foreach (KeyValuePair<string, int> kv in sc.LastGroups()) d[kv.Key] = kv.Value;
            return d;
        }

        /// <summary>
        /// The layout this build injected (docs/double-pool-plan.md §2), for the <c>layout</c> test: groups, each group's
        /// star and where it is. <c>starSeparationM</c> is group 1's star's distance from group 0's (2 × the distance when
        /// opposite), from their orbits, which are set whether the stars are shown or parked.
        /// </summary>
        private static Dictionary<string, object> PoolStatus()
        {
            var groups = new List<object>();
            Orbit first = PoolRegistry.ProxyOf(0)?.Body?.orbit;
            double ut = Planetarium.fetch != null ? Planetarium.GetUniversalTime() : 0;
            for (int g = 0; g < PoolRegistry.GroupCount; g++)
            {
                PoolSlot proxy = PoolRegistry.ProxyOf(g);
                Orbit o = proxy?.Body?.orbit;
                int shown = 0;
                foreach (PoolSlot s in PoolRegistry.SlotsOf(g)) if (!s.IsParked) shown++;
                groups.Add(new Dictionary<string, object>
                {
                    { "group", g },
                    { "system", GalaxyScenario.Instance?.SystemIn(g)?.ToString() },
                    { "slots", PoolRegistry.SlotsOf(g).Count },
                    { "shown", shown },
                    { "proxy", proxy?.Definition.InternalName },
                    { "proxyIndex", proxy?.Body != null ? (object)proxy.Body.flightGlobalsIndex : null },
                    { "proxyParked", proxy?.IsParked },
                    { "proxyPhaseRad", PoolLayout.ProxyPhaseRad(g) },
                    { "starSeparationM", o != null && first != null && g > 0
                        ? (object)(o.getRelativePositionAtUT(ut) - first.getRelativePositionAtUT(ut)).magnitude : null },
                });
            }
            PlanetariumCamera cam = PlanetariumCamera.fetch;
            return new Dictionary<string, object>
            {
                { "version", PoolLayout.Version },
                { "groupCount", PoolRegistry.GroupCount },
                { "slotsPerGroup", PoolLayout.SlotsPerGroup },
                { "slotCount", PoolRegistry.Slots.Count },
                { "proxyDistanceM", PoolLayout.ProxyDistanceM },
                { "proxySoiM", PoolLayout.ProxySphereOfInfluenceM },
                { "secondProxyPhaseRad", PoolLayout.SecondProxyPhaseRad },
                { "mapMaxDistance", cam != null ? (object)cam.maxDistance : null },
                { "groups", groups },
            };
        }

        private static Dictionary<string, object> Slot(PoolSlot s, GalaxyScenario sc)
        {
            CelestialBody b = s.Body;
            var d = new Dictionary<string, object>
            {
                { "slot", s.Definition.Slot },
                { "group", s.Definition.Group },
                { "groupSlot", s.Definition.GroupSlot },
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
            d["ocean"] = b.ocean;
            d["afgSet"] = b.afg != null;
            if (b.afg != null)
            {
                d["afgScaleToApply"] = b.afg.scaleToApply;
                Color wl = b.afg.waveLength, inv = b.afg.invWaveLength;
                d["afgWaveLength"] = new[] { wl.r, wl.g, wl.b };
                d["afgInvWaveLength"] = new[] { inv.r, inv.g, inv.b };
                d["afgObject"] = b.afg.gameObject.name + (b.afg.gameObject.activeInHierarchy ? "" : " (inactive)");
                d["afgCount"] = b.scaledBody != null ? b.scaledBody.GetComponentsInChildren<AtmosphereFromGround>(true).Length : 0;
                d["afgOuterRadius"] = b.afg.outerRadius;
                d["afgExpectedOuter"] = b.Radius * b.afg.scaleToApply / 6000.0;
            }
            d["children"] = b.orbitingBodies != null ? b.orbitingBodies.Count : -1;
            Renderer sr = b.scaledBody != null ? b.scaledBody.GetComponent<Renderer>() : null;
            if (sr != null && sr.sharedMaterial != null && sr.sharedMaterial.HasProperty("_MainTex"))
                d["scaledMainTex"] = sr.sharedMaterial.GetTexture("_MainTex")?.name;
            d["referenceBody"] = b.referenceBody != null ? b.referenceBody.bodyName : null;
            d["sma"] = b.orbit != null ? (object)b.orbit.semiMajorAxis : null;
            d["meanAnomalyAtEpoch"] = b.orbit != null ? (object)b.orbit.meanAnomalyAtEpoch : null;
            d["inPlanetariumOrbits"] = b.orbitDriver != null && Planetarium.Orbits != null && Planetarium.Orbits.Contains(b.orbitDriver);
            d["active"] = b.gameObject.activeSelf;
            // Scaled-space position magnitude (scaled units, 1/6000 of metres): large values mean float steps of
            // magnitude/2^23 in where the planet and its orbit line are drawn.
            d["scaledPosMag"] = b.scaledBody != null ? (object)(double)b.scaledBody.transform.position.magnitude : null;
            d["isStar"] = b.isStar;
            PlanetariumCamera cam = PlanetariumCamera.fetch;
            d["mapTarget"] = cam != null && b.MapObject != null && cam.targets.Contains(b.MapObject);
            d["orbitDraw"] = b.orbitDriver != null && b.orbitDriver.Renderer != null ? b.orbitDriver.Renderer.drawMode.ToString() : null;
            OrbitRendererBase orr = b.orbitDriver != null ? b.orbitDriver.Renderer : null;
            if (orr != null)
                d["orbitLine"] = new Dictionary<string, object>
                {
                    { "updateMode", b.orbitDriver.updateMode.ToString() }, { "line", orr.OrbitLine != null }, { "active", orr.OrbitLine != null && orr.OrbitLine.active },
                    { "orbitColor", orr.orbitColor.ToString() }, { "nodeColor", orr.nodeColor.ToString() }, { "enabled", orr.enabled },
                    { "opacity", HarmonyLib.Traverse.Create(orr).Field("lineOpacity").GetValue<float>() },
                    { "ratio", HarmonyLib.Traverse.Create(orr).Field("CamVsSmaRatio").GetValue<float>() },
                    { "ratioRange", orr.lowerCamVsSmaRatio + "-" + orr.upperCamVsSmaRatio },
                };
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
                    { "terrain", TerrainInfo(b.pqsController) },
                    { "minDetailDistance", b.pqsController.minDetailDistance },
                };
            d["scaledActive"] = b.scaledBody != null ? (object)b.scaledBody.activeSelf : null;
            return d;
        }

        private static Dictionary<string, object> TerrainInfo(PQS pqs)
        {
            PGTerrainMod t = pqs.GetComponentInChildren<PGTerrainMod>(true);
            if (t == null) return null;
            var d = new Dictionary<string, object>
            {
                { "field", t.Field != null ? t.Field.Spec.Kind.ToString() : "smooth" },
                { "modEnabled", t.modEnabled },
                { "quadsBuilt", t.QuadsBuilt },
                { "usPerQuad", t.QuadsBuilt > 0 ? t.QuadMicroseconds / t.QuadsBuilt : 0 },
            };
            if (t.Field != null)
            {
                d["minHeight"] = t.Field.Spec.MinHeightM;
                d["maxHeight"] = t.Field.Spec.MaxHeightM;
                d["ocean"] = t.Field.Spec.HasOcean;
                d["biomes"] = string.Join(",", new List<string>(t.Field.Biomes).ToArray());
                d["style"] = t.Field.Spec.Style.ToString();
                d["version"] = t.Field.Spec.Version;
                d["features"] = t.Field.Spec.Features.ToString();
                if (t.Field.Spec.Landforms.Any) d["landforms"] = t.Field.Spec.Landforms.ToString();
                // Feature probe points (two per volcano, two per basin, one per trough, then the landforms' in TerrainField's
                // order) as stock latitude/longitude, so tests can land on them.
                var probes = new List<object>();
                foreach (var (x, y, z) in t.Field.FeatureProbes())
                {
                    Core.Surface.SurfaceSample s = t.Field.Sample(x, y, z);
                    probes.Add(new Dictionary<string, object>
                    {
                        { "lat", Math.Asin(Math.Max(-1, Math.Min(1, y))) * 180 / Math.PI },
                        { "lon", Math.Atan2(z, x) * 180 / Math.PI },
                        { "height", s.Height },
                        { "biome", t.Field.Biomes[s.Biome] },
                    });
                }
                d["featureProbes"] = probes;
            }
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
                // Landed vessels (P3 step 7): stock refuses to save above 0.3 m/s; the ray finds the terrain collider below.
                { "srfSpeed", v.srf_velocity.magnitude },
                { "holdPhysics", v.HoldPhysics },
                { "frameRotating", FlightGlobals.RefFrameIsRotating },
                { "groundRay", GroundRay(v) },
            };
        }

        /// <summary>Distance from the vessel's centre of mass down to the terrain collider (layer 15), or null.</summary>
        private static object GroundRay(Vessel v)
        {
            if (v.mainBody == null) return null;
            Vector3d down = -(v.CoMD - v.mainBody.position).normalized;
            return Physics.Raycast(v.CoMD, down, out RaycastHit hit, 500f, 1 << 15, QueryTriggerInteraction.Ignore) ? (object)hit.distance : null;
        }

        /// <summary>
        /// GET /ground-check: the ground under the active vessel as physics sees it, for the landed-reload bug of P3 step 7
        /// (StockFixes.StoredQuadResync): the frame and the body's rotation, what the ray down hits, the body's max-level
        /// quads and how far they sit from their place, and any enabled collider beyond PhysX's 1e7 m range. Scans the scene:
        /// call it only when needed.
        /// </summary>
        private static object GroundCheck()
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null || v.mainBody == null) return Refuse("Needs an active vessel.");
            CelestialBody b = v.mainBody;
            PQS pqs = b.pqsController;
            return new Dictionary<string, object>
            {
                { "ok", true }, { "body", b.bodyName }, { "situation", v.situation.ToString() }, { "packed", v.packed },
                { "holdPhysics", v.HoldPhysics }, { "frameRotating", FlightGlobals.RefFrameIsRotating },
                { "srfSpeed", v.srf_velocity.magnitude }, { "altitude", v.altitude },
                { "terrainAlt", pqs != null ? pqs.GetSurfaceHeight(b.GetRelSurfaceNVector(v.latitude, v.longitude)) - b.Radius : (double?)null },
                { "groundRotSpeed", b.getRFrmVel(v.CoMD).magnitude }, { "rotationPeriod", b.rotationPeriod },
                { "groundRay", GroundRay(v) }, { "rayHit", RayHit(v) }, { "maxQuads", MaxQuads(v) }, { "farColliders", FarColliders() },
            };
        }

        /// <summary>What a ray straight down from the vessel hits first (any layer stock's ground check uses).</summary>
        private static Dictionary<string, object> RayHit(Vessel v)
        {
            Vector3d down = -(v.CoMD - v.mainBody.position).normalized;
            if (!Physics.Raycast(v.CoMD, down, out RaycastHit hit, 2000f, 1 << 15, QueryTriggerInteraction.Ignore)) return null;
            Collider c = hit.collider;
            PQ q = c.GetComponent<PQ>();
            return new Dictionary<string, object>
            {
                { "distance", hit.distance }, { "name", c.name }, { "type", c.GetType().Name }, { "layer", c.gameObject.layer },
                { "root", c.transform.root.name }, { "quadLevel", q != null ? (object)q.subdivision : null },
                { "part", c.GetComponentInParent<Part>() != null }, { "enabled", c.enabled },
                { "parent", c.transform.parent != null ? c.transform.parent.name : null },
                { "quadSphere", q != null && q.sphereRoot != null ? q.sphereRoot.name : null },
            };
        }

        /// <summary>
        /// The body's max-level quads wherever stock parents them (PQStorage): how many, how many with a collider, the
        /// nearest one, and whether its own collider is hit by a ray straight down (PhysX bypassed by Collider.Raycast).
        /// </summary>
        private static Dictionary<string, object> MaxQuads(Vessel v)
        {
            PQS pqs = v.mainBody?.pqsController;
            if (pqs == null) return null;
            int n = 0, withCollider = 0, within2km = 0;
            PQ best = null;
            double bestD = double.MaxValue;
            foreach (PQ q in UnityEngine.Object.FindObjectsOfType<PQ>())
            {
                if (q.sphereRoot != pqs || q.subdivision < pqs.maxLevel) continue;
                n++;
                if (q.meshCollider != null && q.meshCollider.enabled) withCollider++;
                double d = ((Vector3d)q.transform.position - v.CoMD).magnitude;
                if (d < 2000) within2km++;
                if (d < bestD) { bestD = d; best = q; }
            }
            var r = new Dictionary<string, object>
            {
                { "count", n }, { "withCollider", withCollider }, { "within2km", within2km },
                { "storedOffsetM", StockFixes.StoredQuadResync.MaxError(pqs) }, { "resyncs", StockFixes.StoredQuadResync.Count },
                { "resyncEnabled", StockFixes.StoredQuadResync.Enabled },
            };
            if (best != null)
            {
                r["nearest"] = bestD;
                r["nearestName"] = best.name;
                r["nearestVisible"] = best.isVisible;
                r["nearestCollider"] = best.meshCollider == null ? "none" : best.meshCollider.enabled ? "enabled" : "disabled";
                Vector3d down = -(v.CoMD - v.mainBody.position).normalized;
                if (best.meshCollider != null && best.meshCollider.enabled)
                    r["colliderRay"] = best.meshCollider.Raycast(new Ray(v.CoMD, down), out RaycastHit h, 2000f) ? (object)h.distance : null;
            }
            return r;
        }

        /// <summary>Enabled colliders more than 1e7 m from the world origin (PhysX raycasts fail with any of them).</summary>
        private static Dictionary<string, object> FarColliders()
        {
            int n = 0;
            var names = new List<string>();
            foreach (Collider c in UnityEngine.Object.FindObjectsOfType<Collider>())
            {
                if (!c.enabled || !c.gameObject.activeInHierarchy) continue;
                if (c.bounds.center.magnitude < 1e7f) continue;
                n++;
                if (names.Count < 6) names.Add(c.name + " (" + c.transform.root.name + ", layer " + c.gameObject.layer + ", " + c.bounds.center.magnitude.ToString("E2") + " m)");
            }
            return new Dictionary<string, object> { { "count", n }, { "examples", names } };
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

        /// <summary>
        /// The slot group a dev route acts on (docs/double-pool-plan.md §3, "Dev probes"): body <c>group</c> (a number), else
        /// the group showing body <c>star</c>'s system, else 0. False with <paramref name="error"/> for a bad value.
        /// </summary>
        internal static bool GroupArg(IDictionary<string, object> body, out int group, out string error)
        {
            error = null;
            group = 0;
            string text = Str(body, "group");
            if (!string.IsNullOrEmpty(text))
            {
                if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out group) && group >= 0 && group < PoolRegistry.GroupCount)
                    return true;
                error = "group must be a slot group of this build (0 to " + (PoolRegistry.GroupCount - 1) + ").";
                return false;
            }
            string starText = Str(body, "star");
            GalaxyScenario sc = GalaxyScenario.Instance;
            if (starText != null && sc != null && Vbid.TryParse(starText, out Vbid star) && sc.GroupShowing(star) >= 0)
                group = sc.GroupShowing(star);
            return true;
        }

        /// <summary>
        /// The vessels in <paramref name="group"/>'s system: in flight the live ones by main body, elsewhere the protos by REF
        /// (what Tracking Station parking works on). Each with its pid, shown name, body, situation and semi-major axis.
        /// </summary>
        internal static List<object> VesselsInGroup(int group)
        {
            var list = new List<object>();
            if (HighLogic.LoadedSceneIsFlight)
            {
                foreach (Vessel v in VesselParking.GroupVessels(group))
                    list.Add(VesselEntry(v.id, v.vesselName, v.mainBody, v.situation.ToString(), v.orbit != null ? (double?)v.orbit.semiMajorAxis : null));
                return list;
            }
            var indices = new HashSet<int>();
            foreach (PoolSlot s in PoolRegistry.SlotsOf(group)) if (s.Body != null) indices.Add(s.Body.flightGlobalsIndex);
            List<ProtoVessel> protos = HighLogic.CurrentGame?.flightState?.protoVessels;
            if (protos != null)
                foreach (ProtoVessel pv in protos)
                    if (pv?.orbitSnapShot != null && indices.Contains(pv.orbitSnapShot.ReferenceBodyIndex))
                        list.Add(VesselEntry(pv.vesselID, pv.vesselName, Persistence.VbidStamping.BodyAt(pv.orbitSnapShot.ReferenceBodyIndex),
                                             pv.situation.ToString(), pv.orbitSnapShot.semiMajorAxis));
            return list;
        }

        private static Dictionary<string, object> VesselEntry(Guid pid, string name, CelestialBody body, string situation, double? sma) =>
            new Dictionary<string, object>
            {
                { "pid", pid.ToString("N") }, { "name", KSP.Localization.Localizer.Format(name) }, { "body", body != null ? body.bodyName : null },
                { "situation", situation }, { "sma", sma },
            };

        /// <summary>Body: <c>group</c> (default 0, or the group showing <c>star</c>), or <c>group</c> = "all" for every group.</summary>
        private static object Park(IDictionary<string, object> body)
        {
            int group = -1;
            if (Str(body, "group") != "all" && !GroupArg(body, out group, out string error)) return Refuse(error);
            return InTrackStation(() => "Parked " + VesselParking.ParkPoolVessels(GalaxyScenario.Instance, group) +
                                        (group >= 0 ? " (group " + group + ")" : " (every group)"));
        }

        /// <summary>Restores the parked vessels of the system <c>group</c> shows (default 0, or the group showing <c>star</c>).</summary>
        private static object Restore(IDictionary<string, object> body)
        {
            GalaxyScenario sc = GalaxyScenario.Instance;
            if (!GroupArg(body, out int group, out string error)) return Refuse(error);
            Vbid system = sc?.SystemIn(group);
            if (sc != null && system == null) return Refuse("Group " + group + " shows no system; nothing to restore into.");
            return InTrackStation(() => "Restored " + VesselParking.RestoreSystem(system, sc));
        }

        /// <summary>
        /// Body: <c>want</c> = comma list of TestSystems.Want flags (Giant, Moons, Ocean, Companion, MoonWithAir), or
        /// <c>star</c> = a star VBID to materialize exactly; <c>group</c> = the slot group to load it into (default 0), or
        /// "auto" for the galaxy map's group choice (docs/double-pool-plan.md Q3, Q7: <see cref="SystemLoader.GroupFor"/>; for a
        /// "want" search, an empty group, else one holding no vessels, else the one loaded longer ago). A system the other
        /// group shows is refused (DP4). Unlike the galaxy map's load (POST /gmap/load) it shows no notice.
        /// </summary>
        private static object Materialize(IDictionary<string, object> body)
        {
            int group = 0;
            if (Str(body, "group") == "auto")
            {
                GalaxyScenario sc = GalaxyScenario.Instance;
                if (sc == null) return Refuse("GalaxyScenario is not loaded.");
                int n = Math.Min(sc.GroupCount, PoolRegistry.GroupCount); // only groups this build injected
                var systems = new Vbid[n];
                var orders = new long[n];
                var holds = new bool[n];
                for (int g = 0; g < n; g++)
                {
                    systems[g] = sc.SystemIn(g);
                    orders[g] = sc.LoadOrderOf(g);
                    holds[g] = VesselsInGroup(g).Count > 0;
                }
                // With a star: the galaxy map's rule (SystemLoader.GroupFor: sticky group, never the map target's group). Without
                // one (a "want" search): Q3's order with no here group.
                if (Vbid.TryParse(Str(body, "star"), out Vbid wanted) && wanted != null)
                {
                    group = SystemLoader.GroupFor(wanted, out string why);
                    if (group < 0) return Refuse(why ?? "No slot group can take that system now.");
                }
                else group = Core.Ksp.PoolGroups.Choose(systems, orders, holds, -1);
                if (group < 0) return Refuse("No slot group can take a system now.");
            }
            else if (!GroupArg(body, out group, out string error)) return Refuse(error); // default 0, or the group already showing star
            TestSystems.Want want = TestSystems.Want.AnyPlanet;
            string wantText = Str(body, "want");
            if (wantText != null)
                foreach (string part in wantText.Split(','))
                {
                    if (part.Trim().Length == 0) continue;
                    try { want |= (TestSystems.Want)Enum.Parse(typeof(TestSystems.Want), part.Trim(), true); }
                    catch (ArgumentException) { return Refuse("Unknown want '" + part + "'."); }
                }
            Vbid star = null;
            string starText = Str(body, "star");
            if (starText != null && !Vbid.TryParse(starText, out star)) return Refuse("Bad star VBID '" + starText + "'.");
            object r = InTrackStation(() => SwapDebugWindow.MaterializeTest(GalaxyScenario.Instance, want, star, group));
            if (r is Dictionary<string, object> d) d["group"] = group;
            return r;
        }

        /// <summary>The slot a flight test targets: body <c>slot</c> (number), default 1 (the first solid planet).</summary>
        private static PoolSlot TargetSlot(IDictionary<string, object> body) =>
            PoolRegistry.Get(Num(body, "slot", 1, out double n) ? (int)n : 1);

        private static object OrbitPlanetSlot(IDictionary<string, object> body)
        {
            if (!HighLogic.LoadedSceneIsFlight) return Refuse("Only in flight.");
            PoolSlot planet = TargetSlot(body);
            if (planet?.Body == null || planet.IsParked) return Refuse("The planet slot is parked (materialize a system first).");
            if (FlightGlobals.ActiveVessel == null) return Refuse("No active vessel.");
            double altitude = Num(body, "altitude", -1, out double a) ? a : -1;
            double inc = Num(body, "inclinationDeg", 0, out double i) ? i : 0;
            double mna = Num(body, "meanAnomalyDeg", 0, out double m) ? m : 0;
            return Run(() => SwapDebugWindow.PutInSlotOrbit(planet, altitude, inc, mna));
        }

        private static object LandOnPlanetSlot(IDictionary<string, object> body)
        {
            if (!HighLogic.LoadedSceneIsFlight) return Refuse("Only in flight.");
            PoolSlot planet = TargetSlot(body);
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
