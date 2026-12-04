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
