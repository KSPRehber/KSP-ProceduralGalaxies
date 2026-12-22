# Flying plan: flying between stars at real scale

> **Status (2026-12-08): rewritten for real scale; accepted by the owner (RQ1–RQ6 as recommended).** The owner chose real light-year distances
> between stars, with planetary systems kept at KSP size, through a root that moves with the player ("exactly what I
> want", 2026-12-08). The first version of this plan squeezed the galaxy into 1e15 m around a moving layout centre; its
> squeeze decisions are superseded (listed under "Superseded"). Still accepted from the first version: F3, F4, F6–F8,
> F10 and W1–W7, and O19d. New owner questions: RQ1–RQ6. Nothing built here yet; the root exists as an experiment on
> branch `exp-root` (research 29). Written from research 28 and 29 (both experiments and "Fixes after the first run"),
> branches `exp-root` (5f0a3e7) and `exp-far-precision` (fa90ddf), `docs/STATUS.md`, `docs/p4-plan.md` and the code on
> `main` (ca4fef3).
>
> **Owner direction (2026-12-08):**
> - Ships fly between stars, loaded or not; warp drives become the main way to travel.
> - Distances between stars are real; planetary systems stay at KSP size.
> - Cruise and Jump stay as they are for now, and are re-themed later as wormholes and anomalies.
> - Later, not now: when Real Solar System is installed, scale generated systems up to real size too.

Today a generated system's star sits 1e13 m from Kerbol on a fixed orbit. This plan puts every loaded star where it
really is: its real galactic position, light-years from Kerbol, kept precise by moving KSP's root to wherever the player
is. A ship can then aim at any star, by drive, and the star loads before it arrives.

**Exit** (step 6):
- home → a near star (about 4 ly) and → a far star (1,000 ly) by warp drive (Blueshift), the destination unloaded at
  departure and loaded on approach;
- a generated star → another generated star by drive, both far from home;
- a ship that stops in deep space between stars, a second ship docking with it there;
- Jump and Cruise between real-scale stars (P4's trips, now by reload with the root moved first);
- the Space Center, the Tracking Station and a main-menu reload with the player 26,900 ly from home;
- a career save: contracts, comets, Sentinel with the root;
- an old save (fixed 1e13 m spots) migrated;
- no exceptions; P4's exit tests still pass.

Stock references (`acs/Type.cs:line`) are to the decompile research 28 and 29 used. Anything not confirmed in code or in
game is marked UNVERIFIED.

## Decided
- **O19d (owner, 2026-12-08):** crossing the gap by flying is allowed, with no notice. Only the flight time goes on the
  clock.
- **Real scale (owner, 2026-12-08):** stars at their real galactic positions; planetary systems at KSP size (Kerbin stays
  600 km, generated systems mapped as `KspMapper` maps them today).
- **The moving root (research 29, option c):** a placeholder root body, `PGOrigin`, added at startup, with Kerbol and the
  pool stars as its children. Chosen over keeping Kerbol as root because it keeps ships in the gap exact at any distance
  (100.0 m pairs held to ±0.1 mm at 8e20 m, against 6–132 m drift and a breakup with Kerbol as root).
- **Warp drives are core work** (P4's optional step 9 moves here as step 5).
- **Cruise and Jump** keep working until the wormhole and anomaly design (W1–W7, accepted).
- Accepted earlier and still standing: F3 (one sky frame), F4 (automatic approach load), F6 (Travel tab order, now
  "Drive" first), F7 (a drive does not change Cruise's speed), F8 (a drive costs only its own resources), F10 (old
  saves migrate on load).

## Words used
- **Root:** `PGOrigin`, the body at the top of KSP's body tree. Near-massless (mu 1e15 m³/s²), radius 1 km, hidden.
  `Planetarium.fetch.Sun` stays Kerbol, so stock's ~150 "the Sun" uses still mean Kerbol.
- **Anchor:** what the layout is centred on: a star (the player's system) or, in deep space, a point (FD18). The anchor
  sits 1e13 m from the root (`OriginRoot.RingRadiusM`), where positions are exact to about 2 mm.
- **Layout:** where the root's children sit: Kerbol and each loaded group's star, at their real galactic offsets from the
  anchor. Saved with the game.
- **Moving the root:** laying the root's children out again around a new anchor. Only at a scene change (FD17).
- **The gap:** space outside every loaded star's sphere of influence (SOI). A ship there orbits the root.
- **Star position:** where a star really is, relative to the anchor, in KSP's frame (FD16). Replaces the first plan's
  "spot".
- **Approach radius:** the distance from an unloaded star's position at which it loads for an arriving ship.
- **Approach guard:** the code that throttles time warp, disengages a drive, and loads the star on approach.
- **Flight record:** the ship, the star it is flying to, and the planned arrival.
- **Kept group:** a slot group whose star a recorded ship is flying to.
- **Drifter:** a ship that left a generated star's SOI on its own.
- **Drive:** a warp drive from another mod (Blueshift, KSP Interstellar Extended, USI), supported by reflection.

## The player's view
**By drive (the main way):**
1. Pick a star as the destination (`Navigation.SetDestination`, `Navigation.cs:61`).
2. The Travel tab's "Drive" card shows:
   - the distance in light-years;
   - the arrival time at the drive's current and top speed, in game time and in real time at full warp;
   - whether the star is loaded, and the heading.
3. "Point at target" turns the ship toward the star (a stock target if it is loaded, the star-position target if not,
   FD11 and probe F0.9).
4. The player engages the drive and time-warps. Nothing else happens until the approach.
5. On approach the guard lowers time warp step by step, disengages the drive, and, if the star is not loaded, loads it
   with a short reload (2–4 s). The ship arrives at the edge of the star's SOI, then flies stock: encounter, and "Plan
   capture" (P4 step 6) for the capture node.

**Times at real scale** (research 29 §1.3; real time at 100,000× warp):

| Distance | At 1 c | At 30 c (Blueshift's default top) | At 1,000 c |
|---|---|---|---|
| 3.5 ly (a typical nearest star) | 1.1e8 s game, 18 min real | 3.7e6 s, 37 s | 1.1e5 s, 1 s |
| 100 ly | 3.2e9 s, 8.8 h | 1.1e8 s, 18 min | 3.2e6 s, 32 s |
| 1,000 ly | 3.2e10 s, 3.7 days | 1.1e9 s, 2.9 h | 3.2e7 s, 5.3 min |
| 26,900 ly (the galactic centre) | 8.5e11 s, 98 days | 2.8e10 s, 3.3 days | 8.5e8 s, 2.4 h |

A KSP year is 9.2e6 s, so 1.1e8 s is about 12 KSP years and 3.7e6 s about 171 KSP days. Rockets cannot reach another
star: 3.5 ly at 10 km/s is 3.3e12 s, past the 1e12 s UT limit (research 09 §7, 26).

**Without a drive** (RQ2): Jump and Cruise stay in the tab below "Drive", as P4 built them. Inside a system, P4's
departure and capture helpers are unchanged.

**What changes for the player elsewhere:**
- Every trip, and every scene change that takes the player to another system (Space Center from far away, flight, the
  Tracking Station focusing another system), first moves the root: a reload of 2–4 s where a trip used to take 1 s in
  scene (FD19).
- The sky: with FD10, Kerbol and the other loaded stars sit where the sky draws them, at their real directions.

## Where this starts
- **P4** (on `main`): the trip transaction (insert and re-skin trips, the reload path), the gate, the Travel tab and
  confirm window, the departure and capture helpers, planet targeting, progress records per system, the vessel ledger.
- **Double pool** (on `main`): two slot groups, each with its own star (`PGSlot00`, `PGSlot40`); in-flight loads
  (`Swap/SystemLoader.cs`, `Swap/SplitLoad.cs`); dormant groups.
- **`exp-root`** (experiment, behind `PG_ORIGIN_ROOT=1`; research 29 "Experiment: moving the root" and "Fixes after the
  first run"):
  - `Experimental/OriginRoot.cs`: `PGOrigin` cloned from Kerbol's prefab and appended as body 97 (no index changes);
    Kerbol and both ProxyStars as its children; four stock patches (`Planetarium.FixedUpdate`/`UpdateCBs`,
    `FrameIsRotating`, `CelestialBody.CBUpdate`'s solar-day walk, `FlightGlobals.getMainBody`); the spawn resets (Sun,
    Sun.sun, SunFlare.sun back to Kerbol; Kerbol's SOI back to 4e12 m); the layout saved by `OriginLayoutScenario`.
  - The R2 rule as built: the root moves before vessels are built: at flight start (a prefix on `FlightState.Load`:
    the arriving vessel's star, home for a launch, the nearest star for a gap ship), for the Space Center and editors
    (home), and on Tracking Station focus. Gap ships are carried.
  - Every trip takes the reload path when the root exists (`TravelTransaction.cs:287`).
  - Tested to 8e20 m: orbits (SMA spread ≤ 2e-11), landers (≤ 1.7 cm), gap pairs (±0.1 mm), Space Center, main-menu
    reload, a career copy's contracts.
- **`exp-far-precision`** (experiment): two stock fixes needed by any layout with far stars, and one at today's 1e13 m:
  - `StockFixes/ClampRadiansLoop.cs`: stock's `UtilMath.ClampRadians` subtracts 2π in a loop; the Maneuver Planner
    feeds it -2.7e13 rad at 1e16 m (a freeze) and -2.9e9 rad at 1e13 m (a stall of about 4.6e8 turns, on `main` today);
  - `StockFixes/DateOverflow.cs`: the date formatter throws every frame past about 2e16 s.
- **Sky frames:** each system's sky has its own random orientation (`SkyFrame.ForSystem`, `SkyFrame.cs:82-95`); home's is
  a 60.2° tilt. Travel aiming uses the destination's frame (`TripPlanner.cs:260`, `:329`).

## Superseded (first version, squeezed layout)
| Was | Why it goes |
|---|---|
| FD1 one spot per system from a saved squeeze layout | Stars sit at real positions relative to the anchor (FD16). |
| FD2 spots drift on Kerbol orbits | The root is near-massless, so its children's orbits are frozen (period about 2e5 KSP years at 1e13 m, far longer at light-years). Stars sit still relative to each other. |
| FD3 the squeeze curve; F1 | No squeeze: real distances. |
| FD4 `D_max`; F2 | No cap: research 29 tested 8e20 m, the galaxy's far edge from home. |
| FD5's `0.4 × spot distance` clamp | Stars are light-years apart; only the mapper's 4e12 m rule remains (FD20). |
| FD6 separation and "Hop"; F5 | Two stars' SOIs (4e12 m) never meet at real spacing (nearest neighbours 1.2–3.5 ly, 1e16 m and more). A check stays for safety, with no hop. |
| FD15 the moving layout centre | Replaced by the moving root (FD17): the same idea one level down, with exact coordinates and no squeeze. |
| Step 3 rocket transfers (Lambert, "Fly there") | Rockets cannot reach another star at real scale. In-system helpers stay as P4 built them. |
| F9 long rocket coasts | Rockets do not cross; drive flights are minutes to days. |

## Decisions (proposals)
Numbers FD7–FD14 keep their first-version meaning (adjusted where noted); FD16 onward are new.

1. **FD7. Unloaded destinations load early or on approach.**
   - When the player points at a star and a group is free, it loads at once (no vessels to park).
   - Otherwise it loads when the active ship reaches the approach radius: 10 × the star's SOI (4e13 m for 4e12 m), so
     the reload finishes well before the SOI. Confirm only when the load parks vessels (F4).
   - Never while the active ship is inside the SOI of the star being replaced.
2. **FD8. Flight records, not reservations.** Loading another system into a kept group warns ("Kerbal X is flying to
   Ilos. If Ilos leaves KSP now, it loads again when Kerbal X gets near.") and is not refused. Real positions never move,
   so the ship cannot arrive at the wrong star.
3. **FD9. Only the active ship triggers loads.** Background ships pass an unloaded star's position as empty space. When
   the player switches to one, the guard checks it.
4. **FD10. One sky frame for every system** (F3, accepted). Star positions are laid out in home's frame (`SkyFrame.Home`).
   Every system's sky uses the same frame, so Kerbol and the other loaded stars sit where the sky draws them. No generated
   output changes; every sky's orientation and the incoming direction of Jump and Cruise arrivals change.
5. **FD11. Loaded stars and targets drawn where they are.** At real positions and with FD10, a loaded star's body lies on
   its galactic direction from the player, so the sky point and the body agree by construction. What remains: the
   target marker for an unloaded star's position (probe F0.9), and a check that the sky's point and the body coincide
   (step 3).
6. **FD12. Drives stop at the destination's SOI edge.** The guard disengages the drive and drops warp to 1× before the
   SOI (FD22's throttle). Blueshift's own drop-out does not fire there (its star zone is smaller than our SOI, research
   28 §4.3), and its zones are computed per scene.
7. **FD13. Drives off for the mod's own actions:** Jump, Cruise, root moves, in-flight loads and the approach load. A
   gate row "Warp drive off"; the guard disengages first.
8. **FD14. Old saves migrate on load** (F10).
   - The root is added; Kerbol and each loaded group's star become its children at their real offsets from the anchor
     (the active vessel's system, else home).
   - Vessels inside a star's SOI keep their star-relative orbits and move with it (landed ones too).
   - Ships in the gap (old drifters near the 1e13 m spots) keep their offset and velocity relative to their nearest star.
   - Recorded by a `placementVersion` in `GalaxyScenario`.
9. **FD16. Stars at real positions.** A star's position is its galactic position minus the anchor's, turned into KSP's
   frame by home's rotation, in metres (9.4607e15 m per ly). The anchor star sits at `(0, RingRadiusM, 0)` about the
   root; every other child sits at anchor + offset, on a circular orbit about the root that is frozen in practice.
   Positions come from Core (`GalaxyLayout`), in doubles, from the same galactic positions the navigator and sky use.
10. **FD17. The root follows the player** (R2, as built on `exp-root`). The root moves before vessels are built in the
    destination scene:
    - flight start: the active vessel's star; home for a new launch; for a ship in the gap, FD18;
    - Space Center and editors: home;
    - Tracking Station: the focused system, so its orbit lines are smooth (R3);
    - a load from the main menu: wherever the active vessel is.

    Gap ships (live or in the flight state) keep their offset and velocity relative to their nearest star. Kerbol, its
    planets and every parked vessel are never touched beyond the shift.
11. **FD18. In deep space the anchor is the ship** (RQ3). A ship that stops in the gap far from every star (more than
    1e16 m from the root, where positions coarsen to 2 m) is re-anchored on itself at the next scene change: the layout
    is shifted so the ship sits 1e13 m from the root. When the player drops out of warp there, the tab offers
    "Re-anchor here" (a 2–4 s reload), and does it automatically before a second vessel is undocked or switched to
    nearby. That keeps docking and formations exact in deep space (2 mm), which Kerbol-as-root lost past 1e16 m.
12. **FD19. Every trip by reload.** With the root, insert trips (home ↔ L) also take the reload path, so the root moves
    to the destination before the ship is built (built on `exp-root`; an in-scene jump of 8e20 m left Kerbin's terrain
    throwing). Cost: about 3–4 s per trip instead of about 1 s.
13. **FD20. SOI sizes.** Each star keeps the mapper's 4e12 m SOI (no `KspMapper.Version` bump). Kerbol's SOI is
    re-asserted to 4e12 m after spawn (stock recomputes 1.7e14 m from its orbit about the root). The central black hole
    keeps its 5e13 m exception (deep-sky plan, C questions). A safety check refuses loading two stars whose SOIs would
    meet, with the reason; at real spacing it should never fire (step 1 counts it).
14. **FD21. The sun body in the gap** (R7). Stock's `vessel.distanceToSun` is a float magnitude that turns to Infinity
    past 1.84e19 m from the sun body (`acs/FlightIntegrator.cs:1336`). In a system, `ActiveStar` makes the local star the
    sun body. In the gap it falls back to Kerbol, which can be 1e20 m away. Change: in the gap the sun body is the
    nearest loaded star (or the destination's, once loaded). Nothing in stock reads `distanceToSun` (research 29 E2),
    but mods may.
15. **FD22. The approach guard throttles warp by distance and speed.** At 30 c a ship covers 9e9 m/s; at 100,000× and a
    0.02 s frame that is 1.8e13 m per frame, four SOIs. The guard keeps each frame's step under a tenth of the distance
    left to the approach radius: `rate ≤ (d − r_approach) / (10 · v · Δt)`, lowering stock's warp rate as the ship
    closes. The last stretch costs a few real seconds (UNVERIFIED; step 4 measures it). Stock's own 50× slow-down
    before an SOI does not happen for these near-straight paths (research 29, `exp-far-precision` finding 3), so the
    guard is required, not a nicety.
16. **FD23. Stock fixes ship first.** `ClampRadiansLoop` and `DateOverflow` go to `main` on their own, before anything
    else here: the first fixes a stall on `main` today at 1e13 m.
17. **FD24. Real scale only** (RQ1). No squeezed layout as an option: one layout to test. Saves made with the root need
    it, like pool bodies.

## Code that changes
| Where | Change |
|---|---|
| `StockFixes/ClampRadiansLoop.cs`, `StockFixes/DateOverflow.cs` | From `exp-far-precision` to `main` (FD23). |
| `Experimental/OriginRoot.cs` → `Pool/OriginRoot.cs` | From experiment to product: always on (FD24), no environment switch; anchors on a star or a point (FD18); the layout in `GalaxyScenario` (`LAYOUT { anchor anchorKind offset... }`) instead of `OriginLayoutScenario`. |
| `Pool/PoolInjector.cs`, `Pool/PoolLayout.cs` | The root appended after the pool; the stars' parent; `PoolLayout.Version` 4 (the body list gains one body); the `PG_PROXY_DISTANCE` override removed. |
| `Pool/BodyReskinner.cs` | A star's orbit set to its real position at apply (FD16), before its children; SOI as FD20. |
| `Core/Flight/` (new) | `GalaxyLayout` (real positions from an anchor, in KSP's frame; carried gap-ship states; the inverse), `ApproachRules` (approach radius, the warp throttle of FD22), `DriveMath` (arrival times, drop-out point), `StarQuery` (unloaded stars near a point). No Unity or KSP references. |
| `Flight/` (new plugin folder) | `ApproachGuard`, `FlightRecords`, `StarTarget` (a stock target for an unloaded star's position, if F0.9 passes), `Drives/` (one adapter per drive mod). |
| `Stars/ActiveStar.cs` | The sun body in the gap (FD21). |
| `Swap/TravelTransaction.cs`, `Swap/TripCheck.cs`, `Core/Travel/TripKind.cs` | Every trip by reload (FD19); a gap ship's origin is its nearest star's system; the gate row "Warp drive off". |
| `Swap/SystemLoader.cs`, `Swap/InFlightReskin.cs` | Stars placed at their real positions on in-flight loads; the kept-group warning (FD8); drives off (FD13). |
| `Core/Sky/SkyFrame.cs`, `Rendering/SkyRenderer.cs` | FD10, FD11 (on the sky branch, see "Order"). |
| `UI/Panels/TravelPanel.cs` | "Drive" card first; "Re-anchor here" (FD18); Jump and Cruise below. |
| `Stars/HomeSystemGuards.cs`, a Sentinel patch | The root excluded like a pool body; Sentinel's walk up `referenceBody.orbit.referenceBody` stopped at the root (`acs/SentinelMission/SentinelUtilities.cs:499`, R5). |
| `Dev/FlightProbe.cs` (new), `Dev/OriginProbe.cs` | `/fly/...` routes; the origin routes kept for tests. |

## Steps
Each step ends with a commit and its own checks. Core work is tested with `dotnet test`. In-game work uses its own
install copy (up to three KSPs at once, windowed, about 2048×1080 pixels in total; `docs/STATUS.md`), on copies of
`pgtravel` and `pgcareer` (`pgfly`, `pgflycareer`), never the owner's saves.

### Step 0: stock fixes and the remaining probes
- **0a. Ship FD23:** `ClampRadiansLoop.cs` and `DateOverflow.cs` to `main` as their own pull request, with a test that
  calls `UtilMath.ClampRadians(-2.9e9)` in game and returns at once. Regression: `p4exit.py round`.
- **0b. Probes** (`tools/ingame/fly0.py`), on `exp-root`'s build:
  - **F0.8 Blueshift at real scale:** a ship at 30 c across 3.5 ly and 100 ly; where its own drop-out fires; whether its
    zones go stale after a root move or an in-flight load; a save with the drive engaged and with a locked course.
  - **F0.9 a target for an empty position:** a custom `ITargetable` carrying the star's position; the navball marker,
    SAS target hold, the map markers, a save and reload. Fallback: load the star at planning time and our own map
    marker.
  - **R5 career:** comets, asteroids and Sentinel with the root (a career copy with a Sentinel contract and a spawned
    comet).
  - **R7:** a ship in the gap 2e19 m from Kerbol with `ActiveStar` falling back to Kerbol: what reads Infinity.
  - **Straight drive paths:** stock's patched-conic exceptions on near-straight hyperbolas about the root
    (`PatchedConics._CalculatePatch`, research 29 finding 3) at drive speeds; whether they cost frame time.
  - **The warp throttle:** how far out a 30 c ship must start dropping warp to stop at 4e13 m, and the real time it
    costs.
- **Owner decisions after step 0:** none expected; F0.9's fallback if it fails.

**Built (2026-12-08).**
- **0a:** branch `stock-fixes-far` (c79ca1c), PR #8: `StockFixes/ClampRadiansLoop.cs` and `StockFixes/DateOverflow.cs`
  from `exp-far-precision`, and `Dev/StockFixProbe.cs` (`POST /stockfix/check`). Both fixes are applied by the existing
  `PatchAll` in `Bootstrap.cs`; nothing else needed registering.
- **0b:** on `exp-root` (6d5b298, 5df88b2): `Dev/FlyProbe.cs` (`/fly/target`, `/fly/sas`, `/fly/state`, `/fly/sample`,
  `/fly/warp`, `/fly/spawn`, `/fly/sentinel`, `/fly/heat`, `/fly/blueshift`, an `EmptyTarget` ITargetable) and
  `tools/ingame/fly0.py`. Root-1 now also holds Blueshift 1.19.1 (with FireflyAPI and ModuleManager 4.2.1), in that
  copy only.

**In game (2026-12-08; results in `test-output/flying/step0-2026-12-08/`).**
- **0a** (own copy Fly-1, this build): `ClampRadians(-2.9e9)` returns in 1.2 ms and `ClampRadiansPI` in 0.3 ms
  (0.2 ms at -1e18 rad); `PrintDate` and `PrintDateCompact` at 3e16 s and 1e19 s print year 2147483647 instead of
  throwing. Regression `p4exit.py setup pick round`: 151 pass, 0 fail. Core tests 771 pass; CI green on PR #8.
- **F0.9 an empty point as a target** (exp-root, root anchored at home; a crewed Kerbal X in a 150 km Kerbin orbit, the
  point 3e16 m from L's star):
  - stock holds it as the vessel's target, and the navball shows the target marker;
  - SAS Target hold works: the ship turned from 133° to 8° in 36 s and was still closing. Set right after a teleport,
    the mode was accepted but the ship did not turn (the first try): set it once the vessel is settled;
  - stock's map view draws no marker for it, so our own map marker is needed;
  - it does not survive a scene change (gone after the Space Center and back): stock saves no custom target, so the
    flight record must set it again at every flight start (step 4). Loading the star at planning time is not needed.
  - no errors.
- **F0.8 Blueshift 1.19.1** (loads with the mod and the root, no errors). Read from its scenario by reflection:
  - it counts six bodies as stars: Kerbol, `PGSlot00`, the parked or hidden star slots `PGSlot02`, `PGSlot40` and
    `PGSlot42`, and the placeholder root `PGOrigin`;
  - its "solar SOI" (the edge of interstellar space) is the star's last planet's orbit × 1.1: Kerbol 1.25e11 m, L's star
    2.43e9 m (last planet `PGSlot03`), hidden slots 1.44e11 m, `PGOrigin` 5.5e5 m. These are radii about each body, so a
    root move does not make them stale; a new system loaded into a group in the same scene would (its last planet);
  - its verdicts: a ship in orbit at L is "Planetary"; 2e13 m and 5e15 m from L's star it is "Interstellar".
  - So Blueshift would only drop out of interstellar warp 2.4e9 m from L's star, far inside our 4e12 m SOI: FD12 (the
    mod stops the drive at the SOI edge) stands. The root and the hidden star slots should be kept out of its star list
    (step 5), or a ship passing a hidden slot's position reads "Interplanetary".
  - Not done: a warp flight with Blueshift parts. The release has no example craft, and authoring one through the
    bridge was out of scope here; step 5 flies one.
- **R5 career** (`pgflycareer`, root at home, then anchored on L with Kerbol 1e18 m away): stock's spawner made an
  asteroid and a comet both times (orbiting Kerbol), contracts and the Space Center were clean. Sentinel's body walk
  (`SentinelUtilities.FindInnerAndOuterBodies`, `SentinelCanScan`) worked for every vessel orbiting Kerbol except one
  comet beyond Eeloo, where stock's own function indexes past its list (ArgumentOutOfRangeException). Stock does the same
  without the mod; before the root the ProxyStars orbited Kerbol at 1e13 m and filled that slot. It matters only for a
  Sentinel telescope parked beyond Eeloo. One stock `OrbitRendererBase.DrawOrbit` NullReferenceException (2 lines) after
  moving the root back home in the Tracking Station with the new space objects present.
- **R7, 2e19 m from Kerbol** (root anchored on L, a ship in the gap 1e13 m from L's star, `ActiveStar` = Kerbol): nothing
  non-finite. `distanceToSun` 2.0e19 m, solar flux 6.3e-16 W/m², external temperature 4 K, part temperatures cooling;
  no errors at 1× or on rails. Research 29's single-precision paths were not hit.
- **Straight drive paths** (30 c, a hyperbola of eccentricity 8e17 about the root, 2e13 m from L): no errors at 1× or
  on rails (×50, ×1 000, ×100 000); frame time 7.1 ms against 7.0 ms in orbit. Research 29 finding 3 did not appear
  with the root anchored near the ship.
- **The warp throttle** (30 c, inbound 1e16 m from L's star, 147 frames per second in a 1024×576 window):
  - the ship moves 6.1e7 m per frame at 1×, 6.2e10 at ×1 000, 6.3e12 at ×100 000 (UT step 698 s per frame). The step
    scales with frame time: about 1.8e13 m per frame at 50 fps;
  - `TimeWarp.SetRate(i, instant: true)` takes effect in one frame. Stock's non-instant drop from ×100 000 to ×1 took
    1.1 s, about 55 000 s of game time, which at 30 c is 5e14 m: the throttle must change rate instantly;
  - with each frame's step kept under a tenth of the distance left to the stop point, a 30 c ship must leave ×100 000
    about 1.0e14 m from the star to stop at 4e13 m (2.2e14 m at 50 fps; at 1 000 c 2.1e15 m and 7e15 m). Each warp level
    then lasts about 9 frames, so the whole slow-down costs about a second of real time. At ×1 the overshoot is one
    frame, 6e7 m.
- **For later steps:** F0.9's result changes step 4 (set the target again at flight start; our own map marker). Step 5
  keeps the root and hidden slots out of Blueshift's star list and flies a real Blueshift craft. FD22's throttle uses
  instant rate changes and the live frame time.

### Step 1: Core: positions, the layout and the rules
- `GalaxyLayout`: a star's position from an anchor (star or point) in KSP's frame (FD16, FD18); the layout for a set of
  shown systems; carried gap-ship states for a re-anchor; the inverse (a KSP position back to a galactic one).
- `ApproachRules`: approach radius (FD7), the warp throttle (FD22). `DriveMath`: arrival times, the drop-out point.
- `StarQuery`: stars within a radius of a position (galactic region, then sectors).
- The SOI safety check (FD20).
- A `GoldenCheck` sub-command `layout`: for a seed and three anchors (home, a star 1,000 ly out, the galactic centre),
  the distances of L, G, the central black hole and the farthest star; nearest-neighbour distances; how many pairs fail
  FD20 (expected zero).
- **Tests:**
  - positions match the galactic positions to the double step at 8e20 m;
  - the anchor sits at `RingRadiusM`; Kerbol's position equals home's galactic offset;
  - a re-anchor keeps each gap ship's offset and velocity relative to its nearest star (or itself, FD18) exactly;
  - the throttle keeps every frame's step under a tenth of the distance left, for 1 c to 1,000 c;
  - the query finds every star it should, against a brute-force scan;
  - the layout round-trips bit-exactly.

**Built (2026-12-08, branch `real-scale`, 5f25b48, 37f5b0d, 0422a1c; Core only, no KSP).**
- `Core/Flight/`: `GalaxyLayout` and `LayoutAnchor` (real positions about the root from a star or a point anchor, home's
  frame, metres; the inverse; the anchor saved as one line, read back bit-exactly), `GapCarry` (gap ships carried with
  their nearest star; FD18 re-anchor on a ship, with ships nearer to it than to any star carried with it), `ApproachRules`
  (approach radius, the FD22 throttle over stock's warp rates), `DriveMath` (arrival times, the drop-out point, an
  approach simulation), `StarQuery` (stars within a radius: galaxy extent, then sectors), `SoiSafety` (FD20).
- **Change from the plan:** a point anchor is a base star plus an offset in metres, not one `GalaxyPosition`: a
  sector-local light-year double has a 134 m step at 64 ly, while a metre offset keeps the ship's own precision (4 m at
  3e16 m). The inverse (`GalacticOf`) is good to that 134 m.
- **Tests:** 29 new (800 in all, .NET): positions against a 28-digit reference at 8e20 m (within 4 double steps), a star
  3 ly from a far anchor exact to its own step, the anchor at the ring radius, Kerbol at home's offset, home's frame, the
  inverse, the bit-exact round trip, gap carry, FD18 with a 100 m formation kept to 4 mm, the throttle from 1 c to
  1,000 c (every step under a tenth of what is left, never past the approach radius), drive math, the SOI check, the
  query against brute force. Golden check unchanged under .NET and Mono.
- **`GoldenCheck --layout`** (default seed; `test-output/flying/step1-2026-12-08/layout-92678FBC1719A9CB.md`, same
  under .NET and Mono):

  | From the root, anchored on | home | a star 1,000 ly out (PG 404.0.0-235) | the galactic centre |
  |---|---|---|---|
  | Kerbol | 1e13 m | 9.47e18 m | 2.55e20 m |
  | L (139.7 ly from home) | 1.32e18 m | 9.85e18 m | 2.55e20 m |
  | G (39.9 ly) | 3.77e17 m | 9.20e18 m | 2.54e20 m |
  | the central black hole's place (26,912 ly) | 2.55e20 m | 2.45e20 m | 1e13 m |
  | the farthest star, PG -936.-52.174-0 (87,581 ly) | 8.29e20 m | 8.19e20 m | 5.77e20 m |

  - Nearest neighbours within 20 ly: home median 3.18 ly (min 0.405 ly), 1,000 ly out median 3.13 ly (min 0.751 ly),
    the galactic centre median 1.15 ly (min 0.036 ly, 3.5 thousand stars).
  - FD20 failures: 0 at all three. The closest pair (0.036 ly at the centre) is 43 times two star SOIs; the central
    black hole's nearest star is 1.29 ly away, 226 times its 5.4e13 m limit.
  - The farthest star is found exactly by a branch-and-bound over 112 million sectors in about 3.5 s.
- **For step 2:** the plugin writes `GalaxyLayout` positions as orbit state vectors about the root in home's frame
  (right-handed, +z north); which KSP axes that maps to is UNVERIFIED until step 2's first in-game run.



### Step 2: the root in the product
- Port `exp-root` onto a `real-scale` branch: `Pool/OriginRoot.cs` always on, `PoolLayout.Version` 4, the layout in
  `GalaxyScenario`, stars at real positions at every apply (FD16), the R2 rule (FD17), trips by reload (FD19), SOI (FD20),
  the sun body in the gap (FD21), the Sentinel patch (R5), migration (FD14).
- **In game (`fly2.py`, on its own install copy):**
  - exp-root's distance ladder, now with real positions: L and G at their galactic offsets; orbit, lander (within
    10 cm), a gap pair (within 1 mm);
  - Jump and Cruise home → L → G → home (P4's `check_trip`, by reload): same vessel, right REF, orbit equal to the plan;
  - the Space Center, the editors, the Tracking Station focus on home, L and G: no stair-step lines, no ship moved;
  - a main-menu reload and F9 with the player far from home;
  - a career copy: contracts, Sentinel, a comet; no pool body or root named; no exceptions;
  - `pgtravel` migrated: L's vessels move with L, drifters stay by their star, home untouched;
  - `p4exit.py round` and `p4step2.py trips`.

**Built (2026-12-08, branch `real-scale`, 4862788 … c7a89dd).**
- `Pool/OriginRoot.cs` (from `exp-root`, always on): the root `PGOrigin` appended as body 97 (`PoolTable.Version` 4; v1–v3
  saves are prefixes); its stock patches as on `exp-root`; stars at their real positions from Core's `GalaxyLayout` (FD16);
  the R2 rule at `FlightState.Load` (Space Center and editors home, flight the active vessel's star, a gap ship its nearest
  star or itself past 1e16 m, FD17/FD18) and in the Tracking Station on focus; gap ships carried with `GapCarry`.
- **Frames:** positions are written with `Orbit.UpdateFromFixedVectors` (the orbital-element frame, +z north) and read
  with `Planetarium.Zup.LocalToWorld`; `GET /origin/axis` confirms in game that this is the frame the sky is drawn in.
- **The save's own clock:** a load places everything at the flight state's UT (Planetarium still holds the previous
  game's until the scene starts; using it put Kerbol 28,000 km and L's star 75 km off).
- **Exact gap records:** a ship parked in the gap is stored about the root to the root's double step (256 m at
  1.3e18 m). Each move of the root away and back rounded it again (a 100 m pair came back 966 m apart, and every
  Tracking Station visit focusing home moved the root). The ship's place relative to its star is now kept, with the orbit
  written for it, in memory and in the save (`LAYOUT/GAP`), and reused while nobody flies the ship.
- **Layout in the save:** `GalaxyScenario`'s `LAYOUT { placementVersion anchor GAP{...} }`; a save without it is
  migrated (FD14): stars placed about home, ships orbiting Kerbol beyond its 4e12 m SOI re-placed by the nearest of the
  old 1e13 m spots.
- Every trip by reload (FD19); a group's new system placed at once (`GalaxyScenario.SetMaterialized`); a gap ship lit by
  its nearest shown star (FD21, `ActiveStar`); Sentinel's walk stops at the root and the home guard's bounded inner/outer
  search always runs (R5, `StockFixes/SentinelRootWalk.cs`); `PG_PROXY_DISTANCE` removed; Kerbol's orbit line hidden.
- **The root's scaled object** is stripped: cloned from Kerbol's, it carried the sun's coronas, which turn to face the
  camera; at the origin that gave "Look rotation viewing vector is zero" in pairs and one native crash at a Space
  Center load (`Fly-2`).
- Dev: `Dev/OriginProbe.cs` (`/origin`, `/origin/move`, `/origin/place-gap`, `/origin/axis`); `tools/ingame/fly2.py`.

**In game (2026-12-08, `Root-1` with Blueshift from step 0; `Fly-2`, a Blueshift-free copy, for career and regressions):
`fly2.py setup axis ladder scenes reload trips migrate` 115 checks pass; 1 stock failure (below).**
- **Axis:** each shown star's body lies where the sky draws it, seen from Kerbol: 0.0000009° (home anchor) and 0° (L).
- **Real distances:** L 139.739 ly and G 39.9 ly from Kerbol; L's star 1.322e18 m from the root with home anchored.
- **Ladder** (anchor home, L, G; the gap pair placed with the root at L): L's orbiter steady (relative SMA spread ≤ 9e-12),
  L's lander within 4 mm, the pair 100.005–100.016 m apart steady to 0.1 mm, no exceptions.
- **Trips by reload:** Jump home → L → G → home and a 270-year Cruise home → G: same vessel, REF, orbit equal to the plan,
  the skip, parking and restoring, the anchor following the traveller. The jump home logged one stock
  `PatchedConics._CalculatePatch` NullReferenceException (F-3, seen before the root on near-straight paths).
- **Scenes:** Space Center and VAB anchored home; the Tracking Station follows its focus (Kerbin home, L's planet L); no
  ship moved relative to its body.
- **Reload:** F9 in flight at L keeps the anchor and the orbit; a main-menu reload restores the saved anchor.
- **Migration** (two drifters planted in a copy of pgtravel in the old layout): both re-placed by their own star, 6e12 m
  from L's and 5e12 m from Kerbol, as planted; home vessels untouched.
- **Career** (`pgflycareer`): the Space Center anchors home; contracts name no pool body or root. On `Root-1` 612–748
  stock `OrbitRendererBase.MakeLine` errors came from Blueshift's space anomalies spawning at the Space Center (no map
  view there).
- **R8, fixed (462d697):** a Space Center loaded straight from the main menu crashed natively in Unity's directional
  shadow culling (`CullDirectionalShadows`, from UnityPlayer's public symbols), on `Fly-2` and on `Root-1` alike with a
  fresh save (Root-1 had passed only because its saves had been opened in the Tracking Station first; Blueshift was not
  the difference). Cause: with the root, no body update had reached Kerbin before the Space Center: Kerbin's orbit is
  reversed at spawn but Kerbol's was not, so `Planetarium.FindRootBody` stopped at the root and stock's one startup update
  skipped Kerbin's branch (found by the Fable agent's verification, a246a51; the first reading, "before its children are
  attached", was wrong), and the main menu's planetarium is paused. So Kerbin's `BodyFrame` was all zeros, and the Space Center gives Kerbin inverse rotation, under which `CBUpdate` never sets it. The KSC camera's pivot
  (a stock `SurfaceObject`) read altitude -600 km through that frame, was put at Kerbin's centre, the camera's height from
  `PQS.GetSurfaceHeight` of a zero direction was NaN, both cameras went NaN, and the shadow culling read garbage. Fix:
  one ordinary update of every body just before `PSystemSetup.SetSpaceCentre`, and after it Kerbin's parents reversed up
  to the root (stock reversed Kerbin alone, so Kerbol sat 1e13 m from Kerbin in the Space Center). The pivot now reads
  lat -0.112, lon -74.635, alt 107 m. Found with a dev-only per-frame probe (kept in `test-output/.../r8/`).
- **Regressions after R8, on `Fly-2` (Blueshift-free), real-scale 462d697:** `fly2.py copy setup axis ladder trips scenes
  reload migrate career` 110 pass, 3 fail; `p4exit.py setup pick round` 139 pass, 13 fail; `p4step2.py trips` 65 pass,
  6 fail; no crashes, landed heights and crew as before. Every failure is a check written before the root:
  - trips now always reload (FD19), so `mode` reads "reload" and the in-scene skip record is absent (the skip itself is
    exactly one jump, 21 600 s) — 10 checks;
  - the two home ships on Kerbol escape paths (P4T-p013, P4T2-trav) leave Kerbol's SOI during the long cruise and become
    gap ships about the root, whose orbits each root move rewrites, so `homeUntouched` flags them — 5 checks;
  - `fly2.py` run in this order leaves G in group 0 after `trips`, which `scenes.tsFollows` and `reload` assume is L — 2 checks;
  - `career.noExceptions`: R10's 663 `OrbitRendererBase.MakeLine` exceptions, here without Blueshift (STATUS R10).
  Results in `test-output/flying/step2-2026-12-08/r8/`.
- **Placement tolerance:** a star stays within its slow drift about the root since it was placed plus about 1e-15 of its
  distance (1.3 km for L's star 1.3e18 m out): what an orbit can hold that far out.
- **Finishing step 2 (2026-12-08, `Fly-2`, Blueshift-free; results in `test-output/flying/step2-2026-12-08/finish/`):**
  - **R8 at its source** (a246a51, cherry-picked as 5a9a6dc): `AfterSpawn` completes the reversed chain at spawn, so stock's
    own startup update reaches Kerbin; 462d697's Space Center prefix stays as a second line of defence.
  - **R10** (6444a86, `StockFixes/OrbitRendererDeferredStart`): a pool body hidden before its orbit renderer ever started
    started it at the Space Center after a save switch, where `MapView.OrbitLinesMaterial` is null; stock `MakeLine` threw and
    left the renderer half built. The Start now waits for a scene with a map view (17 deferred, all 17 started in the Tracking
    Station). Blueshift was not the cause.
  - **F-3 once** (d3d0bed, `StockFixes/PatchWithoutReferenceBody`): a `_CalculatePatch` NullReferenceException on a Jump home,
    a patch solved before the traveller's orbit had its body; such a patch now ends as final. Not seen again; the guard has
    not fired yet.
  - **Checks written before the root, updated** (6444a86): `p4step2.check_trip` expects reload trips with the root (FD19);
    home ships that leave Kerbol's SOI are gap ships, compared by a new `gapCarried` check (place and velocity relative to
    their star, moved on in a straight line; dev route `/origin` gap rows carry `relPos`/`relVel`); `fly2` loads L back
    into group 0 before `scenes` and `reload`. A career probe (`Dev/CareerProbe.cs`, ce890ba) runs stock's spawner and
    Sentinel's walk in `fly2`'s career case.
  - **Results with all of it:** the Space Center straight from the main menu 6/6 (sandbox and career, three each); `fly2.py`
    all cases 124 pass (round 2; its 5 failures were F-3 once and the spawn probe counting the wrong list, both fixed; round 3
    `copy setup trips career` 94/0: asteroids and comets spawn with the root at home and at L, Sentinel's walk throws for no
    SMA, beyond Eeloo included); `p4step2.py trips` 75/0; `p4exit.py setup pick round` 158/0 (landed vessels as before);
    the gap pair carried across home → L, G → home and the 270-year cruise; Core 800 tests, golden unchanged.
  - Once, in round 1's setup, L's old lander exploded on unpacking right after L's close-up terrain finished building; it
    did not repeat in rounds 2 and 3 (within 8 mm at every anchor). Recorded, not chased.


### Step 3: one sky frame (on the sky branch)
- FD10: every system's sky turned by home's frame. FD11: a check that each loaded star's sky point lies on its body,
  from home, from L and from G.
- **In game (`fly3.py`):** the angle between each loaded star's sky point and its body, from three systems (expected
  under a pixel); Jump and Cruise arrival directions.

**Built (2026-12-08, branch `flying-sky-frame` from `real-scale`, de6245f, 5d63085, 41a8505).**
- FD10: `SkyFrame.ForSystem` returns home's frame for every system. All its users (the sky, the galaxy map's system views,
  constellations, Cruise and Jump arrival aiming, the departure helper) follow without changes. No generated output
  changes: the golden check passes under .NET and Mono; Core 802 tests pass.
- FD11: Kerbol is not a generated star, so no generated sky ever drew it. `HomeSystem.SeenFrom` gives it as a star (the
  Sun's absolute magnitude 4.83 and colour), and `SkyData` adds it to a generated system's star mesh when it is bright
  enough (within about 70 ly at the sky's limit). Constellations keep the generated stars only, so their figures don't
  change. `VisibleStarList.With` adds one star in brightness order.
- For the player: every generated system's sky now has home's orientation, so constellations no longer turn between
  systems (they only shift with distance), and every loaded star, Kerbol included, sits where the sky draws it. Jump and
  Cruise arrivals come from where the origin star really is. Saves store nothing that depends on the frame (only VBIDs),
  so old saves load unchanged; only the sky and new arrivals differ.
- Dev routes `GET /skyframe`, `POST /skyframe/look`, `POST /skyframe/markers`, `POST /skyframe/arrival`
  (`Dev/SkyFrameProbe.cs`); test `tools/ingame/fly3.py`.

**In game (2026-12-08, own install `Sky-2`, a copy of a real-scale test save with G in group 0 and L in group 1):** the
same build with FD10 switched off, then on.

| Sky | Star | Drawn | Before FD10 | After |
|---|---|---|---|---|
| home | G, L | no (too faint) | 0.000001° | 0.000001° |
| G | Kerbol | yes, magnitude 5.27 | 110.3° | 0.000001° |
| G | L | no (too faint) | 113.0° | 0.000000° |
| L | Kerbol, G | no (too faint) | 105.3°, 94.9° | 0.000001° |

The angle is between the star's place in the sky's frame (or its drawn point) and the direction to its body; under a
pixel everywhere after (9.6 px per degree in a 1024x576 window). A Jump from G's system into L's arrived 4.47° from the
direction of G's star, within the planner's aim. Results and pictures: `test-output/flying/step3-2026-12-08/`. In the
pictures KSP's own map icon for Kerbol covers its faint sky dot, so the numbers are the evidence.

### Step 4: unloaded destinations
- Flight records (written by "Point at target" and the drive card; cleared on arrival).
- Load at planning time when a group is free; "Load now" otherwise (FD7).
- The kept-group warning in the galaxy map's load, the Tracking Station and the Travel tab (FD8).
- The approach guard: FD22's throttle, the drive disengaged, the load and root move by reload, the hand-over to stock's
  SOI entry. Overshoot (already inside the SOI when the star appears): the ship's orbit converted to the star's frame.
- "Re-anchor here" and the automatic re-anchor (FD18).
- Drifters listed as "Near Ilos" in the Tracking Station.
- **In game (`fly4.py`):** home → unloaded G (about 4 ly) with a dev route that moves the ship at drive speed (until
  step 5): the guard throttles, G loads, the ship arrives at the SOI edge; G replaced mid-flight: the warning names the
  ship and G loads again on approach; the overshoot case; a stop in deep space, re-anchor, a second ship docks; a save
  and reload mid-flight.

**Built (2026-12-09, branch `flying-step4` from `main`, 8533586 onwards; main 7080b57 merged in as 627db2c; not merged
into main; Core 867 tests pass, 20 of them step 4's).**
- **Core (`Core/Flight`):** `FlightRecord` and `FlightRecordBook` (one record per vessel: the star, the source, the drive's
  saved state; saved as `FLIGHTS` in `GalaxyScenario`); `FlightText` (the kept-group warning, "Near Ilos", the deep-space
  status); `ApproachGuardRules` (`Decide`: Idle, Watching, Throttling, StopAtSoi, LoadStar, Overshoot, Arrived;
  `SleepSeconds`) and `ReanchorRules`. The Tracking Station model gained `StarPlace.Space` (a star not in KSP).
- **Plugin (`Flight/`):** `FlightRecords` (+ `FlightRecordKeeper`: cleared on arrival, recovery and destruction, pruned
  when a scene is ready), `ApproachGuard`, `FlightReload` (the trips' reload path, with a proto edit and a self-anchor
  request), `StarTarget` + `StarTargetMarker`, `WarpDrives` (`IWarpDrive`, the hook step 5 fills; nothing registered in
  a player build), `Reanchor` + `ReanchorWatch`, `FlyThere` (the Travel tab's "Fly there" and "Deep space" cards),
  `Drifters`. `OriginRoot` gained the self-anchor request, the anchor-proto relayout and `WorldOfStar`/`LayoutOfWorld`.
  Dev builds: `Dev/FlightProbe.cs` (`/fly4` routes) and `Dev/DevDrive.cs` (a real velocity at drive speed, its state in
  the record so it survives a save).
- **Decisions taken while building:**
  - **The guard** runs each physics step for the active vessel only (FD9) and only when it has a record. Far out it
    sleeps: half the time to where the top warp rate's step would pass a tenth of what is left; at most 1 s while a
    drive is engaged, and not at all for 2 s after a drive change. Speed is the larger of `obt_speed` and the orbit's
    own speed (current the moment a drive sets a velocity) plus a drive's translation speed. The frame is the larger of
    `fixedDeltaTime` and the measured UT step over the rate. The rate is the one in effect, not stock's index: stock
    lowers warp with a one-second glide, during which the index already names the lower rate. Between checks it holds
    the warp at the highest rate its last check allowed: a raise (the player's key) or a glide above it is cut in
    `LateUpdate` with an instant `SetRate`, before the next step moves the ship.
  - **Where it stops:** a star that is not loaded, or loaded with the root elsewhere, stops the ship at the approach
    radius (10 × SOI, 4e13 m; an unloaded star's SOI from `GalaxyObjects`, so 5e14 m for the galactic centre): 1×, the
    drive off (FD13), a split load if needed, then a reload that moves the root to the nearest shown star, the
    destination (FD17). A loaded star with the root on it and a drive engaged: the SOI edge, the drive off, and stock
    takes the SOI entry (FD12). Without a drive the guard only watches.
  - **Overshoot** (inside the SOI when the star appears): always by reload, the ship's orbit rewritten about the star
    (`FlightReload.IntoStarFrame`).
  - **Loop guard:** a second approach reload for the same star within 60 s that did not centre the root on it is refused
    with a message; a failed step retries after 15 s.
  - **Revert** is blocked after a guard or re-anchor reload, as after a trip (D8).
  - **A free group (FD7)** is an empty one, or one whose system has no vessels and no other ship's record. "Point at
    target" loads at once only then; otherwise the card offers "Load now" and the guard loads on approach.
  - **The kept-group warning (FD8)** is added to the load line (galaxy map and Travel tab), to the notice after a load,
    and to the Tracking Station's Fly note.
  - **The target** is the body when loaded, else `StarTarget`; set again at flight start, on vessel change and when the
    star loads or leaves (unless the player targeted something else). SAS Target hold is turned on when the vessel can
    hold it.
  - **Stock drops a custom target in the gap** (found in game): `FlightGlobals.UpdateInformation` clears a target whose
    orbit driver equals the main body's; the root has none, so ours (null) matched every frame (F0.9 had passed inside
    Kerbol's SOI). A Harmony pair refuses only that automatic clear, only for our target.
  - **The map marker** is drawn in flight map view only (not over the galaxy map); held at the screen's edge, dimmed,
    while the star is off screen or behind the camera.
  - **Re-anchor (FD18):** offered past 1e16 m from the root; automatic once another non-debris vessel has been loaded
    within 2.5 km for 2 s (throttle 0, warp 0, unpacked); an undock waits for it (the prefix cancels the undock,
    re-anchors, then runs the same port's undock after the reload). Staging decouplers are not intercepted.
  - **Drifters** are listed under the nearest star of any kind (a worker query, 6 ly), the star's row marked "not in KSP"
    when it is not loaded.
  - **FD21/R7** was already built in `ActiveStar` (a gap ship is lit by its nearest shown star); step 4 adds nothing.

**In game (2026-12-09, `Fly-2`, `tools/ingame/fly4.py`; results in `test-output/flying/step4-2026-12-09/`).**
On the build merged with main (7080b57, the central black hole's plugin part): 65 pass, 0 fail (`fly4-final-merged/`).
The first merged run failed the arrival (stock's warp glide, below) and two checks of the test's own; before the merge
58 pass, 2 fail (`fly4-final/`), both the test's (an exact 0 read as missing; a 100 m tolerance against orbit
precision at 2e16 m). Numbers are from both runs; with another agent's KSP running on the machine (load 8.8) the
merged run's reloads were slower. G is 39.85 ly from home at real scale, not about 4 ly: the first leg flies at 300 c.
- **Point at target** (P4T2-home placed 6e12 m from Kerbol): the record, our empty-point target, G loaded at once into
  the free group 1 (1.1 s, split), the target then G's body.
- **Tracking Station:** the ship listed "Near The Sun", "In deep space, 6,000.0 Gm from The Sun"; after the save,
  "Near PG 420.0.0-371", 1.052 ly (an unloaded star, by the worker query). A parked vessel's Fly note in G's group names
  the ship flying to G (FD8).
- **The far leg:** 37 ly at 300 c at 100,000× in 40 s real; the guard checked 142 times (1 s sleeps while a drive is
  engaged).
- **G replaced mid-flight:** the load line before and the notice after both say "P4T2-home is flying to PG 420.0.0-2. If
  PG 420.0.0-2 leaves KSP now, it loads again when P4T2-home gets near."; the record kept; the target back on the empty
  point; the card offers "Load now".
- **Save and reload mid-flight:** the record kept, the dev drive restored at 30 c, the target set again (direction error
  0), the map marker drawn (held at the screen edge, the star being off screen).
- **The approach (2.7 ly at 30 c):** the guard took warp from 100,000× to 1× in 7.05 s real (each level about 1.7 s:
  the step stays under a tenth of what is left, so each tenfold rate lasts about 90 frames, not FD22's estimate of 9);
  worst step 0.0991 of what was left; stopped 4.0002e13 m from G; G loaded in 2.2 s (split, in place of the system that
  had replaced it), then the reload (2.8–12.3 s over the runs) with the root on G.
- **Arrival:** the drive again (keeping 100 km/s): stock itself capped warp at 50× ("orbit event imminent", with the root
  on G its patched conics see the encounter); the guard took 50× to 1× in 1.9 s and stopped 1.7e9 m outside G's SOI
  (worst step 0.091); stock's SOI entry 18 s later; the record cleared ("arrived").
- **Stock's glide (`glide`, added after the merge):** the drive at 30 c 4.4e13 m from G, then 100,000× and stock's
  kind of drop to 50× in one call: the hold cut the glide at once ("warp gliding down at 100000×; held at #3"), then
  50× to 1× in 1.9 s, stopped 1.5e9 m outside the SOI, worst step 0.092.
- **Overshoot:** placed 2e12 m from an unloaded star at 30 km/s: loaded in 1.2 s, the reload converted the ship into its
  frame (2e12 m and 30,000 m/s kept), the record cleared. 4.8–6.7 s passed between the load and the reload's start
  (0.8–1.3 s in the approach), not chased. A ship put there by a teleport while the guard sleeps far out (up to 30 s
  without a drive) is seen that much later (30 s in the merged run): only cheats and dev routes move a ship that way.
- **Deep space:** 1.9e16 m from the root, "Re-anchor here": reload 3.2–12.0 s, the ship 1e13 m from the root, its
  distance to the nearest star changed by 28–160 m over four runs (orbit math about the root at 1.9e16 m holds about
  1e-14 of the distance, more than the 4 m double step).
- **Formation:** 4 ly from a star (1.9e16 m from the root left by the deep-space case), a crewless copy spawned 60 m
  away: the automatic re-anchor 7.6 s later ("vessel near", 63 m); after it the pair was 53.007 m apart and held: drift
  0.02 mm in 5 s at 1×, 9.4 mm (4.4 mm in run 3) across a 10× rails cycle. The re-anchor itself moved the pair relative
  to each other by about 10 m (63 m before, 53 m after; 58 → 67, 63 → 73.5 and 58 → 52.6 m in the other runs): it
  carries each ship from its orbit about the root, which 1.9e16 m out holds positions only to metres (the 4 m double
  step and the orbit math's own error; R17). It fires as a ship comes within 2.5 km, well before ships dock; carrying
  the other loaded ships by their live offsets from the active one would remove the jump (not built).
- **Found and fixed in game:** stock clearing our target in the gap (above); the guard slept 30 s on the 10 m/s
  `obt_speed` reads right after the drive engaged, and a 30 c ship crossed G's SOI (fixed: the orbit's speed, no sleep
  after a drive change); a warp raise between two checks carried the ship 4e13 m through the SOI in two steps (fixed:
  the hold in `LateUpdate`); on the merged build stock's own drop to 50× ("orbit event imminent") glided down from
  100,000× over a second while its index already read 50×, and the ship went 4.5e14 m through the SOI (fixed: the guard
  judges by the rate in effect and cuts the glide; `TimeWarp.setRate` without `instantChange` in the decompile); the
  marker drew nothing for a star off screen (now held at the edge).
- **Regressions on the merged build (`Fly-2`):** `fly2.py` (all cases) 129/0, `p4step2.py trips` 75/0, `p4exit.py setup
  pick round` 158/0, `r12.py copy trip2` 34/0 (`regress-*/`). Trips slow down over a long KSP session: fly2's match step 2
  (10–17 s), but r12 run last, after about 4.5 hours and several dozen trips and reloads in one KSP, took 20–21 s a trip;
  on a fresh KSP 3.3–4.0 s, as in step 2 (3.6–3.8 s). Likely P4-1's kept travellers; not chased.
- **Seen, not ours:** stock's PQS quad collapse (S-1) once after the test teleports the probe away from Kerbin; stock
  logs "CheckEncounter failed to find any intercepts" about 300 times a second while a fast ship crosses near a loaded
  star (F-3's near-straight paths; 12,000 lines in 40 s at 300 c); once, a `NullReferenceException` in stock's
  `TransferTypeSimple.CalculationComplete` when its background transfer calculation finished after a switch from flight
  to the Tracking Station had destroyed the Maneuver Tool (r12's first scene change, outside the trips).
- **New limits (R16, R17):** R17 is the re-anchor's 10 m above. R16: a ship at rest about the root (under about 1 m/s,
  as the dev route left it) has a near-radial orbit about it; across a 10× rails cycle a 58 m pair moved 6.1 m. At 2
  km/s (a ship that left a system keeps km/s) the same pair held to 4–9 mm.
- **Not exercised:** the undock hold (no docked pair in the test saves), a career save, a second ship switching to
  nearby by the player, the galactic centre as a destination (from main after the merge: its 5e14 m approach radius,
  the target named through `GalaxyObjects`).

### Step 5: warp drives
- **Detection** at the main menu by type name (`Blueshift.WBIWarpEngine`, then `FNPlugin.Propulsion.AlcubierreDrive`,
  `WarpEngine.USI_ModuleWarpEngine`). Soft: no reference, no copied code, each adapter off after its first reflection
  failure, logged once.
- **The adapter reads** whether the drive is fitted and engaged, its speed and top speed in c, whether the course is
  locked; it can disengage. Which fields hold these is UNVERIFIED per mod.
- **Drive card:** "Point at target", distance, arrival time at the current and top speed (game and real), the drop-out
  point, and the stop at the SOI edge (FD12).
- **Gate row and disengage** before Jump, Cruise, loads and root moves (FD13).
- **Blueshift's zones** after a root move or a load: refreshed by reflection if a method exists, else stale until the
  next scene (F0.8 decides).
- **Saving while engaged:** a save and reload with the drive on keeps the ship; if not, the mod's actions refuse while
  engaged.
- **Order:** Blueshift (5a), KSP Interstellar Extended (5b), USI (5c), each on its own install copy
  ("Travel-Blueshift" first).
- **In game (`fly5.py`):** LKO → a star 3.5 ly away and one 100 ly away at 30 c: stops at the SOI edge, warp 1×;
  star → unloaded star with the drive engaged; a save and reload while engaged; a Jump refused with the drive on and
  allowed after "Disengage".

**Built (5a, 2026-12-10, branch `flying-step5` from `main` 4d57a2c; not merged into main; Core 882 tests pass, 15 of
them step 5's; the plugin also builds without the dev routes).**
- **Core (`Core/Flight`, `Core/Travel`):** `TravelGate`'s row `WarpDriveOff` ("Warp drive off", fix "Disengage"; only
  when a drive is fitted); `DriveCard` and `DriveText` (the card's numbers and lines: distance, drop-out point, arrival
  at the current and top speed in game time and in real time at the current warp); `DriveCruise` (a locked cruise kept
  across a save); `ApproachGuardRules` gains `FlyingIn` (FD12 stops a drive once per approach: engaged again at the edge,
  it flies in at 1×) and the drop-out margin (R18, below).
- **Plugin:**
  - `Compat/WarpDriveCompat.cs`: detection at the main menu by type name (`Blueshift.WBIWarpEngine` bound to the adapter;
    `FNPlugin.Propulsion.AlcubierreDrive` and `WarpEngine.USI_ModuleWarpEngine` logged only); `BlueshiftFlight` (since
    5b/5c part of `WarpDriveWatch`; zones
    refreshed at flight start and after each in-flight load, saved cruises given back, the guard woken on a drive change,
    a flight record made when the drive starts toward a targeted star); `CruiseKeeper` (saved cruises given back in the
    Space Center and the Tracking Station); `DriveCruises` (`WARP_CRUISES` in `GalaxyScenario`).
  - `Compat/BlueshiftDrive.cs`: the adapter (`IWarpDrive`, `IWarpDriveInfo`), by reflection only, off after its first
    reflection failure (logged once).
  - `Flight/WarpDrives.cs`: `IWarpDriveInfo`, `WarpDriveState`, `Describe` (the engaged drive first, else a fitted one).
  - Drives off (FD13) before in-flight loads (`SystemLoader`), Jump and Cruise (`TravelTransaction`), root moves
    (`FlightReload`, step 4) and at the guard's stops. `TripCheck` fills the gate row; `TravelPanel` has the "Warp drive"
    card ("Point at target", "Disengage") and the row's "Disengage" fix; the Fly there card leaves "Point at target" to it.
  - Dev builds: `Dev/Fly5Probe.cs` (`/fly5` routes: state, Blueshift's multiplier, ignite, throttle, aim, zones, cheats,
    star search, a load straight into flight).
- **Blueshift 1.19.1, what the adapter uses:** on `WBIWarpEngine` (a `ModuleEngines`: `EngineIgnited`,
  `thrustPercentage`) the fields `warpSpeed` (c), `lockedCourseAndSpeed`, `warpCruiseVector`, `warpCruiseVelocityApplied`,
  `needsVelocityUpdate`, `warpFlameout`, `spatialLocation`, `absoluteMaxSpeed`, `status`, `statusL2`, and the methods
  `CalculateBestSpeedSimulated()` and `cancelWarpCruiseVelocity()`; on `BlueshiftScenario` the statics `shared` and
  `interstellarWarpSpeedMultiplier`, the caches `stars`, `planets`, `lastPlanets`, `lastPlanetByStar`, `solarSOIs`, and
  the methods `GetEveryLastPlanet()` and `calculateSolarSOIs()`. Not called: `IsFlamedOut()` (it changes state).
- **Decisions taken while building:**
  - **Engaged** = ignited and (course locked, or throttle × thrust limit above 0). **Disengage** = Blueshift's own
    `cancelWarpCruiseVelocity` when a cruise is on, the course unlocked, the throttle to 0; the engine stays ignited.
  - **Top speed** = Blueshift's simulated best speed, times the interstellar multiplier when the ship is not in
    interstellar space now, capped by the part's maximum; read once a second.
  - **Point at target** does not load the star at once while a drive is engaged (the load would stop it); the card says
    so, and the guard loads at the approach radius.
  - **Blueshift drops out by itself at 1× (R18).** When time warp reaches 1×, Blueshift unlocks the course, takes its
    cruise off and the throttle reads 0, about one second (at 1×) before the guard's stop. Both stops accept it: at the
    SOI edge, a drive seen off after the guard brought it to 1× counts as the stop (the next throttle-up flies in; a
    drive that stays on is stopped at the edge as before); short of the approach radius the guard keeps the drive's
    speed at the drop and loads the star within 3 s of it (capped at half the way to the SOI).
    Who sets the throttle to 0 is not confirmed (not the mod: no disengage is logged; likely Blueshift's flameout reset).
  - **Zones:** rebuilt by reflection (caches cleared, then Blueshift's own two methods) at flight start and after each
    in-flight load; a root move does not make them stale (radii about bodies). F0.8's question answered: refreshed.
  - **Saving while engaged:** Blueshift does not save its course lock, so a save under warp kept 30 c in the ship's orbit.
    The mod saves the cruise and the ship's own velocity (`WARP_CRUISES`) and gives the own velocity back on load: at
    flight start for every vessel, when a vessel goes off rails, and in the Space Center and Tracking Station (R20).
    Saved in KSP's fixed frame: orbit vectors are in `Planetarium.Zup`'s local frame, which turns with the planetarium's
    inverse rotation (built from `inverseRotAngle`; a ship that sat on Kerbin's pad leaves it non-zero, a load resets
    it), so a local vector taken off after the load missed by 0.86 degrees, 0.45 c of 30 c (found in game). The mod's
    actions need not refuse while engaged.
  - **A flight record** is made when the drive starts toward a targeted star without one (source "drive"); with no
    target star nothing guards the flight (R19).
- **Test craft:** `tools/ingame/craft/PG Blueshift Test.craft` (3.4 kB: probe core, battery, S1 warp core, two S1 coils;
  1.80 c at Kerbin).

**In game (2026-12-10, `Root-1` with Blueshift 1.19.1, `tools/ingame/fly5.py`; results in
`test-output/flying/step5-2026-12-09/`, run 5 on the final build, run 4 before the last guard change).** Run 5: 60
checks, 55 pass; the 5 that fail are "no new exceptions" checks failing only on stock's "UNK-BOT-353 had a NaN Orbit and
was removed", a Blueshift space anomaly (R24 below). Every check of the drive, the guard, the load, the save and the gate
passed, in both runs. The numbers are run 5's; run 4's agree to a few per cent.
- **The craft and its speed (R21):** the test craft makes 1.80 c on the pad and 1.76 c in a 700 km Kerbin orbit. The
  test sets Blueshift's `interstellarWarpSpeedMultiplier` in memory through a dev route (17.03 for 30.0 c), again before
  each leg, since Blueshift reads its settings file (multiplier 1) at each scene load. No default and no file changed.
  Infinite propellant and electricity are on. The S1 core needs 600 km of altitude at Kerbin.
- **The card** before each leg: the distance, "The drive drops out 40,000.0 Gm from <star> while <star> loads into KSP,
  then again at the edge of its sphere of influence.", the arrival at top speed: the near star 4.04e6 s of game time
  (40 s real at 100,000×), the 100 ly star 1.05e8 s (17.5 min real).
- **Near star (3.85 ly, PG 420.0.0-1149, 30 c):** "Point at target" (aim error under 0.011 degree on every leg) loaded
  the star into the free group at once. Kerbin's SOI left in 14 s (1×, then 100×). The guard took 100,000× to 1× in
  6.3 s (worst step 0.098 of what was left, run 4). Blueshift dropped out 8.5e9 m short of the approach radius and the
  load started 0.02 s later (R18; on day 1 it never started). The reload moved the root onto the star (about 11 s); the
  ship kept its own 7,661 m/s, drive off. The drive again: stock capped warp at 50× ("orbit event imminent"), so the
  3.6e13 m to the SOI took 39 s real; Blueshift dropped out 8.3e9 m outside the SOI at the guard's 1×, counted as the
  SOI stop; throttle up again: in at 1× (FlyingIn), inside the SOI 1.0 s later. Throttle-up to root on the star: 70 s
  real.
- **Star to unloaded star (PG 420.0.0-1108, 5.27 ly from there):** 100,000× to 1× in 6.3 s; the load 0.02 s after the
  drop; the star loaded into group 1 in place of the first (771 ms, split); stopped 8.7e9 m outside its SOI; in 1.5 s
  after the throttle-up. Leg 71 s real.
- **100 ly (PG 419.-1.-1-278, 100.003 ly):** Kerbin left in 14 s; 1,072 s real at 100,000× to the approach radius;
  100,000× to 1× in 6.2 s; the load 0.02 s after the drop; stopped 9.0e9 m outside the SOI; in 1.5 s. Leg 18.1 min
  real.
- **Save and reload while engaged:** locked at 30 c under 1,000× warp, saved (`WARP_CRUISES` holds the own velocity,
  7,661.20 m/s about the root). That save loaded straight into flight (stock's F9 through a dev route): the ship at
  7,661.20 m/s, 1e-6 m/s off the saved own velocity, course unlocked. Loaded into the Tracking Station: the cruise taken
  off there (R20); flown again: 7,659.12 m/s, 2.1 m/s off (R25 below). Before the fixed frame (run 2) the load left
  1.35e8 m/s (0.45 c) on the ship.
- **Jump refused, then allowed:** from the 700 km orbit with the drive engaged, the row "Warp drive off" failed ("The
  Blueshift warp engine is engaged. Disengage it first.", fix "Disengage") and the review button read "Resolve the
  checks above"; "Disengage" on the row turned the drive off (course unlocked, throttle 0); the row passed and "Review
  trip" was enabled with no other reasons.
- **Found and fixed in game:** Blueshift dropping out by itself at 1× (R18, both stops); the saved cruise in the orbit's
  turning local frame (above); the first SOI-stop fix let a drive that stays on fly in with no stop (fly4's dev drive in
  `arrive` and `glide`, 0 m out): now only a drive seen off after the guard's 1× counts as the stop (fly4: 4.0016e12 m
  and 4.00148e12 m, steps under a tenth). In the tests: Blueshift's multiplier read from a cached top speed; the Jump
  case run in the gap, where Jump is refused for any ship ("The vessel's orbit cannot be read", step 4's), now from
  the orbit save; an exact 0 aim error read as missing.
- **Seen, not ours:** from a 700 km orbit with the star below the horizon, the drive's first move at 1× (by position)
  takes the ship under Blueshift's warp altitude and it flames out ("Needs higher altitude"); the test starts again
  from another point of the orbit (the 100 ly leg, both runs). Blueshift's own zone for a generated star ends at its
  last planet (5.7e8 m for the far star's slot), so inside our 4e12 m SOI the drive keeps interstellar speed: a
  throttle-up just after the fly-in took the ship back out within seconds.
- **New limits:**
  - **R24:** Blueshift's space anomalies (`SPACE_ANOMALY` "tetrahedon", `spawnMode = randomOrbit`) spawn about any body,
    pool slots included, with no body stamp; when the slot is parked stock removes them ("had a NaN Orbit and was
    removed"), and Blueshift spawns them again. Seen in fly5, fly2 `scenes` and fly4 `point` on `Root-1`. Blueshift's
    `celestialBlacklist` would also hide the generated stars from its zones, so it is not the fix; keeping its spawner
    off pool slots is (not built).
  - **R25:** a cruise saved in flight and given back in the Tracking Station or the Space Center (root at home) is about
    2 m/s off for a ship in the gap: the mod's carry keeps a gap ship's velocity relative to its nearest star, and the
    own velocity saved in the flight's frame is given back in the other frame without that offset (a round trip without
    a cruise holds 5e-8 m/s). Fix: save the own velocity relative to the nearest star, as the carry does (not built).
- **Regressions with this build (`Root-1`, Blueshift installed):** `fly4.py` (all twelve cases) 66/0 on the final
  build (`regress-fly4c/`: arrive stopped 4.00155e12 m out, glide 4.00148e12 m, steps under a tenth, formation 1.1 mm
  across the rails cycle). Its first run found the SOI-stop regression above, and that the in-flight load now turns the
  dev drive off (FD13, as planned): its `replace` case checks that and engages the drive again. `fly2.py scenes trips`
  80/1 and `p4step2.py trips` 75/0 (on 8be7bc8; the last change after them only clears a flag at the guard's own SOI
  stop); fly2's one failure is R24's warning. No exceptions; no NaN apart from R24's anomalies.

**Fixes (2026-12-10, branch `flying-step5-fixes` from `main` 4b88b17; not merged; R19, R24, R25, R26; Core 894 tests pass,
12 of them these fixes'; in game on `Root-1` with Blueshift 1.19.1, results in
`test-output/flying/step5-fixes-2026-12-10/`: run 1 all cases, run 2 the three new cases after a test fix).**
- **R19, a drive or time warp with no target star:** `Core/Flight/CourseRules` (the first star whose SOI a straight course
  enters within the look-ahead, ties by id; the look-ahead is ten times the largest SOI plus what the ship covers at the
  top warp rate in five seconds and one frame, capped at 60 ly) and `Flight/CourseWatch` (once a second, only while the
  ship is in the gap and moving: time warp above 1× or a drive engaged). Candidates are the shown stars at their live
  places plus unloaded ones from the star query on a worker (radius twice the look-ahead, the galactic centre included),
  asked again when the ship nears the edge of the last query or the root moves. With no flight record, the star found
  stands in for one (source `course`, never saved, no target set): the guard lowers warp, loads the star at the approach
  radius and stops the drive at the SOI edge exactly as for a recorded star (FD12), and lets go on arrival, when the
  course no longer enters it, or when the ship is still and more than 1.5 approach radii away. A ship not moving costs
  nothing; one moving with nothing on its course costs a ray test a second and a query on a worker whenever it nears
  the edge of the last one (no load, no warp change). The lines: "Slowing time warp: your course crosses X's
  sphere of influence.", "Warp drive stopped: your course crosses X's sphere of influence. Loading X into KSP." (with
  time warp alone: "Time warp stopped: ..."), "Warp drive stopped at the edge of X: your course enters its sphere of
  influence." In game (`notarget`, from the 700 km orbit, the ship turned at an unloaded star 5.19 ly away with no target
  and no record): found 4.45e15 m (0.47 ly) ahead, looking 5.18e15 m ahead at 30 c, 50 s after top warp (9 queries);
  100,000× to 1× in 6.3 s (worst step 0.099 of what was left); the drive dropped out 8.6e9 m short and the star loaded
  0.03 s later at 4.0009e13 m (578 ms); the root moved there; the drive again, still no target: stopped 8.39e9 m outside
  the SOI with the line above; throttle up: in 1.5 s; no record or target at any point; leg 81 s real.
- **R24, Blueshift's anomalies about parked slots:** a Harmony postfix on Blueshift's orbit draw
  (`WBISpaceAnomaly.generateOrbit`, read for behaviour only) refuses the root, a parked slot or an orbit that is not
  finite and draws again (Blueshift's own choice, up to 40 times; if all are refused, no spawn this time). No
  `celestialBlacklist`. In game (`anomalies`, six scene loads with Blueshift's anomaly check run each time): no NaN-orbit
  warning (5a: stock's "had a NaN Orbit and was removed" failed five cases' error checks); 300 draws per load,
  166-202 of them first picked a parked slot and were drawn again, 0 parked hosts, 0 orbits not finite, 0 spawns
  skipped. An anomaly spawned by Blueshift's own spawner about a live generated body (`UNK-LSK-152` about PGSlot43,
  sma 4,204,422 m; a dev switch limits hosts to generated bodies for that one spawn) kept its host and orbit across all
  six loads. The mod's unload parks vessels by main body, so such an
  anomaly is parked with its system and comes back with it (5a's leftover `UNK-BOT-353` came back so).
  - **Also refused since R36's regressions:** an open orbit (e ≥ 1), and one whose periapsis does not clear the host:
    its radius, plus the higher of its atmosphere's depth and its highest terrain (its sphere's `radiusMax`, or a pool
    slot's terrain field), plus 10 km (`Core/Orbits/HostClearance.cs`; 10 km is about the Mun's tallest peaks, a low
    orbit a player would fly). Blueshift had drawn an anomaly at an 89.5 km semi-major axis about PGSlot60, an icy moon
    161 km in radius with peaks to 7.0 km, and stock destroyed it at the next load ("crashed through terrain"). The
    check applies to Kerbol's bodies too. `/fly5fix/anomalies` counts such refusals, and `fly5.py anomalies` checks
    that the live spawn's orbit clears its host.
- **R25, a cruise given back in the Tracking Station:** the saved cruise also holds the ship's own velocity relative to
  the nearest shown star (`star`, `rel`; older saves read as before), the frame the mod's carry keeps a gap ship in when
  the root moves; the Tracking Station and Space Center give it back relative to that star there. In game (`savereload`,
  saved locked at 30 c in the gap, 7,661.27 m/s own): straight into flight 7.6e-8 m/s off; through the Tracking Station
  and back into flight 7.6e-8 m/s off (5a: 2.1 m/s).
- **R26, Blueshift's zone for a generated star:** at each zone refresh (flight start, each in-flight load) the zone of
  every shown generated star (the galactic centre's too) is set to its SOI; Kerbol's stays Blueshift's own (its last
  planet × 1.1). Inside the SOI the drive runs at its in-system speed, outside at the interstellar one. In game
  (`insystem`, right after `notarget`'s fly-in): zone 4.0e12 m = SOI; a throttle-up held "Interplanetary" at 1.7618 c for
  10 s at 1× and the ship stayed in the system (5a: back out within seconds); inward at 1,000×: 3.1e12 m in 5,900 s of
  game time (5.9 s real, mean 1.756 c); outward to the gap: 6,736 s of game time (8.0 s real, warp ramp included), then 30 c
  outside. Crossing at 1.7618 c: edge to star 7,573 s of game time (2.1 h; 7.6 s real at 1,000×, 0.76 s at 10,000×,
  0.076 s at 100,000×), across 15,146 s.
- **The tests:** `fly5.py` gains `notarget`, `insystem`, `anomalies`, and `savereload` saves once the ship is out in the
  gap at interstellar speed (with R26 it crosses the star's SOI at in-system speed first) with a 1e-2 m/s round-trip
  verdict. Dev routes `/fly5fix` (course watch, place against Blueshift's zone, the anomaly counters, a turn without
  "Point at target", the anomaly draw sampled, Blueshift's expiry and check run). Run 1 (all cases, 69/79): every 5a check
  passes again, the error checks included (near: leg 69 s real, stop 8.1e9 m outside the SOI; star to star: 68 s, 8.5e9 m;
  100 ly: 1,083 s, 8.5e9 m; the load 0.02-0.03 s after the drop; in 1.1-1.5 s);
  the 10 failures were the tests' own (only two stars 2.5-5 ly from home, so `notarget` had none of its own and
  `insystem` ran in Kerbin orbit; `anomalies` counted a "homeworld" anomaly that escaped Kerbol into the gap as a parked
  host). Run 2 (`notarget`, `insystem`, `anomalies`): 38/38.
- **Regressions with this build (`Root-1`):** `fly4.py` (all twelve cases) 65/1: the one is `formation.keptAcrossWarp`,
  1.6 cm across the rails cycle against a 1 cm limit, in deep space 40 ly from any star where the course watch held
  nothing (5a saw 1.1 cm fail and 1.1 mm pass; float-rounded positions). `fly2.py scenes trips` 81/0 (5a: 80/1, R24's
  warning). `p4step2.py trips` 75/0 (5a: 75/0; a first run stopped partway for low memory with three KSPs up, 56 checks
  passed and none failed by then, `regress-p4step2b/` is the full run).
- **Seen, not ours or not a problem:** Blueshift's "homeworld" anomaly (`UNK-XWR-127`, no lifetime) leaves Kerbin and
  Kerbol on a hyperbolic orbit over the tests' years of game time and flies on in the gap (finite orbit). Right after
  the SOI stop the course watch lets the star go for 0.1 s at the throttle-up (the drive's speed not yet in the
  velocity) and finds it again; the fly-in is not affected. The dev turn on rails leaves the control part's up 0.0034
  degree off the star (miss 2.85e12 m at 5.19 ly), enough for the 4e12 m SOI.
- **For the owner to judge:** the watch stops only for a star whose SOI the course enters: from 5 ly a hand-aimed course
  must be within about 0.005 degree, so a course a little off passes the star outside its SOI with no stop (it never
  enters the system). Kerbol's zone left as Blueshift has it (1.25e11 m, Eeloo's orbit × 1.1); matching its 4e12 m
  SOI would keep the drive at 1.76 c out to 4e12 m when leaving home (7,600 s of game time; 7.6 s real at 1,000×).
- **Proposed new limit:** **R35:** a Blueshift anomaly about a generated body that is parked with its system past its
  lifetime leaves Blueshift's list (expiry drops an entry whose vessel is missing) and comes back with the system as a
  plain vessel that never expires. From Blueshift's behaviour; not seen in game.

**Built (5b and 5c, 2026-12-10, branch `flying-step5bc` from `main` 4b88b17, the step 5 fixes above merged in (baac56d),
then `main` 4d072c0 (PR #24, the step 5 fixes; PR #25, the moving-root fixes R22, R23 and R28) merged in (7285323); not
merged into main; Core 929 tests pass, 17 of them 5b/5c's, 12 the fixes' and 18 PR #25's).** Neither drive needed a
change to the card, the gate row or the guard. All three read any drive
through `WarpDrives` (`IWarpDrive`, `IWarpDriveInfo`). The guard adds the drive's `TranslationSpeedMps` to the orbit
speed it reads, so it covers both kinds of drive: KSPIE puts its speed in the orbit (as Blueshift does under warp), and
USI moves the ship by position. Both register in `WarpDriveCompat` by type name and reflection (no assembly reference).
Each is off after its first reflection failure, logged once.
- **Core (`Core/Flight/DriveReadings.cs`):** `HighestAffordable` (the top step of a speed table that the power on board
  covers), `NearestIndex` and `StepUnderCap` (a table step for a speed, never above a cap), `TryParseUsiStatus` (USI's
  status line in any culture) and `UsiTopSpeedC`.
- **Plugin:**
  - `Compat/KspieDrive.cs` and `Compat/UsiDrive.cs`: the adapters, with the Harmony patches for R30, R31 and R33 below.
  - `Compat/WarpDriveWatch.cs`: one watch in flight for all three drives (5a's `BlueshiftFlight` folded in). It wakes
    the guard and the course watch (R19) when the active vessel's drive starts, stops, changes speed or locks its
    course. It makes a flight record when a drive starts toward a targeted star that has none. For Blueshift it
    refreshes the zones and gives saved cruises back, as `BlueshiftFlight` did. For KSPIE it stops the drive on every
    ship that is not the active vessel (R34). `CruiseKeeper` does R34 in the Space Center and the Tracking Station.
  - `Flight/WarpDrives.cs`: `IWarpDriveCourse`, optional, the direction a by-position drive moves the ship. USI moves it
    along its own drive part's up, not the control part's, and the course watch now uses that direction.
  - R36 (below): `StockFixes/NavBallRootNorth.cs`, the navball's north about the root in double precision, and
    `Flight/CruiseView.cs`, the orbit lines hidden at drive speed with a course line and a closest-approach marker
    drawn instead (Core: `Core/Flight/CourseCue.cs`).
  - Dev builds: `Dev/WarpProbe.cs` (`/warp` routes: readings, the frame, part actions by name, KSPIE's speed, fields,
    USI's ignition, cheats, each fix on or off, every ship with a KSPIE drive loaded or not, a vessel switch) and
    `Dev/FrameTrace.cs` (`/trace`: the active vessel's orbit and frames, the navball's north and the lines' state, one
    sample per frame, for R36; `/cruise`: the course cue's readings, and R36's fixes off for the before pictures).
- **Test craft:** `tools/ingame/craft/PG KSPIE Test.craft` (RC-001S on KSPIE's Alcubierre Drive (Light)) and
  `PG USI Test.craft` (RC-001S on USI's Alcubierre Drive Z-model 1.25m). `fly5.py` takes `--drive=blueshift|kspie|usi`
  (or `PG_DRIVE`). Each drive is a small class (craft, adapter check, prepare, start, restart, stop, cruise test).
- **KSP Interstellar Extended 1.29.6 (5b; SpaceDock mod 172, `KSPIE-1.29.6.zip`).**
  - **How it works:** `FNPlugin.Propulsion.AlcubierreDrive` is a part module. One drive per vessel is the master
    (`IsSlave` false). The player charges it ("Start Charging": exotic matter from power), then activates it.
  - **Speed:** it starts at 1 c or less and adds a warp velocity to the orbit, at 1× and under time warp alike
    (`_headingAct`: the part's up, times c, times the selected step of an 81-step table from 0.001 c to 100,000 c). A
    change of speed or heading swaps the old warp velocity for the new one.
  - **Its own caps and stops:** it caps the speed for one frame's step by the distance to the nearest body or the
    target. A frame's step under time warp is the rate times 0.02 s, so at 100,000× it slows to 2 c at 4e13 m from its
    target. It drops out by itself ("controlled") when one step at the selected speed would pass the nearest body or the
    target. Unlike Blueshift (R18), it does not drop out when time warp comes back to 1×. It has no zones.
  - **Saves:** `IsEnabled`, the speed and the warp velocity (`serialisedwarpvector`) are saved with the part.
  - **Read:** `IsEnabled`, `IsSlave`, `existing_warp_speed`, `selected_factor`, `_engineThrottle`,
    `maximumAllowedWarpThrotle`, `warpToMassRatio`, `IsCharging`, `_currentExoticMatter`, `exotic_power_required`,
    `_stablePowerSupply`, `_headingAct`, `serialisedwarpvector`, `GetPowerRequirementForWarp(double)`.
  - **Called:** `DeactivateWarpDrive(bool)`. Patched: `DeactivateWarpDrive` (R30), and `PartModule.Save`,
    `PartModule.Load` and `AlcubierreDrive.OnStart` (R33).
- **USI WarpDrive 112.0.1 (5c; GitHub release `v112.0.1`, `WarpDrive_112.0.1.zip`).**
  - **How it works:** `WarpEngine.USI_ModuleWarpEngine` sits on a part with a stock engine; the engine's ignition is the
    bubble. While the engine is ignited and its throttle is above `MinThrottle` (0.05), each physics step moves the
    active vessel by position (`FloatingOrigin.SetOutOfFrameOffset`) along the part's up.
  - **Speed:** set by the throttle, `WarpFactor` (6) and a gravity brake from the main body and its parents, up to
    `FlightGlobals.Bodies[0]`. Far from bodies a turbo multiplies it by `TurboFactor` × `TurboMult`: the part's 4 makes
    24 c, and the test sets 8 for 48 c.
  - **Limits:** it runs only at 1× and in physics warp, since stock refuses rails warp under thrust. Below
    `MinAltitude` (0.5 body radii) it shuts the engine down ("failsafe").
  - **Saves:** nothing goes into the orbit, so there is nothing to save or take off. Stock saves the ignition and the
    throttle.
  - **Read:** `status`, `WarpFactor`, `TurboFactor`, `TurboMult`, `MinThrottle`, and the part's `ModuleEngines`
    (ignition, flameout, throttle, thrust limit). Patched: `GravityBrake()`, finalizer only, which sets
    `GravityBrakes` (R31).
- **Decisions taken while building:**
  - **KSPIE engaged** = any of the vessel's drives enabled; its speed is `existing_warp_speed`.
  - **KSPIE disengage** = KSPIE's own `DeactivateWarpDrive(false)`, the "uncontrolled" stop: the warp velocity comes
    off and the ship keeps its own. The controlled stop would match a target or a circular orbit, and in the gap there
    is none to match. The drive must be charged again afterwards, as after any KSPIE stop.
  - **KSPIE's other readings:** `TranslationSpeedMps` is 0, since the speed is in the orbit, where the guard reads it.
    The course is never "locked": KSPIE turns its warp velocity with the ship. **Top speed** = the highest table step
    whose power the stable supply covers, read once a second; with infinite electricity that is all of it, 100,000 c.
    **Problem** = too heavy for its warp strength, charging (how far), or not charged. KSPIE's own status line reads
    "Charging: 0.00%" for a drive nobody charges, so it is not used.
  - **KSPIE's speed set by the mod** (dev route and test only) is the nearest table step under KSPIE's own cap.
    KSPIE checks for a drop-out with the selected step before the cap, so 32 c asked near Kerbin dropped out at once.
  - **KSPIE's state survives a save** by itself (enabled, speed and warp velocity saved with the part), so there is no
    `DriveCruise` of the mod's own. The saved vector is in a turning frame, though (R33, fixed).
  - **USI engaged** = its engine ignited, not flamed out, and the throttle above `MinThrottle`. The throttle is the
    engine's own, or the one asked for times the thrust limit. Its speed is parsed from `status`.
  - **USI disengage** = the throttle to 0, the engine's own too, so it stops on this step. The engine stays ignited and
    the bubble deployed, as when the player cuts the throttle.
  - **USI's other readings:** `TranslationSpeedMps` = that speed, since it moves the ship by position. **Top speed** =
    `WarpFactor` × `TurboFactor` × `TurboMult`. **Problem** = flamed out, or the failsafe's "Needs higher altitude".
  - **One watch for every drive:** at first `WarpDriveWatch` repeated `BlueshiftFlight`'s wake and record for the other
    drives, so that step 5a's code, where the fixes branch worked, stayed untouched. With the fixes merged, the two are
    one `WarpDriveWatch`.

**In game (5b, 2026-12-10, `Warp-KSPIE` (a copy of `Fly-2` with KSPIE 1.29.6), `fly5.py --drive=kspie`; results in
`test-output/flying/step5bc-2026-12-10/kspie/run3/`; round 1, run 3 on that build, 67/67; round 2 below).**
- **Setup:** infinite electricity and propellant on; KSPIE's speed set to 32 c through a dev route.
- **Each leg:** the ship starts from the 700 km Kerbin orbit. It charges, then activates; KSPIE refuses an activation
  sent before it reports itself charged, so the test waits for the charge. KSPIE starts at 0.03 to 0.06 c there (its
  cap near Kerbin), and the test raises the speed to 32 c. 10,000× in the gap until 1e14 m from the root, then
  100,000×. Started straight at 100,000×, KSPIE drops out by itself while the root is within one step (32 c × 2,000 s).
  In the 100 ly leg KSPIE neither charged nor started from the first point of the orbit: its exotic matter stayed at 0
  through five tries, and KSPIE gives its reason only on screen. The test started again from the other side of the
  orbit, which worked.
- **Near star (3.85 ly, PG 420.0.0-1149):**
  - Into the gap in 15 s; the leg took 71 s real.
  - The guard took the warp to 1× (worst step 0.0995 of what was left) and loaded the star 0.03 s after the drop.
  - After the load the drive was off and the ship kept its own 7,657 m/s.
  - The drive again: stopped 1.91e9 m outside the SOI at 1× (worst step 0.096), drive off. Engaged again, it was
    inside the SOI at once (FlyingIn).
- **Star to unloaded star (PG 420.0.0-1108):** leg 69 s real; load 0.02 s after the drop (worst step 0.099); stopped
  1.89e9 m outside the SOI (0.098); in at once.
- **100 ly (PG 419.-1.-1-278, 100.003 ly):** leg 1,020 s real; worst step 0.1005; load 0.02 s after the drop; own
  10,918 m/s after the load; stopped 1.88e9 m outside the SOI (0.097); in at once.
- **Save and reload while engaged (32 c under 1,000×):**
  - The mod saves nothing of its own (no `WARP_CRUISES`).
  - Stock's F9: KSPIE still engaged at 32 c, the guard watching. Disengaged: 7,658.08661 m/s, 7.6e-6 m/s off the own
    velocity before the save.
  - Through the Tracking Station and flown again, still engaged (before R34's fix, which now takes the drive off there);
    disengaged:
    - without the mod's fixed frame: 1.16e7 m/s (0.04 c) left on the ship (R33);
    - with it: turned 0.22 degree, 2.6e-6 m/s off.
- **Jump refused, then allowed:** the row "Warp drive off" failed ("The KSPIE Alcubierre drive is engaged. Disengage it
  first.") and the button read "Resolve the checks above". After "Disengage" the row passed and "Review trip" had no
  reasons.
- **KSPIE's own Deactivate with an unloaded star targeted:**
  - without R30's fix: a NullReferenceException in `StopWarpSoonAsPossible` and a NaN orbit;
  - with it: 7,658.180178 m/s before, 7,658.180178 m/s after (6e-7 m/s).
  - In run 2, KSPIE's own drop-out near a target took the same path.
- **Found and fixed in game:** the speed asked above KSPIE's cap (above); the "Charging" problem text; R30; R33. In the
  test: the guard's worst step counted across legs (now reset per leg); the TweakScale warnings of the KSPIE bundle
  counted as errors (now known errors).
- **Seen, not ours:**
  - KSPIE's controlled stop with a loaded star as target leaves the ship at rest relative to its main body. It matches
    the star's velocity about the root in the ship's frame.
  - The card's arrival "at top speed" uses the table's top (100,000 c with infinite power, 1,213 s to the near star).
    KSPIE's own cap is lower near bodies and under time warp.

**In game (5c, 2026-12-10, `Warp-USI` (a copy of `Fly-2` with USI WarpDrive 112.0.1, Community Resource Pack and
USI's shared folder), `fly5.py --drive=usi`; results in `test-output/flying/step5bc-2026-12-10/usi/`, round 1, run 1;
round 2 below).**
- **Setup:** infinite electricity and propellant on; the engine ignited; `TurboFactor` 8 (48 c) set through a dev
  route.
- **Real time only.** USI moves the ship only at 1× and in physics warp (at most 4×, 192 c). The near star (3.85 ly)
  would take about a week real, and 100 ly about six months. So each leg starts 6e13 m from the star (`/fly4/place`,
  1,000 m/s sideways), beyond the approach radius with the star unloaded or the root elsewhere. The drive and physics
  warp 4× run from there: about 6 minutes to the approach radius, 10 more to the SOI edge.
- **Near star (PG 420.0.0-1149), from 6e13 m:**
  - The card gave the arrival at top speed (48 c) as 1,390 s. Engaged at 48 c; the R31 fix ran from the first step.
  - The guard took physics warp down 4×, 3×, 2×, 1× (worst step 0.048 of what was left) and loaded the star 0.01 s
    after the drop. The leg took 351 s real.
  - After the load the drive was off and the ship kept its own 1,001.8 m/s.
  - The drive again: stopped 2.61e9 m outside the SOI at 1× (worst step 0.099), drive off. Engaged again, it was inside
    the SOI 0.5 s later.
- **Star to unloaded star (PG 420.0.0-1108), from 6e13 m:** leg 352 s real; worst step 0.048; load 0.01 s after the
  drop; own 991.6 m/s after the load; stopped 2.61e9 m outside the SOI (0.099); in 0.5 s later.
- **The 100 ly star (PG 419.-1.-1-278), from 6e13 m:** leg 352 s real; load 0.03 s after the drop; own 1,002.4 m/s
  after the load; stopped 2.61e9 m outside the SOI (0.099); in 0.5 s later.
- **Save and reload while engaged (48 c in the gap):**
  - No `WARP_CRUISES`.
  - Stock's F9: still engaged at 48 c (stock saves the throttle), the ship at its own 1,001.776 m/s. Disengaged:
    5.5e-9 m/s off.
  - Through the Tracking Station and flown again: engaged at 48 c again at once. Disengaged: 4.7e-7 m/s off.
- **Jump refused, then allowed:** as for KSPIE, from the 700 km orbit ("The USI Alcubierre drive is engaged. Disengage
  it first."; "Review trip" with no reasons after "Disengage"). USI starts at 0.0086 c there and was at 2.4 c when
  "Disengage" stopped it.
- **Out of Kerbol's system (R31):** from the 700 km orbit at physics 4×, the ship reached the gap in 160 s real, then
  ran at 48 c: 5.77e11 m in 10 s at 4×. With the fix off for 10 s it moved 15.7 km: status "inactive", and 602 lines of
  "[WARP] Error in OnFixedUpdate" in 12 s.
- **The watch's flight record** (checked by hand, `usi/autorecord.log`): with a star targeted and no record, the drive
  started in the gap. The record was made (source "drive") and the guard was watching.
- **Found and fixed in game:** in the test only. The place route refused a ship at rest about the root ("Orbit not
  finite"), so each leg is now placed with 1,000 m/s sideways.

**In game, round 2 (2026-12-10, on the build with both merges above (7285323; dc4b71a changes only the test); each
drive's whole `fly5.py` on its own install; results in `test-output/flying/step5bc-2026-12-10/round2/<drive>/final/`).**
New since round 1: `switch` (R34) for KSPIE, and, from the step 5 fixes, `notarget` (R19) for every drive and
`insystem` and `anomalies` for Blueshift.
- **Blueshift (`Root-1`, its symlink pointed at this build for the run): 99/0.**
  - Near star: leg 66.1 s real, worst step 0.0999, load 0.02 s after the drop, own 7,661 m/s after it; stopped 8.70e9 m
    outside the SOI (0.097); in 1.6 s later.
  - Star to unloaded star: leg 66.9 s; load 0.01 s after the drop; stopped 8.36e9 m outside the SOI (0.097).
  - 100 ly: leg 1,090.8 s; load 0.03 s after the drop; own 10,906 m/s; stopped 8.60e9 m outside the SOI (0.095).
  - `notarget`: the course watch found the star 50 s after the start (entry 4.3e15 m ahead, looking 5.2e15 m ahead);
    load 0.02 s after the drop; stopped 8.74e9 m outside the SOI; in 1.5 s later.
  - `savereload`: the cruise given back (R25), 7.6e-8 m/s off the own velocity after F9 and after the Tracking
    Station.
  - `insystem` (R26): the zone is the SOI (4e12 m); in the system the drive stays at 1.76 c, inward from the edge to
    8.8e11 m in 5.9 s real at 1,000×; out to the gap in 8.0 s, then 30 c.
  - `anomalies` (R24): six scene loads, no NaN-orbit warning, no anomaly on a parked slot, every anomaly orbit finite.
- **KSPIE (`Warp-KSPIE`): 91/1.** The one failure was the test's own: `notarget` read an aim error of exactly 0 as
  missing (fixed in dc4b71a). `notarget` alone again (`kspie/final-nt`): 15/0.
  - Near star: leg 68.7 s real, worst step 0.098, load 0.03 s after the drop, own 7,662 m/s after it; stopped 1.91e9 m
    outside the SOI (worst step 0.098); in at once.
  - Star to unloaded star: leg 67.7 s; load 0.02 s after the drop; stopped 1.73e9 m outside the SOI (0.0997).
  - 100 ly: leg 1,020 s; load 0.03 s after the drop; own 10,918 m/s; stopped 1.75e9 m outside the SOI (0.099).
  - `notarget`: no record and no target, the drive pointed at a star 5.19 ly out. The course watch found the star 46 s
    after the start (KSPIE starts slowly near Kerbin; at 32 c it looks 5.5e15 m ahead and the course entered the star's
    zone 4.8e15 m ahead). Load 0.02 s after the drop; stopped 1.87e9 m outside the SOI with the plain line ("Warp drive
    stopped: your course crosses PG 420.0.0-1546's sphere of influence. Loading PG 420.0.0-1546 into KSP."); in at once.
  - `savereload`: stock's F9, 4.2e-9 m/s off the own velocity; through the Space Center and the Tracking Station
    (R34 stops the drive in each), 8.6e-6 m/s off.
  - `ownstop` with the fix: 1.4e-6 m/s off the own velocity. The half without the fix showed nothing this time: KSPIE
    did not charge (as in round 1's 100 ly leg), so its drive never started. That half has no verdict.
  - `switch`: in R34 below.
- **USI (`Warp-USI`): 77/0.**
  - Legs from 6e13 m: near star 350.9 s real, unloaded star 352.0 s, 100 ly 354.6 s; worst approach step 0.048 to
    0.049; load 0.01 to 0.02 s after the drop; own 1,001.6, 991.6 and 1,002.4 m/s after the load; stopped 2.61e9 m
    outside the SOI (0.099); in 0.5 s later.
  - `notarget`: placed in the gap 6e13 m from the star on its course, the course watch found it at once (the course
    entered the star's zone 5.6e13 m ahead, looking 8.0e15 m ahead). Load 0.03 s after the drop; stopped 2.61e9 m
    outside the SOI; in 0.5 s later.
  - `savereload`: F9, 7.2e-10 m/s off; through the Tracking Station, 7.0e-8 m/s off.
  - `leave` (R31): into the gap in 158.5 s real, then 48 c.

**New limits and fixes (5b, 5c):**
- **R30 (fixed):** KSPIE's controlled stop (its own "Deactivate", its own drop-outs) matches the target's velocity. It
  zeroes the ship's orbital velocity, then reads the target's orbit. The mod's target for an unloaded star
  (`StarTarget`) has no orbit, so the stop threw halfway and left a NaN orbit. A Harmony prefix makes that stop
  uncontrolled when the target has no orbit: the warp velocity comes off and the ship keeps its own.
- **R31 (fixed):** USI's gravity brake walks from the main body up the parents until it meets
  `FlightGlobals.Bodies[0]` (Kerbol). For any ship outside Kerbol's system it threw at the root (no orbit), every
  physics step ("[WARP] Error in OnFixedUpdate"), so the drive stopped moving at Kerbol's SOI edge. A Harmony finalizer
  ends the walk at the root, keeping USI's own sum so far. The exception is still thrown and caught at each physics
  step in the gap, about 50 a second. A prefix that ended the walk before the throw would avoid that cost, but it would
  have to redo USI's brake sum in the mod's own code.
- **R32 (limit):** a drive whose speed rises under time warp makes one step at the new speed with the warp the guard
  chose for the old one. KSPIE's speed buttons, or its "maximize speed" toggle with real power, can do this. The step
  can reach KSPIE's own cap (2.5 % of the distance to the target) past the guard's stop. Seen: 0.57 of what was left,
  no overshoot. Fix: the guard throttles for the speed a drive may switch to at once (KSPIE: its selected step under
  its cap); not built.
- **R33 (fixed):** KSPIE saves its warp velocity in the orbit's local frame, which turns with the planetarium's inverse
  rotation (5a's finding), and reads it back as it is. After a load in another frame (the Tracking Station, the Space
  Center), the warp velocity taken off at the stop missed the one in the orbit: 1.16e7 m/s left on the ship. The mod
  saves the vector in KSP's fixed frame as well (`pgWarpFixed`) and turns KSPIE's into the frame of now at `OnStart`.
- **R34 (fixed; the rule the owner accepted for Blueshift's cruises, R20: a drive works only for the active vessel):**
  a KSPIE ship that was not the active vessel kept warping: switched away from, or seen in the Tracking Station or the
  Space Center. Its warp velocity is in the orbit, and nothing guarded it. Now `WarpDriveWatch` stops the drive on a
  ship that stops being the active vessel, on one that goes on rails while not active, and at flight start on every
  ship but the active one. `CruiseKeeper` stops it on every ship in the Space Center and the Tracking Station. Each ship
  keeps its own velocity. A loaded ship is stopped by KSPIE's own uncontrolled stop, as the guard's stop is. For an
  unloaded ship the mod writes the stop into its saved part state: every drive off, and the warp velocity taken off
  its orbit. The warp velocity comes from the fixed-frame value that R33 saves, or KSPIE's own if that is missing.
  The active vessel going on rails under time warp stays engaged, since that is how the drive is flown. USI moves only
  the active vessel, and only at 1× and in physics warp, so it needs nothing.
  - **In game (`switch`, round 2):** two ships 60 m apart in the gap, both started in one frame at 0.001 c. KSPIE
    turns its warp velocity with the ship, so at 32 c the ships' slight attitude wobble parts them at once. Switched to
    the other ship (loaded): the ship left behind was stopped at once, 9.9e-11 m/s off its own velocity, and the new
    active ship flew on. Back to the first ship by stock's own switch, which saves and loads the scene: the other ship
    was stopped at flight start in its saved state, 4.3e-11 m/s off its own. Before the merge with `main` (run 4):
    4.1e-11 and 8.5e-11 m/s.
  - **In game (`savereload`, round 2):** in the Space Center and then the Tracking Station, stopped in each; flown again
    with the drive off, 8.6e-6 m/s off its own velocity.
  - **Found in game:** the first run showed that KSPIE's own start takes a ship on and off rails within the call. The
    watch took that for going on rails and stopped the other ship one step after it started. A ship is now stopped for
    going on rails only if it is still on rails a physics step later.
  - **Left as it is:** KSPIE's part actions work on any loaded ship, so a player can start the drive of a ship that is
    not the active one from its part menu. That ship warps until it goes on rails or the next flight start. At warp
    speed it leaves the physics range, and so goes on rails, within a frame, unless it flies alongside the active
    vessel.
- **R36 (fixed; display only; the owner chose options (a) and (b) below, and asked for a sense of direction in place of
  the lines):** at drive speed under time warp in the gap, the navball flips and the map view's orbit lines and AN/DN
  markers jump at every physics step. The owner recorded it in Blueshift's 100 ly leg at 100,000×, 30 c, about 60 ly
  out.
  - **The navball** (`StockFixes/NavBallRootNorth.cs`): a postfix to stock's `NavBall.Update`, only while the active
    vessel's main body is the root. It takes north from the root's own axis, projected onto the plane under the ship,
    in doubles, and sets the ball's rotation and the heading from it as stock does (stock's own formula, without the
    float sum that loses the root's 1,000 m radius). The markers (prograde, retrograde, target, maneuver) use stock's
    attitude, which the patch leaves alone. Everywhere else stock is unchanged. In the gap the heading now reads
    against the root's pole: at rest stock's north there was float noise too, steady at 1× but 80 to 94 degrees off
    the axis.
  - **The lines** (`Flight/CruiseView.cs`): while the active vessel orbits the root at drive speed, its orbit line,
    the target's, their Ap/Pe and AN/DN nodes and the target's approach markers are not drawn. Drive speed is a drive
    engaged, or over 1e7 m/s about the root (`CourseCue.DriveSpeedMps`): rockets reach 1e4 to 1e5 m/s, a star moves
    under 10 m/s about the root, and the slowest drive step (KSPIE's 0.001 c, 3e5 m/s) is engaged anyway. The patches
    skip stock's drawing and change no map setting, so the lines come back with the player's own settings the frame
    the cruise ends: the drive off and the ship slowed, the approach or SOI stop, a drop-out (another main body),
    another vessel active, or a scene change. In a star system the cost is one compare a frame; in the gap, a drive
    check four times a second.
  - **In their place** (the owner: "we need some kind of indicator of direction if we gotta replace lines at such
    speeds"): a straight course line from the ship along its velocity (the orbit's velocity plus a by-position
    drive's), in flight view and map view, worked out in doubles relative to the camera. It runs to the closest-approach
    point when there is a star, else toward the vanishing point. It is drawn in stock's own blue for the active vessel's
    orbit (the owner's choice, after a first lime version), read at run time from the first patch's colour so a mod
    that recolours orbits is followed; the marker and the label use lighter tints of it, so they read against the sky
    and the galaxy band. A diamond marks the closest approach to the target's
    star, else the flight record's, else the course watch's (R19), with a three-line label, the verdict first: "PG
    420.0.0-1546: will enter its SOI" or "...: will miss its SOI by 15,999.2 Gm"; "passes 999.7 Gm from it (SOI 4,000.0
    Gm)"; and "closest in 15d 1h 52m, 5m 30s at 1,000x". A hand-aimed course from 5 ly must be within about 0.005
    degrees, and the course watch stops only for a star whose SOI the course enters, so this tells the player whether
    they will arrive. The label sits beside the marker, clear of KSP's panels and the star's own ring, or at the top left
    (top right if the marker or the ring is there) while the marker is held at the screen's edge. Nothing is drawn
    outside a cruise, and the drawing behaviour is disabled then.
  - **In game, fixed** (`/trace` one sample per frame, `/cruise` for the cue; `r36b.py`, results and the pictures for
    the owner in `test-output/flying/step5bc-2026-12-10/r36/`): 5e17 m from the root, toward the 100 ly star, at
    100,000× and 1,000×; "before" is the same run with both fixes off (`POST /cruise {off}`). A step below is a
    physics step; the ball's north is read from the ball itself.

    | drive, view | before: steps north turned > 1° (> 10°) | after: largest step turn | after: steps > 1° |
    |---|---|---|---|
    | dev drive 30 c, flight / map, 100,000× | 55 of 55 (42) / 126 of 127 (96) | 0.045° / 0.046° | 0 / 0 |
    | dev drive, flight / map, 1,000× | stock's formula alongside: 52 of 52 / 132 of 132 | 0.043° / 0.047° | 0 / 0 |
    | Blueshift 30 c, flight / map, 100,000× | 52 of 52 (51) / 128 of 128 (120) | 0.026° / 0.019° | 0 / 0 |
    | Blueshift, flight / map, 1,000× | stock's formula alongside: 52 of 52 / 116 of 116 | 0.031° / 0.019° | 0 / 0 |
    | KSPIE 32 c, flight / map, 100,000× | 84 of 85 (68) / 145 of 148 (115) | 0.018° / 0.000° | 0 / 0 |
    | KSPIE, flight / map, 1,000× | stock's formula alongside: 53 of 53 / 122 of 122 | 0.000° / 0.000° | 0 / 0 |

    Again on the final build (only the label's wording and placement changed since), the dev drive: before 52 of 52
    and 118 of 118 steps over 1°, after at most 0.011°. The heading held at 212° through every cruise and after it.
    The ball's north matched the root's axis north, worked out separately by `/trace` in doubles, to float precision
    in every trace with the fix (0.000°); before, it was 97 to 135 degrees off. In Kerbin's orbit the patch did nothing (never applied) and the ball matched stock's
    north (0.0°). Lines: with the fixes off the map drew the patch's 3 line pieces; with them, none during every
    cruise (all three drives, both warps, with and without a target), and the course line and marker on every frame.
    After the drive was stopped, the approach stop and the SOI stop, stock's line was back (1 piece) and the log gave
    the reason ("the drive is off and the ship is below drive speed"). The cue: toward PG 419.-1.-1-278 "will enter"
    (passes 1.26e11 m, 4.07e11 m and 6.85e10 m for the three drives, against a 4e12 m SOI); 3e15 m from PG
    420.0.0-1546 with the dev drive (its flight record's star) 3.3e8 m and 15 days ahead, and the approach stop 19 s
    after 100,000×. With no target toward the 100 ly star the line alone shows (no star within the course look-ahead).
    With no target and no record, Blueshift's drive 3e15 m from PG 420.0.0-1546: the course watch's star on the cue
    at once (2.5e10 m, will enter), the approach stop 18 s after 100,000×, and the lines back. Aimed 2e13 m off the
    star: "will miss its SOI by 15,999.2 Gm"; 1e12 m off: "will enter" (999.7 Gm).
  - **Traced before the fix** (`/trace`, one sample per frame; `test-output/flying/step5bc-2026-12-10/round2/r36/`):
    the dev drive, Blueshift and KSPIE at 30 to 32 c, at 1,000× and 100,000×, 5e17 m from the root; the dev drive
    also 1e14 m out and at 1×. In every case the orbit is not rewritten on rails, the main body stays the root, and the velocity's
    direction and the ship's attitude hold. Neither the camera nor the planetarium frame turns, so the sky holds too.
    The course, the guard's readings and the numbers are not affected; the 100 ly legs passed as before.
  - **The navball:** stock's `NavBall.Update` takes north from `body.position + body.up × Radius − ship.position` as a
    float vector. The root's radius is 1,000 m. At 1e14 to 5e17 m out, float rounding is 1e7 to 3e10 m, so north is
    rounding noise. The noise holds while the ship moves less than the rounding step. At warp each physics step moves
    the ship 1.8e11 m (1,000×) or 1.8e13 m (100,000×), and north turned by more than 10 degrees on most steps: the dev
    drive 39 to 52 of 52, Blueshift 48 of 52, KSPIE 36 of 52 and 47 of 53. At 1× it held 5e17 m out (0 of 57) and
    flipped 1e14 m out (34 of 51).
  - **The lines:** stock draws the orbit about the root, a hyperbola with an eccentricity near 4e22, from points 1e17
    to 1e18 m apart, in float scaled space. The piece that passes the ship comes from the rounding of those far points,
    and that rounding changes as the ship moves. This is read from stock's code and the recording, not traced.
  - **Options:** (a) a postfix to `NavBall.Update` for a ship orbiting the root: north from the root's axis alone, in
    doubles (about 20 lines; the heading would then read against the root's pole); (b) hide the active vessel's and
    the target's orbit lines while the ship orbits the root at drive speed; (c) keep both as display limits. The owner
    chose (a) and (b), built as above.

**Regressions with this build.**
- **R36 (KSP relaunched before each script; results in `test-output/flying/step5bc-2026-12-10/r36/regress-*`):**
  - `fly5.py`, Blueshift (`Root-1`): 94/6. The six are `anomalies.load0-5.liveKept`, one cause: the live anomaly that
    Blueshift's own generator drew this time sat at a 89.5 km semi-major axis about PGSlot60, an icy moon 161 km in
    radius, and crashed through the terrain at the first load ("Vessel UNK-ELC-634 crashed through terrain"). Not
    R36's: the host is a random draw (round 2's was a star, at 2.7e11 m), and R24's host check took any finite orbit.
    Every other case passed, the 100 ly `far` leg among them. Fixed in R24 (above): the orbit must be closed and clear
    the host.
  - `fly5.py`, Blueshift, again with that fix, every case, on the build with the final label (only the cue's colour
    changed since) (`r36/final-fly5-blueshift/`): 101/0,
    `anomalies.liveClearsHost` among them (the live spawn's first pick, PGSlot60, refused and drawn again 11 times, to
    PGSlot13 at a 2.35e8 m periapsis). Of each scene load's 300 sampled draws, 50 to 71 came back with a periapsis under
    the host's surface plus margin and were drawn again; none was open and no spawn was skipped. Blueshift draws such
    orbits about Kerbol's bodies too (Laythe at 58 km from its centre, Vall at 294 km, inside both).
  - `fly5.py`, KSPIE (`Warp-KSPIE`): 93/0.
  - `Warp-USI`: `r36b.py drive` (USI at 1×: the cue and the lines, the ball steady, the lines back after the stop),
    `fly4.py` all twelve cases 66/0, `fly2.py pgfly pgfly5r scenes trips` 81/0.
  - The two `fly5.py` runs were on the build before the label's last change (its wording and placement only); USI's
    and the final proof run on the final build. Core tests 936/0 with the R24 fix.
  - The cue in stock's orbit blue (the final build, `r36/final-blue/`, Root-1, `r36b.py dev coursent`): the colour read
    from the active vessel's first patch (`colorSource: patch`; stock's `patchColor` is half of it, drawn with the
    additive `KSP/Orbit Line` shader), and the line on screen is RGB (0, 133, 139) against stock's own orbit line's
    (0, 132, 140). The marker and label tints read against the dark sky and the galaxy band; the ball, the lines and
    the approach stop as before. KSPIE's pictures 16 to 18 retaken with the final wording (`r36/final-kspie/`, ball max
    0.011° at 100,000×), the blue ones are 19 to 21.
- **Round 2, on the build with both merges (`Warp-USI`, KSP relaunched before each script; results in
  `test-output/flying/step5bc-2026-12-10/round2/usi/regress-final-*`):**
  - `fly4.py`, all twelve cases: 65/1. The one is `formation.keptAcrossWarp` again: 1.27 cm across the rails cycle
    against a 1 cm limit, in deep space far from any star (as in the step 5 fixes' regressions above: 1.6 cm,
    float-rounded positions).
  - `fly2.py scenes trips`: 80/1. The one is a stock `NullReferenceException` in
    `TransferTypeSimple.bw_ProcessCompleted` in the jump from home to L: the Maneuver Tool's background transfer
    calculation finished, most likely after the jump's flight reload had destroyed the tool. Step 4's regressions saw
    the same once ("Seen, not ours").
  - `p4step2.py trips`: 75/0.
- **Round 2, before the merge with `main` (`Root-1`, results in `round2/blueshift/regress-*`):** `fly4.py` 66/0,
  `fly2.py scenes trips` 81/0, `p4step2.py trips` 75/0.
- **Round 1 (`Warp-USI`, plugin f1625a0, `usi/regress-*`):** `fly4.py` 66/0 (arrive stopped 4.00154e12 m out, glide
  4.00148e12 m, steps under a tenth, the formation held 0.0085 m across the rails cycle); `fly2.py scenes trips` 81/0;
  `p4step2.py trips` 75/0.

**BetterTimeWarp (2026-12-10, regressions 2026-12-12; branch `compat-btw`; results in `test-output/flying/btw-2026-12-10/`).**
BetterTimeWarpContinued 2.3.13 (GPL; behaviour read from its code, reached by reflection in the dev routes, nothing
copied) replaces stock's warp rate arrays with named sets, chosen in its window at any time:
- Rails sets have 8 rates, physics sets 4, the first always 1×. Its config ships Standard Warp (stock's, to 100,000×),
  Five Warp (to 1,000,000×), Hyper Warp (to 10,000,000×), and the physics sets Standard (to 4×), Soft (to 1.75×),
  Physics Warp 4-12 (to 12×) and Slow-Mo (1, 0.5, 0.25, 0.1: descending). The player may make sets of any rates.
- `TimeWarp.fetch.warpRates` (or `physicsWarpRates`) is swapped at once (`tools/ingame/btw.py rates`). Stock keeps
  the rate in effect under the same index until the next key: at index 7 under Standard, Hyper Warp leaves 100,000×
  until a key, which then glides to 10,000,000× over a second.
- Its main window is a Space Center addon made once a session; its altitude limits (0 up to index 5, 100 km, 2,000 km)
  go to every body at the main menu; a generated body takes the mod's own limits again when its system loads (both
  read from the code). Stock clamps warp near an SOI change by index (`ClampRateToOrbitTransitions`: index 3), so that
  clamp is 50× under Standard, 125× under Five and 1,000× under Hyper.

- **Found and fixed** (`ApproachGuard`, `CourseWatch`, `ApproachRules`, `ApproachGuardRules`, `CourseRules`; Core
  tests `BetterTimeWarpTests`). Before the fixes, on the same install (`base/`):
  - **A faster set while the guard sleeps.** The sleep is computed for the top rate listed then, and lasts up to 1 s with
    a drive engaged, 30 s without. Standard Warp at 100,000×, then Hyper Warp and a warp key: the dev drive at 30 c,
    1.2 ly out, glided to 9.1e6× in 46 steps (0.92 s) before the guard woke, one step took 62 % of what was left, and
    the ship passed the star (`switch.drive`). On rails alone at 0.1 c, 5e15 m out, the guard slept 30 s and never cut:
    one step took 5.2 times what was left and the ship flew through the unloaded star's SOI, 8.3e11 m from it
    (`switch.rails`). Now a rate in effect above the top the sleep assumed wakes the guard at once (also rails warp
    after physics warp).
  - **Rate lists in any order.** Slow-Mo's physics set descends (1, 0.5, 0.25, 0.1). The guard took its last rate
    (0.1×) for the limit and its hold fired every frame at 0.25×: 366 log lines in 2.5 s (`slowmo`). The throttle now
    picks the highest rate within the bound by value and never a rate below 1×; the hold compares rates; a stop goes
    to 1× only from above.
  - **The physics-warp step.** The guard took Unity's `Time.fixedDeltaTime` for its frame, which is 0.02 s times the
    rate in physics warp, so the step was counted with the rate twice. At Physics Warp 4-12's 12× it lowered warp 12
    times too early (12× to 8× with 8.59e9 m left, where 7.2e8 m was the bound; worst step 0.025 of what was left,
    `physics`); at Slow-Mo's 0.25× it was 4 times too lax. The frame is now `Planetarium.fetch.fixedDeltaTime`, KSP's
    own UT step per rate unit (0.02 s in both modes).
  - **The course look-ahead (R19).** It took the last rails rate for the top, and changed it only at its next check
    (once a second). It now takes the highest listed rate, rails or physics, and checks again when that changes. Its
    60 ly cap covers about 1.2e7× at 30 c but only 1.2e6× at 300 c: at 1e7× and 300 c a ship covers 95 ly a real
    second, so a star could come inside the watch radius between two checks. Before: from 99 ly out the check found
    the far star 51.5 ly ahead, about 0.5 s after warp started (`cap`), by the luck of the check's phase. Now the guard
    holds warp to what the capped look-ahead covers while no flight record names a star (`CourseRules.MaxRateCovered`).
  - **A slower set while warping.** Stock keeps 10,000,000× under index 7, which now lists 100,000×. The guard's hold
    already cut it while the guard was awake (`switchdown`: no step above 100,000× before, one after); the throttle now
    judges by the rate in effect too.
  - **R32 at 1e7×.** A speed raised k-fold at the worst moment (the top rate's step a tenth of what is left) moves k/10
    of what is left in the next step, at any rate: above ×10 it crosses the approach radius. What the rate changes is
    the distance: at 0.3 c the worst moment is 1.8e14 m out at 1e7×, 1.8e13 m at 1e6× and 1.8e12 m at 1e5×, so
    passing the star (approach radius 4e13 m) takes ×12 at Hyper, ×32 at Five and ×230 at Standard. Blueshift's zone
    exit (×17) is in that range at Hyper. Before (`r32`, the dev drive at 0.3 c raised inside a physics step 1.83e14 m
    outside the approach radius): ×10 moved 0.98 of what was left and stopped 3.4e12 m outside the approach radius;
    ×30 moved 5.4e14 m and passed through the star's SOI. Now the guard runs after the drives' own FixedUpdate
    (`DefaultExecutionOrder(1000)`, the drive watch at 999) and cuts the rate before the next UT step: ×10 0.098, ×30
    0.029, no pass. Blueshift changes its speed in `OnFixedUpdate`, so its raises are caught this way. A raise between
    physics steps still made one step at the old rate (R40, fixed 2026-12-16: see "R40 and R41" below).
  - **A hold across a mode change.** The hold kept an index; after a physics-warp switch it read a rails index in the
    physics list and forced Slow-Mo's 0.25× to 0.1× (`slowmo`, first fixed run). It now keeps the rate.
- **With the fixes (`fixed/`, Hyper Warp unless named; stock at Standard for comparison: 100,000× to 1× in about
  6.3 s of real time, stopped 8-9e9 m outside the SOI; all times below are real):**
  - `approach` (the dev drive at 30 c, a flight record): 1e7× to 1× in 10.2 s, seven tiers about 1.7 s apart; the
    worst step 0.098 of what was left; loaded at 4.0017e13 m; stopped 1.67e9 m outside the SOI (worst 0.096) under
    stock's 1,000× clamp.
  - `rails` (no drive, 0.1 c from 5e15 m, a flight record): 1e7× to 1× in 12.3 s, worst 0.098, loaded at 4.0000e13 m.
    Then stock's encounter cap held 1,000×: the last 3.6e13 m to the SOI take about 20 min of real time at 0.1 c.
  - `course` (R19, no record, no target): the drive at 30 c found the star 3.6e16 m ahead (looking 4.7e17 m ahead;
    the cap, 1.2e7×, does not bind at Hyper), 1e7× to 1× in 10.2 s, worst 0.099; rails alone at 0.1 c found the
    second near star 2.0e15 m ahead, 12.0 s, worst 0.0997. Both loaded.
  - `cap` (no record, 300 c, from 99 ly out): warp held to 1,000,000× (the cap 1.21e6×); the check found the far star
    56 ly ahead; loaded at 4.017e13 m, worst 0.099, 1e6× to 1× in 8.7 s.
  - `switch`: the guard woke at 157,026× (the drive) and 238,977× (rails) in the glide's first steps; the worst step
    while raised 0.095 and 0.093 of what was left; no pass. `switchdown`: one step above 100,000×.
  - `physics` (Physics Warp 4-12, 12×, 1 c): lowered at 6.8e8, 4.4e8 and 2.2e8 m left (the bounds 7.2e8, 4.8e8,
    2.4e8); worst 0.099; 12× to 1× in 0.28 s (4.5 s before). `slowmo`: 0.25× left alone, no hold
    events, loaded, worst 0.093.
  - `approach --set="Five Warp"`: 1e6× to 1× in 8.0 s, worst 0.098, loaded at 4.0009e13 m; stopped 1.70e9 m outside
    the SOI under stock's 125× (worst 0.091).
  - `clock` (UT skipped to 1e11 and 1e12 s, then the drive at 30 c from 0.5 ly out): both loaded, worst 0.098 and
    0.097, 8.7 s. KSP's 1× step is 0.020004 s at 1e11 and 0.020020 s at 1e12 (research 26: the clock runs 0.1 % fast
    there), well inside the guard's tenth. From today's 8.5e9 s, UT reaches the planner's 1e12 s limit
    (`TravelSettings.KspUniversalTimeLimitS`) after about 27.5 h of real time at 1e7× (Five 11.5 days, Standard 115).
  - `display` (R36 at 1e7×, 61 ly from the root, 30 c): the ball shown kept its north in all 60 traced frames, R36's
    postfix applied in each (stock's own north, without it, turned up to 174° a frame); the course line drawn and no orbit lines, in
    flight and map (`fixed/shots/display-*.png`).
  - Blueshift at 30 c under Hyper (`fly5.py --drive=blueshift --btw="Hyper Warp" setup detect orbit near far
    notarget`, `fly5-hyper/`): 47/0. `near` (3.85 ly): the leg 15.0 s (51.2 s at stock's 100,000×), 1e7× to 1× in
    10.8 s (6.3 s), worst 0.098, loaded at 4.0018e13 m; the SOI stop 1.63e10 m outside (8.4e9 m), worst 0.099, the
    drive dropping out at 1× (R18). `far` (100 ly): 25.4 s (1,069 s), 10.1 s, worst 0.09995, stopped 1.73e10 m
    outside. `notarget` (R19, 5.2 ly, no target): found at once, 1e7× to 1× in about 10 s, stopped 1.76e10 m outside.
- **Regressions with the final build** (447f972: this branch with `main` d787f22 merged; Warp-BTW, BetterTimeWarp at
  Standard Warp, KSP relaunched before each; `final-*` in the results folder; Core tests 946/0):
  - `fly4.py`, all twelve cases: 66/0. `arrive` stopped 4.0017e12 m out (SOI 4e12 m), `glide` 4.00164e12 m, steps under
    a tenth (0.092, 0.092); the formation held 0.0061 m across the rails cycle.
  - `fly5.py --drive=blueshift`, all cases: 100/0. `near`: 1e5× to 1× in 6.3 s, worst 0.098, stopped 8.9e9 m outside
    the SOI; `far` (100 ly, 1,062 s): 6.1 s, worst 0.0997, 8.2e9 m outside; `notarget` 8.8e9 m outside; `anomalies`
    with `main`'s host check included.
  - `fly2.py scenes trips`: 81/0.
- **Proposed** (R40 and R41 fixed 2026-12-16, see "R40 and R41" below):
  - **R40 (R32 between physics steps):** a speed raised between two physics steps (in Update, as a button's handler
    may) still makes one step at the new speed under the rate the guard chose for the old one: `r32` ×30 at 1e7×, from
    2.2e14 m, moved 5.4e14 m in that step and passed through the unloaded star's SOI to 3.2e14 m beyond (the probe's
    `inUpdate` raise). Blueshift and the dev drive change speed inside the step; KSPIE's speed buttons are not checked.
    Fix as R32 proposed: the guard throttles for the speed a drive may switch to at once. Passing the star needs the
    raises above (×12 at Hyper, ×230 at Standard, at 0.3 c).
  - **R41 (the drive card's real time):** "real at R×" is game time over the rate in effect and leaves out the guard's
    throttle at the end, about 1.7 s a tenfold tier: 10-12 s at Hyper (8 s Five, 6-7 s Standard). At 1e7× a 1.2 ly
    leg at 30 c reads 0.13 s on the card and takes about 10 s. Fix: add the throttle time for the rate list (Core
    knows it: `DriveMath.SimulateApproach`), or say "plus about N s to slow down".
  - USI's drive under physics warp was not run (Warp-USI); the guard's physics-warp step is now right for any drive
    (`physics`, the dev drive at 12×).
- **For the owner:** Hyper Warp and Five Warp are safe with this branch, and so is changing sets mid-flight (before it,
  a faster set picked while warping could fly the ship through a star). The slow-down from the top rate takes about
  10-12 s at Hyper (the card does not count it, R41). Rates above about 1.2e7× in a custom set add nothing at 30 c
  with no flight aimed at a star, and at 300 c the limit is 1.2e6× (the course look-ahead's 60 ly cap); aimed, the guard
  allows any rate. Physics Warp 4-12, Soft and Slow-Mo are fine. Leave "lossless physics" off: it changes KSP's UT
  step, which the guard now reads, but nothing was run with it. About a day of Hyper warp reaches 1e12 s of UT, past
  which trips are refused.

**R40 and R41 (2026-12-16; branch `fix-r40-r41`; on `Warp-BTW` and `Warp-KSPIE`; results in
`test-output/flying/r40-r41-2026-12-16/`).**
- **R40, the fix: a check before the step.** The guard checks again before a physics step advances the clock whenever
  the ship's speed rose more than 1 % since its last decision (`ApproachGuardRules.RecheckBeforeStep`). The check runs
  in KSP's earliest physics stage (`TimingManager`'s ObscenelyEarly, Timing0 at script order -8008), before
  `Planetarium.FixedUpdate` (-104) advances UT and `OrbitDriver` (-100) places the ship (KSP 1.12.5's script orders,
  read from its MonoScript data), and an instant `SetRate` there sets `Planetarium.TimeScale` for that same step. So a
  speed raised in Update, LateUpdate, OnGUI or the UI's EventSystem (any button) is judged before any step is flown at
  it. A raise inside a step is still caught by the late check (R32). With no star guarded, the course watch's speed is
  compared instead, because its look-ahead and warp cap were made for that speed. The check does nothing at 1×.
  Otherwise it costs one speed read per physics step while a star is guarded or the course watch looks ahead, and a
  full check only after a rise.
- **Why not throttle for the top speed (the proposal).** That would cost real time in proportion to how far the top
  speed is above the cruise: a ship at 0.3 c with a 30 c drive would start slowing 100 times farther out, and each tier
  would take about 10 times longer. It would also need each drive's top speed (KSPIE's depends on its power and the
  bodies near it), and it would not cover a drive engaged from rest. The check before the step needs none of this, and
  the throttle stays FD22's: no step over a tenth of what is left, at the speed the step is flown at, whatever the rates.
  Core (`DriveRaiseAndCardTests`): every set (Standard, Five, Hyper, and three sets of a player's own up to 1e11×,
  one of them not in order), 0.01 to 30 c, raises from ×1.02 to ×10,000, from 1e8 to 1e18 m outside the approach radius.
  The step after the raise is at most a tenth of what is left; without the check, ×30 at Hyper passes the star (passing
  needs ×12 at Hyper, ×32 at Five and ×230 at Standard, at 0.3 c).
- **Before** (origin/main 3e10061, `base/`): in `r32` k30u at Hyper, the speed was raised in Update at 2.23e14 m, with
  1.83e14 m left to the approach radius. The next step at 1e7× flew 5.4e14 m (2.9 times what was left), and the ship
  came out 3.16e14 m from the star on the far side, having passed through its SOI. The raises inside the step behaved
  as in the pass (k10 0.098, k30 0.029).
- **After** (`fix-r32-buildA/`): 0.3 c raised ×10 and ×30, inside a step and in Update, at each set's worst moment
  (1.1 times what is left when the top rate's step is a tenth of it: 1.98e14 m outside the approach radius at Hyper,
  1.98e13 m at Five, 1.98e12 m at Standard). Result: 27/0. At every set and in both places, the step after the raise
  was 0.091 of what was left (×10) or 0.027 (×30), and nothing passed. Raises inside the step were caught by the late
  check (`preStepChecks` 0); raises in Update were caught by the check before the step (`preStepChecks` 1). The log reads
  "speed 8.994E+007 -> 2.698E+009 m/s since the last check, under warp 10000000×: checking before this physics step
  (R40)", then "warp 10000000× -> 100000×, ... before the step (R40)". The check ran before the clock advanced in every
  step measured (`preStepBeforeClock` 384 to 634 a leg, `preStepAfterClock` 0). The final build (8e8c346: a catch
  around the check, the KSPIE route and a refactor of the card's arithmetic) was rerun on 2026-12-22 (`final-r32/`,
  a clean rebuild): 27/0, the same shares at every set (0.0909 and 0.0273), `preStepChecks` 0 inside the step and 1
  in Update, `preStepBeforeClock` 353 to 616 a leg, `preStepAfterClock` 0. The first Five run had one stock exception
  as the script left the flight for the main menu between legs (`VesselDeltaV.ProcessPayloadStages`, in stock's
  delta-v coroutine during the scene change, never seen before); the repeat was clean.
- **KSPIE's speed buttons.** `ToggleWarpSpeedUp` (and the ×3 and ×10 actions) only step `selected_factor` in the
  handler. The drive swaps in its new warp velocity in its own `OnFixedUpdate` (read from KSPIE 1.29.6), so the late
  check catches it, as it does Blueshift's. Near a target, KSPIE caps its own speed (under warp, a step at most 2.5 %
  of the distance), which is stricter than the guard. In game (`Warp-KSPIE`, `fly5.py --drive=kspie kbutton`, the star
  recorded but not targeted): at the guard's worst moment for 10 c (1.05e14 m out under 100,000×), KSPIE's own cap
  against the star had already taken it down to 8 c, and the five presses changed nothing (2026-12-16 at the near
  star, `kspie/`; 2026-12-22 at the 5.2 ly star, `kspie2/`: the aim loads the star too, so it was not unloaded). With
  the presses 1e15 m out (`--kraise=1e15`, `kspie3/`), KSPIE went from 10 c to 32 c in its own physics step, as read
  from its code. The first step at 32 c was 0.019 of what was left, the late check caught it (`preStepChecks` 0), and
  KSPIE later slowed itself to 6.3 c near the star. The guard's worst step was 0.098, and the ship stopped 4.0002e13 m
  out and loaded the star 15.8 s after warp started. 7/0.
- **R41, the fix.** The card's real time now counts the guard's slow-down, through the rates in use (BetterTimeWarp's
  set, or the physics list) from the rate in effect. `DriveMath.RealSecondsToStop` takes the steps at each rate whole:
  the same steps as `SimulateApproach`, for a leg of any length. The card names the slow-down when it is a second or
  more, as in "(20s real at 10,000,000×, 12s of it slowing down)". The note under it now reads "Real times are at the
  current time warp and count the slow-down near the star."
- **R41 in game** (`fly5.py --drive=blueshift --btw="Hyper Warp" r41`: Blueshift at 30 c to the star 100 ly away, the
  card read during the cruise at 1e7×). Before (`base-r41/`), 85.6 ly out, the card read "10y 63d 3h (9s real at
  10,000,000×)"; the leg took 21.9 s, 10.2 s of it slowing down. After (`fix-fly5/`), 82.9 ly out, the card read
  "9y 239d 3h (20s real at 10,000,000×, 12s of it slowing down)" (20.24 s); the leg took 20.11 s, 10.2 s of it slowing
  down (`shots/r41-hyper-card-crop.png` in both folders). The estimate counts
  50 physics steps a real second, which the game kept (0.020 s median) except while a picture was taken (a stall of
  1.2 s; the leg is timed from a reading taken after the picture). Blueshift drops out by itself at 1×, and the guard
  then loads at once (R18), so its last tier (about 1.8 s) is not flown. For Blueshift the card is about that much long.
- **Regressions** (KSP relaunched before each script; the build before the card refactor): `fly4.py` all twelve cases
  66/0 (arrive stopped 4.00168e12 m out, glide 4.00164e12 m, worst steps 0.0925 and 0.0921, the formation held 0.0070 m
  across the rails cycle); `fly5.py --drive=blueshift` all cases 100/0 (near: worst 0.097, stopped 8.45e9 m outside
  the SOI; far: 1,077 s, worst 0.0996, 8.19e9 m; notarget 8.78e9 m). No check before the step fired in either: their
  raises are inside the step. Core 1788/0; GoldenCheck OK under Mono and .NET.
- **BetterTimeWarp cases on the final build** (`final-btw/`, Hyper): 41/0. approach, rails, course and cap ran on
  2026-12-17. The PC then crashed during `switch`, and `switch`, `physics` and `slowmo` ran again on 2026-12-22.
  - approach: stopped 4.00179e12 m out (SOI 4e12), worst steps 0.0983 and 0.0956 inside the SOI.
  - rails: at the approach radius 3.99999e13 m, worst step 0.0990, stock's encounter cap at 1,000×.
  - course: worst steps 0.0983 with the drive and 0.09997 on rails, no record made.
  - cap: closest 4.0168e13 m, worst step 0.0991.
  - switch: the guard woke at once on a set switch (at 184,595× with the drive, 182,178× on rails), worst steps 0.0953
    and 0.0997 while raised, no overshoot; the slower set chosen at 1e7× was judged at the rate in effect.
  - physics: Physics Warp 12×, loaded at 64.0 s, worst step 0.0990.
  - slowmo: no hold spam, the 0.25× rate left alone, loaded at 30.1 s, worst step 0.0934.
- **The test machine.** On 2026-12-16 Warp-BTW would not start from 22:51: KSP crashed in Unity's first scene load five
  times, because 107 bytes of `KSP_x64_Data/sharedassets0.assets` had changed on disk (in KSP's mission-builder help
  text; size and date unchanged). It was restored from Warp-KSPIE's identical stock copy (the same in five installs);
  the corrupt copy is in `warp-btw-corrupt-sharedassets0/`. Nothing in these
  tests writes there. In the final runs physics ran at 50 steps a real second in every leg (frame 0.0200 s), so the R41
  figures above stand. Warp-BTW's stock folders matched Warp-KSPIE's before the runs.

### Step 6: exit tests
`tools/ingame/flyexit.py`, results in `docs/flying-results.md`.
- The exit list at the top.
- **Career:** a drive flight to a near star in `pgflycareer`: World Firsts per system as in P4 step 7, the star's flyby
  record, contracts and Sentinel clean.
- **Repetition:** 10 approach loads and 10 root moves in one session (memory as P4 step 8 measures it).
- **Budgets:** the guard costs nothing per frame when no star is near; a root move under 4 s; the Travel tab costs
  nothing per frame when nothing changes.
- **Regression:** `p4exit.py`, `p4step2.py trips`, `dpool.py load map`, `dsstep4.py` (black holes at real positions).

**Built:** 2026-12-12 (`flying-step6`): `tools/ingame/flyexit.py` (one subcommand per case), dev routes
`src/ProceduralGalaxies/Dev/ExitProbe.cs` (`/fly6/ports`, `dock-pose`, `undock`, `find-around`) and the craft
`tools/ingame/craft/PG Blueshift Dock.craft`. **In game:** 2026-12-12 on `Root-1` (Blueshift, stock warp), results in
`docs/flying-results.md`. Every case run; nothing to fix in our code. Drives home → 3.85 ly at 30 c and → 1,000 ly at
300 c loaded the star on approach (0.02 s after the drop, reload 1.9–2.0 s) and stopped within the rule's bound outside
the SOI; the 1,000 ly leg's worst guard step was 0.117 (proposed S6-1). Deep space 2 ly from a star: "Re-anchor here",
the automatic re-anchor for a second ship at 60 m, docking (through a route), held undock: all worked. P4's trips by
reload 2.8–3.8 s; the galactic centre 4.9 s each way; Space Center, Tracking Station and a menu reload 26,912 ly out kept
every ship. Career 41/0, old saves migrated 15/0. Memory 5.5 MB per root move or reload (R42). Budgets met except root
moves over 4 s three times (the centre's Jumps, one load late in a long session). Proposed rows S6-1 to S6-4 and an
owner playtest list in the results.

### Later: Real Solar System
When RSS is installed, generated systems should be mapped at real size too (an Earth twin as big as Earth, orbits in AU).
What it needs, none of it now:
- **Kopernicus coexistence.** RSS is a Kopernicus pack; the mod refuses Kopernicus today
  (`Compatibility.cs`, "Kopernicus replaces the planetary system that ProceduralGalaxies builds on"). Our injector
  extends the prefab Kopernicus rebuilds, and the root (`PGOrigin`) would sit above a Kopernicus-built Kerbol (Sun).
- **A mapping scale** in `KspMapper`: real radii and orbits instead of Kerbal ones, per save, detected from RSS's
  presence at the main menu. Generated output changes only in mapping (a mapping mode, not a `GeneratorVersion` bump).
- **SOI and pool limits:** real systems reach 4.5e12 m (Neptune) and more, so the 4e12 m SOI rule grows (to about
  1e14 m), which real spacing allows.
- **Time warp limits, terrain scale and the surface generator** for planets ten times larger.

### Later: wormholes and anomalies
Unchanged from the first version and accepted (W1–W7): a wormhole is a body in a new slot role (a `PoolLayout.Version`
bump after this plan's v4), seeded and rare, in fixed two-way pairs, used by flying in and confirming; Jump becomes the
wormhole trip; Cruise moves behind a setting.

| # | Question | Accepted |
|---|---|---|
| W1 | What a wormhole is in KSP | A body in a new slot role (one per group). |
| W2 | Where they appear | Seeded per system, about 1 in 20; home gets one. |
| W3 | Pairing | Fixed two-way pairs from the seed, any distance apart. |
| W4 | How a ship uses one | Fly into its SOI below a set speed and confirm; runs the Jump transaction. |
| W5 | Cost | Time (a jump day) and the Δv to reach it. |
| W6 | Anomalies | Rare one-way rifts, or none in v1. |
| W7 | Cruise | Behind a setting, off by default. |

## Shared with the deep-sky plan
- **Black holes** (its step 4, built on `deep-sky-blackholes`): Singularity is attached when a black-hole system loads
  and removed when it unloads. Its sky copy is re-captured on a sky change; with FD17 it must also be re-captured after
  a root move, since the sky does not change but the black hole's surroundings may. Its open B-1 (no saving in close
  orbits) and B-2 (the map camera cannot get close) are its own.
- **The central black hole** (its step 8) sits at its real position, 26,900 ly from home (2.5e20 m). The first
  version's constraints (`D_max` at least 3.4e14 m, no star within 49 ly loadable with it, the hop) no longer apply:
  with real spacing its 5e13 m SOI meets no neighbour. A drive at 30 c reaches it in 3.3 real days at full warp, so its
  guaranteed wormhole (C6) matters more.
- **The sky:** FD10 and FD11 change `SkyFrame` and `SkyRenderer`, built on the sky branch so one branch owns the
  renderer.
- **Nebula regions:** a star inside a nebula is reached like any star. A destination with no star is not supported.
- **Wormhole looks** (its step 6) attach to W1's body as step 4 attaches to a black-hole star.

## Order, branches and installs
1. **0a now:** the two stock fixes as their own pull request to `main` (FD23).
2. **`real-scale` branch from `main`:** steps 1 and 2, porting `exp-root`. Step 1 (Core) needs no KSP and can start at
   once in a worktree.
3. **Step 0b's probes** run on `exp-root`'s build (install `Root-1`) and a Blueshift install, in parallel with step 1.
4. **Step 3** on the sky branch (`deep-sky-*`), after step 2 merges.
5. **Steps 4–6** on `real-scale` after step 2.
6. **Installs:** each workstream has its own copy (`Root-1` for steps 0b and 2, `Travel-Blueshift` for step 5); up to
   three KSPs at once, windowed, about 2048×1080 pixels in total; a KSP is checked by its folder (`/proc/<pid>/cwd`), and
   each install has its own lock.

## Test strategy
- **Core** (`dotnet test`, .NET and Mono): the layout, positions at 8e20 m, re-anchoring, the approach rules and warp
  throttle, drive times, the star query (against brute force), the layout's save format.
- **In game:** one script per step (`fly0.py` … `fly5.py`, `flyexit.py`) in the style of `p4step2.py` and
  `exproot.py`: a results JSON and pictures in `test-output/flying/<step>-<date>/`, dev routes from
  `Dev/FlightProbe.cs` and `Dev/OriginProbe.cs`.
- **Each flight check reads:** the ship's REF and frame; its distance to the star against Core; the root's anchor and
  the layout; warp rates on approach; group loads; the ledger; exceptions and PQS restarts in `KSP.log`.
- **Long flights:** at 100,000× with the drive, or a dev route that moves the ship at drive speed when no drive mod is
  installed.
- **Not automatable:** flying a drive by hand (the owner's playtest); docking in deep space by hand.
- KSP is never built into while it runs; the owner is asked before a running instance they use is restarted.

## Owner questions
Owner (2026-12-08): RQ1–RQ6 accepted as recommended.
| # | Question | Recommendation |
|---|---|---|
| RQ1 | Keep the squeezed layout as an option? (FD24) | No: real scale only. One layout to test and support. |
| RQ2 | How does a player without a drive mod reach other stars? | Jump and Cruise stay as they are until wormholes replace them. Our own simple drive part could come later if wanted. |
| RQ3 | Re-anchor on the ship in deep space? (FD18) | Yes: offered on dropping out of warp more than 1e16 m from the root, and automatic before a second vessel comes near. |
| RQ4 | Where drives stop (FD12, FD22) | At the destination's SOI edge, with the guard lowering warp from far out. |
| RQ5 | Trips take 3–4 s by reload instead of about 1 s in scene (FD19) | Accept. |
| RQ6 | SOI sizes (FD20) | Keep the mapper's 4e12 m (no remap); the central black hole keeps 5e13 m. |
| F3, F4, F6–F8, F10, W1–W7 | — | Accepted earlier; still standing as adjusted above. |

## Not in this plan
- Swapping a system in flight near the active ship (loads near a star stay reloads).
- More than two generated systems in KSP at once.
- Ships in the background triggering loads (FD9).
- A destination with no star (deep space, a nebula's middle); stopping in deep space is supported (FD18), aiming at it
  is not.
- Rockets between stars; relativity; fuel per light-year; crew needs over long flights.
- Showing ships in flight on the galaxy map (open since P5).
- Real Solar System scaling (a later step above).
- The visuals of black holes, nebulae, wormholes and the volumetric galaxy map (the deep-sky plan).

## For the other docs, later
- **`docs/p4-plan.md`:** step 9 (warp drives) moves here as step 5; O19a–c answered by F7 and F8; O19d decided; step 3's
  escaped-vessel item points to "Drifters" here.
- **`docs/deep-sky-plan.md`:** the central black hole section's `D_max`, 49 ly and hop constraints are superseded
  (see "Shared with the deep-sky plan"); its distance becomes 2.5e20 m.
- **`docs/how-it-works.md`:** travel gains real-scale flying: the root, real positions, the R2 rule, approach loads,
  drives; known limits gain "background ships do not trigger loads".
- **`docs/HANDOFF.md`:** the phase table gains this plan after P4.
- **`docs/STATUS.md`:** the workstream row points at this plan's steps; R1–R7 map to FD17, FD19, FD20, FD21 and step 0b.
