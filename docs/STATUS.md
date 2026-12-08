# Status

What is being worked on, what is broken, and what waits on the owner. Updated by whoever changes the state (agents
included): when a workstream starts, finishes or finds something, edit its row and the fix list in the same commit.
Design lives in the plan docs; results live in the results docs; this file only points at them.

**Updated:** 2026-12-08.

## On main
| Phase | Docs | Notes |
|---|---|---|
| M1, M2 (pool test, star light) | `docs/m1-results.md`, `docs/m2-results.md` | |
| P3 (generated systems on the body pool) | `docs/p3-plan.md`, `docs/p3-results.md` | |
| P5 (sky, galaxy map, planet visuals) | `docs/p5-plan.md`, `docs/p5-results.md` | |
| Looks phase, double pool, textures steps 0–5 | `docs/looks-plan.md`, `docs/double-pool-plan.md`, `docs/texture-plan.md` | Texture steps 6–7 not built |
| P4 (travel: Jump, Cruise, Travel tab, helpers, career records per system) | `docs/p4-plan.md`, `docs/p4-results.md` | Merged 2026-12-08 (PR #5). Open items: P4-1 to P4-3 below |
| Sky without nebula glows by default | `docs/p5-plan.md` (`PG_SKY`) | Merged 2026-12-08 (PR #6) |
| Black holes: black look, Singularity lensing (optional), close-orbit saves, map camera, galaxy-map markers | `docs/deep-sky-plan.md` steps 0 and 4 | Merged 2026-12-08 (PR #9) |
| Stock fixes: endless `ClampRadians` loop, date overflow | `docs/flying-plan.md` step 0a | Merged 2026-12-08 (PR #8) |

## Active workstreams
| Workstream | Branch | Plan or research | KSP install | State |
|---|---|---|---|---|
| Moving root (real-scale galaxy) | `exp-root` | `docs/research/29-full-scale-galaxy.md` ("Experiment: moving the root") | `Root-1` | Prototype works out to 8e20 m when the root follows the player (behind `PG_ORIGIN_ROOT=1`). Fixing R1–R7 below. |
| Precision patches, Kerbol as root | `exp-far-precision` (fa90ddf) | research 29 ("Experiment: precision patches, Kerbol as root") | `Far-1` | Done. With Kerbol as root, everything near a system (landed, orbit, scene starts, F9, reload, warp, SOI entry) is the same at 1e17 m (10 ly) as at 1e13 m; ships in the gap jump and drift by one double spacing (16 m at 1e17 m). The "busy game" at 1e16 m was a freeze in stock's `UtilMath.ClampRadians` (fix F-1). |
| Flying between stars at real scale | `real-scale` (from main); probes on `exp-root` | `docs/flying-plan.md` (accepted 2026-12-08, RQ1–RQ6 as recommended) | `Root-1` (now with Blueshift 1.19.1) | Step 0 done: 0a stock fixes in PR #8 (CI green, round regression 151/0); 0b probes: empty-point target works live but not across scenes (set it again at flight start, own map marker), Blueshift reads our stars (its drop-out is 2.4e9 m from L's star, inside our SOI: the mod stops drives), career spawners fine with the root, nothing non-finite at 2e19 m, 30 c paths error-free, throttle: leave ×100 000 about 1e14 m out at 30 c. Next: step 1 (Core). |
| Central black hole (deep-sky step 8) | `central-black-hole` (from main) | `docs/deep-sky-plan.md` "Central black hole" (C1–C7 accepted) | — | Core built (bf6b8b5): the centre's VBID and name, the black hole and S2, the `GalaxyObjects` resolver, S2 as the light, list and detail data; 790 Core tests, golden unchanged. Plugin part and probes C0.1–C0.8 wait for the real-scale step 2. Preview (`preview-central-bh` 5ebf36a, throwaway) loaded it in the Tracking Station; refocus failed because the galaxy map placed the centre as a sector star about 57 ly off and its nearest-star search skipped it; fixed there in `GalaxyMapMode`. The plugin part (after real-scale step 2) must carry that fix, the other `GenerateStar` call sites, a proper SOI exception and `TestSystems` through `GalaxyObjects`. |
| Deep sky, other steps | not started | `docs/deep-sky-plan.md` (accepted) | — | Eye look, 3D nebulae, nebula regions, volumetric galaxy map, wormhole looks. |

## Open fixes
| # | Area | Problem | Found | State |
|---|---|---|---|---|
| P4-1 | Travel | Reload trips keep the old traveller vessel in memory: about 12 MB per trip (22 alive after 23 trips). Nothing in our code found holding them. | P4 step 8 | Open; for the correction pass |
| P4-2 | Travel | In-scene re-skins keep about 2.4 MB each (6.8 MB per two against a 5 MB allowance), released at the next scene change. | P4 step 8 | Open; for the correction pass |
| P4-3 | Travel | The trip transaction takes 1.3–1.6 s on the main thread (budget 1 s), mostly stock's two saves. The whole trip stays under 6 s. | P4 step 8 | Owner decision: accept one hitch per trip (recommended) or drop the backup save |
| R1 | Moving root | A Jump home from 8e20 m with the root at the far star freezes KSP (main thread busy, no log after the insert). Fine at 1e16 m and when the root moves home first. | exp-root | Fixed (9926406, 213544c): cause confirmed: stock `ClampRadians` looping on a huge angle from the Maneuver Planner; with `ClampRadiansLoop` (cherry-picked from exp-far-precision) the forced in-scene jump of 8e20 m stays responsive. Trips still take the reload path with the moving root: in scene the ship lands 8e20 m from the root (131 km spacing) and Kerbin's terrain threw a NullReferenceException; by reload it arrives 1e13 m from the root, SMA spread 1e-13, no exceptions |
| R2 | Moving root | The root must move before anything takes the player to another system: trips, loads, Space Center, Tracking Station focus. | exp-root | Fixed (9926406, 9090dcf): moves before vessels are built: flight start (the arriving vessel's star, home for a launch), Space Center and editors (when requested, and at their game load), Tracking Station focus; ships in the gap carried, live or in the flight state. Found on the way: the Space Center built Kerbin's ships 8e20 m from the root and float positions put them around the root (10 ships in pgroot); fixed |
| R3 | Moving root | Orbit lines in the Tracking Station and map are drawn in coarse steps (about 130 km at 8e20 m) for systems far from the root. | exp-root, owner screenshot | Fixed by R2: the Tracking Station moves the root to the focused system; Kerbin's lines are smooth (`rule-ts-kerbin.png`). The in-flight map near the ship was already smooth |
| R4 | Moving root | The placeholder root's mass: too small breaks stock's time display, too large adds gravity in the gap. | exp-root | Decided and tested (213544c): mu stays 1e15 (gap gravity 1e-11 m/s² at 1e13 m, the layout frozen; ships escaping a star become hyperbolas of eccentricity about 1e5 about the root, fine in the rule test). Stock's date formatter is fixed by `DateOverflow` (cherry-picked): 2e16 s and up show as 2,147,483,646 years instead of throwing every frame. With R2 the player's ship is within about 1e14 m of the root anyway |
| R5 | Moving root | Career untested: Sentinel may hit the root's null orbit; contracts and comets. | exp-root | Partly checked (5f0a3e7): a career copy (`pgrootcareer` from `pgcareer`) with L anchored and Kerbol 8e20 m away: the Space Center moved the root home; 30 days there gave 5 contracts (CollectScience, ExplorationContract) naming no pool body and not the root; home guards clean; no exceptions. Not exercised: comets and asteroids (none in the save, none spawned in 30 days) and Sentinel (its walk would hit the root's null orbit for orbits around non-home bodies) |
| R6 | Moving root | Ships time-warping across the gap far from the root. | exp-root | Partly done (213544c): a flight that starts on a ship in the gap anchors the root on its nearest star (the ship beside L, 8e20 m from the root, flew 1.5e13 m from it); 100,000x warp near the root steady (SMA change 5e-11). Open: a ship crossing between distant stars drifts away from the root during one flight; it needs a re-anchor by reload along the way (the flying plan's FD15), not built |
| R7 | Moving root | Stock code measuring distances in single precision goes to Infinity past about 1.8e19 m from home (e.g. `FlightIntegrator.cs:1336`); not hit yet because the local star lights the ship. | research 29 | Open, unchanged: not hit in these tests because ActiveStar points the sun at the local star; with R2 home is far only when the player is elsewhere. The exp-far agent's audit list applies |
| F-1 | Stock | `UtilMath.ClampRadians`/`ClampRadiansPI` loop forever on huge angles; the Maneuver Planner fed -2.7e13 rad and froze the game on a fast SOI entry from 1e16 m (also a stall of a second or so at 1e13 m). | exp-far-precision | In PR #8 (`stock-fixes-far`, c79ca1c): checked in game (1.2 ms at -2.9e9 rad; year 2147483647 at 3e16 s), round regression 151/0, CI green; waiting to be merged |
| F-2 | Stock | The date formatter throws an OverflowException every frame for times past about 2e16 s (Maneuver Planner transfer times at 1e17 m). | exp-far-precision | In PR #8 (`stock-fixes-far`, c79ca1c): checked in game (1.2 ms at -2.9e9 rad; year 2147483647 at 3e16 s), round regression 151/0, CI green; waiting to be merged |
| F-3 | Stock | A ship falling straight at a star's centre gets a NaN orbit and is deleted; near-straight hyperbolas about Kerbol (fast ships in the gap) make the patched-conic solver throw every frame and skip the 50× slow-down before an SOI (the SOI entry itself still works). Seen at 1e13 m too. | exp-far-precision | Open; matters for warp drives (flying plan step 5) |
| F-4 | Gap precision | With Kerbol as root, ships in the gap jump and drift by one double spacing when positions are rebuilt (16 m at 1e17 m): close formations and docking in the gap fail past about 1e16 m. | exp-far-precision | Open; a moved root (exp-root) fixes it |
| B-1 | Black holes | A 2 000 km orbit of an 8 M☉ black hole (period 5.8 s) reads 49 824 g in free fall; stock refuses to save there. 0.65 g at 50 000 km. | deep-sky step 4 | Fixed on `deep-sky-blackholes` (d18f468, `StockFixes/FreeFallGeeLag.cs`): the 20-frame acceleration average was compared with the latest gravity only; free fall now 0.005 g, save allowed, orbit kept; thrust still blocks |
| B-2 | Black holes | The map camera does not get close to a black hole in flight map view, in the Tracking Station after a flight scene, or in group 1 while group 0 holds a system; it is then too small to see. Fine in the TS before any flight. | deep-sky step 4 | Fixed on `deep-sky-blackholes` (d18f468, `StockFixes/MapPivotScale.cs`): a re-skin rescaled the slot the camera pivot hung under (×28 000); pivot scale put back, camera to 3 radii |
| B-3 | Black holes | The galaxy map does not draw black holes (no light), so they cannot be clicked there; the navigator can select them. | deep-sky step 4 | Fixed on `deep-sky-blackholes` (d18f468): dark markers on the galaxy map in views up to 120 ly, clickable |
| B-4 | Singularity | Adds a lensing renderer to the scaled camera at every scene start and never removes old ones (upstream). | deep-sky step 4 | Harmless so far |
| B-5 | Black holes | With discs on, a faint band in the disc plane out to the lensing sphere's edge and a greyer inside (owner screenshot): Singularity tests the disc against its whole plane and samples the image's clamped ends with a repeat wrap, mixing in our innermost row. | owner, 2026-12-08 | Fixed on `deep-sky-blackholes` (d18f468): the disc image's end rows are clear (`disc-v2.png`). Left: Singularity's own +1 level inside the sphere (0.7 on average), upstream, not visible |
| S-1 | Stock | A terrain (PQS) error and sphere restart right after a teleport in `step7land`. | P4 step 8 | Seen once; not ours |
| S-2 | Stock | App launcher error when a sandbox save loads after a career save in one session. | P4 step 8 | Seen once; not ours |
| S-3 | Stock | Unloaded vessels keep a stale saved situation (`FLYING` in old saves) until loaded once. | P4 step 4 | Not fixed |

## Waiting on the owner
- P4-3 above.
- Taste values: P3 palettes, relief, crater density, sky and water colours, band contrast, star colour strength; star
  light (`docs/m2-results.md`, "Open"); thick atmospheres (some ocean worlds 1 100–3 400 kPa).
- Decided 2026-12-08: real light-year distances between stars, planetary systems at KSP size, through the moving root.
  The flying plan is being reworked for it. Later, not now: when Real Solar System is detected, scale generated systems
  up to real size too (RSS needs Kopernicus, which the mod refuses today, so that comes with Kopernicus coexistence).
- Later, not now: playable nebulae, the customizer API, ships on the galaxy map, the uninstall tool (P4 step 10).

## Test installs
All under `/home/ayd/Documents/KSP DEV Instances/`, each with its own Proton prefix `<name>-prefix`. Up to three KSPs
may run at once: near stock, windowed, about 2048×1080 pixels in total. Check a running KSP by its folder
(`/proc/<pid>/cwd`), and take the install's lock (`ksp-<install>.lock` in the session scratchpad) before launching.

| Install | Mod build from | Used for |
|---|---|---|
| `Almost-Stock` | the main checkout's `GameData` (symlink) | Normal tests and the owner's play. Window 1920×1080, Terrain Detail 3, fps 120, vsync on: put back after any test. |
| `Far-1` | `exp-far-precision` worktree | Precision experiment |
| `Root-1` | `exp-root` worktree | Moving-root experiment |
| `Looks-Singularity` | `deep-sky-blackholes` worktree | Black holes, with Singularity 0.994 |
| `Sky-1` | `sky-nebulae-off` worktree | Sky checks |
| `BH-View` | a frozen build of `deep-sky-blackholes` 27fccae (worktree in the session scratchpad) | Owner previews of black holes, 1280×720 |
| `Looks-EVE`, `Looks-Scatterer`, `Looks-Volumetric` | the main checkout | Visual mod checks (looks phase) |

Saves `pgtest` and `pgrings` are the owner's: tests never touch them.
