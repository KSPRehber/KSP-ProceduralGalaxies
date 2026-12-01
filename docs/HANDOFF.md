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
| Galaxy map data | Star colours, brightness, cloud LOD, picking | The renderer (shaders, cameras) |
| Travel logic | Checks, planner, arrival aiming, trip state | Cruise speed, jump cost, arrival ΔV; the in-game flow |
| M1 pool test | Done: injection, re-skin, save stamping, parking, swap, physics fixes, debug window; run in game (`docs/m1-results.md`) | Open `M1-VERIFY` notes (list below); career-only checks |
| Parked crew | Fixed locally: away crew stay Assigned (`Persistence/AwayCrew.cs`), verified in game (`docs/m1-results.md`) | — |
| UI | Boundless Missions framework, toolbar, navigator, Galaxy/Favorites/Settings panels, seed setup | Check 9 `UI-VERIFY` notes in game |
| Star lighting (M2) | Done locally: active star for light, flux, heat and panels; home guards; ProxyStar distance 1e13 m chosen from a sweep (`docs/m2-results.md`) | Taste values for star brightness and colour |
| Generated systems (P3) | Planned (`docs/p3-plan.md`): 40-slot pool, terrain, looks, atmospheres, biomes from the seed | — |
| Celestial objects | Branch `feature/celestial-on-p3`: asteroids, comets, constellations, nebulae, remnants, clusters in Core (`docs/celestial-objects.md`) | Spawning asteroids and comets as KSP vessels; drawing constellations and nebulae |
| System tab | Branch `feature/system-tab` (on `feature/celestial-on-p3`): System panel (ui-design §6.3) and "View system" on the star detail | Check its `UI-VERIFY` layout in game |
| Not started | — | System and Travel tabs, map renderer, travel flow |

Every guess about stock KSP behaviour is marked in the code. To list them:
```bash
grep -rn "M1-VERIFY" src/ProceduralGalaxies
```
```bash
grep -rn "UI-VERIFY" src/ProceduralGalaxies/UI
```

## 4. What to do next, in order

1. **P3** (`docs/p3-plan.md`): any star materializes on a 40-slot pool, with terrain, scaled looks, atmospheres and
   biomes generated from the seed. Start with its step 0 probes.
2. **Owner decisions** that do not block P3:
   - the travel numbers in `src/ProceduralGalaxies.Core/Travel/TravelSettings.cs` (all marked "TBD by owner");
   - star-light taste values (`docs/m2-results.md`, "Open");
   - contracts in foreign systems, and progress and crew XP keyed by slot name (P4).

## 5. Decisions already made

- Standalone: no Kopernicus dependency (and conflicts with it and Principia).
- The home system and Kerbol never change. Foreign systems use a pool of placeholder bodies under one ProxyStar
  that orbits Kerbol at 1e13 m.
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
- `tools/`: table generators and the GoldenCheck / system-dump tool.

## 7. Continuing with Claude Code locally

Open Claude Code in the cloned folder. `CLAUDE.md` gives it the build commands and project rules. Useful opening
prompt: "Read docs/HANDOFF.md. Here is my M1 KSP.log: …"
