# P5 research: planet visuals and the shader toolchain

> Written for P5 (2026-12-01) from an ILSpy decompile of KSP 1.12.5 `Assembly-CSharp.dll`. Line references such as `acs/PQS.cs:836` point into that decompile, which is not in the repo; regenerate it with `ilspycmd -p -o acs <KSP>/KSP_x64_Data/Managed/Assembly-CSharp.dll`. Values marked `[asset pid N]` were read from the stock asset files with the reader in `tools/research/unity-assets/`. Sky and cameras are research 18; the galaxy map is research 19. No plan is built on this report yet.

KSP 1.12.5 (Unity 2019.4.18f1). Read-only research, 2026-12-01.

## Sources and method

- **Decompiled stock code.** `acs/X.cs:N` means `acs/X.cs`, line N in the raw ILSpy file. Decompiler noise such as
  `switch (5)` is ignored.
- **Stock prefab data.** `[asset pid N]` is an object in `Almost-Stock/KSP_x64_Data/sharedassets9.assets` (the PSystem
  scene). `[resources pid N]` is an object in `resources.assets`.
  - Materials and shader property lists: `tools/research/unity-assets/mat.py` and `shaders.py`.
  - Four more readers were written for this report in the session scratchpad (not committed): CBT fades, LandControl
    land classes and scatters, the aerial-perspective / AltitudeUV / MaterialSetDirection mods, and the PQS quality
    slots. Every MonoBehaviour read ended exactly at the object's serialized size. Their field layouts follow the
    decompiled classes; P5 step 0 can add them to `tools/research/unity-assets/`.
- **The project.** `src/ProceduralGalaxies/Pool/` (`PoolInjector.cs`, `PGTerrainMod.cs`, `ScaledLooks.cs`,
  `BodyReskinner.cs`) and `src/ProceduralGalaxies.Core/` (`Surface/`, `Systems/`, `Ksp/`).
- **Mod sources, read for behaviour only. No code was copied.**

  | Repo | Commit | Licence | Files read |
  |---|---|---|---|
  | Kopernicus/Kopernicus | 99c7af2d | LGPL-3.0 | `Components/Ring.cs`, `Configuration/RingLoader.cs`, `Components/ShaderLoader.cs`, `shaders/KopernicusShaderProject/Assets/Shaders/ringsShader.shader`, `Assets/Editor/AssetBundleCompiler.cs` |
  | LGhassen/Scatterer | c2d0b0f2 | GPL-3 (research 04) | `Effects/Proland/Atmosphere/SkyNode.cs` |
  | LGhassen/EnvironmentalVisualEnhancements | 4ac5793a | not stated | `Terrain/TerrainPQS.cs`, `Utils/MaterialPQS.cs`, `CityLights/CityLightsObject.cs` |
  | Gameslinx/Parallax-Continued | ea7ca0b9 | no licence file | `Assets/Scripts/Tools/ShaderBundleBuilder.cs`, `Mod Source/Parallax/AssetBundleLoader.cs`, `.gitignore`, `ProjectSettings/ProjectVersion.txt` |
  | KSPModdingLibs/KSPBuildTools | 2efb3f61 | MIT | `.github/actions/build-assetbundles/action.yml`, `AssetBundleBuilder.cs` |
  | LGhassen/Deferred | ef3c211b | not stated | `README.md` |

- **Web** (cited inline):
  - Unity 2019.4 system requirements: https://docs.unity3d.com/2019.4/Documentation/Manual/system-requirements.html;
    2021.1: https://docs.unity3d.com/2021.1/Documentation/Manual/system-requirements.html;
    2021.2: https://docs.unity3d.com/2021.2/Documentation/Manual/system-requirements.html
  - Unity 2019.4.18f1 release page and Linux component manifest: https://unity.com/releases/editor/whats-new/2019.4.18f1,
    https://download.unity3d.com/download_unity/3310a4d4f880/unity-2019.4.18f1-linux.ini
  - Shader compilation: https://docs.unity3d.com/2020.3/Documentation/Manual/shader-compilation.html (no 2019.4 page)
  - Shader variants: https://docs.unity3d.com/2019.4/Documentation/Manual/SL-MultipleProgramVariants.html
  - `Shader.isSupported`: https://docs.unity3d.com/2019.4/Documentation/ScriptReference/Shader-isSupported.html
  - Desktop bundles across Windows and Mac: https://support.unity.com/hc/en-us/articles/207482023-Shaders-in-AssetBundles-for-Desktop-platforms-Win-Mac
  - game-ci activation: https://game.ci/docs/github/activation/; image tags:
    https://hub.docker.com/v2/repositories/unityci/editor/tags?name=2019.4.18f1
  - Unity Hub CLI: https://docs.unity3d.com/hub/manual/HubCLI (now at https://docs.unity.com/en-us/hub/use-hub-cli)
  - Arch packages: https://aur.archlinux.org/packages/unityhub, https://aur.archlinux.org/packages/unity-editor-lts
- **Legend.** **UNVERIFIED** means only an in-game or in-editor test can settle it. Each one has a probe in §7.

---

## Summary

### Findings

1. **No stock planet shader can emit.** Neither the scaled shaders (Simple, RimAerial, RimAerial Standard) nor any PQS
   terrain or ocean shader has an emission property. The Gas Giant shader has one knob,
   `_SurfaceColourIntoEmissiveMultiplier`; the Sun shader is emission only. A real lava glow needs our own shader.
   Two stock-shader workarounds exist for scaled space (§2.2), both UNVERIFIED.
2. **Detail textures can change per slot with no shader of our own.** Every non-Kerbin stock body uses the same
   high-quality terrain shader, and one of two medium shaders with identical property lists. So a slot can take
   instantiated copies of *any* stock body's quality materials: Vall's ice, Mun's regolith, Moho's dark rock. That
   gives 14 stock detail sets at no texture memory cost (§1.5).
3. **P3 left two terrain-material values at template values that are probably visible today** (UNVERIFIED): Duna's
   `AERIAL_ON` keyword and red `desert_atmogradient` fog ramp sit on every Duna clone, including airless moons. Stock
   airless bodies use `AERIAL_OFF` (§1.4).
4. **Stock scatter is cheap to reuse but awkward to drive.** `PQSLandControl` decides scatter from its own
   latitude/longitude/altitude ranges and Simplex noise, not from our biomes. It forces `createColors = true` after
   every sphere reset, can change heights, and seeds `UnityEngine.Random`. The stock rock meshes and materials, however,
   are plain assets any mod can reuse (§4).
5. **Rings are a scaled-space-only object.** Core already generates them (50 % of gas giants, ice giants and hot
   Jupiters; 1.25 R to 1.8–2.5 R), but the mapper drops them. Kopernicus's default ring uses *stock Unity shaders*
   (`Legacy Shaders/Transparent/Diffuse`); its own ring shader only adds the planet shadow, forward scattering and a
   near-camera fade (§3).
6. **The Linux toolchain works on paper.** Unity's Linux component list for 2019.4.18f1 offers Windows Build Support
   (Mono) and Mac Build Support (Mono). game-ci publishes Ubuntu images of exactly 2019.4.18f1 with each module, and
   KSPBuildTools already builds Windows bundles on Ubuntu with them. Building all three bundles from the owner's
   CachyOS editor is UNVERIFIED (§5).
7. **KSPBuildTools' `build-assetbundles` action builds only `StandaloneWindows64`** (D3D11 + OpenGLCore). It needs the
   game-ci licence secrets. Linux and macOS bundles need our own workflow or local builds (§5.4).
8. **Other mods only touch bodies they have configs for, by name.** Scatterer, EVE and Parallax leave `PGSlotNN` alone
   unless someone writes configs for those names (§6).

### Recommendations

| Visual | Approach | Own shader? |
|---|---|---|
| Close-up detail textures | Per slot, instantiate a **donor** stock body's three quality materials, chosen by kind. Set the band limits, the `AERIAL` keyword and a generated fog ramp. No generated detail textures. | No |
| Aerial-perspective colour | Generated `_fogColorRamp` from the sky colour; `AERIAL_OFF` on airless slots. Can land before P5 as a P3 follow-up. | No |
| Scatter | Our own `PGScatterMod` (PQSMod): stock rock meshes and tinted copies of stock materials, placed from the `TerrainField` biome and slope, following the stock scatter settings. Keep LandControl disabled. | No |
| Lava glow, scaled | Interim: the Gas Giant shader's emissive multiplier, or an additive overlay shell (§2.2). Final: a small **overlay** shader on a child renderer, emission weighted to the night side. | Final: yes |
| Lava glow, close up | An **overlay** material per PQS quad (the EVE city-lights pattern) with our own additive shader, reading a glow mask that `PGTerrainMod` writes to UV4. | Yes |
| Rings | Phase 1: annulus mesh on stock `Legacy Shaders/Transparent/Diffuse`, queue 3010, AFG after it. Phase 2: our own ring shader for the planet shadow, back-lit scattering and the near-camera fade. | Phase 2: yes |
| Ring shadow on the giant | An extra overlay material on the giant's scaled renderer. Low priority. | Yes |
| Rocky, ocean and giant scaled looks, stars | Stay on stock shaders (P3). | No |

- **Prefer overlays to replacements.** An overlay (a second material or a child renderer that adds light) keeps the
  stock terrain and scaled shaders. Stock quality switching, the PQS-to-scaled cross-fade, aerial perspective, and
  Scatterer/EVE/Deferred compatibility then keep working. Replacing the terrain shader means re-implementing all of
  that (§2.3). P5 does not need it.
- **Order:** toolchain and one test bundle first (it de-risks everything else); then the stock-only items (donor
  detail sets, fog ramps, stock rings, scatter); then the overlay and ring shaders. Taste tuning comes after.

---

## 1. Terrain shader and detail textures

### 1.1 How a slot's terrain material is chosen

- **Six material fields** on `PQS`: `low/medium/high/ultraQualitySurfaceMaterial`, `surfaceMaterial` and
  `fallbackMaterial`, plus `materialsForUpdates` (`acs/PQS.cs:189-201`).
- **`ApplyTerrainShaderSettings`** (`acs/PQS.cs:836-987`):
  - forces `fallbackMaterial` when `SystemInfo.graphicsShaderLevel < 30` or `PLANET_FORCE_SHADER_MODEL_2_0`
    (`:838-877`); that binding reads `GameSettings.UNSUPPORTED_LEGACY_SHADER_TERRAIN` (`acs/PQS_KSPBinder.cs:45`);
  - otherwise switches on `GameSettings.TERRAIN_SHADER_QUALITY`: 3 = ultra, 2 = high, 1 = medium, 0 = low. A null slot
    falls through to the next lower one, then to the existing `surfaceMaterial`, then to `fallbackMaterial`
    (`:880-963`);
  - then clones the pick: `new Material(surfaceMaterial)` plus `CopyKeywordsFrom` (`:970-984`). The previous clone is
    not destroyed.
- **When it runs:** from `PQS.Start` (`:741`), and on `OnGameSettingsApplied` only in the SETTINGS scene (`:988-1006`).
  Not on `RebuildSphere`.
- **Quads** get `sharedMaterial = surfaceMaterial` unless a mod requests `UniqueMaterialInstances`
  (`acs/PQS.cs:1736-1740`, `:4794`).
- **Template slots** [asset pids 20583, 20249]:

  | Slot | Duna | Laythe |
  |---|---|---|
  | low (also the prefab's `surfaceMaterial`) | `DesertPlanetLocalSpace2` [asset pid 521], shader pid 2379 | `OceanMoonLocalSpace` [asset pid 566], 2379 |
  | medium | `DesertPlanetLocalSpace_MediumQuality` [asset pid 524], 2382 | `OceanMoonLocalSpaceMediumQuality` [asset pid 569], 2382 |
  | high | `DesertPlanetLocalSpace_HighQuality` [asset pid 523], 2385 | `OceanMoonLocalSpaceHighQuality` [asset pid 568], 2385 |
  | ultra | null (quality 3 uses high) | null |
  | fallback | `DesertPlanetLocalSpaceFallback` [asset pid 522] | `OceanMoonLocalSpaceFallback` [asset pid 567] |

  The in-game names (P3 step 0, research 15 §10): 2385 = `Terrain/PQS/PQS Triplanar Zoom Rotation`,
  2382 = `PQS Main - Optimised With Fast Blend`, 2379 = `PQS Main - Optimised`, 2383 = `Sphere Projection SURFACE QUAD
  (Fallback)`.
- **P3 does not touch these.** `PoolInjector`/`BodyReskinner` never write a PQS material, so every slot's quality fields
  are references to the template's shared materials.

### 1.2 Texture slots and properties

From the shader property tables [asset pids 2385, 2382, 2379, 2383] and the Duna and Laythe materials.

| Shader | Textures | Floats and colours |
|---|---|---|
| High, Triplanar Zoom Rotation (2385) | `_lowTex`, `_midTex`, `_midBumpMap`, `_highTex`, `_steepTex`, `_steepBumpMap`, `_fogColorRamp` | tilings `_lowTiling`, `_midTiling`, `_midBumpTiling`, `_highTiling`, `_steepTiling` (far), `_steepNearTiling`; `_factor`, `_factorBlendWidth`, `_factorRotation` (tiling zoom levels); `_saturation`, `_contrast`, `_tintColor` ("Colour Unsaturation (A = Factor)"), `_specularColor`, `_albedoBrightness`; `_steepPower`, `_steepTexStart`, `_steepTexEnd`; `_lowStart`, `_lowEnd`, `_highStart`, `_highEnd`; `_globalDensity`, `_PlanetOpacity`, `_oceanFogDistance` |
| Medium (2382) and low (2379), identical lists | `_lowTex`, `_midTex`, `_midBumpMap`, `_highTex`, `_steepTex`, `_steepBumpMap`, `_fogColorRamp` | near/far tilings (`_lowNearTiling`, `_lowMultiFactor`, `_midNearTiling`, `_midMultiFactor`, `_midBumpNearTiling`, `_highNearTiling`, `_highMultiFactor`, `_steepNearTiling`, `_steepTiling`), `_powerNear`, `_powerFar`, `_groundTexStart`, `_groundTexEnd`, the colour, steep, band, fog and opacity values as above |
| Fallback (2383) | `_mainTex` | `_texTiling`, `_texPower`, `_multiPower`, `_multiFactor`, `_groundTexStart/End`, colour adjust, `_PlanetOpacity` |
| Kerbin high, `PQS Main Shader - Triplanar Zoom Rotation` (2376) | adds `_lowBumpMap`, `_highBumpMap` | — |
| Kerbin ultra, `... Texture Array - 1..4 Blend` (2377, 2389, 2380, 2374) | `_AtlasTex`, `_NormalTex` (Texture2DArray), `_steepTex`, `_steepBumpMap` | `_AtlasTiling`, `_ColorLerpModifier` |

- **Keywords** (Duna): high `AERIAL_ON HIGH_TEXTURING_OFF LOW_TEXTURING_ON STEEP_TEXTURING_ON`; medium the same with
  `AERIAL_OFF`; low `AERIAL_ON` with all texturing off. Duna's `_highTex` is null.
- **Duna's detail textures** are `Duna Floor - low`, `Duna Floor`, `Duna Cliff` and `Duna Boulder [Normal]`, all
  1024² DXT5 with 11 mips (about 1.33 MiB each).
- **Band limits** differ by template: Duna low 0–0.3 and high 1–1 (no high band); Laythe low 0–0.1 and high 0.6–1.
- **How vertex colour and detail textures combine is not in the data.** The compiled shader is not readable with our
  tools. `_albedoBrightness` 1.6 and the `_tintColor` label suggest a multiply with a desaturation factor.
  **UNVERIFIED** (probe G2).

### 1.3 What the PQS feeds the shader

| Input | Written by | Notes |
|---|---|---|
| Vertex colour RGBA | `PGTerrainMod` (assigns; alpha = height band) | `acs/PQS.cs:5126-5129` |
| `uv` = planet-relative x, y; `uv2` = z, slope (1 − n·up) | `PQSMod_UVPlanetRelativePosition` (kept in P3) | `acs/PQSMod_UVPlanetRelativePosition.cs:10-32, 37-56`. Floats in metres, the triplanar input. |
| `uv3.x` = altitude / atmosphere height (negative under water / ocean depth) | `PQSMod_AltitudeUV` (kept; Laythe only: 50 km, 1 km [asset pid 20888]) | `acs/PQSMod_AltitudeUV.cs:25-64` |
| `uv3.y`, `uv4` | free | any mod can request `MeshUV3`/`MeshUV4` and write `vbData.u3/v3/u4/v4` (`acs/PQS.cs:61-76, 4762-4764, 5139-5146`) |
| `_PlanetOpacity` | CBT `planetFade` on `surfaceMaterial`, `materialsForUpdates` and secondary renderers | `acs/PQSMod_CelestialBodyTransform.cs:124-142`. Stock name on every body is `_PlanetOpacity`; Duna fades 50–110 km [asset pid 20565] |
| `_globalDensity`, `_heightFallOff`, `_atmosphereDepth`, `_cameraAltitude`, `_heightDensityAtViewer` (globals) | `PQSMod_AerialPerspectiveMaterial` | `acs/PQSMod_AerialPerspectiveMaterial.cs:27-75`. The materials also declare `_globalDensity`, so the material value wins. |
| `_sunLightDirection` (global, sphere-local) | `PQSMod_MaterialSetDirection`, only where the template has one (Laythe [asset pid 20340]; not Duna) | `acs/PQSMod_MaterialSetDirection.cs:15-47` |
| `_floatingOriginOffset` (global) | `FloatingOrigin` | `acs/FloatingOrigin.cs:162` |
| Per-vertex mod order | all height callbacks, then all colour callbacks, per vertex | `acs/PQS.cs:4962-4963` |

### 1.4 What P3 leaves at template values

- **The detail textures** (by design, p3-plan "What is generated"). With Duna's red floor and cliff textures, an ice
  moon's close-up ground is tinted red. How strongly depends on §1.2's combine rule.
- **`AERIAL_ON` and `desert_atmogradient`** on every Duna clone, airless moons included. Stock airless bodies
  (Mun, Ike, Minmus, Tylo, Vall, Pol, Gilly, Bop) all carry `AERIAL_OFF` (table in §1.5). The aerial-perspective mod
  itself uses generic values on all of them (`globalDensity` −1e-5, `heightFalloff` 6.75, `atmosphereDepth` 150 km
  [asset pid 20590]), so the fog colour comes from the material's ramp. Expected effect: a red distance haze on
  generated airless moons and blue-sky worlds. **UNVERIFIED** (probe G3).
- **`_globalDensity`** stays at the template's material value (Duna −5e-6, Laythe −8e-6).
- **AltitudeUV** on ocean slots keeps Laythe's 50 km / 1 km normalisation.

### 1.5 Per-slot detail textures on stock shaders: the donor library

Every stock body except Kerbin uses shader 2385 at high. At medium, Mun, Minmus, Moho and Eeloo use 2379 and the
others 2382; the two have identical property lists [asset pids 2379, 2382]. A slot can therefore use another body's
materials unchanged.

| Donor | High material | Detail textures (mid / steep / low / high) | Keywords | Fits |
|---|---|---|---|---|
| Mun | `MunLocalSpaceHighQuality` [asset pid 589] | MunFloor / MunCliff | AERIAL_OFF | grey moons |
| Tylo | [asset pid 600] | tyloFloorDiffuse / MunCliff | AERIAL_OFF | grey, large moons |
| Minmus | [asset pid 576] | Minmus / MunCliff | AERIAL_OFF | pale icy moons |
| Vall | [asset pid 605] | VallFloor / VallSteep, high VallHigh | AERIAL_OFF, HIGH_ON | ice moons |
| Eeloo | [asset pid 528] | Eeloo mid / steep / low / high | (none set) | ice worlds |
| Ike | [asset pid 545] | ikeGround / ikeSteep | AERIAL_OFF | dark brown-grey moons |
| Gilly | [asset pid 541] | gillyMedTerrain / gillySteep, high gillyHighTerrain | AERIAL_OFF, HIGH_ON | small brown bodies |
| Bop | [asset pid 513] | Gilly's set, steep bopSteep | AERIAL_OFF, HIGH_ON | small brown bodies |
| Pol | [asset pid 593] | pol_lowDiff / pol_steepDiff | AERIAL_OFF | yellowish small bodies |
| Dres | [asset pid 518] | dresMid / DresSteep, high dresHigh | AERIAL_OFF, HIGH_ON | grey-brown rocky |
| Moho | [asset pid 584] | MohoMid / MohoSteep, low MohoLow | AERIAL_OFF, LOW_ON | dark rock, **lava** donor |
| Eve | [asset pid 535] | eveSand / terrain_rock00, low and high sand | all ON | rocky worlds with air |
| Duna | [asset pid 523] | Duna Floor / Duna Cliff | AERIAL_ON | red deserts |
| Laythe | [asset pid 568] | laytheSand / laytheSteep, low, high snow | all ON | ocean worlds |

- **Low quality differs by donor.** Duna, Mun, Laythe and Eve use 2379; Moho uses 2378 (`PQS Main Shader`). Ike,
  Minmus, Vall, Gilly, Bop, Pol, Tylo and Dres use 2388 (`Sphere Projection SURFACE QUAD`), and Eeloo 2390 (its
  `(AP)` variant), with five bands (`_deep*`, `_main*`, `_hi*`, `_snow*`) instead of three [asset pids 2388, 2390]. Copy all three of the donor's materials together; never
  mix a donor's high material with another body's low one.
- **Recipe** (research 15 §4, extended):
  1. At re-skin, `Instantiate` the donor's low, medium and high materials (and its fallback).
  2. On the copies: set `AERIAL_ON` only with an atmosphere; set `_fogColorRamp` to a generated ramp (sky colour to
     dark, like the scaled rim ramp); set the band limits so they match `TerrainField`'s alpha; optionally
     `_tintColor.a` to neutralise a coloured donor (UNVERIFIED, probe G2).
  3. Assign them to the slot PQS's quality fields, call `pqs.ApplyTerrainShaderSettings()`, destroy the clone it
     replaced, then `RebuildSphere` (which the re-skin already does).
  4. On Park, put the template's references back and destroy our copies.
- **What it gains:** kind-appropriate ground at walking distance; no red tint on ice; the fog ramp in the body's own
  sky colour. **Cost:** a few material copies per slot. The textures are stock assets that are already loaded, so the
  texture cost is zero.
- **Quality changes:** a settings change in the SETTINGS scene re-clones from the slot's quality fields
  (`acs/PQS.cs:988-1006`). Our copies sit in those fields, so they survive. Probe G9 checks for leaks.

### 1.6 What generated detail textures would add

- **Gain:** unique metre-scale texture per body. The km-scale look already comes from our vertex colours and the
  scaled textures, so the visible gain over the donor library is small.
- **Cost:** 6 textures × 1.33 MiB ≈ 8 MiB per slot at 1024² DXT5; worker time; a tiling-noise generator that has to
  look as good as photo-sourced textures.
- **Recommendation:** do not generate them in P5. Revisit only if the donor library looks repetitive across a system.

### 1.7 Texture-array terrain (Kerbin's ultra path)

- Kerbin's ultra materials blend up to four texture-array layers per quad. `PQSMod_TextureAtlas` picks one of four
  materials per quad and packs layer indices and weights into UV3 (`acs/PQSMod_TextureAtlas.cs:236-605`, packing at
  `:503` and `:591`). The layer map is a `CBTextureAtlasSO` whose `GetCBTextureAtlasPoint` is virtual
  (`acs/CBTextureAtlasSO.cs:150`).
- In principle, biome-specific detail textures on a stock shader could be done this way: a `Texture2DArray` built at
  runtime from stock 1024² DXT5 textures with `Graphics.CopyTexture`, plus our own mod writing UV3.
- **Against it:** ultra quality only (`TERRAIN_SHADER_QUALITY ≥ 3`, `:115-158`); stock allocates arrays per quad and
  reads `FlightGlobals.currentMainBody`; UV3.x is also AltitudeUV's channel; the packing is undocumented. Not for P5.

---

## 2. Lava glow and emission

### 2.1 No stock planet shader can emit

| Shader | Emission? | Source |
|---|---|---|
| `Terrain/Scaled Planet (Simple)` | no | [resources pid 354] |
| `Terrain/Scaled Planet (RimAerial)` / `(RimAerial) Standard` | no (rim light is atmosphere-coloured lighting, not emission) | [resources pids 273, 270] |
| `Terrain/Gas Giant` | `_SurfaceColourIntoEmissiveMultiplier` (0–1, Jool 0) | [resources pid 293] |
| Sun surface | emission only (`_EmitColor0/1`, `_RimColor`), unlit | [resources pid 269] |
| All PQS terrain shaders (2385, 2382, 2379, 2378, 2376, 2388, 2390, fallback, texture arrays) | no | §1.2 |
| `Terrain/PQS/Ocean Surface Quad` | no | [asset pid 2381] |

Stock emissive shaders exist only for small meshes: `Legacy Shaders/Self-Illumin/Diffuse` (`magicBoulder`
[asset pid 654]), `Shader Forge/Monolith` [asset pid 2386], the `KSP/Emissive/*` scenery shaders and the additive
particle shaders. They suit glowing scatter rocks, not terrain.

### 2.2 Stock-shader workarounds (interim, scaled space only)

1. **The Gas Giant shader on a lava world's scaled body.**
   - The colour is a ramp looked up by the pattern's red channel (P3 step 0). Emission ∝ surface colour ×
     multiplier, so dark basalt stays dark and orange channels glow.
   - Set the band and swirl speeds to 0 and neutralise the detail cloud textures.
   - Loses: the normal map (its `_NormalMap` layout differs from `_BumpMap`), colour variety beyond one ramp, and
     day/night difference (emission shows on both sides).
   - The P3 "hot Jupiter emissive multiplier" check is the same probe. **UNVERIFIED** (G5).
2. **An overlay shell.**
   - A child renderer of the scaled body with the same scaled mesh, scaled about 1.0005, and a stock additive shader
     (the coronas' `Legacy Shaders/Particles/Additive (Soft)`; `_TintColor` can fade it). It uses a generated glow
     texture.
   - It glows on both sides. It must copy the fader's state, because `ScaledSpaceFader` only drives its own renderer
     (`acs/ScaledSpaceFader.cs:163-219`).
   - Risks: z-fighting, and sorting against the AFG shell. **UNVERIFIED** (G6).
3. **Close-up (PQS) with stock shaders:** an additive particle material appended to each quad would multiply by the
   vertex colour, so the glow would be ∝ terrain colour on both sides. It would need a per-frame fade by
   `_PlanetOpacity`. Too hacky; not recommended.

### 2.3 What our own shaders need (the contract with stock components)

**Scaled overlay or replacement (on the scaled body or a child):**

| Property / need | Who writes or expects it | Source |
|---|---|---|
| `_Opacity` (fade near the body) | `ScaledSpaceFader`, through `r.material` every `Update`; it also disables the renderer below `fadeStart` and when smaller than about 1 px | `acs/ScaledSpaceFader.cs:163-219, 274-277` |
| `_ResourceMap` | the fader (`:223-235`), the resource overlay (`acs/OverlayGenerator.cs:1067`, `acs/CelestialBody.cs:2518`), the biome cheat's `HasProperty("_ResourceMap")` (`acs/KSP.UI.Screens.DebugToolbar.Screens.Cheats/BiomesVisibleInMap.cs:73-112`) | a replacement must declare it; a child overlay need not |
| `_localLightDirection` (object space) | `MaterialSetDirection`: `InverseTransformDirection(Sun.forward)` written through a property block every frame, **replacing any other block** | `acs/MaterialSetDirection.cs:55-74` |
| Unity light | the directional `Scaledspace SunLight`, culling mask layer 10, child of the Sun object | `acs/Sun.cs:115-123` |
| `_MainTex` (RGB + gloss A), `_BumpMap` (255, y, y, x), `_Color`, `_SpecColor`, `_Shininess`, `_rimPower`, `_rimBlend`, `_rimColorRamp` | `ScaledLooks` (P3) and Scatterer (§6) | keep the names and the texture layout |
| Quality | `MaterialBasedOnGraphicsSetting` is removed on Jool clones (P3), so we pick the material on `OnGameSettingsApplied` | `acs/MaterialBasedOnGraphicsSetting.cs:84-263` |

A **child overlay renderer** needs only its own glow texture, a fade copied from the parent (`renderer.enabled`,
`_Opacity`) and a light direction for night weighting. Its own property block does not clash with
`MaterialSetDirection`, which only writes the parent's.

**PQS overlay (recommended) or replacement:**

| Need | Source |
|---|---|
| Fade with `_PlanetOpacity` (0 near the ground, 1 at `fadeEnd`; which way the stock shader fades is UNVERIFIED, probe G4). Put the overlay material in `pqs.materialsForUpdates` so CBT writes it. | `acs/PQSMod_CelestialBodyTransform.cs:124-142` |
| Glow mask per vertex: `PGTerrainMod` requests `MeshUV4` and writes `u4`/`v4`. The colour, UV, UV2 and UV3.x channels are taken (§1.3). | `acs/PQS.cs:5145-5146, 5208` |
| Night weighting: Unity's local sun light, or `_sunLightDirection` where a `PQSMod_MaterialSetDirection` exists (not on Duna clones) | `acs/PQSMod_MaterialSetDirection.cs:15-47` |
| Attach per quad: append the material in `OnQuadCreate`/`OnQuadUpdate`, remove it in `OnQuadDestroy`. This is EVE's `MaterialPQS` pattern (`Utils/MaterialPQS.cs`, behaviour only). Stock `AssignQuad` resets `sharedMaterial` on reuse. | `acs/PQS.cs:1715-1740` |
| A full replacement would also have to reproduce: triplanar detail sampling on `uv`/`uv2`, the bands on vertex alpha, the steep texture on slope, aerial perspective from the globals and `_fogColorRamp`, `_floatingOriginOffset`, the four quality materials plus a fallback for SM < 3.0, and Scatterer's keyword toggles. That is why it is not recommended. | §1.1–1.3, §6 |

**Emission and HDR.** Values above 1 bloom only when TUFX turns HDR on. Otherwise they clamp. Design the glow to read
well at ≤ 1.

---

## 3. Rings

### 3.1 What Core already generates

- `RingData(InnerRadiusM, OuterRadiusM, ColorSeed)` in `Core/Systems/Records.cs:50-62`.
- `SystemGenerator.cs:191-193`: giants except mini-Neptunes, chance 0.5. Inner 1.25 R, outer 1.8–2.5 R, colour seed
  from stream 4 (`RingStream`).
- Moons start at ≥ 1.3 × the ring's outer radius (`SystemGenerator.cs:219`).
- **Dropped downstream.** `KspMapper` never reads `Rings`. `KspBodySpec`/`BodyAppearance` have no ring field, and the
  save codec stores none.
- The mapper keeps moon distances in parent radii (`KspMapper.cs:187`), so ring radii in parent radii stay consistent
  with moons after mapping.
- **Needed for P5:**
  - a `RingLook` in `BodyAppearance`: inner and outer in radii, a profile seed, opacity and colours;
  - the codec;
  - a `KspMapper.Version` bump;
  - two validator rules: ring inner above the atmosphere top (the giant AFG shell is at most 1.05 R, so 1.25 R is
    safe), and ring outer below every moon's periapsis minus its SOI;
  - a generated radial profile texture (for example 1024 × 2 RGBA32, about 11 KiB). It is cosmetic and stays out of the
    golden check.

### 3.2 How Kopernicus does it (behaviour, LGPL; nothing copied)

- **Object.** A GameObject named `<bodyName>Ring`, child of the body's scaled object, on its layer (10)
  (`RingLoader.cs:461-463, 502-503`; `Ring.cs:225-231`).
- **Mesh.**
  - An annulus with 128 steps by default, built in the parent's local units.
  - The vertex ring is emitted twice with opposite winding, so both faces draw with back-face culling.
  - UV runs radially, one texture row from the inner to the outer edge (`Ring.cs:192-245, 318-378`).
  - Options: tiled UVs, thickness, and inner/outer radius curves.
- **Default material: stock Unity shaders.** `Legacy Shaders/Transparent/Diffuse`, or `Unlit/Transparent` when unlit.
  The custom `Kopernicus/Rings` shader is opt-in (`useNewShader`, default false; `RingLoader.cs:193-197, 389-398`).
- **Sorting.** Ring queue 3010. The parent's `Atmosphere` child material is set to 3020, so the AFG shell draws after
  the ring (`Ring.cs:282-285`). That `AtmosphereFromGround` material is shared by every body (research 16 §5.1), so
  this changes all atmospheres' queue.
- **Rotation.** Locked to the body, or its own period, with a longitude of ascending node (`Ring.cs:576-617, 658-723`).
- **The custom shader adds** (`ringsShader.shader`):
  - Transparent queue, alpha blend, ZWrite On, Cull Back (`:58-71`);
  - phase-angle lighting plus a Mie forward-scattering term for back-lit views (`:236-288`);
  - the planet's soft shadow on the ring, from an analytic sphere-occlusion test against the sun position and radius
    that `Ring.Update` pushes each frame (`:172-223`; `Ring.cs:600-606`);
  - a fade-out when the camera is close (`fadeoutStartDistance` / `StopDistance` / `MinAlpha`, `:20-22, 280-282`);
  - distance-banded detail noise.
- **Ring shadow on the planet** is not Kopernicus. Scatterer finds `GameObject.Find(<name>+"Ring")`, reads the
  component's `texture` and `ringMr` fields by reflection and the material floats `innerRadius`/`outerRadius`, then
  shades the scaled planet with an extra eclipse material (`SkyNode.cs:1288-1313, 185-192`). It does this only for
  bodies it has configs for.

### 3.3 Design for a pool body

- **Scaled space only.** Rings exist only on giants, and giant slots have no PQS (research 16 §1.1). The ring and the
  giant share the scaled camera's depth buffer, so they sort correctly against each other at every altitude.
- **Local space is not needed.** Vessels draw in the local camera on top of everything in scaled space. The only
  artefact is a vessel flying *through* the ring plane, where ring parts in front of it draw behind it. Accept that.
- **Object.**
  - A child of the slot's scaled object, named `PGSlotNNRing`; Scatterer's lookup then finds it if a user ever
    configures that slot.
  - Built or destroyed at re-skin. Hidden with the slot, because the slot hides its scaled object.
  - It turns with the body (`ScaledMovement` copies the body rotation; research 16 §2.1). A radially symmetric texture
    hides that.
- **Size.** Mesh radii in parent-local units: `R_ring / 6000 / parent.localScale`. Rebuild when the radius changes.
- **Plane.** KSP bodies have no axial tilt; `BodyReskinner.cs:198-199` logs and ignores the generated tilt. The
  equatorial plane is then the system's reference plane, so rings are near edge-on from most orbits. A cosmetic tilt
  (Kopernicus allows one) would not match the spin axis or the moons' orbits. **Owner decision.**
- **Material, phase 1 (stock):** `Legacy Shaders/Transparent/Diffuse` with the generated profile (RGB colour, A
  density), queue 3010, and the AFG drawn after it.
  - It is lit by the `Scaledspace SunLight` (`acs/Sun.cs:115-123`). The two faces have opposite normals, so the unlit
    face is dark.
  - No planet shadow, no back-lit glow, no near-camera fade.
- **Material, phase 2 (own shader):** the same object.
  - Analytic planet shadow, from the light direction and the planet radius in ring-local units.
  - Forward scattering on the unlit side.
  - Proximity fade by camera distance.
  - ZWrite On, so the AFG (drawn later) does not paint over ring parts in front of the limb.
- **Fader.** `ScaledSpaceFader` hides the giant below about 1 px (`acs/ScaledSpaceFader.cs:203-219`) but not its
  children. A sub-pixel ring is harmless; hide it with the parent anyway, for map-view clutter.
- **Ring shadow on the planet:** an extra multiply material on the giant's scaled renderer at a queue just after
  opaque (Scatterer uses 2001). Own shader; low priority.

---

## 4. Scatter

### 4.1 How stock `PQSLandControl` scatter works

- **Land classes** [`acs/PQSLandControl.cs:105-171`]. Each class has:
  - altitude, latitude and longitude `LerpRange`s (start-start … end-end);
  - a coverage Simplex and a colour-noise Simplex;
  - colours;
  - `minimumRealHeight`, `alterRealHeight` and `alterApparentHeight`;
  - a list of `(scatterName, density)`.
- **Per vertex, height pass** (`:1201-1390`):
  - sets `vertColor = black` (`:1206`);
  - computes `vHeight = (vertHeight − R) / vHeightMax` (`:1226`), plus three global Simplex blends;
  - reads latitude and longitude from `sphere.sy/sx` (`:1242, 1269`); `VertexMapCoords` is required (`:1004`), which
    adds two `Math.Asin` per vertex;
  - weights each class (`:1296-1330`), and **can change the height** (`:1355-1380`).
- **Per vertex, colour pass** (`:1396-1541`):
  - only with `createColors` does it add class colours and write the band alpha (`:1428, 1541`);
  - with `scatterActive`, every class with weight > 0.05 adds
    `density × weight × (1/225) × Global_ScatterFactor` to that scatter's sum (`:1431-1481`).
- **Per quad.**
  - Scatter is active only at subdivision ≥ `maxLevel + |maxLevelOffset|` (`:301`, `:1154-1198`), with `createScatter`
    on and `PQS.Global_AllowScatter` set.
  - `OnQuadBuilt` hands each sum to `AddScatterMeshController` (`:1547-1600`), which computes
    `count = ⌊sum × densityFactor × quadArea / R / 1000 × maxScatter⌋`, capped at `maxScatter` (`:433`).
  - `quadArea = (2R)² · 2^−(L−1)` (`acs/PQ.cs:251-252, 318`), so the factor is `4R · 2^−(L−1) / 1000`: 5.0 on Duna at
    L = 9.
  - P3 scales `maxLevel` by log2(R / R_template), so this factor, and stock densities, carry over to re-skinned slots.
- **Scatter objects.**
  - One GameObject per (max-level quad, scatter type), on layer 15, parented to the sphere at the quad's position
    (`:559-614`; `acs/PQSMod_LandClassScatterQuad.cs:26-123`).
  - Each holds one combined mesh of `maxScatter` copies of the base mesh (a crossed quad when none is set). Positions
    are interpolated between the quad's own vertices, so rocks sit on the drawn surface (`:647-770`).
  - The mesh is built lazily in `OnQuadUpdate`, only when visible, when the sphere allows builds, and when the target
    speed is below the scatter's `maxSpeed` (200–1000 m/s) (`PQSMod_LandClassScatterQuad.cs:258-312`).
  - Shown and hidden with the quad's visibility (`:183-249`). Pooled: `maxCache` 512, grown by `maxCacheDelta` 32–64
    (`:414-440, 559-614`). Destroyed on sphere reset (`:1628-1646`).
- **No colliders** (research 15 §7). Breaking Ground ROCs have colliders, but they match `celestialBody.name`
  (`acs/PQSROCControl.cs:219`), so none appear on slots.
- **Random state.** `CreateScatterMesh` calls `UnityEngine.Random.InitState(seed + quadName.GetHashCode_Net35())`
  (`:650`), and every Simplex seeds through `Random.InitState` (`acs/Simplex.cs:154-176`). Both clobber the global
  `Random` on the main thread.
- **Settings.**
  - `PLANET_SCATTER` defaults to **false** and `PLANET_SCATTER_FACTOR` to 0.5 (`acs/GameSettings.cs:1203-1204`). They
    are copied into `PQS.Global_AllowScatter` and `Global_ScatterFactor` at `PQS.Start` (`acs/PQS.cs:726-739`).
  - Scatter shadows follow `CELESTIAL_BODIES_CAST_SHADOWS` (default true, `acs/GameSettings.cs:1186`;
    `acs/PQSLandControl.cs:923-969, 1045-1062`).

### 4.2 Stock scatter assets (reusable without new shaders)

| Body [LandControl pid] | Scatter | Mesh (vertices, triangles) | Material / shader | Per quad (`maxScatter`, `densityFactor`) |
|---|---|---|---|---|
| Duna [20403] | boulder, iceboulder | boulder (109, 184) | `red_cliff`, `snowboulder` (Standard-like: `_MainTex`, `_BumpMap`) | 20, 0.25 |
| Mun [20609], Tylo [20297] | Rock00 / boulder | boulder (187, 182) | `terrain_rock00` (MunBoulder) | 20, 1.0 |
| Minmus [20406] | IceBoulder, SnowBoulder | boulder (187, 182) | `KSP/Bumped Specular` | 20, 1.0 |
| Ike [20497] | boulder | boulder (152, 182) | `ikeScatter`, `KSP/Bumped` | 20, 1.0 |
| Gilly [20398], Bop [20228] | boulder | boulder (152–187) | `Legacy Shaders/Bumped Diffuse` | 20, 1.0 |
| Vall [20245] | boulder | vallScatter (174, 300) | `KSP/Scenery/Specular` | 20, 1.0 |
| Pol [20441] | boulder, stalactite | boulder, Cube (246, 420) | `Legacy Shaders/Diffuse Detail` | 20, 1.0 |
| Eve [20569] | boulder | boulder (152, 182) | `eve_scatter_rock`, `KSP/Bumped Specular` | 20, 0.25 |
| Eeloo [20040] | boulder | boulder (187, 182) | `snowboulder` | 20, 0.02 |
| Laythe [20557] | BrownRock | boulder (187, 182) | `scatter_rock_laythe` [resources pid 252] | 30, 1.0 |
| Kerbin [20620] | Tree00, Grass00, boulder, Pine00, cactus | mapletree (59), quad, boulder, pine (602), cactus (421) | `Terrain/PQS/Aerial Cutout`, Legacy cutout | 10–200 |

Most of these materials have a `_Color`, so instantiated copies can be tinted per body.

### 4.3 Cost

- **Per vertex** (LandControl enabled): two `Asin` for map coordinates, three global Simplex, plus one coverage
  Simplex per class. This was part of Duna's 7.6 µs/vertex stack (research 15 §8).
- **Per visible max-level quad and scatter type:** one draw call (plus shadow passes), and one combined mesh of
  `vertices × maxScatter`: 2 200–3 700 vertices for boulders, 30 000 for pines.
- **At most about 300 max-level quads** exist near a landed vessel (p3-results), so one or two scatter types cost up
  to 300–600 draw calls. Probe G8 measures it.
- **Memory:** about 32 B per pooled vertex. Each cache batch of 32 boulder objects is about 2–4 MB.

### 4.4 Options for pool slots, and what disabling LandControl means

**P3's choice.**
- LandControl is `modEnabled = false`, never destroyed (`PoolInjector.cs:316-338`).
- `SetupMods` still caches it as `PQS.PQSLandControl` (`acs/PQS.cs:4508-4520`), and
  `ResetLaunchsitePlacementRender` sets its `createColors = createScatter = true` on every `ResetSphere`
  (`acs/PQS.cs:1351, 1523-1541`). Harmless while it is disabled.

| | A. Re-enable the template's LandControl with generated classes | B. Our own `PGScatterMod` (recommended) |
|---|---|---|
| Driven by our biomes | No. Only through LandControl's own lat/lon/alt ranges and Simplex; it approximates our altitude bands at best | Yes: biome and slope sampled from `TerrainField` per quad |
| Colour and height safety | `createColors` must be forced false again after every reset (for example in `PGTerrainMod.OnSetup`); every `alterRealHeight`/`minimumRealHeight` must be 0, or physics heights leave the Core field | Never writes colour or height |
| Per-vertex cost | `Asin` ×2 + Simplex ×(3 + classes) | None (a few field samples per quad) |
| Determinism / global state | Clobbers `UnityEngine.Random` | Our own hash per quad; no global state |
| Meshes, materials, shaders | Stock | Stock (tinted copies) |
| Code | Data only | About 300 lines, mirroring the lazy, pooled, visibility-driven stock scheme |

- **B must also:**
  - follow `Global_AllowScatter`/`Global_ScatterFactor` and the shadow setting;
  - build only at max level and when the target speed is below a limit;
  - free everything on `OnSphereReset` and on re-skin.
- **Colliders:** stock has none. Adding them risks a rock appearing under a landed vessel after a reload or a terrain
  version change (p3-results' landed round trips). Recommend no colliders in P5; owner decision.

---

## 5. Our own shaders: the toolchain

### 5.1 Unity version and the Linux editor

- **Version:** 2019.4.18f1, changeset `3310a4d4f880`. Kopernicus's and Parallax's `ProjectVersion.txt` both pin it
  (release page: https://unity.com/releases/editor/whats-new/2019.4.18f1).
- **Support status:**
  - The 2019.4 and 2021.1 manuals label the Linux Editor "Support in Preview"; 2021.2 drops the label.
  - Listed distributions: Ubuntu 16.04/18.04 and CentOS 7, x64, GNOME on X11, Nvidia proprietary or AMD Mesa drivers.
  - CachyOS is outside that list. **UNVERIFIED** (E1).
- **Arch packages:**
  - AUR `unityhub` depends on `openssl-1.1` (Hub crashes without it) and `cpio`.
  - It lists `gconf` as optional, "Required by Unity 2019.4 or older".
  - AUR `unity-editor-lts` is 2019.4.24f1, not 18f1, so install 18f1 through the Hub (deep link
    `unityhub://2019.4.18f1/3310a4d4f880`) or from the tarball
    (`.../3310a4d4f880/LinuxEditorInstaller/Unity.tar.xz`, 1.77 GB; checked with a HEAD request only).
- **Modules** for the Linux editor, from the 2019.4.18f1 Linux component manifest:
  - Windows Build Support (Mono) and Mac Build Support (Mono), shipped as `.pkg` files that the Hub unpacks (hence
    `cpio`);
  - Linux Build Support (IL2CPP), Android, iOS, WebGL.
  - Linux standalone Mono support comes with the Linux editor.

### 5.2 Building Windows and macOS bundles from a Linux editor

- **Bundles are built per `BuildTarget`.** `BuildPipeline.BuildAssetBundles(path, …, target)` needs the target's build
  support module installed. One editor with windows-mono and mac-mono can build all three targets in one batchmode
  run, one after another.
- **Shader compilation:** D3D through FXC; GLSL, Metal and Vulkan through FXC then HLSLcc translation (2020.3 manual).
  Nothing in it needs Apple tools.
- **Evidence:**
  - game-ci's Ubuntu images `unityci/editor:ubuntu-2019.4.18f1-windows-mono-3` and `…-mac-mono-3` exist
    (also `-base-3`, `-linux-il2cpp-3`; tags 3, 3.2, 3.2.2).
  - KSPBuildTools builds `StandaloneWindows64` bundles on Ubuntu with them (§5.4).
  - A Mac bundle built on Linux that renders on Metal is not shown by any source we found. **UNVERIFIED** (E2, G11).
- **Graphics APIs per target** (set with `PlayerSettings.SetUseDefaultGraphicsAPIs(target, false)` and
  `SetGraphicsAPIs`, as KSPBT and Parallax do):

  | Bundle | APIs | Why |
  |---|---|---|
  | `-windows` (`StandaloneWindows64`) | Direct3D11, OpenGLCore | KSPBT's choice. Windows users on `-force-glcore` then need no cross-routing. The owner's Proton install runs D3D11 through DXVK and loads this bundle. |
  | `-linux` (`StandaloneLinux64`) | OpenGLCore, Vulkan | Native Linux KSP uses GL by default |
  | `-macosx` (`StandaloneOSX`) | Metal, OpenGLCore | Whether KSP 1.12.5 on macOS runs Metal or GL is still open (research 04 §7); both cost little |

- **Options:** `ChunkBasedCompression` (LZ4: fast load, used by KSPBT) and `DeterministicAssetBundle` (Parallax's
  2019 builder), so a rebuild with no change gives the same bytes (E4).

### 5.3 Headless builds

- **Native:**
  `Unity -batchmode -nographics -quit -projectPath unity/PGShaders -executeMethod PGShaders.BuildBundles.All -logFile -`.
  - The method builds three targets and writes `GameData/ProceduralGalaxies/Shaders/pgshaders-{windows,linux,macosx}.unity3d`.
  - Batchmode needs an activated licence on the machine (Personal through the Hub, once).
- **Docker fallback:**
  - The game-ci images above, run once per target. Each image carries a single module, so the Mac bundle comes from
    `mac-mono` and the Windows bundle from `windows-mono`.
  - A container needs its own licence activation (game-ci passes the `.ulf` contents). **UNVERIFIED** for local use (E3).

### 5.4 CI: KSPBuildTools `build-assetbundles` and licences

- **Inputs:** `unity-version` (default 2019.4.18f1), `project-dir` or `asset-files` + `assetbundle-name`,
  `output-dir` (`Bundle`), `build-method` (default `KSPBuildTools.AssetBundleBuilder.BuildBundles`).
- **Steps:**
  - caches the bundles and `Library/` by a hash of the project;
  - copies its builder into `Assets/KSPBuildTools/Editor/`;
  - runs `game-ci/unity-builder@v4` with **`targetPlatform: StandaloneWindows64`** hard-coded.
- **Builder:** sets the Windows64 APIs to {OpenGLCore, Direct3D11}; builds with `ChunkBasedCompression`; Windows only.
- **Secrets:** `UNITY_LICENSE` (contents of a Personal `.ulf`), `UNITY_EMAIL`, `UNITY_PASSWORD`. For Plus/Pro, game-ci
  uses `UNITY_SERIAL` instead.
  - game-ci still documents manual `.ulf` activation for Personal licences, done once in the Hub.
  - Hub 3.7+ no longer shows "Return license" for Personal licences.
- **For three platforms:** our own workflow calling `game-ci/unity-builder@v4` three times (one `targetPlatform` each,
  so each picks the matching image), with our build method building only that target. The KSPBT action cannot be
  pointed at Linux or macOS.
- **Recommendation:** build locally and commit the three bundles (they are small). Add CI later, as a check that
  rebuilds and compares, once the owner wants to store licence secrets. Owner decision.

### 5.5 How other mods pack and load bundles

| Mod | Bundles | Picks the bundle by | Loads | Builds with |
|---|---|---|---|---|
| Kopernicus | `kopernicusshaders-{windows,linux,macosx}.unity3d`, committed under `build/` | `Application.platform` only (`ShaderLoader.cs:45-73`) | `AssetBundle.LoadFromFile`, `LoadAllAssets<Shader>()`, `Unload(false)` | `AssetBundleCompiler.cs`: three menu items, `ForceRebuildAssetBundle`, default graphics APIs. Its repo also commits about 3 000 files of `Library/`, a counter-example. |
| Parallax-Continued | `-windows`, `-linux`, `-macosx` (`-unity6` infix for Unity 6), listed in `AssetBundleList.cfg` | platform; Windows on GL (OpenGLCore/ES) goes to `-linux`; unknown goes to linux (`AssetBundleLoader.cs:93-117`) | `LoadFromFileAsync`, then logs `!shader.isSupported` and compute shaders without `supportsComputeShaders` (`:137-154`) | `ShaderBundleBuilder.cs`: 2019 branch builds `StandaloneWindows` (32-bit), OSX, Linux64 with `DeterministicAssetBundle \| ForceRebuild`; the Unity 6 branch pins APIs |
| Scatterer | `scatterershaders-directx` / `-opengl` | Windows + D3D → directx, else opengl (research 04 §2.3) | `WWW(...).assetBundle`, `Unload(false)` | — |

**Our loader:**
- at startup, `Application.platform` picks the bundle (Windows → `-windows`, which carries GLCore too);
- `LoadFromFile`, `LoadAllAssets<Shader>()`, then keep the shaders in a dictionary by name;
- `Unload(false)`;
- check `shader.isSupported` ("true if the shader itself or any fallbacks setup in the shader are supported", Unity
  docs). If the bundle or a shader is missing or unsupported, keep the stock visuals and log once.

### 5.6 Variants and keywords

- `multi_compile` builds every keyword of a set; `shader_feature` builds only keywords in use at build time, plus the
  "none" variant (2019.4 manual).
- **For bundles, "in use" means materials or a ShaderVariantCollection inside the bundle** (2020.3 shader compilation
  page). We create every material at runtime, so:
  - use `multi_compile_local` for any keyword the plugin toggles (glow on/off, night weighting); local keywords cannot
    be overridden by global ones;
  - or ship a `ShaderVariantCollection` in the bundle.
- **Keep the sets small.** Variants multiply by keyword sets × graphics APIs × three platforms.
- **Use Unity's macros** (`UNITY_REVERSED_Z`, `UnityObjectToClipPos`); D3D11 and Metal use reversed Z (research 04
  §5.2).
- **Surface shaders** give ForwardBase, ForwardAdd and Deferred passes for free, which keeps Scatterer's pass
  splitting (§6) and the Deferred mod working.

### 5.7 Where the Unity project lives, and what stays out of git

```
unity/PGShaders/
  Assets/Shaders/*.shader, *.cginc      our own code (MIT); never copy Kopernicus, Scatterer or Parallax shaders
  Assets/Editor/BuildBundles.cs         builds the three targets with pinned graphics APIs
  Packages/manifest.json, packages-lock.json
  ProjectSettings/ (ProjectVersion.txt = 2019.4.18f1)
GameData/ProceduralGalaxies/Shaders/pgshaders-{windows,linux,macosx}.unity3d   built output
```

- **Ignore** (Unity's standard list, as Parallax uses): `Library/`, `Temp/`, `Obj/`, `Build/`, `Builds/`, `Logs/`,
  `UserSettings/`, `MemoryCaptures/`, and Unity-generated `*.csproj`/`*.sln` inside `unity/`.
  - Put these in `unity/PGShaders/.gitignore` so the root rules stay simple.
  - Keep `*.meta` files: Unity needs them for stable GUIDs.
- **Keep it out of the plugin build.** `ProceduralGalaxies.sln` must not reference the Unity project. Unity compiles
  its own scripts and ignores `Directory.Build.props`.
- **KSP Retooled** (Unity 6.7, research 08 A3b) would need a fourth set of bundles; Parallax already uses an
  `-unity6` infix.

---

## 6. Graphics settings and other mods

### 6.1 Settings our visuals must follow

| Setting | Stock effect | Our rule |
|---|---|---|
| `TERRAIN_SHADER_QUALITY` 0–3 | PQS material slot (§1.1); `highQuality*` fade and deactivate distances at ≥ 2 (`acs/ScaledSpaceFader.cs:111-160`, `acs/PQSMod_CelestialBodyTransform.cs:37-92`); gas-giant material at ≥ 1 (`acs/MaterialBasedOnGraphicsSetting.cs:163-254`); Kerbin's atlas at ≥ 3 | Fill all three donor quality slots; pick the giant material ourselves on `OnGameSettingsApplied` (P3 already removed the switcher) |
| `UNSUPPORTED_LEGACY_SHADER_TERRAIN` or SM < 3.0 | fallback material | Keep a stock fallback; skip overlays and the ring shader |
| `PLANET_SCATTER` (default off), `PLANET_SCATTER_FACTOR` (0.5) | `Global_AllowScatter`, `Global_ScatterFactor` | `PGScatterMod` follows both |
| `CELESTIAL_BODIES_CAST_SHADOWS` | scatter and PQS shadows (`acs/PQS.cs:1740`) | Same for our scatter |
| `TEXTURE_QUALITY` | `QualitySettings.masterTextureLimit` (`acs/GameSettings.cs:2967`) | Our generated mip-mapped textures are reduced like stock ones |

### 6.2 Scatterer, EVE, Parallax-Continued, Deferred, TUFX

- **Scatterer** (by body name; research 04 §5). For a body *with* a config it:
  - appends an eclipse material (queue 2001) to the scaled renderer;
  - splits material 0 into ForwardBase and ForwardAdd copies;
  - writes `_rimBlend`, `_rimPower`, `_SpecColor` and `_Shininess` on every scaled material, and may rewrite
    `_MainTex` if it is a `Texture2D`;
  - switches `AERIAL_ON` off on all five PQS materials;
  - reads `_PlanetOpacity` from `surfaceMaterial` (`SkyNode.cs:960-1070, 503-534`);
  - replaces the stock ocean.

  Our slots have no configs, so none of this happens. A user config keyed to `PGSlotNN` would follow the slot from
  system to system: warn (as 00-SUMMARY already plans). Keeping the stock property names and surface-shader passes on
  anything scaled keeps it working if it does happen.
- **EVE** (by `bodyName`):
  - clouds;
  - city lights, appended as an extra scaled material and as a per-quad PQS material (`MaterialPQS`);
  - an optional Terrain module that swaps `pqs.surfaceMaterial.shader` and the scaled shader for configured bodies
    (`Terrain/TerrainPQS.cs:93-133`).

  Same naming caveat. Our per-quad glow overlay uses the same append pattern, so the two can coexist on one quad.
- **Parallax-Continued:** replaces terrain and scaled shaders and adds GPU scatter for configured bodies. It is on the
  refused list (00-SUMMARY §4). Its scatter also needs compute shaders, which macOS GL lacks.
- **Deferred** (LGhassen): unknown shaders "render in forward". Our overlays and rings are transparent, so they are
  forward anyway. Donor materials keep whatever shader Deferred gave the stock material. **UNVERIFIED**; low priority.
- **TUFX:**
  - HDR bloom makes emission above 1 bloom (§2.3).
  - TAA on the scaled camera in map view (research 04 §2.5) can smear thin ring edges. Keep ring alpha soft.

---

## 7. Probes for P5 step 0

### In game (Almost-Stock under Proton, through the bridge)

1. **G1 Donor materials.**
   - Check: on a generated ice moon, instantiate Vall's three quality materials, assign them, call
     `ApplyTerrainShaderSettings` and `RebuildSphere`. Screenshot at 50 m, 1 km and 10 km, then repeat with Mun's set.
   - Decides: the donor library (§1.5) goes ahead. If the bands look wrong, map our alpha to the donor's limits.
2. **G2 Colour combine.**
   - Check: set all detail textures to flat 50 % grey, then white. Sweep `_tintColor.a` 0 → 1 and `_saturation`.
     Compare rendered colours with the vertex colour.
   - Decides: whether detail textures multiply the vertex colour, and whether `_tintColor.a` can neutralise a coloured
     donor. If it cannot, pick donors by colour family only.
3. **G3 Aerial perspective on Duna clones.**
   - Check: an airless generated moon and a blue-sky world from 5–30 km, with `AERIAL_ON` vs `OFF` and Duna's
     `desert_atmogradient` vs a generated ramp.
   - Decides: whether to ship the fog-ramp and keyword fix as a P3 follow-up before P5.
4. **G4 Fade directions and queues.**
   - Check: log `renderQueue` of the AFG, scaled and terrain materials. Override `_PlanetOpacity` (0, 0.5, 1) on a
     slot's `surfaceMaterial`, and `_Opacity` on its scaled material.
   - Decides: how our overlays must fade, and the ring and AFG queue values.
5. **G5 Gas Giant shader as a lava world** (also P3's hot-Jupiter check).
   - Check: on a lava slot's scaled renderer, a Gas Giant material with a generated intensity pattern and an
     orange-to-black ramp; speeds 0; `_SurfaceColourIntoEmissiveMultiplier` 0, 0.5, 1. Look at the night side, the day
     side and the fade.
   - Decides: whether it is the interim scaled lava glow. If the night side stays dark, use G6 or wait for our shader.
6. **G6 Additive overlay shell.**
   - Check: a child renderer with the scaled mesh at 1.0005 and the corona additive shader with a glow texture. Look
     for z-fighting, AFG sorting and fader sync in flight, map view and the Tracking Station.
   - Decides: the alternative interim glow; it is also a dry run for our overlay object.
7. **G7 Stock-shader ring.**
   - Check: an annulus child `PGSlotNNRing` on a giant slot with `Legacy Shaders/Transparent/Diffuse`, queue 3010, AFG
     3020. Look at both faces, sorting against the giant and the AFG, the camera in the ring plane, an orbit inside the
     ring, and map view.
   - Decides: whether phase 1 rings ship, and how urgent the ring shader is.
8. **G8 Scatter cost baseline.**
   - Check: stock Duna with scatter on (factor 0.5 and 1.0). Count scatter objects, draw calls and frame time at 300 m.
     Then enable a slot's LandControl with one generated class (no colour, no height) and watch its colours across
     `RebuildSphere`.
   - Decides: the density budget for `PGScatterMod`. It also confirms option A's `createColors` reset problem.
9. **G9 Settings round trip.**
   - Check: with a system materialized, change terrain quality 3 → 0 → 3 and toggle scatter in the SETTINGS scene.
     Check the slot materials and fog ramps survive; count materials before and after for leaks.
   - Decides: whether we must re-apply on `OnGameSettingsApplied` and destroy stray clones.
10. **G10 Graphics device log.**
    - Check: log `SystemInfo.graphicsDeviceType` and version under Proton, Proton with `-force-glcore`, and native Linux
      KSP if available. Also macOS if a tester exists.
    - Decides: the API list per bundle (§5.2) and the macOS open question.
11. **G11 Bundle smoke test.**
    - Check: load a one-shader test bundle on each available platform/API; check `isSupported` and that a test quad
      renders (not magenta).
    - Decides: the toolchain is good before any real shader work.

### In editor

1. **E1 Editor on CachyOS.**
   - Check: install 2019.4.18f1 with the Windows Mono and Mac Mono modules through the Hub (`openssl-1.1`, `gconf`,
     `cpio`); open an empty project; run one batchmode build.
   - Decides: native builds. If the editor does not run, use the Docker images (E3).
2. **E2 Three targets from one editor.**
   - Check: build `StandaloneWindows64`, `StandaloneLinux64` and `StandaloneOSX` bundles with pinned APIs. Read the
     build log for compiled programs per API (d3d11, glcore, vulkan, metal).
   - Decides: one-run builds and the final API lists.
3. **E3 Docker fallback.**
   - Check: the same build in `unityci/editor:ubuntu-2019.4.18f1-{windows-mono,mac-mono,base}-3` with a Personal
     licence file.
   - Decides: the fallback path and the shape of a later CI workflow.
4. **E4 Deterministic output.**
   - Check: build twice with `DeterministicAssetBundle | ChunkBasedCompression`; compare hashes.
   - Decides: whether committed bundles can be checked by CI with a rebuild-and-compare.
5. **E5 Runtime keywords.**
   - Check: one shader with a `shader_feature_local` and a `multi_compile_local` keyword, no material in the bundle;
     toggle both at runtime in G11.
   - Decides: confirms the `multi_compile_local` rule (§5.6).

### Open questions for the owner

- **Ring plane:** equatorial (consistent, often edge-on) or a cosmetic tilt?
- **Rings on hot Jupiters:** keep them? The generator allows them today.
- **Bundles:** commit the built bundles, or build them in CI with Unity licence secrets?
- **Scatter:** our scatter follows stock's default (off). Should colliders be on large rocks?
- **macOS:** is there a Mac tester? Without one, the macOS bundle ships untested.
- **Lava glow:** use a stock-shader interim (G5 or G6), or wait for our overlay shader?
