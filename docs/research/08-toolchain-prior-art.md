# Toolchain, project setup and prior art/licensing

**TL;DR**

- **Target:** KSP 1.12.x runs on Unity **2019.4.18f1 LTS**. 1.12.2 was the last feature update. 1.12.5 (2023-01-11, launcher-only changes) is the latest release. Compile against KSP's own Mono BCL in `KSP_x64_Data/Managed` with **KSPBuildTools 1.1.1** (MIT, NuGet). Use `TargetFramework net48` (or `net472`), `LangVersion` 12, `PlatformTarget x64`.
- **The BCL is small.** The KSPLibs 1.12.5 zip contains only `mscorlib`, `System`, `System.Core`, `System.Xml`, `System.Configuration`, `System.Security`, Mono.* and I18N*. It has **no** `netstandard.dll`, `System.Numerics`, `System.IO.Compression`, `System.Memory`, `System.Runtime.Serialization`, `System.Xml.Linq` or `System.Data`. So the core must be `net48`/`net472`, not `netstandard2.0`. `ValueTuple` and `ValueTask` are in mscorlib. `Ionic.Zip.dll` is available for compression.
- **Linux path pitfall.** On Linux, stock KSPBT looks for the Managed folder at `KSP_Data/Managed`. KSPLibs and Windows installs use `KSP_x64_Data/Managed`. CI must pass `KSPBT_ManagedPath` explicitly, or use the KSPBT `compile` action, which already does.
- **CI without KSP:** use the KSPBT reusable actions (`setup-ckan`, `compile`, `assemble-release`), pinned to `@1.1.1`, with the KSPLibs stripped 1.12.5 zip. Run pure-C# core tests with `dotnet test`. Also run them under Mono, because CoreCLR and Mono differ in float and BCL behaviour.
- **Dependencies:** a hard dependency on Harmony2 (HarmonyKSP, MIT, 2.2.1.0). No Kopernicus. ModuleManager only if we expose `.cfg` tables. KSPBurst (MIT) is an optional speed-up later.
- **Prior art:** a procedural galaxy has been tried several times. Randomized KSP Systems (2014) re-skinned the stock bodies in place. To Boldly Go and Infinite Discoveries generated Kopernicus configs offline. All of them stalled, for the same reasons: they materialize every body in one KSP system at 1e14–1e16 m, they mutate live bodies only partly, they couple tightly to Kopernicus, Scatterer and EVE, and they had no CI or tests.
- **Licensing:** choose **MIT with clean-room code**, or LGPL-3.0 if we ever adapt Kopernicus code. **Never copy GPL code** (KopernicusExpansion-Continued wormholes, Scatterer, HyperEdit, Randomized Systems, TBG, Infinite Discoveries). Never ship ARR or ND assets (Galactic Neighborhood, Sigma Dimensions, Galaxies Unbound, KSS2, Kcalbeloh). Never commit KSP or Unity DLLs.
- **Determinism:** never seed from `string.GetHashCode()`. Randomized Systems did this. Infinite Discoveries also mixed its seeded RNG with Python's unseeded global `random`. Use an explicit 64-bit hash and our own PRNG. Let integer decisions drive the galaxy's structure. Store `generatorVersion` in the save.
- **Compatibility:** declare CKAN `conflicts` for Kopernicus, because both mods want to own `PSystemManager.Instance.systemPrefab`. Do the same for Principia, which inserts a fixed body tree once per session, and back both up with runtime checks. KSP Retooled (a Unity 6.7 community continuation) is a possible second build target later.

Method: I cloned these repos into `/tmp/claude-0/research-clones/`: KSPBuildTools, KSPCommunityFixes, HarmonyKSP, Kopernicus, Principia, KopernicusExpansion-Continued (KEC), Randomized-KSP-Systems, Infinite-Discoveries, To-Boldly-Go (TBG), Galactic-Neighborhood (GN), Kcalbeloh-System, Kerbal-Star-Systems-2, KSPBurst, KSPLibs (`ksplibs-git`), and a sparse checkout of NetKAN. The forum (forum.kerbalspaceprogram.com) returned HTTP 403 to direct fetches, so forum claims come from search-result snippets and are marked as such. Anything not checked against a source is marked **UNVERIFIED**. A fact-check pass corrected this report, and the corrections are merged below.

---

## Part A — Toolchain and project setup

### A1. Engine and runtime facts

| Fact | Value | Source |
|---|---|---|
| Unity version for KSP 1.12.x | **2019.4.18f1 LTS** ("Upgrade project to Unity 2019.4.18f1 LTS", 1.12.0 changelog) | https://wiki.kerbalspaceprogram.com/wiki/1.12 ; forum "Modders notes 1.12.0" (https://forum.kerbalspaceprogram.com/topic/203394-modders-notes-1120, search snippet) |
| Last feature update | 1.12.2 | https://wiki.kerbalspaceprogram.com/wiki/1.12.2 |
| Latest release | 1.12.5, released 2023-01-11, launcher-only changes. No source calls it the "final" patch, but no later release exists. | KSP wiki (search) |
| Mono system DLLs | KSPBuildTools does **not** use the .NET Framework reference assemblies. It sets `FrameworkPathOverride`, `_FullFrameworkReferenceAssemblyPaths` and `_TargetFrameworkDirectories` to the Managed folder, and also `NoStandardLib`, `DisableImplicitFrameworkReferences` and `AutomaticallyUseReferenceAssemblyPackages=false`. It references `mscorlib.dll`, `System.dll`, `System.Core.dll`, `System.Xml.dll`, `UnityEngine*.dll`, `Assembly-CSharp.dll` and `Assembly-CSharp-firstpass.dll` from there. | `KSPBuildTools/KSPCommon.targets` lines 55–100 |
| Managed folder path | `KSPBT_ManagedPath = $(KSPBT_GameRoot)/$(_KSPBT_ManagedRelativePath)`. The relative path **depends on the OS**: `KSP_x64_Data/Managed` on Windows, `KSP_Data/Managed` on Linux, `KSP.app/Contents/Resources/Data/Managed` on macOS. | `KSPBuildTools/KSPCommon.props` lines 71–74; `.github/actions/compile/action.yml` line 83 |

**Linux and CI pitfall.** The KSPLibs zip contains only `KSP_x64_Data/`. The KSPBT `compile` action works on ubuntu only because it passes `-p:KSPBT_ManagedPath=$KSP_ROOT/KSP_x64_Data/Managed` explicitly. A hand-written Linux CI step that sets only `KSP_ROOT` or `KSPBT_GameRoot` will look in `KSP_Data/Managed` and fail. A Linux developer with a native Linux KSP install gets the Linux path, which is correct for that install.

### A1b. BCL inventory for KSP 1.12.5 (verified)

I listed the KSPLibs `KSP-1.12.5.zip`, a body-stripped copy of `KSP_x64_Data/Managed`, with `unzip -l` and checked it with `strings`.

- **Present:** `mscorlib`, `System`, `System.Core`, `System.Xml`, `System.Configuration`, `System.Security`, `Mono.Security`, `Mono.Posix`, `Mono.Cecil`, `I18N*`, `Ionic.Zip.dll`, plus the Unity and KSP assemblies.
- **Absent:** `netstandard.dll`, `System.Numerics.dll` (so no `BigInteger`), `System.Numerics.Vectors`, `System.Memory`, `System.IO.Compression.dll`, `System.Runtime.Serialization`, `System.Xml.Linq`, `System.Data`.
- **Inside mscorlib** (type-name strings found): `ValueTuple`2` and `ValueTask`1`, so C# tuples should work. `ReadOnlySpan`1` is also present, but probably internal to Mono, so do not rely on it. KSPCF publicizes `mscorlib:System.Runtime.CompilerServices.Unsafe`, which implies an internal `Unsafe` class.
- **`IsExternalInit`** is absent, so `init` accessors and records need a polyfill (an internal `System.Runtime.CompilerServices.IsExternalInit` class).

What this means:

- A `netstandard2.0` core assembly **will not load**. Ship the core as `net48` or `net472`.
- For compression use `Ionic.Zip`, or write the code ourselves.
- `Task.Run` works. KSPCF's FastLoader uses it at `KSPCommunityFixes/Performance/FastLoader.cs` lines 575, 1231, 1875 and 2472.
- A forum post also lists `System.IO.Compression.dll` as missing from the KSP distribution (topic 205209, search snippet), which agrees with the inventory.

### A2. Target framework and C# language version: what real mods use

| Mod | `TargetFramework` | `LangVersion` | File |
|---|---|---|---|
| KSPCommunityFixes 1.41.1 | `net472` | `12` | `KSPCommunityFixes/KSPCommunityFixes.csproj` lines 9–10 |
| Kopernicus release 257 | `net4.8` | `14` | `src/Kopernicus/Kopernicus.csproj` lines 15–16 |
| KSPBuildTools test plugin | `net48` | `7.3` | `KSPBuildTools/tests/plugin-mod*/*.csproj` |
| Principia adapter | `v4.7.2` (old-style csproj; one configuration uses v3.5) | `latest` | `ksp_plugin_adapter/ksp_plugin_adapter.csproj` |
| KSPModdingWiki Linux guide (2026) | `net4.8` | `9` | wiki page "Creating a New Plugin on Linux in 2026" |

- KSPCF and Kopernicus show in practice that a high `LangVersion` (12–14) is fine for features that are purely compiler-side.
- Features that need runtime support carry more risk:
  - `Span<T>` and `System.Memory` are absent (see A1b).
  - `init` and records need the `IsExternalInit` polyfill. Neither KSPCF nor Kopernicus has one.
  - Whether default interface methods work on KSP's Mono is **UNVERIFIED**. Avoid them.

### A3. KSPBuildTools (KSPModdingLibs), the de-facto MSBuild SDK

- **Package:** `KSPBuildTools` on NuGet, version **1.1.1** (2025-12-01, per CHANGELOG), MIT (`LICENSE.md`). Docs: https://kspbuildtools.readthedocs.io. Repo: https://github.com/KSPModdingLibs/KSPBuildTools.
  - Add it as `<PackageReference Include="KSPBuildTools" Version="1.1.1"/>`. The README (line 22) says "Pinning the version is highly recommended".
  - It can also be used as a git submodule that imports `KSPCommon.targets`.
- **Renames in 1.0.0:** every property got a `KSPBT_` prefix, for example `KSPRoot` became `KSPBT_GameRoot` and `RepoRootPath` became `KSPBT_ModRoot`. Older tutorials are out of date.
- **Locating the game** (`docs/msbuild/ksp-install.md`), in priority order:
  1. `KSPBT_GameRoot`. Put it in `*.csproj.user`, never in the csproj.
  2. The `KSP_ROOT` environment variable.
  3. A `KSP/` folder in the solution directory.
  4. `ReferencePath`.
  5. The default Steam location.

  An install counts as valid if `Assembly-CSharp.dll` exists at the OS-specific managed path (see A1).
- **Key properties** (`docs/msbuild/configuration.md`):

  | Property | Default / meaning |
  |---|---|
  | `KSPBT_ModRoot` | `$(MSBuildProjectDir)/../GameData/$(MSBuildProjectName)/` |
  | `KSPBT_ModPluginFolder` | `./` |
  | `KSPBT_ReferenceSystemAssemblies`, `KSPBT_ReferenceUnityAssemblies`, `KSPBT_ReferenceGameAssemblies` | true |
  | `KSPBT_ReferenceModAssemblies` | true (false in the Unity configuration) |
  | `KSPBT_GenerateAssemblyAttribute` | true. Generates `[KSPAssembly]` from `Version`. |
  | `KSPBT_GenerateDependencyAttributes` | true. Generates `[KSPAssemblyDependency]` from `ModReference`. |
  | `KSPBT_CopyDLLsToPluginFolder` | true |
  | `KSPBT_GenerateVersionFile` | true |
  | `KSPBT_CKANCompatibleVersions` | `1.12 1.11 1.10 1.9 1.8` |

  Most of these defaults become false in the `Unity` configuration, which is meant for building AssetBundles.
- **Mod dependencies** are `ModReference` items with `DLLPath` (relative to the game root), `CKANIdentifier` and an optional `CKANVersion`.
  - During restore, KSPBT writes `ckan update`, `ckan compat add …` and `ckan install --no-recommends …` to `obj/ckancommands.cache`. They run only when `KSPBT_InstallCKANDependencies` is true (`KSPCommon.targets` around lines 148–162).
  - The README example (lines 36–50) is:
    ```xml
    <ModReference Include="0Harmony">
      <DLLPath>GameData/000_Harmony/0Harmony.dll</DLLPath>
      <CKANIdentifier>Harmony2</CKANIdentifier>
    </ModReference>
    ```
    It also has a similar ModuleManager entry.
  - `CKANVersion` is documented in `docs/msbuild/dependencies.md` (around line 46, example value 4.2.3).
  - *Correction:* an earlier draft quoted a README example that had `CKANVersion 2.2.1.0` and `Private False`. That quote was wrong and has been removed. Whether `Private=false` is still needed with KSPBT, given that it handles copying, is **UNVERIFIED**.
- **.version generation:** `<KSPVersionFile Include=".">` (or a path to a base JSON file). Fields: `Destination`, `URL`, `Download`, `KSP_Version` (default 1.12), `KSP_Version_Min` (default 1.8) and `KSP_Version_Max` (default 1.12). KSPCF pins these to 1.12.5, 1.8.0 and 1.12.5.
- **Publicizer (`Krafs.Publicizer`).** This lets a mod reach private KSP members without reflection.
  - KSPCF uses 2.2.1. It publicizes whole assemblies (`Assembly-CSharp`, `Assembly-CSharp-firstpass`, `KSPAssets`, `UnityEngine.IMGUIModule`) plus many individual mscorlib, UnityEngine and 0Harmony members. It needs `DoNotPublicize` exceptions for `BaseField`1.OnValueModified` and `SaveUpgradePipeline…OnSetCfgNodeVersion` (`KSPCommunityFixes.csproj` lines 44 and 100–124).
  - Kopernicus uses 2.3.2 and publicizes individual members, for example `UnityEngine.CoreModule:UnityEngine.Object.m_CachedPtr` (`Kopernicus.csproj` lines 77 and 110–133).
  - Publicizing whole assemblies can break overrides of protected members. Publicize only the members we need.
- **Kopernicus fork of the SDK:** Kopernicus uses `KSP1Retooled.BuildTools` 2.0.4 (MIT; https://github.com/KSP1Retooled/KSPBuildTools). It adds properties such as `KSPBT_StockGameRoot` and `KSPBT_RetooledGameRoot`, and the defines `KSP_RETOOLED` and `UNITY_6_7`. See A3b.

### A3b. KSP Retooled (corrected; earlier marked UNVERIFIED)

- https://github.com/KSP1Retooled/retooled describes KSP Retooled as a **community-made continuation of KSP**. It modernizes the game and improves performance by changing the game's source directly, and it runs on **Unity 6.7**. That repo is its public issue tracker and release host. Installation uses a separate launcher. The page states no license.
- Kopernicus CI builds a second binary against it. It runs `gh release download` to fetch `retooled-refs.zip` from KSP1Retooled/retooled and passes `KSPBT_RetooledGameRoot=/tmp/retooled` (`Kopernicus/.github/workflows/build.yml`).
- Kopernicus CHANGELOG 257, item 4: "Skip the precise floating origin patches on Retooled 1.13.0, which patches them itself." The matching code is the `#if !KSP_RETOOLED` branches in `src/Kopernicus/Injector.cs` lines 229 and 275–280.
- For us, Retooled is an optional second target after v1. It changes the floating-origin and Unity APIs, so keep all Unity-facing code in a thin layer.

### A4. Building in CI without a KSP install

- **KSPLibs** (https://github.com/KSPModdingLibs/KSPLibs/raw/main/KSP-1.12.5.zip).
  - The repo holds only `README.md` and the zip. Last commit 2024-08-04.
  - The README says the zip contains KSP and Unity DLLs "stripped of their method bodies… type and method information only", made with `assembly-publicizer *.dll -f --strip-only` (BepInEx AssemblyPublicizer). They are deliberately **not** publicized.
  - The zip has no password. Kopernicus CI runs `unzip -q -P "" …`.
- The `compile` action describes the zip as one that "should either be stripped so that it only contains public interfaces, or encrypted so that the libraries are not being redistributed unprotected" (`KSPBuildTools/.github/actions/compile/action.yml`).
  - Inputs: `ksp-zip-url` (defaults to the stripped 1.12.5 zip), `ksp-zip-password`, `build-configuration`, `solution-file-path`, `use-nuget-restore`, `working-directory`.
- **Legality:**
  - KSPLibs has no license and no legal statement. Using stripped assemblies is community practice, but whether it is permitted is **UNVERIFIED**. Use the public URL and do not re-host the zip.
  - Never commit real `Assembly-CSharp.dll` or Unity DLLs.
  - The KSPModdingWiki "Decompiling KSP" page says decompiling "is technically against the Take2 EULA" and advises keeping decompiled code private.
- **CKAN in CI:** `setup-ckan` creates a fake instance with `ckan instance fake --set-default KSP $KSP_ROOT 1.12.5 --game KSP --MakingHistory 1.9.1 --BreakingGround 1.7.1` (`.github/actions/setup-ckan/action.yml` line 66). Dependencies such as Harmony2 are then real CKAN installs into it.
- **Reusable pieces:**
  - Actions: `setup-ckan`, `install-dependencies`, `compile`, `assemble-release`, `update-version`, `build-assetbundles` (needs a Unity license secret).
  - Workflows: `build`, `create-release`, `publish-to-spacedock`, `validate`.
  - The 1.0.0 CHANGELOG says reusable workflows "should be pinned to a tag".
- **Example: Kopernicus `.github/workflows/build.yml`.**
  - Runs on `ubuntu-22.04` and uses `KSPModdingLibs/KSPBuildTools/.github/actions/setup-ckan@1.1.1`.
  - Downloads the KSPLibs zip with wget and `retooled-refs.zip` with `gh release download`.
  - Builds with `dotnet restore`, then `dotnet msbuild -m:1 -p:"Configuration=1.9+ Release"`, with `KSPBT_StockGameRoot=/tmp/ksp` and `KSPBT_RetooledGameRoot=/tmp/retooled`. These are properties of the Retooled fork, not of stock KSPBT.
  - Finishes with `assemble-release@1.1.1` and `actions/upload-artifact`.
  - Sets `<RestorePackagesWithLockFile>true</RestorePackagesWithLockFile>`, which makes NuGet caching possible.
- **KSPCF CI** only validates `.version` files, using `actions/checkout@v2` and `DasSkelett/AVC-VersionFileValidator@master`. Neither is pinned, which goes against KSPBT's own advice, so do not copy that part. KSPCF references `0Harmony` through a committed `lib\0Harmony.dll` HintPath (csproj lines 73–74). That is legal because Harmony is MIT.

### A5. Dependencies

- **HarmonyKSP / Harmony 2** (MIT): "Redistribution of the .Net 4.7.2 Harmony V2 modding library for KSP".
  - Installs `GameData/000_Harmony/0Harmony.dll` and `HarmonyInstallChecker.dll`. `Harmony.version` says 2.2.1.0 for KSP 1.8–1.12.99.
  - The README asks modders to point users at this build rather than bundle upstream Harmony. Bundling `000_Harmony` is allowed, "but be sure to always bundle the latest version".
  - CKAN: `Harmony2.frozen` (license MIT; authors Andreas Pardeike and gotmachine; `$kref` github KSPModdingLibs/HarmonyKSP; conflicts with `Harmony1`). Frozen means it is no longer auto-indexed. It still resolves, and KSPCF and Kopernicus still `depends: Harmony2`.
  - Kopernicus patches one class at a time with `harmony.CreateClassProcessor(typeof(Patches.X)).Patch()`, in conditional groups (`src/Kopernicus/Injector.cs` `ApplyHarmonyPatches`).
  - **Harmony on Mono caveats** (from general Harmony knowledge, **UNVERIFIED** for KSP specifically):
    - Methods the JIT inlines cannot be reliably patched. On Mono this usually means small methods.
    - Patching generic methods is limited. All instantiations of a reference-type generic share one body.
    - Harmony 2.2.1 is older than current upstream, so check API availability against the 2.2 docs.
    - Prefer patching few, large, stable methods, and prefer KSP's `GameEvents` over patches where possible.
- **ModuleManager** (CKAN license `CC-BY-SA`; authors ialdabaoth, Sarbian, Blowfish; KSP 1.8–1.12; one `ModuleManager.*.dll` in the GameData root; `NetKAN/ModuleManager.netkan`). A pure plugin does not need it. Use it only if we ship patchable `.cfg` generator tables. Make it a soft dependency at most.
- **KSPBurst** (KSPModdingLibs; Unity Burst for KSP).
  - *Corrected license:* KSPBurst itself is **MIT**. Only the bundled Unity packages (Burst, Collections, Mathematics) fall under the Unity Companion License (`KSPModdingLibs_KSPBurst/LICENSE`).
  - BurstPQS (MIT) uses it and reports roughly 6x faster PQS builds, but BurstPQS depends on Kopernicus. A later, optional speed-up for noise and PQS.

### A6. CKAN metadata (.netkan)

- **Spec** (https://github.com/KSP-CKAN/CKAN/blob/master/Spec.md):
  - Required fields: `spec_version`, `identifier` (ASCII letters, digits and dashes; case-insensitively unique), `name`, `abstract`, `author`, `download`, `license`, `version`.
  - Relationships: `depends`, `conflicts`, `provides`.
  - `install` takes exactly one of `file`, `find` or `find_regexp`, plus `install_to`.
  - Give either `ksp_version` or `ksp_version_min`/`ksp_version_max`; mixing them is an error. There is also `ksp_version_strict`.
- **Real examples:**
  - `Kopernicus.netkan`: `$kref '#/ckan/github/Kopernicus/Kopernicus/version_from_asset/^Kopernicus-(?<version>.+)\.zip$'`, `$vref '#/ckan/ksp-avc/GameData/Kopernicus/Plugins/Kopernicus.version'`, `license LGPL-3.0`, depends KSPTextureLoader ≥1.0.26, ModuleManager ≥2.8.0, ModularFlightIntegrator ≥1.2.4.0, Harmony2.
  - `KSPCommunityFixes.netkan`: `$kref '#/ckan/github/KSPModdingLibs/KSPCommunityFixes'`, `$vref '#/ckan/ksp-avc'`, `license MIT`, depends ModuleManager, Harmony2.
- **Proposed `ProceduralGalaxies.netkan`:**
  ```yaml
  identifier: ProceduralGalaxies
  $kref: '#/ckan/github/<owner>/KSP-ProceduralGalaxies'
  $vref: '#/ckan/ksp-avc'
  license: MIT
  tags: [plugin, planet-pack]
  depends:
    - name: Harmony2
  conflicts:
    - name: Kopernicus   # both own PSystemManager.Instance.systemPrefab at PSystemSpawn
  ```
  - The Kopernicus conflict is a design decision. Kopernicus replaces `systemPrefab` in `[KSPAddon(KSPAddon.Startup.PSystemSpawn,false)] Injector.Awake()` (`src/Kopernicus/Injector.cs` lines 52–196).
  - Principia: whether it is on CKAN at all is **UNVERIFIED**. My NetKAN clone was sparse, so a missing file proves nothing, although Principia is widely believed to be installed manually. Detect Principia at runtime either way, and add a CKAN conflict if an identifier exists.

### A7. KSP-AVC `.version` files

- JSON format, for example `HarmonyKSP/GameData/000_Harmony/Harmony.version`: `NAME`, `URL` (the raw URL of this file), `DOWNLOAD`, `VERSION{MAJOR,MINOR,PATCH,BUILD}`, `KSP_VERSION`, `KSP_VERSION_MIN`, `KSP_VERSION_MAX`.
- `CHANGE_LOG_URL` and `GITHUB` are optional fields seen in the wild (forum snippets). Their exact semantics are **UNVERIFIED**, because I found no formal spec page.
- CKAN's `$vref: '#/ckan/ksp-avc'` reads KSP compatibility from this file.
- `URL` must point at a stable raw URL, for example the file on the default branch. That is how AVC detects updates.
- Validate in CI with `DasSkelett/AVC-VersionFileValidator`, **pinned to a release tag or commit SHA**, not `@master`.

### A8. Unit testing the pure-C# core

- Put the generator in its own assembly with **no** `UnityEngine` or `Assembly-CSharp` references. That covers hashing, PRNG, galaxy, sector, system and body data, the rename/favorite delta layer, and Kepler math. Give it its own `double3` vector struct.
- Multi-target the core as `net48;net8.0`.
  - `net48` is what ships, compiled against KSP Managed through KSPBT. You may need `KSPBT_ReferenceGameAssemblies=false` and `KSPBT_ReferenceUnityAssemblies=false` on the core project.
  - `net8.0` is for xUnit or NUnit runs with `dotnet test`.
  - Never `netstandard2.0` (see A1b).
- **Run the tests under Mono too.** CoreCLR (`net8.0`) and Unity Mono differ in more than the last bit of `Math.Sin`, `Pow` and `Exp`. They can also differ in:
  - culture-sensitive string comparison and formatting;
  - `Dictionary`/`HashSet` enumeration order, which is not a contract on either runtime;
  - the `System.Random` implementation;
  - string hashing, which .NET Core randomizes per process.

  Either install `mono-complete` on the CI runner and run the `net48` test build there, or avoid all of these APIs in generator logic.
- A Microsoft Q&A thread reports .NET 6 `Math.Pow` giving different results on Windows and Ubuntu (https://learn.microsoft.com/en-us/answers/questions/1097724/; not re-fetched during the fact-check). Golden tests should compare **discrete** outputs exactly (counts, IDs, names, quantized integers) and continuous values with a tolerance.
- **Iteration tips** from the KSPModdingWiki ("Creating a New Plugin on Linux in 2026", "Speeding up KSP loading for faster iteration"):
  - Symlink `GameData/<Mod>` into a minimal KSP install.
  - Prune `GameData/Squad` content (KSPedia, Missions and others).
  - Use QuickStart, KSPCF and HotReload.
  - Rider with the Unity plugin is the debugger the wiki mentions.

### A8b. Debugging (brief; UNVERIFIED details)

- Common community practice is to swap KSP's player for a Unity **2019.4.18f1 development-build** player, which lets a managed debugger attach. You copy `UnityPlayer.dll` and `WindowsPlayer.exe` (renamed `KSP_x64.exe`) from a matching Unity install's `WindowsDevelopmentStandaloneSupport` folder, and set `player-connection-debug=1` in `boot.config`. Rider or VS Tools for Unity then attach.
- Mono's `--debugger-agent` options are the other route.
- I found neither procedure in a cloned primary source in this pass, so treat both as **UNVERIFIED**. The KSPModdingWiki is the place to confirm them.

### A9. Assembly loading notes

- `[KSPAssembly]` and `[KSPAssemblyDependency]`, which KSPBT generates, order loading.
- A DLL that appears twice in GameData can hang or break loading (bugs.kerbalspaceprogram.com/issues/28036; forum topic 205209, search snippets, which say the AssemblyLoader problems were fixed in 1.12.3). Use unique DLL names (for example `ProceduralGalaxies.Core.dll`) and never bundle shared DLLs under generic names.
- DLLs inside a `PluginData` folder, or with a different extension, are not auto-loaded (gotmachine gist https://gist.github.com/gotmachine/62d73cccc442532bdeccc0708631314a, search snippet).

### A10. Save persistence and culture (short)

- **Delta layer and generator state:** keep them in a `ScenarioModule` subclass with a `[KSPScenario(ScenarioCreationOptions.AddToAllGames, GameScenes.FLIGHT, GameScenes.TRACKSTATION, GameScenes.SPACECENTER)]` attribute. Kopernicus does exactly this in `src/Kopernicus/RuntimeUtility/DiscoverableObjects.cs` line 43.
  - Persist `galaxySeed`, `generatorVersion`, the current system ID, favorites and renames.
  - The save schema and its upgrade path are covered in `03-persistence.md`.
- **Culture:** write and parse every double and float in ConfigNode or `.sfs` values with `CultureInfo.InvariantCulture`, as Kopernicus does in `RuntimeUtility/MeshHashManager.cs` lines 99 and 129. Otherwise users on comma-decimal locales get corrupt or mis-parsed values. Apply the same rule to seed and coordinate strings shown in the UI or typed by users.

### A11. Publishing to SpaceDock

- The KSPBT reusable workflow `publish-to-spacedock.yml` (`workflow_call`) has these inputs:
  - `spacedock-username`;
  - `mod-id` ("Get this from the end of your mod's spacedock URL");
  - `release-tag`;
  - `game-id` ("should probably be left as-is for KSP 1").

  It has one secret, `spacedock-password` ("Store this as a secret!").
- Combine it with `create-release` and `assemble-release`. The CKAN `$kref` on GitHub releases then indexes each release automatically, once the `.netkan` is merged into NetKAN.

---

## Part B — Prior art survey

### B1. Kopernicus (the incumbent, LGPL-3.0)

- **Mechanism.** The README says it "rewrites a property called `PSystemManager.Instance.systemPrefab`. The game itself then creates *our* planetary system… The mod's function ends here." It contrasts this with Planet Factory, which "modified the live planetary system and had to keep multiple hacks actively running". That is a direct warning about runtime re-skinning.
  - Code: `[KSPAddon(KSPAddon.Startup.PSystemSpawn, false)] public class Injector`. `Awake()` saves `StockSystemPrefab`, replaces `systemPrefab`, and registers `PSystemManager.Instance.OnPSystemReady.Add(PostSpawnFixups)` (`Injector.cs` lines 52–196).
- **Body indexing.**
  - The README says "a planet called Kerbin must exist and must have a reference body id of 1". `flightGlobalsIndex` "does not directly correspond to the reference id, but is related". The reference id is the position in `localBodies` after sorting by `flightGlobalsIndex`.
  - `PostSpawnFixups` renumbers with `body.flightGlobalsIndex = counter++` over `FlightGlobals.Bodies`, so the two values match (`Injector.cs` lines 373–388). Our pool should do the same.
  - `requestedFlightGlobalsIndex` was added in release 252 (`Configuration/Body.cs` lines 191–200).
  - Saves store `orbit.SetValue("REF", body.flightGlobalsIndex)` (`RuntimeUtility.cs` line 318).
- **Interstellar-relevant patches** (`Injector.cs` lines 226–280):
  - `PreciseKSCFloatingOrigin` and `PreciseFlightFloatingOrigin`, inside `#if !KSP_RETOOLED`;
  - `OrbitPhysicsManager_setDominantBody`;
  - `Planetarium_FindRootBody` and `HomeWorld_SolarOrbit`, both conditional (lines 238–240);
  - `RuntimeUtility/StarLightSwitcher.cs`;
  - `KopernicusSolarPanel`, which sets `trackedSunIndex = body.flightGlobalsIndex` (`Components/KopernicusSolarPanel.cs` lines 177 and 490).

  CHANGELOG 251 says reinstated code "helps stability with real large distance systems, like multistar setups".
- **Build:** net4.8, LangVersion 14, KSP1Retooled.BuildTools, Krafs.Publicizer, HarmonyKSP, KSPTextureLoader, ModularFlightIntegrator.

### B2. Galaxies Unbound → Kerbal Star Systems 2 (StarCrusher96)

- **Lineage** (KSS2 README): KSS1 (2015–2019) → Galaxies Unbound (2019–2024) → KSS2 (2025–present, "clean-sheet rebuild"). KSS2 has six hand-crafted systems built on Kopernicus, Scatterer and EVE Volumetrics.
- **Interstellar structure** (forum snippets): the Sun's SOI stays infinite and the other stars orbit it with a fixed SOI. The developer says that past a certain distance the game "will just get unstable and buggy", because KSP 1 was "not made for interstellar gameplay".
- **CKAN:** `GalaxiesUnbound-Core.frozen` (KSP 1.11–1.12; depends ModuleManager and Kopernicus; **CC-BY-NC-ND-4.0**).
- **KSS2:** assets are All Rights Reserved and configs are CC BY-NC-ND 4.0. We can take ideas only.
- The "Kopernicus Interstellar Consortium" thread (topic 177439, snippet) proposed shared star placement and argued that "1e+13m distance is much to short".

### B3. Galactic Neighborhood (Sigma88)

- The Sun becomes a central black hole, and the star systems orbit it (forum snippet).
- Stars sit at `semiMajorAxis` 0.9e14 to 1.05e14 m: Kpol at 1e14, Algok at 0.9e14, K-Stor at 1.05e14 (`Configs/StarSystems/*/AddStar_*.cfg`).
- Last commit 2019-08-16 (v0.4.8, KSP 1.7.3), so it has **stalled**.
- **All Rights Reserved** (`License.txt`). Sigma Dimensions is ARR too.

### B4. Kcalbeloh System (jcyuan06)

- A black-hole system 271.8 Tm (2.718e14 m) from Kerbol. `DistanceFactor` can be 0, 0.1, 1, 10 or 100. At 0, Kerbol orbits Kcalbeloh.
- Wormholes are bodies with mass and SOI. A vessel traverses one by lowering its periapsis below 30 km.
- Under Principia, Kerbol is forced to orbit Kcalbeloh, "since Principia cannot handle interstellar distances", and wormholes are disabled.
- CommNet: the README says it is "200 Tm away… beyond the range of super antennas in most mods" (`README.md` lines 117–118, 166–167, 229–234).
- CKAN `KcalbelohSystem.netkan` (KSP 1.12.5) depends on Kopernicus, Singularity, KSPCommunityFixes, KopernicusExpansion, **EVE and Scatterer**. Existing interstellar packs are tightly coupled to the visual-mod ecosystem.
- **CC-BY-NC-ND-4.0**.

### B5. KopernicusExpansion-Continued wormhole (GPL-3.0): a concrete hand-off

`src/KEX-Wormholes/WormholeComponent.cs` `MakeOrbit(OrbitDriver driver, CelestialBody reference)`, lines 183–229, in order:

1. `FlightGlobals.overrideOrbit = true; FlightGlobals.fetch.Invoke("disableOverride", 2f);`
2. Clear landed state: `Landed=false`, `Splashed=false`, `SetLandedAt("")`, `KillPermanentGroundContact()`, `ResetGroundContact()`.
3. `FlightGlobals.currentMainBody = reference; OrbitPhysicsManager.SetDominantBody(reference);`
4. `GoOnRails()` on every unpacked vessel.
5. Set `inverseRotation = false` on all `PSystemManager.Instance.localBodies`.
6. `driver.orbit.referenceBody = reference; driver.updateFromParameters();`
7. `CollisionEnhancer.bypass = true; FloatingOrigin.SetOffset(driver.vessel.transform.position); OrbitPhysicsManager.CheckReferenceFrame(); OrbitPhysicsManager.HoldVesselUnpack(10);`
8. Fire `GameEvents.onVesselSOIChanged`, but only if `reference != oldBody`. Then `vessel.IgnoreGForces(20)`.

Caveat: it changes only `orbit.referenceBody` and keeps the old orbital elements. It does not build a new `Orbit`. An interstellar jump has to set new elements explicitly. The code is GPL-3, so reimplement it; do not copy.

### B6. Principia (MIT)

- `ResetPlugin()` (`ksp_plugin_adapter/ksp_plugin_adapter.cs` lines 2926–3010) inserts the whole body tree once per session.
- The fatal `Log.Fatal("missing gravity model for " + body.name)` happens only in the branch where a `principia_initial_state` Cartesian config exists.
- Without an initial state, Principia builds from KSP's own orbits, and the gravity model is optional per body. *Correction:* Principia does not require a config for every body.
- Conclusion: it is incompatible with changing the body set or its parameters **within a session**. A "Principia mode" may be feasible if the pool's parameters are fixed per session and a jump forces a scene or game reload so `ResetPlugin` runs again. That is **UNVERIFIED** and a stretch goal.

### B7. Randomized KSP Systems (philotical, 2014, GPL-2.0): the closest conceptual ancestor

- A "Warp Drive" part takes "hyperspace coordinates" (a seed). The stock bodies are then re-randomized in place: gravity, SOI, parent, orbital elements, rotation, atmosphere and names. This is our pool re-skin idea, in 2014.
- Per-system vessels are kept in `saves/<save>/Star Systems/<seed>_persistent.sfs` (`AstroUtils.STAR_SYSTEM_FOLDER_NAME`), and the vessel lists are swapped (`Save Games/PersistenceGenerator.cs` lines 114–117).
- `OrbitRandomizer` (lines 258–356):
  - sets `gravParameter` and `sphereOfInfluence` (capped at `KERBIN_SOI*30`) and calls `referenceBody.orbitingBodies.Add`;
  - assigns `orbitDriver.orbit = new Orbit(...)`, then calls `UpdateOrbit()`;
  - guards against NaN values and limits moon SMA with a Hill-sphere check.
- The hand-off rebuilds `FlightGlobals.Vessels` and `Planetarium.Orbits`, then calls `FlightGlobals.ForceSetActiveVessel`.
- **Seeding bug:** `new System.Random(seedstring.GetHashCode())` (`Randomizers/WarpRNG.cs` line 22). Microsoft says string hash codes can differ across .NET implementations, versions and platforms and should never be persisted (https://learn.microsoft.com/en-us/dotnet/api/system.string.gethashcode; I did not re-fetch this, but it is well-known documented behaviour).
- Last commit 2014-12-05. Its "Future Additions" list (custom names, procedural terrain, starmap, contracts) is our feature list. Why it stopped (it mutated the live system without re-skinning PQS or visuals, and KSP kept updating) is my inference, **UNVERIFIED**.

### B8. Infinite Discoveries (Sushutt, 2023–2024)

- An external Python generator that writes a mod folder of Kopernicus, EVE and Scatterer configs plus textures, using Pillow, Wand, `noise` and scipy. You then restart KSP.
- Galaxy mode adds a central black hole (`Infinite_GalaxyMode/KagittariusA.cfg`: `radius = 10000`, `mass = 7.52e28`).
- **Seeding:** the seeded `random.Random().seed(seed)` call is at `GenerateSystems.py` line 116, and `gloablSeed = 42` is at line 216. **A second determinism bug:** inclination and eccentricity use the unseeded global `random` module (`StarSystemGenerator.py` lines 30–31).
- Planet SMA is `randint(4.5e9, 5.5e9)`, times the planet index, times a star-mass ratio (`StarSystemGenerator.py` line 29).
- **License:** the repo says GPL-3.0, while SpaceDock says MIT (snippet). Treat it as GPL-3.
- Reported issues (forum snippets): Scatterer breaks when bodies are re-parented, and replacing the stock Sun clashes with other packs.

### B9. To Boldly Go (kjoenth, 2016–2020, GPL-2.0)

- An external program (`GalaxyGen.bas`/`.exe`) writes one Kopernicus `galaxy.cfg` with 1370 "Body" lines. Stars sit at `semiMajorAxis = 12243597738400000` (1.2e16 m) and at 4e15–7.5e15 m (`GalaxyGen.bas` lines 368 and 373).
- The last GitHub commit is 2017-03-29. The forum shows 0.4.1 for KSP 1.9, and SpaceDock still shows 1.3.1. It looks abandoned, but there is no explicit "dead" post.

### B10. Other historic attempts

- **Planet Factory / PlanetFactory CE** (Kragrathea, 2013–2014): modified the live system. This is the "hacky" model the Kopernicus README criticizes. Users reported science resets and asteroid orbit problems (snippets).
- **StarSystems** (OvenProofMars, then Medsouz, 2014; topics 78514 and 89587): turned the Sun into a black hole with a new Kerbol orbiting it. It later conflicted with Kopernicus and MM. Whether the early version was Kopernicus-free is **UNVERIFIED**.
- **Kerbal Galaxy / Kerbal Galaxy Revamped:** Kopernicus packs. `KerbalGalaxyRevamped.frozen` is CC-BY-NC-SA-4.0.
- **KSP Interstellar Extended:** a propulsion and physics parts mod, not a galaxy generator. CKAN license "unknown", frozen. Relevant only as a possible warp-drive provider.
- **Space Engine and Elite Dangerous Stellar Forge:** idea sources only (seeded hierarchical sectors, IMF-driven populations). I fetched no primary sources, so any specifics are **UNVERIFIED**.

### B11. Why prior attempts stalled: the common pattern

1. **Materialize everything.** TBG, Infinite Discoveries, GN and GU put all stars into one KSP system at 1e14–1e16 m. Their authors describe instability, and load cost grows with the number of bodies.
2. **Live mutation without a full re-skin.** Planet Factory and Randomized Systems changed live bodies but left PQS, scaled-space and visual state alone.
3. **Ecosystem coupling.** Kopernicus, Scatterer and EVE dependencies break when those mods change. Scatterer breaks on re-parented bodies. Kcalbeloh depends on six or more mods.
4. **Single maintainer, no CI, no tests, and non-deterministic seeding.** Randomized Systems seeded from `GetHashCode`, and Infinite Discoveries mixed in its unseeded global RNG.

---

## Part C — Licenses and what they mean for a standalone mod

| Project | License | Source checked | Can we copy code? |
|---|---|---|---|
| KSPBuildTools | MIT | `LICENSE.md` | Yes, with attribution |
| KSPCommunityFixes | MIT | README; netkan | Yes, with attribution |
| HarmonyKSP / Harmony 2 | MIT | `LICENSE`; `Harmony2.frozen` | Yes. We can bundle `000_Harmony`. |
| KSPBurst | MIT (bundled Unity packages: Unity Companion License) | `LICENSE` | Yes. Unity parts are under UCL terms. |
| Kopernicus | LGPL-3.0 | `LICENSE`; netkan | Copied code stays LGPL. Linking is allowed. |
| KittopiaTech | MIT | `LICENSE` | Yes |
| Principia | MIT | `LICENSE.txt` | Yes (C++ with C# glue) |
| BurstPQS | MIT | `LICENSE` | Yes |
| PhysicsRangeExtender | Public domain (Unlicense text) | `LICENSE` | Yes |
| KopernicusExpansion-Continued | GPL-3.0 | `License.txt` | Copying makes the whole mod GPL-3 |
| Scatterer | GPL-3.0 | `license.md` | Same |
| HyperEdit | GPL-3.0 | `LICENSE.txt` | Same |
| Randomized KSP Systems | GPL-2.0 | `LICENSE` | Same (GPL-2) |
| To Boldly Go | GPL-2.0 | `LICENSE.txt` | Same |
| Infinite Discoveries | GPL-3.0 (repo) / "MIT" (SpaceDock) | `LICENSE` | Treat as GPL-3 |
| ModuleManager | CC-BY-SA | netkan | Depend on it; do not copy |
| Sigma Dimensions, Galactic Neighborhood | All Rights Reserved | `License.txt` | **No** |
| Galaxies Unbound, KSS2 configs, Kcalbeloh | CC-BY-NC-ND-4.0 (KSS2 assets ARR) | netkans, README | **No** |
| KerbalGalaxyRevamped | CC-BY-NC-SA-4.0 | frozen | No for an MIT mod |
| KSP Retooled | No license stated | GitHub page | Treat as proprietary |
| KSPLibs stripped DLLs | No license stated | README | CI use through the public URL only |
| KSP / Unity DLLs | Proprietary (Take-Two EULA) | KSPModdingWiki | Never commit or redistribute |

What this means for us:

- Ideas, algorithms and API call sequences are not copyrightable. Reading GPL code to learn *which* KSP APIs to call, and in what order, is fine. Write our own implementation.
- **Recommendation: MIT with clean-room code.** Switch to LGPL-3.0 only if we decide to adapt Kopernicus code, for example its floating-origin patches or `StarLightSwitcher`.
- Do not copy GPL code. Do not ship or modify ARR, ND or NC assets.

---

## Quirks and gotchas

1. **Stable indices.** Kerbin must be reference id 1. Saves store `REF = flightGlobalsIndex`. In the pool, index 0 is the root star and index 1 is Kerbin. Never reorder after the one-time fix-up.
2. **Live re-skin is the path Kopernicus rejected.** Per jump we must redo:
   - PQS, the scaled-space mesh and material, and the atmosphere;
   - `gravParameter`, `sphereOfInfluence` and `orbitingBodies`;
   - `Planetarium.Orbits`;
   - star-light and solar-panel tracking;
   - CommNet bodies.
3. **Never put neighbouring stars in the KSP body graph.** Interstellar distances inside one system are unstable. GU says so, and Kopernicus needed precise floating-origin patches for exactly this. Draw other stars as impostors.
4. **Hand-off physics state** (KEC sequence, B5): `overrideOrbit`, `SetDominantBody`, putting vessels on rails, `inverseRotation=false`, `FloatingOrigin.SetOffset`, `CheckReferenceFrame`, `HoldVesselUnpack`, `CollisionEnhancer.bypass`, `IgnoreGForces`, `onVesselSOIChanged`. Also set new orbital elements explicitly.
5. **Seed hashing.** Never use `string.GetHashCode()`, `System.Random` or `UnityEngine.Random`. Use explicit SplitMix64, xxHash or FNV-1a over UTF-8 bytes, with PCG or xoshiro.
6. **Float determinism.** Let integer hash decisions drive structure. Quantize continuous values before they feed later choices. Golden-test on both CoreCLR and Mono.
7. **BCL gaps (verified):** no `netstandard`, `System.Numerics`, `System.IO.Compression`, `System.Memory` or `IsExternalInit`. Use `Ionic.Zip` for compression. `Task.Run` works.
8. **Linux Managed path:** pass `KSPBT_ManagedPath` explicitly when building against KSPLibs on Linux.
9. **Duplicate DLLs** can hang loading. Use unique names.
10. **Publicizing all of Assembly-CSharp** breaks protected overrides. Publicize only the members we need.
11. **Culture:** use `InvariantCulture` for all numeric save and ConfigNode I/O.
12. **Principia and Scatterer:** Principia fixes the body tree per session. Scatterer breaks on re-parenting. Use conflicts, runtime detection, or per-jump re-init.
13. **CommNet:** at about 200 Tm even most modded super antennas fall short (Kcalbeloh). Inter-system communication needs a design decision.
14. **CKAN `Harmony2` is frozen.** It still resolves. Watch for an identifier change.

## Recommendations

1. **Layout**
   ```
   KSP-ProceduralGalaxies.sln
   src/ProceduralGalaxies.Core/          net48;net8.0, no Unity refs (hash, PRNG, generator, data model, delta layer, Kepler math, IsExternalInit polyfill if needed)
   src/ProceduralGalaxies/               net48, KSPBuildTools 1.1.1, Krafs.Publicizer (targeted members), ModReference 0Harmony/Harmony2
   tests/ProceduralGalaxies.Core.Tests/  net8.0 + net48 (run under mono on CI), xUnit, golden-seed tests on discrete outputs
   GameData/ProceduralGalaxies/{Plugins,PluginData,Localization}/
   ```
   `.gitignore`: `*.csproj.user` (it holds `KSPBT_GameRoot`), `GameData/**/*.dll`, `*.pdb` and the generated `*.version`.
2. **csproj settings:** `net48`, `LangVersion 12`, `PlatformTarget x64`, `RestorePackagesWithLockFile true`, `KSPBT_ModRoot` set to the repo's GameData folder, `KSPBT_ModPluginFolder=Plugins`, a `KSPVersionFile` with min, max and target 1.12.5.
3. **CI (ubuntu)**, with every action pinned to a tag or SHA:
   1. checkout;
   2. `setup-dotnet` 8.x;
   3. `dotnet test` (net8.0);
   4. `mono` test run (net48);
   5. `setup-ckan@1.1.1`;
   6. `compile@1.1.1`, which handles the Managed path;
   7. `assemble-release@1.1.1`;
   8. `upload-artifact`;
   9. `AVC-VersionFileValidator` pinned to a tag or SHA.

   For releases, add `create-release` and `publish-to-spacedock` with the `spacedock-password` secret.
4. **Dependencies:** Harmony2 is a hard dependency. ModuleManager is optional. Do not depend on Kopernicus. Add a CKAN `conflicts: Kopernicus` and detect Kopernicus and Principia at runtime, with a clear message.
5. **License:** MIT with clean-room code. Credit inspirations in the README.
6. **Learn from, but do not copy:**
   - the Kopernicus `Injector` pattern (build the placeholder pool once in `systemPrefab` at PSystemSpawn, then renumber `flightGlobalsIndex`);
   - the KEC `MakeOrbit` sequence;
   - Randomized Systems' per-system vessel persistence.
7. **Determinism contract** in v0.1: specify the hash, PRNG, quantization rules and generator version, store `generatorVersion` in the ScenarioModule, and lock it all with golden tests.
8. **Later:** KSPBurst for PQS and noise, and KSP Retooled as a second build target.

## Open questions

1. Can a PSystemSpawn-time pool co-exist with Kopernicus (an optional "Kopernicus-hosted" mode), or is a hard conflict permanent?
2. Do Scatterer and EVE accept runtime changes to radius, atmosphere and parent, or do we need per-jump re-init hooks?
3. CommNet across systems: should vessels in other systems be on a separate network, or unreachable?
4. Principia: could a mode with fixed parameters per session, re-initialized on each jump, work? See B6.
5. What is the legal status of KSPLibs stripped DLLs? Use the public URL only.
6. Do default interface methods and other runtime-dependent C# features work on KSP's Mono? Harmony 2.2.1 patching limits on this Mono are also unconfirmed. Both can be checked in a local install.
7. The forum primary posts (GU distances, TBG post-mortem, StarSystems internals) returned 403. A manual browser read would confirm the snippet-based claims.
8. Is the CKAN `Harmony2` identifier staying frozen?

## Key sources

- KSPBuildTools: https://github.com/KSPModdingLibs/KSPBuildTools (README, CHANGELOG, LICENSE.md, `KSPCommon.props`, `KSPCommon.targets`, `docs/msbuild/{ksp-install,configuration,dependencies}.md`, `.github/actions/{setup-ckan,compile}/action.yml`, `.github/workflows/publish-to-spacedock.yml`); https://kspbuildtools.readthedocs.io; https://www.nuget.org/packages/KSPBuildTools
- KSPLibs: https://github.com/KSPModdingLibs/KSPLibs (README, KSP-1.12.5.zip listing)
- KSP Retooled: https://github.com/KSP1Retooled/retooled; https://github.com/KSP1Retooled/KSPBuildTools; https://www.nuget.org/packages/KSP1Retooled.BuildTools
- KSPCommunityFixes: `KSPCommunityFixes.csproj`, `.github/workflows/AVC-VersionFileValidator.yml`, `Performance/FastLoader.cs`
- HarmonyKSP: https://github.com/KSPModdingLibs/HarmonyKSP (`ReadMe.md`, `GameData/000_Harmony/Harmony.version`)
- KSPBurst: https://github.com/KSPModdingLibs/KSPBurst (`LICENSE`)
- Kopernicus: https://github.com/Kopernicus/Kopernicus (`README.md`, `CHANGELOG.md`, `src/Kopernicus/Injector.cs`, `Configuration/Body.cs`, `RuntimeUtility/{RuntimeUtility,StarLightSwitcher,DiscoverableObjects,MeshHashManager}.cs`, `Components/KopernicusSolarPanel.cs`, `.github/workflows/build.yml`, `Kopernicus.csproj`)
- Principia: `ksp_plugin_adapter/ksp_plugin_adapter.cs` (`ResetPlugin`, lines 2926–3010), `ksp_plugin_adapter.csproj`
- KopernicusExpansion-Continued: https://github.com/StollD/KopernicusExpansion-Continued `src/KEX-Wormholes/WormholeComponent.cs`, `License.txt`
- Randomized KSP Systems: https://github.com/philotical/Randomized-KSP-Systems
- Infinite Discoveries: https://github.com/Sushutt/Infinite-Discoveries; https://spacedock.info/mod/3318
- To Boldly Go: https://github.com/kjoenth/To-Boldly-Go; forum topics 151998 and 174918
- Galactic Neighborhood: https://github.com/Sigma88/Galactic-Neighborhood
- Kcalbeloh: https://github.com/jcyuan06/Kcalbeloh-System
- KSS2 / GU: https://github.com/StarCrusher96/Kerbal-Star-Systems-2; GU forum topic 198895
- CKAN: https://github.com/KSP-CKAN/CKAN/blob/master/Spec.md; NetKAN `Kopernicus.netkan`, `KSPCommunityFixes.netkan`, `ModuleManager.netkan`, `Harmony2.frozen`, `GalaxiesUnbound-Core.frozen`, `KcalbelohSystem.netkan`, `KerbalGalaxyRevamped.frozen`, `KSPInterstellarExtended.frozen`
- KSPModdingWiki: https://github.com/KSPModdingLibs/KSPModdingWiki/wiki
- Microsoft: https://learn.microsoft.com/en-us/dotnet/api/system.string.gethashcode; https://learn.microsoft.com/en-us/answers/questions/1097724/
- KSP 1.12: https://wiki.kerbalspaceprogram.com/wiki/1.12; https://wiki.kerbalspaceprogram.com/wiki/1.12.2; https://forum.kerbalspaceprogram.com/topic/203394-modders-notes-1120
- Loader issues: https://bugs.kerbalspaceprogram.com/issues/28036; forum topic 205209; https://gist.github.com/gotmachine/62d73cccc442532bdeccc0708631314a

Local clones: `/tmp/claude-0/research-clones/` (KSPBuildTools, KSPCommunityFixes, HarmonyKSP, Kopernicus, Principia, KEC, KSPModdingLibs_KSPBurst, ksplibs-git, philotical_Randomized-KSP-Systems, Sushutt_Infinite-Discoveries, TBG, GN, Kcalbeloh, StarCrusher96_Kerbal-Star-Systems-2, NetKAN).
