# Creating CelestialBodies standalone

*Research topic 01 for KSP-ProceduralGalaxies: KSP 1.12.5, Unity 2019.4.18f1, no Kopernicus dependency. This edition merges the original report with a fact-check pass. Refuted or overstated claims are corrected inline, and anything no source could confirm is marked **UNVERIFIED**.*

## TL;DR

- **Hook point.** Use `[KSPAddon(KSPAddon.Startup.PSystemSpawn, ...)]`. Its `Awake()` runs just before stock turns `PSystemManager.Instance.systemPrefab` into live bodies. Append the pool of slots to the prefab tree there, then do the fix-ups in `PSystemManager.Instance.OnPSystemReady`. This is how Kopernicus does it.
- **Pool at load, never create at runtime.** KittopiaTech can create bodies at runtime, but it says those bodies "only last until the game closes" and break saves. A fixed pool appended to the stock tree gives stable, dense `flightGlobalsIndex` values. Kopernicus's comment says KSP sorts spawned bodies by that index.
- **Don't pool the home world, KSC or the stock Sun.** `SpaceCenter.Instance`, `LaunchSites`, `Planetarium.fetch.Home`, `pqsToActivate`, Sentinel asteroid spawning and the KSC waypoint all assume them.
- **Re-skin only at quiet points.** That means no vessel has the slot, or any of its moons, as `mainBody`, ideally at a scene transition. The order: radius → gravity → derived thresholds → orbit (`orbit.Init()`, `CBUpdate()`) → `pqs.RebuildSphere()` → scaled mesh. `CelestialBody.Start` runs only once, so anything it derives has to be recomputed by hand.
- **Physics quirks, the biggest risks.**
  - PhysX raycasts fail on colliders more than 1e7 m from the floating origin. Disable far colliders.
  - Stock floating-origin resets use float positions.
  - Only the dominant body may keep `inverseRotation`.
  - Tidal-lock and solar-day handling are wrong for retrograde bodies.
  - Stock and Kopernicus use different period conventions (M vs M+m).
  - Changing μ or SOI under vessels leaves their orbits stale.
  - Galactic distances are far beyond float precision in scaled space and map view.
- **Topology (proposed).** One pooled star orbits the stock Sun on a very wide orbit, and the hand-off happens in deep space while no vessel is inside the star's SOI. This is plausible but has untested precision and time-warp risks. Save → re-skin → reload is the safer fallback.
- **Saves.** A pool slot means a different body in each system. Vessels outside the current system must be moved out of `flightState.protoVessels` into your own `ScenarioModule`. Stamp a stable body ID on `ORBIT` via `GameEvents.onProtoVesselSave/onProtoVesselLoad`, as Kopernicus does.
- **Name keys.** Contracts, ROCs, Scatterer, EVE, Parallax and (very likely) science are keyed by `bodyName`. Keep `bodyName` fixed per slot, put the per-system and user names in `bodyDisplayName`, and expect science and records to be shared per slot unless patched.
- **Licences.** Kopernicus is LGPL-3. KSPCommunityFixes, KittopiaTech and Principia are MIT or MIT-style. Prefer depending on KSPCF and HarmonyKSP, and port from MIT sources where you can.

---

## 0. Scope, method and source key

Primary mod source was read from clones under `/tmp/claude-0/research-clones/`. Every API name below appears in one of these sources unless it is marked **UNVERIFIED**.

| Key | Repo | Commit read |
|---|---|---|
| **[KOP]** | https://github.com/Kopernicus/Kopernicus | `99c7af2` (2026-11-28), `src/Kopernicus/` |
| **[KIT]** | https://github.com/Kopernicus/KittopiaTech | `5469ea2` (2026-11-04), `src/`, `docs/` |
| **[SD]** | https://github.com/Sigma88/Sigma-Dimensions | `2ff65ad` (2021-02-08) |
| **[KSPCF]** | https://github.com/KSPModdingLibs/KSPCommunityFixes | `011ed5d` (2026-11-14) |
| **[PRIN]** | https://github.com/mockingbirdnest/Principia | `7dc23b4` (2026-11-29), `ksp_plugin_adapter/ksp_plugin_adapter.cs` |
| **[CNC]** | CommNetConstellation (local clone) | `src/CommNetConstellation/CommNetLayer/CNCCommNetBody.cs` |
| **[KSS2]** | https://github.com/StarCrusher96/Kerbal-Star-Systems-2 | README |

**Access limits.**
- The official API docs (`kerbalspaceprogram.com/ksp/api/...`) return HTTP 404.
- The local clones `research-clones/kspapi` and `kspapi2` were checked during editing. Every page in both, including `class_celestial_body.html`, is a saved nginx "404 Not Found" stub, so they hold no API reference.
- forum.kerbalspaceprogram.com returned 403.
- Assembly-CSharp was **not** decompiled. Stock-class facts here come from how mods use those classes or from what mod comments say about decompiled behaviour.

---

## 1. How the stock planetary system comes into existence, and where to hook in

### 1.1 The hook point
- **`[KSPAddon(KSPAddon.Startup.PSystemSpawn, false)]`** is the supported "before bodies exist" hook. The comment in Kopernicus's `Injector` says `Awake()` "happens to be called right before the game's PSystem is instantiated from `PSystemManager.Instance.systemPrefab`" [KOP `Injector.cs` l.52-53].
- KSPCF uses the same startup type for `KSPCFFastLoaderPSystemSetup`, declared with `once = true` [KSPCF `Performance/FastLoader.cs` l.110-130]. Either value of `once` works for the hook.
- **What Kopernicus does there** [KOP `Injector.cs`]:
  1. Backs up the stock prefab: `StockSystemPrefab = PSystemManager.Instance.systemPrefab`. Templates can then still be cloned from it.
  2. Builds a new prefab: a `new GameObject` with `AddComponent<PSystem>()`, setting `systemName`, `systemTimeScale = 1.0`, `systemScale = 1.0` and `mainToolbarSelected = 2`. That last value is commented "initial value in stock systemPrefab. Unknown significance." [KOP `Configuration/Loader.cs` l.206].
  3. Replaces the prefab: `PSystemManager.Instance.systemPrefab = ...SystemPrefab;`
  4. Sets `SpaceCenter.Instance = null` "so it will accept nouveau Kerbin" [l.72].
  5. Calls `PSystemManager.Instance.OnPSystemReady.Add(PostSpawnFixups)` [l.182-186].
- **Measuring load time.** KSPCF times "Planetary system loaded in X s". The timer starts in a Harmony prefix on `PSystemManager.Awake` (`PSystemManager_Awake_Prefix`) and stops in the addon's `OnDestroy` [KSPCF `FastLoader.cs` l.211-213]. Use this to measure what a pool costs (§6).

### 1.2 Prefab data model
- **Structure.** `PSystem.rootBody` is a `PSystemBody`. A `PSystemBody` has:
  - `children` (`List<PSystemBody>`)
  - `celestialBody`
  - `scaledVersion` (`GameObject`)
  - `pqsVersion` (`PQS`)
  - `orbitDriver`, `orbitRenderer`
  - `flightGlobalsIndex`

  Source: [KOP `Configuration/Body.cs`, `TemplateLoader.cs`, `OrbitLoader.cs`, `Loader.cs`].
- **How the tree is built.**
  - A child is added with `parent.GeneratedBody.children.Add(child)`.
  - Its orbit is pointed at the parent with `orbitDriver.referenceBody = orbitDriver.orbit.referenceBody = parent.celestialBody`.
  - Children are sorted by apoapsis, `semiMajorAxis * (1 + eccentricity)`.
  - The root is the one body without an `Orbit` [KOP `Loader.cs` `PostApply`].
- **Hide templates under an inactive parent.** Kopernicus keeps all prefab objects under `Utility.Deactivator`, a `GameObject("__deactivator")` set inactive and `DontDestroyOnLoad`. This stops `Awake`/`Start` running on templates [KOP `Utility.cs` l.98].
- **Prefab versus live hierarchy.** In the **prefab**, `scaledVersion` and `pqsVersion` are separate root objects. On **live** CelestialBodies, Kittopia finds the PQS with `go.GetComponentInChildren<PQS>()`, so after the spawn the PQS sits under the CelestialBody GameObject [KIT `src/Model/Bodies.cs`]. The scaled body stays a separate object (`body.scaledBody`). Re-skin code must target the live hierarchy.

### 1.3 After the stock spawn (`OnPSystemReady`)
These are Kopernicus's fix-ups [KOP `Injector.PostSpawnFixups`]:
- **Home world and KSC.**
  - `SpaceCenter.Instance = <homeBody>.GetComponentsInChildren<SpaceCenter>(true)...`, then `SpaceCenter.Instance.Start()`
  - `PSystemSetup.Instance.pqsToActivate = home`
  - `Planetarium.fetch.Home = hb`
  - every `PSystemSetup.Instance.SpaceCenterFacilities[i].pqsName/hostBody`
  - every `PSystemSetup.Instance.LaunchSites[i].pqsName`
- **Indices.** Renumbers `body.flightGlobalsIndex = counter++` in `FlightGlobals.Bodies` order.
- **Gravity.** Recomputes `gravParameter`. This block mixes `9.81` (l.493) and `9.80665` (l.477-478).
- **Orbits, SOI and Hill sphere.** Applies forced `sphereOfInfluence`/`hillSphere` values, then `OrbitLoader.FinalizeOrbit(body)` and `OrbitLoader.OrbitalPeriod(body)`.
- **Barycentres and invisible bodies.** Disables the scaled `Collider`/`Renderer`/`ScaledSpaceFader`. For barycentres it also calls `scaledBody.SetActive(false)`.
- **Map zoom.** `PlanetariumCamera.fetch.maxDistance = maxApoapsis * 3 / ScaledSpace.Instance.scaleFactor` [l.558-569]. `Templates.MaxViewDistance` can override this. The value is **cast to `float`**, which loses precision at galactic scale.
- **Physics material.** `StandardizePhysicsMaterial` [l.285-320] (see §7.6).

At MainMenu, `RuntimeUtility` [KOP `RuntimeUtility/RuntimeUtility.cs`] does more:
- Prunes unselectable `PlanetariumCamera.fetch.targets`.
- `ApplyOrbitPatches`.
- Replaces `Sun.Instance` with `KopernicusStar : Sun` and clones one per extra star; fixes `SunFlare.Instance`.
- Re-points `afg.sunLight` and `MaterialSetDirection.target`.
- Patches `ContractSystem.ContractWeights` [l.969-985].
- Re-orders tracking-station targets.
- Remaps save body references (§5.4).

**Takeaway:** a standalone mod must re-implement the subset it needs.

---

## 2. Creating bodies at load time (the Kopernicus way)

### 2.1 Cloning a stock template
Source: [KOP `Configuration/TemplateLoader.cs` `Apply`, l.120-145].
```csharp
GameObject go = Object.Instantiate(OriginalBody.gameObject, Utility.Deactivator, true);   // PSystemBody GO
Body = go.GetComponent<PSystemBody>();
Body.children = new List<PSystemBody>();                                                 // drop template's moons
Body.scaledVersion = Object.Instantiate(OriginalBody.scaledVersion, Deactivator, true);  // separate root in prefab
Body.pqsVersion    = Object.Instantiate(OriginalBody.pqsVersion,  Deactivator, true);    // separate root in prefab
// strip "(Clone)" from every name
```
Then [KOP `Body.cs` `Apply`]:
- Set the new name on `GeneratedBody.name`, `celestialBody.bodyName`, `celestialBody.transform.name`, `scaledVersion.name` and the PQS objects.
- Replace the template name inside child `PQS.name`. The ocean is a child PQS.
- Set `celestialBody.pqsController = pqsVersion` and `bodyDisplayName = bodyAdjectiveDisplayName = bodyName`.
- On non-home clones, destroy `SpaceCenter` and the `PQSCity` named "KSC" [KOP `Loader.cs`].

Template options [KOP `TemplateLoader.cs` `PostApply`]:
- **`removeAtmosphere`**: destroys the scaled `AtmosphereFromGround` child and `MaterialSetDirection`, then sets `atmosphere = false`.
- **`removeOcean`**: removes the ocean `PQS` (the first child PQS that isn't the root) and clears `PQSMod_CelestialBodyTransform.planetFade.secondaryRenderers` and `secondaryFades`. Then sets `ocean = false` and `pqsVersion.mapOcean = false`.
- **`removePQSMods`**: `DestroyImmediate` of the mods. `PQSCity`/`PQSCity2` LOD objects are destroyed explicitly.
- **`removeProgressTree`**: `progressTree = null`. `PropertiesLoader` later recreates it with `new CelestialBodySubtree(body)`.
- **Terrain materials**: the five slots (`ultra/high/medium/low/surfaceMaterial`) collapse to the one matching `GameSettings.TERRAIN_SHADER_QUALITY`.
- **Star detection**: `scaledVersion.GetComponentsInChildren<SunShaderController>(true).Length > 0`.
- **Jool clones**: two gas-giant scaled `MonoBehaviour`s are removed by hard-coded index, `components[3]` and `components[2]`, with the comment "strict index, likely to break" [KOP `Body.cs` l.397, l.410].

### 2.2 A body from scratch (no template)
Source: [KOP `Body.cs`, `OrbitLoader()`, `PQSLoader()`, `ScaledVersionLoader.Apply`].
1. `new GameObject(name)` + `PSystemBody`.
2. A child GameObject + `CelestialBody`; set `progressTree = null`, `atmosphere = false`, `ocean = false`.
3. `scaledVersion = new GameObject(name){ layer = GameLayers.SCALED_SPACE }`.
4. Orbit: `AddComponent<OrbitDriver>()` and `AddComponent<OrbitRenderer>()`, `updateMode = OrbitDriver.UpdateMode.UPDATE`, `orbit = new Orbit()`.
5. Scaled planet:
   - A planet needs a `ScaledSpaceFader` (`floatName = "_Opacity"`, `celestialBody`) and a `SphereCollider` (`radius = 1000`).
   - A star needs `SunShaderController` and `ScaledSun` ("apparently there can only be one of these (or it destroys itself)"), plus Kopernicus's own star component.
6. Scaled mesh: a copy of Jool's scaled mesh (`Templates.ReferenceGeosphere`, sea level = 1000 units).
7. PQS from scratch [KOP `PQSLoader.cs` l.235-320, l.387-401]. The source comment calls the needed values "magic parameters". It runs `Utility.CopyObjectFields(laythe.pqsVersion, newPQS)`, then adds:
   - `fallbackMaterial = new PQSProjectionFallback()`
   - `PQSMod_CelestialBodyTransform` (order 10). `deactivateAltitude` and `highQualityShaderDeactivateAltitude` are 115000. `planetFade` uses `_PlanetOpacity` and fades from 100 000 to 110 000 m.
   - `PQSMod_QuadMeshColliders` (order 100) with `physicsMaterial`
   - `PQSMod_MaterialSetDirection` (`valueName = "_sunLightDirection"`)
   - `PQSMod_UVPlanetRelativePosition` (order 999999)
   - `PQSROCControl` (`rocs`, `currentCBName`), also at order 999999; needed for Breaking Ground surface features
   - Finally `pqs.radius = body.Radius` and `celestialBody.pqsController = pqs`.

### 2.3 Physical constants
Source: [KOP `Configuration/PropertiesLoader.cs` l.603-626].
- **From mass:** `GeeASL = Mass * (6.67408E-11 / 9.80665) / R²`, `gMagnitudeAtCenter = GeeASL * 9.80665 * R²`, `gravParameter = gMagnitudeAtCenter`.
- **From μ:** `Mass = μ / 6.67408E-11`, `GeeASL = μ / 9.80665 / R²`.
- **Order matters.** Set `Radius` first, because every conversion uses the current radius.
- **Other properties:** `rotates`, `rotationPeriod`, `tidallyLocked`, `initialRotation`, `inverseRotThresholdAltitude`, `albedo`, `isStar`, `emissivity`, `coreTemperatureOffset`, `timewarpAltitudeLimits`, `sphereOfInfluence`, `solarRotationPeriod`, `navballSwitchRadiusMult(Low)`, `scienceValues`, `BiomeMap`, `progressTree`.
- **Science values** (`CelestialBodyScienceParams`): `LandedDataValue`, `SplashedDataValue`, `FlyingLowDataValue`, `FlyingHighDataValue`, `InSpaceLowDataValue`, `InSpaceHighDataValue`, `RecoveryValue`, `flyingAltitudeThreshold`, `spaceAltitudeThreshold` [KOP `ScienceValuesLoader.cs`].
- **Atmosphere fields** [KOP `AtmosphereLoader.cs`]. All curves are `FloatCurve`.
  - Basics: `atmosphere`, `atmosphereDepth`, `atmosphereContainsOxygen`, `atmDensityASL`, `atmosphereAdiabaticIndex`, `atmosphereGasMassLapseRate`, `atmosphereMolarMass`.
  - Pressure: `atmospherePressureCurve` (+ `atmosphereUsePressureCurve`, `atmospherePressureCurveIsNormalized`), `atmospherePressureSeaLevel`.
  - Temperature: `atmosphereTemperatureCurve` (+ `atmosphereUseTemperatureCurve`, `atmosphereTemperatureCurveIsNormalized`), `atmosphereTemperatureLapseRate`, `atmosphereTemperatureSeaLevel`, `atmosphereTemperatureSunMultCurve`.
  - Temperature bias: `latitudeTemperatureBiasCurve`, `latitudeTemperatureSunMultCurve`, `axialTemperatureSunBiasCurve`, `axialTemperatureSunMultCurve`, `eccentricityTemperatureBiasCurve`.
  - Other: `atmosphericAmbientColor`, `shockTemperatureMultiplier`, and the visual `afg` (`AtmosphereFromGround`).
- **SOI and Hill sphere** [KOP `OrbitLoader.FinalizeOrbit` l.380-431, `Templates.cs` l.59-60]:
  - `hillSphere = a(1−e)·(m/(3(M+m)))^(1/3)`
  - `sphereOfInfluence = a·(m/M)^0.4`
  - Default minimum of `max(2R, R + 40 km)` (`SOI_MIN_RADIUS_MULTIPLIER = 2`, `SOI_MIN_ALTITUDE = 40000`). **This minimum is skipped** when the config flags `PrincipiaFriendlySOIComputation` or `RecomputeSOIAndHillSpheres` are set, and when the body has a forced `sphereOfInfluence`/`hillSphere`.
  - Root: `+∞` for both.
  - `FinalizeOrbit` also **writes `orbit.period`, `meanMotion`, `meanAnomaly`, `orbitPercent` and `ObTAtEpoch` directly**, with the author comment "in theory this should work but I haven't tested it".

### 2.4 Biomes
- `CelestialBody.BiomeMap` is a `CBAttributeMapSO`. Its `MapAttribute[] Attributes` entries have `name`, `mapColor`, `value` and `localizationTag`.
- `KopernicusCBAttributeMapSO : CBAttributeMapSO` overrides `GetAtt(double lat, double lon)`, `GetPixelColor(...)`/`GetPixelColor32(...)`, `CreateMap(...)`, `ConstructBilinearCoords(double,double)` and `CompileToTexture`/`CompileRGB(A)` [KOP `Components/KopernicusCBAttributeMapSO.cs`]. Stock calls these through virtuals, so a seed-driven `GetAtt` subclass with no texture is viable.
- Stock ROC validation throws on bad body/biome combinations. Kopernicus replaces `ROCManager.ValidateCBBiomeCombos` [KOP `Patches/ROCManager_ValidateCBBiomeCombos.cs`].
- **KSPCF `MapSOCorrectWrapping`** patches `MapSO.ConstructBilinearCoords` (pole wrapping) [KSPCF `BugFixes/MapSOCorrectWrapping.cs` l.14-30].
  - It changes stock pole sampling, which would remove the Mohole. KSPCF therefore special-cases Moho's MapSOs, which it captures in a `PSystemSetup.Awake` patch so this runs before Kopernicus.
  - A mod that depends on KSPCF and ships its own `MapSO`/`CBAttributeMapSO` subclasses inherits this patched sampling. Overriding `ConstructBilinearCoords` yourself sidesteps it.

### 2.5 flightGlobalsIndex and ordering
Source: [KOP `Loader.AssignFlightGlobalsIndices` l.261-301].
- **Assignment rules.** The root is 0 and home is 1. A body can ask for a `requestedFlightGlobalsIndex`. Gaps are filled with the next free index, then everything is compacted to 0..N-1.
- **Sort order.** The comment there says this happens "before KSP sorts the spawned bodies by it". So, per Kopernicus, stock sorts `FlightGlobals.Bodies` **by `flightGlobalsIndex`**, which means a pool with explicit indices stays stable. The stock code itself is still UNVERIFIED.
- **Keeping deleted bodies.** Kittopia keeps deleted bodies "in FlightGlobals.Bodies, hidden, since saves refer to bodies by their place in that list" [KIT `Model/Bodies.cs` `Delete`].
- **Saves.** Save files store `ORBIT { REF = <flightGlobalsIndex> }`. Kopernicus adds `IDENT` (UBI) and rewrites `REF` from it in `GameEvents.onProtoVesselLoad`/`onProtoVesselSave` [KOP `RuntimeUtility.cs` l.143-144, l.304-335].

---

## 3. Creating, hiding and editing bodies after loading

### 3.1 KittopiaTech's runtime creation (Kopernicus-dependent)
Kittopia can "Create 17 different copies of Dres" [KIT README l.14]. `Bodies.Create(source, name, parent)` [KIT `src/Model/Bodies.cs` l.80-170] works like this:
1. **Clone into an inactive holder**, "so nothing runs Awake until it's wired up". `Instantiate(source.gameObject, holder)` and, separately, `Instantiate(source.scaledBody, holder)`. The live PQS is then found with `go.GetComponentInChildren<PQS>()`.
2. **Fix up the clone:**
   - `bodyName`, `bodyDisplayName`, `bodyAdjectiveDisplayName`
   - `isHomeWorld = false`, `orbitingBodies = []`
   - `flightGlobalsIndex = FlightGlobals.Bodies.Count`
   - `scaledBody = scaled`, `pqsController = pqs`
   - on every child PQS: rename and set `isStarted = false`; then `pqs.isAlive = false`
3. **Remove strays:**
   - the UBI child and the `cacheFile` key
   - `SpaceCenter`/`UpgradeableObject` facilities
   - cameras
   - every `MonoBehaviour` not from Assembly-CSharp, Kopernicus or UnityEngine. Other mods attach components by body name, and Parallax's "throw every frame".
4. **Scatter.** Re-parent `ModularScatter` (Kopernicus-specific).
5. **Wire the orbit:** `driver.orbit = new Orbit(inc, e, sma, LAN, argPe, meanAnomalyAtEpoch, epoch, parent)`, plus `driver.celestialBody` and `driver.referenceBody`.
6. **Remap references.** Reflect over every `MonoBehaviour` field of type `UnityEngine.Object` and remap source → copy for: body, GameObject, transform, scaledBody, scaled transform, orbitDriver, pqsController.
7. **Map object:** set `ScaledMovement.tgtRef`, `.celestialBody` and `.orbit`, then `body.MapObject = scaledMovement`.
8. **Orbit renderer data:** a `PSystemManager.OrbitRendererDataCache` entry for the new body.
9. **Activate** by re-parenting ("CelestialBody.Awake adds the body to its parent's orbitingBodies"). **Save and restore `SpaceCenter.Instance` around this step.**
10. **Register** in `PSystemManager.Instance.localBodies`, `PSystemManager.Instance.scaledBodies`, `FlightGlobals.Bodies`, `PlanetariumCamera.fetch.targets` and `parent.orbitingBodies`.

**Correction: this recipe is not Kopernicus-free.** It uses `new KopernicusOrbitRendererData(...)`, strips Kopernicus UBI children, writes Kopernicus `identifier`/`implements`/`cacheFile` storage, and relies on `ModularScatter` and `Injector.StockSystemPrefab`. A stock-only translation needs these changes:
- **Orbit renderer data.** Use the stock `OrbitRendererData`.
  - From `KopernicusOrbitRendererData : OrbitRendererData` [KOP `Components/KopernicusOrbitRendererData.cs`], the stock class has a constructor taking `CelestialBody` (`: base(body)`). It also has the fields `orbitColor`, `nodeColor`, `lowerCamVsSmaRatio` and `upperCamVsSmaRatio`.
  - `OrbitRendererBase` exposes the same four fields.
  - `new OrbitRendererData(body)` then copying those four fields should work. This is inferred from a subclass that compiles, not tested.
- **The other Kopernicus steps** (UBI, cache, ModularScatter): skip them.
- **Templates.** Keep your own reference to the stock prefab instead of `Injector.StockSystemPrefab`.

**Parking (`Bodies.Delete`)** [KIT l.260-310]:
- Remove the body from every `orbitingBodies`, `localBodies`, `scaledBodies` and `PlanetariumCamera.fetch.targets`.
- Retarget the camera if it was focused on the body.
- `Planetarium.Orbits.Remove(body.orbitDriver)`.
- `sphereOfInfluence = hillSphere = 0` ("Nothing finds it as a main body any more").
- `scaledBody.SetActive(false)` and `gameObject.SetActive(false)`.
- **Keep it in `FlightGlobals.Bodies`.**
- It refuses the root ("orbits nothing"), stars (detected via `KopernicusStar`, which is Kopernicus-specific), the home world, bodies with moons, and bodies with vessels (`FlightGlobals.Vessels[*].mainBody`, `protoVessels[*].orbitSnapShot.ReferenceBodyIndex`).
- It does **not** explicitly disable colliders.

**Stated limit:** "new and deleted bodies only last until the game closes. Don't save the game with vessels around a new body: it won't be there when the save loads" [KIT `docs/user-guide.md` l.62-63]. A pool created at load time avoids this.

### 3.2 Editing a live body (Kittopia apply hooks, [KIT `src/Model/ApplyHooks.cs`])
1. **Orbit:** `SyncParent` fixes `orbitingBodies` ("The tree, SOI checks and map view walk that list"). Then `orbit.Init()` "rebuilds the orbit's frame". Then `OrbitLoader.FinalizeOrbit()` recomputes SOI, Hill sphere and period and calls `body.CBUpdate()`.
2. **PQS material:** `pqs.ApplyTerrainShaderSettings()`, then destroy the old copy.
3. **PQS:** `PQSLoader.Rebuild()` = `pqs.RebuildSphere()` [KOP `PQSLoader.cs`].
4. **Scaled:** `ScaledVersionLoader.RebuildScaledSpace()` → `Utility.UpdateScaledMesh(...)` [KOP `ScaledVersionLoader.cs`, `Utility.cs` l.371-515].
   - **Scale.** `scale = Radius / 6 000 000` (`R_JOOL`), and the mesh radius is 1000 (`STOCK_SCALED_MESH_RADIUS`). Below 600 m (`SCALED_MESH_RESCALE_RADIUS`) a unit-radius mesh is used "so their transform scale stays invertible".
   - **Mesh generation (`ComputeScaledSpaceMesh`).**
     - Duplicate Jool's mesh.
     - For each vertex, build `PQS.VertexBuildData { directionFromCenter, vertHeight = Radius, u, v }`.
     - Call `OnVertexBuildHeight` on each enabled PQSMod in order, clamped to sea level when `pqs.mapOcean` is set.
     - Recompute normals, bounds and tangents.
   - **PQS state.** It brackets the work with `pqs.StartUpSphere()` / `isBuildingMaps = true` … `isBuildingMaps = false` / `DeactivateSphere()`, and disables `PQSMod_OnDemandHandler` and mods that aren't direct children.
   - **Live versus prefab.** It uses the live PQS at runtime and clones the PQS first in the prefab.
   - **Caching.** Kopernicus caches results as `GameData/Kopernicus/Cache/<body>.bin`, invalidated by a `MeshHashManager` hash, so this is expensive.

**Principia's runtime pattern** [PRIN l.475-537]:
- For each body it writes `orbit.inclination/eccentricity/semiMajorAxis/LAN/argumentOfPeriapsis/meanAnomalyAtEpoch/epoch/referenceBody`.
- Then it calls `orbit.Init()`, `orbit.UpdateFromUT(ut)`, `body.CBUpdate()`, `orbit.UpdateFromStateVectors(pos, vel, ref, ut)` and `CBUpdate()` again.
- It walks the tree from `Planetarium.fetch.Sun.orbitingBodies` (`ApplyToBodyTree`).
- Elements are computed through a temporary `new Orbit(...)` + `UpdateFromStateVectors`, under a "TODO(egg): Some of this might be superfluous".
- Principia also sets `tidallyLocked = false` on all bodies (l.3041).

### 3.3 What breaks or goes stale after loading
- **Once-only setup.**
  - `CelestialBody.Start` converts `solarRotationPeriod` to a sidereal `rotationPeriod` once, and assumes a prograde orbit [KOP `Patches/CelestialBody_Start.cs`]. After a re-skin, convert it yourself; Kopernicus has `Utility.SolarToSiderealRotationPeriod`.
  - Whatever else Start/Awake set up is **UNVERIFIED**.
  - The `Awake` → `parent.orbitingBodies` registration also runs only once [KIT].
- **Per-scene caches sized by body count.** Kopernicus `SinkingBugFix` allocates `new BodyColliderTracker[FlightGlobals.Bodies.Count]` in `Start` in each of MAINMENU, SPACECENTER, EDITOR, TRACKSTATION and FLIGHT [KOP `RuntimeUtility/SinkingBugFix.cs`]. This is another reason to keep the body count constant.
- **Re-applied after scene load.**
  - `AtmosphereFixer` stores AFG values (`outerRadius`, `innerRadius`, `ESun`, `Kr`, `Km`, `waveLength`, `scaleDepth`, `samples`, `g`, `doScale`, `transform.localScale`) in `AtmosphereInfo`. It re-applies them for 0.5 s after scene load (`_timeCounter < 0.5d`) in Flight and Space Center [KOP `RuntimeUtility/AtmosphereFixer.cs` l.148-157]. The stock code that overwrites them is **UNVERIFIED**.
  - Star references (`afg.sunLight`, `MaterialSetDirection.target`, `PQSMod_MaterialSetDirection.target`, `TimeOfDayAnimation.target`) are re-pointed on `onLevelWasLoaded` [KOP `RuntimeUtility.PatchStarReferences`].
- **PQS start/stop.**
  - **`PQS.ResetAndWait` race (corrected).** Kopernicus's comment says "In stock this is only a performance issue". The race ("old … instance sticks around and runs StartSphere before … isAlive", leaving the planet low-res with no collisions) only appears because Kopernicus's own `PQS_ResetAndWait_MoveNext` patch delays the old coroutine. Without that patch it is a performance or leak issue. Kopernicus's patch steps aside for KSPCF via `Prepare() => !AssemblyLoader.loadedAssemblies.Contains("KSPCommunityFixes")` [KOP `Patches/PQS_ResetAndWait.cs` l.34-55]. KSPCF's `PQSCoroutineLeak` fixes the leak [KSPCF `Performance/PQSCoroutineLeak.cs`].
  - **Scene starting above `deactivateAltitude`.** `StartSphere` leaves the quads visible and frozen [KOP `Patches/PQS_StartSphere.cs`].
  - **Material clones.** With `PQS.useSharedMaterial == false`, quads clone the material in `UpdateQuadsInit`, so later texture writes only reach new quads. The `ActivateSphere` path skips `OnSphereStart` [KOP `Patches/PQS_UpdateQuadsInit.cs`].
  - **Double start.** KSPCF `PQSOnlyStartOnce` stops `FlightDriver.setStartupNewVessel` calling `PSystemSetup.SetPQSActive` twice.
- **Map view and tracking station.** Keep `PlanetariumCamera.fetch.targets` (membership and order), `PSystemManager.OrbitRendererDataCache` and `PlanetariumCamera.fetch.maxDistance` in sync.
- **Mods keyed on body name.** Scatterer, EVE and Parallax configure per body name, and Kittopia strips their components from clones for that reason. A slot named `PG_Slot07` gets no third-party visuals unless those mods are told about it.
- **Kopernicus present at the same time.** Both mods would replace `systemPrefab`. Detect it with `AssemblyLoader.loadedAssemblies.Contains("Kopernicus")`, the same pattern Kopernicus uses for KSPCF, then refuse to run or integrate.

---

## 4. The minimal functional body

**Required:**
- `PSystemBody` (prefab) and `CelestialBody`.
- For non-root bodies: `OrbitDriver` with an `Orbit` and an `OrbitRenderer`, plus an `OrbitRendererDataCache` entry (stock `OrbitRendererData(body)`, see §3.1).
- A scaled-space GameObject on layer `GameLayers.SCALED_SPACE` with:
  - `MeshFilter` and `MeshRenderer`, with a material
  - `SphereCollider` (radius 1000 × scale)
  - `ScaledSpaceFader`
  - `ScaledMovement` (the `MapObject`)
- `scienceValues` (Kopernicus creates one if it's null).
- `progressTree = new CelestialBodySubtree(body)`.
- SOI and Hill sphere set, and `orbitingBodies` correct.
- A unique, dense `flightGlobalsIndex`.

**Optional:**
- **PQS:** the component plus the mods from §2.2, so you can land.
- **Atmosphere:** `atmosphere = true` plus the curves. For visuals, an AFG child with `MaterialSetDirection`.
- **Ocean:** a child PQS, `ocean = true` and `mapOcean`.
- **Biomes:** `BiomeMap`.

**Stars:**
- **Components.** A star needs `SunShaderController`, `ScaledSun`, a `Sun`-derived light controller and a `SunFlare`. Stock has one `Sun.Instance` and one `SunFlare.Instance`.
- **Kopernicus multi-star.**
  - `KopernicusStar : Sun` with per-star clones.
  - `FlightIntegrator.sunBody`.
  - `PhysicsGlobals.SolarLuminosityAtHome/SolarInsolationAtHome` swapped per star.
  - `lensFlare` is a `KopernicusSunFlare` with fields `sun`, `target`, `AU` and `brightnessCurve`, and `SunFlare.Instance` is set to `Current.lensFlare` [KOP `Components/KopernicusStar.cs` l.39, 101, 405-423, 514-561].
  - **Correction:** the replacement solar panel PartModule is **`KopernicusSolarPanel`** (singular) [KOP `Components/KopernicusSolarPanel.cs` l.36]. It is enabled by the cfg flag `useKopernicusSolarPanels` in `build/KSP19PLUS/GameData/Kopernicus/Config/SolarPanels.cfg`.
- **Standalone approach.** With one materialised foreign star at a time, re-point the single stock `Sun.Instance`. The stock fields involved are **UNVERIFIED**. Kopernicus's own star class uses `star.sun`, `lensFlare.sun` and `lensFlare.target`.

---

## 5. Re-skinning a pooled body at runtime

### 5.1 Per-property changes
| Property | Write | Then |
|---|---|---|
| Radius | `Radius`, `pqsController.radius`. Also scale `inverseRotThresholdAltitude`, `timeWarpAltitudeLimits`, `scienceValues.flyingAltitudeThreshold/spaceAltitudeThreshold`, `PQSMod_CelestialBodyTransform.deactivateAltitude` + `planetFade.fadeStart/fadeEnd`, `navballSwitchRadiusMult`, and the AFG `innerRadius/outerRadius`. Sigma Dimensions also scales `atmosphereDepth`, PQSCity `repositionRadiusOffset`, `deactivateDistance` and rings [SD `GameData/SigmaDimensions/Configs/**`]. | Transform scale + `SphereCollider`, `pqs.RebuildSphere()`, scaled mesh rebuild |
| Mass / gravity | `gravParameter = gMagnitudeAtCenter`, `Mass`, `GeeASL`, kept consistent (§2.3) | `orbit.Init()` on every child orbit and vessel orbit around it; recompute SOI/Hill; `CBUpdate()` |
| SOI | `sphereOfInfluence`, `hillSphere` | Only with no vessel near the boundary |
| Orbit | the `orbit.*` elements | `orbit.Init()`, `UpdateFromUT`, `CBUpdate()` [PRIN]; fix `orbitingBodies` [KIT `SyncParent`] |
| Rotation | `rotationPeriod`, `rotates`, `tidallyLocked`, `initialRotation` | Convert the solar day yourself (Start won't run again) |
| Atmosphere | fields and `FloatCurve`s (`curve.Load(node)` as SD does), `atmosphereDepth` | Keep the AFG object on atmosphere-capable slots and toggle it. Removing it is destructive. Re-apply AFG values after each scene load. |
| PQS heightmap | A custom `PQSMod` whose `OnVertexBuildHeight(PQS.VertexBuildData)` reads seed parameters, or swap `PQSMod_VertexHeightMap.heightMap` (`MapSO`) | `pqs.RebuildSphere()` + scaled mesh rebuild |
| Scaled textures | material `_MainTex`/`_BumpMap` (names from KOP `ScaledSpaceOnDemand`) | none |
| Biomes | swap `BiomeMap`, or have a procedural `GetAtt` read new parameters | ROC lists |
| Name | Only `bodyDisplayName`/`bodyAdjectiveDisplayName`; keep `bodyName`/`transform.name` fixed per slot | none |

Note on the `^N` suffix: localised display names can carry suffixes such as `^N`. The only example seen is that Sigma Dimensions strips `^N` in log output (`[Source]/SigmaDimensions/PQSCity/PQSCityGroupsLoader.cs` l.55). It is not a general naming utility. Handle the suffix when showing names in your own UI.

### 5.2 When re-skinning is safe
- **The condition.** No loaded or on-rails vessel has the slot, or any of its moons, as `mainBody`, and the camera isn't on it. Kittopia's delete checks are a template for this test.
- **The cleanest moment** is a scene transition (save → re-skin → load). PQS, AFG, star references and `PSystemSetup` then initialise through paths known to work.

### 5.3 Parking unused slots
- **Park.** Follow Kittopia `Delete` (§3.1).
- **Colliders.** Additionally, disable the slot's scaled and PQS colliders. Kittopia does not do this; it is a recommendation of this report.
- **Unpark.** Reverse each step.
- **Open point.** Whether `Planetarium.Orbits` order matters on re-add is **UNVERIFIED**.

### 5.4 Saves
- **Indices are not enough.** `ORBIT.REF` is the index, and a fixed pool keeps indices stable. But a slot means a *different body in each system*, so every vessel **not** in the current system must leave `flightState.protoVessels`.
- **Storing absent vessels.** Keep them in your own `ScenarioModule`, keyed by (systemId, bodyId), and re-insert them when that system is materialised.
- **Stable body IDs.** Stamp a stable body ID beside `REF` via `onProtoVesselSave`/`onProtoVesselLoad`, as Kopernicus does with `IDENT`.

---

## 6. Cost of a pool of 30–60 bodies at load

No measurements exist yet, so everything in this section is **UNVERIFIED** until measured with KSPCF's "Planetary system loaded in X s".
- **Clones share assets.** `Instantiate` copies GameObjects and components; referenced assets (MapSO, textures, shared meshes) are shared. Kopernicus confirms this by deliberately calling `Object.Instantiate(physicsMaterial)` "since templates share theirs" [KOP `PQSLoader`]. 60 clones should cost little, and inactive PQS spheres have no quad tree.
- **Scaled meshes.** Sharing one reference geosphere is nearly free. A per-body mesh runs every PQSMod per vertex; Kopernicus caches it to disk. Generate only for the materialised system.
- **Textures dominate.**
  - One 2048×1024 RGBA32 map is 8 MiB, or about 10.7 MiB with mips. A colour map plus a normal map for 60 bodies is over 1.2 GiB.
  - For scale, Kerbal Star Systems 2 states "16 GB minimum, 32 GB recommended for multiple systems or full visuals" [KSS2 README l.161]. The original report's "8–32 GB" range is not supported; only the 16/32 GB figures are.
  - Use one small shared placeholder for parked slots, build real textures on materialisation, and `Destroy` the old ones.
- **Per-frame cost.** Deactivating parked bodies avoids their `CBUpdate`, orbit renderer and map-object costs. Kopernicus found that `PQS.UpdateVisual` → `GetSurfaceHeight` loads heightmaps "for every single body" and patched this for far bodies [KOP `Patches/PQS_UpdateVisual.cs`].

---

## 7. Quirks and gotchas (physics first)

**Physics**
1. **Far colliders break raycasts.** Colliders more than 1e7 m from the floating origin make PhysX raycasts fail: wheels and legs fall through, and solar occlusion goes wrong. It is near 100 % at about 1e15 m.
   - **How Kopernicus handles it** [KOP `SinkingBugFix.cs` l.32-50]:
     - Disables colliders at `DISABLE_DIST = 1e7 + 1e6` and re-enables them at 1e7, i.e. with hysteresis.
     - Handles scaled-space colliders too.
     - Measures distance as `body.position.magnitude`, relative to the floating origin.
     - Runs only when `KopernicusConfig.DisableFarAwayColliders` is true; otherwise the addon destroys itself.
   - **Correction:** almost every body is more than 1e7 m away during normal play, so you cannot fix this by placing bodies. You must disable far colliders the way Kopernicus does.
2. **Floating origin precision.** Stock sets the floating origin from *float* positions. This garbles KSC and gives 50–250 km errors (measured from KSC to a vessel in Eeloo orbit).
   - Kopernicus `PreciseFloatingOrigin` transpiles `PSystemSetup.SetMainMenu/SetSpaceCentre/SetTrackingStation/SetEditor` and `FlightDriver.Start` to use doubles via `FloatingOrigin.SetOffset`.
   - The KSC fix looks up the `PQSCity` named "KSC" under the home PQS and otherwise falls back to the imprecise path [KOP `RuntimeUtility/PreciseFloatingOrigin.cs`].
   - The error grows with galactic distances.
3. **Inverse rotation.** Only the dominant body should have `inverseRotation`. Kopernicus patches `OrbitPhysicsManager.setDominantBody` to set `outgoing.inverseRotation = false` [KOP `Patches/OrbitPhysicsManager_setDominantBody.cs`].
4. **Retrograde tidal lock.** `CBUpdate` sets `rotationPeriod = orbit.period` (always positive) for tidally locked bodies, which is wrong above 90° inclination. The `Start` solar-day conversion assumes a prograde orbit [KOP `CelestialBody_CBUpdate.cs`, `CelestialBody_Start.cs`].
5. **Mass and period conventions.** Kopernicus `FinalizeOrbit` uses `2π√(a³/(G(M+m)))`, "unlike stock KSP", and writes derived orbit fields directly (§2.3). `orbit.Init()` uses the stock convention. Pick one. G = 6.67408e-11 and g₀ = 9.80665, but Kopernicus's own `Injector` block mixes in 9.81 (l.493).
6. **Physics material.** Stock gives only ocean bodies a `PQSMod_QuadMeshColliders.physicsMaterial`; the rest get Unity's default ("why squad").
   - Kopernicus copies **Kerbin's actual material** to all bodies [KOP `Injector.cs` l.285-320].
   - **Correction:** the values 0.9/0.9, bounciness 0, Maximum/Minimum combine are only the fallback used when Kerbin's material is null. Kerbin's real values are not in the source.
   - Copy Kerbin's material at load.
7. **Changing μ under vessels.** Orbits keep derived values (`period`, `meanMotion`, `ObTAtEpoch`), so they go stale until `Init`/`UpdateFromStateVectors`. Never re-skin a body that vessels are attached to.
8. **Moon home worlds.** Stock assumes the home world orbits the star. Kopernicus patches `PSystemSetup.SetSpaceCentre` and `Planetarium.FindRootBody`, reverses `OrbitDriver.reverse` up the chain, and fixes comet/Sentinel distance scaling, which uses the home world's SMA [KOP `Patches/BodyHierarchy.cs`, `Patches/MoonHomeWorld.cs` l.26-70]. Keep the home world a direct child of the root.
9. **Map zoom limit.** `PlanetariumCamera.fetch.maxDistance` comes from the maximum apoapsis divided by `ScaledSpace.Instance.scaleFactor`, and is **cast to float**. Recompute it on every swap.
10. **Galactic scale versus float precision (added).**
    - Scaled space uses a scale factor of 6000. A star SOI or orbit of about 1e16 m is about 1.7e12 scaled units, far beyond float's ~7 significant digits, so scaled positions and the map camera would jitter or clip.
    - Local physics is less affected because of the floating origin and Krakensbane. KSPCF's `FloatingOriginPerf` and Principia's adapter both handle `Krakensbane.GetFrameVelocity()` and `FloatingOrigin.offsetNonKrakensbane` [KSPCF `Performance/FloatingOriginPerf.cs`; PRIN l.157-162, 1322].
    - Not verified: how far the "pooled star orbits the stock Sun" layout can stretch before map view, conic patching or time warp fail (**UNVERIFIED**, needs in-game tests). A safer variant is to keep the pooled star's orbit and SOI near the scales stock already handles (Eeloo to about 1e12 m) and treat "interstellar distance" as an abstract value in the galaxy data. The physical geometry would not follow the real light-year distances.
11. **SOI hand-off, on-rails/off-rails and time warp (added, UNVERIFIED).**
    - The original report did not cover how a vessel crosses between the stock Sun's SOI and a huge pooled-star SOI under Krakensbane frame velocity. It also did not cover how `timewarpAltitudeLimits` behave for huge SOIs. No source was found.
    - Test SOI transitions at high warp before committing to this topology.
12. **Sentinel and comet spawning (added).** Kopernicus's replacement `SentinelUtilities.FindInnerAndOuterBodies` lists every body whose `referenceBody == Planetarium.fetch.Sun` and sorts them by SMA [KOP `Patches/SentinelUtilities_FindInnerAndOuterBodies.cs`]. A pooled star orbiting the stock Sun therefore enters stock asteroid/comet placement logic. Exclude it, for example with a Harmony patch, or check that the logic stays sane.

**Engine and lifecycle**
13. **Scaled and PQS roots.** In the **prefab** the scaled version and PQS are separate roots and need manual remapping after `Instantiate` [KIT `Remap`]. On live bodies the PQS is a child of the CelestialBody GameObject and only the scaled body is separate.
14. **Activating clones runs `Awake`.** Save and restore `SpaceCenter.Instance` around it, and strip facilities [KIT].
15. **PQS restarts.** See §3.3. Depend on KSPCF.
16. **Jool clones.** Components are removed by hard-coded index [KOP `Body.cs`].
17. **Mesh index format.** Set `mesh.indexFormat = UInt32` above 65 536 vertices, before assigning triangles [KOP `Utility.cs`].
18. **Ocean removal.** Also clear `planetFade.secondaryRenderers`/`secondaryFades` [KOP `TemplateLoader`].
19. **Material slots.** `pqs.ApplyTerrainShaderSettings()` re-copies the material; destroy the old copy only if it isn't a shared slot material [KIT].
20. **MapSO sampling under KSPCF.** See §2.4.

**Gameplay systems**
21. **Body-name keys.**
    - Confirmed: `ContractSystem.ContractWeights[body.name]` [KOP `RuntimeUtility.cs` l.969-985], `PQSROCControl.currentCBName`, and Kopernicus AFG storage.
    - Very likely, but the exact classes are **UNVERIFIED**: science subject IDs and ProgressTracking.
    - Pool slots reused across systems will share science and records.
22. **The KSC waypoint name is hard-coded.** Stock `SiteNode.SetupWaypoint` looks up a body named `"Kerbin"` [KOP `Patches/SiteNode_SetupWaypoint.cs`]. Another reason to leave the stock home world alone.
23. **CommNet (added, partly UNVERIFIED).** Stock has a `CommNetBody` component per body; CommNetConstellation subclasses it (`CNCCommNetBody : CommNetBody`, with `FindObjectsOfType<CommNetBody>()`) [CNC]. Not checked: whether pooled clones get a `CommNetBody` automatically, and whether occlusion updates after a radius change (**UNVERIFIED**). Ground stations sit on the home world.
24. **Other name-keyed mods.** ResearchBodies- and DistantObject-style mods are keyed by body name, like Scatterer, EVE and Parallax.

---

## 8. Recommendations for KSP-ProceduralGalaxies

1. **Inject at load.**
   - In a `[KSPAddon(KSPAddon.Startup.PSystemSpawn, true)]` `Awake`, keep the stock tree and **append** a fixed pool of `PSystemBody`s with explicit indices after the stock ones: 1 star slot, N planet slots and the moon slots.
   - Keep the clones under an inactive `DontDestroyOnLoad` holder.
   - Do the remaining fix-ups in `OnPSystemReady`.
2. **Never pool the home world, KSC or the stock Sun.**
3. **Topology.**
   - The pooled star is a child of the stock Sun with a finite SOI. The hand-off: the vessel leaves the pooled star's SOI; while no vessel is inside it, move and re-skin the star slot and its planets; the vessel enters the new SOI.
   - Keep the geometry inside float-safe scales (§7.10) and exclude the pooled star from Sentinel logic (§7.12).
   - Fallback: save → re-skin → reload.
4. **Parking.** Use the Kittopia approach (SOI 0, out of `Planetarium.Orbits`, out of `orbitingBodies` and targets, inactive), plus disable colliders explicitly. Separately, port a far-collider disabler (§7.1). Body placement cannot fix that.
5. **Re-skin only at quiet points,** in the §5.1 order. Never re-skin anyone's `mainBody`.
6. **Procedural terrain.**
   - Write one custom pure-math `PQSMod` that reads seed parameters from a struct, and re-skin with `RebuildSphere()`.
   - The same mod drives scaled-mesh generation through `OnVertexBuildHeight`.
   - Running the vertex loop on a background thread is plausible only for pure math; verify it.
7. **Procedural biomes.** Subclass `CBAttributeMapSO` and override `GetAtt`/`GetPixelColor*`/`ConstructBilinearCoords`.
8. **Stable internal names** (e.g. `PGx_S07`) in `bodyName`. Put system names and user renames in `bodyDisplayName`/`bodyAdjectiveDisplayName`.
9. **Vessels outside the current system.** Keep them in a `ScenarioModule`, out of `flightState`, and stamp a stable body ID on `ORBIT`.
10. **Science and progress.** Either Harmony-patch subject-ID and progress creation to add a system ID, or accept shared science per slot. This needs a decompile.
11. **Physics fixes to port.**
    - Far colliders, precise floating origin, `setDominantBody` inverseRotation clearing, CBUpdate/Start retrograde fixes, physics-material standardisation, and PQS StartSphere/UpdateVisual.
    - **Licensing:** Kopernicus is LGPL-3 (`Kopernicus/LICENSE`), so copied code carries LGPL-3 obligations. KSPCF (README "License: MIT"), KittopiaTech (MIT) and Principia (MIT-style) are easier to borrow from.
    - Make **KSPCommunityFixes and HarmonyKSP** hard dependencies. KSPCF already covers the PQS coroutine leak and double start.
12. **Textures.** One shared placeholder for parked slots. Generate textures and AFG settings only for the materialised system, and `Destroy` the old ones.
13. **After every swap,** recompute `PlanetariumCamera.fetch.maxDistance`, the target order and the `OrbitRendererDataCache` entries. Re-point the star references.
14. **Measure** with KSPCF's "Planetary system loaded in" line at pool sizes 0/30/60, plus Unity's memory profiler.
15. **Detect Kopernicus** and refuse to run or integrate (§3.3).

---

## 9. Open questions (need an ILSpy decompile of Assembly-CSharp, or in-game tests)

1. What do `CelestialBody.Awake`/`Start` compute (angular velocity, `gMagnitudeAtCenter`, `rotationAngle`, atmosphere caches)? Is there a safe public re-init method?
2. Does stock sort `FlightGlobals.Bodies` by `flightGlobalsIndex`? *Partly answered:* Kopernicus's comment says it sorts by that index. Confirm in a decompile.
3. How does `Planetarium.Orbits` interact with the `FindRootBody` tree walk? Does a re-added driver need a specific position in the list?
4. Which stock code resets AFG per scene? Can a slot toggle its atmosphere without rebuilding the AFG?
5. What keys `ScienceSubject` IDs, `ProgressTracking` nodes and `CelestialBodySubtree`?
6. Which `Sun`/`SunFlare` fields need re-pointing? How do `PhysicsGlobals.SolarLuminosityAtHome` and `FlightIntegrator` flux scale with distance to the star?
7. Does `ModuleDeployableSolarPanel` track only `Planetarium.fetch.Sun`?
8. What does a template clone, a `RebuildSphere()` and a scaled-mesh generation actually cost per body (ms and MB)?
9. How do time warp, conic patching and the map behave for very wide star orbits? How far can the pooled-star SOI stretch?
10. How do Scatterer, EVE and Parallax behave with a fixed slot name whose look changes?
11. Does a pooled clone get a working `CommNetBody`, and does it update after a re-skin?
12. Is the stock `OrbitRendererData(CelestialBody)` constructor enough for a cache entry, or does stock fill in more?
