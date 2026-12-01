# P3 results: any generated system on a full pool (2026-12-01)

Plan and per-step results: `docs/p3-plan.md` (each step's "Done" section). Research: 15 (terrain), 16 (templates and
scaled looks), 17 (pool size). All in-game tests ran on the Almost-Stock test install through the KSP Agent Bridge. The
step 7 test scripts are in `tools/ingame/`.

**Exit criteria:**
- **100 random systems materialize and validate in game:** met, 100 of 100.
- **Landed vessels survive a save/load round trip on generated terrain:** met on six bodies. Every round trip
  keeps all 26 parts and the height to within 9 cm.

Step 7 found a stock behaviour that dropped reloaded landed vessels through generated terrain. It is fixed below
(`StockFixes/StoredQuadResync`), and it was the "unexplained loss" of step 4.

## What P3 built
- **Pool layout v2:** 40 slots by archetype (ProxyStar, 8 solid planets, a companion star, 2 ocean planets, 8 giants,
  20 moons that re-parent to any planet slot). v1 saves load as a prefix. Step 3.
- **Core surface model:** our own noise and craters, `SurfaceSpec` stored in the save, and `TerrainField` (height,
  colour, biome from a direction). Mapper v2 with per-archetype limits and `KspValidator`. Steps 1 and 2.
- **Terrain in game:** `PGTerrainMod`, a `PQSMod` over the Core field; template terrain mods off; subdivision levels
  scaled with the radius. Step 4.
- **Scaled looks:** generated colour and normal maps for solid bodies, gas-giant bands and ramps, recoloured stars, sky
  colours and AFG values. Built on workers, uploaded on the main thread. Step 5.
- **Biomes:** `PGBiomeMap`, answered exactly from the same field. Step 6.
- **Step 7:** any star materializes (`/materialize {star}`, the debug window); the exit tests and budgets below.

## 100-system soak (`tools/ingame/p3soak.py`)
- **The list** (`tools/ingame/soak-stars.json`, picked by `tools/ingame/SoakStars` from a fixed seed): 60 F/G/K
  systems, then 6 white dwarfs, 6 brown dwarfs, 6 M dwarfs, 8 systems with a companion, 8 with an ocean world and the 6
  largest (31 bodies each). Mean 10.4 bodies; 1 043 slots and 760 solid bodies in all.
- **Each system** is materialized in the Tracking Station. The run waits for its textures and biome pixels, then
  `/verify-applied` checks every shown slot against its spec:
  - radius, GM and SOI;
  - atmosphere and depth, and the AFG off when there is no air;
  - the ocean flag;
  - orbit (semi-major axis, eccentricity, inclination) and parent;
  - the terrain field, the biome map and the generated texture.
- **Result: 100 of 100 clean.** No exceptions, no PQS restarts and no errors in the log.

### Re-skin time
The first run passed every check but missed the main-thread budget (≤ 1 s for a p99 F/G/K system). Five changes fixed
it:

| | Run 1 | Run 2 |
|---|---|---|
| All 100 systems, median / p99 / max | 720 / 2 079 / 2 128 ms | 143 / 525 / 545 ms |
| F/G/K systems (68), median / p99 | 876 / 2 079 ms | 189 / 525 ms |
| 31-slot systems, median | 2 005 ms | 465 ms |
| Textures in place after the call, median / max | 1.1 / 2.4 s | 0.9 / 2.8 s |

1. **Biome map pixels** are written straight into the map's data by a worker. The 512×256 texture round trip cost
   20–27 ms per solid body on the main thread.
2. **The biome grid no longer blocks the apply.** It was computed with the scaled meshes, one thread per body, and the
   main thread waited about 250 ms for it.
3. **One collider-guard rebuild per system** (`FarColliderGuard.Batch`), instead of one per slot (about 4 ms each).
4. **Texture jobs start once every slot is applied** (`ScaledLooks.Hold`). Their large allocations set off Mono
   collections over an ~880 MB heap, which stalled the main thread 20–60 ms at a time in the middle of the apply.
5. **The reference mesh's arrays are read once,** not copied for every body.

What remains is mostly stock: `RebuildSphere` (about 4 ms per solid body) and the scaled mesh's normals and tangents
(4–15 ms per body).

### Memory
- **Over the 100 systems,** after GC every 10: Mono 1.03–1.06 GB and Unity native 2.19–2.21 GB, with no trend.
- **20 swaps between two 31-slot systems** (`tools/ingame/swap20mem.py`): Mono +0.04 MB and Unity native 0.0 MB in all.
  The budget was stock's 18 MB per scene round trip.

## Landed round trips (`tools/ingame/step7land.py`)
A Bug-E buggy is set down 10 m above a chosen spot with the brakes on, and waits until it is unpacked and still. Then:
1. save, go to the main menu, reload, fly it again, and wait until it is still;
2. quicksave and quickload (F5/F9, through the Tracking Station), and wait again.

Earlier test vessels are removed first (`POST /remove-vessels`), so no buggy lands on an old one at the same spot.

| Body | Spot | Height: landed / reloaded / F9 | Parts | Stored quads re-seated |
|---|---|---|---|---|
| Rocky world with air, 710 km (system A "c"; the largest solid body) | -45°, -153°, Midlands | 1134.77 / 1134.78 / 1134.81 m | 26 / 26 / 26 | 15.8 m |
| Airless cratered moon, 99.6 km, surface turning at 29 m/s (B "c I") | -20°, -150°, Midlands | 1823.94 / 1823.92 / 1823.91 m | 26 / 26 / 26 | 29.4, 36.7 m |
| Ice world with air, 442 km (B "d") | -45°, 69°, Midlands | 1197.99 / 1197.91 / 1197.90 m | 26 / 26 / 26 | 48.8 m |
| Ocean world shore, 495 km (B "b") | -45°, -177°, Shores | 9.08 / 9.10 / 9.08 m | 26 / 26 / 26 | 19.7 m |
| Ocean world highlands | -45°, -147°, Highlands | 862.61 / 862.56 / 862.59 m | 26 / 26 / 26 | 3.8 m |
| Icy moon, 56 km, on a ridge (B "g I") | -45°, -141°, Highlands | 2113.47 / 2113.46 / 2113.45 m | 26 / 26 / 26 | 5.1, 5.9 m |

- **Log:** no exceptions, no PQS restarts and nothing destroyed.
- **The re-seat** ran on every body, before the vessel unpacked. "Stored quads re-seated" lists how far the colliders
  had drifted while the frame was inertial; without the fix that is how far the ground was from where it is drawn.
- **A steep spot is a physics limit, not a bug.** On the same moon at -45°, -177° (a 37.8° slope), the buggy keeps its
  parts and its ground contact after a reload. It then slides downhill at about 0.2 m/s, about 13 m lower per round
  trip, with brakes on or cycled: unpacking breaks static friction, and its low gravity cannot stop it.

### The landed-reload bug and its fix
- **Symptom.** After a main-menu reload or F9, a landed vessel on a generated body fell through the ground a few
  seconds after physics resumed ("crashed through terrain"). On a moon whose surface turns at 29 m/s it happened every
  time. On a 710 km planet turning at 6 m/s it cost two parts. Step 4 saw it once.
- **Cause, measured.** Stock parents a sphere's max-level quads (the only ones with colliders) to a shared
  `LocalSpace/PQStorage` object instead of the sphere. They follow the body by translation only:
  `PQS.FastUpdateQuadsPosition` when the body moves, and `CelestialBody.PreciseUpdateQuadPositions` after a floating
  origin shift. Neither turns them.
  - After a flight scene loads, the frame stays inertial for a few seconds. The body turns in world space; its stored
    quads do not.
  - Measured at unpack on the 29 m/s moon: the colliders sat 17.5–19.2 m from their place, and a ray straight down
    from the vessel missed the quad it had stood on.
  - Not the cause, checked on the way: far colliders (none beyond 1e7 m), our collider guard, and missing quads (the
    same 300 max-level quads exist before and after).
- **Fix (`StockFixes/StoredQuadResync`).** When the frame switches, and before a landed vessel goes off rails, a pool
  body's stored quads are put back at their place on the sphere (stock's precise update) and given the sphere's
  rotation. Quads already in place are left alone.
- **A/B in one session** (`tools/ingame/landed_reload.py`, the dev route turns the fix off):

  | Fix | Stored-quad offset at unpack | Ground under the vessel | Result |
  |---|---|---|---|
  | On | 17.5 m, then 0 after one re-seat | yes, 0.8–1.4 m below the centre of mass | stays landed |
  | Off | 19.2 m | none | falls through, crashed |

- **Open:** stock bodies use the same storage, and the Mun's surface turns at about 9 m/s. The fix only touches pool
  bodies, so stock behaviour is unchanged. Whether stock landers drift too was not tested.

## Flight (`tools/ingame/step7flight.py`)
- **Atmosphere** of system A's rocky world "c" (710 km, 121.6 kPa at sea level, 82 km deep, generated temperature
  offsets). Each sample compares the air the vessel feels with the stored spec's curves (`/atmo-check`):

  | Where | Altitude | Pressure (vs the curve) | Air / base temperature |
  |---|---|---|---|
  | Orbit, decaying | 70.0 km | 0.000803 kPa (≤ 0.02 %) | 318.5 / 316.5 K |
  | Orbit | 45.0 km | 0.0622 kPa (+0.02 %) | 353.4 / 347.2 K |
  | Set at 25 km above the ground, no speed | 26.6 km | 1.370 kPa (+0.005 %) | 369.4 / 369.8 K |
  | Set at 10 km | 11.6 km | 17.13 kPa (+0.005 %) | 387.7 / 388.2 K |
  | Set at 2 km | 3.6 km | 65.88 kPa (+0.005 %) | 397.4 / 398.0 K |

  - The body's own base temperature equals the stored curve at every altitude. The air temperature differs by the
    generated latitude and day offsets.
  - Drag acts: the 70 km orbit slowed from 2 734 to 2 727 m/s in 25 s.
  - A rover in orbit at 45 km burns up within seconds (stock heating), so the lower samples set the vessel at height with
    no speed.
- **Gas giant:** system B's giant "e" (radius 8 000 km, slot 12). In orbit one radius up, the vessel's body is the giant,
  its semi-major axis is 2.000 radii and its eccentricity 2e-12.
- **Map view:** the giant with its generated look, the vessel's orbit line with its apoapsis marker, and the system's
  star.
- **Seen once:** a stock `NullReferenceException` in `PQ.GetRightmostCornerPQ`, inside a quad collapse, right after
  the test teleported a landed buggy 30° around the ocean world. Our re-seat did not run in that frame. The sphere
  restarted once and recovered.

## Budgets

| Budget | Target | Measured | |
|---|---|---|---|
| Re-skin, main thread | ≤ 1 s for a p99 F/G/K system | p99 525 ms, max 545 ms (31 slots) | met |
| Startup | ≤ 1.5 s more than v1 | +0.13 s at 40 slots (step 3); injection now 37 ms (31 ms in step 3) | met |
| Memory per swap | ≤ stock's 18 MB per round trip | 0.0 MB over 20 swaps of two 31-slot systems | met |
| Texture memory | about 5.3 MiB per solid body at 2k | 5.3 MiB at 2k, 1.3 MiB at 1k (step 5) | met |
| Terrain field | ≤ 2 µs per vertex | 1.73 µs mean, 2.18 µs p99, 2.22 µs worst under Mono (step 2) | mean met, tail 10 % over |
| Terrain quad | about 0.45 ms per quad for the field | about 225 × 2 µs of an 800–1 100 µs quad build (step 4) | met |

## Not checked, or open
- **Stock landers and stored quads** (see the fix above).
- **From step 5:** the graphics-quality-0 path for giants, which way `_MovementTexture` runs, the `_rimColorRamp` v
  axis, the hot-Jupiter emissive multiplier, and lava and rocky-with-air looks in game.
- **Owner decisions, unchanged:**
  - taste values: palettes, relief, crater density, sky and water colours, band contrast, star colour strength;
  - thick atmospheres: some ocean worlds get 1 100–3 400 kPa;
  - science and progress keyed by slot name, contracts in foreign systems (P4);
  - travel between systems (P4).

## How to rerun
1. Build with the dev routes (`PGAgentBridge=true` in the git-ignored `ProceduralGalaxies.csproj.user`), install the KSP
   Agent Bridge, and never build while KSP runs: the plugin DLL is linked into the game.
2. Set `KAB_KSP_DIR` (and `KAB_COMPAT_DATA` under Proton). Set `KAB_DIR` if the bridge checkout is not next to this
   repository. Output goes to `tools/ingame/out/` or `PG_TEST_OUT`.
3. Scripts, with KSP at the `pgtest` save or the main menu:
   - `p3soak.py [count] [results file]`: the 100-system soak;
   - `swap20mem.py`: memory over 20 swaps;
   - `step7land.py [target index ...]`: the six landed round trips;
   - `step7flight.py`: the atmosphere check, a giant and the map view;
   - `landed_reload.py [body] [on|off]`: the landed-reload regression test.
4. Dev routes added for step 7: `GET /verify-applied`, `GET /atmo-check`, `GET /ground-check`,
   `POST /quad-resync {on}`, `POST /remove-vessels {prefix}` (Space Center), and `altitude` on `/orbit-planet-slot`.
