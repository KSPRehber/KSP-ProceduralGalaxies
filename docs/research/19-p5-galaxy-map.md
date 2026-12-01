# P5 research: the galaxy map mode

> Written for P5 (2026-12-01) from an ILSpy decompile of KSP 1.12.5 `Assembly-CSharp.dll`. Line references such as `acs/MapView.cs:1298` point into that decompile, which is not in the repo; regenerate it with `ilspycmd -p -o acs <KSP>/KSP_x64_Data/Managed/Assembly-CSharp.dll`. Companion reports: research 18 (the sky in flight: camera stack, skybox, sky tiers) and research 20 (planet visuals and the shader toolchain). This report covers only the galaxy map.

KSP 1.12.5 (Unity 2019.4.18f1). Read-only research, 2026-12-01.

## Sources and method

- **Decompiled stock code.** `acs/X.cs:N` means `acs/X.cs`, line N in the raw ILSpy file. The raw files contain
  ILSpy noise blocks (`while (true) { switch (N) { case 0: continue; } break; }`); line numbers count them.
- **The project** on branch `p5-plan` (same commit as `p3-plan`, `52dfb98`).
  - Core paths are under `src/ProceduralGalaxies.Core/`; plugin paths under `src/ProceduralGalaxies/`.
  - The unmerged branch `origin/feature/system-tab` was read with `git show` and `git diff --stat` only.
  - Specs: `docs/ui/ui-design.md` (cited `ui-design.md:N`) and `docs/ui/galaxy-ui-mockup.html` (`mockup:N`).
- **Measurements.**
  - Core MapData and DeepSky tests were run (`dotnet test --filter MapData|DeepSky`, net8.0 build rolled forward
    to .NET 10, i9-13900KF), with build output in a scratch folder. 44 tests passed.
  - Mono is about 2.1–2.2× slower than CoreCLR for this kind of maths (`docs/p3-plan.md:237`, `:298`). Mono
    figures below are CoreCLR × 2.2.
- **Star counts** come from a short script that evaluates the `SectorGenerator.ExpectedStarCountQ16` formula with
  `GalaxyParameters.Default`. It ignores the arms; they scale local density by 0.44–1.44 (§3.1).
- **Mod behaviour** is taken from research 07, which cites Principia, Trajectories, SCANsat and others. No mod code
  was read or copied for this report.

---

## 1. Summary

**Findings**

1. **Stock map view is a camera swap plus a lock plus events.**
   - `MapView.enterMapView` activates `PlanetariumCamera` and disables the `ScaledCamera` script.
   - `CameraManager.SetCameraMap` disables and deactivates the `FlightCamera`.
   - Map view then takes one big lock, `"MapView"` = `ControlTypes.MAPVIEW`, and fires `OnMapEntered`, which about
     ten stock UI classes listen to.
   - Exit reverses it. The lock is dropped one second later, when the transition ends (`acs/MapView.cs:1298-1431`,
     `:1455-1587`; `acs/CameraManager.cs:393-488`).
   - We can do the same with our own camera without touching any of this.
2. **The Tracking Station is map view in "constant mode".**
   - `MapView.ConstantMode` makes `EnterMapView` and `ExitMapView` return at once (`acs/MapView.cs:1218-1227`,
     `:1279-1288`).
   - `SpaceTracking.Start` enables the `PlanetariumCamera` (`acs/KSP.UI.Screens/SpaceTracking.cs:137-141`).
   - Its buttons lock themselves whenever `TRACKINGSTATION_UI` is locked (`:2137-2169`).
3. **Stock cameras obey locks.** No stock camera needs disabling to stop it reacting to input:
   - `PlanetariumCamera` zoom and orbit: `CAMERACONTROLS` (`acs/PlanetariumCamera.cs:522`);
   - its click focus: `MAP_UI` (`:414`);
   - `FlightCamera`: `CAMERACONTROLS` and `CAMERAMODES` (`acs/FlightCamera.cs:965`, `:1186`);
   - the KSC camera: `CAMERACONTROLS` (`acs/SpaceCenterCamera2.cs:245`).
4. **Escape works differently in each scene.**
   - In flight the pause menu respects the `PAUSE` lock (`acs/PauseMenu.cs:305`).
   - At the Space Center it does not. `UISpaceCenter.Update` reads Escape directly and opens the pause menu unless
     `KSC_UI` is locked (`acs/KSP.UI.Screens/UISpaceCenter.cs:217-334`, `:460-475`).
   - So the navigator's `PAUSE` lock does not stop Escape opening the KSC pause menu as well. This is a small
     existing bug, and the map must also hold `KSC_UI`.
5. **Stock UI is drawn by one orthographic `uiCamera`.**
   - The canvases are main, app, action, screen message, dialog, tooltip and others (`acs/KSP.UI/UIMasterController.cs:29-49`, `:284-303`).
   - Map-view icons live on `mainCanvas` (`acs/KSP.UI.Screens.Mapview/MapViewCanvasUtil.cs:45-66`).
   - The navigator has its own ScreenSpaceOverlay canvas at sortingOrder 100 (`UI/NavigatorController.cs:225-230`),
     so it always draws above every stock canvas.
6. **The galaxy is far beyond anything stock can draw.**
   - At 100 % density it has about 8.7e10 stars in 2.76e6 sector columns, about 218 sector layers thick at the home
     radius.
   - A home sector holds about 1 065 stars, a sector at 8 448 ly about 9 300, and a core sector about 25 000.
   - At the default "Resolve stars within 256 ly", the focus sphere holds 2.6e5 stars at home, 2.3e6 at 8 448 ly and
     4.8e6 at the core. A fixed resolve radius does not work: it must be budgeted by star count.
7. **Core already has most of the map's data path.** It has LOD tiers with hysteresis, cloud aggregation, photometry,
   the brightest-N star query, colours, sprite mapping, constellations, deep-sky objects, search and jump parsing,
   favourites and the travel planner.
   - Measured under CoreCLR:
     - a 512-sector cloud cell aggregates in 0.31 ms;
     - generating star photometry costs 3.6 µs per star cold (about 8 µs under Mono);
     - a warm re-query costs 21 ms for 27 sectors.
   - What is missing:
     - a picker that works for a moving 3D camera;
     - field-only deep-sky generation;
     - public per-sector photometry;
     - a byte-bounded cache;
     - the galaxy disc image;
     - Kerbol's own place in the galaxy.
8. **The plugin has no renderer, camera, map host or shared selection yet.**
   - Each panel keeps its own private selection.
   - `DetailPane.cs:280-281` still lists "Show on map", "Set as travel destination" and "View system" as not built.
   - The system-tab branch adds `SystemPanel.Preview(Vbid)`, which is the "show this star's system" entry point
     the map needs.

**Recommendations**

1. **Host the map as our own overlay mode** (option D in §2.8), in the Space Center, the Tracking Station and
   flight:
   - a uniquely named camera that clears to an opaque colour, at a depth just below `uiCamera`;
   - its own lock, `"PG_GalaxyMap"`;
   - the world cameras behind it suspended and restored;
   - stock map view left first (`MapView.ExitMapView()`), as `ui-design.md:392` already says.

   Build it in the Tracking Station first, then flight, then the Space Center.
2. **Do not draw into the stock map or the Tracking Station view.** Do not inject MapObjects. Research 07 §2
   rejects this, and the decompile adds more reasons (§2.8).
3. **Coordinates.**
   - The camera's position is a `GalaxyPosition`: an integer sector plus a double offset.
   - Each frame, every draw batch gets a float translation computed in double from the camera.
   - One render unit is 1 ly. This stays precise below 1 px for views down to about 0.01 ly across (§3.3).
4. **Four tiers** (§3.4):
   - a baked top-down galaxy image with the bulge and globular clusters;
   - aggregated cloud cells;
   - static per-sector star meshes faded by apparent magnitude in the shader;
   - labels and markers in uGUI.

   Resolve stars within a radius chosen by an expected-star budget (about 250 k), not a fixed 256 ly.
5. **Use a 3D orbit camera** that starts top-down: right-drag orbits as in the stock map, left-drag pans, the wheel
   zooms about the cursor in log steps, and a double-click flies to a star. The spec's layer stepper becomes the
   focus height. This answers `ui-design.md:453` (open question 1), subject to the owner (§7).
6. **Hand P4 a star VBID.**
   - Add a plugin navigation service that holds the selection, focus and destination, with events.
   - Store the destination in `GalaxyScenario`.
   - The Travel tab builds a `TripStar` from the materialized spec on a worker and calls `TripPlanner.Plan`.
7. **Threads.**
   - Every generation, aggregation, query and pick runs on one map worker.
   - The main thread only uploads meshes and textures (at most about 2 ms per frame), records the command buffer,
     and moves at most 64 labels.

---

## 2. Hosting a full-screen map mode (question 1)

### 2.1 How stock map view enters and exits (flight)

| Step | Enter (`enterMapView`, `acs/MapView.cs:1298-1431`) | Exit (`exitMapView`, `:1455-1587`) |
|---|---|---|
| Guards | `EnterMapView` returns when `ConstantMode` (TS) or a mission forbids it (`:1218-1241`); `CanUseMap` (`:1300-1314`) | `ExitMapView` returns when `ConstantMode` (`:1279-1288`) |
| Planetarium camera | `MapCamera.Activate(false)`: parent to its pivot, `enabled = true` (`:1318`; `acs/PlanetariumCamera.cs:1278-1300`) | `MapCamera.Deactivate()`: parent to ScaledSpace, `enabled = false`, rect reset (`:1459`; `acs/PlanetariumCamera.cs:1302-1310`) |
| Extra cameras | Vectrosity "Canvas Camera " (layer 31, `:582-590`) and the two "MapFX Camera 88/89" (layer 24, depths 88 and 89, `:511-512`, `:593-600`) on (`:1319-1320`) | off (`:1477-1479`); layer 31 removed from the planetarium mask (`:1478`) |
| Scaled camera | `ScaledCamera.Instance.enabled = false` (the follow script, not the Camera) (`:1321`) | `enabled = true` (`:1480`, `:1487`) |
| Flight camera | `CameraManager.SetCameraMap()`: IVA off, `FlightCamera.fetch.DisableCamera(false)`, `gameObject.SetActive(false)`, event `OnCameraChange(Map)` (`:1323`; `acs/CameraManager.cs:440-487`); then `mainCamera.enabled = false` (`:1397`) | `mainCamera.enabled = true` (`:1481`); `CameraManager.PreviousCameraMode()` → `SetCameraFlight` (`SetActive(true)`, `EnableCamera`, `acs/CameraManager.cs:354-357`) (`:1535`) |
| Serialized lists | `scriptsToDisable[i].enabled = false` (`:1325-1327`); after the 1 s transition, every `uiCameras[i]` off (`:1433-1438`) | scripts on (`:1488-1491`); `uiCameras` on (`:1536-1539`) |
| Orbits | every renderer `REDRAW_AND_RECALCULATE` (`:1336-1381`) | `OFF` (`:1518`) |
| Lock | `SetControlLock(ControlTypes.MAPVIEW, "MapView")` (`:1390`) | removed in `endExitMapTransition`, 1 s later (`:1584-1587`); also in `OnDestroy` (`:990`) |
| Events | `MapIsEnabled = true`, `GameEvents.OnMapEntered`, `MapView.OnEnterMapView` (`:1398-1401`) | `MapIsEnabled = false`, `OnMapExited` (`:1457-1458`), `OnExitMapView` (`:1552`) |

- **Listeners.** `OnMapEntered` is heard by at least ten stock classes, among them `FlightUIModeController`,
  `NavBallToggle`, `MapViewPanelTransition`, `AltitudeTumbler`, `ActionGroupsPanel`, `CommNetUI.Show` and `MapNode`
  (`grep OnMapEntered.Add`). Firing it from our mode would rearrange the flight UI.
- **Which camera counts as current.** While `MapIsEnabled` is set, `CameraManager.GetCurrentCamera()` returns
  `PlanetariumCamera.Camera` (`acs/CameraManager.cs:1076-1096`). Mods that use it for raycasts follow this flag.
- **The `MAPVIEW` mask** (`acs/ControlTypes.cs:75`), decoded, is `0x0847F7FFFFFE31BF`.
  - It includes `PITCH`, `ROLL`, `YAW`, `THROTTLE`, `STAGING`, `SAS` and `CAMERAMODES`.
  - It leaves `TIMEWARP`, `QUICKSAVE`, `QUICKLOAD`, `PAUSE`, `MISC`, `VESSEL_SWITCHING`, `TARGETING` and the
    manoeuvre-node bits free.
  - Flight input checks these bits one by one (`acs/FlightInputHandler.cs:1213`, `:1493`).
  - Whether stock map view really ignores steering and throttle keys is **UNVERIFIED** (probe 4).
- **Unknown serialized contents.** What `uiCameras` and `scriptsToDisable` hold is set in the scene, not in code:
  **UNVERIFIED** (probe 1).

### 2.2 How the Tracking Station sets up

- **Start-up.** `MapView.Start` in `ConstantMode` (`acs/MapView.cs:416-471`):
  - sets `updateMap` and `MapIsEnabled`;
  - fires `OnMapEntered`;
  - turns on the vector camera;
  - targets the home body;
  - draws every orbit.

  `EnterMapView` and `ExitMapView` then do nothing for the rest of the scene.
- **`SpaceTracking.Start`** (`acs/KSP.UI.Screens/SpaceTracking.cs:137-191`):
  - finds the `PlanetariumCamera` and sets `enabled = true`;
  - loads `persistent` itself and builds the vessel list;
  - wires the Leave, Fly, Delete, Recover and Track buttons;
  - shows the time-warp widget (`:217`).
- **UI lock.** `onInputLocksModified` locks the five buttons while `TRACKINGSTATION_UI` is locked (`:2137-2169`).
  Stock does this itself with `TRACKINGSTATION_ALL` in the new-game tutorial (`acs/ScenarioNewGameIntro.cs:451`)
  and with `KSC_ALL | TRACKINGSTATION_UI` behind the recovery dialog (`acs/KSP.UI.Screens/MissionRecoveryDialog.cs:192`).
- **No Escape handler.** No Tracking Station code reads Escape (grep of `KeyCode.Escape` and `GameSettings.PAUSE`);
  only the Leave button exits. **UNVERIFIED** in game (probe 9).
- **Consequence.** In the Tracking Station the map has nothing to leave. It covers the planetarium view, locks the
  sidebar buttons and suspends the cameras.

### 2.3 Suspending and restoring cameras

| Camera | Who owns `enabled` | Safe way to suspend | Restore |
|---|---|---|---|
| Flight `Camera 00`/`01` (`FlightCamera.cameras`) | `CameraManager` mode switches (`acs/CameraManager.cs:354-355`, `:468-469`) | `FlightCamera.fetch.DisableCamera(false)` keeps the audio listener (`acs/FlightCamera.cs:2305-2338`); or `camera.enabled = false` on each | `EnableCamera()` (`:2244-2278`), only if we disabled it |
| `Camera ScaledSpace` (`ScaledCamera.Instance.cam`) | nobody in stock toggles the Camera; map view toggles the follow script only | `cam.enabled = false` | `cam.enabled = true` |
| Galaxy camera (`ScaledCamera.Instance.galaxyCamera`) | nobody in stock | `enabled = false` | `enabled = true` |
| `PlanetariumCamera.Camera` | probably the same Camera as `Camera ScaledSpace`: both scripts take `GetComponent<Camera>()` and map view swaps one script for the other on it (`acs/ScaledCamera.cs:16-20`, `acs/PlanetariumCamera.cs:136-158`). **UNVERIFIED** (probe 1) | as above | as above |
| MapFX 88/89 and "Canvas Camera " | `MapView` | only matter in the Tracking Station; `enabled = false` | `enabled = true` |
| IVA / internal cameras | `CameraManager` | leave IVA first with `CameraManager.Instance.SetCameraFlight()` (`:307-375`) | stay in flight view on close |

**Rule.**
1. On entry, record every enabled camera whose depth is below ours, other than `UIMasterController.uiCamera` and
   cameras with a `targetTexture`.
2. Disable those cameras.
3. In `LateUpdate`, disable any of them that something re-enabled, and log it.
4. On exit, re-enable only the cameras we disabled.

This also covers cameras that other mods add, which is **UNVERIFIED** against Scatterer, EVE and TUFX (P7).

**What the locks prevent.** With `CAMERAMODES`, `MAP_TOGGLE` and `VESSEL_SWITCHING` locked, nothing in stock should
switch cameras while the map is open:
- `CameraManager.Update` returns early (`acs/CameraManager.cs:90`);
- the M key is ignored (`acs/MapView.cs:649`).

Scene changes destroy the map anyway.

**Disabling the `PlanetariumCamera` script is not needed.** Its input is lock-gated, so this answers research 07
open question 8.

**Fallback.** If suspension proves fragile, leave the world cameras running. Our camera draws over them, at the cost
of their GPU time (probe 3 measures it).

### 2.4 Input locks

`InputLockManager` keeps a dictionary of lock id → mask. The effective mask is their OR. `IsUnlocked(t)` is
`(mask & t) == 0` (`acs/InputLockManager.cs:37-74`, `:166-169`). Key bindings check their own mask but accept
`ignoreInputLock: true` (`acs/KeyBinding.cs:418-444`, `acs/InputBinding.cs:141-144`). The map can therefore lock
stock and still read the player's zoom keys.

| Bit | Stops | Map needs it |
|---|---|---|
| `CAMERACONTROLS` | planetarium, flight and KSC camera zoom/orbit (`acs/PlanetariumCamera.cs:522`, `acs/FlightCamera.cs:1186`, `acs/SpaceCenterCamera2.cs:245`) | yes |
| `CAMERAMODES` | V / camera-mode switch (`acs/CameraManager.cs:90`) | yes; otherwise V re-enables the flight camera |
| `MAP_UI` | stock map double-click focus (`acs/PlanetariumCamera.cs:414-505`) | yes |
| `MAP_TOGGLE` | M key (`acs/MapView.cs:649`) | yes |
| `TARGETING`, `VESSEL_SWITCHING` | stock targeting, `[`/`]` | yes |
| `ALL_SHIP_CONTROLS` (`acs/ControlTypes.cs:79`) | steering, throttle, staging, SAS, RCS, action groups, EVA keys | yes, for parity with map view (§2.1) |
| `PAUSE` | flight pause menu (`acs/PauseMenu.cs:305`) | yes; Escape is ours |
| `KSC_UI`, `KSC_FACILITIES` | KSC pause menu via Escape (`acs/KSP.UI.Screens/UISpaceCenter.cs:460-475`), building clicks (`acs/SpaceCenterBuilding.cs:593`) | yes at the Space Center. Do not use `KSC_ALL`: it includes `TIMEWARP` (`acs/ControlTypes.cs:91`) |
| `TRACKINGSTATION_UI` | Fly/Delete/Recover/Track/Leave buttons | yes in the Tracking Station |
| `TIMEWARP`, `QUICKSAVE`, `QUICKLOAD` | — | no: leave warp working as in map view. Quickload simply ends the map (§2.9) |

`ui-design.md:409` proposes `MAP_UI | CAMERACONTROLS` only. That is not enough:
- V would bring the flight camera back;
- M would open stock map view under us;
- Escape would pause the game;
- at the Space Center, buildings would still take clicks.

Keep the hover lock `"PG_Navigator"` (`UI/NavigatorController.cs:114-118`) as it is. The map lock is separate and
lasts as long as the mode.

### 2.5 Escape, per scene

| Scene | Stock handler | What the map must do |
|---|---|---|
| Flight | `PauseMenu.Update`: PAUSE key up, unless `PAUSE` is locked (`acs/PauseMenu.cs:253-305`) | hold `PAUSE`; close topmost (window → panel → map) |
| Space Center | `UISpaceCenter.Update` reads `KeyCode.Escape` directly. It returns if a PopupDialog is open, else closes an open facility, else calls `QuitToMenu`, which returns only if `KSC_UI` is locked (`acs/KSP.UI.Screens/UISpaceCenter.cs:217-334`, `:460-475`) | hold `KSC_UI` while the map, or the navigator, is open |
| Tracking Station | none found | handle Escape ourselves |

The navigator holds only `PAUSE` while open (`UI/NavigatorController.cs:588-603`). At the Space Center, Escape with
the pointer off the panel both closes the panel and opens the pause menu. The decompile shows this; **UNVERIFIED** in
game (probe 9).

### 2.6 UI canvas layering

- **Stock.** `UIMasterController` owns nine canvases (`mainCanvas`, `appCanvas`, `actionCanvas`,
  `screenMessageCanvas`, `dialogCanvas`, `tooltipCanvas`, `tweeningCanvas`, `dragDropCanvas`, `debugCanvas`) plus
  `uiCamera` and `vectorCamera` (`acs/KSP.UI/UIMasterController.cs:29-51`).
  - `uiCamera` is orthographic and sized to the screen (`:284-303`), so the stock canvases are very likely
    ScreenSpaceCamera canvases drawn by it.
  - Their sort orders are set in the scene and not visible in code. **UNVERIFIED** (probe 2).
- **F2.** `onHideUI` disables `uiCamera` and the canvases (`:190-215`). The galaxy map is not UI, so it stays visible
  with F2: screenshots of the map work.
- **Map-view icons** are on `mainCanvas` through `uiCamera` (`acs/KSP.UI.Screens.Mapview/MapViewCanvasUtil.cs:20-66`).
  This is why hosting inside map view would leave stock icons drawn over the galaxy.
- **The navigator** is a ScreenSpaceOverlay canvas at sortingOrder 100 (`UI/NavigatorController.cs:225-230`).
  Overlay canvases draw after every camera, so the navigator and its `MapHud` sit above both the map and all stock
  UI.

**Recommended stack** (bottom to top):
1. world cameras (suspended);
2. **map camera** (depth = `uiCamera.depth − 1`, read at runtime);
3. stock UI through `uiCamera`: flight HUD, Tracking Station sidebar, app launcher, dialogs, screen messages;
4. navigator overlay with `MapHud`, labels and markers, then panel, windows and toasts.

This matches stock map view, which keeps the time-warp widget and launcher usable. Stock dialogs, such as the flight
results dialog, stay visible.

Open point: labels on the overlay canvas draw over stock UI, for example over the navball. To put them under stock
UI, they would need a ScreenSpaceCamera canvas bound to the map camera. That is **UNVERIFIED** (probe 2) and marked
`UI-VERIFY` when built.

### 2.7 What keeps running underneath

| Scene | Keeps running | Visible over the map | Map's lock stops |
|---|---|---|---|
| Flight | physics, SAS/autopilot, resources, CommNet, time warp, audio (the flight camera's listener stays) | flight HUD through `uiCamera` (UNVERIFIED which parts, probe 2) | ship keys, camera keys, M, V, targeting, pause |
| Flight map view | as flight, after we call `MapView.ExitMapView()` (1 s transition, lock removed at its end, `acs/MapView.cs:1584-1587`) | as flight | as flight |
| Tracking Station | on-rails propagation, time warp | sidebar list and buttons (buttons locked), launcher | camera, map clicks, buttons |
| Space Center | KSC scene logic, time warp | KSC UI, launcher | buildings, KSC pause, camera |

Stock map view does not pause the game, so the galaxy map should not by default either. An optional "Pause while the
galaxy map is open" can call `FlightDriver.SetPause(true, false)` (`acs/FlightDriver.cs:971`). This is an owner
choice (§7).

### 2.8 Options compared

| Option | For | Against | Verdict |
|---|---|---|---|
| A. Draw in stock map / Tracking Station (planetarium camera, scaled space, MapObjects) | stock controls and icons | Float scaled space: 1e5 ly is about 1.6e17 scaled units (07 §2). `maxDistance` is a float, 150 000 by default (`acs/PlanetariumCamera.cs:39`), clamped on every zoom (`:671`). Targets must be MapObjects, which other mods assume are bodies, vessels or nodes (07 §1.2) | rejected |
| B. Sub-mode of flight map view (keep `MapIsEnabled`, swap the planetarium camera for ours) | flight UI already in map state | MapNodes on `mainCanvas`, Vectrosity and MapFX cameras, CommNet map UI and orbit lines all draw over us (§2.1, §2.6). The M key fights us. `GetCurrentCamera` points at the hidden camera. No map view at the Space Center | rejected |
| C. Tracking Station only | Simplest: no physics, no active vessel. The swap already passes through the Tracking Station | No access in flight, where travel starts (`ui-design.md:386-393`) | first build step only |
| D. Own overlay mode: own camera, own lock, world cameras suspended | Works in every scene. Independent of map internals. Full control of input and precision | We own suspend/restore, Escape per scene, and leaving map view | **recommended** |
| D′. D rendered into a RenderTexture shown by a RawImage (07 §2 option 3) | Map inside a window; layering by canvas | One extra full-screen blit; mouse coordinates remapped | later, for the narrow layout's map strip (`ui-design.md:358-362`) |

### 2.9 Lifecycle of the recommended mode

**Enter**
1. Refuse when the scene is not SPACECENTER, TRACKSTATION or FLIGHT, when a swap is busy
   (`SwapTransaction.Busy`), or when the game is paused.
2. In flight:
   - if `MapView.MapIsEnabled`, call `MapView.ExitMapView()` and remember it;
   - if the camera mode is IVA or Internal, call `CameraManager.Instance.SetCameraFlight()`.
3. `InputLockManager.SetControlLock(mask, "PG_GalaxyMap")` with the scene's mask from §2.4.
4. Enable the map camera:
   - name it `"PG Galaxy Map Camera"`; never `Camera 00`, `Camera 01` or `Camera ScaledSpace` (07 §1.7);
   - depth `uiCamera.depth − 1`;
   - `clearFlags = SolidColor` with a near-black background;
   - `cullingMask = 0`;
   - `allowHDR` and `allowMSAA` off;
   - draws through a `CommandBuffer` (§3.10).
5. Suspend the world cameras (§2.3). Show `MapHud`. Open the navigator on the Galaxy tab.

**Exit** (button, Escape, toolbar, or a second press of the hotkey)
1. Restore the cameras we disabled.
2. Remove `"PG_GalaxyMap"`.
3. Hide `MapHud`.
4. If we left stock map view, call `MapView.EnterMapView()`.

**Forced cleanup.** Run the same steps without the map-view return on:
- `onGameSceneLoadRequested` (F9, Leave, vessel recovery, the swap);
- `OnDestroy`.

Like stock `MapView.OnDestroy` (`acs/MapView.cs:990`), never leave the lock behind.

---

## 3. Rendering the galaxy at map scale (question 2)

### 3.1 What Core generates

- **Disc.** Exponential in radius and height (`Generation/SectorGenerator.cs:29-61`), with the defaults from
  `Generation/GalaxyParameters.cs:34-47`:
  - sector 64 ly;
  - scale length 8 500 ly, scale height 1 000 ly;
  - central density 0.096 stars/ly³;
  - stars out to 60 000 ly and up to 16 scale heights;
  - per-sector cap 200 000;
  - 4 arms.
- **Integer counts.** Counts are integer Q16; the actual count is the expected count ±25 % with stochastic rounding
  (`:63-79`).
- **Arms.** Four logarithmic arms with a 12.5° pitch, starting at 9 000 ly and fading in over 3 000 ly.
  - The density factor is `1 + A(g − ḡ)` with σ = 0.35 rad. That gives ḡ = 0.559, so arm density runs from 0.44× to
    1.44× of the ring average (`Generation/SpiralArms.cs:51-66`).
  - The bulge is 4 500 ly. The arms do not change the total.
- **Regions.** `RegionMap.Classify` names the core, arms with inner, middle and outer reaches, rifts, halo
  north/south (above 3 scale heights), the outer rim and the void, with names drawn from the seed
  (`Generation/RegionMap.cs:52-90`). These give the map its breadcrumb and region labels.
- **Stars.** A star is an integer record: VBID, position in milli-ly, mass and spectral class
  (`Model/StarRecord.cs`). Positions are fixed at generation. `Browse/GalacticOrbit.cs` adds galactic rotation for
  readouts only. Draw at the generated positions.
- **Totals at 100 % density.** About 8.7e10 stars and 2.76e6 sector columns. At the home radius (sector 420.0.0,
  26 880 ly; `UI/GalaxyContext.cs:36`) sectors hold at least one expected star up to |z| ≈ 7 000 ly, which is 218
  layers. 63 % of the stars lie within ±1 000 ly of the plane. The new-game density setting (10–100 %) scales every
  count below linearly.

### 3.2 Stars and sectors per view

The view is 16:9 and top-down at the focus, at 100 % density, arms ignored. "Column" counts every star under the
screen, at all heights.

| View width | Home (26 880 ly) | Inner (8 448 ly) | Core (2 000 ly) | Tier |
|---|---|---|---|---|
| 120 000 ly | 8.2e10 stars, ~4e4 per pixel | same | same | galaxy image |
| 16 000 ly | 1.3e9 (35 000 sector columns) | 1.1e10 | 1.6e10 | galaxy → clouds |
| 2 048 ly | 1.9e7 (576 columns), 9 per px | 1.7e8 | 3.6e8 | clouds |
| 400 ly | 7.3e5 (22 columns), 0.35 per px | 6.4e6 | 1.4e7 | clouds + resolved stars |
| 64 ly | 1.9e4 in the column; 4 300 within 64 ly | 1.6e5; 3.8e4 | 3.5e5; 8.1e4 | stars |
| 8 ly | ~9 within 8 ly | 76 | 162 | stars + labels |

| Resolve radius | Home | Inner | Core | Sectors (about) |
|---|---|---|---|---|
| 256 ly (default `LodSettings`) | 2.6e5 | 2.3e6 | 4.8e6 | 380 |
| 128 ly | 3.4e4 | 3.0e5 | 6.3e5 | 65 |
| 64 ly | 4 300 | 3.8e4 | 8.1e4 | 14 |

At about 8 µs per star under Mono, the default radius costs about 2 s of one worker at home, 18 s at 8 448 ly and
38 s at the core. **Resolve by budget:**
1. Grow the radius around the focus, nearest sectors first.
2. Stop when the expected count (`ExpectedStarCountQ16`, cheap) reaches about 250 k.
3. Clamp the radius to 32–256 ly and to the view (`k × view width`).

The radius then comes out at 256 ly at home, about 128 ly at 8 448 ly and about 100 ly at the core.

### 3.3 Coordinates: a floating origin for the map

- **Camera state.** The camera holds a focus `GalaxyPosition` (sector `long` plus double offset;
  `Model/GalaxyPosition.cs`), heading, pitch, and log10 of the view width. Positions never collapse into one big
  double (`Model/SectorCoord.cs:6-10`).
- **Unity side.** The Unity camera sits at the origin with only a rotation. Every batch (a chunk of sectors, a cell,
  the galaxy image) gets `translation = (float)camera.DeltaTo(batchOrigin)` in ly, computed each frame in double.
- **Vertex positions** are floats relative to the batch's corner sector (0–256 ly in a 4³ chunk).
- **Precision.**
  - A float at 256 ly resolves 1.5e-5 ly (about 1 AU).
  - At a 1 ly view on 1 920 px (5e-4 ly per pixel) the error is under 0.05 px.
  - At 0.01 ly views it is still under 0.6 px.
  - Below that, for an in-map view of a system at AU scale, batches need per-star origins.
  - The galaxy image's translation reaches 120 000 ly; its float error is about 0.01 ly, invisible at the widths
    where it is drawn.
- **Clipping and depth.** Near = 1e-3 × the camera distance, far = 1e3 × the camera distance, capped at 3e5 ly.
  The sprites and clouds are additive with no depth test, so depth precision does not matter. Probe 10 checks jitter.

### 3.4 Level-of-detail tiers

| Tier | When | Source (Core) | Drawn as | Draw calls |
|---|---|---|---|---|
| Galaxy | view ≥ ~8 000 ly; fades out below | New: a baked top-down density image of the disc. It evaluates the density formula with `SpiralArms` per pixel: 1024² is about 1e6 samples, roughly 0.5 s on a worker once per save. Colour comes from the disc and halo population averages (`MapData/CloudAggregator.cs:139-200`). Add the bulge sprite and `DeepSkyGenerator.GlobularClusters` (about 150) | One textured quad in the plane plus 3–5 fainter slices at ±500 and ±1 000 ly for thickness when tilted. A bulge billboard. A globular billboard mesh | 3–7 |
| Cloud | `LodTier.Cloud`: within "Draw as clouds beyond" (default 2 048 ly) and view ≤ 2 048 ly × (1 + h) | `CloudAggregator` per `CloudGrid` cell: expected count, luminosity, M_V, colour, dominant region (`MapData/CloudAggregator.cs:11-38`). Use 8-sector cells (512 ly, about 400 candidates) far out and 2-sector cells (128 ly) near the focus | Soft billboards, one mesh per cell size, at most about 4 000 quads | 2 |
| Stars | `LodTier.Stars`: inside the budgeted resolve radius and view ≤ 400 ly (`MapData/LodSelector.cs:21-32`) | Sector photometry: emitting stars, brightest first, packed colours (`MapData/VisibleStars.cs:316-394`) | Static meshes per 4³-sector chunk: 4 vertices per star with local position, corner, colour and absolute M_V. The shader computes apparent magnitude from the camera distance and maps it to size and alpha like `SpriteMapping` (`MapData/SpriteMapping.cs:21-63`) | ≤ ~32 |
| Current system | `LodTier.CurrentSystem` at view ≤ 0.05 ly | `StarSystemData` | Out of scope for P5. Show the System tab instead (§5.2) | — |
| Deep sky | cloud and star tiers | §3.6 | Billboards; additive for light, alpha-blended for dark nebulae | 2–3 |
| Labels and markers | always | navigator state, delta layer | uGUI on the navigator canvas: pooled TMP labels (≤ 64) and SDF sprites from `UI/Framework/Sprites.cs` | 1–3 batches |

- **Cross-fades.** A cell that resolves into stars keeps its cloud and fades it out as the stars fade in, as
  `ui-design.md:372` describes. The hysteresis in `LodSelector` (15 %) prevents flicker at the edges.
- **No per-frame CPU work for sprites.** Brightness and size are computed in the shader from the camera distance.
  A camera move costs nothing on the CPU until the set of resolved sectors changes.

### 3.5 Picking

- **Why not `AngularPicker`.** It indexes directions from one fixed origin (`MapData/AngularPicker.cs:27-33`). It
  suits the sky, where the origin is the current system. On the map, every pan and orbit moves the camera, so it
  would have to be rebuilt: 34 ms for 20 k stars under CoreCLR, about 75 ms under Mono.
- **Use screen-space picking against a double camera snapshot.**
  1. Project the bounding boxes of the resolved sectors.
  2. Keep the sectors within 8 px of the cursor (`ui-design.md:373`; the mockup uses 9 px at `mockup:1478`).
  3. Test their stars brute force. A home sector has about 1 000 stars, so a pick costs well under 1 ms, even on
     the main thread.
  4. Pick the brightest star in the radius, with ties going to the nearest, as `AngularPicker` does.
- **Hover** runs the same test at 10 Hz.
- **Guard** every click with `EventSystem.current.IsPointerOverGameObject()` and the navigator's
  `PointerOverSidebar` (`ui-design.md:373`). `PointerOverSidebar` is private today (`UI/NavigatorController.cs:962-987`).

### 3.6 Deep-sky objects

| Kind | Source | Cost | Map tier |
|---|---|---|---|
| Globular clusters (120–180) | `DeepSkyGenerator.GlobularClusters`, built in the constructor (`DeepSky/DeepSkyGenerator.cs:109-125`) | once | all tiers |
| Emission, reflection, dark nebulae, open clusters | `AddField`: expected count, region and one `Draw` per kind; no stars generated (`:192-260`) | microseconds per sector | cloud tier, within about 2 048 ly of the focus. About 10 per kind per 17³ sectors near the Sun (`docs/celestial-objects.md`), so a few hundred per kind |
| Planetary nebulae, supernova remnants | `AddHostLinked`: generates every star and evolves those above 0.9 M☉ (`:142-190`) | like photometry | star tier only, in resolved sectors |

- **Missing API.** `Generate(sector)` always runs `AddHostLinked` (`:131-139`), so there is no cheap field-only
  call. Add a public field-only call.
  - Also add a host-linked pass that shares the star loop with the photometry build, so a resolved sector evolves
    its stars once.
  - Neither changes generated output, so `GeneratorVersion` stays.
- **Rendering.** Objects can reach 200 ly beyond their sector (`:97-98`), so a query needs that margin. Dark nebulae
  need alpha blending. Stock ships `Legacy Shaders/Particles/Alpha Blended` and `.../Additive` (`Shader.Find` in
  `acs/ParticleConfigFX.cs:63` and elsewhere).

### 3.7 Constellations

- **Inputs.** `ConstellationMap.Build(sky, seed)` takes a visible-star list from one viewpoint, normally home, and
  returns about 75–80 figures. Each figure is a list of star VBIDs with line pairs (`MapData/Constellations.cs:29-55`,
  `:89-146`).
- **Who builds it.** The sky renderer of research 18 builds it. The map reuses it.
- **Drawing.**
  - Look up each figure star's position with `SectorGenerator.GenerateStar`, which is cheap.
  - Draw the lines in 3D. Label the figure at its centroid.
  - Seen from home the figures look as in the sky. Elsewhere they stretch, which is the point made in
    `docs/celestial-objects.md`.
- **Toggle.** Add a HUD toggle, off by default beyond about 1 000 ly from home. The data cost is negligible.

### 3.8 Shaders and drawing path

- **Command buffer.** Draw everything with one `CommandBuffer` on the map camera (`CameraEvent.AfterForwardAlpha`
  or `BeforeImageEffects`), with `cullingMask = 0`.
  - No free layer is needed: research 07 §1.7 found only layers 6 and 7 possibly free, **UNVERIFIED**.
  - The map's meshes never render in other cameras.
  - The command buffer is re-recorded when the camera moves: about 50 draws, well under 0.3 ms.
- **Shaders.**
  - The star sprites need a vertex-expanded billboard shader, because DX11 has no `PSIZE` (research 04). That comes
    from research 20's per-platform bundle pipeline.
  - The galaxy image, clouds and nebulae can use the stock `Legacy Shaders/Particles/Additive` and
    `.../Alpha Blended` until then.
  - For probes before the bundle exists, CPU-built camera-facing quads for ≤ 20 k stars with the stock additive
    shader are enough to test hosting and picking.
- **Meshes.** Use 32-bit indices (`Mesh.indexFormat = UInt32`) for 64 k-star chunks. Call `UploadMeshData(true)` to
  free the CPU copy.

---

## 4. What already exists (question 3)

| Component | Gives the map | Missing for the map |
|---|---|---|
| `MapData/LodSelector`, `CloudGrid` | Tier per cell with hysteresis; cell and sector geometry; layer queries (`CellsWithinLayer`) | `CandidateCells` enumerates the whole cloud radius: at 1-sector cells that is about 230 k cells. A star-tier candidate set limited to the resolve radius, and a resolve budget by star count. Run it on the worker (it is single-threaded and stateful) |
| `MapData/CloudAggregator` | Per-cell count, light, colour, region; 0.31 ms per 8³ cell; thread-safe cache of 65 536 | A galaxy-wide density image for the far tier |
| `MapData/VisibleStars` (`VisibleStarQuery`, `SectorPhotometry`) | Per-sector photometry sorted brightest first; brightest-N query; LRU cache; async. Measured cold 878 ms and warm 21 ms for 27 sectors and 242 k stars | `SectorPhotometry` is `internal` (`:316`), but a static-mesh renderer needs its arrays. The cache is bounded by sector count (512 by default), not bytes: at 24 B per star a 512-sector cache is 12 MB at home and about 300 MB at the core |
| `Photometry`, `StarEstimate`, `StarColor`, `SpriteMapping` | M_V, colour, size and alpha rules for the sprite shader | Port the mapping into the shader |
| `AngularPicker` | Sky picking | Screen-space map picker (§3.5) |
| `Constellations` | Figures, names, `Of(star)`, `At(direction)` | Built by the sky; the map only draws |
| `DeepSky/DeepSkyGenerator` | Every kind with names, sizes, colours, host links | Field-only call (§3.6) |
| `Generation/RegionMap` | Region names for the breadcrumb and labels | — |
| `Browse/JumpTarget` | Parses a pasted VBID, sector or catalogue name into a place to fly to | — |
| `Browse/StarListSnapshot`, `SectorStars` | Lists and sorts stars of one or more sectors | — |
| `Browse/DetailModels`, `FavoritesView` | Star detail with live values; a Destination badge and `TravelActionLabel` that are never shown, because `DetailPane.cs:216` passes a null destination | Destination plumbing |
| `Delta/DeltaLayer` | Favourites and renames keyed by VBID; `Changed` event (`Delta/DeltaLayer.cs:15-17`) | — |
| `Travel/TripPlanner`, `Traveller`, `TravelGate` | Plan from origin VBID and position to a `TripStar`; traveller with origin, destination, departure, arrival and `Progress(ut)` for the in-transit marker; gate input with `HasDestination`, `DestinationIsCurrentSystem`, `DestinationDistanceLy` | A VBID and galactic position for Kerbol: `TripStar` needs both, even for the root (`Travel/TripPlanner.cs:11-60`) |
| `UI/NavigatorController` | Overlay canvas at 100; hover, text and pause locks; Escape closes the topmost; scene gate SPACECENTER/TRACKSTATION/FLIGHT (`:700-705`) | `MapHud` node; `KSC_UI` while open; a public `PointerOverSidebar`; map hotkey |
| `UI/GalaxyContext` | Seed, generators, regions, edits, origin, current system, home sector | Only a 6-sector cache (`:38`). No selection, focus or destination. Home is a fallback sector centre (`:206-214`) |
| `UI/GalaxyPanel`, `DetailPane`, `FavoritesPanel` | Sector list, search with jump, class chips, sort; detail; favourites | "Show on map", "Set as travel destination" (`DetailPane.cs:280-281`); the sector stepper the map replaces (`GalaxyPanel.cs:204-222`); list selection kept in step with the map (`ui-design.md:259`) |
| `UI/VirtualList`, `Framework/*` | Lists, windows, toasts, SDF sprites (circle, star, arrow) for markers, theme colours, `GalaxyPalette` class colours | — |
| `origin/feature/system-tab` (+398 lines, 3 files) | `SystemPanel` with body tree and live values; `internal Preview(Vbid star)` and a "View system" button in `DetailPane` | Not merged. Overlaps `p3-plan` only in `docs/HANDOFF.md`. No shared selection |
| `ui-design.md` §3, §7–§9; the mockup | Tiers, settings ranges, markers, HUD, click rules, 650 ms log-zoom fly-to, pan after 4 px, wheel zoom about the cursor, range 140 000 → 8 ly across (`mockup:1443-1492`) | The mockup is 2D with one 64 ly z slab (`mockup:1491-1492`), which hides about 97 % of nearby stars. The lock in §9 is too narrow (§2.4) |

**New pieces:**
- *Core:*
  - a double-precision map camera model: orbit, log zoom, fly-to, projection for picking, testable without Unity;
  - the resolve budget;
  - the screen picker;
  - the galaxy density image;
  - the deep-sky field call.
- *Plugin:*
  - `GalaxyMapMode` (host, camera, suspend, locks, Escape);
  - a map worker with a request queue and generation tokens;
  - mesh and texture uploaders;
  - `MapHud`, labels and markers;
  - a navigation service.

---

## 5. Interaction design (question 4)

### 5.1 Controls

| Action | Input | Notes |
|---|---|---|
| Orbit | right-drag | Same button as stock mouse-look (`acs/CameraMouseLook.cs:114`). Pitch 5°–90° above or below the plane; heading free |
| Pan | left-drag after 4 px (`mockup:1468`); middle-drag | moves the focus in the plane at the focus height |
| Height | HUD "Layer −/+" (`ui-design.md:380`) | moves the focus ±64 ly; optional slab filter for the mockup's one-layer view |
| Zoom | wheel, about the cursor (`mockup:1472-1475`); HUD −/+; the player's zoom keys read with `ignoreInputLock` | log scale, ×1.25 per notch; view width 140 000 ly → 1 ly (`mockup:1450` stops at 8 ly; go lower for close neighbours) |
| Select | left click within 8 px | ring, detail pane, Galaxy tab (`ui-design.md:373`) |
| Fly to | double-click a star (as stock, `acs/PlanetariumCamera.cs:436-505`); click a cloud → that sector; click the galaxy image → 1 200 ly view of that spot | 650 ms ease-out, zoom interpolated in log space (`mockup:1443-1451`) |
| Current / Home | HUD "Current", plus "Home" | Current = `GalaxyContext.CurrentSystem`. Home needs Kerbol's position (§7) |
| Close | Escape (window → panel → map), toolbar, hotkey (Alt+G proposed, `ui-design.md:395`) | |

The camera keeps the focus right of the panel, as the mockup's `screenCenter()` does (`ui-design.md:129`).

### 5.2 Focus, systems, favourites, search

- **One navigation service** in the plugin holds `Selected`, `Focus`, `Destination` and `Hovered`, with events. The
  Galaxy list, detail pane, Favorites tab, System tab and map all follow it.
  - A list click pans the map (`mockup:1238`).
  - Panning sets the list's sector after a 250 ms debounce (`mockup:1455-1463`).
- **"View system"** calls `SystemPanel.Preview(star)` from the system-tab branch. The map does not draw orbits in P5.
- **Favourites** are few, so draw all of them anywhere in the galaxy as markers with accent labels. Positions come
  from `GenerateStar`, which is cheap. This makes them bookmarks even when their sector is not resolved.
- **Search** cannot cover 8.7e10 generated names. It covers:
  - `JumpTarget` forms (VBID, sector, `PG x.y.z-n`);
  - renamed and favourite stars (the delta layer);
  - stars in loaded sectors;
  - region, constellation and deep-sky names in the loaded area.

  The search box says so.

### 5.3 Handing a destination to P4

1. **Set.** "Set as travel destination" (detail pane or map context) calls `Navigation.SetDestination(starVbid)`.
   - Only stars (`Depth == 0`).
   - Not the current system; the gate also rejects it, with `DestinationIsCurrentSystem`.
   - Store it in `GalaxyScenario`, so it survives the scene loads of the swap.
   - Toast "Destination set". Clicking the toast opens the Travel tab (`ui-design.md:132`).
2. **Plan.** The Travel tab, on a worker:
   1. `SystemGenerator.Generate` and `KspMapper.Map` the destination;
   2. build `TripStar.FromSpecs(starSpec, position, planets, proxySoi)`;
   3. call `TripPlanner.Plan(mode, origin, originPosition, tripStar, departureUt)`.

   It fills `TravelGateInput.HasDestination`, `DestinationDistanceLy` and `DestinationName`.
3. **Draw.** The map shows:
   - the destination: dashed ring plus a dashed line from the current system or vessel;
   - during a trip, a diamond at `Traveller.Progress(ut)` along the origin–destination line (`ui-design.md:374-379`).

---

## 6. Cost (question 5)

| Item | Budget / estimate |
|---|---|
| Draw calls | galaxy 3–7, clouds 2, stars ≤ 32 chunks, deep sky 2–3, uGUI 1–3: typically under 50, worst about 80 |
| GPU | 250 k sprites = 1 M vertices, 2–6 px each; clouds ≤ 4 000 soft quads; one full-screen image. Probe 7 measures it. The world cameras are suspended, so the map replaces their cost instead of adding to it |
| Main thread per frame, idle | input, double→float translations for ≤ ~50 batches, command-buffer re-record, ≤ 64 label projections: target ≤ 0.5 ms |
| Main thread while the view moves | the same plus uploads: ≤ 2 ms per frame, at most a few chunks per frame (a 64 k-star chunk is about 9 MB of vertex data) |
| Mesh memory | 136 B per star (4 × 28 B vertices + 6 × 4 B indices): 34 MB GPU for 250 k, plus the same on the CPU unless uploaded non-readable |
| Photometry cache | 24 B per star: 6 MB for 250 k. Bound it in bytes (about 32 MB), not in sectors (§4) |
| Textures | galaxy image 1024² RGBA8 with mips, about 5.6 MB (2048², about 22 MB) |
| Worker: star tier | about 8 µs per star under Mono: home sector ~8 ms, 8 448 ly sector ~75 ms, core sector ~200 ms; a full budget of 250 k ≈ 2 s on one thread, nearest first so the view fills progressively |
| Worker: cloud tier | 0.31 ms per 8³ cell under CoreCLR (~0.7 ms Mono): 400 cells ≈ 0.3 s, cached |
| Worker: galaxy image | about 1e6 density samples once per save, ~0.5 s |
| Worker: re-query | brightest-N re-query 21 ms warm under CoreCLR for 27 sectors; only when the resolved set changes |
| GC | worker arrays are managed. P3 saw 20–60 ms Mono collections over an ~880 MB heap (`docs/p3-results.md:56-57`). Pool arrays, keep recently used sectors while panning, never allocate per frame. `GarbageCollector.isIncremental` is still **UNVERIFIED** (research 05) |

**Threads.**
- *Main thread:* Camera, CommandBuffer, Mesh and Texture2D creation and upload, uGUI, `InputLockManager`, Unity
  input.
- *Map worker (one owner thread):*
  - `LodSelector.Update`;
  - resolve budgeting;
  - `SectorPhotometry` and host-linked deep sky;
  - `CloudAggregator`;
  - field deep sky;
  - the galaxy image;
  - picks and hover tests on a camera snapshot;
  - vertex arrays filled into buffers handed to the main thread.
- *Stale results:* every request carries a generation token, and late results are dropped (`LatestResult<T>`,
  `Browse/LiveCell.cs:225-272`).

---

## 7. Open questions for the owner

1. **Camera.** A 3D orbit camera that starts top-down (recommended), or the spec's top-down view with a 64 ly layer
   stepper (`ui-design.md:453`)?
2. **Kerbol's place.** Where is Kerbol in the galaxy, and what VBID stands for home in travel? "Home" focus and
   return trips need both. Today the code uses the centre of sector 420.0.0 (`UI/GalaxyContext.cs:206-214`).
3. **Pause.** Should the game pause while the galaxy map is open in flight? Recommended: no, as stock map view, with
   an option.
4. **Stock flight HUD.** Leave it visible over the map, as map view does (recommended), or hide it?
5. **Quality settings.** Which map settings are exposed: star budget, resolve radius, constellations near home only?

---

## 8. In-game probes for P5 step 0

1. **Camera census.**
   - *Log:* in the Space Center, the Tracking Station, flight, flight map view, IVA and EVA, every
     `Resources.FindObjectsOfTypeAll<Camera>()` with name, depth, enabled, clearFlags, cullingMask, targetTexture
     and GameObject active. Also `PlanetariumCamera.Camera == ScaledCamera.Instance.cam`, `uiCamera.depth`, and the
     names of `MapView.fetch.uiCameras` and `scriptsToDisable`.
   - *Decides:* the map camera's depth (just below `uiCamera`) and the suspend list. If any world camera sits above
     `uiCamera`, switch to option D′.
2. **Canvas census.**
   - *Log:* for each `UIMasterController` canvas and the navigator canvas: renderMode, worldCamera, sortingOrder,
     planeDistance and layer.
   - *Test:* whether a ScreenSpaceCamera canvas bound to the map camera draws under stock UI.
   - *Decides:* where labels and markers live, and which stock HUD stays visible.
3. **Suspend round trip.**
   - *Do:* open and close a stub map 20 times in each scene of probe 1.
   - *Log:* camera enabled states before and after; mean frame time with and without suspension; NREs; audio.
   - *Decides:* suspend if the states restore exactly and the saving is above about 2 ms per frame. Otherwise draw
     over the running world.
4. **Locks.**
   - *Do:* with the proposed `"PG_GalaxyMap"` mask, press W, Shift, Space, M, V, `[`/`]`, Escape, F5, F9 and the
     warp keys. Wheel and right-drag over stock cameras. Click Tracking Station buttons and KSC buildings.
   - *Log:* `InputLockManager.PrintLockStack()`.
   - *Also:* in stock map view, check whether W and Shift act. This tests the decoded `MAPVIEW` mask.
   - *Decides:* the final mask.
5. **Leaving map view.**
   - *Do:* open the galaxy map from flight map view, then close it.
   - *Log:* the order of `OnMapExited` and `OnMapEntered`; when the `"MapView"` lock disappears (expected 1 s,
     `acs/MapView.cs:1584-1587`); flight camera and navball state.
   - *Decides:* whether to enter at once or after the transition.
6. **Drawing path.**
   - *Do:* on DX11, Linux OpenGL and Metal (if available), a `cullingMask = 0` camera with a `CommandBuffer`
     drawing a test mesh.
   - *Log:* `LayerToName(0..31)` and renderer counts per layer in each scene.
   - *Decides:* command buffer (preferred) or `DrawMesh` on a verified free layer.
7. **Sprite throughput.**
   - *Do:* draw 250 k stars as 4 64 k-star chunks with the stock additive shader, using CPU-faced quads first and
     research 20's billboard shader when ready.
   - *Log:* frame time, and main-thread upload time per chunk.
   - *Decides:* the star budget and the chunk size.
8. **Worker throughput under Mono.**
   - *Do:* build sector photometry for home (sector 420.0.0) and inner (132.0.0) sectors on 1–4 ThreadPool threads.
   - *Log:* µs per star, `GC.CollectionCount(0)` deltas, frame-time spikes, and
     `GarbageCollector.isIncremental`.
   - *Decides:* the resolve budget (stars), the cache size (MB) and the worker count.
9. **Escape and scene changes.**
   - *Do:* press Escape with the map open in each scene, including the Space Center with the pointer off the
     panel. Change scene with the map open: F9, Tracking Station Leave, vessel recovery, the debug swap.
   - *Log:* pause menus opened, `PrintLockStack()` afterwards, camera states.
   - *Decides:* the `KSC_UI` hold and the cleanup hooks, and confirms the existing navigator Escape bug at the Space
     Center.
10. **Precision.**
    - *Do:* zoom to 1 ly and 0.01 ly views around stars at 26 880 ly and 59 000 ly from the centre, and orbit for 10 s.
    - *Log:* the screen-position spread of one star across frames.
    - *Decides:* whether 4³-sector batch origins are enough, or per-star origins are needed below 0.01 ly.
