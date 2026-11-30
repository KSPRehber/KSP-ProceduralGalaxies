# Interstellar travel and system hand-off

**TL;DR**

- **Continuous flight across real interstellar distances (option A) is not viable in stock KSP.** Stock rails warp tops out at about 100 000× (commonly known; UNVERIFIED in source). The root body's SOI is `double.PositiveInfinity`, Unity float scaled space breaks down at light-year range, and Principia cannot handle interstellar distances either.
- **Build a hybrid of B (a "deep space" data-only state) and C (a jump drive).** Both should share one `SystemSwapper`.
  - The home star (root, index 0) and its system stay permanent.
  - Foreign systems use a re-skinnable pool: one "ProxyStar" slot at about 1–3×10¹³ m from the root, with an explicit finite SOI, plus N planet and moon slots.
- **Do the swap through a save and a scene load, not in flight.** The order is `GamePersistence.SaveGame`, then TRACKSTATION or a loading overlay, then re-skin the pool, re-inject vessels, and finally `FlightDriver.StartAndFocusVessel`.
- **Every existing travel mod works the same way.** KSPIE, HyperEdit, KEX wormholes and Randomized-KSP-Systems all edit the Kepler `Orbit` on rails, then let stock patched conics take over. None of them integrates interstellar physics.
- **Vessels store the reference body as a slot index, not as a body.** `OrbitSnapshot.ReferenceBodyIndex` is a `flightGlobalsIndex`. Every vessel that refers to a foreign slot must be parked, as ConfigNodes in one `ScenarioModule`, before that slot is re-skinned.
- **Hidden bodies stay in the bodies list.** `FlightGlobals.Bodies` can never shrink. Unused slots are hidden the way KittopiaTech does it: SOI and Hill set to 0, removed from `orbitingBodies`, camera targets and `Planetarium.Orbits`, and GameObjects deactivated.
- **Numeric budget.** Keep absolute engine positions at or below about 10¹⁴ m, and UT at or below about 10¹² s. At UT around 10¹⁵ s the double spacing (0.125 s) is larger than the 0.02 s physics step. Re-epoch the traveller's orbit at every swap.
- **Things that are not physics but will break.**
  - Science subjects, progress tracking and contracts are keyed by `bodyName`.
  - "Sun" is a singleton used by solar panels, radiators, lighting and the skybox.
  - CommNet occluders, and mods that subclass `CommNetNetwork`.
  - The floating-origin float bug on scene switches far from KSC (port the idea behind Kopernicus PreciseFloatingOrigin).
- **Licensing.** Kopernicus is LGPL-3. HyperEdit, KEX and Infinite Discoveries are GPL-3, and Randomized-KSP-Systems is GPL-2. Clean-room reimplement their behaviours rather than copying code, unless the project picks a compatible license.
- **Install guidance.** Recommend KSPCommunityFixes. Declare Principia and Kopernicus multi-system packs incompatible.

---

## 0. Scope, sources and conventions

**Scope.** This report covers how to move a vessel between star systems when only the current system exists as real `CelestialBody` objects (a pool of placeholder bodies that get re-skinned). It compares three options:

- **A.** Continuous flight.
- **B.** A "deep space" state, then a pool swap.
- **C.** A jump-drive teleport.

It also covers the stock and mod internals each option touches, motion at galactic scale, and the "live values" UI.

**Sources and conventions.**

- **API docs.** API names are backed by the KSP **1.12.4** Doxygen mirror (https://kspmoddinglibs.github.io/KSPDocsSite/class_*.html) or by mod source I read.
  - The target is 1.12.5. Nobody decompiled 1.12.5 to confirm that the field names are unchanged, so treat that gap as UNVERIFIED (usually harmless).
  - The official `kerbalspaceprogram.com/ksp/api` pages returned HTTP 404 during research. This was not re-tested.
- **Forum.** The KSP forum returned 403 to automated fetches, so forum facts come only from search-result snippets and are labelled as such.
- **Clones.** Source clones live under `/tmp/claude-0/research-clones/`. File paths are relative to each repo.
- **UNVERIFIED** marks anything not confirmed in source or docs.

---

## 1. Executive summary

1. **Prior art exists for exactly this design.** *Randomized-KSP-Systems* (philotical; last commit 5 Dec 2014; the exact KSP version is UNVERIFIED) works like this:
   - It re-skins the *stock* bodies from a seed when a "Hyperdrive" part is activated in solar orbit.
   - It despawns the old system's vessels and saves a per-seed snapshot save.
   - It respawns that seed's vessels when you return.
   - Source: https://github.com/philotical/Randomized-KSP-Systems, `RandomizedSystems/Warp Drive/WarpDrive.cs`, `Vessels/VesselManager.cs`, `Vessels/PersistentVessel.cs`, `Save Games/PersistenceGenerator.cs`.

   This is option C on a body pool. It shows the approach is feasible. It also shows where the pain is: vessel bookkeeping, rebuilding `Planetarium.Orbits`, and per-system save files.
2. **Every existing travel mod edits the vessel's Kepler `Orbit` while the vessel is packed.** Stock analytic propagation and patched-conics SOI switching then handle the rest.
   - KSP Interstellar Extended's Alcubierre drive adds `c × warpFactor` to the orbital velocity through `Orbit.UpdateFromStateVectors`, between `GoOnRails()` and `GoOffRails()`.
   - HyperEdit and the KopernicusExpansion wormholes hard-set the elements and fire `GameEvents.onVesselSOIChanged` by hand.
3. **Option A is not viable.**
   - Double precision is about 2 m at 1 ly.
   - Unity float scaled space breaks much earlier.
   - Stock rails warp is capped at about 100 000×.
   - The root SOI is `double.PositiveInfinity`, so stock never "leaves" the system.
   - Principia cannot handle interstellar distances (Kcalbeloh README).
4. **Recommended design: a B + C hybrid with a two-tier pool.**
   - The home star (root) and its bodies stay permanent. A ProxyStar slot plus N planet and moon slots form the foreign pool.
   - **Departure:** the vessel crosses an exit radius and enters a data-only deep-space state.
   - **Arrival:** the destination is materialized into the pool and the vessel is inserted on an inbound hyperbola.
   - **Swap path:** save, then scene change, then re-skin, then `FlightDriver.StartAndFocusVessel`.
5. **Galactic motion uses a co-rotating frame.** Star positions are static in the data. Galactic orbital values are computed analytically for display only. An optional peculiar velocity sets the arrival v∞.

---

## 2. Relevant stock API surface (verified names, 1.12.4 docs)

### Planetarium (https://kspmoddinglibs.github.io/KSPDocsSite/class_planetarium.html)

- **Instance fields:** `fetch`, `Sun`, `Home`, `CurrentMainBody`, `orbits` (List<OrbitDriver>), `time`, `timeScale`, `fixedDeltaTime = 0.02`, `rotation`, `inverseRotAngle`, `pause`.
- **Statics:** `GetUniversalTime()`, `SetUniversalTime(double)`, `Orbits`, `InverseRotAngle`, `Rotation`, `Zup`, `ZupAtT(...)`, `FrameIsRotating()`.
- **Instance method:** `UpdateCBs()` ("Force an update of the celestial bodies without modifying the current time").
- **`FindRootBody(CelestialBody)`** is private or internal. Kopernicus patches it with Harmony (`src/Kopernicus/Patches/MoonHomeWorld.cs`, `[HarmonyPatch(typeof(Planetarium), "FindRootBody")]`).
- **Root reassignment.** Kopernicus assigns only `Planetarium.fetch.Home` (`src/Kopernicus/Injector.cs:353`). A grep for `fetch.Sun =` across the Kopernicus source finds nothing. Other mods were not searched exhaustively. Reassigning the root at runtime is **UNVERIFIED and unsafe**.

### OrbitDriver (https://kspmoddinglibs.github.io/KSPDocsSite/class_orbit_driver.html)

- **Fields:** `orbit`, `pos`, `vel`, `celestialBody`, `vessel`, `updateMode` (`UpdateMode.TRACK_Phys / UPDATE / IDLE`), `reverse`, `OnReferenceBodyChange`, `Renderer`, `QueuedUpdate`, `frameShift`, `lastTrackUT`.
- **Methods:** `UpdateOrbit(bool offset=true)`, `updateFromParameters()`, `TrackRigidbody(CelestialBody, double)`, `RecalculateOrbit(CelestialBody)`, `OnRailsSOITransition(Orbit, CelestialBody)`, `CheckDominantBody(Vector3d)`, `SetOrbitMode(UpdateMode)`.

### OrbitDriver.reverse (corrected)

Kopernicus `src/Kopernicus/Patches/BodyHierarchy.cs` (lines 36–100, 65–66) says: "A reversed driver places its reference body instead of its own body. The update walk only reaches a reversed body through a reversed parent, so the whole chain up to the root has to be reversed together."

The Kopernicus comment on its `PSystemSetup.SetSpaceCentre` postfix explains when the reversal happens: "SetSpaceCentre makes the home world the main body before it reverses the driver". The postfix then reverses the chain of **`FlightGlobals.currentMainBody`**.

- **Correction.** The reversed driver follows the *current main body*. That body is the home world only in SPACECENTER. It is not a fixed "home is the update root".
- **Open question.** Does stock move `reverse` when the dominant body changes in flight, for example onto a pooled foreign planet? This is **UNVERIFIED** and load-bearing. If stock does move it, the ProxyStar → planet → moon chain must be consistent enough to be reversed. Re-parenting must also respect the reversed state.
- **Version note.** The patch is applied only when `BodyHierarchy.GameNeedsPatches` holds (stock up to 1.12.5). The clone was Kopernicus Release-257 (Nov 2026).
- **Design consequence (unchanged).** Re-skinning anything in the home chain is still the riskiest option. Keep the home system permanent.

### Orbit (https://kspmoddinglibs.github.io/KSPDocsSite/class_orbit.html)

- **Constructors:** `Orbit(inc, e, sma, lan, argPe, mEp, t, body)` and `Orbit(Orbit)`.
- **Methods:** `SetOrbit(...)`, `Init()`, `UpdateFromUT(double)`, `UpdateFromStateVectors(pos, vel, refBody, UT)`, `UpdateFromFixedVectors(...)`, `UpdateFromOrbitAtUT(Orbit, UT, toBody)`, `getPositionAtUT`, `getRelativePositionAtUT`, `getTruePositionAtUT`, `getOrbitalVelocityAtUT`, `GetFrameVel()`, `getObtAtUT`, `solveEccentricAnomaly(M, ecc, maxError=1e-7, maxIterations=8)`, `Perturb` (used by KSPIE).
- **Enum:** `PatchTransitionType { INITIAL, FINAL, ENCOUNTER, ESCAPE, MANEUVER, IMPACT }`.

### CelestialBody (https://kspmoddinglibs.github.io/KSPDocsSite/class_celestial_body.html)

- **Default SOI.** The field initializer is `sphereOfInfluence = double.PositiveInfinity`. That is a doc initializer, not a guaranteed runtime value. Kopernicus sets the root SOI and Hill sphere to PositiveInfinity explicitly (`Configuration/OrbitLoader.cs:400,430`).
- **Other members:** `hillSphere`, `orbitingBodies`, `orbitDriver`, `orbit`, `referenceBody`, `position`, `flightGlobalsIndex`, `isStar`, `isHomeWorld`, `timeWarpAltitudeLimits` (float[]), `MapObject`, `scaledBody`, `inverseRotation`, `CBUpdate()`, `resetTimeWarpLimits()`, `GetFrameVel()`.

### FlightGlobals (https://kspmoddinglibs.github.io/KSPDocsSite/class_flight_globals.html)

- **Members:** `Bodies`, `Vessels`, `VesselsLoaded`, `VesselsUnloaded`, `ActiveVessel`, `currentMainBody`, `ready`, `SetActiveVessel`, `ForceSetActiveVessel`, `GetBodyByName`, `GetHomeBody`.
- **`static bool overrideOrbit = false`** is documented in 1.12.4. Its semantics are undocumented.

### Vessel (https://kspmoddinglibs.github.io/KSPDocsSite/class_vessel.html)

- **Members:** `GoOnRails()`, `GoOffRails()`, `SetPosition(Vector3d[, bool])`, `SetWorldVelocity`, `ChangeWorldVelocity`, `IgnoreGForces(int)`, `BackupVessel()`, `Load()`, `Unload()`, `Die()`, `SetLandedAt(...)`, `packed`, `loaded`, the `Situations` enum, `KillPermanentGroundContact`, `ResetGroundContact`.
- The last two are documented in 1.12.4, but their semantics are undocumented.

### ProtoVessel and OrbitSnapshot

- **ProtoVessel** (https://kspmoddinglibs.github.io/KSPDocsSite/class_proto_vessel.html): `ProtoVessel(ConfigNode, Game)`, `Load(FlightState)`, `Save(ConfigNode)`, `orbitSnapShot`, `situation`, `landed`, `latitude`, `persistentId`, `vesselRef`.
- **OrbitSnapshot** (https://kspmoddinglibs.github.io/KSPDocsSite/class_orbit_snapshot.html): `OrbitSnapshot(Orbit|ConfigNode|CelestialBody)`, `Load()`, `Save(ConfigNode)`, and the fields `semiMajorAxis, eccentricity, inclination, LAN, argOfPeriapsis, meanAnomalyAtEpoch, epoch, ReferenceBodyIndex`.
  - **It saves the reference body by index only.**

### OrbitPhysicsManager (https://kspmoddinglibs.github.io/KSPDocsSite/class_orbit_physics_manager.html)

- **`HoldVesselUnpack(int releaseAfter=1)`.** The docs say "for a given number of physics updates". HyperEdit's comment says "HoldVesselUnpack is in display frames, not physics frames" (`Source/Model/Lander.cs:490`).
  - The two sources disagree, so which kind of frame it counts is **UNVERIFIED**. Use generous values either way (HyperEdit 60, KEX 10).
  - HyperEdit wraps the call in try/catch for NullReferenceException.
- **Other members:** `SetDominantBody(CelestialBody)`, `CheckReferenceFrame()`, `SetRotatingFrame(bool)`.

### Krakensbane, FloatingOrigin, TimeWarp

- **Krakensbane** (https://kspmoddinglibs.github.io/KSPDocsSite/class_krakensbane.html): `GetFrameVelocity()`, `AddFrameVelocity(Vector3d)`, `ResetVelocityFrame(bool)`, `AddExcess`, `Zero()`, `FrameVel`, `MaxV = 5d`, `altThreshold = 200d`, `altThresholdAlone = 50d`.
- **FloatingOrigin** (https://kspmoddinglibs.github.io/KSPDocsSite/class_floating_origin.html): `SetOffset(Vector3d)`, `ResetTerrainShaderOffset()`, `Offset`, `TerrainShaderOffset`, `threshold = 500f`, `velForContinuous = 5000d`, `continuous`.
- **TimeWarp** (https://kspmoddinglibs.github.io/KSPDocsSite/class_time_warp.html): `fetch`, `warpRates` (float[]), `physicsWarpRates`, `altitudeLimits`, `SetRate(int, bool instant, bool postScreenMessage=true)`, `WarpTo(double UT, ...)`, `CurrentRate`, `CurrentRateIndex`, `MaxRate`, `GThreshold = 0.1`, `MaxRailsRateMode`.
  - The stock rails rates (1, 5, 10, 50, 100, 1000, 10 000, 100 000) are common knowledge. The stock initializer was **not found** in the docs or the clones: UNVERIFIED.

### VesselRanges (corrected) (https://kspmoddinglibs.github.io/KSPDocsSite/class_vessel_ranges.html)

| Situation | load | unload | pack | unpack |
|---|---|---|---|---|
| `orbit` | 2250 m | 2500 m | 350 m | 200 m |
| `subOrbital` | 2250 m | 15000 m | 10000 m | 200 m |

### ScaledSpace, PSystemSetup, PSystemManager

- **ScaledSpace** (https://kspmoddinglibs.github.io/KSPDocsSite/class_scaled_space.html): `scaleFactor = 6000f`, `LocalToScaledSpace`, `ScaledToLocalSpace`, `originTarget`, `Toggle(CelestialBody,bool)`.
- **PSystemSetup** (https://kspmoddinglibs.github.io/KSPDocsSite/class_p_system_setup.html): `pqsToActivate = "Kerbin"`, `SetPQSActive/Inactive`, `SpaceCenterFacilities`, `LaunchSites`.
- **PSystemManager:** `OrbitRendererDataCache` (Dictionary<CelestialBody, OrbitRendererData>), `localBodies`, `scaledBodies`. These are used in Kopernicus and KittopiaTech.

### CommNet

- **CommNetNetwork** (https://kspmoddinglibs.github.io/KSPDocsSite/class_comm_net_1_1_comm_net_network.html): static `Reset()`, `Add/Remove(CommNode)`, `Add/Remove(Occluder)`, `QueueRebuild()`, protected `ResetNetwork()`.
- **CommNetBody** (https://kspmoddinglibs.github.io/KSPDocsSite/class_comm_net_1_1_comm_net_body.html): `body`, `occluder`, `CreateOccluder()`, `OnNetworkInitialized()`.
  - `CreateOccluder()` "creates a OccluderHorizonCulling with the CelestialBody's scaledRadiusHorizonMultiplier and scaledElipRadMult, multiplied by the CommNetParams occlusionMultiplier".

### GameEvents and Sun

- **GameEvents** (https://kspmoddinglibs.github.io/KSPDocsSite/class_game_events.html): `onVesselSOIChanged`, `onDominantBodyChange`, `onVesselGoOnRails/OffRails`, `onGameSceneLoadRequested`, `onLevelWasLoadedGUIReady`, `onGameStateSave/Load`, `onTimeWarpRateChanged`, `onPlanetariumTargetChanged`, `OnMapEntered`.
- **Sun** (https://kspmoddinglibs.github.io/KSPDocsSite/class_sun.html): `Sun.Instance`, field `sun` (CelestialBody), `AU`, `brightnessCurve`, `GetLocalTimeAtPosition(...)`, `SunlightEnabled(bool)`.

---

## 3. How existing mods move vessels

### 3.1 KSP Interstellar Extended: Alcubierre warp

Source: https://github.com/sswelm/KSP-Interstellar-Extended, `FNPlugin/Propulsion/AlcubierreDrive.cs`. The license is the custom "KSP Interstellar License".

**Engaging warp (lines 452–466).**

1. Store `_warpInitialMainBody = vessel.mainBody` and `_departureVelocity = vessel.orbit.GetFrameVel()`.
2. Compute `_headingAct = _activePartHeading * PluginSettings.Config.SpeedOfLight * selectedWarpSpeed`.
   - `SpeedOfLight` is `public int SpeedOfLight { get; private set; } = 299792458;` (`FNPlugin/PluginSettings.cs:17`).
   - A config node can override it (line 72).
3. Run `if (!vessel.packed) vessel.GoOnRails(); vessel.orbit.UpdateFromStateVectors(vessel.orbit.pos, vessel.orbit.vel + _headingAct, vessel.orbit.referenceBody, Planetarium.GetUniversalTime()); if (!vessel.packed) vessel.GoOffRails();`.

After this the vessel is on an extremely hyperbolic Kepler orbit, and stock SOI switching handles encounters.

**Heading change during warp (around lines 1690–1701).** It subtracts the old warp vector, adds the new one, and wraps the change in `OrbitPhysicsManager.HoldVesselUnpack()`.

**Exiting warp (around lines 522–571).** It removes the warp vector. It can optionally match the target's velocity, or circularize at apoapsis using a predicted `new Orbit(currentOrbit)` plus `UpdateFromStateVectors`.

**Safety limits.**

- `allowedWarpDistancePerFrame = c * TimeWarp.fixedDeltaTime * selectedWarpSpeed * headingModifier` (lines 395 and 1586).
- It drops out of warp when `distanceToClosestBody <= dropoutDistance` or when the vessel is inside an atmosphere (lines 1592–1594). The atmosphere check is skipped when `CheatOptions.IgnoreMaxTemperature` is on.
- Maximum warp is limited to `0.1 * cosineAngle * distanceToClosestBody / c / fixedDeltaTime` (line 1146).

**Develocitize (around lines 1711–1771, copied from HyperEdit).**

- It retries `UpdateFromStateVectors` with growing tiny retrograde velocities until the result is not NaN. The code comment says: "Extremely small velocities cause the game to mess up very badly".
- It then calls `HoldVesselUnpack(60)` (line 1723), puts all unpacked vessels on rails, copies the elements, and runs `Init(); UpdateFromUT(ut); orbitDriver.pos = orbit.pos.xzy; orbitDriver.vel = orbit.vel;`.

**Velocity changes.** It uses `vessel.orbit.Perturb(dv, UT)` when the vessel is packed and `ChangeWorldVelocity` otherwise (around lines 1525–1528).

**Lesson.**

- A "warp drive" in KSP is just a huge Δv applied on rails.
- At c, each 0.02 s frame moves 6000 km.
- **Corrected:** at 100 000× rails warp that is about **6×10¹¹ m (6×10⁸ km) per frame**. The original report said 2×10¹¹ m.
- That step size is why KSPIE needs its drop-out logic.

### 3.2 HyperEdit: orbit teleport

Source: https://github.com/Ezriilc/HyperEdit, `Source/Model/OrbitEditor.cs`. License: GPL-3.

**`SetOrbit(this Vessel, Orbit)` (lines 250–290).**

1. Reject destinations above the reference body's SOI or below its radius.
2. Call `vessel.PrepVesselTeleport()` (`Source/Core.cs:422`). It clears `Landed`, `Splashed` and `landedAt`, and kills `LaunchClamp` parts.
3. Call `OrbitPhysicsManager.HoldVesselUnpack(60)` (inside try/catch) and `GoOnRails()` on all vessels.
4. Call `HardsetOrbit`, then `orbitDriver.pos = orbit.pos.xzy; orbitDriver.vel = orbit.vel;`.
5. Fire `GameEvents.onVesselSOIChanged` manually if the reference body changed.
6. Call `FloatingOrigin.ResetTerrainShaderOffset()`.

**`HardsetOrbit` (lines 306–330).**

- It copies the elements, assigns `referenceBody`, then runs `orbit.Init(); orbit.UpdateFromUT(UT)`. It is wrapped in `PrincipiaHackGravity()`/`PrincipiaUnhackGravity()` (`Source/PrincipiaWrapper.cs`).
- **Bug (confirmed).** It assigns `orbit.referenceBody = newOrbit.referenceBody` *before* it tests `if (orbit.referenceBody != newOrbit.referenceBody)`. The test is always false, so `OnReferenceBodyChange` never fires. Do not copy this pattern.

**`SetOrbit(this CelestialBody, Orbit)` (lines 292–302).** It runs `oldBody.orbitingBodies.Remove(body); newRef.orbitingBodies.Add(body); body.RealCbUpdate();`.

**`RealCbUpdate` (`Source/Core.cs:402–421`).**

- It calls `CBUpdate()` and `resetTimeWarpLimits()`. The latter throws an NRE when `TimeWarp.fetch == null`; HyperEdit catches it and logs "as expected".
- It recomputes `hillSphere = a(1-e)·∛(M/Mref)` and `sphereOfInfluence = a·(M/Mref)^0.4`. The code comment says "CBUpdate doesn't update hillSphere / Nor sphereOfInfluence".
- **Note.** HyperEdit's Hill formula has no factor of 3. Kopernicus uses the standard `a(1-e)·∛(M/(3(Mref+M)))`. Use the Kopernicus form.

### 3.3 KopernicusExpansion wormholes (used by Kcalbeloh)

Source: https://github.com/StollD/KopernicusExpansion-Continued, `src/KEX-Wormholes/WormholeComponent.cs`, `MakeOrbit()` (lines 188–228). License: GPL-3. The last commit is 9 April 2020, before KSP 1.12.

The sequence in `MakeOrbit()`:

```
FlightGlobals.overrideOrbit = true; FlightGlobals.fetch.Invoke("disableOverride", 2f);
vessel.Landed = false; vessel.Splashed = false; vessel.SetLandedAt("");
vessel.KillPermanentGroundContact(); vessel.ResetGroundContact();
FlightGlobals.currentMainBody = reference; OrbitPhysicsManager.SetDominantBody(reference);
foreach vessel: if (!packed) GoOnRails();
foreach body: body.inverseRotation = false;
driver.orbit.referenceBody = reference; driver.updateFromParameters();
CollisionEnhancer.bypass = true;
FloatingOrigin.SetOffset(driver.vessel.transform.position);
OrbitPhysicsManager.CheckReferenceFrame(); OrbitPhysicsManager.HoldVesselUnpack(10);
GameEvents.onVesselSOIChanged.Fire(new HostedFromToAction<Vessel,CelestialBody>(v, old, reference));
vessel.IgnoreGForces(20);
```

**Which names are documented (corrected).**

- `FlightGlobals.overrideOrbit`, `Vessel.KillPermanentGroundContact` and `Vessel.ResetGroundContact` **are documented** 1.12.4 members (class_flight_globals, class_vessel). Their semantics are not documented.
- `disableOverride` is a private method called through `Invoke`. It is undocumented.
- `CollisionEnhancer.bypass` is undocumented. It is also used in KSPCommunityFixes `Performance/CollisionEnhancerFastUpdate.cs:59`.
- Behaviour on 1.12.5 is UNVERIFIED.

**Kcalbeloh README** (https://github.com/jcyuan06/Kcalbeloh-System, lines 116–120, 166–172, 229–232):

- The jump triggers when periapsis is below 30 km of the wormhole body.
- The systems are 271.8 Tm apart. `DistanceFactor` goes up to 100×, and `DistanceFactor = 0` makes Kerbol orbit Kcalbeloh.
- "You cannot communicate through the wormhole."
- With Principia installed, the wormholes are auto-disabled.

### 3.4 Randomized-KSP-Systems: pool re-skin plus vessel parking (closest prior art)

License: GPL-2. Do not copy code from it.

- **Trigger.** The `Hyperdrive` PartModule only allows a jump while orbiting the star.
- **Re-skin.** `WarpDrive.Warp(seed)` re-seeds the RNG and calls `SolarData.CreateSystem(seed)`. That re-randomizes the stock bodies.
  - `OrbitRandomizer.Apply()` sets `planet.sphereOfInfluence`, then `orbitDriver.orbit = orbit; orbitDriver.UpdateOrbit();`.
  - `SolarData.ApplySystem()` clears every `orbitingBodies` list and rebuilds the tree.
- **Moving the traveller.** `PersistenceGenerator.WarpSingleVessel(oldSeed, newSeed, vessel)` (PersistenceGenerator.cs:92–127) does this:
  1. Removes the traveller from `FlightGlobals.Vessels`.
  2. Flushes the old system: `VesselManager.FlushVesselCache` (VesselManager.cs:55–90) writes a per-seed snapshot save.
  3. Despawns vessels in `PersistentVessel.Despawn` (PersistentVessel.cs:125–142) with `HighLogic.CurrentGame.DestroyVessel(v)`, `DestroyVesselComponents()` and `Destroy(gameObject)`. Then it clears `FlightGlobals.Vessels` and `flightState.protoVessels`.
  4. Spawns the new seed's vessels with `protoVessel.Load(HighLogic.CurrentGame.flightState)` and `GameEvents.onNewVesselCreated.Fire`.
  5. Re-adds the traveller and calls `FlightGlobals.ForceSetActiveVessel`.
  6. Rebuilds `Planetarium.Orbits` ("This updates the map view").
- **Returning.** "Return to Space Center" auto-jumps back to Kerbol. `RevertFlightReturn` reloads the Kerbol snapshot through `GamePersistence.LoadGame(...)`.
- **Lesson.** Juggling full save files per seed is fragile. Keep parked vessels as ConfigNodes in one `ScenarioModule`.

### 3.5 KittopiaTech: runtime body creation and deletion

Source: https://github.com/Kopernicus/KittopiaTech, `src/Model/Bodies.cs` (lines 46–305). License: MIT. This fork uses C# 12 collection expressions, so it is modern code, not the 2018 version.

**`Create()`:**

- Instantiates under an inactive holder.
- Sets `flightGlobalsIndex = FlightGlobals.Bodies.Count` (line 103).
- Remaps `ScaledMovement` and sets `body.MapObject`.
- Copies the `PSystemManager.OrbitRendererDataCache` entry (lines 146–161).
- Adds the body to `localBodies`, `scaledBodies`, `FlightGlobals.Bodies`, `PlanetariumCamera.fetch.targets` and the parent's `orbitingBodies`.

**`Delete()`:**

- Removes the body from `orbitingBodies`, `localBodies`, `scaledBodies`, `PlanetariumCamera.fetch.targets` and `Planetarium.Orbits`.
- Sets `sphereOfInfluence = hillSphere = 0` ("Nothing finds it as a main body any more") and deactivates the GameObjects.
- **The body stays in `FlightGlobals.Bodies`.**
- It refuses when any vessel or proto-vessel has `orbitSnapShot.ReferenceBodyIndex == body.flightGlobalsIndex`.
- **It also refuses when the body still has `orbitingBodies` (line 274).** Hide moons before their parent.

**`SyncParent()` / `ApplyHooks.FinalizeOrbit`.** Code must move the body between `orbitingBodies` lists and call `orbit.Init()` itself.

### 3.6 Kopernicus runtime pieces to re-implement

Source: https://github.com/Kopernicus/Kopernicus. License: LGPL-3, so clean-room these or accept the LGPL obligations.

**Re-parent** (`RuntimeUtility/RuntimeUtility.cs` `ApplyOrbitPatches`, lines 515–565):

1. `oldRef.orbitingBodies.Remove(body)`.
2. Load the orbit.
3. `newRef.orbitingBodies.Add(body)`.
4. Sort by `orbit.semiMajorAxis`.
5. `orbit.Init()`.
6. Compute SOI `a·(M/Mref)^0.4` and Hill `a(1-e)·∛(M/(3(Mref+M)))`. These are computed only when they are not set explicitly in config (`!body.Has(...)`).

**Other SOI and Hill behaviour to note.**

- **Periodic recompute.** Kopernicus also recomputes SOI and Hill periodically at runtime (`hillSphereRecomputeTimer > 8725`, lines 260–281). This hints that something can drift or reset these values. **Re-assert explicit SOI values, ProxyStar in particular, after scene loads and periodically.**
- **Clamping.** `Configuration/OrbitLoader.cs` (lines 387–431) clamps SOI to at least `Radius*SOI_MIN_RADIUS_MULTIPLIER` or `Radius+SOI_MIN_ALTITUDE`, and sets the root SOI and Hill to PositiveInfinity.
- `RnDFixer` separately patches the R&D archive tree.

**Star switching** (`RuntimeUtility/StarLightSwitcher.cs:56–97`, `StarComponent.SetAsActive`). It sets:

- `KopernicusStar.Current`;
- `ModuleDeployableRadiator.trackingBody`, plus `GetTrackingBodyTransforms()`;
- the shifter's `ApplyAmbient()/ApplyPhysics()`, which set `PhysicsGlobals.SolarLuminosityAtHome/SolarInsolationAtHome` (`Components/KopernicusStar.cs:514`);
- `GalaxyCubeControl.Instance.sunRef`;
- every `SkySphereControl.sunRef`.

It then fires `OnRuntimeUtilitySwitchStar`. **Correction:** `SunFlare.Instance` is reassigned elsewhere, in `Components/KopernicusStar.cs:423`, not in SetAsActive.

**Replacing Sun.** `ApplyStarPatchSun` (`RuntimeUtility.cs:351–375`) `DestroyImmediate`s the stock `Sun.Instance` component and replaces it with a subclass through `CopyObjectFields`. It does the same for SunFlare. `GetLocalTimeAtPosition` is overridden to use the current star (`KopernicusStar.cs:686–704`).

**Precise floating origin** (`RuntimeUtility/PreciseFloatingOrigin.cs:12–91`).

- **The bug.** Stock `PSystemSetup.SetMainMenu/SetSpaceCentre/SetTrackingStation/SetEditor` call `FloatingOrigin.SetOffset` with the *float* KSC transform position. This causes the "garbled KSC effect". `FlightDriver.Start` has the same problem for the focus vessel: an error of 50–250 km for a vessel at Eeloo.
- **The fix.** Kopernicus transpiles these to use double positions:
  - KSC: `homeBody.position + homeBody.rotation * ksc.planetRelativePosition`.
  - Focus vessel: `orbit.referenceBody.position + orbit.pos - driverTransform.rotation*localCoM`.
- **We will hit this constantly, because vessels sit 10¹³ m from home. Reimplement it.**

**Orbit-line flicker.** `FixFlickeringOrbitLines` sets `PlanetariumCamera.Camera.farClipPlane = 1e14f` only on 1.9 and 1.10 (`RuntimeUtility.cs:775–782`). It is not applied on 1.12.5, but it shows how fragile scaled space is at range.

**Moon home world** (`Patches/MoonHomeWorld.cs:41–103`). It patches:

- `CometManager.GenerateHomeSpawnDistance`;
- `CometVessel.OnStart` and `UpdateVFXDimensions`;
- `SentinelScenario.SpawnComet`;
- `UIWarpToNextMorning.Setup` and `CalculateTimeToDaylightFromVessel`;
- `Planetarium.FindRootBody`.

These show which stock systems assume a fixed home-to-star relationship.

### 3.7 Principia

Source: https://github.com/mockingbirdnest/Principia. License: MIT.

- **Body orbits.** `ksp_plugin_adapter/ksp_plugin_adapter.cs` `UpdateBody` (line 501) rewrites each body's `Orbit` every frame. It uses `UpdateFromStateVectors` on a copy, copies the elements, then runs `Init()`, `UpdateFromUT()`, `CBUpdate()`, `UpdateFromStateVectors` and `CBUpdate()`. Line 507 reads "TODO(egg): Some of this might be be superfluous and redundant."
- **Floating origin.** It assigns `krakensbane.FrameVel` at line 1739. Line 1741 reads "We cannot use FloatingOrigin.SetOffset to move the world here, because … that does not move the bubble relative to the rest of the universe". It shifts `celestial.position` and `vessel.SetPosition(...)` instead.
- **Interstellar distances.** Kcalbeloh's README says that with Principia, Kerbol is forced to orbit Kcalbeloh because "Principia cannot handle interstellar distances".
- **Recommendation: declare Principia incompatible.**

### 3.8 Multi-system Kopernicus packs and scale data

- **Infinite Discoveries Galaxy Mode** (https://github.com/Sushutt/Infinite-Discoveries, `Infinite_GalaxyMode/`, GPL-3):
  - Renames the root into the black hole "Kagittarius-A*", with radius 10 km and mass 7.52e28 (`KagittariusA.cfg:15–17`).
  - Adds `newSun` at `semiMajorAxis = 20580973840000` (2.06×10¹³ m, `newSun.cfg:59`).
  - Kerbin needs `PostSpawnOrbit { referenceBody = newSun }` (`SystemFix.cfg:19–23`). The link to the driver reversal is *our inference*; the cfg does not say why.
- **Kcalbeloh:** 2.718×10¹⁴ m, and up to 100× (about 2.9 ly).
- **Forum (search snippets only, 403 on fetch):**
  - The Kopernicus "Interstellar Consortium" proposed a unit "ki" = 10¹³ m as a practical limit. Its goals included preventing star SOI collisions and "infinite sunlight" (https://forum.kerbalspaceprogram.com/topic/177439-kopernicus-interstellar-consortium).
  - Millimetre accuracy holds within about 10¹⁴ m of the origin (https://forum.kerbalspaceprogram.com/topic/79536-early-development-024-kopernicus-planetary-system-modifier/page/27).
  - There are reports of navball oddities at interstellar map zoom (https://forum.kerbalspaceprogram.com/topic/200143-112x-kopernicus-stable-branch-last-updated-march-18th-2025/page/24).
  - Galaxies Unbound uses 1/100 of real interstellar distances (https://forum.kerbalspaceprogram.com/topic/198895-111x-1123-galaxies-unbound-a-stellar-odyssey-131143-27june-2023/).
  - See also https://forum.kerbalspaceprogram.com/topic/204716-distance-between-star-systems.
- **Kopernicus watchdog body.** `Injector.cs:379` checks for a "KopernicusWatchdog" helper body.

### 3.9 Time warp extension (TimeControl)

Source: https://github.com/linuxgurugamer/TimeControl, `TimeControl/RailsWarpController.cs:491–516`.

- It `Array.Resize`s `TimeWarp.fetch.warpRates`.
- **Every** `CelestialBody.timeWarpAltitudeLimits` must be resized to the same length.

### 3.10 KSPCommunityFixes patches relevant to warp and teleports

Source: https://github.com/KSPModdingLibs/KSPCommunityFixes, `KSPCommunityFixes/BugFixes/*`.

- **`TimeWarpBodyCollision`.** Stock `ClampRateToOrbitTransitions` can let you "warp all the way through the SOI and sometimes even through the body". The patch treats the transition as a warp-to point.
- **`TimeWarpOrbitShift`.** Entering rails warp while the game is lagging shifts the orbit. The patch forces a dt of 0.02 for one frame (issue #170).
- **`FlightSceneLoadKraken`.** Sets `Time.maximumDeltaTime = 0.02` for 50 frames after a Flight load, then restores it to `Clamp(PHYSICS_FRAME_DT_LIMIT, 0.03, 0.12)`.
- **`FixGetUnivseralTime`.** In the editor, or when `Planetarium.fetch == null`, it returns `HighLogic.CurrentGame?.UniversalTime ?? 0d`.
- **`PatchedConicEncounterFlickering`.** Replaces the buggy 1.8+ `_SolveSOI` solver with `Orbit._SolveSOI_BSP`.
- `Performance/CollisionEnhancerFastUpdate.cs:59` references `CollisionEnhancer.bypass`.

**Recommend KSPCF.**

### 3.11 CommNet

- **RealAntennas** (https://github.com/KSP-RO/RealAntennas, `src/RealAntennasProject/Network/RACommNetNetwork.cs:31–68`, `RACommNetScenario.cs`):
  - It rebuilds the network through `ResetNetwork()` and `GameEvents.CommNet.OnNetworkInitialized.Fire()`, and rebuilds homes with `UnloadHomes(); BuildHomes();`.
  - **It warns that static `CommNetNetwork.Reset()` invokes the base-class `ResetNetwork`.** A mod that subclasses the network (RealAntennas, CommNetConstellation) therefore loses its override.
- **Recommendation.** Detect subclassing mods and use their reset path, or fire `OnNetworkInitialized`. Use plain `CommNetNetwork.Reset()` only on stock.
- Whether the occluder caches the radius or reads it live is **UNVERIFIED**.

---

## 4. The three options evaluated

### Option A: continuous flight with re-rooting and shifting origins

**Precision.** Double spacing is ulp(x) = 2^(⌊log₂x⌋−52), recomputed by the fact-check:

| Value | Spacing |
|---|---|
| 10¹³ m | 1.95 mm |
| 10¹⁴ m | 15.6 mm |
| 1 ly | 2 m |
| 5×10²⁰ m | 65.5 km |

Vessel *relative* math survives because orbits are relative to the reference body.

**Rendering.** 1 ly / 6000 is about 1.6×10¹² scaled units. At that magnitude float spacing is about 1.3×10⁵ units, so the camera clip planes and jitter both break.

**Re-rooting.** Changing `Planetarium.fetch.Sun` or the reversed chain at runtime has no precedent in the mods surveyed. **High risk.**

**Time.**
- At c, 1 ly takes about 3.15×10⁷ s, or about 315 s of real time at 100 000×.
- At 0.01c it takes about 9 hours of real time per ly.

**Verdict.** Use continuous flight only inside a system, out to R_exit.

### Option B: deep-space state plus pool swap (recommended core)

**How it works.**

1. The vessel flies normally until `r > R_exit` from the current star.
2. It then becomes a **data-only traveller**. A `ScenarioModule` holds its galactic position and velocity (in doubles), its destination and its arrival UT.
3. The player either coasts on a stock hyperbola, or uses "Engage interstellar cruise" to advance UT and swap.

**Advantages.**
- Stock physics never goes beyond about 10¹³ m.
- Old-system vessels are analytic, so parking them is lossless.

**Cost.** The swap sequence (section 6).

### Option C: jump-drive teleport

- Uses the same swap, triggered by a part or event, with little or no UT advance.
- Precedents: Randomized-KSP-Systems and the KEX wormholes.
- **Recommendation.** Build one swap machinery and expose both triggers.

---

## 5. Recommended world layout: two-tier pool with a proxy star

**Root (index 0) is the home star and is never re-skinned.** The reasons are:
- the `reverse` chain (section 2);
- KSC and `PSystemSetup.pqsToActivate`;
- comets and Sentinel;
- R&D;
- `FlightGlobals.GetHomeBody()` and `Planetarium.fetch.Home`.

**The home planets stay as they are.**

**ProxyStar slot.**
- A body with `isStar = true`, orbiting the root at D_proxy of about 1–3×10¹³ m.
- **Set `sphereOfInfluence` explicitly to about 0.3–0.4 × D_proxy**, keeping it clear of the home system's extent.
- Re-assert the SOI after loads, because Kopernicus-style periodic recompute or other code may reset it (section 3.6).
- Patched conics only care about the dominant body, so D_proxy need not equal the true distance.

**Foreign pool slots.**
- N planets and M moons under ProxyStar, created once in a stable order.
- Hide unused slots the KittopiaTech way, children first.

**Re-skinning ProxyStar.** Update mass and `gravParameter` (through `CBUpdate()`), radius, luminosity curves, scaled mesh and flare.

**Save versioning (added).** If the pool size N or slot order changes between mod versions, the `flightGlobalsIndex` assignments shift and saves corrupt.
- Store `poolVersion`, the slot counts and the slot-role map in the ScenarioModule.
- Refuse to load, or migrate, on a mismatch.
- Append new slots only at the end.

**Making home poolable too** remains an open question. Do not attempt it for v1.

---

## 6. Minimal-risk swap sequence (save and scene load; do not swap in flight)

The traveller is the active vessel V, leaving S_old for S_new.

1. **Gate.** All of these must hold:
   - V is beyond R_exit (B), or the jump part is activated (C).
   - V is not landed or splashed.
   - V's `referenceBody` is the current star.
   - V is not in an atmosphere.
   - Maneuver nodes are cleared.
   - EVA kerbals and debris are handled.
2. **Freeze.**
   - `TimeWarp.SetRate(0, true)`.
   - `OrbitPhysicsManager.HoldVesselUnpack(n)`, then `GoOnRails()` on all loaded vessels.
   - Read V's state with `orbit.getRelativePositionAtUT(UT)` and `getOrbitalVelocityAtUT(UT)`.
   - **Frame warning (added).** These return KSP's orbit frame, which is swizzled relative to Unity world space. HyperEdit and KSPIE convert with `orbit.pos.xzy` when writing `orbitDriver.pos`. Keep all arrival math in the orbit frame and never mix in `transform.position` or world velocities. The exact axis convention of each getter is UNVERIFIED on 1.12.5; unit-test it.
3. **Compute arrival.**
   - `Δt = distance / v_cruise`.
   - The inbound state starts at R_entry, inside the new star's SOI with margin.
   - `v = v_ship − v_star` (galactic), clamped or chosen by design.
   - Build a **fresh** `Orbit` with `UpdateFromStateVectors(pos, vel, newStarSlot, UT_arrival)`, then copy its elements. Never pass a near-zero velocity (Develocitize, section 3.1).
4. **Park S_old vessels.**
   - For every `ProtoVessel` except V whose `orbitSnapShot.ReferenceBodyIndex` (or landed body) is in S_old's slot set:
     - `pv.Save(node)` into the ScenarioModule under `SYSTEM[id]`;
     - remove it from `flightState`;
     - if it is loaded, destroy it the Randomized-KSP-Systems way (`DestroyVessel`, `DestroyVesselComponents`, `Destroy(gameObject)`). This is **UNVERIFIED on 1.12.5**.
   - Never park home-system vessels.
5. **Advance time (B only).** `Planetarium.SetUniversalTime(UT + Δt)` while everything is on rails (HyperEdit `Source/Model/MiscEditor.cs:20`).
6. **Persist.** `GamePersistence.SaveGame(name, HighLogic.SaveFolder, SaveMode.OVERWRITE)` (Kerbalism `src/Kerbalism/Utility/GotoVessel.cs:8,23`).
7. **Leave flight.** `HighLogic.LoadScene(GameScenes.TRACKSTATION)` or SPACECENTER.
8. **Re-skin the pool** (main thread, nothing loaded). For each slot:
   - **Physical:** `Radius`, `GeeASL`/`Mass`/`gravParameter`, atmosphere fields (HyperEdit `PlanetEditor.CopyTo`), `rotationPeriod`, `initialRotation`, `tidallyLocked`, `isStar`, `bodyName`/`bodyDisplayName`. See section 6a for naming.
   - **Orbit:** copy elements or call `SetOrbit`, then `Init()` and `UpdateFromUT(UT)`.
   - **Tree:** fix `orbitingBodies` and sort by SMA.
   - **Derived:** `CBUpdate()`, then explicit SOI and Hill (CBUpdate does not set them), then `resetTimeWarpLimits()` (guard the NRE).
   - **Map:** `PlanetariumCamera.fetch.targets`, `Planetarium.Orbits`, `PSystemManager.OrbitRendererDataCache[body]`, and the renderer `drawMode`.
   - **Star:** the checklist from section 3.6, plus the solar flux patches (section 6b).
   - **PQS and scaled space:** rebuild them (another topic).
   - **CommNet:** reset it (section 3.11).
9. **Re-inject S_new vessels (corrected).**
   - Use `new ProtoVessel(node, HighLogic.CurrentGame)`, then `protoVessel.Load(HighLogic.CurrentGame.flightState)`, then `GameEvents.onNewVesselCreated` (Kopernicus `RuntimeUtility/DiscoverableObjects.cs:303–310`; Randomized-KSP-Systems `PersistentVessel.cs:125–126`).
   - Kopernicus does not call `protoVessels.Add` directly.
   - Write V's new `OrbitSnapshot` into its proto.
10. **Enter flight.** `FlightDriver.StartAndFocusVessel(saveName, indexOfV)` (Kerbalism `GotoVessel.cs`; SCANsat `SCANsat/SCANquickload.cs:64`; KSPTrajectories `src/Plugin/Utilities/DebugFastStart.cs:109`), with the precise-floating-origin fix applied.

**In-flight swap (fallback).** This is the KEX sequence, plus a `Planetarium.Orbits` rebuild, plus `FloatingOrigin.SetOffset` from doubles. Doing a PQS re-skin while in FLIGHT is UNVERIFIED.

**Which scene to swap in.** TRACKSTATION is preferred, because it has no active vessel. SPACECENTER forces home PQS, which is acceptable. Re-skin before `onLevelWasLoadedGUIReady`, or behind a blocking overlay.

### 6a. Body identity: science, progress, contracts (added)

**The problem.** Stock science subject IDs have the form `experiment@<BodyName><Situation>[biome]`. Several other systems also key on `bodyName` or on the body:
- ProgressTracking per-body nodes;
- `CelestialBodyScienceParams`;
- contracts (FinePrint, Contract Configurator);
- body-discovery mods (ResearchBodies).

Re-skinning a slot under the *same* internal name would merge science and achievements across systems. Renaming it changes keys under contracts and progress nodes that already exist. These keys were not verified in code during this research: **UNVERIFIED, needs a decompile or test**.

**Strategy.**
- Give each materialized body a globally unique, stable internal `bodyName` derived from `(systemId, ordinal)`, for example `PG_<systemHash>_<n>`. Show the friendly or renamed label only through `bodyDisplayName`.
- Expect stock ProgressTracking and contracts to hold references to bodies that are currently not materialized. Park or suspend per-system contract and progress state, or restrict contracts to the home system in v1.
- `ScienceSubject` entries for absent systems stay in R&D under their unique names, which is harmless.
- The R&D archive tree needs patching for pool bodies, as Kopernicus does with `RnDFixer`.

### 6b. Solar flux, thermal and lighting for a non-root star (added)

**The problem.** `PhysicsGlobals.SolarLuminosityAtHome/SolarInsolationAtHome` are set by the Kopernicus shifter (`KopernicusStar.cs:514`). Kopernicus ships its own `KopernicusSolarPanel` for multi-star setups. That suggests the stock `ModuleDeployableSolarPanel` and vessel solar flux are computed against the root sun, which would give about zero flux at a ProxyStar 10¹³ m away. This is **UNVERIFIED** in decompiled stock code.

**Plan.**
- Harmony-patch, or replace like Kopernicus `ApplyStarPatchSun`, the `Sun.Instance` component so that it reports the current star.
- Redirect the radiator `trackingBody`.
- Patch the solar panel tracking or flux reads that use `Planetarium.fetch.Sun`. Identify the exact methods by decompiling 1.12.5.
- Recompute `SolarLuminosityAtHome` for the current star.
- Dim or disable the root sun's light and flare while away. Otherwise Kerbol lights the foreign system from 10¹³ m. This is the "infinite sunlight" problem named by the Interstellar Consortium.
- Visual mods (Scatterer, EVE, Parallax) assume one sun or Kopernicus stars. Their per-star behaviour is UNVERIFIED and is covered under the rendering and lighting topic (06).

### 6c. Spawners, alarms and map after a swap (added, mostly UNVERIFIED)

**Spawners.** `ScenarioDiscoverableObjects` (asteroids) and `SentinelScenario`/`CometManager` (comets) spawn objects referenced to bodies. Kopernicus patches the comet and Sentinel home-orbit reads (`MoonHomeWorld.cs`).
- Objects spawned around the root while away are home-system objects. Do not park them.
- Objects spawned around pooled slots must be parked with that system on the next swap.
- Consider suppressing spawns for foreign slots, for example the way Kopernicus `DiscoverableObjects` controls spawning per body.

**Alarms.** Stock `AlarmClockScenario` and KAC alarms tied to parked vessels or to pooled bodies go stale. Remove or suspend them on park and restore them on re-inject. **UNVERIFIED API.**

**Map.**
- Hidden bodies must have their orbit renderers off, through `OrbitRendererBase.drawMode` (class_orbit_renderer_base), and must be removed from `Planetarium.Orbits` so the Tracking Station does not draw them.
- KerbNet and ground stations exist only in the home system. CommNet connectivity in foreign systems needs a design decision.

---

## 7. Time warp and UT precision

**UT spacing (double):**

| UT (s) | Spacing |
|---|---|
| 10⁹ | 1.2×10⁻⁷ s |
| 10¹² | 1.2×10⁻⁴ s |
| 10¹⁵ | 0.125 s (larger than the 0.02 s step) |
| 6.3×10¹⁵ | about 1 s |

**Hard rule: keep UT ≤ about 10¹² s.** The Kerbin year is about 9.2×10⁶ s (approximate stock value, UNVERIFIED).

**Budget UT skips.** Cap total cruise time, or use the "jump" fiction with small UT advances.

**Extending rails warp.**
- Resize `warpRates` together with every `timeWarpAltitudeLimits` (TimeControl).
- At 10⁷× a frame is about 2×10⁵ s, which steps over SOIs. Restrict high rates to `r > R_exit` and use KSPCF `TimeWarpBodyCollision`.
- Prefer `SetUniversalTime` skips.

**Extreme hyperbolas.** The hyperbolic solve uses sinh/cosh, and it can overflow at large |M|. Re-epoch V at swap. Stock overflow thresholds are UNVERIFIED.

**Patched conics on extreme hyperbolas (added).**
- With SMA around −10¹³ m and e ≫ 1, it is UNVERIFIED how `PatchedConicSolver`, maneuver nodes and the encounter solver behave, including the 1.8+ `_SolveSOI` flicker that KSPCF fixes.
- It is also UNVERIFIED whether the patch limit (UNVERIFIED name; a "patchesAheadLimit"-type setting) reaches a ProxyStar SOI that is 10¹³ m out.
- Mitigation: spawn V *inside* the destination SOI on an already-aimed hyperbola, so no cross-SOI prediction is needed across interstellar range.

---

## 8. Galactic-scale motion

**Numbers.**
- The Sun moves at about 230 km/s, about 8 kpc out, with a period of about 220–250 Myr (https://en.wikipedia.org/wiki/Galactic_year uses 225 Myr; https://public.nrao.edu/ask/orbital-period-of-the-sun-in-the-milky-way-galaxy/ gives about 226 Myr).
- That gives ω ≈ 9×10⁻¹⁶ rad/s and about 7×10¹⁴ m of travel per century.
- Peculiar drift is 10–30 km/s, about 3–10×10¹³ m per century.

**Recommendation.**
- Store star positions in a co-rotating frame as static hierarchical data, which keeps hash determinism trivial.
- Compute analytic galactic elements for display only.
- An optional deterministic peculiar velocity sets v∞ at arrival. Linear drift should be off by default.
- Scale velocities consistently if distances are scaled to Kerbal size (Galaxies Unbound uses 1/100).

---

## 9. Live orbital values in the UI without physics cost

- **Materialized bodies and vessels.** Use stock `Orbit` getters (`getOrbitalVelocityAtUT`, `getRelativePositionAtUT`, `trueAnomaly`, `period`, `ApA/PeA`, `timeToAp`). This is cheap analytic math.
- **Data-only bodies.** Use our own struct-based double Kepler propagator.
  - Cache n and the rotation matrix, and use Newton iteration with a hyperbolic branch.
  - It runs on a background thread and marshals results to the main thread.
  - Never create stock `Orbit` objects for these bodies, because `Orbit` needs a `referenceBody`.
- **Throttle.**
  - Update only visible rows, at 4–10 Hz.
  - Format strings only when the displayed digits change.
  - Update distant stars at about 1 Hz, or on hover.

---

## 10. Vessels in the old system

- **Parking is lossless.** On-rails and unloaded vessels are a `ProtoVessel` plus an `OrbitSnapshot` (analytic). Landed vessels keep latitude, longitude, altitude and `situation`.
- **Index quirk.** `ReferenceBodyIndex` is a slot, not a body identity. On every swap:
  - Park every vessel in the foreign slot range: debris, asteroids, comets, flags and EVA kerbals included.
  - Store `(systemId, slotRole)` with each parked vessel.
  - Assign slots deterministically.
  - After the swap, scan for vessels added by other mods.
- **Uninstall safety.** Saves made while away reference indices beyond the stock bodies. Provide a "return home before uninstall" tool.
- **Nearby loaded vessels (corrected numbers).** VesselRanges `orbit` defaults are load 2.25 km and unload 2.5 km, with pack/unpack at 350 m/200 m. By default, refuse the jump while other loaded, undocked vessels are within the load range, or carry them along as a formation.

---

## 11. Quirks and gotchas

1. **The root SOI is infinite.** Define R_exit yourself. ProxyStar needs an explicit finite SOI, which must be re-asserted (section 3.6).
2. **`CBUpdate()` does not recompute SOI or Hill** (HyperEdit `Core.cs`). Use the Kopernicus formulas, or explicit values.
3. **`orbitingBodies` is maintained by hand** and must be sorted by SMA.
4. **The `OrbitDriver.reverse` chain follows `FlightGlobals.currentMainBody`** (corrected; in-flight behaviour UNVERIFIED). Never re-skin the home chain, and keep pool chains consistent.
5. **HyperEdit `HardsetOrbit` never fires `OnReferenceBodyChange`.** Fire `onVesselSOIChanged` yourself.
6. **Tiny velocities produce NaN orbits.**
7. **The floating-origin float bug** on scene switches and in `FlightDriver.Start`.
8. **`Planetarium.Orbits` holds stale drivers.** Rebuild it.
9. **`FlightGlobals.Bodies` never shrinks.** Hide bodies, children first.
10. **`resetTimeWarpLimits()` throws an NRE without `TimeWarp.fetch`.**
11. **The warp-rate arrays must match in length.**
12. **High warp steps over SOIs.** There is an orbit shift when warp starts during lag, and a kraken on flight load (KSPCF patches).
13. **Krakensbane.** Call `Krakensbane.ResetVelocityFrame(...)` after setting world velocities directly ("Use this if setting the worldspace velocity of vessels directly"). Prefer on-rails teleports.
14. **Principia is incompatible.**
15. **"Sun" is a singleton** (section 6b).
16. **CommNet.** Occluders are built from scaled radii. Static `Reset()` breaks subclassing mods. DSN range from home will not reach 10¹³ m.
17. **Rotating frame.** KEX sets `inverseRotation = false` on all bodies and then calls `CheckReferenceFrame()`. Alternatively, teleport only from orbit or deep space.
18. **Comets, Sentinel and warp-to-morning read the home orbit.** A permanent home avoids this. Do not park home-system asteroids.
19. **Scaled-space float range.** Do not materialize stars at light-year distances.
20. **`HoldVesselUnpack` frame semantics are disputed.** Use generous values.
21. **Orbit-frame swizzling (`.xzy`).** Do not mix in world-space vectors (section 6).
22. **Science and progress are keyed by body name** (section 6a).
23. **Pool-layout changes corrupt saves.** Version the pool (section 5).

---

## 12. Licensing (added)

| Source | License | Implication |
|---|---|---|
| Kopernicus | LGPL-3 | Porting PreciseFloatingOrigin, StarLightSwitcher or ApplyOrbitPatches verbatim brings LGPL obligations. |
| HyperEdit | GPL-3 | Clean-room only, unless the mod is GPL-3. |
| KopernicusExpansion-Continued | GPL-3 | Clean-room only, unless the mod is GPL-3. |
| Infinite Discoveries | GPL-3 | Data reference only. |
| Randomized-KSP-Systems | GPL-2 | Clean-room only. |
| KSP Interstellar Extended | custom "KSP Interstellar License" | Do not copy code. |
| Principia | MIT | Permissive. |
| KittopiaTech | MIT | Permissive. Its hide/show recipe can be adapted with attribution. |
| Kerbalism | public domain | Free to reuse. |

**Recommendation.** Choose the project license early. Reimplement behaviours from these descriptions rather than copying code.

---

## 13. Recommendations

1. **Architecture.**
   - The root is the permanent home.
   - One ProxyStar at about 1–3×10¹³ m with an explicit SOI (≤0.4·D_proxy), re-asserted after loads.
   - A fixed, versioned pool of slots in stable order.
   - Hide unused slots the KittopiaTech way, children first.
2. **Travel.** One `SystemSwapper` with two front-ends:
   - (B) cruise: exit radius, then a budgeted UT skip.
   - (C) jump: small UT skip.
   - No continuous flight beyond R_exit (A).
3. **Swap path.** Save, then TRACKSTATION or overlay, then re-skin, then re-inject through `ProtoVessel.Load(flightState)`, then `StartAndFocusVessel`. The in-flight swap is deferred.
4. **Reimplement cleanly:**
   - precise floating origin;
   - the star-switch checklist plus solar flux patches;
   - KittopiaTech hide/show;
   - re-parent, sort and SOI.
5. **Persistence.** One ScenarioModule holds:
   - parked vessels per system;
   - the traveller state;
   - the slot map and pool version;
   - the delta layer (favourites, renames).
   - Use unique internal body names per system.
6. **Numeric policy.**
   - Positions ≤ about 10¹⁴ m and UT ≤ about 10¹² s.
   - Re-epoch the traveller at swap.
   - Spawn V inside the destination SOI on a pre-aimed hyperbola.
7. **Galactic motion.** A static co-rotating frame; cosmetic analytic elements; peculiar velocity used only for v∞.
8. **UI.** Stock `Orbit` for the materialized system; a background-thread double Kepler mirror for data-only systems; visible rows only.
9. **Compatibility.**
   - Refuse Principia and Kopernicus multi-system packs.
   - Recommend KSPCF.
   - Use a CommNet reset that respects subclassing mods.
   - Fire `onVesselSOIChanged` and `onDominantBodyChange` where appropriate.
10. **Pre-swap checks.** Not landed and not in an atmosphere; no loaded neighbours (or carry them); nodes cleared; everything packed; warp at 1×.

---

## 14. Open questions

1. Can the home system be poolable? The recommendation is no for v1.
2. What are the 1.12.5 semantics of `FlightGlobals.overrideOrbit`, the private `disableOverride`, `CollisionEnhancer.bypass` and `Vessel.KillPermanentGroundContact`? The names are documented (except the last two named here), but their behaviour is not. Decompile to confirm.
3. Does stock move `OrbitDriver.reverse` onto the dominant body in flight? What happens when that body is a pool slot that gets re-parented?
4. How long does a PQS, scaled-mesh and ocean rebuild of a pool slot take outside flight, and does it leak? This gates the swap duration.
5. Which stock methods read `Planetarium.fetch.Sun` for solar panels, radiators, `Vessel.solarFlux` and heating? List them through a 1.12.5 decompile, for Harmony targets.
6. What are the overflow and NaN thresholds of stock `Orbit` for e ≫ 1 and large |M|? How do PatchedConicSolver and maneuver nodes behave there?
7. Is `ScaledSpace` re-centred on `originTarget`? Test in game.
8. How should background mods (Kerbalism, life support, contract deadlines) react to multi-year UT skips? Should we provide an API event?
9. CommNet in foreign systems: relay beacons or auto-connect? Is the occluder radius cached or live?
10. Do large `SetUniversalTime` jumps break `TimingManager`, `AlarmClockScenario`, or modules that integrate over dt?
11. Should the proxy distance vary with the true distance or stay fixed? Fixed is simpler; fake the light intensity with the curve.
12. Exactly how do ScienceSubject IDs, ProgressTracking and contracts react to a pool body being renamed (section 6a)?
13. Is the 1.12.4 to 1.12.5 API gap harmless (`timeWarpAltitudeLimits` and similar fields)?

---

## 15. Source index (local clones under /tmp/claude-0/research-clones/)

**KSP 1.12.4 API mirror:** https://kspmoddinglibs.github.io/KSPDocsSite/
- Pages used: class_planetarium, class_orbit_driver, class_orbit, class_celestial_body, class_flight_globals, class_vessel, class_proto_vessel, class_orbit_snapshot, class_orbit_physics_manager, class_krakensbane, class_floating_origin, class_time_warp, class_scaled_space, class_vessel_ranges, class_p_system_setup, class_p_system_manager, class_sun, class_game_events, class_planetarium_camera, class_orbit_renderer_base, class_comm_net_1_1_comm_net_body, class_comm_net_1_1_comm_net_network.
- Text copies are in `/tmp/claude-0/research-clones/web/*.txt`.

**Mod source:**
- KSP Interstellar Extended: https://github.com/sswelm/KSP-Interstellar-Extended (`FNPlugin/Propulsion/AlcubierreDrive.cs`, `FNPlugin/PluginSettings.cs`)
- HyperEdit: https://github.com/Ezriilc/HyperEdit (`Source/Model/OrbitEditor.cs`, `Source/Core.cs`, `Source/Model/PlanetEditor.cs`, `Source/Model/Lander.cs`, `Source/Model/MiscEditor.cs`, `Source/PrincipiaWrapper.cs`)
- KopernicusExpansion-Continued: https://github.com/StollD/KopernicusExpansion-Continued (`src/KEX-Wormholes/WormholeComponent.cs`, `License.txt`)
- Kopernicus: https://github.com/Kopernicus/Kopernicus (`src/Kopernicus/Patches/BodyHierarchy.cs`, `Patches/MoonHomeWorld.cs`, `RuntimeUtility/StarLightSwitcher.cs`, `RuntimeUtility/RuntimeUtility.cs`, `RuntimeUtility/PreciseFloatingOrigin.cs`, `Components/KopernicusStar.cs`, `Components/OrbitRendererUpdater.cs`, `Configuration/OrbitLoader.cs`, `Injector.cs`, `RuntimeUtility/DiscoverableObjects.cs`, `LICENSE`)
- KittopiaTech: https://github.com/Kopernicus/KittopiaTech (`src/Model/Bodies.cs`, `src/Model/ApplyHooks.cs`, `LICENSE`)
- Randomized-KSP-Systems: https://github.com/philotical/Randomized-KSP-Systems (`RandomizedSystems/Warp Drive/WarpDrive.cs`, `Vessels/VesselManager.cs`, `Vessels/PersistentVessel.cs`, `Save Games/PersistenceGenerator.cs`, `Randomizers/OrbitRandomizer.cs`, `Space Center/KSCReturn.cs`, `LICENSE`)
- Infinite Discoveries: https://github.com/Sushutt/Infinite-Discoveries (`Infinite_GalaxyMode/KagittariusA.cfg`, `newSun.cfg`, `SystemFix.cfg`)
- Kcalbeloh System: https://github.com/jcyuan06/Kcalbeloh-System (README)
- Principia: https://github.com/mockingbirdnest/Principia (`ksp_plugin_adapter/ksp_plugin_adapter.cs`)
- KSPCommunityFixes: https://github.com/KSPModdingLibs/KSPCommunityFixes (`BugFixes/TimeWarpBodyCollision.cs`, `TimeWarpOrbitShift.cs`, `FlightSceneLoadKraken.cs`, `FixGetUnivseralTime.cs`, `PatchedConicEncounterFlickering.cs`, `Performance/CollisionEnhancerFastUpdate.cs`)
- TimeControl: https://github.com/linuxgurugamer/TimeControl (`TimeControl/RailsWarpController.cs`)
- RealAntennas: https://github.com/KSP-RO/RealAntennas (`src/RealAntennasProject/Network/RACommNetNetwork.cs`, `RACommNetScenario.cs`)
- Kerbalism: https://github.com/Kerbalism/Kerbalism (`src/Kerbalism/Utility/GotoVessel.cs`)
- SCANsat (`SCANsat/SCANquickload.cs`)
- KSPTrajectories (`src/Plugin/Utilities/DebugFastStart.cs`)

**Forum (search snippets only):**
- https://forum.kerbalspaceprogram.com/topic/177439-kopernicus-interstellar-consortium
- https://forum.kerbalspaceprogram.com/topic/79536-early-development-024-kopernicus-planetary-system-modifier/page/27
- https://forum.kerbalspaceprogram.com/topic/200143-112x-kopernicus-stable-branch-last-updated-march-18th-2025/page/24
- https://forum.kerbalspaceprogram.com/topic/198895-111x-1123-galaxies-unbound-a-stellar-odyssey-131143-27june-2023/
- https://forum.kerbalspaceprogram.com/topic/204716-distance-between-star-systems

**Galactic year:**
- https://en.wikipedia.org/wiki/Galactic_year
- https://public.nrao.edu/ask/orbital-period-of-the-sun-in-the-milky-way-galaxy/
