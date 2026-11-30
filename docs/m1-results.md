# M1 results: first local run (2026-11-30)

First run of `docs/m1-test-plan.md` on a real game. Driven by the KSP Agent Bridge (a separate dev tool) through new
dev-only `pg` routes (`src/ProceduralGalaxies/Dev/AgentBridgeHost.cs`), with screenshots for the visual checks.

**Verdict: no kill or pivot signal.** Pool injection, re-skin, parking and the A→B→A swap all work. The skin is
applied before the scene's vessels are created. Re-skin costs a few hundred ms. The memory growth seen over swaps is
stock KSP's, not the mod's. The run found and fixed six bugs, including two that destroyed vessels landed on a pool
body. It confirmed two open problems: parked crew respawn (since fixed) and what happens to a save when the mod is
removed (needs a design decision). Later testing found three more
terrain and floating-origin bugs (7–9), also fixed.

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

### §4 The swap: pass
- A→B→A finished in 3.8 s, 25 times in a row. The traveller comes back each time with the same `pid`, `persistentId`,
  body and orbit, and revert to launch is blocked afterwards.
- Every step is logged with its time. Typical swap: save 22 ms, Tracking Station load 1.6 s, park 5 ms, skin B 134 ms,
  skin back to A 131 ms, restore 11 ms, flight load 1.6 s.
- The stored A values round-trip bit-exactly and match regeneration.
- **Fresh session, main-menu load with a vessel orbiting the planet slot:** the skin is re-applied (282 ms) and the
  vessel stays in orbit with the exact saved SMA. This needed the stamping fix (Bug 3).
- **Crewed vessel:** the parked-crew problem was confirmed, then fixed; see Open problem 1.
- **Landed vessels** (needed Bugs 4 and 5), put down with the cheat menu's Set Position (new dev route
  `land-on-planet-slot`):
  - A wheeled rover (*Bug-E Buggy*) and a lander on its legs (*Super-Heavy Lander*), each through an A→B→A swap
    started from an orbiting vessel. Afterwards both are LANDED in the same spot (altitude within 9 cm), with every
    part, and nothing in the log.
  - The same two through main-menu reloads: steady height above the terrain (0.9 m and 1.4 m), no lost parts.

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

### §7 Physics safety checks: pass
- `PreciseFloatingOrigin` redirects one `SetOffset` call in each of its targets. It corrects the Tracking Station and
  flight origin by 250–570 km when the focus is near the ProxyStar (1e13 m from Kerbol). After every flight start the
  focus vessel is 0–5 m from the world origin.
- **Landing on the planet slot:**
  - Wheels and legs do not sink.
  - The rover and the lander settle and stay at a constant height above the terrain over 50 s.
  - The far-collider guard leaves the slot's colliders on.
- **Kerbin powered ascent** (Kerbal X, 90 s to 34 km): the floating origin follows the vessel as in stock, with no
  altitude jumps and no exceptions.
- **Not run:** the descent back to Kerbin's surface.

### §8 Navigator panels: pass for what the bridge can drive
- **Toolbar:** the button is present in the Space Center, the Tracking Station and flight. Opening the navigator was
  tested in the Space Center and the Tracking Station. After 10 Space Center ↔ Tracking Station changes there is still
  exactly one button, and the open navigator stays open.
- **Galaxy tab** (sector 417.0.0, Glira Arm, 1,656 stars):
  - Search works by number (`522` → #522 and #1522) and by `#17`, and "0 of 1,656 stars" shows for no match.
  - Class chips are multi-select toggles with correct counts (A 26, M 735, BD 625, All 1,656).
  - Sorting by distance, mass (O stars first) and name works.
- **Search jumps:** a typed catalogue name, VBID or sector `x.y.z` is a jump target that acts on Enter (ui-design §5.2).
  The field accepts Enter only when `Input.GetKeyDown(Return)` is true that frame, so the bridge cannot press it.
  **Check by hand:** type a sector or VBID and press Enter.
- **Detail pane:** class badge, catalogue name, display name with Rename, Favorite toggle, distance and velocity,
  physical data, galactic orbit, and the VBID with Copy.
- **Favorites tab:** groups by sector ("SECTOR 417.0.0", 1 saved).
- **Settings tab:** seed locked with the reason given, star density, live update rate, "Favorites first", and the mod,
  generator and pool versions.
- **System and Travel tabs:** placeholders ("Coming in a later milestone").
- **Not run:**
  - scrollbar drag and scrolling a ~20 000-star sector (no scroll route in the bridge);
  - frame time under live updates;
  - rename surviving a save/reload;
  - a favorite on a star removed by a lower density;
  - the update-rate setting across sessions;
  - input locks after F2.
- **Layout notes (`UI-VERIFY` candidates):**
  - the setup window has about 60 px of empty space under its buttons;
  - in the Space Center the navigator covers KSP's top-left alarm and clock bar and the facility buttons on the left
    edge.
- **Data:** an A-class star (#522, 1.86 Msun) shows **Luminosity 0.0005 Lsun** and 7,860 K.
  - Cause: its generated system's primary has evolved into a white dwarf (`StellarModel.Evolve`), while the badge and
    mass come from the main-sequence catalogue class. `SpectralClass` notes that remnants and giants come later (P3).
  - The pane mixes the two. How remnants are presented is a design choice.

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
4. **A pool body's terrain never came up for a vessel arriving on it, so landed vessels fell through it.**
   - Cause, part 1: stock fills `PSystemSetup.pqsArray` once, at startup, with `FindObjectsOfType`, which skips
     inactive objects, and the slots are hidden by then. Every scene start runs `SetPQSActive` over that array:
     `ForceStart` for the vessel's body, `ResetAndWait` for the rest. The slots never got either, so their terrain
     appeared only by accident.
   - Cause, part 2: `BuildScaledMesh` evaluates heights with `StartUpSphere()` (a forced start), then called
     `DeactivateSphere()`. That was a no-op, which left the sphere alive with no quads. `ActivateSphere` builds quads
     only for a sphere that is not alive, so the next activation threw `NullReferenceException` in `PQS.SetVisible`.
   - Effect: a vessel landed on the slot "crashed through terrain" when flight started on it (seen after a swap).
     After fixing only part 2, the sphere was never activated at all, and a fresh landing fell through with no error.
   - Fix: `Show`/`Hide` add the slot's spheres to `pqsArray` and take them out. `BuildScaledMesh` ends with
     `ResetAndWait()`, as stock leaves every body that is not the vessel's.
5. **Stock's in-scene teleports left the floating origin 200–270 km off near a pool body.**
   - Cause: `FlightGlobals.PostOrbitSet` (the end of `SetShipOrbit` and `SetVesselPosition`, the Alt+F12 cheat menu's
     Set Orbit and Set Position) resets the origin to the vessel's float `transform.position`. At 1e13 m that is
     hundreds of km off.
   - Effect: in orbit stock re-centres at once. Near the ground Krakensbane does not let the origin move, so a vessel
     set down on the slot stayed 267 km from the world origin (measured).
     - Meshes snapped to a ~3 cm grid, so small parts (ladder rungs, handles, hatch rings) looked jagged.
     - Physics ran on the same grid, and a rover wheel broke on its first unpack.
     - A reload fixed it, because the flight-start correction then applied.
   - Fix: a transpiler on `PostOrbitSet` points that `SetOffset` call at the double-precision position from the orbit
     driver, which `PostOrbitSet` has just updated. Measured after the fix: 2–13 m from the origin.
6. **Stock Maneuver Planner threw on single-planet systems** (formerly Open problem 3).
   - `TransferTypeSimple.SetupCBNames` read `cbItems[0]` from an empty list when the vessel's body has no moons, a star
     parent, and no siblings. M1's test systems are exactly that.
   - Fix (`StockFixes/ManeuverPlannerLoneBody.cs`): a prefix gives the planner an empty target list instead.
     Afterwards it opens and says "Calculation Failed. Please make another set of selections.", with no exceptions on
     flight start or when opening it.
   - A second prefix covers `CalculationComplete`, which dereferences the target unchecked: a calculation still running
     when the vessel switches to such a planet ends in stock's "calculation failed" branch (found in code review).

7. **Pool slots lost their terrain-detail preset.**
   - Cause: stock looks presets up by the PQS GameObject's name, and slots are renamed clones. The log showed "Cannot
     find preset 'High' for pqs 'PGSlot01'".
   - Fix: a prefix on `PQSCache.PQSGlobalPresetList.GetPreset` maps the slot name to its template's. The slot now has
     Duna's High preset (`maxLevel` 9, `minDetailDistance` 8).
8. **Terrain texture smeared into radial streaks after loading near a pool planet**, until map view was toggled
   (reported in game).
   - Cause: `FloatingOrigin.SetOffset` adds every shift to `TerrainShaderOffset`, which the terrain shader reads as a
     float, and stock zeroes it only on level load, camera change and map exit.
   - Fix: origin corrections over 100 km now reset it, as map exit does. It reads 0 after flight start and after a
     teleport.
9. **A landed focus vessel's orbit position is stale at flight start.**
   - Measured: 600 km off for a rover on Kerbin's runway, where the plausibility check caught it. Near the ProxyStar
     the check's tolerance (~1e9 m) would have accepted it.
   - Fix: landed, splashed and pre-launch focus vessels now use their saved latitude, longitude and altitude
     (`GetWorldSurfacePosition`). Result: 0.2–5 m from the world origin on Kerbin and on the pool planet.

**Terrain seam (not a mod bug, ~70% confidence).** A thin crack across the terrain near (0, 0) on the pool planet
sits on the equator and the 0° meridian. Those are edges between root-quad children at every subdivision level,
where stock KSP has long-known seams (Squad bug tracker #13213 and #13744). Every dev landing went to (0, 0); the
default spot is now (7, 23). Not confirmed against stock Duna yet: set a rover down at (0, 0) on Duna with Alt+F12
and look.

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
3. **Stock Maneuver Planner throws on single-planet systems.** Fixed; see Bug 6.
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
- `BodyReskinner.BuildScaledMesh` ("DeactivateSphere afterwards is harmless"): wrong; see Bug 4.
- `BodyReskinner.ApplyPqs` (RebuildSphere on a sphere that is not active only resets it): true, but nothing started it
  again until the slot was added to `pqsArray` (Bug 4).

These are now marked "Verified in M1" in the source, with the evidence, along with a few more the later tests
answered: the floating-origin notes (one, that a landed vessel's orbit position is current at flight start, turned out
wrong: see Bug 9), the scheduling and revert notes in `SwapTransaction`, `ProtoVessel.Save`/`Load`
in `VesselParking` (`Load` does not add the proto to the flight state), stock not re-adding hidden bodies to map
lists, and `resetTimeWarpLimits`. 29 notes remain open, mostly contracts, CommNet and values M2 or later phases touch.

## How to rerun

1. Build with the dev routes. `PGAgentBridge=true` in `src/ProceduralGalaxies/ProceduralGalaxies.csproj.user`
   (git-ignored) compiles `Dev/AgentBridgeHost.cs`. CI and release builds leave it out.
2. Install the KSP Agent Bridge in the same test game. It finds the routes by reflection.
3. Drive the routes:
   - `GET /kab/ext/pg/status`: pool, slots, galaxy, swap step, active vessel, crew roster, memory.
   - `POST /galaxy`, `/materialize`, `/park`, `/restore`, `/orbit-planet-slot`,
     `/land-on-planet-slot {lat, lon, height}`, `/swap {mode}`, `/gc`.
   - The status also reports each slot's PQS state (`started`, `alive`, `active`, `quads`, `inPqsArray`) and the
     active vessel's `worldDistance` from Unity's origin.

Bridge routes added for this run: `actions/new-game`, `actions/ui-type`, `memory`.
