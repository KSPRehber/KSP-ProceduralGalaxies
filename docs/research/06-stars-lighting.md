# Multiple stars: lighting, heat, solar power

Research for KSP-ProceduralGalaxies (KSP 1.12.5, standalone, no Kopernicus). The mod uses a pool of placeholder bodies and switches the active star when the player enters a new system. This version merges the original report with a fact-check pass: refuted details are fixed, and anything not backed by a source is marked **UNVERIFIED**.

## TL;DR

- **Make pool slot 0 (`flightGlobalsIndex == 0`) the primary star of the current system, always.** Then `Planetarium.fetch.Sun`, `Sun.Instance.sun`, `FlightGlobals.Bodies[0]` and `FlightGlobals.sunBody` stay correct for stock code and for about ten single-sun mods (EVE, DistantObject, TUFX, Trajectories, MechJeb, Principia, RealAntennas, SCANsat, ContractConfigurator) without patching them. Change slot 0 only at the interstellar hand-off, ideally behind a scene reload.
- **Several `Sun` members are non-public.** These include the local light field `Sun.lgt`, plus `scaledSunLight`, `mainBody`, `fadeStartAtAlt` and `fadeEndAtAlt`. Reach them with Krafs.Publicizer or a cached `FieldInfo` looked up by exact name. Do not copy Kopernicus's "last field of type Light" trick.
- **Pin the physics constants.** Set `PhysicsGlobals.SolarLuminosityAtHome` (flux at the reference distance, W/m²), `SolarInsolationAtHome` and `RadiationFactor`, and write the private `PhysicsGlobals.solarLuminosity = 4π·d_ref²·SolarLuminosityAtHome` with the constant d_ref = 13,599,840,256 m. Re-apply on every switch and every scene load. Never write 0; Kopernicus uses `1e-13` for dark stars.
- **Flux from secondary stars: the MFI override slot has one owner.** A Harmony postfix on `FlightIntegrator.CalculateSunBodyFlux` does not run when some other MFI override replaces the base. Use MFI's `RegisterCalculateSunBodyFluxPost` when it is available (it exists in MFI v1.3.0.0) and fall back to the Harmony postfix. Add flux only into `fi.solarFlux`. Parts are heated from a single `fi.sunVector`, and KSPCF owns the radiation methods.
- **Solar panels need their own PartModule for more than one star,** following the pattern of `KopernicusSolarPanel`. Key the tracked star by a galaxy-stable ID, not by `flightGlobalsIndex`. Kopernicus's ModuleManager gate (a star count fixed at load) does not suit runtime-generated stars, so add the module always and make it do nothing when there is one star. Step aside when Kerbalism or RealismOverhaul is installed, as Kopernicus does.
- **Stellar flux does not change atmosphere temperature.** It comes from curves: `atmosphereTemperatureSunMultCurve` and related fields. The generator must write those curves for each planet.
- **Shader properties need a leading underscore**: `_EmitColor0`, `_RimColor` and so on. `SharedSunShaderController` writes to `sharedMaterial`, so give each pooled star its own material instance.
- **Compatibility:** refuse to load alongside Kopernicus. Parallax-Continued hard-references `Kopernicus.dll`, so treat it as incompatible. Kerbalism caches its sun list once at startup. Scatterer and Singularity resolve objects by name at scene start.
- **Biggest unknowns:** stock `ModuleDeployableSolarPanel` distance scaling, where `FlightIntegrator.sunBody` is assigned, and whether a re-skinned slot 0 leaves stale references cached at `Start` unless the scene reloads. Settle these by decompiling `Assembly-CSharp.dll` with ILSpy.

---

## 0. Sources and confidence

- **KSP API docs.** These pages return HTTP 404 today: `kerbalspaceprogram.com/ksp/api/class_sun.html`, `class_module_deployable_solar_panel.html`, `class_physics_globals.html` and `class_module_deployable_part.html`. A local mirror (`/tmp/claude-0/research-clones/kspapi/class_sun.html`) holds only a saved 404 page. The KSP wiki blocks bots ("Anubis"), and the forum returns 403 to fetches.
- **How stock names are verified.** Every stock API name below comes from mod source code that compiles against KSP 1.12. Names that no source backs up are marked **UNVERIFIED**.
- **Repos read** (clones under `/tmp/claude-0/research-clones/`):
  - Kopernicus: `kop/`, github.com/Kopernicus/Kopernicus, commit 99c7af2 (2026-11-28)
  - ModularFlightIntegrator: `mfi/`, github.com/sarbian/ModularFlightIntegrator, tag v1.3.0.0, commit 75a151e
  - Scatterer: `scatterer/`, github.com/LGhassen/Scatterer, commit c2d0b0f
  - KSPCommunityFixes: `kspcf/` and `KSPModdingLibs_KSPCommunityFixes/`
  - Kerbalism: `Kerbalism/`
  - EVE: `LGhassen_EVE/`
  - Parallax: `Gameslinx_Parallax-Continued/`
  - Singularity: `singularity/`, github.com/LGhassen/Singularity
  - Kcalbeloh: `Kcalbeloh/`, github.com/jcyuan06/Kcalbeloh-System
  - Also MechJeb2, Principia, RealAntennas, SCANsat, DistantObject (`MOARdV_DistantObject`), TUFX, Trajectories, ContractConfigurator and KSPIE.
- **Galaxies Unbound** (`GU/`, github.com/D1a2n3n4y/Galaxies-Unbound-A-Stellar-Odyssey) contains only a README. It is a set of Kopernicus configs with a "HOMESWITCH" mode and has no plugin code.
- **Starlight.** The only find was a 2016 forum mention of NullReferenceExceptions. No usable source was found.

---

## 1. Where KSP 1.12.5 assumes a single sun

### 1.1 The `Sun` singleton (`Sun : MonoBehaviour`)

From `KopernicusStar : Sun` (`kop/src/Kopernicus/Components/KopernicusStar.cs`) and the Publicizer list in `kop/src/Kopernicus/Kopernicus.csproj:146-154`:

- **`Sun.Instance`.** Static and writable. Kopernicus assigns it exactly once, `Sun.Instance = star;`, in `RuntimeUtility.ApplyStarPatchSun()` (`RuntimeUtility/RuntimeUtility.cs:358`), and never re-points it afterwards.
- **Accessible members:**
  - `sun` (`CelestialBody`) and `target` (`Transform`)
  - `sunDirection` and `sunRotation`
  - `sunRotationPrecision`, `sunRotationPrecisionMapView` and `sunRotationPrecisionDefault` (rotation is rounded to these)
  - `useLocalSpaceSunLight` and `sunFlare`
  - `shadowBiasFlight`, `shadowBiasSpaceCentre`, `fadeStart`, `fadeEnd` and `localTime`
- **Non-public members** that Kopernicus publicizes with Krafs.Publicizer:
  - `Sun.lgt`: the local-space `Light`
  - `Sun.scaledSunLight`
  - `Sun.mainBody`
  - `Sun.targetAltitude`, `Sun.dayNightRatio`, `Sun.horizonAngle`, `Sun.horizonScalar`, `Sun.fadeStartAtAlt` and `Sun.fadeEndAtAlt`

  A standalone mod needs Publicizer (Kopernicus uses `Krafs.Publicizer` 2.3.2, csproj line 77) or a cached `FieldInfo` looked up by exact name. Kopernicus also has an older reflection path, `GetFields(NonPublic|Instance).Last(f => f.FieldType == typeof(Light))`, with the comment "Gah" (`KopernicusStar.cs:290-292`). It is fragile; look the field up by the name `lgt` instead.
- **Virtual methods:** `Awake()`, `Start()` and `GetLocalTimeAtPosition(Vector3d wPos, CelestialBody cb)`. The last gives the day fraction used for the terminator.
- **Scaled-space light.** Kopernicus creates "Scaledspace SunLight <body>" with `cullingMask = 1 << 10` and sets `sunFlare.enabled = false`, so that its own `SunFlare` subclass drives the flare (`KopernicusStar.cs:329,339,347`).

Other single-sun objects:

- **`SunFlare.Instance`**, with members `sun`, `target`, `sunDirection`, `AU`, `brightnessCurve`, `brightnessMultiplier`, `sunFlare` (a Unity `LensFlare`: `.flare`, `.color`, `.brightness`, `.fadeSpeed`) and `SunlightEnabled(bool)` (`Components/KopernicusSunFlare.cs`). `ApplyStarPatchSun` renames the stock SunFlare GameObject to the star's name.
- **`IVASun`**, with member `sunT`. Kopernicus instantiates one per star from `Resources.FindObjectsOfTypeAll<IVASun>().Last()` (`KopernicusStar.cs:415`).
- **`DynamicAmbientLight.vacuumAmbientColor`** (`LightShifter.ApplyAmbient`).
- **Skybox:** `GalaxyCubeControl.Instance.sunRef` and `SkySphereControl.sunRef` (`RuntimeUtility/StarLightSwitcher.cs`, `SetAsActive`).
- **KSC lighting:** `TimeOfDayAnimation.target` and `.emissivesCurve` (`RuntimeUtility.PatchTimeOfDayAnimation`).
- **Per-body light references** (`RuntimeUtility.PatchStarReferences`, `AtmosphereLightPatch`):
  - `AtmosphereFromGround.sunLight` (`body.afg`), with `lightDot` and `dawnFactor`
  - `MaterialSetDirection.target` on scaled bodies
  - `PQSMod_MaterialSetDirection` on the PQS
- **Star appearance:**
  - `SunShaderController`, with `curve0..3`, `frequency0..3`, `speedFactor` and `usePlanetariumTime`.
  - `SunCoronas`.
  - The shader `"Emissive Multi Ramp Sunspots"`. Its properties, all with a leading underscore (`Components/MaterialWrapper/EmissiveMultiRampSunspots.cs:18-62`): `_RampMap`, `_NoiseMap`, `_Offset0..3`, `_EmitColor0`, `_EmitColor1`, `_SunspotTex`, `_SunspotPower`, `_SunspotColor`, `_RimColor`, `_RimPower` and `_RimBlend`. `SetColor("EmitColor0")` without the underscore silently does nothing.
  - `SharedSunShaderController` writes to `sharedMaterial` (`Components/SharedSunShaderController.cs:32,83-101`).
  - Kopernicus treats a body as a star when its scaled body has a `SunShaderController`.

### 1.2 Unity light objects in a stock scene

Scatterer's `FindSunlights()` (`scatterer/scatterer/Scatterer.cs:564-581`) finds these by GameObject name:

- `"SunLight"`: the local light, which casts shadows.
- `"Scaledspace SunLight"`: the scaled-space light, on layer 10.
- `"PlanetLight"` or `"Directional light"`: the main-menu light.

Kopernicus names an extra star's light `body.name` and its scaled light `"Scaledspace SunLight " + name`. Scatterer's `ProlandManager.findLight` matches the exact `mainSunCelestialBody` string, and `findScaledLight` matches `"Scaledspace SunLight " + name`. When nothing matches, Scatterer logs an error and falls back to the main sunlight (`Effects/Proland/ProlandManager.cs:64-135`).

Layer 10 is "Scaled Scenery". Kerbalism builds its mask with `1 << LayerMask.NameToLayer("Scaled Scenery")` (`Kerbalism/src/Kerbalism/Sim.cs:79`). MFI exposes a settable static `ModularFlightIntegrator.SunLayerMask` (`mfi/ModularFlightIntegrator.cs:89`). Its default value was not checked (**UNVERIFIED**).

### 1.3 Global physics constants (`PhysicsGlobals`)

- **`SolarLuminosityAtHome`** (static, settable). This is the flux in W/m² at the home distance. Kopernicus's `luminosity` config key (`[ParserTarget("luminosity")]`, `Configuration/LightShifterLoader.cs:189`) is written straight into it (`Components/LightShifter.cs:142-144`). The stock value is 1360.
- **`SolarInsolationAtHome`** and **`RadiationFactor`**.
- **`SolarLuminosity`**, a read-only total backed by the private instance field **`PhysicsGlobals.Instance.solarLuminosity`**. Kopernicus writes that field in two places:
  - `LightShifter.ApplyPhysics`, by reflection: `GetField("solarLuminosity", NonPublic|Instance)` (`LightShifter.cs:153-154`).
  - `KopernicusStar.CalculatePhysics`, directly, through Publicizer (`Kopernicus.csproj:127`; `KopernicusStar.cs:615-624`). The comment there reads "NEVER REMOVE THIS AGAIN!…".
- **The formula is `solarLuminosity = HomeBodySMA² · 4π · SolarLuminosityAtHome`.** `HomeBodySMA` is a static value computed **once** in `RuntimeUtility.CalculateHomeBodySMA` (`RuntimeUtility.cs:408-420`). `LightShifter` likewise caches `SolarIntensityAtHomeMultiplier = SMA²·4π` and computes it only while the cache is 0 (`LightShifter.cs:116-155`). So Kopernicus re-applies a cached value every flux call; it does not re-read the live SMA. Whether **stock** recomputes `solarLuminosity` from the live home body SMA is **UNVERIFIED**.
- **`SpaceTemperature`** is used in `KopernicusHeatManager.RadiationTemperature`.

### 1.4 Heating and solar flux (`FlightIntegrator`)

- **`FlightIntegrator.sunBody`** is static: one sun per process. Kopernicus filters on it, and KSPIE reads `FlightIntegrator.sunBody.scaledBody.transform.position`. Where stock assigns it, and whether it is captured once at `Start`, is **UNVERIFIED**; no clone shows it.
- **`protected virtual void CalculateSunBodyFlux()`** is overridden by MFI (`mfi/ModularFlightIntegrator.cs:574`). Its outputs:
  - `fi.solarFlux`, `fi.Vessel.directSunlight` and `fi.sunVector`
  - `fi.bodyEmissiveFlux`, `fi.bodyAlbedoFlux` and `fi.atmosphereTemperatureOffset`, through `CelestialBody.GetAtmoThermalStats(bool, CelestialBody sun, Vector3d sunVector, double sunDot, Vector3d upAxis, double altitude, out ..., out ..., out ...)`
- **`ThermoPrecalculate()`** is the per-frame wrapper that calls it (MFI line 1510).
- **MFI hooks:**
  - `RegisterCalculateSunBodyFluxOverride`, `RegisterCalculateSunBodyFluxPre` and `RegisterCalculateSunBodyFluxPost`
  - `RegisterCalculateBackgroundRadiationTemperatureOverride`
  - `BaseFICalculateSunBodyFlux()`
  - `SunLayerMask`
- **The MFI override slot has one owner.** MFI calls `base.CalculateSunBodyFlux()` only when no override is registered (`mfi/ModularFlightIntegrator.cs:531-593`). The registry's `Register` returns `bool`, which suggests a single slot. The Pre and Post hooks exist in v1.3.0.0 (Nov 2026). Older MFI releases may not have them (**UNVERIFIED**), so check for them by reflection.
- **KSPCF replaces several `FlightIntegrator` methods.** `FlightIntegratorPerf` overrides (`PatchType.Override`, KSP 1.12.3 or later) `PrecalcRadiation`, `GetSunArea`, `GetBodyArea`, `UpdateOcclusionSolar`, `UpdateOcclusionBody`, `UpdateOcclusionConvection`, `Integrate`, `UpdateAerodynamics`, `UpdateMassStats` and `VesselPrecalculate.CalculatePhysicsStats`. The replacements use the single `fi.sunVector` and `ptd.sunFlux = absorbScalar·fi.solarFlux` (`KSPModdingLibs_KSPCommunityFixes/KSPCommunityFixes/Performance/FlightIntegratorPerf.cs:22-46,1137,1516-1563`). Each part is heated from one direction.
- **How `KopernicusStar.Flux()` computes flux** (`KopernicusStar.cs:568-606`):
  - It raycasts in scaled space using `ModularFlightIntegrator.SunLayerMask`, with length `Single.MaxValue`.
  - If the ray hits the star's own scaled body (identified via `GetComponent<ScaledMovement>().celestialBody`), d = `ScaledSpace.ScaleFactor · raycastHit.distance`.
  - If it hits nothing, d = `scale·ScaleFactor − star.Radius`.
  - Flux = `SolarLuminosity / (12.5663706143592 · d²)`.
- **Atmosphere temperatures come from curves, not flux.** The `CelestialBody` fields are `atmosphereTemperatureCurve`, `atmosphereTemperatureSunMultCurve`, `latitudeTemperatureBiasCurve`, `latitudeTemperatureSunMultCurve`, `axialTemperatureSunMultCurve`, `atmosphereTemperatureLapseRate` and `atmosphereTemperatureSeaLevel` (`kop/src/Kopernicus/Configuration/AtmosphereLoader.cs:166-250`). Whether stock caches anything derived from these curves, so that changing them at runtime without a reload is ignored, is **UNVERIFIED**.

### 1.5 Solar panels and radiators

**`ModuleDeployableSolarPanel`** members, from Kopernicus `StockPanel` (`KopernicusSolarPanel.cs:1113-1330`), Kerbalism `SolarPanelFixer.cs:1632-1880` and KSPIE `FNSolarPanelWasteHeatModule.cs`:

- **Tracking:** `trackingBody`, `trackingTransformLocal`, `trackingTransformScaled`, `GetTrackingBodyTransforms()`, `isTracking`, `trackingDotTransform`, `pivotName`, `secondaryTransformName` and `raycastOffset`.
- **Panel shape:** `panelType` (`FLAT`, `CYLINDRICAL` or `SPHERICAL`).
- **Output:** `chargeRate`, `flowRate`, `resHandler.outputResources[0].rate`, `resourceName`, `timeEfficCurve`, `sunAOA` and `deployState`.
- **`CalculateTrackingLOS(Vector3 trackingDirection, ref string blocker)`.** KSPCF already has a Harmony prefix on it, with signature `(__instance, Vector3 trackingDirection, ref string blocker, out bool __result)` (`kspcf/KSPCommunityFixes/Performance/OptimizedModuleRaycasts.cs:24,61`).
- **`ModuleDeployablePart.TrackingMode`** (`SUN, HOME, CURRENT, VESSEL, NONE`). This comes only from a search snippet of the now-404 API page: **UNVERIFIED** in source.
- **UNVERIFIED:** how stock scales output with distance (`powerCurve`/`useCurve`; neither name appears in the Kopernicus or Kerbalism panel code), the default `trackingBody` set in `OnStart`, and the exact name of the method that computes EC.

**`ModuleDeployableRadiator`** has `trackingBody`, `trackingTransformLocal`, `trackingTransformScaled` and `GetTrackingBodyTransforms()`. Kopernicus re-targets these in `SetAsActive`, but only when `FlightGlobals.ActiveVessel` exists, and only for `FlightGlobals.VesselsLoaded`.

### 1.6 Other stock code that assumes "the star"

- **`Planetarium.fetch.Sun` and `FlightGlobals.Bodies[0]`.** `Planetarium.FindRootBody(CelestialBody)` and `PSystemSetup.SetSpaceCentre` are patched in Kopernicus `Patches/MoonHomeWorld.cs`.
- **"Stock KSP assumes the home world orbits the star"** (Kopernicus comment, `MoonHomeWorld.cs:26`). Methods that read the home body's orbit, not re-checked line by line (**UNVERIFIED** individually):
  - `CometManager.GenerateHomeSpawnDistance`
  - `CometVessel.OnStart` and `UpdateVFXDimensions`
  - `CometSampleContract.Generate` and `GetSynopsys`
  - `SentinelScenario.SpawnComet`
  - `UIWarpToNextMorning.Setup` and `CalculateTimeToDaylightFromVessel`
- **Reversed orbit driver at the home body** (`Patches/BodyHierarchy.cs`). In stock, the sun moves around the home world.

### 1.7 Third-party mods

| Mod | Assumption | Evidence |
|---|---|---|
| DistantObject | `FlightGlobals.Bodies[0]` is the sun (14 lines) | `MOARdV_DistantObject/Source-Code/FlareDraw.cs` |
| TUFX scattering | `Bodies[0]` | `TUFX/Scattering/TUFXScatteringManager.cs:84,98` |
| Trajectories | `Bodies[0]` as sun vector | `KSPTrajectories/src/Plugin/Predictor/StockAeroUtil.cs:60` |
| ContractConfigurator | registers `Sun` as `Bodies[0]` | `ExpressionParser/Parsers/Classes/CelestialBodyParser.cs:95` |
| MechJeb, Principia, RealAntennas, SCANsat | `Planetarium.fetch.Sun` | e.g. `RealAntennas/src/RealAntennasProject/Physics.cs:130` |
| EVE | `Sun.Instance.sun` and `Sun.Instance.sunDirection` | `LGhassen_EVE/CelestialShadows/ShadowObject.cs:48`, `Terrain/TerrainPQS.cs:46` |
| Parallax-Continued | **Hard compile-time dependency on Kopernicus.** `GetStars()` references `Kopernicus.Components.KopernicusStar.Stars` directly, so without `Kopernicus.dll` the method fails to JIT and its `Sun.Instance` fallback never runs. Treat it as incompatible. | `Parallax.csproj:45-50`; `Scaled System/RaymarchedShadows.cs:134-142` |
| Scatterer | main sun per body chosen by name string; lights found by GameObject name; flares from `Scatterer_sunflare` nodes keyed by body name | `ProlandManager.cs:64-135`, `SunflareManager.cs` |
| Kerbalism | at init, finds components whose type name contains `"LightShifter"`, reads `solarLuminosity` by reflection, stores `flightGlobalsIndex`. With none present, falls back to `suns = [SunData(0, PhysicsGlobals.SolarLuminosityAtHome)]`, read once. | `Kerbalism/src/Kerbalism/Sim.cs:20-80` |
| Singularity | `ScaledSpace.Instance.transform.FindChild(name)` at scene start | `singularity/Singularity/Singularity/Singularity.cs:156-193` |

---

## 2. Prior art: how Kopernicus does multiple stars

1. **Star objects.**
   - `ApplyStarPatchSun()` adds a `KopernicusStar` to the stock Sun GameObject, copies the fields over, destroys the original and assigns `Sun.Instance`. It does the same for the flare (`KopernicusSunFlare`).
   - `ApplyStarPatches()` clones the Sun and flare GameObjects for every other body that has a `SunShaderController`, skipping `flightGlobalsIndex == 0` (`RuntimeUtility.cs:351-401`).
   - `KopernicusStar.Stars` is a static list. `UseMultiStarLogic` is true when it has more than one entry.
2. **Per-star settings: the `LightShifter` MonoBehaviour on the scaled body.**
   - Fields: `sunlightColor`, `sunlightIntensity`, `sunlightShadowStrength`, `scaledSunlightColor`, `ivaSunColor`, `ambientLightColor`, `sunLensFlareColor`, `givesOffLight`, `au`, `brightnessCurve`, `intensityCurve`, `scaledIntensityCurve`, `ivaIntensityCurve`, `solarInsolation`, `solarLuminosity`, `radiationFactor` and `sunFlare`.
   - Prefab defaults (`LightShifter.cs:63-97`): intensity 0.9, scaled intensity 0.9, shadow strength 0.7523364, IVA colour (1, 0.977, 0.896), IVA intensity 0.8099999, ambient grey 0.06, `au = 13599840256`, and a three-key `brightnessCurve`.
3. **Light updates.** Each star's `LateUpdate` sets the local, scaled and IVA light intensities from `intensityCurve`, `scaledIntensityCurve` and `ivaIntensityCurve`, each evaluated at `Vector3d.Distance(sun.position, ...)` (`KopernicusStar.cs:382-398`). All star lights stay on at once.
4. **Active star switching** (`StarLightSwitcher.cs:51-199`).
   - Runs every `Update`, but only when `UseMultiStarLogic` is true and only in the relevant scenes.
   - Picks the **nearest** star (by distance, not brightness) to the active vessel, the tracking-station camera or KSC. When the position is unknown it falls back to `HomeStar()`, the body with `flightGlobalsIndex == 0`.
   - Each `onLevelWasLoadedGUIReady` forces `HomeStar().SetAsActive()`.
   - `SetAsActive()` does the following:
     - sets `KopernicusStar.Current`
     - re-targets radiators
     - calls `ApplyAmbient()` and `ApplyPhysics()`
     - sets the skybox `sunRef`
     - fires `Events.OnRuntimeUtilitySwitchStar`
5. **Flux.**
   - `PatchFlightIntegrator` runs only in SPACECENTER and registers `RegisterCalculateSunBodyFluxOverride(KopernicusStar.SunBodyFlux)` and `RegisterCalculateBackgroundRadiationTemperatureOverride(KopernicusHeatManager.RadiationTemperature)` (`RuntimeUtility.cs:892-902`).
   - `SunBodyFlux` runs the base flux, then loops over `Stars.Where(s => s.sun != FlightIntegrator.sunBody)`. For each star it swaps `SolarLuminosityAtHome`, recomputes `solarLuminosity`, raycasts, sums into `solarFlux`, stores `KopernicusStar.SolarFlux[name]` and restores the original values (`KopernicusStar.cs:511-563`).
   - **Quirk:** the loop excludes `sunBody`, not `Current`. When `Current != sunBody`, one star is counted twice and another is skipped. Do not copy this.
   - Atmospheric thermal stats use `GetLocalStar(vessel.mainBody)`, found by walking up `referenceBody`.
6. **Solar panels.**
   - The MM patch `build/KSP19PLUS/GameData/Kopernicus/Config/SolarPanels.cfg` (pass `:LAST[KOP_MULTI_STAR]`, about line 101) carries `:NEEDS[!Kerbalism,!RealismOverhaul]`. It is gated on `#__kop_star_count[>1]`, a count of `Body:HAS[@Template[Sun]]` taken at MM time.
   - It adds `KopernicusSolarPanel`, which:
     - wraps the stock module, hides its UI and zeroes `resHandler.outputResources[0].rate`
     - sums EC over all stars, using `CalculateFluxAt(vessel) · 1360 / SolarLuminosityAtHome` (guarded by `!= 0` at line 561; a second division at line 591), cosine, occlusion, and temperature and airmass curves
     - tracks the brightest star or a user-chosen one
     - persists `trackedSunIndex` (an int, default 0, resolved as `FlightGlobals.Bodies[trackedSunIndex]`)
     - calls `SetTrackedBody`, which sets `trackingBody` and calls `GetTrackingBodyTransforms()` (`KopernicusSolarPanel.cs:63,177-179,285,1161-1178,1312-1315`)
7. **Brightest-star cache.** `GetBrightest(body)` uses `L/d²` (only stars with `givesOffLight && solarLuminosity > 0`). Results are cached in a private static `BrightestStarToCelestialDictionary` that is never cleared (`KopernicusStar.cs:54,116-148`), and they feed `afg.sunLight`, `MaterialSetDirection.target` and others.
8. **Event leak.** `Camera.onPreCull += lambda` is subscribed in `KopernicusStar.Awake()` (line 295) and never removed. `KopernicusSunFlare` does unsubscribe its own handler (`KopernicusSunFlare.cs:57`).

---

## 3. What a standalone mod must do

### 3.1 Recommended: the current primary star is always pool slot 0

Slot 0 is the root body: `Planetarium.fetch.Sun`, `Sun.Instance.sun` and `Bodies[0]`. Re-skin it on each system switch. Every hard-coded single-sun reference in §1.6–1.7 then stays correct without patches, and `FlightIntegrator.sunBody`, `afg.sunLight` and `MaterialSetDirection` keep pointing at the same objects.

**Caveat:** if stock caches values derived from slot 0 at `Start` (sunBody, radius-dependent values, PQS state), a switch without a scene reload may leave them stale (**UNVERIFIED**). Prefer doing the hand-off behind a scene reload.

Update on each switch, on the main thread, in one frame:

1. **Lights:**
   - `Sun.lgt` (colour, intensity, shadowStrength), by Publicizer, reflection on the name `lgt`, or the GameObject named `"SunLight"`
   - `Sun.scaledSunLight` (non-public)
   - the IVA light (`IVASun`)
   - an intensity-versus-distance driver: a FloatCurve, or clamped `1/d²`
2. **Flare:** `SunFlare.Instance.sunFlare.flare`, `.color`, `AU` and `brightnessCurve`.
3. **Ambient:** `DynamicAmbientLight.vacuumAmbientColor`.
4. **Physics:**
   - Set `SolarLuminosityAtHome`, `SolarInsolationAtHome` and `RadiationFactor`.
   - Write the private `solarLuminosity` with the fixed d_ref = 13,599,840,256 m.
   - Re-apply on `GameEvents.onLevelWasLoadedGUIReady`, once `FlightGlobals.ready` becomes true, and on every switch.
5. **Star appearance:**
   - scaled mesh scale
   - `_EmitColor0/1`, `_SunspotColor`, `_RimColor`, `_RampMap` and `_NoiseMap`
   - `SunShaderController.curve0..3`
   - `SunCoronas` colour and scale
   - a **separate material instance** per pooled star
6. **Skybox:** `GalaxyCubeControl.Instance.sunRef` and `SkySphereControl.sunRef` stay the same object. Rotate or replace the galaxy cubemap for the new viewpoint.
7. **Panels and radiators:** call `GetTrackingBodyTransforms()` again on loaded modules.
8. **Planet atmospheres:** generate the temperature curves from the stellar flux at each planet's SMA.

### 3.2 Binary or multiple stars inside one system

Secondary stars go in pool slots that orbit slot 0; patched conics have no barycentres. Avoid barycentre bodies without a `scaledBody`: Kerbalism notes that Kopernicus's "invisible barycenters" crash code that expects one.

| Need | Target | Status | Notes |
|---|---|---|---|
| Summed flux and heating | MFI `RegisterCalculateSunBodyFluxPost` (soft dependency, detected by reflection). Fallback: Harmony postfix on `FlightIntegrator.CalculateSunBodyFlux`. | Names verified (`mfi/ModularFlightIntegrator.cs:531-593`) | The postfix does **not** run if another mod's MFI override replaces the base without calling `BaseFICalculateSunBodyFlux()`. Add each secondary's `L/(4πd²)` (raycast on the scaled layer for occlusion) to `fi.solarFlux` and set `directSunlight \|= anyVisible`. Loop over "all stars except the one the base call already counted", not Kopernicus's `sunBody` filter. |
| Secondary star lights | new directional `Light` plus a scaled light (`cullingMask = 1<<10`) | Pattern verified (Kopernicus `Start()`) | No shadows on secondaries. Name them `"<body>"` and `"Scaledspace SunLight <body>"` for Scatterer. |
| Solar panel EC | a PartModule like `KopernicusSolarPanel` | Verified pattern | Add it always through MM and make it do nothing with one star. Kopernicus's load-time star-count gate does not suit runtime stars. Use `:NEEDS[!Kerbalism,!RealismOverhaul]`. The stock EC method name is **UNVERIFIED**. Do not Harmony-patch `CalculateTrackingLOS` with a prefix (KSPCF already has one). |
| Panel tracking | `trackingBody` followed by `GetTrackingBodyTransforms()` | Verified | Track the brightest star, with hysteresis. |
| Terminator and local time | `Sun.GetLocalTimeAtPosition` (virtual) | Verified | Keep on slot 0. |
| Planet lighting | one light drives `AtmosphereFromGround` and `MaterialSetDirection` | Verified | Planets are lit by the primary only. Accept this. |
| Background radiation temperature | `CalculateBackgroundRadiationTemperature(double)` | Verified (MFI line 639) | Optional. |

**Binary orbital mechanics (not covered by sources; design note).**

- When the secondary orbits slot 0, the primary stays fixed. That is fine when the mass ratio is large. For comparable masses it looks wrong, but there is no barycentre alternative in patched conics.
- **S-type planets** (orbiting one star): put each one inside the SOI of its own star. Planets around the secondary need the secondary's SOI (`a·(m/M)^0.4`, the standard Laplace SOI) to be well above their orbit radius.
- **P-type circumbinary planets** orbit slot 0 with an SMA several times the binary separation. The secondary's gravity on them is ignored.
- A generator rule such as "planet SMA < 0.3 · secondary SOI, or > 3 · binary SMA" is a reasonable heuristic (**UNVERIFIED**; derived from patched-conic reasoning, not from a source).

### 3.3 Not recommended: switching `Sun.Instance` between stars that exist at once

The single-sun mods would disagree with each other: EVE follows `Sun.Instance`, while DistantObject, TUFX and Trajectories follow `Bodies[0]`. Kopernicus itself never re-points `Sun.Instance`; it switches `KopernicusStar.Current` instead. **Refuse to load alongside Kopernicus**, because both mods replace `Sun.Instance`, `SunFlare.Instance` and the MFI flux override.

---

## 4. Physics quirks and gotchas

1. **`solarLuminosity` scales with d_ref².** Kopernicus computes its reference SMA once and caches it, so re-orbiting the home body later does not change flux in Kopernicus. Whether stock recomputes the value from the live home SMA is **UNVERIFIED**. With a pool, slot "home" may be re-orbited, so write a constant d_ref explicitly every time.
2. **Never write 0 to `SolarLuminosityAtHome`.** Kopernicus uses `1e-13` for dark stars "to not freak out MFI" (`LightShifter.cs:142-149`). Kopernicus guards one of its panel divisions, but other mods may not.
3. **Float precision in scaled space.** Flux raycasts are float `Physics.Raycast` calls in scaled space (ScaleFactor 6000) with length `Single.MaxValue`.
   - At interstellar range, 1 ly is about 9.46e15/6000 ≈ 1.58e12 scaled units, so results are meaningless. Distant stars must be impostors with zero flux.
   - Precision already suffers inside one very wide system. Kcalbeloh's black hole SMA of 2.7e14 m is about 4.5e10 scaled units. The float spacing at 4.5e10 is about 4,000 scaled units (about 2.4e7 m), so occlusion tests against small bodies fail.
   - Suggested design limit: keep stars of the current system within about 1e13 m (about 1.7e9 scaled units, float spacing about 128 scaled units, about 8e5 m). Compute flux analytically in double precision (`L/(4πd²)` from `Vector3d` world positions) and use raycasts only for occlusion, as a yes/no answer. The threshold is a derived estimate (**UNVERIFIED** in game).
4. **Stale brightest-star caches.** Kopernicus's `GetBrightest` is never cleared. Clear any such cache on every switch.
5. **Nearest is not brightest.** Kopernicus switches by distance, which flips back and forth in close binaries. Use `L/d²` with hysteresis: switch only when the other star is at least 1.2× brighter.
6. **Saved `flightGlobalsIndex` values point at a different star with a pool.** Kopernicus's `trackedSunIndex` would silently re-target. Store seed-derived star IDs instead.
7. **Kerbalism caches its suns once at init.** With no LightShifter present it uses `Bodies[0]` with the value of `SolarLuminosityAtHome` at init, so after a system switch its EC, flux and radiation are wrong. Kerbalism finds stars by a type-name substring (`"LightShifter"`) plus a reflected `solarLuminosity` field. A standalone mod could expose a MonoBehaviour named `*LightShifter*` with that field as an integration hook. That needs testing, and so does re-running Kerbalism's init after a switch (**UNVERIFIED**).
8. **Event leaks.** Long-lived pooled objects must remove their `Camera.onPreCull` and `GameEvents` handlers in `OnDestroy`.
9. **Non-public `Sun` members.** Look them up by exact name (`lgt`, `scaledSunLight` and the others), not by position. Cache each `FieldInfo` once.
10. **Single heating direction.** Do not patch `PrecalcRadiation`, `GetSunArea`, `GetBodyArea` or `UpdateOcclusionSolar`, which KSPCF overrides. Put the extra flux only into `solarFlux`.
11. **Atmosphere temperatures** ignore stellar flux. Write the curves for each planet. Whether runtime changes take effect without a reload is **UNVERIFIED**.
12. **Home-world assumptions.** Comets, Sentinel, warp-to-morning and the reversed orbit driver all assume the home world orbits the root star. Re-materialise the home system for SPACECENTER (see Open questions).
13. **Every pooled body needs a `scaledBody`.**
14. **Name-keyed lookups.** Scatterer and Singularity read config nodes and find objects by name at scene init. Renamed pool bodies need injected `ConfigNode`s plus a scene reload; the timing is **UNVERIFIED**.
15. **Each shadow-casting directional light** adds a shadow-map pass (general Unity behaviour). Keep secondaries shadowless.
16. **Rotation rounding.** `sunRotationPrecision` can cause visible stepping near very close stars.
17. **Background (unloaded) vessels** do not run `FlightIntegrator`. Stock background solar EC, which is believed to hard-code the sun (**UNVERIFIED**), and any EC simulation for unloaded vessels must handle several stars. CommNet occlusion by stars was not examined (**UNVERIFIED**).
18. **MFI version skew.** The Pre and Post hooks exist only in recent MFI. Detect them by reflection and fall back to Harmony.

---

## 5. Star appearance and physical relations

### 5.1 Colour temperature to RGB (Tanner Helland)

Valid for roughly 1,000–40,000 K. The constants were checked against an implementation in WebThingsIO/gateway `static/js/utils.ts`; the original post returned 403.

```
t = K/100
R = t<=66 ? 255 : clamp(329.698727446 * (t-60)^-0.1332047592)
G = t<=66 ? clamp(99.4708025861*ln(t) - 161.1195681661)
          : clamp(288.1221695283 * (t-60)^-0.0755148492)
B = t>=66 ? 255 : t<=19 ? 0 : clamp(138.5177312231*ln(t-10) - 305.0447927307)
```

- Normalise so that 5,772 K maps to the stock light colour.
- Apply the result to the local, scaled and IVA lights, the flare, and `_EmitColor0/1` and the ramp.
- The curve saturates above about 30,000 K.

### 5.2 Main sequence

**Mass–luminosity** (Wikipedia, "Mass–luminosity relation"):

| Mass range (M☉) | L/L☉ |
|---|---|
| M < 0.43 | 0.23·M^2.3 |
| 0.43–2 | M^4 |
| 2–55 | 1.4·M^3.5 |
| > 55 | 32,000·M |

The relation does not apply to giants or white dwarfs.

**Other relations:**

- **Radius:** R ≈ M^0.8 for M ≲ 1, about M^0.57 above that (Demircan & Kahraman 1991, from memory: **UNVERIFIED**).
- **Effective temperature:** T = 5,772 K · (L/L☉)^0.25 · (R/R☉)^-0.5 (Stefan–Boltzmann).
- **Lifetime:** ≈ 10^10 yr · M^-2.5 (**UNVERIFIED** citation).

### 5.3 Remnants

| Type | Mass | Radius | Teff | L | Source |
|---|---|---|---|---|---|
| White dwarf | 0.17–1.33 M☉ (peak 0.6); Chandrasekhar limit ≈ 1.44 | ≈ 0.012·M^-1/3 R☉ | 4,000 to >150,000 K | 1e-4 to 1e-2 L☉ | en.wikipedia.org/wiki/White_dwarf |
| Neutron star | ~1.4; TOV limit 2.2–2.9 | ~10 km | >42,000 K; ~10^7 K when newborn | age-dependent | en.wikipedia.org/wiki/Neutron_star |
| Black hole | > TOV limit | r_s = 2GM/c² ≈ 2.95 km per M☉ | — | 0, unless there is a disk | standard formula |

### 5.4 Kerbal scale

- **Kerbol** (KSP wiki via search snippet; the wiki blocks bots): R = 261,600,000 m, GM = 1.1723328e18, M = 1.7565459e28 kg.
- That is about 1/113 of the Sun's mass and 0.376 of its radius. Kerbin is at about 1/11 AU (13,599,840,256 m, confirmed by the LightShifter prefab `au`) and receives 1360 W/m².
- **Flux at distance d:** flux(d) = (L/L☉) · 1360 · (13,599,840,256 / d)².
- **Settings:** `SolarLuminosityAtHome = (L/L☉) · 1360`, with the fixed d_ref.

### 5.5 Gameplay clamps

- **Neutron star.** At 1.4/113 M☉ ≈ 2.46e28 kg and a 10 km radius, surface gravity is about 1.6e10 m/s². That breaks floating origin, Krakensbane, PQS and timewarp limits.
- **Kcalbeloh's black hole** (`Kcalbeloh/GameData/KcalbelohSystem/Configs/Kcalbeloh.cfg:6-60`):
  - `radius = 2.4E9`, `mass = 1.178305E+31`
  - Sun template, `HazardousBody ambientTemp = 4000`
  - SMA 2.718e14 around the Sun, orbit `mode = OFF`, `sphereOfInfluence = 2E13`
  - Singularity settings: `gravity = 2.0E+10`, disk from 2.3e9 to 3.0e10 (`OtherFeatures/Singularity.cfg:11-17`)
- **Recommendation:** clamp radii to at least 100 km for neutron stars and at least 1e6 m for white dwarfs, and treat the "horizon" radius as a gameplay size.

### 5.6 Black hole rendering: Singularity (LGhassen; MIT)

- Screen-space lensing in scaled space, with an optional accretion disk and wormholes.
- Config fields: `gravity`, `hideCelestialBody`, `useAccretionDisk`, `accretionDiskNormal`, `accretionDiskInnerRadius`, `accretionDiskOuterRadius`, `accretionDiskRotationSpeed`, `accretionDiskTexturePath`, `wormholeTarget`, `scaleEnclosingMesh` and `depthWrite`.
- Apparent radius is `sqrt(gravity)*5`, and the enclosing mesh is `scaleEnclosingMesh*sqrt(|gravity|)*120`. The code comments call these "not physically correct" (`SingularityObject.cs:65,68,101`).
- It renders a galaxy cubemap (`galaxyCubemapResolution` 2048) and forces `forceIntoRenderTexture` (`Singularity.cs:34,149,188`).
- It reads configs only at scene start. A pooled black hole needs a fork or `SingularityObject`s added at runtime.
- **Dark-body settings:** luminosity at the 1e-13 floor, no flare, and an emissive disk impostor as a fallback.

---

## 6. Recommendations

1. **Slot 0 is the current primary star.** Change it only at the interstellar hand-off, behind a scene reload.
2. **One main-thread `StarController`** with `ApplyStar(StarData)`, owning `lgt`, `scaledSunLight`, the IVA light, the flare, ambient and the physics constants. Clone the stock light objects once for 2–3 secondary lights.
3. **Physics constants.** Write them through cached `FieldInfo`s (or Publicizer), with constant d_ref, on every switch, on `onLevelWasLoadedGUIReady` and when `FlightGlobals.ready` becomes true. Floor luminosity at 1e-13.
4. **Heating.** Use the MFI Post hook if present, otherwise a Harmony postfix. Add to `solarFlux` only. Compute flux in double precision; use raycasts only for occlusion.
5. **Solar panels.** An MM-added PartModule, always present and doing nothing with one star, keyed by stable star ID, and stepping aside for Kerbalism and RO.
6. **Clear derived state on each switch:** caches, tracking transforms, `afg` and `MaterialSetDirection` targets, and atmosphere curves.
7. **Star generation:**
   - sample mass from an IMF
   - derive L, R and T (§5)
   - compute RGB with the Helland function
   - scale to Kerbal size (§5.4)
   - clamp remnants (§5.5)
   - store only the seed and ID
8. **Compatibility gate:**
   - hard-refuse Kopernicus and Parallax-Continued
   - warn about Kerbalism, Scatterer and Singularity
   - publish an `onStarSwitched(StarData)` event
9. **Hysteresis** when choosing the brightest star inside a binary.
10. **Binary layout rule** in the generator: S-type planets well inside their star's SOI, P-type planets well outside the binary orbit (§3.2).

---

## 7. Open questions

1. Stock `ModuleDeployableSolarPanel` internals: distance scaling, the default `trackingBody`, and the name of the EC method. Decompile `Assembly-CSharp.dll` (1.12.5) with ILSpy.
2. Where `FlightIntegrator.sunBody` is assigned and whether it is captured at `Start`. Whether stock recomputes `solarLuminosity` from the home SMA.
3. What stays stale when slot 0 is re-skinned without a scene reload.
4. Handling of KSC and the home system when the player is in another system: comets, Sentinel, warp-to-morning, the reversed orbit driver.
5. When Scatterer and EVE read `GameDatabase`, and whether injected nodes work without a reload.
6. Forward-add lighting cost of extra directional lights with KSP's terrain and part shaders.
7. Whether changes to atmosphere curves at runtime take effect without a reload.
8. The default value of `ModularFlightIntegrator.SunLayerMask`.
9. Stock background EC and CommNet behaviour with several stars.
10. Whether a Kerbalism hook works: a fake `*LightShifter*` component, or re-running its init.
11. Galaxies Unbound and Starlight: no plugin source was found.

## Sources

- **Repos:**
  - `kop/` (Kopernicus, commit 99c7af2)
  - `mfi/` (ModularFlightIntegrator v1.3.0.0)
  - `scatterer/` (commit c2d0b0f)
  - `kspcf/` and `KSPModdingLibs_KSPCommunityFixes/`
  - `Kerbalism/`
  - `LGhassen_EVE/`
  - `Gameslinx_Parallax-Continued/`
  - `singularity/`
  - `Kcalbeloh/`
  - `MOARdV_DistantObject/`
  - TUFX, `KSPTrajectories/`, `ContractConfigurator/`, `RealAntennas/`, MechJeb2, Principia, SCANsat and `KSPIE/`
  - `GU/`

  All are under `/tmp/claude-0/research-clones/`.
- **Web:**
  - [Mass–luminosity relation (Wikipedia)](https://en.wikipedia.org/wiki/Mass%E2%80%93luminosity_relation)
  - [White dwarf (Wikipedia)](https://en.wikipedia.org/wiki/White_dwarf)
  - [Neutron star (Wikipedia)](https://en.wikipedia.org/wiki/Neutron_star)
  - [Singularity](https://github.com/LGhassen/Singularity), [Singularity on SpaceDock](https://spacedock.info/mod/2420/Singularity), [Singularity forum thread](https://forum.kerbalspaceprogram.com/topic/193709-wip18x-112x-singularity-black-hole-shaders)
  - [Kcalbeloh System](https://github.com/jcyuan06/Kcalbeloh-System)
  - KSP wiki Kerbol page, via search snippet ([Danish-language version](https://wiki.kerbalspaceprogram.com/wiki/Kerbol/da))
  - [Tanner Helland colour temperature](https://tannerhelland.com/2012/09/18/convert-temperature-rgb-algorithm-code.html) (blocked; constants checked against WebThingsIO/gateway)
  - [ModuleDeployableSolarPanel API page](https://kerbalspaceprogram.com/ksp/api/class_module_deployable_solar_panel.html) (404)
  - [Kopernicus forum thread, page 88](https://forum.kerbalspaceprogram.com/topic/181547-181-1-please-fork-me-kopernicus-kittopiatech/page/88)
