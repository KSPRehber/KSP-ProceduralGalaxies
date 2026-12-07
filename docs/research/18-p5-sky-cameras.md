# P5 research: the sky, the camera stack and the galaxy cube

> Written for P5 (2026-12-01) from an ILSpy decompile of KSP 1.12.5 `Assembly-CSharp.dll`, the stock scene files and
> decompiles of three visual mods. Line references such as `acs/GalaxyCubeControl.cs:263` point into that decompile, which
> is not in the repo; regenerate it with `ilspycmd -p -o acs <KSP>/KSP_x64_Data/Managed/Assembly-CSharp.dll`. Values
> marked `[asset pid N, file]` were read from the stock asset files with the reader in `tools/research/unity-assets/`.
> The galaxy-map mode is research 19; planet visuals and the shader toolchain are research 20.

KSP 1.12.5 (Unity 2019.4.18f1). Read-only research, 2026-12-01.

## Sources and method

- **Decompiled stock code.** `acs/X.cs:N` means `acs/X.cs`, line N in the raw ILSpy file. Classes in namespaces sit in
  subfolders (`acs/UnityEngine/QuaternionD.cs`).
- **Stock scene data.** The galaxy camera and cube are scene objects, so they live in the scene files, not in
  `sharedassets9.assets` (the PSystem prefab that research 16 read).
  - Build index = `GameScenes` value (`acs/HighLogic.cs:1117-1121`, `acs/GameScenes.cs:1-14`): `level2` MAINMENU,
    `level5` SPACECENTER, `level6` EDITOR, `level7` FLIGHT, `level8` TRACKSTATION, `level9` PSYSTEM.
  - The cube's meshes, materials, shader and textures are in `sharedassets2.assets`.
  - Layer names (TagManager), the colour space (PlayerSettings) and script execution orders (MonoScript) are in
    `globalgamemanagers` and `globalgamemanagers.assets`.
  - The reader in `tools/research/unity-assets/` was used through small scratch scripts (not committed) that add a
    `Camera` parser. In 2019.4 a Camera is 148 bytes; every Camera and MonoBehaviour read ended exactly at the object's
    size.
- **Mods.** Decompiled with `ilspycmd` from the FAK1 test instance's GameData: Scatterer 0.0878 (assembly 0.878.0.0),
  Distant Object Enhancement 2.2.0.2 (the KSPe fork), TUFX 1.1.0 (KSPModStewards). Cited as `Scatterer/X.cs:N`,
  `DOE/X.cs:N`, `TUFX/X.cs:N`. Behaviour only; nothing copied (Scatterer and TUFX are GPL-3). EVE (RSS-RO instance) has
  no galaxy-camera reference. Principia was not available; the project refuses it (`src/ProceduralGalaxies/Compatibility.cs:16`).
- **The project.** Core under `src/ProceduralGalaxies.Core/`, tests under `tests/ProceduralGalaxies.Core.Tests/`.
- **Measurements.** A scratch console app over a copy of Core (built for net8.0, run on .NET 10, one thread, this
  workstation), seed `0xC0FFEE`, default `GalaxyParameters`. Not Mono: probe 9 measures KSP.

---

## 0. Summary

### Findings

1. **The sky is one camera and one cube, both in the PSystem scene, alive for the whole session.**
   - `GameManagement/Scenery/GalaxyCamera`: depth −4, clear to solid (0,0,0,0), culling mask layer 18 `SkySphere` only,
     near 0.1, far 20, FOV 60, HDR off [asset pid 79, level9]. A `FollowRot` copies the scaled camera's world rotation
     into it every LateUpdate. It sits at the world origin and no stock code disables it.
   - `GameManagement/Scenery/GalaxyCube`: scale 10, six quads 5 units from the centre, shader
     `Sprite/Simple Texture (Unlit)`, six 4096² BC7 textures: **128 MiB of VRAM** [asset pids 26-73, sharedassets2].
     `GalaxyCubeControl` sets its rotation to `Planetarium.Rotation · initRot` every LateUpdate and fades its `_Color`
     through a MaterialPropertyBlock every Update.
   - Nothing else in stock is on layer 18. Flight draws in this order: galaxy (−4), scaled (−3), Camera 01 (−1, split
     mode only), Camera 00 (0), FX (2, 3), IVA (3), UI.
2. **One galaxy camera serves flight, map view, the Tracking Station and the Space Center.** In map view and the TS,
   `PlanetariumCamera` drives the scaled camera's GameObject instead of `ScaledCamera` (both scripts sit on it), and
   `FollowRot` follows whichever drives it. The cube is inactive in the main menu, the editor, the loading buffer and the
   mission builder. The main menu has its own sky cube and camera that share the stock materials.
3. **Brightness** is `Lerp(maxGalaxyColor, minGalaxyColor, atmosFade + dayTimeFade + glareFade)`. The scene sets
   `daytimeFadeLimit` to 500 (code default 0.9) [asset pid 170, level9]. So in any air the sky is black by day until the
   sun is about 25° below the horizon, and at night in 0.91 atm or more it stays at 40 %. Map view and the TS zero the
   air terms. DOE rewrites `maxGalaxyColor` every flight frame.
4. **Orientation needs no per-frame code.** Cube-local space is KSP's inertial (Zup) frame with y and z swapped.
   `Planetarium.Rotation` only turns about world +Y, the one spin axis every body shares. A child of the cube is fixed in
   inertial space and turns with the planet. Core directions are galactic (+Z north, right-handed), so
   `local = swizzle(R_sys · g)`. Core's `TripPlanner` assumes `R_sys` = identity today, marked "TBD by owner".
5. **Mods.**
   - TUFX 1.1.0 now adds a `PostProcessLayer` to the galaxy camera and sets its `allowHDR`. Research 04 said TUFX never
     touches it; that is out of date.
   - Scatterer hangs a `ShadowMapCopier` on the galaxy camera and relies on its `OnPreRender`. It renders layer 18 into
     reflection probes using the galaxy camera's mask.
   - DOE writes `maxGalaxyColor` every frame and sets `glareFadeLimit` to 1 once per flight scene.
6. **Core has the near-tier data path:** visible-star query, sprite mapping, angular picker, constellations, colours and
   deep-sky objects, all unit-tested. It has nothing for the far tier (no line-of-sight sky brightness, no face
   rasteriser), no sky frame helper, no home position and no sky sprites for nebulae.
7. **Measured: naked-eye stars keep coming from farther out.**

   | Resolve half-width | Stars to mag 6.5 | Median distance | Cold query (.NET, 1 thread) |
   |---|---|---|---|
   | 128 ly (125 sectors) | 1 284 | 116 ly | 0.36 s (includes JIT) |
   | 256 ly (729 sectors) | 2 679 | 200 ly | 0.77 s |
   | 512 ly (4 913 sectors) | 5 804 | 375 ly | 4.6 s |

   Any fixed resolve radius leaves many visible stars unresolved. To mag 8 the counts are 3 611, 8 696 and 18 757.

### Recommendations

1. **Keep the stock `GalaxyCube` and `GalaxyCubeControl`.** Swap the materials on the six PSystem face renderers for our
   far-tier material; it keeps `_Color`, so stock fades it for us. Add our star and nebula renderers as children of the
   cube. Add no camera. Never change the galaxy camera's depth, mask or enabled state.
2. **Draw with MeshRenderers on layer 18:** ZWrite Off, ZTest Always, explicit queues (far tier, then nebulae, then
   stars), additive, `ColorMask RGB`. Renderers also reach Scatterer's reflection pass; `DrawProcedural(..., camera)` would not.
3. **Copy the fade, never drive it.** Each frame read `_Color` back from one stock face with `GetPropertyBlock` and apply
   it to our layers. Never write `maxGalaxyColor` or `glareFadeLimit`.
4. **One `SkyFrame` in Core** for the sky and for `TripPlanner`/`ArrivalAiming`: `R_sys` per system (owner decision) and
   the swizzle. The sky root's `localRotation` is `R_sys`; vertices store swizzled galactic directions.
5. **Pick with `ScaledCamera.Instance.galaxyCamera.ScreenPointToRay`.** It has the view rotation and FOV in every scene
   that shows the sky.
6. **Far tier built by Core on a worker:** integrate light from the resolve radius outward, add hash-placed faint stars,
   encode BC1 with the existing `Imaging/Dxt`. 2048² BC1 faces cost 16 MiB with mips (stock: 128 MiB). Cache per bake
   cell, because the band hardly changes over hundreds of light-years. A GPU bake is an optimisation for later.
7. **Near tier from `VisibleStarQuery`** at system load on a worker: resolve 256-512 ly (probe 9), limit 6.5-8 mag,
   3 k-19 k stars. Then it is fixed: stars do not move measurably within a system (§4.4).
8. **No change in the main menu and editor.** Our objects inherit the cube's inactive state there.

**Owner decisions:** the `R_sys` policy (§4.3), the home position (§4.2), the resolve radius (§5.3), and whether to
replace the stock background or keep it for TextureReplacer users (§3.2).

---

## 1. Camera stack per scene

### 1.1 The cameras

PSystem cameras are in `level9` under `GameManagement`, which `DatabaseGameObject.Awake` makes `DontDestroyOnLoad`
(`acs/DatabaseGameObject.cs`). They exist in every scene after the game starts. Values are prefab values; runtime changes
are noted.

| Camera (GameObject) | Owner | Depth | Clear | Culling mask | Near / far | Notes |
|---|---|---|---|---|---|---|
| `Scenery/GalaxyCamera` [pid 79] | `ScaledCamera.galaxyCamera` [pid 169] | −4 | Solid (0,0,0,0) | 18 SkySphere | 0.1 / 20 | FOV 60, HDR off, `FollowRot` [pid 171] |
| `Camera ScaledSpace` [pid 78] | `ScaledCamera` and `PlanetariumCamera` (same GO) | −3 | Depth | 9 Atmosphere, 10 Scaled Scenery | 0.2 / 1e9 | FlareLayer; map view adds layer 31 when zoomed in (`acs/MapView.cs:818,869`) |
| `Camera LocalSpace/Camera 01` [pid 76] | `FlightCamera.cameras[1]` | −1 | Depth | 0,1,4,13,15,17,19,23,28 | 397 / 750 000 | inactive on D3D11 |
| `Camera LocalSpace/Camera 00` [pid 77] | `FlightCamera.cameras[0]` = `mainCamera` | 0 | Depth | same | 0.21 / 400; far 750 000 on D3D11 | FlareLayer, HighlightingSystem |
| `Camera` [pid 75] | `LoadingBufferMask` | 100 | Solid black | 1 | 0.3 / 1000 | loading screens only (`acs/LoadingBufferMask.cs:124,132`) |

Scene-file cameras:

| Scene | Camera | Depth | Clear | Mask | Near / far |
|---|---|---|---|---|---|
| FLIGHT (`level7`) | `FXLogic/FXDepthCamera` | 2 | Nothing | 0, 17 | 0.55 / 300 |
| FLIGHT | `FXLogic/FXCamera` | 3 | Nothing | 0, 17 | 0.55 / 300 |
| FLIGHT | `internalSpace/InternalCamera` (off until IVA) | 3 | Depth | 16, 20 | 0.01 / 50 |
| MAINMENU (`level2`) | `MainMenuGalaxy/SkySphere Cam` | −4 | Skybox | 18 | 0.01 / 6 |
| MAINMENU | two `Landscape Camera`s | −1 | Depth | all but 11-13 / 0, 15 | 0.3 / 200 000 |
| MAINMENU | `SceneUI/CanvasCamera` | 11 | Nothing | 5 | ortho |
| EDITOR (`level6`) | `Main Camera/sceneryCam` | −2 | Skybox | 15 | 0.5 / 1200 |
| EDITOR | `Main Camera` | −1 | Nothing | 0, 1, 16 | 0.5 / 1200 |
| EDITOR | `markerCam`, `CargoCamera` | 1 | Depth / Nothing | 2, 11 / 1 | 0.3-0.5 / 1000-1200 |
| SPACECENTER (`level5`), TRACKSTATION (`level8`) | none: they use the PSystem cameras | | | | |

Map view creates three more at runtime (`acs/MapView.cs:582-605`, `:511-512`):
- `Canvas Camera ` (vector lines): clear Depth, mask layer 31, orthographic, HDR off, default depth.
- `MapFX Camera 88` and `89`: depth 88 and 89, mask layer 24 MapFX, clear Depth, near/far 0.3/1e4 and 1e4/1e10. They are
  children of the planetarium camera.

**Layer names** (TagManager, `globalgamemanagers`): 0 Default, 1 TransparentFX, 2 Ignore Raycast, 4 Water, 5 UI,
8 PartsList_Icons, 9 Atmosphere, 10 Scaled Scenery, 11 UIDialog, 12 UIVectors, 13 UI_Mask, 14 Screens, 15 Local Scenery,
16 kerbals, 17 EVA, 18 SkySphere, 19 PhysicalObjects, 20 Internal Space, 21 Part Triggers, 22 KerbalInstructors,
23 AeroFXIgnore, 24 MapFX, 25 UIAdditional, 26 WheelCollidersIgnore, 27 WheelColliders, 28 TerrainColliders,
29 DragRender, 30 SurfaceFX, 31 Vectors. Layers 3, 6 and 7 are unnamed.

### 1.2 What each scene switches on

`PSystemSetup.OnLevelLoaded` (`acs/PSystemSetup.cs:2169-2215`) calls one `SetX` per scene:

| Scene | Galaxy cube | `ScaledCamera` script | Planetarium camera | Flight cameras | Source |
|---|---|---|---|---|---|
| MAINMENU | off | off | deactivated | off | `:2256-2299` |
| SPACECENTER | on | on | deactivated | on; `FlightCamera.enabled` false, `SpaceCenterCamera2` nests its transform | `:2301-2390`, `acs/SpaceCenterCamera2.cs:171-175` |
| FLIGHT | on | on | deactivated | on | `:2399-2440` |
| TRACKSTATION | on | off | activated | off | `:2442-2485` |
| EDITOR | off | off | deactivated | off | `:2487-2543` |
| LOADINGBUFFER | off | off | deactivated | off | `:2545-2560` |
| MISSIONBUILDER | off (via `SetMainMenu`) | on | | | `:2392-2397` |

- **Map view inside FLIGHT** (`MapView.enterMapView`, `acs/MapView.cs:1298-1330`): activates the planetarium camera,
  enables the vector and MapFX cameras, sets `ScaledCamera.Instance.enabled = false`, and calls
  `CameraManager.SetCameraMap`. That resets the scaled and galaxy FOV to 60 and disables the flight cameras
  (`acs/CameraManager.cs:467-469`). `exitMapView` reverses it (`acs/MapView.cs:1455-1490`).
- **IVA:** `InternalCamera` writes its pose into `FlightCamera.fetch.transform` and calls `FlightCamera.SetFoV`
  (`acs/InternalCamera.cs:472-474`). The scaled and galaxy cameras follow, so the sky shows through windows. Camera 00's
  near plane drops to 0.1 (`acs/FlightCamera.cs:2637-2680`).
- **The galaxy camera is never disabled.** No stock code writes `galaxyCamera.enabled`; the only uses are the FOV setters
  (`acs/ScaledCamera.cs:56-66`). In the main menu and editor it still clears the screen, and the scene's own Skybox-clearing
  camera overwrites it. In the main menu it shares depth −4 with `SkySphere Cam`; which renders first is not specified.
  This does not matter while our objects are inactive there.
- **`GalaxyCubeControl.Instance` is never null after startup.** `SetEnabled(false)` only deactivates the GameObject
  (`acs/GalaxyCubeControl.cs:55-59`). The main menu's own cube has no `GalaxyCubeControl`, which is what research 04 heard.

### 1.3 Execution order

From MonoScript `m_ExecutionOrder` [asset, globalgamemanagers.assets]: Planetarium −104, OrbitDriver −100,
FloatingOrigin 21, FlightCamera 30, PlanetariumCamera 300, ScaledSpace 500, Sun 540, SunFlare 541, ScaledCamera 550,
**GalaxyCubeControl 551, FollowRot 1000**. Everything else is 0.

In LateUpdate the chain is: the flight or planetarium camera moves (30 or 300), `ScaledCamera` copies the flight pose
(550, `acs/ScaledCamera.cs:68-89`), the cube takes `Planetarium.Rotation` (551), and `FollowRot` copies the scaled
camera's rotation into the galaxy camera (1000). There is no one-frame lag. Code that needs the final sky pose must run
after 1000 or in a camera callback.

### 1.4 Field of view, clip planes, graphics API

- **FOV.** `FlightCamera.SetFoV` sets Camera 00/01 and calls `ScaledCamera.SetFoV`, which sets the scaled and galaxy
  cameras (`acs/FlightCamera.cs:2426-2448`, `acs/ScaledCamera.cs:56-60`). The flight range is 20-160°
  (`fovMin`/`fovMax` [asset pid 165, level9]). Map view forces 60. `EnableCamera` writes the flight cameras' FOV without
  calling `ScaledCamera` (`acs/FlightCamera.cs:2244-2280`), so the two can differ until the next `SetFoV` (minor).
- **"310" (research 04) does not exist.** Camera 00 is 0.21/400 in the prefab and gets far 750 000 on D3D11.
  Camera 01 is 397/750 000 (`acs/FlightCamera.cs:337-381`).
- **Split or unified.** `GameSettings.GraphicsVersion` is D3D11 only when the device string contains "direct3d 11" or
  "directx 11", OGL when it contains "opengl", and otherwise keeps its default D3D9 (`acs/GameSettings.cs:23,1655-1705`).
  So D3D12, Vulkan and Metal take the split two-camera path, like OpenGL. None of this touches the galaxy camera.

---

## 2. The stock skybox

### 2.1 Objects and assets

| Object | Value | Source |
|---|---|---|
| `GalaxyCube` | layer 18, scale 10, identity rotation, at the origin under `Scenery` | [asset pid 15, level9] |
| Faces `XN XP YN YP ZN ZP` | 4-vertex quads, 100 × 100 units at ±50 from the centre; child scale 0.01, rotation −90° about X → faces 5 world units out, cube edge 10 | [asset pids 2, 4-7, 12, level9]; meshes [pids 78, 88, 93, 97, 99, 101, sharedassets2] |
| Renderers | no shadow casting or receiving; motion vectors "per object" | same |
| Materials | one per face, `_Color` (1,1,1,1), `_MainTex` = one `GalaxyTex_*` | [asset pids 4-9, sharedassets2] |
| Shader | `Sprite/Simple Texture (Unlit)`: `_Color` "Main Color", `_MainTex` "Base (RGB)", fog variants, DX11 and GLSL 150 programs. No `Queue` tag string found, so Geometry (2000) is assumed. | [asset pid 128, sharedassets2] |
| Textures | `GalaxyTex_{Positive,Negative}{X,Y,Z}`: 4096², BC7, 13 mips, not readable, 22 369 648 bytes each, **134.2 MB (128 MiB) for six** | [asset pids 26, 28, 34, 53, 58, 73, sharedassets2] |

- **Angular resolution:** 4096 texels per 90°, 1.3 arcmin per texel. At 60° FOV and 1080 px a screen pixel is 3.3 arcmin,
  so the stock sky is about 2.5× oversampled.
- **Face naming is inverted.** After the −90° X rotation, the `XN` quad sits on +X and carries `GalaxyTex_NegativeX`.
  The same holds for every face: `PositiveY` is on −Y (the bottom), `NegativeY` on +Y. That matches the TextureReplacer
  note in research 04 §1.3. The quads' UVs were not read; do not depend on them (§3.2).
- **The main menu cube** (`level2`, `MainMenuGalaxy/GalaxyCube` [pid 204]) uses the same six materials and meshes at
  scale 1, seen by `SkySphere Cam` (far 6) [pid 205], whose `FollowRot` follows a `Landscape Camera` [pid 2405].
- **The stock textures stay resident in every scene**, because the persistent PSystem cube references them.

### 2.2 Orientation

- `Start` caches `initRot = transform.rotation` once (`acs/GalaxyCubeControl.cs:61-67`). The prefab rotation is identity
  and nothing writes it before `Start`, so `initRot` is identity.
- `LateUpdate`: `transform.rotation = Planetarium.Rotation * initRot` (`:261-264`), every frame, order 551.
- `Planetarium.Rotation` is written only by `CelestialBody.CBUpdate` while the dominant body has `inverseRotation`
  (`acs/CelestialBody.cs:1018-1023`), which runs from `Planetarium.FixedUpdate` (`acs/Planetarium.cs:306-336`). The sky
  therefore steps at the physics rate, in step with the planet. Outside inverse rotation the value is frozen at its last
  angle and the planet's own transform turns instead (`:1002-1016`).
- `Planetarium.Rotation = Inverse(Zup.Rotation).swizzle` with `Zup = PlanetaryFrame(0, 90, inverseRotAngle)`
  (`acs/Planetarium.cs:268-269`). Worked through `SetFrame` (`:30-41`), that frame is a pure rotation about Zup's z axis.
  `swizzle` is `(−x, −z, −y, w)` (`acs/UnityEngine/QuaternionD.cs:51`), which turns a Zup rotation into the same rotation
  in Unity's y-up axes. So **`Planetarium.Rotation` only ever turns about world +Y**, and `Planetarium.up` stays (0,1,0)
  (`acs/Planetarium.cs:204`). Derived from the code; probe 2 confirms it.
- **`tgt`** is the scaled camera [asset pid 170 → 78, level9]. It supplies the view direction for the glare fade and the
  position for the air terms. It is not used for orientation.

### 2.3 Brightness

`Update` (`acs/GalaxyCubeControl.cs:103-259`), every frame, computes three fades and writes
`_Color = Color.Lerp(maxGalaxyColor, minGalaxyColor, atmosFade + dayTimeFade + glareFade)` into one
MaterialPropertyBlock on all six face renderers (`:243-248`). `Color.Lerp` clamps the sum to 1.

Serialized values [asset pid 170, level9]: `minGalaxyColor` (0,0,0,1), `maxGalaxyColor` (1,1,1,1), `atmosFadeLimit` 0.6,
`glareFadeLimit` 0.6, **`daytimeFadeLimit` 500** (code default 0.9), `airPressureFade` 1.1, `glareFadeLerpRate` 0.05,
`sunRef` = the `Sun` on `SunLight` [pid 167], `tgt` = the scaled camera [pid 78].

| Term | Formula | Effect |
|---|---|---|
| Glare | If the ray from the scaled camera to `ScaledSun.Instance` reaches it (`LineOfSightToSun`, `:266-300`): angle between the view and the sun. Inside the half-FOV, target `glareFadeLimit`; outside, ramps to 0 over the next 10° (`:121-154`). Lerps 5 % per frame toward the target, so it depends on frame rate. | Up to 60 % darker with the sun in view (100 % under DOE). |
| Day | `p` = static pressure at the camera in atm (`kPa × 0.009869`). `s` = clamp01((sun zenith angle − 75°) × 0.025). `dayTimeFade = p × Lerp(500, 0, s)` (`:203-233`). | With p = 1 the sky is black until the sun is ≥ 114.9° from zenith (25° below the horizon). At p = 0.002 (high in Kerbin's air) the day term is still ≥ 1 when the sun is high. |
| Air | `atmosFade = Lerp(0, 0.6, p × 1.1)` (`:234`) | Night sky at 40 % in ≥ 0.91 atm (the lerp clamps), 64 % at 0.55 atm, 95 % at 0.07 atm. |

In TRACKSTATION, and in FLIGHT with map view open, the day and air terms are zeroed (`:161-201`); glare still applies.
All pressure maths reads the body under the scaled camera, so generated atmospheres need no extra work.

### 2.4 Who writes what each frame

| Value | Writer | When | Source |
|---|---|---|---|
| Cube rotation | `GalaxyCubeControl.LateUpdate` | every frame (order 551) | `acs/GalaxyCubeControl.cs:261-264` |
| Faces' `_Color` (MPB) | `GalaxyCubeControl.Update` | every frame | `:243-248` |
| `Planetarium.Rotation` | `CelestialBody.CBUpdate` (inverse rotation only) | every physics step | `acs/CelestialBody.cs:1018-1023` |
| `sunRef.sunDirection` | `Sun.LateUpdate` | every frame (540; the cube reads last frame's) | `acs/Sun.cs:177-179` |
| Galaxy camera rotation | `FollowRot.LateUpdate` (copies `Camera ScaledSpace`) | every frame (1000) | `acs/FollowRot.cs:13-51` |
| Galaxy camera FOV | `ScaledCamera.SetFoV` / `ResetFoV` | on change | `acs/ScaledCamera.cs:56-66` |
| `maxGalaxyColor` | DOE `DarkenSky.Update` (flight only) | every frame; restores the cached value in map view | `DOE/DarkenSky.cs:58-107` |
| `glareFadeLimit` | DOE `DarkenSky.Start` → 1 | once per flight scene | `DOE/DarkenSky.cs:28-45` |
| Galaxy camera `allowHDR` | TUFX `ApplyProfile` | on profile apply | `TUFX/TexturesUnlimitedFXLoader.cs:451-455` |
| `sunRef` | nobody in stock (serialized). M2 retargets `Sun.sun`, so `sunRef.sunDirection` follows the active star. | | research 11 §3.3 |

### 2.5 Unused classes

- **`GalaxyCameraControl`** (`acs/GalaxyCameraControl.cs`) is on no scene object (scan of every `level*` and `*.assets`
  file). Its `Instance` is always null.
- **`SkySphereControl`** is on no scene object either. That settles research 11 §3.4's open item: only
  `GalaxyCubeControl.sunRef` is live.

---

## 3. Getting our sky in

### 3.1 What the galaxy camera draws

- Only layer 18, and in stock only the six faces. They are opaque (queue 2000 assumed) and probably write depth at 5 to
  8.7 units. The camera clears colour and depth first.
- Renderers on layer 18 anywhere in the world would draw too; the camera sits at the origin and never moves. Floating
  origin shifts bodies and vessels, not `Scenery` (`acs/FloatingOrigin.cs:468-821`).
- Usable depth range is 0.1 to 20. Scatterer's reflection pass copies the probe's clip planes, 0.1 to 110 000
  (`acs/FlightReflectionProbe.cs:37-38`), so radius 4-5 is safe for both.

### 3.2 Replace or overlay

| Option | How | For | Against |
|---|---|---|---|
| **A. Swap materials on the six PSystem faces** (recommended) | `renderer.sharedMaterial = ours` on the faces under `GalaxyCubeControl.Instance` | Brightness and rotation keep working; the main menu cube (separate renderers) stays stock; 6 draw calls as today | Our shader must honour `_Color`. TextureReplacer skyboxes are bypassed (they stay on the stock materials). |
| B. Hide the faces, add our own cube | `renderer.enabled = false`, new child mesh | Full control of geometry | We must copy the fade ourselves (we do anyway for stars) |
| C. Overlay only | keep the stock textures, add stars on top | Keeps TextureReplacer skyboxes | Stock band does not match our galaxy |

- Ship A, with C behind a setting ("Keep the stock sky background").
- **Do not change the stock materials.** They are shared with the main menu, and TextureReplacer rewrites their textures
  at every scene start.
- **Use a cubemap sampled by direction**, not the stock quad UVs. The face shader can rebuild the direction from the
  object-space vertex position, so the stock quads work whatever their UV layout.
- **A swap may free 128 MiB.** After it, only the main menu's scene objects reference the stock materials, and every scene
  change runs `Resources.UnloadUnusedAssets` (`acs/HighLogic.cs:845,883`). The textures would then unload outside the main
  menu and reload with it. Hold no C# reference to them. **UNVERIFIED**, probe 4. Restore the stock look for a save
  without a galaxy by taking the materials from the main menu cube's renderers.

### 3.3 Composition with the scaled and local cameras

Every later camera clears depth only or nothing, so the frame is painted in camera order:

1. **Galaxy (−4):** clear, then the far tier, nebulae and stars.
2. **Scaled (−3):** planets (layer 10, opaque) cover the sky completely. Atmosphere shells (`AtmosphereFromGround`,
   layer 9) blend over it, so stars show through a thin limb as in stock. The star's scaled body covers the sky behind
   it. The sun flare is a Unity `LensFlare` on the `SunFlare` object (layer 10) [asset pid 11, level9], drawn by a camera
   with a `FlareLayer`; the scaled camera has one and the galaxy camera has none. So the flare lands on top of the stars.
3. **Local (−1, 0):** terrain, parts and Kerbals cover everything behind them.

No stock path can draw a star in front of a planet or terrain. The only coupling to copy is the fade: stock dims the sky
by `_Color`, and our separate star and nebula renderers must apply the same factor (§3.5). From the ground by day the sky
colour is the atmosphere shell over a black galaxy; our stars must go black too, and reading the MPB does that.

Scatterer: its sky sphere copies the screen and composites over it (`Scatterer/SkySphereScreenCopy.cs`), so our pixels
pass through the same path as the stock cube. Its optional TAA sits on the scaled camera (`Scatterer/Scatterer.cs:164-185`)
and processes the whole colour buffer, sky included. Whether 1-2 px stars smear under it is **UNVERIFIED** (probe 6).

### 3.4 Map view, Tracking Station, Space Center, IVA

- **Map view and TS:** the same galaxy camera and cube. `FollowRot` follows `Camera ScaledSpace`, now moved by
  `PlanetariumCamera`; FOV 60. The fade drops the day and air terms. TUFX makes the scaled camera the primary one there.
- **Space Center:** the cube is on. The sky is black by day and 40 % at night (sea-level air).
- **IVA:** the sky follows the IVA view through `FlightCamera`.
- **Editor and main menu:** the cube is inactive, so children of the cube are inactive too. The galaxy camera still
  clears and is overwritten. Leave both scenes alone; the main menu has no save and no galaxy (ui-design §8).
- **Hand-off:** the swap transaction runs in the Tracking Station (summary §1), which shows the sky. Build the new sky
  there before the transaction ends, or start it at alpha 0 and fade it in. A cross-fade between two built skies is just
  two root objects with opposite alpha.

### 3.5 Recommended object layout

```
GalaxyCube (stock, scale 10, rotation = Planetarium.Rotation)       GalaxyCubeControl: rotation + fade
 ├─ XN..ZP (stock quads)       material swapped → PG far tier (cubemap by direction, _Color honoured)
 └─ PGSky (ours, layer 18, localScale 0.1, localRotation = R_sys)   PGSkyDriver: copies the face _Color each frame
     ├─ Nebulae   MeshRenderer, queue 2990, soft quads, additive
     └─ Stars     MeshRenderer, queue 3000, vertex-expanded quads, additive, 32-bit indices
```

- `localScale 0.1` cancels the cube's scale 10, so `PGSky` works in world units; put geometry at radius 4.
- `PGSkyDriver` reads `_Color` with `GetPropertyBlock` from one stock face in `LateUpdate`, after `Update` wrote it, and
  sets it as a global or material colour. With option C or with faces hidden (option B), stock still writes the MPB to
  hidden renderers, so the readback keeps working.
- Stars: ZWrite Off, ZTest Always, `Blend One One`, `ColorMask RGB`. Pixel size comes from the projection matrix and
  `_ScreenParams` in the vertex shader. That works for any camera that renders the layer, including Scatterer's
  reflection pass (§6).
- `GalaxyCubeControl.Start` cached its renderer list before our objects existed (`acs/GalaxyCubeControl.cs:64`), so
  stock never touches our renderers.

---

## 4. Orientation

### 4.1 KSP's frames

- **Inertial frame (Zup).** Right-handed, z = the common spin axis ("north"); orbital elements are defined in it
  (`acs/Planetarium.cs:30-57`). `Orbit` converts with `Planetarium.Zup.WorldToLocal`/`LocalToWorld`
  (`acs/Orbit.cs:528-529,747-749`); the plugin swaps y and z (`.xzy`) at the Unity boundary.
- **No axial tilt anywhere.** Every body's frame is `PlanetaryFrame(0, 90, angle)`, a rotation about Zup z
  (`acs/CelestialBody.cs:1013-1016`). So every planet in every system shares one celestial pole: world +Y.
- **Cube-local space** is the inertial frame in Unity axes: `local = (c.x, c.z, c.y)` for an inertial vector `c`.
  World = `Planetarium.Rotation · local`, the same rotation that moves orbits when the frame inverse-rotates.

### 4.2 Core's frame and the home system

- **Galactic frame:** `SectorCoord` documents "+Z is galactic north" with the centre at the corner of sectors
  (−1,−1,−1) and (0,0,0) (`Model/SectorCoord.cs:6-10`). `VisibleStar.Direction` is a unit vector in these axes
  (`MapData/VisibleStars.cs:22-23`). The disc rotates counter-clockwise seen from +Z (`Browse/GalacticOrbit.cs:8-13`).
  This is ordinary right-handed maths.
- **No home position.** Nothing maps Kerbol to a generated star. The UI measures from the centre of sector (420, 0, 0),
  about 26 900 ly from the centre, labelled as such (`src/ProceduralGalaxies/UI/GalaxyContext.cs:31-35,208-214`). The
  home sky needs the same origin. Owner decision: keep that point, or place home at a chosen generated star.
- **Travel frame:** `TripPlanner` takes "each system's orbit frame parallel to the galactic sector axes (+z = galactic
  north = system reference north)", marked **TBD by owner** (`Travel/TripPlanner.cs:125-130`). `ArrivalAiming` works in
  the Core orbit frame and converts with `.xzy` (`Travel/ArrivalAiming.cs:3-8`).

### 4.3 The mapping

For a galactic direction `g`:
1. `c = R_sys · g`: inertial (Zup) direction. `R_sys` is a proper rotation (det +1); both frames are right-handed, so
   the sky is never mirrored.
2. `local = swizzle(c) = (c.x, c.z, c.y)`.
3. World = `GalaxyCube.rotation · local`. Stock does this step.

In the layout of §3.5, vertices hold `swizzle(g)` and `PGSky.localRotation = swizzle(R_sys)` (as a Unity quaternion). A
new `R_sys` then needs no mesh rebuild.

**Choosing `R_sys` (owner decision):**

| Policy | Sky | Travel | Cost |
|---|---|---|---|
| Identity (today's `TripPlanner`) | The galactic plane is every planet's equator and every system's ecliptic: the band always runs through the planets and along the celestial equator. | Already consistent. | None. |
| One fixed tilt for the save (e.g. 60°, like the Sun's ecliptic) | Natural-looking band, same in every system. | `ArrivalAiming` must rotate its incoming direction by `R`. | Small. |
| Per system, from the system seed | Each system has its own pole, so constellations turn between systems. | Same rotation per target system. | Small; one function. |

Whatever is chosen, put it in one Core function used by the sky and by `TripPlanner`/`ArrivalAiming`, and test that a
traveller arriving at B comes from the direction where its origin star appears in B's sky. Add a handedness test that
the galaxy turns the same way in the sky and in the galaxy map (research 19).

### 4.4 Picking, labels and time

- **Picking:** `ray = ScaledCamera.Instance.galaxyCamera.ScreenPointToRay(Input.mousePosition)`. In every scene that
  shows the sky, the galaxy camera has the view rotation and FOV (§1.3, §1.4), and its position is the origin. Then
  `g = unswizzle(Inverse(PGSky.transform.rotation) · ray.direction)` and
  `AngularPicker.Pick(g, galaxyCamera.fieldOfView in radians, galaxyCamera.pixelHeight)`.
- **Labels:** `galaxyCamera.WorldToScreenPoint(PGSky.transform.TransformPoint(dir · r))`; discard z < 0.
- **Star motion within a system is negligible.** Co-rotating neighbours 100 ly away differ by about 0.8 km/s
  (220 km/s × 100/27 000). Over the 1e12 s UT ceiling (summary §1) that is 0.085 ly, 0.05° at 100 ly. Use UT-0 positions
  and build the sky once per system.

---

## 5. What Core already has for the sky

### 5.1 Inventory

| File | Provides | Tests |
|---|---|---|
| `MapData/VisibleStars.cs` | `VisibleStarQuery`: brightest N stars to a limiting magnitude from an origin over given sectors; nearest-first sector order with pruning; LRU cache of per-sector photometry (default 512 sectors, about 31 KB each); `RunAsync` on a worker. Output: galactic unit direction, apparent V, sRGB colour, VBID, distance. `MinDistanceLy` skips the origin star. | brute-force match, edge cases (`VisibleStarsAndPickerTests.cs`) |
| `MapData/LodSelector.cs` | Tiers Galaxy / Cloud / Stars / CurrentSystem per cloud cell from distance and view width, with 15 % hysteresis. Defaults: clouds beyond 2048 ly, resolve within 256 ly, resolve while the view is ≤ 400 ly wide. "Use 0 view width for an in-flight sky." | thresholds, hysteresis, updates (`CloudAndLodTests.cs`) |
| `MapData/Photometry.cs` | M_bol, BC_V (Flower 1996 / Torres 2010), M_V, distance modulus, apparent magnitude, max visible distance, flux ratio | Sun, Sirius, relations |
| `MapData/CloudGrid.cs`, `CloudAggregator.cs` | Cells of N³ sectors; per cell expected star count, integrated luminosity, M_V, flux-weighted colour and dominant region, without generating stars; disc and halo `PopulationAverage` | sums, colours, empty cells, perf (8³ cell < 200 ms) |
| `MapData/SpriteMapping.cs` | Magnitude → alpha and size: limit 6.5, 1.5 mag fade-in at 1 px, growing to 3 px at −1.5 | fade and growth, shifted limit |
| `MapData/AngularPicker.cs` | 6 × 64² cube-face bins, 8 × 8-cell cones; brightest star within N px of a ray, ties to the nearer | brute-force match, pixel threshold, perf (20 k stars) |
| `MapData/StarEstimate.cs` | Kind, L, Teff, M_V from a `StarRecord` (main sequence or evolved, matching `SystemGenerator`) | evolved = generator's primary |
| `MapData/StarColor.cs`, `SrgbColor.cs`, `StarColorTable.g.cs` | Blackbody table (256 entries), special kinds, sRGB ↔ linear | table, Sun near white, ordering |
| `MapData/Constellations.cs` | Constellations from a visible-star list: anchors, regions, spanning-tree figures, seeded names | 8 tests |
| `DeepSky/DeepSkyGenerator.cs` | Per sector: emission, reflection and dark nebulae, planetary nebulae and supernova remnants on real remnant stars, open clusters; about 150 globulars galaxy-wide. Position, radius (≤ 200 ly), luminosity, colour, opacity. | 6 tests (`DeepSkyTests.cs`) |
| `Imaging/Dxt.cs` | BC1/BC3 with full mips in `LoadRawTextureData` layout, worker-safe | (P3) |
| `Generation/SectorGenerator.cs`, `SpiralArms.cs` | `ExpectedStarCountQ16(sector)`; exponential disc × arm factor (no separate bulge density) | golden tests |

### 5.2 Measured cost

- Generate and evolve: about 1 ms and 1 290 stars per sector at the fallback home (sector 420, 0, 0). A 4.5 ms per-sector
  first sample includes JIT.
- `VisibleStarQuery` cold: 0.77 s for 729 sectors (256 ly), 4.6 s for 4 913 sectors (512 ly). Warm re-runs take 2-17 ms.
  It runs on one thread; sectors could be built in parallel.
- **Cache size:** the default 512 sectors is smaller than a 256-ly query (729). Size the cache to the query, or drop it
  after the sky is built: 4 913 sectors are about 150 MB of photometry.
- One density sample (`exp` × `SpiralArms.DensityFactor`): 240 ns.

### 5.3 What P5 still lacks

1. **A sky frame** (§4.3) and **a home position** (§4.2).
2. **Far-tier sky brightness.** No line-of-sight integral exists. Needed: light per steradian = ∫ n(s) · L̄ ds from the
   resolve radius outward, with `PopulationAverage` for L̄ and colour, so the sky matches the map's clouds, plus a dust
   term (disc dust and `DarkNebula` opacity).
   - Direct sampling at 240 ns: 6 × 256² texels × 200 steps is about 19 s on one .NET thread. 6 × 128² × 150 steps is
     about 3.5 s.
   - A per-seed emissivity grid (for example 256 × 256 × 32 over the disc) with trilinear lookups would be about 10×
     faster. Cache the faces per bake cell (for example 512 ly): the band hardly changes between nearby systems.
3. **Unresolved bright stars.** §0 finding 7: past the resolve radius, visible stars are not generated. Options:
   - resolve farther (512 ly ≈ 4.6 s cold on .NET);
   - bake hash-placed, non-selectable point stars into the far tier from the luminosity function beyond the radius;
   - both. Recommended: 256-512 ly resolved plus baked points, set after probe 9.
4. **Face rasteriser and encoder:** direction per texel for a cubemap convention, upsampling, sRGB encode, BC1 through
   `Dxt`.
5. **One exposure model** shared by quads and the far tier: one magnitude zero point, so a star smeared into the bake is
   as bright as the same star drawn as a quad. KSP renders in gamma space (§7), so blend in linear and encode sRGB.
6. **Nebula and cluster sprites for the sky:** angular radius `atan(R/d)`, surface brightness from luminosity and area,
   colour; dark nebulae dim the stars behind them. `DeepSkyGenerator` gives the objects, but not this view-dependent
   step. The query also needs a 200-ly sector margin (`DeepSkyGenerator.MaxRadiusLy`).
7. **Nearby targets below the visual limit.** An M dwarf of absolute magnitude 12 at 10 ly shines at about mag 9.4: not
   drawn at limit 6.5-8, but a travel target. Draw "systems within N ly" as markers from a radius query; the per-sector lists in `Browse/` cover most
   of it.
8. **A GPU packer:** star list → vertex arrays (4 vertices per star: swizzled direction, corner, colour, magnitude) built
   on the worker. About 28 B per vertex, 2.2 MB for 20 k stars.

---

## 6. Mod interactions

| Mod | What it does to the sky (decompiled) | Rule for us |
|---|---|---|
| **TUFX 1.1.0** | `SetCameraHDR` adds a `PostProcessLayer` and sets `allowHDR` from the profile on the galaxy camera (`TUFX/TexturesUnlimitedFXLoader.cs:416-422,451-455`), and on the scaled, main and IVA cameras. The scaled camera is primary in map view and the TS. With HDR bloom it sets `QualitySettings.antiAliasing = 0`. | Expect an HDR target: clamp star output or accept bloom. No MSAA: use analytic edges. Never remove components from the galaxy camera. |
| **Scatterer 0.0878** | `ShadowMapCopier` is added to the galaxy camera's GameObject; its `OnPreRender` removes a light command buffer, using the galaxy camera as the first camera of the frame (`Scatterer/ShadowMapCopier.cs:33,100`). `ReflectionProbeFixer` renders the galaxy camera's mask from its position into each reflection probe (`Scatterer/ReflectionProbeFixer.cs:28-40`). Optional TAA on the scaled camera (`Scatterer.cs:164-185`); `antiAliasing = 0` (`:120`). Cameras found by name (`:358-360`). | Keep the galaxy camera enabled, first and on its mask. Draw with renderers so the reflection pass sees our sky. Name nothing "Camera ScaledSpace", "Camera 00" or "Camera 01". |
| **DOE 2.2.0.2** | `DarkenSky` (`KSPAddon` Flight): `Start` caches `maxGalaxyColor` and `glareFadeLimit`, then sets `maxGalaxyColor` to its `maxBrightness` and `glareFadeLimit` to 1 (`DOE/DarkenSky.cs:28-45`). `Update` writes `maxGalaxyColor` every frame from body sizes and angles, and restores the cached value in map view (`:58-107`). `OnDestroy` restores it. `FlareDraw` reads `maxGalaxyColor.r` (`DOE/FlareDraw.cs:287`). | Never write either field. Reading the faces' MPB colour gives us DOE's dimming for free. |
| **Principia** | Not available here. Research 04: it rewrites the cube and galaxy camera rotation in pre-cull. | Refused by the project, so moot. If ever allowed: parent to the cube and never write its rotation. |
| **TextureReplacer** | Research 04: swaps `GalaxyTex_*` in every material at scene start. | Option A bypasses it (it keeps working on the main menu cube). Offer option C for skybox-pack users. |
| **Kopernicus** | Research 04: rebinds `sunRef`. | Refused by the project. |

What stock writes, so we know what they override: §2.4. The only stock writer of `maxGalaxyColor` and
`glareFadeLimit` is the scene file; stock code never assigns them.

---

## 7. Budget

### 7.1 Research 04's figures

| Item | Research 04 |
|---|---|
| 100 k star quads, additive, 1-3 px | 0.2-0.5 ms GPU, 1 draw call |
| 200 k stars × 32 B | 6.4 MB |
| Cubemap 6 × 1024² RGBA8 | 25.2 MB, 33.5 MB with mips |
| Cubemap 6 × 2048² RGBA8 | 100.7 MB, 134 MB with mips |
| Total sky per frame | ≤ 1 ms GPU, ≤ 0.3 ms main-thread CPU |
| Bake | ≥ 6 frames, ≤ 4 ms each |

### 7.2 What the decompile and assets add

- **Stock baseline:** the galaxy camera renders once per frame in every scene, at depth −4. The cube costs 6 draw calls, one
  full-screen layer of BC7 sampling and **134.2 MB** of resident texture. A replacement far tier should stay at one
  full-screen layer.
- **Memory of far-tier options** (six faces, full mips):

  | Format | Size |
  |---|---|
  | Stock 4096² BC7 | 134.2 MB |
  | 2048² RGBA8 | 134 MB |
  | 1024² RGBA8 | 33.5 MB |
  | 2048² BC3 | 33.5 MB |
  | **2048² BC1** | **16.8 MB** |
  | 1024² BC1 | 4.2 MB |

  At 60° FOV and 1080 px, 2048² gives 0.8 screen pixels per texel and 1024² gives 1.6. That is fine for diffuse light;
  keep resolved stars as quads.
- **Clip range 0.1-20** and the cube's scale 10 fix the geometry radius (§3.1).
- **FOV 20-160°** (FlightCamera range): size stars in pixels from the projection, never in world units.
- **HDR off by default, on under TUFX; MSAA off under Scatterer and TUFX bloom.**
- **Main thread per frame:** stock already does one raycast and six `SetPropertyBlock` calls. We add one
  `GetPropertyBlock`, one colour write and labels at 10 Hz. Far under 0.3 ms.
- **Build per system (worker):** near tier 0.8-4.6 s on .NET (Mono slower, probe 9); far tier per §5.3. Main thread only
  uploads: six `LoadRawTextureData` + `Apply` of 2.8 MB (2048² BC1 with mips), one face per frame.
- **Star geometry:** 20 k stars → 80 k vertices, so 32-bit indices (`Mesh.indexFormat = UInt32`) or several meshes.
  Bounds are fine as built (all within radius 4 of the origin).
- **Colour space:** PlayerSettings `m_ActiveColorSpace` reads 0 = Gamma [asset, globalgamemanagers]. The offset was
  located by the neighbouring default screen sizes (1280, 720, 600, 450); probe 9 confirms it at runtime. This agrees with
  `docs/ui/ui-design.md` §2.

### 7.3 Corrections to earlier reports

- **04 §1.1:** the render order galaxy, scaled, far, near is confirmed (depths −4, −3, −1, 0). The main menu has four
  cameras, not one. "310" is not a stock clip value.
- **Layers:** 23 is `AeroFXIgnore`, not "ScaledSpaceSun" (04 §1.2, from EVE's enum); 16 is kerbals and 17 EVA (04 §1.2
  quotes TextureReplacer's "17 kerbals"); Water is layer 4, not 3 (07 §1.7).
- **04 §1.3:** stock writes the cube rotation every LateUpdate (order 551); the glare and day fades are in §2.3.
- **04 §2.5 and §5 item 14:** TUFX 1.1.0 does touch the galaxy camera (HDR and a PostProcessLayer).
- **04 §4.1:** the galaxy FOV does follow the flight FOV through `ScaledCamera.SetFoV`.
- **11 §3.4:** no `SkySphereControl` exists in any scene.

---

## 8. In-game probes for P5 step 0

All run on the Almost-Stock instance through the bridge unless noted. Each gives what to log and what decides what.

1. **Camera census.**
   - Log every `Camera.allCameras` entry (name, enabled, depth, clearFlags, cullingMask, near/far, FOV, allowHDR,
     allowMSAA, targetTexture, components) in FLIGHT, map view, IVA, TS, SPACECENTER, EDITOR and MAINMENU. Do it on DX11,
     and on OpenGL or Vulkan if a run is possible.
   - Also list every active renderer on layer 18.
   - Decides: §1 is right. If anything but the cube draws on layer 18, or the galaxy FOV differs from the flight FOV after
     `EnableCamera`, add handling.
2. **Frame check.**
   - In low Kerbin orbit and on the ground (inverse rotation on), and at 500 km (off), log:
     `GalaxyCube.rotation · swizzle(c)` against `Planetarium.Zup.WorldToLocal(c).xzy` for c = x, y, z;
     `GalaxyCube.up` against `Planetarium.up` and `currentMainBody.transform.up`.
   - Draw a test marker at the cube-local direction of Duna, computed as `swizzle(inertial direction)`, at 1×, 1000× and
     during a frame switch.
   - Decides: `local = swizzle(c)` holds and the marker stays on Duna with no lag. If not, fix the formula before any
     sky code.
3. **Fade readback.**
   - Each frame, log the faces' MPB `_Color` beside a replica of §2.3: KSC at noon, dusk and midnight; orbit looking at
     and away from the sun; map view; TS. Repeat with DOE installed.
   - Decides: readback matches stock and DOE, so we read the MPB rather than replicate the formula.
4. **Material swap and memory.**
   - Swap the six PSystem face materials for a test material, then go KSC → Flight → TS → main menu → load.
   - Log `GalaxyTex_*` objects in `Resources.FindObjectsOfTypeAll<Texture2D>()` and
     `Profiler.GetRuntimeMemorySizeLong` per texture, after each scene change.
   - Check the main menu sky is still stock.
   - Decides: whether option A frees the 128 MiB, and that the menu is untouched.
5. **Star layer cost and size.**
   - A `PGSky` child with 20 k and 200 k test quads (ZTest Always, additive). Log frame time A/B against no quads.
   - Screenshot pixel sizes at FOV 20, 60 and 160, in map view, TS and IVA, and at UI scale 100 and 150 %.
   - Decides: the quad count budget and the size formula.
6. **Composition.**
   - Screenshots: orbit across the terminator, the atmosphere limb, the sun in view (flare over stars), a planet
     covering stars; ground at night and twilight. Repeat with Scatterer, TAA on.
   - Decides: whether anything beyond the MPB colour is needed, and whether TAA smears 1-2 px stars.
7. **TUFX HDR.**
   - With TUFX 1.1.0 and an HDR bloom profile (FAK1 or a copy), log `galaxyCamera.allowHDR` and the components on its
     GameObject. Look at the brightest stars.
   - Decides: the clamp level, and that `ColorMask RGB` is safe.
8. **Scatterer.**
   - With Scatterer, check our layer-18 sky shows in reflections on shiny parts, and that `ShadowMapCopier` is still on
     the galaxy camera with shadows correct.
   - Decides: renderers rather than camera-bound procedural draws.
9. **Mono timing and colour space.**
   - On a worker in game, time `VisibleStarQuery` at 256 and 512 ly (cold, then warm), and a far-tier prototype
     (6 × 128² × 150 samples). Log GC counts.
   - Log `QualitySettings.activeColorSpace`.
   - Decides: the resolve radius, the bake resolution, whether to cache bakes on disk, and the colour encoding.
10. **Cubemap upload.**
    - Log `SystemInfo.copyTextureSupport`. `Graphics.CopyTexture` six BC1 `Texture2D` faces with mips into a BC1
      `Cubemap`; time `LoadRawTextureData` + `Apply` per 2048² face. Check whether `Cubemap.SetPixelData` exists in
      2019.4 (**UNVERIFIED**).
    - Decides: cubemap or six face textures, and the per-frame upload slice.
11. **Glare in a foreign system.**
    - Materialize a system, look at the ProxyStar with one of its planets on the line toward Kerbol. Log
      `GalaxyCubeControl`'s private `glareFade` and `lineOfSightToSun` by reflection.
    - Decides: whether to add the optional `LineOfSightToSun` prefix (research 11 §6.1) so glare uses the active star.
