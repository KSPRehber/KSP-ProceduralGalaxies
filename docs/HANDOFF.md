# Handoff: cloud → local PC

Everything from the cloud sessions is on GitHub (`main`): https://github.com/KSPRehber/KSP-ProceduralGalaxies
CI is green (Linux and Windows core tests, plugin build). Nothing lives only in the cloud.

## 1. Get it onto your PC

```bash
git clone https://github.com/KSPRehber/KSP-ProceduralGalaxies.git
```

The repo is private, so git asks you to sign in. GitHub Desktop or the GitHub CLI (`gh auth login`) handle that.

## 2. One-time setup

1. Install the **.NET 8 SDK** (https://dotnet.microsoft.com/download). Visual Studio 2022 or Rider work too.
2. Use a **clean KSP 1.12.5** install for testing: no Kopernicus, no Principia. Install **Harmony 2** into it
   (CKAN identifier `Harmony2`).
3. Point the build at the install. Create `src/ProceduralGalaxies/ProceduralGalaxies.csproj.user` (git-ignored):
   ```xml
   <Project>
     <PropertyGroup>
       <KSPBT_GameRoot>C:\path\to\Kerbal Space Program</KSPBT_GameRoot>
     </PropertyGroup>
   </Project>
   ```
4. Build and test:
   ```bash
   dotnet test tests/ProceduralGalaxies.Core.Tests
   ```
   ```bash
   dotnet build ProceduralGalaxies.sln -c Release
   ```
5. Link the mod into the game instead of copying it, so every build is live. On Windows, from an admin prompt:
   ```bat
   mklink /J "C:\path\to\Kerbal Space Program\GameData\ProceduralGalaxies" "C:\path\to\KSP-ProceduralGalaxies\GameData\ProceduralGalaxies"
   ```
6. Turn on the debug tools: create `GameData/ProceduralGalaxies/debug.cfg` containing
   `PG_DEBUG { enabled = true }`. In game, the modifier key (Alt) + P opens the debug window.

## 3. Where things stand

| Area | Done in the cloud | Needs your PC |
|---|---|---|
| Research | 17 reports, summary, critique, sources (`docs/research/`); 11–17 read the decompiled game and its assets | — |
| Build and CI | KSPBuildTools project, CI on Linux/Windows with Mono and .NET, MIT licence | Build against your install |
| Seeded galaxy | Sectors, spiral arms, regions, seed text; identical on every runtime CI tests | — |
| Star systems | Stars, companions, planets, moons, rings, belts, atmospheres, names | Judge the look in game |
| KSP mapping | Real → KSP units with limit checks (Earth twin = Kerbin) | Tune gravity, atmospheres, warp limits in game |
| Orbit maths | Kepler solvers, propagation, live readouts | — |
| UI data layer | Lists, search, sort, filters, live values, favorites, detail | — |
| Galaxy map data | Star colours, brightness, cloud LOD, picking | — (the renderer is done in P5) |
| Travel logic | Checks, planner, arrival aiming, trip state | Cruise speed, jump cost, arrival ΔV; the in-game flow |
| M1 pool test | Done: injection, re-skin, save stamping, parking, swap, physics fixes, debug window; run in game (`docs/m1-results.md`) | Open `M1-VERIFY` notes (list below); career-only checks |
| Parked crew | Fixed locally: away crew stay Assigned (`Persistence/AwayCrew.cs`), verified in game (`docs/m1-results.md`) | — |
| UI | Boundless Missions framework, toolbar, navigator, Galaxy/Favorites/Settings panels, seed setup | Check 9 `UI-VERIFY` notes in game |
| Star lighting (M2) | Done locally: active star for light, flux, heat and panels; home guards; ProxyStar distance 1e13 m chosen from a sweep (`docs/m2-results.md`) | Taste values for star brightness and colour |
| Generated systems (P3) | Done on branch `p3-plan`, draft PR #3 (`docs/p3-plan.md`, `docs/p3-results.md`): any star on a 40-slot pool with generated terrain, scaled textures, gas-giant bands, star colours, atmospheres and biomes; 100/100 systems validated in game; landed vessels survive reloads | Taste review of the looks; merge PR #3 |
| Celestial objects | In Core on `p3-plan`: asteroids, comets, constellations, nebulae, remnants, clusters (`docs/celestial-objects.md`) | Spawning asteroids and comets as KSP vessels; drawing constellations and nebulae |
| System tab | Merged into `p5-plan` (P5 step 6): System panel (ui-design §6.3) and "View system" on the star detail | Check its `UI-VERIFY` layout in game |
| Sky, galaxy map, planet visuals (P5) | Done locally on branch `p5-plan` (`docs/p5-plan.md`, `docs/p5-results.md`): generated sky; galaxy map with KSP-style systems and hand-offs to KSP's map; loading a system from the map; rings, rocks, lava glow, close-up textures; our own shaders (D3D11 and OpenGL checked) | Taste review (`tools/ingame/out/p5review/`); Escape/Alt+G by hand; Metal on a Mac |
| Travel (P4) | Steps 1–8 done on branch `p4-travel` (`docs/p4-plan.md`, exit tests in `docs/p4-results.md`): jumps and cruises from the Travel tab and its confirm window, maneuver helpers, arriving at a planet, progress records per system; flying across the gap allowed (O19d) | Owner: the reload trips' memory (12 MB each) and the 1 s transaction budget (stock's saves); merge to main; then `docs/flying-plan.md` (flying between stars, warp drives), the uninstall tool |

Every guess about stock KSP behaviour is marked in the code. To list them:
```bash
grep -rn "M1-VERIFY" src/ProceduralGalaxies
```
```bash
grep -rn "UI-VERIFY" src/ProceduralGalaxies/UI
```

## 4. What to do next, in order

1. **Review and merge P3** (draft PR #3; results in `docs/p3-results.md`) and P5 (branch `p5-plan`, results in
   `docs/p5-results.md`). In-game tests: `tools/ingame/`.
2. **The looks phase** (owner decision 2026-12-03), before P4:
   - the taste pass over P3 and P5 values, with the review shots in `tools/ingame/out/p5review/`;
   - more terrain and planet types;
   - EVE (Redux), Blackrack's volumetric clouds and Scatterer, through generated per-planet settings. Each gets a fresh
     test install; Blackrack's clouds needs the owner's copy.
3. **Owner decisions:**
   - P3 taste values: palettes, relief, crater density, sky and water colours, band contrast, star colour strength;
   - thick atmospheres (some ocean worlds get 1 100–3 400 kPa);
   - the travel numbers: decided 2026-12-07 (the defaults, O1–O10);
   - star-light taste values (`docs/m2-results.md`, "Open");
   - contracts, progress, science, crew XP and CommNet in foreign systems: decided 2026-12-07 (O11–O15, built in P4 step 7).
4. **P4:** travel between systems, with parked vessels and save keys per system (`docs/research/00-SUMMARY.md` §8).
5. **Later (owner request 2026-12-05, not to build yet): an API for customizers.** Let other modders and players add
   handmade (static) star systems at chosen galaxy positions, tune the procedural looks (palettes, styles, cloud kinds,
   ground families, probabilities) and add new kinds of things, without the player tuning anything by hand. First step
   when it comes up: a design note (config nodes that ModuleManager can patch, plus a small C# registration API for
   other DLLs), covering stable IDs for handmade bodies, pool limits, and pinning so a changed config never changes the
   ground under parked vessels (as `SurfacePins` does for generator versions).
6. **Later (owner, 2026-12-05): ships on the galaxy map.** Today only stock's map shows ship orbits, for the loaded
   system; the galaxy map shows stars and each system's planets from data, plus the dashed route line to the destination.
   Add vessels and their orbits to the galaxy map's system view (from their orbit elements, as it draws planet orbits,
   parked systems' vessels included), and a travelling ship's path between stars once cruise trips exist (P4 step 3).

## 5. Decisions already made

- Standalone: no Kopernicus dependency (and conflicts with it and Principia).
- The home system and Kerbol never change. Foreign systems use a pool of 80 placeholder bodies in two slot groups of 40
  (`PGSlot00`–`39` and `PGSlot40`–`79`, pool layout 3), each under its own stand-in star (ProxyStar). Both stars orbit
  Kerbol at 1e13 m on opposite sides, so up to two generated systems are in KSP at once (`docs/double-pool-plan.md`).
- The group of the system you are in is never re-skinned. A load goes into the other group: the one the system last
  used if it is empty (sticky group), else an empty one, else one holding no vessels, else the one loaded longer ago.
  No confirm: a notice says which system left KSP and how many of its vessels were parked. Revert stays blocked after a
  load in flight.
- Trips between home and the loaded systems, and between the two loaded systems, are insert trips (about 1 s). A trip
  to a system no group shows re-skins the other group in scene first, with no hop and no reload; the reload path is
  kept only as a fallback.
- The Tracking Station lists every vessel, live and parked, in our IMGUI list in KSP's skin; Fly on a parked vessel
  loads its system first.
- A second live system is acceptable up to 250 MB (measured 7–40 MB). The "Keep two systems loaded" setting (DP9) is
  decided but not built.
- Pool slots keep fixed internal names (`PGSlot00`…) and stay in the body lists when hidden; renames are display-only.
- Seed and star density are chosen at save creation and then locked.
- UI is uGUI, copied from Boundless Missions (relicensed MIT by its author).
- Generation must be bit-identical on every platform (`docs/determinism.md`).

## 6. Map of the repo

- `docs/research/00-SUMMARY.md`: the decision document; start here for any design question.
- `docs/m1-test-plan.md`: the local test checklist.
- `docs/ui/ui-design.md`, `docs/ui/galaxy-ui-mockup.html`: UI spec and interactive mockup.
- `src/ProceduralGalaxies.Core/`: pure C#, fully tested (generation, mapping, orbits, UI data, map data, travel).
- `src/ProceduralGalaxies/`: the KSP plugin (Pool, Persistence, Swap, Physics, UI).
- `tools/`: table generators and the GoldenCheck / system-dump tool; `tools/ingame/`: in-game test scripts (P3 step 7).

## 7. Continuing with Claude Code locally

Open Claude Code in the cloned folder. `CLAUDE.md` gives it the build commands and project rules. Useful opening
prompt: "Read docs/HANDOFF.md. Here is my M1 KSP.log: …"
