# M2 research: solar panels and other sun-tracking modules (KSP 1.12.5)

> Written for M2 (2026-11-30) from an ILSpy decompile of KSP 1.12.5 `Assembly-CSharp.dll`. Line references such as `acs/FlightIntegrator.cs:81` point into that decompile, which is not in the repo; regenerate it with `ilspycmd -p -o acs <KSP>/KSP_x64_Data/Managed/Assembly-CSharp.dll`. Plan built on it: `docs/m2-plan.md`.

Read-only research. No game run, no build.

**Path conventions**
- `ACS/` = `/tmp/claude-1000/-home-ayd-Desktop-Procedural-Galaxies/00bb144c-940d-47f0-9e45-cde5f660739b/scratchpad/acs/` (ILSpy output of `Assembly-CSharp`; line numbers are for these files).
- `GD/` = `/home/ayd/Documents/KSP DEV Instances/Almost-Stock/GameData/` (stock 1.12.5 part configs, read only).
- `KSP/` = `/home/ayd/Documents/KSP DEV Instances/Almost-Stock/` (for `Physics.cfg`).
- `PG/` = `/home/ayd/Desktop/Procedural Galaxies/KSP-ProceduralGalaxies/`.

No GPL or LGPL code was copied. KSPCF was read only to list which fields it touches (§2.6).

---

## 0. Headline findings

1. **Stock panels do not use `powerCurve`.** `useCurve` defaults to `false` (`ACS/ModuleDeployablePart.cs:118-119`), and no stock or DLC part config sets `useCurve`, `powerCurve` or `trackingMode` on a solar panel (grep of `GD/`). So distance scaling is `_distMult = vessel.solarFlux / PhysicsGlobals.SolarLuminosityAtHome` (`ACS/ModuleDeployableSolarPanel.cs:789`). It depends on `FlightIntegrator` flux, not on the panel's own target.
2. **The EC method is `ModuleDeployableSolarPanel.PostCalculateTracking(bool trackingLOS, Vector3 trackingDirection)`** (`ACS/ModuleDeployableSolarPanel.cs:658-840`).
3. **A panel has two independent "suns."** Angle, line of sight and rotation use `trackingBody` (default `Planetarium.fetch.Sun`). Distance and eclipse come from `vessel.solarFlux`, which `FlightIntegrator` computes for its static `sunBody` (also `Planetarium.fetch.Sun`). Retargeting `trackingBody` alone changes only the angle and line of sight.
4. **A flux postfix gives correct stock-panel EC.** If the planned postfix adds the ProxyStar's `L/(4πd²)` into `fi.solarFlux`, it flows into `vessel.solarFlux` (`ACS/FlightIntegrator.cs:1982,1991`) and from there into panel EC. Combined with a retarget of `trackingBody`, stock panels then give the right EC for one star per system.
5. **Luminosity trap.** `PG/src/ProceduralGalaxies.Core/Ksp/KspSpecs.cs:162-166` plans to write each star's flux at d_ref into `PhysicsGlobals.SolarLuminosityAtHome`. That value is the panel's **denominator** (`ACS/ModuleDeployableSolarPanel.cs:789`).
   - If flux is derived from that same value (`solarLuminosity = 4π·d_ref²·SolarLuminosityAtHome`, `ACS/PhysicsGlobals.cs:2937`), luminosity cancels.
   - A 0.01 L☉ star would then charge panels exactly like Kerbol at the same distance.
   - **Keep `SolarLuminosityAtHome` = 1360** (`KSP/Physics.cfg:26`), and put star luminosity only into the flux calculation.
6. **Stock panels have no background (unloaded) EC.** The only background "solar" in stock is Breaking Ground deployed science, which counts **full** power for unloaded solar parts and never checks the sun (`ACS/Expansions.Serenity.DeployedScience.Runtime/DeployedScienceCluster.cs:359-363`).
7. **Today, in a foreign system at D_proxy = 1e13 m,** stock panels track Kerbol and produce chargeRate × cos × 1.85e-6. That is about 4.5e-5 EC/s for a Gigantor, and nothing from the ProxyStar. Breaking Ground solar panels produce **full** power whenever Kerbol is not occluded (§4).

---

## 1. Energy calculation of `ModuleDeployableSolarPanel`

### 1.1 Call chain (every physics frame, flight scene, loaded vessel)

1. Unity calls `ModuleDeployableSolarPanel.FixedUpdate()` (`ACS/ModuleDeployableSolarPanel.cs:396-481`).
   - It stamps `launchUT` while PRELAUNCH or unset (`:439-476`).
   - It recomputes `efficiencyMult = ApplyEfficiencyAdjustments(originalEfficiencyMultiplier)` every frame (`:479`). Writing `efficiencyMult` from outside is therefore overwritten each frame; `originalEfficiencyMultiplier` is private (`:72`, set in `OnAwake` `:152`).
   - It then calls `base.FixedUpdate()` (`:480`).
2. `ModuleDeployablePart.FixedUpdate()` (`ACS/ModuleDeployablePart.cs:1894-2004`): CURRENT and VESSEL handling (§2.3), then `updateFSM()` (`:1984`; in the editor `:2001`).
3. `updateFSM()` (`:2605-2968`) sets a flag (`:2607-2667`):
   - `trackingTransformLocal != null && (hasPivot || alignType != PIVOT)`, or
   - in the editor, `trackingTransformLocal != null`.

   In the `EXTENDED` state it calls `CalculateTracking()` if the flag is set (`:2683-2688`), otherwise only `SetDragCubes(0,0)`. It ends with `PostFSMUpdate()` (`:2968`). The panel override zeroes `sunAOA` and `flowRate` when not EXTENDED (`ACS/ModuleDeployableSolarPanel.cs:483-504`).
4. `CalculateTracking()` (`ACS/ModuleDeployablePart.cs:3137-3311`):
   - returns immediately outside flight (`:3139-3155`)
   - direction `normalized = (trackingTransformLocal.position − panelRotationTransform.position).normalized` (`:3172`)
   - `trackingLOS = CalculateTrackingLOS(normalized, ref blockingObject)` (`:3173`)
   - rotation if `isTracking` (§2.4)
   - status text (`:3234`, uses `trackingBody.displayName`)
   - `PostCalculateTracking(trackingLOS, normalized)` (`:3310`)
5. `ModuleDeployableSolarPanel.PostCalculateTracking` computes EC and outputs it (`ACS/ModuleDeployableSolarPanel.cs:658-840`).

### 1.2 Formula (`PostCalculateTracking`)

`_flowRate = sunAOA · _efficMult · _distMult` (`:792`). Then the submerged factor applies, then output (`:839`).

**Angle of incidence (`sunAOA`)**
- If LOS is false: 0 (`:767-770`).
- `FLAT`, when `trackingDotTransform != null`: `Clamp01(dot(trackingDotTransform.forward, trackingDirection))` (`:676-699`).
- `CYLINDRICAL`: `(1 − |dot(axis, dir)|) · (1/π)` (`:702-760`).
  - The axis is `trackingDotTransform.forward` for `alignType == PIVOT`, otherwise the part's right, up or forward axis for X, Y or Z (`:714-759`).
- Otherwise, including SPHERICAL: constant 0.25 (`:762-765`).
- `trackingDotTransform` is `secondaryTransform` when `useRaycastForTrackingDot`, otherwise `panelRotationTransform` (`:227-243`, `OnPartRepaired` `:917-931`).

**Distance (`_distMult`)** (`:773-790`)
- If `useCurve`: `powerCurve.Evaluate((trackingTransformLocal.position − panelRotationTransform.position).magnitude)`.
  - The argument is the float distance **in metres from the panel pivot to the tracked body's centre**.
  - FloatCurve clamps outside its keys (`ACS/FloatCurve.cs:41-42`).
  - `powerCurve` is empty unless a config supplies one (`OnAwake` `:101-117`).
- Else (**every stock part**): `vessel.solarFlux / PhysicsGlobals.SolarLuminosityAtHome`. The unit is W/m² over W/m², so the result is 1.0 at Kerbin's distance in vacuum.
- `vessel.solarFlux` is written by `FlightIntegrator` (§1.3).

**Efficiency (`_efficMult`)** (`:791`)
- `temperatureEfficCurve.Evaluate(part.skinTemperature) · timeEfficCurve.Evaluate((UT − launchUT)/86400) · efficiencyMult`. The factor `1.1574074e-5` is 1/86400.
- Default `temperatureEfficCurve` (`:118-135`), used by all stock panels: 4 K → 1.2, 300 K → 1.0, 1200 K → 0.134, 1900 K → 0.02, 2500 K → 0.01.
- Default `timeEfficCurve` is the constant 1 (`:136-149`).
- `efficiencyMult` is persistent (`:69-70`) but recomputed each frame from Mission adjusters (`:479`, `:970-989`).

**Submerged** (`:793-838`): attenuated by depth and `mainBody.oceanDensity`.

**Output** (`:839`): `flowRate = (float)(resHandler.UpdateModuleResourceOutputs(_flowRate) · flowMult)`.
- `UpdateModuleResourceOutputs` (`ACS/ModuleResourceHandler.cs:738-799`) works per output resource:
  - `rate·mult` is in units/s; it requests `−rate·mult·TimeWarp.fixedDeltaTime` through `part.RequestResource`, skipped when ≤ `minAbsValue` = 0 (`:757-770`)
  - it returns the largest `rate·mult`, whether or not the storage accepted it
- `flowMult` affects only the displayed `flowRate`.
- The output resource is built in `OnLoad` from `chargeRate` and `resourceName` when the config has `chargeRate` (`ACS/ModuleDeployableSolarPanel.cs:363-391`). So `resHandler.outputResources[0].rate == chargeRate`.
- Stock chargeRates (`GD/Squad/Parts/...`):

  | Panel | chargeRate |
  |---|---|
  | radial flat | 0.35 |
  | 1x6, 3x2 and their shrouded versions | 1.64 |
  | LgRadialSolar | 2.8 |
  | SP-/OX-10C and -10L | 8.25 |
  | Gigantor | 24.4 |

**Final EC/s** = `chargeRate · sunAOA · temperatureEffic · timeEffic · efficiencyMult · (vessel.solarFlux / SolarLuminosityAtHome) · submergedFactor`.

### 1.3 Where `vessel.solarFlux` comes from (needed for the distance term)

- `FlightIntegrator.sunBody` is static (`ACS/FlightIntegrator.cs:81`). Every FI `Setup()` assigns `Planetarium.fetch.Sun`, or `FlightGlobals.Bodies[0]` when there is no Planetarium (`:235-277`). `Planetarium.fetch.Sun` is the PSystem root body (`ACS/PSystemManager.cs:304-317`), which is Kerbol in our layout.
- `CalculateSunBodyFlux()` (`ACS/FlightIntegrator.cs:1803-1912`):
  - It raycasts in scaled space from the vessel toward `sunBody.scaledBody` with `float.MaxValue` length on `sunLayerMask = 1 << "Scaled Scenery"` (`:689`, `:1845-1867`).
  - If it hits the sun's `ScaledMovement`, d = `ScaleFactor·hit.distance` (`:1878-1889`).
  - If it hits nothing, d = `|Δscaled|·ScaleFactor − sunBody.Radius` (`:1892-1897`).
  - If it hits another body, `directSunlight = false` and flux stays 0 (`:1864`, `:1898-1901`).
  - Otherwise `solarFlux = PhysicsGlobals.SolarLuminosity / (4π d²)` (`:1909`).
- It runs from `ThermoPrecalculate()` (`:1527-1530`) in FI `Update()` (`:1508`) and on the first FixedUpdate (`:1337-1350`).
- FI `FixedUpdate` copies the flux into the vessel:
  - in vacuum: `vessel.solarFlux = solarFlux` (`:1982`)
  - in atmosphere: `vessel.solarFlux = solarFlux *= solarFluxMultiplier` (`:1990-1991`), where `GetSolarAtmosphericEffects(sunDot, density, …)` uses **FI's `sunDot` toward `sunBody`** (`ACS/CelestialBody.cs:2207-2232`)
- FI runs only on loaded vessels: `ShouldBeActive() => vessel.loaded` (`ACS/FlightIntegrator.cs:230-233`).
- `SolarLuminosity` is the private `solarLuminosity` (`ACS/PhysicsGlobals.cs:926`).
  - Stock recomputes it in `CalculateValues()` from the **live** SMA of the home body's top-level ancestor, as `SMA²·4π·solarLuminosityAtHome` (`:2861-2937`).
  - `CalculateValues()` runs on `onFlightGlobalsReady` (`:3117-3119`) and from the debug toolbar (`ACS/DebugToolbar.cs:2315`).
  - The `SolarLuminosityAtHome` setter does **not** recompute it (`ACS/PhysicsGlobals.cs:928-937`).
- Stock readers of `SolarLuminosityAtHome`: the panel (`ACS/ModuleDeployableSolarPanel.cs:789`), FinePrint heat tolerance (`ACS/FinePrint.Utilities/CelestialUtilities.cs:626`), and debug UIs only (grep).

### 1.4 Occlusion (`CalculateTrackingLOS`)

- **Base** (`ACS/ModuleDeployablePart.cs:3102-3135`): false with blocker "aero shielding" if `part.ShieldedFromAirstream && applyShielding`.
- **Panel override** (`ACS/ModuleDeployableSolarPanel.cs:506-656`), run only if the base returns true:
  1. **Scaled ray.**
     - Origin: `ScaledSpace.LocalToScaledSpace(secondaryTransform.position)`.
     - Direction: `(LTS(trackingTransformLocal.position) − LTS(panelRotationTransform.position)).normalized`.
     - Length `float.MaxValue`, mask `planetLayerMask = 1 << "Scaled Scenery"` (layer 10, `:150`) (`:524-526`).
     - A hit whose `transform != trackingTransformScaled` means blocked, with blocker = the hit's GameObject name (`:537-550`). No hit means clear.
  2. **Local ray.**
     - Origin: `secondaryTransform.position + trackingDirection·raycastOffset`, where `raycastOffset` defaults to 0.25 (`:20`).
     - Direction: `(trackingTransformLocal.position − panelRotationTransform.position).normalized`.
     - Length `float.MaxValue`, mask `defaultLayerMask = PhysicalObjects | TerrainColliders | Local Scenery | Default` (`:151`) (`:553-555`).
     - **Any** hit means blocked (`:555-652`). The blocker name is filled only when the PAW is open.
- `ScaledSpace.LocalToScaledSpace(p) = p·(1/6000) − totalOffset` in double (`ACS/ScaledSpace.cs:305-307`).
  - `totalOffset` accumulates as ScaledSpace re-centres on `originTarget` every `LateUpdate` (`:166-190`).
  - `originTarget` is the scaled-space camera (`ACS/PSystemManager.cs:261`). So ray origins sit near the scaled origin, and only far targets lose float precision.
- KSPCF replaces this method with a prefix that always returns false. It reads the same fields (§2.6).

### 1.5 Time warp and unloaded vessels

- **Physics warp:** `Time.fixedDeltaTime = 0.02·timeScale` (`ACS/TimeWarp.cs:1136`), and `TimeWarp.fixedDeltaTime = Time.fixedDeltaTime` (`:289-323`). EC is integrated normally.
- **Rails warp (HIGH):**
  - `TimeWarp.fixedDeltaTime = Time.fixedDeltaTime·curr_rate` (`:289-319`). Each FixedUpdate requests `rate·mult·0.02·warpRate`, so a loaded, packed vessel keeps charging.
  - Eclipse and angle are sampled once per step, every 0.02·rate seconds of game time.
  - Rotation uses `Lerp(…, TimeWarp.deltaTime·trackingSpeed)` (`ACS/ModuleDeployablePart.cs:3188`, with `deltaTime` scaled by the rate under HIGH, `ACS/TimeWarp.cs:251-283`), so panels snap toward the target.
  - FI keeps running for loaded vessels (`ACS/FlightIntegrator.cs:230-233`, `:1463-1508`). I did not trace whether every FixedUpdate branch runs while packed; `partRef.rb` must exist.
- **Unloaded vessels:** no PartModules exist, and `ModuleDeployableSolarPanel` has no catch-up code. Its only UT use is `launchUT` for ageing (`:450-475`, `:791`). **Stock has no background panel EC.**
- **Editor:** `CalculateTracking` returns early outside flight (`ACS/ModuleDeployablePart.cs:3139-3155`), so no EC is computed.

---

## 2. Tracking

### 2.1 Fields

| Field | Location | Notes |
|---|---|---|
| `enum TrackingMode { SUN, HOME, CURRENT, VESSEL, NONE }` | `ACS/ModuleDeployablePart.cs:18-25` | |
| `[KSPField] TrackingMode trackingMode` | `:124-125` | Not persistent; no initializer, so the default is SUN. |
| `[KSPField] bool isTracking = true` | `:56-57` | Not persistent. |
| `trackingSpeed = 0.25` | `:89-90` | |
| `TrackingAlignmentOffset` | `:65-66` | |
| `pivotName = "sunPivot"` | `:92-93` | |
| `alignType` | `:98-99` | |
| `secondaryTransformName` | `:101-102` | |
| `useCurve` (default false) | `:118-119` | |
| `public CelestialBody trackingBody` | `:154` | |
| `public Vessel trackingVessel` | `:156` | |
| `public Transform trackingTransformLocal` | `:160` | |
| `public Transform trackingTransformScaled` | `:162` | |
| `protected Transform secondaryTransform` | `:164` | |
| `panelRotationTransform`, `hasPivot` | `:148`, `:152` | Set in `OnAwake` `:1187-1215` and again in `OnStart` `:1424-1471`. |

- The legacy config key `sunTracking` maps to `isTracking` plus `trackingMode = SUN` (`OnLoad` `:1684-1715`).
- No stock solar panel config sets `trackingMode` (grep of `GD/`). The magnetometer's `ModuleDeployablePart` sets `trackingMode = NONE` (`GD/Squad/Parts/Science/Magnetometer/Magnetometer.cfg:39`).

### 2.2 `OnStart` (`ACS/ModuleDeployablePart.cs:1222-1480`)

- It returns before tracking setup if `state == StartState.None` (`:1358-1370`).
- If `Planetarium.fetch` exists (`:1371`), it switches on `trackingMode` (`:1382-1400`):

  | Mode | `trackingBody` |
  |---|---|
  | CURRENT | `Planetarium.fetch.CurrentMainBody` |
  | HOME | `Planetarium.fetch.Home` |
  | VESSEL | none; `trackingVessel = FindVessel(vesselID)` |
  | NONE | null, and `trackingVessel` null |
  | default (SUN) | `Planetarium.fetch.Sun` |

- Then `GetTrackingBodyTransforms()` (`:1402`).
- **This runs on every `OnStart`:** each vessel load into physics range and each scene load. It resets any retarget back to `Planetarium.fetch.Sun`.
- Module `OnStart` runs in module-list order (`ACS/Part.cs:14625-14707`). `OnStartFinished` runs after all of them (`:14769-14781`).
- The panel's own `OnStart` returns early outside editor and flight, before calling base (`ACS/ModuleDeployableSolarPanel.cs:162-190`). Base is called at `:213`.

### 2.3 Runtime changes inside stock

`FixedUpdate` (`ACS/ModuleDeployablePart.cs:1894-1990`):
- **CURRENT:** if `trackingBody != vessel.mainBody`, it sets the body and calls `GetTrackingBodyTransforms()` (`:1920-1944`).
- **VESSEL:** re-acquires `trackingTransformLocal` if it is null (`:1946-1982`).
- **SUN and HOME are never refreshed after `OnStart`.**

### 2.4 Rotation (`CalculateTracking`, `:3174-3189`)

- `v = panelRotationTransform.InverseTransformPoint(trackingTransformLocal.position)`
- `y = TrackingAlignmentOffset + atan2(v.x, v.z)·57.29578`
- The target is the current rotation × `Euler(0, y, 0)`, approached by `Lerp` with `TimeWarp.deltaTime·trackingSpeed`.
- This is single-axis (local Y) tracking. Non-tracking panels (`isTracking = false`, e.g. `GD/.../radialFlatSolarPanel.cfg:31`) skip the rotation but still compute the angle, line of sight and EC.

### 2.5 `GetTrackingBodyTransforms()` (`public virtual`, `:3313-3361`) and runtime retargeting

- If `trackingBody != null`:
  - `trackingTransformLocal = trackingBody.transform`
  - `trackingTransformScaled = trackingBody.scaledBody.transform`, **only if `scaledBody` is non-null** (`:3315-3347`)
- Else, if `trackingVessel != null`: `trackingTransformLocal = trackingVessel.vesselTransform` (`:3349-3360`).
- **Otherwise nothing is cleared.**

Consequences of setting `trackingBody` at runtime and calling it again:
- The next FixedUpdate uses the new transforms everywhere: direction (`:3172`), LOS (`:524,537,553`), rotation (`:3185`), angle, the useCurve distance (`ACS/ModuleDeployableSolarPanel.cs:785`) and the status text (`:3234`).
- Nothing else in the module caches the body. The panel turns toward the new star at `trackingSpeed` per second of `deltaTime`. For a tracking panel, `sunAOA` is low for a few seconds while it swings.
- Setting `trackingBody = null` does **not** stop tracking: the old transforms remain.
  - To stop the stock panel, set `trackingTransformLocal = null`. `updateFSM` then never calls `CalculateTracking`, so there are no `UpdateModuleResourceOutputs` calls and no EC (`:2607-2667`). The displayed `flowRate` keeps its last value.
- A body without `scaledBody` leaves a **stale** `trackingTransformScaled`. Every scaled hit on the new star then counts as "blocked."
- The retarget survives SOI changes, docking and undocking (no code path resets SUN). It is lost on the next `OnStart`.
- Only retarget modules with `trackingMode == SUN`. CURRENT is overwritten every frame (`:1920-1944`); HOME, VESSEL and NONE mean something else.

### 2.6 KSPCF compatibility (`OptimizedModuleRaycasts`, fetched from KSPCF master)

- It is a Harmony prefix on `ModuleDeployableSolarPanel.CalculateTrackingLOS` that **always returns false** (skips the original). Any patch on that method's original body is dead when KSPCF is installed; a postfix still runs.
- It reads `trackingTransformLocal`, `trackingTransformScaled`, `planetLayerMask`, `secondaryTransform`, `raycastOffset`, `defaultLayerMask`, `vessel` and `part`. It does not read `trackingBody` or `panelRotationTransform`.
- Its scaled ray starts at the **vessel** position, not the panel.
- It caches the scaled-ray result per (trackingTransformLocal instance ID, vessel ID) within one fixed step.
- **So retargeting through `trackingBody` and `GetTrackingBodyTransforms()` is fully KSPCF-compatible:** a changed transform gives a new cache key.

---

## 3. Other modules that read the tracked sun

| Module | What it does with the sun | Evidence |
|---|---|---|
| **`ModuleGroundSciencePart`** (Breaking Ground solar panel: `isSolarPanel = true`, `TrackSun = true`, `powerUnitsProduced = 1`; `GD/SquadExpansion/Serenity/Parts/DeployedScience/solarPanel.cfg`) | Has its **own protected** `trackingBody` and `trackingTransformScaled` (`ACS/ModuleGroundSciencePart.cs:79,87`), set once in `OnStart` to `Planetarium.fetch.Sun` (`:444-465`). See notes below the table. | `ACS/ModuleGroundSciencePart.cs` |
| `DeployedScienceCluster.UpdatePowerState` | Loaded solar parts count `ActualPowerUnitsProduced`; **unloaded solar parts count the full `PowerUnitsProduced`, with no sun check** | `ACS/Expansions.Serenity.DeployedScience.Runtime/DeployedScienceCluster.cs:289, 359, 363` |
| **`ModuleRobotArmScanner`** (Serenity, `: ModuleDeployablePart`) | `base.OnStart` sets `trackingBody` to the Sun through the default SUN mode (`:510`). It then overrides `updateFSM` (`:1971`) and repurposes `trackingTransformLocal` as the scan target (`= scanROC.transform` `:1315`, `= null` `:1829`). **It never uses the sun.** Nothing to do. | `ACS/Expansions.Serenity/ModuleRobotArmScanner.cs` |
| **`ModuleDeployableRadiator`** (folding radiators; `isTracking` default true, `pivotName = Pivot`) | Pure `ModuleDeployablePart` behaviour (`ACS/ModuleDeployableRadiator.cs:1-71`): the pivot rotates toward `trackingBody`, which also sets drag cubes (`ACS/ModuleDeployablePart.cs:3264-3307`). **Cosmetic and drag only.** Cooling is `ModuleActiveRadiator` and is unrelated. Retarget it like panels. | `GD/Squad/Parts/Thermal/FoldingRadiators/foldingRadLarge.cfg:43-55` |
| **`ModuleDeployableAntenna`** | Inherits SUN tracking. Stock dishes set `isTracking = false` (e.g. `GD/Squad/Parts/Utility/commsDish16/commsAntenna16.cfg:35`). The LOS only feeds the PAW status string; no gameplay effect. | `ACS/ModuleDeployableAntenna.cs` (no tracking override) |
| Magnetometer `ModuleDeployablePart` | `trackingMode = NONE`; nothing to do | `GD/Squad/Parts/Science/Magnetometer/Magnetometer.cfg:39` |

**`ModuleGroundSciencePart` details**
- **`FixedUpdate`** (`:674-939`) requires `TrackSun`, deployed on ground, enabled, `secondaryTransform` and `trackingBody`, and only evaluates **when `TimeWarp.CurrentRate == 1`** (`:746`).
  - Direction: `trackingBody.transform.position − part.position` (`:756`).
  - If LOS: `ActualPowerUnitsProduced = powerUnitsProduced`, i.e. full power (`:789`).
  - If not: 0 (`:882`).
  - **There is no distance or luminosity term.**
- **Rotation:** `Atan2(v.y, v.z)` about `localRotationAxis`, then `Lerp` (`:802-854`).
- **LOS** (`:943-1081`):
  - Scaled ray with direction `LTS(trackingBody.transform.position).normalized` (`:946`), which is a position normalised from the scaled origin rather than a true direction.
  - Local ray with direction `trackingBody.transform.position.normalized` (`:979`).
  - Both use `float.MaxValue` length and the same layer masks as the panel (`:492-493`).
- **Retargeting:** set the protected `trackingBody` and `trackingTransformScaled` through Publicizer or `FieldInfo`. The LOS reads `trackingBody.transform` live.

No other stock class references `trackingBody` or `trackingTransform*`: the grep found only the four files above. `DeltaVPartInfo` (`:46-52,123`) and the PreFlightTests only check for the presence of a panel.

---

## 4. What stock does today in a foreign system (ProxyStar 1e13 m from Kerbol, Kerbol = `Planetarium.fetch.Sun`)

Constants:
- d_ref = Kerbin SMA = 13,599,840,256 m.
- `SolarLuminosityAtHome` = 1360 (`KSP/Physics.cfg:26`).
- `solarLuminosity` = 4π·d_ref²·1360 = 3.161e24 W (`ACS/PhysicsGlobals.cs:2937`), assuming the home SMA is unchanged.

**Panel (`useCurve = false`)**
1. `trackingBody` = Kerbol (`ACS/ModuleDeployablePart.cs:1398`). The panel rotates to face Kerbol, a dim point. `sunAOA` uses the Kerbol direction.
2. **LOS, scaled.** The ray from the vessel's scaled position (near the scaled origin, which follows the camera) heads toward Kerbol at about 1.67e9 scaled units.
   - It is blocked only if a foreign planet, a parked pool slot with a live scaled collider, or the ProxyStar's own scaled collider lies on that line.
   - A ProxyStar block needs the vessel inside the ProxyStar's shadow cylinder as seen from Kerbol.
   - Otherwise it either hits Kerbol's collider (`hit.transform == trackingTransformScaled`) or hits nothing, which also counts as clear (`ACS/ModuleDeployableSolarPanel.cs:526-552`).
   - **"Night" follows the Kerbol direction, not the ProxyStar.**
3. **Distance:** FI flux from Kerbol, `SolarLuminosity/(4πd²)`:

   | D_proxy (m) | Flux (W/m²) | `_distMult` | Gigantor (24.4) EC/s | 1x6 (1.64) EC/s | OX-10C (8.25) EC/s |
   |---|---|---|---|---|---|
   | 1e12 | 0.2515 | 1.85e-4 | 4.5e-3 | 3.0e-4 | 1.5e-3 |
   | **1e13** | **2.515e-3** | **1.85e-6** | **4.5e-5** | **3.0e-6** | **1.5e-5** |
   | 1e14 | 2.515e-5 | 1.85e-8 | 4.5e-7 | 3.0e-8 | 1.5e-7 |

   - Values are before cos and efficiency. The PAW shows `0.000` (format `F3`, `ACS/ModuleDeployableSolarPanel.cs:34-38,49`).
   - The planet's orbit around the ProxyStar changes d by about 0.1% at 1e13.
   - In atmosphere, attenuation uses Kerbol's `sunDot` (`ACS/FlightIntegrator.cs:1865,1990`; `ACS/CelestialBody.cs:2207-2232`).
4. **The ProxyStar contributes nothing.** No stock code reads any body except `Planetarium.fetch.Sun` or `Bodies[0]` for flux or panels.
5. **Temperature side effect.** Without a ProxyStar flux into FI, parts drift toward `SpaceTemperature` = 4 K (`KSP/Physics.cfg:25`), where `temperatureEfficCurve` = 1.2 (`ACS/ModuleDeployableSolarPanel.cs:130`). This is harmless while EC is about 0, but it would inflate EC by up to 20% if only the distance term were fixed.

**Float precision at these distances**
- Local Kerbol position: at 1e13 the ulp is 2^20 m ≈ 1.05e6 m (at 1e12: 65 km; at 1e14: 8.4e6 m). The direction error is ≤ about 1e-7 rad, so angle and rotation are fine.
- Scaled Kerbol position: at 1.67e9 units the ulp is 128 units (768 km). Kerbol's scaled radius is about 43,600 units (R ≈ 2.616e8 m, from memory), so the hit-or-miss test is reliable.
  - Either way the result is "clear", because a miss also counts as clear for both the panel and FI (`ACS/FlightIntegrator.cs:1892-1897`).
  - Whether PhysX ray-vs-sphere stays accurate with |origin−centre|² ≈ 2.8e18 against r² ≈ 1.9e9 is **UNVERIFIED** and does not matter for the outcome.
- After retargeting to the ProxyStar (§5), panel rays span only the in-system distance, e.g. 1.36e10 m: 2.3e6 scaled units, ulp 0.25 unit = 1.5 km. **So D_proxy no longer affects panel precision.** Ray origins are near the scaled origin (`ACS/ScaledSpace.cs:166-190,305-307`).

**Breaking Ground solar panel today:** **full** power whenever Kerbol is not occluded, at any distance (`ACS/ModuleGroundSciencePart.cs:756-789`). When unloaded it is always full (`DeployedScienceCluster.cs:363`).

---

## 5. Design options for M2

**Common requirements**
- One star per system in M2.
- Luminosity must enter only through flux, with **`SolarLuminosityAtHome` pinned at 1360** (finding 0.5). The planned `FluxAtReferenceWm2` → `SolarLuminosityAtHome` mapping in `PG/src/ProceduralGalaxies.Core/Ksp/KspSpecs.cs:162-166` must change. Otherwise every stock-panel option loses luminosity scaling, and option (c) must divide by 1360 explicitly.
- If the mod writes the private `solarLuminosity`, stock overwrites it on every `onFlightGlobalsReady` (`ACS/PhysicsGlobals.cs:3117-3119`), so re-apply it after that event.

### (a) Retarget stock modules, with luminosity through the FI flux patch

**Distance and luminosity**
- Panels already compute `vessel.solarFlux/1360`.
- The planned flux patch (MFI post hook or Harmony postfix on `FlightIntegrator.CalculateSunBodyFlux`, another agent's area) adds `L_proxy/(4π·d²)` in double, with an occlusion raycast toward the ProxyStar. Here L_proxy is the KSP-scale W from `KspSpecs.LuminosityW` and d comes from `Vector3d` positions.
- The flux reaches the panels through `ACS/FlightIntegrator.cs:1982/1991` with no panel code at all.
- **For "nothing from Kerbol"**, the FI patch should drop Kerbol's term in a foreign system, which is otherwise 1.85e-6 of nominal. It should also set `sunVector`, `sunDot` and `directSunlight` from the ProxyStar, so that atmospheric attenuation (`ACS/CelestialBody.cs:2207-2232`) and heating use the right direction.

**Tracking**
- For every loaded `ModuleDeployablePart` with `trackingMode == SUN`, set `trackingBody = currentStar` and call `GetTrackingBodyTransforms()`. This covers panels, radiators and antennas.
- Set `ModuleGroundSciencePart.trackingBody` and `trackingTransformScaled` by reflection.
- Re-apply after every `OnStart`. Two cheap ways:
  1. **A `VesselModule`.** Stock auto-attaches every `VesselModule` subclass to every vessel (`ACS/VesselModuleManager.cs:36-68,128-159`), so no part edits and no MM are needed. In `FixedUpdate`, compare references and retarget when they differ.
  2. **A Harmony postfix on `ModuleDeployablePart.GetTrackingBodyTransforms`** (public virtual; no stock subclass overrides it) that substitutes the current star when `trackingMode == SUN`. A switch then only needs to call `GetTrackingBodyTransforms()` on loaded modules.
- In the home system, do nothing.

**What breaks or is limited**
- Panels with `useCurve = true` (none in stock; some mods may) get `powerCurve(distance to ProxyStar)` with Kerbol-calibrated keys and no luminosity factor. Detect them and either accept that or fall back to (c) for those parts. Writing `efficiencyMult` does not help (overwritten at `ACS/ModuleDeployableSolarPanel.cs:479`).
- Binaries (later phases): `vessel.solarFlux` is a sum over stars, but the angle and LOS apply to one tracked star, so EC is wrong when stars are far apart in the sky.
- One frame at Kerbol after each `OnStart` with the VesselModule variant (EC about 0); none with the postfix variant.
- Kerbalism replaces stock panel EC. Step aside, as 06 already says.
- Breaking Ground panels stay binary (full power whenever visible) at any luminosity. That is a stock limitation; it could be scaled by Harmony if wanted.
- Unloaded vessels: no stock panel EC exists, so nothing to fix. Deployed-science clusters always count full power when unloaded (stock behaviour, star-agnostic).

**Cost:** negligible. It is KSPCF-compatible (§2.6) and needs neither MM nor part-compile edits.

### (b) Harmony patch on the energy method (`PostCalculateTracking`, `ACS/ModuleDeployableSolarPanel.cs:658`)

- **b1, prefix that replaces the method (`return false`).** Re-implement the angle, distance, efficiency, submerged and output steps (clean-room from §1.2). The distance term becomes `Σ_stars flux_i/1360`, weighted per star by angle and LOS, which supports multi-star.
  - The panel's own LOS call covers only the tracked star. For other stars you need your own raycasts, because KSPCF's prefix reads `trackingTransform*` from the instance.
- **b2, transpiler** that replaces the `vessel.solarFlux / SolarLuminosityAtHome` load with a call into the mod. It is small, and KSP is frozen at 1.12.5, but it is brittle with other transpilers.
- **Distance and luminosity:** computed analytically in the patch, so no dependency on FI flux.
- **What breaks:**
  - It conflicts with any other mod patching `PostCalculateTracking`. None are known for stock; Kerbalism and Kopernicus are excluded.
  - Do **not** patch `CalculateTrackingLOS`'s body: KSPCF's prefix skips it.
  - A postfix cannot undo the resource request already made (`:839`), so only a prefix or transpiler works.
  - Subclasses that override `PostCalculateTracking` without calling base are not covered.
  - Re-implementing about 180 lines of stock logic carries version risk, and the code must not be copied from the decompile.
  - Tracking still needs (a)'s retarget for rotation and the PAW status.

### (c) A separate PartModule (the Kopernicus pattern, clean-room)

**What it does**
- One star (home): no-op.
- Foreign system:
  - Suppress stock output. Either set the stock `resHandler.outputResources[0].rate = 0` and restore the prefab value when returning home, or set `trackingTransformLocal = null`, which also stops rotation (§2.5).
  - Compute EC itself: chargeRate × the angle formula per panel type (§1.2), × its own LOS raycasts per star, × `Σ L_i/(4π d_i²)/1360`, × the temperature and time curves read from the stock module. Request EC with `part.RequestResource`.
  - Hide the stock PAW fields (`Fields["flowRate"]`, `Fields["sunAOA"]`).
  - Persist the tracked star by galaxy-stable ID (06 §4.6).

**Adding it without ModuleManager**
1. **Edit `GameDatabase` before parts compile.**
   - From a `[KSPAddon(Startup.Instantly, true)]`, insert a custom `LoadingSystem` (API: `IsReady`, `StartLoad`, `ProgressTitle`, `ProgressFraction`, `LoadWeight`; `ACS/LoadingSystem.cs`) into `LoadingScreen.Instance.loaders` (`ACS/LoadingScreen.cs:587`) just **before** the `PartLoader` entry.
   - In it, append `MODULE { name = PGSolarPanel }` to every `GameDatabase.Instance.GetConfigs("PART")` node that has `MODULE[ModuleDeployableSolarPanel]`. `PartLoader` reads exactly these configs (`ACS/PartLoader.cs:385`).
   - This is how MM itself works. Inserted right before `PartLoader`, it also runs after MM's patching when MM is present.
2. **Harmony postfix on the private `PartLoader.ParsePart`** (`ACS/PartLoader.cs:1725`) that calls `AddModule("PGSolarPanel")` on the result's prefab.
   - Stock does the same for `ModuleTripLogger` (`:2903`).
   - `CompilePartInfo` runs afterwards (`:1537` then `:1588`), so the PAW and editor info include the module.
   - That `__result.partPrefab` is already set inside `ParsePart` is **UNVERIFIED**.
3. **Add to prefabs at the main menu** (`PartLoader.LoadedPartsList`). This is the least clean option: no `moduleInfos`, and it runs after craft thumbnails.

**Rules for any of the three**
- Append **at the end** of the module list.
- Save compatibility: `Part.LoadModule` matches by index and falls back to the **first** module with the same name (`ACS/Part.cs:15197-15318`).
  - Inserting in the middle misroutes state when a part has duplicate module names.
  - Old saves give the new module its defaults (warning only, `:15230/15247`).
  - Removing the mod later logs "no PGSolarPanel module found… Skipping" (`:15314`); harmless.
- MM (when present) could instead use `:NEEDS[!Kerbalism,!RealismOverhaul]`. Without MM, do the same check in code (`AssemblyLoader.loadedAssemblies`).

**What breaks or costs**
- Most code and UI.
- You must keep the stock module's rotation (retarget it anyway) or reimplement it.
- Restoring stock output when returning home.
- Mods that read `ModuleDeployableSolarPanel.flowRate` see 0.
- It is the only option that does binaries cleanly and per panel.

### Recommendation

**For M2, use (a).**
- Host it in a `VesselModule` (always present, no MM, no part-compile hook), or in a one-line Harmony postfix on `GetTrackingBodyTransforms`.
- Retarget SUN-mode `ModuleDeployablePart`s (panels, radiators, antennas) and `ModuleGroundSciencePart`.
- Let the FI flux patch carry distance and luminosity.
- Pin `SolarLuminosityAtHome = 1360` and fix the `KspSpecs.FluxAtReferenceWm2` usage.
- The FI patch must zero Kerbol's term and point `sunVector`/`sunDot` at the ProxyStar in foreign systems.

This satisfies the M2 exit criterion (correct EC, nothing from Kerbol) with the least code, and it is KSPCF-compatible. The "own panel module, always present, no-op with one star" in the plan becomes this VesselModule.

**Defer (c)** to the phase that adds binaries or companion stars. Add it at part-compile time with the `LoadingSystem` approach, not a hard MM dependency. Avoid (b) unless (c) proves too heavy; if used, prefer b1 over b2.

---

## 6. Status of the 06 **UNVERIFIED** items in this area

| 06 item | Status | Evidence |
|---|---|---|
| §1.5 `ModuleDeployablePart.TrackingMode` (`SUN, HOME, CURRENT, VESSEL, NONE`) | **Confirmed** (order as listed; default SUN) | `ACS/ModuleDeployablePart.cs:18-25,124-125` |
| §1.5 How stock scales output with distance (`powerCurve`/`useCurve`) | **Contradicted in part.** Both fields exist, but stock parts use the `useCurve = false` path: `vessel.solarFlux / SolarLuminosityAtHome`. | `ACS/ModuleDeployableSolarPanel.cs:60-61,773-790`; `ACS/ModuleDeployablePart.cs:118-119`; grep of `GD/` |
| §1.5 Default `trackingBody` set in `OnStart` | **Confirmed:** `Planetarium.fetch.Sun` (= PSystem root) for SUN mode | `ACS/ModuleDeployablePart.cs:1382-1402`; `ACS/PSystemManager.cs:317` |
| §1.5 / §3.2 Exact name of the EC method | **Resolved:** `PostCalculateTracking(bool, Vector3)`, output through `resHandler.UpdateModuleResourceOutputs` | `ACS/ModuleDeployableSolarPanel.cs:658,839` |
| §3.2 "Panel tracking: `trackingBody` then `GetTrackingBodyTransforms()`: Verified" | **Confirmed, with caveats:** a null body does not clear; a missing `scaledBody` leaves a stale scaled transform; `OnStart` resets it; CURRENT mode overwrites it every frame | `ACS/ModuleDeployablePart.cs:3313-3361,1382-1402,1920-1944` |
| §3.2 / §1.5 "Do not prefix `CalculateTrackingLOS` (KSPCF already has one)" | **Confirmed.** The KSPCF prefix returns false on every path and reads `trackingTransformLocal`/`Scaled` | KSPCF master `Performance/OptimizedModuleRaycasts.cs` (fetched) |
| §4.17 "Stock background solar EC … believed to hard-code the sun" | **Contradicted.** There is no stock background EC for `ModuleDeployableSolarPanel`. Deployed science counts full power for unloaded solar parts, with no sun at all. | `ACS/ModuleDeployableSolarPanel.cs` (no catch-up); `ACS/FlightIntegrator.cs:230-233`; `DeployedScienceCluster.cs:359-363` |
| §1.5 Radiators: `ModuleDeployableRadiator` has `trackingBody` etc. | **Confirmed.** Inherited; the effect is cosmetic rotation and drag cubes only | `ACS/ModuleDeployableRadiator.cs`; `ACS/ModuleDeployablePart.cs:3174-3189` |
| §1.3 / §4.1 Whether stock recomputes `solarLuminosity` from the live home SMA (adjacent) | **Confirmed it does**, on each `onFlightGlobalsReady`, from the home body's top-level ancestor relative to `Planetarium.fetch.Sun`. The `SolarLuminosityAtHome` setter does not recompute it. | `ACS/PhysicsGlobals.cs:2861-2937,3117-3119,928-937` |
| §1.4 Where `FlightIntegrator.sunBody` is assigned (adjacent) | **Resolved:** in `FlightIntegrator.Setup()` on every FI setup, from `Planetarium.fetch.Sun` | `ACS/FlightIntegrator.cs:235-277` |
| §4.3 Float precision threshold at 1e13 m (as it affects panels) | **Partly resolved.** Panel rays toward Kerbol stay usable at 1e12–1e14 (§4). After retargeting, D_proxy no longer matters for panels. PhysX behaviour at about 1.7e9 scaled units is still **UNVERIFIED** in game. | §4 |

## 7. Still unknown: needs an in-game test

- Whether FI's `FixedUpdate` flux path runs fully for packed (rails-warp) vessels: panel EC during rails warp depends on `vessel.solarFlux` staying fresh.
- Whether the ProxyStar clone's scaled collider sits on the `scaledBody` root, so that `hit.transform == trackingTransformScaled` holds. A collider on a child would make the panel always "blocked by <ProxyStar>".
- Whether parked or hidden pool slots keep active scaled colliders that could block panel or FI rays.
- Whether any installed mod part sets `useCurve = true`.
- PhysX ray-vs-collider accuracy for Kerbol's scaled collider at 1.7e9 to 1.7e10 units (affects only the Kerbol term, which (a) removes).
