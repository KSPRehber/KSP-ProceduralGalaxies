# Looks research: close-up ground detail for generated planets (Parallax-like, our own)

Written for the looks phase (`docs/looks-plan.md`) from an ILSpy decompile of KSP 1.12.5 `Assembly-CSharp.dll`
(regenerate with `ilspycmd -p -o acs <KSP>/KSP_x64_Data/Managed/Assembly-CSharp.dll`; cited `acs/File.cs:line`), the
repo at `p5-plan` 2b3ebfd, and Parallax Continued's public source (read for behaviour only). No plan is built on this
report yet.

KSP 1.12.5 (Unity 2019.4.18f1). Read-only research, 2026-12-04.

## Summary

### Findings
1. **Parallax Continued is four things:** a tessellating terrain shader (biplanar textures, four sets by altitude and
   slope, two distance-blended tiling scales, displacement within about 30 m), a per-quad material swap from a stock
   `PQSMod`, Burst-job subdivision of the nearest quads, and a compute-shader scatter system with three LODs, indirect
   instancing and colliders near vessels (§1).
2. **It cannot be reused, only learned from.** Kopernicus is a hard dependency throughout (config parser, on-demand
   textures, biome maps), configs are hand-made per named body, and the README says "All Rights Reserved" (§1.3, §1.5).
3. **It is a D3D11 mod in practice:** it refuses systems without compute and async readback, sends Linux users to
   Proton with D3D11 and Mac users to CrossOver (§1.7). Its stock texture packs are 3 GB of zips (§1.6).
4. **Our slots already hand a shader everything it needs:** our colour and band per vertex, custom normals in planet
   axes, slope in uv2.y, glow in uv4.x, and a per-slot material path (`SlotTerrainMaterials`) that stock quality
   switching, CBT fading and Park already handle (§2.1–2.2).
5. **Stock's triplanar coordinates are float planet positions:** 6 cm steps at 600 km, 25 cm at our 3 000 km maximum.
   A per-quad wrapped coordinate written in double fixes that with no per-frame work (§2.3).
6. **A replacement shader must keep a short contract:** `_PlanetOpacity` fade, opaque depth for the ocean, a shadow
   caster (Scatterer's depth comes from it), the `AERIAL` keywords Scatterer switches, a deferred pass, and the stock
   materials as fallback (§2.5).

### Recommendations
- **Tier 1, our own ground shader** on the slot's high and ultra materials, all APIs: four texture families per
  surface style, biplanar, two log-distance scales, height blending, normal maps, emission for lava. Stock donors stay
  in the lower quality slots and as the fallback (§3.1, §4.1).
- **Textures generated in Core** (tileable, neutral, cached under `PluginData`), no shipped files to start; CC0 sets
  are an option if the owner wants photo-real rock (§3.4).
- **Tier 2, near scatter** of pebble and gravel clumps by CPU-placed `DrawMeshInstanced`, beside today's boulders
  (§3.3).
- **Tier 3, optional tessellation** later, D3D11/Vulkan/OpenGL 4.1+, decimetres within tens of metres (§3.2).
- **Not:** parallax occlusion mapping, compute scatter, CPU subdivision, anything on stock bodies.
- **First:** step 0's probes with a one-shader test bundle (§5.1), then Core families with preview sheets for the
  owner's taste before shader work (§4.2).

## Sources and method

- **Stock code.** `acs/X.cs:N` is line N of the raw ILSpy output (decompiler noise such as `switch (5)` ignored).
  Earlier facts from research 15 and 20 are cited by section, not re-derived.
- **Our code** at `p5-plan` 2b3ebfd: `src/ProceduralGalaxies/Pool/PGTerrainMod.cs`, `PGScatterMod.cs`,
  `ScatterAssets.cs`, `PGGlowMod.cs`, `SlotTerrainMaterials.cs`, `PoolInjector.cs`,
  `src/ProceduralGalaxies/Rendering/ShaderLibrary.cs`, `unity/PGShaders/Assets/Shaders/PGGlowPQS.shader`, and Core
  `Surface/TerrainField.cs`, `SurfaceGenerator.cs`, `SurfaceStyle.cs`, `ScatterRules.cs`, `SurfaceTextures.cs`,
  `Imaging/Dxt.cs`, `Ksp/KspMapper.cs`.
- **Parallax Continued** (Gameslinx/Parallax-Continued), commit `ea7ca0b9` (2026-11-14), which is the 1.1.2 release
  commit. Read through `gh api` and raw files into the session scratchpad, plus the wiki pages and the 1.1.2 release
  zip listing. Cited as `PX/<path>:line`, where `PX/` is the repo root.
  - **Licence.** The repo has no licence file; its README ends with "License: All Rights Reserved - Excludes
    bingus.dds" (`PX/README.md:77-79`). So we read it to learn techniques and numbers. **No code, shader code, config
    tables or assets are copied**, and nothing below should be read as a recipe taken from it. Property names are
    quoted only to identify what a file does.
- **Scatterer** `c2d0b0f2` (GPL-3), one file for its depth texture use (behaviour only).
- **Web:** Unity 2019.4 manual pages (shader compile targets, surface-shader tessellation), the ambientCG and Poly
  Haven licence pages. Links in "Sources".
- **Legend.** **UNVERIFIED** means only an in-game or in-editor test can settle it; each has a probe in §5.

---

## 1. What Parallax Continued does

### 1.1 In short
- A **replacement terrain shader** with hardware tessellation, displacement, biplanar texturing, four texture sets
  (low, mid, high by altitude; steep by slope) and two tiling scales blended by distance.
- A **per-quad material swap** from a `PQSMod`, plus **CPU subdivision** of the nearest max-level quads.
- A **GPU scatter system**: compute shaders place objects on each quad, cull them and sort them into three LODs; drawn
  with `Graphics.DrawMeshInstancedIndirect`; colliders for some objects near vessels.
- Everything is keyed by body name and configured per body in `ParallaxTerrain` / `ParallaxScatters` nodes, with
  hand-made texture sets. The stock texture packs are 1.9 GB (terrain) and 1.1 GB (scatter) as zips (§1.6).
- It needs compute shaders and async GPU readback. On Linux it is supported under Proton with D3D11; on macOS only
  through CrossOver's D3DMetal (§1.7).

### 1.2 Terrain shader (`PX/Assets/Shaders/Terrain/Parallax.shader`)
- **Passes:** ForwardBase (`:83-117`), ShadowCaster (`:291-306`), ForwardAdd (`:410-426`) and Deferred (`:612-655`).
  Every pass, the shadow caster included, has its own hull and domain stage, so shadows and the depth texture see the
  displaced surface.
- **No `#pragma target`.** Unity adds the tessellation requirement itself when a hull/domain stage is present (Unity
  manual, "Shader compile targets"). That is shader model 4.6 class: D3D11 FL11, OpenGL 4.1+, Vulkan. The same page
  lists Metal for 4.6 but "not hull or domain stages"; whether a hull/domain shader like this one runs on Metal in
  2019.4 is **UNVERIFIED** (Parallax ships macOS bundles but tells Mac users to run D3DMetal, §1.7).
- **Fade by alpha.** The colour passes use `Blend SrcAlpha OneMinusSrcAlpha` (`:85`, `:412`) and return alpha
  `1 − _PlanetOpacity` (`:282`, `:603`). So Parallax fades the local terrain out by blending, using KSP's fade-out
  amount, which matches what P5 step 9 measured (0 on the ground, 1 by 250 km).
- **Variants** by `multi_compile_local` (`:96-99`, `:634-638`):
  - six texture-set variants: one band only (low, mid or high), two neighbouring bands, or all three;
  - influence mapping, height ("advanced") blending, emission, and ambient occlusion (deferred pass only).
- **Tessellation** (`PX/Assets/Shaders/Terrain/ParallaxUtils.cginc`):
  - a patch is culled (factor 1) when all three corners are outside the frustum or it faces away (`:41-72`);
  - each edge's factor is its **screen-space length in pixels** divided by a target edge length, scaled down to 1 by
    camera distance at `_MaxTessellationRange`, and capped by `_MaxTessellation` (`:83-91`; `Parallax.shader:160-167`);
  - global defaults: cap 64, edge length 4 px, range **30 m**, advanced blending on, AO on
    (`PX/Mod Source/Parallax/Tools/Common.cs:99-113`).
- **Displacement** (`ParallaxUtils.cginc:114-121`; `Parallax.shader:180-207`):
  - along the interpolated normal, from a four-channel displacement map (one channel per texture set), blended by the
    same band and slope weights as the colour;
  - scaled by `_DisplacementScale` (property range 0–0.3, `Parallax.shader:44`) and by the current tiling scale, and
    faded to zero at the tessellation range. So it is metre-scale relief within about 30 m of the camera.
  - **Visual only.** Colliders keep using the PQS quad mesh (§1.3).
- **Texture coordinates** (`PX/Assets/Shaders/Includes/BiplanarFunctions.cginc`):
  - **biplanar** mapping: two projections per sample, the dominant and the second axis of the normal, not three
    (`:52-66`);
  - coordinates are **world position plus `_TerrainShaderOffset`**, times `_Tiling` (`:72-80`). The C# side sets
    `_TerrainShaderOffset` each frame from stock's `FloatingOrigin.TerrainShaderOffset`, plus `_PlanetOrigin` and
    `_PlanetRadius` (`PX/Mod Source/Parallax/RuntimeOperations.cs:143-153`);
  - **two tiling scales** from `log2(distance)`: the scale doubles in steps with distance and the two nearest steps
    are blended (`BiplanarFunctions.cginc:72-80`). This hides repetition and keeps detail at every distance;
  - gradients are taken from the world position and rescaled, to avoid a seam where the scale steps (`:45-58`).
- **Bands and slope are computed in the shader**, not read from vertex data:
  - altitude = distance from `_PlanetOrigin` minus `_PlanetRadius`, against per-body start/end altitudes in metres
    (`ParallaxUtils.cginc:150-162`);
  - slope = dot(up, normal) through a power, contrast and midpoint (`:129-138`);
  - "advanced blending" uses the displacement maps as height masks, so a band boundary follows the texture's relief
    (`:164-194`).
- **Colour:** the texture is multiplied by the PQS vertex colour, except where an **influence map** keeps the texture's
  own colour (wiki "Terrain Textures", influence map section). That is the same multiply stock uses (P5 step 0, G2).
- **Lighting** is its own: a power on N·L (`_Hapke`), specular, Fresnel and the reflection probe in forward
  (`PX/Assets/Shaders/Includes/ParallaxGlobalFunctions.cginc:62-68`, `:149-153`).
- **Per texture set:** `_MainTex*` (albedo, gloss in alpha, DXT5) and `_BumpMap*` (DXT5nm, or DXT5 with emission in
  alpha), plus one shared displacement map and one influence map (RGBA = low, mid, high, steep) (wiki "Terrain
  Textures", texture table). A comment in the shader counts 16 texture samples for the four sets
  (`Parallax.shader:238`).

### 1.3 How it hooks into PQS
- **A stock `PQSMod` subclass**, `PQSMod_Parallax : PQSMod` (`PX/Mod Source/Parallax/PQS Mods/ParallaxPQSMod.cs:17`),
  added to a body through a Kopernicus `ModLoader` with parser attributes (`:113-125`, `using Kopernicus...` at
  `:1-5`). The mod itself only uses stock callbacks.
- **Per-quad material.** In `OnQuadBuilt` (`ParallaxPQSMod.cs:62-80`) it makes a `TerrainShaderQuadData` per quad
  (`.../TerrainShaderQuadData.cs:13-15`) that:
  - picks one of six body materials from the quad's `meshVertMin/Max` against the band altitudes, so a quad samples
    only the bands it spans (`:140-196`);
  - sets `quadMeshRenderer.sharedMaterial` and reflection-probe blending (`:197-201`);
  - leaves `pqs.surfaceMaterial` alone. It copies `_PlanetOpacity` from it into a global every frame
    (`RuntimeOperations.cs:149-153`).
- **CPU subdivision near the camera.** For max-level quads within about one quad width, a Burst job subdivides the
  quad into a **separate render mesh**; "PQS keeps writing to quad.mesh, which the collider and scatters also use"
  (`TerrainShaderQuadData.cs:108-138`, comment at `:123`; jobs in `.../Advanced Subdivision/JobifiedSubdivision.cs`).
  Per body `subdivisionLevel` / `subdivisionRadius` (wiki "Prerequisites"; stock values 5–8 levels within 350–700 m,
  `PX/Assets/Parallax_StockTerrainTextures/_Configs/IncreaseSubdivisionCount.cfg:11-157`). The same file raises a
  body's `maxLevel` (`:31`).
- **Harmony patches** on stock: `PQS.UpdateQuadsInit` to detect the body being built (`.../Harmony Patches/PQSStartPatch.cs`),
  `PQ.SetVisible` to start scatter on newly visible max-level quads (`QuadVisibilityPatch.cs:11-41`), and a KSC
  normals fix for Deferred (`DeferredKSCNormalsPatch.cs:7-25`). The KSC ground has its own shader
  (`PX/Assets/Shaders/Terrain/KSCTerrain.shader`).
- **Kopernicus is everywhere else:** the assembly declares a hard dependency (`PX/Mod Source/Parallax/ConfigLoader.cs:17`);
  18 source files import Kopernicus namespaces (config parser, `OnDemand` texture loading, `KopernicusCBAttributeMapSO`
  for biome maps at `.../Scatter System/ScatterManager.cs:145-150`, scaled-space patches). Configs are looked up by
  `quad.sphereRoot.name` (`TerrainShaderQuadData.cs:47`).

### 1.4 Scatter system
- **Placement on the GPU, per quad.** When a quad is built, its vertices, normals, colours, UVs and directions are
  uploaded to compute buffers (`.../PQS Mods/ScatterSystemQuadData.cs:94-116`). Kernel `Distribute`
  (`PX/Assets/Shaders/Scatters/TerrainScatters.compute:4-11`) samples points on the quad's triangles and keeps one if
  a random draw passes spawn chance × density × altitude × slope × the vertex's allow-scatter flag, and a noise cut-off
  (`:204`). Noise modes: simplex, cellular, polka-dot; an optional "block map" stops scatter inside buildings. Biomes
  come from a biome-index texture (`ScatterData.cs:116`).
- **Culling and LODs every frame.** Kernel `Evaluate` (`TerrainScatters.compute:14-17`, `:271-366`) frustum- and
  range-culls the stored positions and appends each survivor to one of three LOD buffers.
- **Drawing.** Three `DrawMeshInstancedIndirect` calls per scatter type (one per LOD), shadows on, layer 15
  (`.../Scatter System/ScatterRenderer.cs:396-398`), from `Camera.onPreCull` (`ScatterManager.cs:36`). On D3D11 it
  draws once; on every other API once per flight camera (`ScatterManager.cs:236-248`), because KSP splits the local
  camera there (research 18 §1.4).
- **Readback.** The object count comes back with `AsyncGPUReadback` (`ScatterData.cs:275-278`); a synchronous path
  exists for systems without it (`:321-352`).
- **Colliders.** For collideable types on max-level quads (`ScatterData.cs:519-522`), positions are read back and a
  Burst job near each vessel (by position and velocity) spawns pooled `MeshCollider`s using the LOD1 mesh
  (`.../Collision System/CollisionManager.cs:86-100`, `:537`). A global `collisionLevel` (default 2) picks which
  types collide (`Common.cs:117-133`).
- **Budgets per type**, for example the Mun's "TinyRocks": up to 200 / 750 / 2 000 objects in LOD0/1/2, range 50 m,
  LODs at 15 m and 30 m, frustum culling from 10 m (`PX/Assets/Parallax_StockScatterTextures/Configs/Mun.cfg:7-90`).
  The Mun has 7 scatter types, Kerbin 27, with biome blacklists by biome name. Global density and range multipliers
  (default 1) scale everything (`Common.cs:117-133`).

### 1.5 What it needs per body
- A `Parallax` PQS mod entry (Kopernicus patch), a `ParallaxTerrain` body node (four texture sets, displacement and
  influence maps, band altitudes in metres, slope and lighting values; wiki "Terrain System Config Setup"), and a
  `ParallaxScatters` body node per scatter type (model paths, material, distribution noise, LOD models, biome lists).
- All of it is keyed by body name and hand-tuned for a known planet. Nothing in it can describe a body that changes
  at runtime.

### 1.6 Performance and size
- **No documented frame-time target** in the README or wiki. The controls are the settings above: tessellation cap,
  edge length and range; scatter density and range multipliers; per-type object caps; collision level.
- **Download size** (GitHub release assets): the core is 61 MiB (1.1.2), of which the per-platform shader bundles are
  2–6.5 MiB each; the stock texture packs are **1 898 MiB** (terrain), **1 116 MiB** (scatter) and 234 MiB (scaled
  planets) as zips (releases 1.0.3–1.1.1).
- **UNVERIFIED:** actual GPU cost. Our own budget has to be measured (§5).

### 1.7 Graphics APIs
- Separate bundles per platform and for Unity 6 (`-windows`, `-linux`, `-macosx`, `-unity6-*`) for terrain, scatter,
  compute, scaled and debug shaders (release zip listing).
- At start it logs a system **without compute shaders or async GPU readback** as "not capable of running Parallax"
  (`PX/Mod Source/Parallax/Debugging/ParallaxSystemInfo.cs:23-48`), and logs macOS on OpenGL as unsupported, pointing
  to CrossOver with D3DMetal (`:50-52`).
- README: Linux users run KSP "using Proton and use DX11"; Mac users through CrossOver (`PX/README.md:34-46`).
- So in practice Parallax is a **D3D11 mod**. Native Linux OpenGL and macOS are not supported paths.

### 1.8 What we take from it (ideas, not code)
- Biplanar sampling and log-distance tiling steps are cheap, proven ways to get detail at every distance.
- Computing bands and slope in the shader removes any CPU cost, but needs true altitudes; our field already gives a
  normalised band per vertex.
- Picking a cheaper material per quad from its height range saves texture samples.
- Tessellated displacement is limited to about 30 m around the camera and needs a ShadowCaster pass with the same
  displacement.
- GPU scatter is what makes grass and pebbles possible, and it is also what ties Parallax to compute and D3D11.

## 2. What KSP and our PQS give us

### 2.1 The stock terrain shader family (from research 15 §10 and 20 §1.2)
- Four quality slots plus a fallback per PQS; `ApplyTerrainShaderSettings` picks one by `TERRAIN_SHADER_QUALITY`
  (`acs/GameSettings.cs:557`), clones it into `surfaceMaterial`, and forces the fallback below shader model 3.0
  (`acs/PQS.cs:836-987`).
- Non-Kerbin bodies use `Terrain/PQS/PQS Triplanar Zoom Rotation` at high (ultra is empty and falls to high),
  `PQS Main - Optimised (With Fast Blend)` at medium, one of four shaders at low depending on the body (research 20
  §1.5), and `Sphere Projection SURFACE QUAD (Fallback)`.
- What they offer: triplanar detail textures for a **low, mid and high band** (`_lowTex`, `_midTex` with
  `_midBumpMap`, `_highTex`), a **steep texture** with a normal map, near/far tilings and a "zoom" blend
  (`_factor`, `_factorBlendWidth`, `_factorRotation`), colour adjustments, aerial-perspective fog (`AERIAL_ON`,
  `_fogColorRamp`, the `_globalDensity`... globals) and the fade (`_PlanetOpacity`). Keywords `HIGH_`, `LOW_` and
  `STEEP_TEXTURING_ON/OFF`.
- The detail texture **multiplies** the vertex colour (P5 step 0, G2). Only the mid and steep sets have normal maps.
  **No displacement, no emission** (research 20 §2.1), no per-pixel slope or band blending by height maps.
- The compiled shaders are not readable, so the exact band, zoom and fog maths is **UNVERIFIED**.
- P5 step 1 already gives each slot copies of a stock **donor** body's materials (`Pool/SlotTerrainMaterials.cs:28-120`):
  Mun, Tylo, Ike, Dres, Duna, Vall, Minmus, Moho or Laythe, with bands matched to our alpha (`:168-175`), `AERIAL`
  by air and a generated fog ramp (`:96-102`, `:189-205`). That is today's close-up look: stock textures at no
  memory cost, but nine donor looks (14 possible), two normal-mapped layers and no relief below the vertex spacing.

### 2.2 What the PQS hands a terrain shader on our slots
| Channel | Content on a pool slot | Writer |
|---|---|---|
| vertices | **quad-local**, small floats; the quad transform sits at `positionPlanet` with identity rotation, so quad-local axes are the planet's axes | `acs/PQS.cs:5118-5124`; `acs/PQ.cs:256-277` |
| normals | our terrain's custom normals (object space = planet axes) | `MeshCustomNormals`, `PGTerrainMod.cs:40` |
| colour RGBA | our palette colour; alpha = normalised height band 0–1 | `PGTerrainMod.cs:63`; `TerrainField.cs:199-258` |
| uv, uv2.x | planet-relative position x, y, z as **float metres** | `acs/PQSMod_UVPlanetRelativePosition.cs:10-35` |
| uv2.y | slope, 1 − dot(up, normal) | same, `:18`, `:43` |
| uv3.x | altitude ratio, only where the template has `AltitudeUV` (Laythe-class ocean slots) | `acs/PQSMod_AltitudeUV.cs:20-65` |
| uv4.x | lava/caldera glow mask; uv4.y is free | `PGTerrainMod.cs:42`, `:64-65` |
| tangents | **none** (no mod asks for `MeshBuildTangents`) | `acs/PQS.cs:61-76`, `:4721-4744` |

- **Material per quad.** `AssignQuad` sets `sharedMaterial = surfaceMaterial` (a per-quad copy only if a mod asks for
  `UniqueMaterialInstances`), shadows from `CELESTIAL_BODIES_CAST_SHADOWS`, reflection probes off, and the PQS
  GameObject's layer (`acs/PQS.cs:1715-1780`). Our glow overlay already appends a second material per quad
  (`PGGlowMod.cs:48-58`).
- **Fade.** CBT writes the fade float (`_PlanetOpacity`, a fade-out amount) into `surfaceMaterial` and every material
  in `materialsForUpdates` (`acs/PQSMod_CelestialBodyTransform.cs:124-142`, `:190-209`).
- **Floating origin.** `FloatingOrigin.TerrainShaderOffset` accumulates every non-Krakensbane origin shift and is
  published as the global `_floatingOriginOffset` (`acs/FloatingOrigin.cs:121-164`, `:820`). It is reset when the
  body is far or out of view (`:960-995`; `acs/PQSMod_CelestialBodyTransform.cs:117`; `acs/Vessel.cs:7967`). Parallax
  builds its world coordinates on it (§1.2).
- **Vertex spacing at max level** is 44–114 m on the templates (research 15 §10). Everything smaller than that is
  texture or tessellation; colliders use the quad mesh at max level only (research 15 §7).

### 2.3 Float precision of planet coordinates
- The stock triplanar input is the planet-relative position in float (table above). A float near radius R has a step
  of R·2⁻²³ to R·2⁻²⁴: about **0.06 m at 600 km** and **0.25 m at 3 000 km**, our largest solid radius
  (`Core/Ksp/KspMapper.cs:43`) [derived].
- The GPU interpolates those values in float too, so up close a texture tiled every metre or two is sampled on a
  6–25 cm staircase. **UNVERIFIED** visually (probe P3).
- Two cures:
  1. **Parallax's:** camera-relative world position plus `_floatingOriginOffset`. Small numbers near the camera, but the
     coordinates are world-fixed, not planet-fixed: they slide wherever the planet turns in world space (above
     `inverseRotThresholdAltitude`, default 15 km or the atmosphere top, `acs/CelestialBody.cs:243`, `:464-475`), and
     they jump at each offset reset.
  2. **Ours (proposed):** in `OnQuadBuilt`, write per vertex `frac(positionPlanet / P)·P + localVertex` in double, then
     store it as float. P is a power of two that every tiling period divides (for example 4 096 m). Two quads that
     share an edge then differ by a whole multiple of P, which no texture can see, and the values stay below about P
     plus a quad's size. Planet-fixed, no per-frame work. It needs a channel: uv4.yzw as a float4 UV through
     `Mesh.SetUVs`, written after the PQS has assigned its own channels (§4.1). A quad far from the camera is large,
     so its local offsets are large too, but the tiling there is coarse as well. The distance-scaled tiling must stop
     growing at P, or far quads show seams; the detail has faded out well before that.

### 2.4 Where our own terrain shader can go in
| Hook | How | Good | Bad |
|---|---|---|---|
| **A. Per-slot quality materials** (recommended) | `SlotTerrainMaterials` already makes per-slot copies; set our shader on the high/ultra copies, keep the donor's stock material in low/medium/fallback | Stock picks it with the quality setting; CBT fades it; `ApplyTerrainShaderSettings`, Park and the settings round trip already work | One material per slot: variants by keyword per slot, not per quad |
| B. Per-quad `sharedMaterial` (Parallax) | set in `OnQuadBuilt` | Cheaper variant per quad by height range | Stock reassigns on reuse (`acs/PQS.cs:1734`); we must put the fade into each material or a global |
| C. Per-quad overlay (our glow pattern) | append a second material | Keeps the stock shader | Doubles terrain draws; can only add or multiply colour, cannot bend lighting with normal maps or displace |

### 2.5 What a replacement must keep working
- **Fade:** read `_PlanetOpacity`; draw opaque at 0 and hand over to scaled space by 1. Parallax blends by alpha in
  the opaque queue (§1.2). How stock does it is **UNVERIFIED** (probe P4).
- **Ocean:** the ocean is a child PQS with its own material (research 15 §5), untouched. Our terrain must stay opaque
  geometry (queue 2000) and write depth so the ocean sorts over it.
- **Shadows and the depth texture:** a `ShadowCaster` pass that applies the same displacement. Scatterer turns on the
  camera depth texture (`Scatterer/scatterer/Utilities/Camera/DepthPrePassMerger.cs:29-40`), which Unity's forward
  path renders with the shadow-caster pass, so its atmosphere and ocean read our displaced depth from there.
- **AERIAL:** Scatterer switches `AERIAL_ON` off on all five PQS materials of bodies it configures
  (research 22 §5, `SkyNode.cs:1001-1072`), and since looks step C2 it configures our slots. Our shader should honour
  the same `AERIAL_ON/OFF` keywords and the same globals, so stock fog shows without Scatterer and none with it.
- **Lighting:** Unity's local sun light (forward base + add, real-time shadows). A surface shader gives forward and
  deferred passes for free; the Deferred mod then needs nothing special (**UNVERIFIED**, probe P8).
- **Quality and fallback:** keep stock materials in the lower slots and the fallback, so "Terrain Detail" low or
  medium, a missing bundle or an unsupported shader (`ShaderLibrary.Get` returns null, `ShaderLibrary.cs:37-40`) all
  fall back to today's donor look.
- **Overlays:** EVE city lights and our lava glow append materials per quad. They are not tessellated, so with
  displacement they would z-fight; the glow should move into the terrain shader as emission (uv4.x).
- **Our scatter:** `PGScatterMod` puts rocks on the undisplaced quad surface (`PGScatterMod.cs:194-209`). With
  displacement they float or sink by up to the displacement height, unless placement evaluates the same displacement
  (possible when Core generates the height textures, §3.4).
- **KSC:** only on stock Kerbin, which is never a slot. Template anomalies are already off on slots (research 15 §3.4).
  Nothing here touches stock bodies.
- **Physics:** displacement is visual. Wheels, legs and kerbals stand on the quad mesh. Keep the amplitude to
  decimetres, as Parallax keeps its to within about 30 m of the camera.

## 3. Options

Costs are rough working estimates for this repo (lines of code, sessions), not measurements.

### 3.1 (a) Our own terrain shader: detail textures and normal maps per surface style
- **What:** a shader in `unity/PGShaders` on the slot's high and ultra quality materials (hook A, §2.4), with:
  - four texture sets per surface style: low, mid and high by our vertex alpha band, steep by slope;
  - each set = albedo with height in alpha, plus a normal map;
  - **biplanar** sampling in planet axes on our wrapped coordinates (§2.3), so no tangents are needed;
  - two tiling scales picked by log2 of the camera distance and blended, so detail holds from 1 m to a few km;
  - height-based blending between sets (the set whose height wins shows through);
  - detail fading to neutral (multiply by 1) far away, so the vertex colour alone carries the planet at altitude;
  - the stock contract of §2.5 (fade, AERIAL, shadows, fallback).
- **Gain:** the biggest visible step. Every style gets its own ground (sand ripples on deserts, cracked ice, sulfur
  crust, dark basalt), normal-mapped in every band, with no repetition at any distance. Stock offers two normal maps
  and nine donor looks in use.
- **Cost:** shader about 400–600 lines (all passes); plugin about 300 lines (material setup on the existing
  `SlotTerrainMaterials` path, the coordinate channel, texture loading). Two to three sessions, plus taste.
- **GPU:** biplanar 2 samples × 2 scales × (albedo + normal) = 8 samples per active set. One band plus steep is 16;
  a band transition with steep is 24. Cut it by: per-slot keywords for the bands a style has; a branch that skips
  zero-weight sets; one scale for the steep set; normals only within a few hundred metres. Parallax counts up to 16
  per pixel (§1.2). **Budget UNVERIFIED** (probe P5).
- **Risk:** reproducing stock aerial fog closely enough (the maths is not readable, §2.1); keyword variants × three
  platforms; Metal untested; the alpha fade in the opaque queue must sort right against the ocean and scaled space.
  All of these are probe-able before the real work (§5).

### 3.2 (b) Parallax occlusion mapping or tessellated displacement
- **Parallax occlusion mapping (POM):** a per-pixel ray march into the height map.
  - Works at shader model 3.0 on every API, macOS OpenGL included.
  - But: 8–16 extra samples per projection (×2 for biplanar), no silhouettes, and it swims and smears at grazing
    angles, which is exactly the rover's view. Shadows and depth stay flat, so Scatterer's depth does not match.
  - **Not recommended.**
- **Tessellation with displacement** (what Parallax does, §1.2):
  - Real silhouettes and self-shadowing near the camera; it can also round off the 44–114 m PQS facets (Phong
    smoothing).
  - Shader model 4.6: D3D11, Vulkan and OpenGL 4.1+ (Unity manual). Metal: "supports tessellation, but not hull or
    domain stages" (same page), so a hand-written hull/domain shader may have no Metal variant. **UNVERIFIED** (P6).
    A second, untessellated SubShader is required anyway; Unity uses the first supported one.
  - Every pass needs it: base, add, deferred and the shadow caster (depth texture, §2.5).
  - Our PQS triangles near the camera are 44–114 m across; a factor-64 cap still leaves about 1 m triangles. Parallax
    first subdivides near quads on the CPU with Burst jobs (§1.3); we have no Burst. So our displacement would show
    metre-scale bumps, not pebbles.
  - Visual only: vessels and kerbals stand on the undisplaced mesh, and our rocks need the same displacement
    (§2.5). Keep the amplitude to about 0.1–0.3 m and the range to tens of metres.
  - Cost: one to two sessions on top of (a), plus testing per API.
  - **Recommendation: later and optional**, behind a setting, after (a) and (c).
- **Cheaper geometry, physics-true:** raise `maxLevel` by one on slots. Quads near the vessel then have 4× the vertices
  (spacing 22–57 m instead of 44–114 m) and the colliders follow. Cost: about four times the max-level quad builds
  (each 0.8–1.1 ms on the main thread, p3-results "Budgets") and collider cooks. Landed vessels then rest on a slightly
  different mesh (research 15 §7). **UNVERIFIED** cost (P9).

### 3.3 (c) Dense GPU-instanced scatter
Today `PGScatterMod` builds one combined mesh per visible max-level quad from a stock boulder, up to 20 rocks a quad,
on the CPU within 1 ms a frame (`Pool/PGScatterMod.cs:136-242`, `Core/Surface/ScatterRules.cs:42-43`). That suits
sparse boulders. Pebbles, gravel and grass need thousands of objects within tens of metres.

| | c1. CPU placement, `Graphics.DrawMeshInstanced` (recommended first) | c2. Compute placement and culling, `DrawMeshInstancedIndirect` (Parallax) |
|---|---|---|
| APIs | instancing: D3D11, Vulkan, OpenGL 4.1+ (macOS GL too); Metal not listed in the 2019.4 docs (research 04 §3, **UNVERIFIED**) | compute: D3D11, Vulkan, Metal, OpenGL 4.3+; **not macOS OpenGL** (research 04 §3) |
| Density | ≤ 1 023 instances per call; use **clump meshes** (a mesh of 10–50 pebbles or grass blades per instance) to multiply that | 100 000+ instances |
| CPU | per quad entering range: hash placement on the quad's triangles (as today), biome and slope weights per quad cell, not per object (the field costs about 2 µs a sample, p3-results); matrices rebuilt when the frame moves | per quad: upload 225 vertices; per frame: dispatch and draw |
| Placement data | our field and `ScatterRules`, deterministic, testable in Core | must be re-expressed in HLSL; biome needs a texture or per-vertex data |
| Cameras | draw per local camera on the split path (research 18 §1.4), as Parallax does | same |
| Colliders | easy on the CPU (positions known); keep off by default | needs readback (`AsyncGPUReadback`, **UNVERIFIED** on GL) |
| Cost | about 400 lines plus an instanced shader; two sessions | about 800+ lines plus compute; three or more sessions |

- **Recommendation:** c1 for pebbles, gravel and small rock clumps within about 50–100 m, beside today's boulders.
  Grass on oxygen worlds only if the owner wants vegetation; c1 with grass clumps first, c2 only if c1 cannot reach the
  density.
- **Shadows:** boulders cast; pebbles and grass do not (cost).
- **Colliders:** none by default (owner default since P5); a later option for large boulders only.

### 3.4 (d) Where the detail textures come from
| | Generated in Core | Shipped CC0 files (ambientCG, Poly Haven) |
|---|---|---|
| Licence | ours (MIT) | CC0 1.0: copy, modify, redistribute, commercial use, no credit needed (both sites' licence pages) |
| Look | stylised: noise, Worley cells, ridges, ripples, cracks. Good for dust, sand, ice, crusts; hardest for convincing rock | photo-scanned; convincing rock, gravel and soil |
| Size | nothing in the download | about 2.7 MiB per family at 1 024² (albedo-height BC3 + normal BC3); 12 families ≈ 32 MiB, at 2 048² ≈ 128 MiB, in the release and in git (Parallax's stock packs: 1.9 GB, §1.6) |
| Variety | unlimited: per-family parameters from the surface seed | fixed sets; variety from tint, tiling and rotation only |
| Fits our colour model | made neutral on purpose (the vertex colour multiplies, P5 step 0 G2) | must be de-coloured offline into near-neutral albedo (a tool in `tools/`), or kept coloured with an influence-like factor |
| Ties to physics | the height function is known to Core, so rock placement (and any displacement) can match it exactly | height only as a texture; the CPU would have to read it back |
| Cost | Core generator about 600–900 lines plus tests; previews in `TerrainPreview` | an offline packing tool; provenance file; git LFS or release-only assets |
| Run time | a worker job, cached on disk after the first run (**UNVERIFIED** time, Core benchmark) | load at need |

- **KSP loading rules:** every texture under `GameData` is loaded at startup unless it sits in a `PluginData` folder
  (`acs/UrlDir.cs:2947`); KSP's DDS loader takes only DXT1 and DXT5 (`acs/DatabaseLoaderTexture_DDS.cs:93-160`). So our
  textures (generated cache or shipped) go under `GameData/ProceduralGalaxies/PluginData/` and load through our own
  code with `LoadRawTextureData`, as the scaled textures already do. Or shipped textures go into the asset bundles,
  where Unity compresses them per platform.
- **Memory:** four families per body near the ground ≈ 11 MiB at 1 024², shared between bodies with the same family.
  Research 20's P5 budget had no texture cost here, so this is a new budget line (owner).
- `TEXTURE_QUALITY` sets `QualitySettings.masterTextureLimit` (`acs/GameSettings.cs:2967`), which also drops top mips
  of our mip-mapped textures (research 20 §6.1).
- **Recommendation:** generated first. It needs no owner decision on files, gives every style its own ground, and
  keeps rock placement and displacement consistent. Add a small CC0 rock and gravel set later if the generated steep
  sets do not convince.

### 3.5 (e) Unity 2019.4 and KSP constraints
- **Bundles:** our three bundles already exist and are picked by platform (`Rendering/ShaderLibrary.cs:45-53`):
  Windows D3D11 + OpenGL Core, Linux OpenGL Core + Vulkan, macOS Metal + OpenGL Core (research 20 §5.2). New shaders
  go into the same bundles.
- **Shader models** (Unity 2019.4 manual): 3.0 runs everywhere we ship; 3.5 adds instancing and texture arrays;
  4.5 adds compute (OpenGL 4.3+, so not macOS OpenGL); 4.6 adds tessellation (OpenGL 4.1+, Metal without hull/domain).
  Our D3D11 under DXVK reports shader level 50 (research 15 §10).
- **Runtime checks:** `Shader.isSupported` (already in `ShaderLibrary`), `SystemInfo.graphicsShaderLevel`,
  `supportsInstancing`, `supportsComputeShaders`, `supportsAsyncGPUReadback`, `SupportsTextureFormat`. Unity also
  falls through SubShaders in order, so put the tessellated one first and the plain one second.
- **Keywords:** `multi_compile_local` for anything the plugin toggles (research 20 §5.6). Keep sets small: bands
  (one or two variants), AERIAL on/off, emission on/off; skip lightmap and vertex-light variants.
- **Cameras:** D3D11 has one local camera; OpenGL, Vulkan and Metal have two (near 0.21–400 m, far 397 m on) (research
  18 §1.4). The terrain draws in both automatically; `DrawMeshInstanced` with no camera draws in every camera that
  sees the layer, and Parallax draws per camera off D3D11 (§1.4).
- **Colour space** is Gamma (P5 step 0). Mark textures as linear data where they hold heights or normals.
- **Scatterer:** reads the camera depth texture (shadow-caster passes) and switches `AERIAL` off on our slots
  (§2.5). Its ocean replaces the stock ocean (research 22 §2.3) and probably reads depth as well (**UNVERIFIED**; we
  emit no Scatterer oceans yet).
- **EVE:** city lights and our glow append per-quad materials (no displacement there). Cloud shadows on the ground:
  how EVE Redux draws them over a non-stock terrain shader is **UNVERIFIED** (probe P8).
- **Deferred (mod):** a surface-shader deferred pass writes the G-buffer; Parallax ships a deferred pass of its own
  (`Parallax.shader:612-655`). **UNVERIFIED** with our shader (P8).
- **TUFX** ambient occlusion and similar effects use Unity's depth-normals replacement pass, which needs
  `"RenderType"="Opaque"` and ignores tessellation. A small mismatch near displaced ground; acceptable.

## 4. Recommended design and steps

### 4.1 Design
**Three tiers, each useful alone, each with the stock look as its fallback:**
1. **Ground shader** (option a), on every API we ship.
2. **Near scatter** of pebbles and clumps by CPU instancing (option c1).
3. **Tessellated displacement** (option b), optional, D3D11/Vulkan/OpenGL 4.1+, behind a setting, last.

POM, compute scatter and CPU subdivision are left out. Nothing touches stock bodies.

**Core (no Unity), cosmetic, outside the golden check:**
- `Surface/GroundLook` (name to settle): the ground **families** and, per surface style and kind, which family goes
  into the low, mid, high and steep slot, plus per-body variation from the surface seed (tiling factor, rotation,
  contrast, grain). `GroundLook.Version` like `CloudLook.Version`. A first family list (taste):

  | Family | Used for (low / mid / high / steep) |
  |---|---|
  | regolith (grey dust, small stones) | Classic rocky and moon low/mid |
  | basalt (dark fractured rock) | lava, dark rubble, carbon highs; volcano flanks |
  | rust dust (fine, faint ripples) | iron-red low/mid |
  | sand (dune ripples) | desert low/mid; shores on ocean worlds |
  | carbon soot (fine, clumpy) | carbon low/mid |
  | sulfur crust (plates, cracks) | sulfur low/mid |
  | water ice (smooth, cracked) | Classic ice and icy moons, tiger stripes |
  | nitrogen frost (granular cells) | nitrogen lowlands |
  | snow | high band where the style has caps |
  | soil (fine earth, small plants as texture only) | oxygen ocean worlds' land |
  | scree (gravel on slopes) | steep, most rocky styles |
  | cliff (layered rock) | steep on mountains and canyon walls |

- `Surface/GroundTextures`: one tileable 1 024² texture pair per family: albedo near neutral (the vertex colour
  multiplies) with height in alpha, and a normal map from the height, both BC3 through `Imaging/Dxt` (the normal as
  DXT5nm, X in alpha and Y in green, the layout `UnpackNormal` reads on desktop). Periodic noise, so the edges match.
  Built on a worker at first need and cached on disk under `PluginData` by family and version.
- `WrappedCoords` maths (pure): the per-vertex coordinate of §2.3 and its period P.

**Plugin:**
- `PGTerrainMod.OnQuadBuilt` writes `uv4 = (glow, wx, wy, wz)` with `Mesh.SetUVs(3, …)`: glow stays in x for the old
  overlay and the stock fallback; the wrapped planet coordinate goes in yzw. The PQS assigns its own uv channels in
  `Mod_OnMeshBuild` before `Mod_OnQuadBuilt` (`acs/PQS.cs:4200-4330`, `:5029-5030`), so ours is the last write. uv3
  stays free for `AltitudeUV`.
- `SlotTerrainMaterials` gains a path: when `ShaderLibrary.Get("ProceduralGalaxies/TerrainPQS")` is non-null, the
  slot's **high and ultra** materials become ours (the families' textures, band limits, `AERIAL` and the fog ramp it
  already makes); low, medium and fallback stay the donor's stock copies. The player's "Terrain Detail" then switches
  between our ground (High) and the stock donor look (Low, Medium). Park restores as today.
- The new material goes into `materialsForUpdates` (CBT writes `_PlanetOpacity`); on lava and sulfur slots it gets
  the emission keyword, and `PGGlowMod` stops appending its overlay where our shader draws.
- Texture families load on a worker, upload on the main thread with `LoadRawTextureData`, and are shared between
  slots by family; unused ones are freed when no slot uses them.

**Shader `ProceduralGalaxies/TerrainPQS` (our own code, MIT):**
- Opaque geometry queue, alpha = 1 − `_PlanetOpacity` (KSP's fade-out value as P5 step 9 measured it, used the way
  Parallax uses it); P4 decides blend versus dither.
- Inputs: vertex colour (palette and band), object normal (planet axes), uv2.y slope, uv4.
- Per pixel: band weights from vertex alpha with the slot's limits; slope weight from the normal and the up
  direction; height blending with each set's alpha; biplanar samples at two log-distance scales; normal maps combined
  in planet space; detail fades to neutral past a few kilometres.
- Lighting through Unity's forward base and add passes with shadows, a deferred pass, and a shadow caster; Lambert
  plus a small specular per family.
- Aerial fog under `AERIAL_ON` from the same globals and `_fogColorRamp` (approximation, P5).
- Emission under a local keyword: uv4.x × lava colour, night-weighted as `PGGlowPQS` does today
  (`unity/PGShaders/Assets/Shaders/PGGlowPQS.shader:50-58`).
- Local keyword sets kept small: band count (2 or 3), `AERIAL_ON/OFF`, emission on/off.

**Near scatter (`PGScatterMod` grows a near layer, or a sibling mod):**
- Clump meshes generated from Core data (a few deformed low-poly stones per clump), one or two clump types per
  family (gravel, pebbles; grass tufts only where the owner wants vegetation).
- Per max-level quad within about 60–100 m: positions from the quad hash and `ScatterRules`-style weights sampled once
  per quad cell; colour from the quad's vertex colour.
- Drawn with `Graphics.DrawMeshInstanced` (≤ 1 023 per call) and an instanced shader of ours, no shadows cast; per
  local camera on the split path. Follows `PLANET_SCATTER` and its factor like today's rocks.

**Tessellation (optional, last):** a first SubShader with hull and domain stages in every pass, displacing by the
families' height within about 30 m and 0.1–0.3 m; the plain SubShader second. `PGScatterMod` lifts its rocks by the
same displacement, which Core can evaluate because it made the height maps.

### 4.2 Steps
Each step ends with a commit and its own checks, as in `docs/p5-plan.md`. In-game work on Almost-Stock (and
Looks-Scatterer / Looks-EVE for step 4) through the bridge; bundle builds never while KSP runs.

**Step 0: probes and spikes** (§5.1). A one-shader test bundle (`PGTerrainProbe`: vertex colour × a checker, with
shadow caster and the fade) on one slot's high material. Settles the fade method, ocean sorting, the precision
staircase, Scatterer depth, the settings round trip, and the API support for instancing and tessellation.
Done when every **UNVERIFIED** in §2–3 that blocks steps 1–5 carries a result.

**Step 1: Core ground families.** `GroundLook` (style → four families, per-body variation), `GroundTextures`
(tileable generator, DXT), `WrappedCoords`. Tests (§5.2). `TerrainPreview` writes a sheet per family and per style
(flat tiles and a lit sphere patch). Owner taste pass on the sheets before any shader work.

**Step 2: the coordinate channel and the material path.** `PGTerrainMod` writes uv4; `SlotTerrainMaterials` installs
our material when the shader is supported (first with the step-0 probe shader); texture loading and sharing; Park and
quality round trips. Landed round trip still passes.

**Step 3: the ground shader.** Bands, slope, height blending, biplanar, two scales, normal maps, distance fade, lighting
and shadows. Screenshots per style at 2 m, 20 m, 200 m, 2 km and 20 km against the donor look. GPU time against the
donor look at the same views.

**Step 4: the stock contract and other mods.** Fade hand-over 20–250 km, aerial fog with and without air, ocean worlds
(shore and underwater), Scatterer (depth, `AERIAL` off), EVE clouds and shadows, OpenGL. Probes P4, P5, P7, P8.

**Step 5: glow in the shader.** Emission from uv4.x on lava and sulfur slots; the overlay stays only for the stock
fallback. Step 9 of P5 rerun (night side, hand-over).

**Step 6: near scatter.** Clumps by CPU instancing; density and range taste; frame time at a rover with scatter on and
off; settings toggles; landed round trip.

**Step 7 (optional): tessellation.** Behind a setting, D3D11/Vulkan/OpenGL 4.1+; rocks lifted by the same
displacement; frame time; landed round trip; Scatterer depth halo check.

**Step 8: exit tests and `docs/looks-results.md` entries.** Budgets, review shots, open items.

## 5. Probes, tests and owner questions

### 5.1 In-game probes (step 0)
The game runs at a 144 Hz cap (P5 step 8), which hides GPU cost: lift the frame limit for timing probes.

| Probe | Check | Decides |
|---|---|---|
| **P1 Baseline** | On a slot with its donor materials, frame time with the cap lifted at 2 m, 20 m, 200 m and 2 km (rover, daylight); log `graphicsShaderLevel`, `supportsInstancing`, `supportsComputeShaders`, `supportsAsyncGPUReadback`, `SupportsTextureFormat(BC5/BC7)` on D3D11 and with `-force-glcore` | The budget line every later step is measured against; which tiers each API can have |
| **P2 Probe shader in place** | `PGTerrainProbe` (vertex colour × checker, shadow caster, fade) on one slot's high material through `SlotTerrainMaterials`; re-skin, Park, and a quality change 2 → 0 → 2 from a dev route (the bridge cannot open the Settings scene, P5 step 1) | The material path works and frees everything; the quality switch selects ours or the donor |
| **P3 Precision** | A 1 m checker on planet-relative uv versus our wrapped uv4, on the largest solid slot near home and a small one, at 2 m | Whether the wrapped coordinate is needed (expected: yes on large bodies) |
| **P4 Fade** | Set `_PlanetOpacity` to 0, 0.5 and 1 on a stock-shader slot at the ground and watch: alpha, dither or nothing. Then the probe shader's alpha fade through the 20–250 km hand-over, over land and sea | Blend versus dither in our shader; ocean and scaled-space sorting |
| **P5 Fog and cost** | Stock `AERIAL_ON` versus our approximation at 5, 20 and 50 km on a body with air; frame time of the probe shader with 8, 16 and 24 samples a pixel | The fog formula; the sample budget |
| **P6 Tessellation support** | A tiny hull/domain shader in the bundle: `isSupported` and a visible result on D3D11 (DXVK), OpenGL Core, Vulkan if KSP starts on it, and Metal on the owner's Mac | Whether tier 3 exists off D3D11 |
| **P7 Scatterer** | On Looks-Scatterer: the probe shader under Scatterer's atmosphere (no halos at the horizon), `AERIAL` switched off on our material, an ocean world's shore | Shadow-caster and keyword contract |
| **P8 EVE and Deferred** | On Looks-EVE: cloud shadows over our ground; if the owner installs Deferred, the deferred pass | Whether anything beyond §2.5 is needed |
| **P9 maxLevel + 1** | Raise one slot's `maxLevel` by one through a dev route; quad builds and frame spikes during a descent; landed round trip | Whether denser real geometry is affordable |
| **P10 Instancing** | 10 000 clump instances with `DrawMeshInstanced` within 60 m of a rover, on D3D11 and OpenGL | Near-scatter density and cost |
| **P11 Texture build** | Time to generate and upload one 1 024² family pair on a worker under Mono | Whether to cache on disk, and the texture size |

### 5.1a Step 0 results (2026-12-04, Almost-Stock, D3D11 through DXVK, RTX 4080; `tools/ingame/b5probe.py`)
- **P1:** shader level 50, instancing, compute shaders, async readback, BC5 and BC7 all supported on this machine.
  Baseline frame time with the frame cap off, rover landed on PG 420.0.0-2 b (767 km, sulfur plains): 5.3–6.3 ms
  mean at 2, 20, 200 and 2 000 m with the donor material (the game is CPU-bound there).
- **P2:** the probe shader on the slot's high and ultra materials works through `ApplyTerrainShaderSettings` and
  `RebuildSphere`; Terrain Detail low gives the donor's "PQS Main - Optimised" back, high or ultra gives the probe.
  Lit by the sun with shadows (the rover's shadow falls on it). Frame time with the probe: 5.6–6.6 ms, within noise of
  the donor.
- **P3:** KSP's float planet coordinates shimmer and fray a 25 cm checker at 2 m on a 767 km body; our wrapped
  coordinate (UV4.yzw, written in `PGTerrainMod.OnQuadBuilt`) gives crisp edges. **The wrapped coordinate is needed.**
  It is continuous across quads (debug view).
- **P4:** `_PlanetOpacity` is 0 on the ground and 1 in a low orbit (767 km up); the dither fade is in the probe, its
  hand-over check moves to step 4.
- **Lesson:** a surface shader with too many interpolators for shader model 3.0 ("12 out of max 10" for ForwardBase)
  ships with its lit passes missing and draws a fallback, with no error in the game. `#pragma target 4.0` fixed it;
  the bundle build now fails on any shader error.
- Not yet run: P5 (fog cost), P6 (tessellation), P7–P8 (Scatterer, EVE), P9 (max level + 1), P10 (instancing),
  P11 (texture build time under Mono in game; Core timings in step 1).

### 5.1b Steps 1–3 done (2026-12-04)
- **Step 1 (Core, by a worktree agent):** `GroundLook` (12 families, style → low/mid/high/steep, per-body tile 1.6–2.6 m,
  quarter turns, mirror, contrast, grain), `GroundTextures` (tileable 1024² DXT5 albedo+height and DXT5nm normals,
  mean albedo 0.5, 0.2–0.7 s per family, identical bytes under .NET and Mono), `WrappedCoords`, `TileNoise`; 20 tests;
  TerrainPreview `--ground` sheets. Departures from §4.1: the period is the body's tile × 2¹⁰ (not a fixed 4 096 m);
  rotations are quarter turns and mirroring only; no snow on capped rocky or ocean worlds.
- **Step 2 (plugin):** `Pool/GroundMaterials` builds or loads (disk cache `PluginData/Ground/v1`) each family on a
  worker and uploads it on the main thread; `SlotTerrainMaterials` puts our material in high and ultra (the donor
  stays in low, medium and fallback); textures that arrive later are set on the live materials without a rebuild.
  `PGTerrainMod` wraps by the body's own period. Dev route `POST /ground {on}`.
- **Step 3 (shader `ProceduralGalaxies/TerrainPQS`, SM 4.0):** four families by band and slope, biplanar in planet
  axes on the wrapped coordinate, two tilings by distance (tile × 2^k blended), height blending, DXT5nm normals
  turned back with the body's quarter turns, detail fading out by 9 km, dithered fade, Lambert with shadows; PQS
  meshes have no tangents, so the vertex stage builds them.
- **In game (`tools/ingame/b5ground.py`, six styles):** sulfur crust, iron-red cracked ground, desert sand ripples,
  nitrogen frost cells, carbon crust, cratered regolith on a classic world, all with the rover's shadow; the donor
  beside them is a flat smear. Frame time with ours 6.9 ms against the donor's 7.0–7.2 ms at 15 m. Terrain Detail
  medium still gives the donor.
- **Taste notes:** not yet done: glow as emission (step 5), the fade hand-over check, Scatterer and EVE interplay
  (step 4), near scatter (step 6).
- **Family variety (2026-12-05, `GroundTextures.Version` 2):** basalt, sulfur crust and nitrogen frost all drew the same
  polygon-crack network at about 50 cm. Basalt is now ropy (pahoehoe) lava: 1 m lobes with wavy fronts, rope ridges
  arcing toward each front, a few cooling cracks, vesicle clusters. Nitrogen frost is now pocked by sublimation pits
  (warped, so scalloped; dust-dark floors) in grainy frost with faint wind streaks. Sulfur crust keeps its raised-ridge
  salt-pan polygons, larger (about 70 cm). Textures only; terrain and golden unchanged; the plugin's disk cache moves
  to `PluginData/Ground/v2`. Lesson: a presence that varies with the sample cuts features off at its contours (the
  first frost pits came out as claws); vary depth instead.
- **Near scatter (step 6, first version, 2026-12-05):** `PGPebbleMod` (order 52, next to the rocks) and Core `Pebbles`:
  six clump meshes (gravel: 36–48 angular stones 2–7 cm; pebbles: 9–14 stones 5–25 cm; flat-shaded deformed
  icosahedra, per-stone brightness) drawn with `Graphics.DrawMeshInstanced` and `ProceduralGalaxies/Pebbles`
  (instanced surface shader, colour per instance, dithered out: gravel by 32 m, pebbles by 72 m; no shadows cast).
  Clumps are made per 8 m sub-cell of the max-level quads' grid cells within range, from the quad's vertices (so on the
  drawn surface) and vertex colours (palette and height band: no terrain-field samples, which cost about 0.5 ms each),
  with density per family (`Pebbles.Density`, taste) × Planet Scatter's factor, anchored to the quad's transform (max-level
  quads live under `LocalSpacePQStorage`). In game on PG 420.0.0-49 b and -0 c: about 4 000 clumps drawn, mean frame
  7.0–7.1 ms as without them. Pitfalls met: Unity draws the side `Cross(b − a, c − a)` faces, so the stones' winding
  must follow it; and asset bundles strip a shader's instancing variant unless `GraphicsSettings` keeps them
  (`m_InstancingStripping: 2`, Keep All), or every instanced draw renders nothing. Dev: `GET /scatter` (pebbles
  readouts), `POST /pebbles {scale, magenta}`. Open: the per-frame walk over every tracked quad's cells (about 0.7 ms);
  density and colour taste.
- **Aerial fog (step 4, 2026-12-05):** our shader honours `AERIAL_ON/OFF` and reads stock's inputs: the material's
  `_globalDensity` and `_fogColorRamp`, `PQSMod_AerialPerspectiveMaterial`'s `_heightDensityAtViewer`, and
  `PQSMod_MaterialSetDirection`'s `_sunLightDirection` (the direction the light travels, in planet axes). Per vertex,
  amount = `1 - exp(_globalDensity × distance × _heightDensityAtViewer)`; colour = the ramp at
  u = 0.5 + 0.5 · dot(normal, `_sunLightDirection`) (0 lit, 1 night); in the base pass the colour × amount × 0.4
  (`_FogStrength`) is **added** after lighting. Calibrated with `tools/ingame/b5fogcal.py` (fog on minus off per screen
  row, ours against the donor's stock fog, 15 km view at noon): on PG 420.0.0-0 c the rows match within about 5 %
  (horizon +18.1/13.3/9.9 against stock's +18.5/14.3/10.4); on Krokailas c I the totals match within 5–10 %, stock
  a little redder. A blend toward the fog colour (the first version) greyed the ground; stock's fog only adds light.
  Found on the way: our ground is about 25 % darker than the donor in the same light (texture brightness, a taste
  question, unchanged).

### 5.2 Tests for the Core parts
- **Tileable:** for every family, texel rows and columns at the two edges continue each other (the periodic noise wraps
  exactly), for albedo, height and normal.
- **Neutral albedo:** mean luminance of each albedo in a narrow band around the agreed neutral value, so the multiply
  does not darken or brighten the planet's vertex colour; the hue stays within a small distance of grey.
- **Height and normal:** height uses most of 0–1; normals are unit length within the encoding error and average to
  straight up.
- **DXT:** the decoded level 0 stays within an error bound of the source (`Dxt.DecodeLevel0` exists for tests);
  chain sizes match `Dxt.ChainSize`.
- **Deterministic:** the same family and version give the same bytes under .NET and Mono (cosmetic, but cheap, and it
  makes screenshots repeatable).
- **Style coverage:** every `SurfaceStyle` × `BodyKind` that has a surface gets four families; ice styles never get
  soil; ocean worlds get sand at the shore.
- **Wrapped coordinates:** for random quad origins on a 3 000 km sphere and points near shared edges, the two quads'
  coordinates differ by whole multiples of P; magnitudes stay below P plus the quad size; float error at the camera
  scale stays below 1 mm.
- **Near scatter placement:** a quad's clumps are the same on every build; none under the sea; density follows the
  same weights as `ScatterRules.Weight`.
- **Displacement (if step 7):** Core's height at a point equals the bilinear sample of the texture it built, so rocks
  sit on the displaced ground.

### 5.3 Open questions for the owner

**Answered (2026-12-04):** textures are generated only (no CC0 sets shipped). The rest stay open with the defaults
below (subtle, realistic detail; tessellation last and off by default; KSP's Terrain Detail as the switch).

- **Art direction:** realistic (photo-like rock and gravel) or stylised; subtle detail or strong relief? Is the family
  list in §4.1 the right set of grounds?
- **Performance target:** for example "no more than 1 ms more GPU than the donor look at 1080p on the owner's GPU,
  landed" and a minimum GPU to support.
- **Texture files:** generated only (nothing shipped), or also CC0 sets from ambientCG or Poly Haven (about 32 MiB at
  1 024² for 12 families, 128 MiB at 2 048²; git LFS or release-only)?
- **Texture memory:** about 11 MiB per landed-on body at 1 024² (four families), 43 MiB at 2 048². Acceptable?
- **Tessellation:** wanted at all? If yes, off by default and D3D11/Vulkan/OpenGL only?
- **Vegetation:** grass or low plants on oxygen worlds, or bare ground everywhere?
- **The switch:** is KSP's "Terrain Detail" setting (High = ours, Medium/Low = stock donors) the right control, or
  should the mod have its own setting?
- **Colliders** on large rocks (still off since P5)?
- **macOS:** is the Mac ready for testing the new shaders on Metal?

## Sources

**Our repo** (`p5-plan` 2b3ebfd): `docs/research/04-rendering.md`, `15-p3-terrain.md`, `18-p5-sky-cameras.md`,
`20-p5-planet-visuals.md`, `21-eve-redux.md`, `22-scatterer.md`; `docs/looks-plan.md`, `docs/p5-plan.md`,
`docs/p5-results.md`, `docs/p3-results.md`; the source files listed under "Sources and method".

**KSP 1.12.5 decompile** (`acs/`): `PQS.cs` (61-76, 836-987, 1715-1780, 4200-4330, 4721-4744, 5029-5030,
5112-5124), `PQ.cs` (251-277, 375-390), `PQSMod_UVPlanetRelativePosition.cs` (10-59), `PQSMod_AltitudeUV.cs` (20-65),
`PQSMod_CelestialBodyTransform.cs` (117, 124-142, 190-209), `FloatingOrigin.cs` (121-164, 820, 960-995), `Vessel.cs`
(7967), `CelestialBody.cs` (243, 464-475), `GameSettings.cs` (535-557, 1203, 2967), `UrlDir.cs` (2947),
`DatabaseLoaderTexture_DDS.cs` (93-160).

**Parallax Continued** (github.com/Gameslinx/Parallax-Continued, commit `ea7ca0b9`, release 1.1.2; no licence file,
README "All Rights Reserved"; read for behaviour only):
- `README.md`; wiki pages "Prerequisites", "Terrain System Config Setup", "Terrain Textures Guide and Setup",
  "Creating Terrain Textures"; the 1.1.2 release zip listing and the release asset sizes (GitHub API).
- `Assets/Shaders/Terrain/Parallax.shader`, `ParallaxUtils.cginc`, `ParallaxVariables.cginc`;
  `Assets/Shaders/Includes/BiplanarFunctions.cginc`, `ParallaxGlobalFunctions.cginc`;
  `Assets/Shaders/Scatters/TerrainScatters.compute`.
- `Mod Source/Parallax/`: `PQS Mods/ParallaxPQSMod.cs`, `PQS Mods/TerrainShaderQuadData.cs`,
  `PQS Mods/ScatterSystemQuadData.cs`, `PQS Mods/ScatterData.cs`, `Scatter System/ScatterRenderer.cs`,
  `Scatter System/ScatterManager.cs`, `Collision System/CollisionManager.cs`, `RuntimeOperations.cs`,
  `ConfigLoader.cs`, `Tools/Common.cs`, `Debugging/ParallaxSystemInfo.cs`, `Advanced Subdivision/JobifiedSubdivision.cs`,
  `Harmony Patches/PQSStartPatch.cs`, `QuadVisibilityPatch.cs`, `DeferredKSCNormalsPatch.cs`.
- `Assets/Parallax_StockScatterTextures/Configs/Mun.cfg`, `Kerbin.cfg`;
  `Assets/Parallax_StockTerrainTextures/_Configs/IncreaseSubdivisionCount.cfg`.

**Scatterer** (LGhassen/Scatterer `c2d0b0f2`, GPL-3, behaviour only): `scatterer/Utilities/Camera/DepthPrePassMerger.cs`.

**Web:**
- Unity 2019.4, shader compile targets: https://docs.unity3d.com/2019.4/Documentation/Manual/SL-ShaderCompileTargets.html
- Unity 2019.4, surface shaders with tessellation: https://docs.unity3d.com/2019.4/Documentation/Manual/SL-SurfaceShaderTessellation.html
- Unity 2019.4 instancing, compute and indirect drawing pages, as cited in research 04 §3.
- ambientCG licence (CC0 1.0): https://docs.ambientcg.com/license/
- Poly Haven licence (CC0): https://polyhaven.com/license
