# Completeness critique of the KSP-ProceduralGalaxies research reports (01–10)

I read every report in `/home/user/KSP-ProceduralGalaxies/docs/research/`. `/home/user/ksp-proceduralgalaxies/docs/research/` holds identical copies (`diff -rq` shows no differences). For the gaps below I did new research against the local clones in `/tmp/claude-0/research-clones/` and the KSP 1.12.4 Doxygen mirror at `https://kspmoddinglibs.github.io/KSPDocsSite/`, which I fetched into `/tmp/claude-0/research-clones/critic/`. I also ran a few web searches. I changed nothing in the project.

**Bottom line:** the reports disagree on the most important design decision, namely which body is the root and which star is "the sun". The pool, naming, persistence and lighting designs all depend on that choice, so it has to be settled first. My recommendation is in §2, gap 1.

---

## 1. Contradictions between reports

| # | Topic | Position A | Position B | Verdict |
|---|---|---|---|---|
| C1 | **Root / topology** | 02 §4.1 and 06 TL;DR: re-skin the root (`flightGlobalsIndex 0`, `Planetarium.fetch.Sun`) as whichever star is current. | 09 §5 and 03 TL;DR: the root and the home system are permanent and never re-skinned. Foreign systems sit under a "ProxyStar" slot orbiting the root. 01 TL;DR proposes the same thing ("pooled star orbits the stock Sun"). | The two designs cannot both be built. Resolution in gap 1. |
| C2 | **Distance ceiling** | 02 §4.7: "1e13 m is the absolute ceiling". | 09: ProxyStar at 1–3×10¹³ m, absolute positions ≤ about 10¹⁴ m. | Prior art goes well past both. Kcalbeloh's default puts its star at **2.718×10¹⁴ m** from Kerbol with an explicit `sphereOfInfluence = 2E13` (`Kcalbeloh/GameData/KcalbelohSystem/Configs/Kcalbeloh.cfg:19,42`), and offers `DistanceFactor` 10 and 100 (README "Distance", "271.8 Tm" default). That is evidence it is playable with Kopernicus fixes. It is not a measured jitter budget. 09's figure of "2.06e13 m from `newSun.cfg`" does not match the current Kcalbeloh clone (commit 0c4e3e7, Jan 2026). |
| C3 | **Internal names** | 01 TL;DR and 07 TL;DR: freeze `name`/`transform.name` and `bodyName` per slot. Science and records are then shared per slot. | 03 TL;DR and 09 §6a: give each materialized body a unique internal name derived from its VBID, e.g. `PG_<hash>_<n>`. | The second option needs runtime renames, and 04 shows those break Scatterer (`SingleOrDefault` on name, `GameObject.Find(cb.name+"Ring")`). Resolution in gap 3. |
| C4 | **Small-body black rendering** | 02: a ScaledSpace bug (Kopernicus #813). | 04 §1.4: "editor-scene issue only". | 02 is right. Issue #813 is titled "ScaledSpace bug when object's radius is below approximately 409 meters" and was closed by PR #923 on 2026-10-17. The cause is Unity's matrix inverse failing at a uniform scale of about 6.81e-5. 04 took "in editor" from the code comment at `Kopernicus/src/Kopernicus/Utility.cs:366`. https://github.com/Kopernicus/Kopernicus/issues/813 |
| C5 | **Swap timing** | 01 TL;DR: hand-off in deep space "plausible". 02 §4.3: a 14-step in-flight transaction. | 03 and 09 §6: save, scene load, then re-skin. Never swap in flight. | Use the save/scene-load swap as the main path. Keep in-flight swapping as a fallback only. |
| C6 | **Do scene bodies persist?** | 02 §2b.6: bodies may be re-instantiated from prefabs on each scene change, so the skin must be re-applied at every scene start (UNVERIFIED). | 09 §6 re-skins once in TRACKSTATION and then enters flight. | Evidence favours persistence. See gap 2. |
| C7 | **API docs availability** | 03, 04, 07: "official docs offline, no mirror" (07 Q12 asks whether a mirror exists). | 09 and 10 used the 1.12.4 Doxygen mirror at kspmoddinglibs.github.io/KSPDocsSite. | The mirror works: I fetched `class_flight_integrator`, `class_sun`, `class_game_events` and `class_flight_driver` with HTTP 200. Several UNVERIFIED API names in 03, 04 and 07 can be checked against it. |
| C8 | **Lighting authority** | 06: never re-point `Sun.Instance`; slot 0 is always the star. | 09 §6b: Harmony-patch or replace `Sun.Instance` so it reports the current star. | Kopernicus's actual pattern is a third option. See gap 1. |

---

## 2. Top 5 gaps, researched

### Gap 1. Which body is the root, and how does a non-root star become "the sun"?

**Why it matters.** If the root is re-skinned (02/06), the home system disappears whenever the player is away. That breaks things tied to KSC and the home world (`SpaceCenter`, `pqsToActivate`, `Planetarium.fetch.Home`, CommNet home, Sentinel). 02 Q11 admits the home system might then have to be re-materialized on every KSC scene load. If the root is permanent (09), then lighting, flux and solar panels have to work for a star that is not the root. Several reports flag this as unknown.

**Findings: Kopernicus already does non-root stars, and this is how.**
- **`Sun.Instance` stays the root's component.** At MainMenu, `ApplyStarPatchSun()` replaces the stock `Sun` component with a `KopernicusStar` subclass via `CopyObjectFields`, then `DestroyImmediate`, then `Sun.Instance = star`. `ApplyStarPatches(body)` then clones the Sun and SunFlare GameObjects once for each extra star and sets `star.sun = body` (`Kopernicus/src/Kopernicus/RuntimeUtility/RuntimeUtility.cs:351-403`).
  - `Sun.sun` is a public `CelestialBody` field and `Sun.sunLight` has a setter (mirror `class_sun.html`).
  - `Sun.Instance` itself is **not** re-pointed when the active star changes. Only `SunFlare.Instance = Current.lensFlare` is re-pointed each LateUpdate (`Components/KopernicusStar.cs` around line 420).
- **Active-star switch** (`RuntimeUtility/StarLightSwitcher.cs`, `StarComponent.SetAsActive`):
  1. Set `KopernicusStar.Current`.
  2. Re-point radiators on every loaded vessel: `trackingBody`, `trackingTransformLocal`, `trackingTransformScaled`, then `GetTrackingBodyTransforms()`.
  3. Run `shifter.ApplyAmbient()` and `ApplyPhysics()`.
  4. Set `GalaxyCubeControl.Instance.sunRef` and `sunRef` on every `SkySphereControl`.
  5. Fire `Events.OnRuntimeUtilitySwitchStar`.
- **When the switch runs.** The switcher reselects the home star on each `onLevelWasLoadedGUIReady`. In `Update` it picks the nearest star to the focus point: the active vessel in flight, the planetarium camera in the Tracking Station, the KSC transform in the Space Center.
- **Flux.** `KopernicusStar.SunBodyFlux(ModularFlightIntegrator fi)` works like this (`Components/KopernicusStar.cs:511-562`):
  - It sets `PhysicsGlobals.SolarLuminosityAtHome` and `SolarInsolationAtHome` to the current star's values.
  - It calls `fi.BaseFICalculateSunBodyFlux()`, the stock path, which computes flux for the static `FlightIntegrator.sunBody`.
  - For every other star it raycasts in scaled space with `ModularFlightIntegrator.SunLayerMask` and adds `L/(4π d²)` into `fi.solarFlux`.
  - It rewrites the private `PhysicsGlobals.Instance.solarLuminosity = 4π·HomeBodySMA²·SolarLuminosityAtHome` ("NEVER REMOVE THIS AGAIN!", `CalculatePhysics()` at lines 617-624).
  - `FlightIntegrator.sunBody` exists as a `static CelestialBody` (mirror `class_flight_integrator.html`). Where stock assigns it is still **UNVERIFIED**: there is no source, and the stripped KSPLibs DLLs have no method bodies. Kopernicus's `s.sun != FlightIntegrator.sunBody` filter implies it stays a single stock-chosen body, probably the root.
- **Local time.** Kopernicus overrides `Sun.GetLocalTimeAtPosition` to use `Current.sun` instead of the Planetarium sun (`KopernicusStar.cs:688`).

**Recommendation (resolves C1 and C8).**
- **Topology.** Adopt 09's layout: the home root is permanent, plus a ProxyStar pool. Then port the Kopernicus multi-star behaviour clean-room, because Kopernicus is LGPL-3. Standalone, without MFI, that means:
  - a Harmony postfix on `FlightIntegrator.CalculateSunBodyFlux`, or MFI hooks when MFI is present (06 already covers this);
  - your own solar-panel module;
  - radiator re-pointing;
  - `sunRef` updates;
  - switching the light and flare to the current star;
  - dimming the root light while away (09 §6b, "infinite sunlight").
- **Cost.** Single-sun mods that read `Bodies[0]`/`Planetarium.fetch.Sun` (06 lists EVE, DOE, TUFX, Trajectories, MechJeb and others) will treat Kerbol as the sun while the player is in a foreign system. Accept that and document it. Kopernicus multi-star packs live with the same limitation.
- **Distance.** Kcalbeloh shows 10¹³–10¹⁴ m from the root is workable with Kopernicus's PreciseFloatingOrigin and SinkingBugFix. Our ports of those two fixes are therefore mandatory, not optional.

### Gap 2. Do live CelestialBodies survive scene changes, or must the skin be re-applied every scene?

**Findings.** The live bodies are created once and persist. Every piece of evidence points that way; none is a decompile.
- Kopernicus applies its body mutations once, in `[KSPAddon(KSPAddon.Startup.MainMenu, true)] RuntimeUtility.Start()`. These include star patches and SOI/Hill recompute on `PSystemManager.Instance.localBodies` (`RuntimeUtility.cs:95, 202-227`), and the component is `DontDestroyOnLoad` (line 137). Its per-scene `OnLevelLoaded` re-applies only FlightIntegrator, time-of-day, flag and contract patches (lines 248-254), not body state.
- `KopernicusStar.Awake` calls `DontDestroyOnLoad(this)`. `StarLightSwitcher.Start` collects `StarComponent`s from `localBodies` once and reuses them in every scene.
- KittopiaTech edits bodies live "in any scene from the main menu onwards", and "Applied changes only last until the game closes" (`KittopiaTech/docs/user-guide.md:1-14`). That would be false if scene changes re-instantiated bodies from prefabs.

**Implication.** Re-skinning once, inside the save → scene-change transaction, is enough. 02 §2b.6's "re-apply at every scene start" is not needed for persistence. Some things are rebuilt per scene and must still be refreshed: the FlightIntegrator, the IVA sun, map/`uiNode` objects (07), and Scatterer/EVE scene-start lookups. This is still worth one in-game test: change `Radius` and a PQSMod, go KSC → Tracking Station → Flight, and check the values.

### Gap 3. Name keys: fixed per slot, or unique per virtual body?

**Findings.**
- **Science subject IDs** use `body.name`. Kerbalism parses the stock ID `exp@<body><Situation><Biome>` and matches the token against `body.name` (`Kerbalism/src/Kerbalism/Science/ScienceDB.cs:742-748`). For unknown bodies it builds an `UnknownSubjectData`, so orphan subjects for non-materialized bodies survive in Kerbalism at least. `ScienceUtil.GetExperimentBodyName(string subjectID)` exists (mirror `class_science_util.html`).
- **R&D archive UI** matches by `cb.transform.name` (`Kopernicus/src/Kopernicus/RuntimeUtility/RnDFixer.cs:88,176,293`). Contract weights are keyed by `body.name` (01 §, `RuntimeUtility.cs:969-985`).
- **Kopernicus `NameChanger`** shows what a safe runtime rename touches (`Components/NameChanger.cs:44-62`):
  1. Prime the `FlightGlobals.GetBodyByName` cache with the old name.
  2. Rename `bodyName`.
  3. Remove and re-add the `PSystemManager.OrbitRendererDataCache` entry.
  4. Rename the `PlanetariumCamera.fetch.targets` entry.

  It does **not** rename `transform.name`.

**Recommendation (resolves C3).** Keep `name`/`transform.name` fixed per pool slot, e.g. `PG_Slot07`. This keeps Scatterer, EVE, rings, R&D and ContractWeights stable. Do not rename GameObjects at runtime. Separate science per virtual body in one of two ways:
- **(a)** Accept per-slot sharing in v1 and say so.
- **(b)** Harmony-patch `ResearchAndDevelopment.GetExperimentSubject` so the body token becomes the VBID. The signature is visible in `SCANsat/SCAN_PartModules/SCANexperiment.cs:265`. This breaks mods that parse subject IDs through `body.name`, Kerbalism included, so make it opt-in.

Put user renames only in `bodyDisplayName`, following the NameChanger cache-update steps if `bodyName` must change. 03's "unique internal name set before the save loads" is not achievable with a fixed pool anyway: names would have to change per system, and the system is known only after the save loads (gap 4).

### Gap 4. Lifecycle per save: load, quickload, revert and switching saves (not covered by any report)

**The problem.** The galaxy seed and the current system live in the save. The pool is built at PSystemSpawn, before any save exists. No report covers these cases:
- loading a save from the main menu;
- returning to the main menu and loading a different save or seed;
- F9 quickload of a quicksave made in another system;
- revert to launch or revert to VAB after a hand-off;
- new-game seed selection.

**Findings (mirror docs).**
- **Game-state events** (`class_game_events.html`):
  - `GameEvents.onGameStateLoad` (EventData<ConfigNode>): "Event whilst game is loading with confignode of game".
  - `onGameStatePostLoad`: "after game is loaded".
  - `onGameStateCreated` (EventData<Game>).
  - `onGameNewStart`.
- **`onProtoVesselLoad`:** "Fired when loading a ProtoVessel, before the node is read". This is why Kopernicus can rewrite `REF` there (`RuntimeUtility.cs:143,304-336`).
- **Revert snapshots** are in-memory `GameBackup` objects (`class_flight_driver.html`):
  - `FlightDriver.PostInitState` and `FlightDriver.PreLaunchState`;
  - `CanRevert`, `CanRevertToPostInit`, `CanRevertToPrelaunch`;
  - `RevertToLaunch()` and `RevertToPrelaunch(EditorFacility)`;
  - `StartAndFocusVessel(Game|string, int)`.

**Recommendation.**
- **(i) Vessel index.** Only vessels of the current system (plus the home system) are ever in `flightState`. Everything else lives in our ScenarioModule (03/09). Each saved `REF` is therefore valid for the pool as laid out at save time. The IDENT remap is only needed across `poolVersion` changes.
- **(ii) When to re-skin.** Apply the skin for the save's recorded system on every game load path, before the next scene builds vessels.
  - Read our node straight from the raw ConfigNode in `onGameStateLoad`, rather than waiting for ScenarioModule.OnLoad. Ordering against flightState parsing is **UNVERIFIED**; test it.
  - Also hook quickload and both `RevertTo*` paths.
  - Simplest v1 rule: when a hand-off happens, invalidate the revert states, e.g. a Harmony prefix making `CanRevert` false until the next launch.
- **(iii) Main menu.** On a return to the main menu, reset the pool to the hidden/parked state, because the Kopernicus-style MainMenu addon runs only once.
- **(iv) Seed UI.** Put seed entry in the new-game flow via `onGameNewStart`.

### Gap 5. Is runtime re-skinning of PQS and scaled space actually feasible?

**Findings.**
- KittopiaTech does this live. It adds and removes PQSMods and changes the orbit's `referenceBody` ("Applying a new referenceBody moves the body into orbit around it"), followed by apply hooks `pqs.Rebuild()` → `PQS.RebuildSphere()` and `ScaledVersionLoader.RebuildScaledSpace()` (`KittopiaTech/src/Model/ApplyHooks.cs:232-235`, `docs/user-guide.md`; `Kopernicus/src/Kopernicus/Configuration/PQSLoader.cs:203-206`). Re-parenting and PQS swaps at runtime therefore have working prior art. It runs on top of Kopernicus's loaders, and nobody has published leak or cost figures.
- The scaled mesh must be regenerated by us. `Utility.ComputeScaledSpaceMesh` (`Kopernicus/src/Kopernicus/Utility.cs:574+`) works like this:
  1. Duplicate the Jool reference geosphere (radius 1000 scaled units).
  2. Disable PQSMods not parented to this PQS, plus `PQSMod_OnDemandHandler`; force the private bool on `PQSMod_FlattenArea`.
  3. Call `pqs.StartUpSphere()` and set `isBuildingMaps = true`.
  4. Run each enabled mod's `OnVertexBuildHeight(PQS.VertexBuildData{directionFromCenter, vertHeight=Radius, u, v})` per vertex.
- Below about 409 m radius a different mesh scale is needed (C4; `SCALED_MESH_RESCALE_RADIUS = 600.0`).
- Terrain must be bit-reproducible for landed vessels. Kopernicus warns that changing Terrain Detail "can slightly change terrain altitudes, potentially affecting landed vessels" (`RuntimeUtility.cs:296-297`). So `generatorVersion` changes, or float drift in noise, will bury or drop parked landed vessels. Store the terrain-relevant PQS parameters in the save (05 says this for physics values), and re-ground landed vessels on restore.

---

## 3. Physics quirks the reports don't cover, or cover only partly

1. **On-rails atmospheric deletion.** Packed vessels inside atmosphere above a pressure threshold are deleted. Community reports give about 1 kPa / 0.01 atm, combined with distance from the active vessel (about 22–25 km). These are community observations, not a documented constant (https://bugs.kerbalspaceprogram.com/issues/19341, https://bugs.kerbalspaceprogram.com/issues/2032). This matters in three places:
   - arrival hyperbolas whose periapsis is inside an atmosphere;
   - restoring parked vessels if a slot's atmosphere is ever regenerated thicker;
   - deep-space data vessels re-inserted near bodies.
2. **ProxyStar more massive than the root.** The stock and Kopernicus SOI formula `a·(m/M)^0.4` (`RuntimeUtility.cs:217`) gives SOI > a when m > M: the ProxyStar's SOI would swallow Kerbol. Kopernicus also periodically re-asserts the computed SOI and Hill sphere (`RuntimeUtility.cs:256-287`, when `PrincipiaFriendlySOIComputation` is set). Our explicit SOI must win, and any Kopernicus-style recompute must skip the ProxyStar. 09 notes re-assertion but not the m > M case.
3. **In-system travel time after entry.** With R_entry inside a 2×10¹³ m SOI at about 30 km/s, the coast to the inner system is about 20 years of game time. At the roughly 100,000× rails cap (09), that is about 2 hours of real time. Choose R_entry around 10¹¹–10¹² m, which 02 §4.2 hints at, and make it explicitly a design constant tied to `timeWarpAltitudeLimits`.
4. **`FlightIntegrator.sunBody` is a single static.** Stock thermal and flux code has only one sun (mirror). The stock `CalculateSunBodyFlux` also calls `GetAtmoThermalStats`, whose signature takes a star (`KopernicusStar.cs:459`). Atmospheric temperature offsets for planets in the ProxyStar system will be computed against the wrong star unless the patch recomputes them, as Kopernicus `CalculateFluxAt` does when `sun == GetLocalStar(mainBody)`.
5. **Quickload or revert across a swap** puts vessels on bodies with a different skin. This is an instant teleport or Kraken risk, separate from save bookkeeping (gap 4).
6. **Terrain-detail and generator drift for landed vessels** (gap 5).

---

## 4. Riskiest assumptions in the planned architecture (ranked)

1. **"Re-skin the root as the current star" (02/06)** cannot coexist with a usable KSC. Switch to the permanent root plus ProxyStar with Kopernicus-style multi-star patches (gap 1). The residual risk is the third-party single-sun mods.
2. **"A fixed name per slot is fine"** silently merges science, records and contract history across systems. **"A unique name per body"** breaks visual mods. Either way it is a product decision (gap 3).
3. **Standalone without Kopernicus** means owning ports of these Kopernicus pieces (LGPL; clean-room or LGPL the project):
   - PreciseFloatingOrigin;
   - SinkingBugFix, made pool-aware;
   - the multi-star flux, solar-panel and light switcher;
   - scaled-mesh generation;
   - the IDENT remap;
   - `RnDFixer`-style R&D UI fixes;
   - ContractWeights per body.

   That amounts to Kopernicus's whole `RuntimeUtility` surface, and it is the largest scope risk. Parallax hard-references Kopernicus (06), and generated bodies get no Scatterer or EVE configs unless we generate them.
4. **Re-skinning PQS at runtime** has prior art in Kittopia, but no cost or leak data exists, and it depends on Kopernicus loader internals. 05 notes static PQS caches. Measure it before committing to large pools.
5. **The hand-off transaction** leans on several things that are each UNVERIFIED on 1.12.5:
   - event ordering (`onGameStateLoad` vs flightState vs ScenarioModule);
   - `OrbitDriver.reverse` behaviour;
   - `HoldVesselUnpack` units;
   - protovessel destroy/restore (`persistentId`).

   Build a minimal headless test scenario for it first: one pool slot, one vessel, save → TRACKSTATION → re-skin → `StartAndFocusVessel`.

---

## 5. Critical questions still unanswered (need an in-game test or a decompile)

- Where `FlightIntegrator.sunBody` is assigned, and whether `ModuleDeployableSolarPanel` reads it or `Planetarium.fetch.Sun` (06 Q1–2).
- The order of `onGameStateLoad`, flightState ProtoVessel creation and ScenarioModule `OnLoad` (03 Q2, gap 4).
- The real cost of `RebuildSphere()` and scaled-mesh generation per slot, and whether repeated PQSMod swaps leak (05, 09 Q4).
- Scaled-space float jitter and orbit-line quality at 10¹³–10¹⁴ m without Kopernicus. Kcalbeloh is playable with Kopernicus, but nobody has measured it.
- How stock handles a hidden slot with SOI near 0 inside `PatchedConicSolver`, CommNet and contract generators (02 Q6).
- What CommNet does in foreign systems. The DSN cannot reach 10¹³ m (09 #16), so v1 needs a design rule.

Sources (beyond repo paths cited inline):
- [Kopernicus issue #813](https://github.com/Kopernicus/Kopernicus/issues/813)
- [KSP API mirror: FlightIntegrator](https://kspmoddinglibs.github.io/KSPDocsSite/class_flight_integrator.html), [Sun](https://kspmoddinglibs.github.io/KSPDocsSite/class_sun.html), [GameEvents](https://kspmoddinglibs.github.io/KSPDocsSite/class_game_events.html), [FlightDriver](https://kspmoddinglibs.github.io/KSPDocsSite/class_flight_driver.html), [ScienceUtil](https://kspmoddinglibs.github.io/KSPDocsSite/class_science_util.html)
- [KSP bug #19341](https://bugs.kerbalspaceprogram.com/issues/19341), [KSP feedback #2032](https://bugs.kerbalspaceprogram.com/issues/2032) (on-rails atmospheric deletion; community-reported thresholds)
- Kcalbeloh README and configs: `/tmp/claude-0/research-clones/Kcalbeloh/README.md`, `.../Configs/Kcalbeloh.cfg`
