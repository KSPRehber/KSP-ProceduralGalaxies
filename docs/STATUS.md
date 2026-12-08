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
| Volumetric galaxy map; black-hole systems zoom on the map | `docs/deep-sky-plan.md` step 5 | Merged 2026-12-08 (PR #10, #11) |
| Real scale: moving root, stars at real light-year distances (flying plan steps 1–2) | `docs/flying-plan.md` | Merged 2026-12-08 (PR #12); R12 open |
| One sky frame for every system, Kerbol in other skies (flying plan step 3) | `docs/flying-plan.md` | Merged 2026-12-08 (PR #13) |
| Hiding non-travel bodies (cheat menu, display names, Blueshift, MechJeb) | `docs/how-it-works.md` | Merged 2026-12-08 (PR #14) |

## Active workstreams
| Workstream | Branch | Plan or research | KSP install | State |
|---|---|---|---|---|
| Moving root (real-scale galaxy) | `exp-root` | `docs/research/29-full-scale-galaxy.md` ("Experiment: moving the root") | `Root-1` | Prototype works out to 8e20 m when the root follows the player (behind `PG_ORIGIN_ROOT=1`). Fixing R1–R7 below. |
| Precision patches, Kerbol as root | `exp-far-precision` (fa90ddf) | research 29 ("Experiment: precision patches, Kerbol as root") | `Far-1` | Done. With Kerbol as root, everything near a system (landed, orbit, scene starts, F9, reload, warp, SOI entry) is the same at 1e17 m (10 ly) as at 1e13 m; ships in the gap jump and drift by one double spacing (16 m at 1e17 m). The "busy game" at 1e16 m was a freeze in stock's `UtilMath.ClampRadians` (fix F-1). |
| Flying between stars at real scale | `real-scale` (step 1 Core, step 2 the root in the product, c7a89dd) | `docs/flying-plan.md` (accepted 2026-12-08) | `Root-1`, `Fly-2` | Step 2 done on `real-scale` (d3d0bed), ready to merge: on the clean `Fly-2` the Space Center straight from the main menu 6/6, `fly2.py` all cases 124 pass (round 2; its 5 failures were F-3 once and the spawn probe, both fixed, round 3 trips and career 94/0), `p4step2.py trips` 75/0, `p4exit.py setup pick round` 158/0. Next: steps 3 and 4 and the hiding job (STATUS "Next"). Merge smoke test on Fly-2 (9c1d2c7, main's black holes and volumetric map with the root): Space Center from the main menu (sandbox, career), the volumetric galaxy map (shown far, faded at home), a black hole loaded with the black look, the root following it, its system view and the hand-off to KSP's map, Jumps home -> L -> home, fly2 scenes and reload: all pass, no exceptions or NaN; only gap carry fails (R12). |
| Flying step 3: one sky frame | `flying-sky-frame` (41a8505, from `real-scale`) | `docs/flying-plan.md` step 3 | `Sky-2` | Done, not merged: every system's sky in home's frame (FD10), Kerbol drawn in other skies (FD11). In game every shown star's sky point is within 0.000001° of its body from home, G and L (before FD10: 95–113° off); a Jump arrives from the origin star's direction (4.47°). No generated output changes. |
| Central black hole (deep-sky step 8) | `central-black-hole` (from main) | `docs/deep-sky-plan.md` "Central black hole" (C1–C7 accepted) | — | Core built (bf6b8b5): the centre's VBID and name, the black hole and S2, the `GalaxyObjects` resolver, S2 as the light, list and detail data; 790 Core tests, golden unchanged. Plugin part and probes C0.1–C0.8 wait for the real-scale step 2. Preview (`preview-central-bh` 5ebf36a, throwaway) loaded it in the Tracking Station; refocus failed because the galaxy map placed the centre as a sector star about 57 ly off and its nearest-star search skipped it; fixed there in `GalaxyMapMode`. The plugin part (after real-scale step 2) must carry that fix, the other `GenerateStar` call sites, a proper SOI exception and `TestSystems` through `GalaxyObjects`. |
| Hiding non-travel bodies | `hide-nontravel-bodies` (from `real-scale`) | `docs/how-it-works.md` (branch) | `Hide-1`, `Root-1` | Built: the root and parked slots kept out of the cheat menu pickers, Blueshift and MechJeb2 lists; parked slots named "PG unused slot NN". In game: Hide-1 (MechJeb2 2.15.4.0) names 21/21, cheat menu 10/10, MechJeb 3/3; Root-1 (Blueshift 1.19.1) Blueshift 6/6 (stars only Sun and the shown star; with the filter off it took PGSlot02, PGSlot40, PGSlot42 for stars), names 22/22. Not merged. |
| Volumetric galaxy map (deep-sky step 5, probe D0.4) | `deep-sky-volumetric-map` (bb1b637) | `docs/deep-sky-plan.md` step 5 (Built, In game) | `Map-1` | Done, not merged. The map draws the galaxy as a ray-marched volume (face-on as the old image, real depth tilted, a 3D edge-on galaxy with bulge and dust lane); it fades out up close as the old image did, and the old image stays as the fallback (`PG_MAP { volume = false }`). Owner's two fixes done: no vertical mirror on D3D11 (checked against the map's labels on D3D11 and OpenGL), gone once the stars resolve. March 0.9 to 1.5 ms at half of 1080p, 64 steps (budget 2 ms). Dust options pictured for the owner. |
| Deep sky, other steps | not started | `docs/deep-sky-plan.md` (accepted) | — | Eye look, 3D nebulae, nebula regions, volumetric galaxy map, wormhole looks. |

## Next (owner, 2026-12-08)
1. When real-scale step 2's regressions pass on a clean install: merge `real-scale` into `main` (PR).
2. Then in parallel, each on its own install copy: flying plan step 4 (unloaded destinations, approach loads, re-anchor in
   deep space, targets for empty positions, drifters); step 3 (one sky frame, loaded stars drawn where they are); hiding
   non-travel bodies (cheat menu, display names, Blueshift's star list and R10, MechJeb).
3. Then step 5 (warp drives) and the central black hole's plugin part (deep-sky step 8); then step 6 (exit tests).

## Open fixes
| # | Area | Problem | Found | State |
|---|---|---|---|---|
| P4-1 | Travel | Reload trips keep the old traveller vessel in memory: about 12 MB per trip (22 alive after 23 trips). Nothing in our code found holding them. | P4 step 8 | Open; for the correction pass |
| P4-2 | Travel | In-scene re-skins keep about 2.4 MB each (6.8 MB per two against a 5 MB allowance), released at the next scene change. | P4 step 8 | Open; for the correction pass |
| P4-3 | Travel | The trip transaction takes 1.3–1.6 s on the main thread (budget 1 s), mostly stock's two saves. The whole trip stays under 6 s. | P4 step 8 | Owner decision: accept one hitch per trip (recommended) or drop the backup save |
| R1 | Moving root | A Jump home from 8e20 m with the root at the far star freezes KSP (main thread busy, no log after the insert). Fine at 1e16 m and when the root moves home first. | exp-root | In the product (real-scale): every trip by reload with the root moved first; the stock loop fix shipped on main (PR #8) |
| R2 | Moving root | The root must move before anything takes the player to another system: trips, loads, Space Center, Tracking Station focus. | exp-root | In the product (real-scale, `Pool/OriginRoot.cs`): at `FlightState.Load` (Space Center, editors, flight) and Tracking Station focus; checked by `fly2.py scenes` |
| R3 | Moving root | Orbit lines in the Tracking Station and map are drawn in coarse steps (about 130 km at 8e20 m) for systems far from the root. | exp-root, owner screenshot | Fixed by R2 (the Tracking Station anchors on its focus) |
| R4 | Moving root | The placeholder root's mass: too small breaks stock's time display, too large adds gravity in the gap. | exp-root | Kept at mu 1e15 in the product |
| R5 | Moving root | Career untested: Sentinel may hit the root's null orbit; contracts and comets. | exp-root | Sentinel's walk stops at the root and the home guard's bounded search always runs (real-scale, `StockFixes/SentinelRootWalk.cs`); career contracts name no pool body or root (`fly2.py career`, `Root-1`). Comets and asteroids with Sentinel still unexercised |
| R6 | Moving root | Ships time-warping across the gap far from the root. | exp-root | A gap ship anchors on its nearest star, or on itself past 1e16 m (FD18, at flight start). Exact gap records keep parked gap ships exact while the root is elsewhere. Mid-flight re-anchor still to build (step 4) |
| R7 | Moving root | Stock code measuring distances in single precision goes to Infinity past about 1.8e19 m from home (e.g. `FlightIntegrator.cs:1336`); not hit yet because the local star lights the ship. | research 29 | A gap ship is lit by its nearest shown star (FD21, `ActiveStar`); untested at 2e19 m in the product |
| F-1 | Stock | `UtilMath.ClampRadians`/`ClampRadiansPI` loop forever on huge angles; the Maneuver Planner fed -2.7e13 rad and froze the game on a fast SOI entry from 1e16 m (also a stall of a second or so at 1e13 m). | exp-far-precision | In PR #8 (`stock-fixes-far`, c79ca1c): checked in game (1.2 ms at -2.9e9 rad; year 2147483647 at 3e16 s), round regression 151/0, CI green; waiting to be merged |
| F-2 | Stock | The date formatter throws an OverflowException every frame for times past about 2e16 s (Maneuver Planner transfer times at 1e17 m). | exp-far-precision | In PR #8 (`stock-fixes-far`, c79ca1c): checked in game (1.2 ms at -2.9e9 rad; year 2147483647 at 3e16 s), round regression 151/0, CI green; waiting to be merged |
| F-3 | Stock | A ship falling straight at a star's centre gets a NaN orbit and is deleted; near-straight hyperbolas about Kerbol (fast ships in the gap) make the patched-conic solver throw every frame and skip the 50× slow-down before an SOI (the SOI entry itself still works). Seen at 1e13 m too. | exp-far-precision | Open; matters for warp drives (flying plan step 5) With the root, one `_CalculatePatch` NullReferenceException on a Jump home in real-scale step 2 (a patch with no reference body as the traveller's orbit was written): guarded by `StockFixes/PatchWithoutReferenceBody` (d3d0bed; not seen again, guard not yet exercised). |
| F-4 | Gap precision | With Kerbol as root, ships in the gap jump and drift by one double spacing when positions are rebuilt (16 m at 1e17 m): close formations and docking in the gap fail past about 1e16 m. | exp-far-precision | Open; a moved root (exp-root) fixes it |
| R8 | Moving root | A Space Center loaded straight from the main menu crashed natively in Unity's directional shadow culling, on any install (Fly-2, and Root-1 with a fresh save): Kerbin's `BodyFrame` was never computed before the Space Center (the root's spawn order, the paused main menu), the KSC camera pivot read altitude -600 km, its height went NaN, both cameras went NaN. | flying step 2 | Fixed: 462d697 (one body update before `SetSpaceCentre`, Kerbin's parents reversed up to the root there) and the cause at spawn, a246a51 from the Fable agent's verification, cherry-picked as 5a9a6dc: Kerbin's orbit is reversed at spawn but Kerbol's was not, so `Planetarium.FindRootBody` stopped at the root and stock's startup update skipped Kerbin's branch; `AfterSpawn` now completes the chain. Space Center straight from the main menu 6/6 (sandbox and career) after both |
| R9 | Moving root | Kerbol's cloned scaled object put the sun's two coronas at the root: "Look rotation viewing vector is zero" in pairs at every scene. | flying step 2 | Fixed (c7a89dd): the root's scaled clone is stripped; one pair remains at spawn, before the sun is pointed back at Kerbol |
| R10 | Moving root | 600–750 stock `OrbitRendererBase.MakeLine` NullReferenceExceptions (from `OrbitRendererBase.Start`) when a career save loads into the Space Center with a root build. First put on Blueshift's space anomalies (Root-1), but the R8 run (2026-12-08) logged 663 on `Fly-2` with no Blueshift installed, at the moment the career save reached the Space Center, so they come with the root build itself; likely `MapView.OrbitLinesMaterial` not set there (UNVERIFIED). Blueshift also counts the root and hidden star slots as stars (step 0). | flying step 2 | Fixed (6444a86, `StockFixes/OrbitRendererDeferredStart`): a pool body hidden before its orbit renderer started started it at the Space Center after a save switch, where there is no map view, and stock `MakeLine` threw; the Start now waits for a scene with a map view (17 deferred and all 17 started in the Tracking Station; fly2 career 0 exceptions). Not Blueshift's |
| B-1 | Black holes | A 2 000 km orbit of an 8 M☉ black hole (period 5.8 s) reads 49 824 g in free fall; stock refuses to save there. 0.65 g at 50 000 km. | deep-sky step 4 | Fixed on `deep-sky-blackholes` (d18f468, `StockFixes/FreeFallGeeLag.cs`): the 20-frame acceleration average was compared with the latest gravity only; free fall now 0.005 g, save allowed, orbit kept; thrust still blocks |
| B-2 | Black holes | The map camera does not get close to a black hole in flight map view, in the Tracking Station after a flight scene, or in group 1 while group 0 holds a system; it is then too small to see. Fine in the TS before any flight. | deep-sky step 4 | Fixed on `deep-sky-blackholes` (d18f468, `StockFixes/MapPivotScale.cs`): a re-skin rescaled the slot the camera pivot hung under (×28 000); pivot scale put back, camera to 3 radii |
| B-3 | Black holes | The galaxy map does not draw black holes (no light), so they cannot be clicked there; the navigator can select them. | deep-sky step 4 | Fixed on `deep-sky-blackholes` (d18f468): dark markers on the galaxy map in views up to 120 ly, clickable |
| B-4 | Singularity | Adds a lensing renderer to the scaled camera at every scene start and never removes old ones (upstream). | deep-sky step 4 | Harmless so far |
| B-5 | Black holes | With discs on, a faint band in the disc plane out to the lensing sphere's edge and a greyer inside (owner screenshot): Singularity tests the disc against its whole plane and samples the image's clamped ends with a repeat wrap, mixing in our innermost row. | owner, 2026-12-08 | Fixed on `deep-sky-blackholes` (d18f468): the disc image's end rows are clear (`disc-v2.png`). Left: Singularity's own +1 level inside the sphere (0.7 on average), upstream, not visible |
| B-6 | Black holes | Zooming into a black-hole system on the galaxy map showed nothing: the system view's nearest-star search skipped black holes (kept apart since B-3), so the camera went to its 473 km limit at the black hole (HUD "0 km across") and never handed over to KSP's map (owner, PG 0.-25.18-5002). | owner, 2026-12-08 | Fixed on `fix-bh-map-zoom` (3ee7407, PR #11): the search includes black holes, the star drawn black; checked in game (`tools/ingame/bhzoom.py`) |
| B-7 | Black holes | A black hole's marker faded away while zooming in (owner screenshots): KSP's map, which the galaxy map hands over to for a system loaded in KSP, drew nothing for a black hole, and the galaxy map's marker went away with it. | owner, 2026-12-08 | Fixed on `bh-system-marker` (d403087, PR #15): the same marker on KSP's map (0.0 px apart across the hand-over; gives way to Singularity's shadow up close, stays without Singularity); dark star decided by kind on every path. Seen once: after loading a black-hole system over another star in the same Tracking Station session, the map camera reported the requested distance but the view stayed far out (B-2's symptom) |
| R11 | Moving root | MechJeb's "All planet phase angles" info item walks up to `Planetarium.fetch.Sun`; with the root above the pool stars that walk would hit the root's null orbit for a ship in a generated system. | hiding job (read from MechJeb's code, not run) | Open |
| R12 | Moving root | Across a Jump home <-> L, gap ships near L that have been through earlier root moves change their velocity relative to L by 20 m/s (twice L's own 10 m/s orbit about the root when L is the anchor, sqrt(1e15/1e13)); position error about 2e5-5e8 m over the 6 h skip. A gap pair placed fresh near L just before passes. History-dependent; not from the merge (main's changes don't touch gap carry). | merge smoke test (test-output/flying/step2-2026-12-08/merge-smoke/) | Open |
| R13 | Moving root | In the Tracking Station (and map view), a loaded system nobody looked at drew an orange-brown disc that stayed at the same screen spot while the camera turned (owner screenshot). Its planets' group was dormant: `DormantGroups` switched off their `ScaledMovement`, so their scaled objects froze while stock re-places scaled space around the camera every frame, and their renderers kept drawing. | owner, 2026-12-08 | Fixed on `fix-r13-far-star-marker` (d960c84, PR open): a dormant group's scaled renderers are hidden too and restored on waking; checked in the Tracking Station on home, L and G and in flight map view at home, L and G |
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
may run at once (temporarily two, owner 2026-12-08 evening): near stock, windowed, about 2048×1080 pixels in total. Check a running KSP by its folder
(`/proc/<pid>/cwd`), and take the install's lock (`ksp-<install>.lock` in the session scratchpad) before launching.

| Install | Mod build from | Used for |
|---|---|---|
| `Almost-Stock` | the main checkout's `GameData` (symlink) | Normal tests and the owner's play. Window 1920×1080, Terrain Detail 3, fps 120, vsync on: put back after any test. |
| `Looks-Singularity` | `deep-sky-blackholes` worktree | Black holes and owner previews, with Singularity 0.994 |
| `Sky-2` | `flying-sky-frame` worktree | Flying step 3 (sky frame) |
| `Root-1` | whichever worktree is being tested (now `real-scale`) | Moving-root experiments; has Blueshift 1.19.1, FireflyAPI and ModuleManager for warp-drive tests (flying plan step 5) |
| `Fly-2` | `real-scale` worktree | Real-scale step 2 |
| `Map-1` | `deep-sky-volumetric-map` worktree | Volumetric galaxy map |
| `Looks-EVE`, `Looks-Scatterer`, `Looks-Volumetric` | the main checkout | Visual mod checks (looks phase) |

Saves `pgtest` and `pgrings` are the owner's: tests never touch them.

Deleted 2026-12-08, finished: `Far-1`, `Sky-1`, `Fly-1`, `BH-View` (and their prefixes). Installs from before this mod (BCM, FAK1, KR-KSP, KR2-KSP, Lean-1 to 3, Live-Kit, Live-Test-A/B, MPC-1, RSS-RO, Stock-1, Stock-2) are the owner's other projects: never touch them.
