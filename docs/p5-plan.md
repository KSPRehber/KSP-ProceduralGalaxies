# P5 plan: the generated sky, the galaxy map and our own shaders

> **Status (2026-12-03): P5 done (step 0 groups A–D, steps 1–10; results in `docs/p5-results.md`).** Research: 18 (sky and cameras), 19 (galaxy map), 20 (planet visuals and
> the shader toolchain). Owner decisions: P5 comes before P4 (travel). Visual taste tuning waits until after P5, on the
> final shaders.

P5 (00-SUMMARY §8, "Rendering LOD and galaxy map"):
- the generated galaxy becomes the sky, seen from the system you are in;
- a separate galaxy-map mode to browse the galaxy and pick a star;
- our own shaders, shipped as one bundle per platform.

It also takes the planet visuals P3 deferred: ground detail per kind, rings, scatter and lava glow.

**Exit:**
- The sky in flight, map view, the Tracking Station and the Space Center is the generated galaxy seen from the current
  system:
  - diffuse galaxy light;
  - resolved stars;
  - nebulae.
  It turns with the planet, and stars can be picked.
- The galaxy map opens in the Tracking Station, in flight and at the Space Center:
  - it zooms from the whole galaxy down to single stars;
  - a picked star shows its system and can be set as the destination (stored for P4).
- The shader bundle loads on Direct3D 11 and OpenGL and falls back to stock looks when it cannot. The macOS bundle is
  built, and is tested on the owner's Mac when it is ready.
- Generated bodies get ground detail per kind, fog in their own sky colour, rings, scatter and lava glow.
- The budgets in step 10 hold.

## Where P5 starts
- **The stock sky.**
  - It is one camera (`GalaxyCamera`, depth −4, layer 18 only) and one cube (`GalaxyCube`).
  - Both live for the whole session, in the PSystem scene.
  - The cube is six 4096² BC7 textures: 134 MB of video memory (18 §0).
- **Core has the near-sky data path.** All of it is unit-tested:
  - `VisibleStarQuery` (brightest stars from a viewpoint);
  - `SpriteMapping`, `AngularPicker`, `Photometry`, `StarColor` and `Constellations`;
  - `CloudGrid` and `CloudAggregator` (sector aggregates without generating stars);
  - `LodSelector`;
  - `DeepSkyGenerator` (nebulae, remnants, clusters);
  - `Imaging/Dxt` (the BC1/BC3 encoder from P3).
- **Core has nothing for:**
  - the far sky (no line-of-sight brightness, no cubemap faces);
  - a sky frame;
  - Kerbol's place in the galaxy. The UI measures from the centre of sector (420, 0, 0) and labels it "home"
    (`UI/GalaxyContext.cs`).
- **The plugin has no renderer, no map camera and no map host.**
  - The navigator, its panels and `VirtualList` exist.
  - Each panel keeps its own selection.
  - "Show on map", "Set as travel destination" and "View system" are listed as not built (`UI/DetailPane.cs`).
- **Planets run on stock shaders** (P3). Terrain detail textures, the fog ramp and the `AERIAL` keyword are still the
  template's (Duna's on most slots). Rings exist in Core but the mapper drops them. LandControl scatter is disabled.
- **No Unity project, no bundles.**
- **Two travel assumptions marked "TBD by owner":**
  - `TripPlanner` takes each system's frame as parallel to the galactic axes;
  - there is no home star.
  The sky must use the same frame as travel (decision 2).

## What the research found
- **Sky (18).**
  - The galaxy camera already serves flight, map view, the Tracking Station and the Space Center.
  - Anything parented to `GalaxyCube` is fixed in KSP's inertial frame and turns with the planet. Stock sets the cube's
    rotation every frame. Cube-local space is the inertial frame with y and z swapped, so orientation needs no code of
    our own.
  - Stock fades the cube through a `_Color` property block. DOE writes `maxGalaxyColor` every frame. TUFX now adds HDR
    and a post-process layer to the galaxy camera. Scatterer hangs a component on it and renders layer 18 into
    reflections.
  - Naked-eye stars come from farther out than any fixed radius. To magnitude 6.5 there are 1 284, 2 679 and 5 804
    stars within 128, 256 and 512 ly. A cold query takes 0.4, 0.8 and 4.6 s on one .NET thread.
- **Galaxy map (19).**
  - Stock map view is a camera swap, a `"MapView"` lock and an `OnMapEntered` event. The Tracking Station is map view
    in "constant mode". Stock cameras obey input locks, so no Harmony patch is needed to quiet them.
  - Escape differs per scene. At the Space Center it opens the pause menu unless `KSC_UI` is locked. The navigator only
    locks `PAUSE`, which is an existing small bug.
  - Drawing inside stock map view or the Tracking Station view is rejected. Scaled space is float, `maxDistance` is
    capped, targets must be MapObjects, and stock icons and orbit lines draw over it.
  - The galaxy holds about 8.7e10 stars. A fixed 256 ly resolve radius holds 2.6e5 stars at home but 4.8e6 at the core,
    so resolving must be budgeted by star count (about 250 k).
  - `AngularPicker` suits the sky (one fixed viewpoint), not a moving map camera. The map picks in screen space instead.
- **Planet visuals and toolchain (20).**
  - No stock planet shader can emit light. Lava glow needs our own shader.
  - Every non-Kerbin stock body uses the same terrain shader. A slot can therefore borrow any stock body's three
    quality materials (Vall's ice, Mun's regolith, Moho's dark rock) at no texture memory cost.
  - P3 probably leaves Duna's `AERIAL_ON` and red fog ramp on every Duna clone, airless moons included (UNVERIFIED).
  - Stock scatter is driven by its own latitude, longitude, altitude and noise, not by our biomes. It also resets vertex
    colours after every rebuild and can change heights. Its rock meshes and materials are reusable.
  - A first ring can use stock `Legacy Shaders/Transparent/Diffuse`. The planet's shadow on the ring and back-lit glow
    need our own shader.
  - The Linux editor offers Windows and Mac build modules for 2019.4.18f1. game-ci publishes Docker images of that exact
    version. KSPBuildTools' bundle action builds Windows only.

## Decisions
1. **The sky keeps the stock camera and cube.**
   - The six cube faces get our far-tier material. Stock still rotates and fades the cube for us.
   - Our renderers (stars, nebulae) hang under the cube on layer 18 as `PGSky`. We add no camera, and never change the
     galaxy camera's depth, mask or enabled state.
   - Each frame we copy the stock fade colour from a face's property block. We never write `maxGalaxyColor` or
     `glareFadeLimit`.
   - Stars and nebulae are additive, ZWrite off, ZTest always, `ColorMask RGB`. Star size comes from the projection in
     pixels. We draw with MeshRenderers, so Scatterer's reflection pass sees them.
   - The main menu and editor are untouched: our objects share the cube's inactive state there.
2. **One sky frame in Core**, used by the sky, the map and `TripPlanner`/`ArrivalAiming`.
   - A direction `g` in galactic axes maps to `local = swizzle(R_sys · g)`.
   - `R_sys` is a rotation per system. The default comes from a new hash stream on the star's VBID (owner input).
   - A new stream changes no existing output, so `GeneratorVersion` stays.
   - Tests:
     - a traveller arriving at B comes from where its origin star appears in B's sky;
     - the galaxy turns the same way in the sky and on the map.
3. **Home.** Kerbol stays at a fixed point: the centre of sector (420, 0, 0), as the UI already assumes. It gets a
   synthetic home VBID, and the home sky is built from that point (owner input).
4. **Sky data per system, on workers.**
   - **Near tier:** `VisibleStarQuery` within 256–512 ly to magnitude 6.5–8. Probe A9 sets the numbers. That is 3 k–19 k
     stars, built once per system: stars do not move measurably within one.
   - **Far tier:**
     - light integrated along each line of sight beyond the resolve radius, from the population averages, with disc dust
       and dark nebulae;
     - hash-placed faint stars past the radius;
     - 2048² BC1 faces through `Imaging/Dxt`: 16.8 MB. Stock's 134 MB of cube textures stay loaded: the main-menu sky
       shares them (step 0).
     - Bakes are cosmetic. They are cached per bake cell (about 512 ly), because the band hardly changes between nearby
       systems.
   - **Nebulae and clusters** become sky sprites from `DeepSkyGenerator`: angular size, surface brightness, colour, and
     dark nebulae dimming the stars behind them.
   - **One exposure model** for quads and the far tier, so a star looks equally bright baked or drawn. KSP renders in
     gamma space: blend in linear, encode sRGB.
   - The main thread only uploads, at most about 2 ms per frame, one face per frame.
5. **Sky picking:** a ray from the galaxy camera, turned into galactic axes, then `AngularPicker`. Labels at 10 Hz.
6. **The galaxy map is our own overlay mode** (19 option D).
   - It has a uniquely named camera just below KSP's UI camera, clearing to near black.
   - Its own lock `"PG_GalaxyMap"` (plus `KSC_UI` at the Space Center) quiets the stock cameras.
   - The world cameras behind it are suspended and restored.
   - In flight it leaves stock map view first and returns to it on exit.
   - Forced cleanup runs on every scene change, so the lock never stays behind.
   - It is built in the Tracking Station first, then flight, then the Space Center.
7. **Map rendering.**
   - The camera position is a `GalaxyPosition` (sector plus double offset). Every batch gets a float translation
     computed in double each frame. One render unit is 1 ly.
   - Everything is drawn with one command buffer on the map camera, so no layer is needed.
   - Four tiers:
     1. a baked top-down galaxy image with the bulge and globular clusters;
     2. cloud cells from `CloudAggregator`;
     3. static per-chunk star meshes, whose size and alpha come from apparent magnitude in the shader;
     4. labels and markers in uGUI.
   - Stars are resolved around the focus nearest-first until about 250 k are expected, with the radius clamped to
     32–256 ly.
   - Picking projects sector bounds to the screen, then tests stars brute force. It takes the brightest within 8 px,
     with ties going to the nearer star.
   - A 3D orbit camera starts top-down (owner input):
     - right-drag orbits;
     - left-drag pans;
     - the wheel zooms about the cursor;
     - a double-click flies to a star.
8. **A navigation service** in the plugin holds the selection, focus and destination, with events. The panels, the
   sky and the map share it. The destination (a star VBID) is stored in `GalaxyScenario`. P4 plans the trip from it.
9. **Our own shaders**, in a Unity 2019.4.18f1 project at `unity/PGShaders/`.
   - It builds three bundles in batchmode:
     | Bundle | Graphics APIs |
     |---|---|
     | `-windows` | Direct3D 11, OpenGLCore |
     | `-linux` | OpenGLCore, Vulkan |
     | `-macosx` | Metal, OpenGLCore |
   - The build is deterministic and LZ4-compressed. The bundles go into `GameData/ProceduralGalaxies/Shaders/`.
   - The built bundles are committed. CI builds wait for a decision on Unity licence secrets (owner input).
   - The loader picks a bundle by `Application.platform` and checks `shader.isSupported`. A missing bundle or an
     unsupported shader keeps the stock look and logs once.
   - Keywords toggled at runtime use `multi_compile_local`, since no material ships in the bundle. Lit shaders are
     surface shaders, so Scatterer's pass splitting and the Deferred mod keep working.
   - `Library/`, `Temp/` and the like stay out of git. `*.meta` files stay in. The solution never references the Unity
     project.
10. **Planet visuals: stock first, overlays where light must be added.** We never replace the stock terrain or scaled
    shaders: quality switching, fades, aerial perspective and other mods depend on them.
    - **Ground detail:** each slot borrows a donor body's three quality materials by kind:
      | Kind | Donor |
      |---|---|
      | Ice | Vall or Eeloo |
      | Moon | Mun or Tylo |
      | Lava | Moho |
      | Ocean | Laythe |
      | Rocky with air | Eve or Duna |
      - The band limits are set from our field's alpha.
      - `AERIAL_ON` is set only with an atmosphere.
      - A fog ramp is generated from the sky colour.
      - No generated detail textures.
    - **Rings:**
      - Core's `RingData` flows through the mapper as a `RingLook` (codec, validator rules, `KspMapper.Version` bump).
      - Phase 1 is an annulus `PGSlotNNRing` in scaled space on the stock transparent shader, with the AFG drawn after
        it.
      - Phase 2 is our ring shader: planet shadow, forward scattering, fade near the camera.
    - **Scatter:** our own `PGScatterMod` places stock rock meshes with tinted material copies.
      - It is driven by `TerrainField` biome and slope, built lazily per max-level quad, and pooled.
      - It follows the stock scatter settings.
      - It has no colliders, so the landed round trips stay safe.
      - LandControl stays disabled.
    - **Lava glow:** our own additive overlays.
      - In scaled space, a child renderer that copies the parent's fade and weights the glow to the night side.
      - Close up, an extra material per terrain quad (EVE's city-lights pattern). It reads a glow mask that
        `PGTerrainMod` writes to UV4.
      - Glow reads well without HDR (≤ 1). Under TUFX HDR it blooms.
11. **Versioning.**
    - The sky frame and rings add new streams or new mapped data. Rings bump `KspMapper.Version` and must pass
      `GoldenCheck --validate`.
    - The glow mask adds a new field output without changing heights or colours, so `SurfaceGenerator.Version` stays
      unless an existing output changes.
    - Sky bakes, map images and ring profiles are cosmetic and stay out of the golden check.

## Steps
Each step ends with a commit and its own checks. In-game work uses the Almost-Stock instance and the KSP Agent Bridge.
Step 3 onwards needs Unity, which the owner installs.

### Step 0: probes and the toolchain
The research reports list each probe with what it decides (18 §8, 19 §8, 20 §7). Grouped:
- **A. Sky.**
  1. Camera census per scene, including every layer-18 renderer.
  2. The frame check: a marker on Duna stays put through time warp and frame switches.
  3. Fade readback against stock, with and without DOE.
  4. Swapping the face materials frees the 128 MiB, and the main-menu sky stays stock.
  5. Composition: planets, atmosphere limb and flare over the stars.
  6. Glare toward a foreign star.
- **B. Map host.**
  1. UI canvas census.
  2. Suspend and restore the cameras 20 times, with frame time.
  3. What the lock blocks, including stock map view's own lock.
  4. Leaving and re-entering map view.
  5. Command-buffer drawing and free layers.
  6. Escape and scene changes with the map open.
  7. Jitter at a 0.01 ly view.
- **C. Cost under Mono, in game.**
  1. `VisibleStarQuery` at 256 and 512 ly, cold and warm, with GC counts.
  2. A far-tier prototype bake.
  3. Star generation speed.
  4. The colour space.
  5. Cubemap upload: copy support, `LoadRawTextureData` timing.
  6. 20 k and 200 k test quads in the sky, 250 k on the map: frame time.
- **D. Terrain materials.**
  1. G1 donor materials on an ice moon.
  2. G2 colour combine.
  3. G3 the aerial and fog ramp on Duna clones.
  4. G4 fade directions and render queues.
  5. G9 a settings round trip.
- **E. Glow, rings, scatter.**
  1. G5 and G6 interim lava glow (only to settle the P3 hot-Jupiter question).
  2. G7 the stock-shader ring.
  3. G8 the scatter cost baseline.
- **F. Toolchain.**
  1. E1 the editor on CachyOS.
  2. E2 three targets from one editor.
  3. E3 the Docker fallback.
  4. E4 deterministic output.
  5. E5 runtime keywords.
  6. G10 graphics device per API.
  7. G11 a one-shader test bundle on D3D11 (Proton) and OpenGL, checking `isSupported`.

**Done when** the UNVERIFIED rows of research 18–20 carry results, and the test bundle renders in game.

**Groups A–D done (2026-12-01)** with `tools/ingame/p5step0.py` and the dev routes in `Dev/P5Probe.cs`. Groups E and F
run at the start of steps 7–9 and once Unity is installed.
- **Cameras (A1, B1).** Every scene has the galaxy camera (depth −4, layer 18 only, near 0.1, far 20, FOV 60, HDR off,
  MSAA on) and `Camera ScaledSpace` (−3). Flight adds `Camera 00` (0) and `markerCam` (1). Map view adds two MapFX
  cameras (88, 89). The UI cameras are at 90 and 91. Only the six cube faces draw on layer 18 (queue 2000). There was no
  `Camera 01` on this install.
- **Sky frame (A2).**
  - The cube maps an inertial vector `c` to `Planetarium.Zup.WorldToLocal(c).xzy` exactly (0.00°), in every scene.
  - Directions stored once in the cube's local space stayed on 17 distant bodies through 1 000× warp, on the ground and
    in orbit: drift below 0.00001°. A star mesh under the cube needs no per-frame code.
- **Fade (A3).** The faces' colour is white in map view, the Tracking Station and orbit. It is black by day at the Space
  Center (day fade 464 against the scene's limit of 500). DOE was not installed.
- **Face swap (A4, A5).**
  - Swapping the face materials works, and planets still cover the sky.
  - Texture memory cannot be measured in a release build (`Profiler` reports 0).
  - The stock cube textures stay loaded, because the main-menu sky shares them. Our far tier therefore adds about
    17 MB rather than saving 117 MB.
- **Mono cost (C).**
  - `VisibleStarQuery` from home, on one worker in game:

    | Half-width | Stars | Cold | Warm | Collections (gen 0/1/2) |
    |---|---|---|---|---|
    | 256 ly | 2 799 | 3.1 s | 6 ms | 10/10/10 |
    | 512 ly | 5 846 | 17.6 s | 24 ms | 59/59/59 |

    That is about four times slower than .NET. Step 2 must spread the sector work over workers and cache it.
    Default: 256 ly, with baked points beyond.
  - Colour space Gamma. Direct3D 11 (DXVK, feature level 11.1, shader model 5.0).
  - A 2048² BC1 face with mips uploads in 0.7 ms; a copy into a cubemap face takes 4.8 ms.
  - `Cubemap.SetPixelData` exists.
- **Star quads (C6).** 20 k and 200 k additive 2 px quads under the cube left the frame time at 6.94 ms. The game is
  capped at 144 Hz, so this is an upper bound, not a measurement.
- **Map host (B2–B4).**
  - In the Tracking Station, the Space Center and flight, our camera at depth 89 with the world cameras behind it
    suspended worked.
  - Stock never re-enabled a camera, and 20 open/close cycles changed nothing.
  - In flight the mode leaves map view and returns to it.
  - In the Tracking Station, the stock map icons and the tracked-objects list still draw on top (UI camera). The map
    must hide them.
  - Escape was not tested (it needs a key press).
- **Terrain materials (D).**
  - All 28 Duna-clone slots shared Duna's own quality materials.
  - Donor copies (Mun, Vall) replaced them per slot and restored cleanly.
  - Detail textures multiply the vertex colour: grey fills darken it, white fills lighten it. `_tintColor.a` showed no
    effect. So donors are chosen to be neutral.
  - Aerial perspective on or off made no visible difference on an airless moon at 10 km.
  - Duna's dune ripples on an airless moon are confirmed in screenshots.
  - Render queues: terrain 2000, scaled 2000.

### Step 1: ground detail and fog on stock shaders
No bundle needed. It fixes what P3 left on the templates.
- `AERIAL_ON` only with an atmosphere, and a fog ramp generated from the sky colour.
- Donor quality materials per kind, with band limits matched to our field. Restored and destroyed on Park.
- The giant material picked by graphics quality on `OnGameSettingsApplied`.
- **In game:**
  - screenshots per kind at 50 m, 1 km and 10 km, before and after;
  - a terrain-quality round trip (3 → 0 → 3) with no leaked materials;
  - the P3 landed round trip still passes.

**Done (2026-12-01).** `Pool/SlotTerrainMaterials.cs`, called from the re-skin before `RebuildSphere`, and from Park.
- **Donors by kind:**

  | Kind | Airless | With air |
  |---|---|---|
  | Moon | Mun, Tylo, Ike | Dres, Duna |
  | Icy moon, ice | Vall, Minmus | Vall, Minmus |
  | Lava | Moho | Moho |
  | Rocky | Dres, Mun | Duna, Dres |
  | Ocean | Laythe | Laythe |

  The surface seed picks one. Eeloo was dropped: its materials set no texturing keywords and its low quality is a
  five-band shader, so the ground showed only our vertex colour.
- **On every copy:**
  - the low band is 0–0.25 of our alpha; the high band is 0.8–0.95 when the donor has a high texture;
  - `AERIAL_ON` only with air, at the template's fog density;
  - a fog ramp from the sky colour, shaped like Duna's stock ramp.
- **Park** restores the template's materials and destroys ours.
- **Giant slots** keep the stock switcher's materials and swap them on a graphics-quality change in the Settings scene
  (stock's rule), then rebuild their bands.
- **In game** (`tools/ingame/p5step1.py`):
  - every shown solid slot has its own donor set, and none share Duna's any more;
  - over 14 system swaps, 78 materials and 4 fog ramps of ours throughout: no leak;
  - daylight screenshots: Tylo regolith on an airless moon, Vall ice with blue horizon fog on an ice world with air, and
    Minmus ice on an icy moon.
- **Not tested:**
  - the ocean world's look (the test spot stays on its night side);
  - the Settings-scene round trip (the bridge cannot open that scene);
  - the landed round trips were not rerun. Materials do not touch colliders, and every test landing held.

### Step 2: Core sky data
- `SkyFrame`: `R_sys` and the swizzle, shared with `TripPlanner` and `ArrivalAiming`. Travel-consistency and
  handedness tests.
- The home position and its VBID.
- The far-tier integrator: an emissivity grid per seed with trilinear lookups, dust, and baked faint stars.
- The face rasteriser, sRGB encoding and BC1 through `Dxt`. A bake-cell cache.
- One exposure model.
- Nebula and cluster sky sprites. A field-only `DeepSkyGenerator` call.
- The star packer: star list to vertex arrays.
- Public per-sector photometry, and a cache bounded by bytes.
- **Tests and benchmarks** under .NET and Mono:
  - the bake matches a brute-force line integral;
  - a baked star matches a drawn one in brightness;
  - timings feed the budgets.

**Done (2026-12-01).** In `src/ProceduralGalaxies.Core/Sky/` and `MapData/`. 339 Core tests pass, and the golden check
passes under .NET and Mono. No generated output changed.
- **`SkyFrame`, `HomeSystem`, `SkyExposure`.**
  - Each system's frame is a uniform random rotation drawn from its star's VBID on a new hash stream. Home is a fixed
    60.2° tilt.
  - Kerbol sits at the centre of sector (420, 0, 0), with a synthetic VBID.
  - One brightness scale: energy in full-white pixels at the reference display.
  - The trip planner now aims arrivals in the destination's frame. A test checks that a traveller enters from where its
    origin star shows in the destination's sky.
- **`VisibleStarQuery`** builds sectors in parallel, with an identical result (tested against the old code).
  - Cold from home under Mono:

    | Threads | 256 ly | 512 ly |
    |---|---|---|
    | 1 | 1.2 s (was 2.1 s) | 5.0 s (was 12.7 s) |
    | 4 | 0.34 s | 1.7 s |
    | 30 | 0.16 s | 0.60 s |

  - A 256 ly run allocates 24 MB instead of 607 MB under .NET.
  - New: a cache bounded by bytes (64 MiB default), the public `SectorPhotometry`, and `GoldenCheck --bench-sky`.
- **`SkyStarPacker`**: 4 vertices per star (cube-local direction, corner, size in px, magnitude, linear colour and
  alpha), 32 B each, with 32-bit indices and per-star VBIDs. 20 k stars pack in 18 ms. `SkyStarSelection` maps a pick
  back to a VBID.
- **`SkySpriteBuilder`/`SkySpriteMesh`**: nebula and cluster billboards. Dark nebulae absorb, and the CPU dims the
  stars behind them. Within 1 024 ly of home they build in 185 ms. `SkyConstellationLines` gives line pairs and labels.
  `DeepSkyGenerator.GenerateField` returns exactly the field objects about 290 times faster (checked on 1 554 sectors).
- **`FarSkyBaker`**: six BC1 cube faces with mips in Unity's `CubemapFace` order.
  - The content:
    - diffuse light integrated from the resolve radius outward, from the disc model and population averages;
    - disc dust;
    - a hook for dark nebulae;
    - about 3.3 M hash-placed faint stars and the visible stars beyond the radius, with the same energy as drawn
      sprites.
  - A cache key per 512 ly bake cell. `GoldenCheck --bench-farsky` writes previews.
  - 2048² faces bake in 1.9 s under Mono on 8 threads, 2.9 s on 4.
  - The preview shows a brownish band with a dark dust lane, brighter toward the core.
- **Open, for step 4:**
  - Dark nebulae must not be dimmed twice: once baked into the far tier and again as absorbing sprites.
  - The bake's transient memory is about 170 MB.
  - The band gain, dust and point limit are untuned guesses (taste, after P5).
  - The bright end of the unresolved population is lumpy.
  - Unity's row order for cubemap uploads is assumed (`M1-VERIFY`).

### Step 3: shader bundles and loader
- `unity/PGShaders/` with `BuildBundles` (three targets, pinned graphics APIs, deterministic) and its `.gitignore`.
- The first shaders:
  - sky stars (vertex-expanded quads, pixel size from the projection);
  - the far-tier face shader (honours `_Color`);
  - map star chunks (apparent magnitude in the shader);
  - map clouds.
- The plugin `ShaderLibrary`: load at startup, check `isSupported`, fall back.
- **In game:**
  - every shader renders on D3D11 under Proton and on OpenGL (`-force-glcore`, or the native Linux KSP);
  - a missing bundle falls back cleanly.
- The macOS bundle is built, and tested in step 10 or whenever the Mac is ready.

**Done (2026-12-02).**
- **Toolchain.** The Unity 2019.4.18f1 Linux editor runs on CachyOS: Unity Hub from the AUR with `gconf`. The 2019
  editor needs the legacy licence file. The Hub writes it when the editor is opened once with its window; batchmode
  works after that.
- **`unity/PGShaders`.**
  - A minimal project (one package).
  - `BuildBundles` builds all three bundles in one batchmode run (13 s), with the graphics APIs pinned (probes E1, E2).
  - A rebuild gives identical bytes (E4).
  - The bundles are about 16 KB each, committed under `GameData/ProceduralGalaxies/Shaders/`.
  - Rebuild with `Unity -batchmode -nographics -quit -projectPath unity/PGShaders -executeMethod
    PGShaders.BuildBundles.All -logFile -`.
- **Shaders.**
  - `SkyStars`: quads expanded in screen pixels from the packer's size, round falloff, additive, encoded to gamma at
    the end.
  - `SkyFar`: an inside-facing mesh under the sky cube, sampling a cubemap by its object-space direction, so no face
    orientation has to match and no matrix lags a frame.
  - `TestColor`.
  - The map shaders move to step 5, with the map host.
- **`Rendering/ShaderLibrary`.** Loads the platform's bundle at startup, logs which shaders are supported, and returns
  null so callers keep the stock look.
- **In game (`tools/ingame/p5step3.py`).**
  - Direct3D 11 (DXVK) and OpenGL Core 4.5 (`-force-glcore`, launched with `tools/ingame/launch_args.py`): all three
    shaders are supported.
  - A cubemap whose texels hold their own direction matched the true view direction in 192 of 192 screen points across
    all six faces, within 1/255, on both APIs.
  - So Core's `FarSkyFaces` convention is what Unity samples after `Cubemap.SetPixelData`. That closes step 2's open
    row-order question.
  - The test stars render on both APIs.
- **Not tested:**
  - Vulkan (the Linux bundle) and native Linux KSP, which is not installed;
  - Metal, on the owner's Mac when it is ready.
- **Not needed:** the Docker fallback (E3). Runtime keywords (E5) wait for the first shader that has any.

### Step 4: the sky in game
- `PGSky` under the cube.
- The face material swap.
- The near tier, nebulae and the far tier, built per system on workers when a system materializes, and for home at
  load.
- Uploads sliced over frames.
- The fade copy.
- Sky picking with a hover label. A click selects the star through the navigation service.
- A constellation toggle.
- A setting to keep the stock background, for skybox-pack users.
- **In game:**
  - re-run probes A1–A6;
  - screenshots in each scene and at day, dusk and night on the ground;
  - frame cost and memory against the budgets;
  - the sky changes when another system is materialized;
  - the home sky after a reload;
  - TUFX, Scatterer and DOE if a test install with them can be set up (otherwise listed as not checked).

**Done (2026-12-02).**
- **Code.**
  - `Rendering/SkyData` builds one system's sky on a worker from Core alone:
    - the resolved stars within 256 ly;
    - the nebula and cluster sprites;
    - the constellation lines;
    - the far tier: 2048² BC1 faces, with dark clouds within 1 000 ly baked in.
  - `Rendering/SkyRenderer` keeps two views, home and the materialized system:
    - one build at a time, the view the camera needs first (two at once doubled the GC pauses);
    - the upload runs one step per frame over 10 frames: the root and far mesh, the nebulae, the constellations, the
      stars, then six faces;
    - the far cubemap is allocated when the wanted system changes (4–6 ms). That is the frame of the materialize or the
      scene load, which already stalls;
    - the stock faces are hidden unless the stock background is kept;
    - the fade is copied from the stock faces each frame;
    - a hover label (name, class, magnitude, distance) and click selection, which the navigation service takes over in
      step 6.
  - `Rendering/SkySettings` reads a `PG_SKY` node: enabled, constellations, stock background. Since 2026-12-08 also
    `nebulae`, off by default (owner: only the generated stars): no nebula, remnant or cluster glow is built or drawn,
    while dark clouds still dim the stars and the far tier; a change rebuilds the skies. In game (2026-12-08, Sky-1,
    a copy of `pgtravel`, Tracking Station at PG 420.0.-2-300): both skies built with "no nebulae" and no sprites;
    switched on, they rebuilt in about 4 s with 279 and 284 sprites and the pink glows came back; switched off again,
    eight views matched the first ones except for the clock; the galaxy map still shows its nebulae; no exceptions
    (`test-output/sky/nebulae-off-2026-12-08/`).
  - New shaders `SkySprites` (tangent-plane billboards) and `SkyLines`. The bundles are now about 20 KB each.
- **In game (`tools/ingame/p5step4.py`, `p5step4ground.py`).**
  - **Scenes.** Screenshots show the generated sky in the Tracking Station (home and foreign), in orbit around a
    foreign planet from three directions, in map view and at night on the launch pad. Planets cover it. The
    constellations, the stock background option and the hover label all work.
  - **Switching.** The sky changes when another system is materialized. After a save reload the home sky is ready
    again.
  - **Fade.** It follows stock exactly:
    - The launch pad is black by day and 0.4 at night.
    - There is no visible dusk. Stock's day fade limit is about 500, so the sky stays black until the sun is within
      about 0.1° of 115° from the zenith.
    - At the Space Center the stock fade stayed black through three game days of warp (day fade frozen at 464), so the
      Space Center shows no stars, with or without the mod.
  - **Cameras (A1).** The camera stack is unchanged from step 0. Layer 18 holds:
    - the far tier, queue 1000;
    - the nebulae, 2990;
    - the stars, 3000;
    - the six stock faces, disabled.
  - **Build sizes.**
    - Home: 2 799 stars, 284 sprites, 539 lines. A foreign system: about 2 790 stars, 286 sprites, 561 lines.
    - The worker build takes 3.9–5.9 s. Of that, 3.7–5.2 s is the far bake and 0.07–1.2 s the star query (cold
      sectors are slower).
  - **Upload.**
    - 3–10 ms of main thread per sky, at most 1.9 ms in one frame. That meets the 2 ms budget.
    - Before splitting the object creation and moving the cubemap allocation, one frame took 13.4 ms.
  - **Frame time.**
    - At the Space Center, the sky on and the stock sky were identical in six alternating samples: 6.94 ms mean, the
      144 Hz cap.
    - In flight, 6.95 ms.
    - One 185 ms frame in the first run came right after a warp loop and did not recur.
  - **Memory.**
    - The far tier is 16.8 MB per view on the GPU; its CPU copy is freed after upload.
    - The near tier is about 0.5 MB (estimated from vertex counts).
    - After four sky builds, Mono (1.11 GB) and Unity (2.35 GB) were where they started.
- **Fixed on the way: orbit lines of generated bodies never drew.**
  - Cause: the pool's orbit baseline was read from an orbit renderer that does not exist yet at startup.
    `MapView.CreateOrbitRenderers` adds one in every map scene. So every re-skin wrote a transparent colour with a 0–0
    zoom range into `PSystemManager.OrbitRendererDataCache`, which the next renderer read.
  - Fix: the baseline now comes from that cache entry (filled by stock from the prefab's renderer), and the renderer is
    looked up per call.
  - Each body now has its own line colour: the hue of its surface palette, or a hue from its id for giants, with the
    saturation kept between 0.35 and 0.75.
  - Seen in the Tracking Station: the moons of a giant and the system's planets all draw, coloured.
- **Not checked:**
  - TUFX, Scatterer, DOE (no test install with them);
  - the A2 drift probe with the sky meshes. They are children of the cube, which step 0 showed holds directions to
    below 0.00001°.
- **For the taste pass after P5:**
  - the generated night sky is brighter than the stock skybox at the same fade;
  - the orbit line colours.

### Step 5: the galaxy map host
- The overlay mode in the Tracking Station:
  - camera, lock, suspend and restore, every exit path (button, Escape, scene change, F9, swap);
  - a fix for the navigator's Escape at the Space Center.
- The tiers:
  - the galaxy image baked once per save on a worker;
  - cloud cells;
  - budgeted star chunks;
  - deep-sky billboards;
  - constellation lines;
  - labels.
- The `GalaxyPosition` camera, controls and screen-space picking.
- Then flight (leaving and returning to stock map view) and the Space Center.
- **In game:**
  - frame time while zooming from 120 000 ly to 0.01 ly;
  - no jitter;
  - 100 picks match a brute-force check;
  - the lock never survives a scene change;
  - memory is freed on close.

**Done (2026-12-02), in the Tracking Station, flight and the Space Center.**
- **Core (`Core/Map/`).**
  - `GalaxyMapCamera` and `MapCameraSnapshot`: a double-precision orbit camera with projection, rays, plane hits,
    pan and zoom about the cursor, and a 650 ms ease-out fly-to.
  - `MapScreenPicker`: the brightest star within 8 px. It culls sectors with the pick region's planes and returns
    exactly what brute force returns (100 random cameras over 248 k stars in the tests).
  - `ResolveBudget`: sectors nearest first until 250 k expected stars. At home that is 189 ly, not 256: home is on a
    denser arm. Near the core it is 45 ly.
  - `GalaxyImageBaker`: the top-down galaxy picture.
    - 1024² with mips, 0.35 s on one thread under CoreCLR.
    - Brightness is the generator's column density.
    - A cosmetic young ridge, dust lanes and H II knots make the arms read as they do in a photo.
  - `MapStarChunk`, `MapSprites` and `MapSpriteMesh`: mesh data for stars, nebulae and clusters.
  - `MapCloudPoints`: stand-in stars (below).
- **Plugin (`GalaxyMap/`).**
  - `GalaxyMapMode`: the mode.
    - Its own camera at the UI camera's depth − 1, with its world-to-camera matrix set from the double camera.
    - The `PG_GalaxyMap` lock, with the mask of research 19 §2.4 per scene.
    - World cameras suspended and re-suspended if something turns them back on.
    - Stock map icons hidden; stock map view left and re-entered in flight; IVA left.
    - Forced closed on every scene change.
    - Escape closes the navigator's windows and panel first, then the map. Alt+G toggles it.
  - `MapWorker`: one thread, latest request wins.
    - Photometry is cached up to 48 MB; cloud cells are kept across sessions.
    - Meshes are built as interleaved vertices, so the main thread only copies them.
  - `GalaxyMapScene`: one command buffer, every batch translated from the camera in double.
    - One mesh per star sector; stand-ins in blocks of 4³ cells.
    - Uploads under 2 ms a frame.
  - `GalaxyMapHud`: zoom, Current, Home and Close; the scale readout; the hover label; rings with labels on the
    current system and the selection.
  - The wheel zoom eases toward its target.
  - New shaders `MapStars`, `MapSprites`, `MapImage` and `MapLines`.
  - Dev routes `/gmap`, `/gmap/view`, `/gmap/click` and `/gmap/pick-check`.
- **Changed after the owner's first look.**
  - The middle zoom drew one soft blob per 512 ly cell: a blurry grid. It now draws **stand-in stars**: points scattered
    through each cloud cell, more where there are more stars, at two scales (512 ly and 128 ly cells).
  - They are kept in blocks, so a zoom builds only what it lacks.
  - They stop where the real stars start. The star shader cuts a soft hole in the stand-ins over the outer 15 % of
    the resolved sphere and fades the real stars out over the same band. The field never ends abruptly when zoomed in,
    and nothing pops in on a zoom threshold.
  - Real stars fade by flux below the bright end, so a dense field adds up to a glow instead of white.
  - The haze sprites were dropped; they stacked to white through the disc.
- **Owner decisions (2026-12-02).**
  - The galaxy now turns clockwise seen from galactic north (`GalacticOrbitModel`, readouts only), so the arms trail as
    in real spiral galaxies, and the picture's dust lanes moved to the arms' inner edge (`GalaxyImageBaker.Version`
    2). Nothing generated changed.
  - Zooming in to see a star's planets comes into P5, in step 6.
- **In game (`tools/ingame/p5step5.py`).**
  - **Picking:** matches brute force 100/100 tilted and 100/100 top-down at home, 50/50 at the rim (59 000 ly) and
    50/50 near the core. A pick costs 0.04–0.93 ms; brute force costs 0.1–5.6 ms.
  - **Locks:** a scene change with the map open closes it and leaves no lock. The same holds when it is closed at the
    Space Center and in flight.
  - **Flight:** the map leaves stock map view and returns to it on close.
  - **Frame time:**
    - In the Tracking Station, 6.95 ms with the map open or closed: the 144 Hz cap. The fly-in averaged 7.07 ms.
    - In flight on the pad, 8.5–11 ms with the map open, against 13–14 ms with it closed: the suspended world cameras
      cost more than the map.
    - Upload frames stayed at 1.5–2.5 ms. Single spikes of 72–120 ms came with the first galaxy image upload and a
      fly-in.
  - **Memory:** 20 open/close cycles changed Mono by +4 MB and Unity by +0.5 MB.
  - **Worker:** a cold coarse stand-in build around home takes 3.7 s; after that a zoom costs 0–0.7 s. Stars build
    0.4–0.5 s cold.
- **Not done here:**
  - Constellation lines and region labels on the map; they move to step 6, with the labels the system view needs.
  - Escape and Alt+G were not pressed by the test (the bridge cannot send keys); the owner checks them by hand.
  - A screen-space jitter measurement: the Core test holds a star's projection to under 1e-8 px at 59 000 ly with a
    0.01 ly view, and the rim views showed none.
  - The zoom sweep numbers above came while the owner was also moving the camera; the sweep is re-run in step 10.

### Step 6: the navigation service and the P4 hand-off
- Shared selection, focus and destination with events.
- "Show on map" and "Set as travel destination" in the detail pane, and the map's own buttons.
- The destination is stored in `GalaxyScenario` (codec) and survives save and load.
- "View system" uses the System panel. It depends on whether the unmerged `feature/system-tab` branch is taken
  (owner input). Otherwise a minimal system list is built here.
- **The system on the map (owner decision 2026-12-02).** Zooming in on a star below about 0.05 ly draws its planets'
  orbits and positions at their real scale, from the generated system. Batches get per-star origins below 0.01 ly
  (research 19 §3.3).
- Constellation lines and region labels on the map (moved from step 5).
- **In game:** pick in the sky, pick on the map, set a destination, then reload.

**Done (2026-12-02).**
- **Navigation service (`Navigation`).**
  - It holds one selection and one travel destination for the sky, the map and the navigator, with events.
  - Destination rules: a star of this galaxy, not the system you are in.
  - The destination is stored in `GalaxyScenario` as `destination` and survives save and load.
  - "Show on map" opens the map and flies to the star.
- **Navigator.**
  - The star detail gets "View system", "Show on map", and "Set as travel destination" or "Clear destination". A
    destination badge comes from Core's `StarDetail`.
  - The Travel tab shows the destination with its distance until trip planning (P4).
  - `feature/system-tab` was merged (owner decision): the System tab and "View system".
  - A click on the map opens the Galaxy tab on that star.
  - A click in the sky selects the star; its detail opens only when the navigator is already open.
- **Map.**
  - Selection ring; a destination ring with a dashed route from the current system.
  - Kerbol drawn at home (no sector holds it).
  - Region labels on the whole-galaxy view (arm names, the core).
  - Constellation figures from home's sky as 3D lines with names, behind a HUD toggle, off by default.
  - Labels have an outline.
  - Distances read in km and AU at system scale.
- **The system on the map (owner decision).**
  - Below about 0.1 ly the map looks for the star at the focus:
    - home within 0.3 ly;
    - otherwise the nearest resolved star.
  - When the view comes within 80 times the system's size, its orbits, bodies (current time) and star fade in, with
    names once an orbit spans 24 px.
  - The view is drawn from three sources:
    - home: KSP's stock orbits;
    - the system you are in: the pool bodies' KSP orbits;
    - any other star: generated on the worker (`SystemGenerator`, `KspMapper`), with KSP's periods.
  - A click on a generated body opens its detail; a double-click flies to it, framing its moons.
  - The narrowest view is now 1e-8 ly (about 95 000 km).
  - The star's own sector sprite is hidden there (its float position is a fraction of an AU off at that scale). The
    system draws the star at its batch origin.
- **Core (`Core/Map/`).** `MapSystemGeometry` (Keplerian positions and orbit lines in galactic axes, from a
  `MaterializeSpec` or plain elements), `MapConstellationLines`, `MapRegionLabels` and `MapLabel`.
- **Orbit convention, checked against KSP (`/gmap/system-check`).**
  - The map's system frame is the orbital-elements frame of KSP's `Orbit.OrbitFrame`: z north, x the reference
    direction. That is also the sky cube's frame.
  - KSP returns orbit positions through `Planetarium.Zup.WorldToLocal`, which turns with `Planetarium.Rotation`
    (130° in this save).
  - With that undone, all 34 bodies agree with KSP: 18 pool bodies of the current system and 16 stock bodies; angle
    0.0°, length ratio 1.0.
  - A first run differed by up to 44° for fast moons: the mapper's period counts the moon's mass, KSP's does not.
    Generated systems now use KSP's period, 2π√(a³/μ_parent).
- **In game (`tools/ingame/p5step6.py`).** All pass:
  - a pick in the sky (the navigator stays closed);
  - a pick on the map at a star the picker finds (its detail opens);
  - a destination set, then a save, the main menu and a reload: it is still set;
  - the refusals for your own system;
  - system views of home (16 bodies), the current system (18) and a generated one (2);
  - constellations built from home's sky.
- **Not checked:** Escape and Alt+G by hand (the bridge cannot press keys).
- **For the taste pass:** constellations seen from far off home are a dense starburst of lines; arm labels and
  constellation names may need thinning.

### Step 6b: map focus and the hand-off with KSP's map view (owner request 2026-12-02)
The owner zoomed into a star and saw nothing: it had no planets, the view had gone far below planet scale, and zooming
about the cursor let the star drift away.
- **Lock-on.** Flying to a star or a body (double-click, Show on map, Home, Current) locks the camera on it: the wheel
  zooms toward it, right-drag orbits it, and a locked body is followed as it moves. A pan releases the lock.
- **Into a system in one move.** A double-click on a star at a view under 40 ly flies straight to the scale of its
  planets. Systems are built in the background when a star is selected, so the scale is known. A star without planets
  says so instead.
- **The system line.** The HUD names the system at the focus with its planet and moon counts, or "no planets".
- **Show on map for a body** flies into its system and onto the body.
- **The hand-off.** In the Tracking Station and in flight map view, scrolling out past stock's furthest zoom opens the
  galaxy map on the current system at the same scale and viewing angle. Zooming back into the current system below
  that scale returns to KSP's map. A setting turns this off.
- **In game:**
  - the hand-off both ways in the Tracking Station and in flight;
  - the lock holds through zoom, orbit and time warp;
  - a planetless star reports "no planets".

**Done (2026-12-02).**
- **Lock-on.** Locks are set by:
  - a double-click on a star or body;
  - Show on map;
  - Home and Current (which now fly straight into Kerbol's and the current system).

  While locked, the wheel zooms toward the target at the screen centre and the focus follows it, including a moving
  body. A pan releases the lock.
- **Into a system.** A double-click on a star under 40 ly across flies to 40 times its system's size.
  - Selecting a star builds its system in the background, so the scale is known.
  - A planetless star flies to 0.5 ly instead.
  - The HUD's system line names the system with its planets, moons and companion stars, or says "no planets".
- **Show on map for a body** flies into its system and onto the body.
- **The hand-off.**
  - Two wheel notches out at KSP's furthest map zoom (Tracking Station, flight map view) open the galaxy map at the same
    width and viewing direction. It is focused on the system KSP's map is looking at: the star above its target, so a
    vessel at Kerbin gets home even while another system is materialized.
  - Zooming in below that width (3 % margin) while that system is shown returns to KSP's map view, facing the same way
    at its furthest zoom.
  - `PG_MAP { handoff = false }` turns it off.
  - A leftover eased zoom made a fresh hand-off bounce straight back; the pending zoom is now cleared on open and close.
- **In game (`tools/ingame/p5step6b.py`).** All pass:
  - Into a system with planets ("1 planet, 1 companion star").
  - Into the planetless star from the owner's screenshot ("no planets", 0.5 ly).
  - Show on map for a planet of the current system: locked, and still centred after time warp.
  - The hand-off out and back twice in the Tracking Station and once in flight map view at Kerbin. The view direction
    on the two sides agrees within 0.0006° in the Tracking Station and 0.04° in flight.
- **Note.** In a materialized system, KSP's map zooms out to about 400 AU, because the pool's star sits far from Kerbol.
  So the hand-off happens where both maps show the system as a dot, and zooming into the current system returns to
  KSP's map before the galaxy map would draw its planets. Current, or a double-click, still shows them in the galaxy
  map.
- **Not checked:** the wheel itself (the bridge cannot scroll); the dev route simulates the two notches and the zoom-in.

### Step 6c: planets in KSP's map style (owner request 2026-12-02)
The system view drew planets as dots on thin lines. KSP's map shows them three ways, and the galaxy map now follows it:
- **Orbit lines** as wide as stock's, fading along the orbit with KSP's own gradient texture and the player's fade
  strength and direction settings.
- **Map icons:** KSP's own celestial-body icon, tinted with the body's colour, while a body is smaller than a few pixels.
- **Globes** once a body spans a few pixels: lit from its star, with a thin rim where it has an atmosphere, drawn far to
  near.
  - Kerbol's planets use their stock scaled textures.
  - The current system's planets use the colour maps the pool generated.
  - Planets of systems that are not loaded get theirs built on the map worker when they are first seen, with the same
    Core builders (owner decision: real textures, not plain colours).
  - The star becomes a globe when it is big enough.
- **In game:** home, the current system and a generated system at system scale and close to a planet; texture build
  times.

**Built (2026-12-02), partly checked in game.**
- **New shaders.**
  - `MapOrbit`: segment quads widened to 3 px in screen space, faded by KSP's own gradient at the body's place on the
    orbit (Core `MapSystemGeometry.OrbitPhase`), with `ORBIT_FADE_STRENGTH` and `ORBIT_FADE_DIRECTION_INV`.
  - `MapPlanet`: a lit, textured sphere with an atmosphere rim. Back faces are discarded in the shader; an emissive
    mode serves stars.
- **Icons.** KSP's body icon is sprite 6 of a live map node's `iconSprites`; a ring where there is none (the Space
  Center).
- **Textures.**
  - Kerbol's planets: stock scaled textures.
  - The current system: the pool's colour maps; a giant still showing its grey band pattern gets a generated one.
  - Systems not loaded: built on the map worker at 512 px with `SurfaceTextures` or `GiantLook`. Measured: 47 ms for a
    rocky planet, 303–317 ms for a giant. They are kept for the map session.
- **The star:** coloured by its temperature (the pool star's scaled material is white); a globe once its disc spans a
  few pixels.
- **Camera precision.**
  - At system scale the camera's near plane fell to about 1e-11 ly and Unity logged "Screen position out of view
    frustum". The view matrix now carries a uniform scale by the camera distance: camera space is in units of that
    distance, with near 0.001 and far 1000. The map's shaders never clip at the far plane (`PGNoFarClip`).
  - The errors stopped at system scale.
  - A few still came while the mouse moved over the galaxy view. Unity's own mouse-event pass raycasts from every
    camera, so the map camera's `eventMask` is now 0, and a dev log captures the stack of the first such errors. Both
    are compiled, not yet tested in game.
- **Hand-off guard.** The wheel only counts while KSP has focus: under Proton a wheel turned over the unfocused window
  still arrives, and it bounced the map between the two views once.
- **Seen in game:**
  - Kerbol's system with stock icons and wide orbit lines;
  - the current system's M dwarf as a globe at its true size;
  - an F star's white globe;
  - a gas giant's lit globe below its moon.

  The owner was using the game during the run, so the close-ups of Kerbin and of a generated planet were overridden by
  their own view and still need a look.
- **Follow-up (owner: "these seem to not render").**
  - The map's deepest view was 95 000 km across, so a KSP-scale planet stayed a few pixels and never became a globe.
    The floor is now 5e-11 ly (about 470 km). Positions are sector-relative doubles, so their rounding is about 66 m,
    a third of a pixel there (new Core test).
  - A body is framed at 8 times its radius, or 5 times its moons' orbits.
  - An orbit passing the camera drew a screen-wide wedge: the end behind the camera was widened. Segments are now cut
    at the near plane first.
  - Seen in game:
    - Duna with its stock texture and polar cap, and Ike on its orbit;
    - Kerbin with the Mun and Minmus;
    - a generated rocky planet as a lit globe beside its M-dwarf star.
  - No "out of view frustum" errors in the whole session after the camera `eventMask` change.

### Step 6d: hand-off to KSP's map for loaded planets (owner request 2026-12-03)
- Zooming in on a planet of a system KSP has loaded opens KSP's map view focused on that planet, at the same width and
  viewing direction. Loaded systems are Kerbol's (always) and the current one (the pool's).
- The hand-off applies when the galaxy map is locked on that planet (double-click, Show on map) and the wheel zooms in
  past the framing width. Locked on a loaded system's star, it returns below KSP's furthest zoom as before, retargeting
  KSP's map to that star when it was looking at another system.
- Planets of other systems are not in KSP until travelled to (P4), so they stay galaxy-map views.
- Also: right-drag vertical now matches KSP's map (owner: the Y axis was inverted).
- **The roll.** The first in-game run matched the view direction on both sides (0.0°), but the picture was turned about
  90° between them. KSP's map orbits the system's north; the galaxy map orbited galactic north, and Kerbol's plane is
  tilted 60.2° from the galactic disc.
  - The galaxy map camera now has a frame (`MapFrame`) that heading and pitch are measured in. Zoomed in on a system,
    it is the system's frame, so the camera orbits the system's north as KSP's map does.
  - It rolls from galactic north to the system's as the view narrows from 0.06 ly to 0.015 ly (KSP's furthest map zoom
    is about 0.0065 ly). The view direction stays put; only the roll changes, eased over about a tenth of a second.
  - A hand-off out of KSP's map opens in that system's frame, facing the way KSP's map camera faced.
  - Pan and zoom work in the frame's horizontal plane, so dragging moves along the system's plane.
- **Tests.** Core: top-down in a frame, `SetFrame` keeping the view direction and levelling the roll, `LookAlong`
  (along the pole too), pan and zoom in a tilted frame, the frame slerp (opposite poles included), a system's frame.
- **In game** (`tools/ingame/p5step6d.py`). Each hand-off compares the view direction and the screen's up before and
  after, in KSP world axes:

  | Hand-off | Direction | Up |
  |---|---|---|
  | Tracking Station, out and back in | 0.0° | 0.0° |
  | Kerbin, locked on it, zoomed in (KSP's map focused on Kerbin) | 0.0° | 0.0° |
  | A planet of the current system (KSP's map focused on PGSlot01) | 0.0° | 0.0° |
  | Flight map view at Kerbin, out and in | 0.04° | 0.02° (the vessel moves) |

  - Zooming out to 1 ly turns the frame back to galactic (roll 0) with the view direction unchanged (0.0°). Back at
    system scale it is home's frame again, with heading and pitch back at 20° and 50°.
  - The step 6b test still passes: double-click into a system with planets and into a planetless one, Show on map,
    and the lock held through time warp.
  - The owner was scrolling in KSP during the step 6b run, and the wheel hand-off went out and back as it should.

### Step 7: rings
- Core: `RingLook` from `RingData`, the codec, validator rules (inner edge above the atmosphere, outer edge below
  every moon's periapsis minus its SOI), and a `KspMapper.Version` bump. `GoldenCheck --validate` must report 0
  problems.
- Phase 1, the stock-shader annulus:
  - a generated radial profile;
  - queue 3010, with the AFG after it;
  - built at re-skin, hidden with the slot.
- Phase 2, our ring shader: planet shadow, forward scattering, fade near the camera.
- **In game:**
  - both faces;
  - against the giant and its atmosphere;
  - the camera in the ring plane;
  - an orbit inside the ring;
  - map view.

**Done (2026-12-03).**
- **Core.**
  - `Surface/RingLook`: the edges in KSP metres, a tint, a peak opacity, forward scattering, a style and a seed.
  - Styles by temperature and kind: below 150 K, gas giants get broad icy bands with gaps (Saturn) and ice giants a
    few narrow, darker ringlets (Uranus); warmer planets get faint dusty bands that glow when backlit.
  - `Profile()` makes the 512-texel radial profile from the seed: bands, gaps, ringlets, soft edges. The widest band
    is the densest, so a ring never reads as faint with one bright sliver. The profile is cosmetic and outside the
    golden digest.
  - `KspMapper` 3 maps rings after the moons are chosen:
    - edges in planet radii, as the moons are placed;
    - the inner edge 2 % of the radius above the atmosphere;
    - the outer edge inside 95 % of the closest any moon's sphere of influence comes;
    - dropped below 1.1× width, or on a hot Jupiter (owner default).

    Each change is reported as an issue.
  - `KspValidator`: rings only on planets, clear of the atmosphere and of every moon's sphere of influence, opacity
    in (0, 1].
  - Golden: the mapper section moved for the 41 pinned systems with rings, and the generation digests are unchanged.
    Golden OK under .NET and Mono. `--validate`: 100 000 systems, 0 problems.
  - In 384 sampled systems: 456 ringed planets, 445 mapped (51 with an edge moved), 11 hot Jupiters dropped. Styles:
    295 ringlets, 149 bands, 1 dusty. Warm giants with rings are rare.
- **Codec.** A `RING` node in `BODY`. Older saves load without one. The in-game check round-trips 292 bodies (9
  with rings) with 0 mismatches. It also checks a P3-era copy of each ringed body without the node: everything else
  comes back.
- **In KSP** (`Pool/PlanetRings`, `PGRing` shader).
  - An annulus `PGSlotNNRing` under the scaled body, layer 10, queue 3010, rebuilt on every re-skin and removed on
    park. One draw call. The only texture is the 512 × 1 profile.
  - Phase 1 and phase 2 were done together: our shader is used whenever the bundle is there. Stock's
    `Legacy Shaders/Transparent/Diffuse` with the same profile is the fallback.
  - The shader:
    - draws both faces: the lit face shows the profile, and the far face shows light diffusing through, brightest
      where the ring is half transparent;
    - grows the opacity seen edge-on as 1 / |cos|;
    - casts the planet's shadow on the ring analytically, with a soft edge;
    - adds forward scattering against the star;
    - fades the ring out within 2 km of the camera (full from 8 km).
- **The star is always near the ring plane.** KSP bodies have no axial tilt, so the star stays within the planet's
  orbital inclination of the ring plane (1.06° for the test giant). A real ring lit at 1° is nearly dark. The shader
  therefore dims a low-lit ring only a little and blends the two faces smoothly as the star crosses the plane (taste,
  for the review).
- **Lighting on the map** (`Stars/MapStarLight`, found here).
  - Outside flight, stock lights everything from Kerbol, so the Tracking Station showed a materialized system lit
    from Kerbol's direction. The planet's lighting then disagreed with the shadow on its ring.
  - In the Tracking Station and flight map view, KSP's light now comes from the star of the body the map looks at.
    Leaving map view puts the active vessel's star back. It is off when star physics is off.
  - The ring shader takes its star from the same light, so the ring and the planet always agree.
- **The atmosphere glow's queue.** The AFG is at stock's 3000, before the ring. Drawing it after (3020) only tinted the
  near half of the ring, the part in front of the planet, with glow. The two looked nearly alike at the limb, so stock's
  order stays (not "AFG after", as planned).
- **The galaxy map** (`PGMapRing` shader, `MapSystemView`). Ringed planets show their rings there too, from the
  spec's ring look. Lighting is the same as in KSP. The map has no depth buffer, so the planet hides the ring's far
  half per pixel against its sphere.
- **In game** (`tools/ingame/p5step7.py`, save `pgrings`, a copy of pgtest switched to PG 420.0.0-144; gas giant j
  has an icy banded ring, 7 150 to 13 217 km around a 5 720 km planet):
  - Tracking Station: lit face, from above, from below, backlit and at the limb. The planet hides the far half and
    casts its shadow on the ring. Both faces show.
  - The galaxy map from above, edge-on and from below, matching KSP's map.
  - Flight on an orbit through the middle of the ring: the camera is in the ring plane, and the ring is a thin line
    across the sky.
  - Flight inside the inner edge: on the night side the nearby ring is in the planet's shadow.
  - A near pass 5.3 km above the ring plane (a 0.03° inclined orbit): the ring is a sheet below, clearing toward
    the camera.
  - Flight map view shows the ring around the giant with the vessel's orbit inside it.
- **Dev routes:**
  - `GET /rings`, and `POST /rings {afgQueue}`;
  - `POST /map-camera {body, distanceRadii, headingDeg, pitchDeg, sunRelative}`;
  - `POST /flight-camera`;
  - `/orbit-planet-slot` now also takes `inclinationDeg` and `meanAnomalyDeg`.
- **Not done:** the ring's shadow on the planet. With the star near the ring plane, it would be a thin line along the
  equator.

### Step 7b: sharper planet textures close up (owner request 2026-12-03)
- **Problem.** A planet filling the view looked soft:
  - On the galaxy map, generated bodies use 512-wide colour maps.
  - In KSP, pool bodies use 2048 wide (1024 for small ones).
  - Gas giants never hand over to terrain, so close up they are stretched.
- **In KSP** (`Pool/ScaledLooks` close-ups):
  - At 2 Hz in flight and the Tracking Station, the pool body largest on screen gets a 4096-wide colour map once it
    passes 450 px in radius. It is built on a worker and swapped into the material.
  - It goes back when the body drops below 280 px or another body takes over.
  - One body at a time, about 11 MB: the normal map stays 2048, and the colour map is built without one
    (`SurfaceTextures.Build(normals: false)`).
  - Left alone while the galaxy map is open (KSP's cameras are off), and dropped in other scenes.
  - Giant bands take a width (`GiantLook.Build(width)`). Each doubling adds one octave of finer turbulence with the
    base octaves' weight kept, so a close-up is the base map plus detail. At 2048 the bytes are unchanged (golden OK).
- **On the galaxy map** (`GalaxyMapMode` close-ups):
  - The body largest on screen gets a 2048-wide map from 110 px radius and a 4096-wide one from 450 px. It never
    steps down, and it is dropped below 60 % of the first threshold or when another body takes over.
  - It is built on the thread pool, so the map thread keeps working, and only when it beats the body's everyday map
    (512 for generated bodies, KSP's own for loaded ones, 2048 for giants).
- **The note.** Under the system line, a system KSP has not loaded says "Not in KSP yet. Travel here to see it in
  KSP's map." Owner: "map switch didn't seem to happen?" was in a system KSP had not loaded.
- **Tests.**
  - Core:
    - colour-only builds give the same colour map;
    - a giant's 2048 map is unchanged;
    - its 4096 map averaged back down stays close to it and adds detail.
  - In game (`tools/ingame/p5step7b.py`), KSP's map in the Tracking Station:
    - the gas giant's close-up came in 1.5 s after getting close (built in 480 ms, uploaded in 3.5 ms) and went
      0.5 s after pulling back;
    - a solid planet's came in 1.2 s (753 ms, 4.4 ms).
  - During the run the owner was using the game, and close-ups followed their own zooming on several bodies (built
    in 650–870 ms, uploaded in under 8 ms).
  - The galaxy-map half of the run was cut short by a hand-off from the owner's wheel. Its check is still to be run.

### Step 7c: loading a system into KSP from the map (owner request 2026-12-03)
- **Owner:** "can we also switch without a vessel physically going there?", then "start loading them when the star is
  double clicked ... process on a non-main thread". Rule chosen: load right away, but ask first when vessels would be
  parked. Also "make sure to handle universe views when the galaxy is browsed from a map while on a craft that's on a
  loadable universe", and later "make so that it auto loads on view on map".
- **What loads it:**
  - a double-click on a star;
  - a double-click on a system's own star once zoomed into the system (the star field has faded there);
  - the HUD's Load into KSP button;
  - Show on map.
- **How (`Swap/SystemLoader`):**
  - The system is generated and mapped on a worker.
  - It is applied on the main thread once the fly-in lands: about 300 ms for a full system, in the Tracking Station,
    where every vessel is a ProtoVessel.
  - Vessels in the loaded generated system are parked (kept in the save) and come back when it is loaded again.
    Kerbol's vessels are never touched.
  - If any would be parked, the HUD asks first, naming them, with "Load and park" or "Cancel".
- **In flight the map only browses**, and the note says why:
  - with the active vessel inside the loaded system, "Your vessel is in X, so KSP can't load another system while you
    fly there";
  - otherwise, "Load it from the Tracking Station".
- **In game (first run, `tools/ingame/p5step7c.py`):**
  - a double-click loaded PG 420.0.-2-300 in 0.7 s;
  - zooming in on its planet b handed over to KSP's map (PGSlot12);
  - with Kerbal X in orbit there, a double-click on PG 420.0.0-144 asked first, naming the vessels, and after "Load"
    it loaded in 0.6 s with the vessels parked;
  - loading PG 420.0.-2-300 again brought both copies of Kerbal X back in orbit of PGSlot01.

- **Second run** (`p5step7c.py`, `p5step7c2.py`):
  - Show on map started a load and asked first (vessels in the loaded system), naming them "Kerbal X".
  - Confirmed, PG 420.0.0-144 loaded in 0.5 s. Loading PG 420.0.-2-300 again brought all four Kerbal X back in orbit.
  - In flight, with the vessel in PG 420.0.-2-300, loading was refused and the note said why.
  - Zoomed into PG 420.0.0-144, a double-click on its own star asked to load it.
  - The Load into KSP button asked too, and moving on to another star replaced the question.
- **Fixed in that run:**
  - a double-click on the system's star picked an inner planet within the pick radius; the nearer one now wins;
  - a question stayed up after moving on to another star; it now goes when another star is locked, or the loaded
    one is asked for.
- **Fixed on the way:** the question showed vessel names as localization tags; they now go through `Localizer.Format`.
- **Orbit lines fading on the hand-off** (owner: "orbit lines of stars seem to disappear sometimes now, fading away on
  entry", zooming in from the galaxy map in the Tracking Station). Found with `GET /orbits`:
  - `RecomputeMapLimits` counted the ProxyStar's placement orbit around Kerbol (about 1e13 m), so KSP's furthest map
    zoom was 5e9 scaled units, 50 times stock. A hand-off landed there, where every planet's orbit lay beyond stock's
    visible range (camera distance over the semi-major axis above 25).
  - Stock then faded each line in at a quarter per second as the player zoomed in.
  - Now:
    - a pool star counts through its own planets' orbits, so the furthest zoom is back to stock's 1e8 for compact
      systems;
    - the galaxy map applies stock's per-orbit range, read from each body's renderer, to its own lines, with soft
      edges;
    - the hand-off sets every KSP line straight to where stock's fade is heading.
  - In game, after the hand-off both planet lines of the current system were at full opacity at once (ratios 21 and
    10), and both maps showed the same two orbits.
- **The ProxyStar's line** needed more than `drawMode = OFF`: stock then only stops redrawing, and the Vectrosity line
  keeps its last shape. `ProxyOrbitLine` switches the line itself off every frame; seen gone in game.
- **Step 7b's galaxy-map check** (`p5step7b.py`, second run):
  - the gas giant's 4096-wide map came in 1.0 s after filling the view;
  - a solid planet's went 2048 wide, then 4096 wide in 1.2 s;
  - both were dropped on zooming out;
  - KSP's side again took 1.0 s and 1.5 s.
- **From the owner's playtest:**
  - **Ap, Pe, AN and DN on every orbit** in KSP's map: pool bodies were set to draw every orbit icon. They now draw
    their icon only, as stock bodies do (`OrbitRendererBase`'s default).
  - **"This star system's orbiting a space center":** the ProxyStar's orbit around Kerbol (how the pool places a
    system) drew a line with Kerbol, and the KSC marker on top of it, at its centre. That line is now off; the star's
    icon stays.
  - **A selected star with nothing drawn:** PG 421.-1.1-378 formed as a 27 Msun O star and is now a black hole of 8.2
    Msun, which the map rightly draws no light for, but the navigator said "O class · 27.25 Msun". Remnants now show
    what they are:
    - "Black hole", "White dwarf" or "Neutron star" badges;
    - their mass now, plus "formed as an O star of 27.25 Msun";
    - a "Formed as" field;
    - "(black hole)" on the map's selection label.

### Step 8: scatter
- `PGScatterMod`:
  - stock rock meshes and tinted material copies per kind;
  - placement by biome and slope from `TerrainField`, with a hash per quad (no global `Random`);
  - lazy, pooled, max-level quads only;
  - follows `PLANET_SCATTER`, its factor and the shadow setting;
  - freed on sphere reset and re-skin.
- **In game:**
  - draw calls and frame time at 300 m against probe E3's baseline;
  - the landed round trips still pass;
  - the setting toggles live.

**Done (2026-12-03).**
- **Core** (`Surface/ScatterRules`, taste):
  - styles by kind, each borrowing a stock asset and tinted from the surface's own colours:
    - rocky worlds and moons get the Mun's boulder, density 0.8;
    - ocean worlds the same boulder at 0.45, on land only;
    - lava worlds Ike's dark rock, 0.6;
    - icy worlds Minmus' ice boulder, 0.5;
  - weight by biome: craters 1.0, mountains 0.9, highlands 0.8, midlands 0.6, lowlands 0.45, poles 0.4, shores 0.3,
    water 0;
  - weight by slope: rising to 1.3 at 15°, falling past it, 0.2 at 45° and none past 70°;
  - none under the sea;
  - sizes between the asset's smallest and largest by u^1.5.
- `TerrainField.CategoryOf` maps a biome index to its category.
- **In KSP** (`Pool/PGScatterMod`, `ScatterAssets`):
  - a PQS mod beside the terrain mod (order 51) on every pool slot; the template's LandControl stays off;
  - it tracks max-level quads (`OnQuadBuilt` / `OnQuadDestroy`), and per visible quad builds one combined mesh of
    copies of the stock boulder in a tinted copy of its material, on layer 15 at the quad's position, within 1 ms
    per frame;
  - rocks sit between the quad's own vertices, sunk 15 % of their size, rotated to the local up;
  - they are drawn from a hash of the quad's position and the surface seed, so the same quad always gets the same
    rocks;
  - shown and hidden with their quad, pooled, freed on sphere reset, re-skin and park;
  - no colliders.
- **Settings, live:** Planet Scatter on/off, its factor and body shadows are read from `GameSettings` on the
  settings-applied event, and the rocks follow at once.
- **In game** (`tools/ingame/p5step8.py`, PG 420.0.0-144 b, a rover in daylight):
  - 152 max-level quads around the rover, 1 565 rocks, built in 70 ms in total at 1 ms per frame;
  - frame time 6.94 ms mean with scatter on and off alike (p99 8.0 ms, worst 8.7 ms on);
  - off: 0 objects;
  - factor 0.5: 799 rocks;
  - back to 1: exactly 1 565 again.

  One draw call per visible quad with rocks (152 here), against stock's 300 to 600 for one or two scatter types
  near a landed vessel (research 20 §4.3). Probe E3's stock baseline was not run separately.
- **Landed round trip** (`landed_reload.py`, P3's regression test, with scatter on): PASS. The vessel stayed landed
  after the reload, with ground under it.
- **Taste, for the review:**
  - rocks are about as sparse as stock's Mun boulders (one or two dozen per square kilometre);
  - they read as dark specks at a distance;
  - density and sizes are constants in `ScatterRules`.

### Step 9: lava glow
- `PGTerrainMod` writes a glow mask to UV4 from the field. Heights and colours stay the same.
- A scaled-space overlay child with the glow texture, its fade copied from the parent, weighted to the night side.
- A per-quad PQS overlay material, kept in `materialsForUpdates`, fading with `_PlanetOpacity`.
- **In game:**
  - a lava world from orbit (day and night side) and on the ground at night;
  - the cross-fade between scaled and local;
  - frame cost.

**Done (2026-12-03).**
- **Core:**
  - `SurfaceSample.Glow` (0–1) marks the hot cores of a lava world's channels: the middle half of the dark channels
    `Accent` draws, strongest on the lowest plains, gone by the upper midlands, broken up by the colour noise. It is 0
    on every other kind.
  - It is computed with the colour in the same pass. Heights, colours and biomes are unchanged (golden OK).
  - `SurfaceTextures.BuildGlow` builds the R8 glow map with mips in the scaled UV layout, or null when nothing glows.
  - The sampled lava worlds glow on 0.9–5.4 % of their surface, peaks 0.81–0.92.
- **From afar** (`Pool/LavaGlowScaled`, `PGGlowScaled` shader):
  - a child of the scaled body draws the same mesh at 1.0008 scale, additively, in queue 2990 (before the
    atmosphere glow);
  - it uses the glow map (half the colour map's width, built with it on the worker) and the lava colour;
  - it is weighted to the night side (15 % by day), from the star KSP's light comes from;
  - `GlowOverlay` copies the scaled body's visibility and `_Opacity` from its `ScaledSpaceFader` every frame.
- **Close up** (`Pool/PGGlowMod`, `PGGlowPQS` shader):
  - `PGTerrainMod` writes the glow to UV4.x (`MeshUV4`);
  - lava worlds get an additive overlay material appended to each quad when it is built and taken off when it is
    destroyed, and from every quad on re-skin and park;
  - it sits in `materialsForUpdates`, so KSP writes the terrain's fade to it;
  - the star direction comes from the mod every frame: Unity's light direction left the glow at its day share at
    midnight.
- **KSP's `_PlanetOpacity` is a fade-out amount**, measured in game: 0 landed and at 20 km, 0.28 at 80 km, 1 at
  250 km and above. The close-up overlay shows as 1 − it (`_PGInvert`). This answers research 20's open question.
- **In game** (`tools/ingame/p5step9.py`, PG 420.0.0-31 b, a tidally locked lava world in slot 1):
  - KSP's map from the night side shows glowing channels on the dark disc; by day, a faint glow over the red rock;
    from the side, the night half glows more;
  - a rover landed near midnight on a glowing plain (found with `POST /glow-spot`) sits silhouetted on bright orange
    ground;
  - frame time there 6.94 ms mean (p99 8.1 ms), as on other planets;
  - the hand-over, rising through equatorial orbits:

    | Altitude | Close-up glow | Far glow |
    |---|---|---|
    | 20 km | full | hidden |
    | 80 km | 72 % | 52 % |
    | 250 km and up | gone | full |

  From orbit over the night side only a little glow shows, at the limb: the channels cover a few per cent of the
  surface, and the close-up mask is per vertex, so on coarse distant quads it is sparse. The far map takes over by
  250 km.
- **Cost:** one extra draw per visible terrain quad on lava worlds only (about 1 000 quads tracked near a landed
  vessel), with no measurable frame-time change.
- **Dev routes:** `GET /glow` (quads, the fade KSP writes, the far overlay, the midnight point) and
  `POST /glow-spot`.

### Step 10: exit tests
- **The sky:**
  - in every scene;
  - across 50 materialized systems (build time, upload time, memory after GC every 10);
  - the home sky after a reload;
  - selection in the sky.
- **The map:**
  - in three scenes;
  - zoom and pick stress;
  - every exit path;
  - 20 open and close cycles with no memory growth.
- **The bundles:** on D3D11 and OpenGL. On Metal, on the owner's Mac when ready; until then listed as not tested.
- **Visuals:** screenshots of every kind, rings, scatter and glow for the owner's taste review. The taste values are
  then tuned after P5.
- **Budgets:**
  - **Sky:**
    - ≤ 1 ms GPU and ≤ 0.3 ms main-thread CPU per frame;
    - far tier ≤ 17 MB;
    - near tier ≤ 5 MB;
    - a new system's sky in place within a few seconds of the system appearing, with no main-thread frame over 2 ms of
      upload.
  - **Map:**
    - ≤ 4 ms GPU at 250 k resolved stars;
    - ≤ 2 ms main thread per frame;
    - ≤ 64 MB while open, freed on close.
  - **Planets:**
    - ground detail and rings add no texture memory beyond their generated profiles;
    - scatter stays within the stock scatter cost at the same density.
- Results go in `docs/p5-results.md`.

**Done (2026-12-03).** Results in `docs/p5-results.md`:
- 50 skies in a row and the reload;
- the map re-run, with the zoom sweep, picks, scenes, exits and cycles;
- OpenGL;
- 73 review close-ups;
- the budgets table.

Escape and Alt+G need a real keyboard, and Metal needs a Mac; both are left to the owner.

## Owner input
I chose defaults so work can start. Each is a constant or a setting.
- **Sky frame `R_sys`:** per system from its seed (default). The alternatives are none (the galaxy band always runs
  along every planet's equator) or one tilt for the whole save.
- **Home:** the fixed point at the centre of sector (420, 0, 0) (default), or a chosen generated star.
- **Resolve radius and magnitude limit:** set by probe C1, within 256–512 ly and magnitude 6.5–8.
- **Stock background:** replaced by ours by default, with a setting to keep it.
- **Map camera:** 3D orbit starting top-down (default), or the UI spec's flat view with a layer stepper.
- **Map in flight:**
  - the game keeps running, as in stock map view (default);
  - the stock flight UI (time warp, staging) stays visible over the map.
- **Map settings players see:** star budget, cloud detail, labels.
- **Ring plane:** the equator (default; KSP bodies have no axial tilt, so a tilted ring would not match the moons).
- **Rings on hot Jupiters:** dropped by the mapper (default) or kept.
- **Bundles:** built locally and committed (default), or built in CI with Unity licence secrets.
- **Scatter colliders:** none (default).
- **Lava glow:** no stock-shader stopgap. It waits for our overlay shader in step 9 (default).
- **`feature/system-tab`:** merged in step 6 (owner decision 2026-12-02).
- **Mac testing:** when the Mac is ready. Until then the macOS bundle ships untested.

## Not in P5
- **A looks phase between P5 and P4** (owner decision 2026-12-03). It covers:
  - the taste pass;
  - more terrain and planet types;
  - research and integration of EVE (Redux), Blackrack's volumetric clouds and Scatterer: generated per-planet
    settings, rebuilt on each system change.

  Parallax Continued cannot run alongside the mod, because it needs Kopernicus. Fresh test installs are set up for
  each visual mod. Blackrack's clouds is a paid release and needs the owner's copy.
- Travel between systems and using the destination (P4).
- Taste tuning of palettes, colours, band contrast and star colour (after P5).
- Generated detail textures, texture-array terrain, and replacing the stock terrain or scaled shaders.
- Clouds and city lights (EVE's domain).
- CI builds of the bundles, until the licence decision.
- Bundles for KSP Retooled (Unity 6).
