# Ground texture and shading plan

A design plan for how generated ground looks between a few metres and the hand-over to scaled space. Written
2026-12-06 on `p5-plan` (71fecc3), from the owner's review of terrain version 4 on the unmerged `landforms-preview`
branch (a206959). No production code. The experiment behind the numbers is `tools/research/LodPreview`.

The owner, looking at a mesa field from about 2-20 km up: "textures look... weird. We have quality up close, fine but
looking there from far away... It looks like it is some shitty planet texture pack. ... Shall we build a plan to build
a fresh texture system perhaps?"

Tags: [code] read in our code or the stock decompile (`acs/`); [measured] from the experiment or an earlier in-game
run; [derived] arithmetic on those; UNVERIFIED where neither.

**Owner decisions (2026-12-06): "go with recs".** All eight open questions in §7 take the recommended answer:
shading first and geometry only if tests still show teeth; build the ground map for N = 1024 and set the default
after step 3's measurements; one background worker steady, up to three at a cold start; generated textures first, CC0
cliffs decided after step 4; steps 1-6 apply to every stored and pinned surface, only step 7 is version-gated; both
true and plausible detail, the shader's share subtle and tied to materials; crisp strata from a bed table; Terrain
Detail is the only switch. Steps 0 and 1 are built on top of the `landforms-preview` branch, so mesas, rifts and vent
fields exist in game; both go into `p5-plan` together once the owner approves the landforms' look.

## Summary

### What is wrong
1. **PQS samples height, colour and normal once per vertex, and vertices are 6-17 screen pixels apart.** Stock picks
   the subdivision level from the distance to the active vessel, so vertex spacing is 0.7-1.4 % of that distance
   (terrain detail High), while a pixel at 1080p is about 0.1 % of the distance to the camera [code, derived].
   Everything the ground shows between those two scales has to come from the shader, and today the shader fades its
   detail out by 9 km.
2. **The saw-teeth are mostly colour and shading, not geometry.** On the test planet (PG 420.0.0-6 b, 660 km, max
   level 10) vertices are 72 m apart within 8 km of the vessel and 145-580 m from 8 to 63 km. The mesa colour edges
   (caprock border, wall beds) are 18-24 m wide and the cliff risers about 105 m [measured]. Point-sampled at the
   vertices, colour is off by up to 52-61 of 255 at levels 9-7, against 20-21 when band-limited [measured]. In a render
   from the in-game camera place, today's geometry with colour and normal taken per pixel looks almost the same as the
   reference (`sheet-oblique.png` panel 4 against 6). Geometry aliasing is real (heights off by up to 40-72 m at levels
   8-7), but it shows much less.
3. **The flat patches with hard borders are per-vertex colour from hard thresholds.** The caprock colour switches on
   in the top 4 % of the cliff (about 20 m) and the beds are hash-picked colours with hard boundaries [code]. The ground
   textures follow the vertex height band, not the geology, so the dark caprock and the pale plain get the same
   family wherever their heights match [code].
4. **Between 100 m and 10 km there is nothing to see.** The shader fades every detail layer, the 250 m-2 km mottle
   included, to neutral between 2.5 and 9 km [code]. Beyond that the ground is vertex colour times Lambert on vertex
   normals. The cliff texture needs a slope input that the coarse levels lose: 3.8 % of the mesa patch is steep in the
   field, 1.8 % at level 10, 0.09 % at level 9 and nothing from level 8 [measured]. And the plains themselves are smooth
   at those scales in the generator (a rift floor shows the same in all six renders, `rift/sheet-oblique.png`).

### What to build
A **ground map**: colour, normal and material weights baked from `TerrainField` on a worker into a clipmap around the
active vessel (8 m texels near it, doubling per level out to about 2 km texels), sampled per pixel by the ground
shader. It is band-limited by construction (texels and their levels are the filter), costs nothing in PQS quad builds,
and gives the shader the true terrain, filtered, at 2-4 pixels per texel instead of point-sampled at 6-17 pixels per
vertex. On top of it: materials chosen per pixel from its weights (rock, caprock, sand, wash, frost) with height
blending; cliffs and strata from the material weights and a per-body bed table; B5's fixed-size detail kept, with the
large-scale layers no longer faded; far away, the scaled-space maps (built box-filtered) so the PQS fades into the
same colours. Geometry band-limiting per level comes last and only if tests still show geometric teeth.

### Pictures to look at
- `/tmp/claude-1000/s/710894806420/scratchpad/textureplan/mesa/oblique-point.png`: today's pipeline, simulated from
  the in-game camera place (compare the owner's screenshot); `.../mesa/oblique-ref.png`: the same field per pixel.
- `/tmp/claude-1000/s/710894806420/scratchpad/textureplan/mesa/sheet-oblique.png`: 1 today, 2 band-limited vertices,
  3 band-limited + ground map, 4 today's geometry + ground map, 5 band-limited + exact colour per pixel, 6 reference.
- `/tmp/claude-1000/s/710894806420/scratchpad/textureplan/mesa/sheet-attribution-L8.png`: top-down at level 8; the
  teeth go with the colour (panels 1, 2), not with the heights (3).
- `/tmp/claude-1000/s/710894806420/scratchpad/textureplan/mesa/topdown-L9-point.png` and `topdown-L9-band.png`.

---

## 1. Root causes, from code and numbers

### 1.1 The scales involved
**Levels and spacing [code, derived].** A slot's `maxLevel` is its template's plus round(log2(R / R_template))
(`Pool/BodyReskinner.cs` `LevelShiftFor`); solid planets clone Duna (level 9 at 320 km). A quad has 14 segments, so
the mean vertex spacing at level L is πR / (28 · 2^L); at a cube-face centre it is 1.27 × that, near a face corner
about 0.64 ×. For PG 420.0.0-6 b (R 660.2 km, desert, 13.7 kPa, max level 10):

| Level | Mean spacing | Quad edge | Shown (vessel landed), distance from it | Under a vessel flying at |
|---|---|---|---|---|
| 10 | 72 m | 1.0 km | 0-7.9 km | below 10.3 km |
| 9 | 145 m | 2.0 km | 7.9-16 km | 10.3-21 km |
| 8 | 289 m | 4.1 km | 16-32 km | 21-41 km |
| 7 | 579 m | 8.1 km | 32-63 km | 41-83 km |
| 6 | 1157 m | 16 km | 63-127 km | 83-165 km |

(Distances to the quad centre; where the vessel sits in its quad moves the borders by up to about 0.9 quad edges.)

**Which level is drawn [code].** A quad at level L subdivides while `1.3 · D + h < R · minDetailDistance / 2^L`, where
D is the arc distance from the **active vessel** to the quad centre and h the vessel's height above the ground
(`acs/PQ.cs:397-398, 555-590`, `acs/PQS.cs:1137`). `minDetailDistance` is 8 on terrain detail High (4 Low, 6 Default,
`acs/PQSCache.cs:620-669`; m1-results confirmed 8 for Duna). The prefab's `subdivisionThreshold` multiplies this and
is 1 (its `Reset` default, `acs/PQS.cs:649`; measured 1 on every slot in step 0). So the level shown is
ceil(log2(8R / (1.3D + h))), clamped to 2 and `maxLevel`, and the spacing is 0.7-1.4 % of 1.3D + h. The camera does
not enter the rule; it only feeds visibility and fades (`acs/PQS.cs:2504-2549`).

**Pixels [derived].** At 1080p with a 60° vertical field of view a pixel covers distance / 935. A vessel 15 km up with
the camera on it sees level 9 (145 m) under it at 16 m per pixel: 9 pixels per vertex spacing. Ahead of the vessel
1.3D + h grows faster than the camera distance, so the ratio runs from about 6 to 17. The in-game test camera (20 km
from a landed rover, 35° down, 720 rows) sees level 8-10 ground at 18-31 m per pixel [measured in the tool].

**Feature sizes on the mesa field [measured].** Field "mesas 336 m tall, 3 terraces, features about 11 km";
`MesaHeightM` 289 m, so the cliff band is max(450, 1.6 · 1.25 · H) · 1.1 = 739 m and the mean bed 48 m tall
(`TerrainLandforms.cs:922, 936` on a206959). Along the rows of an 18.5 km patch at 9 m: steep zones (slope over 0.5)
are 79 m wide at the 10th percentile, 105 m median; colour edges (luminance change over 0.08) 18 m at the 10th
percentile, 24 m median. So at max level a riser spans 1.1-1.8 vertex spacings and a colour edge a quarter of one; at
level 8 a riser is a third of a spacing and a colour edge a twelfth.

**What already band-limits [code].** `SurfaceGenerator` drops noise octaves finer than 400 m, "about 4 × the max-level
vertex spacing" (`SurfaceGenerator.cs:42, 148-149` on p5-plan), and craters start at 300 m radius (`:54`). That
protects the max level and the colliders. Nothing band-limits per level, and landform shapes and colours (mesa
risers, caps, beds, rift scarps, vent troughs) do not follow the 400 m rule.

### 1.2 (1) Saw-teeth along cliffs and terrace edges
The owner's hypothesis holds in part.
- **Confirmed [code]:** `PGTerrainMod` evaluates the field once per vertex and writes height and colour
  (`Pool/PGTerrainMod.cs:46-66`); PQS draws them linearly across triangles and lights them with normals summed from
  the quad's face normals (`acs/PQS.cs:3521-3595`). Nothing filters per level, and cliffs are narrower than the coarse
  spacing.
- **Refined [measured]:** the teeth that read from 2-20 km come mostly from colour and normals sampled at vertices:
  - Top-down at level 8 (`sheet-attribution-L8.png`): band-limited heights with point colours (panel 2) still show
    the staircase; point heights with band-limited colours (panel 3) mostly do not.
  - From the in-game camera place (`sheet-oblique.png`): today's geometry with colour and normal from a ground map
    (panel 4) is close to the reference (panel 6) and to band-limited geometry with the same map (panel 3).
  - From 2.5 km up looking at the horizon (`sheet-oblique-low.png`) the same holds; silhouettes of far cliffs differ
    by a pixel or two.
- **Errors against the band-limited ideal** (the field blurred by a Gaussian of half a spacing; mesa patch):

  | Level (spacing) | Height max, point / band | Colour rms, point / band | Colour max, point / band |
  |---|---|---|---|
  | 10 (72 m) | 16 / 9 m | 2.7 / 1.6 | 41 / 20 of 255 |
  | 9 (145 m) | 25 / 19 m | 4.5 / 2.1 | 52 / 21 |
  | 8 (289 m) | 40 / 28 m | 6.4 / 2.8 | 54 / 20 |
  | 7 (579 m) | 72 / 49 m | 8.5 / 3.8 | 61 / 21 |

  Band-limited vertices still miss the ideal (a triangle mesh cannot draw the blurred surface), but their colour error
  is a third of today's and does not grow with the spacing.
- **Popping [derived]:** when a quad splits, aliased values jump to a different alias. Band-limited data changes only
  in the band between two levels; data from a ground map does not change at all.

### 1.3 (2) Large flat patches with hard, jagged borders
- **Per-vertex colour with hard thresholds [code, a206959]:**
  - caprock: `cap = g · Smooth01((cliff − 0.96) · 25)` (`TerrainLandforms.cs:383`), the top 4 % of the cliff, about
    20 m across, painting the whole plateau at 0.52 × brightness (`:778-779`);
  - walls: `Bed(m)` picks one of three rocks per bed by hash, with hard boundaries every 10-87 m of height
    (`:832-847`), weighted by `riser = 4s(1 − s)` (`:452`);
  - the plain at 0.5 × the mesa weight (`:774`).

  Sampled at 145-580 m, each border becomes a chain of triangles: the dark-and-pale jigsaw of the screenshots.
- **The big flat patches are the plateaus themselves:** one dark colour over kilometres (`MesaCap` near 1), and
  nothing in the shader varies it at that scale beyond 9 km (1.4).
- **Families by height band, not by geology [code]:** the shader picks low, mid and high families from vertex alpha
  (the normalised height, `TerrainField.cs:226, 284`; `PGTerrainPQS.shader:290-296`) and the steep family from
  `uv2.y`. Caprock, talus, plain and wall get whatever family their height falls in.

### 1.4 (3) No believable detail between 100 m and 10 km
- **Detail fades out [code]:** `detail = 1 − saturate((dist − 2500) / 6500)` (`PGTerrainPQS.shader:273`) scales both
  the fine families and all three large-scale layers (`:319-320`). From 9 km on, the albedo is `IN.color.rgb` alone,
  so the ground shows exactly the vertex data.
- **The steep texture vanishes at distance [code, measured]:** the steep weight comes from `uv2.y` (1 − dot(up, normal)
  per vertex, written by stock `PQSMod_UVPlanetRelativePosition`), with smoothstep 0.12-0.3 (`:294`). On the mesa
  patch the share over 0.12 is 3.77 % in the field, 1.78 % at level 10, 0.09 % at 9, 0.02 % at 8, 0 at 7; over 0.3 it
  is 0.31 % in the field and 0 at every level. So "rock against dust" is gone beyond about 8 km from the vessel, and
  even at max level the full cliff texture never shows.
- **Vertex colour has nothing finer than the spacing:** at 145-580 m per vertex, beds, washes and talus tone vanish or
  alias.
- **The generator has little there either [measured]:** a rift floor (`rift/sheet-oblique.png`) looks the same in all
  six renders: washes and 2.5 km hummocks only. Mesa plains carry 1.5 km hummocks at 4 % of the height (13 m here).
  Fixing the pipeline reveals what the field has; plains will still need content (step 7).
- **Scaled maps are point-sampled [code]:** `SurfaceTextures.Build` takes one `field.Sample` per texel (2.0 km at 2048,
  1.0 km at 4096 on this planet), so the scaled view aliases the same features one scale up.

### 1.5 Why it looks fine up close
Below about 400 m the camera is within the max-level region (72 m vertices), the families at 2 m and 5.4 m and the
macro layers at 256 m, 683 m and 2 km are at full strength, and the rocks and pebbles fill the foreground. The vertex
colour is still a 72 m blur there, but the textures carry the eye.

---

## 2. Constraints any design must live with

### 2.1 PQS [code, from the decompile unless marked]
- **One height per vertex per quad, a pure function of direction.** `GetSurfaceHeight` runs the height callbacks with
  no quad (`vbData.Reset()` clears `buildQuad`, `acs/PQS.cs:131-133, 7361-7367`) for landed placement, the vessel's
  height and child-quad centres (`acs/PQS.cs:2503`, `acs/PQ.cs:389, 1026`). Colliders exist only at max level
  (`PQSMod_QuadMeshColliders.cs:19-24`) and use the quad mesh.
- **The level is known while building:** `vbData.buildQuad` is set before the vertex loop (`acs/PQS.cs:4949-4963`), so
  `OnVertexBuildHeight` and `OnVertexBuild` can read `buildQuad.subdivision`. Research 15 §3 advised our mod never to
  read it; for heights that still holds (they must stay pure), but reading it for colour is safe (colour never runs
  in `GetSurfaceHeight`).
- **Seams:** neighbours differ by at most one level (subdivide and collapse refuse otherwise, `acs/PQ.cs:900-943,
  1405-1444`). On an edge with a coarser neighbour the fine quad swaps in one of 17 cached index buffers that skip its
  odd edge vertices (`acs/PQ.cs:427-440, 2338-2398`; `acs/PQS.cs:3250-3430`). Nothing is moved, there are no skirts;
  the seam closes only because the fine quad's even edge vertices equal the coarse quad's vertices.
- **No rebuild on neighbour change:** heights are computed at build only; an edge change swaps triangles and merges
  edge normals (`acs/PQ.cs:438`, `acs/PQS.cs:6837`) and fires `OnQuadUpdateNormals` (we require custom normals, so it
  runs). **So level-dependent heights open cracks** unless something rewrites the border when neighbours change.
- **LOD follows the vessel**, with hysteresis (collapse at 2-16 × the subdivide distance by altitude, `Reset`
  defaults, prefab values UNVERIFIED, `acs/PQS.cs:1146, 2551-2579`), a frame budget (`maxFrameTime` 0.075-0.08 s,
  research 15 §10), a 2:1 rule and a speed cap (max level lost above about 1.5 km/s on Duna, inferred from
  `acs/PQS.cs:2449-2497`, UNVERIFIED). A shader cannot tell a quad's level from distance.
- **Normals:** with `MeshCustomNormals`, summed face normals within the quad, edges merged with neighbours
  (`acs/PQS.cs:3521-3595, 5403-6838`).
- **Mesh:** 225 vertices, 392 triangles, 16-bit indices, vertices uploaded once at build (`acs/PQS.cs:3046-3048,
  5025`). Every quad shares `surfaceMaterial` (`acs/PQS.cs:1730-1738`); no stock code uses property blocks.
- **Mesh channels on our slots:**

  | Channel | Content today | Writer |
  |---|---|---|
  | vertex, normal | quad-local position (planet axes), custom normal | PQS |
  | colour | palette RGB, alpha = height band | `PGTerrainMod` |
  | uv, uv2 | planet-relative x, y and z, slope 1 − dot(up, n), as float | stock `UVPlanetRelativePosition` (order 999999) |
  | uv3.x | altitude ratio, only on slots whose template has `AltitudeUV` | stock |
  | uv4 (float4) | glow, wrapped planet x, y, z | `PGTerrainMod.OnQuadBuilt` |
  | tangent | a static flat-grid cache, only with `MeshAssignTangents` (we build ours in the vertex stage) | PQS |
  | uv5-uv8 | never touched by PQS (`Mod_OnMeshBuild` writes uv to uv4 only, `acs/PQS.cs:4215-4345`) | free; step 0: PQS never clears them, so a reused mesh keeps stale values until written again |

### 2.2 Build time per quad [measured earlier]
The field costs about 1.7 µs per sample under Mono (P3), plus 0.8-1.1 µs inside a mesa field (looks B6); step 0
measured 2.0-6.0 µs. A quad is 225 samples, so 0.4-1.4 ms of field alone, and step 0 measured 1.4-2.3 ms for the
whole quad build, on the main thread, against research 15's budget of 2 µs per vertex. Every extra sample
per vertex costs that again; PQS builds hundreds of quads at a scene start in one go (`UpdateQuadsInit`). **Anything
that needs more field samples belongs on a worker**, not in the quad build.

### 2.3 Shaders in KSP's Unity 2019.4.18f1
- Bundles per platform: Windows D3D11 + OpenGL Core, Linux OpenGL Core + Vulkan, macOS Metal + OpenGL Core
  (`Rendering/ShaderLibrary.cs`). The owner runs D3D11 under Proton/DXVK, shader level 50 (research 24 §5.1a).
- `PGTerrainPQS` is a surface shader at `#pragma target 4.0`. At 3.0 it lost its lit passes silently ("12 out of max
  10" interpolators, research 24 §5.1a); 4.0 gives more, but every new interpolator still counts.
- **Samplers:** it declares 11 `sampler2D` (four families × 2, macro × 2, fog ramp) and Unity adds the shadow map and
  light textures. D3D11 allows 16 sampler states per stage. New inputs must come as `Texture2DArray` (needs target 3.5)
  and share samplers (Unity's `UNITY_DECLARE_TEX2D_NOSAMPLER` / `SamplerState` macros), or the D3D11 and GL builds fail
  (exact internal sampler count UNVERIFIED).
- **Texture fetches:** worst case today about 4 families × 2 tilings × 3 projection planes × 3 bombing taps × 2 maps,
  plus the macro layers: well over 100 fetches a pixel before the `[branch]` skips. GPU time was never measured alone
  (the game is CPU-bound at 6-7 ms; research 24 §5.1b). Measure before adding.
- `Graphics.CopyTexture` for partial updates: D3D11, Vulkan and Metal yes; OpenGL Core needs 4.3, so macOS OpenGL
  4.1 has none (check `SystemInfo.copyTextureSupport`). Step 0: full support on D3D11 and OpenGL Core 4.5 in KSP.
- Colour space is Gamma; height, normal and weight maps are linear data.
- The contract from research 24 §2.5 stays: `_PlanetOpacity` dither, opaque queue with depth, shadow caster,
  `AERIAL_ON/OFF`, stock donors at low and medium terrain detail.

### 2.4 Memory, threads and the double pool
- Only the body whose PQS is active near the vessel draws quads; map view deactivates PQS
  (`acs/PQSMod_CelestialBodyTransform.cs:715-768`).
  Two loaded systems (double pool) do not add PQS work: the other group's bodies are scaled-space only.
- Today per solid body: scaled colour and normal 5.3 MiB at 2048 (plus 11 MB for the one 4096 close-up), and ground
  families shared by family, about 2.8 MiB each at 1024² (11 MiB for four) [measured, how-it-works §10].
- Unity objects on the main thread only; workers use Core objects. Worker allocations during a re-skin caused GC
  stalls (`ScaledLooks.Hold`); any new worker job must respect the same hold and reuse buffers (`Imaging/Buffers`).

### 2.5 Repo rules that shape the steps
- Generated heights, colours or biomes changing means `SurfaceGenerator.Version` + 1, golden regenerated, `--validate`
  0 problems. Stored surfaces and PARKED pins keep their version, so ground under parked vessels never changes.
- Cosmetic Core outputs that never feed heights, colours or biomes (like `SurfaceSample.Glow`, `GroundLook`,
  `GroundTextures`) carry their own version and stay out of the golden file.
- Core has no Unity references; shader-only changes need no version.
- Parallax has no licence: none of its code or shaders are read or copied. Ideas here are general techniques.

---

## 3. Options and trade-offs

### 3.1 Band-limited height per level
- **What:** each quad's vertices take the field filtered to its level (filter width about one spacing), from more
  samples per vertex or from an analytic filter width threaded through the shape functions.
- **For:** removes geometric aliasing and its share of the popping; silhouettes and cast shadows clean.
- **Against:**
  - Cracks: the fine side's even edge vertices no longer equal the coarse side's. A fix must pin the fine quad's border
    vertices to the coarse shape where the neighbour is coarser (rewrite `mesh.vertices` in `OnQuadUpdateNormals`, which
    fires on edge changes) or morph them in the vertex shader from a per-quad edge mask. Either needs the coarser height
    stored per border vertex (28 extra samples a quad).
  - Popping remains between levels unless geomorphed (a second height per vertex and a morph factor from distance to
    the vessel, which the shader would need as a uniform).
  - Cost: supersampling is 5-25 samples a vertex on the main thread (2-16 ms a quad). Analytic filtering is cheap but
    touches every sharp shape in `TerrainField` and `TerrainLandforms` (risers, caps, beds, scarps, troughs, rims).
  - Physics must not move: max level and `GetSurfaceHeight` stay exactly as today, so filtering starts below max level.
- **Payoff [measured]:** small at the views that matter (1.2). Worth it only for silhouettes and shadows.

### 3.2 Band-limited vertex colour per level
- **What:** in `OnVertexBuild`, below max level, average the colour of a few samples around the vertex (the level is
  known, 2.1).
- **For:** no cracks (colour may differ across a seam), no physics impact, no Core change. Gives panel 2 of
  `sheet-oblique.png`: no teeth.
- **Against:** 4-8 more samples per vertex on the main thread (1.5-5 ms a quad, several hundred quads at a scene start),
  and the result is soft: the 145-580 m blur of panel 2. A stopgap, not the answer.

### 3.3 Per-pixel materials from smooth per-vertex inputs
- **What:** material weights (rock, caprock, sand, wash) per vertex in uv5-uv6, thresholded per pixel against a
  world-fixed noise with height blending, so borders are crisp and irregular below the vertex spacing.
- **For:** cheap on the GPU; crisp borders up close.
- **Against:** the weights are still point-sampled at 145-580 m, so they alias exactly like colour unless filtered per
  level (3.1's cost again), and they invent borders the field does not have. Useful as a fallback or near the camera
  only.

### 3.4 Ground map: a clipmap baked from the field around the vessel (recommended)
- **What:**
  - Nested square windows of N × N texels centred on the vessel, texel 8 m at level 0 and doubling per level, laid on
    the vessel's PQS cube face (the same gnomonic parameterisation PQS uses, so a texel lattice is fixed on the planet
    and re-centring moves windows, never resamples them).
  - Per texel: colour (sRGB), normal from the texel heights, and four material weights.
  - Baked on a worker from `TerrainField`, finest levels first; the inner quarter of each coarser level is the 2 × 2
    average of the finer level (box-filtered for free); only the outer ring is sampled fresh.
  - Uploaded as `Texture2DArray` slices; moved by strips (toroidal addressing) as the vessel travels.
  - Shader: planet position per pixel from a per-body matrix and world position (or uv/uv2.x), level from the window
    extents, blend across level borders, fall back to today's vertex colour and normal outside or before ready.
- **Numbers [derived]:**

  | N | Levels (8 m to about 2 km) | Level 0 covers | Cold bake (samples) | CPU at 2.6 µs | VRAM, 3 B a texel |
  |---|---|---|---|---|---|
  | 512 | 9 | ±2 km | about 1.8 M | about 5 s (1.6 s on 3 workers) | about 7 MB |
  | 1024 | 9 | ±4 km | about 7.3 M | about 19 s (5 s on 4 workers) | about 28 MB |

  (2.6 µs a sample inside a mesa field under Mono, 1.7 µs elsewhere; level 0 alone is a seventh of the total. VRAM:
  colour BC1, normal DXT5nm, weights BC3, strata height BC4; a few mips per slice add a third.) A strip
  for 1/16 of a window is N × N/16 texels: 16 k samples at N = 512 (40 ms CPU), every 256 m of travel at level 0.
  Within a level's ring a texel covers 2-4 pixels (N = 1024) or 4-7 pixels (N = 512) with the camera at the vessel,
  against 6-17 for vertices; and it is filtered, where vertices are point samples.
- **For:**
  - Band-limited by construction; mips and level blending do the filtering.
  - The pattern does not change with distance, only loses detail (the owner's B5 rule).
  - No change to PQS builds, heights, colliders or quad lifecycle; nothing on the main thread but uploads.
  - The same field as scaled space, so one look from orbit to ground.
  - Feeds per-pixel materials (3.3) with filtered weights.
- **Against:**
  - Cold start: until the first levels arrive (0.5-2 s), the ground shows today's vertex look; it must fade in.
  - Window switch when the vessel crosses a cube face edge (rare: faces are 1 000+ km): a full re-bake. The face's
    gnomonic plane only reaches a hemisphere, so coarse levels that would extend past about 60° from the face centre
    are left to the scaled maps (3.6).
  - The camera far from the vessel (the test's 20 km camera) sees coarse levels near itself, as PQS does.
  - CPU on workers that also serve system loads; needs a priority and the `ScaledLooks.Hold` rule.
  - N = 512 (`sheet-oblique-clip512.png`, panels 3 and 4) is a little softer than N = 1024 (`sheet-oblique.png`) and
    the reference, with a faint stair on the nearest cliffs at full size (`oblique-clip512-point-clipmap.png`).

### 3.5 Per-quad textures (alternative to 3.4)
- **What:** a small texture per PQS quad (32²-64²) baked on a worker when the quad is built, held in a
  `Texture2DArray` pool, the slice index per renderer in a property block, UVs from `SV_VertexID` (the 15 × 15 grid
  order).
- **For:** resolution follows PQS's own LOD; no projection or window logic.
- **Against:** about 500-1 300 live quads (about 145 per level over 9 levels; a rough estimate from the thresholds,
  step 0 counted 720-1 460 visible, 98-300 per level), 4 k samples each at 64²: 2-5 M samples cold, plus a bake for every new quad
  (latency shows as a colour pop); seams at level changes; tied to quad pooling, reuse and `LocalSpace/PQStorage`
  quirks. At 32² it is only 4.6 × finer than the vertices.

### 3.6 Planet-wide far-field maps shared with scaled space
- **What:** the scaled colour and normal maps sampled by the PQS shader far away and through the fade, so the PQS
  hands over to the same colours.
- **Limits [derived]:** an equirectangular map is 2πR / width per texel: 1.0 km at 4096, 250 m at 16 384 (about 90 MB
  as BC1 with mips) for this planet. It cannot serve 100 m-10 km. It is the right source beyond the ground map's last level
  and for the hand-over, and it should be box-filtered (several samples per texel) when built.

### 3.7 Slope rock, triplanar cliffs and strata
- Slope must come from the field at a fine scale, not from coarse normals (1.4): the ground map's weights (slope
  from its finest available heights plus the landforms' own wall marks).
- The shader is already biplanar in planet axes on the wrapped coordinate. Cliffs keep that with a cliff family.
- **Strata:** a per-body bed table (a 1D texture of bed colours by height above the plain, from Core's bed sequence)
  sampled by a "strata height" weight in the ground map, which is smooth (H · cliff), so beds stay sharp lines at any
  distance instead of being baked at the map's texel size. Filtered by the table's own mips from the screen-space
  derivative.

### 3.8 Texture sets
- **Generated (owner's choice of 2026-12-04, research 24 §5.3):** `GroundTextures` makes 12 tileable families
  (albedo with height, DXT5nm normal) at 1024², 0.2-0.7 s each, cached on disk. Rock and cliff faces are the hardest to
  make convincing this way.
- **Authored or CC0:** only our own or CC0 (ambientCG, Poly Haven). About 2.7 MiB per family at 1024². Must be
  de-coloured to near-neutral to fit the colour model.
- Materials need albedo, normal and height per family (height drives the blend). The far look needs no extra sets:
  mips are the far version.

### 3.9 Fixed world sizes (keep B5)
B5 got this right: every layer has a fixed size on the ground, divides the wrap period P (1.6-2.7 km), and the wrapped
coordinate keeps fine tiles off float steps. Keep it. What changes: the large-scale layers stop fading at 9 km
(mips average them), and anything larger than P (a 4-16 km albedo variation) uses the unwrapped planet coordinate,
whose float steps (6-25 cm) do not matter at that size.

### 3.10 Rejected
- **The field on the GPU:** two implementations of `TerrainField` to keep equal, float precision on a 660 km sphere,
  and a costly pixel (a mesa sample is about 10 noise octaves plus landform logic).
- **More vertices** (a higher `subdivisionThreshold` for slots): each doubling of the detail distance builds about four
  times the quads, and the ground still aliases, only 2 × finer. A knob for later, not the fix.
- **Tessellation or parallax mapping:** research 24 already put them last; they do nothing for 100 m-10 km.

### 3.11 Comparison

| Option | Fixes teeth | Fixes flat patches | Adds 100 m-10 km detail | Main-thread cost | Risk |
|---|---|---|---|---|---|
| 3.1 height per level | geometry only | no | no | high | cracks, popping, physics |
| 3.2 colour per level | yes, soft | partly | no | medium | low |
| 3.3 per-vertex weights | no | crisper borders | some | low | aliasing |
| 3.4 ground map | yes | yes (with 3.7) | yes, the field's own | uploads only | worker load, cold start |
| 3.5 per-quad textures | yes | yes | yes | low | quad lifecycle, latency |
| 3.6 planet maps | far only | far only | no | none | memory if large |

---

## 4. Recommended architecture

### 4.1 Layers by scale
| Scale on the ground | Source | Where |
|---|---|---|
| under 16 m | ground families (2 m, 5.4 m), bombed, biplanar, height-blended; rocks and pebbles | shader (B5, kept), scatter |
| 8 m-2 km, near the vessel | **ground map**: colour, normal, material weights, strata height | Core bake on a worker, `Texture2DArray`, shader |
| 250 m-16 km pattern | large-scale layers at P/8, P/3, P (kept, no longer faded) and one far layer at 4-16 km on the unwrapped coordinate | shader |
| 2 km and up, and the hand-over | scaled colour and normal maps, built box-filtered | `ScaledLooks`, shader |
| geometry | PQS vertices as today; band-limiting below max level only if tests ask for it | `PGTerrainMod` |

### 4.2 How a pixel is shaded
1. Base colour and normal: the ground map at the pixel's planet position (two levels blended), else the scaled maps
   beyond it, else today's vertex colour and normal.
2. Materials: four weights from the ground map (for example rock, fines, caprock or crust, frost), mapped per body to
   families (`GroundLook` grows from "four families by band" to "families by material"). Height-based blending between
   them; a world-fixed breakup noise sharpens borders below the map's texel.
3. Detail: each family's albedo multiplies the base around neutral, as now; normals perturb the ground-map normal.
4. Cliffs: the rock weight picks the cliff family; strata from the bed table by the strata height.
5. Fade: detail layers fade only where their mips already average them; the large-scale layers stay.
6. Glow, fog and the PQS fade as today.

### 4.3 Data flow
- Core: `GroundMap` (new, pure): bakes a window strip for a cube face, level and texel range into colour, height,
  normal and weights; BC-encodes. `TerrainField` gains a cosmetic material output from its existing marks (no change
  to heights, colours, biomes or glow; golden unchanged). Versioned like `GroundLook` (`GroundMap.Version`), not
  `SurfaceGenerator.Version`.
- Plugin: `GroundMapDriver` per active PQS body: windows, worker queue (finest first, cancelled when stale), strip
  uploads, shader globals (face basis, window origins and extents, fade-in), freeing on deactivate, park and scene
  change.
- Shader: `PGTerrainPQS` reads the arrays; samplers shared.
- Rocks: `PGRockMod` weights rocks by "the ground family as the shader blends it"; it must read the same material
  weights (from the ground map on the CPU side, or from one field sample per cell as now) so rocks stay on rock.

### 4.4 Budgets (targets, to be measured)
- GPU: at most 0.5 ms more than today's ground shader at 1440p on the owner's RTX 4080, terrain on screen; fetches per
  pixel no more than today's worst case + 12.
- Main thread: uploads at most 1 ms a frame; no allocation per frame; PQS quad builds unchanged (2 µs per vertex).
- Workers: one thread steady, up to three for a cold start, behind system loads; cold start to level 2 within 2 s.
- VRAM: ground map 7 MB (N = 512) or 28 MB (N = 1024), a third more with mips, for the active body only; nothing per
  parked or other-system body; ground families as now. Two loaded systems add nothing here.
- Disk: none new (the map is rebuilt each visit).

---

## 5. Steps

Every step has an in-game check with screenshots at fixed spots and camera places, before and after, on four world
types. Use a dedicated save `pgtex`, copied from `pgland` (never pgtest, pgrings or pgtravel), so the owner's saves stay
untouched.

**Fixed spots** (terrain version as stored there; check none is pinned in `pgtex`):
- desert mesas: PG 420.0.0-6 b, lat −24.79, lon 161.19 (the b6landforms4 mesa probe), and its rift floor at −13.41,
  123.79;
- icy: Jeivon (S420.0.0/8), vent fracture at −42.45, 9.23;
- airless cratered: the rayed crater on PG 420.0.0-2 e I at 84.6, −166.2 (tested in pgrings; S420.0.0/2 is pinned to
  version 2 in pgland, so pick another rayed-crater moon from `TerrainPreview --landforms` if `pgtex` comes from
  pgland);
- lava: the lava lake on PG 420.0.0-2 c at −28.2, −100.4 (same caveat), or a lava world in an unpinned system.

**Fixed camera places:** rover landed at noon, camera 6, 40 and 400 m (as b6landforms4); vessel flying (camera on the
vessel, so the LOD follows it) at 2, 5, 10 and 20 km, looking 35° down and 7° down; plus b6landforms4's 20 km camera
from the landed rover. Frame cap off for timings; `GET /scatter` and `PGTerrainMod.QuadMicroseconds` read each time.

### Step 0: baselines and probes
- **Changes:** a script `tools/ingame/texbaseline.py`; no mod change. Probes through dev routes: GPU frame time of the
  ground shader alone (ours against the donor, same view); `QuadMicroseconds`; live quads per level at the fixed
  camera places; whether `Texture2DArray`, `CopyTexture` and shared samplers work in a probe shader in all three
  bundles; whether uv5 survives a quad's reuse.
- **Done:** the shot set and numbers in a results file, the probe answers in this plan.
- **Risk:** none to the game. KSP must not run while bundles are built.

**Step 0 done (2026-12-06).** Almost-Stock, D3D11 through DXVK, RTX 4080, Terrain Detail 3, save `pgland`, this branch
with `landforms-preview` merged (terrain version 4). Dev routes `/tex/*` (`Dev/TextureProbe.cs`), probe shader
`ProceduralGalaxies/ArrayProbe`, script `tools/ingame/texbaseline.py <phase> [tags]`. Shots and `texbaseline.json` in
`/tmp/claude-1000/s/710894806420/scratchpad/textureplan/ingame/before/` (scratch, wiped on reboot).
- **Fixed spots used:** mesa probe on PG 420.0.0-6 b (−24.79, 161.19); the rim of the rayed crater on PG 420.0.0-6 d II
  (13.86, −10.79; airless moon, 183 km); Jeivon's vent fracture (−42.45, 9.23; ice, 391 km); PG 420.0.0-31 b (lava,
  384 km, airless) at 51.0, −10.6. The desert and lava planets are locked to their star: the mesa spot sits 18-21° from
  noon (kept), the lava lake is on the night side, so that target moved to the noon longitude (lava plains, no lake).
  `/tex/noon` moves the clock for moons locked to their planet.
- **Level of detail [measured]:** `subdivisionThreshold` 1, `minDetailDistance` 8, collapse 2 / 16 / 1e7 on every slot,
  the code defaults: §1.1's rule holds. Max level 10 (660 km), 9 (384-391 km), 8 (183 km). Visible leaf quads: 720-1 460
  per body, 98-300 per level (mesa, landed: 8, 51, 156, 175, 147, 148, 148, 129, 188 for levels 2-10).
- **Hysteresis matters [measured]:** after the vessel goes from the ground to 10 km, levels 8-10 keep their quads (188 at
  level 10), because a quad collapses only past about twice its subdivide distance. A descending vessel sees coarser
  ground than a climbing one at the same height; §1.1's table is the descending case. Future flying shots should place
  the vessel above the target height first.
- **Quad build time [measured]:** 1.4-2.3 ms per quad, mean over a full rebuild (800-1 800 quads), main thread. That is
  PQS's whole build (every mod's callbacks, normals, mesh), 3-5 × research 15's 0.45 ms budget. Any extra field sample
  per vertex (3.1, 3.2) would add about 0.5-1.3 ms a quad: ruled out.
- **TerrainField.Sample under Mono [measured]:** 2.0-4.8 µs over the sphere, 1.8-6.0 µs around the spots (mesa field
  3.0-6.0), main thread and worker alike within run-to-run noise. §3.4 assumed 2.6 µs, so the ground map's bake costs
  up to 2.3 × that: N = 512 cold about 4-11 s of CPU (1.5-4 s on three workers), N = 1 024 at 8 m about 15-45 s.
- **Texture arrays [measured]:** `copyTextureSupport` Basic, Copy3D, DifferentTypes, TextureToRT, RTToTexture on
  D3D11 and on OpenGL Core 4.5 (`-force-glcore`); 2D arrays supported; 16 of 16 probe pixels right on both: an RGBA32
  and a DXT1 array filled slice by slice with `CopyTexture`, plus a 32 × 32 block-aligned region (a strip update), the
  DXT1 one read through the RGBA one's sampler. The probe compiles for Vulkan and Metal too (the bundle build fails on
  any error); their runtime is still UNVERIFIED.
- **uv5 [measured]:** PQS never clears extra UV sets: 983 quads rebuilt from the pool still held the marker, none lost
  one. Anything kept there must be written on every build.
- **GPU time [measured]:** KSP's build has no `FrameTimingManager` data (0 timings). From nvidia-smi's busy share times
  the frame interval, frame cap off: 2.1-3.5 ms of GPU a frame at the fixed views; ours against the stock donor at the
  mesa 400 m view 2.9 against 3.0 ms in one run, 4.8 against 3.8 ms in another, so the method's noise is about ±1 ms.
  Frames are CPU-bound: 6-10 ms, of which 3.3-5.8 ms scripts.
- **For the later steps:**
  - Step 2/3: the bake is 1.5-2.3 × dearer than §3.4 assumed; measure N = 512 at 8 m first, and N = 1 024 at 16 m
    (the same CPU as 512 at 8 m) against it, before the default (owner's answer 2 stands: decide after step 3).
  - Step 3: arrays, region copies and shared samplers work on D3D11 and OpenGL Core, so the design holds; Vulkan and
    Metal need a run on those APIs.
  - Step 3's level blend should weigh levels by pixels per texel, as step 1 weighs layers by pixels per tile.
  - Step 6 (geometry) stays last: quad builds already take 1.4-2.3 ms.
  - Budgets (§4.4): GPU differences under 1 ms cannot be seen with this method; a GPU-bound view (a larger window or
    the frame cap off with more terrain on screen) or DXVK's own timing is needed for step 3.

### Step 1: shader quick wins (no version)
- **Changes:** large-scale layers no longer faded (only the fine families fade, by their mips); a far albedo layer at
  4-16 km on the unwrapped planet coordinate. Nothing here can bring back the steep texture at coarse levels: the slope
  input itself is lost there (1.4), which step 2 fixes.
- **Done:** plains and plateaus show tone variation from 10 to 50 km; no visible repetition from 20 km; frame time
  within the budget.
- **Test:** the full shot set; owner judges 10 and 20 km shots.
- **Risk:** visible tiling of the large layers from high up (B5's reason for the fade). Mitigation: contrast by
  distance, permuted axes as now.

**Step 1 done (2026-12-06).** `PGTerrainPQS.shader`, bundles rebuilt; no plugin or Core change, no version.
- **Changes:**
  - The large-scale layers (P/8, P/3, P) no longer fade from 2.5 to 9 km. Un-faded, they turned the ground into pixel
    noise from 10-20 km (first try, `ingame/after-first/`), so each now fades by its own size on screen instead: whole
    while a tile spans 192 pixels or more, gone below 48 (`_LayerFadeStartPx`, `_LayerFadeEndPx`). Zooming out only
    loses detail; the pattern never changes. The near layer's normal follows the same weight.
  - Two far albedo layers from the large-scale texture at 5.3 and 13.9 km (`_FarTileM`, `_Far2TileM`, axes permuted,
    contrast `_FarContrast` 0.3), on KSP's planet-relative coordinate (uv, uv2.x; continuous across quads, float steps
    of centimetres that do not show at this size), with the same screen-size weight.
  - `_MacroFade` 1, `_FarContrast` 0, `_LayerFadeStartPx` 0 and `_LayerFadeEndPx` 0.001 give the old shader exactly;
    the dev route `/tex/material` sets them on the live material. The after run takes every far shot both ways in the
    same second (`-old` files), so light and LOD match.
  - The slope moved into the planet coordinate's fourth component: no new interpolator.
- **Result:** tone variation on plains, plateaus and ice from 2 to 20 km on all four bodies (mean change 0.3-5 of 255
  per pixel against the old switches); the saw-teeth and the hard caprock borders are unchanged, as expected (steps
  2-4). Frame time and GPU time unchanged within noise: before / after, frame 6.0-9.8 / 6.1-9.2 ms, GPU 2.2-3.5 /
  2.1-3.3 ms.
- **Pictures:** `/tmp/claude-1000/s/710894806420/scratchpad/textureplan/ingame/pairs/<body>-before-old-new.png` (rows:
  20 km camera, 400 m landed, 10 km flying 35° down, 20 km flying 7° down; columns: before run, after run with the old
  switches, after run new) and `<body>-<view>-crop-old-new.png` (full-size centre crops); bodies mesa, crater, ice,
  lava. Tuning shots in `ingame/tune/`.
- **Owner to judge:** the far layers' strength (0.3) and the fade window (48-192 pixels per tile).

### Step 2: Core ground map and material weights (no `SurfaceGenerator.Version`)
- **Changes:** `Core/Surface/GroundMap.cs` (window maths on the cube face, strip bake, downsampling, BC encode),
  `TerrainField` material output from its marks (rock from wall and slope marks, caprock, fines, washes, frost, strata
  height), tests: bit-identical heights, colours, biomes and glow (golden unchanged under .NET and Mono); strips match
  a full bake; window moves never resample; normals unit length; BC error bounds. `LodPreview` or `TerrainPreview`
  renders the four world types with the map, at N = 512 and 1024.
- **Done:** preview sheets for the owner; bake times per level under .NET and Mono (Mono UNVERIFIED until measured).
- **Risk:** the material weights are taste and will need a round; Mono speed decides N.

**Step 2 done (2026-12-06).** Core only; no `SurfaceGenerator.Version`.
- **Material weights:** `TerrainField.Sample(x, y, z, out GroundMaterial)` gives the same sample bit for bit plus
  `GroundMaterial` (`Core/Surface/GroundMaterial.cs`): rock (mesa risers, rift scarps, canyon and caldera walls, 0.6 of
  talus, 0.5 of fresh crater interiors), fines (dune sand, washes, plume fans), crust (mesa caprock, lava-lake crust, 0.7
  of fracture troughs), frost (the polar caps) and the strata height (a new cosmetic mark, `MesaLevel` = plateau height ×
  cliff share, smooth across the field so it interpolates). `StrataTable` and `StrataTopM` give the body's bed colours
  for step 4.
- **Ground map:** `Core/Surface/GroundMap.cs`.
  - Six gnomonic cube faces (U × V = N); texel (i, j) of level k is a fixed lattice cell of TexelM × 2^k (at the face
    centre).
  - `GroundMap.Bake(field, settings, rect)` gives, per texel:
    - colour (RGB, averaged in about-linear light) with the strata height in alpha;
    - the normal in the face's local frame (x in alpha, y in green), from the heights of the neighbouring texels (one
      ring of extra heights at the block's edge);
    - the weights, rock raised to `RockFromSlope` of that normal (the shader's 0.12-0.3 steepness);
    - the heights.
  - Level 2 and up take 2 × 2 samples a texel; finer levels take one.
  - Each texture of a block encodes to BC3 alone (`Dxt.EncodeLevel0`).
  - `GroundMapWindows` keeps a window per level on the vessel's face. A window moves by strides of N/16 once the vessel
    is N/8 off its centre, and the face changes once the vessel is 10 % past the face's edge. It returns exactly the
    texels a window gains.
- **Tests (17 new, `GroundMapTests`):**
  - the material sample leaves the sample alone, on all six landform kinds;
  - the materials show on mesas, dunes, lava lakes and rifts;
  - face coordinates round-trip;
  - a block equals the same texels of a larger block (levels 0 and 3) and the same bake twice gives the same bytes;
  - normals are unit length and face up;
  - the mean BC3 error is under 6 of 255;
  - window moves bake exactly the texels gained, over 40 random moves and a change of face;
  - the strata table holds the body's beds.

  All 736 Core tests pass. The golden file is OK under .NET and Mono, and the landform digest is unchanged
  (CD6FC078647DA89F on both).
- **Bake cost [measured], `GoldenCheck --bench-groundmap`** (one thread, the mesa spot, the busiest field):
  - Mono takes 5.3-5.7 µs a sample; .NET takes 0.9-4.1 µs.
  - N = 512, 8 m, 8 levels, 2 × 2 from level 2: 7.3 M samples for a cold start, 38 s on one Mono thread (13 s on three).
  - The same with one sample a texel everywhere: 2.2 M samples, 13 s (4 s on three).
  - One 512 × 32 strip: 0.10 s at levels 0-1 and 0.37 s at the 2 × 2 levels.
  - Encoding a strip's three textures to BC3: 2-3 ms.
- **Previews:** `LodPreview <out> --groundmap [body]` writes
  `/tmp/claude-1000/s/710894806420/scratchpad/textureplan/groundmap/sheet-<body>.png` for mesa, crater, ice and lava.
  Panels: 1 today; 2 ground map 512 × 8 m; 3 1 024 × 16 m; 4 1 024 × 8 m; 5 the material weights top-down (rock red,
  fines yellow, crust blue, frost white, strata as bands); 6 512 × 8 m point-sampled; 7 the reference. All three
  configurations remove the teeth; 1 024 is a little sharper. One sample a texel leaves texel-sized stairs on the cliff
  edges (`cmp-ss-vs-point.png`, top 2 × 2, bottom point), so the 2 × 2 levels stay.
- **For step 3:** a cold start of every level at once is too slow under Mono. Bake by need instead:
  - the levels the camera can use first (texel at least about a quarter of a pixel's footprint), from the vessel out;
  - each level fades in when it is whole;
  - levels finer than the camera needs are not kept up to date (at 20 km up, level 0's 8 m texels are 2.5 pixels' worth
    of nothing).

### Step 3: plugin ground map and shader colour and normal (no version)
- **Changes:** `Pool/GroundMapDriver.cs`, shader sampling with shared samplers, fade-in, fallback to vertex data,
  dev route `GET/POST /groundmap` (levels ready, bake ms, upload ms, memory, on/off for comparison).
- **Done:** the oblique shots match the preview's panel 3; no teeth at 2-20 km on mesa cliffs; no seams at level
  borders; frame time, worker CPU and VRAM within 4.4; leaving the body frees everything (LeakWatch count 0).
- **Test:** full shot set before and after; a fast low pass at 1.5 km/s (strip updates keep up); switching bodies and
  systems with both pool groups loaded (`dpool.py` scenario); a scene start landed (cold start fades in).
- **Risks:** worker contention during system loads; GL Core on macOS without `CopyTexture` (re-upload whole slices
  there); the cube-face switch.

**Step 3 done (2026-12-06).** Plugin and shader; Core gained buffer reuse; no version.
- **`Pool/GroundMapDriver.cs`** (flight scene), for the active vessel's pool body when our ground shader is on it:
  - textures: three `Texture2DArray`s of DXT5, 512² × 8 levels, 6 MB in all;
  - baking: windows follow the vessel; gained blocks are baked in strips of 32 rows or columns on up to three workers
    (one once the needed levels are whole), BC3-encoded on the worker into pooled arrays and copied with
    `CopyTexture` into their toroidal places, two strips a frame, clipped to the window;
  - showing: each level shows only the texels it holds (after a move, what its old and new windows share) and fades in
    over half a second;
  - order: the needed level (texel about a pixel looking down from the camera's height) first, then coarser, then
    finer, nearest the vessel first;
  - workers wait while `ScaledLooks.Hold` is open; a change of body, field, face or settings drops stale jobs (a
    generation number);
  - the dev route `GET/POST /tex/groundmap` gives the state, a switch, the settings and the timings.
- **Shader:**
  - `GroundMapAt` projects the pixel's planet position onto the face and takes the finest level whose texel is at
    least half a pixel. A level gives way to the next coarser over 24 texels at its window's edge.
  - The map's colour and normal replace the vertex ones in proportion to its share; the steep input uses the map's
    normal.
  - The three arrays share one inline `linear_repeat` sampler. The colour array's own sampler failed in passes that
    drop the colour ("Unrecognized sampler"), and the bundle build shipped that silently.
- **`BuildBundles` now fails on any "Shader error in" line** logged while the bundles compile, not only on import
  errors. The step 0 claim "the bundle build fails on any error" was not true for variant errors until now.
- **Garbage:** the first in-game try allocated about 0.5 MB per strip (tile arrays, a ring of heights, encoded
  blocks). It is now zero per strip: `GroundMap.Bake(..., reuse)`, a ring per thread, `Dxt.EncodeLevel0(..., dst)`,
  pooled block arrays.
- **In game** (`texbaseline.py step3`; save pgland; four bodies; `-old` = map off, same second):
  - Cold start: the needed level whole and faded in 2.3-2.6 s after landing on every body. All 8 levels (128 strips,
    7.3 M samples) were done before the rover had settled (25 s).
  - Strip bake 180-240 ms on a worker (Mono). Copying a strip into the arrays takes 0.04-0.08 ms on average, 3.8 ms at
    most.
  - Frame and GPU time with the map on and off at the 400 m landed view: frame 4.8-6.8 ms against 4.7-7.1 ms, GPU
    1.6-2.3 against 1.5-2.4 ms. No difference within noise.
  - A fast low pass (the vessel put 2 km up every 0.25 s along a line, 1 km/s for 20 s):
    - with the map off: frame mean 19 ms, p95 107 ms, longest 496 ms, 15 collections (the teleports' own cost);
    - with it on: mean 17 ms, p95 86 ms, longest 188 ms, 6 collections, 308 strips, the queue empty at the end.
  - The mesa from 10 km: the terraces and caprock borders are smooth, with thin bed lines on the walls
    (`/tmp/claude-1000/s/710894806420/scratchpad/textureplan/ingame/pairs-step3/mesa-fly-10km-35deg-crop.png`, left off,
    right on); sheets `pairs-step3/<body>-off-on.png`.
- **Not done:** Vulkan and Metal are compiled but not run. A face change, a fast vertical arrival and the cold start
  after a scene load were not tested apart; the cold start above is a landing.

### Step 4: materials per pixel, cliffs and strata (no version)
- **Changes:** `GroundLook` maps materials to families (version bump of `GroundLook`, cache folder moves); shader picks
  families by material weights with height blending and breakup noise; cliff family on the rock weight; bed table per
  body (Core exports the bed sequence) sampled by strata height; `PGRockMod` reads the same weights.
- **Done:** caprock, talus, plain and walls each wear their own ground at every distance; beds stay lines from 400 m to
  20 km; rocks only where the shader shows rock.
- **Test:** full shot set; the owner judges mesas, crater rims, vent troughs, lava lake edges.
- **Risk:** sampler and fetch budget; taste.

**Step 4 done (2026-12-06).** Core, plugin and shader; `GroundLook.Version` 2 (cosmetic; the texture cache keys on
`GroundTextures.Version`, unchanged); no `SurfaceGenerator.Version`.
- **Materials to families:**
  - `GroundLook.FinesSlot`, `CrustSlot` and `FrostSlot` name the band slot (low, mid or high) whose family draws each
    material:
    - fines: the first slot with sand, dust, soot or soil;
    - crust: the highest slot with basalt, sulfur crust, regolith or water ice;
    - frost: the first slot with snow or nitrogen frost;
    - none when the look has no such family.
  - The shader moves the map's fines, crust and frost share of a pixel to those slots (`_FinesSlot` and so on, set by
    `GroundMaterials`), and rock to the steep family (`max` with the slope).
  - `_MaterialStrength` 0 gives step 3 back.
- **Strata:** `GroundMapDriver` builds the body's strata table (256 entries from the plain to the highest mesa top,
  mips) as a global texture. On mesa walls (rock weight, strata height over 5 m) the shader takes the bed colour from it
  by the map's strata height, mip by pixel size, at `_StrataStrength` 0.85. So beds are crisp at every distance (owner's
  answer 7).
- **Rocks:** `PGRockMod` samples each quad corner once with materials (as it did for the biome) and weighs rocks with
  `Rocks.GroundWeight(look, band, slope, material)`, the shader's own blend, so rocks follow the same families.
- **Tests:** a new test checks that the slots name families of their kind on every body of the first 60 systems, and
  that the weight with no material equals the old one. All 737 Core tests pass.
- **In game** (`texbaseline.py step4`; `-old` = materials and strata off, same second; the map on in both):
  - Cold start 2.1-2.7 s as before. Frame and GPU time unchanged within noise (GPU 1.4-3.0 ms).
  - The fast pass: mean 16.9 ms, p95 86 ms, longest 173 ms with the map; off: 17.5, 89, 576 ms.
  - The change is subtle where the material families equal the band families, as on the desert (sand below, basalt
    above, cliffs on the walls): mean change 1.4-1.9 of 255 on the mesa, under 0.6 elsewhere. The mesa walls get darker,
    crisper bed lines (`pairs-step4/mesa-fly-10km-35deg-crop.png`, and `ingame/wall/sheet-wall.png`: columns map off,
    materials off, on; rows 300 m and 1.2 km above a wall).
- **Bug found and fixed on the way:** the strata table first went up with `LoadRawTextureData` without its mips. That
  threw in `Begin`, which switched the map off for the session on every body with mesas (`GroundMapDriver` turns itself
  off on an exception). It now uses `SetPixels32` and `Apply` with mips.
- **Seen, not fixed (step 6):** at grazing views near the vessel the max-level geometry still shows stepped cliff edges
  in silhouette and in cast shadows (`step4/check-mesa-2km7.png`); the map cannot touch geometry.
- **For the owner to judge:**
  - the material strength (1) and strata strength (0.85);
  - whether crust should mean "dark caprock" on every style (it picks basalt where the look has it);
  - the far layers' strength (0.3) and fade window (48-192 pixels per tile) from step 1.

**Owner's look round (2026-12-07).** The owner found the ground too dark and dirty next to Parallax's Duna ("surface
looks much cleaner while retaining the visual taste"). `tools/ingame/texlook.py` (the desert mesa spot, four views, the
plan's changes stacked one at a time) showed where it came from:
- **Not the texture plan:** steps 1-4 together moved the mean ground luminance by 4 of 255 (51 to 47).
- **The version 4 caprock:** the realism pass made it half as bright as the plain (RGB 61, 41, 22 against 120, 83, 47
  at 10 km) and it covers about half of a mesa field, so the land read as dark patches; the vessel's own view, on a
  plateau, averaged 47 of 255 (Parallax's Duna shot: about 93).
- **The large-scale layers:** at contrast 0.45 they made cloudy blotches on every plain.

Changes (version 4 is not released, so its colours can still change; version 3 untouched):
- caprock: the plain's colour moved 35 % toward the low-accent mix, × 0.86 (± tone), at 0.75 strength: about 88 % of
  the plain's brightness (RGB 107, 75, 46 at 10 km);
- rift floor: low colour × 0.82 (was 0.62) at 0.6 strength (was 0.7); dark vent fans × 0.58 (was 0.42) at 0.65 (was
  0.75);
- `_MacroContrast` 0.45 → 0.25 and `_FarContrast` 0.3 → 0.15 (shader defaults).

Result: mean ground luminance 85-88 of 255 in the three near views (was 47-76); mesas read by their edges, terraces
and walls. Golden regenerated (.NET and Mono OK), `--validate` 100 000 systems OK, `--landform-digest`
E1C602E2C5FB1617 on both. Shots: `/home/ayd/Desktop/Procedural Galaxies/test-output/texture/look-2026-12-07/`
(`3-after-fix/before-after.png`: left before, right after; parachute view, 400 m landed, 10 km, low orbit).

Test pictures now go to `/home/ayd/Desktop/Procedural Galaxies/test-output/` (outside the repo, kept across reboots).
The scratchpad paths named in the sections above were wiped by a reboot on 2026-12-07; rerun the step's script to see
them again.

### Step 5: far field and hand-over (no version)
- **Changes:** `SurfaceTextures` box-filters (four samples a texel; cosmetic, no golden change); the ground shader uses
  the scaled maps beyond the ground map; the `_PlanetOpacity` range blends toward them.
- **Done:** no colour jump between PQS and scaled space during a climb from 10 to 250 km on all four world types.
- **Test:** a video-like series of shots every 10 km of a climb; scaled view from orbit unchanged in layout.
- **Risk:** scaled texture build time (4 ×): measure; keep the close-up at one sample a texel if needed.

**Step 5 done (2026-12-07).** Core, plugin and shader, bundles rebuilt; no version. Golden file OK under .NET and Mono,
`--landform-digest` E1C602E2C5FB1617 on both (unchanged), 738 Core tests pass. Output (kept across reboots) under
`/home/ayd/Desktop/Procedural Galaxies/test-output/texture/step5/`.
- **What the jump was [measured]:**
  - KSP fades the two sides separately. The ground's `_PlanetOpacity` (`PQSMod_CelestialBodyTransform.planetFade`)
    goes 0 to 1 over 103-227 km on the mesa world, 28-63 km on the crater moon, 61-134 km on Jeivon and 60-132 km on
    the lava world. The scaled body's `ScaledSpaceFader` takes its `_Opacity` 0 to 1 over 62-206, 17-57, 37-122 and
    36-120 km. The scaled body draws opaque whatever its `_Opacity` (mesa world at 80 km, `_Opacity` 0.14: as bright as
    the ground); `_Opacity` fades its rim light (fitted below) and our cloud layer, which copies it.
  - The colours themselves already agreed: below the ground's fade, ground and scaled space differ by 1-3 of 255 (mean
    of the lower frame) on all four bodies.
  - On worlds with air the jump was what only scaled space draws: our cloud layer (`CloudLayerScaled`, a shell in scaled
    space) and stock's rim light. Through the dither they came in as a screen door with horizontal banding, up to 36 of
    255 between ground and scaled space on the mesa world and 31 on Jeivon.
  - On airless worlds the dither mixed sharp ground with the 1-2 km scaled texels, which shows as banding
    (`climb1/shots/crater-040km-old.png`); the colour gap was 4 of 255 at most.
  - So the plan's maps-only hand-over was right but small (the first run, `climb1/`: crater gap mean 3.8 to 2.0, the air
    worlds unchanged). The step grew two parts: the cloud layer and the rim light on the ground, and a split fade.
- **Changes:**
  - `SurfaceTextures.Build(..., subsamples)`: 2 box-filters each texel from 2 × 2 samples (colour in about linear light,
    as `GroundMap`; heights plain; gloss averaged). 1 is bit-identical to before (same digests, `--bench-scaled`). A new
    test checks that one sample is the centre sample, two are the mean of the four, the mean stays, texel steps drop.
  - `ScaledLooks`: everyday and close-up maps at 2 × 2 (`Subsamples`, `CloseUpSubsamples`). It tells the ground which maps
    the scaled body shows now (`FarMaps`: the close-up colour while it is in, nothing until ours for the shown body are
    applied), its rim (`Rim`: our ramp's colour, the material's `_rimPower`, `_rimBlend`) and its fade (`ScaledFade`,
    0 while the fader hides it). Applying, freeing and close-ups in or out update the ground at once.
  - `GroundMaterials.TickFar` (every frame, live spheres only) puts those, and our cloud layer
    (`CloudOverlay.ForGround`: map, colour, drift, fade, shell height), on the ground material.
  - Ground shader, through the ground map's shared sampler (no new sampler; three more textures):
    - far colour: where vertices are coarser than the scaled colour texels (a pixel at least 0.08-0.16 of a texel) and
      the ground map does not cover the pixel, the filtered scaled colour replaces the vertex colour;
    - hand-over: over the first half of KSP's fade (`_PlanetOpacity` 0-0.5) the ground, still opaque, turns into the
      scaled look: its colour and its normal (× 3 relief, as the scaled body), detail and large-scale layers off, the
      rim light added;
    - dither: over the second half (0.5-1), between two pictures that match. Without the scaled maps (not built yet,
      or switched off) it dithers over the whole range, as before;
    - clouds: our cloud layer drawn over the ground as the shell draws it (same map, colour, drift, lighting, limb), where
      the view ray meets the shell, with the scaled body's fade, so clouds come in with scaled space at every height;
    - rim: `_rimBlend` × sky colour × (1 − N·V)^`_rimPower`, faded past the terminator as our ramp is, × the scaled
      body's fade × 1.15. Stock's rim shader is compiled only; this form was fitted in game on the mesa world near noon
      (`probe4/`, 160-220 km: without the rim term scaled space was up to 15 of 255 brighter by region, with it at
      strength 1 within 3.3; only a rim that follows the scaled body's fade gives one strength for all three heights,
      1.09-1.19).
  - Dev: `GET/POST /tex/far` (fades, scaled material, lights, switches, subsamples, rebuild), material floats
    `_PGFadeOverride` (dither only: 0 the ground alone, 1 scaled space alone), `_PGCloudStrength`, `_PGRimStrength`;
    `GoldenCheck --bench-scaled [samples ...] [--png dir]`; `tools/ingame/texclimb.py` (and `report`),
    `tools/ingame/texloadtime.py`.
- **The climb** (`texclimb.py climb2`; save pgland; vessel every 10 km from 10 to 250 km above the step 0 spots,
  camera 400 m behind looking 60° down; per height in the same seconds the view, the ground alone, scaled space alone,
  and the same with the far field off; RGB distance of the lower 30 % of the frame, 0-255):

  | Body | Ground fades | Gap ground / scaled, before: max, mean | After: max, mean | Dither texture before / after |
  |---|---|---|---|---|
  | Mesa desert (air, clouds) | 103-227 km | 36.1, 29.0 | 1.1, 0.4 | 4.5 / 0.3 |
  | Crater moon (airless) | 28-63 km | 4.0, 3.8 | 3.3, 2.0 | 0.8 / 0.3 |
  | Jeivon, ice (air, clouds) | 61-134 km | 31.4, 25.1 | 1.2, 0.5 | 4.4 / 0.3 |
  | Lava world (airless) | 60-132 km | 1.5, 1.4 | 1.4, 1.3 | 0.6 / 0.3 |

  Gap: what the dither crosses at each height while the ground fades. Dither texture: fine-scale energy (|x − 4 × 4 box
  blur|) of the view beyond the larger of the two pictures it mixes, the screen door itself. The view's mean changes
  smoothly in both runs at 10 km spacing (largest second difference in the band 2-5 of 255 either way); on the air
  worlds the clouds now fade in from where scaled space starts (62 km, 37 km) instead of through the dither from about
  130 km, so the view brightens steadily over the band instead of dipping and climbing (mesa: 88 to 100 from 60 to 200
  km; before 88 down to 85 at 120 km, then up to 100). Numbers: `analysis/gaps.txt`, `kinks.txt`, `dither.txt`.
- **Orbit view unchanged:** the same views (vessel 1.1 radii up, straight down, close-up in) with the maps rebuilt at
  one sample and at 2 × 2: best alignment at zero shift on all four, correlation 0.98-0.9997 (Jeivon lowest: its clouds
  drift between the shots), mean brightness within 0.04 of 255 (`orbit-ss1-ss2.png`). Offline crops show what the box
  filter removes, the bright speckle of point-sampled mesa edges (`preview/sheet-box-filter.png`; texel-to-texel steps
  on the mesa field −25 %).
- **Build time [measured]:** in game (Mono, worker, all cores; both runs): everyday 2048 maps 383-483 ms to 845-992 ms,
  1024 maps 86-144 to 177-236 ms, the 4096 close-up 727-996 to 2 239-3 088 ms. A system load's textures are all in after
  2.3-2.7 s instead of 1.2-1.7 s (S420.0.0/6 and /31, 6 and 10 jobs; worker time summed 1.3-2.0 to 2.9-4.4 s;
  `loadtime/`). Desktop Mono 6.12 agrees (`bench/`). Close-ups stay at 2 × 2: they build in the background while the
  everyday map shows, frames meanwhile p95 9.5-11.8 ms against 8.5-10.3 ms with one sample, the longest 12-61 ms either
  way (the uploads). `ScaledLooks.CloseUpSubsamples = 1` gives the old 0.7-1.0 s and its speckle back.
- **Frame time:** within noise with the far field on and off, same second (climb2): landed 400 m view 2.4-4.1 ms
  either way, 30 km and 150 km 1.9-3.0 ms; GPU estimate within 0.3 ms (largest: mesa 150 km, 1.88 against 1.59 ms,
  where every ground pixel samples maps, clouds and rim). The landed view changes by 0.1-0.4 of 255 on average (the
  ground map covers it).
- **Pictures:** `climb2/report/<body>-climb.png` (rows every 20 km; columns view, before (far field off), ground
  alone, scaled space alone, ground alone before); `probe3/` (mesa world at 100, 140, 180 km: view, ground, scaled);
  `climb1/report/` (the maps-only first run); `probe1/40-hand0.png` and `40-hand1.png` (the ground at 40 km without
  and with the full scaled look: how much detail the scaled maps lack).
- **Not tested:** the night side and the terminator (the rim's fade past the terminator is a guess); EVE (our clouds
  are off then and EVE draws its own) and Scatterer (it replaces stock's atmosphere and may change the rim); full-cover
  deck worlds (the deck is drawn on the ground, its upper streak layer is not); ocean worlds (the scaled water colour
  lands on the seabed under the ocean during the hand-over); descending (stock's hysteresis) and other latitudes;
  Vulkan and Metal at run time. The ground's forward pass now reads 18 textures, over OpenGL's 16 on macOS (KSP's macOS
  default should be Metal: UNVERIFIED). The galaxy map's globes stay at one sample a texel.
- **For the owner to judge:**
  - clouds now show on the ground from where scaled space starts fading in (62 km on the mesa world, 37 km on Jeivon),
    where the old ground had none until about 130 km;
  - the ground turns into the scaled look (1-2 km texels) over the first half of the fade, on the mesa world 103-165 km:
    small detail goes earlier than the dither took it, without the screen door (`_PGHandEnd` and `_PGDitherStart` move
    it; `dith01` in climb2 is the old full-range dither with the new look);
  - close-ups at 2 × 2 (2.2-3.1 s on a worker) or one sample (0.7-1.0 s, speckle);
  - the rim strength 1.15.

### Step 6 (only if needed): geometry band-limiting below max level
- **Changes:** `PGTerrainMod` filters heights for levels below max − 1, keeps max and max − 1 exact (so colliders and
  `GetSurfaceHeight` never move and the max / max − 1 border needs no pinning), stores the coarser height for border
  vertices and pins them in `OnQuadUpdateNormals` when the neighbour is coarser.
- **Version:** no Core output changes and physics heights stay bit-identical, so no `SurfaceGenerator.Version` under
  the rules as written; ask the owner (question 5). If done analytically inside `TerrainField`, the default path must
  stay bit-identical and the golden file must not move.
- **Done:** no cracks on a 30-minute flight (a crack detector: sky-coloured pixels below the horizon), silhouettes of
  far cliffs clean, quad build time within 2 µs a vertex.
- **Risk:** cracks; build time.

### Step 7: content for 100 m-10 km (`SurfaceGenerator.Version` 5)
- **Changes (taste):** albedo units on plains and floors (rock units, dust mantles, dark streaks), more mid-scale
  relief where the style allows, beds of uneven thickness kept, risers and steps at least two max-level spacings wide
  (about 150 m here), so the max level draws them.
- **Version:** 5; stored and pinned surfaces keep 3 and 4; golden regenerated, `--validate` 0 problems, .NET and Mono.
- **Done:** the owner signs off the four world types at 2, 10 and 20 km.
- **Risk:** scope creep; it is the looks taste pass again.

---

## 6. Experiments

`tools/research/LodPreview` (this commit), run against the `landforms-preview` Core (a206959, terrain version 4) with
`-p:CoreProject=...`. About 10 s per run on 32 threads. Outputs in
`/tmp/claude-1000/s/710894806420/scratchpad/textureplan/`:
- `mesa/`: the mesa probe of PG 420.0.0-6 b. `stats.txt` holds every number quoted above.
- `mesa/oblique-low-*.png`, `sheet-oblique-low.png` (`--cam-alt 2500 --cam-back 0 --cam-pitch 7 --vessel-alt 2500`):
  from 2.5 km up toward the horizon.
- `mesa/oblique-clip512-*.png`, `sheet-oblique-clip512.png`: the ground map at N = 512, 8 m.
- `rift/`: the rift floor (lat −13.41, lon 123.79); all renders alike, the floor has no content below the spacing.

**Method.** An 18.5 km patch on the tangent plane at the probe, sampled every 9 m (an eighth of the max-level spacing).
Each level is a grid of its mean spacing turned 17° off north, split into triangles; vertex normals from vertex heights
by central differences; colours interpolated per pixel; Lambert with the sun 25-30° up; no textures, no fog.
"Band-limited" = a Gaussian of half a spacing (in linear light for colour). The oblique view picks levels by stock's
rule on quad centres of a lattice through the vessel, `minDetailDistance` 8, and draws the "ground map" as 2 × 2
box-filtered texels, bilinear, in the finest level that covers the point.

**Limits.** The real cube-face grid varies from 0.64 to 1.27 × the mean spacing and is not a plane; PQS's normals
merge across quad edges; the renderer marches columns (no anti-aliasing). The comparisons are between pipelines on
the same renderer, so these cancel out, but absolute looks will differ from KSP.

---

## 7. Open questions for the owner

**Answered 2026-12-06: "go with recs"** (every recommended answer below holds).

1. **Order:** shading first (ground map, materials, far field), geometry band-limiting only if tests still show teeth?
   *Recommended: yes; the experiment says shading is most of it.*
2. **Ground map size:** N = 512 (7 MB VRAM, about 1.6 s cold start on three workers) or N = 1024 (28 MB, about 5 s on
   four, visibly sharper at 10-20 km)? *Recommended: build for 1024, set the default after step 3's measurements; 512
   on weaker machines.*
3. **Worker CPU:** one background thread steady and up to three at a cold start, with vertex colours shown until the
   map fades in? *Recommended: yes.*
4. **Texture sources:** still generated only, or a small CC0 rock and cliff set (ambientCG or Poly Haven, about 3 MiB a
   family) if generated cliffs do not convince in step 4? *Recommended: generated first; decide CC0 after step 4's
   shots.*
5. **Old surfaces:** steps 1-6 apply to every stored and pinned surface, since their generated heights, colours and
   biomes stay bit-identical (step 6 changes only how coarse quads draw them, never max-level or `GetSurfaceHeight`
   heights); only step 7 is version-gated. *Recommended: yes.*
6. **"True" or "plausible":** should 100 m-10 km show only what the generator makes (the ground map), with new content
   added to the generator in version 5, or should the shader also invent variation (breakup noise, far albedo layer)?
   *Recommended: both, the shader's share kept subtle and tied to materials.*
7. **Strata:** crisp bed lines at every distance (bed table by strata height) or beds only as sharp as the map's texel
   (softer from about 10 km)? *Recommended: crisp, by the bed table.*
8. **Switch:** tie the ground map to KSP's Terrain Detail High and Ultra (as our shader is now), or add a separate
   setting? *Recommended: Terrain Detail only, plus the dev route for comparisons.*

## Sources

- Our code at `p5-plan` 71fecc3: `Pool/PGTerrainMod.cs`, `Pool/SlotTerrainMaterials.cs`, `Pool/GroundMaterials.cs`,
  `Pool/BodyReskinner.cs`, `Pool/ScaledLooks.cs`, `Core/Surface/{TerrainField, SurfaceGenerator, GroundLook,
  GroundTextures, GroundMacro, SurfaceTextures, WrappedCoords}.cs`, `unity/PGShaders/Assets/Shaders/PGTerrainPQS.shader`.
- `landforms-preview` a206959: `Core/Surface/TerrainLandforms.cs`, `TerrainField.cs`, `SurfaceGenerator.cs`,
  `tools/ingame/b6landforms4.py`, `docs/looks-plan.md` B6.
- Stock KSP 1.12.5 decompile (`acs/`): `PQS.cs`, `PQ.cs`, `PQSCache.cs`, `PQSMod_QuadMeshColliders.cs`,
  `PQSMod_UVPlanetRelativePosition.cs`, `PQSMod_AltitudeUV.cs`, `PQSMod_CelestialBodyTransform.cs`.
- Research 15 (P3 terrain), 24 (ground detail), how-it-works §6 and §10, m1-results.
- Screenshots: the owner's (2026-12-06) and `b6landforms4` mesa and rift shots at 6, 40, 400 and 20 000 m.
