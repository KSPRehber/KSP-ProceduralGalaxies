# Deep sky plan: a realistic sky, nebulae and black holes as places, a volumetric galaxy map

> **Status (2026-12-08): accepted by the owner** (Q1–Q6 and Q8 as recommended below; Q7 changed: a central
> supermassive black hole is wanted if possible, see Q7, and C1–C7 accepted as recommended; playable nebulae may come later, not in this plan). Nothing is built except the nebula switch on branch
> `sky-nebulae-off` (ae2c777: `PG_SKY { nebulae = false }` by default, not yet checked in game). Written from the sky,
> deep-sky and galaxy-map code on `p4-travel` (241565c), `docs/p5-plan.md`, `docs/celestial-objects.md`, research 18,
> 19 and 28, and Singularity's source (github.com/LGhassen/Singularity, MIT, commit 3034093 of 2026-05-16, read in
> full: 1 372 lines of C#). Nothing here was run in game. Anything not confirmed in code or in game is marked UNVERIFIED.
>
> Owner requests (2026-12-08): "I'm not really comfortable with the pink glows… Is there any way we can only display
> the procedurally generated stars?"; "make nebulae and black holes travellable stuff that actually exist instead of
> being a part of skybox"; Singularity "could help for the black holes"; "Can we make the galaxy view volumetric?"

## What the player sees when this is done
- **The sky looks like a dark night sky seen by eye.** Stars and the Milky Way band as now. Colour fades out of faint
  light, as it does for the eye. Nebulae are there but faint: only the brightest and nearest show, as soft grey-green
  patches, not pink glows. A "photo" setting gives long-exposure colours for players who want them.
- **Nebulae are 3D clouds, not flat sprites.** Their shape and brightness change from system to system, and a system
  inside one sees it all around: glow in most directions, stars behind it dimmed. Planetary nebulae and supernova
  remnants are shells around their own star, seen from inside when you are at that star.
- **Nebulae are places.** The navigator and the galaxy map say which stars lie inside a nebula ("in the Varo Nebula"),
  and the player can pick one of them as a destination. Arriving there puts the nebula around them in the sky.
- **Black holes look like black holes.** With Singularity installed, a black-hole system's star bends the light behind
  it. Without Singularity, it stays a small dark body, as now.
- **A supermassive black hole at the galactic centre** is a place to fly to, with a star whipping around it (see
  "Central black hole").
- **The galaxy map is a 3D galaxy.** Seen from any angle, the disc has thickness, the bulge is round, dust lanes block
  the light behind them and the arms glow through the haze.

## Where it starts

**The sky** (`Rendering/SkyRenderer.cs`, `Rendering/SkyData.cs`, `Core/Sky/`; docs/p5-plan.md step 4):
- Up to three skies are held: home, and one per slot group's loaded system. Each is built on a worker in 3.9–5.9 s, of
  which the far bake is 3.7–5.2 s, and uploaded in about 10 frames (at most 1.9 ms per frame).
- **Far tier:** a 2048² cubemap per sky (BC1, 16.8 MB on the GPU). It holds the diffuse light of all stars beyond the
  resolve radius (256 ly), integrated along each line of sight through the disc's star density and dust
  (`FarSkyDiffuse`, `FarSkyModel`), plus statistical point stars (`FarSkyPoints`). Dark nebulae within 1 000 ly are
  baked in as absorbing screens at their centre's distance. The diffuse light is integrated on a 256-cell grid per face
  and upsampled (`FarSkyRequest.cs:19`).
- **Near tier:** about 2 800 resolved stars as quads.
- **Deep-sky sprites:** about 285 per sky: emission, reflection and planetary nebulae, supernova remnants and clusters,
  drawn as additive billboards (`SkySprite`, `SkySpriteMesh`). Their brightness is on the same exposure scale as the
  stars (`SkyExposure`: a magnitude-5 point fills one reference pixel). Dark nebulae also dim the stars behind them on
  the CPU. On `sky-nebulae-off` the glowing sprites are not built by default; the dark-cloud dimming is unchanged.
- **Brightness is roughly right; colour is not.** The generator gives emission nebulae 1e3–1e5 L☉ in 5–50 ly
  (`DeepSkyGenerator.cs:232-235`). For comparison, the real Orion Nebula is about 3 600 L☉ (my estimate from its
  magnitude 4 at 1 344 ly), so the range is plausible. A 1e5 L☉, 50 ly nebula 500 ly away has a surface brightness of
  about 21 mag/arcsec² (computed), which our exposure draws at about 1.6 % of full white, 15 % after sRGB encoding:
  faint but visible, about what a dark-sky eye gets. What is wrong is the colour: the sprites carry photo colours
  (`Mix(Pink, Teal, …)`), while the eye sees no colour at that brightness. The band has the same issue, more mildly.

**Deep-sky data** (`Core/DeepSky/DeepSkyGenerator.cs`, `docs/celestial-objects.md`): emission nebulae (5–50 ly),
reflection nebulae (1–8 ly), dark nebulae (2–30 ly, opacity 0.4–0.95), open clusters (50–1 500 stars, display only),
globular clusters (120–180 per galaxy), and host-linked planetary nebulae (0.2–2 ly, on a white dwarf) and supernova
remnants (on a neutron star or black hole; 70 % of neutron-star remnants have a pulsar period). About 10 of each kind
in a 540 ly cube near the test sector. Each object has its own hash stream, so none of this changes star or system
generation. Clusters add no generated stars.

**Black holes and neutron stars now:**
- Remnants come from `StellarModel` (`Core/Astro/StellarModel.cs:93-110`): white dwarf below 8 M☉ initial mass,
  neutron star (1.4 M☉, 11 km) from 8 to 20 M☉, black hole (0.3 × initial mass, Schwarzschild radius) above. Black holes
  and neutron stars get 0–1 planets (`SystemGenerator.cs:370-372`); black holes never get a companion star
  (`SystemGenerator.cs:54`).
- In KSP the ProxyStar takes the remnant's radius × the star radius scale, clamped to at least 10 km
  (`KspMapper.cs:42, 89`). So a black hole or neutron star is a 10 km star body.
- `ScaledLooks` turns its corona off (`Pool/ScaledLooks.cs:413-416`). Its disc is tinted from
  `StarColor.FromTemperature(spec.Star.TemperatureK)` (`ScaledLooks.cs:400`), and a black hole's temperature is 0 K,
  which returns the coolest table colour, not black (`StarColor.cs:19`). So by the code a black hole is a tiny glowing
  red ball, too small to see from its planets. UNVERIFIED in game; step 4 fixes it either way.
- The navigator shows "Black hole" and "Neutron star" badges and what the star formed as (P5, `docs/p5-plan.md:1025`).
  The map draws no light for black holes (`StarColor.Emits`).
- Pulsar periods exist as data only.

**The galaxy map** (`GalaxyMap/GalaxyMapScene.cs`, `Core/Map/`; P5 decision 7):
- One render unit is 1 ly; every batch is translated from the camera in double each frame, on one command buffer.
- Four tiers: a baked face-on galaxy image (`GalaxyImageBaker`: column density, a young blue ridge along each arm,
  dust lanes on the arms' inner edges, pink H II and blue cluster knots, an asinh stretch), cloud cells of stand-in star
  points and haze (`CloudAggregator`), resolved stars per sector chunk, and uGUI labels. Deep-sky sprites and globular
  clusters are drawn too.
- **Thickness is faked:** the image is drawn five times at heights −900, −450, 0, 450 and 900 ly with weights 0.1–0.5
  (`GalaxyMapScene.cs:24-26`). Tilted, the disc looks like a stack of sheets; edge-on it is a thin bright line.
- The galaxy: 60 000 ly radius, disc scale length 8 500 ly, scale height 1 000 ly, 4 arms, a 4 500 ly bulge
  (`GalaxyParameters.cs:35-47`). There is no central black hole.

**Shaders:** `unity/PGShaders`, Unity 2019.4.18f1 (KSP's version), built in batchmode into three bundles: Windows
(Direct3D 11, OpenGLCore), Linux (OpenGLCore, Vulkan), macOS (Metal, OpenGLCore). 20 shaders today; none uses a 3D
texture or a ray-marching loop yet. Rebuild: `Unity -batchmode -nographics -quit -projectPath unity/PGShaders
-executeMethod PGShaders.BuildBundles.All -logFile -` (13 s).

**Offline previews:** `tools/ProceduralGalaxies.GoldenCheck --bench-farsky` already bakes a far tier without KSP and
writes the six faces, a cross and a galactic panorama as PNG. The deep-sky sprites are not in those previews.

## What the research found

### Singularity
Read in full at 3034093 (`Singularity/Singularity/*.cs`, cited `Sg/File.cs:line`). MIT licence: reading, calling and,
with attribution, copying are all allowed; we still only call it.

- **One instance per scene.** `[KSPAddon(AllGameScenes, false)]` (`Sg/Singularity.cs:11`). It waits five fixed updates
  (`:73`), then: reads `Singularity_config` (resolutions, `lensingStacking`), captures the sky into a cubemap
  (`SetupCubemap`, `:124-152`), creates two screen-sized buffers and a depth buffer, and binds its objects.
- **Binding is by name, once per scene, from the game database.** `LoadSingularities` reads every
  `Singularity { Singularity_object { … } }` node (`:169-181`); each needs `name` and `gravity`.
  `AddSingularityObject` (private, `:184-210`) finds `ScaledSpace.Instance.transform.FindChild(name)` (`:188`), the
  scaled-space object of that name, adds a `SingularityObject` component to it, adds it to the public `loadedObjects`
  list (`:26`) and calls its public `Init(ConfigNode)` (`Sg/SingularityObject.cs:57`). Nothing re-reads the configs
  later in the scene.
- **But it can be changed live, by reflection:**
  - **Add:** the same three steps `AddSingularityObject` takes (add the component, add to `loadedObjects`, `Init`),
    or a reflection call to the private method itself. `Singularity.Instance` is public.
  - **Change:** `SingularityObject.ApplyFromUI(ConfigNode)` is public (`:280-313`): gravity, disc, hiding the body,
    the lensing sphere's size, the wormhole target. It is what Singularity's own in-game editor calls.
  - **Remove:** destroying the component destroys its lensing sphere and shows the body's scaled mesh again
    (`OnDestroy`, `:315-326`). The object must also be taken out of `loadedObjects`: Singularity walks that list every
    frame it renders (`Sg/Singularity.cs:233-260`) and would touch the destroyed object.
  - So a pool star can become a black hole when a black-hole system is applied, and stop being one when the group
    shows another system. UNVERIFIED in game (probe D0.1).
- **What it draws:** a sphere on scaled-space layer 10 around the body (`Sg/SingularityObject.cs:190-212`), with a
  shader that bends three sources: the sky cubemap captured at scene start, a cubemap of the scaled scene rendered from
  the black hole (`Sg/SingularityCenteredCubeMap.cs`), and the screen behind it. Scaled space only: in flight near a
  black hole, vessels and anything in local space are drawn over the effect, not bent by it.
- **Sizes:** the apparent horizon is `sqrt(gravity) × 5` scaled units = 30 km × √gravity (`:65`); the lensing sphere
  is `scaleEnclosingMesh × sqrt(|gravity|) × 120` scaled units = 720 km × √gravity (`:68`). Matching our 10 km body
  gives gravity ≈ 0.11 and a lensing sphere of about 240 km. From a planet 1e9 m away that sphere is 0.03° across,
  under one pixel at the reference field of view, and Singularity skips objects under one pixel
  (`Sg/SingularityCenteredCubeMap.cs:79`). So a realistic black hole is seen only within a few thousand km. That is
  also true of real stellar black holes.
- **Accretion disc:** optional, from a texture file (`useAccretionDisk`, `accretionDiskTexturePath`, inner and outer
  radius in metres, normal, rotation speed in rpm, radial or planar mapping; `:117-172`). The texture is loaded from a
  path under GameData, so we would ship one, or generate one and write it to disk once. Its wiki says the disc
  "probably doesn't work correctly if the celestialBody is not hidden".
- **Wormholes (visual only):** `wormholeTarget` names another Singularity object; the mouth then shows the target's
  scene cubemap (`SetupWormhole`, `:216-236`). Both mouths must be bound objects in the same scene. The texture it sets
  is the material property `wormholeCubemap`, so another cubemap could be put there by reflection on the private
  `singularityMaterial` (UNVERIFIED). Negative gravity gives a "white hole".
- **The sky it bends is captured once per scene** (`Sg/Singularity.cs:150`), five fixed updates in. Our sky is built
  on a worker and uploaded over about 10 frames, so the capture can come before our sky is in place, and a system
  loaded later in the same scene (the Tracking Station, the galaxy map in flight) changes our sky but not Singularity's
  copy. Its `galaxyCubemap` field is public, so we can capture it again when our sky changes, the same way it does
  (white fade colour, the cube at its initial rotation, `galaxyCamera.RenderToCubemap`; `:124-151`). UNVERIFIED.
- **Cost (computed from the code, UNVERIFIED in game):**
  - Always, with Singularity installed, whether or not any black hole exists: the sky cubemap at
    `galaxyCubemapResolution` (2048 default: 6 × 2048² × 4 bytes with mips, about 134 MB), two screen-sized colour
    buffers (half floats when HDR) and a depth buffer.
  - Per black hole: a cube render texture at `objectCubemapResolution` (2048 default: about 134 MB of colour plus
    50 MB of depth), one face of it re-rendered every frame while it is over one pixel on screen, a re-render of the
    scaled scene once per frame, and a few command buffers on the scaled camera.
  - At 1024 both cubemaps drop to a quarter. These are the player's `Singularity_config` values, not ours.
- **Other:** it handles Scatterer's scaled ambient light (`Sg/SceneRendererHook.cs`). The KSP version it targets is not
  stated anywhere in the repo. Its shader bundles are per platform, with the Linux bundle also used for OpenGL on
  Windows (`Sg/Utils.cs:31-41`).

### Realism: what the eye sees
- In dim light the eye loses colour (rod vision). The Milky Way looks grey-white to the eye, and the Orion Nebula, the
  brightest emission nebula in our real sky, looks grey with a green tint, never pink. Pink and red are what cameras
  record from hydrogen-alpha light the eye barely sees. Bright stars keep their colour.
- So the "eye" look needs three things, all in Core where the light is composed: colour saturation falling with surface
  brightness (applied to the far tier, nebulae and clusters; the quads for bright stars keep theirs); nebula colours
  as the eye's response to their emission lines (green-grey for H II regions, blue-grey for reflection nebulae); and
  brightness on the one existing exposure scale.
- A "photo" look keeps today's colours, saturated, with an optional stretch. Both are cosmetic and outside the golden
  file.

### Nebulae as places
- **Scale:** a nebula is 0.2–50 ly across; a whole system in KSP is about 67 AU (4e12 m) around its star. A nebula
  can never be a cloud you fly into in KSP space. Being "in" a nebula means your star is inside it.
- **Membership:** a star is inside an object when it lies within the object's shape (sphere radius for field nebulae;
  the shell for planetary nebulae and remnants, whose host is already the star). At the generator's density near home,
  a 20 ly nebula holds on the order of 100 stars (UNVERIFIED; counted in step 3). Field objects can reach 200 ly beyond
  their sector (`DeepSkyGenerator.MaxRadiusLy`), so a star's query scans the sectors within 200 ly, field objects only
  (`GenerateField`, about 290× faster than full generation per `docs/p5-plan.md:383`).
- **3D in the far tier:** the far bake already runs per system on a worker, so a 3D nebula costs bake time, not frame
  time. A nebula is a density field: a soft radial profile × seeded noise (filaments for emission and remnants, wisps
  for reflection, clumps for dark clouds), a shell for planetary nebulae and remnants. Along each ray through its
  sphere, integrate emission and absorption front to back, then dim the far light behind by the transmission. Rays
  start at the viewer when the viewer is inside.
- **Cost estimate (UNVERIFIED, measured in step 2):** nebulae are soft, so a 1024² layer per face is enough (0.09° per
  texel). Seen from outside, a nebula covers a small part of the sky, so most bakes add well under a second. From
  inside one, every direction crosses it: 6.3 million rays × about 48 samples × 4 noise octaves, roughly 25 s on one
  thread, about 2–3 s on 12. A 512² layer quarters that. Memory: 12.6 MB of floats per face while composing; nothing
  extra on the GPU, since it goes into the same far-tier faces.
- **Clusters** are stars, not glow. They become statistical point stars in the far tier (like `FarSkyPoints`), from
  their member count and age, so "only generated stars" holds for clusters too.

### Volumetric galaxy map
- `FarSkyModel` and `GalaxyImageBaker` both describe the disc as separable in height: an (x, y) factor times a vertical
  exponential (`FarSkyModel.cs:11-22`). So a ray-marched galaxy needs no 3D texture for the disc: two 2D textures
  (emission colour, and dust optical depth) from the same model, the vertical profiles and the bulge in the shader, and
  a ray marched through the slab. This keeps memory to a few MB, like today's image.
- **Cost estimate (UNVERIFIED):** at half resolution (960 × 540), about 96 steps of two texture reads and an
  exponential per pixel: about 50 million steps a frame, around 1 ms on a mid-range GPU. Paid only while the map is
  open. Steps can drop with distance and when the ray leaves the slab.
- **Precision:** the map's camera is already a sector plus a double offset; the volume pass needs only the camera's
  position relative to the galactic centre (60 000 ly in float: steps of about 0.004 ly, plenty).
- **Order:** the volume draws first, then cloud points, stars and sprites on top. Optionally the star shader dims each
  star by the dust between it and the camera (a few steps per vertex).
- **Fallback:** if the shader is unsupported or the setting is off, the current five-slice image draws as now.
- Unity 2019.4 supports loops and 3D textures on all four of our graphics APIs; whether KSP under Proton (D3D11) and
  native OpenGL compile and run our loop is probe D0.4.

## Decisions (proposed)
1. **DS1. Realism first.** The default is the eye look (decision E1). Photo is a setting.
2. **DS2. Nebulae are baked, not drawn.** The 3D nebulae go into the far tier on the worker. The sky's deep-sky sprites
   go away; the galaxy map keeps sprites as map symbols.
3. **DS3. Nebulae become places through their stars.** No nebula is a KSP object. Membership is a Core query; the
   navigator, the galaxy map and travel show it.
4. **DS4. Singularity is a soft dependency**, by reflection, like Scatterer and EVE (`Compat/`). Without it, black holes
   get a plain dark look (the colour fixed, no glow). No code copied from it, though its licence would allow it.
5. **DS5. Black holes are realistic by default:** the horizon matches the body, lensing only near it, no accretion disc
   (our black holes have no companion to feed one). A disc is a setting (question Q3).
6. **DS6. The volumetric map replaces the image slices**, with the old drawing as the fallback.
7. **DS7. Wormhole and anomaly looks are built here; their rules are not** (see "Shared with the flying plan").

## Owner questions
Each has a recommended default; all are settings or constants, easy to change.

| # | Question | Recommendation |
|---|---|---|
| Q1 | Default sky look: eye (faint, colour fades in dim light) or photo (long-exposure colours)? | Eye. Photo as a setting. |
| Q2 | Nebulae in the sky by default once they are 3D and eye-bright? | Off until you have seen step 2's images, then decide. The switch exists already. Owner, 2026-12-08, after the in-game off/on/off comparison of today's flat glows: "better without the nebulae". |
| Q3 | Black holes: accretion discs? | None by default (realistic: isolated black holes do not glow). A "show discs" setting with a dim, generated disc. |
| Q4 | Black hole size: physical (lensing visible within a few thousand km) or enlarged so it shows from the planets? | Physical. |
| Q5 | Do nebulae change gameplay (science, resources, sensor noise)? | Not in this plan: label and sky only. |
| Q6 | Emission nebulae lit by a real hot star inside them (the brightest young star within the nebula, shown as its source)? | Yes, display only; it does not change star generation. |
| Q7 | A supermassive black hole at the galactic centre, as a destination? | **Owner (2026-12-08): wanted, if possible** ("cool as hell"). Recommended was: not in this plan, since it needs its own system type and a mass far beyond the pool's star range. It is possible: see "Central black hole" (step 8, questions C1–C7). |
| Q8 | Galaxy map nebulae: sprites (as now) or small 3D clouds when zoomed in? | Sprites in this plan; 3D map nebulae later. |

## Steps
Each step lists its test. Results go under "Built" and "In game" as in the P4 plan.

### Step 0: probes
In game, one session on a fresh copy of Almost-Stock with Singularity added ("Looks-Singularity", as the looks phase
does per visual mod), plus offline checks.
- **D0.1 Live black hole.** Load a black-hole system into group 0 in the Tracking Station (find one with
  `--census`); add a Singularity object to `PGSlot00` by reflection after Singularity's init; check lensing, no
  exceptions. Load a normal star: remove it (destroy, take out of `loadedObjects`); the body's mesh shows again, no
  exceptions for 300 frames. Repeat in flight with a load from the galaxy map. Pass: no exceptions, no leaked objects
  (`loadedObjects` count, GameObjects named "… singularity").
- **D0.2 Its sky copy.** Screenshot the lensed background before and after re-capturing `galaxyCubemap` once our sky
  is uploaded. Pass: our stars and band appear in the bent image, not stock's Milky Way.
- **D0.3 Cost.** Frame time and GPU memory with a black hole on screen, at 2048 and 1024 cubemap settings, and with
  Singularity installed but no black hole.
- **D0.4 Ray-march shader.** A test shader with a loop and a 3D texture, built into all three bundles, drawn in the map
  on D3D11 under Proton and on native OpenGL (and Vulkan if KSP starts with it). Pass: renders, same image on both.
- **D0.5 (offline) Eye look.** `--bench-farsky` panoramas with saturation falling with brightness, against today's.
- **D0.6 (offline) Black hole now.** Read the ProxyStar's scaled colour for a black-hole system from the
  `/looks` routes or a screenshot, to confirm or clear the red-disc reading above.
- **Test:** `tools/ingame/dsstep0.py`; offline images in `test-output/deep-sky/step0-<date>/`.

**Done in part (2026-12-08):** D0.1, D0.2, D0.3 and D0.6 ran with step 4, in `tools/ingame/dsstep4.py`; their results
are under step 4's "In game". D0.4 ran with step 5 (below). D0.5 has not run.

**D0.4 (2026-12-08, with step 5):** passes. `MapVolume`'s march (a loop with a dynamic bound, 2D reads with explicit mips
and a 3D texture read inside it) compiles into all three bundles and runs in KSP on Direct3D 11 (Proton) and OpenGL Core
(`-force-glcore`). A first comparison of the two APIs' pictures against each other missed a vertical mirror on Direct3D 11:
the owner saw it in an off-centre pitched view, where the volume's bulge sat above the horizon and the map's labels below.
The check now compares each volume picture with the flat image tier's picture of the same view (the map's own geometry,
which the labels follow), as taken and mirrored. After the fix the volume matches as taken on both APIs: face-on 4.5
against 21 mirrored, 45° 11 against 50, off-centre at 30° 13 against 36. Vulkan was not tried (KSP does not start with it
here).

### Step 1: the eye look
- Core: a colour-adaptation function of surface brightness (saturation from 0 below a threshold to 1 above another;
  constants marked as taste), applied when the far tier is composed (`FarSkyBaker`) and to whatever replaces the
  sprites. Bright resolved stars keep their colour.
- `PG_SKY { look = eye | photo }`, default eye; the dev route `POST /p5/sky-settings` takes it; changing it rebuilds the
  shown skies (as `nebulae` does on `sky-nebulae-off`).
- `--bench-farsky` takes the look and writes both panoramas.
- **Test:** Core tests (saturation curve, photo unchanged bit for bit); `dsstep1.py` screenshots of the same view in
  both looks from home and from one generated system.

### Step 2: 3D nebulae in the far tier
- Core `FarSkyNebulae`: density and emission fields per `DeepSkyObject` kind, seeded from its address; the ray
  integration over each object's footprint; transmission applied to the far light behind; viewer-inside handling.
  Dark nebulae move from screens to volumes (so nothing dims twice). Clusters become point stars.
- `SkyData.Build` stops building the deep-sky sprite mesh for the sky; `PG_SKY { nebulae }` now switches the 3D layer.
- `--bench-farsky` writes previews from chosen viewpoints, including one inside an emission nebula and one at a
  planetary nebula's white dwarf.
- **Budgets:** bake time from inside a nebula ≤ 2 s more than today's bake on the test machine; no change in GPU memory;
  upload unchanged (≤ 2 ms per frame).
- **Test:** Core tests (inside and outside, transmission, determinism per thread count); offline image review;
  `dsstep2.py` in game: the sky at a system inside a nebula, outside it, and at a remnant's host.

### Step 3: nebulae as places
- Core: `DeepSkyMembership`: the objects a star is inside, and the stars inside an object (sector scan within 200 ly,
  field objects only, cached per sector).
- Navigator and system tab: "in the <name> Nebula" (or remnant, planetary nebula); the nebula's own panel lists the
  stars inside it, nearest first, each selectable as a destination.
- Galaxy map: selecting a nebula outlines it and marks its member stars.
- Q6 (if yes): each emission nebula names its ionising star.
- **Test:** Core tests (membership agrees with the density field's edge; a remnant's host is a member); `dsstep3.py`:
  pick a nebula, list its stars, set one as the destination, check the Travel tab plans to it.

### Step 4: black holes and neutron stars
- **Without Singularity:** a black hole's scaled disc is black and unlit (fix `ScaledLooks.cs:400` to use
  `StarColor.For(kind, …)` and skip the glow); a neutron star stays a small blue-white point.
- **With Singularity** (`Compat/SingularityBlackHoles.cs`): at each re-skin of a ProxyStar (or companion) slot, remove
  any object we added for that slot first, then add one if the new star is a black hole: gravity from the body radius
  (Q4), no disc unless Q3's setting is on, `hideCelestialBody`. Re-capture Singularity's sky copy when our shown sky
  changes. Everything by reflection, off on the first failure with one log line, as `Compat/ScattererAtmo.cs` does.
- Re-skins hide and show scaled meshes (`ScaledLooks`, `DormantGroups`); they must not show a mesh Singularity hides.
- **Test:** `dsstep4.py` on Looks-Singularity: a black-hole system loaded and unloaded in the Tracking Station and in
  flight, a vessel flown to 2 000 km from the black hole (screenshots), memory and frame time against D0.3, and the
  same script on Almost-Stock without Singularity (the dark look, no errors).

**Built (2026-12-08, branch `deep-sky-blackholes`), with step 0's black-hole probes (D0.1, D0.2, D0.3, D0.6).**
- **Black look:** `ScaledLooks.RecolorStar` colours a black hole's disk black (it was the colour table's 1 000 K end,
  because its temperature is 0 K); its coronas were already off. `StarLight` gives it no lens flare (the flare was red
  for the same reason). Neutron stars are unchanged.
- **`Compat/SingularityBlackHoles.cs`** (Singularity 0.994, MIT, by reflection):
  - a black-hole star slot is attached the way Singularity's own `AddSingularityObject` does it (component, its
    `loadedObjects` list, `Init`), and detached out of the list first, then destroyed;
  - gravity (R / 30 km)², so the horizon is the body's 10 km and the lensing reaches 24 R (240 km);
  - attached only while the camera is in the black hole's slot group (each one allocates a cube render texture);
  - re-attached after every scene change, a frame after any removal;
  - Singularity's sky copy captured again into its own cubemap whenever the shown sky changes;
  - the lensing sphere's collider switched off at attach (stock's sunlight raycast hit it once, in flight);
  - off for the session on the first reflection failure, with one log line.
- **Settings:** `PG_SKY { blackHoleLensing = true  accretionDiscs = false }`. With discs on, a dim disc from
  `Core/Sky/AccretionDiscTexture.cs` (thin-disc temperature and brightness falling outward, written once to
  `PluginData/BlackHoles/disc.png`), from 3 to 15 horizon radii.
- **Dev:** `Dev/DeepSkyProbe.cs`: `GET /deepsky/blackholes`, `POST /deepsky/blackholes/settings`, `.../old-look`
  (D0.6's before picture), `.../recapture`, `POST /deepsky/singularity-config`, `GET /deepsky/memory`.
- **Test:** `tools/ingame/dsstep4.py setup look live flight cost disc`, and `nosing` with Singularity's folder moved out.

**In game (2026-12-08, Looks-Singularity, save `pgblackhole`, a copy of `pgtravel`; PG 421.-1.1-378, 8.2 M☉):**
`setup look live flight cost disc` 35 checks pass, 0 fail; `nosing` 3 pass; Core 773 pass.
- **D0.6:** before the fix the star's disk was `_EmitColor0 = (1.0, 0.22, 0.0)`, a small red ball; now black.
  Pictures: `test-output/deepsky/blackholes-2026-12-08/final/shots/look-before-fix.png`, `look-now.png`.
- **D0.1:** attaching and detaching while the game runs works.
  - Group 0 and group 1, in the Tracking Station and in flight (loaded by the galaxy map's loader): one object and one
    sphere when attached, the body's mesh hidden.
  - Away from the black hole's group, or after another star is loaded over it: no object, no sphere, the mesh shown,
    and no exceptions over 300 frames.
- **D0.2:** Singularity's own copy is taken before our sky has uploaded and bends an almost black sky
  (`d02-singularity-own-copy.png`). Ours bends our stars and band (`d02-our-copy.png`); a capture takes 170–220 ms of
  main thread at 2048, once per change of the shown sky.
- **D0.3:**

  | Cubemap setting | Singularity's sky copy (installed, no black hole) | Per attached black hole (render textures) |
  |---|---|---|
  | 2048 (its default) | about 130 MB | +192 MB |
  | 1024 | about 33 MB | +48 MB |

  With the lensing on screen at 1024×576 a frame took 4.6 ms (p95 6.5 ms).
- **Without Singularity:** not present, the black body drawn, no exceptions.
- **Pictures:** `live-g0-4R.png`, `live-g0-12R.png`, `live-g0-40R.png`: the shadow (about 2.6 horizon radii across, as
  for a real black hole) and the thin bright ring of bent light.
- **Found, then fixed (2026-12-08, `dsstep4.py gee thrust camera gmap sphere`):**
  - **B-1, saving in a close orbit.** A 2 000 km orbit (period 5.8 s, 2 186 km/s) read 49 824 g in free fall and stock
    refused to save "under acceleration"; 50 000 km read 0.65 g. Cause: `Vessel.UpdateAcceleration` averages 20 frames of
    measured acceleration and subtracts only the latest gravity; around a 10 km black hole gravity turns about 1.2° per
    frame, so the 9.5-frame lag leaves about 20 % of gravity. `StockFixes/FreeFallGeeLag.cs` averages each frame's
    acceleration minus that frame's own gravity instead (pool bodies only). Free fall now reads at most 0.005 g at
    2 000 km and 0.000 g at 50 000 km; stock clears the save; a quicksave and reload keeps the orbit to 1e-7. A Kerbal X
    under full throttle there still reads 2.26 g and stock still refuses the save.
  - **B-2, the map camera.** The camera's pivot hangs under the target's scaled body. A re-skin changes a star slot's
    scaled scale by the ratio of the radii (`BodyReskinner.ApplyScaled`), so loading L's star over the black hole while the
    camera was on it multiplied the pivot's world scale by about 28 000, and it kept that scale through later targets and
    scene changes: 13 scaled units asked, 279 764 drawn. `StockFixes/MapPivotScale.cs` puts the pivot's world scale back
    to 1 before the camera moves (stock never scales it), and lets the camera come to 3 radii of a black hole (stock's
    floor is 10 scaled units, 6 radii of a 10 km one). The camera now gets to 3 and 8 radii in group 1 after that
    re-skin, in flight map view and in the Tracking Station after flight.
  - **B-3, the galaxy map.** Black holes are kept apart in `SectorPhotometry` (`DarkCount`, `DarkPosition`) instead of
    dropped, and `MapScreenPicker.DarkMarkers` / `PickDark` mark and pick them as if they shone like the Sun, in views up
    to 120 ly wide. The HUD draws a dark disc in a faint violet ring; a click selects. Neutron stars and white dwarfs
    were not missing: they emit, so they are drawn as faint stars.
  - **B-5, the lensing sphere's edge and a band in the disc plane** (the owner's screenshot with discs on). Singularity
    tests the disc against its whole plane and clamps the radius into the image's v range; with the repeat wrap it sets
    for radial mapping, the clamped ends sample a mix of the outermost and innermost rows. Our innermost row (a 6 %
    alpha, nearly white) therefore lit every ray crossing the disc plane inside the sphere: a band out to the sphere's
    edge and a grey arc above the shadow. `AccretionDiscTexture` now keeps its first and last two rows clear (image
    `disc-v2.png`, versioned so an old one is not reused). With discs off the sky inside the sphere matches the sky
    outside to 0.7 grey levels on average: Singularity's own floor of one level (its shader starts each ray at 1/255).
    That is upstream and not visible in the pictures; its galaxy fade colour is the stock cube's, as ours, so a fade
    change needs no new capture.
  - **The disc** reads as a filled, softly glowing disc, brightest at its inner edge, with the dark gap inside the inner
    radius; edge-on it shows the arc over the top and the ring under the shadow.
  - Pictures, in `test-output/deepsky/blackholes-2026-12-08/fixes/`: `b5-before-after-off-*.png` (old disc image, ours,
    none), `camera-flight-map-*R.png` (lensing in flight map view), `camera-flight-disc-*.png` (the disc close up),
    `camera-ts-g1-3R.png`, `gmap-*.png`.
- **Still open:** Singularity adds a lensing renderer to the scaled camera at every scene start and never removes the old
  ones (upstream, harmless so far).

### Step 5: the volumetric galaxy map
- Core: bake two 2D textures from `FarSkyModel` and `GalaxyImageBaker`'s layers: emission colour (the disc, ridge and
  knots, without the lanes) and dust optical depth (the lanes and patches), plus the vertical scale heights and the bulge
  as constants.
- Shader `PGMapVolume`: a ray march through the slab and the bulge on a full-screen pass at half resolution, upsampled;
  added to `GalaxyMapScene`'s command buffer before the other tiers.
- The haze part of the cloud tier goes (the volume replaces it); stand-in points stay.
- `MapSettings`: volume on or off; off draws the five slices as now.
- **Budgets:** ≤ 2 ms GPU at 1080p on the test machine; no CPU cost per frame beyond setting a few values.
- **Test:** offline: render the volume on the CPU from a few camera positions with the same model (a slow reference for
  the shader); `dsstep5.py`: screenshots face-on, at 45°, edge-on and from inside the disc near home, frame time, and
  the fallback.

**Built (2026-12-08, branch `deep-sky-volumetric-map`).**
- **Core** (`Core/Map/GalaxyVolume.cs`):
  - `GalaxyLook.LayerRows` keeps the image's layers apart from the same samples: disc light, young light (ridge and
    knots), and the lanes' absorbed fraction. Where there is no lane, the tone-mapped sum equals the image's texel (worst
    difference 1 of 255).
  - `GalaxyVolumeBaker` makes two 1024² layers: disc RGB with the lane fraction, and young RGB with the sky's diffuse
    dust per light-year at z = 0 (`FarSkyModel.DustOpacity`). It takes about 130 ms.
  - The vertical profile keeps the face-on light exactly: an exponential disc (the generator's 1 000 ly) plus a round
    Gaussian bulge (85 % of the light at the centre, radius 1.3 × the bulge radius, flattened 0.6). Young light lies at
    0.3 × the disc's height and dust at the sky's.
  - `GalaxyVolumeRenderer` is the shader's CPU reference (march and tone map). `GalaxyVolumeNoise` is a tileable 32³
    value noise. `HalfFloat` packs half floats with mip chains.
- **Shader `ProceduralGalaxies/MapVolume`:**
  - Pass 0 marches 64 steps per ray through the slab and the cylinder, into a half-resolution ARGBHalf target. It uses
    a per-pixel start dither, mips from the step's footprint, an exact emission-absorption step per channel, and 3D
    noise on the dust.
  - Pass 1 upsamples, applies an exposure, tone-maps like the image (asinh stretch, shoulder, saturation, white spill)
    and adds the result.
- **Plugin:**
  - `GalaxyMapScene` draws the volume in place of the five image slices when it is ready and switched on. Everything
    else (stand-in points, stars, deep-sky sprites, constellations, labels, markers) draws on top as before.
  - The volume leaves a hole around the focus for the map's own stars and stand-ins: at least 3 000 ly, or the
    stand-ins' reach, shrinking to none for views 12 000 to 30 000 ly wide.
  - Exposure is 1 for whole-galaxy views and `volumeNearExposure` (0.04) at 2 000 ly wide and less, log-smooth between.
    From inside the disc a line of sight collects far more light than the face-on column the tone map is tuned for.
  - `MapWorker` bakes the layers after the image and keeps them across map opens.
  - `MapSettings` / `PG_MAP`: `volume` (off draws the image as before), `volumeSteps`, `volumeLaneDust`,
    `volumeDiffuseDust`, `volumeNoise`, `volumeNearExposure`.
  - Dev routes: `POST /gmap/volume`, `POST /gmap/volume-bench` (the march's GPU time by blocking readback); `GET /gmap`
    reports the volume.
- **Tests:** 17 Core tests (`GalaxyVolumeTests`), with reference pictures for four views. All 793 Core tests pass and the
  golden check is unchanged. `tools/ingame/dsstep5.py` (setup, views, timing, bench, fallback, looks).

**In game (2026-12-08, own install `Map-1`, a copy of pgtravel, Tracking Station):**
- **Results:** 22 checks pass on Direct3D 11 and 22 on OpenGL, with no exceptions. Pictures are in
  `test-output/deepsky/volumetric-map-2026-12-08/`.
- **Views** (`sheet-d3d11-views.png`):
  - Face-on, the volume matches the old image.
  - At 45° it has depth instead of stacked slices.
  - Edge-on it is a 3D galaxy with a round bulge and a dark dust lane, where the image was a thin line.
  - From inside the disc near home, the Milky Way band crosses the sky behind the local stars, with the bulge toward the
    centre.
- **Fallback:** switching the volume off brings the old image back, and on again draws the volume.
- **Owner's live look, two fixes (2026-12-08):**
  - **Vertical mirror on Direct3D 11.** The composite pass wrote clip positions directly and missed the vertical flip
    Unity applies when it renders the camera into a flipped target. Pass 1 now takes `_ProjectionParams.x`, like every
    other draw; pass 0 (our own target) does not. OpenGL was right before and is unchanged.
  - **Too dominant and moving up close.** The volume now takes the flat image's fade: full from 10 000 ly wide, nothing
    below 2 500 ly. Once the stars resolve it is gone (`fade` 0 in `GET /gmap`).
  - Re-run on Direct3D 11 and OpenGL: 23 checks each pass, the four inside views faded out, no exceptions. Before and after
    pictures are in `fix-before-after.png`.
- **GPU cost** (`/gmap/volume-bench`, 960 × 540 target, which is half of 1080p, 64 steps, Direct3D 11):
  - 0.9 ms face-on, 1.0 ms inside, 1.5 ms edge-on, within the 2 ms budget.
  - Face-on scales with the steps: 0.5, 0.9 and 1.7 ms at 32, 64 and 128.
  - The readings are noisy. On OpenGL the readback timing came out incoherent (32 steps slower than 128), so it is not
    used.
  - Frame time could not show the cost: the window stayed at about 17.4 ms whether the volume was on or off.
- **Looks for the owner** (`looks-options.png`):
  - Dust: lanes only, lanes with half the sky's dust (the default), the sky's full dust, or no dust.
  - Exposure from inside: 0.02, 0.04 (the default), 0.1 and 0.25.
  - These are taste choices; the defaults are a first pick.

### Step 6: wormhole and anomaly looks (after the flying plan decides where they are)
- A wormhole mouth: a Singularity object with a wormhole look, hosted on a plain object under `ScaledSpace` that we
  place each frame, so it needs no pool slot (`FindChild` accepts any child; UNVERIFIED that Singularity copes with a
  host that has no mesh, which its code allows for: `Sg/SingularityObject.cs:91`). Through it, the destination's sky:
  our far tier baked for the destination system (one more sky build, 16.8 MB) set on the mouth's material by reflection.
- Without Singularity: our own glow shader (`PGGlowScaled` family) as the marker.
- An anomaly: a glow with no lensing, same host mechanism.
- **Test:** `dsstep6.py`: a mouth placed near a vessel, its destination sky visible through it, removal on swap.

### Step 7: exit tests and the taste review
- A tour: home, a system inside an emission nebula, a planetary nebula's white dwarf, a black-hole system (with and
  without Singularity), and the map from four angles; screenshots for the owner's taste review.
- Regressions: `p5step10sky.py`, `p5step7c.py`, the P4 trip tests touching sky changes (`p4step2.py trips`).
- Memory: 20 system loads with the 3D nebulae on; Mono and Unity no higher than today's sky (P5 step 4 numbers).

## Central black hole

Owner (2026-12-08, Q7): wanted, "cool as hell", if possible. **It is possible.** Nothing in KSP or our code rules it
out, and it changes no generated output. It needs the real-scale layout (the flying plan's step 2: the root in the
product) for room around it, and step 4 here for its look. Everything below comes from the code and arithmetic; nothing
was run in game.

**At real scale (2026-12-08).** The flying plan now places every star at its real galactic position around a root that
follows the player (its FD16–FD20). For the centre that means:
- it sits at its real place, about 26 900 ly (2.55e20 m) from home, not at a squeezed spot; with the root on the black
  hole it is 1e13 m from the root, like any shown star;
- the squeezed layout's limits no longer apply: no `D_max`, no "spot at least 1.25e14 m from Kerbol" (the 0.4 × rule)
  and no log-tail crowding. The only rule left is the flying plan's FD20: two loaded stars' spheres of influence must not
  overlap. Its nearest generated star is 1.29 ly away, 226 times what its 5e13 m SOI needs (flying plan step 1's layout
  report), so it loads with any neighbour and needs no hop;
- reaching it: Jump as today; warp drives over 26 900 ly (Blueshift's 30 c: about 900 years of game time, about 3 days of
  real time at full warp); the guaranteed wormhole of C6. Rockets cannot;
- the plugin's ProxyStar SOI (`PoolLayout.ProxySphereOfInfluenceM`, 4e12 m, applied in `PoolInjector` and clamped in
  `BodyReskinner`) must take the centre's 5e13 m from `GalaxyObjects.PoolFor` (step 8, plugin).
The paragraphs below that mention spots, `D_max`, the 0.4 × rule or crowding describe the squeezed layout and are kept
for the record.

### What the player sees
- The galaxy map marks a black hole at the heart of the bulge, named after the core: "<core name> A*", as Sagittarius
  A* is (the core's seeded name, `Core/Generation/RegionMap.cs:44-49`). From home it is hidden in visible light: the
  sky's dust model puts about 28 magnitudes between home and the centre along the plane, close to the real value
  (about 30).
- It is a destination like any star: the navigator, search, the Travel tab. Today's Jump reaches it; drives reach it
  under the flying plan at real scale (26 900 ly from home); a guaranteed wormhole is question C6.
- At the edge of its sphere of influence its pull is gentle: 2 mm/s² at 5e13 m. A ship that does nothing falls
  straight in, over about 19 KSP years. A sideways burn of 6–13 km/s at the edge turns the fall into a plunge orbit that
  passes 2–10 horizon radii from the black hole at 5–10 % of light speed, about every 39 KSP years.
- One hot blue star, S2, circles it on the real S2's orbit, scaled as KSP scales every orbit: once every 16.0 KSP
  years (Kerbin years), at 2 390 km/s at its closest. It is the system's light (question C4).
- With Singularity: lensing about 23 px across from 1e13 m and 13° of the sky from 1e12 m, with a dim accretion disc
  (question C3). Without it: a black ball and a faint glowing ring.
- Flyby and orbit World Firsts come from P4 step 7's per-system records, as for any star. There is nothing to land on.

### What the research found
**The galaxy's centre now.**
- Stars follow an exponential disc with no extra bulge density: `n = n0 · e^(−R/8 500 ly) · e^(−|z|/1 000 ly) · arms`
  (`Core/Generation/SectorGenerator.cs:30-60`, `Core/Sky/FarSkyModel.cs:12-17`). That is 0.096 stars per cubic
  light-year at the centre (`GalaxyParameters.cs:37`) against about 0.004 at home. The bulge (4 500 ly) is only a region
  name, "<core> Core" (`RegionMap.cs:65-66`).
- Nothing special sits at the centre. Galactocentric (0, 0, 0) is the corner where sector (0, 0, 0) meets its
  neighbours (`Core/Model/GalaxyPosition.cs:31-35, 52-54`), among about 25 000 generated stars per sector, about 2 ly
  apart on average.
- Home is the centre of sector (420, 0, 0) (`Core/Sky/HomeSystem.cs:15`): 26 912 ly from the centre, in the plane.
- **Dust:** 0.3 mag per 1 000 ly at home's radius, growing inward over a 12 750 ly scale (`Core/Sky/FarSkyRequest.cs:22-24`,
  `FarSkyModel.cs:51-53`), so 2.5 mag per 1 000 ly at the centre. Along the plane from home to the centre that adds up to
  about 28 magnitudes before arms and patches (0.3 × 12.75 × (e^(26 912/12 750) − 1)). Out of the plane at the centre it
  is about 1 magnitude (a 400 ly dust scale height).
- **The sky at the centre:** P5 counted 4.8e6 stars within the 256 ly resolve radius at the core, against 2.6e5 at home
  (`docs/p5-plan.md:76`). The near tier draws at most 40 000 (`Rendering/SkySettings.cs:33`). The build time there was
  never measured (probe C0.5).

**A unique object in a seeded galaxy.**
- Home already is one: a synthetic VBID with star index `int.MaxValue` in sector (420, 0, 0), above any real index,
  since a sector holds at most 200 000 stars (`HomeSystem.cs:17-22`, `GalaxyParameters.cs:41`).
- The centre can take the same route: `G<seed>/S0.0.0/2147483646` at galactocentric (0, 0, 0), with its own `IsCentre`.
  Sector generation never produces it, so no generated output changes: no `GeneratorVersion` bump, and the golden check
  is unchanged. Its values are fixed (C1), so it needs no new hash stream, and its name reuses the core's.
- **The catch is the lookups.** About 15 places turn a VBID into a star with `GenerateStar(id.Sector, id.StarIndex)`
  after checking `StarIndex < StarCount`, for example `UI/DetailPane.cs:197-203`, `UI/Panels/TravelPanel.cs:321, 706`,
  `UI/Panels/SystemPanel.cs:280, 300`, `UI/GalaxyContext.cs:206-208`, `TrackingStation/TrackingSource.cs:88-95`,
  `GalaxyMap/GalaxyMapMode.cs:852-853`, `Swap/TripCheck.cs:315`, `Rendering/SkyRenderer.cs:246`,
  `Core/Browse/FavoritesView.cs:153, 201` and `Core/Browse/StarListSnapshot.cs:232`. Home is handled at each by
  `HomeSystem.IsHome` (47 uses). A branch per site for the centre would repeat that; one Core resolver is better.
- **Its system** is a `StarSystemData` built directly, not by `SystemGenerator`:
  - the primary: `StarPhysics(BlackHole, 4.15e6 M☉, Schwarzschild radius, L = 0)`, as `StellarModel` makes stellar black
    holes (`Core/Astro/StellarModel.cs:91-93`);
  - S2 as an orbiting companion, from `StellarModel.Evolve(14 M☉, 6.6 Myr)`: about 17 200 L☉, 4.5 R☉, 31 100 K (built;
    about 14 400 L☉ and 29 800 K at age zero);
  - no planets and no belts.

**In KSP**, with the mapper's stock scaling (star GM / 113, star radius × 0.376, orbits × 0.0909;
`Core/Ksp/ScaleProfile.cs:6-10`, `Core/Ksp/KspMapper.cs:84-91`):
- **Size:** GM 4.875e24 m³/s², about 4.2 million Kerbols. The horizon radius is 1.226e10 m real, so the body's radius is
  4.61e9 m (17.6 Kerbol radii). No orbit outside the body is faster than light: the circular speed at its surface is
  0.11 c.
- **SOI.** Today's ProxyStar SOI is 4e12 m, clamped at apply (`ScaleProfile.cs:61`, `Pool/BodyReskinner.cs:704-709`),
  because today's spots are 1e13 m from Kerbol (`Pool/PoolLayout.cs:49`).
  - With 4e12 m, a ship arriving at rest at the edge falls in within 186 days. It needs 53 km/s sideways just to miss
    the horizon, and 167 km/s for a pass at 10 radii: no rocket can.
  - With 5e13 m: 2 mm/s² at the edge, 19 years to fall in, and 6–13 km/s sideways for a periapsis of 2–10 horizon
    radii.
  - 5e13 m also holds S2's orbit: its apoapsis of 2.62e13 m plus its own 9.0e10 m SOI stays inside 0.9 × the SOI, the
    mapper's companion rule (`KspMapper.cs:108`).
  - It needs a spot at least 1.25e14 m from Kerbol (the 0.4 × rule). The flying plan's spots give that: 3.7e14 m with
    the layout centred at home and 3.8e14 m with it centred on the black hole, with `D_max` at 1e15 m (the curve stops
    at `D_max` / 2; flying plan FD3, FD4). It needs `D_max` of at least about 3.4e14 m. With the 1e14 m fallback the
    spot is about 4.5e13 m and the SOI clamps to 1.8e13 m: S2's orbit no longer fits.
- **Speeds.** A plunge with periapsis 4.6e10 m (10 radii) reaches 1.46e7 m/s (4.9 % c); 2e10 m reaches 7.4 % c.
  - On rails this is plain Kepler arithmetic.
  - Off rails it relies on Krakensbane's moving frame (research 28 §1.3) at speeds no one has tried (probe C0.3).
  - Near-radial falls (eccentricity close to 1) are a known weak spot of orbit maths (probe C0.2).
- **Time warp:** `WarpLimits` scales with the radius (`KspMapper.cs:449-457`), so full warp is allowed above 1.84e9 m,
  and a plunge at 10 radii warps at 100 000×. Stock can step through a body at high warp; KSPCF's
  `TimeWarpBodyCollision` fixes that (research 09 §3.10).
- **Light and heat.** L = 0 gives the minimum flux (`KspMapper.cs:426-427`): no heating and a dark scene.
  - The scene's light and solar panels follow the first star up the main body's chain (`Stars/ActiveStar.cs:35-52`).
    That is the black hole; S2 is not in that chain.
  - Light from a companion is not built for any binary star (how-it-works, "Not in KSP yet"). The centre needs it in
    one narrow form: when a system's primary does not shine, its companion is the light (C4).
  - S2 gives a ship near the black hole between 0.46 % (S2 at apoapsis) and 123 % (at periapsis) of Kerbin's sunlight
    over its orbit (`SystemLight.RelativeToKerbin`, tested).
- **A child heavier than its parent.** The black hole orbits Kerbol at 4 million times Kerbol's mass. Its SOI is set
  explicitly and re-asserted, but `hillSphere` and any other stock code that reads both masses is UNVERIFIED (probe
  C0.1).
- The black-hole colour bug applies here too (step 4, `Pool/ScaledLooks.cs:400`).

**The look.**
- **Singularity:** `gravity` = (4.61e9 m / 30 km)² = 2.36e10 matches the body. Its lensing sphere is then
  720 km × √gravity = 1.1e11 m, which is 1.8e7 scaled units (`Sg/SingularityObject.cs:65-68`, above).
  - Seen across 4.6 px at the SOI edge, 23 px at 1e13 m and 228 px (12.7°) at 1e12 m; the horizon itself is 9.5 px at
    1e12 m. These take 720 km × √gravity as the sphere's radius; if it is the mesh's diameter, halve them
    (UNVERIFIED).
  - Memory as for any black hole (about 134 MB plus 185 MB at 2048, above).
  - Whether the scaled camera draws a sphere that large is research 28's open far-clip question (probe C0.7).
- **A disc.** Sagittarius A* is faint: a hot, thin flow, seen in radio, infrared and X-rays. So "realistic" is a barely
  visible glow, and "cool" is the bright ring of the photo look. Inner edge 3 horizon radii (1.4e10 m), outer 20
  (9.2e10 m), inside the lensing sphere, as Singularity's notes ask.
- **Without Singularity:** the black body plus a glowing ring made with the planet ring code (`Core/Surface/RingLook.cs`)
  and an unlit additive material. That the ring code accepts a star is UNVERIFIED.

**Reaching it.**
- The flying plan's "Star spots": 3.7e14 m with the layout centred at home, drives only. 57 KSP days at 1 c, 12 s of
  real time at 100 000×; at Blueshift's 30 c, about 2 days.
- Today's Jump (O3: unlimited range) arrives by today's rule: entry at 2e11 m, periapsis clamped to 10 star radii,
  4.6e10 m (`Core/Travel/TripPlanner.cs:287-292`, `TravelSettings.cs:54`). That is a plunge at 2.3 % c on entry and 4.9 %
  c at periapsis, then out on a hyperbola. Probe C0.8.
- If Cruise goes off (W7) and Jump becomes wormhole pairs (W3), a player without a drive mod has no route, unless one
  wormhole pair is guaranteed (C6).
- **Crowding near it.** The flying plan's first, home-centred curve put one light-year of real separation at about
  2.6e10 m sideways near the centre, so the centre could not be loaded with any star within about 4,800 ly of it. The
  flying plan now centres its curve on the player's region (its FD3 and FD15, 2026-12-08), with a linear scale of
  7.2e12 m/ly near the centre. The 5e13 m SOI then needs 1.25e14 m of separation, which the curve reaches at about 49 ly:
  a star within about 49 ly of the black hole cannot be loaded with it, and a flight from there uses the flying plan's
  hop (its F5). Farther stars fly in normally.

### Decisions (proposed)
8. **DS8. The centre is a fixed special system:** VBID `…/S0.0.0/2147483646` at galactocentric (0, 0, 0), fixed values
   (C1), named from the core's seeded name. No generated output changes.
9. **DS9. One Core resolver for special systems** (home and the centre) behind every VBID lookup, instead of a branch per
   call site.
10. **DS10. True mass,** scaled like every star (C2): GM / 113, radius from the horizon × 0.376.
11. **DS11. An SOI exception of 5e13 m for the centre**, with S2 as its companion. At real scale the only limit is the
    flying plan's FD20 (no overlap with another loaded star's SOI); the squeezed layout's 0.4 × spot rule is gone.
12. **DS12. Light from S2** when the primary does not shine (C4), as a narrow special case in `ActiveStar` and
    `StarLight`.
13. **DS13. The look:** Singularity at true size, with a dim disc in the eye look and a bright one in the photo look
    (C3). Without Singularity, the black body and a glowing ring.
14. **DS14. The map marks it as it marks home** (`GalaxyMap/GalaxyMapMode.cs:178`, `SetHomeStar`).

### Step 8: the central black hole
After step 4 here and the flying plan's step 2 (the root in the product, real positions, the SOI rule). Core and plugin
are built and tested in game (below).
- **Core:**
  - a `GalaxyObjects` resolver (`TryStar`, `Position`, `System`) for home and the centre;
  - `GalacticCentre`: the VBID, the position, and the system data (the black hole and S2);
  - mapping through `KspMapper.Map` with the SOI exception. No other system maps differently, so no
    `KspMapper.Version` bump.
- **Plugin:**
  - the lookup sites go through the resolver;
  - `BodyReskinner`'s ProxyStar clamp takes the exception;
  - the S2 light case;
  - the map marker, and the navigator and Travel tab entries;
  - step 4's Singularity and dark looks with the centre's values and its disc.
- **Probes first:**
  - **C0.1 Apply:** a group shows the centre. GM, radius, SOI 5e13 m re-asserted after a scene change, the
    `hillSphere` value, S2 on its orbit, no exceptions. Vessels at Kerbol and in the other group are unaffected.
  - **C0.2 Fall:** a probe at rest at 0.8 × the SOI, warped. Its orbit stays finite (no NaN), and it crashes at the
    body's radius at 100 000×, with and without KSPCF.
  - **C0.3 Speed:** a crewed vessel off rails at 1e5, 1e6 and 1.5e7 m/s relative to the black hole (teleported onto a
    plunge orbit). Parts stay attached, the orbit readout is steady, and a save and reload at periapsis keep the orbit.
  - **C0.4 Plunge:** from rest at 4.5e13 m, a 15 km/s sideways node gives a periapsis of about 10 radii (4.6e10 m); the
    map draws it; warp through periapsis.
  - **C0.5 Offline:** the centre's sky built on the bench (star query time and count against 40 000, far-bake time, a
    preview image), and home's sky toward the centre (no core visible).
  - **C0.6 Light:** S2 as the light source: panel output and light direction at S2's periapsis and apoapsis.
  - **C0.7 Singularity** at gravity 2.36e10 with the disc: screenshots at 1e13 m and 1e12 m, frame time, the lensing
    sphere not clipped.
  - **C0.8 Jump:** a Jump to the centre with today's arrival rule: the plunge, its readouts, and leaving the SOI later
    by warp.
- **Test:** `dsstep8.py`, with the probes as cases. Core tests for the centre's values and the resolver, and that the
  golden check and every other system's mapping are unchanged.

**Built (Core, 2026-12-08, branch `central-black-hole`).** No plugin changes yet; the in-game part waits for the flying
plan's step 2.
- `Core/Systems/GalacticCentre.cs`: the VBID `G<seed>/S0.0.0/2147483646` at galactocentric (0, 0, 0); the name
  "<core> A*"; the black hole (4.15e6 M☉, horizon 1.2256e10 m, no light); S2 on its real orbit (16.046 years,
  eccentricity 0.884649, argument of periapsis 66.25°, a = 1 022 AU from Kepler's law with both masses, periapsis 118 AU,
  in the black hole's equatorial plane, at periapsis at epoch 0); S2 itself from the stellar model (14 M☉, 6.6 Myr:
  17 160 L☉, 4.50 R☉, 31 100 K); `Pool(...)`: pool limits with its 5e13 m SOI.
- `Core/Systems/GalaxyObjects.cs`, the resolver (DS9): `KindOf` (generated, home, centre, unknown), `TryStar`,
  `TryPosition`, `TrySystem`, `PoolFor`; star indices from `GalacticCentre.StarIndex` up are reserved.
- `Core/Ksp/SystemLight.cs`: the body that lights a system (the primary, or the companion when the primary gives no
  light) and its light relative to Kerbin's sunlight (DS12, data for `ActiveStar`/`StarLight`).
- Lists: `SectorStars.ForCentre` is a one-row source beside the sectors; `StarListSnapshot` lists it (name, VBID and
  `#index` search; shown only without a class filter), and its sub-line reads "Black hole · <mass> Msun". The star
  detail shows the "Black hole" badge and leaves out "Formed as".
- **Mapped with the stock profile:** GM 4.874e24 m³/s² (about 4.16 million Kerbols); radius 4.608e9 m; SOI 5e13 m;
  S2 at a = 1.390e13 m (periapsis 1.604e12 m, apoapsis 2.620e13 m), period 1.475e8 s (16.0 Kerbin years), its own SOI
  9.0e10 m, 2 390 km/s at periapsis; no mapping issues. With the usual 4e12 m SOI S2 is dropped. S2's light at the black
  hole: 123 % of Kerbin's sunlight with S2 at periapsis, 0.46 % at apoapsis.
- **Tests:** `GalacticCentreTests`, 14 (address and collisions, resolver, hand-computed black hole and S2, mapping, light,
  lists, search, detail). Core 790 pass; the golden check unchanged under .NET and Mono; `GoldenCheck --validate` 0
  problems over 100 000 systems.
- **Plugin call sites to switch to `GalaxyObjects` (step 8, plugin):**
  - star lookups by `GenerateStar` after a `StarCount` check or a `HomeSystem.IsHome` branch:
    `UI/DetailPane.cs:203`, `UI/GalaxyContext.cs:208`, `UI/Panels/SystemPanel.cs:300`, `UI/Panels/TravelPanel.cs:321,
    706, 708`, `TrackingStation/TrackingSource.cs:95`, `GalaxyMap/GalaxyMapMode.cs:614, 741, 783, 892, 982, 1770, 1775`,
    `GalaxyMap/MapWorker.cs:202`, `Rendering/SkyRenderer.cs:268, 562`, `Swap/TripCheck.cs:315`, `Swap/TestSystems.cs:103`;
    in Core, `Browse/FavoritesView.cs:201` and `Map/MapConstellationLines.cs:90`;
  - mapping with the centre's SOI: `Swap/TestSystems.cs:44, 45, 104` and `UI/GalaxyContext.cs:62` (`new KspMapper(...,
    GalaxyObjects.PoolFor(id, ...))`), `Swap/TripCheck.cs:257, 270`, and the ProxyStar SOI in `Pool/PoolInjector.cs:265,
    610` and `Pool/BodyReskinner.cs` (the clamp);
  - lists: pass `SectorStars.ForCentre` with the sectors in `UI/GalaxyContext.cs` and `UI/Panels/GalaxyPanel.cs` (not to
    `TravelPicks`, whose nearest-star search expects generated sectors).

**Built (plugin, 2026-12-09, branch `central-bh-plugin`, from main with `central-black-hole` merged).**
- **Lookups:** every site listed above goes through `GalaxyObjects`. New in Core: `PositionOf` (any VBID; unknown ones
  fall back to `GenerateStar`), `SphereOfInfluenceM` (5e13 m for the centre, Kerbol's for home, the usual cap for the
  rest), `CatalogName`, `KindText` ("Supermassive black hole"). `MapConstellationLines` and the galaxy map's star
  positions use `PositionOf`; `GalaxyContext.MapperFor(id)` maps the centre with its own pool limits.
- **The SOI exception:** `PoolLayout.ProxySphereOfInfluenceFor(star)` (from `GalaxyObjects.PoolFor`) at both ProxyStar
  sites in `PoolInjector`, in `BodyReskinner.ApplySoi`'s clamp, `TripCheck` and `TravelProbe`.
- **FD20:** `Swap/SoiGate.cs` lists the shown stars with their own SOIs (`ShownStar.Of` takes `SphereOfInfluenceM`) and
  asks `SoiSafety.Conflicts`; `SystemLoader.WhyNotNow` refuses a load that would overlap. At real scale it fires only if
  a star sits within about 5.4e13 m of the centre.
- **Light (DS12):** `ActiveStar.LightOf`: a pool star that gives no light hands the light to the companion that does
  (`SystemLight.Source` over its group's star slots): S2 for the centre, and any generated black hole with a shining
  companion. Scene light, luminosity, `FlightIntegrator.sunBody`, panel tracking and the map light follow it;
  `LightFor` keeps stock's `GetBodyReferencing` from throwing when the light star is outside the main body's chain.
- **Galaxy map** (`GalaxyMapMode.Centre.cs`): the centre is marked at every width, named from 30 to 25 000 ly across,
  picked within 7 px ahead of the core's stars, described ("Black hole", "supermassive black hole"), flown into and
  loaded like any system.
- **Navigator:** the Galaxy tab lists it in sector 0.0.0 and in any search, and jumps to its VBID; the Travel tab's
  destination line reads "Supermassive black hole, <distance> from where you are"; the Tracking Station lists it.
  Masses from 10 000 M☉ show without decimals ("4,150,000 Msun").
- **Looks:** Singularity with the centre's disc: `AccretionDiscTexture.CentreEye` (9 000 K, 3–20 horizon radii, dim)
  and `CentrePhoto` (5 200 K, bright), picked by `PG_SKY { photoLook }` until step 1 brings the looks. Without
  Singularity, `Pool/CentreDisc.cs` draws the eye or photo ring beside the black body (an additive annulus, 3–20 radii),
  hidden while Singularity draws.
- **The flare (owner, 2026-12-09: "sunflare not affected here"):** `Compat/BlackHoleFlare.cs`, after stock's
  `SunFlare.LateUpdate`. Stock hides the flare in map view only behind bodies of scaled size 1–3 (never a star-sized
  body) and outside it behind colliders (at most the horizon); Singularity leaves the flare alone. So the light star's
  flare was drawn on the shadow. Now, for a shown black hole between the eye and the light star: with Singularity's
  lensing, the flare moves to the star's primary lensed image (point lens) and brightens with its magnification, capped
  at 3, both faded out at the edge of the sphere Singularity lenses in; the flare fades across the shadow's edge (2.6 R
  with lensing, R without). Flight, map view and the Tracking Station alike. The scene light is unchanged.
- **Dev:** `Dev/CentreProbe.cs`: `GET /centre`, `POST /centre/soi-gate`, `/centre/look`, `/centre/navigator`,
  `/centre/flare`, `/centre/behind`, `/centre/ui`; the probe's teleport takes `shape: state`.
- **Tests:** `CentreLookupTests` (7): every resolver path with the centre; generated stars and home unchanged;
  favourites list the centre and S2; the SOI check knows the centre's sphere; S2 is the light; the disc looks; and a
  source scan that no lookup bypasses the resolver. Core 847 pass; the golden check unchanged.

**In game (2026-12-09, Looks-Singularity with Singularity 0.994, save `pgcentre`, a fresh copy of `pgtravel`; the centre
"Saimo A*" of seed 92678FBC1719A9CB):** `dsstep8.py setup flare c01 nav c07 c06 c03 c04 c02 c08`: 72 checks pass, 2
fail (C0.7's far clip, below); 0 exceptions and 0 NaN lines in the session's log. Results and pictures:
`test-output/deepsky/step8-2026-12-09/run2/` (`dsstep8.json`, `shots/`, `KSP.log`).
- **C0.1 Apply:** pass. GM 4.8741e24 m³/s², radius 4.6084e9 m, SOI 5e13 m and `hillSphere` 5e13 m, the same after the
  Space Center and back; S2 around the hole with a = 1.3902e13 m, e = 0.884649, period 1.4752e8 s, where its orbit says;
  the light body S2; FD20 lets it load; 21 vessels outside group 0 unchanged.
- **C0.2 Fall:** pass. A probe at rest at 4e13 m (e = 0.99999995) stays finite at 100 000×; from 2e4 s before impact at
  100 000×, stock drops the warp and unpacks the probe, which crashes "through terrain" 310 km under the radius (one
  physics step at 4.60e7 m/s, 15.3 % of c). KSPCF is not installed: that variant has not run.
- **C0.3 Speed:** pass. The crewed traveller (70 parts) off rails at 1.0005e5, 9.9997e5 and 1.4997e7 m/s (5 % of c): no
  part lost, the orbit steady (at 5 % of c the semi-major axis drifts 6e-7 of itself per second off rails, from the
  integrator near periapsis), and F5/F9 keeps the orbit within that drift (7e-6 over the ~20 s between readings).
- **C0.4 Plunge:** pass. A 15 km/s prograde node at 4.5e13 m gives a periapsis of 4.817e10 m (10.5 radii; by hand
  4.82e10); the post-burn orbit warped at 10 000× through periapsis (nearest sample 13.9 radii, up to 1.23e7 m/s) keeps
  its elements to 2e-10.
- **C0.5 Offline** (`GoldenCheck --bench-centre`, `test-output/deepsky/step8-2026-12-09/bench/`): at the centre the near
  tier tests 287 488 stars in 729 sectors and is capped at 40 000 (faintest kept magnitude 6.17), 523 ms; the far tier
  bakes 3.97 million points in 1.38 s (home: 2 799 stars, 25 ms; 0.71 s). The centre's sky is about 2.5 times as bright
  as home's (median 0.131 against 0.052), with 437 stars brighter than magnitude 0 and 56 brighter than −2. From home,
  the centre is a dust lane: 4 near-tier stars within 5°, far-tier mean 0.170 there. Pictures: `centre-sky-galactic.png`,
  `centre-sky-far-only.png`, `home-sky-galactic.png`, `home-toward-centre-60x30.png`.
- **C0.6 Light:** pass. 2e11 m from the hole with S2 at periapsis: S2 is `Sun.sun`, `sunBody` and the luminosity star
  (5.43e28 W); flux 1 455 W/m² against L / 4πd² = 1 453 (107 % of Kerbin's), the scene light 0.000° off S2, two panels
  5.18 EC/s. At apoapsis: 6.22 W/m² (0.46 %), 0.024 EC/s, the light at its 0.3 floor. The map light is S2 too.
- **C0.7 Singularity:** gravity 2.3597e10, one object and one sphere, the eye and photo discs; frame time 5.3–6.7 ms
  mean, under 8.7 ms p95. **Fail at 1e13 m:** the camera is 1.667e9 scaled units from the hole and stock's scaled camera
  clips at 1e9 (6e12 m), so nothing of the hole is drawn there, only the map marker (the disc would be about 9 px). At
  1e12 m it draws. Pictures: `c07-eye-1e12.png`, `c07-photo-1e12.png`, `c07-*-1e13.png`.
- **C0.8 Jump:** pass. Arrived at 1.9995e11 m on a near-parabolic path (e = 1.0000002) at 6.98e6 m/s (2.33 % of c),
  periapsis 4.6084e10 m = 10.00 radii; the capture node asks 4.26e6 m/s. Skipped to 1e6 s before the SOI edge and warped
  across: out at 5.04e13 m, around the root, finite.
- **Navigator and map:** the centre is row 28 470 of 28 470 in sector 0.0.0 ("Saimo A*", "Black hole · 4,150,000
  Msun"), found by name from sector 420.0.-2, reached by its VBID; the Travel tab reads "Supermassive black hole, 26,900
  ly from where you are"; the galaxy map marks it at 2 000 and 200 000 ly across and a click on the marker selects it;
  the Tracking Station lists it.
- **Flare:** S2 placed behind the hole, 2e11 m away (shadow 3.43°, Einstein radius 12.0°), at 0 to 8 shadow radii, in the
  Tracking Station and in flight. Before (stock): the flare on the shadow (`flare-map-1x-before.png`, the owner's view).
  After: the flare at the lensed image, 12.0° out with S2 straight behind, 13.9° with S2 at the shadow's edge, 28.1° with
  S2 27.5° out (lensing faded to 0.14 near the sphere's edge), brightness ×3 (cap), ×2.3, ×1.0
  (`flare-map-*-after.png`, `flare-flight-*-after.png`). S2's disk is 0.015° across from there, so the bright spot is all
  flare: Singularity draws no lensed image of it to compare with.
- **Without Singularity** (Fly-3, `setup c01 nosing`, 16 pass, 0 fail, 0 exceptions): C0.1 as above; the eye and photo
  rings drawn (`Legacy Shaders/Particles/Additive`) beside the black body (`nosing-*-3e11.png`, `-1e12.png`). The flare
  with S2 behind the black body (radius 1.32° from 2e11 m): brightness 1.82 → 0 at 0° and 1.03°, 0.92 at the edge,
  unchanged outside (`nosing-map-*-before.png`, `-after.png`).
- **Regressions with this build** (Looks-Singularity, fresh save copies): `dsstep4.py setup look live flight disc` 32
  pass, 1 fail (its check looked for `disc.png`; the disc is `disc-v2.png` since B-5: fixed in the script);
  `p4step2.py trips` 75 pass; `fly2.py setup scenes trips` 88 pass. 0 exceptions and 0 NaN lines in the whole session.
- **C5, the nuclear star cluster: recommended not now.** The generated stars alone already make the centre's sky the
  richest in the galaxy (`bench/centre-sky-galactic.png`: a dense even field, a dust lane, about 2.5 times home's
  brightness), but they are not a cluster: within 15 ly of the centre there are 1 474 generated stars (584 M☉) against
  about ten million real ones (about 2.5e7 M☉), and the near tier is already at its 40 000 cap there. A real cluster
  would put thousands of stars brighter than Venus in that sky. If wanted, build it after step 1 as a sky-only layer: a
  diffuse far-tier glow centred on the hole plus a few thousand display-only bright points outside the near tier's cap,
  not destinations.
- **Open, from these runs:**
  - C0.7: at 1e13 m the hole is past the scaled camera's far clip (stock's 1e9 scaled units). Either raise the far clip
    while an attached black hole lies beyond it, or accept it (the shadow is 1 px and the disc about 9 px there).
  - The galaxy map's name label for the centre is faint over the core's dense stars at 2 000 ly across.
  - The Jump's capture node at the centre asks 4.26e6 m/s: today's arrival rule puts the ship on a near-parabolic
    pass, so it plunges and leaves unless the player brings that much. Expected for this mass (C2); a capture help or a
    bound arrival is a question for the drives.

### Owner questions (central black hole)
Owner (2026-12-08): all accepted as recommended.

| # | Question | Recommendation |
|---|---|---|
| C1 | Mass: fixed (Sagittarius A*, 4.15e6 M☉) or seeded per galaxy? | Fixed. One set of numbers to test; the name is already seeded. |
| C2 | KSP mass: true (scaled like every star) or a lighter "gameplay" mass? | True. With the 5e13 m SOI the outer region is gentle, a rocket can set up a plunge orbit with 6–13 km/s, and close passes reach several per cent of light speed. If probe C0.3 fails, a lighter mass is the fallback. |
| C3 | An accretion disc on the centre (an exception to Q3)? | Yes: dim in the eye look, bright in the photo look. The real one is faint but not empty. |
| C4 | S2: one star on the real S2's orbit, lighting the system? | Yes. Without it the system is dark and empty. |
| C5 | The nuclear star cluster (millions of stars within about 15 ly of the real centre) in the centre's sky? | Decide after probe C0.5's image of the sky from the generated stars alone. If added, it is drawn in the sky only and its stars are not destinations. **After C0.5 (2026-12-09): not now** (see step 8's "In game"): the generated stars already give the centre a rich sky, the near tier is at its cap there, and a real cluster needs its own sky layer, best built after step 1's looks. |
| C6 | A guaranteed wormhole pair to the centre (an exception to W2)? | Yes, when wormholes are built: the other mouth in a system 10–40 ly from home, within rocket reach. Until then Jump and drives reach it. |
| C7 | Anything else orbiting it (planets, gas clouds)? | Nothing: that is realistic, and there is nothing to land on. Playable nebulae and the like come later. |

### Risks
- **Off-rails physics at several per cent of light speed, and near-radial orbits,** have never been tried (C0.2,
  C0.3). Fallback: C2's lighter mass, or a minimum periapsis the mod enforces.
- **The SOI exception needs the real-scale root** (the flying plan's step 2). With today's 1e13 m ProxyStar distance the
  plugin caps every star's SOI at 4e12 m, where no rocket can avoid the horizon and S2 does not fit (tested in Core:
  with the usual pool limits S2 is dropped).
- ~~Log-tail crowding~~: gone at real scale (the nearest star is 1.29 ly away; flying plan step 1).
- **Singularity's lensing sphere** at 1.8e7 scaled units, against the scaled camera's far clip (research 28's unknown 2).
- **A lookup site missed:** a panel would show the centre as an unknown star. The resolver, and a Core test that covers
  every lookup, prevent it.
- **The sky build at the centre:** 18 times the stars of home's resolve sphere (C0.5).

## Shared with the flying plan
The flying plan (`docs/flying-plan.md`) owns travel. Checked against it (2026-12-08), it proposes, as owner questions
W1–W7 with no step yet:
- **W1:** a wormhole mouth is a body in a new slot role, one per group (a slot layout bump, v4), so Singularity can draw
  it by name and it has an SOI to fly into. Step 6 here attaches to that body the way step 4 attaches to a black-hole
  star, instead of a host object under `ScaledSpace`.
- **W2–W5:** seeded and rare (about 1 system in 20), fixed two-way pairs, used by flying in and confirming; the cost is
  time and the Δv to reach it. The far mouth is usually in a system that is not loaded, hence the destination's sky on
  the near mouth.
- **W6:** anomalies are one-way rifts, or none in v1.

This plan supplies only the look: the Singularity mouth with the destination's sky, the non-Singularity glow, and the
extra sky bake for the destination.

Black-hole systems are ordinary destinations for the flying plan; nothing here changes how a ship reaches one. The
flying plan moves loaded stars to fixed spots: the sky does not care where (it is built from the system's galaxy
position), but Singularity's sky copy must be re-captured after a load (step 4 does this). Its FD10 (every system
turned by home's frame, owner question F3) and FD11 (loaded stars drawn where they are) change `SkyFrame` and
`SkyRenderer`; the flying plan recommends building them on this branch so one branch owns the renderer.

## Order, worktrees and the one KSP
- **Branch:** `deep-sky`, from main once P4 is merged (or from `sky-nebulae-off`, which it builds on). Its files:
  `Rendering/`, `Core/Sky/`, `Core/DeepSky/`, `Core/Map/`, `GalaxyMap/`, `Compat/Singularity*`, `Pool/ScaledLooks.cs`
  (black-hole colour only), `unity/PGShaders`, the shader bundles, `tools/ProceduralGalaxies.GoldenCheck`.
- **Overlap with the flying work:** the navigator and Travel tab (step 3's labels), `SkyRenderer` (step 6's destination
  sky), and the shader bundles. Bundles are binary: only one branch rebuilds them at a time, and a merge rebuilds them.
- **Offline (no KSP):** step 1, most of step 2 (Core and bench images), step 3's Core, step 5's Core bake and CPU
  reference images, D0.5. These can run while KSP is busy with travel tests.
- **Needs KSP:** step 0 (D0.1–D0.4, D0.6), the in-game halves of steps 1–3, steps 4–7. One instance at a time, shared
  with the travel work: book a slot, never build or deploy while it runs, and the Looks-Singularity install is a
  separate copy, so switching installs needs KSP closed.
- **Suggested order:** 0 → 1 → 2 → 3 (the sky and places, mostly offline) → 4 (black holes) → 5 (map) → 6 (after the
  flying plan's wormhole step) → 8 (the central black hole, after 4 and the flying plan's step 2; C0.5 can run offline
  at any time) → 7.

## Not in this plan
- Nebulae as gameplay (science, resources, hazards) and anything you fly through in KSP space.
- Pulsar beams (invisible in visible light), gravitational effects beyond stock gravity (tides, time dilation),
  lensing of local-space objects.
- Other galaxies in the sky, galactic rotation over time, an animated galaxy.
- 3D nebulae in the galaxy map (Q8), and redrawing the resolved stars' look.

## For the other docs, once this is accepted
- `docs/how-it-works.md`: the sky paragraph (eye look, 3D nebulae, membership, black holes with and without
  Singularity, the volumetric map); "Not built" gains this plan's steps.
- `docs/HANDOFF.md`: a "Deep sky" row in the phase table, the Looks-Singularity install, and the owner questions above.
- `docs/flying-plan.md`: a pointer to "Shared with the flying plan" for the wormhole look.
- `docs/p5-plan.md`: under the sky settings, that `nebulae` now switches the 3D layer and `look` exists.
