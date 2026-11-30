# P3 research: clone templates and scaled-space looks

> Written for P3 (2026-11-30) from an ILSpy decompile of KSP 1.12.5 `Assembly-CSharp.dll`. Line references such as `PQS.cs:4470` point into that decompile, which is not in the repo; regenerate it with `ilspycmd -p -o acs <KSP>/KSP_x64_Data/Managed/Assembly-CSharp.dll`. Values marked `[asset pid N]` were read from the stock asset files with the reader in `tools/research/unity-assets/` (cited as `p3tools/` below). Plan built on it: `docs/p3-plan.md`.

KSP 1.12.5 (Unity 2019.4.18f1). Read-only research, 2026-11-30.

## Sources and method

- **Decompiled stock code.** `acs/X.cs:N` means
  `acs/X.cs`, line N in
  the raw ILSpy file.
- **Stock prefab data.** Values marked `[asset pid N]` were read from
  `Almost-Stock/KSP_x64_Data/sharedassets9.assets`, the PSystem scene's assets. N is the object's pathID.
  - The parser is my own: a minimal Unity serialized-file reader, format 21, no type tree. Its scripts are in
    `tools/research/unity-assets/`: `usf.py`, `lib2.py`, `dump2.py`, `mbs.py`, `shaders.py`, `mat.py`, `texdata.py`, `ramp.py`,
    `nrm.py` and `pqs.py`.
  - Run them as `python3 -I tools/research/unity-assets/dump2.py tools/research/unity-assets "<KSP>/KSP_x64_Data" <pathIDs>`.
  - Every MonoBehaviour read ended exactly at the object's serialized size, which checks that the field layout is right.
- **The project.**
  - `BodyReskinner.cs:N` and `PoolInjector.cs:N` are in `src/ProceduralGalaxies/Pool/`.
  - `StarLight.cs:N` is in `src/ProceduralGalaxies/Stars/`.
  - Measurements come from `docs/m1-results.md` §6, `docs/m2-results.md` and the Almost-Stock `KSP.log` (20:23:00).
- **Kopernicus.** No Kopernicus code was read or copied.

Index of stock scaled-space GameObjects (pathID in sharedassets9): Sun 2593, Moho 2510, Eve 2538, Gilly 2606, Kerbin
2595, Mun 2502, Minmus 2524, Duna 2552, Ike 2583, Dres 2608, Jool 2580, Laythe 2740, Vall 2557, Tylo 2521, Bop 2515,
Pol 2600, Eeloo 2560.

---

## 1. Archetype → template

### 1.1 What each stock body brings (prefab facts)

| Body | PQS | Ocean child PQS | AFG child | Scaled shader | Scaled MonoBehaviours | Notes |
|---|---|---|---|---|---|---|
| Sun | no | no | no | (unnamed sun shader, resources.assets 269) | SunShaderController, ScaledSun, 2 × `Corona` child (SunCoronas) | no ScaledSpaceFader |
| Jool | **no** | no | yes | `GasGiantMaterial_LowQuality` (Terrain/Scaled Planet (RimAerial) Standard), swapped to `Terrain/Gas Giant` at quality ≥ 1 | ScaledSpaceFader, MaterialSetDirection, MaterialBasedOnGraphicsSetting, GasGiantMaterialControls | [asset pid 2580, 21080] |
| Laythe | yes | **yes** (`LaytheOcean`) | yes | Terrain/Scaled Planet (RimAerial) | Fader, MaterialSetDirection | 2 PQSCity anomalies |
| Eve | yes | yes (`EveOcean`) | yes | RimAerial | Fader, MaterialSetDirection | |
| Kerbin | yes | yes | yes | RimAerial Standard | Fader, MaterialSetDirection | home world, SpaceCenter, 262 MeshFilters: avoid |
| Duna | yes | no | yes (`scaleToApply` 1.035) | RimAerial | Fader, MaterialSetDirection | 5 PQSCity anomalies |
| Moho, Tylo | yes | no | no | Terrain/Scaled Planet (Simple) | Fader, MaterialSetDirection | |
| Eeloo | yes | no | no | RimAerial Standard with `_rimBlend` 0 | Fader | an airless body on a rim shader |
| Mun, Minmus, Ike, Dres, Vall, Bop, Pol, Gilly | yes | no | no | Simple | Fader | Vall, Bop, Pol and Gilly have 100-unit scaled meshes |

Sources:
- Component lists: `p3tools/dump2.py` over the pids above.
- PQS and ocean children: `p3tools/pqs.py`.
- Shader names: the shader objects in resources.assets (pids 270, 273, 293, 354).
- **Rings:** no stock scaled body has a ring object or component.

### 1.2 Recommended templates

| Kind | Best template | Why |
|---|---|---|
| Ocean | **Laythe** | The only non-home body with an ocean PQS, an AFG and a RimAerial material. Eve works too, but Kerbin drags in the KSC. |
| Rocky | Laythe (ocean off) or Duna (current) | Duna has no ocean child. Laythe can do everything Duna does. |
| Lava | Laythe or Duna. Moho if always airless. | No stock scaled shader has an emission slot (§2), so a lava night side cannot glow. Bake the colours. |
| Ice | Laythe or Duna if it has an atmosphere; Eeloo or Ike if airless | Eeloo shows stock drawing an airless icy body with RimAerial at `_rimBlend` 0 [asset pid 2560]. |
| Moon | **Ike** (cheap: 2 PQSCity) or Mun | Airless, no ocean, Simple shader. The current `PoolInjector.cs:28` plan already uses Ike. |
| IcyMoon | Ike, or Laythe with the AFG and ocean off | Only the textures differ. |
| MiniNeptune, IceGiant, GasGiant, HotJupiter | **Jool** | No PQS. It has an AFG, the gas giant shader and the 1000-unit sphere-mapped reference mesh. |
| Star, including companions | **Sun** | SunShaderController and the coronas. |

**One template can serve several kinds, because the scaled look is set entirely at runtime.**
- The material's shader is just a property. Simple and RimAerial share `_MainTex`, `_BumpMap`, `_Color`, `_SpecColor`,
  `_Shininess` and `_Opacity`. RimAerial adds `_rimPower`, `_rimBlend`, `_rimColorRamp` and `_localLightDirection`
  (resources.assets 273 and 354).
- So `renderer.material.shader = <Simple or RimAerial shader taken from a template material>` switches the look and
  keeps the shared properties.

**What really differs per template is structure, and that is fixed when the prefab is built:**
- whether there is a PQS at all;
- whether there is an ocean child sphere;
- whether there is an AFG child. You can toggle it at runtime, but adding one later misses
  `PSystemManager.SetupScaled`, which wires `planet`, `sunLight` and `mainCamera` only at spawn
  (`acs/PSystemManager.cs:449-489`);
- the gas giant components (GasGiantMaterialControls, MaterialBasedOnGraphicsSetting);
- the star components.

**Minimum set:** Sun (stars), Jool (giants), Laythe (every solid body; toggle AFG and ocean), plus Ike for small airless
moons if PQS cost matters.

**Runtime toggles:**
- **AFG off:** `afg.gameObject.SetActive(false)`, `cb.atmosphere = false`, **and `cb.afg = null`**.
  `FlightReflectionProbe` uses `mainBody.afg` whenever it is non-null, active or not (`acs/FlightReflectionProbe.cs:235-260`).
  The current code only deactivates it (`BodyReskinner.cs:403`).
- **AFG on:** `cb.afg = afg`. `CelestialBody.Start` found it with a non-inactive `GetComponentInChildren`
  (`acs/CelestialBody.cs:842`), so a slot whose AFG was inactive at Start would never get `afg`.
- **Ocean off:** `cb.ocean = false`, `pqs.mapOcean = false`, and deactivate (do not destroy) the ocean PQS.
  - It is referenced from `PQSMod_CelestialBodyTransform.planetFade.secondaryRenderers` (`acs/PQSMod_CelestialBodyTransform.cs:27, 236-276`).
  - `CelestialBody.Start` copies the ocean fog values into the AFG only once, and only if `ocean` was true
    (`acs/CelestialBody.cs:857-871`).
  - **Needs an in-game test.**

**Also strip from every clone:**
- **All `PQSCity`/`PQSCity2`.** These are anomalies (Duna 5, Mun 9, Laythe 2) that would appear on every generated
  planet; `PoolInjector.cs:305-306` only removes "KSC".
- **Jool clones: MaterialBasedOnGraphicsSetting** (§4).

---

## 2. Scaled-space rendering

### 2.1 Common components

- **Convention.** Mesh radius × `localScale` = R / 6000 for every stock body checked:
  - Duna: scale 0.0534 = 320 km / 6e6, 1000-unit mesh;
  - Kerbin 0.1, Laythe 0.0833, Eve 0.1166, Jool 1.0;
  - Vall: 100-unit mesh × 0.5.

  The `SphereCollider` radius equals the mesh radius (1000, or 100 for Vall). This **confirms** the M1-VERIFY at
  `BodyReskinner.cs:638`.
  - **Exception: the Sun.** Scale 40 with a ~1000 mesh draws it at 0.917 R (R/6e6 would be 43.6).
  - **Log caveat:** the "scale=(0.1, 0.1, 0.1)" in the M1 baseline log line is Unity's one-decimal `Vector3.ToString`.
    The value is 0.0534.
- **ScaledMovement is not in the prefab.** Stock adds it at spawn and makes it the MapObject
  (`acs/PSystemManager.cs:358-361`). `OnLateUpdate` places it at `LocalToScaledSpace(celestialBody.position)` and copies
  `tgtRef.rotation` (`acs/ScaledMovement.cs:125-126, 164`). The texture therefore rotates with the body, and the UV
  longitude origin must match the PQS longitude. Calibrate u/v against direction from the reference mesh's own vertices
  at injection; the exact offset is unverified.
- **ScaledSpaceFader** (`floatName` "_Opacity" on every body).
  - It writes `_Opacity` and `_ResourceMap` through **`r.material`** (`acs/ScaledSpaceFader.cs:197, 214, 235`). That
    makes the renderer own a per-renderer material instance after its first `Update`.
  - Near the body it fades by `pqsController.visibleAltitude` between `fadeStart` and `fadeEnd`, in metres
    (`acs/ScaledSpaceFader.cs:99-198`).
  - Stock values: Duna 30–100 km, Kerbin 10–60 km, Laythe 1–40 km, Eve 20–60 km [asset pids 20023, 20055, 20224, 20102].
  - **These are not scaled with radius today**; scale them like `planetFade` (`BodyReskinner.cs:213-224`).
- **MaterialSetDirection** (`valueName` "_localLightDirection").
  - It calls `r.SetPropertyBlock(mpb)` every frame (`acs/MaterialSetDirection.cs:72-73`), which **replaces any property
    block**. Generated textures must go on the material, never in a MaterialPropertyBlock.
  - Its target defaults to `Sun.Instance.transform` (`acs/MaterialSetDirection.cs:38-49`), and M2 already re-points
    `Sun.sun`.
  - Only RimAerial and Gas Giant read `_localLightDirection`. Simple bodies (Mun, Ike…) do not have the component.
- **Rule for writing materials.** Write through `renderer.material` (the instance). `sharedMaterial` is the template's
  asset, so writing it would also change Duna. A material assigned through `sharedMaterial` can be re-instanced by the
  fader's next `.material` read, so read `renderer.material` back after any assignment.

### 2.2 Materials (stock values)

| | Rocky with atmosphere: Duna | Airless: Mun | Ocean: Laythe | Gas giant: Jool (quality ≥ 1) |
|---|---|---|---|---|
| Shader | Terrain/Scaled Planet (RimAerial) | Terrain/Scaled Planet (Simple) | RimAerial | Terrain/Gas Giant |
| Colour | `_MainTex` 4096×2048 BC7 | `_MainTex` 4096×2048 DXT1 | `_MainTex` 8192×4096 DXT5-crunched | `_CloudPatternTexture` 8192×4096 DXT1 + `_CloudColorMap`/`2`/`_DetailCloudColorMap` 2×4096 RGBA32 |
| Normal | `_BumpMap` 4096×2048 DXT5 | `_BumpMap` 4096×2048 DXT5 | `_BumpMap` 4096×2048 DXT5 | `_NormalMap`/`_DetailNormalMap` 8192×4096 BC7 |
| Spec | `_SpecColor` 0.029, `_Shininess` 0.051 | `_Shininess` 0.03 | `_SpecColor` 0.306, `_Shininess` 0.166 | `_SpecularColor` 0, `_Shininess` 1 |
| Rim | `_rimColorRamp` 512×16 DXT1, `_rimPower` 1.62, `_rimBlend` 0.3 | — | ramp AerialRampKerbin2, power 5, blend 1 | `_rimColorRamp` 256×2 RGB24, power 2.48, blend 0.84 |

Sources [asset pids 2552, 2502, 2740, 2580; Jool material `GasGiantMaterial_UltraQuality`].

- **Gloss lives in the colour map's alpha.** The shader labels `_MainTex` "Base (RGB) Gloss (A)" (resources.assets 273,
  354). So an ocean world needs DXT5 with ocean = high alpha; DXT1 means gloss = 1 everywhere.
- **Rim ramps** are horizontal gradients from the atmosphere colour at u=0 to black by u≈0.6
  (`p3tools/ramp.py`: JoolAtmoGradient, desert_atmogradient). Purple_atmogradiant also varies with v; what v means is
  unverified.
- **Generate per body:**
  - `_MainTex` (RGB colour, A gloss) and `_BumpMap`;
  - a `_rimColorRamp` if the body has an atmosphere (256×4 is plenty);
  - the scalars `_Color`, `_SpecColor`, `_Shininess`, `_rimPower` and `_rimBlend`;
  - the fader distances.
- **Handled by stock components:** `_localLightDirection`, `_Opacity` and `_ResourceMap`.

---

## 3. Generating scaled textures at runtime

- **Stock sizes.**

  | Size | Bodies |
  |---|---|
  | 2048×1024 | Ike, Gilly, Pol, Dres |
  | 4096×2048 | Duna, Eve, Mun, Moho, Tylo |
  | 8192×4096 | Kerbin, Laythe, Eeloo, Jool |

  - Formats: BC7, DXT1, DXT5, crunched DXT1/5 and RGB24.
  - Every stock texture has a full mip chain (12–14 levels) and is non-readable (`p3tools/texdata.py`).
- **Recommended default:** 2048×1024 DXT5 colour and 2048×1024 DXT5 normal, with full mips. Use 1024×512 for small
  moons.
- **Pipeline** (stock does exactly this when it loads DDS: `acs/DatabaseLoaderTexture_DDS.cs:104-106, 132-134`):
  1. **Worker:** evaluate colour, gloss and height on the equirectangular grid.
  2. **Worker:** compute normals from height, correcting for latitude.
  3. **Worker:** box-filter the mip levels.
  4. **Worker:** encode BC1/BC3 with your own encoder (write it yourself; do not port GPL code).
  5. **Worker:** pack everything into one `byte[]`.
  6. **Main thread:** `new Texture2D(w, h, TextureFormat.DXT5, mipChain: true, linear)`, then
     `LoadRawTextureData(bytes)`, then `Apply(false, true)`. That is one memcpy plus the upload, and it frees the CPU copy.

  The size must match the full chain exactly: 2,796,240 B for 2048×1024 DXT5.
- **Alternative (heavier on the main thread):** `SetPixels32` → `Apply(true, false)` → `Compress(highQuality)` →
  `Apply(false, true)`.
  - Stock calls `Compress` while loading (`acs/DatabaseLoaderTexture_PNG.cs:164`, `acs/MBMReader.cs:196`).
  - It is CPU work on the main thread, and its time is unverified.
- **Normal-map layout:** (R=255, G=y, B=y, A=x), compressed as DXT5.
  - Stock scaled normals decode to R=255 and G≈B with x in alpha (`p3tools/nrm.py` on Duna5_01 and gp1icemoon01).
  - Stock's own normal-map conversion writes (g, g, g, r) (`acs/GameDatabase.cs:2668-2690`).
  - This layout works with both of Unity's unpack variants (`.wy`, and r·a, g).
  - Use `linear: true`; it has no effect if the player is in gamma space.
- **Memory with mips.**

  | Size | DXT1 | DXT5 | RGBA32 |
  |---|---|---|---|
  | 1024×512 | 0.33 MiB | 0.67 MiB | 2.67 MiB |
  | 2048×1024 | 1.33 MiB | 2.67 MiB | 10.67 MiB |
  | 4096×2048 | 5.33 MiB | 10.67 MiB | 42.67 MiB |

  A solid body at 2048 DXT5 + DXT5 costs about 5.3 MiB; the same pair in RGBA32 costs 21.3 MiB.
- **Re-skin.**
  1. Assign the new textures to `renderer.material`.
  2. `Object.Destroy` the previous textures **only if they are ours**. This is the same guard `ApplyScaled` uses for
     meshes (`BodyReskinner.cs:629-636`).
  3. On Park, put the template's textures back and destroy ours.
- **Determinism.** The textures are cosmetic and never saved, so pixel-exact cross-runtime results are not required.
  Keep them out of the golden check.

---

## 4. Gas giants

- **Jool's prefab material is the low-quality one.**
  - `MaterialBasedOnGraphicsSetting.Awake` swaps index 0 to `GasGiantMaterial_UltraQuality` (Terrain/Gas Giant) when
    `TERRAIN_SHADER_QUALITY` ≥ 1, through `meshRenderer.materials` (`acs/MaterialBasedOnGraphicsSetting.cs:27-57, 106-263`).
  - Its slots are low = LowQuality, medium/high/ultra = UltraQuality [asset pid 21080].
  - `updateWhenGameSettingsApplied` = 1, so a settings change **re-swaps the materials and would drop generated
    textures** (`:56, 84-101`).
- **The Gas Giant shader has no `_MainTex`.**
  - Colour = `_CloudPatternTexture` (bands and swirls) looked up through `_CloudColorMap`.
  - `ColorRamp` is a 2×4096 vertical gradient, dark teal → pale green (`p3tools/texdata.py`): an intensity → colour
    lookup, **not** a latitude map.
  - `_MovementTexture` (MovementBands, 2×4096) holds per-latitude band speeds in steps.
- **Cheap per-body variety.** Generate the three 2×4096 RGBA32 ramps (48 KiB each with mips) and set them through
  `GasGiantMaterialControls.ColourMap`, `ColourMap2` and `DetailColourMap` (`acs/GasGiantMaterialControls.cs:37-60`).
  Jool's pattern, normal and swirl textures stay shared at zero cost. The band layout stays Jool's.
- **New band geometry.** Generate `_CloudPatternTexture` (a 2048×1024 DXT1 is 1.33 MiB) and `_MovementTexture`. Which
  pattern channel is used is **unverified**: swap a rainbow ramp in game to check.
- **Quality 0** uses RimAerial Standard. It needs a full-colour `_MainTex` band texture.
- **Components to keep or remove.**
  - Keep ScaledSpaceFader and MaterialSetDirection.
  - Keep GasGiantMaterialControls if you use the Gas Giant shader:
    - it animates `_GasGiantTime` from UT (`:287-291`);
    - it switches itself off when the shader is not "Terrain/Gas Giant" (`:237`);
    - it caches speeds in `OnEnable` (`:230-258`), so set speeds through its property setters (`:153-204`).
  - Remove MaterialBasedOnGraphicsSetting at prefab time and pick the material yourself (or re-apply on
    `OnGameSettingsApplied`).
  - Kopernicus's "`components[2]` and `[3]`" are exactly these two components [asset pid 2580 order].
- **Hot Jupiters.** The Gas Giant shader has `_SurfaceColourIntoEmissiveMultiplier` (0–1; Jool uses 0), which may give
  a self-lit look. Unverified.
- **No PQS.** `ApplyScaled` already only scales the transform for PQS-less slots (`BodyReskinner.cs:603-607`).

---

## 5. Atmospheres (AtmosphereFromGround)

### 5.1 Layout

- Each atmosphere is a child `Atmosphere` GameObject on layer 9, with the `GeoSphere01` mesh (radius 1000), a
  MeshRenderer using the shared `AtmosphereFromGround` material, and the AFG component [asset pids 2552, 2595, 2740].
- MaterialSetDirection sits on the planet object, not on the atmosphere child. This **contradicts** research 01 §4 "an
  AFG child with MaterialSetDirection".
- Per-body values go through an MPB (`acs/AtmosphereFromGround.cs:369-414`), so there is nothing per body in the
  material.

### 5.2 What stock sets, and when

- **Spawn.** `planet`, `sunLight` (= the single `Sun` object) and `mainCamera` are set at spawn
  (`acs/PSystemManager.cs:481-484`).
- **`Start`** runs once per instance. The scaled space is DontDestroyOnLoad (`acs/ScaledSpace.cs:124`).
  - It hard-codes `ESun` 30, `Kr` 0.00125, `Km` 0.00015, `samples` 4, `g` −0.85 and `exposure` 2.5, and derives
    `KrESun`, `KmESun`, `Kr4PI` and `Km4PI` (`:166-177`).
  - If `doScale`, it sets `localScale = scaleToApply` (default 1.025 when ≤ 0) (`:136-165`).
  - It then calls `UpdateAtmosphere(true)`.
- **`UpdateAtmosphere(true)`** (`:330-362`):
  - `waveLength` defaults to (0.65, 0.57, 0.475) if it is all zero;
  - `outerRadius = Radius·scaleToApply/6000`;
  - `innerRadius = 0.975·outer`;
  - `pRadius = R/6000`;
  - `scale = 1/(outer−inner)`;
  - `scaleDepth = −0.25`;
  - then it pushes everything with `SetMaterial(true)`.
- **`LateUpdate`** pushes only the camera, light, `lightDot` and `KrESun` (`:181-183, 371-379`). M2 already redirects
  `lightDot` (Planetarium.Sun, `:253`) to the body's star (`StarLight.cs:130-136`).

### 5.3 Per-body stock inputs

Only `waveLength`, `scaleToApply` and, on ocean bodies, the underwater and dawn fields differ per body
[`p3tools/mbs.py afg`].

| Body | `waveLength` | `scaleToApply` |
|---|---|---|
| Kerbin | (0,0,0) → default | 0 → 1.025 |
| Duna | (0.5095, 0.5884, 0.6431) | 1.035 |
| Eve | (0.4499, 0.5149, 0.3473) | default |
| Laythe | (0.8433, 0.6682, 0.4983) | default |
| Jool | (0.6745, 0.5961, 0.851) | default |

### 5.4 Deriving the values from a generated atmosphere

- **`waveLength`.** Scattering ∝ 1/λ⁴, so for a target sky colour C (max channel 1, each channel clamped ≥ 0.05) use
  λc = 0.475·(1/Cc)^¼.
  - This reproduces Kerbin's default from C = (0.29, 0.48, 1).
  - Never write all zeros: zero is the "unset" sentinel.
  - `KspAtmosphereSpec` has no colour yet; the generator must add one.
- **`scaleToApply`.** Use 1 + 0.21·`atmosphereDepth`/R, clamped to about 1.005–1.05.
  - Kerbin (70/600) and Duna (50/320, 1.035) both fit 0.21–0.22.
  - Giants need a floor of about 1.02.
  - The inner/outer ratio is fixed at 0.975 by stock.
- **Density.** Optionally scale `Kr`/`Km` by (P/101.325 kPa)^½. Because Start owns them, do it after Start, recompute
  `KrESun`, `KmESun`, `Kr4PI`, `Km4PI` and `g2` yourself, then call `UpdateAtmosphere(true)`. This is a taste value;
  tune it in game.

### 5.5 After a radius change (a bug in the current code)

- `BodyReskinner.cs:430-444` scales the `innerRadius`/`outerRadius` fields, but nothing pushes them to the shader.
  - The shader keeps the radii from the moment Start ran: the template's at spawn, because `OnPSystemReady` fires one
    frame after spawn (`acs/PSystemManager.cs:169-199`).
  - `FlightReflectionProbe` reads the edited fields (`:283-304`), so it disagrees with the shader.
- **Fix:** set `b.Radius` and `afg.scaleToApply`, set `afg.transform.localScale = one·scaleToApply`, then call
  `afg.UpdateAtmosphere(true)`. It recomputes every radius-derived value.
  - Only call it after `afg.Start` has run. `t` and `mpb` come from Start (`:122-135`) and are dereferenced at
    `:211, 371`. Detect it with `KrESun != 0` (0 in the prefab) or by reflecting `mpb`.
  - Before Start, just set the fields; Start computes from the current Radius.
- **Research 01 §5.1 "Re-apply AFG values after each scene load":** not needed in stock. Nothing rewrites the AFG per
  scene.

---

## 6. Stars as pool bodies

- **Sun scaled prefab** [asset pid 2593].
  - Material `SunSurfaceNEWNEW` (shader resources.assets 269; its name is not stored in plain text).
  - `_EmitColor0` (1, 0.816, 0.507), `_EmitColor1` (0.925, 0.773, 0.288), `_RimColor` (1, 0.863, 0.584),
    `_SunspotColor` (0.284, 0.127, 0.021), `_RimPower` 1.29, `_RimBlend` 2.5.
  - `_SunspotTex` is 1024×512 DXT1 and `_NoiseMap` 1024×512 DXT5.
  - `_RampMap` is built at runtime from four curves (`acs/SunShaderController.cs:113-169`).
  - SunShaderController writes `r.material` every frame (`:209-212`), so the clone owns its own instance.
- **Recolouring a star.** Write `_EmitColor0`/`1`, `_RimColor` and `_SunspotColor` from the blackbody colour (M2's star
  colour).
- **Coronas.** Two `Corona` children with the 66-vertex `coronamesh` and `suncoronaNEW`
  (Legacy Shaders/Particles/Additive (Soft), `_MainTex` 2048×512 DXT1, `_TintColor` 0.5 grey).
  - Local scale is 136 and 148, which puts them at about 1.6–1.74 photosphere radii.
  - Recolour with `_TintColor` = 0.5·colour·brightness. Disable them for black holes and neutron stars; dim them for
    brown dwarfs.
  - SunCoronas captures `startingScale` in Start and overwrites `localScale` in every FixedUpdate
    (`acs/SunCoronas.cs:27-56`), so resize through the parent only.
  - It needs `m_Camera`, which stock sets at spawn for every body including pool clones (`acs/PSystemManager.cs:485-489`).
    A hand-made, visual-only companion must set it itself, or it throws a NullReferenceException at `:35`.
- **Size.** The ProxyStar path scales the baseline 40 by R/R_Kerbol (`BodyReskinner.cs:603-607`). That keeps stock's
  0.917·R visual radius.
- **ScaledSun.** `ScaledSun.Awake` would destroy a second copy itself (`acs/ScaledSun.cs:7-27`), and M1 strips it anyway
  (`PoolInjector.cs:258-264`).
  - `GalaxyCubeControl`'s sun line-of-sight uses `ScaledSun.Instance`, which is always Kerbol
    (`acs/GalaxyCubeControl.cs:268-282`). Minor.
- **M2 already did** (`docs/m2-results.md`):
  - the single Sun light and SunFlare follow the scene star;
  - the light colour is the blackbody colour, halfway to white;
  - the flare `AU` is scaled by √L;
  - `sunBody` and the AFG dawn use the body's star.
- **Companion stars.**
  - A second Sun-template slot, parented to the ProxyStar slot, for the `Orbiting` layout.
  - It has no light or flare of its own: stock has one `SunFlare.Instance`. Only its sphere and coronas glow.
  - A `Contact` companion could be a visual-only clone of the scaled object, moved by our code.
  - **Open:** a second flare.

---

## 7. Memory and time per slot

**Measured:**
- Prefab clone: Duna 0.9 ms, Sun 5.5 ms; injecting 2 slots took 8.8 ms (KSP.log).
- `OnPSystemReady` fix-up: 6 ms for 2 slots.
- `RebuildSphere`: 3.3–8.2 ms.
- Scaled mesh (16 131 vertices, PQSMods on the main thread): 267 ms the first time, 122 ms after.
- A whole-system apply: 130–280 ms.
- Unity native memory stays flat across swaps (m1-results §6).

**Per slot:**
- Clone assets (textures, meshes, materials) are shared with the template, so there is no texture cost until we
  generate.
- Generated scaled mesh: about 0.97 MB on the GPU, doubled while readable.
- Solid body at 2048 DXT5 ×2: 5.3 MiB.
- Gas giant ramps only: about 0.15 MiB.
- Star: 0.

**A 15-body system:** about 80 MiB.

**Main-thread time:** only the creation, `LoadRawTextureData` and `Apply` remain on the main thread, a few ms per
texture (unverified). Moving the height evaluation into the Core pure-math function would also take the
122–267 ms mesh build off the main thread.

---

## 8. UNVERIFIED items checked

| Item | Verdict |
|---|---|
| 01 §2.1 Jool clones `components[3]`, `[2]` | **Confirmed**: these are MaterialBasedOnGraphicsSetting and GasGiantMaterialControls [asset pid 2580] |
| 01 §2.1 Star detection by SunShaderController | **Confirmed**: only the Sun's scaled object has it |
| 01 §2.2.5 Fader `_Opacity`, collider 1000; ScaledSun "only one" | **Confirmed**. The collider radius equals the mesh radius (100 on Vall). ScaledSun destroys itself (`ScaledSun.cs:7-27`). |
| 01 §2.2.6 Jool mesh, sea level 1000 | **Confirmed**: GeoSphere1000mSphereMapped, 16 131 vertices, extent 1000, scale 1 |
| 01 §3.3 Stock code that overwrites AFG values | **Confirmed**: `AFG.Start` (`:166-177`) and `UpdateAtmosphere(true)` (`:350-361`), once per instance. Not per scene. |
| 01 §3.3 Star references re-pointed per scene | **Not needed in stock**: there is one Sun object (`PSystemManager.cs:482`, `MaterialSetDirection.cs:38-49`) |
| 01 §4 AFG child "with MaterialSetDirection" | **Contradicted**: MaterialSetDirection sits on the planet object |
| 01 §4 ScaledMovement on the scaled object | **Confirmed, but added at spawn**, not in the prefab (`PSystemManager.cs:361`) |
| 01 §5.1 Radius → AFG inner/outer | **Contradicted**: writing the fields does nothing; use `scaleToApply` + `UpdateAtmosphere(true)`. Add the fader `fadeStart`/`fadeEnd`. |
| 01 §5.1 Scaled textures `_MainTex`/`_BumpMap`, "then: none" | **Confirmed for Simple, RimAerial and RimLight.** Contradicted for the Gas Giant shader (no `_MainTex`). Writes must go to `renderer.material`, not an MPB. |
| 01 §5.1 Re-apply AFG after scene load | **Contradicted for stock** |
| 01 §6 Clones share assets; 60 clones cheap | **Confirmed in part**: 0.9 ms per clone; no per-clone memory measured |
| 01 §6 Textures dominate; arithmetic | **Confirmed** (stock textures are 4K–8K) |
| 01 §6 Scaled-mesh cost | **Confirmed expensive**: 122–267 ms |
| 01 §6 Kopernicus UpdateVisual heightmap loading | Unknown (outside this area) |
| 05 §6 Memory table and the 20-body figures | **Arithmetic confirmed** |
| 05 §6 `LoadRawTextureData` / `Apply(…, true)` path | **Confirmed as stock practice** (`DatabaseLoaderTexture_DDS.cs:104-134`) |
| 05 §6 Kopernicus exporter timing | Unknown |
| 05 §6 Per-machine budgets | Unknown |
| `Compress()` main-thread cost | Unknown: measure it |

## 9. In-game checks to schedule

Results of P3 step 0 are in §10.

1. AFG radius: re-skin a slot to 2× radius. The glow matches only with `UpdateAtmosphere(true)`. **Confirmed** (§10).
2. Ocean toggle on a Laythe clone. **Not needed:** the plan gives oceans their own slots (p3-plan decision 1).
3. The gas giant pattern channel and the ramp axis (rainbow ramp). **Answered:** red channel, ramp along v (§10).
4. The scaled UV longitude origin against the PQS. **Answered** (§10).
5. The `_rimColorRamp` v axis. Step 5.
6. Time for `Compress()` against a worker encoder plus `LoadRawTextureData`. Step 5.
7. A Hot Jupiter emissive multiplier. Step 5.

---

## 10. Step 0 results (in game, 2026-11-30)

Measured on the Almost-Stock install through the dev routes in `src/ProceduralGalaxies/Dev/TemplateProbe.cs`
(`/probe-templates`, `/probe-afg`, `/probe-gasgiant`), in the Tracking Station, with the M1 test system shown in the
pool (planet slot `PGSlot01`, R = 408 336 m, cloned from Duna, R = 320 000 m).

**AFG after a re-skin (bug confirmed).**

| | Fields (`outerRadius` / `innerRadius` / `pRadius`) | Shader values (`_fOuterRadius` / `_fInnerRadius` / `_fScale`) |
|---|---|---|
| Before `UpdateAtmosphere(true)` | 70.44 / 68.68 / **53.33** | **55.2 / 53.82** / 0.7246 |
| After | 70.44 / 68.68 / 68.06 | 70.44 / 68.68 / 0.5679 |
| Expected for R = 408 336 m | 70.44 (R·1.035/6000) / – / 68.06 (R/6000) | |

- Before the call, the shader still drew Duna's shell: 320 000 × 1.035 / 6000 = 55.2. `pRadius` was also Duna's.
- One `UpdateAtmosphere(true)` after `Start` fixes all of it.
- Stock Duna's own values match (55.2 in both fields and shader).

**Scaled-mesh UV layout (every body checked: Sun, Duna, Laythe, Jool, Mun, Ike, Kerbin, both pool slots).**
- Mesh-local +y is the pole. v = 0.5 + asin(y)/π, with a mean error of 0.0000.
- u = atan2(x, z)/2π, with offset 0.00° and a mean resultant length of 1.0000 (exact).
- The scaled transform's rotation equals the body transform's (angle 0).
- This is the same mapping PQS uses for its map coordinates (research 15 §10). Since stock longitude is atan2(z, x), the
  texture's u runs opposite to longitude: u = (90° − lon)/360.
- The meshes: `Duna5`, `NewMunScaledMesh`, `DesertPlanetMoon` (Ike) and `GeoSphere1000mSphereMapped` all have 16 131
  vertices; Kerbin's has 28 846. All are readable.

**Gas giant shader (`Terrain/Gas Giant`, Jool).**
- **Only the red channel of `_CloudPatternTexture` is read.** The test pattern carried latitude stripes in R,
  longitude stripes in G, a checker in B and a half split in A, and only the latitude stripes showed.
- Single-channel tests agreed: stripes in R showed, while stripes in G, B or A left a uniform colour.
- **The colour ramps are looked up along v by pattern intensity.** The probe's ramp held one rainbow in both columns
  varying with v; the stripes came out in that rainbow, with every hue across each edge.
- The full property list:
  - `_CloudPatternTexture` (8192×4096 DXT1), `_CloudColorMap`, `_CloudColorMap2` and `_DetailCloudColorMap`
    (2×4096 RGBA32);
  - `_NormalMap` and `_DetailNormalMap` (8192×4096 BC7);
  - `_MovementTexture` (2×4096 RGBA32, 1 mip) and `_BandMovementSpeed` 0.00022;
  - `_SwirlRotationControlTexture` (8192×4096 RGB24), `_SwirlRotationSpeed` 0.00058, `_SwirlRotationSwirliness` 0.5 and
    `_SwirlPanSpeed` 0.00018;
  - `_DetailCloudPatternTexture` (8192×4096 BC4), `_DetailTiling` 10, and near/far detail at 100/450 (0.5/0);
  - `_SurfaceColourIntoEmissiveMultiplier` 0, `_rimPower` 2.48, `_rimBlend` 0.84 and `_rimColorRamp`
    (`JoolAtmoGradient`, 256×2).
- **Consequence for generated bands:**
  - A generated pattern needs one channel. A 2048×1024 DXT1 or BC4 texture is about 1.3 MiB with mips.
  - The swirl-control map and the detail pattern stay Jool's, so swirls sit where Jool's do. Generating the swirl map
    (8192×4096 RGB24 in stock) is the next step if that shows.
  - How `_MovementTexture` maps to latitude was not probed; it needs time-lapse screenshots (step 5).
- Restoring the original textures worked; the material read back identical texture names.

**Scaled components.**
- Duna and `PGSlot01`: ScaledSpaceFader, MaterialSetDirection and ScaledMovement, with an `Atmosphere` child (AFG).
- Jool adds MaterialBasedOnGraphicsSetting and GasGiantMaterialControls.
- The scaled materials are `DesertPlanetScaledSpace` (RimAerial, `_rimBlend` 0.3, `_MainTex` `Duna [Albedo]` 4096×2048
  BC7, `_BumpMap` `Duna5_01`) and `GasGiantMaterial_UltraQuality`.
