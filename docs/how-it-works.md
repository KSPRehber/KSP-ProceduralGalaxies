# How KSP-ProceduralGalaxies works

A tour of the mod as the code stands on `p5-plan` (December 2026), for the owner and for new contributors: what happens,
why, and which files do it. Plans and research live elsewhere (`docs/HANDOFF.md`, `docs/research/00-SUMMARY.md`, the
phase plans); where they disagree with the code, this document follows the code.

**Summary.** ProceduralGalaxies is a standalone KSP 1.12.5 mod (no Kopernicus) that turns one 64-bit seed into a disc
galaxy of stars, planets and moons. The galaxy is never stored: every star, orbit and surface is a pure function of the
seed and the object's address, computed by a library with no Unity or KSP code (`ProceduralGalaxies.Core`) and identical
on every machine. KSP cannot add bodies after startup, so the plugin appends a fixed pool of 80 placeholder bodies in
two groups of 40 (`PGSlot00` to `PGSlot39` and `PGSlot40` to `PGSlot79`) to the stock system when the game starts.
Kerbol and its planets never change; up to two generated systems at a time are shown by re-skinning a group's slots
under that group's stand-in star (the two stand-ins orbit Kerbol at 1e13 m, on opposite sides), and vessels in the
other systems wait inside the save. Around that core sit generated terrain, textures, clouds, rings and rocks, a
generated sky and galaxy map, star lighting, jumps between systems, and fixes for stock bugs the design runs into.

## Contents
1. [The big picture](#1-the-big-picture)
2. [Determinism and versions](#2-determinism-and-versions)
3. [Generating the galaxy](#3-generating-the-galaxy)
4. [Mapping to KSP](#4-mapping-to-ksp)
5. [The body pool](#5-the-body-pool)
6. [Looks](#6-looks)
7. [Travel and the galaxy map](#7-travel-and-the-galaxy-map)
8. [Stars, light and the sky](#8-stars-light-and-the-sky)
9. [Stock fixes](#9-stock-fixes)
10. [Performance and memory](#10-performance-and-memory)
11. [Dev tooling](#11-dev-tooling)
12. [Known limits and open items](#12-known-limits-and-open-items)

---

## 1. The big picture

**What the player sees.** A new save gets a "Procedural Galaxies" page in the new-game settings
(`GalaxyGameParameters.cs`): star density 10–100 % and whether to type a seed. If so, the first visit to the Space Center
opens a seed window (`UI/Panels/GalaxySetupPanel.cs`). Seed and density are then locked. A toolbar button opens the
navigator; Alt+G opens the galaxy map, from which a generated system can be loaded into KSP as a star with planets and
moons. Trips between systems run in flight, but today only through dev routes (section 7).

**Two projects.**

| | `src/ProceduralGalaxies.Core` | `src/ProceduralGalaxies` |
|---|---|---|
| Targets | net48 and net8.0 | net48, KSPBuildTools 1.1.1, Harmony 2 |
| References | none: no Unity, no KSP | KSP, Unity, Harmony, Core |
| Holds | galaxy, systems, KSP mapping, surfaces and looks data, sky and map data, orbit maths, travel rules, UI models | the body pool, re-skinning, saves, swaps and trips, rendering, UI, stock fixes, dev routes |
| Threads | any; pure, immutable types | Unity and KSP objects on the main thread only |
| Checked by | xUnit tests and the golden file, in CI | in game, through the agent bridge |

Why split: determinism can be tested without KSP, under .NET and Mono, bit for bit; Core work runs on worker threads
because it never touches a Unity object; and KSP's Mono library is small (mscorlib, System, System.Core, System.Xml), so
Core avoids System.Numerics, System.Memory and the like.

**Startup.** `Bootstrap.cs` (`KSPAddon Instantly`) logs versions, detects Kopernicus and Principia (`Compatibility.cs`,
warned at the main menu) and applies the Harmony patches. `Pool/PoolInjector.cs` (`PSystemSpawn`) appends the pool
slots. `UI/NavigatorHost.cs` (`MainMenu`) builds the navigator once. Per save, `GalaxyScenario.cs` (a ScenarioModule)
loads the seed, the pool state and parked vessels and makes the pool show what the save says.

**Words.** *VBID*: the permanent address of a star or body. *Slot*: a placeholder body in the pool. *Materialize* or
*re-skin*: put a generated system onto the slots. *Park*: hide a slot, or move a vessel out of play into the save.
*Slot group*: one of the two blocks of 40 slots, each with its own stand-in star. *Loaded system*: a generated
system a group shows now (at most two). *Here* and *there*: the group of the system you are in, and the other one.
*Home*: Kerbol's stock system.

## 2. Determinism and versions

The same seed must give the same galaxy on every OS and runtime, today and after updates. The contract is
`docs/determinism.md`:

- **Hash, don't sequence.** Every attribute comes from `AddressHash.Combine(objectHash, stream)`
  (`Core/Determinism/AddressHash.cs`, on `SplitMix64`), so star N never depends on stars before it and a new attribute
  never reshuffles old ones. Inside one object (a star's planets) a `Draw` on `Pcg32` gives a sequence, always drawn in
  the same order.
- **Append-only streams.** Stream numbers are never reused. Per body (`SystemGenerator.BodyHash`): 4 rings, 5 surface
  draws, 6 noise seeds, 7 sky, 8–9 giant bands, 2000 and up moons.
- **No platform maths.** `Math.Exp/Log/Pow/Sin/Cos` differ in the last bit between platforms; generation uses `DetMath`,
  built only from IEEE `+ − × ÷` and `Math.Sqrt`. Star placement stays integer-only (milli-light-years,
  micro-solar-masses, fixed-point tables in `FixedMath` and `Imf` from `tools/gen_tables.py`).
- **Forbidden:** `System.Random`, `GetHashCode`, `Dictionary` order, `DateTime`, `Guid`.
- **Store what physics uses.** A materialized system's exact values go into the save as bit patterns
  (`DoubleCodec`, `Persistence/BodySpecCodec.cs`) and are read back from there.

Orbit maths, travel rules, the sky and display code are not generation and may use `Math.*`; each such file says so.

**The golden file.** `tests/golden/sectors.txt` holds digests for four fixed seeds: sector star counts, 280 complete
systems with their KSP mapping, region names, the surface of every solid body in those systems, small bodies and
deep-sky objects. `tools/ProceduralGalaxies.GoldenCheck` compares against it; CI runs it under .NET 8 (Linux, Windows),
.NET Framework 4.8 and Mono (`.github/workflows/ci.yml`). After an intended change, rerun with `-write`.

**Version constants.**

| Constant | Now | Bump it when | What a bump means |
|---|---|---|---|
| `GeneratorVersion.Current` (`Core/Determinism`) | 1 | stars or systems change | Mixed into every sector hash: every seed becomes a different galaxy. Saves record it; a mismatch is only logged. In practice frozen. |
| `SurfaceGenerator.Version` (`Core/Surface`) | 4 (oldest supported 1) | terrain, surface colours or biomes change | Stored in each `SurfaceSpec`. Old versions stay generable so the ground under a landed vessel never moves (`SurfacePins`). |
| `KspMapper.Version` (`Core/Ksp`) | 5 | mapped KSP values change | The loaded system keeps its stored values. Not written to saves (section 12). |
| `PoolLayout.Version` (`Pool/PoolLayout.cs`, = Core `PoolTable.Version`) | 3 | slot count, order or roles change | Saves record it. Layouts 1 and 2 are prefixes of 3; any other mismatch parks every pool vessel (section 5). |

Cosmetic output has its own small versions (`AtmosphereLook.Rules`, `CloudLook`, `GroundLook`, `GroundTextures`,
`GroundMacro`, `Rocks`, `Pebbles`, `ScatterSky`) and stays out of the golden file; `GroundTextures.Version` also keys
the texture cache on disk.

## 3. Generating the galaxy

**The disc** (`Core/Generation/GalaxyParameters.cs`, all integers): 64 ly cubic sectors, an exponential disc (scale
length 8,500 ly, height 1,000 ly, edge 60,000 ly), four logarithmic spiral arms (`SpiralArms.cs`) and a 4,500 ly bulge.
The save's density thins the stars. `RegionMap.cs` names the core, arms, rifts, halo and rim with seeded names.

**Sectors and stars** (`SectorGenerator.cs`), from (seed, sector) alone: the expected count comes from integer
exponential tables and the arm factor, jittered ±25 % and rounded by a hash; star *i* gets a position, a mass (Kroupa
IMF table, `Imf.cs`) and a system seed from its own hash. The sector hash starts from `seed ^ GeneratorVersion.Current`.
One star can be generated without the rest of its sector. Positions are a sector plus a local offset
(`Core/Model/GalaxyPosition.cs`), never one large double.

**Home.** Kerbol is not generated. `Core/Sky/HomeSystem.cs` places it at the centre of sector (420, 0, 0), about 26,900
ly from the galactic centre, with a synthetic VBID no real star can have.

**Systems** (`Core/Systems/SystemGenerator.cs`, real SI units):
- the star's age, metallicity and state (`Core/Astro/StellarModel.cs`): main sequence, giant, white dwarf, neutron star,
  black hole or brown dwarf;
- a companion: contact pairs merge into one mass, orbiting companions become a body, wide ones are their own system;
- planets spaced outward with a mass and a kind (lava, rocky, ocean, ice, mini-Neptune, ice giant, gas giant, hot
  Jupiter), at least 10 mutual Hill radii apart; then moons, rings, up to two belts, and names (`Names.cs`).

**Other objects.** `Core/SmallBodies/SmallBodyGenerator.cs` makes asteroids, dwarf planets and comets (in the golden
file, not spawned by the plugin yet). `Core/DeepSky/DeepSkyGenerator.cs` makes nebulae, remnants and clusters, and
`Core/MapData/Constellations.cs` constellation figures, for the sky and the galaxy map.

**Addresses.** A VBID (`Core/Model/Vbid.cs`) is `G<seed, 16 hex>/S<x.y.z>/<star>[/<orbit path>]`:
`G92678FBC1719A9CB/S420.0.0/144/3.1` is moon 1 of planet 3 of star 144 in sector (420, 0, 0) of the "Kerbal" seed. An
orbiting companion is child 99. Only canonical text parses, so a body has one VBID. Saves, favourites, renames, vessel
stamps and the slot map key on it. Renames and favourites are the only galaxy data a save keeps
(`Core/Delta/DeltaLayer.cs`, `EDIT` nodes).

## 4. Mapping to KSP

`Core/Ksp/KspMapper.cs` turns a system into a `MaterializeSpec`: a `KspBodySpec` per body in KSP units, plus issues
(Adjusted, Dropped, Invalid). The scale is `ScaleProfile.Stock`, Squad's own rescale of the Solar System, and the only
profile the plugin uses:

| Quantity | Rule |
|---|---|
| Orbits | × 0.0909 (1 AU becomes Kerbin's 13.6 Gm) |
| Planet and moon radii | × 0.1 with real surface gravity; clamped to 10–3,000 km (8,000 km for giants) and 0.003–3 g (4 g) |
| Stars | radius × 0.376, GM ÷ 113; luminosity scaled with the orbits |
| Day length | × 0.25 unless tidally locked; slowed if synchronous orbit would sit inside the air |
| Atmosphere | 13.8 scale heights × 0.6, clamped to 20–120 km (giants 100–400 km); pressure curve reaching 0 at the top; day, latitude, season and eccentricity temperature offsets (`TemperatureOffsets.cs`) |
| SOI, Hill sphere | Laplace `a·(m/M)^0.4` as KSP computes it; a moon and its SOI fit in 0.6 of the parent's |
| Warp limits | 0, then max(atmosphere, 5 % of radius) × 1 … 8, capped at half the SOI's room |
| Altitude thresholds | frame switch, "flying" (0.257 × atmosphere, Kerbin's ratio) and "space", all above the highest terrain |

**Fitting the pool** (`PoolLimits`, the slots of one group: 8 giant, 8 solid and 2 ocean planet slots, 20 moons, 1
companion). Both groups have the same slots, so a system maps the same whichever group shows it. An ocean world
without an ocean slot takes a solid one without its ocean; surplus moons are dropped smallest first, system-wide; planets
are pushed out until sibling SOIs clear; a companion that would touch a planet's SOI becomes a background star;
everything must sit inside 0.9 × the stand-in star's SOI. Rings stay clear of the atmosphere and the moons, and hot
Jupiters get none. With `appearance` on, each body also gets its looks data (section 6). `KspValidator.cs` checks the
result; `GoldenCheck --validate` must report zero problems.

**What KSP sees.** Two extra stars, `PGSlot00` (group 0) and `PGSlot40` (group 1), on the same orbit around Kerbol at
1e13 m, opposite each other (mean anomaly 0 and π, 2e13 m apart; equal periods keep them opposite), each with a 4e12 m
SOI. Their orbit lines are hidden (`Pool/ProxyOrbitLine.cs`). A generated system's planets and moons are children of its
group's star, under generated display names. Every generated system sits at one of these two places in KSP's space,
whatever its galactic position, which is data only. KSP has no axial tilt, so tilts are dropped.

## 5. The body pool

**Why a pool.** KSP builds its bodies once, at spawn. Saves name a vessel's body by its index in `FlightGlobals.Bodies`
(`ORBIT/REF`); science, progress, contracts and crew logs key on `bodyName`; scene code caches bodies. So bodies are
never added or removed at runtime, and slot names never change.

**The layout** (`Pool/PoolLayout.cs`, the table in Core `Ksp/PoolTable.cs`, version 3). 80 slots in two groups of 40.
Slot NN is body index 17 + NN in stock KSP: group 0 is slots 00–39 (indices 17–56), group 1 is slots 40–79 (indices
57–96), the same roles 40 on. A slot never changes group.

| Slots (group 0, group 1) | Role | Cloned from | Notes |
|---|---|---|---|
| 00, 40 | ProxyStar | the Sun | orbits Kerbol at 1e13 m, mean anomaly 0 and π; SOI min(4e12 m, 0.4 × distance) |
| 01, 03–09; 41, 43–49 | Planet (8) | Duna | solid, with or without air |
| 02, 42 | CompanionStar | the Sun | visual only, no light |
| 10–11, 50–51 | OceanPlanet | Laythe | ocean sphere |
| 12–19, 52–59 | GiantPlanet | Jool | gas giant shader |
| 20–39, 60–79 | Moon | Duna | re-parented to its planet's slot on each re-skin |

Inside a group, planets come before moons because stock updates bodies in index order. `PoolLayout.Limits` counts one
group, so mapping is what it was with 40 slots. For tests only: `PG_PROXY_DISTANCE` sets the distance of both stars,
`PG_POOL_SLOTS=N` keeps N slots per group (group 1 then starts at `PGSlotNN` with NN = N), and `PG_POOL_GROUPS=1`
injects group 0 only.

**Injection** (`Pool/PoolInjector.cs`, a clean-room version of Kopernicus' injector). At `PSystemSpawn` each slot is a
clone of its template with `bodyName`, GameObject and transform frozen as `PGSlotNN`; anomalies, decals, foreign
components and the cloned `ScaledSun` are stripped; the template's height and colour mods are switched off and
`PGTerrainMod` installed. Group 1's slots sit under `PGSlot40`, which gets `PGSlot00`'s orbit with mean anomaly π
(`PoolLayout.SecondProxyPhaseRad`). At `OnPSystemReady` it finds the live bodies, checks every index and `PGSlot40`'s
orbit against `PGSlot00`'s (put back with a warning if stock's spawn moved it), keeps `Planetarium.fetch.Sun` on Kerbol,
records each slot's template values as a baseline, and parks every slot of both groups. Indices are rechecked on every
scene load. With Kopernicus present, injection is skipped. Group 1 costs about 0.55 s of startup and 5 MB of Unity
memory at the main menu (`docs/double-pool-plan.md` §6).

**Groups and where you are** (`Core/Ksp/PoolGroups.cs`, `Pool/WhereYouAre.cs`, `GalaxyScenario.cs`). A system is shown
by at most one group. "Here" is the group of the system you are in: the active vessel's star in flight, the map
target's star in map view and the Tracking Station, home elsewhere (then both groups are "there"). Roles are computed,
never stored. The here group is never re-skinned. A load goes into the group already showing the system (nothing to
do); else, never into the here group, into the group the system was last shown in if that group is empty (the sticky
group), else an empty group, else one holding no vessels, else the one loaded longer ago (each group keeps a load
order). `SystemLoader.GroupFor` applies this rule; `POST /gmap/load-group` pins it for tests.

**Re-skinning a slot** (`Pool/BodyReskinner.cs`, `Apply`), in this order: guard (no vessel near) → radius, then gravity →
rotation → derived thresholds (warp, science altitudes, fade distances) → atmosphere → orbit → `CBUpdate` → explicit SOI
and Hill sphere (stock's `CBUpdate` does not recompute them) → unpark → PQS (terrain field, scatter, biome map, ground
materials, `RebuildSphere`) → scaled mesh → display name only → map caches → final `CBUpdate`, warp reset and collider
rebuild. Every write is relative to the baseline, so A, then B, then A equals A. Textures and rings follow.

**Parking a slot** (`BodyReskinner.Park`). Children first. The slot leaves `orbitingBodies`, the scaled-body list, map
targets and `Planetarium.Orbits`; its orbit line and icon go off; SOI and Hill sphere become 0; template textures, mesh
and biome map return; its GameObjects are deactivated. It never leaves `FlightGlobals.Bodies`: that would shift every
later index.

**Materializing** (`Swap/SkinApplier.cs`), always into one group. `Build` assigns bodies to free slots of their archetype
in that group, parents first. `Apply` refuses a system the other group shows, holds vessels packed, clears stale
`inverseRotation` on that group's bodies (`Physics/FrameSafety.cs`), builds terrain fields and scaled-mesh vertices on
workers (`Swap/TerrainPrep.cs`), applies the slots and parks the group's other slots. On any failure the group's slots
are parked and the save records nothing loaded in that group, so save, slot map and live bodies always agree; the other
group is untouched. Callers: the galaxy map's "Load into KSP" and Fly on a parked vessel in the Tracking Station
(`Swap/SystemLoader.cs`), trips (`Swap/TravelTransaction.cs` via `Swap/InFlightReskin.cs`), the M1 debug swap
(`Swap/SwapTransaction.cs`, group 0 only) and every save load (`EnsureApplied`, per group).

**What the save holds.** One `GalaxyScenario` node, which stock keeps even without the mod:

```
SCENARIO { name = GalaxyScenario
  seed  densityPerMille  generatorVersion  poolVersion = 3
  EDIT { id  name  favorite }                        renames and favourites
  currentSystem  loadOrder                           group 0, where layout 2 wrote it
  SLOTMAP { SLOT { index  name  vbid } }             group 0: which body each slot shows
  MATERIALIZED { system  profile  generatorVersion
    BODY { slot ... BODY_ORBIT ATMOSPHERE STAR SURFACE SKY RING } }   exact values, bit patterns
  GROUP { index = 1  currentSystem  loadOrder  SLOTMAP { ... }  MATERIALIZED { ... } }   only while group 1 shows one
  LASTGROUP { SYSTEM { id  group } }                 the group each system was last shown in (the sticky group)
  PARKED { SYSTEM { id  surfaceVersion
    VESSEL { ... ORBIT { PG_BODY  PG_SLOT  (no REF) }  PG_PARKED_UT } } }
  TRAVELLER { ... }                                  log of the last trip (format 3)
  SWAP { ... }                                       debug swap journal
  revertBlocked  destination
}
```

A save with group 1 empty is a layout 2 save plus `poolVersion = 3`. On load, slot map entries outside their group are
dropped, a system stored in both groups is dropped from the later one, and a `GROUP` node this layout has no group for
is kept and written back unchanged.

**Vessel stamps** (`Persistence/VbidStamping.cs`). Every save (a patch on `Game.Save`) writes `PG_BODY` (a VBID or
`stock/<name>`) and `PG_SLOT` into each vessel's `ORBIT`. While a game loads, a vessel resolves to its saved slot first
(the live pool may still show the previous save's skins); at other times to the slot showing its body now, since
systems move between groups within a session. On load, `Reconcile` checks each slot against its own group's slot map,
parks any pool vessel whose body is not where the save says and logs every miss as an error: nothing is left orbiting
the wrong body.

**Parked vessels** (`Persistence/VesselParking.cs`, `ParkedVesselStore.cs`). Parking a system moves its vessels'
`VESSEL` nodes from the flight state into `PARKED/SYSTEM`; they return when the system is loaded again, in whichever
group (`Restore` writes the new `REF` and `PG_SLOT`). Loads and trips park one group's vessels only
(`ParkPoolVessels(scenario, group)`, `GroupVessels`). In flight `BackupVessel()` runs first, since unloaded protos go
stale. `Persistence/AwayCrew.cs` keeps their crew Assigned instead of Missing. `Persistence/SurfacePins.cs` regenerates
a parked system at the terrain version it was parked with.

**Load paths.** `GalaxyScenario.OnLoad` reads the pool state and re-skins each group whose live system differs from the
save (another save, or F9 across a load); a group whose live system the save puts in the other group is hidden first,
so a system is never shown twice. Then it reconciles stamps. A layout 1 or 2 save loads as a prefix: its system in
group 0, group 1 empty, written back as layout 3. A save whose layout is not a prefix of this build's has its pool
vessels parked by their stamps; a save from a newer build keeps its pool state untouched. Opening a layout 3 save in an
older build loses group 1's vessels (stock drops vessels whose body index does not exist).

## 6. Looks

Every visual of a generated body comes from Core data stored with it (`SurfaceSpec`, `AtmosphereLook`, `RingLook`) or
derived from that.

**Surfaces.** `Core/Surface/SurfaceGenerator.cs` builds a `SurfaceSpec`: kind and style (`SurfaceStyle`: Classic,
IronRed, Desert, Carbon, Sulfur, Nitrogen, TigerStripes, Archipelago, DarkRubble), relief, sea level, craters, large
features (volcanoes with calderas, impact basins, canyons), landforms (`SurfaceGenerator.LandformsAt`: version 3 places
dune seas, rayed craters and caldera lava lakes; version 4 adds mesas, rift valleys and vent fields), palette and biome
rules. `Core/Surface/TerrainField.cs`
turns it into one pure function of direction giving height, vertex colour (alpha = height band), biome and glow. It uses
only `+ − ×`, floor and sqrt, so heights are bit-exact everywhere: landed vessels are saved by latitude, longitude and
altitude. The same field feeds PQS and `GetSurfaceHeight`, the scaled mesh and textures, biomes, tests and
`tools/research/TerrainPreview`.

**PQS terrain.** `Pool/PGTerrainMod.cs` is the slot's only height and colour mod; it also writes UV4 (lava glow in x, a
wrapped planet coordinate in yzw from `Core/Surface/WrappedCoords.cs`, which keeps fine textures off float steps).
`Pool/PGBiomeMap.cs` answers stock's biome lookups exactly from the field (names without underscores or digits, as they
go into science IDs). `StockFixes/SlotTerrainPreset.cs` gives slots their template's detail preset. At low and medium
terrain quality `Pool/SlotTerrainMaterials.cs` uses a stock donor's materials (Mun regolith for moons, Vall ice, Moho
rock for lava).

**Our ground shader.** At high and ultra quality `Pool/GroundMaterials.cs` uses `ProceduralGalaxies/TerrainPQS`
(`unity/PGShaders/Assets/Shaders/PGTerrainPQS.shader`):
- `Core/Surface/GroundLook.cs` picks four of twelve ground families per body (low, mid, high band, steep slopes);
- `Core/Surface/GroundTextures.cs` draws each family as tileable near-grey albedo, height and normal maps (the vertex
  colour gives the hue), cached on disk in `GameData/ProceduralGalaxies/PluginData/Ground/v<version>`;
- `Core/Surface/GroundMacro.cs` adds a mottle at about 256 m and 2 km, so every layer keeps a fixed size in the world
  and zooming out only loses detail; each large-scale layer fades by its size on screen, and two far layers at about 5
  and 14 km on KSP's planet-relative coordinate vary the tone over tens of kilometres (`docs/texture-plan.md` step 1);
- the ground map (`Core/Surface/GroundMap.cs`, `Pool/GroundMapDriver.cs`, texture plan steps 2-4) bakes colour, normal
  and material weights (rock, fines, crust, frost, strata height; `Core/Surface/GroundMaterial.cs`) from the terrain
  field on workers. They go into nested windows around the active vessel (512² texels, 8 m to 1 km, 8 levels, three
  `Texture2DArray`s, 6 MB) on the vessel's cube face. The shader takes colour and normal per pixel from them, instead of
  from the PQS vertices. Rock goes to the steep family, fines, crust and frost to the band slots `GroundLook` names, and
  mesa walls take crisp bed colours from the body's strata table. Rock fields follow the same materials;
- the far field and hand-over (texture plan step 5): `Pool/GroundMaterials.cs` gives each live ground the maps its scaled
  body shows (`ScaledLooks.FarMaps`), its rim light and fade, and our cloud layer (`CloudOverlay.ForGround`). Where
  vertices are coarser than the scaled colour map's texels and the ground map does not reach, its filtered colour
  replaces the vertex colour. Over the first half of KSP's fade to scaled space (`_PlanetOpacity` 0-0.5) the ground,
  still opaque, turns into the scaled look (colour, normal, rim, no detail layers); over the second half it dithers away
  between two pictures that match. The cloud layer, drawn in scaled space only, is drawn on the ground too, with the
  scaled body's fade and the parallax to its shell;
- aerial fog runs under stock's `AERIAL_ON`, calibrated to stock.

**Rocks and pebbles** follow KSP's Planet Scatter setting and are seeded by quad and surface, so a spot always gets
the same rocks: `Pool/PGScatterMod.cs` (tinted stock boulders), `Pool/PGPebbleMod.cs` (instanced pebbles near the
camera) and `Pool/PGRockMod.cs` (rock fields from cobbles to 3 m boulders, drawn to 80, 250 and 600 m;
`Core/Surface/Rocks.cs`). Where rock fields cover a body, the stock boulders stay off. Only rock-field rocks collide,
by the Settings tab's "Rock collisions" (Off, Boulders 1.2 m and up, Rocks and boulders 0.4 m and up, the default; per
install): `Pool/PGRockMod.Colliders.cs` gives each such rock within 150 m of a loaded, unpacked vessel a convex
collider from its mesh's 48-vertex hull (`Core/Surface/RockColliders.cs`), on the quad like the ground, and skips any
rock that would appear inside a loaded vessel for as long as that vessel stays loaded.

**Scaled space** (`Pool/ScaledLooks.cs`). Solid bodies get colour and normal maps built on a worker from the field
(DXT5 with mips, each texel box-filtered from 2 × 2 samples since texture plan step 5); the body largest on screen gets a
4096-wide close-up map, one at a time. The ground hands over to these maps (above). Giants get bands and colour
ramps for KSP's gas giant shader (`Core/Surface/GiantLook.cs`: Sudarsky temperature classes for gas giants, colour
families for ice giants; the rim matches the bands). Stars take the Sun template's colours scaled by their blackbody
colour over Kerbol's, with their own tinted corona mesh; brown dwarfs are dimmed. `Core/Surface/AtmosphereLook.cs` gives
sky colour and atmosphere-glow values, with dusty skies over coloured ground.

**Rings, glow, clouds.** `Pool/PlanetRings.cs` puts an annulus `PGSlotNNRing` in the equatorial plane with our ring shader
(planet shadow, forward scattering). Lava glows from afar (`Pool/LavaGlowScaled.cs`) and close up (`Pool/PGGlowMod.cs`).
`Core/Surface/CloudLook.cs` picks a cloud kind (Wet, Deck, Haze, Wisps, Scattered) and `Pool/CloudLayerScaled.cs` draws
it as a shell; full-cover kinds are a shaded deck under streaks.

**Shaders.** `Rendering/ShaderLibrary.cs` loads `GameData/ProceduralGalaxies/Shaders/pgshaders-<platform>.unity3d`,
built from `unity/PGShaders` with Unity 2019.4.18f1 (Windows: D3D11 and OpenGL; Linux: OpenGL and Vulkan; macOS: Metal
and OpenGL). A missing or unsupported shader leaves the stock look.

**Other visual mods**, reached by reflection only. EVE Redux (`Compat/EveClouds.cs`): rewrites `EVE_CLOUDS` in
`GameData/ProceduralGalaxies/Compat/EVE.cfg` with one layer per live slot of both groups and calls EVE's `Setup()`,
which rebuilds every layer, the other group's included (R3 in `docs/double-pool-plan.md`, checked by `dpool.py mods`);
its volumetric build gets raymarched layers; our own clouds go off; any failure disables EVE support for the session.
Scatterer (`Compat/ScattererAtmo.cs`): `Atmo` nodes in `Compat/Scatterer.cfg` from `Core/Surface/ScatterSky.cs`, each
slot lit by its own group's star (`PGSlot00` or `PGSlot40`) in that star's colour, off in the Tracking Station, no
oceans yet. Singularity (`Compat/SingularityBlackHoles.cs`): a black-hole star slot gets its lensing at true size (no
accretion disc unless `PG_SKY { accretionDiscs = true }`), attached while the camera is in that slot group and taken off
when the group shows another star; its copy of the sky is captured again when ours changes. Without it a black hole is
a plain black body with no flare. Parallax needs Kopernicus, so it cannot run beside this mod.

**Bodies that are not places to go** (owner, 2026-12-08). The invisible root `PGOrigin` and every parked pool slot stay in
`FlightGlobals.Bodies` (saves reference bodies by index), so lists that offer bodies filter them through
`Pool/NonTravelBodies.cs`. Parked slots are named "PG unused slot NN" (their `bodyName` stays `PGSlotNN`; a slot that
shows a system again takes its body's name); the root is "Deep space", which is what a ship orbiting it out in the gap
shows. The stock cheat menu's Set Orbit and Set Position pickers step past them and refuse one picked before it was
parked (`StockFixes/CheatMenuBodies.cs`). Optional mods, patched only when installed and left alone on any mismatch:
Blueshift (`Compat/BlueshiftBodies.cs`: neither star nor planet to it, and a ship orbiting the root reads as interstellar)
and MechJeb2 (`Compat/MechJebBodies.cs`: its editor TWR body picker lists only places to go, pool slots by their display
names). Both are GPL: read for behaviour only, nothing copied. Checked by `tools/ingame/hide.py`.

## 7. Travel and the galaxy map

**The navigator** (`UI/NavigatorController.cs`, `UI/NavigatorHost.cs`; `UI/Framework` is adapted from Boundless Missions
by its author, MIT). Its toolbar button shows in the Space Center, Tracking Station, flight and map view. Tabs: Galaxy
(a virtualized star list with search, sort, filters and a detail pane with live orbital values, models from Core
`Browse/`), System, Favorites, Travel (pick a star, jump or cruise, arrive at the star or one of its planets, departure and capture maneuver nodes,
"Review trip" and the "Confirm travel" window) and Settings. `Navigation.cs` keeps
one selection and one destination, shared by sky, map and panels; the destination is saved.

**The galaxy map** (`GalaxyMap/`, data in `Core/Map` and `Core/MapData`) opens with Alt+G, "Show on map", or by scrolling
out past KSP's furthest map zoom, in the Space Center, Tracking Station and flight. It has its own camera and lock. It
draws a baked face-on galaxy image whose brightness follows the generator's density, clouds for far regions, deep-sky
sprites, and up to 250,000 resolved stars near the focus, built on its own thread (`MapWorker.cs`). Positions are sector
plus offset, relative to the camera in double. Close in, it shows a star's system at real scale in KSP's map style
(`MapSystemView.cs`); a system either group shows is drawn from KSP's own bodies, and zooming into it hands back to
KSP's map view on that group's star, facing the same way. Both loaded systems carry a "Loaded in KSP" ring, apart from
the "you are here" ring, and a star whose system holds vessels (live or parked) shows how many.

**Loading a system without travelling** (`Swap/SystemLoader.cs`). Double-click a star or press "Load into KSP". The
system is generated on a worker and goes into one of the two slot groups (`docs/double-pool-plan.md`, steps 3-4): never the
group of where you are (the vessel's in flight, the focus's in the Tracking Station), the group it last used when that is
empty, else an empty one, else one with no vessels, else the one loaded longer ago. Nothing is asked; the map's note says
beforehand what a load would replace, and a notice afterwards which system left KSP with how many vessels parked. In the
Tracking Station: park that group's vessels, re-skin, restore the new system's (about 300 ms). In flight, wherever the
vessel is, behind a gate (warp 1×, nothing flying in an atmosphere, a state where stock would save): the in-flight re-skin
of the other group (`Swap/InFlightReskin.cs`: only that group's vessels parked, its targets cleared and its terrain
spheres reset; every loaded vessel is still packed for the unpack hold), then revert is blocked. Distances, the map's
"you are here" ring and the travel destination check measure from where you are (`Pool/WhereYouAre.cs`), not from a
loaded system.

**Trips** (`Swap/TravelTransaction.cs`, gate in `Swap/TripCheck.cs`, rules in `Core/Travel`). Jumps only, started today
only by the dev route `POST /travel/start`. The origin is the system the active vessel's star's slot group shows (home for
Kerbol). `Core/Travel/TripKind.cs` (`TripRoute.Classify`), with Y the vessel's system, X the one the other group shows and G
a system no group shows (double pool step 5):

| From \ To | Home | Y | X | G |
|---|---|---|---|---|
| Home | refused | insert | insert | load G into a group (the load rule: an empty one, else one with no vessels, else the one loaded longer ago), insert |
| Y | insert at Kerbol; both systems stay loaded | refused | insert, 2e13 m across | G replaces X (its vessels parked), insert; Y and the traveller untouched |

The arrival names the ProxyStar of the group showing the destination (`PGSlot00` or `PGSlot40`), or Kerbol.

The gate (`Core/Travel/TravelGate.cs`): not landed or in air, above the rotating-frame altitude, warp 1×, no maneuver
nodes, no loaded vessel nearby, and a state where stock would save. The plan (`TripPlanner.cs`): a jump advances time by
`JumpDurationS` (one KSP day); a cruise by the distance at 0.15 c. The traveller arrives 2e11 m from the star on a
hyperbola with 5 km/s excess speed, coming from the origin star's direction (`ArrivalAiming.cs`), its plane turned in 15°
steps until clear of planet SOIs (`ArrivalClearance.cs`); or, aimed at a planet, on a path that meets it
(`ArrivalTargeting.cs`). The owner accepted the default values (O1–O10, `TravelSettings.cs`).

**How a trip runs**, all up to the commit in one frame:
- **Insert trips** (to home, Y or X), about 1 s, no loading screen: backup save `pg-before-trip`; pack every loaded vessel;
  skip the clock (`Planetarium.SetUniversalTime`, `UpdateCBs`); `SetShipOrbit` onto the arrival; `FrameSafety.AfterSwap`;
  record the trip, block revert, commit save `persistent`.
- **Re-skin trips** (to G), in scene since double pool step 5: backup and pack; park the vessels of the group being
  re-skinned (never the traveller's), apply G to that group, reset its terrain spheres, restore G's vessels, reset CommNet;
  plan again from the applied specs; skip, insert and commit as an insert trip. No hop and no reload: the traveller's own
  system is never the one re-skinned.
- **By reload** (the path before the double pool, kept as the fallback; dev switch `POST /travel/reskin-path`, and always
  when the only group that can take G is the traveller's own, as with `PG_POOL_GROUPS=1`): as above up to the restore,
  with a hop to a 5e11 m holding orbit around Kerbol first if the traveller is in that group; then the traveller's
  ProtoVessel is written onto the arrival with the clock at arrival, committed, and flight reloaded on it
  (`FlightDriver.StartAndFocusVessel`), 3.6–4.3 s.
- **Failure:** nothing is written between backup and commit, so any exception reloads the backup. There is no mid-trip
  state; the `TRAVELLER` node (format 3: also the group the trip used and the other group's system) is only a log.

`tools/ingame/p4step2.py` runs the trip kinds of one group (its trips pinned to group 0), a failure at each step, the gate
and map loads: 148 checks passed before step 5. `tools/ingame/dpool.py trips` runs the two-group trips, failures and gate.

**Vessels in other systems.** The vessels of both loaded systems are live; those of systems no group shows stay
parked. Parked orbits carry their own epoch, so on restore KSP propagates them to the current time like any orbit on
rails; generated body orbits have epoch 0, so where a planet is depends only on UT. Landers come back on pinned terrain
with their crew still Assigned.

**The Tracking Station** (`TrackingStation/`, Core `Tracking/`, double pool step 4b). Stock's vessel list is hidden
(not replaced: its frame, type toggles and Fly / Recover / Terminate stay) and an IMGUI list in KSP's own skin is drawn
in its place: every vessel, live and parked, as star → planet or moon → vessel, with star and body filters, parked
vessels greyed with how long ago they left. Fly on a parked vessel loads its system by the load rule, with no question,
then flies it with stock's Fly; Terminate removes it from the parked store. A "Systems in KSP" box lists Kerbol and both
loaded systems. The "Stock vessel list" setting brings stock's list back.

**Time.** A skip lets stock fire alarms and fail contracts whose deadlines fall inside it (accepted by the owner). The
planner refuses plans past 1e12 s of UT; research 26 found KSP's 1× clock still accurate there, drifting above about
4.4e12 s and stopping at 2.8e14 s.

**Career in other systems** (P4 step 7, the owner's answers O11–O15). Progress records travel with their system
(`Persistence/ProgressRecords.cs`): when a slot group stops showing a system, the progress trees of its slots go into
the save under that system (`PARKED/SYSTEM/PROGRESS`, keyed by body VBID), and the slots get empty trees; when the system
is loaded again, in either group, its trees come back. So each system's World Firsts pay once. Science subjects and crew
experience stay keyed by slot name, so they are shared between the bodies a slot shows. Contracts are offered for home
only, and the confirm window warns of those whose deadline falls in the time skip. CommNet is stock: in a generated
system there is no link to KSC, and control comes from crew or a probe control point the player brings.

**Flying across the gap** (owner O19d, 2026-12-08: allowed). A loaded star is an ordinary body orbiting Kerbol about
1e13 m out, so a ship can fly there with stock maneuver nodes or a warp drive. One that enters the star's sphere of
influence becomes a vessel of that system (parked with it when another system is loaded into the group); one that flies
out becomes a home vessel. A long skip can carry a home vessel on an escape path into a loaded star's sphere the same way.
Flying to unloaded stars, maneuver help for it and warp drives as the main way to travel are planned in
`docs/flying-plan.md`.

**Exit tests** (P4 step 8, `docs/p4-results.md`): a round trip home → A → B → home and back with vessels left in each
system (landed heights within 1 cm), saves either side of a trip, the gap crossing, a career run and the M1 swap pass
every check, and 40 re-skin trips between two 31-body systems pass every trip check; their memory and main-thread
budgets do not (§12).

**Not built** (`docs/p4-plan.md` steps 9–10): warp drives, a safe-uninstall tool.

## 8. Stars, light and the sky

**The active star** (`Stars/ActiveStar.cs`). A vessel's star is the first star up its body's parent chain. Stock assumes
Kerbol, so patches re-point it: `FlightIntegrator.Setup` and `ThermoPrecalculate` set the shared static `sunBody` to each
vessel's star before its thermal pass; `PhysicsGlobals.CalculateValues` writes the scene star's luminosity; solar panels
and radiators track their vessel's star; `CBUpdate` measures a pool body's solar day against its own star.
`Planetarium.fetch.Sun` stays Kerbol (the root of the body tree), except during two pure stock calculations below, after
which it is always put back. `SolarLuminosityAtHome` stays 1360 because stock panels divide by it. The parent chain
gives the right stand-in star in either group; its generated values (luminosity, temperature, colour) come from that
star's own group (`ActiveStar.SpecOf`). Loaded vessels are always within physics range of the active one, so they share
its star.

**Light** (`Stars/StarLight.cs`). Stock never dims its light with distance. For a generated star the light follows the
flux relative to Kerbin's, compressed (exponent 0.25) and clamped to 0.3–1.5 of Kerbol's; it takes half the star's
colour, the flare 85 %; the flare scales with √(L / L_Kerbol), dimmer for brown dwarfs. Patches on
`Sun.GetLocalTimeAtPosition` and `AtmosphereFromGround.UpdateAtmosphere` make local time and the dawn glow use the
planet's own star. `Stars/MapStarLight.cs` lights the Tracking Station and map view from the star of the body in view,
in either group. KSP has one Sun light and one flare per scene, so only the system in view is lit right; the other one
is 2e13 m away and too small to see. A companion gives no light. `PG_PHYSICS { starPhysics = false }` restores stock
lighting.

**Home guards** (`Stars/HomeSystemGuards.cs`). Both stand-in stars orbit Kerbol, so stock code walking Kerbol's tree or
the body list would offer pool bodies of either group, shown or hidden, as home contract and Sentinel targets; these
patches remove them. With 97 bodies, `ExplorationContract`'s "reached half the bodies" threshold is 48 instead of 28,
and lists by body index (the Delta-V app's) may show the hidden slots (R6; `dpool.py career` checks the contracts).

**The sky** (`Rendering/SkyRenderer.cs`, `SkyData.cs`; data in `Core/Sky`). Up to three views are kept: home, group 0's
system (`foreign`) and group 1's (`foreign1`). Each is built on a worker and uploaded a step per frame, under stock's
`GalaxyCube` on layer 18 so stock's rotation turns it. A group's view is built when the camera needs it, or when no
other group's view is held, so a preload starts no bake; it is dropped when its group shows another system. Each holds
16.8 MB of far cubemap. Layers: a baked far-sky cubemap from a model of the disc's star density and dust
(`FarSkyModel.cs`, `FarSkyBaker.cs`), nebula and cluster sprites (off by default since 2026-12-08: to the eye nearly
all are too faint to see, and their colours are those of long-exposure photos; `PG_SKY { nebulae = true }` turns them
on), constellation lines (off by default, `PG_SKY`), and resolved stars, which can be clicked. With nebulae off, dark
clouds still darken the far sky and dim the stars behind them. One exposure scale (`SkyExposure.cs`) makes a star as bright baked as drawn. It
never writes `maxGalaxyColor` (DOE does). Which view shows: in flight the active vessel's star's; in map view and the
Tracking Station the camera target's star's; at the Space Center home's. Until a view is ready, the stock background
shows.

## 9. Stock fixes

The design (bodies 1e13 m from Kerbol, bodies that change, vessels destroyed and recreated by parking) reaches stock bugs
that normal play rarely does. All fixes are our own code; Kopernicus and KSP Community Fixes (KSPCF) were studied for
behaviour only. Where KSPCF fixes the same thing (research 27), both can run.

| File | Problem | Fix |
|---|---|---|
| `Physics/FarColliderGuard.cs` | PhysX fails once a collider is beyond ~1e7 m: legs sink, drills miss | disable far bodies' colliders (1.1e7 m off, 1e7 m on) |
| `Physics/PreciseFloatingOrigin.cs` | origin resets from float positions, km off, far worse at 1e13 m | recompute in double |
| `Physics/FrameSafety.cs` | stale `inverseRotation`; kraken just after a swap | clear it on dominant-body change; after a swap reset Krakensbane, hold unpacking 120 frames, clamp dt 50 frames |
| `StockFixes/StoredQuadResync.cs` | stored terrain quads don't turn with the body after a flight load; landers fell through | re-seat them (pool bodies only) |
| `StockFixes/SlotTerrainPreset.cs` | detail preset looked up by the renamed PQS name | use the template's name; more levels for bigger radii |
| `StockFixes/ManeuverPlannerLoneBody.cs` | Maneuver Planner throws with no targets | give it an empty list |
| `StockFixes/FarVesselPressure.cs` | at 1e13 m unloaded home vessels read as FLYING | altitude from the orbit in double |
| `StockFixes/CommNetVesselLeak.cs` | `OnDestroy` calls `Add` for `Remove`; destroyed vessels never freed | remove the handler, cut the node's callbacks |
| `StockFixes/SceneSwitchLeaks.cs` | `PartSet` subscriptions and two statics keep old flight scenes alive | clean up at scene changes |
| `StockFixes/DeadHandlerSweep.cs` | stock components never unsubscribe from events | drop handlers of destroyed owners at scene unload |
| `Persistence/AwayCrew.cs` | crew of parked vessels go Missing, then respawn | keep them Assigned |
| `Stars/HomeSystemGuards.cs` | pool bodies in home contracts and Sentinel | filter them out |

`PG_PHYSICS { disableFarColliders, preciseFloatingOrigin, clearStaleInverseRotation, eventOrderProbe, starPhysics }` in
any GameData config switches the ports off one by one (`Physics/PhysicsSettings.cs`).

## 10. Performance and memory

**Workers for pure work, the main thread for uploads.** Workers generate and map systems (`SystemLoader.Prepare`, the
detail pane), build terrain fields and scaled meshes (`TerrainPrep`, in parallel), scaled and ground textures
(`ScaledLooks`, `GroundMaterials`) and the sky; the galaxy map has its own thread (`MapWorker`). The detail pane keeps only
the latest result, and the sky cancels builds it no longer needs.

**Per-frame budgets:** stock-boulder scatter 1.0 ms; pebbles and rock fields 0.8 ms each (rock fields walk at most two
quads' cells a frame); rock colliders 0.5 ms for making colliders (at least four a frame) plus a walk of the cells near
the vessels each time one moves 4 m; map uploads 2.0 ms; sky uploads one step a frame (worst measured 1.88 ms). Labels and live values
are written only when their rounded value changes.

**GC during a re-skin.** Worker allocations during an apply set off Mono collections that stalled the main thread, so
`ScaledLooks.Hold()` queues texture jobs until the apply ends and `FarColliderGuard.Batch()` rebuilds colliders once.

**Measured** (`docs/p3-results.md`, `docs/p5-results.md`): a full re-skin 525 ms at p99 for 31 slots; the terrain field
about 1.7 µs per vertex under Mono; 5.3 MiB of textures per solid body at 2k (the close-up adds about 11 MB, one body);
40 slots add 0.13 s to startup, and group 1's 40 more about 0.55 s; a second live system 7–40 MB of Unity memory by size
(`docs/double-pool-plan.md` §6, step 0); sky and map budgets met. Frame time, GC pauses and soaks with both groups:
`dpool.py mem` (step 6), not run yet.

**Freeing.** Parking returns a slot's generated mesh (about 2 MB) and textures; scatter objects are pooled and freed on
re-skin and park; the map caps its photometry cache at 48 MB and frees everything on close; ground textures are built
once and cached on disk.

**Leaks.** Parking destroys and recreates every vessel of a system, and reload trips add scene changes; together they
exposed stock leaks that grew Mono's heap toward 4 GB. With the fixes in section 9 four rounds of trips stay flat (1,264,
1,321, 1,237, 1,263 MB). Still open: 20 swaps in one scene add 150–250 MB, given back at the next scene change.
`Diagnostics/LeakWatch.cs` (dev builds) counts tagged objects still alive and finds what holds them.

## 11. Dev tooling

**Debug window.** With `PG_DEBUG=1` or `PG_DEBUG { enabled = true }` in any GameData config, Modifier+P opens the pool
debug window (`Swap/SwapDebugWindow.cs`). `Physics/EventOrderProbe.cs` logs load events as `[PG event]` lines.

**Agent bridge routes** (`src/ProceduralGalaxies/Dev`). The KSP Agent Bridge, a separate tool, drives KSP over HTTP and
finds `Dev/AgentBridgeHost.cs` by reflection. Routes exist only in builds made with `-p:PGAgentBridge=true` (set in the
git-ignored `ProceduralGalaxies.csproj.user`); release and CI builds have none. Groups: `AgentBridgeHost` (`/status`,
`/galaxy`, `/materialize`, `/park`, `/restore`, `/swap`, `/gc`, `/remove-vessels`), `MapProbe` (`/gmap*`, `/nav`,
`/sky-click`), `RingProbe` (`/rings`, `/orbits`, `/map-camera`, `/scatter`, `/rocks`, `/glow`), `GroundProbe` (`/gpu`,
`/terrain-probe`, `/fog`, `/leaks`, `/leak-holders`, `/leak-fixes`), `TravelRoutes` (`/travel`, `/travel/plan`,
`/travel/start`, `/travel/fail`, `/travel/reskin-path`), `TravelProbe` (`/travel/probe/*`), `TrackingRoutes`
(`/ts-list`), `DpoolProbe` (`/perf`, `/perf/gc`, `/career/subject`, `/compat/eve`, `/compat/scatterer`), and the one-off
`TemplateProbe`, `CodecProbe` and `P5Probe`.

**In-game scripts** (`tools/ingame/*.py`) drive the bridge through `pgtest.py`, one per step (`p3soak.py`,
`step7land.py`, `p5step*.py`, `p4step2.py`, `dpool.py`, `looks*.py`, `b5*.py` …). Each uses its own save (`pgtravel`,
`pgdouble`, `pgrocks`, `pgcareer`; `pgtest.py` refuses the owner's `pgtest` and `pgrings`), prints PASS or FAIL per check, and writes JSON and screenshots to `PG_TEST_OUT` (default
`tools/ingame/out/`, git-ignored). Never build the plugin while KSP runs: the DLL is linked into GameData.

**GoldenCheck** (`tools/ProceduralGalaxies.GoldenCheck`): `<golden file> [-write]` is the determinism check;
`--system <seed> <x.y.z> <index> [count]` dumps systems as text; `--validate [systems]` counts mapping problems (must be
0); `--census [seed|-] [samples] [threads] [density]` counts stars by class, bodies per system after mapping, and stars
within reach of home; `--regions`, `--constellations` and `--deepsky` dump other data; `--bench-*` and
`--landform-digest` are benchmarks and digests.

**Research tools** (`tools/research`): `TerrainPreview` writes PNG maps, globes and biome maps of generated surfaces
(`--ground` for ground families, `--landforms` for one sheet per landform, with `--realism` far views at true relief
and haze); `PoolStats` sizes the pool from body-count distributions; `unity-assets` reads stock prefab values from
KSP's asset files.

**Tests.** `tests/ProceduralGalaxies.Core.Tests` holds about 490 xUnit test methods (Browse, Map, MapData, Orbits, Sky,
Surface, Systems, Travel, determinism, golden). Guesses about stock behaviour are marked `// M1-VERIFY:` in the code,
and unverified UI layout `// UI-VERIFY:`.

## 12. Known limits and open items

From `docs/HANDOFF.md`, the phase results and the code:

- **Travel:** jumps and cruises from the Travel tab, maneuver helpers and career rules are built and the exit tests
  pass (P4 steps 1–8, branch `p4-travel`); warp drives and an uninstall tool are not. Open from step 8: a re-skin trip
  by the soft reload (the fallback when the traveller's own slot group must change) keeps about 12 MB of Mono heap
  (the departing scene's traveller is never collected; no managed holder found); and a trip's one-frame transaction is
  1.3–3.7 s with a 31-body system, mostly stock's two saves (the re-skin itself 0.4–0.7 s), against a 1 s budget.
- **Career.** Progress and World-First records are kept per system. Science subjects and crew XP key on slot names, so
  bodies shown in one slot share them, and a system shown in group 0 and later in group 1 collects science under two
  slot names (R5); the sticky group keeps a system in its last group when that group is free. Contracts never target
  pool bodies. No CommNet relay exists in generated systems, 1e13 m from the DSN (owner: stock CommNet).
- **Removing the mod** breaks saves with vessels in generated systems: stock throws on their body index and drops them
  at the next save (`docs/m1-results.md`). No uninstall tool yet.
- **Not in KSP yet:** asteroid and comet spawning, light and panels for binary stars, axial tilt.
- **Renames** show in the navigator only; I found no code applying them to the galaxy map or KSP's body names.
- **Parked systems are mapped again** with the current `KspMapper` when loaded later. Only surfaces are pinned, and the
  mapper version is not saved, so a mapper change that moves a body could move it under vessels parked there. This is
  read from the code, not tested.
- **Memory:** 150–250 MB per 20 swaps in one scene, freed at the next scene change.
- **Not checked:** Metal on a Mac; TUFX, Scatterer and DOE with our sky; Escape, Alt+G and the scroll hand-off under a
  test; the open `M1-VERIFY` and `UI-VERIFY` notes.
- **Owner decisions pending:** taste values (palettes, relief, colours, band contrast, star light); thick atmospheres
  (some ocean worlds reach 1,100–3,400 kPa); landform looks (rift width, mesa strata).
- **Later:** an API for customizers (handmade systems, tuned looks), with pinning so a changed config never moves ground
  under parked vessels (`docs/HANDOFF.md` §4).

**Where older docs and the code differ.**
- `README.md` and `docs/HANDOFF.md` §3 predate P4: they say the M1 test is pending and travel is not started.
- `docs/research/00-SUMMARY.md` planned to require KSPCF, refuse Parallax-Continued, and add flux in a postfix on
  `FlightIntegrator.CalculateSunBodyFlux`. The code needs only Harmony, warns only about Kopernicus and Principia, and
  re-points `sunBody` per vessel instead.
- `docs/p4-plan.md` describes a `TRAVELLER` node holding the vessel and a "Finish the trip" resume. The code's node is a
  log, and a failed trip reloads the backup.
- `Bootstrap.cs` still says no patches exist yet; there are more than twenty.
