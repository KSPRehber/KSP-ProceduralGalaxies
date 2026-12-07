# Research: blackrack's True Volumetric Clouds and generated per-planet clouds

> Written 2026-12-03 from public sources only. The owner's paid copy is not installed anywhere yet, so nothing here
> was tested in game. EVE Redux (the free build) has its own report; this one covers only what is specific to the
> volumetric release. No plan is built on this report yet.

## Sources and method

- **Public wiki** (the main config reference): https://github.com/LGhassen/EnvironmentalVisualEnhancements/wiki
  (cloned from `EnvironmentalVisualEnhancements.wiki.git`; last edit 2026-09-09). Pages are cited by name.
- **Public source:** branch `release-5` of `LGhassen/EnvironmentalVisualEnhancements` (head `9a7786ac`,
  2026-08-29; 471 commits ahead of `master`). Read for behaviour only; no code copied. The paid build may differ from
  the branch head (**UNVERIFIED**).
- **Patreon** (https://www.patreon.com/blackrack): only the public page could be read; post pages return 403.
- **KSP forum** (EVE Redux thread 196411) returns 403. Forum claims below come from search snippets and are marked.
- **Config packs and prior art** on GitHub and SpaceDock (§2.4).
- **Legend:** **UNVERIFIED** means it needs the owner's install. Each such item has a check in §6.3.

---

## Summary

1. **It is EVE Redux, not a separate mod.** Same author, repo, mod name and `GameData/EnvironmentalVisualEnhancements`
   folder. It is installed *instead of* EVE Redux. Per the changelogs and pack pages, the Patreon zip also carries a
   matching Scatterer build and blackrack's stock planet configs (**UNVERIFIED** until the zip is opened). Deferred is
   a separate, optional download.
2. **The current version is Release 5 (EVE 3.x), for KSP 1.12.0–1.12.99.** R5 renamed the layer node to
   `layerRaymarchedVolumeV5`; R1–R4 configs no longer load. R3 is reported to be free now (**UNVERIFIED**).
3. **Configs use EVE's normal format:** `EVE_CLOUDS` → one `OBJECT` per layer, keyed `body = <bodyName>`. A
   volumetric layer adds `layerRaymarchedVolumeV5`. It reads 8-bit coverage and cloud-type maps (equirectangular or
   six-face cubemap, no mipmaps) and generates its own 3D noise. Any mod can supply the textures.
4. **Configs can be re-applied at runtime.** EVE reads its nodes from `GameDatabase` once, at the main menu.
   `Apply()` (the GUI **Apply** button) cleans up and rebuilds from those same nodes. A generator can edit the nodes and
   call `Apply()` by reflection (**UNVERIFIED**).
5. **Bodies are matched by `bodyName`** in `FlightGlobals.Bodies` at Apply, so `PGSlotNN` works. Radius and load
   distances are cached at Apply, so every re-skin needs a re-apply.
6. **It is GPU-heavy; temporal upscaling is the main lever.** The wiki gives about 20 fps at 1× on "a decent GPU" and
   60–90 fps at 8×. The default is 9×. No official minimum spec was found.
7. **The source is MIT (with a GPL DDS loader), but the builds, stock configs and textures are Patreon-only.** We may
   ship only our own configs, as many packs do. Users install the release themselves.

**Recommendation:** generate a neutral cloud description plus coverage and type textures in Core. A thin plugin
emitter turns them into EVE Redux `layer2D` nodes and, when the volumetric build is detected, `layerRaymarchedVolumeV5`
nodes, injected at runtime. Verify the hand-over first (§6).

---

## 1. What it is

- **Lineage:** EVE (rbray89, then WazWaz) → blackrack's EVE Redux on `master` (free; latest `1.11.7.2`, 2024-06-24) →
  volumetrics on `raymarched-volumetrics`, then `release-5`, in the same repo.
- **The `release-5` `.version` file:** `NAME` "Environmental Visual Enhancements - Redux", version 3.2.2, KSP 1.12.5
  (1.12.0–1.12.99), `DOWNLOAD` https://www.patreon.com/blackrack. It **replaces EVE Redux's DLLs** (`Atmosphere`,
  `EVEManager`, `Utils`, …); it is not an add-on.

| Release | Date (wiki) | EVE | Adds |
|---|---|---|---|
| R1 | Jan 2023 | ? | First Patreon early access (wiki created 2023-01-12) |
| R2 | 2023-05-21 | 2.1.x | Flowmaps, lightning, particle fields; OpenGL/macOS/Linux fixed |
| R3 | 2023-08-20 | 2.2.x | Load on demand, droplets, BC4 |
| R4 | 2023-12-22 | 2.3.x (2.3.3 on 2024-03-09) | Light volume, godrays, phase functions, native cubemaps |
| R5 | 2025-09-28 | 3.0.0 → 3.2.2 | New noise, `layerRaymarchedVolumeV5`, overlapping layers, wet surfaces, SSR; changelog to 2026-08-17 |

- **Free or paid:** the latest public Patreon post is "True volumetric clouds release 5" (Sep 28, 2025), and one
  subscription gives "access to all builds" (https://spacedock.info/mod/4030/Kcalbeloh%20Volumetric%20Clouds). R3 is
  reported free: SPVE calls it "the latest free version", and a CKAN maintainer wrote "I believe blackrack released v3
  publicly" (https://github.com/KSP-CKAN/NetKAN/issues/11457). **UNVERIFIED**; the Patreon post is unreadable.
- **Licence and redistribution:**
  - The `release-5` README says the project is MIT, except for GPL portions in the DDS loader. GitHub detects no
    licence file. This covers the *source* only.
  - Builds, stock configs, textures and sounds are Patreon-only, and no public redistribution grant was found. CKAN
    holds a Release 3 listing until the mod author gives permission (issue 11457).
  - Config packs (OPM, JNSQ, RSS, KSRSS, GPP, Kcalbeloh, SPVE, JOVE) ship only their own files. For example, the OPM
    pack "depends on the Early Access Release of EVE, found on Blackrack's Patreon" (https://spacedock.info/mod/3498/).
  - **Rule for us:** ship generated configs and our own textures only. Never ship or mirror his DLLs, configs or
    assets.
- **Dependencies:**
  - **Scatterer:** a matching preview build ships in the zip. The OPM pack targets "the latest preview build of
    Scatterer" that comes with the EA EVE download. Sky light and godrays come from Scatterer. The cloud material
    starts with `scattererEnabled = 0` and Scatterer switches it on. So a body *without* a Scatterer config probably
    still gets clouds, with simpler lighting (**UNVERIFIED**).
  - **Deferred** (separate download) is needed only for wet surfaces ("if Deferred is not installed, the effects won't
    load at all", wiki *Wet Surface Effects*) and for SSR.
  - **Kopernicus:** not needed. R4 (2.3.1) added "support for new non-Kerbin homeworld name".
  - **Platforms:** Windows, macOS and Linux bundles; OpenGL fixes in R2 and R4; Linux case-sensitive texture paths
    fixed on 2026-01-03.

## 2. Config format (public)

### 2.1 Layout

- **Same root as EVE Redux:** `EVE_CLOUDS { OBJECT { … } }`. Each `OBJECT` holds `name`, `body` (= `bodyName`),
  `altitude`, `settings { _MainTex {…} }`, `layer2D` (scaled view), optional `timeSettings`, and the volumetric node.
  `speedMode` (2026-01-03) can be angular or radius-relative, so layers stay in sync if the radius changes.
- **The R5 volumetric node is `layerRaymarchedVolumeV5`.** The 3.0.0 changelog: "Old configs are incompatible, change
  node name to layerRaymarchedVolumeV5 to not load old configs". R1–R4 use `layerRaymarchedVolume`, and so does the
  wiki text.
- **A full public R5 example:** `jonasfdb/JOVE`, `Clouds/Configs/Tekto/clouds.cfg`.
- **Sibling roots:** `EVE_LIGHTNING_CONFIG`, `EVE_PARTICLE_FIELD_CONFIG` and `EVE_DROPLETS_CONFIG` (referenced by
  `name`); `EVE_WET_SURFACES_CONFIG` (one per `body`); `EVE_RAYMARCHED_CLOUDS_QUALITY` (the user's global settings;
  never ship it).
- **Do not mix legacy particle volumes (`layerVolume`) with raymarched layers.** A forum snippet says they "don't
  render correctly together" (**UNVERIFIED**).

### 2.2 `layerRaymarchedVolumeV5` keys (wiki *Raymarched cloud configuration*, plus the R5 field list)

| Group | Keys | Notes for a generator |
|---|---|---|
| Layer | `color`, `skylightMultiplier`, `skylightTintMultiplier`, `upwardsCloudSpeed`, `scaledFadeStartAltitude`/`scaledFadeEndAltitude`, `useDetailTex` | Fade altitudes must be equal on all layers of a body (the minimum wins) |
| Maps | `coverageMap`, `cloudTypeMap`, `cloudColorMap`, `flowMap`, `sdfMap` | Each is `{ value = path; type = AlphaMap; alphaMask = ALPHAMAP_R }`. Coverage defaults to alpha, type to red |
| Noise | `noise { worley {…} perlin {…} }` with `octaves`, `periods`, `lacunarity` (integer), `persistence`, `erosionDepth`, `spherical` (worley only); `curlNoise` | A small 3D texture built in game; nothing to ship |
| `cloudTypes { Item {…} }` (≤ 16) | `typeName`, `minAltitude`, `maxAltitude`, `coverageCurve`, `densityCurve` (float curves over height 0–1), `density`, `baseNoiseTiling`, `noiseEdgeHardness`, `multipleScatteringBrightness`, `curlNoiseStrength`, `interpolateCloudHeights`; per-type `lightningFrequency`, `particleFieldDensity`, `dropletsDensity`, `wetSurfacesIntensity`, `ambientVolume` | Type i of n sits at (i−1)/(n−1)·255 on the type map; values in between blend every property |
| `raymarchingSettings` | `baseStepSize`, `adaptiveStepSizeFactor`, `maxStepSize`, `lightMarchSteps`, `lightMarchDistance`, `continuousAccumulationDistance`, `overlapRenderOrder`, `fxOnlyLayer` | Accumulation distance equal on all layers of a body. Overlap order distinct, densest first. `fxOnlyLayer` skips raymarching |
| Lighting | `phaseFunctions` (`singleScattering1/2`, `multipleScattering1/2` = eccentricity, brightness); `lightVolumeSettings` (`useLightVolume`, `maxLightVolumeRadius`) | |
| FX | `lightning`, `particleField`, `droplets` (config names); `ambientSound { soundName ivaSoundName }` | |
| Painter | `painterTiles`, `painterTileMasks` | Authoring only; no runtime detail |

- **`timeSettings`:** `unit`, `repeatInterval`, `duration`, `fadeTime`, `offset`, `fadeMode` (Coverage or Density).
  They apply to the 2D and volumetric layers alike, and a faded-out layer costs nothing. This gives deterministic
  weather cycles on game time.
- **Gas giants (later):** flowmaps (RGB, 0.5 = no flow), and `PQS_MANAGER { OBJECT { body; overrideKillSphere
  { altitude } } }` to let craft go below −250 m (Jool's config).

### 2.3 Textures (wiki *Load on demand*, *Raymarched Clouds Overview*)

- **Formats.** Volumetric maps have no mipmaps:

  | Map | Format | Type, mask |
  |---|---|---|
  | Coverage, type | BC4 | `AlphaMap`, `ALPHAMAP_R` |
  | Colour | BC1 | |
  | Flow | BC1, or a `.png` renamed `.truecolor` | |

  Packing several greyscale maps into one DXT texture distorts clouds and costs up to about 10 % fps.
- **All maps of a layer share one layout:** equirectangular or six-face cubemap. The two-texture "2_1" cubemap is not
  supported.
- **Lookup** (`TextureOnDemandLoader.GetTexture`): `GameDatabase.Instance.GetTextureInfo(name)` first; otherwise
  `GameData/<name>.dds|.png|.truecolor` from disk, cached by name and unloaded when unused.
- **Runtime delivery has two candidate routes,** a `Texture2D` registered in `GameDatabase` or files under
  `PluginData` (**UNVERIFIED**). Either way, use unique names per system, or the cache can serve the last system's map.
- **Keep textures CPU-readable.** Lightning, particles and `SampleCoverage` read coverage with `GetPixelBilinear`.
- **Detail comes from the map.** Coverage inflates or deflates clouds rather than fading them, and the 3D noise adds
  only fine detail. The coverage map must already contain cloud-scale structure; blackrack layers noise over
  satellite maps and paints with tiles.

### 2.4 Public example configs

- **None from blackrack.** The `release-5` tree holds no planet configs; the stock configs are only in the Patreon
  zip. No volumetric configs were found for Spectra or Astronomer's Visual Pack.
- **Third-party packs** (behaviour reference only; licences as GitHub reports them):

  | Repo | Licence |
  |---|---|
  | `jonasfdb/JOVE` | not stated |
  | `OneSaltyPringle/OPM-VolumetricClouds` | CC-BY-SA-4.0 |
  | `warriorsabe/Edge-Of-Eternity` | not stated |
  | `toastbuilds/GPP-Volumetrics` | not stated |
  | `RSS-Reborn/RSSVE-Configs` | none |
  | `TheSpacePotato/SpacePotato-s-Volumetric-Enhancements` | CC-BY-NC on SpaceDock |

  SpaceDock also lists KSRSS (3333), RSS-Volumetrics (4007) and Kcalbeloh (4030).
- **Generator prior art:** `oliver408i/infinite-discoveries` (GPL-3), `eveAscatterer.py`, writes R1–R4
  `layerRaymarchedVolume` configs for generated Kopernicus bodies. Each body picks from a fixed library of pre-made
  coverage textures, with one shared type map and three cloud types. It works offline, through files only.

## 3. Runtime and API surface

- **The GUI stays.** Ctrl+Alt+0 opens it in the main menu, KSC, Tracking Station and flight. Every manager has
  **Apply** and **Save**. R5 has managers for clouds, quality, painter, lightning, particles, droplets and wet
  surfaces. It adds a live curve editor (2026-08-15); R4 added "unload clouds painters".
- **Load model** (`EVEManagerBase`, `GenericEVEManager`): at the main menu each manager reads
  `GameDatabase.Instance.GetConfigs(configName)` once and keeps the `UrlConfig[]`. `Apply()` = `Clean()` + rebuild
  from those nodes. **Save** writes them back to their `.cfg` files.
- **Per-body handler** (`CloudsManager.Apply`): one handler per `body` value that matches a `bodyName`. It loads the
  body's layers within 2000 radii of the camera or vessel and unloads them beyond 4000 radii, one body per frame.
  Radius, these distances and the volumetric `planetRadius` are all captured at Apply.
- **Reflection surface** (public members in `Atmosphere.dll` and `EVEManager.dll`; names from `release-5`):

  | Member | Use |
  |---|---|
  | `EVEManager.GlobalEVEManager.GetManagersOfType(Type)`, then `EVEManagerBase.Apply()` | Re-apply after editing nodes |
  | `Atmosphere.CloudsManager.GetObjectList()`, `CloudsManager.onApply` (`EventVoid` "onCloudsApply") | Live layers; apply events |
  | `Atmosphere.CloudsObject.Body`, `.LayerRaymarchedVolume`, `.Layer2D`; private field `layerRaymarchedVolumeV5` | Release detection |
  | `Atmosphere.CloudsRaymarchedVolume.SampleCoverage(Vector3, out float, bool)`, `InnerSphereRadius`, `OuterSphereRadius`, `PlanetRadius` | Queries; used by WeatherDrivenSolarPanel (GPL-3) and Volumetric-Explosion-FX (MIT) |
  | `LightningManager.GetConfig(name)`, `ParticleFieldManager.GetConfig(name)` | Does a named FX config exist in the user's install? |

- **Release detection,** as Volumetric-Explosion-FX and ksp-natural-weather do it, by fields on
  `Atmosphere.CloudsObject`: `layerRaymarchedVolumeV5` → R5; `layerRaymarchedVolume` → R1–R4; neither → EVE Redux.

## 4. Performance

- **Temporal upscaling** (global; wiki *Temporal upscaling and noise detiling*): choices 1, 2, 3, 4, 6, 8, 9, 12,
  16, 32; the default is 9×. 8–9× suits 1080p and 1440p, 16× shows quality loss, and 32× is not recommended. 1× gives
  about 20 fps on a decent GPU; 8× gives 60–90 fps.
- **Other global settings:** `nonTiling3DNoise` (on; costly), `renderCloudsInReflectionProbes`, `mapViewCloudFade`,
  and the light volume's resolutions, step count and time slicing.
- **Per-layer cost, which our configs control:**
  - the raymarched span (lowest `minAltitude` to highest `maxAltitude`) and the step sizes;
  - low density (more steps), small noise scales and hard edges (smaller steps), light-march steps;
  - overlap (small extra cost) and flowmaps (they disable detiling).
- **Free or cheap:** faded-out time cycles, `fxOnlyLayer` and BC4/R8 maps. SDFs rarely help.
- **No official minimum GPU was found.** Forum snippets (unconfirmed): smooth on an RTX 2080 Ti; "4–5 fps" on a weak
  PC with JNSQ; higher upscaling gives "a noticeable FPS gain". SPVE says the free R3 is faster than R5.
- **Our test install** runs under Proton (D3D11 via DXVK), which the bundles target.

## 5. Non-stock and runtime-changed bodies

- **Kopernicus packs work through `bodyName`** because Kopernicus finishes its bodies before the main menu, where EVE
  reads configs. No public note covers bodies that change later.
- **Our slots exist from PSystemSpawn**, so `body = PGSlotNN` resolves.
  - `bodyName` is frozen; display names never matter.
  - A user config keyed to a slot follows that slot across systems (research 20 §6.2).
- **Re-apply after every re-skin or system swap.** Radius and load distances are captured at Apply, and EVE never
  re-reads configs after the main menu (**UNVERIFIED** in game).
- **Emit no `OBJECT`s for hidden or unused slots:** the per-body handler still loads them by distance.
- **EVE's Save button** writes our runtime nodes into whichever `.cfg` holds them. Keep the root in a file we own, and
  rewrite it at every load (**UNVERIFIED**).

## 6. Recommendation for this mod

### 6.1 Without the owner's files

1. **Core: a neutral `CloudDescription` per body.** No EVE terms; deterministic per `docs/determinism.md`, with its own
   version constant. Derived from data we already generate (pressure, temperature, composition, ocean fraction, kind).
   It holds:
   - layers with altitude bands; global coverage and a seeded coverage-field spec (latitude bands, cells, storms);
   - a small palette of neutral cloud kinds (haze/fog, stratus, cumulus, towering, cirrus, dust/ash) with shape and
     density hints; colour; rotation period; a weather cycle (period, duty, fade);
   - precipitation (none, rain, snow, dust), a lightning flag, and flow (bands or vortices, for giants).
2. **Core: a texture baker** that outputs equirectangular byte arrays: coverage R8; cloud type R8 with the
   (i−1)/(n−1)·255 index; optional colour and flow RGB24. No mipmaps; background thread. Default 2048×1024, 4096×2048
   for high quality (2–8 MB per map).
3. **Plugin: emitters,** chosen by the §3 probe.
   - **`layer2D`** for every build. It is EVE Redux's layer and also the scaled view on volumetric builds.
   - **`layerRaymarchedVolumeV5`** for R5, with conservative defaults: one main layer plus an optional thin high
     layer; a modest span and coarse steps; light volume on; no SDF; flowmaps only on giants; equal fade and
     accumulation distances on all layers of a body; distinct `overlapRenderOrder`.
   - **R1–R4** (for the free R3) later, if wanted: the noise keys differ.
   - **No lightning, particles or droplets in phase 1.** Later, reference them by name only when `GetConfig` finds
     them in the user's install.
4. **Hand-over.**
   - Ship one `.cfg` file of our own containing an empty `EVE_CLOUDS {}` root. It is harmless without EVE.
   - On each materialization, replace the root's children with `OBJECT`s for the current system's cloudy slots,
     register uniquely named textures, and call `CloudsManager.Apply()` by reflection. On a swap, also destroy the
     previous system's textures.
   - Soft dependency only: no compile-time reference, and a no-op when EVE is absent.
5. **Never ship or copy** blackrack's DLLs, configs, textures, sounds or tiles, or pack textures that carry no stated
   licence.

### 6.2 Setting up the owner's install

- **Use a fresh test install,** separate from Almost-Stock, so stock EVE Redux and Scatterer do not mix. Never build
  while KSP runs.
- **Record** the release and version (`.version`, `[EVE` log lines), the DLL list, the bundled Scatterer version, and
  whether Deferred is present.

### 6.3 Checks, in order

| # | Check | Decides |
|---|---|---|
| V1 | Reflection probe: the `CloudsObject` fields; `GetManagersOfType`, `GetObjectList`, `Apply`, `SampleCoverage` signatures | The §3 detection and apply path |
| V2 | Stock Kerbin with blackrack's configs at 9×, at 2 km, 20 km and orbit; fps and VRAM under Proton | Budget for generated layers |
| V3 | One hand-written R5 layer with *our* textures, `body = PGSlotNN`, and no Scatterer config for that slot | Clouds on a slot; lighting without Scatterer |
| V4 | Edit our `EVE_CLOUDS` root, register `GameDatabase` textures and call `Apply()` through the bridge; swap systems and repeat; count leaked objects and textures | The §6.1 hand-over; `GameDatabase` vs `PluginData` |
| V5 | Re-skin a slot to a new radius, with and without a re-apply | The §5 re-apply rule |
| V6 | R8 vs Alpha8 vs RGBA32; readable; no mipmaps; seams at the poles | Baker output format |
| V7 | In the Ctrl+Alt+0 GUI, on generated layers: Apply, Save (what is written where), and the painter | Save-button risk |
| V8 | One vs two layers, a 2–8 km span, step sizes, light volume on and off | Default quality presets |
| V9 | Our R5 output on EVE Redux, and `layer2D`-only output on both builds (with the EVE Redux report) | One emitter or two |

### Open questions for the owner

- **Release:** which release is the copy (R5 3.x, or older)? Should we also target the reportedly free R3?
- **Default:** should generated clouds be on by default when the volumetric build is present, given the GPU cost?
- **Deferred:** is it installed, for later wet surfaces?
