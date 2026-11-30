# Threading, determinism and runtime procedural generation

**TL;DR**

- **Threads work, Unity calls don't.** KSP 1.12.x runs on Unity 2019.4.18f1. `Thread`, `ThreadPool`, `Task.Run`, PLINQ, `ThreadLocal<T>` and `BlockingCollection<T>` are all used in shipping mods (KSPCF, Scatterer, KSPTextureLoader). Every `UnityEngine.Object` access stays on the main thread.
- **The Unity Job System is in the engine and runs without Burst.** Without Burst the jobs execute as managed code. Burst comes only from the third-party KSPBurst mod (Burst 1.7.4). Treat it as an optional accelerator for visual work only: in Burst 1.7, `FloatMode.Deterministic` is "Reserved for future", and Burst code branches at runtime on CPU features (AVX2/FMA).
- **Watch for the KSPBurst compile stall.** If a job is scheduled before KSPBurst has finished compiling, the main thread blocks. Don't schedule Burst jobs at load time; KSPTL waits until after PSystemSpawn.
- **2019.4 has no `Mesh.AllocateWritableMeshData`.** Build meshes into `NativeArray`s off-thread, then apply them on the main thread with `SetVertexBufferData` / `SetIndexBufferData`. `Physics.BakeMesh` is thread-safe and can run in jobs.
- **Textures follow one pattern.** Create the texture on the main thread, call `GetRawTextureData<T>()` there, fill it on a worker or job, then call `Apply()` on the main thread (as KSPTextureLoader does).
- **GC.** Unity uses the Boehm GC: non-compacting, and stop-the-world unless incremental mode is on. Whether KSP enables incremental GC is UNVERIFIED. Keep bulk star and sector data in unmanaged memory (`NativeArray`, `Allocator.Persistent`), and never toggle `GCMode` from a mod.
- **Determinism.** Use integer hashing (SplitMix64) plus independent per-attribute streams. Quantize gameplay values. Use no `Math.Sin/Pow/Exp`, `System.Random`, `UnityEngine.Random` or `string.GetHashCode` in physics-relevant generation. **Persist the materialized system's physical values in the save**, written in round-trip format, so physics never depends on regenerating them bit-exactly.
- **Terrain.** Stock procedural PQSMods (`VertexSimplexHeight`, `VertexHeightNoise`, `VoronoiCraters`, `HeightColorMap`, ...) give texture-free terrain. Stock PQS is single-threaded and has known bugs when rebuilt at runtime. BurstPQS (the only parallel PQS) hard-depends on Kopernicus, so it can only ever be an optional integration.
- **Pooled bodies need generation tokens.** Every async request must carry a `systemGeneration` / requestId so late completions don't apply to a reused pool slot. Parallax and BurstPQS use exactly this pattern.
- **Beware master branches.** Kopernicus, KSPTL and Parallax master also target "KSP Retooled", which uses a newer Unity. Check that any copied API exists in Unity 2019.4.

**Scope.** KSP 1.12.5 (Unity 2019.4.18f1, Mono, .NET 4.x API).

**Sources.**
- Repo paths refer to shallow clones of public GitHub repos under `/tmp/claude-0/research-clones/<repo>/...`.
- Unity doc URLs are on docs.unity3d.com.
- Claims not confirmed from a primary source are marked **UNVERIFIED**.
- This report merges an original research pass with a fact-check pass. Corrections from the fact-check are folded in.

---

## 0. Key findings

1. **Unity version.**
   - KSP 1.12.x runs on **Unity 2019.4.18f1 LTS**, upgraded in 1.12.0. The [KSP wiki 1.12](https://wiki.kerbalspaceprogram.com/wiki/1.12) says: "Upgrade project to Unity 2019.4.18f1 LTS."
   - 1.12.5 is a small patch. I found no source saying it changed the Unity version.
   - The 1.12.5 release date (11 Jan 2023) is UNVERIFIED from the fetched pages.
2. **Threads work, with limits.** `System.Threading` threads, `ThreadPool`, `Task.Run`, PLINQ (`AsParallel`) and `ThreadLocal<T>` are all used in shipping mods:
   - KSPCommunityFixes `Performance/FastLoader.cs` uses `Task.Run`, `ThreadLocal<MuModelCompiler>`, `.AsParallel()` and `BlockingCollection`.
   - Scatterer `Effects/Proland/Ocean/OceanFFTcpu.cs` uses `ThreadPool.QueueUserWorkItem`.
   - KSPTextureLoader uses `Task.Run` and `async`/`await` throughout.
   - In every case, Unity API calls stay on the main thread.
3. **Unity Job System.**
   - `IJob`, `IJobParallelFor`, `IJobFor`, `NativeArray<T>` and `JobHandle` exist in the 2019.4 engine. The doc pages return 200 for `Unity.Jobs.IJobParallelFor`, `IJobFor`, `JobHandle.ScheduleBatchedJobs` and `JobsUtility.JobWorkerCount`.
   - **Jobs run without Burst, as managed code.** Kopernicus treats `BurstState.Absent` as "ready" and still runs its jobs (`Kopernicus/Configuration/BiomeMapPreloader.cs:194-241`). This is what makes Burst optional.
4. **Burst does not ship with KSP. The third-party KSPBurst mod provides it.**
   - **Bundled versions.** Unity.Burst 1.7.4, Unity.Mathematics 1.2.6, Unity.Collections 0.8.0-preview.5 and Unity.Jobs 0.2.9-preview.15. KSP 1.12.3–1.13 are supported (`KSPModdingLibs_KSPBurst/ReadMe.md:41-44`, `config.json`: kspMin 1.12.3, kspMax 1.13, version 1.7.4.15; `Unity/KSPBurst/Packages/manifest.json`).
   - **Opt-in.** Since 1.7.4.9, KSPBurst compiles only assemblies that declare `[assembly: KSPAssemblyDependency("KSPBurst", 1, 7, 4)]` or that opt in through a `KSPBURST_ASSEMBLY { name = ... }` config node (`kspburst-wiki/Home.md:15-38`). Before that, from 1.7.4.2, only the dependency rule applied (`ReadMe.md:48`).
   - **Who uses it** (corrected):
     - `Kopernicus.BurstPQS` declares `KSPAssemblyDependency("KSPBurst",1,5,5)` (`src/Kopernicus.BurstPQS/Properties/AssemblyInfo.cs:9`).
     - Kopernicus core only probes for KSPBurst by reflection (`BiomeMapPreloader.cs`).
     - Parallax has a ModReference to KSPBurst (`Parallax.csproj:52`).
     - BurstPQS lists KSPBurst as a dependency.
     - **KSPTextureLoader does not depend on KSPBurst.** It ships its own prebuilt, ILRepack-merged `KSPTextureLoader.Burst.dll` (see 1.4). Its changelog says the AVX2 samplers are faster "if KSPBurst is installed" (`CHANGELOG.md:80-81`).
   - **No float determinism.** Burst 1.7's `FloatMode.Deterministic` is "Reserved for future" ([Burst 1.7 FloatMode](https://docs.unity3d.com/Packages/com.unity.burst@1.7/api/Unity.Burst.FloatMode.html)). Burst gives no cross-machine float reproducibility.
5. **C# version.** Current mods compile with modern Roslyn at **LangVersion 12–14 against net472/net48**:

   | Project | LangVersion / target | Source |
   |---|---|---|
   | Kopernicus | 14 / net4.8 | `Kopernicus/src/Kopernicus/Kopernicus.csproj:15-16`. Uses the C# 14 `field` keyword: `Configuration/PQSLoader.cs:191` `get => field ??= ...` |
   | Kopernicus.Parser | 13 | Kopernicus repo |
   | KSPCommunityFixes | 12 / net472 | `KSPCommunityFixes.csproj:9-10` |
   | Parallax | 13 / net48 | `Mod Source/Parallax/Parallax.csproj:3,6` |
   | BurstPQS | `preview` / net48 | `Directory.Build.props:18-19` |
   | KSPBuildTools tests | 7.3 | `tests/plugin-mod/plugin-mod.csproj:18` |

   Features that need BCL types require polyfills. KSPTextureLoader ships `Compat/IsExternalInit.cs` for `init` and records.
6. **GC.**
   - Unity uses the **Boehm–Demers–Weiser GC, non-compacting**. It is stop-the-world unless incremental mode was enabled at build time ([Unity 2019.4 manual, incremental GC](https://docs.unity3d.com/2019.4/Documentation/Manual/performance-incremental-garbage-collection.html)).
   - Boehm in Unity is also non-generational. That is general knowledge about Boehm; the cited page does not say it.
   - Whether KSP's player build enables incremental GC is **UNVERIFIED**. Check it at runtime with `UnityEngine.Scripting.GarbageCollector.isIncremental`.
   - The community ships HeapPadder to reduce GC stutter, which suggests the stutter is a real problem in KSP.
7. **Textures.** `new Texture2D` and `Apply()` must run on the main thread. The fast path:
   1. Create the texture on the main thread.
   2. Call `GetRawTextureData<T>()` on the main thread. It returns a `NativeArray` view and does not allocate.
   3. Fill the view on a worker thread or job.
   4. Call `Apply(false, makeNoLongerReadable)` on the main thread.

   KSPTextureLoader does exactly this (`src/KSPTextureLoader/Format/DDSLoader.cs:730-752`).
8. **Meshes.**
   - 2019.4 has **no `Mesh.AllocateWritableMeshData`**: the 2019.4 doc page returns 404, the 2020.1 page returns 200.
   - Off-thread mesh building means filling `NativeArray`s, then calling the 2019.4 APIs on the main thread: `Mesh.SetVertexBufferParams` / `SetVertexBufferData` / `SetIndexBufferData`, or `SetVertices(NativeArray<T>)` / `SetIndices(NativeArray<T>, ...)`.
   - BurstPQS does this (`src/BurstPQS/BatchPQS.cs:669, 773`).
9. **Colliders.**
   - `Physics.BakeMesh(int meshID, bool convex)` is documented as thread-safe and usable from jobs: "BakeMesh is thread-safe, and does computations on the thread it was called from" ([doc](https://docs.unity3d.com/2019.4/Documentation/ScriptReference/Physics.BakeMesh.html)).
   - BurstPQS bakes in `struct BakeJob : IJobParallelFor` (`src/BurstPQS/QuadColliderBaker.cs:35-40`).
10. **GPU readback.**
    - `AsyncGPUReadback` exists in 2019.4.
    - Scatterer gates it in `OceanFFTgpu.cs:164` on both `SystemInfo.supportsAsyncGPUReadback` and `SystemInfo.supportsComputeShaders`. `Scatterer.cs:73` only *logs* the flag.
    - Parallax gates on `supportsAsyncGPUReadback` and falls back to synchronous readback.
11. **Procedural PQS terrain.**
    - PQS terrain can be fully procedural with stock PQSMods, no textures needed (see section 5).
    - Stock PQS quad building is single-threaded and uses static caches (`PQS.cacheVertCount`, `PQS.cacheTangents`, `PQS.tan2`; see KSPCF `Performance/PQSUpdateNoMemoryAlloc.cs`).
    - BurstPQS is the only parallel implementation. It **hard-depends on Kopernicus** (README dependencies: ModuleManager, HarmonyKSP, Kopernicus, KSPTextureLoader, KSPBurst; MIT licence).

---

## 1. Threading in KSP 1.12.5

### 1.1 What is safe off the main thread

| Mechanism | Status | Evidence |
|---|---|---|
| `new Thread(...)` / `ThreadPool.QueueUserWorkItem` | Works | Scatterer `scatterer/Effects/Proland/Ocean/OceanFFTcpu.cs:444, 913-917` (CPU ocean FFT split into 5 ThreadPool work items) |
| `Task.Run`, `async/await`, `TaskCompletionSource` | Works | KSPCF `Performance/FastLoader.cs:574-575, 1231, 2472, 2582, 2638`; KSPTextureLoader `Utils/AsyncUtil.cs` (custom main-thread `SynchronizationContext`, `ExecutionContext.Capture()`) |
| PLINQ `AsParallel()` | Works | KSPCF `FastLoader.cs:1427-1431` |
| `ThreadLocal<T>` | Works | KSPCF `FastLoader.cs:1428`, with the comment "MuModelCompiler has internal shared state, so each thread gets its own instance." |
| `BlockingCollection<T>` | Works | KSPCF `FastLoader.cs:1080` `PreloadModelBundles(... BlockingCollection<ModelLoadRequest> modelQueue)` |
| Unity C# Job System (`IJob`, `IJobParallelFor`, `IJobFor`) | Built into the 2019.4 engine; runs as managed code without Burst | [IJobParallelFor 2019.4](https://docs.unity3d.com/2019.4/Documentation/ScriptReference/Unity.Jobs.IJobParallelFor.html); Parallax `Collision System/CollisionManager.cs`; Kopernicus `Components/KopernicusCBAttributeMapSO*.cs` |
| `Physics.BakeMesh` | Thread-safe per the docs | [Physics.BakeMesh 2019.4](https://docs.unity3d.com/2019.4/Documentation/ScriptReference/Physics.BakeMesh.html) |
| `Debug.Log` from workers | Works in practice | KSPTL and KSPCF log from tasks. Formal thread-safety is **UNVERIFIED** |
| `UnsafeUtility.PinGCArrayAndGetDataAddress` / `ReleaseGCObject` | Present in 2019.4 | [2019.4 doc](https://docs.unity3d.com/2019.4/Documentation/ScriptReference/Unity.Collections.LowLevel.Unsafe.UnsafeUtility.PinGCArrayAndGetDataAddress.html). BurstPQS `Noise/BurstSimplex.cs:36-41` pins KSP's `Simplex.perm` array |

### 1.2 Main-thread only

Treat everything that is a `UnityEngine.Object` as main-thread only.

- **Texture creation.**
  - "The C# API's for Texture creation (E.g. new Texture2D) …" must be called on the main thread.
  - `Texture.allowThreadedTextureCreation` only moves Unity's *internal* native creation to a worker. It does not allow C# calls from threads ([2019.4 doc](https://docs.unity3d.com/2019.4/Documentation/ScriptReference/Texture-allowThreadedTextureCreation.html)).
  - A typical error: `UnityException: SupportsTextureFormatNative can only be called from the main thread` ([Unity discussions](https://discussions.unity.com/t/texture-allowthreadedtexturecreation/765262)).
- **Other main-thread APIs.** `Texture2D.Apply`, `SetPixels` / `SetPixels32`, `Compress`, `Mesh` property setters, `Material.SetTexture`, `GameObject` / `Component` creation, `Transform` access, `Object.Destroy`, coroutines, and `AssetBundle` APIs. The general Unity rule is that a main-thread check throws `UnityException`. Per-API behaviour in KSP is **UNVERIFIED**.
- **KSP state.**
  - `CelestialBody`, `Orbit` objects that reference `CelestialBody` / `Transform`, `FlightGlobals`, `Planetarium`, `Vessel`, `Part`, `PQS`, `ScaledSpace` and `GameEvents` are MonoBehaviour- or Unity-backed.
  - `Orbit` math reads `referenceBody` state that the main thread updates in `FixedUpdate`. Thread-safety of `Orbit` methods is **UNVERIFIED**; assume it is unsafe.
- **Finalizers run on the GC finalizer thread.**
  - KSPTextureLoader queues Unity-object destruction from finalizers onto a main-thread coroutine (`src/KSPTextureLoader/TextureLoader_GC.cs:21`, "A background tasks queue for stuff to be sent from a finalizer").
  - Never call `Object.Destroy` from a finalizer.

### 1.3 Patterns used by existing mods

- **Poll, don't block (KSPCF FastLoader).**
  - Start `Task.Run(...)`.
  - In a coroutine, loop `while (!task.IsCompleted) yield return null;`.
  - Check `task.IsFaulted`, then read `task.Result` on the main thread (`FastLoader.cs:1450-1456, 2477-2481, 2587-2589`).
- **Main-thread task scheduler (KSPTextureLoader).**
  - `AsyncUtil.MainThreadTask<T>` derives from `TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously)`.
  - It submits callbacks to `TextureLoader.Context.Submit(...)`.
  - Main-thread detection uses `TextureLoader.Context.IsMainThread` (`src/KSPTextureLoader/Utils/AsyncUtil.cs:19-28`).
- **On-demand load and unload by visibility (Kopernicus `OnDemand/ScaledSpaceOnDemand.cs:76-147`).**
  - `OnBecameVisible()` calls `LoadTexturesAsync()`, which runs a coroutine that waits on texture handles and then calls `material.SetTexture`.
  - `OnBecameInvisible()` schedules an unload after `OnDemandStorage.OnDemandUnloadDelay`. The delay is measured with `Stopwatch.GetTimestamp()` and checked in `LateUpdate`.
  - Everything is unloaded on `GameEvents.onGameSceneLoadRequested`.
  - The synchronous `LoadTextures()` pumps `MoveNext()` to completion. Its doc comment warns of "significant stutter".
- **Generation tokens against stale async results.**
  - Parallax `PQS Mods/ScatterData.cs:275-289`: `int requestGeneration = generation; AsyncGPUReadback.Request(buf, r => OnDistributeComplete(r, requestGeneration));`.
  - BurstPQS (`src/BurstPQS/QuadColliderBaker.cs`): "Stock pools quads. Check the request ID so reusing the same PQ cannot make an entry from its previous lifetime current again".
  - **This maps directly onto the pooled-CelestialBody design.**
- **Fill raw texture memory on a worker (KSPTextureLoader `Format/DDSLoader.cs:730-752`).**
  1. Create the texture on the main thread.
  2. Wait for the graphics upload. The source comment: "This will wait until the texture has been uploaded by the graphics and so it won't make a copy if we call GetRawTextureData."
  3. Call `texture.GetRawTextureData<byte>()`.
  4. In `Task.Run`, call `texdata.CopyFrom(...)`.
  5. On the main thread, call `texture.Apply(false, makeNoLongerReadable: unreadable)`.
- **Burst jobs inside a mod (Kopernicus).**
  - `Components/KopernicusCBAttributeMapSO.Jobs.cs:13-17,49` has `[BurstCompile] struct ConvertFromTexture<TTex> : IJobParallelFor` with `[NativeDisableParallelForRestriction]`, `[DeallocateOnJobCompletion]`, `Interlocked.Increment` on an `int*`, and `[assembly: RegisterGenericJobType(...)]`.
  - Handles are wrapped in `JobCompleteGuard : IDisposable`, so `Complete()` always runs. **Correction:** that guard is defined in `KopernicusCBAttributeMapSO.cs:699`, not in `.Jobs.cs`.
- **Parallel PQS quad building (BurstPQS README and wiki).**
  - `BatchPQSMod.OnQuadPreBuild` registers job structs.
  - The quad job runs `IBatchPQSHeightJob.BuildHeights`, then `IBatchPQSVertexJob.BuildVertices`, then `IBatchPQSMeshJob.BuildMesh` on worker threads.
  - The main thread assigns the mesh and calls `IBatchPQSMeshBuiltJob.OnMeshBuilt`.
  - The README claims Burst alone is "~6x faster all on its own", and that regular no-change frame updates are "about twice as fast".
  - The wiki says: use `Allocator.Persistent` because "BurstPQS currently isn't able to guarantee that the job structs are disposed of within 4 frames" (`burstpqs-wiki/Build-Job-Interfaces-&-Ordering.md:83`).

### 1.4 Burst via KSPBurst: details and caveats

- **Distribution.**
  - "KSPBurst by itself will not provide any performance benefits."
  - The compiler is extracted on first run to `<KSP>/PluginData/KSPBurst@<ver>-<archive>`.
  - "Compiler version requires Mono" (ReadMe).
  - The `plugins_only` build (CKAN `KSPBurst-Lite`) leaves out the compiler.
- **Compile-on-first-schedule stall (added).** If a Burst job is scheduled before KSPBurst's compiler has finished, the main thread blocks until compilation completes.
  - Kopernicus `BiomeMapPreloader.IsBurstReady()` (`Kopernicus/Configuration/BiomeMapPreloader.cs:194-241`) checks the compiler state by reflection on the `KSPBurst.KSPBurst` type for this reason.
  - KSPTextureLoader v1.0.45 (CHANGELOG) runs no jobs until after PSystemSpawn so it doesn't force-finish compilation.
  - **Do not schedule Burst jobs during loading.** Alternatively, gate them on a reflection probe as Kopernicus does.
- **An alternative to KSPBurst (KSPTL's actual approach, corrected).**
  - KSPTextureLoader does **not** use a `KSPBURST_ASSEMBLY` node; a grep over the repo finds none.
  - It ships a prebuilt, ILRepack-merged `KSPTextureLoader.Burst.dll` that bundles Unity.Burst, Unity.Burst.Unsafe, Unity.Mathematics, System.Runtime and System.Runtime.CompilerServices.Unsafe. It can therefore use Burst intrinsics and math types without a hard KSPBurst dependency (`src/KSPTextureLoader.Burst/KSPTextureLoader.Burst.csproj`, header comment).
  - The `KSPBURST_ASSEMBLY` node is still a valid KSPBurst opt-in mechanism (wiki Home.md).
- **Jobs.**
  - Put `[BurstCompile]` on the job struct *and on any containing class*.
  - Job structs can't hold managed references. Use `NativeArray<T>` or the `ObjectHandle<T>` (GCHandle) trick, which blocks Burst (KSPBurst wiki).
- **Static functions.**
  - Call static `[BurstCompile]` functions through `BurstCompiler.CompileFunctionPointer<TDelegate>(fn).Invoke`, and cache the delegate.
  - A `[BurstCompile]` method declared *on a struct* "will always segfault" (`kspburst-wiki/Home.md:192`).
- **Restrictions.**
  - No classes, arrays or strings.
  - A thrown exception "will instantly crash the game", and Burst 1.5.5 codegen may hoist the throw. Put throws in a `[MethodImpl(NoInlining)]` helper (`Home.md:205-209`).
- **Speedups.** "usually speed those parts up by 2-5x", and "20x or more" with Unity.Mathematics vectorized math (`Home.md:1`).
- **Determinism.**
  - BurstPQS `Noise/BurstSimplex.cs:11-14` uses `Unity.Burst.Intrinsics.X86.Avx/Avx2/Fma/Sse2`.
  - It branches at runtime on `IsAvx2Supported` (lines 225, 380, 425), so different CPUs execute different code paths.
  - Together with `FloatMode.Deterministic` being reserved, this means Burst output must be treated as machine-dependent.

### 1.5 Thread pool sizing and starvation (added, UNVERIFIED)

- **Shared pool.** `Task.Run` and `ThreadPool` are shared with KSPCF, KSPTL and Scatterer.
- **No sizing evidence.** I found no KSP-specific evidence about Mono 2019.4 ThreadPool sizing (minimum threads, thread-injection rate). **UNVERIFIED.**
- **Safe default.** Use dedicated long-running threads (`new Thread { IsBackground = true, Priority = ThreadPriority.BelowNormal }` or `TaskCreationOptions.LongRunning`) for the galaxy generator, and keep pool use to short bursts.
- **Logging.** Log `ThreadPool.GetMinThreads` / `GetMaxThreads` and `Environment.ProcessorCount` at startup to capture real values.

### 1.6 Handing generated data to physics (added, partly UNVERIFIED)

- **Only the collider case is evidenced.** BurstPQS assigns baked colliders at the start of `FixedUpdate` via `TimingManager.FixedUpdateAdd(TimingManager.TimingStage.ObscenelyEarly, ...)` (`QuadColliderBaker.cs:179`). That is the only primary-source example found of syncing generated data with physics.
- **Apply on the main thread only.** All writes to `CelestialBody` / `Orbit` / PQS (re-skinning a pooled body, changing orbital elements) must happen on the main thread, at a controlled point.
- **Recommended hand-off (UNVERIFIED).**
  - Apply during a scene transition or with warp locked.
  - Do it at a defined TimingManager stage rather than mid-`FixedUpdate`.
  - Account for FloatingOrigin / Krakensbane shifts.
  - These interactions belong to the physics-quirks topic; see `02-physics-quirks.md`. **UNVERIFIED** here.

---

## 2. C# language and build setup

- **Recommended project.**
  - SDK-style `.csproj` with `<TargetFramework>net48</TargetFramework>` (or net472), `<LangVersion>12</LangVersion>` or newer, and references to `KSP_x64_Data/Managed`.
  - KSPBuildTools (`KSPModdingLibs/KSPBuildTools`; `KSPCommon.targets` sets `_TargetFrameworkDirectories` to `$(KSPBT_ManagedPath)`) is the standard helper.
  - Krafs.Publicizer is commonly used to reach KSP internals (Kopernicus, KSPCF and Parallax csproj files).
- **Safe to use (compile-time features).** Pattern matching, switch expressions, `using var`, file-scoped namespaces, primary constructors, collection expressions, `ref struct`, `unsafe`, `stackalloc` into pointers, `static` lambdas, and tuples (`System.ValueTuple` is in net47+). `init` and records need an `IsExternalInit` polyfill (KSPTL `Compat/IsExternalInit.cs`).
- **Avoid, or verify first.**
  - **`Span<T>` / `Memory<T>`.** These need `System.Memory.dll`, which in turn needs `System.Runtime.CompilerServices.Unsafe.dll`.
    - The KSPTL.Burst csproj says System.Runtime.dll and System.Runtime.CompilerServices.Unsafe.dll "are not part of KSP's Mono runtime", and KSPBurst ships them (`config.json` unityDependencies).
    - So System.Memory is very likely **not** shipped. Assume Span requires bundling polyfill assemblies, and confirm by listing `KSP_x64_Data/Managed`.
  - **Default interface methods and static abstract interface members.** These need runtime support that Unity 2019.4 Mono probably lacks (**UNVERIFIED**).
  - **`IAsyncEnumerable`.** Not in net48 without a package.
- **Check the target branch (added).** The current master branches of Kopernicus, KSPTL and Parallax also target a "KSP Retooled" build:
  - Kopernicus has `#if KSP_RETOOLED` with `KSPAssemblyDependency("KSP",1,13)`.
  - KSPTL has a "retooled install" warning.
  - Parallax has `-unity6` bundle paths.

  Patterns copied from master may rely on a newer Unity than stock 1.12.5's 2019.4. Check which branch or release targets stock 1.12.5, and check each Unity API against the 2019.4 docs.

---

## 3. Garbage collection

- **Model.**
  - Boehm–Demers–Weiser. The manual says "The garbage collector is also non-compacting…", and collection is stop-the-world unless incremental mode is on ([Unity 2019.4 manual](https://docs.unity3d.com/2019.4/Documentation/Manual/performance-incremental-garbage-collection.html); [Unity blog](https://blog.unity.com/en/engine-platform/feature-preview-incremental-garbage-collection)).
  - Boehm is non-generational. That is general knowledge about Boehm, not stated on the cited page. **Pause cost therefore scales with the whole live managed heap.**
- **API (2019.4).**
  - `GarbageCollector.GCMode` has `Mode.Enabled` / `Mode.Disabled` only. The 2019.4 `Mode.Manual` page returns 404; the 2022.3 page returns 200.
  - Also available: `isIncremental`, `incrementalTimeSliceNanoseconds`, `CollectIncremental(ns)`.
  - The docs say: "recommended that you only change the garbage collector operation mode on the application level and do not change it in third party libraries" ([GCMode 2019.4](https://docs.unity3d.com/2019.4/Documentation/ScriptReference/Scripting.GarbageCollector.GCMode.html)).
  - **A mod should not toggle GCMode.**
- **KSP evidence.**
  - HeapPadder (`linuxgurugamer/HeapPadder`, derived from Padishar's MemGraph) "is designed to force Mono to keep significantly more free space in the heap…" (`README.md:7`). It allocates and frees linked lists of objects in Boehm size classes from 8 to 2032 bytes (`Source/PadHeap.cs:92`).
  - KSPCF reports `Profiler.GetMonoUsedSizeLong()` and `Profiler.GetTotalAllocatedMemoryLong()` (`Performance/MemoryLeaks.cs:344-345`).
- **Hidden allocations.**
  - `Mesh.normals`, `.vertices` and similar getters return a **new copy** on every access.
  - KSPCF `Performance/PQSUpdateNoMemoryAlloc.cs:22-33` fixes stock `PQS.BuildTangents`, which called `quad.mesh.normals[i]` inside a loop.
  - Also watch LINQ, closures, boxing via `params object[]` / `string.Format`, `foreach` over interfaces, and string concatenation in per-frame UI.
- **Avoiding spikes.**
  - Keep bulk data (star catalogs, sector caches, noise tables) in **unmanaged memory** (`NativeArray<T>` with `Allocator.Persistent`, or `Marshal.AllocHGlobal`).
  - Large reference-free `struct[]` arrays are cheaper than object graphs. Whether Unity's Boehm allocates them as pointer-free ("atomic") memory is **UNVERIFIED**.
  - Pool `Texture2D`, `Mesh`, `List<T>` and `StringBuilder`.
  - Recompute UI strings at 4–10 Hz.

---

## 4. Determinism

### 4.1 Hashing and PRNG (pure integer, exact on every platform)

- **SplitMix64** ([Vigna](https://prng.di.unimi.it/splitmix64.c)):
  ```c
  z = (x += 0x9e3779b97f4a7c15);
  z = (z ^ (z >> 30)) * 0xbf58476d1ce4e5b9;
  z = (z ^ (z >> 27)) * 0x94d049bb133111eb;
  return z ^ (z >> 31);
  ```
  It is a bijection on 64-bit values, and Vigna calls it "an excellent choice to fill the state of other generators starting from a seed". Use the finalizer as a stateless hash: `Hash(seed, x, y, z, stream)`.
- **xxHash64 primes** ([xxhash.h](https://raw.githubusercontent.com/Cyan4973/xxHash/dev/xxhash.h)): `0x9E3779B185EBCA87, 0xC2B2AE3D27D4EB4F, 0x165667B19E3779F9, 0x85EBCA77C2B2AE63, 0x27D4EB2F165667C5`.
- **PCG32** ([pcg-random.org](https://www.pcg-random.org/)) is a per-object sequential stream, seeded from the SplitMix hash.
- **Integer to double.** `(h >> 11) * (1.0 / (1UL << 53))` is exact. Use `unchecked` arithmetic.
- **Never use these for generation:**
  - `System.Random`: its algorithm is an implementation detail.
  - `UnityEngine.Random`: global state; main-thread status **UNVERIFIED**.
  - `string.GetHashCode()`.
  - `Dictionary` / `HashSet` iteration order.
  - `Mathf.PerlinNoise`.
  - Thread or job completion order.

### 4.2 Floating point

- **Basic operations.** `+ - * /` and `sqrt` are correctly rounded under IEEE-754. x64 Mono uses SSE2 scalar math, so these results reproduce, *provided the JIT does not contract to FMA or use x87*.
  - That condition is **UNVERIFIED** for Unity 2019.4's Mono JIT; no Mono mini-JIT documentation or Unity issue was found to confirm it.
  - Mitigation: rely on the cross-machine golden test (section 9), and persist physics values in the save (section 4.5).
- **Transcendentals.** `Math.Sin/Cos/Exp/Log/Pow/Atan2` delegate to the platform C runtime / libm and may differ across OSes and CPUs.
  - Microsoft's docs say so, as quoted on the [CoreMathSharp NuGet page](https://www.nuget.org/packages/AndanteSoft.CoreMathSharp).
  - Mono maps `Sin` to `ves_icall_System_Math_Sin` ([dotnet/runtime commit](https://www.github.com/dotnet/runtime/commit/8ace7540515483a9bd39a735323aa5a7632dc600)).
  - Principia reimplements correctly-rounded `sin`/`cos`/`cbrt` for this reason (`Principia/numerics/elementary_functions.hpp`, `elementary_functions_body.hpp`). Also see [Unity discussions: Intel vs AMD float determinism](https://discussions.unity.com/t/floating-point-determinism-in-unity-intel-vs-amd/813566).
- **Burst.** No deterministic mode, plus CPU-dependent code paths (section 1.4).
- **Rules for KSP-ProceduralGalaxies.**
  1. **Gameplay-relevant values** (star positions, masses, radii, SMA, eccentricity, inclination, rotation period, atmosphere height, SOI-affecting values):
     - Derive them from integer hashes mapped to quantized values.
     - In double, use only `+ - * /` and `sqrt`.
     - Derived quantities such as period = 2π√(a³/μ) can use `Math.Sqrt`. Avoid `Math.Pow`.
     - If you need trig, ship your own table or polynomial.
  2. **Visual-only values** may use Burst or GPU math freely.
  3. **Versioning.** Store a `GeneratorVersion` in the save, and use independent hash streams per attribute (`Hash(seed, starId, STREAM_MASS)`).
  4. **Order independence.** No shared float accumulators across parallel work; do reductions in a fixed index order.

### 4.3 Reproducible noise

- **Write your own noise.** Classic Perlin and simplex noise are reproducible with integer hashing plus `floor`, `+` and `*`. Write a custom hashed gradient noise in double.
- **KSP's stock `Simplex`.**
  - Constructor: `new Simplex(int seed, double octaves, double persistence, double frequency)` (Kopernicus `Configuration/ModLoader/LandControl.cs:749`).
  - It has a `perm` array of length 512 (BurstPQS `Noise/BurstSimplex.cs`).
  - How `perm` is filled from the seed is **UNVERIFIED**: there is no decompiled source in the clones. If it uses `System.Random`, the output is reproducible on KSP's single Mono runtime but not portable.
- **LibNoise.** KSP ships LibNoise (`LibNoise.Perlin`, `Billow`, `RidgedMultifractal`, `FastNoise`, `Voronoi`, `Checkerboard`, `Cylinders`, `Spheres`, per BurstPQS `Noise/*.cs`).

### 4.4 Generated values vs PQS heights

- **Stock PQS is not bit-reproducible by design.** Its heights come from stock PQSMods in double with transcendentals, so they are reproducible on one machine but not guaranteed across machines.
- **Accept that for terrain.** Small cross-machine terrain differences are tolerable, and KSP already lives with them in stock.
- **Don't regenerate anything that feeds orbits from PQS output.**

### 4.5 Serializing doubles into saves (added)

- **Store, don't regenerate.** Persist the materialized system's physical parameters (radius, GM, SMA, ecc, inc, LAN, argPe, mean anomaly at epoch, rotation period, atmosphere params) in the ScenarioModule ConfigNode, rather than regenerating them.
- **Write them losslessly.**
  - On .NET Framework, `double.ToString()` defaults to 15 significant digits, which is **not** round-trip.
  - Microsoft's `Double.ToString` docs recommend `"G17"` over `"R"` on .NET Framework, because `"R"` can fail to round-trip in some cases. This is **UNVERIFIED** in this pass: it comes from Microsoft documentation that was not re-fetched here.
  - Always format with `CultureInfo.InvariantCulture` (comma-decimal locales otherwise corrupt saves).
  - Optionally, store the raw bits as hex (`BitConverter.DoubleToInt64Bits`) for bit-exactness.
- **Test.** Add a unit test: parse(format(x)) == x over random doubles.

---

## 5. PQS runtime generation

- **Texture-free terrain is possible.** These stock procedural PQSMods have BurstPQS adapters (`Phantomical_BurstPQS/src/BurstPQS/Mod/`):
  - `VertexSimplexHeight`: deformity, frequency, octaves, persistence, seed (Kopernicus `ModLoader/VertexSimplexHeight.cs`).
  - `VertexSimplexHeightAbsolute`.
  - `VertexHeightNoise` (LibNoise).
  - `VertexHeightNoiseVertHeightCurve2/3`.
  - `VertexRidgedAltitudeCurve`.
  - `VoronoiCraters`, `VertexVoronoi`.
  - `HeightColorMap` / `HeightColorMap2`.
  - `VertexSimplexNoiseColor`, `VertexSimplexMultiChromatic`, `VertexColorNoise`.
  - `AltitudeAlpha`, `FlattenOcean`, `QuadMeshColliders`, `LandControl`.

  Avoid `VertexHeightMap`, `VertexColorMap` and `MapDecal`, which need `MapSO` textures.
- **Creating mods at runtime (Kopernicus `Configuration/ModLoader/ModLoader.cs:154-160`):**
  ```csharp
  Mod = new GameObject(name).AddComponent<T>();
  Mod.transform.parent = pqs.transform;
  Mod.sphere = pqs;
  Mod.gameObject.layer = GameLayers.LOCAL_SPACE;   // the original report omitted this
  ```
  - Then set `order` and `modEnabled`, and call `pqs.RebuildSphere()` (`Configuration/PQSLoader.cs:205`).
  - **Stock quirk.** `PQS.ResetSphere()` calls `ResetLaunchsitePlacementRender()`, which forces `PQSLandControl.createColors` and `createScatter` to true and breaks `LandControl`. Kopernicus patches it out (`Components/PQSLandControlFixer.cs:26-59`).
- **Cost.**
  - Stock builds each quad vertex by vertex on the main thread. The grid is `cacheSideVertCount²` (BurstPQS `Jobs/BuildQuadJob.cs:54,132`).
  - Static caches make the builder non-reentrant.
  - KSPCF fixes several stock problems:
    - `PQSCoroutineLeak.cs`: `StartSphere` / `ResetAndWait` coroutine leak.
    - `PQSUpdateNoMemoryAlloc.cs`: allocations during PQS updates.
    - `PQSOnlyStartOnce.cs:13-20`: `FlightDriver.setStartupNewVessel` calls `PSystemSetup.SetPQSActive` repeatedly.
- **Static PQS caches and pooled bodies (added, UNVERIFIED).**
  - `PQS.cacheVertCount`, `cacheTangents`, `tan2` and friends are static and shared by every sphere.
  - Stock assumes main-thread, one-quad-at-a-time use. Rebuilding several pooled spheres *in sequence* on the main thread should be safe. Rebuilding them concurrently is not.
  - Whether the caches need a reset between system hand-offs (for example, if `subdivisionThresholds` or vertex counts differ per body) has not been verified. Test it.
- **Quad colliders.**
  - Bake with `Physics.BakeMesh` in a job, then assign `MeshCollider.sharedMesh` at the start of `FixedUpdate` (BurstPQS `TimingManager.FixedUpdateAdd(TimingManager.TimingStage.ObscenelyEarly, ...)`, `QuadColliderBaker.cs:179`).
  - Never bake the same mesh twice in parallel. BurstPQS v1.0.35 fixed "a crash that could occur when BurstPQS bakes the same mesh collider multiple times in parallel" (`CHANGELOG.md:13-18`).

## 6. Scaled-space textures and normals at runtime

- **Reference implementation: Kopernicus `UI/PlanetTextureExporter.cs:103-197`.**
  - It calls `pqs.SetupExternalRender()`.
  - It gets the non-public `PQS.Mod_OnVertexBuildHeight(PQS.VertexBuildData, bool)` and `Mod_OnVertexBuild(PQS.VertexBuildData)` via reflection and `Delegate.CreateDelegate`, and sets `pqs.enabled = false`.
  - It loops an equirectangular grid. The default is **2048×1024 = 2.1M full PQS-stack evaluations on the main thread**, yielding once per row, writing with `SetPixels32`, and producing **RGB24** textures by default.
  - It also calls `Thread.Sleep(10)` on the main thread while `CanvasUpdateRegistry.IsRebuildingLayout()`.
  - It is an offline-style tool and too slow for live system entry. Exact timing is **UNVERIFIED**.
- **Faster approach.**
  1. Evaluate our own height and color function on workers or jobs.
  2. Write into `Texture2D.GetRawTextureData<Color32>()`. The docs say: "GetRawTextureData does not allocate memory; the returned NativeArray directly points to the texture system memory data buffer". The view is invalidated by later modifications or uploads ([doc](https://docs.unity3d.com/2019.4/Documentation/ScriptReference/Texture2D.GetRawTextureData.html)).
  3. Compute normals in the same job.
  4. Call `Apply(updateMipmaps, makeNoLongerReadable)` on the main thread ([Apply doc](https://docs.unity3d.com/2019.4/Documentation/ScriptReference/Texture2D.Apply.html)).

  `SetPixelData` and `LoadRawTextureData` also exist in 2019.4; `LoadRawTextureData` costs an extra copy. `Texture2D.Compress(highQuality)` produces DXT1/DXT5 but runs on the main thread.
- **Memory.**

  | Format (2048×1024) | Base | With mips |
  |---|---|---|
  | RGBA32 | 8 MiB | ≈ 10.7 MiB |
  | DXT5 | 2 MiB | 2.7 MiB |
  | DXT1 | 1 MiB | ≈ 1.35 MiB |

  - Normal maps cost the same as color maps.
  - Readable textures keep a CPU copy until `makeNoLongerReadable`.
  - A pool of about 20 bodies at 2K needs roughly 400 MiB uncompressed, or about 100 MiB in DXT5.
  - Per-machine budgets are **UNVERIFIED**.
- **GPU option.**
  - Render into a `RenderTexture` via `Graphics.Blit`. Shaders need platform bundles: Parallax `AssetBundleLoader.cs` `DeterminePlatform` picks `-windows` / `-linux` / `-macosx.unity3d`, with OpenGL-on-Windows mapped to the linux bundle.
  - Use `AsyncGPUReadback` only if you need CPU data (it adds a few frames of latency; [doc](https://docs.unity3d.com/2019.4/Documentation/ScriptReference/Rendering.AsyncGPUReadback.html)). Gate it on `SystemInfo.supportsAsyncGPUReadback` and, for compute, `SystemInfo.supportsComputeShaders` (Scatterer `OceanFFTgpu.cs:164`).
  - GPU math won't match CPU PQS heights exactly. That is fine for scaled space.

## 7. Spatial structures for millions of stars

- **Hashed sectors.**
  - A uniform grid of cubic sectors, indexed by `int3` packed into a `long`. Each sector's content = f(seed, sectorKey, GeneratorVersion).
  - Star count ~ Poisson(λ = ∫density), with an analytic density field (disc + bulge + arms).
  - Solar-neighbourhood density is about 0.14 stars/pc³ ≈ 0.004 stars/ly³. That is a standard astronomy figure, not fetched here (**UNVERIFIED** source). At that density, a 64 ly sector holds about 1,049 stars (arithmetic checked).
  - Positions are stored as fixed-point offsets (`uint16×3` or `uint32×3`).
- **Coarse LOD as an implicit octree.** A level-L node aggregates 2^L sectors. Compute its brightness and colour from the same analytic density integral, without generating children.
- **Caching.**
  - Keep an LRU of `NativeArray<StarRecord>` (about 32 B per star, so 1M stars ≈ 32 MiB).
  - Generate on a dedicated background thread with a priority queue (nearest first).
  - Cancel stale work with a generation counter.
- **Point rendering.**
  - One `Mesh` per chunk with `MeshTopology.Points`, filled via `SetVertexBufferParams` / `SetVertexBufferData`.
  - Set `indexFormat = UInt32` above 65k vertices.
  - Give each chunk a local origin.
- **Coordinates.**
  - The galaxy is about 1e21 m across. At that magnitude a double's ulp is 2^17 = 131,072 m (1e21 lies in [2^69, 2^70)). That is fine for star positions, not for in-system work.
  - Use `(sectorKey, local double)` and re-base at the hand-off.
- **Favorites and renames.** A delta layer `Dictionary<StarId, Override>`, with `StarId` = packed (sectorKey, index), persisted via ScenarioModule (see `03-persistence.md`).

---

## 8. Quirks and gotchas

1. **Main-thread rule.** Never touch `CelestialBody`, `Orbit`, `Transform`, `PQS`, `Texture2D`, `Mesh`, `Material` or `GameEvents` from workers. Compute live UI orbital values from your own Kepler snapshots.
2. **Stale texture views.** `GetRawTextureData` views go stale after any modification or upload: get, fill, `Apply` once. KSPTL waits for the graphics upload first to avoid a hidden copy.
3. **Mesh getters allocate.** Mesh array getters allocate on every access; cache the result.
4. **Native allocator lifetimes.**
   - `Temp` lives for one frame or job.
   - `TempJob` must be disposed within about 4 frames; otherwise use `Persistent`.
   - Always dispose native containers, using a guard struct (Kopernicus `JobCompleteGuard`, `KopernicusCBAttributeMapSO.cs:699`).
5. **Job safety checks.** They are likely compiled out in the player (**UNVERIFIED**). Out-of-bounds `NativeArray` writes could then corrupt memory silently.
6. **Burst pitfalls.**
   - Exceptions crash the game.
   - `[BurstCompile]` methods on structs segfault.
   - Assemblies must opt in (`KSPAssemblyDependency` or `KSPBURST_ASSEMBLY`).
   - Results vary by CPU.
   - **The first schedule before compilation finishes stalls the main thread.**
   - Treat Burst as an optional accelerator for visuals, with a managed fallback.
7. **Stale async completions after pooled-body reuse.** Carry a generation or requestId and drop mismatches.
8. **Don't block shared pools.**
   - Use a dedicated background thread for long work.
   - Never call `JobHandle.Complete()` right after `Schedule`. Poll `IsCompleted`, and call `JobHandle.ScheduleBatchedJobs()`.
9. **Task exceptions are silent unless observed.** Check `IsFaulted`.
10. **Finalizers can't destroy Unity objects.** Marshal the destruction to the main thread.
11. **Scene changes.** Cancel and unload on `GameEvents.onGameSceneLoadRequested`, and remove every GameEvents subscription (KSPCF `MemoryLeaks.cs`).
12. **PQS stock bugs when rebuilding.** `ResetSphere` breaks LandControl, `StartSphere` leaks a coroutine, and `SetPQSActive` runs repeatedly. Don't forget `GameLayers.LOCAL_SPACE` on runtime-created mods.
13. **Incremental GC state is unknown.** Log `GarbageCollector.isIncremental` and `Profiler.GetMonoUsedSizeLong()`. Never change `GCMode`.
14. **Platform differences.**
    - OpenGL and Metal need separate shader bundles.
    - `AsyncGPUReadback` and compute support vary; check `SystemInfo`.
15. **Master-branch APIs.** Copied patterns may target KSP Retooled / Unity 6; check them against the 2019.4 docs.
16. **Double formatting.** Use G17 / InvariantCulture, or hex bits, for persisted physics values.

## 9. Recommendations for KSP-ProceduralGalaxies

1. **Three-tier execution model.**
   - (a) **A dedicated background generator thread.** Pure managed C#, no Unity API, deterministic integer hashing. It produces galaxy, sector, system and body *data*.
   - (b) **Unity Jobs for bulk numeric work.** Texels, normal maps, star vertex buffers, collider baking. Jobs run without Burst. Make Burst an *optional* accelerator:
     - Either add a `KSPBURST_ASSEMBLY` opt-in node in a separate config, or put the `KSPAssemblyDependency` only in a satellite DLL. The satellite-DLL pattern, as with Kopernicus.BurstPQS, is UNVERIFIED as a soft dependency.
     - Or follow KSPTL and bundle an ILRepack-merged Burst-intrinsics DLL.
     - Either way, no hard KSPBurst dependency and no Kopernicus.
     - Don't schedule Burst jobs before PSystemSpawn, or gate them on a reflection probe like `BiomeMapPreloader.IsBurstReady()`.
   - (c) **A main-thread dispatcher.** A `ConcurrentQueue<Action>` drained in `Update` within a ~1–2 ms `Stopwatch` budget performs every Unity call.
2. **Generator core.**
   - A SplitMix64 stateless `Hash(seed, coords, stream)`, with PCG32 for sequential draws.
   - Quantize physics parameters, and use no transcendentals in gameplay generation.
   - Store `GeneratorVersion`, and **persist the materialized system's physical parameters losslessly** (section 4.5).
   - Add a golden-value unit test, run outside KSP and on several machines, that also covers JIT FMA behaviour.
3. **Terrain.**
   - Configure stock procedural PQSMods on the pooled bodies, seeded from the hash.
   - Rebuild with `RebuildSphere()` during a controlled hand-off (loading screen or warp lock), one sphere at a time.
   - Keep the mod stacks small.
   - BurstPQS adapters (`[BatchPQSMod]`) can only be an optional integration, because BurstPQS requires Kopernicus.
4. **Scaled space.**
   - Pre-allocate reusable `Texture2D`s per pool slot.
   - Fill them via `GetRawTextureData` from jobs, then call `Apply` on the main thread.
   - Generate the next system's textures before the hand-off and swap them in atomically.
   - Measure before reaching for `Compress()`.
5. **Star field.**
   - Hashed 64 ly sectors in an LRU of `NativeArray` records.
   - An implicit octree from analytic density for impostors.
   - Per-chunk point meshes with local origins.
6. **GC hygiene.**
   - Bulk data unmanaged; no LINQ or closures in per-frame paths.
   - UI strings at ≤10 Hz.
   - Pool resources.
   - Show a debug overlay of `Profiler.GetMonoUsedSizeLong()`.
7. **Hand-off safety.**
   - Every async op carries `systemGeneration`. On hand-off, increment it, cancel queued work, and dispose mismatched completions.
   - Apply body changes at a defined TimingManager stage, never from a worker.
8. **Copy patterns from release tags.** Use the release tags that target stock 1.12.5, not master.

## 10. Open questions

- **Incremental GC.** Is incremental GC enabled in the KSP 1.12.5 player? Check `GarbageCollector.isIncremental`.
- **Stock seeding.** How do stock `Simplex.perm` and the LibNoise modules get seeded (`System.Random`?)? Decompile `Assembly-CSharp`.
- **Span support assemblies.** Are `System.Memory.dll` / `System.Buffers.dll` in `KSP_x64_Data/Managed`? Likely not; confirm.
- **Job safety in the player.** Are `ENABLE_UNITY_COLLECTIONS_CHECKS` active? What happens when a non-blittable job struct is scheduled?
- **Measured costs.** `PQS.RebuildSphere()`, a 2K full-stack equirectangular evaluation, `Texture2D.Compress`, and `Apply` at 2K and 4K.
- **Renderer support.** `AsyncGPUReadback` and compute availability on Linux OpenGLCore and macOS Metal.
- **JIT float behaviour.** Does Unity 2019.4's Mono JIT emit FMA or x87 code for double math? No source found; verify with a cross-machine golden test.
- **Mono ThreadPool.** Min/max thread counts and injection behaviour under combined mod load.
- **Pooled-body PQS.** Can a pooled body's `PQS` swap its PQSMod set repeatedly without leaking quads, coroutines or subscriptions? Do the static PQS caches need resetting?
- **Hand-off timing.** The relative order of FloatingOrigin / Krakensbane / TimingManager stages during a body re-skin (see `02-physics-quirks.md`).
- **Off-main-thread math.** Are `UnityEngine.Random` and `Mathf` callable off the main thread? Moot if we avoid them.

## Sources

- **Unity 2019.4 Scripting API** (`https://docs.unity3d.com/2019.4/Documentation/ScriptReference/`):
  - Textures: `Texture2D.GetRawTextureData`, `SetPixelData`, `LoadRawTextureData`, `Apply`, `Compress`, `SetPixels32`, `Texture-allowThreadedTextureCreation`.
  - Meshes and physics: `Mesh.SetVertexBufferData`, `SetVertexBufferParams`, `SetIndexBufferData`, `SetVertices`, `SetIndices`, `Mesh-indexFormat`, `Physics.BakeMesh`.
  - GPU: `Rendering.AsyncGPUReadback`, `SystemInfo-supportsAsyncGPUReadback`.
  - GC: `Scripting.GarbageCollector`, `Scripting.GarbageCollector.GCMode`.
  - Jobs and collections: `Unity.Jobs.IJobParallelFor`, `Unity.Jobs.IJobFor`, `Unity.Jobs.LowLevel.Unsafe.JobsUtility.JobWorkerCount`, `Unity.Collections.Allocator`, `UnsafeUtility.PinGCArrayAndGetDataAddress`.
  - Version checks: `Mesh.AllocateWritableMeshData` is 404 for 2019.4 and 200 for 2020.1. `GarbageCollector.Mode.Manual` is 404 for 2019.4 and 200 for 2022.3.
- **Unity docs, blog and forums:**
  - [Unity 2019.4 manual, incremental GC](https://docs.unity3d.com/2019.4/Documentation/Manual/performance-incremental-garbage-collection.html)
  - [Unity incremental GC blog](https://blog.unity.com/en/engine-platform/feature-preview-incremental-garbage-collection)
  - [Burst 1.7 FloatMode](https://docs.unity3d.com/Packages/com.unity.burst@1.7/api/Unity.Burst.FloatMode.html)
  - [Unity discussions: allowThreadedTextureCreation](https://discussions.unity.com/t/texture-allowthreadedtexturecreation/765262)
  - [Unity discussions: Intel vs AMD float determinism](https://discussions.unity.com/t/floating-point-determinism-in-unity-intel-vs-amd/813566)
- **KSP:**
  - [KSP wiki 1.12](https://wiki.kerbalspaceprogram.com/wiki/1.12)
  - [HeapPadder forum thread](https://forum.kerbalspaceprogram.com/topic/186521-19x-112x-heappadder-pads-the-heap-to-minimize-the-garbage-collection) (returned 403; the repo was used instead)
- **GitHub repos (cloned under `/tmp/claude-0/research-clones/`):**
  - KSPModdingLibs/KSPBurst: ReadMe.md, config.json, Unity/KSPBurst/Packages/manifest.json, wiki Home.md and Tips-&-Tricks.md.
  - Phantomical/BurstPQS: README, CHANGELOG, Directory.Build.props, docs/guide.md, wiki Build-Job-Interfaces-&-Ordering.md, src/BurstPQS/{BatchPQS.cs, QuadColliderBaker.cs, Jobs/BuildQuadJob.cs, Mod/*.cs, Noise/BurstSimplex.cs}.
  - Phantomical/KSPTextureLoader: README, CHANGELOG, notes/native-texture-ownership.md, src/KSPTextureLoader/{Format/DDSLoader.cs, Utils/AsyncUtil.cs, TextureUtils.cs, TextureLoader_GC.cs, Compat/IsExternalInit.cs}, src/KSPTextureLoader.Burst/KSPTextureLoader.Burst.csproj.
  - Kopernicus/Kopernicus: Kopernicus.csproj, Kopernicus.BurstPQS/Properties/AssemblyInfo.cs, OnDemand/ScaledSpaceOnDemand.cs, Components/KopernicusCBAttributeMapSO.cs and .Jobs.cs, Components/PQSLandControlFixer.cs, Configuration/{PQSLoader.cs, BiomeMapPreloader.cs}, Configuration/ModLoader/{ModLoader.cs, VertexSimplexHeight.cs, LandControl.cs}, UI/PlanetTextureExporter.cs.
  - KSPModdingLibs/KSPCommunityFixes: KSPCommunityFixes.csproj, Performance/{FastLoader.cs, PQSUpdateNoMemoryAlloc.cs, PQSCoroutineLeak.cs, PQSOnlyStartOnce.cs, MemoryLeaks.cs, ForceSyncSceneSwitch.cs}.
  - LGhassen/Scatterer: Effects/Proland/Ocean/{OceanFFTcpu.cs, OceanFFTgpu.cs, GPUWaveInteractionHandler.cs}, Scatterer.cs.
  - Gameslinx/Parallax-Continued: Mod Source/Parallax/Parallax.csproj, PQS Mods/ScatterData.cs, AssetBundleLoader.cs, Collision System/*.cs.
  - linuxgurugamer/HeapPadder: README, Source/PadHeap.cs.
  - KSPModdingLibs/KSPBuildTools: KSPCommon.targets, tests/*.csproj.
  - mockingbirdnest/Principia: numerics/elementary_functions.hpp, elementary_functions_body.hpp.
- **Hashing and PRNG:**
  - [SplitMix64 (Vigna)](https://prng.di.unimi.it/splitmix64.c)
  - [xxHash xxhash.h](https://raw.githubusercontent.com/Cyan4973/xxHash/dev/xxhash.h)
  - [PCG](https://www.pcg-random.org/)
- **Float determinism:**
  - [CoreMathSharp NuGet (quotes the Math.Sin docs)](https://www.nuget.org/packages/AndanteSoft.CoreMathSharp)
  - [dotnet/runtime commit (Mono icall table)](https://www.github.com/dotnet/runtime/commit/8ace7540515483a9bd39a735323aa5a7632dc600)
  - Microsoft `Double.ToString` docs (G17 vs R guidance; not re-fetched in this pass, UNVERIFIED)
