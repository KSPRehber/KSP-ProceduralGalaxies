# Physics quirks, precision and the Kraken

Research report for KSP-ProceduralGalaxies: a standalone mod for KSP 1.12.5 with no Kopernicus dependency. This is the edited version: the original findings merged with a fact-check pass. Refuted claims are corrected, unverifiable ones are marked **UNVERIFIED**, and the gaps the fact-check found have short sections in §2b.

## TL;DR

- **Precision budget.** Unity `float` positions stop being accurate within about 1e4–1e5 m of the floating origin. KSP `double` (`Vector3d`, `Orbit`, `CelestialBody.position`) is millimetre-accurate out to about 1e13 m and metre-accurate out to about 1e16 m (a few light-years). Galaxy-wide positions therefore need hierarchical coordinates: an integer sector plus a local double offset.
- **Far-collider "sinking bug".** Any enabled collider more than 1e7 m from the origin makes PhysX raycasts fail, so wheels and legs sink and drills never touch ground. Kopernicus fixes this in `SinkingBugFix.cs`. Without Kopernicus, we must re-implement it, and our version must rebuild its collider cache every time pool bodies are re-skinned.
- **Float origin resets in stock.** Stock KSP resets the origin from *float* transforms in `PSystemSetup.Set*` and `FlightDriver.Start`. That is the cause of the "garbled KSC" effect and of errors of 50–250 km. We need our own port of Kopernicus `PreciseFloatingOrigin`.
- **Keep the root as the current star.** KSP assumes exactly one root (`Planetarium.fetch.Sun`) with an infinite SOI, and many stock and mod systems walk the tree from it. The plan is to re-skin the root as whichever star is current, and to keep every materialized body within about 1e12 m of it. 1e13 m is a hard ceiling.
- **Interstellar travel stays out of stock orbits.** Near-linear interstellar hyperbolas (e up to 1e9 or more) are numerically garbage in stock `Orbit`. Vessels in transit should be virtual vessels with their own propagation, handed off at a cut sphere.
- **Saves reference bodies by index.** A protovessel's `ORBIT` node stores `REF` = `flightGlobalsIndex`. Kopernicus remaps this through `IDENT`/UBI on `onProtoVesselLoad`/`onProtoVesselSave`. A stock vessel left orbiting a pool body will teleport when that body is re-skinned.
- **Reference-frame hazards.** Stale `inverseRotation` flags, landed vessels destroyed by frame switches, and stale stored rotations (KSPCF #166). Swap systems only when the active vessel is off the surface and in the inertial frame.
- **Ship or require KSPCommunityFixes-equivalent fixes:** BSP SOI solver, TimeWarpBodyCollision, TimeWarpOrbitShift, RestoreMaxPhysicsDT, FlightSceneLoadKraken, PackedPartsRotation and FixGetUnivseralTime. After every swap, clamp `Time.maximumDeltaTime` and hold vessel unpacking for many frames.
- **Do not trust default values.** Other mods change engine values at runtime: PhysicsRangeExtender (PRE) rewrites `FloatingOrigin.threshold` and `VesselRanges`. Read the live values rather than the documented defaults.
- **Small scaled bodies render black.** Bodies under about 409 m radius render black in ScaledSpace (Kopernicus #813, fixed only in late-2026 builds). Draw tiny moonlets and asteroids as points, or build their scaled meshes at a different scale.

---

## 0. Scope, method and source access

**Primary sources:**
- Local clones under `/tmp/claude-0/research-clones/`: KSPCommunityFixes (KSPCF), Kopernicus (master), Principia (`ksp_plugin_adapter`), HyperEdit, PhysicsRangeExtender (PRE), Sigma-Dimensions, KittopiaTech, Scatterer, MechJeb2, TimeControl and anatid.
- The KSP 1.12.4 Doxygen API mirror at https://kspmoddinglibs.github.io/KSPDocsSite/ . It has the same content as kerbalspaceprogram.com/ksp/api, and the public APIs of 1.12.4 and 1.12.5 are effectively identical.
- The Anatid XML API docs from the 0.2x era: https://raw.githubusercontent.com/Anatid/XML-Documentation-for-the-KSP-API/master/Assembly-CSharp.xml . These are useful for descriptions only and are **not** evidence of 1.12 behaviour.
- GitHub issue pages.

**Network limits in this session:**
- forum.kerbalspaceprogram.com returned 403.
- wiki.kerbalspaceprogram.com is behind a bot wall.
- bugs.kerbalspaceprogram.com does not resolve.

Claims that come from the forum or wiki are therefore based only on search snippets, and are labelled as such.

**Conventions:**
- **UNVERIFIED** means the claim was not seen in a primary source.
- **ANALYSIS** means my own derivation, usually IEEE-754 arithmetic.
- **Docs default** means the value is the documented field initializer. Runtime values were not tested in game.

---

## 1. Numeric foundations: float32 and float64 step sizes

Each cell is the spacing between adjacent representable values (ULP) at that magnitude. ANALYSIS, computed with `numpy.spacing`; the fact-check spot-checked these values and found them correct.

| Magnitude (m) | Example | float32 step | float64 step | Scaled-space float32 step in real m (×6000) |
|---|---|---|---|---|
| 1e4 | physics bubble | 0.98 mm | 1.8e-12 m | ~5.9 m |
| 1e6 | small-body radius | 6.25 cm | 1.2e-10 m | |
| 1e7 | collider threshold | **1 m** | 1.9e-9 m | |
| 1e9 | | 64 m | 1.2e-7 m | |
| 1.36e10 | Kerbin SMA | 1 024 m | 1.9e-6 m | ~1.5 km |
| 9e10 | Eeloo-ish | 8 192 m | 1.5e-5 m | ~6 km |
| 1e12 | | 65.5 km | 1.2e-4 m | ~96 km |
| 1e13 | "ki" unit, ~67 AU | **1 049 km** | 2 mm | ~768 km |
| 1e15 | | 67 000 km | 0.125 m | |
| 4.1e16 | ~4.3 ly | 4.3e9 m | **8 m** | |
| 9.46e17 | 100 ly | 6.9e10 m | 128 m | |
| 9.46e20 | 100 000 ly (galaxy) | 7e13 m | **131 km** (2^17 m) | |

How to read the last column: a real distance `x` becomes `x/6000` in scaled space. The step there is `spacing(x/6000)`, which is `spacing(x/6000) × 6000` in real metres. The original report's rows at 1e4 and 1e6 mislabelled this column, so I recomputed or blanked those cells. The rows from Kerbin SMA downward are consistent.

**Conclusions (ANALYSIS):**
- Anything KSP or Unity stores as `float` must stay within roughly 1e4–1e5 m of the floating origin.
- `double` is millimetre-accurate to about 1e13 m and metre-accurate to about 1e16 m. It cannot hold galaxy-wide positions, so galaxy coordinates must be `(int64 sector) + double local`.
- UT (double) step size:
  - 1.2e-7 s at 1e9 s (about 32 years)
  - 1.5e-5 s at 1e11 s
  - 1.2e-4 s at 1e12 s (about 31 700 years)
- At 3e4 m/s, a UT step of 1.2e-4 s means about 3.7 m of position quantisation. That causes jitter but does not break anything.
- KSP 1 uses 32-bit floats for rendering and rigid-body physics, plus a floating origin. This comes from a dev-diary search snippet (https://kerbalspaceprogram.com/news/dev-diaries-developer-insights-10-collisions); the page returned 404 when fetched.

---

## 2. Catalogue of quirks

### Q1. Unity `float` vs KSP `Vector3d`

- **Double precision:**
  - `CelestialBody.position` (`Vector3d`)
  - `Vessel.GetWorldPos3D()`. The doc text reads: "Get a double precision vector for the vessel's worldspace position (for when transform.position isn't accurate enough)".
  - `Vessel.CoMD`
  - `Orbit.pos`, `Orbit.vel` and all `Orbit` elements
  - `OrbitDriver.pos`
  - `CelestialBody.getRFrmVel(Vector3d)`
- **Float traps:**
  - `CelestialBody.GetObtVelocity()` returns `Vector3` (confirmed).
  - `FlightGlobals.getAltitudeAtPos` has both float and double overloads.
  - Every `transform.position` is float.
  - `Krakensbane.GetFrameVelocityV3f()` is the float variant of the frame velocity.
  - `ScaledSpace.ScaleFactor` and `InverseScaleFactor` are float.
- Sources: class_celestial_body.html, class_vessel.html, class_flight_globals.html, class_krakensbane.html, class_scaled_space.html (KSPDocsSite).
- **Stock bug: origin resets use float positions.** Stock calls `FloatingOrigin.SetOffset()` with the *float* KSC transform position in `PSystemSetup.SetMainMenu`, `SetSpaceCentre`, `SetTrackingStation` and `SetEditor`. The result is a garbled KSC. `FlightDriver.Start()` has the same problem; when switching from KSC to a vessel in Eeloo orbit it places the origin "between 50 and 250 km" from the vessel.
  - Kopernicus transpiles both calls. The KSC position becomes `homeBody.position + homeBody.rotation * ksc.planetRelativePosition`. The vessel position becomes `orbit.referenceBody.position + orbit.pos - comOffset`, with `comOffset = (QuaternionD)orbit.driverTransform.rotation * orbit.vessel.localCoM`.
  - Fact-check: confirmed verbatim, `Kopernicus/src/Kopernicus/RuntimeUtility/PreciseFloatingOrigin.cs` lines 10–97.
- **Mitigation:** never derive a world position from the `transform.position` of a distant object. Ship our own `PreciseFloatingOrigin` port.

### Q2. FloatingOrigin

- **Docs defaults** (class_floating_origin.html; confirmed):
  - `threshold = 500f` and `thresholdSqr`
  - `velForContinuous = 5000d` and `velForContinuousSqr`
  - `continuous`
  - `CoMRecalcOffsetMaxSqr = (10000d * 10000d)`, i.e. (10 km)²
  - `altToStopMovingExplosions = 10000d`
  - `offset`, `reverseoffset`, `outOfFrameAdditional`
- **Static API:** `SetOffset(Vector3d)`, `SetOutOfFrameOffset(Vector3d)` ("called by Krakensbane"), `SetSafeToEngage(bool)`, `ResetTerrainShaderOffset()`, `TerrainShaderOffset`, `Offset`, `OffsetNonKrakensbane`.
- **Runtime values are changed by other mods.** PRE calls `ApplyOriginThreshold(FloatingOrigin.fetch, PreSettings.GlobalRange * 1000f * 1.20f)`. That sets `threshold` and `thresholdSqr`, saves the previous values and restores them later (`PhysicsRangeExtender.cs` lines 289–339, confirmed). Our mod must read these values live and must not fight PRE over them.
- **What a shift does.** KSPCF `FloatingOriginPerf.cs` (lines 22–262, confirmed) mirrors stock `setOffset(refPos, nonFrame)`:
  1. Return early if `refPos` is invalid.
  2. `offsetNonKrakensbane = offset + nonFrame`.
  3. `bodies[i].position -= offsetNonKrakensbane` for **all** `FlightGlobals.Bodies`.
  4. For each vessel, `vessel.SetPosition(transform.position - vesselOffset)`. `vesselOffset` is `offsetNonKrakensbane` if the vessel is unloaded, packed or LandedOrSplashed, and `offset` otherwise.
  5. If `fo.offset.sqrMagnitude > CoMRecalcOffsetMaxSqr`, call `precalc.CalculatePhysicsStats()` on packed vessels.
  6. Move particles using the float-cast `offsetNonKrakensbaneF`.
  7. Call `FXMonger.OffsetPositions` while `ActiveVessel.radarAltitude < altToStopMovingExplosions`.
  8. Move `physicalObjects`.
  9. `TerrainShaderOffset += offsetNonKrakensbane`.
  10. `GameEvents.onFloatingOriginShift.Fire(offset, nonFrame)`.
- **Quirk: the terrain shader offset accumulates.** `TerrainShaderOffset` is a running sum. HyperEdit calls `FloatingOrigin.ResetTerrainShaderOffset()` after every teleport (`HyperEdit/Source/Model/OrbitEditor.cs`).
- **Quirk: SetOffset does not move the bubble relative to the universe.** Principia's comment: "We cannot use FloatingOrigin.SetOffset to move the world here, because as far as I can tell, that does not move the bubble relative to the rest of the universe." Principia instead adds the offset to every `celestial.position` and calls `vessel.SetPosition` on on-rails vessels (`ksp_plugin_adapter.cs` ~1739–1742, confirmed).
- **Quirk: subscribers see large jumps.** Any cached world position must be updated on `onFloatingOriginShift`. Principia's "launch backflip" came from stale cached `Part` force positions (`ksp_plugin_adapter.cs` comment near line 222).
- **Regimes:**
  - Above `velForContinuous` (5 km/s, docs default), the origin follows the vessel continuously.
  - Below that, it shifts when the vessel drifts beyond `threshold`.
  - **UNVERIFIED** whether stock engages continuous mode at exactly that speed.

### Q3. Krakensbane (velocity frame)

- **Docs** (class_krakensbane.html):
  - `Vector3d FrameVel`
  - `double MaxV = 5d`, but `MaxVSqr` is initialised to `double.MaxValue`
  - `altThreshold = 200d`, `altThresholdAlone = 50d`, `extraAltOffsetForVel = 100d`
  - `AddExcess`, `SafeToEngage(out bool)`, `Zero()`
  - Static: `AddFrameVelocity`, `GetFrameVelocity`, `GetFrameVelocityV3f`, `GetLastCorrection`, `ResetVelocityFrame(bool resetObjects)`. The docs describe `ResetVelocityFrame` as: "sets the frame velocity back to 0m/s. Use this if setting the worldspace velocity of vessels directly."
- **Engage speed: UNVERIFIED.** The 0.2x-era Anatid docs say `onKrakensbaneEngage/Disengage` fire at "~750m/s". That is not evidence for 1.12. Because `MaxVSqr` initialises to `double.MaxValue`, `MaxV = 5` is probably not the engage threshold; it is likely recomputed at runtime. The real logic, including the altitude thresholds, needs decompilation.
- **World velocity identity** (KSPCF `FlightIntegratorPerf.cs`): `vessel.velocityD = vessel.rb_velocityD + Krakensbane.GetFrameVelocity()`. Line 114 uses `rb_velocityD`; line 198 uses `(Vector3d)vessel.rb_velocity`, the float field. Rigidbody velocities are relative to the moving frame.
- **Principia** writes `krakensbane.FrameVel = -(Vector3d)main_body_dof.p` directly (`ksp_plugin_adapter.cs` ~1680).
- **Mitigation:** set velocities while the vessel is packed, through its orbit. If you must write world velocity, call `Krakensbane.ResetVelocityFrame(true)` first.

### Q4. Rotating vs inertial frame (inverse rotation)

- **Fields and API:**
  - `CelestialBody.inverseRotThresholdAltitude`: float, class initializer `15000f` (confirmed)
  - `CelestialBody.inverseRotation`
  - `Planetarium.InverseRotAngle`, `Planetarium.FrameIsRotating()`
  - `FlightGlobals.RefFrameIsRotating`
  - `OrbitPhysicsManager`: `SetRotatingFrame(bool)`, `ToggleRotatingFrame()`, `CheckReferenceFrame()`, public static `SetDominantBody(CelestialBody)`, `dominantBody`
- **Values in the Sigma-Dimensions templates:**

  | Body | inverseRotThresholdAltitude (m) |
  |---|---|
  | Kerbin | 100 000 |
  | Jool | 220 000 |
  | Sun | 600 000 |

  These templates assume stock values; they were not read from the game (`Templates/Values/*_Values.cfg`). Generated bodies must set this field explicitly, because the class default is 15 km.
- **Below the threshold the world co-rotates with the body.** Crossing the threshold re-expresses every loaded vessel's frame.
- **Kopernicus fix for stale flags.** Kopernicus prefixes the **private** `OrbitPhysicsManager.setDominantBody`, which is lowercase, targeted by string, and a different member from the public `SetDominantBody`. The prefix sets `outgoing.inverseRotation = false` "so that only the current dominant body is ever in the rotating frame" (`Patches/OrbitPhysicsManager_setDominantBody.cs:30-42`). A pool body that was dominant in the previous system can carry a stale flag.
- **Landed vessels.** PRE unloads landed vessels when `altitude / inverseRotThresholdAltitude > 0.90` (`safetyMargin = 0.90f`). It does this "to avoid landed vessels to be destroyed due to changes on the referencial frame". Its range multipliers are 0.90/0.95/1.10/0.99 (`PhysicsRangeExtender.cs` 228–269, confirmed).
- **Stored orientation goes stale (KSPCF #166, open, kspBug).** The protovessel's stored rotation equals `Vessel.srfRelRotation`, which is surface-relative. It becomes garbage once inverse rotation engages, or after an SOI change while the vessel is unloaded. Stock applies it only once, in `ProtoVessel.Load()`. The original report also gave an exact quaternion formula and said "the angle resets to 0 when an unloaded vessel becomes active"; the issue text does not confirm either detail, so both are **UNVERIFIED**. Source: https://github.com/KSPModdingLibs/KSPCommunityFixes/issues/166
- **Mitigation:**
  - Do hand-offs only when the active vessel is far above every threshold and the frame is inertial.
  - Force `inverseRotation = false` on all pool bodies before re-skinning.
  - Store our own inertial rotation for virtual vessels.

### Q5. On-rails vs off-rails, packing, loading ranges

- **`VesselRanges` docs defaults** (class_vessel_ranges.html, confirmed verbatim):

  | Situation | load / unload / pack / unpack (m) |
  |---|---|
  | landed, splashed, prelaunch, orbit, escaping | 2250 / 2500 / 350 / 200 |
  | flying | 2250 / 22500 / 25000 / 2000 |
  | subOrbital | 2250 / 15000 / 10000 / 200 |

  In the docs, the flying pack range (25000) is larger than its unload range (22500). The runtime values are untested, and PRE replaces them through `vessel.vesselRanges = new VesselRanges(...)`.
- **OrbitPhysicsManager thresholds:** `distantPartPackThreshold = 2250f`, `distantPartUnpackThreshold = 2000f`, `distantLandedPartPackThreshold = 350f`, `distantLandedPartUnpackThreshold = 200`.
- **`OrbitPhysicsManager.HoldVesselUnpack(int releaseAfter = 1)`: the unit is ambiguous.** The docs say "number of physics updates to maintain the hold". HyperEdit's `Lander.cs:490` says "HoldVesselUnpack is in display frames, not physics frames". HyperEdit uses `HoldVesselUnpack(60)` (`OrbitEditor.cs:264`). Over-provision.
- **`OrbitDriver.UpdateMode { TRACK_Phys, UPDATE, IDLE }`:** off-rails vessels use TRACK_Phys, on-rails vessels use UPDATE, and landed packed vessels use IDLE.
- **Rails and safety helpers:** `Vessel.GoOnRails()`, `GoOffRails()`, `IgnoreGForces(int)` and `IgnoreSpeed(int)` (class_vessel.html).
- **Packing quirk.** On pack, part positions reset to `orgPos`, but rotations reset only in IDLE mode, so physics deformation becomes permanent. KSPCF postfixes `Vessel.GoOnRails` with `part.transform.rotation = vesselRotation * part.orgRot` (`PackedPartsRotation.cs:36-49`, confirmed).
- **PRE techniques:**
  - It adapts `FlightCamera.mainCamera.nearClipPlane` to correct flicker.
  - It calls `pqs.StartUpSphere()` after raising `detailAltitudeMax`, `visRadAltitudeMax` and `collapseAltitudeMax` on the PQS (`PhysicsRangeExtender.cs`, `TerrainExtender.cs`).

### Q6. PhysX colliders fail far from the origin (the 1e7 m "sinking bug")

- **Kopernicus `SinkingBugFix` doc comment:** "Workaround for PhysX/Unity bug causing raycasts to start failing when any collider is enabled at a distance further than 1e7 from the origin. This notably result in wheels and landing legs falling through the ground, but can have other side effects like solar panels not being occluded. This happens more consistently the further away colliders are, with a near 100% reproduction rate at around 1e15."
- **Mechanism** (confirmed, `SinkingBugFix.cs` 32–140):
  - `ENABLE_DIST = 1e7` and `DISABLE_DIST = ENABLE_DIST + 1e6`, giving hysteresis.
  - In `FixedUpdate`, for each body it calls `body.GetComponentsInChildren(true, colliderBuffer)`, records only the colliders that were enabled, disables them, and re-enables exactly those once the body comes back below 1e7.
  - The scaled-space collider is handled separately.
  - It runs only in MAINMENU, SPACECENTER, EDITOR, TRACKSTATION and FLIGHT.
  - It is on by default (`DisableFarAwayColliders = true`, `01_DefaultConfig.cfg:68`).
- **Porting caveat.** The tracker array is sized from `FlightGlobals.Bodies` in `Start()`. A pool that swaps colliders or scaled meshes during re-skinning must rebuild the tracker. Otherwise it will re-enable destroyed or wrong colliders.
- **Related Kopernicus issues:**
  - #459: landing gear clipping on OPM, GU and Beyond Home. Maintainer R-T-B, 2025-05-24: single-system real-scale packs are "about as far as we can go".
  - #627: drills at GU stars, fixed "in modern builds".
- **Mitigation (mandatory):** re-implement the fix. Never leave an enabled collider of any parked or unused pool body more than 1e7 m from the origin.

### Q7. Patched conics precision and solver bugs

- **Newton SOI solver bug (since 1.8).** The Newton-based `Orbit._SolveSOI` misses or flickers on encounters more than one orbit ahead. The repro is a 60 000 km (60,000,000 m) Jool orbit. KSPCF sets `Orbit.SolveSOI = Orbit._SolveSOI_BSP` (`PatchedConicEncounterFlickering.cs:20`).
  - Issue #320 is still open. lamont-granquist attributes the **flicker** itself to `Orbit.FindClosestPoints()` (MOID). So the BSP swap fixes the Newton SOI bug, not necessarily the flicker. `GetDTforTrueAnomaly` is also a suspect.
  - The delegates are public static fields: `SolveSOI`, `SolveSOI_BSP`, `FindClosestPoints`, `SolveClosestApproach` (class_orbit.html).
- **Open-orbit behaviour (docs, confirmed):**
  - `GetNextApoapsisTime` returns the input UT for hyperbolic orbits.
  - `GetDTforTrueAnomalyAtUT`: "Open trajectories never return (infinity / 2 == infinity)".
  - `SynodicPeriod` is NaN when both orbits are open.
  - The signature is `solveEccentricAnomaly(double M, double ecc, double maxError = 1e-7, int maxIterations = 8)`.
  - The method is `TrueAnomalyAtUT`; there is no `getTrueAnomalyAtUT`. Whether it fails for extreme hyperbolas is **UNVERIFIED**.
- **meanAnomalyAtEpoch vs ObTAtEpoch.** MechJeb computes the mean anomaly from `ObTAtEpoch` "because somehow meanAnomalyAtEpoch can be wrong when using the RealSolarSystem mod" (`OrbitExtensions.cs:197-199`). The evidence is specific to RSS: Kopernicus sets `ObTAtEpoch` directly (`OrbitLoader.cs:415,425`). It is **not** a demonstrated general stock bug. Prefer `ObTAtEpoch` anyway, because it is cheap insurance.
- **Degenerate interstellar hyperbolas** (ANALYSIS, Kerbol μ = 1.172e18):

  | r (m) | v (m/s) | a (m) | e | M after 1 yr |
  |---|---|---|---|---|
  | 1e12 | 1e4 | −1.2e10 | 86 | 26 |
  | 1e14 | 1e5 | −1.2e8 | 8.5e5 | 2.7e4 |
  | 1e15 | 3e6 (0.01c) | −1.3e5 | 7.7e9 | 7e8 |
  | 1e15 | 3e7 (0.1c) | −1.3e3 | 7.7e11 | 7e11 |

  An 8-iteration Kepler solver at M ≈ 1e9 suffers catastrophic cancellation, and true anomalies sit within about 1e-10 rad of the asymptote. **Do not represent interstellar coasting as a stock `Orbit`.**
- **Period formula.** Kopernicus computes body periods with (M+m) and hardcodes G = 6.67408e-11. The code comment says "this is unlike stock KSP, where only the reference body's mass is used" (`OrbitLoader.cs:400-409`). Our data layer must match the convention it actually uses, which is stock's, because we do not depend on Kopernicus.
- **Warping through SOIs.** Stock `TimeWarp.ClampRateToOrbitTransitions` can let the vessel warp through an SOI or a body. KSPCF `TimeWarpBodyCollision.cs` (VersionMin 1.12.0) uses `getMaxWarpRateForTravel(obt.EndUT - UT - secondsBeforeSOItransition, 1, 4, out rateIdx)` with `UT = Planetarium.GetUniversalTime()`. It applies only when `obt.patchEndTransition != FINAL` and the rate is above `maxAllowedSOITransitionRate`.
- **Orbit shift on entering high warp under CPU load.** KSPCF `TimeWarpOrbitShift` is a `setRate` prefix. When entering HIGH warp above `maxPhysicsRate_index`, it forces `Time.maximumDeltaTime = 0.02f` for one frame, then restores `GameSettings.PHYSICS_FRAME_DT_LIMIT`.

### Q8. Maximum safe orbit and system size

- **Evidence:**
  - Kopernicus #459: "probably simply too much for the engine" (2025).
  - Kopernicus #634: KSC marker twitching in Kcalbeloh is floating point, "no possible fix".
  - The Interstellar Consortium proposed a unit "ki" = 1e13 m, with at least 2 ki between stars. This comes from a search snippet only.
- **Size bands (ANALYSIS):**
  - Up to 1e11–1e12 m from the root: safe.
  - 1e12–1e13 m: double physics is fine, but float transforms are off by 65 km to 1 000 km and scaled-space jitter grows.
  - Beyond 1e13 m: conic and map precision degrade.
- **Rule:** keep every materialized body and vessel within about 1e12 m of the root.

### Q9. Time warp limits

- **TimeWarp members (docs):**
  - Arrays: `warpRates`, `physicsWarpRates`, `altitudeLimits`
  - `maxPhysicsRate_index`, `maxModeSwitchRate_index`, `current_rate_index`, `Mode`
  - `GetAltitudeLimit`, `GetMaxRateForAltitude`, `WarpTo`, static `SetRate(int, bool, bool)`
  - `GThreshold = 0.1`
- **Stock rates:** rails warp up to 100 000×, physics warp 1–4×. Source: wiki search snippet.
- **Per-body `CelestialBody.timeWarpAltitudeLimits`** (8 entries). The Sigma-Dimensions config key is spelled `timewarpAltitudeLimits`.

  | Body | Radius (m) | Limits (m) |
  |---|---|---|
  | Kerbin | 600 000 | 0 30000 30000 60000 120000 240000 480000 600000 |
  | Sun | 261 600 000 | 0 3.27e6 3.27e6 6.54e6 1.308e7 2.616e7 5.232e7 6.54e7 |

  **Correction:** the original report said the Sun's limits are "about R/80 at the top end". That is refuted. For the Sun, the first non-zero limit is R/80 and the top limit is R/4. Kerbin tops out at R. The limits do **not** scale linearly with radius across bodies. Within each body they double per level (x, x, 2x, 4x, ...). Generate limits per body from a design rule, for example a base altitude chosen from atmosphere height, radius and SOI, then doubled per level. Do not use a fixed R ratio.
- **`CelestialBody.resetTimeWarpLimits()`.** HyperEdit calls it after `CBUpdate()`, wrapped in try/catch, because it throws an NRE when `TimeWarp.fetch` is null, for example outside flight (`Core.cs:403-419`).
- **Array lengths must match.** TimeControl `Array.Resize`s `TimeWarp.fetch.warpRates` **and** every `cb.timeWarpAltitudeLimits` to the same length (`RailsWarpController.cs` 494, 507–516).
- **Interstellar times (ANALYSIS):** 4 ly ≈ 3.8e16 m. At 0.01c that is 1.27e10 s, about 35 real hours even at 100 000×. Treat transit as a data-layer jump or fast-forward, not as rails warp.
- **dt quirks:**
  - KSPCF `RestoreMaxPhysicsDT` (a `TimeWarp.updateRate` postfix): physics warp raises `Time.fixedDeltaTime`, Unity raises `maximumDeltaTime` with it, and stock never restores it.
  - KSPCF `FlightSceneLoadKraken` (postfix on `HighLogic.LoadScene`, prefix on `FlightDriver.Start`, log tag `[VesselLoadKraken]`): it sets `Time.maximumDeltaTime = 0.02` on load. After 50 frames it restores `Clamp(GameSettings.PHYSICS_FRAME_DT_LIMIT, 0.03, 0.12)`.
  - Do the same after any system swap.

### Q10. ScaledSpace (1/6000) and rendering precision

- **ScaledSpace members:** `scaleFactor = 6000f`, `ScaleFactor`, `InverseScaleFactor`, `SceneTransform`, `originTarget`, `LocalToScaledSpace`, `ScaledToLocalSpace`, `AddScaledSpaceObject`, `RemoveScaledSpaceObject`, `Toggle`, `ToggleAll`.
- **Flux is computed in float scaled space.** Kopernicus computes solar flux with a float `Physics.Raycast` in scaled space, then `realDistanceToSun = scale * ScaledSpace.ScaleFactor - sun.Radius` (`KopernicusStar.cs:482-489`). The raycast uses `ModularFlightIntegrator.SunLayerMask`, a ModularFlightIntegrator dependency we will not have (see §2b.4).
- **Small bodies render black (Kopernicus #813).**
  - Bodies with radius under about 409 m render black. The scaled mesh is built at radius 1000 with `localScale = Radius / 6e6`.
  - The proposed cause is that below a uniform scale of about 6.81e-5 the `unity_WorldToObject` inversion fails. That figure is a contributor's inference "from memory of Mesa's source", not a verified Unity constant.
  - It was fixed by PR #923: committed 2026-10-14, issue closed 2026-10-17. The fix exists only in very recent Kopernicus builds.
  - This matters for procedural moonlets and asteroids.
- **Cameras.** "Camera ScaledSpace", "Camera 01" and "Camera 00". In KSP 1.9+ there is a unified-camera mode when no Camera 01 exists (Scatterer `SetupMainCameras`).
  - Kopernicus sets `PlanetariumCamera.Camera.farClipPlane = 1e14f` on 1.9–1.10 to stop orbit-line flicker (`RuntimeUtility.cs:780`).
  - The stock 1.12.5 far clip is **UNVERIFIED**.
  - Do not place distant stars as scaled objects. Use impostors and point sprites with direction-only placement.
- **Tracking-station zoom.** Kopernicus retargets `PlanetariumCamera.fetch` and sets `minDistance` per body (`RuntimeUtility.cs`, `FixZooming`).

### Q11. Single sun and root-body assumptions

- **Single root.**
  - `Planetarium.fetch.Sun` is one field.
  - The root's `sphereOfInfluence` defaults to `double.PositiveInfinity` (confirmed), and Kopernicus forces it.
  - A finite root SOI is "probably a stock game limitation" (Kopernicus #480).
- **Code that walks from or keys on the Sun:**
  - Principia `ApplyToBodyTree`, starting at `Planetarium.fetch.Sun.orbitingBodies` (lines 475–478)
  - Stock `SentinelUtilities.FindInnerAndOuterBodies`
  - The stock `Sun` MonoBehaviour, `FlightIntegrator.sunBody`, `PhysicsGlobals.SolarLuminosity`
  - `GalaxyCubeControl.Instance.sunRef` and `SkySphereControl.sunRef` (Kopernicus `StarLightSwitcher.cs:87-90`)
  - `ModuleDeployableRadiator.trackingBody`
  - `Sun.GetLocalTimeAtPosition`
  - Kopernicus `KopernicusStar : Sun`, which replaces the private `Light` field by reflection
- **Implication:** there is exactly one root. Multi-star support is lighting and flux layered on top of it.

### Q12. Moving or re-orbiting bodies at runtime

- **HyperEdit** (`OrbitEditor.cs`, `Core.cs`, confirmed):
  1. `HardsetOrbit`: copy the elements, then `orbit.Init(); orbit.UpdateFromUT(UT)`, plus `orbitDriver.OnReferenceBodyChange` if the parent changed.
  2. Move the body between the parents' `orbitingBodies` lists.
  3. `CBUpdate(); resetTimeWarpLimits();`
  4. Recompute `hillSphere` and `sphereOfInfluence = sma*(M/Mparent)^0.4`, because "CBUpdate doesn't update hillSphere ... Nor sphereOfInfluence".
- **Principia `UpdateBody` / `SetBodyFrames`:** `UpdateFromStateVectors`, then `Init(); UpdateFromUT(UT); CBUpdate();`. It sets `rotationPeriod`, `initialRotation`, `BodyFrame`, `body.rotation` and `bodyTransform.rotation`.
- **Kopernicus `ApplyOrbitPatches`** (`RuntimeUtility.cs:515-595`, confirmed):
  1. Re-parent the body.
  2. `Init()`.
  3. Recompute SOI and Hill sphere.
  4. Rebuild the `PlanetariumCamera.fetch.targets` order.
  5. "Undo stuff": restore the original `orbitingBodies` membership.

  The undo appears to exist only so the tracking-station ordering is built from the patched tree. Afterwards the `orbitingBodies` lists are **inconsistent with `referenceBody`**. **Do not copy this pattern.** Consumers that walk `orbitingBodies` need the lists to be consistent (see §2b.5).
- **SOI floor.** Kopernicus uses `max(Laplace SOI, 2R, R + 40 km)` (`Templates.cs:59-60`).
- **Tidally locked bodies.** Stock `CBUpdate` forces `rotationPeriod = orbit.period`. Kopernicus transpiles in a signed period for inclination > 90° (`Patches/CelestialBody_CBUpdate.cs`).

### Q13. Teleporting vessels safely

- **HyperEdit pattern** (`OrbitEditor.cs:249-289`, confirmed):
  1. Reject targets above the SOI or below the radius.
  2. Clear `Landed`, `Splashed` and `landedAt`.
  3. `OrbitPhysicsManager.HoldVesselUnpack(60)`.
  4. `GoOnRails()` on all vessels.
  5. `HardsetOrbit`.
  6. `orbitDriver.pos = orbit.pos.xzy; orbitDriver.vel = orbit.vel`.
  7. `GameEvents.onVesselSOIChanged.Fire(new HostedFromToAction<Vessel, CelestialBody>(...))`.
  8. `FloatingOrigin.ResetTerrainShaderOffset()`.
- **Swizzle.** `Orbit.UpdateFromStateVectors(pos, vel, refBody, UT)` expects vectors relative to refBody, "YZ flipped" (Anatid XML). HyperEdit converts with `.xzy` and adds `pos.normalized * mu/r²` to counter the momentary on-rails fall (`Lander.cs` ~630). See §2b.10 for the frame caveat.
- **Stock cheat.** `FlightGlobals.fetch.SetShipOrbit(int selBodyIndex, ...)` identifies the body by index.
- **Other helpers:** `Orbit.UpdateFromOrbitAtUT`, `UpdateFromFixedVectors`, `SetOrbit`, `Vessel.SetPosition`, `SetWorldVelocity`, `ChangeWorldVelocity`, `SetRotation`.
- **Krakensbane.setOffset.** "The offset can be very large and the vessels will not break, unlike for Vessel.SetPosition" (Anatid XML, 0.2x). Its 1.12 status is **UNVERIFIED**.

### Q14. Deep Space Kraken history

From wiki search snippets only:
- The Deep Space Kraken was floating-point error from moving the ship instead of moving space. It was removed in 0.17 via Krakensbane.
- The "Deep Space Cthulhu" breaks ships when they leave high warp quickly.
- 1.2 reworked Krakensbane and FloatingOrigin.

The modern equivalents are the scene-load kraken (Q9) and far colliders (Q6).

### Q15. Planetarium.GetUniversalTime

- It returns bad values in the editor. KSPCF `FixGetUnivseralTime.cs:14-22` returns `HighLogic.CurrentGame.UniversalTime` when in the editor or when there is no Planetarium, 0 if `CurrentGame` is null, and `Planetarium.fetch.time` otherwise.
- `Planetarium.fixedDeltaTime = 0.02` is a double; `TimeWarp.deltaTime` is a float.

### Q16. Threading

- Unity and KSP objects are main-thread only.
- An `Orbit` holds a live `referenceBody`, so evaluating it on a worker thread during a re-skin is a data race (ANALYSIS).
- Use a pure-double two-body library instead.
- **Licence correction:** MechJeb2 is GPLv3 overall, but `MechJebLib/TwoBody/Shepperd.cs` and `Farnocchia.cs` both carry `SPDX-License-Identifier: LicenseRef-PD-hp OR Unlicense OR CC0-1.0 OR 0BSD OR MIT-0 OR MIT OR LGPL-2.1+`. They can be reused under MIT or Unlicense terms, with attribution as a courtesy. Verified from the file headers in the local clone.

---

## 2b. Additional hazards (gaps the fact-check found)

1. **Krakensbane engage logic is undocumented.** Only field initializers are known, and `MaxVSqr` starts at `double.MaxValue`. Decompile `Krakensbane.FixedUpdate` before depending on when frame velocity is non-zero. Until then, always compute world velocity as `rb_velocityD + GetFrameVelocity()`.
2. **Other mods mutate globals.** PRE changes `FloatingOrigin.threshold` and `thresholdSqr` (and restores them), and it replaces `vessel.vesselRanges`. Read both live. Do not cache the defaults. Do not write them unless you save and restore the previous values the way PRE does.
3. **The SinkingBugFix cache must be pool-aware.** Kopernicus builds its tracker once in `Start()` from `FlightGlobals.Bodies` and caches scaled-body colliders. Our port must expose `Rebuild()` and call it after every re-skin that adds, removes or replaces colliders or scaled meshes, including PQS quad colliders.
4. **Solar flux and occlusion without ModularFlightIntegrator.** Kopernicus's multi-star flux depends on `ModularFlightIntegrator.SunLayerMask`. A standalone mod needs one of:
   - (a) the stock single-sun flux path, with the root re-skinned as the current star. This is the simplest option and is enough for one lit star per system.
   - (b) a Harmony patch on FlightIntegrator for binary or multiple stars.
   - Pick (a) for v1.
5. **Keep `orbitingBodies` consistent with `referenceBody`.** Principia `ApplyToBodyTree`, the tracking station, `SentinelUtilities` and map-target ordering all walk `orbitingBodies`. When re-parenting pool bodies, update both sides atomically and keep the lists sorted by SMA. Do **not** copy Kopernicus's "Undo stuff".
6. **Prefab bodies vs scene bodies.** PSystemSetup and PSystemManager hold prefab bodies, and scene bodies are instantiated from them; Kopernicus looks bodies up through `PSystemManager.Instance.localBodies`. Changes made only to scene CelestialBodies may be lost or reset when the scene changes. The "swap across a scene reload" variant must therefore either re-apply the current system's skin every time a scene starts, or patch the prefab too. **UNVERIFIED** which fields survive a scene change; this needs a test.
7. **CommNet and KSC are tied to the home body.** CommNet home and ground stations and the KSC are attached to the home body. Re-skinning the home body or root changes CommNet range and occlusion. Not researched in depth here. Keep the home body out of the pool, or re-materialize the home system before KSC scenes (see §5 item 11). **UNVERIFIED**.
8. **The first frames after a swap.** Atmosphere and pressure curves, the PQS cache, and Scatterer or EVE data cached by body name or index can produce heating or drag spikes, or wrong visuals, on the first frame after a re-skin. Re-skin only while vessels are packed and out of atmosphere. Fire whatever body-changed events those mods listen to, or require a scene reload. **UNVERIFIED** which events they listen to.
9. **Joint and autostrut kraken on unpack.** If parts unpack into a frame where gravity, the reference body or the frame velocity changed in the same frame, joints can explode. Beyond `HoldVesselUnpack`, wait several FixedUpdates after the swap before releasing the hold. Use, for example, a one-second hold plus the dt clamp, and call `IgnoreGForces` and `IgnoreSpeed` on the active vessel. This is a recommendation by analogy with HyperEdit and KSPCF practice (ANALYSIS).
10. **The Zup frame and inverse rotation.** `Orbit` vectors live in KSP's "Zup" frame. The world-to-orbit conversion is a swizzle (`.xzy`) only while the frame is not rotating. When `inverseRotation` is active, world vectors are additionally rotated by `Planetarium.InverseRotAngle`. Do teleports only with the frame inertial, as Q4 recommends, so the plain swizzle is valid. The exact `Planetarium.Zup` and `Planetarium.Rotation` API was not looked up in this pass: **UNVERIFIED**.
11. **Body references in saves (newly verified).** A protovessel's `ORBIT` ConfigNode stores `REF` = the body's `flightGlobalsIndex`, and `OrbitSnapshot.ReferenceBodyIndex` holds the same value in memory. Kopernicus subscribes to `GameEvents.onProtoVesselSave` and adds an `IDENT` value (its UBI). It subscribes to `GameEvents.onProtoVesselLoad`, resolves `IDENT` back to a body and rewrites `REF` to that body's current `flightGlobalsIndex` (`Kopernicus/src/Kopernicus/RuntimeUtility/RuntimeUtility.cs` lines 143–144, 304–336). **Recommendation:** use the same hook pair. On save, write `PG_SYSTEM` and `PG_BODY` seed IDs. On load, remap `REF` to the pool slot that currently holds that body, or divert the vessel to the virtual store when that system is not materialized.
12. **Re-skinning the root at runtime.** It has not been shown that the stock `Sun` MonoBehaviour, `SunFlare` and the light and flare objects tolerate radius or luminosity changes. Kopernicus's `KopernicusStar` reflection on the private `Light` field suggests that some fields must be rewritten by hand. Treat this as the top in-game test item. **UNVERIFIED**.

---

## 3. Checklist

1. **Float transforms.** No `transform.position` math for anything more than about 1e5 m from the origin. Use `CelestialBody.position`, `GetWorldPos3D()` and `CoMD`. Port `PreciseFloatingOrigin`.
2. **Far colliders.** Disable colliders beyond 1e7 m with hysteresis, and rebuild the cache on every re-skin.
3. **Inverse rotation.** Watch for stale `inverseRotation` flags, frame switches that destroy landed vessels, and stale protovessel rotations (#166).
4. **SOI and encounters.** Swap in the BSP solver. Clamp warp at SOI transitions. Recompute SOI and Hill sphere after `CBUpdate()` yourself.
5. **Open orbits.** Some `Orbit` helpers return infinities or NaN for open orbits, and interstellar hyperbolas are unusable.
6. **Root.** There is one root with an infinite SOI, and many systems read `Planetarium.fetch.Sun`.
7. **Warp arrays.** Keep array lengths equal. Generate limits per body; they do not follow a fixed R ratio. Set `inverseRotThresholdAltitude` explicitly, because the class default is 15 km.
8. **Tiny bodies.** Bodies under about 409 m radius render black in scaled space.
9. **`HoldVesselUnpack`.** The unit is ambiguous; use 60 or more.
10. **dt.** Clamp `Time.maximumDeltaTime` to 0.02 for about 50 frames after a swap or scene load.
11. **Phase.** Prefer `ObTAtEpoch`.
12. **Origin shifts.** Subscribe to `onFloatingOriginShift`, and call `ResetTerrainShaderOffset()` after teleports.
13. **Flux.** Flux and lighting raycasts run in float scaled space, and Kopernicus's version depends on ModularFlightIntegrator.
14. **Body indexes.** `SetShipOrbit`, protovessel `REF`, and contracts all use `flightGlobalsIndex`.
15. **Live globals.** PRE and other mods change globals; read them live.
16. **Body tree.** Keep `orbitingBodies` consistent with `referenceBody`.

---

## 4. Recommendations for KSP-ProceduralGalaxies

1. **The root body is the current star.** Re-skin `Planetarium.fetch.Sun`. Never re-root the tree or give the root a finite SOI.
2. **Interstellar space exists only in the data layer.**
   - Galaxy positions are `(int64 sector xyz) + double3 local`.
   - Vessels in transit are virtual, with their own propagator (MechJebLib's Shepperd and Farnocchia are permissively licensed).
   - Hand-off sequence:
     1. Cut sphere at about 1e11–1e12 m from the departure star.
     2. Store the state vector relative to that star in galactic coordinates.
     3. Advance UT, or jump.
     4. Materialize the new system.
     5. Re-insert the vessel with `Orbit.UpdateFromStateVectors(relPos.xzy, relVel.xzy, root, UT)`, using the HyperEdit pattern, with the frame inertial.
3. **System swap transaction** (main thread, flight scene):
   1. Require the active vessel to be off the surface, outside the atmosphere, and above every `inverseRotThresholdAltitude` (PRE-style 0.9 margin).
   2. `HoldVesselUnpack(120)`.
   3. `GoOnRails()` on all vessels.
   4. Move vessels of the departing system to the virtual store.
   5. For each pool body:
      - Set `inverseRotation = false`.
      - Hard-set the orbit, then `Init()` and `UpdateFromUT`.
      - Fix `orbitingBodies` on both sides, sorted.
      - Set radius, mass and GM, rotation, `inverseRotThresholdAltitude` and `timeWarpAltitudeLimits`.
      - `CBUpdate()`, then `resetTimeWarpLimits()` in a try/catch.
      - Recompute SOI and Hill sphere.
   6. Rebuild the sinking-fix collider cache.
   7. Rebuild `PlanetariumCamera.fetch.targets`.
   8. Update the root's light and the sky references (`GalaxyCubeControl.Instance.sunRef` and the others).
   9. Re-insert the arriving vessel.
   10. `Krakensbane.ResetVelocityFrame(true)`.
   11. Precise `FloatingOrigin.SetOffset`, then `ResetTerrainShaderOffset()`.
   12. Clamp `Time.maximumDeltaTime = 0.02f` for about 50 frames.
   13. Fire `onVesselSOIChanged`.
   14. Wait several FixedUpdates before releasing the unpack hold.

   The safest variant swaps across a scene reload. If you use it, re-apply the skin at every scene start (§2b.6).
4. **Pool parking.**
   - No enabled colliders beyond 1e7 m.
   - Park unused bodies on wide root orbits well inside 1e12 m.
   - Hide their orbit renderers, map objects and scaled bodies, and drop them from `PlanetariumCamera.fetch.targets`.
   - A tiny SOI for parked bodies is **UNVERIFIED** as safe; test it.
   - Keep parked bodies in `FlightGlobals.Bodies`, with consistent `CBUpdate`.
5. **Saves.**
   - Never leave stock vessels attached to a body that will be re-skinned.
   - Use the Kopernicus-style `onProtoVesselSave`/`onProtoVesselLoad` hooks to store seed IDs and remap `REF` (§2b.11).
   - Contracts and `SetShipOrbit` also reference bodies by index.
6. **Ship or require KSPCF fixes:** BSP SOI solver, TimeWarpBodyCollision, TimeWarpOrbitShift, RestoreMaxPhysicsDT, FlightSceneLoadKraken, FixGetUnivseralTime, PackedPartsRotation. Requiring KSPCF is the cheaper route, and it is not Kopernicus.
7. **Size budget.**
   - Outermost materialized SMA ≤ about 1e12 m; 1e13 m is the absolute ceiling.
   - Use stock period semantics (reference-body mass only) in the data layer, so it matches stock `Orbit`.
   - Minimum scaled-space radius of about 410 m; draw anything smaller as a point.
8. **Time warp.**
   - Generate `timeWarpAltitudeLimits` from a per-body base altitude that doubles per level. Do not use a fixed R ratio.
   - If you add warp levels, resize every body's array to match.
   - Interstellar transit is a fast-forward of UT done by the mod.
9. **Rendering.** Stars beyond the current system are impostors and point sprites placed by direction only, never scaled bodies. Put distance cues in shader parameters. Choose the far clip conservatively.
10. **Threading.** Workers handle only pure-double structs. Apply their results on the main thread in a single frame.
11. **Live UI.** Compute displayed values from the data-layer propagator or from double `Orbit` getters, never from transforms. Use `ObTAtEpoch` for phase.

---

## 5. Open questions (need in-game tests or decompilation)

1. The Krakensbane engage condition in 1.12.5, and the meaning of `MaxV`, `altThreshold` and `altThresholdAlone`.
2. The runtime `FloatingOrigin.threshold` and the speed at which `continuous` mode engages.
3. Whether `TrueAnomalyAtUT` and `solveEccentricAnomaly` return NaN, or merely inaccurate values, for e > 1e6.
4. Whether re-skinning the root at runtime is safe: `Sun` light and flare, heat, solar panels, `FlightIntegrator.sunBody` caching, rotation (§2b.12).
5. Which consumers break if `orbitingBodies` is mutated at runtime (§2b.5).
6. Whether a near-zero SOI or a disabled `scaledBody` on parked bodies is tolerated by `PatchedConicSolver`, CommNet, contracts, ROC/Breaking Ground and biomes.
7. The stock far clip planes in 1.12.5, and whether reversed-Z is used in the unified camera mode.
8. The unit of `HoldVesselUnpack`.
9. The stock runtime `VesselRanges` values for "flying".
10. The cost and correctness of re-initialising a pool body's PQS (handed to the PQS research thread).
11. Whether the home body and KSC can be anything other than a materialized body. KSC scenes reset the origin to the home body, so the home system may need re-materializing on every KSC scene load.
12. Which CelestialBody changes survive a scene change, and whether scene bodies are re-instantiated from PSystem prefabs (§2b.6).

---

## 6. Sources

**KSP API (1.12.4 Doxygen):** https://kspmoddinglibs.github.io/KSPDocsSite/, pages:
- class_floating_origin.html
- class_krakensbane.html
- class_orbit_physics_manager.html
- class_vessel_ranges.html
- class_vessel_ranges_1_1_situation.html
- class_time_warp.html
- class_celestial_body.html
- class_orbit.html
- class_planetarium.html
- class_scaled_space.html
- class_flight_globals.html
- class_orbit_driver.html
- class_vessel.html

**Anatid XML (0.2x):** https://raw.githubusercontent.com/Anatid/XML-Documentation-for-the-KSP-API/master/Assembly-CSharp.xml

**KSPCommunityFixes** (https://github.com/KSPModdingLibs/KSPCommunityFixes):
- `KSPCommunityFixes/BugFixes/`: `FixGetUnivseralTime.cs`, `TimeWarpOrbitShift.cs`, `TimeWarpBodyCollision.cs`, `PatchedConicEncounterFlickering.cs`, `FlightSceneLoadKraken.cs`, `RestoreMaxPhysicsDT.cs`, `PackedPartsRotation.cs`
- `KSPCommunityFixes/Performance/`: `FloatingOriginPerf.cs`, `FlightIntegratorPerf.cs`, `CollisionEnhancerFastUpdate.cs`
- `README.md`
- Issues #320 and #166: https://github.com/KSPModdingLibs/KSPCommunityFixes/issues/320 , https://github.com/KSPModdingLibs/KSPCommunityFixes/issues/166

**Kopernicus** (https://github.com/Kopernicus/Kopernicus):
- `src/Kopernicus/RuntimeUtility/`: `PreciseFloatingOrigin.cs`, `SinkingBugFix.cs`, `StarLightSwitcher.cs`, `RuntimeUtility.cs` (ApplyOrbitPatches 515–595, FixFlickeringOrbitLines ~780, TransformBodyReferencesOnLoad/OnSave 143–144 and 304–336)
- `src/Kopernicus/Patches/`: `OrbitPhysicsManager_setDominantBody.cs`, `CelestialBody_CBUpdate.cs`, `SentinelUtilities_FindInnerAndOuterBodies.cs`
- `src/Kopernicus/Configuration/`: `OrbitLoader.cs`, `PropertiesLoader.cs`, `ConfigReader.cs`
- `src/Kopernicus/Components/KopernicusStar.cs`
- `src/Kopernicus/Templates.cs`
- `build/KSP19PLUS/GameData/Kopernicus/Config/01_DefaultConfig.cfg`
- Issues #459, #480, #627, #634, #813: https://github.com/Kopernicus/Kopernicus/issues/459 , /480 , /627 , /634 , /813

**Principia** (https://github.com/mockingbirdnest/Principia): `ksp_plugin_adapter/ksp_plugin_adapter.cs` (lines ~222, 475–478, ~1680, 1739–1742)

**HyperEdit** (https://github.com/Ezriilc/HyperEdit): `Source/Model/OrbitEditor.cs` (249–289), `Source/Model/Lander.cs` (490, ~630), `Source/Core.cs` (403–419)

**PhysicsRangeExtender** (https://github.com/jrodrigv/PhysicsRangeExtender): `PhysicsRangeExtender/PhysicsRangeExtender.cs` (228–269, 289–339), `TerrainExtender.cs`

**Other mods:**
- Sigma-Dimensions: `GameData/SigmaDimensions/Configs/Bodies/Templates/Values/{Kerbin,Sun,Jool}_Values.cfg`
- TimeControl (https://github.com/linuxgurugamer/TimeControl): `TimeControl/RailsWarpController.cs`
- MechJeb2 (https://github.com/MuMech/MechJeb2): `MechJeb2/OrbitExtensions.cs`, `MechJebLib/TwoBody/Shepperd.cs`, `MechJebLib/TwoBody/Farnocchia.cs` (SPDX headers), `LICENSE.md`
- Scatterer (https://github.com/LGhassen/Scatterer): `scatterer/Scatterer.cs`
- Kerbal Star Systems 2 README: https://github.com/StarCrusher96/Kerbal-Star-Systems-2

**Search snippets only** (pages blocked or 404):
- https://kerbalspaceprogram.com/news/dev-diaries-developer-insights-10-collisions
- https://wiki.kerbalspaceprogram.com/wiki/Kraken
- https://wiki.kerbalspaceprogram.com/wiki/Time_Warp
- https://forum.kerbalspaceprogram.com/topic/177439-kopernicus-interstellar-consortium
- https://forum.kerbalspaceprogram.com/topic/198895-111x-1123-galaxies-unbound-a-stellar-odyssey-131143-27june-2023/

**Local clones:** `/tmp/claude-0/research-clones/{KSPCommunityFixes,Kopernicus,Principia,HyperEdit,PhysicsRangeExtender,Sigma-Dimensions,KittopiaTech,scatterer,MechJeb2,TimeControl,anatid}`
