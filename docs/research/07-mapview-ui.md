# Map view, tracking station and UI for huge lists

**TL;DR**

- **The stock map can't hold a galaxy.** The map view and tracking station render float-precision scaled space (÷`ScaledSpace.ScaleFactor`, normally 6000). An interstellar galaxy overflows both its precision and `PlanetariumCamera.maxDistance`. Build the galaxy map as a **separate mode with its own camera** and double-precision, camera-relative coordinates. Never inject stars into `PlanetariumCamera.targets`.
- **Other mods assume a camera target is a body, vessel or node.** Principia, EVE, SCANsat, Parallax and TimeControl assume `PlanetariumCamera.target` is a CelestialBody, Vessel or ManeuverNode MapObject. Custom MapObject targets are unproven in 1.12 and risky.
- **Swapping the pool on system change touches many pieces.** Pool slot swaps must update:
  - orbit renderer `drawMode`/`drawIcons`;
  - `PlanetariumCamera.targets` membership and order;
  - `PSystemManager.OrbitRendererDataCache` colours;
  - `maxDistance`/`minDistance`;
  - lazily created `uiNode` icons (after `OnMapEntered` + N frames).

  Fully disable inactive slots; don't just hide them.
- **Freeze both name keys per pool slot, and rename only the display name.** Never change GameObject `name`/`transform.name` (science subject ids, R&D UI matching) or `bodyName` (`GetBodyByName`, configs) at runtime. Rename only `bodyDisplayName`/`bodyAdjectiveDisplayName`; appending `^N` is harmless and matches stock. Science keyed on a reused slot name would be shared across systems, which is a separate design problem.
- **Stock targeting can't pick the parent star.** It refuses to target the vessel's own parent body (`OrbitTargeter.TargetCastNodes`, `DropInvalidTargets`, `FlightGlobals.UpdateInformation`). Interstellar destination selection must be the mod's own system.
- **Custom map icons come from a small MapNode pool.** Use a bounded `KSP.UI.Screens.Mapview.MapNode` pool (Principia: 64 per kind) updated at `TimingManager` `BetterLateThanNever`. Don't use thousands of MapNodes.
- **Huge lists need raw UGUI with a virtualized ScrollRect.** Use raw UGUI and TextMeshPro on `UIMasterController.Instance.dialogCanvas` with your own virtualized ScrollRect: fixed row height, no LayoutGroup, a pool of visible rows, rebind on scroll, and throttled (4-10 Hz) change-only text updates. Write it clean-room after MechJeb's GPL `VirtualList`. Use PopupDialog/DialogGUI only for small modals, and keep IMGUI out of big lists.
- **Several stock leaks and bugs need workarounds:**
  - `onPlanetariumTargetChanged` leaks in CommNetVessel;
  - `MapView` leaks a `TimingManager` delegate and `OnEnter/ExitMapView` handlers;
  - ApplicationLauncher buttons duplicate on scene switches.

  KSPCF fixes many of these; recommend it. Always unsubscribe your own handlers.
- **The official KSP API docs are offline.** All 47 pages tried return 404. API names here come from 1.12-era mod source. Stock-internal behaviour (MapNode captions, tracking-station list building, the `GetBodyByName` cache) needs an ILSpy decompile and is marked UNVERIFIED.

---

## Sourcing

**The official docs were unusable.** The official KSP API docs at `kerbalspaceprogram.com/ksp/api/*.html` return nginx "404 Not Found" pages. All 47 pages fetched into `/tmp/claude-0/research-clones/kspapi` are 153-byte 404 bodies. archive.org was unreachable. The "anatid" XML docs in the clones date from before 1.0 and don't apply to 1.12. The KSP forum returned HTTP 403, so forum threads are cited only where a repo links them.

**Where the API names come from.** Almost every API name is taken from mod source code that compiles against KSP 1.12.x. Each is cited with `repo:path`. Anything I couldn't see in source is marked **UNVERIFIED**.

Repos used (origin, commit, licence):
- Principia: https://github.com/mockingbirdnest/Principia @7dc23b4 (MIT-style, LICENSE.txt)
- Kopernicus: https://github.com/Kopernicus/Kopernicus @99c7af2 (LGPL-3)
- KittopiaTech v2.0.2: https://github.com/Kopernicus/KittopiaTech @5469ea2 (MIT)
- KSPCommunityFixes (KSPCF): https://github.com/KSPModdingLibs/KSPCommunityFixes @011ed5d
- ClickThroughBlocker: https://github.com/linuxgurugamer/ClickThroughBlocker @9a8712b (LGPL-3)
- ToolbarControl: https://github.com/linuxgurugamer/ToolbarControl @80173e8 (LGPL-3)
- SCANsat: https://github.com/S-C-A-N/SCANsat @3d04d7f
- Trajectories: https://github.com/neuoy/KSPTrajectories @1304f46 (GPL-3)
- MechJeb2: https://github.com/MuMech/MechJeb2 @1026e3c (GPL-3; only the `KodeUI` subfolder is MIT, and `KodeKit` is GPL)
- CommNetConstellation: https://github.com/KSP-TaxiService/CommNetConstellation @ddba1b2 (GPL-3)
- ResearchBodies: https://github.com/JPLRepo/ResearchBodies @56b2744
- Kerbalism: https://github.com/Kerbalism/Kerbalism @1802a85
- DistantObject: https://github.com/MOARdV/DistantObject @6a6c58b (2019)
- RealAntennas: https://github.com/KSP-RO/RealAntennas @595da89
- ContractConfigurator: https://github.com/jrossignol/ContractConfigurator
- Scatterer, EVE, Parallax, TimeControl (clones under `/tmp/claude-0/research-clones/`)
- Tarsier Space Tech (old, 2016): https://github.com/tobyb121/TarsierSpaceTechnology

---

## 1. Map view and tracking station object model

### 1.1 MapObject
- **Bodies and vessels both have one.** `MapObject` is what the map camera targets.
  - Every celestial body has `CelestialBody.MapObject` (Kopernicus `src/Kopernicus/RuntimeUtility/RuntimeUtility.cs`; Principia `ksp_plugin_adapter.cs`).
  - Every vessel has `Vessel.mapObject`, lower-case (Principia; CommNetConstellation `UI/ConstellationControlDialog.cs:843`).
- **A body's MapObject is a `ScaledMovement`** component on the body's scaled-space GameObject. KittopiaTech `src/Model/Bodies.cs:140-147` clones a body at runtime and rewires it like this:
  ```csharp
  var mapObject = scaled.GetComponent<ScaledMovement>();
  mapObject.tgtRef = go.transform;
  mapObject.celestialBody = body;
  mapObject.orbit = orbit;
  body.MapObject = mapObject;
  ```
  Kopernicus `RuntimeUtility.cs:510-511` sets `PlanetariumCamera.fetch.initialTarget = home.scaledBody.GetComponentInChildren<ScaledMovement>()`.
- **Fields seen in mod code:** `celestialBody`, `vessel`, `maneuverNode`, `type`, `orbit`, `tgtRef`, `uiNode`, `name` and `GetName()`.
  - Kopernicus `Components/NameChanger.cs` renames a target with `PlanetariumCamera.fetch.targets.Find(t => t.name == oldName).name = newName`.
  - That line throws an NRE if no target has that name, for example a body removed from `targets` because it is unselectable. A pool that removes unused slots from `targets` must guard this.
- **`MapObject.ObjectType` values.** A grep across every clone finds exactly 9 values:
  - `CelestialBody`, `Vessel`, `ManeuverNode`;
  - `Periapsis`, `Apoapsis`, `AscendingNode`, `DescendingNode`;
  - `ApproachIntersect`, `PatchTransition`.

  Sources: Principia `map_node_pool.cs`, EVE, SCANsat, TimeControl. Any other value (Generic, Null, Site, ...) is **UNVERIFIED** without a decompile.
- **Maneuver nodes are MapObjects too.** `ManeuverNode.scaledSpaceTarget` is registered with the map camera. Principia removes it with `MapView.MapCamera.RemoveTarget(node.scaledSpaceTarget); node.scaledSpaceTarget.Terminate();` (`ksp_plugin_adapter.cs`, `RemoveStockTrajectoriesIfNeeded(Vessel)`).

### 1.2 PlanetariumCamera
**Members seen in mod code:**
- **Static members.** `PlanetariumCamera.fetch` and `PlanetariumCamera.Camera`, which is the Unity `Camera`.
- **`MapView.MapCamera`** is typed `PlanetariumCamera`. RealAntennas `MapUI/NetUIConfigurationWindow.cs:50` only checks `MapView.fetch is MapView && MapView.MapCamera is PlanetariumCamera`, which is a null and type check. That it is the same instance as `PlanetariumCamera.fetch` is a likely inference, **not shown**.
- **`targets`** is a `List<MapObject>`. It can be assigned wholesale (Kopernicus `RuntimeUtility.RemoveUnselectableObjects()`).
- **Targeting members:** `target`, `initialTarget`, `SetTarget(MapObject)`, `AddTarget(MapObject)` (returns the MapObject) and `RemoveTarget(MapObject)`.
- **`minDistance` and `maxDistance`.**
  - Kopernicus sets `minDistance` per focused body from `maxZoom` (`RuntimeUtility.cs:620-640`).
  - `maxDistance = (float)maximumDistance * 3f / ScaledSpace.Instance.scaleFactor` (`Injector.cs:535-572`).
  - `maximumDistance` is the largest `SMA*(1+e)` over the **root body's direct children only** (planets of the star, not moons).
  - A `Templates.MaxViewDistance` config value overrides it when >= 0.
  - The formula runs in Kopernicus's post-spawn fixing block, before `Events.OnPostFixing`. Nothing recomputes it later, so a pool that changes orbit sizes must recompute it itself.
- **Other members:** `camHdg`, `camPitch`, `GetPivot()`, `SetDistance()`, `Distance`, `GetCameraTransform()` and `enabled` (Principia `planetarium_camera_adjuster.cs`).

**Targets need not be bodies.** Vessels and maneuver-node MapObjects are targets too.

**Adding and removing targets from a mod:**
- **CommNetConstellation focuses a vessel without keeping it cycleable** (`ConstellationControlDialog.cs:843-844`):
  ```csharp
  PlanetariumCamera.fetch.SetTarget(PlanetariumCamera.fetch.AddTarget(thisVessel.mapObject));
  PlanetariumCamera.fetch.targets.Remove(thisVessel.mapObject);
  ```
- **ResearchBodies hides undiscovered bodies** by removing their MapObjects from `targets` (`ProgressiveCBMaps/CelestialBodyInfo.cs`, `removeFromPlanetariumCamera()` / `addToPlanetariumCamera()`).
- **Kopernicus** does the same for `selectable = false` bodies.

**A wholly custom MapObject has no working 1.12 example.** The only candidate is Tarsier Space Tech's `TSTGalaxy : MonoBehaviour, ITargetable` (2016). Treat it as **UNVERIFIED for 1.12**. Many mods assume the target is a body, vessel or node:
- Parallax `GUI/ScaledGUI.cs:46` checks `target.type != MapObject.ObjectType.CelestialBody`.
- EVE `Utils/GUIHelper.cs` and SCANsat `SCANutil.cs:1281` switch on type and handle only CelestialBody, ManeuverNode and Vessel.
- TimeControl checks `target.type` and then dereferences.

A custom target is likely to set off NREs in those mods.

**Cycle order is the order of `targets`.** Kopernicus reorders it into a depth-first walk of the body tree "for the tracking station" (`RuntimeUtility.cs:577-582`).

**Events.** `GameEvents.onPlanetariumTargetChanged` is an `EventData<MapObject>` (Parallax `GUI/GUI.cs`, RealAntennas, CommNetConstellation). Stock `CommNetVessel.OnDestroy` leaks this handler: it calls `Add` where it should call `Remove`. KSPCF patches it with the comment `was "Add", typo I guess...` (`Performance/MemoryLeaks.cs:580-586`).

### 1.3 MapView
**Members seen:**
- `MapView.fetch`, `MapView.MapIsEnabled`, `MapView.EnterMapView()`, `MapView.ExitMapView()`, `MapView.MapCamera`.
- `MapView.Draw3DLines`, `MapView.fetch.max3DlineDrawDist`, `MapView.fetch.orbitLinesMaterial`, `MapView.DottedLinesMaterial`, `MapView.fetch.updateMap`.
- Static callbacks `MapView.OnEnterMapView` and `MapView.OnExitMapView`.
- `GameEvents.OnMapEntered` and `GameEvents.OnMapExited`.

Sources: Kopernicus `RuntimeUtility.cs:670-682`, Trajectories `Display/MapOverlay.cs`, RealAntennas `MapUI/RACommNetUI.cs`, KSPCF `Performance/MemoryLeaks.cs:293-310`.

**Quirks:**
- **Forced 2D orbits.** `GameSettings.MAP_MAX_ORBIT_BEFORE_FORCE2D` switches orbits to 2D drawing once there are many of them. When `Templates.Force3DOrbits` is set and `MapView.fetch` exists, Kopernicus sets it to `Int32.MaxValue` and sets `max3DlineDrawDist = Single.MaxValue` (`RuntimeUtility.cs:670-682`).
- **Stock leaks.** `MapView` registers an anonymous delegate in `TimingManager` on every scene load and never removes it. Destroyed handlers also stay in `MapView.OnEnterMapView` and `OnExitMapView`. KSPCF says "MapView hold indirect references to every vessel", so the leak is large. KSPCF cleans up only stock's mess and destroyed targets. **Your own `TimingManager` stage callbacks and `OnEnter/ExitMapView` delegates must be removed by you in `OnDestroy`.**

### 1.4 Orbit rendering: OrbitRendererBase / OrbitRenderer / OrbitDriver
- **Each orbiting object has its own renderer.** It is `orbitDriver.Renderer`, an `OrbitRendererBase`/`OrbitRenderer` with:
  - `drawMode`: an `OrbitRenderer.DrawMode`; `OFF` and `REDRAW_AND_RECALCULATE` are seen.
  - `drawIcons`: an `OrbitRenderer.DrawIcons`; `ALL` and `OBJ` are seen.
  - `orbitColor` and `nodeColor`.
  - `lowerCamVsSmaRatio` and `upperCamVsSmaRatio`.
  - Node fields `objectNode`, `ascNode`, `descNode`, `apNode` and `peNode`.
  - `Start()` and `LateUpdate()`.

  Sources: Kopernicus `Components/OrbitRendererUpdater.cs`, `Configuration/OrbitLoader.cs`; Principia; KSPCF `Performance/DisableMapUpdateInFlight.cs`.
- **Hiding a stock orbit.** Principia sets `celestial.orbitDriver.Renderer.drawMode = OrbitRenderer.DrawMode.OFF` (or `REDRAW_AND_RECALCULATE`) every frame.
- **Colour cache.**
  - `PSystemManager.OrbitRendererDataCache` is a `Dictionary<CelestialBody, OrbitRendererData>`.
  - Kopernicus `OrbitRendererUpdater.cs:40-70` writes `orbitColor`, `nodeColor`, `upperCamVsSmaRatio` and `lowerCamVsSmaRatio` from that cache **every Update**. It also replaces non-Kopernicus entries with `KopernicusOrbitRendererData`.
  - When Kopernicus renames or clones a body it re-keys or copies the cache entry (`NameChanger.cs:46-58`; KittopiaTech `Bodies.cs`).
  - So a re-skinned pool body must update the cache entry and not only the live renderer, at least when Kopernicus is installed. Whether **stock** re-applies from the cache, and when, is **UNVERIFIED**.
- **Shared materials.** `MapView.fetch.orbitLinesMaterial` and `MapView.DottedLinesMaterial` can be reused for your own lines (Trajectories, RealAntennas).
- **KSPCF performance patches for many objects:**
  - `DisableMapUpdateInFlight` applies only when `HighLogic.LoadedScene == FLIGHT`. It skips `OrbitRendererBase.LateUpdate` when `!MapView.fetch.updateMap` and deactivates `objectNode`, `ascNode`, `descNode`, `apNode` and `peNode`. README line 147: "decent performance gains in games having a large amount of celestial bodies".
  - `OptimisedVectorLines`, `ProgressTrackingSpeedBoost` (removes per-body `CelestialBodySubtree.OnIterateVessels` handlers) and `CommNetThrottling`.
- **The cost grows with body count.** These patches exist because per-body orbit, label and icon cost scales with the number of bodies. Inactive pool slots should therefore be **fully disabled**: `drawMode = OFF`, icons off, removed from `targets`, and ideally their scaled GameObjects deactivated. Merely making them invisible is not enough. Nobody has measured how much each body costs (**UNVERIFIED**).
- **Many-body packs lag.** Galaxies Unbound users report orbit flicker and lag in the map with many bodies (forum thread 198895, seen only as a search snippet; **UNVERIFIED**).

### 1.5 OrbitTargeter (clicking orbits and icons to target)
- **Members seen:** `OrbitTargeter.TargetCastNodes()`, `TargetCastSplines()`, `ReferencePatchSelect()`, `DropInvalidTargets()`, the `refPatch` field and `vessel.orbitTargeter.enabled` (Principia).
- **Stock blocks targeting your own parent body.** KSPCF `BugFixes/MapTargetBodyWithEncounter.cs:1-16` and `QoL/TargetParentBody.cs:15-32` describe how:
  - `TargetCastNodes()` ignores any orbit whose body equals `refPatch.referenceBody`.
  - `TargetCastSplines()`, which handles clicks on an orbit line, has no such exclusion.
  - With a maneuver node, `ReferencePatchSelect()` sets `refPatch` to the last patch.
  - `DropInvalidTargets()` and the two `SetVesselTarget` calls in `FlightGlobals.UpdateInformation` clear a target in the parent hierarchy.
- **Implication.** A vessel can't target the star it orbits through stock UI. "Target this star for interstellar travel" must be your own targeting system, not `FlightGlobals.fetch.SetVesselTarget` (Principia `main_window.cs`).

### 1.6 Map nodes and icons: `KSP.UI.Screens.Mapview.MapNode`
Principia `map_node_pool.cs` is the reference for custom clickable map icons that are not tied to any stock object:
```csharp
var n = KSP.UI.Screens.Mapview.MapNode.Create("apsis", XKCDColors.Pale,
          pixelSize: 32, hoverable: true, pinnable: true, blocksInput: true);
n.OnClick          += (MapNode node, Mouse.Buttons b) => {...};
n.OnUpdateVisible  += (MapNode node, MapNode.IconData icon) => { icon.visible = ...; icon.color = ...; node.Interactable = ...; };
n.OnUpdateType     += (MapNode node, MapNode.TypeData t) => { t.oType = MapObject.ObjectType.Periapsis; ... };
n.OnUpdateCaption  += (MapNode node, MapNode.CaptionData c) => { c.Header = ...; c.captionLine1/2/3 = ...; };
n.OnUpdatePosition += (MapNode node) => ScaledSpace.LocalToScaledSpace(worldPos);
node.NodeUpdate();   // per frame
node.Terminate();    // destroy
node.Pinned; node.Hover; node.OnPointerExit(null);
```
- **Icon types are the stock ones.** A node's icon comes from a `MapObject.ObjectType` (`TypeData.pType`/`aType`), so the choices are apsis, AN/DN, approach and impact.
- **Keep a bounded pool.** Principia keeps at most `MaxNodesPerProvenance = 64` nodes per kind (`map_node_pool.cs:13`) and hides unused ones rather than destroying them. MapNodes are heavyweight UGUI objects, so thousands of them is not viable (inference).
- **Timing.** `NodeUpdate()` must run after the cameras move and before rendering. Principia runs it from `TimingManager.LateUpdateAdd(TimingManager.TimingStage.BetterLateThanNever, ...)` (`ksp_plugin_adapter.cs:971, 2052-2061`).
- **No minus sign in the font.** "The font used by map nodes does not support the minus sign" (`map_node_pool.cs:371-373`). Principia's own `CultureInfo` (`culture.cs:8-20`) deliberately uses U+2212, so for map-node text it swaps `NegativeSign` back to `-`. `manœuvre_marker.cs:160` does the same.
- **Stock body nodes.**
  - They are reached through `body.MapObject.uiNode`: Principia hooks `uiNode.OnClick`, and Kopernicus sets icons with `uiNode.SetIcon(sprite)` (`RuntimeUtility.ApplyOrbitIconCustomization`).
  - `uiNode` is **created only after the map is first entered**. Kopernicus waits for `GameEvents.OnMapEntered`, then polls until `FlightGlobals.Bodies.Any(b => b.MapObject != null && b.MapObject.uiNode != null)` (`RuntimeUtility.cs:804`).
- **Hiding body icons.** ResearchBodies (`ResearchBodiesController.cs:519-551`):
  1. loops `while (MapNode.AllMapNodes.Count <= 5)` ("the first 5 are the KSC/Launchsites stuff");
  2. yields 5 frames;
  3. filters on `mapObject.celestialBody`;
  4. sets `VisualIconData.iconEnabled = false` for undiscovered bodies.
- **Stock discovery mechanism.** `CelestialBody.DiscoveryInfo.SetLevel(DiscoveryLevels.X)` is the asteroid "unknown object" mechanism.
  - ResearchBodies uses `Presence`, `Appearance` and `Owned` (`ResearchBodiesController.cs:377-603`).
  - `Unowned` and `StateVectors` appear in other cloned mods.
  - What each level hides (name, icon, orbit, targetability) is **UNVERIFIED**.

### 1.7 Drawing your own geometry in map view
- **Coordinates are scaled space.**
  - Conversions: `ScaledSpace.LocalToScaledSpace(worldPos)` and `ScaledSpace.ScaledToLocalSpace(p)`, `ScaledSpace.ScaleFactor` and `InverseScaleFactor`.
  - The stock factor is believed to be 6000. Kopernicus `PropertiesLoader.cs:371-375` stores `maxZoom` as `value/6000f`, but the getter's default is `10*6000f`, so the units don't match. Read `ScaledSpace.ScaleFactor` at runtime rather than hard-coding 6000.
- **Cameras.**
  - `PlanetariumCamera.Camera`.
  - `ScaledCamera.Instance.cam` and `ScaledCamera.Instance.galaxyCamera` (the skybox camera).
  - `GalaxyCubeControl.Instance` is the skybox cube, with `transform`, `sunRef`, `maxGalaxyColor`, `glareFadeLimit` and `initRot`.
- **Principia's approach.**
  - **Drawing.** A `RenderingActions` MonoBehaviour on `PlanetariumCamera.Camera.gameObject` builds meshes in `OnPreCull` and calls `Graphics.DrawMesh(mesh, Vector3.zero, Quaternion.identity, mat, 9, PlanetariumCamera.Camera)`. The comment in `plotter.cs:298-307` says lines drawn in layer 31 (Vectors) "vanish when zoomed out. Layer 9 works".
  - **Skybox.** It rotates the skybox from `OnPreCull` on `ScaledCamera.Instance.galaxyCamera`.
  - **Execution order.** `PlanetariumCameraAdjuster` uses `[DefaultExecutionOrder(301)]`, after `PlanetariumCamera` (300) and before `ScaledSpace` (500), "which moves scaled space so that the camera is at the origin". The comment adds that "KSP provides no timing between 300 and 500" (`planetarium_camera_adjuster.cs:5-16`).
- **Trajectories and RealAntennas.**
  - Both add a MonoBehaviour to `PlanetariumCamera.Camera.gameObject` and draw with `GL.Begin(GL.LINES)` in `OnPostRender`, or with meshes.
  - The mesh layer is `layer2D = 31` or `layer3D = 24` (MapFX), chosen by `MapView.Draw3DLines` (`Display/MapOverlay.cs:82-83, 172`; `3rdParty/GLUtils.cs`).
- **Unity layers** come from Principia `ksp_plugin_adapter.cs:20-51` (`enum UnityLayers`, citing forum topic 84273 as edited 2017-03-09).
  - **Named layers:** 1 TransparentFX, 2 IgnoreRaycast, 3 Water, 5 UI, 8 PartListIcons, 9 Atmosphere, 10 Scaled Scenery, 11 UIDialog, 12 UIVectors, 13 UIMask, 14 Screens, 15 Local Scenery, 16 Kerbals, 17 EVA, 18 SkySphere, 19 PhysicalObjects, 20 Internal Space, 21 Part Triggers, 22 KerbalInstructors, 23 AeroFXIgnore, 24 MapFX, 25 UIAdditional, 26 WheelCollidersIgnore, 27 WheelColliders, 28 TerrainColliders, 29 DragRender, 30 SurfaceFX, 31 Vectors.
  - **Layers 26-30 are all used by KSP**, so they are not free (an earlier draft of this report got that wrong).
  - **Layers absent from the list are 0, 4, 6 and 7.** 0 (Default) and 4 are Unity built-ins. **Layers 6 and 7 are the only unnamed candidates**, and that they are free is **UNVERIFIED**: check them at runtime with `LayerMask.LayerToName`, and check visual mods (Scatterer, EVE, TUFX, Parallax) for use of them.
  - **Alternative to a free layer.** Give the private camera an explicit `cullingMask` and draw with `Graphics.DrawMesh(..., camera)` targeted at that camera only. That way a "free" layer isn't strictly needed.
- **Scatterer finds cameras by name.** It looks up `"Camera ScaledSpace"`, `"Camera 01"` and `"Camera 00"` (`scatterer/Scatterer.cs:416-417`). A private camera must not reuse these names.
- **Principia does its own click picking.** `HandleMapViewClicks` casts its own ray (`PlanetariumCamera.Camera.ScreenPointToRay(...)`) with a `ScaledSpace.ScaleFactor` distance test. It is guarded by `InputLockManager.IsUnlocked(ControlTypes.MAP_UI) && !EventSystem.current.IsPointerOverGameObject()`.

### 1.8 Scaled-space precision inside a system (physics and rendering quirk)
Map cameras, `ScaledMovement` and the scaled-space bodies all use **float** transforms, re-centred on the camera by `ScaledSpace` at execution order 500. That keeps things precise near the camera. But scaled positions far from the focus lose precision.

A procedurally generated system can have a very wide companion star or a far-out planet, say thousands of AU. 1000 AU ≈ 1.5e14 m ≈ 2.5e10 scaled units, while float has about 7 significant digits. Expect icon and orbit-line **jitter** when you zoom out, or when you focus a body far from the system centre. Orbit lines are generated from the orbit, so they may draw fine while icons and the scaled meshes jitter.

Mitigations:
- Cap generated SMA for "in-system" bodies.
- Treat very wide binaries as separate systems reached by hand-off.
- Test map focus on the outermost body.

(Inference from float precision; not measured. **UNVERIFIED** in practice.)

### 1.9 Tracking station
- **The screen class.** `KSP.UI.Screens.SpaceTracking`, found with `FindObjectOfType` when `HighLogic.LoadedScene == GameScenes.TRACKSTATION`. It has `SelectedVessel` (Principia `ksp_plugin_adapter.cs:170-181, 404`) and `OnVesselDeleteConfirm` (KSPCF `Performance/FewerSaves.cs`).
- **Shared camera.** The tracking station uses the same `PlanetariumCamera` and `MapView` machinery. Kopernicus applies its orbit-visibility code when `LoadedScene == TRACKSTATION || (FLIGHT && MapView.MapIsEnabled)`.
- **Floating origin.** `PSystemSetup.SetTrackingStation` (like `SetSpaceCentre`, `SetMainMenu` and `SetEditor`) resets the floating origin using a float-precision KSC position. That causes the "garbled KSC effect". Kopernicus transpiles all four to double precision (`RuntimeUtility/PreciseFloatingOrigin.cs:9-24`).
- **Which bodies show up.** The map and tracking station seem to draw every body in `FlightGlobals.Bodies` that has an active scaled object and orbit renderer, and cycling follows `PlanetariumCamera.targets`. Exactly how `SpaceTracking` builds its list, and whether it caches names, is **UNVERIFIED**.
- **Body indices for the pool.**
  - Vessels reference bodies by `flightGlobalsIndex` (`orbitSnapShot.ReferenceBodyIndex`). That is why the fixed pool keeps the order of `FlightGlobals.Bodies` and every slot's index stable for the whole session.
  - KittopiaTech `Bodies.cs:60-68`: "Deleted bodies keep their place, and name lookups still find them". Even its "deleted" bodies stay in `FlightGlobals.Bodies` and stay findable by name until restart.
  - So never remove pool slots. Disable them in place.

---

## 2. A "galaxy map" separate from the stock map view

**How other mods do it:**
- **SCANsat.** Its big map and zoom map are UGUI windows showing generated `Texture2D`s, parented to `UIMasterController.Instance.dialogCanvas` (`SCAN_Unity/SCAN_UI_BigMap.cs:188`, `SCAN_UI_MainMap.cs:376`). They are not camera views. The main map calls `MapView.ExitMapView()` when needed.
- **Principia.** It re-orients the stock planetarium camera and galaxy cube and draws its own trajectories. It hides stock orbits (`drawMode = OFF`) and patched-conic UI (`patchedConicRenderer.enabled = false`, `PatchRendering.DestroyUINodes()`).
- **Trajectories, MechJeb (`MechJebRouteRenderer`), ContractConfigurator (`VesselWaypointRenderer`) and RealAntennas** attach renderers to `MapView.MapCamera.gameObject`.
- **Galaxies Unbound and KSS2.** They use Kopernicus with every star as a real body and have no custom galaxy view. Users report map lag (search snippets only, **UNVERIFIED**).

**Options for KSP-ProceduralGalaxies:**
1. **An overlay on the stock map camera.** Hide pool bodies, empty `targets`, and draw stars on layer 9 from `OnPreCull`. This is rejected. A 1e5 ly galaxy is about 9.5e20 m, or about 1.6e17 scaled units, far beyond float precision and `maxDistance`. Zoom and pan would also fight the stock camera controls.
2. **Your own camera and mode (recommended).**
   - Create a dedicated `Camera` with an explicit `cullingMask` (see the layer note in §1.7) and a unique name.
   - Use double-precision galaxy coordinates, re-based around the camera every frame.
   - Enter from a toolbar button or hotkey, from the tracking station and from map view.
   - On enter, either disable `PlanetariumCamera` (`PlanetariumCamera.fetch.enabled = false` appears in mods, but whether it is safe through scene changes is **UNVERIFIED**) or render on top with a higher `depth`. Take `InputLockManager.SetControlLock(ControlTypes.MAP_UI | ControlTypes.CAMERACONTROLS, "PG_GalaxyMap")`. These ControlTypes names are seen in mods; combining them as flags is assumed.
   - On exit, remove the lock and restore the stock target.
   - Do picking yourself, with a CPU spatial index or a GPU pick.

   This avoids every assumption other mods make about `PlanetariumCamera.target`.
3. **A 2D UGUI chart window** (SCANsat style). A `RawImage` shows a RenderTexture from option 2's camera. It's the cheapest way to embed the galaxy map in a window.

---

## 3. UI technology choices in KSP 1.12.5

### IMGUI (`OnGUI`)
- **Entry points:** `GUILayout.Window`/`GUI.Window` and `GUI.skin = HighLogic.Skin`. Scale with `GameSettings.UI_SCALE`/`UI_SCALE_APPS`.
- **Pros:** fast to write.
- **Cons:**
  - Each `OnGUI()` allocates about 0.36 KB per frame, even when it draws nothing. The KSPCF example totals 52 KB/frame, and patching it saves about 0.3 ms (`Performance/IMGUIOptimization.cs:1-8`).
  - The cost is O(n) per event, and it runs 2+ times per frame.
  - Clicks fall through to the game unless you use ClickThroughBlocker.

### PopupDialog / DialogGUI
- **Entry points:**
  - `PopupDialog.SpawnPopupDialog(Vector2 anchorMin, Vector2 anchorMax, MultiOptionDialog, bool persistAcrossScenes, UISkinDef skin, bool isModal?, string title?)`. CommNetConstellation calls a 7-argument form `(..., warningDialog, false, HighLogic.UISkin, true, string.Empty)` (`ConstellationControlDialog.cs:261, 275`; `AbstractDialog.cs:247`). The parameter names are **UNVERIFIED**.
  - `new MultiOptionDialog(name, msg, title, skin, DialogGUIBase[])` (`ConstellationControlDialog.cs:255`).
  - `new DialogGUIScrollList(Vector2 size, bool hScroll, bool vScroll, layout)` (`AntennaSetupDialog.cs:67`), exposing `scrollRect`.
  - `DialogGUIButton`, `DialogGUILabel` (`Func<string>`/`string`, `SetOptionText`), `DialogGUIVerticalLayout`/`HorizontalLayout`, `DialogGUIContentSizer`.
  - `PopupDialog.OnDismiss`, `Dismiss()`, `uiItem`.
  - Skins: `UISkinManager.defaultSkin`, `UISkinManager.GetSkin("MainMenuSkin")`, `HighLogic.UISkin`.
  - The exact overloads of DialogGUIButton, DialogGUILabel, the layouts and the content sizer weren't re-verified (**UNVERIFIED**; see CommNetConstellation `UI/AbstractDialog.cs`).
- **Pros:** stock look, and no AssetBundle needed.
- **Cons:**
  - Every row is a GameObject, and there is no virtualization.
  - Adding rows at runtime needs `child.Create(ref Stack<Transform>, HighLogic.UISkin)`; removing them needs `uiItem.gameObject.DestroyGameObjectImmediate()` (CommNetConstellation `UI/AbstractDialog.cs`).
  - The scroll pivot is quirky; CommNetConstellation needs `UI/DialogGUI/CustomDialogGUIScrollList.cs` to fix it.

### Raw UGUI
- **Entry points:**
  - Parent to `UIMasterController.Instance.dialogCanvas`, `appCanvas` or `tooltipCanvas` (SCANsat, MechJeb `KodeKit/Overlay.cs`), or to `MainCanvasUtil.MainCanvas` (Kopernicus `UI/MissingTexturesPopup`).
  - Use TextMeshPro with `UISkinManager.TMPFont`.
  - Style with `UISkinDef` sprites, as in SCANsat `SCAN_UI_Loader.processComponents`.
- **Pros:** retained mode, can be virtualized, and follows the stock UI scale.
- **Cons:** more code. Prefabs need Unity 2019.4 AssetBundles, or the UI must be built in code (KittopiaTech `UI/Debug/DebugSkin.cs`, MechJeb KodeUI).

### ClickThroughBlocker (CTB, LGPL-3)
- **API:** `ClickThroughFix.ClickThruBlocker.GUIWindow/GUILayoutWindow/GUIModalWindow`, `MouseIsOverWindow(Rect)` and `MouseOverAnyWindow()` (`ClickThroughBlocker/ClickThroughBlocker.cs`).
- **How it blocks clicks.** In current code the per-window `ALLBUTCAMERAS` lock lines are commented out (`ClickThroughBlocker.cs:150, 179`). Blocking comes from a universal `"CTB_universal_IMGUI"` lock, plus Harmony patches that make IMGUI windows block the uGUI EventSystem even for mods that don't use CTB (`HarmonyPatches.cs:1-30, 68`).
- **Only IMGUI needs it.** A UGUI window blocks raycasts itself. Still guard 3D map picking with `EventSystem.current.IsPointerOverGameObject()` and an input lock.

### Stock toolbar (ApplicationLauncher)
- **Adding a button.** `ApplicationLauncher.Instance.AddModApplication(onTrue, onFalse, onHover, onHoverOut, onEnable, onDisable, AppScenes, Texture)` returns an `ApplicationLauncherButton` (`SetTexture`, `SetTrue(bool)`). Remove it with `RemoveModApplication(btn)`.
- **Lifecycle.** Wait for `GameEvents.onGUIApplicationLauncherReady` or `ApplicationLauncher.Ready`, and clean up on `onGUIApplicationLauncherUnreadifying` (Trajectories `Display/AppLauncherButton.cs:113-114, 193-200`).
- **`AppScenes` values seen:** FLIGHT, MAPVIEW, SPACECENTER, TRACKSTATION, VAB, SPH, MAINMENU, ALWAYS, NEVER.
- **Duplicate buttons.** Buttons duplicate on scene switches, a stock bug that KSPCF `DuplicateAppLauncherButtons` fixes.
- **ToolbarControl** wraps the stock toolbar and Blizzy's: `ToolbarControl.RegisterMod(...)`, `AddToAllToolbars(...)`.

### Localizer and threads
KSPCF `LocalizerPerf` reimplements `Localizer.Format`. Off the main thread it allocates a fresh `argBuffer` instead of reusing its static arrays (`Performance/LocalizerPerf.cs:20-24, 129-133`). That guard only protects KSPCF's own buffers and **says nothing about Lingoona or Localizer thread safety**. Whether off-thread callers exist is an inference. Format strings on the main thread only.

---

## 4. Scrolling lists with thousands of entries

- **What breaks first** (inference). A `DialogGUIScrollList` or `ScrollRect` with a `VerticalLayoutGroup` and N rows costs:
  - O(N) GameObjects;
  - O(N) layout rebuilds on any change;
  - O(N) canvas rebatching when values tick.

  IMGUI `BeginScrollView` loops are O(N) per event too. All of these fail somewhere around 10^3–10^4 rows with live values.
- **Reference design: MechJeb2 KodeKit `VirtualList<TRow>`.** It is GPL-3, so read it and don't copy it. Files: `MechJeb2.UI/KodeKit/VirtualList.cs:41, 107-109, 147, 442-444`, with the geometry in `KodeKit/Headless/VirtualListModel.cs`, which is unit-tested without Unity.
  - **ScrollRect settings:** `movementType = Clamped`, `inertia = false`, `scrollSensitivity = 25`.
  - **Content:** no LayoutGroup; anchored top; `content.sizeDelta.y = totalHeight`.
  - **Row pool:** a fixed pool sized to viewport plus overscan. Row `i` goes to slot `i % PoolSize`. `sr.onValueChanged.AddListener(OnScrolled)` binds only rows that newly enter the view. Rows are positioned with `anchoredPosition = (0, -RowTop(i))`, and rows that leave are hidden with `SetActive(false)`.
  - **Change-only writes:** a RectTransform is written only when its value changes (`placedTop[s] != top`). One row may be expanded for inline editing.
  - **Stable scroll:** the position is anchored to the first visible row, so inserts above it don't make the view jump.
  - **Filtering:** `PORTING.md:40, 53, 84` describes a field over a VirtualList with `Headless.FuzzyFilter` ranking: a keystroke sets the count and rebinds the visible rows. It also notes that a ComboBox over 12 entries builds only the rows in view.
- **Simpler pattern: KittopiaTech `UI/AssetPicker.cs` (MIT).** `MaxRows = 40` pooled rows are refilled from a filtered array, with a "Showing 40 of N matches" line and the comment "thousands of textures cost nothing to show" (`:28, 34, 178`). This is top-N plus search, not scrolling.
- **Live values.** MechJeb's `BoundLabel(p, () => text)` is "pushed only on change".
  - For each visible row, compare against a cached value and set `TMP_Text.text`/`SetText` only on change.
  - Throttle to 4–10 Hz.
  - Use non-allocating formatting.
  - Off-screen rows then cost nothing.

---

## 5. Renaming bodies: the three name keys

**Name fields on `CelestialBody`:**

| Field | Used by | Pool policy |
|---|---|---|
| `name` / `transform.name` (GameObject) | Kerbalism science subject ids: `Situation.BodyName` is `Body.name` (`Science/Situation.cs:125, 145-151`; `ScienceDB.cs:743-747`). Kopernicus R&D fix matches `cb.transform.name == planetItem.name` (`RnDFixer.cs:285-295`). KittopiaTech lookups. | **Freeze** as `PG_SlotNN`. |
| `bodyName` | `FlightGlobals.GetBodyByName`, configs, Kopernicus `NameChanger` | **Freeze** as `PG_SlotNN`. |
| `bodyDisplayName`, `bodyAdjectiveDisplayName` | Display. `displayName` is read everywhere as `body.displayName.LocalizeRemoveGender()` (Kerbalism `Lib.cs:1723`, KittopiaTech `UI/InspectorWindow.cs:272`); whether it is a property returning `bodyDisplayName` is **UNVERIFIED** | The only thing you rename. |

**These are two separate internal keys.** Kopernicus `NameChanger` (`Components/NameChanger.cs:46-58`) changes **only `bodyName`** and leaves `transform.name` alone, which keeps science keys stable. In order, it:
1. calls `FlightGlobals.GetBodyByName(oldName)` first, "to make sure FlightGlobals's bodyNames cache has the old name";
2. sets `bodyName`;
3. renames the target MapObject;
4. re-keys `OrbitRendererDataCache`;
5. fires `Events.OnApplyNameChange`.

What key stock `ResearchAndDevelopment` uses for subject ids (`name` or `bodyName`) is **UNVERIFIED**. Freezing both keys sidesteps the question.

**The `^N` tag.**
- It is a Lingoona grammar tag. Principia `localization_extensions.cs` says: "Stock English has everything as a neuter name (^N)". Uppercase means no article; lowercase means an article is allowed.
- **Principia doesn't require it.** An untagged name defaults to `N` ("For mods that did not try tagging grammar ... tag as neuter name", lines 58-83). Appending `^N` is harmless and matches stock.
- To strip it for display, use `LocalizeRemoveGender()` or `Localizer.Format("<<1>>", name)` (DistantObject `FlareDraw.cs:597`). Kopernicus also uses `.Replace("^N","")` (`KopernicusSolarPanel.cs:174`).

**How Kopernicus renames:**
- `displayName` sets `bodyDisplayName = bodyAdjectiveDisplayName = value` (`Configuration/PropertiesLoader.cs:325-330`).
- `useTheInName` adds a "The " prefix.
- `cbNameLater` / `Kopernicus_config { HomeWorldName }` (https://kopernicus-wiki.pages.dev/Syntax/Body) go through `NameChanger`.

**Names cached elsewhere (consequences of a runtime rename):**
- **`FlightGlobals.GetBodyByName`** has an internal name cache (Kopernicus comment). How it behaves after a rename is **UNVERIFIED**.
- **Science.** Subject id is `experimentId@` + body name + situation + biome (Kerbalism `SubjectData.cs:91`). If a pool slot keeps its frozen name, **every system reusing that slot shares science subjects**. You need your own per-galaxy-body keying, or a Harmony patch on subject id generation. That needs separate research.
- **Progress and contracts.** These are body-keyed; KSPCF patches `KSPAchievements.CelestialBodySubtree`. Whether contracts key by name or index is **UNVERIFIED**. Vessels use `flightGlobalsIndex`. Kopernicus also writes a UBI `IDENT` (`RuntimeUtility.TransformBodyReferencesOnSave`).
- **R&D archive.** Labels come from `displayName` in `RDPlanetListItemContainer.label_planetName` (`RnDFixer.cs`). Whether they are set once and stay stale is **UNVERIFIED**.
- **Map labels.** Whether stock body `MapNode` captions are re-read each update or cached is **UNVERIFIED**.
- **Principia caches `names_[body]` on first use and never invalidates it** (`localization_extensions.cs:191`), so renamed pool bodies keep stale names in Principia until a game restart, not just until a scene change. DistantObject and others cache name strings too.
- **KittopiaTech won't reuse a deleted body's name:** "its name stays taken until the game restarts" (`Model/Bodies.cs:62-68`).

---

## 6. Quirks and gotchas

1. **The API docs are offline** (404). Work from mod sources and ILSpy on `Assembly-CSharp.dll`.
2. **`uiNode` is lazy.** Re-skin icons after `GameEvents.OnMapEntered` plus a few frames (ResearchBodies waits 5+ frames; Kopernicus polls).
3. **`maxDistance` is not maintained by anyone.** Kopernicus derives it from the root's direct children's `SMA*(1+e)`. Recompute it on every system swap, and reset `minDistance` per target.
4. **No stock targeting of the parent body.** Do not route "select destination star" through stock targeting.
5. **Custom MapObject targets break other mods.** To focus something unusual, follow CommNetConstellation: `AddTarget`, `SetTarget`, then remove it from `targets`.
6. **Scaled space is float.** Interstellar distances overflow it, and even wide in-system orbits can jitter (§1.8).
7. **Execution order.** Camera tweaks go at `[DefaultExecutionOrder(301)]` (the only gap is 300-500). MapNode updates go at `TimingManager` `BetterLateThanNever`.
8. **Layers.** Use 9 for map-view meshes; Trajectories uses 31 for 2D and 24 for 3D. Layers 26-30 are taken. Validate 6 and 7 at runtime, or use an explicit camera culling mask.
9. **Scale with many bodies.** Fully disable unused pool slots: `drawMode = OFF`, icons off, out of `targets`, scaled GameObject inactive.
10. **Orbit colours.** Update `OrbitRendererDataCache`, not just the renderer.
11. **Leaks.** Stock leaks `onPlanetariumTargetChanged`, `MapView.OnEnter/ExitMapView` handlers and a `TimingManager` delegate. Remove your own handlers and `TimingManager` callbacks in `OnDestroy`; KSPCF won't do it for you.
12. **Toolbar.** Create the button once per launcher lifetime and remove it on Unreadifying.
13. **IMGUI** costs about 0.36 KB per `OnGUI` per frame. Never put the big list in IMGUI.
14. **Fonts.** The map-node font lacks U+2212. On Linux, IMGUI text may clip without Arial (KSPCF `LinuxArialFallback`).
15. **Display strings carry `^N`.** Format with `LocalizeRemoveGender()`/`Localizer.Format("<<1>>", …)`. Compare by internal id, never by display name.
16. **Never change `name` or `bodyName` at runtime** on a pool slot.
17. **Floating origin on scene entry** uses float for the KSC. Don't move or re-parent the home system far from the origin without the precise-origin fix.
18. **NameChanger-style `targets.Find(...).name`** throws an NRE for slots removed from `targets`. Null-check it.
19. **Never remove pool bodies from `FlightGlobals.Bodies`.** Indices and name lookups must stay stable.
20. **Scatterer camera names.** Don't name a private camera `Camera ScaledSpace`, `Camera 00` or `Camera 01`.

---

## 7. Recommendations for KSP-ProceduralGalaxies

1. **Names.**
   - Freeze `transform.name` and `bodyName` per slot as `PG_SlotNN`.
   - Rename only through `bodyDisplayName` and `bodyAdjectiveDisplayName` (append `^N`).
   - Store the delta layer as galaxyId → display string, resolved on the main thread at system entry.
   - After a rename, refresh what you control: lists, your MapNode captions, and the `MapObject.name` in targets, null-checked.
   - Document that Principia and other mods show stale names until a restart.
   - Design per-galaxy-body science keying separately.
2. **Pool swap**, on the main thread, ideally during a scene transition:
   - set orbits, `drawMode` and `drawIcons` per slot;
   - fully deactivate unused slots;
   - rebuild `targets` membership and order (Kopernicus depth-first pattern);
   - update `OrbitRendererDataCache` colours;
   - recompute `maxDistance` and `minDistance`;
   - re-apply `uiNode.SetIcon` and `VisualIconData.iconEnabled` after `OnMapEntered` plus N frames;
   - optionally set `DiscoveryInfo` levels;
   - if the current target is invalid, retarget to the star.
3. **Galaxy map.**
   - Run it as a separate mode with its own uniquely named camera and explicit culling mask.
   - Use double-precision, camera-relative coordinates.
   - Draw GPU point sprites in a few `DrawMesh`/`DrawProcedural` calls, with impostor quads for nebulae.
   - Pick through a CPU spatial index over the background-generated sector data.
   - Take an input lock while active and check `IsPointerOverGameObject`.
   - Enter from the toolbar (`TRACKSTATION | MAPVIEW | SPACECENTER`) and a hotkey.
   - Never inject stars into `PlanetariumCamera`.
4. **In-system overlays** (destination marker, hand-off point, target-star direction):
   - a bounded Principia-style MapNode pool of tens of nodes, updated at `BetterLateThanNever`;
   - lines on `PlanetariumCamera.Camera` on layer 9, or the 31/24 pattern.
5. **Huge lists.**
   - Build in raw UGUI with TMP on `dialogCanvas`, using a clean-room virtualized ScrollRect: fixed row height, no LayoutGroup, a pool of ceil(viewport/rowHeight) + 2×overscan rows, bind on scroll.
   - Compute the search/filter index array off-thread and swap it in on the main thread.
   - Make favourites a filter or sort key.
   - Style from `UISkinManager.defaultSkin` sprites.
   - Use PopupDialog only for the rename prompt and confirmations.
6. **Live orbital values.** Compute plain double structs on background threads. Format on the main thread for visible rows only, at 4–10 Hz. Never call Unity or `Localizer` off the main thread.
7. **Optional dependencies.**
   - Use ToolbarControl if it is present, otherwise ApplicationLauncher with Ready/Unreadifying handling.
   - Only IMGUI debug windows need CTB.
   - Recommend KSPCF.
8. **Test with heavy map users installed:** Principia, Trajectories, EVE, Scatterer, Parallax, SCANsat, TimeControl.

---

## 8. Open questions (need decompile or in-game testing)

1. Do stock body MapNode captions re-read `displayName` every update, or cache it at creation?
2. What exactly does the `FlightGlobals.GetBodyByName` cache do: when is it built, and what happens on a miss or after a rename?
3. How does `SpaceTracking` build its body list, and does it cache it?
4. What is the full `MapObject.ObjectType` enum, and is any non-standard target safe?
5. What does each `DiscoveryLevels` value hide?
6. Does stock reset `orbitColor`/`nodeColor` from `OrbitRendererDataCache`, and when?
7. Are layers 6 and 7 truly unused in 1.12.5 with Scatterer, EVE, TUFX and Parallax installed?
8. Is `PlanetariumCamera.fetch.enabled = false` safe across scene changes?
9. How should science subjects, progress and contracts be keyed for a reused pool slot? Does stock R&D use `name` or `bodyName`?
10. Is Lingoona/`Localizer.Format` thread-safe?
11. How much do per-body map icons, labels and orbit renderers cost with dozens of slots?
12. Is there a mirror of the 1.12 API docs?
13. How bad is float jitter in map view for wide orbits (thousands of AU)?
