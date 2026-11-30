# M1 pool spike: local test plan

M1 proves the riskiest part of the design: a pooled body can be created standalone, re-skinned and hidden
without breaking saves (docs/research/00-SUMMARY.md §8). All M1 code compiles against the stripped KSP 1.12.5
assemblies but has **never run**. Every guess about stock behaviour is marked in the source:

```bash
grep -rn "M1-VERIFY" src/ProceduralGalaxies
```

Work through this list on a clean KSP 1.12.5 install with only Harmony 2 and this mod (no Kopernicus, no
Principia). Keep `KSP.log` from every run; the mod's lines start with `[ProceduralGalaxies]`, and the load-order
probe's lines with `[PG event]`.

## 0. Setup
1. Build against your install (README "Building"), copy `GameData/ProceduralGalaxies` and `000_Harmony` into the
   game's `GameData`.
2. Turn on the debug tools: add a file `GameData/ProceduralGalaxies/debug.cfg` containing
   `PG_DEBUG { enabled = true }`, or set the environment variable `PG_DEBUG=1`.
3. In-game, the debug window toggles with the modifier key (Alt on Windows/Linux by default) + P.

## 1. Startup and injection
- [ ] The game reaches the main menu. `KSP.log` has the pool injection lines with timings and no exceptions.
- [ ] `PGSlot00` (ProxyStar, Sun clone) and `PGSlot01` (planet, Duna clone) get the flightGlobalsIndex values just
      after the stock bodies. The injector logs an error if a slot lands elsewhere (M1-VERIFY in PoolInjector).
- [ ] Kerbol is still `Planetarium.fetch.Sun`; the sky, sunlight and lens flare look stock.
- [ ] Record the KSPCommunityFixes "Planetary system loaded in" time, or the injector's own timing, with the pool on.
      Compare against the mod removed.

## 2. Hidden slots soak (no swap yet)
With both slots parked, visit every scene and check for exceptions or visual artefacts:
- [ ] Space Center, VAB/SPH, launch, flight, map view, Tracking Station, R&D, Mission Control (a contract offer),
      Astronaut Complex.
- [ ] The two slots appear in no target list, map, Tracking Station body list or contract.
- [ ] Let an asteroid or comet spawn (time warp in the Tracking Station). CommNet works normally.
- [ ] Quicksave (F5), quickload (F9), return to the main menu, load again.

## 3. Galaxy creation
- [ ] New game: the "Procedural Galaxies" settings page shows density and "Choose the galaxy seed".
- [ ] First Space Center visit opens "Create this save's galaxy". Type `Kerbal`: the seed code reads
      `92678FBC1719A9CB`. Create it, then check `persistent.sfs` has the `seed`, `densityPerMille` and `poolVersion = 1`.
- [ ] "Later" closes the window, and it comes back on the next Space Center visit.
- [ ] With "Choose the galaxy seed" off, a random seed is written with no window.

## 4. The swap (the core of M1)
1. In the Tracking Station, press "Materialize test system A" in the debug window (both slots start hidden).
   Launch any vessel, then in flight press "Put active vessel in orbit of the planet slot" (the same stock call as
   the Alt+F12 cheat menu's Set Orbit).
2. Run "Swap A→B→A" from the debug window. It saves, goes to the Tracking Station, parks the vessel, re-skins both
   slots to a generated system B, re-skins back to A, restores the vessel and refocuses it.
- [ ] Every step logs with its time, and no exception appears.
- [ ] The vessel comes back with the same `pid`/`persistentId`, the same orbit, and the same crew.
- [ ] Repeat with a vessel **landed** on the planet slot: same position, not under the terrain, not exploding.
- [ ] Revert to launch is blocked after the swap.
- [ ] Repeat with a **crewed** vessel. Parked crew stay "Assigned" with no vessel (code review finding, not fixed
      yet): check the Astronaut Complex after a save/reload with the vessel parked, wait out the respawn timer, then
      restore. If a kerbal is respawned or shown missing, parking must take the crew out of the roster and put them
      back on restore.
- [ ] Load a save with a vessel orbiting the planet slot **from the main menu in a fresh session**: the skin is
      re-applied and the vessel stays in orbit (not parked). This is the load path the review fixed.

## 5. Lifecycle paths
- [ ] Load the save from the main menu after a swap: the slots show the same skin (from the stored values).
- [ ] Return to the main menu and load a **different** save, then back.
- [ ] F9 across a swap (quicksave before, quickload after) and the reverse.
- [ ] A save made **without** the mod loads with it. A save made **with** the mod fails safely without it: KSP
      warns about missing bodies instead of moving vessels to the wrong body.

## 6. Measurements to bring back
- [ ] Event order per scene load (`[PG event]` lines): onGameStateLoad, ProtoVessel loads, `GalaxyScenario.OnLoad`,
      onLevelWasLoadedGUIReady. If the skin cannot be applied before ProtoVessels are created, M1's pivot is a
      `Game(ConfigNode)` postfix (00-SUMMARY §8 kill signals).
- [ ] `M1 cost` lines: RebuildSphere and scaled-mesh time per slot.
- [ ] Memory (Task Manager / `top`) over 20 swap cycles.
- [ ] Answers for the open stock questions (ILSpy on your `Assembly-CSharp.dll`): where `FlightIntegrator.sunBody`
      is assigned; whether `ModuleDeployableSolarPanel` reads `Planetarium.fetch.Sun`; whether stock sorts spawned
      bodies by flightGlobalsIndex; whether `PSystemManager.localBodies` and `FlightGlobals.Bodies` are the same list.

## 7. Physics safety checks
- [ ] Land on the planet slot after a re-skin: wheels and legs do not sink (far-collider guard).
- [ ] Fly from Kerbin's surface to orbit and back: no jumps when the floating origin resets
      (`PreciseFloatingOrigin` logs how many calls it redirected; 0 means the patch did not find its target).

## Exit criteria (from 00-SUMMARY §8)
Indices unchanged across sessions; re-skinned values survive KSC → TS → Flight; the parked vessel returns intact
(orbiting and landed); no exception spam; no memory growth over 20 swaps beyond an agreed bound; saves made with or
without the mod load safely; event-order and cost numbers recorded.

## Kill or pivot signals
- `RebuildSphere` leaks, or takes more than a few seconds per slot → archetype slots with parameter tweaks only.
- The skin does not survive scene changes → re-apply on every scene start.
- The skin cannot be applied before ProtoVessels are created → `Game(ConfigNode)` postfix.

## 8. Navigator panels (Galaxy, Favorites, Settings)
These are built on the Boundless Missions framework but have never run. Layout guesses are marked:
`grep -rn "UI-VERIFY" src/ProceduralGalaxies/UI`.
- [ ] The toolbar button opens the navigator in the Space Center, Tracking Station and flight; no duplicate buttons
      after 10 scene changes; no input lock left after closing it, F2, or a scene change.
- [ ] Galaxy tab: a sector near the core (~20 000 stars) scrolls smoothly; the thin scrollbar drags; search by name,
      `#17`, a pasted VBID and a pasted sector `x.y.z` all work; class chips, favorites-only and sort change the list.
- [ ] Distances and speeds tick without the frame rate dropping (the list only rewrites changed values).
- [ ] Detail pane: rename shows immediately in the list and survives a save/reload; the original catalogue name is
      shown; the VBID can be selected and copied.
- [ ] Favorites tab groups by sector; a favorite on a star removed by a lower density shows as missing, not as an error.
- [ ] Settings tab: seed and density are read-only and match the save; the update-rate setting is kept across sessions
      (`GameData/ProceduralGalaxies/PluginData/Settings.cfg`).
