# M2 research: solar flux, heating, physics constants, radiators, atmosphere temperature

> Written for M2 (2026-11-30) from an ILSpy decompile of KSP 1.12.5 `Assembly-CSharp.dll`. Line references such as `acs/FlightIntegrator.cs:81` point into that decompile, which is not in the repo; regenerate it with `ilspycmd -p -o acs <KSP>/KSP_x64_Data/Managed/Assembly-CSharp.dll`. Plan built on it: `docs/m2-plan.md`.

Scope: KSP 1.12.5 stock code (ILSpy output). All `acs/` paths are under
`/tmp/claude-1000/-home-ayd-Desktop-Procedural-Galaxies/00bb144c-940d-47f0-9e45-cde5f660739b/scratchpad/acs/`.
Line numbers are those of the decompiled files (ILSpy control-flow noise included).
Third-party checks used only metadata names (`strings`, `monodis --method/--memberref`) from installed DLLs:
ModularFlightIntegrator 1.2.10.0 (`~/Documents/KSP DEV Instances/RSS-RO/GameData/ModularFlightIntegrator`, MIT) and
KSPCommunityFixes 1.38.1 (`.../FAK1/GameData/KSPCommunityFixes`, MIT). No mod code was read or copied.

Context assumption (from the brief and `src/ProceduralGalaxies/Pool/PoolInjector.cs:248-262`): Kerbol stays the root
and `Planetarium.fetch.Sun`; the ProxyStar `PGSlot00` is a clone of Kerbol's PSystemBody, `isStar = true`, orbiting
Kerbol at D_proxy ≈ 1e13 m. Foreign planets orbit the ProxyStar.

---

## 0. Short answer

- `FlightIntegrator.sunBody` is a **public static** field (`acs/FlightIntegrator.cs:81`). It is written only in
  `Setup()` (`:273` `Planetarium.fetch.Sun`, else `:277` `FlightGlobals.Bodies[0]`), and that write happens **before**
  the vessel/part checks, so every `Setup()` call resets it, including the failed calls that repeat every
  `FixedUpdate`/`Update` while a vessel is still loading (`:1153-1169`, `:1482-1494`).
- Stock flux is fully driven by two inputs: `sunBody` and the private `PhysicsGlobals.solarLuminosity`.
  If `sunBody = ProxyStar` and `solarLuminosity = L_proxy`, stock code already gives the right sun vector, occlusion,
  distance, flux, atmospheric attenuation, planet IR/albedo, latitude/season temperature offsets, analytic (warp)
  heating, and the value stock solar panels read (`vessel.solarFlux`). Kerbol then contributes exactly zero.
  **For single-star systems M2 does not need a flux postfix.**
- Stock **does** recompute `solarLuminosity` from the live home-body SMA: `PhysicsGlobals.CalculateValues()`
  (`acs/PhysicsGlobals.cs:2861-2938`), run on every `GameEvents.OnFlightGlobalsReady` (`:3006`, `:3117-3120`).
- **Do not encode stellar luminosity in `SolarLuminosityAtHome`** (contradicts research 06 TL;DR, §3.1 step 4, §5.4).
  Stock panels compute `_distMult = vessel.solarFlux / PhysicsGlobals.SolarLuminosityAtHome`
  (`acs/ModuleDeployableSolarPanel.cs:789`), so scaling both by L cancels L out of panel output. Keep
  `SolarLuminosityAtHome = 1360` and write only `solarLuminosity`.
- Crash hazard: if `sunBody` is not an ancestor of a loaded vessel's atmospheric main body,
  `CelestialBody.GetAtmoThermalStats` dereferences the root's null orbit (`acs/CelestialBody.cs:2100-2101`). The rule
  must be: `sunBody = ProxyStar` only for vessels whose main-body chain contains the ProxyStar.

---

## 1. Solar flux path in `FlightIntegrator`

### 1.1 Call chain and timing

| Step | Where | Notes |
|---|---|---|
| `OnStart()` | `acs/FlightIntegrator.cs:687-692` | sets **static** `sunLayerMask = 1 << LayerMask.NameToLayer("Scaled Scenery")` (`:689`; field `:167`), hooks events, calls `Setup()` |
| `OnLoadVessel()` | `:694-739` | calls `Setup()` if `!setupRun` and `partRef.started` (`:734`) |
| `OnUnloadVessel()` | `:741-744` | `setupRun = false`, so the next frame runs `Setup()` again |
| `FixedUpdate()` | `:1151` | if `!setupRun`, `Setup()` (`:1168`); caches `PhysicsGlobals.RadiationFactor`/`SpaceTemperature` per physics frame (`:1258-1259`); `vessel.distanceToSun` from `sunBody.bodyTransform.position` (`:1336`); **first frame only** calls `ThermoPrecalculate()` (`:1350`); then `CalculateConstantsAtmosphere()` (`:1363`) or `CalculateConstantsVacuum()` (`:1367`); background radiation temperature (`:1370-1371`) |
| `Update()` | `:1463` | if `!setupRun`, `Setup()` (`:1493`); **every render frame** `ThermoPrecalculate()` (`:1508`); occlusion update every `OcclusionMinStep` |
| `ThermoPrecalculate()` | `:1527-1530` | public virtual; just calls `CalculateSunBodyFlux()` |
| `CalculateSunBodyFlux()` | `:1803-1914` | protected virtual; see 1.2 |

So flux is computed per render frame (`Update`), and consumed per physics frame (`FixedUpdate`).

### 1.2 `CalculateSunBodyFlux()` (`acs/FlightIntegrator.cs:1803-1914`)

1. Returns early if `vessel == null`, the vessel is DEAD, or `currentMainBody == null` (`:1805-1842`).
2. `vessel.directSunlight = false` (`:1844`).
3. Positions in **scaled space**: vessel = `ScaledSpace.LocalToScaledSpace(integratorTransform.position)` (`:1845`),
   star = `sunBody.scaledBody.transform.position` (`:1846`). `num = |star − vessel|` in scaled units (`:1848`).
4. `sunVector = (star − vessel)/num` (`:1862`); ray from the vessel along `sunVector` (`:1863`); `solarFlux = 0` (`:1864`);
   `sunDot = sunVector · vessel.upAxis` (`:1865`).
5. Planet IR/albedo and the atmospheric temperature offset:
   `currentMainBody.GetAtmoThermalStats(true, sunBody, sunVector, sunDot, vessel.upAxis, altitude, out atmosphereTemperatureOffset, out bodyEmissiveFlux, out bodyAlbedoFlux)` (`:1866`). This runs even when the star is occluded.
6. Occlusion: `Physics.Raycast(ray, out hit, float.MaxValue, sunLayerMask)` (`:1867`).
   - Hit: lit only if `hit.transform.GetComponent<ScaledMovement>().celestialBody == sunBody` (`:1878`, **no null check**);
     then `realDistanceToSun = ScaleFactor · hit.distance` (`:1889-1890`), i.e. distance to the star's collider surface.
   - No hit: lit, `realDistanceToSun = num · ScaleFactor − sunBody.Radius` (`:1895-1896`).
   - Hit something else: unlit, return with `solarFlux = 0` (`:1898`).
7. Flux: `solarFlux = PhysicsGlobals.SolarLuminosity / (4π · realDistanceToSun²)` (`:1909`).

Fields read: static `sunBody` (`:81`), static `sunLayerMask` (`:167`), `PhysicsGlobals.SolarLuminosity` (get-only,
`acs/PhysicsGlobals.cs:926`), `ScaledSpace.ScaleFactor`. Not read: `SolarLuminosityAtHome`, `SolarInsolationAtHome`,
`RadiationFactor`. There is no `HomeBodySMA` anywhere in stock (no match in `acs/`); the stock equivalent is the inline
loop in `PhysicsGlobals.CalculateValues` (§2).

Instance outputs: `realDistanceToSun` (`:83`), `solarFlux` (`:85`), `sunVector` (`:91`), `sunDot` (`:93`),
`atmosphereTemperatureOffset` (`:105`), `bodyAlbedoFlux` (`:107`), `bodyEmissiveFlux` (`:109`), and `vessel.directSunlight`.

### 1.3 Downstream consumers (all use the single `solarFlux`/`sunVector`)

- Atmospheric attenuation, **in place**: `CalculateConstantsAtmosphere` does
  `GetSolarAtmosphericEffects(sunDot, density, ...)` then `vessel.solarFlux = (solarFlux *= solarFluxMultiplier)`
  (`acs/FlightIntegrator.cs:1990-1991`); attenuation uses `PhysicsGlobals.SolarInsolationAtHome` and
  `Planetarium.fetch.Home.atmDensityASL` (`acs/CelestialBody.cs:679-713`), star-independent.
  Vacuum: `vessel.solarFlux = solarFlux` (`acs/FlightIntegrator.cs:1982`). Stock quirk: with several `FixedUpdate`s per
  `Update`, the in-place multiply compounds. A hook that sets `solarFlux` must run in the flux step, not after it.
- Part heating: `PrecalcRadiation` (`:5603`): `absorbScalar = absorptiveConstant · RadiationFactor · 0.001` (`:5606-5608`),
  `bodyFlux = bodyEmissiveFlux + bodyAlbedoFlux` (`:5610`); if `directSunlight` (`:5633`), `GetSunArea` (`:5655`, area of
  the drag cube along `sunVector`, `:5842-5864`) and `ptd.sunFlux = absorbScalar · solarFlux` (`:5667`).
- Part-to-part shadowing: `UpdateOcclusionSolar` uses `sunVector` (`:7110-7135`).
- Analytic (high-warp) temperature: `if (vessel.directSunlight) solar = area · solarFlux · cacheRadiationFactor`
  (`:3394-3405`); body flux `:3407-3419`.
- Stock panels: `vessel.solarFlux / SolarLuminosityAtHome` in `ModuleDeployableSolarPanel.PostCalculateTracking`
  (`acs/ModuleDeployableSolarPanel.cs:658`, `:789`), unless `useCurve` (`:774-785`; `useCurve` field
  `acs/ModuleDeployablePart.cs:119`; no stock part in `Almost-Stock/GameData/Squad` sets it).
- Debug only: `AeroGUI` uses `FlightIntegrator.sunBody` (`acs/AeroGUI.cs:648`) and `Planetarium.fetch.Sun` (`:489-503`).
- No other stock reader of `FlightIntegrator.sunBody` (`grep` over `acs/`: only `AeroGUI.cs:648` and `CelestialBody`
  parameter names).

### 1.4 `sunBody`: static or per instance, and safe runtime change

- **Static, one per process** (`acs/FlightIntegrator.cs:81`). `sunLayerMask` is also static (`:167`) and is reset by
  every FI `OnStart` (`:689`).
- Written only in `Setup()` (`:235`, public virtual). The assignment (`:261-277`) comes before the `vessel == null` /
  `partRef.started` checks (`:280+`), so it fires even on the repeated failed `Setup()` calls while parts start (and
  KSPCF's `PartStartStability` deliberately delays the first valid FI run, its CHANGELOG 1.10.0 line 379).
  A single write at switch time is therefore not enough.
- Safe ways to change it: (a) Harmony **postfix on `FlightIntegrator.Setup()`** (no override in MFI 1.2.10 or KSPCF
  1.38.1: neither DLL contains the string "Setup"); (b) a per-call **prefix on `FlightIntegrator.ThermoPrecalculate()`**
  (public virtual, `:1527`; neither MFI nor KSPCF names it), which runs before MFI's flux dispatcher and whichever mod
  owns MFI's flux-override slot. Main thread only; FI is a `VesselModule` active only for loaded vessels (`:230-233`).
- Changing `Planetarium.fetch.Sun` (plain public field, `acs/Planetarium.cs:76`, set once at `acs/PSystemManager.cs:317`)
  is not an option: it also drives the PhysicsGlobals d_ref chain, `solarDayLength`, panel tracking, map and orbits.

### 1.5 Hazards inside the stock flux path

- **NRE in `GetAtmoThermalStats`** when `sunBody` is not an ancestor of an atmospheric `currentMainBody`:
  `GetBodyReferencing(this, sunBody)` (`acs/CelestialBody.cs:1854-1915`) walks `referenceBody` up and stops at the root,
  whose `orbit` is `null` (getter returns null without an `orbitDriver`, `:363-385`; `referenceBody` returns `this` for the
  root, `:400-421`). Then `bodyReferencing.orbit.trueAnomaly` throws (`:2100-2101`). Cases: `sunBody = ProxyStar` with a
  vessel at Kerbin (atmosphere), or at Kerbol if Kerbol has an atmosphere (asset data, not visible in code; the ProxyStar
  clone inherits the same flag). The reverse mistake (`sunBody = Kerbol` at a foreign planet) does not throw, but uses the
  ProxyStar's orbit around Kerbol for season/eccentricity terms and gives the 1e13 m Kerbol flux.
- **NRE in the occlusion test** if the ray hits any collider on layer 10 ("Scaled Scenery") without a `ScaledMovement`
  (`acs/FlightIntegrator.cs:1878`). Relevant to any galaxy/star impostor with a collider on that layer (P5) and to hidden
  pool slots. A hidden slot's scaled collider between vessel and star gives a false eclipse.
- The ProxyStar's scaled object must carry exactly one `ScaledMovement` bound to the ProxyStar CB. Stock adds one per
  spawned body (`acs/PSystemManager.cs:361`, `acs/ScaledMovement.cs:22-32`); `GetComponent` returns the first, so a
  stale one copied from the Kerbol prefab would make the star never "hit" itself and yield zero flux. If it has no
  collider at all, the no-hit branch applies: always lit, no eclipses.
- Precision: `LocalToScaledSpace(p) = p/6000 − totalOffset` (`acs/ScaledSpace.cs:305-307`), and ScaledSpace re-centres
  on `originTarget` every `LateUpdate` (`:166-190`), so the vessel-to-ProxyStar ray is near the scaled origin. Kerbol's
  scaled position is ~1.7e9 units away (float spacing ~128 units ≈ 770 km), which only matters if Kerbol is `sunBody`.

---

## 2. `PhysicsGlobals` luminosity constants

| Member | Declaration | Writable | Notes |
|---|---|---|---|
| `solarLuminosity` (W) | private instance, `[SerializeField]`, `acs/PhysicsGlobals.cs:173` | no public setter; `SolarLuminosity` is get-only (`:926`) | recomputed by `CalculateValues()` |
| `solarLuminosityAtHome` (W/m², default 1360) | `:176`; property `:928-938` | yes, plain setter; does **not** recompute `solarLuminosity` | also loaded from `Physics.cfg` (`:3517-3529`) |
| `solarInsolationAtHome` (0.15) | `:179`; property `:940-950` | yes | only for atmospheric attenuation (`acs/CelestialBody.cs:711-712`) |
| `radiationFactor` (1.0) | `:224`; property `:1110-1120` | yes | multiplies **both** absorption and emission (`acs/FlightIntegrator.cs:5606`, `:3405`, `:3450`) |
| `spaceTemperature` (4 K) | `:170`; property `:914-924` | yes | background radiation |
| `Instance` | static `instance` `:126`; getter `:732-754` (falls back to `FindObjectOfType`) | — | |

`CalculateValues()` (`:2861-2938`, **public**):
- returns at once if `!FlightGlobals.ready` (`:2863`);
- `home = FlightGlobals.GetHomeBody()` (`:2878`), `sun = Planetarium.fetch.Sun` or `Bodies[0]` (`:2891`, `:2895`);
- climbs from home until `referenceBody == sun` (`:2910-2936`);
- `solarLuminosity = SMA² · 4π · solarLuminosityAtHome` with the **live** `orbit.semiMajorAxis` (`:2937`).

Callers: `PhysicsGlobals.OnFlightGlobalsReady` (`:3117-3120`), subscribed in `Start()` (`:3006`), removed in `OnDestroy`
(`:3041`); and the debug toolbar after its luminosity sliders (`acs/DebugToolbar.cs:2291-2315`).
`OnFlightGlobalsReady.Fire(true)` comes from `FlightGlobals.FixedUpdate` when it sets `ready = true`
(`acs/FlightGlobals.cs:2040-2041`), i.e. once per flight-capable scene load.

Event-order gotcha: `EventData<T>.Fire` copies the handler list and iterates it **from the end** (`acs/EventData.cs:199-203`).
PhysicsGlobals subscribes early (in its `Start`), so a mod handler added later runs **before** stock `CalculateValues`
and is then overwritten. Re-applying luminosity from an `OnFlightGlobalsReady` handler does not work; use a postfix on
`CalculateValues` instead.

Other users of the constants: `FinePrint.Utilities.CelestialUtilities.GetMinimumOrbitalDistance` uses
`SolarLuminosityAtHome` and the `Bodies[0]` chain, special-cased only for `body == Planetarium.fetch.Sun`
(`acs/FinePrint.Utilities/CelestialUtilities.cs:571-634`; contract heat margins, low priority).

---

## 3. Body flux and albedo (planet IR and reflected light)

`CelestialBody.GetAtmoThermalStats(getBodyFlux, sunBody, sunVector, sunDot, upAxis, altitude, out offset, out emissive, out albedo)`
(public virtual, `acs/CelestialBody.cs:1917-2205`):

- Returns zeros if `sunBody == this` (`:1922`), so a vessel orbiting the star itself gets no "planet" flux.
- Uses the **star passed in**, not the vessel's flux: star-to-planet distance from scaled positions,
  `num11 = SolarLuminosity / (4π · |star − planet|²)` (`:1937`, `:2036-2037`).
- Atmospheric bodies: `bodyTemperature = GetTemperature(0) + offset` (`:2152-2153`); day/night extremes from the
  latitude/axial curves (`:2154-2157`).
- Vacuum bodies: radiative equilibrium from `num11`, `albedo`, `emissivity`, `SpaceTemperature`, `solarDayLength` and
  `coreTemperatureOffset` (`:2161-2180`).
- `bodyEmissiveFlux = σ · emissivity · T⁴ · (R/(R+h))²` (`:2183-2200`);
  `bodyAlbedoFlux = num11 · 0.5 · (sunDot + 1) · albedo · (R/(R+h))²` (`:2201`).
- Side effect: writes the public per-body field `bodyTemperature` (`:183`, `:2153`, `:2180`), read by
  `ModuleScienceExperiment` (`acs/ModuleScienceExperiment.cs:1451`, `:1500`).
- Per-planet inputs the generator must set: `albedo` (`:173`, default 0.35), `emissivity` (`:175`, 0.65),
  `coreTemperatureOffset` (`:177`).

`solarDayLength` (`:223`) is recomputed every `CBUpdate()` (`:909`; called per frame through
`Planetarium.UpdateCBsRecursive`, `acs/Planetarium.cs:446-448`) against **`Planetarium.fetch.Sun`** (`:1052`, loop `:1058-1083`,
result `:1085-1116`). For a foreign planet it climbs to the ProxyStar and uses the ProxyStar's ~5,800-year orbit around
Kerbol, so `solarDayLength` ≈ sidereal day, and tidally locked planets lose their "infinite day". This feeds only the
vacuum-body temperature (`:2170`) and `AeroGUI` (`acs/AeroGUI.cs:737`).

---

## 4. Radiators

- `ModuleDeployableRadiator` (`acs/ModuleDeployableRadiator.cs:1-71`) overrides only `OnLoad` (strings),
  `OnInventoryModeDisable` and `GetModuleDisplayName`. All tracking comes from `ModuleDeployablePart`:
  - `TrackingMode { SUN, HOME, CURRENT, VESSEL, NONE }` (`acs/ModuleDeployablePart.cs:18-25`), `isTracking = true` default
    (`:57`), `trackingMode` (`:125`, default SUN), `trackingBody` (`:154`).
  - `OnStart` (`:1222`) sets `trackingBody = Planetarium.fetch.Sun` for SUN (`:1382-1398`), then
    `GetTrackingBodyTransforms()` (`:1402`, body `:3313-3340`). Legacy `sunTracking = true` maps to SUN (`:1696-1709`).
  - `CalculateTracking()` (`:3137-3190`) only rotates the pivot toward `trackingTransformLocal` and sets an LOS status
    string. Stock folding radiators have `pivotName = Pivot`, `trackingSpeed = 0.1`, `sunAlignmentOffset = 0`
    (`Almost-Stock/GameData/Squad/Parts/Thermal/FoldingRadiators/foldingRad*.cfg:43-51`).
- `ModuleActiveRadiator` (`acs/ModuleActiveRadiator.cs`) has no sun, flux or tracking reference. Its only environmental
  input is `part.temperature > vessel.externalTemperature` (`:561`); heat moves between parts
  (`acs/Radiators/RadiatorUtilities.cs:23-24`, `acs/ModuleActiveRadiator.cs:708-709`).
- Conclusion: radiator tracking is **cosmetic** (the panel turns toward Kerbol). Radiator performance follows the normal
  FI part heating (`solarFlux`, `sunVector`, emissivity), which is correct once `sunBody`/luminosity are correct.
  Re-pointing `trackingBody` is for looks, plus it is required for solar-panel LOS (another agent's area).

---

## 5. Atmosphere temperature

Fields (`acs/CelestialBody.cs`): `atmosphereTemperatureSeaLevel` (`:123`), `atmosphereTemperatureLapseRate` (`:131`),
`atmosphereUseTemperatureCurve` (`:135`), `atmosphereTemperatureCurveIsNormalized` (`:137`), `atmosphereTemperatureCurve`
(`:139`), `latitudeTemperatureBiasCurve` (`:141`), `latitudeTemperatureSunMultCurve` (`:146`), `axialTemperatureSunMultCurve`
(`:151`), `axialTemperatureSunBiasCurve` (`:156`), `atmosphereTemperatureSunMultCurve` (`:161`), `maxAxialDot` (`:166`),
`eccentricityTemperatureBiasCurve` (`:168`).

Computation for a loaded vessel:
1. `GetTemperature(alt)`: 0 above the atmosphere; else the (optionally normalized) temperature curve or linear lapse
   (`:563-608`).
2. Offset (`GetAtmoThermalStats`, `:1938-2121`): sub-solar geometry from **`sunVector`** and the body's spin axis
   (`:1938-2034`); diurnal factor `num14` from `sunVector` rotated 45° (`:2038-2085`); latitude `num15` (`:2098-2099`);
   season `time` = true anomaly of `GetBodyReferencing(this, sunBody)` (`:2100-2101`);
   `offset = latBias(lat) + latSunMult(lat)·diurnal + axialSunBias(season)·axialSunMult(lat)` (`:2102`)
   `+ eccentricityBias((r − Pe)/(Ap − Pe))` if that orbit is eccentric (`:2104-2121`).
3. Full temperature: `GetTemperature(alt) + atmosphereTemperatureSunMultCurve(alt) · offset` (`:2234-2237`), called from
   `acs/FlightIntegrator.cs:1992`.

So air temperature reads the **sun's direction** and the **sun-orbiting ancestor's orbit**, but not flux or luminosity.
Correct `sunBody` matters for it; luminosity does not.

Unloaded path: `Vessel.SetStaticPressureAndExternalTemp` (`acs/Vessel.cs:3365-3388`, called from `Awake` `:3259` and
`Start` `:3435`) uses `GetFullTemperature(Vector3d)` (`acs/CelestialBody.cs:2239-2247`), which hard-codes
`Planetarium.fetch.Sun` (`:2242`, `:2245`), passes an un-normalized vector, and returns **only the offset**. Stock quirk;
informational only.

Runtime changes:
- `FloatCurve.Evaluate` reads the underlying `AnimationCurve` directly with no cache (`acs/FloatCurve.cs:88-91`), and every
  curve above is evaluated on each call. Replacing or reloading the latitude/axial/sun-mult/eccentricity curves takes
  effect on the next frame **without a reload**.
- Derived values are cached in `SetupConstants()` (`acs/CelestialBody.cs:431-496`), called only from `Start()` (`:803`):
  lapse rate, gas-mass lapse rate, `radiusAtmoFactor` (`:448-450`), `atmDensityASL`/`atmPressureASL` (`:451-452`),
  `inverseRotThresholdAltitude` clamp (`:453-475`), density/area (`:479-481`), `maxAxialDot` (`:493`),
  `minOrbitalDistance` (`:495`). `SetupConstants()` is **public**: call it after changing `atmosphereDepth`, sea-level
  temperature or pressure, the temperature or pressure curves, radius, mass or inclination.

---

## 6. What MFI 1.2.10.0 and KSPCF 1.38.1 touch (metadata names only)

| Stock member | MFI 1.2.10.0 | KSPCF 1.38.1 |
|---|---|---|
| `FlightIntegrator.Setup` | not overridden or named | not named |
| `OnStart` | overridden | — |
| `FixedUpdate` | overridden | — |
| `Update` | not overridden | `FlightIntegrator_Update_Prefix` (probably the PartStartStability gating, CHANGELOG 1.10.0) |
| `ThermoPrecalculate` | not named | not named |
| `CalculateSunBodyFlux` | overridden as a dispatcher: `RegisterCalculateSunBodyFluxPre/Override/Post`, `BaseFICalculateSunBodyFlux`; override slot returns `bool` with the message "CalculateSunBodyFlux already has an override" (one owner) | not named |
| `CalculateBackgroundRadiationTemperature`, `CalculateConstantsVacuum/Atmosphere`, `CalculateAnalyticTemperature`, `UpdateThermodynamics`, `UpdateOcclusion`, `UpdateRadiation`, `GetSunArea`, `GetBodyArea` | override slots | — |
| `PrecalcRadiation`, `GetSunArea`, `GetBodyArea`, `UpdateOcclusionSolar/Body/Convection`, `Integrate`, `UpdateAerodynamics`, `UpdateMassStats`; `VesselPrecalculate.CalculatePhysicsStats` | — | `*_Override` (FlightIntegratorPerf); `OnDestroy` postfix |
| `sunLayerMask` (static) | `SunLayerMask` get/set and the string `sunLayerMask` (wrapper, inferred) | — |
| `FlightIntegrator.sunBody`, `PhysicsGlobals.SolarLuminosity*`, `CelestialBody.GetAtmoThermalStats`, `PhysicsGlobals.CalculateValues`, `CelestialBody.CBUpdate` | not named | not referenced (KSPCF member refs include FI `solarFlux`, `sunVector`, `bodyAlbedoFlux`, `bodyEmissiveFlux`, `backgroundRadiationTemp*`, `cacheRadiationFactor`, i.e. it only consumes outputs) |
| Panels/radiators | — | `ModuleDeployableSolarPanel_CalculateTrackingLOS_Prefix` (OptimizedModuleRaycasts, caches scaled raycasts), `ModuleDeployableSolarPanel_OnStart_Transpiler`, `ModuleDeployablePart_startFSM_Transpiler`, `ModuleActiveRadiator_IsSibling_Override` |

So every hook point recommended below sits upstream of both mods and does not compete with them.

---

## 7. Recommended M2 hooks

Definition: `LocalStar(body)` = ProxyStar if the ProxyStar is in `body`'s `referenceBody` chain (or is `body`), else
`Planetarium.fetch.Sun`. This is always an ancestor-or-self of the main body, which avoids the NRE in §1.5.

| # | Hook | Kind | Purpose | Risk |
|---|---|---|---|---|
| H1 | `FlightIntegrator.Setup()` (`acs/FlightIntegrator.cs:235`) | Harmony postfix: `FlightIntegrator.sunBody = LocalStar(__instance.Vessel.mainBody)`, falling back to the active vessel's when `Vessel` is null | undo the reset to Kerbol on every `Setup` (including the repeated failed calls during load) | low; static field, main thread |
| H2 | `FlightIntegrator.ThermoPrecalculate()` (`:1527`) | Harmony prefix: same assignment per vessel | guarantees the right star per call, before MFI's dispatcher or any MFI override owner; makes mixed-system loaded vessels impossible to break | very low cost (2–3 `referenceBody` hops per vessel per frame). `vessel.distanceToSun` (`:1336`) runs in `FixedUpdate` before this, so H1 is still needed |
| H3 | `PhysicsGlobals.CalculateValues()` (`acs/PhysicsGlobals.cs:2861`) | Harmony postfix with `ref double ___solarLuminosity`: when the active star is the ProxyStar, set it to the star's KSP-scale luminosity (`KspStarSpec.LuminosityW`), floored at 1e-13 W; otherwise leave the stock value | luminosity per star; survives the stock recompute on every `OnFlightGlobalsReady` | the postfix runs even on the early-return path (`!FlightGlobals.ready`). Trigger it on switch with `PhysicsGlobals.Instance.CalculateValues()` (public). No `FieldInfo` or Publicizer needed |
| H4 | `SolarLuminosityAtHome`, `SolarInsolationAtHome`, `RadiationFactor` | **leave at stock** | `SolarLuminosityAtHome` is the panel normalizer (`acs/ModuleDeployableSolarPanel.cs:789`); the other two are star-independent | changing `SolarLuminosityAtHome` per star makes stock panel output ignore luminosity |
| H5 | `ModuleDeployablePart.OnStart` (`acs/ModuleDeployablePart.cs:1222`) postfix, plus a loop over loaded vessels on switch | field write `trackingBody = LocalStar(vessel.mainBody)` when `trackingMode == SUN`, then `GetTrackingBodyTransforms()` | radiators and panels face the ProxyStar; panel LOS uses it | KSPCF caches panel scaled raycasts (OptimizedModuleRaycasts); test that re-targeting invalidates the cache |
| H6 | Generator to `CelestialBody` fields | field writes for all §5 curves plus `albedo`, `emissivity`, `coreTemperatureOffset`; then `SetupConstants()` if base atmosphere, radius or mass changed | "local-star atmosphere thermal stats" | none for curve changes; `SetupConstants` also re-clamps `inverseRotThresholdAltitude` |
| H7 (optional) | `CelestialBody.CBUpdate()` (`acs/CelestialBody.cs:909`) | Harmony postfix for pool bodies: recompute `solarDayLength` against the ProxyStar | correct vacuum-body IR and tidally locked planets | per-body per-frame cost; low priority |
| H8 (later, binaries) | MFI `RegisterCalculateSunBodyFluxPost` (present in 1.2.10.0) or a Harmony postfix on `CalculateSunBodyFlux` | add secondary-star flux to `fi.solarFlux` only | P3+ | as research 06 §3.2 |

No `GameEvents.OnFlightGlobalsReady` handler for luminosity (see §2 event order). Switch triggers: SOI change of the
active vessel (`GameEvents.onVesselSOIChanged`), vessel change, flight scene ready, and the interstellar hand-off.
Each trigger sets `FlightIntegrator.sunBody`, calls `PhysicsGlobals.Instance.CalculateValues()`, and re-points tracking.

Remaining Kerbol-based stock paths in a foreign system (all minor): `solarDayLength` (H7), unloaded-vessel temperature
(`acs/CelestialBody.cs:2242`), `AeroGUI` debug, FinePrint `minOrbitalDistance`.

### Risks

1. NRE at `acs/CelestialBody.cs:2101` if `sunBody` is ever set to the ProxyStar for a vessel whose atmospheric main body
   (Kerbin, or Kerbol if it has an atmosphere) is outside the ProxyStar's subtree. H1 and H2 with `LocalStar` prevent it.
   Never set `sunBody` globally from UI or map state.
2. NRE at `acs/FlightIntegrator.cs:1878` from any layer-10 collider without a `ScaledMovement`. Keep impostors and hidden
   slots collider-free on layer 10, or give them a `ScaledMovement`.
3. Zero flux if the ProxyStar's scaled collider carries a stale `ScaledMovement` (first component ≠ ProxyStar).
4. In Kerbol's SOI (interstellar cruise) `sunBody` is Kerbol, so Kerbol flux at 1e13 m is about
   1360 · (1.36e10/1e13)² ≈ 2.5e-3 W/m². "None from Kerbol" holds exactly only inside the ProxyStar SOI.
5. Mods that cache `SolarLuminosity` or `SolarLuminosityAtHome` once (Kerbalism per research 06) will not follow H3.
6. `CelestialBody.bodyTemperature` is a shared per-body field written as a side effect; the last vessel processed wins.
7. MFI or KSPCF versions other than those checked may differ; detect the MFI hooks by reflection.

### Tests to run in game

- Vessel near the ProxyStar: `fi.solarFlux` ≈ `L/(4πd²)`, `vessel.directSunlight` toggles behind a planet,
  `FlightIntegrator.sunBody` is the ProxyStar after load, after a quickload and after an EVA (new vessel `Setup`).
- Kerbin vessel after returning home: `sunBody` is Kerbol, `PhysicsGlobals.SolarLuminosity` ≈ 3.16e24 W.
- The ProxyStar's scaled body has one `ScaledMovement` (bound to `PGSlot00`) and a collider on layer 10.
- Stock panel EC at a planet with 1360 W/m² around stars of L = 0.01 and L = 10 (must be equal).
- Curve swap on a foreign atmospheric planet: `vessel.atmosphericTemperature` changes next frame without a reload.

---

## 8. Research 06 UNVERIFIED items in this area

| 06 item | Status | Evidence |
|---|---|---|
| §1.2/§7.8 default of MFI `SunLayerMask` | **Partly confirmed.** Stock value is `1 << LayerMask.NameToLayer("Scaled Scenery")`, re-set in every FI `OnStart`; MFI's property presumably wraps that static (inferred from names) | `acs/FlightIntegrator.cs:167`, `:689`; MFI DLL strings `get_SunLayerMask`, `sunLayerMask` |
| §1.3/§4.1/§7.2 whether stock recomputes `solarLuminosity` from the live home SMA | **Confirmed.** `CalculateValues()` uses the live `orbit.semiMajorAxis` on every `OnFlightGlobalsReady`; not on a `SolarLuminosityAtHome` set | `acs/PhysicsGlobals.cs:2861-2938`, `:928-938`, `:3006`, `:3117-3120` |
| §1.4/§7.2 where `sunBody` is assigned, captured once at `Start`? | **Confirmed static; not captured once.** Re-assigned on every `Setup()`, before its early returns | `acs/FlightIntegrator.cs:81`, `:261-277`, `:691`, `:734`, `:1168`, `:1493` |
| §1.4/§4.18 older MFI may lack Pre/Post flux hooks | **Contradicted for 1.2.10.0:** `RegisterCalculateSunBodyFluxPre/Post` exist. Still check by reflection | MFI 1.2.10.0 method table |
| §1.4/§4.11/§7.7 stock caches derived from atmosphere curves; runtime change without reload | **Answered.** Temperature-offset curves: no cache, live. Base atmosphere: cached in `SetupConstants()` at `Start`, re-callable (public) | `acs/FloatCurve.cs:88-91`; `acs/CelestialBody.cs:431-496`, `:803` |
| TL;DR/§1.4/§1.5 "atmosphere temperature comes from curves, not flux" | **Confirmed with a correction:** it ignores luminosity but depends on the sun's direction and on the orbit of the ancestor that orbits `sunBody`. Vacuum-body temperature and planet IR/albedo **do** depend on `SolarLuminosity` | `acs/CelestialBody.cs:1938-2121`, `:2036-2037`, `:2161-2201` |
| TL;DR/§1.3/§3.1.4/§5.4 set `SolarLuminosityAtHome = (L/L☉)·1360` and pin `SolarInsolationAtHome`, `RadiationFactor` | **Contradicted.** Stock panels divide by `SolarLuminosityAtHome`; `RadiationFactor` also scales emission; insolation is star-independent | `acs/ModuleDeployableSolarPanel.cs:789`; `acs/FlightIntegrator.cs:5606`, `:3450`; `acs/CelestialBody.cs:711-712` |
| §1.3 "write private `solarLuminosity` with d_ref" | **Confirmed formula** `SMA²·4π·SolarLuminosityAtHome`; stock d_ref is the live home SMA (Kerbin's, which this mod never moves). No `HomeBodySMA` in stock | `acs/PhysicsGlobals.cs:2937` |
| §1.4 KSPCF replaces `PrecalcRadiation`, `GetSunArea`, `GetBodyArea`, `UpdateOcclusion*`, `Integrate`, ... | **Confirmed** for KSPCF 1.38.1, plus an `Update` prefix and an `OnDestroy` postfix | KSPCF DLL strings |
| §1.5 `ModuleDeployablePart.TrackingMode` | **Confirmed** `SUN, HOME, CURRENT, VESSEL, NONE` | `acs/ModuleDeployablePart.cs:18-25` |
| §1.5/§7.1 default `trackingBody`; panel distance scaling; EC method name | **Confirmed:** `Planetarium.fetch.Sun` for SUN; `useCurve ? powerCurve(dist) : vessel.solarFlux/SolarLuminosityAtHome`; in `PostCalculateTracking` (details belong to the panel research) | `acs/ModuleDeployablePart.cs:1382-1402`; `acs/ModuleDeployableSolarPanel.cs:658`, `:773-792` |
| §3.1 caveat: stale values cached at `Start` after re-skinning | **Mostly answered for this area:** `sunBody` is re-read on every `Setup`, `solarLuminosity` on every `OnFlightGlobalsReady`; `SetupConstants` values are cached but re-callable | as above |
| §4.3 float-precision threshold for flux raycasts | **Still unknown in game.** Code side: ScaledSpace re-centres on `originTarget` each `LateUpdate`, so near-star rays are near the origin | `acs/ScaledSpace.cs:166-190`, `:305-307` |
| §4.17 stock background (unloaded) solar EC | **Not checked** (panel area). FI does not run for unloaded vessels (`ShouldBeActive = vessel.loaded`) | `acs/FlightIntegrator.cs:230-233` |
| Kerbol has an atmosphere (decides whether `sunBody = ProxyStar` in Kerbol's SOI throws) | **Unknown from code** (asset data); avoided by `LocalStar` | — |
