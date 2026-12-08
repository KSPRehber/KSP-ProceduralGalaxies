# P4 plan: travel between systems

> **Status (2026-12-04): draft for owner review.** Nothing built yet. Written from research 00 (§8 roadmap, §5–6),
> 02, 03, 09, 14 and 98, the M1, M2, P3 and P5 results, the current code on `p5-plan`, and a decompile of the
> Almost-Stock 1.12.5 `Assembly-CSharp.dll`. Owner requirement (2026-12-04): "make sure travel supports helpers for
> maneuvers, with support for warpdrives if possible".

P4 (00-SUMMARY §8, "Persistence and interstellar travel"): a vessel flies from one star system to another in game. The
home system (Kerbol) never changes. One generated system at a time is shown on the body pool. Vessels left in a
generated system that is not shown wait in the save.

**Exit** (roadmap, plus the checks in step 8):
- home → A → B → home with vessels left in each system, including a crewed lander;
- both trip modes (cruise and jump);
- quickload and revert around a trip, a save and reload taken mid-trip, and a career save;
- the maneuver helpers plan a departure and an arrival that the player can fly with stock nodes.

Decompile references (`Assembly-CSharp:Type.cs:line`) are to `ilspycmd -t <Type>` output of the Almost-Stock install's
1.12.5 `Assembly-CSharp.dll` (not in the repo). Anything not confirmed in code or in game is marked UNVERIFIED.

## What travel means in game

**Words used below.**
- **Loaded system:** the generated system the pool shows now (`GalaxyScenario.CurrentSystem`, `GalaxyScenario.cs:51`).
  It can change without travel: P5 step 7c loads systems from the galaxy map in the Tracking Station.
- **The vessel's system:** the system of the vessel's star (`ActiveStar.StarOf(vessel.mainBody)`): home when that is
  Kerbol, the loaded system when it is the ProxyStar (`PGSlot00`).
- **Traveller:** the vessel making the trip. Between leaving and arriving it exists only as data in the save (research
  09 §4 option B), never as a KSP vessel in interstellar space.

**The player's view of one trip.**
1. In flight, the player picks a destination star (already possible: P5 step 6, `Navigation.SetDestination`).
2. The Travel tab shows the estimate, the arrival orbit and a "Before you go" checklist. Maneuver helpers can plan the
   departure burn (step 6).
3. **Leaving.**
   - **Jump:** from any orbit the checklist allows (not landed, not in an atmosphere, warp at 1×, no maneuver nodes, no
     other loaded vessel nearby; `TravelGate.cs:175-196`).
   - **Cruise:** the vessel must leave its star first: beyond the exit radius `R_exit` and moving outward
     (`ExitDetector.cs:62-98`), or, if the owner agrees (decision O9), anywhere on an escape orbit from the star.
4. **The trip.** "Review trip" opens the confirm window, which lists what will happen. "Engage" runs one transaction:
   the game saves, KSP switches to the Tracking Station, the traveller is taken out of the flight state, vessels in the
   loaded system are parked if the destination needs another system, time advances, the destination system is
   materialized, the traveller is placed on its arrival hyperbola, and KSP returns to flight on it. It takes a few
   seconds (M1: 3.8 s for a full swap, `docs/m1-results.md` §4).
   - **Cruise** advances UT by distance / cruise speed (`TripPlanner.cs:145-149`): years to centuries.
   - **Jump** advances UT by a fixed `JumpDurationS` (placeholder one KSP day).
5. **Arrival.** The traveller appears at the entry radius `R_entry` from the destination star, on a hyperbola already
   aimed so its periapsis lies in the planet zone (`ArrivalAiming.cs:68-107`, `TripPlanner.cs:199-223`). It comes from
   the direction where the origin star appears in the destination's sky (P5 decision 2). From there it is normal KSP
   flight: patched conics, encounters, capture burns. Helpers can add the capture node (step 6).

**What the pool does per trip.** The traveller's origin and destination decide whether the pool must be re-skinned:

| From \ To | Home | The loaded system L | Another generated system G |
|---|---|---|---|
| Home | refused | no re-skin: insert the traveller | park L's vessels, re-skin to G, restore G's parked vessels, insert |
| L | no re-skin: insert at Kerbol; L stays loaded | refused (same system) | park L's vessels (not the traveller), re-skin to G, restore, insert |

Home vessels are never parked. A trip to home leaves L loaded, so L's vessels stay where they are (decision D2).

**Vessels left behind.** Parking already works and is verified: every unloaded vessel whose `ORBIT/REF` is a pool slot
is saved as a `VESSEL` node under `PARKED/SYSTEM` and taken out of the flight state (`VesselParking.cs:21-100`), with
its crew kept `Assigned` (`AwayCrew.cs`), and comes back when that system is loaded again (`VesselParking.cs:106-167`).
Landed vessels keep their ground through `SurfacePins` (looks phase B2).

## Where P4 starts

- **Core travel logic exists and is tested** (`src/ProceduralGalaxies.Core/Travel/`, 37 test methods under
  `tests/ProceduralGalaxies.Core.Tests/Travel/`):
  - `TravelSettings`: every travel knob, eight marked "TBD by owner" (`TravelSettings.cs:94-139`), and a check of the
    radii against the ProxyStar SOI (`:152-166`);
  - `TripPlanner`: distance, duration, arrival UT, the UT budget, and the aimed arrival in the destination's sky frame
    (`TripPlanner.cs:156-227`);
  - `ArrivalAiming`: the entry state on a hyperbola with chosen v∞, periapsis and incoming direction, plus the capture
    ΔV at periapsis (`ArrivalAiming.cs:68-107`);
  - `ExitDetector`: has the vessel left, and when will it (`ExitDetector.cs:62-98`);
  - `TravelGate`: the "Before you go" rows, blocking reasons, button captions (`TravelGate.cs:140-228`);
  - `Traveller`: the data-only trip record with phases and a bit-exact ConfigNode form (`Traveller.cs:15-146`);
  - `TravelFormat`: KSP dates, durations and distances (ui-design §11).
- **The plugin can already:**
  - load a generated system in the Tracking Station, parking and restoring vessels (`Swap/SystemLoader.cs:73-92`);
  - run the M1 swap transaction: flight → save → Tracking Station → park → re-skin → restore → save →
    `FlightDriver.StartAndFocusVessel`, with a `SWAP` journal and revert blocked afterwards
    (`Swap/SwapTransaction.cs:134-289`, 354-369). Verified 25 times in a row (`docs/m1-results.md` §4);
  - keep a travel destination in the save (`Navigation.cs:59-69`, `GalaxyScenario.cs:58`, 199-202);
  - show the destination and its distance in the Travel tab (`UI/Panels/TravelPanel.cs`);
  - light, heat and power a vessel from whichever star it orbits (M2, `Stars/ActiveStar.cs`);
  - draw the sky of home and of the loaded system, picked by the active vessel's star
    (`Rendering/SkyRenderer.cs:107-108`, 441-445).
- **Physics fixes in place:** precise floating origin (focus vessel 0–5 m from the origin after flight start at
  1e13 m), far-collider guard, post-swap frame safety (`Physics/FrameSafety.cs`), stored-quad re-seat for landed
  vessels (`StockFixes/StoredQuadResync.cs`), the `PostOrbitSet` origin fix (M1 bug 5).
- **Not built:** the trip itself, the time skip, the traveller in the save, the arrival orbit in KSP, the Travel tab's
  planning and confirm UI, maneuver helpers, career rules for foreign systems, CommNet in foreign systems.

## What the research and the earlier phases found

- **Swap path (research 09 §6, 00-SUMMARY C5).** Save, scene change, re-skin, re-insert, `StartAndFocusVessel`. Never
  re-skin in flight: PQS re-skin in FLIGHT is UNVERIFIED, and the in-flight variant needs Krakensbane, floating-origin
  and rails handling that the scene path avoids. In the Tracking Station every vessel is a ProtoVessel, which is what
  parking works on (`SystemLoader.cs:19-22`).
- **Interstellar hyperbolas are unusable in stock `Orbit`** (cheat sheet #13): the traveller must be data-only and
  re-inserted inside the destination's SOI on a pre-aimed hyperbola, re-epoched at arrival.
- **UT budget** (cheat sheet #21): keep UT ≤ about 1e12 s. Already enforced (`TripPlanner.cs:183-188`).
- **Distances.** ProxyStar at 1e13 m, SOI min(4e12, 0.4·D) (`Pool/PoolLayout.cs:67-77`, M2 sweep). `R_exit` 1e12 m and
  `R_entry` 5e11 m both fit (`TravelSettings.Validate`).
- **Body identity.** Saves store `REF` as an index; science, progress, contracts and crew logs use the slot name
  (`PGSlotNN`) (research 03 §2.3–2.7, 14 §4). Home contracts no longer pick pool bodies (M2 home guards).
- **Atmospheric deletion** (cheat sheet #27): packed vessels in air above about 1 kPa away from the active vessel are
  deleted. Arrival periapsis is around the star, not a planet, so the arrival itself is safe.
- **Stock code read for this plan:**
  - `Planetarium.SetUniversalTime(t)` only sets `fetch.time`, and does nothing when there is no `Planetarium.fetch`
    (`Assembly-CSharp:Planetarium.cs:542-560`). What follows from a large jump is UNVERIFIED (probe P0.2).
  - Alarms trigger once `TimeToAlarm <= 0` (`Assembly-CSharp:AlarmClockScenario.cs:524-562`), so a time skip fires
    every alarm in the skipped window. `AddAlarm`/`DeleteAlarm` are public statics (`:870`, `:958-963`).
  - Contracts expose `DateDeadline` and `DateExpire` (`Assembly-CSharp:Contracts.Contract.cs:202-206`).
  - A saved orbit is `SMA ECC INC LPE LAN MNA EPH REF`, loaded through
    `new Orbit(inc, e, sma, LAN, argPe, mEp, epoch, Bodies[REF])` (`Assembly-CSharp:OrbitSnapshot.cs:352-364`): angles
    in degrees, the mean anomaly in radians, as `BodyReskinner` already writes body orbits (`Pool/BodyReskinner.cs:566-567`).
  - Maneuver nodes: `PatchedConicSolver.AddManeuverNode(UT)` (fires `onManeuverAdded`), `RemoveManeuverNode`,
    `UpdateFlightPlan` (`Assembly-CSharp:PatchedConicSolver.cs:448`, 907-1002). A node's `DeltaV` is applied in the
    frame `LookRotation(velocity, cross(-position, velocity))` of its patch (`:859-866`), so z is prograde; the signs of
    x (radial) and y (normal) are UNVERIFIED (probe P0.3). Nodes are saved in `VESSEL/FLIGHTPLAN/MANEUVER { UT dV }`
    (`Assembly-CSharp:ProtoVessel.cs:2297`, `PatchedConicSolver.cs:1026-1056`, `ManeuverNode.cs:242-281`).
  - `TimeWarp.fetch.WarpTo(UT)` and `CancelAutoWarp` exist (`Assembly-CSharp:TimeWarp.cs:2128`, 2154).
- **Travel times with the placeholders** (Kerbol-mass star, periapsis at Kerbin's orbit radius; computed for this plan):

  | | `R_entry` 1e11 m | 2e11 m | 5e11 m (placeholder) |
  |---|---|---|---|
  | Coast from entry to periapsis, v∞ 2 km/s | 1.7 KSP y (2.6 min at 100 000×) | 4.2 y (6.5 min) | 14.2 y (22 min) |
  | Same, v∞ 5 km/s (placeholder) | 1.3 y (2.1 min) | 3.1 y (4.7 min) | 8.9 y (13.6 min) |
  | Capture into a circular star orbit at periapsis | 4.0 km/s (2 km/s v∞), 4.8 km/s (5 km/s v∞) | same | same |

  - Leaving: from Kerbin's orbit, escaping Kerbol takes about 3.85 km/s beyond Kerbin's orbital speed. Coasting out to
    `R_exit` 1e12 m then takes 19–43 KSP years (29–66 min of real time at 100 000×) for v∞ 5–1 km/s; to 1e11 m about
    1.3–1.7 years (2–3 min).
  - Cruise at 0.15 c: 22.9 KSP years per light-year; the 3.754 ly example is 85.8 years. The 1e12 s UT limit holds
    about 4 750 ly of cruising in one save.

## Problems in the current code

Found while reading for this plan. None of them breaks P5; each matters for travel.

1. **"The system you are in" means the loaded system, not the vessel's.**
   - `Navigation.CannotTarget` takes `sc.CurrentSystem ?? home` as the player's system (`Navigation.cs:53`). With a
     vessel at Kerbin and system L loaded from the map, L cannot be chosen as a destination ("You are already in that
     system"), and Kerbol can.
   - The Travel tab and the navigator measure distances from the loaded system (`TravelPanel.cs:34-36`,
     `UI/GalaxyContext.cs:178-179`, 191-200). The galaxy map's route line starts there too
     (`GalaxyMap/GalaxyMapMode.cs:563-574`).
   - The sky already uses the vessel's star (`SkyRenderer.cs:441-445`), so the sky and the UI can disagree today.
   - Fix in step 1/5: travel uses the vessel's system; browsing keeps "loaded system" where that is what it means.
2. **Away crew only counts parked vessels.** `AwayCrew.Names` reads `sc.Parked.AllVessels` (`AwayCrew.cs:39-58`). A
   traveller stored outside `PARKED` would have its crew marked Missing and respawned by stock's
   `ValidateAssignments`, the M1 bug again (`docs/m1-results.md` open problem 1). Step 4 adds the traveller's vessel.
3. **An interrupted swap is only logged.** On the next scene, a leftover `SWAP` journal is reported and cleared
   (`SwapTransaction.cs:329-334`); parked vessels then need the debug window. A trip interrupted after its commit point
   must be resumable instead (step 4).
4. **A failed re-skin hides every slot.** `SkinApplier.ApplyAll` parks all slots on any failure (`SkinApplier.cs:137-145`).
   Safe for saves, but a traveller bound for that system would have no body to arrive at. Step 4 keeps the traveller
   between systems in that case.
5. **Arrival may land inside a planet's SOI.** `TripPlanner` checks the entry radius against the star's SOI and warns
   when it is inside the outermost planet's orbit (`TripPlanner.cs:191-197`), but nothing checks the entry point against
   planets' positions at arrival. With `R_entry` 2e11–5e11 m and giant SOIs of a few Gm the chance is small, not zero.
   Step 1 adds a clearance check and re-aims.
6. **The traveller's orientation and targets.** The saved `rot` is surface-relative and is wrong after a change of body
   (KSPCF #166, research 02 Q4). Its `TARGET` and `FLIGHTPLAN` refer to the old system. Step 2 clears or resets them.
7. **Parking an unloaded Vessel without `Die()`** is still marked M1-VERIFY (`VesselParking.cs:62-67`). In the Tracking
   Station it has worked for every P5 load; travel uses the same path.
8. **Suborbital vessels are parked as they are** (`VesselParking.cs:92-93` takes any REF in the pool). One restored
   later continues its fall. Not new, but trips make it more common. Step 7 warns in the confirm window.

## Decisions

These are proposals. D1–D3 and O9 need the owner's agreement before step 1; the others before the step that uses them.

1. **D1. One path for every trip: through the Tracking Station.** Flight → save → Tracking Station → transaction → save
   → `StartAndFocusVessel`, the M1 sequence. No in-flight swap and no in-flight teleport in P4, even for trips that do
   not re-skin. The traveller arrives packed, and flight starts with the precise floating origin and `FrameSafety`.
   Cost: about 3–4 s per trip.
2. **D2. Trip kinds as in the table above.** Home is never parked; a trip home keeps the loaded system; the same system
   is refused.
3. **D3. Origin = the vessel's system.** The planner, gate, Travel tab, destination rules and route line use the
   active vessel's star. In the Space Center and the Tracking Station, the Travel tab is read-only (ui-design §8).
4. **D4. One traveller at a time,** stored in `GalaxyScenario` as a `TRAVELLER` node: the Core `Traveller` values
   (`Traveller.cs:129-146`) plus the vessel's `VESSEL` node.
5. **D5. The arrival orbit is written as orbital elements,** not state vectors. Core turns `ArrivalPlan.Elements` into
   `SMA ECC INC LPE LAN MNA EPH` in KSP's units (hyperbola: negative SMA, hyperbolic mean anomaly), with `REF` = the
   destination star's index (0 for Kerbol, `PGSlot00`'s otherwise) and our `PG_BODY` stamp. This uses the convention
   `BodyReskinner` writes for bodies, which P5 checked against KSP's orbit frame for 34 bodies (p5-plan step 6,
   "Orbit convention"). No `.xzy` swizzle is involved.
6. **D6. Order inside the Tracking Station:** take out the traveller → save (commit) → park (if re-skinning) → advance
   UT → re-skin → restore → insert the traveller → save → flight. Advancing UT before the re-skin puts bodies at their
   arrival positions; parked vessels propagate from their own epoch when restored.
7. **D7. Commit point and abort.** Cancel is possible until the commit save. After it there is no abort: if a later step
   fails, the traveller stays between systems and the Travel tab offers "Finish the trip". A full copy of the save is
   written as `pg-before-trip` before leaving flight, so the player can go back by loading it.
8. **D8. Revert is blocked after a trip** (the existing `RevertBlocked` flag, `SwapTransaction.cs:275`, 344-369).
   Quickloading a quicksave made before the trip brings back the pre-trip state; M1 verified F9 across a pool change.
9. **D9. Its own transaction class.** `Swap/TravelTransaction` beside the M1 `SwapTransaction`, sharing the save,
   flight-entry and revert helpers moved out of it. The debug swap keeps working for regression tests.
10. **D10. Maneuver helpers use stock maneuver nodes only,** created by explicit buttons, never on their own unless a
    setting says so. Core computes the burns (step 6).
11. **D11. Warp drives are a soft integration** by reflection, after the core flow works (step 9). No hard dependency,
    no copied code.

## Owner answers (2026-12-04)
- **D1: "Try in-flight too".** Keep the Tracking Station path as the baseline, and research travel while flying
  (re-skinning the pool and moving the traveller without leaving flight) before step 2 settles the transaction.
  Research 25 covers it; step 0 gains in-flight probes.
- **D2, D3: origin = the vessel's system** (recommended), with the trip-kind table as proposed.
- **O9: a cruise may begin on any escape orbit from the star** (recommended); the coast out to `R_exit` is added to
  the trip time.
- O1–O8 keep their placeholders until step 5; O10–O19 keep the plan's defaults until the step that needs them.

## Owner answers on research 25 (2026-12-04)
- **In-flight trips that change the loaded system:** the quick reload first (one flight-scene reload on the vessel,
  about 3–4.5 s); the seamless swap later, "when everything is smooth".
- **Loading a system from the galaxy map in flight** while the vessel is in Kerbol's system: yes.
- **Time skip side effects** (alarms fire, contracts past their deadline fail, converters catch up): accepted, with
  a warning in the confirm window.
- **Gate row: the traveller must be above its body's rotating-frame altitude** to start a trip: yes for now; having
  the mod handle low starts itself may come later.

## Owner decisions needed before step 1

**Before step 1** (they change Core and its tests):
- **D2, D3:** the trip-kind table and "origin = the vessel's system".
- **D1:** every trip goes through the Tracking Station (no in-flight travel in P4).
- **O9, the cruise exit rule** (below).

**Before step 5** (the UI shows them) **and step 8** (exit tests). Until then the placeholders stay. The code marks eight
values "TBD by owner" (O1–O8). The exit and entry radii are not marked but are gameplay values too, so they are listed
as O9 and O10.

**Owner, 2026-12-07: "go with the defaults".** Every recommendation below is now the code's default
(`TravelSettings`): O8's trip limit went from 1e11 s to 1e10 s and O10's entry radius from 5e11 m to 2e11 m; the others
already matched. The owner may tune them later. With them, a cruise reaches at most about 47.5 ly before the trip limit
refuses it.

| # | Value | Placeholder | Recommendation |
|---|---|---|---|
| O1 | `CruiseSpeedFractionOfC` | 0.15 c (`TravelSettings.cs:94`) | Keep 0.15 c, as a new-game setting beside star density. 22.9 KSP years per ly. |
| O2 | `JumpDurationS` | 1 KSP day (`:100`) | Keep. The jump's cost should come from O3 or O4, not from time. |
| O3 | `JumpMaxRangeLy` | unlimited (`:103`) | Unlimited in v1. A limit (say 25 ly) turns long trips into a chain of jumps through stars on the way, which the design already allows; it is a pacing choice. |
| O4 | `DepartureDeltaVCostMps` | 0 (`:106`) | 0 in v1. A non-zero cost needs a rule for how it is paid (drain propellant? require stage ΔV?), which P4 does not define. The cruise already costs the real escape burn. |
| O5 | `ArrivalDeltaVCostMps` | 0 (`:109`) | 0. The real capture burn is already physics (`CaptureDeltaVMps`). |
| O6 | `ArrivalExcessSpeedMps` (v∞) | 5 km/s (`:114`) | 5 km/s. Capture is dominated by the fall from `R_entry`, not by v∞ (4.0 km/s at 2 km/s against 4.8 at 5), and a higher v∞ shortens the coast. |
| O7 | `InterstellarDistanceScale` | 1 (`:120`) | 1. Distances stay real; O1 sets the pace. |
| O8 | `MaxTripDurationS` | 1e11 s, about 10 900 KSP years (`:139`) | 1e10 s (about 1 090 years), so one trip can use at most 1 % of the UT budget. |
| O9 | Cruise exit rule; `ExitRadiusM` | 1e12 m, outbound (`TravelSettings.cs:48`, `TravelGate.cs:198-212`) | Allow the cruise on any escape orbit from the star, and add the analytic coast to `R_exit` (`ExitDetector` `TimeToExitS`) to the trip time. Keep "beyond `R_exit`" as the other way. Otherwise every cruise from Kerbin needs 30–66 min of real-time warp. |
| O10 | `EntryRadiusM` | 5e11 m (`:49`) | 2e11 m: coast to periapsis about 3 years (5 min at 100 000×) instead of 9. Needs the clearance check (problem 5). |

**Before step 7** (career):

**Owner, 2026-12-07:** "science is universal for now, commnet is regular. Players can send a crewed station along to
relay itself for probe control." So O11: no per-body science keying (subjects stay keyed by the slot's body name);
O15: stock CommNet, no relay at foreign stars (control there comes from crew or a probe control point the player brings).
O12, after an explanation (each slot's World Firsts would otherwise pay once across all systems): "per system", so the
`Progress/<PGSlotNN>` records travel with their system (step 7, after probe P0.6 confirms stock's handling). O13 and O14
keep their recommendations (shared crew XP in v1; home-only contracts with the time-skip warning). Consequence of O11 as
answered: science subjects are named after the slot, so results already taken on one slot's planet are worth little on
the same slot's planet in another system.

| # | Question | Recommendation |
|---|---|---|
| O11 | Science per generated body (00-SUMMARY C3b): the opt-in `GetExperimentSubject` patch that keys subjects by VBID | A new-game setting, off by default (it breaks mods that parse subject IDs against `body.name`, Kerbalism among them). Changing it mid-save would orphan subjects. |
| O12 | Progress per system: park `Progress/<PGSlotNN>` nodes with each system (research 03 §5) | Yes, if probe P0.6 shows stock keeps or rebuilds the nodes as expected. Otherwise accept "first visit to any system pays once" for v1. |
| O13 | Crew XP keyed by slot name (`FLIGHT_LOG`, research 03 §2.7) | Accept shared XP in v1. Tie it to O11 later. |
| O14 | Contracts | Keep home-only generation (M2 guards). Contracts whose deadline falls inside a time skip fail: warn in the confirm window, do not block. |
| O15 | CommNet in foreign systems (R14): the DSN cannot reach 1e13 m | A setting, default "the star relays": a home node on the loaded ProxyStar with DSN-like power, so probes stay controllable. Option "no link" for hard play. Implementation UNVERIFIED (step 7). |
| O16 | A visible fast-forward during the trip (ui-design §6.5 progress bar) | No: the skip is instant; the Tracking Station overlay shows the transaction's steps. |
| O17 | Capture node added on arrival by default | Yes, with a setting to turn it off. |
| O18 | Does the departure direction matter (must the vessel leave toward the target star)? | No. The helper aims toward the star for the look of it; only the escape counts. |
| O19 | Warp drives: which mod first, and how warp counts against O1–O8 | See step 9. O19d decided 2026-12-08: crossing the gap by flying is allowed. |

## What the save holds

Everything stays in the one `GalaxyScenario` node (stock keeps it even without the mod). Per-system data is keyed by
the star's VBID (`VbidStamping.SystemOf`, `VbidStamping.cs:405`). New in P4 marked **new**:

```
SCENARIO { name = GalaxyScenario
  seed, densityPerMille, generatorVersion, poolVersion          (existing)
  EDIT { id name favorite }                                     (existing: renames, favourites)
  currentSystem                                                 (existing: the loaded system)
  SLOTMAP { SLOT { index name vbid } }                          (existing)
  MATERIALIZED { ... }                                          (existing: exact values of the loaded system)
  PARKED {
    SYSTEM { id = <star VBID>  surfaceVersion
      VESSEL { ... ORBIT { PG_BODY PG_SLOT, no REF } PG_PARKED_UT }   (existing)
      PROGRESS { <PGSlotNN> { ... } }                           (new, only with O12)
    }
  }
  TRAVELLER {                                                   (new, at most one)
    version vesselPid vesselName origin destination mode phase kind loadedAtDeparture
    departureUT arrivalUT distanceLy entryPosition entryVelocity step
    VESSEL { ... }                                              (the traveller while between systems)
  }
  SWAP { step mode traveller ut }                               (existing, M1 debug swap only)
  revertBlocked, destination                                    (existing)
}
```
- Doubles in `TRAVELLER` are bit patterns, as `Traveller.ToValues` writes them (`Traveller.cs:129-146`).
- New-game settings (O1, O11, O15, the capture node) go in `GalaxyGameParameters`, which stock stores in the save's
  parameters, beside star density.
- Vessel nodes keep the existing stamps: `PG_BODY` and `PG_SLOT` in `ORBIT` (`VbidStamping.cs:11-22`).

## Physics at the moment of the swap

Because every trip goes through the Tracking Station (D1), no vessel is moved while physics runs. What is left:

| Risk | When | Handling | Status |
|---|---|---|---|
| Krakensbane frame velocity (cheat sheet #5) | first frames of the arrival flight | `FrameSafety.AfterSwap` resets the velocity frame; the orbit is written while the vessel is a ProtoVessel, never as a world velocity | the same path as the M1 swap, 25 runs clean |
| Floating origin 1e13 m from Kerbol (#3) | flight start on the traveller | `PreciseFloatingOrigin`: focus vessel 0–5 m from the origin (M1); fine up to 1e14 m (M2 sweep) | verified |
| On rails vs off rails | leaving flight | the gate requires warp 1×; `GamePersistence.SaveGame` stores the loaded traveller as stock does; in the Tracking Station every vessel is a ProtoVessel | verified (M1) |
| Rotating frame (#6, #7) | a traveller low over an airless body (not "in atmosphere", but below `inverseRotThresholdAltitude`) | no in-flight teleport, so only the stored `rot` is wrong (KSPCF #166): reset it (probe P0.4). `SkinApplier.Apply` clears stale `inverseRotation` (`SkinApplier.cs:87-88`) | partly UNVERIFIED |
| SOI change of the traveller | arrival | `REF` changes while it is a ProtoVessel; `onVesselSOIChanged` fired from == to after flight start (accepted by stock, M1). ProxyStar SOI is explicit (`PoolLayout.cs:77`) | verified for the swap; new for a change of star |
| Degenerate hyperbolas (#13) | arrival | the traveller is data-only in between; arrival e = 1 + q·v∞²/μ is about 1.3 at a Kerbol-mass star and about 20 at a 0.015 Msun brown dwarf without planets (placeholders); probe P0.1 tests e up to 30 | UNVERIFIED above e ≈ 1.3 |
| Near-zero speed orbits (#14) | arrival | v∞ ≥ 50 m/s (`TravelSettings.cs:37-38`) | in Core |
| Warping through SOIs on the coast (#15, #12) | after arrival, at 100 000× | stock warp limits; recommend KSPCF (TimeWarpBodyCollision, the BSP SOI solver). Almost-Stock has no KSPCF (M1 setup) | stock risk, documented |
| Scene-load kraken (#19) | arrival flight | `FrameSafety`: unpack hold 120 frames, dt clamped for 50 frames | verified (M1) |
| Far colliders (#2) | re-skin | `FarColliderGuard.Batch` in `SkinApplier.Apply` (`SkinApplier.cs:93`) | verified (P3) |
| Landed vessels restored on generated ground (#28) | restoring parked landers | `SurfacePins` and `StoredQuadResync` | verified (P3 step 7, looks B2) |
| UT precision (#21) | long cruises | UT ≤ 1e12 s and `MaxTripDurationS` (`TripPlanner.cs:183-188`) | in Core |
| Atmospheric deletion (#27) | parked flying vessels | warn in the confirm window (problem 8); arrival periapsis is around the star | warning only |

## Steps
Each step ends with a commit and its own checks. Core work is tested with `dotnet test`; in-game work uses the
Almost-Stock instance and the KSP Agent Bridge, as in M1–P5, on copies of `pgtest` (never the owner's playtest saves).
Steps 1–4 need no UI beyond dev routes; the Travel tab comes in step 5.

### Step 0: probes
Dev routes in a new `Dev/TravelProbe.cs` (its own `Dispatch`, chained from `AgentBridgeHost.AgentBridgeDispatch` like
`RingProbe`), driven by `tools/ingame/p4step0.py`. Each probe says what it decides.
1. **Hyperbolic ORBIT node (decides D5).** In the Tracking Station, rewrite a test vessel's `ORBIT` to a hyperbola from
   Core elements (negative SMA, hyperbolic MNA), once with `REF` 0 (Kerbol) and once with `PGSlot00`. Load it, then
   compare `orbit.getRelativePositionAtUT`/`getOrbitalVelocityAtUT` with Core's `KeplerElements.StateAt` at five UTs.
   Pass: relative error below 1e-9 after the known frame mapping (`Planetarium.Zup`, p5-plan step 6). Also e ≈ 1.01 and
   e ≈ 3.
2. **The time skip (decides D6).** In the Tracking Station, `Planetarium.SetUniversalTime` by +1 day, +100 years and
   +1e10 s. Record: the clock, vessel positions, `flightState.universalTime` in the next save, exceptions, alarms and
   contracts (with a career copy), asteroid and comet spawns (`ScenarioDiscoverableObjects`, Sentinel), and whether
   anything misbehaves near 1e11–1e12 s. Fallback if the Tracking Station ignores it: set the save's
   `FLIGHTSTATE/UT` before `StartAndFocusVessel` (UNVERIFIED either way).
3. **Maneuver node frame (decides step 6).** On a known orbit, add nodes with `DeltaV` (1,0,0), (0,1,0), (0,0,1) m/s
   and compare the change in the next patch's velocity with radial-out, orbit-normal and prograde. Also write a
   `FLIGHTPLAN/MANEUVER { UT dV }` into a VESSEL node in the Tracking Station and check the node is there in flight.
4. **Moving a ProtoVessel between stars (decides step 2's node edits).** Kerbol ↔ `PGSlot00` in the Tracking Station,
   with `sit` ORBITING and ESCAPING, with the old `rot`, then with `rot` reset. Does stock correct the situation on
   load? Is the vessel's orientation sane? Any exception from a stale `TARGET`?
5. **Away crew outside PARKED (confirms problem 2).** Keep a crewed VESSEL node in a test node of the scenario, outside
   `PARKED`, and save: expected Missing, then respawn, as M1 saw.
6. **Progress and XP for absent bodies (decides O12, O13).** With a career copy: a `Progress/PGSlot03` node while the
   slot is hidden and while it shows another body; crew `FLIGHT_LOG` entries for `PGSlot03`; what stock keeps, drops or
   counts (research 03 §8 questions 2–3).
7. **Arrival geometry.** A vessel placed at 2e11 and 5e11 m from Kerbol and from `PGSlot00` on an inbound hyperbola: map
   view, patched-conic patches (`maxTotalPatches` 150, `Assembly-CSharp:PatchedConicSolver.cs:14`), encounters,
   available warp rates.
8. **Cost.** Tracking Station load, transaction, flight load, for a 30-slot system (M1: 3.8 s for A→B→A with two slots).

**Done when** this step's "Done" lists each result, and D5 and D6 are confirmed or changed.

**Probe kit (built 2026-12-04, branch `p4-step0`; not run yet).** Covers P0.1–P0.8 above and research 25's P0.9–P0.16.
- **Code:** `src/ProceduralGalaxies/Dev/TravelProbe.cs` (agent-bridge build only, `PG_AGENT_BRIDGE`), chained last in
  `AgentBridgeHost.AgentBridgeDispatch`; `tools/ingame/p4step0.py`. Every route logs, refuses in the wrong scene, and says
  "busy" while a reload or a split apply runs (`POST /travel/probe/reset` clears a stuck flag).
- **Routes** (`/kab/ext/pg/travel/probe/...`):
  - `GET state`: vessels (loaded, packed, REF, situation, distance from where the orbit puts them), the active vessel (star,
    origin distance, attitude, patches, warp limits, Core `ExitDetector` status), dominant body, reverse chain,
    `overrideOrbit`, unpack hold and countdown, Krakensbane `FrameVel`, origin and terrain-shader offsets, per slot PQS state
    and CommNet occluder radius against the expected one, Scatterer.
  - `GET world` (clock, saved clock, alarms, contracts, space objects); `GET roster` (status, respawn time, logs, XP with and
    without `PGSlot` entries); `GET last` (last teleport, re-skin, trip, arrival, the unpack watch, recent events);
    `GET nodes`.
  - `POST pack {hold}`; `POST skip {dt|ut, force}` and `GET skip-check` (each vessel against its pre-skip orbit);
    `POST alarms {offsets}`; `POST contracts {accept}`.
  - `POST rewrite {pid, orbit: arrival|keep, sit, rot: keep|reset|write, target, maneuver}`: Tracking Station; rewrites the
    VESSEL node with Core's `KspOrbitValues`/`ArrivalOrbit` (D5), stamps `PG_BODY`, reloads the vessel; P0.1, P0.3, P0.4.
  - `POST orbit-check {pid}`: KSP's orbit against Core's `KeplerElements.StateAt` at five times (frame mapping
    `Planetarium.Zup.LocalToWorld`, as P5 step 6).
  - `POST node {axes|dv, dtS}`: stock nodes with unit ΔV against radial, normal, prograde (P0.3).
  - `POST teleport {to: proxy|kerbol, shape: arrival|circular, ...}`: `SetShipOrbit` + `FrameSafety.AfterSwap` (P0.7, P0.11).
  - `POST prepare {star}`, `POST reskin-inflight {star, split, pqsReset, commnetReset, failAt}`: P0.9, P0.10, P0.16.
  - `POST reload {to, dt, rot}` (variant C, P0.13) and `POST switch {pid}` (stock's switch, the baseline).
  - `POST trip {star|kerbol, mode: scene|reload, dt, split, failAt, recover}`: gate, backup save `pg-before-trip`, hop out of
    L, re-skin, insertion, commit; failures reload the backup (P0.8, P0.14, P0.15).
  - `POST quicksave {name}`, `POST f9 {name}`: stock's F5 and F9 in flight (P0.15).
  - `POST stash|unstash {pid}` (P0.5), `POST progress {body, action, part}`, `POST crew-log {kerbal, type, target}` (P0.6),
    `POST rename {name}`.
  - Arrival parameters: `to`, `aim` (planner = `TripPlanner` with the real destination bodies, or direct =
    `ArrivalAiming.Aim`), `rEntry`, `vInf`, `periapsisM`, `ecc` (direct, sets v∞), `dir`.
- **Set-up:** build with `PGAgentBridge=true` while KSP is closed; copy `saves/pgrings` to `saves/pgtravel` in Almost-Stock.
  The script only loads `pgtravel` and `pgtravelcareer` (which `careersetup` creates) and refuses while `pgtest` or `pgrings`
  is loaded. Results: `PG_TEST_OUT/p4step0.json`, `shots/`; lines `PASS`, `FAIL`, `RECORD` (for a person to judge).
- **Run:** `python3 tools/ingame/p4step0.py <probe> ...`. Order, safest first; (R) = start from a fresh KSP:
  1. `setupL`, `p03`, `p01`, `p04`: stock node API, Tracking Station node edits.
  2. `p07`, `p011`: in-flight `SetShipOrbit`; `p011` goes to e = 20.
  3. `p05`, `p012`, `p012raw`, `p013`: roster, in-flight skip (discarded afterwards), soft reload.
  4. `p02`: Tracking Station skip up to UT 9.9e11 (discarded afterwards); restart KSP after it.
  5. (R) `p09` (memory over 20 re-skins), then `p010`, `p016`, `p014`.
  6. (R) `p08` (timings), then `p015` (injected failures, F9).
  7. `careersetup`, `p02c`, `p06`, `p09c` (career; `p09c` needs a launchable craft there).
  8. `p015quit --allow-restart` (closes and relaunches KSP); `p016looks` with `KAB_KSP_DIR` on Looks-Scatterer and
     Looks-EVE, each with its own `pgtravel`.
- **Found while building (decompile, not run):** a ProtoVessel built from a VESSEL node while the live vessel exists gets a
  new persistentId (`FlightGlobals.CheckVesselpersistentId`), so variant C must edit the traveller's ProtoVessel object, not
  rebuild it (the probe does). The bridge's save writes start scene SPACECENTER, so stock F9 of it goes to the Space Center;
  `/travel/probe/quicksave` sets FLIGHT as stock's F5 does.

**Step 0 results (2026-12-04, Almost-Stock, save `pgtravel`; first runs, then reruns after the probe fixes):**
- **P0.1 passes.** A hyperbolic ORBIT written from Core's `KspOrbitValues` (e 1.01, 1.3, 3, the planner's case),
  around Kerbol and around `PGSlot00`, reads back with position and velocity errors near 1e-14 in the Tracking Station
  and after a flight load; `PG_BODY` stamps and persistentIds survive.
- **P0.3 passes** on a circular orbit: a stock node's ΔV (x, y, z) is (radial-out, orbit normal, prograde) to 1e-12 m/s;
  stock `GetBurnVector` agrees to 1e-6°; a `FLIGHTPLAN/MANEUVER` written in the Tracking Station is there in flight.
  (The first run's radial orbit was a probe bug: the teleport route packed a vessel still on the runway before
  `SetShipOrbit`, which left its orbit driver idle, so every tick rebuilt a radial orbit and stock threw "dT is NaN" and
  NullReferenceExceptions. For step 2: never pack a landed traveller before `SetShipOrbit`, and guard
  `ExitDetector.Evaluate` against NaN states.)
- **P0.4 passes.** A ProtoVessel moved between Kerbol and `PGSlot00` (sit, old/reset/written rot, stale targets) flies
  in every variant with no exceptions; KSP corrects `sit` to ESCAPING in flight itself.
- **P0.5 confirms problem 2:** a crewed vessel kept outside PARKED has its crew marked Missing at the next save
  (respawn time set); putting it back makes them Assigned. The traveller must be covered by `AwayCrew`.
- **P0.7 passes:** arrivals at 2e11 and 5e11 m are placed exactly and show the encounter with `PGSlot00`.
- **P0.9 passes:** with the traveller at Kerbin, the pool re-skins in flight in one frame or one slot per frame, and
  back, in 108–801 ms; the traveller's orbit is unchanged (packed, same body); L's 8 vessels are all parked, and an F5
  plus a main-menu reload brings back L with all 8. **Memory:** Unity's native memory grows 0.01 MB per trip, but
  Mono's heap after a full GC grew 6.2 MB per trip over 20 trips; the first verdict read only Unity's number. The probe
  now runs 40 trips and judges the second 20: 5.2 MB per trip, then 1.2 (fails its 0.5 MB budget). Tracking Station
  swaps did the same. Cause (found 2026-12-05): a stock CommNet bug that keeps every parked vessel alive; fixed in
  `StockFixes/CommNetVesselLeak.cs` (`docs/looks-plan.md`, "Mono heap size"). Rerun p09 to confirm.
- **P0.10: `ResetAndWait` is required.** With `PQS.ResetAndWait` on the shown slots after the apply, a rover put down
  on a planet of G right after sat still (ground ray spread 2e-5 m over 50 s), with no PQS restart and no exceptions.
  Without it the sphere has no quads: the rover falls through and is destroyed ("crashed into PG 420.0.0-2 b"). That
  was the rover the owner saw explode. Step 2 always resets.
- **P0.11: the teleport is exact** (orbit to 1e-13, one SOI event, the star switch in the same frame, Krakensbane
  frame velocity 0, unpack after 4.5 s, 26 of 26 parts, e 1.01 to 20 and the reverse leg). Right after `SetShipOrbit`
  the vessel is 89–272 km from the floating origin. **`orbitDriver.updateFromParameters()` puts it back on the origin
  in the same frame** (3e-7 m): step 2 calls it. `FloatingOrigin.SetOffset` moved the origin but left the orbit state
  207 km off; the "precise" variant changed nothing. While packed, the transform drifts up to about 500 m from the
  orbit state between ticks, as stock does for any packed vessel, so the criterion is now "on the origin at the
  unpack", not 20 m on every tick.
- **P0.12: a skip in flight is exact when everything is packed:** 1 day, 100 years and 1e10 s, worst drift 5 cm at
  1e10 s against a 5.8 km budget from UT precision. **Vessels left unpacked are not propagated:** P0.12raw's test
  vessel came out 251 km off after a 1-day skip. Step 3 packs every loaded vessel before the skip. One EVA kerbal
  loaded before the skips did not unpack cleanly after them (record; check in step 3).
- **P0.13 passes from orbit:** the soft reload (`FlightDriver.StartAndFocusVessel` on the edited ProtoVessel) keeps pid
  and persistentId, the orbit (1e-13), the clock (0.04 s) and the attitude. Control comes back after 7.1–7.3 s;
  stock's vessel switch on the same machine takes 6.6 s. So the quick reload costs about stock's switch plus 0.5 s,
  not the 3–4.5 s research 25 estimated. The first run's refusal ("Cannot save while flying in atmosphere") is the
  altitude gate's case.
- **P0.14 passes:** L → G with the hop: SOI events PGSlot01 → Sun, then Sun → PGSlot00; L fully parked except the
  traveller; arrival orbit exact (2e-15); no exceptions. The gate refuses while another vessel is loaded within
  2.5 km ("1 other vessel is loaded within 2.5 km. Move away or dock first.").
- **The exception flood** of the first runs came from the pre-packing bug above. After the fix, every rerun (p03,
  p09, p010, p011, p012, p013, p014, p07) logged no exceptions.
- **Map view after a crash in another system** (owner's video, 22:05; reproduced): when the only vessel is destroyed
  in G, map view of Kerbin shows its satellites jumping about and the CommNet links between them changing every frame.
  It was not seen with a live vessel in G or near home. It only affects what is drawn: orbits are kept in doubles
  (P0.12). Likely cause: 32-bit positions about 1e13 m (the proxy distance) from the floating origin. Not fixed. Step
  7 (O15) decides links between systems anyway; hiding the other system's links belongs there.
- **P0.2 passes (2026-12-05):** the Tracking Station skip by 1 day, 100 years and 1e10 s, and to UT 1e11 and 9.9e11
  (about 107 000 Kerbin years): the clock and the saved UT right, every vessel on its orbit (worst drift 6.75 m at
  9.9e11 against a 519 km budget from UT precision), no exceptions. Over +1e10 s stock removed an undiscovered comet
  (unclaimed space objects expire); the check now counts that as expected. Larger UTs: research 26 (in progress).
- **Not run usefully yet:** P0.2c (career), P0.6, P0.8, P0.15, `p015quit`, `p016looks`.
- **For step 2, from these results:** teleport with `SetShipOrbit`, then `orbitDriver.updateFromParameters()`; never
  pre-pack a landed traveller; `ResetAndWait` on every shown slot after an in-flight apply; reset CommNet; cover the
  traveller with `AwayCrew`; guard the `ExitDetector` callers against NaN; pack every loaded vessel before a skip.

### Step 1: Core: where a vessel is, trip kinds, arrival orbit values
All in `src/ProceduralGalaxies.Core/Travel/`, with tests. Travel math is not generation (`TravelSettings.cs:1-2`), so no
version bump and no golden change.
- **`TripKind`**: from (origin system, destination, loaded system) to Refused / Insert / ParkReskinInsert (D2), with
  the reason text for refusals.
- **`ArrivalOrbit`**: `ArrivalPlan.Elements` → the ORBIT values `SMA ECC INC LPE LAN MNA EPH` in KSP units (D5).
  Tests: round trip through `KeplerElements` for ellipses and hyperbolas, angle wrapping, e near 1.
- **Exit rule (O9):** `TravelGateInput` gains `IsEscaping` and `TimeToExitS`; the cruise row passes on an escape orbit
  when the rule is on. `TripPlanner` adds the coast to `R_exit` (from `ExitDetector`) to a cruise's duration and to the
  UT checks. Tests: the row's text and signature, duration with and without the coast.
- **Arrival clearance (problem 5):** given the destination bodies' positions and SOIs at the arrival UT, the entry point
  and the first part of the hyperbola must be clear of every planet SOI. If not, re-aim by turning the plane about the
  incoming direction (`ArrivalAiming.Aim` already takes `planeNormalHint`, `ArrivalAiming.cs:68-81`), in fixed steps.
  Tests: a synthetic giant placed on the entry point is avoided; the incoming direction is unchanged.
- **Traveller format 2:** add the vessel name, the trip kind and the loaded system at departure. `TryFromValues` already
  reads older versions (`Traveller.cs:209-213`); format 1 records stay readable.
- **Confirm-window warnings as data:** the count of contracts whose deadline falls in the skip, alarms in the window,
  vessels to park, suborbital vessels to park. The plugin supplies counts; Core makes the sentences (`TravelFormat`
  rules).

**Done when** the new tests pass under .NET and Mono and the old 37 still do.

**Done (Core), 2026-12-04, branch `p4-step1`.** Core and its tests only; no plugin file changed. 63 new test methods
(84 cases) in `tests/.../Travel/`; the 37 old methods pass, 538 Core tests in all, `GoldenTests` unchanged. Nothing here
depends on D1: the types say what a trip does, not how it runs.
- **What was built** (`src/ProceduralGalaxies.Core/Travel/`):
  - `TripKind.cs`: `TripKind` (Refused / Insert / ParkReskinInsert) and `TripRoute.Classify(origin, destination,
    loadedSystem)` with the D2 table, the refusal texts, `ParkedSystem`, `RestoredSystem`, `LoadedAfter` and
    `ArrivalReference` (HomeStar for a trip home, ProxyStar otherwise). Refused: same system, a body as destination, another
    seed, and an origin that is a generated star other than the loaded one.
  - `ArrivalOrbit.cs`: `KspOrbitValues` (`SMA ECC INC LPE LAN MNA EPH` in KSP units, canonical angles, hyperbolic MNA never
    wrapped, e = 1 refused; `ToValues(refIndex)` in stock's order with `REF`, as "G17" invariant text, and `TryFromValues`
    back) and `ArrivalOrbit.FromPlan(plan, route)` with `Reference`, `ReferenceBody` and `SituationName` (`ESCAPING`). The
    convention is `BodyReskinner`'s: a test checks it gives the same elements as `BodyOrbit.From(KspOrbitSpec)`.
  - O9: `TravelSettings.CruiseFromEscapeOrbit` (true), `TravelGateInput.IsEscaping`, `TimeToExitS` and
    `ApplyExitStatus(ExitStatus)`, `ExitDetector.CruiseCoastS`, `TravelGateResult.ExitCoastS`. `TripPlanner.Plan` takes
    `exitCoastS` and reports `TripPlan.ExitCoastS` and `InterstellarDurationS`; `DurationS` and every UT check include the
    coast. A cruise with an unknown or infinite coast is refused; a jump ignores it.
  - Problem 5: `ArrivalClearance.cs`. `ArrivalBody` (`FromSpecs` from mapped specs, `FromKsp` from KSP's own orbit values,
    parents first, the parent's μ as KSP propagates). `TripStar` carries `Bodies` (`TripStar.FromSpecs` fills them).
    `TripPlanner` aims through `ArrivalClearance.AimClear` and reports `TripPlan.Clearance`. New settings
    `ArrivalClearanceS` (30 KSP days; the check stops at periapsis if sooner) and `ArrivalClearanceMarginFraction` (0.2).
    The plane turns in 15° steps (+15, −15, … 180, 24 planes); the step that walks the path cannot skip a sphere. About
    0.4 ms per plan for 40 generated systems.
  - Traveller format 2: `vesselName` (always written), `kind` and `loadedAtDeparture` (written when known), in the D4 key
    order; `Traveller.Start(pid, name, plan, route)`. Format 1 records read with no name, an unknown kind and no loaded
    system.
  - `TripConfirm.cs`: `Title(mode)`, `CountInSkip(times, departureUt, arrivalUt)` (the skip is (departure, arrival]; 0 =
    no deadline), and `Warnings(plan, route, TripWarningCounts, parkedSystemName)`: the plan's warnings, contracts that
    will fail, alarms that will go off, vessels to park and the suborbital ones (re-skins only), then the revert line.
    `TravelGateInput.ParkedSystemName` names the parked system in the gate's warning.
- **Choices made where the plan left room:**
  - The cruise row keeps its id (`BeyondExitRadius`) and texts; with the rule on its label is "On an escape orbit or
    beyond the exit radius", and an escape inside `R_exit` reads "On an escape orbit, … Reaching the exit radius takes
    19y 200d, added to the travel time." "Beyond" is still distance only, as before (the plan's "and moving outward" is
    `ExitDetector`'s rule, not the gate's). A closed orbit that reaches `R_exit` later does not count until it does.
  - When no plane is clear the default plane is kept (or the one clear longest) and the plan gets a warning ("You arrive
    inside X's sphere of influence." / "You enter X's sphere of influence 5d 1h 0m after you arrive."), not a block.
  - The "What happens" list of the confirm window is not built: it depends on D1.
  - O1–O8 and O10 (`EntryRadiusM` 5e11 m) are unchanged.
  - The old `TravellerTests` bad-input cases name version 2 instead of 1 (three `InlineData` strings).
- **Mono.** The test project targets .NET 8 only. A scratch net48 program (plan with a re-aim, traveller text, ORBIT
  values, warnings) printed bit-identical output under Mono and .NET 8.
- **For step 2 (plugin):**
  1. Origin (D3): the vessel's star, `HomeSystem.Id(seed)` for Kerbol or `sc.CurrentSystem` for `PGSlot00`; then
     `TripRoute.Classify(origin, destination, sc.CurrentSystem)`. A refused route sets `TravelGateInput.DestinationValid =
     false` with `DestinationProblem = RefusalReason`. `Navigation.CannotTarget` still uses the loaded system (problem 1).
  2. Gate, every tick: `ExitDetector.Evaluate` on the vessel's state about its star, then `input.ApplyExitStatus`; pass
     `TravelGateResult.ExitCoastS` to `TripPlanner.Plan(..., exitCoastS)`.
  3. Destination: `TripStar.FromSpecs(spec.Bodies[0], pos, spec.Bodies, PoolLayout.ProxySphereOfInfluenceM)`; for home,
     `new TripStar(..., +∞, ..., bodies)` with `ArrivalBody.FromKsp` per stock body from `CelestialBody.orbit`, parents
     first.
  4. At the commit: `Traveller.Start(pid.ToString("N"), vessel.vesselName, plan, route)`; write `ToValues()` with
     `AddValue` into `TRAVELLER` beside the `VESSEL` node; read with `TryFromValues(node.values)`. The transaction `step`
     can be an extra key: unknown keys are ignored.
  5. Insertion: re-plan at the real arrival UT from the live star; `ArrivalOrbit.FromPlan(plan.Arrival, route)`; `REF` =
     0 for `HomeStar`, `PGSlot00`'s `flightGlobalsIndex` for `ProxyStar`; `SetValue` each of `Values.ToValues(REF)`; then
     `VbidStamping.Stamp` and check `PG_BODY` equals `ReferenceBody` for the ProxyStar; `sit = SituationName`. Probe P0.1
     confirms KSP reads the hyperbolic MNA as Core writes it (marked M1-VERIFY).
  6. Confirm window: `TripConfirm.Title`, `CountInSkip` over contract `DateDeadline`s and alarm times, the parked counts
     for `route.ParkedSystem`, then `TripConfirm.Warnings`.

### Step 2: the travel transaction, jump only
Decided (owner, 2026-12-04, on research 25): **trips run in flight.** The Tracking Station path of the first draft (D1, D6,
D7's "Finish the trip") is not built; the M1 `SwapTransaction` stays as the debug swap (`/swap`) and the fallback.
- **`Swap/TravelTransaction`** (D9), a session-long addon. Everything up to the commit runs in one frame:
  1. Gate (below) passes; warp 1×; **backup save `pg-before-trip`** (D7: the player's undo and the failure path).
  2. Pack every loaded vessel, unpack hold; clear the target (and the map focus when it is in the loaded system).
  3. **Insert trips (home → L, L → home), in scene** (research 25 §3.1 A1): skip the clock to the plan's arrival
     (`Planetarium.SetUniversalTime`, then `UpdateCBs` so the bodies are there in the same frame); `SetShipOrbit` onto
     `ArrivalOrbit.FromPlan(...).Values` (D5) about Kerbol or `PGSlot00`; `FrameSafety.AfterSwap`;
     `orbitDriver.updateFromParameters()` (P0.11). No loading screen.
  4. **Re-skin trips (home → G, L → G)** (research 25 §3.1 A2 and §3.3 C): from L, hop onto a 5e11 m Kerbol holding orbit
     first; park L's vessels (`BackupVessel` first, by their live main body); `SkinApplier.Apply(G)`; `ResetAndWait` on every
     shown sphere (P0.10: required); restore G's parked vessels; reset CommNet; plan again from G's applied specs;
     `Game.Updated()` and the traveller's own ProtoVessel edited (ORBIT, REF, `sit`, landed flags, `rot` for the new body,
     no TARGET, no FLIGHTPLAN), `flightState.universalTime` = the arrival.
  5. Write the Core `Traveller` record (format 2, phase Arrived) into the scenario's `TRAVELLER` node as the trip's log,
     block revert (D8), **commit save `persistent`**.
  6. Re-skin trips: `FlightDriver.StartAndFocusVessel(game, index)`; on the flight's GUI ready `FrameSafety.AfterSwap`,
     `onVesselSOIChanged` from == to, revert flags, toast "Arrived". Insert trips have arrived when the call returns.
- **Failure** (research 25 §3.5): nothing is written between the backup and the commit, so any exception in between
  reloads the backup (`StartAndFocusVessel("pg-before-trip", index)`); a failed apply's own rollback (every slot hidden) is
  followed by the same reload. No mid-trip record and no resume: step 4 shrinks to failure injection and the backup reload.
- **The gate** (plan step 1 notes 1-3): origin = the vessel's star (`HomeSystem.Id(seed)` for Kerbol, the loaded system
  for `PGSlot00`), `TripRoute.Classify`, `ExitDetector` guarded against non-finite states, the new Core row "Above the
  minimum altitude" (the body's rotating-frame altitude, owner 2026-12-04), and "stock would save now"
  (`FlightGlobals.ClearToSave`). The skip is `TripPlan.DurationS` (`JumpDurationS` for a jump), so step 3's cruise uses
  the same path. `Swap/TripCheck` builds it; step 5 shows it.
- **The galaxy map loads in flight** while the vessel is in Kerbol's system (owner, 2026-12-04): `SystemLoader.Load` uses
  the same in-flight re-skin (`Swap/InFlightReskin`), then blocks revert. In L it still only browses.
- **Dev routes** (`Dev/TravelRoutes.cs`): `GET /travel`, `POST /travel/plan {star|kerbol}`, `POST /travel/start`,
  `POST /travel/fail {step}`.
- **In game (`tools/ingame/p4step2.py`):** `setup`, then `trips` (home → L, L → home, home → G, G → L; `--rounds N`),
  `fails` (one injected failure per step), `gate`, `mapload`.
  - Same pid and persistentId; `REF` and `PG_BODY` right (live and in the commit save); SMA, eccentricity and periapsis
    equal to the plan to 1e-9 relative; UT advanced by exactly `JumpDurationS`.
  - Parked and restored counts as expected; home vessels untouched; the `TRAVELLER` record; revert blocked.
  - Each injected failure: back to the pre-trip state, nothing duplicated, crew unchanged.
  - No exceptions, no PQS restarts. Map view shows the arrival hyperbola (a person checks the shots).

**Built (2026-12-05, branch `p4-step2-travel`, merged into `p5-plan`).**
- `Swap/TravelTransaction.cs` (the transaction, its `TripLog`), `Swap/TripCheck.cs` (gate and plan),
  `Swap/InFlightReskin.cs` (park, apply, terrain, restore, CommNet, shared with `SystemLoader`), `VesselParking`'s
  in-flight API (`ParkInFlight`, `ParkPoolVesselsInFlight`, `PoolSystemVessels`), `SystemLoader` in flight,
  `GalaxyScenario.LastTrip` (`TRAVELLER`), Core `TravelCheckId.AboveRotatingFrame` (5 tests).
- `M1-VERIFY` to check in game: the skip followed by `UpdateCBs` and the teleport in the same frame (P0.12 skipped
  without a teleport, P0.14 teleported without a skip); `Game.Updated()` and the clock carried by
  `flightState.universalTime` (P0.13 passed); the backup reload by file name (P0.15 did not run usefully);
  `BodyRotationAt` for `rot`; `CommNetNetwork.Reset()` (P0.16 not run with CommNet on); Scatterer reading a new Atmo
  node later in the same scene; `GoOnRails` before the apply.
- The traveller never leaves the flight state in flight (it is moved, not parked), so `AwayCrew` needs no change for it;
  problem 2 applies only to the Tracking Station fallback.

**In game (2026-12-05, Almost-Stock, `pgtravel`): 148 checks pass, 0 fail** (`p4step2.py trips fails gate mapload`).
- **Trips:** home → L and L → home in scene, about 1.0–1.2 s (two saves of about 0.5 s each; the trip itself takes
  15 ms). home → G and G → L with the reload, 3.6–4.3 s in all, of which 2.3–2.6 s is the flight load: inside research
  25's 3–4.5 s. Same pid and persistentId, REF and PG_BODY right live and in the save, orbit equal to the plan, the skip
  exactly one day, parked and restored counts right, no exceptions, no PQS restarts.
- **Failures:** an injected failure at each of the 12 steps (backup, pack, skip, insert and commit on home → L; hop,
  park, apply, terrain, restore, insert and commit on L → G) reloads the pre-trip state, with the clock within 0.04 s
  of departure, nothing duplicated and the crew unchanged.
- **Gate:** refuses below Kerbin's rotating-frame altitude ("Altitude 85.0 km. Climb above 100.0 km first.") and with a
  kerbal on EVA beside the vessel. **Map loads in flight:** G in 1.7 s, back to L in 0.5 s, traveller untouched.
- **Found on the way and fixed:**
  - Home vessels in Kerbin orbit read as FLYING while the active vessel was in a generated system (stock reads the
    pressure at the float transform, about a megametre off at 1e13 m; `StockFixes/FarVesselPressure.cs`). This predates
    step 2: every flight load in L did it.
  - Every parked vessel stayed in memory (stock `CommNetVessel.OnDestroy` bug; `StockFixes/CommNetVesselLeak.cs`).
  - The script's saved-UT check: after a reload trip the game saves again about 0.3 s after arrival.
- **Run of the first build** (before the pressure fix) also passed everything except those two checks.
- **Memory (fixed 2026-12-05):** trips with a reload leaked the vessels they restored in flight (80–170 MB of Mono per
  trip): stock PartSet subscriptions, frozen CommNet networks and stock components that never unsubscribe from GameEvents
  and TimingManager. With `StockFixes/SceneSwitchLeaks.cs`, `DeadHandlerSweep.cs` and the trip release, four rounds of
  trips keep Mono flat (1264, 1321, 1237, 1263 MB; `docs/looks-plan.md`, "Mono heap size"). p09's in-flight re-skins without a
  reload leak no vessels; its 40-trip Mono check still fails on the within-scene growth (14, then 26 MB per re-skin in
  one flight scene), which a scene change releases.
- **P0.16 passes** with CommNet on: without the reset 5 of 17 occluders keep the old radius; after
  `CommNetNetwork.Reset()` none do.

### Step 3: cruise and the time skip
- The gate is fed every tick in flight from the vessel's orbit about its star (`ExitDetector` uses only lengths and dot
  products, `ExitDetector.cs:55-58`, so no frame mapping is needed).
- "Warp to the exit radius" when `WillExit`: `TimeWarp.fetch.WarpTo(UT + TimeToExitS)`
  (`Assembly-CSharp:TimeWarp.cs:2128`).
- Duration: distance × scale / speed (+ the coast to `R_exit` under O9). UT budget checks as `TripPlanner.cs:183-188`.
- **What the skip touches**, from probe P0.2: alarms in the window fire on the next tick; contracts past their deadline
  fail; orbits of home vessels and of the loaded system move on rails; parked vessels propagate on restore from their
  own epoch. The traveller's own alarms are deleted at the commit (`AlarmClockScenario.DeleteAlarm`); others are left
  to stock and listed in the confirm window.
- **In game (`p4step3.py`):** from Kerbin orbit, an escape set by a dev route, cruise to a generated star 3–5 ly away and
  back home; UT advanced by the plan; a trip past 1e12 s refused with its reason; `R_exit` and escape-rule variants.

**Built (2026-12-07, branch `p4-travel`).** Core already planned cruises (coast to the exit radius under O9, distance over
cruise speed, the trip and UT limits); step 3 wires them into the trip.
- **`TravelTransaction`:** `Check(destination, mode)` and `TryStart(destination, mode, ...)` (jump by default); the trip log
  records `Travel` (Jump or Cruise); the `TRAVELLER` record moves through the mode's own transit phase (Cruising for a
  cruise). At the commit the traveller's own stock alarms (`AlarmTypeBase.vesselId` = its persistentId) are deleted
  before the save; other alarms in the skip are left to stock, which fires them on the next tick.
- **`WarpToExit()`:** stock's `TimeWarp.WarpTo` to the moment the orbit crosses the exit radius outbound, or why not
  (already beyond, never reaches it, a trip or load running). The gate's cruise row offers it as its fix ("Warp to the
  exit radius", `TravelGate.WarpToExitLabel`) when the orbit reaches the exit radius later, for step 5's UI.
- **Reasons:** the planner's coast issues (`TripPlanner.CoastUnknownIssue`, `CoastNeverIssue`) are left out when the cruise
  row already refuses: they repeated it ("The time to reach the exit radius is not known." under "Leave Kerbin's sphere
  of influence first").
- **Settings:** `TravelSettings.With(...)` for variants; `TripCheck.ExitOf` uses the trip's settings, not the defaults.
- **Dev routes:** `/travel/plan` and `/travel/start` take `mode`; `POST /travel/settings` (exit radius, escape-orbit rule,
  trip and UT limits, cruise speed; `reset`); `POST /travel/warp-exit`; teleport shape `escape` (a hyperbola from the
  vessel's star, outbound at a given radius); test alarms can belong to the active vessel.
- **Test:** `tools/ingame/p4step3.py cruise limits exitrule` (save `pgtravel`; it reuses `p4step2.py`'s full trip check,
  which now takes `how="Cruise"`). The runner keeps `pgtravel`'s persistent save as it was: each cruise moves its clock
  by centuries.

**In game (2026-12-07, Almost-Stock, `pgtravel`): 69 checks pass, 0 fail.**
- **Cruises:** home → L (139.7 ly: 3 207.7 KSP years, of which the coast out to 1 Tm from a 20 Gm escape orbit is
  1.2e8 s), L → home, home → G (39.9 ly, 923.9 years; a re-skin in scene). Each with the full step 2 trip check (same
  vessel, REF and PG_BODY live and saved, orbit equal to the plan, the skip equal to the plan's duration, parked and
  restored counts, home vessels untouched, the record, revert blocked, no exceptions or PQS restarts). The plan's
  interstellar time equals distance / (0.15 c) exactly, and its coast equals the exit status's time to exit.
- **Alarms:** the traveller's own alarm inside the skip was deleted; another one fired (triggered and actioned).
- **Refusals:** a cruise from Kerbin orbit ("Leave Kerbin's sphere of influence first; ...") while a jump from the same
  orbit may start; past the trip limit ("The trip would skip 3207y 281d 4h; the limit is ..."); past the game's time
  limit ("Arrival would be at Y10548, ..., past the game's time limit of ..."); with the escape-orbit rule off, an escape
  orbit inside the exit radius. "Warp to the exit radius" starts stock's warp; beyond the exit radius it refuses.
- **Trip times:** 0.5 s for an Insert (two saves of 0.2-0.3 s each), 1.2 s for the re-skin, as for jumps.
- **For the owner (O1, O8):** at 0.15 c the test systems are 924 and 3 208 KSP years away; O8's recommended limit
  (1e10 s, about 1 090 years) would refuse the second. The galaxy's star spacing makes most cruises long: the cruise
  speed and the trip limit decide whether cruising beyond the nearest stars is possible at all.
- **Found:** two old test probes on escape orbits from L's star (P4T-p07, P4T-p011) left its sphere of influence during
  the 3 200-year skip and now orbit the Sun about 1e13 m out, near the ProxyStar's place. Physics is right, but a vessel
  that leaves a generated system on its own is neither parked nor home in any useful sense, and a later re-skin can put
  a different system around it. Open for step 4 or 8: what happens to vessels that escape a generated star.

### Step 4: saves mid-trip, failures and resume
- **What is on disk at each point:**
  - before the commit: no `TRAVELLER`; the vessel is in the flight state at the origin;
  - after the commit: `TRAVELLER { phase, ..., VESSEL }`; the vessel is in no flight state;
  - after insertion: the vessel is in the flight state at the destination; `TRAVELLER` says Arriving until flight starts.
- **Resume.** `GalaxyScenario.OnLoad` reads `TRAVELLER`. A non-terminal traveller shows "Between systems" in the Travel
  tab with "Finish the trip" (Space Center and Tracking Station). Finishing re-runs steps 3–8 of step 2, each checking
  first whether it is already done (loaded system, parked counts, the traveller's pid in the flight state), so it is
  safe to repeat. The `SWAP` journal handling in `SwapTransaction.OnGuiReady` must not clear a travel record
  (problem 3).
- **Failures.** A re-skin that fails (problem 4) leaves the traveller between systems with the reason, never on a
  hidden slot. A pid may exist in exactly one of: the flight state, `PARKED`, `TRAVELLER`; a check runs after every
  load and logs an error on a duplicate.
- **Away crew:** `AwayCrew.Names` also reads the traveller's `VESSEL` (problem 2).
- **Stamping:** the traveller's node is outside the flight state, so `VbidStamping` never sees it; the transaction stamps
  it itself.
- **In game (`p4step4.py`):**
  - `POST /travel/fail {step}` makes each step throw once; after each, reload: the traveller is neither lost nor
    duplicated, and "Finish the trip" completes it;
  - close KSP during the transaction after the commit (bridge quit), relaunch, load, finish;
  - F9 to a quicksave made before the trip, and one made after; revert unavailable after arrival;
  - a crewed traveller: crew stay Assigned while between systems, past the 2000 s respawn time.

**Built (2026-12-07, branch `p4-travel`).** Trips run in one frame and save once (step 2), so no save ever holds a vessel
between systems: the resume, "Finish the trip" and the traveller's `VESSEL` in `TRAVELLER` above are not needed. Step 4
checks the saves on either side of a trip instead.
- **One place per vessel:** Core `VesselPlaces` (5 tests) and `Persistence/VesselLedger`. After every scene load
  (`PoolInjector`'s scene check) each pid must be in the flight state or parked in one system, once; a duplicate is logged
  as an error and left as it is. `VesselParking.Restore` refuses a pid the flight state already holds (that copy stays
  parked), so a bad save never gains a second vessel with the same pid. `GET /travel` shows the last check (`ledger`).
- **Revert after a new launch (bug, fixed):** `SwapTransaction.BlockRevertIfNeeded` made its first pass at GUI ready,
  before stock fires `OnVesselRollout` (which clears the block), so after any trip or map load in a save every later
  launch lost "Revert to launch". A new launch (`FlightDriver.StartupBehaviour` `NEW_FROM_FILE` or `NEW_FROM_CRAFT_NODE`)
  now clears the block and is not blocked. Stock captures `PostInitState` after the rollout, so the revert point holds the
  pool as it was at launch.
- **Dev:** `POST /travel/fail {step: crash}` ends the process right after the commit save
  (`TravelTransaction.CrashIfArmed`, compiled only with `PGAgentBridge=true`).
- **Test:** `tools/ingame/p4step4.py quick crew ledger crash` (`crash` relaunches KSP and needs `--allow-restart`).

**In game (2026-12-07, Almost-Stock, `pgtravel`): 104 checks pass, 0 fail.**
- **F5 and F9:** a fresh launch (revert available), F5 at Kerbin, a re-skin trip home → G (L's 10 vessels parked), F5 at
  G.
  - F9 to the before file: L's skin back with its vessels, the vessel at Kerbin, the clock 5 s past the F5, nothing
    duplicated, crew unchanged, no exceptions or PQS restarts (2.5 s).
  - F9 to the after file: G back, L's vessels parked, the vessel at G, revert blocked, the record Arrived (1.8 s).
  - The before file loaded from the Tracking Station (the bridge's quickload): the same world.
  - After F9 to the before file stock itself offers no revert: after any resume it allows revert only while the vessel is
    on the pad (`FlightDriver`'s start).
- **Crash after the commit:** KSP ended right after the commit save of home → G (in scene) and of G → L (by reload, before
  the flight reload), then was relaunched (72–75 s to the loaded save). Each time the save holds the arrival:
  - the destination loaded and the traveller at its star (REF and PG_BODY);
  - the clock exactly one jump after the backup's;
  - the record Arrived and revert blocked;
  - L's 10 vessels parked (or restored) and G's one vessel restored (or parked);
  - crew unchanged, no duplicates, home vessels as before;
  - flying the traveller gives the saved orbit.

  The backup `pg-before-trip` holds the departure.
- **Crew:** a 924-year cruise home → G with the crewed traveller (Valentina) while L's crewed lander (Bill) was parked.
  Both stayed Assigned with an unchanged respawn time:
  - after the trip, in the Tracking Station, and at the Space Center (stock's respawn check);
  - after loading the save;
  - after L was loaded again, with the lander back and Bill aboard.
- **Ledger:** a copy of the save with one of L's parked vessels written twice.
  - The load logs the error, and the ledger names the pid in both places.
  - Loading L restores the vessel once; the second copy stays parked and is reported against the flight state.
  - The save put back is clean.
- **Found:** stock never refreshes an unloaded vessel's saved situation (`Vessel.BackupVessel` leaves `sit` alone for an
  unloaded vessel).
  - Three step 0 probes saved as FLYING before the pressure fix (2026-12-05) still say FLYING in `pgtravel` and in the
    Tracking Station, while flight computes ORBITING.
  - Saves flown in a generated system with a build before that fix can carry the same stale text. It corrects itself the
    next time each vessel is loaded.
  - Not fixed.
- **Still open:** vessels that leave a generated star on their own (step 3's finding). The step 8 item "a save between
  systems, then Finish the trip" no longer applies, since no such save exists.

### Step 5: the Travel tab and the confirm window
Built to ui-design §6.5 and §11, `UI-VERIFY` on unverified layout.
- **Flight:**
  - destination (from `Navigation`), or the favourites and 12 nearest stars when none;
  - mode choice: "Cruise / Leave the star, then skip time" | "Jump / Arrive after about one day";
  - "Estimate": distance, cruise speed or time skipped, travel time, arrival date, departure and arrival ΔV costs (O4,
    O5), plus the arrival: entry distance, periapsis, coast to periapsis and capture ΔV (from `ArrivalPlan`);
  - "Before you go": the `TravelGate` rows with "Set 1×" and "Delete nodes", re-rendered only when the signature changes
    (`TravelGate.cs:126-130`);
  - "Review trip".
- **Confirm window** (FloatWindow): "To <star>", travel time and arrival, then "What happens", generated from the trip
  kind (no parking line for Insert trips), then the warnings from step 1 (contracts that will fail, alarms that will
  fire, vessels to park, "Revert to launch is not available after this."). "Engage cruise" / "Engage jump", "Cancel".
- **During the transaction:** a Tracking Station overlay with the steps ("Saving", "Parking 3 vessels", "Advancing time
  by 85y 350d", "Loading <system>", "Placing <vessel>", "Returning to flight"); input locked; navigator hidden
  (ui-design §8). No cancel after the commit (D7).
- **Between systems:** the notice from ui-design §6.3 and "Finish the trip".
- **Space Center and Tracking Station:** read-only estimate for the last flown vessel; no Engage.
- **Origin fix (problem 1):** the tab, destination rules and route line use the vessel's system (D3).
- Toasts: "Game saved", "Cruise engaged" / "Jump engaged", "Arrived".
- **In game (`p4step5.py`):** screenshots of each state; the gate rows flip as the vessel climbs out of an atmosphere
  and as warp changes; a full jump driven from the UI.

**Built (2026-12-07, branch `p4-travel`).** Trips run in flight in one frame (step 2), so the Tracking Station overlay,
the input lock during the transaction and the "between systems" notice above are not needed.
- **`UI/Panels/TravelPanel`:**
  - **No destination:** the favourite stars and the 12 nearest (Core `Browse/TravelPicks`, on a worker; 2 tests); a
    click sets one.
  - **Destination:** a Selection with Clear, the class and distance, and "Show on map".
  - **Mode:** Cruise / Jump choice cards. Jump is chosen first, since it needs no escape orbit.
  - **In flight:** the estimate (distance, cruise speed or time skipped, travel time, arrival date, departure and arrival
    ΔV, and the arrival: entry distance, periapsis, coast to periapsis, capture ΔV), from `TravelTransaction.Check` every
    0.5 s.
  - **Before you go:** the gate rows with "Set 1×", "Delete nodes" and "Warp to the exit radius", plus every other reason
    the trip cannot start (route, KSP-side problems, the plan's issues).
  - **Review trip:** disabled with the reason as its caption.
  - **Re-render:** the hierarchy is rebuilt only when its shape changes (destination, mode, which rows pass, fix buttons,
    reasons); numbers and row details are set in place.
  - **Space Center and Tracking Station:** the estimate from the distance alone. A cruise adds "Plus the time to leave
    the star" and, past the trip limit, "this trip would be refused". There is no Review trip there.
- **`UI/Panels/TravelConfirmPanel`** (FloatWindow 420×560, right of centre):
  - **Contents:** "Confirm jump" or "Confirm cruise", "To <star>" with the distance, travel time and arrival, then WHAT
    HAPPENS (Core `TripConfirm.WhatHappens`, 3 tests: backup, the system that leaves with its vessels parked, the one
    loaded with its vessels back, the time skip split into coast and cruise, the arrival path, the save or the flight
    reload). Then the warnings (`TripConfirm.Warnings`, counted by `Swap/TripWarnings`: contracts with a deadline in the
    skip, alarms in the skip other than the traveller's own, vessels to park and the suborbital ones, revert).
  - **Buttons:** "Engage jump" / "Engage cruise" and "Cancel".
  - **Re-check:** the trip is checked again every 0.5 s; Engage is disabled with the reason when it can no longer start.
  - **Engage:** toasts "Jump engaged" / "Cruise engaged", then the trip's own "Arrived".
  - **Title:** the window's title is fixed ("Confirm travel"), because FloatWindow keys its remembered position by it.
- **The destination is cleared when a trip reaches it**, before the commit save (`TravelTransaction.Record`). A failed
  trip reloads the backup, which still has it.
- **Not built:** the "Game saved" toast. The What happens lines say when the game saves.
- **Dev routes:** `GET /travel/ui` (what the tab and the window show, the navigator's buttons) and
  `POST /travel/ui {open, mode, click, addNode}`. `click` presses an enabled button by its caption through its own
  `onClick`, since the bridge's mouse clicks need ydotool.
- **Test:** `tools/ingame/p4step5.py tab trip scenes`.

**In game (2026-12-07, Almost-Stock, `pgtravel`): 42 checks pass, 0 fail.**
- **Tab:** 1 favourite and 12 nearest stars offered; a click on one set it.
- **Jump to L (139.74 ly):** every row passes and the estimate is filled (1d 0h 0m skipped; entry 200 Gm, periapsis
  2.80 Gm, coast 2y 357d, capture 9,406 m/s).
- **Cruise from Kerbin orbit:** refused by the cruise row ("Leave Kerbin's sphere of influence first; ...").
- **Rows flip and fix:** time warp at 10× ("Set 1×" fixes it); a maneuver node ("Delete nodes" fixes it); 69 km fails
  the atmosphere and minimum-altitude rows, and back at 150 km they pass.
- **Cost:** one check costs up to 8.5 ms on the main thread, every 0.5 s while the tab is open (0.1 ms typical; the
  peak is the first plan of a destination).
- **Trip from the tab:** "Review trip" opened "Confirm jump" with the four Insert lines and the revert warning.
  "Engage jump" ran the trip: arrived at L, window closed, destination cleared, no exceptions.
- **Re-skin confirm (from L to G, loads pinned to group 0):** the six lines ("PG 420.0.-2-300 leaves KSP. Its 10 vessels
  are parked ...", "... The vessel parked there comes back.", "The game is saved, and KSP reloads the flight.") and the
  parking warning. Cancel closed it.
- **Tracking Station and Space Center:** the distance estimate for both modes. The cruise to L (3194 years) is marked as
  past the trip limit.
- **Screenshots:** `test-output/p4/step5-2026-12-07/run3/shots/`. Layout UI-VERIFY: judged from these shots, not by a
  player.
- **Step 3's test follows the new limit:** its cruise cases raise the trip limit to 1e11 s, and `limits` first checks
  that the default refuses L.
- **Regressions:** `p4step3.py` 70/70, `p4step2.py` 148/148; Core 749 tests pass.

### Step 6: maneuver helpers
Owner requirement (2026-12-04): "make sure travel supports helpers for maneuvers". The helpers compute burns in Core and
create ordinary stock maneuver nodes, so the player flies them with the navball, or with any mod that executes nodes.
- **Core (`Travel/DepartureBurn.cs`, `Travel/ArrivalTargeting.cs`, with tests):**
  - **Escape from the star, vessel orbiting the star:** the cheapest escape is prograde at periapsis,
    Δv = √(v∞² + 2μ/r_p) − v_p. The burn point is chosen on the current orbit so the outgoing asymptote points as
    close as the orbit plane allows to the target star's direction (the galactic direction turned into the origin's
    frame with `SkyFrame`, as `TripPlanner.cs:219` does for arrival). No plane change.
  - **Escape from a planet's orbit** (the usual case): an ejection burn. The planet-relative excess is
    v∞,p = √(v∞,star² + 2μ_star/r_planet) − v_planet, along the planet's motion; Δv = √(v∞,p² + 2μ_p/r₀) − √(μ_p/r₀)
    from a circular parking orbit r₀; the burn sits at θ∞ = arccos(−1/e) before the outgoing asymptote, with
    e = 1 + r₀·v∞,p²/μ_p. Check value: from an 80 km Kerbin orbit, just escaping Kerbol takes about 2.74 km/s.
  - **A vessel orbiting a moon** gets "Leave <moon> first" (no helper in v1).
  - **Arrive at a planet** (a planning option, before Engage): Core picks, within limits, v∞ (a band around O6), the
    turn of the hyperbola's plane about the incoming direction, and a delay of the arrival (0 to one period of that
    planet, added to the skip), so the periapsis point is where the planet is at `PeriapsisUt`, offset for a chosen
    flyby altitude. The periapsis direction lies on the cone P̂·û = 1/e (`ArrivalAiming.cs:63-66`, 85-90), so a
    solution exists when the planet's orbit crosses that cone. Planet orbits come from the stored or generated specs with
    KSP's period convention (P5 step 6). Planet gravity before its SOI is ignored, so a small correction burn may be
    needed in flight. Tests: a synthetic circular planet is met inside its SOI.
- **Plugin, Travel tab, "Departure" card (flight):**
  - "Escape ΔV from here: 2,739 m/s", "Burn prograde in 12m 4s" (the 80 km Kerbin orbit case);
  - **"Plan departure"**: `vessel.patchedConicSolver.AddManeuverNode(ut)`, then set `DeltaV` and call
    `UpdateFlightPlan()`, which is what stock's own gizmo does (`Assembly-CSharp:ManeuverNode.cs:40-46`,
    `PatchedConicSolver.cs:907-950`). `DeltaV` is (radial, normal, prograde) in the patch's frame
    (`PatchedConicSolver.cs:859-866`); the signs of the first two come from probe P0.3;
  - after the burn: "Warp to the exit radius" (cruise) and "Delete nodes" (the gate requires no nodes at Engage,
    `TravelGate.cs:187-190`).
- **Arrival:**
  - **Capture node (O17):** written in the Tracking Station into the traveller's `FLIGHTPLAN/MANEUVER { UT dV }` before
    flight starts (`Assembly-CSharp:ProtoVessel.cs:2297`, `PatchedConicSolver.cs:1026-1056`): retrograde at the star
    periapsis with `CaptureDeltaVMps` (`ArrivalAiming.cs:52-53`, 104-105). After "Arrive at a planet", it is made in
    flight instead, once the encounter patch exists: retrograde at that patch's periapsis, Δv = v_p − v_circ there.
  - **"Plan capture"** in the tab for later use, the same two cases.
  - Optional stock alarm on the node (`AlarmTypeManeuver`, `AlarmClockScenario.AddAlarm`,
    `Assembly-CSharp:AlarmClockScenario.cs:870`), off by default.
- **Compatibility notes only.** MechJeb (node executor, maneuver planner), Kerbal Engineer, Precise Maneuver,
  Trajectories and burn-time mods read stock nodes, so our nodes should work with them like hand-made ones (UNVERIFIED
  per mod; none is on Almost-Stock). We call none of their APIs. Their transfer planners know nothing of other stars.
  Stock's maneuver planner offers the ProxyStar as a transfer target from Kerbol orbit (research 14 row 12): left as is.
- **In game (`p4step6.py`):**
  - "Plan departure" from an 80 km Kerbin orbit: the node's ΔV equals Core's within 1 m/s; executing it (dev route:
    set the orbit to the node's next patch) gives an orbit that escapes Kerbol;
  - the capture node after a jump: the orbit after the node has e < 0.01 around the star;
  - "Arrive at a planet": after arrival, patched conics show an encounter with that planet, periapsis within 10 % of
    the chosen altitude.

**Built (2026-12-07, branch `p4-travel`): departure and capture; "Arrive at a planet" followed as 6b (below).**
- **Core `Travel/DepartureBurn.cs`** (`DepartureBurns`; 6 tests): every burn is along the velocity, so the node is
  `DeltaV = (0, 0, ±Δv)`.
  - **From a planet's orbit:** `EscapeFromPlanet` aims the outgoing asymptote along the planet's motion at the burn, with
    the excess speed that leaves the star at a margin, v∞,p = √(v∞,star² + 2μ/r) − v_planet. The burn point is θ∞ behind
    that direction in the orbit plane (iterated with the radius there); no plane change.
  - **From the star's orbit:** `Escape` burns at the next periapsis, the cheapest point. From a near-circular orbit
    (e < 0.05) it aims toward the destination instead (O18: for the look of it).
  - **Capture:** `Capture` burns retrograde at the next periapsis, Δv = v_p − √(μ/r_p), the same as
    `ArrivalPlan.CaptureDeltaVMps`.
  - **Timing:** a burn is never sooner than 2 minutes ahead (the next orbit then).
  - **Check value:** from an 80 km Kerbin orbit, just escaping Kerbol takes 2,739 m/s, as the plan says.
- **Margin over just escaping:** the helpers leave the star with 1,000 m/s to spare
  (`ManeuverHelpers.StarExcessMps`, a placeholder: 26 m/s more than just escaping from low Kerbin orbit).
- **`Swap/ManeuverHelpers`:** KSP orbits read as Core elements (through `KspOrbitValues`), the departure and capture
  advice for the active vessel, and the node: `AddManeuverNode`, `DeltaV`, `UpdateFlightPlan`, as stock's gizmo does.
  - **Moon:** a vessel orbiting a moon gets "Leave <moon> first".
  - **Already escaping:** a vessel already on an escape orbit gets no burn.
- **Travel tab:**
  - **Departure card (cruise):** "Escape ΔV from here", "Burn prograde in ...", "Plan departure" ("Departure planned"
    once a node is within a minute of the burn).
  - **Capture card (after an arrival, with or without a destination):** "Capture ΔV at periapsis", "Periapsis in ...",
    "Plan capture".
- **Capture node on arrival (O17):** two frames after every arrival (in scene and after the reload), unless Settings >
  Travel > "Capture node on arrival" is off (`PG_TRAVEL` in `PluginData/Settings.cfg`, on by default). The trip log
  records it.
- **Not built:**
  - the stock alarm on the node (off by default in the plan);
  - writing the capture node into the save before the flight loads (made in flight two frames after arrival instead).
- **Dev routes:** `GET /travel/ui` lists the active vessel's nodes with stock's own patched-conic prediction after each,
  and `elementsCheck`. `POST /travel/ui` takes `clearNodes` and `captureNodeOnArrival`.
- **Test:** `tools/ingame/p4step6.py depart capture`.

**In game (2026-12-07, Almost-Stock, `pgtravel`): 70 checks pass, 0 fail** (depart 10, capture 60, which includes three
full trip checks).
- **Departure from an 80 km Kerbin orbit (cruise to L):**
  - the card shows 2,767.9 m/s, the analytic ejection burn to 0.00001 m/s, aimed along Kerbin's motion;
  - "Plan departure" made a prograde node of that size at that time;
  - stock's own prediction after it: e = 3.90 about Kerbin (ESCAPE), then e = 1.015 about the Sun (about 1,140 m/s to
    spare);
  - Core's reading of stock's orbits: the vessel's angle to Kerbin's motion agrees to about 1e-13°.
- **Rotating frame:** below the rotating-frame altitude stock turns its axes with the planet, so positions read through
  `getRelativePositionAtUT` differ by a turn. Nodes are times and speeds, so this doesn't matter to them.
- **Other cases:**
  - from a Mun orbit: "Leave The Mun first: ...";
  - from a circular orbit about the Sun at 20 Gm: 3,197.1 m/s, analytic to 1e-6. The aim is 32° from the destination,
    whose direction lies mostly out of the orbit plane;
  - on an escape orbit from the Sun: no burn.
- **Capture:**
  - **home → L (in scene):** a node of 9,406 m/s retrograde at the arrival's periapsis, the size the Capture card shows;
    stock's prediction after it is a circular orbit (e = 2e-14) about L's star.
  - **L → G (by reload):** the same with 4,027 m/s (e = 9e-16).
  - **Plan capture:** after the node was deleted, it made it again.
  - **Setting off:** G → home left no node.
- **Not shown in game yet:** a full departure flown through: the node executed, Kerbin left, then the cruise row
  passing. Stock's own prediction stands in for it.
- **Effect on the next trip:** every arrival now leaves a node, and the gate wants none, so the next trip asks for
  "Delete nodes" (or for the node to be flown). The earlier steps' tests delete nodes before each trip, as a player would
  (`p4step2.clear_nodes`).
- **Regressions:** `p4step2.py` 148/148, `p4step3.py` 70/70, `p4step4.py` 104/104 (with the crash relaunches),
  `p4step5.py` (tab, trip, scenes; the trip case now also checks the capture node) all pass; Core 755 tests pass.

**6b, "Arrive at a planet" (2026-12-07, branch `p4-travel`).**
- **Core `Travel/ArrivalTargeting.cs`** (`ArrivalTarget`, `TargetedArrival`; 14 tests):
  - **At periapsis:** the arrival's periapsis direction lies on the cone P̂·û = 1/e about the incoming direction. Where
    that cone cuts the planet's orbital plane, the planet's distance there sets the periapsis. The hyperbola's plane is
    turned about û to contain that point.
  - **On the way in:** when the cone does not reach the plane (an inner planet, or a steep line of travel), the vessel
    meets the planet before periapsis. A lower periapsis puts the inbound crossing of the planet's distance at any angle
    from û, so almost any direction works, and v∞ stays at O6's 5 km/s. Periapsis meetings come first; other v∞ (0.75–3×)
    only if neither works.
  - **Delay:** the entry is delayed (under one planet period, added to the trip) so the planet is at the meeting point.
  - **Flyby offset:** a further delay of b / |V_planet × v̂_rel| moves the planet off the path by the impact parameter
    b = r_pp √(1 + 2μ_p/(r_pp v_rel²)), giving a flyby at the chosen altitude instead of a hit. The default altitude is
    half the planet's radius, above any stock-like atmosphere.
  - **Geometry check:** a solution is kept only when the straight-line miss across the relative velocity is that b
    (within 25%). This catches meeting points not on the path.
  - **The planet's pull before its sphere of influence is ignored.**
- **Planner:** `TripPlanner.Plan(..., ArrivalTarget target)`.
  - **Timing:** the delay joins `DurationS` (`ArrivalDelayS`), so the trip and UT limits include it.
  - **Clearance:** checked against every body but the planet and its moons.
  - **Bodies:** `ArrivalBody` now carries the body's own gravity and radius (from the specs, or from KSP for home).
  - **Re-plan:** after a re-skin, `TravelTransaction.Replan` keeps the target. This was a bug found by reading: the first
    version dropped it.
- **How close to the star an aimed arrival may pass:** `TripPlanner.TargetFloorM`.
  - **The rule:** the usual 10 star radii, or half the planet's own closest distance when the planet orbits inside that,
    never under 2 star radii. A warning says the path passes closer than an arrival at the star would, "where the heat is
    strong".
  - **Why:** all three of L's planets orbit inside 10 radii of its F star (2.8 Gm), so the usual rule refused them all.
- **Capture:** after an aimed arrival the capture node waits up to a second for stock's patched conics to show the
  encounter, then sits at the planet's closest approach (`ManeuverHelpers.PlanCapture` prefers an encounter ahead). The
  Capture card in the tab does the same.
- **Travel tab:**
  - **Arrive at (flight):** "The star" and each planet of the destination, three to a row.
  - **Estimate when aimed:** "Wait for the planet", "Flyby altitude", "Meets it in", "Capture ΔV there".
  - **Refusal:** a planet that cannot be met says why.
  - **What happens:** says how long the wait is and when the path meets the planet, at what altitude.
- **Dev routes:**
  - `/travel/plan` and `/travel/start` take `{arriveAt}`; `/travel/ui` takes `{arriveAt}` and `{approach, aroundUt}`. The
    approach is the closest approach between the vessel's and a planet's orbits as KSP propagates them, with Core's
    propagation of the same elements beside it.
  - `GET /travel/ui` adds the vessel's patches and `bodyCheck` (the plan's planets against KSP's live bodies).
- **Test:** `tools/ingame/p4step6.py target`.

**In game (2026-12-07, Almost-Stock, `pgtravel`): `p4step6.py depart capture target` 85 checks pass, 0 fail (target 13);
`p4step2.py` 148/148 and `p4step5.py` 43/43 again; Core 769 tests pass.**
- **All of L's planets can be aimed at** (b, c, d). b was flown from the tab: "Arrive at", "Review trip" (what happens
  names the wait of 3d and the meeting 2y 343d after entry), "Engage jump".
- **Stock's prediction after arrival:**
  - an ENCOUNTER with b; closest approach 1,451,476 m against 1,450,838 m asked (0.04%);
  - the meeting at 61 km/s relative to the planet;
  - the capture node at b, with a circular orbit about b after it (e = 1e-10).
- **Home aimed at Kerbin:** closest approach 900,271 m against 900,000 m; capture at Kerbin circular (e = 8e-11).
- **Core against KSP:** Core's propagation of KSP's own elements agrees with KSP's to 1e-6 m in distance. L's planets in
  KSP have exactly the elements of the specs.
- **For the owner:**
  - **Inner planets of hot stars are expensive to stop at:** L's b needs 58 km/s to capture (the tab shows it).
  - **The 10-star-radii arrival distance:** a placeholder that puts the whole planet system of compact stars inside
    it. The usual arrival at L passes outside every planet.
- **Axes in KSP:** positions read through `getRelativePositionAtUT` come back in axes turned against the inertial
  elements (stock's rotating-frame bookkeeping). Comparisons in this step use elements, or distances between two KSP
  positions.

### Step 7: crew, career and CommNet
Built to the owner's answers to O11–O15. Each part is behind a setting where the answer allows.
- **Science per generated body (O11):** a Harmony patch on `ResearchAndDevelopment.GetExperimentSubject` that puts a
  token from the body's VBID into the body part of the subject ID for pool bodies. Check that stock's R&D archive lists
  the subjects (research 09 §6a mentions Kopernicus' `RnDFixer`; UNVERIFIED whether stock needs a fix).
- **Progress per system (O12):** when a system is parked, copy its slots' `Progress/<PGSlotNN>` subtrees into
  `PARKED/SYSTEM/PROGRESS` and reset them; put them back when it is loaded. Hook timing from probe P0.6 (research 03 §5
  calls it UNVERIFIED).
- **Crew XP (O13):** no change in v1; documented.
- **Contracts (O14):** the confirm-window warning; check that home guards still keep pool bodies out of contract targets
  after visits to two systems (research 14, M2 guards).
- **CommNet (O15):** with the setting on, a ground-station-like node at the loaded ProxyStar, rebuilt on each system
  change, through a reset that respects mods that subclass the network (research 09 §3.11). UNVERIFIED: adding such a
  node at runtime to a pool body, and how pool bodies occlude. In game: an uncrewed probe is controllable in a foreign
  system with the setting on, not with it off.
- **Suborbital vessels** in a system about to be parked: listed in the confirm window (problem 8).
- **In game (career copy of `pgtest`):** a crewed lander trip; the roster during and after; science subject IDs; the
  contract offers after visiting two systems.

**Built (2026-12-07), to the owner's answers (science universal, CommNet stock, progress per system):**
- **Progress per system (O12):** `Persistence/ProgressRecords.cs`, called from `GalaxyScenario.SetMaterialized` whenever
  a slot group's system changes. That covers Tracking Station and map loads, trips, split loads and their rollbacks, and
  unloading a group.
  - **What stock does (decompile, so P0.6 was not run as written):** `ProgressTracking` builds one
    `CelestialBodySubtree` per body in `FlightGlobals.Bodies` at scene start and loads it from `Progress/<bodyName>`.
    Slot bodies always exist, so every slot always has a tree and keeps it whatever system it shows. That is the sharing
    O12 removes; research 03's question (whether stock drops nodes of missing bodies) does not arise.
  - **The swap:** when a group leaves system A for B, each of its slots' trees that has records is saved under A, keyed
    by the body's VBID, and every slot of the group gets a new, empty tree; then B's kept trees are loaded onto the slots
    its bodies now use. Keyed by VBID, a system's records follow its bodies to either slot group.
  - **Live** (any scene of a running game): `ProgressNode.Load` can only set fields, so the old tree object is replaced in
    `celestialBodyNodes`, the achievement tree and `CelestialBody.progressTree`. The old one is stowed (its event
    handlers removed), the new one deployed when stock's `Start` has run (a Harmony postfix records that), and the body
    trees' parent links are rebuilt as stock does at scene start (`LinkBodyHome`).
  - **No live ProgressTracking:** the module's saved `Progress` node is edited instead (not exercised by the tests).
  - **Save:** `PARKED/SYSTEM/PROGRESS/BODY { id slot TREE {...} }` (`ParkedVesselStore`); a system may have records and no
    vessels. Records on a slot that showed no body of the leaving system have no owner and are dropped with a warning.
- **Science (O11):** no change; subjects stay named after the slot.
- **Crew XP (O13):** no change. Stock's flight log names the slot (after the trip to G: "Escape PGSlot00").
- **Contracts (O14):** the confirm-window warning from step 5; the home guards checked after two systems (below).
- **CommNet (O15):** stock. In a generated system a probe has no link to KSC (the DSN cannot reach 1e13 m); crew, or a
  probe control point the player brings, gives control.
- **Suborbital vessels (problem 8):** the confirm window names them: "P4T7-L-falling is on a suborbital path and will
  keep falling when you return."; up to three names, then "and N more" (`TripWarningCounts.SuborbitalNames`).
- **Dev routes:**
  - `POST /travel/probe/progress` adds the kept records (`parked`), the last swap (`last`), and per tree whether it is
    the body's own and in the achievement tree, plus the vessel its orbit record names.
  - `GET /travel/probe/world` adds funds, science and reputation.
  - The active vessel row adds `crewNames` and `commNet` (link, home, control, signal).
  - `POST /travel/probe/teleport {shape: ellipse}`.
- **Test:** `tools/ingame/p4step7.py setup records trip contracts`, on `pgtravelcareer`, a fresh copy of `pgcareer`
  (dpool.py's career game) made by `setup`.

**In game (2026-12-07, Almost-Stock, `pgtravelcareer`): `p4step7.py setup records trip contracts`, one fresh run, 61
checks pass, 0 fail; no exceptions. `p4step2.py` 148/148 and `p4step5.py` 43/43 again; Core 770 tests pass.**
- **Setup:** `pgcareer` showed G in group 1, with dpool's `DP6-career-orbit` record on G's first planet (PGSlot41).
  Unloading group 1 kept it under G.
- **Records:**
  - A probe orbiting L's first planet (PGSlot01) was a World First and was paid (funds 177,305 to 263,545).
  - With G loaded into group 0, PGSlot01 held G's record, not L's. L's was kept in PARKED. G's DP6 record came back
    from group 1 onto PGSlot01, where G's planet now is.
  - A probe orbiting G's next planet (PGSlot03) was paid again: funds 247,390 to 333,630.
  - Both records survived a save and a main-menu reload, live and in the file.
  - L loaded into group 1: its record followed its planet to PGSlot41. Unloading group 1 kept it again, and group 1's
    slots were blank.
  - L back in group 0: its record was on PGSlot01 and G's two were kept. A save and reload kept them.
  - After every change: 97 trees for 97 bodies, each the body's own and in the achievement tree.
- **Trip** (crewed traveller, home to G, parking L; loads pinned to group 0):
  - The confirm window named the falling probe.
  - G's star got its own flyby record, a World First worth 38,000 funds.
  - L's records were kept.
  - Jebediah stayed Assigned with the same experience.
  - In G the traveller had no link (control "KerbalFull" from its crew). Back home on a 2,000 km Kerbin orbit it had a
    link again.
- **Contracts:** with L and G loaded and 30 days passed: 6 offered (CollectScience, ExplorationContract; 7 in an earlier
  run), none naming a pool body. The home guards' lists hold no pool body.

### Step 8: exit tests
`tools/ingame/p4exit.py`, results in `docs/p4-results.md`.
- **The round trip:** home → A (jump) → B (cruise) → home (jump). Left behind: a probe in orbit and a rover landed in A,
  a crewed lander landed in B. Then back to A and to B: each vessel where it was (landed height within 10 cm, all
  parts), crew Assigned throughout, nothing duplicated.
- **Saves:** a save and reload taken between systems, then "Finish the trip"; F9 to a pre-trip and a post-trip
  quicksave; revert unavailable after arrival; main-menu reload after each leg.
- **Career:** the round trip in a career copy, with the step 7 checks.
- **Repetition:** 20 trips between two large generated systems. Memory growth no larger than stock's per scene change
  (the P3 budget); no exceptions; no PQS restarts.
- **Regression:** the M1 `/swap` A→B→A, `p5step7c.py` (loading from the map), a `p3soak.py` subset, `step7land.py`.
- **Budgets:**
  - main-thread time of the transaction, without the two scene loads, ≤ 1 s for a p99 F/G/K system (the P3 re-skin is
    525 ms at p99);
  - the whole trip ≤ 6 s on the test machine;
  - the Travel tab costs nothing per frame when nothing changes (signature-driven re-render).

**Built (2026-12-08, branch `p4-travel`).**
- **`tools/ingame/p4exit.py`:** `setup` (`pgexit`, a fresh copy of `pgtravel`), `pick` (A and B: the nearest stars with a
  solid body to land on), `round`, `saves` (p4step4's `quick`), `gap` (O19d), `repeat` (20 re-skins by the soft reload),
  `repeatscene` (20 in scene), `budgets`, `career` (`pgexitcareer`, a fresh copy of `pgcareer`), `m1swap`.
  "A save between systems, then Finish the trip" no longer applies: since step 4 no save is ever between systems.
  `p5step7c.py` is retired; `dpool.py load map` is its regression.
- **Fix:** an arrival by the soft reload fired `onVesselSOIChanged` with from == to, and stock's `CelestialBodyEscape`
  then paid a World First "Escape <destination star>" and wrote it into the crew's flight logs. The arrival now fires the
  real change, from the hop's Kerbol orbit to the destination's star (`Swap/TravelTransaction.cs`).
- **Dev:** vessel rows carry `lat`, `lon`, `alt` and `partCount`; teleport shape `gap` (a straight pass across a
  ProxyStar's SOI, inbound on a Kerbol path or outbound from inside); the Travel tab's cost counters (`rebuilds`,
  `polls`, Poll time) in `GET /travel/ui`, reset by `{resetStats: true}`.
- `p4step2.py`'s home check records a home vessel that enters a loaded star's sphere during a skip (O19d) instead of
  failing.

**In game (2026-12-08, Almost-Stock): results in `docs/p4-results.md`.** The round trip, the saves, the gap crossing,
the career run (after the fix) and the M1 swap pass every check; all 50 re-skin trips across the cases passed the full
trip check. Open: the reload trips keep about 12 MB of Mono heap each (the departing scene's traveller is never collected;
no managed holder found, as in step 2), and the transaction's main-thread time is over 1 s because of stock's two saves
(the re-skin itself is 0.4–0.7 s).

### Step 9 (optional): warp drives
Owner requirement (2026-12-04): "with support for warpdrives if possible". After steps 1–8 work. The facts below come
from reading each mod's public source at its current head (2026-12-04); none was run in game, so all behaviour is
UNVERIFIED in our setup. File:line refers to each repo.

**What exists for KSP 1.12:**

| Mod | Licence | Latest | How it moves a vessel | Notes for us |
|---|---|---|---|---|
| Blueshift (Angel-125/Blueshift) | GPLv3 (Readme.txt), art all rights reserved | v1.19.1, 2026-10-25, KSP 1.12.5 | Normal time: moves the ship each frame with `Vessel.SetPosition` or `FloatingOrigin.SetOutOfFrameOffset` (`WarpTech/WBIWarpEngine.cs:2236-2263`). Rails warp: adds `warpSpeed`·c to the orbital velocity with `Orbit.UpdateFromStateVectors` between `GoOnRails`/`GoOffRails` (`:2188-2206`), removed on unlock (`:2166-2186`). Jump gates teleport to a destination gate vessel with `SetShipOrbitRendezvous` (`JumpTech/WBIJumpGate.cs:557-565`). | Has "Planetary / Interplanetary / Interstellar" zones from its own per-star "solar SOI", computed once per scene in `BlueshiftScenario.OnAwake` (`SettingsAndScenario/BlueshiftScenario.cs:246-280`, 867-880, 1578-1660). A star is `isStar` or has a `SunShaderController` (`:887-913`); no Kopernicus needed. Public static events `onWarpEngineStart/Shutdown/Flameout/UnFlameout` (`WBIWarpEngine.cs:107-123`). The locked cruise is a plain field (`:491`), not saved: a save taken while locked keeps the light-speed velocity in the orbit (inferred). |
| USI Alcubierre Drive (UmbraSpaceIndustries/WarpDrive) | code GPLv3, assets all rights reserved | v112.0.1, 2022-05-29, KSP 1.12.3 | Shifts only the active vessel with `FloatingOrigin.SetOutOfFrameOffset` in `FixedUpdate`, up to 6 c (`Source/WarpEngine/USI_ModuleWarpEngine.cs:291-406`, 388); never edits the orbit. | Its gravity brake walks the parent chain to `FlightGlobals.Bodies[0]` (`USI_ModuleWarpEngine.cs:272-289`): Kerbol must stay index 0, which it does. Readable: `IsDeployed`, a `status` string. No events. |
| KSP Interstellar Extended, Alcubierre drive (sswelm/KSP-Interstellar-Extended) | custom "KSP Interstellar License" (attribution, ship the source) | v1.29.6, KSP ≥ 1.8.1 | Adds heading·c·factor to the orbital velocity on rails (`FNPlugin/Propulsion/AlcubierreDrive.cs:457-466`, research 09 §3.1); the warp vector is saved and restored (`:31`, `:885`). Drops out near bodies and in atmospheres (`:1586-1607`). | The class is `internal`: found by name only. Knows stars only through Kopernicus configs or `Planetarium.fetch.Sun` (`FNPlugin/Resources/Kopernicus.cs:95-217`), so `PGSlot00` is not a star to it (harmless, per the source). Readable: `IsEnabled`, `warpEngineThrottle`; callable: `DeactivateWarpDrive()`. |
| ESLD Jump Beacons (linuxgurugamer/ESLDBeacons) | GPL-2.0 | v1.4.0, KSP 1.11.1–1.12.9 | Teleports to a beacon vessel: new orbit by `UpdateFromStateVectors`, then fires `onVesselSOIChanged` (`Source/ESLDBeacon.cs:297-354`). | Reaches only beacons in the loaded body tree. |
| FTL Drive Continued (linuxgurugamer/FTLDriveContinued) | CC BY-NC-SA 3.0 | 0.2.5.4, 2025-09-11, KSP 1.12.4 | Copies a beacon vessel's orbit with a lead time, then fires `onVesselSOIChanged` (`VesselExt.cs:28-72`). | Same. |

None of them can reach a system that is not loaded: each moves the vessel inside KSP's one body tree. They can cross
the 1e13 m between Kerbol and the loaded system, which is a stand-in for light-years.

**What support means here (proposal):**
1. **Detection, soft only.** At the main menu, look for the types by name in the loaded assemblies
   (`Blueshift.WBIWarpEngine`, `WarpEngine.USI_ModuleWarpEngine`, `FNPlugin.Propulsion.AlcubierreDrive`). No reference,
   no hard dependency, no copied code; each adapter turns itself off on the first reflection failure and logs once.
2. **Safety row in the gate:** "Warp drive off", shown only when a supported drive is fitted. Every drive on the
   traveller must be disengaged and time warp at 1× before Engage: Blueshift's locked cruise would be saved inside the
   orbit, and KSPIE would re-apply its saved warp vector after we rewrite the orbit. KSPIE's `DeactivateWarpDrive()`
   can be the row's fix button.
3. **The drive sets the cruise speed.** With a fitted, working drive, the trip's cruise speed is the drive's top speed
   in c instead of O1: Blueshift's engine speed, USI's warp factor, KSPIE's selected factor (which field gives the top
   speed is UNVERIFIED per mod). A drive makes trips shorter; that is its point.
4. **Leaving with a drive.** A warp drive reaches `R_exit` in minutes, but after it stops the vessel may be bound and
   falling back. With a supported drive fitted, the cruise row passes on position alone (beyond `R_exit`), whatever the
   direction of motion.
5. **Crossing the gap without the Travel tab.** A drive or a beacon can carry a vessel from Kerbol's SOI into the
   loaded system's (or back) in hours of game time. Detected through `onVesselSOIChanged` (stock fires it; ESLD and FTL
   fire it too) plus a check of the vessel's star. Options (O19d): allow it as is with a one-time notice; or count it as
   a trip and advance UT at the next Tracking Station visit; or refuse by stopping warp at the boundary.
6. **Blueshift's zones.** They are computed once per scene. Trips end with a flight scene load, so the zones follow the
   new system; map loads in the Tracking Station do not matter in flight. `PoolInjector` sets `isStar` on `PGSlot00`
   at injection (`Pool/PoolInjector.cs:257`), before any scenario wakes. To check: hidden slots must not enlarge a
   star's zone (they are taken out of `orbitingBodies` when hidden; how Blueshift walks the tree is UNVERIFIED).
   Blueshift's alien gates (off by default) spawn at every star's outermost planet: around pool slots they will be
   parked with their system like any vessel.
- **In game:** a fresh test install per drive mod ("Travel-Blueshift" first), as the looks phase does for visual mods:
  the gate row, the cruise speed taken from the drive, leaving a star by warp, a crossing of the gap with each option of
  O19d, a save and reload with the drive engaged and disengaged.

**Owner questions (O19):**
- **a.** Which mod first. Recommendation: Blueshift (maintained, KSP 1.12.5, star-system aware, has events); KSPIE
  second.
- **b.** Does the drive replace O1's cruise speed? Recommendation: yes.
- **c.** Does a trip drain the drive's resource per light-year? Recommendation: not in v1 (time only).
- **d.** Crossing the gap without the Travel tab (point 5). **Decided (owner, 2026-12-08): allowed, with no notice.**
  Checked in step 8 (`p4exit.py gap`): a vessel that flies into a loaded star's sphere becomes a vessel of that system,
  and one that flies out becomes a home vessel. The owner wants flying (with rockets and warp drives) to be the main way
  to travel, to unloaded stars too, with maneuver help, and Jump and Cruise re-themed later as wormholes and anomalies:
  that work, including the warning when another star is loaded into a group a vessel is flying to, is in
  `docs/flying-plan.md`, after step 8.

### Step 10 (optional): leaving the mod safely
M1 open problem 2: without the mod, a save with pool vessels throws in `OrbitSnapshot.Load` and loses them. The
roadmap lists an "uninstall tool".
- Proposal: an action that writes a copy of the save without pool vessels in `FLIGHTSTATE` (they stay inside the
  `GalaxyScenario` node, which stock keeps), with their crew marked away. Loading that copy without the mod is clean;
  loading it again with the mod puts everything back.
- Owner decision: build it in P4, or leave it to P7 (release).

## Test strategy
- **Core (`dotnet test`, .NET and Mono):** every new type in steps 1 and 6 with unit tests, as the 37 existing travel
  tests do: trip kinds, ORBIT values round trips, the exit rule, clearance, the traveller format, warnings text,
  departure and ejection burns against hand-computed values, planet targeting.
- **In game:** one script per step (`tools/ingame/p4step0.py` … `p4step7.py`, `p4exit.py`) in the style of
  `p5step7c.py`: a results JSON and screenshots in `PG_TEST_OUT`, dev routes from `Dev/TravelProbe.cs`, saves copied
  from `pgtest`, never the owner's.
- **What each trip check reads:** the traveller's pid and persistentId, `REF`/`PG_BODY`, orbit elements against the
  plan, UT, parked counts per system, the roster, exceptions and PQS restarts in `KSP.log`.
- **Landed and orbital round trips** reuse P3's landing helper (`/land-on-planet-slot`) and its height checks.
- **Save and load mid-trip** use fault injection (`/travel/fail`) and a quit after the commit.
- **Not automatable:** keyboard and mouse wheel (as in P5); the owner's playtest covers flying the departure burn.
- KSP is never built into while it runs, and the owner is asked before a running instance is restarted.

## Working alongside the visuals workstream
The looks phase (shaders, terrain, EVE, Scatterer) can continue while P4 is built.
- **P4 only touches:** `Core/Travel/`, `tests/.../Travel/`, `Persistence/` (traveller store, `AwayCrew`),
  `Swap/TravelTransaction.cs` (new) and the helpers moved out of `SwapTransaction.cs`, `Navigation.cs`,
  `GalaxyScenario.cs` (the `TRAVELLER` node), `UI/Panels/TravelPanel.cs` and a new confirm window, `Dev/TravelProbe.cs`
  (new), `tools/ingame/p4*.py`.
- **The visuals work touches:** `Core/Surface/`, `Core/Ksp/` mapping and looks, `Pool/` (reskinner, scaled looks,
  terrain, clouds), `Compat/`, `Rendering/`, `unity/PGShaders/`, the golden file.
- **Shared points, with a rule each:**
  - `SkinApplier.Apply` is the one entry for a re-skin. P4 calls it and does not change it. The visual mods' hooks
    (`Compat/ScattererAtmo` off in the Tracking Station, `Compat/EveClouds` fed from `ScaledLooks` after a re-skin) keep
    working for trips, because trips re-skin in the Tracking Station as map loads do.
  - `GalaxyScenario.cs`: P4 adds one node and its load and save calls; visuals should not need to edit it.
  - `AgentBridgeHost.cs`: P4 adds one call to the dispatch chain (`AgentBridgeHost.cs:46`); merge by hand if both add one.
  - `SurfacePins` and `SurfaceGenerator.Version`: terrain bumps must keep pinning parked systems, which P4's landed
    round trips rely on.
  - `KspMapper.Version` bumps change generated specs; a traveller re-plans its arrival from the live star at insertion
    (step 2), so a bump between departure and arrival does not break it.
- Steps 1 and 6's Core work can start at once. Steps 2–5 need the Almost-Stock instance, shared with the visuals tests:
  agree on time slots, since only one KSP runs at a time.

## Owner input
The decision tables above list every question with a default. Each default is a constant or a setting, easy to change:
- D1–D3 and O9 before step 1;
- O1–O8 and O10 before step 5;
- O11–O15 before step 7;
- O16–O18 before step 5 or 6;
- O19 before step 9; step 10 whenever.

## Not in P4
- Swapping systems in flight, and in-flight teleports (deferred; research 09 §6 "fallback").
- More than one traveller at a time; vessels other than the active one travelling; carrying a formation along.
- Stars moving over time (positions are static; research 09 §8).
- Contracts in foreign systems; asteroids and comets in foreign systems.
- Binary-star flux; making the home system poolable.
- Principia and Kopernicus (refused, as before).
