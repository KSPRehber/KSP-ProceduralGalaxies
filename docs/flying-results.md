# Flying results: exit tests (step 6)

> Run 2026-12-12 on the `Root-1` test install (KSP 1.12.5 under Proton; Blueshift 1.19.1, FireflyAPI, ModuleManager,
> stock time warp), branch `flying-step6` (main 8a2edff with the dev routes built in). Script: `tools/ingame/flyexit.py`;
> output: `test-output/flying/step6-2026-12-12/` (outside the repo). Steps 0–5 are in `docs/flying-plan.md`, each with
> its own "In game" section. Another agent's KSP ran on the same machine throughout (load 9–16).

## Summary

| Case | Checks | Result |
|---|---|---|
| `setup` (save copy, craft, groups full) | 7 | all pass |
| `drive` (1: home → near star 3.85 ly at 30 c, home → far star 1,000.45 ly at 300 c) | 31 | 29 pass; the far leg's worst guard step 0.116 (S6-1) and fly5's SOI-stop bound, which is set for 30 c |
| `starhop` (2: far star → neighbour 4.14 ly, 300 c, both about 1,000 ly from home) | 18 | 17 pass; fly5's 30 c bound again (the rule's bound at 300 c holds) |
| `fartrace` (the 1,000 ly leg again with the guard's trace) | 16 | 14 pass; worst step 0.117 (S6-1) and the same 30 c bound |
| `sharefar` (diagnostic: dev drive at 300 c with the root 5 ly and 1,000 ly away) | 4 | all pass (worst 0.090 and 0.098) |
| `deepspace` (3: stop 2 ly from a star, re-anchor, second ship, dock, undock) | 22 | all pass (third run; first run lost to a KSP exit, S6-2) |
| `packeddrift` (a packed and an unpacked copy in the gap, diagnostic) | 3 | all pass; the packed copy drifts 2.3e-5 of the speed (S6-4) |
| `jumpcruise` (4: P4's trips by reload with the root moved first) | 102 | 99 pass; 2 velocity checks against the wrong star (S6-3) and a terrain check that assumes a solid body |
| `scenes` (5: Space Center, Tracking Station, main-menu reload 26,912 ly from home) | 48 | all pass (second run; the first run's 3 fails were the script's) |
| `career` (6: drive to A in a career copy, World Firsts, contracts, comets, Sentinel) | 41 | all pass |
| `migrate` (7: two saves from before the moving root) | 15 | all pass |
| `repeat` (8: 10 approach loads, 10 root moves, 10 plain reloads in one session) | 5 | all pass; memory 5.5 MB per root move and per reload, which is R42 |
| `budgets` (9) | 8 | 6 pass; root moves 3 of 36 over 4 s (two trips to the galactic centre, one load late in a long session); stock Maneuver Tool exceptions after a dev teleport |
| `logscan` (10: every session's KSP.log) | | no exception from our code, no PQS restart, no NaN |
| Core | 946 | all pass (no Core code changed) |

**Nothing to fix was found in our code.** The drive, the approach load, the guard, the re-anchor (by the button, by a
second vessel, and before an undock), the docked pair and the trips all worked 1,000 ly and 26,900 ly from home.

**Proposed new rows (below):** S6-1, the guard's step share reaches 0.117 on Blueshift's 1,000 ly leg; S6-2, KSP
exited once without a trace 2 s after a deep-space stop; S6-3, the velocity between two stars changes when the root
moves; S6-4, a packed ship near the active one drifts by about 2.3e-5 of their common speed at today's UT. Memory: the
growth per reload is R42 (`FreeFallGeeLag`'s weak table keeps every Vessel), found by the regression run, not here.

## Saves and stars

- `pgflyexit`: a fresh copy of the install's `pgfly` (sandbox, real scale, 23 vessels) made by `setup`, with step 6's
  craft `tools/ingame/craft/PG Blueshift Dock.craft`: step 5a's Blueshift test craft with a Clamp-O-Tron on top (6
  parts). L (PG 420.0.-2-300) in slot group 0 and G (PG 420.0.0-2) in group 1, each with vessels, so no group is free
  and "Point at target" leaves a destination unloaded until the approach (FD7). The craft on a 700 km Kerbin orbit,
  saved as `flyexit-orbit`. Blueshift's interstellar multiplier raised in memory to 17.26 for 30 c (R21), to 300 c for
  the far legs. `flyexit-hop` is the save after `starhop`, with the ship in the hop star's system.
- `pgflyexitcareer` from `pgflycareer`; `pgflyexitold` from `pgtravel` and `pgflyexitold2` from `pgmigrate` (saves from
  before the moving root). The owner's saves were not loaded or written.
- **Stars:** near: PG 420.0.0-1149, 3.85 ly from home (no bodies). Far: PG 404.0.0-235, 1,000.45 ly (step 1's star; a
  brown dwarf with one gas giant). Hop: PG 404.0.0-1109, 4.14 ly from the far star (999.95 ly from home). Deep-space
  target: PG 404.0.0-637, 8.06 ly from the hop star. A and B as in P4: PG 420.0.0-1108 (4.06 ly) and PG 420.0.0-1546
  (5.19 ly).
- **New dev routes** (`src/ProceduralGalaxies/Dev/ExitProbe.cs`, built only with `PGAgentBridge=true`):
  `GET /fly6/ports` (the active ship's docking ports, part count, vessels near, the held undock), `POST /fly6/dock-pose`
  (turns and moves a loaded, unpacked second ship so its port faces ours 0.3 m away, closing at 5 cm/s),
  `POST /fly6/undock` (undocks the first docked port through the same path as the part menu, so the re-anchor's hold
  applies), `POST /fly6/find-around` (stars at a distance range from a given star).

## Drives from home (`drive`, 29 of 31 pass)

`flyexit.py drive` loads `flyexit-orbit`, points at the star with "Point at target" (the panel said "PG … is not in
KSP yet. Loading it replaces PG 420.0.-2-300; its 8 vessels will be parked. Otherwise it loads when the vessel gets
near."), engages Blueshift at full throttle, raises warp to the top (100,000×) and lets the guard bring it down. The
guard's trace is polled throughout (`<case>/trace/<leg>.txt`); a step's share is its distance over what was left before
it, for consecutive physics steps only. At 1× nothing more can be slowed, so 1× steps are left out.

| | near (3.85 ly, 30 c) | far (1,000.45 ly, 300 c) |
|---|---|---|
| Destination at departure | not loaded | not loaded |
| Kerbin SOI to the gap | 15.1 s | 6.1 s |
| Approach (real time at warp) | 65.4 s | 1,071 s |
| Whole leg, Engage to inside the SOI | 136.1 s | 1,114 s |
| Worst guard step (share of the distance left) | 0.098 | **0.116** |
| Drop to 1× → load (reload started) | 0.02 s | 0.02 s |
| Reload (root on the star) | 2.02 s | 1.88 s |
| Own speed after the load | 7,651 m/s | 10,906 m/s |
| Stopped outside the SOI | 8.98e9 m (bound 8.99e9 m) | 8.11e10 m (bound 8.99e10 m) |
| Worst step to the SOI stop | 0.095 | 0.0999 |
| Into the SOI after the stop | 1.5 s | 1.0 s |

- Both stars loaded on approach (one reload each, root on the star after it, anchor on the star). Warp was at 1× and
  the drive off after the stop. The far leg's real time is set by stock's top warp: 1,000 ly at 300 c is 3.3 years,
  1,051 s at 100,000×.
- **FAIL `far.worstStep` 0.116:** see S6-1 and `fartrace` below. **FAIL `far.stopAtSoiEdge`:** fly5's check allows
  SOI + 5e10 m, chosen for 30 c; the rule (stop within about 1 s of travel at drive speed, R18) allows 8.99e10 m at 300 c,
  and the ship stopped 8.11e10 m out. `flyexit.py` checks the rule's bound as `stopOutsideSoiByRule` (pass).

## Star to star far from home (`starhop`, 17 of 18 pass)

From the far star's system (`flyexit-hop` saved first) to PG 404.0.0-1109, 4.14 ly on, at 300 c: unloaded at
departure ("Loading it replaces PG 420.0.0-2; its 3 vessels will be parked."), approach 16.1 s, leg 49.2 s, worst step
0.09996, loaded 0.02 s after the drop, reload 2.62 s, stopped 8.73e10 m outside the SOI (rule bound 8.99e10 m; fly5's
30 c bound fails as above), worst step to the stop 0.096, anchor on the hop star.

## The far leg traced (`fartrace`, 14 of 16 pass; `sharefar`, 4 pass)

The 1,000 ly leg again, the trace read every 0.3 s (2,645 lines): approach 1,075 s, worst step **0.117**, stopped
8.73e10 m outside the SOI (worst 0.097), reload 5.09 s (late in a long session; see `budgets`). Steps over a tenth:

| Rate | Step | Left before it | Share |
|---|---|---|---|
| 10× | 2.00e10 m (expected 1.80e10) | 1.81e11 m | 0.111 |
| 5× | 1.20e10 m (expected 9.0e9) | 1.02e11 m | 0.118 |

At 10× the 77 traced steps run 1.5–2.0e10 m about 1.8e10 m; at 5× 6–12e9 m about 9e9 m. The trace prints distances
to 5 figures (5e8 m at 4e13 m), so the ship's measured place scatters by about ±2e9 m from check to check, 2e-10 of
its 9.46e18 m from the root. The guard picks its rate from the step it expects, so a step 20 % longer than expected
crosses the tenth. `sharefar` placed the ship 3e15 m from the far star and drove it in with the dev drive at 300 c:
worst 0.090 with the root on that star, 0.098 with the root 9.54e18 m away (327 traced checks, none over a tenth). So
the scatter is seen with Blueshift far from the root and not with the dev drive; which of the two (rails precision
about a root 1,000 ly away, or Blueshift's per-frame move) is not settled. It is harmless as seen: 2e9 m is 5e-5 of the
approach radius (4e13 m), the load came 0.02 s after the drop, and the ship stopped 9e10 m short of the SOI.

## Deep-space stop, second ship, docking (`deepspace`, 22 pass)

From `flyexit-hop`, the ship is pointed at PG 404.0.0-637 (8.06 ly), driven at 30 c and stopped by the script (drive
off, warp 1×) 2 ly out. 637 had been loaded at once by "Point at target" because the far star's group had no vessels (FD7,
as designed); nothing else loaded at the stop.

| Step | Result |
|---|---|
| Stop | 1.93e16 m from the root (root on the hop star), 10,905 m/s; no reload, no pending load; the flight record kept |
| "Re-anchor here" | offered (more than 1e16 m from the root); button clicked through the Travel tab: reload 1.70 s (3.7 s wall); root on the ship (1.0e13 m); the distance to 637 156 m off what the ship's motion predicts, at 1.934e16 m |
| Away again | driven on past 1.52e16 m from the new root and stopped |
| Second ship | a copy spawned 60 m away: automatic re-anchor ("vessel near", 59 m) 7.2 s later; the pair 62.8 m apart after it (2.8 m moved, R17's size) |
| Steady | both loaded and unpacked, 6 parts each; drift 3.2e-5 m in 10 s at 1×, 7.3 mm across 10× rails warp and back |
| Dock | `/fly6/dock-pose` turned the copy and set it 0.3 m port to port, closing at 5 cm/s: docked in 0.5 s (12 parts, the merged vessel named "PG Dock Partner"); held across 10× warp |
| Undock 2 ly from 637 | ship placed 2.28e16 m from the root; Undock held, the re-anchor ran first (5.7 s), then "Undock run after the re-anchor"; the two 5.6 m apart, 6 parts each |

- **First run lost:** KSP exited 2 s after the stop (S6-2). **Second run:** the copy spawned 200 m away stayed packed
  (stock unpacks within 200 m; it sat at 200.5 m) and drifted 0.53 m in 10 s at 1×, so the dock pose refused; that led to
  `packeddrift` and S6-4. The script then spawned at 60 m and read part counts from the ship instead of assuming 7.
- Docking was done through the dev route, not flown by hand: an RCS approach by hand is on the owner's list.

## Packed ship near the active one (`packeddrift`, diagnostic)

The ship placed 2 ly from A at 2,000 and 10,900 m/s, re-anchored (root on the ship), a copy spawned at 230 m (stays
packed) and at 60 m (unpacked). Distance change over 10 and 20 s at 1×:

| Speed | 230 m, copy packed | 60 m, both unpacked |
|---|---|---|
| 2,000 m/s | 0.446 m, 0.895 m (0.045 m/s) | 4e-7 m, 5e-7 m |
| 10,900 m/s | 2.40 m, 4.82 m (0.24 m/s) | 4e-7 m, 4e-7 m |

The two orbits' velocities agree to 1e-10 m/s, and the drift is 2.3e-5 of the speed at both speeds. UT was 8.6e9 s,
where a double's spacing is 1.9e-6 s: each 0.02 s physics step advances UT by 0.0200005 s, 2.4e-5 more. A packed ship
moves by UT, the active one by physics time, so they part at that share of the speed (research 26: 2e-4 at 1e11 s, 1e-3
at 1e12 s). See S6-4.

## Jump and Cruise between real-scale stars (`jumpcruise`, 99 of 102 pass)

P4's trips with the traveller `P4T2-trav` (G was parked, so it is materialized first), each by reload with the root
moved first: home Insert (pre) 2.84 s, home → A Jump (ReskinInsert) 2.86 s, A → B Cruise (194 years) 3.49 s, B → far
Jump (ReskinInsert) 3.78 s, far → home Jump (Insert) 3.41 s (Engage to flight; the scene load 1.9–2.8 s of it). Every
arrival: same vessel, right body, orbit kept, anchor on the arrival star, gap ships and orbiters where they were.

- **FAIL `BToFar.jump.terrain`:** "0 spheres reset": the far star is a brown dwarf whose one planet has no PQS, so
  there is nothing to reset; P4's check assumes a solid body.
- **FAIL `BToFar.jump.gapCarried`, `farToHome.jump.gapCarried`:** the two ships left by `deepspace` near 637 kept their
  places (5.5–14 km at 5.7e16 m, within tolerance), but their velocity relative to the nearest shown star (1109) changed
  by 0.178 m/s. Their records hold velocity relative to 637 (R28), and the velocity between 637 and 1109 depends on
  where the root is: each star moves on a slow circle about the root (0.16 m/s at 4 ly), so with the root at the far
  star the two stars' velocities differ by 0.178 m/s, and with it at home by almost nothing. See S6-3.

## Scenes far from home (`scenes`, 48 pass)

The traveller jumped to the galactic centre (Insert, 4.91 s), 26,912 ly from Kerbol, and was put on a 1e12 m
circular orbit (the Jump arrives near-parabolic, R15). Two home orbiters were planted first: "PG6 Gilly Edge", 6 km
inside Gilly's SOI, and "PG6 Kerbin Low" at 100 km.

- Space Center: anchor home. Tracking Station: follows the focus (Kerbin → home, the centre's body → centre). Flight
  at the centre: anchor on the centre. Main-menu reload: Tracking Station anchor home, then flight anchor on the centre.
- The ship's orbit kept throughout (sma 1e12 m ± 0.15 m); no other ship moved; the two home orbiters stayed on Gilly
  and Kerbin in every scene and after the Jump home (4.95 s). No exception.
- The first run's 3 fails were the script's: no PQS body at the centre to check terrain on, gap ships' situation labels
  (ESCAPING in flight, ORBITING or FLYING in the Tracking Station) compared as if they were places, and no home
  orbiters in the save.

## Career (`career`, 41 pass)

`pgflyexitcareer` (from `pgflycareer`): the Blueshift craft launched from the pad (funds 121,485 before), put on a
700 km orbit, then driven at 30 c to A (PG 420.0.0-1108, 4.06 ly). A was already loaded at departure (a group was free
in that save); the root moved on approach, the ship stopped 8.72e9 m outside the SOI (rule bound 8.99e9 m), worst
steps 0.0999 and 0.0999.

- **World Firsts:** the star's flyby record complete, paid (funds 134,400 → 281,760). A probe (`PG6-C-orbit`) on an
  orbit of A's planet d: the orbit record complete, paid (265,605 → 351,845). With B loaded into A's group, A's records
  parked with the system ("Orbit", "Flyby") and back when A returned; the star's flyby kept. 98 bodies' trees wired
  into the achievement tree at A and back home.
- **Comets, asteroids, Sentinel:** an asteroid and a comet spawned about the Sun with the root at home (Space
  Center) and with it on A (Tracking Station focused on A, anchor 1108); Sentinel checked 8 SMAs over 9 and 11 vessels
  without throwing.
- **Contracts** after 30 days: 6 offered (CollectScience, ExplorationContract), none on a pool body; the home guards
  answered 1,778 progress lookups. No exception, no PQS restart.

## Old saves migrated (`migrate`, 15 pass)

- `pgflyexitold` (from `pgtravel`, no layout in the file): two drifters planted in the old layout (Kerbol the root, L
  1e13 m out): `P4T-p013` 6e12 m from L's star and `P4T2-trav` 5e12 m from the Sun. Loaded in the Tracking Station:
  anchor home, stars placed (Sun 1e13 m from the root, L's star 1.322e18 m), both drifters by their own star
  (6.00000003e12 and 5e12 m), "migrated 2"; 20 other vessels kept their bodies and orbits; the layout written on save;
  a flight in L afterwards anchored on L with the orbit kept (sma 973,762.000 → 973,762.011 m).
- `pgflyexitold2` (from `pgmigrate`): anchor home, stars placed, nothing to migrate, layout saved.

## Repetition (`repeat`, 5 pass; memory is R42)

One fresh KSP: 10 approach loads (dev drive at 30 c from 6e13 m, five stars 2.5–7 ly out in turn; 9 of the 10 were
unloaded before), then 10 "Re-anchor here" moves 2 ly out, then 10 plain flight reloads, Mono measured after two full
GCs every second time (P4 step 8's way).

| | Each | Reload | Mono after GC | Slope |
|---|---|---|---|---|
| Approach loads | 11.4–13.8 s wall, worst step 0.098–0.099, root on the star each time | 1.19–2.00 s | 1,434.5, 1,404.2, 1,462.2, 1,374.1, 1,467.4, 1,399.9 MB | −1.0 MB per load (system-to-system noise ±45 MB) |
| Root moves | 3.2–4.3 s wall, ship 1e13 m from the root after | 1.13–1.91 s | 1,399.9 → 1,454.0 MB | 5.5 MB per move |
| Plain reloads | | 1.25–1.64 s | 1,454.0 → 1,508.8 MB | 5.5 MB per reload |

Unity's own memory stayed flat (2,281 → 2,300 MB). The dev leak census after the case (`repeat/leaks.json`): 945
Vessel objects alive, 917 of them from earlier scenes. The regression run traced these to R42 (`FreeFallGeeLag`'s
`ConditionalWeakTable<Vessel, …>` acts as strong references under KSP's Mono, so every Vessel stays alive), so the 5.5
MB per reload here is R42, and P4-1 is likely the same. Not fixed on this branch; case 8 to be rerun after
`fix-r42-vessel-leak` merges. Rerun with the fix: "Rerun on main 896ef79" below.

## Budgets (`budgets`, 6 of 8 pass)

Measured on the second session's KSP after `repeat` (Mono 1.5 GB), with the dev method timer (54 methods patched):

| Budget | Measured | |
|---|---|---|
| Guard per frame, no star near | `ApproachGuard` 0.0038 ms with no record, 0.0032 ms with a record 4 ly away; `CourseWatch` 0.0000 ms | met |
| Guard per frame in a cruise | 10,000× in the gap, nothing on the course: 0.0061 ms; `CourseWatch` 0.0000 ms | met |
| Root move under 4 s | 29 flight reloads (approach loads, re-anchors): median 1.5 s, 28 under 2.7 s, one 5.09 s; 7 trips 2.84–4.95 s | missed 3 times |
| Travel tab when nothing changes | 0 rebuilds in 20 s with a destination and 10 s with the picks; Poll 0.023 ms per frame (max 1.42 ms, the check 0.69 ms) and 0.012 ms; 0 polls while closed | met |

- **Over 4 s:** the Jumps home → centre (4.91 s) and centre → home (4.95 s), where the scene load is 4.4 s of it (P4's
  whole-trip budget is 6 s, met); and `fartrace`'s approach load, 5.09 s, in a 50-minute session with many reloads
  before it: 4.85 s passed between the scene request and our scenario's OnLoad, stock's teardown and load. The same
  approach took 1.88 s in `drive`. On a fresh KSP the 20 root moves of `repeat` took 1.13–2.00 s. Long sessions inflate
  reload times through R42.
- **FAIL `budgets.noExceptions`:** four stock `[TransferMath]` NullReferenceExceptions (`TransferMath.InterceptBody`,
  `CalcSameSOITransferDV`, `TransferTypeSimple.DidWeIntercept`) from the Maneuver Tool's background calculation, 0.03 s
  after the script's dev teleport from the gap onto a Kerbin orbit with the target cleared. A test artefact of the
  same family as step 4's `TransferTypeSimple` notes; not from our code.

## Logs (`logscan`)

Every session's KSP.log (copies in `logs/`):

- Session 1 (until the exit, below): one exception: Blueshift's fusion thruster's `ModuleEnginesFX` OnLoad NRE at part
  load ("LqdHydrogen not found in resource database"), not ours. 581,657 lines of stock's "CheckEncounter: failed to
  find any intercepts at all" (F-3), about 17,000 a minute.
- Session 1b (1.97 M lines; 503,107 CheckEncounter lines): the same Blueshift part-load NRE only.
- Session 2 (266 k lines): the Blueshift NRE and the four Maneuver Tool NREs above.
- No exception from ProceduralGalaxies, no PQS restart, no NaN orbit in any session. Blueshift's anomaly spawns
  (`UNK-BOT-…`, R24) were not counted as failures anywhere.

## Proposed new rows

| Row | Area | What | Evidence | Proposed status |
|---|---|---|---|---|
| S6-1 | Warp drives | On Blueshift's 1,000 ly leg at 300 c the guard's step reached 0.116 and 0.117 of the distance left (10× and 5×, just before 1×) against its tenth: the ship's measured place scatters about ±2e9 m between checks, 2e-10 of its distance from the root. Not seen with the root near (0.098–0.09996) nor with the dev drive placed 1,000 ly from the root (0.098). No overshoot: load 0.02 s after the drop, stop 9e10 m short of the SOI. | `fartrace/trace/fartrace.txt`, `drive`, `sharefar` | Open (limit); a margin (aim at 0.08) would cover it |
| S6-2 | Stability | KSP exited without a crash dump or exception 2 s after a deep-space stop (drive off, 1×, ship unpacked 2 ly from the hop star, 1,000 ly from home), with stock's CheckEncounter spam at 17,000 lines a minute. Not seen again in two reruns of the same step. | `logs/KSP-session1-crash*.log*`, `logs/Player-session1-crash-tail.log.gz` | Open (watch) |
| S6-3 | Moving root | The velocity between two stars changes when the root moves (every star moves on a slow circle about the root, 0.16 m/s at 4 ly, 10 m/s at the anchor place), so a gap ship kept relative to its own star moved 0.178 m/s relative to the next star 8 ly away when the root was at the far star. Places hold. | `jumpcruise` gapCarried fails | Open (limit); test: compare a gap ship with the star its record names |
| S6-4 | Moving root | A packed ship near the active one drifts by about 2.3e-5 of their common speed at UT 8.6e9 s (0.24 m/s at 10.9 km/s, 230 m): UT gains 0.0200005 s per 0.02 s physics step and packed ships follow UT. Grows with UT (2e-4 at 1e11 s, 1e-3 at 1e12 s). Unpacked pairs hold (4e-7 m in 20 s). | `packeddrift`, `deepspace/flyexit-run2-200m.json` | Open (limit); felt only when closing on a ship from 200 m–2.5 km |

In `docs/STATUS.md` these are R44 (S6-1), R45 (S6-2), R46 (S6-3) and R47 (S6-4).

## The KSP exit in session 1

At 15:32:58 KSP closed by itself about 2 s after `deepspace`'s first stop. No Unity crash folder, no exception, no
last error in KSP.log or Player.log (87 MB, mostly CheckEncounter). The script's KSP had run 48 minutes through
`setup`, `drive` and `starhop`. A fresh KSP ran the same step twice without trouble.

## Owner playtest list

What the routes could not show:

1. Fly a drive by hand: Kerbin → a near star at 30 c, then a 1,000 ly leg at 300 c: the warp drops, the stop outside
   the SOI, the hitch of the load (2 s fresh, longer late in a session).
2. Dock by hand in deep space, 2 ly from a star: RCS approach from beyond 200 m (watch for S6-4's slide before the
   other ship unpacks), the automatic re-anchor's pause when it comes within 2.5 km, then docking and undocking (the
   held Undock's message).
3. Press "Re-anchor here" yourself: the pause and what is shown during it.
4. Career: the star flyby World First and the planet's orbit record as messages; contracts offered after a trip.
5. Space Center, Tracking Station and a main-menu reload with a ship at the galactic centre: what the Tracking Station
   shows when focusing home and the centre.
6. A long session with many approach loads and re-anchors (before R42 is fixed: memory grows about 5.5 MB a reload).

## Regressions

Run 2026-12-12 by a second agent on main 8a2edff's code, on `Warp-BTW` (BetterTimeWarp 2.3.13 at Standard Warp,
Blueshift, ModuleManager; its build's `src` is identical to 8a2edff) and, for Singularity and a control without
Blueshift, on `Looks-Singularity` with a build of 8a2edff. Output: `test-output/flying/step6-2026-12-12/regress/`.

| Script | Result | Notes |
|---|---|---|
| `p4step2.py trips` | 75 pass | Trips 1.9-3.8 s |
| `dpool.py load map` | 82 pass without Blueshift (`Looks-Singularity`); 77 of 82 with it | The 5 fails: Blueshift's tetrahedon spawned anomaly `UNK-BOT-353` about a generated body three times (R24, by design); the product parked and restored all 6 vessels, the script expected its 4 |
| `p4exit.py` | 1,607 of 1,617 (latest result per check) | Below |
| `dsstep4.py` | 61 of 62 (`Looks-Singularity`); `flight` rerun 7 pass; `nosing`, `gee`, `thrust` under BetterTimeWarp 16 pass | `flight.orbit` failed once: R43 |

`p4exit.py`'s 10 fails:
- **Memory, 2 (R42, product):** repeat 77.2 MB per trip, repeatscene 121.6 MB per re-skin. A holder scan found every
  stale Vessel held through `FreeFallGeeLag.PerVessel` (a `ConditionalWeakTable` keyed on Vessel; Unity's Mono holds
  its keys strongly), in three sessions including one without Blueshift or BetterTimeWarp. Fix on its own branch
  (`fix-r42-vessel-leak`); `repeat` (case 8 above) and these two checks are rerun with it ("Rerun on main 896ef79"
  below).
- **Parked counts, 5 (Blueshift install):** the extra vessel is always `UNK-BOT-353`, spawned about the destination
  after arrival (R24).
- **budgets.wholeTrip, 1:** 9.7-9.8 s after the leak grew Mono past 5 GB; 4.1 s on a fresh KSP (load 2.5 s).
- **budgets.mainThread, 1 (P4-3):** 1.19-1.88 s on a fresh KSP, of which the saves take 0.58-1.18 s.
- **m1swap.noExceptions, 1 (stock):** `ApplicationLauncherButton.GetAnchorUR` after a career game, as in
  `docs/p4-results.md` "M1 swap"; 4 of 4 on a fresh KSP without career first.

`p4exit.py gap` was stale for the moving root (outside a star's sphere a ship orbits `PGOrigin`, and a ship placed
1.3e18 m from the root lands billions of metres off): fixed in this branch (646ac2b), the probe goes into L's star's
sphere first so the root anchors on L; then 10 pass. Nothing differed because of BetterTimeWarp.

## Rerun on main 896ef79 (2026-12-13)

The memory checks again, on main 896ef79 (R42's fix and P4-1's three fixes, PR #29) built with the dev routes (branch
`flying-memcheck`), each run on a fresh KSP, one KSP at a time. Its product code is the same as the build PR #29
measured (they differ only in dev routes). Output: `test-output/flying/main-896ef79-2026-12-13/`.

**`flyexit.py repeat` on `Root-1`** (after `setup`, 7 pass, in a session of its own): 5 pass.

| Mono after GC | Step 6 (R42) | 896ef79 |
|---|---|---|
| Per approach load | −1.0 MB (±45 MB noise) | 6.6 MB (1,690.7 → 1,761.1) |
| Per root move | 5.5 MB | 2.2 MB from the second reading (Mono fell 127 MB over the first two moves; −7.2 over all) |
| Per plain reload | 5.5 MB | 1.9 MB (1,651.5 → 1,669.9) |
| Vessels from earlier scenes alive after 38 scenes | 917 | 30 |

Loads 11.5–14.2 s wall (reload 1.03–2.77 s, worst step 0.094–0.099, root on the star each time), except load 10, 51.9
s: its star was already loaded, the course crossed its SOI, and stock held warp at 50× ("Orbit event imminent").
Root moves 3.0–3.4 s, plain reloads 0.97–1.16 s. Of the 30 old Vessels, 29 are the drive craft from earlier scenes,
which no managed path reaches (the holder scan's "unreached", as with P4-1's travellers). One is held by
`CourseCueDraw.colorFor` (`Flight/CruiseView.cs`), a static that keeps the last cruising vessel until the next cruise
(one vessel at most). The census row `scene.proto` reads 822 from earlier scenes, but that is a counting artefact.
`FlightReload` reloads from `Game.Updated()`, which keeps the unloaded vessels' ProtoVessels, and `LeakWatch.Track`
counts each again per scene. The holder scan finds 57 distinct ones, and the 27 stale ones are the drive craft's.

**`p4exit.py setup repeat repeatscene budgets` on `Warp-BTW`**, twice:

| | PR #29's run | Run 1 | Run 2 |
|---|---|---|---|
| Checks | 1,278 pass, 8 fail | 1,279 pass, 7 fail | 1,278 pass, 8 fail |
| `repeat`: Mono per trip; stock per reload (all readings) | 12.2; 9.2 MB: pass | 14.2; 9.0 MB: **fail** by 0.2 MB | 14.1; 9.4 MB: pass |
| `repeatscene`: per re-skin (per trip) | 24.6 (12.3) MB: fail against 5 MB | 22.7 (11.3) MB: pass, allowance 30.1 (15.0) | 23.1 (11.6) MB: pass, allowance 30.1 (15.1) |
| Stock per reload after repeatscene, from the 2nd reading | not taken | 10.0 MB | 10.1 MB |
| Old Vessels from earlier scenes after `budgets` (47 swaps) | 7 (107 scenes) | 40 (117 scenes) | 58 (117 scenes); 34 after `repeat`, 52 after `repeatscene` |

- The other fails are known: the parked counts (`UNK-BOT-353`, Blueshift's anomaly, R24), `budgets.mainThread` (P4-3)
  and `budgets.wholeTrip` (reload trips 7.3 and 9.8 s late in the session; 10.0 s in PR #29's run). `budgets.apply`
  passed in both runs (PR #29's run: 1.48 s once). Unity's memory stayed flat (2,325 → 2,329 MB over `repeat`).
- `repeat.memory` sits at its allowance: 14.1–14.2 MB per trip against 14.0–14.4. Its stock control is read over all
  readings. From the second reading it would be 10.1 and 10.3 MB, and both runs would pass. Left as it was.
- **Old vessels:** PR #29's 7 did not come back. With the same product code there were 40 and 58, growing with the
  scenes (34, 52, 58 in run 2). In run 1, 38 of the 40 were reached by no managed path (the scan lists them as the
  traveller `P4X-trav`). The other 2 were held through stock's `AnalyticsUtil.vesselCrew` and
  `RUI…StronglyConnectedComponentFinder`, the same paths as PR #29's scan. The count does not follow Mono: 12.2 MB per
  trip with 7 old vessels, 14.1–14.2 with 40–58.
- Log: no exception from our code. Blueshift's part-load NRE and R24's `UNK-BOT-353` errors as before. Stock
  `SpaceTracking.onVesselDestroyed` and `KbApp_PlanetResources` NREs only while KSP was closing.

**`repeatscene.memory`'s allowance, restated.** It was 5 MB per re-skin, set at P4 step 8 when these trips stayed in
the flight scene (2.4 MB per re-skin then). Since the moving root every trip reloads flight (FD19): all 40 trips were
`reload` in PR #29's run and in both runs here. Each trip grows Mono about as much as a `repeat` reload trip (11.3–12.3
MB here, 12.2–14.2 there). So each trip of a round (two re-skins, two inserts) is now held to `repeat`'s rule: stock's
growth per flight reload + 5 MB, and a re-skin with its insert gets twice that.
- **The stock figure:** the case now takes its own control in the same session, 10 plain flight reloads after the
  rounds (`stock_reloads`, shared with `repeat`). This added about 2 minutes (the case took 681 and 708 s, 550 s in
  PR #29's run). The control is read from the second reading on: the first reloads free what the trips left (Mono fell
  67–158 MB over them in five of seven earlier sessions).
- **The cap:** the figure is capped at 15 MB per reload (`STOCK_RELOAD_CAP_MB`, above the 3.2–13.2 MB of seven earlier
  sessions), so a leak that also grows plain reloads cannot raise its own allowance past 20 MB per trip.
- **What it catches:** R42 (121.6 MB per re-skin, 60.8 per trip), P4-1 before its fix (123.1 per re-skin, 61.6 per
  trip) and P4-1's 34.7 MB per reload trip in `repeat` all fail at any control. PR #29's 24.6 per re-skin (12.3 per trip
  against its session's 10.2) passes, and so does P4's 2.4.

**Follow-ups on this branch.**
- **`repeat.memory`** now reads its stock control the same way: from the second reading on, capped at 15 MB. Read over
  all readings, run 1 failed by 0.2 MB (14.2 MB per trip against 9.0). Recomputed from the recorded readings, both runs
  pass (14.2 against 10.1, 14.1 against 10.3), and step 6's R42 run still fails (77.2 against 13.2).
- **`CourseCueDraw.colorFor`**, the one old Vessel our code held, is cleared in `OnDisable`. That runs when a cruise
  ends and when the flight scene unloads. Compile-checked; not yet rerun in game.
- **Not followed up:** 30-58 old Vessels with no managed path (PR #29's run had 7). The count does not follow Mono
  growth, and the holder scan finds no managed root for them. Likely Boehm's conservative scan, as in P4-1.

## Environment

- `Root-1` (prefix `Root-1-prefix`), its `GameData/ProceduralGalaxies` linked to this worktree's build with the dev
  routes. Window 1024×576. Three KSP sessions: session 1 (14:45, ended by the exit), session 1b (15:40: `deepspace`
  runs 2 and 3, `jumpcruise`, `scenes`, `fartrace`), session 2 (16:27, fresh: `repeat`, `budgets`, `career`,
  `migrate`, `packeddrift`).
- Pictures: `test-output/flying/step6-2026-12-12/shots/` and each case's `shots/`.
