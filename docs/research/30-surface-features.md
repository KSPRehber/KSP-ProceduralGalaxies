# Research: surface features for generated exoplanets

Written for the owner's request of 2026-12-09: "Can we start an investigation on surface features of planets, and plan
an ultracode session to be executed later, to add as many feature generation systems as possible to exoplanets? [...]
exoplanets repeat each other very much when we think about having +300B of them." The request names terrain features,
what does not work with what, the details of each feature, features that make sense together (for example clouds whose
density, colour and size follow the atmosphere and the fluid cycle), mountains, continents, very rare life, and geysers
and volcanoes that switch between active and dormant.

This report is the evidence base for that session. It merges eight research notes written for it on the same day, adds a
catalog of feature generators with IDs, and sets the rules and the measurements the session must meet. Read-only
research: no code was changed, nothing was built and KSP was not run. The build plan is `docs/surface-features-plan.md`.

**Revised after review (2026-12-09).** Three reviews (science, feasibility, completeness) checked the first draft. Their
fixes are folded in: decision rules recalibrated to the generator's real ranges (ice shells, dead lids, damped
eccentricity, parent-locked seasons, partial pressures, Pluto-class volatile air, the Venus gate, the runaway test, icy
crater transitions, radiogenic heat, airless volatile stability); a versioning model that pins what parked vessels
stand on; derived values stored in `SurfaceSpec`; a re-baselined cost model with cheaper substitutes; seam-free blends;
one size-scaling rule; collision-based variety targets with per-class and per-system rows; per-body feature budgets; a
rarity ledger and anomaly table; and twenty new catalog entries (§4.15). Review issues not taken are listed with
reasons in the plan's appendix.

## Sources and method

- **Code:** branch `surface-features-plan` at 68ad8d6 (identical to main). Paths are relative to `src/`: Core =
  `src/ProceduralGalaxies.Core`, plugin = `src/ProceduralGalaxies`. `file:line` refers to that commit.
- **Notes** in the investigation folder `test-output/surface-features-2026-12-09/` beside the repo (not in git):
  - `notes-code-terrain.md`: a code map of the surface generator (inventory, pipeline, cost, versioning, extension points).
  - `notes-code-planet-model.md`: every star, planet and moon variable, the KSP mapping, 25 derived state variables and a
    census of 40,000 generated systems (program and output in `census-planet-model/`).
  - `notes-variety-audit.md`: measured variety over 67,454 generated and mapped solid bodies (tool, CSV, contact sheets and
    the re-run command in `variety-audit/`). Cited below as [audit].
  - `notes-tectonics-volcanism.md`, `notes-surface-processes.md`, `notes-atmosphere-clouds-fluids.md`,
    `notes-exotic-and-life.md`, `notes-procgen-techniques.md`: science and technique surveys with numbered web sources.
- **Markers:** [GK] general knowledge not checked against a source in this pass; *taste* a game choice; *design* our
  proposal; [estimate] a number to be measured; UNVERIFIED something only code or an in-game test can settle. Source
  tags point to §10: T tectonics and volcanism, P surface processes, A atmospheres and fluids, X exotic worlds and
  life, G procedural techniques, M planet model. A tag with a word and a card or section number, such as
  [tect. M1] or [atm. §5], points into a notes file: tect., surf., atm., exotic, procgen, code-terrain and
  code-planet-model; [audit] is the variety audit.
- **Licences:** no GPL/LGPL code was read for copying; Parallax and the owner's Looks-Volumetric files were not read; the
  MPL-licensed erosion-filter code is cited for its published description only.

---

## 1. Summary

### 1.1 What repeats today, and why

The galaxy holds about 289 billion solid bodies (85.8 billion stars × 3.37 mapped solid bodies per system). The audit
generated and mapped 67,454 of them exactly as the plugin does, from 20,000 systems drawn uniformly per star over four
galaxy seeds [audit]:

| Level | What a "look" includes | Effective looks (2^H) | Most common look |
|---|---|---|---|
| L1 | body kind × surface style | 12.6 (18 classes, 3.65 bits) | Rocky/Classic, 17.4 % |
| L2 | L1 + ocean, polar caps, cloud kind, glow | 41 | 10.2 % |
| L3 | L2 + mountains, crater regime, 9 large-feature flags | 836 (9.71 bits; 4,084 seen) | 1.95 %, about 5.7 billion bodies |
| L5 | L3 + colour seen from orbit, relief, water, cloud cover | 4,423 | 0.5 % |

- **What a player meets.** Counted by collisions (1 / Σp², the number a player effectively draws from), L3 has only
  **292** looks: among 1,000 random bodies about **1,710 pairs** share an L3 look. **7.0 %** of systems already hold two
  bodies with the same L3 look (0.59 % of sibling pairs). Inside the big classes it is worse: Moon/Classic has 16.5
  collision-effective looks, IcyMoon/TigerStripes 13.0 (`variety-audit/scripts/collisions.py`, output
  `collisions-v4.txt`).
- **Seven archetypes cover 84.3 % of bodies:** the grey cratered airless ball (31.8 %), the rust-orange cratered world
  (13.5 %), the white icy cratered ball (12.8 %), the same orange haze ball (11.9 %), the same pale overcast deck
  (9.5 %), the yellow sulfur world with glowing spots (4.9 %) and the visible ocean (0.3 %).
- **Liquid and life are almost absent:** full-cover clouds hide the surface of 21.4 % of bodies; visible oceans are
  0.3 %, oxygen worlds 0.06 %, and nothing is alive.
- **Twins everywhere:** 99.6 % of bodies have a near-twin within one unit of the look-alike distance even among 67,000.
  15.5 % break their own physics (frost on 500 K sulfur worlds, Venus decks below 200 K, polar caps above 300 K, glowing
  lava on cold moons with no tidal heat).

Why:
1. **One switch.** The style draw picks ground textures, rocks and palette (normalised mutual information 0.91-1.00),
   so those add no variety of their own.
2. **One relief recipe.** Every solid body is fBm continents, ridged ranges on the high ground and a three-scale crater
   field. About 30 random scalars change sizes, not character. Colour, biomes and ground textures all follow the height
   band.
3. **Short palettes.** Inside a style, colour lies on a line between two fixed triplets; all bodies together fill only
   370 CIELAB cells seen from orbit. Polar, seabed, water and glow colours are global constants.
4. **Unused physics.** Star age, metallicity, star type, rotation, tilt, tidal heating, the parent body and composition
   never reach the surface; the measured dependence is flat. Given kind, air and a 50 K temperature band, the joint
   entropy of the choices falls only from 11.4 to 7.4 bits: two thirds of the variety is dice.
5. **Clouds are a lookup table** of pressure and temperature: 5 kinds, only coverage varies inside a kind, and a third of
   worlds with air get a Venus-style deck whatever their temperature.

### 1.2 What this report adds

- **A planet state layer** (§3, PS-01 to PS-28): heat flow from radioactivity and tides, tectonic regime, surface age,
  volatile inventory and phase, climate and circulation, seasons, magnetic field, stellar activity, habitability and an
  archetype. All are pure functions of values the generator already makes, plus new tagged hash streams. The state is
  an input to `SurfaceGenerator.Generate`, frozen per surface version; the few values terrain needs are written into
  `SurfaceSpec`. Generated systems never change.
- **A catalog of 202 feature generators** (§4, SF-01 to SF-202) in 15 groups. Each entry gives needs, sizes with
  gravity scaling, rarity, conflicts, the KSP channel that draws it, the technique, the cost and the version it bumps.
- **Consistency rules** (§5) for clouds, hazes, sky, liquids, fluid-cycle landforms, relief, activity and life, ending in
  30 forbidden combinations to turn into tests; **a compatibility matrix** (§6); **a time engine** for active features
  (§7); **a variety model with per-body budgets, a rarity ledger, an anomaly table, a scorecard and a build order**
  (§8); **risks and owner decisions** (§9).
- **Scope:** solid bodies. Gas giants are out of scope for this session (SF-132 stays optional and unmeasured); the
  audit measured solid bodies only.

### 1.3 Recommendation in brief

1. **Measure first.** Make the audit repeatable at 1 M bodies, freeze the look keys (L3-v4 and L3-v5, §8.5), re-baseline
   the terrain cost with interleaved A/B runs, and record version 4's scorecard (§8.6).
2. **Pin what parked vessels stand on** before anything else changes: store the mapper version with parked systems,
   or forbid mapper changes that reach `Generate` (§3.5).
3. **Build the state layer** with no visible change (the golden files stay as they are, which proves it). Project the
   regime, archetype, cloud and haze shares on the audit sample, and fix the rules until the projected shares match
   §3.3. Then spend it where the bodies are: 66 % are airless and 85 % are rocky planets, moons or icy moons.
   Surface-age units, crater populations and gravity-scaled crater shapes, provinces, base-relief recipes, composition
   palettes and a dead-lid variety plan change almost every body.
4. **Then the rest, in order:** regimes (heat-pipe, Venus-like, stagnant lid, ice shells, cold volatiles), the
   atmosphere and cloud rules, plates and continents for the few mobile-lid worlds, a hydrology map, activity visuals
   and rare life.
5. **Respect the budget.** Start with spec-level, cap-gated and colour features; add global per-vertex terms only after
   a measured cost walk, through cheap substitutes (shared noise values, lattice searches, a per-body candidate cube
   map) and a per-wave µs allowance.
6. **Bump versions rarely.** One `SurfaceGenerator.Version` bump per merged wave, because every shipped version stays in
   the code for pinned saves.

Targets (§8.6): same-L3-v5 pairs among 1,000 random bodies from 1,710 to at most 50; no repeated look inside a system;
every class holding 2 % of bodies at 100 or more collision-effective looks; the top look under 0.25 %; consistency
flags from 15.5 % to under 0.5 %; field cost within the per-wave allowances (mean +0.25 µs and p99 +0.6 µs in all,
§8.6).

---

## 2. What exists today

### 2.1 One field, one spec

- **The field.** `TerrainField` (Core `Surface/TerrainField.cs`, `TerrainLandforms.cs`, `GroundMaterial.cs`) is an
  immutable, allocation-free function of direction. It gives height, vertex colour, height band, biome, glow and
  ground-material weights. PQS (plugin `Pool/PGTerrainMod.cs`, mod order 50), `GetSurfaceHeight`, the scaled mesh and
  maps, the biome map, the ground map, the galaxy-map globes and scatter all call it.
- **The spec.** `SurfaceGenerator.Generate` (`Surface/SurfaceGenerator.cs:93-228`), called by `KspMapper.MapBody`
  (`Ksp/KspMapper.cs:370`), makes 23 draws from stream 5 of the body hash in a fixed order (`:107-132`, the last being
  `lakeRoll` at `:132`). It stores a small `SurfaceSpec` in the save (plugin `Persistence/BodySpecCodec.cs:105-163`).
  Features are placed again from the surface seed each time; only counts and sizes are stored. `Version` is 4 (`:24`),
  `MinSupportedVersion` 1 (`:50`).
- **Terrain is a function of the spec alone.** `new TerrainField(spec)` is built at about 20 sites (`TerrainPrep`
  twice, `ScaledLooks`, `MapWorker` globes, the ground-map bench, the golden digest, the previews). `GroundLook`,
  `CloudLook` and `Rocks` are derived from the stored spec with nothing else saved. Anything new that terrain reads must
  therefore live in the spec.
- **Height order.** `TerrainField.Raw` (`TerrainField.cs:332-370`) builds height in a fixed order: continents, ridged
  mountains, basins, volcanoes, canyons, older landforms (mesas, rifts), craters, younger landforms (dunes, vents, rayed
  craters, lava lakes), then a clamp.
- **Colour order.** `Evaluate` (`:230-305`) builds colour as a low-mid-high lerp by height band, then the accent, feature
  colours, mottle, polar cap, seabed and lava-lake colour. The `Marks` struct (`:311`) carries each feature's presence
  from height to colour, biome and material at no extra sample cost.

### 2.2 What it generates

| Generator | Today | Where |
|---|---|---|
| Continents | Isotropic fBm, base frequency 1.4-3.2, 3-7 octaves, finest ≥ 400 m; no warp, erosion or plates | `TerrainField.cs:336-338` |
| Mountains | Ridged multifractal where the continent value passes a threshold; chance by kind 0.25-0.8 | `TerrainField.cs:340-352` |
| Craters | Up to 3 `CraterField` scales (cells 2.4, 7.2, 21.6), one per cell, one bowl profile; presence × 0.6 at 1-10 kPa, × 0.3 above | `Noise/CraterField.cs`; `SurfaceGenerator.cs:161-167` |
| Polar caps | Start latitude from T_eq bands; fixed colour (0.92, 0.94, 0.97) | `SurfaceGenerator.cs:289-305` |
| Ocean | Ocean kind in an ocean slot only (2 per pool group); sea level at the 0.45-0.8 height quantile (Archipelago 0.85-0.93); Laythe's stock water | `SurfaceGenerator.cs:134-137`; `KspMapper.cs:123-132`; plugin `Pool/BodyReskinner.cs:749` |
| Styles | 9 styles, 18 kind/style looks, picked by one roll against T_eq and air thresholds | `SurfaceGenerator.cs:311-338` |
| Palettes | Two fixed triplets and one accent per look; tone, ±5 % hue, brightness from albedo | `SurfaceGenerator.cs:555-654` |
| Large features (B3) | Shield volcanoes with calderas (≤ 5), impact basins (≤ 3, none at ≥ 1 kPa), canyon systems (≤ 2) | `SurfaceGenerator.cs:346-386`; `TerrainField.cs:372-611` |
| Landforms (B6) | Dune seas, mesa fields, rift valleys, rayed craters, icy vent fields, caldera lava lakes | `SurfaceGenerator.cs:405-493`; `TerrainLandforms.cs` |
| Biomes | 17 categories, names per kind and style; names feed science subject IDs | `TerrainField.cs:26-55, 757-823` |
| Glow | 4 sources, static, one colour for the whole galaxy (`LavaColor`) | plugin `Pool/PGGlowMod.cs:24` |
| Ground | 12 shared texture families, 4 slots and 4 material channels per body, chosen by style | `Surface/GroundLook.cs:185-241` |
| Scatter | 3 stock boulders, 2 pebble clumps, 9 rock meshes shared by all bodies | `Surface/ScatterRules.cs:46-74`; `Surface/Rocks.cs` |
| Clouds | 5 kinds chosen by pressure and temperature (`CloudLook.Version` 2) | `Surface/CloudLook.cs:94-134` |
| Sky colour | 7 branches over 3 molar masses (`AtmosphereLook.Rules` 2) | `Surface/AtmosphereLook.cs:55-92` |

### 2.3 The planet model, and how little of it the surface reads

- **What exists.** `BodyData` (`Systems/Records.cs:82-125`) holds kind, mass, radius, albedo, T_eq, orbit (a, e, i),
  rotation, tilt, tidal lock, rings, moons and an atmosphere (pressure, surface temperature, molar mass, adiabatic index,
  scale height, oxygen). The system holds age (`Systems/SystemGenerator.cs:40`), [Fe/H] (`:41`), the star's mass,
  luminosity, temperature and kind, the frost line and the habitable zone.
- **What the surface reads.** `SurfaceGenerator` reads only kind, T_eq, albedo, the oxygen flag, the KSP radius, gravity,
  pressure and atmosphere depth, `allowOcean` and the span limit. Age, metallicity, star type, rotation, tilt,
  eccentricity, tidal lock, the parent, insolation, density and molar mass are never read.
- **Generated facts that constrain features.** These are fixed, because `GeneratorVersion` never moves:
  - Composition is three molar masses (`SystemGenerator.cs:287`): 0.044 ("CO2") only above 10 bar, 0.028 ("N2") when
    T_eq < 200 K, 0.029 otherwise. Oxygen appears only on 8 % of Ocean-kind planets. Moons never get oceans or oxygen
    (`SystemGenerator.cs:246` passes `inHabitableZone: false`).
  - No rocky planet is heavier than 2 Earth masses (`SystemGenerator.cs:317`): those are MiniNeptunes with no surface.
  - Tidal lock is `a < 0.15 AU × (M★/M☉)^(1/3)` (`:183`): 50 % of planets and 99 % of moons are locked. With
    `MainSequenceLuminosity` (`Astro/StellarModel.cs:14-20`) the whole habitable zone lies inside that distance only for
    stars below about 0.13 M☉, and its inner edge up to about 0.25 M☉ (my arithmetic; the exotic notes' "every M-dwarf
    habitable-zone planet is locked" is too strong). 84 % of locked planets keep a tilt above 10°.
- **The KSP mapping** (Stock profile, `Ksp/ScaleProfile.cs:13`): radius × 0.1 with real gravity (density × 10), day
  × 0.25 for unlocked bodies, planet years about × 0.29, atmosphere height × 0.6. KSP ignores tilt (plugin
  `Pool/BodyReskinner.cs:255`), but the season term of the temperature curves uses it (`Ksp/TemperatureOffsets.cs:28`).
- **Census of 40,000 systems** [code-planet-model §3]:
  - 56 % of cloud decks sit on worlds colder than 170 K.
  - 22 % of planets with air and 77 % of moons with air hold more nitrogen pressure than nitrogen can hold at their
    temperature.
  - 3,497 non-ocean rocky planets have a pressure and temperature that allow liquid water, and 12,848 planets pass a
    liquid-methane window, yet nothing draws water or hydrocarbon lakes on them. The methane count used the total
    surface pressure; methane is a trace gas, so its partial pressure decides (§5.2), and the real count is probably
    much smaller. Re-run it with partial pressures in wave 0 before quoting it.
  - The hydrogen, thin-CO2 and mid-CO2 sky branches are never reached (0 of 38,487 solid planets with air).

### 2.4 Constraints every new feature must meet

1. **Pure function of direction.** Height depends only on direction and the spec; only `+ − × ÷`, `Math.Floor`,
   `Math.Sqrt` and `DetMath`; no allocation, state or exceptions. Heights never depend on time: landed vessels are saved
   by latitude, longitude and altitude.
2. **No per-vertex head-room.** The P3 figure for `TerrainField.Sample` was 1.73 µs mean and 2.18 µs p99 under Mono,
   before the B3 and B6 landforms. A re-run of `GoldenCheck --bench-terrain` on the v4 golden bodies (net48 under Mono
   6.12, by the feasibility review) gives 2.10-2.25 µs mean and 2.9-3.7 µs p99 pinned to one core, 2.09-2.45 µs and
   3.0-4.45 µs unpinned; run-to-run noise is about ±3 % on the mean and ±12 % on p99, as large as the old +10 % and
   +20 % gates. In game, texture-plan step 0 measured 2.0-4.8 µs, 5.3-5.7 µs at mesa spots. A PQS quad takes 1.4-2.3 ms
   against a 0.45 ms target, and a second field sample per vertex is ruled out (`docs/texture-plan.md:481-483`).
   - **Unit costs** (Mono micro-benchmark of the same `GradientNoise3`, `CraterField` and `DetMath` code, feasibility
     review): one noise octave 0.05 µs; a 3-component warp of 2-3 octaves 0.31-0.46 µs; the nearest two of 40 seeds
     0.20 µs; one crater scale 0.43 µs (the code comment says 0.25); `DetMath.Pow` and `Cbrt` 0.11-0.12 µs each.
   - The landform pattern costs +0.1 to +1.1 µs inside a feature's cap and at most +0.15 µs averaged over the sphere.
     Its cap test costs about 5 ns per instance at every vertex, so kinds with many instances need a lattice or bucket
     search (§4.0).
3. **Versions are forever, and only the surface version is pinned.** Terrain, colour and biome changes bump
   `SurfaceGenerator.Version`. Every version from 1 up must evaluate bit-identically, because systems with parked vessels
   regenerate at their pinned version (plugin `Persistence/SurfacePins.cs:16-38`). New draws are appended after
   `lakeRoll` or taken from new streams. `IsValid`, the codec, `Equals`, `Scaled`, `ToString` and the golden digest must
   learn each new field, and `GoldenCheck --validate` must report 0 problems.
   - **The mapper is not pinned.** Parked systems are not read from the save: `SystemLoader.Prepare` and `LoadNow` call
     `TestSystems.Regenerate`, which runs `new KspMapper(..., surfaceVersion).Map` with the current mapper.
     `KspMapper.Version` (5 today) is never saved. So any mapper change to `Generate`'s inputs (radius, `GeeAsl`,
     atmosphere depth and pressure, the SOI-derived span, `allowOcean`) or to slot assignment moves or removes ground
     under parked vessels, even at a pinned surface version.
4. **Relief limits.** The total span must stay under 0.6 × atmosphere depth and under the SOI-derived span
   (`KspMapper.cs:368`). Crater radius ≥ 300 m (a 200 m crater left the collider 27 m off), so a 4th crater scale needs a
   KSP radius of at least 243 km, a 5th 729 km and a 6th 2,187 km. Octaves finer than 400 m are dropped.
   - **Vertex spacing is not fixed.** `maxLevel` comes from each slot's template (research 15 lists L7-L10), so the
     finest spacing is about πR / (2 · 2^L · 14): 70 m on small bodies, about 165 m on a 1,500 km (KSP radius) body in an
     L10 slot. The 300 m and 400 m rules under-sample large bodies; new features use a conservative spacing for their
     radius and slot, or the injector sets `maxLevel` per radius.
5. **Liquids.** There is one sea, at height 0, only on Ocean-kind bodies in an ocean slot, drawn and floated by Laythe's
   stock ocean. Any other liquid can only be painted: flat, glossy terrain with no buoyancy, as lava lakes are today.
   `KspValidator` checks only `MinHeightM < 0 < MaxHeightM` for an ocean (`Ksp/KspValidator.cs:70-80`), which a global
   ocean meets through the bound margin, so a waterworld needs no islets for the validator.
6. **Shader slots.** The ground shader has 4 family slots and 4 material channels per body, all in use. UV4 carries glow
   and wrapped coordinates; colour alpha carries the band.
7. **Glow** is a static mask with one global colour.
8. **Biomes** are appended, never reordered, and use letters and spaces only. Any biome change alters science subject IDs.
   `BiomeMask` is an `int` (`SurfaceSpec.cs:187`) with 17 categories today; `Has()` tests `1 << (int)c` and
   `AllBiomes = (1 << CategoryCount) − 1`. C# masks shift counts to 5 bits, so at 31 categories the constant overflows
   and at 32 `AllBiomes` becomes 0 while category 32 aliases `Water`. Only about 14 more categories fit. The first bump
   that adds categories widens the mask to `long` (with a codec path that still reads old `int` masks and `IsValid` per
   version), or new features reuse existing categories with names per kind. Each biome also adds science, so biomes per
   body need a budget.
9. **No axial tilt in KSP**, so seasons can only be painted.
10. **Threads.** Unity objects are touched on the main thread only; Core has no Unity references and stays
    net48-compatible. Not all Core work is off the main thread: `Generate` runs on the main thread in
    `SystemLoader.LoadNow`'s one-frame path, and `TerrainField` is constructed one body at a time in
    `TerrainPrep.Prepare` on the main thread (the `SkinApplier` path). Anything heavy in the `TerrainField` constructor
    or in `Generate` stalls those frames; `MapWorker` pays it for every globe and `GoldenCheck --validate` for about
    545,000 bodies.
11. **Licences.** No GPL/LGPL code, nothing from Parallax or the owner's Looks-Volumetric files, and MPL code
    reimplemented from its description only.

---

## 3. The planet state layer

Every feature below reads one shared, physically derived description of the body. That shared description is what keeps
features consistent with each other (clouds that match the air, volcanoes that match the heat), and it is where most of
the new variety comes from: the inputs differ between bodies, the dice do not have to.

### 3.1 How to add it without changing generated output

1. **Never add a draw to `SystemGenerator`.** Planet draws are conditional (rotation only when not locked, rings and
   names), and one moon `Draw` runs across all moons of a planet, so an inserted draw would shift every later moon. Both
   feed the golden system digest.
2. **Compute it in a new pure Core module.** A suggested name is `Surface/PlanetState.cs`:
   `PlanetState.Compute(StarSystemData sys, body id, int surfaceVersion)` using `DetMath` only.
   - **Generated data only.** It reads `sys.Planets` and each planet's `Moons` (`pData.Moons`) in fixed id order, never
     the mapped or dropped lists, `PoolLimits` or slot assignment. Moons are dropped after `MapBody` has generated their
     surfaces, and `MapWorker` maps with `PoolLimits.Default` while loads use `PoolLayout.Limits`, so anything that read
     mapped lists would make terrain depend on the pool.
   - **Frozen per surface version.** Every formula a shipped surface version reads is frozen with that version; there is
     no independent state version for terrain inputs. Tuning a formula (for example the eccentricity calibration) means
     a new surface version, with the old formula kept behind the gate.
   - `SurfaceGenerator.Generate` receives only `BodyData` and `KspBodySpec` today; `KspMapper.Map` has the system and
     the parent's data (`pData`, `KspMapper.cs:199-206`), so the context is plumbed from `Map` through `MapBody`.
3. **Take new randomness from new tagged streams.** Use a body-level base on `SystemGenerator.BodyHash` in the house
   style of `SmallBodyGenerator`'s "SMALL" (for example "PLANST" plus sub-streams), and a system-level base on
   `StarRecord.SystemSeed` for traits such as the C/O ratio. Tagged bases avoid hunting for free small stream numbers.
4. **Write what terrain needs into the spec.** The state is an input to `Generate`, not a second stored object that
   terrain reads. `Generate` writes the few derived values terrain and looks need into `SurfaceSpec` sub-objects, the
   way `FEATURES` and `LANDFORMS` work: regime id, unit centres and ages, the substellar, sub-parent and apex unit
   vectors, per-feature wind directions, liquid kind and fill level, climate coefficients, life tier and pigment.
   - Each field gets `IsValid` checks per version, a codec entry where a missing node means none, `Equals`, `Scaled`
     and the golden surface digest. `TerrainField` stays a function of the spec alone (§2.1).
   - Cosmetic looks built later (`CloudLook.For`, `ScatterSky.For`, `GroundLook`, `MapWorker`) read those fields, or a
     minimal stored block of cosmetic inputs (cloud species, haze, sky class) beside them.
   - Adding stored values to `KspBodySpec` changes the mapped digest, so the wave that introduces them is a
     `KspMapper.Version` bump with the golden file regenerated, not a "state version".
5. **Never contradict a stored physical value.** Kind, pressure, temperature, molar mass, oxygen, the ocean flag, radius
   and gravity are given; the state *explains* them. Where they are implausible, it picks the most plausible reading
   (§3.4). Internal corrections (the damped eccentricity of §3.3, a look-only greenhouse temperature) stay inside the
   state and are never written to `BodyData` or `KspBodySpec`.
6. **Use real values for physics and KSP values for drawing.**
   - Heat, climate and circulation use real `BodyData`: real rotation (not KSP's 0.25 ×), real radius and density.
   - Sizes drawn on the terrain use `ksp.RadiusM` and `ksp.GeeAsl`.
   - Anything periodic on screen uses KSP time from the stored spec.
7. **Version by consumer** (§3.5). Pinned bodies at surface versions 1-4 never read the state.
8. **Cost:** O(1) per body on the mapping worker. Nothing is precomputed for the 300 billion.

### 3.2 State variables

Inputs are existing fields only. "Draw" says whether a new tagged-stream draw is needed.

| ID | Variable | Derivation (sketch) | Inputs | Draw | Main consumers |
|---|---|---|---|---|---|
| PS-01 | Insolation and daylight | S = L_host / a² (moons use the parent's a); an orbiting companion adds flux and a second light colour; daylight colour from `StarColor.FromTemperature(T_eff)` | star L and T_eff, a, companion | no | climate, sky weighting, plant pigment |
| PS-02 | Bulk and hold on air | ρ = 3M / (4πR³); escape velocity; shoreline margin 4 log v_esc + 0.5 − log S [M1] | M, R, PS-01 | no | erosion, dust lifting, thin "barely held" air |
| PS-03 | Formation zone | x = a / a_frost with the zero-age `MainSequenceLuminosity(M★)` (avoids the white-dwarf frost-line artefact): inner < 0.5, wet 0.5-1, ice-rich > 1. Used only to scale ice-rich inventories beyond the frost line, never to veto water inside the habitable zone: Earth sits at about 0.37 a_frost, and its water was probably delivered from beyond about 2 AU [GK] | a, M★, kind | small | ice inventory |
| PS-04 | Bulk composition | iron, silicate, water and carbon fractions from PS-03, [Fe/H] and a system C/O draw centred near solar; core mass fraction (CMF) 0.15-0.7 skewed to 0.3 for planets, with a floor of 0-0.05 for moons and giant-impact products (the Moon's core is about 1-2 % of its mass [GK]) | PS-03, [Fe/H] | yes | palettes, lobate scarps, iron and carbon worlds, dynamo |
| PS-05 | Radiogenic heat | sum of U-238, U-235, Th-232 and K-40 with their real half-lives [M11], scaled to Earth's present radiogenic share (about half of its 0.087 W m⁻² total flow [GK]) × (1 − CMF)/(1 − CMF⊕) × rock fraction (icy bodies) × a metallicity factor. Secular cooling is a separate term from size and age. Heat production 5.5-7.5 Gyr from now is about 0.4-0.5 of today's (thorium dominates late), so old halo bodies are not as dead as a single 2.5 Gyr half-life makes them | M, R, age, [Fe/H], PS-04 | no | activity |
| PS-06 | Tidal heat | §3.3, with damped eccentricity, k2 from rigidity and Q by thermal state | parent (or star) mass, R, a, e, age, PS-07 | optional Q scatter | heat-pipe worlds, ice shells, plumes |
| PS-07 | Resonances | sibling period ratios near 2:1, 3:2 or 4:2:1 mark e as forced (moons are spaced 1.5-2.5 × in a, so ratios of 1.84-3.95 occur naturally) | sibling a, parent GM | no | PS-06 |
| PS-08 | Activity index | A = log10((q_rad + q_tide) / q⊕), q⊕ ≈ 0.087 W m⁻² | PS-05, PS-06 | no | regime, volcano counts, freshness |
| PS-09 | Tectonic regime | decision tree in §3.3; a hashed draw where regimes overlap | PS-08, PS-12, kind, M, R, age, T_s | yes | all geological features |
| PS-10 | Past regime | a second draw biased one step hotter | PS-09 | yes | fossil terrain: sutures, tesserae, grooved lanes |
| PS-11 | Resurfacing age and age units | global age by regime (mobile-lid ocean floor 0.1-0.2 Gyr, heat-pipe < 1 Myr, episodic 0.3-0.8 Gyr, dead lid = system age), then 2-5 units with ages and resurfacing types | PS-09, age, P | yes | SF-05, craters, weathering |
| PS-12 | Water inventory and past-wet flag | Ocean kind: wet. Rocky with air at 273-400 K: wet by draw, but painted liquid water is capped at about 340-350 K (hotter wet draws read as steam, A11). Beyond the frost line: ice-rich. Lava kind or > 600 K: dry. Water volume log-uniform against basin volume [T14][T15]. Past-wet allowed on bodies old and massive enough to have held thicker air | kind, T_s, P, PS-01, PS-03 | yes | continents, ocean coverage, rivers |
| PS-13 | Species mix | a dominant gas plus traces matching the stored μ, as **mixing ratios**: 0.044 → CO2 (+SO2 if volcanic, + N2); 0.028 → N2 + CH4 drawn with a real spread (log-uniform from none to about 10 %, more likely on ice-rich bodies), not "if ice-rich"; 0.029 → N2 + O2 (oxygen flag) or N2 + CO2 + Ar. SO2- or NH3-dominated air never occurs (the stored μ forbids it) | μ, O2, PS-03, PS-09 | small | clouds, haze, sky, liquids |
| PS-14 | Phase state per volatile | for H2O, CO2, CH4 and C2H6, NH3, N2, SO2 and S: gas, liquid, ice or collapsed (§5.2). The main gas and water use the total pressure; trace condensables use their **partial pressure** against their saturation pressure, with Raoult's law for CH4-C2H6-N2 mixtures. Airless bodies use the volatile-stability table and an effective volatile atmosphere (§5.2). One dominant surface liquid | P, T, PS-13, g | no | liquids, frost, caps, collapse worlds |
| PS-15 | Painted liquid coverage | share of basins flooded by the PS-14 liquid on bodies without an ocean slot | PS-14, PS-12 | yes | SF-33, SF-78 |
| PS-16 | Condensable cycle | the species whose saturation curve the air crosses; strength ~ S × liquid share × f(T − T_triple); rain or snow | PS-14, PS-15, PS-01, T | no | clouds, rivers, snow lines |
| PS-17 | Aerosols | tholin (CH4 + UV, CH4/CO2 > ~0.1, no O2) [A16]; sulfate (SO2 + H2O); S8 (reducing air or strong volcanism) [A17]; dust (thin, dry, windy); opacity | PS-13, PS-01, PS-09, PS-19 | small | haze, sky, dust storms |
| PS-18 | Effective obliquity and seasons | Two kinds of lock. **Star-locked** planets: obliquity ≈ 0 relative to the star (Cassini state 1, tidal tilt erosion [M8][M9]), with a rare Cassini-state-2 tilt as an option. **Parent-locked** moons (locked to their planet, not the star): regular moons orbit in the planet's equatorial plane, so their seasonal obliquity ≈ the parent's tilt plus the moon's small inclination (Titan has strong seasons from Saturn's 26.7°: lake asymmetry, polar hoods, seasonal methane clouds [https://www.jpl.nasa.gov/news/scientists-explain-puzzling-lake-asymmetry-on-titan/][https://arxiv.org/pdf/1412.7997]). Unlocked bodies: the stored tilt. Season amplitude from tilt, e and ocean damping; season length = the KSP orbital period of the planet (or of the parent, for moons) | tilt, lock, parent tilt, i, e, PS-12 | no | caps, frost fringe, greening, KSP temperature curves |
| PS-19 | Circulation | Hadley edge φ_H ≈ √(5gHΔθ / (3Ω²a²θ₀)) ∝ 1/(Ωa) [A23]; jets from equator to pole N ≈ ½√(aΩ/U) from the Rhines scale L_β = π√(2U/β), β = 2Ω/a; with U ≈ 50 m/s this gives Earth about 1.5 and Jupiter about 8; star-locked bodies get substellar, terminator and night zones; slow rotators with thick air superrotate | real rotation, lock, R, P, PS-01 | no | cloud belts, desert belts, winds |
| PS-20 | Climate parameters | mean annual insolation by latitude for the effective obliquity [G34]; lapse rate; equator-pole contrast from `TemperatureOffsets`' k = (101.3/P)^0.3 | PS-01, PS-18, PS-19 | no | SF-06 |
| PS-21 | Wind parameters | band directions and directionality (one, two or many winds) from PS-19; day-to-night flow when locked | PS-19 | small | SF-08 |
| PS-22 | Magnetic field | a dynamo from core fraction (PS-04), regime (ML or high heat flow makes one likely; stagnant or episodic lids make it unlikely, as Nimmo 2002 argues for Venus [https://ui.adsabs.harvard.edu/abs/2002Geo....30..987N/abstract]), age and a draw. Small iron-rich bodies (Mercury, 0.055 M⊕) and large differentiated icy moons (Ganymede) may have one; Venus (0.82 M⊕) has none. Giants always; ice giants multipolar; strength from the energy-flux scaling [M5] | M, PS-04, PS-05, PS-09, age, kind | small | aurora, moon darkening |
| PS-23 | Stellar activity | active flag and flare rate from class and age (M dwarfs stay active for Gyr [GK]) | class, age | no | aurora, haze chemistry, life gates |
| PS-24 | Ice shell and subsurface ocean | radius and heat decide whether an ocean **exists** under the shell (q_rad + q_tide past a threshold, R large enough); radius never decides whether the **surface** is active (§3.3). The shell thins as heat rises | PS-05, PS-06, R, kind | no | icy-shell features, plumes, hidden life |
| PS-25 | Moon hemispheres | sub-parent longitude; leading and trailing faces; inside the parent's field (the parent's PS-22); dust supply (rings, irregular moons) | lock, parent, rings | small | SF-135 to SF-137 |
| PS-26 | Biosphere | tier L0-L5 from the gates in §5.7 and a rare roll; pigment class from T_eff | PS-14, age, T, O2, T_eff, PS-19 | yes (rare) | SF-169 to SF-182 |
| PS-27 | Archetype | a **soft prior**: the classifier's nearest archetypes among SF-143 to SF-168 with weights, which shift feature weights only. Palettes, ground sets, props and signatures are drawn from the independent state variables (PS-04, PS-11, SF-06, PS-10) on their own tagged streams, so one switch never decides them all (§4.13) | all of the above | small | feature weights, signature table |
| PS-28 | System theme | carbon-rich (C/O > 0.8; at most about 1 in 1,000 systems by design), iron-rich (high [Fe/H]), young (< 1 Gyr), old halo (8-12 Gyr) | SystemSeed, [Fe/H], age | yes | whole-system palettes and features |

Dependency order: PS-01 to PS-04; PS-05 to PS-07; PS-08; PS-12; PS-09 to PS-11; PS-13 and PS-14; PS-15 to PS-17;
PS-18 to PS-21; PS-22 to PS-25; PS-26 to PS-28.

### 3.3 Heat, tides and the tectonic regime

**Tidal heat.** For a synchronous body on an eccentric orbit the dissipated power is E = (21/2)(k2/Q) G M_h² R⁵ n e² / a⁶
[T11][M7]. Per unit area, with n² = G M_h / a³, the flux scales as M_h^2.5 R³ e² a^−7.5. Calibrated on Io (about
2-2.5 W m⁻², about 1e14 W in all [T10][T46]):

```
q_tide = 2 W/m2 × (M_h / M_Jup)^2.5 × (R / 1822 km)^3 × (e / 0.0041)^2 × (a / 421 700 km)^-7.5 × (k2Q / k2Q_Io)
```

- **k2 from rigidity, Q by thermal state.** Io's k2/Q (0.015) belongs to a partly molten body and must not be the
  template for all rock. Compute k2 = 1.5 / (1 + 19µ / (2ρgR)) with the rigidity µ of rock or ice, and set Q by state:
  cold about 100, warm about 30, partly molten about 10. The Moon has k2 ≈ 0.024 and Q ≈ 38, so k2/Q ≈ 6e-4, about
  25 × less than Io [GK]. Keep the Io calibration only for bodies already in the heat-pipe state. Use `DetMath`.
- **Damped eccentricity is the default.** Generated eccentricities are free draws (planets Rayleigh(0.03), moons
  Rayleigh(0.01)) that ignore circularisation, and undamped they give absurd heat: an Io-size moon at 3 R_J (the
  generator's innermost moons sit at 3-8 R_p) with e = 0.01 gets about 1,900 W m⁻², which would circularise the orbit
  in about a thousand years. So:
  - e_eff = e_forced (from resonances, PS-07) + e × exp(−age / τ_e), with τ_e = (4/63) Q' (M_p / M_h) (a / R)⁵ / n and
    Q' by state (about 100 for cold rock, 10-30 when partly molten). Example: 1 R⊕ at 0.03 AU around a 0.1 M☉ star with
    Q' ≈ 100 gives τ_e ≈ 90 Myr, against system ages of 0.1-12 Gyr.
  - Cap q_tide at the energy-limited value.
  - e_eff is an internal input to tidal heating only, never written to `BodyData` or `KspBodySpec` (§3.1 rule 5).
- **Tidal Venus**, defined: q_tide plus the absorbed stellar flux at or above the runaway limit (Barnes et al. 2013
  [X36]; about 300 W m⁻², as used in https://arxiv.org/pdf/1401.2392).
- **Checks** [T]: Enceladus about 20 GW (observed 5-16 GW [T23]), Europa about 0.19 W m⁻², the Moon about 1e-5 W m⁻²
  with the rigid k2/Q (the first draft's 3e-4 used Io's factor).
- **Planets of small stars** use the star as M_h. With undamped e, an Earth-size planet in the habitable zone of a
  0.1 M☉ star (a ≈ 0.03 AU) with e = 0.03 would get about 10 W m⁻², five times Io. After damping, only planets with a
  forced e (a resonant or close neighbour) or young systems keep such heat. The first draft's claim that computed tides
  make Io-like heat-pipe worlds a common class around M dwarfs (51.7 % of bodies) was an artefact of undamped e; the
  heat-pipe share (1-5 %) is re-measured after damping in wave 0.

**Regime decision.** Taste on top of the literature [T1-T9]; thresholds to tune with previews. R is the real radius.
"Dead" is decided by heat flow, never by size: the generator's smallest rocky planet is about 2,760 km (0.05 M⊕,
R = M^0.279) and its smallest Ice-kind planet about 1,940 km, so size thresholds misfire.

```
q = q_rad + q_tide;  T_loc = local surface temperature (§5.1, magma rule)
if T_loc > solidus (~1250-1400 K) on most of the day side  -> MagmaSurface (smaller melt ponds are SF-150 inside other regimes)
else if q > ~1 W/m2                        -> HeatPipe
else if icy kind:
    if q_tide >= ~0.01-0.02 W/m2           -> IceShell-tidal      (Enceladus level and up)
    else if q is high, the unit is young,
         or PS-10 had past heat            -> IceShell-convective (large bodies; radiogenic or past heat)
    else                                   -> DeadIce
else if q < ~0.02-0.03 W/m2                -> DeadLid  (at or below present-day Mars and the Moon, at any size)
else if T_s > ~500 K                       -> draw {Episodic 0.4, Squishy 0.35, Stagnant 0.25}
else if wet                                -> draw {Mobile p_m ~0.6 (× 0.6 above 5 M_E), Stagnant, Squishy, Episodic}
else (dry)                                 -> draw {Stagnant 0.70, Sluggish 0.12, Squishy 0.10, Episodic 0.07, Mobile 0.01}
past regime: a second draw biased one step hotter -> fossil terrain units
```

- **Dry worlds almost never get plates.** Water is the strongest single predictor of plate tectonics (Venus; Korenaga
  2010; Campbell and Taylor 1983 [T7][T13]), so the dry branch gives Mobile about 1 % (0-2 %).
- **Checks to run in wave 0:** Mercury-, Moon- and Mars-like inputs give DL, DL and SL; Callisto gives ID; Europa and
  Enceladus give IA-tidal; Ganymede gives IA-convective in its past (PS-10) and ID today; a small rocky moon with
  0.5 W m⁻² of tidal heat (about 6 × Earth's flow) is active, not dead.
- **Why a draw is legitimate.** Identical planets can sit in different regimes: models show bistability and hysteresis
  [T4]. That licenses a hashed draw in the overlap, which adds variety that is still physical.
- **Suggested shares among solid bodies** (taste): dead lid 40-60 %, active stagnant lid 10-20 %, mobile lid with
  continents 2-6 %, episodic or squishy 5-12 %, heat-pipe 1-5 %, active ice shell (both kinds) 5-10 % of icy bodies.
  A census test in wave 0 checks every share on the audit sample before any look work.

| Regime | Physical picture | Surface signature |
|---|---|---|
| MO magma surface | molten or crusted lava | SF-149, SF-150 |
| HP heat-pipe | heat leaves through volcanic conduits; lavas bury old crust [T3] | no craters; paterae SF-40, lava lakes SF-41, block mountains SF-23, plumes SF-48 and SF-49 |
| ML mobile lid | plates sink at trenches | plates and belts SF-09 to SF-16, continents SF-27 and SF-28, arcs and hotspot chains SF-37 and SF-38, young sea floor |
| EP episodic | the lid founders globally from time to time | one young global age, few craters, plains, coronae SF-45, tesserae SF-22 as relics |
| SQ plutonic-squishy | intrusions keep the lid warm and weak [T2] | coronae, small blocks, rifts, ridge belts, no global plate grid |
| SG sluggish | transitional | blurred belts, few trenches |
| SL active stagnant lid | one rigid shell, volcanism through it | dichotomy SF-29, rise SF-36, giant shields SF-35, chasma SF-17, graben SF-18, wrinkle ridges SF-20 |
| DL dead lid | volcanism has ended | saturated craters, maria SF-44, lobate scarps SF-21, hollows SF-113 |
| IA-tidal active ice shell | a tidally flexed shell over an ocean (daily tidal stress) | lineae, cycloids, double ridges, bands, chaos, lenticulae, tiger stripes, plumes: SF-99 to SF-103, SF-105, SF-108 |
| IA-convective ice shell | a large, warm shell convecting from radiogenic or past heat, without daily flexing | grooved terrain SF-104, cryolava plains SF-107, cryovolcanic domes SF-106, relaxed craters SF-58 only |
| ID dead ice shell | a cold, thick shell | saturated craters, multi-ring basins and palimpsests SF-55 and SF-58, knobby terrain SF-97 |

### 3.4 Reinterpreting stored values that cannot be literal

| Stored today | Reading under the state layer |
|---|---|
| Cloud decks on worlds colder than 170 K (56 % of decks, about 7,000 census planets) | methane clouds and tholin haze if CH4 is drawn (with haze depth continuous in CH4 × UV / g, so many hazes are thin), else a clear N2 sky over ice (§5.1, A4, A5 and A15) |
| N2 pressure above saturation (22 % of planets with air, 77 % of moons with air) | a nitrogen-collapse world (SF-156): N2 ice plains, glaciers and frost, liquid N2 seas at 63-126 K; the stored pressure stays for KSP |
| μ 0.044 air colder than CO2 saturation (≲ 233 K at 10 bar) | a CO2-collapse world (SF-157): CO2 seas at 216.6-304 K, CO2 ice below |
| Stored pressure never below about 0.32 kPa; Pluto (about 1 Pa) and Triton (about 1.4 Pa) analogues are stored airless | an **effective volatile atmosphere** for features only: the equilibrium vapour pressure of the surface ice at T (N2 gives roughly 0.1-10 Pa at 35-45 K). Above about 0.1 Pa it allows sublimation dunes, fans, plume drift and penitentes, whatever the stored KSP pressure (§5.2) |
| Star-locked planets with a tilt | effective obliquity ≈ 0 for looks; the KSP season curve is fixed by a `KspMapper.Version` bump |
| Parent-locked moons | seasons from the parent's tilt plus the moon's inclination (PS-18), not zero |
| Caps from T_eq bands | caps from the polar temperature, species from PS-14, seasonal fringe from PS-18 |
| Sulfur style on cold moons; glowing lakes on moons with no tidal heat | sulfur volcanism only with tidal heat (moons) or lava temperatures (planets) |
| Carbon style on 15-20 % of rocky bodies | "dark carbonaceous ground" (fits captured moons); a carbon world only under a carbon system theme |
| Oxygen means a fixed green | P(abiotic) by host mass: about 0.8-0.9 below 0.3 M☉ (long pre-main-sequence water loss, Luger and Barnes 2015 [GK], [X27]), about 0.1-0.2 for K and G hosts (§5.7) |
| An Ocean-kind sea above the runaway limit | the stored sea stays (KSP physics); the look is a hot wet world under heavy overcast (§5.1 A10), never a steam world |
| Stored T_s = T_eq + 33 K × P_bar^0.3 (at most about +105 K) on thick dry air | the Venus look is gated on insolation and air column, not on the stored T_s (§5.1 A12); a look-only greenhouse temperature with a composition-dependent greenhouse is an owner decision (§9); KSP's thermometer stays as stored |
| Ocean colour constant | colour from the liquid, sediment, life and the star (PS-14, PS-26, PS-01) |

### 3.5 Storage, versions and cost

| Consumer | Version to bump |
|---|---|
| Terrain, colour, biome (anything in `SurfaceSpec`, including the derived state fields of §3.1 rule 4) | `SurfaceGenerator.Version` (5, 6, ...), one bump per merged wave |
| Adding stored state values to `KspBodySpec` (the mapped digest changes) | `KspMapper.Version` (6) |
| KSP physics (temperature curves with the effective obliquity) | `KspMapper.Version` |
| Stored sky colour (digested) | `AtmosphereLook.Rules` 3 plus `KspMapper.Version` |
| Clouds | `CloudLook.Version` 3 |
| Ground textures, ground map, macro | `GroundLook`, `GroundTextures`, `GroundMap`, `GroundMacro` versions |
| Rocks, pebbles and new props | `Rocks`, `Pebbles` and new scatter versions |
| Time-driven visuals | no version: pure functions of UT and the stored spec |

- **Pin the mapper before changing it.** Only the surface version is pinned today (§2.4 rule 3). Before KSP mapping
  changes (KM 6, SF-165, more ocean slots, any pool change), store `mapperVersion` next to `surfaceVersion` in
  `PARKED/SYSTEM` and keep the old mapper paths behind it. The alternative is a rule that mapper changes never touch
  `Generate`'s inputs or slot assignment. A test regenerates the golden systems with varied pool limits and with the
  next mapper version and asserts that every pinned `SurfaceSpec` is bit-identical.
  - Examples of what would otherwise move: more ocean slots flip `allowOcean` for Ocean-kind worlds shown dry today,
    which changes `SeaLevelOffset` (the 0.02 quantile becomes `oceanFraction`); SF-165 puts MiniNeptunes into solid
    slots, which can drop other solid planets (`MaxSolidPlanets` 8) together with the vessels parked on them.
- **No separate state object in the save.** Derived values live in `SurfaceSpec` (§3.1 rule 4). A ConfigNode double
  takes about 50 bytes (the bits plus a readable comment), so a 30-field block would be about 1.5 kB per body: store
  only what terrain and looks read (a dozen values and small arrays), not the whole state.
- **Stored skies.** `AtmosphereLook.Upgrade` receives only kind, atmosphere and surface, so a rules-3 sky that needs
  state cannot be upgraded in place for loaded old saves. Either regenerate it from the system (as
  `CompareWithRegeneration` already does) or keep old skies on old saves.
- **Cost.** O(1) work per body on the mapping worker. The galaxy map's `MapWorker` builds globes for unloaded systems
  from mapped specs; it already runs the mapper, so it gets the state for free.

---

## 4. Feature catalog

202 feature generators in 15 groups. Most entries are new. *Extend* marks an existing generator to change, and
*exists* marks one already in the code. Groups 4.13 (archetypes) and 4.14 (life) are mostly recipes that combine
entries from the other groups, plus a few generators of their own. Group 4.15 holds the entries added after review
(SF-183 to SF-202). Numbers come from the notes and their sources. Rarities and thresholds marked *taste* are proposals
to tune on preview sheets.

### 4.0 How to read an entry

Each entry has these fields:

- **Needs:** prerequisites, as PS variables (§3.2) or regimes (§3.3).
- **Size:** real-world anchors, with the gravity rule.
- **Rarity:** a tier among the bodies that meet the needs.
- **With:** what the feature requires, excludes and favours.
- **Ch:** the KSP channel that shows it.
- **Gen:** the technique.
- **Cost**, **Ver** (the version it bumps) and sources.

| Code | Meaning |
|---|---|
| **Regimes** | MO magma surface, HP heat-pipe, ML mobile lid, EP episodic, SQ plutonic-squishy, SL active stagnant lid, DL dead lid, IA active ice shell, ID dead ice shell (§3.3) |
| **Rarity** among eligible bodies | common ≥ 20 %, uncommon 5-20 %, rare 0.5-5 %, very rare 0.01-0.5 %, anomaly < 0.01 % (tiers from the procgen notes §4.5). The tier is a design input; what a player meets is the absolute share of all solid bodies and the expected sightings per career, kept in the rarity ledger (§8.4). Life uses per-system targets (§5.7) |
| **Ch** (channel) | H height; C vertex colour (and the scaled map); B biome; G ground material, ground map or shader; S scatter props; L liquid surface (the KSP ocean, or painted flat liquid); A air (clouds, haze, sky); E emissive glow; T timed (§7) |
| **Gen** (technique) | SPEC spec-level choice, no per-vertex work; FIELD a global per-vertex term; CAP a placed instance culled by a bounding cap (the landform pattern); PTS a cell-hashed point field (the `CraterField` pattern); CURVE curves on the sphere (circles, cycloids, spirals, polylines); ORIENT an oriented periodic pattern along the wind or another direction field; MAP a per-body map built on the worker thread; GMAP ground map or shader only; COS a cosmetic layer (clouds, sky, particles, props) |
| **Cost** (Mono, per vertex) | 0: none. $: under 0.05 µs averaged over the sphere. $$: 0.05-0.3 µs averaged, or up to about 1 µs inside a cap. $$$: over 0.3 µs on every vertex, or a 10-60 ms map build per body. "Replaces" means it swaps out existing work of similar cost |
| **Ver** | SV `SurfaceGenerator.Version`; KM `KspMapper.Version`; AL `AtmosphereLook.Rules` (+ KM); CV `CloudLook.Version`; GV ground versions (`GroundLook`, `GroundTextures`, `GroundMap`, `GroundMacro`); RV rock, pebble and scatter versions; none: cosmetic and time-driven |

**Sizes on KSP bodies: one rule.** KSP bodies have 0.1 × the real radius and real gravity. Mixing real lengths with
0.1 × lengths breaks features: Pele's ring (1,200-1,400 km across, radius about 2H) is larger than a KSP Io's
circumference (about 1,144 km); Triton's plume tails over 100 km would sit on a 135 km body; real-height profiles over
0.1 × widths come out about 10 × steeper (3 km scarps, 30° stratovolcano flanks, 500 m deep penitentes at 300-500 m
spacing), which breaks the slope test and collider fidelity. So:
- **Compute every feature's geometry on the real body**, with real gravity (ballistic heights H = v²/2g, ring radii,
  runouts, crater transitions, caldera distributions).
- **Then scale every length by the KSP radius ratio** (0.1 in the Stock profile): horizontal sizes, plume heights, ring
  radii, runouts, tail lengths. Olympus Mons, 600 km on a 3,390 km Mars, becomes 60 km on a 339 km KSP Mars.
- **Feature relief** uses the existing relief model (a share of the KSP radius times (g0/g)^0.35, as base relief does)
  and the strength cap h_max = 10 km × (9.81/g) × material (material 1 for rock, about 0.5 for ice) [T16][T17], then a
  **slope cap**: height ≤ 0.6 × half-width and walls ≤ 50°, measured on the KSP body.
- **Crater morphology** uses the real-equivalent diameter, D_KSP / 0.1, against the transition diameter D_sc(g)
  (SF-54), so a KSP Moon's craters look like the real Moon's (*taste*).
- **The mesh resolves only so much:** finest vertex spacing is πR / (2 · 2^L · 14) for the slot's `maxLevel` L (70 m on
  small bodies, about 165 m on a 1,500 km KSP body in an L10 slot), octaves under 400 m are dropped, and crater radii must
  be at least 300 m. A feature narrower than about 1 km on the KSP body (more on large bodies) gets a minimum width (as
  craters do today) or moves to the ground map. Each new feature runs the 20 m continuity and slope walk.
- **Many instances.** The landform pattern tests every instance's cap at every vertex (about 5 ns each under Mono).
  Kinds with more than about 8 instances (block mountains, paterae, coronae, Triton fans, lineae) use a PTS lattice
  (`CraterField`'s 2 × 2 × 2 cell search, constant cost) or a per-face bucket grid built in the constructor; instances
  of one kind combine by max or min, as `CraterField` does, and bound `RawMinM`/`RawMaxM` by the maximum, not the sum.
- **Fine oriented patterns.** `GradientNoise3` wraps its lattice every 256 cells (`(int)fx & 255`), so a 300-1,000 m
  pattern over a large area repeats every 256 / f (about every 100 km at f = 1,500 on a 600 km body). Evaluate fine
  patterns (dunes, yardangs, penitentes) in cap-local coordinates with per-cap offsets, or with 64-bit cell hashing as
  `CraterField` does.
- **Stages.** A few entries have a cheap first form (stage 1, no hydrology map) and a map-based form (stage 2, after
  SF-71). The plan builds stage 1 in wave 4 and stage 2 in wave 5 (§8.8).

### 4.1 Shared surface fields (the substrate other features read)

**SF-01 Base relief recipes** *(extend: continents and mountains, `TerrainField.cs:336-352`)*. Today one recipe (fBm
plus ridged ranges) serves every body. Replace it with a few recipes chosen by regime and province:
- fBm;
- hybrid multifractal (smooth lowlands, rough highlands) and heterogeneous multifractal;
- billow (rounded hills) and ridged (sharp crests);
- a sharpness dial, and a spline remap of the continent value for plateaus, shelves and escarpments.

**Needs** PS-09, SF-04. **Size** whole body; base frequency 1.4-3.2 as now. **Rarity** every body; the mix of recipes
follows the regime. **With** SF-27 shapes the height distribution afterwards. **Ch** H, and C and B through the height
bands. **Gen** FIELD with SPEC choices. **Cost** replaces today's passes at about equal cost. **Ver** SV. [G1][G2][G11][G25]

**SF-02 Derivative-damped fBm** *(new)*. Each octave is damped by the accumulated gradient of the octaves below it,
giving smooth valleys and sharp ridges, an erosion-like look without simulation [G24].
- **Needs** a fluid history for strong damping (PS-12, PS-16); airless bodies get little.
- **Size** all octaves; damping 0-1 set by regime and water.
- **Rarity** common.
- **With** favours SF-71 to SF-80. The analytic gradient it produces is also a free slope proxy for coasts, talus and
  colour (SF-26, SF-31, SF-138).
- **Ch** H, C. **Gen** FIELD. **Cost** 1.5-2 × per damped octave; damp only the 2-3 coarsest octaves (about
  +0.05-0.1 µs), and pay for it by dropping one octave elsewhere. **Ver** SV.

**SF-03 Shared domain warp** *(new)*. One low-frequency warp vector per vertex, shared by continents, provinces, plate
boundaries and mask edges, so that all edges bend the same way instead of each feature wobbling on its own [G23].
- **Needs** nothing. **Size** warp of 2-10 % of the radius.
- **Rarity** every body.
- **With** feeds SF-04, SF-09, SF-28, SF-29.
- **Ch** H, C, B. **Gen** FIELD.
- **Cost** a new 3-component warp of 2-3 octaves costs 0.31-0.46 µs on every vertex: too much. Cheaper substitutes, in
  order: (1) use values already sampled, `mk.C` (the continent value) and the `_pattern` octave (frequency 5, already in
  `Evaluate`; for new versions it can be sampled before `Raw`), as warp inputs; (2) a warp stored in the per-body
  candidate cube map (§8.2). **Ver** SV.

**SF-04 Province map** *(new)*. A warped Voronoi of regions; each region gets a terrain type from the regime's allowed
set (cratered highland, volcanic plain, ridged belt, chaos, grooved band, ice plain, dune sea, tessera, and so on).
Real bodies are mosaics of geological units, and one global texture is the main source of sameness. This is probably
the largest single gain in perceived variety [procgen §4.2]. But real bodies also vary in how busy they are (Callisto
and Io are nearly uniform; Mars and Ganymede are mosaics), so the province count is a skewed draw from the body
character (§8.2): 1-2 provinces ("uniform" bodies) are common, up to about 40 on rare busy ones.
- **Seam-free blending.** Blending only the two nearest provinces makes height seams: the second-nearest seed switches
  where d2 = d3, and near a triple junction the blend weight is about 0.5, so height jumps by half the difference
  between two recipes. Use a partition of unity over every seed whose d_i − d_1 lies inside the band (weights
  max(0, 1 − (d_i − d_1)/band)², normalised), or blend only scalar parameters of one shared noise evaluation so recipes
  never switch. Junction probes join `FeatureProbes` and the 20 m continuity walk.
- **Finding the seeds cheaply.** The nearest two of 40 seeds cost 0.20 µs. Use a 2 × 2 × 2 lattice search (the
  `CraterField` pattern), or the per-body candidate cube map (§8.2): each texel lists the 2-4 seeds that can matter
  there, and the vertex computes exact distances to the union of its four texels' lists (at most about 8 seeds).
- **Needs** PS-09; plate seeds when they exist (SF-09).
- **Size** provinces 300-3,000 km real.
- **Rarity** every body over about 200 km real radius has the machinery; many have one or two provinces.
- **With** owns the province scale band (§8.1). New terrain types reuse existing biome categories with names per kind
  where possible; the `BiomeMask` limit applies (§2.4 rule 8).
- **Ch** H, C, B, G. **Gen** FIELD plus SPEC tables.
- **Cost** $$: about 0.05-0.1 µs with the cube map or lattice, plus parameter blends inside border bands. **Ver** SV.

**SF-05 Surface-age unit map** *(new)*. Two to five units, each with an age, a resurfacing type (lava plain, bright
ice, sediment, ejecta) and an albedo, from PS-11. The units drive crater depth and degradation (SF-53), weathering
(SF-134), regolith (SF-139), grooved terrain (SF-104) and maria (SF-44).
- **No crater seams.** `CraterField`'s presence is a per-cell hash against one constant per scale; varying presence by
  unit at the vertex would cut craters along unit edges (half bowls and rim seams). Units therefore keep the old
  crater population and multiply its depth by a smooth fill factor at the vertex (embayment, which is also right
  physically for maria and cryolava plains); a separate young crater scale with low presence runs everywhere.
- **Needs** PS-11. **Size** units of 500 km to a hemisphere.
- **Rarity** every body except HP and MO, which have one young unit.
- **With** may share cells with SF-04 (one cube-map lookup serves both).
- **Ch** H through craters; C, B. **Gen** FIELD (a few Voronoi cells, or thresholded low-frequency noise).
- **Cost** $. **Ver** SV. [P1][tect. §4]

**SF-06 Climate field** *(new)*. Per vertex:
- an annual-mean temperature from insolation by latitude at the effective obliquity [G34] (for moons, the parent's
  tilt, PS-18), with a lapse rate on height and damping by the ocean;
- a moisture class from PS-16 and the circulation belts (wet equator, dry belt at φ_H, storm tracks at 1.5-2 φ_H),
  times closeness to the sea, times a **rain shadow**: moisture drops downwind of high relief (SF-10, SF-13, SF-35),
  using the wind of the nearest feature or coarse samples, so mountains shape deserts and clouds (SF-185);
- on star-locked planets, the substellar angle (SF-07) instead of latitude.

The output is a climate-zone index from a small Whittaker- or Holdridge-like table [G37]. It picks colour, ground family
and biome, and gates snow lines, deserts and vegetation.
- **Needs** PS-18 to PS-20. Airless bodies use temperature only, for frost lines.
- **Size** global.
- **Rarity** every body with air.
- **With** feeds SF-63, SF-83, SF-84, SF-140, SF-176.
- **Ch** C, B, G. **Gen** FIELD plus a table; the climate coefficients are stored in the spec (§3.1 rule 4) and the
  low-frequency parts can come from the cube map. **Cost** about 0.05 µs plus a lookup. **Ver** SV.
  [A23][G34][G35][G37]

**SF-07 Substellar frame** *(new)*. For star-locked planets, θ, the angle from the substellar point, replaces
latitude for climate, cap and ice edges, the magma-ocean shoreline and the life band.
- Moons are locked to their parent, not the star, so for them the sub-parent point serves only hemispheric features
  (SF-135 to SF-137), and their seasons come from the parent's tilt (PS-18).
- **The facing longitude depends on the slot today.** `BodyReskinner` sets `rotationPeriod` and `tidallyLocked` but
  never `initialRotation` (only `TravelProbe` and `TravelTransaction` read it), so the longitude that faces the star
  comes from the pool template's stock `initialRotation` plus the orbit phase, and changes with the slot or group the
  system lands in. Fix: a convention in Core (+x faces the star or parent at epoch), and the reskinner sets
  `initialRotation` from the stored orbit (LAN, argument of periapsis, mean anomaly at epoch) so it holds in every slot.
  That is a KSP mapping change: an `M1-VERIFY` in-game check plus a review of `TravelTransaction`'s frame maths.
- **Until then,** day-and-night looks (magma day sides, terminator glow, the cloud dome) are drawn in shaders from the
  live star direction (`PGGlowMod` already sets `_PGStarDir` every frame), and every baked sub-parent or apex feature
  waits for the check.
- **Gate** on the mapped spec (rotation period equals orbit period after the `minRotation` clamp), not on
  `BodyData.TidallyLocked`.
- **Needs** a star lock.
- **Size** global.
- **Rarity** common: 50 % of planets are locked.
- **With** excludes seasonal features (SF-84, SF-179) and latitude cloud belts on star-locked bodies only.
- **Ch** C, B, G, H (through ice shelves and melt edges). **Gen** FIELD (one dot product). **Cost** $. **Ver** SV, KM
  (for `initialRotation`). [exotic §2.1]

**SF-08 Shared wind rule** *(extend: the zonal rule in `TerrainLandforms.cs:1329-1357`)*. One direction rule per body
from PS-19 and PS-21:
- band count from the Rhines scale (½√(aΩ/U));
- trade-wind and westerly directions;
- day-to-night flow on star-locked bodies;
- directionality: one, two or many winds.

**Evaluated per feature, not per vertex.** Today's zonal rule is discontinuous: the east-west sign flips at
|sin lat| = 0.5 and 0.866, and the north-south term flips at the equator. It is safe only because it runs once per erg
or vent-field centre at placement (`TerrainLandforms.cs:904`, `:1086`); per vertex it would cut height seams along
those latitudes, and any stripe pattern along a varying direction field stretches or pinches its crests. So a smoothed
version of the rule is evaluated at each feature's centre at placement, and each feature stores or derives one
direction. Dunes, yardangs, wind streaks, plume drift, Triton fans and ripples read their feature's direction, so they
agree. Only cosmetic layers (clouds, ground-map streaks) read a continuous field, and only a smoothed one.
- **Needs** air, or an effective volatile atmosphere for Triton fans (§5.2). **Size** global.
- **Rarity** every body with air.
- **Ch** H and C through consumers. **Gen** SPEC (per feature). **Cost** 0 per vertex. **Ver** SV.
  [surf. §4.4][tect. §9]

### 4.2 Tectonics, mountains and slopes

**SF-09 Plate map** *(new)*. K plate seeds, each with an Euler-pole rotation and a continental share (6-16 for a mobile
lid, 20-60 small plates for a squishy one).
- **Per vertex:** find the two nearest seeds. The signed distance to the boundary is x · n, with
  n = (p_i − p_j) / |p_i − p_j|. The boundary type follows from the relative velocity v = (w_i − w_j) × x:
  convergent, divergent or transform.
- **Per body:** classify about 20,000 Fibonacci points once (the generator already samples 2,048) to list boundary
  points by type, which places arcs, trenches and hotspot tracks. Store only seeds and counts.
- **Old sutures:** a second plate map from the past regime (PS-10).
- **Junctions:** a profile built from x · n switches plane where the second-nearest seed changes, so trenches and fold
  belts would jump at triple junctions. Boundary profiles (SF-10, SF-11, SF-15) fade to zero where d3 − d1 < band, and
  junction probes join the continuity walk.
- **Needs** ML or SQ (now or PS-10).
- **Size** plates of 1,000-10,000 km.
- **Rarity** ML: 2-6 % of solid bodies; SQ: 5-12 % (*taste*).
- **With** feeds SF-10 to SF-16, SF-28 and SF-37; excludes HP and MO.
- **Ch** H and B through features. **Gen** FIELD, plus a per-body boundary list.
- **Cost** $$: 0.2-0.4 µs (K dot products), on those bodies only. **Ver** SV. [tect. §6][G16][G13]

**SF-10 Collisional fold belt** *(new)*. A range where two continental plates collide (the Himalaya type).
- **Look:** parallel ridges along strike, asymmetric (steep toward the foreland), clustered peaks, darker rock and a
  snowline.
- **Needs** SF-09 convergent continent-continent boundaries.
- **Size** 1,000-7,000 km long, 200-500 km wide, peaks up to h_max.
- **Rarity** common on ML worlds, 1-3 each.
- **With** excludes HP; favours SF-13 and SF-88.
- **Ch** H, C, B. **Gen** FIELD inside the boundary band: a profile of the signed distance times ridged noise
  stretched 3-5 × along strike, with along-strike modulation.
- **Cost** $$ inside the band. **Ver** SV. [tect. M1]

**SF-11 Andean margin and trench** *(new)*. An ocean plate sinking under a continent.
- **Look:** a deep narrow trench offshore, a coastal range, and a line of stratovolcanoes (SF-38) spaced by a Gamma
  draw (arcs have no characteristic spacing).
- **Needs** ML, water, ocean floor beside a continent.
- **Size** trench 6-11 km below sea level; arc above a slab depth of 110-125 km, so 100-300 km inland.
- **Rarity** common on ML worlds.
- **With** requires SF-28.
- **Ch** H, C, B. **Gen** FIELD (a signed-distance profile with a negative lobe on the ocean side) plus PTS for the
  volcanoes.
- **Cost** $$ inside the band. **Ver** SV. [tect. M2][T41]

**SF-12 Island arc** *(new)*. Ocean-ocean convergence: a curved chain of volcanic islands behind a trench, SF-11
without the continental range. The Archipelago style should get these instead of randomly placed shields.
- **Needs** ML, water.
- **Size** arcs of 1,000-3,000 km [GK]; islands 10-50 km.
- **Rarity** common on ML ocean worlds.
- **Ch** H, C, B, L. **Gen** CURVE from the boundary list plus PTS. **Cost** $$. **Ver** SV. [tect. M3]

**SF-13 High plateau** *(new)*. A high, flat interior behind a collision (Tibet: about 5 km high, 2.5 million km²), or
a Venus-style highland (Lakshmi Planum, 3-4 km).
- **Look:** flat, cold and dry, ringed by belts.
- **Needs** SF-10 (ML), or EP or SQ for the Venus type.
- **Size** 1,000-2,000 km.
- **Rarity** uncommon.
- **With** favours dry climate zones (SF-06).
- **Ch** H, C, B. **Gen** FIELD: H × smoothstep of the distance behind the boundary, with flattened detail (reusing the
  mesa and rift `Detail` flattening).
- **Cost** $. **Ver** SV. [tect. M4]

**SF-14 Eroded old belt** *(new)*. A worn-down orogen inside a continent (the Appalachian or Ural type).
- **Needs** ML or SQ in the past (PS-10).
- **Size** 1-2 km relief, rounded crests.
- **Rarity** common on continental worlds; rare elsewhere.
- **Ch** H, C. **Gen** FIELD: the past-regime plate boundaries with low ridged noise and smoothed crests.
- **Cost** $. **Ver** SV. Good variety for little cost. [tect. M5]

**SF-15 Mid-ocean ridge and transform faults** *(new)*. A spreading centre: a swell with an axial valley, offset every
few hundred km by transform faults. Height falls with the square root of distance, which also gives a sea-floor age.
It shows only as bathymetry tint under water, or on dried-out worlds as a "fossil ocean floor" (ML in the past, dry
now).
- **Needs** ML (now or PS-10).
- **Size** 2-3 km above the abyssal plain; the swell is 1,000-3,000 km wide.
- **Rarity** every ML world (mostly hidden); the fossil variant is rare.
- **Ch** H, C (shallow and deep tint). **Gen** FIELD on divergent boundaries. **Cost** $. **Ver** SV. [tect. M6]

**SF-16 Continental rift** *(extend: `RiftValleys`, `TerrainLandforms.cs:507-581`)*. Today rifts are placed at random
great circles. Instead, put them on divergent boundaries inside continents (ML), on the flanks of rises (SL), or at
random only on DL and ID bodies.
- **Needs** ML, SL, or DL and ID.
- **Size** 30-60 km wide (Earth); today's floors are 9-40 km wide, half-lengths 0.25-0.55 rad.
- **Rarity** as today (`RiftShare`), moved by regime.
- **Ch** H, C, B. **Gen** CAP. **Cost** as today. **Ver** SV. [tect. E1][T45]

**SF-17 Chasma system** *(extend: B3 canyons, `TerrainField.cs:372-611`)*. Make canyons radial or tangent to a volcanic
rise (SF-36) on stagnant lids, and extensional on icy moons whose ocean froze (Charon, Ariel [GK]), instead of random.
Valles Marineris is over 4,000 km long, about 200 km wide and 7-10 km deep.
- **Needs** SL with SF-36, or ID with past heat.
- **Size** as above, scaled by the radius.
- **Rarity** uncommon.
- **With** favours SF-25 and SF-82 (layered walls).
- **Ch** H, C, B. **Gen** CAP. **Cost** as today. **Ver** SV. [T39]

**SF-18 Radial graben swarm** *(new)*. Hundreds of narrow, straight graben radiating from a rise or corona: fine bright
lines over a hemisphere.
- **Needs** SF-36 or SF-45.
- **Size** each 1-10 km wide, hundreds to thousands of km long.
- **Rarity** every rise; many coronae.
- **Ch** H, C. **Gen** CAP: in the tangent frame at the centre, a 1D hash noise of the normalised direction makes thin
  troughs that fade with distance.
- **Cost** $$ inside the cap. **Ver** SV. [tect. E3]

**SF-19 Pit-crater chains** *(new)*. Lines of collapse pits over dikes or along graben (straight), or over lava tubes
(sinuous).
- **Needs** SF-16, SF-18 or SF-43.
- **Size** pits 0.1-5 km, deeper and wider at low gravity. The 300 m minimum crater radius applies.
- **Rarity** common where the hosts exist.
- **Ch** H. **Gen** PTS along the host's curves, with jittered spacing and tapering size. **Cost** $$ inside the host
  cap. **Ver** SV. [tect. E4]

**SF-20 Wrinkle ridges** *(new)*. Low, sinuous ridges on volcanic plains from slight shortening: a broad arch topped by
a narrow crenulated crest, often concentric to a filled basin.
- **Needs** SF-44 plains or SF-107.
- **Size** tens to hundreds of m high (taller on Mercury), up to hundreds of km long, a few to tens of km wide, spaced
  tens of km.
- **Rarity** common on every world with flood plains.
- **With** excludes HP (buried too fast).
- **Ch** H, C. **Gen** CURVE: zero lines of a low-frequency noise inside the plains mask (like today's icy lineae),
  plus families concentric to basin centres.
- **Cost** $$ inside the mask. **Ver** SV. [tect. C1][T33]

**SF-21 Lobate scarps** *(new)*. Thrust-fault cliffs from global contraction as the interior cools: one steep face, a
back slope 10-20 × wider, and a lobate trace that cuts craters. Mercury has 5,934 mapped scarps and ridges and shrank
4-7 km in radius; Enterprise Rupes is about 1,000 km long with over 3 km of relief.
- **Needs** SL or DL, an old surface; much stronger with a big iron core (PS-04).
- **Size** 100-1,000 km long, 0.5-3 km high.
- **Rarity** common on dead iron-rich bodies; a few small ones on every dead world.
- **With** excludes young units.
- **Ch** H, C. **Gen** CURVE: wandering great-circle arcs (reusing the rift's segment and wander code) with a step
  profile, scaled by a contraction draw times the core fraction.
- **Cost** $$ inside caps. **Ver** SV. [T32]

**SF-22 Tessera** *(new)*. Venus's oldest, intensely deformed highland: two crossing ridge fabrics at 60-90°, very
rough, embayed by plains.
- **Needs** EP or SQ, as a relic (PS-10).
- **Size** about 8 % of Venus; units average 500-800 km across and stand 1-4 km above the plains.
- **Rarity** common on EP and SQ worlds.
- **With** is a province type (SF-04).
- **Ch** H, C, B. **Gen** CAP or province: a plateau plus two anisotropic ridged families; plains lap onto the edges.
- **Cost** $$ inside. **Ver** SV. [T28][T29]

**SF-23 Io-style block mountains** *(new)*. Isolated, tilted crustal blocks pushed up as buried crust is compressed,
not volcanoes: lone massifs with one steep scarp, a tilted top and landslide aprons. 13 % of Io's paterae sit beside
one.
- **Needs** HP.
- **Size** on Io a mean of 6.3 km and a maximum of 17.5 km; heights follow h_max(g) and the slope cap (§4.0).
- **Rarity** every HP world, 50-150 each.
- **With** excludes continents and fold belts; favours SF-40 beside it.
- **Ch** H, C. **Gen** PTS on a coarse jittered grid (constant-cost lattice search, never a per-instance cap test):
  each block is a Voronoi cell with a tilted plane top and steep edges.
- **Cost** $$. **Ver** SV. [T17][T18]

**SF-24 Equatorial ridge** *(new)* [GK]. A ridge running along the equator, like Iapetus's (about 20 km wide, up to
13 km high, over 1,300 km long, broken in places; origin debated).
- **Needs** a moon or small body, DL or ID, old.
- **Size** as above, scaled by the radius.
- **Rarity** very rare; a signature feature.
- **Ch** H, C. **Gen** FIELD inside an equatorial band: a ridged profile with gaps. **Cost** $ (band-culled). **Ver** SV.

**SF-25 Landslides** *(new)*. An amphitheatre scar bitten from a wall, and a grooved lobe across the floor. Runout
grows with volume; on Iapetus the drop-to-runout ratio is 0.1-0.3.
- **Needs** tall steep walls: SF-17, SF-16, mesas, large crater rims, SF-23.
- **Size** runout = H / (0.1-0.3) on the real body, longer for bigger slides, then scaled by the radius ratio (§4.0).
- **Rarity** common where walls exist.
- **Ch** H, C. **Gen** CAP attached to the host feature (no search of its own). **Cost** $ (inside the host cap).
  **Ver** SV. [P27]

**SF-26 Talus and creep** *(extend: mesa talus and `RockFromSlope`)*. Aprons at the angle of repose (30-35° almost
regardless of gravity) and rounded soil-covered hills. There is no per-vertex slope (no second sample), so use the
analytic slopes the feature profiles already know (mesas, rifts, craters, scarps) and the SF-02 gradient.
- **Needs** steep walls.
- **Size** aprons 0.1-1 × the wall height.
- **Rarity** common.
- **Ch** C, G, S. **Gen** FIELD inside features, plus GMAP. **Cost** $. **Ver** SV, GV. [surf. M2]

### 4.3 Continents and oceans

**SF-27 Hypsometry transfer** *(new)*. Replace the direct noise-to-height step with a transfer curve chosen by regime
[T12][G38]:
- **Bimodal** (ML with water): ocean floor at about −4.5 km × s and continents at +0.3 km × s, with a shelf break near
  −130 m and a narrow slope. s is the gravity scale.
- **Unimodal** (Venus: about 60 % of the surface within 500 m of the mean), with tesserae and rises as separate units.
- **Dichotomy** (SF-29).

"No water, no granites, no oceans, no continents" [T13]: bimodal needs ML or SQ with water.
- **Needs** PS-09, PS-12.
- **Size** global.
- **Rarity** every body: unimodal is common, bimodal rare.
- **Ch** H, and C and B through bands. **Gen** FIELD (a spline remap). **Cost** replaces; about 0. **Ver** SV.

**SF-28 Continents and shelves** *(new)*. A continental mask from plate type (SF-09) or, without plates, from a warped
low-frequency noise (SF-03), shaped by SF-27 into shelves, slopes and abyssal plains.
- **Needs** ML or SQ with water; Ocean-kind bodies; past-wet bodies for fossil continents.
- **Size** continents 1,000-10,000 km.
- **Rarity** rare (ML worlds), but common among Ocean-kind bodies.
- **With** excludes HP and dry regimes.
- **Ch** H, C, B, L. **Gen** FIELD. **Cost** $. **Ver** SV. [tect. §5]

**SF-29 Hemispheric dichotomy** *(new)*. One hemisphere lower than the other with a warped scarp between them:
h += D × smoothstep(edge(x · axis + warp)). On Mars the northern lowlands cover about a third of the planet and lie
1-3 km lower. On locked moons, tie the axis to the sub-parent point.
- **Needs** SL (now or in the past); dry or once wet.
- **Size** lowland share 0.2-0.5, step 1-3 km.
- **Rarity** 20-30 % of SL planets (*taste*); rare on ML.
- **With** favours SF-44 (lowland fill), SF-32 (relict shores) and SF-75.
- **Ch** H, C, B. **Gen** FIELD (one dot product plus the shared warp). **Cost** $. **Ver** SV. A signature feature.
  [T43]

**SF-30 Ocean coverage from water inventory** *(extend: sea level at the 0.45-0.8 height quantile,
`SurfaceGenerator.cs:134-137`)*. Set sea level from the PS-12 water volume against basin volume (log-uniform), giving
a natural spread from near-waterworlds to dry continents. Land survives on an active planet when water is under about
0.2 % of its mass [T14]; most wet worlds should be almost all ocean or mostly land [T15].
- **KSP limit:** `KspValidator` only checks `MinHeightM < 0 < MaxHeightM`, which a global ocean meets through the bound
  margin, so a waterworld needs no islets for the validator. A few seamount islets remain a taste choice (something to
  land on).
- **Layout:** continent arrangement is SF-187.
- **Needs** the Ocean kind in an ocean slot.
- **Size** global.
- **Rarity** all Ocean-kind bodies (1.1 % of planets).
- **Ch** H, L. **Gen** SPEC. **Cost** 0. **Ver** SV.

**SF-31 Coasts and shorelines** *(new)*. A shore band around sea level, shaped by slope and a wave proxy (air density
and fetch): pale beaches on gentle slopes, dark cliffs on steep ones, spits [GK]. The slope comes from the SF-02
gradient or the continent noise's derivative.
- **Needs** a sea or a painted liquid (SF-30, SF-33, SF-78).
- **Size** beaches 0.1-5 km, cliffs 10-500 m.
- **Rarity** every liquid body.
- **Ch** C, B, G. **Gen** FIELD in the shore band. **Cost** $. **Ver** SV. [surf. F7]

**SF-32 Relict shorelines** *(new)*. One to three faint terraces and colour lines along old liquid levels above
today's sea, or above dry basin floors, on drying worlds (the Mars "ocean shorelines" are debated [GK]).
- **Needs** past-wet (PS-12) with a lower level now.
- **Size** benches 10-100 m high.
- **Rarity** uncommon among past-wet bodies.
- **Ch** H, C. **Gen** FIELD (height-contour bands). **Cost** $. **Ver** SV. [surf. F7]

**SF-33 Seas of other liquids, painted** *(new)*. Methane and ethane, nitrogen, CO2, SO2, brine, sulfur, or lava seas on
bodies without an ocean slot.
- **Drawing:** a flat, glossy surface at a fill level inside basins (PS-15), treated like sea level for colour and
  biome (the lava-lake path already does this).
- **No KSP ocean:** no buoyancy and no splashing; vessels land on it as on ground.
- **Placement:** polar or basin-biased where the climate says so (Titan).
- **Needs** a liquid window in PS-14, using partial pressures for trace condensables (§5.2); one dominant liquid. SO2
  and NH3 seas need an SO2- or NH3-dominated atmosphere, which the stored molar mass never allows, so they are dropped.
- **Size** from crater lakes to seas of 1,000 km.
- **Rarity** among bodies with a non-water liquid window; the share is measured in the wave-0 census with partial
  pressures (the first draft's "thousands of census planets" used total pressure and is overstated).
- **With** excludes the KSP water ocean on the same body; favours SF-31, SF-76, SF-112.
- **Ch** H (flattening), C, B, G, L. **Gen** CAP or FIELD. Stage 1 fills below a height quantile inside a
  region mask; stage 2 uses SF-71 spill levels.
- **Cost** $. **Ver** SV. [atm. §5][surf. F6]

**SF-34 Liquid colour by liquid and content** *(new)*. Replace the constant ocean colour (`SurfaceTextures.cs:41-42`)
with a colour from the liquid (PS-14), sediment, life (PS-26) and the star:
- **Water:** blue in deep clear water, turquoise over sandy shallows, green with plankton or iron (Archean oceans),
  brown with sediment, very dark under M dwarfs.
- **Methane:** near-black and brownish under orange light.
- **Nitrogen and CO2:** dark and glassy.
- **Molten sulfur:** yellow, turning red-brown as it gets hotter (reflected colour, not glow: SF-51).
- **Lava:** black crust with glowing cracks.

- **Needs** a liquid.
- **Size** global.
- **Rarity** every liquid body.
- **Ch** L (scaled-map colour; near-surface tint of Laythe's material only if the pool allows it, UNVERIFIED), C.
- **Gen** SPEC. **Cost** 0. **Ver** cosmetic: the ocean surface colour lives in `SurfaceTextures`, outside the golden
  check, so no SV bump is needed unless a spec field is added. [atm. §6][A38]

### 4.4 Volcanism and active vents

**SF-35 Shield volcano** *(extend: B3 volcanoes, at most 5, `TerrainField.cs:372-611`)*. Count and size follow the
regime:
- **SL:** a few giants. Olympus Mons has 21.9 km of relief, is about 600 km across, has flanks of 2-4° and a nested
  caldera of 85 × 65 km, 3 km deep.
- **ML:** smaller shields in chains (SF-37).
- **EP and SQ:** many medium shields. Venus has about 85,000 edifices, 99 % under 5 km across, with a gap between 20
  and 100 km.

Variants (*taste*): rift-zone arms (a star-shaped plan), a basal escarpment, broad low "Venus" shields.
- **Needs** PS-09 active, or volcanism in the past.
- **Size** height up to h_max(g).
- **Rarity** common on active worlds.
- **With** favours SF-40, SF-41, SF-43; excludes MO.
- **Ch** H, C, B, E. **Gen** CAP. **Cost** as today. **Ver** SV. [T38][T30]

**SF-36 Volcanic rise** *(new)*. A continent-sized bulge carrying giant shields, like Tharsis (thousands of km across,
several km high), with radial graben and a chasma on its flank.
- **Needs** SL with a long-lived plume.
- **Size** a degree-2 to degree-4 bump, H × (1 − s²)².
- **Rarity** about a third of SL planets (*taste*). A signature feature.
- **With** places SF-35, SF-17 and SF-18 relative to itself.
- **Ch** H, C, B. **Gen** CAP. **Cost** $. **Ver** SV. [tect. V12]

**SF-37 Hotspot chain** *(new)*. A line of volcanoes, oldest and most eroded at one end, with a live volcano at the
other (the Hawaiian-Emperor chain is about 6,000 km long). A fixed mantle point plus the plate's Euler rotation carry
older edifices along a small circle; heights decay and summits flatten with age.
- **Needs** ML (SF-09).
- **Size** 6-30 edifices along 1,000-6,000 km.
- **Rarity** 0-3 per ML world.
- **With** favours SF-52 for the newest volcano.
- **Ch** H, C, B, E. **Gen** CURVE plus PTS. **Cost** $$ inside the chain cap. **Ver** SV. [tect. V2]

**SF-38 Stratovolcano** *(new)*. A steep cone with a concave profile, a summit crater, radial gullies, a snowcap and
lahars.
- **Needs** evolved, volatile-rich magma. Arcs (SF-11, SF-12) favour it, but composite volcanoes also stand away from
  subduction (Kilimanjaro, Erebus, Teide, Etna [GK]), so a low rate is allowed on SL and ML rift or hotspot settings.
  Explosive eruptions are suppressed under very dense air.
- **Size** 1-4 km relief, 10-40 km base on the real body, scaled by §4.0 with the slope cap (real 30° flanks over
  0.1 × widths would be far too steep).
- **Rarity** common on arcs; rare elsewhere.
- **Ch** H, C, B. **Gen** PTS on the arc list or hotspot points; a concave polynomial or smoothstep profile (no
  `exp` per vertex) with angular gully noise. **Cost** $$. **Ver** SV. [tect. V3]

**SF-39 Cone and small-shield fields** *(new)*. Tens to hundreds of scoria cones or small shields in a volcanic field.
This is the biggest variety per unit cost among volcanic features.
- **Needs** any volcanism, now or in the past.
- **Size** Earth cones 0.1-0.3 km high with height/width about 0.18. Mars cones reach 573 m with bases 2.6 × wider.
  Venus small shields are under 5 km. Base width grows at low g. Cones under about 1 km across on the KSP body go to
  the ground map.
- **Rarity** common on volcanic worlds.
- **Ch** H, C. **Gen** PTS inside a field mask (the `CraterField` pattern with a cone profile). **Cost** about 0.25 µs
  per scale inside the mask. **Ver** SV. [T40][T30]

**SF-40 Paterae** *(extend: calderas exist on shields)*. Standalone irregular, steep-walled, flat-floored volcanic
depressions with dark or glowing floors, often holding lava lakes. On big shields, nested calderas of 1-6 overlapping
circles.
- **Io:** 417 mapped, mean 41 km, range 2.5-203 km, most common size 15-20 km. 42 % have straight or irregular
  margins, only 8 % sit on low shields, and they are fewer and larger poleward of 25°.
- **Caldera size follows the magma reservoir, not 1/g:** Earth basalt shields 6.6 km, Mars 47.7 km (g = 3.7) but Venus
  about 68 km (g = 8.9). Reservoir size, depth and supply follow the regime (stagnant lids hold large, long-lived
  reservoirs), so sizes are drawn by regime: ML about 2-10 km; SL and EP about 20-90 km; HP paterae from Io's
  2.5-203 km distribution.
- **Needs** HP, or SL and EP for calderas.
- **Rarity** every HP world.
- **Ch** H, C, E. **Gen** PTS (polygon-warped pits) on a lattice search (hundreds per HP body). **Cost** $$. **Ver** SV.
  [T18]

**SF-41 Lava lake** *(extend: `TerrainLandforms.cs:749-765`, only in volcano calderas, one colour)*. Also put lakes in
patera floors, take the colour from SF-51, and add timing (SF-52):
- persistent lakes last decades (Erta Ale since 1967 or earlier);
- some come and go (Nyiragongo's re-formed after 12 years);
- Io's Loki Patera (about 200 km) overturns every 440-540 days, its front moving 1.2-1.7 km per day.

- **Needs** SF-35 or SF-40, with active heat.
- **Size** 0.1-200 km.
- **Rarity** common on HP worlds; uncommon elsewhere.
- **Ch** H, C, E, T. **Gen** CAP. **Cost** as today. **Ver** SV for placement; none for timing. [T19][T26][X14]

**SF-42 Lava flows, channels, rilles and canali** *(new)*. Lobate, darker albedo fans running downhill from vents;
leveed channels; sinuous rilles (lunar ones up to a few hundred km long and 0.5-3 km wide); Venus canali (Baltis Vallis
is 6,800-7,400 km long, 2.2 km wide and 46 m deep).
- **Needs** volcanism; canali need a hot surface and very fluid lava.
- **Size** as above; flow length grows with surface temperature and low viscosity.
- **Rarity** common on volcanic worlds; canali are rare.
- **Ch** C mostly, shallow H. **Gen** CAP colour lobes from vents in stage 1; MAP steepest-descent polylines in stage 2.
- **Cost** $ (stage 1), $$ (stage 2). **Ver** SV. [T35]

**SF-43 Lava tubes and skylights** *(new)*. Roofed lava channels shown by a sinuous chain of collapse pits and a faint
ridge on shield flanks. A PQS heightfield cannot hold a cave, so only the skylight pits are terrain; an enterable cave
would be a separate mesh prop with its own collider (out of scope for now).
- **Needs** SF-35 or SF-44.
- **Size** Earth tubes tens of metres; lunar tubes over 1 km may be stable, up to 5 km under thick roofs. Width ∝ 1/g
  (a roof-span law), then scaled by §4.0.
- **Rarity** uncommon.
- **Ch** H. **Gen** CURVE plus PTS pits, respecting the 300 m minimum radius. **Cost** $ inside the host cap. **Ver** SV.
  [T34]

**SF-44 Flood basalts and maria** *(new)*. Huge, fast outpourings of runny lava (over 0.1 million km² and over 0.1
million km³, mostly erupted in pulses of 1-5 Myr):
- **Look:** smooth dark plains, terraced "trap" edges, embayed older terrain, ghost craters (SF-61), wrinkle ridges
  (SF-20) and fewer craters, because the unit is younger (SF-05).
- **Locked moons:** concentrated on one hemisphere. About 17 % of the Moon is mare, mostly on the near side (the
  near-side placement waits for the facing-longitude fix, SF-07).
- **Mare fraction is bimodal** (*design*): none, 5-20 %, or 30-60 % (a "mare world"), so dead-lid bodies do not all
  look half-flooded.
- **Needs** volcanism now or in the past, plus basins or lowlands to fill.
- **Size** units 200-2,000 km.
- **Rarity** common on SL and DL worlds. It is the Moon look.
- **With** excludes HP (there everything is lava).
- **Ch** H, C, B. **Gen** FIELD: a warped cap or the low quantile of the continent noise; height pulled toward a flat
  level with terraced edges (reusing the mesa terraces). Older craters are embayed by the smooth fill factor of SF-05,
  never cut.
- **Cost** $. **Ver** SV. [T37]

**SF-45 Coronae** *(new)*. Circular to oval volcano-tectonic rings over rising plumes: a raised rim of concentric
fractures, an outer moat, an interior dome, plateau or sag, plus radial fractures and flows. Venus has 362 classic
coronae, 514 in an extended catalogue.
- **Needs** EP or SQ.
- **Size** 60-2,600 km, mean somewhat over 200 km.
- **Rarity** tens to hundreds per Venus-like world.
- **With** favours SF-18 and SF-42.
- **Ch** H, C. **Gen** PTS or CAP from a blue-noise point set: a radial rim + moat + interior profile, with concentric
  fracture texture cos(kr) × noise.
- **Cost** $$. **Ver** SV. [T28]

**SF-46 Pancake domes** *(new)*. Flat-topped, steep-sided domes of very viscous lava with cracked tops, often in
clusters of 3-10.
- **Needs** EP or SQ on hot worlds.
- **Size** 10-100 km across, usually under 1 km high (25 km by 750 m; 65 km by under 1 km).
- **Rarity** common on Venus-like worlds.
- **Ch** H, C. **Gen** PTS: a flat-topped polynomial profile shaped like H (1 − (r/R)⁶)^(1/3) without the per-vertex
  cube root, with a central pit and radial cracks; heights capped by the slope rule (§4.0). **Cost** $$. **Ver** SV.
  [T36]

**SF-47 Tuyas, maars and tuff rings** *(new)*. Flat-topped volcanoes erupted under ice sheets, and explosion craters
where magma met groundwater. They are strong "this planet makes sense" signals on cold, wet, volcanic worlds.
- **Needs** volcanism plus ice sheets (SF-85) or ground water (PS-12).
- **Size** tuyas 5-20 km; maars 0.1-3 km [GK].
- **Rarity** rare.
- **Ch** H, C. **Gen** PTS. **Cost** $. **Ver** SV. [tect. V13]

**SF-48 Plume deposit rings** *(new)*. Static colour rings around big plume vents:
- Pele's red ring is 1,200-1,400 km across; the ring radius is about 2H, with H = v²/2g.
- Red short-chain sulfur fades to yellow, white SO2 frost lies around vents, and wet volcanic worlds get dark ash.
- Snow blankets surround icy vents (SF-108).

- **Needs** HP, or IA vents.
- **Size** computed on the real body, then scaled by the radius ratio (§4.0): Pele's ring becomes 120-140 km across on
  a KSP Io, about a tenth of its circumference, as on the real Io.
- **Rarity** common on HP worlds.
- **Ch** C. **Gen** CAP. **Cost** $. **Ver** SV. [T21][A33]

**SF-49 Eruption plumes** *(new, timed)*. Plumes over active vents:
- **Vacuum:** ballistic umbrellas, H = v²/2g. Io's Pele type is 300-426 km high; the Prometheus type is about 100 km
  and long-lived.
- **Thin air:** the column rises, then drifts downwind (SF-08).
- **Dense air:** no explosive columns.
- **Earth-like air:** ash columns of 20-40 km, with height ∝ eruption rate^(1/4).

- **Needs** an active vent and its schedule (SF-52).
- **Size** computed on the real body, then scaled by the radius ratio (§4.0).
- **Rarity** HP worlds always have some; 1-3 visible at a time on active rocky worlds.
- **Ch** A, E, T. **Gen** COS: emitters spawned by a small plume manager that reads vent positions from the
  `TerrainField` within a distance budget, independent of PQS quad lifetimes (scatter-pattern emitters would exist only
  on max-level quads near the vessel); a faint sprite or nothing from orbit.
- **Cost** runtime only (§7.4). **Ver** none. [T21][T44]

**SF-50 Geysers, fumaroles and hot springs** *(new, timed)*.
- **Geysers:** Old Faithful erupts for 1.5-5 minutes, with intervals in two groups (about 65 minutes after short
  eruptions, about 91 after long ones, ± 10).
- **Fumaroles:** persistent steam with yellow sulfur rims.
- **Hot springs:** colour rings, which tie to SF-171.

- **Needs** liquid water near the surface plus heat, on rocky bodies: volcanic regions of wet worlds. Hot springs need
  T_boil(P) above the spring temperature: at 0.6 kPa water boils at about 273 K, so 330 K springs need roughly 20 kPa or
  more. Icy jets are SF-108, not this entry.
- **Size** vents of metres to tens of metres; sinter aprons up to 1 km.
- **Rarity** common in wet volcanic regions; rare overall.
- **Ch** S, T, G (sinter and mat decals). **Gen** PTS plus COS: props near the camera, and emitters from the plume
  manager (SF-49), not tied to quad lifetimes.
- **Cost** runtime only. **Ver** RV. [T25][tect. A2]

**SF-51 Glow colour by temperature** *(extend: the one global `LavaColor`, plugin `Pool/PGGlowMod.cs:24`)*. A per-body
glow colour from the lava type and temperature:
- dull red at about 800 K, cherry at 1,000 K, orange at 1,200-1,300 K, yellow at 1,500 K, yellow-white at 1,700 K and
  above;
- glow only for silicate or carbonatite lava at 800 K or more: visible incandescence starts near the Draper point
  (about 798 K), and sulfur boils at 718 K at 1 bar, so molten sulfur cannot glow at 1 bar or less; its red-brown is
  reflected colour (SF-34, SF-115);
- a blue sulfur flame (Kawah Ijen's "blue lava" is burning sulfur gas) only near vents on worlds with O2 in the air;
- natrocarbonatite erupts black and turns white within days;
- magma-ocean day sides glow orange-yellow.

- **Needs** SF-41, SF-149, SF-150.
- **Rarity** every glowing body.
- **Ch** E. **Gen** SPEC, sent to the glow shader as a per-body colour. **Cost** 0. **Ver** none, if derived from the
  stored spec. [atm. §6]

**SF-52 Activity classes and schedules** *(new)*. Each active-capable feature gets a class: extinct, dormant,
persistent, episodic, tidal, solar or seasonal. The class comes from the feature key's hash and the activity index
(PS-08), and the state at any time is a pure function of (feature key, UT) (§7). On active SL or ML worlds 5-15 % of
edifices are active-capable and 1-3 erupt visibly at a time; on HP worlds 30-60 % are persistent (*taste*).
- **Needs** PS-08.
- **Rarity** every active world.
- **Ch** T, E, A, S. **Gen** COS, as pure functions. **Cost** a few hash calls per feature per frame. **Ver** its own
  cosmetic version. [T20][T27][tect. §10]

### 4.5 Impacts

**SF-53 Crater population by age** *(extend: `CraterField` presence, fixed today and cut by air)*. Per crater scale k,
presence = min(equilibrium presence, production(age, D_k) / cell density(D_k)), per body. Old highlands saturate and
young surfaces show a few large fresh craters.
- **Size distribution:** cumulative counts follow N(>D) = c D^−b. On the lunar maria b = 2 below about 300 m
  (equilibrium), 3.4 from 300 m to 4 km, and 1.8 above 4 km.
- **Saturation:** geometric saturation is N = 1.54 D^−2, but the most cratered surfaces reach only 3-5 % of it.
- **Scales: at most 3 on the mesh.** The 300 m minimum radius allows a 4th scale only above a 243 km KSP radius (35 %
  of airless bodies in the audit), a 5th above 729 km (0.7 %) and a 6th never; 79 % of bodies already have 3 scales,
  and each extra scale costs 0.25-0.43 µs on every vertex (+10-20 % on its own). So: keep at most 3 mesh scales, allow
  a 4th only above about 250 km KSP radius when the cost ledger pays for it, and put craters under 300 m in the
  ground-map normals (cosmetic, `GroundMap.Version`).
- **Age shows through** presence, depth and degradation per body, plus the per-unit fill factor of SF-05 (embayment)
  and one young scale with low presence everywhere. Presence never varies by unit at the vertex (no cut craters).

- **Needs** SF-05.
- **Rarity** every body; none on HP and MO.
- **Ch** H, C, B. **Gen** PTS. **Cost** 0 when the scale count does not grow; 0.25-0.43 µs per added scale. **Ver** SV.
  [P1][G29][G30]

**SF-54 Gravity-scaled crater morphology** *(extend: one bowl profile today; B6 rayed craters already have peaks and
terraces)*. One profile function of t = D / D_sc, with one extra branch per crater hit:
- **Simple bowls** below the transition: depth about D/5, rim 0.04 D, ejecta to about one diameter beyond the rim,
  thinning as (r/R)^−3.
- **Complex craters** above it: 2-4 noisy terrace steps, a flat floor, and a central peak 0.22 D wide. Lunar depths
  grow only from 3 km at D = 20 km to 6 km at 400 km.
- **Peak rings** at 0.5 D above about 140 km on the Moon (20 km on Earth).
- **Central pits** of 0.1-0.2 D on ice instead of peaks, for D above about 2-3 × D_sc.
- **Transition, rock:** D_sc = 15 km × 1.62/g (Moon 15-20 km, Earth 3.2 km).
- **Transition, ice:** D_sc ≈ 4 km × (1 m s⁻² / g). Measured transitions are about 3 km on Ganymede and Callisto and
  about 4 km on Europa (Schenk 1991 and 2002, summarised in https://arxiv.org/pdf/2309.03861 and
  https://arxiv.org/pdf/1711.08997). The rock law would give 17 km for Ganymede, 2.5-3 × too large.
- **Depth on ice:** complex craters on Ganymede and Callisto are 60-70 % shallower than lunar ones
  (https://ntrs.nasa.gov/citations/19910066023), so complex depth and rim height on ice are about 0.3-0.4 of the lunar
  values. This shapes every icy body (the white icy cratered ball is 12.8 % of bodies).

- **Needs** nothing.
- **Rarity** every cratered body.
- **Ch** H. **Gen** PTS (profile). **Cost** about equal to today. **Ver** SV. [P1][P2][G31]

**SF-55 Multi-ring basins** *(extend: B3 basins, two rings, only below 1 kPa)*. Three to five inward-facing scarps at a
ring ratio near √2 (about 1.4) plus noise. The smallest lunar one is 410 km across. Multi-ring basins are common on the
Moon, Mercury and Mars (Pike and Spudis 1987 measured ring spacing on all three,
https://pubs.usgs.gov/publication/70014227); whether Caloris counts is debated, though it is usually listed as
multi-ring. Callisto and Ganymede have them too. The icy variant (Callisto's Valhalla, 4,000 km) has 20-40 narrow,
outward-facing graben rings of decaying depth.
- **Needs** an old surface; the icy variant needs a thin lithosphere over a weak layer.
- **Size** 400-4,000 km.
- **Rarity** by real radius and unit age: P ≥ 0.5 for old bodies with R ≥ 1,500 km, lower for small bodies
  (*taste*). Essentially every large, old body in the Solar System shows at least one basin of 400 km or more. Only the
  Valhalla-type icy variant with many rings is rare. A signature feature.
- **Ch** H, C, B. **Gen** CAP. **Cost** as today. **Ver** SV. [P1]

**SF-56 Rayed and oblique craters** *(extend: B6 rayed craters, `TerrainLandforms.cs:583-676`)*. Add an impact azimuth
and angle per crater:
- asymmetric ejecta below about 45°, an empty uprange wedge near 30°, a "butterfly" near 10°, and elliptical craters
  below about 6°;
- about 1 in 20 rayed craters is a butterfly (*taste*);
- rays fade over about 1 Gyr, faster nearer the star, so their presence follows the unit age (SF-05) and insolation
  (PS-01).

- **Needs** under about 1 kPa.
- **Size** as today (radius 3-25 km).
- **Rarity** common on airless bodies.
- **Ch** H, C. **Gen** CAP. **Cost** as today. **Ver** SV. [P1][P28]

**SF-57 Secondaries and catenae** *(extend: chains along B6 rays)*. Secondary craters reach at most about 4 % of the
primary's diameter. Near the primary they are shallow, clustered and in "herringbone" chains. Catenae, straight rows
of equal craters from tidally split impactors, are a rare extra on moons of giants [GK].
- **Needs** a large primary (because of the 300 m minimum radius); catenae need a moon of a giant.
- **Rarity** common (secondaries); rare (catenae).
- **Ch** H. **Gen** CURVE plus PTS. **Cost** $ inside the host cap. **Ver** SV. [P1]

**SF-58 Palimpsests and relaxed craters** *(new)*. On warm ice, crater relief relaxes by viscous flow, leaving flat
bright discs or faint-rimmed shallow craters. Ganymede needs 40-50 mW/m² for about 1 Gyr to relax craters of 10 km and
more. A relaxation factor per crater from size, heat flow (PS-05, PS-06) and age flattens relief, largest first, but
keeps the bright disc.
- **Needs** an icy crust, an old surface and once-high heat flow (IA or ID with PS-10).
- **Rarity** common on large icy moons.
- **Ch** H, C. **Gen** PTS (profile factor). **Cost** $. **Ver** SV. [P4]

**SF-59 Atmospheric screening** *(replaces: crater presence × 0.6 at 1-10 kPa and × 0.3 above,
`SurfaceGenerator.cs:161-167`)*. A minimum crater size that grows with the air column mass P/g, anchored on Venus and
Earth.
- **Venus** (9 MPa) has no craters below 1.5-2 km and few small ones; 16 % are multiple clusters from broken
  impactors.
- Some craters become clusters of 2-5. A few fresh ones get a dark downwind parabola halo.

- **Needs** air.
- **Rarity** every body with air.
- **With** excludes rays (SF-56) under thick air.
- **Ch** H, C. **Gen** PTS (presence and size rule). **Cost** 0. **Ver** SV. [P3]

**SF-60 Rampart craters** *(new)*. Fluidised ejecta: a flat sheet ending in a lobed rampart at 1.5-3 crater radii,
thought to show ground ice or water (Mars).
- **Needs** ground ice: PS-12 ice-rich, or past-wet and cold.
- **Rarity** uncommon.
- **Ch** H, C. **Gen** PTS (ejecta profile with angular lobes). **Cost** $. **Ver** SV. [P1]

**SF-61 Degradation and ghost craters** *(new)*. A per-crater age (a hash plus the unit age) lowers the rim, fills the
floor, softens the profile and removes the ejecta. The agent sets the style:
- airless bodies: small impacts only;
- past-wet bodies: gullies in the inner walls;
- windy bodies: sand fill and crenulated rims;
- flood plains: ghost craters, rims poking through the plains (SF-44).

- **Needs** nothing.
- **Rarity** every cratered body.
- **Ch** H, C. **Gen** PTS (one parameter, no new search). **Cost** about 0. **Ver** SV. [P1]

**SF-62 Basin antipode terrain** *(new)* [GK]. Hilly, lineated, broken ground at the antipode of a giant basin, where
seismic waves focused (Mercury, opposite Caloris).
- **Needs** a large SF-55 basin.
- **Size** a cap of 500-1,000 km.
- **Rarity** rare.
- **Ch** H, C. **Gen** CAP: chaotic hummocky noise. **Cost** $. **Ver** SV.

### 4.6 Wind

**SF-63 Dune types** *(extend: linear and barchan ergs, `TerrainLandforms.cs:266-351`)*. Pick the type per erg from a
sand-supply draw and the wind's directionality (SF-08):
- **barchans:** scarce sand, one wind;
- **transverse ridges:** more sand, the same wind;
- **linear:** two winds;
- **star:** many wind directions and plenty of sand;
- **finger dunes and barchan trains** on hard ground;
- **parabolic:** only on vegetated bodies (L4 and up);
- **sublimation dunes** on nitrogen worlds (Pluto has 0.4-1 km dunes of methane-ice grains).

Grain material sets the colour: quartz, dark basalt, white gypsum, dark organics (Titan), ice or ash.
- **Needs** enough air, loose grains, no ocean or ice cover. Sublimation dunes need only an effective volatile
  atmosphere above about 0.1 Pa (Pluto's formed at about 1 Pa; §5.2).
- **Rarity** about half of dry bodies with moderate air (*taste*).
- **With** excludes oceans, ice caps, truly airless bodies, and plants except for parabolic dunes.
- **Ch** H, C, B, G. **Gen** CAP plus ORIENT in cap-local coordinates (§4.0), one wind direction per erg (SF-08).
  **Cost** as today. **Ver** SV. [P5][P8][G33]

**SF-64 Dune size from air density** *(extend: fixed crests of 25-110 m and wavelengths of 1.2-2.6 km today)*.
- **Elementary wavelength** = k (ρ_grain / ρ_air) × d, with k tuned so Earth gives about 20 m. This scaling holds
  over almost five decades.
- **Giant dune spacing** is 1-3 km, capped by the boundary-layer depth.
- **Threshold:** the impact-to-fluid threshold ratio is about 0.1 on Mars, 0.8 on Earth, and above 1 on Venus and
  Titan.
- Wavelengths under about 300 m on the KSP body go to the ground map (SF-68).

- **Needs** SF-63.
- **Rarity** every erg.
- **Ch** H. **Gen** SPEC. **Cost** 0. **Ver** SV. [P6][P7][G32]

**SF-65 Yardangs** *(new)*. Streamlined wind-cut ridges in soft layered rock, aligned with the prevailing wind.
- **Needs** air, a steady wind and soft deposits (ash, dust).
- **Size** length to width 3:1-4:1; metres to 200 m high, several km long.
- **Rarity** about 1 in 15 dry bodies with air (*taste*).
- **Ch** H, C. **Gen** CAP plus ORIENT: Worley distance stretched 3-4 × along the wind, ridge = 1 − distance,
  sharpened; caprock colours from the mesa strata. **Cost** $$ inside. **Ver** SV. [P9]

**SF-66 Dust mantles** *(new)*. Fine dust that buries small relief and shifts colour toward the dust colour: Mars's
bright regions; ponded dust on crater floors of small airless bodies [GK].
- **Needs** fine dust and low gravity, or dusty air.
- **Size** regions of 100-3,000 km.
- **Rarity** common.
- **Ch** H (damps fine relief), C, G. **Gen** FIELD (a low-frequency mask). **Cost** $. **Ver** SV. [surf. A4]

**SF-67 Wind streaks** *(new)*. Bright or dark teardrop tails downwind of craters and hills (Mars, Venus, Triton).
- **Needs** air or a trace atmosphere, and SF-08.
- **Size** 1-5 × the obstacle.
- **Rarity** common on bodies with air.
- **Ch** C. **Gen** CAP on the largest craters only. **Cost** $. **Ver** SV. [surf. A5]

**SF-68 Ripples** *(new)*. Metre-scale ripples and larger transverse aeolian ridges, oriented by SF-08.
- **Needs** SF-63 or dusty plains.
- **Size** 0.1-50 m.
- **Rarity** common on dune bodies.
- **Ch** G. **Gen** GMAP (`24-ground-detail.md`). **Cost** 0 per vertex. **Ver** GV. [surf. A6]

**SF-69 Dust-devil tracks** *(new)*. Dark, crossing, sinuous streaks on dry sunlit ground.
- **Needs** thin to moderate air (Mars-like), dry ground.
- **Size** 10-200 m wide, km long.
- **Rarity** common on Mars-likes.
- **Ch** G, C (faint mottling from orbit). **Gen** GMAP. **Cost** 0. **Ver** GV. [atm. §8]

**SF-70 Inselbergs and desert pavement** *(new)* [GK]. Isolated rock hills rising from plains (Uluru), and dark,
varnished stone pavement on old desert plains.
- **Needs** dry air worlds, old surfaces.
- **Size** hills 0.5-5 km.
- **Rarity** uncommon.
- **Ch** H, C, G, S. **Gen** PTS plus a colour field. **Cost** $. **Ver** SV. [exotic §2.4]

### 4.7 Rivers, lakes and layered terrain

**SF-71 Drainage and hydrology map** *(new, stage 2)*. Built once per (seed, version) inside `Generate`, never in the
`TerrainField` constructor:
- a cube map of 6 × 64² to 6 × 128² cells sampled from the **continent noise only** (a few coarse octaves, no craters
  or features). Drainage order does not change under a positive amplitude scale or the sea-level offset, so the map is
  independent of the span fit and is built once and cached across `Generate`'s passes. Routing on full heights would be
  circular (the map is sampled from the field whose heights it then changes) and would cost 98k-393k samples at about
  2.1 µs: 0.2-0.8 s per build under Mono, repeated up to four times per body;
- Priority-Flood depression filling, flow routing and accumulation;
- lake levels and glacier cover;
- channel and shore polylines.

**Stored compactly.** The results go into the spec: sink and lake levels and a few hundred channel vertices, so
`TerrainField` needs no rebuild and looks up rivers per vertex through a per-face bucket grid built in its constructor
from the stored polylines.

**Determinism rules:** `DetMath` only, a fixed cell order, ties broken by index, no float sums in varying order. The
map depends only on seed and version, never on the KSP mesh. `Generate` on the main thread (`SystemLoader.LoadNow`'s
one-frame path) and `GoldenCheck --validate` (545,000 bodies) pay the build, so it must stay within its budget.
- **Needs** a liquid now or past-wet (PS-12, PS-16).
- **Rarity** every such body.
- **Ch** H, C, B, L through SF-72 to SF-79 and SF-88. **Gen** MAP.
- **Cost** $$$: about 25-100 ms per build under Mono (24k-98k continent samples) [estimate], plus 0.1-0.5 µs per lookup
  inside channel buckets. **Ver** SV. [G17][G19][G20][G21][surf. §4.5]

**SF-72 Rivers** *(new)*. Channels from SF-71 above an area threshold.
- **Shape:** depth ∝ area^0.3-0.5; meanders as a sine offset along the curve.
- **Network:** Earth networks follow Hack's law (main length ∝ area^0.6) with bifurcation ratios of 3-5. Titan's
  are dendritic, parallel or rectangular (fault-controlled).
- **Drawing:** water rivers are painted, not KSP water.

- **Needs** PS-16 with rain or melt.
- **Size** widths 0.05-5 km; long rivers run thousands of km.
- **Rarity** every body with a liquid cycle.
- **Ch** H, C, B, L. **Gen** MAP plus a per-vertex distance lookup. **Cost** $$ (gated). **Ver** SV. [P10][P11]

**SF-73 Relict valley networks** *(new)*. Dry, degraded networks with low drainage density, cut by later craters
(Mars's Noachian valleys).
- **Stage 1:** gully-noise erosion on the coarse octaves inside a mask gives a valley-like look without the map [G26].
- **Stage 2:** real networks from SF-71.

- **Needs** past-wet (PS-12).
- **Rarity** about half of past-wet dry bodies (*taste*).
- **Ch** H, C. **Gen** FIELD (stage 1); MAP (stage 2). **Cost** $$ in masks. **Ver** SV. [P10]

**SF-74 Incised gorges** *(new)*. Where a river crosses high, steep ground: deepen and widen with stepped walls
(reusing the mesa strata).
- **Needs** SF-72 or SF-73 plus uplift.
- **Size** 0.5-30 km wide, 0.2-2 km deep.
- **Rarity** uncommon.
- **Ch** H, C. **Gen** MAP. **Cost** $ (gated). **Ver** SV. [surf. F2]

**SF-75 Outflow channels** *(new)*. Flood channels from suddenly released groundwater: a collapsed source depression,
then a trough with teardrop islands and grooves aligned with the flow.
- **Needs** past-wet rocky body.
- **Size** hundreds to thousands of km long, tens of km wide.
- **Rarity** 1-3 each on about 1 in 20 past-wet rocky bodies (*taste*). A signature feature.
- **Ch** H, C, B. **Gen** CAP; the path follows the generator's 2,048 coarse samples downhill (stage 1) or SF-71.
- **Cost** $$ inside. **Ver** SV. [P10][surf. F3]

**SF-76 Deltas** *(new)*. A fan just above the liquid level with 2-6 distributaries, at a river mouth into a sea or
lake. The type follows a tide proxy (moon mass and distance) and a wave proxy (air density): river-dominated
(bird's-foot), wave-dominated (smooth arc) or tide-dominated (funnel with bars). Relict deltas sit in crater lakes on
past-wet bodies (Jezero [GK]).
- **Needs** SF-72 plus a sea or lake.
- **Size** 1-200 km.
- **Rarity** common on bodies with rivers.
- **Ch** H, C. **Gen** MAP. **Cost** $. **Ver** SV. [surf. F4]

**SF-77 Alluvial fans** *(new)*. Sediment cones where steep channels reach a plain, with slopes of a few degrees (inside
craters on Mars).
- **Needs** SF-72 or SF-73.
- **Size** 1-50 km.
- **Rarity** common where channels exist.
- **Ch** H, C. **Gen** MAP. **Cost** $. **Ver** SV. [surf. F5]

**SF-78 Lakes of any liquid** *(new)*. The level is a share of the basin's spill depth set by humidity. Lakes are
drawn as painted flat liquid, treated like sea level for colour and biome.
- **Titan:** lakes cover about 12 % of 50-90°N but only 0.3 % of the matching southern area. Small lakes have raised
  rims and steep walls.
- **Stage 1:** before SF-71, a thresholded noise inside basins and polar masks.

- **Needs** PS-14 and PS-15.
- **Size** 0.5-1,000 km.
- **Rarity** common among bodies with a liquid window.
- **Ch** H, C, B, L. **Gen** MAP (stage 2), FIELD (stage 1). **Cost** $. **Ver** SV. [P12][X25][surf. F6]

**SF-79 Dry lakebeds** *(new)*. Flat, bright floors with crack polygons, in basins the climate leaves dry.
- **Needs** basins plus a past or seasonal liquid.
- **Size** 1-300 km.
- **Rarity** common on dry and past-wet bodies with air.
- **With** favours SF-112 and SF-92.
- **Ch** H (flat), C, B, G. **Gen** MAP, or FIELD in stage 1. **Cost** $. **Ver** SV. [surf. F8]

**SF-80 Gullies and the erosion filter** *(new)*. Small channels on steep, shaded slopes of cold bodies (Mars), and a
gully-noise erosion filter steered by the terrain gradient. The filter is reimplemented from the published
description; the original code is MPL-2.0 and is not copied.
- **Needs** relief, and a fluid or frost cycle.
- **Size** 10 m to 2 km.
- **Rarity** common.
- **Ch** G (the ground-map normals); H only in coarse octaves inside masks.
- **Gen** GMAP mostly. **Cost** 1-2 µs if run per vertex, so ground map only. **Ver** GV, plus SV if heights change.
  [G26][surf. F9]

**SF-81 Tidal flats** *(new)*. Wide intertidal mud flats with branching channels and ripples, on ocean planets with
strong tides. A planet locked to its star feels a static stellar tide with no daily cycle, so the star raises no
intertidal flats on a star-locked planet (50 % of planets).
- **Tide proxy:** Σ M / a³ over the bodies that move across the sky (the star only if the planet is not star-locked,
  plus unlocked moons), plus a small libration term ∝ e for locked planets.
- **Needs** Ocean kind plus a strong tide proxy.
- **Size** bands 1-50 km wide just above sea level.
- **Rarity** rare.
- **Ch** C, G, B. **Gen** FIELD in the shore band. **Cost** $. **Ver** SV. [exotic §2.18]

**SF-82 Mesas and layered terrain** *(extend: mesa fields, `TerrainLandforms.cs:353-459`)*. Add a terrace probability
and strata count from the sediment history, layered mounds inside large craters (Gale's Mount Sharp [GK]), cuestas and
bright layered deposits.
- **Needs** air now or in the past, plus soft sediments.
- **Size** as today (150-600 m high mesas); mounds up to 5 km.
- **Rarity** as today, moved by PS-12.
- **Ch** H, C, B. **Gen** CAP. **Cost** as today. **Ver** SV. [G15][procgen §3.10]

### 4.8 Ice, glaciers and frozen ground

**SF-83 Ice caps by species** *(extend: caps from T_eq bands, one colour (0.92, 0.94, 0.97),
`SurfaceGenerator.cs:289-305`)*. The cap edge follows the polar temperature (PS-20) and the species follows PS-14:
- white water ice; a CO2 slab (white to slightly grey-blue); pinkish nitrogen and methane frost tinted by tholin;
- no cap above the species' frost point;
- eccentric orbits make the two caps unequal;
- locked bodies (SF-07) get night-side and antistellar ice instead of polar caps.

- **Needs** a condensable at the cold pole (§5.2).
- **Size** from 1° caps to 60° latitude.
- **Rarity** common.
- **Ch** C, B, G, plus a thin H dome on thick caps. **Gen** FIELD. **Cost** as today. **Ver** SV. [atm. §9][surf. G1]

**SF-84 Seasonal frost fringe** *(new)*. A patchy frost band equatorward of the permanent cap. Its width grows with
sin(effective tilt), using `TemperatureOffsets`' season amplitude (30 K × k × |sin tilt|) at the pole. The terrain
colour shows the band statically; a time-varying fringe needs the shader or scaled-map option (§7.4).
- **Needs** PS-18 tilt above about 5°, and a condensable.
- **Size** 2-20° of latitude.
- **Rarity** common among unlocked bodies with air.
- **With** excludes locked or zero-tilt bodies (F10).
- **Ch** C, G, optionally T. **Gen** FIELD. **Cost** $. **Ver** SV. [atm. §9][A41][A42]

**SF-85 Ice sheets and snowball worlds** *(new)* [GK]. Continental ice sheets flattening high ground and high
latitudes. On a snowball world, ice covers everything except thin equatorial ice or open-water patches. Above about 54°
of tilt an equatorial ice belt is possible (disputed [A41]).
- **Needs** water (PS-12) and, from the climate field (SF-06), an annual-mean local temperature below about 263 K plus
  precipitation (or ice-rich ground). Earth keeps the Antarctic and Greenland sheets at a 288 K global mean. A global
  mean below about 250 K is the gate for snowball worlds only.
- **Size** sheets up to 4 km thick.
- **Rarity** uncommon among wet bodies; snowballs are rare.
- **With** favours SF-47, SF-88, SF-89.
- **Ch** H, C, B, G. **Gen** FIELD from the climate field. **Cost** $. **Ver** SV.

**SF-86 Sea ice and ice shelves** *(new)*. KSP's ocean is one sphere with no surface texture of our own, so sea ice
cannot sit on it.
- **Ice shelves:** terrain raised slightly above sea level at cold coasts and at eyeball-world edges: flat white
  surfaces with a cliff front.
- **Pack ice and drift streaks** (pointing toward the day side on eyeballs) are painted in the scaled-map ocean only.

- **Needs** Ocean kind plus cold regions (SF-06, SF-07).
- **Size** shelves 10-500 km.
- **Rarity** common on cold ocean worlds.
- **Ch** H, C, L (scaled map). **Gen** FIELD. **Cost** $. **Ver** SV. [X21][exotic §2.1]

**SF-87 Polar layered deposits** *(new)*. A dome of dusty ice layers inside a cap, cut by spiral troughs with steep
equator-facing walls and strata colours, and one deep chasma. Mars's northern deposit is about 1,000 km across and
2-3 km thick, and Chasma Boreale is up to 2 km deep. The troughs follow log spirals: angle + a ln r.
- **Needs** a cap (SF-83) plus air and dust.
- **Size** as above.
- **Rarity** about 1 in 3 capped bodies with air (*taste*). A signature feature.
- **Ch** H, C, B. **Gen** CAP. **Cost** $$ inside. **Ver** SV. [P17]

**SF-88 Valley glaciers, cirques and fjords** *(new)*. Glaciers follow the SF-71 routing downhill where ice covers the
ground, carving U-shaped floors, with fjords where paths reach the sea. Stage 1 has cirque bowls only: PTS hollows
near peaks above the snow line. Mars has over 1,300 glacier-like forms in its mid-latitudes, and Pluto's nitrogen ice
flows into Sputnik Planitia.
- **Needs** ice that flows at the local temperature, accumulation and relief, now or in the past.
- **Size** valleys 1-10 km wide.
- **Rarity** common on cold wet worlds.
- **Ch** H, C, B. **Gen** MAP (stage 2), PTS (stage 1). **Cost** $ (stage 1). **Ver** SV. [P18][P19]

**SF-89 Moraines, eskers and drumlins** *(new)*.
- **Moraines:** debris arcs around glacier ends.
- **Eskers:** low, winding ridges along former meltwater paths (up to hundreds of km on Earth).
- **Drumlins:** fields of streamlined hills (ORIENT along the old ice flow).

- **Needs** glaciers with a warmer past.
- **Size** ridges 10-50 m high.
- **Rarity** uncommon.
- **Ch** H, C. **Gen** MAP plus ORIENT. **Cost** $. **Ver** SV. [surf. G4]

**SF-90 Debris-covered glaciers and lobate aprons** *(new)*. Rock-covered ice flowing from cliffs into convex, lobed
aprons with concentric ridges, in a mid-latitude band on cold bodies with ground ice (Mars).
- **Needs** ground ice plus steep walls.
- **Size** aprons 5-50 km.
- **Rarity** uncommon.
- **Ch** H, C. **Gen** CAP attached to walls. **Cost** $. **Ver** SV. [P18]

**SF-91 Polygons and patterned ground** *(new)*. Crack networks from seasonal freezing, which also give the crack
pattern of dry lakebeds and salt crusts. Mars has 5-20 m polygons, high-centred at high latitude. Earth has ice-wedge
polygons of 10-30 m and stone circles of 1-3 m.
- **Needs** ground ice plus seasons, or a drying crust.
- **Rarity** common on cold bodies.
- **Ch** G. **Gen** GMAP (Worley edges). **Cost** 0. **Ver** GV. [P15]

**SF-92 Pingos** *(new)*. Ice-cored hills with summit pits, mostly in drained lake basins.
- **Needs** a cold body with ground ice; SF-79 basins.
- **Size** up to about 70 m high and 600 m across, so mostly ground map, with a small height bump.
- **Rarity** rare.
- **Ch** H, G. **Gen** PTS. **Cost** $. **Ver** SV. [surf. G7]

**SF-93 Scalloped depressions** *(new)*. Rimless pits where ground ice sublimates, with a steep pole-facing scarp; pits
merge by taking the deepest.
- **Needs** ground ice under thin air.
- **Size** 0.1-several km [GK].
- **Rarity** uncommon.
- **Ch** H, C. **Gen** PTS with a sun-oriented asymmetric profile. **Cost** $$ in masks. **Ver** SV. [P15]

**SF-94 CO2 sublimation pits** *(new)*. "Swiss cheese" pits in a flat, bright CO2 slab with dark floors. On Mars the
pits are cut in layers about 2 m thick, and their walls retreat about 3 m per Mars year (up to 8). On Pluto, Sputnik's
ice holds pits hundreds of metres deep where convection cells are absent.
- **Needs** a CO2 cap (SF-83).
- **Size** tens of m to 1 km.
- **Rarity** uncommon.
- **Ch** C, G. **Gen** GMAP plus colour. **Cost** 0. **Ver** GV, SV. [P16][P19]

**SF-95 Nitrogen convection cells** *(new)*. A flat basin fill split into polygonal cells by troughs, with domed
centres, pits where cells are absent, and blocky hills along the edge. Sputnik Planitia's cells are 10-40 km across, in
a nitrogen ice layer several km thick, with surface velocities near 10 cm per year.
- **Needs** soft volatile ice at about 40 K filling a large basin (SF-55 or a B3 basin).
- **Rarity** about 1 in 5 nitrogen worlds with a big basin (*taste*). A signature feature.
- **Ch** H, C, B. **Gen** CAP with a Worley network. **Cost** $$ inside. **Ver** SV. [P19][X16]

**SF-96 Penitentes and bladed terrain** *(new)*. Sublimation blades aligned along the sun's path, carved in methane-rich
ice under strong sun. Pluto's Tartarus Dorsa blades are 3-5 km apart and about 500 m deep; on Earth they are metres
tall.
- **Needs** sublimating ice, thin dry air or an effective volatile atmosphere (§5.2), high sun.
- **Size** as above on the real body, scaled by §4.0: Pluto's 3-5 km blades become 300-500 m apart on a KSP Pluto, so
  their relief must be cut to the slope cap (500 m deep blades at that spacing are impossible on the mesh) or moved to
  the ground map; texture scale elsewhere.
- **Rarity** rare.
- **Ch** H, G. **Gen** ORIENT in cap-local coordinates (§4.0): ridged noise along the meridian, warped. **Cost** $$ in
  masks. **Ver** SV. [P20][X37]

**SF-97 Knobby sublimation terrain** *(new)*. Sublimation wears ridges and rims into knobs with frosted bright tops
over dark lag (Callisto). Fine relief is thresholded: below a level it is flattened and darkened, above it is kept and
brightened. The smallest crater scales are weakened.
- **Needs** ID at about 100-160 K, where water ice sublimates slowly (*taste*).
- **Rarity** common on dead icy moons close enough to their star.
- **Ch** H, C. **Gen** FIELD. **Cost** $. **Ver** SV. [P21]

**SF-98 Cold-trap polar crater ice** *(new)* [GK]. Bright ice on permanently shadowed crater floors near the poles of
airless, low-tilt bodies, even hot ones (Mercury, the Moon).
- **Needs** airless, rocky, and an obliquity relative to the star under about 2°. For moons that is the parent's tilt
  plus the moon's inclination (PS-18), so moons of strongly tilted giants have no permanent shadow.
- **Size** crater floors within about 10° of the poles.
- **Rarity** uncommon.
- **Ch** C, G. **Gen** FIELD: the crater-bowl mark × a polar mask. **Cost** $. **Ver** SV.

### 4.9 Ice shells

Shared needs: an ice shell over a liquid or warm layer (PS-24) and a young surface (Europa's is 40-90 Myr old per NASA,
20-200 Myr in a recent review). These features exclude dense craters on the same unit. Two kinds of active shell
(§3.3): **IA-tidal** (q_tide at Enceladus level or more) records daily tidal flexing (lineae, cycloids, double ridges,
bands, chaos, lenticulae, tiger stripes, plumes), which radiogenic heat on a large body cannot produce. **IA-convective**
(large, warm, radiogenic or past heat) gets grooved terrain, cryolava plains, domes and relaxed craters only. A census
test checks that active shells of both kinds are 5-10 % of icy bodies.

**SF-99 Lineae and cycloids** *(extend: today an accent noise pattern of IcyMoon looks)*. Long cracks crossing in great
and small circles, and cycloids (chains of cusped arcs from changing tidal stress). The dark tint fades with age, and
newer cracks cut older ones.
- **Needs** IA-tidal.
- **Size** hundreds to thousands of km long.
- **Rarity** common on IA bodies.
- **Ch** C, H (shallow). **Gen** CURVE from hashed starts, culled by caps or bands. **Cost** $$. **Ver** SV.
  [P24][audit, crack net]

**SF-100 Double ridges** *(new)*. A trough between two ridges, straight for over 1,000 km: the most common Europa
landform. Older generations are lower and brighter.
- **Needs** IA-tidal, SF-99.
- **Size** hundreds of m wide (under 5 km); crests rarely over 300 m. Needs the minimum-width rule on KSP bodies.
- **Rarity** common on IA bodies.
- **Ch** H, C. **Gen** CURVE: two Gaussians and a narrow trough. **Cost** $$. **Ver** SV. [P24]

**SF-101 Bands** *(new)*. Where cracks pulled apart and new ice filled the gap: flat or finely striated strips.
- **Needs** IA-tidal.
- **Size** about 5-30 km wide [GK].
- **Rarity** common on IA bodies.
- **Ch** H, C. **Gen** CURVE. **Cost** $. **Ver** SV. [P24]

**SF-102 Chaos** *(new)*. Crust broken into tilted rafts, each carrying a rotated piece of the old pattern, in a low
hummocky matrix. On Europa it is reddish-brown, from irradiated salts. Chaos covers about 30 % of mapped areas at
200 m resolution (40 % or more after bias correction).
- **Needs** IA-tidal.
- **Size** patches 10-1,000 km; small features peak at 4-8 km.
- **Rarity** common on IA bodies.
- **Ch** H, C, B. **Gen** CAP with a Voronoi raft field inside. **Cost** $$ inside. **Ver** SV. [P25][X40]

**SF-103 Lenticulae** *(new)*. Rimless domes, pits and spots, reddish.
- **Needs** IA-tidal.
- **Size** 4-20 km.
- **Rarity** common on IA bodies.
- **Ch** H, C. **Gen** PTS. **Cost** $$. **Ver** SV. [P25]

**SF-104 Grooved terrain** *(new)*. Bright lanes of parallel ridges and grooves cutting dark, old, cratered terrain
(Ganymede). Two unit types: dark old, with full craters and concentric furrows around one ancient centre; and bright
young, with fewer craters and |sin| ridges, one direction per lane. Lane edges are Voronoi edges of a few large cells.
- **Needs** a large icy body: IA-convective today, or ID with past heating (PS-10).
- **Size** lanes 10-100 km wide; ridges 1-2 km apart.
- **Rarity** uncommon. A province type.
- **Ch** H, C, B. **Gen** FIELD (province) plus ORIENT. **Cost** $$. **Ver** SV. [P26][T33]

**SF-105 Tiger-stripe fissures** *(extend: vent fields, `TerrainLandforms.cs:678-747`, gated by style today)*. Gate on
computed tidal heat (PS-06) instead of the style. Place them at a pole, or at the latitude tidal stress favours
(*taste*).
- **Needs** IA-tidal (q_tide at or above about 0.01-0.02 W/m², Enceladus level).
- **Size** Enceladus has four fractures about 130 km long and 35 km apart, with 101 geysers.
- **Rarity** common on small active icy moons.
- **Ch** H, C, B, T (through SF-108). **Gen** CAP. **Cost** as today. **Ver** SV. [T23]

**SF-106 Cryovolcanic domes** *(new)*. Hummocky bright or dark mounds with a central pit and few craters. Pluto's Wright
Mons is about 150 km across and 4 km high, with a central depression 40-45 km wide; Ceres's Ahuna Mons is about 4 km
high and 17 km wide [GK].
- **Needs** an ocean or slush layer, often ammonia-rich (PS-24).
- **Rarity** uncommon on active or once-active icy bodies.
- **Ch** H, C. **Gen** PTS or CAP. **Cost** $. **Ver** SV. [T42]

**SF-107 Cryolava plains** *(new)*. Smooth, bright plains embaying craters (Ariel, Ganymede's bright terrain). The same
machinery as SF-44, with ice colours and a younger age unit.
- **Needs** IA (either kind), or ID with past heat (PS-10).
- **Rarity** common on those bodies.
- **Ch** H, C, B. **Gen** FIELD. **Cost** $. **Ver** SV. [tect. K2]

**SF-108 Icy plumes and fallout** *(new, timed)*. Jets over active fissures. Enceladus's plume is 3-5 × brighter near
apocentre than near pericentre, so brightness follows the mean anomaly. Snow blankets around the vents are static
colour.
- **Cross-body tie:** an active moon could tint its giant's existing ring. Rings are generated data, so this is a
  tint only, never a new ring.

- **Needs** SF-105 or SF-161.
- **Size** plumes 100-500 km high on the real body, scaled by the radius ratio (§4.0).
- **Rarity** every active fissure body.
- **Ch** A, T, C. **Gen** COS plus a colour CAP. **Cost** runtime only. **Ver** none (plume), SV (snow). [T22][X13]

**SF-109 Racetrack coronae** *(new)* [GK]. Miranda-like oval belts of ridges and troughs around a core, sharply
cutting older terrain.
- **Needs** a small icy moon with past heating.
- **Size** 200-300 km.
- **Rarity** very rare. A signature feature.
- **Ch** H, C. **Gen** CAP. **Cost** $$ inside. **Ver** SV. [surf. §3.6]

**SF-110 Bright scarp networks** *(new)* [GK]. Dione- and Tethys-like wispy bright cliffs, where tectonics exposed fresh
ice, on one hemisphere.
- **Needs** mid-size icy moons, ID with PS-10.
- **Size** 100-1,000 km long.
- **Rarity** uncommon.
- **Ch** C, H. **Gen** CURVE. **Cost** $. **Ver** SV. [surf. §3.6]

### 4.10 Chemical surfaces

**SF-111 Karst and labyrinths** *(new)*. A plateau cut by a maze (Worley edges, or thresholded warped ridged noise),
with rimless sinkholes and lakes in the deepest. Earth has sinkholes, cockpit and tower karst. Titan's labyrinths are
dissected organic plateaus, valleyed, radial or polygonal; dissolution there runs about 30 times slower than on Earth.
- **Needs** soluble rock plus a solvent cycle: carbonate with water and CO2, or organics with methane.
- **Size** plateaus 50-500 km.
- **Rarity** about 1 in 8 bodies with a liquid cycle (*taste*).
- **With** excludes airless bodies.
- **Ch** H, C, B. **Gen** CAP. **Cost** $$ inside. **Ver** SV. [P12]

**SF-112 Evaporites and salt flats** *(new)*. A bright crust on dry or partly dry basins, with a flat floor, crack
texture and concentric salt bands. Mars has about 200 chloride deposits of 1-25 km² in highland basins with inflow
channels. Titan's bright organic evaporites ring full lakes and floor dry ones, about 1 % of its surface. Colour:
white, pinkish (or pink-red with halophiles, SF-174), or organic tan.
- **Needs** a closed basin with liquid, then evaporation.
- **Rarity** common on dry worlds with a past liquid.
- **With** excludes permanently full lakes.
- **Ch** C, B, G, H (flat). **Gen** FIELD or MAP. **Cost** $. **Ver** SV. [P13][P14]

**SF-113 Hollows** *(new)*. Shallow, rimless, bright bluish depressions inside craters and on steep walls of hot,
airless rocky bodies (Mercury). They are so young that no craters sit on them. Probably volatile loss.
- **Needs** hot, airless rock; favoured by iron worlds and volatile-rich crust.
- **Size** tens of m to a few km across, 24 m deep on average, so mostly colour.
- **Rarity** uncommon.
- **Ch** C, G. **Gen** PTS masked to crater bowls. **Cost** $. **Ver** SV. [P23]

**SF-114 Brine seeps** *(new)*. Dark streaks on warm, sunlit slopes (like Mars's recurring slope lineae, whose origin
is debated).
- **Needs** water with salts, 198-273 K, thin air (§5.1 A3 and A7).
- **Size** 0.5-5 km long.
- **Rarity** uncommon.
- **Ch** C, G. **Gen** FIELD on the analytic steep walls of features. **Cost** $. **Ver** SV. [A30][atm. A3]

**SF-115 Sulfur palette and pools** *(extend: the Sulfur style)*. Yellow S8 plains, red and orange short-chain sulfur
deposits that fade to yellow, white SO2 frost and black fresh lava. Pools of molten sulfur at 390-700 K, coloured from
yellow to red-brown by temperature (reflected colour, never glow: SF-51).
- **Gate:** tidal heat for moons, lava temperatures for planets.
- **Near vacuum:** liquid sulfur's vapour pressure at its melting point is about 0.4 Pa (the NIST liquid-gas line
  starts at 0.38 Pa at 388 K, https://wtt-pro.nist.gov/wtt-pro/index.html?cmp=sulfur), while Io's atmosphere is about
  1 nbar (about 1e-4 Pa) [GK]. So the general rule P_s > P_triple would forbid sulfur ponds on airless Io-likes. They are
  allowed through an explicit exemption for low-volatility melts (§5.2): short-lived, crusted, vent-fed ponds whose
  evaporation is limited by their crust.
- **Audit fix:** drop the frost family Sulfur worlds always get today, which flags 4.6 % of bodies [audit].

- **Needs** HP, or volcanic SL with sulfur (PS-13).
- **Rarity** every HP world.
- **Ch** C, L, G. **Gen** SPEC plus FIELD. **Cost** 0. **Ver** SV, GV. [A32][A33][X31]

**SF-116 Carbon and tar surfaces** *(new)*. Near-black graphite plains, glossy tar lowlands, soot dunes and brown
hydrocarbon haze, only under a carbon system theme (PS-28). Today's Carbon style is kept as "dark carbonaceous ground",
which suits captured moons and outer bodies.
- **Needs** PS-28 carbon theme.
- **Rarity** rare, by system (about 1 in 1,000 systems at most, *design*).
- **Ch** C, G, L, A. **Gen** SPEC. **Cost** 0. **Ver** SV. [X20]

**SF-117 Oxidation and hydration units** *(new)* [GK]. Rust-red ferric units on worlds with past water or oxygen,
pale clay units, bright sulfate layers, and dark unaltered basalt, as colour units tied to PS-10, PS-12 and SF-05.
This gives Mars-like palettes without a single fixed IronRed look.
- **Needs** past water or oxygen for the altered units.
- **Rarity** common on rocky bodies.
- **Ch** C, G. **Gen** FIELD (unit colours). **Cost** $. **Ver** SV.

### 4.11 Atmosphere and clouds

These change no terrain. They need `CloudLook.Version`, or `AtmosphereLook.Rules` plus `KspMapper.Version` for the
stored sky colour. The rule tables are in §5.1.

**SF-118 Cloud species** *(replaces: 5 cloud kinds from pressure and temperature, `CloudLook.cs:94-134`)*. The cloud
species follows the condensable (PS-14, PS-16), with a colour per species:

| Species | Condenses at | Colour and cover |
|---|---|---|
| Water | ~230-300 K, as liquid or ice | white, grey bases |
| CO2 ice | ~148 K at 0.6 kPa, 195 K at 1 bar | white, thin |
| Methane | ~70-95 K | bright white, sparse: Titan's cover is usually under 1 %, up to ~10 % in outbursts |
| Ethane | winter polar hoods | white-grey |
| Sulfuric acid | Venus-type deck | pale yellow-white |
| S8 | — | yellow haze or cloud |
| Nitrogen ice | — | thin white wisps |
| KCl, ZnS, Na2S, MnS, silicates, iron, Al2O3 | hot giants and magma-world night sides | white to dark grey |

Trace species (methane, ethane) condense where their partial pressure reaches saturation, not where the total pressure
would allow it (§5.2). How much cloud, how thick and in what form is SF-183 and SF-184.
- **Needs** PS-14 and PS-16.
- **Rarity** every body with air.
- **Ch** A. **Gen** COS. **Cost** 0 per vertex. **Ver** CV. [A1][A2][A12][A15][atm. §1]

**SF-119 Cloud altitude in scale heights** *(replaces: altitude 0.08 × DepthM, clamped to 1-15 km)*. Altitude is
n_H × DepthM / 13.8, with n_H per layer:
- convective bases 0.15-1, convective tops about 2;
- stratiform decks 1-3, the H2SO4 deck 3-4.5;
- CO2 mesospheric clouds 4-9, detached haze 8-10 (a compression: Titan's detached haze at about 300-500 km lies at
  roughly 15 or more surface scale heights, beyond KSP's atmosphere depth of about 13.8 H, so it is clamped there).

Cloud thickness depends on the layer type: stratiform 0.05-0.15 H, convective 0.5-1.5 H (Earth's deep convective
clouds are about 1-1.5 H), global decks 1-2 H (Venus's clouds run from about 48 to 70 km, about 1.3 surface scale
heights). Low gravity raises decks and makes hazes dominant.
- **Needs** SF-118.
- **Rarity** every cloud layer.
- **Ch** A. **Gen** COS. **Cost** 0. **Ver** CV. [A1][atm. §2]

**SF-120 Belts, jets and storm tracks** *(replaces: fixed latitude belts)*. Jets from equator to pole N ≈ ½√(aΩ/U)
(from the Rhines scale, PS-19), calibrated so that U ≈ 50 m/s gives Earth about 1.5 and Jupiter about 8. A rain belt
sits at the equator, a dry belt at φ_H and storm tracks at 1.5-2 φ_H. Slow rotators (φ_H > 60°) get a single belt.
Polar lakes come from a small liquid inventory (land planets, Titan-like worlds: limited water collects at the poles
whatever the rotation, Abe et al. 2011 [GK]), not from slow rotation; ocean-rich slow rotators rain at the substellar
point or the equator. Uses the real rotation.
- **Needs** PS-19.
- **Rarity** every rotating body with clouds.
- **With** excludes many narrow bands on slow rotators (F12).
- **Ch** A, and C through SF-06. **Gen** COS. **Cost** 0. **Ver** CV. [A23][M4][G35]

**SF-121 Substellar cloud dome** *(new)*. Locked wet worlds pile a convective dome over the substellar point and keep
the night side clear. The dome raises albedo as flux rises, keeping these worlds habitable at up to about twice the
flux [A21][M3]. On short orbits superrotation shifts it east (chevrons). Slow rotators (over about 16 days) also pile
cloud there, though a 2021 model disputes this.
- **Needs** a star lock plus water. Until SF-07's facing longitude is fixed, the dome is placed in the cloud shader from
  the live star direction.
- **Rarity** common among star-locked wet worlds.
- **Ch** A. **Gen** COS. **Cost** 0. **Ver** CV. [A21][A22]

**SF-122 Cyclones** *(new)*. Spiral cloud sprites. Tropical cyclones need warm open water and latitudes above 5°;
their size follows the deformation radius, so they are smaller on fast rotators. Earth's 26.5 °C threshold is relative
to the tropical temperature profile and shifts with climate [GK], so the gate is the sea-surface temperature relative
to the planet's tropical mean (for example its warmest quartile), not an absolute 299 K, which would rule out cyclones
on every cool ocean world and allow them everywhere on hot ones. Giants get polar cyclone clusters (Jupiter: 8 in the
north, 5 in the south, at about 84°) or a hexagon-bounded vortex.
- **Needs** open ocean in the planet's warmest sea-surface quartile, |latitude| > 5° (F11), or a giant.
- **Rarity** common on warm ocean worlds.
- **Ch** A. **Gen** COS. **Cost** 0. **Ver** CV. [A24]

**SF-123 Polar hoods** *(new)*. Winter polar cloud and haze caps: Mars's water-ice and CO2-ice hoods, Titan's ethane
cloud, and the haze hoods of Titan and Pluto. Seasonal: show the annual mean, or drive it by orbit phase (§7).
Parent-locked moons get them from the parent's tilt (Titan).
- **Needs** air plus a condensable, and a seasonal obliquity (PS-18); not on star-locked planets.
- **Rarity** common.
- **Ch** A, T. **Gen** COS. **Cost** 0. **Ver** CV. [A26]

**SF-124 Hazes and aerosols** *(new)*. One haze type, or none, chosen by PS-17:

| Haze | Needs | Look |
|---|---|---|
| Tholin | CH4 + UV, CH4/CO2 > 0.1, no O2 | orange in bulk, blue up high; detached layers; many thin layers on Pluto, above 200 km |
| Soot | warm giants below T_eq ~950 K | dark brown-grey |
| Sulfuric-acid veil | as the H2SO4 deck | white to pale yellow |
| S8 | reducing air or strong volcanism | yellow |
| Volcanic ash | an eruption | grey-brown |
| Mineral dust | dry grains + wind | the ground colour, lighter; butterscotch sky |
| Smoke | O2 and land plants (life only) | grey-brown plumes |

**Haze depth and look vary continuously**, so hazes do not become one orange ball again (11.9 % of bodies today):
- tholin optical depth ∝ CH4 fraction (a real draw, PS-13) × UV flux (star class, activity PS-23) / g, so many hazes
  are thin and show the surface;
- colour and structure vary with particle size, the number of detached layers and polar hoods;
- the wave-0 census projects haze looks; no single cloud or haze look may exceed 3 % of bodies.

- **Needs** PS-17.
- **Rarity** common.
- **Ch** A. **Gen** COS. **Cost** 0. **Ver** CV, AL. [A16][A17][A18][A19][A3]

**SF-125 Physical sky colour** *(replaces: 7 branches over 3 molar masses, `AtmosphereLook.cs:55-92`, three of them never
reached)*. τ_R(λ) = 0.097 × (550 nm / λ)⁴ × (P / 101.3 kPa) × (9.81 / g) × (0.029 / μ) × σ_rel, then a look by τ_R at
550 nm:
- under 0.02: near-black;
- 0.02-0.3: blue;
- 0.3-1.5: pale blue to white;
- 1.5-5: white-grey with a yellow horizon;
- over 5: dim yellow-orange.

Absorbers subtract colour: CH4 gives cyan, Na and K deep blue, tholin orange, dust butterscotch with blue sunsets, and
sulfur yellow. The star weighting (1 : 1.51 : 2.96 at 610/550/465 nm) is applied once: KSP's light and Scatterer
already carry the star colour.
- **Needs** PS-13, PS-17.
- **Rarity** every body with air.
- **Ch** A. **Gen** SPEC. **Cost** 0. **Ver** AL (rules 3 with an `Upgrade` path), KM. [A47][A27][A28][A29]

**SF-126 Dust storms** *(new, timed)*. A per-year roll from (body seed, year index). When it fires, the sky tint turns
ochre and the cloud layer becomes dust. Mars's global storms come only in the perihelion season (Ls 180-360°), about
every 3-5 Mars years (about 25 % per year). Strength rises with eccentricity and falls with pressure; very thick air
has only local storms.
- **Needs** dry, fine grains, 0.3 kPa-1 MPa. Dust storms may be opaque at low pressure (Opportunity measured τ ≈ 10.8
  at about 0.6 kPa in 2018 [GK]); F5 exempts them.
- **Drawing:** cloud coverage is baked today (`CloudLook.Build` thresholds a noise field at the coverage quantile into
  an R8 map), so storms that grow and fade need the continuous cloud field plus its CDF stored, and the threshold set in
  the cloud shader by a time-varying uniform, not a rebuilt 2048-wide map (seconds of worker time plus 1-57 ms uploads).
- **Rarity** common on dry worlds with air.
- **Ch** A, T. **Gen** COS. **Cost** 0. **Ver** none (the shader threshold), CV for the stored field. [A25][X38]

**SF-127 Aurora** *(new)*. A night-side emissive shell near the limb:
- **Shape:** ovals at 65-75° magnetic latitude with a global field (PS-22); diffuse or patchy without one (Mars).
- **Colour:** oxygen (from O2, CO2 or H2O) green at 557.7 nm at 100-200 km and red at 630 nm higher; N2 blue-violet
  with a pink lower edge; H2 faint pink.
- **Brightness:** higher around active M dwarfs (PS-23) and on close orbits.

- **Needs** air plus particle precipitation.
- **Rarity** common on bodies with air and a field.
- **Ch** A, E, T. **Gen** COS. **Cost** runtime only. **Ver** none. [A43]

**SF-128 Lightning** *(new)*. Brief night-side flashes in storm clusters (rain belts, storm tracks, giant belts) and in
volcanic ash plumes. It needs convective water clouds where liquid and ice mix (Earth about 44 flashes per second).
None on Titan; disputed on Venus; predicted in mineral clouds of hot giants.
- **Needs** convective H2O clouds, or ash.
- **Rarity** common among wet worlds.
- **Ch** E, T. **Gen** COS. **Cost** runtime only. **Ver** none. [A45]

**SF-129 Airglow** *(new)*. A very faint night-side limb line at about 10-12 scale heights: green on oxygen-bearing air
(Mars also has a visible O2 nightglow), orange-yellow sodium on rock-vapour worlds.
- **Needs** air.
- **Rarity** common.
- **Ch** A, E. **Gen** COS. **Cost** 0. **Ver** none. [A44]

**SF-130 Steam and hot-wet overcast** *(new)*.
- **Hot wet** is the stored-ocean compromise only: stored Ocean-kind seas at 330-647 K or past the runaway limit keep
  their KSP ocean and take a high H2O overcast of 70-100 % and a white sky (§3.4). It is not an equilibrium state: with
  about 1 bar of background gas, stable climates top out near 340-350 K [GK], and at 500 K water's vapour pressure is
  about 2.6 MPa, so the air would be mostly steam, against the stored molar mass.
- **Steam** (at or above the boiling point, past the runaway limit, or a drawn, non-ocean water inventory above about
  340-350 K): a steam deck with no painted ocean.

- **Needs** PS-12 water, a hot climate.
- **Rarity** uncommon.
- **Ch** A. **Gen** COS. **Cost** 0. **Ver** CV. [A36][A37]

**SF-131 Venus-type acid deck** *(replaces: a deck for any P ≥ 300 kPa)*. An H2SO4 deck at 3-4.5 scale heights, 100 %
cover, pale yellow-white, with a polar collar. Venus's Y- and C-shaped superrotation streaks show only in ultraviolet,
from the unidentified UV absorber [GK]; in visible light the deck is almost featureless, so streak contrast stays very
low in visible colours (any stronger streaks are a labelled artistic exaggeration, *taste*). Cold, thick-air bodies
take regimes A4 to A6 instead (§5.1).
- **Needs** (absorbed flux past the runaway limit, or a zero water inventory) + a volcanic sulfur supply (PS-09) +
  P ≥ about 1 MPa + oxidising air. Not the stored T_s: the generator stores T_s = T_eq + 33 K × P_bar^0.3, at most about
  105 K above T_eq, so a "T ≥ 500 K" gate would need S ≳ 5-7 S⊕, while a real Venus analogue (S ≈ 1.9, T_eq ≈
  288-319 K) would fall into temperate dry. The physics points the same way: a sustained H2SO4 haze needs a dry surface
  and cannot coexist with more than about 1e-3 Earth oceans (Loftus, Wordsworth and Morley 2019,
  https://arxiv.org/abs/1908.02769); a hot surface is not the requirement. Thinner sulfate hazes are allowed on any dry,
  volcanic, oxidised world (SF-124).
- **Rarity** among dry thick-air bodies with volcanism; the share is measured in the wave-0 census.
- **Ch** A. **Gen** COS. **Cost** 0. **Ver** CV. [A15]

**SF-132 Giant cloud classes** *(optional; out of scope for the build session; `GiantLook.ClassOf`)*. Giants have no
surface but read the same state. The audit measured solid bodies only, so giants have no baseline or target; a later
session would first run the audit over giants (Sudarsky class, band count, colour, storms). The classes:
- ice giants: methane streaks over an H2S deck, greenish-blue;
- class I: ammonia zones and chromophore belts;
- class II: white water clouds;
- class III: azure, or soot-brown;
- sulfide and salt clouds: muted;
- class IV: dark blue-purple from Na and K;
- class V: silicate patches west of noon;
- ultra-hot: a cloud-free glowing day side, with iron rain at the night-side terminator.

The band count comes from PS-19, and the ring-shadow band from SF-167.
- **Rarity** every giant.
- **Ch** A. **Gen** COS. **Cost** 0. **Ver** giant look, KM if the stored sky changes. [A4][A6][A7][A8][M2]

### 4.12 Colour and weathering

**SF-133 Composition palettes** *(replaces: two fixed triplets per look, `SurfaceGenerator.cs:555-654`, and the global
polar, seabed, sea, fresh-ice and lava constants)*. Build each body's palette in OKLab from:
- composition units (PS-04, SF-117) and age (SF-134);
- climate zones (SF-06), liquid (SF-34) and life (SF-170).

Each body gets 3-5 dominant colours with wide spreads. The target is ≥ 2,000 occupied CIELAB cells seen from orbit,
from 370 today [audit]. On airless rock, hue stays within the measured range of real airless surfaces (mostly grey and
brown); dead-lid variety comes from albedo pattern and shape, not from rainbow moons (§8.3).
- **Needs** the state layer.
- **Rarity** every body.
- **Ch** C. **Gen** SPEC plus FIELD. **Cost** 0. **Ver** SV. [procgen §3.12]

**SF-134 Space weathering** *(new)*. An exposure age per point (unit age, crater freshness; steep slopes stay fresh)
shifts colour from fresh (bright, bluer) to mature (dark, redder). Nanophase iron darkens and reddens silicates, and
larger iron only darkens. The rate scales with insolation. Outer icy bodies redden with organics.
- **Needs** airless or nearly so.
- **Rarity** every airless body.
- **Ch** C. **Gen** FIELD. **Cost** $. **Ver** SV. [P28]

**SF-135 Leading and trailing hemispheres** *(new)*. On locked moons a smooth weight from the direction of motion:
- more impacts and dust on the leading side (it scales crater presence);
- particle implantation on the trailing side;
- darkening of the trailing side inside the parent's magnetosphere (Europa).

Cheap, and it makes a system's moons consistent yet different. Baked apex and sub-parent features wait for the
facing-longitude fix (SF-07); the gate is the mapped spec (rotation period equals orbit period), not `TidallyLocked`.
- **Needs** PS-25 (99 % of moons are locked).
- **Rarity** common.
- **Ch** C, H through crater presence. **Gen** FIELD. **Cost** $. **Ver** SV. [surf. W2]

**SF-136 Two-tone hemispheres** *(new)*. On a slow-rotating icy moon, dust darkens the leading side, which warms, loses
its ice and re-freezes it on the cold side. The runaway gives a sharp black-and-white split (Iapetus). The mask is the
angle from the apex of motion, with a noisy edge that favours dark on equator-facing slopes.
- **Needs** an icy moon, slow rotation, a dust source (irregular moons or rings).
- **Rarity** very rare. A signature feature.
- **Ch** C. **Gen** FIELD. **Cost** $. **Ver** SV. [P22]

**SF-137 Polar stains from a partner** *(new)*. A red-brown polar tint on a body that cold-traps gas escaping from a
close partner (Charon's red pole, from Pluto's methane).
- **Needs** PS-25, a binary or a big partner with escaping CH4.
- **Rarity** very rare.
- **Ch** C. **Gen** FIELD. **Cost** $. **Ver** SV. [exotic §2.18]

**SF-138 Slope and aspect colour** *(new)*. Bare rock on steep slopes, snow on pole-facing slopes, frost in shade. There
is no per-vertex slope, so this lives in the ground shader (normals) or the ground map. Inside `TerrainField` only the
analytic slopes of feature profiles and the SF-02 gradient are available.
- **Needs** nothing.
- **Rarity** every body.
- **Ch** G, C (approximate). **Gen** GMAP. **Cost** 0 per vertex. **Ver** GV. [procgen §3.12]

**SF-139 Regolith and block density** *(extend: `Rocks.BiomeWeight`, `ScatterRules`)*. Rocks and scatter follow
regolith depth and crater freshness: dense blocks on fresh rims, few on old plains, none in sand seas. Lunar regolith
averages about 4 m on the maria and 6 m in the highlands; small craters in thick regolith are flat-floored.
- **Needs** SF-05, SF-61.
- **Rarity** every body.
- **Ch** S. **Gen** COS. **Cost** 0 per vertex. **Ver** RV. [P29]

**SF-140 Ground material sets per body** *(extend: 12 families, 4 slots chosen by style, about 25 sets,
`GroundLook.cs:185-241`)*. Choose the 4 slots from geology, climate and province rather than the style; the audit
found the style decides textures with NMI 0.91-1.00. New families: salt crust, mud, microbial mat, meadow, forest
floor, sulfur crust, tar, nitrogen ice, CO2 slab, ash, sinter.
- **Limit:** the shader has 4 slots × 4 channels.

- **Needs** the state layer.
- **Rarity** every body.
- **Ch** G. **Gen** SPEC. **Cost** texture memory. **Ver** GV. [audit][24-ground-detail]

**SF-141 Macro mottle per body** *(extend: one shared macro texture)*. A per-body macro pattern in the ground map from
province and age fields.
- **Rarity** every body.
- **Ch** G. **Gen** GMAP. **Cost** 0 per vertex. **Ver** GV.

**SF-142 Scatter props per regime** *(extend: 9 rock meshes, 2 pebble clumps, 3 stock boulders shared by all bodies)*.
Add per-regime prop sets, tinted per body and taller at low g:
- vesicular lava blocks, ice blocks and seracs;
- salt pinnacles, sulfur crusts, hoodoos;
- penitente spikes, geyser sinter cones;
- stromatolites and plants for life (SF-172, SF-177).

They use the instanced `PGRockMod` and `PGPebbleMod` pattern.
- **Needs** the state layer.
- **Rarity** every body.
- **Ch** S. **Gen** COS. **Cost** draw calls and memory near the camera. **Ver** RV, plus new scatter versions.
  [code-terrain §5.3]

### 4.13 Exotic archetypes (recipes with signature parts)

Each archetype is a **soft prior** from the classifier (PS-27): it shifts feature weights toward a recipe built from the
entries above, plus a few parts of its own. It must not become a new "one switch": today one style draw decides
textures, rocks and palette (NMI 0.91-1.00), and a 25-way archetype switch built from Solar System copies (Moon,
Callisto, Titan, Io, Europa, Mars, Venus, Pluto, Triton) would read to players as "another Titan". So:
- palettes, ground sets, props and signatures are drawn from independent state variables (composition PS-04, age
  PS-11, climate SF-06, history PS-10) on separate tagged streams, never from the archetype;
- a test keeps NMI(archetype or regime, each downstream choice) ≤ 0.6;
- each named-analogue archetype holds at most 10 % of solid bodies (the dead-lid and dead-ice bodies are regime
  defaults with their own variety plan, §8.3, not one archetype);
- hybrids and in-between bodies are allowed and wanted: a Titan-like world with cryovolcanism, a Mars-like world with an
  active shield, a Callisto-like moon with a young cryolava unit;
- the scorecard reports variety inside each archetype (§8.6).

The classifier is pure and tested. Bodies far from every archetype are "ordinary" bodies of their regime.

**SF-143 Eyeball world** *(new)*. A frozen globe with one open-water disc centred on the substellar point. With a
dynamic ocean, the open water stretches east-west along the equator into a "lobster" shape. A convective cloud tower
stands over the substellar point, with clear skies and thick ice on the night side. In the hot variant, the day side
is dry, with a ring of water and ice near the terminator.
- **Parts:** SF-07, SF-86 (ice shelves raised just above sea level outside the disc), SF-121.
- **Needs** a star lock plus water: the Ocean kind, or a wet rocky planet in the habitable zone, **and** a climate
  field (SF-06) that freezes the night side and high substellar angles (cold T_eq or a weak greenhouse). The eyeball is
  the cold-side climate of locked aquaplanets; warmer locked ocean worlds keep largely open oceans (the Hu and Yang 2014
  "lobster" pattern, thicker air [X21]) and take an **open-ocean locked world** look instead, with a substellar cloud
  dome (SF-121). Usually an M or late-K host. By the generator's lock rule the whole habitable zone lies inside the lock
  radius only below about 0.13 M☉, so locked habitable-zone worlds are not the galaxy's main habitable-zone look.
- **Rarity** measured in the wave-0 census before any claim. The baked disc waits for the facing-longitude fix
  (SF-07); until then it is drawn in the shader from the live star direction.
- **Ver** SV, CV. [X21][X7]

**SF-144 Terminator world** *(new)*. A scorched day-side desert with salt pans and dunes, a glaciated night side, and a
temperate ring at the terminator under a sun fixed low on the horizon. Glacier tongues flow from the night side;
yardangs and dune lines follow the night-to-day wind. Any life sits only in the terminator band.
- **Needs** a star lock, a rocky planet with air, little water.
- **Rarity** about 30 % of locked habitable-zone rocky planets (*design*); it needs abundant land [X4].
- **Ver** SV.

**SF-145 Global ocean world** *(new)*. Sea level above everything except, as a taste choice, a few volcanic seamount
islets (the validator does not need them, §2.4 rule 5). Uniform deep blue, latitude cloud belts, polar sea ice when cold.
- **Needs** the Ocean kind in an ocean slot, high water inventory (SF-30).
- **Rarity** a large share of Ocean-kind bodies, per [T15].
- **Ver** SV.

**SF-146 Hycean world** *(scaled space only)*. An ocean under an H2-rich atmosphere. In our data it is a MiniNeptune of
2-10 Earth masses in the hycean window (inner edge up to T_eq ≈ 500 K for late M dwarfs). Shown as a deep blue-green
disc with a thin pale haze. A landable version needs a mapper change.
- **Rarity** rare.
- **Ver** giant look, KM. [X5]

**SF-147 Desert world** *(new recipe)*. Dune seas, salt flats, dry lakebeds and channels, inselbergs and yardangs, with
polar caps as the only water store, clear skies, dust haze and a high albedo. Dry planets resist both the runaway
greenhouse and the snowball state.
- **Needs** a rocky planet with air and no ocean.
- **Rarity** common: the default for warm rocky planets with air.
- **Ver** SV. [exotic §2.4]

**One melt rule for SF-148 to SF-150.** On an airless body with no heat redistribution, the local temperature is
T(θ) = √2 × T_eq × cos^(1/4) θ, with θ the angle from the substellar point (star-locked) or a day-side average
(rotating). Melt appears wherever T exceeds a composition-dependent solidus (about 1,250-1,400 K; basalt erupts at
1,370-1,470 K). The melt pond's radius varies continuously, and the body is called a magma-ocean world once the pond
covers most of the day side. T_eq = 1,000 K already gives a substellar 1,410 K, a melt pond. This replaces the first
draft's mixed thresholds (MO at T_s > 1,100 K, below the solidus; SF-148 at T_eq 600-1,000 K; SF-149 at an undefined
1,000-2,000 K; A14 and SF-150 at day sides of 1,500 K and 2,000 K) and adds continuous variety where there were steps.

**SF-148 Hot bare rock** *(new recipe)*. Dark basaltic rock (Bond albedo below 0.2, like LHS 3844b), no glow, sharp
craters, hollows.
- **Needs** airless, hot, and no point above the solidus by the melt rule.
- **Rarity** common: the usual hot case.
- **Ver** SV. [X23]

**SF-149 Lava world** *(new recipe)*. Lava lakes, crusted flows, a faint night glow, and sulfur and salt frost near the
terminator.
- **Needs** the Lava kind, or a melt pond by the melt rule that covers part of the day side.
- **Rarity** uncommon (the Lava kind is 1 % of planets).
- **Ver** SV.

**SF-150 Magma-ocean world** *(new)*. A glowing day-side disc of molten rock with drifting crust rafts, a dark solid
night side with bright mineral frost, and a sharp shoreline at the melt edge, which follows the substellar angle. The
rock-vapour air (Na, SiO, SiO2) appears only as a dim cosmetic glow, because the Lava kind is airless in KSP.
- **Needs** a melt pond covering most of the day side (melt rule), usually star-locked. Ultra-short-period planets orbit
  about 0.5 % of G and 0.8 % of K dwarfs. The baked shoreline waits for the facing-longitude fix (SF-07); until then the
  day-side glow is drawn from the live star direction.
- **Rarity** rare.
- **Ch** E, L (painted melt). **Ver** SV. [X22][X39]

**SF-151 Iron world (super-Mercury)** *(new recipe)*. Dark grey, heavily cratered, with smooth plains, large lobate
scarps (SF-21) and hollows (SF-113). Our radius comes from a mass law, so this is a look, not a density.
- **Needs** an inner rocky planet, a surface roll, biased to high-[Fe/H] hosts (all 5 super-Mercuries in one sample
  orbit iron-rich stars).
- **Rarity** about 2-5 % of inner rocky planets, doubling above [Fe/H] +0.2 (*design*).
- **Ver** SV. [X19]

**SF-152 Carbon world** *(new)*. Graphite plains, tar lowlands, soot dunes, brown haze, and tinted CO or CH4 frost
instead of white caps.
- **Needs** a carbon-rich system theme (PS-28, C/O > 0.8). Every rocky body in such a system takes this look.
- **Rarity** at most about 1 in 1,000 systems (*design*). The science rate is lower: carbon-rich dwarfs are under
  0.13 % of the solar neighbourhood.
- **With** excludes water oceans, oxygen, wet clouds and Earth-like life.
- **Ver** SV. [X20]

**SF-153 Venus-like world and tidal Venus** *(new recipe)*. An acid deck (SF-131), dim orange light at the ground,
lava plains, tesserae, coronae, pancake domes, and almost no small craters (SF-59).
- **Needs** a rocky planet with air, insolation of about 1.1-25 Earth's (*design*), pressure above about 10 bar, and the
  SF-131 gate (past the runaway limit or dry, volcanic sulfur, oxidising air). A tidal Venus is a planet whose tidal
  heat plus absorbed stellar flux reaches the runaway limit (§3.3), usually around a star below about 0.3 M☉.
- **Rarity** the Venus zone holds 0.32 of planets around M dwarfs and 0.45 around GK dwarfs [X18], but the generator's
  thick-air rocky planets are few (0.65 % of bodies are thick-air bodies with T_eq ≥ 230 K); the real share is
  measured in the wave-0 census and replaces the first draft's "common".
- **Ver** SV, CV. [X18][X36]

**SF-154 Mars-like cold desert** *(new recipe)*. Red dust, thin CO2 air, seasonal CO2 caps over a small water-ice cap,
thin wisp clouds, tall shields and deep canyons on a low-gravity world, outflow channels, dust-devil tracks, dust
storms.
- **Needs** a rocky body or moon with air below about 1 kPa, T_eq 180-250 K.
- **Rarity** uncommon.
- **Ver** SV, CV. [X38]

**SF-155 Titan-like world** *(new recipe)*. Orange haze, equatorial dunes of dark organic sand, rivers, polar seas with
a strong north-south asymmetry (from the parent's tilt, PS-18), few craters, labyrinths. Internal dials keep Titans
apart: haze depth (SF-124), sea fraction, methane humidity, dune coverage, cryovolcanic units.
- **Needs** an icy body, N2 plus a drawn CH4 fraction, pressure above about 50 kPa, and a methane partial pressure
  that reaches saturation (§5.2). Titan (1.47 bar, 5.7 % CH4, 94 K) sits at about 50 % methane humidity, so pure
  methane lakes are confined to roughly 90-100 K at 1-2 bar and ethane-rich lakes to about 120-130 K or below.
- **Rarity** uncommon; the share is projected in wave 0 (a first estimate put the Titan window at 9.4 % of solid
  bodies with total-pressure rules, which would recreate the orange haze ball).
- **With** excludes water clouds, lava glow, blue skies and blue seas.
- **Ver** SV, CV. [X25][A19][A20]

**SF-156 Nitrogen-collapse world** *(new)*. A reading of stored N2 pressure above saturation (22 % of planets with air,
77 % of moons with air): nitrogen-ice plains, glaciers and frost, with liquid N2 seas at 63-126 K. A Clausius-Clapeyron
estimate on the audit sample (N2 latent heat 5.57 kJ/mol [GK]) puts collapse candidates at about 11.3 % of all solid
bodies, so this look needs internal dials or it becomes the next white ball: sea fraction, frost tint by CH4 and CO,
convection cells (SF-95), glaciers, sublimation pits.
- **Needs** §5.2.
- **Rarity** common among cold bodies with air; projected in wave 0 against the 3 % cap per look.
- **Ver** SV, CV. [code-planet-model §3]

**SF-157 CO2-collapse world** *(new)*. Thick CO2 air colder than its own saturation: CO2 seas at 216.6-304 K (the
pressure is always above 518 kPa here), CO2 ice and snow below that. White to pale yellow sky.
- **Needs** μ 0.044 and T below CO2 saturation (thick CO2 needs T_eq ≲ 170 K).
- **Rarity** uncommon.
- **Ver** SV, CV. [atm. §5]

**SF-158 Io-like heat-pipe moon** *(new, replaces: the Sulfur style gated on T_eq ≥ 500 K)*. Sulfur palette, paterae,
lava lakes, block mountains and plumes, with no craters. The poles are as active as the low latitudes.
- **Needs** q_tide above about 1 W/m² with damped eccentricity (§3.3): a close moon of a giant (a < about 15 planet
  radii, *design*) with a resonant sibling (forced e).
- **Rarity** rare among moons. Close-in planets of late M dwarfs qualify only with a forced e or a young age.
- **Ver** SV. [X14][X31][T10]

**SF-159 Europa- or Enceladus-like active shell** *(new recipe)*. Bright ice, reddish-brown lineae and chaos
(irradiated salt), tiger stripes, plumes peaking near apocentre, few craters.
- **Needs** IA-tidal.
- **Rarity** uncommon among icy moons.
- **Ver** SV. [X13][X40]

**SF-160 Callisto-like dead shell** *(new recipe)*. Saturated craters, a Valhalla-type basin, palimpsests, knobby
sublimation terrain, dark lag (water ice sublimating at about 130-160 K, §5.2).
- **Needs** ID (Callisto's tidal heat is far below the IA-tidal threshold).
- **Rarity** common among icy moons.
- **Ver** SV.

**SF-161 Triton-like geyser world** *(new)*. Pinkish nitrogen frost, "cantaloupe" terrain (cells of about 25-35 km
[GK]), and dark fan streaks (over 120, 4 to over 100 km long, at 15-45°S). Geysers fire only within ± 15° of the
subsolar latitude (*design*); plumes rise about 8 km, then drift more than 100 km downwind.
- **Needs** an icy body with T_eq below about 50 K and an effective volatile atmosphere of N2 above about 0.1 Pa
  (§5.2; Triton's is about 1.4 Pa, which the generator stores as airless); best on retrograde captured moons [GK]. The
  subsolar latitude comes from the parent's tilt plus the moon's inclination (PS-18), not the equator.
- **Size** fans and tails scaled by the radius ratio (§4.0): on a 135 km KSP Triton, tails of 0.4-10 km.
- **Rarity** rare.
- **Ch** adds T. **Gen** fans on a lattice search (over 120 instances). **Ver** SV. [T24][X15]

**SF-162 Pluto-like glacier world** *(new recipe)*. A Sputnik-like convecting nitrogen basin (SF-95), glaciers flowing
from the uplands, penitentes (SF-96), floating water-ice blocks, and dark red tholin regions.
- **Needs** T_eq below about 50 K, a large basin, and N2 retained by the volatile-stability rule (§5.2).
- **Rarity** rare.
- **Ver** SV. [X16][X37]

**SF-163 Dead-lid rock world (Moon or Mercury)** *(recipe; the largest class today)*. Saturated craters, maria on one
hemisphere for locked moons, wrinkle ridges, lobate scarps, rays, regolith and space weathering. This is the 31.8 %
"grey cratered airless ball". Variety comes from unit ages, the mare fraction, basins, scarps, palettes and
leading/trailing hemispheres.
- **Needs** DL.
- **Rarity** common: the regime default, not a capped archetype. Its variety plan is in §8.3.
- **Ver** SV. [audit]

**SF-164 Abiotic oxygen world** *(new)*. Oxygen-flag worlds without life (*design*): sterile, with a brown-grey palette
and O2 without CH4. Abiotic O2 builds up mainly from the long pre-main-sequence water loss of M dwarfs (Luger and Barnes
2015 [GK]; Meadows 2018 [X27]), so P(abiotic) depends on the host: about 0.8-0.9 below 0.3 M☉, about 0.1-0.2 for K
and G hosts. KSP's `ContainsOxygen` stays unchanged.
- **Needs** the O2 flag and no biosphere roll.
- **Rarity** very rare (oxygen is on 0.06 % of bodies).
- **Ver** SV. [X27]

**SF-165 Super-Earth** *(owner decision)*. No rocky planet above 2 Earth masses exists. An option: remap some highly
irradiated MiniNeptunes below the radius valley (1.5-2.0 R⊕) to solid slots in `KspMapper`, giving high gravity, low
relief and thick air.
- **Risk:** MiniNeptunes in solid slots can drop other solid planets (`MaxSolidPlanets` 8) together with the vessels
  parked on them; it needs the mapper pin of §3.5 first.
- **Ver** KM. Deferred. [X17][M10]

**SF-166 Rogue planet** *(deferred)*. Microlensing gives about 21 free-floating planets per star. They would be black
worlds, frosted by their frozen air and warmed only by internal heat. They need a separate object layer; out of scope.
[X8][X32]

**SF-167 Ring-shadowed giant** *(optional)*. A band under the ring shadow that is bluer and clearer in winter and golden
and hazy in summer. Regions leaving the shadow warm by 6-8 K. The band's latitude follows the season.
- **Needs** a giant with rings.
- **Rarity** common among ringed giants.
- **Ver** giant look. [X24]

**SF-168 Binary planet and big-moon tides** *(new)*. A massive partner can lock both bodies to each other, so the
partner hangs fixed in one hemisphere's sky. The mass ratio alone does not decide it: the primary's despin time scales
roughly as a⁶ / m_secondary² [GK]. Pluto and Charon are mutually locked because they are close; a 0.05-ratio moon at 60
primary radii would not lock its primary in the age of the galaxy. So compute the primary's despin time from the
partner's mass, the separation and Q, and compare it with the system age. Effects:
- a facing-hemisphere bias in features;
- polar stains (SF-137);
- tidal flats (SF-81) on ocean planets with big unlocked moons;
- extra tidal heat.

- **Needs** PS-25.
- **Rarity** rare.
- **Ver** SV. [exotic §2.18]

### 4.14 Life

Life is rare by design, deterministic, stored with the surface (pinned with it), and discovered rather than labelled.
Tiers are not nested: L2 is anoxic surface life and L3 the oxygen biosphere.

**SF-169 Biosphere tiers and gates** *(new)*. A "life" tagged stream applies the gates of §5.7 in order. Draft targets
per system: L1 1 in 500, L2 1 in 3,000, L3 1 in 1,000 (only where `HasOxygen`), L4 1 in 7,000, L5 1 in 25,000.
- **The draft targets do not add up.** Oxygen worlds are about 1 in 500 systems (0.06 % of bodies × 3.37 bodies per
  system; the census found 79 in 40,000 systems; the exotic notes' "1 in 300" is wrong). With 30 % biotic, L3 would be
  about 1 in 1,650 systems, not 1 in 1,000, and rarer still once M-dwarf hosts are mostly abiotic (SF-164). L3 + L4 + L5
  at the draft rates would need about 58 % of oxygen worlds biotic. The wave-0 census re-derives L3-L5 from the
  host-mass split; where targets conflict, the recommendation is that the per-tier target wins over the oxygen split
  (owner decision, §9).
- **Reachability:** L3-L5 need `HasOxygen`, which exists only on Ocean-kind planets, and SF-30 and SF-145 push those
  toward waterworlds, A8 hides 40-70 % under clouds, and L4 needs land. The census turns the targets into counts after
  SF-30 and SF-120, cloud cover on L4+ worlds is capped so tinted land shows, and the expected sightings within a
  player's reach go to the owner with the life rates.
- **Habitable moons:** moons never get oceans or oxygen in the generator, but a temperate moon of a giant with air and
  painted water may host L2 visible mats.
- **Tuning:** sample sectors to turn the targets into conditional probabilities, then tune the constants.
- **Storage:** the tier and pigment class are stored in `SurfaceSpec`.
- **Distance:** at about 0.1 systems per pc³ the nearest tier-N world is about (2.39 N)^(1/3) pc away: 11 pc for L1,
  39 pc for L5.
- **Ver** SV. [X26][X41][X33][X34]

**SF-170 Pigment by star** *(new)*. 70 % of living worlds take their star class's photosynthetic colour, 20 % purple
(retinal pigments) and 10 % something else (halophile pink-red):

| Star | Pigment |
|---|---|
| F | teal-green, or orange-ochre |
| G | green to olive, with autumn yellow |
| K | olive, or rust-red |
| M | near-black, or deep maroon |

Vegetation is darker than bare ground, which lowers the land albedo. Blue is not a base colour.
- **Ch** C, G, S. **Gen** SPEC. **Cost** 0. **Ver** SV. [X1][X2][X3][X10][X11][M6]

**SF-171 Microbial mats and hot-spring rings** *(new)*. Wrinkled, layered crusts in shallow water, and concentric
colour rings around hot springs by temperature: blue water, then green, yellow, orange and brown.
- **Needs** L2 or higher.
- **Ch** G (a "Mat" family), C, plus a decal at SF-50 springs. **Gen** GMAP plus PTS. **Cost** 0 per vertex.
- **Ver** GV, SV. [exotic §4.5]

**SF-172 Stromatolites** *(new)*. Layered domes and columns 0.3-1.5 m tall in intertidal shallows, placed only from
0 to 2 m below sea level. Today's scatter rules forbid props under water (`ScatterRules.cs:82-102`), so this needs a
rule change.
- **Needs** L2 or higher plus a shoreline.
- **Ch** S. **Gen** COS. **Ver** RV.

**SF-173 Ocean blooms** *(new)*. Swirl overlays on the scaled-space ocean, strongest at upwelling coasts and at high
latitudes in spring. Diatom blooms look green; coccolithophore blooms look milky turquoise.
- **Needs** L2 or higher (larger at L3) plus an ocean.
- **Ch** L, T (seasonal). **Gen** COS or scaled-map tint. **Ver** SV (static) or none (animated). [X30]

**SF-174 Halophile ponds** *(new)*. Pink-red evaporite pans (Laguna Colorada). Abiotic iron oxide looks similar, which
makes these a good "is this life?" puzzle.
- **Needs** L2 or higher plus SF-112.
- **Ch** C, G. **Ver** SV. [X9]

**SF-175 Snow algae** *(new)*. Pink and red patches on summer snowfields.
- **Needs** L3 or higher plus snow.
- **Ch** C, G. **Ver** SV.

**SF-176 Low ground cover** *(new)*. Moss, mat and herb cover, with grass as one variant (on Earth grasses appeared
about 70 Ma and grasslands about 20-30 Ma, after forests [GK], so "grassland" is not the generic L4 look). The existing
`Soil` family (which already has tufts) tinted with the pigment, a new "Meadow" family of dense low plants, and clump
scatter, placed by climate zone (SF-06): lowlands and midlands, not deserts, not above the tree line.
- **Needs** L4 or higher, land of at least 10 %.
- **Ch** C, G, S, B. **Ver** SV, GV, RV. [24-ground-detail]

**SF-177 Forests and tall plants** *(new)*. A "Forest floor" family (litter and shade), shrubs, and trees in a few
silhouettes (cone, umbrella, fan or frond, columnar), tinted per world and taller at low g (*speculative*).
- **M-dwarf worlds:** low flat rosettes and dark mats.
- **Locked worlds:** every plant faces the fixed sun.

- **Drawing:** forests need far more than the 20 props per max-level quad that scatter places, so a forest is a
  canopy ground family in the shader, plus sparse instanced trees near the camera without colliders.
- **Needs** L5.
- **Ch** G, S, C, B. **Ver** SV, GV, RV.

**SF-178 Reef shelves** *(new)*. Bright turquoise shallows over pale carbonate sand, with dark mottled reef patches
tinted by the pigment class, as a shallow-water tint keyed to depth.
- **Needs** marine complex life (L3 or higher, past the complex-life age gate) plus shelves (SF-28), not forests:
  microbial reefs date from about 3.4 Ga and animal reefs (about 520 Ma) predate forests [GK]. Atolls are SF-197.
- **Ch** L, C. **Ver** SV.

**SF-179 Seasonal greening** *(new, timed)*. The vegetation tint swings between a dormant colour (brown, purple or grey)
and the active one, by hemisphere, from orbit phase and the generated tilt. Visual only, since KSP has no tilt; eyeball
and terminator worlds have none.
- **Needs** L4 or higher, tilt above about 10°.
- **Ch** C (scaled map), G, T. **Gen** COS (§7.4). **Ver** none.

**SF-180 Burn scars and smoke** *(new, timed)*. Dark patches in vegetation and occasional smoke plumes, as a rare
toggling event.
- **Needs** L5, oxygen above about 15 %.
- **Ch** C, A, T. **Ver** SV (scars), none (smoke).

**SF-181 Biological haze** *(new)*. An Archean-style orange hydrocarbon haze on warm, anoxic L2 ocean worlds with
CH4/CO2 above about 0.1. This "pale orange dot" cooled early Earth by about 20 K. Unlike cold Titan haze, it is a
legitimate possible sign of life.
- **Needs** L2, anoxic, warm.
- **Ch** A. **Ver** CV, AL. [X12][A16]

**SF-182 Biosignature readout and discovery** *(new, UI and science)*. The browser shows "unknown" until the player
observes the planet. Graded readouts:
- **none**;
- **ambiguous** (lookalikes);
- **probable:** O2 and CH4 out of equilibrium (L3 and up), or a red edge (an "NIR edge" around M dwarfs);
- **confirmed:** a sample. L1 needs a sample or a plume fly-through.

Abiotic oxygen worlds read "O2, no CH4". The discovery is save state, not generation. New biome names (*taste*):
"Black Meadows", "Purple Shallows", "Mat Flats".
- **Ver** none (save state); biome names SV. [X35][X29][exotic §4.8]

### 4.15 Additions after review

Twenty entries the reviews found missing: the cloud consistency the owner named (cover, density and form driven by the
fluid cycle), continent layout and mountain character, cheap dead-lid and icy signatures, Mars-type jets, atmospheric
signatures for covered bodies, and the anomaly tier. Most are PTS or CAP colour and profile variants of existing
generators. Facts marked [GK] were not checked against a source in this pass.

**SF-183 Cloud cover and opacity from the fluid cycle** *(new)*. Inside a regime (§5.1), cover and opacity are
functions, not dice:
- **Cover** = f(cycle strength PS-16, liquid share PS-15, belt position from SF-120), clamped to the regime's range in
  Table A.
- **Optical depth** from the condensable column: e_sat at cloud level × H / g, clamped by Table A. Low gravity and a
  strong cycle give thick decks; a weak cycle gives thin, broken cloud.
- **Colour** from the species (SF-118) and the star.
- **Test:** inside each regime, cover rises with PS-16 (Spearman ≥ 0.6) over the audit sample.
- **Needs** PS-14 to PS-16. **Rarity** every body with clouds.
- **Ch** A. **Gen** COS. **Cost** 0. **Ver** CV. [atm. §1-§3]

**SF-184 Cloud form classes and cell size** *(new)*. The form follows the regime and stability:
- **convective:** cumulus cells sized about 1-2 H, so larger on low-g worlds;
- **stable:** stratus decks with low contrast;
- **cold or thin:** cirrus streaks along the wind (SF-08, smoothed);
- **wave clouds** downwind of relief (SF-185).

Cell scale, form and banding become dials the cloud shader reads, so "what varies inside a kind" is no longer only
coverage (§8.6).
- **Needs** SF-183. **Rarity** every body with clouds.
- **Ch** A. **Gen** COS. **Cost** 0. **Ver** CV. [GK]

**SF-185 Orographic clouds, lee waves and rain-shadow deserts** *(new)*. Clouds pile on the windward side of high
relief (SF-10, SF-13, SF-35) and leave a dry lee: the rain shadow that SF-06's moisture term applies to colour,
ground and biomes. Lee-wave cloud trains stand downwind of giant volcanoes (Mars's Arsia Mons elongated cloud [GK]).
- **Needs** air with a condensable, relief above about 2 H, one wind direction per feature (SF-08).
- **Size** lee deserts 100-1,000 km; wave trains a few to tens of wavelengths.
- **Rarity** common on wet worlds with mountains; a signature on covered bodies (§8.3).
- **Ch** A, C, B. **Gen** COS (clouds) plus FIELD inside the relief's cap (moisture). **Cost** $ inside caps.
  **Ver** CV, SV (moisture). [procgen §3.11]

**SF-186 Valley fog and low stratus** *(new)* [GK]. Fog filling valleys and basins at dawn, and low stratus over cold
coasts. Time-of-day driven (§7), never terrain.
- **Needs** a wet world with air, relief and a daily cycle.
- **Rarity** common on wet worlds.
- **Ch** A, T. **Gen** COS (a low layer clipped by height near the camera). **Cost** runtime only. **Ver** none.

**SF-187 Continent layout** *(new)*. How the land is arranged, a strong and cheap variety lever: one supercontinent,
a few large continents, many small ones, an archipelago, a polar or an equatorial continent. Drawn at spec level from
plate count (SF-09) and a supercontinent-cycle phase (PS-10 history); the continent mask (SF-28) follows it.
- **Needs** SF-28. **Size** global.
- **Rarity** every continental world; no layout above 35 % of continental worlds (an expressive-range map of land
  fraction × fragmentation in §8.7).
- **Ch** H, C, B, L. **Gen** SPEC. **Cost** 0. **Ver** SV. [tect. §5]

**SF-188 Mountain sources per regime and a mountain-character dial** *(new)*. Mountains, an explicit ask, are rich on
mobile, stagnant and heat-pipe worlds; this entry decides what happens to today's ridged ranges (51.6 % of bodies) on
dead bodies, so mountains neither stay where they make no sense nor vanish from half the galaxy:

| Regime | Mountain sources |
|---|---|
| DL | basin-ring massifs (SF-55), crater-rim highlands, lobate scarps (SF-21), old relic belts (PS-10) |
| SL | shields and rises (SF-35, SF-36), dichotomy scarp (SF-29) |
| ML | fold belts and arcs (SF-10 to SF-12), eroded old belts (SF-14) |
| HP | block mountains (SF-23) |
| IA, ID | ridges and domes (SF-100, SF-106), basin rings, equatorial ridge (SF-24) |

A **character dial** on its own stream, tied to age and erosion: sharp young, rounded old, tilted blocks, volcanic.
h_max(g) and the slope cap still apply.
- **Needs** PS-09, PS-11. **Rarity** every body.
- **Ch** H, C. **Gen** SPEC plus the recipe choice of SF-01. **Cost** 0 (replaces today's ridged-range gate). **Ver** SV.

**SF-189 Bright ejecta blankets and ray-centred albedo units** *(new)*. A young large crater dominates a hemisphere's
albedo: a bright blanket and a ray system (Tycho, Copernicus [GK]) that recolour old units. A cheap dead-lid signature
seen from orbit.
- **Needs** an airless body; one young large crater (SF-56).
- **Size** blanket 1-3 crater radii; rays to 10-20 radii.
- **Rarity** uncommon; a signature on DL and ID bodies.
- **Ch** C. **Gen** CAP (colour only). **Cost** $. **Ver** SV.

**SF-190 Dark-halo craters** *(new)* [GK]. Small craters with dark haloes where they dug up darker basalt from under a
bright layer, or where pyroclastic vents sit (the Moon).
- **Needs** a DL or SL body with buried mare or past volcanism.
- **Rarity** uncommon.
- **Ch** C. **Gen** PTS mark on existing crater bowls (no new search). **Cost** about 0. **Ver** SV.

**SF-191 Giant crater relative to body size** *(new)*. One crater a third of the body across, with a central peak
(Mimas's Herschel, 139 km on a 396 km moon [GK]). Pool moons start at Mimas size, so it fits small moons.
- **Needs** a small moon or body (R under about 600 km real); an old surface.
- **Rarity** rare; a signature.
- **Ch** H, C. **Gen** CAP (a scaled SF-54 profile). **Cost** $ inside the cap. **Ver** SV.

**SF-192 Hemisphere-scale impact depression** *(new)* [GK]. A shallow basin of different composition spanning a large
part of a hemisphere, like the Moon's South Pole-Aitken basin (about 2,500 km across, several km deep, with a distinct
colour).
- **Needs** an old body; DL or ID.
- **Rarity** rare; a signature.
- **Ch** H, C. **Gen** CAP (a smooth low-order depression plus a colour unit). **Cost** $. **Ver** SV.

**SF-193 Pedestal craters** *(new)* [GK]. Craters perched on a plateau of armoured ejecta above eroded surroundings
(Mars), a sign of a stripped ice-rich or dusty mantle.
- **Needs** past air or ground ice, and wind erosion.
- **Rarity** uncommon on Mars-likes.
- **Ch** H, C. **Gen** PTS (an ejecta-plateau variant of the crater profile). **Cost** $. **Ver** SV.

**SF-194 Bright salt faculae** *(new)* [GK]. Bright carbonate or salt spots in crater floors on icy-rock bodies, from
brine rising from below (Ceres's Occator faculae).
- **Needs** an icy-rock body with a past or present brine layer (PS-24, PS-12).
- **Rarity** uncommon; a signature on dead icy-rock bodies.
- **Ch** C. **Gen** PTS mark on crater floors. **Cost** about 0. **Ver** SV.

**SF-195 Seasonal CO2 jets, fans and araneiforms** *(new)* [GK]. On CO2 caps, spring sunlight under translucent CO2 ice
vents gas through cracks: dark fans of dust on the cap and radial "spider" troughs (araneiforms) beneath. The one geyser
type that fits Mars-like worlds; driven by the sun, like SF-161.
- **Needs** a seasonal CO2 cap (SF-83, SF-84) and a seasonal obliquity.
- **Size** spiders tens to hundreds of m (ground map); fans up to about 1 km (colour).
- **Rarity** common among bodies with seasonal CO2 caps.
- **Ch** C, G, T. **Gen** GMAP plus a seasonal colour (§7). **Cost** 0 per vertex. **Ver** GV, SV.

**SF-196 Mud volcanoes** *(new)* [GK]. Low cones and flows of mud from buried water and gas, in sedimentary basins
(Earth; candidates on Mars).
- **Needs** sediments and ground water or ice (PS-12), now or in the past.
- **Size** cones up to a few hundred metres high, fields of tens to hundreds.
- **Rarity** uncommon on wet or past-wet bodies.
- **Ch** H, C. **Gen** PTS in a field mask (the SF-39 pattern with a flatter profile). **Cost** $ inside the mask.
  **Ver** SV.

**SF-197 Atolls** *(new)* [GK]. Rings of reef around lagoons on subsided volcanic islands, a sign of marine life seen
from orbit.
- **Needs** SF-178 conditions (marine complex life, shelves) and old hotspot islands (SF-37).
- **Rarity** rare.
- **Ch** C, L. **Gen** PTS (a ring tint keyed to depth). **Cost** $. **Ver** SV.

**SF-198 Giant-impact aftermath** *(new, anomaly)*. A body hit recently by a body a fraction of its size: a fresh melt
sheet over a large part of one hemisphere, few craters on it, a dark or still-glowing floor, and debris rays.
- **Needs** any solid body; a very rare roll on its own stream.
- **Rarity** anomaly (§8.4).
- **Ch** H, C, E. **Gen** CAP. **Cost** $. **Ver** SV.

**SF-199 Ring-debris impact belt** *(new, anomaly)* [GK, speculative]. A band of elongated craters and chains along the
equator, from a decayed ring falling in (one hypothesis for Iapetus's ridge; proposed for Earth's Ordovician).
- **Needs** a body with rings now, or a ring-capable parent.
- **Rarity** anomaly.
- **Ch** H, C. **Gen** PTS in an equatorial band. **Cost** $ (band-culled). **Ver** SV.

**SF-200 Freshly resurfaced world** *(new, anomaly)*. A world that has just overturned its lid (EP): one uniform young
unit with almost no craters, still-warm glowing seams and steaming plains.
- **Needs** EP; a very rare "now" phase of its cycle.
- **Rarity** anomaly.
- **Ch** H, C, E. **Gen** SPEC (unit age near zero) plus SF-51. **Cost** 0. **Ver** SV.

**SF-201 Polar vortex and collar** *(new)* [GK]. A cold collar and a rotating vortex over a pole: Venus's polar collar
and vortex, Titan's south polar vortex after equinox. An atmospheric signature for bodies whose surface is hidden.
- **Needs** a thick deck or haze (A5, A12) and a rotating body.
- **Rarity** common among covered bodies.
- **Ch** A. **Gen** COS. **Cost** 0. **Ver** CV.

**SF-202 Locked-world circulation pattern** *(new)* [GK]. On star-locked worlds with air, an eastward-shifted
substellar cloud chevron, an equatorial superrotating jet and two night-side cyclonic gyres (the Matsuno-Gill pattern
of locked-planet models). An atmospheric signature for covered locked worlds.
- **Needs** a star lock and air with clouds.
- **Rarity** common among star-locked bodies with clouds.
- **Ch** A. **Gen** COS (from the live star direction until SF-07 is fixed). **Cost** 0. **Ver** CV. [A21][A23]

---

## 5. Consistency rules

The rules below are data in Core, and every "forbidden" line in §5.8 becomes a test run over a sector sample. Table A's
rows are listed in evaluation order, collapse states first, and the first match wins. Two tests guard it: every sampled
body matches at least one row (so none falls through and exactly one is chosen), and named probe bodies (Mercury, Moon,
Mars, Venus, Earth, Titan, Pluto, Triton, Io, Europa) land in their intended rows.

Temperatures:
- **Surface temperature:** the stored atmosphere temperature T0 on bodies with air, T_eq without (as the audit did).
  Where the stored value cannot carry a look (the Venus gate, hot oceans), the gate uses insolation and the air column
  instead, and the compromise is documented (§3.4).
- **Local values:** polar, night-side and substellar temperatures from the climate field (SF-06); on airless bodies the
  local temperature T(θ) = √2 × T_eq × cos^(1/4) θ (no heat redistribution), which also drives melt (§4.13).
- **KSP values:** stay as they are; the rules explain them and never change them.

### 5.1 Clouds, hazes and sky follow the air

Solid bodies, condensed from [atm. Table A] and corrected after review. "Water" means the PS-12 inventory is non-zero
(always true for the Ocean kind). "Effective volatile air" is the vapour pressure of the surface ice (§5.2), used for
features on bodies the generator stores as airless. Rows are in evaluation order; IDs are kept from the first draft so
references stay valid, and A15-A17 are new.

| # | Regime | Conditions | Clouds | Surface liquids | Sky and haze |
|---|---|---|---|---|---|
| A14 | Lava | local T above the solidus on part of the day side (melt rule, §4.13) | night-side and terminator silicate "snow" clouds | magma ocean or ponds on the day side | black or dim orange (Na) |
| A4 | N2 collapse | N2-dominated air, T below N2 saturation at P (any T: N2 ice plains below 63 K, N2 seas from 63 to 126 K) | low N2-ice clouds | N2 seas above 63 K, N2 ice below | by τ_R; thin tholin if CH4 |
| A6 | CO2 collapse | μ 0.044, T below CO2 saturation | CO2-ice clouds, CO2 snow | CO2 seas at 216.6-304 K, CO2 ice below | white to pale yellow |
| A1 | Airless | no stored air, and effective volatile air below about 0.1 Pa | none | none, except vent-fed sulfur or lava ponds (the low-volatility-melt exemption, §5.2) on heated bodies | black; Na glow near hot stars |
| A2 | Tenuous volatile | effective volatile air of N2, CO or CH4 at about 0.1 Pa-1 kPa, T < 80 K (Pluto about 1 Pa, Triton about 1.4 Pa, both stored airless) | rare thin N2-ice wisps | none | black overhead, blue limb; thin layered tholin if CH4 |
| A5 | Titan-like | N2 air ≥ 20 kPa, CH4 partial pressure at saturation (§5.2), about 75-130 K | CH4 convective clouds at 0.5-1.5 H, under 1-10 %; C2H6 polar hood | CH4 lakes at about 90-100 K, ethane-rich lakes to about 120-130 K, polar or in basins | orange; tholin depth continuous (SF-124), detached layer |
| A15 | Cold clear N2 | N2 air above its saturation, T < 176 K, CH4 below saturation or absent | none, or rare thin N2 or CH4 wisps | none (frost and ice plains) | by τ_R; thin tholin if CH4 |
| A3 | Tenuous warm | 0.1-3 kPa, 150-300 K (Mars) | high CO2-ice wisps, water-ice belt, polar hoods; ≤ 20 % cover, τ ≤ 1 (dust storms excepted) | dark brine seeps at 200-273 K | blue-black clean, butterscotch dusty, blue sunsets |
| A11 | Steam | water and T ≥ T_boil(P); or water past the runaway limit (no stored ocean); or drawn, non-ocean water above about 340-350 K | steam deck, 100 % | none | white-yellow |
| A12 | Venus-like | (past the runaway limit, or zero water) + volcanic sulfur supply + P ≥ about 1 MPa + oxidising air | H2SO4 deck at 3-4.5 H, 100 %, pale yellow-white, streaks only faint in visible light; polar collar (SF-201) | none; speculative sulfur ponds at 390 K to T_boil | dim yellow-orange at the ground; upper acid haze |
| A10 | Hot wet | a stored Ocean-kind sea at 330-647 K or past the runaway limit (the KSP-ocean compromise only) | high H2O overcast, 70-100 % | the stored KSP ocean | white |
| A17 | Warm dry thick | P ≥ about 1 MPa, T ≥ 176 K, no water, no Venus gate (no sulfur supply or reducing air) | none, or a thin dust or S8 haze | none | dim, yellowing with τ_R; dusty if windy |
| A8 | Temperate wet | 273 K ≤ T < T_boil(P), below the runaway limit, water | H2O, cover from SF-183 within 40-70 %: rain belt, dry belts at φ_H, storm tracks, cyclones; star-locked: substellar dome | water oceans, lakes, brines | Rayleigh by τ_R, star-weighted; orange haze only if CH4/CO2 > 0.1 and no O2 |
| A7 | Cold wet | 176-273 K, ≥ 1 kPa, water | ice clouds and cirrus, cover from SF-183 within 20-50 % | brines (≥ 198-252 K by salt), NH3-H2O (≥ 176 K), ice-lidded seas | by τ_R and star |
| A16 | Cold dry | 176-273 K, ≥ 3 kPa, no water | none, or thin dust or CO2-ice wisps | none | τ_R plus dust tint |
| A9 | Temperate dry | 273-400 K, P < 1 MPa, no water | thin water or ice clouds, 0-20 % | none (salt flats) | τ_R plus dust tint |
| A13 | Hot moderate | T > 400 K, P < 1 MPa, dry | none, or a thin S8 or sulfate haze if volcanic | sulfur pools at 390-700 K | by τ_R; yellow if sulfur |

**Runaway limit.** Tested in insolation, not with the stored T_eq: the stored T_eq uses a random albedo of 0.1-0.4 that
is not tied to clouds or oceans, so an Ocean-kind world at S = 1.0 with albedo below 0.18 would read "past runaway"
inside the generator's own habitable zone (S ≤ 1.107). Instead, compare S_eff with the runaway inner edge S_run(T_eff)
of Kopparapu et al. (2013), the same edge the generator's habitable zone uses (about 1.1 S⊕ for G stars, lower for M
stars). The physics behind it: absorbed sunlight above about 282 W/m² starts a runaway greenhouse [A37].
- **Star-locked bonus**, a function of the rotation period: about × 2 for P_rot ≳ 20 d, falling to about × 1.2 at a
  few days. The substellar cloud dome that raises a locked planet's albedo weakens as the rotation period drops toward
  about 10 days (Kopparapu et al. 2016, https://arxiv.org/abs/1602.05176) [A21][M3]; most of the generator's locked
  habitable-zone planets orbit mid and late M dwarfs and rotate fast.

**Giants** use Table B of the atmosphere notes through `GiantLook.ClassOf` (SF-132), outside this session's scope.

**Modifiers for every regime:**

| Input | Effect |
|---|---|
| Gravity | Layer heights in metres ∝ H ∝ 1/g. Low g: more haze, taller decks, larger convective cells (SF-184). High g: thin, compact decks that clear quickly; dust settles slower at low g |
| Real rotation | Jets from equator to pole N ≈ ½√(aΩ/U); dry belt at φ_H ∝ 1/(Ωa). Slow rotators (φ_H > 60°): one belt, superrotating streaks. Polar lakes follow a small liquid inventory, not rotation (SF-120) |
| Star lock | Substellar dome on wet worlds, clear night side, night-side ice, no seasonal caps; short orbits shift the dome east (SF-202) |
| Parent lock (moons) | Seasons from the parent's tilt (PS-18): polar hoods, seasonal clouds and lake asymmetry stay allowed |
| Insolation | More convection and cover as S rises; past the runaway limit, water worlds go to steam (or hot-wet for stored seas) |
| Star T_eff | Sky = star × λ⁻⁴, applied once. M stars: darker, less saturated skies, darker oceans, greyer snow [A28][A29]. F stars: deeper blue |
| Tilt and eccentricity | Frost-fringe width ∝ sin(tilt); above 54° a possible equatorial ice belt. Eccentricity strengthens dust seasons and makes caps unequal |
| Volcanism (PS-09) | Feeds SO2, sulfate and S8 hazes; steam plumes on wet worlds; a patchy SO2 atmosphere is shown only as frost on airless Io-likes [tect. §9] |
| Relief | Orographic clouds, lee waves and rain-shadow deserts downwind of high relief (SF-185) |

### 5.2 Liquids follow pressure and temperature

**Which pressure.** For the main gas, and for water (whose evaporation sets its own partial pressure), a liquid is
allowed when T_triple < T_s < min(T_crit, T_boil(P_s)) and P_s > P_triple. The boiling point at P comes from
1/T_b = 1/T_ref − (R/L) ln(P / P_ref), from the 1-bar point [atm. §5][A46]. **Trace condensables** (methane, ethane in
N2 air) use their partial pressure instead: a methane lake needs x_CH4 × P ≥ P_sat,CH4(T), lowered by Raoult's law for
CH4-C2H6-N2 mixtures. Titan (1.47 bar, 5.7 % CH4, 94 K) sits at about 50 % methane humidity, so pure methane lakes are
confined to roughly 90-100 K at 1-2 bar and ethane-rich lakes to about 120-130 K or below; the total-pressure window
(75-190 K) is far too wide. PS-13 therefore outputs mixing ratios.

| Liquid | Triple point | Boils at 1 bar | Critical point | Notes |
|---|---|---|---|---|
| Water | 273.16 K, 0.611 kPa | 373 K | 647 K, 22.06 MPa | ~453 K at 10 bar, ~584 K at 100 bar |
| Chloride brines | eutectics NaCl 252 K, MgCl2 ~240 K, CaCl2 ~223 K | ~water | — | cold wet worlds only |
| Perchlorate brines | eutectics ~198-206 K | — | — | metastable; Mars-like seeps [A30] |
| Ammonia-water | eutectic 176 K at 33 % NH3 | — | — | cryovolcanism, inner oceans [A31] |
| Methane | 90.7 K, 11.7 kPa | 112 K | 190.6 K, 4.6 MPa | a trace gas in N2 air: partial pressure decides |
| Ethane | 90.4 K, 1.1 Pa | 185 K | 305 K, 4.9 MPa | barely evaporates at Titan temperatures |
| CH4-C2H6-N2 mix | liquid to ~75-80 K | — | — | Titan's seas, up to 160 m deep; Raoult's law sets each component's vapour pressure |
| Nitrogen | 63.2 K, 12.5 kPa | 77.4 K | 126.2 K, 3.4 MPa | |
| CO2 | 216.6 K, 518 kPa | sublimes at 194.7 K | 304.1 K, 7.38 MPa | liquid only above 5.18 bar |
| SO2 | 197.7 K, 1.7 kPa | 263 K | 430.7 K, 7.9 MPa | frost and vent deposits only: SO2 seas would need SO2-dominated air, which the stored μ never allows |
| Sulfur | melts at 388-392 K; vapour about 0.4 Pa at the melt point | 718 K | ~1,314 K | viscosity jumps ~10⁴ × at 432 K; near-vacuum pools only through the low-volatility-melt exemption (rule 6); never glows at 1 bar or less (SF-51) |
| Silicate lava | basalt erupts at 1,370-1,470 K | — | — | komatiite 1,800-1,900 K; natrocarbonatite 770-870 K |
| Supercritical CO2 or water | above the critical point | — | — | no sea surface, only denser murk (Venus surface, steam worlds) |

Rules:
1. **Main-gas collapse.** If T_s is below the saturation temperature of the main gas at P_s, the atmosphere is
   condensing. Show seas of that gas when T_s is above its triple point, and frost plains and caps below it. CO2
   saturates at 233 K at 10 bar and 268 K at 30 bar; N2 at 77 K at 1 bar and 68 K at 0.3 bar. In the generator thick
   CO2 needs T_eq ≲ 170 K and N2 needs T_eq ≲ 45 K for this.
2. **One dominant liquid per body:** water, hydrocarbon, CO2, N2, sulfur or magma, never two on the same surface
   [exotic §3, rule 13]. Brines and ammonia-water count as water.
3. **Open water** needs T_s < T_boil(P_s) and insolation below the runaway limit (§5.1, tested in S_eff). A stored
   Ocean-kind sea outside that window keeps its KSP ocean and takes the hot-wet look (A10) or an ice lid (A7). The audit
   found 109 such ocean worlds outside 273-373 K. Drawn (non-ocean) water is never painted above about 340-350 K.
4. **Where a liquid is drawn.** The water ocean uses KSP's ocean slot (Ocean kind only). Everything else is painted
   (SF-33, SF-78), and liquid seen from orbit uses the scaled-map colour (SF-34).
5. **Liquid colour** follows the liquid and its content (SF-34), never a global constant.
6. **Low-volatility melts** (sulfur, silicate lava) are exempt from P_s > P_triple: short-lived, crusted, vent-fed
   ponds whose evaporation is limited by the crust. Equivalently, a pond is allowed when its lifetime against the
   sublimation flux exceeds the vent's resupply time.

**Airless bodies: volatile stability.** On an airless body (66 % of bodies), "above the frost point" is undefined: with
P ≈ 0 the phase rule puts every ice above its frost point. Stability in vacuum is set by the sublimation rate and
gravity [GK estimate]:

| Ice | Stable | Sublimating to a lag | Lost |
|---|---|---|---|
| H2O | below about 110 K (survives billions of years) | about 110-160 K, lost over Myr: Callisto's dark lag (SF-97) | above about 160 K, except cold traps (SF-98) |
| CO2 | below about 60-70 K (my Clausius-Clapeyron estimate: about 1-2 m lost per Gyr at 60 K, about 0.6 m per year at 80 K) | — | warmer, except cold traps |
| N2, CO, CH4 | retained only by large, cold bodies: a Jeans-type criterion on temperature and escape velocity (Schaller and Brown 2007, volatile retention [GK]) | seasonal transport between cold regions | small or warm bodies |

F18, F19 and F25 are checked against this table on airless bodies.

**Effective volatile atmosphere.** The generator never stores a pressure below about 0.32 kPa, about 300 × Pluto's, so
real Pluto and Triton analogues are stored airless. For features only, the state derives an effective volatile
atmosphere from the equilibrium vapour pressure of the retained surface ice at T (N2 gives roughly 0.1-10 Pa at
35-45 K; CH4 much less). Above about 0.1 Pa it allows sublimation dunes, fans, plume drift and penitentes, whatever the
stored KSP pressure. The same vapour pressures feed the stability table above.

### 5.3 Fluid-cycle landforms need their cycle

| Feature | Needs | Forbidden when |
|---|---|---|
| Rivers, valleys, deltas, fans (SF-72, SF-74, SF-76, SF-77) | a gas that rains or snows (PS-16), a liquid window at the surface, relief | no liquid window now. Exception: relict channels (SF-73, SF-75) on past-wet bodies |
| Lakes and seas (SF-33, SF-78) | a liquid window plus supply; polar or basin-biased on marginal worlds | outside the window |
| Evaporites (SF-112) | lakes that dry out | permanent seas, or no liquid ever |
| Dunes (SF-63) | loose dry sand-sized grains, wind above threshold (Mars's is about 10 × Earth's) | ocean, wet, ice-lidded or airless surfaces, except sublimation dunes |
| Dust-devil tracks (SF-69) | dry sunlit ground, thin to moderate air | wet ground, thick decks, no air |
| Caps, snow, glaciers (SF-83, SF-85, SF-88) | a gas that freezes at the cold pole or night side; N2 glaciers flow at ~40 K; ice sheets by local climate (SF-85) | poles warmer than that ice's frost point; on airless bodies, outside the volatile-stability table |
| Karst and labyrinths (SF-111) | dissolution by the liquid, now or before | no liquid, ever |
| Smoothed, crater-poor relief (SF-02 damping, SF-61) | erosion by thick or wet air | airless bodies, which keep their craters |
| Coasts and beaches (SF-31) | a sea plus wind waves | — |
| Cryovolcanic flows (SF-106, SF-107) | NH3-H2O or brine under an ice crust | warm surfaces |
| Polygons, pingos, scallops, ramparts (SF-60, SF-91 to SF-93) | ground ice plus seasons | hot or dry bodies |
| CO2 pits, N2 cells, penitentes (SF-94 to SF-96) | the right ice at the right temperature; thin air or an effective volatile atmosphere above about 0.1 Pa for penitentes | warm bodies, thick air |
| Hollows (SF-113) | hot airless rock | air, ice |

**Overprint order per vertex** [surf. §5]: age units, then old craters and basins, then tectonic and ice-shell
features, fluvial and glacial carving, young craters and rays, wind cover, and finally weathering colour. This gives
correct cross-cutting: young rays over old grooves, dunes filling old craters. It matches today's `Raw` order of old
landforms, craters, young landforms (`TerrainField.cs:332-370`).

### 5.4 Relief and sizes follow gravity and radius

1. **Vertical relief is strength-limited:** h_max ≈ S/(ρg), about 10 km for Earth rock (Everest 8.8 km; Olympus Mons
   21.9 km at 0.38 g). Ice is about half as strong.
   - Heat-pipe crust breaks the simple rule: Io's tallest is 17.5 km where more is predicted, because it is stacked
     lava, not one strong slab [T16][T17].
   - Keep today's general relief factor (g0/g)^0.35, but cap tall features (volcanoes, belts, scarps, ridges) at
     h_max = 10 km × (9.81/g) × material, and keep the existing clamps: about 0.1 R on small bodies, a span under
     0.6 × atmosphere depth, and the SOI span.
   - Every feature is also capped by the slope rule of §4.0 (height ≤ 0.6 × half-width, walls ≤ 50°, on the KSP body).
2. **Horizontal sizes of ballistic and roof-span features grow at low g:** cones (Mars scoria cones have bases 2.6 ×
   wider than Earth's), plume rings and lava-tube widths (∝ 1/g). Caldera size does not follow 1/g: Venus (g = 8.9)
   has calderas of about 68 km, larger than Mars's 47.7 km (g = 3.7); calderas follow the magma reservoir and are drawn
   by regime (SF-40).
3. **Crater transition** D_sc = 15 km × 1.62/g for rock and about 4 km × (1 m s⁻² / g) for ice, with icy complex
   craters 0.3-0.4 as deep as lunar ones (SF-54).
4. **One scaling rule** (§4.0): geometry on the real body, every length scaled by the KSP radius ratio, relief through
   the relief model and the slope cap.
5. **Plume height** H = v²/2g in vacuum; the deposit ring radius is about 2H (SF-48, SF-49); both then scaled by the
   radius ratio.
6. **Dune wavelength** ∝ (ρ_grain/ρ_air) d (SF-64).
7. **Fold, wrinkle-ridge and graben spacing** grows with lithosphere thickness: thick, cold lids on small old bodies get
   wider spacing [GK].
8. **The angle of repose** (30-35°) barely depends on gravity; landslide runout grows with volume (SF-25, SF-26).
9. **Cloud and haze heights** scale with H = RT/(μg) (SF-119).
10. **High-gravity bodies** get lower, flatter relief and more erosion; small moons get taller relief and sharper
   craters. This is already true in the code, and the rules sharpen it [exotic §3, rule 10].

### 5.5 Activity follows heat

1. **Heat sets the regime:** q = q_rad + q_tide (PS-05, PS-06), then the activity index (PS-08), then the regime
   (PS-09, §3.3). No volcanic, cryovolcanic or plume feature appears without heat behind it:
   - sulfur volcanism on moons needs tidal heat;
   - on planets it needs lava temperatures or a heat-pipe regime;
   - tiger stripes and plumes need q_tide above a threshold.
2. **Counts scale with heat:**
   - edifices, flows and coronae ∝ the activity index;
   - HP worlds have 50-150 block mountains and hundreds of paterae;
   - SL worlds have a few giant shields;
   - DL worlds have only relics.
3. **Duty cycles** [tect. §10]:
   - Earth has 40-50 volcanoes erupting continuously and about 20 erupting on a given day, out of about 1,200-1,350
     Holocene volcanoes: 3-4 % "on".
   - Io showed over 75 hot spots in 5 years, in two classes (persistent; brief and bright), with outbursts rare.
   - The game uses 5-15 % active-capable and 1-3 visibly active on SL and ML worlds, and 30-60 % persistent on HP
     worlds (*taste*).
4. **Within a system,** heat falls steeply outward (a^−7.5), so the inner moons of a giant are active and the outer
   ones dead. Free eccentricity is damped over the system age (§3.3); resonant pairs (PS-07) keep a forced
   eccentricity. This makes systems coherent: Io, Europa, Ganymede, Callisto.
5. **Activity feeds the air:** SO2, sulfate and S8 hazes (PS-17), Venus decks need a sulfur supply (SF-131), and steam
   plumes form on wet volcanic worlds.

### 5.6 Age shows on the surface

- **Craters:** density per unit follows its age (SF-53).
  - Heat-pipe bodies and magma surfaces: none.
  - Europa-like: few, with a surface age of 20-200 Myr.
  - Callisto-like and lunar highlands: saturated.
  - Mobile-lid ocean floors: 0.1-0.2 Gyr old.
- **Rays** fade within about 1 Gyr (faster near the star). **Weathering** darkens and reddens with exposure. Fresh
  scarps and young craters are brighter (SF-134).
- **Dead bodies** take the system age, from star age (`SystemGenerator.cs:40`). Halo systems at 8-12 Gyr and young
  systems under 1 Gyr should look different (PS-28).
- **Past regimes** leave relics: tesserae, sutures, grooved lanes, fossil ocean floors (PS-10).

### 5.7 Life follows strict gates

Gates, in order [exotic §4]:

| Need | Gate |
|---|---|
| Surface liquid water | Ocean kind (including thick-CO2 outer-habitable-zone ocean worlds: the outer edge is defined by multi-bar CO2 greenhouses [GK, Kopparapu 2013], and the generator's Ocean-kind worlds can carry 10-45 bar CO2 at 260-350 K, which is not a collapse state); or a wet rocky planet at 260-350 K with P > 0.3 bar; or the eyeball or terminator band; or (L2 only) a temperate moon with air and painted water. L1 also allows subsurface oceans (PS-24) |
| Energy | no brown-dwarf hosts (excluded by stellar class; they are 37 % of the census region). L1-L2: no T_eff gate (chemotrophic and anoxygenic life does not need visible light). L3 and up: a soft penalty below about 3,000 K, not a hard cut: oxygenic photosynthesis is light-limited around the coolest stars, not impossible (Lehmer et al. 2018, https://ui.adsabs.harvard.edu/abs/2018ApJ...859..171L; Chitnavis et al., https://arxiv.org/pdf/2309.12845), so TRAPPIST-1-like systems (about 2,566 K [GK]) stay possible |
| Age | microbes after 0.5 Gyr × f, oxygen after 2.0 Gyr × f, marine complex life after about 3.9 Gyr × f, land plants after about 4.1 Gyr × f (Earth's about 470 Ma), forests after about 4.2 Gyr × f (about 385 Ma) [GK]; f log-uniform in 0.5-2 per body |
| Stability | e < 0.2; not a tidal Venus; no close companion star; no runaway |
| Exclusions | magma, carbon theme, Venus-like, steam, collapse worlds, abiotic oxygen worlds. Thick air alone is not an exclusion |
| Oxygen | L3 and up need `HasOxygen`; P(abiotic) by host mass: about 0.8-0.9 below 0.3 M☉, about 0.1-0.2 for K and G hosts (SF-164) |
| Bonus | K dwarfs at 5-8 Gyr ("superhabitable") multiply the chance of complex life [X34] |
| Locked worlds | on star-locked worlds, life only in the habitable band of the substellar frame; plants face the fixed sun |

Draft targets per system: L1 1 in 500, L2 1 in 3,000, L3 1 in 1,000, L4 1 in 7,000, L5 1 in 25,000 (owner decision,
§9). They do not yet add up against the oxygen supply (about 1 oxygen world per 500 systems; see SF-169): the wave-0
census re-derives L3-L5 from the host-mass split and reports expected sightings within a player's reach. Where the
targets and the split conflict, the owner decides which takes priority.
Microbial tiers never need oxygen. Lookalikes (abiotic oxygen, iron-oxide reds, sulfur yellows, tholin oranges, salt
pinks) stay common, so real life feels earned [X9][X27][X29].

### 5.8 Forbidden combinations (each one a test)

F1-F16 are from the atmosphere notes; F17-F30 add geology, archetypes and life. "Audit" names the measured flag each
rule removes.

| # | Forbidden | Reason | Audit flag removed |
|---|---|---|---|
| F1 | Any liquid outside its window (partial pressure for trace condensables; the low-volatility-melt exemption applies) | phase physics (§5.2) | ocean worlds outside 273-373 K (0.16 %) |
| F2 | Open water oceans past the runaway limit (tested in S_eff), except the stored-ocean compromise (A10) | ~282 W/m² limit | |
| F3 | A main gas colder than its own saturation, without collapse features | §5.2 | |
| F4 | Clouds, rivers, dunes or aurora on airless bodies; sublimation dunes, fans, plume drift and penitentes only with an effective volatile atmosphere above about 0.1 Pa | no air | |
| F5 | Opaque condensate decks (τ > 3) under 3 kPa; dust storms exempt (Opportunity measured τ ≈ 10.8 at about 0.6 kPa) | too little condensable (Mars water-ice clouds τ ≤ 1) | |
| F6 | Liquid-droplet cumulus or lightning where the whole column is below ~233 K | only ice clouds | |
| F7 | Tholin haze with O2; H2SO4 decks in H2- or CH4-rich air; S8 haze with O2 | redox | |
| F8 | A blue Rayleigh sky under a global haze, dust storm or deck | the aerosol dominates | |
| F9 | Dunes on ocean, ice-lidded or wet surfaces | no dry grains | |
| F10 | Seasonal features on bodies whose spin axis is not tilted relative to the star (star-locked planets, zero-tilt bodies); parent-locked moons keep their parent's seasons | no seasons | |
| F11 | Tropical cyclones within 5° of the equator, on dry worlds, outside the warmest sea-surface quartile, or on slow star-locked worlds without open ocean | no Coriolis or no fuel | |
| F12 | Many narrow bands on slow rotators | Rhines scale | |
| F13 | Bright white water decks on giants above 350 K | water evaporates | |
| F14 | Green or red oxygen aurora in pure H2 or N2-CH4 air | no oxygen | |
| F15 | Water rain, rivers or blue lakes on Titan-like, collapse or Venus-like worlds | wrong liquid window | |
| F16 | Fresh rain-cut channels where no liquid window exists now (relict channels allowed) | §5.3 | |
| F17 | An acid deck with a surface ocean, without a sulfur supply, or without the A12 gate | A12 conditions; acid haze needs a dry surface | Venus decks below 200 K (6.21 %) |
| F18 | Frost or ice ground above that ice's frost point (on airless bodies: outside the volatile-stability table, §5.2) | stable ices | frost on hot Sulfur worlds (4.60 %); Nitrogen styles above 63 K (2.95 %) |
| F19 | Polar caps where the cold pole is above the species' frost point (airless: the stability table) | §5.3 | polar caps above 300 K (1.05 %) |
| F20 | Sulfur volcanism, lava lakes or glow without tidal heat (moons) or lava temperatures (planets) | §5.5 | cold glowing moons (0.69 %) |
| F21 | Temperate rocky worlds with air and water but no liquid, wet cloud or lake | §5.2 | temperate dry worlds (1.42 %) |
| F22 | Craters on HP or MO units; dense craters on IA units; tidal-flexing features (lineae, cycloids, chaos, tiger stripes) on IA-convective or ID bodies | resurfacing; no daily flexing | |
| F23 | Continents or bimodal hypsometry without ML or SQ plus water | no water, no granite | |
| F24 | Ice-shell tectonics or cryovolcanism on rocky kinds, or on icy bodies without heat now or before | PS-24 | |
| F25 | Nitrogen glaciers, cells or geysers with T_eq above ~50-60 K, or on bodies that cannot retain N2 (Jeans-type rule, §5.2) | N2 ice not stable | |
| F26 | Water, oxygen, wet clouds, life or white water caps in a carbon-theme system | chemistry | |
| F27 | Two dominant liquids on one surface | §5.2 | |
| F28 | Any life tier without its gates; L3 or higher without `HasOxygen`; plants outside the habitable band of a star-locked world | §5.7 | |
| F29 | Rays or small craters under thick air (below the screening size) | screening (SF-59) | |
| F30 | Any height that depends on time | landed vessels and pins | |

Three audit rows are not contradictions but are handled too:
- **Ocean worlds under a full deck** (0.47 %; 62 % of ocean worlds are never seen as oceans) get A8 cloud cover of
  40-70 % instead.
- **Dune fields under 1 kPa** (0.28 %) follow the threshold of SF-64.
- **Hot Moon/Classic bodies that look exactly like cold ones** (1.01 %) get temperature-driven palettes and features
  (SF-133, SF-148).

Together the F rules cover all of the audit's flags, which today mark 15.5 % of bodies; the target is under 0.5 %,
leaving only borderline cases (§8.6).

Three more tests come with the rules, all run in wave 0 before any look work:
- **Coverage:** every sampled body matches a Table A row (§5.1), and the probe bodies land in their intended rows.
- **Census:** the regime and archetype shares match §3.3 and the rarity ledger (§8.4) within stated tolerances,
  including active ice shells at 5-10 % of icy bodies and heat-pipe worlds at 1-5 % after damping.
- **Partial pressures:** every liquid-phase check for a trace condensable uses its partial pressure (a unit test per
  species on Titan-, Pluto- and Mars-like inputs).

---

## 6. Compatibility matrix

The matrix and the pair table should become one data table in Core, next to the rules of §5, with a test for every
cell.

### 6.1 Feature groups against body conditions

**Symbols:**
- **R:** required.
- **r:** at least one of the r cells in that row is required.
- **X:** excluded.
- **F:** favoured (raises weight or count).
- **·:** indifferent.

**Columns:**
- **Air0:** airless: no stored air and an effective volatile atmosphere (§5.2) below about 0.1 Pa. **Thin:** about
  0.1 Pa-10 kPa, stored or effective. **Thick:** ≥ about 1 MPa.
- **Liq:** a surface liquid now. **Past:** past-wet. **Icy:** an icy kind.
- **ML, SL, DL, HP, EP/SQ, IA:** regimes (§3.3); IA means either kind of active shell unless a note says IA-tidal.
- **LockS:** locked to the star (planets). **LockP:** locked to the parent (moons; seasons from the parent's tilt).
  **Young:** unit age under 1 Gyr. **Old:** over 3 Gyr.

Where the phase rule (§5.2) decides, a cell defers to it ("·") instead of repeating it.

| Feature group (SF) | Air0 | Thin | Thick | Liq | Past | Icy | ML | SL | DL | HP | EP/SQ | IA | LockS | LockP | Young | Old |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Plates, belts, arcs, continents, chains (09-15, 27-28, 37-38, 187) | X | · | · | R | F | X | r | X | X | X | r | X | · | · | F | · |
| Dichotomy, rise, giant shields, chasma (17, 29, 35-36) | · | F | · | · | F | X¹ | X | r | r | X | X | X | · | · | · | F |
| Tesserae, coronae, pancake domes, canali (22, 42, 45-46) | · | · | F | X | · | X | X | · | · | X | R | X | · | · | F | · |
| Heat-pipe set: blocks, paterae, plume rings, sulfur (23, 40, 48, 115) | F | · | X | X | · | X | X | X | X | R | X | X | · | F | R | X |
| Maria and wrinkle ridges (20, 44) | F | · | · | · | · | X | · | r | r | X | F | X | · | F | · | F |
| Lobate scarps (21) | F | · | · | X | · | X | X | r | r | X | X | X | · | · | X | R |
| Dense craters, multi-ring basins (53, 55) | F | · | X | X | · | · | X | · | F | X | X | X | · | · | X | R |
| Rays, oblique craters, secondaries (56-57, 189) | r | r | X | X | · | · | · | · | F | X | · | X | · | · | · | · |
| Screening, crater clusters, dark parabolas (59) | X | · | R | · | · | · | · | · | · | · | F | · | · | · | · | · |
| Palimpsests, grooved terrain (58, 104) | F | · | X | X | · | R | X | X | X | X | X | F² | · | · | X | F |
| Ice-shell tectonics, cryovolcanism (99-103, 105-108) | F | · | X | X | · | R | X | X | X | X | X | R² | · | F | R | X |
| Dunes, yardangs, streaks, dust devils (63-69) | X³ | F | · | X | F | · | · | · | · | X | · | X | F | · | · | · |
| Rivers, lakes, deltas, fans (71-79) | X | · | · | r | r | · | F | · | · | X | · | X | · | · | · | · |
| Karst, evaporites (111-112) | X | · | · | r | r | · | · | · | · | X | · | X | · | · | · | · |
| Glaciers, ice sheets, moraines (85, 88-90) | X | · | · | r | r | F | · | · | · | X | · | X | F | · | · | · |
| Seasonal frost, polar hoods, greening, CO2 jets (84, 123, 179, 195) | X | · | X | · | · | · | · | · | · | · | · | · | X | · | · | · |
| Polygons, pingos, scallops, ramparts (60, 91-93) | X | F | X | · | F | F | · | · | · | X | · | · | · | · | · | · |
| CO2 pits, N2 cells, penitentes, knobs (94-97) | F³ | F | X | X | · | F | · | · | · | X | · | · | · | · | · | F |
| Hollows, cold-trap ice, space weathering (98, 113, 134) | R | · | X | X | · | · | · | · | F | X | · | · | · | · | · | F |
| Leading/trailing, two-tone, polar stains (135-137) | F | · | X | · | · | · | · | · | · | · | · | · | · | R | · | · |
| Rain belts, cyclones, storm tracks (120, 122) | X | X | · | R | · | · | · | · | · | · | · | · | ·⁴ | · | · | · |
| Substellar cloud dome, eyeball, locked circulation (121, 143, 202) | X | X | · | R | · | · | · | · | · | · | · | · | R | X | · | · |
| Venus-type acid deck (131) | X | X | R | X | · | X | · | · | · | F | F | · | · | · | F | · |
| Tholin haze (124) | X | F | · | · | · | F | · | · | · | · | · | · | · | · | · | · |
| Dust storms (126) | X | F | X | X | F | X | · | · | · | X | · | · | · | · | · | · |
| Eruption plumes (49) | F | · | X | · | · | X | r | r | X | r | r | X | · | · | R | · |
| Geysers, fumaroles, hot springs (50) | X | X⁵ | X | R | · | X⁶ | F | F | X | X | F | · | · | · | F | · |
| Visible life, L2-L5 (171-181) | X | X | · | R | · | X | F | · | · | X | · | X | · | · | X | F |

Notes:
- **"Liq R"** means the right liquid for the feature: water for hot springs and life, any liquid for rivers.
- **The HP row is not exclusive with tidal locking;** most HP bodies are parent-locked moons.
- **Thick air** is a column rather than a regime because the census found so many thick cold atmospheres. Thick air
  alone excludes neither glaciers nor life (the outer habitable zone is defined by multi-bar CO2 greenhouses).
- ¹ Icy chasmata (SF-17: extensional canyons on icy moons whose ocean froze, Charon and Ariel) are allowed on ID bodies
  with past heat; the rest of the row is excluded on icy kinds.
- ² Grooved terrain and palimpsests suit IA-convective; lineae, cycloids, double ridges, bands, chaos, lenticulae, tiger
  stripes and plumes need IA-tidal; cryovolcanic domes and plains take either.
- ³ Sublimation dunes, Triton fans, plume drift and penitentes are allowed with an effective volatile atmosphere above
  about 0.1 Pa (which moves the body out of Air0).
- ⁴ F11 excludes only slow star-locked worlds without open ocean.
- ⁵ Hot springs need T_boil(P) above the spring temperature: roughly 20 kPa or more for 330 K springs.
- ⁶ Icy jets are SF-108 (the ice-shell row), not SF-50.

### 6.2 Notable pairs

| Feature | Relation | Other | Why |
|---|---|---|---|
| Lava lake (SF-41) | requires | volcano or patera (SF-35, SF-40) | exists today as a rule (`SurfaceSpec.cs:159`) |
| Stratovolcano (SF-38) | favours | arc (SF-11, SF-12) | water-rich magma from subduction; a low rate on SL and ML rifts and hotspots with evolved magma (Kilimanjaro, Erebus, Teide, Etna) |
| Hotspot chain (SF-37) | requires | plate motion (SF-09) | the track is the plate's rotation |
| Wrinkle ridges (SF-20) | requires | flood plains (SF-44, SF-107) | shortening of lava plains |
| Radial graben (SF-18) | requires | rise or corona (SF-36, SF-45) | stress around the uplift |
| Pit chains (SF-19) | requires | graben or lava tube (SF-16, SF-18, SF-43) | collapse over a void |
| Landslides (SF-25) | requires | tall steep walls | runout needs a drop |
| Ghost craters (SF-61) | requires | maria over older craters | rims poking through |
| Delta (SF-76) | requires | river plus standing liquid | sediment at a mouth |
| Evaporites (SF-112) | excludes | permanently full lake on the same basin | must dry out |
| Halophile ponds (SF-174) | requires | evaporites plus L2 | |
| Parabolic dunes (SF-63) | requires | vegetation (L4) | plants pin the arms |
| Dune seas | excluded by | grassland or forest on the same unit | plants stabilise sand |
| Dunes, streaks, plume drift, Triton fans, ripples | share | one wind field (SF-08) | they must agree |
| Penitentes (SF-96) | excluded by | thick air | sublimation needs thin dry air |
| N2 convection cells (SF-95) | requires | a large basin | the ice pools there |
| Tiger stripes, icy plumes (SF-105, SF-108) | requires | q_tide above threshold | replaces today's style gate |
| Rays (SF-56) | excluded by | air above ~1 kPa | erosion and screening |
| Small craters | replaced by | screening clusters under thick air (SF-59) | |
| HP regime | excludes | all craters, continents, dunes, old basins | burial by lava |
| Carbon theme (SF-152) | excludes | water, oxygen, wet clouds, life, white caps | chemistry |
| Abiotic oxygen (SF-164) | excludes | life tiers L3-L5 | by definition |
| Eyeball (SF-143) | excludes | latitude cloud belts, polar caps, seasonal frost | the cold pole is antistellar |
| Strong maria (SF-44, mare world) | anti-correlated with | a dense scarp network (SF-21) | a busy-body budget: one dominant theme per body (§8.2) |
| Magma-ocean shore (SF-150) | follows | the substellar frame (SF-07) | melt edge by insolation |
| Sulfur palette (SF-115) | requires | tidal heat (moons) or lava temperature (planets) | audit flag |
| Two-tone hemispheres (SF-136) | requires | slow rotation plus a dust source | thermal runaway |
| Glaciers (SF-88) | favour | moraines, eskers, fjords, tuyas (SF-89, SF-47) | |
| Glaciers | exclude | dunes on the same unit | ice cover |
| Rampart craters (SF-60) | requires | ground ice | fluidised ejecta |
| Cold-trap ice (SF-98) | requires | obliquity relative to the star under ~2° (moons: the parent's tilt plus inclination), airless | permanent shadow |
| Ice shelves (SF-86) | requires | Ocean kind plus a cold coast | KSP ocean limits |
| Biological haze (SF-181) | requires | L2, anoxic, warm; excludes O2 | tholin forms only without O2 |
| Venus-type deck (SF-131) | favours | tesserae, coronae, pancake domes, few small craters | the same planet class |
| Inner moons of a giant | favour | HP and IA; outer moons DL and ID | q_tide ∝ a^−7.5 |

---

## 7. Active features over time

### 7.1 Rules

1. **Time never changes heights.** Landed vessels are saved by position and altitude, and pins keep terrain
   bit-identical. An eruption changes only glow, particles, overlays, cloud and haze looks, and hazard values.
2. **Pure function of (feature key, UT).** No stored state and no simulation, so the result is correct after time warp,
   reloads and the in-flight cruise, and every player sees the same plume at the same moment.
   - The feature key is the body's surface seed plus the feature's placement index.
   - UT reaches about 1e12 s. `floor(UT / B)` is exact in double, and the phase UT − kB keeps sub-millisecond precision
     there (`docs/research/26-huge-ut.md`).
3. **Classes are drawn at generation** (SF-52): extinct, dormant (rare episodes), persistent (always on, with pulses),
   episodic (bucketed episodes), tidal (orbit-phase modulated), solar (sun elevation), seasonal (orbit phase and tilt).
   Hashes use `AddressHash` of (key, bucket); `DetMath` handles cos and exp.
4. **Time compression** is a taste decision, because KSP days are 0.25 × real and planet years about 0.29 × real:
   - periods shorter than a KSP day keep real durations (geysers, Strombolian pulses);
   - orbit-phase behaviour (Enceladus plumes, Triton geysers, seasons, dust-storm seasons) follows the KSP orbit,
     because that is what the player sees;
   - geological episodes (Loki's 440-540 days, eruptions lasting weeks to years) may be scaled by the KSP year factor
     so a player can witness one. Open question.

### 7.2 Physical anchors

| Behaviour | Anchor | Source |
|---|---|---|
| Fraction of volcanoes active | Earth: 40-50 in continuing eruption, about 20 erupting on a given day, out of about 1,200-1,350 Holocene volcanoes (3-4 %) | [T27] |
| Persistent and outburst hot spots | Io: over 75 hot spots in 5 years; persistent (a year or more) and brief bright ones; outbursts about 3 per 100 nights in one study | [T20] |
| Strombolian pulses | Stromboli explodes every 10-20 minutes and has done so for a very long time | [T26] |
| Geyser intervals | Old Faithful: 1.5-5 min eruptions; about 65 min after short ones, about 91 min after long ones, ± 10 | [T25] |
| Lava lake overturn | Loki Patera: every 440-540 days, front moving 1.2-1.7 km/day | [T19][X14] |
| Lava lake lifetime | Erta Ale since 1967 or earlier; Nyiragongo re-formed after 12 years | [T26] |
| Tidal plume modulation | Enceladus: 3-5 × brighter near apocentre than pericentre, lagging by hours | [T22][X13] |
| Solar geysers | Triton: near the subsolar latitude; plumes about 8 km, tails over 100 km | [T24][X15] |
| Dust storms | Mars: global storms only in the perihelion season (Ls 180-360°), about every 3-5 Mars years | [A25][X38] |
| Venus vent change | Maat Mons vent changed shape within 8 months (1991 Magellan images) | [T31] |

### 7.3 Algorithm sketch (pseudo-code, not project code)

```
// Episodes: buckets of length B; each bucket may start one episode.
bool Active(key, ut, B, pStart, durMin, durMax):
    k = floor(ut / B)
    for j = k down to k - ceil(durMax / B):                 // a few iterations
        h = Hash(key, j)
        if U(h, 0) < pStart:
            start = j*B + U(h, 1)*B
            dur   = durMin + (durMax - durMin) * U(h, 2)^2  // mostly short
            if start <= ut < start + dur: return true
    return false

// Pulses inside an episode or a persistent vent:
level = Pulse(key, ut - start, period(key), duty(key))

// Old Faithful style: replay from the day bucket start (B = 1 day, about 20 steps).
t = dayStart + U(Hash(key, day), 0) * 90 min
loop: d = short or long by hash; if t <= ut < t + d -> erupting; t += d + (d < 2.5 min ? 65 : 91 min) +/- 10

// Tidal plumes: brightness = base * (1 + (A - 1) * (1 - cos M) / 2), A = 3..5, M = mean anomaly at UT
// Solar geysers: on if the sun's elevation at the vent > threshold (diurnal and seasonal for free)
// Overturn: P = 440..540 d; a bright front sweeps the lake at angle 2*pi*frac(ut / P)
// Dust storm: year index from the orbit; roll Hash(key, year) < p(e, P); active near perihelion
```

### 7.4 Schedules by feature

| Feature | Class | Timing | Driver | Display |
|---|---|---|---|---|
| Lava lakes (SF-41) | persistent, or episodic over years | crust pulses of minutes to hours; overturn 440-540 d (Loki) | hash, period | glow level and front sweep |
| Volcanic vents (SF-35, SF-39, SF-40) | dormant, episodic, persistent | episodes of days to years; 3-4 % on (Earth), 30-60 % (HP) | PS-08 | glow, plume particles, summit haze |
| Eruption plumes (SF-49) | episodic | as the vent | vent state | umbrella particles near the camera; sprite from orbit |
| Geysers (SF-50) | periodic | 65 or 91 min ± 10; 1.5-5 min eruptions | duration rule | particles, steam |
| Fumaroles (SF-50) | persistent | continuous with pulses | hash | steam particles |
| Icy plumes (SF-108) | tidal | per orbit; peak near apocentre, 3-5 × | mean anomaly | jets, glow on the fissure |
| Triton geysers (SF-161) | solar | sun elevation above threshold, within ± 15° of the subsolar latitude | sun direction | dark columns drifting downwind |
| Dust storms (SF-126) | seasonal plus episodic | about 25 % per year, near perihelion | orbit, e, P | sky tint ochre; cloud layer turns dust |
| Seasonal caps and frost (SF-84, SF-123) | seasonal | KSP orbit and tilt | orbit phase | cap-edge shift (shader or scaled map) |
| Seasonal greening (SF-179) | seasonal | KSP orbit and tilt, by hemisphere | orbit phase | tint swap |
| Ocean blooms (SF-173) | seasonal | spring per hemisphere | orbit phase | scaled-map overlay |
| Burn scars and smoke (SF-180) | episodic | rare, per year | hash | smoke particles; scars static |
| Aurora (SF-127) | episodic | storm buckets, more often around active stars | PS-23 | night-side emissive shell |
| Lightning (SF-128) | persistent in storm belts | flashes of sub-seconds | hash | night-side flashes |
| Methane cloud outbursts (SF-118) | seasonal or episodic | Titan: cover under 1 %, up to about 10 % in outbursts | orbit, hash | cloud cover |

### 7.5 What KSP can show, and what it costs

- **Glow.**
  - Today glow is a static per-vertex mask (UV4) with one global colour (`PGGlowMod.cs:24`).
  - A per-body colour (SF-51) and a per-body time factor are cheap shader uniforms.
  - Modulating single features through a per-feature index in a free vertex channel is UNVERIFIED (UV4 and colour
    alpha are already in use) and needs a shader bundle rebuild.
  - **Fallback that needs no vertex channel:** a per-body low-resolution activity cube map (for example 6 × 32²,
    R8), built on the worker from the vent list and sampled by direction in the glow shader; each frame only a small
    uniform (a time phase, or a few changed texels) changes. This is the default plan; the vertex-channel route is an
    optimisation.
- **Particles.**
  - Plumes, geysers, fumaroles and smoke are spawned by a small **plume manager** that reads feature positions from the
    `TerrainField` within a distance budget, independent of PQS quad lifetimes (emitters on the `PGScatterMod` pattern
    would exist only on max-level quads near the vessel and would never show from altitude). At most about 8 emitters,
    within a 0.5-1 ms per frame budget [estimate].
  - From orbit, a billboard sprite per large plume above a set height, or nothing.
- **Deposits** (plume rings, fresh flows, snow blankets) stay static colour in the terrain.
- **Clouds and sky.**
  - Cloud coverage is baked today: `CloudLook.Build` thresholds a noise field at the coverage quantile into an R8 map
    with mips. Time-varying coverage (dust storms, methane outbursts) stores the continuous cloud field plus its CDF and
    thresholds it in the cloud shader with a time-varying uniform, instead of rebuilding 2048-wide maps (seconds of
    worker time plus 1-57 ms uploads).
  - Changing EVE layers at runtime is UNVERIFIED.
  - Scatterer sky colour changes (dust storms) need a check that runtime updates are cheap.
- **Scaled space.** Textures are baked once. Seasonal effects need a second texture with a shader blend, or a
  low-resolution overlay.
- **Vegetation.** Forests need far more than the 20 props per max-level quad that scatter places: a canopy ground
  family in the shader, plus sparse instanced trees near the camera without colliders.
- **What the player sees, per activity class:**

| Class | From orbit | From the ground or low flight |
|---|---|---|
| Persistent (lava lakes, HP vents) | night-side glow, steady with slow pulses | glow, crust motion, plume particles |
| Episodic (volcanoes) | a glow pulse on the night side; a plume sprite above a set height while erupting; a fresh deposit tint that fades | plume and ash particles, glow |
| Periodic (geysers) | nothing | steam column on schedule |
| Tidal (icy plumes) | a faint plume sprite brightening near apocentre | jets over the fissures |
| Solar (Triton geysers, CO2 jets) | dark fans and streaks (static), rare sprites | columns drifting downwind |
| Seasonal (caps, greening, dust) | cap-edge, tint and sky changes through the year | the same, plus local frost |

- **Cost.**
  - The schedule itself is a few hash calls per active feature per frame, limited to the loaded body and its visible
    features.
  - Nothing runs for unloaded bodies.
  - No version bump: visuals follow the pure functions. A cosmetic `ActivityLook.Version` lets old saves see changed
    schedules without breaking anything.

---

## 8. Variety model

"10,000 bowls of oatmeal" is the failure to avoid: outputs that differ mathematically but not perceptually [G42][G41].
Variety has to be authored as distinct rules driven by distinct physics, not drawn from bigger random ranges. Summing
every generator everywhere gives "noise soup", where every planet averages to the same texture [procgen §4]. Too much
on one body is the opposite failure: a busy body with every feature reads as clutter, and real bodies are often quiet
(Callisto, Io, the Moon's far side).

### 8.1 One owner per scale band

| Band | Size (real) | Owner | Entries |
|---|---|---|---|
| Planet | > 3,000 km | regime pattern and global fields | SF-01, SF-03, SF-06, SF-07, SF-09, SF-27 to SF-29, SF-36, SF-44 (hemispheric), SF-83, SF-135, SF-136, SF-187, SF-192, archetypes |
| Province | 300-3,000 km | the terrain type of a region | SF-04, SF-05, SF-10, SF-13, SF-22, SF-102, SF-104, SF-107, SF-111, SF-188, ergs, ice plains |
| Landform | 10-300 km | discrete features and signatures | craters and basins, volcanoes, coronae, chasmata, rifts, scarps, channels, lakes, PLDs, N2 cells, SF-189 to SF-191 |
| Local | 0.4-10 km | the province recipe's character noise | SF-02 damping, terraces, cones, pits, dune trains, ridges |
| Micro | < 400 m | ground map, shader, scatter | SF-68, SF-69, SF-80, SF-91, SF-94, SF-138 to SF-142, SF-195, life props |

Within one band, at most one or two generators lead at any point. Each band modulates the next one down as a mask
instead of adding on top of it.

### 8.2 Body character, budgets and combination rules

**Body character** (*design*). Before any feature is chosen, each body draws a few dials on its own tagged stream. They
are skewed or bimodal so that extremes happen [procgen §4.6]:

| Dial | Values | What it sets |
|---|---|---|
| Busyness | quiet (about 45 %), moderate (40 %), busy (15 %) | province count (1-2, 3-12, up to about 40), how many optional features may be active, signature count (0-1, 1-2, 2-3; P(0) about 20 % on DL and ID bodies) |
| Dominant theme | one of the regime's themes (for DL: impact, mare, scarp, ray or old-relic) | which feature family leads; anti-correlations follow from it (§6.2: strong maria with few scarps) |
| Contrast | low, normal, high albedo contrast | palette spread, ray and mare strength, how much provinces differ in colour |
| Relief character | sharp, rounded, blocky, volcanic (SF-188) | base recipe parameters and mountain profiles |
| Palette family | from composition (SF-133), with a minority off-axis draw; hue on airless rock stays within the measured range of real airless surfaces | colour units, ground families |
| Mare fraction (DL, SL) | bimodal: none (about 40 %), 5-20 % (40 %), a 30-60 % "mare world" (20 %) | maria and their colour units (SF-44) |

**Per-body budgets.** Every body gets:
- **one dominant theme** and 0-3 signatures (§8.3), with signature size from a power law so truly huge heroes are rare;
- **at most about 12 active optional features** (busy bodies), about 6 (moderate) or 3 (quiet), counted after
  eligibility; features beyond the budget are dropped by a fixed rule (lowest weight × rarity first, ties by ID);
- **at most four generators active at one point:** the base recipe, the province blend, at most two landform terms, and
  craters. A worst-case cost walk through overlapping caps tests it, as slopes are tested today;
- **at most a few hundred placed instances** across all CAP kinds; kinds with more than about 8 instances use a PTS
  lattice or a bucket grid (§4.0);
- **anti-correlated pairs** (§6.2), so no two "common" features co-occur on more than 70 % of the bodies eligible for
  both. A scorecard row checks it, together with the spread of feature families visible from orbit per body
  (10th-90th percentile about 1-6, not everyone at 5).

**The candidate cube map** (*design*). A small per-body cube map built in the `TerrainField` constructor from the spec
(so it stays a function of the spec):
- **Content:** per texel, the indices of the 2-4 seeds (provinces, age units, plates) whose regions can reach that texel
  within the blend band, plus optional low-frequency values (a stored warp, climate coefficients).
- **Lookup:** a vertex reads the lists of its four nearest texels and computes exact distances to their union (at most
  about 8 seeds), so the result is exact, not interpolated: the map only narrows the search.
- **Exactness rule:** a seed goes on a texel's list when its distance can come within the band of the nearest seed
  anywhere in the texel, using the texel's angular radius as a bound. A unit test compares cube-map lookups with a
  brute-force search over 100,000 directions per golden body.
- **Size and cost:** 6 × 32² texels × 4 bytes is about 24 kB per body; building it costs about 6,000 × 40 distance tests
  (under 1 ms under Mono [estimate]). Built in fixed texel order with ties broken by index, so it is deterministic.

**Combination rules:**
1. **Masks multiply.** A feature's amplitude = intensity × region mask × eligibility. For example, mountains appear
   only on continental crust near convergent boundaries.
2. **Fractions threshold.** A smoothstep on a low-frequency field sets the share of the surface a family covers.
3. **Splines remap** meaningful fields into plateaus, shelves, escarpments and abyssal plains (SF-01, SF-27).
4. **Blends are partitions of unity** over every region inside the band (SF-04), never only the two nearest.
5. **Correlate parameters:** state, then regime, then intensities (§3). Each intensity = f(regime, state) plus a bounded
   random term.
6. **Keep downstream choices free.** No downstream choice (palette family, ground set, rock set, cloud form, signature)
   may be decided by the regime or archetype alone: NMI(regime or archetype, choice) ≤ 0.6, tested (§8.7). Today the
   style decides textures, rocks and palette with NMI 0.91-1.00.
7. **Skewed and bimodal draws** for character dials. Many independent uniform draws make most planets "medium in
   everything" [procgen §4.6].

### 8.3 Signature features

Most solid bodies get 1-3 "hero" features (by busyness; about 20 % of quiet DL and ID bodies get none, as Callisto has
none) from a rarity-weighted table filtered by §6. Each is big enough to read from orbit (at least 5-10 % of the
radius), sized from a power law, and placed where it can be seen. This is the lever for perceptual
uniqueness: players remember "the one with the huge canyon".

| Regime or archetype | Signature candidates |
|---|---|
| DL rock | multi-ring basin (SF-55), hemispheric maria (SF-44), giant scarp (SF-21), equatorial ridge (SF-24), antipode terrain (SF-62), cold-trap ice (SF-98), bright ray system (SF-189), dark-halo crater field (SF-190), giant crater (SF-191), hemisphere-scale depression (SF-192) |
| SL | volcanic rise with giant shields (SF-36), global chasma (SF-17), dichotomy (SF-29), polar layered deposits (SF-87), outflow channels (SF-75), pedestal-crater plains (SF-193) |
| ML | fold belt with plateau (SF-10, SF-13), hotspot chain (SF-37), island arcs (SF-12), continent layout (SF-187), atolls (SF-197) |
| EP/SQ | tessera highland (SF-22), giant corona (SF-45), pancake-dome cluster (SF-46), canali (SF-42) |
| HP | Loki-type lava lake (SF-41), Pele-type plume ring (SF-48), block-mountain range (SF-23) |
| IA | tiger stripes (SF-105, IA-tidal), chaos region (SF-102), cycloid field (SF-99), cryovolcanic dome field (SF-106) |
| ID | Valhalla-type basin (SF-55), grooved lanes (SF-104), racetrack corona (SF-109), two-tone hemispheres (SF-136), giant crater (SF-191), salt faculae (SF-194, icy-rock) |
| Cold volatiles | N2 convection basin (SF-95), penitente field (SF-96), Triton fans (SF-161), CO2 spiders and fans (SF-195) |
| With air | star-dune sea (SF-63), yardang field (SF-65), labyrinth (SF-111), polar seas (SF-78), salt flats (SF-112), rain-shadow desert (SF-185) |
| Covered bodies (surface hidden) | polar vortex and collar (SF-201), locked-world chevron and gyres (SF-202), lee-wave trains over hidden relief (SF-185), detached haze layer (SF-124), banding from the Rhines scale (SF-120), cell size and form (SF-184), seasonal dust storms (SF-126) |

**Within-system distinctness** (*design*):
- A **system pass** inside the state layer (§3.1 rule 2) picks signatures without replacement among siblings of the same
  regime, so two moons of one giant never share their hero feature.
- It reads **generated data only**: `StarSystemData`, every planet and every moon in fixed id order, including bodies
  the mapper later drops. It never reads `KspMapper.Map`'s mapped lists, which depend on `PoolLimits` (`MapWorker` maps
  with `PoolLimits.Default`, loads with `PoolLayout.Limits`); otherwise a body's terrain would change with the pool.
- **No repeated look inside a system.** When two siblings would still share an L3-v5 look (two quiet bodies without a
  signature, for example), the later one by id redraws its palette family or busyness on a sub-stream, up to four
  times, and then takes a forced signature. A test over the sector sample asserts zero repeats.
- The result is written into each body's `SurfaceSpec` like every other derived value. The pass couples siblings, so it
  is frozen with the surface version that introduced it.

**The dead-lid variety plan.** Dead lids are 40-60 % of solid bodies and today's grey ball is 31.8 %. They get variety
from what real dead bodies differ in, not from colour dice:
- **albedo pattern:** a bimodal mare share (none, 5-20 %, or a 30-60 % mare world), highland-mare contrast, ray systems
  (SF-189), dark haloes (SF-190), space weathering degree (SF-134);
- **shape at the largest scale:** giant basins and hemisphere-scale depressions (SF-55, SF-192), a dichotomy, a giant
  crater on small moons (SF-191);
- **crater population:** age units, saturation and gravity-scaled morphology (SF-53, SF-54, SF-61), and catenae on
  giants' moons (SF-57);
- **composition:** iron-rich dark, anorthositic bright, carbonaceous dark, sulfur-free palettes (SF-133), with a
  minority off-axis draw;
- **tectonics of a cooling body:** lobate scarps, wrinkle ridges, basin-ring massifs (SF-20, SF-21, SF-188).

Targets (§8.6) are about shape and albedo pattern, not hue: the DL class at 100 or more collision-effective looks, and
airless cratered bodies with no feature visible from orbit under 10 %. Hue stays within the range of real airless
surfaces, so no rainbow moons.

**Covered bodies.** 21.4 % of bodies hide their surface under a deck or haze. Their look is the deck, so their variety
comes from the atmospheric signatures above plus cloud colour by species, form classes and cell size (SF-118,
SF-183, SF-184). Target: covered bodies at 50 or more collision-effective looks.

### 8.4 Rarity ledger and anomalies

- **Tiers** (§4.0) apply to eligible bodies. What a player meets is the **absolute** share of all solid bodies, which can
  be far smaller: a "rare" feature on a class that is itself 0.1 % of bodies is 1 in 20,000 or fewer.
- **The rarity ledger** is generated in wave 0 from the 1 M-body sample and regenerated per wave. One row per SF:
  eligibility (share of solid bodies meeting the needs), conditional tier, absolute share, expected count in a 300-body
  career, and expected count among the 100 systems nearest the start. Tune to a ladder a career can feel: dozens of
  uncommon features, about 5 rare, 1-2 very rare, anomalies only by searching. Rows with an absolute share under 1 in 1,000,000 are flagged: a player will
  practically never meet them unless the discovery layer points to them, so either raise the rate or list them as
  anomalies on purpose. Example rows [estimate]:

| SF | Eligible share | Tier | Absolute share | Per 300-body career |
|---|---|---|---|---|
| SF-55 multi-ring basin | about 50 % (old surfaces) | uncommon to common by size | about 5-15 % | about 15-45 |
| SF-105 tiger stripes | about 1 % (IA-tidal) | common | about 0.4 % | about 1 |
| SF-41 Loki-type lava lake | about 2 % (HP) | uncommon | about 0.2 % | under 1 |
| SF-176 low ground cover (L4) | per-system target | — | about 1 in 25,000 [design] | about 0.01 |
| SF-198 giant-impact aftermath | about 100 % | anomaly | 1 in 50,000 [design] | about 0.006 |

- **Streams.** Each tier and each new system draws on its own tagged, append-only hash stream, so adding a tier never
  reshuffles the others.
- **System themes** (PS-28) correlate bodies in one system: carbon-rich, iron-rich, young (under 1 Gyr: hot, active,
  few craters), old halo (8-12 Gyr: dead, saturated, weathered). The tidal-heat gradient across a giant's moons
  (§5.5) is a free theme.
- **Star type** now reaches the surface through insolation, sky colour, pigments, activity and tides. Today the
  measured dependence on star type is flat [audit].

**Anomaly table** (*design*). Anomalies are deliberately rare, striking bodies. Most are parameter extremes of existing
entries rather than new code. Their combined share is about 0.02-0.1 % of solid bodies (1 in 1,000-5,000), so a long
career meets a few. A survey-science readout or a galaxy-map filter (SF-182) reveals a body's signatures and anomalies
once it has been scanned (owner decision, §9). Rates per system use 3.37 solid bodies per system.

| Anomaly | Built from | Needs | Rate among solid bodies [design] | Per 100,000 systems |
|---|---|---|---|---|
| Giant-impact aftermath | SF-198 | any | 1 in 50,000 | about 7 |
| Ring-debris impact belt | SF-199 | rings or a ring-capable parent | 1 in 100,000 | about 3 |
| Freshly resurfaced world | SF-200 | EP | 1 in 20,000 | about 17 |
| Currently erupting supervolcano | SF-49 and SF-52 at the top of the size range, always active | SL or HP | 1 in 50,000 | about 7 |
| Planet-girdling canyon | SF-17 around more than half the circumference | SL or ID with past heat | 1 in 30,000 | about 11 |
| Hemisphere-wide lava lake | SF-41 at 20-40 % of the surface | HP | 1 in 30,000 | about 11 |
| One global chaos | SF-102 over more than half the body | IA-tidal | 1 in 30,000 | about 11 |
| Shattered patchwork moon | SF-109 plus SF-04 at maximum contrast (Miranda turned up) | small icy moon | 1 in 20,000 | about 17 |
| Lone giant volcano | SF-35 at the h_max(g) cap, one per body | SL or HP, low g | 1 in 20,000 | about 17 |
| Waterworld with one small continent | SF-187 extreme on SF-145 | ocean world | 1 in 10,000 | about 34 |
| Equatorial ridge on a non-Iapetus body | SF-24 at full height | DL, past fast spin | 1 in 20,000 | about 17 |
| Hemisphere-scale depression of a second colour | SF-192 at maximum contrast | DL or ID | 1 in 20,000 | about 17 |

### 8.5 How many distinct looks to expect

**Look keys.** The audit's L3 look (kind, style, ocean, caps, cloud kind, glow, mountains, crater regime, 9 large-feature
flags) is frozen as **L3-v4** and computed the same way on every later version, so old dimensions cannot quietly
narrow. **L3-v5** is defined and frozen in wave 0, before any feature code merges. It is L3-v4 (the style stays) plus
regime, age class, the sorted signature set, province-count class, liquid kind, cloud species and form class, palette
family and continent-layout class. Every new flag is read from the stored spec and counted only when the feature passes
a visibility threshold seen from orbit (its share of the disc, or its contrast in the rendered globe). Version 4 is
re-baselined under L3-v5 before any target is set; its new flags are empty, so it equals L3-v4 there. A later key
(L3-v6) may add dimensions, but L3-v5 is still reported, so targets are never met by redefining the key.

**Entropy view.** L3-v4 has 9.71 bits of entropy today: 836 effective looks. An estimate of what the catalog adds at the
same level of detail [estimate]:

| Added choice | Bits, roughly | Note |
|---|---|---|
| Regime given kind (replacing much of the style draw) | +1.5 | DL, SL, ML, EP/SQ, HP, IA, ID shares from §3.3 |
| Age class and crater regime | +1 | young, mid, old, saturated per main unit |
| Signature features (1-3 from about 10-15 eligible) | +3 | rarity-weighted |
| Province mix (2-4 dominant types of 4-8 allowed) | +2 to +3 | |
| Liquid type and coverage class | +0.5 | most bodies have none |
| Cloud species, form, haze, sky class | +1 | about half the bodies have air |
| Composition units and palette family | +1.5 | strictly an L5 item |

The raw sum is about +10 bits. The choices are correlated (the regime decides much), so expect half to two thirds of
it: L3-v5 at about 14-17 bits.

**Collision view: what a player meets.** The expected number of same-look pairs among n bodies is C(n, 2) × Σp², and
the collision-effective number of looks is 1 / Σp². Entropy overstates what a player meets, because frequent looks
dominate collisions:
- today: 292 collision-effective looks (against 836 by entropy), so about **1,710 same-L3 pairs among 1,000 random
  bodies**;
- target: at most **50 pairs** among 1,000, which needs about 10,000 collision-effective L3-v5 looks (a Rényi-2
  entropy of at least 13.3 bits, consistent with the 14-17-bit estimate above).

**Estimators and sample size.** Plug-in entropy is biased low once looks approach a tenth of the sample, and 67,454
bodies cannot resolve 30,000 looks. The audit reports Miller-Madow and Chao-Shen corrected entropy, uses the unbiased
collision estimator Σ c(c − 1) / (n(n − 1)), and runs the final numbers on **1 M bodies** (about 15 × today's sample,
about 6-7 minutes on 32 threads [estimate]).

Continuous parameters (palette, relief, sizes and placement) then make even same-L3 bodies differ, which the L5 and
nearest-neighbour metrics measure. Galaxy-wide uniqueness is not the goal: with 289 billion bodies even an anomaly
tier repeats millions of times. The goal is that a career of a few hundred bodies [GK guess] rarely repeats a look,
and never repeats one inside a system.

### 8.6 Scorecard

Baseline from the audit (version 4, 67,454 bodies); targets for the build (*design*). Measured on 1 M bodies at the end
of each wave; the reduced regression sample (§8.7) checks the floors on every merge.

| Metric | v4 baseline | Target |
|---|---|---|
| Same-look pairs among 1,000 random bodies | 1,710 (L3-v4) | ≤ 50 (L3-v5) |
| Collision-effective looks | 292 (L3-v4) | ≥ 10,000 (L3-v5); L3-v4 no lower than 292 |
| Systems with two bodies sharing a look | 7.0 % of systems (8.8 % of systems with two or more bodies; L3-v4) | 0 (L3-v5), by the system pass, tested |
| Collision-effective looks inside each class holding ≥ 2 % of bodies | Moon/Classic 16.5, IcyMoon/TigerStripes 13.0, Moon/Sulfur 12.4 (the smallest), Moon/DarkRubble 17.8, IcyMoon/Classic 26.6, Rocky/Classic 68.2 | ≥ 100 each (classes as kind × regime from v5; kind × style reported too) |
| Weighted mean H(L3 given class) | 6.06 bits | ≥ 10 bits (Miller-Madow, 1 M bodies) |
| Collision-effective looks inside each (kind, regime, 50 K band) cell holding ≥ 0.5 % of bodies | smallest 21.3 (Moon/DL/450K), median 73.6; 8 of 34 cells under 30 (W8: state projected on v4 surfaces, 1 M bodies) | ≥ 30, met by history draws (PS-10, PS-11), not by more dice |
| Sibling nearest-neighbour distance on the descriptor | standardised descriptor distance between siblings p10 2.58, median 3.63, p90 4.84 (219,011 pairs); random pairs median 3.78; nearest neighbour median 1.01 (W1, audit). The just-noticeable difference is not set yet | above the owner's just-noticeable difference for ≥ 99 % of sibling pairs |
| Dead-lid bodies; covered bodies (collision-effective looks) | DL 68.1; covered 371 (L3-v4 key) / 537 (projected air looks) (W8, 1 M bodies) | ≥ 100; ≥ 50 |
| Any single cloud or haze look | 10.4 % (cold-N2 low clouds, A4; projected, W8, 1 M bodies); the v4 orange haze ball is 11.9 % | ≤ 3 % of bodies |
| L3 entropy-effective looks (Miller-Madow or Chao-Shen) / distinct seen / Chao1 | 836 (9.75 bits MM) / 4,084 / 5,488 | ≥ 30,000 effective (L3-v5, 1 M bodies) |
| Top look share; top 20 share | 1.95 %; 19.9 % | < 0.25 %; < 3 % |
| Looks covering 50 % / 90 % of bodies (only at 1 M bodies or more) | 129 / 1,262 | ≥ 3,000 / ≥ 30,000 |
| L1 classes (kind × style, later kind × regime); H | 18; 3.65 bits | ≥ 40; ≥ 5 bits |
| L5 effective looks; top L5 share (only at 1 M bodies or more: 20 × is beyond what 67,454 bodies can resolve) | 4,423; 0.50 % | ≥ 20 ×; < 0.05 % |
| Joint H of core choices | 11.42 bits | ≥ 16 bits |
| NMI(regime or archetype, each downstream choice) | 0.91-1.00 (style → textures, rocks, palette) | ≤ 0.6 |
| Share of the top 7 / top 20 descriptor clusters (k-means, k = 64, standardised descriptors, fixed seeding); replaces the fixed seven-archetype list as the headline | 18.3 % / 45.7 % over all blocks (audit; reduced 19.7 % / 46.5 %), blind to the grey ball (31.8 %); over the blocks seen from orbit 31.8 % / 58.6 %, the largest of 8 orbit-only clusters 24.8 % (W1). The owner picks the headline | < 25 % / < 45 % |
| Bodies with a descriptor twin at the owner's just-noticeable difference | needs the threshold; nearest-neighbour descriptor distance p10 0.71, median 1.01, p90 1.39 (2,000 bodies, audit; W1) | < 20 % |
| Feature families visible from orbit per body, 10th-90th percentile | about 0-2 | about 1-6 |
| "Common" features co-occurring on the bodies eligible for both | to measure | ≤ 70 % for every pair |
| Occupied 5 × 5 × 5 CIELAB cells, seen from orbit | 370 | ≥ 2,000 |
| Moon/Classic within-class a* / b* spread (sd) | 0.8 / 2.3 | reported only: hue on airless rock stays within the range of real airless surfaces |
| DL albedo-pattern spread (sd of disc albedo contrast; low-degree albedo power) | bare-lightness sd: mean 0.0773 (median 0.0609, sd 0.0473); degree 1-4 albedo share: mean 0.367 (median 0.330, sd 0.219); degree 1-4 albedo power: mean 0.102 (median 0.0075, sd 0.211) (W8, 22,584 DL bodies of the audit prefix) | ≥ 3 × v4 |
| Share in the audit's seven archetypes (continuity row); any named-analogue archetype | 84.3 %; 31.8 % | < 40 %; ≤ 10 % |
| Airless cratered body with no feature visible from orbit (the grey ball 31.8 % is the v4 proxy) | 31.8 % | < 10 % |
| Surface hidden by haze or deck | 21.4 % | < 10 %, and decks that vary |
| Visible liquid surfaces (ocean or painted) | 0.3 % | ≥ 3 %, where physics allows |
| Cloud kinds; what varies inside a kind | 5; coverage only | ≥ 12 species and regimes; colour, height, banding, cells |
| Ground family sets | 23 | ≥ 100 |
| Distinct rare-or-rarer features met in 300 random bodies (mean), per the rarity ledger | about 0 | ≥ 5 rare, 1-2 very rare |
| Bodies with a consistency flag | 15.5 % | < 0.5 %; 0 violations of F1-F30 |
| Kind recovered by 1-NN from looks | 93.7 % | ≥ 90 % (kinds stay readable) |
| Near-twins within 1 unit (vector A; continuity row) | 99.6 % | < 80 % |
| `TerrainField.Sample` cost, Mono, golden bodies | 2.10-2.25 µs mean, 2.9-3.7 µs p99 (pinned, to re-baseline in wave 0) | at most +0.25 µs mean and +0.6 µs p99 over v4 in the same interleaved A/B run, all waves together |
| Inside the busiest cap (cost walk) | 5.3-5.7 µs (mesa field, in game) | no new worst case above 6 µs |
| PQS quad time | 1.4-2.3 ms | no worse |
| `TerrainField` constructor (main thread on some paths) | 35.4 µs mean, 135.5 µs p99, 145.2 µs max under Mono (W2, `tests/variety/cost-v4.txt`) | ≤ 1 ms per body under Mono; heavier builds go to a worker |
| Per-body map builds (hydrology) | none | ≤ 60 ms per body on a worker, never on the main thread |
| Vendi score per kind (new descriptors) | cosine: Rocky 14.8, Moon 15.3, IcyMoon 17.1, Ice 12.7, Lava 4.2, Ocean 1.8 (W8, audit) | ≥ 5 × |

### 8.7 Measuring it

- **The audit as a regression test.**
  - The variety audit (`test-output/surface-features-2026-12-09/variety-audit/`, our own code) re-runs in about 25 s
    on 32 threads with the same seeds and sampling. Re-run command: `notes-variety-audit.md`, "How to re-run".
  - Wave 0 moves it into the repo as `tools/research/VarietyAudit`, adds the frozen L3-v4 and L3-v5 keys, the
    collision metrics and the per-class and per-system rows (from `variety-audit/scripts/collisions.py`), and writes a
    scorecard text file per `SurfaceGenerator.Version`.
  - A **reduced regression** (a few thousand bodies, under a minute) runs on every merge and fails when a floor is
    missed; the **full run** (1 M bodies) runs at the end of each wave.
- **New descriptors per body** (deterministic Core code, no machine learning):
  - a 16-bin hypsometric histogram and a slope histogram;
  - spherical-harmonic power per degree up to l ≈ 32 from about 10,000 Fibonacci samples (rotation-invariant);
  - OKLab mean, spread and 3-5 dominant colours, seen from orbit and bare;
  - biome shares and their entropy;
  - feature-inventory bits, province types, ocean fraction, cloud cover, cap extent, glow.
- **Population metrics:**
  - collision-effective looks, same-look pairs per 1,000 and within-system repeats, per class and in all;
  - the Vendi score (the effective number of distinct items from the similarity matrix) per kind and per regime [G43];
  - the share of the top 7 and top 20 clusters of a deterministic k-means over the standardised descriptors (k = 64,
    seeded from a fixed stream), which catches a new dominant look (a mare-world DL, a white N2-ice ball, a Titan-like
    orange ball) even when keys differ and the fixed seven-archetype list improves;
  - NMI between the regime or archetype and every downstream choice;
  - the twin rate at a just-noticeable distance the owner sets from contact sheets;
  - expressive-range heatmaps [G40] (land fraction × fragmentation for SF-187; relief × albedo contrast for dead lids).
- **Perceptual checks:**
  - TerrainPreview contact sheets: 64 random bodies per kind, the 16 closest pairs, and one body at version N and N+1;
  - optionally LPIPS offline [G44] (code licence not checked).
- **Correctness:**
  - the F1-F30 rule checker and the Table A coverage test over a sector sample, plus the regime and archetype census
    against the §3.3 shares and the rarity ledger;
  - `GoldenCheck --validate` with 0 problems;
  - golden digests regenerated under .NET and Mono;
  - a pin test proving every older surface version still evaluates bit-identically.
- **Cost:** the terrain bench under Mono, as interleaved A/B runs of old and new builds on the same bodies (pinned to
  one core, min-of-N and median of five repeats), because run-to-run noise (±3 % mean, ±12 % p99) is as large as the
  allowances; and a worst-case cost walk through overlapping caps on the bodies with the most features.
- **The cost ledger.** Before any FIELD item merges, the ledger lists its measured µs, the work it removes to pay for
  it, and the order in which items are dropped if the ledger does not close: first the extra warp (SF-03), then a 4th
  crater scale, then derivative damping (SF-02), then province border width; never the province map itself, which
  moves into the candidate cube map instead of costing per-vertex searches.

### 8.8 Build order for the session

The plan (`docs/surface-features-plan.md`) turns this into waves of work units. In short:

| Wave | Content | Versions |
|---|---|---|
| 0 Foundation | audit in the repo with frozen keys, descriptors and collision metrics; cost re-baseline; mapper pin; `PlanetState` (PS-01 to PS-28) and the system pass; feature registry, generic spec block, composition stages and the candidate cube map; F1-F30 checker; census. No visible change | none: the golden files must not change |
| 1 Every solid body | age units and craters, provinces, base recipes, palettes, dead-lid set and its signatures, mountain sources, cold volatiles, caps by species, wind and dunes, re-gated Sulfur and TigerStripes | `SurfaceGenerator.Version` 5 |
| 2 Regimes | heat-pipe, Venus-like and episodic, stagnant lid, ice shells, archetypes that need no liquid | SV 6 |
| 3 Air | cloud regimes, cover, form and species, hazes, sky, atmospheric signatures | CV 3, AL 3, KM 6 |
| 4 Climate, plates, liquids | climate field, substellar frame (after its in-game check), plates and continents, painted liquids, liquid archetypes, ground families and props | SV 7, GV, RV |
| 5 Water cycle and life | hydrology map, rivers and lakes, glaciers, periglacial forms, karst and evaporites, life tiers | SV 8, GV, RV |
| 6 Activity | schedules, glow colour, activity cube map, plume manager, dust storms, aurora, lightning | none (cosmetic); shader bundle |
| 7 Discovery | biosignature readout, anomaly pointers, biome names | none |

Wave 1 changes almost every body (66 % are airless, and 85 % are rocky planets, moons or icy moons) and needs no new
KSP plumbing, so it comes first after the foundation. Each wave that changes terrain is exactly one
`SurfaceGenerator.Version` bump, so four versions (5-8) join the four that must stay alive forever.

---

## 9. Risks and unknowns

| Risk | Why it matters | Mitigation |
|---|---|---|
| Per-vertex budget | The field costs 2.1-2.25 µs mean (Mono, re-run) and quads are 3-5 × over target already; every FIELD term hits every body and every time-warp rebuild; run-to-run noise (±3 % mean, ±12 % p99) is as large as a percentage gate | Gate by caps and masks; replace before adding; cheap substitutes (shared noise values, lattice searches, the candidate cube map); µs allowances per wave in interleaved A/B runs; worst-case cost walks; Mono benches |
| Main-thread construction | `Generate` and the `TerrainField` constructor run on the main thread on some paths (`LoadNow`, `TerrainPrep`) | ≤ 1 ms per constructor; heavy maps on workers only; `MapWorker` and `--validate` timings per wave |
| Version growth | Every `SurfaceGenerator.Version` must evaluate bit-identically forever for pinned saves; code and tests grow | One bump per wave that changes terrain (5-8); version gates in the `LandformsAt` style; each feature declares the version it starts at; golden digest per version |
| Unpinned mapper | Parked systems regenerate with the current mapper, so a mapper change to `Generate`'s inputs or slot assignment moves ground under parked vessels | Store `mapperVersion` with parked systems before the first mapper change (wave 0), or forbid such changes; a pool-limits and next-mapper test over the golden systems |
| Sibling coupling | The system pass makes one body's look depend on its siblings | Read generated data in fixed id order, never mapped lists; freeze the pass with its surface version |
| Only two ocean slots per pool group, Laythe's material | Other liquids are painted: no buoyancy, no splashes; players may expect to float | Flat, glossy, clearly named "seas"; a later pool change for more ocean slots is an owner decision |
| Ocean colour near the surface | Laythe's stock ocean material may not take a per-body tint | UNVERIFIED; check in game before promising SF-34 up close |
| No axial tilt in KSP | Seasons can only be painted or tinted | Static fringes first; time-varying tints only through the shader option (§7.5) |
| Which longitude faces the star | Every substellar feature depends on it, and `initialRotation` is never set by the reskinner | Set `initialRotation` from the stored orbit, then an in-game check before SF-07 ships (UNVERIFIED) |
| Shader slots and channels | 4 family slots and 4 material channels are used; UV4 and colour alpha are taken | Choose slots by geology instead of adding; activity through a per-body cube map that needs no vertex channel (§7.5) |
| Biomes feed science subject IDs | New or renamed biomes change science on new bodies; `BiomeMask` is an `int` with about 14 categories left | Append categories only; widen the mask to `long` at the first bump that adds categories, or reuse categories with names per kind; pins protect existing saves |
| Eccentricity and heat-pipe shares | Undamped e made 51.7 % of bodies heat-pipe candidates | Damped e in the state layer (§3.3); calibrate on the wave-0 census before any look work |
| Taste thresholds and [GK] numbers | Regime shares, rarities and thresholds are proposals | Keep them as named constants with comments; tune on sheets; check [GK] values against sources in the session |
| Hydrology map | 10-60 ms per body per materialize, memory, and the galaxy map's `MapWorker` | Wave 5 only; build on the worker; cap the resolution; let globes skip rivers if needed |
| Determinism of maps and new math | Float sums in varying order, or `Math.Pow`, break .NET/Mono parity | `DetMath` only; fixed cell and texel order; ties by index; goldens on both runtimes |
| Registry order | A registry filled by reflection could change order between runtimes | Sort by declared layer and SF number, never by discovery order; a manifest test |
| Save size | Derived values in each body's `SurfaceSpec` in saved systems | Store only what terrain and looks read (about a dozen values and small arrays); absent means "none" |
| Sky colour is stored and digested | Changing it needs `AtmosphereLook.Rules` 3 with an `Upgrade` path and a `KspMapper.Version` bump; `Upgrade` cannot see the state | Do it once, in wave 3; regenerate skies from the system, or keep old skies on old saves |
| Cold decks reinterpreted | 6.2 % of bodies lose their Venus-style deck look; a taste change, not only a fix | Show the owner sheets before and after; decks become methane, haze or clear skies by rule |
| Ocean kind past the runaway limit | The stored sea stays for KSP physics, although it should be steam | Hot-wet overcast look; documented as a known compromise |
| Life rarity | Per-system targets do not add up against the oxygen supply and are hard to reach under clouds | The wave-0 census re-derives L3-L5; owner sign-off on targets against the host-mass split |
| Super-Earths, rogue planets, giants | Need mapper or new object layers; giants are unmeasured | Owner decisions (SF-165, SF-166); giants out of scope (SF-132 optional) |
| Licences | MPL erosion filter; LGPL PlaTec and libnoise; unlicensed Parallax; all-rights-reserved Looks-Volumetric files | Reimplement from descriptions; never copy; never read Parallax; never copy Looks-Volumetric |
| EVE and Scatterer | Double star tinting; runtime updates of EVE layers unknown | Apply the λ⁻⁴ star weighting once; test runtime changes before relying on them |
| Particles under real scale | Floating origin and the moving root may disturb particle systems near the camera; emitters tied to PQS quads never show from altitude | UNVERIFIED; a plume manager with about 8 emitters; test in the moving-root build |
| Mesh resolution | 70-165 m vertex spacing by slot and radius, 400 m octave cut, 300 m minimum crater radius (a 200 m crater left the collider 27 m off) | Minimum widths by radius and slot; small features in the ground map |
| Relief limits | Span under 0.6 × atmosphere depth and the SOI span | Relief model, h_max(g) and the slope cap (§4.0), and the existing clamps |
| Noise soup and clutter | Many generators averaging into sameness, or busy bodies reading as clutter | One owner per band, province ownership, per-body budgets and a dominant theme (§8.2); Vendi, clustering and sheets |
| Measurement validity | The audit's look keys and look-alike weights are our own choices, and a key can be redefined to meet a target | Frozen L3-v4 and L3-v5 keys; collision metrics; numbers relative to v4; Vendi, clustering and perceptual checks |

**Owner decisions needed before or during the session** (the plan's owner questions carry recommendations):
1. Life targets (1 in 500 to 1 in 25,000 systems per tier) against the oxygen split by host mass, and which takes
   priority when they conflict.
2. A look-only greenhouse temperature for thick dry air (the Venus look), or the insolation gate only (§3.4).
3. Time compression for geological episodes (§7.1), and whether plumes are visible from orbit.
4. Super-Earths (SF-165) and rogue planets (SF-166): in or out.
5. Visual seasons (SF-84, SF-179, SF-195): in scope or not.
6. Painted, non-buoyant liquids, or a pool change for more ocean slots.
7. Re-reading cold decks (§3.4) and re-gating the Sulfur and Nitrogen styles. These change new games' looks; pinned saves
   are unaffected.
8. Regime shares, rarity tiers, the anomaly rate and taste thresholds (§3.3, §4, §8.4), and whether anomalies are pointed
   out to the player.
9. Four `SurfaceGenerator.Version` bumps as proposed (one per terrain wave), or a different grouping.
10. The particle budget, and the scope of the biosignature UI.

---

## 10. Sources

Web sources were found and read by the research notes on 2026-12-09. Abstracts or summaries were read; full texts
were not checked unless a note says so. Numbers marked [GK] in the text were not checked against these sources. Tags
below match the tags in the text. Each list is copied from the notes file named in its heading, keeping that file's
order.

**Repository** (read at 68ad8d6, nothing changed):
- `CLAUDE.md`
- `docs/determinism.md` (streams, versions, pins)
- `docs/looks-plan.md`
- `docs/texture-plan.md`
- `docs/research/10-astro-generation.md`
- `docs/research/17-p3-pool-size.md`
- `docs/research/24-ground-detail.md`
- `docs/research/26-huge-ut.md`
- `docs/research/29-full-scale-galaxy.md`
- Code:
  - Core `Surface/` (`SurfaceGenerator`, `SurfaceSpec`, `SurfaceStyle`, `SurfaceLandforms`, `TerrainField`,
    `TerrainLandforms`, `GroundMaterial`, `GroundLook`, `CloudLook`, `AtmosphereLook`, `ScatterRules`, `Rocks`)
  - `Noise/CraterField.cs`
  - `Systems/` (`Records`, `SystemGenerator`, `Enums`)
  - `Astro/StellarModel.cs`
  - `Ksp/` (`KspMapper`, `KspValidator`, `ScaleProfile`, `TemperatureOffsets`)
  - plugin `Pool/` (`PGGlowMod`, `BodyReskinner`, `PGTerrainMod`)
  - plugin `Persistence/` (`BodySpecCodec`, `SurfacePins`)

**Investigation notes** (`test-output/surface-features-2026-12-09/`, outside git):
- `notes-code-terrain.md`
- `notes-code-planet-model.md`, with `census-planet-model/`
- `notes-variety-audit.md`, with `variety-audit/` (`bodies.csv`, `analysis.txt`, sheets, scripts)
- `notes-tectonics-volcanism.md`
- `notes-surface-processes.md`
- `notes-atmosphere-clouds-fluids.md`
- `notes-exotic-and-life.md`
- `notes-procgen-techniques.md`

**Not read, by rule:** Parallax code and configs, and the owner's Looks-Volumetric files. No GPL or LGPL code was
read for reuse. The MPL erosion filter [G26] and the procedural papers are cited for ideas only.

**T: tectonics and volcanism** (from `notes-tectonics-volcanism.md`)

- [T1] Lyu et al. 2025, tectonic lid regimes (six regimes incl. episodic-squishy), Nature Communications: https://www.ncbi.nlm.nih.gov/pmc/articles/PMC12644805/
- [T2] Lourenço et al. 2020, plutonic-squishy lid, G3: https://research-collection.ethz.ch/handle/20.500.11850/413436
- [T3] Moore and Webb 2013, Heat-pipe Earth, Nature: https://mantleplumes.awh.durham.ac.uk/WebDocuments/Moore2013.pdf ; summary https://phys.org/news/2013-09-duo-early-earth-heat-pipe-channels.html
- [T4] Weller and Lenardic 2018, bi-stability and non-uniqueness of tectonic states, Geoscience Frontiers: https://doaj.org/article/c146313d59084568902b1c494f3bb0c2 ; Weller and Lenardic 2012 hysteresis: https://ui.adsabs.harvard.edu/abs/2012GeoRL..3910202W
- [T5] Foley, Bercovici and Landuyt 2012, plate tectonics on super-Earths with damage: https://www.arxiv.org/pdf/1204.3539
- [T6] Lenardic, Jellinek and Moresi 2008, climate-induced transition in tectonic style: https://researchportalplus.anu.edu.au/en/publications/a-climate-induced-transition-in-the-tectonic-style-of-a-terrestri/
- [T7] Valencia et al. 2007: https://ar5iv.arxiv.org/html/0710.0699 ; Korenaga 2010: https://iopscience.iop.org/2041-8205/725/1/L43 ; Valencia and O'Connell 2011: https://ui.adsabs.harvard.edu/abs/2011E&PSL.310..252V
- [T8] Noack and Breuer 2014 (and Stamenković and Breuer 2014): https://elib.dlr.de/89121
- [T9] Kite, Manga and Gaidos 2009, volcanism on massive Earth-like planets: https://arxiv.org/abs/0809.2305
- [T10] Barnes et al. 2009, tidal limits to habitability (Io about 2 W/m2): https://ar5iv.labs.arxiv.org/html/0906.1785
- [T11] Tidal heating formula: https://en.wikipedia.org/wiki/Tidal_heating ; Peale, Cassen and Reynolds 1979: https://ntrs.nasa.gov/citations/19790041081
- [T12] Hypsometry: https://en.wikipedia.org/wiki/Hypsometry ; https://www.britannica.com/science/hypsometric-curve ; Venus topography (Stoddard and Jurdy): https://www.earth.northwestern.edu/people/donna/venustopo11.pdf ; Mars hypsometry (Aharonson et al.): https://tharsis.gsfc.nasa.gov/aharonson_ip.pdf
- [T13] Campbell and Taylor 1983, "No water, no granites - no oceans, no continents": https://earthref.org/ERR/186664
- [T14] Cowan and Abbot 2014, super-Earths need not be waterworlds: https://arxiv.org/abs/1401.0720
- [T15] Simpson 2017, Bayesian evidence for the prevalence of waterworlds: https://arxiv.org/abs/1607.03095
- [T16] Mountain height limit h g ~ S/rho: https://arxiv.org/pdf/1511.04297 ; https://openstax.org/books/astronomy-2e/pages/14-5-planetary-evolution
- [T17] Schenk et al. 2001, mountains of Io: https://experts.arizona.edu/en/publications/the-mountains-of-io-global-and-geological-perspectives-from-voyag-2/
- [T18] Radebaugh et al. 2001, paterae on Io: https://pirlwww.lpl.arizona.edu/~jani/radebaugh-pateraeio-jgr01.pdf
- [T19] Loki Patera: Rathbun and Spencer 2006 https://arxiv.org/abs/astro-ph/0605240 ; de Kleer et al. 2017 https://authors.library.caltech.edu/94919
- [T20] de Kleer et al. 2019, Io time-domain observations: https://ui.adsabs.harvard.edu/abs/2019AJ....158...29D/abstract ; 2016: https://authors.library.caltech.edu/94921
- [T21] Pele plume: https://www.jpl.nasa.gov/news/two-spacecraft-watch-a-towering-inferno-on-io/ ; https://en.wikipedia.org/wiki/Pele_(volcano)
- [T22] Hedman et al. 2013, Enceladus plume vs orbital phase: https://mmhedman.github.io/papers_published/Encplumevar_Nature_2013.pdf
- [T23] Porco et al. 2014, 101 geysers: https://www.jpl.nasa.gov/news/cassini-spacecraft-reveals-101-geysers-and-more-on-icy-saturn-moon ; heat revision (Kite and Rubin 2016): https://pmc.ncbi.nlm.nih.gov/articles/PMC4839467
- [T24] Triton plumes: Soderblom et al. 1990 https://pubs.usgs.gov/publication/70015940 ; Hansen et al. 1990 https://pubs.usgs.gov/publication/70015765 (streak lengths 4 to over 100 km came from a secondary citation in a search summary; check against Hansen et al.)
- [T25] Old Faithful: https://www.nps.gov/features/yell/ofvec/exhibits/eruption/prediction/predict8.htm ; https://www.geosociety.org/gsatoday/archive/23/6/article/i1052-5173-23-6-4.htm ; https://www.nps.gov/yell/learn/nature/geyseractivity.htm
- [T26] Stromboli: https://rischi.protezionecivile.gov.it/en/volcanic/volcanoes-italy/stromboli ; Erta Ale and Nyiragongo (GVP): https://volcano.si.edu/volcano.cfm?vn=221080 ; https://geo.mtu.edu/volcanoes/boris/mirror/mirrored_html/eruptions_1995R2.html
- [T27] Global Volcanism Program, how many active volcanoes: https://volcano.si.edu/faq/Active_Volcano_Eruption_Stats.cfm
- [T28] Venus coronae: https://www.earth.northwestern.edu/people/donna/venus.spe430.pdf ; https://pubs.usgs.gov/imap/2613/pdf/i2613_report.pdf ; https://ntrs.nasa.gov/api/citations/20020089864/downloads/20020089864.pdf
- [T29] Ivanov and Head 1996, tessera terrain (about 8 % of Venus): https://ntrs.nasa.gov/citations/19990018741
- [T30] Hahn and Byrne 2023, 85 000 volcanoes on Venus: https://ui.adsabs.harvard.edu/abs/2023JGRE..12807753H
- [T31] Herrick and Hensley 2023, Maat Mons vent change: https://www.jpl.nasa.gov/news/nasas-magellan-data-reveals-volcanic-activity-on-venus
- [T32] Byrne et al. 2014, Mercury's contraction: https://www.nature.com/articles/ngeo2097 ; https://www.nature.com/news/mercury-shrinking-more-than-thought-1.14331
- [T33] Wrinkle ridge dimensions: Encyclopedia of Planetary Landforms entry citing Watters 1988 (exact entry not confirmed): https://link.springer.com/referenceworkentry/10.1007/978-1-4614-3134-3_572 ; Ganymede groove lanes and spacing: https://arxiv.org/pdf/1405.6708
- [T34] Blair et al. 2017, lunar lava tube stability: https://digitalcommons.usf.edu/kip_articles/5195
- [T35] Baltis Vallis: https://en.wikipedia.org/wiki/Baltis_Vallis
- [T36] Pancake domes: https://www.britannica.com/science/pancake-dome ; https://www.jpl.nasa.gov/images/pia00084-venus-eistla-region/ ; https://nssdc.gsfc.nasa.gov/imgcat/html/ency_captions/mgn_c115n009_1.html
- [T37] Bryan and Ernst 2008, LIP definition: https://mantleplumes.awh.durham.ac.uk/WebDocuments/bryan-ernst-esr.pdf
- [T38] Olympus Mons: https://pubs.usgs.gov/sim/3470/sim3470_pamphlet.pdf ; https://www.britannica.com/place/Olympus-Mons
- [T39] Valles Marineris: https://www.esa.int/Science_Exploration/Space_Science/The_Solar_System_s_grandest_canyon
- [T40] Mars scoria cones, Brož et al. 2014 and 2015: https://elib.dlr.de/91903 ; https://elib.dlr.de/100486/
- [T41] Arc volcano spacing (de Bremond d'Ars et al. 1995): https://earthref.org/ERR/40672/ ; slab depth beneath arcs: https://pubs.usgs.gov/publication/70027074
- [T42] Wright Mons: https://science.nasa.gov/photojournal/ice-volcanoes-on-pluto ; https://ui.adsabs.harvard.edu/abs/2018DPS....5050604S/abstract
- [T43] Martian dichotomy: https://www.wikipedia.org/wiki/Martian_dichotomy
- [T44] Mastin et al. 2009, eruption source parameters: https://www.pages.mtu.edu/~raman/papers/MastinetalJVGR09.pdf
- [T45] Graben width vs faulting depth is a weak relation: https://arxiv.org/abs/2010.07183
- [T46] Veeder et al., Io heat flow (over about 2.5 W/m2; total about 1e14 W): https://ntrs.nasa.gov/citations/19950059762 ; https://ui.adsabs.harvard.edu/abs/2012Icar..219..701V

**P: surface processes** (from `notes-surface-processes.md`)

- [P1] Melosh, Planetary Surface Processes, ch. 6 "Impact cratering" (CUP 2011): https://sseh.uchicago.edu/doc/Melosh_ch_6.pdf
- [P2] Schenk et al. 2021, Icarus 359, 114343: https://ui.adsabs.harvard.edu/abs/2021Icar..35914343S ; cratermaker example: https://cratermaker.readthedocs.io/en/v2026.4.1-alpha/auto_examples/03-projectiles_and_scaling/3.1-plot_transition_diameter.html
- [P3] Venus craters: https://www.britannica.com/place/Venus-planet/Impact-craters ; https://sci.esa.int/documents/33321/35974/1567255412673-ESLAB40-Proc_368079-Raitala.pdf ; https://pubs.usgs.gov/publication/70201391
- [P4] Bland et al. 2017, Ganymede crater relaxation: https://pubs.usgs.gov/publication/70190499 ; palimpsests (secondary): https://en.wikipedia.org/wiki/Palimpsest_(planetary_astronomy) ; https://photojournal.jpl.nasa.gov/catalog/PIA01659
- [P5] Wasson and Hyde 1983, Nature 304, 337: https://www.nature.com/articles/304337a0 ; Gao et al. 2015, dune phase diagrams: https://pmc.ncbi.nlm.nih.gov/articles/PMC4588573/
- [P6] Claudin and Andreotti 2006, dune scaling law: https://arxiv.org/abs/cond-mat/0603656
- [P7] Kok et al. 2012, physics of wind-blown sand and dust: https://arxiv.org/abs/1201.4353
- [P8] Telfer et al. 2018, dunes on Pluto: https://core.ac.uk/download/158138793.pdf
- [P9] Yardangs: https://repository.si.edu/server/api/core/bitstreams/46608605-c0c4-45f8-b20d-0f5e0c9d0680/content ; https://photojournal.jpl.nasa.gov/catalog/PIA03908
- [P10] Carr 1995: https://zenodo.org/records/1231366/files/article.pdf ; Hynek et al. 2010: https://ui.adsabs.harvard.edu/abs/2010JGRE..115.9008H ; Ansan et al. 2013: https://hal.archives-ouvertes.fr/hal-02305935/file/Ansan2013_JGRE20117.pdf ; https://www.usgs.gov/publications/martian-drainage-densities
- [P11] Burr et al. 2013, Titan fluvial networks: https://dspace.mit.edu/handle/1721.1/90587
- [P12] Titan dissolution and labyrinths: https://www.esa.int/Science_Exploration/Space_Science/Dissolving_Titan ; https://core.ac.uk/works/44134938 ; https://arxiv.org/abs/2602.17464
- [P13] Barnes et al. 2011, Titan evaporites: https://pubs.usgs.gov/publication/70034674 ; https://arxiv.org/abs/1408.2899
- [P14] Osterloo et al. 2008, Martian chlorides: https://themis.asu.edu/news/salt-deposits-found-martian-highlands
- [P15] Levy et al. 2010, Mars polygons: https://ui.adsabs.harvard.edu/abs/2010Icar..206..229L ; https://www.jstage.jst.go.jp/article/jgeography/125/1/125_125.63/_article ; https://hirise.lpl.arizona.edu/PSP_002070_2250
- [P16] Mars CO2 pits: https://www.jpl.nasa.gov/images/pia25553-the-ever-changing-swiss-cheese-of-mars/ ; https://hirise.lpl.arizona.edu/PSP_004687_0930
- [P17] Byrne 2009: https://www.lpl.arizona.edu/~shane/publications/byrne_areps_2009.pdf ; Tanaka et al. 2008: https://pubs.usgs.gov/publication/70000313 ; https://www.jpl.nasa.gov/images/pia13163-northern-ice-cap-of-mars/
- [P18] Hubbard et al. 2014, glacier-like forms on Mars: https://tc.copernicus.org/articles/8/2047/2014/tc-8-2047-2014.pdf
- [P19] McKinnon et al. 2016: https://www.nature.com/articles/nature18289 ; Pluto nitrogen cycles: https://arxiv.org/abs/1804.02434
- [P20] Moores et al. 2017: https://www.nature.com/articles/nature20779 ; Hobley et al. 2018: https://doi.org/10.1038/s41561-018-0235-0 (disputed by Hand et al. 2020, Nature Geoscience 13, 17–19)
- [P21] Moore et al. 1999, icy Galilean satellites: https://zenodo.org/record/1229836
- [P22] Spencer and Denk 2010, Iapetus: https://sci.esa.int/web/cassini-huygens/-/46341-j-r-spencer-t-denk-2010
- [P23] Blewett et al. 2011, Mercury hollows: https://repository.si.edu/items/9ff604bb-9add-494d-be4e-d6972ea5b9ed ; https://eos.org/research-spotlights/unprecedented-views-of-mercury-constrain-hollow-formation
- [P24] Europa ridges and bands: https://www.jpl.nasa.gov/images/pia23872-crisscrossing-bands/ ; https://www.jpl.nasa.gov/images/pia01664-three-dimensional-view-of-double-ridges-on-europa ; https://meetingorganizer.copernicus.org/EGU24/EGU24-11349.html ; https://pubs.usgs.gov/sim/3513/sim3513_pamphlet.pdf
- [P25] Europa chaos: https://pirlwww.lpl.arizona.edu/HIIPS/Publications/greenberg_chaos/ ; https://experts.arizona.edu/en/publications/distribution-of-chaotic-terrain-on-europa/ ; https://arxiv.org/abs/2108.01795
- [P26] Pappalardo et al. 1998, Ganymede grooves: https://pubs.usgs.gov/publication/70020114 ; https://www.jpl.nasa.gov/images/pia01056-ganymede-groove-lanes/
- [P27] Lucas, Mangeney and Ampuero (EGU 2013): https://meetingorganizer.copernicus.org/EGU2013/EGU2013-4255.pdf ; Singer et al. 2012, Iapetus: https://www.planetary.org/articles/20121001-iapetus-sturzstroms
- [P28] Pieters et al. 2000: https://ui.adsabs.harvard.edu/abs/2000M%26PS...35.1101P/abstract ; Tai Udovicic et al. 2021: https://cjtu.github.io/pdfs/Tai_Udovicic_et_al_2021.pdf ; https://meetingorganizer.copernicus.org/EGU25/EGU25-4563.html
- [P29] Lunar regolith (2026): https://www.brown.edu/news/2026-07-14/moon-regolith ; Bart 2025: https://doaj.org/article/d70ecf75020e403eba601d698f158e2c
- [P30] Genevaux et al. 2013: https://hal.archives-ouvertes.fr/hal-01339224 ; Cordonnier et al. 2016: https://hal.archives-ouvertes.fr/hal-01262376
- [P31] Europa surface age review: https://arxiv.org/abs/2511.18776 (20–200 Myr); NASA gives 40–90 Myr.
- [P32] Titan lakes: https://www.jpl.nasa.gov/news/the-mysterious-lakes-on-saturns-moon-titan/

**A: atmospheres, clouds and fluids** (from `notes-atmosphere-clouds-fluids.md`)

- [A1] Marley et al. 2013, Clouds and hazes in exoplanet atmospheres. https://arxiv.org/abs/1301.5627 (read via https://ar5iv.arxiv.org/html/1301.5627)
- [A2] Morley et al. 2012, Neglected clouds in T and Y dwarf atmospheres. https://arxiv.org/abs/1206.4313
- [A3] Gao et al. 2020, Aerosol composition of hot giant exoplanets dominated by silicates and hydrocarbon hazes. https://arxiv.org/abs/2005.11939
- [A4] Sudarsky, Burrows & Pinto 2000, Albedo and reflection spectra of extrasolar giant planets. https://arxiv.org/abs/astro-ph/9910504
- [A5] Evans et al. 2013, The deep blue color of HD 189733b. https://arxiv.org/abs/1307.3239 ; https://esahubble.org/news/heic1312/
- [A6] Ehrenreich et al. 2020, Nightside condensation of iron in an ultrahot giant exoplanet. https://www.nature.com/articles/s41586-020-2107-1 ; https://www.eso.org/public/news/eso2005/
- [A7] Parmentier et al. 2016, Transitions in the cloud composition of hot Jupiters. https://arxiv.org/abs/1602.03088
- [A8] Demory et al. 2013, Inference of inhomogeneous clouds in an exoplanet atmosphere. https://arxiv.org/abs/1309.7894
- [A9] Armstrong et al. 2016, Variability in the atmosphere of the hot Jupiter HAT-P-7b. https://arxiv.org/abs/1612.04225 ; https://science.nasa.gov/universe/exoplanets/winds-of-rubies-and-sapphires-strike-the-sky-of-giant-planet/
- [A10] Visscher, Lodders & Fegley 2010, Atmospheric chemistry III: iron, magnesium and silicon. https://arxiv.org/abs/1001.3639
- [A11] Sánchez-Lavega, Pérez-Hoyos & Hueso 2004, Clouds in planetary atmospheres: a useful application of the Clausius–Clapeyron equation (Am. J. Phys. 72). https://ekoizpen-zientifikoa.ehu.eus/documentos/608b0b29289c4a02b50137a2
- [A12] Atreya et al., Jovian cloud structure and multiprobes. https://public.websites.umich.edu/~atreya/Chapters/2005_JovianCloud_Multiprobes.pdf
- [A13] Irwin et al. 2018, Detection of hydrogen sulfide above the clouds in Uranus's atmosphere. https://link.springer.com/article/10.1038/s41550-018-0432-1
- [A14] Irwin et al. 2024, true colours of Uranus and Neptune. https://www.ox.ac.uk/news/2024-01-05-new-images-reveal-what-neptune-and-uranus-really-look-0
- [A15] ESA Venus Express, New details on venusian clouds. https://esa.int/Science_Exploration/Space_Science/Venus_Express/New_details_on_venusian_clouds_revealed ; Titov et al., Clouds and aerosols on Venus. https://meetingorganizer.copernicus.org/EGU2015/EGU2015-12002-1.pdf
- [A16] Arney et al. 2016, The pale orange dot. https://arxiv.org/abs/1610.04515 ; Arney et al. 2017, Pale orange dots. https://arxiv.org/abs/1702.02994
- [A17] Hu, Seager & Bains 2013, H₂S and SO₂ photochemistry in anoxic atmospheres. https://arxiv.org/abs/1302.6603
- [A18] NASA/JPL, Pluto's blue sky; Pluto's haze in bands of blue. https://www.jpl.nasa.gov/images/pia19964-plutos-blue-sky/ ; https://www.jpl.nasa.gov/images/pia20362-plutos-haze-in-bands-of-blue/
- [A19] ESA, Huygens science highlights: hazy Titan. https://sci.esa.int/web/cassini-huygens/-/55227-science-highlights-from-huygens-6-hazy-titan ; Tomasko et al. 2005. https://www.nature.com/nature/journal/v438/n7069/pdf/nature04126.pdf
- [A20] NASA/JPL, Cassini explores a methane sea on Titan. https://www.jpl.nasa.gov/news/cassini-explores-a-methane-sea-on-titan/ ; ESA, Profile of a methane sea. https://www.esa.int/Science_Exploration/Space_Science/Cassini-Huygens/Profile_of_a_methane_sea_on_Titan ; false-colour radar: https://www.jpl.nasa.gov/images/pia17031-vast-ligeia-mare-in-false-color/
- [A21] Yang, Cowan & Abbot 2013, Stabilizing cloud feedback expands the habitable zone of tidally locked planets. https://arxiv.org/abs/1307.0515
- [A22] Way et al. 2016, Was Venus the first habitable world? https://arxiv.org/abs/1608.00706 (the Turbet et al. 2021 counterpoint is known from summaries only)
- [A23] Showman et al. 2013, Atmospheric circulation of terrestrial exoplanets. https://arxiv.org/abs/1306.2418 ; Showman, Cho & Menou 2010. https://arxiv.org/abs/0911.3170 ; Kaspi & Showman 2015. https://arxiv.org/abs/1407.6349
- [A24] Gavriel & Kaspi 2021, The number and location of Jupiter's circumpolar cyclones. https://arxiv.org/abs/2110.09422
- [A25] Mars dust-storm seasons: https://ntrs.nasa.gov/api/citations/20190027303/downloads/20190027303.pdf ; https://www.jpl.nasa.gov/news/nasa-mars-orbiters-reveal-seasonal-dust-storm-pattern/
- [A26] ESA, Ice clouds put Mars in the shade. https://www.esa.int/Our_Activities/Space_Science/Mars_Express/Ice_clouds_put_Mars_in_the_shade ; Hernández-Bernal et al. 2021. https://arxiv.org/abs/2104.02355
- [A27] NASA/JPL, Curiosity views a serene sundown on Mars. https://www.jpl.nasa.gov/news/nasas-curiosity-rover-views-serene-sundown-on-mars/
- [A28] Meadows et al. 2018, The habitability of Proxima Centauri b II. https://arxiv.org/abs/1608.08620
- [A29] Shields et al. 2013, The effect of host star spectral energy distribution and ice-albedo feedback on the climate of extrasolar planets. https://arxiv.org/abs/1305.6926
- [A30] Rivera-Valentín et al. 2020, Distribution and habitability of (meta)stable brines on present-day Mars. https://arxiv.org/abs/2012.00100 ; Toner et al. 2014. https://faculty.washington.edu/dcatling/Toner2014_SupercoolSalts.pdf
- [A31] Aqueous ammonia structure (eutectic at 176 K, 33 wt %). https://www.ncbi.nlm.nih.gov/pmc/articles/PMC12318028/
- [A32] The λ-transition in liquid sulfur. https://arxiv.org/abs/0706.0170 ; https://www.britannica.com/science/sulfur
- [A33] NASA/JPL, The role of sulfur in Io's volcanoes. https://www.jpl.nasa.gov/images/pia02547-the-role-of-sulfur-in-ios-volcanoes ; Trumbo et al. 2022. https://arxiv.org/abs/2212.08783
- [A34] Nguyen et al. 2020, The atmosphere of the lava planet K2-141b. https://arxiv.org/abs/2010.14101
- [A35] Demory et al. 2016, Map of 55 Cancri e. https://arxiv.org/abs/1604.05725 ; JWST variability. https://arxiv.org/abs/2407.12898
- [A36] Evolution of steam worlds. https://arxiv.org/abs/2412.17945 ; The runaway greenhouse on sub-Neptune water worlds. https://arxiv.org/abs/2212.02644
- [A37] Goldblatt et al. 2013, Low simulated radiation limit for runaway greenhouse climates. https://www.nature.com/articles/ngeo1892
- [A38] Matsuo et al. 2025, Archaean green-light environments. https://repository.kulib.kyoto-u.ac.jp/dspace/bitstream/2433/293083/1/s41559-025-02637-3.pdf
- [A39] Telfer et al. 2018, Dunes on Pluto. https://ui.adsabs.harvard.edu/abs/2018Sci...360..992T/abstract
- [A40] Kok et al. 2012, The physics of wind-blown sand and dust. https://arxiv.org/abs/1201.4353
- [A41] Ferreira et al. 2014, Climate at high obliquity. https://pog.mit.edu/src/ferreira_climate_high_obliquity_2014.pdf ; Kilic et al. 2018, equatorial ice belts. https://arxiv.org/abs/1803.10751
- [A42] NASA/JPL, Changes in the tilt of Mars's axis. https://www.jpl.nasa.gov/images/pia15095-changes-in-tilt-of-mars-axis/
- [A43] NPS, The colors of the aurora. https://www.nps.gov/articles/-articles-aps-v8-i1-c9.htm ; NASA, First visible-light auroras at Mars. https://www.jpl.nasa.gov/news/nasa-observes-first-visible-light-auroras-at-mars/
- [A44] ESA, A green glow in the martian night. https://esa.int/Science_Exploration/Human_and_Robotic_Exploration/A_green_glow_in_the_martian_night ; Gérard et al. 2020, green dayglow. https://doi.org/10.1038/s41550-020-1123-2
- [A45] NASA, Lightning across the solar system. https://science.nasa.gov/science-research/planetary-science/lightning-across-the-solar-system ; Hodosán et al. 2016. https://arxiv.org/abs/1606.09172 ; review: https://link.springer.com/article/10.1186/s40645-018-0181-x
- [A46] Phase-point data (§5, marked [GK]): NIST Chemistry WebBook. https://webbook.nist.gov/chemistry/
- [A47] He et al. 2021, Rayleigh scattering cross sections (with Sneep & Ubachs 2005). https://acp.copernicus.org/articles/21/14927/2021/

**X: exotic worlds and life** (from `notes-exotic-and-life.md`)

- [X1] Kiang et al. 2007, Spectral signatures of photosynthesis I and II, Astrobiology 7. https://arxiv.org/abs/astro-ph/0701382 ; https://arxiv.org/abs/astro-ph/0701391 ; https://www.life.illinois.edu/govindjee/publication/2007_Kiang_etal_2.pdf
- [X2] Kiang 2008, The Color of Plants on Other Worlds, Scientific American. https://www.scientificamerican.com/article/the-color-of-plants-on-other-worlds/
- [X3] Nature news 2007 on Kiang's model (black M-dwarf plants; blue unlikely). https://www.nature.com/news/2007/070409/full/news070409-7.html
- [X4] Lobo et al. 2023, Terminator habitability, ApJ 945:161, doi:10.3847/1538-4357/aca970 (read via coverage: https://webapps.ps.uci.edu/news/2876 ; https://aasnova.org/?p=11530)
- [X5] Madhusudhan, Piette & Constantinou 2021, Hycean worlds, ApJ 918:1. https://arxiv.org/abs/2108.10888
- [X6] Bryson et al. 2021, rocky habitable-zone planets around Sun-like stars. https://arxiv.org/abs/2010.14812
- [X7] Dressing & Charbonneau 2015, M-dwarf occurrence. https://arxiv.org/abs/1501.01623 ; review: https://arxiv.org/pdf/2511.05660
- [X8] Sumi et al. 2023, free-floating planet mass function, AJ 166. https://doi.org/10.48550/arxiv.2303.08280
- [X9] Schwieterman, Cockell & Meadows 2015, Nonphotosynthetic pigments. https://vpl.uw.edu/?p=1308 ; review of surface biosignatures (red edge on a whole disc 2-10 %): https://arxiv.org/pdf/1803.05065
- [X10] DasSarma & Schwieterman 2018, Purple Earth. https://arxiv.org/pdf/1810.05150
- [X11] Coelho et al. 2024, Purple is the new green, MNRAS Letters. https://arxiv.org/abs/2404.10105
- [X12] Arney et al. 2016, The Pale Orange Dot. https://arxiv.org/abs/1610.04515 ; Arney et al. 2017: https://arxiv.org/pdf/1702.02994
- [X13] Enceladus plume brightness against orbit (Hedman et al. 2013, Nature). https://www.jpl.nasa.gov/images/pia17187-enceladus-plume-brightness-variations/ ; https://news.cornell.edu/node/282111 ; https://www.osti.gov/biblio/22342269
- [X14] Loki Patera brightenings: de Kleer & de Pater 2017. https://authors.library.caltech.edu/94919 ; Rathbun & Spencer 2006: https://arxiv.org/abs/astro-ph/0605240 ; Juno: https://arxiv.org/pdf/2410.10686
- [X15] Soderblom et al. 1990, Triton's geyser-like plumes. https://pubs.usgs.gov/publication/70015940 ; secondary: https://en.wikipedia.org/wiki/Geology_of_Triton
- [X16] McKinnon et al. 2016, Sputnik Planitia convection, Nature. https://www.nature.com/articles/nature18289 ; Trowbridge et al.: https://www.nature.com/articles/nature18016
- [X17] Fulton et al. 2017, the radius gap. https://arxiv.org/abs/1703.10375
- [X18] Kane, Kopparapu & Domagal-Goldman 2014, frequency of Venus analogues. https://arxiv.org/abs/1409.2886
- [X19] Adibekyan et al. 2021, Science 374:330. https://arxiv.org/abs/2102.12444 ; giant impacts: https://arxiv.org/pdf/2204.04925
- [X20] Brewer & Fischer 2016, C/O ratios. https://arxiv.org/abs/1608.06286 ; Kuchner & Seager 2005, Extrasolar carbon planets: https://arxiv.org/abs/astro-ph/0504214
- [X21] Pierrehumbert 2011, A palette of climates for Gliese 581g. https://dx.doi.org/10.1088/2041-8205/726/1/l8 ; Hu & Yang 2014, PNAS (lobster pattern): https://pmc.ncbi.nlm.nih.gov/articles/PMC3896211
- [X22] Nguyen et al. 2020, K2-141b atmosphere. https://arxiv.org/abs/2010.14101
- [X23] Kreidberg et al. 2019, LHS 3844b bare rock. https://arxiv.org/abs/1908.06834
- [X24] Saturn ring-shadow seasons. https://science.nasa.gov/missions/cassini/saturns-seasons-are-made-in-the-shade/ ; https://phys.org/news/2018-12-saturn-shadier-bluer-hazy-winter.pdf ; https://www.jpl.nasa.gov/images/pia13043-changing-temperatures-in-saturns-stratosphere/
- [X25] Hayes 2016, The lakes and seas of Titan. https://planetarygeoscience.uchicago.edu/doc/Hayes_2016.pdf ; 2025 review: https://arxiv.org/abs/2502.02556
- [X26] Madau 2023, Beyond the Drake equation, ApJ. https://arxiv.org/abs/2309.11927
- [X27] Meadows et al. 2018, O2 as a biosignature (false positives). https://arxiv.org/abs/1705.07560
- [X28] Claudi et al. 2021, cyanobacteria under simulated M-dwarf light, Life 11:10. https://arxiv.org/abs/2101.04448
- [X29] Seager et al. 2005, Vegetation's red edge. https://arxiv.org/abs/astro-ph/0503302
- [X30] Coccolithophore blooms, NASA Earth Observatory and ESA. https://earthobservatory.nasa.gov/images/146843/norwegian-fjord-turns-turquoise ; https://www.esa.int/ESA_Multimedia/Images/2023/04/Shetland_bloom
- [X31] Io volcanism (Juno). https://www.jpl.nasa.gov/news/nasas-juno-gets-a-close-up-look-at-lava-lakes-on-jupiters-moon-io/ ; https://ui.adsabs.harvard.edu/abs/2023GeoRL..5000597Z/abstract ; https://pdf.arxiv.org/pdf/2308.05717
- [X32] Stevenson 1999, Life-sustaining planets in interstellar space?, Nature 400:32. https://ui.adsabs.harvard.edu/abs/1999Natur.400...32S/abstract
- [X33] Lyons, Reinhard & Planavsky 2014, The rise of oxygen, Nature 506. https://doi.org/10.1038/NATURE13068
- [X34] Schulze-Makuch, Heller & Guinan 2020, superhabitable worlds. https://pmc.ncbi.nlm.nih.gov/articles/PMC7757576
- [X35] Sagan et al. 1993, A search for life on Earth from the Galileo spacecraft, Nature 365. https://www.doi.org/10.1038/365715A0
- [X36] Barnes et al. 2013, Tidal Venuses, Astrobiology 13. https://arxiv.org/abs/1203.5104
- [X37] Moores et al. 2017, Penitentes on Pluto, Nature 541. https://arxiv.org/abs/1707.06670
- [X38] Mars global dust storms. https://ntrs.nasa.gov/api/citations/20190027303/downloads/20190027303.pdf ; https://arxiv.org/pdf/1605.01452
- [X39] Sanchis-Ojeda et al. 2014, ultra-short-period planets. https://arxiv.org/abs/1403.2379
- [X40] Trumbo, Brown & Hand 2019, NaCl on Europa, Science Advances. https://pmc.ncbi.nlm.nih.gov/articles/PMC6561749
- [X41] Spiegel & Turner 2012, Bayesian analysis of life's early emergence, PNAS 109. https://arxiv.org/abs/1107.3835

**G: procedural techniques and variety** (from `notes-procgen-techniques.md`)

- [G1] SpaceEngine manual, Creating a planet: https://spaceengine.org/manual/making-addons/creating-a-planet/
- [G2] SpaceEngine blog, terrain engine part 2 (2017-11-02): https://spaceengine.org/news/blog171102/
- [G3] Generating the Universe in Elite: Dangerous (80.lv): https://80.lv/articles/generating-the-universe-in-elite-dangerous/
- [G4] Odyssey planetary tech livestream notes (forum, secondary): https://forums.frontier.co.uk/goto/post?id=8957363
- [G5] GDC Vault, Continuous World Generation in No Man's Sky: https://gdcvault.com/play/1024265/
- [G6] GDC Vault, Building Worlds Using Math(s): https://gdcvault.com/play/1024514/
- [G7] GDC 2017 notes: https://blather-rinse-repeat.blogspot.com/2018/11/gdc-2017-part-ii-main-conference-notes.html
- [G8] Outerra (Game Developer): https://gamedeveloper.com/business/-i-outerra-i-a-seamless-planet-rendering-engine
- [G9] Serious Sam 4 GDC 2019 (cites Outerra's horizontal displacement): https://gpuopen.com/gdc-presentations/2019/gdc-2019-agtd2-4-million-acres-serious-sam-4.pdf
- [G10] Planet Tech v4 (fan wiki): https://theimpound.com/blogs/star-citizen-wiki/planet-tech-v4
- [G11] Minecraft Wiki, custom world generation: https://minecraft.wiki/w/Tutorial:Custom_world_generation
- [G12] Gainey, Procedural Planet Generation (copy): https://icewyrmgames.github.io/examples/procedural-planet-generation
- [G13] Red Blob Games, 1843 planet generation: https://www.redblobgames.com/x/1843-planet-generation/
- [G14] mapgen4: https://www.redblobgames.com/maps/mapgen4 (licence header: https://raw.githubusercontent.com/redblobgames/mapgen4/main/map.ts)
- [G15] Galin et al. 2019, A Review of Digital Terrain Modeling: https://www.cs.purdue.edu/homes/bbenes/papers/Galin19CGF.pdf
- [G16] Cortial et al. 2019, Procedural Tectonic Planets: https://diglib.eg.org/handle/10.1111/cgf13614
- [G17] Génevaux et al. 2013, hydrology-based terrain: https://www.cs.purdue.edu/homes/bbenes/papers/Genevaux13ToG.pdf
- [G18] Peytavie et al. 2019, Procedural Riverscapes: https://cs.purdue.edu/cgvlab/www/publications/Peytavie19CGF
- [G19] Cordonnier et al. 2016, uplift and fluvial erosion: https://diglib.eg.org/handle/10.1111/cgf12820
- [G20] Braun and Willett 2013, O(n) stream power (via later work): https://esurf.copernicus.org/articles/7/549/2019/
- [G21] Barnes, Lehman and Mulla 2014, Priority-Flood: https://arxiv.org/abs/1511.04463
- [G22] Paris et al. 2019, Desertscapes Simulation: https://diglib.eg.org/handle/10.1111/cgf13815
- [G23] Quilez, domain warping: https://iquilezles.org/articles/warp
- [G24] Quilez, noise derivatives: https://iquilezles.org/articles/morenoise/
- [G25] Musgrave multifractals (Blender manual): https://docs.blender.org/manual/es/4.0/modeling/geometry_nodes/texture/musgrave.html
- [G26] Johansen, Fast and Gorgeous Erosion Filter: https://blog.runevision.com/2026/03/
- [G27] PlaTec (LGPL): https://sourceforge.net/projects/platec/
- [G28] FastNoiseLite: https://github.com/Auburn/FastNoiseLite
- [G29] Crater count equilibrium: https://arxiv.org/abs/1701.00471
- [G30] Lunar small-crater equilibrium and distal ejecta: https://arxiv.org/abs/1902.07746
- [G31] Simple-to-complex transition on the Moon: https://arxiv.org/abs/1704.04247
- [G32] Claudin and Andreotti 2006, dune scaling law: https://arxiv.org/abs/cond-mat/0603656
- [G33] Wasson and Hyde 1983, desert dune type: https://www.nature.com/articles/304337a0
- [G34] Nadeau and McGehee, insolation by latitude: https://arxiv.org/abs/1510.04542 and https://arxiv.org/abs/1810.10081
- [G35] Kaspi and Showman 2015, terrestrial exoplanet circulation: https://arxiv.org/abs/1407.6349
- [G36] Hadley cell width at large obliquity: https://arxiv.org/abs/1903.11656
- [G37] Whittaker and Holdridge: https://wikipedia.com/wiki/Biome and https://www.fao.org/4/ac632e/AC632E07.htm
- [G38] Hypsometry: https://wikipedia.com/wiki/Hypsometry ; Venus: https://www.earth.northwestern.edu/people/donna/venustopo11.pdf
- [G39] Kiang et al. 2007, photosynthesis around other stars: https://arxiv.org/abs/astro-ph/0701391
- [G40] Smith and Whitehead 2010, expressive range: https://www.pcgworkshop.com/archive/smith2010analyzing.pdf
- [G41] Rabii and Cook 2023, Why Oatmeal is Cheap: https://arxiv.org/abs/2305.02131
- [G42] Compton, "So you want to build a generator" (2016). Original not found this session; secondary: https://courses.ideate.cmu.edu/60-212/f2020/category/01/01-reading/index.html
- [G43] Friedman and Dieng, the Vendi Score: https://arxiv.org/abs/2210.02410
- [G44] Zhang et al. 2018, LPIPS: https://arxiv.org/abs/1801.03924

**M: planet model** (from `notes-code-planet-model.md`)

- [M1] Zahnle & Catling 2017, "The Cosmic Shoreline", ApJ 843, 122: https://arxiv.org/abs/1702.03386
- [M2] Sudarsky, Burrows & Pinto 2000, "Albedo and Reflection Spectra of Extrasolar Giant Planets", ApJ 538, 885: https://arxiv.org/abs/astro-ph/9910504 and https://ui.adsabs.harvard.edu/abs/2000ApJ...538..885S/abstract (the published and preprint abstracts differ on whether the silicate layer is class IV or V)
- [M3] Yang, Cowan & Abbot 2013, "Stabilizing Cloud Feedback Dramatically Expands the Habitable Zone of Tidally Locked Planets", ApJL 771, L45: https://arxiv.org/abs/1307.0515
- [M4] Kaspi & Showman 2015, "Atmospheric dynamics of terrestrial exoplanets over a wide range of orbital and atmospheric parameters", ApJ 804, 60: https://arxiv.org/abs/1407.6349
- [M5] Christensen, Holzwarth & Reiners 2009, "Energy flux determines magnetic field strength of planets and stars", Nature 457, 167: https://www.nature.com/articles/nature07626
- [M6] Kiang et al. 2007, "Spectral Signatures of Photosynthesis II", Astrobiology 7, 252: https://arxiv.org/abs/astro-ph/0701391
- [M7] Peale, Cassen & Reynolds 1979, "Melting of Io by Tidal Dissipation", Science 203, 892: https://ntrs.nasa.gov/citations/19790041081. Formula form as quoted in https://arxiv.org/pdf/0909.0770. Io's measured k2/Q (Lainey et al. 2009): https://www.nature.com/articles/nature08108
- [M8] Heller, Leconte & Barnes 2011, "Tidal obliquity evolution of potentially habitable planets", A&A 528, A27: https://arxiv.org/abs/1101.2156
- [M9] Gladman et al. 1996, "Synchronous Locking of Tidally Evolving Satellites", Icarus 122, 166: https://ui.adsabs.harvard.edu/abs/1996Icar..122..166G/abstract
- [M10] Valencia, O'Connell & Sasselov 2007, "Inevitability of Plate Tectonics on Super-Earths": https://arxiv.org/abs/0710.0699. Opposing view: O'Neill & Lenardic 2007 (GRL; cited from general knowledge). Later: Valencia et al. 2011 EPSL 310, 252: https://ui.adsabs.harvard.edu/abs/2011E&PSL.310..252V
- [M11] Frank, Meyer & Mojzsis 2014, "A radiogenic heating evolution model for cosmochemically Earth-like exoplanets", Icarus 243, 274: https://hal-univ-lyon1.archives-ouvertes.fr/hal-02358944
- [M12] NIST Chemistry WebBook (phase data, for example methane): https://webbook.nist.gov/cgi/cbook.cgi?ID=C74828&Mask=4
