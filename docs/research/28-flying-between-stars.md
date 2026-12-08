# Research: flying between stars

Written for the plan after P4 (owner, 2026-12-08): ships fly across the gap to loaded and unloaded stars, with
maneuver-node help, and warp drives become the main way to travel; Cruise and Jump are re-themed later as wormholes and
anomalies.

Sources:
- an ILSpy decompile of the Almost-Stock KSP 1.12.5 `Assembly-CSharp.dll` (`ilspycmd -t <Type>`, cited
  `acs/Type.cs:line`);
- the repo on `p4-travel` at 241565c;
- research 02, 07, 09, 14, 22, 25 and 26, and the M2 results;
- Blueshift's public source (GPL-3, commit 1dcad0c, 2026-10-25), read for behaviour only, no code copied;
- a web search.

Read-only research, 2026-12-08. Nothing was run in game for this report.

## Summary

### Findings
1. **Scaled space is not the limit research 09 feared.** `ScaledSpace` keeps its own floating origin. In every
   `LateUpdate` it moves all scaled objects by the origin target's position and adds that to a double offset
   (`acs/ScaledSpace.cs:166-208`). Bodies and vessels are placed in scaled space each frame from their double world
   positions minus that offset (`acs/ScaledMovement.cs:126, 155`; `acs/ScaledSpace.cs:305-313`). So what is near the
   camera stays precise wherever it is. M2's distance test confirms it up to 1e14 m: the pool planet was 136 scaled
   units from the camera, with a 9 cm float step, at 1e12, 1e13 and 1e14 m (`docs/m2-results.md:58-73`). Only the far
   end of a view is coarse: Kerbol seen from 1 ly is 1.6e12 scaled units away, with a float step of 1.3e5 units. It is
   either clipped or drawn slightly off, which an eye cannot see at that distance.
2. **Physics near a generated body does not depend on the gap.** When the dominant body changes, stock reverses the
   orbit drivers from that body up to Kerbol (`acs/OrbitPhysicsManager.cs:568-577, 842-850`). A reversed driver places
   its parent from itself (`acs/OrbitDriver.cs:700-708`). So Kerbol is placed from the star, not the other way round.
   Numbers near the vessel stay small, and the 1e13–1e16 m to Kerbol shows only in Kerbol's own position.
3. **Where the distance does show:**
   - **Scene starts and returns to the Space Center.** Stock sets the origin from float positions; our
     `PreciseFloatingOrigin` already redoes that in doubles. What is left is one double spacing at the distance:
     2 mm at 1e13 m, 1.6 cm at 1e14, 12.5 cm at 1e15, 2 m at 1e16 and at 1 ly.
   - **In the gap itself.** The vessel's main body is Kerbol and nothing is reversed, so positions are
     `Kerbol.position + pos` with the same spacing. An on-rails neighbour jitters by that much against the active
     vessel. A lone ship does not notice; docking far out at 1e16 m would.
   - **Stock code that reads float transforms of far things.** `FarVesselPressure` was one such bug; the float step at
     1e13 m is already 1 Mm, and it grows with the distance.
4. **Stock finds encounters at these ranges, as far as the code shows.**
   - **Search window.** For a vessel on a hyperbola about Kerbol, whose SOI is infinite, and a target on an ellipse,
     the search runs to the time of reaching three times the target's semi-major axis (`acs/PatchedConics.cs:117-160`).
     For a hyperbolic target it runs to `outerReaches` = 1e20 m (`:24`).
   - **Solvers.** The hyperbolic anomaly solver cannot overflow here: for a 10 km/s departure, `E` is about 13.5 at
     1 ly, against an overflow near 710 (`acs/Orbit.cs:1702-1730`).
   - **Patch counts.** Three patches are enough from Kerbin orbit to a star, and the solver allows up to 150
     (`acs/PatchedConicSolver.cs:12-38`).
   - **Aim.** How precisely a ship must aim is the star's SOI divided by its distance. That is 0.4 at 1e13 m, 0.04 at
     1e14 m, 4e-4 at 1e16 m (0.02°). Whether stock's closest-approach search finds a near miss at 1e16 m is UNVERIFIED.
5. **Stock slows time warp before a predicted SOI change.**
   - `ClampRateToOrbitTransitions` drops rails warp to rate 3 (50×) about 50 s before the patch ends, whenever the
     orbit has a predicted transition (`acs/TimeWarp.cs:1880-1891, 1947-1980`). The top rate is 100,000×
     (`acs/TimeWarp.cs:218`).
   - So a predicted star encounter stops a 100,000× coast safely. An unpredicted one, such as a body that appears
     while the ship is already inside its SOI, gives no transition on rails (UNVERIFIED in game).
6. **Rockets reach only nearby stand-in distances.** Real time at 100,000× for a 10 km/s departure (5.6 km/s of Δv
   from a low Kerbin orbit):

   | Distance | Game time | Real time |
   |---|---|---|
   | 1e13 m | 108 years | 2.8 hours |
   | 1e14 m | 1,086 years | 28 hours |
   | 1e15 m | 10,864 years | 278 hours |

   Beyond 1e14 m, rockets are not playable, and from 1e15 m a coast eats a large share of the 1e12 s UT budget
   (research 26). A warp drive at 1 c covers 1e15 m in 33 s of real time at 100,000×. §4 has the full table.
7. **Our code places both ProxyStars on one fixed orbit at 1e13 m** (`PoolInjector.cs:296-301`,
   `PoolLayout.cs:22-49`). The SOI rule (4e12 m, at most 0.4 × the distance) assumes both. Moving a star at a load is
   feasible: vessels in its SOI keep their orbits relative to the star and move with it, as `PoolLayout.cs:28-29`
   already notes for the phase. The placement would have to be saved, the SOI rule redone, and loads kept away from a
   ship approaching that star (§2).
8. **Blueshift handles stars that orbit Kerbol** (`BlueshiftScenario.cs:1587-1620`: "branches containing another star
   are external star systems"). Its "interstellar" zone starts at 1.1 × the outermost planet's reach of each star. It
   stops time warp only when an SOI change takes the ship out of interstellar space (`WBIWarpEngine.cs:2349-2357`).
   - **At our stars:** a ship entering a ProxyStar's 4e12 m SOI is still "interstellar", since the star's own zone is
     smaller, so warp is not stopped at the SOI edge.
   - **Further in:** crossing into the star's interplanetary zone only re-applies the cruise speed
     (`WBIWarpEngine.cs:1533-1545`).
   - **So:** where a Blueshift ship stops at one of our stars is UNVERIFIED.

### Recommendation
- **Place each system at a fixed spot from home, not per trip.** The spot is the star's real direction from home, at a
  stand-in distance `f(d)`:
  - Ships heading for an unloaded star, and ships that drifted out of a system (step 3's finding), always have one
    place to aim at, and the star is there again whenever it loads.
  - Directions seen from home and from each star match the sky; from one generated star to another they are close but
    not exact unless `f` is linear (§2.4).
- **Distance scale.**
  - **Linear part.** `f(d) = k × d`, with `k` an owner choice:
    - `1e12 m/ly` puts a 5 ly neighbour 1.4 real hours away by rocket;
    - `1e11 m/ly` puts the 140 ly test star 3.9 hours away.
  - **Far stars.** Compressed above a knee and clamped at `D_max`.
  - **Near stars.** Never closer than 2.5 × the system's outermost orbit, so its SOI stays clear of Kerbol's planets.
- **Largest usable distance: 1e15 m for now; 1e14 m is the tested limit.**
  - **1e14 m** passed M2's full check (land, reload, Space Center return).
  - **1e15 m** keeps the double spacing at 12.5 cm, inside the 10 cm landed-height check only after the
    precise-origin fix, which halves it. Stock already uses doubles for orbits there, and the M2 path did not change
    between 1e13 and 1e14 m.
  - **1e16 m and 1 ly** reach 2 m spacing (landed placement, jitter in the gap) and a 0.02° aim tolerance at today's
    SOI. Keep them out until the probes say otherwise.
- **Rockets for the near band, drives for the rest.** About 1e13–1e14 m is reachable by rocket; 1e14–1e15 m only by
  drive.
- **Maneuver help.** The transfer node needs a Lambert solve about Kerbol, not plain aiming: from Kerbin the path is
  bent by Kerbol, and a star at 1e13 m moves 342 m/s, about 1e12 m in a 100-year flight. Departures from a generated
  system chain the step 6 escape helper, star-level then planet-level, onto the Kerbol-frame solution. Add a mid-course
  correction node from stock's own closest approach.
- **Probes first** (§5): the distance sweep extended to 1e15 m (the `PG_PROXY_DISTANCE` override already allows it),
  then 1e16 m and 1 ly (the override needs widening), moving a star, encounter prediction at range, and Blueshift.

### Riskiest unknowns
1. **Encounter finding with tight aim.** Whether stock's closest-approach search finds a 4e12 m SOI at 1e15–1e16 m.
   This decides whether the star SOI must grow with distance.
2. **Orbit lines and the scaled camera's far clip plane.** The clip planes are scene data, not code. Kopernicus needed
   `farClipPlane = 1e14` on KSP 1.9–1.10 against orbit-line flicker (research 04 §21).
3. **Blueshift at our stars**: where it stops, and its star zones going stale after an in-flight load (they are
   computed once per scene).
4. **Heat in the gap.** The R-T-B Kopernicus page warns that heat "can sometimes behave strangely" at interstellar
   ranges, "sometimes related to map zoom".
5. **Landed placement at scene start above 1e15 m.**

---

## 1. Stock behaviour at large distances

### 1.1 Precision at each distance

| Distance | Double spacing | Float spacing (local) | Scaled units | Float spacing (scaled) | Kerbol's pull |
|---|---|---|---|---|---|
| 1e13 m | 2 mm | 1.0 Mm | 1.7e9 | 128 | 1.2e-8 m/s² |
| 1e14 m | 1.6 cm | 8.4 Mm | 1.7e10 | 1 024 | 1.2e-10 m/s² |
| 1e15 m | 12.5 cm | 67 Mm | 1.7e11 | 16 384 | 1.2e-12 m/s² |
| 1e16 m | 2 m | 1.1 Gm | 1.7e12 | 131 072 | 1.2e-14 m/s² |
| 1 ly (9.46e15 m) | 2 m | 1.1 Gm | 1.6e12 | 131 072 | 1.3e-14 m/s² |

- **Double spacing** matters wherever stock adds a Kerbol-relative position to Kerbol's world position: vessels in
  the gap, and the first placement at a scene start.
- **Float spacing** matters for any stock code that reads a far `Transform.position`.
- **Scaled float spacing** matters only for scaled objects that far from the camera.

### 1.2 Scaled space and map view
- **Origin shift.** `ScaledSpace.LateUpdate` shifts every registered scaled object by `originTarget.position` and adds
  that to a static `Vector3d totalOffset` (`acs/ScaledSpace.cs:166-208`).
  - `LocalToScaledSpace` is `local / 6000 − totalOffset` in doubles (`:305-313`).
  - Each `ScaledMovement` sets its object's position that way every frame, from `celestialBody.position` or
    `vessel.GetWorldPos3D()` (`acs/ScaledMovement.cs:93-155`).
  - Nothing accumulates in float, and objects near the origin target are precise.
- **The origin target is scene data** (a serialized `Transform`, `acs/ScaledSpace.cs:8`). M2 measured that it
  re-centres near the vessel in flight (`docs/m2-results.md:68`). In map view it is UNVERIFIED whether it follows the
  planetarium camera's target.
- **Camera limits.**
  - `PlanetariumCamera.maxDistance` is a float clamped on every zoom (`acs/PlanetariumCamera.cs:39, 671`). Stock's
    is 1e8 scaled units, 6e11 m; ours is 3 × the largest apoapsis of the shown systems
    (`BodyReskinner.cs:1356-1386`).
  - To see a whole crossing, the limit would have to follow the active vessel's distance from Kerbol. As a float that
    is fine up to 1e12 units.
- **Clip planes.**
  - The scaled camera's clip planes are not set in code; they are scene data. The flight cameras get a far plane of
    750,000 m (`acs/FlightCamera.cs:354, 381`).
  - Map FX cameras take their planes from `createMapFXCamera` (`acs/MapView.cs:593-603`).
  - **UNVERIFIED and to dump in game:** the scaled camera's far plane, and whether an orbit line whose points lie
    beyond it breaks up. That is Vectrosity drawing in screen space from projected points; Kopernicus's
    `FixFlickeringOrbitLines` (research 04 §21) is the precedent.
- **What a far star looks like.**
  - From inside one system, the other loaded star and Kerbol are 1e13 m or more away, so their scaled bodies are a
    point or are clipped.
  - Our sky (`SkyRenderer`) draws stars from galaxy data and picks the sky by the vessel's star
    (`SkyRenderer.cs:499-506`). In the gap that is home's sky (`ActiveStar.StarOf` falls back to Kerbol,
    `ActiveStar.cs:36-47`).

### 1.3 Physics, floating origin and Krakensbane
- **The thresholds are relative to the vessel, not to Kerbol:**
  - `FloatingOrigin.threshold = 500 m` and `velForContinuous = 5,000 m/s` (`acs/FloatingOrigin.cs:6-10`);
  - `Krakensbane.MaxV = 5 m/s`, `altThreshold = 200` and `altThresholdAlone = 50` (`acs/Krakensbane.cs:7-15`).

  None depends on the distance from Kerbol.
- **The reverse chain.** `setDominantBody` clears `reverse` on every driver, then reverses the dominant body's and each
  parent's up to the root (`acs/OrbitPhysicsManager.cs:568-577, 842-850`).
  - An unreversed driver places its object at `referenceBody.position + pos` (`acs/OrbitDriver.cs:681, 696`). A
    reversed one places the parent at `body.position − pos` (`:700-708`).
  - In flight at a generated planet, the chain is planet → star → Kerbol, so the large number only reaches Kerbol.
    This settles research 09 §2's open question ("Does stock move `reverse` when the dominant body changes in
    flight?"): yes, on every dominant-body change.
- **In the gap.** Kerbol is the dominant body and nothing is reversed.
  - An on-rails vessel is placed at `Kerbol.position + pos`, so it is rounded to one double spacing at its distance
    each frame.
  - The active vessel in physics is not placed that way; only its displayed orbit is derived from it.
  - Two vessels docking in the gap at 1e16 m would see 2 m jitter on the packed one: UNVERIFIED in game, inferred
    from the code.
- **Scene starts.**
  - Stock resets the origin from float `transform.position` values. `PreciseFloatingOrigin` recomputes the KSC's and
    the vessel's positions in doubles (`Physics/PreciseFloatingOrigin.cs:9-23`); M2 saw corrections of up to 4,005 km
    at 1e14 m with the KSC intact.
  - **What the fix cannot remove:** the body's position before the shift carries one double spacing at its
    distance. After the shift the vessel sits within half of that of where its latitude, longitude and altitude put
    it: under 1 cm at 1e14 m, 6 cm at 1e15 m, 1 m at 1e16 m.
  - **Landed vessels.** Stock's landed-vessel loading may correct the height afterwards (UNVERIFIED); M2 measured a
    0.82–0.84 m settle at every distance up to 1e14 m, the same as at 1e12 m.
- **Gravity in the gap.** Negligible beyond 1e13 m (table above), so a coast is a straight line at its excess speed.
  Our `FarColliderGuard` works by distance from the floating origin, not from Kerbol, so it is unaffected.

### 1.4 Patched conics, encounters and maneuver nodes
- **Search window** (`acs/PatchedConics.cs:117-160`). When the synodic period is undefined (a hyperbolic vessel), and
  the reference body's SOI is infinite (Kerbol), the window is twice the time to the true anomaly at:
  - three times the target's semi-major axis, for a target on an ellipse such as a ProxyStar;
  - `outerReaches` (1e20 m, `:24`), for a target on a hyperbola.

  A ship leaving Kerbin on a hyperbola therefore has a search window covering a star at any of these distances. For a
  ship on a Kerbol ellipse, the window is the synodic period.
- **Solvers.**
  - Closest approach: `Orbit.SolveClosestApproach`, with up to 50 time iterations and an epsilon of 1e-4
    (`acs/PatchedConicSolver.cs:26-38`).
  - The SOI time: `SolveSOI`.
  - How tight a miss they still resolve at 1e15–1e16 m is UNVERIFIED (probe F0.3).
- **Hyperbolic anomaly.** Newton's method from `asinh(2M/e)`, with no iteration cap; NaN ends the loop
  (`acs/Orbit.cs:1702-1730`).
  - With `cosh E ≈ r / (|a| e)`, a 10 km/s Kerbol hyperbola has `E ≈ 13.5` at 1 ly. Even at 1e20 m, `E` is about 23.
  - `sinh` and `cosh` overflow near 710, so this is safe.
- **Patch limits.** `CONIC_PATCH_LIMIT` (default 3) up to `maxTotalPatches` 150 (`acs/PatchedConicSolver.cs:12-14,
  106`). Kerbin → Kerbol → star → planet is four patches, so the player raises the limit, or the helper plans the
  capture only once inside the star's SOI.
- **Targets.**
  - The ProxyStar's map icon still draws, so it can be targeted (`BodyReskinner.cs:1299-1303`).
  - Stock's Maneuver Planner offers it as a transfer target from Kerbin or Kerbol orbit (research 14, row 12). Its
    Hohmann answer, about 3,500 years to 1e13 m, is useless.
  - An unloaded star has no body, so it cannot be a stock target. The helper would aim at its spot and load it before
    arrival (§2.5).

### 1.5 Time warp
- **Rates.** Rails warp tops out at 100,000× (`acs/TimeWarp.cs:218`). Altitude limits are per body and are met far
  out in Kerbol's SOI.
- **Before a predicted SOI change.** With `patchEndTransition` not `FINAL`, `ClampRateToOrbitTransitions(rate, orbit,
  3, 50)` holds the rate at index 3 (50×) once the patch end is closer than the time needed to slow down plus 50 s
  (`acs/TimeWarp.cs:1880-1891, 1947-1980`). A predicted encounter with a star is therefore entered at 50×.
- **When the body appears late.**
  - Nothing found in the decompile re-checks an on-rails vessel against a body that appears after its patches were
    solved. The solver recomputes patches each update, so the new body is found on the next solve if the vessel is
    still outside its SOI.
  - If the vessel is already inside the SOI, `_EncountersBody` needs an inbound crossing and finds none
    (`acs/PatchedConics.cs:210-260`), so the vessel stays in Kerbol's frame. UNVERIFIED in game.
- **The clock.** Research 26 covers its accuracy: right to 2.3e-5 up to 3.4e10 s, +0.098 % from 2.75e11 s. A
  1,086-year coast is 1e10 s; a 10,864-year one is 1e11 s.

## 2. Our code that assumes fixed ProxyStar spots

### 2.1 What would have to change

| Where | What it assumes now | Change for per-system spots |
|---|---|---|
| `Pool/PoolInjector.cs:296-301` | Both ProxyStars at `ProxyDistanceM` (1e13 m) on a circular, uninclined orbit, group 1 at mean anomaly π | Keep as the placeholder at injection, then move the star to its system's spot when a system is applied |
| `Pool/PoolInjector.cs:680-722` (`KeepOnFirstStarOrbit`, `LogStarSeparation`) | Group 1's star on group 0's orbit, 2 × D away | Replace with a check of each star against its saved spot, and a separation check between the two loaded stars |
| `Pool/PoolLayout.cs:22-49` | One distance; SOI = min(4e12, 0.4 D); the two SOIs never touch because the stars are opposite | SOI per placement: under 0.4 × the distance to Kerbol (minus Kerbol's planets' reach) and under 0.4 × the distance to the other loaded star; possibly larger far out, to ease aiming (§1.4) |
| `Pool/PoolLayout.cs:81-94` (`ReadProxyDistance`) | Test override 1e11–1e15 m | Widen for the 1e16 m and 1 ly probes |
| `Pool/BodyReskinner.cs:699-718` (`ApplySoi`) | Clamps to the fixed SOI | Use the placement's SOI. `KspMapper` drops orbits outside the SOI (`KspMapper.cs:170`), so the SOI must also cover the system: the spot's minimum distance follows from that |
| `Pool/BodyReskinner.cs:375` (`ReinitChildOrbits`), new step | Children re-initialized after a star re-skin | Set the star's orbit (`Orbit.SetOrbit`) to the spot before the children, then `CBUpdate` |
| `Pool/BodyReskinner.cs:1356-1386` (`RecomputeMapLimits`) | Leaves the placement orbit out on purpose | Unchanged for systems; add the active vessel's distance from Kerbol while it is in the gap, so the map can zoom out over a crossing |
| `Pool/ProxyOrbitLine.cs` | Hides the placement line | Unchanged. A star at 1e14 m or more barely moves: 0.57° per 1,000 years at 1e14 m, 18° at 1e13 m |
| `Pool/DormantGroups.cs` | A group sleeps unless the vessel or the camera is in it; "all of it is 2e13 m from the camera" | Wake the group whose star a ship's patches encounter, so its planets draw in the right place while the capture is planned |
| `GalaxyScenario` (new node) | No placement saved | Save each group's spot, or derive it from the system id and galaxy data. Either way, apply it before the flight scene uses that star |
| `Swap/InFlightReskin.cs:233`, `Swap/SystemLoader.cs` | A re-skin in flight is allowed while the active vessel's star is Kerbol: "about 1e13 m from every slot" (`Compat/ScattererAtmo.cs:22-27`) | Also refuse, or defer, while the active vessel is within some margin (say 1.5 × the SOI) of the spot that group's star would take, or currently holds |
| `Stars/ActiveStar.cs:36-47`, `Rendering/SkyRenderer.cs:499-506` | In the gap, the sky and light are home's | Light is right (Kerbol, about 0 W/m² far out). In the sky, the destination's sky point and its body drift apart by parallax as the ship nears it: hide the sky point of a loaded star, or draw the body's own direction |
| `StockFixes/FarVesselPressure.cs` | The float-transform pressure bug at 1e13 m | The fix is in doubles and works at any distance; look for more stock reads of far float transforms |
| `Physics/PreciseFloatingOrigin.cs` | Corrections tested to 4,005 km | Same code; one double spacing of residual (§1.3) |
| `Persistence/VesselParking` (by live main body) | Kerbol-frame vessels are home vessels and never parked | Unchanged. Vessels in the gap stay where they are, and a fixed spot per system keeps their destination meaningful |
| `Stars/HomeSystemGuards.cs` | Pool bodies left out of Sentinel and contracts | Unchanged. Distinct semi-major axes also remove the duplicate-key case `PoolLayout.cs:30-32` warns about |
| Travel Core: `ExitDetector`, `TripPlanner`, `ArrivalAiming`, `TravelSettings.cs:202-206` | `R_exit` (1e12 m) and `R_entry` must sit inside the SOI with margin | Keep the check against each placement's SOI. Aiming already uses galaxy directions, so with direction-true spots a Cruise or Jump arrival comes from where the origin star really is |
| CommNet | The DSN does not reach 1e13 m | Unchanged. Ships crossing need crew or a relay, and non-solar power |

### 2.2 Is moving a ProxyStar at a load feasible?
Yes, with conditions:
- **Vessels in its SOI move with it.** Their orbits are saved and propagated relative to the star or its planets
  (`PoolLayout.cs:28-29`). Parked vessels are stored relative to their bodies too.
- **Nothing near the active vessel may move.** The in-flight re-skin already requires the active vessel to be outside
  the system. The same rule, with the spot's SOI and a margin, covers a move.
- **Body orbits are not saved.** `PoolInjector` sets them at every start, so a spot must be put back from the save or
  derived again before vessels use that star. Ships in the gap aiming at the spot need it to be the same after a
  reload.
- **Stock caches to refresh.**
  - `OrbitRendererData` and the map limits, as the re-skin already does.
  - CommNet occluders: positions are read each frame; the radius is reset, as in P0.16.
  - Scatterer reads positions each frame.
  - Blueshift's star zones are computed once per scene, so they go stale after an in-flight load (§4.3).

### 2.3 Fixed spot per system or per trip
- **Fixed spot (recommended).** `spot = u(home → star) × f(d)`.
  - Every system has one place, whatever group shows it.
  - A ship sent to an unloaded star flies to a point that will hold that star.
  - Ships that drift out of a system stay near its spot (the step 3 open item).
  - Two loaded spots can be close: two stars 2 ly apart at `k = 1e12 m/ly` are 2e12 m apart. The SOI rule then has to
    shrink both, or refuse to load them together.
- **Per trip.** The destination is placed relative to the departure star, so the L → G direction is exact. But spots
  change with every trip; ships already in the gap lose their target; and positions drift away from Kerbol over a
  chain of trips (the precision band is measured from Kerbol). Not recommended.

### 2.4 Directions under a non-linear scale
With a linear `f`, every direction matches the galaxy. Compressed far stars keep their direction from home but not
from each other: L → G in KSP points along `f(d_G) u_G − f(d_L) u_L`, not along the real L → G direction.
- From home, every star's body sits where the sky shows it.
- From L, Kerbol does too (it is along `−u_L`), but G may not. The difference is the sky problem in the table above.

## 3. Prior art

| Pack | Where its stars are | Travel | Reported problems | Licence |
|---|---|---|---|---|
| Kcalbeloh System | 2.718e14 m by default (research 09 §3.8); a `DistanceFactor` setting moves only Kerbol and Kcalbeloh's stars; up to 100× (about 2.9 ly) | Wormholes (KopernicusExpansion): one orbits Jool; dropping the periapsis under 30 km jumps the vessel | None found on distance at the default | Not shown in search results; UNVERIFIED |
| Infinite Discoveries, galaxy mode | `newSun` at 2.06e13 m (`newSun.cfg:59`, research 09 §3.8) | Flight | None found | GPL-3 |
| Galaxies Unbound (successor: Kerbal Star Systems 2) | Research 09 cited "1/100 of real" from a forum snippet; this search found "1/100" only as a user's guess in a planning thread, so it is UNVERIFIED | Flight, drives | Author: "scaling up the mod will cause bugs related to KSP 1 not being made for interstellar gameplay". A user: Kerbin deforms when switching from a far flight scene back to the Space Center (the float `SetOffset` bug our `PreciseFloatingOrigin` fixes). Orbit-line flicker with many bodies (research 04 §21) | KSS2: CC BY-NC-ND 4.0 |
| Kerbal Galaxy Systems (KGS) | Only known through SDF's SpaceDock page ("Required by KGS"); no page found by search | Not known | SDF's page: Scatterer atmospheres lose their day/night line and flicker around far stars; "orbits are jaggy at distances past 1E+20", with no unit, probably metres (stock's `outerReaches` is 1e20 m) | SDF: CC-BY-NC-SA on SpaceDock, but a patched Scatterer 0.0902 (Scatterer is GPL-3) |
| Kopernicus (R-T-B fork) | n/a | n/a | README: at interstellar ranges heat "can sometimes behave strangely, sometimes related to map zoom"; turn off part heating far away | LGPL-3 |
| Kopernicus Interstellar Consortium (forum) | Proposed unit "ki" = 1e13 m; millimetre accuracy within about 1e14 m (research 09 §3.8) | n/a | n/a | n/a |

None of these packs places stars beyond about 3e16 m. The ones that work well stay at 1e13–3e14 m.

## 4. Travel math and drives

### 4.1 Rockets
Kerbol hyperbola from Kerbin's orbit (μ = 1.1723328e18, r₀ = 1.36e10 m). Times are to reach the distance (a Kerbin
year is 9,203,545 s); real time is at 100,000×. Δv is from an 80 km Kerbin orbit, a single burn, patched conics.

| v∞ from Kerbol | Δv from LKO | 1e13 m | 1e14 m | 1e15 m | 1e16 m |
|---|---|---|---|---|---|
| 3 km/s | 3.0 km/s | 344 y, 8.8 h | 3,592 y, 92 h | 36,178 y, 925 h | 362,128 y |
| 5 km/s | 3.5 km/s | 212 y, 5.4 h | 2,166 y, 55 h | 21,721 y, 555 h | 217,296 y |
| 10 km/s | 5.6 km/s | 108 y, 2.8 h | 1,086 y, 28 h | 10,864 y, 278 h | 108,652 y |
| 20 km/s | 12.7 km/s | 54 y, 1.4 h | 543 y, 14 h | 5,433 y, 139 h | 54,327 y |

- **Escape speed.** Leaving Kerbol from Kerbin's orbit needs 13.13 km/s heliocentric, against Kerbin's 9.28 km/s
  orbital speed.
- **Power.** Kerbol's flux at 1e13 m is about 0.0025 W/m², so solar panels are dead in the gap.
- **Stars move.** A star on a 1e13 m orbit moves 342 m/s, 18° per 1,000 years. At 1e14 m it moves 108 m/s, 0.57° per
  1,000 years.

**What the distance scale means for the two test stars** (G at 39.9 ly, L at 139.7 ly), at 10 km/s:

| k | 5 ly star | G (39.9 ly) | L (139.7 ly) | 1,000 ly |
|---|---|---|---|---|
| 1e11 m/ly | 5e11 m: 5 y, 0.1 h | 4e12 m: 43 y, 1.1 h | 1.4e13 m: 151 y, 3.9 h | 1e14 m: 1,086 y, 28 h |
| 1e12 m/ly | 5e12 m: 54 y, 1.4 h | 4e13 m: 433 y, 11 h | 1.4e14 m: 1,517 y, 39 h | 1e15 m (drive only) |
| 1e13 m/ly | 5e13 m: 542 y, 14 h | 4e14 m (drive only) | 1.4e15 m (drive only) | 1e16 m |

At `k = 1e11 m/ly` a 5 ly star sits at 5e11 m, which is too close: the minimum spot distance (§2.1) applies.

### 4.2 The transfer helper
- **Lambert solve, not plain aiming.** From Kerbin, Kerbol bends the path (escape needs 13.1 km/s at r₀), and a star
  at 1e13 m moves about 1e12 m in a century.
  - The helper solves Lambert's problem about Kerbol for a chosen time of flight: the departure point and time to the
    star's spot at arrival.
  - It takes the departure v∞ against the parent's velocity and makes the ejection node, as step 6's departure helper
    does for escapes. This is all Core math and testable.
- **From a generated system.** The ship first escapes the local star. The star-level v∞ is the Kerbol-frame solution
  minus the star's velocity (10–342 m/s), then the planet-level ejection follows from it: patched conics two levels
  deep.
- **Mid-course correction.** A node from stock's own closest approach once the ship coasts in the gap, or a Core
  closest-approach computation when the target spot has no body yet.
- **Warp drives.** Give the heading to the spot, the distance, the arrival time at the drive's speed, and where to drop
  out. The aim tolerance is the SOI over the distance (§1.4). SAS target-hold accuracy is UNVERIFIED, so "drop out at
  N × SOI, re-aim, go" may be needed far out.

### 4.3 Blueshift (GPL-3, commit 1dcad0c, read for behaviour)
- **Speeds.** The warp curve gives 1 c at 10 warp capacity up to 30 c (`wbiS3WarpEngine.cfg:287-313`).
  `interstellarWarpSpeedMultiplier` defaults to 1 (`settings.cfg`); a forum user reports trouble at 100,000.
- **Planetary speed limit.** Inside a planet's SOI, speed falls to 0.1–0.005 of the maximum by depth
  (`planetarySOISpeedCurve`, `wbiS3WarpEngine.cfg:271-277`; `WBIWarpEngine.cs:1658-1670`).
- **Real times.** At 1 c, 1e13 m takes 9.3 game hours. With the course locked and time warp at 100,000×, it takes:

  | Distance | Real time |
  |---|---|
  | 1e13 m | 0.33 s |
  | 1e14 m | 3.3 s |
  | 1e15 m | 33 s |
  | 1 ly | 316 s |

  With a locked course under time warp, Blueshift adds `warpSpeed × c` along the ship's axis to the orbital velocity
  (`WBIWarpEngine.cs:2188-2206`) and takes it off when the course unlocks (`:2166-2186`). At 1× it moves the ship
  every physics step (`:2236-2263`).
- **Zones** (`BlueshiftScenario.cs:867-880, 1587-1620`):
  - A star's "solar SOI" is 1.1 × the reach of its own planets. Branches that contain another star are ignored, so
    Kerbol's zone is about 1.2e11 m and our ProxyStars count as separate systems.
  - Stars are detected by `isStar` (set on `PGSlot00` and `PGSlot40`) or a `SunShaderController`
    (`BlueshiftScenario.cs:887-913`).
  - The zones are computed once per scene.
- **Stopping.**
  - On an SOI change, warp stops only if the ship leaves interstellar space (`WBIWarpEngine.cs:2349-2357`).
  - Crossing a zone boundary while warping only re-applies the cruise velocity (`:1533-1545`).
  - Our star's SOI (4e12 m) is larger than its solar zone, so entering the SOI does not stop warp. Stock's
    `ClampRateToOrbitTransitions` would still drop time warp to 50× before a predicted planet encounter. Where a
    locked-course ship ends up is UNVERIFIED.
- **Across the gap.** The gap counts as interstellar, so the cruise works across it. The kill at an SOI change gives
  what O19d needs, as long as the destination star's zone covers its SOI edge, which ours does not. Either we stop the
  warp ourselves at the SOI edge (stock `TimeWarp.SetRate(0)` on `onVesselSOIChanged` into a pool star), or Blueshift's
  `LAST_PLANET` override (`BlueshiftScenario.cs:1596-1600`) is set to cover the SOI.

## 5. Probes for step 0

Run in a fresh test install like the others. For Blueshift, use a separate install ("Travel-Blueshift"). Never use the
owner's saves.

| Probe | Set-up | Measure | Pass |
|---|---|---|---|
| **F0.1 Distance sweep 2** | `PG_PROXY_DISTANCE` at 1e13, 1e14, 1e15 m, then 1e16 m and 9.46e15 m (the override must be widened first); a fresh save each; materialize; orbit; land a rover; main-menu reload; return to the Space Center; Tracking Station; map view of the system | Landed height before and after reload, parts; origin corrections; scaled distance and float step of the focused planet; orbit lines of the system (continuous, no flicker); the scaled camera's clip planes (`P5Probe` camera dump); exceptions | Height change ≤ 10 cm, all parts; KSC intact after the return; lines clean; no exceptions |
| **F0.2 Life in the gap** | At 0.5 D in Kerbol's frame for each D: two vessels 100 m apart; rails warp 100,000× for 100 years; physics at 1× for 5 min; map view of the ship | Relative jitter of the packed neighbour; semi-major axis drift on rails; part temperatures over the coast with the map zoomed in and out; solar flux; CommNet state | Jitter ≤ 10 cm up to the chosen D_max; temperatures steady; no exceptions |
| **F0.3 Encounters at range** | Vessels in Kerbol's frame on hyperbolas aimed at a star at each D, with aim errors of 0.1, 0.5 and 0.9 × SOI / D; a maneuver node edit on one | Whether stock draws the encounter (patches, closest approach, SOI time); the time warp clamp before the SOI (rate when crossing); the SOI change happening on rails at 100,000×; stock's Maneuver Planner's answer for the ProxyStar | Encounter found for every miss under the SOI; entry at ≤ 50×; no skip-over |
| **F0.4 Moving a loaded star** | Dev route: set group 0's ProxyStar orbit to a new direction and distance, in the Tracking Station and in flight with the active vessel in Kerbol's frame; landed and orbiting vessels in that system | Vessels' positions relative to their bodies before and after; map caches; CommNet occluders; Scatterer; dormant-group wake; save and reload with the placement restored by the dev route | Relative positions unchanged to 1 mm; no exceptions; drawing correct |
| **F0.5 Load on approach** | A ship coasting toward group 1's spot with no system loaded; load the system in flight at 1.5 × SOI on rails, and once at 0.5 × SOI (inside) | Encounter picked up on the next solve; inside-SOI case: frame, patch, what stock does at the next unpack | Outside: normal SOI entry. Inside: record the behaviour (expected to stay in Kerbol's frame) |
| **F0.6 Departures** | Escape from LKO with v∞ of 5, 10 and 20 km/s toward a star at 1e13 m; from a generated planet toward Kerbol's frame | Patch count needed; real time at 100,000×; a Core Lambert solution against stock's propagated arrival | Arrival within the SOI with the helper's node and at most one correction |
| **F0.7 Sky consistency** | Ship at 0.1, 0.5 and 0.9 of the way to a loaded star | Angle between the star's sky point and its body; Kerbol's body and its sky point seen from the destination | Record the errors; decides the sky change |
| **F0.8 Blueshift** | Travel-Blueshift install; Blueshift's log line "Artificial SOI for PGSlot00"; a warp ship from LKO to a ProxyStar at 1e13 and 1e14 m with a locked course and 100,000×; save and reload with the course locked; an in-flight load of another system into the other group, then warp to it | Zone of the ship in the gap; where warp stops (SOI edge, solar zone, planet SOI, or not at all); the orbit after unlock; stale zones after the in-flight load | Stops at or before the planet zone, or the stop we add at the SOI edge works; reload keeps the ship; zones right after a scene change |

## Sources
- Decompile: `acs/ScaledSpace.cs`, `acs/ScaledMovement.cs`, `acs/PlanetariumCamera.cs`, `acs/MapView.cs`,
  `acs/FlightCamera.cs`, `acs/PatchedConics.cs`, `acs/PatchedConicSolver.cs`, `acs/Orbit.cs`, `acs/TimeWarp.cs`,
  `acs/OrbitPhysicsManager.cs`, `acs/OrbitDriver.cs`, `acs/FloatingOrigin.cs`, `acs/Krakensbane.cs` (Almost-Stock
  1.12.5).
- Repo: files cited in §2; `docs/m2-results.md:58-73`; research 04 §21, 09 §2–4 and §3.8, 14 row 12, 22, 25 §1.2,
  26.
- Blueshift: https://github.com/Angel-125/Blueshift (commit 1dcad0c): `settings.cfg`,
  `Source/Blueshift/WarpTech/WBIWarpEngine.cs`, `Source/Blueshift/SettingsAndScenario/BlueshiftScenario.cs`,
  `ReleaseFolder/GameData/WildBlueIndustries/Blueshift/Parts/Engine/WarpTech/wbiS3WarpEngine.cfg`. Forum:
  https://forum.kerbalspaceprogram.com/topic/198274-min-ksp-1122-blueshift-kerbal-ftl/ (pages 4, 43).
- SDF: https://spacedock.info/mod/4585/SDF%20(Space%20Distance%20Fix) and
  https://github.com/AndrewKerbal/SDF-Scatterer-Distance-Fix (README only).
- Kcalbeloh: https://github.com/jcyuan06/Kcalbeloh-System and
  https://forum.kerbalspaceprogram.com/topic/203753-1125-kcalbeloh-system-planet-pack-v118-a-journey-to-a-black-hole-aug-31-2024/
- Galaxies Unbound:
  https://forum.kerbalspaceprogram.com/topic/198895-111x-1123-galaxies-unbound-a-stellar-odyssey-131143-27june-2023/
  (pages 9, 23, 61); scale discussion:
  https://forum.kerbalspaceprogram.com/topic/204716-distance-between-star-systems
- Kerbal Star Systems 2: https://github.com/StarCrusher96/Kerbal-Star-Systems-2
- Kopernicus (R-T-B): https://github.com/R-T-B/Kopernicus
- Kopernicus Interstellar Consortium:
  https://forum.kerbalspaceprogram.com/topic/177439-kopernicus-interstellar-consortium
