# Looks research 21: EVE Redux for generated planets

> Written for the looks phase (2026-12-03), from the EVE Redux source and an ILSpy decompile of KSP 1.12.5. It answers
> how the mod can give generated planets EVE clouds, re-applied each time a system loads into the `PGSlotNN` pool.
> Scatterer is research 22; blackrack's volumetric clouds (the paid EVE build) are research 23. No plan is built on
> this report yet (`docs/looks-plan.md` §C).

## Sources and method

- **EVE source, read for behaviour only. No code was copied.**

  | Ref | Repo | Commit | Licence | Notes |
  |---|---|---|---|---|
  | `eve/` | LGhassen/EnvironmentalVisualEnhancements, `master` | 4ac5793a (2024-06-18) = tag `1.11.7.2` | MIT (one LGPL-3 block, §2) | The public EVE Redux build |
  | `eve5/` | same repo, branch `release-5` | 9a7786ac (2026-08-29) | README says MIT | The volumetric build, assembly 3.2.2.0 (research 23) |
  | `wiki/` | the repo's wiki | 6789102c | – | Volumetric configs, texture formats |

  The release zip `Environmental_Visual_Enhancements_Redux-1.11.7.2.zip` was downloaded (sha256 matches CKAN) and its
  `EVEManager.dll` and `Atmosphere.dll` decompiled: they match `master`.
- **Decompiled stock code.** `acs/X.cs:N` is line N of `ilspycmd -t <Type>` output for `GameDatabase`, `UrlDir` and
  `PQS` from the Almost-Stock `Assembly-CSharp.dll` (not in the repo).
- **Other mods, behaviour only:** KSPModdingLibs/KSPCommunityFixes 011ed5dc (MIT), LGhassen/Scatterer c2d0b0f2
  (GPL-3), Kopernicus/Kopernicus 99c7af2d (LGPL-3), Sigma88/Sigma-Dimensions `master` (ARR), mockingbirdnest/Principia
  `master`, Wylgrif/Losket `HEAD` (MIT). CKAN-meta `EnvironmentalVisualEnhancements/*.ckan` and NetKAN.
- **The project:** `src/ProceduralGalaxies/Pool/PoolInjector.cs`, `BodyReskinner.cs`; research 11, 17, 20.
- Nothing here was run in game. Every runtime claim is from source unless marked **UNVERIFIED**.

---

## 1. Summary

1. **EVE Redux is blackrack's (Ghassen Lahmar, GitHub `LGhassen`), not R-T-B's.** R-T-B made the 2020 "RTB-patched"
   builds (1.9.0.1–1.10.1-3); his repo has not been pushed since 2021-11-25. The current public build is **1.11.7.2**
   (2024-06-21), for KSP 1.9–1.12.99, under the **MIT** licence. The volumetric build is the same repo's `release-5`
   branch, distributed through Patreon.
2. **Configs are keyed by `bodyName`.** The top-level nodes are `EVE_CLOUDS`, `EVE_CITY_LIGHTS`, `EVE_SHADOWS`,
   `PQS_MANAGER` and `EVE_TEXTURE_CONFIG` (plus the unused `EVE_TERRAIN` and `EVE_ATMOSPHERE`). Each holds `OBJECT`
   children with `body = <bodyName>`. For us that is `PGSlotNN`.
3. **EVE reads its configs from GameDatabase each time the main menu loads, and never in other scenes.** Its in-game
   editor (Alt+0) has an Apply button that calls the public `EVEManagerBase.Apply()`. That call destroys and rebuilds
   **every** body's objects for that manager. There is no per-body apply. To apply a changed `ConfigNode` that EVE
   already holds, call `Apply()`. To make EVE re-read GameDatabase first, call `Setup()`.
4. **Textures can come from memory.** EVE looks up 2D textures by URL through `GameDatabase.GetTextureInfo`. A
   `TextureInfo` that we add to `databaseTexture` works. A plain 2D texture is sampled as **equirectangular**. Cube maps
   need `EVE_TEXTURE_CONFIG`, which is read once per session. KSPCommunityFixes caches URL lookups forever, so keep one
   `TextureInfo` per URL and swap its `texture`.
5. **EVE copies the body radius when it applies.** It stores the cloud sphere radius (body radius + `altitude`), the
   rotation periods and the mesh scale at Apply. After any re-skin, apply again. Clouds never read the atmosphere.
   Hidden slots take their clouds with them, because every EVE object sits under the slot's body, scaled body or PQS.
   Giants (no PQS) need a `PQS_MANAGER` entry, which is read once per session.
6. **Same `bodyName`, new planet:** EVE keeps no state per body name across an Apply, only per texture name. To remove
   a body's clouds, delete its nodes and Apply.
7. **Recommendation:**
   - a soft dependency through reflection;
   - one shipped stub file with an empty `EVE_CLOUDS {}`, whose node we rewrite at each system load;
   - then `CloudsManager.Setup()` (or `Apply()`), reached through the protected static `instance` field. Scatterer and
     Kopernicus use the same pattern.

   No mod was found that generates EVE configs at runtime. Static generators exist (Principia's tool, Sigma
   Dimensions' patches).

---

## 2. Licence, versions, layout (question 1)

- **Licence:** MIT. `ContentEVE/GameData/EnvironmentalVisualEnhancements/License.txt` names Ryan Bray (2013), Warwick
  Allison (2018) and Ghassen Lahmar (2022). The README adds that one part is under the "GNU General Public License (DDS
  texture loader)". The header on that function says **LGPL-3**, from Kopernicus (`eve/Utils/TextureConverter.cs:494-516`).
  Research 20's "not stated" for this repo is corrected here.
- **Versions:**
  - CKAN `EnvironmentalVisualEnhancements` `3:1.11.7.2`: KSP 1.9.0–1.12.99, released 2024-06-21. It recommends
    `EnvironmentalVisualEnhancements-Config`, the default "BoulderCo" pack that is in `ContentConfigs/`.
  - Homepage: forum topic 196411 ("EVE Redux"). SpaceDock mod 2631.
  - The `.version` file inside 1.11.7.2 still says `1.11.7.1` (cosmetic).
  - Releases: Redux1-11-4-1 (2021-11) to 1.11.7.2 (2024-06). `master` = the 1.11.7.2 tag.
- **Volumetric build** (`eve5/`): `.version` 3.2.2.0, KSP 1.12.5, `DOWNLOAD` = patreon.com/blackrack. Wiki "Release 5"
  is dated 2025-09-28, with changelog entries up to 2026-08. The source is public; the binaries go to patrons
  (`docs/looks-plan.md`: "paid release"). Research 23 covers it.
- **Release zip (1.11.7.2):** `GameData/EnvironmentalVisualEnhancements/` holds `eveshaders.bundle`, `button.png` and
  `Plugins/`:

  | Assembly (namespace) | Config node | Role |
  |---|---|---|
  | `EVEManager` | – | `GlobalEVEManager` addon, `EVEManagerBase`, `GenericEVEManager<T>`, the editor |
  | `Atmosphere` | `EVE_CLOUDS`, `EVE_ATMOSPHERE` | clouds (`CloudsManager`, `CloudsObject`, `CloudsPQS`, `Clouds2D`, `CloudsVolume`) |
  | `CityLights` | `EVE_CITY_LIGHTS` | scaled overlay and per-quad terrain material |
  | `CelestialShadows` | `EVE_SHADOWS` | eclipse shadows |
  | `PQSManager` | `PQS_MANAGER` | fake PQS for bodies without one (giants) |
  | `TextureConfig` | `EVE_TEXTURE_CONFIG` | cube maps, texture re-import |
  | `Terrain` | `EVE_TERRAIN` | WIP terrain/ocean shaders (sample only in `WIP/`) |
  | `Utils` | – | `ConfigHelper`, `TextureWrapper`, `MaterialManager`, `MaterialPQS`, `TextureConverter` |
  | `ShaderLoader`, `PartFX`, `_BuildManager` | – | shader bundle, unused, version |

  No configs or textures ship with the plugin. Every cloud texture path in a user's install belongs to some config pack.

## 3. Config format (question 2)

**Parsing.**
- Fields marked `[ConfigItem]` load by field name (`eve/Utils/ConfigHelper.cs:313-340`). Unknown keys are ignored.
  Missing keys keep their defaults.
- Floats use culture-dependent `float.Parse` (`:351`). Write every value with `InvariantCulture`, as research 08 already
  requires.
- Colours are **0–255**: `MaterialManager` divides `Color` fields by 256 (`eve/Utils/MaterialManager.cs:152`).
- A texture field fails to parse when its texture does not exist (`isValid`, `ConfigHelper.cs:536-539`;
  `TextureWrapper.cs:227-241`).
- Body lookup: `Tools.GetCelestialBody` matches `FlightGlobals.Bodies[i].bodyName` (`eve/Utils/Tools.cs:126-139`). The
  editor's body list also shows `bodyName` (`GUIHelper.cs:155`).

### 3.1 `EVE_CLOUDS` (`eve/Atmosphere/CloudsObject.cs`, `Clouds2D.cs`, `CloudsVolume.cs`)

| Key | Default | Meaning |
|---|---|---|
| `name`, `body` | – | layer name (unique per body), `bodyName` |
| `altitude` | 1000 | metres above sea level |
| `speed`, `detailSpeed` | `0,30,0`, `0,5,0` | m/s around each rotation axis (main map, detail) |
| `offset`, `rotationAxis0..2`, `arc`, `killBodyRotation` | 0; X/Y/Z; 360; false | texture offset (degrees), axes, partial shell, ignore body spin |
| `settings { }` | | `CloudsMaterial`: `_Color` (255,255,255,255), `_MainTex`, `_BumpMap`, `_BumpScale` 0.1, `_DetailTex`, `_DetailScale` 200, `_DetailDist` 2e-6, `_DistFade` 1, `_DistFadeVert` 8.5e-5, `_UVNoiseTex`, `_UVNoiseScale` 0.01, `_UVNoiseStrength` 0.002, `_UVNoiseAnimation` 0.4,0.2 |
| `layer2D { }` (optional) | | the cloud shell. `macroCloudMaterial { _FalloffPow 2, _FalloffScale 3, _MinLight 0, _RimDist 1e-4, _RimDistSub 1.01, _InvFade 0.008 }`; `shadowMaterial { _ShadowFactor 0.75 }` (optional; adds a projected shadow on the ground) |
| `layerVolume { }` (optional) | | legacy particle "volumetrics": `size` 4000,1; `maxTranslation`; `area` 24000,4; `visibleRange` 10000; `rotationSpeed`; `followDetail`; `noiseScale`; `particleMaterial { _Tex (clamped), _InvFade, _MinScatter, _Opacity }` |

- A texture is either a plain URL (`_MainTex = path`) or a node with `value`, `type` (`RGBA`, `AlphaMap`, `CubeMap`,
  `AlphaCubeMap`; `RGB2_CubeMap` is hidden), `isClamped` and `alphaMask` (`ALPHAMAP_R/G/B/A`)
  (`eve/Utils/TextureWrapper.cs:11-25,165-187`).
- Sample: `ContentConfigs/GameData/BoulderCo/Atmosphere/clouds.cfg:1-43` (Kerbin: `altitude = 4000`, a cube-map
  `_MainTex`, an empty `shadowMaterial`, and a `layerVolume` that uses the pack's particle textures).
- Sigma Dimensions rescales `altitude`, `layerVolume` `size[0]`/`area[0]` and `PQS_MANAGER` `deactivateDistance` with
  body size (`Configs/ReDimension/resizeClouds.cfg`). Those are the values to scale with our radius and air.
- The volumetric build adds `timeSettings`, `speedMode` and `layerRaymarchedVolumeV5` (`eve5/Atmosphere/CloudsObject.cs:193,209,218`);
  the fields above are unchanged.

### 3.2 Other nodes

- **`EVE_CITY_LIGHTS`:**
  - `OBJECT { body; cityLightsMaterial { _CityOverlayTex, _CityOverlayDetailScale, _CityDarkOverlayDetailTex,
    _CityLightOverlayDetailTex } }`;
  - one per body (`eve/CityLights/CityLightsObject.cs:51-76`);
  - Apply copies the scaled renderer's current `_MainTex` (`:100-121`) and uses `FlightCamera.fetch` (`:124`).
- **`EVE_SHADOWS`:**
  - `OBJECT { body; caster = X (repeatable); hasSurface }` (`eve/CelestialShadows/ShadowObject.cs:120-132`);
  - the sun's radius is cached at Apply (`:197-198`); positions and caster radii are read each frame (`:33-60`).
- **`PQS_MANAGER`:** `OBJECT { body; deactivateDistance = 175000 }`. A static manager (`eve/PQSManager/PQSManager.cs:13-29`).
- **`EVE_TEXTURE_CONFIG`:**
  - `OBJECT { name; type = REGULAR | TEX_CUBE_6 | TEX_CUBE_2; mipmaps; isNormalMap; isReadable; isCompressed;
    texXn..texZp | texP, texN }`;
  - a static manager (`eve/TextureConfig/TextureConfigObject.cs`, `TextureConfigManager.cs:14-16`).
- **`EVE_TERRAIN`, `EVE_ATMOSPHERE`:** WIP. Only a `WIP/` sample exists. Do not emit them.

## 4. Loading and re-applying (question 3)

- **Startup:**
  - `GlobalEVEManager` is `[KSPAddon(EveryScene, false)]`. In LOADING it creates one instance of every
    `EVEManagerBase` subclass in every loaded assembly (`eve/EveManager/GlobalEVEManager.cs:16-17,41-44`;
    `IEVEManager.cs:25-46`).
  - Each constructor stores itself in the protected static `GenericEVEManager<T>.instance` (`GenericEVEManager.cs:23-58`).
- **When configs are read:**
  - Every manager declares `SceneLoad = MAINMENU`, `DelayedLoad = true` (`GenericEVEManager.cs:17-18`).
  - Each time the main menu loads, `Setup()` runs 5 FixedUpdates after `Awake`, "to wait for Kopernicus"
    (`GlobalEVEManager.cs:46-49,94-118`). No other scene reads configs.
  - `Setup()` → `LoadConfig()` → `GameDatabase.Instance.GetConfigs(configName)`, cached in a static `UrlConfig[]`
    → `Apply()` (`IEVEManager.cs:58-70`; `GenericEVEManager.cs:60-71`).
  - Static managers (`PQS_MANAGER`, `EVE_TEXTURE_CONFIG`) do this **once per session** (`:73-80`).
- **`Apply()`** (public):
  - `Clean()` removes and destroys every object of that manager, on every body;
  - then it applies each child node of every cached `UrlConfig`;
  - then `PostApplyConfigNodes()` (`IEVEManager.cs:71-91`). For clouds that fires `CloudsManager.onApply`, an
    `EventVoid` named `onCloudsApply` (`eve/Atmosphere/CloudsManager.cs:17-22,34-37`).
  - In 1.11.7.2 one bad node throws and **aborts the rest** (`IEVEManager.cs:82-86`). Bad nodes include a missing body
    (`CloudsManager.cs:28`), a missing texture and an unparsable value. The bodies that come after it lose their clouds.
- **In-game editor:**
  - Alt+0 in MAINMENU, SPACECENTER, TRACKSTATION and FLIGHT; a toolbar button in TS and SC (`GlobalEVEManager.cs:57-73,120-131`).
  - Per manager: **Apply** = `Apply()`; **Save** = `UrlFile.SaveConfigs()` on every file that holds that manager's
    configs (`GenericEVEManager.cs:151-165`; `IEVEManager.cs:92-99`).
  - It edits the same `ConfigNode` objects that GameDatabase holds (`ConfigHelper.cs:62-73`).
- **Runtime configs work two ways:**
  - **(a)** Change the `config` node of a `UrlConfig` that EVE has already cached, then call `Apply()`. Apply walks
    `config.config.nodes` each time, and `UrlConfig.config` is a plain field (`acs/UrlDir.cs:163-173`).
  - **(b)** Add a node with `UrlDir.UrlFile.AddConfig(node)`, which works on Config-type files only
    (`acs/UrlDir.cs:624`). `GameDatabase.GetConfigs` walks `root` (`acs/GameDatabase.cs:3223`), so `Setup()` then
    picks it up.
  - No per-body entry point exists. `CloudsObject.Apply/Remove` are public, but the manager owns the objects.
- **Volumetric build:** `CloudsManager.Apply()` only cleans and groups nodes per body. `Update()` loads a body's layers
  when the camera or vessel is within 2000 × R and unloads them beyond 4000 × R, one body per frame. Errors are logged
  per node instead of thrown (`eve5/Atmosphere/CloudsManager.cs:30-85,134-347`; `eve5/EveManager/IEVEManager.cs:86`).
  The same `Setup()`/`Apply()` call works.

## 5. Textures (question 4)

- **2D lookup:** `TextureWrapper.ApplyTexture` calls `GameDatabase.Instance.GetTextureInfo(value).texture` at Apply
  and sets `wrapMode` from `isClamped` (Repeat by default) (`eve/Utils/TextureWrapper.cs:194-225`). The volumetric
  build tries GameDatabase first, then loads `.dds`/`.png`/`.truecolor` from disk on demand
  (`eve5/Utils/TextureOnDemandLoader.cs:13-44`).
- **Stock lookups are linear scans by `name`, ignoring case** (`acs/GameDatabase.cs:1962` `ExistsTexture`,
  `:2110-2183` `GetTextureInfo`).
  - The constructor `TextureInfo(UrlFile, Texture2D, isNormalMap, isReadable, isCompressed)` does not set `name`
    (`:73`); set it yourself.
  - Stock itself adds `TextureInfo`s with `file = null` (`:4109`).
  - Removal: `RemoveTexture(url)` (`:2458`), `ReplaceTexture(url, info)` (`:2506`).
- **KSPCommunityFixes (required by us):**
  - It overrides `GetTextureInfo`/`GetTexture` and caches every URL it finds in `texturesByUrl`
    (`KSPCommunityFixes/Performance/GameDatabasePerf.cs:32-34,182-205`).
  - It does not patch `RemoveTexture`/`ReplaceTexture`. After a URL has been looked up once, replacing its
    `TextureInfo` keeps returning the old one.
  - Rule: register one `TextureInfo` per URL once and swap `info.texture`, or never reuse a URL.
  - `ExistsTexture` is not overridden and still scans the list.
- **Mapping:**
  - A 2D `_MainTex` is sampled **equirectangular** (2:1) from the sphere direction (`Assets/Shaders/cubeMap.cginc:91-140`).
  - `type = AlphaMap` with `alphaMask` uses one channel as alpha, with white RGB (`alphaMap.cginc`); `RGBA` uses colour
    and alpha.
  - `_DetailTex` is a small tiling texture, cube-projected at `_DetailScale`. `_UVNoiseTex` is an RG distortion
    texture.
  - Shader defaults when a texture is absent: `_MainTex`/`_DetailTex` "white", `_UVNoiseTex` "black"
    (`SphereCloud.shader:6-13`).
- **Cube maps:**
  - In 1.11.7.2 cube maps exist only as names registered in a static dictionary by `EVE_TEXTURE_CONFIG` (six faces from
    GameDatabase) (`eve/Utils/TextureWrapper.cs:57-153`; `TextureConfigObject.cs:79-99`). That manager runs once per
    session.
  - The volumetric build replaced the class (`CubemapWrapperConfig`, which builds a native cube map from readable faces
    of equal size).
  - Avoid cube maps. Equirectangular textures need no extra manager.
- **Formats:**
  - Packs ship DDS (DXT5 for RGBA; BC4 recommended for coverage) or PNG (`wiki/Load-on-demand-(Release-3).md`).
  - In memory: an R8 or Alpha8 coverage map with `AlphaMap` plus `ALPHAMAP_R`/`_A`, mip-mapped, at 2048×1024 (about
    2.8 MB with mips). `Texture2D.Compress` can only produce DXT1/DXT5.
  - Whether R8/Alpha8 sample correctly is **UNVERIFIED** (probe V3).
- **Normal-map flag:** `GetTexture(url, asNormalMap: true)` reads `info.normalMap`. Clouds use `.texture`, so leave
  `isNormalMap = false`.

## 6. Radius, atmosphere and hidden slots (question 5)

- **Values cached at Apply:**
  - `CloudsPQS.Apply` stores `radius = body.Radius + altitude` and the rotation periods (circumference / speed)
    (`eve/Atmosphere/CloudsPQS.cs:260-327`, radius at `:295-299`).
  - `Clouds2D` builds its shell mesh at that radius and sets the shader radii (`Clouds2D.cs:173-225`).
  - Its scale relative to `parent.lossyScale` is set at each scaled↔local switch (`:227-249`).
  - The legacy volume uses the radius at sphere activation (`CloudsPQS.cs:63-70`).
  - `PQS_MANAGER` caches `Radius + deactivateDistance` once (`PQSWrapper.cs:86-92`).
  - **Rule:** change radius, orbit and scaled body first, then Apply.
- **Atmosphere:** no clouds code reads `atmosphere` or `atmosphereDepth` (grep of `Atmosphere/`). Airless bodies take
  clouds, so we must drop the nodes of a slot that has no air.
- **Sun:** the cloud shadow uses `Sun.Instance`'s lights, cached at each switch (`Clouds2D.cs:252-266`). M2 re-aims
  those same lights through `Sun.Instance.sun = proxy` (research 11 §1). Clouds should therefore follow the ProxyStar
  without help. **UNVERIFIED** (probe V2).
- **No PQS:** without a PQS, `CloudsPQS` asks `PQS_MANAGER`. If that has nothing, it logs "PQS is null somehow!?" and
  creates no cloud at all (`CloudsPQS.cs:273-318`).
  - Our giant slots are Jool clones without a PQS (research 17, slot table).
  - Clouds on giants need `PQS_MANAGER` nodes in GameDatabase **before the first main menu**, with a
    `deactivateDistance` that covers the largest giant.
  - `PQS_MANAGER` adds a `PQSWrapper : PQS` object under the body (`PQSManager.cs:17-29`). Check that none of our code
    picks up every `PQS` it finds under a slot.
- **Hidden slots:**
  - `BodyReskinner` hides a slot with `SetActive(false)` on the body and its scaled object (`BodyReskinner.cs:883-884`).
  - EVE parents its clouds object to `bodyTransform` (`CloudsManager.cs:28`), the shell to the scaled transform or the
    body (`Clouds2D.cs:229`) and `CloudsPQS` to the PQS (`CloudsPQS.cs:287`). So a hidden slot's clouds go inactive
    with it, and Clean still destroys them.
  - Emit no nodes for hidden slots anyway: each layer costs a mesh and materials.
- **The PQS mod list:**
  - `PQS` gathers child `PQSMod`s, `CloudsPQS` included, in `StartSphere` (`acs/PQS.cs:1010-1150,4470,4629`).
  - After EVE destroys an old `CloudsPQS`, the stale entry stays until `Mod_OnUpdateFinished` finds it and calls
    `ResetModList` (`:3929-3975,4624`).
  - `Mod_OnActive`/`OnInactive` have no null check (`:3980-4010`).
  - EVE's own editor Apply has the same exposure. EVE dropped its sphere rebuild in d96454b6 ("doesn't seem to break
    anything"). The effect is **UNVERIFIED**.
  - Mitigation: run EVE's Apply **before** our `RebuildSphere` on re-skinned slots.
- **Our terrain install:** `PoolInjector.InstallTerrain` switches off foreign PQSMods only at injection
  (`PoolInjector.cs:316-338`), before EVE exists. Never re-run it on a slot that EVE has dressed.

## 7. One `bodyName`, many planets (question 6)

- **Nothing is cached per body name:**
  - `body` is resolved to a `CelestialBody` again on every Apply (`Tools.cs:126-139`).
  - Clean drops every object; the volumetric build also drops its per-body handlers (`eve5/.../CloudsManager.cs:130`).
- **State is kept per texture name only:**
  - the 1.11.7.2 cube-map dictionary (never cleared);
  - the volumetric build's on-demand textures and native cube maps (reference-counted per name);
  - the KSPCF URL cache (§5).
- **Per-texture rule:** stable URLs per slot and layer, for example `ProceduralGalaxies/Generated/EVE/PGSlot03/cover0`.
  Swap `TextureInfo.texture`, re-apply, then destroy the old `Texture2D`. EVE's materials hold the texture, not the
  info.
- **Removing a body's clouds:** delete that body's `OBJECT` nodes from our stub and call Apply. Removing one object by
  reflection on `ObjectList` is possible (`CloudsObject.Body` and `Remove()` are public), but it copies `Clean`'s
  internals. The volumetric build would also reload the layer from its own node list. Avoid it.
- **User configs:** configs that users write for `PGSlotNN` would follow the slot from system to system. Warn, as for
  Scatterer (research 20 §6.2). We only ever rewrite our own file.
- **Kerbol-system clouds:** they are not ours, but every full Apply rebuilds them too. That costs time (§9, V1).

## 8. Interop approach (question 7)

**Recommended: a soft dependency through reflection, with no reference to EVE assemblies.**

1. **Detect:**
   - type `Atmosphere.CloudsManager` in `AssemblyLoader.loadedAssemblies` (assembly `Atmosphere`);
   - the build: a type `Atmosphere.CloudsRaymarchedVolume` means the volumetric build. Otherwise use the assembly
     version (1.11.7.x).
   - With no EVE, do nothing.
2. **Ship a stub** `GameData/ProceduralGalaxies/Compat/EVE.cfg` containing `EVE_CLOUDS { }`. It must not be under
   `PluginData`, which GameDatabase skips.
   - Find it by `UrlConfig.parent.url` on every use. Do not cache it for the session: a database reload may replace it
     (**UNVERIFIED**).
   - Clear its `OBJECT`s at startup and on each main-menu entry, before EVE's delayed `Setup`. The editor's Save writes
     our generated nodes into this file (§4).
3. **At each system load** (TS swap, save load, quickload, revert), after radius, orbit and scaled re-skin:
   1. build the Texture2Ds on the main thread and swap them into our `TextureInfo`s;
   2. rewrite the stub's `OBJECT`s: visible slots with air only; unique `name`; invariant culture; textures that exist;
   3. get `instance` (a static field, `BindingFlags.NonPublic | Static | FlattenHierarchy`) and invoke `Setup()`;
      `Apply()` also works once EVE has been through the main menu;
   4. run our `RebuildSphere` where re-skin needs it;
   5. destroy the old Texture2Ds.
   - Catch `TargetInvocationException`. On failure, log it and turn EVE support off for the session.
   - Skip the call when the generated nodes did not change.
4. **Phase 1 content:** one or two `layer2D` layers on rocky and ocean slots with air. An `altitude` scaled from the
   scale height. Generated coverage, detail and UV-noise textures. No `layerVolume`: it needs a particle texture and a
   geometry shader. No city lights (owner: none). No `EVE_SHADOWS`: it caches the sun's radius, and Scatterer already
   handles eclipses. No giants until `PQS_MANAGER` is planned (§6).

**Risks**
- **Private names:** `instance`, `ObjectList` and `onApply` are protected or private. Scatterer
  (`scatterer/Utilities/EVE/EVEReflectionHandler.cs:196-241`) and Kopernicus ShadowMan
  (`src/Kopernicus/ShadowMan/Utilities/EVE/EVEReflectionHandler.cs:72-89`) depend on the same names, so a rename would
  break them too. `Setup()` and `Apply()` are public.
- **Error handling:** one bad node in 1.11.7.2 drops the clouds of every later body, Kerbin's included (§4). Validate
  before calling.
- **Cost:** every Apply rebuilds the clouds of all bodies, so it grows with the user's config pack. Not measured (V1).
- **The stale `CloudsPQS` in PQS mod lists** (§6). **UNVERIFIED.**
- **Scatterer:** it listens to `onCloudsApply` and re-maps EVE clouds onto its own planets (`EVEReflectionHandler.cs:231-257`).
  Our Apply fires that event, which is wanted (research 22).
- **Main-menu log noise:** EVE logs "Cannot find PGSlotNN to apply to main Menu!" for each of our layers
  (`CloudsPQS.cs:112-142`).

**Prior art**
- **Runtime readers through reflection:** Scatterer and Kopernicus, as above (GPL-3 and LGPL-3: read for behaviour
  only), and Losket (MIT, 2026, `Source/Losket/LosketStorms.cs:192-223`). Losket reads the volumetric build's public
  `GetObjectList()` and samples coverage.
- **Static generators:** Principia `tools/generate_kopernicus.cpp` writes `@EVE_CLOUDS:AFTER[...]` patches for its
  generated systems. Sigma Dimensions rescales EVE nodes in ModuleManager (§3.1).
- **Galaxies Unbound / KSS2:** hand-written EVE configs on Kopernicus (research 08 §B2).
- **No mod found that writes EVE configs at runtime.** Searched: GitHub code search for `EVE_CLOUDS` and
  `CloudsManager` in C#. The forum was not searched (HTTP 403, research 08).

## 9. Probes (Looks-EVE install, 1.11.7.2 plus the BoulderCo pack)

1. **V1 Apply in TS.** One generated layer on a rocky slot through the stub and `Setup()`. Check: the scaled shell in
   TS, the local shell and shadow when landed, the altitude. Time `Setup()` with and without the pack.
2. **V2 Two swaps.** Swap A → B → A. Check: the shell follows the radius; the cloud shadow comes from the ProxyStar; no
   `MissingReferenceException` from a stale `CloudsPQS` when the sphere activates.
3. **V3 Formats.** R8 and Alpha8 coverage with `AlphaMap`, against RGBA32. Check the look and the memory.
4. **V4 Editor.** Alt+0 shows `PGSlotNN`. Apply keeps our layers. Save rewrites `Compat/EVE.cfg`, and the startup
   clear empties it.
5. **V5 KSPCF cache.** Swap `TextureInfo.texture` under a URL that was already looked up, then Apply. The new texture
   must show.
6. **V6 Volumetric build** (owner's copy): the same steps. Lazy loading by distance (research 23).

### Open questions for the owner
- Clouds on giants (needs `PQS_MANAGER` and a startup-time slot list)?
- Which config pack should the test install use: BoulderCo, or a popular third-party pack?
- Should we ship our detail and UV-noise textures as files, or generate them in memory too?
