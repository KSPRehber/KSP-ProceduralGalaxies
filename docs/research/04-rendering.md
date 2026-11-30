# Rendering stars, nebulae, skybox and camera stack

**TL;DR**

- **Draw every non-system object in the galaxy camera.** Use `ScaledCamera.Instance.galaxyCamera`, layer 18, and parent the geometry to `GalaxyCubeControl.Instance.transform`. This avoids the DX11/OpenGL split of the local camera, the TAA and motion vectors on the scaled and local cameras, and float-precision limits. In map view and the Tracking Station, TUFX makes the scaled camera the primary one, which can mean TAA there. Map-view labels and picking have to account for that.
- **Use three sky tiers.** (1) A baked cubemap for the galaxy band, nebulae and faint stars, made with `Camera.RenderToCubemap` one face per frame. (2) Mid and near stars as quads that the vertex shader expands to face the camera. (3) Real pooled `CelestialBody`s for the current system.
- **Expand quads in the vertex shader; this is the one primitive that works on every platform.** Use `DrawProcedural` plus a `StructuredBuffer` where compute and SM4.5 are available. Elsewhere, fall back to a static quad mesh. Avoid geometry shaders (Metal has none) and `PSIZE` points (deprecated in D3D10+, undefined on Metal). Compute must stay optional because macOS OpenGL has none.
- **Pick on the CPU by angle, as Distant Object Enhancement (DOE) does with its `< 1°` cone.** Bin the star directions and score candidates by distance in pixels. Do not use GPU ID-buffer picking.
- **Pooled bodies need stable, unique internal names.**
  - Scatterer looks bodies up with `SingleOrDefault` on `GetName()`, which throws on duplicate names.
  - EVE binds by `bodyName`.
  - Scatterer finds rings with `GameObject.Find(cb.name+"Ring")`.
  - User renames must therefore live only in our own display-name layer.
- **Keep the pool in the order DOE expects.** DOE assumes `FlightGlobals.Bodies[0]` is the sun and `Bodies[1]` is a planet orbiting it. Also update `sunRef` on `GalaxyCubeControl` and on every `SkySphereControl` whenever the star changes, as Kopernicus does.
- **Do not fight other mods over the sky.**
  - Principia rewrites the galaxy cube and galaxy camera rotation in pre-cull.
  - DOE writes `maxGalaxyColor` and `glareFadeLimit` and restores them later.
  - TextureReplacer re-applies the `GalaxyTex_*` textures at every scene start.
- **Cubemap memory budget:** 6×1024² RGBA8 is about 33.5 MB with mips. 6×2048² RGBA8 is about 134 MB with mips. RGBA16F at 2048 (about 268 MB) is too heavy.
- **Ship one shader bundle per platform.** Build `-windows`, `-linux` and `-macosx` with Unity 2019.4.18f1. KSPBuildTools' default builder emits no Metal variants. Check `shader.isSupported` after loading.

Scope: KSP 1.12.5 (Unity 2019.4.18f1). This report covers:
- the camera stack and layers;
- how mods replace the skybox and draw distant objects;
- custom shaders and AssetBundles;
- GPU instancing and compute on each platform;
- point-sprite stars, nebula impostors and picking;
- compatibility with Scatterer, EVE, Parallax, TUFX, DOE, TextureReplacer and Principia.

**Sourcing:** claims come from public mod source code, cloned under `/tmp/claude-0/research-clones/`, plus Unity 2019.4 docs and KSP forum posts. Every claim was fact-checked against those sources. Cloned repositories and HEADs:

| Mod | Clone directory | HEAD |
|---|---|---|
| Scatterer | `LGhassen_Scatterer` | |
| EVE | `LGhassen_EVE` | 4ac5793a, 2024-06 |
| Parallax-Continued | `Gameslinx_Parallax-Continued` | ea7ca0b9 |
| Kopernicus | `Kopernicus_Kopernicus` | 99c7af2d |
| Distant Object Enhancement | `TheDarkBadger_DistantObject` | fd27fe63, 2021-09 |
| TextureReplacer | `ducakar_TextureReplacer` | 6497420a, 2022-02 |
| TUFX | `shadowmage45_TUFX` | 83dd6c8f, 2024-08 |
| Principia | `Principia` | |
| KSPBuildTools | `KSPBuildTools` | 2efb3f61 |
| KSPCommunityFixes | `KSPModdingLibs_KSPCommunityFixes` | |

**Gaps in sourcing:**
- The KSP API doc pages could not be fetched: the local copies are nginx 404 pages.
- The KSP wiki was blocked by Anubis.
- The CinematicShaders GitHub repo returned 404.
- So stock-class internals are inferred only from how mods use them. Anything that was not seen in source or docs is marked **UNVERIFIED**.

---

## 1. The KSP 1.12.5 camera stack

### 1.1 Cameras and how mods reach them

| Camera (GameObject name) | How mods reach it | Role | Source |
|---|---|---|---|
| `GalaxyCamera` | `ScaledCamera.Instance.galaxyCamera` | Skybox ("galaxy cube"). Rotation only; it does not move with the world. | Scatterer `scatterer/Utilities/Camera/ReflectionProbeFixer.cs:55-66`; Principia `ksp_plugin_adapter/ksp_plugin_adapter.cs:1131-1134`; EVE `Atmosphere/CloudsPQS.cs:216`; gist https://gist.github.com/HappyFaceIndustries/d997e268d38bd638881e4033606216f9 |
| `Camera ScaledSpace` | `ScaledCamera.Instance.cam`, or `Camera.allCameras.FirstOrDefault(c => c.name == "Camera ScaledSpace")` | Planets in scaled space (1:6000), atmosphere shells, the sun | Scatterer `Scatterer.cs:416`; TUFX `Plugin/TUFX/Addon/TexturesUnlimitedFXLoader.cs:571` |
| `Camera 01` | `FlightCamera.fetch.cameras[1]` | Far local camera. Exists only in split-camera mode (non-DX11). | Scatterer `Scatterer.cs:417-424`; Parallax `Mod Source/Parallax/RuntimeOperations.cs:208-212` |
| `Camera 00` | `FlightCamera.fetch.mainCamera`, `FlightCamera.fetch.cameras[0]` | Near local camera: parts, terrain, Kerbals | Scatterer `Scatterer.cs:418`; DOE `Source-Code/FlareDraw.cs:572` |
| Map / tracking-station camera | `PlanetariumCamera.Camera`, `PlanetariumCamera.fetch` (`.target`, `.SetTarget`, `.GetPivot()`, `.SetDistance`, `.Distance`) | Scaled view in map view and the Tracking Station | Principia `ksp_plugin_adapter/planetarium_camera_adjuster.cs:80-100`; Kopernicus `RuntimeUtility/RuntimeUtility.cs:780` |
| Internal (IVA) camera | `InternalCamera.Instance` | IVA | TUFX `TexturesUnlimitedFXLoader.cs:570` |
| Main menu | `"Landscape Camera"` (a single camera) | Main menu | Scatterer `Scatterer.cs:449-454` |

**Inferred render order:** galaxy, then scaled, then far local, then near local.
- The HappyFaceIndustries telescope gist renders copies of the cameras in that order: `cameras[3]`, `[2]`, `[1]`, `[0]`.
- Scatterer's reflection-probe fixer agrees (`ReflectionProbeFixer.cs:55-75`, confirmed):
  - first it renders with `clearFlags = Color` and the galaxy camera's `cullingMask`;
  - then it renders `(1<<9)|(1<<10)` with `clearFlags = Depth`.
- The exact `Camera.depth` values are **UNVERIFIED**.

**Unified vs split local camera:**
- **Windows DX11 (since KSP 1.9): one local camera, `Camera 00`.** Unity's reversed-Z depth buffer gives enough precision.
- **OpenGL keeps two cameras,** `Camera 00` plus `Camera 01`.
- **Scatterer's runtime check:** `if (nearCamera && !farCamera) unifiedCameraMode = true;` (`Scatterer.cs:423`, confirmed).
- **DX12 is handled by Scatterer, not by KSP.** When `SystemInfo.graphicsDeviceVersion.Contains("Direct3D 12")`, Scatterer uses reflection to set the static `GameSettings.graphicsVersion` field to `GameSettings.GraphicsType.D3D11` (`Utilities/Dx12UnifiedCamera.cs:10-18`). This only happens when Scatterer is installed.
- **Parallax checks `graphicsDeviceType == Direct3D11` exactly** (`ScatterManager.cs:236`). So on DX12 and Vulkan it takes the per-camera path.
- Forum background:
  - Scatterer author, 2020: "Unity introduced a reverse depth buffer in Dx11 ... KSP can have a unified Camera in Dx11, OpenGL will stay on split Cameras". https://forum.kerbalspaceprogram.com/topic/103963-wip19x-112x-scatterer-atmospheric-scattering-00838-14082022-scattering-improvements-in-game-atmo-generation-and-multi-sun-support/page/337
  - TUFX "requires Windows / DirectX11 ... required for single-camera setup". https://github.com/shadowmage45/TUFX/blob/master/forumPost.md

**Clip planes:**
- **`Camera 00` default of 310:** reported by a modder on the forum. **UNVERIFIED** and suspicious; it may be a `farClipPlane` value rather than the near clip. Dump it at runtime. https://forum.kerbalspaceprogram.com/topic/144718-adjusting-clipping-plane-for-cameras
- **Scatterer near-clip override:** default 0.5 (`DataSerialization/MainSettingsReadWrite.cs:27`, `Scatterer.cs:442-446`).
- **Kopernicus map camera:** sets `PlanetariumCamera.Camera.farClipPlane = 1e14f` only when `version_minor >= 9 && < 11`, i.e. KSP 1.9 and 1.10. This is `FixFlickeringOrbitLines`, at `RuntimeUtility/RuntimeUtility.cs:775-781`.
- **Parallax culling fallback (non-DX11):** `farCam.farClipPlane`, or 25000 (`RuntimeOperations.cs:208-212`).
- **TextureReplacer's reflection cameras use their own values, not stock ones** (`Reflections.cs:152-179`):

  | Pass | `farClipPlane` | `cullingMask` |
  |---|---|---|
  | Skybox | 100 | `1<<18` |
  | Scaled | 3.0e7 | `(1<<9)\|(1<<10)\|(1<<23)` |
  | Scene | 110000 | `(1<<0)\|(1<<15)\|(1<<17)` |

### 1.2 Layers

EVE's `Utils/Tools.cs:15-38` defines enum `Tools.Layer` (confirmed):

| # | Name |
|---|---|
| 0 | Default |
| 1 | TransparentFX |
| 4 | Water |
| 5 | UI |
| 9 | Atmosphere |
| 10 | Scaled |
| 15 | Local |
| 16 | Kerbals |
| 18 | Sky |
| 19 | Parts |
| 20 | Internal |
| 23 | ScaledSpaceSun |

The same file defines enum `Tools.Queue`: Background 1000, Geometry 2000, AlphaTest 2450, Transparent 3000, Overlay 4000.

TextureReplacer (`Reflections.cs:196-229`) labels layer 17 as kerbals, while EVE says 16. Which one is right is **UNVERIFIED**; it does not matter for us. TextureReplacer agrees with EVE on the layers we use: 18 is the skybox ("galaxy cube space"), 9, 10 and 23 are scaled space.

Render queues set by mods:

| Value | Set by | Source |
|---|---|---|
| 2998 | Scatterer, sun-corona children | `scatterer/Utilities/Misc/Utils.cs:80-106` |
| 3005 | Scatterer, Kopernicus rings (found by `GameObject.Find(cb.name+"Ring")`) | same |
| Transparent−1 | EVE, 2D clouds | `Atmosphere/Clouds2D.cs:259` |
| Transparent+2 | EVE, cloud particles | `Atmosphere/CloudsVolume.cs:122` |

### 1.3 Skybox internals (`GalaxyCube`)

**Textures.** The cube sits on layer 18 and uses six textures named `GalaxyTex_PositiveX/NegativeX/PositiveY/NegativeY/PositiveZ/NegativeZ`. PositiveY is the "bottom face rotated by 180°" and NegativeY is the top (TextureReplacer `README.md:118-123`, confirmed).

**`GalaxyCubeControl.Instance` members seen in mod code:** `maxGalaxyColor` (Color), `glareFadeLimit` (float), `sunRef`, `transform`.
- DOE `Source-Code/DarkenSky.cs:20-92`
- Kopernicus `RuntimeUtility/StarLightSwitcher.cs:87`
- Principia `ksp_plugin_adapter.cs:2316-2324`

**`SkySphereControl` has `sunRef` too.** Kopernicus sets it on every instance returned by `Resources.FindObjectsOfTypeAll<SkySphereControl>()` (`StarLightSwitcher.cs:87-90`).

**Main menu.** A forum report says the main-menu cube has no `GalaxyCubeControl`. **UNVERIFIED.**

**Orientation (Principia).** Principia rotates the cube in a `RenderingActions.pre_cull` component attached to `ScaledCamera.Instance.galaxyCamera.gameObject`. This runs only while `PluginRunning()` (`ksp_plugin_adapter.cs:1131-1134, 2316-2324`). The assignment is:

```
GalaxyCubeControl.Instance.transform.rotation =
    plugin_.CelestialSphereRotation() * (Inverse(Planetarium.Rotation) * cube.rotation)
```

In map view it also rotates `galaxyCamera.transform.rotation` (`planetarium_camera_adjuster.cs:96-99`).

**What we infer from that.** The stock cube's rotation includes `Planetarium.Rotation`, because Principia's formula divides it out. Whether stock `GalaxyCubeControl` writes the rotation every frame, and when (Update or LateUpdate), is **UNVERIFIED**. Either way, children of the cube transform inherit its final rotation at cull time.

**Brightness (DOE).**
- DOE dims the sky by writing `maxGalaxyColor` each `Update` from body angular size and sun angle. It sets `glareFadeLimit = 1f`.
- It caches the original values and restores them when the feature is disabled (`DarkenSky.cs:23-39, 87-92`, confirmed).
- `FlareDraw.cs:530` derives a dim factor from `maxGalaxyColor.r`.
- The stock glare-fade algorithm is **UNVERIFIED**.

### 1.4 Coordinates and precision

**Scaled space is 6000:1.**
- Kopernicus defines `INVSCALEFACTOR = 1f/6000f` (`Configuration/AtmosphereFromGroundLoader.cs:49`).
- Mods use `ScaledSpace.ScaleFactor`, `ScaledSpace.InverseScaleFactor`, `ScaledSpace.LocalToScaledSpace` and `ScaledSpace.ScaledToLocalSpace`.

**Interstellar distances do not fit in floats.**
- 1 ly = 9.46e15 m = 1.577e12 scaled units. That value lies in [2^40, 2^41).
- The float spacing there is 2^17 = 131072 scaled units, about 7.9e8 m.
- So nearby stars cannot be real positioned objects in scaled space.
- Very wide in-system orbits (1e7–1e8 scaled units) already sit next to clip-plane and precision limits. This is our own analysis.

**Kopernicus works around two float-precision problems:**
- Bodies under about 409 m render black "in editor" because of "imprecision in the default matrix inverse used by unity's shaders" (`Utility.cs:366-367`). This is an editor-scene issue only.
- Vessel switches produce a floating-origin offset error of 50–250 km (`RuntimeUtility/PreciseFloatingOrigin.cs:58-80`).

**Rotating frame:**
- `CelestialBody.inverseRotation` and `inverseRotThresholdAltitude` exist.
- Kopernicus patches `OrbitPhysicsManager.setDominantBody` to set `outgoing.inverseRotation = false` (`Patches/OrbitPhysicsManager_setDominantBody.cs:30-42`).
- Principia reads `FlightGlobals.currentMainBody?.inverseRotation` (`ksp_plugin_adapter.cs:2019`).
- `Planetarium.InverseRotAngle` changes while in the rotating frame (`planetarium_camera_adjuster.cs:82-90`).

**Floating origin and Krakensbane.** The galaxy camera only rotates, so stars on layer 18 are unaffected by origin shifts. Anything drawn on layers 10 or 15 would be shifted by floating-origin moves and Krakensbane velocity frames. This is inferred from the camera's role; the stock code was not inspected.

---

## 2. How existing mods do the sky and distant objects

### 2.1 Skybox replacement

**TextureReplacer** (`Replacer.cs:92-130`, called from `TRActivator.cs:88`)
- `OnBeginScene` walks `Resources.FindObjectsOfTypeAll<Material>()` (`:102`).
- It matches each `material.mainTexture.name` against a map of replacements and swaps `mainTexture`.
- `GalaxyTex_*` textures get `wrapMode = Clamp` when the replacement map is built (`:235-238`), not per material.
- Most skybox packs work through this mechanism.
- Implication: assigning our own textures (or `RenderTexture`s) to the GalaxyTex materials is a path known to work. TextureReplacer re-applies its textures on every scene start, so we must write after it.

**Kopernicus does not replace the skybox.** It only rebinds `GalaxyCubeControl.Instance.sunRef` and `SkySphereControl.sunRef` to the active `KopernicusStar` (`StarLightSwitcher.cs:87-90`). A grep of its tree finds no `GalaxyTex`.

**CinematicShaders** (https://spacedock.info/mod/4166/CinematicShaders%20(For%20Windows))
- The SpaceDock description says it "completely overhauls the stock Galaxy Camera" with a catalog-driven, procedural starfield: Hipparcos or procedural `.bin` catalogs in `PluginData\StarCatalogs`.
- It is Windows-only, requires "Deferred", shows no stars in the main menu, and lists a known issue: "Some stars may flicker or twinkle due to z-fighting."
- **UNVERIFIED:** neither the page nor the source was re-checked in the fact-check pass, and the source repo https://github.com/DGerry83/CinematicShaders returned 404. It is the closest prior art.

### 2.2 Distant Object Enhancement flares (`TheDarkBadger_DistantObject/Source-Code/FlareDraw.cs`)

**How DOE draws flares:**
- **Model and shader:** `GameDatabase.Instance.GetModel("DistantObject/Flare/model")` with `Shader.Find("KSP/Alpha/Unlit Transparent")` (`:181, :196, :280-305`).
- **Layer 15.** The comment at `:295-305` says layer 10 "introduces ghost flares that render for a while before fading away". This was observed "with KSP 1.0"; the move to 15 was Valerian's proposal.
- **Distance:** clamped between `MinFlareDistance = 739760` and `MaxFlareDistance = 750000` (`:19-21, :58`). Each flare billboards with `transform.LookAt(camPos)`.
- **Body flare size:** `resizeFactor = -750*(brightness-5)*(0.7+0.99*camFOV)/70*flareSize` (`:62`).
- **Vessel flare size:** `0.002*targetDist*brightness*(0.7+0.99*camFOV)/70*flareSize` (`:109`).
- **Hiding:** a flare is hidden when the body's scaled renderer is visible (`:68`), or when a larger body or the sun covers it angularly (`:423-432`).

**Picking** (`:566-614`):
- `FlightCamera.fetch.mainCamera.ScreenPointToRay(Input.mousePosition)`, then `Vector3d.Angle(vectorToBody, mouseRay.direction) < 1.0`, with ties broken by largest radius (`:584-590`).
- It skips the active vessel's mainBody and any flare with alpha 0.
- Vessels are picked in a separate loop (`:614`).

**Hard-coded assumptions:**
- `FlightGlobals.Bodies[0]` is the sun (`DarkenSky.cs:67`; `FlareDraw.cs:39, 285, 391, 483-484, 547`).
- `Bodies[1]` is a planet of `Bodies[0]`: the "Kerbin" luminosity reference (`FlareDraw.cs:235-245`).
- DOE iterates every body in `FlightGlobals.Bodies` that has a MapObject. Unused pool bodies would therefore still get flares.

### 2.3 Custom shaders and AssetBundles

| Mod | How it picks and loads bundles | Source |
|---|---|---|
| Scatterer | Loads `scatterershaders-directx` when `Application.platform == RuntimePlatform.WindowsPlayer && SystemInfo.graphicsDeviceVersion.StartsWith("Direct")`, otherwise `-opengl`. Loads through `new WWW("file://"+path).assetBundle`, calls `LoadAllAssets<Shader/ComputeShader/Texture>()`, then `bundle.Unload(false)`. | `Utilities/Shader/ShaderReplacer.cs:51-92` |
| Parallax-Continued | Ships `-windows.unity3d` (DX11, DX12 and Vulkan in one bundle), `-linux.unity3d` and `-macosx.unity3d`. Windows OpenGL (OpenGLCore/ES2/ES3) is sent to `-linux`; an unknown platform also falls back to linux. Loads with `AssetBundle.LoadFromFileAsync`. Logs `!shader.isSupported`, and logs when a ComputeShader is loaded but `!SystemInfo.supportsComputeShaders`. | `Mod Source/Parallax/AssetBundleLoader.cs:32-160` |
| Kopernicus | Ships `-windows`, `-linux` and `-macosx`, chosen by `Application.platform`. | `Components/ShaderLoader.cs:60-70` |

**Building the bundles:**
- **Parallax, Unity 2019 branch** (`Assets/Scripts/Tools/ShaderBundleBuilder.cs:38-90`):
  - targets `StandaloneWindows`, `StandaloneOSX` and `StandaloneLinux64`;
  - uses `DeterministicAssetBundle | ForceRebuildAssetBundle`.
- **Parallax, Unity 6 branch:** pins graphics APIs with `PlayerSettings.SetUseDefaultGraphicsAPIs(target,false)` and `SetGraphicsAPIs`.
  - Windows: D3D11, D3D12 and Vulkan.
  - macOS: Metal.
  - Linux: Vulkan and OpenGLCore.
- **KSPBuildTools' `build-assetbundles` action** (`action.yml:5-7`, `AssetBundleBuilder.cs:28-45`):
  - default `unity-version` is 2019.4.18f1, and it needs GameCI license secrets;
  - sets the `StandaloneWindows64` APIs to {OpenGLCore, Direct3D11};
  - builds only that target, with `ChunkBasedCompression`;
  - produces no Metal variants.
  - Because the bundle also contains OpenGLCore variants, it might serve Linux GL as well; Parallax does the reverse for Windows GL. **UNVERIFIED** in practice.
- **Unity docs:** bundles are built per `BuildTarget` (https://docs.unity3d.com/2019.4/Documentation/Manual/AssetBundles-Building.html).

### 2.4 Instanced and compute rendering in an existing mod (Parallax)

**Buffers** (`Scatter System/ScatterRenderer.cs:300-415`):
- `ComputeBufferType.Append` output buffers;
- `IndirectArguments` args buffers;
- `ComputeBuffer.CopyCount(output, args, 4)`;
- `SetCounterValue(0)`.

**Draw call:**

```
Graphics.DrawMeshInstancedIndirect(mesh, 0, mat, rendererBounds, args, 0, null, ShadowCastingMode.On, true, 15, cam)
```

**Cameras** (`ScatterManager.cs:236-249`):
- When `graphicsDeviceType == Direct3D11`, it draws once into `RuntimeOperations.MainCamera`.
- Otherwise it calls `RenderInCameras(FlightCamera.fetch.cameras)`.

**Hooks:** `Camera.onPreCull` (`ScatterManager.cs:36`, `Scaled System/RaymarchedShadows.cs:125`).

**Requirements:** `SystemInfo.supportsComputeShaders` and `supportsAsyncGPUReadback`. It logs macOS-on-OpenGL as unsupported ("install CrossOver ... D3DMetal") (`Debugging/ParallaxSystemInfo.cs:23-52`). So some Mac users run KSP under OpenGL. Whether the macOS player defaults to Metal is **UNVERIFIED**.

### 2.5 Post-processing and atmosphere mods: where they hook

**TUFX** (`TexturesUnlimitedFXLoader.cs:528-576`)
- **Where it adds `PostProcessLayer` (PPv2):** `Camera.main` (main menu, KSC), editor cameras, `InternalCamera`, `ScaledCamera.Instance.cam` and `FlightCamera.fetch.mainCamera`.
- **HDR:** sets `allowHDR = profile.HDREnabled`.
- **Volume layers:** layer 1 on the final camera, layer 0 on the others.
- **Primary camera.** The primary camera gets the profile's main anti-aliasing mode, which may be TAA. Comment: "motion vectors aren't shared between cameras, and applying TAA on multiple cameras will produce smearing". In the Tracking Station, and whenever `MapView.MapIsEnabled`, the primary camera is the **scaled camera**.
- **Secondary cameras** get `SecondaryCameraAntialiasing`, e.g. SMAA or FXAA.
- **MSAA** is turned off with HDR bloom.
- **No `galaxyCamera` reference** appears anywhere in TUFX.

**Scatterer** (`Scatterer.cs:102-210`)
- **Anti-aliasing:** sets `QualitySettings.antiAliasing = 0` in Flight and Space Center (`:110`). Optionally adds SMAA or TAA to the near, far and scaled cameras (`:119`).
- **Motion vectors:** replaces the built-in motion-vector shader with `GraphicsSettings.SetCustomShader(BuiltinShaderType.MotionVectors, ...)`, to fix "NaN motion vectors on the scaled camera's skybox" (`:181-184`).
- **Init timing:** initializes after 5 `WaitForFixedUpdate`s, "for EVE, TUFX and the game to finish setting up".
- **Body lookup:** binds configs by name with `FlightGlobals.Bodies.SingleOrDefault(_cb => _cb.GetName() == ...)` (`DataSerialization/ScattererCelestialBody.cs:63`). `SingleOrDefault` **throws if two bodies share a name.**

**EVE**
- **Body lookup:** `Tools.GetCelestialBody(string)`, which is `FlightGlobals.Bodies.FirstOrDefault(n => n.bodyName == body)` (`Utils/Tools.cs:124-130`).
- **Command buffers:** only `CameraEvent.AfterForwardOpaque` and `AfterForwardAlpha` (`Utils/MaterialPQS.cs:89-113`, `Atmosphere/DeferredVolumetricCloudsRenderer.cs:107-126`).
- **Layers:** clouds on 10 (scaled) and 15 (local).

---

## 3. Platform feasibility (Unity 2019.4)

| Feature | Win DX11 | Win DX12 (Scatterer, if installed, forces the D3D11 path) | Linux OpenGLCore | Linux Vulkan | macOS Metal | macOS OpenGL 4.1 |
|---|---|---|---|---|---|---|
| GPU instancing (`DrawMeshInstanced`, ≤1023 per call; needs `Material.enableInstancing`) | yes | yes | yes (4.1+) | yes (needs `maxcount`) | UNVERIFIED (not listed in docs) | yes (4.1+) |
| Compute / `StructuredBuffer` | yes | yes | yes (4.3+) | yes | yes | **no** |
| `DrawMeshInstancedIndirect` / `DrawProcedural(Indirect)` | yes | yes | yes | yes | yes | no |
| Geometry shaders | yes | yes | yes | yes | **no** | yes |
| Point topology + `PSIZE` | deprecated in D3D10+ | same | works with program point size | UNVERIFIED | undefined unless set | yes |
| `AsyncGPUReadback` | yes | yes | UNVERIFIED | yes | yes | UNVERIFIED |

Sources:
- **Instancing:** https://docs.unity3d.com/2019.4/Documentation/Manual/GPUInstancing.html.
  - Lists DX11/DX12, "OpenGL Core 4.1+/ES3.0+", Vulkan, consoles and WebGL. Metal is not listed.
  - `maxcount` (default 500) is needed on "Vulkan, Xbox One and Switch".
  - The 1023-per-call limit is at https://docs.unity3d.com/2019.4/Documentation/ScriptReference/Graphics.DrawMeshInstanced.html.
- **Compute:** https://docs.unity3d.com/2019.4/Documentation/Manual/class-ComputeShader.html.
  - "Mac OS X does not support OpenGL 4.3".
  - No texture atomics on "Metal (for iOS and tvOS)"; no `GetDimensions` on buffers.
  - New buffers are undefined until initialized; out-of-bounds access can crash off DX11; bind every declared resource.
- **Indirect drawing:** https://docs.unity3d.com/2019.4/Documentation/ScriptReference/Graphics.DrawMeshInstancedIndirect.html.
  - No culling beyond the `bounds` passed in; `camera = null` draws in all cameras.
  - The args buffer holds 5 uints; the sample uses `#pragma target 4.5`.
  - See also https://docs.unity3d.com/2019.4/Documentation/ScriptReference/Graphics.DrawProcedural.html.
- **Metal:** https://docs.unity3d.com/ru/2019.4/Manual/Metal.html. Point size is undefined on Metal: https://issuetracker.unity.com/issues/10860/shadergraph-shader-does-not-support-rendering-point-topology-on-metal
- **D3D10 point sprites:** https://learn.microsoft.com/en-us/windows/win32/direct3d10/d3d10-graphics-programming-guide-api-features-deprecated and https://learn.microsoft.com/en-nz/archive/blogs/ivanne/multiple-ways-to-render-point-sprites-in-dx11
- **`AsyncGPUReadback`** "adds a few frames of latency": https://docs.unity3d.com/2019.4/Documentation/ScriptReference/Rendering.AsyncGPUReadback.html

**Conclusion: expand quads in the vertex shader.** Two ways to feed it:
- `DrawProcedural` with `SV_VertexID`/`SV_InstanceID` reading a `StructuredBuffer`;
- a static mesh of N quads with per-vertex attributes, which works everywhere, including GL 4.1.

Avoid geometry shaders and `PSIZE`. Compute must stay optional.

---

## 4. Rendering design for KSP-ProceduralGalaxies

### 4.1 Sky tiers (direction-only, in the galaxy camera)

**1. Far tier: galaxy band, nebulae, unresolved stars.**
- **Format:** bake one cubemap per current system, 6 faces at 1024² (2048² as a high-quality option).
- **How to bake:** use `Camera.RenderToCubemap(rt, faceMask)`, one face per frame. TextureReplacer uses this pattern: `faceMask = 1 << currentFace`, or `0x3f` when forced (`Reflections.cs:152-179`).
- **Contents:** the seed-driven density field of the disc and arms, nebula impostors raymarched once at bake time, and millions of faint point splats.
- **How to apply:** either write the faces into the GalaxyTex materials, or hide the stock cube renderers and draw our own cube on layer 18.
- **Re-baking:** not needed inside a system. During interstellar transit, re-bake every N ly with a crossfade.

**2. Mid tier: resolved stars within about 50–500 ly.**
- **Geometry:** 10k–200k vertex-expanded quads. Size comes from apparent magnitude, clamped to 1–3 px with sub-pixel alpha. Additive blending, `ZWrite Off`.
- **Drawing:** draw only into `galaxyCamera`, via `DrawProcedural(..., camera: galaxyCam, layer 18)` or a plain `MeshRenderer` on layer 18.
- **UNVERIFIED:** which `CameraEvent` fires on a camera whose sky is cube geometry rather than a Unity Skybox.
- **Parenting:** parent to `GalaxyCubeControl.Instance.transform`.

**3. Near tier: selectable stars, hundreds to thousands.** The same pass, plus a CPU list for labels and picking, plus an optional glow sprite.

**4. In-system tier: real pooled `CelestialBody`s.**
- The current star acts as the Sun.
- On every re-skin, set `GalaxyCubeControl.Instance.sunRef` and every `SkySphereControl.sunRef` to it.

**Colour space.** We found no proof of KSP's project colour space. TUFX contains branches on `QualitySettings.activeColorSpace` (`PostProcessing/PostProcessRenderContext.cs:335`, `Utils/RuntimeUtilities.cs:915`), which shows only that code paths exist for both. KSP 1.12 is commonly said to render in Gamma space; that is **UNVERIFIED**.
- At startup, log `QualitySettings.activeColorSpace`.
- Choose sRGB vs linear cubemap formats from that value.
- Do additive star blending with a known transfer function.

**Galaxy camera FOV.** The galaxy camera's FOV follows zoom (and telescope mods). Compute pixel-size clamps from `galaxyCamera.fieldOfView` and `pixelHeight`, not from the main camera. This follows the camera's role, but the exact coupling is **UNVERIFIED**; probe it at runtime.

**Update timing.** Write star transforms and buffers from a pre-cull hook on the galaxy camera, the same way as Principia's `RenderingActions`. Writing them in `Update` risks one frame of lag against camera rotations that KSP or Principia set later. Inferred; **UNVERIFIED**.

**Scenes.** Check every scene for whether `galaxyCamera` and `GalaxyCubeControl.Instance` exist (flight, map, Tracking Station, KSC, editor, main menu), and null-guard. **UNVERIFIED** for KSC and the editor.

### 4.2 Picking

**Method: CPU angular bins.**
- Put near-tier star directions in cube-face bins, about 6×64² cells.
- On click, cast `ScreenPointToRay(Input.mousePosition)` from the active camera: `FlightCamera.fetch.mainCamera` in flight, `PlanetariumCamera.Camera` in map view and the Tracking Station.
- Rotate the ray into the cube frame with `Quaternion.Inverse(GalaxyCubeControl.Instance.transform.rotation)`.
- Score candidates by angular distance in pixels (angle / FOV × screen height) against a 6–10 px threshold, then by brightness. This is DOE's cone test made resolution-aware (`FlareDraw.cs:575-590`).

**Labels.**
- Get positions with `WorldToScreenPoint` (as DOE does at `FlareDraw.cs:895`).
- Discard points with `z < 0`, which are behind the camera.
- Account for `GameSettings.UI_SCALE` when sizing labels. Its exact effect on IMGUI vs uGUI coordinates is **UNVERIFIED**.
- Update labels at 10 Hz.

**Map view.** TUFX may run TAA on the scaled camera there. Labels are UI, so they are unaffected, but sub-pixel stars in map view should still live on the galaxy camera.

**Why not GPU ID-buffer picking:** it needs an extra render-target pass plus `AsyncGPUReadback` (a few frames of latency, uncertain on GL).

### 4.3 Performance budgets (estimates for a GTX 1060-class GPU at 1080p)

| Item | Budget |
|---|---|
| 100k star quads, additive, 1–3 px | about 0.2–0.5 ms GPU, 1 draw call |
| 200k stars × 32 B | 6.4 MB |
| Cubemap 6×1024² RGBA8 | 25.2 MB without mips, about 33.5 MB with (recommended) |
| Cubemap 6×2048² RGBA8 | 100.7 MB without mips, about 134 MB with |
| Cubemap 6×2048² RGBA16F | 201 MB without mips, about 268 MB with (too heavy) |
| Total sky per frame | ≤ 1 ms GPU, ≤ 0.3 ms main-thread CPU |
| Bake | at least 6 frames, ≤ 4 ms each, never during staging or landing |

KSP is usually limited by CPU and physics, not GPU. So:
- generate star data off-thread;
- do the uploads (`ComputeBuffer.SetData`, `Mesh.SetVertices`) on the main thread, sliced across frames.

---

## 5. Quirks and gotchas

1. **DX11 vs OpenGL camera split.** DX11 has one local camera, OpenGL has two. DX12 and Vulkan take Parallax's per-camera path, and the Scatterer DX12 hack applies only when Scatterer is installed. Drawing on the galaxy camera avoids all of this.
2. **Reversed Z on DX11, DX12 and Metal.** Use `UNITY_REVERSED_Z` and Unity's macros; never hand-write depth compares.
3. **Layer 10 "ghost" flares.** DOE observed them in KSP 1.0 and moved its flares to layer 15. Use layer 18 for sky objects.
4. **Scaled-space float precision.** The float spacing at 1 ly is about 1.3e5 scaled units (about 7.9e8 m). Keep stars as directions plus magnitudes only.
5. **Name-keyed mods break when pooled bodies are re-skinned.**
   - Scatterer looks bodies up with `SingleOrDefault(GetName())` (it throws on duplicates) and finds rings with `GameObject.Find(cb.name+"Ring")`.
   - EVE looks bodies up with `FirstOrDefault(bodyName)`.
   - Fix: give pool bodies unique, stable names that cannot collide with stock or other mods' names (for example `PG_Body_07`), and never change `bodyName` after load.
   - A re-skinned pool body keeps the EVE/Scatterer config bound to its internal name. Ship no such configs, or expose a re-init hook.
6. **DOE's ordering assumptions.** It treats `Bodies[0]` as the sun and `Bodies[1]` as a planet of it. Keep both in the pool order.
7. **DOE flares inactive pool bodies.** DOE iterates every body with a MapObject. Hide or move unused pool bodies so they don't get flares, and hide their orbit renderers.
8. **Update `sunRef` on star change,** on `GalaxyCubeControl` and on every `SkySphereControl`.
9. **Rotating frame.** Clear `inverseRotation` on bodies that are no longer dominant, and reset it on re-skinned bodies.
10. **Principia rewrites the cube and galaxy camera rotation in pre-cull** (only while its plugin is running). Parent to the cube and never write the cube's rotation ourselves.
11. **DOE owns `maxGalaxyColor` and `glareFadeLimit`,** and caches and restores them. Read them for exposure coupling, but never write them when DOE is present.
12. **TextureReplacer re-applies on every scene start.** Write GalaxyTex textures after it (scene-loaded event plus a frame delay), or defer to it.
13. **TAA smearing and twinkle.** Scatterer may put TAA on the scaled camera. TUFX puts its main AA mode on the primary camera, which is the scaled camera in map view and the Tracking Station. Neither touches the galaxy camera in the code we reviewed. CinematicShaders reports z-fighting flicker (unverified), so draw stars with additive blending and `ZWrite Off`.
14. **HDR and bloom.** TUFX toggles `allowHDR` on the scaled and flight cameras. Whether its bloom affects galaxy-camera pixels in the shared target is **UNVERIFIED**; test it.
15. **MSAA is off** under Scatterer and under TUFX with HDR bloom. Use analytic edge falloff in the shader.
16. **No geometry shaders on Metal, and `PSIZE` is unreliable.** Expand quads in the vertex shader.
17. **No compute on macOS OpenGL.** Keep CPU fallbacks.
18. **One bundle per platform.** Windows GL can use the linux bundle (Parallax). Check `isSupported` after loading. KSPBuildTools' default builder has no Metal.
19. **Indirect and procedural draws are not culled** beyond the bounds you pass. Use generous bounds centred on the camera.
20. **The main menu uses a single `Landscape Camera`.** It possibly has no `GalaxyCubeControl` (**UNVERIFIED**). Null-guard it.
21. **Map-view clip planes and orbit-line flicker.** Kopernicus needed `farClipPlane = 1e14f` on 1.9 and 1.10. Whether 1.12 has similar artefacts with very wide orbits is **UNVERIFIED**. Galaxies Unbound users report orbit-line flicker with many bodies (https://forum.kerbalspaceprogram.com/topic/198895-111x-1123-galaxies-unbound-a-stellar-odyssey-131143-27june-2023/page/61). Keep the pool to 30–40 bodies or fewer.

---

## 6. Recommendations

1. **Own the galaxy camera.**
   - Put sky objects on layer 18, parented to `GalaxyCubeControl.Instance.transform`.
   - Add a pre-cull helper on `galaxyCamera.gameObject`.
2. **Bake the far sky.** Use `RenderToCubemap`, one face per frame, 1024² RGBA8, keyed by seed and system and cached under PluginData. Add a config option to defer to TextureReplacer skyboxes.
3. **Draw stars with vertex-expanded quads.**
   - When `SystemInfo.supportsComputeShaders` is true, use `DrawProcedural` with a `StructuredBuffer`.
   - Otherwise use a prebuilt quad mesh with 32-bit indices.
   - No geometry shaders, no `PSIZE`.
4. **Use a magnitude-based star model.**
   - Linear flux.
   - Pixel radius clamped to [0.7, 3], with intensity carried in alpha beyond that.
   - Read the galaxy camera's FOV.
   - Optional exposure coupling to `maxGalaxyColor.r`, read-only.
   - Detect the colour space at runtime.
5. **Nebulae.** Pre-integrate them into the cubemap, plus a few soft billboards for the mid tier. Raymarch only at bake time.
6. **Picking.** Use CPU angular bins with pixel-threshold scoring. Labels at 10 Hz, with z<0 culling and UI-scale handling.
7. **Shader bundles.** Build with Unity 2019.4.18f1:
   - `StandaloneWindows64` {D3D11, OpenGLCore, Vulkan};
   - `StandaloneOSX` {Metal, OpenGLCore};
   - `StandaloneLinux64` {OpenGLCore, Vulkan}.

   Load with `LoadFromFileAsync` and validate `isSupported`.
8. **Compatibility layer.**
   - Unique, stable pool `bodyName`s.
   - Star at `Bodies[0]`, a planet at `Bodies[1]`.
   - Hide unused pool bodies from map and DOE.
   - Fire our own `onSystemChanged` event.
   - Document that EVE/Scatterer effects are unsupported on procedural bodies unless re-init hooks are added.
   - Never write cube rotation when Principia is present, nor `maxGalaxyColor` when DOE is present.
9. **Interstellar hand-off.** Fade the in-system tier out, cross-fade cubemaps, and animate star directions from double-precision observer-relative coordinates. Convert to float directions only at the end.
10. **Guardrails.** Sky ≤ 1 ms GPU and ≤ 0.3 ms main-thread CPU. Off-thread generation, sliced uploads, and a debug overlay.

### 6.1 Licences, if any code is reused

Checked from the license files in the clones:

| Mod | Licence | Source |
|---|---|---|
| Scatterer | GPL-3 | `license.md` |
| Kopernicus | LGPL-3 | `LICENSE` |
| TUFX | GPL-3, except where noted | `LICENSE.txt` |
| TextureReplacer | plugin MIT | `LICENCE.md` |
| Principia | MIT-style permission text | `LICENSE.txt` |
| DOE (TheDarkBadger fork) | CC BY 4.0 | `README.txt` |
| EVE | not confirmed. Its `License.txt` and README mention GPL for parts (the DDS loader). **UNVERIFIED** overall. | `License.txt`, README |
| Parallax-Continued | no licence file found at the top two levels; **UNVERIFIED** | |

Re-implement from the documented behaviour rather than copying GPL code, unless our mod is GPL-compatible.

---

## 7. Open questions (verify at runtime in a dev build)

1. What are the `Camera.depth`, `clearFlags`, clip planes and `cullingMask` of each camera on DX11 vs GL? This includes whether 310 is the near or far clip.
2. Does stock `GalaxyCubeControl` write the cube rotation (from `Planetarium.Rotation`) every frame, and when? How does it compute the glare fade?
3. Does the KSP 1.12.5 macOS player default to Metal or OpenGL?
4. Does TUFX bloom/HDR affect galaxy-camera pixels? Do Scatterer's sky or TAA overwrite or smear layer 18 in daylight?
5. How does CinematicShaders hook the galaxy camera, and why does it need Deferred? (Source not reachable.)
6. Which `CameraEvent` fires reliably on the galaxy camera?
7. Does `AsyncGPUReadback` work on Linux OpenGLCore?
8. Which scenes have `galaxyCamera` and `GalaxyCubeControl` (KSC, editor, main menu)? Should the main menu show the procedural galaxy?
9. How do Scatterer and EVE react to runtime `CelestialBody` changes without a scene reload? This decides whether re-skinning needs a scene switch.
10. Is `QualitySettings.activeColorSpace` Gamma or Linear in KSP 1.12.5?
11. Does the galaxy camera's FOV track flight-camera zoom exactly?

---

### Sources

**Local clones** (paths cited inline):
- Scatterer, EVE, Parallax-Continued, Kopernicus, Principia
- Distant Object Enhancement (TheDarkBadger and MOARdV forks)
- TextureReplacer, TUFX, KSPBuildTools, KSPCommunityFixes

**Unity 2019.4 docs:**
- https://docs.unity3d.com/2019.4/Documentation/Manual/class-ComputeShader.html
- https://docs.unity3d.com/2019.4/Documentation/Manual/GPUInstancing.html
- https://docs.unity3d.com/2019.4/Documentation/ScriptReference/Graphics.DrawMeshInstanced.html
- https://docs.unity3d.com/2019.4/Documentation/ScriptReference/Graphics.DrawMeshInstancedIndirect.html
- https://docs.unity3d.com/2019.4/Documentation/ScriptReference/Graphics.DrawProcedural.html
- https://docs.unity3d.com/2019.4/Documentation/ScriptReference/Rendering.AsyncGPUReadback.html
- https://docs.unity3d.com/2019.4/Documentation/Manual/AssetBundles-Building.html
- https://docs.unity3d.com/ru/2019.4/Manual/Metal.html

**Unity issue tracker:**
- https://issuetracker.unity.com/issues/10860/shadergraph-shader-does-not-support-rendering-point-topology-on-metal

**Microsoft:**
- https://learn.microsoft.com/en-us/windows/win32/direct3d10/d3d10-graphics-programming-guide-api-features-deprecated
- https://learn.microsoft.com/en-nz/archive/blogs/ivanne/multiple-ways-to-render-point-sprites-in-dx11

**KSP forum:**
- https://forum.kerbalspaceprogram.com/topic/103963-wip19x-112x-scatterer-atmospheric-scattering-00838-14082022-scattering-improvements-in-game-atmo-generation-and-multi-sun-support/page/337
- https://forum.kerbalspaceprogram.com/topic/144718-adjusting-clipping-plane-for-cameras
- https://forum.kerbalspaceprogram.com/topic/198895-111x-1123-galaxies-unbound-a-stellar-odyssey-131143-27june-2023/page/61

**Other:**
- TUFX forum post: https://github.com/shadowmage45/TUFX/blob/master/forumPost.md
- Telescope camera gist: https://gist.github.com/HappyFaceIndustries/d997e268d38bd638881e4033606216f9
- CinematicShaders: https://spacedock.info/mod/4166/CinematicShaders%20(For%20Windows). Source https://github.com/DGerry83/CinematicShaders was not reachable.
