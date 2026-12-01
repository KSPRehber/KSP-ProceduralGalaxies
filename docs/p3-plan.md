# P3 plan: any generated system on a full pool

> **Status (2026-12-01): done, steps 0–7.** Results: `docs/p3-results.md`. Research: 15 (terrain), 16 (templates and
> scaled looks), 17 (pool size).

P3 (00-SUMMARY §8): any star the player picks materializes on the pool. Its planets and moons get terrain, scaled-space
looks, atmospheres and biomes generated from the seed, and everything stays valid for KSP.

**Exit** (roadmap, plus the budgets in step 7):
- 100 random systems materialize and validate in game.
- Landed vessels survive a save/load round trip on generated terrain.

The three studies read the game's code and its prefab data. Where they disagree with research 01 or 05, they win.

## What is generated, and what comes from the template
Every body in a foreign system is generated from the seed (galaxy seed → star → system → body), so one seed gives every
player the same galaxy. The home system stays stock.

A slot's **template** is the stock body it is copied from at startup. KSP only builds bodies while the game loads, so a
slot copies a stock body with the right parts (terrain system, ocean sphere, atmosphere shell, gas-giant or star
components) and all its content is overwritten.

- **Generated:**
  - name; radius, mass and gravity; orbit, rotation, tilt and tidal lock;
  - atmosphere: pressure, temperature, depth, oxygen, sky and glow colour;
  - terrain heights, craters, sea level, ground colours and ice caps;
  - the look from orbit and in map view;
  - gas-giant bands, band speeds and colours;
  - star colour, size and brightness;
  - biomes.
- **From the template:**
  - the close-up ground detail (the fine rock and sand textures seen within a few hundred metres), tinted by the
    generated colours;
  - the gas giants' normal and detail-cloud textures;
  - the Sun's surface pattern, recoloured per star;
  - the shaders themselves. Our own shaders are P5 work.

## Where P3 starts
- **Core already has** the system generator (`Core/Systems/`) and the KSP mapper (`Core/Ksp/`). The mapper:
  - scales to KSP units;
  - checks SOI, orbit fit, warp limits, the inverse-rotation threshold and the flying/space altitudes;
  - reports every drop or adjustment as an issue;
  - stores its specs in the save (`BodySpecCodec`, `MATERIALIZED`).
- **Core has no surface model.** Bodies have a kind, radius, mass, albedo, temperature and atmosphere, but no terrain
  parameters, and Core has no noise library.
- **Pool layout v1** has two slots, a ProxyStar (Sun clone) and a planet (Duna clone). Test systems are picked by
  `TestSystems.Find` with `M1Limits` (one planet, no moons).
- **Terrain** is Duna's own PQSMods with one parameter rescaled. The scaled mesh is built from those mods on the main
  thread, in 122–267 ms per body.
- **Atmospheres.** Pressure and temperature curves come from the spec. The latitude, day-night and sun offset curves are
  still Duna's, and `solarDayLength` is still measured against Kerbol (m2-results "Open").

## What the research found
- **Pool size (17).** One million generated systems, measured after mapping.
  - F/G/K systems: p50 8 bodies, p99 29, max 41. All stars: p50 4, p99 22.
  - Moons are always solid. Only the Ocean kind has an ocean, in 3–4 % of systems.
  - The slot count depends on the template split, not the body count. With one atmosphere-capable solid template and
    moons that re-parent to any planet slot, 40 slots fit 99.3 % of F/G/K systems.
  - With today's fixed moon-to-planet slots, the same coverage needs 54–72 slots.
- **Terrain (15).**
  - Stock finds PQSMods by walking the PQS object's children on every `StartSphere`. A subclass of `PQSMod` is picked up
    like a stock one.
  - Stock noise is not cleanly deterministic: `Simplex` seeds from `UnityEngine.Random` into a static table, and several
    mods use native curves and `Math.Asin`.
  - Height must be a pure function of the direction from the centre, because `GetSurfaceHeight` (physics, landed
    placement) calls the same height callbacks.
  - A mod that throws makes the sphere rebuild every frame.
  - Colliders are the rendered quad mesh, so they always match the heights.
  - Biomes can be procedural through a `CBAttributeMapSO` subclass.
- **Templates and looks (16).**
  - The scaled look is fully runtime-settable: shader, textures, rim ramp, fader distances. What a template fixes is
    structure: PQS or not, an ocean sphere or not, an AFG child or not, and the gas-giant and star components.
  - Textures can be built and DXT-encoded on workers; the main thread only uploads them, as stock does for DDS files.
  - Gas giants are coloured by small ramps that can be generated.
  - AFG values derive from a sky colour and the atmosphere depth.

## Bugs in the current code (fixed in step 3 unless noted)
1. **Anomalies on every planet.** Only the "KSC" `PQSCity` is removed, so Duna's 5 anomalies sit on every generated
   planet (16 §1.2).
2. **The atmosphere glow keeps the template's size.** `BodyReskinner` writes the AFG radii, but nothing sends them to
   the shader. The fix is `scaleToApply` plus `UpdateAtmosphere(true)` once the AFG's `Start` has run (16 §5.5).
3. **`cb.afg` stays set when the atmosphere is off.** The flight reflection probe uses any non-null AFG (16 §1.2).
4. **Scaled fader distances are not scaled with the radius** (16 §2.1).
5. **The ocean sphere's radius is not set** by `ApplyPqs` (15 §3.4). Latent until ocean slots exist.
6. **Generated scaled meshes are not freed on Park**, so up to about 56 MB stays held (17 §5).
7. **Incompatible pool version.** A save with another `poolVersion` leaves its foreign vessels on hidden slots
   (17 §6).

## Decisions
1. **Layout v2: 40 slots by archetype, with moons that re-parent.** It is append-only after v1, so slots 0 and 1 keep
   their role, template and parent.

   | Slots | Count | Archetype | Template |
   |---|---|---|---|
   | 0 | 1 | ProxyStar | Sun |
   | 1, 3–9 | 8 | Solid planet | Duna |
   | 2 | 1 | Companion star | Sun |
   | 10–11 | 2 | Ocean planet | Laythe |
   | 12–19 | 8 | Giant planet | Jool |
   | 20–39 | 20 | Moon (re-parented at re-skin) | Duna |

   - **Why not Laythe for every solid slot** (as 16 suggests)?
     - Switching a Laythe ocean off is unverified and fragile: the parent caches its child spheres forever and still
       starts an inactive one (15 §5).
     - Two ocean slots already cover every ocean world in the sample (17 §4).
   - **Why Duna, not Ike, for moons.**
     - 9 % of moons and 21 % of icy moons have an atmosphere.
     - Ike has no AFG, and one cannot be added after spawn (16 §1.2).
     - Airless bodies switch the AFG off and keep the RimAerial shader with `_rimBlend` 0, as stock does for Eeloo.
   - **Why planets before moons.** Every moon slot then has a higher index than every planet slot, so stock updates
     parents before children with no re-sort. The role-agnostic 36-slot layout would need a parent-first re-sort.
   - **Why 40 and not 46.** Misfits lose only small moons once the mapper drops the smallest moons first. A planet is
     lost in at most 0.02 % of systems.
   - **When to freeze it.** Re-run `tools/research/PoolStats` after the mapper changes in step 2, and adjust the counts
     before freezing. The layout is frozen once, in step 3; v2 is the only layout bump in P3.
2. **Terrain is our own `PQSMod` over a Core field.**
   - Each body has one pure function from direction to height, colour and biome. It drives the PQS quads,
     `GetSurfaceHeight`, the scaled mesh, the scaled textures, the biome map and the tests.
   - At injection, every template height and colour mod, every `PQSCity`/`PQSCity2` and every `MapDecal*` is disabled
     with `modEnabled = false`. They are never destroyed.
   - The infrastructure mods stay: CBT, QuadMeshColliders, UVPlanetRelativePosition, MaterialSetDirection,
     AerialPerspectiveMaterial and AltitudeUV.
   - LandControl is disabled, so there is no scatter in P3.
3. **Surface parameters are generated in Core and stored in the save.**
   - A new `SurfaceSpec` per solid body: relief amplitude, crater density, sea level, palette, ice caps and biome
     thresholds.
   - It is drawn from new hash streams keyed by the body's VBID, and derived from kind, radius, gravity, temperature,
     albedo and atmosphere.
   - It is stored with the body spec in `MATERIALIZED`, so a materialized body keeps its terrain inputs.
4. **Terrain output is versioned like generated output.**
   - Landed vessels are saved by latitude, longitude and altitude, so ground that moves under them puts them inside the
     terrain or in the air.
   - Any change to field output bumps `SurfaceGenerator.Version`, which is stored in every `SurfaceSpec`. The golden
     check gains terrain samples, under .NET and Mono. `GeneratorVersion` is not bumped: it feeds every sector hash, so
     bumping it would regenerate the whole galaxy.
   - The noise uses only `+ − ×`, `floor` and integer hashing (`docs/determinism.md`).
   - Scaled textures are cosmetic and stay out of the golden check.
   - After a public release, changing terrain needs a migration that re-seats landed vessels (a P7 rule).
5. **Scaled looks are generated on workers.**
   - Colour (gloss in alpha) and normal maps: 2048×1024 DXT5 for solid bodies, 1024×512 for small moons.
   - Mips and the BC1/BC3 encoder are our own code in Core. The main thread only calls `LoadRawTextureData` and
     `Apply(false, true)`.
   - The scaled mesh heights also come from the Core field, on a worker.
   - **Gas giants:** a generated band pattern (`_CloudPatternTexture`, 2048×1024 DXT1, about 1.3 MiB), band speeds
     (`_MovementTexture`) and the three colour ramps, so giants do not all look like recoloured Jools. Jool's normal and
     detail textures stay shared. Graphics quality 0 gets a baked colour `_MainTex` instead.
   - **Stars:** the Sun clone's material and coronas are recoloured from the blackbody colour.
   - **Lava worlds:** baked dark colours. They cannot glow, because no stock scaled shader has an emission slot (P5).
   - **Rings:** not in P3. Stock has no ring object (P5).
6. **Atmospheres.**
   - The generator adds a sky colour. The mapper derives the AFG values from it, so they are stored with the spec:
     - `waveLength` = 0.475·(1/C)^¼ per channel;
     - `scaleToApply` = 1 + 0.21·depth/R, clamped to 1.005–1.05, with a floor of 1.02 for giants;
     - the rim ramp from the same colour.
   - The temperature offset curves (latitude bias, sun multiplier, axial and eccentricity) come from the generator
     instead of Duna.
   - `solarDayLength` is computed against the body's own star.
   - Scaling `Kr`/`Km` with pressure is a taste value, left at stock.
7. **Biomes come from the same field.**
   - A `CBAttributeMapSO` subclass with a fixed biome list per kind and plain names: Lowlands, Highlands, Craters, Poles,
     Shores and so on.
   - Science stays keyed by slot name; that is a P4 owner decision.
   - This step can slip to P4. Until then, generated bodies show Duna's biomes.
8. **Mapper changes.**
   - `PoolLimits` counts per archetype. An ocean world that overflows falls back to a solid slot without its ocean,
     reported as adjusted.
   - Drop the smallest moons system-wide first, instead of every moon of the outer planets.
   - About 9 % of generated moons are dropped because their atmosphere does not fit inside the SOI. Clamp the
     atmosphere where that keeps the moon, and report it as adjusted.
9. **Companion stars become bodies** in slot 2, for the `Orbiting` layout.
   - They have no light or flare of their own. Flux and panels follow the primary, as in M2.
   - Binary-star flux stays deferred (research 13, option c).
10. **Save compatibility.**
    - **(a) Prefix.** A save whose layout is a prefix of this build's loads as-is, and its version is raised on the next
      save.
    - **(b) Migration, for any other change.** Park every pool vessel by its `PG_BODY` stamp, then re-materialize the
      system on the next Tracking Station visit. Vessels without a usable stamp go to a "lost" list with a message; they
      are never left on an index.
    - **(c) Refusal**, only for saves newer than the build.

## Steps
Each step ends with a commit and its own checks. In-game work uses the Almost-Stock instance and the KSP Agent Bridge,
as in M1 and M2.

### Step 0: in-game probes on the current build
A dev route, `/probe-templates`, logs for the Sun, Duna, Laythe and Jool prefabs and their clones:
1. each PQS's mod stack, and its ocean child's: type, `order`, `modEnabled` and key fields. Also `maxFrameTime`,
   `maxLevel` and `PQS.cacheVertCount`;
2. the terrain shader's name and properties, for `surfaceMaterial` and the four quality materials;
3. the scaled UV longitude origin against the PQS longitude, sampled from the reference mesh's vertices;
4. which channel of `_CloudPatternTexture` the gas-giant shader reads, the ramp axis, and how `_MovementTexture` maps
   to latitude, by setting test textures on Jool;
5. the AFG at twice the radius: does the glow match only after `UpdateAtmosphere(true)`?

**Done when** the UNVERIFIED rows of research 15 and 16 carry the results.

**Done (2026-11-30).** What it changed:
- **One coordinate convention for everything.** The direction is in the body's local frame, with +y north.
  - PQS map coordinates and scaled-mesh UVs both use u = atan2(x, z)/2π and v = 0.5 + asin(y)/π.
  - Stock latitude and longitude are asin(y) and atan2(z, x).
  - The terrain field, the scaled textures and the biome map all take this direction.
- **Bug 2 confirmed.** After a re-skin, the AFG shader still drew Duna's shell (outer radius 55.2 instead of 70.4 scaled
  units). One `UpdateAtmosphere(true)` fixes it.
- **Gas giants.** The shader reads only the red channel of the band pattern, and looks the ramps up along v. Generated
  patterns are single-channel. Jool's swirl map stays, so swirls sit where Jool's do; how band speeds map to latitude
  is left for step 5.
- **New for ocean slots.** Laythe's ocean has `PQSMod_RemoveQuadMap`, which would cut Laythe-shaped holes in a
  generated sea. Disable it.
- **Disable list.** `AltitudeAlpha` (fixed 11 500 m normalisation) and `VertexColorMapBlend` (a Duna colour map) join
  the template mods we disable. Our mod's order is 50: unique, after the transform (0) and before the order-100 group.
- **Terrain shader.** `PQS Triplanar Zoom Rotation`: vertex alpha picks the low, mid and high detail bands, and the
  steep texture follows slope. Our alpha must follow those band limits (`_lowStart` 0 … `_lowEnd` 0.3 on Duna).
- **To check in step 4:** CBT's `deactivateAltitude` is 120 km on Duna and may need scaling with the radius.

### Step 1: Core surface model
- **`Core/Noise/`**, our own code:
  - 3D gradient noise, fBm, ridged noise (no domain warp: not needed so far);
  - craters from a cell search (2 × 2 × 2 cells, see the results below);
  - no allocation per call, no transcendentals.
- **`Core/Surface/`:**
  - `SurfaceSpec` and `SurfaceGenerator`, from `BodyData` and VBID streams;
  - `TerrainField`, from direction to height, colour, height alpha and biome index;
  - true minimum and maximum heights.
- **Kinds:** Rocky, Lava, Ice, Ocean, Moon and IcyMoon. Giants have no surface.
- **Coordinates:** body-local direction, +y north (step 0).
- **Relief** scales with radius and gravity. It is band-limited above about 4× the max-level vertex spacing
  (15 §7), so the collider and `GetSurfaceHeight` agree.
- **Tests:**
  - height bounds hold over 10⁶ random directions;
  - golden terrain samples are added to GoldenCheck and match under .NET and Mono;
  - height plus colour costs ≤ 2 µs per vertex under Mono (net48 benchmark).
- Regenerate the golden file. `GeneratorVersion` stays 1 (decision 4).

**Done (2026-11-30).**
- **Code:** `Core/Noise/` (`GradientNoise3`, `CraterField`) and `Core/Surface/` (`SurfaceSpec`, `SurfaceGenerator`,
  `TerrainField`). `SurfaceSpec.IsValid` lets the plugin reject a damaged spec from a save.
- **Cost:** `Height` 1.18 µs and `Sample` 1.29 µs per point under Mono 6.12, over 970 golden bodies (0.57 / 0.66 µs
  under .NET). Run `--bench-terrain` in GoldenCheck.
  - Craters search 2 × 2 × 2 cells, because a crater reaches at most half a cell.
  - Gradients come from tables, not a switch.
- **Bounds:** the sampled range plus 25 % on each side, with the field clamped to it. Under 0.5 % of points touch a
  bound.
- **Golden file:** 281 new lines; no existing line changed. Mono reproduces them bit for bit.
- **Tests:** 24 new (noise, craters, bounds, consistency, oceans, atmosphere fit, validity).
- **Taste values to review in pictures:** relief per kind, palettes, crater density, accents. They are tables in
  `SurfaceGenerator`.

### Step 2: Core mapper and generator
- Per-archetype `PoolLimits`, the smallest-moon drop policy and the atmosphere clamp (decision 8).
- Sky colour and the AFG values in `AtmosphereData`/`KspAtmosphereSpec`. The temperature offset curves from the
  generator (decision 6).
- **`KspValidator`**, one function that checks every invariant the plugin relies on:
  - radius and GM above zero;
  - SOI above radius plus atmosphere;
  - each orbit inside its parent's SOI, with neighbours' SOIs clear at periapsis and apoapsis;
  - warp limits rising with altitude, and atmosphere curves monotonic;
  - terrain bounds inside the atmosphere and above the core;
  - sea level inside the terrain bounds.

  The mapper runs it. A test runs it on 100 000 generated systems and expects zero failures.
- Re-run `PoolStats`. Add the numbers to research 17 and adjust the slot counts if they moved.

**Done (2026-11-30).**
- **Mapper (`KspMapper.Version` 2).** Mapping changes bump this version, not `GeneratorVersion`.
  - Per-archetype `PoolLimits`. An ocean world with no ocean slot left takes a solid slot without its sea.
  - Every moon is mapped first, then the largest ones are kept.
  - A moon whose SOI has no room for air keeps its surface and loses its atmosphere.
  - Each solid body gets its `SurfaceSpec` and, with air, an `AtmosphereLook` (sky colour, AFG `waveLength` and
    `scaleToApply`). Together they are `KspBodySpec.Appearance`.
  - The frame-switch and space altitudes sit at least 1 km above the highest terrain. On a tiny SOI, the terrain is
    flattened instead.
  - Temperature offset curves (`KspTemperatureOffsets`) for latitude, day, season and orbit keep the mean at the base
    temperature and never drop below half of it.
- **`KspValidator`** checks the rules listed above. It also checks that sibling SOI bands never meet, that thresholds
  sit above the terrain, and the slot counts per archetype. The mapper reports a failure as an `Invalid` issue.
- **Bugs it found on the way, all fixed:**
  - In 11 % of systems an orbiting companion's SOI reached its own star. Such a companion is now a background star.
  - Planets could cross the companion's SOI.
  - On tiny-SOI moons, peaks rose above the space threshold.
  - After retuning, crater presence could exceed 1.
- **`GoldenCheck --validate`:** 125 347 systems from the four golden seeds (678 175 bodies), 0 problems.
- **Golden file:** star, system and region lines are unchanged (all 280 system digests identical). The mapping and
  surface lines changed. Mono matches .NET.
- **Review fixes to step 1** (an independent reviewer):
  - **Biome mask:** a biome is listed only if at least 0.5 % of the sample points fall in it, so none is unreachable.
  - **Rounded ridge crests and softer crater rims.**
    - Mesh-vs-exact height over 70 m segments: median 99.9th percentile 1.5 m. The worst bodies (small cratered
      moons) reach 12 m at the 99.9th percentile and 22 m at single points.
    - Step 4 puts a rover on a rim and a crest.
  - **Crater centres projected onto the sphere**, so every crater shows its bowl. A brute-force 5 × 5 × 5 test
    confirms the 2 × 2 × 2 search.
  - **Safety:** NaN-safe clamp and colours, and stricter `IsValid` (colours, upper limits).
- **Looks retuned from the TerrainPreview tool (`tools/research/TerrainPreview`):**
  - moons are cratered;
  - lava worlds are dark basalt with red-orange channels;
  - icy lineae are visible;
  - polar caps are smaller with ragged edges.
- **Cost:** a full sample costs 1.73 µs mean, 2.18 µs at the 99th percentile and 2.22 µs worst under Mono (0.81 µs mean
  under .NET). That is about 4× cheaper than stock Duna's height-only stack.
  - Craters are the largest part, about 0.25 µs per scale, so scales are capped at 3.
  - Octaves are capped at 7 + 5.
- **For the owner:** some ocean worlds get 1 100–3 400 kPa atmospheres from the generator (Eve has 506 kPa). That is a
  generator taste value.

### Step 3: pool layout v2 in the plugin
- **`PoolLayout` v2:** 40 slots, each with an archetype and a template (decision 1).
- **Injection, per archetype:**
  - strip every `PQSCity`, `PQSCity2` and `MapDecal*` (bug 1);
  - on ocean slots, disable the ocean's `PQSMod_RemoveQuadMap` (step 0);
  - disable the template's terrain mods and add our terrain mod's GameObject;
  - remove `MaterialBasedOnGraphicsSetting` from Jool clones;
  - map the ocean preset name `PGSlotNNOcean` too, in M1's `SlotTerrainPreset` prefix.
- **`SkinApplier`:**
  - match slots by archetype;
  - re-parent moons through `ResolveParent`;
  - show a companion in slot 2.
- **Fixes:** bugs 2–7, and `solarDayLength` against the body's own star.
- **Save compatibility** (a), (b) and (c) of decision 10.
- **A dev switch** truncates the layout, to measure startup cost at 2 against 40 slots. Saves made with it are test
  saves.
- **In game:**
  - startup time and memory at 2 and 40 slots;
  - the M1 hidden-slot soak with all 40 slots hidden: every scene, map view, the Tracking Station, a contract offer, an
    asteroid spawn and CommNet;
  - `pgtest` (a v1 save) loads through the prefix path;
  - a moon is re-parented live between two planet slots, with its orbit line and map hierarchy checked.

**Done (2026-11-30).** All checks in game on the Almost-Stock install.
- **Startup**, against `PG_POOL_SLOTS=2` on the same machine:

  | | 2 slots | 40 slots |
  |---|---|---|
  | Injection | 9 ms | 31 ms |
  | Fix-up | 6 ms | 19 ms |
  | Ready after spawn | 516 ms | 611 ms |

  - About +0.13 s of startup.
  - Memory at the main menu after GC: +26 MB managed and +1 MB Unity native.
- **Injection:**
  - Duna clones lost 5 anomalies each and Laythe clones 2. Laythe's ocean cut-out map is disabled.
  - The 8 Jool clones dropped the material switcher after spawn.
  - Every slot sits at its expected index.
- **The v1 save `pgtest`** loaded through the prefix path: its system was re-applied and 14 pool vessels confirmed. It
  is written back as v2.
- **Materializing:**
  - A 10-body system (giants, moons, companion) applied in 1.3 s; a 19-body one (ocean world, moons with air) in
    2.9 s. Main thread, mostly scaled meshes; step 4 moves those to workers.
  - Moon slots re-parented to the right planet slots, including when switching between the two systems.
  - Every AFG shell matched its body. The ocean slot showed its ocean.
- **Soak:** with 21 hidden slots, every scene, flight, map view, F5/F9 and a main-menu reload ran with 0 errors. No
  parked slot came back.
- **Codec:** every new value round-trips bit for bit, in game and offline (294 bodies). Looks survive save and reload.
  A save written before the codec loads with template looks until the system is re-materialized.
- **Not exercised** (no such save exists): migrating a non-prefix older layout, and refusing a newer one.
- **For step 4:**
  - A stored `SurfaceSpec` from another terrain version, or a materialized body without a surface (pre-P3 test saves),
    needs a policy. Proposal: regenerate it from the VBID and log it; only test saves have such bodies today.
  - Measure in game what bugs 3–6 change: the AFG cleared without air, fader distances, the ocean radius, meshes freed
    on park.

### Step 4: terrain in game
- **`PGTerrainMod : PQSMod`** reads the slot's `TerrainField`.
  - It requests custom normals and the colour channel, but not map coordinates.
  - It has a unique `order` and true height bounds.
  - It must never throw: the field is validated in Core, `OnSetup` falls back to a flat field, and the per-vertex code
    has no throwing paths.
- **CBT `deactivateAltitude`** (120 km on Duna) scales with the radius if the re-skin does not already do it.
- **`maxLevel` grows with the radius.** The preset prefix adds log2(R / R_template), so max-level vertex spacing stays
  near Duna's 70 m.
- **Material:** per-slot copies of the quality materials, chosen after the step 0 shader dump.
- **Scaled mesh** heights come from the Core field on a worker; the main thread only assigns the mesh.
- **Ocean slots:** sea level from `SurfaceSpec`, the ocean sphere's radius, `cb.ocean`, and the fog and AFG ocean
  fields.
- **In game:**
  - µs per quad, timed from `OnQuadPreBuild` to `OnQuadBuilt`;
  - a rover landed on each solid kind;
  - colliders match what is drawn;
  - zero "PQS … Restarted" lines in the log.

**Done (2026-11-30).**
- **Code:**
  - `Pool/PGTerrainMod.cs`, installed at injection with the template's height and colour mods off (infrastructure mods
    kept).
  - `Swap/TerrainPrep.cs`: fields and scaled meshes on worker threads, plus the surface policy below.
  - The `SlotTerrainPreset` postfix shifts the subdivision levels by log2(R / R_template).
  - The ocean flag follows the surface.
- **Surface policy:** a stored surface is used when `IsValid`. Otherwise (saved before P3, or another terrain version)
  it is regenerated from the VBID, with a warning.
- **Coordinates:** stock's `TerrainAltitude(lat, lon)` (through PQS) equals the field's height at the direction built
  from the step 0 convention to within 6e-11 m, at 9 000 points on 5 bodies (dev route `/terrain-at`).
- **Re-skin:** the 19-body system applies in 211 ms (2.9 s in step 3). Its 15 scaled meshes take 42 ms on workers.
- **Levels:** from 6 (56 km moon) to 10 (495 km ocean world). Vertex spacing stays near the template's.
- **Landings** (Bug-E buggy, set down 10 m up, brakes on): 12 of 13 attempts landed and stayed, 0.77–0.94 m above
  the ground, 26/26 parts.
  - Bodies: an ice world (shore), a rocky airless world (a 7.1 km ridge crest, a crater edge), the ocean world (shore
    ×4, highlands), a cratered moon (a 4.7 km ridge), a 56 km icy moon (ridge).
  - On the two low-gravity moons the buggy takes up to a minute to settle.
- **One unexplained loss.** The first ocean-world landing "crashed through terrain" about 7 s after it was set down. It
  arrived straight from another pool body.
  - It did not happen again in 6 further ocean landings, including the same hop.
  - Suspect: the colliders of a freshly activated sphere. Step 7's landed round trips test it again.
- **Save/reload and F5/F9** with the buggy on the ocean world's highlands: 26/26 parts, height changed by 9–11 cm.
  No PQS restarts and no exceptions.
- **Cost per quad:** 800–1 100 µs for the whole quad build (our field, normals, mesh and colliders). The field's share
  is about 225 × 2 µs.
- **Looks:** the ground now uses our vertex colours over the template's detail textures. The scaled textures are still
  Duna's (step 5).

### Step 5: scaled looks and atmospheres
- **Core:** an equirectangular colour, gloss and height grid from the field, normals, mips, and the BC1/BC3 encoder, on
  workers.
- **Plugin:**
  - textures go to `renderer.material`, never a property block;
  - ours are destroyed on re-skin and Park, and the template's are restored on Park.
- **Shaders:** RimAerial for every solid body: `_rimBlend` 0 when airless, a rim ramp from the sky colour otherwise.
- **Giants:**
  - Core generates the band pattern from the seed: latitude bands of varying width and contrast, turbulence along band
    edges, and storms. It also generates the band speeds and the three colour ramps.
  - The plugin sets the textures on the material, and the speeds through `GasGiantMaterialControls`' property setters
    (it caches them in `OnEnable`).
  - A baked colour `_MainTex` for graphics quality 0.
- **Stars:** recolour the material and the coronas.
- **AFG:** `waveLength`, `scaleToApply`, then `UpdateAtmosphere(true)`.
- **In game:**
  - a screenshot per kind, for the owner's review of looks;
  - main-thread time per texture;
  - memory per body.

**Done (2026-11-30).**
- **Core:**
  - `Imaging/Dxt`: our own BC1/BC3 encoder with full mip chains in Unity's raw layout.
  - `Surface/SurfaceTextures`: colour and gloss, and the normal map packed (255, y, y, x); water by depth on ocean
    worlds.
  - `Surface/GiantLook`: a one-channel band pattern and three colour ramps.
  - Under Mono: 2048×1024 surface maps in 0.34 s, 1024×512 in 0.08 s, bands in 0.11 s (rows in parallel).
- **Plugin (`Pool/ScaledLooks`):**
  - A system appears at once; each body's textures are built on a worker and swapped into `renderer.material` when
    ready.
  - Airless bodies lose the rim; bodies with air get a rim ramp in their sky colour.
  - Giants get the pattern and ramps on the gas giant shader, or baked bands at graphics quality 0.
  - Stars are recoloured from their blackbody colour (surface and coronas).
  - Park restores the template's values and frees our textures.
- **In game** (the 19-body test system):
  - Every texture was in place within about 1 s of the system appearing.
  - Main-thread upload: 9.7 ms in total for 18 bodies.
  - The ocean world shows blue seas, continents and polar ice. The rocky world, the icy and the grey moons show their
    own maps. The three giants are banded (two pale gold, one cyan). The 2 952 K star is orange.
- **Memory:** 5.3 MiB per body with 2048-wide maps (radius ≥ 450 km), 1.3 MiB at 1024, about 1.4 MiB per giant. The
  test system holds about 28 MiB of generated textures.
- **Not checked yet:**
  - the graphics-quality-0 path for giants;
  - which way `_MovementTexture` runs (Jool's band speeds are kept);
  - the `_rimColorRamp` v axis (the ramp does not vary with v);
  - the hot Jupiter emissive multiplier;
  - lava and rocky-with-air looks in game.
- **Taste, for the owner:** band contrast (subtle now), star colour strength, water colours, normal-map strength.

### Step 6: biomes (may slip to P4)
- `PGBiomeMap : CBAttributeMapSO`:
  - `GetAtt` is overridden;
  - `Attributes[]` has `displayname` filled;
  - `CompileToTexture` returns a small generated texture.
- **In game:** a science experiment in two biomes reports both, and the biome map cheat shows the map.

**Done (2026-12-01).** `Pool/PGBiomeMap.cs`, a `CBAttributeMapSO` subclass per slot, built from the same field:
- `GetAtt` answers exactly from the field.
- `Attributes` lists the biomes that occur on the body (biome mask, step 2), with display names set by hand.
- A 512×256 biome texture in stock's layout backs the pixel paths (`CompileToTexture`, the debug overlay). Its grid is
  computed on the workers with the scaled mesh.
- Park restores the template's map and destroys ours.
- **In game:** science's own lookup (`ScienceUtil.GetExperimentBiome`) gives the field's biome at all 9 000 grid
  points on five bodies (0 mismatches), and each map lists exactly its body's biomes.
- **Owner decision, unchanged:** science stays keyed by slot name, so biomes of the same name in different systems
  share science (P4).

### Step 7: any star; exit tests
- **Materialize any star.**
  - The debug window and the bridge route `/materialize {star | random seed}` take any star.
  - `TestSystems.M1Limits` goes away.
- **Core test:** 100 000 systems are generated, mapped, validated and assigned to layout v2, with zero validation
  failures. Coverage matches research 17.
- **In game, `p3soak.py`:**
  1. **100 random systems**, a fixed list from a seed:
     - 60 F/G/K and 40 others, covering a white dwarf, a brown dwarf, a companion, an ocean world and the largest
       system;
     - each is materialized in the Tracking Station;
     - `/status` checks every shown slot against its spec: radius, GM, SOI, atmosphere, ocean, parent and orbit;
     - the run records exceptions, PQS restarts, time per swap, and memory after GC every 10 systems.
  2. **Landed round trip on 6 generated bodies:** an airless moon, a rocky world with an atmosphere, an ice world, an
     ocean shore, a high-relief small moon and the largest solid body.
     - Land, set the brakes, save, go to the main menu, reload, and quickload with F9.
     - Height and part count must be as before.
  3. **Flight in 2 systems:**
     - orbit a giant;
     - aerobrake through a generated atmosphere and compare pressure and temperature with the curves;
     - check map view.
- **Budgets:**
  - **Re-skin:** ≤ 1 s of main-thread time for a p99 F/G/K system. Worker time is reported too. Today's estimate is
    3 s.
  - **Startup:** at most 1.5 s more with 40 slots than with v1.
  - **Memory:**
    - 20 swaps between two large systems grow no more than stock does per scene change (M1: 18 MB per round trip, with
      or without the mod);
    - textures take about 5.3 MiB per solid body at 2k.
  - **Terrain:** `PGTerrainMod` ≤ 2 µs per vertex, about 0.45 ms per quad.
- Results go in `docs/p3-results.md`.

**Done (2026-12-01).** Full results in `docs/p3-results.md`; test scripts in `tools/ingame/`.
- **Any star:** `/materialize {star}` and the debug window take any star.
- **Soak:** 100 of 100 systems clean (1 043 slots, 760 solid bodies).
- **Re-skin budget:** missed at first (p99 2.1 s for F/G/K systems), then met at p99 525 ms after five changes:
  - biome pixels are written on a worker;
  - the biome grid no longer blocks the apply;
  - one collider-guard rebuild per system;
  - texture jobs start after the apply (their allocations set off Mono collections mid-apply);
  - the reference mesh arrays are read once.
- **Memory:** no growth over 20 swaps of two 31-slot systems.
- **Landed round trips:** a stock behaviour dropped reloaded landed vessels through generated terrain. Max-level quads
  stored under `LocalSpace` do not turn with the body while the frame is inertial after a load. It was step 4's
  unexplained loss. Fixed by `StockFixes/StoredQuadResync` (pool bodies only), checked A/B in one session.
- **Flight:** pressure within 0.02 % of the stored curve from 70 km down to 3.6 km; a giant orbit; map view.
- **Open:** whether stock landers drift the same way (the fix leaves stock bodies alone).

## Owner input
I chose defaults so work can start. Each one is a constant or a table, easy to change later:
- **Taste:** palettes and relief per kind, crater density, sky colours, gas-giant bands. Reviewed from step 5 screenshots.
- **Texture size:** 2k for solid bodies (about 80 MiB for a 15-body system). A setting could offer 1k or 4k.
- **Pool size:** 40 (99.3 % of F/G/K systems). 46 slots would fit 99.94 % at about 6 more clones.
- **Biome names:** plain and the same in every system.

## Not in P3
- Travel between systems, parked vessels per system and save keying (P4).
- Scatter, lava glow, rings, generated ground detail textures, shader bundles (P5).
- Science and progress keyed per system, contracts in foreign systems (P4 owner decisions).
- Binary-star flux, M2's star-light taste values.
