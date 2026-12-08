# KSP-ProceduralGalaxies

A standalone (no Kopernicus) mod for Kerbal Space Program 1.12.5 that generates an entire galaxy from a seed.

**Status:** M1, M2, P3, P5 and P4 (travel) are on `main`. What is being worked on now, open fixes and owner decisions:
[`docs/STATUS.md`](docs/STATUS.md). Setup and history: [`docs/HANDOFF.md`](docs/HANDOFF.md); design decisions:
[`00-SUMMARY.md`](docs/research/00-SUMMARY.md).

## Concept
- The galaxy exists only as seeded, hierarchical data (galaxy → 64 ly sectors → star systems → bodies), generated on background threads.
- The home system stays stock. Each visited foreign system is shown through a fixed pool of placeholder bodies under one re-skinnable ProxyStar, so save files keep stable body indices.
- Distance-based LOD: distant regions render as nebula clouds, nearer ones resolve into selectable stars, only the current system is real KSP bodies.
- Star and body lists with live orbital values; favorites and renames are stored as a small delta layer over the seed.

## Repository layout
```
src/ProceduralGalaxies.Core/          Pure C# (net48 + net8.0), no Unity/KSP. Thread-safe.
  Determinism/                         Hashing, PRNG, fixed-point tables, DetMath (cross-platform exp/log/pow).
  Generation/                          Galaxy disc model and sector star fields.
  Systems/                             Star evolution, companions, planets, moons, rings, belts, names.
  Ksp/                                 Real units -> KSP units (ScaleProfile) with validation against KSP limits.
  Orbits/                              Kepler propagation and live orbit readouts for the UI.
  Browse/                              UI data layer: star lists, search/sort/filter, live values, system,
                                       favorites and detail view models.
  MapData/                             Galaxy map data: star colours, photometry, cloud LOD, angular picking,
                                       constellations.
  SmallBodies/                         Named asteroids, dwarf planets and comets; spawnable space objects.
  DeepSky/                             Nebulae, supernova remnants, open and globular clusters.
  Travel/                              Interstellar trips: departure checks, planning, arrival aiming, state.
  Model/, Delta/                       VBIDs, star records, player renames and favorites.
src/ProceduralGalaxies/               KSP plugin (net48, KSPBuildTools 1.1.1, Harmony 2): bootstrap,
                                       conflict detection, per-save GalaxyScenario, new-game settings page.
  UI/Framework/                        uGUI toolkit adapted from Boundless Missions by its author (MIT here).
  UI/                                  Navigator window, toolbar button, panels, galaxy setup window.
tools/ProceduralGalaxies.GoldenCheck/ Determinism check, runs under .NET 8, .NET Framework and Mono.
tools/gen_tables.py                   Regenerates the integer lookup tables (IMF, exp).
tests/ProceduralGalaxies.Core.Tests/  xUnit tests (.NET 8).
tests/golden/sectors.txt              Golden digests of generated sectors.
GameData/ProceduralGalaxies/          What gets installed into KSP (Plugins/ is filled by the build).
docs/                                 Research and design notes.
```

## Building

Requirements: .NET 8 SDK. Optional: Mono, to run the determinism check on KSP's runtime.

**Core and tests** (no KSP needed):
```bash
dotnet test tests/ProceduralGalaxies.Core.Tests
```

**Plugin**, against your KSP install. Create `src/ProceduralGalaxies/ProceduralGalaxies.csproj.user` (git-ignored):
```xml
<Project>
  <PropertyGroup>
    <KSPBT_GameRoot>C:\path\to\Kerbal Space Program</KSPBT_GameRoot>
  </PropertyGroup>
</Project>
```
Install Harmony 2 into that KSP (CKAN: `Harmony2`), then:
```bash
dotnet build ProceduralGalaxies.sln -c Release
```
The plugin DLLs land in `GameData/ProceduralGalaxies/Plugins/`. Copy or symlink `GameData/ProceduralGalaxies`
into your KSP `GameData`.

Without a KSP install (as CI does), unzip the stripped
[KSPLibs 1.12.5](https://github.com/KSPModdingLibs/KSPLibs) assemblies into a folder, put
`GameData/000_Harmony/0Harmony.dll` next to them, and pass
`-p:KSPBT_GameRoot=<folder> -p:KSPBT_ManagedPath=<folder>/KSP_x64_Data/Managed -p:KSPBT_InstallCKANDependencies=false`.
On Linux `KSPBT_ManagedPath` is required, because KSPBuildTools otherwise looks in `KSP_Data/Managed`.

## Determinism
The same seed must give the same galaxy on every machine and runtime. The rules are in
[`docs/determinism.md`](docs/determinism.md). Check them with:
```bash
dotnet run --project tools/ProceduralGalaxies.GoldenCheck -f net8.0 -- tests/golden/sectors.txt
dotnet build tools/ProceduralGalaxies.GoldenCheck -c Release -f net48
mono tools/ProceduralGalaxies.GoldenCheck/bin/Release/net48/ProceduralGalaxies.GoldenCheck.exe tests/golden/sectors.txt
```
After an intentional generation change: bump `GeneratorVersion.Current`, then rerun the first command with `-write`.

To look at what the generator makes, dump systems as text:
```bash
dotnet run --project tools/ProceduralGalaxies.GoldenCheck -f net8.0 -- --system C0FFEE 420.0.0 0 10
```

## Compatibility
Incompatible by design: **Kopernicus** (replaces the same planetary-system prefab) and **Principia**
(fixes its body tree once per session). The plugin detects both and warns at the main menu.

## Starting a game
New saves get a **Procedural Galaxies** page in the new-game settings: star density (10–100 %) and whether to
choose the seed. With seed choice on, the first visit to the Space Center opens a window that takes any text
as the seed (a 16-digit hex code is used as is; blank is random). Seed and density are then fixed for that save.

## License
MIT, see [`LICENSE`](LICENSE). Code is written from scratch: no code is copied from GPL or LGPL mods
(Kopernicus, Scatterer, HyperEdit and others are studied for behaviour only).
