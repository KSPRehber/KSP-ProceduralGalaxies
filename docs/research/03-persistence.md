# Save games, persistence and body references

**TL;DR**

- **Vessels point at their body only by integer index.** `VESSEL/ORBIT/REF = <int>` is `CelestialBody.flightGlobalsIndex`, which is also the position in `FlightGlobals.Bodies`. A landed vessel has no separate body field: its `lat/lon/alt` are relative to the `ORBIT.REF` body, and its ORBIT can hold `SMA = NaN`. If you re-skin or reorder a pool slot, every saved vessel in that slot silently moves to the new body.
- **Science subjects, ProgressTracking, crew logs, Contract Configurator and CommNetConstellation use body names.** Stock contracts and ResourceScenario use indices (`targetBody = 2`, `PlanetId = 1`). Some stock contract parameters use names (`body = Kerbin`), so both kinds of keys appear even inside one scenario.
- **Kopernicus already uses the pattern this mod needs.** On `onProtoVesselSave` it adds a stable `IDENT` to the ORBIT node. On `onProtoVesselLoad` it rewrites `REF` from that `IDENT`. Copy this using virtual body IDs (VBIDs). Unlike Kopernicus, fail loudly when an ID cannot be resolved; do not leave `REF` untouched.
- **Give each materialized body a deterministic, unique, ASCII internal `name` derived from its VBID**, set before the save loads. User renames go only into `bodyDisplayName` and the delta layer. This keeps stock science IDs, progress nodes and crew-log entries unique per virtual body without remapping.
- **Keep a fixed index partition:** 0 = root star, 1 = homeworld, 1..H = home system (never re-skinned), then the pool. Exactly one body may have `isHomeWorld`. Many mods assume `Bodies[0]` is the sun and that the homeworld orbits it.
- **System hand-off should be save, re-identify, reload.** Never re-skin a slot while vessels are loaded or unpacked. Store vessels from the outgoing system as serialized `VESSEL` ConfigNodes in your own ScenarioModule.
- **Main data-loss risks:**
  - ProgressTracking per-body nodes probably disappear for bodies that are not materialized (UNVERIFIED).
  - Crew XP from log entries for missing bodies may drop (UNVERIFIED).
  - Index-keyed contracts and resources can point at the wrong body.
  - `persistentId` may be reassigned when stored vessels are restored (UNVERIFIED).
- **Incompatible or needs patches:** Principia (incompatible: its whole state is index-keyed); Kopernicus; Kerbalism (body-index keys); Strategia (expands per body once, at the main menu); probably SCANsat (UNVERIFIED). Test with KSPCommunityFixes installed: its save caching and FewerSaves change when and how saves happen.
- **Evidence gap:** every real save examined comes from KSP 1.0.5 to 1.7.3. No 1.12.5 `persistent.sfs` was examined, so dump one from a real 1.12.5 game early in development.

---

**Scope.** This report covers what KSP 1.12.5 writes to `persistent.sfs` that is tied to a celestial body, how each item refers to its body (by list index or by name), and what breaks when bodies are swapped. It ends with design advice for the pool/re-skin architecture.

**Sources and method.**
- The official API docs at kerbalspaceprogram.com/ksp/api return HTTP 404. This was confirmed by curl on 2026-11-30, and every cached copy under `research-clones/kspapi` is a 153-byte nginx 404 page. web.archive.org could not be reached through the proxy.
- Every claim is therefore backed by one of these:
  - Mod source code cloned under `/tmp/claude-0/research-clones/`: Kopernicus (master, commit 99c7af2, Nov 2026), KSPCommunityFixes, Kerbalism, ContractConfigurator, Strategia, CommNetConstellation, HyperEdit, Principia and KML.
  - Real `persistent.sfs` files shipped as KML test data (`KML/KML_Test/Data/Files_Ok/`): `RealMythos.sfs` is a KSP **1.0.5** save and `RealBruceTheLoon.sfs` is a KSP **1.7.3** save.
  - The community XML API docs (`anatid/asm.xml`).
  - Search-result snippets of the API docs.
- API members that were seen **only in search snippets** have no primary source and are marked "(snippet only)": `ProtoVessel.Save`, `FlightGlobals.RemoveVessel` and `FlightGlobals.GetBodyByName`'s cache behaviour. None of them appear in anatid either.
- Anything I could not see in a source is marked **UNVERIFIED**.

---

## 1. Body identity in KSP: the fields that matter

| Concept | API (verified usage) | Notes / source |
|---|---|---|
| List index | `CelestialBody.flightGlobalsIndex`, `FlightGlobals.Bodies[i]` | Kopernicus sets `body.flightGlobalsIndex = counter++` while iterating `FlightGlobals.Bodies`, so the index equals the list position (`Kopernicus/src/Kopernicus/Injector.cs:375-388`). Kerbalism uses `FlightGlobals.Bodies[protoVessel.orbitSnapShot.ReferenceBodyIndex]` after a bounds check `bodyIndex >= 0 && < Bodies.Count` (`Kerbalism/src/Kerbalism/Database/VesselData.cs:996-998`). |
| Index rules | Root = 0, homeworld = 1 | Kopernicus `AssignFlightGlobalsIndices` (`Configuration/Loader.cs:257-320`). Its comments say "The root and homeworld must occupy the first two slots" and that preserving the legacy generation of `flightGlobalIndex` values matters, "otherwise Principia scrambles the celestials". Index 1 goes to the body named `KopernicusConfig.HomeWorldName`, and the loader throws if no body has that name. Each body can set `requestedFlightGlobalsIndex` (`Configuration/Body.cs:191-211`). This is current master; older Kopernicus releases may differ. |
| Internal name | `CelestialBody.name` / `transform.name` | ProgressTracking lookup uses `GetBodyTree(body.name)` (`Kopernicus/.../RuntimeUtility/DiscoverableObjects.cs:508`). Kerbalism parses science IDs against `body.name` (`Kerbalism/src/Kerbalism/Science/ScienceDB.cs:~737`). Contract Configurator uses `cb.name` (`ContractConfigurator/.../Util/ConfigNodeUtil.cs:946-954`). |
| Logical name | `CelestialBody.bodyName` | Kopernicus `NameChanger` (the `cbNameLater` option) changes `bodyName` and the display names after load (`Components/NameChanger.cs:44-62`). |
| Display name | `bodyDisplayName`, `bodyAdjectiveDisplayName` | `Configuration/Body.cs:114-115`. |
| Name lookup | `FlightGlobals.GetBodyByName(string)` | Kopernicus calls `GetBodyByName(oldName)` before renaming, with the comment "make sure FlightGlobals's bodyNames cache has the old name (for back-compat with older mods)" (`NameChanger.cs:51-53`). So a name cache exists and the old name keeps resolving after a rename. Whether the new name resolves afterwards is **UNVERIFIED**. |
| Home | `FlightGlobals.GetHomeBody()`, `GetHomeBodyIndex()`, `GetHomeBodyName()`, `CelestialBody.isHomeWorld`, `Planetarium.fetch.Home` | All seen in mod code. Kopernicus sets `isHomeWorld = transform.name == HomeWorldName` (`Configuration/PropertiesLoader.cs:570,595`). |
| Stable ID (mod convention) | `UBI` ("SystemName/BodyName") | `Kopernicus/src/Kopernicus/Components/UBI.cs:43-209`: `GetBody`, `GetUBI`, `RegisterUBI`, `UnregisterUBI`, `GetName`, `GetNames`, `GetBodies`, `GetUBIs`. It falls back to `transform.name`. The format suits a galaxy, for example "Sector-x/Star-y/Planet-z". |

---

## 2. What is persisted, and how each item refers to a body

### 2.1 Vessels: `FLIGHTSTATE/VESSEL` (`HighLogic.CurrentGame.flightState.protoVessels`)

Header of a real 1.7.3 vessel (`KML/.../RealBruceTheLoon.sfs`):
```
VESSEL {
  pid = 216a...  persistentId = 2279466335  name = ...  type = SpaceObject  sit = ORBITING
  landed = False  skipGroundPositioning = False  vesselSpawning = True  launchedFrom =
  landedAt =  displaylandedAt =  splashed = False  met lct lastUT distanceTraveled root
  lat = ...  lon = ...  alt = ...  hgt = -1  nrm = 0,1,0  rot = ...  CoM  stg  prst  ref  ctrl ...
  ORBIT { SMA ECC INC LPE LAN MNA EPH REF }   PART {...}  ...
```
`persistentId` appears only in the 1.7.3 save (18 occurrences). The 1.0.5 save has none.

- **Orbiting vessel:** `ORBIT { SMA=852033.03 ECC=0.0006 INC=89.07 LPE LAN MNA EPH=1239037.6 REF=1 }`. Here REF = 1 is Kerbin (`RealMythos.sfs`).
- **Landed vessel (a flag on the Mun):** `sit = LANDED`, `landed = True`, `landedAt =` (empty), `lat=-0.0458 lon=-225.14 alt=2390.15 hgt=0.346`, and `ORBIT { SMA = NaN ECC = 1 INC = NaN ... REF = 2 }`.
  - The body of a landed vessel is known **only** through `ORBIT.REF`.
  - `landedAt` and `displaylandedAt` hold a site or biome string such as "LaunchPad", not a body.
  - Mods are not consistent here: Contract Configurator writes `landedAt = body.name` when it spawns landed vessels (`ContractConfigurator/.../Behaviour/SpawnVessel.cs:521`).
- The same 8 ORBIT keys are read by CC's `OrbitParser.CreateOrbit` through `new OrbitSnapshot(orbitNode).Load()` (`ExpressionParser/Parsers/Classes/OrbitParser.cs:43-56`).
- **Runtime access:**
  - `ProtoVessel.orbitSnapShot.ReferenceBodyIndex` (Kerbalism, Kopernicus).
  - `ProtoVessel.vesselID`, `ProtoVessel.vesselRef` (Kerbalism `GotoVessel.cs`, CC).
- **Spawning from a node** (`SpawnVessel.cs:480-596`):
  1. Build the node with `ProtoVessel.CreateVesselNode(name, type, orbit, 0, partNodes, additionalNodes)`, `ProtoVessel.CreatePartNode` and `ProtoVessel.CreateDiscoveryNode`.
  2. Create the vessel with `new ProtoVessel(node, HighLogic.CurrentGame)`.
  3. Call `pv.Load(HighLogic.CurrentGame.flightState)` (lines 593-594).
- **Serializing:**
  - `ProtoVessel.Save(ConfigNode)` is known from a 1.12.4 API docs snippet only.
  - A forum report says `vessel.protoVessel.Save(cfg)` threw "Input is null", while `vessel.BackupVessel().Save(cfg)` worked.
  - Neither is **verified** in code. Test both.
- **What stock does with a REF outside the body list is UNVERIFIED.** Forum reports from players who removed planet packs describe crashes when switching to such vessels, and broken saves (topics 159392 and 131795). Treat it as fatal and make it impossible to reach.

### 2.2 Hooks for rewriting vessel body references (proven by Kopernicus)

`Kopernicus/src/Kopernicus/RuntimeUtility/RuntimeUtility.cs:143-144, 304-336`:
```csharp
GameEvents.onProtoVesselLoad.Add(d => TransformBodyReferencesOnLoad(d));   // FromToAction<ProtoVessel, ConfigNode>
GameEvents.onProtoVesselSave.Add(d => TransformBodyReferencesOnSave(d));
// save: body = PSystemManager.Instance.localBodies.FirstOrDefault(b => b.flightGlobalsIndex == data.from.orbitSnapShot.ReferenceBodyIndex);
//       data.to.GetNode("ORBIT").AddValue("IDENT", UBI.GetUBI(body));
// load: body = UBI.GetBody(orbit.GetValue("IDENT")); orbit.SetValue("REF", body.flightGlobalsIndex);
```
- **Silent fallback.** Both hooks return early when `data.to` is null or the body cannot be resolved. If `IDENT` does not resolve, `REF` is **left as it is**. Your version must handle this case explicitly: log it, park the vessel in the store, or refuse to load.
- **Hook timing.** The load hook must run before `REF` is used, otherwise this Kopernicus feature would not work. Whether `onProtoVesselLoad` also fires for vessels you create yourself with `new ProtoVessel(node, game)` (the CC restore pattern) is **UNVERIFIED**. When restoring, set `REF` yourself before constructing the vessel and do not rely on the hook.
- **Removing handlers.** Kopernicus later calls `Remove(TransformBodyReferencesOnLoad)` (line 1168), which is a different delegate from the lambda it added. By standard .NET delegate equality that removal is a no-op; KSP's `EventData.Remove` source was not inspected. Keep your delegate instances so that `Remove` really works.

### 2.3 Science: `SCENARIO ResearchAndDevelopment`

A real node (`RealMythos.sfs:12536-12542`):
```
Science { id = crewReport@KerbinSrfLandedLaunchPad  title = Crew Report from LaunchPad
          dsc = 1  scv = 0  sbv = 0.3  sci = 1.5  cap = 1.5 }
```
- **ID format:** "Experimentname@CelestialbodyExperimentalsituationBiome" (anatid doc for `F:ScienceSubject.id`, `anatid/asm.xml:5270`).
- **Field mapping, UNVERIFIED (inferred from the values):** dsc = `dataScale`, scv = `scientificValue`, sbv = `subjectValue`, sci = `science`, cap = `scienceCap`.
- **Constructors:** `ScienceSubject(ScienceExperiment, ExperimentSituations, CelestialBody, string biome)` and `ScienceSubject(ConfigNode)` (anatid). CC builds a subject this way and matches it by `id` against `ResearchAndDevelopment.GetSubjects()` (`ContractConfigurator/.../Util/Science.cs:124-129`).
- **API used by Kerbalism** (`ScienceDB.cs`):
  - `ResearchAndDevelopment.GetSubjectByID(id)`, `GetSubjects()` and `Instance`.
  - The private `scienceSubjects` dictionary, reached by reflection with `Lib.ReflectionValue<Dictionary<string, ScienceSubject>>(ResearchAndDevelopment.Instance, "scienceSubjects")`.
  - Kerbalism re-keys that dictionary with a Remove/Add (`ScienceDB.cs:754-793`). This is the precedent for remapping science IDs.
- **Parsing the ID:**
  1. Split on `@`.
  2. Split the remainder on the situation strings (`ScienceSituationUtils.validSituationsStrings`).
  3. Match the body by `body.name`.
  4. Biome names have their spaces removed.
  5. An optional `_<sourceUId>` suffix marks asteroid subjects.
  6. `recovery@...` subjects use their own scheme (`ScienceDB.cs:684-760`).
- **Orphan subjects.** Kerbalism comments mention "RnD archive data of removed mods" and a fake 'Asteroid' body (DMOS) (`ScienceDB.cs:682, 754-770`). So Kerbalism copes with subjects whose body does not exist. That stock *keeps* such subjects across a save/load cycle is inferred, not proven: **UNVERIFIED, test it**.

### 2.4 ProgressTracking: `SCENARIO ProgressTracking / Progress`

- **Global nodes:** `FirstLaunch`, `FirstCrewToSurvive`, `RecordsAltitude/Depth/Speed/Distance`, `ReachedSpace`, `KSCLanding`, `RunwayLanding`.
- **Point-of-interest nodes with body names baked in:** `POIKerbinIslandAirfield`, `POIMunArmstrongMemorial`, `POIMunMonolith00`.
- **One node per body, named after the body:** `Sun {}`, `Kerbin {}`, `Mun { reached = ...; Orbit{completed; vessel{name,flag}} Escape{} Landing{...crew{crews=...}} Science{} ... }` (`RealMythos.sfs:11429-11985`, a 1.0.5 save).
- **Runtime API:**
  - `ProgressTracking.Instance.celestialBodyNodes` (items have `.Body`).
  - `GetBodyTree(string name)` returns `KSPAchievements.CelestialBodySubtree` (`.IsReached`, `.orbit.IsComplete`).
  - `celestialBodyHome`, `firstLaunch`, `reachSpace`, `altitudeRecords` (CC `ExpressionParser/Parsers/Classes/CelestialBodyParser.cs:127-138`).
  - `CelestialBody.progressTree`. Kopernicus creates `new CelestialBodySubtree(body)` when it is null (`PropertiesLoader.cs:397-399`).
  - KSPCF patches `ProgressTracking.Update` and the `CelestialBodySubtree(CelestialBody)` constructor (`KSPCommunityFixes/Performance/ProgressTrackingSpeedBoost.cs:11-14`).
- **UNVERIFIED and central to the design:** whether stock keeps a `Progress/<Name>` node when no body has that name. The tree is built per existing body, so assume the node is **dropped** on the next save and keep other systems' progress yourself.

### 2.5 Contracts: `SCENARIO ContractSystem`

- **By index** (`RealMythos.sfs`, 1.0.5):
  - `KerbalDestinationParameter { targetBody = 2 }`
  - `ExploreBody { body = 2 }`
  - contract-level `dest = 1` on a PartTest contract (line 7966)
- **By name:** `PartTest PARAM { body = Kerbin }` inside that same contract (lines 7966-8006).
- The 1.12 stock contract formats were **not** checked.
- **Contract Configurator:**
  - Parses bodies by name. `ConfigNodeUtil.ParseCelestialBodyValue` uses `FirstOrDefault(cb => cb.name == ...)` and throws `ArgumentException` when the body is missing (`ConfigNodeUtil.cs:946-954`).
  - Saves body names, e.g. `targetBody = targetBody.name` in `Parameter/SCANsatCoverage.cs:91` (not re-checked).
  - Stores waypoints by `celestialName` (`Behaviour/WaypointGenerator.cs:147`).
  - Finds the homeworld with `Bodies.Where(cb => cb.isHomeWorld).First()` (`Parameter/VesselParameter/ReturnHome.cs:26`).
  - Tracks vessels by GUID in `ContractVesselTracker` (`VESSEL { key id hash }`).
- **Consequence:** an active contract for a body in another system either points (by index) at whatever body now sits in that slot, or throws on load (by name, CC).

### 2.6 ResourceScenario / scanning

- `RealMythos.sfs:18091-18110` (1.0.5) has `RESOURCE_SETTINGS { GameSeed MaxDeltaTime ... BIOME_LOCK_DATA { PlanetId = 1  BiomeName = Shores } }` and no `ROCMissionSeed`.
- `RealBruceTheLoon.sfs:361-366` (1.7.3) has `ROCMissionSeed` and **no** `BIOME_LOCK_DATA`.
- Whether 1.12.5 still writes `BIOME_LOCK_DATA` is **UNVERIFIED**; it may be a legacy item.
- `ResourceScenario.Instance.gameSettings.GetPlanetScanInfo()` returns items whose `PlanetId == flightGlobalsIndex` (CC `Requirement/PerformOrbitalSurveyRequirement.cs:40`). This data is **keyed by index**.

### 2.7 Kerbal experience: `ROSTER/KERBAL/CAREER_LOG`, `FLIGHT_LOG`

- Example: `CAREER_LOG { flight = 52  0 = ExitVessel,Kerbin  0 = Flight,Kerbin ... }` and `FLIGHT_LOG { 52 = Orbit,Kerbin }`. Entries are **keyed by body name**.
- **API** (CC `Behaviour/AwardExperience.cs:80-120`; Strategia `Effects/CurrencyOperationKerbalRecovery.cs:55-62`, `Effects/NewKerbalExperience.cs:28-29`):
  - `ProtoCrewMember.careerLog` / `flightLog`, `FlightLog.Entry.type`
  - `flightLog.AddEntry(type, bodyName)`, `pcm.ArchiveFlightLog()`
  - `KerbalRoster.CalculateExperience(FlightLog)`, `CalculateExperienceLevel(float)`, `AddExperienceType(name, desc, float, float)`
- **XP rules (wiki):**
  - XP is earned once per body, as the maximum over activities times the body's **recovery multiplier**, with a Kerbin exception. Example: orbiting Minmus gives 1.5 × 2.5 = 3.75.
  - XP is applied only on recovery or a lab level-up ([wiki Experience](https://wiki.kerbalspaceprogram.com/wiki/Experience)).
  - Implication: pool bodies need sensible recovery multipliers, presumably set on each body's science parameters (the exact field is **UNVERIFIED**).
- **UNVERIFIED:** how `CalculateExperience` treats a log entry whose body is missing. It is probably ignored or worth 0, so displayed XP levels could drop while that system is unloaded.

### 2.8 CommNet ground stations

- **In the save:** `SCENARIO CommNetScenario` is empty in the 1.7.3 save.
- **In the scene:** stock stations are `CommNetHome` components under the body's GameObject. CNC finds their body with `GetComponentInParent<CelestialBody>()`.
- **Fields:** `nodeName`, `displaynodeName`, `isKSC`, `body`, `lat`, `lon`, `alt`, and `comm` (created by `CreateNode()`).
- **Related types:** `CommNetBody`, `CommNetNetwork`, `CommNetScenario.Instance` and `CommNetParams.enableGroundStations` (`CommNetConstellation/src/CommNetConstellation/CommNetLayer/CNCCommNetScenario.cs:16-140`, `CNCCommNetHome.cs`).
- **CNC persists stations by body name.** It resolves them with `FlightGlobals.Bodies.Find(x => x.name.Equals(CustomCelestialBody))` and falls back to the parent body (`CNCCommNetHome.cs:63, 214`).
- **Pool consequence:** stations ride along with whatever re-skinned body owns the GameObject. So:
  - Home stations must sit only on slots that are never re-skinned.
  - Pool slots must have no `CommNetHome` children, unless you add and remove them per system.

### 2.9 KSC and homeworld assumptions

- **KSC location:** KSC is the `PQSCity` "KSC" under `GetHomeBody().pqsController`.
  - Stock `SpaceCenterCamera2` uses a `pqsName` string.
  - Kopernicus replaces its `Start` with a Harmony Prefix that returns false. The prefix sets `pqsName = homeBody.pqsController.gameObject.name` and finds `homeBody.pqsController.transform.Find("KSC").GetComponent<PQSCity>()` (`Patches/SpaceCenterCamera2_Start.cs:30-45`).
- **Home orbiting the root star:** stock assumes this, and Kopernicus patches stock code to lift it (`Patches/MoonHomeWorld.cs:44-108`):
  - `PSystemSetup.SetSpaceCentre` (Postfix that calls `BodyHierarchy.ReverseChain`).
  - `Planetarium.FindRootBody` (Prefix that replaces the method).
  - Comet and Sentinel code: `CometManager.GenerateHomeSpawnDistance`, `CometVessel.OnStart`, `CometVessel.UpdateVFXDimensions`, `SentinelScenario.SpawnComet`, `CometSampleContract.Generate`, `CometSampleContract.GetSynopsys`.
  - Warp-to-morning UI: `UIWarpToNextMorning.Setup` and `UIWarpToNextMorning.CalculateTimeToDaylightFromVessel`.
- **The "home must be named Kerbin" rule:**
  - Kopernicus `BandC.md` says "For most use cases, the homeworld must be named 'Kerbin' and must orbit the root star ... cbNameLater ... buggy, and overall deprecated". The same text notes that a prerelease supports renamed homeworlds.
  - So this is a **Kopernicus legacy limit that master is lifting** (via `HomeWorldName` and `MoonHomeWorld`), not a proven stock rule.
  - Whether stock itself needs the internal name "Kerbin" (for example for science IDs or POI nodes such as `POIKerbinIslandAirfield`) is **UNVERIFIED**. The safest choice is to keep the home body's internal `name` = "Kerbin".
- **Bodies[0] treated as the sun:** a grep for the literal `FlightGlobals.Bodies[0]` across the cloned mods returns about 16 lines, most of them treating it as the sun.
  - Strategia uses `FlightGlobals.Bodies[0].orbitingBodies` as "planets".
  - It also requires `Bodies.Where(cb => cb.isHomeWorld).Single()`, which throws if 0 or 2+ bodies have the flag.
  - It checks `home.referenceBody != FlightGlobals.Bodies[0]` (`Strategia/source/Strategia/Util/CelestialBodyUtil.cs:17,27,37`).

### 2.10 Strategia and other mods that expand configs at load

- `ConfigExpander` is `[KSPAddon(KSPAddon.Startup.MainMenu, true)]`. It expands `STRATEGY_BODY_EXPAND` once, into one strategy per body, using `$body` and `$homeWorld` → `isHomeWorld.First().name` (`Strategia/source/Strategia/ConfigExpander.cs:15,257`).
- Strategies therefore exist only for the bodies present at the main menu.
- **UNVERIFIED** whether active strategies in `SCENARIO StrategySystem` store body names.

### 2.11 Other scenarios seen in saves

- Seen in the 1.7.3 save:
  - `ROCScenario` (empty)
  - `DeployedScience { SCIENCECLUSTERS ... }`
  - `ScenarioAchievements`, `ScenarioCustomWaypoints`, `ScenarioDestructibles` (paths such as `SpaceCenter/Administration/Facility/mainBuilding`)
  - `ScenarioDiscoverableObjects`, `SentinelScenario { NextSpawnTime }`
  - `VesselRecovery`, `PartUpgradeManager`
- ROC definitions are validated against body names at load: `ROCManager.ValidateCBBiomeCombos`, patched by Kopernicus `Patches/ROCManager_ValidateCBBiomeCombos.cs`; KSPCF has `BugFixes/ROCValidationOOR.cs`.
- **UNVERIFIED:** how `DeployedScience` clusters, `ScenarioAchievements` and `ScenarioCustomWaypoints` refer to bodies. Waypoints probably use a celestial name, as CC's `celestialName` does.

### 2.12 Items not analysed yet (all UNVERIFIED, test in 1.12.5)

- **Maneuver nodes and flight plans** inside VESSEL nodes, and vessel **target** references. A target can be a body, and if it is stored by index it can point at the wrong body after a re-skin.
- **Asteroids and comets.** SpaceObject vessels from `ScenarioDiscoverableObjects` and `SentinelScenario` carry their own `ORBIT.REF` and are spawned around the home system. Comet code reads the home body's orbit (section 2.9). Decide whether pool systems get their own asteroids; if they do, park them like other vessels.
- **Stock 1.12 Alarm Clock** (alarm scenario; the exact class name was not verified in source). Alarms reference vessels, probably by `persistentId`, and transfer or SOI alarms may reference bodies. Alarms for parked vessels may fire or break.
- **Stock waypoint and survey contracts** store a waypoint body. ROC surface-feature persistence is also open.
- **SCANsat** coverage maps are probably keyed by body name (not checked). Put SCANsat on the compatibility test list.

### 2.13 Mods that key their saves by index (they break with re-skinning)

- **Kerbalism:**
  - `Situation.FieldsToId` = `((byte)biomeIndex << 8 | (byte)situation) << 16 | (ushort)bodyIndex`.
  - Subject data is stored as `exp@<int>`, and `GetSubjectData` int-parses the part after `@` (`Science/Situation.cs:80-93`, `ScienceDB.cs:637-660`).
  - Also index-keyed: `SolarPanelFixer` `trackedSunIndex` (`Modules/SolarPanelFixer.cs:69,201,281`) and `Harvester` `BodyId = flightGlobalsIndex` (`Modules/Harvester.cs:261`).
- **Principia:**
  - Its whole plugin state is serialized into `serialized_plugin` (`ksp_plugin_adapter/ksp_plugin_adapter.cs:975-1050`).
  - Kopernicus warns that changing index generation "scrambles the celestials".
  - Declare Principia incompatible.

---

## 3. Storing your own data

- **ScenarioModule:**
  ```csharp
  [KSPScenario(ScenarioCreationOptions.AddToAllGames, GameScenes.SPACECENTER, GameScenes.TRACKSTATION, GameScenes.FLIGHT, GameScenes.EDITOR)]
  public class PGScenario : ScenarioModule { public override void OnLoad(ConfigNode n){} public override void OnSave(ConfigNode n){} }
  ```
  - Kerbalism uses this same shape (`System/Kerbalism.cs:35`).
  - Kopernicus `DiscoverableObjects` uses only FLIGHT, TRACKSTATION and SPACECENTER (`DiscoverableObjects.cs:43`).
  - Principia uses FLIGHT, MAINMENU, SPACECENTER and TRACKSTATION (`ksp_plugin_adapter.cs:12-16`).
- **Lifecycle (CNC comment, `CNCCommNetScenario.cs:17-18`):** "On entering a desired scene, OnLoad() and then Start() are called. On leaving the scene, OnSave() is called."
- **Principia note:** these overrides "are actually called by reflection", so always call the `base` methods.
- **Load order:** do not depend on another scenario loading before yours.
  - CNC Issue #13 ("Commnet behaves like vanilla when joining a DMP server for the second time") names scenario order in `persistent.sfs` as one possible cause.
  - CNC works around it with `DestroyImmediate(CommNetScenario.Instance)` in `Start` (`CNCCommNetScenario.cs:16-53`).
- **ConfigNode helpers:**
  - `ConfigNode.LoadObjectFromConfig(obj, node)` / `ConfigNode.CreateConfigFromObject(obj)` with `[Persistent]` fields (Scatterer `DataSerialization/MainSettingsReadWrite.cs:211,312`; CNC `CNCSettings.cs:51` `[Persistent(collectionIndex="GroundStation")]`).
  - `GetNode`, `GetNodes`, `GetValue`, `GetValues`, `SetValue`, `AddValue`, `AddNode`, `HasNode`, `TryGetNode`, `RemoveValues`, `CreateCopy`.
- **GameEvents** (anatid docs; Kerbalism `System/Callbacks.cs:150-168`; HyperEdit `Model/OrbitEditor.cs:282-286`):
  - Game state: `onGameStateSave` (EventData<ConfigNode>, the game's full node), `onGameStateSaved` (EventData<Game>), `onGameStateLoad` (ConfigNode), `onGameStatePostLoad`.
  - ProtoVessels: `onProtoVesselSave` / `onProtoVesselLoad` (FromToAction<ProtoVessel, ConfigNode>).
  - Vessels and crew: `onVesselSOIChanged` (HostedFromToAction<Vessel, CelestialBody>), `onVesselRecovered`, `onVesselWillDestroy`, `onVesselTerminated`, `onKerbalStatusChange`.
  - Scenes: `onGameSceneLoadRequested`.
  - Whether `onGameStateLoad` fires before ScenarioModules read their nodes is **UNVERIFIED**.
- **Earliest hook seen:** a Harmony postfix on the `Game(ConfigNode)` constructor (KSPCF `BugFixes/RespawnDeadKerbals.cs:16-34`).
- **Programmatic save and reload** (Kerbalism `Utility/GotoVessel.cs:8,23`):
  ```csharp
  string s = GamePersistence.SaveGame("name", HighLogic.SaveFolder, SaveMode.OVERWRITE);
  FlightDriver.StartAndFocusVessel(s, flightState.protoVessels.FindLastIndex(pv => pv.vesselID == id));
  ```
  `GamePersistence.LoadSFSFile` and `GamePersistence.LoadGameCfg` also exist (KSPCF `SceneLoadSpeedBoost.cs`).

---

## 4. Quirks and gotchas

1. **REF is an index, not a name, and landed state depends on it.**
   - A landed vessel's `lat/lon/alt` are tied only to `REF`, and its ORBIT may hold NaN.
   - Re-skinning slot 4 from planet A to planet B teleports every vessel on A onto B at the same lat/lon.
   - B's terrain height differs, so the vessel is buried or dropped from height when it goes off rails. This is the main landed physics quirk.
2. **Mixed keying inside one scenario.** Stock contracts use `targetBody = int` and also `body = Kerbin`.
3. **Name caches.** `FlightGlobals.GetBodyByName` caches names. When Kopernicus renames a body in place, it also updates `PlanetariumCamera.fetch.targets[].name` and re-keys `PSystemManager.OrbitRendererDataCache` (`NameChanger.cs:44-62`). Prefer renaming only during a reload.
4. **Exactly one `isHomeWorld`.** Strategia's `.Single()` throws otherwise; CC's `.First()` silently picks one.
5. **Index 0 = root star, 1 = home**, and the homeworld is assumed to orbit `Bodies[0]`.
6. **KSC, CommNet stations and PQSCity objects are children of their body**, so re-skinning a slot carries them along.
7. **Index-keyed data breaks under re-skinning** even if stock data is remapped: Kerbalism situations, `trackedSunIndex`, Principia, ResourceScenario `PlanetId`.
8. **Load-time expanders and validators run once** and see only the bodies present at that time: Strategia, ROCManager, CC body parsing.
9. **KSPCF `SceneLoadSpeedBoost` caches the saved node** (`Performance/SceneLoadSpeedBoost.cs:98-200`).
   - When the filename is `persistent` in the current SaveFolder, and the timestamp line in the first 100 lines of the file on disk matches, the next load reuses the **same ConfigNode object** that was saved. The cache is cleared after one load.
   - So never mutate ConfigNodes you got in `onGameStateSave`; copy them with `CreateCopy()`.
   - Edits to `persistent.sfs` on disk can be ignored if the timestamp is unchanged.
10. **KSPCF `FewerSaves` removes some automatic saves:** `SpaceTracking.OnVesselDeleteConfirm`, and the despawn of the Astronaut Complex, Administration, Mission Control and R&D scene spawners (`Performance/FewerSaves.cs:15-25`). Call `GamePersistence.SaveGame` yourself at hand-off.
11. **Removing an event handler registered as a lambda does nothing.** Keep delegate instances.
12. **Orphan data.** Orphan science subjects probably survive (UNVERIFIED). Orphan progress nodes probably do not (UNVERIFIED). Crew XP for missing bodies probably counts 0 (UNVERIFIED).
13. **Science ID parsing is fragile.** Body names must not contain `@`, `_`, spaces, or the substrings `SrfLanded`, `SrfSplashed`, `FlyingLow`, `FlyingHigh`, `InSpaceLow`, `InSpaceHigh`.
14. **Removing a vessel:**
    - `Vessel.Die()` (CC `Behaviour/DestroyVessel.cs:46`) fires destroy events: contracts fail and crew may be marked dead.
    - `FlightGlobals.RemoveVessel(Vessel)` exists (snippet only).
    - For unloaded vessels, the cleanest route is removing the ProtoVessel from `flightState.protoVessels`. Its side effects on the roster are **UNVERIFIED**.
15. **Changing a body's orbit at runtime** (HyperEdit `OrbitEditor.cs:260-325`):
    - Set the `orbitDriver.orbit` fields, call `orbit.Init()` and `UpdateFromUT(UT)`, then `body.RealCbUpdate()`.
    - When the parent changes, call `orbitDriver.OnReferenceBodyChange` and fix the `orbitingBodies` lists by hand.
    - For vessels: `PrepVesselTeleport`, `OrbitPhysicsManager.HoldVesselUnpack(60)` (it can throw a NullReferenceException, which HyperEdit catches), `GoOnRails()` for all vessels, fire `onVesselSOIChanged`, then `FloatingOrigin.ResetTerrainShaderOffset()`.
    - HyperEdit also wraps the update in a Principia gravity hack.
    - Do this only with everything on rails, and ideally during a reload.
16. **Interstellar distances.** Kopernicus `BandC.md` #3/#4 list odd heating and navball behaviour at interstellar range. Do not keep two systems at true distance in one `FlightGlobals` tree.
17. **`persistentId` collisions (UNVERIFIED).** KSP 1.4+ keeps unique vessel and part persistentIds and may reassign one on collision. Restoring stored vessels could therefore change IDs and break CC, KAC or Alarm Clock references. Check after a restore that the ID is unchanged.

---

## 5. Design: mapping virtual bodies to pool slots

**Identifiers.**
- **`VirtualBodyId` (VBID):** a stable string from the generator, e.g. `G<seedHash>/S<sx>.<sy>.<sz>/<starIdx>/<orbitPath>`, in UBI "System/Body" style.
- **`InternalName`:** `"PG" + base32(hash64(VBID))`, using ASCII letters and digits only.
  - Assign it to `name`, `transform.name` and `bodyName` at materialization, before scenarios load.
  - Stock science IDs, progress nodes, crew logs and CC references then become unique per virtual body.
- **User renames** go only into `bodyDisplayName` / `bodyAdjectiveDisplayName` and the delta layer.

**Indices.**
- Use this partition: `0` = root, `1..H` = home system (never re-skinned), `H+1..H+P` = pool.
- Persist `slotIndex → VBID` in your scenario.
- On `onProtoVesselSave`, write `PG_VBID` into every vessel's ORBIT node. On `onProtoVesselLoad`, rewrite `REF` from it. If the VBID cannot be resolved, **do not fall back silently** as Kopernicus does: park the vessel and log loudly.
- Unused slots:
  - Not selectable, and removed from `PlanetariumCamera.fetch.targets`. Kopernicus filters with `celestialBody.Get("selectable", true)` and caches the original list in `Templates.MapTargets` (`RuntimeUtility.cs:339-347`).
  - Parked far away, with no PQS and no CommNet.

**Hand-off is a reload, not live surgery.**
1. Forbid hand-off while any vessel in the system is flying or below a safe altitude.
2. Put everything on rails.
3. Snapshot the outgoing system (section 6).
4. Write the new slot table.
5. Call `GamePersistence.SaveGame`.
6. Re-skin and rename the slots.
7. Reload with `FlightDriver.StartAndFocusVessel` or through the Space Center.

Which caches need explicit invalidation is **UNVERIFIED**; test this. Candidates: `GetBodyByName`, orbit renderers, ScaledSpace, ROCManager and R&D biome caches.

**Things internal names do not fix, which your scenario must remap per system:**
- **ProgressTracking per-body subtrees.**
  - Before the save, copy the `Progress/<InternalName>` nodes of outgoing bodies into `PG/SYSTEM/PROGRESS`.
  - On load, put them back before ProgressTracking reads its node, either with a Harmony prefix on its OnLoad or in `onGameStateLoad`. Both hook timings are UNVERIFIED.
- **Index-keyed stock data** (contract `targetBody/body/dest`, ResourceScenario `PlanetId`). Two options:
  - (A) Rewrite pool-slot ints to VBIDs on save and restore them on load.
  - (B) Simpler: allow contracts only for the home system and the current system, and withdraw or freeze the rest at hand-off.
- **Mods:** Strategia, Kerbalism, Principia and SCANsat are incompatible or need patches.

---

## 6. Vessels left in other systems

**Option 1: virtual store (recommended).**

At hand-off, for each ProtoVessel whose REF chain resolves into an outgoing pool slot:
1. Serialize it into `ConfigNode n = new ConfigNode("VESSEL")` with `pv.Save(n)`, or with `vessel.BackupVessel().Save(n)` for loaded vessels. Test both.
2. In `n/ORBIT`, replace `REF` with `PG_VBID`. Keep `lat/lon/alt/sit/landed`.
3. Store the node under `PG { SYSTEM { id = ... VESSEL {...} } }`.
4. Remove the vessel from `flightState.protoVessels`. Do not call `Die()`.

When the player enters that system:
1. Set `REF` to the slot index **before** constructing the vessel; do not rely on `onProtoVesselLoad` firing here.
2. Call `new ProtoVessel(n, HighLogic.CurrentGame).Load(HighLogic.CurrentGame.flightState)`.

Rules for stored vessels:
- Keep `pid` and `persistentId`, and verify after restore that they are unchanged (quirk 17).
- **Crew:** keep their status `Assigned` and record in your scenario which kerbals are away. How stock treats Assigned crew whose vessel is not in flightState is **UNVERIFIED**. A `Game(ConfigNode)` postfix is a place to fix them up.
- **Orbits:** they are not propagated while stored. Because `MNA` + `EPH` define the Keplerian state, propagating to the current UT is analytic.
- **Landed vessels:** restore onto the same VBID, whose terrain is deterministic from the seed, with `skipGroundPositioning = False`.
- **Flying vessels** (`sit = FLYING`) cannot be stored safely, so forbid hand-off while any exist.

**Option 2: limbo slot.** Keep the vessels in flightState, re-pointed at a hidden, distant body.
- This keeps crew, contracts and GUIDs untouched.
- But the vessels are still processed every frame, show up in views unless filtered, and their elements relative to the limbo body are meaningless.
- Use it for a prototype only.

---

## 7. Recommendations for KSP-ProceduralGalaxies

1. **Fixed index partition:** root = 0, home = 1, home system 1..H, then the pool. Never re-skin indices 0..H. Exactly one `isHomeWorld`. Keep the home's internal name "Kerbin" unless you have tested that stock works without it.
2. **Deterministic, sanitized internal name per virtual body**, applied before the save loads. Display names and user renames go in the delta layer.
3. **`PG_VBID` on every vessel ORBIT** through the save and load hooks, with **explicit handling of failures**. Never leave the game with an out-of-range or stale `REF`.
4. **Hand-off is always save, re-identify, reload.** Never re-skin a slot that has loaded or unpacked vessels. Forbid hand-off while vessels are flying.
5. **One `PGGalaxyScenario`** with a versioned schema, holding:
   - the seed and generator version
   - the current system and slot table
   - favorites and renames
   - per-system stored VESSEL and PROGRESS nodes
   - contract and resource remaps
   - the list of away crew
6. **Leave science to stock**, since unique internal names keep subjects apart. Verify that orphan subjects survive a save/load cycle.
7. **Restrict contracts** to the home system and the current system. Withdraw or freeze the rest at hand-off.
8. **CommNet:** pool slots carry no `CommNetHome`.
9. **Compatibility:**
   - Incompatible: Principia, Kopernicus.
   - Needs patches: Kerbalism, Strategia.
   - Check: SCANsat.
   - Test with KSPCF installed (save caching, FewerSaves).
10. **First tasks, in a real 1.12.5 game:**
    - Dump a career save.
    - Check the contract, ResourceScenario, Alarm Clock and flight-plan formats.
    - Test an orphan `Progress/<Name>` node, crew-log XP for a missing body, and an out-of-range `REF`.

---

## 8. Open questions (need decompilation or in-game tests)

1. What stock does with `ORBIT.REF >= Bodies.Count`, and with a landed vessel whose REF body has no PQS.
2. Whether ProgressTracking drops `Progress/<UnknownName>` nodes, and whether `onGameStateLoad` fires before scenarios read their nodes.
3. How `CalculateExperience` treats entries for missing bodies.
4. How the roster treats `Assigned` kerbals whose vessel is not in flightState.
5. Whether `protoVessel.Save` or `BackupVessel()` is the safe way to serialize a loaded vessel.
6. Which caches must be invalidated after a rename or re-skin between scenes.
7. How DeployedScience, ScenarioAchievements, StrategySystem, ScenarioCustomWaypoints, the Alarm Clock and flight plans refer to bodies.
8. Whether `persistentId` is reassigned on restore.
9. Whether `onProtoVesselLoad` fires for `new ProtoVessel(node, game)`.

---

## Sources

**Mod source code** (local clones under `/tmp/claude-0/research-clones/`):
- Kopernicus (master 99c7af2):
  - `src/Kopernicus/RuntimeUtility/RuntimeUtility.cs`, `RuntimeUtility/DiscoverableObjects.cs`
  - `src/Kopernicus/Configuration/{Loader,Body,PropertiesLoader}.cs`
  - `src/Kopernicus/Injector.cs`
  - `src/Kopernicus/Components/{UBI,NameChanger}.cs`
  - `src/Kopernicus/Patches/{MoonHomeWorld,SpaceCenterCamera2_Start,ROCManager_ValidateCBBiomeCombos}.cs`
  - `BandC.md`
- KSPCommunityFixes: `Performance/{ProgressTrackingSpeedBoost,SceneLoadSpeedBoost,FewerSaves}.cs`, `BugFixes/{RespawnDeadKerbals,ROCValidationOOR}.cs`
- Kerbalism:
  - `Science/{ScienceDB,Situation}.cs`
  - `Database/{VesselData,DB}.cs`
  - `System/{Kerbalism,Callbacks}.cs`
  - `Utility/GotoVessel.cs`
  - `Modules/{SolarPanelFixer,Harvester}.cs`
- ContractConfigurator:
  - `Util/{ConfigNodeUtil,Science}.cs`
  - `Behaviour/{SpawnVessel,AwardExperience,DestroyVessel,WaypointGenerator}.cs`
  - `ExpressionParser/Parsers/Classes/{OrbitParser,CelestialBodyParser}.cs`
  - `Requirement/PerformOrbitalSurveyRequirement.cs`
  - `ScenarioModules/ContractVesselTracker.cs`
  - `Parameter/VesselParameter/ReturnHome.cs`, `Parameter/SCANsatCoverage.cs`
- Strategia: `Util/CelestialBodyUtil.cs`, `ConfigExpander.cs`, `Effects/{CurrencyOperationKerbalRecovery,NewKerbalExperience}.cs`
- CommNetConstellation: `CommNetLayer/{CNCCommNetScenario,CNCCommNetHome}.cs`, `CNCSettings.cs`
- HyperEdit: `Source/Model/{OrbitEditor,PlanetEditor}.cs`
- Principia: `ksp_plugin_adapter/ksp_plugin_adapter.cs`
- Scatterer (LGhassen): `scatterer/DataSerialization/MainSettingsReadWrite.cs`

**Real save files:** `KML/KML_Test/Data/Files_Ok/RealMythos.sfs` (KSP 1.0.5) and `RealBruceTheLoon.sfs` (KSP 1.7.3), from https://github.com/my-th-os/KML.

**Community XML API docs:** `anatid/asm.xml`.

**Web:**
- [KSP API ProtoVessel (1.12.4)](https://kerbalspaceprogram.com/ksp/api/class_proto_vessel.html): search snippet only, now 404
- [KSP API FlightGlobals](https://www.kerbalspaceprogram.com/ksp/api/class_flight_globals.html): snippet only
- [KSP API ScienceSubject](https://kerbalspaceprogram.com/ksp/api/class_science_subject.html): snippet only
- [KSP API CommNet namespace](https://kerbalspaceprogram.com/ksp/api/namespace_comm_net.html): snippet only
- [Forum: CommNet notes for modders](https://forum.kerbalspaceprogram.com/topic/156251-commnet-notes-for-modders): snippet only
- [Forum: help-a-fellow-plugin-developer p.52](https://forum.kerbalspaceprogram.com/topic/7542-the-official-unoffical-quothelp-a-fellow-plugin-developerquot-thread/page/52)
- [Forum: Kopernicus deleting planet mods breaking the save](https://forum.kerbalspaceprogram.com/topic/159392-kopernicus-deleting-planet-mods-breaking-the-save)
- [Forum: Saves nuked after Kopernicus test](https://forum.kerbalspaceprogram.com/topic/131795-saves-completely-nuked-after-kopernicus-test)
- [KSP wiki: XP](https://wiki.kerbalspaceprogram.com/wiki/XP), [KSP wiki: Experience](https://wiki.kerbalspaceprogram.com/wiki/Experience)
- [Kopernicus wiki: Body](https://kopernicus.github.io/wiki/content/Body.html)
- CommNetConstellation GitHub Issue #13
