# M2 research: the `Sun` singleton, lights, flare, ambient, skybox, active-star switching

> Written for M2 (2026-11-30) from an ILSpy decompile of KSP 1.12.5 `Assembly-CSharp.dll`. Line references such as `acs/FlightIntegrator.cs:81` point into that decompile, which is not in the repo; regenerate it with `ilspycmd -p -o acs <KSP>/KSP_x64_Data/Managed/Assembly-CSharp.dll`. Plan built on it: `docs/m2-plan.md`.

Scope: KSP 1.12.5 stock code only (ILSpy output). All `file:line` citations are relative to
`/tmp/claude-1000/-home-ayd-Desktop-Procedural-Galaxies/00bb144c-940d-47f0-9e45-cde5f660739b/scratchpad/acs/`
unless they start with `src/` or `docs/` (repo). Decompiler noise (`while(true){switch(n){case 0: continue;}break;}`,
`if (1 == 0)`) has been ignored; the line numbers are the real ones in the `.cs` files.

Labels:
- **Verified (code)**: read directly in the decompile.
- **Inferred (code)**: follows from code with no other explanation, but is not stated anywhere. Confirm with a one-line log.
- **UNVERIFIED (scene data)**: a serialized value or reference in a Unity scene or prefab. The decompile cannot show it.

---

## 0. Headline findings

1. **Retarget the existing Sun; don't clone it.** `Sun.sun` and `SunFlare.sun` are plain public fields
   (`Sun.cs:10`, `SunFlare.cs:10`), set once at PSystem spawn (`PSystemManager.cs:315-316`) and read every frame in their
   `LateUpdate` (`Sun.cs:179,206,218-231`, `SunFlare.cs:63,235`). Every other light consumer holds the Sun's *transform or
   component*: `AtmosphereFromGround.sunLight`, `MaterialSetDirection`, `PQSMod_MaterialSetDirection`, `IVASun`,
   `TimeOfDayAnimation`, and the `sunRef` of `GalaxyCubeControl` and `SkySphereControl`. None of them holds the body.
   So `Sun.Instance.sun = proxy; SunFlare.Instance.sun = proxy;` re-aims every light, the flare, the IVA light,
   the AFG atmospheres, the PQS and scaled shader light direction and the skybox fades on the next `LateUpdate`, with no
   scene reload. Kerbol then lights nothing, because there is only one set of sun lights.
2. **`Planetarium.fetch.Sun` must stay Kerbol.** It is the root of the CBUpdate tree (`Planetarium.cs:324-336,
   393-394,399-442`), of `solarDayLength` (`CelestialBody.cs:1039-1116`) and of `solarLuminosity`
   (`PhysicsGlobals.cs:2878-2937`). M1 confirms it stays Kerbol (`docs/m1-results.md:24`).
3. **06 overstates the need for Publicizer.** `Sun.lgt` is private (`Sun.cs:70`), but the public getter
   `Sun.sunLight` (`Sun.cs:93-102`) returns it. `scaledSunLight` is `protected`, not private (`Sun.cs:26`). It is also
   reachable as the child GameObject `"Scaledspace SunLight"` (`Sun.cs:127,131`).
4. **The light's brightness comes from `scaledSunLight.intensity`.** Each `LateUpdate` overwrites `lgt.intensity`
   with it (`Sun.cs:262,267`), and the IVA light copies `lgt.intensity × 0.9` (`IVASun.cs:91`). Stock never changes it after
   `Start` (`Sun.cs:129`), so stock light intensity does not fall off with distance. Only the flare does (`SunFlare.cs:235`).
5. **Five stock paths stay hard-wired to Kerbol after a retarget** and need small Harmony patches (§6.3):
   - `Sun.GetLocalTimeAtPosition` (`Sun.cs:528`)
   - `AtmosphereFromGround` `lightDot` (`AtmosphereFromGround.cs:253`)
   - `GalaxyCubeControl.LineOfSightToSun` through `ScaledSun.Instance` (`GalaxyCubeControl.cs:266-299`)
   - the physics paths: `FlightIntegrator.sunBody`, `GetFullTemperature`, `solarDayLength`, `solarLuminosity`
   - panel `trackingBody`
6. **The lighting objects persist across scenes, so a scene reload buys nothing for lighting.** `Sun`, `SunFlare`,
   `PSystemSetup`, `DynamicAmbientLight` and `GalaxyCubeControl` are all long-lived (§6.2). A retarget survives scene
   loads. Per-part captures are redone on reload, but they are redone from `Planetarium.fetch.Sun`, which is Kerbol, so a
   reload does not fix them either.

---

## 1. `Sun` (`Sun.cs`, 636 lines; `public class Sun : MonoBehaviour`, `Sun.cs:4`)

### 1.1 Members

| Member | Decl. | Access | Default | Notes |
|---|---|---|---|---|
| `Instance` | `Sun.cs:6` | public static field | – | Set unconditionally in `Awake` (`:106`). Nulled in `OnDestroy` only if `Instance == this` (`:142-175`). |
| `target` | `:8` | public `Transform` | scene | Treated as a **scaled-space** position of the viewer (`:179,206,218`). No code assigns it, so its identity is **UNVERIFIED (scene data)**. It is presumably the scaled camera. Log `Sun.Instance.target.name` once. |
| `sun` | `:10` | public `CelestialBody` | set at spawn | **The body the lights point from.** Assigned only at `PSystemManager.cs:315` (root body). |
| `sunFlare` | `:12` | public `LensFlare` | scene | Brightness written every frame (`:206`), but `SunlightEnabled` always sets `sunFlare.enabled = false` (`:521`). Whether it is the same component as `SunFlare.sunFlare` is **UNVERIFIED (scene data)**. |
| `AU` | `:14` | public double | scene | Metres; used as `AU·InverseScaleFactor` (`:206`). The stock value is **UNVERIFIED**; Kopernicus's prefab uses 13,599,840,256. |
| `sunDirection` | `:16` | public `Vector3d` | – | `(target.position − LocalToScaledSpace(sun.position)).normalized` (`:179`): from the star **toward the viewer**. |
| `sunRotation` | `:18` | public `Vector3d` | – | `sunDirection` rounded to `sunRotationPrecision` decimals (`:201-204`). |
| `brightnessCurve` | `:20` | public `AnimationCurve` | scene | Evaluated at `AU/d` (`:206`). |
| `brightnessMultiplier` | `:22` | public float | 1 | **Owned by `UnderwaterFog`**, which saves, changes and restores it (`UnderwaterFog.cs:508-519,653-664,730-741`). Do not use it for per-star brightness. |
| `useLocalSpaceSunLight` | `:24` | public bool | scene | Gates the scaled light (`:112,207,504`). Stock almost certainly has it `true`, because Scatterer finds `"Scaledspace SunLight"`, which only `Start` creates (06 §1.2). The serialized value itself is **UNVERIFIED**. |
| `scaledSunLight` | `:26` | **protected** `Light` | created in `Start` | Not private (contradicts 06). |
| `localTime` | `:28` | public float | – | Terminator value, written in `LateUpdate` (`:261,266`). |
| `fadeStart` / `fadeEnd` | `:30` / `:32` | public float | 0 / 0.1 | Terminator fade widths. |
| `mainBody`, `targetAltitude`, `horizonDistance`, `horizonAngle`, `horizonScalar`, `dayNightRatio`, `fadeEndAtAlt`, `fadeStartAtAlt` | `:34-48` | private | – | Per-frame scratch values. `horizonDistance` is declared but never written. |
| `shadowBiasSpaceCentre`, `shadowBiasFlight` | `:50`, `:52` | public | 1, 0.125 | Applied on `onGameSceneLoadRequested` (`:614-635`). |
| `shadowNmlBias*` (5 fields) | `:54-62` | public | 0.4 / 1 / 2 / 2000 / 15000 | Normal bias against camera distance (`:289-334`). |
| `sunRotationPrecision`, `…MapView`, `…Default` | `:64-68` | public int | 12 | |
| `lgt` | `:70` | **private** `Light` | `GetComponent<Light>()` in `Awake` (`:107`) | Exposed by **public `sunLight { get; }`** (`:93-102`). |
| `showCascade*`, `shadowCascadeCamDist*` | `:72-82` | public | – | Shadow cascade splits (`:336-485`). |
| `camDistance`, `processSunBias`, `processShadowCascades` | `:84-91` | private `[SerializeField]` | –, true, true | |

Methods:
- `protected virtual Awake/Start/OnDestroy` (`:104,110,142`)
- `private LateUpdate` (`:177`), which is not virtual
- `public SunlightEnabled(bool)` (`:501`)
- `public virtual GetLocalTimeAtPosition`, three overloads (`:524,570,592`); the two lat/lon overloads delegate to the `Vector3d` one (`:589,611`)
- `public GameSceneLoadRequested(GameScenes)` (`:614`)

Stock has no subclass of `Sun` or `SunFlare`: grep finds no `: Sun` or `: SunFlare` in the decompile.

### 1.2 Lifecycle

- **`Awake`** (`:104-108`): `Instance = this; lgt = GetComponent<Light>();`. This is unconditional, so any clone of the Sun
  GameObject steals `Sun.Instance`.
- **`Start`** (`:110-140`): returns at once unless `useLocalSpaceSunLight` is set. Otherwise it creates
  `new GameObject("Scaledspace SunLight")` with a directional `Light`. That light copies `lgt.intensity` and `lgt.color`
  once (`:129-130`), is parented to the Sun with identity local rotation (`:131-133`) and gets `cullingMask = 1024`
  (layer 10, "Scaled Scenery") (`:134`). `Start` also removes layer 10 from `lgt` (`lgt.cullingMask ^= 0x400`, `:135`), enables
  `lgt` (`:136`) and subscribes `GameSceneLoadRequested` (`:137`).
- **`LateUpdate`** (`:177-499`), every frame:
  1. Sets `sunDirection` from `sun` (`:179`), rounds it (`:180-204`) and sets **`transform.forward = sunRotation`**
     (`:205`). The scaled light follows as a child (`:131-133`).
  2. Sets `sunFlare.brightness = brightnessMultiplier · brightnessCurve(AU_scaled / d_scaled)` (`:206`).
  3. If `useLocalSpaceSunLight` is set (`:207`):
     - It sets `mainBody = FlightGlobals.currentMainBody` (`:219`).
     - If `mainBody` is non-null and `mainBody != sun` (`:220-231`), it computes the horizon terminator from
       `mainBody.Radius` and the camera altitude (`:242-260`). It then sets
       `localTime = dot(−up, forward)` and
       `lgt.intensity = Lerp(0, scaledSunLight.intensity, InverseLerp(fadeEndAtAlt, fadeStartAtAlt, localTime))`
       (`:261-262`).
     - Otherwise it sets `localTime = 1; lgt.intensity = scaledSunLight.intensity` (`:266-267`).
  4. In flight with D3D11, it sets the shadow normal bias and cascades from `FlightCamera.fetch.Distance` (`:271-493`).
     Otherwise it sets `lgt.shadowNormalBias = 0.9` (`:498`).
- **`SunlightEnabled(state)`** (`:501-522`): sets `lgt.enabled = state`, and `scaledSunLight.enabled = state` if
  `useLocalSpaceSunLight` is set. It **always sets `sunFlare.enabled = false`** (`:521`).

### 1.3 Which body the lights point at, and how it is chosen

`Sun.sun`, assigned in exactly one place: `PSystemManager.SpawnBody` for the body with `parent == null`, the root of
`systemPrefab` (`PSystemManager.cs:304-317`). The same branch sets `sunFlare.sun` and `Planetarium.fetch.Sun`.
`SpawnBody` runs once, from `PSystemManager.Start → SetupPSystem` (`PSystemManager.cs:169-171,246`). `PSystemManager` is
`DontDestroyOnLoad` (`PSystemManager.cs:118-129`). Nothing else writes `.sun` (grep: only `PSystemManager.cs:315-316`).
Its only readers are `Sun.LateUpdate` and `CometVFXController.cs:896` (through `SunFlare.Instance.sun`).

---

## 2. The Unity lights in a flight scene

| Light | Where it comes from | Direction | Intensity | Colour |
|---|---|---|---|---|
| **Local sun light** (`Sun.lgt`; Scatterer finds its GameObject as `"SunLight"`, 06 §1.2; the name is scene data) | `GetComponent<Light>()` on the Sun GO (`Sun.cs:107`). Culls everything except layer 10 (`Sun.cs:135`). Casts the shadows (`Sun.cs:314-333,493,498,629-634`). | `Sun.transform.forward = rounded sunDirection` (`Sun.cs:205`), so from `Sun.sun` toward `target` | `scaledSunLight.intensity` × terminator fade (`Sun.cs:256-262`), or the full value when `mainBody` is null or equals `sun` (`:266-267`) | Scene value; no code writes it |
| **Scaled-space light** (`Sun.scaledSunLight`, GO `"Scaledspace SunLight"`) | Created in `Sun.Start` (`Sun.cs:127-136`). `cullingMask = 1024`, layer 10 only (`:134`). | Child of the Sun with identity local rotation, so the same direction (`:131-133`) | Set once from `lgt.intensity` at `Start` (`:129`). **Stock never changes it again** (grep: no writer outside `Sun.cs:129`). | Copied once from `lgt.color` (`:130`) |
| **IVA light** (`IVASun`) | `IVASun.Start`: `ivaLight = GetComponent<Light>()`. `sunT` defaults to `Sun.Instance.transform` (`IVASun.cs:13-31`); `lclLight = sunT.GetComponent<Light>()`, which is `lgt` (`:44`). | `rotation = InternalSpace.WorldToInternal(sunT.rotation)` every `LateUpdate` (`IVASun.cs:68`) | `lclLight.intensity · intensityScalar` (0.9) (`IVASun.cs:11,91`) | Scene value; no code writes it |
| **Lens flare** (`SunFlare.sunFlare`) | `SunFlare` GO | `SunFlare.transform.forward = sunDirection`, from `SunFlare.sun` (`SunFlare.cs:63-64`) | `brightnessMultiplier · brightnessCurve(AU/d)` (`SunFlare.cs:235`) | `LensFlare.color` (scene value) |
| Ambient (not a Light) | `RenderSettings.ambientLight`, see §3.2 | – | – | – |

Every scene load also runs `PSystemSetup.OnLevelLoaded`, a `SceneManager.sceneLoaded` handler (`PSystemSetup.cs:511,2164-2166`), which re-applies:
- `Sun.Instance.SunlightEnabled(true/false)` (`PSystemSetup.cs:2264-2279` main menu off, `2311-2326` KSC on, `2407-2422` flight on, `2451-2466` TS on, `2495-2510` editor off, `2553` disabled)
- `SunFlare.Instance.SunlightEnabled` (`:2281-2292`, `2328-2339`, `2424-2435`, `2468-2479`, `2512-2523`)
- `DynamicAmbientLight.Instance.disableDynamicAmbient`: `false` only in flight (`:2437`)
- `GalaxyCubeControl.Instance.SetEnabled` (`:2261,2307,2404,2448,2492,2550`)

So **anything that disables Kerbol's light by toggling `enabled` is undone on every scene load**.

Other per-frame consumers of the Sun **transform**. All of them follow a retarget automatically:
- `AtmosphereFromGround.sunLightDirection = sunLight.transform.TransformDirection(−forward)` (`AtmosphereFromGround.cs:213`). `sunLight` is the Sun GO, set once per body at spawn (`PSystemManager.cs:469-483`).
- `MaterialSetDirection`, on scaled bodies: `target` defaults to `Sun.Instance.transform` at `Start` (`MaterialSetDirection.cs:19-50`) and is written into `_sunLightDirection` every `Update` (`:55-74`).
- `PQSMod_MaterialSetDirection.OnUpdateFinished`: `Sun.Instance.transform.forward` (`PQSMod_MaterialSetDirection.cs:15-47`).
- `TimeOfDayAnimation`, the KSC emissives: `target` defaults to `Sun.Instance.transform` (`TimeOfDayAnimation.cs:180-208`); `dot` is taken in `LateUpdate` (`:236-289`).

---

## 3. `SunFlare`, `DynamicAmbientLight`, skybox

### 3.1 `SunFlare` (`SunFlare.cs`, 242 lines)

**Members:**
- `static Instance` (`:6`)
- public `target` (`:8`), `sun` (`:10`), `sunFlare: LensFlare` (`:12`), `AU` (`:14`), `sunDirection` (`:16`), `brightnessCurve` (`:18`), `brightnessMultiplier = 1` (`:20`)

**Methods:**
- `protected virtual Awake`: `Instance = this` (`:22-25`), unconditional, like `Sun`
- `OnDestroy`: nulls `Instance` only if it is `this` (`:27-59`)
- `SunlightEnabled(bool)`: `sunFlare.enabled = state` (`:238-241`)

**`LateUpdate`** (`:61-236`):
1. `sunDirection` from `sun`; `transform.forward = sunDirection` (`:63-64`).
2. **Occlusion**, only when `PlanetariumCamera.fetch.target != null` and the scene is TRACKSTATION or FLIGHT (`:65-104`). The code loops over `PlanetariumCamera.fetch.targets`. For each CelestialBody MapObject (the scaled body GO itself, `ScaledMovement.cs:22-32`) that has a `SphereCollider`, an enabled `MeshRenderer` and `1 ≤ localScale.x < 3` (`:106-164`), it intersects a ray from the planetarium camera toward the star with a sphere of the collider's local `radius` (`:174-220`). If that sphere is hit in front of the camera, `SunlightEnabled(false)`; otherwise `SunlightEnabled(true)` (`:231`).
3. `sunFlare.brightness = brightnessMultiplier · brightnessCurve(1 / (d / (AU·InverseScaleFactor)))` (`:235`).

**Risk for the ProxyStar (Inferred, test it).** Nothing in the loop excludes the star's own scaled body. Stock works, so
Kerbol must fail one of the filters, probably the `localScale` window. The ProxyStar is a clone of Kerbol, and
`BodyReskinner` scales the star's scaled transform from its baseline (`src/ProceduralGalaxies/Pool/BodyReskinner.cs:603-605`).
If a re-skin puts `localScale.x` in [1, 3), the ProxyStar hides its own flare. M2 test: log the ProxyStar
`scaledBody.transform.localScale.x` and its `SphereCollider` and `MeshRenderer` state.

Other `SunFlare` users:
- `UnderwaterFog` saves, changes and restores `brightnessMultiplier` (`UnderwaterFog.cs:521-532,666-677,743-754`).
- `CometVFXController.LateUpdate` uses `SunFlare.Instance.sun.position` to aim comet tails (`CometVFXController.cs:896`).
- `PSystemSetup` toggles `SunlightEnabled` per scene (§2).

### 3.2 `DynamicAmbientLight` (`DynamicAmbientLight.cs`, 303 lines)

**Members:**
- public: `vacuumAmbientColor` (`:17`), `defaultAmbientColor` (`:19`), `disableDynamicAmbient` (`:21`), `boostFactor` (`:35`), `static Instance { get; private set; }` (`:37`)
- private: `normalizedAtmosphericPressure`, `pressureAtSeaLevel`, `currentPressure`, `currentBody`, `originalLightColor`, `staticAmbientColors: Dictionary<GameScenes, …>` (`:23-33`)

**Lifecycle:**
- `Awake` (`:39-68`): a duplicate destroys itself (`:41-56`). Otherwise it captures `RenderSettings` and subscribes `onLevelWasLoaded → GrabDefaultAmbient` (`:67`). `GrabDefaultAmbient` stores the scene's ambient colours **once per `GameScenes` value** (`:70-95`). That only makes sense if the object outlives scenes (Inferred).
- `OnDestroy` (`:265-299`) restores the captured `RenderSettings` and nulls `Instance`.

**`Update`** (`:97-263`):
1. Takes `boostFactor` from `GameSettings` (map and editor variants, `:99-128`) and sets the `_SpecularAmbientBoost*` globals (`:130-148`).
2. If `disableDynamicAmbient` is set, it uses the stored per-scene colours lerped by the boost and returns (`:149-192`).
3. It returns until `FlightGlobals.ready` (`:196-205`).
4. The ambient colour is `vacuumAmbientColor` in map view (`:210-221`). Otherwise it is `Lerp(vacuumAmbientColor, currentMainBody.atmosphericAmbientColor, clamp01(ship_stP / P(0)))` (`:225-246`).
5. Writes `RenderSettings.ambientLight`, lerped toward white or black by the boost (`:248-262`).

**It never reads the sun.** Per-star ambient is optional: tint `vacuumAmbientColor`. Per-planet ambient is
`CelestialBody.atmosphericAmbientColor` (`CelestialBody.cs:249`), which the generator should set.

### 3.3 `GalaxyCubeControl` (`GalaxyCubeControl.cs`, 301 lines)

**Members:**
- public: `minGalaxyColor`, `maxGalaxyColor`, `atmosFadeLimit`, `glareFadeLimit`, `daytimeFadeLimit`, `airPressureFade`, `glareFadeLerpRate` (`:6-18`), **`sunRef: Sun`** (`:20`), `tgt: Camera` (`:22`), `initRot` (`:28`), `static Instance` (`:46`)
- private: the angles, fades, `cubeRenderers`, `layerMask`, `mpb`, `lineOfSightToSunHit` (`:24-48`)

**Behaviour:**
- `Awake` sets `Instance` (`:50-53`).
- `Start` caches `initRot`, the renderers, `layerMask = 1 << "Scaled Scenery"` and an MPB (`:61-67`).
- **`Update`** (`:103-259`):
  - Glare fade uses `LineOfSightToSun()` and `sunRef.sunDirection` against `tgt.forward` (`:105-160`).
  - Day-time and atmosphere fade use `sunRef.sunDirection` against the up axis and the static pressure at the camera (`:161-241`). Both are zeroed in TS or map view (`:161-201`).
  - The galaxy `_Color` goes into the MPB (`:243-248`).
- **`LateUpdate`**: `rotation = Planetarium.Rotation · initRot` (`:261-264`). This is independent of position, so the same cube is seen from every system (rendering area).
- **`LineOfSightToSun`** (`:266-299`) raycasts from `ScaledCamera.Instance` toward **`ScaledSun.Instance`** on the scaled layer. It returns true if the ray hits `ScaledSun.Instance.gameObject` or hits nothing.

**`sunRef` is never assigned in code** (grep: only the declarations `GalaxyCubeControl.cs:20`, `SkySphereControl.cs:18`). It
is a serialized reference to the stock `Sun` component. Retargeting `Sun.sun` keeps it right with no write.

**`ScaledSun`** (`ScaledSun.cs`, 63 lines) is an empty singleton marker. In `Awake`, a second instance
`DestroyImmediate`s itself (`:7-28`). The **only** reader is `GalaxyCubeControl.cs:268,282`. M1 strips the cloned one
from the ProxyStar (`src/ProceduralGalaxies/Pool/PoolInjector.cs:255-257`). So after a retarget, the glare fade still
tests occlusion toward Kerbol. This is cosmetic.

### 3.4 `SkySphereControl` (`SkySphereControl.cs`, 90 lines)

**Members:**
- public: `skyFadeStart`, `atmosphereLimit`, `dayTimeSpaceColorShift` (`:12-16`), **`sunRef: Sun`** (`:18`), `tgt` (`:20`), `sunSrfAngle`, `sunCamAngle` (`:22-24`)
- private: `initRot`, `_renderer` (`:26-28`)
- It has no `Instance`.

**Behaviour:**
- `Update` (`:38-84`): `_dayNightBlend` from `sunRef.sunDirection` against the up axis (`:40-42`); `_Color2` from the sun-to-camera angle (`:41,60-82`); `_spaceBlend` from the camera altitude (`:83`).
- `FixedUpdate`: rotation `Planetarium.Rotation · initRot` (`:86-88`).
- Whether a live `SkySphereControl` exists in 1.12 scenes is **UNVERIFIED (scene data)**.

---

## 4. Everything stock reads from `Planetarium.fetch.Sun`

The field is `Planetarium.Sun` (`Planetarium.cs:76`). It is written only at `PSystemManager.cs:317`.
**C** = captured once (spawn, `Start`/`OnStart`, `Setup`, an event). **F** = re-read every frame or physics tick.
**E** = read when an event or a call happens (contract generation, UI action).

### 4.1 Orbit tree, physics constants, thermal (keep Kerbol as root)

| Site | Use | When |
|---|---|---|
| `Planetarium.cs:324-336` (`FixedUpdate`), `:378-394` (`UpdateCBs`) | `FindRootBody(Sun)` then `UpdateCBsRecursive`. Follows `orbitDriver.reverse` (`:399-442`). **Changing `Planetarium.fetch.Sun` to the ProxyStar would stop CBUpdate for Kerbol and the home system.** | F |
| `Planetarium.cs:564-566` `FrameIsRotating` | recursion from Sun | E |
| `CelestialBody.cs:1039-1116` (`CBUpdate`) | `solarDayLength` from the ancestor whose `referenceBody == Sun`. For a ProxyStar planet that ancestor is the **ProxyStar's orbit around Kerbol**, so `solarDayLength ≈ rotationPeriod`. It feeds the thermal model (`CelestialBody.cs:2170`) and `AeroGUI.cs:737`. | F |
| `CelestialBody.cs:2239-2246` `GetFullTemperature(Vector3d)` | sun vector to `Planetarium.fetch.Sun.scaledBody`, so `GetAtmoThermalStats(…, Sun, …)`. Called by `Vessel.SetStaticPressureAndExternalTemp` (`Vessel.cs:3365-3382`). | F |
| `PhysicsGlobals.cs:2861-2938` `CalculateValues` | `solarLuminosity = SMA(home's ancestor orbiting Sun)² · 4π · solarLuminosityAtHome` (`:2937`). Runs on **every `GameEvents.OnFlightGlobalsReady`** (`:3006,3117-3119`; fired at `FlightGlobals.cs:1937,2041,2573`). | C, per event |
| `FlightIntegrator.cs:235-278` `Setup` | static `sunBody = Planetarium.fetch.Sun` (`Bodies[0]` fallback). Setup runs from `OnStart` (`:687-691`), `OnLoadVessel` (`:694-734`), and `FixedUpdate`/`Update` while `!setupRun` (`:1151-1168,1463-1493`). Used in `CalculateSunBodyFlux` (`:1803-1910`) and `vessel.distanceToSun` (`:1336`). | C per FI; the static is rewritten by every FI |
| `AeroGUI.cs:466-502` `GetThermalStats` | debug thermal GUI | F (while open) |

### 4.2 Lighting and visuals

| Site | Use | When |
|---|---|---|
| `AtmosphereFromGround.cs:253` (`UpdateAtmosphere`, called from `LateUpdate` `:181-184`) | `lightDot = dot(planet−cam, cam − Planetarium.fetch.Sun.scaledBody)`, then `·dawnFactor` and clamped (`:253-254`). Written to `_lightDot` in `SetMaterial` (`:369-378`), which `UpdateAtmosphere` calls at the end (`:361,366`). **Wrong in a foreign system.** | F |
| `Sun.cs:524-568` `GetLocalTimeAtPosition` | direction to `Planetarium.fetch.Sun` (`:528`). See §5. | E |
| `OrbitRendererBase.cs:722-741` `IsRenderableOrbit` | orbit-line filtering against the root (map-view area) | F (map) |
| `CometVessel.cs:801,946` (`Update`, `UpdateVFXDimensions`), `:864` | comet VFX distance to Kerbol | F |

### 4.3 Parts

| Site | Use | When |
|---|---|---|
| `ModuleDeployablePart.cs:1382-1402` `OnStart` | `trackingBody = Planetarium.fetch.Sun` for `TrackingMode.SUN` (the default case; enum `:18-25`). Then `GetTrackingBodyTransforms()`. | C (OnStart) |
| `ModuleGroundSciencePart.cs:444-449` `OnStart` | `trackingBody = Planetarium.fetch.Sun` | C |
| `SentinelMission/SentinelModule.cs:147-196` `TelescopeCanActivate` | the telescope must orbit the Sun | E |

### 4.4 Comets and Sentinel (home-system assumptions; see §5)

| Site | Use | When |
|---|---|---|
| `CometOrbitType.cs:102-180` `CalculateOrbit` | comet orbit around the Sun, scaled by `GetCometPerturber().orbit.SMA` (`:126-133`); home spawn distance (`:171`) | E |
| `FlightGlobals.cs:4689-4799` `GetCometPerturber` | the first body with `isCometPerturber`, else `GetMidSystemPlanet(Sun)` (`:4794,4802-4880`). That takes the midpoint of the min and max SMA of the Sun's children, then the body nearest that SMA. **A ProxyStar at 1e13 m moves the midpoint** if no stock body has `isCometPerturber` (that flag is scene data, **UNVERIFIED**). | E, cached in `fetch.cometPerturber` |
| `SentinelMission/SentinelContract.cs:27,183` | Exceptional Sentinel: a random *reached* body with `referenceBody == Sun`. **The ProxyStar qualifies once reached**, giving an asteroid SMA of `innerBody.SMA·1.05–1.2` (`:240-256`). | E |
| `SentinelMission/SentinelContract.cs:241,455,471,519`, `SentinelUtilities.cs:191,220,380,399,487,499,523,572,584,608,674,710,1084,1110` | inner and outer body search, scan checks, `IsOnSolarOrbit`, `GetMinimumOrbitalSpeed` | E |
| `FinePrint.Utilities/CelestialUtilities.cs:1194-1230` `GetSolarExtents` | max `ApR` of the Sun's children. **It becomes D_proxy (about 1e13 m)**. It feeds `SentinelUtilities.cs:729` and FinePrint solar-orbit generation `OrbitUtilities.cs:591-615`, so random contract orbits around the Sun can reach 1e13 m. | E |

### 4.5 Contracts and UI (identity tests: "is this body the sun?", "exclude the sun")

These are all E. They are correct while the ProxyStar is not `Planetarium.fetch.Sun`, but they treat the ProxyStar as an
ordinary body:
- `Contracts.Templates/CollectScience.cs:31,36,56,90,338,384,457,535`
- `PlantFlag.cs:43,77,246,385`
- `PartTest.cs:30,1171,1556,1613`
- `GrandTour.cs:41,65,393,946,983`
- `FinePrint.Contracts/*`: `StationContract`, `SatelliteContract`, `ISRUContract`, `ExplorationContract`, `BaseContract`, `ARMContract`, `SurveyContract`, `TourismContract:1392`
- `FinePrint.Contracts.Parameters/SpecificOrbitParameter.cs:102,134`, `LocationAndSituationParameter.cs:163`
- `FinePrint.Utilities/ProgressMilestone.cs:553`, `ProgressUtilities.cs:712,1094`, `OrbitUtilities.cs:591,741`, `CelestialUtilities.cs:573,816,1266,1281`
- `FinePrint/WaypointManager.cs:305`
- `Expansions.Serenity.Contracts/*:41,53,304,352,427`
- `ScenarioAchievements.cs:466,744`
- `PartTestConstraint.cs:185,210`
- `KSP.UI.Dialogs/KerbNetDialog.cs:2061`, `KerbNet/KerbNetModeBiome.cs:74`
- `DeltaVAppSituation.cs:157,498`
- `NavWaypoint.cs:896`

The `FlightGlobals.Bodies[0]` fallbacks are at `FlightIntegrator.cs:277`, `CelestialBody.cs:1056`, `PhysicsGlobals.cs:2895`, `FlightGlobals.cs:4616,4790,4862`, `FinePrint.Utilities/CelestialUtilities.cs:600` and `FinePrint/Waypoint.cs:149`.

### 4.6 Readers of `Sun.Instance` and `SunFlare.Instance` (not `Planetarium.fetch.Sun`)

| Site | Use | When |
|---|---|---|
| `IVASun.cs:31,44` | `sunT` and `lclLight` captured at `Start` | C; then the transform and light are read every frame |
| `MaterialSetDirection.cs:38-49` | `target` captured at `Start` | C; the transform is read every frame |
| `PQSMod_MaterialSetDirection.cs:35-46` | `Sun.Instance.transform.forward` | F |
| `TimeOfDayAnimation.cs:197-208` | `target` captured at `Start` | C; read every frame |
| `GalaxyCubeControl.cs:121,218`, `SkySphereControl.cs:40-41` | `sunRef.sunDirection` (serialized ref) | F |
| `PSystemSetup.cs:2264-2553` | `SunlightEnabled` per scene | per scene load |
| `UnderwaterFog.cs:508-754` | `brightnessMultiplier` save and restore | F (underwater) |
| `MusicLogic.cs:974-987` (`PlaySpaceCenter`) | KSC local time | E |
| `DayNightGameObjectSwitch.cs:149,273-300` | day/night objects: on if local time < 0.25 or > 0.7 | coroutine loop |
| `KSP.UI/UIWarpToNextMorning.cs:274,363,435,623` | warp to morning | E |
| `GAPCelestialBodyCamera.cs:234-236,400,470-472` | Mission Builder preview: disables `Sun`, rotates it, toggles `sunFlare` | Mission Builder only |

---

## 5. Time of day and other home-world assumptions

**`Sun.GetLocalTimeAtPosition(Vector3d wPos, CelestialBody cb)`** (`Sun.cs:524-568`) computes:
- the projection of `cb`'s up axis and of `Planetarium.fetch.Sun.position − cb.position` onto `cb`'s equatorial plane (`:526-529`)
- the signed angle between them (`:531-552`), mapped to `t = angle/2π + 0.5` (`:553`). So 0.5 is local noon and 0 or 1 is midnight.

The `if (t > 2π) t −= 2π` at `:554-566` is dead code, because t is in [0, 1]. **The function reads `Planetarium.fetch.Sun`,
not `Sun.sun`**, so a retarget does not fix it. In a ProxyStar system the time of day follows the direction to Kerbol.
06 §3.2 says "Verified — keep on slot 0"; under the C1 design that is **contradicted**, because slot 0 stays Kerbol.

Callers:
- `UIWarpToNextMorning`, i.e. "Warp to next morning":
  - **KSC branch.** `SpaceCenter.Instance.cb` or `GetHomeBody()` plus hard-coded KSC coordinates (`KSP.UI/UIWarpToNextMorning.cs:366-437`; obsolete overload `:307-364`). It is home-only and fine.
  - **Flight and TS branch.** `CalculateTimeToDaylightFromVessel` (`:441-490,495-624`): `body = v.orbit.referenceBody`. The solar day is `P·rot/(P−rot)` using **`body.orbit.period`** (`:597-621`). For a planet of the ProxyStar that is the correct synodic day, but `localTime` comes from the Kerbol-based `GetLocalTimeAtPosition` (`:623`), so the warp ends at a wrong time.
- `MusicLogic.PlaySpaceCenter` (`MusicLogic.cs:974-987`): KSC only, so it is fine while KSC means the home system.
- `DayNightGameObjectSwitch.UpdateObjects` (`DayNightGameObjectSwitch.cs:273-300`): uses the scene object's own `body`, a home-system object. Fine.

The **terminator in the lighting itself** (`Sun.LateUpdate` `localTime`, `Sun.cs:256-262`) uses `Sun.sun` through
`transform.forward`, so it **does** follow a retarget. Before M2, while `sun` is Kerbol, a vessel at a ProxyStar planet is
lit and darkened by the Kerbol direction. That explains M1 issue 4, "vessel rendered very dark" (`docs/m1-results.md:242-243`).

**Comets and Sentinel.** These stay keyed to Kerbol and the home body. That is correct for the home system, as long as
the pool never hosts comets. Confirmed sites, each a stock UNVERIFIED in 06 §1.6:
- `CometManager.GenerateHomeSpawnDistance`: `GetHomeBody().orbit.SMA × Random` (`CometManager.cs:595-640`).
- `CometVessel.OnStart`: `homeBodySMA` (`CometVessel.cs:396`). `UpdateVFXDimensions` (`:833-865`): distance to `Planetarium.fetch.Sun` over `vfxStartDistance·homeBodySMA`.
- `CometSampleContract.Generate` and `GetSynopsys`: `ApR` against `GetHomeBody().orbit.SMA × 6` or `× 15` (`FinePrint.Contracts/CometSampleContract.cs:151,456-493`).
- `SentinelScenario.SpawnComet`: `minDiscoveryDistance = GetHomeBody().orbit.SMA × vfxStartDistance` (`SentinelMission/SentinelScenario.cs:395-403`).
- `UIWarpToNextMorning.Setup` and `CalculateTimeToDaylightFromVessel`: covered above.

**Side effects that come from the ProxyStar being a child of Kerbol** (not from lighting):
- `GetSolarExtents` (§4.4)
- Sentinel "Exceptional" picking the ProxyStar (§4.4)
- the comet-perturber midpoint (§4.4)
- `CometVFXController` tails pointing away from `SunFlare.sun` (`CometVFXController.cs:896`), which becomes the ProxyStar after a retarget. That is harmless, because comets live at home and the switch returns to Kerbol there.

---

## 6. Switching the active star

### 6.1 Approach A, recommended: retarget the single stock Sun and SunFlare

Kerbol stays `Planetarium.fetch.Sun` and `Bodies[0]`. One controller, on the main thread, owns the active star.

**Selecting the active star:**
- Pick the **local star of the focus**. Walk `referenceBody` up from the focus body until `isStar` is true or the root is
  reached. **Root's `referenceBody` returns itself** (`CelestialBody.cs:400-421`), so stop when `b.referenceBody == b`.
  The ProxyStar has `isStar = true` (`src/ProceduralGalaxies/Pool/PoolInjector.cs:248-250`).
- The focus is:
  - **flight**: the active vessel's `mainBody`
  - **map view and TS**: the planetarium camera target
  - **KSC, editor, main menu**: Kerbol
- There is no flip-flop, because membership in an SOI tree is discrete. Hysteresis is not needed in M2.

**Triggers.** All names are verified in `GameEvents.cs`:
- `onVesselChange` (`:306`)
- `onVesselSOIChanged` (`:342`)
- `onDominantBodyChange` (`:412`)
- `onPlanetariumTargetChanged` (`:462`)
- `OnMapFocusChange` (`:971`)
- `onLevelWasLoadedGUIReady` (`:448`)
- `OnFlightGlobalsReady` (`:496`), so that `solarLuminosity` is re-applied after `PhysicsGlobals.CalculateValues`

Apply the switch in `Update` or in event handlers. Then the next `Sun.LateUpdate` uses the new star in the same frame.
Script order against `IVASun` and `SunFlare` `LateUpdate` is unknown, so allow at most one frame of lag.

**`ApplyActiveStar(star, look)`.** Verified API; written for this project, not copied.

1. `Sun.Instance.sun = star;` (`Sun.cs:10`) and `SunFlare.Instance.sun = star;` (`SunFlare.cs:10`).
   - This re-aims `lgt`, `scaledSunLight`, the IVA light, the flare, AFG `sunLightDirection`, `MaterialSetDirection`,
     the PQS `_sunLightDirection`, `TimeOfDayAnimation` and the skybox fades (§2, §4.6).
   - When the focus is in the star's own SOI, the terminator branch takes "full light" (`Sun.cs:231,266-267`).
2. **Intensity and colour.**
   - `Light local = Sun.Instance.sunLight;` (public getter, `Sun.cs:93`).
   - `Light scaled` is the field `scaledSunLight`, read by reflection by its exact name (protected, `Sun.cs:26`), or
     `Sun.Instance.transform.Find("Scaledspace SunLight")` (`Sun.cs:127,131`).
   - Write **`scaled.intensity`**. It drives `lgt` (`Sun.cs:262,267`) and the IVA light (`IVASun.cs:91`). Writing
     `lgt.intensity` is overwritten every frame. If `scaled` is null (`useLocalSpaceSunLight` false), write `lgt.intensity`.
   - Write `local.color` and `scaled.color`. They are only copied at `Start` (`Sun.cs:130`).
   - IVA light colour: `FindObjectOfType<IVASun>().GetComponent<Light>().color` per flight scene (`IVASun.cs:15`). It is optional.
3. **Flare.**
   - `SunFlare.Instance.sunFlare.color` and `.flare` (a public `LensFlare`).
   - Scale brightness through **`SunFlare.Instance.AU`**: set `AU = AU_home·√(L/L_home)`, so that `brightnessCurve` is
     evaluated at √(flux / home flux) (`SunFlare.cs:235`). This is a design suggestion, not stock behaviour.
   - Leave `brightnessMultiplier` alone; `UnderwaterFog` owns it.
   - Optionally mirror `AU` and `brightnessCurve` on `Sun.Instance`, whose own flare is always disabled (`Sun.cs:521`).
4. **Ambient** (optional): `DynamicAmbientLight.Instance.vacuumAmbientColor` (`DynamicAmbientLight.cs:17`). Planets set
   their own `atmosphericAmbientColor`.
5. **Skybox:** nothing to do. `sunRef` is the same `Sun` (§3.3).
6. **Capture a Kerbol baseline once**, on first use and before any write: `lgt.color`, `scaled.intensity` and `color`,
   `SunFlare.AU`, `brightnessCurve`, `sunFlare.color` and `flare`, `vacuumAmbientColor`. Switching home restores exactly
   these values.
7. **Things that are not lighting but that the same switch must do** (other M2 areas):
   - the `PhysicsGlobals` constants, re-applied after `OnFlightGlobalsReady` because `CalculateValues` overwrites them
     (`PhysicsGlobals.cs:2937,3117-3119`)
   - the flux postfix, because `FlightIntegrator.sunBody` is always Kerbol
   - panel and radiator `trackingBody` plus `GetTrackingBodyTransforms()` on loaded parts, because they were captured at
     `OnStart` (`ModuleDeployablePart.cs:1398-1402`)

**Small Harmony patches** for the hard-wired Kerbol reads:

| Target | Kind | Fix |
|---|---|---|
| `Sun.GetLocalTimeAtPosition(Vector3d, CelestialBody)` (`Sun.cs:524`) | prefix, own implementation | Use `LocalStar(cb).position` in place of `Planetarium.fetch.Sun.position`. The lat/lon overloads delegate to it (`:589,611`), and stock has no subclass. This fixes warp-to-morning in foreign systems. |
| `AtmosphereFromGround.SetMaterial(bool)` (`AtmosphereFromGround.cs:369`) | prefix | Recompute the public `lightDot` (`:68`) against `LocalStar(planet).scaledBody` before it is written (`:378`). `UpdateAtmosphere` calls `SetMaterial` at the end (`:361,366`), so a postfix on `UpdateAtmosphere` would be too late. |
| `GalaxyCubeControl.LineOfSightToSun()` (private, `GalaxyCubeControl.cs:266`) | prefix (optional, cosmetic) | Raycast toward the active star's `scaledBody`. Do not try to move `ScaledSun.Instance`: its setter is private and a second `ScaledSun` destroys itself in `Awake` (`ScaledSun.cs:7-28`). |
| `CelestialBody.GetFullTemperature(Vector3d)` and the `solarDayLength` part of `CBUpdate` | physics owner's call | Listed in §4.1. |

### 6.2 With a scene reload

Evidence that the lighting objects are **not** recreated by a scene load:

| Object | Evidence |
|---|---|
| `PSystemManager`, `PSystemSetup` | `DontDestroyOnLoad` when they are scene roots (`PSystemManager.cs:118-129`, `PSystemSetup.cs:460-504`) |
| `Sun`, `SunFlare` | `.sun` is written only at PSystem spawn (`PSystemManager.cs:315-316`), yet it is dereferenced unconditionally every frame in all later scenes (`Sun.cs:179`, `SunFlare.cs:63`). `Sun.Start` subscribes to scene-change requests (`Sun.cs:137`) to switch the shadow bias between KSC and other scenes (`:614-635`); that only makes sense for a persistent object. |
| `DynamicAmbientLight` | keys its captured colours by scene (`DynamicAmbientLight.cs:70-95`) |
| `PSystemSetup`'s scene setters | address these singletons in every scene (`PSystemSetup.cs:2256-2560`) |

This is **Inferred (code)**. Confirm with one log of `Sun.Instance.GetInstanceID()` in two scenes.

Consequences:
- A retarget made before a scene load **survives** it. Only `enabled` flags are reset (`PSystemSetup.cs:2399-2440`).
- Objects created per scene re-capture the **same** Sun transform at `Start`: `IVASun.sunT` (`IVASun.cs:31`) and
  `TimeOfDayAnimation.target` (`:208`). So they also follow.
- Captures redone on reload use `Planetarium.fetch.Sun`, which is Kerbol: `FlightIntegrator.sunBody` and panel
  `trackingBody`. A reload does not fix them, so the M2 patches are needed either way.

The recipe is therefore the same `ApplyActiveStar`, run idempotently:
1. at `onLevelWasLoadedGUIReady` (after `PSystemSetup.OnLevelLoaded`'s `SunlightEnabled` calls, `PSystemSetup.cs:2164-2216`)
2. at `OnFlightGlobalsReady(true)` (after `PhysicsGlobals.CalculateValues`)
3. after loaded parts' `OnStart`, for panels

M1's event order (`docs/m1-results.md:71-79`) puts `GalaxyScenario.OnLoad` before both, so the focus body is already
known.

### 6.3 Not recommended for M2: approach B, the Kopernicus pattern (clone a Sun and SunFlare per star)

The decompile shows these costs, all **Verified (code)**:
- **`Awake` steals the singletons.** Cloning steals `Sun.Instance` (`Sun.cs:106`) and `SunFlare.Instance` (`SunFlare.cs:24`). The clone's `Start` creates another `"Scaledspace SunLight"` and subscribes another handler (`Sun.cs:127-137`).
- **The existing bindings stay on the original Sun.** These all point at the original:
  - `sunRef` (serialized)
  - `AtmosphereFromGround.sunLight` (`PSystemManager.cs:482`, once)
  - `MaterialSetDirection.target`, `IVASun.sunT` and `TimeOfDayAnimation.target` (captured at `Start`)
  - `PQSMod_MaterialSetDirection` (`Sun.Instance`)

  Each one must be re-pointed on every switch, and the per-scene ones again after each load.
- **Disabling Kerbol's light does not stick.** `PSystemSetup` re-enables `Sun.Instance`'s lights on every scene load (§2).
- **Two shadow-casting directional lights** if both suns are left on.

Keep cloning for a later phase that needs **simultaneous** in-system secondaries (binaries). Even then, use plain extra
`Light`s (no shadows, one on layer 10) rather than `Sun` components. **This contradicts 00-SUMMARY decision C8** ("Clone
the Sun/SunFlare objects once for the ProxyStar slot … Dim the root's light"). Amend it to "retarget `Sun.sun` and
`SunFlare.sun`".

### 6.4 Recommendation for M2

Use **approach A without a scene reload**, driven by the triggers in §6.1 and re-asserted on `onLevelWasLoadedGUIReady`
and `OnFlightGlobalsReady`. Add the `GetLocalTimeAtPosition` and `AFG.SetMaterial` prefixes. The galaxy-cube
line-of-sight prefix is optional. The interstellar hand-off (P4), which reloads the scene anyway, calls the same
`ApplyActiveStar`.

**In-game checks for M2:**
1. Log `Sun.Instance.useLocalSpaceSunLight`, `target.name`, `AU`, `brightnessCurve` keys, `lgt.color` and the scaled light's intensity, and `SunFlare.Instance.AU`. Log whether `Sun.Instance.sunFlare == SunFlare.Instance.sunFlare`.
2. Log `Sun.Instance.GetInstanceID()` across KSC → flight → TS.
3. Log the ProxyStar `scaledBody` `localScale.x` against the flare's [1, 3) occlusion window.
4. At a ProxyStar planet, check:
   - the terminator matches the ProxyStar direction
   - Kerbol casts no light or shadow
   - the IVA light follows
   - the AFG rim at dawn is correct after the patch
   - warp-to-morning lands at dawn

---

## 7. 06's UNVERIFIED and "verified" items in this area, checked against the decompile

| 06 claim | Verdict |
|---|---|
| §1.1 `Sun.Instance` is static and writable | **Confirmed**: public static field (`Sun.cs:6`), set in `Awake` (`:106`). |
| §1.1 public `sun`, `target`, `sunDirection`, `sunRotation`, `sunRotationPrecision*`, `useLocalSpaceSunLight`, `sunFlare`, `shadowBiasFlight`, `shadowBiasSpaceCentre`, `fadeStart`, `fadeEnd`, `localTime` | **Confirmed** (`Sun.cs:8-32,50-68`). 06 omits the public `AU`, `brightnessCurve` and `brightnessMultiplier` on `Sun` itself (`:14,20,22`), plus the shadow-bias and cascade fields (`:54-82`). |
| §1.1 and TL;DR: `lgt` is non-public and needs Publicizer or reflection | **Partly contradicted.** The field is private (`:70`), but the public getter `sunLight` returns it (`:93-102`). No Publicizer is needed. |
| `scaledSunLight` is non-public | **Confirmed, but it is `protected`** (`:26`), not private. It is also reachable as the child GO `"Scaledspace SunLight"`. |
| `mainBody`, `targetAltitude`, `dayNightRatio`, `horizonAngle`, `horizonScalar`, `fadeStartAtAlt`, `fadeEndAtAlt` are private | **Confirmed** (`:34-48`). They are per-frame scratch, so M2 need not touch them. |
| §1.1 virtual `Awake()`, `Start()`, `GetLocalTimeAtPosition` | **Confirmed** (`:104,110,524,570,592`). `OnDestroy` is virtual too (`:142`). `LateUpdate` is private and not virtual (`:177`). |
| §1.1 scaled light `cullingMask = 1 << 10`; `sunFlare.enabled = false` | **Confirmed for stock**: `Sun.Start` does this itself (`:127-135`); `SunlightEnabled` always disables `Sun.sunFlare` (`:521`). |
| §1.1 `SunFlare.Instance` members (`sun`, `target`, `sunDirection`, `AU`, `brightnessCurve`, `brightnessMultiplier`, `sunFlare`, `SunlightEnabled`) | **Confirmed** (`SunFlare.cs:6-20,238-241`). |
| §1.1 `IVASun.sunT` | **Confirmed** (`IVASun.cs:5`). Also private `ivaLight` and `lclLight`, and public `intensityScalar = 0.9` (`:7-11`). |
| §1.1 `DynamicAmbientLight.vacuumAmbientColor` | **Confirmed** public (`DynamicAmbientLight.cs:17`). The ambient never reads the sun. |
| §1.1 `GalaxyCubeControl.Instance.sunRef`, `SkySphereControl.sunRef` | **Confirmed**, type `Sun` (`GalaxyCubeControl.cs:20,46`; `SkySphereControl.cs:18`). Both are serialized and never assigned in code. `SkySphereControl` has no `Instance`. |
| §1.1 `TimeOfDayAnimation.target` and `.emissivesCurve` | **Confirmed** (`TimeOfDayAnimation.cs:162,172`). `target` defaults to `Sun.Instance.transform` at `Start` (`:180-208`). |
| §1.1 `AtmosphereFromGround.sunLight`, `lightDot`, `dawnFactor`; `MaterialSetDirection.target`; `PQSMod_MaterialSetDirection` | **Confirmed** (`AtmosphereFromGround.cs:8,68,70`; `MaterialSetDirection.cs:6`; `PQSMod_MaterialSetDirection.cs:6`). **New:** `lightDot` reads `Planetarium.fetch.Sun` (`AtmosphereFromGround.cs:253`). |
| §1.2 light GO names `"SunLight"` and `"Scaledspace SunLight"` | `"Scaledspace SunLight"` is **confirmed** (`Sun.cs:127`). The local light's GO name is scene data: **UNVERIFIED**. |
| §1.2 MFI `SunLayerMask` default | Not stock code. Stock FI uses `1 << "Scaled Scenery"` (`FlightIntegrator.cs:167,689`), the same as `GalaxyCubeControl.cs:65` and the scaled light's `1024`. |
| §1.3 and §4.1: whether stock recomputes `solarLuminosity` from the live home SMA | **Confirmed: it does.** `PhysicsGlobals.CalculateValues` (`PhysicsGlobals.cs:2861-2938`) runs on every `OnFlightGlobalsReady` (`:3006,3117-3119`) and uses the SMA of the home body's top-level ancestor. Any private write is overwritten at the next flight-globals-ready. |
| §1.4 where `FlightIntegrator.sunBody` is assigned | **Confirmed**: in `Setup()` from `Planetarium.fetch.Sun` (`FlightIntegrator.cs:235-278`). This matches `docs/m1-results.md:106-108`. |
| §1.5 `ModuleDeployablePart.TrackingMode` (`SUN, HOME, CURRENT, VESSEL, NONE`); default `trackingBody` | **Confirmed** (`ModuleDeployablePart.cs:18-25`). The default `trackingBody` is `Planetarium.fetch.Sun` (`:1398`). |
| §1.6 comets, Sentinel, warp-to-morning (each UNVERIFIED) | **Confirmed**, see §5 for the lines. |
| §1.6 reversed orbit driver at the home body | **Confirmed**: `PSystemSetup.SetSpaceCentre` sets `inverseRotation` and `orbitDriver.reverse` on the KSC body (`PSystemSetup.cs:2345-2384`); `Planetarium.FindRootBody` follows `reverse` (`Planetarium.cs:399-442`). |
| §3.1 step 1: set `Sun.lgt` intensity | **Ineffective as written.** `lgt.intensity` is overwritten every `LateUpdate` from `scaledSunLight.intensity` (`Sun.cs:262,267`). Set the scaled light. |
| §3.1 step 6: `sunRef` stays the same object | **Confirmed**, and with approach A nothing has to be written. |
| §3.2 "Terminator and local time: `GetLocalTimeAtPosition` — Verified, keep on slot 0" | **Contradicted** for the C1 design. It reads `Planetarium.fetch.Sun` (`Sun.cs:528`), which stays Kerbol, so it needs a prefix. The lighting terminator (`Sun.cs:256-262`) does follow `Sun.sun`. |
| §3.2 "one light drives `AtmosphereFromGround` and `MaterialSetDirection` — Verified" | **Confirmed** (`PSystemManager.cs:482`; `MaterialSetDirection.cs:49`), except for AFG `lightDot` (above). |
| §4.16 rotation rounding | **Confirmed**: 12 decimals by default (`Sun.cs:64-68,195-204`). It is negligible. |
| §3.3 "never re-point `Sun.Instance`" | **Consistent.** Approach A re-points `Sun.Instance.sun`, not `Sun.Instance`. |
