# Research: flying the whole galaxy at real scale

Written for the owner's question of 2026-12-08: can the whole generated galaxy be flown at its real distances, by
"rebuilding the core system" (Kerbol as the root of KSP's body tree), instead of the flying plan's squeezed layout?
Two experiments run beside this report: `exp-far-precision` (Kerbol stays the root, distances pushed out, precision
patches) and `exp-root` (a moved or replaced root). This report covers prior art and the design comparison only.

Sources:
- prior art on GitHub, read as each licence allows (§2);
- an ILSpy decompile of the Almost-Stock KSP 1.12.5 `Assembly-CSharp.dll` (the `exp-root` agent's copy, cited
  `acs/Type.cs:line`), read only as far as the comparison needs;
- research 09, 25, 26 and 28, `docs/flying-plan.md`, `docs/deep-sky-plan.md`, and the repo on `p4-travel`;
- two web searches.

Read-only research. Nothing was run in game for this report. UNVERIFIED marks what neither code nor a test confirms.

## Summary

### Findings
1. **Real scale means distances up to about 8e20 m from Kerbol.** Home sits 26,900 ly from the galactic centre
   (`Core/Sky/HomeSystem.cs`) and stars reach 60,000 ly from it (`GalaxyParameters.MaxRadiusLy`), so the far edge
   is about 87,000 ly (8.2e20 m) from home. The nearest stars are 3.5 ly (3.3e16 m) away.
2. **What a far distance costs, in numbers:**
   - **Double spacing** (positions measured from Kerbol): 2 m at 1 ly, 16 m at 10 ly, 128 m at 100 ly, 2 km at
     1,000 ly, 33 km at the galactic centre, 131 km at the far edge.
   - **A float threshold:** stock often measures far distances with Unity's float `Vector3`. Its `magnitude` squares
     each component in float, which overflows to Infinity beyond about 1.8e19 m (1,950 ly). Example:
     `vessel.distanceToSun` (`acs/FlightIntegrator.cs:1336`). This depends on how far apart two things are, not on
     which body is the root.
   - **The clock:** at real scale only warp drives and wormholes reach another star. A rocket at 10 km/s needs
     3.3e12 s to the nearest star, past the 1e12 s limit research 09 and 26 set for UT. At 30 c (Blueshift's top
     speed by default) the galactic centre is 2.8e10 s away, 3.3 real days at 100,000× warp. Crossing the galaxy in
     an evening needs about 1,000 c or wormholes (§1).
3. **The closest prior art keeps Kerbol as the root.** Real Galactic Systems (Apache-2.0) places every star, and
   whole galaxies out to 1e26 m, as children of the unedited Sun on frozen circular orbits (`period = 3E300`,
   `mode = OFF`). It is untested by its own author, needs heat cheats far from home ("KSP ... applies Infinity kelvin
   temperatures to everything"), and leans on Kopernicus settings and SDF. No mod found moves the root at runtime.
   Infinite Discoveries' galaxy mode adds a new root at startup through Kopernicus, with the home star orbiting it.
4. **The root matters less than research 09 thought.** Stock already re-anchors positions on the active vessel's
   dominant body: on every dominant-body change it reverses the orbit chain up to Kerbol (research 28 §1.3). Near a
   generated planet, only Kerbol's own position carries the large number. Distance from Kerbol still shows in three
   places (research 28): the first placement at a scene start (half a double spacing), vessels near each other in
   the gap (Kerbol-relative, one spacing of jitter), and stock code reading far float positions (the float threshold
   above). A moved root fixes the first two near the player; it does not fix the third, because the player is
   still 26,900 ly from home.
5. **Stock assumes the root in many places.** `Planetarium.fetch.Sun` has 150 uses in 45 files, mostly contracts and
   Sentinel (`acs/SentinelMission/SentinelUtilities.cs` 14, `FinePrint.Contracts/ARMContract.cs` 13, ...);
   `Sun.Instance` 43 uses; `FlightGlobals.Bodies[0]` 9 uses, including the body lookup that returns `Bodies[0]` for a
   position outside every SOI (`acs/FlightGlobals.cs:4616, 4790, 4862`). `PSystemManager` sets `Planetarium.fetch.Sun`
   to the body with no parent (`acs/PSystemManager.cs:317`). Our own code has 24 uses of `Planetarium.fetch.Sun`,
   9 of `Bodies[0]` and 34 of `Sun.Instance`.

### Recommendation
Let the precision experiment decide between three outcomes, cheapest first, and do not build a runtime re-root:
1. **If Kerbol-as-root holds to about 8e20 m** after small patches (scene-start placement made body-relative, the
   float-overflow paths redirected): real positions everywhere, no squeeze, no re-centring. Simplest; least likely,
   because of the float threshold at 1.8e19 m.
2. **If it holds to at least about 1e17 m (10 ly)** but not to the edge: real scale inside the flying plan's
   to-scale zone, which already follows the player (FD15). Set its scale to real (9.46e15 m per ly) and its radius to
   the measured limit; beyond it, either squeeze as planned or re-centre during long flights so the distance stays
   real. This keeps Kerbol as the root, saves unchanged and every stock assumption intact. Expected outcome.
3. **If it fails below about 1e17 m:** prototype a placeholder root added at startup (option c), the only design
   that puts the player at exact coordinates anywhere. It needs a body-count change, save handling and patches to
   stock's root lookups, and still needs the float-threshold fixes.

Deciding experiments are in §6.

## 1. Real scale in numbers

### 1.1 Distances in the generated galaxy

| Trip | Real distance | Metres |
|---|---|---|
| Nearest neighbour (typical, near home) | 3.5 ly | 3.3e16 |
| A star 100 ly out | 100 ly | 9.5e17 |
| 1,000 ly out | 1,000 ly | 9.5e18 |
| Galactic centre from home | 26,900 ly | 2.5e20 |
| Far edge from home | about 87,000 ly | 8.2e20 |

### 1.2 Precision

Double spacing is `2^(floor(log2 x) − 52)`. Float magnitude overflow: `sqrt(3.4e38) = 1.84e19` m.

| Distance | Double spacing | Scene-start placement bound (half a spacing) | Float `magnitude` of that distance |
|---|---|---|---|
| 1e16 m (1 ly) | 2 m | 1 m | finite |
| 1e17 m (10.6 ly) | 16 m | 8 m | finite |
| 1e18 m (106 ly) | 128 m | 64 m | finite |
| 1e19 m (1,057 ly) | 2 km | 1 km | finite |
| 2.5e20 m (centre) | 33 km | 16 km | Infinity |
| 8.2e20 m (edge) | 131 km | 66 km | Infinity |

- The placement bound is research 28's estimate for stock plus our `PreciseFloatingOrigin`: after the scene-start
  shift a vessel sits within half a spacing of where its saved position puts it. M2 measured landed vessels
  settling by 0.82–0.84 m at every distance up to 1e14 m (`docs/m2-results.md:58-73`); nothing beyond is measured.
- A lone ship coasting in the gap does not notice its spacing. Two ships near each other in the gap jitter against
  each other by one spacing (research 28 §1.3). Docking in deep space far from Kerbol likely fails somewhere between
  1e16 m (2 m) and 1e18 m (128 m) unless the gap gets a local frame (UNVERIFIED; inferred from the spacing).
- A ship entering a star's SOI from the gap is converted to star-relative coordinates with one spacing of error
  (33 km at the centre), which is harmless against an SOI of 1e12 m or more.
- The `magnitude` column is what stock's float distance code returns for the distance between the floating origin
  (the active vessel) and a body that far away. With our `ActiveStar`, `FlightIntegrator.sunBody` is the local star in
  a system (`Stars/ActiveStar.cs`), so `distanceToSun` stays small there; in the gap it falls back to Kerbol.

### 1.3 Time
Research 09 §7 and research 26: keep UT at or below about 1e12 s; the clock is right to 2.3e-5 up to 3.4e10 s and
off by 0.098 % from 2.75e11 s. Real time is at 100,000×, stock's top rails rate (`acs/TimeWarp.cs:218`).

| Distance | At 1 c | At 30 c | At 1,000 c |
|---|---|---|---|
| 3.5 ly | 1.1e8 s, 18 min | 3.7e6 s, 37 s | 1.1e5 s, 1 s |
| 100 ly | 3.2e9 s, 8.8 h | 1.1e8 s, 18 min | 3.2e6 s, 32 s |
| 1,000 ly | 3.2e10 s, 3.7 days | 1.1e9 s, 2.9 h | 3.2e7 s, 5.3 min |
| 26,900 ly | 8.5e11 s, 98 days | 2.8e10 s, 3.3 days | 8.5e8 s, 2.4 h |
| 87,000 ly | 2.7e12 s, over the UT limit | 9.2e10 s, 10.6 days | 2.7e9 s, 7.6 h |

- Rockets: 3.5 ly at 10 km/s is 3.3e12 s. At real scale no rocket reaches another star within the UT limit.
- Blueshift's warp curve tops out at 30 c by default; `interstellarWarpSpeedMultiplier` raises it, and a forum user
  reported trouble at 100,000 (research 28 §4.3). Galaxies Unbound users reported its multiplier cutting out far
  from its stars.
- So real scale changes the game: nearby stars by drive in minutes to hours, the galactic centre and the far side
  only with very fast drives or wormholes (the deep-sky plan's C6 wormhole to the centre).

## 2. Prior art

### 2.1 Real Galactic Systems (Chitak985/ksp-real-galactic-systems)
- **Licence:** Apache-2.0 (`LICENSE`), so its configs and scripts were read for behaviour. Commit a4cbfb0,
  2026-11-29. Its README says it was made "with heavy AI assistance".
- **Layout:** every star and galaxy is a Kopernicus body whose `referenceBody = Sun`: "Stock Sun remains the root and
  is never edited" (`docs/ManualObjectOrbits.md`). Orbits are circular at epoch 0 with `period = 3E300` and
  `mode = OFF`, "an arbitrary circular orbit [that] encodes a Cartesian position". Example: 15 Leonis Minoris at
  `semiMajorAxis = 5.808e17` (61 ly) with `sphereOfInfluence = 3.26e13` (`Systems/MilkyWay/Systems/
  15_leonis_minoris.cfg`). Sagittarius A* is a Sun-parented body at 8,277 pc (2.55e20 m); GN-z11 at 9,755 Mpc
  (3e26 m).
- **Scale:** real. "EVERYTHING IS REAL SCALE! If you can't go 100 times the speed of light, don't even bother going
  anywhere other than the closest stars."
- **What breaks, per its README:** far from home "KSP breaks down at these camera distances and applies Infinity
  kelvin temperatures to everything" (heat cheats required); saving crashes after about 10 million years of warp
  (UT about 3e14 s); "Most interstellar mods [work] but the objects move with the home star"; "completely untested
  due to it being insanely hard to go anywhere". The Infinity matches the float threshold in §1.2 (UNVERIFIED which
  stock path produces it).
- **What it relies on:** Kopernicus with `DisableFarAwayColliders`, `UseOnDemandLoader`,
  `ResetFloatingOriginOnKSCReturn` and `TrulyMassiveSystem` (`Misc/KopernicusOnDemand.cfg`; the last two are not in
  Kopernicus master's default config, so their meaning is UNVERIFIED), SDF (Scatterer's far-star fix), Singularity,
  Distant Object Enhancement, Cinematic Shaders to remove the skybox.
- **For us:** proof that KSP loads and saves bodies at 1e17–1e26 m with Kerbol as the root, and nothing about
  flying there.

### 2.2 Kopernicus (LGPL-3.0)
- `src/Kopernicus/RuntimeUtility/PreciseFloatingOrigin.cs`, read for behaviour: at the Space Center, Tracking Station,
  editor and main menu, and at `FlightDriver.Start`, stock sets the floating origin from float transform positions;
  Kopernicus recomputes them in doubles. Our `Physics/PreciseFloatingOrigin.cs` does the same (M2). The changelog
  calls it "a distant universe stabilization workaround" (v243) and notes code that "helps stability with real large
  distance systems" (v251).
- Its default `DisableFarAwayColliders = true` matches our `FarColliderGuard`.
- The R-T-B Kopernicus page lists navball oddities at interstellar map zoom. A KSP bug report describes
  single-precision round-off in the maneuver-node and patched-conic code (bugs.kerbalspaceprogram.com, issue 24582;
  UNVERIFIED how far it reaches).

### 2.3 Others
| Pack | Licence | Scale | Root | Notes |
|---|---|---|---|---|
| Galaxies Unbound | not checked (forum only) | 1/100 of real; the pack fits in about 1 ly | Kerbol | Its developer warned that scaling up causes bugs; a user saw Blueshift's multiplier cut out far from its stars. |
| Kerbal Star Systems 2 | none on GitHub (README read only) | stars "several light-years away" | Kerbol (Kopernicus pack) | Successor to GU; no technical notes on distance. |
| KGS + SDF | CC-BY-NC-SA on SpaceDock (SDF) | stars far from Kerbol | Kerbol | SDF patches Scatterer's atmospheres far from Kerbol; "orbits are jaggy at distances past 1E+20". |
| Infinite Discoveries galaxy mode | GPL-3 | `newSun` at 2.06e13 m | a new root, "Kagittarius-A*" | The old root becomes a black hole, the home star a new body; Kerbin re-parented with `PostSpawnOrbit` (research 09 §3.8). Precedent for a home star that is not the root, set up at startup. |
| Kcalbeloh | (research 09) | 2.718e14 m, up to 100× (about 2.9 ly) | Kerbol | |

Nothing found re-roots KSP while it runs.

## 3. What the root does and does not change

| Effect of distance from Kerbol | Where | Fixed by moving the root near the player? | Fixed by a patch with Kerbol as the root? |
|---|---|---|---|
| Body positions in a system | reverse chain | not needed: stock already anchors on the dominant body | not needed |
| First placement at a scene start | `FlightDriver.Start`, vessel loading | yes | maybe: place vessels relative to their body once the chain is reversed (UNVERIFIED that the order allows it) |
| Vessels near each other in the gap | unreversed drivers, `Kerbol.position + pos` | yes, if the root follows the ship | only with a local frame in the gap (for example a massless anchor body near the ship) |
| Float `magnitude` to far bodies | `FlightIntegrator`, lighting, scaled raycasts, mods | no: home is still that far away | yes, path by path, like `FarVesselPressure` |
| Clock and drive speed | UT budget | no | no |

So a moved root buys precise placement and deep-space docking far from home. It does not remove the float threshold
or the travel-time problem.

## 4. Options

### (a) Kerbol stays the root, real positions, precision patches
- **How:** each system's star at its real position from home (the flying plan's spots with no squeeze), frozen orbits
  as Real Galactic Systems does or as our ProxyStars already are (at 1e20 m a Kerbol orbit's period is about 6e21 s).
  Patches where §3 says "maybe" and "yes".
- **Home, KSC, R&D, career, contracts:** unchanged.
- **Saves:** unchanged format; bodies keep their indices.
- **CommNet:** unchanged; the DSN never reaches another star anyway (O15: crewed relays).
- **Mods assuming `Bodies[0]` is the sun and the root:** unaffected.
- **Double pool:** both groups' stars at real positions; real spacing (3.5 ly) is far larger than any SOI, so the
  flying plan's separation rule, re-centring and Hop are not needed, except for real close pairs.
- **Flying plan:** spots become real positions; FD3's curve, FD15's re-centring and the squeeze disappear; rockets
  stop being a way to other stars.
- **Limit:** the float threshold at 1.8e19 m (1,950 ly) for every stock float path that measures to a far body, and
  scene-start placement of tens of km at the galactic centre unless placement becomes body-relative. Docking in the
  gap fails somewhere past 1e16–1e18 m.
- **Cost:** low per patch; unknown number of patches. Decided by E1–E3.

### (b) Re-root to the current star while the game runs
- **How:** at a scene change, make the star of the player's system the body with no parent, give Kerbol an orbit
  around it, rebuild `orbitingBodies`, the orbit drivers and `Planetarium.Orbits`, and set it back when the player
  goes home.
- **Needs from stock:** everything `PSystemManager` sets once at startup (`acs/PSystemManager.cs:300-325`: the parent
  links, `sun.sun`, `sunFlare.sun`, `Planetarium.fetch.Sun`), the root lookups (`Bodies[0]` in `acs/FlightGlobals.cs`,
  `acs/CelestialBody.cs:1056`, `acs/PhysicsGlobals.cs:2895`), the `referenceBody == null` and `orbitDriver == null`
  checks (5 each), CommNet's network, the reverse chain.
- **Home, career:** `Planetarium.fetch.Sun` must stay Kerbol for the 150 contract and Sentinel uses, so the root and
  "the Sun" separate, which nothing in stock expects.
- **Saves:** which body is the root must be saved by us and applied before vessels load.
- **Mods:** anything that walks parents to `Bodies[0]` (USI's gravity brake, stock FinePrint
  `acs/FinePrint.Utilities/CelestialUtilities.cs:600`) loops or ends on null from a pool body.
- **Double pool:** the other group's star becomes a child of the current root.
- **Verdict:** the most invasive option, with no benefit over (c). Not recommended.

### (c) A placeholder root added at startup, moved by rewriting its children
- **How:** append one body to the pool at startup (an invisible, near-massless root) and make Kerbol and both
  ProxyStars its children before `PSystemManager` builds the tree. Kerbol keeps index 0 and its `bodyName`. To move
  "the origin" to the player's region at a scene change, add the same offset to every child's orbit (Kerbol, both
  stars, vessels in the gap): nothing in a system moves relative to its star.
- **Needs from stock:** `Planetarium.fetch.Sun` set back to Kerbol after `PSystemManager` (it would pick the
  placeholder); the three `Bodies[0]` fallbacks in `FlightGlobals` pointed at the placeholder; a check of what a
  near-zero-mass root does to orbits about it (research 09 §7: extreme hyperbolas are UNVERIFIED in stock's solver).
  Infinite Discoveries shows a home star that is not the root can work when set up at startup.
- **Home:** Kerbol and its planets move as one when the origin moves; home vessels orbit their planets and are not
  affected. KSC and R&D keep Kerbin.
- **Saves:** one more body (a `PoolLayout.Version` bump, appended, so no index changes); the origin offset saved in
  our scenario; vessels in the gap rewritten with the offset.
- **CommNet:** unchanged.
- **Mods:** parent walks that stop at `Bodies[0]` no longer reach it from a pool body (the stars orbit the
  placeholder, not Kerbol), so they need the same care as in (b). Making the stars children of Kerbol instead would
  keep those walks working but put the stars' positions back through Kerbol's coarse coordinates.
- **Double pool:** both stars children of the placeholder, at real positions relative to it.
- **Flying plan:** spots in galactic coordinates; the layout centre becomes the origin offset; no squeeze.
- **Limit:** exact coordinates near the player anywhere; the float threshold to home remains (§3), so home's bodies
  must be hidden or redirected in float code when far away.
- **Cost:** high; startup tree surgery and save handling. Decided by E4, only if E1 fails early.

### (d) Real scale near the player, squeezed or re-centred beyond (the flying plan's moving centre)
- **How:** the flying plan as accepted (FD3, FD15), with the to-scale zone at real scale (9.46e15 m per ly) and its
  radius set to the distance E1 proves (target about 1e17 m: about 10 ly, a handful of neighbours). Two choices for
  flights past the zone:
  - squeeze beyond, as planned: a far trip is shorter than real;
  - re-centre during the flight: when the ship nears the zone's edge, a scene change moves the layout centre along
    the route (P4's reload trips take 2–4 s), so every light-year is flown. At 30 c a 10 ly zone is about 105 real
    seconds of warp between reloads; the galactic centre would take about 2,700 of them.
- **Home, saves, CommNet, career, mods, double pool:** as (a): Kerbol stays the root and at the origin, nothing
  changes index, and home is never far in KSP coordinates, so the float threshold is never reached.
- **Limit:** set by E1's measured distance, not by the galaxy's size.
- **Cost:** low on top of the flying plan: a scale constant, the zone radius, and optionally re-centring in flight.

## 5. Ranking

| Rank | Option | Key reason |
|---|---|---|
| 1 | (d) real scale in a zone that follows the player | Keeps Kerbol as the root and home near the origin, so neither the root assumptions nor the float threshold come into play; builds on the accepted flying plan. Needs only E1 to show about 1e17 m works. |
| 2 | (a) real positions everywhere, Kerbol as root | Simplest if it works, but the float threshold at 1.8e19 m and tens of km of scene-start error at the centre make the whole galaxy unlikely without many patches. |
| 3 | (c) placeholder root at startup | Exact coordinates near the player anywhere, but a body-count change, save handling and stock root patches, and it still needs the float fixes. Only if E1 fails below about 1e17 m. |
| 4 | (b) runtime re-root | Most invasive, no precedent, no gain over (c). |

Either way, at real scale only drives and wormholes cross between stars, and the far side of the galaxy needs drives
near 1,000 c or wormholes (§1.3). The squeezed layout stays as a setting for players who want rockets to reach the
nearest stars.

## 6. Deciding experiments
- **E1. Distance ladder with Kerbol as the root** (`exp-far-precision`). Widen `PG_PROXY_DISTANCE` past 1e15 m and load
  a system at 1e16, 1e17, 1e18, 1e19, 2e19, 1e20 and 8e20 m. At each:
  - a landed rover and an orbiting probe at a scene start, a quickload and a main-menu reload: height change within
    10 cm, no explosions, orbit unchanged;
  - two vessels 100 m apart in a planet orbit (expected steady, reverse chain) and in the gap (expected one spacing of
    jitter);
  - a ship crossing into the star's SOI from the gap at 100,000× warp (stock's 50× slow-down, research 28 §1.5);
  - map view: the star, its planets, orbit lines, the navball;
  - temperatures and solar flux on a part (Real Galactic Systems' Infinity kelvin), `vessel.distanceToSun`;
  - the log: exceptions, NaN, Infinity.
  Pass: the largest distance where all of these hold. That distance sets the zone radius in (d), or opens (a).
- **E2. Float-overflow audit.** List stock code that takes a float `magnitude` or `sqrMagnitude` of a difference
  involving a body transform, the sun, or a scaled body (start from `acs/FlightIntegrator.cs:1336`, 1846-1909,
  `Sun.cs`, `OrbitRendererBase`), then confirm in game at 2e19 m which return Infinity and what reads them. Decides
  how many patches (a) needs.
- **E3. Scene-start order.** Whether the dominant body's chain is reversed before vessels are placed at
  `FlightDriver.Start` and on vessel load. If it can be, landed placement becomes exact at any distance and (a)'s
  worst error goes away.
- **E4. Placeholder root** (`exp-root`, only if E1 fails below about 1e17 m, or to measure the cost of (c) early): on
  its own install, append a near-massless root at startup with Kerbol and both ProxyStars as children; keep
  `Planetarium.fetch.Sun` on Kerbol; point the `Bodies[0]` fallbacks at the root. Check KSC, a contract offer, a comet
  spawn, CommNet, save and load, and one origin move at a scene change with a vessel in a generated system and one in
  the gap.
- **E5. Drives at range** (with the flying plan's step 5): Blueshift at 30 c and with its multiplier at 1,000 c over
  1e17–1e20 m: where it stops at a star, UT accuracy, real time.

## Sources
- Real Galactic Systems: https://github.com/Chitak985/ksp-real-galactic-systems (Apache-2.0, commit a4cbfb0):
  `README.md`, `docs/ManualObjectOrbits.md`, `RealGalacticSystems/Misc/KopernicusOnDemand.cfg`,
  `RealGalacticSystems/Systems/MilkyWay/Systems/15_leonis_minoris.cfg`. No issues filed.
- Kopernicus: https://github.com/Kopernicus/Kopernicus (LGPL-3.0): `CHANGELOG.md` (v243, v251, v257),
  `src/Kopernicus/RuntimeUtility/PreciseFloatingOrigin.cs` (behaviour only),
  `build/KSP19PLUS/GameData/Kopernicus/Config/01_DefaultConfig.cfg`; R-T-B fork page: https://github.com/R-T-B/Kopernicus
- Kerbal Star Systems 2: https://github.com/StarCrusher96/Kerbal-Star-Systems-2 (no licence; README only).
- Galaxies Unbound forum thread (search snippets only):
  https://forum.kerbalspaceprogram.com/topic/198895-111x-1123-galaxies-unbound-a-stellar-odyssey-131143-27june-2023/
- KSP bug report on single-precision round-off in patched conics: https://bugs.kerbalspaceprogram.com/issues/24582
- SDF and KGS: https://spacedock.info/mod/4585/SDF%20(Space%20Distance%20Fix) (owner pointer, read 2026-12-08).
- Infinite Discoveries galaxy mode, Kcalbeloh: research 09 §3.8.
- Decompile counts: `grep` over the `exp-root` agent's ILSpy output of `Assembly-CSharp.dll` (1.12.5).
