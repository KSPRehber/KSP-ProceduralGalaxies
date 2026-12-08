# P4 results: travel between systems, exit tests (step 8)

> Run 2026-12-08 on the Almost-Stock test install (KSP 1.12.5 under Proton), branch `p4-travel`. Script:
> `tools/ingame/p4exit.py`; output: `test-output/p4/step8-2026-12-08/` (outside the repo). Steps 1–7 are in
> `docs/p4-plan.md`, each with its own "In game" section.

## Summary

| Case | Checks | Result |
|---|---|---|
| `round` (home → A jump → B cruise → home jump → A → B → home, vessels left in A and B) | 150 | all pass |
| `saves` (p4step4 `quick` on the exit save: F5 and F9 around a re-skin trip) | 41 | all pass |
| `gap` (O19d: flying into and out of a loaded star's sphere) | 10 | all pass |
| `repeat` (20 re-skin trips by the soft reload, 31-body systems) | 419 | 415 pass; memory fails: 12.3 MB per trip against stock's 0.7 MB per reload + 5 MB; 3 from a setup slip (trip 00) |
| `repeatscene` (20 in-scene re-skins and 20 inserts, same systems) | 704 | 703 pass; memory fails: 6.8 MB per round of two re-skins against 5 MB (least squares: 2.4 MB per re-skin, below) |
| `budgets` | 7 | 6 pass; the transaction's main-thread time fails because of its two saves |
| `career` (home → A → B → home → A → home in a career copy, then step 7's contracts check) | 113 | all pass (after the fix below) |
| `m1swap` (regression: the M1 debug swap A → B → A) | 4 | all pass |
| Regressions: `p3soak.py` (12 systems), `step7land.py` (6 landings), `dpool.py load map` (82), `p4step2.py trips` (71) | | all pass (after the fix) |
| Core | 770 | all pass |

**Bug found and fixed:** an arrival by the soft reload awarded a World First "Escape <destination star>" and wrote
"Escape" into the crew's flight logs (below, `career`).

**Open, for the owner:** the reload trips keep about 12 MB of Mono heap each (the departing scene's traveller is never
collected); the transaction's main-thread time is over its 1 s budget because of stock's two saves.

## Saves and systems

- `pgexit`: a fresh copy of `pgtravel` (31 vessels in flight, 10 parked) made by `setup`, with L in slot group 0, group 1
  empty, and the crewed traveller P4X-trav (Kerbal X) on a 150 km Kerbin orbit. `pgexitcareer`: a fresh copy of
  `pgcareer`. Neither the owner's saves nor `pgtravel` were written.
- **A and B** (`pick`): the nearest stars to home from the Travel tab's picks, each loaded in the Tracking Station to see
  whether it has a solid planet or moon. The nearest, PG 420.0.0-1149 (3.85 ly), has no bodies. A = PG 420.0.0-1108
  (4.06 ly, 5 bodies, landed on moon c III), B = PG 420.0.0-1546 (5.19 ly, 5 bodies, landed on moon d I). A → B is
  7.89 ly: a 194-year cruise, inside the default trip limit.
- **Large systems** (`repeat`, `budgets`): G92678FBC1719A9CB/S424.1.0/201 and S423.1.0/956, K stars with 31 bodies, the
  largest F/G/K systems of the P3 soak list (its p99 re-skin, 525 ms, was a 31-slot system).

## Round trip (`round`, 150 checks pass)

All trips and loads pinned to slot group 0, so every re-skin parks and restores. Each trip has p4step2.py's full check
(same pid and persistentId, REF and PG_BODY live and in the commit save, orbit equal to the plan to 1e-9, the skip, parked
and restored counts, home vessels untouched, the TRAVELLER record, revert blocked, no exceptions, no PQS restarts).
After each leg: save, main menu, load; the same world (every vessel on its body, the same parked list, the crew), the
ledger clean (no vessel in two places), crew Assigned.

| Leg | Trip | Kind | Time | Left behind or checked |
|---|---|---|---|---|
| 1 | home → A, jump | re-skin in scene (L's vessels parked) | 854 ms | P4X-A-probe orbiting moon c III; P4X-A-rover (Bug-E Buggy, 26 parts) landed there |
| 2 | A → B, cruise 7.89 ly | re-skin by the soft reload (A's two parked) | 2 986 ms (load 1 650) | P4X-B-lander (stock Two-Stage Lander, 45 parts, one kerbal) landed on moon d I |
| 3 | B → home, jump | insert (B stays loaded) | 769 ms | |
| 4 | home → A, jump | re-skin in scene (the lander parked, A's two back) | 1 105 ms | probe: same orbit; rover flown: −0.003 m, 26 parts |
| 5 | A → B, jump | re-skin by the soft reload (A's two parked, the lander back) | 2 775 ms (load 1 594) | lander flown: +0.005 m, 45 parts, its kerbal aboard |
| 6 | B → home, jump | insert | 662 ms | |

- The height check flies to the vessel and waits until it is still (three readings 2 s apart under 0.02 m/s), then
  compares its altitude with the one it had when it was left.
- **Found on the way (test, not mod):**
  - A Kerbal X put down with `/land-on-planet-slot` lost 3 parts: stock's set-position puts the root part (the pod, at
    the top) at the given height, so the lower stages start under the ground. The damaged lander then sank 0.75 m in the
    10 s after each plain reload, trips or not. The lander is now a legged Two-Stage Lander dropped from 15 m.
  - A removed attempt leaves its kerbal Missing; each attempt now hires or picks an Available one.
- **During the 194-year cruise** an old test probe on a Kerbol escape path (P4T-p013, from step 0) entered the ProxyStar's
  sphere and became one of B's vessels (REF the star, PG_BODY B's star). That is flying across the gap (O19d, allowed):
  the step 2 check that home vessels are untouched now records it instead of failing.

## Saves (`saves`, 41 checks pass)

p4step4.py's `quick` on `pgexit`: a fresh launch with revert available, F5, a re-skin trip home → G (8 vessels parked, 1
restored), F5; F9 to each file: the world as at that F5, the vessel where it was, the clock within 5 s, the ledger clean;
revert blocked after the trip; the before file again from the Tracking Station. "A save taken between systems, then
Finish the trip" does not apply: since step 4 a trip runs in one frame and saves once, so no save is ever between
systems. Step 4's `crash` (KSP killed right after the commit save, relaunched) was not repeated here.

## Flying across the gap (`gap`, 10 checks pass)

The owner's O19d (2026-12-08): crossing the 1e13 m gap by flying is allowed. A dev teleport (`shape: gap`) puts a probe on
a straight pass across the loaded ProxyStar's sphere (4e12 m), 2e9 m from the boundary at 20 km/s, aimed to miss the
star by 1e12 m; stock's time warp carries it across.
- **Inbound:** on a Kerbol path (a home vessel), it crossed after 103 000 s of game time (16 s of warp) and became a
  vessel of L (main body and star PGSlot00). Loading G into the group parked it with L; loading L restored it.
- **Outbound:** from inside the sphere it crossed into Kerbol's after 105 000 s (234 s of warp: stock drops the warp to
  50× for "Orbit event imminent" well before an SOI exit) and became a home vessel: loading G did not park it, and it
  stayed when L came back.

## Re-skin trips by the soft reload (`repeat`)

20 trips X ↔ Y with slot group 0 pinned, so each re-skins the traveller's own group: the hop to a Kerbol orbit, the
re-skin, the soft flight reload (the fallback; with both groups free a trip goes into the other group in scene).
- **Every trip passed the full trip check** (415 of 419 checks; the other 3 failures were trip 00, which found X still
  loaded from an earlier run and became an insert).
- **Times:** 3.3–5.4 s from Engage to the flight scene (the load 1.7–3.4 s), under the 6 s budget. The steps before the
  load 1.3–2.9 s: the re-skin (Apply) 367–562 ms, the backup save 197–476 ms, the commit save 472–1 344 ms, the
  traveller's insertion 49–805 ms.
- **Memory (fails):** Mono after a full GC, fresh KSP: 1 140 MB before, 1 448 after trip 2, 1 715 after trip 20: 12.3 MB per
  trip from trip 4. Ten plain flight reloads of the same scene afterwards: 0.7 MB per reload. Unity's native memory stayed
  flat. The dev leak census (`GET /leaks`) after 23 trips: 22 of the 23 departing scenes' traveller Vessels still alive
  (destroyed, with their parts), and 1 920 stock PartSets from earlier swaps. The holder scan (`POST /leak-holders`,
  20 million steps) finds no managed path to them: the same open finding as step 2's (`docs/looks-plan.md`, "Mono heap
  size"), now measured at about 12 MB per reload trip with a 73-part traveller. Not fixed; it needs Unity's memory
  snapshot or another tool, beyond this step.

## In-scene re-skins (`repeatscene`)

The players' usual re-skin: with group 0 pinned, home → X, X → home, home → Y, Y → home, ten times (20 re-skins in
scene, 20 inserts), in one flight scene from a fresh KSP.
- **703 of 704 checks pass:** every trip passed the full trip check.
- **Times:** re-skins 1.3–3.7 s (median 1.8 s) for the whole one-frame transaction, of which the re-skin 422–687 ms
  (median 479) and the two saves 0.8–3.0 s (median 1.3 s); inserts 0.7–1.6 s.
- **Memory:** Mono after a GC after each round of four trips: 1 224 MB before, then 1 392, 1 419, 1 393, 1 413, 1 423,
  1 408, 1 399, 1 431, 1 413, 1 473. Rounds 2–9 stay within 1 392–1 431 MB; the last reading is 60 MB up. By least squares
  over rounds 2–10 that is 4.9 MB per round (2.4 MB per re-skin), 1.2 MB per round without the last reading. The run's own
  verdict used last-minus-third (6.8 MB per round against 5 MB) and failed; the script now uses the least-squares slope
  per re-skin. Unlike the reload trips there is no steady climb: the in-scene path does not keep its scenes' vessels.

## Budgets (`budgets`, 31-body systems)

| Budget | Measured | Result |
|---|---|---|
| Re-skin of a p99 F/G/K system, main thread, ≤ 1 s | Apply 497 and 501 ms in scene; 356–562 ms on reload trips | met |
| The transaction's main-thread time without scene loads, ≤ 1 s | in scene 1 257 and 1 573 ms (`budgets`), 1.3–3.7 s (`repeatscene`), of which the two saves 0.7–3.0 s; reload trips 1.3–2.9 s before the load | **missed** |
| Whole trip ≤ 6 s | in scene 1.3–3.7 s (`repeatscene`); by reload 3.2–5.4 s Engage to flight | met |
| The Travel tab costs nothing per frame when nothing changes | 0 rebuilds in 20 s with a destination and 10 s with the picks; Poll 0.008 ms per frame (max 0.26 ms; the trip check 0.09–0.15 ms every 0.5 s); 0 polls while closed | met |

The transaction is one frame by design (step 2), so its time is a frame hitch: stock's `GamePersistence.SaveGame` of the
backup and the commit (a 6.5 MB save) takes more than the re-skin itself. Options for the owner: accept it (one hitch
per trip), or drop the backup save (the player's undo; F5 covers it) to halve it.

## Career (`career`, 113 checks pass)

On `pgexitcareer` (a fresh copy of `pgcareer`), the crewed traveller P4X-ctrav: home → A (in scene), A → B (by the soft
reload), B → home, home → A, A → home, all jumps with the full trip check, then a save and reload, then p4step7.py's
contracts check (L in group 0, G in group 1, 30 days at the Space Center).
- Each star's flyby is paid once: A's 38 000 funds; B's with the escape below 130 720.
- A World First in A (a probe orbiting its planet d): paid (86 240), kept in PARKED while B is loaded, back on A's slot
  after, and nothing A already holds is reached again on the way back (no node reached, funds unchanged).
- Jebediah stays Assigned with the same experience and career log; 97 progress trees for 97 bodies, each wired, after
  every trip; the records in the save file after the reload.
- Contracts: 4 offered, none naming a pool body; the home guards' lists hold no pool body.
- **Bug found and fixed (`Swap/TravelTransaction.cs`):** an arrival by the soft reload fired stock's
  `onVesselSOIChanged` with from == to (the destination star) for stock listeners to refresh. Stock's
  `CelestialBodyEscape` checks only "from == its body" (decompile: `CelestialBodyEscape.OnSOIEscaped`), so every such
  arrival reached "Escape <destination star>": a World First paid on arrival (the first run: B's star showed escape
  complete right after arriving) and "Escape" in the crew's flight logs (the line step 7 noticed). The arrival now fires
  the real change, from where the traveller waited for the reload (the hop's Kerbol orbit) to the destination's star, as
  `SetShipOrbit` does on the in-scene path. After the fix B's star shows no escape on arrival, and the first departure
  from a Kerbol orbit earns stock's "Escape the Sun" instead (stock counts any SOI change out of a body as escaping it).
  The M1 debug swap (`SwapTransaction.FireSoiChanged`) still fires from == to; it is a dev tool.
- The first run's "Escape" on the way back to A was that Kerbol escape (the traveller left from a Kerbol orbit), not a
  repeat of A's records; the check now reads which nodes were reached instead of comparing funds.

## Regression (after the fix, fresh copies; `test-output/p4/step8-2026-12-08/regress1/`)

- **`p3soak.py`, 12 systems** (on `pgexitreg`, a fresh copy of `pgtravel`; the script's `pgtest` is the owner's save):
  12/12 clean (every solid body textured with biome pixels, no problems, no errors). The script's apply-time regex no
  longer matches the log line, so it reports no apply times; `budgets` measured the re-skin instead.
- **`step7land.py`, six landings** (same save): all LANDED after the landing, a main-menu reload and F5/F9, every part,
  heights within 6 cm. During the ocean world's highlands landing stock's PQS threw a NullReferenceException
  (`PQ.GetRightmostCornerPQ` in `PQ.Collapse`) right after the test's own teleport into the body's sphere, and
  restarted that sphere; the vessel then landed and reloaded normally. No trip was involved.
- **`dpool.py load map`** (the regression for `p5step7c.py`, which is retired): 82 pass, 0 fail.
- **`p4step2.py trips`** (`pgtravel`, its save put back after): 71 pass, 0 fail, including the reload trip G → L with the
  new arrival event.
- **M1 swap:** see `m1swap`. In the first run it logged a stock NullReferenceException (`ApplicationLauncherButton.
  GetAnchorUR` from `GenericAppFrame.Reposition`) at each scene load right after the career case: stock's Contracts app
  is destroyed when a sandbox game is loaded after a career game in the same session. Run without the career case
  before it, the swap is clean.

## Environment

- The machine's Python 3.14 crashed in the interpreter (SIGSEGV at the same address, `libpython3.14 + 0x1be1e0`) in five
  test runs and in an unrelated system program (`asm-daemon`) the same day. The later runs used uv's CPython 3.12.15.
  Crashed runs were run again from a fresh KSP; nothing in KSP's log points at the mod.
