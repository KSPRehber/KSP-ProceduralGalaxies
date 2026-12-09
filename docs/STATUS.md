# Status

What is being worked on, what is broken, and what waits on the owner. Updated by whoever changes the state (agents
included): when a workstream starts, finishes or finds something, edit its row and the fix list in the same commit.
Design lives in the plan docs; results live in the results docs; this file only points at them.

**Updated:** 2026-12-09.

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
| Real scale: moving root, stars at real light-year distances (flying plan steps 1–2) | `docs/flying-plan.md` | Merged 2026-12-08 (PR #12); R12 fix (PR #17), R13 fix (PR #16), black-hole marker (PR #15) |
| One sky frame for every system, Kerbol in other skies (flying plan step 3) | `docs/flying-plan.md` | Merged 2026-12-08 (PR #13) |
| Hiding non-travel bodies (cheat menu, display names, Blueshift, MechJeb) | `docs/how-it-works.md` | Merged 2026-12-08 (PR #14) |
| Central black hole: the galactic centre as a destination, S2's light, black-hole flare | `docs/deep-sky-plan.md` step 8 | Merged 2026-12-09 (PR #19); open R14, R15 |
| Flying step 4: unloaded destinations (flight records, approach guard, empty-point targets, re-anchor, drifters) | `docs/flying-plan.md` step 4 | Merged 2026-12-09 (PR #22); open R16, R17 |

## Active workstreams
| Workstream | Branch | Plan or research | KSP install | State |
|---|---|---|---|---|
| Deep sky, other steps | not started | `docs/deep-sky-plan.md` (accepted) | — | Eye look, 3D nebulae, nebula regions, wormhole looks (the volumetric map is on main). |
| Surface features investigation (research 30 and a plan for a later ultracode build) | `surface-features-plan` (docs only) | `docs/research/30-surface-features.md`, `docs/surface-features-plan.md` | none (offline) | Done 2026-12-09: baseline 836 effective large-feature looks over 67,454 bodies (seven archetypes 84 %, 15.5 % break physics); catalog of 202 features (SF-01 to SF-202), planet state layer, consistency rules, compatibility matrix; plan of 44 units in 8 waves. Owner 2026-12-09: SQ1-SQ12 as recommended; docs merged; the build is a later ultracode session, starting with wave 0 alone. |
| Multiple galaxies at real scale (research 31 and a plan) | `multi-galaxy-plan` (docs only) | `docs/research/31-multiple-galaxies.md`, `docs/multi-galaxy-plan.md` | none (offline) | Written 2026-12-09: staged scope (A the home galaxy's satellites, B a Local Group, about 80 galaxies; no endless universe); home stays byte-identical; travel between galaxies by Jump, then wormholes (time is the blocker: UT cap 1e12 s); build after flying steps 4-6. Owner 2026-12-09: MQ1-MQ13 as recommended; docs merged. |
| Multi-galaxy probe M0.1: Kerbol far from the root | `mg-probe-m01` (from main; dev route only, not for merge) | `docs/multi-galaxy-plan.md` step 0 | `Fly-3` | Started 2026-12-09: anchor 1.5e21, 2.4e22 and 1e24 m from Kerbol; logs, frame time, scenes, root moved back home. |
| Surface features build, wave 0 (foundation, no visible change) | `sf-integration` (from main; unit branches `sf/W<n>-<name>`) | `docs/surface-features-plan.md` wave 0, research 30 | none (offline; one in-game pin check afterwards) | Paused 2026-12-09 night (owner: halt for today). W1 (measurement) built on `sf/W1-measurement` (9b63562, pushed): Core 876, golden OK under .NET and Mono, reproduces the v4 baseline (835.8 / 292.0 / 1,710.3); determinism review passed, physics and cost reviews to rerun on resume. W2-W8 not started. |
| Flying step 5a: warp drives, Blueshift first | `flying-step5` (from main) | `docs/flying-plan.md` step 5 | `Root-1` (Blueshift 1.19.1) | Started 2026-12-09: detection, the Blueshift adapter (`IWarpDrive`), drive card, gate row and disengage (FD12, FD13), Blueshift zones, saving while engaged, a test craft, `fly5.py`. |
| Finished experiments | `exp-root`, `exp-far-precision` (fa90ddf) | research 29 | — | Both done; `exp-root` became the moving root on main (PR #12). Kept for reference. |

## Next (owner, 2026-12-09)
1. Flying plan step 4 (unloaded destinations, approach loads, re-anchor in deep space, targets for empty positions,
   drifters) on `flying-step4`.
2. Then step 5 (warp drives, Blueshift first) and the central black hole's plugin part (deep-sky step 8); then step 6
   (exit tests).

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
| R6 | Moving root | Ships time-warping across the gap far from the root. | exp-root | A gap ship anchors on its nearest star, or on itself past 1e16 m (FD18, at flight start). Exact gap records keep parked gap ships exact while the root is elsewhere. Mid-flight re-anchor built on `flying-step4` (not merged): "Re-anchor here" past 1e16 m from the root, automatic once another vessel is loaded within 2.5 km, and before an undock; in game 1.9e16 m → 1e13 m in 3.5 s, a pair then held to 9 mm across a 10× rails cycle (`fly4.py` deepspace, formation). The undock hold is not yet exercised in game; see R16, R17 |
| R7 | Moving root | Stock code measuring distances in single precision goes to Infinity past about 1.8e19 m from home (e.g. `FlightIntegrator.cs:1336`); not hit yet because the local star lights the ship. | research 29 | A gap ship is lit by its nearest shown star (FD21, `ActiveStar`); untested at 2e19 m in the product. Flying step 4 needed no change here (its flights stay within 40 ly, 4e17 m) |
| F-1 | Stock | `UtilMath.ClampRadians`/`ClampRadiansPI` loop forever on huge angles; the Maneuver Planner fed -2.7e13 rad and froze the game on a fast SOI entry from 1e16 m (also a stall of a second or so at 1e13 m). | exp-far-precision | Fixed on main (PR #8, `StockFixes/ClampRadiansLoop.cs`, `StockFixes/DateOverflow.cs`): 1.2 ms at -2.9e9 rad; year 2147483647 at 3e16 s |
| F-2 | Stock | The date formatter throws an OverflowException every frame for times past about 2e16 s (Maneuver Planner transfer times at 1e17 m). | exp-far-precision | Fixed on main (PR #8, `StockFixes/ClampRadiansLoop.cs`, `StockFixes/DateOverflow.cs`): 1.2 ms at -2.9e9 rad; year 2147483647 at 3e16 s |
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
| R12 | Moving root | Across a Jump home <-> L, gap ships near L that have been through earlier root moves change their velocity relative to L by 20 m/s (twice L's own 10 m/s orbit about the root when L is the anchor, sqrt(1e15/1e13)); position error about 2e5-5e8 m over the 6 h skip. A gap pair placed fresh near L just before passes. History-dependent; not from the merge (main's changes don't touch gap carry). | merge smoke test (test-output/flying/step2-2026-12-08/merge-smoke/) | Fixed on `fix-r12-gap-velocity` (98e9f10, PR #17, not merged): cause: kept gap records named the star nearest when captured; ships near L captured while L was hidden stayed on Kerbol, so each move between home and L carried them with Kerbol's speed about the root. Kept records now must name the nearest shown star (else captured again) and advance in a straight line to the move's time. Per move the velocity against the star changes by at most 2.2e-7 m/s; r12.py 68/0, fly2.py 129/0, p4step2 trips 75/0 |
| R13 | Moving root | In the Tracking Station (and map view), a loaded system nobody looked at drew an orange-brown disc that stayed at the same screen spot while the camera turned (owner screenshot). Its planets' group was dormant: `DormantGroups` switched off their `ScaledMovement`, so their scaled objects froze while stock re-places scaled space around the camera every frame, and their renderers kept drawing. | owner, 2026-12-08 | Fixed on `fix-r13-far-star-marker` (d960c84, PR open): a dormant group's scaled renderers are hidden too and restored on waking; checked in the Tracking Station on home, L and G and in flight map view at home, L and G |
| R14 | Black holes | Stock's scaled camera stops drawing at 1e9 scaled units (about 6e12 m): the centre's black hole and disc are not drawn from 1e13 m, only its map marker. | deep-sky step 8 (C0.7) | Open: raise the far clip while an attached black hole is beyond it, or accept (the disc would be about 9 px there) |
| R15 | Travel | A Jump to the galactic centre arrives near-parabolic; the capture node asks for 4.26e6 m/s, so the ship plunges and leaves unless the player has that. | deep-sky step 8 (C0.8) | Open: for the drives (flying step 5) or the arrival rule |
| R16 | Moving root | A ship nearly at rest about the root (under about 1 m/s) has a near-radial orbit about it; rails positions then coarsen: a 58 m pair 1e13 m from the root moved 6.1 m across a 10× rails cycle. At 2 km/s the same pair held to 4–9 mm. A ship that left a system keeps km/s, so only a ship stopped on purpose (or a test route) gets here. | flying step 4 (`fly4.py` formation) | Open; a re-anchor could give a stopped ship a small sideways speed about the root, or keep it on a straight-line record |
| R17 | Moving root | The re-anchor carries every ship from its orbit about the old root; 1.9e16 m out those hold positions only to metres, so two ships near each other moved up to about 10 m relative to each other (63 → 53, 58 → 67, 63 → 73.5, 58 → 52.6 m over four runs). The automatic re-anchor fires as a ship comes within 2.5 km, before docking, so not seen as a problem. | flying step 4 (`fly4.py` formation) | Open; fix: carry the other loaded ships by their live offsets from the active one |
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
may run at once (owner 2026-12-09, counting the owner's own game): near stock, windowed, about 2048×1080 pixels in total. Check a running KSP by its folder
(`/proc/<pid>/cwd`), and take the install's lock (`ksp-<install>.lock` in the session scratchpad) before launching.

| Install | Mod build from | Used for |
|---|---|---|
| `Almost-Stock` | the main checkout's `GameData` (symlink) | Normal tests and the owner's play. Window 1920×1080, Terrain Detail 3, fps 120, vsync on: put back after any test. |
| `Looks-Singularity` | `central-bh-plugin` worktree (merged; save `pgcentre` for a preview) | Central black hole (deep-sky step 8) and owner previews, with Singularity 0.994 |
| `Sky-2` | `flying-sky-frame` worktree | Flying step 3 (sky frame) |
| `Root-1` | whichever worktree is being tested (now `flying-step5`) | Moving-root experiments; has Blueshift 1.19.1, FireflyAPI and ModuleManager for warp-drive tests (flying plan step 5) |
| `Fly-2` | `flying-step4` worktree (merged) | Flying step 4; next: step 5 tests if no Blueshift is needed |
| `Map-1` | `deep-sky-volumetric-map` worktree | Volumetric galaxy map |
| `Looks-EVE`, `Looks-Scatterer`, `Looks-Volumetric` | the main checkout | Visual mod checks (looks phase) |

Saves `pgtest` and `pgrings` are the owner's: tests never touch them.

Deleted 2026-12-08, finished: `Far-1`, `Sky-1`, `Fly-1`, `BH-View` (and their prefixes). Installs from before this mod (BCM, FAK1, KR-KSP, KR2-KSP, Lean-1 to 3, Live-Kit, Live-Test-A/B, MPC-1, RSS-RO, Stock-1, Stock-2) are the owner's other projects: never touch them.
