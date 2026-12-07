# KSP-ProceduralGalaxies: research summary

*This summary covers research reports 01–10 in this folder and the completeness critique that followed them. It is the decision document. The numbered reports hold the evidence. Target: KSP 1.12.5 (Unity 2019.4.18f1, Mono, .NET Framework 4.x API, C#), standalone, with no Kopernicus dependency. Every API name below comes from a report or from the critique, and each one is backed there by a source (see `99-SOURCES.md`). Anything still unconfirmed is marked **UNVERIFIED**.*

---

## 1. Executive summary

**The project is feasible, with one change the research forces on the design.** The root body (Kerbol, `flightGlobalsIndex` 0) and the home system stay permanent. Each foreign system is materialized into a fixed pool of bodies under one re-skinnable **ProxyStar** slot that orbits Kerbol. Re-skinning the root as the current star (reports 02/06) breaks KSC, the CommNet home, Sentinel, `Planetarium.fetch.Home` and the reversed orbit-driver chain, and no mod does it. Kopernicus already runs non-root stars this way, so the lighting and flux work is known: clean-room ports of its star switcher, multi-star flux, solar-panel module, radiator re-pointing and `sunRef` updates (Kopernicus is LGPL-3).

**The galaxy itself is low risk.** It needs:
- a pure-C# generator: SplitMix64/PCG hashing, integer decisions, quantised values, and golden tests on both Mono and CoreCLR;
- coordinates stored as an integer sector plus a double offset;
- a background thread, with a main-thread dispatcher for every Unity call;
- live values from stock `Orbit` getters, or our own Kepler propagator, shown in a virtualized UGUI list.

Distant stars and nebulae are a baked cubemap plus vertex-expanded quads in the galaxy camera, never CelestialBodies.

**The body pool is the hard part.** KSP stores a vessel's body as an index (`ORBIT/REF`), keys science, progress and contracts by name, and caches state at `Start`. Rules:
- Append the pool once, at PSystemSpawn. Never create bodies at runtime. Version the pool layout.
- Freeze `name`, `transform.name` and `bodyName` per slot (`PGSlotNN`). Renames go only to `bodyDisplayName` and our delta layer. Science is shared per slot unless an opt-in `ResearchAndDevelopment.GetExperimentSubject` patch keys it by virtual-body ID (a product decision).
- Swap systems by saving, loading the Tracking Station, re-skinning the pool, then calling `FlightDriver.StartAndFocusVessel`. Never swap in flight.
- Vessels of non-current systems live as ConfigNodes in our ScenarioModule; every ORBIT node gets a body-ID stamp (Kopernicus's IDENT pattern).
- Apply the recorded system's skin on every load path: main-menu load, quickload and revert. Disable revert across a hand-off.
- Store materialized physical and terrain parameters in the save, so terrain never drifts under landed vessels.

**Physics quirks to handle from day one:**
- Colliders more than 1e7 m from the origin break PhysX raycasts. Port SinkingBugFix and make it pool-aware.
- Stock floating-origin resets use floats. Port PreciseFloatingOrigin.
- Stale `inverseRotation` flags.
- `CBUpdate` does not recompute SOI or the Hill sphere.
- If the ProxyStar outweighs Kerbol, its Laplace SOI exceeds its orbit. Set it explicitly.
- Interstellar hyperbolas are numerically garbage in stock `Orbit`. Travellers are data-only and get re-inserted inside the target SOI.
- Keep UT at or below about 1e12 s.
- Clamp dt and hold unpacking after every swap.

Require KSPCommunityFixes and HarmonyKSP. Refuse to load with Kopernicus, Principia or Parallax-Continued.

**Distance.** Kcalbeloh plays at 2.7e14 m with Kopernicus's fixes; nobody has measured jitter. Start the ProxyStar at about 1e13 m (configurable), entry radius 1e11–1e12 m, and measure.

**First milestone (M1, "pool spike"):**
- Create one ProxyStar slot and one planet slot at PSystemSpawn, standalone.
- Re-skin them in the Tracking Station while a vessel is parked and then restored.
- Survive KSC → Tracking Station → Flight, save/load, quickload and uninstall.
- Measure the cost of `RebuildSphere`, log the event order, and run a distance sweep.

Build nothing else on the pool until M1 passes.

**Unknowns left (need ILSpy or in-game tests):**
- where `FlightIntegrator.sunBody` is assigned;
- how `ModuleDeployableSolarPanel` finds its star;
- the order of `onGameStateLoad`, ProtoVessel creation and ScenarioModule `OnLoad`;
- PQS rebuild cost and leaks;
- how hidden near-zero-SOI slots behave in the conic solver, CommNet and contract generators.

---

## 2. Decisions: contradictions resolved

| # | Topic | Conflict | Decision | Basis |
|---|---|---|---|---|
| C1 | Root / topology | 02 and 06 re-skin the root as the current star. 03, 09 and 01 keep the root permanent, with a pooled star orbiting it. | **The root and the home system are permanent.** Foreign systems sit under one ProxyStar slot orbiting the root. Index layout: `0` = Kerbol, `1..H` = home system (never re-skinned), then ProxyStar, planet slots and moon slots, in a fixed and versioned order. | KSC, `pqsToActivate`, `Planetarium.fetch.Home`, CommNet home, Sentinel and the `reverse` chain all assume the home system (01 §7, 02 Q5/§2b.7, 09 §5). Kopernicus runs non-root stars this way (critique gap 1). DOE's `Bodies[0]` = star / `Bodies[1]` = planet assumption still holds (04). |
| C2 | Distance ceiling | 02 says 1e13 m is a hard ceiling. 09 places the ProxyStar at 1–3e13 m, with absolute positions up to about 1e14 m. | **`D_proxy` is a tunable, default 1e13 m.** M1 sweeps 1e12, 1e13 and 1e14 m. Explicit SOI ≤ 0.4·D_proxy. | Kcalbeloh: 2.718e14 m with `sphereOfInfluence = 2E13` (`Kcalbeloh.cfg:20,42`, re-checked). It is playable with Kopernicus fixes, but no jitter budget has been measured. The 02 and 06 float analysis still applies to scaled space and flux raycasts. |
| C3 | Internal names | 01 and 07 freeze names per slot. 03 and 09 want a unique name per virtual body. | **Freeze `name`, `transform.name` and `bodyName` as `PGSlotNN`.** Never rename GameObjects. User and system names go in `bodyDisplayName`/`bodyAdjectiveDisplayName` plus the delta layer. | Unique names would need runtime renames, which break Scatterer (`SingleOrDefault` on the name, `GameObject.Find(cb.name+"Ring")`), EVE, R&D (`RnDFixer` matches `transform.name`) and ContractWeights (04, 07, critique gap 3). The system is only known after the save loads, so "set before the save loads" cannot be done (critique). |
| C3b | Science and records per virtual body | A consequence of C3. | **Phase 1–3:** accept and document science shared per slot. **Phase 4:** an opt-in Harmony patch on `ResearchAndDevelopment.GetExperimentSubject` that puts the VBID into the body token. It is off by default because it breaks mods that parse subject IDs against `body.name`, Kerbalism included. | Kerbalism parses `exp@<body><Situation><Biome>` against `body.name` (`ScienceDB.cs:742-748`). The signature was seen in `SCANsat/SCAN_PartModules/SCANexperiment.cs:265`. |
| C4 | Small bodies rendering black | 02 says it is a ScaledSpace bug. 04 says it is editor-only. | **02 is right.** It is a ScaledSpace bug below about 409 m radius (Kopernicus #813, fixed by PR #923, 2026-10). Minimum scaled radius about 410 m; otherwise use a rescaled mesh or draw a point. | Issue title and thread (critique). 04 read a code comment. |
| C5 | When to swap | 01 suggests a deep-space hand-off in flight. 02 §4.3 gives a 14-step in-flight transaction. 03 and 09 use save → scene load → re-skin. | **The main path is save → scene load → re-skin.** The in-flight swap is a deferred fallback. | PQS re-skin in FLIGHT is UNVERIFIED. The reload path has prior art (Randomized-KSP-Systems, Kerbalism `GotoVessel`). |
| C6 | Do scene bodies persist? | 02 §2b.6: maybe re-instantiated per scene (UNVERIFIED). 09 re-skins once. | **They persist. Re-skin once per transaction.** Refresh only the per-scene objects: FlightIntegrator, IVA sun, map `uiNode`, and Scatterer/EVE scene lookups. M1 verifies this. | Kopernicus mutates bodies once in a `MainMenu, true` addon with `DontDestroyOnLoad`. Kittopia's live edits last "until the game closes" (critique gap 2). |
| C7 | API docs | 03, 04, 06 and 07: official docs are 404 and there is no mirror. 09 and 10 used a mirror. | **Use the KSP 1.12.4 Doxygen mirror** at kspmoddinglibs.github.io/KSPDocsSite as the API reference. 1.12.5 behaviour still needs runtime checks. | The critique fetched several class pages with HTTP 200. |
| C8 | Lighting authority | 06: never re-point `Sun.Instance`; slot 0 is the star. 09: patch or replace `Sun.Instance`. | **Kopernicus pattern.** `Sun.Instance` stays the root's component. Clone the Sun/SunFlare objects once for the ProxyStar slot. Switch an "active star" that drives lights, flare, ambient, `PhysicsGlobals` constants, radiators and `sunRef`. Dim the root's light while away. | `RuntimeUtility.cs:351-403` (re-checked: `Sun.Instance = star` at line 358, clones at 385/396). `StarLightSwitcher.cs`, `KopernicusStar.cs:511-562`. |
| C9 | Flux path | 02 §2b.4 picks the stock single-sun path, which works only if the root is the current star. | **A Harmony postfix on `FlightIntegrator.CalculateSunBodyFlux`,** or MFI `RegisterCalculateSunBodyFluxPost` when MFI is present, adds the active star's `L/(4πd²)` (computed in double precision; raycast only for occlusion). Loop over "stars the base did not count", not Kopernicus's `sunBody` filter. | 06 §3.2, §2 item 5 (the Kopernicus double-count quirk). C1 rules out the root-reskin path. |

---

## 3. Feasibility verdict per feature

| Feature | Verdict | Why | Constraints that shape it |
|---|---|---|---|
| **Seeded galaxy** (galaxy → sectors → systems → bodies from `hash(seed, coords)`) | **Feasible, low risk** | Pure C#, no KSP API. Elite, SpaceEngine and Stellar Forge show the pattern (10). | SplitMix64/xxHash plus PCG. Never `string.GetHashCode` or `System.Random` (Randomized Systems and Infinite Discoveries both had seeding bugs, 08). Integer decisions, quantised floats, `generatorVersion` in the save, golden tests on Windows and Linux under Mono. Generate in real units, then a `KspMapper` applies Squad-like scaling (10). Sector index plus double local offset (02). |
| **Body pool** (fixed placeholders, re-skinned per system, stable `flightGlobalsIndex`) | **Feasible, highest risk** | Kopernicus `Injector` pattern at PSystemSpawn; KittopiaTech live edits and `RebuildSphere`/`RebuildScaledSpace`; Randomized-KSP-Systems did a crude version in 2014. | Never pool the home world, KSC or Kerbol. Never re-skin anyone's `mainBody`. Hide unused slots the Kittopia way (SOI and Hill 0, out of `orbitingBodies`, `Planetarium.Orbits` and targets, inactive). Re-skin order: radius → gravity → thresholds → orbit → `CBUpdate` → SOI/Hill → PQS → scaled mesh → map caches. Version the layout (`poolVersion`). Size from the generated distribution: about 1–2 stars, about 12 planets and about 30 moons (10); 04 suggests ≤ 30–40 for orbit-line and DOE cost. **Gate: M1.** |
| **Threaded LOD loading** | **Feasible for data; partly feasible for assets** | `Thread`, `Task.Run` and Unity Jobs (without Burst) all work in shipping mods (05). | All Unity, KSP and `Orbit` access stays on the main thread. Textures: `GetRawTextureData` filled off-thread, then `Apply` on the main thread. Meshes: `NativeArray` built off-thread, then `SetVertexBufferData` (2019.4 has no `AllocateWritableMeshData`). PQS rebuild is single-threaded stock code, so do it during the loading transition. Every async request carries a `systemGeneration` token. Burst is optional and only for visuals. |
| **Star list with live orbital values** | **Feasible** | MechJeb `VirtualList` and Kittopia `AssetPicker` patterns; stock `Orbit` getters are analytic and cheap (07, 09). | Raw UGUI plus TMP on `dialogCanvas` with a clean-room virtualized ScrollRect (no LayoutGroup, a pool of rows). Updates at 4–10 Hz, change-only text writes, visible rows only. Bodies that are not materialized use our own double Kepler propagator on a worker. Never use `Localizer` or Unity APIs off the main thread. |
| **Clouds → stars LOD** (nebula impostors → GPU point sprites → selectable stars → real bodies) | **Feasible** | DOE, TextureReplacer and Parallax show the hooks (04). | Draw in `ScaledCamera.Instance.galaxyCamera` on layer 18, parented to `GalaxyCubeControl`. Far tier: a baked cubemap (1024² RGBA8, about 33.5 MB). Mid and near tiers: vertex-expanded quads (no geometry shaders, no `PSIZE`, compute optional). CPU angular picking. One shader bundle per platform. Never write cube rotation when Principia is present, nor `maxGalaxyColor` when DOE is present. Distant stars are directions plus magnitudes only. |
| **Favorites / renames** | **Feasible** | A delta layer keyed by address string (10) in our ScenarioModule. | Display names only (C3). Follow the Kopernicus NameChanger cache steps if `bodyName` ever has to change. Principia caches names until restart. Body names must not contain `@`, `_` or the situation substrings (03 quirk 13). Internal names use ASCII letters and digits only (`PGSlotNN`, not the `PG_SlotNN` form that 04 and 07 suggested), because 03 lists `_` as unsafe in science-ID parsing (see Q9). |
| **Interstellar travel** (hand-off between systems) | **Feasible only as a B + C hybrid** | Every travel mod edits the Kepler `Orbit` on rails (09). Option A, continuous flight across real distances, fails on float, UT, the 100 000× warp cap and the infinite root SOI. | One `SystemSwapper` with two front-ends: cruise (exit radius, then a budgeted UT skip) and jump. The traveller is data-only between systems and is re-inserted on a pre-aimed hyperbola inside the target SOI at R_entry ≈ 1e11–1e12 m. Gate: not landed, not in atmosphere, no loaded neighbours, nodes cleared, warp at 1×. CommNet in foreign systems needs a design rule: the DSN cannot reach 1e13 m. |

---

## 4. Target architecture (as decided)

```
FlightGlobals.Bodies (fixed at PSystemSpawn, never reordered or shrunk)
 0      Kerbol            permanent root, Sun.Instance, infinite SOI
 1..H   home system       permanent (Kerbin = 1); KSC, CommNet home, Sentinel
 H+1    PGSlot00         ProxyStar: orbits Kerbol at D_proxy (default 1e13 m),
                          explicit SOI <= 0.4*D_proxy, isStar, own cloned Sun/flare objects
 H+2..  PGSlot01..NN     planet slots (children of ProxyStar)
 ...    PGSlotMM..       moon slots
 [optional] 2nd/3rd star slots for binaries (S-type layout, 06 §3.2)
```

- **Data layer** (pure C#, background thread): galaxy → sector (int64 xyz) → system → body. A VBID such as `G<seed>/S<x.y.z>/<star>/<orbitPath>` addresses each body.
- **Materialization:** the generator produces a `MaterializeSpec`; main-thread application re-skins the slots during the TRACKSTATION transition.
- **Persistence:** one versioned `PGGalaxyScenario` holds:
  - seed and `generatorVersion`;
  - `poolVersion` and the slot→VBID map;
  - the current system;
  - the stored physical and terrain parameters of the materialized system;
  - per-system parked `VESSEL` and `PROGRESS` nodes;
  - traveller state;
  - away crew;
  - the delta layer (favourites and renames).

  `onProtoVesselSave`/`onProtoVesselLoad` stamp and resolve the VBID on every ORBIT node and fail loudly on a miss.
- **Required:** HarmonyKSP, KSPCommunityFixes. **Optional:** ModuleManager, MFI, ToolbarControl, KSPBurst. **Refused:** Kopernicus, Principia, Parallax-Continued. **Warned:** Kerbalism, Scatterer, EVE, Singularity, SCANsat, Strategia.
- **Licence:** MIT with clean-room code, or LGPL-3 if Kopernicus code is adapted. Never copy GPL code (HyperEdit, KEC, Scatterer, Randomized Systems). Never ship ARR, ND or NC assets (08).

---

## 5. Physics-quirks cheat sheet

| # | Quirk | Threshold / trigger | Symptom | Mitigation | Src |
|---|---|---|---|---|---|
| 1 | Unity `float` transforms | More than about 1e4–1e5 m from the floating origin (1 m step at 1e7 m, 65 km at 1e12 m) | Jitter, wrong positions | Use `CelestialBody.position`, `Vessel.GetWorldPos3D()` and `CoMD`; never `transform.position` for distant objects | 02 Q1 |
| 2 | Far-collider "sinking bug" | Any enabled collider beyond 1e7 m from the origin (near 100 % at 1e15 m) | Wheels and legs fall through, drills miss, solar occlusion is wrong | Port SinkingBugFix (disable at 1.1e7 m, re-enable at 1e7 m). Rebuild its cache after every re-skin. Parked slots have no enabled colliders. | 01 §7.1, 02 Q6 |
| 3 | Stock float origin reset | `PSystemSetup.Set*`, `FlightDriver.Start` | Garbled KSC; 50–250 km origin error | Port PreciseFloatingOrigin (double `FloatingOrigin.SetOffset`) | 02 Q1 |
| 4 | Terrain shader offset accumulates | After a teleport or origin jump | Terrain shading drift | `FloatingOrigin.ResetTerrainShaderOffset()` | 02 Q2 |
| 5 | Krakensbane frame velocity | Engage logic UNVERIFIED (`MaxVSqr` starts at `double.MaxValue`) | Wrong world velocity | World velocity = `rb_velocityD + Krakensbane.GetFrameVelocity()`. Call `ResetVelocityFrame(true)` after direct writes. Prefer on-rails orbit edits. | 02 Q3 |
| 6 | Stale `inverseRotation` | `inverseRotThresholdAltitude` (class default 15 km; Kerbin 100 km per SD templates) | Frame flip; landed vessels destroyed | Set `inverseRotation = false` on all pool bodies before a re-skin. Set the threshold explicitly. Swap only in the inertial frame. Use PRE's 0.9 safety margin. | 02 Q4, 01 §7.3 |
| 7 | Stale protovessel rotation (KSPCF #166) | Unloaded vessel after an SOI change or inverse-rotation engage | Wrong orientation on load | Store our own inertial rotation for parked vessels | 02 Q4 |
| 8 | `CBUpdate()` skips SOI and Hill | Any re-skin or re-orbit | Wrong encounters and patching | Set them explicitly: `a·(m/M)^0.4`, floored at `max(·, 2R, R+40 km)`. Hill sphere computed by us. | 02 Q12, 09 §11 |
| 9 | Laplace SOI when m > M | ProxyStar heavier than Kerbol | SOI > a, so the ProxyStar SOI swallows Kerbol | Explicit SOI ≤ 0.4·D_proxy. Exclude the ProxyStar from any SOI recompute and re-assert after loads. | critique §3.2 |
| 10 | Changing μ under vessels | Re-skinning a body some vessel uses as `mainBody` | Stale `period`/`meanMotion`, teleport | Never re-skin a body with attached vessels; park them first | 01 §7.7 |
| 11 | `ORBIT/REF` is an index | Any re-skin or reorder of a slot | Vessels move to the new body; landed ones are buried or dropped | VBID stamp, parking in the ScenarioModule, `poolVersion`, append-only slots | 03 §4.1, 02 §2b.11 |
| 12 | Newton SOI solver bug (1.8+) | Encounters more than one orbit ahead | Missed or flickering encounters | Require KSPCF (`_SolveSOI_BSP`). Flicker may also come from MOID (#320). | 02 Q7 |
| 13 | Degenerate hyperbolas | e ≳ 1e6, M ≳ 1e9 (interstellar speeds) | NaN or garbage in the 8-iteration Kepler solve | The traveller is data-only. Spawn it inside the target SOI on a pre-aimed hyperbola and re-epoch at the swap. | 02 Q7, 09 §7 |
| 14 | Near-zero velocity orbits | `UpdateFromStateVectors` with v ≈ 0 | NaN orbit | Clamp the minimum arrival speed | 09 §6, §11 |
| 15 | Warping through SOIs or bodies | High rails warp; at 1e7× a frame is about 2e5 s | Missed SOI or collision | KSPCF TimeWarpBodyCollision. Allow high rates only beyond R_exit. | 02 Q7, 09 §7 |
| 16 | Orbit shift on entering warp under load | HIGH warp entry with a long frame | Orbit jumps | KSPCF TimeWarpOrbitShift | 02 Q7 |
| 17 | Warp array mismatch | Adding warp levels | Exceptions | Resize `warpRates` and every `timeWarpAltitudeLimits` together. Generate per-body limits that double per level. | 02 Q9 |
| 18 | `resetTimeWarpLimits()` NRE | Called when `TimeWarp.fetch` is null (outside flight) | Exception that aborts the re-skin | try/catch, as HyperEdit does; recompute in flight | 02 Q9 |
| 19 | Scene-load / swap kraken | The first frames after a load or swap | Exploding joints | `Time.maximumDeltaTime = 0.02` for about 50 frames (KSPCF FlightSceneLoadKraken). `HoldVesselUnpack(≥60)` (unit disputed), plus `IgnoreGForces`/`IgnoreSpeed`. | 02 Q5, Q9, §2b.9 |
| 20 | Packed-part rotation drift | `GoOnRails` | Permanent deformation | KSPCF PackedPartsRotation | 02 Q5 |
| 21 | UT precision | UT ≥ 1e15 s gives a 0.125 s step, larger than the 0.02 s physics step | Physics stepping breaks | Keep UT ≤ about 1e12 s. Budget the UT skips of interstellar cruise. | 09 §7 |
| 22 | Scaled-space float | 1e13 m real ≈ 768 km step; 1 ly unusable | Jitter; orbit-line and map clipping; occlusion raycasts fail | Distant stars are impostors. Compute flux analytically in double; use raycasts only as yes/no occlusion. Recompute `PlanetariumCamera.fetch.maxDistance` (cast to float) on each swap. | 02 Q10, 06 §4.3, 07 |
| 23 | Tiny scaled bodies render black | Radius below about 409 m (scale about 6.8e-5) | Black body | Minimum radius about 410 m, a rescaled mesh (Kopernicus `SCALED_MESH_RESCALE_RADIUS = 600`), or draw as a point | critique C4 |
| 24 | Zero luminosity | Writing 0 to `SolarLuminosityAtHome` | Division by zero or NaN in MFI and panels | Floor at 1e-13 | 06 §4.2 |
| 25 | `solarLuminosity` reference distance | The private `PhysicsGlobals.solarLuminosity = 4π·d_ref²·SolarLuminosityAtHome` | Wrong flux scaling | Constant d_ref = 13,599,840,256 m. Re-write it on every switch and every scene load. | 06 §3.1 |
| 26 | Single static `FlightIntegrator.sunBody` | Vessel in the ProxyStar system | Flux, heating and atmosphere thermal stats computed against Kerbol | Postfix that adds the active star's flux; recompute atmosphere thermal offsets against the local star. Where stock assigns `sunBody`: UNVERIFIED. | critique §3.4, 06 |
| 27 | On-rails atmospheric deletion | Packed vessel in atmosphere above about 1 kPa (0.01 atm) and about 22–25 km from the active vessel (community figures, not a documented constant) | Vessel deleted | Arrival periapsis outside the atmosphere. Never restore a parked vessel into a thicker regenerated atmosphere. Gate swaps. | critique §3.1 |
| 28 | Terrain drift under landed vessels | `generatorVersion` change, float drift in noise, Terrain Detail setting | Vessel buried or dropped | Store terrain-relevant PQS parameters in the save. Re-ground on restore. | critique gap 5, 03 §4.1 |
| 29 | Period convention | Kopernicus uses M+m; stock uses the reference-body mass only | Phase drift against stock `Orbit` | Use the stock convention in the data layer | 01 §7.5, 02 Q7 |
| 30 | Retrograde tidal lock | Inclination > 90° | Wrong rotation direction (`rotationPeriod = orbit.period` is always positive) | Patch or avoid retrograde tidally locked bodies | 01 §7.4 |
| 31 | Default physics material | Non-ocean bodies | Wrong friction and bounce | Copy Kerbin's `PQSMod_QuadMeshColliders.physicsMaterial` | 01 §7.6 |
| 32 | Atmosphere curves | `atmosphereUsePressureCurve` defaults false; the curve must reach 0 at `atmosphereDepth`. Temperature does not follow stellar flux. | Drag or heating spikes, a wrong edge | Generate the pressure and temperature curves (`atmosphereTemperatureSunMultCurve` and related fields) for each planet | 10 §11, 06 §4.11 |
| 33 | Other mods mutate globals | PRE rewrites `FloatingOrigin.threshold` and `VesselRanges` | Our cached defaults are wrong | Read the live values; never fight over them | 02 §2b.2 |
| 34 | Quickload or revert across a swap | F9 or Revert after a hand-off | Vessels land on a differently skinned body: teleport or kraken | Re-apply the recorded system's skin on every load path. Make `CanRevert` false after a hand-off until the next launch. | critique gap 4 |
| 35 | Stale async completions | A worker finishing after the slot was reused | Wrong data applied to a slot | `systemGeneration` / requestId tokens; drop mismatches | 05 §8.7 |

---

## 6. Risk register

Likelihood and impact are rated H/M/L.

| # | Risk | L | I | Mitigation | Owner phase |
|---|---|---|---|---|---|
| R1 | Re-skinning PQS and scaled space at runtime leaks memory or is too slow (seconds per slot), or stock caches stay stale. Kittopia's prior art sits on Kopernicus loaders; there is no cost data. | M | H | Measure in M1 (time and memory over 20 swap cycles). Keep PQSMod stacks small, with one custom pure-math PQSMod. Rely on KSPCF's PQS fixes. Fall back to a fixed set of slot "archetypes" if rebuild is too slow. | M1 |
| R2 | Save corruption through `REF` indices (pool layout change, vessel left on a re-skinned slot, uninstall) | M | H | `poolVersion` plus append-only slots, VBID stamps, loud failures, a "return home before uninstall" tool, refusal on mismatch | M1, P4 |
| R3 | Event ordering unknown (`onGameStateLoad`, flightState ProtoVessels, ScenarioModule `OnLoad`), so the skin is applied too late | M | H | Read our node from the raw ConfigNode in `onGameStateLoad`. Log the ordering in M1. Fallback: a Harmony postfix on the `Game(ConfigNode)` constructor (seen in KSPCF). | M1 |
| R4 | The size of the Kopernicus `RuntimeUtility` surface we must port (PreciseFloatingOrigin, SinkingBugFix, multi-star flux/panels/switcher, scaled-mesh generation, IDENT remap, RnDFixer, ContractWeights) | H | M | Treat it as the main scope item. Clean-room from documented behaviour. Order the ports by what M1 and M2 need. | M1–P4 |
| R5 | Lighting, flux and solar panels wrong in foreign systems (single `sunBody`; panel internals unknown) | M | H | Decompile-check `sunBody` and `ModuleDeployableSolarPanel`. Own panel module (always present, does nothing with one star), flux postfix, radiator re-pointing, root light dimmed. | M2 |
| R6 | Float precision at D_proxy (scaled jitter, orbit lines, occlusion) | M | M | D_proxy is configurable. Sweep 1e12, 1e13 and 1e14 m in M2. Analytic double flux. Recompute `maxDistance`. | M2 |
| R7 | Science, progress and contract history merged across systems (frozen slot names) | H | M | Document it in v1. Opt-in `GetExperimentSubject` patch. Park PROGRESS nodes per system. Contracts only for the home system and the current system. | P4 |
| R8 | Third-party single-sun mods (EVE, DOE, TUFX, Trajectories, MechJeb, Kerbalism) treat Kerbol as the sun while away | H | L–M | Accept and document it, as Kopernicus multi-star packs do. Publish an `onStarSwitched` event. A Kerbalism `*LightShifter*` hook is possible (UNVERIFIED). | P7 |
| R9 | Visual mods (Scatterer, EVE) keep configs bound to frozen slot names, or break on re-parenting | H | M | Ship no configs for slots in v1. Document procedural bodies as "no Scatterer/EVE". Later, generate configs or add re-init hooks. | P7 |
| R10 | Hidden slots (SOI near 0, inactive) crash or confuse `PatchedConicSolver`, CommNet, contract generators, Sentinel or DOE | M | M | Kittopia hide recipe, children first. Exclude slots from Sentinel. Test every scene with parked slots in M1. | M1 |
| R11 | `persistentId` reassignment or crew status problems when restoring parked vessels | M | M | Keep `pid` and `persistentId` and verify them after restore. Track away crew. Test with KAC and Alarm Clock. | P4 |
| R12 | Generator non-determinism across OS or JIT (libm, FMA), or regeneration drift | M | H | Integer decisions, quantisation, no transcendentals in gameplay paths, materialized values stored in the save, golden CI on Mono for Windows and Linux | P0 |
| R13 | Interstellar UX: long coasts (an R_entry too far gives about 20 game years and about 2 h real time at 100 000×), multi-year UT skips break background mods | M | M | R_entry 1e11–1e12 m as a design constant tied to `timeWarpAltitudeLimits`. Budgeted skips. An API event for UT jumps. | P4 |
| R14 | CommNet unreachable in foreign systems | H | M | A v1 design rule, for example auto-connect or relay beacons. Pool slots carry no `CommNetHome`. Respect CommNet subclassing mods. | P4 |
| R15 | Licence contamination (LGPL Kopernicus, GPL HyperEdit/KEC/Scatterer) | L | H | Clean-room policy, a provenance note in each port's header, an early licence decision (MIT, or LGPL-3) | P0 |
| R16 | Performance: GC stutter from per-frame allocations, sky over budget | M | M | Bulk data unmanaged, no LINQ in hot paths, UI at ≤10 Hz, sky ≤ 1 ms GPU / 0.3 ms CPU, debug overlay | P5–P6 |
| R17 | KSPCF behaviour changes saves (`SceneLoadSpeedBoost` reuses the node object; FewerSaves removes autosaves) | M | M | Never mutate the `onGameStateSave` node without `CreateCopy()`. Call `GamePersistence.SaveGame` ourselves at hand-off. | M1 |

---

## 7. Critic findings incorporated

| Critique item | Where it landed |
|---|---|
| C1–C8 contradictions | §2 decisions (C1, C2, C3, C3b, C4, C5, C6, C7, C8, plus C9 for flux) |
| Gap 1: non-root star as "the sun" | §2 C1/C8/C9, R5, phase M2. Kopernicus mechanism: `ApplyStarPatchSun`/`ApplyStarPatches`, `StarLightSwitcher` → `SetAsActive`, `SunBodyFlux`, private `solarLuminosity` rewrite, `GetLocalTimeAtPosition` override. |
| Gap 2: scene-body persistence | §2 C6; an M1 exit criterion |
| Gap 3: name keys | §2 C3/C3b; NameChanger cache steps for any `bodyName` change |
| Gap 4: per-save lifecycle (load, quickload, revert, switching saves, new game) | §4 persistence, cheat-sheet #34, R3, M1 and P4 tasks: apply the skin on `onGameStateLoad`; disable `CanRevert` after a hand-off; reset the pool to parked on return to the main menu; seed entry through `onGameNewStart` |
| Gap 5: runtime PQS and scaled re-skin | R1; scaled mesh from `OnVertexBuildHeight` over a reference geosphere; the <409 m rescale; terrain parameters stored for landed vessels (#28) |
| §3 extra quirks (atmospheric deletion, m > M SOI, travel time, single `sunBody`, revert, terrain drift) | Cheat-sheet #9, #26, #27, #28, #34; R13 |
| §4 riskiest assumptions | R1, R4, R7, R8, R9 |
| §5 unanswered questions | §9 open questions |

---

## 8. Recommended phased roadmap

### P0: Foundations (parallel with M1, no KSP risk)
- Repo layout: `ProceduralGalaxies.Core` (net48 + net8.0, no Unity) and `ProceduralGalaxies` (net48, KSPBuildTools 1.1.1, HarmonyKSP, targeted Publicizer).
- CI on the KSPLibs 1.12.5 zip, with `KSPBT_ManagedPath` set explicitly on Linux. Tests under both CoreCLR and Mono.
- Determinism contract: hash, PRNG, quantisation, `generatorVersion`, golden tests.
- Data model: galaxy, sector, system, body, VBID. Delta-layer schema. Licence decision.
- **Exit:** golden-seed tests pass on Windows and Linux under Mono; the plugin builds in CI without KSP.

### M1: Pool spike (first milestone; de-risks the hardest part)
**Goal:** prove that a pooled body can be created standalone, re-skinned and hidden without breaking saves.
1. At `[KSPAddon(PSystemSpawn, true)]` `Awake`, append **one ProxyStar slot and one planet slot** (a cloned stock template) to `PSystemManager.Instance.systemPrefab`, with explicit indices after the stock bodies. Renumber in `OnPSystemReady`. No Kopernicus installed.
2. Minimal ports: far-collider disabler (with `Rebuild()`), precise floating origin, `inverseRotation` clearing, explicit SOI/Hill, copy of Kerbin's physics material.
3. A `PGGalaxyScenario` with `poolVersion`, the slot map and VBID stamping through `onProtoVesselSave`/`onProtoVesselLoad`.
4. The **swap transaction**, headless and driven by a debug button:
   1. Put a vessel in orbit of the planet slot.
   2. `GamePersistence.SaveGame`.
   3. `HighLogic.LoadScene(TRACKSTATION)`.
   4. Park the vessel into the scenario.
   5. Re-skin both slots: radius, mass/GM, orbit, one PQSMod parameter, `RebuildSphere()`, regenerated scaled mesh, map caches, `maxDistance`.
   6. Re-skin back.
   7. Restore the vessel with `new ProtoVessel(node, game).Load(flightState)`.
   8. `FlightDriver.StartAndFocusVessel`.
5. Lifecycle paths: load from the main menu; return to the main menu and load another save; F9 across a swap; revert blocked after a swap; a stock save loaded with the mod installed and then without it.
6. Instrumentation: log the order of `onGameStateLoad`, ProtoVessel creation, ScenarioModule `OnLoad` and `onLevelWasLoadedGUIReady`. Time `RebuildSphere` and scaled-mesh generation and record memory over 20 cycles (KSPCF "Planetary system loaded in" line at pool sizes 2, 30 and 60). Check whether `FlightIntegrator.sunBody` and `ModuleDeployableSolarPanel` read `Planetarium.fetch.Sun` (ILSpy on the local `Assembly-CSharp.dll`).
7. Hidden-slot soak: every scene, map view, Tracking Station, a contract offer, an asteroid spawn, CommNet, with the slots parked.

**Exit criteria:**
- Indices are unchanged across sessions.
- Re-skinned values survive KSC → TS → Flight.
- The parked vessel returns with the same `pid`/`persistentId`, orbit and landed position (also test a landed vessel).
- No NRE or exception spam in `KSP.log`.
- No memory growth over 20 swaps beyond an agreed bound.
- A save made without the mod still loads with it, and one made with the mod fails safely without it.
- All event-order and cost numbers are recorded.

**Kill or pivot signals:**
- `RebuildSphere` leaks, or takes more than a few seconds per slot → archetype slots with only parameter tweaks.
- Re-skin does not survive scenes → re-apply on every scene start (02 §2b.6).
- Event order makes it impossible to apply the skin before ProtoVessel creation → `Game(ConfigNode)` postfix.

### M2: ProxyStar physics and lighting
- Cloned Sun/SunFlare for the ProxyStar, active-star switcher, root light dimmed, `PhysicsGlobals` constants (d_ref, floor 1e-13), `sunRef` updates, radiator re-pointing, flux postfix (MFI hook when present), own solar-panel module, local-star atmosphere thermal stats, `GetLocalTimeAtPosition`.
- **Distance sweep** of D_proxy at 1e12, 1e13 and 1e14 m: scaled jitter, orbit lines, flux, landing (sinking fix), KSC return.
- **Exit:** a vessel in the ProxyStar system gets correct EC and heating, with no Kerbol light. D_proxy chosen with measured numbers.

### P3: Generator and materialization
- Real-unit astro generator (10): Kroupa IMF, Eker 2018, Raghavan multiplicity, planets and moons with Hill/SOI clamps, atmospheres.
- `KspMapper` with a ScaleProfile and a validation pass (radius, gravity, SOI fit, atmosphere below SOI, warp limits, `inverseRotThresholdAltitude`).
- Custom pure-math PQSMod; scaled mesh and textures via jobs plus main-thread apply; materialized values stored in the save.
- Full pool sized from the distribution; hide unused slots.
- **Exit:** 100 random systems materialize and validate; landed vessels survive a save/load round-trip on generated terrain.

### P4: Persistence and interstellar travel
- `SystemSwapper` with the cruise (B) and jump (C) front-ends.
- Data-only traveller; R_entry 1e11–1e12 m; pre-aimed hyperbola; re-epoching; budgeted UT.
- Parked vessels per system, away crew, PROGRESS parking, contract restriction, alarms.
- Opt-in science keying, CommNet design rule, uninstall tool.
- **Exit:** home → A → B → home with vessels left in each system, a crewed lander, quickload and revert, and a career save.

### P5: Rendering LOD and galaxy map
- Galaxy-camera tiers: baked cubemap, mid quads, near selectable stars with CPU angular picking.
- Cross-fade on hand-off.
- Separate galaxy-map mode with its own camera and double camera-relative coordinates.
- Per-platform shader bundles.
- **Exit:** within the sky budget on DX11, OpenGL and Metal (`isSupported` checked).

### P6: UI
- Virtualized UGUI star and body list, live values at 4–10 Hz, favourites as a filter or sort key, rename dialog (PopupDialog), delta layer.
- Toolbar or ToolbarControl.
- **Exit:** 10⁴ rows scroll smoothly with live values and no GC spikes.

### P7: Compatibility and release
- Runtime refusal and CKAN `conflicts` for Kopernicus, Principia and Parallax-Continued.
- Warnings for Kerbalism, Scatterer, EVE and SCANsat.
- `onStarSwitched` and `onSystemChanged` events.
- Test matrix with KSPCF, Trajectories, MechJeb, DOE and TUFX.
- `.version`, netkan, SpaceDock.

---

## 9. Open questions still requiring a decompile or an in-game test

| # | Question | Needed for |
|---|---|---|
| Q1 | Where is `FlightIntegrator.sunBody` assigned, and is it captured at `Start`? Do `ModuleDeployableSolarPanel` and radiators read it or `Planetarium.fetch.Sun`? What is the panel's distance scaling? | M1 (check), M2 |
| Q2 | The order of `onGameStateLoad`, flightState ProtoVessel creation and ScenarioModule `OnLoad`. Does `onProtoVesselLoad` fire for `new ProtoVessel(node, game)`? | M1 |
| Q3 | The cost of `PQS.RebuildSphere()` and scaled-mesh generation per slot, and whether repeated PQSMod swaps leak (quads, coroutines, static caches) | M1 |
| Q4 | Do scene CelestialBodies keep their runtime edits across scene changes? | M1 |
| Q5 | How `PatchedConicSolver`, CommNet, contract generators and Sentinel behave with hidden slots with near-zero SOI | M1 |
| Q6 | Scaled-space and orbit-line quality at 1e12–1e14 m without Kopernicus. Is ScaledSpace re-centred on `originTarget`? | M2 |
| Q7 | `CelestialBody.Awake`/`Start` derived fields that need manual recompute. Is there a safe re-init path? | M1 |
| Q8 | The unit of `HoldVesselUnpack`; the Krakensbane engage condition; the semantics of `OrbitDriver.reverse` in flight | M1/P4 |
| Q9 | What keys stock science subject IDs (`name` or `bodyName`)? Confirm that the `PGSlotNN` form (no `_`, `@` or situation substrings) round-trips through subject-ID parsing in stock and Kerbalism. | M1 |
| Q10 | Whether ProgressTracking drops `Progress/<unknown>` nodes; crew-log XP for missing bodies; how the roster treats `Assigned` crew whose vessel is not in flightState | P4 |
| Q11 | CommNet in foreign systems: is the occluder radius cached? Which design rule? | P4 |
| Q12 | Incremental GC enabled? Mono JIT FMA behaviour for double math (golden test) | P0 |

---

## 10. Report index

| # | Report | Main contribution |
|---|---|---|
| 01 | `01-body-creation.md` | PSystemSpawn injection, cloning templates, re-skin order, parking, costs |
| 02 | `02-physics-quirks.md` | Precision tables, catalogue of quirks Q1–Q16, KSPCF fixes, swap checklist |
| 03 | `03-persistence.md` | How saves refer to bodies, the IDENT/VBID pattern, the virtual vessel store |
| 04 | `04-rendering.md` | Camera stack, galaxy-camera sky tiers, shaders and platforms, visual-mod compatibility |
| 05 | `05-threading-generation.md` | Threads and jobs, GC, determinism, PQS and texture generation at runtime |
| 06 | `06-stars-lighting.md` | Single-sun assumptions, the Kopernicus multi-star design, flux and panels, star physics |
| 07 | `07-mapview-ui.md` | Map and Tracking Station model, galaxy-map mode, virtualized lists, name keys |
| 08 | `08-toolchain-prior-art.md` | KSPBuildTools and CI, BCL limits, prior-art post-mortems, licences |
| 09 | `09-interstellar-handoff.md` | Travel options A/B/C, the ProxyStar layout, the swap sequence, UT precision |
| 10 | `10-astro-generation.md` | Galaxy and stellar models, planet and moon generation, KSP constraints, naming |
| 11 | `11-m2-lights-and-active-star.md` | M2: the `Sun` singleton, lights, flare, ambient, active-star switching |
| 12 | `12-m2-flux-and-heat.md` | M2: `sunBody`, solar flux, luminosity, thermal stats |
| 13 | `13-m2-solar-panels.md` | M2: panel tracking, output formula, Breaking Ground panels |
| 14 | `14-m2-home-side-effects.md` | M2: where pool bodies leak into home-system code (progress, contracts, Sentinel) |
| 15 | `15-p3-terrain.md` | P3: how PQS runs mods, our own deterministic PQSMod, materials, oceans, biomes, colliders, cost |
| 16 | `16-p3-templates.md` | P3: clone templates per kind, scaled shaders and textures, gas giants, AFG values, star clones |
| 17 | `17-p3-pool-size.md` | P3: generated-system statistics, the 40-slot layout, cost, save compatibility |
| 18 | `18-p5-sky-cameras.md` | P5: camera stack per scene, the stock sky cube, getting our sky in, orientation, Core's sky data, mod interactions |
| 19 | `19-p5-galaxy-map.md` | P5: hosting a galaxy-map mode, map-scale rendering and coordinates, picking, the P4 hand-off |
| 20 | `20-p5-planet-visuals.md` | P5: terrain donor materials, lava glow, rings, scatter, the Unity 2019.4 shader toolchain |
| 99 | `99-SOURCES.md` | Deduplicated sources by topic |
