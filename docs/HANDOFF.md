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
| Research | 10 reports, fact-checked, summary, critique, sources (`docs/research/`) | ILSpy answers for the open stock-code questions (test plan §6) |
| Build and CI | KSPBuildTools project, CI on Linux/Windows with Mono and .NET, MIT licence | Build against your install |
| Seeded galaxy | Sectors, spiral arms, regions, seed text; identical on every runtime CI tests | — |
| Star systems | Stars, companions, planets, moons, rings, belts, atmospheres, names | Judge the look in game |
| KSP mapping | Real → KSP units with limit checks (Earth twin = Kerbin) | Tune gravity, atmospheres, warp limits in game |
| Orbit maths | Kepler solvers, propagation, live readouts | — |
| UI data layer | Lists, search, sort, filters, live values, favorites, detail | — |
| Galaxy map data | Star colours, brightness, cloud LOD, picking | The renderer (shaders, cameras) |
| Travel logic | Checks, planner, arrival aiming, trip state | Cruise speed, jump cost, arrival ΔV; the in-game flow |
| M1 pool test | Injection, re-skin, save stamping, parking, swap, physics fixes, debug window; reviewed, 7 bugs fixed | Run `docs/m1-test-plan.md`; check 54 `M1-VERIFY` notes |
| Parked crew | Fixed locally: away crew stay Assigned (`Persistence/AwayCrew.cs`), verified in game (`docs/m1-results.md`) | — |
| UI | Boundless Missions framework, toolbar, navigator, Galaxy/Favorites/Settings panels, seed setup | Check 9 `UI-VERIFY` notes in game |
| Star lighting (M2) | Done locally: active star for light, flux, heat and panels; home guards; ProxyStar distance 1e13 m chosen from a sweep (`docs/m2-results.md`) | Taste values for star brightness and colour |
| Celestial objects | Branch `feature/celestial-objects`: asteroids, comets, constellations, nebulae, remnants, clusters in Core (`docs/celestial-objects.md`) | Spawning asteroids and comets as KSP vessels; drawing constellations and nebulae |
| Not started | — | System and Travel tabs, map renderer, travel flow |

Every guess about stock KSP behaviour is marked in the code. To list them:
```bash
grep -rn "M1-VERIFY" src/ProceduralGalaxies
```
```bash
grep -rn "UI-VERIFY" src/ProceduralGalaxies/UI
```

## 4. What to do first, in order

1. **Run M1** with `docs/m1-test-plan.md`. It is the gate for everything else: the design depends on a pooled body
   being created, re-skinned and hidden without breaking saves.
2. **Bring back** `KSP.log` (lines `[ProceduralGalaxies]` and `[PG event]`), the event order per scene load, the
   `M1 cost` lines, memory over 20 swaps, and the ILSpy answers.
3. **Decide from the results** (test plan "Kill or pivot signals"):
   - all good → M2 (ProxyStar lighting, multi-star flux, solar panels);
   - the skin does not survive scene changes → re-apply it on every scene start;
   - the skin cannot be applied before vessels load → a `Game(ConfigNode)` postfix;
   - `RebuildSphere` too slow or leaky → fixed archetype slots with parameter tweaks only.
4. **Set the travel numbers** in `src/ProceduralGalaxies.Core/Travel/TravelSettings.cs` (all marked "TBD by owner").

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
