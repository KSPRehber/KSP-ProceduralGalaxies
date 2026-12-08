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

## Active workstreams
| Workstream | Branch | Plan or research | KSP install | State |
|---|---|---|---|---|
| Moving root (real-scale galaxy) | `exp-root` | `docs/research/29-full-scale-galaxy.md` ("Experiment: moving the root") | `Root-1` | Prototype works out to 8e20 m when the root follows the player (behind `PG_ORIGIN_ROOT=1`). Fixing R1–R7 below. |
| Precision patches, Kerbol as root | `exp-far-precision` (fa90ddf) | research 29 ("Experiment: precision patches, Kerbol as root") | `Far-1` | Done. With Kerbol as root, everything near a system (landed, orbit, scene starts, F9, reload, warp, SOI entry) is the same at 1e17 m (10 ly) as at 1e13 m; ships in the gap jump and drift by one double spacing (16 m at 1e17 m). The "busy game" at 1e16 m was a freeze in stock's `UtilMath.ClampRadians` (fix F-1). |
| Black holes (deep-sky steps 0 and 4) | `deep-sky-blackholes` | `docs/deep-sky-plan.md` | `Looks-Singularity` | Running: how black holes look now, Singularity on and off at runtime, a black look, Singularity support. |
| Flying between stars | not started | `docs/flying-plan.md` (accepted) | — | Waits for the full-scale experiments: they decide the layout (squeezed with a moving centre, or real scale with a moving root). |
| Deep sky, other steps | not started | `docs/deep-sky-plan.md` (accepted) | — | Eye look, 3D nebulae, nebula regions, volumetric galaxy map, wormhole looks, central black hole (step 8). |

## Open fixes
| # | Area | Problem | Found | State |
|---|---|---|---|---|
| P4-1 | Travel | Reload trips keep the old traveller vessel in memory: about 12 MB per trip (22 alive after 23 trips). Nothing in our code found holding them. | P4 step 8 | Open; for the correction pass |
| P4-2 | Travel | In-scene re-skins keep about 2.4 MB each (6.8 MB per two against a 5 MB allowance), released at the next scene change. | P4 step 8 | Open; for the correction pass |
| P4-3 | Travel | The trip transaction takes 1.3–1.6 s on the main thread (budget 1 s), mostly stock's two saves. The whole trip stays under 6 s. | P4 step 8 | Owner decision: accept one hitch per trip (recommended) or drop the backup save |
| R1 | Moving root | A Jump home from 8e20 m with the root at the far star freezes KSP (main thread busy, no log after the insert). Fine at 1e16 m and when the root moves home first. | exp-root | Fixed (9926406): with the moving root every trip takes the reload path and the root moves to the destination before the ship is built; the jump home from 8e20 m arrives 1e13 m from the root, SMA spread 1e-13, no exceptions. Cause of the in-scene freeze not pinned (no stack); the in-scene path is no longer used |
| R2 | Moving root | The root must move before anything takes the player to another system: trips, loads, Space Center, Tracking Station focus. | exp-root | Fixed (9926406, 9090dcf): moves before vessels are built: flight start (the arriving vessel's star, home for a launch), Space Center and editors (when requested, and at their game load), Tracking Station focus; ships in the gap carried, live or in the flight state. Found on the way: the Space Center built Kerbin's ships 8e20 m from the root and float positions put them around the root (10 ships in pgroot); fixed |
| R3 | Moving root | Orbit lines in the Tracking Station and map are drawn in coarse steps (about 130 km at 8e20 m) for systems far from the root. | exp-root, owner screenshot | Fixed by R2: the Tracking Station moves the root to the focused system; Kerbin's lines are smooth (`rule-ts-kerbin.png`). The in-flight map near the ship was already smooth |
| R4 | Moving root | The placeholder root's mass: too small breaks stock's time display, too large adds gravity in the gap. | exp-root | Open |
| R5 | Moving root | Career untested: Sentinel may hit the root's null orbit; contracts and comets. | exp-root | Open |
| R6 | Moving root | Ships time-warping across the gap far from the root. | exp-root | Open |
| R7 | Moving root | Stock code measuring distances in single precision goes to Infinity past about 1.8e19 m from home (e.g. `FlightIntegrator.cs:1336`); not hit yet because the local star lights the ship. | research 29 | Open |
| F-1 | Stock | `UtilMath.ClampRadians`/`ClampRadiansPI` loop forever on huge angles; the Maneuver Planner fed -2.7e13 rad and froze the game on a fast SOI entry from 1e16 m (also a stall of a second or so at 1e13 m). | exp-far-precision | Fixed on `exp-far-precision` (`StockFixes/ClampRadiansLoop.cs`, fa90ddf); needs merging. May be R1's in-scene freeze (UNVERIFIED) |
| F-2 | Stock | The date formatter throws an OverflowException every frame for times past about 2e16 s (Maneuver Planner transfer times at 1e17 m). | exp-far-precision | Fixed on `exp-far-precision` (`StockFixes/DateOverflow.cs`, fa90ddf); needs merging |
| F-3 | Stock | A ship falling straight at a star's centre gets a NaN orbit and is deleted; near-straight hyperbolas about Kerbol (fast ships in the gap) make the patched-conic solver throw every frame and skip the 50× slow-down before an SOI (the SOI entry itself still works). Seen at 1e13 m too. | exp-far-precision | Open; matters for warp drives (flying plan step 5) |
| F-4 | Gap precision | With Kerbol as root, ships in the gap jump and drift by one double spacing when positions are rebuilt (16 m at 1e17 m): close formations and docking in the gap fail past about 1e16 m. | exp-far-precision | Open; a moved root (exp-root) fixes it |
| S-1 | Stock | A terrain (PQS) error and sphere restart right after a teleport in `step7land`. | P4 step 8 | Seen once; not ours |
| S-2 | Stock | App launcher error when a sandbox save loads after a career save in one session. | P4 step 8 | Seen once; not ours |
| S-3 | Stock | Unloaded vessels keep a stale saved situation (`FLYING` in old saves) until loaded once. | P4 step 4 | Not fixed |

## Waiting on the owner
- P4-3 above.
- Taste values: P3 palettes, relief, crater density, sky and water colours, band contrast, star colour strength; star
  light (`docs/m2-results.md`, "Open"); thick atmospheres (some ocean worlds 1 100–3 400 kPa).
- After the experiments: real scale with a moving root, or the squeezed layout (`docs/flying-plan.md` F1).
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
| `Looks-EVE`, `Looks-Scatterer`, `Looks-Volumetric` | the main checkout | Visual mod checks (looks phase) |

Saves `pgtest` and `pgrings` are the owner's: tests never touch them.
