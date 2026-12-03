# Looks research: Scatterer with generated per-planet settings

> Written for the looks phase (2026-12-03) from the Scatterer source, the 0.0878 release zip and an ILSpy decompile of
> KSP 1.12.5 `Assembly-CSharp.dll`. Read-only research, nothing run in game. Plan built on it: `docs/looks-plan.md` §C
> (draft). Earlier notes: research 04 §2 and §5, research 06 §1.2, research 20 §6.2.

## 0. Answer in short

- **Version.** The public release is **0.0878** (GitHub release and CKAN, 2024-07-16, KSP 1.9–1.12.5, GPL-3.0).
  `master` is 0.0878p. A `dev` branch is at **0.0908** (last commit 2026-11-24), and Patreon builds run ahead of
  GitHub. Code paths are the same, but some method names differ (§3.3).
- **Keys.** Bodies are matched by name, and our names never change: the planets-list entry by `bodyName`, the `Atmo`
  and `Ocean` nodes by the GameObject `name`, the sun, eclipse casters and flares by `GetName()` (= `bodyName`). A
  `PGSlotNN` config stays bound to its slot whatever the slot shows.
- **No shipped tables.** Since 0.0831 the scattering tables are generated in game on the GPU and cached in
  `GameData/ScattererAtmosphereCache/PluginData/<Hash128>/atlas.half`, about 20.5 MiB each. The hash includes the body
  radius, so every generated planet with air gets its own table: a generation hitch on first visit (duration
  **UNVERIFIED**) and 20.5 MiB of disk that is never pruned.
- **Load timing.** Scatterer is a per-scene addon. It re-reads `Scatterer_planetsList` from `GameDatabase` in every
  scene's `Awake`, and the `Atmo` and `Ocean` nodes each time a body's effects load (distance based). There is no
  "reload all": a body is re-initialised by unloading it, and it reloads by itself when in range.
- **Suns.** Generated bodies must name the ProxyStar: `mainSunCelestialBody = PGSlot00`. The light lookup for that
  name falls back to the stock `SunLight`, which our retarget already aims at the ProxyStar; that is what we want. No
  scaled light is found either, so the entry must set `cloudIntegrationUsesScattererSunColors = True` and
  `sunsUseIntensityCurves = False`, or Scatterer throws every frame.
- **Re-skin.** Radius, scale heights and colour are cached when a body's effects load, and Scatterer restores the
  *old* scaled mesh when it unloads. A slot must be unloaded, then given a frame, before it is re-skinned.
- **Feasible.** Per-planet configs generated at runtime, as a reflection-only soft dependency. Generate values per
  planet from a few look archetypes; a fixed preset per slot saves nothing, because the radius still forces a new
  table. Kerbol's bodies keep Scatterer's own configs. Two fixes are needed even before any slot config ships:
  Scatterer instances our ring materials, and Kerbol's Scatterer flare may show from generated systems (§7).

## Sources and method

| Source | Version | Notes |
|---|---|---|
| github.com/LGhassen/Scatterer | `master` c2d0b0f (2025-09-14, "0.0878p"); `dev` 5f98578 (0.0908) | GPL-3 (`license.md`). Read for behaviour only; no code copied. Paths below are relative to the repo at c2d0b0f unless marked `dev`. |
| Release zip `Scatterer-0.0878.zip` (GitHub release asset) | 0.0878 | `GameData/StockScattererConfigs/` (planetsList, Atmo, Ocean, Sun flare), `GameData/Scatterer/config/config.cfg`, `qualityPresets.cfg`. No cache folder is shipped. |
| GitHub releases API, notes for 0.0831 to 0.0878 | | 0.0831: "atmospheres are now generated directly in-game and cached in 'ScattererAtmosphereCache'"; `assetPath`, `Rt`, `RL`, `atmosphereGlobalScale` and `experimentalAtmoScale` removed. 0.0878: "You don't need this update if you already have a version from Patreon". |
| CKAN-meta `Scatterer-3-v0.0878.ckan` | | `ksp_version_max` 1.12.5. Depends on `Scatterer-config` and `Scatterer-sunflare` (separate packages for the stock configs). |
| Wiki (`Scatterer.wiki.git`, e2c92e6, 2023-01-08) | | `PlanetsConfig.md`: planets-list keys are still valid. Its Atmo section (`assetPath`, `Rg`, `Rt`) predates 0.0831. |
| KSP 1.12.5 decompile (ilspycmd, single types) | | `CelestialBody.GetName()` returns `bodyName`. `GameDatabase.GetConfigNodes` returns the live `UrlConfig.config` nodes (`GameDatabase.cs:3030-3040`). `UrlDir.UrlFile.AddConfig(ConfigNode)` exists (`UrlDir.cs:624-644`). |
| KSP forum thread 103963 | | Returns 403 to automated fetches, so nothing is quoted from it. |

## 1. Repository and source layout

Assembly `scatterer` (file `Scatterer.dll`), namespace `Scatterer`, .NET 4.0. Shaders come from the
`scatterershaders-directx` / `-opengl` bundles (research 04 §2.3).

| Part | File (under `scatterer/`) | What it does |
|---|---|---|
| Core | `Scatterer.cs` | `[KSPAddon(EveryScene, false)]`: a new instance per scene, active in Flight, Space Center, Tracking Station and Main Menu (`:75`). `Awake` → `LoadSettings` (`:391-406`) → `scattererCelestialBodiesManager.Init()` (`:80`). After 5 `WaitForFixedUpdate`s, `Init` (`:115-252`) runs `FindSunlights` (`:564-582`) and the render-queue fixes, and creates the `SunflareManager`. |
| Config loading | `DataSerialization/ConfigReader.cs:20-39`, `ScattererCelestialBody.cs`, `ConfigPoint.cs` | Reads `Scatterer_planetsList` (only `[0]`; an error if there are more), `Scatterer_atmosphere` / `Scatterer_ocean` (kept as `UrlConfig[]`) and `Scatterer_sunflare` |
| Body lifecycle | `Effects/ScattererCelestialBodiesManager.cs` | `findCelestialBodies` once per scene (`:71-109`); distance load/unload, one body per frame (`:33-69`); `loadEffectsForBody` (`:111-154`), `unloadEffectsForBody` (`:167-174`) |
| Per loaded body | `Effects/Proland/ProlandManager.cs` | A MonoBehaviour made with `new`. Resolves the sun, the lights, the eclipse casters and the secondary suns (`:53-139`, `:215-243`), and creates the `SkyNode` and ocean node on the scaled camera (`:175-198`) |
| Sky | `Effects/Proland/Atmosphere/SkyNode.cs` | `Init` `:124-200`, `UpdateNode` `:299-361`, table request `:651-676`, `LoadFromConfigNode` `:854-914`, stock tweaks `:944-1170`, ring shadows `:1288-1330` |
| Tables | `Effects/Proland/Atmosphere/Preprocessing/AtmoPreprocessor.cs` | `[KSPAddon(Instantly, true)]` singleton that survives scene changes; generation coroutine |
| Ocean | `Effects/Proland/Ocean/OceanNode.cs` (`Init` `:141-230`, config `:507-540`), `OceanFFTgpu.cs`, `Ocean/Utils/OceanUtils.cs:19-63`, `FakeOceanPQS.cs` | FFT ocean; stock-ocean removal |
| Flares, UI | `Effects/SunFlare/SunflareManager.cs`, `SunFlare.cs`; `GUI/AtmoGUI.cs`, `ConfigPointGUI.cs`, `OceanGUI.cs` (Alt+F10/F11) | |

## 2. Config format

### 2.1 `Scatterer_planetsList` (one node for the whole game)
- `scattererCelestialBodies { Item { … } }`. Each `Item` is loaded into a `ScattererCelestialBody`
  (`DataSerialization/ScattererCelestialBody.cs:10-32`) with these keys:
  - `celestialBodyName` and `transformName`;
  - `loadDistance` and `unloadDistance`, in metres;
  - `hasOcean`, `flatScaledSpaceModel`, `usesCloudIntegration` and `cloudIntegrationUsesScattererSunColors`;
  - `mainSunCelestialBody`, `sunColor` (r,g,b) and `sunsUseIntensityCurves`;
  - `eclipseCasters { Item = Mun }`;
  - `secondarySuns { Item { celestialBodyName, sunColor } }` (at most 4 used, `ProlandManager.cs:235`);
  - `planetshineSources`.
- Stock values (release `StockScattererConfigs/planetsList.cfg`): load/unload distances are 1e8/2e8 m for Kerbin and
  Duna, 3e8/5e8 m for Laythe and Eve, 5e8/1e9 m for Jool. All use `mainSunCelestialBody = Sun`.

### 2.2 `Scatterer_atmosphere { Atmo { name = <body> … } }` (any number of files)
- **Generation inputs.** Any change to these needs a new table:
  - `HR` and `HM`: Rayleigh and Mie scale heights, in km;
  - `m_betaR` and `BETA_MSca`: per-channel scattering coefficients, per km. The RGB ratio of `m_betaR` sets the sky
    hue: Kerbin's is blue-heavy, Duna's red-heavy (0.045, 0.0225, 0.0078), Jool's green-heavy;
  - `m_mieG`: Mie anisotropy, clamped to 0.86 when multiple scattering is on;
  - `useOzone`, `ozoneAbsorption`, `ozoneHeight` and `ozoneFalloff`;
  - `averageGroundReflectance` and `multipleScattering`;
  - `atmosphereStartRadiusScale`: the atmosphere starts at R × scale.
- **Atmosphere top.** It is not read from KSP. `Rt − Rg` is the largest of:
  - `1000·HR·ln(|m_betaR|/1e-7)` metres;
  - `1000·HM·ln(|BETA_MSca|/1e-7)` metres;
  - with ozone, `ozoneHeight + ozoneFalloff` km.

  This is `AtmoPreprocessor.CalculateRt` (`:138-148`). Stock Kerbin works out to about 53 km, against KSP's 70 km
  `atmosphereDepth`. A generator picks `HR` from the target top: `HR = top / ln(|βR|/1e-7)`.
- **Live values, no regeneration:**
  - `configPoints { Item { altitude, skyExposure, skyAlpha, skyExtinctionTint, scatteringExposure,
    extinctionThickness, postProcessAlpha, postProcessDepth, extinctionTint } }`, interpolated by camera altitude each
    frame (`SkyNode.cs:1172-1209`);
  - `godrayStrength`.
- **Applied once per load:**
  - `rimBlend`, `rimpower`, `specR/G/B` and `shininess`, written onto the scaled materials;
  - `flattenScaledSpaceMesh`;
  - `adjustScaledTexture` and its six brightness, contrast and saturation keys;
  - `cloudColorMultiplier` and similar EVE keys.

### 2.3 `Scatterer_ocean { Ocean { name = <body> … } }`
- Waves: `AMP`, `m_windSpeed`, `m_omega`, `m_gravity` (0 = `GeeASL` at init, `OceanFFTgpu.cs:111-113`), foam
  (`m_whiteCapStr`, `m_farWhiteCapStr`, `shoreFoam`).
- Look: `m_oceanUpwellingColor` and `m_UnderwaterColor` (the water colours), `transparencyDepth`, `darknessDepth`,
  `refractionIndex`, `skyReflectionStrength`, `lightRaysStrength`, and `causticsTexturePath` (relative to GameData;
  stock: `StockScattererConfigs/Planets/Caustics.png`) with the caustics scales and speeds.
- Ocean settings are read only when `hasOcean` is set **and** the body's `Atmo` loaded. There is no ocean without an
  atmosphere config (`ProlandManager.cs:185-196`).

### 2.4 `Scatterer_sunflare { <bodyName> { syntaxVersion = 2 … } }`
- Each child node name is a body `GetName()` (`SunflareManager.cs:23-51`).
- `syntaxVersion = 2` gives curves over distance in stellar radii (`SunFlare.cs:163-195`): `flares` (2 at most),
  `ghosts` (3 at most), and `scaleCurve` / `intensityCurve` keys.
- The stock flare of any body that has a Scatterer flare is disabled when the scene starts
  (`SunflareManager.cs:75-88`).

### 2.5 How things are matched

| Item | Matched by | Where |
|---|---|---|
| Planets-list entry → body | `celestialBodyName == cb.bodyName`, then `transformName == cb.bodyName` | `ScattererCelestialBodiesManager.cs:77-83` |
| Entry → scaled transform | `ScaledSpace.Instance.transform.FindChild(transformName)`. Only this path sets `isFound`, so `transformName` must be right. | `:97-106` |
| `Atmo` / `Ocean` node | `name == cb.name` (GameObject name) | `ProlandManager.cs:179`, `SkyNode.cs:860-875`, `OceanNode.cs:513-523` |
| Main sun, eclipse casters, secondary suns, flares | `SingleOrDefault(cb.GetName() == …)`, which returns `bodyName`. It throws on duplicate names. | `ProlandManager.cs:64,145`, `ScattererCelestialBody.cs:63` |
| Main sun lights | Light GameObject named exactly `<mainSun>` and `"Scaledspace SunLight <mainSun>"`; `"Sun"` falls back to the stock lights | `ProlandManager.cs:121-139` |
| Rings | `GameObject.Find(cb.name + "Ring")` | `Utils.cs:80-90`, `SkyNode.cs:1288-1330` |

For pool slots, `name`, scaled transform name and `bodyName` are all `PGSlotNN` (00-SUMMARY C3), so every key is the
slot name.

### 2.6 Precomputed tables: generated in game and cached
- **Lookup.** `SkyNode.InitOrRequestPrecomputedAtmo` (`:651-676`) computes `AtmoPreprocessor.GetAtmoHash` (`:195-219`,
  Unity `Hash128` over a struct) from `Radius × atmosphereStartRadiusScale`, `Rt`, both β, `m_mieG`, `HR`, `HM`, the
  ground reflectance, the multiple-scattering flag, the LUT dimensions and the ozone values. It then looks for
  `GameData/ScattererAtmosphereCache/PluginData/<hash>/atlas.half`.
- **When the file is missing:**
  - `AtmoPreprocessor.Generate` (public static, `:221-228`) starts a coroutine. Only one runs at a time (static flag).
  - The waiting body re-checks every frame (`SkyNode.cs:331-334`), and the stock sky stays until the table exists.
- **Generation:**
  - Inputs are rescaled to a 1 000 km reference radius (`:234-259`). The tables therefore depend only on the ratios
    (`Rt/Rg`, `H/Rg`, `β·Rg`), but the hash uses absolute values. Inferred from code.
  - Each pass covers 32×64 tiles, and the coroutine yields only after 1 000 ms of work (`:121`, `:575-590`). There are
    11 tiled passes with multiple scattering (`:360-392`).
  - The result is read back with `ReadPixels` and saved as raw RGBAHalf (`:605-615`). `dev` adds `AsyncGPUReadback`.
- **Size:** the atlas is 4096×656 RGBAHalf, 21 495 808 B ≈ 20.5 MiB. With `useLowResolutionAtmosphere` (a user
  setting, default False) it is 1024×176 ≈ 1.4 MiB. The cache is cleared only by the UI's "Delete atmo cache"
  (`AtmoPreprocessor.DeleteCache`, `:150-154`).
- `scatterer/Proland/Textures/Atmo/*.raw` in the repo are legacy and unused.

## 3. When configs load, and re-initialising a body

### 3.1 Timing
- **Every scene's `Awake`** (`Scatterer.cs:391-395`): the planets list is re-parsed from `GameDatabase` into new
  `ScattererCelestialBody` objects, and the bodies are bound by name. A change to the database node takes effect at the
  next scene load.
- **Each time a body loads** (`ScattererCelestialBodiesManager.cs:61-64` → `ProlandManager.Init` →
  `SkyNode.LoadFromConfigNode`): its `Atmo` and `Ocean` nodes are re-read from the `UrlConfig`s cached at `Awake`.
  These are the live `GameDatabase` nodes. Editing a node's children therefore takes effect at the body's next load,
  even mid-scene.
- **Distance gating.** A body loads when the scaled camera's distance × 6000, or the active vessel's distance, falls
  below `loadDistance`. It unloads beyond `unloadDistance`. Only one load or unload happens per frame (`:39-68`).
  - Main menu: every listed body is loaded (distance = ∞, `Scatterer.cs:397-405`). Slot entries fail quietly there
    (no main-menu object) and are dropped for that scene.
  - Tracking Station: `hasOcean` is forced off (`:115-116`).
- **Failures drop the entry.** A missing `Atmo` node or an exception during load removes the entry from the list for
  the rest of the scene (`:133-153`, `SkyNode.cs:901-911`).
- **Stock oceans.** In 0.0878 they are removed once per game session, at the first active scene (the main menu): every
  `hasOcean` entry gets a `FakeOceanPQS` that hides and deactivates its ocean sphere (`OceanUtils.cs:19-63`). `dev`
  re-scans every scene and enforces it in `LateUpdate`.

### 3.2 UI buttons (what they really do)
- **"Generate"** (`AtmoGUI.cs:171-174`) → `SkyNode.ApplyAtmoFromUI(…)` (`SkyNode.cs:700-722`): sets the generation
  inputs, requests or loads the table, re-inits all materials and resizes the sky sphere. It does not re-read the
  radius (`Rg` comes from `ProlandManager.m_radius`, cached at init).
- **"Load atmo"** → `SkyNode.LoadFromConfigNode()`: re-reads the node, requests no new table. **"Delete atmo cache"**
  → `AtmoPreprocessor.DeleteCache()`. **"Rebuild ocean"** → `ProlandManager.reBuildOcean()`.
- There is no "reload all". A new config list is only built at the next scene load.

### 3.3 Reflection surface (soft dependency)

| Need | 0.0878 (`master`) | `dev` 0.0908 |
|---|---|---|
| Singleton | `Scatterer.Scatterer.Instance` (static property) | same |
| Config lists | `Instance.planetsConfigsReader`: `scattererCelestialBodies` (`List<ScattererCelestialBody>`), `atmoConfigs`, `oceanConfigs` (`UrlDir.UrlConfig[]`), `sunflareConfigs` (`ConfigNode[]`) | same |
| Per-body entry | public fields of §2.1, plus `celestialBody`, `transform`, `isFound`, `active`, `prolandManager` | adds `currentDistanceFromCamera` |
| Unload one body | private `unloadEffectsForBody`. Replicate it with public members: `prolandManager.OnDestroy()`, `Object.Destroy(prolandManager)`, `prolandManager = null`, `active = false` | private `UnloadEffectsForBody` |
| Live sun colour / exposure | `prolandManager.sunColor`, `prolandManager.skyNode.configPoints` (read every frame, `SkyNode.cs:418,557,1172`) | same |
| Regenerate in place | `SkyNode.ApplyAtmoFromUI(13 args)` | same |
| Pre-warm the cache | `AtmoPreprocessor.GetAtmoHash`, `.CalculateRt`, `.Generate` (public static) | same; `Start` now preloads shaders asynchronously |
| Ocean rebuild | `ProlandManager.reBuildOcean()` | `RebuildOcean()` |
| Flares | `Instance.sunflareManager.scattererSunFlares` (`Dictionary<string, SunFlare>`) | same |
| EVE handler | `eveReflectionHandler` | `EveReflectionHandler` |

- **Adding a body mid-scene.** Bodies are bound only in `findCelestialBodies`. A new entry needs `celestialBody`,
  `transform` and `isFound = true` set by hand. Simpler: keep one entry per slot and gate it with `loadDistance`
  (0 = never loads).
- **Injecting configs without ModuleManager.**
  - Edit the existing planets-list node, which `GameDatabase.GetConfigNodes` returns live. Never add a second one.
  - Add `Scatterer_atmosphere`, `Scatterer_ocean` and `Scatterer_sunflare` roots to one of our own `.cfg` files with
    `UrlFile.AddConfig`. We ship no `.cfg` yet, so a one-line stub file is needed.
  - Scatterer's UI save is then disabled for them, because the on-disk file lacks the node and
    `isConfigModuleManagerPatch` stays true (`SkyNode.cs:87,888-899`). Autosave is off by default (`config.cfg`).

## 4. Suns, the ProxyStar and the retargeted light
- **Lights.** `FindSunlights` runs once per scene, after the 5-frame delay. It caches every `Light` and picks the
  `"SunLight"`, `"Scaledspace SunLight"` and main-menu lights by GameObject name. Lights created later are not seen
  until the next scene.
- **Sun direction.** Scatterer takes it from body positions: `sunCelestialBody` position minus the planet position
  (`ProlandManager.cs:306-314`). Eclipses use `sunCelestialBody.Radius` live. Orbit hierarchy is never consulted, so a
  planet orbiting `PGSlot00` (itself orbiting Kerbol at 1e13 m) needs nothing special.
- **Generated bodies: `mainSunCelestialBody = PGSlot00`.**
  - `findLight("PGSlot00")` finds no light, logs an error ("No light found for … check your Kopernicus
    configuration"), and uses `Scatterer.Instance.sunLight`. That is the stock `SunLight`, which our
    `Sun.Instance.sun` retarget already aims at the ProxyStar (research 11 §0). Shadows, godrays, caustics and the
    sunlight-extinction tint then act on the right light.
  - **Must set `cloudIntegrationUsesScattererSunColors = True` and `sunsUseIntensityCurves = False`.** No scaled light
    named `"Scaledspace SunLight PGSlot00"` exists, so `mainScaledSunLight` is null. Three uniform setters read it
    unless that flag is set (`SkyNode.cs:508,543,599`), and `getIntensityModulatedSunColor` reads it when intensity
    curves are on (`ProlandManager.cs:333-336`). The result would be a NullReferenceException in `InitSkySphere`,
    retried every frame.
  - Set `sunColor` to the star's colour. It is read every frame (§3.3).
- **Kerbol's bodies keep `Sun`.** They are effects-loaded only within 1e8–1e9 m, so they are idle while the player is
  in a generated system.
- **Wrong choice:** `mainSunCelestialBody = Sun` on a slot would light its sky from Kerbol's direction, 1e13 m away,
  while the terrain is lit by the ProxyStar.
- **Companion star (`PGSlot02`).** It could be a `secondarySuns` item, which needs only the body and a colour. But it
  would light the sky and not the ground, because it has no light of its own. Not recommended for v1.
- **Retarget side effect: `FixSunsCoronaRenderQueue`** (`Utils.cs:92-111`) sets queue 2998 through `renderer.material`
  on every child of each entry's main-sun scaled transform. For `PGSlot00` that means the cloned coronas, which
  `ScaledLooks` already instances, so no harm. It would also catch any overlay we hang under the ProxyStar.

## 5. What goes stale when a slot is re-skinned while its effects are loaded

| Cached at load | Effect of a re-skin | Source |
|---|---|---|
| `ProlandManager.m_radius`, `SkyNode.Rg/Rt`, sky sphere size, scaled-scattering mesh copy, ocean and caustics radius | Wrong size until reload | `ProlandManager.cs:112`, `SkyNode.cs:202-241,883-884`, `OceanNode.cs:180,198` |
| Table: hash of radius and β/H | A new radius or colour needs a new table, so a generation | `SkyNode.cs:651-676` |
| Scaled mesh: `TweakScaledMesh` saves `originalScaledMesh` and assigns a flattened clone. `OnDestroy` puts the original back. | **Our new mesh is overwritten by the previous planet's mesh** at the next unload or scene change. `BodyReskinner` assigns `mf.sharedMesh` (`BodyReskinner.cs:703-709`), and unit-radius and 1000-unit meshes differ ×1000. | `SkyNode.cs:845-849,1143-1170` |
| Double `OnDestroy`. `ProlandManager.OnDestroy` calls `skyNode.OnDestroy()` and then the deferred `Component.Destroy`, so Unity runs `SkyNode.OnDestroy` again at the end of the frame. | The mesh restore happens twice. Re-skin at least **one frame after** unloading. Inferred from code. | `ProlandManager.cs:269-282` |
| Scaled texture with `adjustScaledTexture`: the first `_MainTex` is cached and replaced by a RenderTexture, then restored on unload | It would put the old planet's texture back. Keep `adjustScaledTexture = False` in generated configs. | `SkyNode.cs:1074-1141` |
| Stock sky: the AFG child `"Atmosphere"` on layer 9 is deactivated and never reactivated on unload | `BodyReskinner` already sets the AFG state per re-skin (`:455,497`) | `SkyNode.cs:944-955` |
| Scaled materials: eclipse material (queue 2001) appended; material 0 split into ForwardBase and ForwardAdd copies (queue 2002) with a `PlanetSecondaryLightUpdater` that copies properties every 1.3 s; `_rimBlend`, `_rimPower`, `_SpecColor` and `_Shininess` written; `AERIAL_ON` switched off on all 5 PQS materials | None of this is undone on unload. Re-apply our values on every re-skin. If we swap material 0, the updater keeps syncing the old one. | `SkyNode.cs:1001-1072`, `Utilities/Misc/PlanetSecondaryLightUpdater.cs` |
| Sun body, light, eclipse casters and secondary suns are resolved by name at load | Eclipse casters must be rewritten per system | `ProlandManager.cs:53-118` |
| `m_gravity = 0` is replaced with `GeeASL × 9.81` at ocean init | Fine after a reload | `OceanFFTgpu.cs:111-113` |
| Live every frame: sun position and radius, `sunColor`, config points, PQS active state, flare source radius | No action | `SkyNode.cs:299-419`, `SunFlare.cs:163-205` |

**Rule:** a re-skin at scene start, before Scatterer's `Init` and the first body load, is safe. Our swap re-skins
mid-scene in the Tracking Station, where Scatterer may have slot effects loaded. Unload those slots first, wait a
frame, re-skin, update the entries and nodes, and let Scatterer reload them.

## 6. Performance and memory
- **Only near the body.** A `ProlandManager`, `SkyNode` and optional ocean exist only between `loadDistance` and
  `unloadDistance` (§3.1). Elsewhere a listed body costs one distance check per frame.
- **Per loaded atmosphere:**
  - The atlas texture is about 20.5 MiB in VRAM, plus a 20.5 MiB readable CPU copy. The copy is kept because ozone
    extinction is sampled on the CPU (`SkyNode.cs:691-695`, `AtmosphereUtils.cs:77-90`).
  - Two extra scaled meshes (the flattened clone and the scattering copy), a sky sphere and four or five materials.
  - Inside the atmosphere with the PQS active, a full-screen scattering pass (optionally quarter resolution).
- **Ocean** (current body only, local mode): FFT render textures of `m_fourierGridSize`² (64 to 256 by preset,
  `qualityPresets.cfg`), projected-grid meshes sized from the screen and `oceanMeshResolution`, and optional caustics,
  light rays and wave interaction. Exact cost **UNVERIFIED**.
- **Generation (first visit of each unique table):**
  - Transient memory is about 220 MiB: five 4096×512 ARGBFloat render textures (160 MiB), a 41 MiB packing target and a
    20.5 MiB readback texture. Computed from `AtmoPreprocessor.cs:270-315,384-425,605-615`.
  - Frames of up to about 1 s while the tiles run. Wall time is **UNVERIFIED**.
- **Global costs, regardless of our bodies:** TAA/SMAA, depth-buffer copies, the flares and shadow settings
  (research 04 §2.5).
- **Disk:** about 20.5 MiB per unique table, never pruned. Bodies with air, multiplied by systems visited, grows without
  bound unless we manage it (§8).

## 7. Side effects that exist even with no slot configs
- **Rings.** `Utils.FixKopernicusRingsRenderQueue` runs at every scene's `Init` for **all** bodies (`Utils.cs:80-90`).
  - It finds `PGSlotNNRing` by name and sets `GetComponent<MeshRenderer>().material.renderQueue = 3005`.
  - `.material` instances the ring material, but `PGRing` keeps feeding its own `material` reference in `LateUpdate`
    (`PlanetRings.cs:134-163`). Rings present at scene start would freeze their lighting. Likely; **UNVERIFIED** in game.
  - Fix on our side: feed `renderer.sharedMaterial` or a `MaterialPropertyBlock`, and accept queue 3005.
- **Ring shadows.** `InitKopernicusRings` (only for bodies with a config) looks on the ring object for a MonoBehaviour
  whose type name contains "Ring". It reads its fields `texture`, `ringMr` and `tiles`, and the floats `innerRadius`
  and `outerRadius` on `ringMr.material`. `PGRing` lacks them, so ring shadows switch off with a logged exception. To
  support them, expose those members.
- **Kerbol's Scatterer flare** (`Sun.cfg`, v2) is distance-curved in stellar radii.
  - Beyond the last key its `AnimationCurve` clamps: intensity 0.6 past 11 radii, scale 0.2 past 2 500 radii. The
    ghosts and spikes reach 0.
  - So from a generated system about 38 000 Kerbol radii away, a small Kerbol flare may still draw toward Kerbol.
  - The stock flare is disabled only if its `sun` (retargeted to `PGSlot00`) has a Scatterer flare.

  **UNVERIFIED**; this is the first probe.

## 8. Recommendation
- **Feasible as a runtime soft dependency** (reflection plus `GameDatabase` edits; no ModuleManager, no Scatterer
  code). The stable slot names do the binding.
- **What to generate.** Per planet with air: one planets-list entry, one `Atmo` node, and an `Ocean` node for slots
  10–11.
  - Derive them from the neutral look description in `looks-plan` §C: `m_betaR` from the sky colour family, Mie haze
    and `m_mieG` from dust or haze, `HR` from the target top (§2.2) set to the KSP `atmosphereDepth` × Kerbin's ratio
    (53/70 ≈ 0.76), one or two `configPoints` for exposure, and `sunColor` from the star.
  - Fixed per slot: `mainSunCelestialBody = PGSlot00`, `cloudIntegrationUsesScattererSunColors = True`,
    `sunsUseIntensityCurves = False`, `adjustScaledTexture = False`, `flatScaledSpaceModel = True`, and eclipse
    casters from the system's moons.
  - Load and unload distances: stock-like, for example `max(1e8, 150·R)` and twice that.
- **Not a fixed preset per slot.** Slots are roles, not looks, and the radius still forces a table per planet. Use a
  few look archetypes (colour family × thickness class) that feed per-planet values.
- **Kerbol's system:** leave it to Scatterer's own configs. Touch nothing.
- **Order:**
  1. Ship no slot configs. Fix the ring material (§7) and check the Kerbol flare.
  2. Write slot entries and nodes into `GameDatabase` whenever a system is applied. Re-skins at scene start then need
     nothing more.
  3. Mid-scene re-skins (Tracking Station swap, dev routes): force-unload the slot entries, wait one frame, re-skin,
     then update the live entry objects too. The planets list was parsed at `Awake`.
  4. Optional:
     - pre-warm the cache with `AtmoPreprocessor.Generate` for each planet with air right after a system is applied
       (sequentially; it ignores calls while busy);
     - keep a manifest of the hashes we caused and prune the oldest (for example above 1 GiB).
- **Main risks:**
  - generation hitches and unbounded cache growth;
  - private-name drift between 0.0878 and Patreon/`dev` builds (§3.3);
  - stale scaled mesh, texture or material state if any step of §5 is skipped;
  - the main-menu ocean removal hiding the ocean on slots 10–11 when their Scatterer effects fail to load;
  - GPL-3: we only reflect and ship our own data, the same stance as research 04 (not legal advice).

## 9. First in-game probes ("Looks-Scatterer" install: Almost-Stock + Scatterer 0.0878 + its two config packages)
1. **No slot configs.** Load a save in a generated system.
   - Check: the log has no Scatterer errors naming `PGSlot`; a Kerbol flare shows or not; after `Scatterer.Init`,
     `PGRing`'s material is still `renderer.sharedMaterial`; the corona colours; TAA and the galaxy camera (research 18).
2. **One injected slot**, a Duna-clone planet with air, entries added at startup.
   - Bind: the log shows "Found ScattererCelestialBody: PGSlotNN"; `isFound` is true; the scaled child name matches.
   - Light: the sunset terminator faces `PGSlot00`; no NullReferenceException spam; exactly 0 Light objects named
     `PGSlot00`.
   - Cost: time from "Generating new atmosphere for PGSlotNN" to "Atmo generation successful"; the longest frame;
     the cache folder size.
3. **Tracking Station swap with that slot loaded.**
   - Without the unload step: does the scaled mesh revert in Flight?
   - With unload, one frame, then re-skin: correct mesh and a new table.
4. **Ocean slot 10.** Is the stock ocean hidden from the main menu on? Does the Scatterer ocean draw? Are splashdown
   and buoyancy unchanged? What happens on a slot-10 load failure?
5. **Edits without a reload.** Edit `sunColor` and `configPoints` live; call `ApplyAtmoFromUI` with new β. Does the
   look change without a reload?
6. **OpenGL** (`-force-glcore`). Repeat probe 2. `dev` disables compute FFT on OpenGL; check the ocean.
