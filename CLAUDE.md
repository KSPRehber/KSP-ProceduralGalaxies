# KSP-ProceduralGalaxies

Standalone (no Kopernicus) KSP 1.12.5 mod that generates a galaxy from a seed. Status and next steps:
`docs/HANDOFF.md`. Design decisions: `docs/research/00-SUMMARY.md`.

## Build and test

```bash
dotnet test tests/ProceduralGalaxies.Core.Tests
```
```bash
dotnet build ProceduralGalaxies.sln -c Release
```
The plugin needs `KSPBT_GameRoot` (see README "Building"). Without a KSP install, build against the stripped
KSPLibs assemblies as README describes; on Linux also pass `KSPBT_ManagedPath`.

Shader bundles (only after changing `unity/PGShaders`; needs Unity 2019.4.18f1, KSP's exact version; never while KSP
runs, since the bundles are read from the linked GameData):
```bash
Unity -batchmode -nographics -quit -projectPath unity/PGShaders -executeMethod PGShaders.BuildBundles.All -logFile -
```

Determinism check (must pass under .NET and Mono):
```bash
dotnet run --project tools/ProceduralGalaxies.GoldenCheck -f net8.0 -- tests/golden/sectors.txt
```

## Rules

- `src/ProceduralGalaxies.Core` has no Unity or KSP references and targets net48 + net8.0. KSP's runtime library
  is small: no System.Numerics, System.Memory or netstandard. Warnings are errors.
- Generation code follows `docs/determinism.md`: no `Math.Exp/Log/Pow/Sin/Cos` (use `DetMath`), no
  `System.Random` or `GetHashCode`, append-only hash streams, and any change to generated output bumps
  `GeneratorVersion.Current` and regenerates the golden file with `-write`. Exceptions: terrain, surface colour and
  biome changes bump `SurfaceGenerator.Version`, and KSP mapping changes bump `KspMapper.Version` (`GeneratorVersion`
  feeds every sector hash, so bumping it regenerates the whole galaxy). `GoldenCheck --validate` must report 0
  problems after any mapping or surface change.
- Never remove pool bodies from KSP's body lists and never rename `bodyName`: vessel saves reference bodies by index.
  Changing pool slot count or order bumps `PoolLayout.Version`.
- Unity and KSP objects are touched only on the main thread; background work uses Core objects only.
- `GameEvents` / `EventData` handlers must be instance methods (or non-capturing lambdas), never static methods: KSP's
  `EvtDelegate` reads `evt.Target.GetType()`, so a static handler throws inside `Add` and is never subscribed.
- Mark assumptions about stock KSP behaviour that only a decompile or in-game test can confirm with
  `// M1-VERIFY:`, and unverified UI layout with `// UI-VERIFY:`.
- Do not copy code from GPL/LGPL mods (Kopernicus, Scatterer, HyperEdit…): study behaviour, write our own.
- UI copy: plain and direct, no emoji, buttons say what they do (`docs/ui/ui-design.md` §11).
