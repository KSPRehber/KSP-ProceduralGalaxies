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

## Experiment: moving the root (exp-root, 2026-12-08)

Branch `exp-root` (from `p4-travel` 241565c), install `Root-1` (a reflink copy of Almost-Stock, its mod linked to the
branch's build), save `pgroot` (a copy of `pgtravel`), script `tools/ingame/exproot.py`, results and pictures in
`test-output/fullscale/root-2026-12-08/run1/`. Everything here is behind `PG_ORIGIN_ROOT=1`; without it the branch
behaves as `p4-travel`.

### What was built (option c)
- **A placeholder root, `PGOrigin`**, cloned from Kerbol's prefab at startup and made the prefab root. It is appended
  as body 97, after the pool, so no index changes and `pgtravel` loaded unchanged. Saves made with it hold ships
  around body 97 and need it. Its mass is small (mu 1e15 m³/s², radius 1 km, hidden), so orbits about it are frozen:
  about 2e5 KSP years at 1e13 m.
- **Kerbol and both ProxyStars are its children**, on one ring of radius 1e13 m. `Planetarium.fetch.Sun` stays Kerbol,
  so the 150 contract, Sentinel and comet uses still read Kerbol as "the Sun".
- **The origin move** (`POST /origin/move {anchor, distanceM}`, Tracking Station only) re-lays out the root's
  children:
  - the anchor star goes 1e13 m from the root;
  - Kerbol and group 0's star are set D apart along their current direction;
  - ships orbiting the root keep their offset and velocity relative to their nearest star.

  The layout is saved with the game (`OriginLayoutScenario`) and applied again on load, only when it differs.

### Root assumptions found (decompile of the Almost-Stock 1.12.5 Assembly-CSharp)
- **Structural, broken when the root is not `Planetarium.fetch.Sun`; four places, all patched:**
  - `Planetarium.FixedUpdate` and `UpdateCBs` start `FindRootBody` from `Sun`. From Kerbol, the root's other children
    and their systems would never be updated.
  - `Planetarium.FrameIsRotating` walks the tree from `Sun`.
  - `CelestialBody.CBUpdate`'s solar-day walk loops `while (body.referenceBody != Planetarium.fetch.Sun)` and exits
    only on null. From Kerbol itself, or any body outside Kerbol's subtree, it never ends, because the root is its own
    parent. Patched to stop at the body's own star or at the root.
  - `FlightGlobals.getMainBody(Vector3d)` searches SOIs from `bodies[0]`, so a position in a generated system would
    resolve to Kerbol.
- **Reset after spawn:**
  - `PSystemManager.SpawnBody` points `Planetarium.fetch.Sun`, `Sun.sun` and `SunFlare.sun` at the root.
  - `CelestialBody.Start` recomputes Kerbol's SOI from its new orbit: 1.7e14 m, which swallows both stars. It is
    re-asserted to 4e12 m.
- **Generic, working with any root:**
  - the reverse chain (`OrbitPhysicsManager.SetReverseOrbit` walks drivers until a body has none);
  - `Planetarium.UpdateCBsRecursive`;
  - `CelestialBody.referenceBody` (a body with no driver is its own parent);
  - patched conics' SOI exit to `referenceBody.referenceBody`.
- **Not exercised** (the test save is sandbox):
  - `SentinelUtilities.cs:499` steps `referenceBody.orbit.referenceBody` and would hit a null orbit at the root, for
    orbits around non-home bodies;
  - `FlightGlobals.GetMidSystemPlanet` reads `Bodies[i].orbit` for every body;
  - contracts, comets and Sentinel with a career save.
- **Our code:** five touch points:
  - `PoolInjector` (the stars' parent at prefab time and at fix-up);
  - the map zoom limit;
  - the orbit-line hider (Kerbol's placement orbit);
  - the home guards (the origin excluded like a pool body).

### Results
Distance ladder. D is the distance from Kerbol to L's star. "On L" means the origin moved to L, with Kerbol D away.
"Control" means the layout stays anchored on Kerbol with L D away from the root, which is what Kerbol-as-root gives.
The gap pair was placed 100 m apart before each reading.

| D | L orbiter, SMA spread over 8 s (both layouts) | L lander, height change (both) | Gap pair on L | Gap pair, control | Control exceptions |
|---|---|---|---|---|---|
| 1e16 m | ≤ 2e-11 | ≤ 1.6 cm, 70/70 parts | 99.99 m, ±0.04 mm | 91.9 m | stock time formatter overflow, 2,274 times in about 10 s |
| 1e18 m | ≤ 2e-11 | ≤ 1.6 cm | 100.01 m, ±0.02 mm | 1,267 m, ±0.29 m | the same |
| 1e20 m | ≤ 2e-11 | ≤ 1.6 cm | 100.05 m, ±0.02 mm | 5.6 m, ±58 m; in the first run the other ship broke into 4 pieces | and `TransferMath` |
| 8e20 m | ≤ 2e-11 | ≤ 1.7 cm | 100.10 m, ±0.1 mm | 51.8 m, ±132 m | and `TransferMath` |

- **Space Center with Kerbin 8e20 m from the root** (131 km double spacing there):
  - a rover launched on the runway sat still with its brakes on: 0.005 m/s, height steady to 0.1 mm, 26 parts;
  - no exceptions.
- **In-flight map view at L** is smooth even in the control (pictures `ladder.8e+20.*-orbit-map.png`).
- **Main-menu reload:** the layout came back from the save, and L's vessels and the gap pair were as before.
- **Failures:**
  1. **Jump home with the origin on L and Kerbol 8e20 m away froze KSP.** The in-scene insert finished and saved, then
     the main thread never returned (about 300% CPU, no log output). The last line is `PreciseFloatingOrigin`
     correcting the origin by 3.4e13 m, about half of Unity's float spacing at 8e20 m.
     - The same jump with Kerbol 1e16 m away worked: a correction of 3.1e8 m, and the game stayed responsive.
     - Loading the save from after the frozen jump, moving the origin to Kerbol first and then flying the ship was
       clean: 1e13 m from the root, SMA spread 2e-14, no exceptions.
     - The cause is not pinned, since there is no stack. Candidates:
       - float world offsets at 8e20 m;
       - stock's patched conics on the escape patch about the near-massless root, with eccentricity about 1e13.
  2. **Tracking Station or map focused on a system far from the root draws orbit lines in about 100 km stair steps.**
     The owner's screenshot showed Kerbin with the root 8e20 m away. Nothing re-anchors there: stock's reverse chain is
     flight-only.
  3. **Orbits about the near-massless root far from it** have periods around 1e17 s or more. Stock's time formatter
     then overflows every frame (`KSPUtil.PrintTime` → `Math.Abs(int)`), and the transfer planner throws
     (`TransferMath`). This came from the control layouts.
  4. **Two ships near each other far from the root** (the control): the non-active one jitters by tens of metres, and
     at 1e20 m it broke apart.

### Verdict
- **In-system play does not need a moved root.** Orbit, landing, the Space Center and the flight map are clean 8e20 m
  from the root, because stock re-anchors on the dominant body. The scene-start placement error expected in §3 was not
  seen: landers moved at most 1.7 cm at every distance, in both layouts.
- **What moving the root does fix:**
  - ships near each other in the gap near a far star: exact, against metres to kilometres of error and a breakup;
  - the Tracking Station and map view of the player's system;
  - the formatter and transfer exceptions, by keeping the player's region near the root.
- **Real scale for the whole galaxy is reachable at the coordinate level** (8e20 m tested), at this cost:
  - one appended body and a save rule;
  - four stock patches and the spawn resets;
  - five touch points in our code;
  - a saved layout.
- **Plus rules the experiment showed:**
  - The origin moves only at a scene change.
  - Anything that takes the player to a far system must move it first: trips, map and Tracking Station focus, loads,
    the Space Center. An in-scene jump of 8e20 m froze the game; one of 1e16 m did not. Cross-system trips beyond
    about 1e16 m must take the reload path with an origin move.
  - The root's mass must keep periods of things orbiting it within stock's formatter, or those orbits must stay near
    the root.
- **Still open:**
  - the freeze's cause;
  - the float-threshold paths of §1 that measure to home. Not hit here, because our ActiveStar points the sun at the
    local star.
  - a career save (contracts, comets, Sentinel with a non-Kerbol root);
  - a ship flying the gap far from the root under warp.

## Experiment: precision patches, Kerbol as root (exp-far-precision, 2026-12-08)
Branch `exp-far-precision` (fa90ddf), install `Far-1`, script `tools/ingame/farsweep.py`. Results and pictures:
`test-output/fullscale/far-precision-2026-12-08/` (run2: 1e13 and 1e16 m; run4: 1e17 m near the system; run3, run6–run8:
SOI entries and the 1e17 m gap with the fixes). Kerbol stayed the root. Each distance relaunched KSP with
`PG_PROXY_DISTANCE` (cap widened to 1e21 m on the branch) and used a fresh copy of `farbase`: pgtravel with the rover
moved to flat ground on PGSlot03, because on PGSlot01 it slid with its brakes on and stock refused to save. The sweep
stopped at 1e17 m on the coordinator's call; `exp-root` covers 1e18 m and beyond.

### Results

| | 1e13 m (today) | 1e16 m (1 ly) | 1e17 m (10.6 ly) |
|---|---|---|---|
| Landed rover: largest frame-to-frame jump (second difference, 500 frames) | 3.8e-5 m | 2.5e-6 m | 2.0e-6 m |
| Landed rover moved by F9 / a Tracking Station round trip / a reload from disk | 8.4 / 5.1 / 9.6 cm | 4.1 / 7.6 / 8.6 cm | 7.3 / 7.3 / 5.4 cm |
| Height above the terrain after settling | 0.838 m | 0.844 m | 0.838 m |
| 487 km orbit: jitter; a mate 100 m behind, relative jitter | 0.64 mm; 8e-6 m | 0.64 mm; 6e-6 m | 0.64 mm; 5e-6 m |
| Orbit after warp, F9 and a reload | unchanged (sma within 2e-7) | unchanged | unchanged |
| Ship in the gap: largest frame-to-frame jump | 1 mm | 5e-8 m | 16 m (10–12 of 500 frames) |
| Gap: orbit size spread over 10 s | 9e-13 | 1e-11 | 3–4e-7 |
| Gap: mate asked 100 m behind, after placing / warp / reload | 100 / 100 / 100 m | 84 / 69 / 80 m | 93–125 / 80 / 138–172 m |
| Gap: relative jitter of the two ships while both are in physics | 5e-6 m | 3e-6 m | 3–5e-6 m |
| Gap: part temperature; solar flux | 128 K; 2.5e-3 | 128 K; 2.5e-9 | 128–190 K; 2.5e-11 |
| SOI entry at 100,000× (100 km/s, aimed 0.3 SOI off centre) | entered in 22 s | froze; 21 s with fix 1 | froze; 14 s with fix 1 |
| Exceptions | stock patched-conic ones only (below) | none with fix 1 | date OverflowException every frame; none with fix 2 |

- Near a generated system nothing changed between 1e13 and 1e17 m: the limit for landed vessels, orbits, scene starts,
  F9, reloads, warp and the flight map (`run4/shots/1e17-orbit-map.png`) is not reached by 1e17 m.
- In the gap the distance shows as one double spacing (16 m at 1e17 m) each time positions are rebuilt from
  Kerbol-relative orbits: going on or off rails, warp, a reload, a scene start, and an occasional single-frame jump of
  that size. Two ships next to each other move tens of metres apart through a warp or a reload. While both are in physics
  their relative motion is exact. Docking in the gap far from Kerbol is unreliable past about 1e16 m.

### E3: the scene-start order
The active vessel's body chain is reversed before any vessel unpacks. Stock's `FlightGlobals.setActiveVessel` calls
`OrbitPhysicsManager.CheckReferenceFrame` (`acs/FlightGlobals.cs:2686-2687`), which calls `setDominantBody` and
`SetReverseOrbit` up the chain (`acs/OrbitPhysicsManager.cs:568-600, 842-860`). Every run logged the chain as
`PGSlot03< PGSlot00< Sun#` (reversed) at our flight addon's `Start`, with `FlightGlobals.ready` still false, and the rover
unpacked at physics frame 82. `OrbitPhysicsManager.Start` alone would not reverse it (it only copies `currentMainBody`,
`:155`), but `setActiveVessel` has already done it. So landed placement is body-relative at any distance, as measured:
the 4–10 cm moves are the same at 1e13 and 1e17 m (wheels settling). The branch has an optional anchor
(`StockFixes/FarAnchor.cs`, `PG_FAR_ANCHOR=1`); it is not needed and was off in every run.

### E2: stock code measuring far distances in single precision (decompile)
- `acs/FlightIntegrator.cs:1336` `vessel.distanceToSun`, a float magnitude: Infinity past 1.84e19 m from the sun body.
  Nothing in stock reads it (mods may). Measured finite at 1e17 m (1.0e17).
- `acs/AeroGUI.cs:502`: a float `sqrMagnitude` in the debug aero window; display only.
- `acs/Vessel.cs:7828, 7853` (load and unload ranges), `acs/FlightGlobals.cs:4331`, `acs/physicalObject.cs:146`,
  `acs/PQSCity.cs:527`, `acs/PQSCity2.cs`: Infinity there means "far away", which is the right answer.
- Solar flux (`acs/FlightIntegrator.cs:1845-1909`) and body flux (`acs/CelestialBody.cs:2036`) work in doubles in scaled
  space: no overflow at galactic distances.
- Our code: no float distance to a far body (`Pool/ScaledLooks.cs:733` works in scaled units; it would overflow only
  past 1e23 m).
- Not run at 2e19 m (the sweep stopped at 1e17 m).

### What broke, and the two fixes
1. **The game froze on a fast SOI entry, from 1e16 m.** Stock's Maneuver Planner app (`ManeuverTool` →
   `TransferTypeSimple.UpdateTopData` → `TransferMath.CalculateStartEndXferTimes` → `TransferMath.AlignmentTime`) passed
   -2.7e13 rad to `UtilMath.ClampRadians`, which subtracts 2π in a loop (`acs/UtilMath.cs:248-276`). At that size each
   subtraction rounds away, so the loop never ends. In the log, "CheckEncounter: failed to find any intercepts at all"
   repeats, then "setting new dominant body", then nothing; the bridge answers 504 "Game is busy". At 1e13 m the same call
   gives -2.9e9 rad: about 4.6e8 turns of the loop, a stall rather than a freeze.
   **Fix 1, `StockFixes/ClampRadiansLoop.cs`:** for angles of 1e6 rad or more, `ClampRadians` and `ClampRadiansPI` use a
   remainder, with stock's ranges; Infinity gives NaN. It logs the first five with their caller, which is how the path
   above was found. With it, SOI entries at 1e16 and 1e17 m pass. `exp-root`'s in-scene freeze (R1, a Jump home from
   8e20 m, cause not pinned) may be the same loop; UNVERIFIED.
2. **OverflowException every frame at 1e17 m.** `KSPUtil.DefaultDateTimeFormatter.get_date_from_UT` casts years to an
   int and takes `Mathf.Abs` (`acs/KSPUtil.cs:695-708`). Past about 2e16 s the cast gives int.MinValue and Abs throws; the
   Maneuver Planner prints transfer times that long. **Fix 2, `StockFixes/DateOverflow.cs`,** clamps the time to what the
   year counter holds. With it, run8 at 1e17 m had no exceptions. This is likely the formatter exception `exp-root` saw
   from 1e18 m with the root at Kerbol; UNVERIFIED.
3. **Stock limits seen at every distance, 1e13 m included, not fixed:**
   - A ship falling straight at a star's centre, with no angular momentum, gets a NaN orbit and is deleted ("had a NaN
     Orbit and was removed").
   - A near-straight hyperbola about Kerbol (any fast ship in the gap) makes the patched-conic solver fail every frame:
     `Orbit.GetDTforTrueAnomaly` returns NaN, then a NullReferenceException in `PatchedConics._CalculatePatch` and
     "CheckEncounter: failed to find any intercepts". Deep circular Kerbol orbits gave the same exception at 1e13 m
     (not seen at 1e16–1e17 m). The SOI entry still happens through stock's on-rails position check ("On-Rails SOI
     Transition"), and warp then drops straight from 100,000× to 1×; stock's 50× slow-down before an SOI did not happen
     at 1e16 or 1e17 m.
   - One terrain exception (`PQ.GetRightmostCornerPQ` in `PQS.UpdateEdges`) after a 1e16 m SOI entry, once, like S-1.

### Verdict
- **A to-scale zone of about 1e17 m (10 ly) works with Kerbol as the root,** with fixes 1 and 2, for everything near a
  system. The exception is close formations in the gap: ships there jump and drift by one double spacing (16 m at
  1e17 m) whenever positions are rebuilt.
- Fix 1 matters for any layout with far stars: without it a fast ship entering a star's SOI froze the game at 1e16 m.
  Fix 2 matters from about 1e17 m.
- Not tested here: 1e18 m and beyond, the 2e19 m float threshold, a career save at range.

### Fixes after the first run (exp-root, 2026-12-08; STATUS rows R1–R7)
- **R2, the rule:** the root moves to the player's system before vessels are built there. The cases:
  - **Flight start:** a prefix on `FlightState.Load` uses the arriving vessel's star, or home for a new launch, or the
    nearest star for a ship in the gap.
  - **The Space Center and the editors:** home, when they are requested and again at their own game load.
  - **The Tracking Station:** its focus (`onPlanetariumTargetChanged`).

  Ships in the gap are carried, whether they are live vessels or still in the flight state. Checked: focus on Kerbin
  moves the root home and focus on L's planet moves it back; the Space Center is home; flying L's lander anchors on L.
  `onLevelWasLoaded` was too late for both flight and the Space Center, because both build their vessels first.
- **Found on the way:** the Space Center built Kerbin's ships while Kerbol was still 8e20 m from the root. Float
  positions put them outside Kerbol's SOI, and they came out orbiting the root on hyperbolas carrying Kerbin's speed:
  10 ships in `pgroot` (P4T2-home's saved REF went from 1 to 97). Fixed by the Space Center rule above, checked on a fresh copy
  through Tracking Station → Space Center → Tracking Station and a flight at L.
- **R1, the freeze:** the cause is stock `UtilMath.ClampRadians`, which subtracts 2π in a loop. It was fed about
  -2.7e13 rad by the Maneuver Planner (`TransferMath.AlignmentTime`), as the exp-far agent found. Its
  `StockFixes/ClampRadiansLoop.cs` and `DateOverflow.cs` were cherry-picked.
  - With them, the forced in-scene jump of 8e20 m (`PG_ORIGIN_INSCENE=1`) stays responsive. But the ship lands 8e20 m
    from the root (131 km spacing), and Kerbin's terrain threw a `NullReferenceException` in
    `PQ.GetRightmostCornerPQ`.
  - So with the moving root every trip takes the reload path, and the root moves at flight start. The jump home from L
    with Kerbol 8e20 m away then arrives 1e13 m from the root, SMA spread 1e-13, no exceptions.
- **R3:** falls out of R2. With the root moved to the focused system, Kerbin's orbit lines are smooth in the Tracking
  Station (`rule-ts-kerbin.png`).
- **R4:** mu stays 1e15 m³/s²:
  - gap gravity is about 1e-11 m/s² at 1e13 m;
  - the layout is frozen;
  - a ship escaping a star becomes a hyperbola of eccentricity about 1e5 about the root, with no trouble in the tests.

  The time display is fixed by `DateOverflow`: 2e16 s and up print as 2,147,483,646 years instead of throwing every
  frame. With R2 the player's ship stays within about 1e14 m of the root, where periods print normally.
- **R5, a career copy** (`pgrootcareer` from `pgcareer`): the Space Center moved the root home. 30 days there gave
  5 contracts naming neither a pool body nor the root; the home guards were clean; no exceptions. Not exercised:
  comets, asteroids (none in the save, none spawned) and Sentinel.
- **R6:** a flight that starts on a ship in the gap anchors on its nearest star. The ship beside L, 8e20 m from the
  root, flew 1.5e13 m from it, and 100,000× warp near the root stayed steady (SMA change 5e-11). Not built: a ship
  crossing between distant stars drifts from the root within one flight and would need a re-anchor by reload along the
  way.
- **R7:** unchanged. It was not hit, because ActiveStar points the sun at the local star.
