# P4 research: travel between star systems without leaving flight

Written for P4 (`docs/p4-plan.md`) after the owner answered D1 with "Try in-flight too". Sources: an ILSpy decompile
of the Almost-Stock KSP 1.12.5 `Assembly-CSharp.dll`, the repo at `p5-plan` 6d41747, and research 01, 02, 03, 09, 11,
15, 22, 98 with the M1, M2 and P3 results. Read-only research, 2026-12-04. Nothing was run in game for this report.

## Summary

(to be written)

## Sources and method

- **Stock code.** `Assembly-CSharp:File.cs:N` is line N of `ilspycmd -p` output of the Almost-Stock 1.12.5
  `Assembly-CSharp.dll` (not in the repo). The line numbers match `ilspycmd -t <Type>` output, the convention of the
  P4 plan (checked for `Planetarium`, `FlightGlobals`, `CommNet.CommNetBody` and the cheat menu's `SetOrbit`).
  Namespaced types sit in folders: `CommNet/CommNetBody.cs`, `KSP.UI.Screens.DebugToolbar.Screens.Cheats/SetOrbit.cs`.
  Decompiler noise (`switch (5) { case 0: continue; }`, `if (1 == 0)`) is ignored.
- **Our code** at `p5-plan` 6d41747: `src/ProceduralGalaxies/...`, cited `File.cs:N`.
- **Earlier research and results** are cited by section and are not re-derived.
- **Labels.**
  - **Verified (code):** read in the decompile or our source.
  - **Verified (game):** measured in an earlier phase (M1, M2, P3, P5), with the document cited.
  - **Inferred (code):** follows from the code with no other reading, but not seen in game.
  - **UNVERIFIED:** neither. Each one has a probe in §4.4.
- **Words.** As in the P4 plan: the *loaded system* is the generated system the pool shows (`GalaxyScenario.CurrentSystem`);
  the *vessel's system* is the system of the vessel's star; the *traveller* is the vessel making the trip. *L* is the
  loaded system, *G* another generated system, *home* is Kerbol's. *Insert* trips do not re-skin the pool (home → L,
  L → home); *re-skin* trips do (home → G, L → G). *Packed* means on rails.

## 1. Re-skinning the pool in flight while the active vessel is elsewhere

The question: with the active vessel in Kerbol's system (or anywhere outside the ProxyStar's SOI), can the pool be
re-skinned without leaving flight? Short answer: stock does nothing per frame that ties a re-skin to the Tracking
Station. Five things are set up only at scene start and need care, and parking needs one extra call in flight.

### 1.1 What stock does each frame to a body far from the active vessel

- **Bodies move by the clock, not by physics.** `Planetarium.FixedUpdate` adds `fixedDeltaTime × timeScale` to the
  clock and walks the body tree from the root (`Assembly-CSharp:Planetarium.cs:306-336`, `UpdateCBsRecursive`
  `:446`). The walk follows `orbitingBodies`, so a hidden slot (taken out of every `orbitingBodies` list by
  `BodyReskinner.Hide`, `BodyReskinner.cs:834`) is never updated.
- **`CelestialBody.CBUpdate` per body, every physics tick** (`Assembly-CSharp:CelestialBody.cs:909-1060`):
  - recomputes `gMagnitudeAtCenter`, `Mass` and `gravParameter` from `GeeASL` and `Radius` (`:913-915`);
  - sets the rotation from the clock (`:1000`, `:1016`);
  - places the body with `orbitDriver.UpdateOrbit()` (`:1037`).
  `CelestialBody` has no `Update` or `FixedUpdate` of its own. A body's `OrbitDriver` skips its own `FixedUpdate`
  (`QueuedUpdate`, set in `CelestialBody.Start`, `:779`; `Assembly-CSharp:OrbitDriver.cs:206`), so `CBUpdate` is
  the only thing that moves it.
- **PQS.** Every enabled sphere runs `Mod_OnSphereTransformUpdate` in `FixedUpdate`
  (`Assembly-CSharp:PQS.cs:2881-2886`). Its `Update` returns at once when the sphere is not alive (`:2888`). A far
  sphere is either reset and idle, or polled by a `ResetAndWait` coroutine (§1.2 item 4).
- **Scaled space and the map** place scaled bodies and orbit lines each frame from the body state. Nothing is cached
  per scene except the orbit renderers, which `MapView` creates in every map scene (flight included, research 07, and
  `BodyReskinner.cs:124-127`).
- **CommNet** moves each body's occluder every network update but keeps the radius it was built with (§1.5).
- **Every vessel's orbit driver, loaded or not, checks its SOI every tick.** In `UPDATE` mode (packed or unloaded)
  `UpdateOrbit` places the vessel from its orbit and calls `CheckDominantBody` (`Assembly-CSharp:OrbitDriver.cs:240-346`).
  `FlightGlobals.getMainBody` walks `orbitingBodies` down from `Bodies[0]` and returns the deepest body whose SOI holds
  the point (`Assembly-CSharp:FlightGlobals.cs:3305-3357`). A different answer triggers `RecalculateOrbit`
  (`OrbitDriver.cs:448-480`, `:728-800`).

So a re-skin changes inputs (radius, GM, orbits, SOI, tree) between two physics ticks, and the next tick recomputes
everything from them. The Tracking Station runs the same per-frame code; what it lacks is a loaded active vessel and
the flight-start set-up.

### 1.2 What in our re-skin path assumes the Tracking Station

| # | Where | What it assumes | In flight, with the vessel away | Care needed |
|---|---|---|---|---|
| 1 | `SystemLoader.WhyNot` (`SystemLoader.cs:34-41`) | flight is refused; Tracking Station only | the refusal is a policy, not a technical need | allow flight when the active vessel's star is Kerbol and no loaded vessel is in the pool system |
| 2 | `VesselParking` doc and guard (`VesselParking.cs:10-14`, `:28-32`) | "unloaded vessels only (Tracking Station / Space Center)" | pool vessels are all unloaded when the active vessel is 1e13 m away: load range is 2.25 km by default (research 02 Q5) | refresh each proto first (§1.3) |
| 3 | `BodyReskinner.CheckQuiet` (`BodyReskinner.cs:396-433`) | no `Vessel` in the slot's subtree; the active vessel not in its SOI | passes once pool vessels are parked and the active vessel is outside the ProxyStar SOI | none; it is the right guard |
| 4 | `BodyReskinner.ApplyPqs` (`BodyReskinner.cs:619-667`) | the next scene start activates the sphere | `RebuildSphere` leaves a far sphere reset, not alive (M1 bug 4, research 15 §4). Flight runs `SetPQSActive` only at flight start (`Assembly-CSharp:FlightDriver.cs:534-538`). Without it the terrain never comes up for a vessel that arrives in the same scene | call `ResetAndWait()` on each shown slot's root sphere after the apply (below) |
| 5 | `ScattererAtmo` (`Compat/ScattererAtmo.cs:22-23`, `:144`, `:160`) | "In the Tracking Station the entries stay off ... Elsewhere no swap happens." | the slots' Scatterer effects are unloaded while the vessel is 1e13 m away (load distance `max(1e8, 150 R)`, `:136`). Research 22 §5: a re-skin with the effects unloaded is safe | probe that Scatterer reads the new `Atmo` node when the body loads later in the same scene (UNVERIFIED) |
| 6 | CommNet occluders | rebuilt at the next scene load | radii stay those of the old skin (§1.5) | `CommNetNetwork.Reset()` on stock, the subclass's reset path with RealAntennas-type mods (research 09 §3.11), or a scene reload |
| 7 | `SkinApplier.Apply` (`SkinApplier.cs:81-99`) | nothing scene-specific: it already holds unpack and clears stale `inverseRotation` with flight in mind | the apply is one main-thread call: 143 ms median, 525 ms p99, 545 ms max over 100 systems (`docs/p3-results.md` "Re-skin time") | pack every vessel first, so the long frame lands on rails (§3.1) |
| 8 | `SkinApplier.EnsureApplied` (`SkinApplier.cs:209-211`) | re-skin during a FLIGHT load is marked M1-VERIFY | it ran in M1 for F9 across a pool change, both ways (`docs/m1-results.md` §5) | none; this is the path variant C reuses |
| 9 | `SwapTransaction.BlockRevertIfNeeded` (`SwapTransaction.cs:354-369`) | runs on GUI ready of the arrival flight | no scene start in an in-scene trip | set `RevertBlocked` and both `FlightDriver.CanRevertTo*` flags directly |
| 10 | `PoolInjector.OnLevelReady` → `EnforceParkedHidden`, `RecomputeMapLimits` (`PoolInjector.cs:666-686`) | per scene | `Hide`/`Show` already maintain the lists; `Apply` calls `RecomputeMapLimits` (`BodyReskinner.cs:291`) | none |

Everything else in `BodyReskinner.Apply` (`BodyReskinner.cs:159-316`) works on live objects that exist in flight too:
radius and gravity, thresholds, atmosphere and AFG, orbit (`SetOrbit`, `Init`, `UpdateFromUT`), `CBUpdate`, explicit
SOI, `Show` (lists, `pqsArray`, `Planetarium.Orbits`), scaled mesh, names, map caches (`RendererOf` finds flight's map
renderers), warp limits (`ResetWarpLimits` needs `TimeWarp.fetch`, which flight has), and the collider guard.
`ScaledLooks` and `MapStarLight` already handle flight map view (`ScaledLooks.cs:475-479`, `Stars/MapStarLight.cs:25-28`).
`EveClouds.Tick` already emits in flight (`Compat/EveClouds.cs:135`). The sky follows `Materialized` every frame
(`Rendering/SkyRenderer.cs:103-115`).

**The PQS restart in detail** (item 4; Inferred (code), UNVERIFIED in game):
- `RebuildSphere` is `ResetSphere` + `StartSphere(false)` (`Assembly-CSharp:PQS.cs:1357-1361`). On a far body the
  start leaves the sphere started but not alive: only `PQSMod_CelestialBodyTransform.OnSphereStart` makes it alive, and
  only when `FlightGlobals.currentMainBody == body` (`Assembly-CSharp:PQSMod_CelestialBodyTransform.cs:450-525`, `:521`).
- At flight start stock leaves every other sphere in `ResetAndWait`: `ResetSphere`, then a coroutine that calls
  `Mod_OnSphereStart` each frame until the sphere is alive, then `StartSphere(false)` (`PQS.cs:1391-1472`,
  `Assembly-CSharp:PSystemSetup.cs:2705-2755`).
- `ResetSphere` stops that coroutine by name (`PQS.cs:1353`), but it was started from an `IEnumerator`
  (`PQS.cs:1409`). Unity does not stop such a coroutine by name, which is the leak KSPCF's `PQSCoroutineLeak` fixes
  (research 01 §3.3). So an old coroutine can outlive our `RebuildSphere`.
- If it does, when the vessel later makes the body its main body, the old coroutine sets `isAlive` through the CBT and
  then calls `StartSphere(false)`, which returns at once because the sphere is already started (`PQS.cs:1012`). The
  sphere is alive with no quads: no terrain, the M1 bug 4 symptom.
- Calling `ResetAndWait()` after the apply clears `isStarted` and starts a fresh wait, as stock does at every flight
  start. A second, leaked coroutine is then harmless (its `StartSphere(false)` finds the sphere started and returns).
- In the Tracking Station path this is covered by the flight start that follows every swap.

### 1.3 Vessels in flight: parked, unloaded and loaded

- **Every vessel in flight is a `Vessel`.** Unloaded ones keep their data in `vessel.protoVessel`; loaded ones have
  parts. The Tracking Station is the same: it spawns `Vessel` objects for every proto (M1 parked them there with
  `FlightGlobals.RemoveVessel` and `Destroy`, `VesselParking.cs:59-68`).
- **Protos go stale in flight.** `flightState.protoVessels` is rebuilt only when the game is saved:
  `Game.Updated()` makes a `new FlightState()` (`Assembly-CSharp:Game.cs:1467`), which calls `BackupVessel()` on every
  live vessel (`Assembly-CSharp:FlightState.cs:33-41`, `:236`). For an unloaded vessel, `BackupVessel` copies the
  live orbit into the proto (`Assembly-CSharp:Vessel.cs:4398-4422`). Between saves, an unloaded vessel that changed SOI
  on rails has a proto with its old orbit.
  - `VesselParking.Park` serialises the proto (`pv.Save(node)`, `VesselParking.cs:36-37`).
  - **In flight, call `pv.vesselRef.BackupVessel()` before parking.** In the Tracking Station path the protos are
    fresh from the save the scene was loaded from.
- **Which pool vessels can be loaded.** None while the active vessel is outside the pool system: 1e13 m is beyond any
  load range, including PhysicsRangeExtender's. In an L → G trip the traveller's neighbours inside the load range are
  loaded; the P4 gate already refuses a trip with other loaded vessels nearby (`p4-plan.md` "What travel means", item 3).
- **Removing a vessel fires `onVesselDestroy`.** `Vessel.OnDestroy` fires it (`Assembly-CSharp:Vessel.cs:8966-8994`).
  Parking already does this in the Tracking Station (M1, hundreds of cycles, sandbox only). Flight has more live
  listeners (contract parameters, the vessel switcher, KerbNet). UNVERIFIED in a career save: P0.9 checks it.
- **Restoring a vessel in flight is a stock path.** Stock spawns asteroids and comets in flight with
  `Game.AddVessel` = `new ProtoVessel(node, game)` + `Load(flightState)` (`Assembly-CSharp:Game.cs:2312-2316`,
  `Assembly-CSharp:DiscoverableObjectsUtil.cs:67-72`, scenario scenes `ScenarioDiscoverableObjects.cs:9-11`). Our
  `VesselParking.Restore` does the same without `onNewVesselCreated` (`VesselParking.cs:135-152`).
- **Things that point at a parked vessel or a hidden body.** The active vessel's target
  (`FlightGlobals.fetch.VesselTarget`, `Assembly-CSharp:FlightGlobals.cs:320`, `SetVesselTarget` `:1716`), map view's
  focus (`Hide` already falls back to the home body, `BodyReskinner.cs:847-856`), and maneuver nodes aimed at them.
  Clear the target before parking; the gate already requires no nodes.
- **Crew.** `AwayCrew` keeps parked crew `Assigned` in any scene; `Game.Updated()` runs `ValidateAssignments` at each
  save (`Game.cs:1502`), which is where the postfix acts.

### 1.4 SOI checks, the reverse chain and the body lists

- **SOI checks of other vessels.** All vessels in the pool system must be parked *before* the first slot changes:
  otherwise the next tick's `CheckDominantBody` re-references them to whatever body the new skin puts around their
  position (§1.1). Within one `Update` call no physics tick can run, so park, apply and restore in the same frame, or
  park everything before an apply split over several frames.
- **On-rails SOI changes only look one tick back.** `OnRailsSOITransition` searches the crossing time in
  `[UT − TimeWarp.fixedDeltaTime, UT]` (`Assembly-CSharp:OrbitDriver.cs:909-957`, `:913`). A vessel left in a re-skinned
  SOI is re-expressed at the wrong time. This is why `CheckQuiet` refuses (`BodyReskinner.cs:401-420`).
- **The reverse chain follows the dominant body.** `OrbitPhysicsManager.setDominantBody` clears `reverse` on every
  driver in `Planetarium.Orbits`, then reverses the dominant body's driver and each parent's
  (`Assembly-CSharp:OrbitPhysicsManager.cs:568-600`, `SetReverseOrbit` `:842-862`). This answers research 09 §14 Q3:
  stock does move `reverse` in flight. With the active vessel in Kerbol's system the chain is in Kerbol's system, so
  no pool body is reversed while it is re-parented. A hidden slot's driver is out of `Planetarium.Orbits`
  (`BodyReskinner.cs:858`), so the reset loop never touches it.
- **`Planetarium.Orbits`** holds body and vessel drivers (`OrbitDriver.cs:151`, `:187`). `Show` re-inserts a slot's
  driver by body index (`BodyReskinner.cs:940-941`); vessel drivers sort last there.
- **`FlightGlobals.Bodies` never changes** (CLAUDE.md rule), so nothing cached by index goes wrong.
- **The ProxyStar itself.** It keeps its placement orbit around Kerbol (`ResolveParent` returns Kerbol,
  `BodyReskinner.cs:528-529`), so a home vessel on an escape path still sees an SOI at the same place. Its GM changes,
  which changes any predicted encounter; the active vessel's patched conics are recomputed by stock every frame.

### 1.5 CommNet, contracts and visual mods

- **CommNet.** `CommNetBody` builds its occluder once, when the network initialises, from `Radius ×
  scaledRadiusHorizonMultiplier` (`Assembly-CSharp:CommNet/CommNetBody.cs:12-53`), and only moves it afterwards
  (`:46-48`). After an in-flight re-skin the pool bodies occlude with their old radii until
  `CommNetNetwork.Reset()` (`Assembly-CSharp:CommNet/CommNetNetwork.cs:420`) or the next scene load. It matters only
  for links inside the pool system, which have no ground station today (P4 O15). Hidden slots keep an occluder too
  (UNVERIFIED where it sits).
- **Contracts and progress.** Home contracts do not pick pool bodies (M2 home guards). Progress nodes are keyed by slot
  name (P4 O12, O13); in-flight trips change nothing there. `onVesselSOIChanged` on arrival records a flyby of the slot
  as any arrival does.
- **Scatterer.** Safe while the slot's effects are unloaded (research 22 §5 rule); the vessel is 1e13 m away, so they
  are. The Tracking Station rule in `ScattererAtmo` (entries off) stays for map loads.
- **EVE and our cloud layer** re-emit in flight already (`EveClouds.cs:135`); `CloudLayerScaled` follows `ScaledLooks`.
- **Mods that cache body data at scene start** (FAR, Kerbal Engineer, Trajectories, MechJeb's caches): UNVERIFIED per
  mod. A scene reload after the re-skin (variant C, §3.3) removes the question.

### 1.6 Verdict for question 1

- An in-flight re-skin is possible while the active vessel is outside the pool system. No per-frame stock code needs
  the Tracking Station. The prior art agrees: Randomized-KSP-Systems re-skins stock bodies in flight from a part
  (research 09 §3.4), and KittopiaTech edits bodies live in any scene (research 98 gap 5).
- It needs five additions to the Tracking Station recipe:
  1. `BackupVessel()` before parking each unloaded pool vessel;
  2. clear the active vessel's target (and map focus) if it points into the pool system;
  3. every vessel packed and unpacking held during the apply frame;
  4. `ResetAndWait()` on each shown slot's root sphere after the apply;
  5. a CommNet reset, or a scene reload before the vessel needs links there.
- The active vessel must not be in the pool system during the apply: `CheckQuiet` refuses it, and the reverse chain
  would run through the slots.

## 2. Moving the active vessel between stars in flight

The question: can the traveller itself be moved from one star to the other without leaving flight? Short answer: yes,
stock has a supported tool for it, and our tests have used it for a 1e13 m jump since M1. What is new for travel is a
hyperbolic arrival orbit, the ProxyStar as the target body, and the order of calls around it.

### 2.1 Stock ways to set a vessel's orbit or position

| Tool | What it does | Notes |
|---|---|---|
| `FlightGlobals.fetch.SetShipOrbit(body, ecc, sma, inc, LAN, mna, argPe, ObT)` (`Assembly-CSharp:FlightGlobals.cs:2793-2818`) | ends ease-in, sets `currentMainBody`, `PrepForOrbitSet`, clamps `sma` to 0.99 SOI, `ActiveVessel.orbit.SetOrbit(inc, ecc, sma, LAN, argPe, mna, now, body)`, `PostOrbitSet` | the epoch is "now"; `ObT` is ignored; a negative `sma` passes the clamp, so a hyperbola can be set (UNVERIFIED in game). Our `PutInSlotOrbit` calls it (`Swap/SwapDebugWindow.cs:166-175`) |
| `SetShipOrbitRendezvous(target, relPos, relVel)` (`:2820-2849`) | `UpdateFromStateVectors` beside a target vessel's orbit, same prep and post | needs a target vessel |
| `SetVesselPosition(body, lat, lon, alt, ...)` (`:2926-`) | surface placement, optional ease-down | our `/land-on-planet-slot` (`SwapDebugWindow.cs:183-188`) |
| Alt+F12 → Cheats → Set Orbit: `KSP.UI.Screens.DebugToolbar.Screens.Cheats.SetOrbit` | `OnSetOrbitClick` calls `SetShipOrbit`, then `FloatingOrigin.ResetTerrainShaderOffset()` (`Assembly-CSharp:KSP.UI.Screens.DebugToolbar.Screens.Cheats/SetOrbit.cs:179-199`); rendezvous at `:447` | this is the class the brief asked for. `HackGravity` is the gravity-multiplier cheat (`.../Cheats/HackGravity.cs:8-112`) and `CheatOptions` is a set of static flags (`Assembly-CSharp:CheatOptions.cs:3-25`); neither moves vessels |
| `Orbit.SetOrbit` / `UpdateFromStateVectors` on a packed vessel's orbit (`Assembly-CSharp:Orbit.cs:334-345`) | the elements only; everything else is the caller's job | KSPIE, ESLD and FTL Drive do this (research 09 §3.1, P4 plan step 9 table) |
| `Vessel.SetPosition` or `FloatingOrigin.SetOutOfFrameOffset` per frame | moves the ship through space each frame | Blueshift and USI warp (P4 plan step 9); useless for 1e13 m |

Mods studied for behaviour only (GPL; research 09 §3.2-3.3, research 02 Q13):
- **HyperEdit** `SetOrbit`: hold unpack 60, every vessel on rails, hard-set the elements with `Init` and `UpdateFromUT`,
  copy position and velocity into the driver, fire `onVesselSOIChanged` by hand, reset the terrain shader offset.
- **KopernicusExpansion wormholes** `MakeOrbit`: the same sequence as stock's `PrepForOrbitSet` + `PostOrbitSet`
  (below), step for step.
- Both re-implement what `SetShipOrbit` already does. We need neither.

### 2.2 What `PrepForOrbitSet` and `PostOrbitSet` do

`PrepForOrbitSet` (`Assembly-CSharp:FlightGlobals.cs:2853-2896`):
- `overrideOrbit = true`, and `Invoke("disableOverride", 2f)`. `disableOverride` clears `overrideOrbit` and
  `CollisionEnhancer.bypass` (`:3299-3303`).
- `Landed = Splashed = false`, `SetLandedAt("")`, `KillPermanentGroundContact()`, `ResetGroundContact()`.
- `GoOnRails()` on every unpacked vessel (`:2883`).
- `clearInverseRotation()`: `inverseRotation = false` on every body (`:3273-3292`).
- `OrbitPhysicsManager.SetDominantBody(currentMainBody)` (`:2893`), which moves the reverse chain to the new body (§1.4).

`PostOrbitSet` (`:2898-2924`):
- `orbitDriver.updateFromParameters()`.
- `CollisionEnhancer.bypass = true`.
- `FloatingOrigin.SetOffset(ActiveVessel.transform.position)` (`:2902`). Our transpiler points this at the double
  position from the orbit driver (`Physics/PreciseFloatingOrigin.cs:150-188`, `:279-287`; M1 bug 5): 2-13 m from the
  origin afterwards, measured.
- `CheckReferenceFrame()`, `HoldVesselUnpack(10)` (`:2904`).
- `onVesselSOIChanged(old, new)` when the main body changed (`:2905-2920`).
- `IgnoreGForces(20)`, `IgnoreSpeed(20)` (`:2922-2923`).

What `overrideOrbit` does (research 09 §14 Q2, now answered from code):
- `OrbitDriver.CheckDominantBody` re-references no vessel while it is set (`Assembly-CSharp:OrbitDriver.cs:466`).
- `OrbitPhysicsManager.FixedUpdate` and `LateUpdate` return early while it is set
  (`Assembly-CSharp:OrbitPhysicsManager.cs:212`, `:298`): no reference-frame check, no unpack, and the unpack hold does
  not count down.

The unit of `HoldVesselUnpack` (research 02 Q5, `FrameSafety.cs:175` M1-VERIFY), now answered from code:
- It sets `releaseUnpackIn = releaseAfter` (`OrbitPhysicsManager.cs:161-181`). `FixedUpdate` counts it down by one per
  physics tick (`:238-263`). So the unit is physics ticks.
- **A later call overwrites an earlier one.** `PostOrbitSet`'s 10 replaces a 120 set before it. Call
  `FrameSafety.AfterSwap` (120) after the teleport, not before.
- After a teleport the vessel therefore stays packed for at least 2 s (the override window) plus the hold.

### 2.3 Krakensbane and the floating origin

- **Krakensbane cannot carry a frame velocity across a teleport.** `MaxV` is 5 m/s and `Awake` sets `MaxVSqr` from it
  (`Assembly-CSharp:Krakensbane.cs:7`, `:52`); research 02 Q3 had only the field initialiser. While the active vessel
  is packed, `FixedUpdate` zeroes `FrameVel` and the excess every tick (`:138`, `:191-192`). `SetShipOrbit` packs the
  vessel first, so the frame velocity is zero when it is placed. `FrameSafety.ResetKrakensbane` stays as a guard.
- **The floating origin** jumps 1e13 m in one `SetOffset`. M1 measured the result (bug 5 above). The terrain shader
  offset is reset for shifts over 100 km (`PreciseFloatingOrigin.cs:198-213`); the cheat menu does the same.
  `FarColliderGuard` re-checks colliders on `onFloatingOriginShift` (`Physics/FarColliderGuard.cs:149`).
- **Precision at the arrival point.** R_entry 2e11-5e11 m from a ProxyStar 1e13 m from Kerbol keeps every double
  under 1e14 m: millimetre steps (research 02 §1). The M2 sweep flew and landed at 1e12, 1e13 and 1e14 m
  (`docs/m2-results.md` "Distance sweep").

### 2.4 SOI change events and `OrbitPhysicsManager`

- `PostOrbitSet` fires `onVesselSOIChanged` once, from the old main body to the new one, only if they differ.
- Our listeners: `ActiveStarAddon` re-points the light, flux, heat and panels (`Stars/ActiveStar.cs:172-174`, verified
  in M2 after teleports). `FarColliderGuard` listens to vessel changes and origin shifts.
- Stock listeners record progress (a flyby of `PGSlot00`), update CommNet and contracts. The Tracking Station path
  fires the same event (from == to, `SwapTransaction.cs:310-315`).
- `SetDominantBody` moves the reverse chain and `inverseRotation` state to the new body (§1.4), so the body tree is
  consistent before the first tick after the teleport.

### 2.5 What goes stale after an in-scene teleport

| State | Stale? | Handling |
|---|---|---|
| `FlightIntegrator`'s cached main body | yes for one tick; it threw in `GetAtmoThermalStats` in M2 (`docs/m2-results.md` bug 1) | fixed: `ActiveStar.ForIntegrator` reads the integrator's own body (`ActiveStar.cs:58-70`) |
| `Sun.sun`, lights, flux, panel tracking | until the SOI event | `ActiveStarAddon` on `onVesselSOIChanged` (M2) |
| The sky | no | `SkyRenderer.ViewStar` reads the vessel's star every frame (`Rendering/SkyRenderer.cs:438-445`) |
| Stored rotation `rot` (KSPCF #166) | **not for the loaded traveller.** Only a proto's `rot` is applied, once, as `referenceBody.bodyTransform.rotation × rot` (`Assembly-CSharp:ProtoVessel.cs:2672-2673`). A loaded vessel keeps its world attitude and recomputes `srfRelRotation` every frame (`Vessel.cs:7141`) | matters only when the traveller arrives through a save (§2.7, §3.3) |
| `inverseRotation` | cleared on every body by `PrepForOrbitSet` | a traveller below its body's rotating-frame altitude (Kerbin: 100 km, above its 70 km air) sees its frame change under it. Add a gate row "above the rotating-frame altitude" (research 02 Q4) |
| Target, maneuver nodes | point into the old system | clear the target; the gate already requires no nodes |
| Alarms on the traveller | fire on time | the P4 plan deletes them at the commit (step 3) |
| Patched conics, encounters, warp limits | no | stock recomputes them each frame |
| `CollisionEnhancer.bypass` | on for 2 s | stock clears it |
| CommNet link | the vessel is now 1e13 m from the DSN | P4 O15, unchanged by the path chosen |
| Revert snapshots | still point before the trip | block revert (§1.2 item 9) |

### 2.6 Already exercised in our tests

- **M1** `/orbit-planet-slot` = `SetShipOrbit` from Kerbin orbit onto the pool planet, 1e13 m away: "works, no Kraken"
  over orbit tests and 25+ swaps (`docs/m1-results.md` "M1-VERIFY notes", `SwapDebugWindow.cs:161-175`).
- **M1 bug 5** found and fixed the origin error of that jump; **M2 bug 1** the integrator crash after it.
- **P3 and P5** used `/orbit-planet-slot` and `/land-on-planet-slot` for every landing test (`docs/p3-results.md` and
  `docs/p5-results.md`, dev routes).
- **Not yet done:** a hyperbolic orbit set this way; the ProxyStar itself as the target body; a jump straight after an
  in-flight re-skin; a jump back to Kerbol. Probes P0.11 and P0.14.

### 2.7 A scene reload as the middle ground

Stock's own answer to "fly a vessel that is far away" is a flight-to-flight reload:
- Switching to an unloaded vessel saves `persistent` and calls
  `FlightDriver.StartAndFocusVessel(HighLogic.CurrentGame.Updated(), index)` (`Assembly-CSharp:FlightGlobals.cs:2649-2654`).
  The player sees a short loading screen and stays "in flight".
- `StartAndFocusVessel(Game, index)` keeps the game in memory (`RESUME_SAVED_CACHE`, no disk read,
  `Assembly-CSharp:FlightDriver.cs:1149-1155`). The string overload reads the save from disk (`:1141-1147`); our swap
  uses that one (`SwapTransaction.cs:287`).
- `Game.Updated()` rebuilds the flight state from the live vessels, runs `ValidateAssignments` and captures every
  scenario module, ours included (`Game.cs:1450-1515`).
- Flight start sets the clock from the cached game's `flightState.universalTime` (`FlightDriver.cs:340`, `Game.cs:148`),
  so a time skip can ride on the reload (the fallback the P4 plan names in P0.2).
- Flight start also does everything an in-scene trip must do by hand: `SetPQSActive` (`FlightDriver.cs:534-538`), the
  precise origin on the focus vessel (`PreciseFloatingOrigin.cs:105-148`), a fresh CommNet, Scatterer's scene start,
  `FlightIntegrator` set-up, and `GalaxyScenario.OnLoad` before any vessel is built (M1 event order). `OnLoad`
  re-skins if the stored system differs (`SkinApplier.EnsureApplied`; F9 across a pool change, `docs/m1-results.md` §5).

Cost and risk of the reload:
- **Time:** one flight load, 1.6 s in M1 for a small save (`docs/m1-results.md` §4), behind stock's loading mask
  (`FlightDriver.cs:190`). The Tracking Station path has two loads (3.8 s in total in M1).
- **Orientation:** the traveller arrives through its proto, so a changed `REF` makes `rot` meaningless (KSPCF #166,
  `ProtoVessel.cs:2672-2673`). Write `rot` for the new body (`Inverse(newBody.bodyTransform.rotation) ×` the world
  attitude) or reset it; P0.4 tests both.
- **Stock's reload costs:** about 1.2 cm of SMA per reload (`docs/m1-results.md` "Orbit drift") and the scene-change
  memory leak of about 18-21 MB (`docs/m1-results.md` §6). One reload instead of two halves both, against the Tracking
  Station path.
- **It writes a save.** That is the commit. Revert to launch is blocked afterwards, as for any trip (P4 D8).

## 3. In-flight trip sequences

Each sequence below starts after the Travel tab's gate passes and the player presses Engage. Common to all:
- **Before Engage:** `SystemLoader.Prepare(G)` on a worker as soon as the confirm window opens (P4 step 2 item 3).
- **First frame of Engage:** `TimeWarp.SetRate(0, true)` (verified in M1, `SwapTransaction.cs:165`); write
  `pg-before-trip` (P4 D7); lock quicksave, quickload, warp, staging, vessel switching and the map toggle
  (`ControlTypes`, `Assembly-CSharp:ControlTypes.cs:20-23`, `:61`); show an overlay.
- **New gate rows for flight** (§1.3, §2.5): no target and no map focus in the pool system; above the body's
  rotating-frame altitude.

### 3.1 (A) Pack, background re-skin, teleport, unpack

**A1, Insert trips (home → L, L → home).** No re-skin.
1. Pack: `GoOnRails()` on every loaded vessel; `HoldVesselUnpack(120)`.
2. Clear the target.
3. Skip the clock (§3.2) and, in the same frame, teleport: `SetShipOrbit(index of PGSlot00 or 0, e, a < 0, i, Ω, M,
   ω, 0)` with the arrival elements at the new time (D5 values; the same `SetOrbit` convention `BodyReskinner` uses for
   bodies, `BodyReskinner.cs:566-567`).
4. `FrameSafety.AfterSwap()` after the teleport, so its 120-tick hold is the one that counts (§2.2).
5. Block revert; delete the traveller's alarms; save `persistent` (the commit).
6. Unlock input; overlay off; toast "Arrived". Stock unpacks the vessel after the override window and the hold.

**A2, re-skin trips, home → G.** The traveller is already outside the pool system.
1. Pack and clear the target, as A1.
2. For every vessel whose `REF` is a pool slot: `vesselRef.BackupVessel()`, then `VesselParking.Park` (§1.3).
3. Skip the clock.
4. `SkinApplier.Build` + `Apply(G)`; then `ResetAndWait()` on every shown slot's root sphere (§1.2 item 4); then
   `VesselParking.RestoreSystem(G)`; then `CommNetNetwork.Reset()` on stock (§1.5).
5. Teleport onto the arrival hyperbola around `PGSlot00`; `FrameSafety.AfterSwap()`.
6. Commit save, unlock, toast, as A1. Scaled textures arrive 0.9-2.8 s later (`docs/p3-results.md`), while the
   traveller is still 2e11-5e11 m from any planet.

**A2, L → G (two hops).** The traveller is inside L, so `CheckQuiet` refuses the re-skin (§1.2 item 3).
1. Pack, then hop out: `SetShipOrbit(0, ...)` onto a holding orbit around Kerbol, outside every planet's SOI and the
   ProxyStar's (for example circular at 5e11 m; the ProxyStar's SOI ends 6e12 m from Kerbol).
2. Then A2 steps 2-6. The holding orbit lasts one frame, behind the overlay. The star switches twice (L → Kerbol → G).
3. Nearby loaded vessels would be left in L, loaded, until range checks unload them; the gate refuses the trip while
   any are near (P4 gate), so this does not arise.

**What must be probed:** P0.9 (re-skin in flight), P0.10 (terrain afterwards), P0.11 (the hyperbola teleport), P0.14
(two hops), P0.16 (visual mods, CommNet).

**Risks:**
- The PQS race of §1.2 item 4 if `ResetAndWait` is left out (Inferred (code)).
- Mods that cache body data at scene start see the old system until the next scene load (§1.5).
- `onVesselDestroy` from parking reaches more listeners in flight than in the Tracking Station (§1.3).
- The freeze is visible: one frame of the whole apply. It can be shortened two ways: build the terrain fields and
  scaled vertices on the worker before Engage (`TerrainPrep` runs a blocking `Parallel.ForEach` inside the apply today,
  `Swap/TerrainPrep.cs:22-70`), or apply one slot per frame. Splitting is safe only after every pool vessel is parked
  and with quicksave locked; the half-built system is visible only in map view, 1e13 m away. Parents before moons and
  children-first hiding stay as `ApplyAll` does them (`SkinApplier.cs:105-148`).

### 3.2 (B) The time skip in flight

- **How stock moves the clock.** `Planetarium.FixedUpdate` adds `fixedDeltaTime × timeScale` each tick
  (`Assembly-CSharp:Planetarium.cs:323`). Rails warp sets `Planetarium.TimeScale` to the rate
  (`Assembly-CSharp:TimeWarp.cs:1110-1117`) and packs the active vessel above the physics rates
  (`OrbitPhysicsManager.cs:312-364`). At 100 000× a tick is 2 000 s.
- **`Planetarium.SetUniversalTime(t)`** only sets the clock (`Planetarium.cs:542-560`). The next tick places every body
  and every packed or unloaded vessel from the new time. It is one huge rails-warp step.
- **Packed vessels** follow their orbits (`UPDATE` mode); packed landed ones ride the surface (`IDLE` mode,
  `Assembly-CSharp:Vessel.cs:5601-5617`).
- **Unpacked vessels do not move with the clock.** Their orbit is tracked from the rigidbody (`TRACK_Phys`,
  `OrbitDriver.cs:240-316`). After a jump the vessel keeps its place and velocity relative to the dominant body (which
  the reverse chain holds still), while moons and planets jump ahead, and in the rotating frame the ground turns under
  it (Inferred (code)). This is why `/noon-at` refuses flight (`Dev/RingProbe.cs:307`). **Pack everything first**, as
  rails warp does.
- **SOI changes inside the skipped window are missed.** The on-rails transition looks one tick back (§1.4). A vessel
  whose path leaves or enters an SOI during the skip is re-expressed at the wrong time. The Tracking Station skip has
  the same effect on the same vessels, and stock rails warp has a milder form (KSPCF `TimeWarpBodyCollision`, research
  02 Q7). P0.2 and P0.12 measure it.
- **The traveller's own path.** Write the arrival orbit in the same frame as the skip. Otherwise the first tick places
  the traveller on its old path at the new time; after decades of cruise (85.8 years for 3.754 ly at 0.15 c, P4 plan)
  at 5 km/s that point is about 1.3e13 m out, possibly inside the ProxyStar's SOI.
- **Catch-up after the skip.** Stock converters catch up in capped slices per frame (`BaseConverter.GetDeltaTime`,
  `Assembly-CSharp:BaseConverter.cs:416-451`): a loaded traveller's ISRU or fuel cells run the skipped years over the
  following frames. In the Tracking Station path the same happens when the vessel loads. Mods that integrate over the
  clock (life support, Kerbalism) see one big step either way: UNVERIFIED per mod.
- **Alarms and contracts** behave as in the Tracking Station skip (P4 plan "Stock code read").
- **TimeWarp-driven fast forward is too slow for cruise.** 100 000× is one Kerbin year (about 9.2e6 s) per 92 s of real
  time, and altitude limits cap it near planets (Kerbin's top rate needs 600 km, research 02 Q9). 85.8 years take
  2.2 h. A jump's one day (21 600 s) takes 0.2 s at 100 000× but 216 s at 100× in low Kerbin orbit. Only a visible
  "jump day" could use it (P4 O16, recommended no).
- **Cost:** one frame for the skip itself; the catch-up is spread over the next frames.

### 3.3 (C) A soft scene reload instead of the Tracking Station

**Sequence:**
1. Engage frame, pack, clear the target (as A).
2. Re-skin trips: hop out if in L (A2 L → G step 1), `BackupVessel` + park, `Apply(G)`, restore. No `ResetAndWait` and
   no CommNet reset: the flight start does both.
3. `Game game = HighLogic.CurrentGame.Updated()` (`Game.cs:1450-1515`). In `game.flightState` find the traveller's
   proto by pid. Write its `ORBIT` (D5), `REF` and `PG_BODY`, `sit`, `rot` for the new body (§2.7), and clear `TARGET`
   and `FLIGHTPLAN`. Set `game.flightState.universalTime` to the arrival time (`FlightDriver.cs:340` applies it).
   `RevertBlocked` must be set on the scenario before `Updated()` captures it.
4. `GamePersistence.SaveGame(game, "persistent", ...)` (`Assembly-CSharp:GamePersistence.cs:38`): the commit.
5. `FlightDriver.StartAndFocusVessel(game, index)` (`FlightDriver.cs:1149-1155`).
6. Flight start: `GalaxyScenario.OnLoad` finds the skin already right; protos load; `SetPQSActive`; the precise origin on
   the traveller. On GUI ready: `FrameSafety.AfterSwap`, `onVesselSOIChanged` from == to, revert block, toast
   (the existing `SwapTransaction` arrival code, `SwapTransaction.cs:293-315`).

Insert trips skip step 2. This is stock's vessel switch (§2.7) with our edits in between.

**Compared with the Tracking Station path (P4 D1):**

| | In scene (A) | Soft reload (C) | Tracking Station (D1) |
|---|---|---|---|
| Scene loads | 0 | 1 flight | 2 (Tracking Station, flight) |
| Saves written | backup + commit | backup + commit | backup + commit + parking save + arrival save |
| Parking runs in | flight (`BackupVessel` first) | flight (`BackupVessel` first) | Tracking Station |
| PQS, CommNet, Scatterer after the re-skin | by hand (§1.2) | flight start | flight start |
| Traveller's attitude | live, unchanged | written `rot` (P0.4) | written `rot` (P0.4) |
| Mods that cache at scene start | see the old system | fresh | fresh |
| Mid-trip record and resume (P4 step 4) | not needed (§3.5) | not needed (§3.5) | needed |
| Verified pieces | `SetShipOrbit` across 1e13 m (M1) | F9 across a pool change (M1 §5), stock vessel switch | the M1 swap, 25 runs |

**What must be probed:** P0.13 (the reload), P0.4 (`rot`), P0.9 (the in-flight re-skin before it).

### 3.4 (D) The trip home

- **L → home and G → home are Insert trips** (P4 D2: L stays loaded). In flight: A1 with `REF` 0 (Kerbol), or C.
- **What changes:** the star switches back to Kerbol on the SOI event; M2 restores Kerbol's captured light values
  exactly (`docs/m2-results.md` "Star light"); the sky follows the vessel's star.
- **What stays:** L's vessels stay in the flight state as unloaded vessels 1e13 m away. Nothing is parked.
- **The arrival point.** R_entry 2e11-5e11 m from Kerbol is beyond Eeloo's apoapsis (1.135e11 m, the solar extent in
  `docs/m2-results.md` "Home guards"). The clearance check of P4 problem 5 still applies to the path inward.
- **A later trip to G** starts at home, so it needs no hop (A2 home → G).
- **Probes:** P0.11's reverse leg; P0.12 for the skip.

### 3.5 Commit, failure and resume

- **A writes nothing between the backup and the commit.** If any step throws, the transaction reloads the pre-trip
  backup with `StartAndFocusVessel` on it; the half-changed state in memory is dropped. F9 across a pool change works
  both ways (`docs/m1-results.md` §5), and `EnsureApplied` puts the old skin back during that load. If KSP crashes, the
  disk still holds the pre-trip game.
- **C's commit save already holds the arrived state.** A crash during the reload loads the arrived game next time.
- **So neither needs the P4 plan's `TRAVELLER` record, "Finish the trip" or the resume logic of step 4** for jump and
  cruise trips. The record may still be useful for warp-drive cruises (P4 step 9), which is a separate question.
- **Still needed:** the ParkAll rollback on a failed apply (P4 problem 4) must be followed by the backup reload, so the
  traveller is never left with no system to arrive in.

### 3.6 Estimated wall time and hitch

| Sequence | Freeze on the main thread | Until the player flies | Wall time |
|---|---|---|---|
| A1 Insert, in scene | teleport, SOI event and star switch: tens of ms (UNVERIFIED) + backup and commit saves (22 ms each in M1's small save; more for big saves, UNVERIFIED) | ≥ 2 s packed (override window) and 120 ticks (2.4 s) of hold | about 2.5 s, no loading screen |
| A2 home → G, in scene | re-skin 143 ms median, 525 ms p99 (`docs/p3-results.md`) + park and restore about 20 ms (M1) + saves | as A1 | about 3 s; textures 1-3 s later, out of view |
| A2 L → G, in scene | as above + one teleport | as A1 | about 3 s |
| B, the skip | one frame | — | part of A or C |
| C, soft reload | the A2 freeze, then the loading mask | one flight load (1.6 s in M1) + hold | about 3-4.5 s with a loading screen |
| Tracking Station (D1) | hidden in two loads | two loads + transaction | 3.8 s in M1 (two slots, two re-skins); P4 budget ≤ 6 s |

The freeze can be cut to the main-thread part of the apply (RebuildSphere about 4 ms and normals and tangents 4-15 ms
per solid body, `docs/p3-results.md`) by preparing terrain before Engage, or spread to one slot per frame (§3.1).

## 4. Recommendation and P4 step 0 probes

(to be written)

## Sources

(to be written)
