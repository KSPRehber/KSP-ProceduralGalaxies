# M1 results: first local run (2026-11-30)

First run of `docs/m1-test-plan.md` on a real game. Driven by the KSP Agent Bridge (a separate dev tool) through new
dev-only `pg` routes (`src/ProceduralGalaxies/Dev/AgentBridgeHost.cs`), with screenshots for the visual checks.

**Verdict: no kill or pivot signal.** Pool injection, re-skin, parking and the A→B→A swap all work. The skin is
applied before the scene's vessels are created. Re-skin costs a few hundred ms. The memory growth seen over swaps is
stock KSP's, not the mod's. The run found and fixed three bugs. It confirmed two open problems: parked crew respawn
(since fixed) and what happens to a save when the mod is removed (needs a design decision).

## Setup

- KSP 1.12.5 (Windows build under Proton 11.0, 1920×1080 window): Squad, SquadExpansion, Harmony 2.2.1, this mod, and
  the agent bridge. No KSPCommunityFixes, Kopernicus or Principia.
- Saves: `pgtest` (sandbox, seed `Kerbal`), `pgtest2` (second save, used for the save-switch test), `pgbase` (made
  without the mod), `pgtest-nomod` (copy of `pgtest` for the removal test).

## Results by test plan section

### §1 Startup and injection: pass
- `PGSlot00` (ProxyStar, Sun clone) is index 17 and `PGSlot01` (Duna clone) is index 18, straight after the 17 stock
  bodies. The indices were the same on all five launches.
- `Planetarium.fetch.Sun` is still Kerbol (`Sun`).
- Mod cost at startup: prefab injection 5.8 ms, `OnPSystemReady` fix-up 9.9 ms. Stock's PSystemSpawn → OnPSystemReady
  is 360–510 ms. KSPCommunityFixes was not installed, so there is no KSPCF timing comparison.
- No exceptions after the fixes below.

### §2 Hidden slots soak: pass for what was run
- Clean, with both slots hidden throughout: Tracking Station, VAB, SPH, Space Center, launch, flight, F5, F9, main
  menu, reload. 13 steps, 0 exceptions.
- Hidden slots are not map-view targets; live slots are.
- Asteroids spawned during warps.
- **Not run:** R&D, Mission Control (needs a career save for contract offers), Astronaut Complex, map view visuals.

### §3 Galaxy creation: pass
- The setup window opens on the first Space Center visit.
- "Later" closes it, and it comes back on the next visit.
- Typing `Kerbal` previews `92678FBC1719A9CB`. "Create galaxy" writes `seed`, `densityPerMille = 1000` and
  `poolVersion = 1` to `persistent.sfs`.
- **Not run:** a new game with "Choose the galaxy seed" off.

### §4 The swap: pass (orbiting); landed not run
- A→B→A finished in 3.8 s, 25 times in a row. The traveller comes back each time with the same `pid`, `persistentId`,
  body and orbit, and revert to launch is blocked afterwards.
- Every step is logged with its time. Typical swap: save 22 ms, Tracking Station load 1.6 s, park 5 ms, skin B 134 ms,
  skin back to A 131 ms, restore 11 ms, flight load 1.6 s.
- The stored A values round-trip bit-exactly and match regeneration.
- **Fresh session, main-menu load with a vessel orbiting the planet slot:** the skin is re-applied (282 ms) and the
  vessel stays in orbit with the exact saved SMA. This needed the stamping fix (Bug 3).
- **Crewed vessel:** the parked-crew problem was confirmed, then fixed; see Open problem 1.
- **Not run:** a vessel landed on the planet slot. There is no tooling yet to land one.

### §5 Lifecycle: pass, except removing the mod
- Load from the main menu after a swap: same skin.
- Load a different save whose pool shows another system, then back: the vessels keep their system's identity
  ("2 confirmed, 0 parked").
- F9 across a pool change, both directions:
  - Quicksave at A, switch the pool to Naevex, quickload: A comes back with its vessels in orbit.
  - Quicksave at Naevex, switch back to A, quickload: Naevex comes back with A's vessels parked.
- A save made without the mod loads with it: no exceptions, the setup window appears, vessels get `stock/` stamps.
- **A save made with the mod does not fail safely without it.** See Open problem 2.

### §6 Measurements

**Event order per scene load** (same in Space Center, Tracking Station and flight; from `[PG event]` lines):
1. `onProtoVesselLoad` × every vessel. These fire at the start of the `ProtoVessel(ConfigNode, Game)` constructor,
   before any field is read, so they log as "Unnamed Vessel (pid 0)".
2. `onGameStateCreated`
3. `GalaxyScenario.OnLoad`: the skin is applied here.
4. `onProtoVesselLoad` × every vessel, from `ProtoVessel.Load`, with a null node. This is where `Vessel` objects are
   created and orbits are bound to bodies.
5. `onGameStateLoad`
6. `onLevelWasLoaded`
7. `onLevelWasLoadedGUIReady`

The skin is in place before vessels are bound to bodies, so the `Game(ConfigNode)` postfix pivot is not needed.

**M1 cost:**
- `RebuildSphere`: 3.3–8.2 ms per planet slot.
- Scaled mesh (16 131 vertices): 267 ms the first time in a session, 122 ms after that.
- Whole system: 130–280 ms.

**Memory** (managed heap after a forced GC, MB per cycle):

| Cycle | Mono heap | Unity native |
|---|---|---|
| A→B→A swap (20 cycles) | +20.7 | +0.5 |
| Park/restore only | +21.1 | +0.2 |
| Plain flight → Tracking Station → flight, mod idle | +19.3 | +0.4 |
| Same plain round trip, **stock (mod removed)**, save `pgbase` | +18.4 | +4.7 |
| Same plain round trip, mod installed, same save `pgbase` | +18.3 | +4.6 |

The growth is stock's scene-change leak (KSPCommunityFixes has a patch aimed at it). Re-skinning adds nothing
measurable. Unity native memory stays flat, so meshes and textures are freed.

**Orbit drift:** SMA drops by about 1.2 cm per scene round trip at 408 km. This is the same with a plain round trip, so
it comes from stock's reload, not from the swap.

**Stock code answers** (ILSpy on `Assembly-CSharp.dll`):
- **`FlightIntegrator.sunBody`** is set only in `FlightIntegrator.Setup()`: `Planetarium.fetch.Sun`, or
  `FlightGlobals.Bodies[0]` if there is none. `Setup()` runs from `OnStart`, from `OnLoadVessel`, and from
  `FixedUpdate`/`Update` while `setupRun` is false.
- **Solar panels read `Planetarium.fetch.Sun`.** `ModuleDeployablePart.OnStart` sets
  `trackingBody = Planetarium.fetch.Sun` (default `TrackingMode.SUN`), once per start. Changing the sun later does not
  move existing panels (M2).
- **Stock sorts bodies by `flightGlobalsIndex`.** `PSystemManager.PostSetup()` sorts `localBodies` (by `bodyName`
  where the index is -1), then fills `FlightGlobals.Bodies` in that order.
- **`PSystemManager.localBodies` and `FlightGlobals.Bodies` are separate lists** with the same contents and order after
  `PostSetup`. The pool is added to the prefab before either is built, so both get it.

### §7 Physics safety checks: not run
- `PreciseFloatingOrigin` redirected one `SetOffset` call in each of its five targets. It corrects the Tracking Station
  and flight origin by about 259 km when the focus is near the ProxyStar (1e13 m from Kerbol).
- **Not run:** landing on the planet slot, and the Kerbin surface → orbit → surface floating-origin check.

### §8 Navigator panels: not run
Not run beyond the galaxy setup window. The toolbar button appears in the Space Center and in flight. The setup window
has about 60 px of empty space under its buttons (a `UI-VERIFY` candidate).

## Bugs found and fixed

1. **Static `GameEvents` handlers were never subscribed.**
   - Cause: KSP's `EvtDelegate` constructor reads `evt.Target.GetType()`, so `Add(staticMethod)` throws
     `NullReferenceException`.
   - Effect: the event-order probe and VBID stamping (`onProtoVesselSave`/`onProtoVesselLoad`) were off, with three
     exceptions at startup.
   - Fix: the handlers are now instance methods (`EventOrderProbe`) or bound to an instance (`VbidStamping.Sink`).
     CLAUDE.md has a new rule for this.
2. **The map view zoomed out less than stock when every slot was hidden.**
   - Cause: `RecomputeMapLimits` set 3 × Eeloo's apoapsis = 5.7e7, under stock's 1e8.
   - Fix: it now never goes below the first value it sees.
3. **Saves written before the save's own scenario loaded took body identities from the wrong pool.**
   - When this happens: stock's main-menu load writes `persistent.sfs` before `Game.Start()`, F9 saves the quickloaded
     game, and revert backups save copies.
   - Effect: in a fresh session the hidden slot made `Stamp()` drop `PG_BODY`, which was seen on disk. If the pool
     still showed another save's system, `Stamp()` would write that system's VBID, and Reconcile would park the vessel
     under the wrong system.
   - Fix: a Harmony prefix and finalizer on `Game.Save(ConfigNode)` record the game being saved. `GalaxyScenario`
     records the game it loaded for. When the two differ, or the slot is hidden, a pool vessel keeps the stamp it was
     loaded with, provided that stamp names the same slot.
   - Verified: fresh-session load, different-save round trip, and F9 in both directions.

## Open problems (decisions for the owner)

1. **Parked crew respawn** (the review finding). Confirmed, then fixed.
   - **The problem:** stock's `KerbalRoster.ValidateAssignments` runs on every `Game.Updated()` (each save). It marked a
     kerbal aboard a parked vessel `Missing` with a 2000 s respawn time. After that time, the first Space Center visit
     made them `Available` while still aboard the vessel, free to fly another ship and be duplicated on restore. With
     respawn off, stock would have killed them instead.
   - **The fix** (`Persistence/AwayCrew.cs`) follows research 03 §6 and the summary's "away crew": a Harmony postfix on
     `ValidateAssignments` keeps kerbals aboard parked vessels `Assigned`. The away list comes from the live scenario's
     parked vessels, or from the save's own `GalaxyScenario` node when the live scenario belongs to another game.
   - **Why not the test plan's alternative** (taking parked crew out of the roster): this way they keep their logs and
     XP, no name can be reused while they are away, and without the mod stock's own missing/respawn rule brings them
     home.
   - **Known gap:** the Astronaut Complex builds its Assigned list from vessels in the flight state, so away crew are
     counted on that tab but not listed.
   - **Verified in game:** Jeb stays `Assigned` when parked, after an in-scene save, after a reload from the main menu,
     past the respawn time, at the Space Center, restored aboard his vessel, and through a crewed A→B→A swap.
2. **Removing the mod breaks the save and deletes foreign-system vessels.**
   - Without the mod, loading a modded save throws `ArgumentOutOfRangeException` in `OrbitSnapshot.Load` (REF 18 with
     only 17 bodies). Half-loaded vessels then throw `NullReferenceException` every frame (about 3 000 within seconds,
     from `Vessel.FixedUpdate` and CommNet).
   - Saving then deletes those vessels from the file, and every `PG_BODY` stamp is lost. Nothing is moved to a wrong
     body, and KSP gives no warning.
   - Stock keeps the `GalaxyScenario` node, so anything stored there survives. Storing every pool vessel in the
     scenario on save (parked form), and restoring on load, would make removal lose nothing.
3. **Stock Maneuver Planner throws on single-planet systems.**
   - `TransferTypeSimple.SetupCBNames` indexes `cbItems[0]` on an empty list when the vessel's body has no moons, a
     star parent, and no siblings. M1's test systems are exactly that.
   - It needs a small Harmony guard before players meet one-planet systems.
4. **The vessel in orbit around the planet slot rendered very dark.** It may be on the night side; star lighting is M2
   work.

## M1-VERIFY notes this run answers

- `EventOrderProbe` (onProtoVesselLoad inside the constructor): yes, at its start.
- `VbidStamping` (event before or after the constructor reads ORBIT): before. Rewriting the node is what takes effect.
- `PoolInjector` (stock sorts by flightGlobalsIndex): yes (`PSystemManager.PostSetup`).
- `EventOrderProbePSystemHook` (PSystemManager.Instance at PSystemSpawn Awake): set.
- `SwapTransaction`, all confirmed over 25 swaps without exceptions from listeners:
  - Two frames after GUI-ready are enough.
  - `SetRate(0, true)` before saving works.
  - `StartAndFocusVessel` index matches.
  - SOI-changed listeners accept from == to.
  - Revert flags stay blocked.
- `SwapDebugWindow.PutInSlotOrbit` (`SetShipOrbit` on a pool body): works, no Kraken.

The notes in the source still say M1-VERIFY; update them once these answers are accepted.

## How to rerun

1. Build with the dev routes. `PGAgentBridge=true` in `src/ProceduralGalaxies/ProceduralGalaxies.csproj.user`
   (git-ignored) compiles `Dev/AgentBridgeHost.cs`. CI and release builds leave it out.
2. Install the KSP Agent Bridge in the same test game. It finds the routes by reflection.
3. Drive the routes:
   - `GET /kab/ext/pg/status`: pool, slots, galaxy, swap step, active vessel, crew roster, memory.
   - `POST /galaxy`, `/materialize`, `/park`, `/restore`, `/orbit-planet-slot`, `/swap {mode}`, `/gc`.

Bridge routes added for this run: `actions/new-game`, `actions/ui-type`, `memory`.
