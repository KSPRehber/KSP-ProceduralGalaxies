# Sources

This is a deduplicated list of every source cited in reports 01–10 and in the completeness critique (marked **[C]**). Sources are grouped by topic. The numbers in brackets are the reports that cite each source; the exact file and line references stay in those reports.

Notes on access during research (2026-11):
- `kerbalspaceprogram.com/ksp/api` returned HTTP 404.
- forum.kerbalspaceprogram.com returned 403, so forum citations are search-result snippets unless a report says otherwise.
- wiki.kerbalspaceprogram.com was behind a bot wall.
- The local clones are under `/tmp/claude-0/research-clones/` and are not part of this repo.

---

## 1. KSP API reference

**The KSP 1.12.4 Doxygen mirror** (the API reference we use; see decision C7 in `00-SUMMARY.md`)
- Index: https://kspmoddinglibs.github.io/KSPDocsSite/ [02, 09, 10, C]
- Class pages, all of the form `https://kspmoddinglibs.github.io/KSPDocsSite/<page>.html`:
  - `class_celestial_body` [09, 10]
  - `class_celestial_body_science_params` [10]
  - `class_comm_net_1_1_comm_net_body` [09]
  - `class_comm_net_1_1_comm_net_network` [09]
  - `class_flight_driver` [C]
  - `class_flight_globals` [02, 09]
  - `class_flight_integrator` [C]
  - `class_floating_origin` [02, 09, 10]
  - `class_game_events` [09, C]
  - `class_krakensbane` [02, 09, 10]
  - `class_orbit` [02, 09]
  - `class_orbit_driver` [09]
  - `class_orbit_physics_manager` [09]
  - `class_orbit_renderer_base` [09]
  - `class_orbit_snapshot` [09]
  - `class_p_system_manager` [09]
  - `class_p_system_setup` [09]
  - `class_planetarium` [09]
  - `class_planetarium_camera` [09]
  - `class_proto_vessel` [09]
  - `class_scaled_space` [02, 09]
  - `class_science_util` [C]
  - `class_sun` [09, C]
  - `class_time_warp` [09, 10]
  - `class_vessel` [02, 09]
  - `class_vessel_ranges` [02, 09]
- Text copies: `/tmp/claude-0/research-clones/web/*.txt` and `/tmp/claude-0/research-clones/critic/`.

**Official KSP API pages** (these returned 404; cited for the URL only)
- https://kerbalspaceprogram.com/ksp/api/class_module_deployable_solar_panel.html [06]
- https://kerbalspaceprogram.com/ksp/api/class_proto_vessel.html [03]
- https://kerbalspaceprogram.com/ksp/api/class_science_subject.html [03]
- https://kerbalspaceprogram.com/ksp/api/namespace_comm_net.html [03]
- https://www.kerbalspaceprogram.com/ksp/api/class_flight_globals.html [03]
- https://www.kerbalspaceprogram.com/ksp/api/class_krakensbane.html [10]
- https://www.kerbalspaceprogram.com/ksp/api/class_celestial_body_science_params.html [10]

**Legacy (0.2x era; descriptions only, not evidence of 1.12 behaviour)**
- Anatid XML API docs: https://raw.githubusercontent.com/Anatid/XML-Documentation-for-the-KSP-API/master/Assembly-CSharp.xml [02, 03, 07]. Local copy: `research-clones/anatid`.

## 2. KSP official posts, wiki and bug tracker

- Dev diary "Developer Insights #10: Collisions": https://kerbalspaceprogram.com/news/dev-diaries-developer-insights-10-collisions [02, 10]. Search snippet only; the page returned 404.
- Dev diary "Developer Insights #12: Planet Tech": https://www.kerbalspaceprogram.com:443/news/dev-diaries-developer-insights-12-planet-tech [10]
- KSP wiki pages:
  - 1.12: https://wiki.kerbalspaceprogram.com/wiki/1.12 [05, 08]
  - 1.12.2: https://wiki.kerbalspaceprogram.com/wiki/1.12.2 [08]
  - Experience: https://wiki.kerbalspaceprogram.com/wiki/Experience [03]
  - XP: https://wiki.kerbalspaceprogram.com/wiki/XP [03]
  - Kerbol: https://wiki.kerbalspaceprogram.com/wiki/Kerbol/da [06]
  - Kraken: https://wiki.kerbalspaceprogram.com/wiki/Kraken [02]
  - Time Warp: https://wiki.kerbalspaceprogram.com/wiki/Time_Warp [02]
- KSP bug tracker:
  - https://bugs.kerbalspaceprogram.com/issues/28036 [08]
  - #19341 (on-rails atmospheric deletion): https://bugs.kerbalspaceprogram.com/issues/19341 [C]
  - #2032 (on-rails atmospheric deletion): https://bugs.kerbalspaceprogram.com/issues/2032 [C]

## 3. KSP forum threads (mostly search snippets)

- Kopernicus Interstellar Consortium (topic 177439): https://forum.kerbalspaceprogram.com/topic/177439-kopernicus-interstellar-consortium [02, 08, 09]
- Distance between star systems: https://forum.kerbalspaceprogram.com/topic/204716-distance-between-star-systems [09]
- Galaxies Unbound thread: https://forum.kerbalspaceprogram.com/topic/198895-111x-1123-galaxies-unbound-a-stellar-odyssey-131143-27june-2023/ [02, 04, 09] and its page 61 [04]
- Kopernicus threads:
  - Early development: https://forum.kerbalspaceprogram.com/topic/79536-early-development-024-kopernicus-planetary-system-modifier/page/27 [09]
  - Stable branch: https://forum.kerbalspaceprogram.com/topic/200143-112x-kopernicus-stable-branch-last-updated-march-18th-2025/page/24 [09]
  - "Please fork me" (Kopernicus / KittopiaTech): https://forum.kerbalspaceprogram.com/topic/181547-181-1-please-fork-me-kopernicus-kittopiatech/page/88 [06]
- Saves nuked after a Kopernicus test: https://forum.kerbalspaceprogram.com/topic/131795-saves-completely-nuked-after-kopernicus-test [03]
- Kopernicus deleting planet mods breaks the save: https://forum.kerbalspaceprogram.com/topic/159392-kopernicus-deleting-planet-mods-breaking-the-save [03]
- CommNet notes for modders: https://forum.kerbalspaceprogram.com/topic/156251-commnet-notes-for-modders [03]
- Modders' notes 1.12.0: https://forum.kerbalspaceprogram.com/topic/203394-modders-notes-1120 [08]
- "Help a fellow plugin developer" thread: https://forum.kerbalspaceprogram.com/topic/7542-the-official-unoffical-quothelp-a-fellow-plugin-developerquot-thread/page/52 [03]
- Adjusting camera clipping planes: https://forum.kerbalspaceprogram.com/topic/144718-adjusting-clipping-plane-for-cameras [04]
- Scatterer (multi-sun support): https://forum.kerbalspaceprogram.com/topic/103963-wip19x-112x-scatterer-atmospheric-scattering-00838-14082022-scattering-improvements-in-game-atmo-generation-and-multi-sun-support/page/337 [04]
- Singularity: https://forum.kerbalspaceprogram.com/topic/193709-wip18x-112x-singularity-black-hole-shaders [06]
- Principia: https://forum.kerbalspaceprogram.com/topic/162200-wip181-191-1101-1110%E2%80%932-1122%E2%80%935-principia%E2%80%94releases-every-new-moon%E2%80%94n-body-and-extended-body-gravitation [10]
- HeapPadder: https://forum.kerbalspaceprogram.com/topic/186521-19x-112x-heappadder-pads-the-heap-to-minimize-the-garbage-collection [05]

## 4. Kopernicus ecosystem (body creation, multi-star, runtime fixes)

**Kopernicus** — https://github.com/Kopernicus/Kopernicus [01–10]. LGPL-3. Commit 99c7af2, Nov 2026. Clones: `Kopernicus`, `Kopernicus_Kopernicus`, `kop`.

Key files:
- Injection and indices:
  - `src/Kopernicus/Injector.cs`
  - `Configuration/Loader.cs`
  - `Configuration/Body.cs`
- Runtime utilities:
  - `RuntimeUtility/RuntimeUtility.cs`
  - `RuntimeUtility/StarLightSwitcher.cs`
  - `RuntimeUtility/PreciseFloatingOrigin.cs`
  - `RuntimeUtility/RnDFixer.cs`
  - `RuntimeUtility/DiscoverableObjects.cs`
  - `SinkingBugFix.cs`
- Components:
  - `Components/KopernicusStar.cs`
  - `Components/LightShifter.cs`
  - `Components/KopernicusSolarPanel.cs`
  - `Components/NameChanger.cs`
  - `Components/UBI.cs`
- Patches:
  - `Patches/OrbitPhysicsManager_setDominantBody.cs`
  - `Patches/CelestialBody_CBUpdate.cs`
  - `Patches/CelestialBody_Start.cs`
  - `Patches/BodyHierarchy.cs`
  - `Patches/MoonHomeWorld.cs`
  - `Patches/SiteNode_SetupWaypoint.cs`
  - `Patches/SentinelUtilities_FindInnerAndOuterBodies.cs`
- Configuration loaders:
  - `Configuration/OrbitLoader.cs`
  - `Configuration/PQSLoader.cs`
  - `Configuration/PropertiesLoader.cs`
  - `Configuration/BiomeMapPreloader.cs`
- Other:
  - `Utility.cs` (scaled-mesh generation)
  - `Templates.cs`
  - `build/KSP19PLUS/GameData/Kopernicus/Config/SolarPanels.cfg`

Issues:
- #459 (sinking at real scale): https://github.com/Kopernicus/Kopernicus/issues/459 [02]
- #813 (black small bodies; fixed by PR #923): https://github.com/Kopernicus/Kopernicus/issues/813 [02, C]
- #480 [02]
- #627 [02]
- #634 [02]

Kopernicus wiki:
- https://kopernicus-wiki.pages.dev/Syntax/Body [07]
- https://kopernicus.github.io/wiki/content/Body.html [03]
- https://kopernicuswiki.github.io/main/Properties.html [10]

**Other projects**
- **KittopiaTech** (MIT): https://github.com/Kopernicus/KittopiaTech [01, 07, 09, C]. Files: `src/Model/ApplyHooks.cs`, `src/Model/Bodies.cs`, `UI/AssetPicker.cs`, `docs/user-guide.md`.
- **KopernicusExpansion-Continued** (GPL-3; wormhole hand-off): https://github.com/StollD/KopernicusExpansion-Continued [08, 09]. File: `src/KEX-Wormholes/WormholeComponent.cs`.
- **ModularFlightIntegrator** v1.3.0.0: github.com/sarbian/ModularFlightIntegrator [06]. Clone `mfi/`.
- **BurstPQS** (MIT; depends on Kopernicus) [05]. Clone `Phantomical_BurstPQS`, plus `burstpqs-wiki`.
- **KSPTextureLoader** [05]. Clone `Phantomical_KSPTextureLoader`, plus `ktl-wiki`.

## 5. Community fixes, libraries and toolchain

**KSPCommunityFixes** (MIT): https://github.com/KSPModdingLibs/KSPCommunityFixes [01, 02, 03, 05, 07, 09]
- Patches cited:
  - Bug fixes: PatchedConicEncounterFlickering, TimeWarpBodyCollision, TimeWarpOrbitShift, RestoreMaxPhysicsDT, FlightSceneLoadKraken, PackedPartsRotation, FixGetUnivseralTime, RespawnDeadKerbals.
  - Performance: FloatingOriginPerf, FlightIntegratorPerf, SceneLoadSpeedBoost, FewerSaves, PQSUpdateNoMemoryAlloc, PQSCoroutineLeak, PQSOnlyStartOnce, MemoryLeaks, FastLoader.
- Issues:
  - #166: https://github.com/KSPModdingLibs/KSPCommunityFixes/issues/166 [02]
  - #320: https://github.com/KSPModdingLibs/KSPCommunityFixes/issues/320 [02]

**HarmonyKSP** (MIT): https://github.com/KSPModdingLibs/HarmonyKSP [08]

**KSPBuildTools** (MIT)
- Repo: https://github.com/KSPModdingLibs/KSPBuildTools [04, 08]
- Docs: https://kspbuildtools.readthedocs.io [08]
- NuGet: https://www.nuget.org/packages/KSPBuildTools [08]

**KSP1Retooled**
- KSPBuildTools fork: https://github.com/KSP1Retooled/KSPBuildTools [08]
- NuGet: https://www.nuget.org/packages/KSP1Retooled.BuildTools [08]
- KSP Retooled: https://github.com/KSP1Retooled/retooled [05, 08]

**KSPLibs** (stripped reference DLLs)
- Repo: https://github.com/KSPModdingLibs/KSPLibs [08]
- 1.12.5 zip: https://github.com/KSPModdingLibs/KSPLibs/raw/main/KSP-1.12.5.zip [08]

**KSPBurst** (MIT): https://github.com/KSPModdingLibs/KSPBurst [05, 08]. Clone `KSPModdingLibs_KSPBurst`, plus `kspburst-wiki`.

**Other**
- KSPModdingWiki: https://github.com/KSPModdingLibs/KSPModdingWiki/wiki [08]
- CKAN spec: https://github.com/KSP-CKAN/CKAN/blob/master/Spec.md [08]. NetKAN clone `NetKAN`.
- Gists:
  - gotmachine: https://gist.github.com/gotmachine/62d73cccc442532bdeccc0708631314a [08]
  - HappyFaceIndustries: https://gist.github.com/HappyFaceIndustries/d997e268d38bd638881e4033606216f9 [04]
- SpaceDock mod 3318: https://spacedock.info/mod/3318 [08]
- Microsoft Q&A: https://learn.microsoft.com/en-us/answers/questions/1097724/ [08]

## 6. Physics, travel and vessel-manipulation mods

- **Principia** (MIT-style): https://github.com/mockingbirdnest/Principia [01, 02, 03, 04, 07, 08, 09, 10]. Files: `ksp_plugin_adapter/ksp_plugin_adapter.cs`, `localization_extensions.cs`, `numerics/elementary_functions*.hpp`.
- **HyperEdit** (GPL-3): https://github.com/Ezriilc/HyperEdit [02, 03, 09]. Files: `Source/Model/OrbitEditor.cs`, `Core.cs`, `PlanetEditor.cs`, `Lander.cs`, `MiscEditor.cs`.
- **PhysicsRangeExtender** (Unlicense): https://github.com/jrodrigv/PhysicsRangeExtender [02, 08]. Files: `PhysicsRangeExtender.cs`, `TerrainExtender.cs`.
- **TimeControl**: https://github.com/linuxgurugamer/TimeControl [02, 07, 09]. File: `RailsWarpController.cs`.
- **KSP Interstellar Extended** (custom licence): https://github.com/sswelm/KSP-Interstellar-Extended [08, 09]. File: `FNPlugin/Propulsion/AlcubierreDrive.cs`.
- **MechJeb2** (GPL-3; MechJebLib TwoBody is permissively licensed): https://github.com/MuMech/MechJeb2 [02, 06, 07]. Files: `MechJebLib/TwoBody/Shepperd.cs`, `Farnocchia.cs`, `OrbitExtensions.cs`, `KodeKit/VirtualList.cs`.
- **Sigma Dimensions** (ARR; stock value templates): https://github.com/Sigma88/Sigma-Dimensions [01, 02, 10]

## 7. Persistence, science, contracts and CommNet mods

- **Kerbalism**: https://github.com/Kerbalism/Kerbalism [03, 06, 07, 09, C]. Files: `Science/ScienceDB.cs`, `Science/Situation.cs`, `SubjectData.cs`, `Database/VesselData.cs`, `Modules/SolarPanelFixer.cs`, `Utility/GotoVessel.cs`.
- **ContractConfigurator**: https://github.com/jrossignol/ContractConfigurator [03, 06, 07]
- **CommNetConstellation** (GPL-3): https://github.com/KSP-TaxiService/CommNetConstellation [01, 03, 07]
- **RealAntennas**: https://github.com/KSP-RO/RealAntennas [06, 07, 09]
- **SCANsat**: https://github.com/S-C-A-N/SCANsat [03, 06, 07, 09, C]. Files: `SCANsat/SCANquickload.cs`, `SCAN_PartModules/SCANexperiment.cs`.
- **ResearchBodies**: https://github.com/JPLRepo/ResearchBodies [01, 07]
- **Strategia** [03]. Clone `Strategia`.
- **KML** (KSP 1.0.5 and 1.7.3 test saves): https://github.com/my-th-os/KML [03]

## 8. Rendering, visual and UI mods

- **Scatterer** (GPL-3): https://github.com/LGhassen/Scatterer [02, 04, 05, 06]
- **Singularity**:
  - Repo: https://github.com/LGhassen/Singularity [06]
  - SpaceDock: https://spacedock.info/mod/2420/Singularity [06]
- **EnvironmentalVisualEnhancements (EVE)** [04, 06]. Clones `LGhassen_EVE`, `WazWaz_EnvironmentalVisualEnhancements`. Licence UNVERIFIED.
- **Parallax-Continued** [04, 05, 06]. Clone `Gameslinx_Parallax-Continued`. Licence UNVERIFIED.
- **DistantObject**:
  - MOARdV: https://github.com/MOARdV/DistantObject [06, 07]
  - TheDarkBadger fork (CC BY 4.0) [04]. Clone `TheDarkBadger_DistantObject`.
- **TUFX** (GPL-3): https://github.com/shadowmage45/TUFX/blob/master/forumPost.md [04, 06]. Clone `shadowmage45_TUFX`.
- **TextureReplacer** (plugin MIT) [04]. Clone `ducakar_TextureReplacer`.
- **CinematicShaders** (repo returned 404):
  - https://github.com/DGerry83/CinematicShaders [04]
  - https://spacedock.info/mod/4166/CinematicShaders%20 [04]
- **KSPTrajectories** (GPL-3): https://github.com/neuoy/KSPTrajectories [06, 07, 09]
- **ClickThroughBlocker** (LGPL-3): https://github.com/linuxgurugamer/ClickThroughBlocker [07]
- **ToolbarControl** (LGPL-3): https://github.com/linuxgurugamer/ToolbarControl [07]
- **Tarsier Space Technology**: https://github.com/tobyb121/TarsierSpaceTechnology [07]
- **HeapPadder** [05]. Clone `HeapPadder`.

## 9. Prior art: galaxy and multi-system packs

- **Kcalbeloh System** (CC-BY-NC-ND-4.0): https://github.com/jcyuan06/Kcalbeloh-System [06, 08, 09, C]. Files: `README.md`, `GameData/KcalbelohSystem/Configs/Kcalbeloh.cfg`.
- **Randomized KSP Systems** (GPL-2): https://github.com/philotical/Randomized-KSP-Systems [08, 09]
- **Infinite Discoveries** (GPL-3 per the repo): https://github.com/Sushutt/Infinite-Discoveries [08, 09]
- **To Boldly Go** (GPL-2): https://github.com/kjoenth/To-Boldly-Go [08]
- **Galactic Neighborhood** (ARR): https://github.com/Sigma88/Galactic-Neighborhood [08]
- **Kerbal Star Systems 2** (configs CC BY-NC-ND 4.0, assets ARR): https://github.com/StarCrusher96/Kerbal-Star-Systems-2 [01, 02, 08]
- **Galaxies Unbound** (README only) [06, 08]. Clone `GU`, from github.com/D1a2n3n4y/Galaxies-Unbound-A-Stellar-Odyssey.

## 10. Unity 2019.4 and graphics platforms

**Scripting API** (`https://docs.unity3d.com/2019.4/Documentation/ScriptReference/...`) [04, 05, 06, 10]
- Index: https://docs.unity3d.com/2019.4/Documentation/ScriptReference/
- Pages cited:
  - `Graphics.DrawMeshInstanced`
  - `Graphics.DrawMeshInstancedIndirect`
  - `Graphics.DrawProcedural`
  - `Physics.BakeMesh`
  - `Rendering.AsyncGPUReadback`
  - `Scripting.GarbageCollector.GCMode`
  - `Texture-allowThreadedTextureCreation`
  - `Texture2D.Apply`
  - `Texture2D.GetRawTextureData`
  - `Unity.Jobs.IJobParallelFor`
  - `Unity.Collections.LowLevel.Unsafe.UnsafeUtility.PinGCArrayAndGetDataAddress`
  - `Mathf.CorrelatedColorTemperatureToRGB` (also https://docs.unity3d.com/ScriptReference/Mathf.CorrelatedColorTemperatureToRGB.html)

**Manual**
- AssetBundles building: https://docs.unity3d.com/2019.4/Documentation/Manual/AssetBundles-Building.html [04]
- GPU instancing: https://docs.unity3d.com/2019.4/Documentation/Manual/GPUInstancing.html [04]
- Compute shaders: https://docs.unity3d.com/2019.4/Documentation/Manual/class-ComputeShader.html [04]
- Incremental garbage collection: https://docs.unity3d.com/2019.4/Documentation/Manual/performance-incremental-garbage-collection.html [05]
- Metal: https://docs.unity3d.com/ru/2019.4/Manual/Metal.html [04]

**Burst 1.7**
- FloatMode: https://docs.unity3d.com/Packages/com.unity.burst@1.7/api/Unity.Burst.FloatMode.html [05]

**Unity blog, discussions and issue tracker**
- Incremental GC preview: https://blog.unity.com/en/engine-platform/feature-preview-incremental-garbage-collection [05]
- Texture.allowThreadedTextureCreation: https://discussions.unity.com/t/texture-allowthreadedtexturecreation/765262 [05]
- Floating-point determinism, Intel vs AMD: https://discussions.unity.com/t/floating-point-determinism-in-unity-intel-vs-amd/813566 [05]
- Point topology on Metal: https://issuetracker.unity.com/issues/10860/shadergraph-shader-does-not-support-rendering-point-topology-on-metal [04]

**Direct3D**
- D3D10 deprecated features: https://learn.microsoft.com/en-us/windows/win32/direct3d10/d3d10-graphics-programming-guide-api-features-deprecated [04]
- Point sprites in DX11: https://learn.microsoft.com/en-nz/archive/blogs/ivanne/multiple-ways-to-render-point-sprites-in-dx11 [04]

## 11. .NET, determinism, hashing and PRNG

- `String.GetHashCode` is not stable across runtimes: https://learn.microsoft.com/en-us/dotnet/api/system.string.gethashcode [08]
- dotnet/runtime commit (Mono icall table): https://www.github.com/dotnet/runtime/commit/8ace7540515483a9bd39a735323aa5a7632dc600 [05]
- CoreMathSharp (correctly rounded math): https://www.nuget.org/packages/AndanteSoft.CoreMathSharp [05]
- SplitMix64 (Vigna): https://prng.di.unimi.it/splitmix64.c [05, 10]
- xxHash: https://raw.githubusercontent.com/Cyan4973/xxHash/dev/xxhash.h [05]
- PCG: https://www.pcg-random.org/ [05]
- Squirrel noise ports:
  - https://gist.github.com/kevinmoran/0198d8e9de0da7057abe8b8b34d50f86 [10]
  - https://www.npmjs.com/package/squirrel-noise-5 [10]
  - https://docs.rs/crate/squirrel-rng/0.4.0/source/src/lib.rs [10]

## 12. Astrophysics models (report 10)

**Galaxy structure and stellar populations**
- Kroupa 2001 (IMF): https://arxiv.org/abs/astro-ph/0102155
- Chabrier 2003 (IMF):
  - https://arxiv.org/abs/astro-ph/0304382
  - https://pimf.readthedocs.io/en/latest/_sources/functional_forms/chabrier.md
- IMF package: https://arxiv.org/pdf/2607.26007
- Eker et al. 2018 (mass–luminosity, radius, Teff): https://arxiv.org/abs/1807.02568
- Mass–luminosity relation: https://en.wikipedia.org/wiki/Mass%E2%80%93luminosity_relation
- Bland-Hawthorn & Gerhard 2016 (Milky Way structure):
  - https://arxiv.org/abs/1602.07702
  - https://arxiv.org/pdf/2108.10413
- Ringermacher & Mead 2009 (spiral-arm shape): https://arxiv.org/abs/0908.0892
- Raghavan et al. 2010 (multiplicity): https://chara.gsu.edu/files/papers/2010_Raghavan_ApJ_190_1.pdf
- Duchêne & Kraus (multiplicity review): https://arxiv.org/pdf/1403.1907
- Remnants:
  - White dwarf: https://en.wikipedia.org/wiki/White_dwarf
  - Neutron star: https://en.wikipedia.org/wiki/Neutron_star

**Planets, moons and atmospheres**
- Planets (general):
  - https://arxiv.org/pdf/1907.07773
  - https://arxiv.org/pdf/1309.6861
  - https://arxiv.org/pdf/2311.12593
- Chen & Kipping 2017 (mass–radius): https://arxiv.org/abs/1603.08614
- Bovaird & Lineweaver 2013 (spacing):
  - https://arxiv.org/abs/1304.3341
  - https://arxiv.org/pdf/1405.2259
- Occurrence:
  - Fressin 2013: https://www.arxiv.org/abs/1301.0842
  - Petigura, Marcy & Howard 2013: https://www.arxiv.org/pdf/1304.0460
  - Petigura 2013 (PNAS): https://pmc.ncbi.nlm.nih.gov/articles/PMC3845182
  - https://arxiv.org/pdf/1802.09526
  - https://arxiv.org/pdf/1406.6048
- Fischer & Valenti metallicity correlation (cited via):
  - https://arxiv.org/pdf/1605.04310
  - https://arxiv.org/pdf/1911.05830
- Kopparapu (habitable zone):
  - https://arxiv.org/pdf/2301.13836
  - https://pmc.ncbi.nlm.nih.gov/articles/PMC4156685
  - https://arxiv.org/pdf/1608.06772
- Zahnle & Catling 2017 (cosmic shoreline): https://arxiv.org/abs/1702.03386
- 3D cosmic shoreline: https://arxiv.org/html/2507.02136
- Snow line / frost line:
  - https://arxiv.org/pdf/astro-ph/9911390
  - https://en.wikipedia.org/wiki/Frost_line_(astrophysics)

**Star colour** [06, 10]
- Blackbody spectrum colours: https://jila.colorado.edu/%7Eajsh/colour/Tspectrum.html
- Tanner Helland temperature-to-RGB: https://tannerhelland.com/2012/09/18/convert-temperature-rgb-algorithm-code.html
- https://ui.adsabs.harvard.edu/abs/2021AN....342..578H/abstract
- https://ui.adsabs.harvard.edu/abs/2021RNAAS...5..201C

**Galactic motion** [09]
- Galactic year: https://en.wikipedia.org/wiki/Galactic_year
- NRAO, the Sun's orbital period in the Milky Way: https://public.nrao.edu/ask/orbital-period-of-the-sun-in-the-milky-way-galaxy/

## 13. Procedural-generation practice (idea sources) [10]

- Spiral galaxy renderer: https://beltoforion.de/en/spiral_galaxy_renderer
- https://arxiv.org/pdf/physics/0702137
- Elite Dangerous / Stellar Forge:
  - 80.lv: https://80.lv/articles/generating-the-universe-in-elite-dangerous/
  - Frontier forum, "Discovery Scanner 1: creating a galaxy with Dr Anthony Ross": https://forums.frontier.co.uk/threads/discovery-scanner-1-creating-a-galaxy-with-dr-anthony-ross.389620/page-2
  - Frontier forum post: https://forums.frontier.co.uk/goto/post?id=8727365
  - Frontier forum, "Decoding Universal Cartographics": https://forums.frontier.co.uk/threads/rv-sonnenkreis-decoding-universal-cartographics.196297/page-18
  - Frontier forum, "Stellar Forge tracks stars through their entire lifecycle": https://forums.frontier.co.uk/threads/theory-stellarforge-tracks-stars-through-their-entire-lifecycle.621311
- BBC Elite:
  - Generating system data: https://elite.bbcelite.com/deep_dives/generating_system_data.html
  - Galaxy and system seeds: https://elite.bbcelite.com/deep_dives/galaxy_and_system_seeds.html
- SpaceEngine:
  - Interview with Vladimir Romanyuk: https://medium.com/inner-worlds/inner-worlds-i-vladimir-romanyuk-the-space-engineer-276fccfc36dc
  - Wikipedia: https://en.wikipedia.org/wiki/SpaceEngine

## 14. Local clone directories

These are the clones the reports read, all under `/tmp/claude-0/research-clones/`. The URLs are in the sections above.

```
ClickThroughBlocker CommNetConstellation ContractConfigurator GN GU Gameslinx_Parallax-Continued
Gameslinx_Tessellation HarmonyKSP HeapPadder HyperEdit KEC KEX KML KSPBuildTools KSPCommunityFixes
KSPIE KSPModdingLibs_KSPBurst KSPModdingLibs_KSPCommunityFixes KSPTrajectories Kcalbeloh Kerbalism
KittopiaTech Kopernicus Kopernicus_Kopernicus LGhassen_EVE LGhassen_Scatterer MOARdV_DistantObject
MechJeb2 NetKAN Phantomical_BurstPQS Phantomical_KSPTextureLoader PhysicsRangeExtender Principia
ROUtils RealAntennas ResearchBodies SCANsat Scatterer Sigma-Dimensions SigmaDimensions
StarCrusher96_Kerbal-Star-Systems-2 Strategia Sushutt_Infinite-Discoveries TBG TST Tessellation
TheDarkBadger_DistantObject TimeControl ToolbarControl WazWaz_EnvironmentalVisualEnhancements
anatid burstpqs-wiki critic ducakar_TextureReplacer gists kop kspapi kspapi2 kspburst-wiki kspcf
ksplibs ksplibs-extract ksplibs-git ktl-wiki mfi philotical_Randomized-KSP-Systems scatterer
shadowmage45_TUFX singularity web
```
