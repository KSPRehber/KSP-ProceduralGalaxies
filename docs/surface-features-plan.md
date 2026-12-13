# Surface features plan: varied, consistent surfaces for generated exoplanets

> **Status (2026-12-13): wave 0 built on `sf-integration` (2026-12-12) and its owner review accepted (2026-12-13); waves 1-2 are next, as one run (SQ1).** The plan was accepted on 2026-12-09 ("recs fine": SQ1-SQ12 as recommended, decisions SFD as proposed). Written from research 30
> (`docs/research/30-surface-features.md`, revised after three reviews), its eight investigation notes and the variety
> audit in `test-output/surface-features-2026-12-09/`, and the code on `main` (68ad8d6). The work is meant for a later
> ultracode session (Workflow runs), one wave at a time. Anything not confirmed in code or in game is marked UNVERIFIED.
>
> Owner request (2026-12-09): "Can we start an investigation on surface features of planets, and plan an ultracode
> session to be executed later, to add as many feature generation systems as possible to exoplanets? Our current system
> demonstrates adding multiple on planets well, but exoplanets repeat each other very much when we think about having
> +300B of them. [...] Mountains, continents, maybe very rare biological life such as plants, active/apssive toggling
> geysers/volcanoes, and a lot more?"

Today about 289 billion solid bodies share 292 looks as a player meets them: among 1,000 random bodies, about 1,710
pairs look the same, and 7.0 % of systems already hold two bodies with the same look. This plan adds a shared planet
state (heat, regime, age, volatiles, climate, life) and a registry of feature generators, one file per feature, so that
198 of the 202 features catalogued in research 30 can be built in parallel without touching each other's files, chosen
by physics instead of dice, and checked against numbers.

**Exit** (details under "Exit criteria"):
- among 1,000 random solid bodies at most 50 same-look pairs (1,710 today), and no system with two bodies that look
  the same;
- every large class of bodies (2 % of bodies or more) at 100 or more distinct looks as a player meets them (13-68
  today);
- fewer than 0.5 % of bodies breaking their own physics (15.5 % today), with 0 violations of the 30 forbidden
  combinations;
- terrain cost within +0.25 µs mean and +0.6 µs p99 per sample over version 4, measured side by side under Mono;
- every older surface version still evaluates bit-identically, and vessels parked before the update stay on the same
  ground.

## What the player sees when this is done
- **Neighbours differ.** Two moons of one giant never look alike, and a system's bodies tell one story: the inner
  moons of a giant are active, the outer ones dead; a young system is hot and lightly cratered; an old halo system is
  dead, saturated and weathered.
- **Dead moons differ by shape and pattern, not by rainbow colours.** Bright ray systems, dark maria on some and none on
  others, giant basins, a crater a third of the body across, a hemisphere-scale depression of another colour, lobate
  scarps, cold-trap ice in polar craters.
- **Mountains where they make sense.** Fold belts and plateaus on worlds with plates, giant shield volcanoes on
  stagnant lids, block mountains on heat-pipe moons, basin-ring massifs and scarps on dead bodies, ridges and domes on
  icy shells. Each body has a mountain character: sharp and young, rounded and old, blocky or volcanic.
- **Continents arranged differently.** One supercontinent, a few large continents, many small ones, an archipelago, a
  polar or an equatorial continent, with coasts, shelves and old shorelines.
- **Active worlds.** Io-like moons with lava lakes and plume rings, Europa-like shells with ridges and chaos,
  Enceladus-like tiger stripes, Triton-like dark fans, Pluto-like nitrogen glaciers, Venus-like worlds under acid
  decks, Mars-like deserts with dunes, polar layers and spring jets.
- **Clouds that match the air.** Cover, thickness, colour and form follow the gas, the temperature and the fluid cycle:
  methane clouds and orange haze over Titan-likes, thin ice wisps on Mars-likes, acid decks only on hot volcanic
  worlds, rain belts and storm tracks set by rotation, lee clouds behind mountains, a substellar cloud dome on locked
  wet worlds.
- **Other liquids.** Painted methane lakes, sulfur pools, lava lakes and brines, each in its own colour, where the
  pressure and temperature allow them.
- **Volcanoes and geysers that switch on and off.** Glow pulses on the night side, plumes on a schedule, geysers that
  follow the orbit or the sun, dust storms in season.
- **Very rare life.** Microbial mats and coloured ponds on a few worlds in thousands of systems; ocean blooms, low
  ground cover, forests and reefs on far fewer. Plants take their colour from their star.
- **Rare anomalies** to find: a world just hit by a giant impact, a planet-girdling canyon, a currently erupting
  supervolcano, a shattered patchwork moon.
- **Nothing breaks physics:** no frost on 500 K worlds, no Venus decks below 200 K, no glowing lava on cold dead moons.
- **Saves are safe.** Ground under a parked vessel never moves. Systems without parked vessels take the new look when
  they next load, as with every earlier surface update.

## Where it starts
**Code** (paths under `src/ProceduralGalaxies.Core/Surface/` unless named; read at 68ad8d6):
- One `TerrainField` per body, a pure function of direction and `SurfaceSpec` (`TerrainField.cs`, 825 lines): fBm
  continents, ridged ranges on high ground, up to three crater scales (`Noise/CraterField.cs`), B3 large features
  (volcanoes, basins, canyons) and B6 landforms (`TerrainLandforms.cs`, 1,388 lines), with the results that colour and
  biomes reuse kept in a private `Marks` struct. About 20 places construct it (`TerrainPrep`, `ScaledLooks`,
  `MapWorker`, the ground-map bench, the golden digest, the previews).
- `SurfaceGenerator.Generate` (`SurfaceGenerator.cs:93`) makes 23 draws on stream 5, `lakeRoll` last. `Version` is 4
  (`:24`), `MinSupportedVersion` 1 (`:50`); landform kinds are gated per version by `LandformsAt` (`:42`).
- `KspMapper.Version` is 5 (`Ksp/KspMapper.cs:27`) and is not saved: parked systems are regenerated with the current
  mapper. Only the surface version is pinned (`src/ProceduralGalaxies/Persistence/SurfacePins.cs`).
- `BiomeMask` is an `int` with 17 categories (`SurfaceSpec.cs:187`); about 14 more fit.
- Glow is a static mask with one global colour (`Pool/PGGlowMod.cs`); cloud coverage is baked into an R8 map
  (`CloudLook.cs`, version 2); the ground shader's 4 family slots and 4 material channels are all used.
- `GradientNoise3` repeats every 256 lattice cells (`Noise/GradientNoise3.cs:42`).
- `BodyReskinner` never sets `initialRotation`, so which longitude faces the star depends on the slot.
- What already works and carries over: the landform pattern (placed instances culled by a bounding cap, version-gated,
  with probes for the continuity and slope walk) is how the B3 and B6 features were added, and it is the pattern the
  registry generalises.

**Variety** (version 4, 67,454 generated and mapped solid bodies from 20,000 systems over four seeds; tool and data in
`test-output/surface-features-2026-12-09/variety-audit/`):
- The L3 look (kind, style, ocean, caps, cloud kind, glow, mountains, crater regime, 9 large-feature flags): 836
  entropy-effective looks (9.71 bits), but only **292 collision-effective** looks; **1,710 same-look pairs** per 1,000
  random bodies; top look 1.95 %.
- **7.0 %** of systems hold two bodies with the same look (8.8 % of systems with two or more solid bodies).
- Inside the large classes: Moon/Classic 16.5 collision-effective looks, IcyMoon/TigerStripes 13.0, Moon/DarkRubble 17.8,
  IcyMoon/Classic 26.6, Ice/Classic 63.1, Rocky/Classic 68.2.
- Seven archetypes cover 84.3 % of bodies; the grey cratered airless ball alone 31.8 %. 15.5 % of bodies break their
  own physics. The style draw decides textures, rocks and palette (NMI 0.91-1.00).

**Cost:** `TerrainField.Sample` 2.10-2.25 µs mean and 2.9-3.7 µs p99 under Mono on the golden bodies (pinned core;
run-to-run noise ±3 % on the mean, ±12 % on p99); 5.3-5.7 µs at the busiest mesa spots in game; a PQS quad takes
1.4-2.3 ms against a 0.45 ms target, and a second field sample per vertex is ruled out.

## Decisions (accepted 2026-12-09)
1. **SFD1. A planet state layer in Core.** `PlanetState.Compute(StarSystemData sys, body id, int surfaceVersion)`
   derives PS-01 to PS-28 (research 30 §3) from generated data only: `sys.Planets` and each planet's moons in fixed id
   order, never the mapped or dropped lists, `PoolLimits` or slot assignment. New randomness comes from new tagged
   streams ("PLANST" on `SystemGenerator.BodyHash`, a system-level base on `StarRecord.SystemSeed`); nothing is drawn
   in `SystemGenerator`. Every formula a shipped surface version reads is frozen with that version; there is no separate
   state version. Corrections such as the damped eccentricity stay inside the state and are never written to
   `BodyData` or `KspBodySpec`.
2. **SFD2. The state is an input to `Generate`, not a second object terrain reads.** `Generate` writes the values
   terrain and looks need into `SurfaceSpec` (regime, unit centres and ages, frames, liquid kind and level, climate
   coefficients, life tier, pigment), so `TerrainField` stays a function of the spec alone.
3. **SFD3. A feature registry: one file per feature.** Each SF entry is one class in its own file that declares what
   it needs, what it excludes and favours, its rarity, its seeded parameters and what it contributes. The registry is
   collected by reflection and **sorted by declared stage and SF number**, never by discovery order.
4. **SFD4. Deterministic selection** from the state: body character, eligibility, rarity tiers, per-body budgets,
   exclusions, then signatures from a system pass. Each feature rolls and draws on its own stream keyed by its SF
   number, so adding a feature never reshuffles another feature's draws.
5. **SFD5. One fixed composition order** for height, colour, biomes, materials and glow (below). Features declare
   their stage, blend mode and the masks they read; they never decide order among themselves.
6. **SFD6. One generic stored block.** Selected features are stored as records in a `FeatureSet` on `SurfaceSpec`
   (codec node `FEATURESET`), with per-parameter scaling declarations so `Scaled`, `Equals`, `IsValid` and the golden
   digest handle every feature without edits. Absent means none; versions 1-4 never have it.
7. **SFD7. Parallel units add files; only the integrator edits shared files.** Shared files are listed below. A unit
   that needs a change there (a new biome category, a version gate in a legacy path) asks for it in its report.
8. **SFD8. Consumers read the registry, not features.** `TerrainField`, the ground map, scaled textures, `MapWorker`
   globes, clouds, sky, scatter, glow and activity get feature contributions through interfaces that wave 0 wires in
   once.
9. **SFD9. One `SurfaceGenerator.Version` bump per merged terrain wave** (5, 6, 7, 8); `GeneratorVersion` never
   changes; `KspMapper.Version` changes once (6, wave 3), after the mapper is pinned for parked systems in wave 0.
10. **SFD10. Budgets in absolute numbers** (µs per sample, ms per body, bytes per body), proven by each unit in
    side-by-side runs, with a cost ledger and a fixed drop order.
11. **SFD11. Variety and consistency are tests.** The audit moves into the repo with frozen look keys; scorecards are
    committed per version; each wave has floors that must beat the previous wave; the 30 forbidden combinations run
    over a sector sample on every merge.
12. **SFD12. Offline first.** Almost everything is checked with Core tests, the audit and TerrainPreview contact sheets.
    In-game checks are one scripted round per wave, at most two KSPs at once counting the owner's.
13. **SFD13. Solid bodies only.** Gas giants (SF-132), super-Earths (SF-165), rogue planets (SF-166) and ring-shadowed
    giants (SF-167) are out of this plan.
14. **SFD14. Archetypes are soft priors.** A named analogue (Titan-like, Io-like) shifts feature weights; palettes,
    ground sets, props and signatures are drawn from independent state variables on their own streams, and no named
    analogue holds more than 10 % of solid bodies.

## Architecture

### The state layer
- **Files:** `src/ProceduralGalaxies.Core/Surface/State/` (`PlanetState.cs`, plus one file per group: heat and tides,
  regime, volatiles and phases, climate and circulation, seasons, life gates, the system pass).
- **Plumbing:** `KspMapper.Map` → `MapBody` → `SurfaceGenerator.Generate(..., context)`; versions 1-4 ignore the
  context. `MapWorker` already runs the mapper, so globes get the state for free.
- **The system pass** runs once per system on generated data in fixed id order: tidal-heat gradients across a giant's
  moons, resonances, signatures without replacement among same-regime siblings, and the rule that no two siblings share
  a look (research 30 §8.3).
- **Cost:** O(1) per body; at most 1 ms per system under Mono.

### The feature registry: one file per feature
A sketch of one entry (C#, illustrative only; names are proposals):

```csharp
// src/ProceduralGalaxies.Core/Surface/Features/DeadLid/SF189BrightEjecta.cs
[Feature(189, "Bright ejecta blankets and ray-centred albedo units", Since = 5, Stage = Stage.ColourUnits,
         Band = Band.Landform, Signature = true, Cost = CostClass.Cap)]
internal sealed class SF189BrightEjecta : FeatureDef
{
    public override Eligibility Needs(in PlanetState s) =>
        s.Airless && s.UnitAgeGyr(0) < 1.0 ? Eligibility.Eligible : Eligibility.No;
    public override Tier Rarity(in PlanetState s) => s.IsDeadLid || s.IsDeadIce ? Tier.Uncommon : Tier.Rare;
    public override int[] Excludes => new[] { 59 };              // screening under thick air
    public override void Draw(in PlanetState s, ref FeatureStream r, FeatureWriter w)
    {
        w.Instance(r.UnitVector(), r.Range(0.05, 0.15), Scale.Length);   // centre and radius, scaled by the radius ratio
        w.Param("contrast", r.Range(0.15, 0.35), Scale.None);
    }
    public override ITerm Compile(FeatureRecord f, in FieldContext c) => new RayAlbedoTerm(f, c);
}
```

Each entry declares:
- **Prerequisites** (PS variables, regimes, other features) and **exclusions**, as code over `PlanetState`, mirroring
  the "Needs" and "With" lines of its research entry and the matrix of research 30 §6.
- **Rarity:** a tier among eligible bodies, plus the absolute share it expects, which the rarity ledger checks.
- **Seeded parameters:** drawn only from its own `FeatureStream`, each with a scaling kind (length, height, direction,
  none) so the generic `Scaled` works.
- **Contributions**, any of:

| Contribution | Interface | Read by |
|---|---|---|
| Height | `IHeightTerm` (stage, blend mode, bounding cap or lattice, `RawMin`/`RawMax`, probes, its declared change over a region: see the W6 notes) | `TerrainField.Raw` |
| Colour | `IColourTerm` (stage, mask) | `TerrainField.Evaluate`, so scaled textures, `MapWorker` globes and the ground map get it |
| Material | `IMaterialTerm` (ground family weights) | `TerrainField` material, ground shader |
| Biome | a category (existing ones reused, named per kind) and a priority | `TerrainField` biome chain |
| Ground map | `IGroundTerm` (sub-400 m detail: ripples, polygons, spiders) | `GroundMap` bake on workers |
| Scatter | `IScatterRule` (prop families, densities) | `ScatterRules`, `PGScatterMod` |
| Clouds and sky | `IAirContribution` (species, cover, form, haze, signatures) | `CloudLook`, `AtmosphereLook`, `ScatterSky` |
| Liquid | `ILiquid` (kind, level, colour) | `TerrainField` (painted), `SurfaceTextures` (ocean colour) |
| Glow | `IGlowTerm` (temperature, colour) | `TerrainField` glow, `PGGlowMod` |
| Timed activity | `IActivity` (class, schedule, emitter positions) | `ActivityLook`, the plume manager |

### Selection (deterministic)
1. Compute the state; draw the body character (busyness, dominant theme, contrast, relief character, palette family,
   mare fraction) on its own stream, skewed or bimodal (research 30 §8.2).
2. For every registered feature with `Since ≤ version`, evaluate eligibility and weight (tier × favours × archetype
   prior).
3. Roll each eligible feature on `Combine(bodyBase, "SF", number)`; a deterministic score orders the winners.
4. Walk winners by score (ties by SF number); skip a feature excluded by one already taken.
5. Trim to the busyness budget (about 3, 6 or 12 optional features); regime defaults such as the crater population do
   not count against it.
6. Take signatures (0-3) from the system pass; ensure no sibling shares an L3-v5 look.
7. Draw each selected feature's parameters on its own sub-stream into a `FeatureRecord`.

### Composition order and masks
Per vertex, version 5 and later:

| Stage | Height | Colour |
|---|---|---|
| 0 Substrate | `FieldContext`: continent value (`mk.C`), province weights and unit ages from the candidate cube map, climate coefficients, plate distances | — |
| 1 Base | base relief recipe per province, blended as a partition of unity (SF-01, SF-02, SF-04, SF-27) | palette per unit and province (SF-133) |
| 2 Constructs | belts, rises, shields, chasmata, coronae, basins; instances of one kind combine by max or min | feature colour units (maria, deposits, rays) |
| 3 Craters | crater populations per unit, morphology by gravity and material | crater colour, ejecta |
| 4 Fills and mantles | maria and lava plains, cryolava, lakes (fill to a level inside a mask), dune seas, ice sheets | weathering, slope and aspect (SF-134, SF-138) |
| 5 Overprints | scarps, wrinkle ridges, lineae, ridges | frost and caps (SF-83, SF-84) |
| 6 Liquids and life | — | painted liquids, then life tints |
| 7 Glow | — | glow by temperature (SF-51) |

- **Masks multiply:** each term's amplitude is intensity × region mask × eligibility. Height clamps (h_max(g), the
  slope cap) live inside each profile; the global `Bound` stays as today.
- **Legacy paths:** today's continents, ridged ranges, B3 features and B6 landforms keep running. A feature that
  replaces one declares it (`Replaces = Legacy.Volcanoes`), and the pipeline skips that legacy term when the feature is
  selected. Versions 1-4 never see the pipeline.
- **Marks:** a fixed-slot `FeatureMarks` struct (12 slots, assigned per body at compile time; the budget caps optional
  features at 12) replaces per-feature fields in `Marks`, so colour and biomes reuse height results without new
  fields and without allocation.
- **The candidate cube map** (research 30 §8.2): 6 × 32² texels, each listing the 2-4 province, unit or plate seeds
  that can matter there; a vertex computes exact distances to the union of its four texels' lists. Built in the
  constructor from the spec in fixed texel order, about 24 kB, under 1 ms.

### What each consumer gets
- **Ground map** (`GroundMap`, on workers): colour, materials and strata from `TerrainField` as today, plus `IGroundTerm`
  detail. `GroundMap.Version` is bumped by the integrator in a wave that adds ground terms.
- **Scaled textures** (`ScaledLooks`) and **galaxy-map globes** (`MapWorker`): sample `TerrainField`, so every colour
  contribution shows from orbit with no edits there.
- **Clouds, sky, haze** (wave 3): read a small stored cosmetic block (cloud species, form class, cover, optical depth,
  haze parameters, sky class) that `KspMapper` writes once the mapper is pinned.
- **Glow and activity** (wave 6): `ActivityLook` computes schedules from the `FeatureSet` and UT; `PGGlowMod` gets a
  per-body colour and a per-body activity cube map (6 × 32², R8) sampled by direction, so no vertex channel is needed.

### Files units add, and files only the integrator edits
- **A unit adds**, per SF entry: `src/ProceduralGalaxies.Core/Surface/Features/<Group>/SFnnn<Name>.cs` and
  `tests/ProceduralGalaxies.Core.Tests/Surface/Features/<Group>/SFnnn<Name>Tests.cs`; shared helpers for its group in
  `Features/<Group>/<Group>Common.cs`; pictures and its report under `test-output/surface-features/<wave>/<unit>/`.
- **The integrator owns:** `SurfaceGenerator.cs` (version, gates, style rules), `SurfaceSpec.cs`, `TerrainField.cs`
  and its partial files, `BiomeCategory` and the biome mask, `Persistence/BodySpecCodec.cs`,
  `tests/golden/sectors.txt`, the feature manifest `tests/golden/features.txt`, the scorecards and cost ledger in
  `tests/variety/`, and the docs.
- **Owned by one unit in its wave**, never two at once: `CloudLook.cs` (W26), `AtmosphereLook.cs` and `ScatterSky.cs`
  (W28), `Ksp/KspMapper.cs` (W25), `Pool/BodyReskinner.cs` (W29), `GroundLook.cs`, `GroundTextures.cs`, `Rocks.cs` and
  `ScatterRules.cs` (W34), `Pool/PGGlowMod.cs` and `unity/PGShaders` (W41).

## Versioning
- **`GeneratorVersion` never changes.** Nothing here touches star, system or orbit generation.
- **`SurfaceGenerator.Version`:** 5 (wave 1), 6 (wave 2), 7 (wave 4), 8 (wave 5). The integrator bumps the constant on
  the integration branch at the start of the wave; units declare `Since` equal to it. Right after the bump the
  integrator grows today's mapper pins: `dotnet run --project tools/ProceduralGalaxies.GoldenCheck -f net8.0 --
  --mapper-pins tests/pins/mapper-v<KspMapper.Version>.txt -write` adds the new surface version's blocks and refuses
  if any frozen line moved; then
  `mono tools/ProceduralGalaxies.GoldenCheck/bin/Release/net48/ProceduralGalaxies.GoldenCheck.exe --mapper-pins
  tests/pins/mapper-v<N>.txt` checks the file under Mono. Until that is done, `MapperPinTests` and the `--mapper-pins`
  check fail with MAPPER PINS INCOMPLETE. At the end of the wave the golden file is regenerated with `-write` under
  .NET and checked under Mono, and `GoldenCheck --validate` reports 0 problems.
- **Frozen once merged to `main`.** Until a wave merges, its features may change freely. After that, a change to a
  shipped feature is gated inside its own file (`if (version >= 7)`), and the old behaviour stays.
- **Pins.** Parked vessels keep the surface version they were parked with (`SurfacePins`). Wave 0 adds
  `mapperVersion` beside it in `PARKED/SYSTEM` (records without it read as mapper 5), so the wave-3 mapper change
  cannot move ground under them. A pin test regenerates the golden bodies at versions 1-4 (and each later shipped
  version) and asserts bit-identical digests.
- **`KspMapper.Version` 6** in wave 3 only: the stored cosmetic block and the effective obliquity in KSP's temperature
  curves. Parked systems pinned at mapper 5 regenerate through the old path.
- **Cosmetic versions:** `CloudLook` 3 and `AtmosphereLook.Rules` 3 (wave 3); `GroundLook`, `GroundTextures`,
  `GroundMap`, `GroundMacro` in the waves that change them; `Rocks`, `Pebbles` and scatter in waves 4-5; a new
  `ActivityLook.Version` 1 (wave 6). `PoolLayout.Version` does not change: no pool slot changes here.
- **Biomes** are appended only. The first bump that adds categories (wave 1) widens the mask to `long`, with a codec
  path that still reads old `int` masks and `IsValid` per version.

## Budgets
**Per vertex** (Mono, `TerrainField.Sample`, A/B against version 4 in the same interleaved run):

| Wave | Mean allowance | p99 allowance | Main spenders |
|---|---|---|---|
| 1 | +0.12 µs | +0.30 µs | the empty pipeline (≤ +0.02 µs, from wave 0), provinces and the cube map (W12), crater changes (W10, W11), dead-lid caps (W14) |
| 2 | +0.04 µs | +0.12 µs | cap-gated regime sets, measured on the regime-stratified body set |
| 4 | +0.06 µs | +0.12 µs | plates (W30), climate lookups (W29) |
| 5 | +0.03 µs | +0.06 µs | hydrology lookups (W35) |
| 0, 3, 6, 7 | 0 | 0 | cosmetic or plumbing only |
| **Total** | **+0.25 µs** | **+0.60 µs** | |

- The wave head splits the wave's allowance among its units before fan-out; unspent allowance returns to the pool.
- **The cost ledger** (`tests/variety/cost-ledger.txt`, integrator-owned) lists every FIELD and CAP item's measured
  cost and the work it removed. If a wave does not close, items drop in this order: the extra warp (SF-03), a 4th
  crater scale, derivative damping (SF-02), then province border width. The province map itself stays (it is the
  largest variety gain) and pays through the cube map.
- **Inside caps:** no new worst point above 6 µs (the mesa field is 5.3-5.7 µs in game today).

**Per planet:**
- `TerrainField` constructor ≤ 1 ms under Mono (it runs on the main thread in `TerrainPrep`).
- `Generate` ≤ +5 ms per body under Mono (it runs on the main thread on the `LoadNow` path).
- Map builds (the hydrology map, wave 5) ≤ 60 ms per body, on a worker only, never in `Generate` on the main thread.
- The system pass ≤ 1 ms per system.

**Memory per loaded body:** field-side arrays ≤ 64 kB (cube map, instance lists, lattices); the hydrology map
≤ 1 MB, freed when the body unloads; activity cube map about 6 kB; scaled and ground textures within today's
footprint (about 5.3 MiB per body at 2k) + 10 %.

**Map worker and tools:** `MapWorker` globe time and `GoldenCheck --bench-scaled` ≤ +15 %; `--bench-groundmap` strip
time ≤ +15 %; `GoldenCheck --validate` wall time (about 545,000 bodies) ≤ +30 %.

**How a unit proves it.** Its report carries: A/B mean and p99 deltas on the golden bodies and on the regime-stratified
set (min-of-N and median of five runs, one pinned core); the worst point of a cost walk through its caps; constructor
and `Generate` deltas; bytes per body from its array sizes; a `--bench-scaled` delta when it adds colour work. The
integrator rejects a unit over its allowance unless the ledger has room.

## Owner questions
Owner (2026-12-09): "recs fine": every question is answered as recommended.

| # | Question | Recommendation |
|---|---|---|
| SQ1 | Run all waves in one ultracode session, or wave by wave? | Wave 0 alone first (no visible change; you see the census, projected shares and the frozen keys). Then waves 1-2 in one run, 3-4 in the next, 5-7 last, with contact sheets between runs. |
| SQ2 | Life: per-system targets (L1 1 in 500 systems ... L5 1 in 25,000) or the oxygen split by host mass, when they conflict? | Targets win. Complex life mostly around K and G hosts. The wave-0 census reports expected sightings within a player's reach before wave 5 starts. |
| SQ3 | Venus-like looks: gate on insolation only, or add a look-only greenhouse temperature that differs from KSP's thermometer? | Insolation gate only. A second temperature would confuse players and code. |
| SQ4 | Re-read today's cold Venus-style decks and re-gate the Sulfur, Nitrogen and TigerStripes styles? | Yes, after before-and-after sheets (waves 1 and 3). Pinned saves are unaffected. |
| SQ5 | Regime shares, the rarity ladder and the anomaly rate | As research 30 §3.3 and §8.4: dead lids 40-60 %, active ice shells 5-10 % of icy bodies; anomalies about 1 in 1,000-5,000 bodies in all. |
| SQ6 | Point players to rare features and anomalies? | Only once a body is scanned: a line in the body information. No galaxy-map search in this plan. |
| SQ7 | Non-water liquids painted (no buoyancy), or a pool change for more ocean slots? | Painted. More ocean slots would be its own plan (a pool change). |
| SQ8 | Visual seasons (frost fringes, greening, spring jets)? | Static fringes in wave 4; time-varying tints in wave 6 only if the shader check shows them cheap. |
| SQ9 | Time compression for geological activity; plumes from orbit? | Episodes of days to months of KSP time; plume sprites from orbit only for plumes taller than about 5 % of the radius. |
| SQ10 | Four `SurfaceGenerator.Version` bumps (5-8), one per terrain wave? | Accept. |
| SQ11 | Particle budget and the scope of the biosignature readout | At most 8 emitters within 0.5-1 ms per frame; the readout is a line in the existing body information, no new window. |
| SQ12 | Systems without parked vessels change look after each wave | Accept, as with every earlier surface update. |

## Steps
The work is grouped into waves of units. Wave 0 is sequential on the integration branch. Later waves start with a head
(the version bump and, where listed, a head unit), fan out one worktree per unit, and end with integration.

**Every unit:**
- adds the files named by the convention above, for each SF entry it builds;
- passes the **feature contract tests** that wave 0 provides as a base class (`FeatureContract<T>`): eligibility never
  violated over 10,000 sampled states; same spec, same output; bodies at versions below `Since` bit-identical; heights
  inside `RawMin`/`RawMax` over 100,000 directions on 20 bodies; the 20 m continuity and slope walk through its probes;
  codec round trip and `Scaled`; no allocation per sample; 0 violations of the F rules it touches on the sector sample;
  its absolute share within tolerance of the rarity ledger;
- runs its **unit-specific tests** (listed below);
- writes **preview sheets** with TerrainPreview (`--feature SF-nnn`, before and after, from wave 0) to
  `test-output/surface-features/<wave>/<unit>/`;
- lists its **in-game checks** for the wave's batched round; units never launch KSP.

Sizes are code plus tests: S under 300 lines, M 300-800, L 800-1,500, XL over 1,500.

### Wave 0: foundation (sequential, no visible change)
| Unit | Content | Adds | Needs | Tests | Size |
|---|---|---|---|---|---|
| W1 Measurement | the audit in the repo; frozen L3-v4 key; collision-effective looks, same-look pairs, within-system repeats, per-class rows; Miller-Madow and Chao-Shen; a 1 M-body mode; descriptors (hypsometry, slopes, spherical-harmonic power to l = 32, OKLab colours); deterministic k-means clusters; NMI table | `tools/research/VarietyAudit/`; descriptor and key code in `Surface/Variety/`; `tests/variety/scorecard-v4.txt`; a reduced regression test | — | reproduces 836 / 292 / 1,710 / 7.0 % from the v4 sample | L |
| W2 Cost harness | interleaved A/B terrain bench against another build, pinned core, min-of-N and median; a regime-stratified set of 200 bodies at a chosen version; a cost walk through caps; constructor, `Generate`, `--validate` and globe timings | `GoldenCheck` sub-commands; `tests/variety/cost-v4.txt` | W1 | re-baselines version 4 | M |
| W3 Mapper pin | `mapperVersion` stored with parked systems and passed to regeneration; old saves read as 5 | plugin `Persistence/`; `KspMapper` version argument | — | golden systems with varied pool limits and the next mapper version give bit-identical pinned specs | M |
| W4 State layer | PS-01 to PS-28, SF-168 tides from big partners, the system pass, plumbing into `Generate`; a state census | `Surface/State/`; `GoldenCheck --state-census` | W2 | probe bodies land in their regimes (Mercury DL, Moon DL, Mars SL, Io HP, Europa IA-tidal, Callisto ID, Titan A5, Pluto A2); regime shares within §3.3; damped e; star and parent locks; partial pressures; Table A coverage; state identical under varied pool limits | XL |
| W5 Registry and selection | feature types and attribute, sorted registry, `FeatureSet` and codec node, selection (character, eligibility, tiers, budgets, exclusions, signatures), `FeatureContract<T>`, TerrainPreview `--feature` and before-and-after sheets | `Surface/Features/` core; `tests/golden/features.txt` | W4 | registry order unchanged by shuffled discovery; codec, `Scaled`, digest; budget trimming; no repeated look inside a system on stub features | XL |
| W6 Composition pipeline | version-gated stages, `FieldContext`, `FeatureMarks`, the candidate cube map, legacy replacement switches, bounds and probes from terms | `TerrainField` partial files | W5 | versions 1-4 bit-identical; cube map against brute force over 100,000 directions per golden body; no allocation; empty pipeline ≤ +0.02 µs mean | XL |
| W7 Rules and hooks | F1-F30 and Table A as data with a checker over a 20,000-system sample; cosmetic hook interfaces wired as no-ops into `GroundMap`, `CloudLook`, `ScatterRules`, `PGGlowMod` | `Surface/Rules/` | W6 | the v4 sample reproduces the audit's flags by rule; wiring changes no cosmetic output | L |
| W8 Wave-0 close | L3-v5 key frozen; version 4 re-baselined under it; rarity ledger; projected shares (regimes, archetypes, cloud and haze looks, hidden surfaces) on 1 M bodies; owner review sheet; `docs/determinism.md` rules for feature streams and registry order | reports under `test-output/` | W7 | golden files unchanged | M |

**Built:** 2026-12-10 to 2026-12-12 on `sf-integration`, one unit at a time (integration head dba9d2e, then the wave-0
close-out), not yet on `main`. Each unit had three adversarial reviews (determinism, physics, cost) and up to four fix
rounds; each merge re-ran the Core tests, the golden file under .NET and Mono, the plugin compile check (outputs
redirected, never into GameData) and every earlier unit's checks. At the close: 1,680 Core tests pass;
`tests/golden/sectors.txt` is unchanged against `main`; `SurfaceGenerator.Version` 4, `KspMapper.Version` 5,
`GeneratorVersion` 1; the legacy digests of versions 1-4 (v1 7617B673AB109F0B, v2 0908049312A4D31E, v3
AB860D8B627C3618, v4 D623EC9197E205C0) are equal under .NET and Mono and to the base before W6. Nothing a player sees
changes. Logs and censuses: `test-output/surface-features/wave0/<unit>/` and `.../wave0/integration/<unit>/`; the owner
review sheet: `test-output/surface-features/wave0/owner-review.md`.
- **W1 Measurement** (9b63562, fix ea8c955; merge eb7a005, integration 579cc66). `tools/research/VarietyAudit`;
  `Surface/Variety/` (frozen L1-L3 v4 keys, plug-in, Miller-Madow and Chao-Shen estimators, descriptor vector 1,
  deterministic k-means); `tests/variety/scorecard-v4.txt` with [reduced], [audit] and [1m] blocks;
  `VarietyRegressionTests`. The 2026-12-09 audit reproduces body for body: 835.8 / 292.0 / 1,710.3 / 7.0 %; 1 M bodies
  880.9 / 290.4 / 1,720.3 / 6.6 %. Descriptors and clusters are bit-identical under .NET and Mono. The 1 M run takes
  12 minutes and 7.8 GB (9.4 GB with `--v5`). Deviations: the frozen k = 64 cluster metric does not see the grey ball
  (31.8 % of bodies); orbit-only variants are reported beside it, and the owner chose orbit-only k = 64 as the
  headline (2026-12-13). The smallest large class counts classes with at least 100 same-look pairs (12.4, Moon/Sulfur).
- **W2 Cost harness** (7e573f4, 2c9a0f1, fix db20c77; merge 7a242f0). `GoldenCheck --cost-ab`, `--cost-cmd`,
  `--cost-set`, `--cost-serve`, the cost walk; `tests/variety/cost-v4.txt`. Version 4 under Mono: `Sample` 2.083 µs mean,
  2.825 p99 (golden bodies), 2.035 / 2.704 (the 200-body set); constructor 35.4 µs mean, 145 µs max; `Generate`
  8.81 ms mean; worst cost-walk segment 4.14 µs; globe 245.7 ms. With `--restarts 3` the harness resolves about
  0.01 µs, not the 0.005 µs first claimed, so a +0.02 µs check needs `--restarts 5` or more. Deviation: the set is
  stratified by the L1-v4 class (kind × style), not by regime; `CostSet.StratumOf` was never switched (below).
- **W3 Mapper pin** (e4892ee, fix ff36e83; merge ceeede9, integration ff7ea52). `mapperVersion` beside
  `surfaceVersion` in `PARKED/SYSTEM` and `MATERIALIZED` (records without it read as 5; a newer build's numbers are kept
  raw and only generation falls back to today's); `KspMapper` takes the version; `tests/pins/mapper-v5.txt`, 144 blocks
  (three pool limits, surface versions 1-4), bit-identical under .NET and Mono. Today's mapper file must cover every
  supported surface version (MAPPER PINS INCOMPLETE otherwise; see Versioning). The plugin's save code is
  compile-checked only.
- **W4 State layer** (c3edd1e, fixes d5298dd, b039455, 41fc796, 15a56c4; merge 31f2868). `Surface/State/` (PS-01 to
  PS-28, SF-168 partner tides, Table A rows, the system pass), the context into `Generate` (versions 1-4 ignore it),
  `GoldenCheck --state-census`. 102 rules are census assertions with 0 breaks on the reduced, audit and 1 M samples
  under both runtimes; 8 cannot be expressed yet (F8, F11, F13, F23, F29, F30, 5.2.4, 5.2.5). The probe bodies land as
  the row asks (Io, Enceladus and Titan at median rolls). Shares on 1 M bodies: DL 34.9 % (below 40-60 %; accepted by
  the owner 2026-12-13), SL 15.0 %, ML 2.0 %, EP+SQ+SG 9.1 %, HP 1.6 %, IA 9.0 % of icy bodies. System pass under
  Mono 0.041 ms mean, 0.24 ms p99 per system. Life tiers per system on 1 M: L1 1 in 484, L2 1 in 2,812, L3 1 in 1,004, L4 1 in
  6,883, L5 1 in 24,619. Physics fixes in review: Mars got plates 17 % of the time (now 0.4 %, the dry draw's 1 %
  slice), a size-free dead lid, a habitable-zone gate on past water, water past the runaway, dust only in its rows.
- **W5 Registry and selection** (3214500, fixes 66fb4e3, be066b8, 8bf98fa, 3bb5d9b, 76616ae; merge 09392b8).
  `Surface/Features/`: `[Feature]`, `FeatureDef`, the registry sorted by stage and SF number, `FeatureSet` and its codec
  node, the body character, eligibility, tiers, budgets, exclusions, signatures, themes and palettes by §6.1;
  `FeatureContract<T>`; `GoldenCheck --features-manifest`, `--feature-census`, `--feature-dump`; 35 stub features in
  GoldenCheck; TerrainPreview `--feature`; `tests/golden/features.txt` (0 Core features). Feature census on the audit
  sample: every check 0 except 3 look repeats in 2 young systems (stub coverage only). Selection under Mono 0.040 ms
  per system; a stored set 475 bytes per body on average. Table A A3 brine seeps are not a sea (Mars keeps its
  dichotomy and craters).
- **W6 Composition pipeline** (e347225, ed4e900, db0eac5, 6f0b523, 579dd4b, ba308e0, fix c24706f; merge c6eac5d,
  integration a95b3cb). `TerrainField` partial files: version-gated stages, `FieldContext`, `FeatureMarks` (12 slots),
  the `SiteSet` cube map (checked against brute force over 100,000 directions per golden body), legacy replacement
  switches, declared change bounds, levels from bounds (notes below), the lean height path. Composition census: 0 breaks
  on every rule (audit: 973,490 sample outputs; lean against general path 337,270 cases). The empty pipeline costs
  -0.002 µs under Mono (gate +0.02): accepted on that gate by the main session's ruling of 2026-12-12. The composed
  path's fixed costs (one height term +0.012-0.024 µs, one colour term +0.027-0.034, the general path +0.094, site sets
  +0.176, Mono) are the baseline wave 1 budgets against (`tests/variety/cost-ledger.txt`, [W6.baseline]); the bench
  prints them under its acceptance line. Carried into version 5 as frozen "today" cases, with no owner unit yet:
  TableA.lava-ponds 30,928, F1.lava-basin 861, S5.6.crater-floor 26, S5.2.lava-breach-sea 6, S5.2.lava-under-sea 3.
- **W7 Rules and hooks** (c67fe58, 8345409, 8ceb290, fix e102c80; merge 448ea39, integration e190dbc).
  `Surface/Rules/`: F1-F30 and Table A as data, `GoldenCheck --rule-check`; cosmetic hooks (`CosmeticHooks`, cached on
  the spec) wired as no-ops into `GroundMap`, `CloudLook`, `ScatterRules` and `PGGlowMod` (`GlowLook.For`). On the v4
  sample the checker reproduces the audit's flags by rule: 10,469 bodies (15.52 %), every flag explained; 46.0 % of
  bodies break at least one look rule. Cosmetic digests unchanged. Rule check 13.4 s (.NET) and 39.3 s (Mono) for
  20,000 systems, digest 0xBD11218AD884BBA9 on both. Deviations: F1.ocean keeps 109 breaks until W33's ice lid; water
  ice on a sublimation lag is an owner reading (1,888 bodies); the scaled lava glow (`Pool/ScaledLooks.cs`), the rock
  glow (`Pool/PGRockMod.cs`) and the sky (`AtmosphereLook`) do not go through the hooks yet.
- **W8 Wave-0 close** (906c5a1, fix 62f6e1b; merge 555bcde, integration dba9d2e). The frozen L3-v5 key (`LookKeyV5`,
  equal to L3-v4 at versions 1-4), `ProjectedAir` (frozen visibility thresholds, haze optical depth 0.05), the rarity
  ledger (`GoldenCheck --rarity-ledger`), VarietyAudit `--v5`, the contract's ledger, rules and visibility parts,
  `docs/determinism.md` rules for feature streams and registry order. Measurements on 1 M bodies: in "Row 0 in detail"
  under Test strategy, and on the owner sheet.
- **Close-out** (the commit after dba9d2e): `tests/variety/scorecard-v4.txt` gains the `keys5.*` and `base.*` lines of
  W8's 1 M run (the reduced check passes with and without `--v5`); the cost ledger applies the 2026-12-12 ruling (W6
  holds the plan's +0.02 µs, W10-W14 keep +0.10, the arms recorded as [W6.baseline]); `--bench-pipeline` names the
  plan's gate; research 30 §8.6 carries the measured cluster, sibling, twin and constructor rows; Test strategy says
  where Mono parity is checked.

**Before wave 1 fans out** (the wave-1 head, W9, with the integrator):
1. SFD2 is not built: `Generate` does not yet write the state into `SurfaceSpec` (regime, unit ages and resurfacing
   type, liquid, climate, life) or call selection, so no `FeatureSet` exists at any version, and `LookFactsV5.Of` reads
   regime, age, liquid and cloud as empty. W9 adds the fields with the bump to 5 (codec, `IsValid`, `Scaled`, digest);
   W10 the ages.
2. `FeatureContract<T>` lacks the 20 m continuity and slope walk through a term's probes and a "same spec, same
   output" check on the composed field (it checks record draws only). Add both before units use the base.
3. `CostSet.StratumOf` must return the regime, and the [set] blocks of `tests/variety/cost-v4.txt` be re-selected and
   re-measured (`CostHarnessTests` pins the set), since the wave budgets are proven on the regime-stratified set.
4. Owners for W6's frozen cases (proposed): the legacy lava lakes on rows that forbid ponds and the lakes above their
   basin or under the sea to W18 (SF-41 replaces the B6 lava lakes at version 6; W9 may gate them by Table A at 5);
   rayed-crater floors above their rims to W11; a liquid flag on fill terms, so dunes never stand on a stage-4 lake
   (F9), to W9, checked by W17 and W32; `FeatureMarks.Set` on a slot no term reserved to a contract check in W9.
5. Cosmetic hooks: the scaled lava glow and the rock glow through `GlowLook.For` (W41); the sky hook (W28).
6. Cost: the empty pipeline measured -0.002 µs, so the head may return its +0.02 reservation to W10-W14; letting the
   lean path cover colour-only legacy replacements (StylePalette, PolarCaps) saves about +0.026 µs per palette swap.

**Owner review (SQ1), accepted 2026-12-13** ("recs approved"): every recommendation on the review sheet stands. What
it fixes for later waves:
- Dead lids keep the research rule (dead below 0.027 W/m² at any size). 34.9 % of solid bodies is accepted; the §3.3
  band is reported for DL, not gated.
- The W8 visibility thresholds stay frozen (cloud 5 % cover, haze optical depth 0.05, liquid 1 %, glow 0.1, ΔE 0.02,
  relief 0.05 % of the radius, signature 0.2 % of the sphere; hidden at cover 0.9 or tholin depth 2). A10 at 85 % cover
  counts as not hidden; A5's CH4 clouds sit under the floor; sulfate, S8 and dust read as thin and visible.
- Moon/DL (44.6 collision-effective looks) is wave 1's main target: W14's dead-lid set, floor 70 on the reduced sample.
- A4's cold-N2 low clouds (10.4 % of bodies) are split in wave 3 (W26/W27) by cover, circulation form and tint, so the
  3 % cap holds.
- The headline cluster metric is orbit-only k = 64 (version 4: top 7 31.8 %, top 20 58.6 %), with the all-block k = 64
  metric printed beside it. Exit criterion 2's "top 7 descriptor clusters under 25 %" reads on the orbit-only metric.
- Flagged bodies in the ratchet table use the audit's measure (15.5 % at version 4, reproduced rule by rule by
  `--rule-check`). Every F rule is also reported on its own, with 0 breaks as its exit target.
- Mobile lids at 2.0 % and Venus never past-wet are accepted as they are.
- W16 adds a 10 kPa floor for frost-only Eroded cycles (435 bodies; 113 fall back to the impact theme).
- W9 or W13 adds a floor for Sulfurous on stagnant-lid planets: 150 K or 0.03 W/m².
- Water ice on a sublimation lag stays a reading (1,888 bodies); F18.waterIce is unchanged.
- The W7 defaults stand: dunes from 0.6 kPa, a blue sky when blue leads red by 15 %, strong banding at weight 0.5.
- The two brine-seep predicates stay separate under `check.brineSeepsAgree`; W9 may unify them on the row form.
- The life targets stand (per 300-body career: L4 about 1 in 78 careers, L5 about 1 in 279). Complex life still gets
  its own plan with the owner before W39.
- Anomaly rates are stated as shares of all solid bodies (1 in 2,000; 0.15 per career).
- Palette and busyness stay out of L3-v5 until SF-133 and SF-4 paint them.
- The 10-bit entropy target is measured as Miller-Madow on 1 M bodies (version 4: 6.14 bits).
- Still open: the just-noticeable descriptor difference for the twin and sibling targets, which the owner sets from
  contact sheets (version 4: sibling median 3.63, random pairs 3.78, nearest neighbour 1.01).

**In game:** passed 2026-12-13 on the test install SF-1 (`tools/ingame/sfwave0.py`, main 8a2edff against
sf-integration 3502568). Four vessels, one restored from a parked system, sit at their saved altitude in both builds
(difference 0 m, terrain grids bit-identical); save fields 10 of 10; a `mapperVersion = 6` hand-edit 8 of 8 (kept
through save and reload, regenerated at 5, ground unchanged); screenshots of glow, ground, clouds and scatter differ
only as much as two loads of one build do; no exceptions in either build; PQS quad time within main's spread between
sessions. Output: `test-output/surface-features/wave0/ingame-2026-12-12/`.

#### W6 notes: absolute levels follow declared bounds

Lava lakes and fresh rayed craters carry absolute levels read from today's ground at placement. On a composed field the
ground under them moves, so the levels must move too. Five review rounds showed that reading the composed ground cannot
do this safely: a lake must stay no higher above the lowest point of its rim than today's lake did, and a notch
narrower than the spacing of the readings (a pit, a graben or a small crater on the rim) is never found, however many
points are read. Round 4 left lava up to 461 m above such notches, and the denser search cost up to 2.5 ms per
constructor. So the levels no longer depend on readings. They follow bounds that the terms declare.

- **Contract.** Every `HeightTerm` implements `Change(region, low, high)`. It returns the least and greatest
  `Apply(h) - h` over every direction of a `TermRegion` (a circle, cap or annulus round a unit centre), for every height
  so far `h` in `[low, high]`, with any context. Every `SubstrateTerm` implements `MaxShift(region)`: the most it moves
  the continent value there.
- **The bound must be true.** It may be loose but never tight past the real change. The pipeline widens it to 0 where
  a region leaves the term's cap. `ChangeFromBounds` gives what the term's `HeightBounds` imply: always true, but blind
  to place. A term with instances (a crater population, a graben) culls them with `TermRegion.NearestChord`, which
  allows for the rounding of `sqrt(2 - 2 p·c)`.
- **The bound must be cheap.** No field reads and no allocation. Results must be deterministic on .NET and Mono.
- **Test hook.** `DeclaredChangeTests` checks each term type against its real change. It uses random and adversarial
  regions: rings through narrow bowls, grabens off the centre, twelve-crater populations, and floors at every depth.
- **Invariant.** The field adds the declared changes stage by stage into a bound of the composed ground less today's
  over a region (`GroundChange`). The bound covers:
  - substrate shifts, through the continents, the ranges (slope ≤ 6) and the plains that flatten them;
  - each replaced legacy term's range;
  - basins as a 0.5-1 contraction;
  - rayed craters as a pull toward their moved level.
- **How a lake moves.** With m the least change over the rim's ring (one caldera radius out) and the ring at 1.5
  radii, a lake moves by `min(0, m)`. It rises only when both rings and the whole caldera rose, and then by the least of
  those rises. So at every point of the rim, read or not, `level - composed rim ≤ today's level - today's rim`. The
  1.5-radius ring keeps the lake in a basin.
- **What happens after the move:**
  - The floor (seven points on both grounds) is read only to tell whether lava is left: a lake less than 1 mm over its
    floor, or under a raised floor, is removed.
  - On an ocean body a lake whose rim may drop below the sea is quenched.
  - Rayed craters re-read their pre-impact level (8 points) only where the bound says their rim circle moved.
  - Hot calderas read their share left (cosmetic) only where their caldera may have moved.
  - Where every declaration is 0 (identity terms, terms elsewhere), nothing is read and the levels are today's, bit
    for bit.
- **Consequences an author should know.** Over-lowering is the price, never lava above a breach:
  - A min, max, fill or scale term bounds its change by the whole range of heights, so one that reaches a rim drains
    the lake. Declare a tighter bound where the term can, for example a fill whose weight is 0 over the region.
  - An additive term that adds exactly `v` everywhere should declare `(v, v)`, so lakes move with it.
  - Replacing continents, craters or ranges, or a substrate shift, lowers or drains the lakes those ranges reach.
- **Cost.** These are Mono constructor times over the golden bodies with two lava lakes, on a quiet core. The identity
  and one-term arms read nothing: their max is 0.055 ms, the same as version 4 (0.052 ms). The sampled search before
  this design cost 0.75 ms here, and 0.21 ms with no level search at all. The site-sets arm max is 0.74 ms, the same
  as before any level search (0.74 ms); the site-set build is what costs.
- **Per-sample cost: the lean path.** A pipeline that replaces nothing and has no substrate (no substrate term, no site
  lookup) takes its heights on the lean path. That path is today's `Raw` statement for statement, with each stage's
  height terms called out of line, and it fills the context only at the first stage with terms. A field whose
  features only move heights samples through today's evaluation over those heights.
  - Tests (`LeanPathTests`) and the census rule W6.lean check that the lean path gives the general path's output bit
    for bit.
  - The one-term arm of `GoldenCheck --bench-pipeline` (core 15, quiet machine), Sample / Height / Sample with
    material, in µs:

    | Run | Mono | .NET |
    |---|---|---|
    | Empty and one-term arms only (`--arms 1,2`) | +0.012-0.015 / +0.014 / +0.014-0.017 | +0.001-0.003 / +0.004-0.005 / +0.009-0.011 |
    | All six arms, 1,000 directions | +0.021-0.024 / +0.014-0.017 / +0.019-0.026 | +0.004 / +0.012 / +0.014 |
    | All six arms, 4,000 directions | +0.013 / +0.018 / +0.017 | (not run) |

  - With all six arms interleaved, the lean path's own code goes cold between calls, and longer calls amortise that.
  - The thread's context costs about 0.003 µs; the rest is the stage tests, the frame and the term's call.
  - Substrate terms, site sets and replaced legacy terms take the general path. The identity arm, which has a
    substrate term, costs +0.09 µs on Mono; the site-sets arm costs +0.18 µs, part of it the terrain the substrate
    moves.

### Wave 1: every solid body (`SurfaceGenerator.Version` 5)
| Unit | SF | Needs | Unit-specific tests | Preview | Size |
|---|---|---|---|---|---|
| W9 Head | 115; style re-gating by state (Sulfur, Nitrogen, TigerStripes); the ridged-range gate handed to SF-188; biome mask to `long` | W8 | F18, F20, F25 flags at 0 on version 5; versions 1-4 unchanged | 64 bodies per affected style, before and after | M |
| W10 Age and craters | 05, 53, 61 | W9 | crater density by unit age; at most 3 mesh scales, a 4th only above 243 km KSP radius; ghost craters only on resurfaced units | 64 airless Moon and Rocky bodies | L |
| W11 Crater shapes and basins | 54, 55, 56, 57, 59, 62 | W10 | rock and ice transitions (15 km × 1.62/g; 4 km × 1/g); basin rate by radius and age; screening under thick air (F29) | 16 bodies by gravity class | L |
| W12 Provinces and base relief | 01, 02, 03, 04, 27 | W9 | partition-of-unity seams: no step over the slope limit on walks across triple junctions; province counts skewed by busyness | 32 bodies, plus 4 junction close-ups | XL |
| W13 Palettes and weathering | 117, 133, 134, 138, 139, 141 | W12 | airless hue within the real range; NMI(regime, palette family) ≤ 0.6; occupied OKLab cells up | 64 bodies across kinds | M |
| W14 Dead-lid set | 20, 21, 24, 44, 98, 113, 163, 189, 190, 191, 192 | W11, W13 | bimodal mare shares; maria against scarps anti-correlated; cold-trap ice only below 2° obliquity to the star; DL collision-effective looks ≥ 70 on the reduced sample | 64 DL bodies | L |
| W15 Mountains | 188, 25, 26 | W12 | mountain sources per regime; h_max(g) and the slope cap; no ridged ranges on DL bodies without a source | 32 bodies by regime | M |
| W16 Cold volatiles and hemispheres | 83, 94, 95, 96, 97, 135, 136, 137, 156, 157, 162 | W13 | airless volatile stability; effective volatile atmosphere; N2 retention; no cold-world look above 3 % | 64 icy bodies | L |
| W17 Wind and aeolian | 08, 63, 64, 65, 66, 67, 68, 69, 70, 147, 154, 193, 195 (static fans and spiders) | W9 | one wind direction per feature; no repeat of fine patterns inside a cap (cap-local coordinates); dunes only where F9 allows; ground-map terms | 16 Mars-like and desert bodies, 4 ground zooms | L |

**Built:** not yet. **In game:** not yet (six bodies from orbit and the ground: dead-lid rock, dead-lid moon, icy moon,
nitrogen world, Mars-like, desert; PQS quad time against version 4; the ground map; a vessel pinned at version 4
stays put).

### Wave 2: regimes (`SurfaceGenerator.Version` 6)
| Unit | SF | Needs | Unit-specific tests | Preview | Size |
|---|---|---|---|---|---|
| W18 Heat-pipe set | 23, 40, 41, 48, 158 | W10 | heat-pipe share 1-5 % after damping; no craters on HP units (F22); plume rings from v²/2g scaled by the radius ratio; paterae through a lattice at constant cost | 16 HP bodies, night side | L |
| W19 Episodic and Venus-like | 22, 42, 45, 46, 153, 200 | W11 | the A12 gate (insolation or dry, sulfur, P, oxidising air); tesserae only on old units; measured Venus-like share | 16 bodies, deck off | L |
| W20 Stagnant-lid volcanism and rifts | 17, 18, 19, 29, 35, 36, 39, 43 | W12 | shields under h_max(g); calderas by regime; the B3 volcano path replaced at version 6 | 32 SL bodies | L |
| W21 Active ice shells | 99, 100, 101, 102, 103, 105, 106, 107, 108 (static fallout), 159 | W10 | IA share 5-10 % of icy bodies; flexing features only on IA-tidal (F22); cycloids continuous | 32 IA bodies | L |
| W22 Dead ice shells | 58, 104, 109, 110, 160, 161 (static fans), 194 | W11 | palimpsests only on old icy units; faculae only with past brine | 32 ID bodies | M |
| W23 Hot and exotic rock | 116, 148, 149, 150, 151, 152 | W13 | the melt rule T(θ) against the solidus; glow only for silicate or carbonatite lava at 800 K or more; carbon-theme exclusions (F26) | 16 hot bodies, day and night | M |
| W24 Anomalies | 198, 199; the anomaly roll, on its own stream, that sets the extremes of SF-17, 24, 35, 41, 102, 109 and 192 now, and flags that SF-187 (wave 4) and SF-49 (wave 6) read when they arrive | W14, W18, W20, W21, W22 | anomaly rates within ±30 % of research 30 §8.4 on 1 M bodies; combined 0.02-0.1 % | every anomaly, 4 each | M |

**Built:** not yet. **In game:** not yet (Io-like, Europa-like, Venus-like and a shield-volcano world from orbit and
the ground; quad time at the busiest caps).

### Wave 3: air (`CloudLook` 3, `AtmosphereLook.Rules` 3, `KspMapper.Version` 6)
| Unit | SF | Needs | Unit-specific tests | Preview | Size |
|---|---|---|---|---|---|
| W25 Head: mapper 6 | the stored cosmetic block; effective obliquity (PS-18) in KSP temperature curves; the old mapper path for pinned systems; the rules-3 sky upgrade (regenerate from the system, or keep old skies) | W8 | pinned specs bit-identical under the next mapper (`tests/pins/mapper-v5.txt` unchanged); shipping mapper 6 needs `--mapper-pins tests/pins/mapper-v6.txt -write` (`MapperPinTests` requires a file for today's mapper), checked under Mono; `KspValidator` passes; `--validate` 0 | — | L |
| W26 Cloud regimes | 118, 119, 130, 131, 183, 184 | W25 | Table A coverage; cover against cycle strength inside each regime (Spearman ≥ 0.6); F5, F6, F15, F17; no cloud look above 3 % | 64 bodies with air | L |
| W27 Circulation | 120, 121, 122, 123, 185 (clouds), 201, 202 | W26 | jets N ≈ ½√(aΩ/U) on Earth and Jupiter inputs; F10-F12; locked circulation only when star-locked | 32 bodies by rotation | M |
| W28 Hazes and sky | 124, 125, 129 | W25 | F7, F8, F14; haze depth continuous; star weighting applied once | 32 skies | M |

**Built:** not yet. **In game:** not yet (six atmospheres with EVE and Scatterer installed; a vessel parked at mapper 5
stays put after mapper 6; a seasonal moon's temperature curve).

### Wave 4: climate, plates, liquids (`SurfaceGenerator.Version` 7)
| Unit | SF | Needs | Unit-specific tests | Preview | Size |
|---|---|---|---|---|---|
| W29 Head: climate and frames | 06, 07, 84 (static), 143, 144, 185 (rain shadow); `BodyReskinner` sets `initialRotation` from the stored orbit (+x faces the parent or star at epoch) | W25 | the frame convention; eyeball only when the night side freezes; climate field continuous | 16 locked worlds | L |
| W30 Plates and belts | 09, 10, 11, 12, 13, 14, 15, 16, 37, 38 | W29, W15 | plates only on ML or SQ with water (F23); boundary blends seam-free; arcs favour stratovolcanoes | 32 ML bodies | XL |
| W31 Continents and oceans | 28, 30, 31, 32, 145, 146, 187 | W30 | no continent layout above 35 % of continental worlds; ocean slots still validate; land fraction × fragmentation map | 32 wet worlds | L |
| W32 Painted liquids | 33, 34 (cosmetic), 78 (stage 1), 114, 155 | W29, W26 | partial-pressure windows; one dominant liquid (F27); painted water only up to 340-350 K | 32 bodies with liquids | M |
| W33 Ice sheets and caps | 85, 86, 87, 88 (stage 1), 90 | W29 | ice sheets by local climate (Earth-like inputs give polar sheets); F19 | 16 cold wet worlds | M |
| W34 Ground families and props | 140, 142 | W29 | ≥ 100 ground family sets; NMI(regime, ground set) ≤ 0.6; texture bake time | ground zooms on 8 bodies | L |

**Built:** not yet. **In game:** not yet (the star overhead at the substellar longitude on a locked planet and the
parent overhead on a locked moon, UNVERIFIED until then; ocean colour near the surface, UNVERIFIED for Laythe's
material; painted lakes; ground close-ups; quad time).

### Wave 5: water cycle and life (`SurfaceGenerator.Version` 8)
| Unit | SF | Needs | Unit-specific tests | Preview | Size |
|---|---|---|---|---|---|
| W35 Hydrology | 71, 72, 73, 74, 75, 76, 77, 79, 80, 81 | W31 | the map routes on the continent noise only (unchanged by craters, amplitude and sea level); fixed cell order; ≤ 60 ms on a worker; never on the main thread | 16 wet worlds, river close-ups | XL |
| W36 Lakes, karst, sediments | 78 (stage 2), 82, 111, 112, 196 | W35 | lakes at spill levels; evaporites only where lakes dry; karst only with a liquid now or before | 16 bodies | M |
| W37 Periglacial and glacial | 47, 60, 88 (stage 2), 89, 91, 92, 93 | W35, W33 | forms only with ground ice and seasons; ramparts only with ground ice | 16 cold bodies, ground zooms | M |
| W38 Life gates and microbes | 164, 169, 170, 171, 172, 173, 174, 175 | W32 | gates in order; L1-L5 counts against the targets you approve; abiotic oxygen by host mass; F28 | every life world in the sample | M |
| W39 Plants, reefs, fire | 176, 177, 178, 179 (static), 180, 181, 197 | W38, W34 | plants only in the habitable band of star-locked worlds; cloud cap on L4 and up so land shows; reefs only with marine complex life | every L3-L5 world in 1 M bodies | L |

**Built:** not yet. **In game:** not yet (rivers on one wet world; one L4 world close up; worker time and memory while a
system loads).

**Before W39 (owner, 2026-12-09):** complex life gets its own detailed plan, made with the owner when the build reaches
it: "if we get there, lets plan complex life in greater detail WHEN it comes to that". W38 (gates and microbes) may go
ahead as planned; W39 and anything beyond microbial life wait for that plan.

### Wave 6: activity (cosmetic; shader bundle rebuild)
| Unit | SF | Needs | Unit-specific tests | Preview | Size |
|---|---|---|---|---|---|
| W40 Schedules | 49, 50, 52; `ActivityLook` | W8 | schedules exact at UT 1e12 s; classes as research 30 §7; no height depends on time (F30) | timelines, not pictures | M |
| W41 Glow and activity map | 51; per-body glow colour and activity cube map in `PGGlowMod`; bundles rebuilt with Unity 2019.4.18f1, never while KSP runs | W40 | the activity map matches the vent list; colour by temperature | night sides of 8 bodies | L |
| W42 Plume manager | emitters from feature positions (at most 8, 0.5-1 ms per frame) and sprites from orbit; timing of SF-41, 108, 161, 195 | W40 | emitter selection deterministic for a given camera position | — | L |
| W43 Time-varying air | 126, 127, 128, 186; the cloud shader's coverage threshold as a uniform; seasonal tints if SQ8 says yes | W40, W26 | the threshold reproduces the baked coverage at the base value | — | M |

**Built:** not yet. **In game:** not yet (glow toggling on an Io-like and a Venus-like world; plumes and frame time;
particles under the moving root, UNVERIFIED; a dust-storm season).

### Wave 7: discovery
| Unit | SF | Needs | Unit-specific tests | Preview | Size |
|---|---|---|---|---|---|
| W44 Discovery | 182; a scanned body's signatures and anomalies as a line in the body information; biome names per kind; UI copy per `docs/ui/ui-design.md` §11 | W39, W43 | readout text for every signature and anomaly; biome names letters and spaces only | — | M |

**Built:** not yet. **In game:** not yet (the readout on three bodies).

44 units in all: 8 in wave 0, 36 in waves 1-7. 198 SF entries are assigned (SF-78 and SF-88 in two stages); SF-132 and
SF-165 to SF-167 are out of this plan.

## Test strategy
- **Core tests** (`dotnet test`): the feature contract tests and each unit's own tests; the state layer's probe bodies
  and census shares; the registry, codec and selection tests; the pipeline's pin test for versions 1-4 and every
  shipped version. The Core test project targets net8.0 only, so the tests run under .NET; Mono parity is checked by
  `GoldenCheck` built for net48 and run under Mono beside its .NET build: the golden file, the mapper pins, the
  legacy digests of versions 1-4, the feature manifest, and the state, feature and rule-check censuses and the rarity
  ledger, whose digests must match between the runtimes (wave 0 ran all of these on every merge).
- **Consistency:** F1-F30 and the Table A coverage test over a 20,000-system sector sample on every merge; the probe
  bodies land in their intended rows; partial-pressure unit tests per species.
- **Determinism:** the golden check under .NET and Mono (`dotnet run --project tools/ProceduralGalaxies.GoldenCheck -f
  net8.0 -- tests/golden/sectors.txt` and its Mono twin); units, which cannot match the committed file mid-wave, write
  it to a scratch path under .NET and check that under Mono; the integrator regenerates the committed file with
  `-write` and runs `--validate` (0 problems).
- **Variety regression:** `tests/variety/scorecard-v<N>.txt` committed per surface version. A reduced run (a few
  thousand bodies, under a minute) runs on every merge and fails below the wave's floors; the full run (1 M bodies,
  about 6-7 minutes on 32 threads) runs at the end of every wave. Floors ratchet: no row may fall below the previous
  wave without your approval.

| After wave | Same-look pairs per 1,000 (L3-v5) | Collision-effective looks | Smallest class ≥ 2 % of bodies | Flagged bodies | Other floors |
|---|---|---|---|---|---|
| 0 (baseline) | 1,710 (L3-v5 = L3-v4) | 292 | 12.4 (Moon/Sulfur); kind × regime 44.6 (Moon/DL) | 15.5 % (measured) | census shares within §3.3 tolerances; wave-0 measurements below the table |
| 1 | ≤ 600 | ≥ 830 | ≥ 40 | ≤ 8 % | 0 repeated looks inside a system; airless bodies with no feature visible from orbit < 20 % |
| 2 | ≤ 200 | ≥ 2,500 | ≥ 70 | ≤ 2 % | DL collision-effective ≥ 70 |
| 3 | ≤ 150 | ≥ 3,300 | ≥ 70 | ≤ 1 % | hidden surfaces < 12 %; no cloud or haze look above 3 %; covered bodies ≥ 50 |
| 4 | ≤ 80 | ≥ 6,200 | ≥ 90 | ≤ 0.7 % | visible liquids ≥ 2 % |
| 5 | ≤ 50 | ≥ 10,000 | ≥ 100 | < 0.5 % | every target of research 30 §8.6 |

Row 0 in detail (W8). The L3-v5 baseline equals L3-v4 (version 4 re-baselined under L3-v5; `LookKeyV5Tests` pins it
on the reduced sample, and `tests/variety/scorecard-v4.txt` holds the `keys5.*` and `base.*` lines of every block):
- audit: 292.0 collision-effective looks, 1,710.3 same-look pairs per 1,000, 835.8 entropy-effective looks (plug-in;
  861.5 Miller-Madow), 7.0 % of systems repeating a look;
- 1 M: 290.4 / 1,720.3 / 880.9 plug-in (884.1 Miller-Madow) / 6.6 %.

Wave-0 measurements (W8, the planet state projected onto version 4 surfaces, 1 M bodies):
- smallest kind × regime class: Moon/DL 44.6 collision-effective looks; dead lid 68.1;
- smallest (kind, regime, 50 K) cell 21.3 (8 of 34 cells under 30);
- top projected air look 10.4 % (N2 low clouds, A4), the only look above 3 %;
- projected hidden surfaces 1.5 %;
- covered bodies 371 collision-effective looks (v4 key) / 537 (projected).

- **Contact sheets for your review** (TerrainPreview): per wave, 64 random bodies per kind at the old and new version,
  the 16 closest pairs, each unit's feature sheet and each anomaly; written to
  `test-output/surface-features/<wave>-<date>/` with an index of what to look at.
- **In game:** one scripted round per wave (`tools/ingame/sfwave<N>.py`, in the style of the existing step scripts):
  results JSON and pictures under `test-output/surface-features/`, `KSP.log` scanned for exceptions, PQS quad time,
  and a parked-vessel round trip in every wave that bumps a version. A copy of the Almost-Stock test install
  (`SurfaceFeatures-1`), never your saves. At most two KSPs at once counting yours; never built into while it runs;
  you are asked before a KSP you use is restarted.
- **Not automatable:** taste. The sheets, and a short playtest per wave if you want one.

## The ultracode session
### Phases
1. **Foundation** (wave 0): W1 to W8 one after another on the integration branch `sf-integration`, each reviewed by
   the three lenses below before the next starts. Ends with your review of the census and projected shares (SQ1).
2. **Head** (each later wave): the integrator bumps the version; after a `SurfaceGenerator.Version` bump it runs
   `dotnet run --project tools/ProceduralGalaxies.GoldenCheck -f net8.0 -- --mapper-pins
   tests/pins/mapper-v<KspMapper.Version>.txt -write` (adds the new surface version's blocks, refuses if any frozen line
   moved) and checks the file under Mono with `mono .../ProceduralGalaxies.GoldenCheck.exe --mapper-pins
   tests/pins/mapper-v<N>.txt` (until then `MapperPinTests` and the `--mapper-pins` check fail with MAPPER PINS
   INCOMPLETE). It then runs the head unit if the wave has one, writes the wave's unit specs (SF list, allowance, owned
   files, base commit) and refreshes the reduced regression baseline.
3. **Fan-out:** one agent per unit in its own worktree (`isolation: 'worktree'`), branch `sf/W<n>-<name>` from the
   integration head; a unit starts when every unit it needs has merged.
4. **Adversarial review per unit:** three reviewers, each told to refute: determinism and versions; physics and
   consistency; cost and budget. Any refutation with a concrete failing case blocks the merge. Up to two fix rounds;
   a unit still refuted is left out of the wave and logged, with its SF entries listed as deferred.
5. **Integration:** one merge at a time in unit order (dependencies first): merge, append requested biome categories
   and legacy gates, regenerate the feature manifest, run the full Core tests under .NET and Mono, the rule checker,
   the pin test, the reduced variety run and the A/B bench against the previous merge. A merge that breaks a floor or
   the allowance is reverted and sent back to its unit once.
6. **Audit and regressions** (end of wave): the full 1 M-body audit and scorecard against the floors; the cost ledger
   against version 4; `--validate`; the golden file regenerated and checked under Mono; contact sheets.
7. **Owner list:** the sheets to look at, the batched in-game checks (run afterwards by the main session, one KSP at a
   time), deferred entries with reasons, and any owner question the wave raised. The wave's pull request to `main` waits
   for you.

### The unit agent's contract
- **Gets:** this plan's wave table row, the research 30 entries for its SF numbers (and §3, §5, §6 rows they touch),
  its allowance, the files it owns, the base commit, and the output folder.
- **Must:** add only its files (shared-file needs go in its report); pass the contract and unit tests under .NET and
  Mono; run the scratch golden parity check, the A/B bench and the cost walk; write its sheets; commit on its branch.
- **Must not:** edit integrator-owned files, bump versions, launch KSP, build into any GameData folder, copy code from
  GPL or LGPL mods, read Parallax or the owner's Looks-Volumetric files.
- **Returns** (schema in the sketch): branch, commit, SF entries built and deferred with reasons, test results, cost
  numbers, sheet paths, in-game checks, shared-file requests.

### Workflow script sketch
Plain JavaScript for the Workflow tool, one run per wave or pair of waves (SQ1). Prompts are abbreviated.

```js
export const meta = {
  name: 'surface-features-waves',
  description: 'Build waves of the surface features plan: units in worktrees, adversarial review, integration, audit',
  whenToUse: 'After the owner accepts docs/surface-features-plan.md; pass the waves to run in args',
  phases: [
    { title: 'Foundation', detail: 'wave 0: W1-W8 one after another on sf-integration' },
    { title: 'Head', detail: 'version bump, head unit, unit specs' },
    { title: 'Units', detail: 'one worktree agent per unit, started when its dependencies have merged' },
    { title: 'Review', detail: 'three refuting reviewers per unit, then fixes' },
    { title: 'Integrate', detail: 'one merge at a time, full checks after each' },
    { title: 'Audit', detail: '1 M-body audit, floors, cost ledger, goldens under .NET and Mono' },
    { title: 'Owner list', detail: 'sheets, batched in-game checks, deferred entries, questions' },
  ],
}

// args: { repo, integration: 'sf-integration', out, foundation: [unit...], waves: [{ id, version, head, units, floors }] }
// unit: { id: 'W14', name, sf: [20, 21, ...], needs: ['W11', 'W13'], owns: [], allowance: { meanUs, p99Us } }

const UNIT_RESULT = {
  type: 'object',
  properties: {
    unit: { type: 'string' }, branch: { type: 'string' }, commit: { type: 'string' },
    built: { type: 'array', items: { type: 'number' } },
    deferred: { type: 'array', items: { type: 'object', properties: { sf: { type: 'number' }, reason: { type: 'string' } }, required: ['sf', 'reason'] } },
    testsPassed: { type: 'boolean' },
    cost: { type: 'object', properties: { meanUs: { type: 'number' }, p99Us: { type: 'number' }, worstCapUs: { type: 'number' }, ctorMs: { type: 'number' }, generateMs: { type: 'number' }, bytesPerBody: { type: 'number' } }, required: ['meanUs', 'p99Us', 'worstCapUs', 'ctorMs'] },
    sheets: { type: 'array', items: { type: 'string' } },
    inGameChecks: { type: 'array', items: { type: 'string' } },
    sharedFileRequests: { type: 'array', items: { type: 'string' } },
  },
  required: ['unit', 'branch', 'commit', 'built', 'deferred', 'testsPassed', 'cost'],
}
const VERDICT = {
  type: 'object',
  properties: {
    refuted: { type: 'boolean' },
    issues: { type: 'array', items: { type: 'object', properties: { severity: { type: 'string' }, file: { type: 'string' }, failingCase: { type: 'string' }, fix: { type: 'string' } }, required: ['severity', 'failingCase'] } },
  },
  required: ['refuted', 'issues'],
}
const MERGED = { type: 'object', properties: { ok: { type: 'boolean' }, commit: { type: 'string' }, problems: { type: 'array', items: { type: 'string' } } }, required: ['ok', 'problems'] }
const AUDIT = { type: 'object', properties: { pass: { type: 'boolean' }, rows: { type: 'array', items: { type: 'object' } }, sheets: { type: 'array', items: { type: 'string' } } }, required: ['pass', 'rows'] }

const LENSES = [
  { name: 'determinism', ask: 'Show a case where this unit changes output at surface versions 1-4 or for another feature, breaks .NET/Mono parity (Math.Pow, Sin, unordered sums, discovery order), shares a stream, allocates per sample, or edits a file it does not own.' },
  { name: 'physics', ask: 'Check every gate, size and rate against research 30 (sections 3, 5, 6 and its entries). Show a body state where the feature appears against an F rule or a needs line, or a number that disagrees with the cited source.' },
  { name: 'cost', ask: 'Re-run the A/B bench and the cost walk yourself. Show a vertex, body or map build over the allowance, or main-thread work the plan puts on a worker.' },
]

const unitPrompt = (u, w) => `Build unit ${u.id} (${u.name}) of docs/surface-features-plan.md, wave ${w.id}, SF ${u.sf.join(', ')}. ` +
  `Branch sf/${u.id} from ${args.integration}. Allowance ${u.allowance.meanUs} us mean, ${u.allowance.p99Us} us p99. ` +
  `Follow "The unit agent's contract". Pictures and report to ${args.out}/wave${w.id}/${u.id}/.`
const reviewPrompt = (u, r, l) => `Try to refute that unit ${u.id} (branch ${r.branch}, commit ${r.commit}) is ready to merge. ` +
  `${l.ask} Set refuted only with a concrete failing case. Do not edit files.`
const fixPrompt = (u, r, issues) => `Check out ${r.branch} and fix these review findings for ${u.id}, then re-run every check: ${JSON.stringify(issues)}`
const mergePrompt = (u, r, w) => `In the ${args.integration} worktree, merge ${r.branch} for ${u.id} (wave ${w.id}). Apply its shared-file requests, ` +
  `regenerate the feature manifest, run the Core tests under .NET and Mono, the rule checker, the pin test, the reduced variety run ` +
  `against floors ${JSON.stringify(w.floors)} and the A/B bench. Revert the merge if any fails.`

async function reviewAndFix(u, w, first) {
  let r = first
  for (let round = 0; r && round <= 2; round++) {
    const votes = (await parallel(LENSES.map(l => () =>
      agent(reviewPrompt(u, r, l), { label: `${u.id} ${l.name}`, phase: 'Review', schema: VERDICT, effort: 'high' })))).filter(Boolean)
    const blocking = votes.filter(v => v.refuted).flatMap(v => v.issues)
    if (!blocking.length) return r
    if (round === 2) { log(`${u.id}: still refuted after two fix rounds; left out of wave ${w.id}`); return null }
    r = await agent(fixPrompt(u, r, blocking), { label: `${u.id} fix ${round + 1}`, phase: 'Units', isolation: 'worktree', schema: UNIT_RESULT })
  }
  return r
}

let mergeQueue = Promise.resolve()
function enqueueMerge(u, r, w) {                      // merges run one at a time, in arrival order
  const job = mergeQueue.then(() => agent(mergePrompt(u, r, w), { label: `merge ${u.id}`, phase: 'Integrate', schema: MERGED }))
  mergeQueue = job.catch(() => null)
  return job
}

async function runWave(w) {
  phase('Head')
  if (w.head) await agent(`Run the head of wave ${w.id}: bump SurfaceGenerator.Version to ${w.version} if listed, run ${w.head}, write unit specs.`,
    { label: `head ${w.id}`, phase: 'Head' })
  const gate = {}                                     // unit id -> promise of its merge (null if left out)
  for (const u of w.units) { let open; gate[u.id] = { p: new Promise(res => { open = res }), open } }
  const results = await parallel(w.units.map(u => async () => {   // barrier: the audit needs every unit settled
    try {
      const deps = await Promise.all(u.needs.filter(n => gate[n]).map(n => gate[n].p))
      if (deps.some(d => !d || !d.ok)) { log(`${u.id}: skipped, a dependency did not merge`); return null }
      const built = await agent(unitPrompt(u, w), { label: u.id, phase: 'Units', isolation: 'worktree', schema: UNIT_RESULT })
      const ready = built && built.testsPassed ? await reviewAndFix(u, w, built) : null
      const merged = ready ? await enqueueMerge(u, ready, w) : null
      gate[u.id].open(merged)
      return { unit: u.id, result: ready, merged }
    } catch (e) { gate[u.id].open(null); return null }
  }))
  phase('Audit')
  const audit = await agent(`Wave ${w.id} audit: 1 M-body variety audit, scorecard against ${JSON.stringify(w.floors)}, cost ledger against version 4, ` +
    `--validate, golden file regenerated (-write) under .NET and checked under Mono, contact sheets to ${args.out}/wave${w.id}/.`,
    { label: `audit ${w.id}`, phase: 'Audit', schema: AUDIT, effort: 'high' })
  return { wave: w.id, units: results.filter(Boolean), audit }
}

phase('Foundation')
for (const u of args.foundation || []) {               // wave 0: strictly one after another
  const built = await agent(unitPrompt(u, { id: 0 }), { label: u.id, phase: 'Foundation', schema: UNIT_RESULT })
  const ready = built && built.testsPassed ? await reviewAndFix(u, { id: 0 }, built) : null
  if (!ready || !(await enqueueMerge(u, ready, { id: 0, floors: {} })).ok) { log(`${u.id} failed; stopping before later waves`); return { stoppedAt: u.id } }
}

const done = []
for (const w of args.waves || []) {
  const r = await runWave(w)
  done.push(r)
  if (!r.audit || !r.audit.pass) { log(`wave ${w.id} missed its floors; stopping for the owner`); break }
}

phase('Owner list')
const list = await agent(`Write the owner review list for waves ${done.map(d => d.wave).join(', ')} to ${args.out}/owner-review.md: ` +
  `sheets to look at, batched in-game checks (one KSP at a time, at most two counting the owner's), deferred SF entries with reasons, open questions.`,
  { label: 'owner list', phase: 'Owner list' })
return { waves: done, ownerList: list }
```

- Within a wave, units run in parallel up to the tool's 16 agents; each unit has at most three reviewers at once.
- The `parallel` over units is the one barrier: the wave audit needs every unit settled. Inside it, a unit waits only
  for the merges it needs, not for the whole wave.
- In-game checks are not run inside the workflow: they need one KSP at a time, and you may be running one.

## Exit criteria
1. **Coverage:** at least 180 of the 198 in-scope SF entries built and merged; each of the rest listed with a reason.
2. **Variety** (1 M bodies, L3-v5): at most 50 same-look pairs per 1,000 random bodies; at least 10,000
   collision-effective looks; 0 systems with a repeated look; every class holding 2 % of bodies at 100 or more; top
   look under 0.25 %; top 7 descriptor clusters under 25 %; NMI(regime or archetype, any downstream choice) at most
   0.6; no cloud or haze look above 3 %; airless bodies with no feature visible from orbit under 10 %; hidden surfaces
   under 10 %; visible liquids at least 3 %; a 300-body career meets about 5 rare and 1-2 very rare features.
3. **Consistency:** under 0.5 % of bodies flagged; 0 violations of F1-F30; every sampled body matches a Table A row;
   the probe bodies land in their intended rows.
4. **Cost:** A/B against version 4 at most +0.25 µs mean and +0.6 µs p99; no point inside caps above 6 µs; the
   constructor at most 1 ms; `Generate` at most +5 ms per body; hydrology at most 60 ms per body on a worker;
   `--validate` at most +30 % wall time; globes and scaled textures at most +15 %; PQS quad time in game no worse than
   version 4 within run-to-run noise.
5. **Determinism and saves:** golden check passes under .NET and Mono; `--validate` 0 problems; versions 1-4
   bit-identical; a vessel parked on a version-4 body before the update is within 0.01 m of its altitude after it; the
   mapper pin round trip passes.
6. **In game:** one round per wave with no exceptions from our code in `KSP.log`.
7. **Owner:** each wave's sheets reviewed, SQ1-SQ12 answered.

## Order, branches and installs
1. **This plan and research 30** go to `main` as docs (branch `surface-features-plan`).
2. **`sf-integration`** branch from `main` when the session starts, in its own worktree
   (`.claude/worktrees/sf-integration`). Unit branches `sf/W<n>-<name>` come from its head, each in a worktree the
   workflow creates and removes. Nothing merges to `main` without a pull request you review, one per wave or pair of
   waves.
3. **Offline:** waves 0-5 and most of 6-7 need no KSP. Wave 6's shader bundle rebuild (W41) needs Unity 2019.4.18f1
   and no KSP running; the deep-sky work also rebuilds bundles, so only one branch rebuilds them at a time.
4. **Installs:** one copy of the Almost-Stock test install for this work (`SurfaceFeatures-1`), deployed only by the
   in-game step. At most two KSPs at once counting yours, checked by folder (`/proc/<pid>/cwd`); never built into
   while it runs; you are asked before a KSP you use is restarted.
5. **Overlaps with other work:** `BodyReskinner` (W29) and the flying plan's root and reskin work; `PGGlowMod` and the
   bundles (W41) with the deep-sky plan; `KspMapper` (W25) with anything that changes mapping. Merge order is agreed
   per wave.

## Not in this plan
- Gas giants (SF-132), super-Earths (SF-165), rogue planets (SF-166) and ring-shadowed giants (SF-167); an audit of
  giants.
- More ocean slots or any pool change (`PoolLayout.Version`); buoyant non-water liquids.
- Real axial tilt in KSP; heights that change with time; enterable caves (a separate mesh prop).
- Life as gameplay (resources, contracts, science beyond the readout); a galaxy-map search for rare features.
- Changes upstream of the surface: star, system and orbit generation (`GeneratorVersion`).
- Compatibility work for Kopernicus, Parallax or other terrain mods.

## For the other docs, later
- **`docs/HANDOFF.md`:** a "Surface features" row in the phase table pointing here and to research 30.
- **`docs/determinism.md`:** feature streams keyed by SF number; the registry sorted by stage and number, never by
  discovery order; `FeatureSet` in the surface digest; features frozen once their wave merges; the mapper pin.
- **`docs/how-it-works.md`:** the surface paragraph gains the state layer, the registry, versions 5-8, the activity
  layer and the known compromises (stored oceans past the runaway limit, painted liquids).
- **`docs/STATUS.md`:** the workstream row points at this plan's waves.
- **`docs/looks-plan.md`:** B3 and B6 landforms keep running for versions 1-4 and as legacy terms later; features that
  replace them say so.

## Appendix: review issues not taken, or taken differently
Three reviews (science, feasibility, completeness) checked research 30's first draft. All major issues were fixed in
the research report. These were not applied as written:
1. **"Cap every archetype at 10 % of solid bodies"** (completeness): applied to named analogues only. Dead lids are
   40-60 % of solid bodies by physics; capping them would force wrong regimes. Their variety comes from the dead-lid
   plan and the per-class floors instead.
2. **"Hero count 0-3 with P(0) about 20-30 % on dead-lid and dead-ice bodies"** (completeness): taken as about 20 %, so
   the target of fewer than 10 % airless bodies with no feature visible from orbit stays reachable; quiet bodies still
   show maria or crater patterns.
3. **"Drop the coverage-set targets unless sampled at 1 M bodies"** (completeness): kept, and marked as measured only at
   1 M bodies or more, which the session runs anyway.
4. **"A look-only temperature with a composition-dependent greenhouse"** for Venus-like worlds (completeness): not
   applied. The insolation gate is applied; the second temperature is owner question SQ3, with a recommendation
   against it.
5. **"A per-body low-resolution cube map holding province ID, unit age, warp and climate class, built on the worker"**
   (completeness): taken differently. The cube map is built in the `TerrainField` constructor from the spec, so the
   field stays a function of the spec at its 20 construction sites, and it stores candidate seed lists rather than
   IDs, so borders stay exact instead of interpolated.
6. **"Run the audit over giants, or declare them out of scope"** (completeness): the second option. The audit measured
   solid bodies only, and giants use their own look code.
7. **"An anomaly table of 10-20 signatures"** (completeness): 12 entries, most of them parameter extremes of existing
   entries rather than new generators, to keep code and review load down; three new entries (SF-198 to SF-200).
8. **"A habitable-moon archetype"** (completeness): taken as a gate (L2 visible mats on temperate moons with air and
   painted water), not as a separate archetype.
9. **"Make SF-34 cosmetic"** (feasibility): applied, with the caveat that ocean colour near the surface stays
   UNVERIFIED until checked on Laythe's material in game.
